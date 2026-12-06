using System;
using System.Collections.Generic;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    public class CCSlot
    {
        public Renderer renderer;
        public int submesh;
        public Material material;
        public string partPath;
        // False when the renderer starts switched off (an AFK prop, an alternate outfit): still recolored, but it
        // barely counts when weighing which colors the outfit is made of.
        public bool shownByDefault = true;

        public Vector3[] positions;
        public Vector3[] normals;
        public Vector2[] uvs;
        public int[] triangles;
        public float worldArea;

        public int[] eyeTriangles;
        public bool boneEye;

        public int[] triIsland;
        public int[] islandIds;
        public float[] islandArea;
    }

    public static class CCMesh
    {
        public static Mesh SharedMesh(Renderer r)
        {
            var smr = r as SkinnedMeshRenderer;
            if(smr != null) return smr.sharedMesh;
            var mf = r.GetComponent<MeshFilter>();
            return mf != null ? mf.sharedMesh : null;
        }

        public static string PathFrom(Transform root, Transform t)
        {
            if(t == root) return "";
            var names = new List<string>();
            for(Transform x = t; x != null && x != root; x = x.parent) names.Add(x.name);
            names.Reverse();
            return string.Join("/", names);
        }

        public static List<CCSlot> CollectSlots(GameObject root)
        {
            var list = new List<CCSlot>();
            if(root == null) return list;
            var otherScopes = new HashSet<Transform>();
            foreach(var c in root.GetComponentsInChildren<MacaronColorChanger>(true))
                if(c.Scope != root) otherScopes.Add(c.Scope.transform);
            foreach(Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if(!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
                if(r.CompareTag("EditorOnly")) continue;
                bool other = false;
                for(Transform t = r.transform; t != null && t != root.transform; t = t.parent)
                    if(otherScopes.Contains(t)) { other = true; break; }
                if(other) continue;
                Mesh mesh = SharedMesh(r);
                if(mesh == null) continue;
                Material[] mats = r.sharedMaterials;
                int n = Mathf.Min(mats.Length, mesh.subMeshCount);
                string path = PathFrom(root.transform, r.transform);
                bool shown = r.enabled;
                for(Transform t = r.transform; t != null && shown; t = t.parent) { shown &= t.gameObject.activeSelf; if(t == root.transform) break; }
                for(int i = 0; i < n; i++)
                {
                    if(mats[i] == null) continue;
                    list.Add(new CCSlot { renderer = r, submesh = i, material = mats[i], partPath = path, shownByDefault = shown });
                }
            }
            return list;
        }

        static readonly Dictionary<Renderer, Vector3[][]> bakeCache = new Dictionary<Renderer, Vector3[][]>();

        public static void FlushCache() { bakeCache.Clear(); }

        static Vector3[][] Baked(Renderer r)
        {
            Vector3[][] cached;
            if(bakeCache.TryGetValue(r, out cached)) return cached;
            Mesh src = SharedMesh(r);
            Vector3[] pos, nrm;
            var smr = r as SkinnedMeshRenderer;
            if(smr != null)
            {
                var baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                smr.BakeMesh(baked);
                pos = baked.vertices;
                nrm = baked.normals;
                UnityEngine.Object.DestroyImmediate(baked);
            }
            else
            {
                pos = src.vertices;
                nrm = src.normals;
            }
            Matrix4x4 m = smr != null ? Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one) : r.transform.localToWorldMatrix;
            for(int i = 0; i < pos.Length; i++) pos[i] = m.MultiplyPoint3x4(pos[i]);
            if(nrm == null || nrm.Length != pos.Length) nrm = new Vector3[pos.Length];
            for(int i = 0; i < nrm.Length; i++) nrm[i] = m.MultiplyVector(nrm[i]).normalized;
            cached = new[] { pos, nrm };
            bakeCache[r] = cached;
            return cached;
        }

        public static bool LoadGeometry(CCSlot s)
        {
            if(s.triangles != null) return s.triangles.Length > 0;
            Mesh mesh = SharedMesh(s.renderer);
            if(mesh == null) { s.triangles = new int[0]; return false; }
            var uvList = new List<Vector2>();
            mesh.GetUVs(0, uvList);
            if(uvList.Count != mesh.vertexCount) { s.triangles = new int[0]; return false; }
            Vector3[][] b = Baked(s.renderer);
            s.positions = b[0];
            s.normals = b[1];
            s.uvs = uvList.ToArray();
            s.triangles = mesh.GetTriangles(s.submesh);
            float area = 0f;
            for(int i = 0; i + 2 < s.triangles.Length; i += 3)
            {
                Vector3 p0 = s.positions[s.triangles[i]], p1 = s.positions[s.triangles[i + 1]], p2 = s.positions[s.triangles[i + 2]];
                area += Vector3.Cross(p1 - p0, p2 - p0).magnitude * 0.5f;
            }
            s.worldArea = area;
            return s.triangles.Length > 0;
        }

        public static int IslandCount(CCSlot s)
        {
            if(s.triIsland != null) return s.islandIds.Length;
            if(!LoadGeometry(s)) { s.triIsland = new int[0]; s.islandIds = new int[0]; s.islandArea = new float[0]; return 0; }
            int nt = s.triangles.Length / 3;
            var parent = new int[nt];
            for(int i = 0; i < nt; i++) parent[i] = i;
            Func<int, int> find = null;
            find = x => { while(parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; };
            var owner = new Dictionary<string, int>();
            for(int t = 0; t < nt; t++)
                for(int k = 0; k < 3; k++)
                {
                    int vi = s.triangles[t * 3 + k];
                    Vector2 uv = s.uvs[vi];
                    Vector3 p = s.positions[vi];
                    string key = Mathf.RoundToInt(uv.x * 65536f) + "," + Mathf.RoundToInt(uv.y * 65536f) + "," +
                                 Mathf.RoundToInt(p.x * 20000f) + "," + Mathf.RoundToInt(p.y * 20000f) + "," + Mathf.RoundToInt(p.z * 20000f);
                    int o;
                    if(owner.TryGetValue(key, out o)) { int a = find(o), b = find(t); if(a != b) { if(a < b) parent[b] = a; else parent[a] = b; } }
                    else owner[key] = t;
                }
            var index = new Dictionary<int, int>();
            s.triIsland = new int[nt];
            var ids = new List<int>(); var area = new List<float>();
            for(int t = 0; t < nt; t++)
            {
                int r = find(t), id;
                if(!index.TryGetValue(r, out id)) { id = index.Count; index[r] = id; ids.Add(r); area.Add(0f); }
                s.triIsland[t] = id;
                int i0 = s.triangles[t * 3], i1 = s.triangles[t * 3 + 1], i2 = s.triangles[t * 3 + 2];
                area[id] += Vector3.Cross(s.positions[i1] - s.positions[i0], s.positions[i2] - s.positions[i0]).magnitude * 0.5f;
            }
            s.islandIds = ids.ToArray();
            s.islandArea = area.ToArray();
            return ids.Count;
        }

        public static int PartOf(CCSlot s, int triangle)
        {
            IslandCount(s);
            return triangle >= 0 && triangle < s.triIsland.Length ? s.islandIds[s.triIsland[triangle]] : -1;
        }

        public static int Raycast(CCSlot s, Ray ray, out float distance)
        {
            distance = float.MaxValue;
            int best = -1;
            if(!LoadGeometry(s)) return -1;
            for(int t = 0; t + 2 < s.triangles.Length; t += 3)
            {
                Vector3 a = s.positions[s.triangles[t]], b = s.positions[s.triangles[t + 1]], c = s.positions[s.triangles[t + 2]];
                Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(ray.direction, e2);
                float det = Vector3.Dot(e1, p);
                if(Mathf.Abs(det) < 1e-9f) continue;
                float inv = 1f / det;
                Vector3 tv = ray.origin - a;
                float u = Vector3.Dot(tv, p) * inv;
                if(u < 0f || u > 1f) continue;
                Vector3 q = Vector3.Cross(tv, e1);
                float v = Vector3.Dot(ray.direction, q) * inv;
                if(v < 0f || u + v > 1f) continue;
                float d = Vector3.Dot(e2, q) * inv;
                if(d > 0f && d < distance) { distance = d; best = t / 3; }
            }
            return best;
        }

        public static int[] EyeTriangles(CCSlot s, HashSet<Transform> eyeBones)
        {
            var smr = s.renderer as SkinnedMeshRenderer;
            if(smr == null || eyeBones == null || eyeBones.Count == 0 || !LoadGeometry(s)) return null;
            Transform[] bones = smr.bones;
            if(bones == null || bones.Length == 0) return null;
            var isEye = new bool[bones.Length];
            bool any = false;
            for(int i = 0; i < bones.Length; i++) if(bones[i] != null && eyeBones.Contains(bones[i])) { isEye[i] = true; any = true; }
            if(!any) return null;
            BoneWeight[] w = SharedMesh(s.renderer).boneWeights;
            if(w == null || w.Length != s.positions.Length) return null;
            Func<int, float> eyeWeight = v =>
            {
                BoneWeight b = w[v];
                float sum = 0f;
                if(b.boneIndex0 < isEye.Length && isEye[b.boneIndex0]) sum += b.weight0;
                if(b.boneIndex1 < isEye.Length && isEye[b.boneIndex1]) sum += b.weight1;
                if(b.boneIndex2 < isEye.Length && isEye[b.boneIndex2]) sum += b.weight2;
                if(b.boneIndex3 < isEye.Length && isEye[b.boneIndex3]) sum += b.weight3;
                return sum;
            };
            var list = new List<int>();
            int[] t = s.triangles;
            for(int i = 0; i + 2 < t.Length; i += 3)
            {
                if((eyeWeight(t[i]) + eyeWeight(t[i + 1]) + eyeWeight(t[i + 2])) / 3f < 0.5f) continue;
                list.Add(t[i]); list.Add(t[i + 1]); list.Add(t[i + 2]);
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        public static int[] Pieces(CCSlot s, out int count)
        {
            int n = s.positions.Length;
            var parent = new int[n];
            for(int i = 0; i < n; i++) parent[i] = i;
            Func<int, int> find = null;
            find = x => { while(parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; };
            Action<int, int> union = (a, b) => { a = find(a); b = find(b); if(a != b) parent[b] = a; };
            var byPos = new Dictionary<Vector3Int, int>();
            var used = new bool[n];
            int[] t = s.triangles;
            foreach(int v in t) used[v] = true;
            for(int v = 0; v < n; v++)
            {
                if(!used[v]) continue;
                Vector3 p = s.positions[v];
                var key = new Vector3Int(Mathf.RoundToInt(p.x * 20000f), Mathf.RoundToInt(p.y * 20000f), Mathf.RoundToInt(p.z * 20000f));
                int other;
                if(byPos.TryGetValue(key, out other)) union(other, v); else byPos[key] = v;
            }
            for(int i = 0; i + 2 < t.Length; i += 3) { union(t[i], t[i + 1]); union(t[i], t[i + 2]); }
            var id = new Dictionary<int, int>();
            var result = new int[n];
            for(int v = 0; v < n; v++)
            {
                if(!used[v]) continue;
                int r = find(v), k;
                if(!id.TryGetValue(r, out k)) { k = id.Count; id[r] = k; }
                result[v] = k;
            }
            count = Mathf.Max(1, id.Count);
            return result;
        }

        public static void AppendUv(CCUvMesh dst, CCSlot s, Func<int, Vector4> attrA, Func<int, Vector4> attrB, Func<int, int, int, bool> triFilter = null, Func<int, bool> triIndexFilter = null)
        {
            if(!LoadGeometry(s)) return;
            int[] t = s.triangles;
            for(int i = 0; i + 2 < t.Length; i += 3)
            {
                if(triFilter != null && !triFilter(t[i], t[i + 1], t[i + 2])) continue;
                if(triIndexFilter != null && !triIndexFilter(i / 3)) continue;
                Vector2 u0 = s.uvs[t[i]], u1 = s.uvs[t[i + 1]], u2 = s.uvs[t[i + 2]];
                Vector2 shift = new Vector2(Mathf.Floor((u0.x + u1.x + u2.x) / 3f), Mathf.Floor((u0.y + u1.y + u2.y) / 3f));
                int b = dst.uv.Count;
                for(int k = 0; k < 3; k++)
                {
                    int vi = t[i + k];
                    Vector2 u = s.uvs[vi] - shift;
                    dst.uv.Add(new Vector3(u.x, u.y, 0f));
                    dst.attrA.Add(attrA(vi));
                    dst.attrB.Add(attrB(vi));
                    dst.tris.Add(b + k);
                }
            }
        }
    }

    public class CCAvatarFrame
    {
        public Transform root;
        public Transform head;
        public Transform leftEye, rightEye;
        public Vector3 headCenter;
        public Vector3 right, up, forward;
        public float headSize;

        public bool HasHead { get { return head != null; } }

        public static CCAvatarFrame Find(GameObject target)
        {
            var f = new CCAvatarFrame();
            Animator anim = target.GetComponentInParent<Animator>(true);
            if(anim == null) anim = target.GetComponentInChildren<Animator>(true);
            if(anim != null && anim.isHuman && anim.avatar != null)
            {
                f.root = anim.transform;
                f.head = anim.GetBoneTransform(HumanBodyBones.Head);
                f.leftEye = anim.GetBoneTransform(HumanBodyBones.LeftEye);
                f.rightEye = anim.GetBoneTransform(HumanBodyBones.RightEye);
            }
            if(f.head == null)
            {
                Transform searchRoot = anim != null ? anim.transform : target.transform;
                foreach(Transform t in searchRoot.GetComponentsInChildren<Transform>(true))
                {
                    if(string.Equals(t.name, "Head", StringComparison.OrdinalIgnoreCase)) { f.head = t; break; }
                }
                if(f.root == null) f.root = searchRoot;
            }
            Transform basis = f.root != null ? f.root : target.transform;
            f.right = basis.right; f.up = basis.up; f.forward = basis.forward;
            if(f.head != null)
            {
                f.headSize = 0.11f;
                if(f.leftEye != null && f.rightEye != null)
                {
                    float eyes = Vector3.Distance(f.leftEye.position, f.rightEye.position);
                    if(eyes > 0.005f) f.headSize = eyes * 1.7f;
                    f.headCenter = (f.leftEye.position + f.rightEye.position) * 0.5f - f.forward * f.headSize * 0.45f;
                }
                else
                {
                    f.headCenter = f.head.position + f.up * f.headSize * 0.8f;
                }
            }
            return f;
        }
    }
}
