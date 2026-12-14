using static Chromaloom.PhotoCraftText;
using UnityEditor;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        sealed class RasterTransformState
        {
            internal readonly RenderTexture pixels;
            readonly RectInt geometry;
            readonly bool edited;
            readonly PsdIndex.Plane alpha;
            internal RasterTransformState(RasterTransform op)
            {
                var a=op.row;
                pixels=a!=null?a.paint:op.layer.canvas;
                geometry=a!=null?PsdRasterRect(op.doc,a):new RectInt(op.layer.offset,Vector2Int.zero);
                edited=a!=null&&a.edited;
                alpha=a?.planes.Find(p=>p.id==-1);
            }
            internal void Apply(RasterTransform op)
            {
                var a=op.row;
                if(a==null){op.layer.canvas=pixels;op.layer.offset=geometry.position;op.layer.outlineRevision++;return;}
                a.paint=pixels;a.x=geometry.x;a.y=op.doc.height-geometry.yMax;a.w=geometry.width;a.h=geometry.height;a.edited=edited;
                var current=a.planes.Find(p=>p.id==-1);
                if(current!=alpha){if(current!=null)a.planes.Remove(current);if(alpha!=null)a.planes.Insert(0,alpha);}
                a.outlineRevision++;a.pixelRevision++;
            }
        }

        sealed class RasterTransform
        {
            internal Group group;
            internal Channel channel;
            internal PsdIndex doc;
            internal PsdIndex.Row row;
            internal Edit layer;
            internal Texture original;
            internal RenderTexture preview;
            internal RasterTransformState before;
            internal RectInt sourceBox,start,current;
            internal Vector2 anchor;
            internal Vector2Int edge;
            internal int width,height,control;
            internal bool groupDirty,docDirty;
        }

        static readonly Vector2Int[] RasterHandles={
            new Vector2Int(-1,1),new Vector2Int(1,1),new Vector2Int(1,-1),new Vector2Int(-1,-1),
            new Vector2Int(0,1),new Vector2Int(1,0),new Vector2Int(0,-1),new Vector2Int(-1,0)};
        RasterTransform transformDrag;
        Material transformMaterial;

        bool CanTransformRaster(Channel c)
        {
            if(!c.input)return false;
            if(IsPsdWorkspace(c)){
                var row=c.psd.active;
                return CanMovePsdLayer(row)&&!row.planes.Exists(p=>p.id>2);
            }
            return focus!=null&&focus.paint&&focus.enabled&&!focus.replaceBase&&focus.mask<0&&
                focus.region==FullSelection&&c.edits.Contains(focus);
        }

        static Vector2 RasterHandlePosition(Rect box,Vector2Int edge)
            =>new Vector2(edge.x<0?box.xMin:edge.x>0?box.xMax:box.center.x,
                edge.y>0?box.yMin:edge.y<0?box.yMax:box.center.y);

        void DrawRasterHandles(Rect frame)
        {
            foreach(var h in RasterHandles){
                bool corner=h.x!=0&&h.y!=0;
                if(!corner&&(h.x==0&&frame.width<18||h.y==0&&frame.height<18))continue;
                var p=RasterHandlePosition(frame,h);
                Box(R(p.x-4,p.y-4,8,8),new Color(.11f,.17f,.24f,.98f),1);
                Box(R(p.x-3,p.y-3,6,6),new Color(.62f,.87f,1,1),1);
            }
        }

        static RectInt ResizeRasterRect(RectInt start,Vector2Int edge,Vector2Int delta,bool unconstrained,Vector2Int limits)
        {
            int w=edge.x==0?start.width:Mathf.Clamp(start.width+edge.x*delta.x,1,limits.x);
            int h=edge.y==0?start.height:Mathf.Clamp(start.height+edge.y*delta.y,1,limits.y);
            if(!unconstrained&&edge.x!=0&&edge.y!=0){
                float sx=w/(float)start.width,sy=h/(float)start.height;
                float scale=Mathf.Abs(sx-1)>Mathf.Abs(sy-1)?sx:sy;
                float ceiling=Mathf.Min(limits.x/(float)start.width,limits.y/(float)start.height);
                scale=Mathf.Clamp(scale,Mathf.Min(1f/start.width,1f/start.height),ceiling);
                w=Mathf.Clamp(Mathf.RoundToInt(start.width*scale),1,limits.x);
                h=Mathf.Clamp(Mathf.RoundToInt(start.height*scale),1,limits.y);
            }
            return new RectInt(edge.x<0?start.xMax-w:start.x,edge.y<0?start.yMax-h:start.y,w,h);
        }

        bool BeginLayerTransform(Group g,Channel c,Vector2 point,int control,Vector2Int edge)
        {
            if(compare||!CanTransformRaster(c))return false;
            FinishLiquifyGesture();ReleaseLiquify();
            var d=IsPsdWorkspace(c)?c.psd:null;var row=d?.active;
            var op=new RasterTransform{doc=d,row=row,layer=d==null?focus:null,group=g,channel=c,
                anchor=point,edge=edge,control=control,groupDirty=g.dirty,docDirty=d!=null&&d.dirty};
            var old=RenderTexture.active;bool srgb=GL.sRGBWrite;
            try{
                if(d!=null){d.Load(row);op.original=row.Image;}
                else{GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;c.Canvas(op.layer);op.original=op.layer.canvas;}
            }finally{GL.sRGBWrite=srgb;RenderTexture.active=old;}
            if(!op.original||!SelectedDocumentFrame(c,out var bounds,out op.width,out op.height))return false;
            var offset=d==null?op.layer.offset:PsdRasterRect(d,row).position;
            op.sourceBox=new RectInt(bounds.position-offset,bounds.size);
            op.before=new RasterTransformState(op);
            op.start=op.current=bounds;transformDrag=op;
            return true;
        }

        Material RasterTransformMaterial()
        {
            if(!transformMaterial){
                var sh=Shader.Find("Hidden/Chromaloom/LayerTransform");
                if(!sh||!sh.isSupported)throw new System.InvalidOperationException(L("此裝置不支援圖層變形。","この環境ではレイヤー変形に対応していません。"));
                transformMaterial=new Material(sh){hideFlags=HideFlags.HideAndDontSave};
            }
            return transformMaterial;
        }

        bool ApplyLayerTransform(RectInt target)
        {
            var op=transformDrag;
            if(op==null||target.Equals(op.current)||target.width<=0||target.height<=0)return false;
            var previous=op.preview;
            if(target.Equals(op.start)){
                op.before.Apply(op);op.current=op.start;op.preview=null;
                RefreshTransformedLayer(op);
                op.group.dirty=op.groupDirty;if(op.doc!=null)op.doc.dirty=op.docDirty;
                if(previous)DestroyImmediate(previous);
                return true;
            }
            int rw=op.doc==null?op.width:target.width,rh=op.doc==null?op.height:target.height;
            if(target.width>rw||target.height>rh||rw>SystemInfo.maxTextureSize||rh>SystemInfo.maxTextureSize||
                4L*rw*rh>HistoryBudget||EstimateBufferBytes(op.before.pixels)>HistoryBudget){
                message=L("變形尺寸超過圖層或 Undo 記憶體上限。","変形サイズがレイヤーまたは履歴メモリの上限を超えています。");
                Repaint();return false;
            }
            bool inBounds=op.doc==null&&target.x>=0&&target.y>=0&&target.xMax<=rw&&target.yMax<=rh;
            var destOrigin=inBounds?target.position:Vector2Int.zero;
            var nextOffset=inBounds?Vector2Int.zero:target.position;
            // Reuse the ordinary full-document scratch target. PSD keeps a tight
            // rectangle and only reallocates when its destination pixel size changes.
            bool reuse=previous&&previous.width==rw&&previous.height==rh;
            var dst=reuse?previous:new RenderTexture(rw,rh,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){
                hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            var active=RenderTexture.active;bool oldGamma=GL.sRGBWrite;
            try{
                if(!dst.IsCreated()&&!dst.Create())throw new System.InvalidOperationException("Photo Craft could not allocate the layer transform buffer.");
                var fx=RasterTransformMaterial();
                var q=op.sourceBox;
                fx.SetVector("_SourceRect",new Vector4(q.x,q.y,q.width,q.height));
                fx.SetVector("_SourceSize",new Vector4(op.original.width,op.original.height,1f/op.original.width,1f/op.original.height));
                fx.SetVector("_DestRect",new Vector4(destOrigin.x/(float)rw,destOrigin.y/(float)rh,target.width/(float)rw,target.height/(float)rh));
                fx.SetVector("_Footprint",new Vector4(q.width/(float)target.width,q.height/(float)target.height,0,0));
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                Graphics.Blit(op.original,dst,fx);
            }catch{if(!reuse&&dst)DestroyImmediate(dst);throw;}
            finally{GL.sRGBWrite=oldGamma;RenderTexture.active=active;}
            if(op.row!=null){
                var a=op.row;
                a.paint=dst;a.x=target.x;a.y=op.height-target.yMax;a.w=target.width;a.h=target.height;a.edited=true;
                if(!a.planes.Exists(p=>p.id==-1))a.planes.Insert(0,new PsdIndex.Plane{id=-1});
                a.outlineRevision++;a.pixelRevision++;
            }else{op.layer.canvas=dst;op.layer.offset=nextOffset;op.layer.outlineRevision++;}
            op.preview=dst;op.current=target;
            RefreshTransformedLayer(op);
            if(previous&&!reuse)DestroyImmediate(previous);
            return true;
        }

        void RefreshTransformedLayer(RasterTransform op)
        {
            if(op.doc!=null){op.doc.active=op.row;focus=null;frameMode=2;Changed(op.group,op.channel);}
            else{focus=op.layer;UpdateLayer(op.group,op.channel);}
            Repaint();
        }

        void EndLayerTransform(bool cancel)
        {
            var op=transformDrag;if(op==null)return;
            transformDrag=null;
            if(op.control!=0&&GUIUtility.hotControl==op.control)GUIUtility.hotControl=0;
            if(!op.preview){Repaint();return;}
            var detached=op.before;
            long cost=System.Math.Max(EstimateBufferBytes(detached.pixels),EstimateBufferBytes(op.preview));
            if(!cancel&&RememberLayout(op.channel,()=>{
                var next=new RasterTransformState(op);
                detached.Apply(op);detached=next;RefreshTransformedLayer(op);
            },cost,()=>{if(detached.pixels)DestroyImmediate(detached.pixels);})){
                // Do not hold either snapshot in the auxiliary gesture object after commit.
                op.preview=null;op.before=null;op.original=null;return;
            }
            op.before.Apply(op);DestroyImmediate(op.preview);
            RefreshTransformedLayer(op);
            op.group.dirty=op.groupDirty;if(op.doc!=null)op.doc.dirty=op.docDirty;
        }

        bool LayerTransformCanvasEvent(Group g,Channel c,Rect image,Vector2 mouse,bool inside,int control,Event e)
        {
            var active=transformDrag;
            if(active!=null){
                if(e.type==EventType.MouseDrag&&GUIUtility.hotControl==active.control){
                    var delta=CanvasDelta(mouse-active.anchor,image,active.width,active.height);
                    var max=active.doc==null?new Vector2Int(active.width,active.height):new Vector2Int(SystemInfo.maxTextureSize,SystemInfo.maxTextureSize);
                    var target=ResizeRasterRect(active.start,active.edge,delta,e.shift,max);
                    Run(()=>ApplyLayerTransform(target));e.Use();return true;
                }
                if(e.rawType==EventType.MouseUp){
                    Run(()=>EndLayerTransform(false));if(e.type!=EventType.Used)e.Use();return true;
                }
                if(e.type==EventType.ScrollWheel){e.Use();return true;}
                return false;
            }
            if(tool!=MoveTool||!inside||spacePan||brushEyedropper||!CanTransformRaster(c)||
               e.type!=EventType.MouseDown&&e.type!=EventType.Repaint&&e.type!=EventType.MouseMove||
               !SelectedDocumentFrame(c,out var bounds,out int width,out int height))return false;
            var frame=FrameInCanvas(image,bounds,width,height);
            var nearest=Vector2Int.zero;float min=64;
            foreach(var h in RasterHandles){
                bool corner=h.x!=0&&h.y!=0;
                if(!corner&&(h.x==0&&frame.width<18||h.y==0&&frame.height<18))continue;
                var p=RasterHandlePosition(frame,h);
                var cursor=h.x==0?MouseCursor.ResizeVertical:h.y==0?MouseCursor.ResizeHorizontal:
                    h.x==h.y?MouseCursor.ResizeUpRight:MouseCursor.ResizeUpLeft;
                EditorGUIUtility.AddCursorRect(R(p.x-6,p.y-6,12,12),cursor);
                float dist=(mouse-p).sqrMagnitude;
                if(dist<min){min=dist;nearest=h;}
            }
            if(nearest==Vector2Int.zero||e.type!=EventType.MouseDown||e.button!=0||e.alt)return false;
            GUI.FocusControl(null);EditorGUIUtility.editingTextField=false;
            Run(()=>{if(BeginLayerTransform(g,c,mouse,control,nearest))GUIUtility.hotControl=control;});
            e.Use();return true;
        }
    }
}