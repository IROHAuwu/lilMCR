using static Chromaloom.PhotoCraftText;
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        // Project PNGs are copied into editable pixels. Import does not write to the source asset
        // or rely on its Read/Write flag; Sprite import mode also works via the main Texture2D.
        static readonly System.Collections.Generic.HashSet<string> LayerImageExtensions=
            new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase){
                ".png",".jpg",".jpeg",".jpe",".tga",".bmp",".tif",".tiff",".gif",
                ".psd",".psb",".exr",".hdr",".dds",".iff",".pict",".pct",".webp",".svg",".avif",".heic",".heif",".ico"
            };
        static Texture2D ResolveProjectPng(string[] paths,UnityEngine.Object[] references)
        {
            // Project window drag payloads differ by list/grid view and import mode.
            // A single PNG can provide a path, a Sprite, a Texture2D or both objects.
            var matches=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Collect(string path)
            {
                if(string.IsNullOrWhiteSpace(path))return;
                path=path.Replace('\\','/');
                if(Path.IsPathRooted(path))path=FileUtil.GetProjectRelativePath(path);
                if(!string.IsNullOrEmpty(path)&&path.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)&&
                   LayerImageExtensions.Contains(Path.GetExtension(path)))matches.Add(path);
            }
            if(paths!=null)foreach(var path in paths)Collect(path);
            if(references!=null)foreach(var entry in references)if(entry)Collect(AssetDatabase.GetAssetPath(entry));
            if(matches.Count!=1)return null;
            foreach(var path in matches)return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            return null;
        }

        static Texture2D DraggedProjectPng()=>ResolveProjectPng(DragAndDrop.paths,DragAndDrop.objectReferences);

        bool HandleLayerPngDrop(Group g,Channel c,Rect hit,Edit edit=null,PsdIndex.Row row=null,int where=-1,bool intoPsd=false)
        {
            var ev=Event.current;
            if(ev.type!=EventType.DragUpdated&&ev.type!=EventType.DragPerform)return false;
            if(!GUI.enabled||compare||!g.source||!g.source.HasProperty(c.tex)||hit.width<=0||hit.height<=0||!hit.Contains(ev.mousePosition))return false;
            var png=DraggedProjectPng();
            if(!png)return false;
            var doc=intoPsd||row!=null||IsPsdWorkspace(c)?c.psd:null;
            if(doc!=null&&!PsdIndex.CanInsertPng(row,where))
            {
                DragAndDrop.visualMode=DragAndDropVisualMode.Rejected;
                ev.Use();
                return true;
            }
            DragAndDrop.visualMode=DragAndDropVisualMode.Copy;
            if(ev.type==EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                Run(()=>PlaceProjectPng(g,c,png,Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(png)),edit,row,where,intoPsd));
            }
            ev.Use();
            return true;
        }

        static RectInt CenteredPngBox(int sourceW,int sourceH,int width,int height)
        {
            if(sourceW<1||sourceH<1||width<1||height<1)return default;
            float scale=Mathf.Min(1,Mathf.Min(width/(float)sourceW,height/(float)sourceH));
            int w=Mathf.Clamp(Mathf.RoundToInt(sourceW*scale),1,width);
            int h=Mathf.Clamp(Mathf.RoundToInt(sourceH*scale),1,height);
            return new RectInt((width-w)/2,(height-h)/2,w,h);
        }

        bool PlaceProjectPng(Group g,Channel c,Texture2D png,string name,Edit edit=null,PsdIndex.Row row=null,int where=-1,bool intoPsd=false)
        {
                        if(compare||!png)return false;
            if(!c.input){
                Replace(g,c,png);
                return c.input==png;
            }
            var d=intoPsd||row!=null||IsPsdWorkspace(c)?c.psd:null;
            int w=d==null?c.input.width:d.width,h=d==null?c.input.height:d.height;
            var box=CenteredPngBox(png.width,png.height,w,h);
            if(box.width<1||box.height<1)return false;
            long retainedPixels=d==null?(long)w*h:(long)box.width*box.height;
            if(retainedPixels*4+(d==null?0:12)>HistoryBudget){SetPngDropBudgetMessage();return false;}
            // Stage before insertion so a failed GPU copy leaves selection and the layer stack unchanged.
            var old=RenderTexture.active;
            bool gamma=GL.sRGBWrite;
            PsdIndex sourcePsd=null;
            try{
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                Texture pixelSource=png;
                string sourcePath=AssetDatabase.GetAssetPath(png);
                if(!string.IsNullOrEmpty(sourcePath)&&sourcePath.EndsWith(".psd",StringComparison.OrdinalIgnoreCase)){
                    // Imported compatibility previews can contain a white matte.
                    // Rasterize a supported PSD independently, preserving visible transparency.
                    try{
                        sourcePsd=new PsdIndex(sourcePath);
                        var composite=sourcePsd.PreviewComposite(png.width,png.height,out _);
                        if(composite)pixelSource=composite;
                    }catch(IOException){
                        // For unsupported or unreadable PSD files Unity's imported preview is the fallback.
                    }catch(InvalidDataException){
                        // Valid flattened PSDs without layer records also fall back to Unity's imported texture.
                    }
                }
                bool placed=d!=null?InsertPsdPng(g,c,d,pixelSource,box,name,row,where):
                    InsertMaterialPng(g,c,pixelSource,box,name,edit,where);
                if(!placed)SetPngDropBudgetMessage();
                return placed;
            }
            finally{GL.sRGBWrite=gamma;RenderTexture.active=old;sourcePsd?.Clear();}
        }

        void SetPngDropBudgetMessage()
        {
            message=L("無法加入圖片並保留復原。請確認圖層未鎖定，以及圖層未超過復原記憶體上限。",
                      "画像を追加して元に戻す履歴を保持できません。レイヤーのロックと履歴のメモリ上限を確認してください。");
        }

        bool InsertMaterialPng(Group g,Channel c,Texture png,RectInt box,string name,Edit target,int where)
        {
            var layer=new Edit{paint=true,title=name};
            int targetIndex=target==null?-1:c.edits.IndexOf(target);
            int index=targetIndex<0?c.edits.Count:targetIndex+(where<=0?1:0);
            if(c.edits.Count>0&&c.edits[0].replaceBase)index=Mathf.Max(index,1);
            var previous=focus;
            var previousMain=showPsdMainColor;
            var previousOriginal=showOriginalLayerTone;
            int previousFrame=frameMode,previousTool=tool;
            bool attached=false,registered=false;
            try{
                c.Canvas(layer);
                if(!layer.canvas||!layer.canvas.IsCreated())return false;
                WriteClipboard(Fx,layer.canvas,box,png);
                if(!RememberLayout(c,()=>{
                    if(attached){
                        c.edits.Remove(layer);attached=false;
                        focus=previous;frameMode=previousFrame;tool=previousTool;
                        showPsdMainColor=previousMain;showOriginalLayerTone=previousOriginal;
                    }else{
                        c.edits.Insert(Mathf.Clamp(index,0,c.edits.Count),layer);attached=true;
                        SelectImportedPng(layer);
                    }
                    UpdateLayer(g,c);Repaint();
                },EstimateEditBytes(layer),()=>{if(!attached)layer.Clear();}))return false;
                registered=true;
                c.edits.Insert(index,layer);attached=true;
                SelectImportedPng(layer);
                UpdateLayer(g,c);Repaint();return true;
            }finally{
                if(!registered)layer.Clear();
            }
        }

        void SelectImportedPng(Edit layer)
        {
            focus=layer;tool=MoveTool;frameMode=0;
            showOriginalLayerTone=showPsdMainColor=false;
            scroll=Vector2.zero;
        }

        bool InsertPsdPng(Group g,Channel c,PsdIndex d,Texture png,RectInt box,string name,PsdIndex.Row target,int where)
        {
            if(!PsdIndex.CanInsertPng(target,where))return false;
            var parent=target==null?null:where==0&&target.folder?target:target.parent;
            var list=parent==null?d.roots:parent.children;
            int targetIndex=target==null?-1:list.IndexOf(target);
            int index=SafePsdPngIndex(list,targetIndex<0?0:targetIndex+(where>0?1:0),where>0);
            var previous=d.active;
            var previousFocus=focus;
            bool previousMain=showPsdMainColor,previousOriginal=showOriginalLayerTone;
            int previousFrame=frameMode,previousTool=tool;
            int section=parent==null?0:parent.section;
            var row=d.ImportPngRow(png,box,name,parent);
            bool attached=false,registered=false;
            try{
                if(!RememberLayout(c,()=>{
                    if(attached){
                        list.Remove(row);attached=false;
                        if(parent!=null)parent.section=section;
                        d.active=previous;focus=previousFocus;frameMode=previousFrame;tool=previousTool;
                        showPsdMainColor=previousMain;showOriginalLayerTone=previousOriginal;
                    }else{
                        list.Insert(Mathf.Clamp(index,0,list.Count),row);attached=true;
                        if(parent!=null)parent.section=1;
                        SelectImportedPsdPng(d,row);
                    }
                    Changed(g,c);Repaint();
                },EstimateRowBytes(row),()=>{if(!attached)row.Release();}))return false;
                registered=true;
                list.Insert(index,row);attached=true;
                if(parent!=null)parent.section=1;
                SelectImportedPsdPng(d,row);
                Changed(g,c);Repaint();return true;
            }finally{
                if(!registered)row.Release();
            }
        }

        // A non-clipping row between a clipping chain and its base would accidentally
        // retarget the existing chain to the imported PNG. Land outside that chain instead.
        static int SafePsdPngIndex(System.Collections.Generic.List<PsdIndex.Row> list,int index,bool below)
        {
            if(index<=0||index>=list.Count||!list[index-1].clip)return index;
            if(!below){while(index>0&&list[index-1].clip)index--;return index;}
            while(index<list.Count&&list[index].clip)index++;
            return Mathf.Min(index+1,list.Count);
        }

        void SelectImportedPsdPng(PsdIndex d,PsdIndex.Row row)
        {
            d.active=row;focus=null;tool=MoveTool;frameMode=0;
            showOriginalLayerTone=showPsdMainColor=false;
        }
    }

    internal sealed partial class PsdIndex
    {
        internal static bool CanInsertPng(Row target,int where)
        {
            for(var a=target==null?null:where==0&&target.folder?target:target.parent;a!=null;a=a.parent)
                if(a.locked||a.hidden)return false;
            return true;
        }

        internal Row ImportPngRow(Texture png,RectInt box,string name,Row parent)
        {
            // PSD row Y is top-origin; retain a tight local render target for history/painting.
            var row=new Row{
                name=name,mode="norm",opacity=255,parent=parent,extra=new byte[12],beforeName=8,afterName=12,
                x=box.x,y=height-box.yMax,w=box.width,h=box.height,edited=true,paint=RT(box.width,box.height)
            };
            try{
                if(!row.paint.IsCreated())throw new InvalidOperationException("Photo Craft could not allocate PNG layer.");
                Graphics.Blit(png,row.paint);
                foreach(int id in new[]{-1,0,1,2})row.planes.Add(new Plane{id=id});
                return row;
            }catch{row.Release();throw;}
        }
    }
}

