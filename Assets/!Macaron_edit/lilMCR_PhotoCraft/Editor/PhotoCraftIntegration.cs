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
        bool pausedHair;
        object prefs;
        MethodInfo readPreview,writePreview;
        void OnFocus(){PauseHair();}
        void OnBecameVisible(){PauseHair();}
        void OnBecameInvisible(){ResumeHair();}
        void PauseHair()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            try
            {
                if(prefs==null)
                {
                    if(Type.GetType("Macaron.Hair.HairPlugin, lilMCR.SheerHair.NDMF")==null)return;
                    var type=Type.GetType("nadena.dev.ndmf.preview.UI.PreviewPrefs, nadena.dev.ndmf");
                    if(type==null)throw new MissingMemberException("NDMF PreviewPrefs");
                    readPreview=type.GetMethod("IsPreviewPluginEnabled");
                    writePreview=type.GetMethod("SetPreviewPluginEnabled");
                    prefs=type.GetProperty("instance",BindingFlags.Static|BindingFlags.Public|BindingFlags.FlattenHierarchy).GetValue(null);
                }
                if(!(bool)readPreview.Invoke(prefs,new object[]{HairId}))return;
                pausedHair=true;
                writePreview.Invoke(prefs,new object[]{HairId,false});
                SceneView.RepaintAll();
            }
            catch(Exception e){ReportHair(e);}
        }
        void ResumeHair()
        {
            if(!pausedHair)return;
            try
            {
                if(!(bool)readPreview.Invoke(prefs,new object[]{HairId}))
                    writePreview.Invoke(prefs,new object[]{HairId,true});
                SceneView.RepaintAll();
                pausedHair=false;
            }
            catch(Exception e){ReportHair(e);}
        }
        void ReportHair(Exception e)
        {
            message=PhotoCraftText.L("無法切換 Sheer Hair 預覽，請檢查 NDMF 設定。","Sheer Hair のプレビューを切り替えられません。NDMF 設定を確認してください。");
            failed=true;
            Debug.LogWarning("[PhotoCraft] "+message+" "+e.GetBaseException().Message);
        }
    }
}