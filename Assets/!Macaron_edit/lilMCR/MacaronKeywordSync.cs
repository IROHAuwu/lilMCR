#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
using VRC.SDK3.Avatars.Components;
#endif

namespace liltoon_MCR
{
    // Automatically migrates existing lilMCR materials (and newly imported materials) so _MCR_SKIN_ON and
    // _MCR_MASKS_ON stay in sync without requiring manual clicks.
    // The whole-project pass loads every lilMCR material (and its textures), which takes a while in a project with
    // many avatars, so it runs once per project: a stamp in Library/ records that it was done. Raise ScanVersion when
    // the keyword rules change so updated projects are migrated again. Afterwards the Inspector, lilMCR's own tools
    // and the upload hook keep the keywords right.
    [InitializeOnLoad]
    internal sealed class MacaronKeywordAutoSync : AssetPostprocessor
    {
        private const string ScanVersion = "4";   // 3: occlusion method keywords (_MCR_OCC_*), 4: occlusion blue noise
        private const string StampPath = "Library/lilMCR_KeywordScan.txt";

        static MacaronKeywordAutoSync()
        {
            if(ScanDone()) return;
            EditorApplication.delayCall += () =>
            {
                if(ScanDone()) return;
                if(MacaronCore.SyncAllProjectMaterialKeywords() > 0) AssetDatabase.SaveAssets();
                try { System.IO.File.WriteAllText(StampPath, ScanVersion); }
                catch(Exception e) { Debug.LogWarning("[lilMCR] " + e.Message); }
            };
        }

        private static bool ScanDone()
        {
            try { return System.IO.File.Exists(StampPath) && System.IO.File.ReadAllText(StampPath).Trim() == ScanVersion; }
            catch(Exception) { return false; }
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            if(MacaronCore.ShouldInvalidateOwnershipCache(importedAssets, deletedAssets, movedAssets))
                MacaronCore.InvalidateOwnershipCache();
            if(importedAssets == null || importedAssets.Length == 0) return;
            List<string> matPaths = null;
            for(int i = 0; i < importedAssets.Length; i++)
            {
                string p = importedAssets[i];
                if(p != null && p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
                    && p.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)
                    && MacaronCore.MayBeMacaronMaterialFile(p))
                {
                    if(matPaths == null) matPaths = new List<string>();
                    matPaths.Add(p);
                }
            }
            if(matPaths == null) return;
            EditorApplication.delayCall += () =>
            {
                for(int i = 0; i < matPaths.Count; i++)
                {
                    Material m = AssetDatabase.LoadAssetAtPath<Material>(matPaths[i]);
                    if(m != null && MacaronCore.SyncShaderKeywords(m, false, false)) EditorUtility.SetDirty(m);
                }
            };
        }
    }

    internal sealed class MacaronKeywordBuildSync : IPreprocessBuildWithReport
    {
        public int callbackOrder { get { return 0; } }

        public void OnPreprocessBuild(BuildReport report)
        {
            MacaronCore.SyncAllProjectMaterialKeywords();
        }
    }

#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
    // VRChat avatar uploads build asset bundles, which do not call IPreprocessBuildWithReport. When NDMF is active,
    // the NDMF Resolving pass syncs keywords and capture passes on cloned build materials without mutating disk .mat
    // assets or Undo; this callback stays as the no-NDMF fallback at -12000 (before NDMF's -11000).
    public sealed class MacaronKeywordAvatarSync : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder { get { return -12000; } }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            if(MacaronCore.NdmfBuildKeywordSyncActive) return true;
            try
            {
                int n = MacaronCore.SyncAvatarMaterialKeywords(avatarGameObject);
                n += MacaronCore.SyncCapturePasses(avatarGameObject, recordUndo: false);
                if(n > 0) Debug.Log("[lilMCR] " + n + " material(s): shader keywords / capture pass updated before upload.");
            }
            catch(Exception e)
            {
                // Never stop an upload because of this.
                Debug.LogWarning("[lilMCR] " + e.Message);
            }
            return true;
        }
    }
#endif
}
#endif
