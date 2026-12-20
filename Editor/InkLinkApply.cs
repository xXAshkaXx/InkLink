using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace InkLink
{
    /// <summary>Writes the baked texture + a material copy into Assets/InkLink/&lt;avatar&gt;/ and puts it on the avatar.</summary>
    public static class InkLinkApply
    {
        public static string OutputFolder(Animator avatar)
        {
            string safe = string.Concat(avatar.name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
            if (safe.Length == 0) safe = "Avatar";
            string dir = $"Assets/InkLink/{safe}";
            if (!AssetDatabase.IsValidFolder("Assets/InkLink")) AssetDatabase.CreateFolder("Assets", "InkLink");
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/InkLink", safe);
            return dir;
        }

        public static Texture BaseTexture(InkLinkProject project) =>
            project.originalMaterial ? project.originalMaterial.GetTexture(project.textureProperty) : null;

        /// <summary>Problems of the last Apply that the user should see in the InkLink window (not only in the console).</summary>
        public static readonly List<string> Warnings = new List<string>();

        /// <summary>Bakes, saves and assigns. Returns the texture asset path. Original files are never modified.</summary>
        public static string Apply(InkLinkProject project, Animator avatar, SkinnedMeshRenderer body, InkLinkBaker baker)
        {
            Warnings.Clear();
            var baseTex = BaseTexture(project) as Texture2D;
            if (!baseTex) throw new System.InvalidOperationException("The skin texture slot of the original material is empty.");

            // tattoo layer mode: the skin only gets the skin-layer changes, the ink goes on the overlay mesh
            baker.Bake(baseTex, project.tattooLayer ? new List<InkLayer>() : project.layers, project.outputSize);
            var tex = baker.ReadResult();
            string dir = OutputFolder(avatar);
            string texPath = project.outputTexture ? AssetDatabase.GetAssetPath(project.outputTexture)
                                                   : AssetDatabase.GenerateUniqueAssetPath($"{dir}/{baseTex.name} InkLink.png");
            File.WriteAllBytes(texPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
            CopyImportSettings(baseTex, texPath, tex_w: project.outputSize, hq: project.highQuality);
            var outTex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

            var outMat = project.outputMaterial;
            if (!outMat)
            {
                outMat = new Material(project.originalMaterial) { name = project.originalMaterial.name + " InkLink" };
                AssetDatabase.CreateAsset(outMat, AssetDatabase.GenerateUniqueAssetPath($"{dir}/{outMat.name}.mat"));
            }
            outMat.SetTexture(project.textureProperty, outTex);
            // re-sync the switched-off skin layers from the original every time (so un-hiding brings them back)
            foreach (var prop in project.originalMaterial.GetTexturePropertyNames())
            {
                if (prop == project.textureProperty || !outMat.HasProperty(prop)) continue;
                outMat.SetTexture(prop, project.hiddenProperties.Contains(prop) ? OffTexture(project.originalMaterial, prop) : project.originalMaterial.GetTexture(prop));
            }
            EditorUtility.SetDirty(outMat);

            Undo.RecordObject(project, "InkLink apply");
            project.outputTexture = outTex;
            project.outputMaterial = outMat;
            EditorUtility.SetDirty(project);
            AssetDatabase.SaveAssets();

            Undo.RecordObject(body, "InkLink apply");
            var mats = body.sharedMaterials;
            foreach (int s in baker.slots) mats[s] = outMat;
            body.sharedMaterials = mats;
            if (project.tattooLayer) BuildTattooLayer(project, avatar, body, baker, dir, baseTex);
            else RemoveTattooLayer(body, project);
            project.handledState = project.StateHash(); project.applied = true;
            EditorUtility.SetDirty(project); AssetDatabase.SaveAssetIfDirty(project);
            Debug.Log($"[InkLink] Applied {project.layers.Count(l => l.enabled && l.image)} tattoo(s) → {texPath}");
            return texPath;
        }

        // The package's own textures, found by GUID (from their .meta files) so InkLink also works when it was
        // imported into Assets/ (e.g. from a .unitypackage) instead of Packages/. The path and a name search are fallbacks.
        const string OffGuid = "1131bdb65f3b459aa5351d25614dcf68", FlatNormalGuid = "770b59ce2c6e4a94a4f71363a2d7e049";
        const string TexDir = "Packages/dev.inklink.tattoo/Textures/";

        static Texture2D PackageTexture(string guid, string file)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var t = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!t) t = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + file);
            if (!t)
                foreach (var g in AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(file) + " t:Texture2D"))
                {
                    var p = AssetDatabase.GUIDToAssetPath(g);
                    if (Path.GetFileName(p) == file) { t = AssetDatabase.LoadAssetAtPath<Texture2D>(p); if (t) break; }
                }
            return t;
        }

        /// <summary>
        /// What a switched-off skin layer gets: black (masks, decals, matcaps = "nothing here") or a flat normal.
        /// Never empty: shaders like Poiyomi treat an empty mask as WHITE, which spreads the masked effect over the whole skin.
        /// </summary>
        static Texture OffTexture(Material m, string prop)
        {
            bool normal = LooksLikeNormal(m, prop);
            var t = normal ? PackageTexture(FlatNormalGuid, "InkLink Flat Normal.png") : PackageTexture(OffGuid, "InkLink Off.png");
            if (!t) Debug.LogWarning($"[InkLink] InkLink's own textures are missing - '{prop}' is left empty (reinstall InkLink).");
            return t;
        }

        /// <summary>Extra texture layers on the skin material that could hide or clash with new tattoos.</summary>
        public static string[] SkinLayers(Material m, string mainProp) =>
            m ? m.GetTexturePropertyNames().Where(p => p != mainProp && m.GetTexture(p) is Texture2D).ToArray() : new string[0];

        public static bool LooksLikeNormal(Material m, string prop)
        {
            if (prop.IndexOf("normal", System.StringComparison.OrdinalIgnoreCase) >= 0 || prop.IndexOf("bump", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            var imp = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(m.GetTexture(prop))) as TextureImporter;
            return imp && imp.textureType == TextureImporterType.NormalMap;
        }

        /// <summary>Old tattoo layers are switched off by default: a new project starts from clean skin.</summary>
        public static void InitHiddenProperties(InkLinkProject p)
        {
            if (p.hiddenPropertiesInitialized || !p.originalMaterial) return;
            p.hiddenProperties = SkinLayers(p.originalMaterial, p.textureProperty)
                .Where(prop => p.originalMaterial.GetTexture(prop).name.IndexOf("tattoo", System.StringComparison.OrdinalIgnoreCase) >= 0
                            || prop.IndexOf("tattoo", System.StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            p.hiddenPropertiesInitialized = true;
            EditorUtility.SetDirty(p);
        }

        /// <summary>Puts the original material back on every slot that InkLink changed.</summary>
        public const string LayerObjectName = "InkLink Tattoos";

        /// <summary>The "InkLink Tattoos" object next to the body (one child per tattoo), or null.</summary>
        public static Transform FindTattooRoot(SkinnedMeshRenderer body)
        {
            var parent = body ? body.transform.parent : null;
            return parent ? parent.Find(LayerObjectName) : null;
        }

        /// <summary>
        /// Takes InkLink's tattoo objects off. Objects someone else put under "InkLink Tattoos" (own copies, colour
        /// variants made by hand...) are left alone; the root object only goes when nothing else is left in it.
        /// </summary>
        public static void RemoveTattooLayer(SkinnedMeshRenderer body, InkLinkProject project = null)
        {
            var root = FindTattooRoot(body);
            if (!root) return;
            RemoveOwnComponents(root);
            var own = OwnNames(project);
            foreach (Transform c in root.Cast<Transform>().ToList())
                if (own == null || own.Contains(c.name)) Undo.DestroyObjectImmediate(c.gameObject);
            if (root.childCount == 0 && root.GetComponents<Component>().Length <= 1) Undo.DestroyObjectImmediate(root.gameObject);
            if (project) { project.overlayObjectNames.Clear(); EditorUtility.SetDirty(project); }
        }

        /// <summary>Names of the objects InkLink made (null = unknown: treat everything as InkLink's, like before 0.9.2).</summary>
        static HashSet<string> OwnNames(InkLinkProject project)
        {
            if (!project) return null;
            var own = new HashSet<string>(project.overlayObjectNames ?? new List<string>());
            // projects applied before 0.9.2 don't have the list: the tattoos' own names (and "name (n)" duplicates)
            int i = 0;
            foreach (var l in project.layers)
            {
                i++;
                if (l == null) continue;
                own.Add(SafeName(l.name)); own.Add($"{SafeName(l.name)} ({i})");
            }
            return own;
        }

        /// <summary>The menu toggles and the blendshape link InkLink put on the root (VRCFury components): rebuilt on every Apply.</summary>
        static void RemoveOwnComponents(Transform root)
        {
            foreach (var c in root.GetComponents<Component>())
                if (c && c.GetType().FullName == "VF.Model.VRCFury") Undo.DestroyObjectImmediate(c);
        }

        /// <summary>Tattoo-layer material settings for one tattoo (shared by Apply and the live preview).</summary>
        public static void SetupLayerMaterial(Material m, InkLayer l)
        {
            m.SetTexture("_Decal", l.image);
            // the cover zone belongs to the tattoo's own image (not to the tail/head pieces of a Path tattoo)
            var cover = l.coverMask && l.Owner.image == l.image ? l.coverMask : null;
            m.SetTexture("_CoverMask", cover ? cover : Texture2D.blackTexture);
            SetAnimation(m, l);
            m.SetColor("_Tint", l.tint);
            m.SetFloat("_Opacity", l.opacity);
            m.SetFloat("_Brightness", l.brightness);
            m.SetFloat("_EdgeFade", l.edgeFade / 100f);
            m.SetFloat("_FlipX", l.mirror ? 1 : 0);
            m.SetFloat("_RepeatY", l.mode == InkShape.Path && l.pathRepeat ? (l.pathTiles > 0 ? l.pathTiles : 100000f) : 0f);
            m.SetFloat("_InkOff", 0);
            SetGlow(m, GlowEffect.FromLayer(l));
        }

        /// <summary>Animated tattoo (grid of frames). Not animated = one frame filling the image.</summary>
        public static void SetAnimation(Material m, InkLayer l)
        {
            bool on = l.animated && l.animFrames > 1;
            m.SetFloat("_AnimCols", on ? Mathf.Max(1, l.animCols) : 1);
            m.SetFloat("_AnimRows", on ? Mathf.Max(1, l.animRows) : 1);
            m.SetFloat("_AnimFrames", on ? l.animFrames : 1);
            m.SetFloat("_AnimFps", Mathf.Max(0.1f, l.animFps));
            m.SetFloat("_AnimMode", (int)l.animMode);
            m.SetFloat("_AnimPause", l.animPause);
        }

        /// <summary>
        /// Overlapping tattoos: later in the list = on top (covers the ones below). order is 1-based.
        /// The top one is drawn first and marks its ink in the stencil buffer; the ones below skip those pixels.
        /// </summary>
        public static void SetOrder(Material m, int order, int count, int above = 2000)
        {
            order = Mathf.Clamp(order, 1, 255);
            count = Mathf.Clamp(count, 1, 255);
            m.SetFloat("_Order", order);
            // after the skin it lies on (top tattoo first): a face/skin material drawn later would paint over the ink
            int start = Mathf.Max(2020, above + 1);
            start = Mathf.Min(start, 2499 - count);   // stay before transparent things (hair, glass...)
            m.renderQueue = start + count - order;
        }

        /// <summary>The highest render queue of the (opaque / cutout) materials the tattoos lie on.</summary>
        public static int QueueBelow(InkLinkProject project, SkinnedMeshRenderer body)
        {
            int q = 2000;
            if (!body || !project) return q;
            var mats = body.sharedMaterials;
            foreach (int s in new[] { project.materialSlot }.Concat(project.extraSlots ?? new List<int>()))
                if (s >= 0 && s < mats.Length && mats[s] && mats[s].renderQueue < 2500) q = Mathf.Max(q, mats[s].renderQueue);
            if (project.originalMaterial && project.originalMaterial.renderQueue < 2500) q = Mathf.Max(q, project.originalMaterial.renderQueue);
            return q;
        }

        /// <summary>An extra glow effect: the same tattoo drawn again, glow only (no second layer of ink).</summary>
        public static void SetupGlowPass(Material m, InkLayer l, GlowEffect g)
        {
            SetupLayerMaterial(m, l);
            SetGlow(m, g);
            m.SetFloat("_InkOff", 1);
        }

        static void SetGlow(Material m, GlowEffect g)
        {
            m.SetFloat("_Glow", g.glow ? 1 : 0);
            m.SetFloat("_GlowArea", (int)g.glowArea);
            var keys = g.glowPickedColours ?? new List<Color>();
            m.SetFloat("_GlowKeyCount", Mathf.Min(keys.Count, MaxGlowColours));
            for (int i = 0; i < MaxGlowColours; i++) m.SetColor("_GlowKey" + i, i < keys.Count ? keys[i] : Color.black);
            m.SetFloat("_GlowTol", g.glowTolerance);
            m.SetTexture("_GlowMask", g.glowMask ? g.glowMask : Texture2D.whiteTexture);
            m.SetFloat("_GlowColorMode", (int)g.glowColourMode);
            m.SetColor("_GlowColor", g.glowColour);
            m.SetFloat("_GlowStrength", g.glowStrength);
            m.SetFloat("_GlowBase", g.glowBase);
            m.SetFloat("_AL", g.audioLink ? 1 : 0);
            m.SetFloat("_ALBand", (int)g.audioBand);
            m.SetFloat("_ALMode", (int)g.audioMotion);
            m.SetFloat("_ALMusic", g.ignoreMusic ? 0 : 1);
            m.SetFloat("_ALSpeed", g.audioSpeed > 0 ? g.audioSpeed : 1);   // 0 = saved before the Speed setting existed
            m.SetFloat("_ALGain", g.audioGain > 0 ? g.audioGain : 1);
            m.SetFloat("_ALChrono", (int)g.chrono);
            m.SetFloat("_ALFake", 0);
        }

        /// <summary>
        /// Extra glow effects: each one re-draws its tattoo's triangles as one more sub-mesh (glow only).
        /// Returns the extra sub-meshes in order, after the tattoos' own ones.
        /// </summary>
        public static List<(InkLayer layer, GlowEffect glow)> AddGlowPasses(Mesh m, List<InkLayer> used)
        {
            var extras = new List<(InkLayer, GlowEffect)>();
            var tris = new List<int[]>();
            int baseCount = m.subMeshCount;
            for (int i = 0; i < baseCount && i < used.Count; i++)
            {
                var l = used[i];
                if (!l.glow || l.moreGlows == null) continue;
                foreach (var g in l.moreGlows)
                    if (g != null && g.glow) { extras.Add((l, g)); tris.Add(m.GetTriangles(i)); }
            }
            if (extras.Count == 0) return extras;
            m.subMeshCount = baseCount + extras.Count;
            for (int k = 0; k < tris.Count; k++) m.SetTriangles(tris[k], baseCount + k);
            return extras;
        }

        /// <summary>True when VRCFury is installed, so InkLink can add in-game menu toggles.</summary>
        public static bool HasVRCFury
        {
            get
            {
#if INKLINK_VRCFURY
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>
        /// In-game menu (VRCFury): "Tattoos/&lt;name&gt;" shows/hides the tattoo (on by default, saved);
        /// glowing tattoos also get "Tattoos/&lt;name&gt; glow off".
        /// </summary>
        static void AddMenuToggles(GameObject root, GameObject target, SkinnedMeshRenderer smr, Animator avatar, InkLayer l, string name, string menuFolder, string assetFolder, bool glowOffToggle)
        {
#if INKLINK_VRCFURY
            string Path(string item) => string.IsNullOrWhiteSpace(menuFolder) ? item : menuFolder.Trim().TrimEnd('/') + "/" + item;
            var show = com.vrcfury.api.FuryComponents.CreateToggle(root);
            show.SetMenuPath(Path(name));
            show.GetActions().AddTurnOn(target);
            show.SetDefaultOn();
            show.SetSaved();
            if (l.glow && glowOffToggle)
            {
                var clip = new AnimationClip { name = name + " glow off" };
                var path = AnimationUtility.CalculateTransformPath(smr.transform, avatar.transform);
                clip.SetCurve(path, typeof(SkinnedMeshRenderer), "material._Glow", AnimationCurve.Constant(0, 0, 0));
                AssetDatabase.CreateAsset(clip, AssetDatabase.GenerateUniqueAssetPath($"{assetFolder}/{SafeName(name)} glow off.anim"));
                var glowOff = com.vrcfury.api.FuryComponents.CreateToggle(root);
                glowOff.SetMenuPath(Path(name + " glow off"));
                glowOff.GetActions().AddAnimationClip(clip);
                glowOff.SetSaved();
            }
#endif
        }

        /// <summary>
        /// The avatar's own toggles (socks, pants...) often animate body blendshapes (e.g. a "squish" under stockings).
        /// Those animations only target the body, so the tattoo layer would stay put and the moved skin would cover it.
        /// A VRCFury "Blendshape Link" makes every tattoo object follow all body blendshapes, animated ones included.
        /// VRCFury's model classes are internal, so this goes through reflection; without VRCFury it just does nothing.
        /// </summary>
        static void LinkBlendshapes(GameObject root, SkinnedMeshRenderer body, List<SkinnedMeshRenderer> skins)
        {
            if (skins.Count == 0 || !body) return;
            try
            {
                var asm = System.AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "VRCFury");
                var vfType = asm?.GetType("VF.Model.VRCFury");
                var linkType = asm?.GetType("VF.Model.Feature.BlendShapeLink");
                var skinType = asm?.GetType("VF.Model.Feature.BlendShapeLink+LinkSkin");
                if (asm == null) return;   // no VRCFury: nothing to link, not an error
                if (vfType == null || linkType == null || skinType == null)
                    throw new System.Exception("this VRCFury version has no Blendshape Link where InkLink expects it");
                const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var link = System.Activator.CreateInstance(linkType, true);
                var list = (System.Collections.IList)linkType.GetField("linkSkins", F).GetValue(link);
                foreach (var smr in skins)
                {
                    var ls = System.Activator.CreateInstance(skinType, true);
                    skinType.GetField("renderer", F).SetValue(ls, smr);
                    list.Add(ls);
                }
                linkType.GetField("baseObj", F).SetValue(link, body.name);
                linkType.GetField("includeAll", F).SetValue(link, true);
                // mark as up to date, or VRCFury's upgrade step would rebuild linkSkins from the old (empty) list
                int latest = (int)linkType.GetMethod("GetLatestVersion", F).Invoke(link, null);
                for (var t = linkType; t != null; t = t.BaseType)
                {
                    var vf = t.GetField("version", F);
                    if (vf != null) { vf.SetValue(link, latest); break; }
                }
                var comp = root.AddComponent(vfType);
                vfType.GetField("content", F).SetValue(comp, link);
                EditorUtility.SetDirty(comp);
            }
            catch (System.Exception e)
            {
                string msg = "Couldn't link the tattoo layer to the body's blendshapes (VRCFury Blendshape Link): " + e.Message +
                             ". Tattoos may not follow body shape changes from your outfit toggles (e.g. a squish under socks). " +
                             "Update InkLink, or report it on GitHub with your VRCFury version.";
                Warnings.Add(msg);
                Debug.LogWarning("InkLink: " + msg);
            }
        }

        /// <summary>How many picked glow colours the tattoo layer shader takes.</summary>
        public const int MaxGlowColours = 8;

        static string SafeName(string n)
        {
            if (string.IsNullOrWhiteSpace(n)) n = "Tattoo";
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n.Trim();
        }

        /// <summary>
        /// "InkLink Tattoos" object with one child per tattoo, named like the tattoo in InkLink - each can be switched on/off.
        /// Meshes and materials go to Assets/InkLink/&lt;avatar&gt;/Tattoo layer/ and are rebuilt on every Apply.
        /// </summary>
        static void BuildTattooLayer(InkLinkProject project, Animator avatar, SkinnedMeshRenderer body, InkLinkBaker baker, string dir, Texture2D baseTex)
        {
            // InkLink's own objects from the last Apply are re-used (same object = it keeps its on/off state and anything
            // that points at it, like your own menu toggles); objects you added yourself under "InkLink Tattoos" stay as they are
            var oldRoot = FindTattooRoot(body);
            var oldOwn = OwnNames(project) ?? new HashSet<string>();
            var reuse = new Dictionary<string, GameObject>();
            if (oldRoot)
            {
                RemoveOwnComponents(oldRoot);
                foreach (Transform c in oldRoot)
                    if (oldOwn.Contains(c.name) && !reuse.ContainsKey(c.name)) reuse[c.name] = c.gameObject;
            }
            foreach (var o in project.overlayMeshes.Cast<Object>().Concat(project.overlayMaterials).Concat(new Object[] { project.overlayMesh }))
                if (o && AssetDatabase.Contains(o)) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(o));
            project.overlayMeshes.Clear(); project.overlayMaterials.Clear(); project.overlayMesh = null;
            project.variantTextures ??= new List<Texture2D>();
            foreach (var o in project.variantTextures) if (o && AssetDatabase.Contains(o)) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(o));
            project.variantTextures.Clear();
            var variants = (project.colourVariants ?? new List<ColourVariant>()).Where(v => v != null && v.enabled && v.swaps != null && v.swaps.Count > 0).ToList();
            // with colour variants the variants' copies sit above all tattoos (they cover the originals): twice the order range
            int orderCount = project.layers.Count * (variants.Count > 0 ? 2 : 1);

            string folder = $"{dir}/Tattoo layer";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(dir, "Tattoo layer");
            // InkLink's own "glow off" menu clips from the previous Apply
            foreach (var guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                if (p.EndsWith(" glow off.anim")) AssetDatabase.DeleteAsset(p);
            }
            var shader = Shader.Find("InkLink/Tattoo Layer");
            int above = QueueBelow(project, body);

            GameObject root = oldRoot ? oldRoot.gameObject : null;
            var usedNames = new HashSet<string>();
            var made = new List<string>();
            int index = 0;
            var layerSkins = new List<SkinnedMeshRenderer>();
            var built = new List<(string name, int index, Mesh mesh, List<Material> mats, InkLayer layer)>();
            foreach (var l in project.layers)
            {
                index++;
                if (l == null || !l.enabled || !l.image) continue;
                var mesh = baker.BuildOverlay(new List<InkLayer> { l }, out var used);
                if (!mesh || used.Count == 0) continue;
                var extraGlows = AddGlowPasses(mesh, used);

                string name = SafeName(l.name);
                if (!usedNames.Add(name)) { name = $"{name} ({index})"; usedNames.Add(name); }
                mesh.name = name;
                AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.asset"));
                project.overlayMeshes.Add(mesh);
                var mats = new List<Material>();
                for (int u = 0; u < used.Count; u++)   // one per piece (a Path tattoo can be tail + body + head)
                {
                    var mat = new Material(shader) { name = used.Count == 1 ? name : $"{name} {u + 1}" };
                    SetupLayerMaterial(mat, used[u]);
                    SetOrder(mat, index, orderCount, above);
                    AssetDatabase.CreateAsset(mat, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{mat.name}.mat"));
                    project.overlayMaterials.Add(mat); mats.Add(mat);
                }
                for (int k = 0; k < extraGlows.Count; k++)
                {
                    var gm = new Material(shader) { name = $"{name} glow {k + 2}" };
                    SetupGlowPass(gm, extraGlows[k].layer, extraGlows[k].glow);
                    SetOrder(gm, index, orderCount, above);
                    AssetDatabase.CreateAsset(gm, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{gm.name}.mat"));
                    project.overlayMaterials.Add(gm); mats.Add(gm);
                }

                if (!root)
                {
                    root = new GameObject(LayerObjectName);
                    Undo.RegisterCreatedObjectUndo(root, "InkLink tattoo layer");
                    root.transform.SetParent(body.transform.parent, false);
                }
                GameObject go;
                if (reuse.TryGetValue(name, out go) && go) { reuse.Remove(name); Undo.RegisterFullObjectHierarchyUndo(go, "InkLink tattoo layer"); }
                else
                {
                    go = new GameObject(name);
                    Undo.RegisterCreatedObjectUndo(go, "InkLink tattoo layer");
                    go.transform.SetParent(root.transform, false);
                }
                made.Add(name);
                go.transform.localPosition = body.transform.localPosition;
                go.transform.localRotation = body.transform.localRotation;
                go.transform.localScale = body.transform.localScale;
                var smr = go.GetComponent<SkinnedMeshRenderer>();
                if (!smr) smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.bones = body.bones;
                smr.rootBone = body.rootBone;
                smr.sharedMesh = mesh;
                smr.sharedMaterials = mats.ToArray();
                smr.localBounds = body.localBounds;
                smr.updateWhenOffscreen = body.updateWhenOffscreen;
                smr.probeAnchor = body.probeAnchor;
                smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                smr.receiveShadows = false;
                for (int i = 0; i < mesh.blendShapeCount && i < body.sharedMesh.blendShapeCount; i++)
                    smr.SetBlendShapeWeight(i, body.GetBlendShapeWeight(i));
                if (project.menuToggles) AddMenuToggles(root, go, smr, avatar, l, name, project.menuFolder, folder, project.glowOffToggles);
                layerSkins.Add(smr);
                built.Add((name, index, mesh, mats, l));
            }
            if (root && variants.Count > 0)
                BuildColourVariants(project, avatar, body, root, built, variants, reuse, made, layerSkins, folder, above, orderCount);
            // InkLink's objects for tattoos that are gone (deleted, switched off, no image)
            foreach (var old in reuse.Values) if (old) Undo.DestroyObjectImmediate(old);
            if (root && root.transform.childCount == 0 && root.GetComponents<Component>().Length <= 1) { Undo.DestroyObjectImmediate(root); root = null; }
            // every skin under the root, also objects you added yourself (copies, hand-made colour versions): they must move with the body too
            if (root) LinkBlendshapes(root, body, layerSkins.Concat(root.GetComponentsInChildren<SkinnedMeshRenderer>(true)).Distinct().ToList());
            project.overlayObjectNames = made;
            EditorUtility.SetDirty(project);
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Colour variants: each tattoo object gets a copy per variant ("name [variant]", off by default) with recoloured
        /// images and glow colours. The copies draw above every original tattoo, so switched on they cover the originals.
        /// One menu toggle per variant (exclusive: one variant at a time).
        /// </summary>
        static void BuildColourVariants(InkLinkProject project, Animator avatar, SkinnedMeshRenderer body, GameObject root,
            List<(string name, int index, Mesh mesh, List<Material> mats, InkLayer layer)> built, List<ColourVariant> variants,
            Dictionary<string, GameObject> reuse, List<string> made, List<SkinnedMeshRenderer> layerSkins, string folder, int above, int orderCount)
        {
            string vdir = $"{folder}/Colour variants";
            if (!AssetDatabase.IsValidFolder(vdir)) AssetDatabase.CreateFolder(folder, "Colour variants");
            int n = project.layers.Count;
            var usedVariantNames = new HashSet<string>();
            foreach (var v in variants)
            {
                string vname = SafeName(v.name);
                if (!usedVariantNames.Add(vname)) continue;
                var texCache = new Dictionary<Texture, Texture2D>();
                var objs = new List<GameObject>();
                foreach (var b in built)
                {
                    var mats = new List<Material>();
                    foreach (var src in b.mats)
                    {
                        var m = new Material(src) { name = $"{src.name} [{vname}]" };
                        var decal = m.GetTexture("_Decal") as Texture2D;
                        if (decal)
                        {
                            if (!texCache.TryGetValue(decal, out var rt)) texCache[decal] = rt = RecolourImage(decal, v, $"{vdir}/{SafeName(decal.name)} [{vname}].png", project);
                            if (rt) m.SetTexture("_Decal", rt);
                        }
                        for (int i = 0; i < MaxGlowColours; i++) m.SetColor("_GlowKey" + i, v.Recolour(m.GetColor("_GlowKey" + i)));
                        m.SetColor("_GlowColor", v.Recolour(m.GetColor("_GlowColor")));
                        SetOrder(m, n + b.index, orderCount, above);
                        AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{vdir}/{m.name}.mat"));
                        project.overlayMaterials.Add(m); mats.Add(m);
                    }
                    string oname = $"{b.name} [{vname}]";
                    GameObject go;
                    if (reuse.TryGetValue(oname, out go) && go) { reuse.Remove(oname); Undo.RegisterFullObjectHierarchyUndo(go, "InkLink colour variant"); }
                    else
                    {
                        go = new GameObject(oname);
                        Undo.RegisterCreatedObjectUndo(go, "InkLink colour variant");
                        go.transform.SetParent(root.transform, false);
                        go.SetActive(false);   // a variant is off until its menu toggle is switched on
                    }
                    made.Add(oname);
                    go.transform.localPosition = body.transform.localPosition;
                    go.transform.localRotation = body.transform.localRotation;
                    go.transform.localScale = body.transform.localScale;
                    var smr = go.GetComponent<SkinnedMeshRenderer>();
                    if (!smr) smr = go.AddComponent<SkinnedMeshRenderer>();
                    smr.bones = body.bones;
                    smr.rootBone = body.rootBone;
                    smr.sharedMesh = b.mesh;
                    smr.sharedMaterials = mats.ToArray();
                    smr.localBounds = body.localBounds;
                    smr.updateWhenOffscreen = body.updateWhenOffscreen;
                    smr.probeAnchor = body.probeAnchor;
                    smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    smr.receiveShadows = false;
                    for (int i = 0; i < b.mesh.blendShapeCount && i < body.sharedMesh.blendShapeCount; i++)
                        smr.SetBlendShapeWeight(i, body.GetBlendShapeWeight(i));
                    layerSkins.Add(smr);
                    objs.Add(go);
                }
#if INKLINK_VRCFURY
                if (project.menuToggles && objs.Count > 0)
                {
                    string path = (string.IsNullOrWhiteSpace(project.menuFolder) ? "" : project.menuFolder.Trim().TrimEnd('/') + "/") + "Colours/" + vname;
                    var t = com.vrcfury.api.FuryComponents.CreateToggle(root);
                    t.SetMenuPath(path);
                    foreach (var o in objs) t.GetActions().AddTurnOn(o);
                    t.AddExclusiveTag("InkLink colours");
                    t.SetSaved();
                }
#endif
            }
        }

        /// <summary>A recoloured copy of a tattoo image, saved as a PNG next to the tattoo layer.</summary>
        static Texture2D RecolourImage(Texture2D src, ColourVariant v, string path, InkLinkProject project)
        {
            Texture2D work = null;
            try
            {
                work = InkLinkImageEditor.ReadableCopy(src);
                var px = work.GetPixels();
                for (int i = 0; i < px.Length; i++) if (px[i].a > 0.003f) px[i] = v.Recolour(px[i]);
                work.SetPixels(px); work.Apply();
                path = AssetDatabase.GenerateUniqueAssetPath(path);
                File.WriteAllBytes(path, work.EncodeToPNG());
                AssetDatabase.ImportAsset(path);
                var srcImp = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(src)) as TextureImporter;
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp)
                {
                    if (srcImp)
                    {
                        var s = new TextureImporterSettings(); srcImp.ReadTextureSettings(s); imp.SetTextureSettings(s);
                        imp.textureCompression = srcImp.textureCompression; imp.maxTextureSize = srcImp.maxTextureSize;
                    }
                    imp.alphaIsTransparency = true;
                    imp.streamingMipmaps = true;   // VRChat SDK requires streaming mipmaps
                    imp.SaveAndReimport();
                }
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (tex) project.variantTextures.Add(tex);
                return tex;
            }
            catch (System.Exception e) { Debug.LogWarning($"InkLink: couldn't recolour {src.name}: {e.Message}"); return null; }
            finally { if (work) Object.DestroyImmediate(work); }
        }

        public static void Restore(InkLinkProject project, SkinnedMeshRenderer body)
        {
            RemoveTattooLayer(body, project);
            Undo.RecordObject(body, "InkLink restore");
            var mats = body.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                if (i == project.materialSlot || (project.outputMaterial && mats[i] == project.outputMaterial))
                    mats[i] = project.originalMaterial;
            body.sharedMaterials = mats;
            project.handledState = project.StateHash(); project.applied = false;   // taken off on purpose: no "apply?" nagging
            EditorUtility.SetDirty(project);
        }

        /// <summary>Same import settings as the original skin: sRGB, mipmaps, streaming mipmaps (VRChat), compression, size, Quest override.</summary>
        static void CopyImportSettings(Texture2D baseTex, string texPath, int tex_w = 0, bool hq = false)
        {
            var src = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(baseTex)) as TextureImporter;
            var dst = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (!dst) return;
            if (src)
            {
                var s = new TextureImporterSettings();
                src.ReadTextureSettings(s);
                dst.SetTextureSettings(s);
                dst.textureCompression = src.textureCompression;
                dst.crunchedCompression = src.crunchedCompression;
                dst.compressionQuality = src.compressionQuality;
                int need = Mathf.Min(8192, Mathf.NextPowerOfTwo(Mathf.Max(tex_w, Mathf.Max(baseTex.width, baseTex.height))));
                dst.maxTextureSize = Mathf.Max(src.maxTextureSize, need);
                // tattoos sit on curved skin seen at an angle: anisotropic filtering keeps them sharp (cheap)
                dst.anisoLevel = Mathf.Max(src.anisoLevel, 8);
                if (hq) { dst.textureCompression = TextureImporterCompression.CompressedHQ; dst.crunchedCompression = false; }
                foreach (var platform in new[] { "Android", "Standalone" })
                {
                    var ps = src.GetPlatformTextureSettings(platform);
                    if (!ps.overridden) continue;
                    if (platform == "Standalone")
                    {
                        ps.maxTextureSize = Mathf.Max(ps.maxTextureSize, need);
                        if (hq) { ps.format = TextureImporterFormat.BC7; ps.crunchedCompression = false; }
                    }
                    dst.SetPlatformTextureSettings(ps);
                }
            }
            else
            {
                dst.sRGBTexture = true;
                dst.mipmapEnabled = true;
            }
            dst.streamingMipmaps = true;   // VRChat SDK requires streaming mipmaps
            dst.SaveAndReimport();
        }
    }
}
