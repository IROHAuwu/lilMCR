// Copy to Assets/Editor in a Unity project containing lilMCR, lilMCR PCSS and the VRChat SDK.
// Unity -batchmode -projectPath <copy> -executeMethod ShaderStripperChecks.Run -logFile <log>   (with a D3D11 device, no -nographics)
// In an open editor: ShaderStripperChecks.RunAll(). It builds small bundles outside Assets; the open scene is not touched.
// The first run compiles the shaders of two small avatars, which takes some minutes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// An avatar build leaves out the shader variants and passes that its materials do not draw. The bundle must look exactly like
// the materials in the editor, and everything a material can switch to in game must stay.
public static class ShaderStripperChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRStripperCheck", Output = "Temp/lilMCRStripperCheck";
    // The name the SDK gives the prefab of the avatar it uploads.
    const string PrefabStart = "Assets/prefab-id-v1_avtr_lilmcr-stripper-check_";
    const string OnePass = "Hidden/Macaron/OnePassTransparent", TwoPassOutline = "Hidden/Macaron/TwoPassTransparentOutline";
    static readonly string[] Methods = { "_MCR_OCC_SSAO", "_MCR_OCC_RAY", "_MCR_OCC_GTAO", "_MCR_OCC_SOFT", "_MCR_NO_DEPTH_FX" };

    static readonly Type Stripper = typeof(MacaronShaderStripper);
    static StringBuilder log;
    static int number;

    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    static object Call(string method, params object[] args) => Stripper.GetMethod(method, All).Invoke(null, args);
    static int Count(string field) => (int)Stripper.GetField(field, All).GetValue(null);

    static Material New(string shader, int method)
    {
        Shader s = Shader.Find(shader);
        Require(s != null, "missing shader " + shader);
        var m = new Material(s) { name = shader.Replace('/', '_') + method };
        m.SetFloat("_MCR_OccEnable", 1);
        m.SetFloat("_MCR_OccMethod", Mathf.Max(method, 0));
        MacaronCore.SyncShaderKeywords(m);
        // What the build copies look like when an animation changes the method.
        if (method < 0) foreach (string k in Methods) m.DisableKeyword(k);
        return m;
    }

    static object Needs(params Material[] materials)
    {
        object needs = Activator.CreateInstance(Stripper.GetNestedType("AvatarNeeds", All), true);
        Call("AddNeeds", needs, materials);
        needs.GetType().GetField("Known").SetValue(needs, true);
        return needs;
    }

    static bool Unused(string shader, string pass, object needs) => (bool)Call("IsUnusedPass", shader, pass, needs);

    // Every shader of lilMCR: the passes it takes from a shared shader are kept when a material uses it.
    static void PassesOfEveryShader()
    {
        int shaders = 0, shared = 0;
        foreach (ShaderInfo info in ShaderUtil.GetAllShaderInfo())
        {
            if (!info.name.Contains("Macaron/") || info.name.Contains("/ltspass_")) continue;
            Shader shader = Shader.Find(info.name);
            string path = AssetDatabase.GetAssetPath(shader);
            if (!path.EndsWith(".lilcontainer")) continue;
            var material = new Material(shader);
            try
            {
                object needs = Needs(material);
                string[] sources = EditorUtility.CollectDependencies(new Object[] { shader }).OfType<Shader>().Select(x => x.name).Where(x => x.Contains("/ltspass_")).ToArray();
                Require(sources.Length > 0 == File.ReadAllText(path).Contains("/ltspass_"), info.name + ": the shared shader is not found");
                foreach (string source in sources)
                {
                    for (int i = 0; i < material.passCount; i++)
                        Require(!Unused(source, material.GetPassName(i), needs), info.name + " loses " + material.GetPassName(i) + " of " + source);
                    Require(Unused(source, "NOTHING", needs), info.name + ": the passes of " + source + " are not known");
                }
                shaders++;
                if (sources.Length > 0) shared++;
            }
            finally { Object.DestroyImmediate(material); }
        }
        log.AppendLine("  " + shaders + " shaders, " + shared + " with shared passes");
        Require(shared > 20, "only " + shared + " shaders with shared passes");
    }

    static void WhatIsUnused()
    {
        const string pass = "Hidden/Macaron/ltspass_transparent";
        Material one = New(OnePass, 3), two = New(TwoPassOutline, 1), tess = New("Hidden/Macaron/Tessellation/TwoPassTransparent", 3);
        object needs = Needs(one);
        Require(Unused(pass, "FORWARD_BACK", needs) && Unused(pass, "FORWARD_OUTLINE", needs), "back and outline kept without a material");
        Require(!Unused(pass, "FORWARD", needs) && !Unused(pass, "SHADOW_CASTER", needs), "a used pass is gone");
        Require(!Unused(pass, "", needs) && !Unused("Macaron/lilToon", "FORWARD_BACK", needs), "a pass without a name or of another shader is gone");
        needs = Needs(one, two);
        Require(!Unused(pass, "FORWARD_BACK", needs) && !Unused(pass, "FORWARD_OUTLINE", needs), "back or outline gone with a two-pass material");
        needs = Needs(one, tess);
        Require(Unused(pass, "FORWARD_BACK", needs) && !Unused("Hidden/Macaron/ltspass_tess_transparent", "FORWARD_BACK", needs), "the back pass of another shader decides");
        Require(!Unused("Hidden/Macaron/ltspass_cutout", "FORWARD_BACK", needs), "a pass of a shader nobody is known to use is gone");
        needs.GetType().GetField("Known").SetValue(needs, false);
        Require(!Unused(pass, "NOTHING", needs), "stripped without knowing the materials");
        var plain = new Material(Shader.Find("Standard"));
        Require(!Unused(pass, "FORWARD_BACK", Needs(plain)), "stripped although no lilMCR material was read");
        foreach (Material m in new[] { one, two, tess, plain }) Object.DestroyImmediate(m);
    }

    // Builds a prefab the way the SDK does. Returns the path of the bundle.
    static string Bundle(bool strip, Material[] materials, Material swapped, out string prefab, out int passes, out int keywords)
    {
        MacaronCore.EnsureFolder(Folder);
        string name = "check" + ++number;
        var root = new GameObject(name);
        try
        {
            for (int i = 0; i < materials.Length; i++)
            {
                AssetDatabase.CreateAsset(materials[i], Folder + "/" + name + "_" + i + ".mat");
                var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.DestroyImmediate(ball.GetComponent<Collider>());
                ball.transform.SetParent(root.transform, false);
                ball.transform.localPosition = new Vector3(i * .55f, 0, 0);
                ball.GetComponent<Renderer>().sharedMaterial = materials[i];
            }
            if (swapped != null)
            {
                AssetDatabase.CreateAsset(swapped, Folder + "/" + name + "_swap.mat");
                var clip = new AnimationClip();
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Sphere", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { time = 0, value = swapped } });
                AssetDatabase.CreateAsset(clip, Folder + "/" + name + ".anim");
                root.AddComponent<Animator>().runtimeAnimatorController =
                    UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPathWithClip(Folder + "/" + name + ".controller", clip);
            }
            Call("BeginAvatarBuild");
            prefab = PrefabStart + (1000000000 + number) + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefab);
        }
        finally { Object.DestroyImmediate(root); }
        string folder = Output + "/" + name + "_out"; // Unity names the manifest after the folder, so not like the bundle
        Directory.CreateDirectory(folder);
        try
        {
            if (!strip) Stripper.GetField("s_needs", All).SetValue(null, Activator.CreateInstance(Stripper.GetNestedType("AvatarNeeds", All), true));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var build = new AssetBundleBuild { assetBundleName = name, assetNames = new[] { prefab } };
            Require(BuildPipeline.BuildAssetBundles(folder, new[] { build }, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64) != null, "the bundle was not built");
            log.AppendLine("  " + (strip ? "stripped" : "complete") + " bundle: " + watch.Elapsed.TotalSeconds.ToString("F1") + " s, variants "
                + Count("s_in") + " -> " + Count("s_out") + ", unused passes " + Count("s_unusedPassCleared") + ", unused keywords " + Count("s_unusedKeywordsStripped"));
        }
        finally
        {
            passes = Count("s_unusedPassCleared"); keywords = Count("s_unusedKeywordsStripped");
            Call("ResetState");
        }
        return folder + "/" + name;
    }

    static Color[] Shot(GameObject prefab, Action<GameObject> change)
    {
        Scene scene = EditorSceneManager.NewPreviewScene();
        var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        try
        {
            GameObject Put(GameObject go) { SceneManager.MoveGameObjectToScene(go, scene); return go; }
            GameObject avatar = Put(Object.Instantiate(prefab));
            change?.Invoke(avatar);
            // Something behind the material: the back faces and the occlusion must show.
            var wall = Put(GameObject.CreatePrimitive(PrimitiveType.Cube));
            wall.transform.position = new Vector3(.3f, -.3f, .2f); wall.transform.localScale = new Vector3(3, .5f, 1.4f);
            wall.GetComponent<Renderer>().sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Diffuse.mat");
            var sun = Put(new GameObject("Sun")).AddComponent<Light>();
            sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(40, 30, 0);
            var camera = Put(new GameObject("Eye")).AddComponent<Camera>();
            camera.scene = scene; camera.targetTexture = rt; camera.depthTextureMode = DepthTextureMode.Depth;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.gray;
            camera.nearClipPlane = .05f; camera.farClipPlane = 20; camera.allowHDR = false; camera.allowMSAA = false;
            camera.transform.position = new Vector3(.3f, .5f, -1.6f); camera.transform.LookAt(new Vector3(.25f, -.05f, 0));
            camera.Render();
            var image = new Texture2D(512, 512, TextureFormat.RGBAFloat, false, true);
            RenderTexture.active = rt; image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0); RenderTexture.active = null;
            Color[] pixels = image.GetPixels();
            Object.DestroyImmediate(image);
            return pixels;
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); rt.Release(); Object.DestroyImmediate(rt); }
    }

    static int Different(Color[] a, Color[] b) => a.Where((c, i) => c.r != b[i].r || c.g != b[i].g || c.b != b[i].b || c.a != b[i].a).Count();

    static void SamePicture(string bundlePath, string prefab, params (string name, Action<GameObject> change)[] states)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        try
        {
            var built = bundle.LoadAllAssets<GameObject>().Single();
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(prefab);
            Color[] last = null;
            foreach (var (name, change) in states)
            {
                Color[] want = Shot(source, change);
                int noise = Different(want, Shot(source, change)), wrong = Different(want, Shot(built, change)), moved = last == null ? -1 : Different(want, last);
                log.AppendLine("  " + name + ": " + wrong + " px different, twice the same " + noise + (moved < 0 ? "" : ", against the last state " + moved));
                Require(noise == 0 && wrong == 0, name + ": the bundle looks different (" + wrong + " px, noise " + noise + ")");
                Require(moved != 0, name + ": the state changes nothing, so this shows nothing");
                last = want;
            }
        }
        finally { bundle.Unload(true); }
    }

    static Action<GameObject> Method(int method) => avatar =>
    {
        // A property block, as an Animator does it: the material and its keywords stay.
        var block = new MaterialPropertyBlock();
        block.SetFloat("_MCR_OccMethod", method);
        avatar.GetComponentsInChildren<Renderer>()[0].SetPropertyBlock(block);
    };

    // One method and one pass: the back pass, the outline and the variant without keywords are not built. The second material has
    // other keywords, and keywords that the vertex and tessellation stages have too.
    static void OneMethod()
    {
        Material tess = New("Hidden/Macaron/Tessellation/Opaque", 3);
        tess.SetFloat("_MCR_SkinEnable", 1);
        tess.SetTexture("_MCR_GlobalMask", Texture2D.whiteTexture);
        MacaronCore.SyncShaderKeywords(tess);
        Require(tess.IsKeywordEnabled("_MCR_MASKS_ON") && tess.IsKeywordEnabled("_MCR_SKIN_ON"), "the second material has no other keywords");
        string bundle = Bundle(true, new[] { New(OnePass, 3), tess }, null, out string prefab, out int passes, out int keywords);
        Require(passes > 0 && keywords > 0, "nothing was stripped: passes " + passes + ", keywords " + keywords);
        SamePicture(bundle, prefab, ("Soft", null), ("occlusion off", a =>
        {
            var block = new MaterialPropertyBlock();
            block.SetFloat("_MCR_OccEnable", 0);
            foreach (Renderer r in a.GetComponentsInChildren<Renderer>()) r.SetPropertyBlock(block);
        }));
    }

    // An animated method keeps all of them, and a clip that swaps in a two-pass material keeps its passes.
    static void AnimatedMethodAndSwap()
    {
        string bundle = Bundle(true, new[] { New(OnePass, -1) }, New(TwoPassOutline, 1), out string prefab, out _, out _);
        SamePicture(bundle, prefab, ("method 0", Method(0)), ("method 1", Method(1)), ("method 2", Method(2)), ("method 3", Method(3)),
            ("two passes with outline", a => a.GetComponent<Animator>().runtimeAnimatorController.animationClips[0].SampleAnimation(a, 0)));
    }

    // World builds and builds whose avatar cannot be read keep everything.
    static void NothingKnown()
    {
        Call("BeginAvatarBuild");
        try
        {
            object needs = Call("ReadAvatarNeeds");
            Require(!(bool)needs.GetType().GetField("Known").GetValue(needs), "a prefab of an earlier build was read");
        }
        finally { Call("ResetState"); }
    }

    public static string RunAll()
    {
        log = new StringBuilder();
        int passed = 0, failed = 0;
        bool async = ShaderUtil.allowAsyncCompilation;
        ShaderUtil.allowAsyncCompilation = false;
        try
        {
            foreach (Action check in new Action[] { PassesOfEveryShader, WhatIsUnused, OneMethod, AnimatedMethodAndSwap, NothingKnown })
            {
                try { check(); passed++; log.AppendLine("PASS " + check.Method.Name); }
                catch (Exception e) { failed++; log.AppendLine("FAIL " + check.Method.Name + " | " + e.GetBaseException()); }
            }
        }
        finally
        {
            ShaderUtil.allowAsyncCompilation = async;
            CleanUp();
        }
        log.Append("STRIPPER RESULT passed=" + passed + " failed=" + failed);
        return log.ToString();
    }

    // Not a check: how long the shaders of one material take with the stripper, and how much longer without it. The second
    // build finds the variants of the first in Unity's cache, so its time is what the stripper saves. Needs a cold cache.
    public static string Cost(string shader, int method)
    {
        log = new StringBuilder("COST " + shader + ", method " + method + "\n");
        try
        {
            Bundle(true, new[] { New(shader, method) }, null, out _, out _, out _);
            Bundle(false, new[] { New(shader, method) }, null, out _, out _, out _);
        }
        finally { CleanUp(); }
        return log.ToString();
    }

    static void CleanUp()
    {
        for (; number > 0; number--) AssetDatabase.DeleteAsset(PrefabStart + (1000000000 + number) + ".prefab");
        AssetDatabase.DeleteAsset(Folder);
        if (Directory.Exists(Output)) Directory.Delete(Output, true);
    }

    public static void Run()
    {
        string result = RunAll();
        Debug.Log(result);
        EditorApplication.Exit(result.EndsWith("failed=0") ? 0 : 1);
    }
}
