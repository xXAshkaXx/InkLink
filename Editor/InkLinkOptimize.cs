using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace InkLink
{
    /// <summary>
    /// Makes the tattoo layer cheap in game, on the uploaded copy only (the scene stays split up and editable):
    ///  1. all tattoo objects become one skinned mesh; a tattoo's on/off toggle becomes a "hide" blendshape on it
    ///  2. blendshapes the tattoos never use are removed (each piece carries all of the body's)
    ///  3. tattoo images are shrunk to the size they are actually seen at (never enlarged)
    /// Runs after VRCFury (which builds the toggles and the blendshape link into the animators).
    /// </summary>
    public static class InkLinkOptimize
    {
        public const string PrefEnabled = "InkLink.OptimizeOnUpload";
        public const string PrefDensity = "InkLink.OptimizeDensity";
        public const string BuildRoot = "Assets/InkLink/_Upload build";
        public static bool Enabled { get => EditorPrefs.GetBool(PrefEnabled, true); set => EditorPrefs.SetBool(PrefEnabled, value); }
        /// <summary>Image pixels per metre of skin the tattoo needs (4000 = 0.25 mm per pixel).</summary>
        public static int Density { get => EditorPrefs.GetInt(PrefDensity, 4000); set => EditorPrefs.SetInt(PrefDensity, value); }

        const string HidePrefix = "InkLink hide ";
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

        public class Report
        {
            public int meshesBefore, meshesAfter, slotsBefore, slotsAfter, shapesBefore, shapesAfter;
            public long vramBefore, vramAfter;
            public List<string> notes = new List<string>();
            public override string ToString()
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Tattoo meshes: {meshesBefore} → {meshesAfter}");
                sb.AppendLine($"Material slots: {slotsBefore} → {slotsAfter}");
                sb.AppendLine($"Blendshapes: {shapesBefore} → {shapesAfter}");
                sb.AppendLine($"Tattoo image memory: {Mb(vramBefore)} → {Mb(vramAfter)}");
                foreach (var n in notes) sb.AppendLine("• " + n);
                return sb.ToString().TrimEnd();
            }
            static string Mb(long b) => $"{b / 1048576f:0.0} MB";
        }

        /// <summary>The tattoo-layer renderers of an avatar (children of every "InkLink Tattoos" object).</summary>
        public static List<SkinnedMeshRenderer> FindLayers(GameObject avatar)
        {
            var list = new List<SkinnedMeshRenderer>();
            foreach (var t in avatar.GetComponentsInChildren<Transform>(true).Where(t => t.name == InkLinkApply.LayerObjectName))
                foreach (Transform c in t)
                {
                    var r = c.GetComponent<SkinnedMeshRenderer>();
                    if (r && r.sharedMesh && r.sharedMaterials.Any(IsInkMat)) list.Add(r);
                }
            return list;
        }

        static bool IsInkMat(Material m) => m && m.shader && m.shader.name == "InkLink/Tattoo Layer";

        // ------------------------------------------------------------------ the whole thing
        /// <summary>Optimizes the avatar in place. apply=false: only measures (nothing changes, nothing is saved).</summary>
        public static Report Run(GameObject avatar, bool apply)
        {
            var r = new Report();
            var layers = FindLayers(avatar);
            if (layers.Count == 0) return r;
            r.meshesBefore = layers.Count;
            r.slotsBefore = layers.Sum(l => l.sharedMaterials.Length);
            r.shapesBefore = layers.Sum(l => l.sharedMesh.blendShapeCount);
            r.vramBefore = layers.SelectMany(l => l.sharedMaterials).Where(IsInkMat).Select(m => m.GetTexture("_Decal")).Where(t => t).Distinct().Sum(Vram);

            string dir = null;
            if (apply)
            {
                dir = $"{BuildRoot}/{Safe(avatar.name.Replace("(Clone)", "").Trim())}";
                if (AssetDatabase.IsValidFolder(dir)) AssetDatabase.DeleteAsset(dir);
                Folder(dir + "/Clips");
            }

            var anim = new Anim(avatar, apply ? dir : null);
            string Path(Component c) => AnimationUtility.CalculateTransformPath(c.transform, avatar.transform);

            // 1) merge
            var first = layers[0];
            // before upload the VRCFury toggles are not built into the animators yet: read their "glow off" toggles directly
            var glowOff = apply ? new HashSet<string>() : GlowOffToggles(avatar);
            var mergeable = layers.Where(l => SameSpace(l, first) && anim.OnlyToggledOrLinked(Path(l)) && !glowOff.Contains(l.name)).ToList();
            var keptApart = layers.Except(mergeable).ToList();
            if (keptApart.Count > 0)
                r.notes.Add($"{keptApart.Count} tattoo(s) stay separate ({string.Join(", ", keptApart.Select(l => l.name))}): they have material animations, e.g. a 'glow off' toggle.");
            var finals = new List<SkinnedMeshRenderer>(keptApart);
            if (mergeable.Count >= 2)
            {
                if (apply)
                {
                    var merged = Merge(mergeable, anim, Path, dir);
                    finals.Add(merged);
                }
                else
                {
                    r.notes.Add($"{mergeable.Count} tattoo objects become one.");
                    if (glowOff.Count > 0) r.notes.Add("Tip: untick 'Glow off' toggles and Apply, so the glowing tattoos can be merged too.");
                    finals.AddRange(mergeable);   // measured separately below; counted as one
                }
            }
            else finals.AddRange(mergeable);

            // 2) blendshapes
            int shapesAfter = 0;
            foreach (var smr in finals)
            {
                if (apply) shapesAfter += StripShapes(smr, anim.AnimatedShapes(Path(smr)), dir);
                else shapesAfter += smr.sharedMesh.blendShapeCount - ZeroShapes(smr.sharedMesh);
            }
            if (!apply) r.notes.Add("Blendshapes: on upload also the ones nothing animates are removed (so the real number is lower).");

            // 3) images
            var need = new Dictionary<Texture2D, int>();
            foreach (var smr in finals) MeasureImages(smr, need);
            foreach (var kv in need)
            {
                int size = Mathf.Max(kv.Key.width, kv.Key.height);
                long after = kv.Value >= size ? Vram(kv.Key) : (long)(Vram(kv.Key) * (kv.Value / (double)size) * (kv.Value / (double)size));
                r.vramAfter += after;
            }
            if (apply)
            {
                var swap = new Dictionary<Texture2D, Texture2D>();
                foreach (var kv in need)
                {
                    int size = Mathf.Max(kv.Key.width, kv.Key.height);
                    if (kv.Value < size) swap[kv.Key] = Shrink(kv.Key, kv.Value, dir);
                }
                var matCache = new Dictionary<Material, Material>();
                foreach (var smr in finals)
                {
                    var mats = smr.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (!IsInkMat(mats[i]) || !(mats[i].GetTexture("_Decal") is Texture2D t) || !swap.TryGetValue(t, out var small) || !small) continue;
                        if (!matCache.TryGetValue(mats[i], out var copy))
                        {
                            copy = new Material(mats[i]) { name = mats[i].name };
                            copy.SetTexture("_Decal", small);
                            AssetDatabase.CreateAsset(copy, AssetDatabase.GenerateUniqueAssetPath($"{dir}/{Safe(copy.name)}.mat"));
                            matCache[mats[i]] = copy;
                        }
                        mats[i] = copy;
                    }
                    smr.sharedMaterials = mats;
                }
                anim.Save();
                AssetDatabase.SaveAssets();
            }

            r.meshesAfter = apply ? finals.Count : keptApart.Count + (mergeable.Count >= 2 ? 1 : mergeable.Count);
            r.slotsAfter = r.slotsBefore;   // every piece keeps its own materials (they differ per tattoo)
            r.shapesAfter = shapesAfter;
            return r;
        }

        /// <summary>Names of the tattoos that have a VRCFury "&lt;name&gt; glow off" toggle (those animate the material).</summary>
        static HashSet<string> GlowOffToggles(GameObject avatar)
        {
            var set = new HashSet<string>();
            foreach (var c in avatar.GetComponentsInChildren<Component>(true))
            {
                if (!c || c.GetType().FullName != "VF.Model.VRCFury") continue;
                var content = c.GetType().GetField("content")?.GetValue(c);
                if (content == null || content.GetType().Name != "Toggle") continue;
                var name = content.GetType().GetField("name", F)?.GetValue(content) as string;
                if (name == null || !name.EndsWith(" glow off")) continue;
                set.Add(name.Substring(name.LastIndexOf('/') + 1).Replace(" glow off", ""));
            }
            return set;
        }

        static bool SameSpace(SkinnedMeshRenderer a, SkinnedMeshRenderer b) =>
            a.transform.parent == b.transform.parent && a.rootBone == b.rootBone && a.bones.SequenceEqual(b.bones) &&
            a.transform.localPosition == b.transform.localPosition && a.transform.localRotation == b.transform.localRotation && a.transform.localScale == b.transform.localScale;

        // ------------------------------------------------------------------ 1) merge
        static SkinnedMeshRenderer Merge(List<SkinnedMeshRenderer> pieces, Anim anim, System.Func<Component, string> path, string dir)
        {
            var ms = pieces.Select(p => p.sharedMesh).ToList();
            var m0 = ms[0];
            var shapes = Enumerable.Range(0, m0.blendShapeCount).Select(m0.GetBlendShapeName).ToList();
            bool sameShapes = ms.All(m => m.blendShapeCount == shapes.Count && Enumerable.Range(0, shapes.Count).All(i => m.GetBlendShapeName(i) == shapes[i]));
            if (!sameShapes) shapes = shapes.Where(s => ms.All(m => m.GetBlendShapeIndex(s) >= 0)).ToList();

            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var tans = new List<Vector4>(); var cols = new List<Color>();
            var uvOn = Enumerable.Range(0, 8).Select(c => ms.Any(m => m.HasVertexAttribute(VertexAttribute.TexCoord0 + c))).ToArray();
            var uvs = Enumerable.Range(0, 8).Select(_ => new List<Vector4>()).ToArray();
            var weights = new List<BoneWeight>();
            var subs = new List<int[]>(); var mats = new List<Material>();
            var ranges = new List<(int start, int count)>();
            bool hasN = ms.All(m => m.HasVertexAttribute(VertexAttribute.Normal)), hasT = ms.All(m => m.HasVertexAttribute(VertexAttribute.Tangent)), hasC = ms.Any(m => m.HasVertexAttribute(VertexAttribute.Color));
            for (int p = 0; p < ms.Count; p++)
            {
                var m = ms[p]; int baseV = verts.Count, n = m.vertexCount;
                ranges.Add((baseV, n));
                verts.AddRange(m.vertices);
                if (hasN) norms.AddRange(m.normals);
                if (hasT) tans.AddRange(m.tangents);
                if (hasC) { var c = m.colors; cols.AddRange(c.Length == n ? c : Enumerable.Repeat(Color.white, n)); }
                for (int c = 0; c < 8; c++)
                {
                    if (!uvOn[c]) continue;
                    var l = new List<Vector4>(); m.GetUVs(c, l);
                    uvs[c].AddRange(l.Count == n ? l : Enumerable.Repeat(Vector4.zero, n));
                }
                var w = m.boneWeights;
                weights.AddRange(w.Length == n ? w : Enumerable.Repeat(new BoneWeight { weight0 = 1 }, n));
                var pm = pieces[p].sharedMaterials;
                for (int s = 0; s < m.subMeshCount; s++)
                {
                    subs.Add(m.GetTriangles(s).Select(i => i + baseV).ToArray());
                    mats.Add(s < pm.Length ? pm[s] : null);
                }
            }
            var mesh = new Mesh { name = "InkLink merged", indexFormat = verts.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(verts);
            if (hasN) mesh.SetNormals(norms);
            if (hasT) mesh.SetTangents(tans);
            if (hasC) mesh.SetColors(cols);
            for (int c = 0; c < 8; c++) if (uvOn[c]) mesh.SetUVs(c, uvs[c]);
            mesh.boneWeights = weights.ToArray();
            mesh.bindposes = m0.bindposes;
            mesh.subMeshCount = subs.Count;
            for (int s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s, false);

            // the body's blendshapes (only the ones some piece actually moves; the rest is removed in step 2 anyway)
            foreach (var name in shapes)
            {
                int frames = m0.GetBlendShapeFrameCount(m0.GetBlendShapeIndex(name));
                bool any = false;
                var frameData = new List<(float w, Vector3[] v, Vector3[] n, Vector3[] t)>();
                for (int f = 0; f < frames; f++)
                {
                    var dv = new Vector3[verts.Count]; var dn = new Vector3[verts.Count]; var dt = new Vector3[verts.Count];
                    for (int p = 0; p < ms.Count; p++)
                    {
                        var m = ms[p]; int bi = m.GetBlendShapeIndex(name);
                        if (f >= m.GetBlendShapeFrameCount(bi)) continue;
                        var a = new Vector3[m.vertexCount]; var b = new Vector3[m.vertexCount]; var c = new Vector3[m.vertexCount];
                        m.GetBlendShapeFrameVertices(bi, f, a, b, c);
                        System.Array.Copy(a, 0, dv, ranges[p].start, a.Length);
                        System.Array.Copy(b, 0, dn, ranges[p].start, b.Length);
                        System.Array.Copy(c, 0, dt, ranges[p].start, c.Length);
                        if (!any) any = a.Any(x => x.sqrMagnitude > 1e-12f);
                    }
                    frameData.Add((m0.GetBlendShapeFrameWeight(m0.GetBlendShapeIndex(name), f), dv, dn, dt));
                }
                if (!any && !anim.IsShapeAnimatedAnywhere(name) && pieces.All(pc => pc.GetBlendShapeWeight(pc.sharedMesh.GetBlendShapeIndex(name)) == 0)) continue;
                foreach (var fd in frameData) mesh.AddBlendShapeFrame(name, fd.w, fd.v, fd.n, fd.t);
            }
            // one "hide" blendshape per toggled piece: squashes its triangles to a point (invisible)
            var hideOf = new Dictionary<string, string>();
            for (int p = 0; p < pieces.Count; p++)
            {
                string pth = path(pieces[p]);
                if (!anim.IsToggled(pth) && pieces[p].gameObject.activeSelf) continue;
                var (start, count) = ranges[p];
                Vector3 centre = Vector3.zero;
                for (int i = 0; i < count; i++) centre += verts[start + i];
                centre /= Mathf.Max(1, count);
                var dv = new Vector3[verts.Count];
                for (int i = 0; i < count; i++) dv[start + i] = centre - verts[start + i];
                string hn = HidePrefix + pieces[p].name;
                mesh.AddBlendShapeFrame(hn, 100, dv, null, null);
                hideOf[pth] = hn;
            }
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, $"{dir}/InkLink merged.asset");
            // the animations first (only copies of clips, not used until Save): if anything fails, the avatar is still untouched
            string mergedPath = path(pieces[0]).Substring(0, path(pieces[0]).LastIndexOf('/') + 1) + "InkLink merged";
            anim.Retarget(pieces.Select(path).ToList(), mergedPath, hideOf);

            var src = pieces[0];
            var go = new GameObject("InkLink merged");
            go.transform.SetParent(src.transform.parent, false);
            go.transform.localPosition = src.transform.localPosition; go.transform.localRotation = src.transform.localRotation; go.transform.localScale = src.transform.localScale;
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.bones = src.bones; smr.rootBone = src.rootBone; smr.sharedMesh = mesh; smr.sharedMaterials = mats.ToArray();
            smr.localBounds = src.localBounds; smr.updateWhenOffscreen = src.updateWhenOffscreen; smr.probeAnchor = src.probeAnchor;
            smr.shadowCastingMode = ShadowCastingMode.Off; smr.receiveShadows = false;
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                string n = mesh.GetBlendShapeName(i);
                if (n.StartsWith(HidePrefix))
                {
                    var piece = pieces.First(pc => HidePrefix + pc.name == n);
                    smr.SetBlendShapeWeight(i, piece.gameObject.activeSelf ? 0 : 100);
                }
                else smr.SetBlendShapeWeight(i, src.GetBlendShapeWeight(src.sharedMesh.GetBlendShapeIndex(n)));
            }
            foreach (var p in pieces) Object.DestroyImmediate(p.gameObject);
            return smr;
        }

        // ------------------------------------------------------------------ 2) blendshapes
        static int ZeroShapes(Mesh m)
        {
            int zero = 0;
            var a = new Vector3[m.vertexCount];
            for (int b = 0; b < m.blendShapeCount; b++)
            {
                bool any = false;
                for (int f = 0; f < m.GetBlendShapeFrameCount(b) && !any; f++)
                {
                    m.GetBlendShapeFrameVertices(b, f, a, null, null);
                    any = a.Any(x => x.sqrMagnitude > 1e-12f);
                }
                if (!any) zero++;
            }
            return zero;
        }

        /// <summary>Keeps only animated blendshapes that move something; the rest is baked in at its current weight. Returns the count kept.</summary>
        static int StripShapes(SkinnedMeshRenderer smr, HashSet<string> animated, string dir)
        {
            var m = smr.sharedMesh;
            int n = m.vertexCount;
            var keep = new List<int>();
            var verts = m.vertices;
            var a = new Vector3[n];
            bool baked = false;
            for (int b = 0; b < m.blendShapeCount; b++)
            {
                string name = m.GetBlendShapeName(b);
                bool moves = false;
                for (int f = 0; f < m.GetBlendShapeFrameCount(b) && !moves; f++) { m.GetBlendShapeFrameVertices(b, f, a, null, null); moves = a.Any(x => x.sqrMagnitude > 1e-12f); }
                if (!moves) continue;
                if (name.StartsWith(HidePrefix) || animated.Contains(name)) { keep.Add(b); continue; }
                float w = smr.GetBlendShapeWeight(b);
                if (Mathf.Abs(w) < 1e-4f) continue;
                int last = m.GetBlendShapeFrameCount(b) - 1;
                m.GetBlendShapeFrameVertices(b, last, a, null, null);
                float k = w / Mathf.Max(1e-4f, m.GetBlendShapeFrameWeight(b, last));
                for (int i = 0; i < n; i++) verts[i] += a[i] * k;
                baked = true;
            }
            if (keep.Count == m.blendShapeCount && !baked) return keep.Count;
            var weights = keep.Select(smr.GetBlendShapeWeight).ToList();
            var copy = Object.Instantiate(m);
            copy.name = m.name;
            copy.ClearBlendShapes();
            copy.vertices = verts;
            var dv = new Vector3[n]; var dn = new Vector3[n]; var dt = new Vector3[n];
            foreach (var b in keep)
                for (int f = 0; f < m.GetBlendShapeFrameCount(b); f++)
                {
                    m.GetBlendShapeFrameVertices(b, f, dv, dn, dt);
                    copy.AddBlendShapeFrame(m.GetBlendShapeName(b), m.GetBlendShapeFrameWeight(b, f), dv, dn, dt);
                }
            if (AssetDatabase.Contains(m) && AssetDatabase.GetAssetPath(m).StartsWith(dir)) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(m));
            AssetDatabase.CreateAsset(copy, AssetDatabase.GenerateUniqueAssetPath($"{dir}/{Safe(smr.name)}.asset"));
            smr.sharedMesh = copy;
            for (int i = 0; i < keep.Count; i++) smr.SetBlendShapeWeight(i, weights[i]);
            return keep.Count;
        }

        // ------------------------------------------------------------------ 3) images
        /// <summary>For every tattoo image: the size (pixels, longest side, power of two) it needs for the area of skin it covers.</summary>
        static void MeasureImages(SkinnedMeshRenderer smr, Dictionary<Texture2D, int> need)
        {
            var m = smr.sharedMesh; var mats = smr.sharedMaterials;
            var v = m.vertices; var uv = new List<Vector2>(); m.GetUVs(0, uv);
            if (uv.Count != v.Length) return;
            var s = smr.transform.lossyScale; float scale = Mathf.Abs((s.x + s.y + s.z) / 3f);
            for (int sub = 0; sub < m.subMeshCount && sub < mats.Length; sub++)
            {
                if (!IsInkMat(mats[sub]) || !(mats[sub].GetTexture("_Decal") is Texture2D tex)) continue;
                var tris = m.GetTriangles(sub);
                double world = 0, uvA = 0;
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    world += Vector3.Cross(v[b] - v[a], v[c] - v[a]).magnitude * 0.5 * scale * scale;
                    uvA += Mathf.Abs((uv[b].x - uv[a].x) * (uv[c].y - uv[a].y) - (uv[c].x - uv[a].x) * (uv[b].y - uv[a].y)) * 0.5;
                }
                if (world < 1e-8 || uvA < 1e-8) continue;
                // pixels per one image width at the wanted density; an animated grid holds several frames
                double perUnit = Density * System.Math.Sqrt(world / uvA);
                float cols = Mathf.Max(1, mats[sub].GetFloat("_AnimCols")), rows = Mathf.Max(1, mats[sub].GetFloat("_AnimRows"));
                float aspect = Mathf.Max(tex.width, tex.height) / (float)Mathf.Max(1, Mathf.Min(tex.width, tex.height));
                double px = perUnit * Mathf.Sqrt(aspect) * Mathf.Max(cols, rows);
                int size = Mathf.ClosestPowerOfTwo(Mathf.Clamp((int)px, 128, 8192));   // nearest, not up: a 600 px need fits 512 well
                size = Mathf.Min(size, Mathf.NextPowerOfTwo(Mathf.Max(tex.width, tex.height)));
                need[tex] = need.TryGetValue(tex, out var had) ? Mathf.Max(had, size) : size;
            }
        }

        static Texture2D Shrink(Texture2D src, int size, string dir)
        {
            int w = src.width >= src.height ? size : Mathf.Max(4, Mathf.RoundToInt(size * src.width / (float)src.height));
            int h = src.height >= src.width ? size : Mathf.Max(4, Mathf.RoundToInt(size * src.height / (float)src.width));
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{dir}/{Safe(src.name)} {size}.png");
            File.WriteAllBytes(path, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);
            var si = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(src)) as TextureImporter;
            var di = AssetImporter.GetAtPath(path) as TextureImporter;
            if (di)
            {
                if (si)
                {
                    var s = new TextureImporterSettings(); si.ReadTextureSettings(s); di.SetTextureSettings(s);
                    di.textureCompression = si.textureCompression; di.crunchedCompression = si.crunchedCompression; di.compressionQuality = si.compressionQuality;
                    foreach (var platform in new[] { "Standalone", "Android" })
                    {
                        var ps = si.GetPlatformTextureSettings(platform);
                        if (ps.overridden) { ps.maxTextureSize = Mathf.Min(ps.maxTextureSize, size); di.SetPlatformTextureSettings(ps); }
                    }
                }
                di.maxTextureSize = size;
                di.streamingMipmaps = true;   // VRChat SDK requires streaming mipmaps
                di.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static long Vram(Texture t)
        {
            if (!t) return 0;
            long b = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t);
            return b > 0 ? b : (long)(t.width * (long)t.height * 1.33);
        }

        // ------------------------------------------------------------------ animators
        /// <summary>The avatar's animator controllers (playable layers) with every clip in them; on apply, edits go to copies.</summary>
        class Anim
        {
            readonly string dir;
            readonly List<AnimatorController> controllers = new List<AnimatorController>();
            readonly List<AnimationClip> clips = new List<AnimationClip>();
            readonly Dictionary<AnimationClip, AnimationClip> replaced = new Dictionary<AnimationClip, AnimationClip>();
            readonly Dictionary<string, List<EditorCurveBinding>> byPath = new Dictionary<string, List<EditorCurveBinding>>();
            readonly HashSet<string> refPaths = new HashSet<string>();

            public Anim(GameObject avatar, string dir)
            {
                this.dir = dir;
                var desc = avatar.GetComponents<Component>().FirstOrDefault(c => c && c.GetType().Name == "VRCAvatarDescriptor");
                if (desc)
                    foreach (var field in new[] { "baseAnimationLayers", "specialAnimationLayers" })
                    {
                        var arr = desc.GetType().GetField(field)?.GetValue(desc) as System.Array;
                        if (arr == null) continue;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            var layer = arr.GetValue(i);
                            var f = layer.GetType().GetField("animatorController");
                            var rc = f?.GetValue(layer) as RuntimeAnimatorController;
                            var ac = rc as AnimatorController;
                            if (!ac) continue;
                            string acPath = AssetDatabase.GetAssetPath(ac);
                            if (dir != null && !acPath.StartsWith(dir) && !acPath.StartsWith("Packages/com.vrcfury.temp"))
                            {
                                // never edit the user's own controller: work on a copy (VRCFury's build output is copied too, it's cheap)
                                string copyPath = AssetDatabase.GenerateUniqueAssetPath($"{dir}/{Safe(ac.name)}.controller");
                                if (AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(ac), copyPath))
                                {
                                    ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(copyPath);
                                    f.SetValue(layer, ac); arr.SetValue(layer, i);
                                }
                            }
                            controllers.Add(ac);
                        }
                        desc.GetType().GetField(field).SetValue(desc, arr);
                    }
                foreach (var ac in controllers)
                    foreach (var l in ac.layers) Walk(l.stateMachine, m => { if (m is AnimationClip c && !clips.Contains(c)) clips.Add(c); return m; });
                foreach (var c in clips)
                {
                    foreach (var b in AnimationUtility.GetCurveBindings(c)) Add(b);
                    foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(c)) { Add(b); refPaths.Add(b.path); }
                }
            }

            void Add(EditorCurveBinding b)
            {
                if (!byPath.TryGetValue(b.path, out var l)) byPath[b.path] = l = new List<EditorCurveBinding>();
                l.Add(b);
            }

            static void Walk(AnimatorStateMachine sm, System.Func<Motion, Motion> f)
            {
                foreach (var s in sm.states) { var m = s.state.motion; if (m) { var n = WalkMotion(m, f); if (n != m) s.state.motion = n; } }
                foreach (var c in sm.stateMachines) Walk(c.stateMachine, f);
            }

            static Motion WalkMotion(Motion m, System.Func<Motion, Motion> f)
            {
                if (m is BlendTree bt)
                {
                    var ch = bt.children; bool changed = false;
                    for (int i = 0; i < ch.Length; i++)
                    {
                        if (!ch[i].motion) continue;
                        var n = WalkMotion(ch[i].motion, f);
                        if (n != ch[i].motion) { ch[i].motion = n; changed = true; }
                    }
                    if (changed) bt.children = ch;
                    return bt;
                }
                return f(m);
            }

            /// <summary>True when the only animations on this object are on/off and blendshapes (so it can be merged).</summary>
            public bool OnlyToggledOrLinked(string path)
            {
                if (refPaths.Contains(path)) return false;
                if (!byPath.TryGetValue(path, out var l)) return true;
                return l.All(b => (b.type == typeof(GameObject) && b.propertyName == "m_IsActive") ||
                                  (b.type == typeof(SkinnedMeshRenderer) && b.propertyName.StartsWith("blendShape.")));
            }

            public bool IsToggled(string path) => byPath.TryGetValue(path, out var l) && l.Any(b => b.type == typeof(GameObject) && b.propertyName == "m_IsActive");

            public HashSet<string> AnimatedShapes(string path) => new HashSet<string>(byPath.TryGetValue(path, out var l)
                ? l.Where(b => b.propertyName.StartsWith("blendShape.")).Select(b => b.propertyName.Substring(11)) : Enumerable.Empty<string>());

            public bool IsShapeAnimatedAnywhere(string name) => byPath.Values.Any(l => l.Any(b => b.propertyName == "blendShape." + name));

            /// <summary>Moves the pieces' curves to the merged object: on/off becomes its hide blendshape (off = 100), blendshape curves move over.</summary>
            public void Retarget(List<string> from, string to, Dictionary<string, string> hideOf)
            {
                var set = new HashSet<string>(from);
                foreach (var c in clips.ToList())
                {
                    var bindings = AnimationUtility.GetCurveBindings(c).Where(b => set.Contains(b.path)).ToList();
                    if (bindings.Count == 0) continue;
                    var copy = Edit(c);
                    foreach (var b in bindings)
                    {
                        var curve = AnimationUtility.GetEditorCurve(copy, b);
                        AnimationUtility.SetEditorCurve(copy, b, null);
                        if (curve == null) continue;
                        EditorCurveBinding nb;
                        if (b.type == typeof(GameObject) && b.propertyName == "m_IsActive")
                        {
                            if (!hideOf.TryGetValue(b.path, out var hn)) continue;
                            var keys = curve.keys.Select(k => new Keyframe(k.time, (1 - k.value) * 100f, 0, 0)).ToArray();
                            curve = new AnimationCurve(keys);
                            for (int i = 0; i < curve.length; i++) { AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Constant); AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Constant); }
                            nb = EditorCurveBinding.FloatCurve(to, typeof(SkinnedMeshRenderer), "blendShape." + hn);
                        }
                        else nb = EditorCurveBinding.FloatCurve(to, typeof(SkinnedMeshRenderer), b.propertyName);
                        AnimationUtility.SetEditorCurve(copy, nb, curve);
                        Add(nb);
                    }
                }
                foreach (var p in from) byPath.Remove(p);
            }

            AnimationClip Edit(AnimationClip c)
            {
                if (dir == null) return c;
                if (replaced.TryGetValue(c, out var done)) return done;
                var copy = Object.Instantiate(c);
                copy.name = c.name;
                AssetDatabase.CreateAsset(copy, AssetDatabase.GenerateUniqueAssetPath($"{dir}/Clips/clip {replaced.Count + 1}.anim"));
                replaced[c] = copy;
                int idx = clips.IndexOf(c); clips[idx] = copy;
                return copy;
            }

            public void Save()
            {
                if (replaced.Count == 0) return;
                foreach (var ac in controllers)
                {
                    foreach (var l in ac.layers) Walk(l.stateMachine, m => m is AnimationClip c && replaced.TryGetValue(c, out var n) ? n : m);
                    EditorUtility.SetDirty(ac);
                }
            }
        }

        // ------------------------------------------------------------------ helpers
        static void Folder(string path)
        {
            var parts = path.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        static string Safe(string n)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return string.IsNullOrWhiteSpace(n) ? "Avatar" : n.Trim();
        }
    }

#if INKLINK_VRCSDK
    /// <summary>On upload (after VRCFury): optimize the copy of the avatar that is being built.</summary>
    public class InkLinkOptimizeOnUpload : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder => -5000;   // VRCFury builds at -10000

        public bool OnPreprocessAvatar(GameObject avatar)
        {
            if (!InkLinkOptimize.Enabled || InkLinkOptimize.FindLayers(avatar).Count == 0) return true;
            try
            {
                var r = InkLinkOptimize.Run(avatar, true);
                Debug.Log("[InkLink] Optimized the tattoos for upload:\n" + r);
            }
            catch (System.Exception e)
            {
                Debug.LogError("[InkLink] Couldn't optimize the tattoos (uploading them as they are): " + e);
            }
            return true;
        }
    }
#endif
}
