using System;
using Assets.Scripts.Flight.UI;
using HarmonyLib;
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
