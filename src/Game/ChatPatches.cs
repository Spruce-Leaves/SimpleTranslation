using System;
using Assets.Scripts.Flight.UI;
using HarmonyLib;
using TMPro;
using Jundroo.Juicy.Widgets;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// Replaces the message body that the game is about to format for display.
    /// This covers both the chat rows and the transient chat preview.
    /// </summary>
    [HarmonyPatch(typeof(MultiplayerChatScript), "FormatMessageRichText")]
    internal static class PatchFormatMessageRichText
    {
        private static void Prefix(string __0, ref string __1)
        {
            try
            {
                __1 = ChatDisplay.TransformMessage(__0, __1);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: FormatMessageRichText prefix failed: " + ex);
            }
        }
    }

    /// <summary>
    /// CreateMessageWidget inserts the new row at sibling index 0, so child 0
    /// of chat-messages is exactly the row that was just created.
    /// </summary>
    [HarmonyPatch(typeof(MultiplayerChatScript), "CreateMessageWidget")]
    internal static class PatchCreateMessageWidget
    {
        private static void Postfix(MultiplayerChatScript __instance, object[] __args)
        {
            try
            {
                if (__instance == null || __args == null || __args.Length == 0)
                {
                    return;
                }

                var message = __args[0];
                if (message == null)
                {
                    return;
                }

                var container = __instance.Widget?.FindWidget("chat-messages");
                if (container == null)
                {
                    return;
                }

                var row = ChatRowRegistry.GetTopmostRow(container);
                if (row == null)
                {
                    SimpleTranslationPlugin.DebugLog("CreateMessageWidget: no row widget found");
                    return;
                }

                var text = row.GetComponentInChildren<TextWidget>();
                ChatRowRegistry.Add(__instance, message, row, text);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: CreateMessageWidget postfix failed: " + ex);
            }
        }
    }

    [HarmonyPatch(typeof(MultiplayerChatScript), "OnWidgetInitialized")]
    internal static class PatchChatWidgetInitialized
    {
        private static void Postfix(MultiplayerChatScript __instance)
        {
            try
            {
                ChatPanelResize.Install(__instance);
                ChatUi.Install(__instance);
                ChatInputResize.Install(__instance);
            }
            catch (System.Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: chat resize install failed: " + ex);
            }
        }
    }

    /// <summary>
    /// Auto reverse-translation mode: sending first translates the draft, then
    /// AutoSend sends the translation and clears the input. Returning false
    /// skips the game's own send for this click.
    /// </summary>
    [HarmonyPatch(typeof(MultiplayerChatScript), "OnSendClicked")]
    internal static class PatchOnSendClicked
    {
        private static bool Prefix()
        {
            try
            {
                if (!AutoSend.IsAuto)
                {
                    // Let the game send it, but remember that the next
                    // SendChatMessage call came from the button so the
                    // newline/send swap only affects the keyboard.
                    AutoSend.MarkFromButton();
                    return true;
                }

                var text = ChatUi.ReadInput();
                if (string.IsNullOrWhiteSpace(text))
                {
                    return true;
                }

                // A second click while the draft is still translating must not
                // send the untranslated text.
                if (AutoSend.IsBusy)
                {
                    return false;
                }

                return !AutoSend.Begin(text);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: auto send prefix failed: " + ex);
                return true;
            }
        }

        private static void Postfix()
        {
            AutoSend.ConsumeFromButton();
        }
    }

    /// <summary>
    /// All user sends go through SendChatMessage: the send button calls it from
    /// OnSendClicked, and the Enter key calls it from the input field's
    /// onSubmit listener. Patching it here is what makes Enter respect auto
    /// mode and the newline/send swap.
    /// </summary>
    [HarmonyPatch(typeof(MultiplayerChatScript), "SendChatMessage")]
    internal static class PatchSendChatMessage
    {
        private static bool Prefix(string message)
        {
            try
            {
                if (AutoSend.IsSending)
                {
                    return true;
                }

                var fromButton = AutoSend.ConsumeFromButton();
                var settings = SimpleTranslationPlugin.Settings;
                var combo = settings != null ? settings.ResolveNewLineCombo() : null;
                SimpleTranslationPlugin.DebugLog(
                    "send guard: button=" + fromButton
                    + " swap=" + (settings != null && settings.SwapNewLineAndSend.Value)
                    + " combo=" + (combo != null && combo.IsHeld())
                    + " auto=" + AutoSend.IsAuto
                    + " message='" + message + "'");

                if (fromButton)
                {
                    // The button path was already handled by PatchOnSendClicked.
                    return true;
                }

                if (combo != null && combo.IsHeld())
                {
                    // Enter is handled in PatchChatInputFieldUpdate; this guards
                    // any other path into SendChatMessage while the combo is held.
                    return false;
                }

                if (settings == null || string.IsNullOrWhiteSpace(message))
                {
                    return true;
                }

                if (settings.SwapNewLineAndSend.Value)
                {
                    // Swapped: Enter inserts a newline, the dedicated newline
                    // hotkey performs the send.
                    ChatUi.InsertNewline();
                    return false;
                }

                if (AutoSend.IsAuto)
                {
                    return !AutoSend.Begin(message);
                }

                return true;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: send guard failed: " + ex);
                return true;
            }
        }
    }

    /// <summary>
    /// While an auto-send translation is pending (or was canceled this frame),
    /// ESC belongs to the plugin: swallow it so the game's side menu or chat
    /// close handler does not react to the same key press.
    /// </summary>
    /// <summary>
    /// The game keeps the chat field on MultiLineNewline, where TMP's
    /// OnUpdateSelected turns Enter into a line break and never submits. Instead
    /// of fighting the line type (changing it rebuilt the field and selected the
    /// whole line), handle Enter/Ctrl+Enter here and skip TMP's handling for
    /// that frame:
    ///   - newline combo -> insert one line break
    ///   - SwapNewLineAndSend -> Enter inserts a line break
    ///   - otherwise Enter sends the draft (auto mode translates first)
    /// </summary>
    [HarmonyPatch(typeof(TMP_InputField), "OnUpdateSelected")]
    internal static class PatchChatInputFieldUpdate
    {
        private static bool Prefix(TMP_InputField __instance)
        {
            try
            {
                if (__instance == null ||
                    __instance.GetComponentInParent<MultiplayerChatScript>() == null)
                {
                    return true;
                }

                var settings = SimpleTranslationPlugin.Settings;
                if (settings == null)
                {
                    return true;
                }

                // An IME composition (e.g. Chinese input) also confirms with
                // Enter; let TMP/IME handle that key instead of sending.
                if (Input.compositionString.Length > 0)
                {
                    return true;
                }

                if (!Input.GetKeyDown(KeyCode.Return) &&
                    !Input.GetKeyDown(KeyCode.KeypadEnter))
                {
                    return true;
                }

                var combo = settings.ResolveNewLineCombo();
                if (combo != null && combo.IsHeld())
                {
                    ChatUi.InsertNewline();
                    return false;
                }

                if (settings.SwapNewLineAndSend.Value)
                {
                    ChatUi.InsertNewline();
                    return false;
                }

                ChatUi.SendDraft();
                return false;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: chat input key handling failed: " + ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Input), "GetKeyDown", new[] { typeof(KeyCode) })]
    internal static class PatchInputEscape
    {
        private static bool Prefix(KeyCode key, ref bool __result)
        {
            if (key != KeyCode.Escape)
            {
                return true;
            }

            if (!AutoSend.ShouldSwallowEscape())
            {
                return true;
            }

            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(MultiplayerChatScript), "SetOpen")]
    internal static class PatchSetOpen
    {
        private static void Postfix(MultiplayerChatScript __instance)
        {
            try
            {
                ChatPanelResize.Apply(__instance);
                ChatInputResize.Apply(__instance);
            }
            catch (System.Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: chat resize apply failed: " + ex);
            }
        }
    }

    [HarmonyPatch(typeof(TooltipWidget), "SetText")]
    internal static class PatchTooltipSetText
    {
        private static void Postfix(TooltipWidget __instance)
        {
            try
            {
                var settings = SimpleTranslationPlugin.Settings;
                if (settings == null || !settings.Enabled.Value)
                {
                    return;
                }

                var size = settings.BubbleFontSize.Value;
                var colorText = settings.BubbleColor.Value;
                if (size <= 0f && string.IsNullOrWhiteSpace(colorText))
                {
                    return;
                }

                var text = __instance != null
                    ? __instance.GetComponentInChildren<TMPro.TMP_Text>()
                    : null;
                if (text == null)
                {
                    return;
                }

                if (size > 0f)
                {
                    text.fontSize = size;
                }

                if (!string.IsNullOrWhiteSpace(colorText) &&
                    ColorUtility.TryParseHtmlString(colorText.Trim(), out var color))
                {
                    text.color = color;
                }
            }
            catch (System.Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: tooltip style failed: " + ex);
            }
        }
    }

    [HarmonyPatch(typeof(MultiplayerChatScript), "OnChatMessageReceived")]
    internal static class PatchOnChatMessageReceived
    {
        private static void Postfix(MultiplayerChatScript __instance, object[] __args)
        {
            try
            {
                if (__args == null || __args.Length < 2)
                {
                    return;
                }

                var message = ChatReflection.GetEventArgsMessage(__args[1]);
                if (message == null)
                {
                    return;
                }

                ChatRowRegistry.SetPreviewMessage(__instance, message);

                var settings = SimpleTranslationPlugin.Settings;
                if (settings == null || !settings.Enabled.Value)
                {
                    return;
                }

                var text = ChatReflection.GetMessageText(message);
                if (!string.IsNullOrEmpty(text) &&
                    SimpleTranslationPlugin.Translations.Enqueue(text))
                {
                    ChatStatusOverlay.SetPending(text);
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: OnChatMessageReceived postfix failed: " + ex);
            }
        }
    }
}
