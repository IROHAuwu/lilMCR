// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules.
// Unity -batchmode -projectPath <copy> -executeMethod EdgeFadeChecks.Run -logFile <log>   (with a graphics device)
// In an open editor call EdgeFadeChecks.RunAll(): it runs the checks that leave the scene and the project as they are.
// Edge Fade UV coverage, Material Variants and reuse of its files, and the Mask Generator after a script reload.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using liltoon_MCR;
using liltoon_MCR.Indent;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

public static class EdgeFadeChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCREdgeFadeCheck", Name = "EdgeFadeCheck";
    const int R = 64;

    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
    static Type Baker => Find("lilMCR.EdgeFade.EdgeFadeBaker");
    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    static bool[] Raster(Vector2[] uv, int[] tris)
    {
        var covered = new bool[R * R];
        Baker.GetMethod("Raster", All).Invoke(null, new object[] { uv, tris, Enumerable.Range(0, tris.Length / 3).ToList(), new Vector4(1, 1, 0, 0), R, covered });
        return covered;
    }
    static Vector2[] Quad(float x0, float y0, float x1, float y1) => new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) };
    static readonly int[] QuadTris = { 0, 1, 2, 0, 2, 3 };

    static void CheckFullTile()
    {
        Require(Raster(Quad(0, 0, 1, 1), QuadTris).All(v => v), "a card that fills the texture is not fully covered");
        Require(Raster(Quad(1, 0, 2, 1), QuadTris).All(v => v), "the same card one tile further is not fully covered");
        var settings = Activator.CreateInstance(Find("lilMCR.EdgeFade.EdgeFadeSettings"));
        var fade = (float[])Baker.GetMethod("InwardFade", All).Invoke(null, new object[] { settings, Raster(Quad(0, 0, 1, 1), QuadTris), null, R, 0f, 1f });
        Require(fade[0] < .5f && fade[R / 2 * R + R / 2] > .99f && !fade.Any(float.IsNaN), "a card that fills the texture does not fade from its border");
        var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, new Vector3(1, 1), Vector3.up }, uv = Quad(0, 0, 1, 1), triangles = QuadTris };
        try
        {
            var lines = (bool[])Baker.GetMethod("OpenEdgeLines", All).Invoke(null, new object[] { mesh, mesh.uv, QuadTris, new List<int> { 0, 1 }, new Vector4(1, 1, 0, 0), R, false });
            for (int i = 0; i < R; i++)
                Require(lines[i] && lines[(R - 1) * R + i] && lines[i * R] && lines[i * R + R - 1], "the outline of the card is not an open edge at " + i);
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    // A piece across the tile border covers both ends of the texture, not the strip between them.
    static void CheckAcrossBorder()
    {
        foreach (float shift in new[] { 0f, 1f, -1f })
        {
            var covered = Raster(Quad(-.25f + shift, .25f, .25f + shift, .75f), QuadTris);
            Require(covered[R / 2 * R + 2] && covered[R / 2 * R + R - 3], "part of the piece is missing, tile " + shift);
            Require(!covered[R / 2 * R + R / 2], "the piece covers the middle of the texture, tile " + shift);
        }
    }

    // A sheet with a reversed copy of its faces keeps its open border.
    static void CheckDoubledCard()
    {
        Vector3[] corners = { Vector3.zero, Vector3.right, new Vector3(1, 1), Vector3.up };
        var uv = Quad(.25f, .25f, .75f, .75f);
        int[] tris = { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6 };
        var mesh = new Mesh { vertices = corners.Concat(corners).ToArray(), uv = uv.Concat(uv).ToArray(), triangles = tris };
        try
        {
            foreach (bool border in new[] { false, true })
            {
                var lines = (bool[])Baker.GetMethod("OpenEdgeLines", All).Invoke(null, new object[] { mesh, mesh.uv, tris, new List<int> { 0, 1, 2, 3 }, new Vector4(1, 1, 0, 0), R, border });
                Require(lines[R / 4 * R + R / 2] && lines[R * 3 / 4 * R + R / 2] && lines[R / 2 * R + R / 4] && lines[R / 2 * R + R * 3 / 4], "the border of the card is closed");
                Require(!lines[R / 2 * R + R / 2], "the diagonal of the card counts as open");
            }
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    // An existing alpha mask counts as lilToon reads it: own tiling, linear values, nothing in opaque materials.
    static void CheckOldMask()
    {
        var ramp = Enumerable.Range(0, 4).Select(i => new Color32((byte)(i * 60), 0, 0, 255)).ToArray();     // 4 x 1
        float[] Mask(Vector2 st, Vector2 offset, bool srgb)
        {
            var m = Enumerable.Repeat(1f, 16).ToArray();
            Baker.GetMethod("MultiplyMask", All).Invoke(null, new object[] { m, 4, ramp, 4, 1, st, offset, null, srgb, 1f, 0f });
            return m;
        }
        void Same(float[] m, string what, params float[] want) { for (int i = 0; i < 16; i++) Require(Mathf.Abs(m[i] - want[i % 4]) < 1e-4f, what + " " + i + ": " + m[i] + ", not " + want[i % 4]); }
        const float a = 60 / 255f, b = 120 / 255f, c = 180 / 255f;
        Same(Mask(Vector2.one, Vector2.zero, false), "plain", 0, a, b, c);
        Same(Mask(Vector2.one, new Vector2(.25f, 0), false), "offset", a, b, c, 0);
        Same(Mask(new Vector2(2, 1), Vector2.zero, false), "tiling", a, c, a, c);
        Same(Mask(Vector2.one, Vector2.zero, true), "sRGB", 0, Mathf.GammaToLinearSpace(a), Mathf.GammaToLinearSpace(b), Mathf.GammaToLinearSpace(c));

        bool Opaque(string shader, float mode)
        {
            var m = new Material(Shader.Find(shader));
            try { m.SetFloat("_TransparentMode", mode); return (bool)Baker.GetMethod("IsOpaque", All).Invoke(null, new object[] { m }); }
            finally { Object.DestroyImmediate(m); }
        }
        Require(Opaque("lilToon", 0) && Opaque("_lil/lilToonMulti", 0), "opaque materials are not recognised");
        Require(!Opaque("Hidden/lilToonTransparent", 0) && !Opaque("Hidden/lilToonCutout", 0) && !Opaque("Hidden/lilToonFur", 0) && !Opaque("_lil/lilToonMulti", 2), "a material that shows its alpha counts as opaque");
    }

    // Only a material that shows both sides gets its back faces culled.
    static void CheckCull()
    {
        var settings = Activator.CreateInstance(Find("lilMCR.EdgeFade.EdgeFadeSettings"));
        foreach (int cull in new[] { 0, 1, 2 })
        {
            var m = new Material(Shader.Find("Hidden/lilToonTransparent"));
            try
            {
                m.SetFloat("_Cull", cull);
                Find("lilMCR.EdgeFade.EdgeFadeMaterials").GetMethod("ApplyRenderMode", All).Invoke(null, new object[] { m, settings, new List<string>(), false });
                Require(m.GetFloat("_Cull") == (cull == 0 ? 2 : cull), "cull " + cull + " became " + m.GetFloat("_Cull"));
            }
            finally { Object.DestroyImmediate(m); }
        }
    }

    static void CheckHover()
    {
        var window = (EditorWindow)ScriptableObject.CreateInstance(Find("lilMCR.EdgeFade.EdgeFadeWindow"));
        try { Require(window.wantsMouseMove, "the UV view hears nothing of the mouse"); }
        finally { Object.DestroyImmediate(window); }
    }

    static Material NewAsset(Material m, string file) { AssetDatabase.CreateAsset(m, Folder + "/" + file); return m; }

    static Renderer Card(Material m)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        return NewCard(m);
    }

    static Renderer NewCard(Material m)
    {
        var root = new GameObject(Name); root.AddComponent<Animator>();
        var card = GameObject.CreatePrimitive(PrimitiveType.Quad); card.transform.SetParent(root.transform, false);
        var r = card.GetComponent<Renderer>(); r.sharedMaterial = m;
        return r;
    }

    static List<string> applyMessages;
    static Material Apply(Renderer r, float width, float unmix = 1f, bool fromTexture = false, string mode = "Transparent")
    {
        Type st = Find("lilMCR.EdgeFade.EdgeFadeSettings"), tt = Find("lilMCR.EdgeFade.EdgeFadeTarget"), apply = Find("lilMCR.EdgeFade.EdgeFadeApply");
        object s = Activator.CreateInstance(st), t = Activator.CreateInstance(tt);
        st.GetField("width").SetValue(s, width); st.GetField("maskResolution").SetValue(s, 256); st.GetField("unmix").SetValue(s, unmix);
        st.GetField("renderMode").SetValue(s, Enum.Parse(st.GetNestedType("RenderMode"), mode));
        tt.GetField("renderer").SetValue(t, r); tt.GetField("triangleCount").SetValue(t, 2);
        tt.GetField("triangles").SetValue(t, new[] { 0, 1 }); tt.GetField("edgeTriangles").SetValue(t, fromTexture ? new int[0] : new[] { 0, 1 });
        var info = apply.GetMethod("ReadInfo", All).Invoke(null, new object[] { r.sharedMaterial });
        if (info != null) tt.GetField("originalMaterial").SetValue(t, apply.GetMethod("LoadOriginal", All).Invoke(null, new[] { info }));
        var messages = applyMessages = new List<string>();
        Require((bool)apply.GetMethod("Apply", All).Invoke(null, new[] { s, t, messages }), string.Join(" ", messages));
        return r.sharedMaterial;
    }

    static void CheckVariant()
    {
        var parent = NewAsset(new Material(MacaronCore.MainShader), "Parent.mat");
        var variant = NewAsset(new Material(parent) { parent = parent }, "Variant.mat");
        variant.SetColor("_Color", Color.red);
        var r = Card(variant);
        for (int i = 0; i < 2; i++)     // new files, then the same files again
        {
            var m = Apply(r, .1f + .2f * i);
            Require(m.shader.name.Contains("Transparent"), "the result of a Material Variant stays on " + m.shader.name);
            Require(m.GetColor("_Color") == Color.red, "the values of the variant are lost");
        }
        Require(variant.isVariant && variant.parent == parent && variant.shader == MacaronCore.MainShader, "the source variant was changed");
    }

    // Apply again: a change made on the applied material stays, everything Edge Fade writes starts from the original.
    static void CheckApplyAgain()
    {
        Material main = NewAsset(new Material(MacaronCore.MainShader), "Again.mat");
        main.SetFloat("_Cutoff", .4f); main.SetFloat("_Cull", 0f); main.SetFloat("_ZWrite", 0f); main.renderQueue = 2100;
        Material variant = NewAsset(new Material(main) { parent = main }, "AgainVariant.mat");
        Material multi = NewAsset(new Material(Shader.Find("_lil/lilToonMulti")), "AgainMulti.mat");
        Material plain = NewAsset(new Material(Shader.Find("lilToon")), "AgainPlain.mat");
        string[] modeProperties = { "_SrcBlend", "_DstBlend", "_SrcBlendAlpha", "_DstBlendAlpha", "_AlphaToMask", "_ZWrite", "_ZTest", "_Cutoff", "_Cull" };
        string Mode(Material m) => m.shader.name + " " + m.renderQueue + " " + string.Join(" ", modeProperties.Select(p => m.GetFloat(p)));
        foreach (Material source in new[] { main, variant, plain, multi })
        {
            string before = EditorJsonUtility.ToJson(source);
            var r = NewCard(source);
            try
            {
                // What each mode makes of the untouched original.
                var fresh = new Dictionary<string, string>();
                string[] modes = { "Transparent", "AlphaToCoverage", "Keep" };
                foreach (string mode in modes) { fresh[mode] = Mode(Apply(r, .1f, 1f, false, mode)); r.sharedMaterial = source; }

                Material m = Apply(r, .1f);
                string file = AssetDatabase.GetAssetPath(m);
                m.SetFloat("_ShadowBorder", .123f);
                m.SetFloat("_UseRim", 1f);
                foreach (string mode in new[] { "Transparent", "AlphaToCoverage", "Transparent", "Keep", "AlphaToCoverage", "Keep", "Keep", "Transparent" })
                {
                    m.SetFloat("_AlphaMaskScale", .5f);
                    m = Apply(r, .3f, 1f, false, mode);
                    string what = source.name + ", " + mode + ": ";
                    Require(AssetDatabase.GetAssetPath(m) == file, what + "new files");
                    Require(Mathf.Abs(m.GetFloat("_ShadowBorder") - .123f) < 1e-4f && m.GetFloat("_UseRim") == 1f, what + "a change on the applied material is lost");
                    Require(Mode(m) == fresh[mode], what + Mode(m) + ", from the original " + fresh[mode]);
                    Require(m.GetFloat("_AlphaMaskScale") == 1f && m.GetFloat("_AlphaMaskMode") == 1f && AssetDatabase.GetAssetPath(m.GetTexture("_AlphaMask")) == file.Replace(".mat", "_Mask.png"), what + "wrong mask values");
                }
                // The mode of these is up to the user.
                foreach (string mode in source == multi ? modes : new[] { "Keep" })
                {
                    m = Apply(r, .1f, 1f, false, mode);
                    if (source == multi) m.SetFloat("_TransparentMode", 2f); else m.shader = Shader.Find("Hidden/lilToonTransparent");
                    m.SetFloat("_DstBlend", 10f); m.SetFloat("_Cutoff", .002f); m.renderQueue = 2470;
                    string own = Mode(m);
                    m = Apply(r, .3f, 1f, false, mode);
                    Require(Mode(m) == own && (source != multi || m.GetFloat("_TransparentMode") == 2f), source.name + ", " + mode + ": the mode set by hand is lost: " + Mode(m) + ", not " + own);
                }
                if (source == plain)
                {
                    m = Apply(r, .1f);
                    m.shader = Shader.Find("Hidden/lilToonTransparentOutline");
                    m = Apply(r, .3f);
                    Require(m.shader.name == "Hidden/lilToonTransparentOutline" && m.GetFloat("_DstBlend") == 10f, "the outline switched on by hand is lost: " + m.shader.name);
                    m = Apply(r, .3f, 1f, false, "Keep");
                    Require(Mode(m) == fresh["Keep"], "Keep after a change of the shader: " + Mode(m));
                }
                Require(EditorJsonUtility.ToJson(source) == before, source.name + " was changed");
                Require((bool)Find("lilMCR.EdgeFade.EdgeFadeApply").GetMethod("Restore", All).Invoke(null, new object[] { r, 0 }) && r.sharedMaterial == source, source.name + " does not come back");
            }
            finally { Object.DestroyImmediate(r.transform.root.gameObject); }
        }
    }

    // Without its original an applied material is faded a second time: the user is told.
    static void CheckLostOriginal()
    {
        var source = NewAsset(new Material(MacaronCore.MainShader), "Lost.mat");
        var r = NewCard(source);
        try
        {
            bool Warned(Material m) => applyMessages.Contains((string)Find("lilMCR.EdgeFade.EFText").GetMethod("F", All).Invoke(null,
                new object[] { "{0}：這個材質已經含有邊緣淡出的遮罩（可能是轉換或複製出來的），再套用會疊加兩次淡出。請改從原本的材質套用。", new object[] { m.name } }));
            var first = Apply(r, .1f);
            Apply(r, .2f);
            Require(!Warned(source) && !Warned(first), "a warning although the original is there");
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(source));
            Apply(r, .3f);
            Require(Warned(first), "no warning about the second fade: " + string.Join(" ", applyMessages));
        }
        finally { Object.DestroyImmediate(r.transform.root.gameObject); }
    }

    // World Shadow puts a copy of the applied material into the slot: Edge Fade goes on from there. Skin Press follows each step.
    static void CheckUnderWorldShadow()
    {
        Type tool = Find("lilMCR.EdgeFade.EdgeFadeApply"), infoType = tool.GetNestedType("AppliedInfo", All);
        var source = NewAsset(new Material(MacaronCore.MainShader), "Under.mat");
        var r = NewCard(source);
        var edited = new Mesh { name = "Edited" };
        try
        {
            var indent = new GameObject(MacaronIndent.ObjectName).AddComponent<MacaronIndent>();
            indent.transform.SetParent(r.transform.root, false);
            indent.SetMaterialSlot(r, 0, source, true);
            void Pressed(string step) => Require(indent.TryGetMaterialSlot(r, 0, r.sharedMaterial, out bool on) && on, "Skin Press is lost after " + step);
            object Info() => tool.GetMethod("ReadInfo", All).Invoke(null, new object[] { r.sharedMaterial });
            int[] Triangles() { object info = Info(); Require(info != null, "Edge Fade does not know the material in the slot"); return (int[])infoType.GetField("triangles").GetValue(info); }
            byte[] Mask(Material m) => System.IO.File.ReadAllBytes(AssetDatabase.GetAssetPath(m.GetTexture("_AlphaMask")));

            var first = Apply(r, .1f);
            byte[] mask = Mask(first);
            Pressed("Apply");
            MacaronWorldShadowReceivers.Apply(r.transform.root.gameObject, MacaronWorldShadowReceivers.MaterialFolder(Folder));
            Require(r.sharedMaterial != first && MacaronWorldShadowReceivers.IsReceiverCopy(r.sharedMaterial), "fixture: no receiver copy");
            Pressed("World Shadow");
            Require(Triangles().SequenceEqual(new[] { 0, 1 }), "wrong selection");

            var receiver = r.sharedMaterial;
            var again = Apply(r, .1f);
            Require(again != first && again != receiver && Mask(again).SequenceEqual(mask), "a second fade on the first");
            Require(((int)again.GetFloat("_StencilRef") & 128) != 0, "the part receives the shadow again");
            Pressed("Apply again");

            // One of the two triangles is cut away while the slot holds the receiver copy.
            r.sharedMaterial = receiver;
            var filter = r.GetComponent<MeshFilter>();
            Mesh quad = filter.sharedMesh;
            edited.vertices = quad.vertices; edited.uv = quad.uv; edited.triangles = quad.triangles.Take(3).ToArray();
            filter.sharedMesh = edited;
            MacaronMeshEditEvents.Notify(new MacaronMeshEditEvent
            {
                Operation = MacaronMeshEditOperation.Delete, AvatarRoot = r.transform.root, SourceRenderer = r, PreviousMesh = quad, NewMesh = edited, EditedSlot = 0,
                SourceMeshChanged = true, PreviousSlotTriCount = 2, NewSlotTriCount = 1, OldToNewTriangles = new IReadOnlyList<int>[] { new[] { 0 }, new int[0] },
                OldToNewVertices = Enumerable.Range(0, quad.vertexCount).Select(v => (IReadOnlyList<int>)new[] { v }).ToArray(),
            });
            Require(Triangles().SequenceEqual(new[] { 0 }), "the stored selection does not follow the mesh");

            indent.SetMaterialSlot(r, 0, receiver, true);
            Require((bool)tool.GetMethod("Restore", All).Invoke(null, new object[] { r, 0 }) && r.sharedMaterial == source, "the original does not come back");
            Pressed("Restore");
        }
        finally { Object.DestroyImmediate(r.transform.root.gameObject); Object.DestroyImmediate(edited); }
    }

    // The NDMF preview of another tool keeps in-memory copies of the applied material.
    static void CheckReuse()
    {
        var r = Card(NewAsset(new Material(MacaronCore.MainShader), "Reuse.mat"));
        var first = Apply(r, .1f);
        var copy = new Material(first);
        GameObject user = null;
        try
        {
            Require(Apply(r, .3f) == first, "a preview copy makes Apply Again write a second set of files");
            user = GameObject.CreatePrimitive(PrimitiveType.Quad); user.GetComponent<Renderer>().sharedMaterial = copy;
            Require(Apply(r, .5f) != first, "Apply Again overwrote a mask that another object in the scene uses");
        }
        finally { Object.DestroyImmediate(user); Object.DestroyImmediate(copy); }
    }

    // Only the background removal changes the main texture. Without it the material keeps the original one instead of
    // taking a second copy to the avatar.
    static void CheckUnchangedMain()
    {
        var pixels = new Texture2D(128, 128, TextureFormat.RGBA32, false);
        pixels.SetPixels32(Enumerable.Range(0, 128 * 128).Select(i => (new Vector2(i % 128 - 64, i / 128 - 64)).magnitude < 40 ? new Color32(200, 40, 60, 255) : new Color32(250, 240, 230, 255)).ToArray());
        System.IO.File.WriteAllBytes(Folder + "/Main.png", pixels.EncodeToPNG());
        Object.DestroyImmediate(pixels);
        AssetDatabase.ImportAsset(Folder + "/Main.png");
        var main = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/Main.png");
        var source = NewAsset(new Material(MacaronCore.MainShader), "Main.mat");
        source.SetTexture("_MainTex", main);
        foreach (float unmix in new[] { 0f, 1f, 0f })
        {
            var m = Apply(Card(source), .2f, unmix, true);
            string own = AssetDatabase.GetAssetPath(m).Replace(".mat", "_Main.png");
            Require((m.GetTexture("_MainTex") == main) == (unmix == 0f), "wrong main texture with background removal " + unmix);
            Require(System.IO.File.Exists(own) == (unmix > 0f), "wrong set of files with background removal " + unmix);
            Require(m.GetTexture("_AlphaMask") != null && m.GetFloat("_AlphaMaskMode") > 0f, "no fade mask with background removal " + unmix);
        }
        Require(source.GetTexture("_MainTex") == main, "the source material was changed");
    }

    // Both ends of a piece across the tile border can be picked; triangles without UV area never are.
    static void CheckPickAcrossBorder()
    {
        Type type = Find("lilMCR.EdgeFade.EdgeFadeWindow");
        var window = ScriptableObject.CreateInstance(type);
        void Set(string f, object v) => type.GetField(f, All).SetValue(window, v);
        int At(float u, float v) => (int)type.GetMethod("IslandAt", All).Invoke(window, new object[] { new Rect(10, 20, 100, 100), new Vector2(10 + u * 100, 20 + (1 - v) * 100) });
        try
        {
            foreach (float shift in new[] { 0f, 1f, -1f })
            {
                Set("uv", new[] { Vector2.zero }.Concat(Quad(-.25f + shift, .25f, .25f + shift, .75f)).ToArray());
                Set("tris", new[] { 0, 0, 0, 1, 2, 3, 1, 3, 4 });
                Set("island", new[] { 5, 7, 7 });
                Set("st", new Vector4(1, 1, 0, 0));
                Require(At(.1f, .5f) == 7 && At(.9f, .5f) == 7, "one end cannot be picked, tile " + shift);
                Require(At(.5f, .5f) == -1 && At(.1f, .9f) == -1, "a click beside the piece picks something, tile " + shift);
            }
        }
        finally { Object.DestroyImmediate(window); }
    }

    // A script reload keeps the plain arrays of the window but not the pick grid.
    static void CheckMaskWindowReload()
    {
        Type type = Find("LilMCR.MaskGenerator.UvMaskWindow");
        var window = ScriptableObject.CreateInstance(type);
        object Get(string f) => type.GetField(f, All).GetValue(window);
        void Call(string m, params object[] a) => type.GetMethod(m, All).Invoke(window, a);
        try
        {
            var r = Card(NewAsset(new Material(MacaronCore.MainShader), "Mask.mat"));
            type.GetField("source", All).SetValue(window, r); Call("Load");
            Require(Get("cells") != null && (int)Get("mode") == 1, "the card was not loaded");
            Call("OnDisable");
            type.GetField("cells", All).SetValue(window, null);
            foreach (string f in new[] { "broadTriangles", "islandMembers" }) { object list = Get(f); list.GetType().GetMethod("Clear").Invoke(list, null); }
            Call("OnEnable");
            Call("PaintAt", new Vector2(.5f, .5f), .01f);
            Require(((bool[])Get("selected")).All(v => v), "the UV island is not selected");
        }
        finally { Object.DestroyImmediate(window); }
    }

    static readonly Action[] OpenProjectChecks = { CheckDoubledCard, CheckOldMask, CheckCull, CheckHover };

    // These write files, which are deleted again.
    static readonly Action[] FileChecks = { CheckApplyAgain, CheckLostOriginal, CheckUnderWorldShadow };

    static void WithFiles(Action check)
    {
        string generated = MacaronCore.GeneratedDir, parent = System.IO.Path.GetDirectoryName(generated).Replace('\\', '/');
        bool hadGenerated = AssetDatabase.IsValidFolder(generated), hadParent = AssetDatabase.IsValidFolder(parent);
        const string historyKey = "lilMCR.EdgeFade.FileHistory";
        string history = SessionState.GetString(historyKey, "");
        GameObject[] Markers() => Resources.FindObjectsOfTypeAll<GameObject>().Where(g => g.name.StartsWith("lilMCR Edge Fade Revision ")).ToArray();
        GameObject[] markers = Markers();
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        MacaronCore.EnsureFolder(Folder);
        try { check(); }
        finally
        {
            Undo.RevertAllDownToGroup(group);
            SessionState.SetString(historyKey, history);
            foreach (GameObject marker in Markers().Except(markers)) Object.DestroyImmediate(marker);
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.DeleteAsset(generated + "/" + Name);
            if (!hadGenerated) AssetDatabase.DeleteAsset(generated);
            if (!hadParent && parent != "Assets") AssetDatabase.DeleteAsset(parent);
        }
    }

    public static string RunAll()
    {
        var report = new System.Text.StringBuilder();
        int failed = 0;
        foreach (var check in OpenProjectChecks.Concat(FileChecks))
        {
            try { if (FileChecks.Contains(check)) WithFiles(check); else check(); report.AppendLine("EDGEFADE PASS " + check.Method.Name); }
            catch (Exception e) { failed++; report.AppendLine("EDGEFADE FAIL " + check.Method.Name + " | " + e.GetBaseException()); }
        }
        return report + "EDGEFADE RESULT failed=" + failed;
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int passed = 0, failed = 0;
        void Test(string name, Action action)
        {
            MacaronCore.EnsureFolder(Folder);
            try { action(); Debug.Log("EDGEFADE PASS " + name); passed++; }
            catch (Exception e) { Debug.LogError("EDGEFADE FAIL " + name + " | " + e.GetBaseException()); failed++; }
            finally { AssetDatabase.DeleteAsset(Folder); AssetDatabase.DeleteAsset(MacaronCore.GeneratedDir + "/" + Name); }
        }
        Test("card that fills the texture", CheckFullTile);
        Test("piece across the tile border", CheckAcrossBorder);
        Test("pick across the tile border", CheckPickAcrossBorder);
        foreach (var check in OpenProjectChecks) Test(check.Method.Name, check);
        foreach (var check in FileChecks) Test(check.Method.Name, () => WithFiles(check));
        Test("material variant", CheckVariant);
        Test("apply again with preview copies", CheckReuse);
        Test("main texture that is not changed", CheckUnchangedMain);
        Test("mask generator after a reload", CheckMaskWindowReload);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Debug.Log("EDGEFADE RESULT passed=" + passed + " failed=" + failed);
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
