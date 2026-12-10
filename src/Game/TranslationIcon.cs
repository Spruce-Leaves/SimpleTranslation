using System;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// The embedded Translation.png shown on the translation buttons.
    ///
    /// The source art is pure black on a transparent 1200x1200 canvas with wide
    /// empty margins. An Image.color multiply would keep it black, so the
    /// pixels are rewritten to white once (the button's Image.color then dims
    /// them to grey or keeps them white for the on/off state), and the sprite is
    /// cropped to the alpha bounding box so the glyph fills the requested size.
    /// </summary>
    internal static class TranslationIcon
    {
        private const string IconResource = "SimpleTranslation.Translation.png";

        private static Sprite _sprite;
        private static bool _attempted;

        public static Sprite Get()
        {
            if (_sprite != null)
            {
                return _sprite;
            }

            if (_attempted)
            {
                return null;
            }

            _attempted = true;

            try
            {
                var assembly = typeof(SimpleTranslationPlugin).Assembly;
                using (var stream = assembly.GetManifestResourceStream(IconResource))
                {
                    if (stream == null)
                    {
                        SimpleTranslationPlugin.Log?.LogWarning(
                            "translation icon: resource not found: " + IconResource);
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
                            "translation icon: PNG could not be decoded");
                        return null;
                    }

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

                        pixels[i] = new Color32(255, 255, 255, alpha);
                    }

                    texture.SetPixels32(pixels);
                    texture.Apply(false, false);

                    var spriteRect = new Rect(0f, 0f, width, height);
                    if (maxX >= minX && maxY >= minY)
                    {
                        spriteRect = new Rect(
                            minX, minY, maxX - minX + 1, maxY - minY + 1);
                    }

                    _sprite = Sprite.Create(
                        texture,
                        spriteRect,
                        new Vector2(0.5f, 0.5f),
                        100f);
                    _sprite.name = "SimpleTranslationTranslationIcon";
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "translation icon: load failed: " + ex);
                return null;
            }

            return _sprite;
        }
    }
}
