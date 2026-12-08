using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace SimpleTranslation
{
    /// <summary>
    /// The game's default TMP font may not contain CJK glyphs. If no fallback
    /// with Chinese support exists (for example from SP2Chinese), install one
    /// built from an OS font so translated chat text is not rendered as boxes.
    /// </summary>
    internal static class FontSupport
    {
        private static readonly string[] CandidateFonts =
        {
            "Microsoft YaHei",
            "Microsoft YaHei UI",
            "SimHei",
            "SimSun",
            "Noto Sans CJK SC",
            "Noto Sans SC",
            "Source Han Sans SC",
            "PingFang SC",
            "Heiti SC",
            "Hiragino Sans GB",
            "WenQuanYi Micro Hei",
            "Droid Sans Fallback",
            "Arial Unicode MS",
        };

        private static bool _done;
        private static float _nextAttempt;

        public static void Ensure()
        {
            if (_done || Time.unscaledTime < _nextAttempt)
            {
                return;
            }

            _nextAttempt = Time.unscaledTime + 5f;

            var settings = SimpleTranslationPlugin.Settings;
            if (settings != null && !settings.FontFallback.Value)
            {
                _done = true;
                return;
            }

            try
            {
                if (HasChineseSupport())
                {
                    SimpleTranslationPlugin.Log?.LogInfo(
                        "SimpleTranslation: a Chinese-capable TMP font is already registered.");
                    _done = true;
                    return;
                }

                var font = Font.CreateDynamicFontFromOSFont(CandidateFonts, 32);
                if (font == null)
                {
                    SimpleTranslationPlugin.Log?.LogWarning(
                        "SimpleTranslation: no OS font with Chinese glyphs was found; translated text may show boxes.");
                    _done = true;
                    return;
                }

                var asset = TMP_FontAsset.CreateFontAsset(
                    font,
                    90,
                    9,
                    GlyphRenderMode.SDFAA,
                    1024,
                    1024,
                    AtlasPopulationMode.Dynamic,
                    true);

                if (asset == null)
                {
                    SimpleTranslationPlugin.Log?.LogWarning(
                        "SimpleTranslation: TMP_FontAsset.CreateFontAsset returned null.");
                    _done = true;
                    return;
                }

                asset.name = "SimpleTranslationZhFallback";

                var fallbacks = TMP_Settings.fallbackFontAssets;
                if (fallbacks == null)
                {
                    fallbacks = new List<TMP_FontAsset>();
                    TMP_Settings.fallbackFontAssets = fallbacks;
                }

                if (!fallbacks.Contains(asset))
                {
                    fallbacks.Add(asset);
                }

                _done = true;
                SimpleTranslationPlugin.Log?.LogInfo(
                    "SimpleTranslation: installed Chinese TMP fallback from OS font '" + font.name + "'.");
            }
            catch (Exception ex)
            {
                // Keep retrying: TMP_Settings may not be ready during early scene load.
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: installing Chinese TMP fallback failed (will retry): " + ex);
            }
        }

        private static bool HasChineseSupport()
        {
            var defaultFont = TMP_Settings.defaultFontAsset;
            if (defaultFont != null && defaultFont.HasCharacter('中'))
            {
                return true;
            }

            var fallbacks = TMP_Settings.fallbackFontAssets;
            if (fallbacks != null)
            {
                for (var i = 0; i < fallbacks.Count; i++)
                {
                    var font = fallbacks[i];
                    if (font != null && font.HasCharacter('中'))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
