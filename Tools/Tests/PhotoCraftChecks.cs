// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules.
// Unity -batchmode -projectPath <copy> -executeMethod PhotoCraftChecks.Run -logFile <log>   (with a graphics device)
// In an open editor call PhotoCraftChecks.RunAll(): it touches no scene and no asset.
// PSD layer stack: a stroke that keeps the blend below the painted layer must give the same picture as a full blend. The same for a layer that is dragged.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

public static class PhotoCraftChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Type Doc = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Chromaloom.PsdIndex")).First(t => t != null);
    static readonly Type RowType = Doc.GetNestedType("Row", All);
    static readonly MethodInfo ComposeMethod = Doc.GetMethod("Compose", All);
    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    static object Get(object o, string name) => o.GetType().GetField(name, All).GetValue(o);
    static void Set(object o, string name, object value) => o.GetType().GetField(name, All).SetValue(o, value);

    // The smallest PSD the reader takes: one empty layer.
    static object NewDocument(int size)
    {
        string file = Path.GetFullPath("Temp/lilMCRPhotoCraftCheck" + size + ".psd");
        using (var b = new BinaryWriter(File.Create(file)))
        {
            void Short(int v) { b.Write((byte)(v >> 8)); b.Write((byte)v); }
            void Int(int v) { Short(v >> 16); Short(v); }
            void Key(string k) { foreach (char c in k) b.Write((byte)c); }
            Key("8BPS"); Short(1); b.Write(new byte[6]); Short(3); Int(size); Int(size); Short(8); Short(3);
            Int(0); Int(0);
            const int extra = 12, layer = 16 + 2 + 4 * 6 + 12 + 4 + extra, info = 2 + layer + 4 * 2;
            Int(info + 4); Int(info); Short(1);
            for (int i = 0; i < 4; i++) Int(0);
            Short(4); foreach (int id in new[] { -1, 0, 1, 2 }) { Short(id); Int(2); }
            Key("8BIM"); Key("norm"); b.Write((byte)255); b.Write(new byte[3]); Int(extra); b.Write(new byte[extra]);
            b.Write(new byte[4 * 2]);
        }
        return Activator.CreateInstance(Doc, All, null, new object[] { file }, null);
    }
    static object Add(object doc, bool group)
    {
        Doc.GetMethods(All).First(m => m.Name == "Add" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(bool)).Invoke(doc, new object[] { group });
        return Get(doc, "active");
    }
    static void Fill(object row, System.Random random)
    {
        var small = new Texture2D(16, 16, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        var pixels = new Color32[256];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)(random.Next(3) == 0 ? 0 : random.Next(256)));
        small.SetPixels32(pixels); small.Apply();
        var old = RenderTexture.active;
        Graphics.Blit(small, (RenderTexture)Get(row, "paint"));
        RenderTexture.active = old;
        Object.DestroyImmediate(small);
    }
    static RenderTexture Compose(object doc, int size, object painted = null, object stroke = null)
        => (RenderTexture)ComposeMethod.Invoke(doc, ComposeMethod.GetParameters().Length == 2 ? new object[] { size, size } : new[] { size, size, painted, stroke });
    static Color32[] Read(RenderTexture rt)
    {
        var old = RenderTexture.active;
        var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        try { RenderTexture.active = rt; t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); return t.GetPixels32(); }
        finally { RenderTexture.active = old; Object.DestroyImmediate(t); }
    }
    static int Different(Color32[] a, Color32[] b)
    {
        int n = 0;
        for (int i = 0; i < a.Length; i++) if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b || a[i].a != b[i].a) n++;
        return n;
    }
    static void Clear(object doc) => Doc.GetMethod("Clear", All).Invoke(doc, null);

    // Random stacks: groups in groups, clipped rows, every blend mode, hidden rows, opacity.
    static void CheckStrokes()
    {
        const int size = 64;
        var modes = (string[])Doc.GetField("Modes", All).GetValue(null);
        int kept = 0;
        for (int seed = 0; seed < 150; seed++)
        {
            var random = new System.Random(seed);
            object doc = NewDocument(size);
            try
            {
                var rows = new List<object>();
                int count = random.Next(3, 14);
                for (int i = 0; i < count; i++)
                {
                    if (random.Next(3) == 0) Set(doc, "active", rows.Count == 0 ? null : rows[random.Next(rows.Count)]);
                    bool group = random.Next(4) == 0;
                    object row = Add(doc, group);
                    if (!group) { Fill(row, random); rows.Add(row); }
                    string mode = modes[random.Next(modes.Length)];
                    if (mode != "pass" && (!group || random.Next(2) == 0)) Set(row, "mode", mode);
                    Set(row, "opacity", random.Next(2) == 0 ? 255 : random.Next(256));
                    Set(row, "fill", random.Next(2) == 0 ? 255 : random.Next(256));
                    Set(row, "clip", random.Next(3) == 0);
                    Set(row, "hidden", random.Next(6) == 0);
                }
                for (int stroke = 0; stroke < 3; stroke++)
                {
                    object painted = rows[random.Next(rows.Count)], key = new object();
                    for (int step = 0; step < 3; step++)
                    {
                        Fill(painted, random);
                        var part = Read(Compose(doc, size, painted, key));
                        if ((Object)Get(doc, "below") != null) kept++;
                        if (step == 1) continue;   // two strokes in a row without a full blend between them
                        int different = Different(part, Read(Compose(doc, size)));
                        Require(different == 0, "seed " + seed + " stroke " + stroke + " step " + step + ": " + different + " pixels differ");
                    }
                    // An edit below, as every edit outside a stroke does it.
                    object other = rows[random.Next(rows.Count)];
                    Compose(doc, size, painted, key);
                    Fill(other, random); Compose(doc, size);
                    Require((Object)Get(doc, "below") == null, "a full blend keeps the old lower layers");
                    Require(Different(Read(Compose(doc, size, painted, key)), Read(Compose(doc, size))) == 0, "seed " + seed + ": old lower layers after an edit");
                }
            }
            finally { Clear(doc); }
        }
        Require(kept > 200, "the lower layers were kept only " + kept + " times");
    }

    // Dragging a row changes its place, not its pixels; the rows below stay kept.
    static void CheckMoves()
    {
        const int size = 64;
        var modes = (string[])Doc.GetField("Modes", All).GetValue(null);
        int kept = 0;
        for (int seed = 0; seed < 30; seed++)
        {
            var random = new System.Random(seed);
            object doc = NewDocument(size);
            try
            {
                var rows = new List<object>();
                for (int i = 0; i < 6; i++)
                {
                    object row = Add(doc, false); Fill(row, random); rows.Add(row);
                    string mode = modes[random.Next(modes.Length)]; if (mode != "pass") Set(row, "mode", mode);
                    Set(row, "clip", random.Next(4) == 0);
                }
                object moved = rows[random.Next(3, rows.Count)], drag = new object(); Color32[] last = null; int changed = 0;
                for (int step = 0; step < 4; step++)
                {
                    Set(moved, "x", random.Next(-size, size)); Set(moved, "y", random.Next(-size, size));
                    var part = Read(Compose(doc, size, moved, drag));
                    if ((Object)Get(doc, "below") != null) kept++;
                    if (last != null) changed += Different(last, part);
                    last = part;
                    if (step == 1) continue;
                    int different = Different(part, Read(Compose(doc, size)));
                    Require(different == 0, "seed " + seed + " step " + step + ": " + different + " pixels differ");
                }
                if (seed == 0) Require(changed > 0, "the moved row does not move");
            }
            finally { Clear(doc); }
        }
        Require(kept > 40, "the lower layers were kept only " + kept + " times");
    }

    // Milliseconds per brush event of the stack alone; painted: 0 = top layer.
    public static string Time(int size, int layers, int painted, int frames = 10, int rounds = 9)
    {
        object doc = NewDocument(size);
        try
        {
            var random = new System.Random(1); var rows = new List<object>();
            for (int i = 0; i < layers; i++) { object row = Add(doc, false); Fill(row, random); rows.Insert(0, row); if (i % 3 == 1) Set(row, "mode", "mul "); if (i % 3 == 2) Set(row, "mode", "lite"); }
            var one = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            void Wait(RenderTexture rt) { var old = RenderTexture.active; RenderTexture.active = rt; one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); RenderTexture.active = old; }
            var ms = new[] { new List<double>(), new List<double>() };
            for (int r = -1; r < rounds; r++)
                foreach (int k in (r & 1) == 0 ? new[] { 0, 1 } : new[] { 1, 0 })
                {
                    object key = k == 1 ? new object() : null, row = k == 1 ? rows[painted] : null;
                    Wait(Compose(doc, size, row, key));
                    var w = Stopwatch.StartNew();
                    for (int f = 0; f < frames; f++) Compose(doc, size, row, key);
                    Wait((RenderTexture)Get(doc, "composite"));
                    if (r >= 0) ms[k].Add(w.Elapsed.TotalMilliseconds / frames);
                }
            Object.DestroyImmediate(one);
            foreach (var l in ms) l.Sort();
            return size + " px, " + layers + " layers, painting layer " + painted + " from the top: full " + ms[0][rounds / 2].ToString("0.00") + " ms, stroke " + ms[1][rounds / 2].ToString("0.00") + " ms";
        }
        finally { Clear(doc); }
    }

    public static string RunAll()
    {
        int passed = 0, failed = 0;
        foreach (var test in new Action[] { CheckStrokes, CheckMoves })
        {
            try { test(); Debug.Log("PHOTOCRAFT PASS " + test.Method.Name); passed++; }
            catch (Exception e) { Debug.LogError("PHOTOCRAFT FAIL " + test.Method.Name + " | " + e.GetBaseException()); failed++; }
        }
        string result = "PHOTOCRAFT RESULT passed=" + passed + " failed=" + failed;
        Debug.Log(result);
        return result;
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        EditorApplication.Exit(RunAll().EndsWith("failed=0") ? 0 : 1);
    }
}
