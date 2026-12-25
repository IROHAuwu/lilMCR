using static Chromaloom.PhotoCraftText;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        const int HistoryLimit=48,HistoryTile=256;
        const long HistoryBudget=128L*1024*1024;
        sealed class HistoryTileCopy
        {
            internal RectInt box;
            internal RenderTexture pixels,coverage;
        }
        sealed class HistoryStep
        {
            internal Channel channel; internal Group group;
            internal Edit layer;
            internal PsdIndex.Row row;
            internal RenderTexture live;
            internal Action swapLayout,discard;
            internal bool overflow,limited; internal PsdStrokeGrowth growth; internal string cropNotice; internal bool cropNoticeShown;
            internal long bytes;
            internal float brushRadius,brushHardness,brushFlow,brushOpacity,strokeCarry;
            internal bool strokeStarted;
            internal Vector4 brushSelection;
            internal Color brushColor; internal int brushBlend;
            internal readonly HashSet<Vector2Int> indexes=new HashSet<Vector2Int>();
            internal readonly List<HistoryTileCopy> tiles=new List<HistoryTileCopy>();
        }

        readonly List<HistoryStep> past=new List<HistoryStep>(),future=new List<HistoryStep>();
        HistoryStep pendingHistory;
        long historyBytes;
        bool CanUndo=>past.Count>0;
        bool CanRedo=>future.Count>0;

        void FreeStep(HistoryStep step)
        {
            historyBytes-=step.bytes;step.discard?.Invoke();step.discard=null;
            foreach(var t in step.tiles){
                if(t.pixels)DestroyImmediate(t.pixels);
                if(t.coverage)DestroyImmediate(t.coverage);
            }
            step.tiles.Clear();step.indexes.Clear();step.bytes=0;
        }

        void ClearSteps(List<HistoryStep> list)
        {
            foreach(var step in list)FreeStep(step);
            list.Clear();
        }

        void ClearUndo()
        {
            ClearPropertyAdjustment();
            if(pendingHistory!=null){FreeStep(pendingHistory);pendingHistory=null;}
            ClearSteps(past);ClearSteps(future);
        }

        void EvictFirst()
        {
            var first=past[0];past.RemoveAt(0);FreeStep(first);
        }

        void RecordHistory(HistoryStep step)
        {
            ClearSteps(future);
            while(past.Count>=HistoryLimit)EvictFirst();
            step.group=groups.Find(g=>g.channels!=null&&System.Array.IndexOf(g.channels,step.channel)>=0);past.Add(step);
        }

        bool RememberLayout(Channel c,Action swap,long retainedBytes=0,Action discard=null)
        {
            FlushPropertyAdjustment();
            FinishStrokeHistory();
            if(retainedBytes<0||retainedBytes>HistoryBudget)return false;
            ClearSteps(future);
            while(historyBytes+retainedBytes>HistoryBudget&&past.Count>0)EvictFirst();
            historyBytes+=retainedBytes;
            RecordHistory(new HistoryStep{channel=c,swapLayout=swap,bytes=retainedBytes,discard=discard});
            return true;
        }



        static long EstimateBufferBytes(Texture texture)
        {
            if(!texture)return 0;
            long pixels=(long)texture.width*texture.height;
            // Rendered edit buffers are ARGB32. A CPU-readable texture has a second copy.
            return pixels*(texture is RenderTexture||!texture.isReadable?4:8);
        }

        static long EstimateEditBytes(Edit e)=>EstimateBufferBytes(e.canvas)+EstimateBufferBytes(e.alpha);

        static long EstimateRowBytes(PsdIndex.Row a)=>EstimateBufferBytes(a.paint)+EstimateBufferBytes(a.pixels)+
            EstimateBufferBytes(a.mask)+EstimateBufferBytes(a.ramp)+(a.userMask?.pixels?.LongLength??0)+
            (a.extra?.LongLength??0);

        struct LayerAttributes
        {
            readonly Vector4 channelTone,baseTone,editTone,range,area; readonly PhotoLevels channelLevels,baseLevels;
            readonly Color color,tint;
            readonly float amount,mid,baseTransparency;
            readonly int blend,mask;
            readonly string title,maskName;
            readonly bool channelEnabled,editEnabled;
            internal LayerAttributes(Channel c,Edit e)
            {
                channelTone=c.tone;baseTone=c.baseTone;channelLevels=c.levels;baseLevels=c.baseLevels;baseTransparency=c.baseTransparency;color=c.color;blend=c.blend;channelEnabled=c.enabled;
                editTone=e?.tone??Vector4.zero;range=e?.range??Vector4.zero;area=e?.region??Vector4.zero;
                tint=e?.tint??Color.white;amount=e?.amount??0;mid=e?.mid??0;editEnabled=e?.enabled??false;
                title=e?.title;mask=e?.mask??-1;maskName=e?.maskName;
            }
            internal bool Same(Channel c,Edit e,bool ignoreChannelAlpha=false)
            {
                if(e==null){
                    var tintColor=c.color;
                    if(ignoreChannelAlpha)tintColor.a=color.a;
                    return channelTone==c.tone&&baseTone==c.baseTone&&channelLevels.Same(c.levels)&&baseLevels.Same(c.baseLevels)&&baseTransparency==c.baseTransparency&&color==tintColor&&blend==c.blend&&channelEnabled==c.enabled;
                }
                return e.tone==editTone&&e.range==range&&e.region==area&&e.tint==tint&&e.amount==amount&&
                    e.mid==mid&&e.enabled==editEnabled&&e.title==title&&e.mask==mask&&e.maskName==maskName;
            }
            internal void Apply(Channel c,Edit e)
            {
                if(e==null){c.tone=channelTone;c.baseTone=baseTone;c.levels=channelLevels;c.baseLevels=baseLevels;c.baseTransparency=baseTransparency;c.color=color;c.blend=blend;c.enabled=channelEnabled;return;}
                e.tone=editTone;e.range=range;e.region=area;e.tint=tint;e.amount=amount;e.mid=mid;e.enabled=editEnabled;e.title=title;
                if(e.mask!=mask||e.maskName!=maskName){if(e.alpha)DestroyImmediate(e.alpha);e.alpha=null;e.maskRevision=-1;}
                e.mask=mask;e.maskName=maskName;
            }
        }

        void UpdateLayerAttributes(Group g,Channel c,Edit e,LayerAttributes previous)
        {
            // Channel opacity is applied after the raster/PSD stack, so the
            // slider and its undo need not re-blend the document on every tick.
            if(e==null&&c.number>0&&previous.Same(c,null,true))UpdateLayerAppearance(g,c);
            else UpdateLayer(g,c);
        }

        void SaveLayerAttributes(Group g,Channel c,Edit e,LayerAttributes previous)
        {
            RememberProperty(c,(object)e??c,()=>{
                var next=new LayerAttributes(c,e);previous.Apply(c,e);previous=next;
                focus=e;frameMode=0;UpdateLayerAttributes(g,c,e,next);
            },()=>!previous.Same(c,e));
        }

        bool RememberMaterialLayer(Group g,Channel c,Edit layer,int index,bool detached)
        {
            long cost=EstimateEditBytes(layer);
            if(layer.paint&&!layer.canvas&&c.input)cost+=(long)c.input.width*c.input.height*4;
            return RememberLayout(c,()=>{
                if(detached){c.edits.Insert(Mathf.Clamp(index,0,c.edits.Count),layer);focus=layer;}
                else{c.edits.Remove(layer);if(focus==layer)focus=null;}
                detached=!detached;UpdateLayer(g,c);
            },cost,()=>{if(detached)layer.Clear();});
        }

        void DeleteMaterialLayer(Group g,Channel c,Edit layer)
        {
            int i=c.edits.IndexOf(layer);
            if(i<0)return;
            if(!RememberMaterialLayer(g,c,layer,i,true))
                throw new InvalidOperationException(L("此圖層超出 Undo 記憶體上限，請先儲存。","履歴メモリ上限を超えています。先に保存してください。"));
            c.edits.RemoveAt(i);focus=null;UpdateLayer(g,c);
        }

        // Upstream PhotoCraft paints into a sparse surface outside existing raster
        // content. Unity stores a contiguous RT: grow a cropped PSD layer once to
        // the canvas union, preserving its offset and any pixels outside the canvas.
        sealed class PsdRasterSnapshot
        {
            readonly int x,y,w,h;
            readonly bool edited;
            readonly PsdIndex.Plane alpha;
            internal readonly RenderTexture paint;
            internal PsdRasterSnapshot(PsdIndex.Row row)
            {
                x=row.x;y=row.y;w=row.w;h=row.h;edited=row.edited;paint=row.paint;
                alpha=row.planes.Find(p=>p.id==-1);
            }
            internal void Apply(PsdIndex.Row row)
            {
                row.x=x;row.y=y;row.w=w;row.h=h;row.edited=edited;row.paint=paint;
                var plane=row.planes.Find(p=>p.id==-1);
                if(plane!=alpha){if(plane!=null)row.planes.Remove(plane);if(alpha!=null)row.planes.Insert(0,alpha);}
                row.pixelRevision++;row.outlineRevision++;
            }
        }
        sealed class PsdStrokeGrowth
        {
            internal Group group;
            internal Channel channel;
            internal PsdIndex.Row row;
            internal PsdRasterSnapshot alternate;
            internal long bytes;
            internal bool groupDirty,psdDirty;
            internal void DisposeDetached(){if(alternate.paint)DestroyImmediate(alternate.paint);}
            internal void Swap()
            {
                var next=new PsdRasterSnapshot(row);
                alternate.Apply(row);alternate=next;
            }
        }

        static RectInt PsdRasterRect(PsdIndex d,PsdIndex.Row a)=>new RectInt(a.x,d.height-a.y-a.h,a.w,a.h);

        static RectInt PsdCanvasUnion(PsdIndex d,RectInt source)
        {
            int minX=Mathf.Min(0,source.xMin),minY=Mathf.Min(0,source.yMin);
            return new RectInt(minX,minY,Mathf.Max(d.width,source.xMax)-minX,Mathf.Max(d.height,source.yMax)-minY);
        }

        void BeginPsdBrushStroke(Group g,Channel c,bool erasing)
        {
            var d=c.psd;var row=d?.active;
            if(!PsdIndex.CanPaint(row))return;
            var current=PsdRasterRect(d,row);
            var whole=PsdCanvasUnion(d,current);
            var selected=PixelRegion(region,d.width,d.height);
            bool crosses=selected.width>0&&selected.height>0&&!CropIntersection(selected,current).Equals(selected);
            if(erasing||!crosses||whole.Equals(current)){
                BeginPixels(c);BeginStrokeHistory(c,row.paint,null,row);InitStrokeBrush();return;
            }
            bool exotic=row.vectorMask||row.planes.Exists(p=>p.id<-2||p.id>2);
            long bytes=4L*Math.Max((long)current.width*current.height,(long)whole.width*whole.height);
            bool over=whole.width>SystemInfo.maxTextureSize||whole.height>SystemInfo.maxTextureSize||bytes>HistoryBudget-HistoryTile*HistoryTile*4L;
            if(exotic||over){
                BeginPixels(c);BeginStrokeHistory(c,row.paint,null,row);InitStrokeBrush();
                pendingHistory.cropNotice=exotic
                    ?L("此 PSD 的特殊遮罩或通道不能安全擴張。框外請新增像素層。","特殊なマスクやチャンネルのため拡張できません。範囲外には新規レイヤーで描画してください。")
                    :L("此 PSD 的畫布擴張超過 Undo 記憶體上限；仍可繪製現有範圍。","拡張が履歴メモリ上限を超えています。既存範囲には描画できます。");
                return;
            }
            d.Load(row);
            var grow=new PsdStrokeGrowth{group=g,channel=c,row=row,alternate=new PsdRasterSnapshot(row),bytes=bytes,groupDirty=g.dirty,psdDirty=d.dirty};
            var prev=RenderTexture.active;
            var canvas=new RenderTexture(whole.width,whole.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){
                hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            try{
                if(!canvas.Create())throw new InvalidOperationException("Photo Craft PSD raster allocation failed.");
                RenderTexture.active=canvas;GL.Clear(false,true,Color.clear);
                var source=row.Image;
                Graphics.CopyTexture(source,0,0,0,0,current.width,current.height,canvas,0,0,current.x-whole.x,current.y-whole.y);
                FinishStrokeHistory();ClearSteps(future);
                while(historyBytes+bytes>HistoryBudget&&past.Count>0)EvictFirst();
                if(historyBytes+bytes>HistoryBudget)throw new InvalidOperationException("Photo Craft PSD history budget exceeded.");
                row.x=whole.x;row.y=d.height-whole.yMax;row.w=whole.width;row.h=whole.height;
                row.paint=canvas;row.edited=true;
                if(!row.planes.Exists(p=>p.id==-1))row.planes.Insert(0,new PsdIndex.Plane{id=-1});
                row.pixelRevision++;row.outlineRevision++;
                BeginStrokeHistory(c,canvas,null,row);InitStrokeBrush();
                pendingHistory.growth=grow;pendingHistory.bytes=bytes;pendingHistory.discard=grow.DisposeDetached;historyBytes+=bytes;
            }catch{
                grow.alternate.Apply(row);DestroyImmediate(canvas);throw;
            }finally{RenderTexture.active=prev;}
        }

        void BeginStrokeHistory(Channel c,RenderTexture layer,Edit edit=null,PsdIndex.Row row=null)
        {
            FinishStrokeHistory();
            pendingHistory=new HistoryStep{channel=c,live=layer,layer=edit,row=row};
        }

        static RectInt BrushHistoryRect(Vector2 a,Vector2 b,float radius)
        {
            // Include an extra texel at the edges so quantization never drops coverage.
            int left=Mathf.FloorToInt(Mathf.Min(a.x,b.x)-radius)-1,bottom=Mathf.FloorToInt(Mathf.Min(a.y,b.y)-radius)-1;
            return new RectInt(left,bottom,Mathf.CeilToInt(Mathf.Max(a.x,b.x)+radius)+1-left,
                Mathf.CeilToInt(Mathf.Max(a.y,b.y)+radius)+1-bottom);
        }

        static RenderTextureDescriptor TileDescriptor(RenderTexture live,int width,int height)
        {
            var desc=live.descriptor;
            desc.width=width;desc.height=height;desc.msaaSamples=1;desc.depthBufferBits=0;
            desc.useMipMap=false;desc.autoGenerateMips=false;
            return desc;
        }

        static void CopyBlock(RenderTexture from,int x,int y,int width,int height,RenderTexture to,int dx,int dy)
            => Graphics.CopyTexture(from,0,0,x,y,width,height,to,0,0,dx,dy);

        void CaptureHistory(RectInt area)
        {
            var step=pendingHistory;
            if(step==null||step.overflow||!step.live)return;
            var live=step.live;
            area=CropIntersection(area,new RectInt(0,0,live.width,live.height));
            if(area.width==0||area.height==0)return;
            if(step.tiles.Count==0)ClearSteps(future);
            for(int y=area.y/HistoryTile;y<=(area.yMax-1)/HistoryTile;y++)
                for(int x=area.x/HistoryTile;x<=(area.xMax-1)/HistoryTile;x++){
                    var index=new Vector2Int(x,y);
                    if(!step.indexes.Add(index))continue;
                    int dx=x*HistoryTile,dy=y*HistoryTile;
                    int tw=Mathf.Min(HistoryTile,live.width-dx),th=Mathf.Min(HistoryTile,live.height-dy);
                    long bytes=(long)tw*th*4; // Paint targets are single-sample ARGB32.
                    while(historyBytes+bytes>HistoryBudget&&past.Count>0)EvictFirst();
                    if(historyBytes+bytes>HistoryBudget){
                        if(step.brushFlow>0){step.limited=true;return;}
                        FreeStep(step);step.overflow=true;return;
                    }
                    var tile=new RenderTexture(TileDescriptor(live,tw,th)){hideFlags=HideFlags.HideAndDontSave};
                    try{
                        if(!tile.Create())throw new InvalidOperationException("Photo Craft Undo tile allocation failed.");
                        CopyBlock(live,dx,dy,tw,th,tile,0,0);
                    }catch{DestroyImmediate(tile);FreeStep(step);step.overflow=true;throw;}
                    step.tiles.Add(new HistoryTileCopy{box=new RectInt(dx,dy,tw,th),pixels=tile});
                    step.bytes+=bytes;historyBytes+=bytes;
                }
        }

        void FinishStrokeHistory()
        {
            var step=pendingHistory;
            if(step==null)return;
            pendingHistory=null;step.channel.psd?.ReleaseBelow();
            if(step.growth!=null){
                var growth=step.growth;
                if(step.overflow||step.tiles.Count==0){
                    step.discard=null;growth.Swap();growth.DisposeDetached();
                    if(step.tiles.Count!=0)Changed(growth.group,growth.channel);
                    growth.group.dirty=growth.groupDirty;growth.channel.psd.dirty=growth.psdDirty;
                    FreeStep(step);return;
                }
                // First stroke on a grown raster needs the old geometry and buffer
                // for Undo. The pre-stroke region tiles were used only to compose it.
                step.discard=null;FreeStep(step);step.bytes=growth.bytes;historyBytes+=growth.bytes;
                step.swapLayout=()=>{
                    growth.Swap();growth.channel.psd.active=growth.row;focus=null;frameMode=2;
                    Changed(growth.group,growth.channel);
                };
                step.discard=growth.DisposeDetached;RecordHistory(step);
                if(step.limited)message=L("筆觸到達記憶體上限；先前畫出的部分仍可復原。","メモリ上限に達しました。描画済みの部分は元に戻せます。");
                return;
            }
            if(step.overflow){
                FreeStep(step);ClearUndo();
                message=step.brushFlow>0?L("筆觸到達記憶體上限，已停止繼續繪製。","ストロークがメモリ上限に達したため、描画を停止しました。"):
                    L("此筆操作超過復原記憶體上限，未保留歷史。","この操作は履歴のメモリ上限を超えたため、履歴は保存されません。");
                return;
            }
            foreach(var t in step.tiles)if(t.coverage){DestroyImmediate(t.coverage);t.coverage=null;}
            if(step.tiles.Count!=0)RecordHistory(step);
            if(step.cropNoticeShown&&!step.limited)message=step.cropNotice;
            if(step.limited)message=L("此筆達到記憶體上限，已停筆；先前畫出的部分仍可復原。",
                "ストロークがメモリ上限に達したため停止しました。描画済みの部分は元に戻せます。");
        }

        void SnapshotPixels(Channel c,RenderTexture source,RectInt area,Edit layer=null,PsdIndex.Row row=null)
        {
            BeginStrokeHistory(c,source,layer,row);
            CaptureHistory(area);
            FinishStrokeHistory();
        }

        void History(Group g,Channel c,bool redo=false)
        {
            FlushPropertyAdjustment();
            ReleaseLiquify();
            FinishStrokeHistory();
            var input=redo?future:past;var output=redo?past:future;
            if(input.Count==0)return;
            var i=input.Count-1;
            var step=input[i];
            if(step.channel!=c){
                var owner=step.group;
                int index=owner==null?-1:groups.IndexOf(owner);
                if(index<0||System.Array.IndexOf(owner.channels,step.channel)<0)return;
                g=owner;c=step.channel;g.tab=c.number;
                SwitchMaterial(index);frameMode=0;
            }
            if(step.swapLayout!=null)step.swapLayout();
            else{
                var live=step.live;
                if(!live||
                    (step.layer!=null&&(!c.edits.Contains(step.layer)||step.layer.canvas!=live))||
                    (step.row!=null&&(c.psd==null||step.row.paint!=live))){
                    ClearUndo();return;
                }
                foreach(var t in step.tiles){
                    var r=t.box;
                    var tmp=RenderTexture.GetTemporary(TileDescriptor(live,r.width,r.height));
                    try{
                        CopyBlock(live,r.x,r.y,r.width,r.height,tmp,0,0);
                        CopyBlock(t.pixels,0,0,r.width,r.height,live,r.x,r.y);
                        CopyBlock(tmp,0,0,r.width,r.height,t.pixels,0,0);
                    }finally{RenderTexture.ReleaseTemporary(tmp);}
                }
            }
            input.RemoveAt(i);output.Add(step);
            if(step.swapLayout==null){
                if(step.row!=null){step.row.pixelRevision++;step.row.outlineRevision++;Changed(g,c);}
                else{if(step.layer!=null)step.layer.outlineRevision++;UpdateLayer(g,c);}
            }
        }
    }
}
