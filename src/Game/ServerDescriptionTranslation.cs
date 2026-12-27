using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.UI.Dialogs;
using HarmonyLib;
using Jundroo.Juicy.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Translates the selected server's description in the server browser.
    ///
    /// The dialog is a Juicy XML panel; the description text widget is the
    /// private field <c>_descriptionText</c> of ServerBrowserDialogScript
    /// (widget id "server-description-text"). The title is the plain
    /// "Server Description" Text in the same panel header. Neither is exposed
    /// by the game, so the widget is located by walking the transform tree:
    /// from the description text upwards, the first sibling branch that owns a
    /// TMP label is the header.
    ///
    /// The button is a plain UGUI child of the dialog root (not a Juicy
    /// widget, so the panel layout never moves it) and is positioned every
    /// frame at the title's right edge. It shows the icon from TranslationIcon,
    /// tinted to a bright grey (white pixels with an alpha mask, so Image.color
    /// can dim or colour it).
    /// </summary>
    internal static class ServerDescriptionTranslation
    {
        private const float ScanInterval = 0.25f;
        private const float TextSyncInterval = 0.15f;
        private const float TitleRescanInterval = 1f;
        private const float ButtonSize = 52f;
        private const float IconSize = 40f;
        private const float RingDiameter = IconSize + 22f;

        private static readonly Color IconOn = new Color(1f, 1f, 1f, 1f);
        private static readonly Color IconHover = new Color(0.92f, 0.92f, 0.92f, 0.95f);
        private static readonly Color IconOff = new Color(0.55f, 0.55f, 0.55f, 0.62f);
        private static readonly Color IconError = new Color(1f, 0.4f, 0.4f, 1f);

        private static readonly FieldInfo DescriptionField =
            typeof(ServerBrowserDialogScript).GetField(
                "_descriptionText",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo ListControlField =
            typeof(ServerBrowserDialogScript).GetField(
                "_listControl",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static ServerBrowserDialogScript _dialog;
        private static TextWidget _descriptionWidget;
        private static TMP_Text _descriptionText;
        private static TMP_Text _titleText;

        private static RectTransform _buttonRoot;
        private static Image _buttonIcon;
        private static Canvas _canvas;

        private static PropertyInfo _selectedItemProperty;
        private static PropertyInfo _selectedNameProperty;
        private static TMP_Text _nameText;
        private static Widget _nameRowWidget;
        private static object _hookedList;
        private static Delegate _originalCreateListItem;
        private static string _nameOriginal;
        private static string _nameTranslation;
        private static string _pendingName;

        private static float _nextScan;
        private static float _nextTextSync;
        private static float _nextTitleRescan;
        private static float _errorUntil;
        private static float _nextNameDiag;
        private static float _nextRepaintLog;

        /// <summary>
        /// Row widget -> original server name, recorded by the CreateListItem
        /// hook. ListControl.UpdateView repaints row texts and the list is the
        /// only place that knows the clean original name of each row (the
        /// visible text may already be a translation), so the translation has
        /// to be re-applied from this table on every repaint and every frame.
        /// </summary>
        private static readonly Dictionary<Widget, string> RowNames =
            new Dictionary<Widget, string>();

        /// <summary>Cached row TMPs; rebuilt periodically so the per-frame repaint does not allocate.</summary>
        private static TMP_Text[] _listTmpCache;
        private static float _nextListTmpScan;

        private sealed class PrefetchItem
        {
            public string Text;
            public bool IsName;
        }

        private static readonly List<PrefetchItem> PrefetchPending =
            new List<PrefetchItem>();
        private static readonly HashSet<string> PrefetchSeen =
            new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> PrefetchInFlight =
            new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> PrefetchNameInFlight =
            new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> TranslatedNames =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static float _nextPrefetchScan;
        private static float _nextPrefetchEnqueue;
        private static readonly DoubleClickDetector RightDoubleClick =
            new DoubleClickDetector();

        /// <summary>Button state: false = original description, true = translation.</summary>
        private static bool _translate;

        /// <summary>Original description of the currently selected server.</summary>
        private static string _original;

        /// <summary>Translation of <see cref="_original"/> once it arrives.</summary>
        private static string _translation;

        /// <summary>Original text handed to the translation service and not answered yet.</summary>
        private static string _pendingOriginal;

        /// <summary>
        /// Results that belong to descriptions we are no longer showing. They
        /// still have to be consumed so the chat handlers never mistake them
        /// for chat messages (a failure would register a phantom chat state).
        /// </summary>
        private static readonly List<string> Abandoned = new List<string>();

        public static void Install(Harmony harmony)
        {
            try
            {
                var target = AccessTools.Method(
                    typeof(ServerBrowserDialogScript), "UpdateSelectedStatus");
                if (target == null)
                {
                    SimpleTranslationPlugin.Log?.LogWarning(
                        "server description: UpdateSelectedStatus not found, relying on polling");
                }
                else
                {
                    var postfix = AccessTools.Method(
                        typeof(ServerDescriptionTranslation), nameof(UpdateSelectedStatusPostfix));
                    harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                    SimpleTranslationPlugin.DebugLog(
                        "server description: patched " + target.DeclaringType?.Name + "::" + target.Name);
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: patch failed: " + ex);
            }

            // ListControl.UpdateView calls CreateListItem for every visible row
            // on each repaint, which resets the server name text. Re-apply the
            // name translation after each view update.
            try
            {
                var listType = typeof(ServerBrowserDialogScript)
                    .GetField("_listControl", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.FieldType;
                var updateView = listType != null
                    ? AccessTools.Method(listType, "UpdateView")
                    : null;
                if (updateView != null)
                {
                    var postfix = AccessTools.Method(
                        typeof(ServerDescriptionTranslation), nameof(UpdateViewPostfix));
                    harmony.Patch(updateView, postfix: new HarmonyMethod(postfix));
                    SimpleTranslationPlugin.DebugLog(
                        "server description: patched " + listType.Name + "::UpdateView");
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: list patch failed: " + ex);
            }
        }

        /// <summary>
        /// Consumes a translation result that belongs to the server description.
        /// Returns true when the result was ours, so the chat handlers do not
        /// register a failure state for a message that does not exist.
        /// </summary>
        public static bool TryAccept(TranslationResult result)
        {
            if (result.IsReverse)
            {
                return false;
            }

            var isName = !string.IsNullOrEmpty(_pendingName) &&
                         string.Equals(result.Original, _pendingName, StringComparison.Ordinal);
            var isDescription = !string.IsNullOrEmpty(_pendingOriginal) &&
                                string.Equals(
                                    result.Original, _pendingOriginal, StringComparison.Ordinal);
            if (!isName && !isDescription)
            {
                if (PrefetchInFlight.Remove(result.Original))
                {
                    var wasName = PrefetchNameInFlight.Remove(result.Original);
                    if (result.IsFailure)
                    {
                        SimpleTranslationPlugin.DebugLog(
                            "server description: prefetch failed: " + result.Error);
                        return true;
                    }

                    if (string.Equals(result.Original, _original, StringComparison.Ordinal))
                    {
                        _translation = result.Translation;
                        if (_translate)
                        {
                            SetText(_translation);
                            TranslationRing.Hide(_buttonRoot);
                        }
                    }
                    else if (string.Equals(
                                 result.Original, _nameOriginal, StringComparison.Ordinal))
                    {
                        _nameTranslation = result.Translation;
                        TranslatedNames[result.Original] = result.Translation;
                        if (_translate)
                        {
                            EnsureNameShown();
                            RepaintNames();
                            TranslationRing.Hide(_buttonRoot);
                        }
                    }
                    else if (wasName)
                    {
                        TranslatedNames[result.Original] = result.Translation;
                        RepaintNames();
                        RepaintList();
                    }

                    return true;
                }

                // Late result for a server that is no longer selected: consume
                // it without applying, so it does not leak into the chat path.
                var index = Abandoned.IndexOf(result.Original);
                if (index >= 0)
                {
                    Abandoned.RemoveAt(index);
                }

                return index >= 0;
            }

            PrefetchInFlight.Remove(result.Original);
            PrefetchNameInFlight.Remove(result.Original);

            if (isName)
            {
                _pendingName = null;
            }
            else
            {
                _pendingOriginal = null;
                Abandoned.Remove(result.Original);
            }

            if (result.IsFailure)
            {
                if (isName)
                {
                    _nameTranslation = null;
                }
                else
                {
                    _translation = null;
                }

                _errorUntil = Time.unscaledTime + 3f;
                RestoreOriginal();
                TranslationRing.ShowFailure(_buttonRoot, RingDiameter, 10f, result.Error);
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: translate failed: " + result.Error);
                return true;
            }

            if (isName)
            {
                _nameTranslation = result.Translation;
                TranslatedNames[result.Original] = result.Translation;
                SimpleTranslationPlugin.DebugLog(
                    "server description name: [" + result.Original + "] => ["
                    + result.Translation + "]");
                if (_translate)
                {
                    EnsureNameShown();
                    RepaintNames();
                    RepaintList();
                }

                if (string.IsNullOrEmpty(_pendingOriginal) &&
                    string.IsNullOrEmpty(_pendingName))
                {
                    TranslationRing.Hide(_buttonRoot);
                }

                return true;
            }

            _translation = result.Translation;
            SimpleTranslationPlugin.DebugLog(
                "server description: [" + result.Original + "] => [" + result.Translation + "]");

            // The player may have selected another server while the request was
            // in flight. Compare against the game's own RichText (which our
            // Text writes never touch) instead of the visible TMP text, so a
            // translation that arrives late is never stamped onto a different
            // server whose description is currently on screen.
            var stillSame = string.Equals(
                ReadOriginalText(), result.Original, StringComparison.Ordinal);
            if (_translate && stillSame && ReadText() != _translation)
            {
                SetText(_translation);
            }

            if (string.IsNullOrEmpty(_pendingOriginal) &&
                string.IsNullOrEmpty(_pendingName))
            {
                TranslationRing.Hide(_buttonRoot);
            }

            return true;
        }

        /// <summary>
        /// Runs in LateUpdate, after ListControl.UpdateView has repainted the
        /// visible rows (it calls CreateListItem for every row and resets the
        /// server name to the original text). Writing the translation here
        /// makes it the text that is actually rendered this frame.
        /// </summary>
        public static void LateTick()
        {
            try
            {
                var settings = SimpleTranslationPlugin.Settings;
                if (settings == null ||
                    !settings.OtherTranslationEnabled.Value ||
                    !settings.ServerDescriptionTranslation.Value)
                {
                    return;
                }

                if (!_translate || _buttonRoot == null || _dialog == null ||
                    _dialog.gameObject == null ||
                    !_dialog.gameObject.activeInHierarchy)
                {
                    return;
                }

                // ListControl repaints the row texts in Update, so the name
                // translations have to be written again here (LateUpdate), every
                // frame, before rendering. Writing only once when a result
                // arrived left every row showing the original name until the
                // list happened to rebuild.
                EnsureNameShown();
                RepaintRowNames();
                RepaintNames();
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: late name sync failed: " + ex);
            }
        }

        public static void Tick()
        {
            try
            {
                var settings = SimpleTranslationPlugin.Settings;
                var enabled = settings != null &&
                              settings.OtherTranslationEnabled.Value &&
                              settings.ServerDescriptionTranslation.Value;

                if (!enabled)
                {
                    if (_translate || !string.IsNullOrEmpty(_translation))
                    {
                        RestoreOriginal();
                    }

                    HideButton();
                    return;
                }

                if (!EnsureDialog() || !EnsureDescription() || !IsVisible())
                {
                    HideButton();
                    return;
                }

                EnsureListHook();

                if (Time.unscaledTime >= _nextTextSync)
                {
                    _nextTextSync = Time.unscaledTime + TextSyncInterval;
                    SyncText();
                }

                PrefetchTick();
                EnsureButton();
                UpdateButton();
                PollClick();
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: tick failed: " + ex);
            }
        }

        // ------------------------------------------------------------ widgets

        /// <summary>Removes the injected button and the translation when the plugin unloads.</summary>
        public static void Shutdown()
        {
            try
            {
                RestoreOriginal();
                if (_buttonRoot != null && _buttonRoot.gameObject != null)
                {
                    UnityEngine.Object.Destroy(_buttonRoot.gameObject);
                }
            }
            catch
            {
                // ignored
            }

            _buttonRoot = null;
            _buttonIcon = null;
            _canvas = null;
            _titleText = null;
            _original = null;
            _translation = null;
            _pendingOriginal = null;
            _nameText = null;
            _nameOriginal = null;
            _nameTranslation = null;
            _pendingName = null;
            _translate = false;
            Abandoned.Clear();
            RestoreListHook();
            TranslationRing.ClearAll();
            ResetDialog();
        }

        private static bool EnsureDialog()
        {
            if (_dialog != null && _dialog.gameObject != null)
            {
                return true;
            }

            if (Time.unscaledTime < _nextScan)
            {
                return false;
            }

            _nextScan = Time.unscaledTime + ScanInterval;
            ResetDialog();

            try
            {
                var all = Resources.FindObjectsOfTypeAll<ServerBrowserDialogScript>();
                ServerBrowserDialogScript fallback = null;
                for (var i = 0; i < all.Length; i++)
                {
                    var dialog = all[i];
                    if (dialog == null || dialog.gameObject == null)
                    {
                        continue;
                    }

                    if (dialog.gameObject.activeInHierarchy)
                    {
                        AdoptDialog(dialog);
                        return true;
                    }

                    if (fallback == null)
                    {
                        fallback = dialog;
                    }
                }

                if (fallback != null)
                {
                    AdoptDialog(fallback);
                    return true;
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: dialog scan failed: " + ex);
            }

            return false;
        }

        private static void AdoptDialog(ServerBrowserDialogScript dialog)
        {
            if (!ReferenceEquals(_dialog, dialog))
            {
                ResetDialog();
            }

            _dialog = dialog;
        }

        private static void ResetDialog()
        {
            _dialog = null;
            _descriptionWidget = null;
            _descriptionText = null;
            _titleText = null;
            _buttonRoot = null;
            _buttonIcon = null;
            _canvas = null;
            _nameText = null;
            _nameOriginal = null;
            _nameTranslation = null;
            _pendingName = null;
            PrefetchPending.Clear();
            PrefetchSeen.Clear();
            PrefetchInFlight.Clear();
            PrefetchNameInFlight.Clear();
            TranslatedNames.Clear();
            RowNames.Clear();
            _listTmpCache = null;
            _nextTitleRescan = 0f;
        }

        private static bool EnsureDescription()
        {
            if (_descriptionWidget != null && _descriptionText != null &&
                _descriptionText.gameObject != null)
            {
                return true;
            }

            if (_dialog == null)
            {
                return false;
            }

            try
            {
                _descriptionWidget = DescriptionField?.GetValue(_dialog) as TextWidget;
                if (_descriptionWidget == null)
                {
                    return false;
                }

                _descriptionText = _descriptionWidget.TextMeshPro;
                if (_descriptionText == null)
                {
                    _descriptionText = _descriptionWidget.GetComponent<TMP_Text>();
                }

                if (_descriptionText == null)
                {
                    _descriptionText = _descriptionWidget.GetComponentInChildren<TMP_Text>(true);
                }

                _titleText = null;
                _nextTitleRescan = 0f;
                return _descriptionText != null;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: widget lookup failed: " + ex);
                return false;
            }
        }

        private static bool IsVisible()
        {
            return _dialog != null &&
                   _dialog.gameObject != null &&
                   _dialog.gameObject.activeInHierarchy &&
                   _descriptionText != null &&
                   _descriptionText.gameObject != null &&
                   _descriptionText.gameObject.activeInHierarchy;
        }

        private static string ReadText()
        {
            try
            {
                if (_descriptionWidget != null)
                {
                    var text = _descriptionWidget.Text;
                    if (!string.IsNullOrEmpty(text))
                    {
                        return text;
                    }
                }

                return _descriptionText != null ? _descriptionText.text : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// The description as the game last wrote it. TextWidget.RichText is
        /// stored in its own field (the game's set_RichText writes both that
        /// field and the TMP text); our translation is written through
        /// TextWidget.Text, which only updates TMP.text. Reading RichText is
        /// therefore the only reliable way to tell "same server refreshed"
        /// from "another server selected" while a translation is on screen.
        /// </summary>
        private static string ReadOriginalText()
        {
            try
            {
                if (_descriptionWidget != null)
                {
                    var rich = _descriptionWidget.RichText;
                    if (!string.IsNullOrEmpty(rich))
                    {
                        return rich;
                    }
                }
            }
            catch
            {
                // fall through to the visible text
            }

            return ReadText();
        }

        private static void SetText(string text)
        {
            if (_descriptionText == null)
            {
                return;
            }

            try
            {
                if (_descriptionWidget != null)
                {
                    _descriptionWidget.Text = text;
                }

                if (_descriptionText.text != text)
                {
                    _descriptionText.text = text;
                }

            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: setting text failed: " + ex);
            }
        }

        // -------------------------------------------------------------- state

        private static void SyncText()
        {
            SyncName();

            // Compare the game's own RichText, not the visible TMP text: after
            // a translation the visible text is ours, so comparing it made a
            // different server's description look unchanged and kept the old
            // translation on screen.
            var original = ReadOriginalText();
            if (string.IsNullOrEmpty(original))
            {
                HideButton();
                return;
            }

            var translations = SimpleTranslationPlugin.Translations;

            if (!string.Equals(original, _original, StringComparison.Ordinal))
            {
                _original = original;
                _translation = null;
                if (!string.IsNullOrEmpty(_pendingOriginal))
                {
                    Abandoned.Add(_pendingOriginal);
                    if (Abandoned.Count > 16)
                    {
                        Abandoned.RemoveAt(0);
                    }

                    _pendingOriginal = null;
                }

                // The description is already translated by the background
                // prefetch when the player switches servers, so show it at
                // once instead of starting another request.
                if (_translate && translations != null &&
                    translations.TryGetVisible(original, out var cached) &&
                    !string.IsNullOrWhiteSpace(cached))
                {
                    _translation = cached;
                }
                else if (_translate)
                {
                    StartTranslate();
                }
            }
            else if (_translate && string.IsNullOrEmpty(_translation) &&
                     translations != null &&
                     translations.TryGetVisible(original, out var cached) &&
                     !string.IsNullOrWhiteSpace(cached))
            {
                _translation = cached;
            }

            if (_translate && !string.IsNullOrEmpty(_translation) &&
                ReadText() != _translation)
            {
                SetText(_translation);
            }
        }

        private static void StartTranslate()
        {
            if (string.IsNullOrWhiteSpace(_original) ||
                LanguageFilter.IsExcluded(_original))
            {
                return;
            }

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return;
            }

            if (translations.TryGetVisible(_original, out var cached) &&
                !string.IsNullOrWhiteSpace(cached))
            {
                _translation = cached;
                if (_translate)
                {
                    SetText(cached);
                }

                return;
            }

            SimpleTranslationPlugin.DebugLog(
                "server description: enqueue '" + _original + "'");
            if (!translations.Enqueue(_original))
            {
                return;
            }

            _pendingOriginal = _original;
            TranslationRing.ShowSpinner(_buttonRoot, RingDiameter, 10f);
        }

        private static void Toggle()
        {
            // Bring _original in sync with the widget first: the player may
            // have clicked within the 0.15s polling window after selecting a
            // different server, and the stale translation must not be stamped
            // onto the new description.
            SyncText();

            _translate = !_translate;
            if (_translate)
            {
                if (!string.IsNullOrEmpty(_translation))
                {
                    if (ReadText() != _translation)
                    {
                        SetText(_translation);
                    }
                }
                else
                {
                    StartTranslate();
                }

                if (!string.IsNullOrEmpty(_nameTranslation))
                {
                    EnsureNameShown();
                }
                else
                {
                    StartName();
                }

                RepaintNames();
                RepaintList();
                SimpleTranslationPlugin.DebugLog("server description: translate on");
            }
            else
            {
                RestoreOriginal();
                SimpleTranslationPlugin.DebugLog("server description: translate off");
            }
        }

        private static void RestoreOriginal()
        {
            _translate = false;
            TranslationRing.Hide(_buttonRoot);
            RestoreName();
            RestoreAllNames();
            RepaintList();

            if (_descriptionText == null || string.IsNullOrEmpty(_original))
            {
                return;
            }

            if (ReadText() != _original)
            {
                SetText(_original);
            }
        }

        /// <summary>
        /// Right double click on the button: force fresh translations for the
        /// currently selected server, name and description both. The button is
        /// switched on so the refreshed translation becomes visible.
        /// </summary>
        private static void RetranslateSelected()
        {
            SyncText();
            _translate = true;
            _errorUntil = 0f;

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return;
            }

            var started = false;

            if (IsTranslatable(_original))
            {
                if (ReadText() != _original)
                {
                    SetText(_original);
                }

                _translation = null;
                if (translations.Retranslate(_original))
                {
                    _pendingOriginal = _original;
                    started = true;
                }
                else if (translations.IsInFlight(_original))
                {
                    _pendingOriginal = _original;
                    started = true;
                }
            }

            if (IsTranslatable(_nameOriginal))
            {
                // Put the row back to its original name so the new result can
                // replace it through the normal ApplyNameToWidget matching.
                RestoreName();
                _nameTranslation = null;
                TranslatedNames.Remove(_nameOriginal);
                if (translations.Retranslate(_nameOriginal))
                {
                    _pendingName = _nameOriginal;
                    started = true;
                }
                else if (translations.IsInFlight(_nameOriginal))
                {
                    _pendingName = _nameOriginal;
                    started = true;
                }
            }

            if (started)
            {
                TranslationRing.ShowSpinner(_buttonRoot, RingDiameter, 10f);
            }

            RepaintNames();
            RepaintList();
            SimpleTranslationPlugin.DebugLog(
                "server description: retranslate selected name='"
                + (_nameOriginal ?? string.Empty) + "'");
        }

        private static bool IsTranslatable(string text)
        {
            return !string.IsNullOrWhiteSpace(text) &&
                   !LanguageFilter.IsExcluded(text) &&
                   !TextFilter.ShouldSkip(text);
        }

        private static void SyncName()
        {
            var name = ReadSelectedName();
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            if (!string.Equals(name, _nameOriginal, StringComparison.Ordinal))
            {
                var changed = !string.IsNullOrEmpty(_nameOriginal);
                _nameOriginal = name;
                _nameTranslation = null;
                _pendingName = null;

                // A different server is selected. Drop the previous server's
                // description translation as well, so a short default
                // description can never keep the old server's text.
                if (changed)
                {
                    _original = null;
                    _translation = null;
                    _pendingOriginal = null;
                    _nameRowWidget = null;
                }

                RepaintList();

                if (_translate)
                {
                    var translations = SimpleTranslationPlugin.Translations;
                    if (translations != null &&
                        translations.TryGetVisible(name, out var cached) &&
                        !string.IsNullOrWhiteSpace(cached))
                    {
                        _nameTranslation = cached;
                    }
                    else
                    {
                        StartName();
                    }
                }
            }

            EnsureNameShown();
        }

        private static void StartName()
        {
            if (string.IsNullOrWhiteSpace(_nameOriginal) ||
                LanguageFilter.IsExcluded(_nameOriginal))
            {
                return;
            }

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return;
            }

            if (translations.TryGetVisible(_nameOriginal, out var cached) &&
                !string.IsNullOrWhiteSpace(cached))
            {
                _nameTranslation = cached;
                TranslatedNames[_nameOriginal] = cached;
                EnsureNameShown();
                RepaintNames();
                return;
            }

            if (!translations.Enqueue(_nameOriginal))
            {
                return;
            }

            _pendingName = _nameOriginal;
            TranslationRing.ShowSpinner(_buttonRoot, RingDiameter, 10f);
        }

        private static void EnsureNameShown()
        {
            if (!_translate)
            {
                return;
            }

            if (string.IsNullOrEmpty(_nameTranslation))
            {
                var prefetched = SimpleTranslationPlugin.Translations;
                if (prefetched == null ||
                    !prefetched.TryGetVisible(_nameOriginal, out var cached) ||
                    string.IsNullOrWhiteSpace(cached))
                {
                    return;
                }

                _nameTranslation = cached;
            }

            if (_nameRowWidget != null && _nameRowWidget.Rect != null &&
                ApplyNameToWidget(_nameRowWidget, _nameOriginal, _nameTranslation))
            {
                return;
            }

            if (_nameText == null || _nameText.gameObject == null ||
                !_nameText.gameObject.activeInHierarchy)
            {
                _nameText = FindNameText(_nameOriginal);
            }

            if (_nameText == null)
            {
                LogMissingName(_nameOriginal);
                return;
            }

            // The list recycles row widgets while scrolling; if this widget now
            // shows a different server, do not paint the translation over it.
            var current = _nameText.text;
            if (!string.Equals(current, _nameOriginal, StringComparison.Ordinal) &&
                !string.Equals(current, _nameTranslation, StringComparison.Ordinal))
            {
                _nameText = FindNameText(_nameOriginal);
                if (_nameText == null)
                {
                    LogMissingName(_nameOriginal);
                    return;
                }
            }

            if (_nameText.text != _nameTranslation)
            {
                WriteNameText(_nameTranslation);
            }
        }

        private static void RestoreName()
        {
            if (string.IsNullOrEmpty(_nameOriginal))
            {
                return;
            }

            if (_nameText == null || _nameText.gameObject == null ||
                !_nameText.gameObject.activeInHierarchy)
            {
                _nameText = FindNameText(_nameOriginal);
            }

            if (_nameText == null)
            {
                return;
            }

            var current = _nameText.text;
            if (current == _nameOriginal)
            {
                return;
            }

            if (!string.Equals(current, _nameTranslation, StringComparison.Ordinal))
            {
                _nameText = FindNameText(_nameOriginal);
                if (_nameText == null)
                {
                    return;
                }
            }

            if (_nameText.text != _nameOriginal)
            {
                WriteNameText(_nameOriginal);
            }
        }

        /// <summary>
        /// Name of the selected server, read from ListControl&lt;LobbyData&gt;.
        /// This is the game's own data (the list row text may currently show a
        /// translation), so it is also the identity used to reset the name
        /// translation when the selection changes.
        /// </summary>
        private static string ReadSelectedName()
        {
            try
            {
                var list = ListControlField?.GetValue(_dialog);
                if (list == null)
                {
                    return null;
                }

                var listType = list.GetType();
                if (_selectedItemProperty == null ||
                    _selectedItemProperty.DeclaringType != listType)
                {
                    _selectedItemProperty = listType.GetProperty("SelectedItem");
                }

                var item = _selectedItemProperty?.GetValue(list);
                if (item == null)
                {
                    return null;
                }

                var itemType = item.GetType();
                if (_selectedNameProperty == null ||
                    _selectedNameProperty.DeclaringType != itemType)
                {
                    _selectedNameProperty = itemType.GetProperty("Name");
                }

                return _selectedNameProperty?.GetValue(item) as string;
            }
            catch
            {
                return null;
            }
        }

        private static TMP_Text FindNameText(string name)
        {
            if (string.IsNullOrEmpty(name) || _dialog == null)
            {
                return null;
            }

            try
            {
                var list = ListControlField?.GetValue(_dialog);
                if (list == null)
                {
                    return null;
                }

                var rectProperty = list.GetType().GetProperty("Rect");
                var rect = rectProperty?.GetValue(list) as RectTransform;
                if (rect == null)
                {
                    return null;
                }

                var all = rect.GetComponentsInChildren<TMP_Text>(true);
                TMP_Text fallback = null;
                for (var i = 0; i < all.Length; i++)
                {
                    var tmp = all[i];
                    if (tmp == null || tmp == _descriptionText || tmp == _titleText ||
                        !tmp.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    var text = tmp.text;
                    var matchesOriginal = string.Equals(
                                               text, name, StringComparison.Ordinal) ||
                                           (!string.IsNullOrEmpty(text) &&
                                            text.IndexOf(name, StringComparison.Ordinal) >= 0);
                    var matchesTranslation = !string.IsNullOrEmpty(_nameTranslation) &&
                                             string.Equals(
                                                 text, _nameTranslation, StringComparison.Ordinal);
                    if (!matchesOriginal && !matchesTranslation)
                    {
                        continue;
                    }

                    if (IsSelectedRow(tmp.transform, rect))
                    {
                        return tmp;
                    }

                    if (fallback == null)
                    {
                        fallback = tmp;
                    }
                }

                return fallback;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: name lookup failed: " + ex);
                return null;
            }
        }

        private static bool IsSelectedRow(Transform node, RectTransform listRoot)
        {
            while (node != null)
            {
                var widget = node.GetComponent<Widget>();
                if (widget != null &&
                    (widget.IsSelected || widget.HasClass("list-item-selected")))
                {
                    return true;
                }

                if (node == listRoot)
                {
                    break;
                }

                node = node.parent;
            }

            return false;
        }

        // ------------------------------------------------------------ prefetch

        /// <summary>
        /// While translation is enabled, translate every server in the list in
        /// the background (names and full descriptions). The currently selected
        /// server comes first: the sweep waits until its name/description
        /// requests have finished, or starts right away when nothing is
        /// selected. A small number of background requests keeps the worker
        /// pool busy without letting the queue grow without bound; they use
        /// the service's low-priority queue so interactive work jumps ahead.
        /// The spinner ring is not touched here; only a request for the
        /// currently selected server shows it.
        /// </summary>
        private static void PrefetchTick()
        {
            if (!_translate || _dialog == null)
            {
                return;
            }

            if (!SelectionResolved())
            {
                return;
            }

            if (Time.unscaledTime >= _nextPrefetchScan)
            {
                _nextPrefetchScan = Time.unscaledTime + 0.5f;
                CollectPrefetch();
            }

            if (Time.unscaledTime >= _nextPrefetchEnqueue)
            {
                _nextPrefetchEnqueue = Time.unscaledTime + 0.05f;
                DequeuePrefetch();
            }
        }

        private static int PrefetchTarget()
        {
            var service = SimpleTranslationPlugin.Translations;
            var concurrency = service != null ? Math.Max(1, service.Concurrency) : 4;
            return concurrency + 2;
        }

        /// <summary>
        /// True when the selected server's name/description are no longer
        /// waiting for a result. With no selection at all the background sweep
        /// is allowed immediately.
        /// </summary>
        private static bool SelectionResolved()
        {
            if (string.IsNullOrEmpty(_pendingName) &&
                string.IsNullOrEmpty(_pendingOriginal))
            {
                return true;
            }

            return string.IsNullOrEmpty(ReadSelectedName());
        }

        private static void CollectPrefetch()
        {
            var items = ReadLobbyItems();
            if (items == null)
            {
                return;
            }

            var lobbies = new List<object>();
            foreach (var lobby in items)
            {
                lobbies.Add(lobby);
            }

            // Names are short and show on every row: translate them before any
            // long description so the list visibly fills in quickly.
            for (var i = 0; i < lobbies.Count; i++)
            {
                var name = GetItemName(lobbies[i]);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    QueuePrefetch(name, true);
                }
            }

            for (var i = 0; i < lobbies.Count; i++)
            {
                var lobby = lobbies[i];
                var description = BuildLobbyDescription(lobby);
                if (!string.IsNullOrWhiteSpace(description))
                {
                    QueuePrefetch(description, false);
                }
            }
        }

        private static void QueuePrefetch(string text, bool isName)
        {
            if (string.IsNullOrWhiteSpace(text) || PrefetchSeen.Contains(text) ||
                PrefetchInFlight.Contains(text) || LanguageFilter.IsExcluded(text))
            {
                return;
            }

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return;
            }

            if (translations.TryGet(text, out _))
            {
                PrefetchSeen.Add(text);
                return;
            }

            PrefetchSeen.Add(text);
            PrefetchPending.Add(new PrefetchItem { Text = text, IsName = isName });
        }

        private static void DequeuePrefetch()
        {
            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return;
            }

            var target = PrefetchTarget();
            while (PrefetchPending.Count > 0 && PrefetchInFlight.Count < target)
            {
                var item = PrefetchPending[0];
                PrefetchPending.RemoveAt(0);
                if (string.IsNullOrEmpty(item.Text) ||
                    PrefetchInFlight.Contains(item.Text) ||
                    translations.TryGet(item.Text, out _))
                {
                    continue;
                }

                if (translations.EnqueueLow(item.Text))
                {
                    PrefetchInFlight.Add(item.Text);
                    if (item.IsName)
                    {
                        PrefetchNameInFlight.Add(item.Text);
                    }
                }
            }
        }

        private static System.Collections.IEnumerable ReadLobbyItems()
        {
            var list = ListControlField?.GetValue(_dialog);
            if (list == null)
            {
                return null;
            }

            try
            {
                return list.GetType().GetProperty("Items")?.GetValue(list)
                       as System.Collections.IEnumerable;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Rebuilds the text UpdateSelectedStatus writes into the description
        /// widget, so the prefetched translation hits the same cache key:
        /// "Game Version: x\n" + key: value lines + "\n" + description.
        /// </summary>
        private static string BuildLobbyDescription(object lobby)
        {
            if (lobby == null)
            {
                return null;
            }

            try
            {
                var type = lobby.GetType();
                var builder = new System.Text.StringBuilder();
                var version = type.GetProperty("ServerVersion")?.GetValue(lobby);
                builder.Append("Game Version: ");
                builder.Append(version != null ? version.ToString() : string.Empty);
                builder.Append('\n');

                var settings = type.GetProperty("Settings")?.GetValue(lobby)
                               as System.Collections.IEnumerable;
                if (settings != null)
                {
                    foreach (var entry in settings)
                    {
                        var entryType = entry.GetType();
                        builder.Append(entryType.GetProperty("Key")?.GetValue(entry));
                        builder.Append(": ");
                        builder.Append(entryType.GetProperty("Value")?.GetValue(entry));
                        builder.Append('\n');
                    }
                }

                var description = type.GetProperty("Description")?.GetValue(lobby) as string;
                if (!string.IsNullOrWhiteSpace(description))
                {
                    builder.Append('\n');
                    builder.Append(description);
                }

                return builder.ToString();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// ListControl calls CreateListItem for every row on each repaint and
        /// that delegate is what writes the row's name text. Wrapping it lets
        /// us substitute the translation at the exact moment the row is built,
        /// instead of racing the list from Update/LateUpdate. The row widget of
        /// the selected server is also remembered so a translation that arrives
        /// later can be written straight into that row.
        /// </summary>
        private static void EnsureListHook()
        {
            if (_dialog == null)
            {
                return;
            }

            var list = ListControlField?.GetValue(_dialog);
            if (list == null)
            {
                return;
            }

            if (ReferenceEquals(_hookedList, list) && _originalCreateListItem != null)
            {
                return;
            }

            try
            {
                var property = list.GetType().GetProperty("CreateListItem");
                if (property == null)
                {
                    return;
                }

                var current = property.GetValue(list) as Delegate;
                if (current == null)
                {
                    return;
                }

                var delegateType = property.PropertyType;
                var arguments = delegateType.IsGenericType
                    ? delegateType.GetGenericArguments()
                    : null;
                if (arguments == null || arguments.Length != 2)
                {
                    return;
                }

                var method = typeof(ServerDescriptionTranslation).GetMethod(
                    nameof(HookCreateListItem),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (method == null)
                {
                    return;
                }

                var wrapper = Delegate.CreateDelegate(
                    delegateType, method.MakeGenericMethod(arguments[1]));

                _originalCreateListItem = current;
                _hookedList = list;
                _nameRowWidget = null;
                property.SetValue(list, wrapper);
                SimpleTranslationPlugin.DebugLog(
                    "server description: hooked ListControl.CreateListItem");

                // The list was built before the hook was installed; repaint it
                // once so the wrapper runs for the rows that are already there
                // and records the selected row's widget.
                SyncName();
                RepaintList();
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: list hook failed: " + ex);
            }
        }

        /// <summary>
        /// Paints every list row whose current text has a cached translation.
        /// UpdateView alone does NOT re-run CreateListItem for rows that
        /// already exist, so relying on it left the first list paint
        /// untranslated until the game rebuilt the rows itself.
        /// </summary>
        private static void RepaintNames()
        {
            if (!_translate || _dialog == null)
            {
                return;
            }

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return;
            }

            var all = ListTexts();
            if (all == null)
            {
                return;
            }

            var painted = 0;
            for (var i = 0; i < all.Length; i++)
            {
                var tmp = all[i];
                if (tmp == null || tmp == _descriptionText || tmp == _titleText ||
                    !tmp.gameObject.activeInHierarchy)
                {
                    continue;
                }

                var text = tmp.text;
                if (string.IsNullOrEmpty(text) ||
                    !translations.TryGetVisible(text, out var translated) ||
                    string.IsNullOrWhiteSpace(translated) ||
                    string.Equals(text, translated, StringComparison.Ordinal))
                {
                    continue;
                }

                // Remember the name -> translation pair so RestoreAllNames can
                // find the original again when translation is switched off;
                // otherwise the rows keep the translated text until the list
                // is refreshed.
                TranslatedNames[text] = translated;

                var textWidget = tmp.GetComponent<TextWidget>();
                if (textWidget != null)
                {
                    textWidget.Text = translated;
                }
                else
                {
                    tmp.text = translated;
                }

                painted++;
            }

            if (Time.unscaledTime >= _nextRepaintLog)
            {
                _nextRepaintLog = Time.unscaledTime + 3f;
                SimpleTranslationPlugin.DebugLog(
                    "server description: repaint names scanned=" + all.Length
                    + " painted=" + painted);
            }
        }

        /// <summary>
        /// Re-applies the cached translation to every row recorded by the
        /// CreateListItem hook. This is the path that survives UpdateView
        /// repainting the rows (the visible text may not even match the cache
        /// key any more, e.g. already translated or carrying a prefix).
        /// </summary>
        private static void RepaintRowNames()
        {
            if (!_translate || RowNames.Count == 0)
            {
                return;
            }

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return;
            }

            foreach (var pair in RowNames)
            {
                var widget = pair.Key;
                if (widget == null || widget.Rect == null ||
                    !widget.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (translations.TryGetVisible(pair.Value, out var translated) &&
                    !string.IsNullOrWhiteSpace(translated))
                {
                    ApplyNameToWidget(widget, pair.Value, translated);
                }
            }
        }

        /// <summary>Writes the game's original name back into one recorded row.</summary>
        private static void RestoreNameInWidget(Widget widget, string name)
        {
            if (widget == null || widget.Rect == null ||
                !widget.gameObject.activeInHierarchy)
            {
                return;
            }

            try
            {
                var all = widget.Rect.GetComponentsInChildren<TMP_Text>(true);
                for (var i = 0; i < all.Length; i++)
                {
                    var tmp = all[i];
                    if (tmp == null || !tmp.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    var text = tmp.text;
                    if (string.IsNullOrEmpty(text) ||
                        string.Equals(text, name, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var translations = SimpleTranslationPlugin.Translations;
                    if (translations == null ||
                        !translations.TryGet(name, out var translated) ||
                        !string.Equals(text, translated, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var textWidget = tmp.GetComponent<TextWidget>();
                    if (textWidget != null)
                    {
                        textWidget.Text = name;
                    }
                    else
                    {
                        tmp.text = name;
                    }

                    return;
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: restoring row name failed: " + ex);
            }
        }

        /// <summary>Turns every painted name back into its original text.</summary>
        private static void RestoreAllNames()
        {
            if (_dialog == null)
            {
                return;
            }

            // Rows recorded by the CreateListItem hook know their own original
            // name, so restore them even when the visible text no longer
            // matches a cache key (e.g. it already shows the translation).
            foreach (var pair in RowNames)
            {
                RestoreNameInWidget(pair.Key, pair.Value);
            }

            if (TranslatedNames.Count == 0)
            {
                return;
            }

            var all = ListTexts();
            if (all == null)
            {
                return;
            }

            for (var i = 0; i < all.Length; i++)
            {
                var tmp = all[i];
                if (tmp == null || tmp == _descriptionText || tmp == _titleText ||
                    !tmp.gameObject.activeInHierarchy)
                {
                    continue;
                }

                var text = tmp.text;
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                string original = null;
                foreach (var pair in TranslatedNames)
                {
                    if (string.Equals(pair.Value, text, StringComparison.Ordinal))
                    {
                        original = pair.Key;
                        break;
                    }
                }

                if (original == null)
                {
                    continue;
                }

                var textWidget = tmp.GetComponent<TextWidget>();
                if (textWidget != null)
                {
                    textWidget.Text = original;
                }
                else
                {
                    tmp.text = original;
                }
            }
        }

        private static TMP_Text[] ListTexts()
        {
            if (_listTmpCache != null && Time.unscaledTime < _nextListTmpScan)
            {
                return _listTmpCache;
            }

            _nextListTmpScan = Time.unscaledTime + 0.5f;

            var list = ListControlField?.GetValue(_dialog);
            if (list == null)
            {
                _listTmpCache = null;
                return null;
            }

            try
            {
                var rect = list.GetType().GetProperty("Rect")?.GetValue(list)
                           as RectTransform;
                _listTmpCache = rect != null
                    ? rect.GetComponentsInChildren<TMP_Text>(true)
                    : null;
                return _listTmpCache;
            }
            catch
            {
                _listTmpCache = null;
                return null;
            }
        }

        /// <summary>
        /// Re-runs ListControl.UpdateView so the CreateListItem wrapper fires
        /// for the rows that already exist (the hook is installed after the
        /// server list was built).
        /// </summary>
        private static void RepaintList()
        {
            if (_hookedList == null)
            {
                return;
            }

            try
            {
                var updateView = _hookedList.GetType().GetMethod(
                    "UpdateView", BindingFlags.Instance | BindingFlags.NonPublic);
                updateView?.Invoke(_hookedList, null);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: list repaint failed: " + ex);
            }
        }

        private static void HookCreateListItem<TItem>(Widget widget, TItem item)
        {
            try
            {
                var original = _originalCreateListItem as Action<Widget, TItem>;
                original?.Invoke(widget, item);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: original CreateListItem failed: " + ex);
            }

            try
            {
                var name = GetItemName(item);
                if (widget == null || string.IsNullOrEmpty(name))
                {
                    return;
                }

                // Remember which original name this row widget shows. Rows are
                // pooled and recycled, so this is refreshed on every rebuild.
                RowNames[widget] = name;

                if (string.Equals(name, _nameOriginal, StringComparison.Ordinal))
                {
                    _nameRowWidget = widget;
                }

                if (!_translate)
                {
                    return;
                }

                var translations = SimpleTranslationPlugin.Translations;
                if (translations != null &&
                    translations.TryGet(name, out var translated) &&
                    !string.IsNullOrWhiteSpace(translated))
                {
                    ApplyNameToWidget(widget, name, translated);
                }
                else
                {
                    QueuePrefetch(name, true);
                }
            }
            catch
            {
                // never break the game's own row creation
            }
        }

        private static string GetItemName(object item)
        {
            if (item == null)
            {
                return null;
            }

            try
            {
                var type = item.GetType();
                var nameProperty = type.GetProperty("Name");
                if (nameProperty != null)
                {
                    return nameProperty.GetValue(item) as string;
                }

                // CreateListItem receives ListItem<T> (the row pool wrapper),
                // whose "ListItem" property holds the LobbyData.
                var wrappedProperty = type.GetProperty("ListItem");
                var data = wrappedProperty?.GetValue(item);
                return data?.GetType().GetProperty("Name")?.GetValue(data) as string;
            }
            catch
            {
                return null;
            }
        }

        private static bool ApplyNameToWidget(
            Widget widget, string name, string translation)
        {
            if (widget == null || string.IsNullOrEmpty(name) ||
                string.IsNullOrEmpty(translation))
            {
                return false;
            }

            try
            {
                var rect = widget.Rect;
                if (rect == null)
                {
                    return false;
                }

                var all = rect.GetComponentsInChildren<TMP_Text>(true);
                for (var i = 0; i < all.Length; i++)
                {
                    var tmp = all[i];
                    if (tmp == null || !tmp.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    var text = tmp.text;
                    if (string.IsNullOrEmpty(text))
                    {
                        continue;
                    }

                    // Already showing our translation. RepaintRowNames runs
                    // every frame, so finding the translated text is success,
                    // not a missing row.
                    if (string.Equals(text, translation, StringComparison.Ordinal))
                    {
                        _nameText = tmp;
                        return true;
                    }

                    if (!string.Equals(text, name, StringComparison.Ordinal) &&
                        text.IndexOf(name, StringComparison.Ordinal) < 0)
                    {
                        continue;
                    }

                    var textWidget = tmp.GetComponent<TextWidget>();
                    if (textWidget != null)
                    {
                        textWidget.Text = translation;
                    }
                    else
                    {
                        tmp.text = translation;
                    }

                    _nameText = tmp;
                    return true;
                }

                LogMissingName(name);
                return false;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: applying name to row failed: " + ex);
                return false;
            }
        }

        private static void RestoreListHook()
        {
            try
            {
                if (_hookedList != null && _originalCreateListItem != null)
                {
                    var property = _hookedList.GetType().GetProperty("CreateListItem");
                    property?.SetValue(_hookedList, _originalCreateListItem);
                }
            }
            catch
            {
                // ignored
            }

            _hookedList = null;
            _originalCreateListItem = null;
            _nameRowWidget = null;
            RowNames.Clear();
        }

        private static void LogMissingName(string name)
        {
            if (Time.unscaledTime < _nextNameDiag)
            {
                return;
            }

            _nextNameDiag = Time.unscaledTime + 2f;
            SimpleTranslationPlugin.DebugLog(
                "server description: name row not found for '" + name + "'");
        }

        private static void WriteNameText(string text)
        {
            if (_nameText == null)
            {
                return;
            }

            try
            {
                var widget = _nameText.GetComponent<TextWidget>();
                if (widget != null)
                {
                    widget.Text = text;
                }
                else
                {
                    _nameText.text = text;
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: setting name failed: " + ex);
            }
        }

        // ------------------------------------------------------------- button

        private static void EnsureButton()
        {
            if (_buttonRoot != null && _buttonRoot.gameObject != null)
            {
                return;
            }

            var root = _dialog != null ? _dialog.transform as RectTransform : null;
            if (root == null)
            {
                return;
            }

            var go = new GameObject("SimpleTranslationServerDescButton");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(root, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(ButtonSize, ButtonSize);

            var iconGo = new GameObject("Icon");
            var iconRect = iconGo.AddComponent<RectTransform>();
            iconRect.SetParent(rect, false);
            iconRect.anchorMin = new Vector2(0.5f, 0.5f);
            iconRect.anchorMax = new Vector2(0.5f, 0.5f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.sizeDelta = new Vector2(IconSize, IconSize);

            _buttonIcon = iconGo.AddComponent<Image>();
            _buttonIcon.sprite = LoadIcon();
            _buttonIcon.preserveAspect = true;
            _buttonIcon.raycastTarget = false;

            _buttonRoot = rect;
            _buttonRoot.gameObject.SetActive(true);
            _buttonRoot.SetAsLastSibling();
            _canvas = rect.GetComponentInParent<Canvas>();
            _nextTitleRescan = 0f;

            SimpleTranslationPlugin.DebugLog("server description: button created");
        }

        private static void HideButton()
        {
            if (_buttonRoot != null && _buttonRoot.gameObject != null &&
                _buttonRoot.gameObject.activeSelf)
            {
                _buttonRoot.gameObject.SetActive(false);
            }
        }

        private static void UpdateButton()
        {
            if (_buttonRoot == null || _buttonRoot.gameObject == null)
            {
                return;
            }

            if (!_buttonRoot.gameObject.activeSelf)
            {
                _buttonRoot.gameObject.SetActive(true);
            }

            if (_titleText == null || _titleText.gameObject == null ||
                !_titleText.gameObject.activeInHierarchy ||
                Time.unscaledTime >= _nextTitleRescan)
            {
                _nextTitleRescan = Time.unscaledTime + TitleRescanInterval;
                _titleText = FindTitle();
            }

            if (_titleText == null)
            {
                HideButton();
                return;
            }

            var titleRect = _titleText.rectTransform;

            // Anchor the button to the right edge of the description header
            // bar (the title is a single stretched Text, so its parent owns
            // the usable right edge), not right after the title text.
            var headerRect = titleRect.parent as RectTransform;
            if (headerRect == null)
            {
                headerRect = titleRect;
            }

            var world = headerRect.TransformPoint(new Vector3(
                headerRect.rect.xMax - ButtonSize * 0.5f - 8f,
                headerRect.rect.center.y,
                0f));
            _buttonRoot.position = world;
            if (_buttonRoot.GetSiblingIndex() != _buttonRoot.parent.childCount - 1)
            {
                _buttonRoot.SetAsLastSibling();
            }

            var hover = RectTransformUtility.RectangleContainsScreenPoint(
                _buttonRoot, Input.mousePosition, GetCamera());
            TranslationRing.UpdatePosition(_buttonRoot);

            if (_buttonIcon != null)
            {
                if (_errorUntil > Time.unscaledTime)
                {
                    _buttonIcon.color = IconError;
                }
                else if (_translate)
                {
                    _buttonIcon.color = IconOn;
                }
                else
                {
                    _buttonIcon.color = hover ? IconHover : IconOff;
                }
            }
        }

        /// <summary>
        /// The header label sits in a sibling branch of the scroll view that
        /// owns the description text. Walk up from the description and return
        /// the first visible TMP label outside the current branch, so the
        /// lookup does not depend on the (localized) title string.
        /// </summary>
        private static TMP_Text FindTitle()
        {
            if (_descriptionText == null)
            {
                return null;
            }

            var current = _descriptionText.transform;
            for (var depth = 0; depth < 10 && current != null; depth++)
            {
                var parent = current.parent;
                if (parent == null)
                {
                    break;
                }

                for (var i = 0; i < parent.childCount; i++)
                {
                    var child = parent.GetChild(i);
                    if (child == current || child.IsChildOf(current))
                    {
                        continue;
                    }

                    var label = child.GetComponentInChildren<TMP_Text>(true);
                    if (label != null && label != _descriptionText &&
                        label.gameObject != null &&
                        label.gameObject.activeInHierarchy &&
                        !string.IsNullOrWhiteSpace(label.text))
                    {
                        return label;
                    }
                }

                if (_dialog != null && parent == _dialog.transform)
                {
                    break;
                }

                current = parent;
            }

            return null;
        }

        private static Camera GetCamera()
        {
            var canvas = _canvas;
            if (canvas == null && _buttonRoot != null)
            {
                canvas = _buttonRoot.GetComponentInParent<Canvas>();
                _canvas = canvas;
            }

            if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                return canvas.worldCamera;
            }

            return null;
        }

        private static void PollClick()
        {
            var left = Input.GetMouseButtonDown(0);
            var right = Input.GetMouseButtonDown(1);
            if (!left && !right)
            {
                return;
            }

            if (_buttonRoot == null || _buttonRoot.gameObject == null ||
                !_buttonRoot.gameObject.activeInHierarchy)
            {
                return;
            }

            var mouse = Input.mousePosition;
            if (!RectTransformUtility.RectangleContainsScreenPoint(
                    _buttonRoot, mouse, GetCamera()))
            {
                if (right)
                {
                    RightDoubleClick.Reset();
                }

                return;
            }

            if (left)
            {
                Toggle();
            }
            else if (RightDoubleClick.IsDouble(_buttonRoot, mouse))
            {
                RetranslateSelected();
            }
        }

        // --------------------------------------------------------------- icon

        private static Sprite LoadIcon()
        {
            return TranslationIcon.Get();
        }

        // --------------------------------------------------------------- patch

        private static void UpdateViewPostfix(object __instance)
        {
            try
            {
                if (!_translate || _dialog == null)
                {
                    return;
                }

                var list = ListControlField?.GetValue(_dialog);
                if (!ReferenceEquals(list, __instance))
                {
                    return;
                }

                // UpdateView resets every row text (and may re-run
                // CreateListItem). Re-apply the names immediately so the frame
                // that repaints the list never shows the original names.
                EnsureNameShown();
                RepaintRowNames();
                RepaintNames();
            }
            catch
            {
                // never break the game's own list update
            }
        }

        private static void UpdateSelectedStatusPostfix(object __instance)
        {
            try
            {
                var dialog = __instance as ServerBrowserDialogScript;
                if (dialog == null)
                {
                    return;
                }

                if (!ReferenceEquals(dialog, _dialog))
                {
                    AdoptDialog(dialog);
                }

                if (!EnsureDescription())
                {
                    return;
                }

                // The game just repainted the description. SyncText compares
                // RichText (the game's own copy), so a selection change resets
                // the old translation immediately instead of leaving server A's
                // text on server B, and the same-server repaint restores the
                // translation right away (no 0.15s flash of the original).
                SyncText();
            }
            catch
            {
                // A failed postfix must never break the game's own update.
            }
        }
    }
}
