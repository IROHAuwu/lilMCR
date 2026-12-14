using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace liltoon_MCR.NeckSeam
{
    /// <summary>
    /// Scene preview: swaps the renderers' materials / mesh / bones for unsaved preview objects and puts the
    /// originals back. Never records Undo. While another lilMCR tool window that writes materials or meshes has focus
    /// the originals are put back (so that tool works on the real assets), and the preview comes back afterwards
    /// unless that tool changed the renderer, in which case the preview is dropped.
    /// </summary>
    [InitializeOnLoad]
    internal static class NeckLive
    {
        sealed class Saved
        {
            public SkinnedMeshRenderer Renderer;
            public Material[] Materials;
            public Mesh Mesh;
            public Transform[] Bones;
            public Material[] ShownMaterials;
            public Mesh ShownMesh;
            public Transform[] ShownBones;
        }

        static readonly List<Saved> saved = new List<Saved>();
        static Dictionary<SkinnedMeshRenderer, (Material[] materials, Mesh mesh, Transform[] bones)> shown;
        static Dictionary<SkinnedMeshRenderer, (Material[] materials, Mesh mesh, Transform[] bones)> afterSave;
        static bool suspended;
        static bool suspendedForTool;

        /// <summary>Raised when the preview was dropped because something else changed a previewed renderer.</summary>
        internal static event Action Dropped;

        // Windows (by type name) that write materials or meshes of the avatar.
        static readonly HashSet<string> MaterialTools = new HashSet<string>
        {
            "MacaronConverter", "MacaronBatchEditor", "MacaronWorldShadow", "LilMCRPcssWindow", "LilMCRPcssBatch",
            "UvMaskWindow", "CCWindow", "MeshEditorWindow", "EdgeFadeWindow"
        };

        internal static bool Active => saved.Count > 0;

        static NeckLive()
        {
            EditorSceneManager.sceneSaving += (scene, path) =>
            {
                if (!Active) return;
                afterSave = shown;
                Restore();
            };
            EditorSceneManager.sceneSaved += scene =>
            {
                var again = afterSave;
                afterSave = null;
                if (again != null) Show(again);
            };
            PrefabStage.prefabSaving += go =>
            {
                if (!Active) return;
                afterSave = shown;
                Restore();
            };
            PrefabStage.prefabSaved += go =>
            {
                var again = afterSave;
                afterSave = null;
                if (again != null) Show(again);
            };
            EditorApplication.playModeStateChanged += state => { if (state == PlayModeStateChange.ExitingEditMode) Restore(); };
            AssemblyReloadEvents.beforeAssemblyReload += Restore;
            EditorApplication.quitting += Restore;
            EditorApplication.update += Watch;
            EditorApplication.hierarchyChanged += () => { if (Active) RestoreStrays(true); };
        }

        internal static void Show(Dictionary<SkinnedMeshRenderer, (Material[] materials, Mesh mesh, Transform[] bones)> wanted)
        {
            Restore();
            if (wanted == null) return;
            foreach (var pair in wanted)
            {
                var r = pair.Key;
                if (!r) continue;
                var s = new Saved { Renderer = r, Materials = r.sharedMaterials, Mesh = r.sharedMesh, Bones = r.bones };
                if (pair.Value.materials != null) r.sharedMaterials = pair.Value.materials;
                if (pair.Value.bones != null) r.bones = pair.Value.bones;
                if (pair.Value.mesh) r.sharedMesh = pair.Value.mesh;
                s.ShownMaterials = r.sharedMaterials;
                s.ShownMesh = r.sharedMesh;
                s.ShownBones = r.bones;
                saved.Add(s);
            }
            shown = wanted;
            suspended = suspendedForTool = false;
            SceneView.RepaintAll();
        }

        internal static void Restore()
        {
            if (saved.Count == 0) return;
            if (!suspended) foreach (var s in saved) PutBack(s);
            RestoreStrays(false);
            saved.Clear();
            shown = null;
            suspended = suspendedForTool = false;
            SceneView.RepaintAll();
        }

        // Puts the originals back, but only what still shows the preview: a slot / mesh someone else changed meanwhile
        // keeps that change.
        static void PutBack(Saved s)
        {
            var r = s.Renderer;
            if (!r) return;
            var mats = r.sharedMaterials;
            bool touched = false;
            for (int i = 0; i < mats.Length && i < s.ShownMaterials.Length; i++)
            {
                if (mats[i] != s.ShownMaterials[i] || mats[i] == (i < s.Materials.Length ? s.Materials[i] : null)) continue;
                if (i < s.Materials.Length) { mats[i] = s.Materials[i]; touched = true; }
            }
            if (touched) r.sharedMaterials = mats;
            if (r.sharedMesh == s.ShownMesh && s.ShownMesh != s.Mesh) r.sharedMesh = s.Mesh;
            // A tool can edit bones independently of the mesh. Only undo our own override.
            if (r.sharedMesh == s.Mesh && SameBones(r.bones, s.ShownBones) && !SameBones(s.Bones, s.ShownBones)) r.bones = s.Bones;
        }

        static bool Showing(Saved s)
        {
            var r = s.Renderer;
            return r && r.sharedMesh == s.ShownMesh && SameMaterials(r.sharedMaterials, s.ShownMaterials)
                && SameBones(r.bones, s.ShownBones);
        }

        static bool Original(Saved s)
        {
            var r = s.Renderer;
            return !r || (r.sharedMesh == s.Mesh && SameMaterials(r.sharedMaterials, s.Materials)
                && SameBones(r.bones, s.Bones));
        }

        static void Suspend()
        {
            if (suspended || saved.Count == 0) return;
            foreach (var s in saved) PutBack(s);
            suspended = true;
            SceneView.RepaintAll();
        }

        static void Resume()
        {
            if (!suspended) return;
            suspended = false;
            foreach (var s in saved) if (!Original(s)) { Drop(); return; }
            foreach (var s in saved)
            {
                var r = s.Renderer;
                if (!r) continue;
                r.sharedMaterials = s.ShownMaterials;
                r.sharedMesh = s.ShownMesh;
                r.bones = s.ShownBones;
            }
            SceneView.RepaintAll();
        }

        static void Drop()
        {
            if (!suspended) foreach (var s in saved) PutBack(s);
            RestoreStrays(false);
            saved.Clear();
            shown = null;
            suspended = suspendedForTool = false;
            SceneView.RepaintAll();
            Dropped?.Invoke();
        }

        static void Watch()
        {
            if (saved.Count == 0) return;
            var w = EditorWindow.focusedWindow;
            bool tool = w != null && MaterialTools.Contains(w.GetType().Name);
            if (tool && !suspended) { Suspend(); suspendedForTool = true; }
            else if (!tool && suspendedForTool) { suspendedForTool = false; Resume(); }
            else if (!suspended)
                foreach (var s in saved)
                    if (s.Renderer && !Showing(s)) { Drop(); return; }
        }

        static bool SameMaterials(Material[] a, Material[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static bool SameBones(Transform[] a, Transform[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static Saved Find(SkinnedMeshRenderer r)
        {
            foreach (var s in saved) if (s.Renderer == r) return s;
            return null;
        }

        internal static Material OriginalMaterial(SkinnedMeshRenderer r, int slot)
        {
            if (!r) return null;
            var s = Find(r);
            var mesh = s != null ? s.Mesh : r.sharedMesh;
            var mats = s != null ? s.Materials : r.sharedMaterials;
            if (!mesh || slot < 0 || slot >= mesh.subMeshCount || slot >= mats.Length) return null;
            return mats[slot];
        }

        internal static Mesh OriginalMesh(SkinnedMeshRenderer r)
        {
            if (!r) return null;
            var s = Find(r);
            return s != null ? s.Mesh : r.sharedMesh;
        }

        internal static Material[] OriginalMaterials(SkinnedMeshRenderer r)
        {
            if (!r) return null;
            var s = Find(r);
            return s != null ? s.Materials : r.sharedMaterials;
        }

        static void BuildPreviewRestoreMaps(out Dictionary<Material, Material> matMap, out Dictionary<Mesh, Saved> meshMap)
        {
            matMap = new Dictionary<Material, Material>();
            meshMap = new Dictionary<Mesh, Saved>();
            foreach (var s in saved)
            {
                if (s.ShownMaterials != null && s.Materials != null)
                {
                    for (int i = 0; i < s.ShownMaterials.Length && i < s.Materials.Length; i++)
                    {
                        if (s.ShownMaterials[i] != null && s.ShownMaterials[i] != s.Materials[i])
                            matMap[s.ShownMaterials[i]] = s.Materials[i];
                    }
                }
                if (s.ShownMesh != null && s.ShownMesh != s.Mesh)
                    meshMap[s.ShownMesh] = s;
            }
        }

        static int RestoreRenderersFromMaps(IEnumerable<Renderer> renderers, HashSet<SkinnedMeshRenderer> skip,
            Dictionary<Material, Material> matMap, Dictionary<Mesh, Saved> meshMap)
        {
            int restored = 0;
            foreach (var r in renderers)
            {
                if (!r) continue;
                if (skip != null && r is SkinnedMeshRenderer ownSmr && skip.Contains(ownSmr)) continue;
                bool changed = false;
                if (matMap.Count > 0)
                {
                    var mats = r.sharedMaterials;
                    bool matChanged = false;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] != null && matMap.TryGetValue(mats[i], out var orig))
                        {
                            mats[i] = orig;
                            matChanged = true;
                        }
                    }
                    if (matChanged) { r.sharedMaterials = mats; changed = true; }
                }
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null && meshMap.TryGetValue(smr.sharedMesh, out var entry))
                {
                    smr.sharedMesh = entry.Mesh;
                    // NeckMesh only appends extra bones at the end; trim clone bones back to original prefix length.
                    var curBones = smr.bones;
                    if (entry.Bones != null && curBones != null && entry.ShownBones != null
                        && curBones.Length == entry.ShownBones.Length && entry.Bones.Length < curBones.Length)
                    {
                        var trimmed = new Transform[entry.Bones.Length];
                        Array.Copy(curBones, trimmed, entry.Bones.Length);
                        smr.bones = trimmed;
                    }
                    changed = true;
                }
                if (changed) restored++;
            }
            return restored;
        }

        static void RestoreStrays(bool outsideOnly)
        {
            if (saved.Count == 0) return;
            BuildPreviewRestoreMaps(out var matMap, out var meshMap);
            if (matMap.Count == 0 && meshMap.Count == 0) return;

            HashSet<SkinnedMeshRenderer> own = null;
            if (outsideOnly)
            {
                own = new HashSet<SkinnedMeshRenderer>();
                foreach (var s in saved) if (s.Renderer) own.Add(s.Renderer);
            }

            for (int si = 0; si < UnityEngine.SceneManagement.SceneManager.sceneCount; si++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(si);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                    RestoreRenderersFromMaps(root.GetComponentsInChildren<Renderer>(true), own, matMap, meshMap);
            }
        }

        /// <summary>
        /// Restores original materials, meshes, and trimmed clone bone arrays on a VRCSDK build clone
        /// without altering the live scene preview.
        /// </summary>
        internal static int RestoreCloneForBuild(GameObject avatarRoot)
        {
            if (avatarRoot == null || saved.Count == 0) return 0;
            BuildPreviewRestoreMaps(out var matMap, out var meshMap);
            if (matMap.Count == 0 && meshMap.Count == 0) return 0;

            return RestoreRenderersFromMaps(avatarRoot.GetComponentsInChildren<Renderer>(true), null, matMap, meshMap);
        }
    }

#if VRC_SDK_VRCSDK3
    // Runs before MacaronKeywordAvatarSync (-12000) and NDMF (-11000) so VRCSDK build clones never
    // upload HideFlags.HideAndDontSave preview materials or meshes when Neck Seam preview is active.
    public sealed class MacaronNeckSeamPreviewBuildGuard : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder { get { return -13000; } }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            if (avatarGameObject == null) return true;
            try
            {
                int n = NeckLive.RestoreCloneForBuild(avatarGameObject);
                if (n > 0) Debug.Log("[lilMCR Neck Seam] Restored original materials/meshes on " + n + " build-clone renderer(s) before build.");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[lilMCR Neck Seam] " + e.Message);
            }
            return true;
        }
    }
#endif
}
