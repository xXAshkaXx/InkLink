using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace InkLink
{
    /// <summary>
    /// Edit a tattoo image: click a piece to remove it, erase with a brush, or let the AI repaint a painted area.
    /// The original file is never changed: saving writes "&lt;name&gt; edited.png" next to it.
    /// </summary>
    public class InkLinkImageEditor : EditorWindow
    {
        enum Tool { RemovePiece, Eraser, AIRepaint }

        // where the edited image goes back to
        InkLinkWindow owner; int layerIndex = -1;          // a tattoo in Studio
        Action<Texture2D> onApply;                         // or someone else (AI Designer results)
        Texture2D sourceImage;

        Texture2D work;          // the image being edited (RGBA32, readable)
        Color32[] original;      // as opened (right-click with the eraser brings it back)
        readonly List<Color32[]> undo = new List<Color32[]>();
        bool edited;

        [SerializeField] Tool tool;
        [SerializeField] float brush = 0.04f;
        [SerializeField] float pieceAlpha = 0.08f;      // pixels at least this opaque belong to a piece
        [SerializeField] string repaintPrompt = "";
        [SerializeField] float repaintStrength = 0.8f;
        bool[] mask; Texture2D maskOverlay; bool maskEmpty = true;
        float zoom = 1f; Vector2 scroll;
        bool painting;
        string status; MessageType statusType;
        UnityWebRequest pending;

        const string ServerPref = "InkLink.AIServer";

        /// <summary>Edit a tattoo of Tattoo Studio.</summary>
        public static void OpenForLayer(InkLinkWindow owner, int layerIndex)
        {
            var l = owner && owner.Project && layerIndex >= 0 && layerIndex < owner.Project.layers.Count ? owner.Project.layers[layerIndex] : null;
            if (l == null || !l.image) return;
            var w = GetWindow<InkLinkImageEditor>(true, "InkLink - edit image", true);
            w.Init(l.image);
            w.owner = owner; w.layerIndex = layerIndex; w.onApply = null;
        }

        /// <summary>Edit an image in memory (e.g. an AI design before it is used); apply gets the edited copy.</summary>
        public static void OpenForTexture(Texture2D tex, Action<Texture2D> apply)
        {
            if (!tex) return;
            var w = GetWindow<InkLinkImageEditor>(true, "InkLink - edit image", true);
            w.Init(tex);
            w.owner = null; w.layerIndex = -1; w.onApply = apply;
        }

        void Init(Texture2D img)
        {
            if (edited && work && EditorUtility.DisplayDialog("InkLink", "Keep the changes to the image you were editing?", "Keep (apply)", "Throw away"))
                Apply();
            Cleanup();
            sourceImage = img;
            work = ReadableCopy(img);
            original = work.GetPixels32();
            undo.Clear(); edited = false;
            mask = new bool[work.width * work.height]; maskEmpty = true;
            minSize = new Vector2(460, 560);
            wantsMouseMove = true;
            status = null;
            RebuildMaskOverlay();
            Show();
        }

        void OnDisable()
        {
            if (pending != null) { pending.Abort(); pending.Dispose(); pending = null; }
            EditorApplication.update -= Poll;
            Cleanup();
        }

        void Cleanup()
        {
            if (work) DestroyImmediate(work);
            if (maskOverlay) DestroyImmediate(maskOverlay);
        }

        internal static Texture2D ReadableCopy(Texture2D img)
        {
            var rt = RenderTexture.GetTemporary(img.width, img.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(img, rt);
            RenderTexture.active = rt;
            var t = new Texture2D(img.width, img.height, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.HideAndDontSave };
            t.ReadPixels(new Rect(0, 0, img.width, img.height), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return t;
        }

        // ------------------------------------------------------------------ UI
        void OnGUI()
        {
            if (!work) { EditorGUILayout.HelpBox("Open it from a tattoo in Tattoo Studio (✂ Edit image) or from an AI design.", MessageType.Info); return; }

            tool = (Tool)GUILayout.Toolbar((int)tool, new[] { "🧩 Remove piece", "🧽 Eraser", "🪄 AI repaint" }, GUILayout.Height(26));
            switch (tool)
            {
                case Tool.RemovePiece:
                    EditorGUILayout.LabelField("Click a part that isn't connected to the rest (a flower, a stray leaf, a splash) and it disappears.", EditorStyles.wordWrappedLabel);
                    pieceAlpha = EditorGUILayout.Slider(new GUIContent("Joined if more opaque than", "Faint pixels below this don't join pieces together. Higher = pieces separate more easily."), pieceAlpha, 0.01f, 0.6f);
                    break;
                case Tool.Eraser:
                    EditorGUILayout.LabelField("Left = erase. Right or Shift = paint the original back.", EditorStyles.wordWrappedLabel);
                    brush = EditorGUILayout.Slider("Brush size", brush, 0.005f, 0.2f);
                    break;
                case Tool.AIRepaint:
                    EditorGUILayout.LabelField("Paint over the part to change (right or Shift = unpaint), describe what should be there, press Repaint. " +
                                               "Leave the text empty to just fill it in to match the rest. Needs the AI server (as in AI Designer).", EditorStyles.wordWrappedLabel);
                    brush = EditorGUILayout.Slider("Brush size", brush, 0.005f, 0.2f);
                    repaintPrompt = EditorGUILayout.TextField(new GUIContent("What should be there", "e.g. \"flames\", \"a small crescent moon\". Empty = blend in with the surroundings."), repaintPrompt);
                    repaintStrength = EditorGUILayout.Slider(new GUIContent("How much to change", "Low = keeps the shapes, changes the details. High = paints something new."), repaintStrength, 0.3f, 1f);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(maskEmpty || pending != null))
                            if (GUILayout.Button(pending != null ? "Painting…" : "🪄 Repaint", GUILayout.Height(24))) Repaint_AI();
                        if (GUILayout.Button("Clear painted area", GUILayout.Width(130), GUILayout.Height(24))) { Array.Clear(mask, 0, mask.Length); maskEmpty = true; RebuildMaskOverlay(); }
                    }
                    break;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                zoom = EditorGUILayout.Slider("Zoom", zoom, 0.25f, 8f);
                if (GUILayout.Button("Fit", GUILayout.Width(40))) zoom = 1f;
            }

            var area = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float fit = Mathf.Min(area.width / work.width, area.height / work.height);
            var size = new Vector2(work.width, work.height) * fit * zoom;
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, Mathf.Max(size.x, area.width - 16), Mathf.Max(size.y, area.height - 16)));
            var r = new Rect(Mathf.Max(0, (area.width - size.x) * 0.5f), Mathf.Max(0, (area.height - size.y) * 0.5f), size.x, size.y);
            EditorGUI.DrawTextureTransparent(r, work, ScaleMode.StretchToFill);
            if (tool == Tool.AIRepaint && maskOverlay) GUI.DrawTexture(r, maskOverlay, ScaleMode.StretchToFill, true);
            HandleMouse(r);
            GUI.EndScrollView();

            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, statusType);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(undo.Count == 0))
                    if (GUILayout.Button("↶ Undo", GUILayout.Height(28), GUILayout.Width(80))) Undo_();
                using (new EditorGUI.DisabledScope(!edited))
                {
                    if (GUILayout.Button("Start over", GUILayout.Height(28), GUILayout.Width(90))) { PushUndo(); work.SetPixels32(original); work.Apply(); edited = false; }
                    if (GUILayout.Button(owner ? "💾 Save and use" : "✔ Apply", GUILayout.Height(28))) Apply();
                }
            }
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Z && (e.control || e.command) && undo.Count > 0) { Undo_(); e.Use(); }
        }

        void HandleMouse(Rect r)
        {
            var e = Event.current;
            if (!r.Contains(e.mousePosition)) { if (e.type == EventType.MouseUp) painting = false; return; }
            float u = (e.mousePosition.x - r.x) / r.width, v = 1f - (e.mousePosition.y - r.y) / r.height;
            if (tool != Tool.RemovePiece)
            {
                Handles.color = tool == Tool.AIRepaint ? new Color(1f, 0.5f, 1f) : Color.white;
                Handles.DrawWireDisc(e.mousePosition, Vector3.forward, brush * r.width);
            }
            else EditorGUIUtility.AddCursorRect(r, MouseCursor.ArrowMinus);

            bool down = e.type == EventType.MouseDown && (e.button == 0 || e.button == 1);
            bool drag = e.type == EventType.MouseDrag && painting;
            if (down || drag)
            {
                bool alt = e.button == 1 || e.shift;
                if (tool == Tool.RemovePiece) { if (down && e.button == 0) RemovePiece(u, v); }
                else
                {
                    if (down && tool == Tool.Eraser) PushUndo();
                    painting = true;
                    Brush(u, v, alt);
                }
                e.Use();
            }
            if (e.type == EventType.MouseUp) painting = false;
            if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag) Repaint();
        }

        // ------------------------------------------------------------------ tools
        void PushUndo()
        {
            undo.Add(work.GetPixels32());
            if (undo.Count > 30) undo.RemoveAt(0);
        }

        void Undo_()
        {
            work.SetPixels32(undo[undo.Count - 1]); work.Apply();
            undo.RemoveAt(undo.Count - 1);
            edited = undo.Count > 0;
            Repaint();
        }

        /// <summary>Removes the connected piece under the click (8-connected, pixels above the opacity limit).</summary>
        void RemovePiece(float u, float v)
        {
            int w = work.width, h = work.height;
            int sx = Mathf.Clamp((int)(u * w), 0, w - 1), sy = Mathf.Clamp((int)(v * h), 0, h - 1);
            var px = work.GetPixels32();
            byte lim = (byte)Mathf.Clamp(Mathf.RoundToInt(pieceAlpha * 255), 1, 254);
            // clicked a gap inside the piece? take the nearest opaque pixel within a few pixels
            int start = -1, reach = Mathf.Max(3, w / 200);
            float best = float.MaxValue;
            for (int y = Mathf.Max(0, sy - reach); y <= Mathf.Min(h - 1, sy + reach); y++)
                for (int x = Mathf.Max(0, sx - reach); x <= Mathf.Min(w - 1, sx + reach); x++)
                    if (px[y * w + x].a > lim) { float d = (x - sx) * (x - sx) + (y - sy) * (y - sy); if (d < best) { best = d; start = y * w + x; } }
            if (start < 0) { SetStatus("Nothing there - click on the piece itself.", MessageType.None); return; }

            var piece = new bool[w * h];
            var stack = new Stack<int>();
            piece[start] = true; stack.Push(start);
            int count = 0;
            while (stack.Count > 0)
            {
                int i = stack.Pop(), x = i % w, y = i / w; count++;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                        int j = yy * w + xx;
                        if (!piece[j] && px[j].a > lim) { piece[j] = true; stack.Push(j); }
                    }
            }
            int opaque = 0;
            foreach (var c in px) if (c.a > lim) opaque++;
            if (count > opaque * 0.9f)
            {
                SetStatus("That piece is joined to almost the whole design. Raise \"Joined if more opaque than\", or use the Eraser to cut it free first.", MessageType.Warning);
                return;
            }
            PushUndo();
            // the piece and its faint halo (anti-aliased edge) go
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (piece[i]) { px[i] = new Color32(0, 0, 0, 0); continue; }
                    if (px[i].a == 0 || px[i].a > lim) continue;
                    for (int dy = -2; dy <= 2; dy++)
                    {
                        int yy = y + dy; if (yy < 0 || yy >= h) continue;
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int xx = x + dx;
                            if (xx >= 0 && xx < w && piece[yy * w + xx]) { px[i] = new Color32(0, 0, 0, 0); dy = 3; break; }
                        }
                    }
                }
            work.SetPixels32(px); work.Apply();
            edited = true;
            SetStatus($"Removed a piece ({count:N0} px). Ctrl+Z to undo.", MessageType.None);
        }

        void Brush(float u, float v, bool alt)
        {
            int w = work.width, h = work.height;
            float rad = brush * w;
            int cx = Mathf.RoundToInt(u * w), cy = Mathf.RoundToInt(v * h), ri = Mathf.CeilToInt(rad + 1);
            if (tool == Tool.AIRepaint)
            {
                for (int y = Mathf.Max(0, cy - ri); y < Mathf.Min(h, cy + ri + 1); y++)
                    for (int x = Mathf.Max(0, cx - ri); x < Mathf.Min(w, cx + ri + 1); x++)
                        if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= rad * rad) mask[y * w + x] = !alt;
                maskEmpty = Array.IndexOf(mask, true) < 0;
                RebuildMaskOverlay();
                return;
            }
            var px = work.GetPixels32();
            for (int y = Mathf.Max(0, cy - ri); y < Mathf.Min(h, cy + ri + 1); y++)
                for (int x = Mathf.Max(0, cx - ri); x < Mathf.Min(w, cx + ri + 1); x++)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    float k = Mathf.Clamp01(rad - d);          // 1 px soft edge
                    if (k <= 0) continue;
                    int i = y * w + x;
                    if (alt)
                    {
                        var o = original[i];
                        px[i] = Color32.Lerp(px[i], o, k);
                    }
                    else px[i].a = (byte)(px[i].a * (1 - k));
                }
            work.SetPixels32(px); work.Apply();
            edited = true;
        }

        void RebuildMaskOverlay()
        {
            if (!work) return;
            // overlay at most 512 wide: cheap to rebuild on every brush step
            int w = Mathf.Min(512, work.width), h = Mathf.Max(1, Mathf.RoundToInt(w * (float)work.height / work.width));
            if (!maskOverlay || maskOverlay.width != w || maskOverlay.height != h)
            {
                if (maskOverlay) DestroyImmediate(maskOverlay);
                maskOverlay = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            }
            var o = new Color32[w * h];
            int W = work.width, H = work.height;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int sx = x * W / w, sy = y * H / h;
                    o[y * w + x] = mask[sy * W + sx] ? new Color32(255, 80, 255, 110) : new Color32(0, 0, 0, 0);
                }
            maskOverlay.SetPixels32(o); maskOverlay.Apply();
            Repaint();
        }

        // ------------------------------------------------------------------ AI repaint (img2img inpainting)
        void Repaint_AI()
        {
            string server = EditorPrefs.GetString(ServerPref, "http://127.0.0.1:7860");
            int W = work.width, H = work.height;
            // SDXL works best around 1 megapixel, sizes in multiples of 64
            float s = Mathf.Sqrt(1024f * 1024f / (W * H));
            int rw = Mathf.Max(256, Mathf.RoundToInt(W * s / 64f) * 64), rh = Mathf.Max(256, Mathf.RoundToInt(H * s / 64f) * 64);

            // the design on white paper (what the AI knows), and the mask (white = repaint), grown a little so the edge blends
            var src = work.GetPixels32();
            var paper = new Color32[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                var c = src[i]; float a = c.a / 255f;
                paper[i] = new Color32((byte)(c.r * a + 255 * (1 - a)), (byte)(c.g * a + 255 * (1 - a)), (byte)(c.b * a + 255 * (1 - a)), 255);
            }
            var paperTex = new Texture2D(W, H, TextureFormat.RGBA32, false); paperTex.SetPixels32(paper); paperTex.Apply();
            var m = new Color32[src.Length];
            for (int i = 0; i < m.Length; i++) m[i] = mask[i] ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
            var maskTex = new Texture2D(W, H, TextureFormat.RGBA32, false); maskTex.SetPixels32(m); maskTex.Apply();
            string initB64 = Convert.ToBase64String(Scaled(paperTex, rw, rh).EncodeToPNG());
            string maskB64 = Convert.ToBase64String(Scaled(maskTex, rw, rh).EncodeToPNG());
            DestroyImmediate(paperTex); DestroyImmediate(maskTex);

            string text = string.IsNullOrWhiteSpace(repaintPrompt) ? "continue the tattoo design seamlessly" : repaintPrompt.Trim();
            var req = new Img2Img
            {
                init_images = new[] { initB64 }, mask = maskB64,
                prompt = text + ", tattoo flash design, same style, clean lines, on a plain white background",
                negative_prompt = "photo, skin, body, text, watermark, blurry, low quality, frame, border, black background",
                denoising_strength = repaintStrength, mask_blur = 6, inpainting_fill = 1,
                inpaint_full_res = false, inpainting_mask_invert = 0, resize_mode = 0,
                width = rw, height = rh, steps = 28, cfg_scale = 6f, sampler_name = "DPM++ 2M", scheduler = "Karras", seed = -1,
                batch_size = 1, n_iter = 1,
            };
            var www = new UnityWebRequest(server.TrimEnd('/') + "/sdapi/v1/img2img", "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(req))),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 900
            };
            www.SetRequestHeader("Content-Type", "application/json");
            pending = www;
            www.SendWebRequest();
            EditorApplication.update -= Poll; EditorApplication.update += Poll;
            SetStatus("Painting… (the AI server must be running, as for AI Designer)", MessageType.None);
        }

        void Poll()
        {
            if (pending == null) { EditorApplication.update -= Poll; return; }
            if (!pending.isDone) return;
            var r = pending; pending = null;
            EditorApplication.update -= Poll;
            try
            {
                if (r.result != UnityWebRequest.Result.Success)
                {
                    SetStatus(r.result == UnityWebRequest.Result.ConnectionError
                        ? "Can't reach the AI server. Start it as for AI Designer (webui-user.bat with --api), then try again."
                        : $"The AI server said: {r.error}", MessageType.Error);
                    return;
                }
                var res = JsonUtility.FromJson<ImgResult>(r.downloadHandler.text);
                if (res?.images == null || res.images.Length == 0) { SetStatus("No image came back.", MessageType.Warning); return; }
                string b64 = res.images[0]; int comma = b64.IndexOf(',');
                if (b64.StartsWith("data:") && comma >= 0) b64 = b64.Substring(comma + 1);
                var got = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                got.LoadImage(Convert.FromBase64String(b64));
                var full = Scaled(got, work.width, work.height);
                DestroyImmediate(got);
                InkLinkAI.RemoveWhite(full);   // back to ink on transparency
                MergeMasked(full);
                DestroyImmediate(full);
                SetStatus("Repainted ✔  Not right? Ctrl+Z and press Repaint again (every try is different).", MessageType.Info);
            }
            catch (Exception e) { SetStatus(e.Message, MessageType.Error); }
            finally { r.Dispose(); Repaint(); }
        }

        /// <summary>Puts the AI result into the painted area only, with a soft edge.</summary>
        void MergeMasked(Texture2D result)
        {
            int w = work.width, h = work.height;
            int feather = Mathf.Max(2, w / 150);
            // distance-ish soft mask: box blur of the painted area
            var soft = new float[w * h];
            for (int i = 0; i < soft.Length; i++) soft[i] = mask[i] ? 1f : 0f;
            soft = BoxBlur(soft, w, h, feather);
            PushUndo();
            var px = work.GetPixels32();
            var rp = result.GetPixels32();
            for (int i = 0; i < px.Length; i++)
            {
                float k = Mathf.Clamp01(soft[i] * 2f);   // full inside, fading just past the painted edge
                if (k <= 0) continue;
                px[i] = Color32.Lerp(px[i], rp[i], k);
            }
            work.SetPixels32(px); work.Apply();
            edited = true;
        }

        static float[] BoxBlur(float[] a, int w, int h, int r)
        {
            var t = new float[a.Length]; var o = new float[a.Length];
            for (int y = 0; y < h; y++)
            {
                float sum = 0; int n = 0;
                for (int x = -r; x < w; x++)
                {
                    if (x + r < w) { sum += a[y * w + x + r]; n++; }
                    if (x - r - 1 >= 0) { sum -= a[y * w + x - r - 1]; n--; }
                    if (x >= 0) t[y * w + x] = sum / Mathf.Max(1, n);
                }
            }
            for (int x = 0; x < w; x++)
            {
                float sum = 0; int n = 0;
                for (int y = -r; y < h; y++)
                {
                    if (y + r < h) { sum += t[(y + r) * w + x]; n++; }
                    if (y - r - 1 >= 0) { sum -= t[(y - r - 1) * w + x]; n--; }
                    if (y >= 0) o[y * w + x] = sum / Mathf.Max(1, n);
                }
            }
            return o;
        }

        static Texture2D Scaled(Texture2D src, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            src.filterMode = FilterMode.Bilinear;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return t;
        }

        // ------------------------------------------------------------------ apply / save
        void Apply()
        {
            if (onApply != null)
            {
                var copy = new Texture2D(work.width, work.height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                copy.SetPixels32(work.GetPixels32()); copy.Apply();
                onApply(copy);
                edited = false;
                SetStatus("Applied ✔", MessageType.Info);
                return;
            }
            if (!owner || !owner.Project || layerIndex < 0 || layerIndex >= owner.Project.layers.Count) { SetStatus("The tattoo isn't open in Studio any more.", MessageType.Warning); return; }
            var l = owner.Project.layers[layerIndex];
            string srcPath = AssetDatabase.GetAssetPath(sourceImage);
            string dir = string.IsNullOrEmpty(srcPath) || !srcPath.StartsWith("Assets/") ? "Assets/InkLink Tattoos" : Path.GetDirectoryName(srcPath).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(dir)) { if (!AssetDatabase.IsValidFolder("Assets/InkLink Tattoos")) AssetDatabase.CreateFolder("Assets", "InkLink Tattoos"); dir = "Assets/InkLink Tattoos"; }
            string baseName = sourceImage ? sourceImage.name : "tattoo";
            if (!baseName.EndsWith(" edited")) baseName += " edited";
            // the edited copy of an edited copy overwrites itself; the original is never touched
            string path = srcPath.EndsWith(" edited.png") ? srcPath : AssetDatabase.GenerateUniqueAssetPath($"{dir}/{baseName}.png");
            File.WriteAllBytes(path, work.EncodeToPNG());
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter imp)
            {
                var srcImp = AssetImporter.GetAtPath(srcPath) as TextureImporter;
                imp.alphaIsTransparency = true;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.mipmapEnabled = true;
                imp.anisoLevel = 8;
                imp.textureCompression = srcImp ? srcImp.textureCompression : TextureImporterCompression.CompressedHQ;
                imp.maxTextureSize = srcImp ? srcImp.maxTextureSize : 4096;
                imp.SaveAndReimport();
            }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Undo.RecordObject(owner.Project, "InkLink edit image");
            l.image = tex;
            EditorUtility.SetDirty(owner.Project);
            owner.ProjectChangedExternally();
            sourceImage = tex;
            edited = false;
            SetStatus($"Saved as {path} and used for the tattoo ✔  (the original file is unchanged)", MessageType.Info);
        }

        void SetStatus(string s, MessageType t) { status = s; statusType = t; Repaint(); }

        [Serializable] class Img2Img
        {
            public string[] init_images;
            public string mask, prompt, negative_prompt, sampler_name, scheduler;
            public float denoising_strength, cfg_scale;
            public int mask_blur, inpainting_fill, inpainting_mask_invert, resize_mode, width, height, steps, seed, batch_size, n_iter;
            public bool inpaint_full_res;
        }
        [Serializable] class ImgResult { public string[] images; }
    }
}
