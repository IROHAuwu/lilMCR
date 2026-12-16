using System;
using System.Reflection;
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

        // NDMF is optional. Use the same per-plugin preview switch as its Preferences UI.
        const string HairId="macaron.lilmcr-hair";
        // NDMF may still render a proxy after the hair pass is suspended. That proxy
        // does not inherit Photo Craft's per-slot MaterialPropertyBlocks.
        bool previewVisible,exclusionWarning;
        IDisposable previewExclusion;
        GameObject previewTarget;
        static readonly Type NdmfPreview=Type.GetType("nadena.dev.ndmf.preview.NDMFPreview, nadena.dev.ndmf");
        const BindingFlags PreviewFlags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        static readonly MethodInfo ExcludeTarget=NdmfPreview?.GetMethod("ExcludeAvatarFromDefaultPreview",PreviewFlags);
        static readonly MethodInfo AlreadyExcluded=NdmfPreview?.GetMethod("IsExcludedFromDefaultPreview",PreviewFlags);

        void ReleaseDirectPreview()
        {
            var token=previewExclusion;
            previewExclusion=null;
            previewTarget=null;
            if(token==null)return;
            try{token.Dispose();}
            catch(Exception e){PreviewWarning(e);}
        }
        void PreviewWarning(Exception e)
        {
            if(exclusionWarning)return;
            exclusionWarning=true;
            Debug.LogWarning("[PhotoCraft] "+PhotoCraftText.L("無法隔離 NDMF 代理預覽。","NDMF のプロキシ表示を解除できませんでした。")+" "+e.GetBaseException().Message);
        }
        void SyncDirectPreview()
        {
            if(!previewVisible||!mesh||compare||EditorApplication.isPlayingOrWillChangePlaymode||
               !groups.Exists(g=>g.saved.Count!=0)){
                ReleaseDirectPreview();
                return;
            }
            if(NdmfPreview==null||previewTarget==mesh.gameObject)return;
            ReleaseDirectPreview();
            try{
                if(ExcludeTarget==null||AlreadyExcluded==null)
                    throw new MissingMethodException("NDMF preview exclusion");
                var args=new object[]{mesh.gameObject};
                // NDMF uses a set, not a refcount. Never dispose another tool's exclusion.
                if((bool)AlreadyExcluded.Invoke(null,args))return;
                previewExclusion=(IDisposable)ExcludeTarget.Invoke(null,args);
                if(previewExclusion!=null)previewTarget=mesh.gameObject;
            }catch(Exception e){PreviewWarning(e);}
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
