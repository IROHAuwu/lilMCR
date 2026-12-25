// Copy to Assets/Editor in a Unity project containing lilMCR, lilMCR PCSS, the VRChat SDK, NDMF and Modular Avatar.
// Unity -batchmode -projectPath <copy> -executeMethod WorldShadowVolumeChecks.Run -logFile <log>   (with a graphics device)
// In an open editor: WorldShadowVolumeChecks.RunAll(). Everything happens in preview scenes; the open scene is not touched.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

// VRChat places the name plate and chat box above the renderer bounds it finds while the avatar loads. The World Shadow
// volume must not raise them then, and must cast exactly the same shadow afterwards, for new and for older modules.
public static class WorldShadowVolumeChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRWorldShadowCheck";
    static Scene scene;
    static GameObject avatar;
    static StringBuilder log;

    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    static Transform Module => MacaronContainer.FindWorldShadow(avatar);
    static Transform Projection => MacaronWorldShadow.FindProjection(Module);
    static AnimationClip Clip => (AnimationClip)((AnimatorController)Projection.parent.GetComponent<Animator>().runtimeAnimatorController).layers[0].stateMachine.defaultState.motion;

    static GameObject Put(GameObject go) { SceneManager.MoveGameObjectToScene(go, scene); return go; }

    static void NewAvatar(float scale)
    {
        MacaronCore.EnsureFolder(Folder);
        avatar = Put(new GameObject("WorldShadowCheck"));
        avatar.AddComponent<Animator>();
        avatar.AddComponent<VRCAvatarDescriptor>();
        var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        body.name = "Body"; body.layer = 9;
        Object.DestroyImmediate(body.GetComponent<Collider>());
        body.transform.SetParent(avatar.transform, false);
        body.transform.localPosition = Vector3.up * .8f;
        body.transform.localScale = new Vector3(.4f, .8f, .4f);
        var material = new Material(MacaronCore.MainShader);
        AssetDatabase.CreateAsset(material, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Body.mat"));
        body.GetComponent<Renderer>().sharedMaterial = material;
        avatar.transform.localScale = Vector3.one * scale;
        AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("lilMCR.PCSS.LilMCRPcssSetup")).First(t => t != null)
            .GetMethods(All).First(m => m.Name == "Apply" && m.GetParameters().Length == 2).Invoke(null, new object[] { avatar, null });
        Require(MacaronWorldShadow.HasPcss(avatar), "PCSS was not applied");
        MacaronWorldShadow.Generate(avatar, Folder, 0, new Vector3(.3f, .8f, .5f));
    }

    // The module as versions up to 2.3.0 made it.
    static void MakeOld()
    {
        var p = Projection;
        var filter = p.GetComponent<MeshFilter>();
        var mesh = Object.Instantiate(filter.sharedMesh);
        mesh.vertices = mesh.vertices.Select(v => v * MacaronWorldShadow.VolumeScale).ToArray();
        mesh.RecalculateBounds();
        filter.sharedMesh = mesh;
        p.GetComponent<MeshRenderer>().sharedMaterial.SetFloat("_VolumeScale", 1);
        p.localPosition = p.parent.Find("Capture").localPosition;
        p.localScale = Vector3.one;
        var clip = Clip;
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Projection", typeof(GameObject), "m_IsActive"), new AnimationCurve(new Keyframe(0, 1)));
        foreach (string axis in new[] { "x", "y", "z" })
            foreach (string property in new[] { "m_LocalScale.", "m_LocalPosition." })
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Projection", typeof(Transform), property + axis), null);
    }

    static float Top(bool withModule) =>
        avatar.GetComponentsInChildren<Renderer>(true)
        .Where(r => withModule || !r.transform.IsChildOf(Module)).Max(r => r.bounds.max.y);

    static void Play(float time) => Clip.SampleAnimation(Projection.parent.gameObject, time);

    static void CheckLoading(string step)
    {
        float body = Top(false);
        // Safety settings can block animations or shaders: nothing may show the volume then.
        Require(!Projection.gameObject.activeSelf && !Module.GetComponentInChildren<Camera>(true).gameObject.activeSelf, step + ": volume or camera on without animations");
        Require(Projection.GetComponent<Renderer>().sharedMaterial.GetTag("VRCFallback", false) == "Hidden", step + ": volume visible with blocked shaders");
        foreach (float t in new[] { -1f, 0f, MacaronWorldShadow.RevealDelay * .95f })
        {
            if (t >= 0) Play(t);
            Require(Mathf.Abs(Top(true) - body) < 1e-4f, step + ": top " + Top(true) + " instead of " + body + " at " + t + " s");
            Require(!Projection.gameObject.activeSelf, step + ": volume on at " + t + " s");
        }
        Require(Projection.GetComponent<Renderer>().bounds.size.magnitude < .05f * avatar.transform.lossyScale.x + .05f, step + ": volume size");
    }

    static void CheckRevealed(string step, Bounds expected)
    {
        foreach (float t in new[] { MacaronWorldShadow.RevealDelay, MacaronWorldShadow.RevealDelay * 5 })
        {
            Play(t);
            Require(Projection.gameObject.activeSelf, step + ": volume off at " + t + " s");
            Bounds b = Projection.GetComponent<Renderer>().bounds;
            Require((b.center - expected.center).magnitude < 1e-3f && (b.size - expected.size).magnitude < 1e-3f, step + ": real size " + b + " instead of " + expected);
        }
    }

    // The same through the Animator itself, frame by frame as in game.
    static void CheckAnimator(string step)
    {
        Projection.gameObject.SetActive(false);
        Projection.localScale = Vector3.one; Projection.localPosition = Vector3.zero;
        var animator = Projection.parent.GetComponent<Animator>();
        animator.Rebind();
        float body = Top(false), time = 0;
        int frames = 0;
        for (; time < MacaronWorldShadow.RevealDelay * 3; time += .05f, frames++)
        {
            animator.Update(frames == 0 ? 0 : .05f);
            bool on = Projection.gameObject.activeSelf, small = Mathf.Abs(Top(true) - body) < 1e-4f;
            if (Mathf.Abs(time - MacaronWorldShadow.RevealDelay) < .11f) { Require(on != small, step + ": on and small at " + time + " s"); continue; }
            Require(on == time > MacaronWorldShadow.RevealDelay && on != small, step + ": Animator, on " + on + ", small " + small + " at " + time + " s");
        }
    }

    static Color[] Shot(string name)
    {
        var ground = Put(GameObject.CreatePrimitive(PrimitiveType.Plane));
        var eye = Put(new GameObject("Eye"));
        var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        // Evenly bright without a light, and with a ShadowCaster pass: the volume reads the camera's depth texture.
        var white = new Material(Shader.Find("Standard")) { color = Color.black };
        white.SetFloat("_Glossiness", 0); white.SetColor("_EmissionColor", Color.white * .8f); white.EnableKeyword("_EMISSION");
        try
        {
            ground.GetComponent<Renderer>().sharedMaterial = white;
            var capture = Module.GetComponentInChildren<Camera>(true);
            capture.scene = scene;
            capture.gameObject.SetActive(true);
            var camera = eye.AddComponent<Camera>();
            camera.scene = scene; camera.targetTexture = rt; camera.depthTextureMode = DepthTextureMode.Depth;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.gray;
            camera.nearClipPlane = .1f; camera.farClipPlane = 60; camera.allowHDR = false; camera.allowMSAA = false;
            float size = avatar.transform.lossyScale.x;
            ground.transform.localScale = Vector3.one * size;
            eye.transform.position = new Vector3(3, 3.5f, -4) * size; eye.transform.LookAt(Vector3.up * .3f * size);
            capture.Render(); camera.Render();
            var image = new Texture2D(512, 512, TextureFormat.RGBAFloat, false, true);
            RenderTexture.active = rt; image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0); RenderTexture.active = null;
            var pixels = image.GetPixels();
            Object.DestroyImmediate(image);
            capture.gameObject.SetActive(false);
            return pixels;
        }
        finally { Object.DestroyImmediate(ground); Object.DestroyImmediate(eye); rt.Release(); Object.DestroyImmediate(rt); Object.DestroyImmediate(white); }
    }

    static void Compare(Color[] a, Color[] b, string step)
    {
        int different = 0; float most = 0;
        for (int i = 0; i < a.Length; i++)
        {
            float d = Mathf.Max(Mathf.Abs(a[i].r - b[i].r), Mathf.Abs(a[i].g - b[i].g), Mathf.Abs(a[i].b - b[i].b));
            if (d > 0) different++;
            most = Mathf.Max(most, d);
        }
        log.AppendLine("  " + step + ": " + different + " px different, most " + most);
        Require(different == 0, step + ": " + different + " px different, most " + most);
    }

    static void Shadow(float scale)
    {
        NewAvatar(scale);
        CheckLoading("new");
        CheckAnimator("new");
        Play(MacaronWorldShadow.RevealDelay);
        Bounds real = Projection.GetComponent<Renderer>().bounds;
        Color[] made = Shot("new");
        Projection.gameObject.SetActive(false);
        Color[] none = Shot("none");
        int shadow = made.Where((c, i) => c != none[i]).Count();
        log.AppendLine("  scale " + scale + ": avatar top " + Top(false).ToString("F2") + " m, volume top " + real.max.y.ToString("F2") + " m, shadow " + shadow + " px");
        Require(shadow > 1000, "no shadow in the picture (" + shadow + " px)");
        Projection.localScale = Vector3.one;
        Require(!MacaronWorldShadow.UpgradeForBuild(avatar), "a new module was upgraded");

        MakeOld();
        Require(Top(true) > Top(false) + scale, "the older module does not reproduce the report");
        Play(0);
        CheckSame(real, "older module");
        Compare(Shot("old"), made, "older against new");
        var before = new Object[] { Projection.GetComponent<MeshFilter>().sharedMesh, Projection.GetComponent<Renderer>().sharedMaterial, Clip };
        string[] was = before.Select(o => EditorJsonUtility.ToJson(o)).ToArray();
        Projection.gameObject.SetActive(false);
        Require(MacaronWorldShadow.UpgradeForBuild(avatar), "the older module was not upgraded");
        Require(before.Select(o => EditorJsonUtility.ToJson(o)).SequenceEqual(was), "an asset of the older module was changed");
        CheckLoading("upgraded");
        CheckAnimator("upgraded");
        CheckRevealed("upgraded", real);
        Compare(Shot("upgraded"), made, "upgraded against new");
        Require(!MacaronWorldShadow.UpgradeForBuild(avatar), "upgraded twice");
    }

    static void CheckSame(Bounds expected, string step)
    {
        Bounds b = Projection.GetComponent<Renderer>().bounds;
        Require((b.center - expected.center).magnitude < 1e-3f && (b.size - expected.size).magnitude < 1e-3f, step + ": " + b + " instead of " + expected);
    }

    static void Normal() => Shadow(1);
    static void SmallAvatar() => Shadow(.37f);
    static void LargeAvatar() => Shadow(2.6f);

    // The whole NDMF build of an avatar with an older module.
    static void Build()
    {
        NewAvatar(1);
        MakeOld();
        nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(avatar);
        CheckLoading("built");
        CheckAnimator("built");
        Require(Clip != null && AssetDatabase.Contains(Clip) && AssetDatabase.Contains(Projection.GetComponent<MeshFilter>().sharedMesh)
            && AssetDatabase.Contains(Projection.GetComponent<Renderer>().sharedMaterial) && AssetDatabase.Contains(Projection.parent.GetComponent<Animator>().runtimeAnimatorController),
            "something of the built module is not saved");
        Play(MacaronWorldShadow.RevealDelay);
        Require(Projection.gameObject.activeSelf && Projection.GetComponent<Renderer>().bounds.size.y > 2, "volume missing after the delay");
    }

    public static string RunAll()
    {
        log = new StringBuilder();
        int passed = 0, failed = 0;
        bool async = ShaderUtil.allowAsyncCompilation;
        ShaderUtil.allowAsyncCompilation = false;
        try
        {
            foreach (Action check in new Action[] { Normal, SmallAvatar, LargeAvatar, Build })
            {
                scene = EditorSceneManager.NewPreviewScene();
                try { check(); passed++; log.AppendLine("PASS " + check.Method.Name); }
                catch (Exception e) { failed++; log.AppendLine("FAIL " + check.Method.Name + " | " + e.GetBaseException()); }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
        }
        finally
        {
            ShaderUtil.allowAsyncCompilation = async;
            nadena.dev.ndmf.AvatarProcessor.CleanTemporaryAssets();
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.DeleteAsset(MacaronCore.GeneratedDir + "/lilMCR_PCSS/WorldShadowCheck");
        }
        log.Append("WORLDSHADOW RESULT passed=" + passed + " failed=" + failed);
        return log.ToString();
    }

    public static void Run()
    {
        string result = RunAll();
        Debug.Log(result);
        EditorApplication.Exit(result.EndsWith("failed=0") ? 0 : 1);
    }
}
