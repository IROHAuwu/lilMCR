// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules and lilToon.
// Unity -batchmode -projectPath <copy> -executeMethod ColorChecks.Run -logFile <log>   (with a graphics device)
// In an open editor call ColorChecks.RunAll(): the checks that need no dialog and leave the Undo history and the scene alone.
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
        Check("photo draft start", (Material)Get(draft, "start") == a && again.GetTexture("_MainTex") == tex, "start=" + ((Material)Get(draft, "start")).name + " tex=" + AssetDatabase.GetAssetPath(again.GetTexture("_MainTex")));
        g = Groups(w)[0]; Call(w.GetType(), w, "Reopen", g); Call(w.GetType(), w, "Save", g, true, false);
        Check("photo merge", Mathf.Abs(r.sharedMaterials[0].GetFloat("_ShadowBorder") - .123f) < 1e-4f, "_ShadowBorder=" + r.sharedMaterials[0].GetFloat("_ShadowBorder"));
        Object.DestroyImmediate(w); Object.DestroyImmediate(r.gameObject);
    }

    static void PhotoPsd()
    {
        WritePsd(Dir + "/big.psd", 4096, 64); AssetDatabase.ImportAsset(Dir + "/big.psd");
        var imp = (TextureImporter)AssetImporter.GetAtPath(Dir + "/big.psd"); imp.maxTextureSize = 4096; imp.npotScale = TextureImporterNPOTScale.None;
        imp.textureCompression = TextureImporterCompression.CompressedHQ; imp.anisoLevel = 7; imp.alphaIsTransparency = false; imp.SaveAndReimport();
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
        var di = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(input)); var pi = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(r.sharedMaterials[0].GetTexture("_MainTex")));
        Check("photo psd draft import settings", di.textureCompression == TextureImporterCompression.CompressedHQ && di.anisoLevel == 7, "compression=" + di.textureCompression + " aniso=" + di.anisoLevel);
        Check("photo psd picture fills transparent pixels", pi.alphaIsTransparency && !di.alphaIsTransparency, "picture=" + pi.alphaIsTransparency + " draft=" + di.alphaIsTransparency);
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

    static void Override(TextureImporter i, string platform, TextureImporterFormat format, int size)
        => i.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = platform, overridden = true, format = format, maxTextureSize = size });
    static bool HasOverride(TextureImporter i, string platform, TextureImporterFormat format, int size)
    {
        var s = i.GetPlatformTextureSettings(platform); return s.overridden && s.format == format && s.maxTextureSize == size;
    }
    static void PhotoExport()
    {
        var src = Png("src.png"); var si = (TextureImporter)AssetImporter.GetAtPath(Dir + "/src.png");
        si.wrapModeU = TextureWrapMode.Clamp; si.wrapModeV = TextureWrapMode.Repeat; si.anisoLevel = 8; si.alphaIsTransparency = true;
        Override(si, "Standalone", TextureImporterFormat.DXT1, 512); Override(si, "Android", TextureImporterFormat.ASTC_8x8, 1024); si.SaveAndReimport();
        src = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "/src.png");
        Func<float, bool, string, Texture2D> export = (alpha, fill, name) =>
        {
            var t = new Texture2D(16, 16); t.SetPixels(Enumerable.Repeat(new Color(1, 0, 0, alpha), 256).ToArray());
            return (Texture2D)Call(Find("Chromaloom.PhotoCraft"), null, "Export", t, Dir + "/" + name, src, fill);
        };
        var o = export(1, false, "out.png"); var oi = (TextureImporter)AssetImporter.GetAtPath(Dir + "/out.png");
        Check("photo import settings", o.wrapModeU == TextureWrapMode.Clamp && o.wrapModeV == TextureWrapMode.Repeat && o.anisoLevel == 8 && oi.alphaIsTransparency,
            "U=" + o.wrapModeU + " V=" + o.wrapModeV + " aniso=" + o.anisoLevel + " alphaIsTransparency=" + oi.alphaIsTransparency);
        export(.5f, false, "clear.png"); var ci = (TextureImporter)AssetImporter.GetAtPath(Dir + "/clear.png");
        Check("photo platform overrides", HasOverride(oi, "Standalone", TextureImporterFormat.DXT1, 512) && HasOverride(oi, "Android", TextureImporterFormat.ASTC_8x8, 1024) && !oi.GetPlatformTextureSettings("iPhone").overridden
            && HasOverride(ci, "Standalone", TextureImporterFormat.Automatic, 512) && HasOverride(ci, "Android", TextureImporterFormat.ASTC_8x8, 1024),
            "opaque=" + oi.GetPlatformTextureSettings("Standalone").format + " transparent=" + ci.GetPlatformTextureSettings("Standalone").format + " Android=" + ci.GetPlatformTextureSettings("Android").format);
        si.alphaIsTransparency = false; si.SaveAndReimport(); src = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "/src.png");
        export(.5f, false, "plain.png"); export(.5f, true, "fill.png");
        bool plain = ((TextureImporter)AssetImporter.GetAtPath(Dir + "/plain.png")).alphaIsTransparency, filled = ((TextureImporter)AssetImporter.GetAtPath(Dir + "/fill.png")).alphaIsTransparency;
        Check("photo transparent pixels", !plain && filled, "as the source=" + plain + " PSD=" + filled);
    }
    static void PhotoDraftFile()
    {
        var draft = ScriptableObject.CreateInstance(Find("Chromaloom.ColorRecipe")); AssetDatabase.CreateAsset(draft, Dir + "/Draft.asset"); AssetDatabase.SaveAssetIfDirty(draft);
        string head = Encoding.ASCII.GetString(File.ReadAllBytes(Dir + "/Draft.asset").Take(5).ToArray());
        Check("photo draft survives git", EditorSettings.serializationMode != SerializationMode.ForceText || head == "%YAML", "starts with " + head.Replace('\0', '.'));
    }
    static void PhotoSaveUntouched()
    {
        Texture2D one = Png("one.png"), second = Png("second.png"); var a = Mat("Untouched", one); a.SetTexture("_Main2ndTex", second); a.SetFloat("_UseMain2ndTex", 1);
        var r = Cube(a); var w = Photo(r); var changer = Recolor(r.gameObject, (a, "Skip"));
        try
        {
            var g = Groups(w)[0]; var c = ((Array)Get(g, "channels")).GetValue(1);
            Set(c, "baseTone", new Vector4(.3f, 1, 1, 1)); Call(w.GetType(), w, "Save", g, false, false); var m = r.sharedMaterials[0];
            Check("photo save keeps an unedited texture", m != a && m.GetTexture("_MainTex") == one && m.GetTexture("_Main2ndTex") != second && m.GetTexture("_Main2ndTex"),
                "main=" + AssetDatabase.GetAssetPath(m.GetTexture("_MainTex")) + " 2nd=" + AssetDatabase.GetAssetPath(m.GetTexture("_Main2ndTex")));
            Check("photo save keeps the category", Category(r.gameObject, changer, m) == "Skip", Category(r.gameObject, changer, m));
        }
        finally { Object.DestroyImmediate(w); Object.DestroyImmediate(r.gameObject); }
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
    static void SameNameRules()
    {
        foreach (string f in new[] { "One", "Two", "Three" }) AssetDatabase.CreateFolder(Dir, f);
        var tex = Png("same.png"); var ms = new[] { Mat("One/cloth", tex), Mat("Two/cloth", tex), Mat("Three/cloth", tex) };
        var go = new GameObject("CC Names"); foreach (var m in ms) Cube(m).transform.parent = go.transform;
        var w = Changer(go);
        try
        {
            Func<Material, object> entry = m => ((IList)Get(Get(w, "session"), "materials")).Cast<object>().First(e => (Material)Get(e, "material") == m);
            Func<string> state = () => { Call(w.GetType(), w, "Analyze"); return string.Join(" ", ms.Select(m => Get(entry(m), "category").ToString())); };
            string start = state(); object skip = Enum.Parse(Find("liltoon_MCR.ColorChanger.CCCategory"), "Skip"), auto = Get(entry(ms[1]), "auto");
            Call(w.GetType(), w, "SetRule", entry(ms[0]), skip); string first = state();
            Call(w.GetType(), w, "SetRule", entry(ms[1]), auto); string second = state();
            Call(w.GetType(), w, "SetRule", entry(ms[0]), auto); string last = state(); int left = ((Array)Get(Get(w, "working"), "materialRules")).Length;
            Check("category of one of several materials with the same name", start == "Outfit Outfit Outfit" && first == "Skip Skip Skip" && second == "Skip Outfit Skip" && last == start && left <= 1,
                start + " / " + first + " / " + second + " / " + last + " rules=" + left);
        }
        finally { Object.DestroyImmediate(w); Object.DestroyImmediate(go); }
    }
    static string Category(GameObject target, Component c, Material m)
    {
        var session = Activator.CreateInstance(Find("liltoon_MCR.ColorChanger.CCSession"));
        try { Call(session.GetType(), session, "Analyze", target, c, true); return Get(((IList)Get(session, "materials")).Cast<object>().First(e => (Material)Get(e, "material") == m), "category").ToString(); }
        finally { ((IDisposable)session).Dispose(); }
    }
    // A category set by hand stays when another tool puts its own file into the slot.
    static void CategoriesFollow()
    {
        var tex = Png("follow.png", 64, 64); var root = new GameObject("CC Follow"); Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
        try
        {
            Material body = Mat("jacket_MCR", tex), cut = Mat("skirt", tex), faded = Mat("skirt_EdgeFade", tex); Renderer r = Quad(root, "Body", body, new Rect(0, 0, 1, 1)), other = Quad(root, "Cut", cut, new Rect(0, 0, 1, 1), 2);
            var c = Recolor(root, (body, "Skip"), (faded, "Skip")); var rules = (Array)Get(c, "materialRules"); Set(rules.GetValue(0), "displayName", "jacket_MCR"); Set(rules.GetValue(1), "displayName", "skirt_EdgeFade");
            Check("category of a file does not reach its source", Category(root, c, cut) == "Outfit", Category(root, c, cut));
            foreach (string name in new[] { "jacket_MCR_WSR", "jacket_MCR_WSR 1", "jacket_MCR_EdgeFade", "jacket_MCR_EdgeFade_2", "jacket_MCR_EdgeFade_2_WSR" })
            {
                r.sharedMaterial = Mat(name, tex); string found = Category(root, c, r.sharedMaterial); Check("category of " + name, found == "Skip", found);
            }
            Material painted = Mat("Color", tex); r.sharedMaterial = painted; MacaronMaterialEvents.Notify(r, body, painted); Undo.FlushUndoRecordObjects();
            Check("category follows a replaced material", Category(root, c, painted) == "Skip" && ((Array)Get(c, "materialRules")).Length == 3, Category(root, c, painted) + " rules=" + ((Array)Get(c, "materialRules")).Length);
            MacaronMaterialEvents.Notify(r, body, painted); int again = ((Array)Get(c, "materialRules")).Length;
            MacaronMaterialEvents.Notify(other, body, Mat("Unused", tex)); int unused = ((Array)Get(c, "materialRules")).Length;
            Check("one rule for each worn material", again == 3 && unused == 3, "again=" + again + " not worn=" + unused);
            Undo.RevertAllDownToGroup(group);
            Check("category rule is undone", ((Array)Get(c, "materialRules")).Length == 2, "rules=" + ((Array)Get(c, "materialRules")).Length);
        }
        finally { Call(Find("liltoon_MCR.ColorChanger.CCMesh"), null, "FlushCache"); Object.DestroyImmediate(root); foreach (var o in trash) Object.DestroyImmediate(o); trash.Clear(); }
    }
    static void ChangerBakeImport()
    {
        Texture2D mask = Png("alphamask.png", 64, 64), cut = Png("cutout.png", 64, 64);
        foreach (var t in new[] { mask, cut })
        {
            var i = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)); i.alphaIsTransparency = t == cut;
            if (t == cut) { Override(i, "Standalone", TextureImporterFormat.BC7, 1024); Override(i, "Android", TextureImporterFormat.EAC_R, 512); }
            i.SaveAndReimport();
        }
        Material a = Mat("AlphaMask", mask), b = Mat("Cutout", cut); var root = new GameObject("CC Bake"); Renderer x = Quad(root, "A", a, new Rect(0, 0, 1, 1)), y = Quad(root, "B", b, new Rect(0, 0, 1, 1), 2);
        Recolored(root, Blue(root, a, b), (session, result) =>
        {
            Call(Find("liltoon_MCR.ColorChanger.CCOutput"), null, "Export", session, result, "CC Bake");
            Func<Renderer, TextureImporter> importer = r => (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(r.sharedMaterial.GetTexture("_MainTex")));
            TextureImporter p = importer(x), q = importer(y);
            Check("changer bake import settings", p.assetPath != AssetDatabase.GetAssetPath(mask) && !p.alphaIsTransparency && q.alphaIsTransparency && !p.GetPlatformTextureSettings("Standalone").overridden
                && HasOverride(q, "Standalone", TextureImporterFormat.BC7, 1024) && HasOverride(q, "Android", TextureImporterFormat.Automatic, 512),
                p.assetPath + " alphaIsTransparency=" + p.alphaIsTransparency + "/" + q.alphaIsTransparency + " Standalone=" + q.GetPlatformTextureSettings("Standalone").format + " Android=" + q.GetPlatformTextureSettings("Android").format);
        });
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

    // ---- One mesh with chosen UVs under a target that is not an avatar; rules give the category of a material.
    static readonly List<Object> trash = new List<Object>();
    static Renderer Quad(GameObject parent, string name, Material m, Rect uv, float x = 0, float z = 0)
    {
        var g = new GameObject(name); g.transform.SetParent(parent.transform, false); g.transform.localPosition = new Vector3(x, 0, z);
        var mesh = new Mesh { name = name, vertices = new[] { new Vector3(0, 0), new Vector3(1, 0), new Vector3(1, 1), new Vector3(0, 1) },
            uv = new[] { new Vector2(uv.xMin, uv.yMin), new Vector2(uv.xMax, uv.yMin), new Vector2(uv.xMax, uv.yMax), new Vector2(uv.xMin, uv.yMax) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 } };
        mesh.RecalculateNormals(); mesh.RecalculateBounds(); trash.Add(mesh);
        g.AddComponent<MeshFilter>().sharedMesh = mesh; var r = g.AddComponent<MeshRenderer>(); r.sharedMaterials = new[] { m }; return r;
    }
    static Component Recolor(GameObject target, params (Material m, string category)[] rules)
    {
        var holder = new GameObject("lilMCR_ColorChanger"); holder.transform.SetParent(target.transform, false);
        var c = holder.AddComponent(Find("liltoon_MCR.ColorChanger.MacaronColorChanger")); Set(c, "scope", target.transform);
        var rt = Find("liltoon_MCR.ColorChanger.CCMaterialRule"); var list = Array.CreateInstance(rt, rules.Length);
        for (int i = 0; i < rules.Length; i++)
        {
            var one = Activator.CreateInstance(rt); Set(one, "key", Call(Find("liltoon_MCR.ColorChanger.CCMaterials"), null, "Key", rules[i].m));
            Set(one, "category", Enum.Parse(Find("liltoon_MCR.ColorChanger.CCCategory"), rules[i].category)); list.SetValue(one, i);
        }
        Set(c, "materialRules", list); return c;
    }
    static void Recolored(GameObject target, Component c, Action<object, object> check)
    {
        var session = Activator.CreateInstance(Find("liltoon_MCR.ColorChanger.CCSession")); object result = null;
        try
        {
            Call(session.GetType(), session, "Analyze", target, c, true); result = Call(session.GetType(), session, "Generate", c);
            check(session, result);
        }
        finally { (result as IDisposable)?.Dispose(); ((IDisposable)session).Dispose(); Object.DestroyImmediate(target); foreach (var o in trash) Object.DestroyImmediate(o); trash.Clear(); }
    }
    static Material CloneOf(object result, Material m) { var d = (IDictionary)Get(result, "materials"); return d.Contains(m) ? (Material)d[m] : null; }
    static Color[] Pixels(RenderTexture rt)
    {
        var t = (Texture2D)Call(Find("liltoon_MCR.ColorChanger.CCGpu"), null, "ReadBack", rt, false, false);
        try { return t.GetPixels(); } finally { Object.DestroyImmediate(t); }
    }
    static float Far(Color a, Color b) => Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));
    static Material Uniform(string name, Texture2D tex, Color c, float offset = 0)
    {
        var m = Mat(name, tex); m.SetColor("_Color", c); m.SetTextureOffset("_MainTex", new Vector2(offset, 0)); return m;
    }

    static void SwitchedOffHolder()
    {
        var plugin = Find("liltoon_MCR.ColorChanger.MacaronColorChangerPlugin");
        var root = new GameObject("CC Avatar"); var outfit = new GameObject("Outfit"); outfit.transform.SetParent(root.transform, false);
        try
        {
            var c = Recolor(outfit); Func<bool> off = () => (bool)Call(plugin, null, "SwitchedOff", c);
            bool shown = off(); outfit.SetActive(false); bool hidden = off(); c.gameObject.SetActive(false); bool holder = off();
            Check("hidden outfit is recolored", !shown && !hidden && holder, "off while shown=" + shown + " while the outfit is hidden=" + hidden + " with the holder off=" + holder);
        }
        finally { Object.DestroyImmediate(root); }
    }
    static void EditorOnlyParent()
    {
        var root = new GameObject("CC Avatar"); var spare = new GameObject("Spare") { tag = "EditorOnly" }; spare.transform.SetParent(root.transform, false);
        try
        {
            var m = Mat("Spare", null); Quad(spare, "Red", m, new Rect(0, 0, 1, 1)); Quad(root, "Worn", m, new Rect(0, 0, 1, 1));
            var slots = (IList)Call(Find("liltoon_MCR.ColorChanger.CCMesh"), null, "CollectSlots", root);
            Check("EditorOnly parent", slots.Count == 1 && ((Renderer)Get(slots[0], "renderer")).name == "Worn", "slots=" + string.Join(",", slots.Cast<object>().Select(x => ((Renderer)Get(x, "renderer")).name)));
        }
        finally { Object.DestroyImmediate(root); foreach (var o in trash) Object.DestroyImmediate(o); trash.Clear(); }
    }
    static void OutfitAnimator()
    {
        var root = new GameObject("CC Avatar"); root.AddComponent<Animator>(); var outfit = new GameObject("Outfit"); outfit.AddComponent<Animator>(); outfit.transform.SetParent(root.transform, false);
        try { var found = (GameObject)Call(Find("liltoon_MCR.ColorChanger.CCPalettes"), null, "AvatarOf", outfit); Check("outfit with an Animator", found == root, "avatar=" + found.name); }
        finally { Object.DestroyImmediate(root); }
    }
    static List<Vector3> Uvs(Material m, Rect uv, out int wrapped)
    {
        var root = new GameObject("CC Uv");
        try
        {
            Quad(root, "Q", m, uv); var mesh = Find("liltoon_MCR.ColorChanger.CCMesh"); var slot = ((IList)Call(mesh, null, "CollectSlots", root))[0];
            var dst = Activator.CreateInstance(Find("liltoon_MCR.ColorChanger.CCUvMesh")); Func<int, Vector4> one = i => Vector4.one;
            Call(mesh, null, "AppendUv", dst, slot, one, one, null, null); wrapped = ((IList)Get(dst, "wrapped")).Count / 3; return (List<Vector3>)Get(dst, "uv");
        }
        finally { Call(Find("liltoon_MCR.ColorChanger.CCMesh"), null, "FlushCache"); Object.DestroyImmediate(root); foreach (var o in trash) Object.DestroyImmediate(o); trash.Clear(); }
    }
    static void UvPlacement()
    {
        var tex = Png("uv.png"); var m = Mat("Uv", tex); int n;
        var plain = Uvs(m, new Rect(0, 0, 1, 1), out n);
        Check("uv inside the texture", n == 0 && plain.Count == 6 && plain[0] == Vector3.zero && plain[2] == new Vector3(1, 1, 0), "wrapped=" + n + " vertices=" + plain.Count);
        m.SetTextureOffset("_MainTex", new Vector2(.5f, 0)); var moved = Uvs(m, new Rect(0, 0, .5f, 1), out n);
        Check("uv with an offset", n == 0 && moved.All(u => u.x >= .5f && u.x <= 1), "x=" + string.Join(",", moved.Select(u => u.x)));
        m.SetTextureOffset("_MainTex", Vector2.zero); Uvs(m, new Rect(.75f, 0, .5f, 1), out n); int repeat = n;
        var imp = (TextureImporter)AssetImporter.GetAtPath(Dir + "/uv.png"); imp.wrapMode = TextureWrapMode.Clamp; imp.SaveAndReimport(); Uvs(m, new Rect(.75f, 0, .5f, 1), out n);
        Check("uv over the border", repeat == 2 && n == 0, "copies with Repeat=" + repeat + " with Clamp=" + n);
    }
    static void LostOverrides()
    {
        var math = Find("liltoon_MCR.ColorChanger.CCMath"); var ft = Find("liltoon_MCR.ColorChanger.CCFamily"); var ot = Find("liltoon_MCR.ColorChanger.CCFamilyOverride");
        Func<string, Vector3> lab = hex => { ColorUtility.TryParseHtmlString(hex, out var c); return (Vector3)Call(math, null, "SrgbToLab", c); };
        var session = Activator.CreateInstance(Find("liltoon_MCR.ColorChanger.CCSession")); var families = (IList)Get(session, "families");
        foreach (string k in new[] { "#8E7FC1", "#202020", "#D04040" }) { var f = Activator.CreateInstance(ft); Set(f, "key", k); Set(f, "lab", lab(k)); Set(f, "area", .33f); families.Add(f); }
        Func<string, Color, object> make = (key, color) => { var x = Activator.CreateInstance(ot); Set(x, "key", key); Set(x, "useColor", true); Set(x, "color", color); return x; };
        var o = Activator.CreateInstance(Find("liltoon_MCR.ColorChanger.CCOutfitSettings")); var list = (IList)Get(o, "overrides");
        // The first key is the same family with other weights; the second has its family; the third is a color the outfit no longer has.
        list.Add(make("#887ABB", Color.green)); list.Add(make("#D04040", Color.blue)); list.Add(make("#40D040", Color.white));
        Call(session.GetType(), session, "AssignRoles", o);
        Func<int, Color> target = i => (Color)Call(math, null, "LabToSrgb", (Vector3)Get(families[i], "target"), 1f);
        Check("manual color after a visibility change", Far(target(0), Color.green) < .02f && Far(target(2), Color.blue) < .02f && Far(target(1), Color.white) > .02f, "targets " + target(0) + " " + target(1) + " " + target(2));
        list.Insert(0, make("#8E7FC1", Color.red)); Call(session.GetType(), session, "AssignRoles", o);
        Check("exact key wins", Far(target(0), Color.red) < .02f, "target " + target(0));
        ((IDisposable)session).Dispose();
    }
    static void ClipRemaps()
    {
        var plugin = Find("liltoon_MCR.ColorChanger.MacaronColorChangerPlugin"); var state = Activator.CreateInstance(plugin.GetNestedType("ClipRemapState", All), true);
        var slotType = Find("liltoon_MCR.ColorChanger.CCSlot"); var root = new GameObject("CC Clips"); var m = Enumerable.Range(0, 4).Select(i => new Material(Shader.Find("lilToon"))).ToArray();
        try
        {
            var r = Quad(root, "Q", m[0], new Rect(0, 0, 1, 1)); var slots = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(slotType));
            var slot = Activator.CreateInstance(slotType); Set(slot, "renderer", r); slots.Add(slot);
            Call(plugin, null, "RecordRemaps", state, slots, new Dictionary<Material, Material> { [m[0]] = m[1], [m[3]] = m[2] }, null);
            Call(plugin, null, "RecordRemaps", state, slots, new Dictionary<Material, Material> { [m[1]] = m[2] }, null);
            var list = ((IList)Get(state, "SlotRemap")).Cast<object>().ToList();
            Check("clip remaps of two components", list.Count == 2 && (Material)Get(list[0], "original") == m[0] && (Material)Get(list[0], "recolored") == m[2] && (Material)Get(list[1], "original") == m[3], "entries=" + list.Count);
        }
        finally { Object.DestroyImmediate(root); foreach (var x in m.Concat(trash)) Object.DestroyImmediate(x); trash.Clear(); }
    }
    static void HiddenOutfitColors()
    {
        var tex = Png("white.png"); var root = new GameObject("CC Hidden");
        Material front = Uniform("Front", tex, new Color(.9f, .2f, .2f)), side = Uniform("Side", tex, new Color(.2f, .3f, .9f)), under = Uniform("Under", tex, new Color(.1f, .8f, .2f));
        Quad(root, "Front", front, new Rect(0, 0, 1, 1)); Quad(root, "Side", side, new Rect(0, 0, 1, 1), 1.2f); Quad(root, "Under", under, new Rect(0, 0, 1, 1), 0, .05f);
        var c = Recolor(root, (front, "Outfit"), (side, "Outfit"), (under, "Outfit")); var session = Activator.CreateInstance(Find("liltoon_MCR.ColorChanger.CCSession"));
        Func<string> weigh = () => { Call(session.GetType(), session, "Analyze", root, c, true); return string.Join(" ", ((IList)Get(session, "families")).Cast<object>().Select(f => Get(f, "key") + ":" + ((float)Get(f, "area")).ToString("F2"))); };
        try { string shown = weigh(); root.SetActive(false); string hidden = weigh(); Check("hidden outfit keeps its weights", shown == hidden && shown.Contains(":"), shown + " / hidden " + hidden); }
        finally { ((IDisposable)session).Dispose(); Object.DestroyImmediate(root); foreach (var o in trash) Object.DestroyImmediate(o); trash.Clear(); }
    }
    // The surface nearest to the viewer counts: three of the views come from the front with full or 0.8 weight, one from behind with 0.6.
    static void VisibleSurface()
    {
        var tex = Png("white.png"); var root = new GameObject("CC Layers");
        Material front = Uniform("Front", tex, new Color(.9f, .2f, .2f)), back = Uniform("Back", tex, new Color(.2f, .3f, .9f));
        Quad(root, "Front", front, new Rect(0, 0, 1, 1), 0, .02f); Quad(root, "Back", back, new Rect(0, 0, 1, 1), 0, -.02f);
        var c = Recolor(root, (front, "Outfit"), (back, "Outfit")); var session = Activator.CreateInstance(Find("liltoon_MCR.ColorChanger.CCSession"));
        try
        {
            Call(session.GetType(), session, "Analyze", root, c, true);
            Func<Material, float> seen = m => ((IList)Get(session, "outfitJobs")).Cast<object>().Where(j => ((IList)Get(j, "slots")).Cast<object>().Any(x => (Material)Get(x, "material") == m)).Sum(j => ((float[])Get(j, "visible")).Sum());
            float f = seen(front), b = seen(back);
            Check("front counts more than back", b > 0 && f > 2 * b, "front " + f + " back " + b);
        }
        finally { ((IDisposable)session).Dispose(); Object.DestroyImmediate(root); foreach (var o in trash) Object.DestroyImmediate(o); trash.Clear(); }
    }
    // A component copied to another avatar still names the first one: that one must stay as it is.
    static void TargetOnAnotherAvatar()
    {
        var descriptor = Find("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor"); var processor = Find("nadena.dev.ndmf.AvatarProcessor");
        foreach (bool own in new[] { true, false })
        {
            var m = Mat("Target" + own, Png("target.png")); GameObject first = new GameObject("CC First", descriptor), second = new GameObject("CC Second", descriptor);
            try
            {
                Renderer a = Quad(first, "A", m, new Rect(0, 0, 1, 1)), b = Quad(second, "B", m, new Rect(0, 0, 1, 1));
                var c = Blue(first, m); c.transform.SetParent(second.transform, false); if (own) Set(c, "scope", second.transform);
                processor.GetMethod("ProcessAvatar", new[] { typeof(GameObject) }).Invoke(null, new object[] { second });
                Check(own ? "target on the same avatar" : "target on another avatar", a.sharedMaterial == m && (b.sharedMaterial != m) == own, "other avatar kept=" + (a.sharedMaterial == m) + " own avatar recolored=" + (b.sharedMaterial != m));
            }
            finally { Object.DestroyImmediate(first); Object.DestroyImmediate(second); processor.GetMethod("CleanTemporaryAssets", All).Invoke(null, null); foreach (var o in trash) if (o) Object.DestroyImmediate(o); trash.Clear(); }
        }
    }
    // Automatic streaks come in left / right pairs, also on an avatar that is turned in the scene.
    static void StreakPairs()
    {
        const string ns = "liltoon_MCR.ColorChanger."; Func<string, object> make = n => Activator.CreateInstance(Find(ns + n));
        var root = new GameObject("CC Turned"); var got = new List<string>();
        try
        {
            foreach (float turn in new[] { 0f, 90f })
            {
                root.transform.rotation = Quaternion.Euler(0, turn, 0); var session = make("CCSession"); object job = make("CCTexJob"), group = make("CCGroup"), main = make("CCFamily"), slot = make("CCSlot");
                Set(session, "frame", Call(Find(ns + "CCAvatarFrame"), null, "Find", root)); Set(group, "family", main); Set(slot, "partPath", "Hair"); ((IList)Get(job, "groups")).Add(group); ((IList)Get(session, "outfitJobs")).Add(job);
                Func<Vector3, float, object> piece = (at, area) =>
                {
                    var p = make("CCPiece"); Set(p, "slot", slot); Set(p, "area", area); Set(p, "visible", new[] { area }); Set(p, "anchor", 0); Set(p, "bounds", new Bounds(root.transform.TransformPoint(at), Vector3.one * .05f)); ((IList)Get(job, "pieces")).Add(p); return p;
                };
                piece(Vector3.zero, .888f); List<object>[] sides = new[] { -.1f, .1f }.Select(x => Enumerable.Range(0, 4).Select(i => piece(new Vector3(x, i * .1f, i * .03f), .014f)).ToList()).ToArray();
                Call(session.GetType(), session, "BalanceStrands", main, new Vector3[4], 1f, 1f, 0f, 0f, make("CCOutfitSettings"));
                string[] v = sides.Select(s => string.Concat(s.Select(p => (int)Get(p, "variant")))).ToArray(); got.Add(v[0]);
                Check("streaks in pairs at " + turn, v[0] == v[1] && v[0].Contains('2') && v[0].Contains('3'), "left " + v[0] + " right " + v[1]); ((IDisposable)session).Dispose();
            }
            Check("streaks of a turned avatar", got[0] == got[1], string.Join(" / ", got));
        }
        finally { Object.DestroyImmediate(root); }
    }
    static void HairTexels()
    {
        const int N = 256; var tex = Png("hair.png", N, N);
        foreach (bool offset in new[] { true, false })
        {
            var m = Uniform("Hair" + offset, tex, Color.white, offset ? .5f : 0); var root = new GameObject("CC Hair"); Quad(root, "Hair", m, offset ? new Rect(0, 0, .5f, 1) : new Rect(.75f, 0, .5f, 1));
            var c = Recolor(root, (m, "Hair")); var h = Get(c, "hair"); Set(h, "enabled", true); Set(h, "color", new Color(.2f, .3f, .9f));
            Recolored(root, c, (session, result) =>
            {
                var px = Pixels((RenderTexture)CloneOf(result, m).GetTexture("_MainTex")); var source = new Color(200 / 255f, 80 / 255f, 60 / 255f); Func<int, int, bool> dyed = (x, y) => Far(px[y * N + x], source) > .1f;
                if (offset) Check("hair with a texture offset", dyed(192, 128) && dyed(250, 10) && !dyed(64, 128), "right=" + dyed(192, 128) + " left=" + dyed(64, 128));
                else Check("hair over the texture border", dyed(8, 250) && dyed(248, 4) && dyed(40, 4) && !dyed(128, 128), "left=" + dyed(8, 250) + " right=" + dyed(248, 4) + " middle=" + dyed(128, 128));
            });
        }
    }
    static void EarsOnHairTexture()
    {
        var tex = Png("ear.png", 64, 64); Material hair = Mat("Hair", tex), ear = Mat("Ear", tex); var shade = new Color(.8f, .5f, .4f); foreach (var m in new[] { hair, ear }) m.SetColor("_ShadowColor", shade);
        foreach (bool layout in new[] { true, false })
        {
            var root = new GameObject("CC Ear"); Quad(root, "Hair", hair, new Rect(0, 0, .5f, 1)); Quad(root, "Ear", ear, new Rect(.5f, 0, .5f, 1), 2);
            var c = Recolor(root, (hair, "Hair"), (ear, "EarTail")); var h = Get(c, "hair"); Set(h, "enabled", true); Set(h, "color", new Color(.2f, .3f, .9f));
            Set(h, "mode", layout ? 1 : 0); Set(h, "earTailMode", layout ? 1 : 2); Set(h, "earTailColor", new Color(.1f, .8f, .2f));
            Recolored(root, c, (session, result) =>
            {
                Material a = CloneOf(result, hair), b = CloneOf(result, ear); if (a == null || b == null) { Check("ears on the hair texture", false, "layout=" + layout + " hair clone=" + a + " ear clone=" + b); return; }
                var px = Pixels((RenderTexture)b.GetTexture("_MainTex"))[32 * 64 + 48];
                if (layout) Check("ear color with the hair layout kept", px.g > px.r && px.g > px.b && a.GetTexture("_MainTex") != b.GetTexture("_MainTex"), "ear pixel " + px);
                else Check("ears that stay as they are", Far(b.GetColor("_ShadowColor"), shade) < .002f && Far(a.GetColor("_ShadowColor"), shade) > .05f && Far(px, new Color(200 / 255f, 80 / 255f, 60 / 255f)) < .03f, "ear shadow " + b.GetColor("_ShadowColor") + " hair shadow " + a.GetColor("_ShadowColor") + " ear pixel " + px);
            });
        }
    }
    static void HairOutlines()
    {
        var tex = Png("o1.png", 64, 64); var line = Png("o2.png", 64, 64); var ms = new[] { Mat("O1", tex), Mat("O2", tex) }; var outline = Shader.Find("Hidden/lilToonOutline");
        var root = new GameObject("CC Outline"); foreach (var m in ms) { m.shader = outline; m.SetTexture("_OutlineTex", line); Quad(root, m.name, m, new Rect(0, 0, 1, 1), Array.IndexOf(ms, m) * 2); }
        var c = Recolor(root, (ms[0], "Hair"), (ms[1], "Hair")); var h = Get(c, "hair"); Set(h, "enabled", true); Set(h, "inner", true); Set(h, "color", new Color(.2f, .3f, .9f));
        Recolored(root, c, (session, result) =>
        {
            int n = ((IList)Get(result, "textures")).Count; var a = CloneOf(result, ms[0]).GetTexture("_OutlineTex");
            Check("one outline texture for all hair", n == 2 && a is RenderTexture && a == CloneOf(result, ms[1]).GetTexture("_OutlineTex"), "textures=" + n);
        });
    }
    static void OutfitTextures()
    {
        var tex = Png("point.png", 64, 64); var imp = (TextureImporter)AssetImporter.GetAtPath(Dir + "/point.png"); imp.filterMode = FilterMode.Point; imp.SaveAndReimport(); tex = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "/point.png");
        var lut = Png("lut.png", 256, 16); Material a = Mat("Lut", tex), b = Mat("Laid", tex); foreach (var m in new[] { a, b }) { m.SetTexture("_ShadowColorTex", lut); m.SetFloat("_UseShadow", 1); } a.SetFloat("_ShadowColorType", 1);
        var root = new GameObject("CC Textures"); Quad(root, "A", a, new Rect(0, 0, 1, 1)); Quad(root, "B", b, new Rect(0, 0, 1, 1), 2);
        var c = Recolor(root, (a, "Outfit"), (b, "Outfit")); var o = Get(c, "outfit"); Set(o, "enabled", true); Set(o, "customized", true); Set(o, "baseColor", new Color(.2f, .3f, .9f));
        Recolored(root, c, (session, result) =>
        {
            Material x = CloneOf(result, a), y = CloneOf(result, b); var main = (RenderTexture)x.GetTexture("_MainTex");
            Check("shadow color LUT stays", x.GetTexture("_ShadowColorTex") == lut && y.GetTexture("_ShadowColorTex") != lut, "LUT=" + x.GetTexture("_ShadowColorTex") + " laid out=" + y.GetTexture("_ShadowColorTex"));
            var baked = (Texture2D)Call(Find("liltoon_MCR.ColorChanger.CCGpu"), null, "BakeAutoAlpha", main, "point");
            Check("point filter stays", main.filterMode == FilterMode.Point && baked.filterMode == FilterMode.Point, "preview=" + main.filterMode + " build=" + baked.filterMode); Object.DestroyImmediate(baked);
        });
    }

    static Component Blue(GameObject root, params Material[] outfit)
    {
        var c = Recolor(root, outfit.Select(m => (m, "Outfit")).ToArray()); var o = Get(c, "outfit"); Set(o, "enabled", true); Set(o, "customized", true); Set(o, "baseColor", new Color(.2f, .3f, .9f)); return c;
    }
    static void SwitchedOffFeatures()
    {
        Texture2D tex = Png("feature.png", 64, 64), cap = Png("cap.png", 32, 32); Material a = Mat("Off", tex), b = Mat("On", tex); foreach (var m in new[] { a, b }) m.SetTexture("_MatCapTex", cap);
        Action<string, Action<GameObject>, Action<Component, object, object>> run = (name, prepare, check) =>
        {
            var root = new GameObject(name); Quad(root, "A", a, new Rect(0, 0, 1, 1)); Quad(root, "B", b, new Rect(0, 0, 1, 1), 2); prepare?.Invoke(root);
            var c = Blue(root, a, b); Recolored(root, c, (session, result) => check(c, session, result));
        };
        Func<object, int> count = result => ((IList)Get(result, "textures")).Count;
        Func<object, bool> recolored = result => CloneOf(result, a).GetTexture("_MatCapTex") is RenderTexture && CloneOf(result, b).GetTexture("_MatCapTex") is RenderTexture;
        run("CC Off", null, (c, session, result) =>
        {
            Check("feature that stays off", CloneOf(result, a).GetTexture("_MatCapTex") == cap && CloneOf(result, a).GetTexture("_MainTex") is RenderTexture && count(result) == 1, "textures=" + count(result));
            using (var all = (IDisposable)Call(session.GetType(), session, "Generate", c, null, true)) Check("bake recolors every texture", recolored(all) && count(all) == 2, "textures=" + count(all));
        });
        run("CC Clip", root =>
        {
            var clip = new AnimationClip(); clip.SetCurve("A", typeof(MeshRenderer), "material._UseMatCap", AnimationCurve.Constant(0, 1, 1)); AssetDatabase.CreateAsset(clip, Dir + "/On.anim");
            root.AddComponent<Animator>().runtimeAnimatorController = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPathWithClip(Dir + "/On.controller", clip);
        }, (c, session, result) => Check("feature that a clip switches on", recolored(result), "textures=" + count(result)));
        run("CC Menu", root =>
        {
            var radial = root.AddComponent(Find("lilMCR.MenuStudio.MacaronMenuRadial")); var drive = Activator.CreateInstance(Find("lilMCR.MenuStudio.MSDrive")); Set(drive, "property", "_UseMatCap"); ((IList)Get(radial, "drives")).Add(drive);
        }, (c, session, result) => Check("feature that a component switches on", recolored(result), "textures=" + count(result)));
        b.SetFloat("_UseMatCap", 1);
        run("CC Shared", null, (c, session, result) => Check("feature that is on for another material", recolored(result) && count(result) == 2 && CloneOf(result, a).GetTexture("_MatCapTex") == CloneOf(result, b).GetTexture("_MatCapTex"), "textures=" + count(result)));
    }
    static void ReusedPreviewTextures()
    {
        var m = Mat("Reuse", Png("reuse.png", 64, 64)); var root = new GameObject("CC Reuse"); Quad(root, "Q", m, new Rect(0, 0, 1, 1)); var c = Blue(root, m);
        Recolored(root, c, (session, shown) =>
        {
            var old = (RenderTexture)CloneOf(shown, m).GetTexture("_MainTex"); var before = Pixels(old); Set(Get(c, "outfit"), "baseColor", new Color(.1f, .7f, .2f)); Color[] want;
            using (var fresh = (IDisposable)Call(session.GetType(), session, "Generate", c, null, false)) want = Pixels((RenderTexture)CloneOf(fresh, m).GetTexture("_MainTex"));
            using (var next = (IDisposable)Call(session.GetType(), session, "Generate", c, shown, false))
            {
                var main = (RenderTexture)CloneOf(next, m).GetTexture("_MainTex");
                Check("preview writes its textures again", main == old && ((IList)Get(shown, "textures")).Count == 0 && want.SequenceEqual(Pixels(main)) && !want.SequenceEqual(before), "same texture=" + (main == old) + " left=" + ((IList)Get(shown, "textures")).Count);
            }
        });
    }
    static void MaskFiles()
    {
        var m = Mat("Masked", Png("masked.png", 64, 64)); var root = new GameObject("CC Masks"); Quad(root, "Q", m, new Rect(0, 0, 1, 1)); var c = Blue(root, m); const string folder = "Temp/ColorChecksMasks";
        try
        {
            Recolored(root, c, (session, result) =>
            {
                var made = new List<Texture2D>(); int alive = 0; var o = Get(c, "outfit");
                Call(session.GetType(), session, "MakeMasks", o, (Action<string, Texture2D>)((name, mask) => { alive = Math.Max(alive, made.Count(t => t)); made.Add(mask); }));
                Texture2D failedOne = null; bool threw = false;
                try { Call(session.GetType(), session, "MakeMasks", o, (Action<string, Texture2D>)((name, mask) => { failedOne = mask; throw new IOException("full"); })); } catch (Exception) { threw = true; }
                Check("one mask in memory at a time", made.Count > 1 && alive == 0 && !made.Any(t => t) && threw && !failedOne, "masks=" + made.Count + " alive=" + alive);
                Call(Find("liltoon_MCR.ColorChanger.CCOutput"), null, "ExportMasks", session, o, folder); int files = Directory.GetFiles(folder, "*.png").Length;
                Check("mask files", files == made.Count, "files=" + files);
            });
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
    static Color[] Drawn(Texture t)
    {
        var old = RenderTexture.active; var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32);
        try { Graphics.Blit(t, rt); return Pixels(rt); } finally { RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt); }
    }
    static void BuildTexture()
    {
        var gpu = Find("liltoon_MCR.ColorChanger.CCGpu"); var rt = (RenderTexture)Call(gpu, null, "NewColorRT", 64, 64); string path = Dir + "/Baked.asset";
        try
        {
            var old = RenderTexture.active; Graphics.Blit(Png("bake.png", 64, 64), rt); RenderTexture.active = old;
            var t = (Texture2D)Call(gpu, null, "BakeAutoAlpha", rt, "Baked"); bool readable = t.isReadable; int mips = t.mipmapCount; var format = t.format; var want = Drawn(t);
            AssetDatabase.CreateAsset(t, path); AssetDatabase.SaveAssetIfDirty(t); Resources.UnloadAsset(t); t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            var got = Drawn(t); Check("build texture without a copy in memory", !readable && !t.isReadable && t.streamingMipmaps && t.mipmapCount == mips && t.format == format && want.SequenceEqual(got) && Far(got[0], new Color(200 / 255f, 80 / 255f, 60 / 255f)) < .03f,
                "readable=" + readable + "/" + t.isReadable + " streaming=" + t.streamingMipmaps + " mips=" + mips + "/" + t.mipmapCount + " " + format + "/" + t.format + " pixel=" + got[0]);
        }
        finally { Call(gpu, null, "Release", rt); }
    }

    static Shader McrShader() => AssetDatabase.FindAssets("t:Shader").Select(g => AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault(x => x && x.FindPropertyIndex("_MCR_Main2ndTexHSVG") >= 0);
    static void PhotoLayerRegion()
    {
        var r = Cube(Mat("Region", Png("region.png"))); var w = Photo(r);
        try
        {
            var g = Groups(w)[0]; Set(w, "region", new Vector4(.25f, .25f, .5f, .5f)); Call(w.GetType(), w, "NewLayer", g, ((Array)Get(g, "channels")).GetValue(0), true);
            var focus = Get(w, "focus"); Check("photo paint layer is not clipped", (Vector4)Get(focus, "region") == new Vector4(0, 0, 1, 1), "region=" + Get(focus, "region"));
        }
        finally { Object.DestroyImmediate(w); Object.DestroyImmediate(r.gameObject); }
    }
    static void PhotoPsdCopyAndMove()
    {
        WritePsd(Dir + "/copy.psd", 64, 64); AssetDatabase.ImportAsset(Dir + "/copy.psd");
        var r = Cube(Mat("Copy", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "/copy.psd"))); var w = Photo(r); var t = w.GetType();
        try
        {
            var g = Groups(w)[0]; var c = ((Array)Get(g, "channels")).GetValue(0); var d = Get(c, "psd"); if (d == null) throw new Exception("psd not indexed: " + Get(c, "psdNote"));
            // Hidden layers only: the canvas is empty, the file on disk is not.
            foreach (var row in (IList)Get(d, "roots")) Set(row, "hidden", true);
            Call(t, w, "Changed", g, c, null, null); Set(w, "showPsdMainColor", true);
            Call(t, w, "EditPixels", g, c, Enum.Parse(t.GetNestedType("PixelCommand", All), "Copy")); Set(w, "showPsdMainColor", false);
            var copied = (Texture2D)Get(w, "pixelClipboard"); var readable = new Color[0];
            if (copied) { var rt = RenderTexture.GetTemporary(copied.width, copied.height, 0, RenderTextureFormat.ARGB32); Graphics.Blit(copied, rt); readable = Pixels(rt); RenderTexture.ReleaseTemporary(rt); }
            Check("photo copies the edited PSD", readable.Length > 0 && readable.All(p => p.a == 0), "pixels=" + readable.Length + " opaque=" + readable.Count(p => p.a > 0) + " message=" + Get(w, "message"));

            var add = d.GetType().GetMethod("Add", All, null, new[] { typeof(bool) }, null);
            for (int i = 0; i < 4; i++)
            {
                add.Invoke(d, new object[] { false }); var old = RenderTexture.active; RenderTexture.active = (RenderTexture)Get(Get(d, "active"), "paint"); GL.Clear(false, true, new Color(i * .2f, .5f, 1 - i * .2f, .6f)); RenderTexture.active = old;
            }
            var top = ((IList)Get(d, "roots"))[0]; Set(d, "active", top); Call(t, w, "Changed", g, c, null, null);
            if (!(bool)Call(t, w, "StartCanvasMove", g, c, Vector2.zero)) throw new Exception("not movable: " + Get(w, "message"));
            var drag = Get(w, "moveDrag"); bool kept = true, same = true;
            foreach (var at in new[] { new Vector2Int(5, 3), new Vector2Int(-9, 20), new Vector2Int(17, -6) })
            {
                Call(t, w, "ApplyCanvasMove", drag, at); kept &= (Object)Get(d, "below") != null; var part = Pixels((RenderTexture)Get(d, "composite"));
                Call(d.GetType(), d, "Compose", 64, 64, null, null); same &= part.SequenceEqual(Pixels((RenderTexture)Get(d, "composite")));
            }
            Call(t, w, "ApplyCanvasMove", drag, Get(drag, "start")); Call(t, w, "EndCanvasMove", false);
            Check("photo PSD move keeps the layers below", kept && same && (Object)Get(d, "below") == null, "kept=" + kept + " same picture=" + same + " released=" + ((Object)Get(d, "below") == null));
        }
        finally { Object.DestroyImmediate(w); Object.DestroyImmediate(r.gameObject); }
    }
    static void PhotoPsdMemory()
    {
        WritePsd(Dir + "/memory.psd", 64, 64); AssetDatabase.ImportAsset(Dir + "/memory.psd"); var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "/memory.psd");
        var r = Cube(Mat("Memory", tex)); var w = Photo(r); var t = w.GetType();
        try
        {
            var g = Groups(w)[0]; var c = ((Array)Get(g, "channels")).GetValue(0); var d = Get(c, "psd"); if (d == null) throw new Exception("psd not indexed: " + Get(c, "psdNote"));
            Func<Color[]> picture = () => Pixels((RenderTexture)Get(d, "composite")); Func<long> cost = () => (long)Get(w, "historyBytes"); Action<bool> step = redo => Call(t, w, "History", g, c, redo);
            Call(t, w, "Changed", g, c, null, null); var full = picture(); var row = ((IList)Get(d, "roots"))[0]; if (!(Object)Get(row, "pixels") || full.Any(p => p.a < 1)) throw new Exception("the layer is not shown");
            Call(t, w, "DeletePsdLayer", g, c, row); long deleted = cost(); bool gone = picture().All(p => p.a == 0);
            step(false); bool back = full.SequenceEqual(picture()); step(true); bool again = picture().All(p => p.a == 0); step(false);
            Check("photo deleted PSD layer", deleted < 4096 && gone && back && again && full.SequenceEqual(picture()), "undo bytes=" + deleted + " gone=" + gone + " undo=" + back + " redo=" + again);

            Call(d.GetType(), d, "Unload"); bool free = !(Object)Get(row, "pixels") && !(Object)Get(d, "composite");
            Call(t, w, "Changed", g, c, null, null); Check("photo unloaded PSD comes back", free && full.SequenceEqual(picture()), "unloaded=" + free);

            var other = Png("other.png", 64, 64); Call(t, w, "Replace", g, c, other); long replaced = cost(); bool now = (Texture2D)Get(c, "input") == other && Get(c, "psd") == null;
            step(false); Check("photo replaced PSD", replaced < 4096 && now && (Texture2D)Get(c, "input") == tex && Get(c, "psd") == d && full.SequenceEqual(picture()), "undo bytes=" + replaced + " replaced=" + now);
        }
        finally { Object.DestroyImmediate(w); Object.DestroyImmediate(r.gameObject); }
    }
    static void PhotoReopenOtherShader()
    {
        var mcr = McrShader(); if (!mcr) { Debug.Log("COLOR SKIP photo reopen with another shader needs a lilMCR shader"); return; }
        var tex = Png("two.png"); var a = Mat("Two", tex); a.SetTexture("_Main2ndTex", tex); a.SetFloat("_UseMain2ndTex", 1); var tone = new Vector4(.3f, 1, 1, 1);
        var r = Cube(a); var w = Photo(r);
        try
        {
            Call(w.GetType(), w, "Save", Groups(w)[0], false, false); r.sharedMaterials[0].shader = mcr;
            var g = Groups(w)[0]; Call(w.GetType(), w, "Reopen", g); var c = ((Array)Get(g, "channels")).GetValue(1); Set(c, "tone", tone); Call(w.GetType(), w, "UpdateLayer", g, c);
            bool baked = (Object)Get(c, "result") != null; Call(w.GetType(), w, "Save", g, false, false);
            Check("photo tone is applied once", !baked && r.sharedMaterials[0].GetVector("_MCR_Main2ndTexHSVG") == tone, "in the picture=" + baked + " in the material=" + r.sharedMaterials[0].GetVector("_MCR_Main2ndTexHSVG"));
        }
        finally { Object.DestroyImmediate(w); Object.DestroyImmediate(r.gameObject); }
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
    static void Fixed()
    {
        Test("hidden outfit", SwitchedOffHolder); Test("EditorOnly parent", EditorOnlyParent); Test("outfit animator", OutfitAnimator); Test("uv placement", UvPlacement);
        Test("lost overrides", LostOverrides); Test("clip remaps", ClipRemaps); Test("streak pairs", StreakPairs); Pixels("target on another avatar", TargetOnAnotherAvatar); Pixels("hidden outfit colors", HiddenOutfitColors); Pixels("visible surface", VisibleSurface); Pixels("hair texels", HairTexels);
        Pixels("ears on the hair texture", EarsOnHairTexture); Pixels("hair outlines", HairOutlines); Pixels("outfit textures", OutfitTextures);
        Pixels("photo layer region", PhotoLayerRegion); Pixels("photo PSD copy and move", PhotoPsdCopyAndMove);
        Pixels("switched off features", SwitchedOffFeatures); Pixels("reused preview textures", ReusedPreviewTextures); Pixels("mask files", MaskFiles); Pixels("build texture", BuildTexture); Pixels("categories follow", CategoriesFollow);
        Pixels("photo PSD memory", PhotoPsdMemory); Test("photo export", PhotoExport); Test("photo draft file", PhotoDraftFile);
    }
    public static string RunAll()
    {
        failed = 0; AssetDatabase.CreateFolder("Assets", "ColorChecksTemp");
        try { Fixed(); } finally { AssetDatabase.DeleteAsset(Dir); }
        string result = "COLOR RESULT failed=" + failed; Debug.Log(result); return result;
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
            Test("psd keys", PsdKeys); Test("photo save untouched", PhotoSaveUntouched); Test("same name rules", SameNameRules); Pixels("changer bake import", ChangerBakeImport); Test("changer undo", ChangerUndo); Dialog("changer remove", ChangerRemoveUndo);
            Dialog("changer bake", ChangerBake); Test("eye layers", EyeLayers); Test("tone mask", ToneMask); Test("texts", Texts);
            Pixels("tone pixels", TonePixels); Pixels("part tone pixels", PartTonePixels);
            Fixed(); Pixels("photo reopen with another shader", PhotoReopenOtherShader);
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
