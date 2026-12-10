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
    public sealed class InkLinkBaker : IDisposable
    {
        public readonly Animator avatar;
        public readonly SkinnedMeshRenderer renderer;
        public readonly int slot;
        /// <summary>All material slots that share the skin material (bodies are often split into several sub-meshes).</summary>
        public readonly int[] slots;

        Mesh _mesh;                 // body baked into world space (rest pose)
        Vector3[] _verts;
        int[] _tris;                // triangles of the chosen slot
        Transform[] _boneOwner;     // per renderer bone: humanoid bone transform it belongs to
        BoneWeight[] _weights;
        readonly Dictionary<string, Color32[]> _maskCache = new Dictionary<string, Color32[]>();
        readonly Dictionary<string, float> _radiusCache = new Dictionary<string, float>();
        Material _mat;
        RenderTexture _cov, _ink, _ink2;
        public RenderTexture Result { get; private set; }

        public InkLinkBaker(Animator avatar, SkinnedMeshRenderer renderer, int slot)
        {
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

            _tris = slots.Where(i => i < src.subMeshCount).SelectMany(i => src.GetTriangles(i)).ToArray();
            _mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            _mesh.vertices = _verts;
            _mesh.normals = nrm;
            _mesh.uv = src.uv;
            _mesh.colors32 = new Color32[_verts.Length];
            _mesh.SetTriangles(_tris, 0);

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

        public RenderTexture DebugInk => _ink2;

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
        public RenderTexture DebugCoverage => _cov;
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

        Color32[] Mask(InkLayer l)
        {
            string key = $"{l.bone}|{l.spread}";
            if (_maskCache.TryGetValue(key, out var c)) return c;
            var set = MaskBones(l);
            var own = _boneOwner.Select(o => o && set.Contains(o)).ToArray();
            c = new Color32[_verts.Length];
            for (int i = 0; i < c.Length; i++)
            {
                float w = 0;
                if (i < _weights.Length)
                {
                    var bw = _weights[i];
                    if (bw.weight0 > 0 && own[bw.boneIndex0]) w += bw.weight0;
                    if (bw.weight1 > 0 && own[bw.boneIndex1]) w += bw.weight1;
                    if (bw.weight2 > 0 && own[bw.boneIndex2]) w += bw.weight2;
                    if (bw.weight3 > 0 && own[bw.boneIndex3]) w += bw.weight3;
                }
                byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(w * 255), 0, 255);
                c[i] = new Color32(v, v, v, 255);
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
        static RenderTexture MakeRT(int w, int h, string name)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            { name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            rt.Create();
            return rt;
        }

        void EnsureTargets(int w, int h)
        {
            if (Result && Result.width == w && Result.height == h) return;
            ReleaseTargets();
            _cov = MakeRT(w, h, "InkLink Coverage");
            _ink = MakeRT(w, h, "InkLink Ink");
            _ink2 = MakeRT(w, h, "InkLink Ink Dilated");
            Result = MakeRT(w, h, "InkLink Result");
            DrawUV(_cov, 1, Color.clear);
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
        public RenderTexture Bake(Texture baseTex, IList<InkLayer> layers)
        {
            // bake at the skin texture's size, but never tiny (solid-colour skins are often 4x4 or 32x32)
            int w = baseTex ? Mathf.Max(baseTex.width, 1024) : 2048, h = baseTex ? Mathf.Max(baseTex.height, 1024) : 2048;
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
                _mesh.colors32 = Mask(l);
                _mat.SetTexture("_Decal", l.image);
                _mat.SetVector("_Origin", f.origin);
                _mat.SetVector("_Axis", f.axis * f.upSign);
                _mat.SetVector("_Fwd", f.fwd);
                _mat.SetVector("_Side", f.side);
                _mat.SetFloat("_Mode", (float)l.mode);
                // "along" is measured from the bone start; the shader axis is flipped for legs
                _mat.SetFloat("_Center", l.along * f.length * f.upSign);
                _mat.SetFloat("_Angle", l.around * Mathf.Deg2Rad);
                _mat.SetFloat("_Sideways", l.sidewaysCm / 100f);
                _mat.SetVector("_Size", new Vector4(l.WidthMeters, l.HeightMeters, 0, 0));
                _mat.SetFloat("_Rot", l.rotation * Mathf.Deg2Rad);
                _mat.SetFloat("_Radius", radius);
                // the bone mask already keeps the tattoo on this body part; the distance limit is only a safety net
                // for "Only this body part" = off (stops a leg tattoo jumping onto the other leg)
                _mat.SetFloat("_MaxRadius", l.limitToBodyPart ? 10f : Mathf.Max(radius * 2.5f, 0.04f));
                _mat.SetFloat("_UseMask", l.limitToBodyPart ? 1 : 0);
                var hips = avatar.GetBoneTransform(HumanBodyBones.Hips);
                string bn = l.bone.ToString();
                _mat.SetVector("_MidPoint", hips ? hips.position : avatar.transform.position);
                _mat.SetVector("_MidNormal", avatar.transform.right);
                _mat.SetFloat("_MidSide", !l.stopAtCentre ? 0f : bn.StartsWith("Left") ? -1f : bn.StartsWith("Right") ? 1f : 0f);
                _mat.SetFloat("_FlipX", l.mirror ? 1 : 0);
                _mat.SetFloat("_Opacity", l.opacity);
                _mat.SetColor("_Tint", l.tint);
                DrawUV(_ink, 0, null);
            }

            _mat.SetTexture("_Cov", _cov);
            Graphics.Blit(_ink, _ink2, _mat, 2);
            _mat.SetTexture("_Ink", _ink2);
            Graphics.Blit(baseTex ? baseTex : Texture2D.whiteTexture, Result, _mat, 3);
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
            foreach (var rt in new[] { _cov, _ink, _ink2, Result }) if (rt) { rt.Release(); Object.DestroyImmediate(rt); }
            _cov = _ink = _ink2 = null; Result = null;
        }

        public void Dispose()
        {
            ReleaseTargets();
            if (_mesh) Object.DestroyImmediate(_mesh);
            if (_mat) Object.DestroyImmediate(_mat);
        }
    }
}
