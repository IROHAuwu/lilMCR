using static Chromaloom.PhotoCraftText;
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        const int MoveTool=8;
        const string LayerDragKey="PhotoCraft.MaterialLayer";
        sealed class MoveDrag
        {
            internal Group group;
            internal Channel channel;
            internal Edit layer;
            internal PsdIndex doc;
            internal PsdIndex.Row row;
            internal Vector2 anchor;
            internal Vector2Int start;
            internal bool groupDirty,docDirty;
            internal int control;
        }
        sealed class LayerDrag
        {
            internal Channel channel;
            internal Edit layer;
            internal Vector2 start;
        }
        MoveDrag moveDrag;
        LayerDrag queuedLayerDrag;
        static Vector2Int CanvasDelta(Vector2 guiDelta,Rect canvas,int w,int h)
            =>new Vector2Int(Mathf.RoundToInt(guiDelta.x*w/canvas.width),
                Mathf.RoundToInt(-guiDelta.y*h/canvas.height));

        static Vector2Int MovePosition(MoveDrag d)
            =>d.row!=null?new Vector2Int(d.row.x,d.doc.height-d.row.y-d.row.h):d.layer.offset;

        static bool CanMovePsdLayer(PsdIndex.Row a)
        {
            // Moving a Photoshop mask or vector/effect metadata requires rewriting
            // their independent coordinates. Restrict this tool to plain raster rows.
            if(a==null||!a.raster||a.locked||a.mw>0||a.mh>0||a.hasUserMask||a.userMask!=null||a.vectorMask)return false;
            for(var p=a;p!=null;p=p.parent)if(p.hidden||p.locked)return false;
            return !a.planes.Exists(x=>x.id<-1);
        }

        bool StartCanvasMove(Group g,Channel c,Vector2 point)
        {
            var d=IsPsdWorkspace(c)?c.psd:null;
            var a=d?.active;
            if(d!=null?!CanMovePsdLayer(a):focus==null||!focus.paint||focus.replaceBase||!focus.enabled||!c.edits.Contains(focus))
            {
                message=L("請選擇可移動的像素圖層；原始底圖、鎖定或帶遮罩的 PSD 圖層不移動。",
                    "移動できるピクセルレイヤーを選択してください。背景・ロック・マスク付きPSDレイヤーは移動できません。");
                return false;
            }
            message=null;
            moveDrag=new MoveDrag{group=g,channel=c,doc=d,row=a,layer=d==null?focus:null,
                anchor=point,groupDirty=g.dirty,docDirty=d!=null&&d.dirty};
            moveDrag.start=MovePosition(moveDrag);
            return true;
        }

        bool ApplyCanvasMove(MoveDrag d,Vector2Int next)
        {
            if(next==MovePosition(d))return false;
            if(d.row!=null){
                d.row.x=next.x;d.row.y=d.doc.height-next.y-d.row.h;d.row.pixelRevision++;
                if(moveDrag==d)Changed(d.group,d.channel,d.row,d);else Changed(d.group,d.channel);
            }else{
                d.layer.offset=next;
                UpdateLayer(d.group,d.channel);
            }
            return true;
        }

        void EndCanvasMove(bool cancel)
        {
            var d=moveDrag;
            if(d==null)return;
            moveDrag=null;d.doc?.ReleaseBelow();
            if(cancel||MovePosition(d)==d.start){
                if(cancel)ApplyCanvasMove(d,d.start);
                d.group.dirty=d.groupDirty;
                if(d.doc!=null)d.doc.dirty=d.docDirty;
                return;
            }
            var previous=d.start;
            RememberLayout(d.channel,()=>{
                var current=MovePosition(d);
                ApplyCanvasMove(d,previous);
                previous=current;
                if(d.row!=null){
                    d.doc.active=d.row;frameMode=2;focus=null;
                }else{
                    focus=d.layer;
                    if(frameMode==2)frameMode=1;
                }
                tool=MoveTool;
            });
        }

        bool MoveCanvasEvent(Group g,Channel c,Rect canvas,Vector2 point,bool inside,int control,Event ev)
        {
            if(moveDrag!=null){
                if(ev.rawType==EventType.MouseUp||GUIUtility.hotControl!=moveDrag.control||
                    (ev.type==EventType.KeyDown&&ev.keyCode==KeyCode.Escape)){
                    if(GUIUtility.hotControl==moveDrag.control)GUIUtility.hotControl=0;
                    bool cancel=ev.type==EventType.KeyDown&&ev.keyCode==KeyCode.Escape;
                    Run(()=>EndCanvasMove(cancel));
                    if(ev.type!=EventType.Used&&ev.type!=EventType.Repaint&&ev.type!=EventType.Layout)ev.Use();
                    return true;
                }
                if(ev.type==EventType.MouseDrag&&canvas.width>0&&canvas.height>0){
                    var d=moveDrag;
                    int w=d.doc!=null?d.doc.width:c.input.width,h=d.doc!=null?d.doc.height:c.input.height;
                    var delta=CanvasDelta(point-d.anchor,canvas,w,h);
                    if(ev.shift){if(Math.Abs(delta.x)>=Math.Abs(delta.y))delta.y=0;else delta.x=0;}
                    Run(()=>ApplyCanvasMove(d,d.start+delta));
                    ev.Use();return true;
                }
                if(ev.type==EventType.ScrollWheel){ev.Use();return true;}
                return ev.type!=EventType.Repaint;
            }
            if(tool!=MoveTool||spacePan||!inside||ev.type!=EventType.MouseDown||ev.button!=0||ev.alt||!canvas.Contains(point))return false;
            GUI.FocusControl(null);EditorGUIUtility.editingTextField=false;
            if(StartCanvasMove(g,c,point)){moveDrag.control=control;GUIUtility.hotControl=control;}
            ev.Use();Repaint();return true;
        }

        // Material layers are stored bottom-to-top and listed in reverse.
        static int LayerDropIndex(List<Edit> list,Edit source,Edit target,bool above)
        {
            if(source==null||source==target||source.replaceBase||!list.Contains(source))return -1;
            if(target==null&&above)return 0; // dropped just above the original texture
            int to=list.IndexOf(target);
            if(to<0||target.replaceBase&&!above)return -1;
            return to+(above?1:0);
        }

        bool ReorderLayer(Group g,Channel c,Edit source,Edit target,bool above)
        {
            var list=c.edits;
            int from=list.IndexOf(source),to=LayerDropIndex(list,source,target,above);
            if(to<0||from<0)return false;
            if(to>from)to--;
            var baseIndex=list.FindIndex(x=>x.replaceBase);
            if(baseIndex>=0&&from>baseIndex)to=Mathf.Max(to,baseIndex+1);
            if(to==from)return false;
            list.RemoveAt(from);list.Insert(to,source);
            var prior=from;
            RememberLayout(c,()=>{
                int old=list.IndexOf(source);
                if(old<0)return;
                list.RemoveAt(old);list.Insert(Mathf.Clamp(prior,0,list.Count),source);
                prior=old;UpdateLayer(g,c);
            });
            focus=source;
            UpdateLayer(g,c);
            return true;
        }

        bool MaterialLayerEvent(Group g,Channel c,Edit layer,Rect title,Rect row)
        {
            if(!GUI.enabled)return false;
            var ev=Event.current;
            if(ev.type==EventType.MouseDown&&ev.button==0&&title.Contains(ev.mousePosition)){
                focus=layer;frameMode=0;showOriginalLayerTone=layer==null;showPsdMainColor=layer==null;collapseProperties=false;scroll=Vector2.zero;
                if(layer==null||!layer.paint)tool=0;
                else if(tool!=4&&tool!=5&&tool!=MoveTool&&tool!=LiquifyTool)tool=4;
                queuedLayerDrag=layer!=null&&!layer.replaceBase?new LayerDrag{channel=c,layer=layer,start=ev.mousePosition}:null;
                GUI.FocusControl(null);ev.Use();Repaint();return true;
            }
            if(ev.type==EventType.MouseDrag&&queuedLayerDrag!=null&&queuedLayerDrag.channel==c&&
                (ev.mousePosition-queuedLayerDrag.start).sqrMagnitude>=16f){
                var item=queuedLayerDrag;queuedLayerDrag=null;
                DragAndDrop.PrepareStartDrag();DragAndDrop.SetGenericData(LayerDragKey,item);
                DragAndDrop.StartDrag(item.layer.title);ev.Use();return true;
            }
            if((ev.type==EventType.DragUpdated||ev.type==EventType.DragPerform)&&row.Contains(ev.mousePosition)&&
                DragAndDrop.GetGenericData(LayerDragKey) is LayerDrag draggedLayer&&draggedLayer.channel==c){
                bool above=layer==null||ev.mousePosition.y<row.center.y;
                if(LayerDropIndex(c.edits,draggedLayer.layer,layer,above)<0){
                    DragAndDrop.visualMode=DragAndDropVisualMode.Rejected;ev.Use();return false;
                }
                DragAndDrop.visualMode=DragAndDropVisualMode.Move;
                if(ev.type==EventType.DragPerform){
                    DragAndDrop.AcceptDrag();ev.Use();
                    Run(()=>ReorderLayer(g,c,draggedLayer.layer,layer,above));
                    return true;
                }
                ev.Use();Repaint();
            }
            if(ev.type==EventType.Repaint&&row.Contains(ev.mousePosition)&&DragAndDrop.visualMode==DragAndDropVisualMode.Move&&
                DragAndDrop.GetGenericData(LayerDragKey) is LayerDrag hoverLayer&&hoverLayer.channel==c){
                bool above=layer==null||ev.mousePosition.y<row.center.y;
                if(LayerDropIndex(c.edits,hoverLayer.layer,layer,above)>=0)Box(R(row.x,above?row.y:row.yMax-2,row.width,2),accent);
            }
            return false;
        }
    }
}
