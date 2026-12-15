using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace InkLink
{
    /// <summary>
    /// AI Designer: generates tattoo designs with a local Stable Diffusion server (Forge / AUTOMATIC1111 with --api),
    /// removes the white background and drops the design straight into Tattoo Studio.
    /// Runs on your own PC - free, private, no accounts.
    /// </summary>
    public class InkLinkAI : EditorWindow
    {
        // ---------------------------------------------------------------- styles
        [Serializable]
        // prompt: {0} = what it shows, {1} = colours (defColours unless the user chose their own). blackOnly styles have no colour choice.
        struct Style { public string name, prompt, extraNegative, defColours; public bool blackOnly; }

        static readonly Style[] Styles =
        {
            new Style { name = "Traditional (old school)", prompt = "american traditional tattoo flash of {0}, bold black outlines, limited palette of {1}, solid color fills", defColours = "red yellow green and black" },
            new Style { name = "Neo-traditional", prompt = "neo-traditional tattoo design of {0}, bold outlines, ornate details, rich saturated {1}, decorative", defColours = "colors" },
            new Style { name = "Blackwork", prompt = "blackwork tattoo design of {0}, solid black ink, high contrast, bold shapes", extraNegative = "color, colorful", blackOnly = true },
            new Style { name = "Fine line", prompt = "fine line tattoo design of {0}, delicate thin black lines, minimalist, elegant", extraNegative = "color, thick lines, shading", blackOnly = true },
            new Style { name = "Japanese (irezumi)", prompt = "japanese irezumi tattoo design of {0}, bold outlines, waves and wind bars, {1}", defColours = "traditional japanese colors" },
            new Style { name = "Tribal", prompt = "tribal tattoo design of {0}, flowing black tribal shapes, sharp points, symmetrical", extraNegative = "color", blackOnly = true },
            new Style { name = "Graffiti / comic", prompt = "graffiti comic style tattoo design of {0}, thick black outlines, vibrant {1}, paint splatter, spray paint drips", defColours = "neon colors" },
            new Style { name = "Watercolor", prompt = "watercolor tattoo design of {0}, soft {1} splashes and drips, thin black linework", defColours = "color" },
            new Style { name = "Biomechanical", prompt = "biomechanical tattoo design of {0}, mechanical parts, pistons and cables, {1} shading, 3d effect", defColours = "grey" },
            new Style { name = "Dotwork / geometric", prompt = "dotwork geometric tattoo design of {0}, stippling, sacred geometry, black ink", extraNegative = "color", blackOnly = true },
            new Style { name = "Cyberpunk / neon", prompt = "cyberpunk tattoo design of {0}, glowing {1} neon lines, circuit patterns, futuristic", defColours = "neon green and magenta" },
            new Style { name = "Realism (black & grey)", prompt = "black and grey realism tattoo design of {0}, smooth soft shading, fine detail, dramatic contrast", extraNegative = "color, cartoon", blackOnly = true },
            new Style { name = "Chicano", prompt = "chicano style tattoo design of {0}, fine black and grey shading, smooth gradients, script details, lowrider culture", extraNegative = "color", blackOnly = true },
            new Style { name = "Trash polka", prompt = "trash polka tattoo design of {0}, bold black and {1}, brush strokes, collage, smears and geometric shapes", defColours = "red" },
            new Style { name = "Sketch", prompt = "sketch style tattoo design of {0}, loose pencil-like black lines, construction lines, hand drawn", extraNegative = "color, solid fills", blackOnly = true },
            new Style { name = "Ornamental / mandala", prompt = "ornamental mandala tattoo design of {0}, symmetrical lace patterns, filigree, dotwork, black ink", extraNegative = "color", blackOnly = true },
            new Style { name = "Anime / manga", prompt = "anime manga style tattoo design of {0}, clean black lineart, cel shading in {1}, dynamic", defColours = "bright colors" },
            new Style { name = "Lettering", prompt = "tattoo lettering of the words \"{0}\", ornate script calligraphy, black ink", extraNegative = "picture, illustration", blackOnly = true },
            new Style { name = "Custom (prompt as written)", prompt = "{0}" },
        };

        // Stable Diffusion understands colour words, not RGB: the picked colours are turned into the nearest names
        static readonly (string name, Color c)[] ColourNames =
        {
            ("red", new Color(0.86f, 0.08f, 0.08f)), ("crimson", new Color(0.6f, 0.02f, 0.1f)), ("orange", new Color(1f, 0.5f, 0.05f)),
            ("gold", new Color(0.85f, 0.65f, 0.13f)), ("yellow", new Color(1f, 0.92f, 0.1f)), ("lime green", new Color(0.6f, 1f, 0.1f)),
            ("green", new Color(0.1f, 0.75f, 0.2f)), ("neon green", new Color(0.22f, 1f, 0.35f)), ("dark green", new Color(0.05f, 0.35f, 0.1f)),
            ("teal", new Color(0f, 0.5f, 0.5f)), ("turquoise", new Color(0.25f, 0.88f, 0.82f)), ("cyan", new Color(0f, 0.9f, 1f)),
            ("sky blue", new Color(0.5f, 0.78f, 0.98f)), ("blue", new Color(0.1f, 0.3f, 0.95f)), ("navy blue", new Color(0.05f, 0.08f, 0.4f)),
            ("purple", new Color(0.5f, 0.15f, 0.7f)), ("violet", new Color(0.62f, 0.4f, 1f)), ("magenta", new Color(1f, 0f, 0.85f)),
            ("hot pink", new Color(1f, 0.1f, 0.55f)), ("pastel pink", new Color(1f, 0.72f, 0.82f)), ("brown", new Color(0.45f, 0.27f, 0.12f)),
            ("white", Color.white), ("grey", new Color(0.5f, 0.5f, 0.5f)), ("silver", new Color(0.78f, 0.8f, 0.84f)), ("black", Color.black),
        };

        static string ColourName(Color c)
        {
            string best = "black"; float bd = float.MaxValue;
            Color.RGBToHSV(c, out float h, out float s, out float v);
            foreach (var (name, nc) in ColourNames)
            {
                Color.RGBToHSV(nc, out float h2, out float s2, out float v2);
                float dh = Mathf.Min(Mathf.Abs(h - h2), 1 - Mathf.Abs(h - h2)) * Mathf.Min(s, s2) * 2.5f;   // hue only matters for real colours
                float d = dh * dh + (s - s2) * (s - s2) + (v - v2) * (v - v2) * 0.8f;
                if (d < bd) { bd = d; best = name; }
            }
            return best;
        }

        static string JoinColours(IEnumerable<string> names)
        {
            var n = names.Distinct().ToList();
            return n.Count <= 1 ? (n.Count == 1 ? n[0] : "") : string.Join(", ", n.Take(n.Count - 1)) + " and " + n[n.Count - 1];
        }

        const string CommonSuffix = ", tattoo flash design, isolated on a plain white background, centered, clean edges, high detail";
        const string CommonNegative = "photo, photograph, skin, body, person, arm, leg, model, realistic, background scenery, frame, border, " +
                                      "watermark, signature, text, logo, blurry, low quality, jpeg artifacts, cropped, black background, dark background";

        // ---------------------------------------------------------------- settings
        [SerializeField] string server = "http://127.0.0.1:7860";
        [SerializeField] int style = 6;
        [SerializeField] string subject = "";
        [SerializeField] string negative = "";
        [SerializeField] int count = 4;
        [SerializeField] int size = 1024;
        [SerializeField] int aspect = 0;   // 0 square, 1 tall, 2 wide
        [SerializeField] int steps = 28;
        [SerializeField] float cfg = 6f;
        [SerializeField] int seed = -1;
        [SerializeField] string lora = "";
        [SerializeField] float loraWeight = 0.8f;
        [SerializeField] bool removeBackground = true;   // before 0.9: only white could be removed (kept for old settings)
        [SerializeField] int bgMode = 1;                 // 0 off, 1 auto, 2 white, 3 black
        [SerializeField] float blackTolerance = 0.16f;
        [SerializeField] bool showAdvanced;
        [SerializeField] bool showHelp;
        [SerializeField] bool chooseColours;
        [SerializeField] int colourCount = 2;
        [SerializeField] Color[] colours = { new Color(0f, 0.9f, 1f), new Color(1f, 0.5f, 0.05f), new Color(0.62f, 0.4f, 1f), new Color(1f, 0.92f, 0.1f), Color.white };

        // ---- Text (real fonts) tab
        [SerializeField] int tab;                       // 0 = AI image, 1 = Text
        [SerializeField] string tText = "InkLink";
        [SerializeField] string tFont = "Arial";
        [SerializeField] Font tFontAsset;
        [SerializeField] FontStyle tStyle = FontStyle.Normal;
        [SerializeField] Color tFill = Color.black;
        [SerializeField] float tOutline;
        [SerializeField] Color tOutlineCol = Color.white;
        [SerializeField] float tShadow;
        [SerializeField] Color tShadowCol = new Color(0, 0, 0, 0.6f);
        [SerializeField] float tSpacing;
        [SerializeField] float tArc;
        [SerializeField] int tAlign = 1;
        [SerializeField] string tFontFilter = "";
        Texture2D tPreview;
        bool tDirty = true;

        string status = "";
        MessageType statusType = MessageType.None;
        string modelName;
        string[] loras = new string[0];
        readonly List<Texture2D> results = new List<Texture2D>();
        readonly List<Texture2D> raws = new List<Texture2D>();   // the images as the AI made them, to re-run background removal
        int selected = -1;
        UnityWebRequest pending;
        Action<UnityWebRequest> onDone;
        double startTime;
        Vector2 scroll;

        [MenuItem("Tools/InkLink/AI Designer")]
        public static void Open()
        {
            var w = GetWindow<InkLinkAI>("InkLink AI Designer");
            w.minSize = new Vector2(360, 480);
            w.CheckServer();
        }

        void OnDisable()
        {
            EditorApplication.update -= Poll;
            pending?.Abort(); pending?.Dispose(); pending = null;
            foreach (var t in results) if (t) DestroyImmediate(t);
            results.Clear();
            foreach (var t in raws) if (t) DestroyImmediate(t);
            raws.Clear();
            if (tPreview) DestroyImmediate(tPreview);
        }

        // ---------------------------------------------------------------- GUI
        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("InkLink  ·  AI Designer", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Generates tattoo designs on your own PC with Stable Diffusion (Forge / AUTOMATIC1111, started with --api).", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(2);
            tab = GUILayout.Toolbar(tab, new[] { "✨ AI image", "✍ Text (fonts)" }, GUILayout.Height(24));
            if (tab == 1) { DrawTextTab(); EditorGUILayout.EndScrollView(); return; }
            showHelp = EditorGUILayout.Foldout(showHelp, "ⓘ  How to use (click me)", true);
            if (showHelp) DrawHelp();

            using (new EditorGUILayout.HorizontalScope())
            {
                server = EditorGUILayout.TextField("Server", server);
                if (EditorPrefs.GetString("InkLink.AIServer", "") != server) EditorPrefs.SetString("InkLink.AIServer", server);   // Edit image uses it too
                if (GUILayout.Button("Connect", GUILayout.Width(70))) CheckServer();
            }
            if (!string.IsNullOrEmpty(modelName)) EditorGUILayout.LabelField("Model", modelName, EditorStyles.miniLabel);

            EditorGUILayout.Space(6);
            style = EditorGUILayout.Popup("Style", style, Styles.Select(s => s.name).ToArray());
            DrawColours();
            EditorGUILayout.LabelField(Styles[style].name == "Lettering" ? "Text" : "What should it show?");
            subject = EditorGUILayout.TextArea(subject, EditorStyles.textArea, GUILayout.MinHeight(42));
            EditorGUILayout.LabelField(new GUIContent("What should it NOT have? (optional)",
                "Things you don't want in the design, separated by commas, e.g. \"skulls, blood, text, red\". English works best."));
            negative = EditorGUILayout.TextArea(negative, EditorStyles.textArea, GUILayout.MinHeight(24));

            if (loras.Length > 0)
            {
                var opts = new[] { "(none)" }.Concat(loras).ToArray();
                int li = Mathf.Max(0, Array.IndexOf(opts, lora));
                li = EditorGUILayout.Popup(new GUIContent("Style pack (LoRA)", "Extra styles you downloaded (e.g. from Civitai) into the server's models/Lora folder."), li, opts);
                lora = li == 0 ? "" : opts[li];
                if (!string.IsNullOrEmpty(lora)) loraWeight = EditorGUILayout.Slider("  Strength", loraWeight, 0.1f, 1.5f);
            }
            // buttons, not a popup: a "/" in a popup label makes a sub-menu (Tall > sleeve > spine > ...)
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(new GUIContent("Shape", "Tall for long pieces (arm and leg sleeves, spine, a dragon down the body), wide for chest and back pieces."));
                aspect = GUILayout.Toolbar(aspect, new[]
                {
                    new GUIContent("Square"),
                    new GUIContent("Tall", "Long pieces: sleeves, legs, spine"),
                    new GUIContent("Wide", "Chest, shoulders, back"),
                    new GUIContent("Path strip", "Seamless strip that repeats along a Path: snake body, chain, vine"),
                });
            }
            if (aspect == 3)
                EditorGUILayout.HelpBox("Makes a narrow strip whose top joins its bottom, so it can repeat forever along a Path (e.g. snake scales). " +
                                        "Describe only the repeating part (\"snake scales\", \"chain links\", \"thorny vine\"), not a whole animal.", MessageType.None);
            count = EditorGUILayout.IntSlider("Variants", count, 1, 8);
            if (!removeBackground) { bgMode = 0; removeBackground = true; }   // old "off" setting
            int newBg = EditorGUILayout.Popup(new GUIContent("Remove background",
                "Auto: looks at the edges of the image and removes a white or a black background.\n" +
                "White: white paper becomes transparency, like a real tattoo stencil.\n" +
                "Black: the black area around the design is removed; black lines inside the design stay."),
                bgMode, new[] { "Off", "Auto (white or black)", "White", "Black" });
            if (bgMode == 3 || bgMode == 1)
                blackTolerance = EditorGUILayout.Slider(new GUIContent("  Black tolerance", "How dark a pixel must be to count as black background. Higher = removes more (also dark grey)."), blackTolerance, 0.03f, 0.4f);
            bgMode = newBg;
            if (raws.Count > 0 && (bgMode != lastBg || !Mathf.Approximately(blackTolerance, lastTol)))
            {
                // wait until the slider rests: reprocessing big images on every drag step would stutter
                lastBg = bgMode; lastTol = blackTolerance;
                reprocessAt = EditorApplication.timeSinceStartup + 0.3;
            }

            showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Advanced", true);
            if (showAdvanced)
            {
                EditorGUI.indentLevel++;
                size = EditorGUILayout.IntPopup("Size", size, new[] { "512 (SD 1.5)", "768", "1024 (SDXL)" }, new[] { 512, 768, 1024 });
                steps = EditorGUILayout.IntSlider("Steps", steps, 10, 60);
                cfg = EditorGUILayout.Slider("Prompt strength (CFG)", cfg, 2f, 12f);
                seed = EditorGUILayout.IntField(new GUIContent("Seed", "-1 = random"), seed);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(6);
            using (new EditorGUI.DisabledScope(pending != null || string.IsNullOrWhiteSpace(subject)))
                if (GUILayout.Button(pending != null ? $"Generating…  {EditorApplication.timeSinceStartup - startTime:0}s" : "✨ Generate", GUILayout.Height(32)))
                    Generate();
            if (pending != null && GUILayout.Button("Cancel")) { pending.Abort(); }

            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, statusType);

            DrawResults();
            EditorGUILayout.EndScrollView();
        }

        static GUIStyle _help;
        void DrawHelp()
        {
            _help ??= new GUIStyle(EditorStyles.helpBox) { richText = true, wordWrap = true, fontSize = 11, padding = new RectOffset(8, 8, 6, 6) };
            GUILayout.Label(
                "<b>1. Start the AI server</b>\n" +
                "Run Forge or AUTOMATIC1111 with the <b>--api</b> option (in webui-user.bat: <i>set COMMANDLINE_ARGS=--api</i>). " +
                "Wait for \"Running on local URL\", pick a model in its Checkpoint list (an SDXL model such as DreamShaper XL works well), then press <b>Connect</b> here.\n\n" +
                "<b>2. Describe the design - in English</b>\n" +
                "The AI only understands English. Describe <i>what</i> the tattoo shows, not <i>where</i> it goes: " +
                "\"dragon wrapped around a sword\", \"skull with roses and lightning\". The <b>Style</b> menu adds the tattoo look for you.\n\n" +
                "<b>3. The AI draws a flat design - InkLink places it</b>\n" +
                "Like a tattoo artist's paper stencil, the AI knows nothing about your avatar. Placement, size and wrapping around the body happen in " +
                "<b>Tattoo Studio</b>. Use <b>Shape: Tall</b> for sleeves, legs and spine pieces, <b>Wide</b> for chest and shoulders.\n\n" +
                "<b>4. Pick and use</b>\n" +
                "Click the best variant, then <b>Use as tattoo</b>: the white background is removed, the image is cropped, saved to " +
                "<i>Assets/InkLink Tattoos/AI</i> and added to Tattoo Studio as a new tattoo on the body part you are working on.\n\n" +
                "<b>5. Place it in Tattoo Studio</b>\n" +
                "Body part + Shape (<b>Wrap</b> for arms/legs, <b>Conform</b> for chest, back, butt), then Along / Around / Scale / Rotation. " +
                "Turn on <b>Tattoo layer</b> for the sharpest result, then <b>Apply</b>.\n\n" +
                "<b>Tips</b>\n" +
                "• Snakes, chains, vines: <b>Shape: Path strip</b> makes a seamless piece that repeats along a Path you click on the body.\n" +
                "• Big pieces (leg → body → arm): generate 2-3 parts and join them as separate tattoos - real artists do the same.\n" +
                "• Start with 2 variants - the first run after starting the server is slow.\n" +
                "• Extra styles: put LoRA files (e.g. from Civitai) into the server's <i>models/Lora</i> folder, press Connect, choose them in <b>Style pack</b>.\n" +
                "• Don't like the colours? <b>Blackwork</b> or <b>Fine line</b> give black-only designs; Tint and Brightness in Studio fine-tune.", _help);
        }

        void DrawResults()
        {
            if (results.Count == 0) return;
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Pick one", EditorStyles.boldLabel);
            float w = Mathf.Max(80, (position.width - 40) / 2);
            for (int i = 0; i < results.Count; i += 2)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int k = i; k < Mathf.Min(i + 2, results.Count); k++)
                    {
                        var rect = GUILayoutUtility.GetRect(w, w, GUILayout.Width(w), GUILayout.Height(w));
                        EditorGUI.DrawTextureTransparent(rect, results[k], ScaleMode.ScaleToFit);
                        if (k == selected) Handles.DrawSolidRectangleWithOutline(rect, Color.clear, new Color(0.3f, 1f, 0.4f));
                        if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition)) { selected = k; Repaint(); }
                    }
                }
            }
            using (new EditorGUI.DisabledScope(selected < 0 || selected >= results.Count))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("✂ Edit", "Remove pieces, erase, or let the AI repaint a part before using it."), GUILayout.Height(28), GUILayout.Width(70)))
                {
                    int k = selected;
                    InkLinkImageEditor.OpenForTexture(results[k], t =>
                    {
                        if (k >= results.Count) { DestroyImmediate(t); return; }
                        if (results[k]) DestroyImmediate(results[k]);
                        results[k] = t; Repaint();
                    });
                }
                if (GUILayout.Button("➕ Use as tattoo", GUILayout.Height(28))) Use(true);
                if (GUILayout.Button("Save only", GUILayout.Height(28))) Use(false);
            }
        }

        // ---------------------------------------------------------------- Text (real fonts)
        InkLinkText.Settings TextSettings() => new InkLinkText.Settings
        {
            text = tText, osFont = tFont, fontAsset = tFontAsset, style = tStyle, fill = tFill,
            outline = tOutline, outlineColour = tOutlineCol, shadow = tShadow, shadowColour = tShadowCol,
            spacing = tSpacing, arc = tArc, align = tAlign,
        };

        void DrawTextTab()
        {
            EditorGUILayout.LabelField("Lettering with real fonts - always spelled right, sharp, transparent background. No AI server needed.", EditorStyles.wordWrappedMiniLabel);
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.LabelField("Text (Enter = new line)");
            tText = EditorGUILayout.TextArea(tText, EditorStyles.textArea, GUILayout.MinHeight(36));

            var all = InkLinkText.InstalledFonts;
            tFontFilter = EditorGUILayout.TextField(new GUIContent("Find font", "Type part of a font name to shorten the list."), tFontFilter);
            var list = string.IsNullOrEmpty(tFontFilter) ? all : all.Where(n => n.IndexOf(tFontFilter, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            using (new EditorGUI.DisabledScope(tFontAsset))
            {
                if (list.Length == 0) EditorGUILayout.LabelField("Font", "(no installed font matches)");
                else
                {
                    int fi = Mathf.Max(0, Array.IndexOf(list, tFont));
                    fi = EditorGUILayout.Popup(new GUIContent("Font", "Fonts installed in Windows. Downloaded a new one? Install it (right-click → Install), then restart Unity."), fi, list);
                    tFont = list[fi];
                }
            }
            tFontAsset = (Font)EditorGUILayout.ObjectField(new GUIContent("…or font file", "A .ttf / .otf font inside your project (wins over the list)."), tFontAsset, typeof(Font), false);
            tStyle = (FontStyle)EditorGUILayout.EnumPopup("Style", tStyle);
            tFill = EditorGUILayout.ColorField("Colour", tFill);

            tOutline = EditorGUILayout.Slider(new GUIContent("Outline", "Thickness, % of the letter height. 0 = none."), tOutline, 0, 15);
            if (tOutline > 0) tOutlineCol = EditorGUILayout.ColorField("  Outline colour", tOutlineCol);
            tShadow = EditorGUILayout.Slider(new GUIContent("Shadow", "Drop shadow offset, % of the letter height. 0 = none."), tShadow, 0, 15);
            if (tShadow > 0) tShadowCol = EditorGUILayout.ColorField("  Shadow colour", tShadowCol);
            tSpacing = EditorGUILayout.Slider(new GUIContent("Letter spacing", "% of the letter height."), tSpacing, -10, 60);
            bool multi = (tText ?? "").Contains('\n');
            using (new EditorGUI.DisabledScope(multi))
                tArc = EditorGUILayout.Slider(new GUIContent("Arc (°)", "Bends the text: + arches up (like over a chest piece), - curves down like a smile. One line only."), tArc, -270, 270);
            if (multi) tAlign = GUILayout.Toolbar(tAlign, new[] { "Left", "Centre", "Right" });
            if (EditorGUI.EndChangeCheck()) tDirty = true;

            if (tDirty && Event.current.type == EventType.Layout)
            {
                tDirty = false;
                if (tPreview) DestroyImmediate(tPreview);
                try { tPreview = InkLinkText.Render(TextSettings(), 768); }
                catch (Exception e) { tPreview = null; SetStatus("Couldn't draw this font: " + e.Message, MessageType.Warning); }
            }

            EditorGUILayout.Space(6);
            if (tPreview)
            {
                float w = position.width - 30;
                float hgt = Mathf.Min(w * tPreview.height / tPreview.width, 320);
                var rect = GUILayoutUtility.GetRect(w, hgt);
                EditorGUI.DrawRect(rect, new Color(0.93f, 0.8f, 0.74f));          // skin-ish backdrop, to judge colours
                GUI.DrawTexture(rect, tPreview, ScaleMode.ScaleToFit, true);
            }
            using (new EditorGUI.DisabledScope(!tPreview))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("➕ Use as tattoo", GUILayout.Height(28))) SaveText(true);
                if (GUILayout.Button("Save only", GUILayout.Height(28))) SaveText(false);
            }
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, statusType);
        }

        void SaveText(bool addToStudio)
        {
            var tex = InkLinkText.Render(TextSettings(), 2048);
            if (!tex) return;
            string folder = "Assets/InkLink Tattoos/Text";
            if (!AssetDatabase.IsValidFolder("Assets/InkLink Tattoos")) AssetDatabase.CreateFolder("Assets", "InkLink Tattoos");
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/InkLink Tattoos", "Text");
            string slug = new string(tText.Trim().Replace('\n', ' ').Take(40).Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
            if (string.IsNullOrEmpty(slug)) slug = "text";
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{slug}.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter imp)
            {
                imp.alphaIsTransparency = true;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.mipmapEnabled = true;
                imp.anisoLevel = 8;
                imp.maxTextureSize = 2048;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                imp.SaveAndReimport();
            }
            var asset = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            EditorGUIUtility.PingObject(asset);
            if (!addToStudio) { SetStatus($"Saved to {path}", MessageType.Info); return; }
            if (InkLinkWindow.AddTattooImage(asset, tText.Trim().Replace('\n', ' '), false))
                SetStatus($"Added to Tattoo Studio as a new tattoo ✔  (saved to {path})", MessageType.Info);
            else
                SetStatus($"Saved to {path}. Open Tools → InkLink → Tattoo Studio with your avatar to place it.", MessageType.Warning);
        }

        // ---------------------------------------------------------------- server
        void CheckServer()
        {
            Send(UnityWebRequest.Get(server.TrimEnd('/') + "/sdapi/v1/options"), r =>
            {
                if (r.result != UnityWebRequest.Result.Success)
                {
                    modelName = null;
                    SetStatus("Can't reach the AI server. Start Forge / AUTOMATIC1111 with the --api option (in webui-user.bat: " +
                              "set COMMANDLINE_ARGS=--api), wait for \"Running on local URL\", then press Connect.", MessageType.Warning);
                    return;
                }
                var o = JsonUtility.FromJson<Options>(r.downloadHandler.text);
                modelName = o?.sd_model_checkpoint;
                SetStatus("Connected ✔", MessageType.Info);
                Send(UnityWebRequest.Get(server.TrimEnd('/') + "/sdapi/v1/loras"), r2 =>
                {
                    if (r2.result != UnityWebRequest.Result.Success) return;
                    var list = JsonUtility.FromJson<LoraList>("{\"items\":" + r2.downloadHandler.text + "}");
                    loras = list?.items?.Select(x => x.name).Where(n => !string.IsNullOrEmpty(n)).OrderBy(n => n).ToArray() ?? new string[0];
                    Repaint();
                });
            });
        }

        void DrawColours()
        {
            var st = Styles[style];
            if (st.blackOnly)
            {
                EditorGUILayout.LabelField(" ", "Black ink only (colour it later with Tint in Tattoo Studio)", EditorStyles.miniLabel);
                return;
            }
            if (colours == null || colours.Length < 5)
                colours = new[] { new Color(0f, 0.9f, 1f), new Color(1f, 0.5f, 0.05f), new Color(0.62f, 0.4f, 1f), new Color(1f, 0.92f, 0.1f), Color.white };
            chooseColours = EditorGUILayout.ToggleLeft(new GUIContent("🎨 Choose my own colours", "Off = the style's usual colours" +
                (string.IsNullOrEmpty(st.defColours) ? "" : $" ({st.defColours})") + ". On = your own colours."), chooseColours);
            if (!chooseColours) return;
            EditorGUI.indentLevel++;
            colourCount = EditorGUILayout.IntSlider(new GUIContent("How many", "How many colours the design should use."), colourCount, 1, colours.Length);
            for (int i = 0; i < colourCount; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    colours[i] = EditorGUILayout.ColorField(new GUIContent($"Colour {i + 1}"), colours[i], true, false, false);
                    EditorGUILayout.LabelField(ColourName(colours[i]), EditorStyles.miniLabel, GUILayout.Width(80));
                }
            }
            EditorGUILayout.LabelField(" ", "The AI knows colour names, so it gets the nearest one (shown on the right).", EditorStyles.wordWrappedMiniLabel);
            EditorGUI.indentLevel--;
        }

        /// <summary>Colour words for the prompt: the user's colours or the style's usual ones.</summary>
        string ColourPhrase(Style st)
        {
            if (!chooseColours || st.blackOnly) return st.defColours ?? "";
            return JoinColours(colours.Take(colourCount).Select(ColourName));
        }

        void Generate()
        {
            var st = Styles[style];
            string prompt = string.Format(st.prompt, subject.Trim(), ColourPhrase(st));
            // styles without a colour slot (Custom): the chosen colours are added at the end
            if (!st.blackOnly && chooseColours && !st.prompt.Contains("{1}")) prompt += ", colors: " + ColourPhrase(st);
            if (chooseColours && !st.blackOnly)
            {
                string pal = JoinColours(colours.Take(colourCount).Select(ColourName));
                prompt += $", (color palette of only {pal}:1.3)";
            }
            if (st.prompt != "{0}") prompt += CommonSuffix;
            if (!string.IsNullOrEmpty(lora)) prompt += $" <lora:{lora}:{loraWeight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}>";
            string neg = CommonNegative + (string.IsNullOrEmpty(st.extraNegative) ? "" : ", " + st.extraNegative) +
                         (string.IsNullOrWhiteSpace(negative) ? "" : ", " + negative.Trim());
            var req = new Txt2Img
            {
                prompt = prompt, negative_prompt = neg, steps = steps, cfg_scale = cfg, width = size, height = size,
                batch_size = count, n_iter = 1, seed = seed, sampler_name = "DPM++ 2M", scheduler = "Karras"
            };
            // same pixel count, different shape (SDXL-friendly sizes, multiples of 64)
            if (aspect != 0)
            {
                int longSide = Mathf.RoundToInt(size * 1.1875f / 64f) * 64, shortSide = Mathf.RoundToInt(size * 0.8125f / 64f) * 64;
                req.width = aspect == 1 ? shortSide : longSide; req.height = aspect == 1 ? longSide : shortSide;
            }
            if (aspect == 3)
            {
                req.width = Mathf.Max(256, Mathf.RoundToInt(size * 0.625f / 64f) * 64); req.height = Mathf.RoundToInt(size * 1.5625f / 64f) * 64;
                req.prompt += ", seamless repeating vertical pattern strip, continuous from top edge to bottom edge, no head, no tail, no ends";
                req.negative_prompt += ", head, face, tail end, border";
            }
            if (aspect == 1) req.prompt += ", tall vertical composition";
            if (aspect == 2) req.prompt += ", wide horizontal composition";
            // fast "turbo / lightning / hyper" models want few steps and a low CFG, otherwise they burn the image
            string mn = (modelName ?? "").ToLowerInvariant();
            if (mn.Contains("turbo") || mn.Contains("lightning") || mn.Contains("hyper"))
            {
                req.steps = Mathf.Min(steps, 8); req.cfg_scale = Mathf.Min(cfg, 2.5f); req.sampler_name = "DPM++ SDE";
            }
            var www = new UnityWebRequest(server.TrimEnd('/') + "/sdapi/v1/txt2img", "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(req))),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 900
            };
            www.SetRequestHeader("Content-Type", "application/json");
            SetStatus("Painting your designs… (the first run after starting the server takes longer)", MessageType.None);
            Send(www, r =>
            {
                if (r.result != UnityWebRequest.Result.Success)
                {
                    SetStatus(r.result == UnityWebRequest.Result.ConnectionError
                        ? "Can't reach the AI server - is it running with --api?"
                        : $"The AI server said: {r.error}\n{Trim(r.downloadHandler?.text, 300)}", MessageType.Error);
                    return;
                }
                var res = JsonUtility.FromJson<Txt2ImgResult>(r.downloadHandler.text);
                foreach (var t in results) if (t) DestroyImmediate(t);
                results.Clear(); selected = -1;
                foreach (var t in raws) if (t) DestroyImmediate(t);
                raws.Clear();
                foreach (var b64 in res?.images ?? new string[0])
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                    if (!tex.LoadImage(Convert.FromBase64String(StripDataUrl(b64)))) { DestroyImmediate(tex); continue; }
                    raws.Add(tex);
                    results.Add(Process(tex));
                    lastBg = bgMode; lastTol = blackTolerance;
                }
                if (results.Count > 0) selected = 0;
                SetStatus(results.Count > 0 ? $"{results.Count} design(s). Click one, then \"Use as tattoo\"." : "No images came back.", results.Count > 0 ? MessageType.Info : MessageType.Warning);
            });
        }

        void Use(bool addToStudio)
        {
            var tex = results[selected];
            bool strip = rawStrip;
            var trimmed = Trim(tex, !strip);
            string folder = "Assets/InkLink Tattoos/AI";
            if (!AssetDatabase.IsValidFolder("Assets/InkLink Tattoos")) AssetDatabase.CreateFolder("Assets", "InkLink Tattoos");
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/InkLink Tattoos", "AI");
            string slug = new string(subject.Trim().Take(40).Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
            if (string.IsNullOrEmpty(slug)) slug = "tattoo";
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{slug}.png");
            File.WriteAllBytes(path, trimmed.EncodeToPNG());
            DestroyImmediate(trimmed);
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter imp)
            {
                imp.alphaIsTransparency = true;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.mipmapEnabled = true;
                imp.anisoLevel = 8;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                imp.SaveAndReimport();
            }
            var asset = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            EditorGUIUtility.PingObject(asset);
            if (!addToStudio) { SetStatus($"Saved to {path}", MessageType.Info); return; }
            if (InkLinkWindow.AddTattooImage(asset, slug.Replace('_', ' '), strip))
                SetStatus($"Added to Tattoo Studio as a new tattoo ✔  (saved to {path})", MessageType.Info);
            else
                SetStatus($"Saved to {path}. Open Tools → InkLink → Tattoo Studio with your avatar to place it.", MessageType.Warning);
        }

        float lastTol = -1; int lastBg = -1;
        double reprocessAt = -1;

        void Update()
        {
            if (reprocessAt > 0 && EditorApplication.timeSinceStartup >= reprocessAt) { reprocessAt = -1; Reprocess(); }
        }
        bool rawStrip;   // the shown images were made as a Path strip

        /// <summary>Background removal (+ seamless strip) on a copy of the AI image.</summary>
        Texture2D Process(Texture2D raw)
        {
            var tex = new Texture2D(raw.width, raw.height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels32(raw.GetPixels32()); tex.Apply();
            int mode = bgMode == 1 ? (BorderIsDark(tex) ? 3 : 2) : bgMode;
            if (mode == 2) RemoveWhite(tex);
            else if (mode == 3) RemoveBlack(tex, blackTolerance);
            rawStrip = aspect == 3;
            if (rawStrip) MakeSeamlessVertically(tex);
            return tex;
        }

        /// <summary>The background setting changed: redo the shown designs from the AI's originals (no new generation).</summary>
        void Reprocess()
        {
            if (raws.Count == 0) return;
            int sel = selected;
            foreach (var t in results) if (t) DestroyImmediate(t);
            results.Clear();
            foreach (var r in raws) results.Add(Process(r));
            selected = Mathf.Clamp(sel, -1, results.Count - 1);
            Repaint();
        }

        /// <summary>True when the image's border (where the background is) is mostly dark.</summary>
        public static bool BorderIsDark(Texture2D tex)
        {
            var px = tex.GetPixels32();
            int w = tex.width, h = tex.height, ring = Mathf.Max(2, Mathf.Min(w, h) / 50);
            double sum = 0; int n = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (x >= ring && x < w - ring && y >= ring && y < h - ring) { x = w - ring - 1; continue; }
                    var c = px[y * w + x];
                    if (c.a < 128) continue;
                    sum += (0.299 * c.r + 0.587 * c.g + 0.114 * c.b) / 255.0; n++;
                }
            return n > 0 && sum / n < 0.4;
        }

        /// <summary>
        /// Removes a black background: only the dark area connected to the image border becomes transparent,
        /// so black ink inside the design stays. The edge of the design is softened so no black fringe is left.
        /// </summary>
        public static void RemoveBlack(Texture2D tex, float tolerance = 0.16f)
        {
            var px = tex.GetPixels32();
            int w = tex.width, h = tex.height;
            byte lim = (byte)Mathf.Clamp(Mathf.RoundToInt(tolerance * 255), 1, 254);
            var bg = new bool[w * h];
            var stack = new Stack<int>();
            bool Dark(int i) => px[i].a == 0 || Mathf.Max(px[i].r, Mathf.Max(px[i].g, px[i].b)) <= lim;
            void Seed(int i) { if (!bg[i] && Dark(i)) { bg[i] = true; stack.Push(i); } }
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
            // soft edge: design pixels touching the background fade by how dark they are, and lose the black they were mixed with
            float t0 = tolerance, t1 = Mathf.Min(1f, tolerance * 2.5f);
            var outPx = (Color32[])px.Clone();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (bg[i]) { outPx[i] = new Color32(0, 0, 0, 0); continue; }
                    bool edge = false;
                    for (int dy = -2; dy <= 2 && !edge; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                            if (bg[yy * w + xx]) { edge = true; break; }
                        }
                    if (!edge) continue;
                    var c = px[i];
                    float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) / 255f;
                    float a = Mathf.Clamp01((m - t0) / (t1 - t0));
                    if (a >= 1f) continue;
                    if (a <= 0.001f) { outPx[i] = new Color32(0, 0, 0, 0); continue; }
                    float s = Mathf.Min(1f / a, 4f);   // pixel = ink * a over black -> ink = pixel / a
                    outPx[i] = new Color32((byte)Mathf.Clamp(c.r * s, 0, 255), (byte)Mathf.Clamp(c.g * s, 0, 255), (byte)Mathf.Clamp(c.b * s, 0, 255),
                                           (byte)(a * c.a));
                }
            tex.SetPixels32(outPx);
            tex.Apply();
        }

        // ---------------------------------------------------------------- image helpers
        /// <summary>
        /// Ink-on-paper unmixing: white becomes transparent, black stays opaque, colours keep their hue.
        /// alpha = how far the pixel is from white; colour = what the ink must have been to give this pixel over white.
        /// </summary>
        public static void RemoveWhite(Texture2D tex)
        {
            var px = tex.GetPixels32();
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                if (c.a == 0) continue;                       // already transparent: stays so (it isn't black ink)
                float r = c.r / 255f, g = c.g / 255f, b = c.b / 255f;
                float a = 1f - Mathf.Min(r, Mathf.Min(g, b));
                a = Mathf.Clamp01((a - 0.04f) / 0.96f);       // paper is never perfectly white
                a *= c.a / 255f;                              // keep the image's own transparency
                if (a <= 0.001f) { px[i] = new Color32(0, 0, 0, 0); continue; }
                float k = 1f - a;
                px[i] = new Color32(
                    (byte)(Mathf.Clamp01((r - k) / a) * 255), (byte)(Mathf.Clamp01((g - k) / a) * 255),
                    (byte)(Mathf.Clamp01((b - k) / a) * 255), (byte)(a * 255));
            }
            tex.SetPixels32(px);
            tex.Apply();
        }

        /// <summary>Crops empty transparent borders (with a small margin) so Width/Height in Studio match the design.</summary>
        static Texture2D Trim(Texture2D tex, bool trimY = true)
        {
            var px = tex.GetPixels32();
            int w = tex.width, h = tex.height, x0 = w, y0 = h, x1 = -1, y1 = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (px[y * w + x].a > 8) { x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y); }
            if (x1 < 0) return Object.Instantiate(tex);
            int m = Mathf.RoundToInt(Mathf.Max(w, h) * 0.02f);
            x0 = Mathf.Max(0, x0 - m); y0 = Mathf.Max(0, y0 - m); x1 = Mathf.Min(w - 1, x1 + m); y1 = Mathf.Min(h - 1, y1 + m);
            if (!trimY) { y0 = 0; y1 = h - 1; }   // a seamless strip must keep its full height
            var outTex = new Texture2D(x1 - x0 + 1, y1 - y0 + 1, TextureFormat.RGBA32, false);
            outTex.SetPixels(tex.GetPixels(x0, y0, outTex.width, outTex.height));
            outTex.Apply();
            return outTex;
        }

        /// <summary>
        /// Makes the image repeat without a seam from top to bottom: the bottom band is cross-faded into the top and cut off,
        /// so the last row flows into the first one.
        /// </summary>
        public static void MakeSeamlessVertically(Texture2D tex)
        {
            int w = tex.width, h = tex.height, band = Mathf.Max(8, h / 6), nh = h - band;
            var px = tex.GetPixels();
            var o = new Color[w * nh];
            for (int y = 0; y < nh; y++)
            {
                float t = y < band ? (float)y / band : 1f;
                for (int x = 0; x < w; x++)
                {
                    var c = px[y * w + x];
                    o[y * w + x] = y < band ? Color.Lerp(px[(nh + y) * w + x], c, Mathf.SmoothStep(0, 1, t)) : c;
                }
            }
            tex.Reinitialize(w, nh);
            tex.SetPixels(o);
            tex.Apply();
        }

        static string StripDataUrl(string s) { int i = s.IndexOf(','); return s.StartsWith("data:") && i >= 0 ? s.Substring(i + 1) : s; }
        static string Trim(string s, int n) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s.Substring(0, n) + "…";

        void SetStatus(string s, MessageType t) { status = s; statusType = t; Repaint(); }

        // ---------------------------------------------------------------- async plumbing
        void Send(UnityWebRequest r, Action<UnityWebRequest> done)
        {
            if (pending != null) { pending.Abort(); pending.Dispose(); }
            pending = r; onDone = done; startTime = EditorApplication.timeSinceStartup;
            r.SendWebRequest();
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
        }

        double lastRepaint;
        void Poll()
        {
            if (pending == null) { EditorApplication.update -= Poll; return; }
            if (EditorApplication.timeSinceStartup - lastRepaint > 0.5) { lastRepaint = EditorApplication.timeSinceStartup; Repaint(); }
            if (!pending.isDone) return;
            var r = pending; var cb = onDone; pending = null; onDone = null;
            EditorApplication.update -= Poll;
            try { cb?.Invoke(r); }
            catch (Exception e) { SetStatus(e.Message, MessageType.Error); }
            finally { r.Dispose(); }
        }

        // ---------------------------------------------------------------- API types
        [Serializable] class Txt2Img
        {
            public string prompt, negative_prompt, sampler_name, scheduler;
            public int steps, width, height, batch_size, n_iter, seed;
            public float cfg_scale;
        }
        [Serializable] class Txt2ImgResult { public string[] images; }
        [Serializable] class Options { public string sd_model_checkpoint; }
        [Serializable] class LoraItem { public string name; }
        [Serializable] class LoraList { public LoraItem[] items; }
    }
}
