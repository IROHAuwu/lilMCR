#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using VRC.Dynamics;
using liltoon_MCR;

namespace lilMCR.SoftPhysics
{
    internal enum SoftIssue
    {
        None,
        NoHumanoid,
        NoBones,
        SameSide,
        NoSkin,
        BadScale,
        SharedChain,
    }

    /// <summary>Why hands and arms leave no dents.</summary>
    internal enum SoftNoDents
    {
        None,
        Quality,
        Off,
        NoModule,
        Material,
        Contacts,
    }

    /// <summary>One side of the rig as it will be built.</summary>
    internal sealed class SoftSidePlan
    {
        public bool right;
        public Transform top;               // highest bone that belongs to this side only
        public Transform main;              // PhysBone root
        public Transform tip;               // next joint, null when the main bone is the last one
        public Vector3 axis;                // main bone direction in its local space
        public SoftSide shape;
        public Transform weight;            // build only: what the PhysBone moves
        public Vector3 middle, middleLocal; // where that weight rests, world space and on the main bone
        public float ball;                  // metres from there to the skin that arms and hands can reach
        public float reach;                 // main bone to the front of the skin, metres
        public float slope;                 // how steep the ribs are below it when the avatar lies on its back: 0 level, 1 upright
        public Vector3 pivot;               // of the main bone, chest frame
        public float toMiddle;              // from Mark to where the skins of both sides would meet, metres
        public float untilTouch;            // how far Mark can go there before they do
        public readonly List<VRCPhysBoneBase> own = new List<VRCPhysBoneBase>();
        public HashSet<Transform> bones;

        /// <summary>The place that stands for the breast in the shader, chest frame, and its size.</summary>
        public Vector3 Mark { get { return new Vector3(shape.center.x, shape.center.y, shape.wall + 0.45f * shape.depth); } }
        public float Size { get { return Mathf.Max(shape.radius, 0.6f * shape.depth); } }

        /// <summary>How far in front of the part of the chest that does not move Mark lies, metres.</summary>
        public float Front { get { return Mathf.Max(Mark.z - pivot.z, 0.45f * shape.depth); } }

        /// <summary>How far Mark comes closer to the other side when the bone turns by this much, metres.</summary>
        public float Closing(float turn)
        {
            Vector3 d = Mark - pivot;
            return -shape.sign * d.x * (Mathf.Cos(turn) - 1f) + d.z * Mathf.Sin(turn);
        }

        /// <summary>The other way round. More than the bone can do gives the furthest it can.</summary>
        public float Turn(float closing)
        {
            Vector3 d = Mark - pivot;
            float inward = -shape.sign * d.x, far = Mathf.Max(1e-5f, new Vector2(inward, d.z).magnitude);
            return Mathf.Max(0f, Mathf.Atan2(d.z, inward) - Mathf.Acos(Mathf.Clamp((inward + closing) / far, -1f, 1f)));
        }
    }

    /// <summary>
    /// Read-only analysis shared by the Inspector and the build, so the Inspector shows exactly what the build does.
    /// </summary>
    internal sealed class SoftPlan
    {
        public SoftIssue issue;
        public string detail = "";
        public Animator animator;
        public Transform chest;
        public SoftFrame frame;
        public SkinnedMeshRenderer body;
        public SoftSidePlan left, right;
        public readonly List<VRCPhysBoneBase> both = new List<VRCPhysBoneBase>();      // one PhysBone drives both sides
        public HashSet<Transform> torso;
        public SoftTorso ribs;              // the body behind the breasts
        public HashSet<Transform> center;
        public SoftQuality quality;
        public SoftTuning tuning;
        public SoftField field;
        public SoftAmounts? range;          // preview only: the amounts the shape keys are made for
        public bool zones;
        public bool skinPress;              // the body's breast materials take the breast profile of Skin Press
        public SoftNoDents noDents;         // why not
        public string noDentsOn = "";       // the material that cannot, with its shader
        public float dent;                  // metres skin gives way before the breast itself is pushed
        float usualDent;                    // the same at 100%
        public List<SoftArm> arms = new List<SoftArm>();
        public bool ArmsPush { get { return quality >= SoftQuality.Ultra && tuning.arms > 0f; } }
        /// <summary>A collider on an arm that the breasts stop using, because a better one takes over or the arms are turned off.</summary>
        public bool Replaced(VRCPhysBoneColliderBase c)
        {
            return quality >= SoftQuality.Ultra && arms.Exists(a => a.Holds(c) && !(ArmsPush && a.own == c));
        }
        /// <summary>Colliders of the avatar that the breasts stop using: they sit on the torso and would hold them in place.</summary>
        public readonly HashSet<VRCPhysBoneColliderBase> walls = new HashSet<VRCPhysBoneColliderBase>();
        public float press;                 // metres each side may be pushed flat against the other, 0 = they only touch
        public float designedPress;         // the same at 100%, 0 when the materials cannot do it
        public float yields = Yields;       // share of the press by which the whole breast gives way when the room is used up
        public float middle;                // where the skins of both sides would meet, chest frame
        public SoftInner inner;             // the skin on both sides of that place, null without dents
        public readonly List<KeyValuePair<Renderer, int>> pressSlots = new List<KeyValuePair<Renderer, int>>();
        public SoftZones zoneSet;           // null when the quality leaves them out or the meshes have no room
        /// <summary>Every mesh the build may deform, read once.</summary>
        public readonly List<KeyValuePair<SkinnedMeshRenderer, SoftSkin>> skins = new List<KeyValuePair<SkinnedMeshRenderer, SoftSkin>>();
        public SoftCost now, add;           // on the avatar, and what the build adds

        public bool Ok { get { return issue == SoftIssue.None; } }

        /// <summary>The avatar has PhysBones here, but none of them is on.</summary>
        public static bool Asleep(List<VRCPhysBoneBase> list)
        {
            foreach (VRCPhysBoneBase pb in list)
                if (IsOn(pb)) return false;
            return list.Count > 0;
        }

        internal static bool IsOn(VRCPhysBoneBase pb) { return pb.enabled && pb.gameObject.activeInHierarchy; }

        /// <summary>The torso at the height of the breasts, measured on the skin.</summary>
        static SoftTorso Ribs(SoftPlan plan, SoftSkin skin)
        {
            SoftSide l = plan.left.shape, r = plan.right.shape;
            float shoulder = Mathf.Abs(plan.frame.ToLocal(plan.animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position).x);
            float y = 0.5f * (l.center.y + r.center.y), band = 0.6f * Mathf.Max(l.radius, r.radius), wall = 0.5f * (l.wall + r.wall);
            var xs = new List<float>();
            var zs = new List<float>();
            for (int v = 0; v < skin.world.Length; v++)
            {
                if (skin.torso[v] < 0.6f || skin.leftWeight[v] + skin.rightWeight[v] > 0.2f) continue;
                Vector3 p = plan.frame.ToLocal(skin.world[v]);
                if (Mathf.Abs(p.y - y) > band) continue;
                xs.Add(Mathf.Abs(p.x));
                zs.Add(p.z);
            }
            // The usual build, for a body that is cut away under the clothes.
            float wide = 0.95f * shoulder, back = wall - 1.3f * wide;
            if (xs.Count >= 24)
            {
                xs.Sort();
                zs.Sort();
                wide = Mathf.Clamp(At(xs, 0.97f), 0.7f * shoulder, 1.3f * shoulder);
                back = Mathf.Clamp(At(zs, 0.03f), wall - 2f * wide, wall - 0.9f * wide);
            }
            return new SoftTorso { middle = 0.5f * (wall + back), wide = Mathf.Max(wide, 1e-4f), deep = Mathf.Max(0.5f * (wall - back), 1e-4f) };
        }

        SoftPlan Fail(SoftIssue i, string d = "")
        {
            issue = i;
            detail = d ?? "";
            read.Clear();
            return this;
        }

        /// <param name="onlyCheck">Stops as soon as it is clear whether it can be built. Only Ok and the issue count then.</param>
        public static SoftPlan Create(GameObject avatar, MacaronSoftPhysics settings, bool onlyCheck = false)
        {
            var plan = new SoftPlan();
            Animator anim = avatar != null ? avatar.GetComponent<Animator>() : null;
            if (anim == null || !anim.isHuman) return plan.Fail(SoftIssue.NoHumanoid);
            plan.animator = anim;
            Transform spine = anim.GetBoneTransform(HumanBodyBones.Spine);
            Transform chest = anim.GetBoneTransform(HumanBodyBones.UpperChest);
            if (chest == null) chest = anim.GetBoneTransform(HumanBodyBones.Chest);
            if (chest == null) chest = spine;
            Transform armL = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm), armR = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            Transform neck = anim.GetBoneTransform(HumanBodyBones.Neck);
            if (neck == null) neck = anim.GetBoneTransform(HumanBodyBones.Head);
            if (chest == null || armL == null || armR == null || hips == null || neck == null) return plan.Fail(SoftIssue.NoHumanoid);
            plan.chest = chest;

            Vector3 rightAxis = armR.position - armL.position;
            Vector3 upAxis = neck.position - hips.position;
            Vector3 forward = Vector3.Cross(rightAxis, upAxis);
            if (!(rightAxis.magnitude > 1e-4f) || !(forward.magnitude > 1e-6f)) return plan.Fail(SoftIssue.BadScale, chest.name);
            plan.frame = new SoftFrame
            {
                origin = 0.5f * (armL.position + armR.position),
                rotation = Quaternion.LookRotation(forward, Vector3.Cross(forward, rightAxis)),
            };

            Transform torsoRoot = anim.GetBoneTransform(HumanBodyBones.Chest);
            if (torsoRoot == null) torsoRoot = spine != null ? spine : chest;
            Transform topL = settings.leftBone, topR = settings.rightBone;
            if (topL == null || topR == null)
            {
                FindSides(anim, torsoRoot, plan.frame, out Transform autoL, out Transform autoR);
                if (topL == null) topL = autoL;
                if (topR == null) topR = autoR;
            }
            // Chosen by someone who faces the avatar: left is the avatar's own left.
            else if (Across(topL, plan.frame) > Across(topR, plan.frame)) (topL, topR) = (topR, topL);
            if (topL == null || topR == null || !topL.IsChildOf(hips) || !topR.IsChildOf(hips)) return plan.Fail(SoftIssue.NoBones);
            if (topL == topR || topL.IsChildOf(topR) || topR.IsChildOf(topL)) return plan.Fail(SoftIssue.SameSide, topL.name);
            if (HoldsHumanoid(anim, topL) || HoldsHumanoid(anim, topR)) return plan.Fail(SoftIssue.NoBones);

            plan.left = new SoftSidePlan { top = topL, bones = Subtree(topL) };
            plan.right = new SoftSidePlan { right = true, top = topR, bones = Subtree(topR) };
            plan.torso = TorsoBones(anim, hips);
            plan.center = new HashSet<Transform>();
            for (Transform t = topL.parent; t != null && t != chest.parent; t = t.parent)
                if (topR.IsChildOf(t) && !HoldsHumanoid(anim, t)) plan.center.Add(t);

            SoftSkin skin = plan.PickBody(avatar, settings.bodyRenderer);
            if (skin == null) return plan.Fail(SoftIssue.NoSkin);
            if (!Uniform(chest)) return plan.Fail(SoftIssue.BadScale, chest.name);

            // What is marked as editor only is gone when the avatar is built.
            VRCPhysBoneBase[] all = Array.FindAll(avatar.GetComponentsInChildren<VRCPhysBoneBase>(true), b => !SoftCost.EditorOnly(b, avatar.transform));
            var roots = new HashSet<Transform>();
            foreach (VRCPhysBoneBase pb in all) roots.Add(pb.GetRootTransform());
            foreach (VRCPhysBoneBase pb in all)
            {
                HashSet<Transform> moved = Affected(pb, roots);
                bool l = moved.Overlaps(plan.left.bones), r = moved.Overlaps(plan.right.bones);
                if (!l && !r) continue;
                foreach (Transform t in moved)
                    if (!plan.left.bones.Contains(t) && !plan.right.bones.Contains(t) && !plan.center.Contains(t))
                        return plan.Fail(SoftIssue.SharedChain, pb.name);
                // A chain that starts below the first moving joint is an accessory (a ribbon on the chest), not the main bone.
                Transform root = pb.GetRootTransform();
                if (l && r) plan.both.Add(pb);
                else if (l && plan.CarriesSkin(plan.left, root, skin)) plan.left.own.Add(pb);
                else if (r && plan.CarriesSkin(plan.right, root, skin)) plan.right.own.Add(pb);
            }

            if (!plan.Measure(plan.left, skin) || !plan.Measure(plan.right, skin)) return plan.Fail(SoftIssue.NoSkin);
            foreach (SoftSidePlan side in new[] { plan.left, plan.right })
                if (!Uniform(side.main)) return plan.Fail(SoftIssue.BadScale, side.main.name);
            if (onlyCheck) { plan.read.Clear(); return plan; }

            plan.ribs = Ribs(plan, skin);
            foreach (SoftSidePlan side in new[] { plan.left, plan.right }) side.slope = plan.ribs.Slope(side.shape.center.x);

            plan.tuning = SoftTuning.Resolve(settings.feel, settings.sliders);
            plan.arms = SoftArm.Find(avatar, anim, plan.body, plan.tuning.arms);
            plan.FindWalls();
            plan.Count(avatar, all, settings.quality);
            if (plan.quality >= SoftQuality.Medium)
            {
                foreach (SkinnedMeshRenderer r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (settings.excludedRenderers != null && settings.excludedRenderers.Contains(r) || SoftCost.EditorOnly(r, avatar.transform)) continue;
                    SoftSkin s = plan.Read(r);
                    if (s != null) plan.skins.Add(new KeyValuePair<SkinnedMeshRenderer, SoftSkin>(r, s));
                }
                plan.field = new SoftField(plan.left.shape, plan.right.shape, plan.ribs, SoftAmounts.Of(plan.tuning, plan.quality >= SoftQuality.High));
                if (settings.wholeRange) plan.range = SoftAmounts.Most;
                if (plan.zones)
                {
                    plan.zoneSet = SoftZones.Create(plan, plan.field, plan.skins);
                    if (plan.zoneSet == null) { plan.zones = false; plan.add = plan.Cost(); }
                }
                plan.Meeting();
                plan.PlanPress(avatar, settings);
            }
            plan.read.Clear();
            return plan;
        }

        // ---------------------------------------------------------------- Skin Press

        const float Room = 0.25f;           // how flat one side can be pressed, as a share of its radius
        const float Yields = 0.7f;          // of what the skins overlap at that point, the rest stays flat skin

        void PlanPress(GameObject avatar, MacaronSoftPhysics settings)
        {
            noDents = quality < SoftQuality.Ultra ? SoftNoDents.Quality : !settings.skinPress ? SoftNoDents.Off
                : MacaronIndentBridge.SupportsBreastPress == null ? SoftNoDents.NoModule : SoftNoDents.None;
            if (noDents != SoftNoDents.None) return;
            bool bodyOk = false, all = true;
            foreach (KeyValuePair<SkinnedMeshRenderer, SoftSkin> e in skins)
            {
                Material[] materials = e.Key.sharedMaterials;
                Mesh mesh = e.Key.sharedMesh;
                if (mesh.subMeshCount == 0) continue;       // nothing is drawn
                bool ok = true;
                int first = pressSlots.Count;
                for (int i = 0; i < materials.Length && ok; i++)
                {
                    // Extra materials draw the last submesh again.
                    if (!Reaches(mesh, Mathf.Min(i, mesh.subMeshCount - 1), e.Value)) continue;
                    ok = materials[i] != null && MacaronIndentBridge.SupportsBreastPress(materials[i]);
                    if (ok) pressSlots.Add(new KeyValuePair<Renderer, int>(e.Key, i));
                    else if (e.Key == body) noDentsOn = materials[i] != null ? materials[i].name + "（" + (materials[i].shader != null ? materials[i].shader.name : "-") + "）" : "-";
                }
                if (!ok) pressSlots.RemoveRange(first, pressSlots.Count - first);
                if (e.Key == body) bodyOk = ok;
                all &= ok;
            }
            // Clothes must not dent over skin that does not.
            if (!bodyOk || pressSlots.Count == 0) { pressSlots.Clear(); noDents = SoftNoDents.Material; return; }
            var renderers = new HashSet<Renderer>();
            foreach (KeyValuePair<Renderer, int> s in pressSlots) renderers.Add(s.Key);
            int groups = (renderers.Count + 3) / 4;
            int more = 2 + (ArmsPush ? arms.Count : 0) + groups + (MacaronIndentBridge.HasIndent != null && MacaronIndentBridge.HasIndent(avatar) ? 0 : groups);
            if (settings.quality == SoftQuality.Auto && !now.Fits(new SoftCost { contacts = add.contacts + more })) { pressSlots.Clear(); noDents = SoftNoDents.Contacts; return; }
            add.contacts += more;
            skinPress = true;
            usualDent = DentOf(Mathf.Abs(avatar.transform.lossyScale.x));
            dent = usualDent * tuning.dent;
            if (all) designedPress = Mathf.Min(Room * Mathf.Min(left.shape.radius, right.shape.radius), 0.4f * Mathf.Min(left.shape.depth, right.shape.depth));
            press = PressOf(tuning);
            inner = SoftInner.Of(this, middle, Mathf.Max(1e-4f, Mathf.Abs(avatar.transform.lossyScale.x)));
        }

        public float PressOf(SoftTuning t) { return designedPress * t.meet; }

        /// <summary>Takes over changed sliders without measuring the avatar again. SoftRig.Resize brings the rig up to date.</summary>
        public void Adjust(SoftTuning t)
        {
            tuning = t;
            foreach (SoftArm arm in arms) arm.Resize(t.arms);
            if (!skinPress) return;
            dent = usualDent * t.dent;
            press = PressOf(t);
        }

        /// <summary>How close a weight may come to the middle between both, which are this far apart: until the skin has gone flat by the press.</summary>
        public float Apart(SoftSidePlan side, SoftSwing swing, float gap, float press)
        {
            float half = 0.5f * gap, room = 2f * press * side.Size / (left.Size + right.Size);       // as the shader shares it out
            // The bone turns less than its weight moves, see SoftSwing.
            float turn = Mathf.Min(side.Turn(side.untilTouch + room), 1.3f * swing.Aim);
            float weight = swing.Aim * swing.length * Mathf.Tan(turn / swing.Aim) / Mathf.Max(0.1f, swing.sideways);
            return half - Mathf.Clamp(weight, 0.05f * gap, 0.46f * gap);
        }

        /// <summary>Clothes from a closed menu do not count. The body does, even when an outfit hides it.</summary>
        public bool Worn(Renderer r) { return r == body || r.enabled && r.gameObject.activeInHierarchy; }

        /// <summary>
        /// Where the two sides meet when they swing towards each other. Measured on what the avatar wears now by turning the skin
        /// with its bone: how far a breast is from the middle says little about where its skin, or a padded bra, touches first.
        /// </summary>
        void Meeting()
        {
            if (quality < SoftQuality.Ultra) return;
            var l = new MeetingSkin(left);
            var r = new MeetingSkin(right);
            foreach (KeyValuePair<SkinnedMeshRenderer, SoftSkin> e in skins)
            {
                if (!Worn(e.Key)) continue;
                l.Add(frame, e.Value.world, e.Value.leftWeight);
                r.Add(frame, e.Value.world, e.Value.rightWeight);
            }
            float a = left.Mark.x, b = right.Mark.x;
            // Halfway between the skins, and never far from halfway between the breasts.
            middle = Mathf.Clamp(l.Empty || r.Empty ? 0.5f * (a + b) : 0.5f * (l.Reach(0f) - r.Reach(0f)), Mathf.Lerp(a, b, 0.35f), Mathf.Lerp(a, b, 0.65f));
            float follow = 0f;
            foreach (MeetingSkin s in new[] { l, r })
            {
                SoftSidePlan side = s.side;
                side.toMiddle = Mathf.Max(Mathf.Abs(side.Mark.x - middle), 0.05f * side.Size);
                float goal = -side.shape.sign * middle, touch = Mathf.Max(0f, side.toMiddle - 0.9f * side.Size), more = 1f;
                if (!s.Empty)
                {
                    float most = side.Turn(0.95f * side.toMiddle), from = 0f, to = most;
                    for (int i = 0; i < 10; i++)
                    {
                        float half = 0.5f * (from + to);
                        if (s.Past(half, goal)) to = half; else from = half;
                    }
                    touch = side.Closing(to);
                    // The skin that meets first often sticks out further than Mark and gets closer faster, or slower.
                    float room = Room * side.Size;
                    more = (s.Reach(side.Turn(touch + room)) - goal) / room;
                }
                // The shader starts a little earlier, and at rest it has to be off.
                side.untilTouch = Mathf.Max(touch, 0.031f * side.Size);
                follow += 0.5f * more;
            }
            yields = Yields * Mathf.Clamp(follow, 0.2f, 1f);
        }

        /// <summary>The skin of one side that can meet the other, seen from above.</summary>
        sealed class MeetingSkin
        {
            const float Least = 0.4f;       // less than that belongs to the valley between them
            public readonly SoftSidePlan side;
            readonly List<Vector3> points = new List<Vector3>();        // from the pivot: towards the other side, forward, share of the turn
            float[] reach = Array.Empty<float>();

            public MeetingSkin(SoftSidePlan side) { this.side = side; }
            public bool Empty { get { return points.Count < 8; } }

            public void Add(SoftFrame frame, Vector3[] world, float[] share)
            {
                Quaternion turn = Quaternion.Inverse(frame.rotation);
                for (int v = 0; v < world.Length; v++)
                {
                    if (share[v] < Least) continue;
                    Vector3 p = turn * (world[v] - frame.origin) - side.pivot;
                    points.Add(new Vector3(-side.shape.sign * p.x, p.z, share[v]));
                }
            }

            int Stray { get { return points.Count / 200; } }

            /// <summary>Does it get past this place, measured from the middle of the chest? A few stray vertices do not count.</summary>
            public bool Past(float turn, float goal)
            {
                float c = Mathf.Cos(turn) - 1f, s = Mathf.Sin(turn);
                goal += side.shape.sign * side.pivot.x;
                int count = 0, stray = Stray;
                foreach (Vector3 p in points)
                    if (p.x + p.z * (p.x * c + p.y * s) >= goal && ++count > stray) return true;
                return false;
            }

            /// <summary>How far it gets towards the other side.</summary>
            public float Reach(float turn)
            {
                float c = Mathf.Cos(turn) - 1f, s = Mathf.Sin(turn);
                if (reach.Length != points.Count) reach = new float[points.Count];
                for (int i = 0; i < reach.Length; i++) { Vector3 p = points[i]; reach[i] = p.x + p.z * (p.x * c + p.y * s); }
                // The one that has as many above it as may stray, without sorting the rest.
                int low = 0, high = reach.Length - 1, want = high - Stray;
                while (low < high)
                {
                    float pivot = reach[(low + high) / 2];
                    int i = low, j = high;
                    while (i <= j)
                    {
                        while (reach[i] < pivot) i++;
                        while (reach[j] > pivot) j--;
                        if (i > j) break;
                        float t = reach[i]; reach[i++] = reach[j]; reach[j--] = t;
                    }
                    if (want <= j) high = j; else if (want >= i) low = i; else break;
                }
                return reach[want] - side.shape.sign * side.pivot.x;
            }
        }

        // The same share of the size on every avatar, within what skin can show without tearing.
        float DentOf(float scale)
        {
            return Mathf.Clamp(0.13f * (left.shape.radius + right.shape.radius), 0.008f * scale, 0.032f * scale);
        }

        // A hand first sinks in by HandFirst of the dent, then the breast moves away. It moves less than what pushes it, and the rest
        // of the dent makes up for that. An arm is wide and pushes sooner.
        const float HandFirst = 0.45f, ArmFirst = 0.2f;

        /// <summary>Radius of the ball that meets arms and hands.</summary>
        public float BallOf(SoftSidePlan side)
        {
            return Mathf.Max(side.ball - HandFirst * dent, 0.4f * side.ball);
        }

        /// <summary>
        /// The deepest dent, metres. More than the breast needs to move away, for an arm that presses harder than it can follow.
        /// Never deeper than a third of the breast, so the chest behind it stays covered.
        /// </summary>
        public float Deepest
        {
            get { return Mathf.Max(dent, Mathf.Min(1.6f * dent, 0.3f * Mathf.Min(left.shape.depth, right.shape.depth))); }
        }

        /// <summary>How much larger than the arm its collider is, metres.</summary>
        public float ArmAhead { get { return (HandFirst - ArmFirst) * dent; } }

        void FindWalls()
        {
            foreach (SoftSidePlan side in new[] { left, right })
                foreach (VRCPhysBoneBase pb in Splits ? both.Concat(side.own) : side.own)
                {
                    if (pb.colliders == null) continue;
                    foreach (VRCPhysBoneColliderBase c in pb.colliders)
                    {
                        if (c == null) continue;
                        Transform t = c.GetRootTransform();
                        // Resting against something from the start is no better than a collider that moves along.
                        if (t == null || torso.Contains(t) || SoftCollider.Of(c).Depth(side.middle, 0.9f * side.ball) > 0f) walls.Add(c);
                    }
                }
        }

        static bool Reaches(Mesh mesh, int subMesh, SoftSkin skin)
        {
            foreach (int v in mesh.GetIndices(subMesh))
                if (skin.leftWeight[v] > 0.02f || skin.rightWeight[v] > 0.02f) return true;
            return false;
        }

        // ---------------------------------------------------------------- bones

        static readonly string[] Words = { "breast", "bust", "boob", "oppai", "mune", "chichi", "乳", "胸", "おっぱい", "가슴" };

        static bool Named(string name)
        {
            string n = name.ToLowerInvariant();
            foreach (string w in Words)
            {
                int at = n.IndexOf(w, StringComparison.Ordinal);
                if (at < 0) continue;
                // "robust", "immune": a Latin word only counts at the start of a name part.
                if (w[0] < 128 && at > 0 && char.IsLetter(name[at - 1]) && !char.IsUpper(name[at])) continue;
                return true;
            }
            return false;
        }

        /// <summary>The highest breast bone on each side of the chest. Position decides the side, not the name.</summary>
        internal static void FindSides(Animator anim, Transform root, SoftFrame frame, out Transform left, out Transform right)
        {
            left = right = null;
            float bestL = 0f, bestR = 0f;
            Transform foundL = null, foundR = null;
            void Visit(Transform t)
            {
                if (t != root && IsHumanoid(anim, t) && t != anim.GetBoneTransform(HumanBodyBones.UpperChest)) return;
                if (t != root && Named(t.name) && !HoldsHumanoid(anim, t))
                {
                    // A bone for both sides carries something over there. A pendant that hangs in the middle is no reason to look on.
                    float own = frame.ToLocal(t.position).x, other = float.MinValue;
                    Transform[] below = t.GetComponentsInChildren<Transform>(true);
                    foreach (Transform c in below) other = Mathf.Max(other, -Mathf.Sign(own) * frame.ToLocal(c.position).x);
                    int size = below.Length;
                    if (Mathf.Abs(own) > 1e-4f && other < 0.25f * Mathf.Abs(own))
                    {
                        if (own < 0f) { if (size > bestL) { bestL = size; foundL = t; } }
                        else if (size > bestR) { bestR = size; foundR = t; }
                        return;
                    }
                }
                for (int i = 0; i < t.childCount; i++) Visit(t.GetChild(i));
            }
            if (root != null) Visit(root);
            left = foundL;
            right = foundR;
        }

        // Where a bone and everything on it is on average, from the avatar's left to its right.
        static float Across(Transform top, SoftFrame frame)
        {
            float sum = 0f;
            Transform[] all = top.GetComponentsInChildren<Transform>(true);
            foreach (Transform t in all) sum += frame.ToLocal(t.position).x;
            return sum / all.Length;
        }

        static bool IsHumanoid(Animator anim, Transform t)
        {
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                if (anim.GetBoneTransform((HumanBodyBones)i) == t) return true;
            return false;
        }

        static bool HoldsHumanoid(Animator anim, Transform t)
        {
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                Transform b = anim.GetBoneTransform((HumanBodyBones)i);
                if (b != null && b.IsChildOf(t)) return true;
            }
            return false;
        }

        static HashSet<Transform> Subtree(Transform t)
        {
            return new HashSet<Transform>(t.GetComponentsInChildren<Transform>(true));
        }

        static HashSet<Transform> TorsoBones(Animator anim, Transform hips)
        {
            var stop = new HashSet<Transform>();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var b = (HumanBodyBones)i;
                if (b == HumanBodyBones.Hips || b == HumanBodyBones.Spine || b == HumanBodyBones.Chest || b == HumanBodyBones.UpperChest) continue;
                Transform t = anim.GetBoneTransform(b);
                if (t != null) stop.Add(t);
            }
            var set = new HashSet<Transform>();
            void Visit(Transform t)
            {
                if (stop.Contains(t)) return;
                set.Add(t);
                for (int i = 0; i < t.childCount; i++) Visit(t.GetChild(i));
            }
            Visit(hips);
            return set;
        }

        // Newer SDKs only; older ones behave as if it were off.
        static readonly FieldInfo IgnoreOthers = typeof(VRCPhysBoneBase).GetField("ignoreOtherPhysBones");

        // roots: the root of every PhysBone on the avatar. In game the avatar is on its own, so characters next to it in the
        // scene do not count.
        static HashSet<Transform> Affected(VRCPhysBoneBase pb, HashSet<Transform> roots)
        {
            Transform root = pb.GetRootTransform();
            var skip = new HashSet<Transform>();
            if (pb.ignoreTransforms != null)
                foreach (Transform t in pb.ignoreTransforms)
                    if (t != null) skip.Add(t);
            bool others = IgnoreOthers != null && IgnoreOthers.FieldType == typeof(bool) && (bool)IgnoreOthers.GetValue(pb);
            var set = new HashSet<Transform>();
            void Visit(Transform t)
            {
                if (skip.Contains(t) || (others && t != root && roots.Contains(t))) return;
                set.Add(t);
                for (int i = 0; i < t.childCount; i++) Visit(t.GetChild(i));
            }
            Visit(root);
            return set;
        }

        internal static bool Uniform(Transform t)
        {
            Matrix4x4 m = t.localToWorldMatrix;
            float x = m.GetColumn(0).magnitude, y = m.GetColumn(1).magnitude, z = m.GetColumn(2).magnitude;
            float s = Mathf.Max(x, Mathf.Max(y, z));
            return s > 1e-5f && m.determinant > 0f && Mathf.Min(x, Mathf.Min(y, z)) > s * 0.98f;
        }

        // ---------------------------------------------------------------- skin

        // Only while Create runs: the search for the body reads most of the meshes that are needed again afterwards.
        readonly Dictionary<SkinnedMeshRenderer, SoftSkin> read = new Dictionary<SkinnedMeshRenderer, SoftSkin>();

        SoftSkin Read(SkinnedMeshRenderer r)
        {
            if (!read.TryGetValue(r, out SoftSkin s)) read[r] = s = SoftSkin.Read(r, torso, left.bones, right.bones);
            return s;
        }

        SoftSkin PickBody(GameObject avatar, SkinnedMeshRenderer chosen)
        {
            SkinnedMeshRenderer best = null;
            SoftSkin bestSkin = null;
            float bestScore = 0f;
            foreach (SkinnedMeshRenderer r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (chosen != null && r != chosen) continue;
                if (!UsesSides(r) || SoftCost.EditorOnly(r, avatar.transform)) continue;
                SoftSkin s = Read(r);
                if (s == null) continue;
                int count = 0;
                for (int v = 0; v < s.world.Length; v++)
                    if (s.leftWeight[v] + s.rightWeight[v] > 0.1f) count++;
                if (count == 0) continue;
                // The skin usually has the most chest vertices. Prefer it by name too, and prefer what is worn in the scene.
                string n = r.name.ToLowerInvariant();
                float score = count * (n.Contains("body") || n.Contains("skin") || n.Contains("素体") ? 4f : 1f) * (r.gameObject.activeInHierarchy ? 2f : 1f);
                if (score <= bestScore) continue;
                bestScore = score;
                best = r;
                bestSkin = s;
            }
            body = best;
            return bestSkin;
        }

        bool UsesSides(SkinnedMeshRenderer r)
        {
            foreach (Transform b in r.bones)
                if (b != null && (left.bones.Contains(b) || right.bones.Contains(b))) return true;
            return false;
        }

        /// <summary>True when at least a third of this side's skin hangs on the given bone or its children.</summary>
        bool CarriesSkin(SoftSidePlan side, Transform root, SoftSkin skin)
        {
            if (root == null || !side.bones.Contains(root)) return false;
            Dictionary<Transform, float> load = Load(skin);
            float all = 0f, under = 0f;
            foreach (KeyValuePair<Transform, float> e in load)
            {
                if (!side.bones.Contains(e.Key)) continue;
                all += e.Value;
                if (e.Key.IsChildOf(root)) under += e.Value;
            }
            return all > 0f && under >= all / 3f;
        }

        Dictionary<Transform, float> loadCache;

        Dictionary<Transform, float> Load(SoftSkin skin)
        {
            if (loadCache != null) return loadCache;
            loadCache = new Dictionary<Transform, float>();
            Transform[] bones = body.bones;
            foreach (BoneWeight1 w in body.sharedMesh.GetAllBoneWeights())
            {
                if (w.boneIndex < 0 || w.boneIndex >= bones.Length || bones[w.boneIndex] == null) continue;
                Transform b = bones[w.boneIndex];
                loadCache.TryGetValue(b, out float sum);
                loadCache[b] = sum + w.weight;
            }
            return loadCache;
        }

        /// <summary>Total body weight on one bone. Valid after Create.</summary>
        internal float LoadOf(Transform bone)
        {
            return bone != null && loadCache != null && loadCache.TryGetValue(bone, out float w) ? w : 0f;
        }

        bool Measure(SoftSidePlan side, SoftSkin skin)
        {
            Dictionary<Transform, float> load = Load(skin);
            side.main = null;
            foreach (VRCPhysBoneBase pb in side.own)
            {
                bool on = IsOn(pb);
                if (side.main == null || on) side.main = pb.GetRootTransform();
                if (on) break;
            }
            if (side.main == null)
            {
                // First bone from the top that carries skin itself.
                Transform t = side.top;
                while (t != null && !(load.TryGetValue(t, out float own) && own > 0f))
                {
                    Transform next = null;
                    float most = 0f;
                    for (int i = 0; i < t.childCount; i++)
                    {
                        float sum = 0f;
                        foreach (KeyValuePair<Transform, float> e in load)
                            if (e.Key.IsChildOf(t.GetChild(i))) sum += e.Value;
                        if (sum > most) { most = sum; next = t.GetChild(i); }
                    }
                    t = next;
                }
                side.main = t;
            }
            if (side.main == null) return false;

            float[] weight = side.right ? skin.rightWeight : skin.leftWeight;
            var xs = new List<float>();
            var zs = new List<float>();
            var points = new List<Vector3>();
            Vector2 middle = Vector2.zero;
            float total = 0f;
            for (int v = 0; v < weight.Length; v++)
            {
                if (weight[v] < 0.05f) continue;
                Vector3 p = frame.ToLocal(skin.world[v]);
                points.Add(p);
                middle += new Vector2(p.x, p.y) * weight[v];
                total += weight[v];
            }
            if (points.Count < 8 || total <= 0f) return false;
            middle /= total;
            foreach (Vector3 p in points)
            {
                xs.Add((new Vector2(p.x, p.y) - middle).magnitude);
                zs.Add(p.z);
            }
            xs.Sort();
            zs.Sort();
            float radius = At(xs, 0.90f), wall = At(zs, 0.05f), front = At(zs, 0.98f);
            if (!(radius > 1e-4f)) return false;
            side.shape = new SoftSide
            {
                center = new Vector3(middle.x, middle.y, 0.5f * (wall + front)),
                radius = radius,
                wall = wall,
                depth = Mathf.Max(front - wall, 0.5f * radius),
                sign = side.right ? 1f : -1f,
            };

            Vector3 pivot = frame.ToLocal(side.main.position);
            side.pivot = pivot;
            side.reach = Mathf.Max(front - pivot.z, 0.25f * radius);

            FitBall(side, weight, skin);

            // The joint with the most skin below it continues the chain.
            side.tip = null;
            float heavy = -1f;
            for (int i = 0; i < side.main.childCount; i++)
            {
                Transform c = side.main.GetChild(i);
                if (c.localPosition.sqrMagnitude < 1e-12f) continue;
                float sum = 0f;
                foreach (KeyValuePair<Transform, float> e in load)
                    if (e.Key.IsChildOf(c)) sum += e.Value;
                if (sum > heavy) { heavy = sum; side.tip = c; }
            }
            side.axis = side.tip != null
                ? side.tip.localPosition.normalized
                : side.main.InverseTransformDirection(frame.rotation * (new Vector3(middle.x, middle.y, front) - pivot)).normalized;
            return true;
        }

        /// <summary>
        /// The ball that lies closest to the skin that arms and hands can reach. It becomes the weight that the PhysBone moves, so
        /// touching it is touching the breast. Works on the surface alone: how the bones are laid out does not matter.
        /// </summary>
        void FitBall(SoftSidePlan side, float[] weight, SoftSkin skin)
        {
            SoftSide s = side.shape;
            Vector3 pivot = frame.ToLocal(side.main.position);
            // A shallow breast is the front of a larger ball, whose middle lies deeper. The lever needs some length in any case.
            float least = pivot.z + 0.6f * side.reach;
            var start = new Vector3(s.center.x, s.center.y, Mathf.Max(least, s.wall + s.depth - Mathf.Max(0.5f * s.depth, 0.6f * s.radius)));

            // Not the back, and not the side that faces the other breast. Every direction counts the same, however fine the mesh is there.
            var points = new List<Vector4>();
            var cells = new List<int>();
            var count = new int[40];
            for (int v = 0; v < weight.Length; v++)
            {
                if (weight[v] < 0.3f) continue;
                Vector3 p = frame.ToLocal(skin.world[v]), d = p - start;
                float far = d.magnitude;
                if (!(far > 1e-6f) || d.z < -0.3f * far || d.x * s.sign < -0.5f * far) continue;
                int cell = Mathf.Min(7, (int)((Mathf.Atan2(d.y, d.x) / Mathf.PI + 1f) * 4f)) + 8 * Mathf.Min(4, (int)((d.z / far + 0.3f) / 1.3f * 5f));
                count[cell]++;
                cells.Add(cell);
                points.Add(new Vector4(p.x, p.y, p.z, 1f));
            }
            Vector3 middle = start;
            float ball = 0.7f * s.radius;
            if (points.Count >= 8)
            {
                float all = 0f;
                for (int i = 0; i < points.Count; i++)
                {
                    Vector4 p = points[i];
                    p.w = 1f / count[cells[i]];
                    all += p.w;
                    points[i] = p;
                }
                for (int round = 0; round < 12; round++)
                {
                    // Best radius for this middle, then the middle moves towards where the skin is further away than that.
                    float mean = 0f;
                    foreach (Vector4 p in points) mean += p.w * ((Vector3)p - middle).magnitude / all;
                    Vector3 move = Vector3.zero;
                    foreach (Vector4 p in points)
                    {
                        Vector3 d = (Vector3)p - middle;
                        move += d.normalized * (p.w * (d.magnitude - mean) / all);
                    }
                    middle = start + Vector3.ClampMagnitude(middle + 1.5f * move - start, 0.4f * s.radius);
                    middle.z = Mathf.Max(middle.z, least);
                    ball = mean;
                }
                ball = Mathf.Clamp(ball, 0.25f * s.radius, 1.2f * s.radius);
            }
            side.middle = frame.ToWorld(middle);
            side.middleLocal = side.main.InverseTransformPoint(side.middle);
            side.ball = ball;
        }

        internal static float At(List<float> sorted, float q)
        {
            return sorted[Mathf.Clamp(Mathf.RoundToInt(q * (sorted.Count - 1)), 0, sorted.Count - 1)];
        }

        // ---------------------------------------------------------------- cost

        void Count(GameObject avatar, VRCPhysBoneBase[] all, SoftQuality wanted)
        {
            now = SoftCost.Of(avatar);
            foreach (List<VRCPhysBoneBase> list in new[] { left.own, right.own, both })
                foreach (VRCPhysBoneBase pb in list) alone[pb] = SoftCost.Of(avatar, pb);
            foreach (VRCPhysBoneBase pb in all)
                if (pb.colliders != null) used.UnionWith(pb.colliders);
            if (wanted != SoftQuality.Auto)
            {
                quality = wanted;
                zones = quality >= SoftQuality.High;
                add = Cost();
                return;
            }
            for (quality = SoftQuality.Ultra; quality > SoftQuality.Low; quality--)
            {
                zones = quality >= SoftQuality.High;
                add = Cost();
                if (now.Fits(add)) return;
                if (!zones) continue;
                // The zones are the first thing to give up: two PhysBones for the smallest visible change.
                zones = false;
                add = Cost();
                if (now.Fits(add)) return;
            }
            zones = false;
            add = Cost();
        }

        /// <summary>
        /// How far a side turns outward while the avatar lies on its back, radians. The weight of the breast pulls straight
        /// down; what is left of that along the ribs grows with their slope, so it follows the body it lies on. Breasts that sit
        /// close together may not go as far: the cloth between them would be drawn out wide.
        /// </summary>
        public static float Outward(SoftSidePlan side, SoftSwing swing, SoftTuning t)
        {
            float apart = Mathf.Asin(Mathf.Clamp01(MostApart * Mathf.Abs(side.shape.center.x) / Mathf.Max(1e-5f, swing.length)));
            return Mathf.Min(Mathf.Min(PerSlope * side.slope, apart) * t.spread, MostAhead * swing.Aim);
        }

        const float PerSlope = 0.33f;
        const float MostApart = 0.18f;      // how much further from the middle, as a share of the distance there; SoftField.Way adds to it
        const float MostAhead = 1.4f;       // the constraint takes only a share of the turn it is shown, which has to stay below 90 degrees

        /// <summary>The shape follows gravity, which needs the sensor.</summary>
        public bool Flows(SoftQuality q) { return Flows(q, tuning); }

        public static bool Flows(SoftQuality q, SoftTuning t)
        {
            return q >= SoftQuality.High && (t.flow > 0f || t.side > 0f || t.flatten > 0f || t.lengthen > 0f || t.spread > 0f);
        }

        // One PhysBone for both sides becomes two. Chains that lie next to it switched off are left out then, see SoftRig.
        bool Splits { get { return both.Count == 1 && (left.own.Count == 0 && right.own.Count == 0 || !Asleep(both) && LeftOut(left.own) && LeftOut(right.own)); } }

        static bool LeftOut(List<VRCPhysBoneBase> list) { return list.Count == 0 || Asleep(list); }

        /// <summary>Some of the avatar's own chains are off and will be switched on.</summary>
        internal bool Wakes { get { return Asleep(left.own) && LeftOut(both) || Asleep(right.own) && LeftOut(both) || Asleep(both) && left.own.Count + right.own.Count == 0; } }

        // What SoftRig makes of the current quality, in the SDK's way of counting. The dents add their contacts in PlanPress.
        SoftCost Cost()
        {
            var c = new SoftCost();
            bool ultra = quality >= SoftQuality.Ultra, flows = Flows(quality);
            bool split = Splits;
            // As SoftRig.LeaveOut has it: what is left out stays on the avatar as it is and adds nothing.
            List<VRCPhysBoneBase> shared = !split && Asleep(both) && left.own.Count + right.own.Count > 0 ? new List<VRCPhysBoneBase>() : both;
            bool swings = true;
            int feel = 0;       // sides with a chain that collides: the SDK counts only colliders that something uses
            foreach (SoftSidePlan side in new[] { left, right })
            {
                if (shared.Count > 0 && !split && (side.own.Count == 0 || Asleep(side.own) && !Asleep(shared))) { swings = false; continue; }
                List<VRCPhysBoneBase> old = split ? both : side.own;
                foreach (VRCPhysBoneBase pb in old) Chain(ref c, pb, SwingBones, ultra ? 1 : 0, !split || side == left);
                if (old.Count == 0) Chain(ref c, null, SwingBones, ultra ? 1 : 0, false);
                if (old.Count == 0 || old.Exists(Collides)) feel++;
                SoftSwing swing = SoftSwing.Of(frame, side);
                swing.Tune(tuning);
                c.constraints += swing.Even ? 2 : 3;
                if (flows) c.constraints += Outward(side, swing, tuning) != 0f ? 3 : 1;
            }
            if (!split)
                foreach (VRCPhysBoneBase pb in shared) Chain(ref c, pb, alone[pb].transforms, 0, true);
            if (ArmsPush && (feel > 0 || shared.Exists(Collides))) c.colliders += arms.FindAll(a => a.own == null || !used.Contains(a.own)).Count;
            if (ultra && swings) { c.colliders += feel; c.constraints++; }
            if (flows) { c.physBones++; c.transforms += 2; c.contacts += 4; }
            if (zones) { c.physBones += 2; c.transforms += 2 * (1 + SoftZoneSide.Count); }
            // The SDK counts constraints that never ran as one after another.
            c.depth = c.constraints;
            return c;
        }

        const int SwingBones = 2;       // the lever and the weight

        static bool Collides(VRCPhysBoneBase pb) { return pb.allowCollision != VRCPhysBoneBase.AdvancedBool.False; }

        // One PhysBone that the rig sets up anew, in place of an old one unless that is counted already.
        void Chain(ref SoftCost c, VRCPhysBoneBase old, int bones, int walls, bool replaces)
        {
            var with = new List<VRCPhysBoneColliderBase>();
            if (old != null && old.colliders != null) with.AddRange(old.colliders.FindAll(x => x != null && (!this.walls.Contains(x) || both.Contains(old) && !Splits) && !Replaced(x)));
            if (old == null || Collides(old))
            {
                if (ArmsPush) walls += arms.FindAll(a => a.own == null || !with.Contains(a.own)).Count;
            }
            else walls = 0;
            c.physBones++;
            c.transforms += bones;
            c.checks += (bones - 1) * (with.Count + walls);
            if (!replaces) return;
            c.physBones--;
            c.transforms -= alone[old].transforms;
            c.checks -= alone[old].checks;
        }

        readonly Dictionary<VRCPhysBoneBase, SoftCost> alone = new Dictionary<VRCPhysBoneBase, SoftCost>();      // what each of the breasts' own costs now
        readonly HashSet<VRCPhysBoneColliderBase> used = new HashSet<VRCPhysBoneColliderBase>();
    }
}
#endif
