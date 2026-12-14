using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace InkLink
{
    /// <summary>
    /// Animated tattoos: turns a GIF (or several images) into one grid texture of frames, which the tattoo layer shader plays.
    /// </summary>
    public static class InkLinkAnim
    {
        public const int MaxFrames = 64;
        const int MaxFrameSide = 512;
        const int MaxAtlas = 4096;

        public class Result { public Texture2D atlas; public int cols, rows, frames; public float fps; }

        // ---------------------------------------------------------------- building the grid
        /// <summary>Packs frames (top-down RGBA rows, all the same size) into a grid texture asset. Returns null on failure.</summary>
        public static Result BuildAtlas(List<Texture2D> frames, float fps, bool removeWhite, string assetPath)
        {
            if (frames == null || frames.Count == 0) return null;
            if (frames.Count > MaxFrames)   // keep it light: take every n-th frame, keep the speed
            {
                float step = frames.Count / (float)MaxFrames;
                fps /= step;
                frames = Enumerable.Range(0, MaxFrames).Select(i => frames[Mathf.Min(frames.Count - 1, Mathf.FloorToInt(i * step))]).ToList();
            }
            int n = frames.Count;
            int cols = Mathf.CeilToInt(Mathf.Sqrt(n)), rows = Mathf.CeilToInt(n / (float)cols);
            int srcW = frames[0].width, srcH = frames[0].height;
            float fit = Mathf.Min(1f, MaxFrameSide / (float)Mathf.Max(srcW, srcH));
            fit = Mathf.Min(fit, MaxAtlas / (float)(srcW * cols), MaxAtlas / (float)(srcH * rows));
            int fw = Mathf.Max(4, Mathf.RoundToInt(srcW * fit)), fh = Mathf.Max(4, Mathf.RoundToInt(srcH * fit));

            var atlas = new Texture2D(fw * cols, fh * rows, TextureFormat.RGBA32, false);
            var clear = new Color32[atlas.width * atlas.height];
            atlas.SetPixels32(clear);
            for (int i = 0; i < n; i++)
            {
                int c = i % cols, r = i / cols;
                var px = FramePixels(frames[i], fw, fh);   // CPU: keeps the transparency exactly
                atlas.SetPixels32(c * fw, (rows - 1 - r) * fh, fw, fh, px);   // frame 0 = top-left
            }
            atlas.Apply();
            if (removeWhite) InkLinkAI.RemoveWhite(atlas);

            Directory.CreateDirectory(Path.GetDirectoryName(assetPath));
            File.WriteAllBytes(assetPath, atlas.EncodeToPNG());
            Object.DestroyImmediate(atlas);
            AssetDatabase.ImportAsset(assetPath);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter imp)
            {
                imp.alphaIsTransparency = true;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.mipmapEnabled = true;
                imp.anisoLevel = 8;
                imp.npotScale = TextureImporterNPOTScale.None;   // the grid must stay exact
                imp.maxTextureSize = MaxAtlas;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                imp.SaveAndReimport();
            }
            return new Result { atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath), cols = cols, rows = rows, frames = n, fps = fps };
        }

        /// <summary>A frame scaled to fw x fh on the CPU (bilinear, premultiplied so transparent edges don't turn dark).</summary>
        static Color32[] FramePixels(Texture2D src, int fw, int fh)
        {
            Color32[] sp; int sw = src.width, sh = src.height;
            if (src.isReadable) sp = src.GetPixels32();
            else
            {
                // a copy of the file's pixels, without the GPU (whose blits can lose alpha inside editor windows)
                var path = AssetDatabase.GetAssetPath(src);
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (string.IsNullOrEmpty(path) || !File.Exists(path) || !t.LoadImage(File.ReadAllBytes(path))) { Object.DestroyImmediate(t); throw new Exception($"Can't read {src.name}."); }
                sp = t.GetPixels32(); sw = t.width; sh = t.height;
                Object.DestroyImmediate(t);
            }
            var outp = new Color32[fw * fh];
            for (int y = 0; y < fh; y++)
            {
                float fy = (y + 0.5f) * sh / fh - 0.5f; int y0 = Mathf.Clamp((int)Mathf.Floor(fy), 0, sh - 1), y1 = Mathf.Min(y0 + 1, sh - 1); float ty = Mathf.Clamp01(fy - y0);
                for (int x = 0; x < fw; x++)
                {
                    float fx = (x + 0.5f) * sw / fw - 0.5f; int x0 = Mathf.Clamp((int)Mathf.Floor(fx), 0, sw - 1), x1 = Mathf.Min(x0 + 1, sw - 1); float tx = Mathf.Clamp01(fx - x0);
                    Vector4 acc = Vector4.zero;
                    void Add(Color32 c, float w) { float a = c.a / 255f * w; acc += new Vector4(c.r / 255f * a, c.g / 255f * a, c.b / 255f * a, a); }
                    Add(sp[y0 * sw + x0], (1 - tx) * (1 - ty)); Add(sp[y0 * sw + x1], tx * (1 - ty));
                    Add(sp[y1 * sw + x0], (1 - tx) * ty); Add(sp[y1 * sw + x1], tx * ty);
                    float aa = acc.w;
                    outp[y * fw + x] = aa > 1e-4f ? new Color32((byte)(acc.x / aa * 255 + 0.5f), (byte)(acc.y / aa * 255 + 0.5f), (byte)(acc.z / aa * 255 + 0.5f), (byte)(aa * 255 + 0.5f)) : new Color32(0, 0, 0, 0);
                }
            }
            return outp;
        }

        public static string NewAssetPath(string name)
        {
            const string folder = "Assets/InkLink Tattoos/Animated";
            if (!AssetDatabase.IsValidFolder("Assets/InkLink Tattoos")) AssetDatabase.CreateFolder("Assets", "InkLink Tattoos");
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/InkLink Tattoos", "Animated");
            string slug = new string((name ?? "").Take(40).Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');
            return AssetDatabase.GenerateUniqueAssetPath($"{folder}/{(string.IsNullOrEmpty(slug) ? "animation" : slug)}.png");
        }

        /// <summary>Frames from a GIF file. Returns the frames (temporary textures - destroy them) and the GIF's speed.</summary>
        public static List<Texture2D> FromGif(string file, out float fps)
        {
            var gif = Gif.Decode(File.ReadAllBytes(file));
            var list = new List<Texture2D>();
            foreach (var f in gif.frames)
            {
                var t = new Texture2D(gif.width, gif.height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                // GIF rows go top-down, textures bottom-up
                var px = new Color32[f.Length];
                for (int y = 0; y < gif.height; y++) Array.Copy(f, y * gif.width, px, (gif.height - 1 - y) * gif.width, gif.width);
                t.SetPixels32(px); t.Apply();
                list.Add(t);
            }
            float avg = gif.delays.Count > 0 ? (float)gif.delays.Average() : 10f;   // 1/100 s
            fps = Mathf.Clamp(100f / Mathf.Max(avg, 2f), 1f, 60f);
            return list;
        }

        // ---------------------------------------------------------------- tiny GIF decoder
        class Gif
        {
            public int width, height;
            public List<Color32[]> frames = new List<Color32[]>();
            public List<int> delays = new List<int>();

            public static Gif Decode(byte[] d)
            {
                if (d.Length < 13 || d[0] != 'G' || d[1] != 'I' || d[2] != 'F') throw new Exception("Not a GIF file.");
                var g = new Gif { width = d[6] | d[7] << 8, height = d[8] | d[9] << 8 };
                int pos = 10;
                byte flags = d[pos++]; byte bgIndex = d[pos++]; pos++;   // aspect
                Color32[] global = null;
                if ((flags & 0x80) != 0) { int sz = 2 << (flags & 7); global = Palette(d, pos, sz); pos += sz * 3; }
                var canvas = new Color32[g.width * g.height];
                Color32[] saved = null;
                int transparent = -1, disposal = 0, delay = 10;
                while (pos < d.Length)
                {
                    byte block = d[pos++];
                    if (block == 0x3B) break;            // trailer
                    if (block == 0x21)                   // extension
                    {
                        byte label = d[pos++];
                        if (label == 0xF9 && d[pos] >= 4)   // graphic control
                        {
                            byte pf = d[pos + 1];
                            disposal = (pf >> 2) & 7;
                            delay = d[pos + 2] | d[pos + 3] << 8;
                            transparent = (pf & 1) != 0 ? d[pos + 4] : -1;
                        }
                        pos = SkipBlocks(d, pos);
                        continue;
                    }
                    if (block != 0x2C) break;            // unknown: stop
                    int ix = d[pos] | d[pos + 1] << 8, iy = d[pos + 2] | d[pos + 3] << 8;
                    int iw = d[pos + 4] | d[pos + 5] << 8, ih = d[pos + 6] | d[pos + 7] << 8;
                    byte lf = d[pos + 8]; pos += 9;
                    var pal = global;
                    if ((lf & 0x80) != 0) { int sz = 2 << (lf & 7); pal = Palette(d, pos, sz); pos += sz * 3; }
                    bool interlaced = (lf & 0x40) != 0;
                    int minCode = d[pos++];
                    var data = new List<byte>();
                    while (pos < d.Length) { int len = d[pos++]; if (len == 0) break; for (int k = 0; k < len; k++) data.Add(d[pos + k]); pos += len; }
                    var idx = Lzw(data.ToArray(), minCode, iw * ih);

                    if (disposal == 3) saved = (Color32[])canvas.Clone();
                    int[] rowOrder = interlaced ? InterlaceRows(ih) : Enumerable.Range(0, ih).ToArray();
                    for (int row = 0; row < ih; row++)
                    {
                        int y = iy + rowOrder[row];
                        if (y < 0 || y >= g.height) continue;
                        for (int x = 0; x < iw; x++)
                        {
                            int px = ix + x; if (px < 0 || px >= g.width) continue;
                            int i = row * iw + x; if (i >= idx.Length) continue;
                            int ci = idx[i];
                            if (ci == transparent || pal == null || ci >= pal.Length) continue;
                            canvas[y * g.width + px] = pal[ci];
                        }
                    }
                    g.frames.Add((Color32[])canvas.Clone());
                    g.delays.Add(delay <= 1 ? 10 : delay);
                    if (disposal == 2)
                        for (int y = iy; y < Mathf.Min(iy + ih, g.height); y++)
                            for (int x = ix; x < Mathf.Min(ix + iw, g.width); x++) canvas[y * g.width + x] = default;
                    else if (disposal == 3 && saved != null) canvas = saved;
                    transparent = -1; disposal = 0; delay = 10;
                }
                if (g.frames.Count == 0) throw new Exception("The GIF has no frames.");
                return g;
            }

            static Color32[] Palette(byte[] d, int pos, int n)
            {
                var p = new Color32[n];
                for (int i = 0; i < n && pos + i * 3 + 2 < d.Length; i++) p[i] = new Color32(d[pos + i * 3], d[pos + i * 3 + 1], d[pos + i * 3 + 2], 255);
                return p;
            }

            static int SkipBlocks(byte[] d, int pos)
            {
                while (pos < d.Length) { int len = d[pos++]; if (len == 0) break; pos += len; }
                return pos;
            }

            static int[] InterlaceRows(int h)
            {
                var order = new List<int>();
                for (int y = 0; y < h; y += 8) order.Add(y);
                for (int y = 4; y < h; y += 8) order.Add(y);
                for (int y = 2; y < h; y += 4) order.Add(y);
                for (int y = 1; y < h; y += 2) order.Add(y);
                return order.ToArray();
            }

            static int[] Lzw(byte[] data, int minCode, int count)
            {
                var output = new int[count];
                int clear = 1 << minCode, end = clear + 1;
                int size = minCode + 1, next = end + 1;
                var prefix = new int[4096]; var suffix = new byte[4096]; var stack = new byte[4097];
                for (int i = 0; i < clear; i++) { prefix[i] = -1; suffix[i] = (byte)i; }
                int bits = 0, buf = 0, bp = 0, outPos = 0, old = -1; byte first = 0;
                while (outPos < count)
                {
                    while (bits < size) { if (bp >= data.Length) return output; buf |= data[bp++] << bits; bits += 8; }
                    int code = buf & ((1 << size) - 1); buf >>= size; bits -= size;
                    if (code == clear) { size = minCode + 1; next = end + 1; old = -1; continue; }
                    if (code == end) break;
                    if (old == -1) { output[outPos++] = code; old = code; first = (byte)code; continue; }
                    int cur = code, sp = 0;
                    if (code >= next) { stack[sp++] = first; cur = old; }
                    while (cur >= clear && sp < 4096) { stack[sp++] = suffix[cur]; cur = prefix[cur]; }
                    first = (byte)cur; stack[sp++] = first;
                    while (sp > 0 && outPos < count) output[outPos++] = stack[--sp];
                    if (next < 4096) { prefix[next] = old; suffix[next] = first; next++; if (next == (1 << size) && size < 12) size++; }
                    old = code;
                }
                return output;
            }
        }
    }
}
