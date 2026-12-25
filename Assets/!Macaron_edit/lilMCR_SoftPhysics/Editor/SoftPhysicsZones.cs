#if LILMCR_VRCSDK_AVATARS
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace lilMCR.SoftPhysics
{
    internal enum SoftZone { Lower = 0, Medial = 1, Lateral = 2 }

    /// <summary>One side's extra bones. The original bone keeps everything the zones do not take (the core).</summary>
    internal sealed class SoftZoneSide
    {
        public const int Count = 3;
        public SoftSidePlan side;
        public Transform host;              // the chain bone that carries the most skin
        public Transform root;
        public readonly Transform[] bones = new Transform[Count];
        public VRCPhysBone physBone;
        public float angle;                 // degrees

        /// <summary>Long enough that only a very hard shake gets the zones to their largest angle, where they would stop dead.</summary>
        public float Lever(float reach)
        {
            return Mathf.Clamp(1.2f * reach / Mathf.Tan(angle * Mathf.Deg2Rad), reach, 20f * reach);
        }
    }

    /// <summary>
    /// Splits each breast into a core and three soft zones that lag a little behind it. The zones share out the weight of
    /// one existing bone, so other bones keep their exact share and the rest pose does not change. Their supports do not
    /// overlap: a vertex never needs more than one free weight slot, and the split is smooth across every triangle.
    /// Vertices that have no free slot switch the zones off around them, in every mesh alike, so skin and clothes agree.
    /// </summary>
    internal sealed class SoftZones
    {
        const int MaxInfluences = 4;        // VRChat skins with four bones per vertex
        const float Share = 0.7f;           // largest part of the bone's weight a zone may take
        const float MaxStrain = 0.45f;
        const float TotalStrain = 0.9f;     // zones and shapes together; below 1 no layer can pass through another
        const float MinimumShare = 0.004f;
        const float MinimumCoverage = 0.35f;

        static readonly Vector2[] Directions = { new Vector2(0f, -1f), new Vector2(-0.8660254f, 0.5f), new Vector2(0.8660254f, 0.5f) };

        readonly SoftFrame frame;
        readonly float blockRadius;
        readonly Dictionary<Vector3Int, List<Vector3>> blocked = new Dictionary<Vector3Int, List<Vector3>>();
        readonly SoftZoneSide[] sides;

        public bool Ready { get { return Left.physBone != null && Right.physBone != null; } }
        public SoftZoneSide Left { get { return sides[0]; } }
        public SoftZoneSide Right { get { return sides[1]; } }

        /// <summary>How much of the zones is left after the blocked areas, 0 to 1.</summary>
        public float Coverage { get; private set; }

        SoftZones(SoftPlan plan)
        {
            frame = plan.frame;
            blockRadius = 0.35f * Mathf.Min(plan.left.shape.radius, plan.right.shape.radius);
            sides = new[] { new SoftZoneSide { side = plan.left }, new SoftZoneSide { side = plan.right } };
        }

        /// <summary>Reads the skins and decides where zones are possible. Changes nothing. Null when they are not worth it.</summary>
        public static SoftZones Create(SoftPlan plan, SoftField field, IReadOnlyList<KeyValuePair<SkinnedMeshRenderer, SoftSkin>> skins)
        {
            var zones = new SoftZones(plan);
            foreach (SoftZoneSide z in zones.sides)
            {
                z.host = Host(plan, z.side);
                if (z.host == null || Flat(z.host)) return null;
            }
            foreach (KeyValuePair<SkinnedMeshRenderer, SoftSkin> e in skins) zones.FindBlocked(e.Key, e.Value);

            float all = 0f, open = 0f;
            foreach (KeyValuePair<SkinnedMeshRenderer, SoftSkin> e in skins)
            {
                if (e.Key != plan.body) continue;
                for (int v = 0; v < e.Value.world.Length; v++)
                {
                    float w = Mathf.Max(e.Value.leftWeight[v], e.Value.rightWeight[v]);
                    if (w <= 0f) continue;
                    Vector3 p = zones.frame.ToLocal(e.Value.world[v]);
                    float raw = Mathf.Max(Best(plan.left.shape, p), Best(plan.right.shape, p));
                    all += raw * w;
                    if (raw > 0f) open += raw * w * zones.Open(p);
                }
            }
            zones.Coverage = all > 0f ? open / all : 0f;
            if (zones.Coverage < MinimumCoverage) return null;

            foreach (SoftZoneSide z in zones.sides)
            {
                float wanted = Mathf.Clamp(0.25f * plan.tuning.pitch, 0f, 14f);
                z.angle = Mathf.Min(wanted, zones.LargestTurn(z, field) * Mathf.Rad2Deg);
                if (z.angle < 0.5f) return null;
            }
            return zones;
        }

        // Nothing can swing on a bone that is scaled to nothing.
        static bool Flat(Transform bone) { return !(Mathf.Abs(bone.lossyScale.x) > 1e-6f); }

        static Transform Host(SoftPlan plan, SoftSidePlan side)
        {
            Transform best = null;
            float most = 0f;
            for (Transform t = side.main; t != null; t = t == side.main ? side.tip : t.childCount > 0 ? t.GetChild(0) : null)
            {
                float w = plan.LoadOf(t);
                if (w > most) { most = w; best = t; }
            }
            return best;
        }

        /// <summary>Softer than the main bone, so the zones trail behind it.</summary>
        internal static float Pull(SoftTuning t) { return Mathf.Clamp(0.7f * t.pull, 0.05f, 0.9f); }

        // ---------------------------------------------------------------- partition

        /// <summary>Zone shares at p in the chest frame, before blocked areas. At most one of them is above zero.</summary>
        internal static float Raw(in SoftSide s, SoftZone zone, Vector3 p)
        {
            var q = new Vector2((p.x - s.center.x) * s.sign, p.y - s.center.y) / s.radius;
            float r = q.magnitude;
            if (r < 0.15f || p.z <= s.wall) return 0f;
            float c = (Vector2.Dot(q / r, Directions[(int)zone]) - 0.5f) * 2f;     // zero 60 degrees away, where the next zone starts
            if (c <= 0f) return 0f;
            return Share * Smooth(c) * Smooth((r - 0.15f) / 0.45f) * Smooth((p.z - s.wall) / s.depth);
        }

        static float Best(in SoftSide s, Vector3 p)
        {
            float best = 0f;
            for (int i = 0; i < SoftZoneSide.Count; i++) best = Mathf.Max(best, Raw(s, (SoftZone)i, p));
            return best;
        }

        static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        // ---------------------------------------------------------------- free weight slots

        void FindBlocked(SkinnedMeshRenderer r, SoftSkin skin)
        {
            Mesh mesh = r.sharedMesh;
            SoftZoneSide[] of = SidesOf(r.bones);
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            int at = 0;
            for (int v = 0; v < counts.Length; v++)
            {
                int first = at;
                at += counts[v];
                if (skin.leftWeight[v] <= 0f && skin.rightWeight[v] <= 0f) continue;
                int used = 0;
                bool hosted = false;
                for (int i = first; i < at; i++)
                {
                    if (weights[i].weight <= 0f) continue;
                    used++;
                    hosted |= SideOf(of, weights[i].boneIndex) != null;
                }
                if (!hosted || used < MaxInfluences) continue;
                Vector3 p = frame.ToLocal(skin.world[v]);
                if (Best(Left.side.shape, p) <= 0f && Best(Right.side.shape, p) <= 0f) continue;
                Vector3Int cell = Cell(p);
                if (!blocked.TryGetValue(cell, out List<Vector3> list)) blocked[cell] = list = new List<Vector3>();
                list.Add(p);
            }
        }

        Vector3Int Cell(Vector3 p) { return Vector3Int.FloorToInt(p / blockRadius); }

        /// <summary>0 at a vertex without a free slot, 1 from blockRadius on. One function of space for all meshes.</summary>
        float Open(Vector3 p)
        {
            if (blocked.Count == 0) return 1f;
            float best = blockRadius * blockRadius;
            Vector3Int c = Cell(p);
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        if (blocked.TryGetValue(c + new Vector3Int(x, y, z), out List<Vector3> list))
                            foreach (Vector3 b in list) best = Mathf.Min(best, (b - p).sqrMagnitude);
            return Smooth(Mathf.Sqrt(best) / blockRadius);
        }

        bool NearBlocked(Vector3 p, float distance)
        {
            if (blocked.Count == 0) return false;
            Vector3Int c = Cell(p);
            int n = Mathf.CeilToInt(distance / blockRadius);
            for (int x = -n; x <= n; x++)
                for (int y = -n; y <= n; y++)
                    for (int z = -n; z <= n; z++)
                        if (blocked.TryGetValue(c + new Vector3Int(x, y, z), out List<Vector3> list))
                            foreach (Vector3 b in list)
                                if ((b - p).sqrMagnitude < distance * distance) return true;
            return false;
        }

        // Clothing bones that were merged onto the host sit exactly on it and move with it.
        SoftZoneSide[] SidesOf(Transform[] bones)
        {
            var result = new SoftZoneSide[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                Transform b = bones[i];
                if (b == null) continue;
                foreach (SoftZoneSide z in sides)
                    if (b == z.host || (b.IsChildOf(z.host) && (b.position - z.host.position).sqrMagnitude < 1e-8f)) { result[i] = z; break; }
            }
            return result;
        }

        static SoftZoneSide SideOf(SoftZoneSide[] of, int bone) { return bone >= 0 && bone < of.Length ? of[bone] : null; }

        /// <summary>Zones turn around the root of the breast. From the host bone, often deep in the chest, the lever would be so long
        /// that the strain limit leaves almost no angle.</summary>
        static Vector3 Pivot(in SoftSide s) { return new Vector3(s.center.x, s.center.y, s.wall); }

        /// <summary>Radians a zone may turn before its strain, on top of what the shapes need at the same place, gets too large.</summary>
        float LargestTurn(SoftZoneSide z, SoftField field)
        {
            SoftSide s = z.side.shape;
            Vector3 pivot = Pivot(s);
            float e = 0.01f * s.radius, turn = 1f, reach = 1.6f * s.radius;
            // Next to a blocked vertex the share falls to zero within blockRadius; 1.5 is the steepest slope of Smooth.
            float slope = 1.5f / blockRadius;
            const int grid = 14;
            float cell = 0.5f * new Vector3(2f * reach / grid, 2f * reach / grid, s.depth / grid).magnitude;
            object gate = new object();
            // Only the smallest one counts, so the order does not matter.
            Parallel.For(0, grid + 1, () => 1f, (i, _, least) =>
            {
                for (int j = 0; j <= grid; j++)
                    for (int k = 1; k <= grid; k++)
                    {
                        var p = new Vector3(s.center.x + reach * (2f * i / grid - 1f), s.center.y + reach * (2f * j / grid - 1f), s.wall + 1.25f * s.depth * k / grid);     // loose clothes hang in front of the tip
                        if (Best(s, p) <= 0f) continue;
                        float edge = NearBlocked(p, blockRadius + cell) ? slope : 0f;
                        float room = Mathf.Min(MaxStrain, TotalStrain - field.StrainAt(p));
                        for (int n = 0; n < SoftZoneSide.Count; n++)
                        {
                            var zone = (SoftZone)n;
                            float w = Raw(s, zone, p);
                            if (w <= 0f) continue;
                            var g = new Vector3(
                                Raw(s, zone, p + new Vector3(e, 0, 0)) - Raw(s, zone, p - new Vector3(e, 0, 0)),
                                Raw(s, zone, p + new Vector3(0, e, 0)) - Raw(s, zone, p - new Vector3(0, e, 0)),
                                Raw(s, zone, p + new Vector3(0, 0, e)) - Raw(s, zone, p - new Vector3(0, 0, e))) / (2f * e);
                            least = Mathf.Min(least, room / (w + (p - pivot).magnitude * (g.magnitude + w * edge)));
                        }
                    }
                return least;
            }, least => { lock (gate) turn = Mathf.Min(turn, least); });
            return turn;
        }

        // ---------------------------------------------------------------- build copy only

        /// <summary>Creates the bones and their PhysBone, and keeps the avatar's own PhysBones away from them.</summary>
        public void AddBones(SoftPlan plan)
        {
            if (System.Array.Exists(sides, z => Flat(z.host))) return;      // both sides or none
            foreach (SoftZoneSide z in sides)
            {
                float scale = Mathf.Abs(z.host.lossyScale.x);
                var root = new GameObject("MCR_SoftZones" + (z.side.right ? "_R" : "_L"));
                root.SetActive(false);
                z.root = root.transform;
                z.root.SetParent(z.host, false);
                z.root.rotation = frame.rotation;
                SoftSide s = z.side.shape;
                Vector3 pivot = Pivot(s);
                float reach = 0f;
                for (int i = 0; i < SoftZoneSide.Count; i++)
                {
                    Vector2 d = Directions[i] * (0.6f * s.radius);
                    Vector3 to = new Vector3(s.center.x + d.x * s.sign, s.center.y + d.y, s.wall + 0.7f * s.depth) - pivot;
                    Transform t = new GameObject("MCR_Soft" + (SoftZone)i).transform;
                    t.SetParent(z.root, false);
                    t.position = frame.ToWorld(pivot);
                    t.localRotation = Quaternion.FromToRotation(Vector3.up, to);
                    z.bones[i] = t;
                    reach += to.magnitude / SoftZoneSide.Count;
                }
                SoftTuning tuning = plan.tuning;
                VRCPhysBone pb = z.physBone = root.AddComponent<VRCPhysBone>();
                pb.rootTransform = z.root;
                pb.version = VRCPhysBoneBase.Version.Version_1_1;
                pb.integrationType = VRCPhysBoneBase.IntegrationType.Simplified;
                pb.multiChildType = VRCPhysBoneBase.MultiChildType.Ignore;      // the root stays put, each zone is its own chain
                pb.endpointPosition = new Vector3(0f, z.Lever(reach) / scale, 0f);
                pb.pull = Pull(tuning);
                pb.spring = tuning.spring;
                pb.immobileType = VRCPhysBoneBase.ImmobileType.AllMotion;
                pb.immobile = tuning.immobile;
                pb.gravity = 0f;
                pb.limitType = VRCPhysBoneBase.LimitType.Angle;
                pb.maxAngleX = z.angle;
                pb.allowCollision = pb.allowGrabbing = pb.allowPosing = VRCPhysBoneBase.AdvancedBool.False;
                root.SetActive(true);

                foreach (List<VRCPhysBoneBase> list in new[] { z.side.own, plan.both })
                    foreach (VRCPhysBoneBase own in list)
                    {
                        if (own.ignoreTransforms == null) own.ignoreTransforms = new List<Transform>();
                        own.ignoreTransforms.Add(z.root);
                    }
            }
        }

        /// <summary>Moves part of the host's weight to the zone bones. Returns null when this renderer has none in reach.</summary>
        public Mesh Split(SkinnedMeshRenderer r, SoftSkin skin, Mesh source, bool owned)
        {
            if (!System.Array.Exists(skin.leftWeight, w => w > 0f) && !System.Array.Exists(skin.rightWeight, w => w > 0f)) return null;
            Transform[] bones = r.bones;
            Matrix4x4[] bind = source.bindposes;
            var counts = source.GetBonesPerVertex();
            var weights = source.GetAllBoneWeights();
            int n = source.vertexCount;
            if (counts.Length != n) return null;

            SoftZoneSide[] of = SidesOf(bones);
            var newBones = new List<Transform>(bones);
            var newBind = new List<Matrix4x4>(bind);
            // Bones without a bind pose are unused; keep both lists aligned before appending.
            while (newBind.Count < newBones.Count) newBind.Add(Matrix4x4.identity);
            while (newBones.Count < newBind.Count) newBones.Add(null);
            var made = new Dictionary<(int, int), int>();
            var outCounts = new byte[n];
            var outWeights = new List<BoneWeight1>(weights.Length + n);
            var vertex = new List<BoneWeight1>(MaxInfluences + 1);
            int at = 0;
            bool any = false;
            for (int v = 0; v < n; v++)
            {
                vertex.Clear();
                int used = 0;
                for (int i = 0; i < counts[v]; i++)
                {
                    BoneWeight1 w = weights[at++];
                    vertex.Add(w);
                    if (w.weight > 0f) used++;
                }
                if (used < MaxInfluences && (skin.leftWeight[v] > 0f || skin.rightWeight[v] > 0f))
                {
                    // Only the strongest host entry is split; that is the one slot every vertex may use.
                    int best = -1;
                    SoftZoneSide zs = null;
                    for (int i = 0; i < vertex.Count; i++)
                    {
                        SoftZoneSide s = vertex[i].weight > 0f ? SideOf(of, vertex[i].boneIndex) : null;
                        if (s != null && (best < 0 || vertex[i].weight > vertex[best].weight)) { best = i; zs = s; }
                    }
                    if (best >= 0)
                    {
                        Vector3 p = frame.ToLocal(skin.world[v]);
                        for (int zone = 0; zone < SoftZoneSide.Count; zone++)
                        {
                            float share = Raw(zs.side.shape, (SoftZone)zone, p);
                            if (share <= 0f) continue;
                            share *= Open(p) * vertex[best].weight;
                            if (share < MinimumShare) break;
                            int host = vertex[best].boneIndex;
                            if (!made.TryGetValue((host, zone), out int index))
                            {
                                made[(host, zone)] = index = newBones.Count;
                                newBones.Add(zs.bones[zone]);
                                newBind.Add(zs.bones[zone].worldToLocalMatrix * bones[host].localToWorldMatrix * bind[host]);
                            }
                            vertex[best] = new BoneWeight1 { boneIndex = host, weight = vertex[best].weight - share };
                            // An empty slot is reused, so the vertex never grows past what the mesh already stores.
                            int free = vertex.FindIndex(w => w.weight <= 0f);
                            var added = new BoneWeight1 { boneIndex = index, weight = share };
                            if (free >= 0) vertex[free] = added; else vertex.Add(added);
                            vertex.Sort((a, b) => b.weight.CompareTo(a.weight));
                            any = true;
                            break;
                        }
                    }
                }
                outCounts[v] = (byte)vertex.Count;
                outWeights.AddRange(vertex);
            }
            Mesh result = null;
            if (any)
            {
                result = owned ? source : Object.Instantiate(source);
                if (!owned) result.name = source.name + "_MCR_Soft";
                result.bindposes = newBind.ToArray();
                SoftSkin.Write(result, outCounts, outWeights);
                r.bones = newBones.ToArray();
            }
            return result;
        }
    }
}
#endif
