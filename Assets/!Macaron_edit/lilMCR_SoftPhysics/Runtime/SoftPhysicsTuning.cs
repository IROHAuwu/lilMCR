using System;
using System.Text;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    public enum SoftQuality
    {
        Low = 0,        // tuned main bones only
        Medium = 1,     // + squash and stretch
        High = 2,       // + shape that follows gravity
        Ultra = 3,      // + own arms push
        Auto = 4,       // highest level that costs the avatar no VRChat rank below "Medium"
    }

    /// <summary>In-game expression menu.</summary>
    public enum SoftMenu
    {
        None = 0,
        Switches = 1,       // motion on/off, shape on/off: 2 synced bits
        Strength = 2,       // motion on/off, shape strength: 9 synced bits
    }

    public enum SoftFeel
    {
        Natural = 0,
        Firm = 1,
        Supported = 2,
        Heavy = 3,
        Cloud = 4,
        Jelly = 5,
        Anime = 6,
        Extreme = 7,
    }

    /// <summary>User sliders. 1 = the feel as designed, 0 to 2 allowed.</summary>
    [Serializable]
    public struct SoftSliders
    {
        public float bounce;
        public float squash;
        public float aftershock;
        public float sideways;
        public float flow;
        public float support;
        public float swing;
        public float flatten;       // how flat gravity presses them on the back
        public float lengthen;      // how long gravity pulls them, face down and on the side
        public float spread;        // how far they slide apart along the ribs, on the back
        public float arms;          // thickness of the arms that push them, 1 = as measured on the avatar, 0 = off
        public float dent;          // how deep hands and arms sink in before they push
        public float meet;          // how far the two sides press each other flat

        public static SoftSliders Default()
        {
            return new SoftSliders { bounce = 1f, squash = 1f, aftershock = 1f, sideways = 1f, flow = 1f, support = 1f, swing = 1f, flatten = 1f, lengthen = 1f, spread = 1f, arms = 1f, dent = 1f, meet = 1f };
        }

        public SoftSliders Clamped()
        {
            return new SoftSliders
            {
                bounce = Fix(bounce), squash = Fix(squash), aftershock = Fix(aftershock), sideways = Fix(sideways),
                flow = Fix(flow), support = Fix(support), swing = Fix(swing),
                flatten = Fix(flatten), lengthen = Fix(lengthen), spread = Fix(spread), arms = Fix(arms), dent = Fix(dent), meet = Fix(meet),
            };
        }

        static float Fix(float v)
        {
            return float.IsNaN(v) || float.IsInfinity(v) ? 1f : Mathf.Clamp(v, 0f, 2f);
        }
    }

    /// <summary>How the dents of skinPress look. The first values are those of Skin Press itself.</summary>
    [Serializable]
    public struct SoftPressLook
    {
        public float softness;              // of the edge, 1 = as wide as fits the breast
        public float bulge;                 // skin that rises around the dent, 0 to 0.5
        public float relief;                // light and shade of the dent's shape, 0 to 2
        public float blush, crease, shadow; // strengths, 0 to 1
        public Color blushColor, creaseColor, shadowColor;
        public float shadowRange;           // 0.5 to 3
        public float shadowSoftness;        // 0.3 to 2.5

        public static SoftPressLook Default()
        {
            return new SoftPressLook
            {
                softness = 1f, bulge = 0.3f, relief = 0.55f,
                blush = 0.22f, crease = 0.5f, shadow = 0.35f,
                blushColor = new Color(0.96f, 0.56f, 0.56f), creaseColor = new Color(0.76f, 0.58f, 0.58f), shadowColor = new Color(0.68f, 0.56f, 0.58f),
                shadowRange = 1.35f, shadowSoftness = 1.2f,
            };
        }

        public SoftPressLook Clamped()
        {
            SoftPressLook d = Default(), l = this;
            l.softness = Fix(softness, d.softness, 0.25f, 2f);
            l.bulge = Fix(bulge, d.bulge, 0f, 0.5f);
            l.relief = Fix(relief, d.relief, 0f, 2f);
            l.blush = Fix(blush, d.blush, 0f, 1f);
            l.crease = Fix(crease, d.crease, 0f, 1f);
            l.shadow = Fix(shadow, d.shadow, 0f, 1f);
            l.shadowRange = Fix(shadowRange, d.shadowRange, 0.5f, 3f);
            l.shadowSoftness = Fix(shadowSoftness, d.shadowSoftness, 0.3f, 2.5f);
            return l;
        }

        static float Fix(float v, float usual, float least, float most)
        {
            return float.IsNaN(v) || float.IsInfinity(v) ? usual : Mathf.Clamp(v, least, most);
        }
    }

    /// <summary>Values handed to the PhysBones and to the shape generator.</summary>
    public struct SoftTuning
    {
        public float pull;
        public float spring;
        public float immobile;
        public float gravity;
        public float pitch;         // degrees up and down that no swing reaches
        public float yaw;           // the same sideways
        public float squash;        // maximum length change of the bone
        public float stretchMotion;
        public float flow;          // how far they move with gravity towards the head
        public float side;          // how far they are pulled lying on the side
        public float flatten;       // share of the depth lost lying on the back
        public float lengthen;      // share of the depth gained hanging face down
        public float spread;        // lying on the back: turn outward, 1 = as designed
        public float arms;          // see SoftSliders
        public float dent;
        public float meet;

        // Highest values Resolve can return.
        public const float MostFlow = 2.7f, MostSide = 2.7f, MostFlatten = 0.5f, MostLengthen = 0.6f, MostSquash = 0.6f, MostSpread = 2.7f, MostSwing = 75f;

        // Pull and spring come from step responses measured in Play Mode with SDK 3.10.7 (20 degree step, Simplified):
        // the half period fixes pull, the first overshoot fixes spring. Gravity turns the bone by about atan(gravity) once
        // the chest lies flat.
        static readonly SoftTuning[] Feels =
        {
            Make(0.35f, 0.75f, 0.25f, 0.30f, 36f, 0.18f, 0.40f, 1.00f),  // Natural
            Make(0.60f, 0.50f, 0.40f, 0.14f, 22f, 0.10f, 0.25f, 0.60f),  // Firm
            Make(0.50f, 0.60f, 0.40f, 0.12f, 22f, 0.10f, 0.25f, 0.50f),  // Supported
            Make(0.20f, 0.80f, 0.20f, 0.42f, 40f, 0.22f, 0.45f, 1.25f),  // Heavy
            Make(0.14f, 0.70f, 0.20f, 0.30f, 38f, 0.25f, 0.45f, 1.10f),  // Cloud
            Make(0.30f, 0.88f, 0.10f, 0.30f, 43f, 0.28f, 0.60f, 1.15f),  // Jelly
            Make(0.24f, 0.87f, 0.05f, 0.25f, 48f, 0.28f, 0.65f, 1.05f),  // Anime
            Make(0.16f, 0.90f, 0.00f, 0.36f, 58f, 0.35f, 0.80f, 1.35f),  // Extreme
        };

        static SoftTuning Make(float pull, float spring, float immobile, float gravity, float swing, float squash, float motion, float flow)
        {
            return new SoftTuning
            {
                pull = pull, spring = spring, immobile = immobile, gravity = gravity, pitch = swing, yaw = swing,
                squash = squash, stretchMotion = motion, flow = flow,
            };
        }

        public static int FeelCount { get { return Feels.Length; } }

        public static SoftTuning Resolve(SoftFeel feel, SoftSliders user)
        {
            SoftTuning t = Feels[Mathf.Clamp((int)feel, 0, Feels.Length - 1)];
            SoftSliders s = user.Clamped();
            t.pull = Mathf.Clamp(t.pull * Mathf.Pow(2f, (1f - s.bounce) * 0.8f + (s.support - 1f) * 0.5f), 0.06f, 0.9f);
            t.spring = Mathf.Clamp(1f - (1f - t.spring) * Mathf.Pow(2f, (1f - s.aftershock) * 1.2f), 0f, 0.94f);
            t.immobile = Mathf.Clamp01(t.immobile + (s.support - 1f) * 0.2f);
            t.gravity = Mathf.Clamp01(t.gravity * (2f - s.support) * s.flow);
            t.pitch = Mathf.Clamp(t.pitch * s.swing, 0f, MostSwing);
            t.yaw = Mathf.Clamp(t.yaw * s.swing * s.sideways, 0f, MostSwing);
            t.squash = Mathf.Clamp(t.squash * s.squash, 0f, MostSquash);
            t.stretchMotion = Mathf.Clamp01(t.stretchMotion * s.squash);
            // Softer feels give way further. 100% is about an eighth flatter on the back, where most of the weight goes to the
            // sides, and a quarter longer face down.
            t.flatten = Mathf.Min((0.12f * s.flatten + 0.12f * Mathf.Max(0f, s.flatten - 1f)) * t.flow, MostFlatten);
            t.lengthen = Mathf.Min(0.28f * t.flow * s.lengthen, MostLengthen);
            t.side = Mathf.Min(0.5f * t.flow * (s.flow + s.lengthen), MostSide);
            t.spread = Mathf.Min(t.flow * s.spread, MostSpread);
            t.flow = Mathf.Min(t.flow * s.flow, MostFlow);
            t.arms = s.arms;
            t.dent = s.dent;
            t.meet = s.meet;
            return t;
        }
    }

    /// <summary>Settings as one line of text that can be pasted into another avatar. Holds no scene references.</summary>
    public static class SoftShareCode
    {
        const string Prefix = "MCRSP1:";

        [Serializable]
        sealed class Payload
        {
            public int version = 1;
            public int quality;
            public int feel;
            public SoftSliders sliders = SoftSliders.Default();     // codes from before a slider existed keep its default
            public SoftPressLook look = SoftPressLook.Default();
        }

        public static string Encode(MacaronSoftPhysics c)
        {
            var p = new Payload { quality = (int)c.quality, feel = (int)c.feel, sliders = c.sliders.Clamped(), look = c.look.Clamped() };
            return Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonUtility.ToJson(p)));
        }

        public static bool TryDecode(string text, out SoftQuality quality, out SoftFeel feel, out SoftSliders sliders)
        {
            return TryDecode(text, out quality, out feel, out sliders, out _);
        }

        public static bool TryDecode(string text, out SoftQuality quality, out SoftFeel feel, out SoftSliders sliders, out SoftPressLook look)
        {
            look = SoftPressLook.Default();
            quality = SoftQuality.Ultra;
            feel = SoftFeel.Natural;
            sliders = SoftSliders.Default();
            if (string.IsNullOrEmpty(text)) return false;
            text = text.Trim();
            if (!text.StartsWith(Prefix, StringComparison.Ordinal) || text.Length > 4096) return false;
            try
            {
                var p = JsonUtility.FromJson<Payload>(Encoding.UTF8.GetString(Convert.FromBase64String(text.Substring(Prefix.Length))));
                if (p == null || p.version != 1 || !Enum.IsDefined(typeof(SoftQuality), p.quality) || !Enum.IsDefined(typeof(SoftFeel), p.feel))
                    return false;
                quality = (SoftQuality)p.quality;
                feel = (SoftFeel)p.feel;
                sliders = p.sliders.Clamped();
                look = p.look.Clamped();
                return true;
            }
            catch (FormatException) { return false; }
            catch (ArgumentException) { return false; }
        }
    }
}
