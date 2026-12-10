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

            baker.Bake(baseTex, project.layers, project.outputSize);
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
                outMat.SetTexture(prop, project.hiddenProperties.Contains(prop) ? null : project.originalMaterial.GetTexture(prop));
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
            Debug.Log($"[InkLink] Applied {project.layers.Count(l => l.enabled && l.image)} tattoo(s) → {texPath}");
            return texPath;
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
        public static void Restore(InkLinkProject project, SkinnedMeshRenderer body)
        {
            Undo.RecordObject(body, "InkLink restore");
            var mats = body.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                if (i == project.materialSlot || (project.outputMaterial && mats[i] == project.outputMaterial))
                    mats[i] = project.originalMaterial;
            body.sharedMaterials = mats;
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
