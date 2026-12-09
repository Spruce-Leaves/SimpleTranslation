using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using Jundroo.Juicy.Widgets;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// GravyMenu renders the config entry tagged with an AcceptableValueList as
    /// a Spinner (click = next value). With seven translation backends that is
    /// unusable, so patch <c>GravyMenu.ConfigTab.AddEntry</c>: the Provider row
    /// is drawn as one "click to expand" button which opens
    /// <see cref="BackendMenu"/>.
    ///
    /// GravyMenu is an optional dependency and its types are not referenced at
    /// compile time, so everything here goes through reflection. If GravyMenu
    /// is missing (or its shape changes) the patch is never installed and the
    /// original spinner keeps working.
    /// </summary>
    internal static class GravyBackendPatch
    {
        private static Harmony _harmony;
        private static Type _configTabType;
        private static Type _builderType;
        private static Type _panelType;
        private static MethodInfo _buttonsMethod;
        private static PropertyInfo _parentProperty;
        private static MethodInfo _rebuildMethod;
        private static RectTransform _rowRect;
        private static bool _installed;
        private static bool _gaveUp;
        private static int _attempts;
        private static float _nextTry;

        internal static void Install(Harmony harmony)
        {
            _harmony = harmony;
            Tick();
        }

        /// <summary>
        /// GravyMenu may load after this plugin, so retry for a while instead of
        /// failing once at startup.
        /// </summary>
        internal static void Tick()
        {
            if (_installed || _gaveUp || _harmony == null)
            {
                return;
            }

            if (Time.unscaledTime < _nextTry)
            {
                return;
            }

            _nextTry = Time.unscaledTime + 2f;
            _attempts++;

            if (TryInstall())
            {
                _installed = true;
                SimpleTranslationPlugin.Log?.LogInfo(
                    "SimpleTranslation: backend picker installed (GravyMenu spinner replaced).");
                return;
            }

            if (_attempts >= 15)
            {
                _gaveUp = true;
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: GravyMenu not found after " + _attempts
                    + " tries; keeping the native spinner.");
            }
        }

        private static bool TryInstall()
        {
            try
            {
                _configTabType = AccessTools.TypeByName("GravyMenu.ConfigTab");
                if (_configTabType == null)
                {
                    return false;
                }

                _builderType = AccessTools.TypeByName("GravyMenu.MenuBuilder");
                _panelType = AccessTools.TypeByName("GravyMenu.GravyPanelScript");
                var addEntry = AccessTools.Method(_configTabType, "AddEntry");
                _buttonsMethod = AccessTools.Method(_builderType, "Buttons");
                _parentProperty = AccessTools.Property(_builderType, "Parent");
                _rebuildMethod = _panelType != null
                    ? AccessTools.Method(_panelType, "Rebuild", Type.EmptyTypes)
                    : null;

                if (addEntry == null || _buttonsMethod == null || _parentProperty == null)
                {
                    SimpleTranslationPlugin.DebugLog(
                        "backend picker: GravyMenu members missing (AddEntry/Buttons/Parent)");
                    return false;
                }

                var prefix = typeof(GravyBackendPatch).GetMethod(
                    nameof(AddEntryPrefix),
                    BindingFlags.Static | BindingFlags.NonPublic);
                _harmony.Patch(addEntry, prefix: new HarmonyMethod(prefix));

                SimpleTranslationPlugin.Log?.LogInfo(
                    "SimpleTranslation: patched GravyMenu.ConfigTab.AddEntry (provider dropdown).");
                return true;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "backend picker: install failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Replaces the Provider entry with a button row. Returning false skips
        /// the original AddEntry (spinner) for this entry only.
        /// </summary>
        private static bool AddEntryPrefix(object __0, ConfigEntryBase __1)
        {
            if (!_installed || __0 == null || __1 == null)
            {
                return true;
            }

            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || !ReferenceEquals(__1, settings.Provider))
            {
                return true;
            }

            try
            {
                DrawBackendRow(__0);
                return false;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: drawing row failed, using spinner: " + ex.Message);
                return true;
            }
        }

        private static void DrawBackendRow(object builder)
        {
            var settings = SimpleTranslationPlugin.Settings;
            var current = settings != null ? settings.ResolveProviderId() : "openai";
            var label = "翻译后端：" + BackendMenu.Caption(current) + " ▾";

            var buttons = MakeButtonList(label, () => OpenPicker(builder));
            _buttonsMethod.Invoke(builder, new object[] { buttons, "btn-default" });
            _rowRect = GetLastChildRect(builder);
        }

        private static void OpenPicker(object builder)
        {
            var parent = _parentProperty != null
                ? _parentProperty.GetValue(builder, null) as Widget
                : null;
            var context = parent != null ? parent.Context : null;
            BackendMenu.Open(context, builder, GetRowAnchor());
        }

        /// <summary>
        /// Top-left corner (screen pixels, top-left origin) of the provider row,
        /// so the list opens under the row like a dropdown instead of in the
        /// middle of the screen. The row rect is captured right after
        /// MenuBuilder.Buttons created it; the mouse position is only a fallback.
        /// </summary>
        private static Vector2 GetRowAnchor()
        {
            try
            {
                var rect = _rowRect;
                if (rect != null && rect.gameObject != null)
                {
                    var corners = new Vector3[4];
                    rect.GetWorldCorners(corners); // 0 = bottom-left, 1 = top-left
                    var topLeft = RectTransformUtility.WorldToScreenPoint(null, corners[1]);
                    var bottomLeft = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
                    return new Vector2(topLeft.x, Screen.height - bottomLeft.y + 2f);
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: row anchor failed: " + ex.Message);
            }

            try
            {
                var mouse = Input.mousePosition; // bottom-left origin
                if (mouse.x >= 0f && mouse.x <= Screen.width &&
                    mouse.y >= 0f && mouse.y <= Screen.height &&
                    (mouse.x > 0f || mouse.y > 0f))
                {
                    return new Vector2(mouse.x - 12f, Screen.height - mouse.y + 8f);
                }
            }
            catch
            {
                // Active Input Handling may be the new Input System only.
            }

            return new Vector2(Screen.width * 0.5f, Screen.height * 0.4f);
        }

        /// <summary>
        /// The row MenuBuilder.Buttons just appended is the last child. Other
        /// widgets (containers) are rejected by their height, otherwise the whole
        /// content area would be used and the list would open far below the row.
        /// </summary>
        private static RectTransform GetLastChildRect(object builder)
        {
            try
            {
                var parent = _parentProperty != null
                    ? _parentProperty.GetValue(builder, null) as Widget
                    : null;
                if (parent == null)
                {
                    return null;
                }

                var widgets = parent.Widgets;
                if (widgets == null || widgets.Count == 0)
                {
                    return null;
                }

                var last = widgets[widgets.Count - 1];
                var rect = last != null ? last.Rect : null;
                if (rect == null)
                {
                    return parent.Rect;
                }

                var height = rect.rect.height;
                if (height > 8f && height < 200f)
                {
                    return rect;
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Builds the <c>List&lt;(string, Action)&gt;</c> that MenuBuilder.Buttons
        /// expects, without referencing the GravyMenu assembly.
        /// </summary>
        private static object MakeButtonList(string label, Action callback)
        {
            var tupleType = typeof(ValueTuple<,>).MakeGenericType(typeof(string), typeof(Action));
            var tuple = Activator.CreateInstance(tupleType, label, callback);
            var listType = typeof(List<>).MakeGenericType(tupleType);
            var list = (IList)Activator.CreateInstance(listType);
            list.Add(tuple);
            return list;
        }

        /// <summary>Rebuilds the GravyMenu page so the row shows the new value.</summary>
        internal static void Rebuild(object builder)
        {
            if (builder == null || _parentProperty == null ||
                _panelType == null || _rebuildMethod == null)
            {
                return;
            }

            try
            {
                var parent = _parentProperty.GetValue(builder, null) as Widget;
                var rect = parent != null ? parent.Rect : null;
                if (rect == null)
                {
                    return;
                }

                var panel = rect.GetComponentInParent(_panelType);
                if (panel != null)
                {
                    _rebuildMethod.Invoke(panel, null);
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: rebuilding GravyMenu failed: " + ex.Message);
            }
        }
    }
}
