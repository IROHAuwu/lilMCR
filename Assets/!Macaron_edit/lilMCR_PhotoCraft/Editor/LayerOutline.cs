using System;
using UnityEditor;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        Material layerBoundsMaterial;
        Texture outlineSource;
        RectInt outlinePixels;
        int outlineRevision=-1;

        static RectInt EditedLayerDocumentBounds(RectInt pixels,Vector2Int offset)
            => new RectInt(pixels.x+offset.x,pixels.y+offset.y,pixels.width,pixels.height);

        static Rect FrameInCanvas(Rect image,RectInt bounds,int w,int h)
            => new Rect(image.x+image.width*bounds.x/w,image.y+image.height*(1f-bounds.yMax/(float)h),
                image.width*bounds.width/w,image.height*bounds.height/h);

        static RectInt UniteFrame(RectInt a,RectInt b)
        {
            if(a.width<=0||a.height<=0)return b;
            if(b.width<=0||b.height<=0)return a;
            int x=Math.Min(a.x,b.x),y=Math.Min(a.y,b.y);
            return new RectInt(x,y,Math.Max(a.xMax,b.xMax)-x,Math.Max(a.yMax,b.yMax)-y);
        }

        static RectInt PsdGroupFrame(PsdIndex.Row group,int h)
        {
            if(group.hidden)return default;
            if(!group.folder)return group.w>0&&group.h>0?new RectInt(group.x,h-group.y-group.h,group.w,group.h):default;
            RectInt result=default;
            foreach(var child in group.children)result=UniteFrame(result,PsdGroupFrame(child,h));
            return result;
        }

        RectInt CachedAlphaFrame(Texture tex,int revision)
        {
            if(!tex)return default;
            // Do not synchronize the GPU on every pointer event of a brush stroke.
            if(pendingHistory!=null||dryStroke)return tex==outlineSource?outlinePixels:default;
            if(tex==outlineSource&&revision==outlineRevision)return outlinePixels;
            outlineSource=tex;outlineRevision=revision;
            outlinePixels=ComputeAlphaFrame(tex);
            return outlinePixels;
        }

        RectInt ComputeAlphaFrame(Texture tex)
        {
            if(!layerBoundsMaterial){
                var shader=Shader.Find("Hidden/Chromaloom/LayerAlphaBounds");
                if(shader&&shader.isSupported&&SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
                    layerBoundsMaterial=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            }
            if(!layerBoundsMaterial)return new RectInt(0,0,tex.width,tex.height);
            var old=RenderTexture.active;
            bool srgb=GL.sRGBWrite;
            Texture2D pixel=null;
            RenderTexture previous=null,next=null;
            try{
                GL.sRGBWrite=false;
                var source=tex;
                int w=source.width,h=source.height;
                bool first=true;
                do{
                    int nw=(w+7)/8,nh=(h+7)/8;
                    next=RenderTexture.GetTemporary(nw,nh,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
                    next.filterMode=FilterMode.Point;
                    layerBoundsMaterial.SetVector("_InputSize",new Vector4(w,h,0,0));
                    layerBoundsMaterial.SetVector("_OutputSize",new Vector4(nw,nh,0,0));
                    layerBoundsMaterial.SetFloat("_First",first?1:0);
                    Graphics.Blit(source,next,layerBoundsMaterial);
                    if(previous)RenderTexture.ReleaseTemporary(previous);
                    previous=next;next=null;
                    source=previous;w=nw;h=nh;first=false;
                }while(w!=1||h!=1);
                pixel=new Texture2D(1,1,TextureFormat.RGBAFloat,false,true);
                RenderTexture.active=previous;pixel.ReadPixels(new Rect(0,0,1,1),0,0,false);
                Color data=pixel.GetPixel(0,0);
                if(data.b<=data.r||data.a<=data.g)return default;
                return new RectInt(Mathf.RoundToInt(data.r),Mathf.RoundToInt(data.g),
                    Mathf.RoundToInt(data.b-data.r),Mathf.RoundToInt(data.a-data.g));
            }finally{
                RenderTexture.active=old;GL.sRGBWrite=srgb;
                if(previous)RenderTexture.ReleaseTemporary(previous);
                if(next)RenderTexture.ReleaseTemporary(next);
                if(pixel)DestroyImmediate(pixel);
            }
        }

        bool SelectedDocumentFrame(Channel c,out RectInt frame,out int w,out int h)
        {
            frame=default;w=c.input?c.input.width:0;h=c.input?c.input.height:0;
            if(compare||w==0||h==0)return false;
            var doc=IsPsdWorkspace(c)?c.psd:null;
            if(doc!=null){
                w=doc.width;h=doc.height;
                var row=doc.active;
                if(row==null||row.hidden)return false;
                for(var parent=row.parent;parent!=null;parent=parent.parent)if(parent.hidden)return false;
                if(row.folder){
                    frame=PsdGroupFrame(row,h);
                }else if(row.raster){
                    var pixels=row.Image?CachedAlphaFrame(row.Image,row.outlineRevision):new RectInt(0,0,row.w,row.h);
                    frame=EditedLayerDocumentBounds(pixels,new Vector2Int(row.x,h-row.y-row.h));
                }
            }else if(focus!=null&&focus.paint&&focus.enabled&&c.edits.Contains(focus)){
                var pixels=CachedAlphaFrame(focus.canvas?(Texture)focus.canvas:focus.ink,focus.outlineRevision);
                if(!focus.replaceBase)pixels=CropIntersection(pixels,PixelRegion(focus.region,w,h));
                frame=EditedLayerDocumentBounds(pixels,focus.replaceBase?Vector2Int.zero:focus.offset);
            }
            return frame.width>0&&frame.height>0;
        }

        void DrawLayerOutline(Channel c,Rect image)
        {
            if(Event.current.type!=EventType.Repaint)return;
            Rect r;
            if(transformDrag!=null&&transformDrag.channel==c)
                r=FrameInCanvas(image,transformDrag.current,transformDrag.width,transformDrag.height);
            else{
                if(!SelectedDocumentFrame(c,out var frame,out var w,out var h))return;
                r=FrameInCanvas(image,frame,w,h);
            }
            var line=new Color(.36f,.76f,1f,.95f);
            Box(R(r.x,r.y,r.width,1),line);Box(R(r.x,r.yMax,r.width,1),line);
            Box(R(r.x,r.y,1,r.height),line);Box(R(r.xMax,r.y,1,r.height),line);
            float corner=Mathf.Min(7,Mathf.Min(r.width,r.height)*.5f);
            if(corner>=2){
                Box(R(r.x,r.y,corner,2),line);Box(R(r.xMax-corner,r.y,corner,2),line);
                Box(R(r.x,r.yMax-1,corner,2),line);Box(R(r.xMax-corner,r.yMax-1,corner,2),line);
            }
            if(tool==MoveTool&&!brushEyedropper&&CanTransformRaster(c))DrawRasterHandles(r);
        }

        static int CanvasHistoryDirection(Event ev)
        {
            if(ev.type==EventType.ValidateCommand||ev.type==EventType.ExecuteCommand)
                return ev.commandName=="Undo"?-1:ev.commandName=="Redo"?1:0;
            if(ev.type!=EventType.KeyDown||!(ev.control||ev.command)||ev.alt)return 0;
            if(ev.keyCode==KeyCode.Y)return 1;
            return ev.keyCode==KeyCode.Z?(ev.shift?1:-1):0;
        }

        bool HandleCanvasHistory(Group g,Channel c,Event ev)
        {
            if(transformDrag!=null||moveDrag!=null||canvasGestureControl!=0||liquifyControl!=0||compare||renaming!=null||EditorGUIUtility.editingTextField)return false;
            int direction=CanvasHistoryDirection(ev);
            if(direction==0)return false;
            bool redo=direction>0;
            if(ev.type!=EventType.ValidateCommand&&(redo?CanRedo:CanUndo))Run(()=>History(g,c,redo));
            ev.Use();
            return true;
        }
    }
}
