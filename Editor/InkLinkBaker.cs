using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace InkLink
{
    /// <summary>
    /// Bakes tattoo layers into a copy of a skinned mesh's texture.
    /// The mesh is drawn in UV space, but every pixel knows where it sits on the body in 3D,
    /// so seams, mirrored islands and wrap-around limbs are handled by geometry, not guesswork.
    /// </summary>
    public sealed partial class InkLinkBaker : IDisposable
    {
        public readonly Animator avatar;
        public readonly SkinnedMeshRenderer renderer;
        public readonly int slot;
        /// <summary>All material slots that share the skin material (bodies are often split into several sub-meshes).</summary>
        public readonly int[] slots;

        Mesh _mesh;                 // body baked into world space (rest pose)
        Vector3[] _verts;
        Vector3[] _nrm;
        int[] _tris;                // triangles of the chosen slot (painted into the skin texture)
        int[] _graphTris;           // + extra slots (head...): where the tattoo layer / conform may go
        public readonly int[] extraSlots;
        Transform[] _boneOwner;     // per renderer bone: humanoid bone transform it belongs to
        BoneWeight[] _weights;
        readonly Dictionary<string, Color32[]> _maskCache = new Dictionary<string, Color32[]>();
        readonly Dictionary<string, float> _radiusCache = new Dictionary<string, float>();
        Material _mat;
        RenderTexture _ink;   // coverage + dilated ink are temporary per bake (saves 2 full-size targets of VRAM)
        string _maskOnMesh;   // which cached bone mask is currently in _mesh.colors32 (skip re-uploading the same one)
        public RenderTexture Result { get; private set; }

        /// <summary>UV channel (0-3) of the body mesh the skin texture uses. Resolved once in the constructor.</summary>
        public readonly int uvChannel;

        public InkLinkBaker(Animator avatar, SkinnedMeshRenderer renderer, int slot, int[] extraSlots = null, int uvChannel = 0)
        {
            this.uvChannel = Mathf.Clamp(uvChannel, 0, 3);
            this.extraSlots = extraSlots ?? new int[0];
            this.avatar = avatar;
            this.renderer = renderer;
            this.slot = slot;
            if (!avatar || !avatar.isHuman) throw new ArgumentException("InkLink needs a humanoid avatar (Animator with a Humanoid rig).");
            if (!renderer || !renderer.sharedMesh) throw new ArgumentException("Pick the body SkinnedMeshRenderer.");
            var shader = Shader.Find("Hidden/InkLink/Bake");
            if (!shader) throw new Exception("InkLink bake shader missing - reimport the InkLink package.");
            _mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            slots = SlotsSharing(renderer, slot);
            BuildMesh();
        }

        // ---------- mesh ----------
        void BuildMesh()
        {
            var src = renderer.sharedMesh;
            var baked = new Mesh();
            renderer.BakeMesh(baked, false);
            var bv = baked.vertices;
            var bn = baked.normals;
            Object.DestroyImmediate(baked);
            _weights = src.boneWeights;
            var m = PickBakeMatrix(bv);
            _verts = bv.Select(v => m.MultiplyPoint3x4(v)).ToArray();
            var nrm = bn.Select(n => m.MultiplyVector(n).normalized).ToArray();
            _nrm = nrm;

            _tris = slots.Where(i => i < src.subMeshCount).SelectMany(i => src.GetTriangles(i)).ToArray();
            _graphTris = _tris.Concat(extraSlots.Where(i => i < src.subMeshCount && !slots.Contains(i)).SelectMany(i => src.GetTriangles(i))).ToArray();
            _mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            _mesh.vertices = _verts;
            _mesh.normals = nrm;
            _mesh.SetUVs(0, SkinUVs(src));
            _mesh.colors32 = new Color32[_verts.Length];
            _mesh.SetTriangles(_tris, 0);
            _mesh.SetUVs(1, new List<Vector4>(new Vector4[_verts.Length]));
            BuildWeld();

            // map every skinning bone to the humanoid bone it hangs under (twist bones count as their parent limb)
            _humanSet = new HashSet<Transform>();
            _humanName = new Dictionary<Transform, HumanBodyBones>();
            foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (hb == HumanBodyBones.LastBone) continue;
                var tr = avatar.GetBoneTransform(hb);
                if (tr) { _humanSet.Add(tr); _humanName[tr] = hb; }
            }
            _boneOwner = renderer.bones.Select(b =>
            {
                for (var x = b; x; x = x.parent) if (_humanSet.Contains(x)) return x;
                return null;
            }).ToArray();
        }

        /// <summary>
        /// BakeMesh's space depends on Unity version and where the scale sits in the hierarchy (avatar root scaled,
        /// armature scaled, FBX 0.01...). Instead of trusting one rule, try the candidates and keep the one where
        /// vertices sit closest to the bones that move them.
        /// </summary>
        public string BakeSpaceInfo { get; private set; } = "";

        Matrix4x4 PickBakeMatrix(Vector3[] v)
        {
            var t = renderer.transform;
            var s = t.lossyScale;
            var candidates = new[]
            {
                t.localToWorldMatrix,
                Matrix4x4.TRS(t.position, t.rotation, Vector3.one),
                Matrix4x4.TRS(t.position, t.rotation, new Vector3(1 / s.x, 1 / s.y, 1 / s.z)),
            };
            var bones = renderer.bones;
            if (_weights == null || _weights.Length != v.Length || bones.Length == 0) return candidates[0];
            float best = float.MaxValue; var pick = candidates[0];
            int step = Mathf.Max(1, v.Length / 2000);
            foreach (var m in candidates)
            {
                var d = new List<float>();
                for (int i = 0; i < v.Length; i += step)
                {
                    int bi = _weights[i].boneIndex0;
                    if (bi < 0 || bi >= bones.Length || !bones[bi]) continue;
                    d.Add((m.MultiplyPoint3x4(v[i]) - bones[bi].position).sqrMagnitude);
                }
                if (d.Count == 0) continue;
                d.Sort();
                float med = d[d.Count / 2];
                if (med < best) { best = med; pick = m; BakeSpaceInfo = $"candidate {Array.IndexOf(candidates, m)} median bone distance {Mathf.Sqrt(med):F3} m"; }
            }
            return pick;
        }

        /// <summary>Slots of <paramref name="r"/> that use the same material (or the same skin texture) as <paramref name="slot"/>.</summary>
        public static int[] SlotsSharing(SkinnedMeshRenderer r, int slot)
        {
            var mats = r.sharedMaterials;
            if (slot < 0 || slot >= mats.Length || !mats[slot]) return new[] { Mathf.Max(0, slot) };
            var m = mats[slot];
            var tex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
            return Enumerable.Range(0, mats.Length).Where(i => mats[i] == m ||
                (tex && mats[i] && mats[i].HasProperty("_MainTex") && mats[i].GetTexture("_MainTex") == tex)).ToArray();
        }

        /// <summary>
        /// UVs of <see cref="uvChannel"/> as Vector2. A channel the mesh doesn't have falls back to UV0
        /// (<see cref="UvFallback"/> is set so the window can warn).
        /// </summary>
        public List<Vector2> SkinUVs(Mesh m)
        {
            var l = new List<Vector2>();
            if (uvChannel > 0) m.GetUVs(uvChannel, l);
            UvFallback = uvChannel > 0 && l.Count != m.vertexCount;
            if (uvChannel == 0 || UvFallback) { l.Clear(); m.GetUVs(0, l); }
            return l;
        }
        public bool UvFallback { get; private set; }

        // Diagnostics only (self-test): rebuilt on request from the last bake, so normal use never keeps them in VRAM.
        RenderTexture _dbgCov, _dbgInk;
        public RenderTexture DebugCoverage
        {
            get
            {
                if (!_ink) return null;
                if (!_dbgCov) _dbgCov = MakeRT(_ink.width, _ink.height, "InkLink Coverage (debug)");
                DrawUV(_dbgCov, 1, Color.clear);
                return _dbgCov;
            }
        }
        public RenderTexture DebugInk
        {
            get
            {
                if (!_ink) return null;
                if (!_dbgInk) _dbgInk = MakeRT(_ink.width, _ink.height, "InkLink Ink Dilated (debug)");
                _mat.SetTexture("_Cov", DebugCoverage);
                Graphics.Blit(_ink, _dbgInk, _mat, 2);
                _mat.SetTexture("_Cov", null);
                return _dbgInk;
            }
        }

        /// <summary>
        /// UV channel a material samples the given texture with: Poiyomi stores it in "&lt;texture&gt;UV" (_MainTexUV = 0..3 for UV0-UV3;
        /// higher values are panosphere/world projections -> UV0). Other shaders: UV0.
        /// </summary>
        public static int DetectUvChannel(Material m, string textureProperty)
        {
            string p = (string.IsNullOrEmpty(textureProperty) ? "_MainTex" : textureProperty) + "UV";
            if (!m || !m.HasProperty(p)) return 0;
            int v = Mathf.RoundToInt(m.GetFloat(p));
            return v >= 0 && v <= 3 ? v : 0;
        }

        /// <summary>The project's UV channel: its own choice, or (Auto = -1) what the skin material uses.</summary>
        public static int ResolveUvChannel(InkLinkProject p) =>
            p.uvChannel >= 0 ? Mathf.Clamp(p.uvChannel, 0, 3) : DetectUvChannel(p.originalMaterial, p.textureProperty);

        /// <summary>Diagnostics: how many vertices belong to the body part and how far they are from the bone.</summary>
        public string Stats(HumanBodyBones b)
        {
            var f = GetFrame(b);
            var mask = Mask(new InkLayer { bone = b, spread = 0 });
            var used = new HashSet<int>(_tris);
            var rad = new List<float>(); int n = 0, inRange = 0;
            foreach (int i in used)
            {
                if (mask[i].r < 128) continue; n++;
                var q = _verts[i] - f.origin; float a = Vector3.Dot(q, f.axis);
                if (a < 0 || a > f.length) continue; inRange++;
                rad.Add((q - a * f.axis).magnitude);
            }
            rad.Sort();
            string r = rad.Count == 0 ? "-" : $"{rad[0]:F3}/{rad[rad.Count / 2]:F3}/{rad[rad.Count - 1]:F3}";
            return $"{b}: masked={n} inRange={inRange} radius min/med/max={r}";
        }
        HashSet<Transform> _humanSet;
        Dictionary<Transform, HumanBodyBones> _humanName;

        public int VertexCount => _verts.Length;
        public int TriangleCount => _tris.Length / 3;

        // ---------- bone geometry ----------
        public struct Frame { public Vector3 origin, axis, fwd, side; public float length; public float upSign; }

        static readonly Dictionary<HumanBodyBones, HumanBodyBones[]> Child = new Dictionary<HumanBodyBones, HumanBodyBones[]>
        {
            { HumanBodyBones.Hips, new[] { HumanBodyBones.Spine } },
            { HumanBodyBones.Spine, new[] { HumanBodyBones.Chest, HumanBodyBones.Neck } },
            { HumanBodyBones.Chest, new[] { HumanBodyBones.UpperChest, HumanBodyBones.Neck } },
            { HumanBodyBones.UpperChest, new[] { HumanBodyBones.Neck } },
            { HumanBodyBones.Neck, new[] { HumanBodyBones.Head } },
            { HumanBodyBones.LeftShoulder, new[] { HumanBodyBones.LeftUpperArm } },
            { HumanBodyBones.RightShoulder, new[] { HumanBodyBones.RightUpperArm } },
            { HumanBodyBones.LeftUpperArm, new[] { HumanBodyBones.LeftLowerArm } },
            { HumanBodyBones.RightUpperArm, new[] { HumanBodyBones.RightLowerArm } },
            { HumanBodyBones.LeftLowerArm, new[] { HumanBodyBones.LeftHand } },
            { HumanBodyBones.RightLowerArm, new[] { HumanBodyBones.RightHand } },
            { HumanBodyBones.LeftUpperLeg, new[] { HumanBodyBones.LeftLowerLeg } },
            { HumanBodyBones.RightUpperLeg, new[] { HumanBodyBones.RightLowerLeg } },
            { HumanBodyBones.LeftLowerLeg, new[] { HumanBodyBones.LeftFoot } },
            { HumanBodyBones.RightLowerLeg, new[] { HumanBodyBones.RightFoot } },
            { HumanBodyBones.LeftFoot, new[] { HumanBodyBones.LeftToes } },
            { HumanBodyBones.RightFoot, new[] { HumanBodyBones.RightToes } },
        };

        /// <summary>Body parts a tattoo can be placed on.</summary>
        public static readonly HumanBodyBones[] Placeable =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };

        Transform ChildOf(HumanBodyBones b)
        {
            if (!Child.TryGetValue(b, out var kids)) return null;
            foreach (var k in kids) { var t = avatar.GetBoneTransform(k); if (t) return t; }
            return null;
        }

        public Frame GetFrame(HumanBodyBones b)
        {
            var bt = avatar.GetBoneTransform(b);
            if (!bt) throw new ArgumentException($"This avatar has no {b} bone.");
            var root = avatar.transform;
            var f = new Frame { origin = bt.position };
            var ct = ChildOf(b);
            if (ct)
            {
                f.axis = (ct.position - bt.position).normalized;
                f.length = Vector3.Distance(ct.position, bt.position);
            }
            else
            {
                // end bones (head, hands): continue the direction from the parent
                var p = bt.parent ? bt.parent.position : bt.position - root.up;
                f.axis = (bt.position - p).normalized;
                if (b == HumanBodyBones.Head) f.axis = root.up;
                f.length = b == HumanBodyBones.Head ? 0.22f * root.lossyScale.y : 0.12f * root.lossyScale.y;
            }
            // decal "up" points back toward the body, like on a real person standing with arms down:
            // legs and arms bones point away from the torso, so they get flipped; spine/neck/head point up already
            f.upSign = IsLimb(b) || Vector3.Dot(f.axis, root.up) < -0.5f ? -1f : 1f;
            var upAxis = f.axis * f.upSign;
            var fwd = Vector3.ProjectOnPlane(root.forward, upAxis);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(root.up, upAxis);
            f.fwd = fwd.normalized;
            f.side = Vector3.Cross(upAxis, f.fwd).normalized;
            return f;
        }

        /// <summary>
        /// Body parts the tattoo may paint on: the chosen one plus everything up to <see cref="InkLayer.spread"/> steps away
        /// in the skeleton (parent/children), but never the opposite arm or leg.
        /// </summary>
        HashSet<Transform> MaskBones(InkLayer l)
        {
            var set = new HashSet<Transform>();
            var start = avatar.GetBoneTransform(l.bone);
            if (!start) return set;
            string side = l.bone.ToString().StartsWith("Left") ? "Left" : l.bone.ToString().StartsWith("Right") ? "Right" : null;
            string other = side == "Left" ? "Right" : side == "Right" ? "Left" : null;
            if (l.spread >= 5) { foreach (var h in _humanSet) set.Add(h); set.Add(start); return set; }   // whole body
            var frontier = new List<Transform> { start };
            set.Add(start);
            for (int depth = 0; depth < l.spread; depth++)
            {
                var next = new List<Transform>();
                foreach (var t in frontier)
                    foreach (var n in HumanNeighbours(t))
                    {
                        if (set.Contains(n)) continue;
                        if (other != null && _humanName.TryGetValue(n, out var hn) && hn.ToString().StartsWith(other)) continue;
                        set.Add(n); next.Add(n);
                    }
                frontier = next;
            }
            // the torso is one surface: spine bones always see each other
            if (IsTorso(l.bone) && l.spread > 0)
                foreach (var h in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
                { var t = avatar.GetBoneTransform(h); if (t) set.Add(t); }
            return set;
        }

        IEnumerable<Transform> HumanNeighbours(Transform t)
        {
            for (var x = t.parent; x; x = x.parent)
                if (_humanSet.Contains(x)) { yield return x; break; }
            foreach (var h in _humanSet)
                if (h != t && HumanParent(h) == t) yield return h;
        }

        Transform HumanParent(Transform t)
        {
            for (var x = t.parent; x; x = x.parent) if (_humanSet.Contains(x)) return x;
            return null;
        }

        static bool IsLimb(HumanBodyBones b)
        {
            var n = b.ToString();
            return n.Contains("Arm") || n.Contains("Hand") || n.Contains("Shoulder") || n.Contains("Leg") || n.Contains("Foot") || n.Contains("Toes");
        }

        static bool IsTorso(HumanBodyBones b) =>
            b == HumanBodyBones.Hips || b == HumanBodyBones.Spine || b == HumanBodyBones.Chest || b == HumanBodyBones.UpperChest;

        static readonly string[] BreastWords = { "breast", "boob", "bust", "oppai", "mune", "tits" };
        static bool IsBreastBone(Transform b) => b && BreastWords.Any(w => b.name.IndexOf(w, System.StringComparison.OrdinalIgnoreCase) >= 0);
        public static bool HasBreastBones(SkinnedMeshRenderer r) => r && r.bones.Any(IsBreastBone);

        // G channel of the mask: how much each vertex moves with breast bones (for "Leave breasts bare")
        Color32[] Mask(InkLayer l)
        {
            string key = $"{l.bone}|{l.spread}";
            if (_maskCache.TryGetValue(key, out var c)) return c;
            var set = MaskBones(l);
            var own = _boneOwner.Select(o => o && set.Contains(o)).ToArray();
            var breast = renderer.bones.Select(IsBreastBone).ToArray();
            c = new Color32[_verts.Length];
            for (int i = 0; i < c.Length; i++)
            {
                float w = 0, bwt = 0;
                if (i < _weights.Length)
                {
                    var bw = _weights[i];
                    if (bw.weight0 > 0 && breast[bw.boneIndex0]) bwt += bw.weight0;
                    if (bw.weight1 > 0 && breast[bw.boneIndex1]) bwt += bw.weight1;
                    if (bw.weight2 > 0 && breast[bw.boneIndex2]) bwt += bw.weight2;
                    if (bw.weight3 > 0 && breast[bw.boneIndex3]) bwt += bw.weight3;
                    if (bw.weight0 > 0 && own[bw.boneIndex0]) w += bw.weight0;
                    if (bw.weight1 > 0 && own[bw.boneIndex1]) w += bw.weight1;
                    if (bw.weight2 > 0 && own[bw.boneIndex2]) w += bw.weight2;
                    if (bw.weight3 > 0 && own[bw.boneIndex3]) w += bw.weight3;
                }
                byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(w * 255), 0, 255);
                c[i] = new Color32(v, (byte)Mathf.Clamp(Mathf.RoundToInt(bwt * 255), 0, 255), v, 255);
            }
            _maskCache[key] = c;
            return c;
        }

        /// <summary>Typical distance of the skin from the bone (used to convert degrees to centimeters).</summary>
        public float Radius(InkLayer l, Frame f)
        {
            string key = $"{l.bone}";
            if (_radiusCache.TryGetValue(key, out var r)) return r;
            var mask = Mask(new InkLayer { bone = l.bone, spread = 0 });
            var list = new List<float>();
            foreach (int i in _tris.Distinct())
            {
                if (mask[i].r < 128) continue;
                var q = _verts[i] - f.origin;
                float a = Vector3.Dot(q, f.axis);
                if (a < 0 || a > f.length) continue;
                list.Add((q - a * f.axis).magnitude);
            }
            if (list.Count == 0) r = 0.05f;
            else { list.Sort(); r = list[list.Count / 2]; }
            _radiusCache[key] = r;
            return r;
        }

        // ---------- baking ----------
        static RenderTexture Temp(int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.filterMode = FilterMode.Bilinear; rt.wrapMode = TextureWrapMode.Clamp;
            return rt;
        }

        static RenderTexture MakeRT(int w, int h, string name, bool forDisplay = false)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            { name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = forDisplay ? FilterMode.Trilinear : FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            // the live preview is shown on curved skin seen at an angle: mipmaps + anisotropic filtering keep it sharp
            if (forDisplay) { rt.useMipMap = true; rt.autoGenerateMips = true; rt.anisoLevel = 8; }
            rt.Create();
            return rt;
        }

        void EnsureTargets(int w, int h)
        {
            if (Result && Result.width == w && Result.height == h) return;
            ReleaseTargets();
            _ink = MakeRT(w, h, "InkLink Ink");
            Result = MakeRT(w, h, "InkLink Result", true);
        }

        void DrawUV(RenderTexture target, int pass, Color? clear)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = target;
            if (clear.HasValue) GL.Clear(true, true, clear.Value);
            GL.PushMatrix();
            GL.LoadIdentity();
            GL.LoadProjectionMatrix(Matrix4x4.identity);
            _mat.SetPass(pass);
            Graphics.DrawMeshNow(_mesh, Matrix4x4.identity, 0);
            GL.PopMatrix();
            RenderTexture.active = prev;
        }

        /// <summary>Bakes all enabled layers over <paramref name="baseTex"/>. Result stays in <see cref="Result"/>.</summary>
        public RenderTexture Bake(Texture baseTex, IList<InkLayer> layers, int size = 0)
        {
            layers = ExpandPaths(layers);
            // bake at the skin texture's size, but never tiny (solid-colour skins are often 4x4 or 32x32)
            int w = baseTex ? Mathf.Max(baseTex.width, 1024) : 2048, h = baseTex ? Mathf.Max(baseTex.height, 1024) : 2048;
            if (size > 0) { float k = size / (float)Mathf.Max(w, h); w = Mathf.RoundToInt(w * k); h = Mathf.RoundToInt(h * k); }
            EnsureTargets(w, h);

            var prev = RenderTexture.active;
            RenderTexture.active = _ink;
            GL.Clear(true, true, Color.clear);
            RenderTexture.active = prev;

            foreach (var l in layers)
            {
                if (l == null || !l.enabled || !l.image) continue;
                if (!avatar.GetBoneTransform(l.bone)) continue;
                var f = GetFrame(l.bone);
                float radius = Radius(l, f);
                string mk = $"{l.bone}|{l.spread}";
                if (_maskOnMesh != mk) { _mesh.colors32 = Mask(l); _maskOnMesh = mk; }   // masks are cached; only upload a different one
                _mat.SetTexture("_Decal", l.image);
                InkLinkApply.SetAnimation(_mat, l);   // painted into the skin: the first frame only
                _mat.SetVector("_Origin", f.origin);
                _mat.SetVector("_Axis", f.axis * f.upSign);
                _mat.SetVector("_Fwd", f.fwd);
                _mat.SetVector("_Side", f.side);
                _mat.SetFloat("_Mode", l.mode == InkShape.Path ? 2f : (float)l.mode);   // Path = precomputed sticker coords like Conform
                if (l.mode == InkShape.Conform) _mesh.SetUVs(1, Conform(l, f, _mesh.colors32));
                if (l.mode == InkShape.Path) _mesh.SetUVs(1, PathCoords(l));
                // "along" is measured from the bone start; the shader axis is flipped for legs
                _mat.SetFloat("_Center", l.along * f.length * f.upSign);
                _mat.SetFloat("_Angle", l.around * Mathf.Deg2Rad);
                bool isPath = l.mode == InkShape.Path;   // a Path moves its points instead
                _mat.SetFloat("_Sideways", isPath ? 0 : l.sidewaysCm / 100f);
                _mat.SetFloat("_UpDown", isPath ? 0 : l.upDownCm / 100f);
                _mat.SetVector("_Size", new Vector4(l.WidthMeters, l.HeightMeters, 0, 0));
                _mat.SetFloat("_Rot", l.rotation * Mathf.Deg2Rad);
                _mat.SetFloat("_Radius", radius);
                // the bone mask already keeps the tattoo on this body part; the distance limit is only a safety net
                // for "Only this body part" = off (stops a leg tattoo jumping onto the other leg)
                _mat.SetFloat("_MaxRadius", l.limitToBodyPart ? 10f : Mathf.Max(radius * 2.5f, 0.04f));
                _mat.SetFloat("_UseMask", l.limitToBodyPart && l.mode != InkShape.Path ? 1 : 0);
                _mat.SetFloat("_SkipBreasts", l.skipBreasts ? 1 : 0);
                var hips = avatar.GetBoneTransform(HumanBodyBones.Hips);
                string bn = l.bone.ToString();
                _mat.SetVector("_MidPoint", hips ? hips.position : avatar.transform.position);
                _mat.SetVector("_MidNormal", avatar.transform.right);
                _mat.SetFloat("_MidSide", !l.stopAtCentre || l.mode == InkShape.Path ? 0f : bn.StartsWith("Left") ? -1f : bn.StartsWith("Right") ? 1f : 0f);
                _mat.SetFloat("_FlipX", l.mirror ? 1 : 0);
                _mat.SetFloat("_RepeatY", l.mode == InkShape.Path && l.pathRepeat ? (l.pathTiles > 0 ? l.pathTiles : 100000f) : 0f);
                _mat.SetFloat("_Opacity", l.opacity);
                _mat.SetFloat("_Brightness", l.brightness);
                _mat.SetFloat("_EdgeFade", l.edgeFade / 100f);
                _mat.SetFloat("_Turns", l.keepWrapping && !l.fillAround ? 2f : 0f);
                _mat.SetFloat("_Fill", l.fillAround ? 1f : 0f);
                _mat.SetColor("_Tint", l.tint);
                DrawUV(_ink, 0, null);
            }

            // coverage (which texels the body part's UVs use) and the dilated ink only live for this bake
            var cov = Temp(w, h);
            var ink2 = Temp(w, h);
            try
            {
                DrawUV(cov, 1, Color.clear);
                _mat.SetTexture("_Cov", cov);
                Graphics.Blit(_ink, ink2, _mat, 2);
                _mat.SetTexture("_Ink", ink2);
                Graphics.Blit(baseTex ? baseTex : Texture2D.whiteTexture, Result, _mat, 3);
            }
            finally
            {
                _mat.SetTexture("_Cov", null); _mat.SetTexture("_Ink", null);
                RenderTexture.ReleaseTemporary(cov); RenderTexture.ReleaseTemporary(ink2);
            }
            return Result;
        }

        /// <summary>Copies <see cref="Result"/> to a readable Texture2D (sRGB).</summary>
        public Texture2D ReadResult() => Read(Result);

        public static Texture2D Read(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, false);
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            return t;
        }

        /// <summary>Fraction of UV area that more than one triangle of the chosen body part uses (mirrored/shared UVs).</summary>
        public float SharedUvFraction(InkLayer l, int res = 256)
        {
            var mask = Mask(l);
            var hits = new byte[res * res];
            var owner = new int[res * res];
            int shared = 0, total = 0;
            var uv = _mesh.uv;
            var f = GetFrame(l.bone);
            for (int t = 0; t < _tris.Length; t += 3)
            {
                int a = _tris[t], b = _tris[t + 1], c = _tris[t + 2];
                if (mask[a].r < 128 && mask[b].r < 128 && mask[c].r < 128) continue;
                // side of the body this triangle is on (left/right of the bone plane) - mirrored UV pairs sit on opposite sides
                var center = (uv[a] + uv[b] + uv[c]) / 3f;
                int px = Mathf.Clamp((int)(center.x * res), 0, res - 1), py = Mathf.Clamp((int)(center.y * res), 0, res - 1);
                int id = py * res + px;
                var wc = (_verts[a] + _verts[b] + _verts[c]) / 3f;
                int sideId = Vector3.Dot(wc - avatar.transform.position, avatar.transform.right) >= 0 ? 1 : 2;
                if (hits[id] == 0) { hits[id] = 1; owner[id] = sideId; total++; }
                else if (owner[id] != sideId && owner[id] != 3) { owner[id] = 3; shared++; }
            }
            return total == 0 ? 0 : (float)shared / total;
        }

        void ReleaseTargets()
        {
            foreach (var rt in new[] { _ink, Result, _dbgCov, _dbgInk }) if (rt) { rt.Release(); Object.DestroyImmediate(rt); }
            _ink = null; Result = null; _dbgCov = _dbgInk = null;
        }

        // ---------- Tattoo layer: overlay mesh with the image's own UVs ----------
        /// <summary>
        /// Builds a thin copy of the skin under each enabled tattoo: same vertices, bone weights and blendshapes as the
        /// body (so it moves exactly with it), UV0 = position inside the tattoo image, UV1 = body UV. One submesh per tattoo.
        /// </summary>
        public Mesh BuildOverlay(IList<InkLayer> layers, out List<InkLayer> used)
        {
            layers = ExpandPaths(layers);
            used = new List<InkLayer>();
            var src = renderer.sharedMesh;
            var mv = src.vertices; var mn = src.normals; var muv = SkinUVs(src);
            var bw = src.boneWeights; var mcol = src.colors32;
            // mesh space -> world scale, for a tiny push along the normal (no z-fighting with the skin)
            float scale = 1f;
            {
                var a = new Bounds(_verts[0], Vector3.zero); foreach (var v in _verts) a.Encapsulate(v);
                if (src.bounds.size.magnitude > 1e-6f) scale = a.size.magnitude / src.bounds.size.magnitude;
            }
            float push = 0.0002f / Mathf.Max(scale, 1e-6f);

            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uv0 = new List<Vector2>(); var uv1 = new List<Vector2>();
            var uv2 = new List<Vector2>();   // one turn around the limb in image UVs (wrap): the shader draws extra turns overlapping
            var weights = new List<BoneWeight>(); var srcIndex = new List<int>(); var subs = new List<int[]>();
            foreach (var l in layers)
            {
                if (l == null || !l.enabled || !l.image || !avatar.GetBoneTransform(l.bone)) continue;
                var duv = DecalUVs(l, out bool[] valid);
                bool repeatY = l.mode == InkShape.Path && l.pathRepeat;
                var map = new Dictionary<int, int>(); var tris = new List<int>();
                for (int t = 0; t < _graphTris.Length; t += 3)
                {
                    int a = _graphTris[t], b = _graphTris[t + 1], c = _graphTris[t + 2];
                    if (!valid[a] || !valid[b] || !valid[c]) continue;
                    Vector2 ua = duv[a], ub = duv[b], uc = duv[c];
                    bool seam = false;
                    if (_wrapX != null)
                    {
                        float xa = _wrapX[a], xb = _wrapX[b], xc = _wrapX[c];
                        if (Mathf.Max(xa, Mathf.Max(xb, xc)) - Mathf.Min(xa, Mathf.Min(xb, xc)) > 0.5f)
                        {
                            // triangle straddles the back seam: move its "far side" vertices by one turn so it is continuous
                            seam = true;
                            if (xa > 0) ua -= _wrapShift[a]; if (xb > 0) ub -= _wrapShift[b]; if (xc > 0) uc -= _wrapShift[c];
                        }
                    }
                    float minX = Mathf.Min(ua.x, Mathf.Min(ub.x, uc.x)), maxX = Mathf.Max(ua.x, Mathf.Max(ub.x, uc.x));
                    float minY = Mathf.Min(ua.y, Mathf.Min(ub.y, uc.y)), maxY = Mathf.Max(ua.y, Mathf.Max(ub.y, uc.y));
                    Vector2 turn = _wrapShift != null && (l.keepWrapping || l.fillAround) ? _wrapShift[a] : Vector2.zero;
                    bool hit = false;
                    for (int k = -2; k <= 2 && !hit; k++)
                    {
                        if (k != 0 && turn == Vector2.zero) continue;
                        Vector2 o = turn * k;
                        hit = !(maxX + o.x < 0 || minX + o.x > 1 || maxY + o.y < 0 || minY + o.y > (repeatY ? (l.pathTiles > 0 ? l.pathTiles : 100000f) : 1));
                    }
                    if (!hit) continue;                                                // nowhere near the image
                    // a jump in the image coordinates that the triangle's real size can't explain (projection flipping to the other side,
                    // a wrap seam...) = broken triangle. Measured in metres, so a SMALL tattoo inside one big triangle is still kept.
                    if (!seam && (maxX - minX > 0.5f || maxY - minY > 0.5f))
                    {
                        Vector3 qa = _verts[a], qb = _verts[b], qc = _verts[c];
                        float e = Mathf.Max((qa - qb).magnitude, Mathf.Max((qb - qc).magnitude, (qc - qa).magnitude));
                        if ((maxX - minX) * l.WidthMeters > e * 1.5f + 0.01f || (maxY - minY) * l.HeightMeters > e * 1.5f + 0.01f) continue;
                    }
                    // path: a triangle whose corners belong to far-apart parts of the path would squeeze the whole image into a thin line
                    if (l.mode == InkShape.Path)
                    {
                        Vector3 pa = _verts[a], pb = _verts[b], pc = _verts[c];
                        float edge = Mathf.Max((pa - pb).magnitude, Mathf.Max((pb - pc).magnitude, (pc - pa).magnitude));
                        if ((maxY - minY) * l.HeightMeters > edge * 1.5f + 0.01f) continue;   // corners far apart along the path, close on the skin
                        if ((maxX - minX) * l.WidthMeters > edge * 1.5f + 0.01f) continue;    // ...or across it (e.g. both sides of a leg)
                    }
                    var tuv = new[] { ua, ub, uc }; int corner = 0;
                    foreach (int vi in new[] { a, b, c })
                    {
                        if (seam)
                        {
                            // seam triangles get their own vertex copies (their UVs differ from the neighbours')
                            var n0 = mn != null && mn.Length > vi ? mn[vi] : Vector3.zero;
                            tris.Add(verts.Count);
                            verts.Add(mv[vi] + n0 * push); norms.Add(n0); uv0.Add(tuv[corner++]); uv1.Add(muv[vi]);
                            uv2.Add(_wrapShift != null && (l.keepWrapping || l.fillAround) ? _wrapShift[vi] : Vector2.zero);
                            weights.Add(bw.Length > vi ? bw[vi] : default); srcIndex.Add(vi);
                            continue;
                        }
                        if (!map.TryGetValue(vi, out int ni))
                        {
                            ni = verts.Count; map[vi] = ni;
                            var n = mn != null && mn.Length > vi ? mn[vi] : Vector3.zero;
                            verts.Add(mv[vi] + n * push); norms.Add(n);
                            uv0.Add(duv[vi]); uv1.Add(muv[vi]);
                            uv2.Add(_wrapShift != null && (l.keepWrapping || l.fillAround) ? _wrapShift[vi] : Vector2.zero);
                            weights.Add(bw.Length > vi ? bw[vi] : default);
                            srcIndex.Add(vi);
                        }
                        tris.Add(ni);
                    }
                }
                if (tris.Count == 0) continue;
                subs.Add(tris.ToArray()); used.Add(l);
            }
            if (subs.Count == 0) return null;

            var m = new Mesh { name = "InkLink tattoo layer", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uv0); m.SetUVs(1, uv1); m.SetUVs(2, uv2);
            m.SetColors(SkinColors(srcIndex));   // skin colour under each vertex (keeps ink colours true on every material)
            m.boneWeights = weights.ToArray();
            m.bindposes = src.bindposes;
            m.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) m.SetTriangles(subs[i], i);
            // blendshapes: copy the ones that move these vertices (body sliders, breast size...)
            var dv = new Vector3[mv.Length]; var dn = new Vector3[mv.Length]; var dt = new Vector3[mv.Length];
            for (int s = 0; s < src.blendShapeCount; s++)
            {
                int frames = src.GetBlendShapeFrameCount(s);
                var fv = new List<Vector3[]>(); bool moves = false;
                for (int f = 0; f < frames; f++)
                {
                    src.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    var sub = new Vector3[srcIndex.Count];
                    for (int i = 0; i < sub.Length; i++) { sub[i] = dv[srcIndex[i]]; if (!moves && sub[i].sqrMagnitude > 1e-14f) moves = true; }
                    fv.Add(sub);
                }
                // keep every shape (even unmoving ones) so indices/names match the body for animations
                for (int f = 0; f < frames; f++)
                    m.AddBlendShapeFrame(src.GetBlendShapeName(s), src.GetBlendShapeFrameWeight(s, f), moves ? fv[f] : new Vector3[srcIndex.Count], null, null);
            }
            m.bounds = src.bounds;
            return m;
        }

        /// <summary>Skin colour (main texture x colour of that vertex's own material) under each vertex.</summary>
        List<Color> SkinColors(List<int> idx)
        {
            var src = renderer.sharedMesh;
            var sub = new int[src.vertexCount];
            for (int sm = 0; sm < src.subMeshCount; sm++) foreach (int v in src.GetTriangles(sm)) sub[v] = sm;
            var mats = renderer.sharedMaterials; var uv = SkinUVs(src);
            var cache = new Dictionary<int, (Color[] px, int w, Color tint)>();
            var outc = new List<Color>(idx.Count);
            foreach (int v in idx)
            {
                int sm = sub[v];
                if (!cache.TryGetValue(sm, out var c))
                {
                    var mat = sm < mats.Length ? mats[sm] : null;
                    var tex = mat ? mat.mainTexture : null;
                    Color[] px = null; int w = 0;
                    if (tex)
                    {
                        var rt = RenderTexture.GetTemporary(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                        Graphics.Blit(tex, rt);
                        var t2 = Read(rt); px = t2.GetPixels(); w = 256; Object.DestroyImmediate(t2);
                        RenderTexture.ReleaseTemporary(rt);
                    }
                    var tint = mat && mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
                    c = (px, w, tint); cache[sm] = c;
                }
                Color col = Color.white;
                if (c.px != null && v < uv.Count)
                {
                    float u = Mathf.Repeat(uv[v].x, 1f), y = Mathf.Repeat(uv[v].y, 1f);
                    col = c.px[Mathf.Clamp((int)(y * c.w), 0, c.w - 1) * c.w + Mathf.Clamp((int)(u * c.w), 0, c.w - 1)];
                }
                col *= c.tint; col.a = 1;
                outc.Add(col);
            }
            return outc;
        }

        Vector2[] _wrapShift; float[] _wrapX;

        /// <summary>Per-vertex position inside the tattoo image (0..1) - the CPU twin of the bake shader.</summary>
        Vector2[] DecalUVs(InkLayer l, out bool[] valid)
        {
            var f = GetFrame(l.bone);
            float radius = Radius(l, f);
            var mask = Mask(l);
            Vector3 axisU = f.axis * f.upSign;
            float center = l.along * f.length * f.upSign;
            float ang = l.around * Mathf.Deg2Rad;
            Vector3 d = Mathf.Cos(ang) * f.fwd + Mathf.Sin(ang) * f.side;
            Vector3 t = -Mathf.Sin(ang) * f.fwd + Mathf.Cos(ang) * f.side;
            float maxR = l.limitToBodyPart ? 10f : Mathf.Max(radius * 2.5f, 0.04f);
            var hips = avatar.GetBoneTransform(HumanBodyBones.Hips);
            Vector3 midP = hips ? hips.position : avatar.transform.position, midN = avatar.transform.right;
            string bn = l.bone.ToString();
            float midSide = !l.stopAtCentre ? 0f : bn.StartsWith("Left") ? -1f : bn.StartsWith("Right") ? 1f : 0f;
            List<Vector4> dem = l.mode == InkShape.Conform ? Conform(l, f, mask) : l.mode == InkShape.Path ? PathCoords(l) : null;
            bool path = l.mode == InkShape.Path;
            float rs = Mathf.Sin(l.rotation * Mathf.Deg2Rad), rc = Mathf.Cos(l.rotation * Mathf.Deg2Rad);
            float W = Mathf.Max(l.WidthMeters, 1e-5f), H = Mathf.Max(l.HeightMeters, 1e-5f);

            var uv = new Vector2[_verts.Length]; valid = new bool[_verts.Length];
            _wrapShift = l.mode == InkShape.Wrap ? new Vector2[_verts.Length] : null;
            _wrapX = l.mode == InkShape.Wrap ? new float[_verts.Length] : null;
            for (int i = 0; i < _verts.Length; i++)
            {
                if (l.limitToBodyPart && !path && mask[i].r < 128) continue;
                if (l.skipBreasts && mask[i].g >= 100) continue;
                var q = _verts[i] - f.origin;
                float along = Vector3.Dot(q, axisU);
                var r = q - along * axisU;
                float radial = r.magnitude;
                if (radial > maxR && !path) continue;
                if (midSide != 0 && !path && midSide * Vector3.Dot(_verts[i] - midP, midN) < 0) continue;
                Vector2 p;
                if (l.mode == InkShape.Conform || path)
                {
                    if (dem[i].w < 0.5f) continue;
                    p = new Vector2(dem[i].x, dem[i].y);
                }
                else if (l.mode == InkShape.Wrap)
                {
                    float rr = l.fillAround ? W / (2 * Mathf.PI) : Mathf.Lerp(radius, radial, 0.8f);   // fill: one turn = the image width
                    float theta = Mathf.Atan2(Vector3.Dot(r, f.side), Vector3.Dot(r, f.fwd)) - ang;
                    theta -= 2 * Mathf.PI * Mathf.Floor((theta + Mathf.PI) / (2 * Mathf.PI));
                    p = new Vector2(-theta * rr, along - center);
                    // one full turn around the limb, expressed in image UVs (used to stitch triangles across the seam)
                    float per = 2 * Mathf.PI * rr;
                    _wrapShift[i] = new Vector2(rc * per / W, -rs * per / H);
                    _wrapX[i] = p.x / per;   // -0.5..0.5 turns
                }
                else
                {
                    if (Vector3.Dot(r, d) <= 0 || Vector3.Dot(_nrm[i], d) < 0.15f) continue;
                    p = new Vector2(-Vector3.Dot(r, t), along - center);
                }
                if (!path) { p.x -= l.sidewaysCm / 100f; p.y -= l.upDownCm / 100f; }
                var u = new Vector2((rc * p.x + rs * p.y) / W + 0.5f, (-rs * p.x + rc * p.y) / H + 0.5f);
                uv[i] = u; valid[i] = true;
            }
            return uv;
        }

        // ---------- Conform: discrete exponential map ----------
        // Spreads 2D "sticker" coordinates outward over the mesh from the tattoo's centre (Dijkstra over the welded
        // vertex graph, each vertex carrying a tangent frame that is parallel-transported from its parent).
        // Result: the image follows the skin like a real transfer, with no projection stretching on curves.
        int[] _weld;            // vertex -> welded vertex (UV seams split vertices; geometry doesn't)
        Vector3[] _wpos, _wnrm;
        List<int>[] _adj;
        bool[] _inGraph;

        void BuildWeld()
        {
            var map = new Dictionary<Vector3Int, int>();
            _weld = new int[_verts.Length];
            var pos = new List<Vector3>(); var nr = new List<Vector3>();
            for (int i = 0; i < _verts.Length; i++)
            {
                var key = Vector3Int.RoundToInt(_verts[i] * 20000f);   // 0.05 mm
                if (!map.TryGetValue(key, out int id)) { id = pos.Count; map[key] = id; pos.Add(_verts[i]); nr.Add(Vector3.zero); }
                _weld[i] = id; nr[id] += _nrm[i];
            }
            _wpos = pos.ToArray();
            _wnrm = nr.Select(n => n.sqrMagnitude > 1e-12f ? n.normalized : Vector3.up).ToArray();
            _adj = new List<int>[_wpos.Length];
            for (int i = 0; i < _adj.Length; i++) _adj[i] = new List<int>(6);
            void Link(int a, int b) { if (a != b && !_adj[a].Contains(b)) { _adj[a].Add(b); _adj[b].Add(a); } }
            _inGraph = new bool[_wpos.Length];
            for (int t = 0; t < _graphTris.Length; t += 3)
            {
                int a = _weld[_graphTris[t]], b = _weld[_graphTris[t + 1]], c = _weld[_graphTris[t + 2]];
                Link(a, b); Link(b, c); Link(c, a);
                _inGraph[a] = _inGraph[b] = _inGraph[c] = true;
            }
        }

        List<Vector4> Conform(InkLayer l, Frame f, Color32[] mask)
        {
            int n = _wpos.Length;
            float ang = l.around * Mathf.Deg2Rad;
            Vector3 d = Mathf.Cos(ang) * f.fwd + Mathf.Sin(ang) * f.side;
            Vector3 t = -Mathf.Sin(ang) * f.fwd + Mathf.Cos(ang) * f.side;
            Vector3 axisU = f.axis * f.upSign;
            Vector3 c = f.origin + f.axis * (l.along * f.length);

            var ok = new bool[n];
            bool useMask = l.limitToBodyPart;
            for (int i = 0; i < _verts.Length; i++)
                if ((!useMask || mask[i].r > 127) && _inGraph[_weld[i]]) ok[_weld[i]] = true;

            // seed: the outermost skin point on the ray from the bone towards "around"
            int seed = -1; float bestPerp = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (!ok[i]) continue;
                var r = _wpos[i] - c; float a = Vector3.Dot(r, d);
                if (a <= 0 || Vector3.Dot(_wnrm[i], d) < 0) continue;
                float perp = (r - a * d).magnitude;
                if (perp < bestPerp) { bestPerp = perp; seed = i; }
            }
            var outp = new List<Vector4>(new Vector4[_verts.Length]);
            if (seed < 0) return outp;
            // among points right on the ray, take the outermost (breast surface, not the chest behind it)
            float bestOut = float.MinValue; int s2 = seed;
            for (int i = 0; i < n; i++)
            {
                if (!ok[i]) continue;
                var r = _wpos[i] - c; float a = Vector3.Dot(r, d);
                if (a <= 0 || Vector3.Dot(_wnrm[i], d) < 0) continue;
                if ((r - a * d).magnitude < bestPerp + 0.004f && a > bestOut) { bestOut = a; s2 = i; }
            }
            seed = s2;

            var e1 = new Vector3[n]; var e2 = new Vector3[n];
            var uv = new Vector2[n]; var dist = new float[n]; var done = new bool[n]; var par = new int[n];
            for (int i = 0; i < n; i++) { dist[i] = float.MaxValue; par[i] = -1; }
            Vector3 n0 = _wnrm[seed];
            Vector3 up = axisU - n0 * Vector3.Dot(axisU, n0);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(avatar.transform.up, n0);
            up.Normalize();
            Vector3 right = Vector3.ProjectOnPlane(-t, n0); right -= up * Vector3.Dot(right, up);
            if (right.sqrMagnitude < 1e-6f) right = Vector3.Cross(up, n0);
            right.Normalize();
            e1[seed] = right; e2[seed] = up;

            float maxDist = 0.5f * Mathf.Sqrt(l.WidthMeters * l.WidthMeters + l.HeightMeters * l.HeightMeters)
                            + (Mathf.Abs(l.sidewaysCm) + Mathf.Abs(l.upDownCm)) / 100f + 0.02f;
            var heap = new MinHeap();
            dist[seed] = 0; heap.Push(0, seed);
            while (heap.Count > 0)
            {
                int q = heap.Pop(out float dq);
                if (done[q] || dq > dist[q]) continue;
                done[q] = true;
                if (q != seed)
                {
                    int p0 = par[q];
                    var rot = Quaternion.FromToRotation(_wnrm[p0], _wnrm[q]);
                    e1[q] = rot * e1[p0]; e2[q] = rot * e2[p0];
                    // upwind average over the already-placed neighbours (smoother than a single parent)
                    Vector2 sum = Vector2.zero; float wsum = 0;
                    foreach (int p in _adj[q])
                    {
                        if (!done[p] || p == q || e1[p] == Vector3.zero) continue;
                        var v = _wpos[q] - _wpos[p]; float len = v.magnitude;
                        if (len < 1e-7f) continue;
                        var vt = Vector3.ProjectOnPlane(v, _wnrm[p]);
                        if (vt.sqrMagnitude < 1e-12f) continue;
                        vt = vt.normalized * len;     // keep the true edge length
                        float w = 1f / (len + 1e-4f);
                        sum += w * (uv[p] + new Vector2(Vector3.Dot(vt, e1[p]), Vector3.Dot(vt, e2[p])));
                        wsum += w;
                    }
                    uv[q] = wsum > 0 ? sum / wsum : uv[p0];
                }
                foreach (int nb in _adj[q])
                {
                    if (done[nb] || !ok[nb]) continue;
                    float nd = dq + (_wpos[nb] - _wpos[q]).magnitude;
                    if (nd < dist[nb] && nd <= maxDist) { dist[nb] = nd; par[nb] = q; heap.Push(nd, nb); }
                }
            }
            for (int i = 0; i < _verts.Length; i++)
            {
                int w = _weld[i];
                if (done[w]) outp[i] = new Vector4(uv[w].x, uv[w].y, 0, 1);
            }
            return outp;
        }

        sealed class MinHeap
        {
            readonly List<float> _k = new List<float>(); readonly List<int> _v = new List<int>();
            public int Count => _k.Count;
            public void Push(float k, int v)
            {
                _k.Add(k); _v.Add(v); int i = _k.Count - 1;
                while (i > 0) { int p = (i - 1) >> 1; if (_k[p] <= _k[i]) break; Swap(i, p); i = p; }
            }
            public int Pop(out float k)
            {
                k = _k[0]; int v = _v[0]; int last = _k.Count - 1;
                _k[0] = _k[last]; _v[0] = _v[last]; _k.RemoveAt(last); _v.RemoveAt(last);
                int i = 0;
                while (true)
                {
                    int a = 2 * i + 1, b = a + 1, m = i;
                    if (a < _k.Count && _k[a] < _k[m]) m = a;
                    if (b < _k.Count && _k[b] < _k[m]) m = b;
                    if (m == i) break; Swap(i, m); i = m;
                }
                return v;
            }
            void Swap(int a, int b) { (_k[a], _k[b]) = (_k[b], _k[a]); (_v[a], _v[b]) = (_v[b], _v[a]); }
        }

        public void Dispose()
        {
            ReleaseTargets();
            if (_mesh) Object.DestroyImmediate(_mesh);
            if (_mat) Object.DestroyImmediate(_mat);
        }
    }
}
