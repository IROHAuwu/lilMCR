// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules and lilToon.
// Unity -batchmode -projectPath <copy> -executeMethod MaskGeneratorChecks.Run -logFile <log>   (with a graphics device)
// In an open editor call MaskGeneratorChecks.RunAll() instead: it returns the report and does not close Unity.
// Mask Generator with UVs outside 0-1: UDIM tiles, triangles that end at 1.0 and triangles across the border.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class MaskGeneratorChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRMaskCheck", MaskName = "lilMCRMaskCheck_Export";
    const int Size = 64;

    static readonly Type Window = Find("LilMCR.MaskGenerator.UvMaskWindow");
    static readonly int[] QuadTris = { 0, 1, 2, 0, 2, 3 };

    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    static Vector2[] Quad(float x0, float y0, float x1, float y1) => new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) };

    // A window with one renderer loaded, without changing the open scene.
    sealed class Rig : IDisposable
    {
        public readonly ScriptableObject window = ScriptableObject.CreateInstance(Window);
        public readonly Material material;
        readonly GameObject go;
        readonly Mesh mesh;

        public Rig(Vector2[] uv, int[] tris, float tiling = 1f, Material asset = null)
        {
            material = asset != null ? asset : new Material(MacaronCore.MainShader) { hideFlags = HideFlags.HideAndDontSave };
            material.SetTextureScale("_MainTex", new Vector2(tiling, tiling));
            // Every quad has its own place in 3D.
            mesh = new Mesh
            {
                name = MaskName, hideFlags = HideFlags.HideAndDontSave,
                vertices = uv.Select((p, i) => new Vector3(i % 4 == 1 || i % 4 == 2 ? 1 : 0, i % 4 / 2, i / 4)).ToArray(),
                uv = uv, triangles = tris
            };
            go = EditorUtility.CreateGameObjectWithHideFlags(MaskName, HideFlags.HideAndDontSave, typeof(MeshFilter), typeof(MeshRenderer));
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<Renderer>().sharedMaterial = material;
            Set("source", go.GetComponent<Renderer>());
            Call("Load");
        }

        public T Get<T>(string field) => (T)Window.GetField(field, All).GetValue(window);
        public void Set(string field, object value) => Window.GetField(field, All).SetValue(window, value);
        public object Call(string method, params object[] args) => Window.GetMethod(method, All).Invoke(window, args);
        public bool[] Selected => Get<bool[]>("selected");
        public bool[] Black(int padding = 0) => ((Color32[])Call("RasterizeSelection", Size, padding)).Select(p => p.r == 0).ToArray();

        public bool[] Pick(float u, float v, bool island, float radius = 0f)
        {
            Call("ChangeAll", 1);
            Set("mode", island ? 1 : 0);
            Call("PaintAt", new Vector2(u, v), radius);
            return Selected;
        }

        public Rig SelectAll() { Call("ChangeAll", 0); return this; }

        public void Dispose()
        {
            Object.DestroyImmediate(window); Object.DestroyImmediate(go); Object.DestroyImmediate(mesh);
            if (!EditorUtility.IsPersistent(material)) Object.DestroyImmediate(material);
        }
    }

    static bool At(bool[] black, float u, float v) => black[(int)(v * Size) * Size + (int)(u * Size)];

    // Meshes inside 0-1 keep their own arrays: no cost and no change.
    static void InsideStaysAsItWas()
    {
        using (var rig = new Rig(Quad(0, 0, 1, 1), QuadTris))
        {
            Require(rig.Selected != null, "not loaded: " + rig.Get<string>("error"));
            Require(!rig.Get<bool>("uvOutside"), "UVs inside 0-1 show the note");
            Require(ReferenceEquals(rig.Get<Vector2[]>("uv"), rig.Get<Vector2[]>("texUv")) && ReferenceEquals(rig.Get<int[]>("indices"), rig.Get<int[]>("texTris")), "the UVs were copied");
            Require(rig.SelectAll().Black().All(v => v), "a full card is not fully black");
        }
    }

    static void UdimTiles()
    {
        bool[] expected;
        using (var rig = new Rig(Quad(.125f, .25f, .5f, .75f), QuadTris)) expected = rig.SelectAll().Black(2);
        foreach (var tile in new[] { new Vector2(1, 0), new Vector2(2, 0), new Vector2(0, 1), new Vector2(-1, -2) })
            using (var rig = new Rig(Quad(.125f, .25f, .5f, .75f).Select(p => p + tile).ToArray(), QuadTris))
            {
                Require(rig.Selected != null, "tile " + tile + " is refused: " + rig.Get<string>("error"));
                Require(rig.Get<bool>("uvOutside"), "no note for tile " + tile);
                Require(rig.Pick(.3f, .5f, true).All(v => v), "the island cannot be picked, tile " + tile);
                Require(!rig.Pick(.7f, .5f, true).Any(v => v), "a click beside the island picks it, tile " + tile);
                Require(rig.SelectAll().Black(2).SequenceEqual(expected), "the mask differs from tile (0, 0), tile " + tile);
            }
    }

    // Wrapping single vertices would turn 1.0 into 0 and tear these.
    static void EndsAtTheBorder()
    {
        foreach (float shift in new[] { 0f, 1f, -1f })
        {
            using (var rig = new Rig(Quad(shift, 0, shift + 1, 1), QuadTris))
            {
                Require(rig.Get<int[]>("texOwner").Length == 2, "a card that ends at the border was cut, tile " + shift);
                Require(rig.SelectAll().Black().All(v => v), "a full card is not fully black, tile " + shift);
            }
            using (var rig = new Rig(Quad(shift + .75f, .25f, shift + 1, .75f), QuadTris))
            {
                var black = rig.SelectAll().Black();
                Require(At(black, .99f, .5f) && At(black, .76f, .5f) && !At(black, .5f, .5f) && !At(black, .01f, .5f), "wrong area, tile " + shift);
                Require(!rig.Pick(.01f, .5f, true).Any(v => v), "the opposite border picks it, tile " + shift);
            }
        }
        // A seam slightly over the border stays one piece.
        using (var rig = new Rig(Quad(.5f, .25f, 1.00005f, .75f), QuadTris))
            Require(rig.Selected != null && !rig.Get<bool>("uvOutside"), "a rounding error counts as outside");
    }

    static void AcrossTheBorder()
    {
        foreach (float shift in new[] { 0f, 1f, -1f })
            using (var rig = new Rig(Quad(shift - .25f, .25f, shift + .25f, .75f), QuadTris))
            {
                foreach (bool island in new[] { false, true })
                {
                    Require(rig.Pick(.05f, .5f, island).Any(v => v) && rig.Pick(.95f, .5f, island).Any(v => v), "one end cannot be picked, tile " + shift);
                    Require(!rig.Pick(.5f, .5f, island).Any(v => v), "the middle picks it, tile " + shift);
                }
                Require(rig.Pick(.05f, .5f, true).All(v => v), "the island is incomplete, tile " + shift);
                var black = rig.SelectAll().Black();
                Require(At(black, .01f, .5f) && At(black, .24f, .5f) && At(black, .76f, .5f) && At(black, .99f, .5f), "part of the mask is missing, tile " + shift);
                Require(black.Count(v => v) == Size * Size / 4, "wrong mask area, tile " + shift);
                Require(rig.Get<Vector2[]>("texUv").Skip(4).All(p => p.x >= -.25f && p.x <= 1.25f), "points far outside, tile " + shift);
                var points = rig.Get<Vector2[]>("texUv");
                foreach (int i in rig.Get<int[]>("texWire").Concat(rig.Get<int[]>("texTris")))
                    Require(points[i].x >= 0 && points[i].x <= 1, "the preview leaves the texture, tile " + shift);
            }
    }

    // Padding continues at the opposite border.
    static void PaddingWraps()
    {
        using (var rig = new Rig(Quad(1.75f, 1.75f, 2f, 2f), QuadTris))
        {
            var black = rig.SelectAll().Black(2);
            float px = 1f / Size;
            Require(At(black, 1.5f * px, .9f) && !At(black, 2.5f * px, .9f), "horizontal padding");
            Require(At(black, .9f, 1.5f * px) && !At(black, .9f, 2.5f * px), "vertical padding");
            Require(black.Count(v => v) == 20 * 20, "padding area");
        }
    }

    static void IslandsStaySeparate()
    {
        var tris = QuadTris.Concat(QuadTris.Select(i => i + 4)).ToArray();
        // Side by side after wrapping.
        using (var rig = new Rig(Quad(.1f, .1f, .4f, .4f).Concat(Quad(1.6f, .6f, 1.9f, .9f)).ToArray(), tris))
        {
            var islands = rig.Get<int[]>("islands");
            Require(islands[0] == islands[1] && islands[2] == islands[3] && islands[0] != islands[2], "islands " + string.Join(",", islands));
            Require(rig.Pick(.25f, .25f, true).SequenceEqual(new[] { true, true, false, false }), "tile (0, 0)");
            Require(rig.Pick(.75f, .75f, true).SequenceEqual(new[] { false, false, true, true }), "tile (1, 0)");
        }
        // The same vertices one tile apart: not joined, although both land on the same place.
        Vector3[] verts = { Vector3.zero, Vector3.right, Vector3.up };
        var joined = (int[])Window.GetMethod("BuildIslands", All).Invoke(null, new object[]
        {
            verts.Concat(verts).ToArray(),
            new[] { Vector2.zero, Vector2.right, Vector2.up, new Vector2(1, 0), new Vector2(2, 0), new Vector2(1, 1) },
            new[] { 0, 1, 2, 3, 4, 5 }
        });
        Require(joined[0] != joined[1], "islands of different tiles were joined");
    }

    // What a click on a point picks is exactly what the mask covers there.
    static void PickingMatchesTheMask()
    {
        var random = new System.Random(20);
        float Next(float scale) => ((float)random.NextDouble() - .5f) * scale;
        foreach (float scale in new[] { .6f, 1.5f, 4f, 12f })
            for (int round = 0; round < 3; round++)
                using (var rig = new Rig(Enumerable.Range(0, 3).Select(_ => new Vector2(Next(scale) + 1, Next(scale))).ToArray(), new[] { 0, 1, 2 }))
                {
                    var black = rig.SelectAll().Black();
                    for (int y = 0; y < Size; y += 3)
                        for (int x = 0; x < Size; x += 3)
                        {
                            bool hit = false;
                            foreach (float sy in new[] { .25f, .75f }) foreach (float sx in new[] { .25f, .75f })
                                hit |= rig.Pick((x + sx) / Size, (y + sy) / Size, false)[0];
                            Require(hit == black[y * Size + x], "scale " + scale + " round " + round + " pixel " + x + "," + y);
                        }
                }
    }

    static void TiledTexture()
    {
        using (var rig = new Rig(Quad(0, 0, 1, 1), QuadTris, 8f))
        {
            Require(rig.Selected != null && rig.Get<bool>("uvOutside"), "a tiled material is refused");
            Require(rig.SelectAll().Black().All(v => v), "a tiled card is not fully black");
        }
        // Broken but finite values neither hang nor throw.
        using (var rig = new Rig(new[] { new Vector2(-1e9f, 3), new Vector2(1e9f, 4), new Vector2(1e30f, -1e30f) }, new[] { 0, 1, 2 }))
        {
            Require(rig.Selected != null, "finite UVs are refused");
            rig.SelectAll().Black(2);
        }
    }

    static void InvalidValues()
    {
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            var uv = Quad(0, 0, 1, 1);
            uv[2].y = bad;
            using (var rig = new Rig(uv, QuadTris))
                Require(rig.Selected == null && rig.Get<string>("error").StartsWith("UV 含有無效數值"), bad + ": " + rig.Get<string>("error"));
        }
    }

    static void Texts()
    {
        var table = Find("LilMCR.MaskGenerator.MaskText").GetField("Table", All).GetValue(null) as Dictionary<string, string[]>;
        Require(table != null, "no text table");
        string hint = (string)Window.GetField("OutsideHint", All).GetRawConstantValue();
        string invalid = table.Keys.Single(k => k.StartsWith("UV 含有無效數值"));
        foreach (string key in new[] { hint, invalid })
            Require(table.TryGetValue(key, out var row) && row.Length == 3 && row.All(s => !string.IsNullOrWhiteSpace(s)) && row.Distinct().Count() == 3, "missing language: " + key);
    }

    // A script reload keeps the plain arrays of the window, but not the pick grid.
    static void Reload()
    {
        using (var rig = new Rig(Quad(.75f, .25f, 1.25f, .75f), QuadTris))
        {
            rig.Call("OnDisable");
            foreach (string f in new[] { "cells", "texUv", "texTris", "texOwner", "texWire", "lines", "screenUV", "visitStamp" }) rig.Set(f, null);
            foreach (string f in new[] { "broadTriangles", "islandMembers" }) { var list = rig.Get<object>(f); list.GetType().GetMethod("Clear").Invoke(list, null); }
            rig.Call("OnEnable");
            Require(rig.Pick(.05f, .5f, true).All(v => v) && rig.Pick(.95f, .5f, true).All(v => v), "the island cannot be picked");
            rig.Call("UpdateScreenCache", new Rect(0, 0, 100, 100));
        }
    }

    // The saved file, its assignment, and "Edit", which reads the mask back as the selection.
    static void ExportAndReadBack()
    {
        string library = (string)Window.GetField("LibraryFolder", All).GetRawConstantValue(), path = library + "/" + MaskName + ".png";
        bool hadLibrary = AssetDatabase.IsValidFolder(library), hadParent = AssetDatabase.IsValidFolder("Assets/lilMCR");
        Require(!File.Exists(path), path + " exists already");
        var asset = new Material(MacaronCore.MainShader);
        AssetDatabase.CreateAsset(asset, Folder + "/Export.mat");
        try
        {
            var tris = QuadTris.Concat(QuadTris.Select(i => i + 4)).ToArray();
            using (var rig = new Rig(Quad(.1f, .1f, .4f, .4f).Concat(Quad(1.75f, .5f, 2.25f, .75f)).ToArray(), tris, 1f, asset))
            {
                var expected = rig.Pick(.95f, .6f, true).ToArray();
                Require(expected.SequenceEqual(new[] { false, false, true, true }), "selection");
                rig.Set("sizeIndex", 0); rig.Set("saveName", MaskName);
                rig.Call("Export");
                var saved = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Require(saved != null && asset.GetTexture("_MCR_GlobalMask") == saved, "the mask is not on the material");
                Require(saved.wrapMode == TextureWrapMode.Repeat, "the mask does not repeat");
                var png = new Texture2D(2, 2);
                try
                {
                    png.LoadImage(File.ReadAllBytes(path));
                    bool Black(float u, float v) => png.GetPixel((int)(u * png.width), (int)(v * png.height)).r < .5f;
                    Require(Black(.01f, .6f) && Black(.99f, .6f) && !Black(.5f, .6f) && !Black(.25f, .25f), "wrong pixels in the file");
                }
                finally { Object.DestroyImmediate(png); }
                rig.Call("ChangeAll", 1);
                rig.Call("LoadSelectionFromMask", saved);
                Require(rig.Selected.SequenceEqual(expected), "the mask reads back as another selection");
            }
        }
        finally
        {
            AssetDatabase.DeleteAsset(path);
            if (!hadLibrary) AssetDatabase.DeleteAsset(library);
            if (!hadParent) AssetDatabase.DeleteAsset("Assets/lilMCR");
        }
    }

    public static string RunAll()
    {
        var report = new StringBuilder();
        int failed = 0;
        AssetDatabase.DeleteAsset(Folder);
        AssetDatabase.CreateFolder("Assets", Folder.Substring("Assets/".Length));
        try
        {
            foreach (Action check in new Action[] { InsideStaysAsItWas, UdimTiles, EndsAtTheBorder, AcrossTheBorder, PaddingWraps, IslandsStaySeparate,
                PickingMatchesTheMask, TiledTexture, InvalidValues, Texts, Reload, ExportAndReadBack })
            {
                try { check(); report.AppendLine("PASS " + check.Method.Name); }
                catch (Exception e) { failed++; report.AppendLine("FAIL " + check.Method.Name + ": " + e.GetBaseException()); }
            }
        }
        finally { AssetDatabase.DeleteAsset(Folder); }
        report.AppendLine("MASK RESULT failed=" + failed);
        return report.ToString();
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        string report = RunAll();
        Debug.Log(report);
        EditorApplication.Exit(report.Contains("failed=0") ? 0 : 1);
    }
}
