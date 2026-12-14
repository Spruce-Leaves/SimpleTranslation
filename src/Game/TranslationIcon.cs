using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// The translation icon shown on the buttons, drawn procedurally.
    ///
    /// The glyph ("文" and "A" between two circular arrows) is described with
    /// stroked segments and arrowhead triangles, then rasterized once with 4x4
    /// supersampling into a white texture whose alpha is the glyph mask. The
    /// button's Image.color multiplies the white pixels, so the same sprite can
    /// be tinted grey/white/red, and the sprite is cropped to the alpha bounding
    /// box so the glyph fills the requested size.
    /// </summary>
    internal static class TranslationIcon
    {
        private const string SpriteName = "SimpleTranslationTranslationIcon";
        private const int TextureSize = 128;
        private const int SuperSample = 4;
        private const float PixelsPerUnit = 100f;

        private static Sprite _sprite;
        private static bool _attempted;

        private struct Segment
        {
            public float X0, Y0, X1, Y1, HalfWidth;
        }

        private struct Triangle
        {
            public float X0, Y0, X1, Y1, X2, Y2;
        }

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
                _sprite = Build();
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "translation icon: generation failed: " + ex);
                _sprite = null;
            }

            return _sprite;
        }

        private static Sprite Build()
        {
            var segments = new List<Segment>();
            var triangles = new List<Triangle>();
            AddGlyphs(segments, triangles);

            var texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false);
            texture.name = SpriteName;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;

            var pixels = new Color32[TextureSize * TextureSize];
            var sampleCount = SuperSample * SuperSample;
            var inv = 1f / (TextureSize * SuperSample);
            var minX = TextureSize;
            var minY = TextureSize;
            var maxX = -1;
            var maxY = -1;

            for (var y = 0; y < TextureSize; y++)
            {
                for (var x = 0; x < TextureSize; x++)
                {
                    var hits = 0;
                    for (var sy = 0; sy < SuperSample; sy++)
                    {
                        // Texture rows start at the bottom; the glyph is designed
                        // with y pointing down.
                        var py = 1f - (y * SuperSample + sy + 0.5f) * inv;
                        for (var sx = 0; sx < SuperSample; sx++)
                        {
                            var px = (x * SuperSample + sx + 0.5f) * inv;
                            if (Inside(px, py, segments, triangles))
                            {
                                hits++;
                            }
                        }
                    }

                    var alpha = (byte)(hits * 255 / sampleCount);
                    pixels[y * TextureSize + x] = new Color32(255, 255, 255, alpha);
                    if (alpha > 8)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (maxX < minX || maxY < minY)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "translation icon: generated an empty texture");
                return null;
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);

            var sprite = Sprite.Create(
                texture,
                new Rect(minX, minY, maxX - minX + 1, maxY - minY + 1),
                new Vector2(0.5f, 0.5f),
                PixelsPerUnit);
            sprite.name = SpriteName;

            SimpleTranslationPlugin.Log?.LogInfo(
                "translation icon: generated procedurally (" + TextureSize + "x" + TextureSize + ")");
            return sprite;
        }

        // ------------------------------------------------------------ shapes
        // Design space is a unit square with x to the right and y downwards.
        // Every stroke is a round-capped line, so arcs are polylines of short
        // segments and arrowheads are triangles.

        private static void AddGlyphs(List<Segment> segments, List<Triangle> triangles)
        {
            // Each glyph is authored in the 0..1 space used by the reference
            // designs, then moved outward (文 to lower-left, A to upper-right) so
            // the two characters leave the middle open at small sizes. Scale is
            // kept at 1: the reference size reads better than a shrunken glyph.
            var glyph = new List<Segment>();

            AddWenGlyph(glyph);
            AppendTransformed(segments, glyph, 0.325f, 0.5655f, 0.29f, 0.6005f, 1f);

            glyph.Clear();
            AddAGlyph(glyph);
            AppendTransformed(segments, glyph, 0.69f, 0.38f, 0.725f, 0.345f, 1f);

            // Clockwise circular arrows, shortened (70-degree arcs) so the
            // arrowheads stay clear of the two glyphs.
            AddArc(segments, 0.50f, 0.50f, 0.40f, 205f, 270f, 0.050f, 24);
            AddArrow(triangles, 0.50f, 0.50f, 0.40f, 270f, 0.085f, 0.060f);
            AddArc(segments, 0.50f, 0.50f, 0.40f, 25f, 90f, 0.050f, 24);
            AddArrow(triangles, 0.50f, 0.50f, 0.40f, 90f, 0.085f, 0.060f);
        }

        private static void AddWenGlyph(List<Segment> segments)
        {
            // "文": slanted dot, bar, curved 撇/捺
            AddSegment(segments, 0.18f, 0.461f, 0.47f, 0.461f, 0.048f); // 横
            AddSegment(segments, 0.31f, 0.375f, 0.345f, 0.425f, 0.044f); // 点（斜）
            AddCurve(segments, 0.229f, 0.486f, 0.25f, 0.63f, 0.47f, 0.755f, 0.046f, 24); // 捺
            AddCurve(segments, 0.421f, 0.486f, 0.40f, 0.63f, 0.18f, 0.755f, 0.046f, 24); // 撇
        }

        private static void AddAGlyph(List<Segment> segments)
        {
            // "A": wide sans-serif A with a low crossbar
            AddSegment(segments, 0.69f, 0.21f, 0.54f, 0.55f, 0.044f);
            AddSegment(segments, 0.69f, 0.21f, 0.84f, 0.55f, 0.044f);
            AddSegment(segments, 0.582f, 0.4225f, 0.798f, 0.4225f, 0.042f);
        }

        private static void AppendTransformed(
            List<Segment> target,
            List<Segment> source,
            float fromCenterX,
            float fromCenterY,
            float toCenterX,
            float toCenterY,
            float scale)
        {
            for (var i = 0; i < source.Count; i++)
            {
                var s = source[i];
                target.Add(new Segment
                {
                    X0 = toCenterX + (s.X0 - fromCenterX) * scale,
                    Y0 = toCenterY + (s.Y0 - fromCenterY) * scale,
                    X1 = toCenterX + (s.X1 - fromCenterX) * scale,
                    Y1 = toCenterY + (s.Y1 - fromCenterY) * scale,
                    HalfWidth = s.HalfWidth * scale
                });
            }
        }

        private static void AddSegment(
            List<Segment> segments, float x0, float y0, float x1, float y1, float width)
        {
            segments.Add(new Segment
            {
                X0 = x0,
                Y0 = y0,
                X1 = x1,
                Y1 = y1,
                HalfWidth = width * 0.5f
            });
        }

        private static void AddArc(
            List<Segment> segments,
            float centerX,
            float centerY,
            float radius,
            float fromDegrees,
            float toDegrees,
            float width,
            int steps)
        {
            var previousX = 0f;
            var previousY = 0f;
            for (var i = 0; i <= steps; i++)
            {
                var angle = (fromDegrees + (toDegrees - fromDegrees) * i / steps) * Mathf.Deg2Rad;
                var x = centerX + radius * Mathf.Cos(angle);
                var y = centerY + radius * Mathf.Sin(angle);
                if (i > 0)
                {
                    AddSegment(segments, previousX, previousY, x, y, width);
                }

                previousX = x;
                previousY = y;
            }
        }

        private static void AddCurve(
            List<Segment> segments,
            float x0,
            float y0,
            float controlX,
            float controlY,
            float x1,
            float y1,
            float width,
            int steps)
        {
            var previousX = x0;
            var previousY = y0;
            for (var i = 1; i <= steps; i++)
            {
                var t = i / (float)steps;
                var u = 1f - t;
                var x = u * u * x0 + 2f * u * t * controlX + t * t * x1;
                var y = u * u * y0 + 2f * u * t * controlY + t * t * y1;
                AddSegment(segments, previousX, previousY, x, y, width);
                previousX = x;
                previousY = y;
            }
        }

        private static void AddArrow(
            List<Triangle> triangles,
            float centerX,
            float centerY,
            float radius,
            float angleDegrees,
            float length,
            float halfBase)
        {
            var angle = angleDegrees * Mathf.Deg2Rad;
            var px = centerX + radius * Mathf.Cos(angle);
            var py = centerY + radius * Mathf.Sin(angle);
            var tangent = angle + Mathf.PI * 0.5f;
            var tx = Mathf.Cos(tangent);
            var ty = Mathf.Sin(tangent);
            var nx = -ty;
            var ny = tx;
            triangles.Add(new Triangle
            {
                X0 = px + tx * length,
                Y0 = py + ty * length,
                X1 = px + nx * halfBase,
                Y1 = py + ny * halfBase,
                X2 = px - nx * halfBase,
                Y2 = py - ny * halfBase
            });
        }

        // ---------------------------------------------------------- rasterizer

        private static bool Inside(
            float x, float y, List<Segment> segments, List<Triangle> triangles)
        {
            for (var i = 0; i < segments.Count; i++)
            {
                var s = segments[i];
                var dx = s.X1 - s.X0;
                var dy = s.Y1 - s.Y0;
                var lengthSq = dx * dx + dy * dy;
                var t = lengthSq > 1e-12f
                    ? ((x - s.X0) * dx + (y - s.Y0) * dy) / lengthSq
                    : 0f;
                if (t < 0f)
                {
                    t = 0f;
                }
                else if (t > 1f)
                {
                    t = 1f;
                }

                var qx = s.X0 + dx * t;
                var qy = s.Y0 + dy * t;
                var ddx = x - qx;
                var ddy = y - qy;
                if (ddx * ddx + ddy * ddy <= s.HalfWidth * s.HalfWidth)
                {
                    return true;
                }
            }

            for (var i = 0; i < triangles.Count; i++)
            {
                var t = triangles[i];
                var d1 = (x - t.X1) * (t.Y0 - t.Y1) - (t.X0 - t.X1) * (y - t.Y1);
                var d2 = (x - t.X2) * (t.Y1 - t.Y2) - (t.X1 - t.X2) * (y - t.Y2);
                var d3 = (x - t.X0) * (t.Y2 - t.Y0) - (t.X2 - t.X0) * (y - t.Y0);
                var hasNegative = d1 < 0f || d2 < 0f || d3 < 0f;
                var hasPositive = d1 > 0f || d2 > 0f || d3 > 0f;
                if (!(hasNegative && hasPositive))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
