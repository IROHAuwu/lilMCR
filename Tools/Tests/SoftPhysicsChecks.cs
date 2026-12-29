// Copy into Assets/Editor of a disposable Unity project with LilMCR, VRCSDK, NDMF and MA.
// Run Unity -batchmode -nographics -projectPath <copy> -executeMethod SoftPhysicsChecks.Run -logFile <path>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using lilMCR.SoftPhysics;
using liltoon_MCR.Indent;
using nadena.dev.ndmf;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using Object = UnityEngine.Object;

public static class SoftPhysicsChecks
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly Assembly Code = Assembly.Load("lilMCR.SoftPhysics.Editor");
    static readonly Type PlanType = Code.GetType("lilMCR.SoftPhysics.SoftPlan", true);
    static readonly Type FieldType = Code.GetType("lilMCR.SoftPhysics.SoftField", true);
    static readonly Type CostType = Code.GetType("lilMCR.SoftPhysics.SoftCost", true);
    static readonly Type SideType = Code.GetType("lilMCR.SoftPhysics.SoftSide", true);
    static readonly Type ShapeType = Code.GetType("lilMCR.SoftPhysics.SoftShape", true);
    static int passed;

    static void Check(string label, bool ok)
    {
        if (!ok) throw new Exception("MCR FAIL " + label);
        passed++;
    }

    static object Get(object o, string name) { return o.GetType().GetField(name, Any).GetValue(o); }

    [MenuItem("Tools/lilMCR Tests/Soft Physics")]
    public static void RunFromMenu() { Run(false); }

    public static void Run() { Run(true); }

    static void Run(bool exit)
    {
        int failed = 0;
        passed = 0;
        // Fixtures live in their own scene, so the scene that is open is not marked as changed.
        Scene before = SceneManager.GetActiveScene();
        Scene own = exit ? before : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        if (!exit) SceneManager.SetActiveScene(own);
        // Until a variant is compiled Unity draws a stand-in, which is not what the tests read back.
        bool async = ShaderUtil.allowAsyncCompilation;
        ShaderUtil.allowAsyncCompilation = false;
        foreach (Action test in new Action[] { Tuning, ShareCode, FieldIsOneToOne, SlidesAroundTheRibs, SensorIsMonotonic, BuildKeepsLayers, ArmsFitTheAvatar, CollidersOfTheAvatar, AutoKeepsTheRank, AutoKeepsEveryRank, CostIsWhatTheSdkCounts, ChainsNextToEachOther, SharedPhysBoneIsSplit, SwitchedOffPhysBonesAreWoken, MixedChainIsLeftAlone, OtherRigs, SideParameters, MotionSwitchOfOneObject, MenuGoesWithTheRig, SliderExtremes,
            ZonesKeepRestAndLayers, FullVerticesSwitchZonesOff, FlatBoneSwitchesZonesOff, MenuParameters, MenuReachesToggledBones, SkinPressMaterials, PlainMaterials, LayersUnderPutAwayClothes, PressLook, SkinPressSwitchedPerMesh, HiddenSkinKeepsItsSize, SimulatorSettles, SpreadsOnTheBack, PreviewLeavesTheSceneAlone, MouseTurnsTheBody,
            NoShapeGoesBelowZero, ParametersOfTheAvatar, MenuOnlyWithShapes, ClosedPreviewStaysClosed, ClosedPreviewLeavesNothing, PreviewKeepsRunning, OddMeshesAndScales, BothSidesMeet, HeldSideStays, AnimationsPlay, WalkAndRunAreReal, NoCostWithoutTheComponent,
            SmallTrianglesHaveNormals, DepthOfLayersIsEven, ValleyIsFound, ClothesFollowTheSkin, PressedSkinStaysWhole, CoveredSkinStepsBack, ClothesComeOffInGame, ManyClothesComeOff, SettingsShowAtOnce, RingsTurnOneAxis })
        {
            try { test(); }
            catch (Exception e)
            {
                failed++;
                Debug.LogError($"MCR FAIL {test.Method.Name}: {(e is TargetInvocationException t ? t.InnerException : e)}");
            }
        }
        ShaderUtil.allowAsyncCompilation = async;
        if (!exit)
        {
            SceneManager.SetActiveScene(before);
            EditorSceneManager.CloseScene(own, true);
        }
        Debug.Log($"MCR RESULT passed={passed} failed={failed}");
        if (exit) EditorApplication.Exit(failed == 0 ? 0 : 1);
    }

    // ------------------------------------------------------------------ values

    static object[] Others(SoftTuning t) { return typeof(SoftTuning).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.Name != "spread").Select(f => f.GetValue(t)).ToArray(); }

    static void Tuning()
    {
        SoftSliders one = SoftSliders.Default();
        for (int f = 0; f < SoftTuning.FeelCount; f++)
        {
            SoftTuning Of(Func<SoftSliders, SoftSliders> edit) { return SoftTuning.Resolve((SoftFeel)f, edit(one)); }
            SoftTuning low = Of(s => { s.bounce = 0f; return s; }), high = Of(s => { s.bounce = 2f; return s; });
            Check("bounce lowers pull", low.pull > high.pull);
            Check("aftershock raises spring", Of(s => { s.aftershock = 0f; return s; }).spring < Of(s => { s.aftershock = 2f; return s; }).spring);
            Check("support steadies", Of(s => { s.support = 2f; return s; }).pull > Of(s => { s.support = 0f; return s; }).pull);
            Check("squash off", Of(s => { s.squash = 0f; return s; }).squash == 0f);
            Check("flow off", Of(s => { s.flow = 0f; return s; }).flow == 0f);
            Check("flatten and lengthen on their own", Of(s => { s.flatten = 0f; return s; }).flatten == 0f && Of(s => { s.flatten = 0f; return s; }).lengthen > 0f
                && Of(s => { s.lengthen = 0f; return s; }).lengthen == 0f && Of(s => { s.flow = 0f; return s; }).flatten > 0f);
            SoftTuning most = Of(s => { s.flow = s.flatten = s.lengthen = s.squash = 2f; return s; });
            Check("inside the preview's range", most.flow <= SoftTuning.MostFlow && most.flatten <= SoftTuning.MostFlatten && most.lengthen <= SoftTuning.MostLengthen && most.squash <= SoftTuning.MostSquash);
            Check("spread on its own", Of(s => { s.spread = 0f; return s; }).spread == 0f && Of(s => { s.spread = 0f; return s; }).flow > 0f && Of(s => { s.flow = 0f; return s; }).spread > 0f
                && Of(s => s).spread > 0f && Of(s => { s.spread = 2f; return s; }).spread <= SoftTuning.MostSpread);
            Check("the offset on the back leaves the rest alone", Enumerable.SequenceEqual(Others(Of(s => { s.spread = 0f; return s; })), Others(Of(s => { s.spread = 2f; return s; }))));
            Check("swinging sideways leaves the offset alone", Of(s => { s.sideways = 0f; return s; }).spread == Of(s => { s.sideways = 2f; return s; }).spread);
            Check("mutual press", Of(s => { s.meet = 0f; return s; }).meet == 0f && Of(s => s).meet == 1f && Of(s => { s.meet = 2f; return s; }).meet == 2f);
            Check("swing off", Of(s => { s.swing = 0f; return s; }).pitch == 0f);
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, -5f, 500f })
            {
                SoftTuning t = Of(s => { s.bounce = s.squash = s.aftershock = s.sideways = s.flow = s.support = s.swing = s.flatten = s.lengthen = s.spread = s.meet = bad; return s; });
                Check("finite", new[] { t.pull, t.spring, t.immobile, t.gravity, t.pitch, t.yaw, t.squash, t.stretchMotion, t.flow, t.flatten, t.lengthen, t.spread, t.meet }.All(v => !float.IsNaN(v) && !float.IsInfinity(v) && v >= 0f));
                Check("in PhysBone range", t.pull <= 1f && t.spring <= 1f && t.immobile <= 1f && t.gravity <= 1f && t.stretchMotion <= 1f);
            }
        }
    }

    static void ShareCode()
    {
        var go = new GameObject("code");
        try
        {
            var c = go.AddComponent<MacaronSoftPhysics>();
            c.quality = SoftQuality.High;
            c.feel = SoftFeel.Jelly;
            c.sliders.flow = 1.37f;
            c.sliders.lengthen = 0.4f;
            c.sliders.spread = 0.7f;
            c.sliders.meet = 1.6f;
            c.look.shadow = 0.8f;
            c.look.blushColor = new Color(0.2f, 0.4f, 0.6f);
            Check("round trip", SoftShareCode.TryDecode(" " + SoftShareCode.Encode(c) + "\n", out SoftQuality q, out SoftFeel f, out SoftSliders s, out SoftPressLook look)
                && q == c.quality && f == c.feel && Mathf.Approximately(s.flow, 1.37f) && Mathf.Approximately(s.lengthen, 0.4f) && Mathf.Approximately(s.spread, 0.7f)
                && Mathf.Approximately(s.meet, 1.6f) && look.Equals(c.look));
            // A code made before the gravity sliders existed.
            string old = "MCRSP1:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                "{\"version\":1,\"quality\":2,\"feel\":5,\"sliders\":{\"bounce\":0.5,\"squash\":1,\"aftershock\":1,\"sideways\":1,\"flow\":1,\"support\":1,\"swing\":1}}"));
            Check("old code", SoftShareCode.TryDecode(old, out _, out _, out s, out look) && s.bounce == 0.5f && s.flatten == 1f && s.lengthen == 1f && s.spread == 1f && s.meet == 1f && look.Equals(SoftPressLook.Default()));
            c.look.shadow = float.NaN;
            c.look.bulge = 50f;
            Check("look is kept in range", c.look.Clamped().shadow == SoftPressLook.Default().shadow && c.look.Clamped().bulge == 0.5f);
            foreach (string bad in new[] { null, "", "hello", "MCRSP1:", "MCRSP1:%%%", "MCRSP1:" + Convert.ToBase64String(new byte[] { 1, 2, 3 }), "MCRSP2:e30=" })
                Check("rejects " + bad, !SoftShareCode.TryDecode(bad, out _, out _, out _));
        }
        finally { Object.DestroyImmediate(go); }
    }

    // ------------------------------------------------------------------ field

    static object Side(Vector3 center, float radius, float depth, float sign)
    {
        object s = Activator.CreateInstance(SideType);
        SideType.GetField("center").SetValue(s, center);
        SideType.GetField("radius").SetValue(s, radius);
        SideType.GetField("wall").SetValue(s, center.z - 0.5f * depth);
        SideType.GetField("depth").SetValue(s, depth);
        SideType.GetField("sign").SetValue(s, sign);
        return s;
    }

    // A torso for the tests, metres.
    static readonly Type TorsoType = Code.GetType("lilMCR.SoftPhysics.SoftTorso", true);
    const float Wide = 0.13f, Deep = 0.09f;

    static object Field(object left, object right, float flow, float flatten, float lengthen, float squash, float slide = 0f, float wall = 0f)
    {
        Type type = Code.GetType("lilMCR.SoftPhysics.SoftAmounts", true);
        object a = Activator.CreateInstance(type);
        foreach (var (name, v) in new[] { ("side", flow), ("flow", flow), ("flatten", flatten), ("lengthen", lengthen), ("squash", squash), ("slide", slide) }) type.GetField(name).SetValue(a, v);
        object ribs = Activator.CreateInstance(TorsoType);
        if (slide > 0f) foreach (var (name, v) in new[] { ("middle", wall - Deep), ("wide", Wide), ("deep", Deep) }) TorsoType.GetField(name).SetValue(ribs, v);
        return Activator.CreateInstance(FieldType, left, right, ribs, a);
    }

    static float Amount(object field, int shape) { return (float)FieldType.GetMethod("Amount").Invoke(field, new object[] { Enum.ToObject(ShapeType, shape) }); }

    static Func<int, Vector3, Vector3> Evaluator(object field)
    {
        MethodInfo eval = FieldType.GetMethod("Eval", Any);
        return (shape, p) => (Vector3)eval.Invoke(field, new object[] { Enum.ToObject(ShapeType, shape), p });
    }

    static float Weight(float along) { return (float)FieldType.GetMethod("Weight").Invoke(null, new object[] { along }); }

    static Vector3 Mix(Func<int, Vector3, Vector3> eval, Vector3 g, float squashL, float squashR, Vector3 p)
    {
        Vector3 d = Weight(Mathf.Abs(g.x)) * eval(g.x < 0f ? 0 : 1, p) + Weight(Mathf.Abs(g.z)) * eval(g.z < 0f ? 2 : 3, p) + Weight(g.y) * eval(4, p) + Weight(-g.z) * eval(9, p);
        d += Mathf.Abs(squashL) * eval(squashL > 0f ? 5 : 7, p);
        return d + Mathf.Abs(squashR) * eval(squashR > 0f ? 6 : 8, p);
    }

    static void FieldIsOneToOne()
    {
        var random = new System.Random(20261222);
        float R(float a, float b) { return a + (b - a) * (float)random.NextDouble(); }
        // Flat, average, large and nearly touching pairs at the strongest settings.
        foreach (var (x, radius, depth) in new[] { (0.045f, 0.045f, 0.022f), (0.05f, 0.05f, 0.06f), (0.09f, 0.10f, 0.14f), (0.03f, 0.05f, 0.05f) })
        {
            object l = Side(new Vector3(-x, 0, 0.05f), radius, depth, -1f), r = Side(new Vector3(x, 0, 0.05f), radius, depth, 1f);
            object normal = Field(l, r, 1f, 0.36f, 0.26f, 0.18f);
            Check($"natural keeps {Amount(normal, 2):F3} {Amount(normal, 3):F3}", Amount(normal, 2) > 0.27f && Amount(normal, 3) > 0.19f);
            Vector3 tip = Evaluator(normal)(2, new Vector3(x, 0, 0.05f + 0.5f * depth));
            Check($"flattens by the amount shown: {tip.z / depth:F3}", Mathf.Abs(tip.z / depth + Amount(normal, 2)) < 0.05f);
            object flat = Field(l, r, 1f, 0.7f, 0.26f, 0.18f);
            Check($"a flatter back leaves the rest: {Amount(flat, 2):F3} {Amount(flat, 3):F3} {Amount(flat, 0):F3}", Amount(flat, 2) > 0.28f && Amount(flat, 3) > 0.15f && Amount(flat, 0) > 0.6f);
            object field = Field(l, r, 2.7f, 0.7f, 0.6f, 0.6f, 2.7f, 0.05f - 0.5f * depth);
            Check("strong settings are reduced", (float)FieldType.GetProperty("Limiter").GetValue(field) < 1f);
            Func<int, Vector3, Vector3> eval = Evaluator(field);
            for (int i = 0; i < 6000; i++)
            {
                // The last third is about the sides of the body on the back.
                var g = i < 4000 ? new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)).normalized : new Vector3(R(-0.3f, 0.3f), R(-0.3f, 0.3f), -1f).normalized;
                float a = R(-1, 1), b = R(-1, 1);
                var p = new Vector3(R(-2, 2) * radius, R(-1.7f, 1.7f) * radius, 0.05f + R(-0.6f, 0.9f) * depth);
                if (i >= 4000)
                {
                    float around = R(-2.3f, 2.3f), ring = 1f + R(-0.2f, 1f) * depth / Deep;
                    p = new Vector3(Wide * ring * Mathf.Sin(around), p.y, 0.05f - 0.5f * depth - Deep + Deep * ring * Mathf.Cos(around));
                }
                Vector3 q = p + new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)).normalized * radius * Mathf.Pow(10f, R(-3f, 0f));
                // Monotone, so nothing folds over and no layer passes another.
                float kept = 1f + Vector3.Dot(Mix(eval, g, a, b, p) - Mix(eval, g, a, b, q), p - q) / (p - q).sqrMagnitude;
                Check($"kept apart {kept:F3}", kept >= 0.15f);
            }
            Check("still far away", Mix(eval, Vector3.right, 1f, 1f, new Vector3(0.6f, 0, 0.1f)) == Vector3.zero);
            Check("still at the back", Mix(eval, Vector3.right, 1f, 1f, new Vector3(x, 0, -0.3f)) == Vector3.zero);
        }
    }

    // On the back the outer skin goes around the ribs: outward and back at the same time, at the same distance from them.
    static void SlidesAroundTheRibs()
    {
        foreach (var (x, radius, depth) in new[] { (0.045f, 0.045f, 0.022f), (0.05f, 0.05f, 0.06f), (0.09f, 0.10f, 0.14f), (0.03f, 0.05f, 0.05f) })
        {
            const float wall = 0.06f;
            object l = Side(new Vector3(-x, 0, wall + 0.5f * depth), radius, depth, -1f), r = Side(new Vector3(x, 0, wall + 0.5f * depth), radius, depth, 1f);
            Func<int, Vector3, Vector3> eval = Evaluator(Field(l, r, 1f, 0.12f, 0.28f, 0.18f, 1f, wall));
            Vector3 On(float around, float ring) { return new Vector3(Wide * ring * Mathf.Sin(around), 0f, wall - Deep + Deep * ring * Mathf.Cos(around)); }
            float Ring(Vector3 p) { return new Vector2(p.x / Wide, (p.z - wall + Deep) / Deep).magnitude; }
            float most = 0f, turned = 0f, last = -1f;
            for (int i = 0; i < 120; i++)
            {
                float around = Mathf.PI * i / 120f;
                Vector3 p = On(around, 1.1f), d = eval(9, p), other = eval(9, new Vector3(-p.x, p.y, p.z));
                Check($"both sides alike {d.x:F5} {other.x:F5}", Mathf.Abs(d.x + other.x) < 1e-5f && Mathf.Abs(d.z - other.z) < 1e-5f);
                Check("nothing up or down", d.y == 0f);
                Check($"stays on the ribs {Ring(p + d):F3}", Mathf.Abs(Ring(p + d) - 1.1f) < 0.05f);
                if (around > 2.05f) Check("the back stays", d == Vector3.zero);
                if (d.magnitude > most) { most = d.magnitude; turned = around; }
                float now = Mathf.Atan2((p + d).x / Wide, ((p + d).z - wall + Deep) / Deep);
                Check($"in the same order {last:F3} {now:F3}", now > last);
                last = now;
            }
            Check("the middle stays", eval(9, On(0f, 1.1f)) == Vector3.zero);
            Check($"goes a visible way {1000f * most:F1} mm at {turned:F2}", most > 0.1f * x && most < 0.4f * x && turned > 0.3f && turned < 1.6f);
            Vector3 side = On(turned + 0.25f, 1.1f), moved = eval(9, side);
            Check($"behind the front of the ribs too, outward and back {moved * 1000f}", side.z < wall && moved.x > 0f && moved.z < -0.1f * moved.x);
            Func<int, Vector3, Vector3> half = Evaluator(Field(l, r, 1f, 0.12f, 0.28f, 0.18f, 0.5f, wall));
            Check("in proportion", (2f * half(9, side) - moved).magnitude < 1e-5f);
            Vector3 front = new Vector3(x, 0f, wall + 0.8f * depth);
            Check("the other shapes hardly change", Enumerable.Range(0, 9).All(k => (half(k, front) - eval(k, front)).magnitude <= 0.02f * eval(k, front).magnitude));
        }
    }

    static void SensorIsMonotonic()
    {
        MethodInfo proximity = Code.GetType("lilMCR.SoftPhysics.SoftSensor", true).GetMethod("Proximity", Any);
        float last = 0f;
        for (int i = 0; i <= 200; i++)
        {
            float p = (float)proximity.Invoke(null, new object[] { -1f + 0.01f * i });
            Check("rising", p > last && p < 1f);
            last = p;
        }
    }

    // ------------------------------------------------------------------ avatar

    sealed class Fixture : IDisposable
    {
        public GameObject root;
        public Transform chest, left, right;
        public SkinnedMeshRenderer body, cloth;
        public MacaronSoftPhysics settings;
        readonly List<Object> owned = new List<Object>();

        public Fixture(bool physBones = false)
        {
            root = new GameObject("SoftFixture");
            root.transform.SetPositionAndRotation(new Vector3(3, 0, 1), Quaternion.Euler(0, 35, 0));
            Rig();
            left = Bone(chest, "Breast_L", new Vector3(-0.05f, 0.05f, 0.04f), new Vector3(8, 10, 40));
            right = Bone(chest, "Breast_R", new Vector3(0.05f, 0.05f, 0.04f), new Vector3(8, -10, -25));
            body = Patch("Body", 41, 0f, 1f);
            cloth = Patch("Shirt", 24, 0.004f, 0.7f);
            root.AddComponent<VRCAvatarDescriptor>();
            if (physBones) foreach (Transform t in new[] { left, right }) t.gameObject.AddComponent<VRCPhysBone>().rootTransform = t;
            var go = new GameObject("lilMCR");
            go.transform.SetParent(root.transform, false);
            var own = new GameObject(MacaronSoftPhysics.ObjectName);
            own.transform.SetParent(go.transform, false);
            settings = own.AddComponent<MacaronSoftPhysics>();
            Check("starts at the highest quality", settings.quality == SoftQuality.Ultra);
            settings.feel = SoftFeel.Extreme;
        }

        public T Own<T>(T o) where T : Object { owned.Add(o); return o; }

        static Transform Bone(Transform parent, string name, Vector3 at, Vector3 euler)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = at;
            t.localRotation = Quaternion.Euler(euler);
            Transform end = new GameObject(name + "_end").transform;
            end.SetParent(t, false);
            end.position = t.position + parent.forward * 0.05f;
            return t;
        }

        void Rig()
        {
            var human = new List<HumanBone>();
            Transform Add(Transform parent, string name, float x, float y, float z = 0f)
            {
                human.Add(new HumanBone { boneName = name, humanName = name, limit = new HumanLimit { useDefaultValues = true } });
                Transform t = new GameObject(name).transform;
                t.SetParent(parent, false);
                t.localPosition = new Vector3(x, y, z);
                return t;
            }
            Transform armature = new GameObject("Armature").transform;
            armature.SetParent(root.transform, false);
            Transform hips = Add(armature, "Hips", 0, 1);
            chest = Add(Add(hips, "Spine", 0, 0.15f), "Chest", 0, 0.12f);
            Add(Add(chest, "Neck", 0, 0.22f), "Head", 0, 0.1f);
            foreach (int s in new[] { -1, 1 })
            {
                string side = s < 0 ? "Left" : "Right";
                Transform foot = Add(Add(Add(hips, side + "UpperLeg", 0.09f * s, -0.03f), side + "LowerLeg", 0, -0.45f, 0.02f), side + "Foot", 0, -0.44f, -0.02f);
                Add(foot, side + "Toes", 0, -0.06f, 0.14f);
                Transform arm = Add(chest, side + "UpperArm", 0.18f * s, 0.16f);
                Transform hand = Add(Add(arm, side + "LowerArm", s * 0.29f, 0), side + "Hand", s * 0.24f, 0);
                float z = 0.03f;
                foreach (string finger in new[] { "Index", "Middle", "Ring", "Little" })
                {
                    string name = $"{side} {finger} ";
                    Add(Add(Add(hand, name + "Proximal", 0.08f * s, 0, z), name + "Intermediate", 0.035f * s, 0), name + "Distal", 0.022f * s, 0);
                    z -= 0.02f;
                }
            }
            Avatar avatar = AvatarBuilder.BuildHumanAvatar(root, new HumanDescription
            {
                human = human.ToArray(),
                skeleton = root.GetComponentsInChildren<Transform>().Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray(),
                armStretch = 0.05f, legStretch = 0.05f, upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
            });
            if (!avatar.isValid || !avatar.isHuman) throw new Exception("Invalid fixture");
            owned.Add(avatar);
            root.AddComponent<Animator>().avatar = avatar;
        }

        static float Height(float x, float y)
        {
            float h = 0.06f;
            foreach (int s in new[] { -1, 1 })
            {
                float d = ((x - 0.05f * s) * (x - 0.05f * s) + (y - 0.05f) * (y - 0.05f)) / (0.05f * 0.05f);
                if (d < 1f) h += 0.06f * (1f - d) * (1f - d);
            }
            return h;
        }

        // A front patch of the chest. Clothing is a coarser patch with its own weights, like a real outfit.
        public SkinnedMeshRenderer Patch(string name, int n, float lift, float follow)
        {
            var v = new Vector3[n * n];
            var w = new BoneWeight[n * n];
            var t = new List<int>();
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float x = 0.26f * i / (n - 1) - 0.13f, y = 0.24f * j / (n - 1) - 0.07f, z = Height(x, y);
                    v[j * n + i] = new Vector3(x, y, z + lift);
                    float b = Mathf.Clamp01((z - 0.06f) / 0.03f) * follow;
                    w[j * n + i] = new BoneWeight { boneIndex0 = x < 0f ? 1 : 2, weight0 = b, boneIndex1 = 0, weight1 = 1f - b };
                    if (i == n - 1 || j == n - 1) continue;
                    int a = j * n + i;
                    t.AddRange(new[] { a, a + 1, a + n, a + 1, a + n + 1, a + n });      // seen from the front
                }
            var mesh = new Mesh { name = name + "Mesh", vertices = v, triangles = t.ToArray(), boneWeights = w };
            mesh.uv = v.Select(p => new Vector2(p.x, p.y)).ToArray();
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            var r = go.AddComponent<SkinnedMeshRenderer>();
            r.bones = new[] { chest, left, right };
            mesh.bindposes = r.bones.Select(b => b.worldToLocalMatrix * chest.localToWorldMatrix).ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            r.sharedMesh = mesh;
            r.sharedMaterial = new Material(Shader.Find("Standard"));
            owned.Add(mesh);
            owned.Add(r.sharedMaterial);
            return r;
        }

        /// <summary>Both arms as tapered tubes. The middle lies a little above the bone.</summary>
        public SkinnedMeshRenderer Arms(string name, float r0, float r1, float above)
        {
            var bones = new[] { "LeftUpperArm", "LeftLowerArm", "RightUpperArm", "RightLowerArm" }.Select(n => root.GetComponentsInChildren<Transform>(true).First(t => t.name == n)).ToArray();
            var v = new List<Vector3>();
            var w = new List<BoneWeight>();
            var tris = new List<int>();
            const int round = 12, rings = 9;
            for (int b = 0; b < 4; b++)
            {
                Vector3 to = bones[b].GetChild(0).localPosition;
                int first = v.Count;
                for (int j = 0; j < rings; j++)
                    for (int i = 0; i < round; i++)
                    {
                        float k = j / (rings - 1f), a = 2f * Mathf.PI * i / round, r = Mathf.Lerp(r0, r1, k);
                        v.Add(root.transform.InverseTransformPoint(bones[b].TransformPoint(to * k + new Vector3(0f, above + r * Mathf.Sin(a), r * Mathf.Cos(a)))));
                        w.Add(new BoneWeight { boneIndex0 = b, weight0 = 1f });
                        if (j == rings - 1) continue;
                        int p = first + j * round + i, q = first + j * round + (i + 1) % round;
                        tris.AddRange(new[] { p, q, p + round, q, q + round, p + round });
                    }
            }
            var mesh = new Mesh { name = name + "Mesh", vertices = v.ToArray(), triangles = tris.ToArray(), boneWeights = w.ToArray() };
            mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * root.transform.localToWorldMatrix).ToArray();
            mesh.uv = v.Select(p => new Vector2(p.x, p.y)).ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            var s = go.AddComponent<SkinnedMeshRenderer>();
            s.bones = bones;
            s.sharedMesh = mesh;
            s.sharedMaterial = body.sharedMaterial;
            owned.Add(mesh);
            return s;
        }

        // An FX layer with one clip that switches an object on.
        public void AnimateActive(string path)
        {
            var clip = new AnimationClip { name = "Toggle" };
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"), AnimationCurve.Constant(0f, 1f, 1f));
            Play(clip);
        }

        public void AnimateOff(params string[] paths)
        {
            var clip = new AnimationClip { name = "Toggle" };
            foreach (string path in paths) AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(VRCPhysBone), "m_Enabled"), AnimationCurve.Constant(0f, 1f, 0f));
            Play(clip);
        }

        // An FX layer with one clip that puts a material into the first slot.
        public void AnimateMaterial(string path, Material m)
        {
            var clip = new AnimationClip { name = "Outfit" };
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve(path, typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]"),
                new[] { new ObjectReferenceKeyframe { time = 0f, value = m } });
            Play(clip);
        }

        /// <summary>One FX layer with a state per clip.</summary>
        public void Play(params AnimationClip[] clips)
        {
            var machine = new AnimatorStateMachine { name = "Toggle" };
            // AddState and AddLayer record undo steps, which mark the open scene as changed.
            var states = clips.Select(c => new AnimatorState { name = clips.Length == 1 ? "On" : c.name, motion = c }).ToArray();
            machine.states = states.Select(s => new ChildAnimatorState { state = s }).ToArray();
            machine.defaultState = states[0];
            var controller = new AnimatorController { name = "ToggleFX" };
            controller.layers = new[] { new AnimatorControllerLayer { name = "Toggle", defaultWeight = 1f, stateMachine = machine } };
            var d = root.GetComponent<VRCAvatarDescriptor>();
            d.customizeAnimationLayers = true;
            d.baseAnimationLayers = new[]
            {
                new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.FX, animatorController = controller, isEnabled = true },
            };
            owned.AddRange(clips);
            owned.AddRange(states);
            owned.AddRange(new Object[] { machine, controller });
        }

        public GameObject Build()
        {
            GameObject copy = Object.Instantiate(root);
            copy.name = root.name;
            copies.Add(copy);
            AvatarProcessor.ProcessAvatar(copy);
            return copy;
        }

        readonly List<GameObject> copies = new List<GameObject>();

        public void Dispose()
        {
            foreach (GameObject c in copies) if (c != null) Object.DestroyImmediate(c);
            Object.DestroyImmediate(root);
            foreach (Object o in owned) if (o != null && !EditorUtility.IsPersistent(o)) Object.DestroyImmediate(o);
            AvatarProcessor.CleanTemporaryAssets();
        }
    }

    static object Plan(Fixture f)
    {
        return PlanType.GetMethod("Create", Any).Invoke(null, new object[] { f.root, f.settings, false });
    }

    static Vector3[] Posed(SkinnedMeshRenderer r, Transform space, Vector3 g, float a, float b)
    {
        Mesh m = r.sharedMesh;
        void Set(string shape, float v) { int i = m.GetBlendShapeIndex("MCR_Soft_" + shape); if (i >= 0) r.SetBlendShapeWeight(i, 100f * Mathf.Max(0f, v)); }
        Set("FlowLeft", Weight(-g.x)); Set("FlowRight", Weight(g.x)); Set("FlowBack", Weight(-g.z)); Set("FlowFront", Weight(g.z)); Set("FlowUp", Weight(g.y)); Set("SlideBack", Weight(-g.z));
        Set("SquashLeft", a); Set("StretchLeft", -a); Set("SquashRight", b); Set("StretchRight", -b);
        var baked = new Mesh();
        r.BakeMesh(baked, true);
        Matrix4x4 to = space.worldToLocalMatrix * r.transform.localToWorldMatrix;
        Vector3[] p = baked.vertices.Select(v => to.MultiplyPoint3x4(v)).ToArray();
        Object.DestroyImmediate(baked);
        return p;
    }

    // How far the cloth lies in front of the skin, seen from each point of the skin along its own normal. Straight ahead would
    // not do: strong settings leave the side of a breast hanging over.
    static float Clearance(Vector3[] skin, int[] skinTris, Vector3[] cloth, int[] tris)
    {
        var normals = new Vector3[skin.Length];
        for (int i = 0; i < skinTris.Length; i += 3)
        {
            Vector3 n = Vector3.Cross(skin[skinTris[i + 1]] - skin[skinTris[i]], skin[skinTris[i + 2]] - skin[skinTris[i]]);
            for (int j = 0; j < 3; j++) normals[skinTris[i + j]] += n;
        }
        float least = float.MaxValue;
        for (int v = 0; v < skin.Length; v++)
        {
            Vector3 n = normals[v].normalized;
            float near = float.MaxValue;
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 a = cloth[tris[i]], ab = cloth[tris[i + 1]] - a, ac = cloth[tris[i + 2]] - a, face = Vector3.Cross(ab, ac), p = skin[v] - a;
                if (p.sqrMagnitude > 0.0025f) continue;
                float facing = Vector3.Dot(face, n), t = -Vector3.Dot(p, face) / facing;
                if (!(facing > 0f) || Mathf.Abs(t) >= Mathf.Abs(near)) continue;
                p += t * n;
                float inv = 1f / face.sqrMagnitude, u = Vector3.Dot(Vector3.Cross(p, ac), face) * inv, w = Vector3.Dot(Vector3.Cross(ab, p), face) * inv;
                if (u >= 0f && w >= 0f && u + w <= 1f) near = t;
            }
            least = Mathf.Min(least, near);
        }
        return least;
    }

    static bool Turned(Vector3[] rest, Vector3[] now, int[] tris)
    {
        for (int i = 0; i < tris.Length; i += 3)
        {
            Vector3 a = Vector3.Cross(rest[tris[i + 1]] - rest[tris[i]], rest[tris[i + 2]] - rest[tris[i]]);
            Vector3 b = Vector3.Cross(now[tris[i + 1]] - now[tris[i]], now[tris[i + 2]] - now[tris[i]]);
            if (Vector3.Dot(a, b) <= 0f) return true;
        }
        return false;
    }

    static void BuildKeepsLayers()
    {
        using (var f = new Fixture())
        {
            Mesh source = f.body.sharedMesh;
            int components = f.root.GetComponentsInChildren<Component>(true).Length;
            object plan = Plan(f);
            Check("plan ok: " + Get(plan, "issue"), Get(plan, "issue").ToString() == "None");
            Check("body found", (Object)Get(plan, "body") == f.body);
            Check("sides", (Transform)Get(Get(plan, "left"), "top") == f.left && (Transform)Get(Get(plan, "right"), "top") == f.right);

            GameObject built = f.Build();
            Check("scene avatar unchanged", f.body.sharedMesh == source && source.blendShapeCount == 0 && f.root.GetComponentsInChildren<Component>(true).Length == components);
            Check("component stripped", built.GetComponentsInChildren<MacaronSoftPhysics>(true).Length == 0);
            var bones = built.GetComponentsInChildren<VRCPhysBoneBase>(true);
            Check("PhysBones " + bones.Length, bones.Length == 5);
            Check("cost matches the plan", bones.Length == Cost(Get(plan, "add"))[0]
                && built.GetComponentsInChildren<ContactBase>(true).Length == Cost(Get(plan, "add"))[4]
                && built.GetComponentsInChildren<VRCPhysBoneColliderBase>(true).Length == Cost(Get(plan, "add"))[2]);

            Transform chest = built.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Chest);
            foreach (string side in new[] { "Breast_L", "Breast_R" }) SwingRig(built, side);

            var skins = built.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer body = skins.First(r => r.name == "Body"), cloth = skins.First(r => r.name == "Shirt");
            Check("ten shapes", body.sharedMesh.blendShapeCount == 10 && cloth.sharedMesh.blendShapeCount == 10);
            int[] skinTris = body.sharedMesh.triangles, clothTris = cloth.sharedMesh.triangles;
            Vector3[] rest = Posed(body, chest, Vector3.down, 0, 0), clothRest = Posed(cloth, chest, Vector3.down, 0, 0);
            float before = Clearance(rest, skinTris, clothRest, clothTris);
            Check($"fixture starts clear {before:F5}", before > 0f);
            float moved = 0f, worst = float.MaxValue;
            string pose = "";
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        foreach (var (a, b) in new[] { (0f, 0f), (1f, 1f), (1f, -1f), (-1f, -1f) })
                        {
                            if (x == 0 && y == 0 && z == 0) continue;
                            Vector3 g = new Vector3(x, y, z).normalized;
                            Vector3[] now = Posed(body, chest, g, a, b), shirt = Posed(cloth, chest, g, a, b);
                            for (int i = 0; i < now.Length; i++) moved = Mathf.Max(moved, (now[i] - rest[i]).magnitude);
                            float gap = Clearance(now, skinTris, shirt, clothTris);
                            if (gap < worst) { worst = gap; pose = $"{g} {a} {b}"; }
                            Check("no turned faces " + g, !Turned(rest, now, skinTris) && !Turned(clothRest, shirt, clothTris));
                        }
            Check($"visible movement {moved * 1000f:F1} mm", moved > 0.003f);
            Check($"clothes stay outside {worst * 1000f:F2} mm, {pose}", worst > 0f);
            Debug.Log($"MCR INFO clearance {before * 1000f:F2} -> {worst * 1000f:F2} mm, movement up to {moved * 1000f:F1} mm");

            var fx = built.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
            Check("FX layer", fx != null && fx.layers.Any(l => l.name == "lilMCR Soft Physics"));
            Check("FX parameters", new[] { "MCR_Soft/GX", "MCR_Soft/GY", "MCR_Soft/GZ", "MCR_Soft/L_Squish", "MCR_Soft/R_Stretch" }.All(n => fx.parameters.Any(p => p.name == n)));
        }
    }

    // An animation reaches only the first of several objects with the same path.
    static void AnimatedPathsAreUnique(string label, GameObject built, AnimatorController fx)
    {
        var count = new Dictionary<string, int>();
        foreach (Transform t in built.GetComponentsInChildren<Transform>(true))
        {
            string path = AnimationUtility.CalculateTransformPath(t, built.transform);
            count[path] = count.TryGetValue(path, out int n) ? n + 1 : 1;
        }
        string[] animated = fx.animationClips.SelectMany(c => AnimationUtility.GetCurveBindings(c)).Where(b => b.type != typeof(Animator)).Select(b => b.path).Distinct().ToArray();
        string[] bad = animated.Where(p => !p.StartsWith("__vrc_internal") && (!count.TryGetValue(p, out int n) || n != 1)).ToArray();     // NDMF gives empty clips a curve on nothing
        Check(label + $"{animated.Length} animated paths, not unique: {string.Join(" ", bad)}", animated.Length > 0 && bad.Length == 0);
    }

    static Transform Holder(Transform bone) { return bone.parent.Cast<Transform>().First(t => t.name.StartsWith("MCR_SoftSwing") && (t.position - bone.position).sqrMagnitude < 1e-10f); }

    /// <summary>The PhysBones that move the hidden weight of this bone.</summary>
    static VRCPhysBoneBase[] Swinging(GameObject built, string side)
    {
        Transform bone = built.GetComponentsInChildren<Transform>(true).First(t => t.name == side);
        Transform holder = Holder(bone);
        return built.GetComponentsInChildren<VRCPhysBoneBase>(true).Where(b => b.GetRootTransform().parent == holder || (b.GetRootTransform().parent.name == "Rest" && b.GetRootTransform().parent.parent == holder)).ToArray();
    }

    // No stop anywhere: the PhysBone has no limit, and the bone follows it through one aim constraint with a share of the turn.
    static void SwingRig(GameObject built, string side)
    {
        VRCPhysBoneBase pb = Swinging(built, side).Single();
        Transform bone = built.GetComponentsInChildren<Transform>(true).First(t => t.name == side), weight = pb.GetRootTransform().GetChild(0);
        Check(side + ": no hard stop", pb.limitType == VRCPhysBoneBase.LimitType.None && pb.maxStretch >= 4f && pb.maxSquish == 1f && pb.stretchMotion == 1f);
        var aim = bone.GetComponent<VRCAimConstraint>();
        Check(side + ": aims", aim != null && aim.IsActive && aim.Locked && aim.GlobalWeight > 0.1f && aim.GlobalWeight < 1f && aim.Sources.Count == 1);
        Vector3 front = bone.TransformDirection(aim.AimAxis).normalized, target = aim.Sources[0].SourceTransform.position - bone.position, to = weight.position - bone.position;
        Vector3 up = Vector3.ProjectOnPlane(aim.WorldUpTransform.TransformDirection(aim.WorldUpVector), front);
        Check(side + ": rest pose unchanged", Vector3.Angle(front, target) < 0.05f && Vector3.Angle(front, to) < 0.05f && Vector3.Angle(bone.TransformDirection(aim.UpAxis), up) < 0.05f
            && Quaternion.Angle(Quaternion.Euler(aim.RotationAtRest), bone.localRotation) < 0.05f);
        Check(side + ": rolls with the chest only", aim.WorldUp == VRCConstraintBase.WorldUpType.ObjectRotationUp && aim.WorldUpTransform.parent == bone.parent);
        Check(side + ": small swings keep their size", Mathf.Abs(target.magnitude / to.magnitude - aim.GlobalWeight) < 1e-3f);
        var follow = aim.Sources[0].SourceTransform.parent.GetComponent<VRCPositionConstraint>();
        bool Sideways(VRCPositionConstraint c) { return c != null && c.AffectsPositionX && c.AffectsPositionY && !c.AffectsPositionZ; }
        Check(side + ": running does not count", Sideways(follow));
        // Turned outward on the back there is one more step, which repeats the movement in the frame that turns further.
        if (follow.transform.parent.name == "Ahead")
        {
            Check(side + ": repeats it in its own frame", follow.SolveInLocalSpace && follow.GlobalWeight == 1f);
            follow = follow.Sources[0].SourceTransform.GetComponent<VRCPositionConstraint>();
            Check(side + ": the first step", Sideways(follow) && !follow.SolveInLocalSpace && follow.transform.parent.name == "Rest");
        }
        Check(side + ": follows the weight", follow.Sources[0].SourceTransform == weight);
        Check(side + ": one joint", weight.Cast<Transform>().All(t => pb.ignoreTransforms.Contains(t)));
        // The sides lean on a wall that stands halfway between them, and at rest they do not touch it.
        Transform wall = pb.colliders.Single(c => c != null && c.name == "MCR_SoftMeet").transform;
        Check(side + ": meets a wall", wall.GetComponent<VRCPhysBoneCollider>().shapeType == VRCPhysBoneColliderBase.ShapeType.Plane);
        float ball = pb.radius * Mathf.Abs(weight.parent.lossyScale.x), room = Vector3.Dot(weight.position - wall.position, wall.up) - ball;
        float gap = Vector3.Dot(weight.position - wall.parent.parent.position, wall.up) * 2f;
        Check(side + $": free at rest {1000f * room:F1} mm", room > 0.0005f && room < 0.47f * Mathf.Abs(gap));
        var middle = wall.parent.GetComponent<VRCPositionConstraint>();
        Check(side + ": the wall follows both", middle != null && middle.IsActive && middle.Sources.Count == 2 && middle.AffectsPositionX && !middle.AffectsPositionY && !middle.AffectsPositionZ
            && Enumerable.Range(0, 2).Count(i => middle.Sources[i].SourceTransform == weight) == 1);
    }

    // ------------------------------------------------------------------ arms

    static readonly string[] ArmBones = { "LeftUpperArm", "LeftLowerArm", "RightUpperArm", "RightLowerArm" };

    static VRCPhysBoneCollider ArmCollider(Fixture f, string bone, Vector3 at, float radius, float height)
    {
        var c = f.root.GetComponentsInChildren<Transform>(true).First(t => t.name == bone).gameObject.AddComponent<VRCPhysBoneCollider>();
        c.shapeType = VRCPhysBoneColliderBase.ShapeType.Capsule;
        c.radius = radius;
        c.height = height;
        c.position = at;
        c.rotation = Quaternion.FromToRotation(Vector3.up, Vector3.right);
        return c;
    }

    // Sizes come from the mesh, whatever it is called, wherever the arm lies around its bone and however large the avatar is.
    static void ArmsFitTheAvatar()
    {
        // 0: one mesh for the arms. 1: half size. 2: a loose sleeve over it. 3: arms shrunk under the sleeve. 4: no arm mesh. 5: double size, thin.
        for (int mode = 0; mode < 6; mode++)
            using (var f = new Fixture(true))
            {
                string label = $"arms {mode}: ";
                float r0 = mode == 5 ? 0.02f : 0.045f, r1 = mode == 5 ? 0.015f : 0.03f, expected = 1f;
                if (mode != 4) f.Arms("Arms", mode == 3 ? 0.1f * r0 : r0, mode == 3 ? 0.1f * r1 : r1, 0.008f);
                if (mode == 2) { f.Arms("Sleeve", 2f * r0, 2f * r1, 0.008f); expected = 1.25f; }
                if (mode == 3) f.Arms("Sleeve", r0, r1, 0.008f);
                float scale = mode == 1 ? 0.5f : mode == 5 ? 2f : 1f;
                f.root.transform.localScale = Vector3.one * scale;
                object plan = Plan(f);
                var arms = ((System.Collections.IEnumerable)Get(plan, "arms")).Cast<object>().ToArray();
                Check(label + "four parts", arms.Length == 4);
                for (int i = 0; i < 4; i++)
                {
                    Vector3 from = (Vector3)Get(arms[i], "from"), to = (Vector3)Get(arms[i], "to");
                    float a = (float)Get(arms[i], "fromRadius"), b = (float)Get(arms[i], "toRadius"), length = (to - from).magnitude;
                    if (mode == 4) { Check(label + "usual size", Mathf.Abs(a - b) < 1e-5f && a > 0.03f && a < 0.045f); continue; }
                    float middle = 0.5f * (a + b) / (scale * expected);
                    Check($"{label}{ArmBones[i]} {a * 1000f:F1} to {b * 1000f:F1} mm", Mathf.Abs(middle - 0.5f * (r0 + r1)) < 0.08f * r0 && a > b);
                    Vector3 bone = ((Transform)Get(arms[i], "bone")).position;
                    Check(label + "runs through the arm, not the bone", Mathf.Abs(from.y - bone.y - 0.008f * scale) < 0.002f * scale && Mathf.Abs(to.y - bone.y - 0.008f * scale) < 0.002f * scale);
                    Check(label + "along the arm", length > 0.2f * scale && length < 0.3f * scale);
                }

                GameObject built = f.Build();
                var colliders = built.GetComponentsInChildren<VRCPhysBoneCollider>(true).Where(c => c.name == "MCR_SoftArm").ToArray();
                Check(label + "four colliders", colliders.Length == 4);
                foreach (string side in new[] { "Breast_L", "Breast_R" })
                {
                    VRCPhysBoneBase pb = Swinging(built, side).Single();
                    Check(label + side + " feels both arms", colliders.All(pb.colliders.Contains));
                    float ball = pb.radius * pb.GetRootTransform().lossyScale.x;
                    Check($"{label}{side} is a ball of {ball * 1000f:F1} mm at the front", ball > 0.015f * scale && ball < 0.06f * scale && pb.radiusCurve.Evaluate(0f) == 0f && pb.radiusCurve.Evaluate(1f) == 1f);
                    foreach (VRCPhysBoneCollider c in colliders)
                    {
                        float half = Mathf.Max(0f, 0.5f * c.height - c.radius) * c.transform.lossyScale.x;
                        Vector3 d = Swinging(built, side).Single().GetRootTransform().GetChild(0).position - c.transform.position;
                        float free = (d - c.transform.up * Mathf.Clamp(Vector3.Dot(d, c.transform.up), -half, half)).magnitude - c.radius * c.transform.lossyScale.x - ball;
                        Check($"{label}{side} touches no arm at rest, {free * 1000f:F1} mm", free > 0f);
                    }
                }
                f.settings.sliders.arms = 0f;
                Check(label + "off", f.Build().GetComponentsInChildren<VRCPhysBoneCollider>(true).All(c => c.name != "MCR_SoftArm"));
            }
    }

    // What the avatar brings along: a fitting arm is used as it is, a bad one is replaced, one on the body is left out, others stay.
    static void CollidersOfTheAvatar()
    {
        foreach (SoftQuality q in new[] { SoftQuality.Ultra, SoftQuality.High })
            using (var f = new Fixture(true))
            {
                f.Arms("Arms", 0.045f, 0.03f, 0f);
                VRCPhysBoneCollider good = ArmCollider(f, "LeftLowerArm", new Vector3(-0.12f, 0f, 0f), 0.037f, 0.3f), thick = ArmCollider(f, "RightLowerArm", new Vector3(0.12f, 0f, 0f), 0.09f, 0.3f),
                    hand = ArmCollider(f, "LeftHand", Vector3.zero, 0.02f, 0.1f), body = ArmCollider(f, "Chest", new Vector3(0f, 0.05f, 0.02f), 0.08f, 0.2f), floor = ArmCollider(f, "SoftFixture", Vector3.zero, 0.1f, 0.1f);
                floor.shapeType = VRCPhysBoneColliderBase.ShapeType.Plane;
                floor.rotation = Quaternion.identity;
                var pb = f.left.GetComponent<VRCPhysBone>();
                pb.colliders = new List<VRCPhysBoneColliderBase> { null, good, thick, hand, body, floor };
                f.settings.quality = q;
                object plan = Plan(f);
                GameObject built = f.Build();
                string label = $"colliders {q}: ";
                Check(label + "cost matches the plan", built.GetComponentsInChildren<VRCPhysBoneColliderBase>(true).Length == 5 + Cost(Get(plan, "add"))[2]);
                var used = Swinging(built, "Breast_L").Single().colliders;
                string[] names = used.Select(c => c != null ? c.name : "null").OrderBy(n => n).ToArray();
                string[] want = q == SoftQuality.Ultra ? new[] { "LeftHand", "LeftLowerArm", "MCR_SoftArm", "MCR_SoftArm", "MCR_SoftArm", "MCR_SoftMeet", built.name } : new[] { "LeftHand", "LeftLowerArm", "RightLowerArm", built.name };
                Check(label + string.Join(" ", names), names.SequenceEqual(want.OrderBy(n => n)));
                Check(label + "source untouched", pb.colliders.Count == 6 && f.root.GetComponentsInChildren<VRCPhysBoneColliderBase>(true).Length == 5);
            }
    }

    // Auto never costs a rank, and an avatar that is past a limit already does not lose quality for nothing.
    static void AutoKeepsTheRank()
    {
        MethodInfo fits = CostType.GetMethod("Fits", Any, null, new[] { typeof(int), typeof(int), typeof(int), typeof(int) }, null);
        bool Fits(int now, int add) { return (bool)fits.Invoke(null, new object[] { now, add, 16, 32 }); }
        Check("limits", Fits(10, 6) && !Fits(10, 7) && !Fits(16, 1) && Fits(17, 15) && !Fits(17, 16) && Fits(33, 40) && Fits(16, 0));
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64) return;      // the numbers below are a PC's
        foreach ((int bones, string want) in new[] { (0, "Ultra"), (13, "Ultra"), (14, "Medium"), (20, "Ultra"), (30, "Medium"), (60, "Ultra") })
            using (var f = new Fixture(true))
            {
                for (int i = 0; i < bones; i++)
                {
                    var t = new GameObject("Hair" + i).transform;
                    t.SetParent(f.root.transform, false);
                    t.gameObject.AddComponent<VRCPhysBone>();
                }
                f.settings.quality = SoftQuality.Auto;
                string got = Get(Plan(f), "quality").ToString();
                Check($"auto with {bones} PhysBones: {got}", got == want);
            }
    }

    // PhysBones, their transforms, colliders and collision checks, contacts, constraints and their depth.
    static int[] Cost(object cost) { return new[] { "physBones", "transforms", "colliders", "checks", "contacts", "constraints", "depth" }.Select(n => (int)CostType.GetField(n).GetValue(cost)).ToArray(); }

    static int[] Counted(GameObject avatar) { return Cost(CostType.GetMethod("Of", Any).Invoke(null, new object[] { avatar, null })); }

    // The plan foresees what the SDK counts on the finished avatar, whatever the chest had before.
    static void CostIsWhatTheSdkCounts()
    {
        foreach (SoftQuality q in new[] { SoftQuality.Low, SoftQuality.Medium, SoftQuality.High, SoftQuality.Ultra })
            for (int mode = 0; mode < 12; mode++)
                using (var f = new Fixture(mode > 0 && mode != 3))
                {
                    if (mode == 1 || mode == 5 || mode == 6) f.Arms("Arms", 0.045f, 0.03f, 0f);
                    if (mode == 2)      // a long chain with colliders of its own
                    {
                        foreach (Transform t in new[] { f.left, f.right })
                        {
                            Transform at = t;
                            for (int i = 0; i < 3; i++) { var next = new GameObject("Tip" + i).transform; next.SetParent(at, false); next.localPosition = Vector3.forward * 0.02f; at = next; }
                            t.GetComponent<VRCPhysBone>().colliders = new List<VRCPhysBoneColliderBase> { ArmCollider(f, "LeftHand", Vector3.zero, 0.02f, 0.1f), null };
                        }
                    }
                    if (mode == 3 || mode >= 7)     // one PhysBone for both
                    {
                        Transform parent = new GameObject("Breast").transform;
                        parent.SetParent(f.chest, false);
                        f.left.SetParent(parent, true);
                        f.right.SetParent(parent, true);
                        var one = parent.gameObject.AddComponent<VRCPhysBone>();
                        one.rootTransform = parent;
                        if (mode >= 7)      // next to one a side. Off are: 7, 8 the shared one, 9, 10 the others, 11 the left one
                        {
                            typeof(VRCPhysBoneBase).GetField("ignoreOtherPhysBones")?.SetValue(one, false);
                            one.enabled = mode >= 9;
                            if (mode >= 9) f.left.GetComponent<VRCPhysBone>().enabled = false;
                            if (mode == 9) f.right.GetComponent<VRCPhysBone>().enabled = false;
                            if (mode == 8 || mode == 10) Object.DestroyImmediate(f.right.GetComponent<VRCPhysBone>());
                        }
                    }
                    if (mode == 4) f.settings.sliders.spread = 0f;
                    if (mode == 5 || mode == 6) f.left.GetComponent<VRCPhysBone>().allowCollision = VRCPhysBoneBase.AdvancedBool.False;
                    if (mode == 6) f.right.GetComponent<VRCPhysBone>().allowCollision = VRCPhysBoneBase.AdvancedBool.False;
                    f.settings.quality = q;
                    int[] now = Counted(f.root), want = Cost(Get(Plan(f), "add"));
                    GameObject built = f.Build();
                    int[] got = Counted(built).Zip(now, (a, b) => a - b).ToArray();
                    // Closed to the hands of the players, but not to what is in its own list.
                    if (mode >= 4 && mode <= 6 && q == SoftQuality.Ultra)
                        Check($"arms and the middle for both sides, {mode}", built.GetComponentsInChildren<VRCPhysBone>(true).Count(b => b.colliders != null
                            && b.colliders.Exists(c => c != null && c.name == "MCR_SoftMeet") && b.colliders.Count(c => c != null && c.name != "MCR_SoftMeet") >= 4) == 2);
                    Check($"cost {q} {mode}: planned {string.Join(" ", want)}, counted {string.Join(" ", got)}", want.SequenceEqual(got)
                        // A chain that stays in one piece may branch at its root. Its collision checks are then estimated, never too low.
                        || (mode == 11 && want[3] >= got[3] && want.Where((_, i) => i != 3).SequenceEqual(got.Where((_, i) => i != 3))));
                }
    }

    // Every number that VRChat ranks, just below the end of "Medium": Auto takes what still fits.
    static void AutoKeepsEveryRank()
    {
        int[] medium = Cost(CostType.GetMethod("Limit", Any).Invoke(null, new object[] { VRC.SDKBase.Validation.Performance.PerformanceRating.Medium }));
        foreach ((string what, int room, string want) in new[] { ("transforms", 3, "Ultra"), ("transforms", 1, "Medium"), ("checks", 3, "High"), ("depth", 7, "Medium"), ("nothing", 0, "Ultra") })
            using (var f = new Fixture(true))
            {
                f.Arms("Arms", 0.045f, 0.03f, 0f);
                int[] now = Counted(f.root);
                Transform hair = new GameObject("Hair").transform;
                hair.SetParent(f.root.transform, false);
                if (what == "transforms" || what == "checks")
                {
                    var pb = hair.gameObject.AddComponent<VRCPhysBone>();
                    int index = what == "transforms" ? 1 : 3, bones = what == "transforms" ? medium[1] - room - now[1] : 1 + (medium[3] - room - now[3]) / 5;
                    for (int i = 1; i < bones; i++) { var next = new GameObject("Hair" + i).transform; next.SetParent(hair, false); next.localPosition = Vector3.down * 0.05f; hair = next; }
                    if (what == "checks")
                    {
                        pb.colliders = Enumerable.Repeat((VRCPhysBoneColliderBase)ArmCollider(f, "Head", Vector3.zero, 0.02f, 0.1f), 5).ToList();
                        // The remainder of the division.
                        int left = medium[3] - room - Counted(f.root)[3];
                        if (left > 0) { var one = new GameObject("One").AddComponent<VRCPhysBone>(); one.transform.SetParent(f.root.transform, false); new GameObject("Two").transform.SetParent(one.transform, false); one.colliders = pb.colliders.Take(left).ToList(); }
                    }
                    Check($"auto, {what}: {Counted(f.root)[index]} on the avatar", Counted(f.root)[index] == medium[index] - room);
                }
                if (what == "depth")
                    for (int i = 0; i < medium[6] - room; i++)
                    {
                        var c = new GameObject("C" + i).AddComponent<VRCPositionConstraint>();
                        c.transform.SetParent(hair, false);
                    }
                f.settings.quality = SoftQuality.Auto;
                string got = Get(Plan(f), "quality").ToString();
                int[] after = Counted(f.Build());
                Check($"auto, {what} with {room} left: {got}, {string.Join(" ", after)}", got == want && after.Zip(medium, (a, b) => a <= b).All(x => x));
            }
    }

    // A second PhysBone further down the same side. Both are on: they must not write the same transforms.
    static void ChainsNextToEachOther()
    {
        for (int mode = 0; mode < 3; mode++)        // 1: with parameters of their own, 2: a menu switches them
            using (var f = new Fixture(true))
            {
                var first = f.left.GetComponent<VRCPhysBone>();
                var second = new GameObject("PB_Second").AddComponent<VRCPhysBone>();
                second.transform.SetParent(f.root.transform, false);
                second.rootTransform = f.left;
                if (mode == 1) { first.parameter = "A"; second.parameter = "B"; }
                if (mode == 2)
                {
                    f.AnimateOff("PB_Second", AnimationUtility.CalculateTransformPath(first.transform, f.root.transform));
                }
                Check("both belong to the side", ((System.Collections.IList)Get(Get(Plan(f), "left"), "own")).Count == 2);
                VRCPhysBoneBase[] built = Swinging(f.Build(), "Breast_L");
                Transform[] levers = built.Select(b => b.GetRootTransform()).ToArray();
                Check($"chains {mode}: {string.Join(" ", levers.Select(l => l.name))}", built.Length == 2 && (levers[0] == levers[1]) == (mode == 2) && levers.All(l => l.childCount == 1));
                if (mode == 2) continue;
                VRCPhysBoneBase lead = built.Single(b => b.GetRootTransform().name == "Lever"), twin = built.Single(b => b != lead);
                Check($"chains {mode}: only one can be grabbed", lead.allowGrabbing != VRCPhysBoneBase.AdvancedBool.False && twin.allowGrabbing == VRCPhysBoneBase.AdvancedBool.False);
                Check($"chains {mode}: parameters {lead.parameter} {twin.parameter}", mode == 0 ? lead.parameter == "MCR_Soft/L" && twin.parameter == "" : new[] { lead.parameter, twin.parameter }.OrderBy(n => n).SequenceEqual(new[] { "A", "B" }));
            }
    }

    static Quaternion Inverse(this Quaternion q) { return Quaternion.Inverse(q); }

    static void SharedPhysBoneIsSplit()
    {
        using (var f = new Fixture())
        {
            Transform parent = new GameObject("Breast").transform;
            parent.SetParent(f.chest, false);
            f.left.SetParent(parent, true);
            f.right.SetParent(parent, true);
            var pb = parent.gameObject.AddComponent<VRCPhysBone>();
            pb.rootTransform = parent;
            pb.parameter = "Chest";
            GameObject built = f.Build();
            var bones = new[] { "Breast_L", "Breast_R" }.SelectMany(side => Swinging(built, side)).ToArray();
            Check("two own chains", bones.Length == 2 && bones[0] != bones[1]);
            Check("own parameters", bones.Select(b => b.parameter).OrderBy(n => n).SequenceEqual(new[] { "Chest_L", "Chest_R" }));
            Check("source kept", f.root.GetComponentInChildren<VRCPhysBone>(true) == pb && pb.rootTransform == parent);
        }
    }

    // Some avatars ship with the breast PhysBones off (found on a real one): the shapes worked but nothing swung.
    static void SwitchedOffPhysBonesAreWoken()
    {
        for (int mode = 0; mode < 7; mode++)
            using (var f = new Fixture())
            {
                Transform holder = new GameObject("PB").transform;
                holder.SetParent(f.root.transform, false);
                foreach (Transform t in new[] { f.left, f.right })
                {
                    var go = new GameObject("PB_" + t.name);
                    go.transform.SetParent(holder, false);
                    var pb = go.AddComponent<VRCPhysBone>();
                    pb.rootTransform = t;
                    if (mode == 6)      // two sizes a side: the menu picks
                    {
                        var second = Object.Instantiate(go, holder).GetComponent<VRCPhysBone>();
                        second.name = go.name + "_Big";
                        second.rootTransform = t;
                        second.gameObject.SetActive(false);
                    }
                    if (mode == 1 || mode == 5) pb.enabled = false; else if (mode != 2) go.SetActive(false);
                    if (mode == 3) new GameObject("Other", typeof(AudioSource)).transform.SetParent(go.transform, false);
                }
                if (mode == 2) holder.gameObject.SetActive(false);
                // 4: a menu toggles the object. 5: an animation that always plays holds the checkbox off, as a size menu does.
                if (mode == 4 || mode == 6) f.AnimateActive("PB/PB_Breast_L");
                if (mode == 5) f.AnimateOff("PB/PB_Breast_L");
                GameObject built = f.Build();
                foreach (string side in new[] { "Breast_L", "Breast_R" })
                {
                    var bones = Swinging(built, side);
                    if (mode == 6)
                    {
                        Check($"off {mode} {side}: on={bones.Count(b => b.enabled && b.gameObject.activeInHierarchy)}", bones.Length == 2 && bones.Count(b => b.enabled && b.gameObject.activeInHierarchy) == (side == "Breast_L" ? 0 : 1));
                        continue;
                    }
                    Check($"off {mode} {side}: one chain", bones.Length == 1);
                    bool on = bones[0].enabled && bones[0].gameObject.activeInHierarchy;
                    Check($"off {mode} {side}: on={on}", on);
                    string path = AnimationUtility.CalculateTransformPath(bones[0].transform, built.transform);
                    var fx = built.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
                    Check($"off {mode} {side}: nothing switches it off", fx == null || !fx.animationClips.Any(c => c.name.StartsWith("Toggle") && AnimationUtility.GetCurveBindings(c).Any(b => b.path == path)));
                    Check($"off {mode} {side}: tuned", bones[0].limitType == VRCPhysBoneBase.LimitType.None && bones[0].parameter == "MCR_Soft/" + side.Last());
                }
                if (mode == 3) Check("bystander stays off", built.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Other").All(t => !t.gameObject.activeInHierarchy));
                if (mode == 2) Check("holder stays off", built.transform.Find("PB") == null || !built.transform.Find("PB").gameObject.activeSelf);   // an optimizer may drop it
                Check("source untouched", f.root.GetComponentsInChildren<VRCPhysBoneBase>(true).All(b => !(b.enabled && b.gameObject.activeInHierarchy)));
            }
    }

    static void MixedChainIsLeftAlone()
    {
        using (var f = new Fixture())
        {
            var ribbon = new GameObject("Ribbon").transform;
            ribbon.SetParent(f.chest, false);
            f.chest.gameObject.AddComponent<VRCPhysBone>().rootTransform = f.chest;
            Check("refused", Get(Plan(f), "issue").ToString() == "SharedChain");
            GameObject built = f.Build();
            Check("nothing added", built.GetComponentsInChildren<VRCPhysBoneBase>(true).Length == 1 && built.GetComponentsInChildren<ContactBase>(true).Length == 0
                && built.GetComponentsInChildren<SkinnedMeshRenderer>(true).All(r => r.sharedMesh.blendShapeCount == 0));
        }
    }

    static void OtherRigs()
    {
        // Left and right chosen by someone who faces the avatar.
        using (var f = new Fixture(true))
        {
            f.settings.leftBone = f.right;
            f.settings.rightBone = f.left;
            object plan = Plan(f);
            Check("sides go by the place", Get(Get(plan, "left"), "top") as Transform == f.left && Get(Get(plan, "right"), "top") as Transform == f.right);
            Check("the setting is left alone", f.settings.leftBone == f.right);
        }
        // Something in the middle hangs on one of them.
        foreach (float x in new[] { 0f, 0.005f })
            using (var f = new Fixture(true))
            {
                Transform pendant = new GameObject("Pendant").transform;
                pendant.SetParent(f.left, false);
                pendant.position = f.chest.TransformPoint(x, 0.05f, 0.12f);
                object plan = Plan(f);
                Check($"a pendant at {x} is no other side: {Get(plan, "issue")}", Get(Get(plan, "left"), "top") as Transform == f.left);
            }
        // One bone for both, a little beside the middle.
        using (var f = new Fixture(true))
        {
            Transform both = new GameObject("Breast").transform;
            both.SetParent(f.chest, false);
            both.localPosition = new Vector3(-0.002f, 0.05f, 0f);
            f.left.SetParent(both, true);
            f.right.SetParent(both, true);
            object plan = Plan(f);
            Check("a bone for both is no side", Get(Get(plan, "left"), "top") as Transform == f.left && Get(Get(plan, "right"), "top") as Transform == f.right);
        }
        // What is marked as editor only is gone at upload.
        using (var f = new Fixture(true))
        {
            var mixed = new GameObject("Old") { tag = "EditorOnly" };
            mixed.transform.SetParent(f.root.transform, false);
            mixed.AddComponent<VRCPhysBone>().rootTransform = f.chest;
            Check($"editor only parts do not count: {Get(Plan(f), "issue")}", (bool)PlanType.GetProperty("Ok", Any).GetValue(Plan(f)));
        }
        using (var f = new Fixture(true))
        {
            var folder = f.Own(new GameObject("Avatars") { tag = "EditorOnly" });
            f.root.transform.SetParent(folder.transform, true);
            Check($"a folder above the avatar is no part of it: {Get(Plan(f), "issue")}", (bool)PlanType.GetProperty("Ok", Any).GetValue(Plan(f)));
            f.root.transform.SetParent(null, true);
        }
        // A chain for both that was replaced by one a side and left there, and the other way round.
        foreach (bool shared in new[] { false, true })
            using (var f = new Fixture(true))
            {
                Transform both = new GameObject("Breast").transform;
                both.SetParent(f.chest, false);
                f.left.SetParent(both, true);
                f.right.SetParent(both, true);
                var one = both.gameObject.AddComponent<VRCPhysBone>();
                one.rootTransform = both;
                one.enabled = shared;
                typeof(VRCPhysBoneBase).GetField("ignoreOtherPhysBones")?.SetValue(one, false);     // as made with an older SDK, where it moves the sides as well
                if (shared) foreach (Transform t in new[] { f.left, f.right }) t.GetComponent<VRCPhysBone>().enabled = false;
                GameObject built = f.Build();
                Check($"shared {shared}: one chain a side", new[] { "Breast_L", "Breast_R" }.All(side => Swinging(built, side).Count(b => b.isActiveAndEnabled) == 1));
                string on = string.Join(", ", built.GetComponentsInChildren<VRCPhysBoneBase>().Where(b => b.enabled).Select(b => b.name + ">" + b.GetRootTransform().name));
                Check($"shared {shared}: none for both, {on}", built.GetComponentsInChildren<VRCPhysBoneBase>().All(b => !b.enabled || b.GetRootTransform().name != "Breast"));
            }
        // The one for both brings a collider in the chest along, also with old ones a side that are switched off.
        foreach (bool old in new[] { false, true })
            using (var f = new Fixture(old))
            {
                Transform both = new GameObject("Breast").transform;
                both.SetParent(f.chest, false);
                f.left.SetParent(both, true);
                f.right.SetParent(both, true);
                var wall = f.chest.gameObject.AddComponent<VRCPhysBoneCollider>();
                wall.radius = 0.08f;
                var pb = both.gameObject.AddComponent<VRCPhysBone>();
                pb.rootTransform = both;
                typeof(VRCPhysBoneBase).GetField("ignoreOtherPhysBones")?.SetValue(pb, false);
                if (old) foreach (Transform t in new[] { f.left, f.right }) t.GetComponent<VRCPhysBone>().enabled = false;
                pb.colliders = new List<VRCPhysBoneColliderBase> { wall };
                GameObject built = f.Build();
                var own = built.GetComponentsInChildren<VRCPhysBoneCollider>(true).Where(c => Mathf.Approximately(c.radius, 0.08f)).ToArray();
                Check("a collider in the chest holds neither side", new[] { "Breast_L", "Breast_R" }.All(side => Swinging(built, side).Length > 0 && Swinging(built, side).All(b => !b.colliders.Any(c => own.Contains(c)))));
            }
    }

    // Two chains that report under one name: each side has to show its own press. A name that the avatar uses is left alone.
    static void SideParameters()
    {
        foreach (bool read in new[] { false, true })
            using (var f = new Fixture(true))
            {
                foreach (Transform t in new[] { f.left, f.right }) t.GetComponent<VRCPhysBone>().parameter = "Chest";
                if (read)
                {
                    f.AnimateActive("lilMCR");
                    var fx = (AnimatorController)f.root.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers[0].animatorController;
                    fx.parameters = new[] { new AnimatorControllerParameter { name = "Chest_IsGrabbed", type = AnimatorControllerParameterType.Bool } };
                }
                GameObject built = f.Build();
                string l = Swinging(built, "Breast_L").Single().parameter, r = Swinging(built, "Breast_R").Single().parameter;
                Check($"read {read}: {l} {r}", l == "Chest" && r == (read ? "Chest" : "Chest_R"));
                Check("source kept", f.right.GetComponent<VRCPhysBone>().parameter == "Chest");
            }
    }

    // All PhysBones on one object, hair first, as many avatars have them. An animation reaches only the first one.
    static void MotionSwitchOfOneObject()
    {
        foreach (SoftMenu menu in new[] { SoftMenu.None, SoftMenu.Switches })
            using (var f = new Fixture())
            {
                f.settings.menu = menu;
                var holder = new GameObject("PhysBones");
                holder.transform.SetParent(f.root.transform, false);
                Transform hair = new GameObject("Hair").transform, tip = new GameObject("Hair_end").transform;
                hair.SetParent(f.root.GetComponentsInChildren<Transform>().First(t => t.name == "Head"), false);
                tip.SetParent(hair, false);
                tip.localPosition = 0.1f * Vector3.down;
                foreach (Transform t in new[] { hair, f.left, f.right }) holder.AddComponent<VRCPhysBone>().rootTransform = t;
                GameObject built = f.Build();
                Transform now = built.transform.Find("PhysBones");
                var bones = new[] { "Breast_L", "Breast_R" }.Select(side => Swinging(built, side).Single()).ToArray();
                if (menu == SoftMenu.None)
                {
                    Check("without a menu they stay where they are", bones.All(b => b.transform == now));
                    continue;
                }
                Check("each has its own object below the old one", bones.All(b => b.GetComponents<VRCPhysBoneBase>().Length == 1 && b.transform.parent == now) && bones[0].transform != bones[1].transform);
                var fx = built.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
                AnimatedPathsAreUnique("one object: ", built, fx);
                string[] paths = fx.animationClips.SelectMany(AnimationUtility.GetCurveBindings).Where(b => b.propertyName == "m_Enabled").Select(b => b.path).Distinct().ToArray();
                Check("the switch reaches both: " + string.Join(", ", paths), bones.All(b => paths.Contains(AnimationUtility.CalculateTransformPath(b.transform, built.transform))));
                Check("the hair is left alone", !paths.Contains("PhysBones") && now.GetComponents<VRCPhysBoneBase>().Single().GetRootTransform().name == "Hair");
            }
    }

    // The menu is made before outfits are merged, so whether the rig works out is known later.
    static void MenuGoesWithTheRig()
    {
        using (var f = new Fixture())
        {
            f.settings.menu = SoftMenu.Strength;
            f.left.name = "Bone_A";
            f.right.name = "Bone_B";
            foreach (Transform t in new[] { f.left, f.right }) t.GetChild(0).name = t.name + "_end";
            Check("no bones: " + Get(Plan(f), "issue"), Get(Plan(f), "issue").ToString() == "NoBones");
            // The main pass tells what it planned before it takes the menu out.
            Type plugin = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPhysicsPlugin", true);
            EventInfo built = plugin.GetEvent("Built", Any);
            bool made = false;
            void Look() { made = Resources.FindObjectsOfTypeAll<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters>().Any(x => x.parameters != null && x.parameters.Any(p => p != null && p.name == "MCR_Soft/Motion")); }
            var args = built.EventHandlerType.GetMethod("Invoke").GetParameters().Select(p => System.Linq.Expressions.Expression.Parameter(p.ParameterType)).ToArray();
            Delegate look = System.Linq.Expressions.Expression.Lambda(built.EventHandlerType, System.Linq.Expressions.Expression.Call(System.Linq.Expressions.Expression.Constant((Action)Look), typeof(Action).GetMethod("Invoke")), args).Compile();
            built.GetAddMethod(true).Invoke(null, new object[] { look });
            VRCAvatarDescriptor d;
            try { d = f.Build().GetComponent<VRCAvatarDescriptor>(); }
            finally { built.GetRemoveMethod(true).Invoke(null, new object[] { look }); }
            Check("made before it was known", made);
            Check("no parameters", d.expressionParameters == null || !d.expressionParameters.parameters.Any(p => p.name.StartsWith("MCR_Soft/")));
            Check("no empty menu", d.expressionsMenu == null || d.expressionsMenu.controls.Count == 0);
            Check("no objects", d.GetComponentsInChildren<Transform>(true).All(t => t.name != "MCR_SoftMenu"));
        }
    }

    static void SliderExtremes()
    {
        foreach (float v in new[] { 0f, 2f })
            foreach (SoftQuality q in Enum.GetValues(typeof(SoftQuality)))
                using (var f = new Fixture(true))
                {
                    f.settings.quality = q;
                    f.settings.sliders = new SoftSliders { bounce = v, squash = v, aftershock = v, sideways = v, flow = v, support = v, swing = v, flatten = v, lengthen = v, spread = v, arms = v, dent = v };
                    GameObject built = f.Build();
                    var bones = built.GetComponentsInChildren<VRCPhysBoneBase>(true);
                    bool sensor = q >= SoftQuality.High && v > 0f;
                    Check($"{q} {v}: PhysBones {bones.Length}", bones.Length == (sensor ? 5 : 2));
                    int shapes = q == SoftQuality.Low || v == 0f ? 0 : q == SoftQuality.Medium ? 4 : 10;
                    Check($"{q} {v}: shapes", built.GetComponentsInChildren<SkinnedMeshRenderer>(true).All(r => r.sharedMesh.blendShapeCount == shapes));
                }
    }

    // ------------------------------------------------------------------ zones

    static void ZonesKeepRestAndLayers()
    {
        using (var f = new Fixture())
        {
            f.settings.sliders.squash = f.settings.sliders.flow = 1f;
            object plan = Plan(f);
            Check("zones planned", Get(plan, "zoneSet") != null);
            GameObject built = f.Build();
            Transform chest = built.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Chest);
            Transform sourceChest = f.chest;
            var skins = built.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer body = skins.First(r => r.name == "Body"), cloth = skins.First(r => r.name == "Shirt");
            Vector3[] rest = Posed(body, chest, Vector3.down, 0, 0), clothRest = Posed(cloth, chest, Vector3.down, 0, 0);
            Vector3[] original = Posed(f.body, sourceChest, Vector3.down, 0, 0);
            if (original.Length == rest.Length)
                Check("rest pose unchanged", original.Zip(rest, (a, b) => (a - b).magnitude).Max() < 2e-5f);

            foreach (SkinnedMeshRenderer r in new[] { body, cloth })
            {
                var counts = r.sharedMesh.GetBonesPerVertex();
                var weights = r.sharedMesh.GetAllBoneWeights();
                int at = 0, zoned = 0;
                for (int v = 0; v < counts.Length; v++)
                {
                    float sum = 0f;
                    int zones = 0, used = 0;
                    for (int k = 0; k < counts[v]; k++, at++)
                    {
                        sum += weights[at].weight;
                        if (weights[at].weight > 0f) used++;
                        if (r.bones[weights[at].boneIndex].name is "MCR_SoftLower" or "MCR_SoftMedial" or "MCR_SoftLateral") zones++;
                    }
                    Check("weights stay normalized", Mathf.Abs(sum - 1f) < 1e-4f);
                    // Clothes take over what the skin below them has, which may lie between two zones.
                    Check("one zone, four bones", (r == cloth || zones <= 1) && used <= 4);
                    zoned += zones;
                }
                Check($"{r.name}: zones used {zoned}", zoned > 0);
            }

            VRCPhysBoneBase[] pbs = built.GetComponentsInChildren<VRCPhysBoneBase>(true).Where(b => b.GetRootTransform().name.StartsWith("MCR_SoftZones")).ToArray();
            Check("two zone chains", pbs.Length == 2);
            foreach (VRCPhysBoneBase pb in pbs)     // 40 mm behind is a normal shake; the largest angle is a hard stop
                Check("zones stay clear of their limit", Mathf.Atan(0.04f / pb.transform.TransformVector(pb.endpointPosition).magnitude) * Mathf.Rad2Deg < pb.maxAngleX);

            // Every zone at its limit, in every direction, together with gravity shapes.
            int[] skinTris = body.sharedMesh.triangles, clothTris = cloth.sharedMesh.triangles;
            float worst = float.MaxValue, moved = 0f;
            var random = new System.Random(7);
            foreach (VRCPhysBoneBase pb in pbs)
                foreach (Transform t in pb.GetRootTransform()) RestOf(t);
            for (int round = 0; round < 40; round++)
            {
                foreach (VRCPhysBoneBase pb in pbs)
                    foreach (Transform t in pb.GetRootTransform())
                    {
                        Vector3 axis = Quaternion.AngleAxis((float)random.NextDouble() * 360f, Vector3.up) * Vector3.right;
                        t.localRotation = t.localRotation * Quaternion.AngleAxis(pb.maxAngleX, axis);
                    }
                Vector3 g = new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f).normalized;
                Vector3[] now = Posed(body, chest, g, 0, 0), shirt = Posed(cloth, chest, g, 0, 0);
                foreach (VRCPhysBoneBase pb in pbs)
                    foreach (Transform t in pb.GetRootTransform()) t.localRotation = RestOf(t);
                for (int k = 0; k < now.Length; k++) moved = Mathf.Max(moved, (now[k] - rest[k]).magnitude);
                worst = Mathf.Min(worst, Clearance(now, skinTris, shirt, clothTris));
                Check("zones turn no face", !Turned(rest, now, skinTris) && !Turned(clothRest, shirt, clothTris));
            }
            Check($"clothes stay outside {worst * 1000f:F2} mm", worst > 0f);
            Debug.Log($"MCR INFO zones {pbs[0].maxAngleX:F1} deg, clearance {worst * 1000f:F2} mm, movement up to {moved * 1000f:F1} mm");
        }
    }

    static readonly Dictionary<Transform, Quaternion> rests = new Dictionary<Transform, Quaternion>();
    static Quaternion RestOf(Transform t)
    {
        if (rests.TryGetValue(t, out Quaternion q)) return q;
        return rests[t] = t.localRotation;
    }

    static void FullVerticesSwitchZonesOff()
    {
        using (var f = new Fixture())
        {
            // Four bones on every vertex: there is no free slot anywhere.
            Mesh m = f.body.sharedMesh;
            Transform extra = new GameObject("Extra").transform;
            extra.SetParent(f.chest, false);
            Transform[] bones = f.body.bones.Concat(new[] { extra, extra }).ToArray();
            m.bindposes = bones.Select(b => b.worldToLocalMatrix * f.chest.localToWorldMatrix).ToArray();
            m.boneWeights = m.boneWeights.Select(w => new BoneWeight
            {
                boneIndex0 = w.boneIndex0, weight0 = 0.9f * w.weight0, boneIndex1 = 0, weight1 = 0.9f * w.weight1 + 0.02f,
                boneIndex2 = 3, weight2 = 0.04f, boneIndex3 = 4, weight3 = 0.04f,
            }).ToArray();
            f.body.bones = bones;
            object plan = Plan(f);
            Check("plan ok", Get(plan, "issue").ToString() == "None");
            Check("no zones without room", Get(plan, "zoneSet") == null && !(bool)Get(plan, "zones"));
            Check("not built", f.Build().GetComponentsInChildren<VRCPhysBoneBase>(true).Length == Cost(Get(plan, "add"))[0]);
        }
    }

    // The bone with most of the weight on one side is scaled to nothing: no zones on either side, and no leftovers of one.
    static void FlatBoneSwitchesZonesOff()
    {
        using (var f = new Fixture())
        {
            foreach (SkinnedMeshRenderer r in f.root.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                Mesh m = r.sharedMesh;
                Transform[] bones = r.bones.Concat(new[] { f.right.GetChild(0) }).ToArray();
                m.boneWeights = m.boneWeights.Select(w =>
                {
                    if (w.boneIndex0 == 2) { w.boneIndex2 = 3; w.weight2 = 0.8f * w.weight0; w.weight0 *= 0.2f; }
                    return w;
                }).ToArray();
                m.bindposes = bones.Select(b => b.worldToLocalMatrix * f.chest.localToWorldMatrix).ToArray();
                r.bones = bones;
            }
            Check("zones on the end bone", Get(Plan(f), "zoneSet") != null);
            f.right.GetChild(0).localScale = new Vector3(0f, 1f, 1f);
            object plan = Plan(f);
            Check("plan ok with a flat bone", Get(plan, "issue").ToString() == "None");
            Check("no zones on a flat bone", Get(plan, "zoneSet") == null && !(bool)Get(plan, "zones"));
            GameObject built = f.Build();
            Check("no zones on one side only", !built.GetComponentsInChildren<Transform>(true).Any(t => t.name.StartsWith("MCR_SoftZones")));
            Check("flat bone cost", built.GetComponentsInChildren<VRCPhysBoneBase>(true).Length == Cost(Get(plan, "add"))[0]);
        }
    }

    // Outfits hide the skin with a shape key that crumples the chest. The breast must keep the size it has without it.
    static void HiddenSkinKeepsItsSize()
    {
        float Radius(Fixture f, out float front)
        {
            object side = Get(Plan(f), "left"), shape = Get(side, "shape");
            front = (float)Get(side, "reach");
            return (float)Get(shape, "radius");
        }
        using (var f = new Fixture())
        {
            Mesh m = f.body.sharedMesh;
            Vector3[] v = m.vertices;
            float plain = Radius(f, out float reach);
            m.AddBlendShapeFrame("Shrink_Chest", 100f, v.Select(p => p.z > 0.062f ? (new Vector3(0f, 0.05f, 0.02f) - p) * 0.95f : Vector3.zero).ToArray(), null, null);
            m.AddBlendShapeFrame("Breast_flat", 100f, v.Select(p => new Vector3(0f, 0f, 0.7f * (0.06f - p.z))).ToArray(), null, null);
            f.body.sharedMesh = m;
            f.body.SetBlendShapeWeight(0, 100f);
            Check("hidden skin keeps its size", Mathf.Abs(Radius(f, out float hidden) - plain) < 1e-5f && Mathf.Abs(hidden - reach) < 1e-5f);
            f.body.SetBlendShapeWeight(0, 0f);
            f.body.SetBlendShapeWeight(1, 100f);
            Radius(f, out float flat);
            Check("a flat chest is measured flat", flat < reach - 0.02f);
        }
    }

    // ------------------------------------------------------------------ menu

    // lilMCR > Soft Physics > the switch, each with an icon.
    static bool InSoftMenu(VRCAvatarDescriptor d, Func<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control, bool> match)
        => d.expressionsMenu.controls.Any(m => m.name == "lilMCR" && m.icon && m.subMenu != null
            && m.subMenu.controls.Any(c => c.icon && c.subMenu != null && c.subMenu.controls.Any(x => x.icon && match(x))));

    static void MenuParameters()
    {
        foreach (SoftMenu menu in Enum.GetValues(typeof(SoftMenu)))
            foreach (SoftQuality q in new[] { SoftQuality.Low, SoftQuality.Ultra })
                using (var f = new Fixture(true))
                {
                    f.settings.menu = menu;
                    f.settings.quality = q;
                    var d = f.Build().GetComponent<VRCAvatarDescriptor>();
                    string label = $"{menu} {q}: ";
                    var all = d.expressionParameters != null ? d.expressionParameters.parameters.Where(p => p.name.StartsWith("MCR_Soft/")).ToArray() : new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter[0];
                    int bits = all.Where(p => p.networkSynced).Sum(p => p.valueType == VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Bool ? 1 : 8);
                    int wanted = menu == SoftMenu.None ? 0 : q == SoftQuality.Low ? 1 : menu == SoftMenu.Strength ? 9 : 2;
                    Check(label + bits + " bits", bits == wanted);
                    Check(label + "starts on", all.All(p => p.defaultValue == 1f && p.saved));
                    Check(label + "no leftovers", d.GetComponentsInChildren<Transform>(true).All(t => t.name != "MCR_SoftMenu"));
                    if (menu == SoftMenu.None) continue;
                    Check(label + "in the menu", d.expressionsMenu != null && InSoftMenu(d, x => x.parameter?.name == "MCR_Soft/Motion"));
                    var fx = d.baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
                    Check(label + "animator parameter", fx.parameters.Any(p => p.name == "MCR_Soft/Motion" && p.type == AnimatorControllerParameterType.Float && p.defaultFloat == 1f));
                    foreach (VRCPhysBoneBase pb in d.GetComponentsInChildren<VRCPhysBoneBase>(true).Where(b => b.GetRootTransform().name != "Pendulum"))
                    {
                        string path = AnimationUtility.CalculateTransformPath(pb.transform, d.transform);
                        Check(label + "switches " + path, fx.animationClips.Count(c => AnimationUtility.GetCurveBindings(c).Any(b => b.path == path && b.propertyName == "m_Enabled")) == 2);
                        Check(label + "resets", pb.resetWhenDisabled);
                    }
                }
    }

    // A size or outfit menu that toggles the breast bone's object must not take the motion switch away from it.
    static void MenuReachesToggledBones()
    {
        using (var f = new Fixture(true))
        {
            f.settings.menu = SoftMenu.Switches;
            f.AnimateActive(AnimationUtility.CalculateTransformPath(f.left, f.root.transform));
            var d = f.Build().GetComponent<VRCAvatarDescriptor>();
            var fx = d.baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
            AnimatedPathsAreUnique("menu: ", d.gameObject, fx);
            foreach (string bone in new[] { "Breast_L", "Breast_R" })
                Check("motion switch reaches " + bone, fx.animationClips.Count(c => AnimationUtility.GetCurveBindings(c).Any(b => b.path.EndsWith("/" + bone) && b.propertyName == "m_Enabled")) == 2);
        }
    }

    // ------------------------------------------------------------------ Skin Press

    static void SkinPressMaterials()
    {
        Shader shader = Shader.Find("Macaron/lilToon");
        Check("lilMCR shader", shader != null && new Material(shader).HasProperty("_MCR_IndentBreastMode"));
        for (int mode = 0; mode < 4; mode++)
            using (var f = new Fixture(true))
            {
                // 0: Skin Press off. 1: on already. 2: clothes without lilMCR. 3: switched off in the component.
                f.body.sharedMaterial = f.Own(new Material(shader) { name = "Skin" });
                if (mode != 2) f.cloth.sharedMaterial = f.Own(new Material(shader) { name = "Cloth" });
                if (mode == 1) { f.body.sharedMaterial.SetFloat("_MCR_IndentEnable", 1f); f.body.sharedMaterial.SetFloat("_MCR_IndentMaxDepth", 0.009f); f.body.sharedMaterial.EnableKeyword("_MCR_INDENT_ON"); }
                if (mode == 3) f.settings.skinPress = false;
                Material source = f.body.sharedMaterial;
                float enabled = source.GetFloat("_MCR_IndentEnable");
                object plan = Plan(f);
                GameObject built = f.Build();
                string label = $"press {mode}: ";
                Check(label + "source untouched", source.GetFloat("_MCR_IndentEnable") == enabled && source.GetFloat("_MCR_IndentBreastMode") == 0f && !source.IsKeywordEnabled("_MCR_INDENT_BREAST_ON"));
                var skins = built.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Material body = skins.First(r => r.name == "Body").sharedMaterial, cloth = skins.First(r => r.name == "Shirt").sharedMaterial;
                var pair = built.GetComponentsInChildren<VRCContactReceiver>(true).Where(r => r.separateShaderParameter == "MCR_SoftPair").ToArray();
                Check(label + "contacts match the plan", built.GetComponentsInChildren<ContactBase>(true).Length == Cost(Get(plan, "add"))[4]);
                if (mode == 3)
                {
                    Check(label + "nothing", pair.Length == 0 && !body.IsKeywordEnabled("_MCR_INDENT_BREAST_ON") && !body.IsKeywordEnabled("_MCR_INDENT_ON"));
                    continue;
                }
                Check(label + "keywords", body.IsKeywordEnabled("_MCR_INDENT_BREAST_ON") && body.IsKeywordEnabled("_MCR_INDENT_ON") && body.GetFloat("_MCR_IndentEnable") == 1f);
                Check(label + "mode", body.GetFloat("_MCR_IndentBreastMode") == (mode == 1 ? 2f : 1f));
                if (mode == 1) Check(label + "own values kept", Mathf.Approximately(body.GetFloat("_MCR_IndentMaxDepth"), 0.009f));
                Check(label + "clothes", mode == 2 ? !cloth.shader.name.StartsWith("Macaron") : cloth.IsKeywordEnabled("_MCR_INDENT_BREAST_ON"));
                Check(label + "giving way needs every layer", body.GetVector("_MCR_IndentBreastLook").w > 0f == (mode != 2) && body.GetFloat("_MCR_IndentBreastPress") > (mode != 2 ? 0.003f : 0f));
                // Fine triangles come with it, at the usual length of their edges.
                Check(label + "contact tessellation", body.GetFloat("_MCR_IndentTessEnable") == 1f && Mathf.Approximately(body.GetFloat("_MCR_IndentTessTargetEdge"), 0.002f));
                // The skin knows that it lies 4 mm below the cloth: 3 mm in steps of 0.25 mm.
                int[] Steps(string name) { var uv = new List<Vector2>(); skins.First(r => r.name == name).sharedMesh.GetUVs(6, uv); return uv.Select(p => Mathf.RoundToInt(0.25f * p.y) % 64).ToArray(); }
                int[] under = Steps("Body");
                Check(label + $"layers {under.Count(n => n > 0)} {under.DefaultIfEmpty(0).Max()}", mode == 2 ? under.All(n => n == 0) : under.Count(n => n > 0) > 50 && under.Max() == 12);
                if (mode != 2) Check(label + "nothing above the cloth", Steps("Shirt").All(n => n == 0));
                Check(label + "one receiver, own senders only", pair.Length == 1 && pair[0].allowSelf && !pair[0].allowOthers && pair[0].shaderTargetRenderers.Length == (mode == 2 ? 1 : 2));
                var senders = built.GetComponentsInChildren<VRCContactSender>(true).Where(x => x.collisionTags.Any(t => t.StartsWith("MCR_SoftBreast"))).ToArray();
                Check(label + "two markers", senders.Length == 2);
                foreach (VRCContactSender x in senders)
                {
                    bool right = x.collisionTags[0] == "MCR_SoftBreastR";
                    Check(label + "marker rides the right bone", x.transform.IsChildOf(built.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Chest).Find(right ? "Breast_R" : "Breast_L")));
                    float reach = (x.transform.position - pair[0].transform.TransformPoint(pair[0].position)).magnitude;
                    Check(label + "in range", reach < pair[0].radius * pair[0].transform.lossyScale.x);
                }
            }
    }

    // Most avatars come with lilToon materials. They dent as well; the copy gets the lilMCR shader and nothing else changes.
    static void PlainMaterials()
    {
        foreach (string name in new[] { "Hidden/lilToonOutline", "lilToon", "Hidden/lilToonLite", "Standard" })
            using (var f = new Fixture(true))
            {
                Shader shader = Shader.Find(name);
                Check(name + " exists", shader != null);
                bool works = name.Contains("lilToon") && !name.Contains("Lite");
                Material source = f.Own(new Material(shader) { name = "Skin", renderQueue = 2461 });
                source.SetColor("_Color", new Color(0.9f, 0.7f, 0.6f, 1f));
                f.body.sharedMaterial = f.cloth.sharedMaterial = source;
                object plan = Plan(f);
                Check(name + " in the plan", (bool)Get(plan, "skinPress") == works && Get(plan, "noDents").ToString() == (works ? "None" : "Material"));
                Material body = f.Build().GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Body").sharedMaterial;
                Check(name + " source untouched", source.shader == shader && f.body.sharedMaterial == source);
                if (!works) { Check(name + " stays", body.shader == shader); continue; }
                Check(name + " dents", body.shader.name.Contains("Macaron/") && body.IsKeywordEnabled("_MCR_INDENT_BREAST_ON") && body.IsKeywordEnabled("_MCR_INDENT_ON") && body.GetFloat("_MCR_IndentBreastMode") == 1f);
                Check(name + " outline kept", body.shader.name.Contains("Outline") == name.Contains("Outline"));
                Check(name + " no other effect", new[] { "_MCR_OccEnable", "_MCR_ShadowEnable", "_MCR_DepthRimEnable", "_MCR_UzuEnable", "_MCR_SkinEnable" }.All(x => body.GetFloat(x) == 0f) && body.IsKeywordEnabled("_MCR_NO_DEPTH_FX"));
                Check(name + " color and queue kept", body.GetColor("_Color") == source.GetColor("_Color") && body.renderQueue == source.renderQueue);
                Check(name + " presses the other side", body.GetFloat("_MCR_IndentBreastPress") > 0.003f && body.GetVector("_MCR_IndentBreastLook").w > 0.1f);
            }
        using (var f = new Fixture(true))
        {
            f.settings.quality = SoftQuality.High;
            Check("reason: quality", Get(Plan(f), "noDents").ToString() == "Quality");
            f.settings.quality = SoftQuality.Ultra;
            f.settings.skinPress = false;
            Check("reason: off", Get(Plan(f), "noDents").ToString() == "Off");
        }
    }

    // A dress in the wardrobe lies above bra and skin. The skin has to stay below the bra all the same.
    static void LayersUnderPutAwayClothes()
    {
        using (var f = new Fixture(true))
        {
            Material skin = f.Own(new Material(Shader.Find("Macaron/lilToon")) { name = "Skin" });
            SkinnedMeshRenderer dress = f.Patch("Dress", 24, 0.012f, 0.7f);
            f.body.sharedMaterial = f.cloth.sharedMaterial = dress.sharedMaterial = skin;
            // The skin is bumpy: it has to be pressed the same way as the cloth over it, not along its own normals.
            Mesh bumpy = f.body.sharedMesh;
            Vector3[] v = bumpy.vertices;
            for (int i = 0; i < v.Length; i++) v[i].z += 0.0006f * ((i % 2) * 2 - 1);
            bumpy.vertices = v;
            bumpy.RecalculateNormals();
            bumpy.RecalculateTangents();
            dress.enabled = false;
            var skins = f.Build().GetComponentsInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer body = skins.First(r => r.name == "Body"), cloth = skins.First(r => r.name == "Shirt");
            List<Vector2> Data(SkinnedMeshRenderer r) { var uv = new List<Vector2>(); r.sharedMesh.GetUVs(6, uv); return uv; }
            int[] Steps(SkinnedMeshRenderer r) { return Data(r).Select(p => Mathf.RoundToInt(0.25f * p.y) % 64).ToArray(); }
            int[] under = Steps(body), middle = Steps(cloth);
            Check($"put away: cloth {middle.Max()} skin {under.Max()}", middle.Max() == 12 && under.Max() == 24);
            // The shirt lies under nothing that is worn, the skin under it does.
            Check("put away: bare", Data(cloth).All(p => Mathf.RoundToInt(0.25f * p.y) >= 64 == Mathf.RoundToInt(0.25f * p.y) % 64 > 0) && Data(body).Count(p => p.y > 192f) < Data(body).Count(p => p.y > 1f && p.y < 192f));
            Check("put away: nothing above the dress", Steps(skins.First(r => r.name == "Dress")).All(n => n == 0));
            // Decoded like MCR_IndentDecodeUV6.
            Vector3[] Directions(SkinnedMeshRenderer r)
            {
                List<Vector2> data = Data(r);
                Vector3[] normals = r.sharedMesh.normals;
                Vector4[] tangents = r.sharedMesh.tangents;
                return Enumerable.Range(0, data.Count).Select(i =>
                {
                    float x = data[i].x - 4f * Mathf.Round(0.25f * data[i].x), y = data[i].y - 4f * Mathf.Round(0.25f * data[i].y), z = 1f - Mathf.Abs(x) - Mathf.Abs(y), t = Mathf.Max(-z, 0f);
                    Vector3 n = new Vector3(x + (x >= 0f ? -t : t), y + (y >= 0f ? -t : t), z).normalized, tangent = Vector3.ProjectOnPlane(tangents[i], normals[i]).normalized;
                    return n.x * tangent + n.y * (tangents[i].w >= 0f ? 1f : -1f) * Vector3.Cross(normals[i], tangent) + n.z * normals[i];
                }).ToArray();
            }
            Vector3[] own = SmoothNormalBaker.ComputeWeldedSmoothNormals(body.sharedMesh, body.sharedMesh.vertices, body.sharedMesh.normals), points = body.sharedMesh.vertices, at = cloth.sharedMesh.vertices;
            Vector3[] skinWay = Directions(body), clothWay = Directions(cloth);
            float worst = 0f, before = 0f;
            int seen = 0;
            for (int i = 0; i < under.Length; i++)
            {
                if (under[i] != 24) continue;
                // The nearest vertex of the coarser cloth is up to 8 mm away, on a breast as small as this one.
                Vector3 cover = clothWay[Enumerable.Range(0, at.Length).OrderBy(k => (at[k] - points[i]).sqrMagnitude).First()];
                worst = Mathf.Max(worst, Vector3.Angle(skinWay[i], cover));
                before = Mathf.Max(before, Vector3.Angle(own[i], cover));
                seen++;
            }
            Check($"put away: pressed the same way as the cloth, {worst:F1} degrees off at most (own {before:F1}), {seen} vertices", seen > 50 && worst < 20f && before > worst + 15f);
        }
    }

    // Found on a real bodysuit: it took a little less of the breasts' movement along than the skin under it, which came out as soon
    // as a breast was pulled further than the gap between the two.
    static void ClothesFollowTheSkin()
    {
        Vector3[] At(SkinnedMeshRenderer r, Transform space)
        {
            var baked = new Mesh();
            r.BakeMesh(baked, true);
            Matrix4x4 to = space.worldToLocalMatrix * r.transform.localToWorldMatrix;
            Vector3[] p = baked.vertices.Select(v => to.MultiplyPoint3x4(v)).ToArray();
            Object.DestroyImmediate(baked);
            return p;
        }
        // Another piece of the shape of the fixture's shirt, with places and weights of its own.
        SkinnedMeshRenderer Piece(Fixture f, string name, int n, Func<float, float, Vector3> place, Func<Vector3, Vector2> weight)
        {
            SkinnedMeshRenderer r = f.Patch(name, n, 0f, 1f);
            Mesh m = r.sharedMesh;
            m.vertices = Enumerable.Range(0, n * n).Select(i => place(i % n / (n - 1f), i / n / (n - 1f))).ToArray();
            m.boneWeights = m.vertices.Select(p => { Vector2 w = weight(p); return new BoneWeight { boneIndex0 = 1, weight0 = w.x, boneIndex1 = 2, weight1 = w.y, boneIndex2 = 0, weight2 = 1f - w.x - w.y }; }).ToArray();
            m.RecalculateNormals();
            m.RecalculateTangents();
            m.RecalculateBounds();
            return r;
        }
        Transform Bone(GameObject root, string name) { return root.GetComponentsInChildren<Transform>(true).First(t => t.name == name); }
        SkinnedMeshRenderer Skin(GameObject root, string name) { return root.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == name); }

        foreach (float size in new[] { 1f, 0.3f })
            using (var f = new Fixture())
            {
                f.root.transform.localScale = size * Vector3.one;
                // Lies apart from the skin and takes nothing along, runs down between the breasts, hangs there.
                Piece(f, "Cape", 12, (x, y) => new Vector3(0.24f * x - 0.12f, 0.2f * y - 0.05f, 0.14f), p => Vector2.zero);
                Piece(f, "Strap", 16, (x, y) => new Vector3(0.02f * x - 0.01f, 0.2f * y - 0.05f, 0.09f), p => new Vector2(0.15f, 0.15f));
                Piece(f, "Ring", 5, (x, y) => new Vector3(0.016f * x - 0.008f, 0.05f + 0.016f * y, 0.092f), p => new Vector2(0.15f - 2f * p.x, 0.15f + 2f * p.x));
                Mesh source = f.cloth.sharedMesh;
                BoneWeight[] kept = source.boneWeights;
                GameObject built = f.Build();
                Transform chest = built.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Chest);
                Check("clothes follow: scene mesh unchanged", f.cloth.sharedMesh == source && source.boneWeights.SequenceEqual(kept) && f.cloth.bones.Length == 3);

                float moved = 0f;
                foreach (string name in new[] { "Body", "Shirt", "Cape", "Strap", "Ring" })
                {
                    Vector3[] was = At(Skin(f.root, name), f.chest), now = At(Skin(built, name), chest);
                    for (int i = 0; i < was.Length; i++) moved = Mathf.Max(moved, (now[i] - was[i]).magnitude);
                    Check($"clothes follow: four bones for {name}", Skin(built, name).sharedMesh.GetBonesPerVertex().All(c => c > 0 && c <= 4));
                }
                Check($"clothes follow: nothing moves at rest {moved * 1000f:F4} mm", moved < 2e-5f);
                Mesh cape = Skin(built, "Cape").sharedMesh;
                Check("clothes follow: what stays where it is keeps its weights", cape.boneWeights.SequenceEqual(Skin(f.root, "Cape").sharedMesh.boneWeights));

                Vector3[] strap = At(Skin(built, "Strap"), chest), ring = At(Skin(built, "Ring"), chest);
                float before = float.MaxValue, after = float.MaxValue, wider = 0f, bent = 0f;
                foreach (var (l, r) in new[] { (new Vector3(0f, 0f, 0.03f), Vector3.zero), (new Vector3(0f, 0f, 0.03f), new Vector3(0f, 0f, 0.03f)), (new Vector3(-0.02f, -0.02f, 0.02f), new Vector3(0.02f, 0.02f, 0.02f)), (new Vector3(-0.03f, 0f, 0f), new Vector3(0.03f, 0f, 0f)) })
                {
                    void Pull(GameObject root, float way)
                    {
                        Bone(root, "Breast_L").position += way * Bone(root, "Chest").TransformVector(l);
                        Bone(root, "Breast_R").position += way * Bone(root, "Chest").TransformVector(r);
                    }
                    Pull(f.root, 1f);
                    Pull(built, 1f);
                    before = Mathf.Min(before, Clearance(At(f.body, f.chest), f.body.sharedMesh.triangles, At(f.cloth, f.chest), source.triangles));
                    after = Mathf.Min(after, Clearance(At(Skin(built, "Body"), chest), Skin(built, "Body").sharedMesh.triangles, At(Skin(built, "Shirt"), chest), Skin(built, "Shirt").sharedMesh.triangles));
                    Vector3[] strapNow = At(Skin(built, "Strap"), chest), ringNow = At(Skin(built, "Ring"), chest);
                    for (int row = 0; row < 16; row++) wider = Mathf.Max(wider, (strapNow[row * 16 + 15] - strapNow[row * 16]).magnitude - (strap[row * 16 + 15] - strap[row * 16]).magnitude);
                    Vector3[] own = At(Skin(f.root, "Ring"), f.chest);
                    for (int i = 0; i < ring.Length; i++) bent = Mathf.Max(bent, ((ringNow[i] - ringNow[0]) - (own[i] - own[0])).magnitude);
                    Pull(f.root, -1f);
                    Pull(built, -1f);
                }
                Check($"clothes follow: the skin came out by {-before * 1000f:F2} mm", before < -0.002f);
                // The shirt is coarser than the skin and these pulls are longer than the breast is high, so a little may be left.
                Check($"clothes follow: it stays below, {after * 1000f:F2} mm", after > 0.25f * before);
                Check($"clothes follow: a strap between the breasts gets {wider * 1000f:F2} mm wider", wider < 0.005f);
                Check($"clothes follow: a ring keeps its shape, {bent * 1000f:F2} mm", bent < 0.0005f);
            }

        // Skin that is put away cannot come out, so the clothes over it stay as they were made.
        using (var f = new Fixture())
        {
            Mesh m = f.body.sharedMesh;
            m.AddBlendShapeFrame("Shrink_Chest", 100f, m.vertices.Select(p => p.z > 0.0601f ? (new Vector3(0f, 0.05f, 0.02f) - p) * 0.95f : Vector3.zero).ToArray(), null, null);
            f.body.sharedMesh = m;
            f.body.SetBlendShapeWeight(0, 100f);
            SkinnedMeshRenderer shirt = Skin(f.Build(), "Shirt");
            BoneWeight[] own = f.cloth.sharedMesh.boneWeights, now = shirt.sharedMesh.boneWeights;
            float Taken(BoneWeight w, SkinnedMeshRenderer r) { return new[] { (w.boneIndex0, w.weight0), (w.boneIndex1, w.weight1), (w.boneIndex2, w.weight2), (w.boneIndex3, w.weight3) }.Where(x => x.Item2 > 0f && r.bones[x.Item1].name != "Chest").Sum(x => x.Item2); }
            float other = Enumerable.Range(0, own.Length).Max(i => Mathf.Abs(Taken(own[i], f.cloth) - Taken(now[i], shirt)));
            Check($"clothes over skin that is put away keep their weights, {other:F4}", other < 1e-3f);
        }

        // Clothes with a bone that was deleted, and with vertices that hang on nothing at all.
        using (var f = new Fixture())
        {
            Mesh m = f.cloth.sharedMesh;
            BoneWeight[] w = m.boneWeights;
            const int gone = 200, none = 210, end = 220;
            for (int i = gone; i < end; i++) w[i] = new BoneWeight { boneIndex0 = 3, weight0 = i < none ? 1f : 0f };
            m.bindposes = m.bindposes.Append(Matrix4x4.identity).ToArray();
            m.boneWeights = w;
            f.cloth.bones = f.cloth.bones.Append(null).ToArray();
            SkinnedMeshRenderer shirt = Skin(f.Build(), "Shirt");
            BoneWeight[] now = shirt.sharedMesh.boneWeights;
            Check("clothes with a missing bone are built", now.Length == w.Length && shirt.sharedMesh.GetBlendShapeIndex("MCR_Soft_SquashLeft") >= 0);
            Check("what hung on it still does", Enumerable.Range(gone, none - gone).All(i => shirt.bones[now[i].boneIndex0] == null && Mathf.Abs(now[i].weight0 - 1f) < 1e-3f));
            Check("the rest follows the skin", Enumerable.Range(0, now.Length).Count(i => (i < gone || i >= end) && now[i] != w[i]) > 300);
            Check("every vertex has a bone", shirt.sharedMesh.GetBonesPerVertex().All(c => c > 0));
        }

        // A little weight on a deleted bone says nothing about where the rest belongs.
        float[][] shares = new[] { false, true }.Select(dead =>
        {
            using (var f = new Fixture())
            {
                Mesh m = f.cloth.sharedMesh;
                BoneWeight[] w = m.boneWeights;
                if (dead) for (int i = 0; i < w.Length; i++) { w[i].weight0 *= 0.9f; w[i].weight1 *= 0.9f; w[i].boneIndex2 = 3; w[i].weight2 = 0.1f; }
                m.bindposes = m.bindposes.Append(Matrix4x4.identity).ToArray();
                m.boneWeights = w;
                f.cloth.bones = f.cloth.bones.Append(null).ToArray();
                SkinnedMeshRenderer shirt = Skin(f.Build(), "Shirt");
                return shirt.sharedMesh.boneWeights.Select(b => new[] { (b.boneIndex0, b.weight0), (b.boneIndex1, b.weight1), (b.boneIndex2, b.weight2), (b.boneIndex3, b.weight3) })
                    .Select(b => b.Where(x => shirt.bones[x.Item1] != null && shirt.bones[x.Item1].name != "Chest").Sum(x => x.Item2) / b.Where(x => shirt.bones[x.Item1] != null).Sum(x => x.Item2)).ToArray();
            }
        }).ToArray();
        float apart = shares[0].Zip(shares[1], (a, b) => Mathf.Abs(a - b)).Max();
        Check($"a deleted bone with little weight changes nothing, {apart:F4}", shares[0].Max() > 0.3f && apart < 0.02f);

        // Breasts made larger by scaling their bones, on a shirt with a shape key: other weights, but the same place at rest.
        using (var f = new Fixture())
        {
            f.left.localScale = f.right.localScale = 1.3f * Vector3.one;
            Mesh m = f.cloth.sharedMesh;
            m.AddBlendShapeFrame("Loose", 100f, m.vertices.Select(p => new Vector3(0f, 0.002f, 0.02f)).ToArray(), m.vertices.Select(p => new Vector3(0.1f, 0f, 0f)).ToArray(), null);
            f.cloth.sharedMesh = m;
            f.cloth.SetBlendShapeWeight(0, 100f);
            GameObject built = f.Build();
            SkinnedMeshRenderer shirt = Skin(built, "Shirt");
            float moved = At(f.cloth, f.chest).Zip(At(shirt, built.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Chest)), (p, q) => (p - q).magnitude).Max();
            Check("larger breasts: the shirt got other weights", !shirt.sharedMesh.boneWeights.SequenceEqual(m.boneWeights));
            Check($"larger breasts: shape keys stay as they are at rest, {1000f * moved:F4} mm", moved < 2e-5f);
        }
    }

    // What the sliders of Soft Physics leave as it is comes from the material, for one that uses Skin Press itself.
    static void PressLook()
    {
        Shader shader = Shader.Find("Macaron/lilToon");
        foreach (bool own in new[] { false, true })
            foreach (bool changed in new[] { false, true })
                using (var f = new Fixture(true))
                {
                    var skin = f.Own(new Material(shader) { name = "Skin" });
                    f.body.sharedMaterial = f.cloth.sharedMaterial = skin;
                    if (own)
                    {
                        skin.SetFloat("_MCR_IndentEnable", 1f);
                        skin.EnableKeyword("_MCR_INDENT_ON");
                        skin.SetFloat("_MCR_IndentTintStrength", 0.9f);
                        skin.SetFloat("_MCR_IndentShadowIntensity", 0.05f);
                        skin.SetFloat("_MCR_IndentTessEnable", 1f);
                        skin.SetFloat("_MCR_IndentTessTargetEdge", 0.004f);
                    }
                    if (changed) { f.settings.look.shadow = 0.7f; f.settings.look.relief = 1.5f; f.settings.sliders.meet = 0.5f; }
                    if (changed && !own) f.settings.divide = false;
                    object plan = Plan(f);
                    Material body = f.Build().GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Body").sharedMaterial;
                    string label = $"look {own} {changed}: ";
                    Check(label + $"shadow {body.GetColor("_MCR_IndentBreastShadow").a:F2}", Mathf.Abs(body.GetColor("_MCR_IndentBreastShadow").a - (changed ? 0.7f : own ? 0.05f : skin.GetColor("_MCR_IndentShadowColor").a * skin.GetFloat("_MCR_IndentShadowIntensity"))) < 1e-3f);
                    Check(label + $"blush {body.GetColor("_MCR_IndentBreastTint").a:F2}", Mathf.Abs(body.GetColor("_MCR_IndentBreastTint").a - skin.GetColor("_MCR_IndentTintColor").a * (own ? 0.9f : skin.GetFloat("_MCR_IndentTintStrength"))) < 1e-3f);
                    Check(label + "relief", Mathf.Approximately(body.GetVector("_MCR_IndentBreastLook").z, changed ? 1.5f : skin.GetFloat("_MCR_IndentNormalStrength")));
                    Check(label + "tessellation", body.GetFloat("_MCR_IndentTessEnable") == (changed && !own ? 0f : 1f) && (!own || Mathf.Approximately(body.GetFloat("_MCR_IndentTessTargetEdge"), 0.004f)));
                    float press = (float)Get(plan, "press"), most = (float)Get(plan, "designedPress");
                    Check(label + $"mutual press {1000f * press:F1} of {1000f * most:F1} mm", most > 0.003f && Mathf.Abs(press - (changed ? 0.5f : 1f) * most) < 1e-6f && body.GetFloat("_MCR_IndentBreastPress") > 0f);
                    Check(label + "source untouched", skin.GetFloat("_MCR_IndentBreastMode") == 0f && !skin.IsKeywordEnabled("_MCR_INDENT_BREAST_ON"));
                }
    }

    // Skin Press can be switched for one mesh on its component; the material itself then says the opposite.
    static void SkinPressSwitchedPerMesh()
    {
        Shader shader = Shader.Find("Macaron/lilToon");
        foreach (bool on in new[] { true, false })
            using (var f = new Fixture(true))
            {
                // Both meshes share the material, only the body has an entry. A clip writes the material back into both.
                var skin = f.Own(new Material(shader) { name = "Skin" });
                var mask = f.Own(new Texture2D(4, 4) { name = "Mask" });
                skin.SetFloat("_MCR_IndentEnable", on ? 0f : 1f);
                skin.SetTexture("_MCR_IndentMask", mask);
                skin.SetFloat("_MCR_IndentMaskAmount", 0.8f);
                skin.SetFloat("_MCR_IndentSoftMask", 1f);
                if (!on) { skin.EnableKeyword("_MCR_INDENT_ON"); skin.EnableKeyword("_MCR_MASKS_ON"); }
                f.body.sharedMaterial = f.cloth.sharedMaterial = skin;
                var press = new GameObject("press").AddComponent<liltoon_MCR.Indent.MacaronIndent>();
                press.transform.SetParent(f.root.transform, false);
                press.targetRenderers.Add(f.body);
                press.SetMaterialSlot(f.body, 0, skin, on);
                f.AnimateMaterial("Body", skin);
                GameObject built = f.Build();
                Material Of(string name) { return built.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == name).sharedMaterial; }
                var fx = (AnimatorController)built.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
                Material key = fx.animationClips.SelectMany(c => AnimationUtility.GetObjectReferenceCurveBindings(c).Where(b => b.path == "Body")
                    .SelectMany(b => AnimationUtility.GetObjectReferenceCurve(c, b))).Select(k => k.value as Material).First();
                foreach (Material m in new[] { Of("Body"), key })
                {
                    string label = $"switched {(on ? "on" : "off")} on the component, {(m == key ? "clip" : "mesh")}: ";
                    Check(label + "keywords", m.IsKeywordEnabled("_MCR_INDENT_ON") && m.IsKeywordEnabled("_MCR_INDENT_BREAST_ON") && m.IsKeywordEnabled("_MCR_MASKS_ON"));
                    Check(label + "still on", m.GetFloat("_MCR_IndentEnable") == 1f);
                    Check(label + "whole body or breasts only", m.GetFloat("_MCR_IndentBreastMode") == (on ? 2f : 1f));
                    Check(label + "mask kept", mask != null && m.GetTexture("_MCR_IndentMask") == mask && Mathf.Approximately(m.GetFloat("_MCR_IndentMaskAmount"), 0.8f));
                    Check(label + "softness mask kept", m.GetFloat("_MCR_IndentSoftMask") == 1f);
                }
                Check("a mask left over from earlier changes nothing", Of("Shirt").GetFloat("_MCR_IndentSoftMask") == (on ? 0f : 1f));
                Check("the other mesh follows its material", Of("Shirt").GetFloat("_MCR_IndentBreastMode") == (on ? 1f : 2f));
                Check("source untouched", skin.GetFloat("_MCR_IndentEnable") == (on ? 0f : 1f) && !skin.IsKeywordEnabled("_MCR_INDENT_BREAST_ON"));
            }
    }

    // ------------------------------------------------------------------ preview

    // What the shader is told about the two sides: where they meet, and which vertex belongs to which.
    static void BothSidesMeet()
    {
        for (int mode = 0; mode < 3; mode++)
            using (var f = new Fixture(true))
            {
                // 0: as it is. 1: a small avatar. 2: one breast further out.
                Shader shader = Shader.Find("Macaron/lilToon");
                f.body.sharedMaterial = f.Own(new Material(shader) { name = "Skin" });
                f.cloth.sharedMaterial = f.Own(new Material(shader) { name = "Cloth" });
                if (mode == 1) f.root.transform.localScale = 0.4f * Vector3.one;
                if (mode == 2) f.right.localPosition += new Vector3(0.012f, 0f, 0f);
                string label = $"meet {mode}: ";
                float size = f.root.transform.localScale.x;
                object plan = Plan(f);
                GameObject built = f.Build();
                Transform Mark(string tag) { return built.GetComponentsInChildren<VRCContactSender>(true).First(s => s.collisionTags.Contains(tag)).transform; }
                Transform left = Mark("MCR_SoftBreastL"), right = Mark("MCR_SoftBreastR");
                Transform pair = built.GetComponentsInChildren<VRCContactReceiver>(true).First(r => r.separateShaderParameter == "MCR_SoftPair").transform;
                Vector3 axis = pair.right;
                float l = Vector3.Dot(pair.position - left.position, axis), r = Vector3.Dot(right.position - pair.position, axis);
                Check(label + "along the chest", Quaternion.Angle(pair.rotation, built.transform.rotation) < 0.1f);
                foreach (Material m in built.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(s => s.sharedMaterial))
                {
                    // Lengths in the material are for an avatar at scale 1, the shader scales them.
                    Vector4 frame = m.GetVector("_MCR_IndentBreastFrame");
                    var shape = m.GetTexture("_MCR_IndentBreastShape") as Texture2D;
                    Check(label + $"the shape between them {1000f * frame.x:F1}", shape != null && shape.width == 64 && shape.height == 128 && !shape.isReadable && Mathf.Abs(frame.x * size - 1.25f * left.lossyScale.x) < 0.2f * left.lossyScale.x);
                }
                Check(label + $"between them {1000f * l:F1} {1000f * r:F1}", l > 0f && r > 0f && Mathf.Abs(l - left.lossyScale.y) < 1e-4f && Mathf.Abs(r - right.lossyScale.y) < 1e-4f);
                foreach (Transform t in new[] { left, right })
                    Check(label + $"apart at rest {1000f * t.lossyScale.z:F1}", t.lossyScale.z > 0.03f * t.lossyScale.x && t.lossyScale.z < 1.5f * t.lossyScale.y);
                foreach (string n in new[] { "left", "right" })
                {
                    object side = Get(plan, n);
                    float Call(string name, float x) { return (float)side.GetType().GetMethod(name).Invoke(side, new object[] { x }); }
                    Check(label + "no turn, no way", Mathf.Abs(Call("Closing", 0f)) < 1e-6f && Mathf.Abs(Call("Turn", 0f)) < 1e-4f);
                    foreach (float mm in new[] { 2f, 6f, 10f })
                        Check(label + $"turn for {mm} mm", Mathf.Abs(Call("Closing", Call("Turn", 0.001f * mm * size)) - 0.001f * mm * size) < 1e-5f);
                }
                foreach (SkinnedMeshRenderer s in built.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var uv = new List<Vector2>();
                    s.sharedMesh.GetUVs(6, uv);
                    var weights = s.sharedMesh.boneWeights;
                    float Share(BoneWeight w, Transform bone)
                    {
                        float sum = 0f;
                        void Add(int i, float x) { if (x > 0f && s.bones[i].IsChildOf(bone)) sum += x; }
                        Add(w.boneIndex0, w.weight0); Add(w.boneIndex1, w.weight1); Add(w.boneIndex2, w.weight2); Add(w.boneIndex3, w.weight3);
                        return sum;
                    }
                    float worst = 0f, normal = 0f;
                    int hands = 0, sides = 0;
                    for (int v = 0; v < uv.Count; v++)
                    {
                        float want = Share(weights[v], right.parent) - Share(weights[v], left.parent);
                        int steps = Mathf.RoundToInt(0.25f * uv[v].x);
                        if (Mathf.Abs(steps) == 1) hands++;
                        if (steps != 0) sides |= steps < 0 ? 1 : 2;
                        worst = Mathf.Max(worst, Mathf.Abs(steps / 64f - want));
                        normal = Mathf.Max(normal, Mathf.Abs(uv[v].x - 4f * steps));
                    }
                    Check(label + $"{s.name} knows its side {worst:F3}", worst < 0.025f && sides == 3 && hands == 0);
                    Check(label + $"{s.name} keeps its normals {normal:F2}", normal <= 1.0001f);
                }
            }
    }

    // A hand that holds one side does not let it go for the other, so the other one has to make all the room.
    static void HeldSideStays()
    {
        using (var f = new Fixture(true))
        {
            Shader shader = Shader.Find("Macaron/lilToon");
            f.body.sharedMaterial = f.Own(new Material(shader) { name = "Skin" });
            f.cloth.sharedMaterial = f.Own(new Material(shader) { name = "Cloth" });
            object plan = Plan(f);
            Type type = Code.GetType("lilMCR.SoftPhysics.SoftSim", true);
            object sim = Activator.CreateInstance(type, plan, f.root);
            Vector3 Weight(bool right) { return (Vector3)type.GetMethod("Weight").Invoke(sim, new object[] { right }); }
            void Run(int steps) { for (int i = 0; i < steps; i++) type.GetMethod("Advance").Invoke(sim, null); }
            Run(30);
            Vector3 axis = f.root.transform.right, left = Weight(false), right = Weight(true);
            float gap = (float)Get(sim, "gap"), apart = Vector3.Dot(right - left, axis);
            Check($"they do not touch at rest {1000f * gap:F1} of {1000f * apart:F1} mm", gap > 0f && gap < apart);
            type.GetMethod("Grab").Invoke(sim, new object[] { false, left + 0.8f * apart * axis });
            Run(120);
            Vector3 held = Weight(false), other = Weight(true);
            Check("the held side is where the hand is", (held - left - 0.8f * apart * axis).magnitude < 1e-3f);
            Check($"the other one keeps its distance {1000f * Vector3.Dot(other - held, axis):F1} mm", Vector3.Dot(other - held, axis) > gap - 1e-4f);
            type.GetMethod("Let").Invoke(sim, new object[] { false });
            Run(600);
            Check("both come back", (Weight(false) - left).magnitude < 5e-4f && (Weight(true) - right).magnitude < 5e-4f);
        }
    }

    static void SimulatorSettles()
    {
        Type chainType = Code.GetType("lilMCR.SoftPhysics.SoftSimChain", true);
        for (int feel = 0; feel < SoftTuning.FeelCount; feel++)
        {
            SoftTuning t = SoftTuning.Resolve((SoftFeel)feel, SoftSliders.Default());
            Transform parent = new GameObject("parent").transform, bone = new GameObject("bone").transform;
            bone.SetParent(parent, false);
            try
            {
                Type swingType = Code.GetType("lilMCR.SoftPhysics.SoftSwing", true);
                object swing = swingType.GetMethod("Whole", Any).Invoke(null, new object[] { Vector3.forward, 0.08f });
                object chain = Activator.CreateInstance(chainType, bone, swing, 0.6f);
                chainType.GetMethod("Tune").Invoke(chain, new object[] { t });
                float Angle() { return (float)chainType.GetProperty("Angle").GetValue(chain); }
                void Step() { chainType.GetMethod("Advance").Invoke(chain, new object[] { 0f }); }
                for (int i = 0; i < 30; i++) Step();
                Check($"feel {feel}: still at rest", Angle() < 1e-3f);
                chainType.GetMethod("Push").Invoke(chain, new object[] { new Vector3(3f, 8f, 0f) });
                float most = 0f, turned = 0f;
                for (int i = 0; i < 600; i++)
                {
                    Step();
                    most = Mathf.Max(most, Vector3.Angle(bone.rotation * Vector3.forward, Vector3.forward));
                    turned = Mathf.Max(turned, Angle());
                    Check("finite", !float.IsNaN(Angle()));
                }
                Check($"feel {feel}: swings {most:F1}", most > 1f && most < t.pitch);
                Check($"feel {feel}: hardly rolls {turned:F1}", turned < 1.15f * most + 1f);
                Check($"feel {feel}: comes back {Angle():F3}", Angle() < 0.05f);

                // Shaken harder and harder sideways, it keeps swinging further instead of stopping, the same to both sides.
                float last = 0f;
                foreach (float reach in new[] { 0.02f, 0.05f, 0.1f, 0.2f })
                {
                    float left = 0f, right = 0f, still = 0f, longest = 0f, before = 0f;
                    for (int i = 0; i < 240; i++)
                    {
                        parent.position = new Vector3(reach * Mathf.Sin(i / 60f * 2f * Mathf.PI * 1.6f), 0f, 0f);
                        Step();
                        float x = Mathf.Asin((bone.rotation * Vector3.forward).x) * Mathf.Rad2Deg;
                        if (i < 60) { before = x; continue; }
                        left = Mathf.Min(left, x);
                        right = Mathf.Max(right, x);
                        still = Mathf.Abs(x - before) < 1e-3f * right ? still + 1f : 0f;
                        longest = Mathf.Max(longest, still);
                        before = x;
                    }
                    Check($"feel {feel}, {reach} m: further than before", right > last + 0.2f && right < t.yaw);
                    Check($"feel {feel}, {reach} m: same to both sides", Mathf.Abs(left + right) < 0.12f * right + 0.1f);
                    Check($"feel {feel}, {reach} m: never stuck", longest <= 1f);
                    last = right;
                }
                parent.position = Vector3.zero;

                // Running straight ahead must not throw it around.
                chainType.GetMethod("Reset").Invoke(chain, null);
                float thrown = 0f;
                for (int i = 0; i < 120; i++)
                {
                    parent.position = new Vector3(0f, 0f, 4f * i / 60f);
                    Step();
                    thrown = Mathf.Max(thrown, Angle());
                }
                Check($"feel {feel}: running {thrown:F2}", thrown < 1f);
            }
            finally { Object.DestroyImmediate(parent.gameObject); }
        }
    }

    // On the back each side turns outward along the ribs and stays in front of them. In the build animated constraints do that.
    static void SpreadsOnTheBack()
    {
        // Slider for the offset, slider for swinging sideways.
        var turned = new Dictionary<(float, float), float>();
        var standing = new Dictionary<(float, float), string>();
        foreach (var (slider, sideways) in new[] { (1f, 1f), (0f, 1f), (0.5f, 1f), (2f, 1f), (1f, 0.4f) })
            using (var f = new Fixture())
            {
                f.settings.sliders.spread = slider;
                f.settings.sliders.sideways = sideways;
                float slope = (float)Get(Get(Plan(f), "left"), "slope"), other = (float)Get(Get(Plan(f), "right"), "slope");
                Check($"slope of the ribs {slope:F2}", slope > 0.1f && slope < 0.8f && Mathf.Abs(slope - other) < 0.02f);
                GameObject built = f.Build();
                Transform chest = built.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Chest);
                var fx = (AnimatorController)built.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
                AnimatedPathsAreUnique($"{slider} {sideways}: ", built, fx);
                float Lean(VRCConstraintBase c) { return Mathf.DeltaAngle(0f, c.Sources[0].SourceTransform.localEulerAngles.y); }
                void Still(string label, Transform at, VRCConstraintBase c, float turn)
                {
                    Check(label + "stands as before", c != null && c.IsActive && c.Locked && c.GlobalWeight == 0f && c.Sources.Count == 1);
                    Transform goal = c.Sources[0].SourceTransform;
                    Check(label + "only turns around the body's axis", goal.parent == at.parent && Mathf.Abs(Mathf.DeltaAngle(0f, goal.localEulerAngles.x)) + Mathf.Abs(Mathf.DeltaAngle(0f, goal.localEulerAngles.z)) < 0.01f);
                    Check(label + $"turns outward {Lean(c):F1}", slider == 0f ? Mathf.Abs(Lean(c)) < 0.01f : Lean(c) * turn > 0f && Mathf.Abs(Lean(c)) < 90f);
                    string path = AnimationUtility.CalculateTransformPath(at, built.transform);
                    var weights = fx.animationClips.Distinct().SelectMany(k => AnimationUtility.GetCurveBindings(k)
                        .Where(b => b.path == path && b.type == c.GetType() && b.propertyName == "GlobalWeight").Select(b => AnimationUtility.GetEditorCurve(k, b).Evaluate(0f))).ToArray();
                    // The value for standing is not in a clip: Write Defaults gives it, as for the shapes.
                    Check(label + $"animated {weights.Length}", weights.Length > 3 && weights.All(v => v >= 0f && v <= 1f) && weights.Max() > 0.99f && weights.Min() < 0.5f);
                }
                foreach (string side in new[] { "Breast_L", "Breast_R" })
                {
                    string label = $"{side} {slider} {sideways}: ";
                    float turn = side == "Breast_L" ? -1f : 1f;
                    Transform weight = Swinging(built, side).Single().GetRootTransform().GetChild(0), rest = weight.parent.parent, bone = built.GetComponentsInChildren<Transform>(true).First(t => t.name == side);
                    var c = rest.GetComponent<VRCParentConstraint>();
                    Still(label + "weight ", rest, c, turn);
                    Vector3 lift = chest.InverseTransformVector(c.Sources[0].SourceTransform.position - rest.position);
                    Check(label + $"kept out of the chest {1000f * lift.z:F1} mm", lift.z > 0.002f && lift.z < 0.1f && Mathf.Abs(lift.x) + Mathf.Abs(lift.y) < 0.02f * lift.z);
                    Transform ahead = rest.parent.Find("Ahead");
                    Check(label + "nothing to turn, nothing added", (ahead == null) == (slider == 0f));
                    float share = bone.GetComponent<VRCAimConstraint>().GlobalWeight;
                    if (ahead != null)
                    {
                        var r = ahead.GetComponent<VRCRotationConstraint>();
                        Still(label + "bone ", ahead, r, turn);
                        Check(label + "the bone goes as far as its weight", Mathf.Abs(share * Lean(r) - Lean(c)) < 0.05f);
                        float length = (weight.position - bone.position).magnitude, middle = Mathf.Abs(((Vector3)Get(Get(Get(Plan(f), "left"), "shape"), "center")).x);
                        float moved = length * Mathf.Sin(Mathf.Abs(Lean(c)) * Mathf.Deg2Rad);
                        Check(label + $"does not draw the cloth between them out wide, {moved / middle:P0}", moved > 0.05f * middle * slider && moved < 0.95f * middle);
                    }
                    if (turn > 0f) continue;
                    turned[(slider, sideways)] = Mathf.Abs(Lean(c));
                    // Everything that decides about swinging while standing.
                    VRCPhysBoneBase pb = Swinging(built, side).Single();
                    Transform target = bone.GetComponent<VRCAimConstraint>().Sources[0].SourceTransform;
                    float all = 1f;
                    for (Transform t = target.parent; t.GetComponent<VRCPositionConstraint>() is VRCPositionConstraint step && step != null; t = t.parent) all *= step.GlobalWeight;
                    standing[(slider, sideways)] = $"{share:F4} {all:F4} {(target.position - bone.position).magnitude:F5} {(weight.position - bone.position).magnitude:F5} {pb.pull:F4} {pb.spring:F4} {pb.immobile:F4} {pb.gravity:F4} {pb.radius:F4}";
                }
            }
        Check($"the slider sets it {turned[(0.5f, 1f)]:F1} {turned[(1f, 1f)]:F1} {turned[(2f, 1f)]:F1}", Mathf.Abs(turned[(0.5f, 1f)] - 0.5f * turned[(1f, 1f)]) < 0.05f && turned[(2f, 1f)] > 1.2f * turned[(1f, 1f)]);
        Check("swinging sideways does not", Mathf.Abs(turned[(1f, 1f)] - turned[(1f, 0.4f)]) < 0.05f);
        Check("and standing nothing changes: " + standing[(1f, 1f)], new[] { 0f, 0.5f, 2f }.All(v => standing[(v, 1f)] == standing[(1f, 1f)]) && standing[(1f, 0.4f)] != standing[(1f, 1f)]);
    }

    static Vector3 Local(object sim, Transform chest, string of, bool right)
    {
        return chest.InverseTransformPoint((Vector3)sim.GetType().GetMethod(of).Invoke(sim, new object[] { right }));
    }

    // Lying down in the preview, and what the mouse does there.
    static void PreviewCanBeTouched(Type type, EditorWindow w, object sim)
    {
        object plan = type.GetProperty("Plan", Any).GetValue(w), touch = type.GetProperty("Touch", Any).GetValue(w);
        Type touchType = touch.GetType(), partType = Code.GetType("lilMCR.SoftPhysics.SoftPart", true);
        var chest = (Transform)Get(plan, "chest");
        void Wait(float seconds) { type.GetMethod("Advance", Any).Invoke(w, new object[] { seconds }); }
        void Pose(float tilt) { type.GetField("body", Any).SetValue(w, new Vector2(tilt, 0f)); Wait(4f); }
        type.GetField("motion", Any).SetValue(w, Enum.ToObject(type.GetNestedType("Motion", Any), 0));
        Pose(0f);
        Vector3 left = Local(sim, chest, "Skin", false), right = Local(sim, chest, "Skin", true);
        Pose(-90f);
        Vector3 backL = Local(sim, chest, "Skin", false), backR = Local(sim, chest, "Skin", true);
        Check($"spreads on the back {1000f * (backL.x - left.x):F1} / {1000f * (backR.x - right.x):F1} mm", backL.x < left.x - 0.002f && backR.x > right.x + 0.002f);
        Pose(90f);
        Vector3 faceL = Local(sim, chest, "Skin", false);
        Check("not face down", Mathf.Abs(faceL.x - left.x) < 0.002f);
        Pose(0f);
        Check("back to where it was", (Local(sim, chest, "Skin", false) - left).magnitude < 1e-3f);

        // The window and its camera agree about where things are.
        type.GetField("view", Any).SetValue(w, new Rect(300, 40, 640, 480));
        type.GetField("orbit", Any).SetValue(w, new Vector2(0f, 0f));
        type.GetField("zoom", Any).SetValue(w, 1f);
        var rayAt = type.GetMethod("RayAt", Any);
        var pointAt = type.GetMethod("PointAt", Any);
        Vector3 Skin(bool r) { return (Vector3)sim.GetType().GetMethod("Skin").Invoke(sim, new object[] { r }); }
        Vector2 Mouse(Vector3 world) { return (Vector3)pointAt.Invoke(w, new object[] { world }); }
        Ray At(Vector2 mouse) { return (Ray)rayAt.Invoke(w, new object[] { mouse }); }
        Ray one = At(Mouse(Skin(false)));
        Check("mouse ray", Vector3.Cross(one.direction, Skin(false) - one.origin).magnitude < 1e-4f);
        Vector3 view = At(new Vector2(620, 280)).direction;
        string Find(Vector2 mouse, out bool isRight)
        {
            var args = new object[] { At(mouse), false, Vector3.zero, 0f };
            string found = touchType.GetMethod("Find").Invoke(touch, args).ToString();
            isRight = (bool)args[1];
            return found;
        }
        bool Take(Vector2 mouse) { return (bool)touchType.GetMethod("Take").Invoke(touch, new object[] { At(mouse), view }); }
        void Aim(Vector2 mouse) { touchType.GetMethod("Aim").Invoke(touch, new object[] { At(mouse), view }); }
        void Release() { touchType.GetMethod("Release").Invoke(touch, null); }

        foreach (bool r in new[] { false, true })
        {
            Vector2 at = Mouse(Skin(r));
            Check("finds the breast", Find(at, out bool isRight) == "Breast" && isRight == r);
            Vector3 rest = Local(sim, chest, "Skin", r), otherRest = Local(sim, chest, "Skin", !r);
            Check("takes it", Take(at));
            Wait(0.5f);
            Check("a click alone changes nothing", (Local(sim, chest, "Skin", r) - rest).magnitude < 1e-3f);
            Aim(at + new Vector2(0f, -60f));
            Wait(0.5f);
            Vector3 up = Local(sim, chest, "Skin", r) - rest;
            Check($"pulled up {1000f * up.y:F1} mm", up.y > 0.003f);
            Check("the other one stays", (Local(sim, chest, "Skin", !r) - otherRest).magnitude < 0.3f * up.magnitude);
            Aim(at + new Vector2(0f, -100000f));
            Wait(0.5f);
            Check("pulled far away it stays finite", !float.IsNaN(Skin(r).x) && (Local(sim, chest, "Skin", r) - rest).magnitude < 0.2f);
            Release();
            Wait(6f);
            Check("springs back", (Local(sim, chest, "Skin", r) - rest).magnitude < 1e-3f);
        }
        Check("empty space", Find(new Vector2(305, 45), out _) == "None" && !Take(new Vector2(305, 45)));

        // Each hand goes from the side onto the breast in front of it.
        foreach (var limb in (Array)Get(touch, "limbs"))
        {
            Type limbType = limb.GetType();
            bool r = (bool)Get(limb, "right");
            Vector3 Palm() { return (Vector3)limbType.GetProperty("Palm").GetValue(limb); }
            var upper = (Transform)limbType.GetProperty("Upper").GetValue(limb);
            Quaternion before = upper.localRotation;
            Vector3 rest = Local(sim, chest, "Weight", r);
            Vector2 hand = Mouse(Palm()), goal = Mouse(Skin(r));
            Check("finds the hand", Find(hand, out bool isRight) == "Hand" && isRight == r);
            Check("takes the hand", Take(hand));
            Vector3 last = Palm();
            float fastest = 0f;
            for (int i = 1; i <= 90; i++)
            {
                Aim(Vector2.Lerp(hand, goal, i / 60f));
                Wait(1f / 60f);
                fastest = Mathf.Max(fastest, (Palm() - last).magnitude);
                last = Palm();
            }
            Wait(1f);
            float far = (Palm() - Skin(r)).magnitude, moved = (Local(sim, chest, "Weight", r) - rest).magnitude;
            Check($"the hand lies on the breast {1000f * far:F0} mm", far < 0.12f && Vector3.Dot(Palm() - Skin(r), chest.forward) > 0f);
            Check($"no jumps {1000f * fastest:F0} mm", fastest < 0.06f);
            touchType.GetMethod("Press").Invoke(touch, new object[] { 0.03f });
            Wait(1f);
            float pressed = (Local(sim, chest, "Weight", r) - rest).magnitude;
            Check($"it pushes the breast {1000f * moved:F1} / {1000f * pressed:F1} mm", moved > 0.002f && pressed > moved + 0.002f);
            Release();
            Wait(0.5f);
            Check("the arm stays there", (Palm() - Skin(r)).magnitude < 0.12f);
            touchType.GetMethod("Lower").Invoke(touch, null);
            Wait(6f);
            Check("the arm hangs again", Quaternion.Angle(upper.localRotation, before) < 0.1f && (Local(sim, chest, "Weight", r) - rest).magnitude < 1e-3f);
        }
        // A hand pushes as much on the back as it does standing. The ray comes from the front of the body both times.
        float Pushed(float tilt, bool r)
        {
            Pose(tilt);
            object limb = ((Array)Get(touch, "limbs")).Cast<object>().First(l => (bool)Get(l, "right") == r);
            Vector3 Palm() { return (Vector3)limb.GetType().GetProperty("Palm").GetValue(limb); }
            object[] Front(Vector3 p) { return new object[] { new Ray(p + chest.forward, -chest.forward), -chest.forward }; }
            Vector3 rest = Local(sim, chest, "Skin", r), hand = Palm(), goal = Skin(r) + 0.02f * (r ? 1f : -1f) * chest.right;     // the fingers point to the middle
            Check($"takes the hand at {tilt}", (bool)touchType.GetMethod("Take").Invoke(touch, Front(hand)));
            for (int i = 1; i <= 90; i++)
            {
                touchType.GetMethod("Aim").Invoke(touch, Front(Vector3.Lerp(hand, goal, i / 60f)));
                Wait(1f / 60f);
            }
            touchType.GetMethod("Press").Invoke(touch, new object[] { 0.03f });
            Wait(1f);
            var fingers = ((System.Collections.IEnumerable)Get(limb, "chains")).Cast<object>().ToArray();
            Check($"four fingers and a palm at {tilt}", fingers.Length == 4 && ((System.Collections.ICollection)Get(limb, "touch")).Count == 5);
            float ball = (float)Get(Get(plan, r ? "right" : "left"), "ball");
            // The hand of the fixture is larger than its breasts, so the last joint may reach past them.
            float Far(object finger)
            {
                Vector3 a = ((Transform)Get(finger, "middle")).position, b = ((Transform)Get(finger, "last")).position, c = Skin(r);
                return (Vector3.Lerp(a, b, Vector3.Dot(c - a, b - a) / (b - a).sqrMagnitude) - c).magnitude - ball;
            }
            float[] far = fingers.Select(Far).ToArray();
            Check($"the fingers lie on the breast at {tilt}: " + string.Join(" ", far.Select(v => $"{1000f * v:F0}")) + " bent " + string.Join(" ", fingers.Select(x => $"{(float)Get(x, "bend"):F0}")) + $" palm {1000f * ((Palm() - Skin(r)).magnitude - ball):F0} ball {1000f * ball:F0}", far.Count(v => v < 0.025f) >= 2 && fingers.Count(x => (float)Get(x, "bend") > 20f) >= 2);
            float moved = (Local(sim, chest, "Skin", r) - rest).magnitude;
            Release();
            touchType.GetMethod("Lower").Invoke(touch, null);
            Wait(6f);
            Check($"springs back at {tilt}", (Local(sim, chest, "Skin", r) - rest).magnitude < 1e-3f);
            return moved;
        }
        foreach (bool r in new[] { false, true })
        {
            float up = Pushed(0f, r), back = Pushed(-90f, r);
            Check($"pushes on the back too {1000f * up:F1} / {1000f * back:F1} mm", up > 0.002f && back > 0.6f * up);
        }
        Pose(0f);

        // The ball turns the body to any pose and the sliders follow it.
        var body = type.GetField("body", Any);
        var heading = type.GetField("heading", Any);
        foreach (Vector3 e in new[] { new Vector3(-90f, 0f, 0f), new Vector3(30f, 70f, -50f), new Vector3(150f, -20f, 10f), new Vector3(0f, 180f, 0f) })
        {
            Quaternion to = Quaternion.Euler(e);
            type.GetMethod("SetPose", Any).Invoke(w, new object[] { to });
            var b = (Vector2)body.GetValue(w);
            Check("pose from the ball " + e, Quaternion.Angle(to, Quaternion.Euler(b.x, (float)heading.GetValue(w), b.y)) < 0.1f && Mathf.Abs(b.x) <= 180f && Mathf.Abs(b.y) <= 180f);
        }
        heading.SetValue(w, 0f);
        Pose(0f);
        touchType.GetMethod("Raise").Invoke(touch, null);
        Wait(3f);
        Check("raised hands wait beside the breasts", ((Array)Get(touch, "limbs")).Cast<object>().All(l =>
            ((Vector3)l.GetType().GetProperty("Palm").GetValue(l) - Skin((bool)Get(l, "right"))).magnitude < 0.25f));
        type.GetMethod("Restart", Any).Invoke(w, null);
    }

    // The body stands still and only the breasts swing: the drawn skin has to change, not just the bones.
    static void PictureFollowsTheBones(Type type, EditorWindow w, object sim)
    {
        type.GetField("motion", Any).SetValue(w, Enum.ToObject(type.GetNestedType("Motion", Any), 0));
        type.GetField("view", Any).SetValue(w, new Rect(0, 0, 256, 256));
        type.GetField("zoom", Any).SetValue(w, 2f);
        type.GetField("orbit", Any).SetValue(w, new Vector2(70, 10));
        Color32[] Shoot()
        {
            type.GetMethod("Draw", Any).Invoke(w, null);
            var image = (Texture)type.GetField("image", Any).GetValue(w);
            RenderTexture rt = RenderTexture.GetTemporary(256, 256, 0), active = RenderTexture.active;
            Graphics.Blit(image, rt);
            RenderTexture.active = rt;
            var t = new Texture2D(256, 256, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(rt);
            Color32[] pixels = t.GetPixels32();
            Object.DestroyImmediate(t);
            return pixels;
        }
        int Changed(Color32[] a, Color32[] b) { return a.Zip(b, (p, q) => Mathf.Abs(p.r - q.r) + Mathf.Abs(p.g - q.g) + Mathf.Abs(p.b - q.b) > 12 ? 1 : 0).Sum(); }
        type.GetMethod("Advance", Any).Invoke(w, new object[] { 20f });
        Color32[] rest = Shoot(), again = Shoot();
        Check($"still picture {Changed(rest, again)}", Changed(rest, again) == 0);
        sim.GetType().GetMethod("Push").Invoke(sim, new object[] { new Vector3(0f, 12f, 0f) });
        type.GetMethod("Advance", Any).Invoke(w, new object[] { 0.12f });
        int moved = Changed(rest, Shoot());
        Debug.Log($"MCR INFO preview picture: {moved} pixels move");
        Check($"picture moves {moved}", moved > 50);
    }

    static void PreviewLeavesTheSceneAlone()
    {
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true);
        // The window may also be open in this editor.
        int Left() { return Resources.FindObjectsOfTypeAll<GameObject>().Count(g => g.name.StartsWith("MCR_SoftPreview")); }
        int left = Left();
        using (var f = new Fixture(true))
        {
            int objects = f.root.scene.rootCount, parts = f.root.GetComponentsInChildren<Component>(true).Length;
            Mesh mesh = f.body.sharedMesh;
            var w = (EditorWindow)ScriptableObject.CreateInstance(type);
            try
            {
                type.GetField("settings", Any).SetValue(w, f.settings);
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                Check("preview ready: " + type.GetProperty("Problem", Any).GetValue(w), (bool)type.GetProperty("Ready", Any).GetValue(w));
                Check("copy left the scene", f.root.scene.rootCount == objects);
                object sim = type.GetProperty("Sim", Any).GetValue(w);
                type.GetField("motion", Any).SetValue(w, Enum.ToObject(type.GetNestedType("Motion", Any), 1));
                type.GetMethod("Advance", Any).Invoke(w, new object[] { 1.1f });
                type.GetMethod("Draw", Any).Invoke(w, null);
                Check("picture", type.GetField("image", Any).GetValue(w) as Texture != null);
                PictureFollowsTheBones(type, w, sim);
                PreviewCanBeTouched(type, w, sim);
                type.GetField("motion", Any).SetValue(w, Enum.ToObject(type.GetNestedType("Motion", Any), 1));
                type.GetMethod("Advance", Any).Invoke(w, new object[] { 1.1f });
                Check("moves", (float)sim.GetType().GetProperty("LeftAngle", Any).GetValue(sim) > 0f);
                Check("source untouched", f.body.sharedMesh == mesh && f.root.GetComponentsInChildren<Component>(true).Length == parts && f.left.localRotation == Quaternion.Euler(8, 10, 40));
                // A slider moved while the preview runs shows what a new build would give.
                f.settings.sliders.flatten = 0.6f;
                f.settings.sliders.lengthen = 1.5f;
                f.settings.sliders.squash = 0.8f;
                sim.GetType().GetMethod("Tune", new[] { typeof(SoftTuning) }).Invoke(sim, new object[] { SoftTuning.Resolve(f.settings.feel, f.settings.sliders) });
                object field = Get(Plan(f), "field"), shown = sim.GetType().GetProperty("Field").GetValue(sim);
                for (int i = 0; i < 9; i++) Check($"live amount {i}", Mathf.Abs(Amount(field, i) - Amount(shown, i)) < 1e-5f);
                Mesh live = ((SkinnedMeshRenderer)Get(type.GetProperty("Plan", Any).GetValue(w), "body")).sharedMesh, made = f.Build().GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Body").sharedMesh;
                object range = Get(type.GetProperty("Plan", Any).GetValue(w), "range");
                var a = new Vector3[live.vertexCount];
                var b = new Vector3[made.vertexCount];
                for (int i = 0; i < 9; i++)
                {
                    string shape = "MCR_Soft_" + Enum.ToObject(ShapeType, i);
                    live.GetBlendShapeFrameVertices(live.GetBlendShapeIndex(shape), 0, a, null, null);
                    made.GetBlendShapeFrameVertices(made.GetBlendShapeIndex(shape), 0, b, null, null);
                    float share = Amount(shown, i) / (float)range.GetType().GetProperty("Item").GetValue(range, new object[] { Enum.ToObject(ShapeType, i) });
                    Check($"live {shape}", share > 0f && share <= 1f && a.Zip(b, (p, q) => (p * share - q).magnitude).Max() < 1e-5f);
                }
                objects = f.root.scene.rootCount;
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                Check("rebuild", (bool)type.GetProperty("Ready", Any).GetValue(w) && f.root.scene.rootCount == objects);
            }
            finally { Object.DestroyImmediate(w); }
            Check("nothing left behind", Left() == left);
        }
    }

    // Real mouse events: the ball in the corner and the right button turn the body, so that gravity pulls another way.
    static void MouseTurnsTheBody()
    {
        if (Application.isBatchMode) return;
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true);
        using (var f = new Fixture(true))
        {
            var w = (EditorWindow)ScriptableObject.CreateInstance(type);
            try
            {
                type.GetField("settings", Any).SetValue(w, f.settings);
                w.position = new Rect(60, 60, 1100, 700);
                w.ShowUtility();
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                object host = typeof(EditorWindow).GetField("m_Parent", Any).GetValue(w), sim = type.GetProperty("Sim", Any).GetValue(w);
                for (int i = 0; i < 2; i++) host.GetType().GetMethod("RepaintImmediately", Any, null, Type.EmptyTypes, null).Invoke(host, null);
                var view = (Rect)type.GetField("view", Any).GetValue(w);
                void Wait(float seconds) { type.GetMethod("Advance", Any).Invoke(w, new object[] { seconds }); }
                Vector2 Body() { return (Vector2)type.GetField("body", Any).GetValue(w); }
                Vector2 Orbit() { return (Vector2)type.GetField("orbit", Any).GetValue(w); }
                Vector3 Down() { return (Vector3)sim.GetType().GetField("down", Any).GetValue(sim); }
                void Send(EventType t, Vector2 at, Vector2 by, int button) { w.SendEvent(new Event { type = t, mousePosition = at, delta = by, button = button, clickCount = t == EventType.MouseDown ? 1 : 0 }); }
                void Pull(Vector2 from, Vector2 by, int button)
                {
                    type.GetField("body", Any).SetValue(w, Vector2.zero);
                    type.GetField("heading", Any).SetValue(w, 0f);
                    type.GetField("orbit", Any).SetValue(w, new Vector2(0f, 5f));
                    Wait(3f);
                    Send(EventType.MouseMove, from, Vector2.zero, 0);
                    Send(EventType.MouseDown, from, Vector2.zero, button);
                    for (int i = 1; i <= 20; i++) { Send(EventType.MouseDrag, from + i / 20f * by, by / 20f, button); Wait(1f / 60f); }
                    Send(EventType.MouseUp, from + by, Vector2.zero, button);
                    Wait(0.5f);
                }
                var ball = new Vector2(view.xMax - 95f, view.yMax - 115f);
                var empty = new Vector2(view.x + 30f, view.y + 60f);
                Pull(ball + new Vector2(20f, 20f), new Vector2(0f, 100f), 0);
                Check($"the ball turns the body {Body()} {Down()}", Body().magnitude > 40f && Down().y > -0.8f && Orbit() == new Vector2(0f, 5f));
                Pull(empty, new Vector2(0f, 180f), 1);
                Check($"the right button turns the body {Body()} {Down()}", Mathf.Abs(Body().x) > 80f && Mathf.Abs(Down().z) > 0.9f && Orbit() == new Vector2(0f, 5f));
                Pull(empty, new Vector2(0f, 60f), 0);
                Check($"the left button turns the view {Body()} {Orbit()}", Body() == Vector2.zero && Orbit().y > 30f && Down().y < -0.99f);
            }
            finally { w.Close(); }
        }
    }

    // ------------------------------------------------------------------ both breasts, arms and hands on dressed skin

    // Hems and frills are made of triangles about a millimeter wide, and a mesh may be made in any unit.
    static void SmallTrianglesHaveNormals()
    {
        foreach (float unit in new[] { 1f, 0.01f, 100f })
            foreach (float edge in new[] { 0.0002f, 0.001f, 0.01f })
            {
                const int n = 12;
                float radius = 20f * edge * unit;
                var v = new Vector3[n * n];
                var wrong = new Vector3[n * n];
                var t = new List<int>();
                for (int i = 0; i < v.Length; i++)
                {
                    float x = (i % n - 5.5f) * edge * unit, y = (i / n - 5.5f) * edge * unit;
                    v[i] = new Vector3(x, y, Mathf.Sqrt(radius * radius - x * x - y * y));
                    wrong[i] = Vector3.down;
                    if (i % n < n - 1 && i / n < n - 1) t.AddRange(new[] { i, i + 1, i + n, i + 1, i + n + 1, i + n });
                }
                var mesh = new Mesh { vertices = v, triangles = t.ToArray() };
                try
                {
                    Vector3[] made = SmoothNormalBaker.ComputeWeldedSmoothNormals(mesh, v, wrong);
                    float worst = 0f;
                    for (int i = 0; i < v.Length; i++) worst = Mathf.Max(worst, Mathf.Abs(made[i].magnitude - 1f) > 1e-3f ? 180f : Vector3.Angle(made[i], v[i]));
                    Check($"normals of {1000f * edge} mm triangles, unit {unit}: {worst:F1} degrees off", worst < 5f);
                }
                finally { Object.DestroyImmediate(mesh); }
            }
    }

    // Along the edge of what lies on top the depth would jump, and the skin below would be torn apart there.
    static void DepthOfLayersIsEven()
    {
        foreach (float size in new[] { 1f, 0.4f })
            using (var f = new Fixture(true))
            {
                Shader shader = Shader.Find("Macaron/lilToon");
                f.body.sharedMaterial = f.Own(new Material(shader) { name = "Skin" });
                f.cloth.sharedMaterial = f.Own(new Material(shader) { name = "Cloth" });
                f.root.transform.localScale = size * Vector3.one;
                Half(f.cloth);
                SkinnedMeshRenderer body = f.Build().GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Body");
                var uv = new List<Vector2>();
                body.sharedMesh.GetUVs(6, uv);
                float Depth(int v) { return 0.00025f * (Mathf.RoundToInt(0.25f * uv[v].y) % 64); }
                Vector3[] at = body.sharedMesh.vertices;
                int[] t = body.sharedMesh.triangles;
                float steepest = 0f, deepest = 0f;
                for (int i = 0; i < t.Length; i++)
                {
                    int a = t[i], b = t[i % 3 == 2 ? i - 2 : i + 1];
                    deepest = Mathf.Max(deepest, Depth(a));
                    steepest = Mathf.Max(steepest, (Mathf.Abs(Depth(a) - Depth(b)) - 0.00026f) / (at[a] - at[b]).magnitude);
                }
                Check($"size {size}: the cloth lies on the skin {1000f * deepest:F2} mm", deepest > 0.0015f);
                Check($"size {size}: no jumps {steepest:F2}", steepest <= 0.51f);
            }
    }

    // Only the left part of a patch, so its edge lies on the breast.
    static void Half(SkinnedMeshRenderer r, float beyond = 0f)
    {
        Mesh mesh = r.sharedMesh;
        Vector3[] v = mesh.vertices;
        int[] t = mesh.triangles;
        mesh.triangles = Enumerable.Range(0, t.Length / 3).Where(i => beyond > 0f ? v[t[3 * i]].x > beyond : v[t[3 * i]].x < -0.045f).SelectMany(i => new[] { t[3 * i], t[3 * i + 1], t[3 * i + 2] }).ToArray();
    }

    // What the shader is told about the skin between the breasts. Hair or a pendant in front of them is not part of it.
    static void ValleyIsFound()
    {
        float[] Read(Action<Fixture> change)
        {
            using (var f = new Fixture(true))
            {
                Shader shader = Shader.Find("Macaron/lilToon");
                f.body.sharedMaterial = f.Own(new Material(shader) { name = "Skin" });
                f.cloth.gameObject.SetActive(false);
                change?.Invoke(f);
                object inner = Get(Plan(f), "inner");
                Check("measured", inner != null);
                float half = (float)Get(inner, "half");
                var values = new List<float>();
                foreach (string what in new[] { "Distance", "OpenAt" })
                    foreach (bool right in new[] { false, true })
                        for (int y = -2; y <= 2; y++)
                            for (int z = -2; z <= 2; z++)
                                values.Add((float)inner.GetType().GetMethod(what, Any).Invoke(inner, new object[] { right, 0.12f * y * half, 0.12f * z * half }));
                return values.ToArray();
            }
        }
        float[] alone = Read(null);
        Check("both sides alike", Enumerable.Range(0, 25).All(i => Mathf.Abs(alone[i] - alone[i + 25]) < 0.001f));
        Check("finite", alone.All(x => !float.IsNaN(x) && !float.IsInfinity(x)));
        Check($"a valley {alone[62]:F2}", alone[62] > 0.5f);
        float[] pendant = Read(f =>
        {
            SkinnedMeshRenderer tie = f.Patch("Tie", 24, 0.07f, 0f);
            tie.sharedMaterial = f.body.sharedMaterial;
        });
        Check("what hangs in front of it changes nothing", alone.Zip(pendant, (a, b) => Mathf.Abs(a - b)).Max() < 1e-4f);
    }

    // Writes the place of every vertex after Skin Press into a texture, with the shader code of the package.
    static Shader Pressing()
    {
        Shader look = Shader.Find("Macaron/lilToon");
        var names = new HashSet<string>();
        var values = new System.Text.StringBuilder();
        for (int i = 0; i < look.GetPropertyCount(); i++)
        {
            string name = look.GetPropertyName(i);
            var kind = look.GetPropertyType(i);
            if (!name.StartsWith("_MCR_") || kind == UnityEngine.Rendering.ShaderPropertyType.Texture || !names.Add(name)) continue;
            values.Append(kind == UnityEngine.Rendering.ShaderPropertyType.Color || kind == UnityEngine.Rendering.ShaderPropertyType.Vector ? "float4 " : "float ").Append(name).Append("; ");
        }
        foreach (string name in new[] { "_MCR_Active", "_MCR_AdjActive", "_MCR_AdjLocalOnly", "_MCR_IndentAdjActive", "_MCR_IndentUV6Ready", "_MCR_LocalOnly", "_MCR_UzuIsLocal" })
            if (names.Add(name)) values.Append("float ").Append(name).Append("; ");
        return ShaderUtil.CreateShaderAsset(@"Shader ""Hidden/MCR_SoftPhysicsChecks""
{
    Properties { _MCR_IndentMask ("""", 2D) = ""white"" {} _MCR_GlobalMask ("""", 2D) = ""white"" {} _MCR_IndentBreastShape ("""", 2D) = ""black"" {} }
    SubShader { Pass {
        Cull Off ZWrite Off ZTest Always Blend Off
        CGPROGRAM
        #pragma target 5.0
        #pragma vertex vert
        #pragma fragment frag
        #define _MCR_INDENT_ON 1
        #define _MCR_INDENT_BREAST_ON 1
        #include ""UnityCG.cginc""
        " + values + @"
        float4 _MCR_GlobalMask_ST; float4x4 _TestMatrix, _TestInverse; float4 _TestSize;
        float4x4 _VRChatContact_Transforms_MCR_Indent[9]; float4 _VRChatContact_Data_MCR_Indent[9];
        float4x4 _VRChatContact_Transforms_MCR_SoftPair[9]; float4 _VRChatContact_Data_MCR_SoftPair[9];
        Texture2D _MCR_GlobalMask, _MCR_IndentMask, _MCR_IndentBreastShape; SamplerState mcr_linear_repeat_sampler;
        #define lil_sampler_linear_repeat mcr_linear_repeat_sampler
        #define LIL_SAMPLE_2D_LOD(t,s,u,l) t.SampleLevel(s,u,l)
        #define LIL_COMMON_INCLUDED 1
        #define LIL_MATRIX_M _TestMatrix
        float4x4 _TestView, _TestProj; float _TestStep, _TestShow; float4 _TestCorners, _TestSides;
        #define LIL_MATRIX_V _TestView
        #define LIL_MATRIX_P _TestProj
        struct lilFragData { float3 N,origN,L,V,reflectionN,matcapN,matcap2ndN; float3x3 TBN,cameraMatrix; float ln,nvabs,nv; float2 uvRim,uvMat,uvMain; };
        float3 lilTransformOStoWS(float3 p) { return mul(_TestMatrix, float4(p, 1)).xyz; }
        float3 lilTransformWStoOS(float3 p) { return mul(_TestInverse, float4(p, 1)).xyz; }
        float3 lilTransformNormalOStoWS(float3 n, bool b) { return normalize(mul(n, (float3x3)_TestInverse)); }
        #include ""Assets/!Macaron_edit/lilMCR/mcr_indent.hlsl""
        struct A { float4 p : POSITION; float3 n : NORMAL; float4 t : TANGENT; float2 uv : TEXCOORD0; float2 uv6 : TEXCOORD6; uint id : SV_VertexID; };
        struct V { float4 p : SV_Position; float4 w : TEXCOORD0; float size : PSIZE; };
        V vert(A i)
        {
            float shade = 0.0;
            float4 p = i.p; float3 n = i.n; float4 t = i.t;
            MCR_INDENT_UV6_NOW(i.uv6)
            Macaron_IndentOS(p, n, t, i.uv6, i.uv, true, shade);
            V o;
            o.w = float4(lilTransformOStoWS(p.xyz), i.id + 1.0);
            if(_TestCorners.w > 0.5)
            {
                float3 bary = float3(0.25, 0.5, 0.25);
                i.uv6.x = dot(_TestSides.xyz, bary);
                MCR_INDENT_UV6_TRI(i.uv6.y, float2(_TestSides.x, _TestCorners.x), float2(_TestSides.y, _TestCorners.y), float2(_TestSides.z, _TestCorners.z), bary)
            }
            if(_TestStep > 0.5) MCR_IndentStepBack(o.w.xyz, i.uv6);
            if(_TestShow > 0.5) o.w.xyz = float3(i.uv6, 0.0);
            float2 at = (float2(i.id % (uint)_TestSize.x, i.id / (uint)_TestSize.x) + 0.5) / _TestSize.xy * 2.0 - 1.0;
            #if UNITY_UV_STARTS_AT_TOP
                at.y = -at.y;
            #endif
            o.p = float4(at, 0.5, 1.0);
            o.size = 1.0;
            return o;
        }
        float4 frag(V i) : SV_Target { return i.w; }
        ENDCG
    } }
}", false);
    }

    /// <summary>World places of all vertices of a renderer of the preview, before and after Skin Press. With a camera: where the
    /// depth of the skin is drawn for it. With corners: as a point of a tessellated triangle that has these
    /// three values in UV6.y, and in UV6.x those of sides. With worn, the numbers of the switched clothes: what is left of UV6
    /// instead of the places.</summary>
    static void Pressed(Shader shader, SkinnedMeshRenderer r, out Vector3[] before, out Vector3[] after, Matrix4x4? view = null, Matrix4x4? projection = null, Vector3? corners = null, Vector3 sides = default, Vector4[] worn = null)
    {
        Material from = r.sharedMaterials.First(m => m != null && m.IsKeywordEnabled("_MCR_INDENT_BREAST_ON"));
        var material = new Material(shader);
        Mesh baked = new Mesh(), points = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        RenderTexture active = RenderTexture.active, rt = null;
        Texture2D read = null;
        try
        {
            for (int i = 0; i < from.shader.GetPropertyCount(); i++)
            {
                string name = from.shader.GetPropertyName(i);
                if (!name.StartsWith("_MCR_")) continue;
                switch (from.shader.GetPropertyType(i))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color: material.SetVector(name, from.GetColor(name)); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector: material.SetVector(name, from.GetVector(name)); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Texture: if (name == "_MCR_IndentBreastShape") material.SetTexture(name, from.GetTexture(name)); break;
                    default: material.SetFloat(name, from.GetFloat(name)); break;
                }
            }
            r.BakeMesh(baked, true);
            int n = baked.vertexCount;
            const int width = 256;
            int height = (n + width - 1) / width;
            points.vertices = baked.vertices;
            points.normals = baked.normals;
            points.tangents = baked.tangents;
            foreach (int channel in new[] { 0, 6 })
            {
                var uv = new List<Vector2>();
                r.sharedMesh.GetUVs(channel, uv);
                points.SetUVs(channel, uv);
            }
            points.SetIndices(Enumerable.Range(0, n).ToArray(), MeshTopology.Points, 0);
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            for (int i = 0; worn != null && i < worn.Length; i++) material.SetVector("_MCR_IndentSwitched" + i, worn[i]);
            material.SetFloat("_TestShow", worn != null ? 1f : 0f);
            foreach (string x in worn != null ? new string[0] : new[] { "MCR_Indent", "MCR_SoftPair" })
            {
                material.SetMatrixArray("_VRChatContact_Transforms_" + x, block.GetMatrixArray("_VRChatContact_Transforms_" + x));
                material.SetVectorArray("_VRChatContact_Data_" + x, block.GetVectorArray("_VRChatContact_Data_" + x));
            }
            Matrix4x4 place = r.transform.localToWorldMatrix;
            material.SetMatrix("_TestMatrix", place);
            material.SetMatrix("_TestInverse", place.inverse);
            material.SetVector("_TestSize", new Vector4(width, height));
            material.SetFloat("_TestStep", view.HasValue ? 1f : 0f);
            material.SetMatrix("_TestView", view ?? Matrix4x4.identity);
            material.SetMatrix("_TestProj", projection ?? Matrix4x4.identity);
            Vector3 three = corners ?? Vector3.zero;
            material.SetVector("_TestCorners", new Vector4(three.x, three.y, three.z, corners.HasValue ? 1f : 0f));
            material.SetVector("_TestSides", sides);
            rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            RenderTexture.active = rt;
            GL.Clear(false, true, Color.clear);
            Check("the shader draws", material.SetPass(0));
            Graphics.DrawMeshNow(points, Matrix4x4.identity);
            read = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
            read.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            Color[] c = read.GetPixels();
            bool flip = Mathf.RoundToInt(c[0].a) != 1;
            before = baked.vertices.Select(p => place.MultiplyPoint3x4(p)).ToArray();
            after = new Vector3[n];
            for (int v = 0; v < n; v++)
            {
                Color p = c[(flip ? height - 1 - v / width : v / width) * width + v % width];
                if (Mathf.RoundToInt(p.a) != v + 1) throw new Exception($"read back {r.name} {v}: {p.a}");
                after[v] = new Vector3(p.r, p.g, p.b);
            }
        }
        finally
        {
            RenderTexture.active = active;
            if (rt != null) RenderTexture.ReleaseTemporary(rt);
            foreach (Object o in new Object[] { read, material, baked, points }) if (o != null) Object.DestroyImmediate(o);
        }
    }

    // Both breasts held against each other, evenly and not, on chests of several shapes. Nothing may tear, turn over or stand
    // out as a lump, a part of the skin in the middle has to give way, and even pressing looks the same on both sides.
    static void PressedSkinStaysWhole()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true);
        Shader shader = Pressing(), look = Shader.Find("Macaron/lilToon");
        Check("test shader: " + string.Join(" / ", ShaderUtil.GetShaderMessages(shader).Select(m => m.message)), !ShaderUtil.ShaderHasError(shader));
        try
        {
            int pressed = 0;
            var seen = new List<string>();
            // As it is, wider apart, one side higher, a small avatar, clothes whose edge lies on the breast.
            for (int shape = 0; shape < 5; shape++)
                using (var f = new Fixture(true))
                {
                    if (shape == 1) { f.left.localPosition -= 0.008f * Vector3.right; f.right.localPosition += 0.008f * Vector3.right; }
                    if (shape == 2) f.right.localPosition += 0.012f * Vector3.up;
                    if (shape == 3) f.root.transform.localScale = 0.4f * Vector3.one;
                    if (shape == 4) Half(f.cloth);
                    f.body.sharedMaterial = f.Own(new Material(look) { name = "Skin" });
                    f.cloth.sharedMaterial = f.Own(new Material(look) { name = "Cloth" });
                    float size = f.root.transform.localScale.x;
                    var w = (EditorWindow)ScriptableObject.CreateInstance(type);
                    try
                    {
                        type.GetField("settings", Any).SetValue(w, f.settings);
                        type.GetMethod("Rebuild", Any).Invoke(w, null);
                        Check("preview ready: " + type.GetProperty("Problem", Any).GetValue(w), (bool)type.GetProperty("Ready", Any).GetValue(w));
                        object sim = type.GetProperty("Sim", Any).GetValue(w), plan = type.GetProperty("Plan", Any).GetValue(w);
                        var chest = (Transform)Get(plan, "chest");
                        void Wait(float seconds) { type.GetMethod("Advance", Any).Invoke(w, new object[] { seconds }); }
                        Vector3 Weight(bool right) { return (Vector3)sim.GetType().GetMethod("Weight").Invoke(sim, new object[] { right }); }
                        void Grab(bool right, Vector3 at) { sim.GetType().GetMethod("Grab").Invoke(sim, new object[] { right, at }); }
                        Wait(2f);
                        Vector3 left = Weight(false), other = Weight(true), across = chest.right;
                        foreach (Vector2 mm in new[] { Vector2.zero, new Vector2(20f, 20f), new Vector2(40f, 40f), new Vector2(60f, 60f), new Vector2(0f, 90f), new Vector2(90f, 0f), new Vector2(70f, 30f), new Vector2(-20f, 100f) })
                        {
                            for (int i = 1; i <= 10; i++)
                            {
                                Grab(false, left + 0.0001f * i * mm.x * size * across);
                                Grab(true, other - 0.0001f * i * mm.y * size * across);
                                Wait(1f / 30f);
                            }
                            Wait(0.7f);
                            foreach (Renderer x in (System.Collections.IEnumerable)type.GetField("dents", Any).GetValue(w).GetType().GetProperty("Renderers").GetValue(type.GetField("dents", Any).GetValue(w)))
                            {
                                var r = (SkinnedMeshRenderer)x;
                                string label = $"shape {shape}, held {mm.x} {mm.y}, {r.name}: ";
                                Pressed(shader, r, out Vector3[] before, out Vector3[] after);
                                before = before.Select(p => chest.InverseTransformPoint(p)).ToArray();
                                after = after.Select(p => chest.InverseTransformPoint(p)).ToArray();
                                int[] t = r.sharedMesh.triangles;
                                float longest = 0f, front = 0f, most = 0f;
                                int turned = 0;
                                for (int i = 0; i < t.Length; i += 3)
                                {
                                    float was = 0f, now = 0f;
                                    for (int e = 0; e < 3; e++)
                                    {
                                        int a = t[i + e], b = t[i + (e + 1) % 3];
                                        was = Mathf.Max(was, (before[a] - before[b]).magnitude);
                                        now = Mathf.Max(now, (after[a] - after[b]).magnitude);
                                    }
                                    longest = Mathf.Max(longest, now / Mathf.Max(was, 0.001f));
                                    Vector3 old = Vector3.Cross(before[t[i + 1]] - before[t[i]], before[t[i + 2]] - before[t[i]]), made = Vector3.Cross(after[t[i + 1]] - after[t[i]], after[t[i + 2]] - after[t[i]]);
                                    if (Vector3.Angle(old, made) > 100f) turned++;
                                }
                                for (int v = 0; v < before.Length; v++)
                                {
                                    Check(label + "finite", !float.IsNaN(after[v].x + after[v].y + after[v].z));
                                    front = Mathf.Max(front, after[v].z);
                                    most = Mathf.Max(most, before[v].z);
                                }
                                float moved = before.Zip(after, (p, q) => (p - q).magnitude).Max();
                                // How far both sides are through each other, row by row and depth by depth.
                                float Through(Vector3[] at)
                                {
                                    float far = float.NegativeInfinity;
                                    for (int j = 0; r.name == "Body" && j < 41; j++)
                                        for (float z = 0.07f; z < 0.13f; z += 0.002f)
                                        {
                                            float inner = float.NegativeInfinity, facing = float.PositiveInfinity;
                                            for (int i = 0; i < 40; i++)
                                            {
                                                Vector3 a = at[j * 41 + i], b = at[j * 41 + i + 1];
                                                if (i == 19 || i == 20 || a.z < z == b.z < z) continue;
                                                float x = Mathf.Lerp(a.x, b.x, (z - a.z) / (b.z - a.z));
                                                if (i < 19) inner = Mathf.Max(inner, x); else facing = Mathf.Min(facing, x);
                                            }
                                            far = Mathf.Max(far, inner - facing);
                                        }
                                    return float.IsInfinity(far) ? 0f : far;
                                }
                                float crossed = Through(before), left0 = Through(after);
                                if (r.name == "Body") seen.Add($"{shape}/{mm.x}/{mm.y}: {1000f * crossed:F1}>{1000f * left0:F1} {longest:F2} {1000f * (front - most):F1}");
                                // Far apart and stretched by the strongest feel, the tips meet a little before the marks tell the shader.
                                if (crossed > 0.004f && shape != 1) { pressed++; Check(label + $"pressed, not only pushed through {1000f * crossed:F1} -> {1000f * left0:F1} mm", left0 < 0.6f * crossed); }
                                Check(label + $"nothing torn {longest:F2}", longest < 2.2f);
                                Check(label + $"nothing turned over {turned}", turned == 0);
                                Check(label + $"no lump in front {1000f * (front - most):F1} mm", front - most < 0.004f);
                                Check(label + $"moved {1000f * moved:F1} mm", mm == Vector2.zero ? moved < 0.0015f : moved < 0.04f);
                                // The patch of skin is the same on both sides, vertex by vertex.
                                if (shape != 0 && shape != 3 || mm.x != mm.y || r.name != "Body") continue;
                                float uneven = 0f;
                                for (int j = 0; j < 41; j++)
                                    for (int i = 0; i < 20; i++)
                                    {
                                        Vector3 a = after[j * 41 + i] - before[j * 41 + i], b = after[j * 41 + 40 - i] - before[j * 41 + 40 - i];
                                        uneven = Mathf.Max(uneven, (a - new Vector3(-b.x, b.y, b.z)).magnitude);
                                    }
                                Check(label + $"the same on both sides {1000f * uneven:F2} mm", uneven < 0.0025f);
                            }
                            foreach (bool right in new[] { false, true }) sim.GetType().GetMethod("Let").Invoke(sim, new object[] { right });
                            Wait(3f);
                        }
                    }
                    finally { Object.DestroyImmediate(w); }
                }
            Debug.Log("MCR INFO pressed skin: " + string.Join(", ", seen));
            Check($"they really met {pressed}", pressed >= 8);
        }
        finally { Object.DestroyImmediate(shader); }
    }

    // Skin under clothes steps back from the camera when a breast is far from its place or an arm dents it, straight along the
    // line of sight, further than the clothes do. At rest, and where nothing lies on it, it stays where it is.
    static void CoveredSkinStepsBack()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true);
        Shader shader = Pressing(), look = Shader.Find("Macaron/lilToon");
        Check("test shader: " + string.Join(" / ", ShaderUtil.GetShaderMessages(shader).Select(m => m.message)), !ShaderUtil.ShaderHasError(shader));
        try
        {
            foreach (float size in new[] { 1f, 0.4f })
                using (var f = new Fixture(true))
                {
                    f.root.transform.localScale = size * Vector3.one;
                    SkinnedMeshRenderer coat = f.Patch("Coat", 24, 0.008f, 0.7f), dress = f.Patch("Dress", 24, 0.012f, 0.7f);
                    // The coat and the shirt leave the right side bare. The dress would cover it, but is put away.
                    foreach (SkinnedMeshRenderer r in new[] { f.cloth, coat }) Half(r);
                    f.body.sharedMaterial = f.Own(new Material(look) { name = "Skin" });
                    dress.enabled = false;
                    f.cloth.sharedMaterial = coat.sharedMaterial = dress.sharedMaterial = f.Own(new Material(look) { name = "Cloth" });
                    var w = (EditorWindow)ScriptableObject.CreateInstance(type);
                    try
                    {
                        type.GetField("settings", Any).SetValue(w, f.settings);
                        type.GetMethod("Rebuild", Any).Invoke(w, null);
                        Check("preview ready: " + type.GetProperty("Problem", Any).GetValue(w), (bool)type.GetProperty("Ready", Any).GetValue(w));
                        object sim = type.GetProperty("Sim", Any).GetValue(w), plan = type.GetProperty("Plan", Any).GetValue(w), dents = type.GetField("dents", Any).GetValue(w);
                        var chest = (Transform)Get(plan, "chest");
                        var all = ((System.Collections.IEnumerable)dents.GetType().GetProperty("Renderers").GetValue(dents)).Cast<SkinnedMeshRenderer>().ToArray();
                        void Wait(float seconds) { type.GetMethod("Advance", Any).Invoke(w, new object[] { seconds }); }
                        Vector3 middle = chest.TransformPoint(new Vector3(0f, 0.05f, 0.1f));
                        // In front, from the side with perspective, as in a mirror, and without perspective.
                        var eyes = new List<(string name, Matrix4x4 view, Matrix4x4 projection, Vector3 at, bool flat)>();
                        Matrix4x4 wide = Matrix4x4.Perspective(60f, 1f, 0.01f, 100f), flat = Matrix4x4.Ortho(-1f, 1f, -1f, 1f, 0.01f, 100f);
                        void Eye(string name, Vector3 local, Matrix4x4 projection, bool mirrored)
                        {
                            Vector3 at = chest.TransformPoint(local);
                            Matrix4x4 view = Matrix4x4.Scale(new Vector3(mirrored ? -1f : 1f, 1f, -1f)) * Matrix4x4.TRS(at, Quaternion.LookRotation(middle - at), Vector3.one).inverse;
                            eyes.Add((name, view, projection, at, projection.m33 > 0.5f));
                        }
                        Eye("front", new Vector3(0f, 0.05f, 0.8f), wide, false);
                        Eye("side", new Vector3(0.5f, 0.3f, 0.5f), wide, false);
                        Eye("mirror", new Vector3(-0.3f, 0f, 0.6f), wide, true);
                        Eye("flat", new Vector3(0.2f, 0.05f, 0.8f), flat, false);

                        // The longest step of each renderer, seen from every camera.
                        Dictionary<string, float> Steps(string what)
                        {
                            var most = new Dictionary<string, float>();
                            foreach (SkinnedMeshRenderer r in all)
                            {
                                var uv = new List<Vector2>();
                                r.sharedMesh.GetUVs(6, uv);
                                Pressed(shader, r, out _, out Vector3[] at);
                                most[r.name] = 0f;
                                foreach (var eye in eyes)
                                {
                                    Pressed(shader, r, out _, out Vector3[] drawn, eye.view, eye.projection);
                                    Vector3 ahead = (middle - eye.at).normalized;
                                    float sideways = 0f, forward = 0f, bare = 0f;
                                    for (int v = 0; v < at.Length; v++)
                                    {
                                        Vector3 step = drawn[v] - at[v], sight = eye.flat ? ahead : (at[v] - eye.at).normalized;
                                        most[r.name] = Mathf.Max(most[r.name], step.magnitude);
                                        forward = Mathf.Max(forward, -Vector3.Dot(step, sight));
                                        sideways = Mathf.Max(sideways, Vector3.Cross(step, sight).magnitude);
                                        if (uv[v].y <= 1f || uv[v].y > 192f || Mathf.Abs(Mathf.Abs(uv[v].x) - 4f) < 2f) bare = Mathf.Max(bare, step.magnitude);     // an arm: 4
                                    }
                                    string label = $"size {size}, {what}, {r.name}, {eye.name}: ";
                                    Check(label + $"nothing on the screen moves {1000f * sideways:F4} mm", sideways < 5e-6f);
                                    Check(label + $"never closer {1000f * forward:F4} mm", forward < 5e-6f);
                                    Check(label + $"bare skin and arms stay {1000f * bare:F4} mm", bare < 1e-6f);
                                }
                            }
                            return most;
                        }

                        Check("three layers and one put away", all.Length == 4);
                        var under = new List<Vector2>();
                        all.First(r => r.name == "Body").sharedMesh.GetUVs(6, under);
                        Check("the dress is known", under.Count(p => p.y > 192f) > 50 && under.Count(p => p.y > 1f && p.y < 192f) > 50);
                        float Step(string name) { return all.First(r => r.name == name).sharedMaterials.First(m => m.IsKeywordEnabled("_MCR_INDENT_BREAST_ON")).GetVector("_MCR_IndentBreastFrame").w; }
                        Check($"clothes step less than skin {Step("Shirt")} {Step("Body")}", Step("Shirt") > 0f && Step("Shirt") < 0.5f * Step("Body"));
                        Wait(2f);
                        foreach (var x in Steps("rest")) Check($"size {size}: {x.Key} stays at rest {1000f * x.Value:F4} mm", x.Value == 0f);

                        Vector3 home = (Vector3)sim.GetType().GetMethod("Weight").Invoke(sim, new object[] { false });
                        float last = 0f;
                        foreach (float mm in new[] { 30f, 90f })
                        {
                            for (int i = 1; i <= 15; i++)
                            {
                                sim.GetType().GetMethod("Grab").Invoke(sim, new object[] { false, home + 0.001f * mm * i / 15f * size * chest.right });
                                Wait(1f / 30f);
                            }
                            Wait(0.7f);
                            Dictionary<string, float> far = Steps($"pulled {mm}");
                            Debug.Log($"MCR INFO steps, size {size}, pulled {mm}: " + string.Join(", ", far.Select(x => $"{x.Key} {1000f * x.Value:F2} mm")));
                            Check($"size {size}: further away, further back", far["Body"] > last + 0.0005f * size);
                            Check($"size {size}: the shirt goes less far", far["Shirt"] > 0f && far["Shirt"] < 0.5f * far["Body"]);
                            Check($"size {size}: the outermost layer stays", far["Coat"] == 0f);
                            Check($"size {size}: not without end {1000f * far["Body"]:F1} mm", far["Body"] < 0.045f * size);
                            last = far["Body"];
                        }
                        // Between bare skin (256 more) and skin that nothing lies above, everything is bare.
                        float Between(Vector3 corners, Vector3 sides = default)
                        {
                            SkinnedMeshRenderer r = all.First(x => x.name == "Body");
                            Pressed(shader, r, out _, out Vector3[] at);
                            Pressed(shader, r, out _, out Vector3[] drawn, eyes[0].view, eyes[0].projection, corners, sides);
                            return at.Select((x, v) => (x - drawn[v]).magnitude).Max();
                        }
                        Check($"size {size}: tessellated bare skin stays", Between(new Vector3(304f, 0f, 0f)) == 0f && Between(new Vector3(0f, 264f, 304f)) == 0f);
                        float clothed = Between(new Vector3(24f, 24f, 24f)), partly = Between(new Vector3(24f, 304f, 24f));
                        Check($"size {size}: tessellated skin steps as far as it is clothed {1000f * clothed:F2} {1000f * partly:F2} mm", clothed > 0.001f * size && Mathf.Abs(partly - 0.5f * clothed) < 0.02f * clothed);
                        // 4 in UV6.x marks an arm, but halfway between two shares it means nothing.
                        float shares = Between(new Vector3(24f, 24f, 24f), new Vector3(8f, 0f, 8f)), arm = Between(new Vector3(24f, 24f, 24f), new Vector3(0f, 4f, 0f)), arms = Between(new Vector3(24f, 24f, 24f), new Vector3(-4f, -4f, -4f));
                        Check($"size {size}: between two shares it steps too, and with an arm among the corners half as far {1000f * shares:F2} {1000f * arm:F2} {1000f * arms:F2} mm", Mathf.Abs(shares - clothed) < 0.05f * clothed && Mathf.Abs(arm - 0.5f * clothed) < 0.05f * clothed && arms == 0f);
                        sim.GetType().GetMethod("Let").Invoke(sim, new object[] { false });
                        Wait(4f);
                        foreach (var x in Steps("let go")) Check($"size {size}: {x.Key} comes back {1000f * x.Value:F4} mm", x.Value < 0.0003f * size);

                        // A hand pressed into the breast in front of it.
                        object touch = type.GetProperty("Touch", Any).GetValue(w);
                        object limb = ((Array)Get(touch, "limbs")).Cast<object>().First(l => !(bool)Get(l, "right"));
                        Vector3 hand = (Vector3)limb.GetType().GetProperty("Palm").GetValue(limb), skin = (Vector3)sim.GetType().GetMethod("Skin").Invoke(sim, new object[] { false });
                        object[] Front(Vector3 p) { return new object[] { new Ray(p + chest.forward, -chest.forward), -chest.forward }; }
                        Check("takes the hand", (bool)touch.GetType().GetMethod("Take").Invoke(touch, Front(hand)));
                        for (int i = 1; i <= 90; i++)
                        {
                            touch.GetType().GetMethod("Aim").Invoke(touch, Front(Vector3.Lerp(hand, skin, i / 60f)));
                            Wait(1f / 60f);
                        }
                        touch.GetType().GetMethod("Press").Invoke(touch, new object[] { 0.03f * size });
                        Wait(1f);
                        Dictionary<string, float> held = Steps("hand");
                        Debug.Log($"MCR INFO steps, size {size}, hand: " + string.Join(", ", held.Select(x => $"{x.Key} {1000f * x.Value:F2} mm")));
                        Check($"size {size}: a hand lets the skin step back {1000f * held["Body"]:F2} mm", held["Body"] > 0.0005f * size && held["Coat"] == 0f);
                    }
                    finally { Object.DestroyImmediate(w); }
                }
        }
        finally { Object.DestroyImmediate(shader); }
    }

    // Clothes that a menu takes off and puts on: by the object, by an object above it, by the renderer. In every combination the skin
    // and what lies between has to know what covers it, exactly as an avatar that was built in these clothes.
    static void ClothesComeOffInGame()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        Shader shader = Pressing(), look = Shader.Find("Macaron/lilToon");
        Check("test shader: " + string.Join(" / ", ShaderUtil.GetShaderMessages(shader).Select(m => m.message)), !ShaderUtil.ShaderHasError(shader));
        // What is worn when the avatar is built: shirt, outfit, its dress, coat.
        bool[] start = { true, true, true, false };
        // -1: before any animation has run.
        bool[] Worn(int n) => n < 0 ? start : Enumerable.Range(0, 4).Select(i => (n >> i & 1) != 0).ToArray();
        Fixture Dressed(bool[] worn)
        {
            var f = new Fixture(true);
            SkinnedMeshRenderer dress = f.Patch("Dress", 24, 0.012f, 0.7f), coat = f.Patch("Coat", 24, 0.03f, 0.7f);
            Half(f.cloth);
            var outfit = new GameObject("Outfit");
            outfit.transform.SetParent(f.root.transform, false);
            dress.transform.SetParent(outfit.transform, false);
            f.body.sharedMaterial = f.Own(new Material(look) { name = "Skin" });
            f.cloth.sharedMaterial = dress.sharedMaterial = coat.sharedMaterial = f.Own(new Material(look) { name = "Cloth" });
            // Two of the same name: no animation reaches the second one, and that must not keep the others from working.
            for (int i = 0; i < 2; i++)
            {
                SkinnedMeshRenderer charm = f.Patch("Charm", 12, 0.05f, 0.7f);
                Half(charm, 0.09f);
                charm.sharedMaterial = f.cloth.sharedMaterial;
            }
            f.cloth.gameObject.SetActive(worn[0]);
            outfit.SetActive(worn[1]);
            dress.enabled = worn[2];
            coat.gameObject.SetActive(worn[3]);
            return f;
        }
        try
        {
            var kinds = new[] { ("Shirt", typeof(GameObject), "m_IsActive"), ("Outfit", typeof(GameObject), "m_IsActive"), ("Outfit/Dress", typeof(SkinnedMeshRenderer), "m_Enabled"), ("Coat", typeof(GameObject), "m_IsActive") };
            string[] Parameters(GameObject g) => (g.GetComponent<VRCAvatarDescriptor>().expressionParameters?.parameters ?? new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter[0]).Select(p => p.name).OrderBy(x => x).ToArray();
            // Built in those clothes. First, because every build removes what the one before it made.
            string[] plain = null;
            var asBuilt = new Dictionary<int, Dictionary<string, Vector2[]>>();
            foreach (int n in new[] { -1, 15, 0, 1, 2, 4, 6, 7, 8, 9, 14 })
                using (Fixture g = Dressed(Worn(n)))
                {
                    GameObject built = g.Build();
                    if (n < 0) plain = Parameters(built);
                    asBuilt[n] = built.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r.name != "Charm").ToDictionary(r => r.name, r => { var uv = new List<Vector2>(); r.sharedMesh.GetUVs(6, uv); return uv.ToArray(); });
                }
            using (Fixture f = Dressed(start))
            {
                // One clip per combination, like an outfit menu. Many also change the skin with the outfit, and then the build replaces the clip.
                Material other = f.Own(new Material(look) { name = "Other Skin" });
                f.Play(Enumerable.Range(0, 16).Select(n =>
                {
                    var clip = new AnimationClip { name = "Wear" + n };
                    for (int i = 0; i < 4; i++)
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(kinds[i].Item1, kinds[i].Item2, kinds[i].Item3), AnimationCurve.Constant(0f, 1f, (n >> i & 1) != 0 ? 1f : 0f));
                    if (n % 3 == 0)
                        AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Body", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]"),
                            new[] { new ObjectReferenceKeyframe { value = other } });
                    return clip;
                }).ToArray());
                AnimationClip[] own = ((AnimatorController)f.root.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers[0].animatorController).animationClips;
                int before = own.Sum(c => AnimationUtility.GetCurveBindings(c).Length);
                GameObject built = f.Build();
                Check("the user's clips stay", own.Sum(c => AnimationUtility.GetCurveBindings(c).Length) == before);
                var d = built.GetComponent<VRCAvatarDescriptor>();
                AnimationClip[] clips = ((AnimatorController)d.baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController).animationClips;
                string[] with = Parameters(built);
                Check($"no parameter for it: {string.Join(" ", with)} / {string.Join(" ", plain)}", with.SequenceEqual(plain));
                var skins = built.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                foreach (SkinnedMeshRenderer r in skins)
                    foreach (Material m in r.sharedMaterials)
                    {
                        Check($"the picture of {r.name} is final", m.GetTexture("_MCR_IndentBreastShape") is Texture2D t && !t.isReadable);
                        // An animator with Write Defaults takes its zero from a first material that does not know the numbers.
                        Check($"nothing on {r.name} is switched yet", Enumerable.Range(0, 6).All(i => m.HasProperty("_MCR_IndentSwitched" + i) && m.GetVector("_MCR_IndentSwitched" + i) == Vector4.zero));
                    }
                float[] Covered(SkinnedMeshRenderer r, Vector4[] worn)
                {
                    Pressed(shader, r, out _, out Vector3[] left, worn: worn);
                    Check($"only the plain marks are left of {r.name}", left.All(p => p.y > -1.001f && p.y < 192f + 256f));
                    return left.Select(p => p.y > 1.001f && p.y < 192f ? 1f : 0f).ToArray();
                }
                Vector4[] Set(SkinnedMeshRenderer r, AnimationClip clip)
                {
                    var worn = Enumerable.Range(0, 6).Select(i => r.sharedMaterial.GetVector("_MCR_IndentSwitched" + i)).ToArray();
                    if (clip == null) return worn;
                    foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
                        if (b.propertyName.StartsWith("material._MCR_IndentSwitched") && b.path == AnimationUtility.CalculateTransformPath(r.transform, built.transform))
                        {
                            Check("the type of the renderer", b.type == typeof(SkinnedMeshRenderer));
                            worn[b.propertyName["material._MCR_IndentSwitched".Length] - '0']["xyzw".IndexOf(b.propertyName.Last())] = AnimationUtility.GetEditorCurve(clip, b).Evaluate(0.5f);
                        }
                    return worn;
                }
                AnimationClip Wear(int n) => n < 0 ? null : clips.First(c => c.name == "Wear" + n);
                int skin = 0, naked = 0;
                // While one animation fades into another, everything is there that either of them wears, however little is left of it.
                foreach ((int n, AnimationClip to, AnimationClip from, float left) in asBuilt.Keys.Select(n => (n, Wear(n), (AnimationClip)null, 0f))
                    .Concat(new[] { (1, 8), (8, 1), (6, 1), (1, 6), (6, 8), (2, 4), (4, 2) }.SelectMany(x => new[] { 0.01f, 0.5f, 0.99f }.Select(w => (x.Item1 | x.Item2, Wear(x.Item1), Wear(x.Item2), w)))))
                {
                    bool[] worn = Worn(n);
                    foreach (SkinnedMeshRenderer r in skins)
                    {
                        bool seen = r.name == "Body" || r.name == "Shirt" && worn[0] || r.name == "Dress" && worn[1] && worn[2] || r.name == "Coat" && worn[3];
                        if (!seen) continue;
                        float[] is0 = Covered(r, from == null ? Set(r, to) : Set(r, to).Zip(Set(r, from), (a, b) => Vector4.Lerp(a, b, left)).ToArray());
                        Vector2[] uv = asBuilt[n][r.name];
                        Check("no groups without a switch", uv.All(p => p.y < 448f));
                        int wrong = uv.Where((p, i) => (p.y > 1.001f && p.y < 192f ? 1f : 0f) != is0[i]).Count(), covered = is0.Count(x => x > 0f);
                        Check($"wear {n}{(from == null ? "" : $", {from.name} fades, {left} left")}, {r.name}: {covered} covered, {wrong} not as built that way", wrong == 0);
                        if (r.name != "Body") continue;
                        if (n == 15) skin = covered;
                        if (n == 0) naked = covered;
                    }
                }
                // What is left are the two charms.
                Check($"dressed {skin}, undressed {naked}", skin > 300 && naked > 0 && naked < skin / 5);
            }
            // Always switched to what it is, or only the clothes of someone else: nothing to ask, nothing added.
            using (Fixture f = Dressed(start))
            {
                f.AnimateActive("Shirt");
                GameObject built = f.Build();
                AnimationClip[] clips = ((AnimatorController)built.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController).animationClips;
                Check("never off: no curves", clips.All(c => AnimationUtility.GetCurveBindings(c).All(b => !b.propertyName.Contains("_MCR_IndentSwitched"))));
            }
        }
        finally { Object.DestroyImmediate(shader); }
    }

    // A wardrobe with more switches than there is room for. The ones without a place count as they were when the avatar was built.
    static void ManyClothesComeOff()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        Shader shader = Pressing(), look = Shader.Find("Macaron/lilToon");
        try
        {
            using (var f = new Fixture(true))
            {
                f.body.sharedMaterial = f.Own(new Material(look) { name = "Skin" });
                Material cloth = f.cloth.sharedMaterial = f.Own(new Material(look) { name = "Cloth" });
                const int count = 30;
                f.cloth.gameObject.SetActive(false);
                for (int i = 0; i < count; i++)
                {
                    SkinnedMeshRenderer r = f.Patch("Wear" + i, 12, 0.004f + 0.0005f * i, 0.7f);
                    r.sharedMaterial = cloth;
                    r.gameObject.SetActive(i == 3);
                }
                f.Play(Enumerable.Range(0, count + 1).Select(n =>
                {
                    var clip = new AnimationClip { name = "Only" + n };
                    for (int i = 0; i < count; i++)
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Wear" + i, typeof(GameObject), "m_IsActive"), AnimationCurve.Constant(0f, 1f, i == n ? 1f : 0f));
                    return clip;
                }).ToArray());
                GameObject built = f.Build();
                var d = built.GetComponent<VRCAvatarDescriptor>();
                AnimationClip[] clips = ((AnimatorController)d.baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController).animationClips;
                SkinnedMeshRenderer body = built.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Body");
                int Covered(AnimationClip clip)
                {
                    var worn = Enumerable.Range(0, 6).Select(i => body.sharedMaterial.GetVector("_MCR_IndentSwitched" + i)).ToArray();
                    foreach (EditorCurveBinding b in clip != null ? AnimationUtility.GetCurveBindings(clip) : new EditorCurveBinding[0])
                        if (b.propertyName.StartsWith("material._MCR_IndentSwitched") && b.path == "Body")
                            worn[b.propertyName["material._MCR_IndentSwitched".Length] - '0']["xyzw".IndexOf(b.propertyName.Last())] = AnimationUtility.GetEditorCurve(clip, b).Evaluate(0.5f);
                    Pressed(shader, body, out _, out Vector3[] left, worn: worn);
                    return left.Count(p => p.y > 1.001f && p.y < 192f);
                }
                int first = Covered(null);
                int[] each = Enumerable.Range(0, count + 1).Select(n => Covered(clips.First(c => c.name == "Only" + n))).ToArray();
                Check($"many: {string.Join(" ", each)}, at first {first}", first > 300 && each[3] == first && each[count] == 0 && each.Take(count).Count(n => n > 300) >= 24);
            }
        }
        finally { Object.DestroyImmediate(shader); }
    }

    // Every setting shows in a preview that is already open, looks like a new one made with it, and goes back with Undo.
    static void SettingsShowAtOnce()
    {
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true);
        using (var f = new Fixture(true))
        {
            Shader shader = Shader.Find("Macaron/lilToon");
            f.body.sharedMaterial = f.Own(new Material(shader) { name = "Skin" });
            f.cloth.sharedMaterial = f.Own(new Material(shader) { name = "Cloth" });
            MacaronSoftPhysics c = f.settings;
            var w = (EditorWindow)ScriptableObject.CreateInstance(type);
            try
            {
                type.GetField("settings", Any).SetValue(w, c);
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                double clock = EditorApplication.timeSinceStartup;
                // The window's own clock, without the wait before a new copy.
                void Tick()
                {
                    for (int i = 0; i < 2; i++) type.GetMethod("Refresh", Any).Invoke(w, new object[] { clock += 1.0 });
                    type.GetField("lastSeen", Any).SetValue(w, EditorApplication.timeSinceStartup);
                    type.GetField("last", Any).SetValue(w, EditorApplication.timeSinceStartup - 0.1);
                    type.GetMethod("Tick", Any).Invoke(w, null);
                }
                Dictionary<string, Vector4> Look()
                {
                    type.GetMethod("Advance", Any).Invoke(w, new object[] { 3f });
                    var d = new Dictionary<string, Vector4>();
                    object tuned = type.GetField("tuned", Any).GetValue(w);
                    foreach (FieldInfo x in tuned.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                        if (x.FieldType == typeof(float)) d[x.Name] = new Vector4((float)x.GetValue(tuned), 0f);
                    var copy = ((GameObject)type.GetField("holder", Any).GetValue(w)).transform;
                    foreach (VRCContactSender s in copy.GetComponentsInChildren<VRCContactSender>(true))
                        if (s.collisionTags.Any(x => x.StartsWith("MCR_"))) d["mark " + s.name + s.collisionTags[0]] = s.transform.lossyScale;
                    foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
                        foreach (Material m in r.sharedMaterials)
                            for (int i = 0; m != null && m.IsKeywordEnabled("_MCR_INDENT_BREAST_ON") && i < m.shader.GetPropertyCount(); i++)
                            {
                                string n = m.shader.GetPropertyName(i);
                                var kind = m.shader.GetPropertyType(i);
                                if (!n.StartsWith("_MCR_Indent") || kind == UnityEngine.Rendering.ShaderPropertyType.Texture) continue;
                                d[r.name + n] = kind == UnityEngine.Rendering.ShaderPropertyType.Color ? (Vector4)m.GetColor(n) : kind == UnityEngine.Rendering.ShaderPropertyType.Vector ? m.GetVector(n) : new Vector4(m.GetFloat(n), 0f);
                            }
                    return d;
                }
                string Differ(Dictionary<string, Vector4> a, Dictionary<string, Vector4> b)
                {
                    return string.Join(" ", a.Keys.Union(b.Keys).Where(k => !a.ContainsKey(k) || !b.ContainsKey(k) || (a[k] - b[k]).magnitude > 1e-4f).Take(3));
                }
                Dictionary<string, Vector4> usual = Look();
                void Try(string label, Action set, bool copies)
                {
                    Undo.IncrementCurrentGroup();
                    Undo.RecordObject(c, label);
                    object before = type.GetProperty("Sim", Any).GetValue(w);
                    set();
                    Tick();
                    Check(label + (copies ? ": makes a new copy" : ": keeps the pose and the motion"), copies != ReferenceEquals(before, type.GetProperty("Sim", Any).GetValue(w)));
                    Check(label + ": the preview is there", (bool)type.GetProperty("Ready", Any).GetValue(w));
                    Dictionary<string, Vector4> live = Look();
                    Check(label + ": shows at once", Differ(usual, live) != "");
                    type.GetMethod("Rebuild", Any).Invoke(w, null);
                    string wrong = Differ(live, Look());
                    Check(label + ": like a new one, but " + wrong, wrong == "");
                    Undo.FlushUndoRecordObjects();
                    Undo.PerformUndo();
                    Tick();
                    wrong = Differ(usual, Look());
                    Check(label + ": goes back with Undo, but " + wrong, wrong == "");
                }
                foreach (FieldInfo x in typeof(SoftSliders).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(x => x.FieldType == typeof(float)))
                    Try(x.Name, () => { object s = c.sliders; x.SetValue(s, 0.4f); c.sliders = (SoftSliders)s; }, false);
                foreach (FieldInfo x in typeof(SoftPressLook).GetFields(BindingFlags.Public | BindingFlags.Instance))
                    Try("look " + x.Name, () => { object s = c.look; x.SetValue(s, x.FieldType == typeof(Color) ? (object)Color.green : 0.45f * (float)x.GetValue(s) + 0.02f); c.look = (SoftPressLook)s; }, false);
                Try("feel", () => c.feel = SoftFeel.Natural, false);
                Try("quality", () => c.quality = SoftQuality.Low, true);
                Try("skin press", () => c.skinPress = false, true);
                Try("divide", () => c.divide = false, true);
            }
            finally { Object.DestroyImmediate(w); }
        }
    }

    // A line of the ball turns the body around that line's axis only, and the whole ball is visible in windows of any shape.
    static void RingsTurnOneAxis()
    {
        if (Application.isBatchMode) return;
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true);
        using (var f = new Fixture(true))
        {
            var w = (EditorWindow)ScriptableObject.CreateInstance(type);
            try
            {
                type.GetField("settings", Any).SetValue(w, f.settings);
                w.position = new Rect(60, 60, 1100, 700);
                w.ShowUtility();
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                object host = typeof(EditorWindow).GetField("m_Parent", Any).GetValue(w);
                void Paint() { host.GetType().GetMethod("RepaintImmediately", Any, null, Type.EmptyTypes, null).Invoke(host, null); }
                void Send(EventType t, Vector2 at, Vector2 by) { w.SendEvent(new Event { type = t, mousePosition = at, delta = by, button = 0, clickCount = t == EventType.MouseDown ? 1 : 0 }); }
                Quaternion Pose() { return (Quaternion)type.GetProperty("Pose", Any).GetValue(w); }
                foreach (Vector2 size in new[] { new Vector2(860f, 480f), new Vector2(1500f, 480f), new Vector2(860f, 900f) })
                {
                    w.position = new Rect(60, 60, size.x, size.y);
                    Paint();
                    Paint();
                    var view = (Rect)type.GetField("view", Any).GetValue(w);
                    var ball = (Rect)type.GetMethod("BallRect", Any).Invoke(null, new object[] { view });
                    Check($"window {size}: the ball is whole", ball.xMin >= view.xMin && ball.yMin >= view.yMin && ball.xMax <= view.xMax && ball.yMax <= view.yMax && view.xMax <= w.position.width && view.yMax <= w.position.height);
                    foreach (Vector3 start in new[] { Vector3.zero, new Vector3(-20f, 50f, 40f) })
                    {
                        void Reset()
                        {
                            type.GetField("body", Any).SetValue(w, new Vector2(start.x, start.z));
                            type.GetField("heading", Any).SetValue(w, start.y);
                            type.GetField("orbit", Any).SetValue(w, new Vector2(25f, 15f));
                            Paint();
                        }
                        Reset();
                        var args = new object[] { null, null };
                        type.GetMethod("Camera", Any).Invoke(w, args);
                        var look = (Quaternion)args[1];
                        Quaternion pose = Pose();
                        Vector2 Place(Vector3 p) { p = Quaternion.Inverse(look) * p; return ball.center + 80f * new Vector2(p.x, -p.y); }
                        var axes = new[] { pose * Vector3.right, pose * Vector3.up, pose * Vector3.forward };
                        Vector2[][] rings = axes.Select(axis => Enumerable.Range(0, 73).Select(a => Place(Quaternion.AngleAxis(2.5f * a, axis) * Vector3.Cross(axis, look * Vector3.forward).normalized)).ToArray()).ToArray();
                        float To(int i, Vector2 p) { return Enumerable.Range(0, 72).Min(a => HandleUtility.DistancePointLine(p, rings[i][a], rings[i][a + 1])); }
                        for (int i = 0; i < 3; i++)
                        {
                            int tried = 0;
                            for (int a = 8; a < 70; a += 8)
                            {
                                Vector2 along = (rings[i][a + 1] - rings[i][a - 1]).normalized, p = rings[i][a] + 3f * new Vector2(-along.y, along.x);
                                if ((rings[i][a + 1] - rings[i][a - 1]).magnitude < 2f || Enumerable.Range(0, 3).Any(k => k != i && To(k, p) < 9f)) continue;
                                tried++;
                                Reset();
                                Send(EventType.MouseMove, p, Vector2.zero);
                                Send(EventType.MouseDown, p, Vector2.zero);
                                for (int s = 1; s <= 6; s++) { Send(EventType.MouseDrag, p + 6f * s * along, 6f * along); Paint(); }
                                Send(EventType.MouseUp, p + 36f * along, Vector2.zero);
                                (Pose() * Quaternion.Inverse(pose)).ToAngleAxis(out float turned, out Vector3 around);
                                if (turned > 180f) turned = 360f - turned;
                                Check($"window {size}, from {start}, ring {i} at {a}: turned {turned:F1}, on its axis {Vector3.Dot(around, axes[i]):F3}", turned > 3f && Mathf.Abs(Vector3.Dot(around, axes[i])) > 0.999f);
                            }
                            Check($"window {size}, from {start}, ring {i} was tried", tried > 0);
                        }
                    }
                }
            }
            finally { w.Close(); }
        }
    }

    // ------------------------------------------------------------------ reports from the 2.3.0 review

    // Adds up what the blend trees give one shape for the given parameters, in percent.
    static float Shown(Motion motion, string property, Func<string, float> value)
    {
        if (motion is AnimationClip clip)
        {
            EditorCurveBinding b = AnimationUtility.GetCurveBindings(clip).FirstOrDefault(x => x.propertyName == property);
            return b.propertyName == null ? 0f : AnimationUtility.GetEditorCurve(clip, b).Evaluate(0f);
        }
        if (!(motion is BlendTree tree)) return 0f;
        ChildMotion[] c = tree.children;
        if (tree.blendType == BlendTreeType.Direct) return c.Sum(x => value(x.directBlendParameter) * Shown(x.motion, property, value));
        float at = value(tree.blendParameter);
        for (int i = 0; i + 1 < c.Length; i++)
        {
            Check("thresholds rise " + tree.name, c[i + 1].threshold > c[i].threshold);
            if (at > c[i + 1].threshold) continue;
            float k = Mathf.Clamp01((at - c[i].threshold) / (c[i + 1].threshold - c[i].threshold));
            return (k < 1f ? (1f - k) * Shown(c[i].motion, property, value) : 0f) + (k > 0f ? k * Shown(c[i + 1].motion, property, value) : 0f);
        }
        return Shown(c[c.Length - 1].motion, property, value);
    }

    // Lying on the back, gravity pushes the PhysBone in although the shape for that pose already shows it. That was made up for
    // with a negative squash, which was left alone when the motion was off or a hand pulled the breast up.
    static void NoShapeGoesBelowZero()
    {
        using (var f = new Fixture(true))
        {
            f.settings.feel = SoftFeel.Natural;
            var fx = f.Build().GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
            foreach (AnimationClip c in fx.animationClips)
                foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(c).Where(b => b.propertyName.StartsWith("blendShape.MCR_Soft_")))
                    Check($"{c.name} {b.propertyName}", AnimationUtility.GetEditorCurve(c, b).keys.All(k => k.value >= 0f));
            SoftTuning t = SoftTuning.Resolve(f.settings.feel, f.settings.sliders);
            Type swing = PlanType.Assembly.GetType("lilMCR.SoftPhysics.SoftSwing", true), sensor = PlanType.Assembly.GetType("lilMCR.SoftPhysics.SoftSensor", true);
            float Of(string name, params object[] a) { return (float)swing.GetMethod(name, Any).Invoke(null, a); }
            float sag = Of("Sag", t), unit = Of("Unit", t);
            Check($"gravity alone squashes {sag:F2}", sag > 0.1f && sag < 1f);
            Motion root = fx.layers.First(l => l.name == "lilMCR Soft Physics").stateMachine.defaultState.motion;
            float Squash(float u, float squish)
            {
                return Shown(root, "blendShape.MCR_Soft_SquashLeft", name => name == "MCR_Soft/One" ? 1f : name == "MCR_Soft/L_Squish" ? squish
                    : name == "MCR_Soft/GZ" ? (float)sensor.GetMethod("Proximity", Any).Invoke(null, new object[] { u }) : name.StartsWith("MCR_Soft/G") ? (float)sensor.GetMethod("Proximity", Any).Invoke(null, new object[] { 0f }) : 0f);
            }
            for (float u = -1f; u <= 1f; u += 0.05f)
            {
                float rest = Of("Taken", sag * (u < 0f ? Of("Lying", -u) : 0f)) * unit;
                Check($"nothing without a squash, lean {u:F2}: {Squash(u, 0f):F2}", Mathf.Abs(Squash(u, 0f)) < 1e-3f);
                Check($"resting, lean {u:F2}: {Squash(u, rest):F2}", Squash(u, rest) >= 0f && Squash(u, rest) < 4f);
                Check($"pushed further, lean {u:F2}", Squash(u, Mathf.Min(1f, rest + unit)) > 10f && Squash(u, Mathf.Min(1f, rest + unit)) <= 100f);
            }
            Check("standing as before", Mathf.Abs(Squash(0f, unit) - 100f * Of("Give", 1f)) < 0.5f);
        }
    }

    static AnimatorCondition If(string name, AnimatorConditionMode mode, float threshold = 0f) { return new AnimatorCondition { parameter = name, mode = mode, threshold = threshold }; }

    static bool Holds(AnimatorCondition c, float v)
    {
        return c.mode == AnimatorConditionMode.Greater ? v > c.threshold : c.mode == AnimatorConditionMode.Less ? v < c.threshold : throw new Exception("not for a Float: " + c.mode);
    }

    // The avatar already has an animator parameter with the name that is read here, as another type.
    static void ParametersOfTheAvatar()
    {
        foreach (var type in new[] { AnimatorControllerParameterType.Bool, AnimatorControllerParameterType.Int, AnimatorControllerParameterType.Float })
            using (var f = new Fixture(true))
            {
                f.settings.menu = SoftMenu.Switches;
                f.left.GetComponent<VRCPhysBone>().parameter = "Bust";
                f.AnimateActive("Armature");
                var controller = (AnimatorController)f.root.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers[0].animatorController;
                controller.parameters = new[] { new AnimatorControllerParameter { name = "Bust_Squish", type = type } };
                AnimatorState state = controller.layers[0].stateMachine.defaultState;
                AnimatorConditionMode[] modes = type == AnimatorControllerParameterType.Bool ? new[] { AnimatorConditionMode.If, AnimatorConditionMode.IfNot }
                    : type == AnimatorControllerParameterType.Int ? new[] { AnimatorConditionMode.Equals, AnimatorConditionMode.NotEqual, AnimatorConditionMode.Greater, AnimatorConditionMode.Less }
                    : new[] { AnimatorConditionMode.Greater };
                state.transitions = modes.Select(m => f.Own(new AnimatorStateTransition { name = m.ToString(), destinationState = state, duration = 0.2f, conditions = new[] { If("Bust_Squish", m, 2f) } })).ToArray();

                var fx = f.Build().GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
                Check(type + " became a Float", fx.parameters.Count(p => p.name == "Bust_Squish" && p.type == AnimatorControllerParameterType.Float) == 1);
                Check(type + ": source unchanged", controller.parameters[0].type == type && state.transitions.Length == modes.Length);
                AnimatorStateTransition[] made = fx.layers.First(l => l.name == "Toggle").stateMachine.defaultState.transitions;
                foreach (AnimatorConditionMode m in modes)
                {
                    AnimatorStateTransition[] ways = made.Where(t => t.name == m.ToString()).ToArray();
                    Check($"{type} {m} is there", ways.Length > 0 && ways.All(t => t.destinationState != null && t.duration == 0.2f));
                    for (int v = 0; v <= (type == AnimatorControllerParameterType.Bool ? 1 : 4); v++)
                    {
                        bool wanted = m == AnimatorConditionMode.If ? v == 1 : m == AnimatorConditionMode.IfNot ? v == 0 : m == AnimatorConditionMode.Equals ? v == 2
                            : m == AnimatorConditionMode.NotEqual ? v != 2 : m == AnimatorConditionMode.Greater ? v > 2 : v < 2;
                        Check($"{type} {m} means the same at {v}", ways.Any(t => t.conditions.All(c => Holds(c, v))) == wanted);
                    }
                }
                Check(type + ": menu still a Bool that fills a Float", fx.parameters.Any(p => p.name == "MCR_Soft/Motion" && p.type == AnimatorControllerParameterType.Float));
            }
    }

    // Automatic quality can end up without shapes. The menu must not offer them then.
    static void MenuOnlyWithShapes()
    {
        foreach (bool full in new[] { false, true })
            using (var f = new Fixture(true))
            {
                f.settings.menu = SoftMenu.Strength;
                f.settings.quality = SoftQuality.Auto;
                // As many PhysBones as the rank allows, none of them on the breasts: there is no room for the ones they need.
                if (full) foreach (Transform t in new[] { f.left, f.right }) Object.DestroyImmediate(t.GetComponent<VRCPhysBone>());
                if (full) for (int i = 0; i < 16; i++) new GameObject("Tail" + i).AddComponent<VRCPhysBone>().transform.SetParent(f.root.transform, false);
                if (full) for (int i = 0; i < 24; i++) new GameObject("Tag" + i).AddComponent<VRCContactSender>().transform.SetParent(f.root.transform, false);
                string quality = Get(Plan(f), "quality").ToString();
                var d = f.Build().GetComponent<VRCAvatarDescriptor>();
                bool shapes = d.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(r => Enumerable.Range(0, r.sharedMesh.blendShapeCount).Any(i => r.sharedMesh.GetBlendShapeName(i).StartsWith("MCR_Soft_")));
                bool entry = InSoftMenu(d, x => x.subParameters != null && x.subParameters.Any(p => p?.name == "MCR_Soft/Shape"));
                bool synced = d.expressionParameters.parameters.Any(p => p.name == "MCR_Soft/Shape");
                Debug.Log($"MCR INFO menu: {quality}, shapes {shapes}, entry {entry}, synced {synced}");
                Check($"{quality}: menu entry {entry} and parameter {synced} as the shapes {shapes}", entry == shapes && synced == shapes);
                Check($"{quality}: motion switch", d.expressionParameters.parameters.Any(p => p.name == "MCR_Soft/Motion"));
                if (full) Check("no room: " + quality, quality == "Low");
            }
    }

    // A window that is closed while a rebuild is waiting must not build its copy afterwards.
    static void ClosedPreviewStaysClosed()
    {
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true);
        int Left() { return Resources.FindObjectsOfTypeAll<GameObject>().Count(g => g.name.StartsWith("MCR_SoftPreview") || g.name.EndsWith("(Soft Physics Preview)")); }
        int left = Left();
        using (var f = new Fixture(true))
        {
            var w = (EditorWindow)ScriptableObject.CreateInstance(type);
            type.GetField("settings", Any).SetValue(w, f.settings);
            MethodInfo soon = type.GetMethod("RebuildSoon", Any);
            soon.Invoke(w, null);
            soon.Invoke(w, null);
            int Waiting() { return EditorApplication.delayCall == null ? 0 : EditorApplication.delayCall.GetInvocationList().Count(d => ReferenceEquals(d.Target, w)); }
            Check("asked twice, waiting once", Waiting() == 1);
            Object.DestroyImmediate(w);
            Check("nothing waits for a closed window", Waiting() == 0);
            type.GetMethod("Rebuild", Any).Invoke(w, null);
            Check($"a closed window builds nothing: {Left() - left}", Left() == left);
        }
    }

    // Every copy brings its own controllers and menus, thousands of objects on a real avatar. The editor got slower with each rebuild.
    static void ClosedPreviewLeavesNothing()
    {
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true);
        Type[] kinds = { typeof(Motion), typeof(RuntimeAnimatorController), typeof(AnimatorStateMachine), typeof(AnimatorState), typeof(AnimatorTransitionBase), typeof(StateMachineBehaviour), typeof(AvatarMask), typeof(VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu), typeof(VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters), typeof(Mesh), typeof(Material) };
        string Loaded() { return string.Join(" ", kinds.Select(k => k.Name + "=" + Resources.FindObjectsOfTypeAll(k).Count(o => !EditorUtility.IsPersistent(o)))); }
        int Total() { return kinds.Sum(k => Resources.FindObjectsOfTypeAll(k).Count(o => !EditorUtility.IsPersistent(o))); }
        using (var f = new Fixture(true))
        {
            // The user's own controller lives in memory too, as it does for a tool that makes one.
            f.AnimateActive("lilMCR");
            var mine = (AnimatorController)f.root.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers[0].animatorController;
            var clip = (AnimationClip)mine.layers[0].stateMachine.states[0].state.motion;
            f.settings.menu = SoftMenu.Strength;
            int before = Total();
            string first = Loaded();
            var w = (EditorWindow)ScriptableObject.CreateInstance(type);
            try
            {
                type.GetField("settings", Any).SetValue(w, f.settings);
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                Check("preview ready: " + type.GetProperty("Problem", Any).GetValue(w), (bool)type.GetProperty("Ready", Any).GetValue(w));
                f.root.SetActive(false);
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                Check("also for an avatar that is put away", (bool)type.GetProperty("Ready", Any).GetValue(w));
                f.root.SetActive(true);
                Check("a copy brings objects of its own", Total() > before + 10);
                int one = Total();
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                Check($"a second copy takes the place of the first {one} {Total()}", (bool)type.GetProperty("Ready", Any).GetValue(w) && Total() <= one);
            }
            finally { Object.DestroyImmediate(w); }
            Check($"nothing stays behind: {first} -> {Loaded()}", Total() <= before);
            Check("the user's controller is untouched", mine != null && clip != null && mine.layers[0].stateMachine.states.Length == 1 && mine.layers[0].stateMachine.states[0].state.motion == clip);
        }
    }

    // The editor may stand still for a while and comes by at odd moments. The preview goes on by itself, in even steps.
    static void PreviewKeepsRunning()
    {
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true);
        const double step = 1.0 / 60.0;
        using (var f = new Fixture(true))
        {
            var w = (EditorWindow)ScriptableObject.CreateInstance(type);
            try
            {
                type.GetField("settings", Any).SetValue(w, f.settings);
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                Check("preview ready: " + type.GetProperty("Problem", Any).GetValue(w), (bool)type.GetProperty("Ready", Any).GetValue(w));
                FieldInfo last = type.GetField("last", Any), seen = type.GetField("lastSeen", Any), woken = type.GetField("woken", Any);
                double Tick(double ago, double unseen, out double now)
                {
                    now = EditorApplication.timeSinceStartup;
                    last.SetValue(w, now - ago);
                    seen.SetValue(w, now - unseen);
                    type.GetMethod("Tick", Any).Invoke(w, null);
                    return (double)last.GetValue(w) - (now - ago);
                }
                // A little early or late is still one step.
                Tick(0.0, 0.0, out _);      // the first call is slow
                foreach (var (part, least) in new[] { (0f, 0), (0.7f, 1), (1.0f, 1), (1.3f, 1), (2.3f, 2) })
                {
                    double went = Tick(part * step, 0.0, out _) / step;
                    Check($"{part} steps late: {went:F3}", Math.Abs(went - Math.Round(went)) < 1e-6 && Math.Round(went) >= least && Math.Round(went) <= least + (part < 1.1f ? 0 : 1));     // a slow computer may lose one more
                }
                // A screen at half the speed: two each time, also when the clock runs a little ahead or behind.
                Tick(2.0 * step, 0.0, out _);
                foreach (double part in new[] { 2.0, 1.3, 2.3 }) Check($"two in a row, {part}", Math.Round(Tick(part * step, 0.0, out _) / step) == 2);
                // It keeps its pace behind another program, but not for a window that nobody sees or after it was closed.
                FieldInfo waker = type.GetField("waker", Any);
                Check("wakes Unity up while it is seen", waker.GetValue(w) != null);
                Tick(3.0, 0.0, out double time);
                Check("after a pause it goes on from now", Math.Abs((double)last.GetValue(w) - time) < 0.1);
                woken.SetValue(w, 0.0);
                Tick(3.0, 3.0, out time);
                Check("unseen: lets Unity sleep", waker.GetValue(w) == null);
                Check("unseen for long: it asks for a picture again", (double)woken.GetValue(w) >= time);
                double asked = (double)woken.GetValue(w);
                Tick(3.0, 3.0, out _);
                Check("but not all the time", (double)woken.GetValue(w) == asked);
                Tick(1.0 * step, 0.0, out _);
                Check("seen again", waker.GetValue(w) != null);
                type.GetMethod("Clear", Any, null, Type.EmptyTypes, null).Invoke(w, null);
                Check("nothing to show: lets Unity sleep", waker.GetValue(w) == null);
            }
            finally { Object.DestroyImmediate(w); }
        }
    }

    // ------------------------------------------------------------------ animations in the preview

    static AnimationClip HumanClip(params (string property, float from, float to)[] curves)
    {
        var clip = new AnimationClip { name = "Test" };
        foreach (var c in curves) AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), c.property), AnimationCurve.EaseInOut(0f, c.from, 1f, c.to));
        return clip;
    }

    // The user's own clip moves the body of the copy, and nothing but the body.
    static void AnimationsPlay()
    {
        Type type = Assembly.Load("lilMCR.SoftPhysics.NDMF").GetType("lilMCR.SoftPhysics.SoftPreviewWindow", true), motions = type.GetNestedType("Motion", Any);
        int Left() { return Resources.FindObjectsOfTypeAll<GameObject>().Count(g => g.name.StartsWith("MCR_SoftPreview")); }
        int left = Left();
        var clips = new List<AnimationClip>();
        AnimationClip Own(AnimationClip c) { clips.Add(c); return c; }
        using (var f = new Fixture(true))
        {
            var w = (EditorWindow)ScriptableObject.CreateInstance(type);
            try
            {
                type.GetField("settings", Any).SetValue(w, f.settings);
                type.GetMethod("Rebuild", Any).Invoke(w, null);
                object plan = type.GetProperty("Plan", Any).GetValue(w), sim = type.GetProperty("Sim", Any).GetValue(w), touch = type.GetProperty("Touch", Any).GetValue(w), player = type.GetProperty("Player", Any).GetValue(w);
                var anim = (Animator)Get(plan, "animator");
                var skin = (SkinnedMeshRenderer)Get(plan, "body");
                // The breasts swing on their own; everything else has to come back exactly.
                Transform[] bones = Enumerable.Range(0, (int)HumanBodyBones.LastBone).Select(b => anim.GetBoneTransform((HumanBodyBones)b)).Where(b => b != null).ToArray();
                Quaternion[] Turns() { return bones.Select(b => b.localRotation).ToArray(); }
                Transform Bone(HumanBodyBones b) { return anim.GetBoneTransform(b); }
                Quaternion Of(Quaternion[] turns, HumanBodyBones b) { return turns[Array.IndexOf(bones, Bone(b))]; }
                void Wait(float seconds) { type.GetMethod("Advance", Any).Invoke(w, new object[] { seconds }); }
                void Show(AnimationClip c)
                {
                    type.GetField("clip", Any).SetValue(w, c);
                    type.GetMethod("Choose", Any).Invoke(w, new[] { Enum.ToObject(motions, c == null ? 0 : (int)Enum.Parse(motions, "Clip")) });
                }
                bool Busy() { return (bool)player.GetType().GetProperty("Busy").GetValue(player); }
                float Time() { return (float)player.GetType().GetProperty("Time").GetValue(player); }
                Show(null);
                Wait(2f);
                Quaternion[] rest = Turns();
                Vector3 hips = Bone(HumanBodyBones.Hips).localPosition;

                // Only one arm is in it: the rest neither crouches nor sinks into the floor.
                Show(Own(HumanClip(("Left Arm Down-Up", -0.6f, 0.9f), ("LeftHand.Index.1 Stretched", -1f, 1f))));
                Wait(0.9f);
                Quaternion[] now = Turns();
                Check("the arm moves", Quaternion.Angle(Of(now, HumanBodyBones.LeftUpperArm), Of(rest, HumanBodyBones.LeftUpperArm)) > 10f);
                Check("the finger moves", Bone(HumanBodyBones.LeftIndexProximal) == null || Quaternion.Angle(Of(now, HumanBodyBones.LeftIndexProximal), Of(rest, HumanBodyBones.LeftIndexProximal)) > 5f);
                foreach (HumanBodyBones b in new[] { HumanBodyBones.RightUpperArm, HumanBodyBones.Spine, HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.Head })
                    Check(b + " stays", Of(now, b) == Of(rest, b));
                Check("stays on its feet", Bone(HumanBodyBones.Hips).localPosition == hips);

                // The whole body, together with things that must not reach the copy.
                AnimationClip body = Own(HumanClip(("RootT.x", 0f, 0f), ("RootT.y", 1f, 0.9f), ("RootT.z", 0f, 0f), ("RootQ.x", 0f, 0f), ("RootQ.y", 0f, 0f), ("RootQ.z", 0f, 0f), ("RootQ.w", 1f, 1f),
                    ("Spine Front-Back", -0.8f, 0.8f), ("Spine Twist Left-Right", -1f, 1f)));
                string path = AnimationUtility.CalculateTransformPath(skin.transform, anim.transform);
                AnimationUtility.SetEditorCurve(body, EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"), AnimationCurve.Constant(0f, 1f, 0f));
                AnimationUtility.SetEditorCurve(body, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), "blendShape.MCR_Soft_FlowBack"), AnimationCurve.Constant(0f, 1f, 100f));
                AnimationUtility.SetObjectReferenceCurve(body, EditorCurveBinding.PPtrCurve(path, typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]"), new[] { new ObjectReferenceKeyframe { time = 0f, value = null } });
                Material material = skin.sharedMaterials[0];
                Show(body);
                float most = 0f;
                for (int i = 0; i < 60; i++) { Wait(1f / 60f); most = Mathf.Max(most, (float)sim.GetType().GetProperty("LeftAngle", Any).GetValue(sim)); }
                Check($"the body moves {Quaternion.Angle(Turns()[Array.IndexOf(bones, Bone(HumanBodyBones.Spine))], Of(rest, HumanBodyBones.Spine)):F1}", Quaternion.Angle(Bone(HumanBodyBones.Spine).localRotation, Of(rest, HumanBodyBones.Spine)) > 5f);
                Check($"the breasts swing with it {most:F1}", most > 1f);
                Check("nothing else is played", skin.gameObject.activeSelf && skin.sharedMaterials[0] == material && skin.GetBlendShapeWeight(skin.sharedMesh.GetBlendShapeIndex("MCR_Soft_FlowBack")) < 50f);
                Check("the mouse leaves the arms alone", (bool)touch.GetType().GetProperty("Animated").GetValue(touch));

                // Pause, jump, once instead of again and again.
                type.GetField("playing", Any).SetValue(w, false);
                Wait(0.5f);
                float at = Time();
                Quaternion[] held = Turns();
                Wait(0.5f);
                Check("pause", Time() == at && Turns().SequenceEqual(held));
                type.GetMethod("Seek", Any).Invoke(w, new object[] { 0.25f });
                Check("jump", Mathf.Abs(Time() - 0.25f) < 1e-5f && !Turns().SequenceEqual(held));
                type.GetField("loop", Any).SetValue(w, false);
                type.GetField("playing", Any).SetValue(w, true);
                Wait(2f);
                Check("stops at the end", !(bool)type.GetField("playing", Any).GetValue(w) && Mathf.Abs(Time() - body.length) < 1e-4f);
                type.GetField("loop", Any).SetValue(w, true);
                type.GetField("playing", Any).SetValue(w, true);
                Vector3 last = Bone(HumanBodyBones.Head).position;
                float jump = 0f;
                for (int i = 0; i < 150; i++) { Wait(1f / 60f); jump = Mathf.Max(jump, (Bone(HumanBodyBones.Head).position - last).magnitude); last = Bone(HumanBodyBones.Head).position; }
                Check($"starts again without a jump {1000f * jump:F0} mm a step", jump < 0.06f && Time() < body.length);

                // The file changes, disappears, or is of the wrong kind.
                AnimationUtility.SetEditorCurve(body, EditorCurveBinding.FloatCurve("", typeof(Animator), "Right Arm Down-Up"), AnimationCurve.Constant(0f, 1f, 1f));
                Wait(0.5f);
                Check("an edited clip shows at once", Quaternion.Angle(Bone(HumanBodyBones.RightUpperArm).localRotation, Of(rest, HumanBodyBones.RightUpperArm)) > 10f);
                Object.DestroyImmediate(body);
                Wait(2f);
                Check("a deleted clip lets go", !Busy() && Turns().SequenceEqual(rest) && Bone(HumanBodyBones.Hips).localPosition == hips);
                AnimationClip other = Own(new AnimationClip { name = "Other" });
                AnimationUtility.SetEditorCurve(other, EditorCurveBinding.FloatCurve("Hips", typeof(Transform), "m_LocalPosition.y"), AnimationCurve.Constant(0f, 1f, 9f));
                Show(other);
                Wait(1f);
                Check("not a Humanoid clip", !Busy() && Turns().SequenceEqual(rest));
                Show(Own(HumanClip(("Left Arm Down-Up", -0.6f, 0.9f))));
                Wait(0.5f);
                Show(null);
                Wait(2f);
                Check("back to how it stood", !Busy() && Turns().SequenceEqual(rest) && !(bool)touch.GetType().GetProperty("Animated").GetValue(touch));
                Show(clips[clips.Count - 1]);
                Wait(0.5f);
                type.GetMethod("Draw", Any).Invoke(w, null);
            }
            finally
            {
                Object.DestroyImmediate(w);
                foreach (AnimationClip c in clips) Object.DestroyImmediate(c);
            }
            Check("nothing left behind", Left() == left);
        }
    }

    // The clips that come with the module: real steps that repeat without a seam, on the spot, with the license beside them.
    static void WalkAndRunAreReal()
    {
        Type type = Code.GetType("lilMCR.SoftPhysics.SoftMotions", true);
        foreach (string name in new[] { "Walk", "Run" })
        {
            var clip = (AnimationClip)type.GetProperty(name).GetValue(null);
            Check(name + " is there", clip != null);
            Check(name + " is a Humanoid loop", clip.isHumanMotion && clip.isLooping && clip.length > 0.5f && clip.length < 2f);
            string license = Path.Combine(Path.GetDirectoryName(AssetDatabase.GetAssetPath(clip)), "../../THIRD_PARTY_NOTICES.txt");
            Check(name + " license", File.Exists(license) && File.ReadAllText(license).Contains("MIT License"));
            // Saved after an edit, Unity writes every curve twice.
            Check(name + " is stored once", new FileInfo(AssetDatabase.GetAssetPath(clip)).Length < 200000);
            float least = float.MaxValue, most = float.MinValue;
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
            {
                AnimationCurve c = AnimationUtility.GetEditorCurve(clip, b);
                Check($"{name} {b.propertyName} has no seam", Mathf.Abs(c.Evaluate(0f) - c.Evaluate(clip.length)) < 1e-3f);
                Check($"{name} {b.propertyName} moves the body only", b.type == typeof(Animator) && b.path == "");
                if (b.propertyName != "RootT.y" && b.propertyName != "RootT.z") continue;
                for (int i = 0; i <= 60; i++)
                {
                    float v = c.Evaluate(clip.length * i / 60f);
                    if (b.propertyName == "RootT.z") { Check($"{name} on the spot {v:F2}", Mathf.Abs(v) < 0.2f); continue; }
                    least = Mathf.Min(least, v);
                    most = Mathf.Max(most, v);
                }
            }
            Check($"{name} goes up and down {most - least:F3}", most - least > 0.02f && most - least < 0.2f && least > 0.7f);
        }
    }

    // What a pass asks NDMF for is paid by every avatar, also by those without the component.
    static void NoCostWithoutTheComponent()
    {
        object Of(object o, string name) { return o.GetType().GetProperty(name, Any)?.GetValue(o) ?? o.GetType().GetField(name, Any)?.GetValue(o); }
        Type resolver = typeof(AvatarProcessor).Assembly.GetType("nadena.dev.ndmf.PluginResolver", true);
        ConstructorInfo make = resolver.GetConstructors(Any).First(c => c.GetParameters().All(p => p.IsOptional));
        int ours = 0;
        foreach (object phase in (System.Collections.IEnumerable)Of(make.Invoke(make.GetParameters().Select(p => p.DefaultValue).ToArray()), "Passes"))
            foreach (object pass in (System.Collections.IEnumerable)Of(phase, "Item2"))
            {
                var plugin = (string)Of(Of(pass, "Plugin"), "QualifiedName");
                if (!plugin.StartsWith("macaron.") && !plugin.StartsWith("liltoon_MCR")) continue;
                ours++;
                Check($"{plugin}, {Of(pass, "Description")}: asks for nothing", !((System.Collections.IEnumerable)Of(pass, "ActivatePlugins")).Cast<object>().Any());
            }
        Check($"{ours} own passes", ours > 3);
    }

    static void OddMeshesAndScales()
    {
        using (var f = new Fixture(true))
        {
            Mesh empty = f.Patch("Empty", 8, 0.002f, 1f).sharedMesh;
            empty.subMeshCount = 0;
            f.settings.quality = SoftQuality.Ultra;
            Check("a mesh without triangles does no harm", Get(Plan(f), "issue").ToString() == "None");
        }
        foreach (bool right in new[] { false, true })
            using (var f = new Fixture(true))
            {
                Transform bone = right ? f.right : f.left;
                bone.localScale = new Vector3(1f, 1.4f, 1f);
                object plan = Plan(f);
                Check($"names {bone.name}: {Get(plan, "detail")}", Get(plan, "issue").ToString() == "BadScale" && (string)Get(plan, "detail") == bone.name);
            }
    }
}
