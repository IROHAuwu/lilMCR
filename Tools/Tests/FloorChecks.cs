// Copy into Assets/Editor of a disposable Unity project with LilMCR, VRCSDK, NDMF and MA.
// Run Unity -batchmode -nographics -projectPath <copy> -executeMethod FloorChecks.Run -logFile <path>
using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using lilMCR.BodyStudio;
using nadena.dev.ndmf;
using nadena.dev.modular_avatar.core;
using VRC.SDK3.Avatars.Components;

public static class FloorChecks
{
    static Transform Child(Transform parent, string name, float x, float y, float z = 0)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = new Vector3(x, y, z);
        return t;
    }

    static void Rig(GameObject root)
    {
        var human = new List<HumanBone>();
        Transform Bone(Transform parent, string name, float x, float y, float z = 0)
        {
            human.Add(new HumanBone { boneName = name, humanName = name,
                limit = new HumanLimit { useDefaultValues = true } });
            return Child(parent, name, x, y, z);
        }
        var hips = Bone(Child(root.transform, "Armature", 0, 0), "Hips", 0, 1);
        var chest = Bone(Bone(hips, "Spine", 0, .15f), "Chest", 0, .2f);
        Bone(Bone(chest, "Neck", 0, .18f), "Head", 0, .12f);
        foreach (int s in new[] { -1, 1 })
        {
            string side = s < 0 ? "Left" : "Right";
            var leg = Bone(hips, side + "UpperLeg", .09f*s, -.03f);
            var knee = Bone(leg, side + "LowerLeg", 0, -.45f, .02f);
            var foot = Bone(knee, side + "Foot", 0, -.44f, -.02f);
            Bone(foot, side + "Toes", 0, -.06f, .14f);
            var arm = Bone(chest, side + "UpperArm", .18f*s, .1f);
            Bone(Bone(arm, side + "LowerArm", s*.29f, 0), side + "Hand", s*.24f, 0);
        }
        var avatar = AvatarBuilder.BuildHumanAvatar(root, new HumanDescription {
            human = human.ToArray(), skeleton = root.GetComponentsInChildren<Transform>().Select(t =>
                new SkeletonBone { name=t.name, position=t.localPosition, rotation=t.localRotation, scale=t.localScale }).ToArray(),
            armStretch=.05f, legStretch=.05f, upperArmTwist=.5f, lowerArmTwist=.5f, upperLegTwist=.5f, lowerLegTwist=.5f
        });
        if (!avatar.isValid || !avatar.isHuman) throw new Exception("Invalid fixture");
        root.AddComponent<Animator>().avatar = avatar;
    }

    static void Near(string label, float got, float expected)
    {
        if (!(Mathf.Abs(got - expected) < .0001f))
            throw new Exception($"{label} got {got:F6}, expected {expected:F6}");
    }

    static void CheckPreview()
    {
        var root = new GameObject("FloorPreview");
        var type = typeof(BodyStudioBoneResolver).Assembly.GetType("lilMCR.BodyStudio.BodyStudioWindow", true);
        var window = ScriptableObject.CreateInstance(type);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            Rig(root);
            root.AddComponent<VRCAvatarDescriptor>().ViewPosition = Vector3.up * 1.67f;
            var studio = Child(root.transform, "Studio", 0, 0).gameObject.AddComponent<MacaronBodyStudio>();
            studio.main.legLength = SymmetricFloat.Create(1.12f);
            studio.protection.floorOffsetY = .015f;
            var foot = root.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.LeftFoot);
            var adjuster = Child(foot, "ShoeSetting", 0, 0).gameObject.AddComponent<ModularAvatarFloorAdjuster>();
            var second = Child(root.transform, "Other", 0, .05f).gameObject.AddComponent<ModularAvatarFloorAdjuster>();
            bool Doctor(string code) => BodyStudioBoneResolver.RunDoctorChecks(root, studio).Any(w => w.Code == code);
            if (!Doctor("BS_MA_FLOOR_CONFLICT") || Doctor("BS_MA_FLOOR_STACK")) throw new Exception("Missing conflict warning");
            second.gameObject.SetActive(false);
            if (!Doctor("BS_MA_FLOOR_STACK")) throw new Exception("Missing stack info");
            type.GetField("avatar", flags).SetValue(window, root);
            var placement = type.GetMethod("TryComputePreviewPlacement", flags);
            foreach (float scale in new[]{ 1f, 1.25f })
            foreach (bool sync in new[]{ true, false })
            {
                root.transform.localScale = Vector3.one * scale;
                studio.protection.syncViewPosition = sync;
                type.GetField("workingDraft", flags).SetValue(window, BodyStudioDraft.FromComponent(studio));
                type.GetMethod("InvalidatePlacementCache", flags).Invoke(window, null);
                foreach (var offset in new[]{ -.05f, .03f, 0f })
                {
                    adjuster.transform.position = Vector3.up * offset;
                    adjuster.gameObject.SetActive(offset != 0f);
                    object[] args = { null, null };
                    if (!(bool)placement.Invoke(window, args)) throw new Exception("Missing placement");
                    Near("preview feet", (float)args[1], .02f * scale - .015f - offset);
                    Near("preview eyes", ((Vector3)args[0]).y, 1.67f + .1068f * scale - .015f - offset);
                    Near("preview marker", adjuster.transform.position.y, offset);
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(window);
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        void Check(string name, string mount, float y, float manual=.015f, bool toggle=false,
            bool sync=true, float scale=1f, bool protect=true, float legs=1.12f)
        {
            var root = new GameObject("FloorCheck");
            try
            {
                Rig(root);
                var animator = root.GetComponent<Animator>();
                var desc = root.AddComponent<VRCAvatarDescriptor>();
                desc.ViewPosition = new Vector3(0, 1.67f, .08f);
                var studio = Child(root.transform, "BodyStudio", 0, 0).gameObject.AddComponent<MacaronBodyStudio>();
                studio.main.legLength = SymmetricFloat.Create(legs);
                studio.protection.floorOffsetY = manual;
                studio.protection.floorProtection = protect;
                studio.protection.syncViewPosition = sync;
                studio.toggle.enabled = toggle;
                studio.toggle.defaultToCustom = true;
                root.transform.position = new Vector3(.3f, .42f, -.7f);
                root.transform.localScale = Vector3.one * scale;
                var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                var foot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                var toes = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                var origin = root.transform.position;
                var restFeet = toes.position.y;
                float expectedMA = 0;
                Transform marker = null;
                Vector3 markerLocal = default;
                if (mount != "none")
                {
                    marker = mount == "root" ? root.transform :
                        Child(mount == "foot" ? foot : root.transform, "ShoeSetting", .12f, 0, .13f);
                    if (mount != "root") marker.position += Vector3.up * (origin.y + y*scale - marker.position.y);
                    markerLocal = marker.localPosition;
                    // Keep the marker observable after optimizers remove empty objects.
                    if (mount != "root") marker.gameObject.AddComponent<AudioSource>().playOnAwake = false;
                    var adj = marker.gameObject.AddComponent<ModularAvatarFloorAdjuster>();
                    if (mount == "inactive") marker.gameObject.SetActive(false);
                    else expectedMA = y * scale;
                    if (mount == "disabled") adj.enabled = false;
                }
                AvatarProcessor.ProcessAvatar(root);
                if (studio != null || root.GetComponentsInChildren<ModularAvatarFloorAdjuster>(true).Length != 0)
                    throw new Exception("Incomplete NDMF processing");
                Near("root", Vector3.Distance(origin, root.transform.position), 0);
                if (mount != "none")
                {
                    if (marker == null && mount != "inactive") throw new Exception("Missing marker object");
                    if (marker != null) Near("marker local position", Vector3.Distance(marker.localPosition,markerLocal), 0);
                }
                float displacement = hips.position.y - origin.y - scale;
                if (protect && !toggle) Near("toes", toes.position.y, restFeet - manual - expectedMA);
                if (!protect || legs == 1) Near("hips", displacement, -manual - expectedMA);
                if (toggle && protect) Near("toggle", displacement, .89f*(legs-1f)*scale - manual - expectedMA);
                // NDMF's VRChatPlatform writes the descriptor via TransformVector.
                Near("eyes", desc.ViewPosition.y, 1.67f + displacement);
                Debug.Log($"FLOOR PASS {name} hips={displacement:F5} eyes={desc.ViewPosition.y:F5}");
                passed++;
            }
            catch (Exception e) { Debug.LogError("FLOOR FAIL " + name + " " + e.GetBaseException()); failed++; }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
        try { CheckPreview(); Debug.Log("FLOOR PASS placement, cache and diagnostics"); passed++; }
        catch (Exception e) { Debug.LogError("FLOOR FAIL preview " + e.GetBaseException()); failed++; }
        Check("body alone", "none", 0);
        Check("heels", "sibling", -.05f);
        Check("nested", "foot", -.05f);
        Check("root", "root", 0);
        Check("inactive", "inactive", -.05f);
        Check("disabled behaviour on active object", "disabled", .03f);
        Check("scaled and sync off", "sibling", .03f, scale:1.25f, sync:false);
        Check("scaled and sync on", "foot", -.05f, scale:1.25f);
        Check("no protection", "foot", -.04f, manual:0, protect:false);
        Check("manual only", "sibling", -.05f, legs:1);
        Check("cancellation", "sibling", -.015f, legs:1);
        Check("toggle", "sibling", -.05f, toggle:true);
        Check("toggle feet", "foot", -.05f, toggle:true);
        Check("toggle cancellation", "sibling", -.015f, toggle:true, legs:1);
        Check("MA only", "sibling", -.05f, manual:0, legs:1);
        Check("shorter legs", "foot", .035f, legs:.88f);
        Debug.Log($"FLOOR RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed > 0 ? 1 : 0);
    }
}
