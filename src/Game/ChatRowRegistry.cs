using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Flight.UI;
using HarmonyLib;
using Jundroo.Juicy.Widgets;
using UnityEngine;

namespace SimpleTranslation
{
    internal sealed class ChatRow
    {
        public MultiplayerChatScript Script;
        public object Message;
        public Widget Row;
        public TextWidget Text;
        public string Original;
    }

    /// <summary>
    /// Tracks the chat row widgets that the game creates for each message so a
    /// translation arriving later can be written back into the existing row.
    /// </summary>
    internal static class ChatRowRegistry
    {
        private static readonly List<ChatRow> Rows = new List<ChatRow>();

        private static readonly FieldInfo WidgetsField =
            AccessTools.Field(typeof(Widget), "_widgets");

        private static MultiplayerChatScript _previewScript;
        private static object _previewMessage;

        /// <summary>
        /// Returns the widget that was just inserted at the top of a container.
        /// Reading Widget._widgets is more reliable than transform.GetChild(0)
        /// because a ScrollView container can own non-widget children (viewport,
        /// scrollbars) before the first message row.
        /// </summary>
        public static Widget GetTopmostRow(Widget container)
        {
            if (container == null)
            {
                return null;
            }

            try
            {
                var widgets = WidgetsField?.GetValue(container) as List<Widget>;
                if (widgets != null && widgets.Count > 0)
                {
                    return widgets[0];
                }
            }
            catch
            {
                // fall through to the transform-based lookup
            }

            try
            {
                var transform = container.transform;
                if (transform != null && transform.childCount > 0)
                {
                    return transform.GetChild(0).GetComponent<Widget>();
                }
            }
            catch
            {
                // ignored
            }

            return null;
        }

        public static void Add(MultiplayerChatScript script, object message, Widget row, TextWidget text)
        {
            if (script == null || message == null || row == null)
            {
                return;
            }

            // A chat row can be recycled by the chat box for a later message.
            // Drop the stale association first: otherwise the old message keeps
            // claiming the widget and its failure state answers every click on
            // the new row (retry then looks like it needs more clicks each time).
            for (var i = 0; i < Rows.Count; i++)
            {
                var stale = Rows[i];
                if (ReferenceEquals(stale.Row, row) &&
                    !ReferenceEquals(stale.Message, message))
                {
                    stale.Row = null;
                    stale.Text = null;
                }
            }

            for (var i = 0; i < Rows.Count; i++)
            {
                var existing = Rows[i];
                if (existing.Script == script && ReferenceEquals(existing.Message, message))
                {
                    existing.Row = row;
                    existing.Text = text;
                    Apply(existing);
                    return;
                }
            }

            var entry = new ChatRow
            {
                Script = script,
                Message = message,
                Row = row,
                Text = text,
                Original = ChatReflection.GetMessageText(message) ?? string.Empty,
            };

            SimpleTranslationPlugin.DebugLog(
                "row add text='" + entry.Original + "' textWidget=" + (text != null));

            Rows.Add(entry);
            if (Rows.Count > 512)
            {
                Rows.RemoveAt(0);
            }

            Apply(entry);
            ChatStatusOverlay.Attach(entry.Row, entry.Original);
        }

        public static void OnFailure(string original, string error)
        {
            var settings = SimpleTranslationPlugin.Settings;
            var mode = settings != null
                ? settings.ResolveMode()
                : ChatTranslationMode.Overwrite;

            ChatStatusOverlay.Fail(original, error, mode);

            // Bubble mode carries the failure in the tooltip, and the other
            // modes need the row re-applied so the overlay can measure it.
            for (var i = 0; i < Rows.Count; i++)
            {
                var row = Rows[i];
                if (row.Row != null && Matches(row.Message, original))
                {
                    Apply(row);
                }
            }
        }

        public static void SetPreviewMessage(MultiplayerChatScript script, object message)
        {
            _previewScript = script;
            _previewMessage = message;
        }

        public static void OnTranslation(string original, string translation)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            SimpleTranslationPlugin.DebugLog(
                "translation arrived '" + original + "' rows=" + Rows.Count);

            for (var i = Rows.Count - 1; i >= 0; i--)
            {
                var row = Rows[i];
                if (row.Row == null || row.Text == null)
                {
                    Rows.RemoveAt(i);
                    continue;
                }

                if (!Matches(row.Message, original))
                {
                    continue;
                }

                Apply(row);
            }

            ChatStatusOverlay.Succeed(original);
            ApplyPreview(original);
        }

        public static void ApplyAll()
        {
            for (var i = Rows.Count - 1; i >= 0; i--)
            {
                var row = Rows[i];
                if (row.Row == null || row.Text == null)
                {
                    Rows.RemoveAt(i);
                    continue;
                }

                Apply(row);
            }
        }

        /// <summary>
        /// The newest chat row whose rect contains the screen point, or null.
        /// Reads the message currently bound to the row instead of the global
        /// failure states, so a recycled row never answers with a previous
        /// message and a stale state can no longer swallow the click.
        /// </summary>
        public static ChatRow HitTestRow(Vector2 screenPoint, Camera camera)
        {
            for (var i = Rows.Count - 1; i >= 0; i--)
            {
                var row = Rows[i];
                if (row.Row == null || row.Row.Rect == null)
                {
                    continue;
                }

                var rect = row.Row.Rect;
                if (rect.gameObject == null || !rect.gameObject.activeInHierarchy)
                {
                    continue;
                }

                // Zero-sized rows are still being laid out; the hit test would
                // match a stale rect.
                if (rect.rect.width <= 1f || rect.rect.height <= 1f)
                {
                    continue;
                }

                if (RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, camera))
                {
                    return row;
                }
            }

            return null;
        }

        /// <summary>
        /// Repaints every row of a message without its failure line. Used when a
        /// retry is accepted so the click has immediate visible feedback.
        /// </summary>
        public static void ApplyOriginal(string original)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            for (var i = Rows.Count - 1; i >= 0; i--)
            {
                var row = Rows[i];
                if (row.Row == null || row.Text == null)
                {
                    Rows.RemoveAt(i);
                    continue;
                }

                if (Matches(row.Message, original))
                {
                    Apply(row);
                }
            }
        }

        public static void RequeueAll()
        {
            var service = SimpleTranslationPlugin.Translations;
            if (service == null)
            {
                return;
            }

            for (var i = 0; i < Rows.Count; i++)
            {
                var row = Rows[i];
                if (row.Row == null || string.IsNullOrEmpty(row.Original))
                {
                    continue;
                }

                service.Enqueue(row.Original);
            }
        }

        public static void Cleanup()
        {
            for (var i = Rows.Count - 1; i >= 0; i--)
            {
                var row = Rows[i];
                if (row.Row == null || row.Text == null)
                {
                    Rows.RemoveAt(i);
                }
            }

            ChatStatusOverlay.Cleanup();
        }

        private static void Apply(ChatRow row)
        {
            try
            {
                var settings = SimpleTranslationPlugin.Settings;
                if (settings == null || row == null || row.Row == null)
                {
                    return;
                }

                var tooltip = ChatDisplay.TooltipFor(row.Message);
                row.Row.Tooltip = tooltip;
                row.Row.TooltipPosition = ParseBubblePosition(settings.BubblePosition.Value);
                if (row.Text != null)
                {
                    row.Text.Tooltip = tooltip;
                }

                if (settings.ResolveMode() == ChatTranslationMode.Bubble)
                {
                    // Bubble mode shows the original in the row; rewrite it so
                    // a previous mode (or a failure line) does not stay there.
                    var originalRich = ChatDisplay.BuildLayoutRichText(
                        row.Script,
                        row.Text,
                        ChatReflection.GetPlayerName(row.Message),
                        row.Original,
                        ChatTranslationMode.Bubble,
                        null);
                    if (!string.IsNullOrEmpty(originalRich) && row.Text != null)
                    {
                        row.Text.RichText = originalRich;
                    }

                    return;
                }

                var richText = ChatDisplay.BuildLayoutRichText(
                    row.Script,
                    row.Text,
                    ChatReflection.GetPlayerName(row.Message),
                    row.Original,
                    settings.ResolveMode(),
                    ChatStatusOverlay.GetError(row.Original));
                SimpleTranslationPlugin.DebugLog(
                    "row apply mode=" + settings.ResolveMode()
                    + " rich=" + (!string.IsNullOrEmpty(richText))
                    + " text=" + (row.Text != null));

                if (!string.IsNullOrEmpty(richText) && row.Text != null)
                {
                    row.Text.RichText = richText;
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: apply chat row failed: " + ex);
            }
        }

        private static void ApplyPreview(string original)
        {
            try
            {
                if (_previewScript == null || _previewMessage == null)
                {
                    return;
                }

                if (!Matches(_previewMessage, original))
                {
                    return;
                }

                var root = _previewScript.Widget;
                if (root == null)
                {
                    return;
                }

                var text = root.FindWidget("chat-preview-text") as TextWidget;
                if (text == null || !text.Visible)
                {
                    return;
                }

                var previewText = ChatReflection.GetMessageText(_previewMessage);
                var richText = ChatDisplay.BuildLayoutRichText(
                    _previewScript,
                    text,
                    ChatReflection.GetPlayerName(_previewMessage),
                    previewText,
                    SimpleTranslationPlugin.Settings.ResolveMode(),
                    ChatStatusOverlay.GetError(previewText));
                if (!string.IsNullOrEmpty(richText))
                {
                    text.RichText = richText;
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: apply chat preview failed: " + ex);
            }
        }

        private static TooltipPosition ParseBubblePosition(string value)
        {
            switch ((value ?? "Above").Trim().ToLowerInvariant())
            {
                case "below":
                    return TooltipPosition.Below;
                case "left":
                    return TooltipPosition.Left;
                case "right":
                    return TooltipPosition.Right;
                default:
                    return TooltipPosition.Above;
            }
        }

        private static bool Matches(object message, string original)
        {
            var messageText = ChatReflection.GetMessageText(message);
            if (string.IsNullOrEmpty(messageText) || string.IsNullOrEmpty(original))
            {
                return false;
            }

            // Exact match only. Prefix matching used to repaint a neighbour row
            // whose text merely started with the failed message, which moved
            // failure lines between rows and made the state undebuggable.
            return string.Equals(messageText, original, StringComparison.Ordinal);
        }
    }
}
