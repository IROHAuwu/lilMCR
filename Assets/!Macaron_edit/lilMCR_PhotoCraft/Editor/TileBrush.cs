using System;
using System.Collections.Generic;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        // PhotoCraft v0.24.6 crates/paint/src/lib.rs: TIP_SHAPE and tip_shape.
        // MIT, ArtCraft Team and the PhotoCraft contributors.
        static readonly Vector2[] RoundTip={
            new Vector2(0f,.664f),new Vector2(.14f,.58f),new Vector2(.28f,.50f),
            new Vector2(.40f,.44f),new Vector2(.52f,.36f),new Vector2(.63f,.29f),
            new Vector2(.70f,.24f),new Vector2(.78f,.19f),new Vector2(.84f,.15f),
            new Vector2(.89f,.11f),new Vector2(1f,0f)};
        static Vector3 TipShape(float radius,float hardness)
        {
            float q=(float.IsNaN(hardness)?0:Mathf.Clamp01(hardness))*10f;
            int i=Mathf.Min(Mathf.FloorToInt(q),9);
            var shape=Vector2.LerpUnclamped(RoundTip[i],RoundTip[i+1],q-i);
            radius=float.IsNaN(radius)||float.IsInfinity(radius)?0:Mathf.Max(radius,0);
            float edge=Mathf.Max(.25f,Mathf.Min(1.2f,.3f*radius));
            float core=Mathf.Max(0,Mathf.Min(shape.x*radius,radius-edge));
            float shoulder=Mathf.Max(.001f,Mathf.Max(edge,shape.y*radius));
            return new Vector3(core,shoulder,core+2.6f*shoulder+.5f);
        }

        // Swatches and eyedropper use display sRGB. Paint targets are sampled
        // in the document working space; SetVector receives an exact working value.
        static Color BrushWorkingColor(Color display,bool linear)=>linear?display.linear:display;

        readonly List<Vector2> strokeDabs=new List<Vector2>(64);

        // Stroke-local normalized coverage lives only for the current gesture.
        void PaintCanvasSegment(Group g,Channel c,Vector2 from,Vector2 to,bool erase)
        {
            var step=pendingHistory;
            if(step==null||!step.live||step.overflow||step.limited)return;
            float opacity=step.brushOpacity,flow=step.brushFlow;
            if(opacity<=0||flow<=0)return;
            bool psd=step.row!=null;
            var d=c.psd;var row=step.row;
            var screenSize=psd?new Vector2(d.width,d.height):new Vector2(c.input.width,c.input.height);
            var offset=psd?new Vector2(row.x,d.height-row.y-row.h):
                step.layer.replaceBase?Vector2.zero:(Vector2)step.layer.offset;
            Vector2 a=Vector2.Scale(from,screenSize)-offset,b=Vector2.Scale(to,screenSize)-offset;
            float actualRadius=psd?step.brushRadius*d.height/c.input.height:step.brushRadius;
            var tip=TipShape(actualRadius,step.brushHardness);
            bool spaced=flow<0.999f;
            if(spaced){
                strokeDabs.Clear();
                float spacing=Mathf.Max(1f,actualRadius*0.25f);
                float segLen=Vector2.Distance(a,b);
                if(!step.strokeStarted){
                    strokeDabs.Add(a);
                    step.strokeStarted=true;
                    step.strokeCarry=0f;
                }
                if(segLen>1e-4f){
                    float dist=spacing-step.strokeCarry;
                    if(dist<=segLen){
                        const int maxDabs=64;
                        int needed=Mathf.FloorToInt((segLen-dist)/spacing)+1;
                        int count=Mathf.Min(needed,maxDabs);
                        float stepDist=needed>maxDabs?(segLen-dist)/Mathf.Max(1,maxDabs-1):spacing;
                        for(int i=0;i<count;i++)
                            strokeDabs.Add(Vector2.Lerp(a,b,Mathf.Clamp01((dist+i*stepDist)/segLen)));
                        step.strokeCarry=needed>maxDabs?0f:segLen-(dist+(count-1)*spacing);
                    }else{
                        step.strokeCarry+=segLen;
                    }
                }
                if(strokeDabs.Count==0)return;
            }
            var clip=step.brushSelection;
            var selected=PixelRegion(clip,(int)screenSize.x,(int)screenSize.y);
            var bounds=CropIntersection(BrushHistoryRect(a,b,tip.z),
                new RectInt(selected.x-(int)offset.x,selected.y-(int)offset.y,selected.width,selected.height));
            if(bounds.width<=0||bounds.height<=0)return;
            if(step.cropNotice!=null&&!CropIntersection(bounds,new RectInt(0,0,step.live.width,step.live.height)).Equals(bounds))
                step.cropNoticeShown=true;
            CaptureHistory(bounds);
            if(step.overflow||step.limited)return; // no paint without a consistent opacity baseline
            var fx=Fx;
            var old=RenderTexture.active;
            bool gamma=GL.sRGBWrite;
            try{
                BindBrushShape(fx,(int)screenSize.x,(int)screenSize.y,offset);
                fx.SetVector("_TipProfile",tip);
                fx.SetVector("_StrokeEndpoints",new Vector4(a.x,a.y,b.x,b.y));
                fx.SetVector("_BrushPixels",new Vector4(selected.xMin-offset.x,selected.yMin-offset.y,
                    selected.xMax-offset.x,selected.yMax-offset.y));
                fx.SetFloat("_StrokeFlow",flow);
                fx.SetFloat("_StrokeOpacity",opacity);
                var color=BrushWorkingColor(step.brushColor,QualitySettings.activeColorSpace==ColorSpace.Linear);fx.SetVector("_Tint",new Vector4(color.r,color.g,color.b,1));fx.SetFloat("_StrokeBlend",step.brushBlend);
                // 8-bit accumulation can round low flow to zero on soft edges.
                bool rhalf=SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf);
                foreach(var tile in step.tiles){
                    var box=tile.box;
                    if(!box.Overlaps(bounds))continue;
                    if(!tile.coverage){
                        tile.coverage=new RenderTexture(box.width,box.height,0,
                            rhalf?RenderTextureFormat.RHalf:RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear)
                            {hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
                        if(!tile.coverage.Create())throw new InvalidOperationException("Photo Craft: stroke coverage allocation failed.");
                        GL.sRGBWrite=false;RenderTexture.active=tile.coverage;GL.Clear(false,true,Color.clear);
                    }
                    var cov=RenderTexture.GetTemporary(tile.coverage.descriptor);
                    var output=RenderTexture.GetTemporary(TileDescriptor(step.live,box.width,box.height));
                    try{
                        GL.sRGBWrite=false;
                        fx.SetFloat("_Mode",7);
                        fx.SetVector("_StrokeTile",new Vector4(box.x,box.y,box.width,box.height));
                        if(spaced){
                            bool touched=false;
                            for(int i=0;i<strokeDabs.Count;i++){
                                var dp=strokeDabs[i];
                                if(dp.x+tip.z<box.x||dp.x-tip.z>box.xMax||dp.y+tip.z<box.y||dp.y-tip.z>box.yMax)continue;
                                fx.SetVector("_StrokeEndpoints",new Vector4(dp.x,dp.y,dp.x,dp.y));
                                Graphics.Blit(tile.coverage,cov,fx);
                                Graphics.CopyTexture(cov,tile.coverage);
                                touched=true;
                            }
                            if(!touched)continue;
                        }else{
                            Graphics.Blit(tile.coverage,cov,fx);
                            Graphics.CopyTexture(cov,tile.coverage);
                        }
                        GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                        fx.SetFloat("_Mode",erase||step.brushBlend==3?9:8);fx.SetTexture("_Overlay",tile.coverage);
                        Graphics.Blit(tile.pixels,output,fx);
                        CopyBlock(output,0,0,box.width,box.height,step.live,box.x,box.y);
                    }finally{
                        RenderTexture.ReleaseTemporary(cov);RenderTexture.ReleaseTemporary(output);
                    }
                }
            }finally{GL.sRGBWrite=gamma;RenderTexture.active=old;}
            if(psd){row.pixelRevision++;row.outlineRevision++;Changed(g,c,row,step);}
            else{step.layer.outlineRevision++;UpdateLayer(g,c);}
        }

        void InitStrokeBrush()
        {
            var s=pendingHistory;
            s.brushColor=brush;s.brushOpacity=CurrentBrushOpacity;s.brushBlend=tool==5?0:brushBlend;
            s.brushFlow=brushFlow;s.brushRadius=radius;s.brushHardness=1f-softness;
            s.brushSelection=region;
        }
    }
}
