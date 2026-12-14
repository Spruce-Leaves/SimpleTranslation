using System;
using System.Reflection;
using Assets.Scripts.Flight.UI;
using HarmonyLib;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// Auto reverse-translation mode.
    ///
    /// Manual mode (default): the translate hotkey / EN button translate the
    /// draft and write the result back into the input box.
    ///
    /// Auto mode: pressing send first translates the draft into
    /// Translation/ReverseTargetLanguage, then sends the translation and clears
    /// the input. Pressing ESC while the ring is spinning cancels the pending
    /// send and keeps the draft; a failed translation never sends or clears.
    /// The manual translate hotkey is disabled in auto mode.
    /// </summary>
    internal static class AutoSend
    {
        /// <summary>Give up waiting for the provider; the draft is kept and the late result dropped.</summary>
        private const float TimeoutSeconds = 30f;

        private static bool _translating;
        private static string _text;
        private static string _canceled;
        private static float _since;
        private static bool _sending;
        private static bool _fromButton;
        private static bool _readingEscape;
        private static int _escCanceledFrame = -1;
        private static MethodInfo _sendMethod;

        public static bool IsAuto
        {
            get
            {
                var settings = SimpleTranslationPlugin.Settings;
                return settings != null && settings.ResolveReverseAuto();
            }
        }

        public static bool IsBusy
        {
            get { return _translating; }
        }

        /// <summary>True while SendNow reflection-calls the game's sender.</summary>
        internal static bool IsSending
        {
            get { return _sending; }
        }

        /// <summary>Marks the next SendChatMessage call as coming from the send button.</summary>
        internal static void MarkFromButton()
        {
            _fromButton = true;
        }

        internal static bool ConsumeFromButton()
        {
            var value = _fromButton;
            _fromButton = false;
            return value;
        }

        /// <summary>
        /// Starts translating a draft that is about to be sent. Returns false
        /// when nothing was started (empty draft, already busy, no service).
        /// </summary>
        public static bool Begin(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || _translating)
            {
                return false;
            }

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return false;
            }

            _translating = true;
            _text = text;
            _canceled = null;
            _since = Time.unscaledTime;

            ChatUi.ShowReverseSpinner();
            translations.EnqueueReverse(text);
            SimpleTranslationPlugin.DebugLog("auto send: translating '" + text + "'");
            return true;
        }

        /// <summary>
        /// Per-frame maintenance: ESC cancels a pending auto send (the draft is
        /// kept), and a stuck request times out instead of blocking sends
        /// forever.
        /// </summary>
        public static void Tick()
        {
            if (!_translating)
            {
                return;
            }

            if (Time.unscaledTime - _since > TimeoutSeconds)
            {
                _translating = false;
                _canceled = _text;
                _text = null;
                ChatUi.HideReverseStatus();
                SimpleTranslationPlugin.DebugLog("auto send: timed out, draft kept");
                return;
            }

            // Read ESC without the shared Input patch swallowing our own call.
            _readingEscape = true;
            var escape = Input.GetKeyDown(KeyCode.Escape);
            _readingEscape = false;

            if (escape)
            {
                _translating = false;
                _canceled = _text;
                _text = null;
                _escCanceledFrame = Time.frameCount;
                ChatUi.HideReverseStatus();
                SimpleTranslationPlugin.DebugLog("auto send: canceled by ESC, draft kept");
            }
        }

        /// <summary>
        /// Consumes a reverse result for auto mode. Returns true when the result
        /// was handled here (sent, or dropped after cancel/timeout) so the
        /// normal "write back to the input box" path must not run.
        /// </summary>
        public static bool TryAcceptReverse(TranslationResult result)
        {
            if (!result.IsReverse)
            {
                return false;
            }

            if (_translating && string.Equals(result.Original, _text, StringComparison.Ordinal))
            {
                _translating = false;
                _text = null;

                if (result.IsFailure)
                {
                    // Keep the red failure ring (the normal failure path draws
                    // it); never send or clear the draft.
                    return false;
                }

                ChatUi.WriteInput(result.Translation);
                SendNow(result.Translation);
                ChatUi.HideReverseStatus();
                return true;
            }

            if (_canceled != null &&
                string.Equals(result.Original, _canceled, StringComparison.Ordinal))
            {
                // Canceled / timed out: drop the late result so it can neither
                // overwrite the draft nor trigger a send.
                _canceled = null;
                return true;
            }

            return false;
        }

        /// <summary>True while AutoSend itself is reading ESC (bypasses the input patch).</summary>
        internal static bool IsReadingEscape
        {
            get { return _readingEscape; }
        }

        /// <summary>
        /// True while ESC belongs to the auto-send cancel: the pending
        /// translation (before Tick runs) or the same frame Tick canceled it.
        /// Used by the Input.GetKeyDown patch so ESC does not also open/close
        /// the game's side menu.
        /// </summary>
        internal static bool ShouldSwallowEscape()
        {
            if (_readingEscape)
            {
                return false;
            }

            return _translating || Time.frameCount == _escCanceledFrame;
        }

        public static void Reset()
        {
            _translating = false;
            _text = null;
            _canceled = null;
            _sending = false;
            _fromButton = false;
            _escCanceledFrame = -1;
        }

        /// <summary>
        /// Sends the translation through the game's own sender and clears the
        /// draft. Also used by the swapped new-line key.
        /// </summary>
        internal static void SendNow(string translation)
        {
            if (string.IsNullOrEmpty(translation))
            {
                return;
            }

            var script = ChatUi.GetScript();
            if (script == null)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "auto send: chat script not found, message not sent");
                return;
            }

            try
            {
                if (_sendMethod == null)
                {
                    _sendMethod = AccessTools.Method(
                        typeof(MultiplayerChatScript), "SendChatMessage");
                }

                if (_sendMethod == null)
                {
                    SimpleTranslationPlugin.Log?.LogWarning(
                        "auto send: MultiplayerChatScript.SendChatMessage not found");
                    return;
                }

                _sending = true;
                try
                {
                    _sendMethod.Invoke(script, new object[] { translation });
                }
                finally
                {
                    _sending = false;
                }

                ChatUi.WriteInput(string.Empty);
                SimpleTranslationPlugin.DebugLog("auto send: sent '" + translation + "'");
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "auto send: sending failed: " + ex);
            }
        }
    }
}
