using System;
using System.Collections.Generic;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Scene preview while Menu Studio's preview mode is on.
    /// - MA toggles: flips the item's "Default" flag (and clears siblings sharing its parameter), restored when preview ends.
    /// - Avatar FX layers (Base/Special layers + active MA Merge Animator): evaluates matching states / BlendTrees for
    ///   previewed parameters and applies object active, blend shape, material swap, material property (via PropertyBlock),
    ///   renderer enabled and transform curves non-destructively, saving originals for restore.
    /// - Menu Studio's own drives (Radial, 2D pad, Cycle): sets only driven values directly without sampling the humanoid Animator.
    /// </summary>
    [InitializeOnLoad]
    internal static class MSPreview
    {
        const string PreviewId = "lilMCR.MenuStudio";
        const string OwnerWindowTypeName = "MenuStudioWindow";
        const string MpbLayerId = "lilMCR.MenuStudio";
        const int MpbPriority = 10;

        struct ValueRestore
        {
            public Transform target;
            public Action<Transform> restoreOn;
            public bool isMpb;
        }

        struct LayerSource
        {
            public AnimatorController controller;
            public Motion motion;   // an MA Merge Motion (no controller)
            public Transform pathRoot;
        }

        struct SavedDrive
        {
            public GameObject target;
            public MSDriveKind kind;
            public string property;
            public Vector4 value;
        }

        sealed class MpbProps
        {
            public Dictionary<string, float> floats;
            public Dictionary<string, Color> colors;
            public Dictionary<string, Vector4> vectors;

            public bool IsEmpty
            {
                get
                {
                    return (floats == null || floats.Count == 0)
                        && (colors == null || colors.Count == 0)
                        && (vectors == null || vectors.Count == 0);
                }
            }

            public void SetFloat(string name, float value)
            {
                if (floats == null) floats = new Dictionary<string, float>();
                floats[name] = value;
            }

            public void SetColor(string name, Color value)
            {
                if (colors == null) colors = new Dictionary<string, Color>();
                colors[name] = value;
            }

            public void SetVector(string name, Vector4 value)
            {
                if (vectors == null) vectors = new Dictionary<string, Vector4>();
                vectors[name] = value;
            }

            public void ApplyTo(MaterialPropertyBlock block)
            {
                if (floats != null)
                    foreach (var kv in floats) block.SetFloat(kv.Key, kv.Value);
                if (colors != null)
                    foreach (var kv in colors) block.SetColor(kv.Key, kv.Value);
                if (vectors != null)
                    foreach (var kv in vectors) block.SetVector(kv.Key, kv.Value);
            }
        }

        static readonly Dictionary<ModularAvatarMenuItem, bool> s_saved = new Dictionary<ModularAvatarMenuItem, bool>();
        static VRCAvatarDescriptor s_fxAvatar;
        static readonly Dictionary<string, float> s_fxParams = new Dictionary<string, float>();
        static VRCAvatarDescriptor s_driveParamAvatar;
        static readonly Dictionary<string, float> s_driveParams = new Dictionary<string, float>();
        static readonly Dictionary<string, ValueRestore> s_originals = new Dictionary<string, ValueRestore>();
        static readonly HashSet<string> s_driveTouched = new HashSet<string>();
        static readonly HashSet<string> s_fxTouched = new HashSet<string>();
        static readonly Dictionary<int, MpbProps> s_driveMpb = new Dictionary<int, MpbProps>();
        static readonly Dictionary<int, MpbProps> s_fxMpb = new Dictionary<int, MpbProps>();
        static readonly Dictionary<int, Renderer> s_mpbRenderers = new Dictionary<int, Renderer>();
        static readonly List<int> s_mpbIdScratch = new List<int>();
        static readonly List<SavedDrive> s_activeDrives = new List<SavedDrive>();
        static GameObject s_sampleRoot;
        static AnimationClip s_clip;
        static float s_time;
        static bool s_ownsAnimationMode;

        // Snapshot retained while suspended by MacaronPreviewCoordinator (save or another material tool focused).
        static bool s_suspended;
        static readonly Dictionary<ModularAvatarMenuItem, bool> s_suspendedSavedValues = new Dictionary<ModularAvatarMenuItem, bool>();
        static readonly List<SavedDrive> s_suspendedDrives = new List<SavedDrive>();
        static GameObject s_suspendedSampleRoot;
        static AnimationClip s_suspendedClip;
        static float s_suspendedTime;

        /// <summary>Raised after preview ended for any reason (the window turns its preview switch off).</summary>
        public static event Action Ended;

        static MSPreview()
        {
            MacaronPreviewCoordinator.RegisterLivePreview(
                PreviewId,
                () => HasOwnState,
                Suspend,
                Resume,
                null,
                RestoreOnBuild,
                OwnerWindowTypeName);
            AssemblyReloadEvents.beforeAssemblyReload += EndAll;
            EditorApplication.quitting += EndAll;
            // Play Mode without a domain reload (Gesture Manager, Av3Emulator) would otherwise keep the preview state.
            EditorApplication.playModeStateChanged += state => { if (state == PlayModeStateChange.ExitingEditMode) EndAll(); };
        }

        static bool HasOwnState
        {
            get
            {
                return s_suspended
                    || s_saved.Count > 0
                    || s_originals.Count > 0
                    || s_fxParams.Count > 0
                    || s_fxMpb.Count > 0
                    || s_driveMpb.Count > 0
                    || s_activeDrives.Count > 0
                    || s_clip != null
                    || s_sampleRoot != null;
            }
        }

        /// <summary>
        /// Temporarily restores all scene edits while keeping preview state so Resume() can re-apply them
        /// after scene/prefab saves or after another material/mesh tool window releases focus.
        /// </summary>
        static void Suspend()
        {
            if (s_suspended || !HasOwnState) return;

            s_suspendedSavedValues.Clear();
            foreach (var kv in s_saved)
            {
                var item = kv.Key;
                if (item == null) continue;
                s_suspendedSavedValues[item] = item.isDefault;
                item.isDefault = kv.Value;
                EditorUtility.SetDirty(item);
            }
            s_saved.Clear();

            s_suspendedDrives.Clear();
            s_suspendedDrives.AddRange(s_activeDrives);

            if (s_clip != null && s_sampleRoot != null)
            {
                if (s_suspendedClip != null && s_suspendedClip != s_clip) Object.DestroyImmediate(s_suspendedClip);
                s_suspendedSampleRoot = s_sampleRoot;
                s_suspendedClip = s_clip;
                s_suspendedTime = s_time;
                s_sampleRoot = null;
                s_clip = null;
            }

            RestoreFxOnly();
            RestoreDrivesOnly();
            if (s_ownsAnimationMode && AnimationMode.InAnimationMode())
            {
                AnimationMode.StopAnimationMode();
                s_ownsAnimationMode = false;
            }
            if (s_originals.Count > 0)
            {
                foreach (var entry in s_originals.Values)
                {
                    if (entry.isMpb || entry.target == null || entry.restoreOn == null) continue;
                    try { entry.restoreOn(entry.target); }
                    catch (Exception) { }
                }
                s_originals.Clear();
            }
            MacaronPreviewCoordinator.ClearPropertyBlockLayer(MpbLayerId);

            s_suspended = true;
            SceneView.RepaintAll();
        }

        /// <summary>Re-applies suspended preview state onto current scene objects (idempotent).</summary>
        static void Resume()
        {
            if (!s_suspended) return;
            s_suspended = false;

            if (s_suspendedSavedValues.Count > 0)
            {
                var toRestore = new List<KeyValuePair<ModularAvatarMenuItem, bool>>(s_suspendedSavedValues);
                s_suspendedSavedValues.Clear();
                foreach (var kv in toRestore)
                {
                    if (kv.Key == null) continue;
                    Set(kv.Key, kv.Value);
                }
            }

            if (s_fxAvatar != null && s_fxParams.Count > 0)
            {
                ApplyFxPreview(s_fxAvatar);
            }

            if (s_suspendedDrives.Count > 0)
            {
                var drives = new List<SavedDrive>(s_suspendedDrives);
                s_suspendedDrives.Clear();
                for (int i = 0; i < drives.Count; i++)
                {
                    var d = drives[i];
                    if (d.target != null) ApplyDrive(d.target, d.kind, d.property, d.value);
                }
            }

            if (s_suspendedClip != null && s_suspendedSampleRoot != null)
            {
                var sr = s_suspendedSampleRoot;
                var sc = s_suspendedClip;
                var st = s_suspendedTime;
                s_suspendedSampleRoot = null;
                s_suspendedClip = null;
                Sample(sr, sc, st);
            }

            SceneView.RepaintAll();
        }

        /// <summary>
        /// Runs a change to the menu with every previewed value put back for the moment, so copies and Undo hold the
        /// avatar's own values and not the previewed ones.
        /// </summary>
        public static void WithOriginals(Action change)
        {
            bool mine = !s_suspended && HasOwnState;
            if (mine) Suspend();
            try { change(); }
            finally { if (mine) Resume(); }
        }

        /// <summary>
        /// Idempotently restores original Default flags, FX/drive overrides, and Menu Studio MPB layers onto a build clone.
        /// Safe when <paramref name="built"/> is null or when preview is inactive/suspended.
        /// </summary>
        internal static int RestoreOnBuild(GameObject built)
        {
            if (built == null) return 0;
            int restored = 0;
            int best = s_saved.Count > 0 || s_originals.Count > 0 ? BestCopyScore(built) : 0;
            if (s_saved.Count > 0)
            {
                foreach (var kv in s_saved)
                {
                    var item = kv.Key;
                    if (item == null) continue;
                    Transform root = CopiedAvatar(item.transform, built, best);
                    if (root == null) continue;
                    var t = Counterpart(root, item.transform, built.transform);
                    if (t == null) continue;
                    var src = item.GetComponents<ModularAvatarMenuItem>();
                    var dst = t.GetComponents<ModularAvatarMenuItem>();
                    int idx = Array.IndexOf(src, item);
                    if (idx >= 0 && idx < dst.Length && dst[idx].isDefault != kv.Value)
                    {
                        dst[idx].isDefault = kv.Value;
                        restored++;
                    }
                }
            }
            if (s_originals.Count > 0)
            {
                var restoredTargets = new HashSet<Transform>();
                foreach (var entry in s_originals.Values)
                {
                    if (entry.isMpb || entry.target == null || entry.restoreOn == null) continue;
                    Transform root = CopiedAvatar(entry.target, built, best);
                    if (root == null) continue;
                    var t = Counterpart(root, entry.target, built.transform);
                    if (t != null)
                    {
                        try
                        {
                            entry.restoreOn(t);
                            restoredTargets.Add(t);
                        }
                        catch (Exception) { }
                    }
                }
                restored += restoredTargets.Count;
            }
            MacaronPreviewCoordinator.ClearPropertyBlockLayer(built, MpbLayerId);
            return restored;
        }

        // The SDK, NDMF and VRCFury all name a build copy after its avatar ("Name(Clone)", "VRCF Test Copy for Name").
        static int CopyScore(string avatar, string copy)
        {
            if (copy == avatar + "(Clone)") return int.MaxValue;
            return avatar.Length > 0 && copy.Contains(avatar) ? avatar.Length : 0;
        }

        static int BestCopyScore(GameObject built)
        {
            int best = 0, avatars = 0;
            foreach (var d in Object.FindObjectsOfType<VRCAvatarDescriptor>(true))
            {
                if (d.transform.IsChildOf(built.transform)) continue;
                avatars++;
                best = Math.Max(best, CopyScore(d.name, built.name));
            }
            // A copy with a name of its own: only with one avatar in the scene it is clear whose copy it is.
            return best == 0 && avatars > 1 ? -1 : best;
        }

        /// <summary>The avatar around t if built is a copy of it, else null: another avatar may have the same menu paths.</summary>
        static Transform CopiedAvatar(Transform t, GameObject built, int best)
        {
            if (t.IsChildOf(built.transform)) return null;
            for (var c = t; c != null; c = c.parent)
                if (c.GetComponent<VRCAvatarDescriptor>() != null && CopyScore(c.name, built.name) == best) return c;
            return null;
        }

        static MpbProps GetOrCreateMpbProps(Dictionary<int, MpbProps> dict, int rendererId, Renderer renderer)
        {
            MpbProps props;
            if (!dict.TryGetValue(rendererId, out props))
            {
                props = new MpbProps();
                dict[rendererId] = props;
            }
            s_mpbRenderers[rendererId] = renderer;
            return props;
        }

        static void ApplyMpbProps(int rendererId, MaterialPropertyBlock block)
        {
            MpbProps fx;
            if (s_fxMpb.TryGetValue(rendererId, out fx)) fx.ApplyTo(block);
            MpbProps drive;
            if (s_driveMpb.TryGetValue(rendererId, out drive)) drive.ApplyTo(block);
        }

        static void SyncMpbLayer(Renderer r)
        {
            if (r == null) return;
            int id = r.GetInstanceID();
            MpbProps fx;
            bool hasFx = s_fxMpb.TryGetValue(id, out fx) && !fx.IsEmpty;
            MpbProps drive;
            bool hasDrive = s_driveMpb.TryGetValue(id, out drive) && !drive.IsEmpty;
            if (!hasFx && !hasDrive)
            {
                s_mpbRenderers.Remove(id);
                MacaronPreviewCoordinator.RemovePropertyBlockLayer(r, -1, MpbLayerId);
                return;
            }
            s_mpbRenderers[id] = r;
            MacaronPreviewCoordinator.SetPropertyBlockLayer(r, -1, MpbLayerId, block => ApplyMpbProps(id, block), MpbPriority);
        }

        static void ClearMpbDict(Dictionary<int, MpbProps> dict)
        {
            if (dict.Count == 0) return;
            s_mpbIdScratch.Clear();
            foreach (int id in dict.Keys) s_mpbIdScratch.Add(id);
            for (int i = 0; i < s_mpbIdScratch.Count; i++)
            {
                int id = s_mpbIdScratch[i];
                dict.Remove(id);
                Renderer r;
                if (s_mpbRenderers.TryGetValue(id, out r) && r != null)
                    SyncMpbLayer(r);
                else if (!s_fxMpb.ContainsKey(id) && !s_driveMpb.ContainsKey(id))
                    s_mpbRenderers.Remove(id);
            }
            s_mpbIdScratch.Clear();
        }

        static void RemoveMpbLayerOnTransform(Transform tr, Type rType)
        {
            var rr = tr != null ? tr.GetComponent(rType) as Renderer : null;
            if (rr != null) MacaronPreviewCoordinator.RemovePropertyBlockLayer(rr, -1, MpbLayerId);
        }

        static void RecordSavedDrive(List<SavedDrive> list, GameObject target, MSDriveKind kind, string property, Vector4 value)
        {
            string prop = property ?? "";
            for (int i = 0; i < list.Count; i++)
            {
                var cur = list[i];
                if (cur.target == target && cur.kind == kind && string.Equals(cur.property ?? "", prop, StringComparison.Ordinal))
                {
                    cur.value = value;
                    list[i] = cur;
                    return;
                }
            }
            list.Add(new SavedDrive { target = target, kind = kind, property = prop, value = value });
        }

        /// <summary>
        /// The object of a build copy that t was copied to. Not by path: siblings may share a name, and a name may hold a '/'.
        /// </summary>
        static Transform Counterpart(Transform root, Transform t, Transform copy)
        {
            if (t == root) return copy;
            var parent = t.parent != null ? Counterpart(root, t.parent, copy) : null;
            if (parent == null) return null;
            int nth = 0, nthUploaded = 0, same = 0;
            bool passed = false;
            foreach (Transform s in t.parent)
            {
                if (s.name != t.name) continue;
                same++;
                if (s == t) passed = true;
                if (passed) continue;
                nth++;
                if (!s.CompareTag("EditorOnly")) nthUploaded++;
            }
            var found = new List<Transform>();
            foreach (Transform s in parent) if (s.name == t.name) found.Add(s);
            if (found.Count < same)   // NDMF has already deleted the EditorOnly ones
            {
                if (t.CompareTag("EditorOnly")) return null;
                nth = nthUploaded;
            }
            return nth < found.Count ? found[nth] : null;
        }

        public static bool Active
        {
            get { return HasOwnState || AnimationMode.InAnimationMode(); }
        }

        // ---- direct preview of Menu Studio's own drives ----
        // Sampling a clip on the avatar root goes through its humanoid Animator, which forces the default muscle pose
        // (the avatar sinks into the floor). So only the driven values are set, each one's original kept for restoring.

        // One original per value across both previews (drives here, the FX preview in KeepFx, same keys): whichever
        // changes a value first keeps its original, the other one does not, so the value ends at its original whichever
        // preview ends first.
        static void Keep(string key, Transform target, Action<Transform> restoreOn)
        {
            if (!s_originals.ContainsKey(key)) s_originals[key] = new ValueRestore { target = target, restoreOn = restoreOn };
            s_driveTouched.Add(key);
        }

        static void KeepDriveMpb(string key, Transform target, Action<Transform> restoreOn)
        {
            if (!s_originals.ContainsKey(key)) s_originals[key] = new ValueRestore { target = target, restoreOn = restoreOn, isMpb = true };
            s_driveTouched.Add(key);
        }

        /// <summary>Shows the drives at the given values on the avatar (nothing is recorded or saved).</summary>
        public static void ApplyDrives(IList<MSDrive> drives, Func<MSDrive, Vector4> valueOf)
        {
            if (drives == null) return;
            foreach (var d in drives)
            {
                if (d == null || d.target == null) continue;
                Vector4 v = valueOf(d);
                if (s_suspended)
                {
                    RecordSavedDrive(s_suspendedDrives, d.target, d.kind, d.property, v);
                    continue;
                }
                ApplyDrive(d.target, d.kind, d.property, v);
            }
            if (!s_suspended) SceneView.RepaintAll();
        }

        static void ApplyDrive(GameObject go, MSDriveKind kind, string property, Vector4 v)
        {
            if (go == null) return;
            var t = go.transform;
            switch (kind)
            {
                case MSDriveKind.ObjectActive:
                {
                    bool was = go.activeSelf;
                    Keep(go.GetInstanceID() + "|active", t, tr => { if (tr != null) tr.gameObject.SetActive(was); });
                    go.SetActive(v.x > 0.5f);
                    RecordSavedDrive(s_activeDrives, go, kind, property, v);
                    break;
                }
                case MSDriveKind.BlendShape:
                {
                    var smr = go.GetComponent<SkinnedMeshRenderer>();
                    if (smr == null || smr.sharedMesh == null) break;
                    string shapeName = property;
                    int i = smr.sharedMesh.GetBlendShapeIndex(shapeName);
                    if (i < 0) break;
                    float was = smr.GetBlendShapeWeight(i);
                    Keep(smr.GetInstanceID() + "|bs|" + shapeName, t, tr =>
                    {
                        var s = tr != null ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                        if (s != null && s.sharedMesh != null)
                        {
                            int ii = s.sharedMesh.GetBlendShapeIndex(shapeName);
                            if (ii >= 0) s.SetBlendShapeWeight(ii, was);
                        }
                    });
                    smr.SetBlendShapeWeight(i, v.x);
                    RecordSavedDrive(s_activeDrives, go, kind, property, v);
                    break;
                }
                case MSDriveKind.MaterialFloat:
                case MSDriveKind.MaterialColor:
                {
                    // Layered property block shows the value without touching material assets or clobbering other previews.
                    var r = go.GetComponent<Renderer>();
                    if (r == null || string.IsNullOrEmpty(property)) break;
                    int rId = r.GetInstanceID();
                    Type rType = r.GetType();
                    KeepDriveMpb(rId + "|drivempb", t, tr => RemoveMpbLayerOnTransform(tr, rType));
                    MpbProps props = GetOrCreateMpbProps(s_driveMpb, rId, r);
                    if (kind == MSDriveKind.MaterialFloat) props.SetFloat(property, v.x);
                    else props.SetColor(property, new Color(v.x, v.y, v.z, v.w));
                    SyncMpbLayer(r);
                    RecordSavedDrive(s_activeDrives, go, kind, property, v);
                    break;
                }
                case MSDriveKind.LocalPosition:
                {
                    Vector3 was = t.localPosition;
                    Keep(t.GetInstanceID() + "|pos", t, tr => { if (tr != null) tr.localPosition = was; });
                    t.localPosition = v;
                    RecordSavedDrive(s_activeDrives, go, kind, property, v);
                    break;
                }
                case MSDriveKind.LocalRotation:
                {
                    Quaternion was = t.localRotation;
                    Keep(t.GetInstanceID() + "|rot", t, tr => { if (tr != null) tr.localRotation = was; });
                    t.localEulerAngles = v;
                    RecordSavedDrive(s_activeDrives, go, kind, property, v);
                    break;
                }
                case MSDriveKind.LocalScale:
                {
                    Vector3 was = t.localScale;
                    Keep(t.GetInstanceID() + "|scale", t, tr => { if (tr != null) tr.localScale = was; });
                    t.localScale = v;
                    RecordSavedDrive(s_activeDrives, go, kind, property, v);
                    break;
                }
            }
        }

        // ---- slot & FX Animator preview ----

        /// <summary>Is this control slot currently ON in preview (checking FX parameter state first, then Default flag).</summary>
        public static bool IsSlotOn(MSSlot s, VRCAvatarDescriptor avatar)
        {
            if (s == null) return false;
            if (!string.IsNullOrEmpty(s.parameter))
            {
                float cur;
                if (s_fxAvatar == avatar && s_fxParams.TryGetValue(s.parameter, out cur))
                {
                    // MA numbers automatic values at build; until then every member of a group has the same one.
                    if (s.item != null && s.item.automaticValue) return s.item.isDefault;
                    return Mathf.Approximately(cur, s.value);
                }
                if (s.item != null && s.item.isDefault) return true;
                return Mathf.Approximately(GetDefaultParam(avatar, s.parameter), s.value);
            }
            return IsOn(s.item);
        }

        /// <summary>Toggles a slot in preview: updates MA Default flag (if any) and evaluates matching FX Animator layers.</summary>
        public static void ToggleSlot(MSSlot s, VRCAvatarDescriptor avatar)
        {
            if (s == null) return;
            bool nextOn = !IsSlotOn(s, avatar);
            if (s.item != null) SetToggle(s.item, nextOn, avatar);
            if (!string.IsNullOrEmpty(s.parameter) && avatar != null)
            {
                float defVal = GetDefaultParam(avatar, s.parameter);
                float offVal = !Mathf.Approximately(defVal, s.value) ? defVal : (Mathf.Approximately(s.value, 0f) ? 1f : 0f);
                float nextVal = nextOn ? s.value : offVal;
                SetFxParam(avatar, s.parameter, nextVal);
            }
        }

        public static float GetFxParam(VRCAvatarDescriptor avatar, string parameter)
        {
            if (string.IsNullOrEmpty(parameter)) return 0f;
            float v;
            if (s_fxAvatar == avatar && s_fxParams.TryGetValue(parameter, out v)) return v;
            return GetDefaultParam(avatar, parameter);
        }

        public static void SetFxParam(VRCAvatarDescriptor avatar, string parameter, float value)
        {
            if (avatar == null || string.IsNullOrEmpty(parameter)) return;
            if (s_fxAvatar != null && s_fxAvatar != avatar)
            {
                if (!s_suspended) RestoreFxOnly();
                s_fxParams.Clear();
            }
            s_fxAvatar = avatar;
            s_fxParams[parameter] = value;
            if (!s_suspended) ApplyFxPreview(avatar);
        }

        /// <summary>Records the live preview value of a Menu Studio Radial/Cycle drive parameter (MS-13).</summary>
        public static void RecordDriveParam(VRCAvatarDescriptor avatar, string parameter, float value)
        {
            if (avatar == null || string.IsNullOrEmpty(parameter)) return;
            if (s_driveParamAvatar != null && s_driveParamAvatar != avatar) s_driveParams.Clear();
            s_driveParamAvatar = avatar;
            s_driveParams[parameter] = value;
        }

        /// <summary>Clears cached live Radial/Cycle preview parameter values (MS-13).</summary>
        public static void ClearDriveParams()
        {
            s_driveParams.Clear();
            s_driveParamAvatar = null;
        }

        /// <summary>Reads the currently previewed value for a parameter (drive preview first, then FX preview).</summary>
        public static bool TryGetLiveParam(VRCAvatarDescriptor avatar, string parameter, out float value)
        {
            value = 0f;
            if (avatar == null || string.IsNullOrEmpty(parameter)) return false;
            if (s_driveParamAvatar == avatar && s_driveParams.TryGetValue(parameter, out value)) return true;
            if (s_fxAvatar == avatar && s_fxParams.TryGetValue(parameter, out value)) return true;
            return false;
        }

        static float GetDefaultParam(VRCAvatarDescriptor avatar, string parameter)
        {
            if (string.IsNullOrEmpty(parameter)) return 0f;
            var parameters = avatar != null && avatar.expressionParameters != null ? avatar.expressionParameters.parameters : null;
            if (parameters != null)
                foreach (var p in parameters)
                    if (p != null && p.name == parameter) return p.defaultValue;
            return 0f;
        }

        // Scoped to one preview evaluation: edits to controllers and expressions are visible next time.
        sealed class FxDefaults
        {
            readonly VRCAvatarDescriptor avatar;
            readonly Dictionary<string, float> expressions = new Dictionary<string, float>();
            readonly Dictionary<AnimatorController, Dictionary<string, float>> controllers
                = new Dictionary<AnimatorController, Dictionary<string, float>>();
            readonly List<LayerSource> sources;
            Dictionary<string, float> merged;

            public FxDefaults(VRCAvatarDescriptor avatar, List<LayerSource> sources)
            {
                this.avatar = avatar;
                this.sources = sources;
                var ps = avatar.expressionParameters != null ? avatar.expressionParameters.parameters : null;
                if (ps != null)
                    foreach (var p in ps)
                        if (p != null && !string.IsNullOrEmpty(p.name) && !expressions.ContainsKey(p.name))
                            expressions.Add(p.name, p.defaultValue);
            }

            public float Get(AnimatorController ctrl, string parameter)
            {
                if (string.IsNullOrEmpty(parameter)) return 0f;
                if (s_fxAvatar == avatar && s_fxParams.TryGetValue(parameter, out float live)) return live;
                if (expressions.TryGetValue(parameter, out float value)) return value;
                if (ctrl == null) return Merged().TryGetValue(parameter, out value) ? value : 0f;
                if (!controllers.TryGetValue(ctrl, out var values))
                {
                    controllers.Add(ctrl, values = new Dictionary<string, float>());
                    var ps = ctrl.parameters;
                    if (ps != null)
                        foreach (var p in ps)
                        {
                            if (p == null || string.IsNullOrEmpty(p.name) || values.ContainsKey(p.name)) continue;
                            switch (p.type)
                            {
                                case AnimatorControllerParameterType.Bool: values.Add(p.name, p.defaultBool ? 1f : 0f); break;
                                case AnimatorControllerParameterType.Int: values.Add(p.name, p.defaultInt); break;
                                case AnimatorControllerParameterType.Float: values.Add(p.name, p.defaultFloat); break;
                            }
                        }
                }
                return values.TryGetValue(parameter, out value) ? value : 0f;
            }

            /// <summary>
            /// Defaults for an MA Merge Motion, which has no controller of its own (its always-on parameter is declared by
            /// MA Parameters or by another controller of the avatar).
            /// </summary>
            Dictionary<string, float> Merged()
            {
                if (merged != null) return merged;
                merged = new Dictionary<string, float>();
                foreach (var c in avatar.GetComponentsInChildren<ModularAvatarParameters>(true))
                    if (c.parameters != null && !MSVrcFury.IsEditorOnly(c.transform, avatar.transform))
                        foreach (var p in c.parameters)
                            if (!p.isPrefix && !string.IsNullOrEmpty(p.nameOrPrefix) && p.defaultValue != 0f && !merged.ContainsKey(p.nameOrPrefix))
                                merged.Add(p.nameOrPrefix, p.defaultValue);
                foreach (var src in sources)
                {
                    if (src.controller == null) continue;
                    foreach (var p in src.controller.parameters)
                    {
                        if (string.IsNullOrEmpty(p.name) || merged.ContainsKey(p.name)) continue;
                        merged.Add(p.name, p.type == AnimatorControllerParameterType.Float ? p.defaultFloat
                            : p.type == AnimatorControllerParameterType.Int ? p.defaultInt : p.defaultBool ? 1f : 0f);
                    }
                }
                return merged;
            }
        }

        static void KeepFx(string key, Transform target, Action<Transform> restoreOn)
        {
            if (!s_originals.ContainsKey(key)) s_originals[key] = new ValueRestore { target = target, restoreOn = restoreOn };
            s_fxTouched.Add(key);
        }

        static void KeepFxMpb(string key, Transform target, Action<Transform> restoreOn)
        {
            if (!s_originals.ContainsKey(key)) s_originals[key] = new ValueRestore { target = target, restoreOn = restoreOn, isMpb = true };
            s_fxTouched.Add(key);
        }

        static void RestoreFxOnly()
        {
            if (s_fxTouched.Count > 0)
            {
                foreach (var key in s_fxTouched)
                {
                    ValueRestore entry;
                    if (!s_originals.TryGetValue(key, out entry)) continue;
                    if (!entry.isMpb && entry.target != null && entry.restoreOn != null)
                    {
                        try { entry.restoreOn(entry.target); }
                        catch (Exception) { }
                    }
                    if (!s_driveTouched.Contains(key)) s_originals.Remove(key);
                }
                s_fxTouched.Clear();
            }
            ClearMpbDict(s_fxMpb);
        }

        static void RestoreDrivesOnly()
        {
            if (s_driveTouched.Count > 0)
            {
                foreach (var key in s_driveTouched)
                {
                    ValueRestore entry;
                    if (!s_originals.TryGetValue(key, out entry)) continue;
                    if (!entry.isMpb && entry.target != null && entry.restoreOn != null)
                    {
                        try { entry.restoreOn(entry.target); }
                        catch (Exception) { }
                    }
                    if (!s_fxTouched.Contains(key)) s_originals.Remove(key);
                }
                s_driveTouched.Clear();
            }
            s_activeDrives.Clear();
            ClearMpbDict(s_driveMpb);
        }

        static void ApplyFxPreview(VRCAvatarDescriptor avatar)
        {
            RestoreFxOnly();
            if (avatar == null || s_fxParams.Count == 0) { SceneView.RepaintAll(); return; }

            var sources = GatherLayerSources(avatar);
            var defaults = new FxDefaults(avatar, sources);
            foreach (var src in sources)
            {
                if (src.motion != null)
                {
                    if (MotionMentionsAny(src.motion, s_fxParams)) ApplyMotion(src.pathRoot, src.motion, null, defaults, null);
                    continue;
                }
                var ctrl = src.controller;
                var layers = ctrl != null ? ctrl.layers : null;
                if (layers == null) continue;
                for (int i = 0; i < layers.Length; i++)
                {
                    var layer = layers[i];
                    if (layer == null || layer.stateMachine == null) continue;
                    if (i > 0 && layer.defaultWeight <= 0f) continue;
                    if (!StateMachineMentionsAny(layer.stateMachine, s_fxParams)) continue;

                    AnimatorState activeState = EvaluateStateMachine(layer.stateMachine, defaults, ctrl);
                    if (activeState != null && activeState.motion != null)
                        ApplyMotion(src.pathRoot, activeState.motion, activeState, defaults, ctrl);
                }
            }
            SceneView.RepaintAll();
        }

        static List<LayerSource> GatherLayerSources(VRCAvatarDescriptor avatar)
        {
            var list = new List<LayerSource>();
            if (avatar.baseAnimationLayers != null)
            {
                foreach (var l in avatar.baseAnimationLayers)
                {
                    if (l.isDefault || l.type == VRCAvatarDescriptor.AnimLayerType.FX) continue;
                    var ac = l.animatorController as AnimatorController;
                    if (ac != null) list.Add(new LayerSource { controller = ac, pathRoot = avatar.transform });
                }
            }
            // MA puts these into one Direct tree in front of the other FX layers.
            foreach (var m in MacaronCore.MergeMotions(avatar.gameObject))
            {
                if (MSVrcFury.IsEditorOnly(m.transform, avatar.transform)) continue;
                var motion = MacaronCore.ReadMergeMotion(m);
                if (motion != null) list.Add(new LayerSource { motion = motion, pathRoot = MacaronCore.ResolveMergeAnimatorPathRoot(m, avatar.transform) });
            }
            if (avatar.baseAnimationLayers != null)
            {
                foreach (var l in avatar.baseAnimationLayers)
                {
                    if (l.isDefault || l.type != VRCAvatarDescriptor.AnimLayerType.FX) continue;
                    var ac = l.animatorController as AnimatorController;
                    if (ac != null) list.Add(new LayerSource { controller = ac, pathRoot = avatar.transform });
                }
            }
            if (avatar.specialAnimationLayers != null)
            {
                foreach (var l in avatar.specialAnimationLayers)
                {
                    if (l.isDefault) continue;
                    var ac = l.animatorController as AnimatorController;
                    if (ac != null) list.Add(new LayerSource { controller = ac, pathRoot = avatar.transform });
                }
            }
            foreach (var m in avatar.GetComponentsInChildren<ModularAvatarMergeAnimator>(true))
            {
                if (m == null || MSVrcFury.IsEditorOnly(m.transform, avatar.transform)) continue;   // MA merges those of hidden accessories too
                var ac = m.animator as AnimatorController;
                if (ac == null) continue;
                Transform root = avatar.transform;
                if (m.pathMode != MergeAnimatorPathMode.Absolute)
                {
                    var rel = m.relativePathRoot != null ? m.relativePathRoot.Get(m) : null;
                    root = rel != null ? rel.transform : m.transform;
                }
                list.Add(new LayerSource { controller = ac, pathRoot = root });
            }
            return list;
        }

        static bool StateMachineMentionsAny(AnimatorStateMachine sm, Dictionary<string, float> activeParams)
        {
            if (sm == null) return false;
            if (sm.anyStateTransitions != null)
                foreach (var t in sm.anyStateTransitions) if (t != null && ConditionsMentionAny(t.conditions, activeParams)) return true;
            if (sm.entryTransitions != null)
                foreach (var t in sm.entryTransitions) if (t != null && ConditionsMentionAny(t.conditions, activeParams)) return true;
            if (sm.states != null)
            {
                foreach (var cs in sm.states)
                {
                    var st = cs.state;
                    if (st == null) continue;
                    if (st.timeParameterActive && !string.IsNullOrEmpty(st.timeParameter) && activeParams.ContainsKey(st.timeParameter)) return true;
                    if (st.transitions != null)
                        foreach (var t in st.transitions) if (t != null && ConditionsMentionAny(t.conditions, activeParams)) return true;
                    if (MotionMentionsAny(st.motion, activeParams)) return true;
                }
            }
            if (sm.stateMachines != null)
                foreach (var sub in sm.stateMachines) if (StateMachineMentionsAny(sub.stateMachine, activeParams)) return true;
            return false;
        }

        static bool ConditionsMentionAny(AnimatorCondition[] conditions, Dictionary<string, float> activeParams)
        {
            if (conditions == null) return false;
            foreach (var c in conditions) if (!string.IsNullOrEmpty(c.parameter) && activeParams.ContainsKey(c.parameter)) return true;
            return false;
        }

        static bool MotionMentionsAny(Motion m, Dictionary<string, float> activeParams)
        {
            var tree = m as BlendTree;
            if (tree == null) return false;
            if (!string.IsNullOrEmpty(tree.blendParameter) && activeParams.ContainsKey(tree.blendParameter)) return true;
            if (tree.blendType != BlendTreeType.Simple1D && !string.IsNullOrEmpty(tree.blendParameterY) && activeParams.ContainsKey(tree.blendParameterY)) return true;
            if (tree.children != null)
            {
                foreach (var ch in tree.children)
                {
                    if (tree.blendType == BlendTreeType.Direct && !string.IsNullOrEmpty(ch.directBlendParameter) && activeParams.ContainsKey(ch.directBlendParameter)) return true;
                    if (MotionMentionsAny(ch.motion, activeParams)) return true;
                }
            }
            return false;
        }

        static AnimatorState EvaluateStateMachine(AnimatorStateMachine sm, FxDefaults defaults, AnimatorController ctrl)
        {
            AnimatorState cur = null;
            if (sm.entryTransitions != null)
            {
                foreach (var t in sm.entryTransitions)
                {
                    if (t != null && !t.isExit && t.conditions != null && t.conditions.Length > 0 && HoldsAll(t.conditions, defaults, ctrl))
                    {
                        cur = ResolveDestination(t, defaults, ctrl);
                        if (cur != null) break;
                    }
                }
            }
            if (cur == null) cur = sm.defaultState;

            if (sm.anyStateTransitions != null)
            {
                foreach (var t in sm.anyStateTransitions)
                {
                    if (t == null || t.isExit || t.conditions == null || t.conditions.Length == 0) continue;
                    if (!HoldsAll(t.conditions, defaults, ctrl)) continue;
                    var dst = ResolveDestination(t, defaults, ctrl);
                    if (dst != null && (dst != cur || t.canTransitionToSelf)) { cur = dst; break; }
                }
            }

            var visited = new HashSet<AnimatorState>();
            for (int step = 0; step < 8 && cur != null; step++)
            {
                if (!visited.Add(cur)) break;
                AnimatorState next = null;
                if (cur.transitions != null)
                {
                    foreach (var t in cur.transitions)
                    {
                        if (t == null || t.isExit || t.conditions == null || t.conditions.Length == 0) continue;
                        if (!HoldsAll(t.conditions, defaults, ctrl)) continue;
                        next = ResolveDestination(t, defaults, ctrl);
                        if (next != null) break;
                    }
                }
                if (next == null || next == cur) break;
                cur = next;
            }
            return cur;
        }

        static AnimatorState ResolveDestination(AnimatorTransitionBase t, FxDefaults defaults, AnimatorController ctrl)
        {
            if (t.destinationState != null) return t.destinationState;
            if (t.destinationStateMachine != null) return EvaluateStateMachine(t.destinationStateMachine, defaults, ctrl);
            return null;
        }

        static bool HoldsAll(AnimatorCondition[] conditions, FxDefaults defaults, AnimatorController ctrl)
        {
            if (conditions == null || conditions.Length == 0) return false;
            foreach (var c in conditions)
            {
                if (string.IsNullOrEmpty(c.parameter)) continue;
                float v = defaults.Get(ctrl, c.parameter);
                bool ok;
                switch (c.mode)
                {
                    case AnimatorConditionMode.If: ok = v > 0.5f; break;
                    case AnimatorConditionMode.IfNot: ok = v <= 0.5f; break;
                    case AnimatorConditionMode.Equals: ok = Mathf.RoundToInt(v) == Mathf.RoundToInt(c.threshold); break;
                    case AnimatorConditionMode.NotEqual: ok = Mathf.RoundToInt(v) != Mathf.RoundToInt(c.threshold); break;
                    case AnimatorConditionMode.Greater: ok = v > c.threshold; break;
                    case AnimatorConditionMode.Less: ok = v < c.threshold; break;
                    default: ok = true; break;
                }
                if (!ok) return false;
            }
            return true;
        }

        static void ApplyMotion(Transform pathRoot, Motion motion, AnimatorState state, FxDefaults defaults, AnimatorController ctrl)
        {
            var clip = motion as AnimationClip;
            if (clip != null)
            {
                float t = state != null && state.timeParameterActive && !string.IsNullOrEmpty(state.timeParameter)
                    ? Mathf.Clamp01(defaults.Get(ctrl, state.timeParameter)) * clip.length
                    : clip.length;
                ApplyClip(pathRoot, clip, t);
                return;
            }
            var tree = motion as BlendTree;
            if (tree == null || tree.children == null || tree.children.Length == 0) return;

            var children = tree.children;
            if (tree.blendType == BlendTreeType.Simple1D)
            {
                float p = defaults.Get(ctrl, tree.blendParameter);
                var sorted = new List<ChildMotion>(children);
                sorted.Sort((a, b) => a.threshold.CompareTo(b.threshold));
                if (sorted.Count == 1 || p <= sorted[0].threshold)
                {
                    if (sorted[0].motion != null) ApplyMotion(pathRoot, sorted[0].motion, state, defaults, ctrl);
                    return;
                }
                int last = sorted.Count - 1;
                if (p >= sorted[last].threshold)
                {
                    if (sorted[last].motion != null) ApplyMotion(pathRoot, sorted[last].motion, state, defaults, ctrl);
                    return;
                }
                for (int i = 0; i < last; i++)
                {
                    if (p <= sorted[i + 1].threshold)
                    {
                        float span = sorted[i + 1].threshold - sorted[i].threshold;
                        float wB = span > 1e-5f ? Mathf.Clamp01((p - sorted[i].threshold) / span) : 1f;
                        if (wB <= 0.001f || wB >= 0.999f)   // one motion alone: also its material swaps, or a tree inside
                        {
                            var only = (wB >= 0.999f ? sorted[i + 1] : sorted[i]).motion;
                            if (only != null) ApplyMotion(pathRoot, only, state, defaults, ctrl);
                            return;
                        }
                        ApplyBlendedPair(pathRoot, sorted[i].motion, 1f - wB, sorted[i + 1].motion, wB, state, defaults, ctrl);
                        return;
                    }
                }
                return;
            }
            if (tree.blendType == BlendTreeType.Direct)
            {
                foreach (var ch in children)
                {
                    if (ch.motion == null) continue;
                    float w = !string.IsNullOrEmpty(ch.directBlendParameter) ? defaults.Get(ctrl, ch.directBlendParameter) : 1f;
                    if (w > 0.001f)
                    {
                        var dc = ch.motion as AnimationClip;
                        if (dc != null && w < 0.999f) ApplyClipWeighted(pathRoot, dc, dc.length, Mathf.Clamp01(w));
                        else ApplyMotion(pathRoot, ch.motion, state, defaults, ctrl);
                    }
                }
                return;
            }
            // 2D blend tree: nearest child by Euclidean distance
            float px = defaults.Get(ctrl, tree.blendParameter);
            float py = defaults.Get(ctrl, tree.blendParameterY);
            Vector2 targetPos = new Vector2(px, py);
            int bestIdx = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i].motion == null) continue;
                float d = (children[i].position - targetPos).sqrMagnitude;
                if (d < bestDist) { bestDist = d; bestIdx = i; }
            }
            if (bestIdx >= 0) ApplyMotion(pathRoot, children[bestIdx].motion, state, defaults, ctrl);
        }

        static void ApplyBlendedPair(Transform pathRoot, Motion mA, float wA, Motion mB, float wB, AnimatorState state, FxDefaults defaults, AnimatorController ctrl)
        {
            var cA = mA as AnimationClip;
            var cB = mB as AnimationClip;
            if (cA == null && cB == null)
            {
                Motion pick = wB >= wA ? mB : mA;
                if (pick != null) ApplyMotion(pathRoot, pick, state, defaults, ctrl);
                return;
            }
            if (cA == null) { ApplyClipWeighted(pathRoot, cB, cB.length, wB); return; }
            if (cB == null) { ApplyClipWeighted(pathRoot, cA, cA.length, wA); return; }

            var bindingsA = AnimationUtility.GetCurveBindings(cA);
            var bindingsB = AnimationUtility.GetCurveBindings(cB);
            var map = new Dictionary<string, EditorCurveBinding>();
            var valA = new Dictionary<string, float>();
            var valB = new Dictionary<string, float>();
            foreach (var b in bindingsA)
            {
                var cv = AnimationUtility.GetEditorCurve(cA, b);
                if (cv == null || cv.length == 0) continue;
                string k = b.path + "|" + b.type.FullName + "|" + b.propertyName;
                map[k] = b;
                valA[k] = cv.Evaluate(cA.length);
            }
            foreach (var b in bindingsB)
            {
                var cv = AnimationUtility.GetEditorCurve(cB, b);
                if (cv == null || cv.length == 0) continue;
                string k = b.path + "|" + b.type.FullName + "|" + b.propertyName;
                map[k] = b;
                valB[k] = cv.Evaluate(cB.length);
            }
            var merged = new Dictionary<Transform, Dictionary<string, float>>();
            var bindingsByKey = new Dictionary<string, EditorCurveBinding>();
            foreach (var kv in map)
            {
                var b = kv.Value;
                Transform t = string.IsNullOrEmpty(b.path) ? pathRoot : pathRoot.Find(b.path);
                if (t == null) continue;
                float orig = ReadCurrentCurveValue(t, b);
                float aVal = valA.ContainsKey(kv.Key) ? valA[kv.Key] : orig;
                float bVal = valB.ContainsKey(kv.Key) ? valB[kv.Key] : orig;
                ApplyCurveValue(t, b, aVal * wA + bVal * wB, merged, bindingsByKey);
            }
            FlushTransformAndMaterialCurves(merged, bindingsByKey);
        }

        static void ApplyClipWeighted(Transform pathRoot, AnimationClip clip, float sampleTime, float weight)
        {
            if (weight <= 0.001f) return;
            var merged = new Dictionary<Transform, Dictionary<string, float>>();
            var bindingsByKey = new Dictionary<string, EditorCurveBinding>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                var cv = AnimationUtility.GetEditorCurve(clip, b);
                if (cv == null || cv.length == 0) continue;
                Transform t = string.IsNullOrEmpty(b.path) ? pathRoot : pathRoot.Find(b.path);
                if (t == null) continue;
                float orig = ReadCurrentCurveValue(t, b);
                float targetVal = cv.Evaluate(sampleTime);
                ApplyCurveValue(t, b, Mathf.Lerp(orig, targetVal, weight), merged, bindingsByKey);
            }
            FlushTransformAndMaterialCurves(merged, bindingsByKey);
        }

        static void ApplyClip(Transform pathRoot, AnimationClip clip, float sampleTime)
        {
            if (pathRoot == null || clip == null) return;
            var merged = new Dictionary<Transform, Dictionary<string, float>>();
            var bindingsByKey = new Dictionary<string, EditorCurveBinding>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                var cv = AnimationUtility.GetEditorCurve(clip, b);
                if (cv == null || cv.length == 0) continue;
                Transform t = string.IsNullOrEmpty(b.path) ? pathRoot : pathRoot.Find(b.path);
                if (t == null) continue;
                ApplyCurveValue(t, b, cv.Evaluate(sampleTime), merged, bindingsByKey);
            }
            FlushTransformAndMaterialCurves(merged, bindingsByKey);

            foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                if (!typeof(Renderer).IsAssignableFrom(b.type)) continue;
                if (!b.propertyName.StartsWith("m_Materials.Array.data[")) continue;
                Transform t = string.IsNullOrEmpty(b.path) ? pathRoot : pathRoot.Find(b.path);
                if (t == null) continue;
                var r = t.GetComponent(b.type) as Renderer;
                if (r == null) continue;
                int slotIdx;
                string numStr = b.propertyName.Substring("m_Materials.Array.data[".Length).TrimEnd(']');
                if (!int.TryParse(numStr, out slotIdx) || slotIdx < 0) continue;
                var kfs = AnimationUtility.GetObjectReferenceCurve(clip, b);
                var mat = PickObjectRef<Material>(kfs, sampleTime);
                if (mat == null) continue;

                var origMats = (Material[])r.sharedMaterials.Clone();
                Type rType = r.GetType();
                KeepFx(r.GetInstanceID() + "|mats", t, tr =>
                {
                    var rr = tr.GetComponent(rType) as Renderer;
                    if (rr != null) rr.sharedMaterials = origMats;
                });
                var nextMats = r.sharedMaterials;
                if (slotIdx < nextMats.Length)
                {
                    nextMats[slotIdx] = mat;
                    r.sharedMaterials = nextMats;
                }
            }
        }

        static T PickObjectRef<T>(ObjectReferenceKeyframe[] kfs, float sampleTime) where T : Object
        {
            if (kfs == null || kfs.Length == 0) return null;
            Object chosen = kfs[0].value;
            for (int i = 0; i < kfs.Length; i++)
            {
                if (kfs[i].time <= sampleTime + 1e-4f) chosen = kfs[i].value;
                else break;
            }
            return chosen as T;
        }

        static float ReadCurrentCurveValue(Transform t, EditorCurveBinding b)
        {
            if (b.type == typeof(GameObject) && b.propertyName == "m_IsActive") return t.gameObject.activeSelf ? 1f : 0f;
            if (b.type == typeof(SkinnedMeshRenderer) && b.propertyName.StartsWith("blendShape."))
            {
                var smr = t.GetComponent<SkinnedMeshRenderer>();
                if (smr != null && smr.sharedMesh != null)
                {
                    int idx = smr.sharedMesh.GetBlendShapeIndex(b.propertyName.Substring("blendShape.".Length));
                    if (idx >= 0) return smr.GetBlendShapeWeight(idx);
                }
            }
            if (typeof(Renderer).IsAssignableFrom(b.type) && b.propertyName == "m_Enabled")
            {
                var r = t.GetComponent(b.type) as Renderer;
                if (r != null) return r.enabled ? 1f : 0f;
            }
            if (b.type == typeof(Transform))
            {
                switch (b.propertyName)
                {
                    case "m_LocalPosition.x": return t.localPosition.x;
                    case "m_LocalPosition.y": return t.localPosition.y;
                    case "m_LocalPosition.z": return t.localPosition.z;
                    case "m_LocalScale.x": return t.localScale.x;
                    case "m_LocalScale.y": return t.localScale.y;
                    case "m_LocalScale.z": return t.localScale.z;
                    case "localEulerAnglesRaw.x": case "m_LocalEulerAngles.x": return t.localEulerAngles.x;
                    case "localEulerAnglesRaw.y": case "m_LocalEulerAngles.y": return t.localEulerAngles.y;
                    case "localEulerAnglesRaw.z": case "m_LocalEulerAngles.z": return t.localEulerAngles.z;
                    case "m_LocalRotation.x": return t.localRotation.x;
                    case "m_LocalRotation.y": return t.localRotation.y;
                    case "m_LocalRotation.z": return t.localRotation.z;
                    case "m_LocalRotation.w": return t.localRotation.w;
                }
            }
            if (typeof(Renderer).IsAssignableFrom(b.type) && b.propertyName.StartsWith("material."))
            {
                var r = t.GetComponent(b.type) as Renderer;
                string prop = b.propertyName.Substring("material.".Length);
                int dot = prop.LastIndexOf('.');
                int channel = dot > 0 && dot == prop.Length - 2 ? "xyzwrgba".IndexOf(prop[dot + 1]) & 3 : -1;
                if (channel >= 0) prop = prop.Substring(0, dot);
                if (r != null)
                    foreach (var m in r.sharedMaterials)
                        if (m != null && m.HasProperty(prop)) return channel >= 0 ? m.GetVector(prop)[channel] : m.GetFloat(prop);
            }
            return 0f;
        }

        static void ApplyCurveValue(Transform t, EditorCurveBinding b, float val,
            Dictionary<Transform, Dictionary<string, float>> deferred, Dictionary<string, EditorCurveBinding> deferredBindings)
        {
            if (b.type == typeof(GameObject) && b.propertyName == "m_IsActive")
            {
                var go = t.gameObject;
                bool was = go.activeSelf;
                KeepFx(go.GetInstanceID() + "|active", t, tr => { if (tr != null) tr.gameObject.SetActive(was); });
                go.SetActive(val > 0.5f);
                return;
            }
            if (b.type == typeof(SkinnedMeshRenderer) && b.propertyName.StartsWith("blendShape."))
            {
                var smr = t.GetComponent<SkinnedMeshRenderer>();
                if (smr == null || smr.sharedMesh == null) return;
                string shape = b.propertyName.Substring("blendShape.".Length);
                int idx = smr.sharedMesh.GetBlendShapeIndex(shape);
                if (idx < 0) return;
                float was = smr.GetBlendShapeWeight(idx);
                KeepFx(smr.GetInstanceID() + "|bs|" + shape, t, tr =>
                {
                    var s = tr.GetComponent<SkinnedMeshRenderer>();
                    if (s != null && s.sharedMesh != null)
                    {
                        int ii = s.sharedMesh.GetBlendShapeIndex(shape);
                        if (ii >= 0) s.SetBlendShapeWeight(ii, was);
                    }
                });
                smr.SetBlendShapeWeight(idx, val);
                return;
            }
            if (typeof(Renderer).IsAssignableFrom(b.type) && b.propertyName == "m_Enabled")
            {
                var r = t.GetComponent(b.type) as Renderer;
                if (r == null) return;
                bool was = r.enabled;
                Type rType = r.GetType();
                KeepFx(r.GetInstanceID() + "|renabled", t, tr =>
                {
                    var rr = tr.GetComponent(rType) as Renderer;
                    if (rr != null) rr.enabled = was;
                });
                r.enabled = val > 0.5f;
                return;
            }
            if (b.type == typeof(Transform) || (typeof(Renderer).IsAssignableFrom(b.type) && b.propertyName.StartsWith("material.")))
            {
                Dictionary<string, float> map;
                if (!deferred.TryGetValue(t, out map)) deferred[t] = map = new Dictionary<string, float>();
                string dk = b.type.FullName + "|" + b.propertyName;
                map[dk] = val;
                deferredBindings[dk] = b;
            }
        }

        static void FlushTransformAndMaterialCurves(Dictionary<Transform, Dictionary<string, float>> deferred, Dictionary<string, EditorCurveBinding> deferredBindings)
        {
            foreach (var kv in deferred)
            {
                Transform t = kv.Key;
                var map = kv.Value;
                if (t == null) continue;

                // Transform channels
                bool hasPos = map.ContainsKey(typeof(Transform).FullName + "|m_LocalPosition.x") || map.ContainsKey(typeof(Transform).FullName + "|m_LocalPosition.y") || map.ContainsKey(typeof(Transform).FullName + "|m_LocalPosition.z");
                if (hasPos)
                {
                    Vector3 was = t.localPosition;
                    KeepFx(t.GetInstanceID() + "|pos", t, tr => { tr.localPosition = was; });
                    Vector3 p = t.localPosition;
                    string tf = typeof(Transform).FullName;
                    if (map.ContainsKey(tf + "|m_LocalPosition.x")) p.x = map[tf + "|m_LocalPosition.x"];
                    if (map.ContainsKey(tf + "|m_LocalPosition.y")) p.y = map[tf + "|m_LocalPosition.y"];
                    if (map.ContainsKey(tf + "|m_LocalPosition.z")) p.z = map[tf + "|m_LocalPosition.z"];
                    t.localPosition = p;
                }
                bool hasScale = map.ContainsKey(typeof(Transform).FullName + "|m_LocalScale.x") || map.ContainsKey(typeof(Transform).FullName + "|m_LocalScale.y") || map.ContainsKey(typeof(Transform).FullName + "|m_LocalScale.z");
                if (hasScale)
                {
                    Vector3 was = t.localScale;
                    KeepFx(t.GetInstanceID() + "|scale", t, tr => { tr.localScale = was; });
                    Vector3 s = t.localScale;
                    string tf = typeof(Transform).FullName;
                    if (map.ContainsKey(tf + "|m_LocalScale.x")) s.x = map[tf + "|m_LocalScale.x"];
                    if (map.ContainsKey(tf + "|m_LocalScale.y")) s.y = map[tf + "|m_LocalScale.y"];
                    if (map.ContainsKey(tf + "|m_LocalScale.z")) s.z = map[tf + "|m_LocalScale.z"];
                    t.localScale = s;
                }
                string tfn = typeof(Transform).FullName;
                bool hasEuler = map.ContainsKey(tfn + "|localEulerAnglesRaw.x") || map.ContainsKey(tfn + "|localEulerAnglesRaw.y") || map.ContainsKey(tfn + "|localEulerAnglesRaw.z")
                    || map.ContainsKey(tfn + "|m_LocalEulerAngles.x") || map.ContainsKey(tfn + "|m_LocalEulerAngles.y") || map.ContainsKey(tfn + "|m_LocalEulerAngles.z");
                bool hasQuat = map.ContainsKey(tfn + "|m_LocalRotation.x") || map.ContainsKey(tfn + "|m_LocalRotation.y") || map.ContainsKey(tfn + "|m_LocalRotation.z") || map.ContainsKey(tfn + "|m_LocalRotation.w");
                if (hasEuler || hasQuat)
                {
                    Quaternion was = t.localRotation;
                    KeepFx(t.GetInstanceID() + "|rot", t, tr => { tr.localRotation = was; });
                    if (hasEuler)
                    {
                        Vector3 e = t.localEulerAngles;
                        if (map.ContainsKey(tfn + "|localEulerAnglesRaw.x")) e.x = map[tfn + "|localEulerAnglesRaw.x"]; else if (map.ContainsKey(tfn + "|m_LocalEulerAngles.x")) e.x = map[tfn + "|m_LocalEulerAngles.x"];
                        if (map.ContainsKey(tfn + "|localEulerAnglesRaw.y")) e.y = map[tfn + "|localEulerAnglesRaw.y"]; else if (map.ContainsKey(tfn + "|m_LocalEulerAngles.y")) e.y = map[tfn + "|m_LocalEulerAngles.y"];
                        if (map.ContainsKey(tfn + "|localEulerAnglesRaw.z")) e.z = map[tfn + "|localEulerAnglesRaw.z"]; else if (map.ContainsKey(tfn + "|m_LocalEulerAngles.z")) e.z = map[tfn + "|m_LocalEulerAngles.z"];
                        t.localEulerAngles = e;
                    }
                    else
                    {
                        Quaternion q = t.localRotation;
                        if (map.ContainsKey(tfn + "|m_LocalRotation.x")) q.x = map[tfn + "|m_LocalRotation.x"];
                        if (map.ContainsKey(tfn + "|m_LocalRotation.y")) q.y = map[tfn + "|m_LocalRotation.y"];
                        if (map.ContainsKey(tfn + "|m_LocalRotation.z")) q.z = map[tfn + "|m_LocalRotation.z"];
                        if (map.ContainsKey(tfn + "|m_LocalRotation.w")) q.w = map[tfn + "|m_LocalRotation.w"];
                        t.localRotation = q;
                    }
                }

                // Renderer material.* curves (via MaterialPropertyBlock so material assets stay clean)
                var matColors = new Dictionary<string, Vector4>();
                var matFloats = new Dictionary<string, float>();
                Renderer targetRenderer = null;
                foreach (var entry in map)
                {
                    EditorCurveBinding b;
                    if (!deferredBindings.TryGetValue(entry.Key, out b)) continue;
                    if (!typeof(Renderer).IsAssignableFrom(b.type) || !b.propertyName.StartsWith("material.")) continue;
                    if (targetRenderer == null) targetRenderer = t.GetComponent(b.type) as Renderer;
                    if (targetRenderer == null) continue;
                    string prop = b.propertyName.Substring("material.".Length);
                    int dot = prop.LastIndexOf('.');
                    if (dot > 0 && dot == prop.Length - 2)
                    {
                        string baseProp = prop.Substring(0, dot);
                        char ch = prop[dot + 1];
                        Vector4 vec;
                        if (!matColors.TryGetValue(baseProp, out vec))
                        {
                            var shared = targetRenderer.sharedMaterial;
                            if (shared != null && shared.HasProperty(baseProp)) vec = shared.GetVector(baseProp);
                            else
                            {
                                var mats = targetRenderer.sharedMaterials;
                                if (mats != null)
                                {
                                    for (int mi = 0; mi < mats.Length; mi++)
                                    {
                                        if (mats[mi] != null && mats[mi].HasProperty(baseProp))
                                        {
                                            vec = mats[mi].GetVector(baseProp);
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                        if (ch == 'r' || ch == 'x') vec.x = entry.Value;
                        else if (ch == 'g' || ch == 'y') vec.y = entry.Value;
                        else if (ch == 'b' || ch == 'z') vec.z = entry.Value;
                        else if (ch == 'a' || ch == 'w') vec.w = entry.Value;
                        matColors[baseProp] = vec;
                    }
                    else
                    {
                        matFloats[prop] = entry.Value;
                    }
                }
                if (targetRenderer != null && (matColors.Count > 0 || matFloats.Count > 0))
                {
                    int rId = targetRenderer.GetInstanceID();
                    Type rType = targetRenderer.GetType();
                    KeepFxMpb(rId + "|fxmpb", t, tr => RemoveMpbLayerOnTransform(tr, rType));
                    MpbProps props = GetOrCreateMpbProps(s_fxMpb, rId, targetRenderer);
                    foreach (var mc in matColors) props.SetVector(mc.Key, mc.Value);
                    foreach (var mf in matFloats) props.SetFloat(mf.Key, mf.Value);
                    SyncMpbLayer(targetRenderer);
                }
            }
        }

        /// <summary>Is this toggle on in the preview (its Default flag).</summary>
        public static bool IsOn(ModularAvatarMenuItem item)
        {
            return item != null && item.isDefault;
        }

        public static void SetToggle(ModularAvatarMenuItem item, bool on, VRCAvatarDescriptor avatar)
        {
            if (item == null || item.Control == null) return;
            string param = item.Control.parameter != null ? item.Control.parameter.name : "";
            if (on && !string.IsNullOrEmpty(param) && avatar != null)
            {
                // Same parameter = exclusive group: only one may be the default.
                foreach (var other in avatar.GetComponentsInChildren<ModularAvatarMenuItem>(true))
                {
                    if (other == item || other.Control == null || other.Control.parameter == null || other.Control.parameter.name != param) continue;
                    Set(other, false);
                }
            }
            Set(item, on);
        }

        static void Set(ModularAvatarMenuItem item, bool value)
        {
            if (s_suspended)
            {
                s_suspendedSavedValues[item] = value;
                return;
            }
            if (item.isDefault == value) return;
            if (!s_saved.ContainsKey(item)) s_saved[item] = item.isDefault;
            item.isDefault = value;
            EditorUtility.SetDirty(item);
            SceneView.RepaintAll();
        }

        /// <summary>Plays one of Menu Studio's own clips on the avatar at a time (0..1).</summary>
        public static void Sample(GameObject avatarRoot, AnimationClip clip, float time)
        {
            if (avatarRoot == null || clip == null) return;
            if (s_suspended)
            {
                if (s_suspendedClip != null && s_suspendedClip != clip) UnityEngine.Object.DestroyImmediate(s_suspendedClip);
                s_suspendedSampleRoot = avatarRoot;
                s_suspendedClip = clip;
                s_suspendedTime = time;
                return;
            }
            if (s_clip != null && s_clip != clip) UnityEngine.Object.DestroyImmediate(s_clip);
            s_sampleRoot = avatarRoot;
            s_clip = clip;
            s_time = time;
            if (!AnimationMode.InAnimationMode())
            {
                AnimationMode.StartAnimationMode();
                s_ownsAnimationMode = true;
            }
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(s_sampleRoot, s_clip, s_time * MSAnim.ClipLength);
            AnimationMode.EndSampling();
            SceneView.RepaintAll();
        }

        public static void StopSampling()
        {
            s_suspendedDrives.Clear();
            if (s_suspendedClip != null) UnityEngine.Object.DestroyImmediate(s_suspendedClip);
            s_suspendedClip = null;
            s_suspendedSampleRoot = null;
            RestoreDrivesOnly();
            if (s_ownsAnimationMode && AnimationMode.InAnimationMode())
            {
                AnimationMode.StopAnimationMode();
                s_ownsAnimationMode = false;
            }
            if (s_clip != null) UnityEngine.Object.DestroyImmediate(s_clip);
            s_clip = null;
            s_sampleRoot = null;
            SceneView.RepaintAll();
        }

        /// <summary>Puts every flipped Default flag and FX preview state back and stops sampling.</summary>
        public static void EndAll()
        {
            s_suspended = false;
            s_suspendedSavedValues.Clear();
            s_suspendedDrives.Clear();
            if (s_suspendedClip != null) UnityEngine.Object.DestroyImmediate(s_suspendedClip);
            s_suspendedClip = null;
            s_suspendedSampleRoot = null;

            RestoreFxOnly();
            s_fxParams.Clear();
            s_fxAvatar = null;
            s_driveParams.Clear();
            s_driveParamAvatar = null;
            foreach (var kv in s_saved)
            {
                if (kv.Key == null) continue;
                kv.Key.isDefault = kv.Value;
                EditorUtility.SetDirty(kv.Key);
            }
            s_saved.Clear();
            StopSampling();
            if (s_originals.Count > 0)
            {
                foreach (var entry in s_originals.Values)
                {
                    if (entry.isMpb || entry.target == null || entry.restoreOn == null) continue;
                    try { entry.restoreOn(entry.target); }
                    catch (Exception) { }
                }
                s_originals.Clear();
            }
            s_fxMpb.Clear();
            s_driveMpb.Clear();
            s_mpbRenderers.Clear();
            MacaronPreviewCoordinator.ClearPropertyBlockLayer(MpbLayerId);
            if (Ended != null) Ended();
        }
    }

    /// <summary>Ends Menu Studio preview before VRChat builds or uploads the avatar.</summary>
    public sealed class MenuStudioPreviewBuildGuard : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder { get { return -13000; } }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            try
            {
                MSPreview.RestoreOnBuild(avatarGameObject);
                MSPreview.EndAll();
            }
            catch (Exception e) { Debug.LogWarning("[lilMCR Menu Studio] Preview build guard: " + e.Message); }
            return true;
        }
    }
}
