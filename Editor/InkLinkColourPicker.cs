using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace InkLink
{
    /// <summary>
    /// Big, zoomable view of a tattoo image for picking glow colours: hover to see the colour, click to add it.
    /// </summary>
    public class InkLinkColourPicker : EditorWindow
    {
        InkLinkWindow owner;
        int layerIndex;
        int glowIndex = -1;      // -1 = the tattoo's own glow, 0.. = its extra glow effects
        Texture2D readable;      // CPU copy of the image, so any texture (even non-readable) can be picked from
        Texture2D source;
        float zoom = 1f;
        Vector2 scroll;
        Color hover; bool hasHover;
        // zone painting: only picked colours inside the zone glow
        [SerializeField] int mode;                 // 0 = pick colours, 1 = paint glow zone, 2 = paint cover zone
        [SerializeField] float brush = 0.06f;      // brush radius, fraction of the image width
        [SerializeField] float gapClose = 0.012f;  // Fill outline: gaps up to this size (fraction of the width) count as closed
        Texture2D zone;                            // CPU copy of the zone mask being painted (white = glows)
        Texture2D zoneSource;
        Texture2D zoneOverlay;                     // what the zone looks like over the image
        bool zoneDirty, painting;

        public static void Open(InkLinkWindow owner, int layerIndex, int glowIndex = -1, bool cover = false)
        {
            var w = GetWindow<InkLinkColourPicker>(true, cover ? "InkLink - cover zone" : "InkLink - pick glow colours", true);
            if (w.zoneDirty) w.SaveZone();
            w.owner = owner; w.layerIndex = layerIndex; w.glowIndex = cover ? -1 : glowIndex;
            if (cover) w.mode = 2; else if (w.mode == 2) w.mode = 0;
            w.minSize = new Vector2(420, 480);
            w.wantsMouseMove = true;
            w.Show();
        }

        InkLayer Layer
        {
            get
            {
                var p = owner ? owner.Project : null;
                return p && layerIndex >= 0 && layerIndex < p.layers.Count ? p.layers[layerIndex] : null;
            }
        }

        /// <summary>The extra glow effect being edited, or null for the tattoo's own glow.</summary>
        GlowEffect Effect(InkLayer l) =>
            glowIndex >= 0 && l.moreGlows != null && glowIndex < l.moreGlows.Count ? l.moreGlows[glowIndex] : null;

        List<Color> Keys(InkLayer l)
        {
            var g = Effect(l);
            if (g != null) return g.glowPickedColours ??= new List<Color>();
            return l.glowPickedColours ??= new List<Color>();
        }

        void OnDisable()
        {
            if (zoneDirty) SaveZone();
            if (readable) DestroyImmediate(readable);
            if (zone) DestroyImmediate(zone);
            if (zoneOverlay) DestroyImmediate(zoneOverlay);
        }

        /// <summary>Which mask is painted: 1 = glow zone, 2 = cover zone.</summary>
        int Target => mode == 2 ? 2 : 1;
        int zoneTarget = 1;    // which mask the zone in memory belongs to

        Texture2D ZoneMask(InkLayer l, int target)
        {
            if (target == 2) return l.coverMask;
            var g = Effect(l); return g != null ? g.glowMask : l.glowMask;
        }

        Texture2D zoneImage;   // the tattoo image the zone belongs to
        void EnsureZone(InkLayer l)
        {
            var current = ZoneMask(l, Target);
            if (zone && zoneSource == current && zoneImage == l.image && zoneTarget == Target) return;
            if (zone && zoneDirty) SaveZone();   // painted, then switched: keep what was painted
            current = ZoneMask(l, Target);
            if (zone) DestroyImmediate(zone);
            zoneSource = current; zoneImage = l.image; zoneTarget = Target; _zoneEmpty = null;
            int w = Mathf.Min(512, l.image.width), h = Mathf.Max(8, Mathf.RoundToInt(w * (float)l.image.height / l.image.width));
            zone = new Texture2D(w, h, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave };
            if (current)
            {
                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var prev = RenderTexture.active;
                Graphics.Blit(current, rt);
                RenderTexture.active = rt;
                zone.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                zone.Apply();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
            else
            {
                var px = new Color32[w * h];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, 255);
                zone.SetPixels32(px); zone.Apply();
            }
            RebuildOverlay();
        }

        void RebuildOverlay()
        {
            if (!zoneOverlay || zoneOverlay.width != zone.width || zoneOverlay.height != zone.height)
            {
                if (zoneOverlay) DestroyImmediate(zoneOverlay);
                zoneOverlay = new Texture2D(zone.width, zone.height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            }
            var z = zone.GetPixels32();
            var o = new Color32[z.Length];
            var on = zoneTarget == 2 ? new Color32(255, 140, 60, 110) : new Color32(80, 255, 120, 90);
            for (int i = 0; i < z.Length; i++) o[i] = z[i].r > 127 ? on : new Color32(0, 0, 0, 150);
            zoneOverlay.SetPixels32(o); zoneOverlay.Apply();
        }

        bool ZoneEmpty()
        {
            foreach (var c in zone.GetPixels32()) if (c.r > 127) return false;
            return true;
        }

        void PaintAt(float u, float v, bool erase)
        {
            int w = zone.width, h = zone.height;
            float r = brush * w;
            int cx = Mathf.RoundToInt(u * w), cy = Mathf.RoundToInt(v * h), ri = Mathf.CeilToInt(r);
            var px = zone.GetPixels32();
            byte val = erase ? (byte)0 : (byte)255;
            for (int y = Mathf.Max(0, cy - ri); y < Mathf.Min(h, cy + ri + 1); y++)
                for (int x = Mathf.Max(0, cx - ri); x < Mathf.Min(w, cx + ri + 1); x++)
                    if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r) px[y * w + x] = new Color32(val, val, val, 255);
            zone.SetPixels32(px); zone.Apply();
            RebuildOverlay();
            zoneDirty = true;
        }

        /// <summary>Saves the zone as a mask texture next to the project and uses it for this glow (empty zone = whole image).</summary>
        void SaveZone()
        {
            zoneDirty = false;
            var l = Layer;
            if (l == null || !zone || !owner || !owner.Project) return;
            int t = zoneTarget;
            if (ZoneEmpty()) { Change(l, () => SetZone(l, t, null)); zoneSource = null; return; }
            string folder = t == 2 ? "Cover zones" : "Glow zones";
            string dir = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(owner.Project)).Replace('\\', '/') + "/" + folder;
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(System.IO.Path.GetDirectoryName(dir).Replace('\\', '/'), folder);
            var existing = ZoneMask(l, t);
            string path = existing && AssetDatabase.GetAssetPath(existing).StartsWith(dir) ? AssetDatabase.GetAssetPath(existing)
                : AssetDatabase.GenerateUniqueAssetPath(t == 2 ? $"{dir}/{l.name} cover.png"
                    : $"{dir}/{l.name} zone{(glowIndex >= 0 ? " " + (glowIndex + 2) : "")}.png");
            System.IO.File.WriteAllBytes(path, zone.EncodeToPNG());
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter imp)
            {
                imp.sRGBTexture = false; imp.wrapMode = TextureWrapMode.Clamp; imp.mipmapEnabled = true;
                imp.textureCompression = TextureImporterCompression.Uncompressed; imp.alphaSource = TextureImporterAlphaSource.None;
                imp.SaveAndReimport();
            }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Change(l, () => SetZone(l, t, tex));
            zoneSource = tex;
        }

        void SetZone(InkLayer l, int target, Texture2D t)
        {
            if (target == 2) { l.coverMask = t; return; }
            var g = Effect(l);
            if (g != null) g.glowMask = t; else l.glowMask = t;
        }

        /// <summary>
        /// Cover zone from the tattoo's outline: everything inside its silhouette (holes included, e.g. the white of a skull).
        /// Small gaps in the outline are closed first, so the inside doesn't leak out through them.
        /// </summary>
        void FillOutline(Texture2D img)
        {
            EnsureReadable(img);
            int w = zone.width, h = zone.height;
            var ink = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    ink[y * w + x] = readable.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h).a > 0.15f;
            int gap = Mathf.Max(2, Mathf.RoundToInt(w * gapClose));
            var closed = Grow(ink, w, h, gap, true);
            // flood the outside from the border
            var outside = new bool[w * h];
            var stack = new Stack<int>();
            void Seed(int i) { if (!closed[i] && !outside[i]) { outside[i] = true; stack.Push(i); } }
            for (int x = 0; x < w; x++) { Seed(x); Seed((h - 1) * w + x); }
            for (int y = 0; y < h; y++) { Seed(y * w); Seed(y * w + w - 1); }
            while (stack.Count > 0)
            {
                int i = stack.Pop(), x = i % w, y = i / w;
                if (x > 0) Seed(i - 1);
                if (x < w - 1) Seed(i + 1);
                if (y > 0) Seed(i - w);
                if (y < h - 1) Seed(i + w);
            }
            var inside = new bool[w * h];
            for (int i = 0; i < inside.Length; i++) inside[i] = !outside[i];
            inside = Grow(inside, w, h, gap, false);   // shrink back to the real outline
            var px = zone.GetPixels32();
            for (int i = 0; i < px.Length; i++)
                if (inside[i] || ink[i]) px[i] = new Color32(255, 255, 255, 255);
            zone.SetPixels32(px); zone.Apply();
            RebuildOverlay(); SaveZone(); _zoneEmpty = null;
        }

        /// <summary>Square grow (dilate) or shrink (erode) of a mask by r pixels, separable.</summary>
        static bool[] Grow(bool[] m, int w, int h, int r, bool dilate)
        {
            var tmp = new bool[w * h]; var res = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool v = !dilate;
                    for (int k = Mathf.Max(0, x - r); k <= Mathf.Min(w - 1, x + r); k++)
                        if (m[y * w + k] == dilate) { v = dilate; break; }
                    tmp[y * w + x] = v;
                }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool v = !dilate;
                    for (int k = Mathf.Max(0, y - r); k <= Mathf.Min(h - 1, y + r); k++)
                        if (tmp[k * w + x] == dilate) { v = dilate; break; }
                    res[y * w + x] = v;
                }
            return res;
        }

        void EnsureReadable(Texture2D img)
        {
            if (source == img && readable) return;
            if (readable) DestroyImmediate(readable);
            source = img;
            var rt = RenderTexture.GetTemporary(img.width, img.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(img, rt);
            RenderTexture.active = rt;
            readable = new Texture2D(img.width, img.height, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.HideAndDontSave };
            readable.ReadPixels(new Rect(0, 0, img.width, img.height), 0, 0);
            readable.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
        }

        void OnGUI()
        {
            var l = Layer;
            if (l == null || !l.image) { EditorGUILayout.HelpBox("Select a tattoo with an image in InkLink first.", MessageType.Info); return; }
            EnsureReadable(l.image);
            var keys = Keys(l);

            mode = GUILayout.Toolbar(mode, new[] { "🎨 Pick colours", "🖌 Glow zone", "🛡 Cover zone" }, GUILayout.Height(24));
            EnsureZone(l);
            EditorGUILayout.LabelField(mode == 0
                ? $"{l.name}{(glowIndex >= 0 ? $" - glow effect {glowIndex + 2}" : "")}: click a colour in the image to make it glow"
                : mode == 1
                ? "Paint where the picked colours may glow (e.g. only the eyes). Left = paint, right or Shift = erase. Nothing painted = everywhere."
                : $"{l.name}: paint where this tattoo hides the tattoos below it, even where it has no ink (e.g. the white inside a skull). " +
                  "Left = paint, right or Shift = erase. The tattoo must be lower in the list (= on top) than the ones it covers.",
                EditorStyles.wordWrappedLabel);
            if (mode == 2)
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("✨ Fill the outline", "Covers everything inside the tattoo's outline, holes included. Fine-tune with the brush after."), GUILayout.Height(22)))
                        FillOutline(l.image);
                    gapClose = EditorGUILayout.Slider(new GUIContent("Close gaps", "Gaps in the outline up to this size count as closed (bigger = fills more)."), gapClose, 0.002f, 0.05f);
                }
            if (mode != 0)
                using (new EditorGUILayout.HorizontalScope())
                {
                    brush = EditorGUILayout.Slider("Brush size", brush, 0.01f, 0.3f);
                    if (GUILayout.Button("Clear zone", GUILayout.Width(80)))
                    {
                        var px = zone.GetPixels32(); for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, 255);
                        zone.SetPixels32(px); zone.Apply(); RebuildOverlay(); SaveZone();
                    }
                }
            using (new EditorGUILayout.HorizontalScope())
            {
                zoom = EditorGUILayout.Slider("Zoom", zoom, 0.25f, 8f);
                if (GUILayout.Button("Fit", GUILayout.Width(40))) zoom = 1f;
            }

            // image area
            var area = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float fit = Mathf.Min(area.width / l.image.width, area.height / l.image.height);
            var size = new Vector2(l.image.width, l.image.height) * fit * zoom;
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, Mathf.Max(size.x, area.width - 16), Mathf.Max(size.y, area.height - 16)));
            var r = new Rect(Mathf.Max(0, (area.width - size.x) * 0.5f), Mathf.Max(0, (area.height - size.y) * 0.5f), size.x, size.y);
            EditorGUI.DrawTextureTransparent(r, l.image, ScaleMode.StretchToFill);
            bool showZone = mode != 0 || !ZoneEmptyCached;
            if (showZone && zoneOverlay) GUI.DrawTexture(r, zoneOverlay, ScaleMode.StretchToFill, true);

            var e = Event.current;
            hasHover = false;
            if (mode != 0)
            {
                if (r.Contains(e.mousePosition))
                {
                    float u = (e.mousePosition.x - r.x) / r.width, v = 1f - (e.mousePosition.y - r.y) / r.height;
                    Handles.color = Color.white;
                    Handles.DrawWireDisc(e.mousePosition, Vector3.forward, brush * r.width);
                    if ((e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && (e.button == 0 || e.button == 1))
                    {
                        painting = true;
                        PaintAt(u, v, e.button == 1 || e.shift);
                        e.Use();
                    }
                }
                if (e.type == EventType.MouseUp && painting) { painting = false; SaveZone(); _zoneEmpty = ZoneEmpty(); }
                if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag) Repaint();
            }
            else if (r.Contains(e.mousePosition))
            {
                float u = (e.mousePosition.x - r.x) / r.width, v = 1f - (e.mousePosition.y - r.y) / r.height;
                var c = readable.GetPixelBilinear(u, v);
                if (c.a > 0.1f)
                {
                    hover = c; hasHover = true;
                    EditorGUIUtility.AddCursorRect(r, MouseCursor.ArrowPlus);
                    if (e.type == EventType.MouseDown && e.button == 0)
                    {
                        AddColour(new Color(c.r, c.g, c.b, 1f));
                        e.Use();
                    }
                }
            }
            GUI.EndScrollView();
            if (e.type == EventType.MouseMove) Repaint();

            // hover + picked colours
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(hasHover ? "Under the mouse:" : "Move the mouse over the image", GUILayout.Width(150));
                var sw = GUILayoutUtility.GetRect(40, 18, GUILayout.Width(40));
                if (hasHover) EditorGUI.DrawRect(sw, new Color(hover.r, hover.g, hover.b, 1));
            }
            EditorGUILayout.LabelField($"Glowing colours ({keys.Count}/{InkLinkApply.MaxGlowColours})", EditorStyles.miniBoldLabel);
            int remove = -1;
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    var sw = GUILayoutUtility.GetRect(34, 22, GUILayout.Width(34));
                    EditorGUI.DrawRect(sw, keys[i]);
                    if (GUILayout.Button(new GUIContent("×", "Remove this colour"), GUILayout.Width(20))) remove = i;
                }
                GUILayout.FlexibleSpace();
            }
            if (remove >= 0) Change(l, () => keys.RemoveAt(remove));
            if (keys.Count >= InkLinkApply.MaxGlowColours)
                EditorGUILayout.HelpBox($"Up to {InkLinkApply.MaxGlowColours} colours. Remove one (×) to pick another.", MessageType.None);
        }

        bool? _zoneEmpty;
        bool ZoneEmptyCached => _zoneEmpty ??= zone == null || ZoneEmpty();

        void AddColour(Color c)
        {
            var l = Layer;
            if (l == null) return;
            var keys = Keys(l);
            if (keys.Count >= InkLinkApply.MaxGlowColours) return;
            Change(l, () =>
            {
                var g = Effect(l);
                if (g != null) { g.glow = true; g.glowArea = GlowArea.PickedColours; }
                else { l.glow = true; l.glowArea = GlowArea.PickedColours; }
                keys.Add(c);
            });
        }

        void Change(InkLayer l, System.Action change)
        {
            Undo.RecordObject(owner.Project, "InkLink glow colour");
            change();
            EditorUtility.SetDirty(owner.Project);
            owner.ProjectChangedExternally();
            Repaint();
        }
    }
}
