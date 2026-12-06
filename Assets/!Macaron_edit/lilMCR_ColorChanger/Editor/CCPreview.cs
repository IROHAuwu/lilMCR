using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    [InitializeOnLoad]
    public static class CCPreview
    {
        class Entry
        {
            public Renderer renderer;
            public Material[] original;
            public Material[] preview;
            public bool hadOverride;
        }

        static readonly List<Entry> entries = new List<Entry>();
        static readonly Dictionary<Material, Material> originalOfPreview = new Dictionary<Material, Material>();
        static CCSession.Result current;
        static bool suspended;
        static bool suspendedForTool;

        public static event System.Action ExternalChange;

        // Windows (by type name) that write the avatar's materials or meshes: while one has focus the real materials are
        // put back, so that tool never edits or saves a preview copy.
        static readonly string[] MaterialTools =
        {
            "MacaronConverter", "MacaronBatchEditor", "MacaronWorldShadow", "LilMCRPcssWindow", "LilMCRPcssBatch",
            "UvMaskWindow", "MacaronNeckWindow"
        };

        static CCPreview()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;
            EditorApplication.playModeStateChanged += s => { if(s == PlayModeStateChange.ExitingEditMode) Stop(); };
            EditorSceneManager.sceneSaving += (scene, path) => Suspend();
            EditorSceneManager.sceneSaved += scene => Resume();
            PrefabStage.prefabSaving += go => Suspend();
            PrefabStage.prefabSaved += go => Resume();
            EditorApplication.update += Watch;
            EditorApplication.hierarchyChanged += () => { if(originalOfPreview.Count > 0) FixStrays(true); };
        }

        public static bool Suspended { get { return suspended; } }

        static void FixStrays(bool outsideOnly)
        {
            var own = outsideOnly ? new HashSet<Renderer>(entries.Select(e => e.renderer)) : null;
            for(int si = 0; si < UnityEngine.SceneManagement.SceneManager.sceneCount; si++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(si);
                if(!scene.isLoaded) continue;
                foreach(var root in scene.GetRootGameObjects())
                    foreach(Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if(own != null && own.Contains(r)) continue;
                        Material[] mats = r.sharedMaterials;
                        bool changed = false;
                        for(int i = 0; i < mats.Length; i++)
                        {
                            Material o;
                            if(mats[i] != null && originalOfPreview.TryGetValue(mats[i], out o)) { mats[i] = o; changed = true; }
                        }
                        if(changed) r.sharedMaterials = mats;
                    }
            }
        }

        static void Watch()
        {
            if(entries.Count == 0) return;
            EditorWindow w = EditorWindow.focusedWindow;
            bool tool = w != null && MaterialTools.Contains(w.GetType().Name);
            if(tool && !suspended) { Suspend(); suspendedForTool = true; }
            else if(!tool && suspendedForTool)
            {
                suspendedForTool = false;
                Resume();
            }
            else if(!suspended)
            {
                foreach(var e in entries)
                {
                    if(e.renderer == null) continue;
                    if(!SameMaterials(e.renderer.sharedMaterials, e.preview)) { Drop(); return; }
                }
            }
        }

        static bool SameMaterials(Material[] a, Material[] b)
        {
            if(a.Length != b.Length) return false;
            for(int i = 0; i < a.Length; i++) if(a[i] != b[i]) return false;
            return true;
        }

        static void Drop()
        {
            foreach(var e in entries)
            {
                if(e.renderer == null) continue;
                Material[] cur = e.renderer.sharedMaterials;
                if(SameMaterials(cur, e.preview)) e.renderer.sharedMaterials = e.original;
                else
                {
                    bool touched = false;
                    for(int i = 0; i < cur.Length && i < e.preview.Length; i++)
                        if(cur[i] == e.preview[i] && i < e.original.Length) { cur[i] = e.original[i]; touched = true; }
                    if(touched) e.renderer.sharedMaterials = cur;
                }
            }
            FixStrays(false);
            entries.Clear();
            originalOfPreview.Clear();
            suspended = false;
            suspendedForTool = false;
            if(current != null) { current.Dispose(); current = null; }
            if(ExternalChange != null) ExternalChange();
        }

        public static bool Active { get { return entries.Count > 0; } }

        public static Material OriginalOf(Material m)
        {
            Material o;
            return m != null && originalOfPreview.TryGetValue(m, out o) ? o : m;
        }

        /// <summary>
        /// Restores original materials on a VRCSDK build clone without altering the live scene preview.
        /// Runs before MacaronKeywordAvatarSync (-12000) so original lilMCR materials are synced cleanly.
        /// </summary>
        public static int RestoreCloneForBuild(GameObject avatarRoot)
        {
            if(avatarRoot == null || originalOfPreview.Count == 0) return 0;
            int restoredRenderers = 0;
            foreach(Renderer r in avatarRoot.GetComponentsInChildren<Renderer>(true))
            {
                Material[] current = r.sharedMaterials;
                bool changed = false;
                for(int i = 0; i < current.Length; i++)
                {
                    Material o = OriginalOf(current[i]);
                    if(o != current[i]) { current[i] = o; changed = true; }
                }
                if(changed) { r.sharedMaterials = current; restoredRenderers++; }
            }
            return restoredRenderers;
        }

        public static void Show(IEnumerable<Renderer> renderers, CCSession.Result result)
        {
            Stop();
            current = result;
            foreach(var kv in result.materials) originalOfPreview[kv.Value] = kv.Key;
            foreach(var ps in result.perSlot) if(ps.material != null) originalOfPreview[ps.material] = ps.original;
            foreach(Renderer r in renderers.Distinct())
            {
                if(r == null) continue;
                Material[] orig = r.sharedMaterials;
                Material[] pv = new Material[orig.Length];
                bool changed = false;
                for(int i = 0; i < orig.Length; i++)
                {
                    Material o = orig[i];
                    Material n;
                    var own = result.perSlot.FirstOrDefault(x => x.renderer == r && x.index == i && x.material != null);
                    pv[i] = own != null ? own.material : o != null && result.materials.TryGetValue(o, out n) ? n : o;
                    if(pv[i] != o) changed = true;
                }
                if(!changed) continue;
                var e = new Entry { renderer = r, original = orig, preview = pv, hadOverride = HasMaterialOverride(r) };
                entries.Add(e);
                if(!suspended) r.sharedMaterials = pv;
            }
            SceneView.RepaintAll();
        }

        public static void Stop()
        {
            RestoreRenderers();
            FixStrays(false);
            entries.Clear();
            originalOfPreview.Clear();
            if(current != null) { current.Dispose(); current = null; }
            SceneView.RepaintAll();
        }

        public static void Suspend()
        {
            if(suspended || entries.Count == 0) return;
            suspended = true;
            RestoreRenderers();
        }

        public static void Resume()
        {
            if(!suspended) return;
            suspended = false;
            foreach(var e in entries)
                if(e.renderer != null && !SameMaterials(e.renderer.sharedMaterials, e.original)) { Drop(); return; }
            foreach(var e in entries) if(e.renderer != null) e.renderer.sharedMaterials = e.preview;
        }

        static void RestoreRenderers()
        {
            foreach(var e in entries)
            {
                if(e.renderer == null) continue;
                if(!SameMaterials(e.renderer.sharedMaterials, e.preview)) continue;
                e.renderer.sharedMaterials = e.original;
                if(!e.hadOverride) RemoveMaterialOverride(e.renderer);
            }
        }

        static bool HasMaterialOverride(Renderer r)
        {
            if(!PrefabUtility.IsPartOfPrefabInstance(r)) return false;
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(r);
            Object source = PrefabUtility.GetCorrespondingObjectFromSource(r);
            if(root == null || source == null) return false;
            PropertyModification[] mods = PrefabUtility.GetPropertyModifications(root);
            return mods != null && mods.Any(m => m.target == source && m.propertyPath.StartsWith("m_Materials"));
        }

        static void RemoveMaterialOverride(Renderer r)
        {
            if(!PrefabUtility.IsPartOfPrefabInstance(r)) return;
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(r);
            Object source = PrefabUtility.GetCorrespondingObjectFromSource(r);
            if(root == null || source == null) return;
            PropertyModification[] mods = PrefabUtility.GetPropertyModifications(root);
            if(mods == null) return;
            var kept = mods.Where(m => !(m.target == source && m.propertyPath.StartsWith("m_Materials"))).ToArray();
            if(kept.Length != mods.Length) PrefabUtility.SetPropertyModifications(root, kept);
        }
    }

#if VRC_SDK_VRCSDK3
    // Runs before MacaronKeywordAvatarSync (-12000) and NDMF (-11000) so VRCSDK build clones always
    // carry real original materials even when Color Changer live preview is active (and even without NDMF).
    public sealed class MacaronColorChangerPreviewBuildGuard : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder { get { return -13000; } }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            if(avatarGameObject == null) return true;
            try
            {
                int n = CCPreview.RestoreCloneForBuild(avatarGameObject);
                if(n > 0) Debug.Log("[lilMCR Color Changer] Restored original materials on " + n + " build-clone renderer(s) before build.");
            }
            catch(System.Exception e)
            {
                Debug.LogWarning("[lilMCR Color Changer] " + e.Message);
            }
            return true;
        }
    }
#endif
}
