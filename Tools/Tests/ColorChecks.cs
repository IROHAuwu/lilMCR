// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules and lilToon.
// Unity -batchmode -projectPath <copy> -executeMethod ColorChecks.Run -logFile <log>   (with a graphics device)
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class ColorChecks
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const string Dir = "Assets/ColorChecksTemp";
    static int failed; static bool hadPhoto, hadRoot; static string bake = "Assets/none", root = "Assets/none";
    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
    static object Get(object o, string n)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType) { var f = t.GetField(n, All | BindingFlags.DeclaredOnly); if (f != null) return f.GetValue(o); var p = t.GetProperty(n, All | BindingFlags.DeclaredOnly); if (p != null) return p.GetValue(o); }
        throw new Exception("no field " + n);
    }
    static void Set(object o, string n, object v) => o.GetType().GetField(n, All).SetValue(o, v);
    static object Call(Type t, object o, string n, params object[] a)
    {
        try { return t.GetMethods(All).First(m => m.Name == n && m.GetParameters().Length == a.Length).Invoke(o, a); }
        catch (TargetInvocationException e) { throw new Exception(e.InnerException.GetType().Name + ": " + e.InnerException.Message + "\n" + e.InnerException.StackTrace); }
    }
    static void Check(string name, bool ok, string detail) { if (!ok) failed++; Debug.Log("COLOR " + (ok ? "PASS " : "FAIL ") + name + " | " + detail); }
    static void Test(string name, Action a)
    {
        try { a(); } catch (Exception e) { failed++; Debug.Log("COLOR FAIL " + name + " threw | " + e.Message.Replace("\n", " // ")); }
    }

    static Texture2D Png(string name, int w = 16, int h = 16)
    {
        var t = new Texture2D(w, h); t.SetPixels32(Enumerable.Repeat(new Color32(200, 80, 60, 255), w * h).ToArray());
        File.WriteAllBytes(Dir + "/" + name, t.EncodeToPNG()); AssetDatabase.ImportAsset(Dir + "/" + name);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "/" + name);
    }
    static Material Mat(string name, Texture tex)
    {
        var m = new Material(Shader.Find("lilToon")); m.SetTexture("_MainTex", tex);
        AssetDatabase.CreateAsset(m, Dir + "/" + name + ".mat"); return m;
    }

    static void B32(BinaryWriter w, int v) { w.Write((byte)(v >> 24)); w.Write((byte)(v >> 16)); w.Write((byte)(v >> 8)); w.Write((byte)v); }
    static void B16(BinaryWriter w, int v) { w.Write((byte)(v >> 8)); w.Write((byte)v); }
    static void A(BinaryWriter w, string s) => w.Write(Encoding.ASCII.GetBytes(s));
    static void WritePsd(string path, int W, int H)
    {
        using (var w = new BinaryWriter(File.Create(path)))
        {
            A(w, "8BPS"); B16(w, 1); w.Write(new byte[6]); B16(w, 3); B32(w, H); B32(w, W); B16(w, 8); B16(w, 3); B32(w, 0); B32(w, 0);
            var ms = new MemoryStream(); var l = new BinaryWriter(ms);
            B16(l, 1); B32(l, 0); B32(l, 0); B32(l, H); B32(l, W); B16(l, 4);
            foreach (int id in new[] { -1, 0, 1, 2 }) { B16(l, id); B32(l, 2 + W * H); }
            A(l, "8BIM"); A(l, "norm"); l.Write((byte)255); l.Write((byte)0); l.Write((byte)0); l.Write((byte)0);
            B32(l, 12); B32(l, 0); B32(l, 0); l.Write((byte)1); A(l, "A"); l.Write((byte)0); l.Write((byte)0);
            for (int c = 0; c < 4; c++) { B16(l, 0); l.Write(Enumerable.Repeat((byte)(c == 0 ? 255 : 120), W * H).ToArray()); }
            if (ms.Length % 2 != 0) l.Write((byte)0);
            var layers = ms.ToArray();
            B32(w, layers.Length + 8); B32(w, layers.Length); w.Write(layers); B32(w, 0);
            B16(w, 0); for (int c = 0; c < 3; c++) w.Write(Enumerable.Repeat((byte)120, W * H).ToArray());
        }
    }

    static void Palettes()
    {
        var t = Find("liltoon_MCR.ColorChanger.CCPalettes") ;
        var so = Find("liltoon_MCR.ColorChanger.CCOutfitSettings");
        object a = Activator.CreateInstance(so), b = Activator.CreateInstance(so);
        Set(a, "baseColor", Color.red); Set(b, "baseColor", Color.blue);
        var x = (Object)Call(t, null, "Save", "ZzColor Check", a);
        bool asks = (bool)Call(t, null, "Exists", "ZzColor_Check") || (bool)Call(t, null, "Exists", "zzcolor check");
        var y = (Object)Call(t, null, "Save", "zzcolor check", b);
        string px = AssetDatabase.GetAssetPath(x), py = AssetDatabase.GetAssetPath(y);
        var kept = (Color)Get(x, "baseColor");
        Check("palette kept", kept == Color.red && px != py, "asks=" + asks + " first favorite is now " + kept + " / " + px + " / " + py);
        AssetDatabase.DeleteAsset(px); AssetDatabase.DeleteAsset(py);
    }

    static EditorWindow Photo(Renderer r)
    {
        var w = (EditorWindow)ScriptableObject.CreateInstance(Find("Chromaloom.PhotoCraft"));
        Set(w, "model", r.gameObject); Set(w, "mesh", r); PScan(w); return w;
    }
    static void PScan(object w)
    {
        var m = w.GetType().GetMethod("Scan", All); m.Invoke(w, m.GetParameters().Length == 0 ? null : new object[] { null });
    }
    static List<object> Groups(object w) => ((IEnumerable)Get(w, "groups")).Cast<object>().ToList();
    static Renderer Cube(params Material[] m)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube); var r = g.GetComponent<MeshRenderer>(); r.sharedMaterials = m; return r;
    }

    static void PhotoUndo()
    {
        var tex = Png("a.png"); Material a = Mat("A", tex), b = Mat("B", tex), a2 = Mat("A2", tex);
        var r = Cube(a, b); var w = Photo(r);
        Undo.IncrementCurrentGroup(); Undo.RecordObject(r, "PhotoCraft"); r.sharedMaterials = new[] { a2, b }; Undo.IncrementCurrentGroup();
        PScan(w);
        var gb = Groups(w)[1]; Set(gb, "dirty", true);
        var ch = ((Array)Get(gb, "channels")).GetValue(0); Set(ch, "tone", new Vector4(.3f, 1, 1, 1));
        Undo.PerformUndo(); Call(w.GetType(), w, "Sync");
        var gs = Groups(w);
        Check("photo undo keeps other edits", r.sharedMaterials[0] == a && gs.Any(g => (bool)Get(g, "dirty") && ReferenceEquals(Get(g, "channels"), Get(gb, "channels"))),
            "slot0=" + r.sharedMaterials[0].name + " groups=" + string.Join(",", gs.Select(g => ((Material)Get(g, "original")).name + (((bool)Get(g, "dirty")) ? "*" : ""))));
        Check("photo undo groups", gs.Count == 2 && Get(gs[0], "original") as Material == a && Get(gs[1], "original") as Material == b && ((IList)Get(gs[1], "slots")).Count == 1, "count=" + gs.Count);
        Object.DestroyImmediate(w); Object.DestroyImmediate(r.gameObject);
    }

    static void PhotoReopen()
    {
        var tex = Png("b.png"); var a = Mat("R", tex); a.SetFloat("_ShadowBorder", .5f);
        var r = Cube(a); var w = Photo(r); var g = Groups(w)[0];
        Call(w.GetType(), w, "Save", g, false, false);
        var saved = r.sharedMaterials[0];
        Debug.Log("COLOR INFO first save " + AssetDatabase.GetAssetPath(saved));
        saved.SetFloat("_ShadowBorder", .123f); saved.SetFloat("_UseRim", 1);
        g = Groups(w)[0]; Call(w.GetType(), w, "Reopen", g);
        Call(w.GetType(), w, "Save", g, false, false);
        var again = r.sharedMaterials[0];
        Check("photo reopen keeps material", again != saved && Mathf.Abs(again.GetFloat("_ShadowBorder") - .123f) < 1e-4f && again.GetFloat("_UseRim") == 1,
            again.name + " _ShadowBorder=" + again.GetFloat("_ShadowBorder") + " _UseRim=" + again.GetFloat("_UseRim"));
        var draft = AssetDatabase.LoadAllAssetsAtPath(Path.GetDirectoryName(AssetDatabase.GetAssetPath(again)).Replace('\\', '/') + "/Layers.asset").First(o => o.GetType().Name == "ColorRecipe");
        Check("photo draft start", (Material)Get(draft, "start") == a && again.GetTexture("_MainTex") != tex, "start=" + ((Material)Get(draft, "start")).name + " tex=" + AssetDatabase.GetAssetPath(again.GetTexture("_MainTex")));
        g = Groups(w)[0]; Call(w.GetType(), w, "Reopen", g); Call(w.GetType(), w, "Save", g, true, false);
        Check("photo merge", Mathf.Abs(r.sharedMaterials[0].GetFloat("_ShadowBorder") - .123f) < 1e-4f, "_ShadowBorder=" + r.sharedMaterials[0].GetFloat("_ShadowBorder"));
        Object.DestroyImmediate(w); Object.DestroyImmediate(r.gameObject);
    }

    static void PhotoPsd()
    {
        WritePsd(Dir + "/big.psd", 4096, 64); AssetDatabase.ImportAsset(Dir + "/big.psd");
        var imp = (TextureImporter)AssetImporter.GetAtPath(Dir + "/big.psd"); imp.maxTextureSize = 4096; imp.npotScale = TextureImporterNPOTScale.None; imp.SaveAndReimport();
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "/big.psd");
        Debug.Log("COLOR INFO source psd " + tex.width + "x" + tex.height + " maxTextureSize=" + SystemInfo.maxTextureSize);
        var r = Cube(Mat("P", tex)); var w = Photo(r); var g = Groups(w)[0]; var c = ((Array)Get(g, "channels")).GetValue(0);
        if (Get(c, "psd") == null) throw new Exception("psd not indexed: " + Get(c, "psdNote"));
        Set(Get(c, "psd"), "dirty", true);
        Call(w.GetType(), w, "Save", g, false, false);
        string dir = Path.GetDirectoryName(AssetDatabase.GetAssetPath(r.sharedMaterials[0])).Replace('\\', '/');
        var draft = AssetDatabase.LoadAllAssetsAtPath(dir + "/Layers.asset").First(o => o.GetType().Name == "ColorRecipe");
        var input = (Texture2D)Get(((Array)Get(draft, "channels")).GetValue(0), "input");
        Check("photo psd draft size", input.width == 4096 && input.height == 64, AssetDatabase.GetAssetPath(input) + " " + input.width + "x" + input.height);
        Object.DestroyImmediate(w); Object.DestroyImmediate(r.gameObject);
    }

    static void PsdKeys()
    {
        var idx = Find("Chromaloom.PsdIndex"); var row = idx.GetNestedType("Row", All);
        var bad = new List<string>();
        foreach (string k in new[] { "curv", "nvrt", "post", "thrs", "mixr", "phfl", "expA", "blwh", "clrL" })
        {
            var ms = new MemoryStream(); var l = new BinaryWriter(ms);
            B32(l, 0); B32(l, 0); l.Write((byte)1); A(l, "A"); l.Write((byte)0); l.Write((byte)0); A(l, "8BIM"); A(l, k); B32(l, 4); B32(l, 0);
            var o = Activator.CreateInstance(row, true); Set(o, "extra", ms.ToArray()); Call(idx, null, "Parse", o);
            if (!(bool)Get(o, "special")) bad.Add(k);
        }
        Check("psd adjustment layers", bad.Count == 0, "silently skipped: " + string.Join(" ", bad));
    }

    static void PhotoExport()
    {
        var src = Png("src.png"); var si = (TextureImporter)AssetImporter.GetAtPath(Dir + "/src.png");
        si.wrapModeU = TextureWrapMode.Clamp; si.wrapModeV = TextureWrapMode.Repeat; si.anisoLevel = 8; si.alphaIsTransparency = true; si.SaveAndReimport();
        src = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "/src.png");
        var o = (Texture2D)Find("Chromaloom.PhotoCraft").GetMethod("Export", All).Invoke(null, new object[] { new Texture2D(16, 16), Dir + "/out.png", src });
        var oi = (TextureImporter)AssetImporter.GetAtPath(Dir + "/out.png");
        Check("photo import settings", o.wrapModeU == TextureWrapMode.Clamp && o.wrapModeV == TextureWrapMode.Repeat && o.anisoLevel == 8 && oi.alphaIsTransparency,
            "U=" + o.wrapModeU + " V=" + o.wrapModeV + " aniso=" + o.anisoLevel + " alphaIsTransparency=" + oi.alphaIsTransparency);
    }

    static EditorWindow Changer(GameObject go)
    {
        var w = (EditorWindow)ScriptableObject.CreateInstance(Find("liltoon_MCR.ColorChanger.CCWindow")); Call(w.GetType(), w, "SetTarget", go); return w;
    }
    static void ChangerUndo()
    {
        var ct = Find("liltoon_MCR.ColorChanger.MacaronColorChanger");
        var go = new GameObject("CC Outfit"); Undo.ClearAll();
        var r = Cube(Mat("Cloth", Png("c.png"))); r.transform.parent = go.transform;
        var w = Changer(go); var o = Get(Get(w, "working"), "outfit"); Set(o, "enabled", true); Set(o, "baseColor", new Color(.1f, .2f, .7f, 1));
        Call(w.GetType(), w, "ApplyNonDestructive"); Undo.IncrementCurrentGroup();
        int applied = go.GetComponentsInChildren(ct, true).Length;
        Undo.PerformUndo(); Call(w.GetType(), w, "OnUndo");
        if ((Object)Get(w, "working") == null) { Call(w.GetType(), w, "SetTarget", go); Call(w.GetType(), w, "Analyze"); } // what OnGUI does next
        o = Get(Get(w, "working"), "outfit"); var col = (Color)Get(o, "baseColor");
        Check("changer undo keeps settings", (bool)Get(o, "enabled") && Mathf.Abs(col.b - .7f) < .01f && (bool)Get(w, "IsDraft"),
            "applied=" + applied + " left=" + go.GetComponentsInChildren(ct, true).Length + " outfit.enabled=" + Get(o, "enabled") + " baseColor=" + col);
        Undo.PerformRedo(); Call(w.GetType(), w, "OnUndo");
        bool draft = (bool)Get(w, "IsDraft"); int back = go.GetComponentsInChildren(ct, true).Length;
        if (draft) Call(w.GetType(), w, "ApplyNonDestructive");
        int n = go.GetComponentsInChildren(ct, true).Length;
        Check("changer redo one component", back == 1 && n == 1, "after redo=" + back + " window still a draft=" + draft + " after Apply=" + n);
        Object.DestroyImmediate(w); Object.DestroyImmediate(go);
    }
    static void ChangerRemoveUndo()
    {
        var ct = Find("liltoon_MCR.ColorChanger.MacaronColorChanger");
        var go = new GameObject("CC Outfit"); var r = Cube(Mat("Cloth2", Png("c2.png"))); r.transform.parent = go.transform; Undo.ClearAll();
        var w = Changer(go); Set(Get(Get(w, "working"), "outfit"), "enabled", true);
        Call(w.GetType(), w, "ApplyNonDestructive"); Undo.IncrementCurrentGroup();
        Call(w.GetType(), w, "RemoveComponent"); Undo.IncrementCurrentGroup();
        int removed = go.GetComponentsInChildren(ct, true).Length;
        Undo.PerformUndo(); Call(w.GetType(), w, "OnUndo");
        bool draft = (bool)Get(w, "IsDraft"); int back = go.GetComponentsInChildren(ct, true).Length;
        if (draft) Call(w.GetType(), w, "ApplyNonDestructive");
        Check("changer remove+undo one component", removed == 0 && back == 1 && go.GetComponentsInChildren(ct, true).Length == 1,
            "removed=" + removed + " back=" + back + " draft=" + draft + " after Apply=" + go.GetComponentsInChildren(ct, true).Length);
        Object.DestroyImmediate(w); Object.DestroyImmediate(go);
    }
    static void ChangerBake()
    {
        var pg = Find("liltoon_MCR.ColorChanger.CCPartGroup"); var go = new GameObject("CC Bake");
        var r = Cube(Mat("Cloth3", Png("c3.png", 64, 64))); r.transform.parent = go.transform;
        var w = Changer(go); Call(w.GetType(), w, "Analyze");
        if (!(bool)Get(w, "analyzed")) throw new Exception("not analyzed: " + Get(w, "error"));
        Set(Get(Get(w, "working"), "outfit"), "enabled", true);
        var g = Activator.CreateInstance(pg); Set(g, "enabled", true); ((IList)Get(Get(w, "working"), "partGroups")).Add(g);
        Call(w.GetType(), w, "DoExport");
        Check("changer bake turns groups off", !(bool)Get(g, "enabled") && !(bool)Get(Get(Get(w, "working"), "outfit"), "enabled"),
            "outfit.enabled=" + Get(Get(Get(w, "working"), "outfit"), "enabled") + " partGroup.enabled=" + Get(g, "enabled") + " material=" + AssetDatabase.GetAssetPath(r.sharedMaterial));
        Object.DestroyImmediate(w); Object.DestroyImmediate(go);
    }
    static void EyeLayers()
    {
        var t = Find("liltoon_MCR.ColorChanger.CCSession"); var m = new Material(Shader.Find("lilToon")); m.SetFloat("_UseMain2ndTex", 1);
        bool plain = (bool)Call(t, null, "CanBakeLayer", m, "2nd");
        m.SetFloat("_Main2ndEnableLighting", 0); bool light = (bool)Call(t, null, "CanBakeLayer", m, "2nd"); m.SetFloat("_Main2ndEnableLighting", 1);
        m.SetFloat("_Main2ndTex_Cull", 1); bool cull = (bool)Call(t, null, "CanBakeLayer", m, "2nd"); m.SetFloat("_Main2ndTex_Cull", 0);
        m.SetVector("_Main2ndDistanceFade", new Vector4(.1f, .01f, 1, 0)); bool fade = (bool)Call(t, null, "CanBakeLayer", m, "2nd");
        m.SetVector("_Main2ndDistanceFade", new Vector4(.1f, .01f, 0, 0));
        var s = AssetDatabase.FindAssets("t:Shader").Select(g => AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault(x => x && x.FindPropertyIndex("_MCR_Main2ndTexHSVG") >= 0);
        bool tone = false; if (s) { var q = new Material(s); q.SetVector("_MCR_Main2ndTexHSVG", new Vector4(.4f, 1, 1, 1)); tone = (bool)Call(t, null, "CanBakeLayer", q, "2nd"); }
        Check("eye layer plain", plain, "bakes=" + plain);
        Check("eye layer unlit/cull/fade/tone", !light && !cull && !fade && !tone, "baked anyway: unlit=" + light + " cull=" + cull + " fade=" + fade + " layerTone=" + tone + " mcrShader=" + (s ? s.name : "none"));
    }
    static void ToneMask()
    {
        var t = Find("liltoon_MCR.ColorChanger.CCSession"); var cat = Enum.ToObject(Find("liltoon_MCR.ColorChanger.CCCategory"), 0); var tex = Png("t.png"); var mask = Png("mask.png");
        Material a = Mat("T1", tex), b = Mat("T2", tex); foreach (var m in new[] { a, b }) m.SetVector("_MainTexHSVG", new Vector4(.3f, 1, 1, 1));
        b.SetTexture("_MainColorAdjustMask", mask);
        Check("tone mask separates jobs", (string)Call(t, null, "JobKey", a, cat) != (string)Call(t, null, "JobKey", b, cat), "key=" + Call(t, null, "JobKey", b, cat));
        var s = Shader.Find("Hidden/lilMCR/ColorChanger");
        for (int i = 0; i < s.passCount; i++) ShaderUtil.CompilePass(new Material(s), i, true);
        var data = ShaderUtil.GetShaderData(s).GetSubshader(0).GetPass(8);
        var info = data.CompileVariant(UnityEditor.Rendering.ShaderType.Fragment, new string[0], UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
        Check("color shader compiles", !ShaderUtil.ShaderHasError(s) && info.Success, "bytes=" + (info.ShaderData?.Length ?? 0) + " " + string.Join(";", info.Messages.Select(x => x.message)));
    }
    // Pixel tests need a graphics device (no -nographics). The reference is what lilToon itself draws.
    static Color[] Shot(Material m)
    {
        const int N = 64; var go = new GameObject("CC Camera"); var cam = go.AddComponent<Camera>(); cam.orthographic = true; cam.orthographicSize = .5f;
        cam.transform.position = new Vector3(500, 0, -2); cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.allowHDR = true; cam.allowMSAA = false;
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad); q.transform.position = new Vector3(500, 0, 0); q.GetComponent<Renderer>().sharedMaterial = m;
        var rt = new RenderTexture(N, N, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear); cam.targetTexture = rt; cam.Render(); cam.Render();
        RenderTexture.active = rt; var t = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true); t.ReadPixels(new Rect(0, 0, N, N), 0, 0); t.Apply(); RenderTexture.active = null;
        var p = t.GetPixels(); Object.DestroyImmediate(t); Object.DestroyImmediate(go); Object.DestroyImmediate(q); Object.DestroyImmediate(rt); return p;
    }
    static float Diff(Color a, Color b)
    {
        float d = 0; for (int k = 0; k < 3; k++) d = Mathf.Max(d, Mathf.Abs(Mathf.LinearToGammaSpace(Mathf.Clamp01(a[k])) - Mathf.LinearToGammaSpace(Mathf.Clamp01(b[k])))); return d * 255;
    }
    static void TonePixels()
    {
        const int N = 64; var rnd = new System.Random(3); Color[] c = new Color[N * N], a = new Color[N * N];
        for (int i = 0; i < 256; i++)
        {
            var col = new Color((float)rnd.NextDouble(), (float)rnd.NextDouble(), (float)rnd.NextDouble()); float v = i < 128 ? 1 : i % 16 / 15f;
            for (int k = 0; k < 16; k++) { int at = (i / 16 * 4 + k / 4) * N + i % 16 * 4 + k % 4; c[at] = col; a[at] = new Color(v, v, v); }
        }
        var src = new Texture2D(N, N, TextureFormat.RGBA32, false, false) { filterMode = FilterMode.Point }; src.SetPixels(c); src.Apply();
        var mask = new Texture2D(N, N, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point }; mask.SetPixels(a); mask.Apply();
        // Coarser than the main texture with its own filter: lilToon still reads it with the main texture's (point) sampler.
        var soft = new Texture2D(8, 8, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Bilinear }; soft.SetPixels(Enumerable.Range(0, 64).Select(i => Color.white * ((i + i / 8) % 2)).ToArray()); soft.Apply();
        var job = Find("liltoon_MCR.ColorChanger.CCTexJob"); var session = Find("liltoon_MCR.ColorChanger.CCSession"); float worst = 0; string at2 = "";
        foreach (var hsvg in new[] { new Vector4(0, 1, 1, 1), new Vector4(.3f, 1, 1, 1), new Vector4(0, .5f, 1, 1), new Vector4(0, 1.5f, 1.2f, 1), new Vector4(0, 1, 1, 1.6f), new Vector4(.1f, .8f, 1.1f, .8f) })
            foreach (var m2 in new[] { null, mask, soft })
            {
                var m = new Material(Shader.Find("lilToon")); m.SetTexture("_MainTex", src); m.SetFloat("_AsUnlit", 1); m.SetVector("_MainTexHSVG", hsvg); m.SetTexture("_MainColorAdjustMask", m2);
                var want = Shot(m); var j = Activator.CreateInstance(job, true);
                Set(j, "source", src); Set(j, "hsvg", hsvg); Set(j, "tone", true); Set(j, "toneMask", m2); Set(j, "tint", Color.white); Call(session, null, "Decode", j);
                var toned = (RenderTexture)Get(j, "toned"); toned.filterMode = FilterMode.Point; m.SetTexture("_MainTex", toned); m.SetVector("_MainTexHSVG", new Vector4(0, 1, 1, 1)); m.SetTexture("_MainColorAdjustMask", null);
                var got = Shot(m); float d = want.Select((w, i) => Diff(w, got[i])).Max(); if (d > worst) { worst = d; at2 = hsvg + " mask " + (m2 == null ? "none" : m2.filterMode.ToString()); } Object.DestroyImmediate(m);
            }
        Check("tone matches lilToon", worst < 1.5f, "worst " + worst.ToString("F1") + "/255 at " + at2);
    }
    static void PartTonePixels()
    {
        var tex = Png("part.png", 64, 64); var mat = Mat("Part", tex); mat.SetFloat("_AsUnlit", 1); mat.SetVector("_MainTexHSVG", new Vector4(.3f, 1, 1, 1)); var want = Shot(mat);
        var go = new GameObject("CC Part"); var q = GameObject.CreatePrimitive(PrimitiveType.Quad); q.transform.parent = go.transform; q.GetComponent<Renderer>().sharedMaterial = mat;
        var w = Changer(go); Call(w.GetType(), w, "Analyze"); var session = Get(w, "session"); if (session == null) throw new Exception("not analyzed: " + Get(w, "error"));
        var slot = ((IList)Get(session, "slots"))[0]; var result = Activator.CreateInstance(session.GetType().GetNestedType("Result", All)); var mc = Activator.CreateInstance(Find("liltoon_MCR.ColorChanger.CCMeshColor"));
        Call(session.GetType(), session, "DyeSlot", mc, slot, (Func<int, bool>)(t => t == 0), (Func<int, float>)(v => .5f), result);
        var got = Shot((Material)Get(((IList)Get(result, "perSlot"))[0], "material")); int same = 0, dyed = 0;
        for (int i = 0; i < want.Length; i++) if (Diff(want[i], got[i]) < 2) same++; else dyed++;
        Check("part color keeps the rest", same > want.Length * .3f && dyed > want.Length * .3f, "unchanged pixels " + same + " dyed " + dyed + " of " + want.Length);
        Object.DestroyImmediate(w); Object.DestroyImmediate(go);
    }
    static void Texts()
    {
        var mt = Find("liltoon_MCR.MeshEditor.MT");
        var map = mt.GetFields(All).Select(f => f.GetValue(null)).OfType<IDictionary>().First(d => d.Count > 20);
        var miss = new[] { "所選 Submesh 不是三角形拓撲，無法執行此操作。", "此網格包含非三角形（Lines/Points/Quads）Submesh；為避免損壞未編輯拓撲，此操作不支援混合拓撲網格。" }.Where(k => !map.Contains(k)).ToArray();
        Check("mesh editor texts", miss.Length == 0, "missing=" + miss.Length + " of " + map.Count);
    }

    // Batch mode answers every dialog with Cancel. -dialogsBypassed: the project copy has the two dialogs of CCWindow taken out.
    static void Dialog(string name, Action a)
    {
        if (Application.isBatchMode && !Environment.GetCommandLineArgs().Contains("-dialogsBypassed")) Debug.Log("COLOR SKIP " + name + " needs a dialog answer"); else Test(name, a);
    }
    static void Pixels(string name, Action a)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) Debug.Log("COLOR SKIP " + name + " needs a graphics device"); else Test(name, a);
    }
    public static void Run()
    {
        try
        {
            foreach (string f in new[] { Dir, "Assets/lilMCR/PhotoCraft" }) Debug.Log("COLOR INFO exists " + f + " " + AssetDatabase.IsValidFolder(f));
            hadPhoto = AssetDatabase.IsValidFolder("Assets/lilMCR/PhotoCraft");
            string cc = (string)Find("liltoon_MCR.ColorChanger.CCOutput").GetField("GeneratedFolder", All).GetValue(null);
            bake = cc + "/CC Bake"; hadRoot = AssetDatabase.IsValidFolder(root = Path.GetDirectoryName(cc).Replace('\\', '/'));
            AssetDatabase.CreateFolder("Assets", "ColorChecksTemp");
            Test("palettes", Palettes); Test("photo undo", PhotoUndo); Test("photo reopen", PhotoReopen); Test("photo psd", PhotoPsd);
            Test("psd keys", PsdKeys); Test("photo export", PhotoExport); Test("changer undo", ChangerUndo); Dialog("changer remove", ChangerRemoveUndo);
            Dialog("changer bake", ChangerBake); Test("eye layers", EyeLayers); Test("tone mask", ToneMask); Test("texts", Texts);
            Pixels("tone pixels", TonePixels); Pixels("part tone pixels", PartTonePixels);
        }
        finally
        {
            AssetDatabase.DeleteAsset(Dir); AssetDatabase.DeleteAsset(bake);
            if (!hadPhoto) AssetDatabase.DeleteAsset("Assets/lilMCR/PhotoCraft");
            if (!hadRoot && root != "Assets" && root != "Assets/lilMCR") AssetDatabase.DeleteAsset(root);
        }
        Debug.Log("COLOR RESULT failed=" + failed); EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
