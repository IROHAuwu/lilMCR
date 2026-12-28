// In a disposable project, copy this file next to NeckMesh.cs (same editor assembly).
// Run Unity -batchmode -nographics -projectPath <copy> -executeMethod NeckMeshChecks.Run -logFile <log>
using System;
using UnityEditor;
using UnityEngine;
using liltoon_MCR;
using liltoon_MCR.NeckSeam;
using Object = UnityEngine.Object;

public static class NeckMeshChecks
{
    // atan2 retains precision near zero where acos of a rounded dot product does not.
    static float Degrees(Vector3 a, Vector3 b) =>
        Mathf.Atan2(Vector3.Cross(a, b).magnitude, Vector3.Dot(a, b)) * Mathf.Rad2Deg;

    static void Require(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
    }

    static void Near(Vector3 actual, Vector3 expected, string label)
    {
        Require((actual - expected).sqrMagnitude < 1e-10f, $"{label}: {actual:F6} vs {expected:F6}");
    }

    static void Check(Vector3 scale, Quaternion rotation, bool hasTangents, bool zeroTangent, bool singular, bool shapes)
    {
        var root = new GameObject("NeckMeshCheck");
        var source = new Mesh();
        Mesh result = null;
        try
        {
            var before = new GameObject("Old").transform;
            var after = new GameObject("New").transform;
            before.SetParent(root.transform, false);
            after.SetParent(root.transform, false);
            before.localScale = scale;
            before.localRotation = rotation;
            before.localPosition = new Vector3(.25f, -.5f, .75f);
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.bones = new[] { before, after };
            source.vertices = new[] { Vector3.one, Vector3.right, Vector3.up };
            source.triangles = new[] { 0, 1, 2 };
            source.normals = new[] { Vector3.up, Vector3.up, Vector3.up };
            Vector3 oblique = new Vector3(1, 0, 1).normalized;
            if (hasTangents) source.tangents = new[] {
                new Vector4(zeroTangent ? 0 : 1, 0, 0, -1), new Vector4(1,0,0,1),
                new Vector4(oblique.x, 0, oblique.z, 1) };
            source.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var bw = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
            source.boneWeights = new[] { bw, bw, bw };
            int shapeCount = shapes ? 2 : 0;
            for (int h = 0; h < shapeCount; h++)
            for (int f = 1; f <= 2; f++)
            {
                float a = (h == 0 ? 1 : -1) * f * .5f;
                var dp = new Vector3(.2f, -.1f, .4f) * a;
                var dn = new Vector3(.3f, -.1f, .2f) * a;
                var dt = new Vector3(.1f, .3f, .1f) * a;
                var turned = Quaternion.AngleAxis(a * 35, Vector3.up) * oblique;
                source.AddBlendShapeFrame("Shape" + h, f * 50, new[] { dp, dp, dp },
                    new[] { dn, dn, Vector3.zero }, hasTangents ? new[] { dt, dt, turned - oblique } : null);
            }
            renderer.sharedMesh = source;
            var goal = new NeckBones { Bones = new[] { after }, Weights = new[] { 1f } };
            var part = new NeckPart { WeightGoal = new[] { goal, null, goal }, WeightAmount = new[] { 1f, 0f, 1f }, WeightCount = 2 };
            var built = NeckMesh.Build(renderer, new[] { part });
            result = built.Mesh;
            Require(result != source && built.Weighted == 2 && built.Rebased == (singular ? 0 : 2), "weight transfer");
            Require(result.blendShapeCount == shapeCount && result.tangents.Length == (hasTangents ? 3 : 0), "mesh channels");
            if (!shapes)
            {
                Near(result.tangents[2], (rotation * Vector3.Scale(scale, oblique)).normalized, "base tangent");
                Require(result.tangents[0].w == -1, "base handedness");
                return;
            }
            var p = source.vertices; var n = source.normals; var t = source.tangents;
            var rp = result.vertices; var rn = result.normals; var rt = result.tangents;
            var dp0 = new Vector3[3]; var dn0 = new Vector3[3]; var dt0 = new Vector3[3];
            var dp1 = new Vector3[3]; var dn1 = new Vector3[3]; var dt1 = new Vector3[3];
            float maxError = 0;
            for (int h = 0; h < shapeCount; h++)
            {
                Require(result.GetBlendShapeName(h) == "Shape" + h && result.GetBlendShapeFrameCount(h) == 2, "shape");
                for (int f = 0; f < 2; f++)
                {
                    Require(result.GetBlendShapeFrameWeight(h, f) == (f + 1) * 50, "weight");
                    source.GetBlendShapeFrameVertices(h, f, dp0, dn0, dt0);
                    result.GetBlendShapeFrameVertices(h, f, dp1, dn1, dt1);
                    if (hasTangents)
                        Near(dt0[0], new Vector3(.1f,.3f,.1f) * ((h == 0 ? 1 : -1) * (f+1) * .5f), "source delta");
                    for (int v = 0; v < 3; v++)
                    {
                        bool changed = v != 1 && !singular;
                        Vector3 Direction(Vector3 d) => changed ? rotation * Vector3.Scale(scale, d) : d;
                        Vector3 Normal(Vector3 d) => changed ? rotation * new Vector3(d.x/scale.x, d.y/scale.y, d.z/scale.z) : d;
                        Near(rp[v], Direction(p[v]) + (changed ? before.localPosition : Vector3.zero), "position");
                        Near(dp1[v], Direction(dp0[v]), "position delta");
                        Near(rn[v], Normal(n[v]).normalized, "normal");
                        Near(dn1[v], Normal(dn0[v]) / Normal(n[v]).magnitude, "normal delta");
                        if (!hasTangents) continue;
                        bool mirror = changed && scale.x * scale.y * scale.z < 0f;
                        Require(rt[v].w == (mirror ? -t[v].w : t[v].w), "handedness");
                        if (((Vector3)t[v]).sqrMagnitude > 0)
                        {
                            Vector3 bitangent = Direction(Vector3.Cross(n[v], t[v]) * t[v].w);
                            Vector3 reconstructed = Vector3.Cross(rn[v], rt[v]) * rt[v].w;
                            Require(Vector3.Dot(bitangent, reconstructed) > 0f, "bitangent orientation");
                        }
                        Near(rt[v], Direction(t[v]).normalized, "tangent");
                        foreach (float weight in new[] { .35f, 1f })
                        {
                            // Compare the combined direction, independently of how Rebase stores its deltas.
                            var expected = Direction((Vector3)t[v] + weight * dt0[v]);
                            var actual = (Vector3)rt[v] + weight * dt1[v];
                            float error = Vector3.Distance(actual.normalized, expected.normalized);
                            Require(!float.IsNaN(error) && !float.IsInfinity(actual.sqrMagnitude)
                                && !float.IsNaN(actual.sqrMagnitude), "non-finite tangent");
                            maxError = Mathf.Max(error, maxError);
                            if (v == 0 && h == 0 && f == 1 && weight == 1f)
                            {
                                var angle = Degrees(actual, expected);
                                var normalAngle = Degrees(rn[v] + dn1[v], Normal(n[v] + dn0[v]));
                                Debug.Log($"NECK scale={scale} zero={zeroTangent} normal={normalAngle:F4} tangent={angle:F4} positionError={(dp1[v]-Direction(dp0[v])).magnitude:F7}");
                            }
                        }
                    }
                }
            }
            Require(maxError < 1e-5f, $"blended tangent direction error {maxError}");
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(result);
            Object.DestroyImmediate(source);
        }
    }

    // Face Fix, Eye AO Guard and others keep references to the head mesh and must hear about the saved copy.
    static void CheckNotification()
    {
        var root = new GameObject("Avatar");
        var before = new Mesh { vertices = new Vector3[3], triangles = new[] { 0, 1, 2 } };
        var after = Object.Instantiate(before);
        MacaronMeshEditEvent seen = null;
        Action<MacaronMeshEditEvent> listen = e => seen = e;
        MacaronMeshEditEvents.MeshEdited += listen;
        try
        {
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = after;
            NeckOutput.NotifyMeshChanged(renderer, before, after);
            Require(seen != null && seen.SourceMeshChanged && seen.SourceRenderer == renderer
                && seen.PreviousMesh == before && seen.NewMesh == after && seen.EditedSlot == -1, "mesh change not reported");
            for (int v = 0; v < 3; v++) Require(seen.RemapVertex(v) == v, "vertex " + v + " remapped");
        }
        finally
        {
            MacaronMeshEditEvents.MeshEdited -= listen;
            Object.DestroyImmediate(root); Object.DestroyImmediate(before); Object.DestroyImmediate(after);
        }
    }

    // A loose vertex without weights must not cost the whole mesh its weights.
    static void CheckEmptyWeights()
    {
        var root = new GameObject("NeckMeshCheck");
        var source = new Mesh { vertices = new Vector3[4], triangles = new[] { 0, 1, 2, 1, 2, 3 }, bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity } };
        Mesh result = null;
        try
        {
            var a = new GameObject("A").transform; var b = new GameObject("B").transform;
            a.SetParent(root.transform, false); b.SetParent(root.transform, false);
            var one = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
            source.boneWeights = new[] { one, default, one, one };
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.bones = new[] { a, b }; renderer.sharedMesh = source;
            var goal = new NeckBones { Bones = new[] { b }, Weights = new[] { 1f } };
            result = NeckMesh.Build(renderer, new[] { new NeckPart { WeightGoal = new[] { goal, null, null, null }, WeightAmount = new[] { 1f, 0f, 0f, 0f }, WeightCount = 1 } }).Mesh;
            var w = result.boneWeights;
            Require(w.Length == 4 && w[0].boneIndex0 == 1 && w[0].weight0 == 1, "the new weights were refused");
            Require(w[1].weight0 == 0 && w[2].boneIndex0 == 0 && w[2].weight0 == 1 && w[3].weight0 == 1, "other vertices changed");
        }
        finally { Object.DestroyImmediate(root); Object.DestroyImmediate(source); Object.DestroyImmediate(result); }
    }

    // lilToon's Flat and SDF shadow masks hold a shape, not a strength.
    static void CheckShadowMaskTypes()
    {
        var own = new Material(MacaronCore.MainShader); var other = new Material(MacaronCore.MainShader);
        void Shadow(Material m, bool on, int type, float strength) { m.SetFloat("_UseShadow", on ? 1 : 0); m.SetFloat("_ShadowMaskType", type); m.SetFloat("_ShadowStrength", strength); }
        System.Collections.Generic.List<NeckMaterialLayer> Layers(bool halfway = false)
        {
            var field = new NeckField { Positions = new Vector3[3], Origin = new int[3], Distance = new float[3], Limit = 1, Seeds = new NeckSeed[1] };
            var cov = new NeckCoverage { Width = 4, Height = 4, Amount = new float[16], Covered = new bool[16], Field = field };
            cov.Amount[5] = 1; cov.Hits.Add(new NeckCoverage.Hit { Pixel = 5, WA = 1 });
            return NeckMaterial.Build(cov, own, other, halfway, 0f, 64);
        }
        try
        {
            for (int type = 0; type < 3; type++)
            {
                Shadow(own, true, type, .5f); Shadow(other, true, 0, 1f);
                var layers = Layers();
                Require(layers.Count == (type == 0 ? 1 : 0), "own mask type " + type + ": " + layers.Count + " layers");
                NeckMaterial.Dispose(layers);

                // Nothing to take over but the switch: the copied settings must fit the strength mask written with them.
                Shadow(own, false, 0, 1f); Shadow(other, true, type, .5f);
                layers = Layers();
                Require(layers.Count == 1 && layers[0].Copy, "no layer from mask type " + type);
                layers[0].Apply(own, layers[0].Mask);
                Require(own.GetFloat("_UseShadow") == 1 && own.GetFloat("_ShadowMaskType") == 0, "the strength mask is read as mask type " + own.GetFloat("_ShadowMaskType"));
                NeckMaterial.Dispose(layers);
                own.SetTexture("_ShadowStrengthMask", null);
            }
            // The other side keeps its strength of 0.5, so this side comes all the way instead of to the middle.
            Shadow(own, true, 0, 1f); Shadow(other, true, 2, .5f);
            var half = Layers(true);
            Require(half.Count == 1 && Mathf.Abs(half[0].Mask.GetPixelData<Color32>(0)[5].r - 127.5f) < 1f, "halfway to a side that does not move");
            NeckMaterial.Dispose(half);
        }
        finally { Object.DestroyImmediate(own); Object.DestroyImmediate(other); }
    }

    // "Match shadow settings" alone is a change: it has no texture, layer or vertex of its own.
    static void CheckShadowOnly()
    {
        var made = new System.Collections.Generic.List<Object>();
        SkinnedMeshRenderer Side(string name, float from, float to)
        {
            const int N = 6;
            var points = new Vector3[2 * N]; var uvs = new Vector2[2 * N]; var tris = new int[6 * (N - 1)];
            for (int i = 0; i < N; i++)
            {
                points[2 * i] = new Vector3(i * .01f, from, 0); points[2 * i + 1] = new Vector3(i * .01f, to, 0);
                uvs[2 * i] = new Vector2(i / (N - 1f), 0); uvs[2 * i + 1] = new Vector2(i / (N - 1f), 1);
                if (i > 0) new[] { 2 * i - 2, 2 * i - 1, 2 * i, 2 * i, 2 * i - 1, 2 * i + 1 }.CopyTo(tris, 6 * i - 6);
            }
            var mesh = new Mesh { name = name, vertices = points, uv = uvs, triangles = tris }; made.Add(mesh);
            mesh.RecalculateNormals(); mesh.RecalculateTangents();
            var material = new Material(MacaronCore.MainShader); made.Add(material);
            var go = new GameObject(name); made.Add(go);
            var r = go.AddComponent<SkinnedMeshRenderer>(); r.sharedMesh = mesh; r.sharedMaterial = material;
            return r;
        }
        try
        {
            var head = Side("NeckTestHead", 0f, .01f); var body = Side("NeckTestBody", 0f, -.01f);
            head.sharedMaterial.SetFloat("_ShadowBorder", .3f); body.sharedMaterial.SetFloat("_ShadowBorder", .7f);
            var s = new NeckSettings { Center = new Vector3(.025f, 0, 0), Color = false, Normal = false, Material = false, Weights = false, MatchShadow = true };
            using (var plan = NeckPlan.Build(head, 0, body, 0, s, null))
            {
                Require(plan.Parts.Count == 1 && !plan.Parts[0].IsHead, "only the body follows");
                var copy = NeckOutput.MakeMaterial(plan.Parts[0], null, true); made.Add(copy);
                Require(copy.GetFloat("_ShadowBorder") == .3f, "shadow setting not taken over");
            }
            s.MatchShadow = false;
            bool refused = false;
            try { NeckPlan.Build(head, 0, body, 0, s, null).Dispose(); } catch (InvalidOperationException) { refused = true; }
            Require(refused, "a plan without any change");
        }
        finally { foreach (var o in made) Object.DestroyImmediate(o); }
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch test only");
        string report = RunAll();
        Debug.Log(report);
        EditorApplication.Exit(report.EndsWith("failed=0") ? 0 : 1);
    }

    // Also for an open editor: it leaves no object behind.
    public static string RunAll()
    {
        var report = new System.Text.StringBuilder();
        int passed = 0, failed = 0;
        void Case(string name, Vector3 scale, Quaternion rotation, bool tangents=true, bool zero=false, bool singular=false, bool shapes=true)
        {
            try { Check(scale, rotation, tangents, zero, singular, shapes); report.AppendLine("NECK PASS " + name); passed++; }
            catch (Exception e) { report.AppendLine("NECK FAIL " + name + " " + e); failed++; }
        }
        var s = new Vector3(2, 3, 4);
        var r = Quaternion.Euler(19, -37, 22);
        Case("nonuniform", s, Quaternion.identity);
        Case("rotation and scale", s, r);
        Case("mirror X", new Vector3(-2, 3, 4), Quaternion.identity);
        Case("mirror Z and rotation", new Vector3(2, 3, -4), r);
        Case("two negative axes", new Vector3(-2, -3, 4), r);
        Case("uniform", Vector3.one * 2, Quaternion.identity);
        Case("rigid", Vector3.one, r);
        Case("missing tangents", s, r, tangents:false);
        Case("no blend shapes", s, r, shapes:false);
        Case("scale down", new Vector3(.2f, .5f, .75f), r);
        Case("zero tangent", s, Quaternion.identity, zero:true);
        Case("singular", new Vector3(2, 0, 4), Quaternion.identity, singular:true);
        foreach (var check in new Action[] { CheckNotification, CheckEmptyWeights, CheckShadowMaskTypes, CheckShadowOnly })
        {
            try { check(); report.AppendLine("NECK PASS " + check.Method.Name); passed++; }
            catch (Exception e) { report.AppendLine("NECK FAIL " + check.Method.Name + " " + e); failed++; }
        }
        return report + $"NECK RESULT passed={passed} failed={failed}";
    }
}
