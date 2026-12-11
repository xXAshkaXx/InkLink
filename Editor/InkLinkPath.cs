using System.Collections.Generic;
using UnityEngine;

namespace InkLink
{
    /// <summary>
    /// "Path" shape: the tattoo follows a curve drawn on the skin (e.g. a snake from the ankle up and around the body to the neck).
    /// The clicked points are joined by shortest routes over the mesh, smoothed, and every vertex near the curve gets
    /// x = signed distance across the curve (over the skin) and y = distance along it. The image's bottom is at the first point,
    /// its top at the last one; Width sets how wide the strip is, the length is the whole path.
    /// </summary>
    public sealed partial class InkLinkBaker
    {
        // ---------- picking points on the body ----------
        /// <summary>Closest hit of a world-space ray on the body (the baked mesh).</summary>
        public bool RaycastBody(Ray ray, out Vector3 hit)
        {
            hit = default; float best = float.MaxValue;
            Vector3 o = ray.origin, d = ray.direction;
            for (int t = 0; t < _graphTris.Length; t += 3)
            {
                Vector3 a = _verts[_graphTris[t]], b = _verts[_graphTris[t + 1]], c = _verts[_graphTris[t + 2]];
                Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(d, e2);
                float det = Vector3.Dot(e1, p);
                if (Mathf.Abs(det) < 1e-12f) continue;
                float inv = 1f / det; Vector3 s = o - a;
                float u = Vector3.Dot(s, p) * inv; if (u < 0 || u > 1) continue;
                Vector3 q = Vector3.Cross(s, e1);
                float v = Vector3.Dot(d, q) * inv; if (v < 0 || u + v > 1) continue;
                float dist = Vector3.Dot(e2, q) * inv;
                if (dist > 0 && dist < best) { best = dist; hit = o + d * dist; }
            }
            return best < float.MaxValue;
        }

        // ---------- the curve ----------
        public struct PathCurve
        {
            public Vector3[] pos, tan, side;   // samples every ~5 mm
            public float[] arc;                // distance from the start
            public int[] vert;                 // nearest welded vertex of each sample
            public float Length => arc == null || arc.Length == 0 ? 0 : arc[arc.Length - 1];
        }

        // spatial grid over the welded vertices: nearest-vertex lookups in microseconds instead of scanning the whole mesh
        Dictionary<Vector3Int, List<int>> _grid; const float Cell = 0.02f;
        static Vector3Int CellOf(Vector3 p) => new Vector3Int(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell), Mathf.FloorToInt(p.z / Cell));

        int NearestWelded(Vector3 p)
        {
            if (_grid == null)
            {
                _grid = new Dictionary<Vector3Int, List<int>>();
                for (int i = 0; i < _wpos.Length; i++)
                {
                    if (!_inGraph[i]) continue;
                    var k = CellOf(_wpos[i]);
                    if (!_grid.TryGetValue(k, out var list)) _grid[k] = list = new List<int>(8);
                    list.Add(i);
                }
            }
            var c = CellOf(p); int best = -1; float bd = float.MaxValue;
            int foundAt = -1;
            for (int r = 1; r <= 12 && (foundAt < 0 || r <= foundAt + 1); r++)   // grow the box until found, then one ring more (exact nearest)
            {
                for (int x = -r; x <= r; x++) for (int y = -r; y <= r; y++) for (int z = -r; z <= r; z++)
                {
                    if (!_grid.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var list)) continue;
                    foreach (int i in list) { float d = (_wpos[i] - p).sqrMagnitude; if (d < bd) { bd = d; best = i; } }
                }
                if (best >= 0 && foundAt < 0) foundAt = r;
            }
            if (best >= 0) return best;
            for (int i = 0; i < _wpos.Length; i++)   // very far from the body: plain scan
            {
                if (!_inGraph[i]) continue;
                float d = (_wpos[i] - p).sqrMagnitude;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>Shortest route over the mesh from a to b (welded vertices), a included.</summary>
        List<int> Route(int a, int b)
        {
            var dist = new Dictionary<int, float> { [a] = 0 }; var par = new Dictionary<int, int>();
            var done = new HashSet<int>(); var heap = new MinHeap(); heap.Push(0, a);
            while (heap.Count > 0)
            {
                int q = heap.Pop(out float dq);
                if (!done.Add(q)) continue;
                if (q == b) break;
                foreach (int nb in _adj[q])
                {
                    if (done.Contains(nb)) continue;
                    float nd = dq + (_wpos[nb] - _wpos[q]).magnitude;
                    if (!dist.TryGetValue(nb, out float od) || nd < od) { dist[nb] = nd; par[nb] = q; heap.Push(nd, nb); }
                }
            }
            var path = new List<int>();
            if (!done.Contains(b)) { path.Add(a); return path; }   // not connected: jump
            for (int v = b; v != a; v = par[v]) path.Add(v);
            path.Add(a); path.Reverse();
            return path;
        }

        /// <summary>World-space points (in order) -> a smooth curve stuck to the skin.</summary>
        public PathCurve BuildPath(IList<Vector3> worldPoints, float smooth = 0.5f)
        {
            var c = new PathCurve();
            if (worldPoints == null || worldPoints.Count < 2) return c;
            var snapped = new List<int>();
            foreach (var p in worldPoints) { int v = NearestWelded(p); if (v >= 0 && (snapped.Count == 0 || snapped[snapped.Count - 1] != v)) snapped.Add(v); }
            if (snapped.Count < 2) return c;

            var chain = new List<Vector3>(); var chainNrm = new List<Vector3>();
            for (int k = 0; k + 1 < snapped.Count; k++)
            {
                var r = Route(snapped[k], snapped[k + 1]);
                for (int i = k == 0 ? 0 : 1; i < r.Count; i++) { chain.Add(_wpos[r[i]]); chainNrm.Add(_wnrm[r[i]]); }
                if (r.Count == 1) { chain.Add(_wpos[snapped[k + 1]]); chainNrm.Add(_wnrm[snapped[k + 1]]); }
            }

            // resample evenly, then smooth (mesh routes zig-zag along edges)
            const float step = 0.005f;
            var pts = Resample(chain, step);
            var nrm = new List<Vector3>();
            foreach (var p in pts) nrm.Add(_wnrm[NearestWelded(p)]);
            int iters = Mathf.RoundToInt(Mathf.Lerp(3, 70, Mathf.Clamp01(smooth)));
            for (int it = 0; it < iters; it++)
            {
                var sm = new List<Vector3>(pts);
                for (int i = 1; i + 1 < pts.Count; i++)
                {
                    Vector3 avg = Vector3.zero; int n = 0;
                    for (int j = Mathf.Max(0, i - 5); j <= Mathf.Min(pts.Count - 1, i + 5); j++) { avg += pts[j]; n++; }
                    avg /= n;
                    // keep the smoothing on the skin: only move along the surface, never into the body
                    var delta = avg - pts[i];
                    sm[i] = pts[i] + delta - nrm[i] * Mathf.Min(0f, Vector3.Dot(delta, nrm[i]));
                }
                pts = sm;
                if (it % 10 == 9 || it == iters - 1) ProjectOnSkin(pts, nrm);
            }

            int m = pts.Count;
            c.pos = pts.ToArray(); c.tan = new Vector3[m]; c.side = new Vector3[m]; c.arc = new float[m]; c.vert = new int[m];
            for (int i = 0; i < m; i++)
            {
                c.vert[i] = NearestWelded(c.pos[i]);
                if (i > 0) c.arc[i] = c.arc[i - 1] + (c.pos[i] - c.pos[i - 1]).magnitude;
                var t = c.pos[Mathf.Min(m - 1, i + 2)] - c.pos[Mathf.Max(0, i - 2)];
                var n = AreaNormal(c.pos[i], 0.035f);   // averaged over the area: in a crease both walls count, so it points out of the crease
                t = Vector3.ProjectOnPlane(t, n).normalized;
                c.tan[i] = t;
                c.side[i] = Vector3.Cross(n, t).normalized;   // the viewer's right, looking at the skin with the path going up
            }
            // vertex normals are noisy: average the frame along the curve so the strip's edges run smoothly
            var sideS = new Vector3[m];
            for (int i = 0; i < m; i++)
            {
                Vector3 acc = Vector3.zero;
                for (int j = Mathf.Max(0, i - 8); j <= Mathf.Min(m - 1, i + 8); j++) acc += c.side[j];
                var sd = acc - c.tan[i] * Vector3.Dot(acc, c.tan[i]);
                sideS[i] = sd.sqrMagnitude > 1e-10f ? sd.normalized : c.side[i];
            }
            c.side = sideS;
            return c;
        }

        /// <summary>Average skin normal within `radius` of p (from the spatial grid).</summary>
        Vector3 AreaNormal(Vector3 p, float radius)
        {
            NearestWelded(p);   // makes sure the grid exists
            var c = CellOf(p); int r = Mathf.CeilToInt(radius / Cell);
            Vector3 sum = Vector3.zero; float r2 = radius * radius;
            for (int x = -r; x <= r; x++) for (int y = -r; y <= r; y++) for (int z = -r; z <= r; z++)
            {
                if (!_grid.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var list)) continue;
                foreach (int i in list) if ((_wpos[i] - p).sqrMagnitude <= r2) sum += _wnrm[i];
            }
            if (sum.sqrMagnitude < 1e-8f) { int v = NearestWelded(p); return v >= 0 ? _wnrm[v] : Vector3.up; }
            return sum.normalized;
        }

        /// <summary>Smoothing lifts the curve off hollow areas (neck, armpit, waist): put every point back on the skin.</summary>
        void ProjectOnSkin(List<Vector3> pts, List<Vector3> nrm)
        {
            for (int i = 0; i < pts.Count; i++)
            {
                int v = NearestWelded(pts[i]);
                if (v < 0) continue;
                var n = _wnrm[v];
                pts[i] -= n * Vector3.Dot(pts[i] - _wpos[v], n);   // onto the skin's tangent plane at the nearest point
                nrm[i] = n;
            }
        }

        static List<Vector3> Resample(List<Vector3> line, float step)
        {
            var o = new List<Vector3> { line[0] };
            float carry = 0;
            for (int i = 1; i < line.Count; i++)
            {
                Vector3 a = line[i - 1], b = line[i]; float len = (b - a).magnitude;
                float t = step - carry;
                while (t <= len) { o.Add(Vector3.Lerp(a, b, t / len)); t += step; }
                carry = len - (t - step);
            }
            if ((o[o.Count - 1] - line[line.Count - 1]).sqrMagnitude > 1e-8f) o.Add(line[line.Count - 1]);
            return o;
        }

        /// <summary>The tattoo's points in world space (they are stored relative to the avatar).</summary>
        public List<Vector3> PathWorldPoints(InkLayer l)
        {
            var w = new List<Vector3>();
            if (l.pathPoints == null) return w;
            var off = PathOffset(l);
            foreach (var p in l.pathPoints) w.Add(avatar.transform.TransformPoint(p) + off);
            return w;
        }

        /// <summary>Left/right + up/down shift of the whole path (world, meters); the points snap back onto the skin.</summary>
        public Vector3 PathOffset(InkLayer l) =>
            avatar.transform.right * (l.sidewaysCm / 100f) + avatar.transform.up * (l.upDownCm / 100f);

        string _pathKey; PathCurve _pathCache;
        public PathCurve PathFor(InkLayer l)
        {
            var sb = new System.Text.StringBuilder();
            if (l.pathPoints != null) foreach (var p in l.pathPoints) sb.Append(p.ToString("F4"));
            sb.Append(avatar.transform.localToWorldMatrix.ToString());
            sb.Append(l.sidewaysCm.ToString("F2")).Append(l.upDownCm.ToString("F2"));
            string key;
            sb.Append(l.pathSmooth.ToString("F3"));
            key = sb.ToString();
            if (key != _pathKey) { _pathCache = BuildPath(PathWorldPoints(l), l.pathSmooth); _pathKey = key; }
            return _pathCache;
        }

        /// <summary>
        /// Splits Path tattoos into pieces: tail image at the start, head image at the end, the body (repeated or stretched) between.
        /// Other tattoos pass through unchanged.
        /// </summary>
        public List<InkLayer> ExpandPaths(IList<InkLayer> layers)
        {
            var o = new List<InkLayer>();
            foreach (var l in layers)
            {
                if (l == null || l.mode != InkShape.Path || !l.enabled) { o.Add(l); continue; }
                float L = PathFor(l).Length;
                if (L <= 0) { o.Add(l); continue; }
                float W = l.WidthMeters;
                float Len(Texture2D t) => t ? W * t.height / Mathf.Max(1f, t.width) : 0f;
                float tail = Len(l.pathTail), head = Len(l.pathHead);
                if (tail + head > L * 0.9f) { float k = L * 0.9f / (tail + head); tail *= k; head *= k; }
                InkLayer Piece(Texture2D img, float a, float b, bool repeat)
                {
                    var p = l.Clone();
                    p.image = img; p.pathOwner = l; p.pathFrom = a; p.pathTo = b; p.pathRepeat = repeat;
                    if (repeat) p.heightCm = l.heightCm;                     // piece length of the body pattern
                    else p.heightCm = (b - a) * 100f / Mathf.Max(l.scale, 1e-4f);
                    p.pathTiles = repeat ? (b - a) / Mathf.Max(p.HeightMeters, 1e-4f) : 0f;
                    p.moreGlows = l.moreGlows;
                    return p;
                }
                if (l.pathTail) o.Add(Piece(l.pathTail, 0, tail, false));
                if (l.image) o.Add(Piece(l.image, tail, L - head, l.pathRepeat));
                if (l.pathHead) o.Add(Piece(l.pathHead, L - head, L, false));
            }
            return o;
        }

        // ---------- sticker coordinates along the curve ----------
        /// <summary>Same format as Conform(): (x, y) in meters around the image centre, w = 1 where the tattoo can be.</summary>
        List<Vector4> PathCoords(InkLayer l)
        {
            var outp = new List<Vector4>(new Vector4[_verts.Length]);
            var c = PathFor(l);
            if (c.pos == null || c.pos.Length < 2) return outp;
            int n = _wpos.Length, m = c.pos.Length;
            float L = Mathf.Max(c.Length, 1e-4f), H = Mathf.Max(l.HeightMeters, 1e-5f);
            float maxDist = l.WidthMeters * 0.5f + 0.05f;   // generous: big triangles (knees, low-poly parts) must keep all corners

            // multi-source Dijkstra from the curve: every vertex learns how far it is from the curve (over the skin) and which sample is nearest
            var dist = new float[n]; var lab = new int[n]; var done = new bool[n];
            for (int i = 0; i < n; i++) { dist[i] = float.MaxValue; lab[i] = -1; }
            var heap = new MinHeap();
            for (int j = 0; j < m; j++)
            {
                int v = c.vert[j]; if (v < 0) continue;
                float d0 = (_wpos[v] - c.pos[j]).magnitude;
                if (d0 < dist[v]) { dist[v] = d0; lab[v] = j; heap.Push(d0, v); }
            }
            while (heap.Count > 0)
            {
                int q = heap.Pop(out float dq);
                if (done[q] || dq > dist[q]) continue;
                done[q] = true;
                foreach (int nb in _adj[q])
                {
                    if (done[nb]) continue;
                    float nd = dq + (_wpos[nb] - _wpos[q]).magnitude;
                    if (nd < dist[nb] && nd <= maxDist) { dist[nb] = nd; lab[nb] = lab[q]; heap.Push(nd, nb); }
                }
            }

            var xy = new Vector2[n]; var ok = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (!done[i] || lab[i] < 0) continue;
                // refine along the curve near the label (a small window, so a loop round the leg never grabs the next loop)
                Vector3 p = _wpos[i]; int k = lab[i]; float bd = (p - c.pos[k]).sqrMagnitude;
                for (int j = Mathf.Max(0, lab[i] - 8); j <= Mathf.Min(m - 1, lab[i] + 8); j++)
                {
                    float d = (p - c.pos[j]).sqrMagnitude;
                    if (d < bd) { bd = d; k = j; }
                }
                var r = p - c.pos[k];
                const float step = 0.005f;
                float s = c.arc[k] + Mathf.Clamp(Vector3.Dot(r, c.tan[k]), -step, step);
                // across: straight distance from the curve, measured square to it (smooth, unlike hops along mesh edges)
                var lat = r - c.tan[k] * Vector3.Dot(r, c.tan[k]);
                float x = (Vector3.Dot(r, c.side[k]) >= 0 ? 1 : -1) * lat.magnitude;
                if (Mathf.Abs(x) > l.WidthMeters * 0.5f + 0.05f) continue;
                // close in 3D but far over the skin = across a gap (the other thigh, an arm against the body)
                if (dist[i] > Mathf.Abs(x) * 2.5f + 0.04f) continue;   // lenient: creases (cleavage, between the buttocks) must still get ink; the facing test below handles the other thigh
                // skin on the far side of a limb/body (deep under the curve's surface), not next to it
                var nrmK = Vector3.Cross(c.tan[k], c.side[k]).normalized;
                if (Vector3.Dot(_wnrm[i], nrmK) < -0.55f) continue;   // faces away from the path's skin (back of the leg, the other thigh) - bulges like breasts still face the same way   // far outside the strip (keeps it off nearby skin, e.g. the other leg)
                float from = l.pathOwner != null ? l.pathFrom : 0f, to = l.pathOwner != null ? l.pathTo : L;
                float v = l.pathRepeat ? (s - from) / H : (s - from) / Mathf.Max(to - from, 1e-4f);
                xy[i] = new Vector2(x, (v - 0.5f) * H);
                ok[i] = true;
            }
            for (int i = 0; i < _verts.Length; i++)
            {
                int w = _weld[i];
                if (ok[w]) outp[i] = new Vector4(xy[w].x, xy[w].y, 0, 1);
            }
            return outp;
        }
    }
}
