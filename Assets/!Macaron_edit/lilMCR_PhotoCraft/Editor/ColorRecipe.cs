using static Chromaloom.PhotoCraftText;
using UnityEngine;
using UnityEditor;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace Chromaloom
{
    // Not [PreferBinarySerialization]: the usual .gitattributes of Unity projects treats *.asset as text and would damage it.
    public sealed class ColorRecipe : ScriptableObject
    {
        public Material start;
        public Channel[] channels;
    }

    // Default field in an older recipe deserializes as inactive. Do not turn
    // a missing Levels payload into an all-black transform.
    [Serializable] public struct PhotoLevels
    {
        public static readonly Vector4 DefaultRange=new Vector4(0,1,0,1);
        public Vector4 range;
        public float gamma;
        public PhotoLevels(Vector4 range,float gamma){this.range=range;this.gamma=gamma;}
        internal Vector4 Range=>gamma>0?range:DefaultRange;
        internal float Gamma=>gamma>0?gamma:1;
        internal bool Active=>gamma>0&&(range!=DefaultRange||gamma!=1);
        internal bool Same(PhotoLevels other)=>Range==other.Range&&Gamma==other.Gamma;
    }

    [Serializable] public class Edit
    {
        public string title;
        public bool enabled=true;
        public float amount=1;
        public Color tint=Color.white;
        public Vector4 tone=Channel.Neutral;
        public int mask=-1;
        public string maskName;
        public bool levels;
        public Vector4 range=new Vector4(0,1,0,1);
        public float mid=1;
        internal PhotoLevels LevelsProfile { get=>new PhotoLevels(range,mid); set{range=value.Range;mid=value.Gamma;} }
        public Vector4 region=new Vector4(0,0,1,1);
        public bool paint;
        public bool replaceBase;
        public Vector2Int offset;
        public Texture2D ink;
        [NonSerialized] internal RenderTexture canvas;
        [NonSerialized] internal Texture2D alpha;
        [NonSerialized] internal Vector4 bounds;
        [NonSerialized] internal int maskRevision=-1,outlineRevision;
        internal void Clear(){
            if(alpha)UnityEngine.Object.DestroyImmediate(alpha);
            if(canvas)UnityEngine.Object.DestroyImmediate(canvas);
            alpha=null;canvas=null;
        }
    }

    [Serializable] public class Channel
    {
        public static readonly Vector4 Neutral=new Vector4(0,1,1,1);
        public int blend;
        public int number;
        public bool enabled;
        public Texture2D input;
        public Color color=Color.white;
        public Vector4 tone=Neutral,baseTone=Neutral;
        public PhotoLevels levels,baseLevels;
        // Serialize the inverse so existing editing drafts without this field stay opaque.
        public float baseTransparency;
        internal float BaseOpacity=>1f-Mathf.Clamp01(baseTransparency);
        internal Vector4 MaterialTone=>levels.Active?Neutral:tone;
        public List<Edit> edits=new List<Edit>(); public Vector4[] psdLayerTones; public PhotoLevels[] psdLayerLevels;
        [NonSerialized] internal RenderTexture result;
        [NonSerialized] internal PsdIndex psd;
        [NonSerialized] internal string psdNote;
        public string suffix=>new[]{"","2nd","3rd"}[number];
        public string tex=>"_Main"+suffix+"Tex";
        public string tint=>"_Color"+suffix;
        public string hsvg=>number==0?"_MainTexHSVG":"_MCR_"+tex.Substring(1)+"HSVG";
        public string use=>"_Use"+tex.Substring(1);
        public Texture Output=>result?(Texture)result:input;
        internal void Init(Material m,int n){
            number=n;if(n>0&&m.HasProperty(tex+"BlendMode"))blend=(int)m.GetFloat(tex+"BlendMode");enabled=n==0 || (m.HasProperty(use)&&m.GetFloat(use)>0.5f);
            if(m.HasProperty(tex))input=m.GetTexture(tex) as Texture2D;
            if(m.HasProperty(tint))color=m.GetColor(tint);
            if(m.HasProperty(hsvg))tone=m.GetVector(hsvg);
            Index();
        }
        internal void Index(){
            psd?.Clear();psd=null;psdNote=null;
            string p=AssetDatabase.GetAssetPath(input);
            if(!string.IsNullOrEmpty(p)&&p.EndsWith(".psd",StringComparison.OrdinalIgnoreCase))
                try{psd=new PsdIndex(p);psd.RestoreTones(psdLayerTones,psdLayerLevels);}catch(Exception e){psdNote=e.Message;}
        }
        internal void Clear(){
            psd?.Clear();psd=null;
            if(result)UnityEngine.Object.DestroyImmediate(result);
            result=null;
            foreach(var e in edits)e.Clear();
        }
        internal RenderTexture NewRT(){
            var rt=new RenderTexture(input.width,input.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB)
             {hideFlags=HideFlags.HideAndDontSave,wrapMode=input.wrapMode,filterMode=input.filterMode};
            rt.Create();return rt;
        }
        internal void Canvas(Edit e){
            if(e.canvas)return;
            e.canvas=NewRT();
            if(e.ink)Graphics.Blit(e.ink,e.canvas);
            else {RenderTexture.active=e.canvas;GL.Clear(false,true,Color.clear);}
        }
        internal void Render(Material fx,bool nativeTone){
            if(!input){if(result)UnityEngine.Object.DestroyImmediate(result);result=null;return;}
            var old=RenderTexture.active;
            bool srgb=GL.sRGBWrite;
            RenderTexture tmp=null;
            try{
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                bool extra=levels.Active||!nativeTone&&tone!=Neutral;
                RenderTexture layered=null;
                if(psd!=null){
                    layered=psd.PreviewComposite(input.width,input.height,out var note);
                    if(note!=null||layered)psdNote=note;
                }
                if(!layered&&!extra&&baseTone==Neutral&&!baseLevels.Active&&BaseOpacity==1f&&!edits.Any(e=>e.enabled)){
                    if(result)UnityEngine.Object.DestroyImmediate(result);
                    result=null;return;
                }
                if(result&&(result.width!=input.width||result.height!=input.height)){
                    UnityEngine.Object.DestroyImmediate(result);result=null;
                }
                if(!result)result=NewRT();
                Texture src=layered?(Texture)layered:input;
                if(baseTone!=Neutral||baseLevels.Active||BaseOpacity!=1f){
                    fx.SetTexture("_Mask",Texture2D.whiteTexture);
                    fx.SetVector("_Bounds",new Vector4(0,0,1,1));fx.SetVector("_Region",new Vector4(0,0,1,1));
                    fx.SetFloat("_Mode",0);fx.SetFloat("_Amount",1);fx.SetVector("_Tone",baseTone);fx.SetColor("_Tint",new Color(1,1,1,BaseOpacity));BindLevels(fx,baseLevels);
                    Graphics.Blit(src,result,fx);src=result;
                }
                for(int i=0;i<edits.Count+(extra?1:0);i++){
                    var e=i==edits.Count?new Edit{tone=tone,LevelsProfile=levels}:edits[i];
                    if(!e.enabled)continue;
                    if(e.mask>=0){
                        if(psd==null||e.mask>=psd.rows.Count||psd.rows[e.mask].name!=e.maskName||
                            !psd.Flatten(psd.roots).Contains(psd.rows[e.mask]))throw new Exception(L("圖層已改變，請重新指定 PSD 選區。","レイヤーが変更されました。PSDの選択範囲を再指定してください。"));
                        int revision=psd.rows[e.mask].pixelRevision;
                        if(!e.alpha||e.maskRevision!=revision){
                            var replacement=psd.Mask(e.mask,out e.bounds);
                            if(e.alpha)UnityEngine.Object.DestroyImmediate(e.alpha);
                            e.alpha=replacement;e.maskRevision=revision;
                        }
                    }
                    fx.SetTexture("_Mask",e.alpha?e.alpha:Texture2D.whiteTexture);
                    fx.SetVector("_Bounds",e.alpha?e.bounds:new Vector4(0,0,1,1));
                    fx.SetVector("_Region",e.region);fx.SetFloat("_Mode",e.replaceBase?4:e.levels?-1:e.paint?1:0);BindLevels(fx,e.LevelsProfile);fx.SetFloat("_Amount",e.amount);
                    fx.SetVector("_Tone",e.tone);                    fx.SetVector("_OriginalTone",e.replaceBase?baseTone:Neutral);
                    fx.SetVector("_OriginalRange",baseLevels.Range);fx.SetFloat("_OriginalMid",baseLevels.Gamma);fx.SetFloat("_OriginalOpacity",BaseOpacity);fx.SetColor("_Tint",e.tint);
                    fx.SetVector("_LayerOffset",new Vector4(e.offset.x/(float)input.width,e.offset.y/(float)input.height,0,0));
                    if(e.paint){Canvas(e);fx.SetTexture("_Overlay",e.canvas);}
                    if(src==result&&!tmp)tmp=RenderTexture.GetTemporary(result.descriptor);
                    var dst=src==result?tmp:result;
                    Graphics.Blit(src,dst,fx);src=dst;
                }
                if(src!=result)Graphics.Blit(src,result);
            }finally{RenderTexture.active=old;GL.sRGBWrite=srgb;if(tmp)RenderTexture.ReleaseTemporary(tmp);}
        }
        internal static void BindLevels(Material fx,PhotoLevels value)
        {
            fx.SetVector("_Range",value.Range);fx.SetFloat("_Mid",value.Gamma);
        }
        internal void Set(Material m,MaterialPropertyBlock block=null){
            if(!m.HasProperty(tex))return;
            if(block!=null){
                block.SetTexture(tex,Output?Output:Texture2D.whiteTexture);
                block.SetColor(tint,color);
                if(m.HasProperty(hsvg))block.SetVector(hsvg,MaterialTone);
                if(number>0){block.SetFloat(use,enabled&&input?1:0);block.SetFloat(tex+"BlendMode",blend);}
            }else{
                m.SetTexture(tex,Output);m.SetColor(tint,color);
                if(m.HasProperty(hsvg))m.SetVector(hsvg,MaterialTone);
                if(number>0){m.SetFloat(use,enabled&&input?1:0);m.SetFloat(tex+"BlendMode",blend);}
            }
        }
    }
}