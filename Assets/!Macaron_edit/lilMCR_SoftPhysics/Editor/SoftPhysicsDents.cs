#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Contact.Components;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// In game VRChat tells the materials where the breasts, arms and hands are. In the preview nobody does, so this writes the
    /// same arrays. The layout is the one mcr_indent.hlsl reads.
    /// </summary>
    internal sealed class SoftDents
    {
        const int Most = 8, Self = 8;
        // Bits of the tags, see MCR_INDENT_TAG_* and MacaronBreastPress.
        const int Finger = 1 << 0, Hand = 1 << 1, HandL = 1 << 4, HandR = 1 << 5, FingerL = 1 << 6, FingerR = 1 << 7;
        const int Left = 1, Right = 2, Arm = 4;
        const float FingerRadius = 0.006f, PalmRadius = 0.014f;       // at scale 1
        const int Player = 1;

        struct Part
        {
            public SoftBar bar;
            public bool palm, right;
            public float far;
        }

        // One of VRChat's arrays.
        sealed class Marks
        {
            public readonly Matrix4x4[] places = new Matrix4x4[Most + 1];
            public readonly Vector4[] data = new Vector4[Most + 1];

            public void Put(int i, Matrix4x4 place, int tags)
            {
                places[i] = place;
                data[i] = new Vector4(Bits(Player), Bits(tags), 0f, 0f);
            }

            public void Finish(int count, Matrix4x4 self)
            {
                for (int i = count; i < Most; i++)
                {
                    places[i] = Matrix4x4.identity;
                    data[i] = Vector4.zero;
                }
                places[Self] = self;
                data[Self] = new Vector4(Bits(Player), Bits(count), 0f, 0f);
            }
        }

        static readonly int HandPlaces = Shader.PropertyToID("_VRChatContact_Transforms_MCR_Indent"), HandData = Shader.PropertyToID("_VRChatContact_Data_MCR_Indent");
        static readonly int PairPlaces = Shader.PropertyToID("_VRChatContact_Transforms_" + MacaronBreastPress.Parameter), PairData = Shader.PropertyToID("_VRChatContact_Data_" + MacaronBreastPress.Parameter);

        readonly Transform avatar;
        readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<KeyValuePair<Transform, int>> senders = new List<KeyValuePair<Transform, int>>();
        readonly List<Part> found = new List<Part>();
        readonly Marks pair = new Marks(), hands = new Marks();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        bool arms = true;
        readonly Transform chest;           // what both breasts hang on
        readonly Matrix4x4 middle;          // the receiver between them, in its space

        public SoftDents(GameObject avatar)
        {
            this.avatar = avatar.transform;
            foreach (Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
                if (Array.Exists(r.sharedMaterials, m => m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast))) renderers.Add(r);
            foreach (VRCContactSender s in avatar.GetComponentsInChildren<VRCContactSender>(true))
            {
                if (s.collisionTags == null) continue;
                int tag = s.collisionTags.Contains(MacaronBreastPress.TagLeft) ? Left : s.collisionTags.Contains(MacaronBreastPress.TagRight) ? Right
                    : s.collisionTags.Contains(MacaronBreastPress.TagArm) ? Arm : 0;
                if (tag != 0 && senders.Count < Most) senders.Add(new KeyValuePair<Transform, int>(s.transform, tag));
            }
            // As MacaronIndentBreast.CreateReceivers places it.
            Transform left = senders.Find(s => s.Value == Left).Key, right = senders.Find(s => s.Value == Right).Key;
            chest = left;
            while (chest != null && (right == null || !right.IsChildOf(chest))) chest = chest.parent;
            if (chest == null) chest = this.avatar;
            if (left != null)
            {
                middle = chest.worldToLocalMatrix * Matrix4x4.TRS(left.position + Mathf.Abs(left.lossyScale.y) * left.right, left.rotation, Vector3.one);
            }
        }

        public IReadOnlyList<Renderer> Renderers { get { return renderers; } }

        /// <summary>What the user has not touched stays open: a material that already uses Skin Press then keeps its own.</summary>
        internal static MacaronBreastLook LookOf(SoftPlan plan, SoftPressLook look, float scale)
        {
            look = look.Clamped();
            SoftPressLook usual = SoftPressLook.Default();
            Color? Tone(float strength, Color color, float usualStrength, Color usualColor)
            {
                if (strength == usualStrength && color == usualColor) return null;
                return new Color(color.r, color.g, color.b, strength);
            }
            float radius = 0.5f * (plan.left.shape.radius + plan.right.shape.radius) / scale;
            Vector3 right = plan.right.Mark - plan.left.Mark;
            return new MacaronBreastLook
            {
                softness = Mathf.Clamp(0.35f * radius, 0.012f, 0.045f) * look.softness,
                bulge = look.bulge,
                tint = Tone(look.blush, look.blushColor, usual.blush, usual.blushColor),
                crease = Tone(look.crease, look.creaseColor, usual.crease, usual.creaseColor),
                shadow = Tone(look.shadow, look.shadowColor, usual.shadow, usual.shadowColor),
                shadowRange = look.shadowRange == usual.shadowRange ? (float?)null : look.shadowRange,
                shadowSoftness = look.shadowSoftness == usual.shadowSoftness ? (float?)null : look.shadowSoftness,
                normals = look.relief == usual.relief ? (float?)null : look.relief,
                yields = plan.designedPress > 0f ? plan.yields : 0f,
                shape = plan.inner?.Picture,
                frame = new Vector4(plan.inner != null ? plan.inner.half : 0f, right.y / scale, right.z / scale, 0f),
            };
        }

        public void SetLook(MacaronBreastLook look)
        {
            if (MacaronIndentBridge.SetBreastLook == null) return;
            foreach (Renderer r in renderers)
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast)) MacaronIndentBridge.SetBreastLook(m, look);
        }

        /// <summary>Metres at avatar scale 1. The materials were made for the preview.</summary>
        /// <param name="withArms">Off when the arms are not to push.</param>
        public void SetPress(float press, float depth, bool withArms)
        {
            arms = withArms;
            foreach (Renderer r in renderers)
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || !m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast)) continue;
                    m.SetFloat("_MCR_IndentBreastPress", Mathf.Max(press, MacaronBreastPress.LeastPress));
                    m.SetFloat("_MCR_IndentBreastDepth", depth);
                }
        }

        public void Show(SoftLimb[] limbs)
        {
            if (renderers.Count == 0) return;
            int marks = 0;
            foreach (KeyValuePair<Transform, int> s in senders)
                if (arms || s.Value != Arm) pair.Put(marks++, s.Key.localToWorldMatrix, s.Value);
            pair.Finish(marks, chest.localToWorldMatrix * middle);

            // Two hands have ten parts and the material takes eight: the ones closest to the breasts, as in game.
            found.Clear();
            foreach (SoftLimb l in limbs)
                l.Touching((bar, palm) => found.Add(new Part { bar = bar, palm = palm, right = l.right, far = Far(0.5f * (bar.a + bar.b)) }));
            found.Sort((x, y) => x.far.CompareTo(y.far));
            int n = Mathf.Min(found.Count, Most);
            for (int i = 0; i < n; i++)
            {
                SoftBar bar = found[i].bar;
                bool palm = found[i].palm, right = found[i].right;
                Vector3 line = bar.b - bar.a;
                float unit = palm ? PalmRadius : FingerRadius, half = 0.5f * line.magnitude, round = bar.ra / unit;
                // A palm has one size for everything; a finger is as long as its transform is stretched.
                Vector3 size = palm ? Vector3.one * round : new Vector3(round, round + half / unit, round);
                int tags = palm ? Hand | (right ? HandR : HandL) : Finger | (right ? FingerR : FingerL);
                Quaternion turn = half > 1e-6f ? Quaternion.FromToRotation(Vector3.up, line) : Quaternion.identity;
                hands.Put(i, Matrix4x4.TRS(0.5f * (bar.a + bar.b), turn, size), tags);
            }
            hands.Finish(n, avatar.localToWorldMatrix);
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetMatrixArray(PairPlaces, pair.places);
                block.SetVectorArray(PairData, pair.data);
                block.SetMatrixArray(HandPlaces, hands.places);
                block.SetVectorArray(HandData, hands.data);
                r.SetPropertyBlock(block);
            }
        }

        float Far(Vector3 p)
        {
            float best = float.MaxValue;
            foreach (KeyValuePair<Transform, int> s in senders)
                if (s.Value != Arm) best = Mathf.Min(best, (s.Key.position - p).magnitude);
            return best;
        }

        static float Bits(int value) { return BitConverter.Int32BitsToSingle(value); }
    }
}
#endif
