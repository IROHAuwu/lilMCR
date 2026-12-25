// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod ShadowLockChecks.Run -logFile <log>
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;

public static class ShadowLockChecks
{
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRShadowLockCheck";
    const string Lock = "Macaron/ShadowLock", FreezeLayer = "Macaron Shadow World Lock";

    static readonly Type Module = typeof(MacaronLightAdjuster).Assembly.GetType("liltoon_MCR.MacaronShadowLock");

    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    static object Read(object target, string name)
    {
        var field = target.GetType().GetField(name, Instance);
        return field != null ? field.GetValue(target) : target.GetType().GetProperty(name, Instance).GetValue(target);
    }

    static Component Find(Transform t, string type) => t.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == type);

    static AnimatorController Controller(GameObject avatar)
        => (AnimatorController)Read(Find(MacaronLightAdjuster.FindAdjuster(avatar), "ModularAvatarMergeAnimator"), "animator");

    static object[] Settings(GameObject avatar)
        => ((IList)Read(Find(MacaronLightAdjuster.FindAdjuster(avatar), "ModularAvatarParameters"), "parameters")).Cast<object>().ToArray();

    static int SyncedBits(GameObject avatar) => Settings(avatar).Sum(p =>
    {
        string type = Read(p, "syncType").ToString();
        if (type == "NotSynced") return 0;
        if (type == "Bool") return 1;
        var width = p.GetType().GetField("bitWidth", Instance);
        int bits = width != null ? (int)width.GetValue(p) : 0;
        return bits > 0 ? bits : 8;
    });

    static Component[] Rows(GameObject avatar, string parameter) => avatar.GetComponentsInChildren<Transform>(true).Select(t => Find(t, "ModularAvatarMenuItem"))
        .Where(i => i != null && ((VRCExpressionsMenu.Control)Read(i, "Control")).parameter?.name == parameter).ToArray();

    static string[] FrozenPaths(GameObject avatar)
    {
        var layer = Controller(avatar).layers.SingleOrDefault(l => l.name == FreezeLayer);
        if (layer == null) return new string[0];
        string[] paths = null;
        foreach (var child in layer.stateMachine.states)
        {
            var clip = (AnimationClip)child.state.motion;
            float value = child.state.name == "On" ? 1f : 0f;
            // Without a PCSS light the layer also tells world-space materials to keep their direction (2).
            var written = AnimationUtility.GetCurveBindings(clip);
            var material = written.Where(b => b.propertyName == "material._MCR_AdjShadowLock").ToArray();
            var bindings = written.Except(material).ToArray();
            Require(material.Length == (bindings.Length == 1 ? MacaronLightAdjuster.TargetRenderers(avatar).Count : 0)
                && material.All(b => AnimationUtility.GetEditorCurve(clip, b).Evaluate(0f) == value * 2f && AnimationUtility.GetAnimatedObject(avatar, b) != null), "world-space materials " + child.state.name);
            Require(bindings.All(b => b.type == typeof(VRCRotationConstraint) && b.propertyName == "FreezeToWorld"
                && AnimationUtility.GetEditorCurve(clip, b).Evaluate(0f) == value
                && AnimationUtility.GetAnimatedObject(avatar, b) != null), "freeze clip " + child.state.name);
            var own = bindings.Select(b => b.path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Require(paths == null || paths.SequenceEqual(own), "both states write the same objects");
            Require(!child.state.writeDefaultValues, "write defaults");
            paths = own;
        }
        Require(layer.stateMachine.defaultState.name == "Off", "off by default");
        return paths;
    }

    static string Describe(GameObject avatar)
    {
        var s = new StringBuilder();
        foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
        {
            s.Append(AnimationUtility.CalculateTransformPath(t, avatar.transform)).Append(' ').Append(t.localPosition.ToString("F3")).Append(t.rotation.eulerAngles.ToString("F3")).Append(" : ")
                .AppendLine(string.Join(",", t.GetComponents<Component>().Select(c => c.GetType().Name)));
            var constraint = t.GetComponent<VRCRotationConstraint>();
            if (constraint != null) s.AppendLine("  source " + constraint.Sources[0].SourceTransform.name + " " + constraint.RotationOffset.ToString("F3"));
        }
        if (MacaronLightAdjuster.FindAdjuster(avatar) == null) return s.ToString();
        foreach (var p in Settings(avatar)) s.AppendLine("setting " + Read(p, "nameOrPrefix"));
        foreach (var p in Controller(avatar).parameters) s.AppendLine($"{p.name} {p.type} {p.defaultFloat} {p.defaultBool}");
        foreach (var layer in Controller(avatar).layers)
            foreach (var child in layer.stateMachine.states)
                s.AppendLine($"{layer.name} {child.state.name} " + string.Join(",", AnimationUtility.GetCurveBindings((AnimationClip)child.state.motion).Select(b => b.path + "/" + b.propertyName)));
        return s.ToString();
    }

    static void Step(bool redo)
    {
        if (redo) Undo.PerformRedo(); else Undo.PerformUndo();
        typeof(MacaronLightAdjuster).Assembly.GetType("liltoon_MCR.MacaronControllerHistory").GetMethod("ApplyPending", Static).Invoke(null, null);
    }

    static void Update(GameObject avatar)
    {
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        MacaronLightAdjuster.Generate(avatar, Folder);
        Undo.CollapseUndoOperations(group);
    }

    static void Select(string label, bool on)
        => MacaronLightAdjuster.SetItemEnabled(Enumerable.Range(0, MacaronLightAdjuster.ItemCount).Single(i => MacaronLightAdjuster.ItemLabel(i) == ML.T(label)), on);

    static Transform AddRig(GameObject avatar)
    {
        var rig = new GameObject(MacaronContainer.PcssLightName).transform;
        rig.SetParent(MacaronContainer.EnsureRoot(avatar), false);
        rig.localPosition = Vector3.up;
        var heading = new GameObject("Heading").transform;
        heading.SetParent(rig, false);
        heading.localRotation = Quaternion.Euler(0f, -30f, 0f);
        var direction = new GameObject("Direction").transform;
        direction.SetParent(heading, false);
        direction.localRotation = Quaternion.Euler(-40f, 0f, 0f);
        var light = new GameObject("Key Light").AddComponent<Light>();
        light.transform.SetParent(direction, false);
        light.transform.localPosition = Vector3.forward * 2f;
        light.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        return rig;
    }

    static void WithAvatar(Action<GameObject, Material> check, bool emptyScene = true)
    {
        if (emptyScene) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        MacaronCore.EnsureFolder(Folder);
        var selection = Enumerable.Range(0, MacaronLightAdjuster.ItemCount).Select(MacaronLightAdjuster.ItemEnabled).ToArray();
        GameObject avatar = null;
        try
        {
            for (int i = 0; i < selection.Length; i++) MacaronLightAdjuster.SetItemEnabled(i, true);
            avatar = new GameObject("ShadowLockCheck");
            avatar.transform.rotation = Quaternion.Euler(0f, 57f, 0f);
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            body.transform.SetParent(avatar.transform, false);
            var material = new Material(MacaronCore.MainShader);
            AssetDatabase.CreateAsset(material, Folder + "/Body.mat");
            body.GetComponent<Renderer>().sharedMaterial = material;
            check(avatar, material);
        }
        finally
        {
            for (int i = 0; i < selection.Length; i++) MacaronLightAdjuster.SetItemEnabled(i, selection[i]);
            if (emptyScene) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            else UnityEngine.Object.DestroyImmediate(avatar);
            AssetDatabase.DeleteAsset(Folder);
        }
    }

    // Without the submenu: no toggle, no objects, no synced bit. With it: one Bool more than the three radials.
    static void CheckCost() => WithAvatar((avatar, material) =>
    {
        var rig = AddRig(avatar);
        Select("陰影方向", false);
        Update(avatar);
        int without = SyncedBits(avatar);
        Require(!Controller(avatar).parameters.Any(p => p.name.StartsWith(Lock, StringComparison.Ordinal)), "parameter without the submenu");
        Require(Rows(avatar, Lock).Length == 0 && rig.GetComponent<VRCRotationConstraint>() == null
            && avatar.GetComponentsInChildren<VRCContactReceiver>(true).Length == 0, "objects without the submenu");
        MacaronLook look;
        Require(!MacaronCore.CollectAnimatedMaterials(avatar).Look.TryGetValue(material, out look), "shader code without the submenu: " + look);

        Select("陰影方向", true);
        Update(avatar);
        int radials = Settings(avatar).Where(p => new[] { "Macaron/ShadowFix", "Macaron/ShadowYaw", "Macaron/ShadowPitch" }.Contains((string)Read(p, "nameOrPrefix")))
            .Sum(p => p.GetType().GetField("bitWidth", Instance)?.GetValue(p) is int bits && bits > 0 ? bits : 8);
        Require(SyncedBits(avatar) == without + radials + 1, "the toggle costs one bit");
        var setting = Settings(avatar).Single(p => ((string)Read(p, "nameOrPrefix")).StartsWith(Lock, StringComparison.Ordinal));
        Require((string)Read(setting, "nameOrPrefix") == Lock && Read(setting, "syncType").ToString() == "Bool" && (float)Read(setting, "defaultValue") == 0f, "only the toggle is synced, off by default");
        Require(Rows(avatar, Lock).Length == 1 && Rows(avatar, Lock)[0].transform.parent == Rows(avatar, "Macaron/Active")[0].transform.root.GetComponentsInChildren<Transform>(true)
            .First(t => t.name == ML.T("陰影方向")), "toggle inside the shadow direction submenu");
        Require(avatar.GetComponentsInChildren<VRCContactReceiver>(true).Length == 2 && avatar.GetComponentsInChildren<VRCContactSender>(true).Length == 1, "contacts");
        Require(MacaronCore.CollectAnimatedMaterials(avatar).Look.TryGetValue(material, out look) && look == MacaronLook.ShadowLock
            && MacaronCore.CollectAnimatedMaterials(avatar).Depth.Count == 0, "shader code with the submenu: " + look);

        Select("陰影方向", false);
        Update(avatar);
        Require(SyncedBits(avatar) == without && rig.GetComponent<VRCRotationConstraint>() == null
            && avatar.GetComponentsInChildren<VRCContactReceiver>(true).Length == 0, "removed with the submenu");
    });

    // The light keeps its direction, angles and hierarchy; Undo and Redo go back and forth in one step.
    static void CheckUndo() => WithAvatar((avatar, material) =>
    {
        var rig = AddRig(avatar);
        var light = rig.GetComponentInChildren<Light>(true).transform;
        Quaternion before = light.rotation;
        string none = Describe(avatar);
        Update(avatar);
        string all = Describe(avatar);
        Require(FrozenPaths(avatar).Length == 2, "the light and the measured frame freeze together");
        Require(Quaternion.Angle(before, light.rotation) < 0.01f, "light direction changed");
        var constraint = rig.GetComponent<VRCRotationConstraint>();
        Require(Quaternion.Angle(rig.rotation, constraint.Sources[0].SourceTransform.rotation * Quaternion.Euler(constraint.RotationOffset)) < 0.01f, "constraint keeps the rotation");
        for (int i = 0; i < 2; i++)
        {
            Update(avatar);
            Require(Describe(avatar) == all, "a second update changed something");
            Step(false);
        }
        Require(Describe(avatar) == all, "undo of an update without changes");

        Select("陰影方向", false);
        Update(avatar);
        string without = Describe(avatar);
        Require(!without.Contains("World Lock") && !without.Contains(nameof(VRCRotationConstraint)), "removed");
        Step(false);
        Require(Describe(avatar) == all, "undo of the removal\n" + all + "\n---\n" + Describe(avatar));
        Step(true);
        Require(Describe(avatar) == without, "redo of the removal");
        Step(false);
        Step(false);
        Require(Describe(avatar) == none, "undo of the first menu\n" + none + "\n---\n" + Describe(avatar));
        Step(true);
        Require(Describe(avatar) == all, "redo of the first menu");
    });

    // A menu made before this version has no lock: "update menu only" adds it. A light that is added later joins the lock.
    static void CheckUpgrade() => WithAvatar((avatar, material) =>
    {
        Update(avatar);
        Require(FrozenPaths(avatar).Length == 1, "contact shadow only");
        var controller = Controller(avatar);
        string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(controller));
        controller.layers = controller.layers.Where(l => l.name != FreezeLayer && !l.name.StartsWith("Macaron ShadowLock", StringComparison.Ordinal)).ToArray();
        controller.parameters = controller.parameters.Where(p => !p.name.StartsWith(Lock, StringComparison.Ordinal)).ToArray();
        UnityEngine.Object.DestroyImmediate(Rows(avatar, Lock)[0].gameObject);
        UnityEngine.Object.DestroyImmediate(MacaronLightAdjuster.FindAdjuster(avatar).Find("World Lock").gameObject);
        var parameters = Find(MacaronLightAdjuster.FindAdjuster(avatar), "ModularAvatarParameters");
        var list = (IList)Read(parameters, "parameters");
        for (int i = list.Count - 1; i >= 0; i--) if ((string)Read(list[i], "nameOrPrefix") == Lock) list.RemoveAt(i);

        AddRig(avatar);
        MacaronLightAdjuster.SyncManagedLights(avatar);
        Require(FrozenPaths(avatar).Length == 0 && avatar.GetComponentsInChildren<VRCRotationConstraint>(true).Length == 0, "an old menu stays as it is");

        var window = ScriptableObject.CreateInstance<MacaronConverter>();
        try
        {
            typeof(MacaronConverter).GetField("avatar", Instance).SetValue(window, avatar);
            typeof(MacaronConverter).GetMethod("RunMenuOnly", Instance).Invoke(window, null);
        }
        finally { UnityEngine.Object.DestroyImmediate(window); }
        Require(Rows(avatar, Lock).Length == 1 && FrozenPaths(avatar).Length == 2, "upgrade");
        Require(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(Controller(avatar))) == guid, "controller GUID");

        UnityEngine.Object.DestroyImmediate(MacaronContainer.FindPcssRig(avatar).gameObject);
        MacaronLightAdjuster.SyncManagedLights(avatar);
        Require(FrozenPaths(avatar).Length == 1, "light removed");
        AddRig(avatar);
        MacaronLightAdjuster.SyncManagedLights(avatar);
        Require(FrozenPaths(avatar).Length == 2, "light added after the menu");
    });

    // "Remove PCSS" only switches a light off that is part of a Prefab: world-space materials then keep their own direction again.
    static void CheckSwitchedOffLight() => WithAvatar((avatar, material) =>
    {
        var rig = AddRig(avatar);
        Update(avatar);
        Require(FrozenPaths(avatar).Length == 2, "with the light");
        rig.gameObject.SetActive(false);
        MacaronLightAdjuster.SyncManagedLights(avatar);
        Require(FrozenPaths(avatar).Length == 2, "a light that a menu toggle switches on later");
        var light = rig.GetComponentInChildren<Light>(true);
        light.enabled = false;
        MacaronLightAdjuster.SyncManagedLights(avatar);
        Require(FrozenPaths(avatar).Length == 1, "a removed light still counts");   // also checks the material value 2
        light.enabled = true;
        rig.gameObject.SetActive(true);
        MacaronLightAdjuster.SyncManagedLights(avatar);
        Require(FrozenPaths(avatar).Length == 2, "light switched on again");
    }, false);

    // A rotation constraint the user put on the light is neither changed, animated nor removed.
    static void CheckOwnConstraint() => WithAvatar((avatar, material) =>
    {
        var constraint = AddRig(avatar).gameObject.AddComponent<VRCRotationConstraint>();
        constraint.Sources.Add(new VRC.Dynamics.VRCConstraintSource(avatar.transform, 1f));
        constraint.FreezeToWorld = true;
        string before = EditorJsonUtility.ToJson(constraint);
        Update(avatar);
        Require(FrozenPaths(avatar).Length == 1, "the user's constraint is animated");
        Select("陰影方向", false);
        Update(avatar);
        Require(constraint != null && EditorJsonUtility.ToJson(constraint) == before, "the user's constraint was changed");
    });

    // Receiver value -> material value gives the locked front back; receivers that do not work give no valid front.
    static void CheckMeasure() => WithAvatar((avatar, material) =>
    {
        Update(avatar);
        var proximity = Module.GetMethod("Proximity", Static);
        var curves = new[] { "ShadowLockX", "ShadowLockZ" }.Select(n =>
        {
            var clip = (AnimationClip)Controller(avatar).layers.Single(l => l.name == "Macaron " + n).stateMachine.defaultState.motion;
            var binding = AnimationUtility.GetCurveBindings(clip).Single();
            Require(binding.propertyName == "material._MCR_Adj" + n && material.HasProperty("_MCR_Adj" + n), "binding " + n);
            return AnimationUtility.GetEditorCurve(clip, binding);
        }).ToArray();
        float worst = 0f;
        for (int a = 0; a < 360; a += 3)
        {
            float sin = Mathf.Sin(a * Mathf.Deg2Rad), cos = Mathf.Cos(a * Mathf.Deg2Rad);
            float x = curves[0].Evaluate((float)proximity.Invoke(null, new object[] { sin })), z = curves[1].Evaluate((float)proximity.Invoke(null, new object[] { cos }));
            worst = Mathf.Max(worst, Vector2.Angle(new Vector2(sin, cos), new Vector2(x, z)));
            Require(Mathf.Abs(x * x + z * z - 1f) < 0.01f, "length at " + a);
        }
        Require(worst < 0.05f, "angle error " + worst);
        foreach (float dead in new[] { 0f, 1f })
        {
            float x = curves[0].Evaluate(dead), z = curves[1].Evaluate(dead);
            Require(Mathf.Abs(x * x + z * z - 1f) > 0.25f, "a dead receiver gives a valid front");
        }
        var defaults = Controller(avatar).parameters.Where(p => p.name == Lock + "X" || p.name == Lock + "Z").OrderBy(p => p.name).Select(p => p.defaultFloat).ToArray();
        Require(Mathf.Abs(curves[0].Evaluate(defaults[0])) < 1e-3f && Mathf.Abs(curves[1].Evaluate(defaults[1]) - 1f) < 1e-3f, "default front");
    });

    // World-space contact shadows read the menu angles on the world axes, so the menu starts at that direction.
    static void CheckWorldDefaults() => WithAvatar((avatar, material) =>
    {
        material.SetFloat("_MCR_ShadowEnable", 1f);
        material.SetFloat("_MCR_ShadowSpace", 2f);
        material.SetVector("_MCR_ShadowDirection", new Vector4(1f, 1f, 0f, 0f));
        float yaw, pitch;
        MacaronLightAdjuster.ResolveShadowDirectionParamDefaults(avatar, MacaronLightAdjuster.TargetRenderers(avatar), out yaw, out pitch);
        Require(Mathf.Abs(yaw - 0.75f) < 1e-3f && Mathf.Abs(pitch - 0.75f) < 1e-3f, "world direction " + yaw + " " + pitch);
        AddRig(avatar);
        MacaronLightAdjuster.ResolveShadowDirectionParamDefaults(avatar, MacaronLightAdjuster.TargetRenderers(avatar), out yaw, out pitch);
        Require(Mathf.Abs(yaw - 210f / 360f) < 1e-3f && Mathf.Abs(pitch - 130f / 180f) < 1e-3f, "PCSS light first " + yaw + " " + pitch);
    });

    static void CheckTexts()
    {
        var expected = new[]
        {
            new[] { "鎖定世界方向", "Lock to World", "ワールドに固定", "월드 방향 고정" },
            new[] { "固定陰影方向", "Custom Shadow Direction" },
            new[] { "固定方向強度", "Custom Light Direction" },
        };
        var rows = typeof(ML).GetFields(Static).Select(f => f.GetValue(null)).OfType<string[][]>().SelectMany(r => r).ToArray();
        foreach (var texts in expected)
        {
            var row = rows.Where(r => r.Length == 4 && r[0] == texts[0]).ToArray();
            Require(row.Length == 1 && texts.SequenceEqual(row[0].Take(texts.Length)), "texts of " + texts[0]);
        }
    }

    public static string RunAll()
    {
        int failed = 0, passed = 0;
        var log = new StringBuilder();
        foreach (var test in new Action[] { CheckCost, CheckUndo, CheckUpgrade, CheckSwitchedOffLight, CheckOwnConstraint, CheckMeasure, CheckWorldDefaults, CheckTexts })
        {
            try { test(); log.AppendLine("SHADOW LOCK PASS " + test.Method.Name); passed++; }
            catch (Exception e) { log.AppendLine("SHADOW LOCK FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        log.Append($"SHADOW LOCK RESULT passed={passed} failed={failed}");
        return log.ToString();
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        string result = RunAll();
        foreach (string line in result.Split('\n')) Debug.Log(line);
        EditorApplication.Exit(result.EndsWith("failed=0", StringComparison.Ordinal) ? 0 : 1);
    }
}
