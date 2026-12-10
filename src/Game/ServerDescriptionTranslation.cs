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
    /// frame at the title's right edge. It shows the bundled Translation.png
    /// tinted to a bright grey: the source art is black and an Image.color
    /// multiply would keep it black, so the texture pixels are rewritten once.
    /// </summary>
    internal static class ServerDescriptionTranslation
    {
        private const string IconResource = "SimpleTranslation.Translation.png";
        private const float ScanInterval = 0.25f;
        private const float TextSyncInterval = 0.15f;
        private const float TitleRescanInterval = 1f;
        private const float ButtonSize = 52f;
        private const float IconSize = 44f;

        private static readonly Color IconOn = new Color(1f, 1f, 1f, 0.98f);
        private static readonly Color IconHover = new Color(1f, 1f, 1f, 0.85f);
        private static readonly Color IconOff = new Color(0.88f, 0.88f, 0.88f, 0.72f);
        private static readonly Color IconError = new Color(1f, 0.4f, 0.4f, 1f);

        private static readonly FieldInfo DescriptionField =
            typeof(ServerBrowserDialogScript).GetField(
                "_descriptionText",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static ServerBrowserDialogScript _dialog;
        private static TextWidget _descriptionWidget;
        private static TMP_Text _descriptionText;
        private static TMP_Text _titleText;

        private static RectTransform _buttonRoot;
        private static Image _buttonIcon;
        private static Sprite _iconSprite;
        private static Canvas _canvas;

        private static float _nextScan;
        private static float _nextTextSync;
        private static float _nextTitleRescan;
        private static float _errorUntil;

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
                    return;
                }

                var postfix = AccessTools.Method(
                    typeof(ServerDescriptionTranslation), nameof(UpdateSelectedStatusPostfix));
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                SimpleTranslationPlugin.DebugLog(
                    "server description: patched " + target.DeclaringType?.Name + "::" + target.Name);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: patch failed: " + ex);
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

            var isPending = !string.IsNullOrEmpty(_pendingOriginal) &&
                            string.Equals(result.Original, _pendingOriginal, StringComparison.Ordinal);
            if (!isPending)
            {
                // Late result for a server that is no longer selected: consume
                // it without applying, so it does not leak into the chat path.
                var index = Abandoned.IndexOf(result.Original);
                if (index >= 0)
                {
                    Abandoned.RemoveAt(index);
                }

                return index >= 0;
            }

            _pendingOriginal = null;
            Abandoned.Remove(result.Original);

            if (result.IsFailure)
            {
                _translation = null;
                _errorUntil = Time.unscaledTime + 3f;
                RestoreOriginal();
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: translate failed: " + result.Error);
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

            return true;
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

                if (Time.unscaledTime >= _nextTextSync)
                {
                    _nextTextSync = Time.unscaledTime + TextSyncInterval;
                    SyncText();
                }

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
            _translate = false;
            Abandoned.Clear();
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

            if (string.Equals(original, _original, StringComparison.Ordinal))
            {
                // Same server (or the game repainted the same description).
                // Make sure the translation, when enabled, is what is shown.
                if (_translate && !string.IsNullOrEmpty(_translation) &&
                    ReadText() != _translation)
                {
                    SetText(_translation);
                }

                return;
            }

            // A new description: another server was selected, or the game
            // replaced the text. Reset the per-server translation state.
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

            if (_translate)
            {
                StartTranslate();
            }
        }

        private static void StartTranslate()
        {
            if (string.IsNullOrWhiteSpace(_original))
            {
                return;
            }

            var translations = SimpleTranslationPlugin.Translations;
            if (translations == null)
            {
                return;
            }

            if (translations.TryGet(_original, out var cached) &&
                !string.IsNullOrWhiteSpace(cached))
            {
                _translation = cached;
                if (_translate)
                {
                    SetText(cached);
                }

                return;
            }

            _pendingOriginal = _original;
            SimpleTranslationPlugin.DebugLog(
                "server description: enqueue '" + _original + "'");
            translations.Enqueue(_original);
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
            if (_descriptionText == null || string.IsNullOrEmpty(_original))
            {
                return;
            }

            if (ReadText() != _original)
            {
                SetText(_original);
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
            if (!Input.GetMouseButtonDown(0))
            {
                return;
            }

            if (_buttonRoot == null || _buttonRoot.gameObject == null ||
                !_buttonRoot.gameObject.activeInHierarchy)
            {
                return;
            }

            if (!RectTransformUtility.RectangleContainsScreenPoint(
                    _buttonRoot, Input.mousePosition, GetCamera()))
            {
                return;
            }

            Toggle();
        }

        // --------------------------------------------------------------- icon

        private static Sprite LoadIcon()
        {
            if (_iconSprite != null)
            {
                return _iconSprite;
            }

            try
            {
                var assembly = typeof(SimpleTranslationPlugin).Assembly;
                using (var stream = assembly.GetManifestResourceStream(IconResource))
                {
                    if (stream == null)
                    {
                        SimpleTranslationPlugin.Log?.LogWarning(
                            "server description: icon resource not found: " + IconResource);
                        return null;
                    }

                    var bytes = new byte[stream.Length];
                    var read = 0;
                    while (read < bytes.Length)
                    {
                        var count = stream.Read(bytes, read, bytes.Length - read);
                        if (count <= 0)
                        {
                            break;
                        }

                        read += count;
                    }

                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    texture.name = "SimpleTranslationTranslationIcon";
                    if (!texture.LoadImage(bytes))
                    {
                        SimpleTranslationPlugin.Log?.LogWarning(
                            "server description: icon PNG could not be decoded");
                        return null;
                    }

                    // The source art is pure black. Image.color multiplies, so
                    // tinting alone would stay black; rewrite the pixels to a
                    // bright grey and keep the antialiased alpha channel.
                    // The 1200x1200 canvas has wide transparent margins, so
                    // also crop the sprite to the alpha bounding box: otherwise
                    // the visible glyph is only ~60% of the icon size.
                    var pixels = texture.GetPixels32();
                    var width = texture.width;
                    var height = texture.height;
                    var minX = width;
                    var minY = height;
                    var maxX = -1;
                    var maxY = -1;
                    for (var i = 0; i < pixels.Length; i++)
                    {
                        var alpha = pixels[i].a;
                        if (alpha > 8)
                        {
                            var x = i % width;
                            var y = i / width;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }

                        pixels[i] = new Color32(222, 222, 222, alpha);
                    }

                    texture.SetPixels32(pixels);
                    texture.Apply(false, false);

                    var spriteRect = new Rect(0f, 0f, width, height);
                    if (maxX >= minX && maxY >= minY)
                    {
                        spriteRect = new Rect(
                            minX, minY, maxX - minX + 1, maxY - minY + 1);
                    }

                    _iconSprite = Sprite.Create(
                        texture,
                        spriteRect,
                        new Vector2(0.5f, 0.5f),
                        100f);
                    _iconSprite.name = "SimpleTranslationTranslationIcon";
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "server description: icon load failed: " + ex);
                return null;
            }

            return _iconSprite;
        }

        // --------------------------------------------------------------- patch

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
