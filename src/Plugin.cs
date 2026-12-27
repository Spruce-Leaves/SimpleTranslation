using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SimpleTranslation
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInProcess("SimplePlanes 2.exe")]
    [BepInDependency("rygar.sp2.gravymenu", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class SimpleTranslationPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.sp2.simpletranslation";
        public const string PluginName = "SimpleTranslation";
        public const string PluginVersion = "0.7.8";

        /// <summary>GravyMenu discovers this constant by reflection and builds a settings page from this plugin's ConfigFile.</summary>
        public const string GravyMenuTab = "简单翻译";

        internal static SimpleTranslationPlugin Instance { get; private set; }
        internal static ManualLogSource Log { get; private set; }
        internal static PluginConfig Settings { get; private set; }
        internal static TranslationService Translations { get; private set; }
        internal static Canvas ChatCanvas { get; set; }

        internal static void DebugLog(string message)
        {
            try
            {
                if (Settings != null && Settings.LogRequests.Value)
                {
                    Log?.LogInfo("[Debug] " + message);
                }
            }
            catch
            {
                // ignored
            }
        }

        private static readonly Harmony HarmonyInstance = new Harmony(PluginGuid);

        private float _nextMaintenance;
        private float _nextChatCheck;
        private bool _fontChecked;
        private float _lastFrameTime;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            Settings = new PluginConfig(Config);
            Translations = new TranslationService(Settings, Log);

            Log.LogInfo(PluginName + " " + PluginVersion + " loaded.");
            Log.LogInfo("SimpleTranslation: provider=" + Settings.ResolveProviderId()
                + " mode=" + Settings.ResolveMode()
                + " target=" + TargetLanguage.Resolve(Settings)
                + " concurrency=" + Settings.MaxConcurrency.Value);
            Log.LogInfo("SimpleTranslation: reverse mode=" + Settings.ReverseMode.Value
                + " newline combo=" + Settings.NewLineCombo.Value
                + " swap newline/send=" + Settings.SwapNewLineAndSend.Value);

            if (Settings.ResolveProviderId() == "openai" &&
                string.IsNullOrWhiteSpace(Settings.OpenAiApiKey.Value))
            {
                Log.LogWarning(
                    "SimpleTranslation: OpenAI ApiKey is empty. Set it in the settings window (or in "
                    + "BepInEx/config/com.sp2.simpletranslation.cfg before chat can be translated.");
            }

            try
            {
                HarmonyInstance.PatchAll();

                var patched = 0;
                foreach (var method in HarmonyInstance.GetPatchedMethods())
                {
                    patched++;
                    Log.LogInfo("SimpleTranslation: patched "
                        + (method.DeclaringType != null ? method.DeclaringType.FullName : "?")
                        + "::" + method.Name);
                }

                Log.LogInfo("SimpleTranslation: Harmony hooks installed (" + patched + " methods).");
            }
            catch (Exception ex)
            {
                Log.LogError("SimpleTranslation: Harmony patch failed: " + ex);
            }

            try
            {
                NativeInputActions.Install(HarmonyInstance);
                GravyBackendPatch.Install(HarmonyInstance);
                ServerDescriptionTranslation.Install(HarmonyInstance);
                MultiplayerSettingsTranslation.Install(HarmonyInstance);
            }
            catch (Exception ex)
            {
                Log.LogWarning("SimpleTranslation: native input install failed: " + ex);
            }

            DontDestroyOnLoad(gameObject);
        }

        private void Update()
        {
            try
            {
                // Frame-stall diagnostics: the first open of the GravyMenu tab
                // freezes for >10s on this game. This prints the length of any
                // frame that took >=1s, so the freeze can be attributed to the
                // frame (and the log lines around it) instead of guessed.
                var now = Time.realtimeSinceStartup;
                if (_lastFrameTime > 0f && Time.unscaledTime > 5f)
                {
                    var delta = now - _lastFrameTime;
                    if (delta >= 1f)
                    {
                        Log.LogInfo(
                            "SimpleTranslation: frame stall " + (delta * 1000f).ToString("F0") + "ms");
                    }
                }

                _lastFrameTime = now;

                Translations.Pump(OnTranslationArrived);
                ChatUi.Tick();
                AutoSend.Tick();
                NativeInputActions.Tick();
                LanguageMenu.Tick();

                // Enter / Ctrl+Enter are handled in PatchChatInputFieldUpdate
                // (TMP's OnUpdateSelected). Handling them here too inserted the
                // break twice.
                ServerDescriptionTranslation.Tick();
                MultiplayerSettingsTranslation.Tick();
                CraftInstructionsTranslation.Tick();

                if (Time.unscaledTime >= _nextChatCheck)
                {
                    _nextChatCheck = Time.unscaledTime + 0.5f;
                    ChatUi.EnsureAlive();
                }

                // Auto mode turns the manual translate hotkey off: pressing
                // send performs the translation and the hotkey would send a
                // second, unsolicited translation.
                if (!AutoSend.IsAuto && NativeInputActions.TranslateInputPressed())
                {
                    ChatUi.TranslateInput();
                }

                GravyBackendPatch.Tick();
                ChatStatusOverlay.Tick();
                ChatTextCopy.Tick();

                if (!_fontChecked && Time.unscaledTime > 1f)
                {
                    _fontChecked = true;
                    FontSupport.Ensure();
                }

                if (Time.unscaledTime >= _nextMaintenance)
                {
                    _nextMaintenance = Time.unscaledTime + 2f;
                    ChatRowRegistry.Cleanup();
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning("SimpleTranslation: Update failed: " + ex);
            }
        }

        private void LateUpdate()
        {
            try
            {
                // ListControl repaints row texts in Update; writing the name
                // translation here keeps the last word before rendering.
                ServerDescriptionTranslation.LateTick();
                ChatUi.LateTick();
            }
            catch (Exception ex)
            {
                Log.LogWarning("SimpleTranslation: LateUpdate failed: " + ex);
            }
        }

        private void OnTranslationArrived(TranslationResult result)
        {
            try
            {
                // Auto mode owns some reverse results (translate-then-send or
                // a canceled/timed-out draft). Handle them first so a failure
                // resets the pending state before the generic failure path.
                if (AutoSend.TryAcceptReverse(result))
                {
                    return;
                }

                // Server description translations are requested by the server
                // browser; consume them before the chat handlers so a failure
                // does not register a phantom chat retry state.
                if (ServerDescriptionTranslation.TryAccept(result))
                {
                    return;
                }

                if (MultiplayerSettingsTranslation.TryAccept(result))
                {
                    return;
                }

                if (CraftInstructionsTranslation.TryAccept(result))
                {
                    return;
                }

                if (result.IsFailure)
                {
                    if (result.IsReverse)
                    {
                        ChatUi.ShowReverseFailure(result.Error);
                    }
                    else
                    {
                        ChatRowRegistry.OnFailure(result.Original, result.Error);
                    }

                    return;
                }

                if (result.IsReverse)
                {
                    ChatUi.WriteInput(result.Translation);
                    ChatUi.HideReverseStatus();
                    return;
                }

                ChatRowRegistry.OnTranslation(result.Original, result.Translation);
            }
            catch (Exception ex)
            {
                Log.LogWarning("SimpleTranslation: apply translation failed: " + ex);
            }
        }

        private void OnGUI()
        {
            try
            {
                LanguageMenu.Draw();
                BackendMenu.Draw();
            }
            catch (Exception ex)
            {
                Log.LogWarning("SimpleTranslation: OnGUI failed: " + ex);
            }
        }

        private void OnDestroy()
        {
            try
            {
                ServerDescriptionTranslation.Shutdown();
                MultiplayerSettingsTranslation.Shutdown();
                CraftInstructionsTranslation.Shutdown();
                AutoSend.Reset();
            }
            catch
            {
                // ignored
            }

            try
            {
                HarmonyInstance.UnpatchSelf();
            }
            catch
            {
                // ignored
            }

            try
            {
                Translations?.Dispose();
            }
            catch
            {
                // ignored
            }

            if (Instance == this)
            {
                Instance = null;
            }
        }
    }
}
