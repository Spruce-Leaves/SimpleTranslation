using System;
using System.Reflection;
using Assets.Scripts.Flight.UI.Panels;
using Jundroo.Juicy.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Translates the in-flight "Craft Instructions" panel.
    ///
    /// The panel (CraftInstructionsScript) has the instructions TextWidget
    /// "craft-instructions-text" and the "show on startup" check button
    /// ("show-on-startup-button"). A translate button is injected to the left
    /// of that check button, sized exactly like it (35x35), sharing the server
    /// browser button's icon/ring style. The toggle state is independent from
    /// the server browser translation.
    /// </summary>
    internal static class CraftInstructionsTranslation
    {
        private const float ButtonSize = 35f;
        private const float IconSize = 28f;
        private const float RingDiameter = IconSize + 22f;
        private const float RingLineWidth = 10f;

        private static readonly Color IconOn = new Color(1f, 1f, 1f, 1f);
        private static readonly Color IconHover = new Color(0.92f, 0.92f, 0.92f, 0.95f);
        private static readonly Color IconOff = new Color(0.55f, 0.55f, 0.55f, 0.62f);
        private static readonly Color IconError = new Color(1f, 0.4f, 0.4f, 1f);

        private static readonly FieldInfo TextField =
            typeof(CraftInstructionsScript).GetField(
                "_instructionsText",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo ShowOnStartField =
            typeof(CraftInstructionsScript).GetField(
                "_showOnStart",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static CraftInstructionsScript _script;
        private static TextWidget _textWidget;
        private static TMP_Text _text;
        private static RectTransform _autoRect;

        private static RectTransform _closeRect;
        private static RectTransform _buttonRoot;
        private static Image _buttonIcon;
        private static Canvas _canvas;

        private static float _nextScan;
        private static float _nextSync;
        private static float _nextCloseScan;
        private static float _errorUntil;
        private static readonly DoubleClickDetector RightDoubleClick =
            new DoubleClickDetector();

        private static bool _translate;
        private static string _original;
        private static string _translation;
        private static string _pending;

        /// <summary>Last text this plugin wrote into the instructions widget.</summary>
        private static string _written;

        public static void Tick()
        {
            try
            {
                var settings = SimpleTranslationPlugin.Settings;
                var enabled = settings != null &&
                              settings.OtherTranslationEnabled.Value &&
                              settings.CraftInstructionsTranslation.Value;

                if (!enabled)
                {
                    if (_translate || !string.IsNullOrEmpty(_translation))
                    {
                        Restore();
                    }

                    HideButton();
                    return;
                }

                if (!EnsureScript() || !EnsureWidgets() || !IsVisible())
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
                    "craft instructions: tick failed: " + ex);
            }
        }

        public static bool TryAccept(TranslationResult result)
        {
            if (result.IsReverse || string.IsNullOrEmpty(_pending) ||
                !string.Equals(result.Original, _pending, StringComparison.Ordinal))
            {
                return false;
            }

            _pending = null;

            if (result.IsFailure)
            {
                _translation = null;
                _errorUntil = Time.unscaledTime + 3f;
                Restore();
                TranslationRing.ShowFailure(
                    _buttonRoot, RingDiameter, RingLineWidth, result.Error);
                SimpleTranslationPlugin.Log?.LogWarning(
                    "craft instructions: translate failed: " + result.Error);
                return true;
            }

            _translation = result.Translation;
            SimpleTranslationPlugin.DebugLog(
                "craft instructions: [" + result.Original + "] => [" + result.Translation + "]");

            if (_translate && ReadText() != _translation)
            {
                WriteText(_translation);
            }

            TranslationRing.Hide(_buttonRoot);
            return true;
        }

        // ------------------------------------------------------------ widgets

        private static bool EnsureScript()
        {
            if (_script != null && _script.gameObject != null)
            {
                return true;
            }

            if (Time.unscaledTime < _nextScan)
            {
                return false;
            }

            _nextScan = Time.unscaledTime + 1f;
            _script = null;
            _textWidget = null;
            _text = null;
            _autoRect = null;
            _closeRect = null;
            _buttonRoot = null;
            _buttonIcon = null;
            _canvas = null;

            try
            {
                var all = Resources.FindObjectsOfTypeAll<CraftInstructionsScript>();
                for (var i = 0; i < all.Length; i++)
                {
                    var script = all[i];
                    if (script != null && script.gameObject != null &&
                        script.gameObject.activeInHierarchy)
                    {
                        _script = script;
                        return true;
                    }
                }

                if (all.Length > 0)
                {
                    _script = all[0];
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "craft instructions: panel scan failed: " + ex);
            }

            return _script != null;
        }

        private static bool EnsureWidgets()
        {
            if (_textWidget != null && _text != null && _text.gameObject != null &&
                _autoRect != null && _autoRect.gameObject != null)
            {
                return true;
            }

            if (_script == null)
            {
                return false;
            }

            try
            {
                _textWidget = TextField?.GetValue(_script) as TextWidget;
                var autoWidget = ShowOnStartField?.GetValue(_script) as Widget;
                if (_textWidget == null || autoWidget == null)
                {
                    return false;
                }

                _text = _textWidget.TextMeshPro;
                _autoRect = autoWidget.Rect;
                _closeRect = FindCloseButton();
                return _text != null && _autoRect != null;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "craft instructions: widget lookup failed: " + ex);
                return false;
            }
        }

        /// <summary>
        /// The dialog's close button is the right-most "btn btn-danger" widget
        /// in the panel (it has no id in the XML). Its distance to the
        /// auto-open check button is the spacing the translate button reuses.
        /// </summary>
        private static RectTransform FindCloseButton()
        {
            if (_script == null || _script.gameObject == null)
            {
                return null;
            }

            try
            {
                var widgets = _script.GetComponentsInChildren<Widget>(true);
                RectTransform best = null;
                for (var i = 0; i < widgets.Length; i++)
                {
                    var widget = widgets[i];
                    if (widget == null || widget.Rect == null ||
                        !widget.gameObject.activeInHierarchy ||
                        !widget.HasClass("btn-danger"))
                    {
                        continue;
                    }

                    var rect = widget.Rect;
                    if (rect == _autoRect || rect == _buttonRoot)
                    {
                        continue;
                    }

                    if (best == null || rect.position.x > best.position.x)
                    {
                        best = rect;
                    }
                }

                return best;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "craft instructions: close button lookup failed: " + ex);
                return null;
            }
        }

        private static bool IsVisible()
        {
            return _script != null && _script.gameObject != null &&
                   _script.gameObject.activeInHierarchy &&
                   _text != null && _text.gameObject != null &&
                   _text.gameObject.activeInHierarchy;
        }

        private static string ReadText()
        {
            try
            {
                return _textWidget != null ? _textWidget.Text : null;
            }
            catch
            {
                return null;
            }
        }

        private static void WriteText(string text)
        {
            try
            {
                if (_textWidget != null)
                {
                    _textWidget.Text = text;
                    _written = text;
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "craft instructions: setting text failed: " + ex);
            }
        }

        // -------------------------------------------------------------- state

        private static void SyncText()
        {
            var text = ReadText();
            if (string.IsNullOrEmpty(text))
            {
                HideButton();
                return;
            }

            // The visible text is what we wrote ourselves (either the game's
            // original restored by us, or our translation); the game did not
            // replace it with a new original. Without this check, toggling the
            // translation off treated the translation as the new original, so
            // the panel kept showing it until it was closed and reopened.
            if (!string.IsNullOrEmpty(_written) &&
                string.Equals(text, _written, StringComparison.Ordinal))
            {
                return;
            }

            if (!string.Equals(text, _original, StringComparison.Ordinal))
            {
                _original = text;
                _translation = null;
                _pending = null;
                if (_translate)
                {
                    StartTranslate();
                }
            }
            else if (_translate && string.IsNullOrEmpty(_translation))
            {
                var translations = SimpleTranslationPlugin.Translations;
                if (translations != null &&
                    translations.TryGetVisible(_original, out var cached) &&
                    !string.IsNullOrWhiteSpace(cached))
                {
                    _translation = cached;
                }
            }

            if (_translate && !string.IsNullOrEmpty(_translation) &&
                ReadText() != _translation)
            {
                WriteText(_translation);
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
                    WriteText(cached);
                }

                TranslationRing.Hide(_buttonRoot);
                return;
            }

            if (!translations.Enqueue(_original))
            {
                return;
            }

            _pending = _original;
            TranslationRing.ShowSpinner(_buttonRoot, RingDiameter, RingLineWidth);
        }

        private static void Toggle()
        {
            SyncText();
            _translate = !_translate;
            if (_translate)
            {
                if (!string.IsNullOrEmpty(_translation))
                {
                    if (ReadText() != _translation)
                    {
                        WriteText(_translation);
                    }
                }
                else
                {
                    StartTranslate();
                }

                SimpleTranslationPlugin.DebugLog("craft instructions: translate on");
            }
            else
            {
                Restore();
                SimpleTranslationPlugin.DebugLog("craft instructions: translate off");
            }
        }

        /// <summary>
        /// Right double click on the button: force a fresh translation of the
        /// craft instructions. The button switches on so the refreshed
        /// translation becomes visible.
        /// </summary>
        private static void RetranslateSelected()
        {
            SyncText();

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null || !IsTranslatable(_original))
            {
                return;
            }

            _translate = true;
            _errorUntil = 0f;

            // Show the game's original text while the fresh request runs.
            if (ReadText() != _original)
            {
                WriteText(_original);
            }

            _translation = null;
            var started = false;
            if (translations.Retranslate(_original))
            {
                _pending = _original;
                started = true;
            }
            else if (translations.IsInFlight(_original))
            {
                _pending = _original;
                started = true;
            }

            if (started)
            {
                TranslationRing.ShowSpinner(_buttonRoot, RingDiameter, RingLineWidth);
            }

            SimpleTranslationPlugin.DebugLog("craft instructions: retranslate");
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
            if (!string.IsNullOrEmpty(_original) && ReadText() != _original)
            {
                WriteText(_original);
            }
        }

        // ------------------------------------------------------------- button

        private static void EnsureButton()
        {
            if (_buttonRoot != null && _buttonRoot.gameObject != null)
            {
                return;
            }

            var root = _script != null ? _script.transform as RectTransform : null;
            if (root == null)
            {
                return;
            }

            var go = new GameObject("SimpleTranslationCraftButton");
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
            _buttonIcon.sprite = TranslationIcon.Get();
            _buttonIcon.preserveAspect = true;
            _buttonIcon.raycastTarget = false;

            _buttonRoot = rect;
            _buttonRoot.gameObject.SetActive(true);
            _buttonRoot.SetAsLastSibling();
            _canvas = rect.GetComponentInParent<Canvas>();

            SimpleTranslationPlugin.DebugLog("craft instructions: button created");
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
            if (_buttonRoot == null || _buttonRoot.gameObject == null || _autoRect == null)
            {
                return;
            }

            if (!_buttonRoot.gameObject.activeSelf)
            {
                _buttonRoot.gameObject.SetActive(true);
            }

            if (_closeRect == null && Time.unscaledTime >= _nextCloseScan)
            {
                _nextCloseScan = Time.unscaledTime + 0.5f;
                _closeRect = FindCloseButton();
            }

            // Same size as the auto-open check button, placed to its left at
            // exactly the same center distance the close button has from it.
            var autoCenter = _autoRect.TransformPoint(_autoRect.rect.center);
            var gap = ButtonSize + 10f;
            if (_closeRect != null && _closeRect.gameObject != null &&
                _closeRect.gameObject.activeInHierarchy)
            {
                var closeCenter = _closeRect.TransformPoint(_closeRect.rect.center);
                var dx = Mathf.Abs(closeCenter.x - autoCenter.x);
                var dy = Mathf.Abs(closeCenter.y - autoCenter.y);
                if (dx > 1f && dy < 10f)
                {
                    gap = dx;
                }
            }

            _buttonRoot.position = new Vector3(
                autoCenter.x - gap, autoCenter.y, autoCenter.z);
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

        private static Camera GetCamera()
        {
            if (_canvas == null && _buttonRoot != null)
            {
                _canvas = _buttonRoot.GetComponentInParent<Canvas>();
            }

            if (_canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                return _canvas.worldCamera;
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
            _canvas = null;
            _script = null;
            _textWidget = null;
            _text = null;
            _autoRect = null;
            _closeRect = null;
            _translate = false;
            _original = null;
            _translation = null;
            _pending = null;
            _written = null;
        }
    }
}
