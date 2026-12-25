using static Chromaloom.PhotoCraftText;
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using System.Collections.Generic;
using Row=Chromaloom.PsdIndex.Row;
namespace Chromaloom {
public sealed partial class PhotoCraft {
    Row dragged,renaming;
    string draftName;
    bool paintingPSD,spacePan,eyeSweep,hideSweep;

    sealed class PsdTreeState
    {
        readonly Row[] roots;
        readonly Row active;
        readonly (Row row,Row parent,int section,bool clip,Row[] children)[] nodes;
        internal PsdTreeState(PsdIndex d)
        {
            roots=d.roots.ToArray();active=d.active;
            nodes=d.Flatten(d.roots).Where(x=>x!=null&&x.section!=3).Select(x=>(x,x.parent,x.section,x.clip,x.children.ToArray())).ToArray();
        }
        internal void Apply(PsdIndex d)
        {
            d.roots.Clear();d.roots.AddRange(roots);d.active=active;
            foreach(var n in nodes){n.row.parent=n.parent;n.row.section=n.section;n.row.clip=n.clip;n.row.children.Clear();n.row.children.AddRange(n.children);}
        }
    }

    void RememberPsdTree(Group g,Channel c,PsdTreeState state)
    {
        var d=c.psd;
        RememberLayout(c,()=>{
            var prior=new PsdTreeState(d);state.Apply(d);state=prior;frameMode=2;focus=null;
            Changed(g,c);
        });
    }

    void AddPsdGradeLayer(Group g,Channel c)
    {
        var d=c.psd;
        var before=new PsdTreeState(d);
        var row=d.AddGrade();
        RememberPsdTree(g,c,before);
        SelectPsdRow(c,row);
        showLevelsInProperties=true;
        Changed(g,c);
    }

    void AddPsdLayer(Group g,Channel c,bool folder)
    {
        var d=c.psd;
        var before=new PsdTreeState(d);
        d.Add(folder);
        var a=d.active;
        var current=new PsdTreeState(d);
        bool detached=false;
        // The PSD owns the empty layer, so it takes nothing from the Undo budget (64 MB each at 4K).
        RememberLayout(c,()=>{
            if(detached)current.Apply(d);else before.Apply(d);
            detached=!detached;frameMode=2;focus=null;Changed(g,c);
        },discard:()=>{if(detached){a.Release();a.end?.Release();}});
        frameMode=2;if(!folder)tool=4;Changed(g,c);
    }

    void DeletePsdLayer(Group g,Channel c,Row a)
    {
        var d=c.psd;var list=d.Siblings(a);int index=list.IndexOf(a);
        var removed=d.Flatten(new List<Row>{a}).Where(z=>z!=null).ToArray();
        bool detached=true;
        foreach(var z in removed)PsdIndex.Unload(z);
        if(!RememberLayout(c,()=>{
            if(detached){list.Insert(Mathf.Clamp(index,0,list.Count),a);d.active=a;}
            else {list.Remove(a);d.active=null;foreach(var z in removed)PsdIndex.Unload(z);}
            detached=!detached;frameMode=2;focus=null;Changed(g,c);
        },removed.Sum(EstimateRowBytes),()=>{if(detached)foreach(var z in removed)z.Release();}))
            throw new InvalidOperationException(L("圖層超出 Undo 記憶體上限，請先儲存。","履歴メモリ上限を超えています。先に保存してください。"));
        list.Remove(a);d.active=null;Changed(g,c);
    }

    struct PsdAttributes
    {
        internal readonly string name,mode;
        internal readonly int opacity,section;
        internal readonly bool hidden,clip,locked,lockChanged;
        internal readonly Vector3 hsl;
        internal readonly Vector4 tone; internal readonly PhotoLevels layerLevels;
        internal PsdAttributes(Row row)
        {
            name=row.name;mode=row.mode;opacity=row.opacity;section=row.section;hidden=row.hidden;clip=row.clip;
            locked=row.locked;lockChanged=row.lockChanged;hsl=row.hsl;tone=row.tone;layerLevels=row.layerLevels;
        }
        internal bool Same(Row row)
            => row.name==name&&row.mode==mode&&row.opacity==opacity&&row.section==section&&
               row.hidden==hidden&&row.clip==clip&&row.locked==locked&&row.lockChanged==lockChanged&&
               row.hsl==hsl&&row.tone==tone&&row.layerLevels.Same(layerLevels);
        internal void Apply(Row row)
        {
            row.name=name;row.mode=mode;row.opacity=opacity;row.section=section;row.hidden=hidden;row.clip=clip;
            row.locked=locked;row.lockChanged=lockChanged;row.hsl=hsl;row.tone=tone;row.layerLevels=layerLevels;
        }
    }

    void RememberPsdAttributes(Group g,Channel c,Row a,PsdAttributes before)
    {
        RememberProperty(c,a,()=>{
            var next=new PsdAttributes(a);before.Apply(a);before=next;
            c.psd.active=a;frameMode=2;focus=null;Changed(g,c);
        },()=>!before.Same(a));
    }

    void ApplyPsdLayerOpacity(Group g,Channel c,Row row,int value)
    {
        value=Mathf.Clamp(value,0,255);
        if(row==null||row.opacity==value)return;
        RememberPsdAttributes(g,c,row,new PsdAttributes(row));
        row.opacity=value;Changed(g,c);
    }

    void TogglePsdVisibility(Group g,Channel c,Row row,bool solo)
    {
        var d=c.psd;
        // One visibility stroke/sweep: capture the current tree before the first eye click.
        var nodes=d.Flatten(d.roots).Where(a=>a!=null&&a.section!=3).ToArray();
        var flags=nodes.Select(a=>a.hidden).ToArray();
        RememberLayout(c,()=>{
            for(int i=0;i<nodes.Length;i++){bool next=nodes[i].hidden;nodes[i].hidden=flags[i];flags[i]=next;}
            Changed(g,c);
        },flags.LongLength);
        hideSweep=!row.hidden;eyeSweep=!solo;
        if(solo){var siblings=d.Siblings(row);bool others=siblings.Any(s=>s!=row&&!s.hidden);foreach(var s in siblings)s.hidden=s!=row&&others;}
        else row.hidden=hideSweep;
        Changed(g,c);
    }
    Rect canvasArea; bool showPsdSearch;
    void FitLayer(Channel c,Row a){
        if(!a.raster)return;
        float tw=canvasArea.width-16,th=canvasArea.height-16;
        float fit=Mathf.Min(tw/c.input.width,th/c.input.height);
        float lw=(float)a.w/c.psd.width*c.input.width,lh=(float)a.h/c.psd.height*c.input.height;
        zoom=Mathf.Clamp(Mathf.Min(tw/lw,th/lh)/fit,.25f,64);
        pan=new Vector2((.5f-(a.x+a.w*.5f)/c.psd.width)*c.input.width,(.5f-(a.y+a.h*.5f)/c.psd.height)*c.input.height)*fit*zoom;
        Repaint();
    }
    void WorkspaceMenu(Group g,Channel c,int requestedSection){
        var m=new GenericMenu();
        var d=c.psd;
        string prefix="";
        void Item(string name,Action action,bool enabled=true){
            name=prefix+name;
            if(enabled)m.AddItem(new GUIContent(name),false,()=>{if(g.channels.Contains(c))Run(action);});
            else m.AddDisabledItem(new GUIContent(name));
        }
        void AddSection(int section){
        if(section==0){
            Item(L("開啟材質編輯稿","マテリアルの編集データを開く"),()=>Reopen(g));
            Item(L("另存分層 PSD","レイヤー付きPSDとして別名保存"),()=>ExportPSD(c),d!=null);
            m.AddSeparator(prefix);
            Item(L("分別儲存並套用","個別に保存して適用"),()=>Save(g,false));
            Item(L("合成至主色 1","メイン1に統合"),()=>Save(g,true));
        }else if(section==1){
            Item(L("複製像素","ピクセルをコピー")+"   Ctrl+C",()=>EditPixels(g,c,PixelCommand.Copy),c.input!=null);
            Item(L("貼上像素","ピクセルを貼り付け")+"   Ctrl+V",()=>EditPixels(g,c,PixelCommand.Paste),c.input&&pixelClipboard);
            Item(L("剪下像素","ピクセルを切り取り")+"   Ctrl+X",()=>EditPixels(g,c,PixelCommand.Cut),c.input!=null);
            Item(L("清除像素","ピクセルを消去")+"   Delete",()=>EditPixels(g,c,PixelCommand.Delete),c.input!=null);
            m.AddSeparator(prefix);
            Item(L("復原  Ctrl+Z","元に戻す  Ctrl+Z"),()=>History(g,c),CanUndo);
            Item(L("重做  Ctrl+Y","やり直す  Ctrl+Y"),()=>History(g,c,true),CanRedo);
            Item(L("取消選取範圍","選択を解除"),()=>ClearSelectionWithUndo(c));


        }else if(section==2){
            Item(L("新增像素層","新規ピクセルレイヤー"),()=>AddPsdLayer(g,c,false),d!=null);
            Item(L("新增群組","新規グループ"),()=>AddPsdLayer(g,c,true),d!=null);
            Item(L("選取圖層建立群組","選択レイヤーをグループ化"),()=>WrapLayer(g,c),d?.active!=null);
            Item(L("重新命名","名前を変更"),()=>{frameMode=2;renaming=d.active;draftName=renaming.name;},d?.active!=null);
            Item(L("剪裁至下方圖層","下のレイヤーにクリッピング"),()=>{RememberPsdAttributes(g,c,d.active,new PsdAttributes(d.active));d.active.clip=!d.active.clip;Changed(g,c);},d?.active!=null);
            Item(L("顯示 / 隱藏","表示・非表示"),()=>{TogglePsdVisibility(g,c,d.active,false);eyeSweep=false;},d?.active!=null);
            var maskTarget=d?.active;
            bool editableMask=maskTarget!=null&&d.CanEditMask(maskTarget);
            bool hasMask=editableMask&&PsdIndex.HasMask(maskTarget);
            Item(L("像素遮罩/從矩形選取建立","ピクセルマスク/選択範囲から作成"),()=>EditPsdMask(g,c,PsdIndex.MaskEdit.FromSelection),editableMask);
            Item(L("像素遮罩/顯示選取範圍","ピクセルマスク/選択範囲を表示"),()=>EditPsdMask(g,c,PsdIndex.MaskEdit.Reveal),editableMask);
            Item(L("像素遮罩/隱藏選取範圍","ピクセルマスク/選択範囲を隠す"),()=>EditPsdMask(g,c,PsdIndex.MaskEdit.Hide),editableMask);
            Item(L("像素遮罩/反轉","ピクセルマスク/反転"),()=>EditPsdMask(g,c,PsdIndex.MaskEdit.Invert),hasMask);
            Item(L("像素遮罩/切換啟用","ピクセルマスク/有効・無効"),()=>EditPsdMask(g,c,PsdIndex.MaskEdit.Toggle),hasMask);
            Item(L("像素遮罩/移除","ピクセルマスク/削除"),()=>EditPsdMask(g,c,PsdIndex.MaskEdit.Remove),hasMask);
            Item(L("新增色調校正＋色階圖層","色調補正＋レベル補正レイヤーを追加"),()=>AddCombinedGradeLayer(g,c),c.input!=null);
            Item(L("顯示材質調整圖層","マテリアル調整レイヤーを表示"),()=>{showPsdMainColor=true;frameMode=1;focus=null;layerScroll=Vector2.zero;},d!=null&&c.edits.Count>0&&!showPsdMainColor);
            Item(L("顯示 PSD 圖層","PSDレイヤーを表示"),()=>{showPsdMainColor=false;frameMode=0;focus=null;layerScroll=Vector2.zero;},d!=null&&showPsdMainColor);
            Item(L("搜尋 PSD 圖層","PSDレイヤーを検索"),()=>{showPsdSearch=!showPsdSearch;if(!showPsdSearch)filter="";},d!=null);
            Item(L("切換圖層鎖定","レイヤーロックを切り替え"),()=>{
                var row=d.active;RememberPsdAttributes(g,c,row,new PsdAttributes(row));
                row.locked=!row.locked;row.lockChanged=true;g.dirty=true;d.dirty=true;
            },d?.active?.lockOffset>=0);
        }else{
            Item(L("符合視窗","ウィンドウに合わせる"),ResetView);
            Item(L("符合所選圖層","選択レイヤーを画面に合わせる"),()=>FitLayer(c,d.active),d?.active?.raster==true);
            Item(L("放大","ズームイン"),()=>zoom=Mathf.Min(64,zoom*1.25f));
            Item(L("縮小","ズームアウト"),()=>zoom=Mathf.Max(.25f,zoom*.8f));
        }
        }
        if(requestedSection>=0)AddSection(requestedSection);
        else{
            var titles=new[]{L("檔案","ファイル"),L("編輯","編集"),L("圖層","レイヤー"),L("檢視","表示")};
            for(int i=0;i<titles.Length;i++){prefix=titles[i]+"/";AddSection(i);}
        }
        m.ShowAsContext();
    }
    void WrapLayer(Group g,Channel c){
        var d=c.psd;var before=new PsdTreeState(d);var a=d.active;var list=d.Siblings(a);int index=list.IndexOf(a);
        bool wasClip=a.clip;
        d.active=null;d.Add(true);var folder=d.active;
        d.roots.Remove(folder);folder.parent=a.parent;list[index]=folder;folder.children.Add(a);a.parent=folder;
        if(wasClip){folder.clip=true;a.clip=false;}
        frameMode=2;RememberPsdTree(g,c,before);Changed(g,c);
    }
    void CommandBar(Group g,Channel c,bool wide,float compactX,Event ev){
        if(wide){
            for(int i=0;i<4;i++){
                var area=R(183+62*i,4,60,27);
                if(area.Contains(ev.mousePosition))Box(area,hover,4);
                Label(area,new[]{L("檔案","ファイル"),L("編輯","編集"),L("圖層","レイヤー"),L("檢視","表示")}[i],text,12,false,TextAnchor.MiddleCenter);
                if(Hit(area,""))WorkspaceMenu(g,c,i);
            }
        }else if(Btn(R(compactX,4,23,27),16,L("工作區選單","ワークスペースメニュー")))WorkspaceMenu(g,c,-1);
        if(ev.rawType==EventType.MouseUp){eyeSweep=false;dragged=null;queuedLayerDrag=null;}
        if(ev.type==EventType.KeyUp&&ev.keyCode==KeyCode.Space)spacePan=false;
        if(EditorGUIUtility.editingTextField||ev.type!=EventType.KeyDown)return;
        if(ev.keyCode==KeyCode.Space)spacePan=true;
        else if(ev.keyCode==KeyCode.LeftBracket)radius=Mathf.Max(1,radius/1.2f);
        else if(ev.keyCode==KeyCode.RightBracket)radius=Mathf.Min(2048,Mathf.Max(radius*1.2f,radius+.5f));
        else if((ev.control||ev.command)&&ev.keyCode==KeyCode.D)ClearSelectionWithUndo(c);
        else if(ev.control&&ev.keyCode==KeyCode.Alpha0)ResetView();
        else if(ev.control&&ev.keyCode==KeyCode.G&&c.psd?.active!=null)WrapLayer(g,c);
        else if(ev.control&&ev.shift&&ev.keyCode==KeyCode.N&&c.psd!=null){AddPsdLayer(g,c,false);}
        else return;
        ev.Use();Repaint();
    }
    void OnLostFocus(){EndLayerTransform(false);FlushPropertyAdjustment();FinishLiquifyGesture();CancelSelectionGesture();ClearTipPreview();spacePan=false;eyeSweep=false;dragged=null;queuedLayerDrag=null;FinishCanvasGesture();EndCanvasMove(false);}
    // painted and stroke: only this row changed, by this stroke.
    void Changed(Group g,Channel c,PsdIndex.Row painted=null,object stroke=null){
        var d=c.psd;d.dirty=true;g.dirty=true;
        Run(()=>{d.Compose(c.input.width,c.input.height,painted,stroke);UpdateLayer(g,c);});
    }
    void ExportPSD(Channel c){
        var d=c.psd;
        string dest=EditorUtility.SaveFilePanel(L("另存分層 PSD","レイヤー付きPSDとして別名保存"),Application.dataPath,c.input.name+"_Studio","psd");
        if(string.IsNullOrEmpty(dest))return;
        d.Save(dest);
        string asset=FileUtil.GetProjectRelativePath(dest);
        if(asset.StartsWith("Assets/"))AssetDatabase.ImportAsset(asset);
        message=L("已另存分層 PSD   ","レイヤー付きPSDを保存しました   ")+System.IO.Path.GetFileName(dest);
        if(d.Flatten(d.roots).Any(row=>row.grade))
            message+=L("（合併調整層可在 Photo Craft 編輯）","（複合調整レイヤーは Photo Craft で編集可能）");
    }
    void SelectPsdRow(Channel c,Row row)
    {
        c.psd.active=row;showOriginalLayerTone=false;showPsdMainColor=false;showPsdChannelGrade=false;
        if(row!=null){frameMode=0;collapseProperties=false;scroll=Vector2.zero;if(row.grade)tool=0;}
        focus=null;
        if(PsdIndex.CanPaint(row)&&tool!=4&&tool!=5&&tool!=MoveTool&&tool!=LiquifyTool)tool=4;
        Repaint();
    }

    void BeginPixels(Channel c){
        var d=c.psd;var a=d.active;
        d.BeginPaint(a);
    }
    void MoveRow(Group g,Channel c,Row a,Row target,int where){
        for(var p=target;p!=null;p=p.parent)if(a==p)return;
        var d=c.psd;
        var before=new PsdTreeState(d);d.Siblings(a).Remove(a);
        List<Row> destList;int insertAt;
        if(where==0){target.section=1;destList=target.children;insertAt=0;a.parent=target;}
        else{destList=d.Siblings(target);insertAt=destList.IndexOf(target)+(where>0?1:0);a.parent=target.parent;}
        if(!a.clip)insertAt=SafePsdPngIndex(destList,insertAt,where>0);
        destList.Insert(Mathf.Clamp(insertAt,0,destList.Count),a);
        if(a.clip){
            bool hasBase=false;
            for(int k=destList.IndexOf(a)+1;k<destList.Count;k++)if(!destList[k].clip){hasBase=true;break;}
            if(!hasBase)a.clip=false;
        }
        d.active=a;RememberPsdTree(g,c,before);Changed(g,c);
    }
    sealed class PsdLayerSettings : PopupWindowContent
    {
        readonly PhotoCraft owner;
        readonly Group group;
        readonly Channel channel;
        readonly PsdIndex document;
        readonly Row row;
        internal PsdLayerSettings(PhotoCraft owner,Group group,Channel channel,Row row)
        {this.owner=owner;this.group=group;this.channel=channel;document=channel.psd;this.row=row;}
        public override Vector2 GetWindowSize()=>new Vector2(298,row.gradeEditable?306:row.stops!=null||row.hueOffset>=0?145:75);
        public override void OnClose(){if(owner)owner.FlushPropertyAdjustment();}
        public override void OnGUI(Rect r)
        {
            if(!owner||channel.psd!=document||document.active!=row){editorWindow.Close();return;}
            var ev=Event.current;
            owner.BeginPropertyHistoryEvent(ev);
            try{
                if(owner.HandleCanvasHistory(group,channel,ev))return;
                owner.DrawPsdLayerSettings(group,channel,row,r);
            }finally{owner.EndPropertyHistoryEvent();}
        }
    }

    void DrawPsdLayerSettings(Group g,Channel c,Row a,Rect r)
    {
        float x=r.x+8,y=r.y+3,w=r.width-16;
        Label(R(x,y,w-30,21),a.name,text,11,true);
        if(a.gradeEditable&&Btn(R(r.xMax-27,y,23,22),21,L("重置此圖層色調","このレイヤーの色調をリセット"))&&(a.tone!=Channel.Neutral||a.layerLevels.Active)){
            RememberPsdAttributes(g,c,a,new PsdAttributes(a));a.tone=Channel.Neutral;a.layerLevels=default;Changed(g,c);
        }
        y+=25;
        var old=new PsdAttributes(a);
        int mode=Array.IndexOf(PsdIndex.Modes,a.mode);
        int shownMode=!a.folder&&mode>24?mode-1:mode;
        EditorGUI.BeginChangeCheck();
        int next=EditorGUI.Popup(R(x,y,w*.43f,19),shownMode,a.folder?PsdIndex.Labels:PsdIndex.LayerLabels);
        if(next>=0&&next!=shownMode)a.mode=PsdIndex.Modes[!a.folder&&next>=24?next+1:next];
        Label(R(x+w*.46f,y,45,19),L("不透明度","不透明度"),dim,9);
        int percent=Mathf.RoundToInt(a.opacity*100f/255);
        int value=EditorGUI.IntSlider(R(x+w*.46f+44,y,w*.54f-44,19),percent,0,100);
        if(value!=percent)a.opacity=Mathf.RoundToInt(value*2.55f);
        if(EditorGUI.EndChangeCheck()){RememberPsdAttributes(g,c,a,old);Changed(g,c);}
        y+=27;

        // Use exactly the same sliders and numeric fields as the upper main-color pane.
        GUI.BeginGroup(R(x,y,w,r.yMax-y-4));
        try{
            if(a.gradeEditable){
                var nextTone=a.tone;
                var levels=a.layerLevels;
                DrawCombinedGrade(0,w,ref nextTone,ref levels,true,true);
                ApplyPsdRasterGrade(g,c,a,nextTone,levels);
            }
            if(a.hueOffset>=0){
                var v=a.hsl;
                v.x=Range(0,w,L("色相","色相"),v.x,-180,180,1,58);
                v.y=Range(23,w,L("彩度","彩度"),v.y,-100,100,0,58);
                v.z=Range(46,w,L("明度","明度"),v.z,-100,100,0,58);
                v=new Vector3(Mathf.Round(v.x),Mathf.Round(v.y),Mathf.Round(v.z));
                if(v!=a.hsl){RememberPsdAttributes(g,c,a,new PsdAttributes(a));a.hsl=v;Changed(g,c);}
            }
            if(a.stops!=null){
                for(int k=0;k<a.stops.Count;k++){
                    var v=a.stops[k];float sw=w/a.stops.Count;
                    EditorGUI.BeginChangeCheck();
                    var col=EditorGUI.ColorField(R(k*sw,0,sw-3,18),GUIContent.none,new Color(v.x,v.y,v.z),false,false,false);
                    if(EditorGUI.EndChangeCheck()){
                        int index=k;var previous=a.stops[k];
                        RememberProperty(c,(a,index),()=>{
                            var latest=a.stops[index];a.stops[index]=previous;previous=latest;
                            a.RefreshRamp();Changed(g,c);
                        },()=>a.stops[index]!=previous);
                        a.stops[k]=new Vector4(col.r,col.g,col.b,v.w);a.RefreshRamp();Changed(g,c);
                    }
                }
            }
        }finally{GUI.EndGroup();}
    }

    void Psd(Group g,Channel c,Rect r){
        var d=c.psd;
        if(d==null)return;
        var ev=Event.current;float x=r.x+2,y=r.y,w=r.width-4;
        var a=d.active;
        Box(r,card,7);
        Label(R(r.x+9,y,r.width-129,29),L("主色 ","メイン ")+(c.number+1)+L("   /   圖層","   /   レイヤー"),text,11,true);
        if(Btn(R(r.xMax-118,y+1,26,26),8,L("新增色調校正＋色階圖層","色調補正＋レベル補正レイヤーを追加")))
            Run(()=>AddCombinedGradeLayer(g,c));
        if(Btn(R(r.xMax-90,y+1,26,26),22,L("新增群組","新規グループ")))Run(()=>AddPsdLayer(g,c,true));
        if(Btn(R(r.xMax-62,y+1,26,26),4,L("新增像素層","描画レイヤーを追加")))Run(()=>AddPsdLayer(g,c,false));
        var editFocus=focus!=null&&c.edits.Contains(focus)?focus:null;
        using(new EditorGUI.DisabledScope(a==null&&editFocus==null)){
            if(Btn(R(r.xMax-34,y+1,26,26),15,L("刪除目前圖層","選択中のレイヤーを削除"))){
                var title=editFocus!=null?editFocus.title:a?.name;
                if((editFocus!=null||a!=null&&d.Flatten(d.roots).Any(z=>z.raster&&!Inside(z,a)))&&EditorUtility.DisplayDialog(
                    L("移除圖層","レイヤーを削除"),title,L("移除","削除"),L("取消","キャンセル"))){
                    if(editFocus!=null)Run(()=>DeleteMaterialLayer(g,c,editFocus));
                    else Run(()=>DeletePsdLayer(g,c,a));
                }
            }
        }
        if(HandleLayerPngDrop(g,c,R(r.x+2,y+1,w-129,27),intoPsd:true))return; y+=29;
        if(showPsdSearch){
            filter=EditorGUI.TextField(R(x+3,y,w-29,19),filter,EditorStyles.toolbarSearchField);
            if(Btn(R(r.xMax-23,y,21,20),15,L("關閉搜尋","検索を閉じる"))){showPsdSearch=false;filter="";}
            y+=22;
        }
        float bottom=r.yMax-3;
        var items=new List<(Row row,int depth)>();
        void Visit(List<Row> nodes,int depth){
            foreach(var z in nodes){
                if(filter.Length==0||z.name.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0)items.Add((z,depth));
                if(!z.Closed||filter.Length!=0)Visit(z.children,depth+1);
            }
        }
        Visit(d.roots,0);
        var listRect=R(x,y,w,bottom-y);float rw=w-16;bool pngInside=listRect.Contains(ev.mousePosition);
        var overlays=c.edits.Where(e=>filter.Length==0||e.title.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0).Reverse().ToArray();
        float rowsHeight=(items.Count+overlays.Length)*34;
        layerScroll=GUI.BeginScrollView(listRect,layerScroll,R(0,0,rw,rowsHeight+24));
        try{
            HandleLayerListBlank(c,ev,pngInside,rw,rowsHeight);
            for(int i=0;i<overlays.Length;i++){
                float yRow=i*34;
                var e=overlays[i];
                var cell=R(0,yRow,rw,33);
                if(yRow<layerScroll.y-34||yRow>layerScroll.y+listRect.height)continue;
                if(pngInside&&HandleLayerPngDrop(g,c,cell,null,null,-1,true))break;
                Box(cell,e==focus?marked:cell.Contains(ev.mousePosition)?hover:card,3);
                if(Btn(R(1,yRow+4,25,25),e.enabled?9:10,L("切換可見性","表示を切り替え"))){
                    SaveLayerAttributes(g,c,e,new LayerAttributes(c,e));e.enabled=!e.enabled;Run(()=>UpdateLayer(g,c));
                }
                Icon(R(32,yRow+7,19,19),e.paint?4:8,dim);
                var name=R(57,yRow+5,rw-61,23);
                Label(name,e.title,e.enabled?text:dim,11);
                if(pngInside&&ev.type==EventType.MouseDown&&ev.button==0&&GUI.enabled&&cell.Contains(ev.mousePosition)){
                    d.active=null;focus=e;showOriginalLayerTone=false;collapseProperties=false;
                    frameMode=0;scroll=Vector2.zero;GUI.FocusControl(null);ev.Use();Repaint();
                }
            }
            for(int i=0;i<items.Count;i++){
                float top=(i+overlays.Length)*34;
                if(top<layerScroll.y-34||top>layerScroll.y+listRect.height)continue;
                var z=items[i].row;var cell=R(0,top,rw,33);bool over=cell.Contains(ev.mousePosition);
                if(pngInside&&HandleLayerPngDrop(g,c,cell,null,z,z.folder&&Mathf.Abs(ev.mousePosition.y-top-17)<10?0:ev.mousePosition.y<top+17?-1:1,true))break;
                Box(cell,z==d.active&&editFocus==null?marked:over?hover:card,3);
                var eye=R(0,top+3,24,26);
                Icon(R(4,top+9,16,16),z.hidden?10:9,z.hidden?dim:text);
                EditorGUIUtility.AddCursorRect(eye,MouseCursor.Link);
                if(GUI.enabled&&eye.Contains(ev.mousePosition)&&ev.type==EventType.MouseDown&&ev.button==0){
                    TogglePsdVisibility(g,c,z,ev.alt);ev.Use();
                }else if(eyeSweep&&ev.type==EventType.MouseDrag&&eye.Contains(ev.mousePosition)&&z.hidden!=hideSweep){
                    z.hidden=hideSweep;ev.Use();Changed(g,c);
                }
                float pad=25+Mathf.Min(60,items[i].depth*12);
                if(z.folder){
                    if(Btn(R(pad,top+4,18,24),z.Closed?27:20,L("展開 / 收合","展開・折りたたみ"))){z.section=z.Closed?1:2;Repaint();}
                    Icon(R(pad+20,top+8,17,17),22,dim);
                }else{
                    if(z.clip)Label(R(pad,top,16,33),"↳",dim);
                    var thumb=R(pad+16,top+4,26,25);
                    if(z.raster&&!z.Image&&!z.hidden&&ev.type==EventType.Repaint&&!z.special&&z.w*(long)z.h<=4194304){
                        bool parentHidden=false;for(var p=z.parent;p!=null;p=p.parent)if(p.hidden){parentHidden=true;break;}
                        if(!parentHidden)try{d.Load(z);}catch(Exception err){message=err.Message;failed=true;}
                    }
                    if(z.Image)EditorGUI.DrawTextureTransparent(thumb,z.Image,ScaleMode.ScaleToFit);
                    else if(z.ramp)GUI.DrawTexture(thumb,z.ramp);
                    else Icon(thumb,z.grade||z.hueOffset>=0?8:16,dim);
                }
                                float left=pad+47;var nr=R(left,top+5,rw-left-33,22);
                var gear=R(rw-28,top+4,25,25);
                if((over||z==d.active&&editFocus==null)&&Btn(gear,8,L("所選圖層設定","選択レイヤーの設定"))){
                    SelectPsdRow(c,z);PopupWindow.Show(gear,new PsdLayerSettings(this,g,c,z));
                }
                if(z==renaming){
                    GUI.SetNextControlName("PSDName");draftName=EditorGUI.TextField(nr,draftName);
                    GUI.FocusControl("PSDName");
                    if((ev.type==EventType.KeyDown&&(ev.keyCode==KeyCode.Return||ev.keyCode==KeyCode.Escape))||(ev.type==EventType.MouseDown&&!nr.Contains(ev.mousePosition))){
                        if(ev.keyCode!=KeyCode.Escape&&!string.IsNullOrWhiteSpace(draftName)){RememberPsdAttributes(g,c,z,new PsdAttributes(z));z.name=draftName.Substring(0,Math.Min(255,draftName.Length));d.dirty=true;g.dirty=true;}
                        renaming=null;GUI.FocusControl(null);ev.Use();
                    }
                    continue;
                }
                Label(nr,z.name+(PsdIndex.HasMask(z)?"  ◩":""),z.hidden?dim:text,11,z.folder);
                if(!over||!GUI.enabled)continue;
                if(ev.type==EventType.ContextClick){SelectPsdRow(c,z);WorkspaceMenu(g,c,2);ev.Use();continue;}
                if(ev.type==EventType.MouseDown&&ev.button==0&&!gear.Contains(ev.mousePosition)){
                    if(ev.alt&&ev.mousePosition.x<left)FitLayer(c,z);
                    SelectPsdRow(c,z);dragged=z;GUI.FocusControl(null);
                    if(ev.clickCount==2&&nr.Contains(ev.mousePosition)){renaming=z;draftName=z.name;dragged=null;}
                    ev.Use();Repaint();
                }else if(ev.type==EventType.MouseDrag&&dragged!=null){
                    DragAndDrop.PrepareStartDrag();DragAndDrop.SetGenericData("PC.Layer",dragged);DragAndDrop.StartDrag(dragged.name);dragged=null;ev.Use();
                }else if((ev.type==EventType.DragUpdated||ev.type==EventType.DragPerform)&&DragAndDrop.GetGenericData("PC.Layer") is Row src&&d.Flatten(d.roots).Contains(src)){
                    int dir=z.folder&&Mathf.Abs(ev.mousePosition.y-top-17)<10?0:ev.mousePosition.y<top+17?-1:1;
                    DragAndDrop.visualMode=Inside(z,src)?DragAndDropVisualMode.Rejected:DragAndDropVisualMode.Move;
                    if(ev.type==EventType.DragPerform){DragAndDrop.AcceptDrag();MoveRow(g,c,src,z,dir);}
                    ev.Use();
                }
            }
        }finally{GUI.EndScrollView();}
        HandleLayerPngDrop(g,c,listRect,intoPsd:true);
    }

    static bool Inside(Row child,Row parent){for(var p=child;p!=null;p=p.parent)if(p==parent)return true;return false;}
}
}