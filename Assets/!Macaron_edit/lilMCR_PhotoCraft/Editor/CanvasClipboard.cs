using static Chromaloom.PhotoCraftText;
using System;
using UnityEditor;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        enum PixelCommand { None, Copy, Cut, Paste, Delete }
        Texture2D pixelClipboard;
        Vector2 clipboardOrigin;

        static PixelCommand ClipboardCommand(Event ev)
        {
            if(ev.type==EventType.ValidateCommand||ev.type==EventType.ExecuteCommand)
            {
                switch(ev.commandName)
                {
                    case "Copy": return PixelCommand.Copy;
                    case "Cut": return PixelCommand.Cut;
                    case "Paste": return PixelCommand.Paste;
                    case "Delete":
                    case "SoftDelete": return PixelCommand.Delete;
                    default: return PixelCommand.None;
                }
            }
            if(ev.type!=EventType.KeyDown||ev.alt||ev.shift)return PixelCommand.None;
            if(ev.control||ev.command)
            {
                switch(ev.keyCode)
                {
                    case KeyCode.C: return PixelCommand.Copy;
                    case KeyCode.X: return PixelCommand.Cut;
                    case KeyCode.V: return PixelCommand.Paste;
                }
                return PixelCommand.None;
            }
            return ev.keyCode==KeyCode.Delete||ev.keyCode==KeyCode.Backspace?PixelCommand.Delete:PixelCommand.None;
        }

        bool HandleClipboard(Group g,Channel c,Event ev)
        {
            if(!c.input||compare||renaming!=null||EditorGUIUtility.editingTextField||
                GUIUtility.hotControl!=0)return false;
            var command=ClipboardCommand(ev);
            if(command==PixelCommand.None)return false;
            if(ev.type!=EventType.ValidateCommand)Run(()=>EditPixels(g,c,command));
            ev.Use();
            return true;
        }

        static Vector2Int SamplePixel(Vector2 uv,int width,int height)
            => new Vector2Int(Mathf.Clamp(Mathf.FloorToInt(uv.x*width),0,width-1),
                Mathf.Clamp(Mathf.FloorToInt(uv.y*height),0,height-1));

        static Color PickCanvasColor(RenderTexture canvas,Vector2 uv)
        {
            var p=SamplePixel(uv,canvas.width,canvas.height);
            // Resolve the selected UV through a one-texel blit first. A direct
            // offset ReadPixels on a larger D3D render target can read the
            // opposite row; the 1x1 target also avoids viewport filtering.
            var pixel=ReadClipboard(canvas,new RectInt(p.x,p.y,1,1),true);
            try{return pixel.GetPixel(0,0);}
            finally{DestroyImmediate(pixel);}
        }

        static RectInt PixelRegion(Vector4 normalized,int width,int height)
        {
            int x0=Mathf.Clamp(Mathf.FloorToInt(normalized.x*width),0,width);
            int y0=Mathf.Clamp(Mathf.FloorToInt(normalized.y*height),0,height);
            int x1=Mathf.Clamp(Mathf.CeilToInt(normalized.z*width),0,width);
            int y1=Mathf.Clamp(Mathf.CeilToInt(normalized.w*height),0,height);
            return new RectInt(x0,y0,Mathf.Max(0,x1-x0),Mathf.Max(0,y1-y0));
        }

        static RectInt CropIntersection(RectInt a,RectInt b)
        {
            int x=Mathf.Max(a.xMin,b.xMin),y=Mathf.Max(a.yMin,b.yMin);
            return new RectInt(x,y,Mathf.Max(0,Mathf.Min(a.xMax,b.xMax)-x),
                Mathf.Max(0,Mathf.Min(a.yMax,b.yMax)-y));
        }

        static RectInt LocalPixels(RectInt rect,RectInt layer)
            => new RectInt(rect.x-layer.x,rect.y-layer.y,rect.width,rect.height);

        static Texture2D ReadClipboard(Texture source,RectInt p,bool keepReadable=false)
        {
            var prev=RenderTexture.active;
            bool srgb=GL.sRGBWrite;
            var tmp=RenderTexture.GetTemporary(p.width,p.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            Texture2D image=null;
            try{
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                Graphics.Blit(source,tmp,new Vector2(p.width/(float)source.width,p.height/(float)source.height),
                    new Vector2(p.x/(float)source.width,p.y/(float)source.height));
                image=new Texture2D(p.width,p.height,TextureFormat.RGBA32,false,false)
                    {filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
                RenderTexture.active=tmp;
                image.ReadPixels(new Rect(0,0,p.width,p.height),0,0,false);
                image.Apply(false,!keepReadable);
                return image;
            }catch{if(image)DestroyImmediate(image);throw;}
            finally{GL.sRGBWrite=srgb;RenderTexture.active=prev;RenderTexture.ReleaseTemporary(tmp);}
        }

        // Source/destination rectangle uses bottom-left pixel coordinates. Work on
        // a temporary RT, keeping alpha straight and preserving pixels outside it.
        static void WriteClipboard(Material fx,RenderTexture dest,RectInt rect,Texture source)
        {
            var prev=RenderTexture.active;
            bool srgb=GL.sRGBWrite;
            var tmp=RenderTexture.GetTemporary(dest.descriptor);
            try{
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                fx.SetFloat("_Mode",source?5:6);
                fx.SetVector("_PixelRect",new Vector4(rect.x/(float)dest.width,rect.y/(float)dest.height,
                    rect.width/(float)dest.width,rect.height/(float)dest.height));
                fx.SetTexture("_Overlay",source?source:Texture2D.blackTexture);
                Graphics.Blit(dest,tmp,fx);
                Graphics.CopyTexture(tmp,dest);
            }finally{GL.sRGBWrite=srgb;RenderTexture.active=prev;RenderTexture.ReleaseTemporary(tmp);}
        }

        void ClearClipboard()
        {
            if(pixelClipboard)DestroyImmediate(pixelClipboard);
            pixelClipboard=null;
        }

        Edit EditableBase(Channel c)
        {
            var layer=new Edit{paint=true,replaceBase=true,title=L("底圖工作副本","背景の作業コピー")};
            var prev=RenderTexture.active;bool srgb=GL.sRGBWrite;
            try{
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                layer.canvas=c.NewRT();
                Graphics.Blit(c.input,layer.canvas);
                c.edits.Insert(0,layer);
                return layer;
            }catch{layer.Clear();throw;}
            finally{GL.sRGBWrite=srgb;RenderTexture.active=prev;}
        }

        void EditPixels(Group g,Channel c,PixelCommand command)
        {
            if(!c.input||compare)return;
            var d=IsPsdWorkspace(c)?c.psd:null;
            int w=d!=null?d.width:c.input.width,h=d!=null?d.height:c.input.height;
            var full=new RectInt(0,0,w,h);
            var sel=PixelRegion(region,w,h);
            if(command==PixelCommand.Paste)
            {
                if(!pixelClipboard){message=L("沒有已複製的像素","コピーしたピクセルがありません");return;}
                var pos=!sel.Equals(full)&&sel.width>0&&sel.height>0
                    ?new Vector2Int(sel.xMin,sel.yMax-pixelClipboard.height)
                    :new Vector2Int(Mathf.FloorToInt(clipboardOrigin.x*w),Mathf.FloorToInt(clipboardOrigin.y*h));
                pos.x=Mathf.Clamp(pos.x,Mathf.Min(0,w-pixelClipboard.width),Mathf.Max(0,w-pixelClipboard.width));
                pos.y=Mathf.Clamp(pos.y,Mathf.Min(0,h-pixelClipboard.height),Mathf.Max(0,h-pixelClipboard.height));
                var box=new RectInt(pos.x,pos.y,pixelClipboard.width,pixelClipboard.height);
                if(d!=null){
                    var before=new PsdTreeState(d);
                    d.Add(false);var row=d.active;row.name=L("貼上","貼り付け");
                    var after=new PsdTreeState(d);bool detached=false;
                    try{
                        WriteClipboard(Fx,row.paint,box,pixelClipboard);
                        if(!RememberLayout(c,()=>{
                            if(detached)after.Apply(d);else before.Apply(d);
                            detached=!detached;frameMode=2;Changed(g,c);
                        },EstimateRowBytes(row),()=>{if(detached)row.Release();}))
                            throw new InvalidOperationException(L("貼上超過 Undo 記憶體上限。","貼り付けが履歴メモリ上限を超えています。"));
                    }catch{before.Apply(d);row.Release();throw;}
                    Changed(g,c);
                }else{
                    var layer=new Edit{paint=true,title=L("貼上","貼り付け")};
                    var prev=RenderTexture.active;
                    try{
                        c.Canvas(layer);
                        WriteClipboard(Fx,layer.canvas,box,pixelClipboard);
                        if(!RememberMaterialLayer(g,c,layer,c.edits.Count,false))
                            throw new InvalidOperationException(L("貼上超過 Undo 記憶體上限。","貼り付けが履歴メモリ上限を超えています。"));
                        c.edits.Add(layer);focus=layer;UpdateLayer(g,c);
                    }catch{if(!c.edits.Contains(layer))layer.Clear();throw;}
                    finally{RenderTexture.active=prev;}
                }
                tool=MoveTool;return;
            }

            var a=d?.active;
            var e=focus!=null&&c.edits.Contains(focus)?focus:null;
            if(e==null&&d==null&&c.psd==null)e=c.edits.Find(x=>x.replaceBase);
            bool mutating=command==PixelCommand.Cut||command==PixelCommand.Delete;
            if(d!=null&&(!(a?.raster??false)||a.special||a.hidden||(mutating&&a.locked)))
            {
                message=L("請選擇可見的 PSD 像素層；剪下或刪除前請先解鎖。",
                          "表示中のPSDピクセルレイヤーを選び、切り取り・削除の前にロックを解除してください。");
                return;
            }
            if(d==null&&((e!=null&&(!e.paint||!e.enabled))||(e==null&&mutating&&c.psd!=null)))
            {
                message=L("請選擇可見的繪製層；要修改 PSD 底圖請切換至 PSD 像素層。",
                          "表示中の描画レイヤーを選択してください。PSDの元画像はPSDピクセルレイヤーで編集してください。");
                return;
            }
            var rb=a!=null?new RectInt(a.x,h-a.y-a.h,a.w,a.h):
                e!=null&&!e.replaceBase?new RectInt(e.offset.x,e.offset.y,w,h):full;
            var area=CropIntersection(sel,rb);
            if(area.width==0||area.height==0){message=L("選區與像素層沒有交集","選択範囲にレイヤーのピクセルがありません");return;}
            var local=LocalPixels(area,rb);
            var old=RenderTexture.active;
            Texture2D copied=null;
            try{
                if(command!=PixelCommand.Delete)
                {
                    Texture source;
                    if(a!=null){d.Load(a);source=a.Image;}
                    else if(e!=null){c.Canvas(e);source=e.canvas;}
                    else source=(c.psd!=null?(Texture)c.psd.PreviewComposite(w,h,out _):null)??c.input;
                    copied=ReadMaskedClipboard(source,local,area,w,h);
                }
                if(mutating)
                {
                    ReleaseLiquify();
                    if(a!=null){
                        BeginPixels(c);SnapshotPixels(c,a.paint,local,null,a);ClearMaskedClipboard(a.paint,local,area,w,h);a.pixelRevision++;a.outlineRevision++;Changed(g,c);
                    }else if(e==null){
                        e=EditableBase(c);
                        try{
                            ClearMaskedClipboard(e.canvas,local,area,w,h);
                            if(!RememberMaterialLayer(g,c,e,0,false))
                                throw new InvalidOperationException(L("此操作超出 Undo 記憶體上限，請先儲存。","履歴メモリ上限を超えています。先に保存してください。"));
                            focus=e;e.outlineRevision++;UpdateLayer(g,c);
                        }catch{c.edits.Remove(e);e.Clear();throw;}
                    }else{
                        c.Canvas(e);
                        SnapshotPixels(c,e.canvas,local,e);ClearMaskedClipboard(e.canvas,local,area,w,h);e.outlineRevision++;UpdateLayer(g,c);
                    }
                }
                if(copied){
                    ClearClipboard();
                    pixelClipboard=copied;copied=null;
                    clipboardOrigin=new Vector2(area.x/(float)w,area.y/(float)h);
                }
            }finally{RenderTexture.active=old;if(copied)DestroyImmediate(copied);}
        }
    }
}
