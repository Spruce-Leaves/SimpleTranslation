using System;
using System.Reflection;
using Assets.Scripts.Flight.UI.Panels;
using HarmonyLib;
using Jundroo.Juicy.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Translates the server name and description on the in-flight
    /// "Server Settings" panel (MultiplayerSettingsPanelScript).
    ///
    /// The panel XML has a "Server Name" label plus the read-only value widget
    /// "server-name-text" (TextWidget) and the editable
    /// "server-description-input" (InputWidget). The button is injected at the
    /// right of the Server Name label and toggles both fields, mirroring the
    /// server-browser description button.
    ///
    /// The description of the current server is written back by
    /// UpdateFromSteamLobbyData whenever the lobby data refreshes; the postfix
    /// restores the translation. Writing our translation into the input field
    /// must not be saved as the server description, so OnServerDescriptionChanged
    /// (fired by the input's OnEndEdit) is skipped while the field shows our
    /// translation instead of the user's text.
    /// </summary>
    internal static class MultiplayerSettingsTranslation
    {
        private const float ButtonSize = 26f;
        private const float IconSize = 20f;
        private const float RingDiameter = IconSize + 22f;
        private const float ScanInterval = 1f;

        private static readonly Color IconOn = new Color(1f, 1f, 1f, 1f);
        private static readonly Color IconHover = new Color(0.92f, 0.92f, 0.92f, 0.95f);
        private static readonly Color IconOff = new Color(0.55f, 0.55f, 0.55f, 0.62f);
        private static readonly Color IconError = new Color(1f, 0.4f, 0.4f, 1f);

        private static readonly FieldInfo NameWidgetField =
            typeof(MultiplayerSettingsPanelScript).GetField(
                "_serverNameTextWidget",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo DescriptionWidgetField =
            typeof(MultiplayerSettingsPanelScript).GetField(
                "_serverDescriptionWidget",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static MultiplayerSettingsPanelScript _panel;
        private static TextWidget _nameWidget;
        private static TMP_Text _nameText;
        private static TMP_Text _nameLabel;
        private static InputWidget _descriptionWidget;

        private static RectTransform _buttonRoot;
        private static Image _buttonIcon;

        private static float _nextScan;
        private static float _nextSync;
        private static float _errorUntil;
        private static readonly DoubleClickDetector RightDoubleClick =
            new DoubleClickDetector();

        private static bool _translate;
        private static string _nameOriginal;
        private static string _nameTranslation;
        private static string _pendingName;
        private static string _descriptionOriginal;
        private static string _descriptionTranslation;
        private static string _pendingDescription;

        public static void Install(Harmony harmony)
        {
            try
            {
                var refresh = AccessTools.Method(
                    typeof(MultiplayerSettingsPanelScript), "UpdateFromSteamLobbyData");
                if (refresh != null)
                {
                    harmony.Patch(
                        refresh,
                        postfix: new HarmonyMethod(
                            AccessTools.Method(
                                typeof(MultiplayerSettingsTranslation),
                                nameof(UpdateFromSteamLobbyDataPostfix))));
                }

                var changed = AccessTools.Method(
                    typeof(MultiplayerSettingsPanelScript), "OnServerDescriptionChanged");
                if (changed != null)
                {
                    harmony.Patch(
                        changed,
                        prefix: new HarmonyMethod(
                            AccessTools.Method(
                                typeof(MultiplayerSettingsTranslation),
                                nameof(OnServerDescriptionChangedPrefix))));
                }

                SimpleTranslationPlugin.DebugLog("server settings: patches installed");
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server settings: install failed: " + ex);
            }
        }

        public static void Tick()
        {
            try
            {
                var settings = SimpleTranslationPlugin.Settings;
                var enabled = settings != null &&
                              settings.OtherTranslationEnabled.Value &&
                              settings.MultiplayerSettingsTranslation.Value;

                if (!enabled)
                {
                    if (_translate || !string.IsNullOrEmpty(_nameTranslation) ||
                        !string.IsNullOrEmpty(_descriptionTranslation))
                    {
                        Restore();
                    }

                    HideButton();
                    return;
                }

                if (!EnsurePanel() || !EnsureWidgets() || !IsVisible())
                {
                    HideButton();
                    return;
                }

                if (Time.unscaledTime >= _nextSync)
                {
                    _nextSync = Time.unscaledTime + 0.15f;
                    SyncText();
                }

                EnsureButton();
                UpdateButton();
                PollClick();
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server settings: tick failed: " + ex);
            }
        }

        // ------------------------------------------------------------ widgets

        private static bool EnsurePanel()
        {
            if (_panel != null && _panel.gameObject != null)
            {
                return true;
            }

            if (Time.unscaledTime < _nextScan)
            {
                return false;
            }

            _nextScan = Time.unscaledTime + ScanInterval;
            _panel = null;
            _nameWidget = null;
            _nameText = null;
            _nameLabel = null;
            _descriptionWidget = null;
            _buttonRoot = null;
            _buttonIcon = null;

            try
            {
                var all = Resources.FindObjectsOfTypeAll<MultiplayerSettingsPanelScript>();
                MultiplayerSettingsPanelScript fallback = null;
                for (var i = 0; i < all.Length; i++)
                {
                    var panel = all[i];
                    if (panel == null || panel.gameObject == null)
                    {
                        continue;
                    }

                    if (panel.gameObject.activeInHierarchy)
                    {
                        _panel = panel;
                        return true;
                    }

                    if (fallback == null)
                    {
                        fallback = panel;
                    }
                }

                _panel = fallback;
                return _panel != null;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server settings: panel scan failed: " + ex);
                return false;
            }
        }

        private static bool EnsureWidgets()
        {
            if (_nameWidget != null && _nameText != null &&
                _nameText.gameObject != null && _descriptionWidget != null)
            {
                return true;
            }

            if (_panel == null)
            {
                return false;
            }

            try
            {
                _nameWidget = NameWidgetField?.GetValue(_panel) as TextWidget;
                _descriptionWidget = DescriptionWidgetField?.GetValue(_panel) as InputWidget;
                if (_nameWidget == null || _descriptionWidget == null)
                {
                    return false;
                }

                _nameText = _nameWidget.TextMeshPro;
                if (_nameText == null)
                {
                    _nameText = _nameWidget.GetComponent<TMP_Text>();
                }

                _nameLabel = null;
                return _nameText != null;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server settings: widget lookup failed: " + ex);
                return false;
            }
        }

        private static bool IsVisible()
        {
            return _panel != null && _panel.gameObject != null &&
                   _panel.gameObject.activeInHierarchy &&
                   _nameText != null && _nameText.gameObject != null &&
                   _nameText.gameObject.activeInHierarchy;
        }

        private static string ReadName()
        {
            try
            {
                return _nameWidget != null ? _nameWidget.Text : null;
            }
            catch
            {
                return null;
            }
        }

        private static void WriteName(string text)
        {
            try
            {
                if (_nameWidget != null)
                {
                    _nameWidget.Text = text;
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server settings: setting name failed: " + ex);
            }
        }

        private static string ReadDescription()
        {
            try
            {
                return _descriptionWidget != null ? _descriptionWidget.Text : null;
            }
            catch
            {
                return null;
            }
        }

        private static void WriteDescription(string text)
        {
            try
            {
                if (_descriptionWidget != null)
                {
                    _descriptionWidget.Text = text;
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server settings: setting description failed: " + ex);
            }
        }

        private static bool DescriptionFocused()
        {
            try
            {
                return _descriptionWidget != null && _descriptionWidget.Input != null &&
                       _descriptionWidget.Input.isFocused;
            }
            catch
            {
                return false;
            }
        }

        // -------------------------------------------------------------- state

        private static void SyncText()
        {
            var name = ReadName();
            if (!string.Equals(name, _nameOriginal, StringComparison.Ordinal) &&
                !(_translate && string.Equals(name, _nameTranslation, StringComparison.Ordinal)))
            {
                _nameOriginal = name;
                _nameTranslation = null;
                _pendingName = null;
                if (_translate)
                {
                    StartName();
                }
            }

            if (!DescriptionFocused())
            {
                var description = ReadDescription();
                if (!string.Equals(description, _descriptionOriginal, StringComparison.Ordinal) &&
                    !(_translate && string.Equals(
                        description, _descriptionTranslation, StringComparison.Ordinal)))
                {
                    _descriptionOriginal = description;
                    _descriptionTranslation = null;
                    _pendingDescription = null;
                    if (_translate)
                    {
                        StartDescription();
                    }
                }
            }

            if (_translate && !string.IsNullOrEmpty(_nameTranslation) &&
                ReadName() != _nameTranslation)
            {
                WriteName(_nameTranslation);
            }

            if (_translate && !string.IsNullOrEmpty(_descriptionTranslation) &&
                ReadDescription() != _descriptionTranslation)
            {
                WriteDescription(_descriptionTranslation);
            }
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
                if (_translate)
                {
                    WriteName(cached);
                }

                return;
            }

            if (!translations.Enqueue(_nameOriginal))
            {
                return;
            }

            _pendingName = _nameOriginal;
            TranslationRing.ShowSpinner(_buttonRoot, RingDiameter, 6f);
        }

        private static void StartDescription()
        {
            if (string.IsNullOrWhiteSpace(_descriptionOriginal) ||
                LanguageFilter.IsExcluded(_descriptionOriginal))
            {
                return;
            }

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return;
            }

            if (translations.TryGetVisible(_descriptionOriginal, out var cached) &&
                !string.IsNullOrWhiteSpace(cached))
            {
                _descriptionTranslation = cached;
                if (_translate)
                {
                    WriteDescription(cached);
                }

                return;
            }

            if (!translations.Enqueue(_descriptionOriginal))
            {
                return;
            }

            _pendingDescription = _descriptionOriginal;
            TranslationRing.ShowSpinner(_buttonRoot, RingDiameter, 6f);
        }

        public static bool TryAccept(TranslationResult result)
        {
            if (result.IsReverse)
            {
                return false;
            }

            var isName = !string.IsNullOrEmpty(_pendingName) &&
                         string.Equals(result.Original, _pendingName, StringComparison.Ordinal);
            var isDescription = !string.IsNullOrEmpty(_pendingDescription) &&
                                string.Equals(
                                    result.Original, _pendingDescription, StringComparison.Ordinal);
            if (!isName && !isDescription)
            {
                return false;
            }

            if (isName)
            {
                _pendingName = null;
            }
            else
            {
                _pendingDescription = null;
            }

            if (result.IsFailure)
            {
                _errorUntil = Time.unscaledTime + 3f;
                Restore();
                TranslationRing.ShowFailure(_buttonRoot, RingDiameter, 6f, result.Error);
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server settings: translate failed: " + result.Error);
                return true;
            }

            if (isName)
            {
                _nameTranslation = result.Translation;
                if (_translate && ReadName() != _nameTranslation)
                {
                    WriteName(_nameTranslation);
                }
            }
            else
            {
                _descriptionTranslation = result.Translation;
                if (_translate && ReadDescription() != _descriptionTranslation)
                {
                    WriteDescription(_descriptionTranslation);
                }
            }

            SimpleTranslationPlugin.DebugLog(
                "server settings: [" + result.Original + "] => [" + result.Translation + "]");

            if (string.IsNullOrEmpty(_pendingName) &&
                string.IsNullOrEmpty(_pendingDescription))
            {
                TranslationRing.Hide(_buttonRoot);
            }

            return true;
        }

        private static void Toggle()
        {
            SyncText();
            _translate = !_translate;
            if (_translate)
            {
                if (!string.IsNullOrEmpty(_nameTranslation))
                {
                    WriteName(_nameTranslation);
                }
                else
                {
                    StartName();
                }

                if (!string.IsNullOrEmpty(_descriptionTranslation))
                {
                    WriteDescription(_descriptionTranslation);
                }
                else
                {
                    StartDescription();
                }

                SimpleTranslationPlugin.DebugLog("server settings: translate on");
            }
            else
            {
                Restore();
                SimpleTranslationPlugin.DebugLog("server settings: translate off");
            }
        }

        /// <summary>
        /// Right double click on the button: force fresh name and description
        /// translations for the server shown in this panel. The button switches
        /// on so the refreshed translation becomes visible.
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

            if (IsTranslatable(_nameOriginal))
            {
                if (ReadName() != _nameOriginal)
                {
                    WriteName(_nameOriginal);
                }

                _nameTranslation = null;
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

            if (IsTranslatable(_descriptionOriginal))
            {
                if (!DescriptionFocused() && ReadDescription() != _descriptionOriginal)
                {
                    WriteDescription(_descriptionOriginal);
                }

                _descriptionTranslation = null;
                if (translations.Retranslate(_descriptionOriginal))
                {
                    _pendingDescription = _descriptionOriginal;
                    started = true;
                }
                else if (translations.IsInFlight(_descriptionOriginal))
                {
                    _pendingDescription = _descriptionOriginal;
                    started = true;
                }
            }

            if (started)
            {
                TranslationRing.ShowSpinner(_buttonRoot, RingDiameter, 6f);
            }

            SimpleTranslationPlugin.DebugLog(
                "server settings: retranslate name='"
                + (_nameOriginal ?? string.Empty) + "'");
        }

        private static bool IsTranslatable(string text)
        {
            return !string.IsNullOrWhiteSpace(text) &&
                   !LanguageFilter.IsExcluded(text) &&
                   !TextFilter.ShouldSkip(text);
        }

        private static void Restore()
        {
            _translate = false;
            TranslationRing.Hide(_buttonRoot);
            if (!string.IsNullOrEmpty(_nameOriginal) && ReadName() != _nameOriginal)
            {
                WriteName(_nameOriginal);
            }

            if (!string.IsNullOrEmpty(_descriptionOriginal) &&
                ReadDescription() != _descriptionOriginal)
            {
                WriteDescription(_descriptionOriginal);
            }
        }

        // ------------------------------------------------------------- button

        private static void EnsureButton()
        {
            if (_buttonRoot != null && _buttonRoot.gameObject != null)
            {
                return;
            }

            var parent = FindButtonParent();
            if (parent == null)
            {
                return;
            }

            var go = new GameObject("SimpleTranslationServerSettingsButton");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(parent, false);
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
            _buttonIcon.sprite = TranslationIcon.Get();
            _buttonIcon.preserveAspect = true;
            _buttonIcon.raycastTarget = false;

            _buttonRoot = rect;
            _buttonRoot.SetAsLastSibling();
            _nameLabel = null;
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

            if (_nameLabel == null || _nameLabel.gameObject == null ||
                !_nameLabel.gameObject.activeInHierarchy)
            {
                _nameLabel = FindNameLabel();
            }

            if (_nameLabel == null)
            {
                HideButton();
                return;
            }

            var labelRect = _nameLabel.rectTransform;
            // Nudged left 27 and down 2 from the label's right edge.
            var world = labelRect.TransformPoint(new Vector3(
                labelRect.rect.xMax + 6f + ButtonSize * 0.5f - 27f,
                labelRect.rect.center.y - 2f,
                0f));
            _buttonRoot.position = world;
            if (_buttonRoot.GetSiblingIndex() != _buttonRoot.parent.childCount - 1)
            {
                _buttonRoot.SetAsLastSibling();
            }

            TranslationRing.UpdatePosition(_buttonRoot);

            var hover = RectTransformUtility.RectangleContainsScreenPoint(
                _buttonRoot, Input.mousePosition, GetCamera());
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

        private static TMP_Text FindNameLabel()
        {
            if (_nameText == null)
            {
                return null;
            }

            var parent = _nameText.transform.parent;
            if (parent == null)
            {
                return null;
            }

            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child == _nameText.transform)
                {
                    continue;
                }

                var label = child.GetComponent<TMP_Text>();
                if (label != null && label.gameObject.activeInHierarchy &&
                    !string.IsNullOrWhiteSpace(label.text))
                {
                    return label;
                }
            }

            return null;
        }

        private static RectTransform FindButtonParent()
        {
            var parent = _nameText != null ? _nameText.transform.parent : null;
            while (parent != null && parent.GetComponent<LayoutGroup>() != null)
            {
                parent = parent.parent;
            }

            return parent as RectTransform;
        }

        private static Camera GetCamera()
        {
            var canvas = _buttonRoot != null
                ? _buttonRoot.GetComponentInParent<Canvas>()
                : null;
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

        // --------------------------------------------------------------- patch

        private static void UpdateFromSteamLobbyDataPostfix(object __instance)
        {
            try
            {
                if (__instance is MultiplayerSettingsPanelScript panel &&
                    ReferenceEquals(panel, _panel) && EnsureWidgets())
                {
                    SyncText();
                }
            }
            catch
            {
                // never break the game's own update
            }
        }

        private static bool OnServerDescriptionChangedPrefix()
        {
            try
            {
                // The description shown in the input is our translation, not
                // an edit by the host: do not save it back to the lobby.
                return !(_translate &&
                         !string.IsNullOrEmpty(_descriptionTranslation) &&
                         string.Equals(
                             ReadDescription(), _descriptionTranslation, StringComparison.Ordinal));
            }
            catch
            {
                return true;
            }
        }

        public static void Shutdown()
        {
            try
            {
                Restore();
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
            _panel = null;
            _nameWidget = null;
            _nameText = null;
            _nameLabel = null;
            _descriptionWidget = null;
            _translate = false;
            _nameOriginal = null;
            _nameTranslation = null;
            _pendingName = null;
            _descriptionOriginal = null;
            _descriptionTranslation = null;
            _pendingDescription = null;
            TranslationRing.ClearAll();
        }
    }
}
