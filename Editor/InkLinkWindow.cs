using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace InkLink
{
    public class InkLinkWindow : EditorWindow
    {
        [SerializeField] Animator avatar;
        [SerializeField] SkinnedMeshRenderer body;
        [SerializeField] InkLinkProject project;
        [SerializeField] bool livePreview = true;
        [SerializeField] int selectedLayer;
        bool bodyOnly;
        bool showSkinLayers = true;
        readonly System.Collections.Generic.List<Renderer> hidden = new System.Collections.Generic.List<Renderer>();
        Vector2 scroll;

        InkLinkBaker baker;
        SerializedObject so;
        MaterialPropertyBlock mpb;
        string error;
        float sharedUv;
        bool dirty = true;

        /// <summary>Adds a new tattoo with this image to the open Tattoo Studio project (used by the AI Designer).</summary>
        internal InkLinkProject Project => project;

        /// <summary>The project was changed from another window (e.g. the colour picker): refresh fields and preview.</summary>
        internal void ProjectChangedExternally()
        {
            so?.Update();
            dirty = true;
            Repaint();
        }

        public static bool AddTattooImage(Texture2D image, string name, bool asPathStrip = false)
        {
            var w = HasOpenInstances<InkLinkWindow>() ? GetWindow<InkLinkWindow>(false, null, false) : null;
            if (!w || !w.project) return false;
            Undo.RecordObject(w.project, "InkLink add AI tattoo");
            var sel = w.project.layers.Count > 0 ? w.project.layers[Mathf.Clamp(w.selectedLayer, 0, w.project.layers.Count - 1)] : null;
            var l = new InkLayer { name = name, image = image };
            if (sel != null) { l.bone = sel.bone; l.mode = sel.mode; l.around = sel.around; l.along = sel.along; }   // start where you're working
            if (asPathStrip) { l.mode = InkShape.Path; l.pathRepeat = true; l.spread = 5; l.widthCm = 6f; }
            w.project.layers.Add(l);
            EditorUtility.SetDirty(w.project);
            w.so?.Update();
            w.selectedLayer = w.project.layers.Count - 1;
            w.dirty = true;
            w.Repaint();
            return true;
        }

        [MenuItem("Tools/InkLink/Tattoo Studio")]
        public static void Open() => GetWindow<InkLinkWindow>("InkLink").minSize = new Vector2(360, 480);

        void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorApplication.update += PreviewTick;
            Undo.undoRedoPerformed += MarkDirty;
            if (!avatar) TryPickFromSelection();
            // a preview overlay left behind by a script reload (its window state is gone) would hang on the avatar
            // with lost textures: remove such orphans, the preview is rebuilt right away
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
                if (go && go.name == "InkLink preview" && go.hideFlags == HideFlags.HideAndDontSave && go != previewGo) DestroyImmediate(go);
            dirty = true;
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnSceneSaving;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaved -= OnSceneSaved;
            EditorApplication.update -= PreviewTick;
            Undo.undoRedoPerformed -= MarkDirty;
            SetBodyOnly(false);
            ClearPreview();
            DisposeBaker();
        }

        void MarkDirty() { dirty = true; Repaint(); }

        void TryPickFromSelection()
        {
            var go = Selection.activeGameObject;
            if (!go) return;
            var a = go.GetComponentInParent<Animator>();
            if (a && a.isHuman) { avatar = a; body = GuessBody(a); }
        }

        static SkinnedMeshRenderer GuessBody(Animator a)
        {
            var all = a.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var named = all.FirstOrDefault(r => r.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0);
            return named ? named : all.OrderByDescending(r => r.sharedMesh ? r.sharedMesh.vertexCount : 0).FirstOrDefault();
        }

        /// <summary>Temporarily hides all other renderers of the avatar (forceRenderingOff is not saved with the scene).</summary>
        bool IsTattooLayer(Renderer r)
        {
            var root = InkLinkApply.FindTattooRoot(body);
            return root && r.transform.IsChildOf(root);
        }

        void SetBodyOnly(bool on)
        {
            foreach (var r in hidden) if (r) r.forceRenderingOff = false;
            hidden.Clear();
            RestoreClothShapes();
            RestoreDissolvedTiles();
            bodyOnly = on && avatar && body;
            if (!bodyOnly) { SceneView.RepaintAll(); dirty = true; return; }
            HideDissolvedTiles();
            foreach (var r in avatar.GetComponentsInChildren<Renderer>(false))
                if (r != body && r != previewSmr && !IsTattooLayer(r) && !r.forceRenderingOff)
                {
                    hidden.Add(r);
                    r.forceRenderingOff = !(IsSkinPart(r) || EditorPrefs.GetBool(KeepKey(r), false));
                }
            HideClothShapes();
            dirty = true;
            SceneView.RepaintAll();
        }

        bool showHiddenList;
        string KeepKey(Renderer r) => "InkLink.KeepVisible." + (avatar ? avatar.name : "") + "/" + r.name;

        // body parts that are separate meshes (legs, feet, hands, head, genitals...) are skin, not clothes: keep them
        static readonly string[] SkinPartWords = { "body", "skin", "leg", "legs", "foot", "feet", "hand", "hands", "arm", "arms", "head", "face",
            "torso", "nipple", "nipples", "genital", "genitals", "ear", "ears", "tail", "toe", "toes", "finger", "fingers" };
        bool IsSkinPart(Renderer r)
        {
            // shares a material (or the skin texture) with the body's skin
            var skin = project ? project.originalMaterial : null;
            var skinTex = skin ? skin.mainTexture : null;
            foreach (var m in r.sharedMaterials)
                if (m && (m == skin || (project && m == project.outputMaterial) || (skinTex && m.mainTexture == skinTex))) return true;
            var tokens = System.Text.RegularExpressions.Regex.Split(r.name.ToLowerInvariant(), "[^a-z]+");
            return tokens.Any(t => SkinPartWords.Contains(t)) && !tokens.Any(t => ClothWords.Contains(t));
        }

        // ---- clothes that are part of the body mesh and switched by blendshapes (e.g. Reina: "Pants", "Jacket", "Bikini") ----
        // The blendshape is set to the value that tucks the clothing away (found from its shape: moving into the body = hides).
        // The original weights come back when this is switched off, the window closes, before Apply and before the scene is saved.
        static readonly string[] ClothWords = { "pants", "jacket", "bikini", "panty", "panties", "shirt", "tshirt", "bra", "sock", "socks",
            "shoe", "shoes", "boot", "boots", "skirt", "hoodie", "dress", "shorts", "cloth", "clothes", "outfit", "stocking", "stockings", "coat",
            "sweater", "bodysuit", "swimsuit", "underwear", "glove", "gloves", "jeans", "leggings", "vest", "sleeve", "sleeves" };
        readonly Dictionary<int, float> shapeBackup = new Dictionary<int, float>();
        SkinnedMeshRenderer shapeBackupRenderer;

        static bool IsClothShape(string name)
        {
            var tokens = System.Text.RegularExpressions.Regex.Split(name.ToLowerInvariant(), "[^a-z]+");
            return tokens.Any(t => t.Length > 0 && ClothWords.Contains(t));
        }

        void HideClothShapes()
        {
            var mesh = body ? body.sharedMesh : null;
            if (!mesh || mesh.blendShapeCount == 0) return;
            var nrm = mesh.normals;
            var dv = new Vector3[mesh.vertexCount];
            // which vertices are skin (the tattooed material slots): a shape that mostly moves skin is a body
            // "shrink / compression under clothes" shape (e.g. Godfall "Leggings Comp") -> switch it OFF, don't max it
            var skin = new bool[mesh.vertexCount];
            if (project)
                foreach (int slot in new[] { project.materialSlot }.Concat(project.extraSlots ?? new List<int>()))
                    if (slot >= 0 && slot < mesh.subMeshCount)
                        foreach (int t in mesh.GetTriangles(slot)) skin[t] = true;
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                if (!IsClothShape(mesh.GetBlendShapeName(i))) continue;
                int last = mesh.GetBlendShapeFrameCount(i) - 1;
                if (last < 0) continue;
                mesh.GetBlendShapeFrameVertices(i, last, dv, null, null);
                double inward = 0; int moved = 0, skinMoved = 0;
                for (int v = 0; v < dv.Length && v < nrm.Length; v++)
                {
                    if (dv[v].sqrMagnitude < 1e-12f) continue;
                    if (skin[v]) { skinMoved++; continue; }
                    inward += Vector3.Dot(dv[v], nrm[v]); moved++;
                }
                if (moved == 0 && skinMoved == 0) continue;
                float full = mesh.GetBlendShapeFrameWeight(i, last);
                float hide = skinMoved > moved ? 0f              // body shrink shape: the whole skin should show
                           : inward < 0 ? full : 0f;          // the shape pushes the clothing into the body -> full weight hides it
                float now = body.GetBlendShapeWeight(i);
                if (Mathf.Approximately(now, hide)) continue;
                shapeBackup[i] = now;
                body.SetBlendShapeWeight(i, hide);
            }
            shapeBackupRenderer = shapeBackup.Count > 0 ? body : null;
        }

        // ---- Poiyomi "UV Tile Dissolve" / "UV Tile Discard": avatars (e.g. Godfall) cut away the skin under socks/boots;
        //      in game the clothing toggles animate the tiles back, in the editor they stay cut -> show them while clothes are hidden
        // NOTE: done with a MaterialPropertyBlock on the body renderer, never on the material asset itself:
        //       a Ctrl+S / SaveAssets while clothes are hidden must not write the cleared tiles into the material (0.8.4 bug)
        readonly List<(int index, Material mat, string prop, float value)> tileBackup = new List<(int, Material, string, float)>();
        readonly HashSet<(int, string)> tilesShown = new HashSet<(int, string)>();
        SkinnedMeshRenderer tileRenderer;
        static readonly string[] TileProps = BuildTileProps();
        static string[] BuildTileProps()
        {
            var l = new List<string>();
            for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) { l.Add($"_UVTileDissolveAlpha_Row{r}_{c}"); l.Add($"_UDIMDiscardRow{r}_{c}"); }
            return l.ToArray();
        }
        void HideDissolvedTiles()
        {
            RestoreDissolvedTiles();
            if (!body) return;
            var mats = body.sharedMaterials;
            // only the tattooed skin slots: other slots (e.g. Godfall's furry face vs human head) use tiles to switch looks
            var skinSlots = project ? new HashSet<int>(new[] { project.materialSlot }.Concat(project.extraSlots ?? new List<int>())) : new HashSet<int> { 0 };
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (!m || !skinSlots.Contains(i)) continue;
                foreach (var prop in TileProps)
                {
                    if (!m.HasProperty(prop)) continue;
                    float v = m.GetFloat(prop);
                    if (v == 0f) continue;
                    tileBackup.Add((i, m, prop, v));
                    if (!EditorPrefs.GetBool(TileKey(m, prop), false)) tilesShown.Add((i, prop));   // ticked "keep cut" (e.g. fur parts) stays as it was
                }
            }
            tileRenderer = tileBackup.Count > 0 ? body : null;
            ApplyTileBlocks();
        }
        void ApplyTileBlocks()
        {
            if (!tileRenderer) return;
            var block = new MaterialPropertyBlock();
            foreach (var idx in tileBackup.Select(t => t.index).Distinct())
            {
                tileRenderer.GetPropertyBlock(block, idx);   // keep the live preview's texture in the same block
                AddTiles(block, idx);
                tileRenderer.SetPropertyBlock(block, idx);
            }
            SceneView.RepaintAll();
        }
        /// <summary>Puts the tile overrides into a property block (also used by the live preview, which owns the skin slot's block).</summary>
        void AddTiles(MaterialPropertyBlock block, int idx, bool restore = false)
        {
            foreach (var t in tileBackup)
                if (t.index == idx) block.SetFloat(t.prop, !restore && tilesShown.Contains((t.index, t.prop)) ? 0f : t.value);
        }
        string TileKey(Material m, string prop) => "InkLink.KeepTileCut." + (avatar ? avatar.name : "") + "/" + m.name + "/" + prop;
        static string TileLabel(string prop)
        {
            var mm = System.Text.RegularExpressions.Regex.Match(prop, @"Row(\d)_(\d)");
            return (prop.Contains("Dissolve") ? "Dissolve tile " : "Discard tile ") + (mm.Success ? $"row {mm.Groups[1].Value}, column {mm.Groups[2].Value}" : prop);
        }
        bool showTileList;
        void DrawTileList()
        {
            if (tileBackup.Count == 0) return;
            showTileList = EditorGUILayout.Foldout(showTileList, new GUIContent($"Cut-away skin ({tilesShown.Count}/{tileBackup.Count} shown)",
                "The material hides these parts with Poiyomi UV tiles (skin under socks/boots, but also alternative parts like fur). " +
                "Untick the ones you don't want to see while tattooing. Remembered per avatar. Only the editor view changes - the material is never modified."), true);
            if (!showTileList) return;
            EditorGUI.indentLevel++;
            foreach (var (index, mat, prop, value) in tileBackup)
            {
                if (!mat) continue;
                bool shown = tilesShown.Contains((index, prop));
                bool now = EditorGUILayout.ToggleLeft(new GUIContent("Show " + TileLabel(prop), mat.name + " / " + prop), shown);
                if (now == shown) continue;
                if (now) { tilesShown.Add((index, prop)); EditorPrefs.DeleteKey(TileKey(mat, prop)); }
                else { tilesShown.Remove((index, prop)); EditorPrefs.SetBool(TileKey(mat, prop), true); }
                ApplyTileBlocks();
            }
            EditorGUI.indentLevel--;
        }

        void RestoreDissolvedTiles()
        {
            if (tileRenderer)
            {
                var block = new MaterialPropertyBlock();
                foreach (var idx in tileBackup.Select(t => t.index).Distinct())
                {
                    tileRenderer.GetPropertyBlock(block, idx);
                    AddTiles(block, idx, restore: true);       // back to the material's own values
                    tileRenderer.SetPropertyBlock(block, idx);
                }
            }
            tileBackup.Clear(); tilesShown.Clear(); tileRenderer = null;
        }

        void RestoreClothShapes()
        {
            if (shapeBackupRenderer)
                foreach (var kv in shapeBackup) shapeBackupRenderer.SetBlendShapeWeight(kv.Key, kv.Value);
            shapeBackup.Clear(); shapeBackupRenderer = null;
        }

        void OnSceneSaving(UnityEngine.SceneManagement.Scene s, string path) { if (shapeBackupRenderer) RestoreClothShapes(); }
        void OnSceneSaved(UnityEngine.SceneManagement.Scene s) { if (bodyOnly && !shapeBackupRenderer) { HideClothShapes(); dirty = true; } }

        static Texture2D _flatNormal;
        static Texture2D FlatNormal
        {
            get
            {
                if (_flatNormal) return _flatNormal;
                _flatNormal = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave, name = "InkLink flat normal" };
                _flatNormal.SetPixels(Enumerable.Repeat(new Color(0.5f, 0.5f, 1f, 1f), 16).ToArray());
                _flatNormal.Apply();
                return _flatNormal;
            }
        }

        void DrawSkinLayers()
        {
            var m = project.originalMaterial;
            var props = InkLinkApply.SkinLayers(m, project.textureProperty);
            if (props.Length == 0) return;
            InkLinkApply.InitHiddenProperties(project);
            showSkinLayers = EditorGUILayout.Foldout(showSkinLayers,
                new GUIContent($"Skin layers ({project.hiddenProperties.Count} hidden)",
                    "Extra textures on the skin material (old tattoos, detail normals, decals, shine). Ticked = shown on the skin, " +
                    "unticked = hidden (in the preview and in the applied copy). Your original material keeps everything."), true);
            EditorGUILayout.HelpBox("✔ = shown on the skin, empty = hidden. Hide layers that cover or blur your tattoo (old tattoos, skin decals, wet/shine effects).", MessageType.None);
            if (!showSkinLayers) return;
            EditorGUI.indentLevel++;
            foreach (var prop in props)
            {
                bool off = project.hiddenProperties.Contains(prop);
                bool now = !EditorGUILayout.ToggleLeft($"{prop}  ({m.GetTexture(prop).name})", !off);
                if (now != off)
                {
                    Undo.RecordObject(project, "InkLink skin layer");
                    if (now) project.hiddenProperties.Add(prop); else project.hiddenProperties.Remove(prop);
                    EditorUtility.SetDirty(project);
                    ClearPreview();
                    dirty = true;
                }
            }
            EditorGUI.indentLevel--;
            so.Update();   // the list was changed directly on the asset - keep the SerializedObject in sync
        }

        void DisposeBaker() { baker?.Dispose(); baker = null; }

        // ---------------------------------------------------------------- getting started (checklist for first-time users)
        static bool? _hasVRCFury, _hasAudioLink;
        static bool HasType(string fullName) => AppDomain.CurrentDomain.GetAssemblies().Any(a => { try { return a.GetType(fullName, false) != null; } catch { return false; } });
        static bool HasVRCFury => _hasVRCFury ??= HasType("VF.Model.VRCFury");
        static bool HasAudioLink => _hasAudioLink ??= AssetDatabase.IsValidFolder("Packages/com.llealloo.audiolink") || HasType("AudioLink.AudioLink") || HasType("VRCAudioLink.AudioLink");

        static bool ShowGuide
        {
            get => EditorPrefs.GetBool("InkLink.ShowGuide", true);
            set => EditorPrefs.SetBool("InkLink.ShowGuide", value);
        }

        void DrawGettingStarted()
        {
            bool hasImage = project && project.layers.Any(x => x != null && x.image);
            bool applied = project && (project.outputMaterial || project.overlayMeshes.Count > 0);
            var steps = new (bool done, string text)[]
            {
                (avatar && avatar.isHuman, "Drag your avatar (Humanoid rig) into Avatar."),
                (body, "Check Body mesh: the mesh with the skin (picked for you)."),
                (project, "Create a tattoo project (one per avatar, saved in Assets/InkLink)."),
                (hasImage, "+ Add tattoo and drop in a PNG (transparent background), or make one with ✨ AI."),
                (hasImage && SceneHandles, "Pick the body part, then drag the tattoo on the avatar in the Scene view (ball = move, ring = rotate, square = size)."),
                (applied, "Apply to avatar, then upload as usual. Your original files are never changed."),
            };
            int done = 0; while (done < steps.Length && steps[done].done) done++;
            bool all = done == steps.Length;
            bool show = EditorGUILayout.Foldout(ShowGuide, all ? "Getting started ✔" : $"Getting started ({done}/{steps.Length})", true);
            if (show != ShowGuide) ShowGuide = show;
            if (show)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    for (int i = 0; i < steps.Length; i++)
                    {
                        var style = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { richText = true };
                        string mark = i < done ? "<color=#4cd964>✔</color>" : i == done ? "<b>➜</b>" : "  ";
                        string text = i == done ? $"<b>{steps[i].text}</b>" : steps[i].text;
                        EditorGUILayout.LabelField($"{mark} {i + 1}. {text}", style);
                    }
                    if (GUILayout.Button("Full guide with pictures (GitHub)", EditorStyles.miniButton))
                        Application.OpenURL("https://github.com/xXAshkaXx/InkLink#readme");
                }
            }

            // things that will bite later: say it now, with the fix
            if (project && project.tattooLayer && project.menuToggles && !HasVRCFury)
                EditorGUILayout.HelpBox("In-game toggles need VRCFury, and it isn't in this project. Add VRCFury in VCC (vrcfury.com), or untick the menu toggles. " +
                                        "Without it the tattoos still show, but can't be switched in game and won't follow outfit blendshapes.", MessageType.Warning);
            if (project && project.tattooLayer && !HasAudioLink && project.layers.Any(x => x != null && x.enabled && x.glow && x.audioLink && !x.ignoreMusic))
                EditorGUILayout.HelpBox("AudioLink isn't in this project, so the music effects can't be previewed here. In VRChat they still work in worlds with AudioLink. " +
                                        "To preview, add AudioLink in VCC.", MessageType.Info);
            if (project && project.originalMaterial && project.originalMaterial.shader &&
                !project.originalMaterial.HasProperty(project.textureProperty))
                EditorGUILayout.HelpBox($"The skin material's shader ({project.originalMaterial.shader.name}) has no '{project.textureProperty}' texture. Pick the right skin texture below.", MessageType.Warning);
        }

        // ---------------------------------------------------------------- GUI
        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("InkLink  ·  tattoo studio", EditorStyles.boldLabel);
                if (GUILayout.Button(new GUIContent("☕ Support", "InkLink is free. Buy the creator a coffee on Ko-fi."), EditorStyles.miniButton, GUILayout.Width(70)))
                    Application.OpenURL("https://ko-fi.com/xxashkaxx");
                if (GUILayout.Button(new GUIContent("?", "Open the InkLink guide on GitHub"), EditorStyles.miniButton, GUILayout.Width(22)))
                    Application.OpenURL("https://github.com/xXAshkaXx/InkLink#readme");
            }
            DrawGettingStarted();

            EditorGUI.BeginChangeCheck();
            avatar = (Animator)EditorGUILayout.ObjectField(new GUIContent("Avatar", "The avatar root (needs a Humanoid rig)."), avatar, typeof(Animator), true);
            if (EditorGUI.EndChangeCheck()) { SetBodyOnly(false); ClearPreview(); DisposeBaker(); body = avatar ? GuessBody(avatar) : null; project = null; }

            if (!avatar) { EditorGUILayout.HelpBox("Drag your avatar here (or select it in the scene and reopen the window).", MessageType.Info); EditorGUILayout.EndScrollView(); return; }
            if (!avatar.isHuman) { EditorGUILayout.HelpBox("This avatar's rig is not Humanoid. Set Rig > Animation Type to Humanoid on the model.", MessageType.Error); EditorGUILayout.EndScrollView(); return; }

            EditorGUI.BeginChangeCheck();
            body = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(new GUIContent("Body mesh", "The skinned mesh that has the skin."), body, typeof(SkinnedMeshRenderer), true);
            if (EditorGUI.EndChangeCheck()) { SetBodyOnly(false); ClearPreview(); DisposeBaker(); }
            if (!body) { EditorGUILayout.EndScrollView(); return; }

            DrawProjectField();
            if (!project) { EditorGUILayout.EndScrollView(); return; }

            if (so == null || so.targetObject != project) so = new SerializedObject(project);
            so.Update();

            // material slot + texture property
            var mats = body.sharedMaterials;
            var slotNames = mats.Select((m, i) => $"{i}: {(m ? m.name : "(empty)")}").ToArray();
            EditorGUI.BeginChangeCheck();
            int slot = EditorGUILayout.Popup(new GUIContent("Skin material", "Material slot that holds the skin texture."), project.materialSlot, slotNames);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(project, "InkLink slot");
                ClearPreview();
                project.materialSlot = slot;
                project.originalMaterial = mats[slot];
                DisposeBaker();
                so.Update();
            }
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Original material", project.originalMaterial, typeof(Material), false);
            DrawTextureProperty();
            DrawSkinLayers();

            EnsureBaker();
            if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
            foreach (var w in InkLinkApply.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);   // e.g. VRCFury Blendshape Link failed on the last Apply

            EditorGUILayout.Space(6);
            EditorGUI.BeginChangeCheck();
            DrawLayers();
            bool changed = EditorGUI.EndChangeCheck();
            so.ApplyModifiedProperties();
            if (changed) dirty = true;

            EditorGUILayout.Space(6);
            EditorGUI.BeginChangeCheck();
            livePreview = EditorGUILayout.ToggleLeft(new GUIContent("Live preview on the avatar", "Shows the tattoos on the avatar without changing any files."), livePreview);
            if (EditorGUI.EndChangeCheck()) { if (livePreview) dirty = true; else ClearPreview(); }

            EditorGUI.BeginChangeCheck();
            bool b = EditorGUILayout.ToggleLeft(new GUIContent("Hide clothes while editing",
                "Hides everything except the body mesh in the Scene view, so you can see tattoos under clothes. Clothes inside the body mesh that have a blendshape (Pants, Jacket, Bikini...) are tucked away too. " +
                "Only affects the editor view - nothing is saved, clothes come back when you untick this or close the window."), bodyOnly);
            if (EditorGUI.EndChangeCheck()) SetBodyOnly(b);
            if (bodyOnly && hidden.Count > 0)
            {
                showHiddenList = EditorGUILayout.Foldout(showHiddenList, new GUIContent($"Hidden meshes ({hidden.Count(r => r && r.forceRenderingOff)}/{hidden.Count})",
                    "Something you need is missing (legs, feet...)? Tick it to keep it visible. Remembered per avatar."), true);
                if (showHiddenList)
                {
                    EditorGUI.indentLevel++;
                    foreach (var r in hidden)
                    {
                        if (!r) continue;
                        bool keep = EditorGUILayout.ToggleLeft(new GUIContent("Show " + r.name), !r.forceRenderingOff);
                        if (keep == r.forceRenderingOff)
                        {
                            r.forceRenderingOff = !keep;
                            string key = KeepKey(r);
                            if (keep) EditorPrefs.SetBool(key, true); else EditorPrefs.DeleteKey(key);
                            SceneView.RepaintAll();
                        }
                    }
                    EditorGUI.indentLevel--;
                }
            }
            if (bodyOnly) DrawTileList();
            DrawViewButtons();

            if (sharedUv > 0.05f)
                EditorGUILayout.HelpBox($"About {sharedUv:P0} of this body part's texture is shared with the other side (mirrored UVs). " +
                                        "A tattoo there will show up on both sides. That's how the avatar was made - pick another spot or accept the mirror.", MessageType.Warning);

            EditorGUILayout.Space(6);
            EditorGUI.BeginChangeCheck();
            var sizes = new[] { 0, 2048, 4096 };
            var sizeNames = new[] { "Same as skin", "2048", "4096 (sharpest)" };
            int si = Mathf.Max(0, Array.IndexOf(sizes, project.outputSize));
            si = EditorGUILayout.Popup(new GUIContent("Texture size", "Size of the saved skin texture. 4096 makes tattoos much sharper but uses 4x the memory of 2048."), si, sizeNames);
            bool tl = EditorGUILayout.Toggle(new GUIContent("Tattoo layer (sharpest)",
                "Puts the tattoos on a thin overlay mesh that uses your tattoo image at full resolution - sharp even up close, " +
                "and you can toggle the 'InkLink Tattoos' object in game. PC only (custom shader). Off = painted into the skin texture."), project.tattooLayer);
            if (tl && body && body.sharedMesh)
            {
                var skinSlots = InkLinkBaker.SlotsSharing(body, project.materialSlot);
                var others = Enumerable.Range(0, Mathf.Min(body.sharedMesh.subMeshCount, body.sharedMaterials.Length)).Where(i => !skinSlots.Contains(i)).ToArray();
                if (others.Length > 0)
                {
                    EditorGUILayout.LabelField(new GUIContent("Also tattoo on", "Other materials of the body mesh the tattoo may continue onto (e.g. face/head). Off by default so eyes, mouth or nails stay clean."), EditorStyles.miniBoldLabel);
                    EditorGUI.indentLevel++;
                    foreach (int i in others)
                    {
                        var mat = body.sharedMaterials[i];
                        bool on = project.extraSlots.Contains(i);
                        bool now = EditorGUILayout.ToggleLeft($"{i}: {(mat ? mat.name : "(empty)")}", on);
                        if (now != on)
                        {
                            Undo.RecordObject(project, "InkLink extra slot");
                            if (now) project.extraSlots.Add(i); else project.extraSlots.Remove(i);
                            EditorUtility.SetDirty(project); so.Update();
                            DisposeBaker(); dirty = true;
                        }
                    }
                    EditorGUI.indentLevel--;
                }
            }
            if (tl)
            {
                EditorGUI.indentLevel++;
                bool mt = EditorGUILayout.Toggle(new GUIContent("In-game menu toggles", "Adds a toggle for every tattoo to your avatar's menu (VRCFury), named like the tattoo. Glowing tattoos also get a 'glow off' toggle."), project.menuToggles);
                string mf = project.menuFolder;
                using (new EditorGUI.DisabledScope(!mt)) mf = EditorGUILayout.TextField(new GUIContent("Menu folder", "Folder in the in-game menu for the tattoo toggles."), mf);
                if (mt != project.menuToggles || mf != project.menuFolder)
                {
                    Undo.RecordObject(project, "InkLink menu toggles");
                    project.menuToggles = mt; project.menuFolder = mf;
                    EditorUtility.SetDirty(project); so.Update();
                }
                if (mt && !InkLinkApply.HasVRCFury)
                    EditorGUILayout.HelpBox("Menu toggles need VRCFury (free, add it in VCC). Without it you can still switch the tattoo objects on/off yourself.", MessageType.Info);
                using (new EditorGUI.DisabledScope(!mt))
                {
                    bool go = EditorGUILayout.Toggle(new GUIContent("'Glow off' toggles", "Glowing tattoos also get a '<name> glow off' toggle. Those toggles keep the tattoos from being merged into one mesh on upload."), project.glowOffToggles);
                    if (go != project.glowOffToggles) { Undo.RecordObject(project, "InkLink glow off toggles"); project.glowOffToggles = go; EditorUtility.SetDirty(project); so.Update(); }
                }
                DrawOptimize();
                EditorGUI.indentLevel--;
            }
            bool hq = EditorGUILayout.Toggle(new GUIContent("Sharp compression", "High quality compression (BC7 on PC): crisp lines instead of blocky/blurry ones. Twice the memory of normal compression."), project.highQuality);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(project, "InkLink quality");
                project.outputSize = sizes[si]; project.highQuality = hq; project.tattooLayer = tl;
                EditorUtility.SetDirty(project); so.Update();
                ClearPreview(); dirty = true;
            }
            if (project.tattooLayer)
            {
                EditorGUI.indentLevel++;
                var cv = so.FindProperty("colourVariants");
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.PropertyField(cv, new GUIContent("Colour variants", "The same tattoos in other colours (e.g. a red version of a yellow set). " +
                    "Each variant gets its own menu toggle (Menu folder/Colours/<name>); switched on, it covers the original colours. " +
                    "Colour changes: ink of one hue becomes another, shading is kept. Black, white and grey stay."), true);
                if (EditorGUI.EndChangeCheck()) { so.ApplyModifiedProperties(); dirty = true; }
                EditorGUI.indentLevel--;
            }
            bool pending = project.NeedsApply;
            if (pending)
                EditorGUILayout.HelpBox("Not applied yet: your latest changes are only a preview. Click Apply to avatar before you upload " +
                                        "(the VRChat SDK's Upload also offers to apply them for you).", MessageType.Warning);
            using (new EditorGUILayout.HorizontalScope())
            {
                var bg = GUI.backgroundColor;
                if (pending) GUI.backgroundColor = new Color(1f, 0.6f, 0.15f);
                using (new EditorGUI.DisabledScope(baker == null || project.layers.Count == 0))
                    if (GUILayout.Button(new GUIContent(pending ? "⚠ Apply to avatar" : "Apply to avatar", "Saves a new texture + material copy and puts it on the avatar. Your original files are not touched."), GUILayout.Height(28))) Apply();
                GUI.backgroundColor = bg;
                using (new EditorGUI.DisabledScope(!project.originalMaterial))
                    if (GUILayout.Button(new GUIContent("Restore original", "Puts the original material back on the avatar."), GUILayout.Height(28))) RestoreOriginal();
            }
            if (project.outputTexture)
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField("Last output texture", project.outputTexture, typeof(Texture2D), false);
                    EditorGUILayout.ObjectField("Last output material", project.outputMaterial, typeof(Material), false);
                }

            EditorGUILayout.EndScrollView();

            if (dirty && livePreview) UpdatePreview();
        }

        void DrawProjectField()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                project = (InkLinkProject)EditorGUILayout.ObjectField(new GUIContent("Project", "Saved tattoo setup for this avatar. Keep it to tweak later."), project, typeof(InkLinkProject), false);
                if (EditorGUI.EndChangeCheck()) { ClearPreview(); DisposeBaker(); so = null; dirty = true; }
                if (GUILayout.Button("New", GUILayout.Width(50))) CreateProject();
            }
            if (!project) EditorGUILayout.HelpBox("Click New to start a tattoo project for this avatar.", MessageType.Info);
        }

        void DrawTextureProperty()
        {
            var m = project.originalMaterial;
            if (!m) return;
            var props = m.GetTexturePropertyNames().Where(p => m.GetTexture(p) is Texture2D).ToArray();
            if (props.Length == 0) { EditorGUILayout.HelpBox("This material has no textures - is it the right slot?", MessageType.Warning); return; }
            int idx = Mathf.Max(0, Array.IndexOf(props, project.textureProperty));
            EditorGUI.BeginChangeCheck();
            idx = EditorGUILayout.Popup(new GUIContent("Skin texture", "Which texture of the material gets the tattoos (usually _MainTex / Main Texture)."), idx, props);
            if (EditorGUI.EndChangeCheck() || project.textureProperty != props[idx])
            {
                Undo.RecordObject(project, "InkLink texture");
                ClearPreview();
                project.textureProperty = props[idx];
                dirty = true;
                so.Update();
            }
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField(" ", m.GetTexture(project.textureProperty), typeof(Texture2D), false, GUILayout.Height(18));

            // UV channel the skin texture uses (Poiyomi can put the main texture on UV1-UV3)
            int det = InkLinkBaker.DetectUvChannel(m, project.textureProperty);
            var uvNames = new[] { $"Auto (UV{det})", "UV0", "UV1", "UV2", "UV3" };
            EditorGUI.BeginChangeCheck();
            int sel = EditorGUILayout.Popup(new GUIContent("UV channel", "Which UV set of the body mesh the skin texture uses. Auto reads Poiyomi's UV setting of that texture (other shaders: UV0). " +
                "Change it only if tattoos land in the wrong place."), Mathf.Clamp(project.uvChannel + 1, 0, 4), uvNames);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(project, "InkLink UV channel");
                ClearPreview();
                project.uvChannel = sel - 1;
                EditorUtility.SetDirty(project);
                dirty = true;
                so.Update();
            }
            if (baker != null && baker.UvFallback)
                EditorGUILayout.HelpBox($"The body mesh has no UV{baker.uvChannel} - InkLink uses UV0 instead.", MessageType.Warning);
        }

        void DrawLayers()
        {
            var layers = so.FindProperty("layers");
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Tattoos", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("↶ Back", "Undo the last change (Ctrl+Z)"), GUILayout.Width(70))) { Undo.PerformUndo(); so.Update(); dirty = true; GUIUtility.ExitGUI(); }
                if (GUILayout.Button(new GUIContent("↷ Forward", "Redo (Ctrl+Y)"), GUILayout.Width(80))) { Undo.PerformRedo(); so.Update(); dirty = true; GUIUtility.ExitGUI(); }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("✨ AI", "Open the AI Designer: generate a tattoo design and add it here."), GUILayout.Width(40))) InkLinkAI.Open();
                if (GUILayout.Button("+ Add tattoo")) { layers.arraySize++; var l = layers.GetArrayElementAtIndex(layers.arraySize - 1); ResetLayer(l, layers.arraySize); selectedLayer = layers.arraySize - 1; }
                using (new EditorGUI.DisabledScope(layers.arraySize == 0))
                {
                    if (GUILayout.Button("Duplicate")) { layers.InsertArrayElementAtIndex(selectedLayer); selectedLayer++; }
                    if (GUILayout.Button("Delete")) { layers.DeleteArrayElementAtIndex(selectedLayer); selectedLayer = Mathf.Max(0, selectedLayer - 1); }
                }
            }
            DrawPresetButtons(layers.arraySize);
            if (layers.arraySize == 0) { EditorGUILayout.HelpBox("Add a tattoo, drop in a PNG (transparent background works best) and pick a body part.", MessageType.Info); return; }

            selectedLayer = Mathf.Clamp(selectedLayer, 0, layers.arraySize - 1);
            var names = Enumerable.Range(0, layers.arraySize).Select(i =>
            {
                var e = layers.GetArrayElementAtIndex(i);
                return $"{i + 1}. {e.FindPropertyRelative("name").stringValue}{(e.FindPropertyRelative("enabled").boolValue ? "" : " (off)")}";
            }).ToArray();
            selectedLayer = GUILayout.SelectionGrid(selectedLayer, names, 1);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("Where tattoos overlap, the lower one in this list is on top.",
                    "Tattoo layer: the top tattoo covers the ones under it. Painted into the skin: it's painted over them."), EditorStyles.miniLabel);
                using (new EditorGUI.DisabledScope(selectedLayer <= 0))
                    if (GUILayout.Button(new GUIContent("▲", "Move up the list = further under the others"), GUILayout.Width(26)))
                    { layers.MoveArrayElement(selectedLayer, selectedLayer - 1); selectedLayer--; dirty = true; }
                using (new EditorGUI.DisabledScope(selectedLayer >= layers.arraySize - 1))
                    if (GUILayout.Button(new GUIContent("▼", "Move down the list = on top of the others"), GUILayout.Width(26)))
                    { layers.MoveArrayElement(selectedLayer, selectedLayer + 1); selectedLayer++; dirty = true; }
            }

            var el = layers.GetArrayElementAtIndex(selectedLayer);
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                Prop(el, "enabled"); Prop(el, "name"); Prop(el, "image");
                using (new EditorGUI.DisabledScope(!el.FindPropertyRelative("image").objectReferenceValue))
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(EditorGUIUtility.labelWidth);
                    if (GUILayout.Button(new GUIContent("✂ Edit image…", "Remove pieces (click a flower and it's gone), erase, or let the AI repaint a part. The original file stays unchanged.")))
                    {
                        so.ApplyModifiedProperties();
                        int sel = selectedLayer;
                        EditorApplication.delayCall += () => InkLinkImageEditor.OpenForLayer(this, sel);
                    }
                }
                DrawBodyPart(el);
                DrawCopyToOtherSide(el);
                Prop(el, "mode", "Shape");
                bool isPath = (InkShape)el.FindPropertyRelative("mode").enumValueIndex == InkShape.Path;
                if (isPath)
                {
                    DrawPathTools(el);
                    Prop(el, "sidewaysCm", "Move whole path left / right (cm)");
                    Prop(el, "upDownCm", "Move whole path up / down (cm)");
                }
                else
                {
                    if (drawingPath) { drawingPath = false; SceneView.RepaintAll(); }
                    bool sh = EditorGUILayout.ToggleLeft(new GUIContent("✋ Move with the mouse in the Scene view",
                        "Drag the white ball to slide the tattoo over the skin, the ring to rotate it, the square to resize it."), SceneHandles);
                    if (sh != SceneHandles) { SceneHandles = sh; SceneView.RepaintAll(); }
                    Prop(el, "along", "Along (0 = top/start, 1 = end)");
                    Prop(el, "around", "Around (°, 0 = front)");
                    Prop(el, "sidewaysCm", "Left / right (cm)");
                    Prop(el, "upDownCm", "Up / down (cm)");
                }
                Prop(el, "scale", "Scale (whole tattoo)");
                Prop(el, "widthCm", isPath ? "Width (cm, how wide the strip is)" : "Width (cm)");
                if (isPath)
                {
                    Prop(el, "pathSmooth", "Smoothness");
                    Prop(el, "pathRepeat", "Repeat the image along the path");
                    if (el.FindPropertyRelative("pathRepeat").boolValue) Prop(el, "heightCm", "Piece length (cm, 0 = auto)");
                    Prop(el, "pathTail", "Start image (tail, optional)");
                    Prop(el, "pathHead", "End image (head, optional)");
                }
                else
                {
                    Prop(el, "heightCm", "Height (cm, 0 = auto)");
                    Prop(el, "rotation", "Rotation (°)");
                }
                Prop(el, "mirror"); Prop(el, "opacity"); Prop(el, "brightness", "Brightness"); Prop(el, "edgeFade", "Edge fade (%)");
                using (new EditorGUILayout.HorizontalScope())
                {
                    var cm = el.FindPropertyRelative("coverMask");
                    EditorGUILayout.PrefixLabel(new GUIContent("Cover zone", cm.tooltip));
                    using (new EditorGUI.DisabledScope(!el.FindPropertyRelative("image").objectReferenceValue))
                        if (GUILayout.Button(new GUIContent(cm.objectReferenceValue ? "🛡 Edit cover zone…" : "🛡 Paint cover zone…",
                            "Hide the tattoos below this one where this tattoo has no ink, e.g. the white inside a skull.")))
                        {
                            so.ApplyModifiedProperties();
                            int sel = selectedLayer;
                            EditorApplication.delayCall += () => InkLinkColourPicker.Open(this, sel, -1, true);
                        }
                    using (new EditorGUI.DisabledScope(!cm.objectReferenceValue))
                        if (GUILayout.Button(new GUIContent("×", "Remove the cover zone"), GUILayout.Width(22))) cm.objectReferenceValue = null;
                }
                DrawWhiteInkWarning(el);
                if ((InkShape)el.FindPropertyRelative("mode").enumValueIndex == InkShape.Wrap)
                {
                    Prop(el, "fillAround", "Fill all around");
                    using (new EditorGUI.DisabledScope(el.FindPropertyRelative("fillAround").boolValue)) Prop(el, "keepWrapping", "Keep wrapping (no seam)");
                }
                Prop(el, "tint");
                Prop(el, "limitToBodyPart", "Only this body part");
                using (new EditorGUI.DisabledScope(!el.FindPropertyRelative("limitToBodyPart").boolValue))
                    Prop(el, "spread", "Spread to nearby parts");
                Prop(el, "stopAtCentre", "Stop at body centre");
                if (IsTorsoBone((HumanBodyBones)el.FindPropertyRelative("bone").intValue) || el.FindPropertyRelative("skipBreasts").boolValue)
                {
                    Prop(el, "skipBreasts", "Leave breasts bare");
                    if (el.FindPropertyRelative("skipBreasts").boolValue && avatar && !InkLinkBaker.HasBreastBones(body))
                        EditorGUILayout.HelpBox("This avatar has no breast bones (Breast / Boob / Bust), so there is nothing to leave out.", MessageType.Info);
                }
            }
            DrawAnimation(el);
            DrawGlow(el);
        }

        // ---- optimize on upload
        string optimizeReport;

        void DrawOptimize()
        {
            bool on = EditorGUILayout.Toggle(new GUIContent("⚡ Optimize on upload",
                "When you upload, the tattoos are merged into one mesh, unused blendshapes are removed and the images are shrunk to the size they are seen at. " +
                "Only the uploaded copy changes: in the scene everything stays editable."), InkLinkOptimize.Enabled);
            if (on != InkLinkOptimize.Enabled) InkLinkOptimize.Enabled = on;
            using (new EditorGUI.DisabledScope(!on))
            {
                int[] values = { 6000, 4000, 2500 };
                string[] names = { "Max (0.17 mm per pixel)", "High (0.25 mm per pixel)", "Normal (0.4 mm per pixel)" };
                int idx = System.Array.IndexOf(values, InkLinkOptimize.Density); if (idx < 0) idx = 1;
                int ni = EditorGUILayout.Popup(new GUIContent("Image sharpness", "How big the tattoo images stay after shrinking. Images are never enlarged."), idx, names);
                if (ni != idx) { InkLinkOptimize.Density = values[ni]; optimizeReport = null; }
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(EditorGUI.indentLevel * 15);
                    if (GUILayout.Button(new GUIContent("📊 How much does it save?", "Measures your applied tattoos (nothing changes).")) && avatar)
                    {
                        try { optimizeReport = InkLinkOptimize.Run(avatar.gameObject, false).ToString(); }
                        catch (Exception e) { optimizeReport = "Couldn't measure: " + e.Message; }
                    }
                }
                if (!string.IsNullOrEmpty(optimizeReport)) EditorGUILayout.HelpBox(optimizeReport, MessageType.Info);
            }
        }

        // ---- white ink: the tattoo layer darkens the skin like real ink, so white ink on light skin can't be seen
        static readonly Dictionary<string, float> whiteShareCache = new Dictionary<string, float>();

        /// <summary>Share of the inked pixels that are (near) white, 0..1.</summary>
        static float WhiteShare(Texture2D img)
        {
            if (!img) return 0;
            string key = img.GetInstanceID() + "|" + img.imageContentsHash;
            if (whiteShareCache.TryGetValue(key, out float v)) return v;
            Texture2D small = null;
            try
            {
                int w = Mathf.Min(256, img.width), h = Mathf.Max(1, Mathf.RoundToInt(img.height * (w / (float)img.width)));
                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prev = RenderTexture.active;
                Graphics.Blit(img, rt);
                RenderTexture.active = rt;
                small = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                small.ReadPixels(new Rect(0, 0, w, h), 0, 0); small.Apply();
                RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
                int ink = 0, white = 0;
                foreach (var c in small.GetPixels32())
                {
                    if (c.a < 128) continue;
                    ink++;
                    if (c.r > 215 && c.g > 215 && c.b > 215) white++;
                }
                v = ink > 0 ? white / (float)ink : 0;
            }
            catch { v = 0; }
            finally { if (small) DestroyImmediate(small); }
            whiteShareCache[key] = v;
            return v;
        }

        static bool IsWhiteGlow(GlowEffect g)
        {
            if (g == null || !g.glow || g.glowBase < 0.3f) return false;
            if (g.glowArea == GlowArea.WholeTattoo) return true;
            return g.glowArea == GlowArea.PickedColours && g.glowPickedColours != null && g.glowPickedColours.Any(c => c.r > 0.85f && c.g > 0.85f && c.b > 0.85f);
        }

        static GlowEffect WhiteGlow() => new GlowEffect
        {
            glow = true, glowArea = GlowArea.PickedColours, glowPickedColours = new List<Color> { Color.white }, glowTolerance = 0.2f,
            glowColourMode = GlowColour.Custom, glowColour = Color.white, glowStrength = 1.5f, glowBase = 0.45f,
            audioLink = true, audioBand = AudioBand.Bass, audioMotion = AudioMotion.Pulse,
        };

        void DrawWhiteInkWarning(SerializedProperty el)
        {
            if (!project || !project.tattooLayer || selectedLayer < 0 || selectedLayer >= project.layers.Count) return;
            var layer = project.layers[selectedLayer];
            if (layer == null || !layer.image) return;
            float share = WhiteShare(layer.image);
            if (share < 0.04f) return;
            if ((layer.glow && IsWhiteGlow(GlowEffect.FromLayer(layer))) || (layer.glow && layer.moreGlows != null && layer.moreGlows.Any(IsWhiteGlow))) return;
            EditorGUILayout.HelpBox($"About {share:P0} of this tattoo's ink is white. Tattoo ink darkens the skin like real ink, so white " +
                "can't show on light skin (it looks like bare skin). Make the white glow softly so it shows as white (it also pulses to the music):", MessageType.Warning);
            if (GUILayout.Button(new GUIContent("✨ Make the white show (soft white glow)", "Adds a glow effect on the white parts: always on, brighter on the bass.")))
            {
                so.ApplyModifiedProperties();
                Undo.RecordObject(project, "InkLink white glow");
                var g = WhiteGlow();
                if (!layer.glow)
                {
                    // the tattoo's own glow becomes the white glow
                    layer.glow = true; layer.glowArea = g.glowArea; layer.glowPickedColours = g.glowPickedColours; layer.glowTolerance = g.glowTolerance;
                    layer.glowColourMode = g.glowColourMode; layer.glowColour = g.glowColour; layer.glowStrength = g.glowStrength; layer.glowBase = g.glowBase;
                    layer.audioLink = g.audioLink; layer.audioBand = g.audioBand; layer.audioMotion = g.audioMotion;
                }
                else
                {
                    layer.moreGlows ??= new List<GlowEffect>();
                    layer.moreGlows.Add(g);
                }
                EditorUtility.SetDirty(project);
                so.Update();
                dirty = true;
            }
        }

        // ---- glow & AudioLink section
        [SerializeField] bool glowFold = true;
        [SerializeField] bool animFold;

        void DrawAnimation(SerializedProperty el)
        {
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bool on = el.FindPropertyRelative("animated").boolValue;
                animFold = EditorGUILayout.Foldout(animFold, new GUIContent(on ? "🎞 Animation (on)" : "🎞 Animation (GIF)",
                    "Animated tattoo: eyes that look around and blink, flames, a beating heart... made from a GIF or several images."), true, EditorStyles.foldoutHeader);
                if (!animFold) return;
                if (!project.tattooLayer)
                    EditorGUILayout.HelpBox("Animation needs the Tattoo layer output (tick \"Tattoo layer (sharpest)\"). Painted into the skin, only the first frame is shown.", MessageType.Warning);
                bool white = EditorPrefs.GetBool("InkLink.AnimRemoveWhite", false);
                bool nw = EditorGUILayout.ToggleLeft(new GUIContent("Remove white background", "Turns white into transparency (for GIFs drawn on white)."), white);
                if (nw != white) EditorPrefs.SetBool("InkLink.AnimRemoveWhite", nw);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("Make from GIF…", "Pick a .gif file: its frames become this tattoo's animation."))) { bool w2 = nw; EditorApplication.delayCall += () => MakeAnimation(true, w2); }
                    if (GUILayout.Button(new GUIContent("Make from a folder of images", "Click one frame image in the Project window (or Ctrl-click several): all images in its folder become the frames, in name order."))) { bool w2 = nw; EditorApplication.delayCall += () => MakeAnimation(false, w2); }
                }
                if (!on) { EditorGUILayout.LabelField("Tip: GIFs of eyes, fire, hearts... from giphy.com / tenor.com work great.", EditorStyles.wordWrappedMiniLabel); return; }
                EditorGUILayout.LabelField($"{el.FindPropertyRelative("animFrames").intValue} frames " +
                    $"({el.FindPropertyRelative("animCols").intValue}×{el.FindPropertyRelative("animRows").intValue} grid)", EditorStyles.miniLabel);
                Prop(el, "animFps", "Speed (frames/s)");
                Prop(el, "animMode", "Play");
                if ((AnimMode)el.FindPropertyRelative("animMode").enumValueIndex == AnimMode.NowAndThen) Prop(el, "animPause", "Pause (s)");
                if (GUILayout.Button(new GUIContent("Stop animating", "Back to a still image (the grid image stays; you can switch animation on again).")))
                    EditLayer("InkLink animation off", l => l.animated = false);
            }
        }

        void MakeAnimation(bool gif, bool removeWhite)
        {
            if (!project || project.layers.Count == 0) return;
            var frames = new List<Texture2D>(); float fps = 12f; string name; bool temp = false;
            try
            {
                if (gif)
                {
                    string file = EditorUtility.OpenFilePanel("Pick a GIF", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "gif");
                    if (string.IsNullOrEmpty(file)) return;
                    EditorUtility.DisplayProgressBar("InkLink", "Reading the GIF…", 0.3f);
                    frames = InkLinkAnim.FromGif(file, out fps); temp = true;
                    name = System.IO.Path.GetFileNameWithoutExtension(file);
                }
                else
                {
                    frames = Selection.objects.OfType<Texture2D>().OrderBy(t => t.name, StringComparer.OrdinalIgnoreCase).ToList();
                    if (frames.Count == 1)   // one image selected = every image in its folder
                    {
                        string folder = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(frames[0])).Replace('\\', '/');
                        frames = AssetDatabase.FindAssets("t:Texture2D", new[] { folder })
                            .Select(AssetDatabase.GUIDToAssetPath).Where(pth => System.IO.Path.GetDirectoryName(pth).Replace('\\', '/') == folder)
                            .Select(AssetDatabase.LoadAssetAtPath<Texture2D>).Where(t => t).OrderBy(t => t.name, StringComparer.OrdinalIgnoreCase).ToList();
                    }
                    if (frames.Count < 2) { EditorUtility.DisplayDialog("InkLink", "Click one frame image in the Project window first: all images in its folder are used, in name order.", "OK"); return; }
                    name = frames[0].name;
                }
                EditorUtility.DisplayProgressBar("InkLink", "Building the animation…", 0.7f);
                var r = InkLinkAnim.BuildAtlas(frames, fps, removeWhite, InkLinkAnim.NewAssetPath(name));
                if (r == null || !r.atlas) { EditorUtility.DisplayDialog("InkLink", "Couldn't build the animation.", "OK"); return; }
                EditLayer("InkLink animation", l =>
                {
                    l.image = r.atlas; l.animated = true;
                    l.animCols = r.cols; l.animRows = r.rows; l.animFrames = r.frames; l.animFps = Mathf.Clamp(r.fps, 1f, 60f);
                });
                EditorGUIUtility.PingObject(r.atlas);
            }
            catch (Exception e) { EditorUtility.DisplayDialog("InkLink", "Couldn't read the animation: " + e.Message, "OK"); }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (temp) foreach (var t in frames) if (t) DestroyImmediate(t);
            }
        }

        void DrawGlow(SerializedProperty el)
        {
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                glowFold = EditorGUILayout.Foldout(glowFold, new GUIContent("✨ Glow & AudioLink", "Make the tattoo, or only parts of it, glow - steady or to the music."), true, EditorStyles.foldoutHeader);
                if (!glowFold) return;
                Prop(el, "glow", "Glow");
                if (!el.FindPropertyRelative("glow").boolValue) return;
                if (!project.tattooLayer)
                    EditorGUILayout.HelpBox("Glow needs the Tattoo layer output: Quality → Tattoo layer. Tattoos painted into the skin can't light up.", MessageType.Warning);
                var image = el.FindPropertyRelative("image").objectReferenceValue as Texture2D;
                DrawGlowFields(el, image, -1);

                // more glow effects on the same tattoo
                var more = el.FindPropertyRelative("moreGlows");
                int removeAt = -1;
                for (int i = 0; i < more.arraySize; i++)
                {
                    var g = more.GetArrayElementAtIndex(i);
                    EditorGUILayout.Space(4);
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            var on = g.FindPropertyRelative("glow");
                            on.boolValue = EditorGUILayout.ToggleLeft(new GUIContent($"✨ Glow effect {i + 2}", "Switch this glow effect on/off."), on.boolValue, EditorStyles.boldLabel);
                            if (GUILayout.Button(new GUIContent("Remove", "Delete this glow effect"), GUILayout.Width(64))) removeAt = i;
                        }
                        if (g.FindPropertyRelative("glow").boolValue) DrawGlowFields(g, image, i);
                    }
                }
                if (removeAt >= 0) more.DeleteArrayElementAtIndex(removeAt);
                EditorGUILayout.Space(2);
                if (GUILayout.Button(new GUIContent("+ Add glow effect", "Another glow on the same tattoo with its own colours, motion and speed - e.g. pink waves up + green pulse on the bass.")))
                {
                    so.ApplyModifiedProperties();
                    Undo.RecordObject(project, "InkLink add glow");
                    var layer = project.layers[selectedLayer];
                    layer.moreGlows ??= new List<GlowEffect>();
                    layer.moreGlows.Add(GlowEffect.FromLayer(layer));
                    EditorUtility.SetDirty(project);
                    so.Update();
                    dirty = true;
                }
            }
        }

        /// <summary>Settings of one glow effect (the tattoo's own glow, or one of its extra effects: glowIndex 0, 1, ...).</summary>
        void DrawGlowFields(SerializedProperty el, Texture2D image, int glowIndex)
        {
            {
                Prop(el, "glowArea", "Glowing part");
                var area = (GlowArea)el.FindPropertyRelative("glowArea").enumValueIndex;
                if (area == GlowArea.PickedColours) DrawPickedColours(el, image, glowIndex);
                else if (area == GlowArea.MaskImage) Prop(el, "glowMask", "Mask (white = glows)");

                Prop(el, "glowColourMode", "Glow colour");
                var cm = (GlowColour)el.FindPropertyRelative("glowColourMode").enumValueIndex;
                if (cm != GlowColour.InkColour) Prop(el, "glowColour", cm == GlowColour.Custom ? "Colour" : "Colour (no AudioLink)");
                Prop(el, "audioLink", "Animate (AudioLink)");
                bool anim = el.FindPropertyRelative("audioLink").boolValue;
                if (!anim) Prop(el, "glowStrength", "Strength");
                if (el.FindPropertyRelative("audioLink").boolValue)
                {
                    Prop(el, "ignoreMusic", "Ignore music (just animate)");
                    bool noMusic = el.FindPropertyRelative("ignoreMusic").boolValue;
                    using (new EditorGUI.DisabledScope(noMusic)) Prop(el, "audioBand", "Band");
                    Prop(el, "audioMotion", "Motion");
                    var spd = el.FindPropertyRelative("audioSpeed");
                    if (spd.floatValue <= 0) spd.floatValue = 1;                 // projects saved before the Speed setting
                    Prop(el, "audioSpeed", "Speed");
                    using (new EditorGUI.DisabledScope(noMusic))
                    {
                        var gain = el.FindPropertyRelative("audioGain");
                        if (gain.floatValue <= 0) gain.floatValue = 1;
                        Prop(el, "audioGain", "Sensitivity");
                        Prop(el, "chrono", "Speed follows music (Chrono)");
                    }
                    EditorGUILayout.LabelField("Brightness", EditorStyles.miniBoldLabel);
                    EditorGUI.indentLevel++;
                    Prop(el, "glowBase", "Min (quiet)");
                    Prop(el, "glowStrength", "Max (on the beat)");
                    EditorGUI.indentLevel--;
                    if (glowIndex < 0) EditorGUILayout.HelpBox("Preview: a fake 120 BPM beat plays on the avatar so you can see the effect. " +
                        "In VRChat the glow follows the world's AudioLink (Bass = kicks, Treble = hi-hats). Worlds without AudioLink show the \"Glow when quiet\" level.", MessageType.None);
                }
            }
        }

        void OpenPicker(int glowIndex)
        {
            so.ApplyModifiedProperties();
            InkLinkColourPicker.Open(this, selectedLayer, glowIndex);
        }

        void DrawPickedColours(SerializedProperty el, Texture2D image, int glowIndex)
        {
            var list = el.FindPropertyRelative("glowPickedColours");
            EditorGUILayout.LabelField(new GUIContent("Colours that glow", "Click a colour box, press the eyedropper and click a colour in the image below."), EditorStyles.miniBoldLabel);
            if (image)
            {
                float h = Mathf.Min(140, EditorGUIUtility.currentViewWidth - 40);
                var r = GUILayoutUtility.GetRect(h, h, GUILayout.ExpandWidth(true));
                EditorGUI.DrawTextureTransparent(r, image, ScaleMode.ScaleToFit);
                EditorGUIUtility.AddCursorRect(r, MouseCursor.Zoom);
                if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition)) { Event.current.Use(); OpenPicker(glowIndex); }
                if (GUILayout.Button(new GUIContent("🔍 Pick colours in a big window", "Opens the image big and zoomable: just click the colours that should glow.")))
                    OpenPicker(glowIndex);
            }
            int remove = -1;
            for (int i = 0; i < list.arraySize; i++)
            {
                var c = list.GetArrayElementAtIndex(i);
                using (new EditorGUILayout.HorizontalScope())
                {
                    c.colorValue = EditorGUILayout.ColorField(new GUIContent($"Colour {i + 1}", "Press the eyedropper, then click this colour in the image."), c.colorValue, true, false, false);
                    if (GUILayout.Button(new GUIContent("−", "Remove this colour"), GUILayout.Width(22))) remove = i;
                }
            }
            if (remove >= 0) list.DeleteArrayElementAtIndex(remove);
            using (new EditorGUI.DisabledScope(list.arraySize >= InkLinkApply.MaxGlowColours))
                if (GUILayout.Button(list.arraySize >= InkLinkApply.MaxGlowColours ? $"+ Add colour (max {InkLinkApply.MaxGlowColours})" : "+ Add colour"))
                {
                    list.arraySize++;
                    list.GetArrayElementAtIndex(list.arraySize - 1).colorValue = Color.white;
                }
            Prop(el, "glowTolerance", "Colour tolerance");
        }

        // Body spots: torso entries also set "Around" (front/back), limbs keep the current angle.
        static readonly (string name, HumanBodyBones bone, float around)[] TorsoSpots =
        {
            ("Chest (front)", HumanBodyBones.Chest, 0f),
            ("Upper back", HumanBodyBones.Chest, 180f),
            ("Shoulder blades", HumanBodyBones.UpperChest, 180f),
            ("Upper chest, collarbones", HumanBodyBones.UpperChest, 0f),
            ("Belly", HumanBodyBones.Spine, 0f),
            ("Lower back", HumanBodyBones.Spine, 180f),
            ("Hips (front)", HumanBodyBones.Hips, 0f),
            ("Hips (back)", HumanBodyBones.Hips, 180f),
            ("Side of the body (left)", HumanBodyBones.Spine, -90f),
            ("Side of the body (right)", HumanBodyBones.Spine, 90f),
        };

        void DrawBodyPart(SerializedProperty el)
        {
            var bone = el.FindPropertyRelative("bone");
            var around = el.FindPropertyRelative("around");
            var spots = TorsoSpots.Where(t => avatar.GetBoneTransform(t.bone)).ToList();
            foreach (var b in InkLinkBaker.Placeable)
                if (avatar.GetBoneTransform(b) && !IsTorsoBone(b)) spots.Add((Nice(b), b, float.NaN));
            // current entry: same bone, closest "around" for torso spots
            var curBone = (HumanBodyBones)bone.intValue;
            int cur = -1; float best = float.MaxValue;
            for (int i = 0; i < spots.Count; i++)
            {
                if (spots[i].bone != curBone) continue;
                float d = float.IsNaN(spots[i].around) ? 0 : Mathf.Abs(Mathf.DeltaAngle(spots[i].around, around.floatValue));
                if (d < best) { best = d; cur = i; }
            }
            if (cur < 0) cur = 0;
            int pick = EditorGUILayout.Popup(new GUIContent("Body part", "Where on the body. Torso spots also set Around (front/back/side); fine-tune with the sliders."),
                cur, spots.Select(t => t.name).ToArray());
            if (pick != cur)
            {
                bone.intValue = (int)spots[pick].bone;
                if (!float.IsNaN(spots[pick].around)) around.floatValue = spots[pick].around;
            }
        }

        /// <summary>Arms and legs: one click makes a mirrored copy on the other arm/leg.</summary>
        void DrawCopyToOtherSide(SerializedProperty el)
        {
            var b = (HumanBodyBones)el.FindPropertyRelative("bone").intValue;
            string n = b.ToString();
            bool left = n.StartsWith("Left"), right = n.StartsWith("Right");
            if (!left && !right) return;
            if (!Enum.TryParse(left ? "Right" + n.Substring(4) : "Left" + n.Substring(5), out HumanBodyBones other) || !avatar || !avatar.GetBoneTransform(other)) return;
            string limb = n.Contains("Arm") || n.Contains("Hand") || n.Contains("Shoulder") ? "arm" : "leg";
            if (!GUILayout.Button(new GUIContent($"⇄ Copy to the {(left ? "right" : "left")} {limb} (mirrored)",
                "Makes a mirrored copy of this tattoo on the other arm/leg - like a matching pair. Tweak it afterwards if you like."))) return;

            so.ApplyModifiedProperties();
            Undo.RecordObject(project, "InkLink copy to other side");
            var src = project.layers[selectedLayer];
            var c = src.Clone();
            c.bone = other;
            c.around = -src.around;
            c.sidewaysCm = -src.sidewaysCm;
            c.rotation = -src.rotation;
            c.mirror = !src.mirror;
            c.name = src.name + (left ? " (right)" : " (left)");
            project.layers.Insert(selectedLayer + 1, c);
            selectedLayer++;
            EditorUtility.SetDirty(project);
            so.Update();
            dirty = true;
        }

        static bool IsTorsoBone(HumanBodyBones b) =>
            b == HumanBodyBones.Hips || b == HumanBodyBones.Spine || b == HumanBodyBones.Chest || b == HumanBodyBones.UpperChest;

        static string Nice(HumanBodyBones b)
        {
            switch (b)
            {
                case HumanBodyBones.Hips: return "Hips / lower belly";
                case HumanBodyBones.Spine: return "Belly / lower back";
                case HumanBodyBones.Chest: return "Chest / back";
                case HumanBodyBones.UpperChest: return "Upper chest / shoulder blades";
                case HumanBodyBones.LeftUpperLeg: return "Left thigh";
                case HumanBodyBones.RightUpperLeg: return "Right thigh";
                case HumanBodyBones.LeftLowerLeg: return "Left shin / calf";
                case HumanBodyBones.RightLowerLeg: return "Right shin / calf";
                case HumanBodyBones.LeftUpperArm: return "Left upper arm";
                case HumanBodyBones.RightUpperArm: return "Right upper arm";
                case HumanBodyBones.LeftLowerArm: return "Left forearm";
                case HumanBodyBones.RightLowerArm: return "Right forearm";
                default: return ObjectNames.NicifyVariableName(b.ToString());
            }
        }

        static readonly InkLayer Defaults = new InkLayer();

        /// <summary>Property row with a ↺ button that puts this one setting back to its default.</summary>
        static void Prop(SerializedProperty el, string name, string label = null)
        {
            var p = el.FindPropertyRelative(name);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (label == null) EditorGUILayout.PropertyField(p);
                else EditorGUILayout.PropertyField(p, new GUIContent(label, p.tooltip));
                bool resettable = name != "name" && name != "image" && name != "glowMask";
                using (new EditorGUI.DisabledScope(!resettable))
                    if (GUILayout.Button(new GUIContent(resettable ? "↺" : "", resettable ? "Reset to default" : ""), GUILayout.Width(22)) && resettable)
                        ResetField(p, name);
            }
        }

        static void ResetField(SerializedProperty p, string name)
        {
            var v = typeof(InkLayer).GetField(name).GetValue(Defaults);
            switch (v)
            {
                case float f: p.floatValue = f; break;
                case bool b: p.boolValue = b; break;
                case Color c: p.colorValue = c; break;
                case Enum e: p.intValue = Convert.ToInt32(e); break;
                case int i: p.intValue = i; break;
            }
        }

        static void ResetLayer(SerializedProperty l, int n)
        {
            var d = new InkLayer();
            l.FindPropertyRelative("enabled").boolValue = d.enabled;
            l.FindPropertyRelative("name").stringValue = $"Tattoo {n}";
            l.FindPropertyRelative("image").objectReferenceValue = null;
            l.FindPropertyRelative("bone").intValue = (int)d.bone;
            l.FindPropertyRelative("mode").intValue = (int)d.mode;
            l.FindPropertyRelative("along").floatValue = d.along;
            l.FindPropertyRelative("around").floatValue = d.around;
            l.FindPropertyRelative("widthCm").floatValue = d.widthCm;
            l.FindPropertyRelative("scale").floatValue = d.scale;
            l.FindPropertyRelative("sidewaysCm").floatValue = d.sidewaysCm;
            l.FindPropertyRelative("upDownCm").floatValue = d.upDownCm;
            l.FindPropertyRelative("heightCm").floatValue = d.heightCm;
            l.FindPropertyRelative("rotation").floatValue = d.rotation;
            l.FindPropertyRelative("mirror").boolValue = d.mirror;
            l.FindPropertyRelative("opacity").floatValue = d.opacity;
            l.FindPropertyRelative("brightness").floatValue = d.brightness;
            l.FindPropertyRelative("edgeFade").floatValue = d.edgeFade;
            l.FindPropertyRelative("keepWrapping").boolValue = d.keepWrapping;
            l.FindPropertyRelative("fillAround").boolValue = d.fillAround;
            l.FindPropertyRelative("pathPoints").arraySize = 0;
            l.FindPropertyRelative("pathRepeat").boolValue = d.pathRepeat;
            l.FindPropertyRelative("pathSmooth").floatValue = d.pathSmooth;
            l.FindPropertyRelative("pathTail").objectReferenceValue = null;
            l.FindPropertyRelative("pathHead").objectReferenceValue = null;
            l.FindPropertyRelative("tint").colorValue = d.tint;
            l.FindPropertyRelative("limitToBodyPart").boolValue = d.limitToBodyPart;
            l.FindPropertyRelative("spread").intValue = d.spread;
            l.FindPropertyRelative("stopAtCentre").boolValue = d.stopAtCentre;
            l.FindPropertyRelative("skipBreasts").boolValue = d.skipBreasts;
            l.FindPropertyRelative("glow").boolValue = d.glow;
            l.FindPropertyRelative("glowArea").intValue = (int)d.glowArea;
            var keys = l.FindPropertyRelative("glowPickedColours");
            keys.arraySize = d.glowPickedColours.Count;
            for (int i = 0; i < keys.arraySize; i++) keys.GetArrayElementAtIndex(i).colorValue = d.glowPickedColours[i];
            l.FindPropertyRelative("glowTolerance").floatValue = d.glowTolerance;
            l.FindPropertyRelative("glowMask").objectReferenceValue = null;
            l.FindPropertyRelative("glowColourMode").intValue = (int)d.glowColourMode;
            l.FindPropertyRelative("glowColour").colorValue = d.glowColour;
            l.FindPropertyRelative("glowStrength").floatValue = d.glowStrength;
            l.FindPropertyRelative("glowBase").floatValue = d.glowBase;
            l.FindPropertyRelative("audioLink").boolValue = d.audioLink;
            l.FindPropertyRelative("audioBand").intValue = (int)d.audioBand;
            l.FindPropertyRelative("audioMotion").intValue = (int)d.audioMotion;
            l.FindPropertyRelative("audioSpeed").floatValue = d.audioSpeed;
            l.FindPropertyRelative("ignoreMusic").boolValue = d.ignoreMusic;
            l.FindPropertyRelative("audioGain").floatValue = d.audioGain;
            l.FindPropertyRelative("chrono").enumValueIndex = (int)d.chrono;
            l.FindPropertyRelative("moreGlows").arraySize = 0;
        }

        // ---------------------------------------------------------------- logic
        void CreateProject()
        {
            var p = CreateInstance<InkLinkProject>();
            int slot = 0;
            var mats = body.sharedMaterials;
            // the slot with the biggest main texture is usually the skin
            int best = -1;
            for (int i = 0; i < mats.Length; i++)
            {
                var t = mats[i] && mats[i].HasProperty("_MainTex") ? mats[i].GetTexture("_MainTex") : null;
                int size = t ? t.width * t.height : 0;
                if (size > best) { best = size; slot = i; }
            }
            p.materialSlot = slot;
            p.originalMaterial = mats.Length > slot ? mats[slot] : null;
            p.rendererPath = AnimationUtility.CalculateTransformPath(body.transform, avatar.transform);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{InkLinkApply.OutputFolder(avatar)}/{avatar.name} tattoos.asset");
            AssetDatabase.CreateAsset(p, path);
            AssetDatabase.SaveAssets();
            project = p; so = null; dirty = true;
            EditorGUIUtility.PingObject(p);
        }

        void EnsureBaker()
        {
            int uvc = InkLinkBaker.ResolveUvChannel(project);
            if (baker != null && baker.slot == project.materialSlot && baker.renderer == body && baker.uvChannel == uvc
                && baker.extraSlots.OrderBy(x => x).SequenceEqual(project.extraSlots.OrderBy(x => x))) return;
            DisposeBaker();
            try
            {
                baker = new InkLinkBaker(avatar, body, project.materialSlot, project.extraSlots.ToArray(), uvc);
                error = null;
                dirty = true;
            }
            catch (Exception e) { error = e.Message; baker = null; }
        }

        Texture BaseTexture() => InkLinkApply.BaseTexture(project);

        void UpdatePreview()
        {
            dirty = false;
            if (baker == null || !project) return;
            try
            {
                // tattoo layer mode: the skin shows only the skin-layer changes, the ink is drawn by a preview overlay
                var rt = baker.Bake(BaseTexture(), project.tattooLayer ? new List<InkLayer>() : project.layers, project.outputSize);
                if (project.tattooLayer) UpdateLayerPreview(); else DestroyLayerPreview();
                mpb ??= new MaterialPropertyBlock();
                foreach (int s in baker.slots)
                {
                    mpb.Clear();
                    mpb.SetTexture(project.textureProperty, rt);
                    foreach (var prop in project.hiddenProperties)
                        if (project.originalMaterial && project.originalMaterial.HasProperty(prop))
                            mpb.SetTexture(prop, InkLinkApply.LooksLikeNormal(project.originalMaterial, prop) ? FlatNormal : Texture2D.blackTexture);
                    if (tileRenderer == body) AddTiles(mpb, s);
                    body.SetPropertyBlock(mpb, s);
                }
                var sel = project.layers.Count > selectedLayer ? project.layers[selectedLayer] : null;
                sharedUv = sel != null && sel.limitToBodyPart ? baker.SharedUvFraction(sel) : 0;
                error = null;
                SceneView.RepaintAll();
            }
            catch (Exception e) { error = e.Message; }
        }

        // ---- live preview of the tattoo layer (temporary, never saved) ----
        GameObject previewGo; SkinnedMeshRenderer previewSmr; Mesh previewMesh;
        readonly List<Material> previewMats = new List<Material>();
        readonly List<Renderer> hiddenRealLayer = new List<Renderer>();

        void UpdateLayerPreview()
        {
            var mesh = baker.BuildOverlay(project.layers, out var used);
            if (!mesh) { DestroyLayerPreview(); return; }
            mesh.hideFlags = HideFlags.HideAndDontSave;
            if (!previewGo)
            {
                previewGo = new GameObject("InkLink preview") { hideFlags = HideFlags.HideAndDontSave };
                previewSmr = previewGo.AddComponent<SkinnedMeshRenderer>();
            }
            previewGo.transform.SetParent(body.transform.parent, false);
            previewGo.transform.localPosition = body.transform.localPosition;
            previewGo.transform.localRotation = body.transform.localRotation;
            previewGo.transform.localScale = body.transform.localScale;
            previewSmr.bones = body.bones; previewSmr.rootBone = body.rootBone; previewSmr.localBounds = body.localBounds;
            // swap the mesh first, then free the old one: destroying a mesh the renderer still uses
            // makes Unity stop drawing it ("does not match the expected mesh data size and vertex stride")
            var oldMesh = previewMesh;
            previewSmr.sharedMesh = null;
            previewSmr.sharedMesh = mesh;
            previewMesh = mesh;
            if (oldMesh) DestroyImmediate(oldMesh);
            for (int i = 0; i < mesh.blendShapeCount && i < body.sharedMesh.blendShapeCount; i++)
                previewSmr.SetBlendShapeWeight(i, body.GetBlendShapeWeight(i));
            var shader = Shader.Find("InkLink/Tattoo Layer");
            var extras = InkLinkApply.AddGlowPasses(mesh, used);
            int count = used.Count + extras.Count;
            while (previewMats.Count < count) previewMats.Add(new Material(shader) { hideFlags = HideFlags.HideAndDontSave });
            int n = project.layers.Count;
            for (int i = 0; i < used.Count; i++)
            {
                InkLinkApply.SetupLayerMaterial(previewMats[i], used[i]);
                InkLinkApply.SetOrder(previewMats[i], project.layers.IndexOf(used[i].Owner) + 1, n, InkLinkApply.QueueBelow(project, body));
            }
            for (int k = 0; k < extras.Count; k++)
            {
                InkLinkApply.SetupGlowPass(previewMats[used.Count + k], extras[k].layer, extras[k].glow);
                InkLinkApply.SetOrder(previewMats[used.Count + k], project.layers.IndexOf(extras[k].layer.Owner) + 1, n, InkLinkApply.QueueBelow(project, body));
            }
            previewGlowing = used.Any(u => u.glow && u.audioLink || u.animated && u.animFrames > 1) || extras.Any(e => e.glow.audioLink);   // = needs a running clock
            UpdatePreviewClock();
            previewSmr.sharedMaterials = previewMats.Take(count).ToArray();
            // the applied layer would double up with the preview: hide it while previewing
            var root = InkLinkApply.FindTattooRoot(body);
            if (root)
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    if (!r.forceRenderingOff) { r.forceRenderingOff = true; hiddenRealLayer.Add(r); }
        }

        // editor preview of AudioLink: drive a fake beat clock on the preview materials only
        bool previewGlowing;
        double lastClockRepaint;

        void UpdatePreviewClock()
        {
            float t = 1f + (float)(EditorApplication.timeSinceStartup % 10000.0);
            foreach (var m in previewMats) if (m) { m.SetFloat("_ALFake", t); m.SetFloat("_AnimClock", t); }
        }

        void PreviewTick()
        {
            if (!previewGlowing || !previewGo) return;
            double now = EditorApplication.timeSinceStartup;
            if (now - lastClockRepaint < 1.0 / 30) return;
            lastClockRepaint = now;
            UpdatePreviewClock();
            SceneView.RepaintAll();
        }

        void DestroyLayerPreview()
        {
            previewGlowing = false;
            if (previewGo) DestroyImmediate(previewGo);
            if (previewMesh) DestroyImmediate(previewMesh);
            foreach (var m in previewMats) if (m) DestroyImmediate(m);
            previewMats.Clear(); previewGo = null; previewSmr = null; previewMesh = null;
            foreach (var r in hiddenRealLayer) if (r) r.forceRenderingOff = false;
            hiddenRealLayer.Clear();
        }

        void ClearPreview()
        {
            DestroyLayerPreview();
            if (body && project)
                foreach (int s in InkLinkBaker.SlotsSharing(body, project.materialSlot))
                    body.SetPropertyBlock(new MaterialPropertyBlock(), s);
            ApplyTileBlocks();
            SceneView.RepaintAll();
        }

        void Apply()
        {
            try
            {
                ClearPreview();
                bool hid = shapeBackupRenderer;
                if (hid) RestoreClothShapes();
                string path;
                try { path = InkLinkApply.Apply(project, avatar, body, baker); }
                finally { if (hid) HideClothShapes(); }
                dirty = true;
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Texture2D>(path));
            }
            catch (Exception e) { EditorUtility.DisplayDialog("InkLink", e.Message, "OK"); }
        }

        void RestoreOriginal()
        {
            ClearPreview();
            InkLinkApply.Warnings.Clear();
            InkLinkApply.Restore(project, body);
            livePreview = false;
        }

        // ---------------------------------------------------------------- path shape
        bool drawingPath;
        static bool ShowPath
        {
            get => EditorPrefs.GetBool("InkLink.ShowPath", true);
            set => EditorPrefs.SetBool("InkLink.ShowPath", value);
        }

        void DrawPathTools(SerializedProperty el)
        {
            var l = project.layers[selectedLayer];
            int n = l.pathPoints?.Count ?? 0;
            float len = baker != null && n >= 2 ? baker.PathFor(l).Length : 0;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField($"Path: {n} points" + (len > 0 ? $"  ·  {len * 100f:0} cm long" : ""), EditorStyles.boldLabel);
                var old = GUI.backgroundColor;
                if (drawingPath) GUI.backgroundColor = new Color(0.3f, 1f, 0.45f);
                if (GUILayout.Button(drawingPath ? "✔ Done drawing" : "✏ Draw the path on the body", GUILayout.Height(26)))
                {
                    drawingPath = !drawingPath;
                    if (drawingPath && !livePreview) EditorUtility.DisplayDialog("InkLink", "Turn on \"Live preview on the avatar\" to draw the path.", "OK");
                    SceneView.RepaintAll();
                }
                GUI.backgroundColor = old;
                bool show = EditorGUILayout.ToggleLeft("Show the path in the Scene view (green lines + points)", ShowPath);
                if (show != ShowPath) { ShowPath = show; SceneView.RepaintAll(); }
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(n == 0))
                    {
                        if (GUILayout.Button("Remove last point")) EditPath(p => p.RemoveAt(p.Count - 1));
                        if (GUILayout.Button("Reverse")) EditPath(p => p.Reverse());
                        if (GUILayout.Button("Clear") && EditorUtility.DisplayDialog("InkLink", "Remove all points of this path?", "Clear", "Cancel")) EditPath(p => p.Clear());
                    }
                }
                EditorGUILayout.LabelField(drawingPath
                    ? "Click on the body in the Scene view, from the START (tail / bottom of the image) to the END (head / top). Every 10-20 cm is enough; go round a leg with 3-4 points per turn. Drag a point to move it, Ctrl+click deletes it, Backspace removes the last one, Esc / Enter = done, Ctrl+Z = undo."
                    : "The image runs along the path: its bottom at point 1, its top at the last point. With Repeat, use a short seamless piece (e.g. snake scales) - put the head on as its own tattoo at the end.",
                    EditorStyles.wordWrappedMiniLabel);
                if (n < 2) EditorGUILayout.HelpBox("Add at least 2 points.", MessageType.Info);
            }
        }

        void EditPath(Action<List<Vector3>> change)
        {
            so.ApplyModifiedProperties();
            Undo.RecordObject(project, "InkLink path");
            var l = project.layers[selectedLayer];
            l.pathPoints ??= new List<Vector3>();
            change(l.pathPoints);
            EditorUtility.SetDirty(project);
            so.Update();
            dirty = true;
            Repaint(); SceneView.RepaintAll();
        }

        void PathSceneGUI(InkLayer l)
        {
            if (!ShowPath && !drawingPath) return;   // hidden (drawing always shows it)
            var e = Event.current;
            var pts = baker.PathWorldPoints(l);
            // the curve on the skin
            var c = baker.PathFor(l);
            if (c.pos != null && c.pos.Length > 1)
            {
                Handles.color = new Color(0.2f, 1f, 0.4f, 0.9f);
                Handles.DrawAAPolyLine(4f, c.pos);
                // width guides
                float hw = l.WidthMeters * 0.5f;
                var left = new Vector3[c.pos.Length]; var right = new Vector3[c.pos.Length];
                for (int i = 0; i < c.pos.Length; i++) { left[i] = c.pos[i] - c.side[i] * hw; right[i] = c.pos[i] + c.side[i] * hw; }
                Handles.color = new Color(0.2f, 1f, 0.4f, 0.35f);
                Handles.DrawAAPolyLine(2f, left); Handles.DrawAAPolyLine(2f, right);
            }
            else if (pts.Count == 2) { Handles.color = Color.green; Handles.DrawLine(pts[0], pts[1], 2f); }

            // points: drag to move (snaps back onto the skin), ctrl+click to delete
            for (int i = 0; i < pts.Count; i++)
            {
                float size = HandleUtility.GetHandleSize(pts[i]) * 0.06f;
                Handles.color = i == 0 ? new Color(1f, 0.5f, 0.1f) : i == pts.Count - 1 ? new Color(1f, 0.2f, 0.8f) : Color.white;
                if (e.control && e.type == EventType.MouseDown && e.button == 0 &&
                    HandleUtility.DistanceToCircle(pts[i], size) < 4f)
                {
                    int k = i; EditPath(p => p.RemoveAt(k)); e.Use(); return;
                }
                EditorGUI.BeginChangeCheck();
                var np = Handles.FreeMoveHandle(pts[i], size, Vector3.zero, Handles.SphereHandleCap);
                if (EditorGUI.EndChangeCheck())
                {
                    var ray = HandleUtility.GUIPointToWorldRay(HandleUtility.WorldToGUIPoint(np));
                    if (baker.RaycastBody(ray, out var hit)) { int k = i; var local = avatar.transform.InverseTransformPoint(hit - baker.PathOffset(l)); EditPath(p => p[k] = local); }
                }
                Handles.Label(pts[i] + Vector3.up * size * 2f, i == 0 ? "start" : i == pts.Count - 1 ? $"{i + 1} end" : (i + 1).ToString());
            }

            if (!drawingPath) return;
            // keyboard while drawing: Esc / Enter = done, Backspace = remove the last point
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.Escape || e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                { drawingPath = false; Repaint(); SceneView.RepaintAll(); e.Use(); return; }
                if (e.keyCode == KeyCode.Backspace && pts.Count > 0) { EditPath(p => p.RemoveAt(p.Count - 1)); e.Use(); return; }
            }
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(id);
            if (e.type == EventType.MouseDown && e.button == 0 && !e.alt && !e.control && HandleUtility.nearestControl == id)
            {
                var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
                if (baker.RaycastBody(ray, out var hit))
                {
                    var local = avatar.transform.InverseTransformPoint(hit - baker.PathOffset(l));
                    EditPath(p => p.Add(local));
                }
                e.Use();
            }
        }

        // ---------------------------------------------------------------- presets
        const string PresetFolder = "Assets/InkLink/Presets";

        void DrawPresetButtons(int count)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(count == 0))
                    if (GUILayout.Button(new GUIContent("💾 Save as preset", "Save this tattoo (or all of them) with every setting, to put on another avatar in one click.")))
                    {
                        var m = new GenericMenu();
                        m.AddItem(new GUIContent("This tattoo"), false, () => SavePreset(new List<int> { selectedLayer }));
                        m.AddItem(new GUIContent($"All tattoos ({count})"), false, () => SavePreset(Enumerable.Range(0, project.layers.Count).ToList()));
                        m.ShowAsContext();
                    }
                if (GUILayout.Button(new GUIContent("📂 Add from preset", "Add tattoos from a saved preset (from any avatar).")))
                {
                    var m = new GenericMenu();
                    var guids = AssetDatabase.FindAssets("t:InkLinkPreset");
                    foreach (var g in guids)
                    {
                        var path = AssetDatabase.GUIDToAssetPath(g);
                        var p = AssetDatabase.LoadAssetAtPath<InkLinkPreset>(path);
                        if (!p) continue;
                        string label = path.StartsWith(PresetFolder + "/") ? path.Substring(PresetFolder.Length + 1) : path;
                        label = label.Replace(".asset", "") + $"  ({p.layers.Count})";
                        m.AddItem(new GUIContent(label.Replace("/", "∕")), false, () => AddFromPreset(p));
                    }
                    if (guids.Length == 0) m.AddDisabledItem(new GUIContent("No presets yet - save one first"));
                    m.AddSeparator("");
                    m.AddItem(new GUIContent("Share a preset (.unitypackage)..."), false, ExportPreset);
                    m.ShowAsContext();
                }
            }
        }

        void SavePreset(List<int> which)
        {
            so.ApplyModifiedProperties();
            if (!AssetDatabase.IsValidFolder("Assets/InkLink")) AssetDatabase.CreateFolder("Assets", "InkLink");
            if (!AssetDatabase.IsValidFolder(PresetFolder)) AssetDatabase.CreateFolder("Assets/InkLink", "Presets");
            string suggested = which.Count == 1 ? project.layers[which[0]].name : (avatar ? avatar.name : "My") + " tattoos";
            foreach (var ch in System.IO.Path.GetInvalidFileNameChars()) suggested = suggested.Replace(ch, '_');
            var path = EditorUtility.SaveFilePanelInProject("Save InkLink preset", suggested, "asset", "Where to save the preset", PresetFolder);
            if (string.IsNullOrEmpty(path)) return;
            var preset = AssetDatabase.LoadAssetAtPath<InkLinkPreset>(path);
            bool isNew = !preset;
            if (isNew) preset = CreateInstance<InkLinkPreset>();
            preset.layers = which.Where(i => i >= 0 && i < project.layers.Count).Select(i => project.layers[i].Clone()).ToList();
            preset.note = $"Saved from {(avatar ? avatar.name : "an avatar")} on {DateTime.Now:yyyy-MM-dd}.";
            if (isNew) AssetDatabase.CreateAsset(preset, path); else EditorUtility.SetDirty(preset);
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(preset);
            ShowNotification(new GUIContent($"Preset saved ({preset.layers.Count})"));
        }

        void AddFromPreset(InkLinkPreset p)
        {
            if (!p || p.layers.Count == 0) return;
            so.ApplyModifiedProperties();
            Undo.RecordObject(project, "InkLink add from preset");
            bool path = false;
            foreach (var l in p.layers)
            {
                if (l == null) continue;
                var c = l.Clone();
                if (avatar && !avatar.GetBoneTransform(c.bone)) c.bone = HumanBodyBones.Chest;   // that body part doesn't exist here
                path |= c.mode == InkShape.Path;
                project.layers.Add(c);
            }
            selectedLayer = project.layers.Count - 1;
            EditorUtility.SetDirty(project);
            so.Update();
            dirty = true;
            Repaint(); SceneView.RepaintAll();
            if (path) EditorUtility.DisplayDialog("InkLink", "The preset has a Path tattoo. Its points were clicked on another avatar: check the path in the Scene view and drag the points onto this body if needed.", "OK");
            ShowNotification(new GUIContent($"Added {p.layers.Count} from preset"));
        }

        static void ExportPreset()
        {
            var start = AssetDatabase.IsValidFolder(PresetFolder) ? System.IO.Path.GetFullPath(PresetFolder) : Application.dataPath;
            var file = EditorUtility.OpenFilePanel("Preset to share", start, "asset");
            if (string.IsNullOrEmpty(file)) return;
            file = file.Replace('\\', '/');
            string root = Application.dataPath.Replace('\\', '/');
            if (!file.StartsWith(root)) { EditorUtility.DisplayDialog("InkLink", "Pick a preset inside this project's Assets folder.", "OK"); return; }
            string asset = "Assets" + file.Substring(root.Length);
            if (!AssetDatabase.LoadAssetAtPath<InkLinkPreset>(asset)) { EditorUtility.DisplayDialog("InkLink", "That file is not an InkLink preset.", "OK"); return; }
            var outFile = EditorUtility.SaveFilePanel("Save .unitypackage", Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                System.IO.Path.GetFileNameWithoutExtension(asset) + " (InkLink preset)", "unitypackage");
            if (string.IsNullOrEmpty(outFile)) return;
            // the preset + its images, nothing else (no scripts: the other person has InkLink already)
            var deps = AssetDatabase.GetDependencies(asset, true).Where(d => !d.EndsWith(".cs") && !d.StartsWith("Packages/")).ToArray();
            AssetDatabase.ExportPackage(deps, outFile, ExportPackageOptions.Default);
            EditorUtility.RevealInFinder(outFile);
        }

        // ---------------------------------------------------------------- camera jumps
        void DrawViewButtons()
        {
            if (!avatar || !body) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("View", "Turns the Scene view camera around the avatar."), GUILayout.Width(40));
                var t = avatar.transform;
                if (GUILayout.Button(new GUIContent("Front", "Look at the avatar's front."), EditorStyles.miniButtonLeft)) ViewFrom(t.forward);
                if (GUILayout.Button(new GUIContent("Back", "Look at the avatar's back."), EditorStyles.miniButtonMid)) ViewFrom(-t.forward);
                if (GUILayout.Button(new GUIContent("Left", "Look at the avatar's left side."), EditorStyles.miniButtonMid)) ViewFrom(-t.right);
                if (GUILayout.Button(new GUIContent("Right", "Look at the avatar's right side."), EditorStyles.miniButtonMid)) ViewFrom(t.right);
                using (new EditorGUI.DisabledScope(!project || project.layers.Count == 0))
                    if (GUILayout.Button(new GUIContent("🎯 Tattoo", "Jump to the selected tattoo, close up and facing it."), EditorStyles.miniButtonRight)) ViewTattoo();
            }
        }

        /// <summary>Camera on the given side of the avatar (world direction from the avatar to the camera), whole body in view.</summary>
        void ViewFrom(Vector3 side)
        {
            var sv = SceneView.lastActiveSceneView;
            if (!sv) return;
            var b = body.bounds;
            sv.LookAt(b.center, Quaternion.LookRotation(-side, avatar.transform.up), Mathf.Max(b.size.y, 0.5f) * 0.6f, sv.orthographic);
        }

        void ViewTattoo()
        {
            var sv = SceneView.lastActiveSceneView;
            if (!sv || !project || project.layers.Count == 0) return;
            var l = project.layers[Mathf.Clamp(selectedLayer, 0, project.layers.Count - 1)];
            Vector3 pos, nrm; float size;
            if (l.mode == InkShape.Path)
            {
                if (l.pathPoints == null || l.pathPoints.Count == 0) { ViewFrom(avatar.transform.forward); return; }
                var pts = l.pathPoints.Select(p => avatar.transform.TransformPoint(p)).ToList();
                var bb = new Bounds(pts[0], Vector3.zero);
                foreach (var p in pts) bb.Encapsulate(p);
                pos = bb.center;
                // face the side of the body the path is on (from the body's centre line out to the path)
                var c = body.bounds.center; var o = pos - c; o.y = 0;
                nrm = o.sqrMagnitude > 1e-6f ? o.normalized : avatar.transform.forward;
                size = Mathf.Max(bb.size.magnitude * 0.6f, 0.15f);
            }
            else
            {
                if (baker == null || !avatar.GetBoneTransform(l.bone)) { ViewFrom(avatar.transform.forward); return; }
                var f = baker.GetFrame(l.bone);
                float r = baker.Radius(l, f);
                TattooCentre(l, f, r, out pos, out nrm);
                size = Mathf.Max(Mathf.Max(l.WidthMeters, l.HeightMeters) * 1.2f, 0.08f);
            }
            sv.LookAt(pos, Quaternion.LookRotation(-nrm, avatar.transform.up), size, sv.orthographic);
        }

        // ---------------------------------------------------------------- scene view helpers
        void OnSceneGUI(SceneView sv)
        {
            if (baker == null || !project || project.layers.Count == 0) return;
            var l = project.layers[Mathf.Clamp(selectedLayer, 0, project.layers.Count - 1)];
            if (l.mode == InkShape.Path) { PathSceneGUI(l); return; }
            if (!avatar.GetBoneTransform(l.bone)) return;
            var f = baker.GetFrame(l.bone);
            float r = baker.Radius(l, f);
            var up = f.axis * f.upSign;
            var center = f.origin + f.axis * (l.along * f.length);
            float a = l.around * Mathf.Deg2Rad;
            var dir = Mathf.Cos(a) * f.fwd + Mathf.Sin(a) * f.side;
            Handles.color = new Color(0.2f, 1f, 0.4f, 0.9f);
            Handles.DrawLine(f.origin, f.origin + f.axis * f.length, 2f);
            Handles.DrawWireDisc(center, up, r);
            if (!SceneHandles)
            {
                Handles.DrawLine(center, center + dir * r * 1.6f, 3f);
                Handles.Label(center + dir * r * 1.7f, l.name);
                return;
            }
            TattooHandles(l, f, r);
        }

        // ---------------------------------------------------------------- drag / rotate / resize in the Scene view
        static bool SceneHandles
        {
            get => EditorPrefs.GetBool("InkLink.SceneHandles", true);
            set => EditorPrefs.SetBool("InkLink.SceneHandles", value);
        }

        void EditLayer(string undoName, Action<InkLayer> change)
        {
            so.ApplyModifiedProperties();
            Undo.RecordObject(project, undoName);
            change(project.layers[selectedLayer]);
            EditorUtility.SetDirty(project);
            so.Update();
            dirty = true;
            Repaint(); SceneView.RepaintAll();
        }

        /// <summary>Where the tattoo's centre sits on the skin (incl. the left/right and up/down shifts), and which way the skin faces there.</summary>
        bool TattooCentre(InkLayer l, InkLinkBaker.Frame f, float r, out Vector3 pos, out Vector3 nrm)
        {
            var upU = f.axis * f.upSign;
            float ang = l.around * Mathf.Deg2Rad - (l.sidewaysCm / 100f) / Mathf.Max(r, 0.01f);   // image right = towards smaller angles
            var d = Mathf.Cos(ang) * f.fwd + Mathf.Sin(ang) * f.side;
            var onAxis = f.origin + f.axis * (l.along * f.length) + upU * (l.upDownCm / 100f);
            float reach = r * 4f + 0.3f;
            if (baker.RaycastBody(new Ray(onAxis + d * reach, -d), out pos)) { nrm = d; return true; }
            pos = onAxis + d * r; nrm = d;
            return false;
        }

        static float AlongOf(Vector3 p, InkLinkBaker.Frame f) => Vector3.Dot(p - f.origin, f.axis) / Mathf.Max(f.length, 1e-4f);
        static float AroundOf(Vector3 p, InkLinkBaker.Frame f)
        {
            var q = p - f.origin;
            return Mathf.Atan2(Vector3.Dot(q, f.side), Vector3.Dot(q, f.fwd)) * Mathf.Rad2Deg;
        }

        void TattooHandles(InkLayer l, InkLinkBaker.Frame f, float r)
        {
            TattooCentre(l, f, r, out var c, out var n);
            var upU = f.axis * f.upSign;
            float a = l.around * Mathf.Deg2Rad;
            var t = -Mathf.Sin(a) * f.fwd + Mathf.Cos(a) * f.side;
            float rs = Mathf.Sin(l.rotation * Mathf.Deg2Rad), rc = Mathf.Cos(l.rotation * Mathf.Deg2Rad);
            var right = (rc * -t + rs * upU).normalized;          // the image's right, as the viewer sees it
            var imgUp = (-rs * -t + rc * upU).normalized;
            float W = l.WidthMeters, H = l.HeightMeters;
            var lift = n * 0.004f;
            var hw = right * W * 0.5f; var hh = imgUp * H * 0.5f;
            var rect = new[] { c - hw - hh + lift, c + hw - hh + lift, c + hw + hh + lift, c - hw + hh + lift };
            Handles.DrawSolidRectangleWithOutline(rect, Color.clear, new Color(0.2f, 1f, 0.4f, 0.9f));   // no fill: it would tint the tattoo
            Handles.DrawLine(c + lift, c + hh * 1.15f + lift, 2f);   // "up" of the image
            Handles.Label(c + hh * 1.25f + lift, l.name);

            // 1) move: drag the ball over the skin
            float size = HandleUtility.GetHandleSize(c);
            Handles.color = Color.white;
            EditorGUI.BeginChangeCheck();
            var np = Handles.FreeMoveHandle(c + lift, size * 0.07f, Vector3.zero, Handles.SphereHandleCap);
            if (EditorGUI.EndChangeCheck())
            {
                var ray = HandleUtility.GUIPointToWorldRay(HandleUtility.WorldToGUIPoint(np));
                if (baker.RaycastBody(ray, out var hit))
                {
                    float dAlong = AlongOf(hit, f) - AlongOf(c, f);
                    float dAround = Mathf.DeltaAngle(AroundOf(c, f), AroundOf(hit, f));
                    EditLayer("InkLink move tattoo", x =>
                    {
                        x.along = Mathf.Clamp(x.along + dAlong, -0.5f, 1.5f);
                        x.around = Mathf.DeltaAngle(0f, x.around + dAround);
                    });
                }
            }

            // 2) rotate: the ring round the tattoo
            float ringR = Mathf.Max(W, H) * 0.6f + size * 0.05f;
            Handles.color = new Color(1f, 0.75f, 0.2f, 0.9f);
            EditorGUI.BeginChangeCheck();
            var q = Handles.Disc(Quaternion.LookRotation(n, imgUp), c + lift, n, ringR, false, 0f);
            if (EditorGUI.EndChangeCheck())
            {
                var newUp = q * Vector3.up;
                float delta = Vector3.SignedAngle(imgUp, newUp, n) * Mathf.Sign(Vector3.SignedAngle(right, imgUp, n));
                if (Mathf.Abs(delta) > 0.01f)
                    EditLayer("InkLink rotate tattoo", x => x.rotation = Mathf.DeltaAngle(0f, x.rotation + delta));
            }

            // 3) resize: the square at the top-right corner
            Handles.color = new Color(0.3f, 0.8f, 1f, 0.95f);
            var corner = rect[2];
            EditorGUI.BeginChangeCheck();
            var nc = Handles.FreeMoveHandle(corner, size * 0.05f, Vector3.zero, Handles.CubeHandleCap);
            if (EditorGUI.EndChangeCheck())
            {
                // project onto the tattoo's plane and compare the distance from the centre
                var plane = new Plane(n, c + lift);
                var ray = HandleUtility.GUIPointToWorldRay(HandleUtility.WorldToGUIPoint(nc));
                if (plane.Raycast(ray, out float enter))
                {
                    float before = (corner - (c + lift)).magnitude, after = (ray.GetPoint(enter) - (c + lift)).magnitude;
                    if (before > 1e-4f)
                    {
                        float k = after / before;
                        EditLayer("InkLink resize tattoo", x => x.scale = Mathf.Clamp(x.scale * k, 0.1f, 25f));
                    }
                }
            }
        }
    }
}
