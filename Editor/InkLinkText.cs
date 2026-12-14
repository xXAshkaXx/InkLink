using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace InkLink
{
    /// <summary>
    /// Lettering with real fonts (no AI: always spelled right). Renders text from an installed Windows font or a font file
    /// in the project into a transparent image: fill colour, outline, drop shadow, letter spacing and an arc (text bent
    /// over or under a circle, like classic chest and back lettering).
    /// </summary>
    public static class InkLinkText
    {
        public class Settings
        {
            public string text = "InkLink";
            public string osFont = "Arial";
            public Font fontAsset;                 // a .ttf/.otf in the project wins over osFont
            public FontStyle style = FontStyle.Normal;
            public Color fill = Color.black;
            public float outline;                  // in % of the letter height
            public Color outlineColour = Color.white;
            public float shadow;                   // offset in % of the letter height
            public Color shadowColour = new Color(0, 0, 0, 0.6f);
            public float spacing;                  // extra space between letters, % of the letter height
            public float arc;                      // degrees the line bends over (+ = arch up, - = smile); single line only
            public float lineSpacing = 1.15f;
            public int align = 1;                  // 0 left, 1 centre, 2 right (several lines)
        }

        const int GlyphSize = 200;                 // font pixel size the glyphs are rasterised at
        static readonly Dictionary<string, Font> osFonts = new Dictionary<string, Font>();
        static string[] _installed;

        public static string[] InstalledFonts =>
            _installed ??= Font.GetOSInstalledFontNames().Distinct().OrderBy(n => n).ToArray();

        static Font GetFont(Settings s)
        {
            if (s.fontAsset) return s.fontAsset;
            if (!osFonts.TryGetValue(s.osFont ?? "", out var f) || !f)
            {
                f = Font.CreateDynamicFontFromOSFont(string.IsNullOrEmpty(s.osFont) ? "Arial" : s.osFont, GlyphSize);
                f.hideFlags = HideFlags.HideAndDontSave;
                osFonts[s.osFont ?? ""] = f;
            }
            return f;
        }

        struct Quad { public Vector2 a, b, c, d; public Vector2 ua, ub, uc, ud; }   // corners: bottom-left, top-left, top-right, bottom-right

        /// <summary>Renders the text. maxSize = the longer side of the image in pixels. Returns null if there is nothing to draw.</summary>
        public static Texture2D Render(Settings s, int maxSize)
        {
            if (string.IsNullOrEmpty(s.text) || string.IsNullOrWhiteSpace(s.text)) return null;
            var font = GetFont(s);
            if (!font) return null;
            string chars = new string(s.text.Where(c => c != '\n' && c != '\r').Distinct().ToArray());
            font.RequestCharactersInTexture(chars, GlyphSize, s.style);

            float em = GlyphSize;
            var lines = s.text.Replace("\r", "").Split('\n');
            var quads = new List<Quad>();
            float spacing = s.spacing / 100f * em;
            // line widths, for alignment
            var widths = lines.Select(line => line.Sum(ch => Advance(font, ch, s.style) + spacing) - (line.Length > 0 ? spacing : 0)).ToArray();
            float maxW = widths.Length > 0 ? widths.Max() : 0;
            bool arc = lines.Length == 1 && Mathf.Abs(s.arc) >= 1f && maxW > 0;

            for (int li = 0; li < lines.Length; li++)
            {
                string line = lines[li];
                float W = widths[li];
                float x0 = s.align == 0 ? -maxW / 2 : s.align == 2 ? maxW / 2 - W : -W / 2;
                float baseY = -li * em * s.lineSpacing;
                float pen = 0;
                foreach (char ch in line)
                {
                    if (!font.GetCharacterInfo(ch, out var ci, GlyphSize, s.style)) { pen += em * 0.3f + spacing; continue; }
                    float adv = ci.advance;
                    var q = new Quad
                    {
                        a = new Vector2(ci.minX, ci.minY), b = new Vector2(ci.minX, ci.maxY),
                        c = new Vector2(ci.maxX, ci.maxY), d = new Vector2(ci.maxX, ci.minY),
                        ua = ci.uvBottomLeft, ub = ci.uvTopLeft, uc = ci.uvTopRight, ud = ci.uvBottomRight,
                    };
                    if (!arc)
                    {
                        var o = new Vector2(x0 + pen, baseY);
                        q.a += o; q.b += o; q.c += o; q.d += o;
                    }
                    else
                    {
                        // bend the line over a circle: the glyph's centre sits on the arc, turned to follow it
                        float sgn = Mathf.Sign(s.arc);
                        float R = W / (Mathf.Abs(s.arc) * Mathf.Deg2Rad);
                        float centre = x0 + pen + adv / 2;           // x0 = -W/2 here
                        float th = centre / R;
                        var p = new Vector2(R * Mathf.Sin(th), sgn * (R * Mathf.Cos(th) - R));
                        float rot = -sgn * th;
                        float cs = Mathf.Cos(rot), sn = Mathf.Sin(rot);
                        Vector2 T(Vector2 v) { v.x -= adv / 2; return p + new Vector2(v.x * cs - v.y * sn, v.x * sn + v.y * cs); }
                        q.a = T(q.a); q.b = T(q.b); q.c = T(q.c); q.d = T(q.d);
                    }
                    quads.Add(q);
                    pen += adv + spacing;
                }
            }
            if (quads.Count == 0) return null;

            // bounds incl. outline and shadow
            float ol = s.outline / 100f * em, sh = s.shadow / 100f * em;
            var min = new Vector2(float.MaxValue, float.MaxValue); var max = new Vector2(float.MinValue, float.MinValue);
            foreach (var q in quads) foreach (var v in new[] { q.a, q.b, q.c, q.d }) { min = Vector2.Min(min, v); max = Vector2.Max(max, v); }
            float pad = ol + 4;
            min -= new Vector2(pad, pad + (sh > 0 ? sh : 0)); max += new Vector2(pad + (sh > 0 ? sh : 0), pad);
            var size = max - min;
            float scale = Mathf.Min(1.5f, maxSize / Mathf.Max(size.x, size.y));   // never blow the glyphs up much past their raster size
            int w = Mathf.Max(4, Mathf.CeilToInt(size.x * scale)), h = Mathf.Max(4, Mathf.CeilToInt(size.y * scale));

            // coverage masks (white on black), composited on the CPU: font shaders blend alpha in a way that can't stack layers right
            var fillM = Mask(font, quads, min, scale, w, h, new[] { Vector2.zero });
            var offs = new List<Vector2>();
            if (ol > 0)
                for (int ring = 1; ring <= 3; ring++)
                {
                    float r = ol * ring / 3f; int n = 8 + ring * 8;
                    for (int i = 0; i < n; i++) { float a = i * Mathf.PI * 2 / n; offs.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r); }
                }
            var outM = ol > 0 ? Mask(font, quads, min, scale, w, h, offs.ToArray()) : null;
            float[] shM = null;
            if (sh > 0)
            {
                var so = new Vector2(sh, -sh);
                var shOffs = (ol > 0 ? offs.Select(o => o + so) : Enumerable.Empty<Vector2>()).Append(so).ToArray();
                shM = Mask(font, quads, min, scale, w, h, shOffs);
            }

            var px = new Color[w * h];
            for (int i = 0; i < px.Length; i++)
            {
                Color c = new Color(0, 0, 0, 0);
                if (shM != null) c = Over(c, s.shadowColour, shM[i]);
                if (outM != null) c = Over(c, s.outlineColour, outM[i]);
                c = Over(c, s.fill, fillM[i]);
                px[i] = c;
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels(px); tex.Apply();
            return tex;
        }

        static float Advance(Font f, char ch, FontStyle st) =>
            f.GetCharacterInfo(ch, out var ci, GlyphSize, st) ? ci.advance : GlyphSize * 0.3f;

        /// <summary>Straight-alpha "over": paint colour col with coverage cov on top of dst.</summary>
        static Color Over(Color dst, Color col, float cov)
        {
            float a = col.a * cov;
            if (a <= 0) return dst;
            float outA = a + dst.a * (1 - a);
            var rgb = ((Vector4)col * a + (Vector4)dst * dst.a * (1 - a)) / Mathf.Max(outA, 1e-5f);
            return new Color(rgb.x, rgb.y, rgb.z, outA);
        }

        static float[] Mask(Font font, List<Quad> quads, Vector2 min, float scale, int w, int h, Vector2[] offsets)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear, 4);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(true, true, Color.black);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, w, 0, h);
            font.material.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.Color(Color.white);
            foreach (var o in offsets)
                foreach (var q in quads)
                {
                    GL.TexCoord(q.ua); GL.Vertex(P(q.a + o, min, scale));
                    GL.TexCoord(q.ub); GL.Vertex(P(q.b + o, min, scale));
                    GL.TexCoord(q.uc); GL.Vertex(P(q.c + o, min, scale));
                    GL.TexCoord(q.ud); GL.Vertex(P(q.d + o, min, scale));
                }
            GL.End();
            GL.PopMatrix();
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var c = t.GetPixels32();
            Object.DestroyImmediate(t);
            var m = new float[c.Length];
            for (int i = 0; i < c.Length; i++) m[i] = c[i].r / 255f;
            return m;
        }

        static Vector3 P(Vector2 v, Vector2 min, float scale) => new Vector3((v.x - min.x) * scale, (v.y - min.y) * scale, 0);
    }
}
