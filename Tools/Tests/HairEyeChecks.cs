// In a disposable lilMCR project, copy this file to Assets/Editor.
// Run Unity -batchmode -nographics -projectPath <copy> -executeMethod HairEyeChecks.Run -logFile <log>
// In an open editor call HairEyeChecks.RunAll(): it leaves no object and no asset behind.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

public static class HairEyeChecks
{
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType(name)).First(t => t != null);

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void CheckOverlay(bool explicitOverlay)
    {
        var builder = Find("Macaron.Hair.HairBuilder");
        var work = builder.GetNestedType("Work", BindingFlags.NonPublic);
        var face = Activator.CreateInstance(work, true);
        var selection = Find("Macaron.Hair.FaceSelection");
        var picks = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(selection));
        var mesh = new Mesh();
        var baseMat = new Material(Shader.Find("Hidden/Macaron/HairFakeShadow")) { renderQueue = 3000 };
        var overlay = new Material(baseMat);
        var area = new Material(baseMat);
        var areaOverlay = new Material(overlay);
        var root = new GameObject("HairOverlayTest");
        var clip = new AnimationClip();
        var ctrl = new AnimatorController();
        var result = Activator.CreateInstance(Find("Macaron.Hair.HairBuildResult"), true);
        try
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up,
                new Vector3(8,0,0), new Vector3(9,0,0), new Vector3(9,1,0) };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[]{0,1,2,3,4,5}, 0);
            mesh.SetTriangles(new[]{0,1,2}, 1);
            for (int slot = explicitOverlay ? 1 : 0; slot >= 0; slot--)
            {
                var pick = Activator.CreateInstance(selection);
                selection.GetField("subMesh").SetValue(pick, slot);
                selection.GetField("triangles").SetValue(pick, new[]{0});
                picks.Add(pick);
            }
            var materials = new List<Material>{baseMat,overlay};
            work.GetField("mesh").SetValue(face, mesh);
            work.GetField("materials").SetValue(face, materials);
            Func<Material,Material> convert = m => m == baseMat ? area : areaOverlay;
            var splits = (List<(int orig, int dest, bool full)>)builder.GetMethod("SplitArea", Static)
                .Invoke(null, new object[]{face,picks,2,convert});
            int first = materials.IndexOf(area), last = materials.IndexOf(areaOverlay);
            Require(first >= 0 && last > first, $"area slot {first}, overlay slot {last}");
            Require(mesh.GetTriangles(0).SequenceEqual(new[]{3,4,5}) && mesh.GetIndexCount(1)==0
                && mesh.GetTriangles(first).SequenceEqual(new[]{0,1,2})
                && mesh.GetTriangles(last).SequenceEqual(new[]{0,1,2}), "triangle loss or duplication");

            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = materials.ToArray();
            var hair = root.AddComponent(Find("Macaron.Hair.MacaronSheerHair"));
            hair.GetType().GetField("face").SetValue(hair, renderer);
            EditorCurveBinding Binding(int index) => EditorCurveBinding.PPtrCurve("", typeof(SkinnedMeshRenderer),
                $"m_Materials.Array.data[{index}]");
            AnimationUtility.SetObjectReferenceCurve(clip, Binding(1),
                new[]{new ObjectReferenceKeyframe { time=.5f, value=overlay }});
            ctrl.AddLayer("Test");
            ctrl.layers[0].stateMachine.AddState("Swap").motion = clip;
            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = ctrl;
            Func<(int slot, Material mat),Material> resolve = pair => convert(pair.mat);
            builder.GetMethod("SyncSplitAreaClips", Static).Invoke(null, new object[]{hair,splits,resolve,result});
            var output = animator.runtimeAnimatorController.animationClips.Single();
            var key = AnimationUtility.GetObjectReferenceCurve(output, Binding(last)).Single();
            Require(key.value == areaOverlay && Mathf.Approximately(key.time,.5f), "overlay animation");
            Require(AnimationUtility.GetObjectReferenceCurve(clip, Binding(1)).Single().value == overlay, "source clip modified");
        }
        finally
        {
            Object.DestroyImmediate(root);
            result.GetType().GetMethod("Destroy").Invoke(result, null);
            foreach (var obj in new Object[]{ctrl,clip,mesh,baseMat,overlay,area,areaOverlay})
                if (obj != null) Object.DestroyImmediate(obj);
        }
    }

    static void CheckBoundary(int sides, int expected)
    {
        // A fan has one boundary. 100001 edges close exactly at the traversal limit.
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        try
        {
            var points = new Vector3[sides + 1];
            var tris = new int[sides * 3];
            // Avoid the pathological a^b hash distribution of sequential Int64 edge keys.
            var order = Enumerable.Range(0, sides).ToArray();
            var random = new System.Random(42);
            for (int i=sides-1; i>0; i--)
            {
                int j = random.Next(i+1);
                (order[i],order[j]) = (order[j],order[i]);
            }
            for (int i=0; i<sides; i++)
            {
                float angle = i * (2 * Mathf.PI / sides);
                points[order[i]] = new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0);
                tris[3*i] = order[i];
                tris[3*i+1] = order[(i+1) % sides];
                tris[3*i+2] = sides;
            }
            mesh.vertices = points;
            mesh.triangles = tris;
            var ids = new[]{tris};
            var loops = (IList)Find("lilMCR.EyeAOCap.EyeCapBuilder").GetMethod("BoundaryLoops", Static)
                .Invoke(null, new object[]{mesh,ids,ids,points.Length,points,0});
            Require(loops.Count == expected, $"expected {expected} closed loops, got {loops.Count}");
            if (expected == 1)
                Require(((int[])loops[0].GetType().GetField("vertices").GetValue(loops[0])).Length == sides, "truncated");
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    // A script reload restores the plain fields of the UV window but not its holes: they must be loaded again.
    static void CheckHoleWindowReload()
    {
        var window = ScriptableObject.CreateInstance(Find("lilMCR.EyeAOCap.EyeCapUvWindow"));
        var mesh = new Mesh();
        try
        {
            const BindingFlags field = BindingFlags.Instance | BindingFlags.NonPublic;
            var loaded = window.GetType().GetField("loadedMesh", field);
            loaded.SetValue(window, mesh);
            window.GetType().GetField("tris", field).SetValue(window, new int[3]);
            window.GetType().GetMethod("OnDisable", field).Invoke(window, null);
            window.GetType().GetMethod("OnEnable", field).Invoke(window, null);
            Require(loaded.GetValue(window) as Mesh == null, "the window keeps an empty hole list after a reload");
            Require(((EditorWindow)window).wantsMouseMove, "the hole under the cursor is never highlighted");
        }
        finally { Object.DestroyImmediate(window); Object.DestroyImmediate(mesh); }
    }

    static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(o);

    // The same face twice: in meters, and in 1/100 of it below an armature scaled by 100 (Blender's default FBX export).
    static void CheckLid(float armatureScale, bool eyeBones)
    {
        const float step = .005f;
        const int nx = 25, ny = 13;
        string what = $"armature scale {armatureScale}, eye bones {eyeBones}: ";
        var avatar = new GameObject("Avatar"); avatar.AddComponent<Animator>();
        Mesh mesh = null; object result = null;
        try
        {
            Transform Child(string name, Transform parent, Vector3 world)
            {
                var t = new GameObject(name).transform; t.SetParent(parent, false); t.position = world; return t;
            }
            Vector3 at = new Vector3(.3f, 1.5f, .1f);
            var armature = Child("Armature", avatar.transform, Vector3.zero); armature.localScale = Vector3.one * armatureScale;
            var head = Child("Head", armature, at);
            Transform left = Child("EyeL", head, at + Vector3.left * .03f), right = Child("EyeR", head, at + Vector3.right * .03f);
            var body = Child("Body", avatar.transform, at); body.localScale = Vector3.one * armatureScale;

            // A sheet of 12 x 6 cm with two openings of 3 x 2 cm.
            var verts = new Vector3[nx * ny]; var tris = new List<int>();
            for (int i = 0; i < verts.Length; i++) verts[i] = new Vector3((i % nx - nx / 2) * step, (i / nx - ny / 2) * step, 0f) / armatureScale;
            for (int y = 0; y < ny - 1; y++) for (int x = 0; x < nx - 1; x++)
            {
                float cx = Mathf.Abs((x + .5f - nx / 2) * step), cy = Mathf.Abs((y + .5f - ny / 2) * step);
                if (cx > .015f && cx < .045f && cy < .01f) continue;
                int i = y * nx + x;
                tris.AddRange(new[] { i, i + 1, i + nx, i + 1, i + nx + 1, i + nx });
            }
            mesh = new Mesh { name = "Face", vertices = verts, triangles = tris.ToArray(), normals = verts.Select(v => Vector3.forward).ToArray() };
            mesh.bindposes = new[] { head.worldToLocalMatrix * body.localToWorldMatrix };
            mesh.boneWeights = verts.Select(v => new BoneWeight { weight0 = 1f }).ToArray();
            var face = body.gameObject.AddComponent<SkinnedMeshRenderer>();
            face.sharedMesh = mesh; face.bones = new[] { head }; face.rootBone = head;

            var settings = avatar.AddComponent(Find("lilMCR.EyeAOCap.MacaronEyeAOCap"));
            settings.GetType().GetField("domeHeight").SetValue(settings, .004f);
            var builder = Find("lilMCR.EyeAOCap.EyeCapBuilder");
            object analysis = builder.GetMethod("Analyze", Static).Invoke(null, new object[] { face, settings, eyeBones ? left : null, eyeBones ? right : null, head });
            Require(Field<object>(analysis, "left") != null && Field<object>(analysis, "right") != null, what + "the openings are not found");
            result = builder.GetMethod("Build", Static).Invoke(null, new[] { face, settings, analysis });
            var cap = Field<Mesh>(result, "cap");
            Require(cap != null && Field<int>(result, "lidCount") == 2, what + "no two lids");
            var world = cap.vertices.Select(v => body.TransformPoint(v) - at).ToArray();
            float front = world.Max(v => v.z);
            Require(Mathf.Abs(front - .004f) < 1e-4f, what + $"the lid stands out by {front * 1000f:F2} mm instead of 4");
            var t = cap.triangles; float area = 0f;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector2 a = world[t[i]], b = world[t[i + 1]], c = world[t[i + 2]];
                area += Mathf.Abs((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x)) * .5f;
            }
            Require(Mathf.Abs(area - 2f * .03f * .02f) < 1e-5f, what + $"the lids cover {area * 1e4f:F2} cm2 instead of 12");
        }
        finally
        {
            if (result != null) result.GetType().GetMethod("Destroy").Invoke(result, null);
            Object.DestroyImmediate(avatar); if (mesh != null) Object.DestroyImmediate(mesh);
        }
    }

    // Face and lid in one mesh: nothing of the face may change, also with loose vertices that hang on no bone.
    static void CheckFaceWithLid()
    {
        Mesh face = null, lid = null, both = null;
        try
        {
            Mesh Part(int subs)
            {
                var m = new Mesh { vertices = Enumerable.Range(0, 6).Select(i => new Vector3(i % 2, i / 2, 0f)).ToArray(), subMeshCount = subs };
                for (int s = 0; s < subs; s++) m.SetTriangles(new[] { s, s + 1, s + 2 }, s);
                m.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
                m.boneWeights = Enumerable.Range(0, 6).Select(i => i == 5 ? new BoneWeight() : new BoneWeight { boneIndex0 = 1, weight0 = .75f, boneIndex1 = 0, weight1 = .25f }).ToArray();
                return m;
            }
            face = Part(3); lid = Part(1);
            face.SetUVs(0, Enumerable.Range(0, 6).Select(i => new Vector2(i, .1f * i)).ToList());
            face.SetUVs(1, Enumerable.Range(0, 6).Select(i => new Vector3(i, 1f, .3f * i)).ToList());
            face.SetUVs(2, Enumerable.Range(0, 6).Select(i => new Vector4(i, 1f, 2f, .7f * i)).ToList());
            face.colors32 = Enumerable.Range(0, 6).Select(i => new Color32((byte)(i * 40), 7, 200, 13)).ToArray();
            both = (Mesh)Find("lilMCR.EyeAOCap.EyeCapBuilder").GetMethod("CombineWithFace", Static).Invoke(null, new object[] { face, lid, 2 });

            foreach (var a in new[] { VertexAttribute.TexCoord0, VertexAttribute.TexCoord1, VertexAttribute.TexCoord2, VertexAttribute.Color })
                Require(both.GetVertexAttributeDimension(a) == face.GetVertexAttributeDimension(a) && both.GetVertexAttributeFormat(a) == face.GetVertexAttributeFormat(a),
                    $"{a} takes {both.GetVertexAttributeDimension(a)} x {both.GetVertexAttributeFormat(a)}");
            for (int ch = 0; ch < 3; ch++)
            {
                List<Vector4> before = new List<Vector4>(), after = new List<Vector4>();
                face.GetUVs(ch, before); both.GetUVs(ch, after);
                Require(after.Count == 12 && after.Take(6).SequenceEqual(before), "UV " + ch + " changed");
            }
            Require(both.colors32.Take(6).SequenceEqual(face.colors32), "vertex colors changed");
            BoneWeight[] weights = both.boneWeights;
            Require(weights.Length == 12 && weights.Take(6).SequenceEqual(face.boneWeights) && weights.Skip(6).SequenceEqual(lid.boneWeights), "bone weights changed");
            Require(both.subMeshCount == 4 && both.GetIndexCount(0) == 3 && both.GetIndexCount(1) == 3, "the face lost triangles");
            Require(both.GetIndexCount(2) == 0, "a part without a material slot becomes visible");
            Require(both.GetTriangles(3).SequenceEqual(new[] { 6, 7, 8 }), "the lid is not the last sub mesh");
        }
        finally { foreach (var m in new[] { face, lid, both }) if (m != null) Object.DestroyImmediate(m); }
    }

    // Two faces with a lid share one parameter. Automatic values would make Modular Avatar treat the toggles as alternatives.
    static void CheckLidToggles()
    {
        var bridge = Find("lilMCR.EyeAOCap.EyeCapPlugin").GetNestedType("EyeCapMaBridge", BindingFlags.NonPublic);
        if (!(bool)bridge.GetProperty("IsAvailable", Static).GetValue(null)) { Debug.Log("GEOMETRY SKIP Modular Avatar is not installed"); return; }
        var avatar = new GameObject("Avatar");
        try
        {
            foreach (string name in new[] { "Lid A", "Lid B" })
            {
                var lid = new GameObject(name); lid.transform.SetParent(avatar.transform);
                if (!(bool)bridge.GetMethod("CreateMenuToggle", Static).Invoke(null, new object[] { avatar, lid, name, "Macaron/EyeAOGuard", true })) return;
            }
            var items = avatar.GetComponentsInChildren(Find("nadena.dev.modular_avatar.core.ModularAvatarMenuItem"), true).Where(i => i.name != "lilMCR_Menu").ToArray();
            Require(items.Length == 2 && items.All(i => i.transform.parent.name == "lilMCR_Menu"), items.Length + " menu items in the lilMCR menu");
            foreach (var item in items)
            {
                var automatic = item.GetType().GetField("automaticValue");
                Require(automatic == null || !(bool)automatic.GetValue(item), "a toggle gets a value of its own");
                Require(Field<float>(Field<object>(item, "Control"), "value") == 1f, "a toggle does not write 1");
            }
        }
        finally { Object.DestroyImmediate(avatar); }
    }

    // The hair helper shaders share the Skin Press code but have none of its tessellation properties. An error in a keyword
    // variant only shows when that variant is compiled.
    static void CheckHairSkinPressVariants()
    {
        foreach (string name in new[] { "Hidden/Macaron/HairDepth", "Hidden/Macaron/HairFakeShadow" })
        {
            var sub = ShaderUtil.GetShaderData(Shader.Find(name)).GetSubshader(0);
            for (int i = 0; i < sub.PassCount; i++)
                foreach (var stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                    foreach (var keywords in new[] { new[] { "_MCR_INDENT_ON" }, new[] { "_MCR_INDENT_ON", "STEREO_INSTANCING_ON", "INSTANCING_ON" }, new string[0] })
                    {
                        var v = sub.GetPass(i).CompileVariant(stage, keywords, ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                        Require(v.Success, $"{name} {stage} {string.Join(" ", keywords)}: " + string.Join("; ", v.Messages.Select(m => m.message)));
                    }
        }
    }

    // A Sheer Hair object copied to another avatar still points at the face and hair of the first one.
    static void CheckForeignRenderers()
    {
        var made = new List<Object>();
        GameObject Avatar(string name, out Renderer face, out Renderer hair)
        {
            var root = new GameObject(name); root.AddComponent<Animator>(); made.Add(root);
            Renderer Part(string part)
            {
                var g = new GameObject(part); g.transform.SetParent(root.transform, false);
                var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } }; made.Add(mesh);
                var m = new Material(Shader.Find("lilToon")); made.Add(m);
                var r = g.AddComponent<SkinnedMeshRenderer>(); r.sharedMesh = mesh; r.sharedMaterials = new[] { m }; return r;
            }
            face = Part("Face"); hair = Part("Hair"); return root;
        }
        try
        {
            Avatar("HairA", out var faceA, out var hairA); var b = Avatar("HairB", out var faceB, out var hairB);
            // The component may sit in a hair prefab that has an Animator of its own.
            var prefab = new GameObject("HairPrefab"); prefab.AddComponent<Animator>(); prefab.transform.SetParent(b.transform, false);
            var s = prefab.AddComponent(Find("Macaron.Hair.MacaronSheerHair")); var type = s.GetType();
            var targetType = Find("Macaron.Hair.HairTarget"); var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(targetType));
            var target = Activator.CreateInstance(targetType); targetType.GetField("slots").SetValue(target, -1); list.Add(target);
            type.GetField("hair").SetValue(s, list); type.GetField("sheerBangs").SetValue(s, false); type.GetField("castShadow").SetValue(s, true); type.GetField("receiverSlots").SetValue(s, 1);
            string Problem(Renderer face, Renderer hair)
            {
                type.GetField("face").SetValue(s, face); targetType.GetField("renderer").SetValue(target, hair);
                return (string)Find("Macaron.Hair.HairBuildValidation").GetMethod("Problem", Static).Invoke(null, new object[] { s });
            }
            Require(Problem(faceB, hairB) == null, "own renderers are refused: " + Problem(faceB, hairB));
            Require(Problem(faceA, hairB) != null, "the face of another avatar is accepted");
            Require(Problem(faceB, hairA) != null, "the hair of another avatar is accepted");
            Problem(faceA, hairA);
            var used = (IEnumerable)Find("Macaron.Hair.HairInput").GetMethod("Renderers", Static).Invoke(null, new object[] { s });
            Require(!used.Cast<object>().Any(), "renderers of another avatar take part in the build");
        }
        finally { foreach (var o in made) if (o != null) Object.DestroyImmediate(o); }
    }

    // Unity does not draw a sub mesh without a material slot. New sub meshes come after it, so it gets a slot: it must be empty then.
    static void CheckHiddenHairPart()
    {
        var builder = Find("Macaron.Hair.HairBuilder");
        var made = new List<Object>();
        var result = Activator.CreateInstance(Find("Macaron.Hair.HairBuildResult"), true);
        var works = (IDictionary)builder.GetField("works", Static).GetValue(null);
        try
        {
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, subMeshCount = 3 }; made.Add(mesh);
            for (int i = 0; i < 3; i++) mesh.SetTriangles(new[] { 0, 1, 2 }, i);
            var hair = new Material(Shader.Find("lilToon")); made.Add(hair);
            var shadow = new Material(Shader.Find("Hidden/Macaron/HairFakeShadow")); made.Add(shadow);
            var r = new GameObject("HairPartTest").AddComponent<SkinnedMeshRenderer>(); made.Add(r.gameObject);
            foreach (bool drop in new[] { false, true })
            {
                works.Clear();
                var state = Activator.CreateInstance(Find("Macaron.Hair.RendererState"), mesh, new[] { hair, shadow });
                var work = builder.GetMethod("Begin", Static).Invoke(null, new object[] { r, state, result, drop, true, false });
                var built = Field<Mesh>(work, "mesh"); var slots = Field<List<Material>>(work, "materials");
                Require(built.subMeshCount == 3 && slots.Count == 3 && slots[0] == hair && built.GetIndexCount(0) == 3, "a drawn part changed");
                Require(built.GetIndexCount(2) == 0, "a part without a material slot becomes visible");
                Require(built.GetIndexCount(1) == (drop ? 0 : 3) && slots[1] == (drop ? null : shadow), "the FakeShadow part, replaced " + drop);
            }
            Require(mesh.GetIndexCount(2) == 3, "source mesh modified");
        }
        finally
        {
            works.Clear();
            result.GetType().GetMethod("Destroy").Invoke(result, null);
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
        }
    }

    // Three squares in one slot: something to remove, the eyes, the skin. The first two have the same UVs, like the halves of a face.
    static Mesh Squares(Vector3 move, bool dropVertices, params int[] kept)
    {
        var points = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>(); var cut = new List<Vector3>();
        for (int square = 0; square < 3; square++)
        {
            bool keep = kept.Contains(square);
            if (!keep && dropVertices) continue;
            if (keep) tris.AddRange(new[] { 0, 1, 2, 1, 3, 2 }.Select(i => i + points.Count));
            for (int i = 0; i < 4; i++)
            {
                points.Add(new Vector3(square * 3 + i % 2, i / 2, 0f) + move);
                uvs.Add(new Vector2(i % 2, i / 2 + (square == 2 ? 5 : 0)));
                cut.Add(square == 0 ? Vector3.back : Vector3.zero);
            }
        }
        var mesh = new Mesh { name = "Face", vertices = points.ToArray(), uv = uvs.ToArray(), triangles = tris.ToArray() };
        mesh.RecalculateNormals(); mesh.RecalculateTangents();
        mesh.AddBlendShapeFrame("Cut", 100f, cut.ToArray(), null, null);
        return mesh;
    }

    // Sheer Hair with the second square selected.
    static Component HairOnSquares(List<Object> made, out SkinnedMeshRenderer face, out FieldInfo triangleCount, out object area)
    {
        var root = new GameObject("HairRemovedFaces"); root.AddComponent<Animator>(); made.Add(root);
        SkinnedMeshRenderer Part(string name, Mesh mesh)
        {
            var g = new GameObject(name); g.transform.SetParent(root.transform, false); made.Add(mesh);
            var m = new Material(Shader.Find("lilToon")) { name = name }; made.Add(m);
            var r = g.AddComponent<SkinnedMeshRenderer>(); r.sharedMesh = mesh; r.sharedMaterials = new[] { m }; return r;
        }
        face = Part("Face", Squares(Vector3.zero, false, 0, 1, 2));
        var strands = Part("Hair", new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } });
        var holder = new GameObject("SheerHair"); holder.transform.SetParent(root.transform, false);
        var s = holder.AddComponent(Find("Macaron.Hair.MacaronSheerHair")); var type = s.GetType();
        type.GetField("face").SetValue(s, face);
        var target = Activator.CreateInstance(Find("Macaron.Hair.HairTarget"));
        target.GetType().GetField("renderer").SetValue(target, strands);
        ((IList)type.GetField("hair").GetValue(s)).Add(target);
        area = Activator.CreateInstance(Find("Macaron.Hair.FaceSelection"));
        area.GetType().GetField("triangles").SetValue(area, new[] { 2, 3 });
        triangleCount = area.GetType().GetField("triangleCount");
        triangleCount.SetValue(area, 6);
        ((IList)type.GetField("selection").GetValue(s)).Add(area);
        return s;
    }

    // The corners of the area the hair is see-through over, once for each of the three levels.
    static bool ShowsEyes(Mesh mesh, Material[] materials, Vector3 move)
    {
        var points = mesh.vertices;
        var eyes = new[] { 0, 1, 2, 1, 3, 2 }.Select(i => new Vector3(3 + i % 2, i / 2, 0f) + move).ToArray();
        var masks = Enumerable.Range(0, mesh.subMeshCount).Where(i => i < materials.Length && materials[i] != null && materials[i].shader.name == "Hidden/Macaron/HairMask").ToArray();
        return masks.Length == 3 && masks.All(i => mesh.GetTriangles(i).Select(v => points[v]).SequenceEqual(eyes));
    }

    // Other tools remove faces from the slot of the eyes before Sheer Hair runs: the numbers of the selected triangles change.
    static void CheckRemovedFaces()
    {
        var made = new List<Object>();
        try
        {
            var s = HairOnSquares(made, out var face, out var triangleCount, out var area);
            var inputs = Find("Macaron.Hair.HairInput").GetMethod("FromRenderers", Static);
            void Build(string what, Mesh left, Mesh before, int count, Action<string, object> check)
            {
                if (left != face.sharedMesh) made.Add(left);
                triangleCount.SetValue(area, count);
                var input = (IDictionary)inputs.Invoke(null, new object[] { s });
                object state = input[face];
                state.GetType().GetField("mesh").SetValue(state, left);
                state.GetType().GetField("before").SetValue(state, before);
                object result = Find("Macaron.Hair.HairBuilder").GetMethod("Build", Static).Invoke(null, new object[] { s, input, true });
                try { check(what + ": ", result); }
                finally { result.GetType().GetMethod("Destroy").Invoke(result, null); }
            }
            Action<string, object> Eyes(Vector3 move) => (what, result) =>
            {
                Require(Field<string>(result, "error") == null, what + Field<string>(result, "error"));
                object output = Field<IDictionary>(result, "outputs")[face];
                Require(ShowsEyes(Field<Mesh>(output, "mesh"), Field<Material[]>(output, "materials"), move), what + "the area is not the eyes");
            };
            void Refused(string what, object result) => Require(Field<string>(result, "error") != null, what + "accepted");
            void NoArea(string what, object result)
            {
                Require(Field<string>(result, "error") == null, what + Field<string>(result, "error"));
                Require(Field<IDictionary>(result, "outputs").Count == 0 && Field<List<string>>(result, "warnings").Count == 1, what + "no word about it");
            }
            Mesh whole = face.sharedMesh; Vector3 none = Vector3.zero, up = Vector3.up * .3f;
            Build("nothing removed", whole, whole, 6, Eyes(none));
            foreach (int count in new[] { 6, 0 })   // 0: a selection without the size of its slot
            {
                Build("build " + count, Squares(none, true, 1, 2), whole, count, Eyes(none));
                Build("preview " + count, Squares(none, false, 1, 2), whole, count, Eyes(none));
            }
            Build("preview of a moved face", Squares(up, false, 1, 2), whole, 6, Eyes(up));
            Build("the eyes removed", Squares(none, true, 0, 2), whole, 6, NoArea);
            var empty = Squares(none, true, 0); empty.triangles = new int[3];
            Build("the slot removed", empty, whole, 6, NoArea);
            Build("another face", Squares(up, true, 1, 2), whole, 6, Refused);
            Build("selected on another face", Squares(none, true, 1, 2), whole, 5, Refused);
            Build("unknown before", Squares(none, true, 1, 2), null, 6, Refused);
            Require(Field<int[]>(area, "triangles").SequenceEqual(new[] { 2, 3 }), "the selection of the component changed");
        }
        finally { foreach (var o in made) if (o != null) Object.DestroyImmediate(o); }
    }

    // The same through a whole build: a Shape Changer deletes the first square.
    static void CheckFacesRemovedByModularAvatar()
    {
        Type Optional(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null);
        Type changer = Optional("nadena.dev.modular_avatar.core.ModularAvatarShapeChanger"), descriptor = Optional("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor");
        if (changer == null || descriptor == null) { Debug.Log("GEOMETRY SKIP Modular Avatar or the VRChat SDK is not installed"); return; }
        var processor = Find("nadena.dev.ndmf.AvatarProcessor");
        var made = new List<Object>();
        try
        {
            var s = HairOnSquares(made, out var face, out _, out _);
            var root = face.transform.root.gameObject; root.AddComponent(descriptor);
            var cutter = new GameObject("Cutter"); cutter.transform.SetParent(root.transform, false);
            var changes = cutter.AddComponent(changer);
            var shape = Activator.CreateInstance(Find("nadena.dev.modular_avatar.core.ChangedShape"));
            void Set(string name, object value) => shape.GetType().GetField(name).SetValue(shape, value);
            var reference = Activator.CreateInstance(Find("nadena.dev.modular_avatar.core.AvatarObjectReference"));
            reference.GetType().GetMethod("Set").Invoke(reference, new object[] { face.gameObject });
            Set("Object", reference); Set("ShapeName", "Cut");
            Set("ChangeType", Enum.Parse(Find("nadena.dev.modular_avatar.core.ShapeChangeType"), "Delete"));
            ((IList)changer.GetProperty("Shapes").GetValue(changes)).Add(shape);

            processor.GetMethod("ProcessAvatar", new[] { typeof(GameObject) }).Invoke(null, new object[] { root });

            Require(s == null, "Sheer Hair was refused");
            Require(face.sharedMesh.vertices.All(p => p.x > 2f), "Modular Avatar removed nothing");
            Require(ShowsEyes(face.sharedMesh, face.sharedMaterials, Vector3.zero), "the area is not the eyes");
        }
        finally
        {
            // The build may have stored the materials of the test among its assets.
            processor.GetMethod("CleanTemporaryAssets", Type.EmptyTypes).Invoke(null, null);
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
        }
    }

    // Follow fade: the alpha of a transparent brow limits the sheer area, a transparent highlight over the selected eye does not,
    // and a component without the setting is built as before.
    static void CheckFollowFade()
    {
        var made = new List<Object>();
        try
        {
            var root = new GameObject("HairFollowFade"); root.AddComponent<Animator>(); made.Add(root);
            Material Mat(string shader, string name) { var m = new Material(Shader.Find(shader)) { name = name }; made.Add(m); return m; }
            SkinnedMeshRenderer Part(string name, Mesh part, params Material[] materials)
            {
                var g = new GameObject(name); g.transform.SetParent(root.transform, false); made.Add(part);
                var r = g.AddComponent<SkinnedMeshRenderer>(); r.sharedMesh = part; r.sharedMaterials = materials; return r;
            }
            var points = new List<Vector3>();
            int[] Quad(float x, float y, float w, float h, float z)
            {
                int first = points.Count;
                for (int i = 0; i < 4; i++) points.Add(new Vector3(x + w * (i % 2), y + h * (i / 2), z));
                return new[] { 0, 1, 2, 1, 3, 2 }.Select(i => i + first).ToArray();
            }
            // Skin with the brow over it, and an eye with its highlight. The unselected eye behind the skin must not count.
            var skin = Quad(0, 1, 4, 4, 0); var eye = Quad(0, -2, 2, 2, 0); var hidden = Quad(0, 1, 4, 4, -1);
            var highlight = Quad(.5f, -1.5f, .5f, .5f, .1f); var brow = Quad(1, 2, 2, 1, .1f);
            var mesh = new Mesh { vertices = points.ToArray(), uv = points.Select(p => (Vector2)p).ToArray(), subMeshCount = 3 };
            mesh.SetTriangles(skin, 0); mesh.SetTriangles(eye.Concat(hidden).ToArray(), 1); mesh.SetTriangles(highlight.Concat(brow).ToArray(), 2);
            mesh.RecalculateNormals(); mesh.RecalculateTangents();
            var brows = Mat("Hidden/lilToonTransparent", "Brow"); brows.SetFloat("_Cutoff", .25f); brows.SetColor("_Color", new Color(1f, 1f, 1f, .5f)); brows.SetFloat("_AlphaMaskMode", 2f); brows.SetTextureScale("_MainTex", new Vector2(2f, 3f));
            var face = Part("Face", mesh, Mat("lilToon", "Skin"), Mat("lilToon", "Eye"), brows);
            var strands = Part("Hair", new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } }, Mat("lilToon", "Hair"));
            var holder = new GameObject("SheerHair"); holder.transform.SetParent(root.transform, false);
            var s = holder.AddComponent(Find("Macaron.Hair.MacaronSheerHair")); var type = s.GetType();
            Require((bool)type.GetField("followFade").GetValue(s), "a new component does not follow the fade");
            type.GetField("face").SetValue(s, face);
            var target = Activator.CreateInstance(Find("Macaron.Hair.HairTarget"));
            target.GetType().GetField("renderer").SetValue(target, strands);
            ((IList)type.GetField("hair").GetValue(s)).Add(target);
            foreach (int slot in new[] { 1, 2 })
            {
                var area = Activator.CreateInstance(Find("Macaron.Hair.FaceSelection"));
                area.GetType().GetField("subMesh").SetValue(area, slot);
                area.GetType().GetField("triangles").SetValue(area, new[] { 0, 1, 2, 3 });
                ((IList)type.GetField("selection").GetValue(s)).Add(area);
            }
            foreach (bool follow in new[] { false, true })
                foreach (bool side in new[] { false, true })
                {
                    type.GetField("followFade").SetValue(s, follow); type.GetField("angleFade").SetValue(s, side);
                    string what = $"follow {follow}, side fade {side}: ";
                    var input = Find("Macaron.Hair.HairInput").GetMethod("FromRenderers", Static).Invoke(null, new object[] { s });
                    object result = Find("Macaron.Hair.HairBuilder").GetMethod("Build", Static).Invoke(null, new object[] { s, input, true });
                    try
                    {
                        Require(Field<string>(result, "error") == null, what + Field<string>(result, "error"));
                        object output = Field<IDictionary>(result, "outputs")[face];
                        var built = Field<Mesh>(output, "mesh"); var materials = Field<Material[]>(output, "materials");
                        var masks = Enumerable.Range(0, built.subMeshCount).Where(i => materials[i] && materials[i].shader.name == "Hidden/Macaron/HairMask").ToLookup(i => materials[i].IsKeywordEnabled("_MH_ALPHA_ON"));
                        int[] whole = eye.Concat(hidden).Concat(highlight).Concat(follow ? new int[0] : brow).ToArray();
                        Require(masks[false].Count() == (side ? 3 : 1) && masks[false].All(i => built.GetTriangles(i).SequenceEqual(whole)), what + "whole triangles");
                        Require(masks[true].Count() == (follow ? 3 : 0) && masks[true].All(i => built.GetTriangles(i).SequenceEqual(brow)), what + "fading triangles");
                        Require(masks[true].Select(i => materials[i].GetFloat("_MHLevel")).SequenceEqual(follow ? new[] { 1f, 2f, 3f } : new float[0]), what + "levels");
                        foreach (int i in masks[true])
                            Require(materials[i].GetFloat("_MHCutoff") == .25f && materials[i].GetFloat("_MHAlphaMaskMode") == 2f && materials[i].GetFloat("_MHCutout") == 0f
                                && Mathf.Abs(materials[i].GetFloat("_MHFull") - .5f) < .01f
                                && materials[i].GetTextureScale("_MainTex") == new Vector2(2f, 3f), what + "alpha of the brow");
                        int sheer = Field<Material[]>(Field<IDictionary>(result, "outputs")[strands], "materials").Count(m => m.name.Contains("Hair Sheer ") && !m.name.Contains("Depth"));
                        Require(sheer == (follow || side ? 3 : 1), what + sheer + " sheer copies of the hair");
                    }
                    finally { result.GetType().GetMethod("Destroy").Invoke(result, null); }
                }
        }
        finally { foreach (var o in made) if (o != null) Object.DestroyImmediate(o); }
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch project only");
        EditorApplication.Exit(RunAll().EndsWith("failed=0") ? 0 : 1);
    }

    public static string RunAll()
    {
        int passed=0, failed=0;
        void Test(string name, Action action)
        {
            try { action(); Debug.Log("GEOMETRY PASS " + name); passed++; }
            catch (Exception ex) { Debug.LogError("GEOMETRY FAIL " + name + " " + ex.GetBaseException()); failed++; }
        }
        Test("automatic overlay", () => CheckOverlay(false));
        Test("explicit overlay", () => CheckOverlay(true));
        Test("closed eye", () => CheckBoundary(12,1));
        Test("closed at limit", () => CheckBoundary(100001,1));
        Test("open at limit", () => CheckBoundary(100002,0));
        Test("eye hole window after a reload", CheckHoleWindowReload);
        foreach (float scale in new[] { 1f, 100f }) foreach (bool bones in new[] { true, false })
            Test($"eye lids, armature scale {scale}, eye bones {bones}", () => CheckLid(scale, bones));
        Test("face and lid in one mesh", CheckFaceWithLid);
        Test("lid toggles of two faces", CheckLidToggles);
        Test("hair shaders with Skin Press", CheckHairSkinPressVariants);
        Test("hair of another avatar", CheckForeignRenderers);
        Test("hair part without a material slot", CheckHiddenHairPart);
        Test("hair area after faces were removed", CheckRemovedFaces);
        Test("hair follows the fade of the brows", CheckFollowFade);
        Test("hair area after Modular Avatar removed faces", CheckFacesRemovedByModularAvatar);
        string result = $"GEOMETRY RESULT passed={passed} failed={failed}";
        Debug.Log(result);
        return result;
    }
}
