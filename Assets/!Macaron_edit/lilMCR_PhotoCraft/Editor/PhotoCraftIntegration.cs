using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using liltoon_MCR;

namespace Chromaloom
{
    internal static class PhotoCraftText
    {
        internal static string L(string zh,string ja) => ML.Current==ML.Language.Japanese ? ja : zh;
    }

    public sealed partial class PhotoCraft
    {
        void LanguageButton(float left)
        {
            var area=R(left,6,33,23);
            var lang=ML.Current==ML.Language.Japanese?"JA":"繁中";
            if(!Pill(area,lang))return;
            var menu=new GenericMenu();
            ML.AddLanguageMenu(menu,"");
            menu.DropDown(area);
        }

        const string PreviewCoordinatorId="lilMCR.PhotoCraft";
        const string MpbLayerId="lilMCR.PhotoCraft";
        const int MpbLayerPriority=20;
        static readonly HashSet<PhotoCraft> s_instances=new HashSet<PhotoCraft>();
        static bool s_coordinatorRegistered;

        // NDMF is optional. Exclude only the resolved avatar root via MacaronPreviewCoordinator
        // (refcounted) because NDMF proxies do not inherit Photo Craft's per-slot MaterialPropertyBlocks.
        bool previewVisible,exclusionWarning,hasDirectPreviewExclusion,suspendedByCoordinator;
        GameObject previewTarget;

        [InitializeOnLoadMethod]
        static void RegisterPreviewCoordinator()
        {
            if(s_coordinatorRegistered)return;
            s_coordinatorRegistered=true;
            MacaronPreviewCoordinator.RegisterLivePreview(new MacaronLivePreviewRegistration
            {
                Id=PreviewCoordinatorId,
                OwnerWindowTypeName=nameof(PhotoCraft),
                IsActive=IsAnyPreviewActive,
                Suspend=SuspendAllPreviews,
                Resume=ResumeAllPreviews,
                RestoreCloneForBuild=RestoreCloneForBuild,
            });
            AssemblyReloadEvents.beforeAssemblyReload-=OnStaticBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload+=OnStaticBeforeAssemblyReload;
        }
        static void OnStaticBeforeAssemblyReload()
        {
            AssemblyReloadEvents.beforeAssemblyReload-=OnStaticBeforeAssemblyReload;
            s_coordinatorRegistered=false;
            MacaronPreviewCoordinator.UnregisterLivePreview(PreviewCoordinatorId);
        }
        static bool IsAnyPreviewActive()
        {
            foreach(var w in s_instances)
                if(w!=null&&(w.suspendedByCoordinator||w.hasDirectPreviewExclusion||w.groups.Exists(g=>g.activeSlots.Count!=0)))
                    return true;
            return false;
        }
        static void SuspendAllPreviews()
        {
            if(s_instances.Count==0)return;
            foreach(var w in new List<PhotoCraft>(s_instances))
                if(w!=null)w.SuspendPreview();
        }
        static void ResumeAllPreviews()
        {
            if(s_instances.Count==0)return;
            foreach(var w in new List<PhotoCraft>(s_instances))
                if(w!=null)w.ResumePreview();
        }
        static int RestoreCloneForBuild(GameObject avatarRoot)
        {
            if(avatarRoot!=null)MacaronPreviewCoordinator.ClearPropertyBlockLayer(avatarRoot,MpbLayerId);
            return 0;
        }
        void SuspendPreview()
        {
            if(suspendedByCoordinator){ReleaseDirectPreview();return;}
            if(!hasDirectPreviewExclusion&&!groups.Exists(g=>g.activeSlots.Count!=0))return;
            suspendedByCoordinator=true;
            foreach(var g in groups)Restore(g);
            ReleaseDirectPreview();
        }
        void ResumePreview()
        {
            if(!suspendedByCoordinator)return;
            suspendedByCoordinator=false;
            if(compare||!mesh||EditorApplication.isPlayingOrWillChangePlaymode)return;
            foreach(var g in groups)
            {
                if(!g.dirty&&!g.psdPreview)continue;
                try{Preview(g);}
                catch(Exception e){message=e.GetBaseException().Message;failed=true;}
            }
            SyncDirectPreview();
            Repaint();
        }

        void ReleaseDirectPreview()
        {
            hasDirectPreviewExclusion=false;
            previewTarget=null;
            MacaronPreviewCoordinator.ReleaseNdmfAvatarExclusion(this);
        }
        void PreviewWarning(string detail)
        {
            if(exclusionWarning)return;
            exclusionWarning=true;
            Debug.LogWarning("[PhotoCraft] "+PhotoCraftText.L("無法隔離 NDMF 代理預覽。","NDMF のプロキシ表示を解除できませんでした。")+(string.IsNullOrEmpty(detail)?"":" "+detail));
        }
        void SyncDirectPreview()
        {
            if(!previewVisible||suspendedByCoordinator||!mesh||compare||EditorApplication.isPlayingOrWillChangePlaymode||
               !groups.Exists(g=>g.activeSlots.Count!=0)){
                ReleaseDirectPreview();
                return;
            }
            if(hasDirectPreviewExclusion&&previewTarget==mesh.gameObject)return;
            if(!MacaronPreviewCoordinator.AcquireNdmfAvatarExclusion(this,mesh.gameObject,out string err)){
                hasDirectPreviewExclusion=false;
                previewTarget=null;
                PreviewWarning(err);
                return;
            }
            hasDirectPreviewExclusion=true;
            previewTarget=mesh.gameObject;
        }

        bool hairWarning;
        void OnFocus(){PauseHair();}
        void OnBecameVisible(){PauseHair();}
        void OnBecameInvisible(){ResumeHair();}
        void PauseHair(){previewVisible=true;PauseHairPlugin();SyncDirectPreview();}
        // Shared with Color Changer: the Sheer Hair preview stays off while either tool is open.
        void PauseHairPlugin()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            Exception e;
            if(!MacaronHairPreviewPause.Acquire(this,out e))ReportHair(e);
        }
        void ResumeHair()
        {
            previewVisible=false;ReleaseDirectPreview();
            Exception e;
            if(!MacaronHairPreviewPause.Release(this,out e))ReportHair(e);
        }
        void ReportHair(Exception e)
        {
            if(hairWarning)return;
            hairWarning=true;
            message=PhotoCraftText.L("無法切換 Sheer Hair 預覽，請檢查 NDMF 設定。","Sheer Hair のプレビューを切り替えられません。NDMF 設定を確認してください。");
            failed=true;
            Debug.LogWarning("[PhotoCraft] "+message+" "+e.GetBaseException().Message);
        }
    }
}
