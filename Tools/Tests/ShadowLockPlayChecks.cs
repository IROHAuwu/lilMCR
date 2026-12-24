// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Needs a graphics device and must not get -quit or -nographics: it enters Play Mode, turns an avatar and compares the
// shader's contact shadow direction with the direction toward the PCSS light.
// Unity -batchmode -projectPath <copy> -executeMethod ShadowLockPlayChecks.Run -logFile <log>
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Contact.Components;

public static class ShadowLockPlayChecks
{
    const string Folder = "Assets/lilMCRShadowLockPlay";
    const float Yaw = 0.6f, Pitch = 0.72f;   // menu values

    static IEnumerator steps;
    static int lastFrame, failed, passed;
    static double deadline;
    static bool[] selection;
    static GameObject avatar, plain;   // plain: no PCSS light
    static Animator animator;
    static Renderer body;
    static Transform rig;
    static Light key;
    static Camera camera;
    static RenderTexture target;

    static string Function(string source, string head)
    {
        int start = source.IndexOf(head, StringComparison.Ordinal);
        if (start < 0) throw new Exception("not found: " + head);
        return source.Substring(start, source.IndexOf("\n}", start, StringComparison.Ordinal) + 2 - start) + "\n";
    }

    // The direction functions of custom_insert.hlsl as they are, drawn as a world-space direction.
    static Shader Probe()
    {
        string insert = AssetDatabase.FindAssets("custom_insert").Select(AssetDatabase.GUIDToAssetPath).Single(p => p.EndsWith("lilMCR/custom_insert.hlsl", StringComparison.Ordinal));
        string source = File.ReadAllText(insert);
        string[] floats = { "_MCR_ShadowSpace", "_MCR_AdjShadowStrength", "_MCR_AdjShadowYaw", "_MCR_AdjShadowPitch", "_MCR_AdjShadowLock", "_MCR_AdjShadowLockX", "_MCR_AdjShadowLockZ" };
        string[] vectors = { "_MCR_ShadowDirection", "_MCR_AvatarBasisX", "_MCR_AvatarBasisY", "_MCR_AvatarBasisZ" };
        string text = "Shader \"Hidden/ShadowLockProbe\" { Properties {\n"
            + string.Concat(floats.Select(f => f + "(\"\", Float) = 0\n")) + string.Concat(vectors.Select(v => v + "(\"\", Vector) = (0,0,0,0)\n"))
            + "} SubShader { Cull Off Pass { CGPROGRAM\n#pragma vertex vert\n#pragma fragment frag\n#pragma target 5.0\n#define _MCR_SHADOW_LOCK_ON\n#include \"UnityCG.cginc\"\n"
            + "#define MCR_EPS 1e-6\n#define LIL_MATRIX_M unity_ObjectToWorld\nstatic const float4x4 worldView = {1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1};\n#define LIL_MATRIX_V worldView\n"
            + string.Concat(floats.Select(f => "float " + f + ";\n")) + string.Concat(vectors.Select(v => "float4 " + v + ";\n"))
            + "bool Macaron_LocalVisible() { return true; }\n"
            + Function(source, "float3 MCR_LightDirViewLocked(") + Function(source, "float MCR_ShadowLock(") + Function(source, "float3 MCR_ShadowLightDirView(")
            + "float4 vert(float4 v : POSITION) : SV_Position { return UnityObjectToClipPos(v); }\nfloat4 frag() : SV_Target { return float4(MCR_ShadowLightDirView(), 1); }\nENDCG } } }\n";
        File.WriteAllText(Folder + "/Probe.shader", text);
        AssetDatabase.ImportAsset(Folder + "/Probe.shader");
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(Folder + "/Probe.shader");
        if (shader == null || ShaderUtil.ShaderHasError(shader)) throw new Exception("probe shader");
        return shader;
    }

    static Vector3 Contact()
    {
        camera.transform.position = body.transform.position - Vector3.forward * 5f;
        camera.Render();
        var old = RenderTexture.active;
        RenderTexture.active = target;
        var pixel = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        pixel.ReadPixels(new Rect(8, 8, 1, 1), 0, 0);
        RenderTexture.active = old;
        Color c = pixel.GetPixel(0, 0);
        UnityEngine.Object.DestroyImmediate(pixel);
        if (c.a < 0.5f) throw new Exception("the body was not drawn");
        return new Vector3(c.r, c.g, c.b);
    }

    static Vector3 Pcss() => (key.transform.position - rig.position).normalized;
    static Vector3 Local(Vector3 world) => Quaternion.Inverse(avatar.transform.rotation) * world;

    static void Near(string name, Vector3 a, Vector3 b, float limit = 0.5f)
    {
        float angle = Vector3.Angle(a, b);
        bool ok = angle <= limit && Mathf.Abs(a.magnitude - 1f) < 0.01f;
        Debug.Log("SHADOW LOCK PLAY " + (ok ? "PASS " : "FAIL ") + name + " " + angle.ToString("F3", CultureInfo.InvariantCulture) + " deg " + a.ToString("F3") + " " + b.ToString("F3"));
        if (ok) passed++; else failed++;
    }

    static void Setup()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        MacaronCore.EnsureFolder(Folder);
        selection = Enumerable.Range(0, MacaronLightAdjuster.ItemCount).Select(MacaronLightAdjuster.ItemEnabled).ToArray();
        for (int i = 0; i < selection.Length; i++) MacaronLightAdjuster.SetItemEnabled(i, true);

        avatar = new GameObject("ShadowLockPlay");
        avatar.transform.SetPositionAndRotation(new Vector3(3f, 0f, -2f), Quaternion.Euler(0f, 57f, 0f));
        body = GameObject.CreatePrimitive(PrimitiveType.Sphere).GetComponent<Renderer>();
        body.name = "Body";
        body.transform.SetParent(avatar.transform, false);
        body.transform.localPosition = Vector3.up;
        var material = new Material(MacaronCore.MainShader);
        AssetDatabase.CreateAsset(material, Folder + "/Body.mat");
        body.sharedMaterial = material;

        rig = new GameObject(MacaronContainer.PcssLightName).transform;
        rig.SetParent(MacaronContainer.EnsureRoot(avatar), false);
        rig.localPosition = Vector3.up;
        var heading = new GameObject("Heading").transform;
        heading.SetParent(rig, false);
        heading.localRotation = Quaternion.Euler(0f, -30f, 0f);
        var direction = new GameObject("Direction").transform;
        direction.SetParent(heading, false);
        direction.localRotation = Quaternion.Euler(-40f, 0f, 0f);
        key = new GameObject("Key Light").AddComponent<Light>();
        key.transform.SetParent(direction, false);
        key.transform.localPosition = Vector3.forward * 2f;
        key.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

        MacaronLightAdjuster.Generate(avatar, Folder);
        avatar.AddComponent<Animator>();
        var descriptor = avatar.AddComponent<VRCAvatarDescriptor>();
        descriptor.customizeAnimationLayers = true;
        descriptor.baseAnimationLayers = new[] { VRCAvatarDescriptor.AnimLayerType.Base, VRCAvatarDescriptor.AnimLayerType.Additive,
            VRCAvatarDescriptor.AnimLayerType.Gesture, VRCAvatarDescriptor.AnimLayerType.Action, VRCAvatarDescriptor.AnimLayerType.FX }
            .Select(type => new VRCAvatarDescriptor.CustomAnimLayer { type = type, isDefault = true }).ToArray();
        descriptor.specialAnimationLayers = new[] { VRCAvatarDescriptor.AnimLayerType.Sitting, VRCAvatarDescriptor.AnimLayerType.TPose, VRCAvatarDescriptor.AnimLayerType.IKPose }
            .Select(type => new VRCAvatarDescriptor.CustomAnimLayer { type = type, isDefault = true }).ToArray();

        // The same direction as the light's own (yaw 30, pitch 40).
        var probe = new Material(Probe());
        float cp = Mathf.Cos(40f * Mathf.Deg2Rad);
        probe.SetVector("_MCR_ShadowDirection", new Vector4(Mathf.Sin(30f * Mathf.Deg2Rad) * cp, Mathf.Sin(40f * Mathf.Deg2Rad), Mathf.Cos(30f * Mathf.Deg2Rad) * cp, 0f));
        probe.SetVector("_MCR_AvatarBasisX", Vector3.left);
        probe.SetVector("_MCR_AvatarBasisY", Vector3.up);
        probe.SetVector("_MCR_AvatarBasisZ", Vector3.forward);
        AssetDatabase.CreateAsset(probe, Folder + "/Probe.mat");
        body.sharedMaterial = probe;

        plain = new GameObject("ShadowLockPlain");
        plain.transform.SetPositionAndRotation(new Vector3(-20f, 0f, 0f), Quaternion.Euler(0f, 90f, 0f));
        var plainBody = GameObject.CreatePrimitive(PrimitiveType.Sphere).GetComponent<Renderer>();
        plainBody.name = "Body";
        plainBody.transform.SetParent(plain.transform, false);
        plainBody.transform.localPosition = Vector3.up;
        plainBody.sharedMaterial = material;
        MacaronLightAdjuster.Generate(plain, Folder);
        plain.AddComponent<Animator>();
        EditorUtility.CopySerialized(descriptor, plain.AddComponent<VRCAvatarDescriptor>());
        var plainProbe = new Material(probe);
        AssetDatabase.CreateAsset(plainProbe, Folder + "/PlainProbe.mat");
        plainBody.sharedMaterial = plainProbe;

        camera = new GameObject("Camera").AddComponent<Camera>();
        camera.enabled = false;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        target = new RenderTexture(16, 16, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        camera.targetTexture = target;
        camera.fieldOfView = 5f;
    }

    static IEnumerator Wait(int frames) { for (int i = 0; i < frames; i++) yield return null; }

    // NDMF builds the avatar when Play Mode starts: the checks run on the built avatar and its merged FX controller.
    static void UseBuiltAvatar(GameObject built)
    {
        avatar = built;
        var fx = avatar.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
        if (fx == null) throw new Exception("NDMF did not build the avatar");
        animator = avatar.GetComponent<Animator>();
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.runtimeAnimatorController = fx;
        // The SDK binds the receivers when they start, before the merged controller is on this Animator.
        foreach (var r in avatar.GetComponentsInChildren<VRCContactReceiver>(true)) r.paramAccess = new VRC.Dynamics.AnimParameterAccessAvatarSDK(animator, r.parameter);
        rig = MacaronContainer.FindPcssRig(avatar);
        key = rig != null ? rig.GetComponentInChildren<Light>(true) : null;
        body = avatar.GetComponentsInChildren<Renderer>(true).Single(r => r.name == "Body");
        if (body.sharedMaterial.shader.name != "Hidden/ShadowLockProbe") throw new Exception("probe material " + body.sharedMaterial.shader.name);
    }

    static void Set(string name, float value)
    {
        var parameter = animator.parameters.Single(p => p.name == name);
        if (parameter.type == AnimatorControllerParameterType.Bool) animator.SetBool(name, value > 0.5f);
        else animator.SetFloat(name, value);
    }

    static IEnumerator Checks()
    {
        yield return Wait(10);
        UseBuiltAvatar(avatar);
        foreach (float scale in new[] { 1f, 0.4f, 3f })
        {
            string at = " (scale " + scale.ToString(CultureInfo.InvariantCulture) + ")";
            avatar.transform.localScale = Vector3.one * scale;
            avatar.transform.rotation = Quaternion.Euler(0f, 57f, 0f);
            Set("Macaron/ShadowLock", 0f);
            Set("Macaron/ShadowFix", 0f);
            yield return Wait(6);
            Near("authored direction" + at, Contact(), Pcss());
            Near("the constraint adds no rotation" + at, rig.forward, avatar.transform.forward, 0.05f);
            Vector3 authored = Local(Pcss());

            Set("Macaron/ShadowFix", 1f);
            Set("Macaron/ShadowYaw", Yaw);
            Set("Macaron/ShadowPitch", Pitch);
            yield return Wait(6);
            Near("menu direction" + at, Contact(), Pcss());
            Vector3 custom = Local(Pcss());
            avatar.transform.rotation = Quaternion.Euler(0f, 200f, 0f);
            yield return Wait(4);
            Near("unlocked light turns with the avatar" + at, Local(Pcss()), custom, 0.05f);
            Near("unlocked contact shadow turns with the avatar" + at, Local(Contact()), custom);

            Vector3 world = Pcss();
            Set("Macaron/ShadowLock", 1f);
            yield return Wait(4);
            Near("locking keeps the light" + at, Pcss(), world, 0.05f);
            Near("locking keeps the contact shadow" + at, Contact(), world);
            for (int turn = 0; turn < 360; turn += 45)
            {
                avatar.transform.SetPositionAndRotation(new Vector3(3f, 0f, -2f + turn / 90f), Quaternion.Euler(0f, 215f + turn, 0f));
                body.transform.localRotation = Quaternion.Euler(0f, turn / 3f, 0f);   // hips turning on their own
                yield return Wait(3);
                Near("locked light, turned " + turn + at, Pcss(), world, 0.05f);
                Near("locked contact shadow, turned " + turn + at, Contact(), world);
            }
            body.transform.localRotation = Quaternion.identity;

            Set("Macaron/ShadowYaw", 0.1f);
            Set("Macaron/ShadowPitch", 0.35f);
            yield return Wait(4);
            Near("the angles still work while locked" + at, Contact(), Pcss());
            Require(Vector3.Angle(Pcss(), world) > 20f, "angles while locked" + at);

            Set("Macaron/ShadowFix", 0f);
            yield return Wait(4);
            Near("authored direction, locked" + at, Contact(), Pcss());

            if (scale == 1f)
            {
                foreach (var r in avatar.GetComponentsInChildren<VRCContactReceiver>(true)) r.enabled = false;
                Set("Macaron/ShadowLockX", 0f);
                Set("Macaron/ShadowLockZ", 0f);
                yield return Wait(4);
                Near("without working contacts the front is world +Z", Contact(), authored);
                foreach (var r in avatar.GetComponentsInChildren<VRCContactReceiver>(true)) r.enabled = true;
                yield return Wait(4);
            }

            Set("Macaron/ShadowFix", 1f);
            Set("Macaron/ShadowYaw", Yaw);
            Set("Macaron/ShadowPitch", Pitch);
            Set("Macaron/ShadowLock", 0f);
            yield return Wait(4);
            Near("unlocking returns the light" + at, Local(Pcss()), custom, 0.05f);
            Near("unlocking returns the contact shadow" + at, Local(Contact()), custom);
            avatar.transform.rotation = Quaternion.Euler(0f, 300f, 0f);
            yield return Wait(4);
            Near("the light turns with the avatar again" + at, Local(Pcss()), custom, 0.05f);
            Near("the contact shadow turns with the avatar again" + at, Local(Contact()), custom);
        }

        // World-space material without the lock: the menu angles are on the world axes.
        body.sharedMaterial.SetFloat("_MCR_ShadowSpace", 2f);
        float yaw = Mathf.Lerp(-180f, 180f, Yaw) * Mathf.Deg2Rad, pitch = Mathf.Lerp(-90f, 90f, Pitch) * Mathf.Deg2Rad;
        var axes = new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
        foreach (float turn in new[] { 0f, 130f })
        {
            avatar.transform.rotation = Quaternion.Euler(0f, turn, 0f);
            yield return Wait(4);
            Near("world-space material, turned " + turn, Contact(), axes);
        }
        Set("Macaron/ShadowLock", 1f);
        yield return Wait(4);
        Near("world-space material, locked", Contact(), Pcss());

        // Without a PCSS light the direction of a world-space material is locked already: the toggle must not move it.
        UseBuiltAvatar(plain);
        Set("Macaron/ShadowYaw", Yaw);
        Set("Macaron/ShadowPitch", Pitch);
        foreach (float strength in new[] { 1f, 0.5f, 0f })
        {
            string at = ", no PCSS light, strength " + strength.ToString(CultureInfo.InvariantCulture);
            Set("Macaron/ShadowFix", strength);
            foreach (float space in new[] { 2f, 0f })
            {
                string name = (space == 2f ? "world-space" : "avatar-space") + " material" + at;
                body.sharedMaterial.SetFloat("_MCR_ShadowSpace", space);
                avatar.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                yield return Wait(6);
                Vector3 before = Contact();
                if (space == 2f && strength == 1f) Near(name + " on the world axes", before, axes);
                Set("Macaron/ShadowLock", 1f);
                yield return Wait(1);
                Near(name + ", first frame locked", Contact(), before);
                yield return Wait(4);
                Near(name + ", locked", Contact(), before);
                avatar.transform.rotation = Quaternion.Euler(0f, 215f, 0f);
                yield return Wait(4);
                Near(name + ", locked and turned", Contact(), before);
                Set("Macaron/ShadowLock", 0f);
                yield return Wait(4);
                Near(name + ", unlocked", Contact(), space == 2f ? before : Quaternion.Euler(0f, 125f, 0f) * before);
            }
        }
    }

    static void Require(bool ok, string message)
    {
        if (ok) { passed++; return; }
        failed++;
        Debug.Log("SHADOW LOCK PLAY FAIL " + message);
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            if (EditorApplication.timeSinceStartup > deadline) Finish("Play Mode did not start");
            return;
        }
        if (Time.frameCount == lastFrame) return;
        lastFrame = Time.frameCount;
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) { Finish("timeout"); return; }
            if (!Advance(steps)) Finish(null);
        }
        catch (Exception e) { Finish(e.ToString()); }
    }

    static bool Advance(IEnumerator e)
    {
        if (e.Current is IEnumerator inner && Advance(inner)) return true;
        return e.MoveNext();
    }

    static void Finish(string error)
    {
        EditorApplication.update -= Tick;
        if (error != null) { failed++; Debug.Log("SHADOW LOCK PLAY FAIL " + error); }
        for (int i = 0; i < selection.Length; i++) MacaronLightAdjuster.SetItemEnabled(i, selection[i]);
        Debug.Log($"SHADOW LOCK PLAY RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        try
        {
            Setup();
            steps = Checks();
            deadline = EditorApplication.timeSinceStartup + 300.0;
            // Without a domain reload this class keeps its state in Play Mode.
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }
        catch (Exception e)
        {
            Debug.Log("SHADOW LOCK PLAY FAIL " + e);
            EditorApplication.Exit(1);
        }
    }
}
