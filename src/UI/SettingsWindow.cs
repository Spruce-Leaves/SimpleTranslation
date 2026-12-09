using System;
using BepInEx.Configuration;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// Lightweight IMGUI settings panel (hotkey is a native rebindable action). The chat translation itself is
    /// rendered by the game's own Juicy chat widgets; this window only edits
    /// the BepInEx config, so it stays independent of the Juicy prefab tree.
    /// </summary>
    internal sealed class SettingsWindow
    {
        private const int WindowId = 0x53544C31;
        private const float LabelWidth = 150f;

        private readonly PluginConfig _settings;
        private readonly TranslationService _service;

        private Rect _window = new Rect(48f, 64f, 600f, 600f);
        private bool _visible;
        private KeyCode _hotkey = KeyCode.F8;
        private string _hotkeyText;
        private float _nextHotkeyParse;
        private string _targetText;
        private string _message;
        private float _messageUntil;
        private float _saveAt;

        public SettingsWindow(PluginConfig settings, TranslationService service)
        {
            _settings = settings;
            _service = service;
            _targetText = settings.TargetLanguage.Value ?? "auto";
            _hotkeyText = settings.Hotkey.Value;
        }

        public void Tick()
        {
            if (Time.unscaledTime >= _nextHotkeyParse)
            {
                _nextHotkeyParse = Time.unscaledTime + 1f;
                var text = _settings.Hotkey.Value;
                if (!string.Equals(text, _hotkeyText, StringComparison.Ordinal))
                {
                    _hotkeyText = text;
                    _hotkey = ParseHotkey(text);
                }
            }

            if (_saveAt > 0f && Time.unscaledTime >= _saveAt)
            {
                _saveAt = 0f;
                SaveQuietly();
            }

            if (NativeInputActions.ToggleSettingsPressed(_hotkey))
            {
                _visible = !_visible;
                if (_visible)
                {
                    _targetText = _settings.TargetLanguage.Value ?? "auto";
                }
            }
        }

        public void Draw()
        {
            if (!_visible)
            {
                return;
            }

            var oldSkin = GUI.skin;
            try
            {
                _window = GUI.Window(WindowId, _window, DrawWindow, "SimpleTranslation " + SimpleTranslationPlugin.PluginVersion);
                _window.x = Mathf.Clamp(_window.x, 0f, Mathf.Max(0f, Screen.width - _window.width));
                _window.y = Mathf.Clamp(_window.y, 0f, Mathf.Max(0f, Screen.height - _window.height));
            }
            finally
            {
                GUI.skin = oldSkin;
            }
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();

            GUILayout.Label("Provider: " + _service.ProviderName
                + "    Cache: " + _service.CacheCount
                + "    Queue: " + _service.QueueCount);
            GUILayout.Label("Target: " + TargetLanguage.Resolve(_settings)
                + "    Mode: " + _settings.ResolveMode()
                + "    Auto font: " + (_settings.FontFallback.Value ? "on" : "off"));

            GUILayout.Space(6f);

            var enabled = GUILayout.Toggle(_settings.Enabled.Value, " Translate chat");
            if (enabled != _settings.Enabled.Value)
            {
                _settings.Enabled.Value = enabled;
                MarkDirty();
                ChatRowRegistry.ApplyAll();
            }

            GUILayout.Space(4f);
            GUILayout.Label("Display mode");

            var mode = _settings.ResolveMode();
            GUILayout.BeginHorizontal();
            ModeButton("Overwrite (hover=original)", mode == ChatTranslationMode.Overwrite,
                () => SetMode(ChatTranslationMode.Overwrite));
            ModeButton("Bilingual", mode == ChatTranslationMode.Bilingual,
                () => SetMode(ChatTranslationMode.Bilingual));
            ModeButton("Bubble (hover=translation)", mode == ChatTranslationMode.Bubble,
                () => SetMode(ChatTranslationMode.Bubble));
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label("Target language (auto = game/system language)");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Language", GUILayout.Width(LabelWidth));
            _targetText = GUILayout.TextField(_targetText ?? string.Empty, GUILayout.Width(120f));
            if (GUILayout.Button("Apply"))
            {
                _settings.TargetLanguage.Value = (_targetText ?? "auto").Trim();
                _message = "Target language = " + _settings.TargetLanguage.Value;
                _messageUntil = Time.unscaledTime + 3f;
            }

            if (GUILayout.Button("zh-CN"))
            {
                _targetText = "zh-CN";
                _settings.TargetLanguage.Value = "zh-CN";
            }

            if (GUILayout.Button("en"))
            {
                _targetText = "en";
                _settings.TargetLanguage.Value = "en";
            }

            if (GUILayout.Button("ja"))
            {
                _targetText = "ja";
                _settings.TargetLanguage.Value = "ja";
            }

            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label("Translation backend");
            GUILayout.BeginHorizontal();
            ProviderButton("openai");
            ProviderButton("google");
            ProviderButton("deepl");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            ProviderButton("baidu");
            ProviderButton("tencent");
            ProviderButton("mymemory");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            ProviderButton("custom");
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label("--- " + _settings.ResolveProviderId() + " settings ---");

            var providerId = _settings.ResolveProviderId();
            switch (providerId)
            {
                case "openai":
                    TextField("BaseUrl", _settings.OpenAiBaseUrl);
                    TextField("ApiKey", _settings.OpenAiApiKey, true);
                    TextField("Model", _settings.OpenAiModel);
                    break;
                case "google":
                    TextField("Endpoint", _settings.GoogleEndpoint);
                    break;
                case "deepl":
                    TextField("ApiKey", _settings.DeepLApiKey, true);
                    ToggleField("Use free API", _settings.DeepLFreeApi);
                    TextField("Endpoint (optional)", _settings.DeepLEndpoint);
                    break;
                case "baidu":
                    TextField("AppId", _settings.BaiduAppId);
                    TextField("SecretKey", _settings.BaiduSecretKey, true);
                    TextField("Endpoint", _settings.BaiduEndpoint);
                    break;
                case "tencent":
                    TextField("SecretId", _settings.TencentSecretId);
                    TextField("SecretKey", _settings.TencentSecretKey, true);
                    TextField("Region", _settings.TencentRegion);
                    IntField("ProjectId", _settings.TencentProjectId);
                    TextField("Endpoint", _settings.TencentEndpoint);
                    break;
                case "mymemory":
                    TextField("Endpoint", _settings.MyMemoryEndpoint);
                    TextField("Email (de, optional)", _settings.MyMemoryEmail);
                    break;
                case "custom":
                    TextField("Url", _settings.CustomUrl);
                    TextField("Method", _settings.CustomMethod);
                    TextField("Headers", _settings.CustomHeaders);
                    TextField("Body", _settings.CustomBody);
                    TextField("ResponsePath", _settings.CustomResponsePath);
                    break;
            }

            GUILayout.Space(4f);
            GUILayout.Label("Request interval (ms) / timeout (s) / retries");
            GUILayout.BeginHorizontal();
            IntField("Interval", _settings.RequestIntervalMs);
            IntField("Timeout", _settings.TimeoutSeconds);
            IntField("Retries", _settings.MaxRetries);
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            var advanced = GUILayout.Toggle(
                _settings.ShowAdvanced.Value,
                "Show advanced settings in the GravyMenu page (applies next launch;"
                + " the page builds one widget per entry, all 50 rows freeze the menu)");
            if (advanced != _settings.ShowAdvanced.Value)
            {
                _settings.ShowAdvanced.Value = advanced;
                MarkDirty();
                _message = "Restart the game: GravyMenu rebuilds its page on the next launch.";
                _messageUntil = Time.unscaledTime + 5f;
            }

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save config"))
            {
                try
                {
                    _settings.File.Save();
                    _message = "Saved to " + _settings.File.ConfigFilePath;
                }
                catch (Exception ex)
                {
                    _message = "Save failed: " + ex.Message;
                }

                _messageUntil = Time.unscaledTime + 5f;
            }

            if (GUILayout.Button("Reload provider"))
            {
                _service.ReloadProvider();
                _message = "Provider reloaded: " + _service.ProviderName;
                _messageUntil = Time.unscaledTime + 3f;
            }

            if (GUILayout.Button("Clear cache"))
            {
                _service.ClearCache();
                ChatRowRegistry.RequeueAll();
                ChatRowRegistry.ApplyAll();
                _message = "Translation cache cleared; recent chat messages queued again.";
                _messageUntil = Time.unscaledTime + 3f;
            }

            if (GUILayout.Button("Close"))
            {
                _visible = false;
            }

            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_message) && Time.unscaledTime < _messageUntil)
            {
                GUILayout.Label(_message);
            }
            else if (Time.unscaledTime >= _messageUntil)
            {
                _message = null;
            }

            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0f, 0f, _window.width, 22f));
        }

        private void SetMode(ChatTranslationMode mode)
        {
            _settings.Mode.Value = ModeId(mode);
            MarkDirty();
            ChatRowRegistry.ApplyAll();
        }

        private static string ModeId(ChatTranslationMode mode)
        {
            switch (mode)
            {
                case ChatTranslationMode.Bilingual:
                    return "bilingual";
                case ChatTranslationMode.Bubble:
                    return "bubble";
                default:
                    return "overwrite";
            }
        }

        private void MarkDirty()
        {
            _saveAt = Time.unscaledTime + 1.5f;
        }

        private void SaveQuietly()
        {
            try
            {
                _settings.File.Save();
            }
            catch (Exception ex)
            {
                _message = "Auto save failed: " + ex.Message;
                _messageUntil = Time.unscaledTime + 5f;
            }
        }

        private static KeyCode ParseHotkey(string text)
        {
            if (!string.IsNullOrWhiteSpace(text) && Enum.TryParse(text.Trim(), true, out KeyCode key))
            {
                return key;
            }

            return KeyCode.F8;
        }

        private void ProviderButton(string providerId)
        {
            var active = string.Equals(_settings.ResolveProviderId(), providerId, StringComparison.Ordinal);
            var oldColor = GUI.backgroundColor;
            if (active)
            {
                GUI.backgroundColor = new Color(0.45f, 0.8f, 1f);
            }

            if (GUILayout.Button(providerId))
            {
                _settings.Provider.Value = providerId;
                MarkDirty();
                _service.ReloadProvider();
                _message = "Provider = " + providerId;
                _messageUntil = Time.unscaledTime + 3f;
            }

            GUI.backgroundColor = oldColor;
        }

        private static void ModeButton(string label, bool active, Action onClick)
        {
            var oldColor = GUI.backgroundColor;
            if (active)
            {
                GUI.backgroundColor = new Color(0.45f, 0.8f, 1f);
            }

            if (GUILayout.Button(label, GUILayout.Height(26f)))
            {
                onClick();
            }

            GUI.backgroundColor = oldColor;
        }

        private void TextField(string label, ConfigEntry<string> entry, bool password = false)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(LabelWidth));

            var current = entry.Value ?? string.Empty;
            var value = password
                ? GUILayout.PasswordField(current, '*')
                : GUILayout.TextField(current);

            if (!string.Equals(value, entry.Value, StringComparison.Ordinal))
            {
                entry.Value = value;
                MarkDirty();
            }

            GUILayout.EndHorizontal();
        }

        private void IntField(string label, ConfigEntry<int> entry)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(80f));

            var value = GUILayout.TextField(entry.Value.ToString(), GUILayout.Width(70f));
            if (int.TryParse(value, out var parsed) && parsed != entry.Value)
            {
                entry.Value = parsed;
                MarkDirty();
            }

            GUILayout.EndHorizontal();
        }

        private void ToggleField(string label, ConfigEntry<bool> entry)
        {
            var value = GUILayout.Toggle(entry.Value, " " + label);
            if (value != entry.Value)
            {
                entry.Value = value;
                MarkDirty();
            }
        }
    }
}
