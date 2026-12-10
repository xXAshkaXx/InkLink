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

        public static void Open(InkLinkWindow owner, int layerIndex, int glowIndex = -1)
        {
            var w = GetWindow<InkLinkColourPicker>(true, "InkLink - pick glow colours", true);
            w.owner = owner; w.layerIndex = layerIndex; w.glowIndex = glowIndex;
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

        void OnDisable() { if (readable) DestroyImmediate(readable); }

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

            EditorGUILayout.LabelField($"{l.name}{(glowIndex >= 0 ? $" - glow effect {glowIndex + 2}" : "")}: click a colour in the image to make it glow", EditorStyles.boldLabel);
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

            var e = Event.current;
            hasHover = false;
            if (r.Contains(e.mousePosition))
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
