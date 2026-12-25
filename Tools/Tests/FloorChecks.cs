// Copy into Assets/Editor of a disposable Unity project with LilMCR, VRCSDK, NDMF and MA.
// Run Unity -batchmode -nographics -projectPath <copy> -executeMethod FloorChecks.Run -logFile <path>
using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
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

    // Compare a live ParentConstraint anchor to the final hips, independently of MA's projection math.
    static void CheckConstraint(Vector3 rootScale, Vector3 armatureScale, float manual = .04f,
        float markerY = 0, bool internalSource = false, bool sync = true, bool expectShift = true)
    {
        var root = new GameObject("FloorConstraint");
        try
        {
            Rig(root);
            root.AddComponent<VRCAvatarDescriptor>().ViewPosition = new Vector3(0, 1.67f, .08f);
            var studio = Child(root.transform, "Studio", 0, 0).gameObject.AddComponent<MacaronBodyStudio>();
            studio.protection.floorOffsetY = manual;
            studio.protection.syncConstraintsAndContacts = sync;
            root.transform.rotation = Quaternion.Euler(30, 0, 0);
            root.transform.localScale = rootScale;
            var hips = root.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips);
            hips.parent.localScale = armatureScale;
            var marker = Child(root.transform, "Marker", 0, 0);
            marker.position = root.transform.position + new Vector3(0, markerY, .2f);
            marker.gameObject.AddComponent<ModularAvatarFloorAdjuster>();
            var target = Child(hips, "Constrained", .12f, .15f);
            target.gameObject.AddComponent<AudioSource>().playOnAwake = false;
            var source = Child(internalSource ? hips : root.transform, "Source", .1f, .2f);
            source.localRotation = Quaternion.Euler(12, 25, 10);
            var constraint = target.gameObject.AddComponent<ParentConstraint>();
            constraint.AddSource(new ConstraintSource { sourceTransform = source, weight = 1f });
            constraint.SetTranslationOffset(0, Quaternion.Inverse(source.rotation) * (target.position - source.position));
            constraint.locked = true;
            constraint.constraintActive = true;
            Vector3 Anchor() => source.position + source.rotation * constraint.GetTranslationOffset(0);
            Vector3 initialAnchor = Anchor(), initialHips = hips.position;
            AvatarProcessor.ProcessAvatar(root);
            if (studio != null || constraint == null || root.GetComponentsInChildren<ModularAvatarFloorAdjuster>(true).Length != 0)
                throw new Exception("Incomplete constraint build");
            Vector3 shift = hips.position - initialHips;
            Vector3 delta = Anchor() - initialAnchor;
            Vector3 expected = sync || internalSource ? shift : Vector3.zero;
            Debug.Log($"ANCHOR hips={shift.y:F6} anchor={delta.y:F6} expected={expected.y:F6}");
            if ((Mathf.Abs(shift.y) > .00001f) != expectShift)
                throw new Exception($"Unexpected MA shift {shift.y:F6}");
            if (!(Vector3.Distance(delta, expected) < .00001f))
                throw new Exception($"Constraint anchor moved {delta:F6}, expected {expected:F6}");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        // Cross-check the actual editor placement against MA and the VRChat NDMF provider.
        void CompareBuild(string name, Vector3 angles, Vector3 markerOffset, bool sync = true,
            bool conflict = false, float legs = 1f, float scale = 1f, bool drag = false,
            Vector3? rootScale = null, Vector3? armatureScale = null, float manual = .04f,
            bool rescaleAfterPreview = false)
        {
            var root = new GameObject("FloorParity");
            var type = typeof(BodyStudioBoneResolver).Assembly.GetType("lilMCR.BodyStudio.BodyStudioWindow", true);
            var window = ScriptableObject.CreateInstance(type);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            try
            {
                Rig(root);
                var desc = root.AddComponent<VRCAvatarDescriptor>();
                desc.ViewPosition = new Vector3(.01f, 1.67f, .08f);
                var studio = Child(root.transform, "Studio", 0, 0).gameObject.AddComponent<MacaronBodyStudio>();
                studio.main.legLength = SymmetricFloat.Create(legs);
                studio.protection.floorOffsetY = manual;
                studio.protection.syncViewPosition = sync;
                root.transform.position = new Vector3(.3f, .42f, -.7f);
                root.transform.rotation = Quaternion.Euler(angles);
                root.transform.localScale = rootScale ?? Vector3.one * scale;
                if (armatureScale.HasValue && !rescaleAfterPreview)
                    root.transform.Find("Armature").localScale = armatureScale.Value;
                var toes = root.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.LeftToes);
                var otherToes = root.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.RightToes);
                var marker = Child(root.transform, "Marker", 0, 0);
                marker.gameObject.AddComponent<ModularAvatarFloorAdjuster>();
                var second = Child(root.transform, "Second", 0, 0);
                if (conflict) second.gameObject.AddComponent<ModularAvatarFloorAdjuster>();
                second.gameObject.SetActive(false);
                type.GetField("avatar", flags).SetValue(window, root);
                type.GetField("workingDraft", flags).SetValue(window, BodyStudioDraft.FromComponent(studio));
                var placement = type.GetMethod("TryComputePreviewPlacement", flags);
                object[] args = { null, null };
                // Warm the cache before changing the marker, active count, or just the hips parent's scale.
                if (rescaleAfterPreview) marker.position = root.transform.position + markerOffset;
                if (!(bool)placement.Invoke(window, args)) throw new Exception("Missing initial placement");
                if (rescaleAfterPreview) root.transform.Find("Armature").localScale = armatureScale.Value;
                else marker.position = root.transform.position + markerOffset;
                second.gameObject.SetActive(conflict);
                if (!(bool)placement.Invoke(window, args)) throw new Exception("Missing placement");
                if (drag)
                {
                    var draft = (BodyStudioDraft)type.GetField("workingDraft", flags).GetValue(window);
                    var move = type.GetMethod("MoveViewHandle", flags);
                    Vector3 before = (Vector3)args[0];
                    Vector3 eye = desc.ViewPosition;
                    Vector3 offset = new Vector3(.012f, .034f, -.025f);
                    void Drag(Vector3 targetOffset)
                    {
                        move.Invoke(window, new object[] { args[0], root.transform.position + before + targetOffset });
                        placement.Invoke(window, args);
                    }
                    type.GetField("baselineDraft", flags).SetValue(window, draft.Clone());
                    type.GetField("draftInitialized", flags).SetValue(window, true);
                    bool Dirty() => (bool)type.GetMethod("IsDraftDirty", flags).Invoke(window, null);
                    int revision = BodyStudioPreviewState.Revision;
                    string geometryHash = draft.ComputeGeometryHash();
                    string fullHash = draft.ComputePreviewHash();
                    Drag(Vector3.up * .5f);
                    if (!Dirty() || fullHash == draft.ComputePreviewHash() || geometryHash != draft.ComputeGeometryHash())
                        throw new Exception("View offset must affect saved state only");
                    Near("drag clamp", draft.protection.viewPositionOffset.y, .3f);
                    void SetOffset(Vector3 value)
                    {
                        type.GetMethod("SetViewOffset", flags).Invoke(window, new object[] { value, "Edit offset" });
                        placement.Invoke(window, args);
                    }
                    SetOffset(offset);
                    Near("numeric offset", Vector3.Distance(before + offset, (Vector3)args[0]), 0);
                    SetOffset(Vector3.zero);
                    if (Dirty()) throw new Exception("Reset should clear the offset edit");
                    if (BodyStudioPreviewState.Revision != revision || BodyStudioPreviewState.IsInteractiveDrag)
                        throw new Exception("View-only edit invalidated the mesh preview");
                    Near("return to auto", Vector3.Distance(before, (Vector3)args[0]), 0);
                    Drag(offset);
                    Drag(offset);
                    Near("drag offset", Vector3.Distance(before + offset, (Vector3)args[0]), 0);
                    Near("unapplied descriptor", Vector3.Distance(eye, desc.ViewPosition), 0);
                    Near("unapplied studio", studio.protection.viewPositionOffset.magnitude, 0);
                    draft.main.legLength = SymmetricFloat.Create(1.12f);
                    if (geometryHash == draft.ComputeGeometryHash()) throw new Exception("Missing geometry invalidation");
                    type.GetMethod("InvalidatePlacementCache", flags).Invoke(window, null);
                    placement.Invoke(window, args);
                    if (Vector3.Distance(before + offset, (Vector3)args[0]) < .01f)
                        throw new Exception("View did not follow the new leg length");
                    draft.CopyTo(studio);
                    type.GetField("draftInitialized", flags).SetValue(window, false);
                    Near("saved offset", Vector3.Distance(BodyStudioDraft.FromComponent(studio).protection.viewPositionOffset, offset), 0);
                }
                AvatarProcessor.ProcessAvatar(root);
                if (studio != null) throw new Exception("Incomplete NDMF processing");
                var delta = (Vector3)args[0] - desc.ViewPosition;
                float footDelta = (float)args[1] - Mathf.Min(toes.position.y, otherToes.position.y);
                Debug.Log($"PARITY {name} eyes={delta:F6} feet={footDelta:F6}");
                if (Mathf.Abs(manual) < .001f && (delta.magnitude > 2e-6f || Mathf.Abs(footDelta) > 2e-6f))
                    throw new Exception("Sub-millimetre floor disagreement");
                Near("eye XYZ", delta.magnitude, 0);
                Near("foot height", footDelta, 0);
                Debug.Log("FLOOR PASS " + name);
                passed++;
            }
            catch (Exception e) { Debug.LogError("FLOOR FAIL " + name + " " + e.GetBaseException()); failed++; }
            finally { UnityEngine.Object.DestroyImmediate(window); UnityEngine.Object.DestroyImmediate(root); }
        }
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
                // The in-game toggle leaves longer legs out (the Animator holds the joints), so the floor must not count them.
                if (toggle && protect) Near("toggle", displacement, -manual - expectedMA);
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
        CompareBuild("pitch", Vector3.right * 30, Vector3.forward * .2f);
        CompareBuild("pitch sync off", Vector3.right * 30, Vector3.forward * .2f, sync:false);
        CompareBuild("roll scaled", Vector3.forward * 25, Vector3.right * .18f, legs:1.12f, scale:1.25f);
        CompareBuild("conflict", Vector3.zero, Vector3.zero, conflict:true);
        CompareBuild("conflict legs", Vector3.zero, Vector3.zero, conflict:true, legs:1.12f);
        CompareBuild("drag then resize", Vector3.zero, Vector3.down * .05f, drag:true);
        CompareBuild("tilted drag then resize", Vector3.right * 30, Vector3.forward * .2f, scale:1.25f, drag:true);
        var pitch = Vector3.right * 30;
        var forward = Vector3.forward * .2f;
        var stretch = new Vector3(1, 1.2f, .8f);
        CompareBuild("pitch stretched root", pitch, forward, rootScale:stretch);
        CompareBuild("pitch stretched armature", pitch, forward, armatureScale:stretch);
        CompareBuild("pitch stretched after preview", pitch, forward, armatureScale:stretch, rescaleAfterPreview:true);
        CompareBuild("roll stretched root", Vector3.forward * 25, Vector3.right * .18f, rootScale:stretch);
        CompareBuild("pitch stretched MA only", pitch, forward, rootScale:stretch, manual:0);
        CompareBuild("pitch stretched legs", pitch, forward, armatureScale:stretch, legs:1.12f, sync:false);
        CompareBuild("upright stretched root", Vector3.zero, forward, rootScale:stretch);
        CompareBuild("upright stretched armature", Vector3.zero, forward, armatureScale:stretch);
        CompareBuild("pitch vertical marker", pitch, Vector3.down * .08f, armatureScale:stretch);
        CompareBuild("tiny body floor", Vector3.zero, Vector3.zero, manual:.00005f);
        CompareBuild("negative tiny body floor", Vector3.zero, Vector3.down * .03f, manual:-.00005f);
        CompareBuild("at body threshold", Vector3.zero, Vector3.zero, manual:.0001f);
        CompareBuild("above body threshold", Vector3.zero, Vector3.zero, manual:.00011f);
        CompareBuild("tiny MA only", Vector3.zero, Vector3.up * .00005f, manual:0f);
        void Constraint(string name, Action run)
        {
            try { run(); Debug.Log("FLOOR PASS constraint " + name); passed++; }
            catch (Exception e) { Debug.LogError("FLOOR FAIL constraint " + name + " " + e.GetBaseException()); failed++; }
        }
        Constraint("uniform", () => CheckConstraint(Vector3.one, Vector3.one));
        Constraint("root scale", () => CheckConstraint(stretch, Vector3.one));
        Constraint("armature scale", () => CheckConstraint(Vector3.one, stretch));
        Constraint("nominal cancellation", () => CheckConstraint(stretch, Vector3.one, markerY:-.04f));
        Constraint("MA only", () => CheckConstraint(stretch, Vector3.one, manual:0));
        Constraint("tiny MA shift", () => CheckConstraint(Vector3.one, Vector3.one, manual:0, markerY:.00005f));
        Constraint("no vertical shift", () => CheckConstraint(Vector3.one, Vector3.one, markerY:-.04f, expectShift:false));
        Constraint("same subtree", () => CheckConstraint(stretch, Vector3.one, internalSource:true));
        Constraint("sync off", () => CheckConstraint(stretch, Vector3.one, sync:false));
        Debug.Log($"FLOOR RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed > 0 ? 1 : 0);
    }
}
