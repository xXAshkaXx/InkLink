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

        /// <summary>Bakes, saves and assigns. Returns the texture asset path. Original files are never modified.</summary>
        public static string Apply(InkLinkProject project, Animator avatar, SkinnedMeshRenderer body, InkLinkBaker baker)
        {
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
            else RemoveTattooLayer(body);
            project.handledState = project.StateHash(); project.applied = true;
            EditorUtility.SetDirty(project); AssetDatabase.SaveAssetIfDirty(project);
            Debug.Log($"[InkLink] Applied {project.layers.Count(l => l.enabled && l.image)} tattoo(s) → {texPath}");
            return texPath;
        }

        const string TexDir = "Packages/dev.inklink.tattoo/Textures/";

        /// <summary>
        /// What a switched-off skin layer gets: black (masks, decals, matcaps = "nothing here") or a flat normal.
        /// Never empty: shaders like Poiyomi treat an empty mask as WHITE, which spreads the masked effect over the whole skin.
        /// </summary>
        static Texture OffTexture(Material m, string prop)
        {
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + (LooksLikeNormal(m, prop) ? "InkLink Flat Normal.png" : "InkLink Off.png"));
            if (!t) Debug.LogWarning($"[InkLink] Missing {TexDir} textures - '{prop}' is left empty (reinstall InkLink).");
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

        public static void RemoveTattooLayer(SkinnedMeshRenderer body)
        {
            var root = FindTattooRoot(body);
            if (root) Undo.DestroyObjectImmediate(root.gameObject);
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
        static void AddMenuToggles(GameObject root, GameObject target, SkinnedMeshRenderer smr, Animator avatar, InkLayer l, string name, string menuFolder, string assetFolder)
        {
#if INKLINK_VRCFURY
            string Path(string item) => string.IsNullOrWhiteSpace(menuFolder) ? item : menuFolder.Trim().TrimEnd('/') + "/" + item;
            var show = com.vrcfury.api.FuryComponents.CreateToggle(root);
            show.SetMenuPath(Path(name));
            show.GetActions().AddTurnOn(target);
            show.SetDefaultOn();
            show.SetSaved();
            if (l.glow)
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
                if (vfType == null || linkType == null || skinType == null) return;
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
                Debug.LogWarning("InkLink: could not link the tattoo layer to the body's blendshapes (VRCFury Blendshape Link): " + e.Message);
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
            // clean out the previous layer (InkLink's own generated files and objects)
            RemoveTattooLayer(body);
            foreach (var o in project.overlayMeshes.Cast<Object>().Concat(project.overlayMaterials).Concat(new Object[] { project.overlayMesh }))
                if (o && AssetDatabase.Contains(o)) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(o));
            project.overlayMeshes.Clear(); project.overlayMaterials.Clear(); project.overlayMesh = null;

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

            GameObject root = null;
            var usedNames = new HashSet<string>();
            int index = 0;
            var layerSkins = new List<SkinnedMeshRenderer>();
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
                    SetOrder(mat, index, project.layers.Count, above);
                    AssetDatabase.CreateAsset(mat, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{mat.name}.mat"));
                    project.overlayMaterials.Add(mat); mats.Add(mat);
                }
                for (int k = 0; k < extraGlows.Count; k++)
                {
                    var gm = new Material(shader) { name = $"{name} glow {k + 2}" };
                    SetupGlowPass(gm, extraGlows[k].layer, extraGlows[k].glow);
                    SetOrder(gm, index, project.layers.Count, above);
                    AssetDatabase.CreateAsset(gm, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{gm.name}.mat"));
                    project.overlayMaterials.Add(gm); mats.Add(gm);
                }

                if (!root)
                {
                    root = new GameObject(LayerObjectName);
                    Undo.RegisterCreatedObjectUndo(root, "InkLink tattoo layer");
                    root.transform.SetParent(body.transform.parent, false);
                }
                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = body.transform.localPosition;
                go.transform.localRotation = body.transform.localRotation;
                go.transform.localScale = body.transform.localScale;
                var smr = go.AddComponent<SkinnedMeshRenderer>();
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
                if (project.menuToggles) AddMenuToggles(root, go, smr, avatar, l, name, project.menuFolder, folder);
                layerSkins.Add(smr);
            }
            if (root) LinkBlendshapes(root, body, layerSkins);
            EditorUtility.SetDirty(project);
            AssetDatabase.SaveAssets();
        }

        public static void Restore(InkLinkProject project, SkinnedMeshRenderer body)
        {
            RemoveTattooLayer(body);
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
