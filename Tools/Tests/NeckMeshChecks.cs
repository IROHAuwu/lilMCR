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

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch test only");
        int passed = 0, failed = 0;
        void Case(string name, Vector3 scale, Quaternion rotation, bool tangents=true, bool zero=false, bool singular=false, bool shapes=true)
        {
            try { Check(scale, rotation, tangents, zero, singular, shapes); Debug.Log("NECK PASS " + name); passed++; }
            catch (Exception e) { Debug.LogError("NECK FAIL " + name + " " + e); failed++; }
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
        try { CheckNotification(); Debug.Log("NECK PASS notification"); passed++; }
        catch (Exception e) { Debug.LogError("NECK FAIL notification " + e); failed++; }
        Debug.Log($"NECK RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
