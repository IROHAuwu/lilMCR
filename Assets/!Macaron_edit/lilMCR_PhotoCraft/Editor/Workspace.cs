using static Chromaloom.PhotoCraftText;
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace Chromaloom
{
    // Adapted from PhotoCraft Studio theme / tool sections (see ThirdPartyNotices).
    public sealed partial class PhotoCraft
    {
        static Color C(int r,int g,int b)=>new Color32((byte)r,(byte)g,(byte)b,255);
        static readonly Color chrome=C(20,20,21),dock=C(17,17,18),card=C(26,26,28),field=C(35,35,38),
            border=C(52,52,57),hover=C(44,44,48),text=C(236,236,240),dim=C(158,158,168),marked=C(51,47,76);
        static liltoon_MCR.ML.Language cachedToolsLang=(liltoon_MCR.ML.Language)(-1);
        static string[] cachedTools;
        static string[] tools{
            get{
                var lang=liltoon_MCR.ML.Current;
                if(cachedTools==null||cachedToolsLang!=lang){
                    cachedToolsLang=lang;
                    cachedTools=new[]{L("平移  H","手のひら  H"),L("縮放  Z","ズーム  Z"),L("矩形選區  M","長方形選択  M"),L("吸管  I","スポイト  I"),L("筆刷  B","ブラシ  B"),L("橡皮擦  E","消しゴム  E"),L("色階  L","レベル補正  L"),L("色調校正  T","色調補正  T"),L("移動／變形  V","移動・変形  V"),L("液化  U","ゆがみ  U")};
                }
                return cachedTools;
            }
        }
        static readonly KeyCode[] ShortcutKeys={KeyCode.H,KeyCode.Z,KeyCode.M,KeyCode.I,KeyCode.B,KeyCode.E,KeyCode.L,KeyCode.T,KeyCode.V,KeyCode.U};
        string[] cachedGroupLabels;
        int cachedGroupLabelsSig;
        string[] GroupLabels(){
            int sig=ComputeGroupLabelsSignature();
            if(cachedGroupLabels!=null&&cachedGroupLabels.Length==groups.Count&&cachedGroupLabelsSig==sig)return cachedGroupLabels;
            cachedGroupLabels=new string[groups.Count];
            for(int i=0;i<groups.Count;i++){
                var x=groups[i];
                cachedGroupLabels[i]=(x.dirty?"●  ":"")+string.Join(",",x.slots)+"    "+(x.original?x.original.name:"—");
            }
            cachedGroupLabelsSig=sig;
            return cachedGroupLabels;
        }
        int ComputeGroupLabelsSignature(){
            unchecked{
                int h=groups.Count*397;
                for(int i=0;i<groups.Count;i++){
                    var x=groups[i];
                    h=h*31+(x.dirty?1:0);
                    h=h*31+(x.original?x.original.GetInstanceID():0);
                    int sc=x.slots.Count;
                    h=h*31+sc;
                    for(int s=0;s<sc;s++)h=h*31+x.slots[s];
                }
                return h;
            }
        }
        bool HasAnyDirtyGroup(){
            for(int i=0;i<groups.Count;i++)if(groups[i].dirty)return true;
            return false;
        }
        // PhotoCraft v0.24.6 ToolCommand::Move uses the "move" glyph, already in the atlas.
                // PhotoCraft's Filter menu has no Liquify glyph; use the original
        // default Forward Warp pointer from the pinned craft-libs SVG.
        const int LiquifyPointerGlyph=32;
        static readonly int[] glyph={0,1,6,3,4,5,7,8,11,LiquifyPointerGlyph};
        static readonly int[] ToolOrder={MoveTool,0,2,4,5,LiquifyTool};
        int tool;
        Texture2D atlas,liquifyPointer;
        float zoom=1,split=.43f;
        Vector2 pan,anchor,layerScroll;
        Vector4 region=new Vector4(0,0,1,1);
        bool selecting, dryStroke;
        int canvasGestureControl;
        int frameMode;
        bool showPsdMainColor,showOriginalLayerTone,showLevelsInProperties,showPsdChannelGrade;
        [SerializeField] bool collapseProperties;
        bool IsPsdWorkspace(Channel c)=>c.psd!=null&&(frameMode==2||!showPsdMainColor&&focus==null);
        RenderTexture display;
        Channel selected;
        string filter="";
        static Rect R(float x,float y,float w,float h)=>new Rect(x,y,Mathf.Max(0,w),Mathf.Max(0,h));
        static void Box(Rect r,Color color,float radius=0){
            if(Event.current.type!=EventType.Repaint)return;
            if(radius==0)EditorGUI.DrawRect(r,color);
            else GUI.DrawTexture(r,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,color,0,radius);
        }
        static GUIStyle labelStyle,messageStyle;
        static void Label(Rect r,string value,Color color,int size=11,bool bold=false,TextAnchor anchor=TextAnchor.MiddleLeft){
            if(labelStyle==null)labelStyle=new GUIStyle(EditorStyles.label){clipping=TextClipping.Clip,padding=new RectOffset(0,0,0,0)};
            labelStyle.fontSize=size;labelStyle.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            labelStyle.alignment=anchor;labelStyle.normal.textColor=color;
            GUI.Label(r,value,labelStyle);
        }
        void Icon(Rect r,int i,Color c){
            if(i==LiquifyPointerGlyph){
                if(!liquifyPointer)liquifyPointer=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/LiquifyPointer.png");
                if(liquifyPointer){var prior=GUI.color;GUI.color=c;GUI.DrawTexture(r,liquifyPointer,ScaleMode.ScaleToFit,true);GUI.color=prior;return;}
                i=8;
            }
            if(!atlas)atlas=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/StudioGlyphs.png");
            if(!atlas)return;
            var old=GUI.color;GUI.color=c;
            GUI.DrawTextureWithTexCoords(r,atlas,new Rect((i%8*64+8)/512f,1-(i/8*64+56)/256f,48/512f,48/256f));
            GUI.color=old;
        }
        bool Hit(Rect r,string hint){
            EditorGUIUtility.AddCursorRect(r,MouseCursor.Link);
            return GUI.Button(r,new GUIContent("",hint),GUIStyle.none);
        }
        bool Btn(Rect r,int id,string hint,bool active=false){
            bool over=r.Contains(Event.current.mousePosition);
            if(active||over)Box(r,active?marked:hover,5);
            Icon(R(r.center.x-8,r.center.y-8,16,16),id,active?C(202,194,255):over?Color.white:C(195,195,205));
            return Hit(r,hint);
        }
        bool Pill(Rect r,string label,bool active=false){
            Box(r,active?accent:r.Contains(Event.current.mousePosition)?border:field,5);
            Label(r,label,Color.white,11,true,TextAnchor.MiddleCenter);return Hit(r,label);
        }
        void ReleaseCanvas(){if(display)DestroyImmediate(display);display=null;selected=null;}
        void ResetView(){zoom=1;pan=Vector2.zero;FinishCanvasGesture();}
        void FinishCanvasGesture()
        {
            selecting=false;dryStroke=false;canvasGestureControl=0;
            FinishStrokeHistory();
        }
        void RefreshCanvas(Channel c,Material m){
            selected=c;
            if(!c.input){ReleaseCanvas();selected=c;return;}
            if(display&&(display.width!=c.input.width||display.height!=c.input.height))ReleaseCanvas();
            selected=c;
            if(!display)display=c.NewRT();
            var tone=m.HasProperty(c.hsvg)?c.MaterialTone:Channel.Neutral;
            var old=RenderTexture.active;bool gamma=GL.sRGBWrite;
            try{
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                Fx.SetFloat("_Mode",0);Fx.SetFloat("_Amount",1);Fx.SetVector("_Tone",tone);
                Fx.SetTexture("_Mask",Texture2D.whiteTexture);Fx.SetVector("_Bounds",new Vector4(0,0,1,1));
                Fx.SetVector("_Region",new Vector4(0,0,1,1));Fx.SetColor("_Tint",c.color);Channel.BindLevels(Fx,default);
                Graphics.Blit(c.Output,display,Fx);
            }finally{GL.sRGBWrite=gamma;RenderTexture.active=old;}
        }
        void Switch(bool clearHistory=true){EndLayerTransform(true);ReleaseLiquify();showOriginalLayerTone=false;showPsdMainColor=false;showPsdChannelGrade=false;brushEyedropper=false;focus=null;message=null;ResetSelectionShape();ResetView();if(clearHistory)ClearUndo();ReleaseCanvas();filter="";showPsdSearch=false;scroll=layerScroll=Vector2.zero;}
        // PSD layers of materials that are not shown stay loaded up to this amount, so that going back and forth is quick.
        const long HiddenPsdBudget=512L*1024*1024;
        int materialSwitches;
        void SwitchMaterial(int index)
        {
            if(current>=0&&current<groups.Count)groups[current].leftAt=++materialSwitches;
            current=index;Switch(false);
            long bytes=0;
            foreach(var g in groups.Where(x=>x!=groups[index]&&!x.dirty).OrderByDescending(x=>x.leftAt))
                foreach(var c in g.channels)if(c.psd!=null&&(bytes+=c.psd.LoadedBytes())>HiddenPsdBudget)c.psd.Unload();
        }
        void ShowChannelProperties(Channel c)
        {
            FlushPropertyAdjustment();
            focus=null;if(c.psd!=null)c.psd.active=null;
            showOriginalLayerTone=showPsdMainColor=showPsdChannelGrade=false;
            frameMode=0;renaming=dragged=null;queuedLayerDrag=null;
            collapseProperties=false;scroll=Vector2.zero;
            if(Event.current!=null){GUI.FocusControl(null);EditorGUIUtility.editingTextField=false;}
            Repaint();
        }

        static bool LayerListBlankHit(EventType type,int button,Vector2 position,bool inside,float width,float rowsHeight)
            => inside&&type==EventType.MouseDown&&button==0&&
               position.x>=0&&position.x<width&&position.y>=rowsHeight;

        void HandleLayerListBlank(Channel c,Event ev,bool inside,float width,float rowsHeight)
        {
            if(!GUI.enabled||!LayerListBlankHit(ev.type,ev.button,ev.mousePosition,inside,width,rowsHeight))return;
            ShowChannelProperties(c);ev.Use();
        }

        float LayerOpacity(float y,float w,float value)
        {
            float percent=value*100f;
            float next=Range(y,w,L("圖層不透明度","レイヤー不透明度"),percent,0,100,labelWidth:103);
            return next==percent?value:next*.01f;
        }

        void ChangeTool(Group g,Channel c,int i){
            if(compare)return;
            if(i==6||i==7)return;
            if(i!=MoveTool)EndLayerTransform(true);if(i!=LiquifyTool)ReleaseLiquify();brushEyedropper=false;tool=i;
            if(frameMode!=1&&!IsPsdWorkspace(c))frameMode=0;
            scroll=Vector2.zero;Repaint();
        }
        void NewLayer(Group g,Channel c,bool ink){
            Add(g,c,ink);if(!ink)focus.region=region;tool=ink?4:0;frameMode=0;scroll=layerScroll=Vector2.zero;
        }
        void OnGUI(){
            wantsMouseMove=true;
            var ev=Event.current;

            if(transformDrag!=null&&ev.rawType==EventType.KeyDown&&ev.keyCode==KeyCode.Escape){
                Run(()=>EndLayerTransform(true));ev.Use();
            }
            if(transformDrag!=null&&ev.rawType==EventType.MouseUp&&GUIUtility.hotControl!=transformDrag.control)
                Run(()=>EndLayerTransform(false));
            if(moveDrag!=null&&ev.rawType==EventType.MouseUp&&GUIUtility.hotControl!=moveDrag.control)
                Run(()=>EndCanvasMove(false));
            if(canvasGestureControl!=0&&ev.rawType==EventType.MouseUp&&GUIUtility.hotControl!=canvasGestureControl)
                FinishCanvasGesture();
            if(ev.type==EventType.MouseMove)Repaint();
            float w=position.width,h=position.height;bool wide=w>=660;
            Box(R(0,0,w,h),chrome);
            if(EditorApplication.isPlayingOrWillChangePlaymode){Label(R(12,8,w-24,22),L("請返回編輯模式","編集モードに戻ってください"),dim);return;}
            if(!previewVisible)PauseHair();
            if(!mesh&&groups.Count>0)Clear();
            if(!mesh&&model&&Meshes().Length>0)Bind(model);
            BeginPropertyHistoryEvent(ev);
            var oldWidth=EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth=46;
            try{
                float right=wide?w-306:0;
                float panel=w-right;
                Box(R(0,0,w,35),card);
                float languageLeft=wide?115:Mathf.Clamp(w-154,0,115);
                if(languageLeft>=29)Icon(R(10,9,17,17),16,accent);
                if(languageLeft>=76)Label(R(34,0,Mathf.Min(84,languageLeft-34),35),"PhotoCraft",text,14,true);
                LanguageButton(languageLeft);
                if(Btn(R(w-93,4,27,27),21,L("重新讀取模型","モデルを再読み込み"))&&Discard()){Scan();Switch();}
                if(Btn(R(w-63,4,27,27),22,L("開啟同目錄的編輯稿","同じフォルダーの編集データを開く"))&&groups.Count>0)Run(()=>Reopen(groups[current]));
                if(Btn(R(w-33,4,27,27),compare?13:9,L("比較原始材質","元のマテリアルと比較"),compare)){
                    compare=!compare;Run(()=>{foreach(var item in groups.Where(x=>x.dirty||x.psdPreview))Preview(item);});
                }
                Box(R(right,36,panel,h-36),dock);
                var obj=R(right+9,43,panel-86,21);
                var go=(GameObject)EditorGUI.ObjectField(obj,model,typeof(GameObject),true);
                if(go!=model&&Discard()){Bind(go);Switch();}
                if(Pill(R(w-70,41,60,23),L("取選取","選択反映"))&&Selection.activeGameObject&&Discard()){Bind(Selection.activeGameObject);Switch();}
                float y=70;
                var rs=Meshes();
                if(rs.Length>1){
                    int j=EditorGUI.Popup(R(right+10,y,panel-20,20),Math.Max(0,Array.IndexOf(rs,mesh)),MeshLabels(rs));
                    if(j>=0&&rs[j]!=mesh&&Discard()){Clear();mesh=rs[j];Scan();Switch();}
                    y+=24;
                }
                if(groups.Count==0){
                    var empty=R(10,y+6,w-20,h-y-18);Box(empty,card,8);
                    float mid=empty.center.y;
                    Icon(R(empty.center.x-18,mid-55,36,36),12,accent);
                    Label(R(0,mid-10,w,25),model?L("找不到可編輯的主色","編集可能なメインカラーがありません"):L("拖入場景中的模型","シーンのモデルをドロップ"),text,14,true,TextAnchor.MiddleCenter);
                    Label(R(0,mid+18,w,20),"lilToon    /    lilMCR",dim,11,false,TextAnchor.MiddleCenter);
                    if(Pill(R(w/2-75,mid+52,150,31),L("使用目前選取","選択中のモデルを使用"),true)&&Selection.activeGameObject)Bind(Selection.activeGameObject);
                    if(empty.Contains(ev.mousePosition)&&(ev.type==EventType.DragUpdated||ev.type==EventType.DragPerform)){
                        var drag=DragAndDrop.objectReferences.FirstOrDefault();
                        var owner=drag as GameObject??(drag as Component)?.gameObject;
                        if(owner){DragAndDrop.visualMode=DragAndDropVisualMode.Link;if(ev.type==EventType.DragPerform){DragAndDrop.AcceptDrag();Bind(owner);}ev.Use();}
                    }
                    return;
                }
                var names=GroupLabels();
                int index=EditorGUI.Popup(R(right+10,y,panel-20,20),current,names);
                if(index>=0&&index!=current)SwitchMaterial(index);
                var g=groups[current];
                if(!g.source||!Matches(g)){Label(R(right+10,y+25,panel-20,30),L("目標已變更，請重讀","対象が変わりました。再読み込みしてください。"),dim);return;}
                y+=24;
                y+=DrawMainTextureTiles(g,right,y,panel,wide,ev);
                var c=g.channels[g.tab];if(!compare)CommandBar(g,c,wide,languageLeft+34,ev);
                if(selected!=c){frameMode=0;showPsdMainColor=false;showOriginalLayerTone=false;showPsdChannelGrade=false;var note=message;Run(()=>DisplayGroupChannel(g,c));if(!failed)message=note;}   // "Applied" after a save is still to be read
                if(moveDrag==null&&!HandleCanvasHistory(g,c,ev)&&!HandleClipboard(g,c,ev)&&ev.type==EventType.KeyDown&&!EditorGUIUtility.editingTextField&&!compare){
                    int key=Array.IndexOf(ShortcutKeys,ev.keyCode);
                    if(ev.control&&ev.keyCode==KeyCode.S&&IsPsdWorkspace(c)){Run(()=>ExportPSD(c));ev.Use();}
                    else if(canvasGestureControl==0&&!ev.control&&!ev.command&&!ev.alt&&ev.keyCode==KeyCode.W){SelectMagicWand();Run(()=>ChangeTool(g,c,2));ev.Use();}
                    else if(canvasGestureControl==0&&!ev.control&&!ev.command&&!ev.alt&&key>=0){if(key==3)ToggleBrushEyedropper();else if(key==2){SelectionShortcut(false,ev.shift);Run(()=>ChangeTool(g,c,2));}else if(key==6){SelectionShortcut(true,ev.shift&&tool==2);Run(()=>ChangeTool(g,c,2));}else if(key!=7)Run(()=>ChangeTool(g,c,key));ev.Use();}
                    else if(ev.keyCode==KeyCode.Escape){
                        if(liquifyControl!=0){FinishLiquifyGesture();ev.Use();return;}
                        if(selectionControl!=0||selectionTrack.Count>0){CancelSelectionGesture();ev.Use();Repaint();return;}
                        if(brushEyedropper){brushEyedropper=false;ev.Use();Repaint();return;}
                        if(canvasGestureControl!=0&&GUIUtility.hotControl==canvasGestureControl)GUIUtility.hotControl=0;
                        ClearSelectionWithUndo(c);ev.Use();
                    }
                }
                float bottom=h-44;
                if(!string.IsNullOrEmpty(message)){
                    bottom-=34;Box(R(right+5,bottom,panel-10,33),failed?C(81,43,40):marked,4);
                    if(messageStyle==null)messageStyle=new GUIStyle(EditorStyles.wordWrappedMiniLabel);
                    messageStyle.normal.textColor=text;
                    GUI.Label(R(right+10,bottom,panel-20,32),new GUIContent(message,message),messageStyle);
                }
                float left=wide?40:0, cw=wide?right-40:w;
                float cy=wide?36:y;
                // Docked Unity tabs can be shorter than EditorWindow.minSize.
                // Reserve space for the toolbar, status line, and layer controls.
                float narrowRoom=Mathf.Max(0,bottom-y-30-7);
                float optionsHeight=tool==4||tool==5?PaintBarHeight(cw):tool==LiquifyTool?LiquifyOptionsHeight(cw):tool==MoveTool||tool==2?31:0;
                float bar=optionsHeight>0?optionsHeight:wide?31:0;
                float minCanvasBlock=bar+21+120;
                float reserve=Mathf.Clamp(narrowRoom-minCanvasBlock,Mathf.Min(52,narrowRoom),170);
                float maxCanvas=Mathf.Max(0,narrowRoom-reserve);
                float chgt=wide?h-36:Mathf.Clamp(narrowRoom*split,Mathf.Min(maxCanvas,minCanvasBlock),maxCanvas);
                if(wide)Box(R(0,36,39,h-36),card);
                else {Box(R(0,cy,w,30),card);cy+=30;}
                var toolLabels=tools;
                for(int slot=0;slot<ToolOrder.Length;slot++){
                    int i=ToolOrder[slot];
                    var rr=wide?R(4,43+slot*33+(slot>3?6:0)+(slot>6?6:0),30,30):R(4+slot*(w-8)/ToolOrder.Length,cy-29,(w-8)/ToolOrder.Length-2,27);
                    if(Btn(rr,glyph[i],toolLabels[i],tool==i))Run(()=>ChangeTool(g,c,i));
                }
                if(bar>0)Options(g,c,R(left,cy,cw,bar));
                var canvas=R(left,cy+bar,cw,chgt-21-bar);
                canvasArea=canvas;if(canvas.width>=17&&canvas.height>=17)RunCanvas(g,c,canvas);
                Box(R(left,canvas.yMax,cw,21),card);
                Label(R(left+7,canvas.yMax,cw-90,21),c.input?$"{c.input.width} × {c.input.height}    /    {Mathf.RoundToInt(zoom*100)}% " + L("配適","フィット"):L("無貼圖","画像なし"),dim,10);
                if(Btn(R(left+cw-72,canvas.yMax,23,20),29,L("縮小","ズームアウト")))zoom=Mathf.Max(.25f,zoom*.8f);
                if(Btn(R(left+cw-48,canvas.yMax,23,20),2,L("符合畫面","画面に合わせる")))ResetView();
                if(Btn(R(left+cw-24,canvas.yMax,23,20),14,L("放大","ズームイン")))zoom=Mathf.Min(64,zoom*1.25f);
                if(!wide){
                    y=canvas.yMax+21;
                    var handle=R(0,y,w,7);Box(handle,chrome);Box(R(w/2-19,y+2,38,3),border,1);
                    EditorGUIUtility.AddCursorRect(handle,MouseCursor.ResizeVertical);
                    int id=GUIUtility.GetControlID(FocusType.Passive);
                    if(ev.type==EventType.MouseDown&&handle.Contains(ev.mousePosition)){GUIUtility.hotControl=id;ev.Use();}
                    if(GUIUtility.hotControl==id){if(ev.type==EventType.MouseDrag){split=Mathf.Clamp(split+ev.delta.y/Mathf.Max(80,h-270),.15f,.8f);ev.Use();}else if(ev.type==EventType.MouseUp){GUIUtility.hotControl=0;ev.Use();}}
                    y+=7;
                }
                using(new EditorGUI.DisabledScope(compare)){
                    Panel(g,c,R(right,y,panel,bottom-y));
                    Box(R(right,h-43,panel,43),card);
                    if(Btn(R(right+6,h-36,28,28),21,L("還原此材質","マテリアルを元に戻す"))&&(!g.dirty||EditorUtility.DisplayDialog(L("還原","戻す"),L("放棄這組的編輯？","このマテリアルの変更を破棄しますか？"),L("還原","戻す"),L("取消","キャンセル")))){
                        Restore(g);foreach(var item in g.channels)item.Clear();g.Init(g.original);g.dirty=false;Switch();
                    }
                    float bw=(panel-53)/2;
                    if(Pill(R(right+39,h-37,bw,30),L("分別儲存","個別に保存")))Run(()=>Save(g,false));
                    if(Pill(R(right+44+bw,h-37,bw,30),L("合成至主色 1","メイン1に統合"),true))Run(()=>Save(g,true));
                }
            }finally{
                EndPropertyHistoryEvent();
                EditorGUIUtility.labelWidth=oldWidth;
                hasUnsavedChanges=HasAnyDirtyGroup();
                saveChangesMessage=L("還有尚未儲存的主色編輯。儲存會分別輸出目前編輯的材質組。","未保存の変更があります。保存すると編集中のマテリアルごとに画像を出力します。");
            }
        }
        public override void SaveChanges(){
            bool allSaved=true;
            foreach(var g in groups.Where(x=>x.dirty).ToArray()){
                try{Save(g,false);}
                catch(Exception e){message=e.GetBaseException().Message;failed=true;allSaved=false;break;}
            }
            hasUnsavedChanges=groups.Any(g=>g.dirty);
            if(allSaved&&!hasUnsavedChanges)base.SaveChanges();
            Repaint();
        }


        void Options(Group g,Channel c,Rect r){
            Box(r,card);
            if(tool==4||tool==5){
                BrushOptions(r);
            }else if(tool==2){
                DrawSelectionOptions(r);
            }else if(tool==LiquifyTool){
                LiquifyOptions(c,r);
            }else if(tool==MoveTool){
                Label(R(r.x+8,r.y,r.width-68,30),L("移動／變形 · 拖角等比，Shift 自由","移動・変形 · 角で比率維持、Shiftで自由"),text,11,true);
                using(new EditorGUI.DisabledScope(!CanUndo))
                    if(Btn(R(r.xMax-61,r.y+2,27,26),21,L("復原  Ctrl+Z","元に戻す  Ctrl+Z")))Run(()=>History(g,c));
                using(new EditorGUI.DisabledScope(!CanRedo))
                    if(Btn(R(r.xMax-31,r.y+2,27,26),23,L("重做  Ctrl+Y","やり直す  Ctrl+Y")))Run(()=>History(g,c,true));
            }else{
                Label(R(r.x+10,r.y,105,30),tools[tool],text,12,true);
                Label(R(r.x+106,r.y,r.width-117,30),c.input?c.input.name:"",dim);
            }
        }
        Vector2 Pointer(Rect rect,Vector2 pos){
            var n=Rect.PointToNormalized(rect,pos);return new Vector2(n.x,1-n.y);
        }
        static Vector2 CanvasStrokePointer(Rect rect,Vector2 point)
            => new Vector2((point.x-rect.x)/Mathf.Max(.001f,rect.width),
                           1f-(point.y-rect.y)/Mathf.Max(.001f,rect.height));

        void RunCanvas(Group g,Channel c,Rect area){
            Box(area,C(14,14,15));
                        if(!c.input){
                if(HandleLayerPngDrop(g,c,area))return;
                Label(area,L("從 Project 拖入圖片建立底層","Projectから画像をドロップして背景を作成"),dim,11,false,TextAnchor.MiddleCenter);
                return;
            }
            GUI.BeginGroup(area);
            try{
                var ev=Event.current;var mp=ev.mousePosition;
                var space=R(0,0,area.width,area.height);
                float scale=Mathf.Min((area.width-16)/c.input.width,(area.height-16)/c.input.height)*zoom;
                var size=new Vector2(c.input.width*scale,c.input.height*scale);
                var rect=new Rect(space.center+pan-size*.5f,size);
                var img=compare?(Texture)g.original.GetTexture(c.tex):display?(Texture)display:c.Output;
                if(img)EditorGUI.DrawTextureTransparent(rect,img,ScaleMode.StretchToFill);
                DrawLayerOutline(c,rect);
                DrawBrushPreview(space,scale);
                DrawSelectionDraft(rect);
                if(!DrawComplexSelection(c,rect)&&region!=FullSelection){
                    Rect sel=R(rect.x+region.x*size.x,rect.y+(1-region.w)*size.y,(region.z-region.x)*size.x,(region.w-region.y)*size.y);
                    DrawSelectionMarquee(sel);
                }
                if(compare)return;
                int id=GUIUtility.GetControlID(FocusType.Passive);
                bool inside=space.Contains(mp);
                if(SelectionCanvasEvent(g,c,rect,mp,inside,id,ev))return;
                if(LayerTransformCanvasEvent(g,c,rect,mp,inside,id,ev))return;
                if(!brushEyedropper&&MoveCanvasEvent(g,c,rect,mp,inside,id,ev))return;
                if(ev.type==EventType.MouseUp&&canvasGestureControl!=0&&GUIUtility.hotControl==canvasGestureControl){
                    GUIUtility.hotControl=0;FinishCanvasGesture();ev.Use();Repaint();return;
                }
                if(inside&&(ev.type==EventType.ScrollWheel||(ev.type==EventType.MouseDown&&ev.button==0&&tool==1))){
                    float before=zoom;
                    zoom=Mathf.Clamp(zoom*(ev.type==EventType.ScrollWheel?Mathf.Pow(1.12f,-ev.delta.y):ev.alt?.8f:1.25f),.25f,64);
                    pan=(mp-space.center)-(mp-space.center-pan)*zoom/before;
                    ev.Use();Repaint();return;
                }
                if(brushEyedropper)EditorGUIUtility.AddCursorRect(rect,MouseCursor.ArrowPlus);
                else if(tool==0)EditorGUIUtility.AddCursorRect(space,MouseCursor.Pan);
                if(!brushEyedropper&&tool==MoveTool)EditorGUIUtility.AddCursorRect(rect,MouseCursor.MoveArrow);
                if(!brushTipPreview&&!brushEyedropper&&inside&&rect.Contains(mp)&&(tool==4||tool==5)&&ev.type==EventType.Repaint){
                    var tip=TipShape(radius,1-softness);
                    // PhotoCraft's normal brush-tip cursor uses the 50% coverage contour.
                    float contour=Mathf.Max(1,(tip.x+.8304f*tip.y)*scale);
                    Handles.BeginGUI();var prev=Handles.color;Handles.color=Color.black;
                    Handles.DrawWireDisc(mp,Vector3.forward,contour+1);
                    Handles.color=Color.white;Handles.DrawWireDisc(mp,Vector3.forward,contour);Handles.color=prev;Handles.EndGUI();
                }
                bool down=inside&&ev.type==EventType.MouseDown;
                var uv=Pointer(rect,mp);
                if(down&&brushEyedropper&&ev.button==0&&!spacePan&&!ev.alt){
                    if(rect.Contains(mp)&&display){
                        GUI.FocusControl(null);EditorGUIUtility.editingTextField=false;
                        Run(()=>TakeBrushSample(uv));
                    }
                    ev.Use();return;
                }
                if(down&&(spacePan||tool==0||ev.button==2||ev.alt)){
                    GUIUtility.hotControl=canvasGestureControl=id;selecting=false;ev.Use();return;
                }
                if(canvasGestureControl!=0&&GUIUtility.hotControl==canvasGestureControl&&ev.type==EventType.MouseDrag&&!selecting){
                    pan+=ev.delta;ev.Use();Repaint();return;
                }
                if(LiquifyCanvas(g,c,rect,mp,id,inside,ev))return;
                if(down&&ev.button==0&&rect.Contains(mp)){

                    if(tool!=4&&tool!=5)return;
                    GUI.FocusControl(null);EditorGUIUtility.editingTextField=false;
                    GUIUtility.hotControl=canvasGestureControl=id;
                    selecting=true;anchor=mp;from=uv;
                    dryStroke=tool!=2&&(CurrentBrushOpacity<=0||brushFlow<=0);
                    if(dryStroke){ev.Use();Repaint();return;}
                    if(tool!=2){

                        paintingPSD=IsPsdWorkspace(c);
                        if(paintingPSD){
                            if(!PsdIndex.CanPaint(c.psd.active)){message=L("請選擇可見、未鎖定的 PSD 像素層","表示中でロックされていないPSDのピクセルレイヤーを選択してください。");selecting=false;GUIUtility.hotControl=0;ev.Use();return;}
                            Run(()=>BeginPsdBrushStroke(g,c,tool==5||brushBlend==3));
                            if(failed){selecting=false;GUIUtility.hotControl=0;ev.Use();return;}
                        }else{
                        if(focus==null||!focus.paint||!focus.enabled)NewLayer(g,c,true);
                        if(focus==null)return;
                        Run(()=>{c.Canvas(focus);BeginStrokeHistory(c,focus.canvas,focus);InitStrokeBrush();});
                        if(failed){selecting=false;GUIUtility.hotControl=0;ev.Use();return;}
                        }
                    }
                }
                if(canvasGestureControl==0||GUIUtility.hotControl!=canvasGestureControl||!selecting||(!down&&ev.type!=EventType.MouseDrag))return;
                if(dryStroke){ev.Use();Repaint();return;}
                if(pendingHistory!=null){
                    // Keep the real pointer trajectory through the viewport edge.
                    // The GPU clips the stroke to the document/selection; clamping
                    // the pointer itself would paint incorrectly along the border.
                    var dragUv=CanvasStrokePointer(rect,mp);
                    Run(()=>PaintCanvasSegment(g,c,from,dragUv,tool==5));
                    from=dragUv;
                }
                ev.Use();Repaint();
            }finally{GUI.EndGroup();}
        }
        float Range(float y,float width,string title,float value,float min,float max,int gradient=0,float labelWidth=44){
            Label(R(2,y,labelWidth,22),title,dim);
            float left=labelWidth+4;
            var rect=R(left,y+9,width-left-59,4);
            Box(rect,border,2);
            float u=Mathf.InverseLerp(min,max,value);
            if(gradient==1){
                for(int i=0;i<32;i++)Box(R(rect.x+rect.width*i/32,rect.y,rect.width/32+1,4),Color.HSVToRGB((i+16)%32/32f,.68f,.97f));
            }else Box(R(rect.x,rect.y,rect.width*u,4),accent,2);
            Box(R(rect.x+rect.width*u-5,y+6,10,10),text,5);
            var hit=R(left-5,y,width-left-48,21);var ev=Event.current;
            int id=GUIUtility.GetControlID(FocusType.Passive);
            EditorGUIUtility.AddCursorRect(hit,MouseCursor.SlideArrow);
            if(ev.type==EventType.MouseDown&&ev.button==0&&hit.Contains(ev.mousePosition)){GUIUtility.hotControl=id;}
            if(GUIUtility.hotControl==id){
                if(ev.type==EventType.MouseDown||ev.type==EventType.MouseDrag){
                    value=Mathf.Round(Mathf.Lerp(min,max,Mathf.InverseLerp(rect.x,rect.xMax,ev.mousePosition.x))*1000)/1000;GUI.changed=true;ev.Use();
                }else if(ev.type==EventType.MouseUp){GUIUtility.hotControl=0;ev.Use();}
            }
            return Mathf.Clamp(EditorGUI.DelayedFloatField(R(width-48,y+2,46,18),value),min,max);
        }
        Vector4 ToneSliders(float y,float w,Vector4 v)
        {
            v.x=Range(y,w,L("色相","色相"),v.x,-.5f,.5f,1,58);
            v.y=Range(y+23,w,L("彩度","彩度"),v.y,0,2,0,58);
            v.z=Range(y+46,w,L("明度","明度"),v.z,0,2,0,58);
            v.w=Range(y+69,w,L("Gamma","ガンマ"),v.w,.01f,2,0,58);
            return v;
        }

        void DrawCombinedGrade(float y,float w,ref Vector4 tone,ref PhotoLevels levels,bool expanded,bool heading=false)
        {
            tone=ToneSliders(y,w,tone);
            if(!expanded)return;
            float pos=y+113;if(heading)Label(R(2,y+92,w-30,20),L("色階","レベル補正"),text,11,true);
            if(Btn(R(w-25,pos-22,24,21),21,L("只重置色階，不變更色調","レベル補正だけをリセット"))){levels=default;GUI.changed=true;}
            var range=levels.Range;
            float mid=levels.Gamma;
            range.x=Range(pos,w,L("黑點","黒レベル"),range.x,0,Mathf.Max(.001f,range.y-.001f),labelWidth:50);pos+=23;
            mid=Range(pos,w,L("中間調","中間調"),mid,.1f,4,labelWidth:50);pos+=23;
            range.y=Range(pos,w,L("白點","白レベル"),range.y,Mathf.Min(.999f,range.x+.001f),1,labelWidth:50);pos+=23;
            range.z=Range(pos,w,L("輸出黑","出力黒"),range.z,0,1,labelWidth:50);pos+=23;
            range.w=Range(pos,w,L("輸出白","出力白"),range.w,0,1,labelWidth:50);
            levels=new PhotoLevels(range,mid);
        }

        void OpenSelectedGrade(Channel c)
        {
            // Opening Levels is a view action. Do not add a layer or reset focus,
            // adjustment parameters, render state, selection region or history.
            frameMode=0;collapseProperties=false;showLevelsInProperties=true;
            if(Event.current!=null){GUI.FocusControl(null);EditorGUIUtility.editingTextField=false;}
            scroll.y=focus!=null?46:showOriginalLayerTone?0:75;
            Repaint();
        }

        void AddCombinedGradeLayer(Group g,Channel c)
        {
            if(!c.input)return;
            if(IsPsdWorkspace(c)){AddPsdGradeLayer(g,c);return;}
            var oldFocus=focus;bool oldOriginal=showOriginalLayerTone;
            int oldFrame=frameMode;
            int current=oldFocus==null?-1:c.edits.IndexOf(oldFocus);
            int index=current<0?c.edits.Count:current+1;
            var e=new Edit{paint=false,title=L("色調校正＋色階","色調補正＋レベル補正")};
            bool attached=false;
            void Attach()
            {
                c.edits.Insert(Mathf.Clamp(index,0,c.edits.Count),e);
                focus=e;attached=true;showOriginalLayerTone=false;
                OpenSelectedGrade(c);
            }
            if(!RememberLayout(c,()=>{
                if(attached){
                    c.edits.Remove(e);attached=false;
                    focus=oldFocus!=null&&c.edits.Contains(oldFocus)?oldFocus:null;
                    frameMode=oldFrame;showOriginalLayerTone=oldOriginal;
                }else Attach();
                UpdateLayer(g,c);
            },discard:()=>{if(!attached)e.Clear();}))return;
            Attach();
            UpdateLayer(g,c);
        }

        static float PropertyPaneHeight(float height,bool layers)
        {
            if(!layers)return height;
            if(height<118)return Mathf.Max(22,height-52);
            return Mathf.Clamp(height*.62f,58,Mathf.Min(272,height-67));
        }

        void Panel(Group g,Channel c,Rect r){
            float w=r.width-16;
            if(r.height<52)return;
            float x=r.x+8,y=r.y;
            Box(R(x,y,w,26),field,5);
            bool showPsd=c.psd!=null&&!showPsdMainColor;
            int count=c.edits.Count+(showPsd?c.psd.Flatten(c.psd.roots).Count(a=>a!=null&&a.section!=3):0);
            Label(R(x+8,y,w-112,26),L("屬性","属性"),text,11,true);
            var toggle=R(x+w-108,y+3,104,20);
            string label=collapseProperties?L("展開屬性","属性を展開"):L("收合屬性","属性を折りたたむ");
            if(Pill(toggle,label)){collapseProperties=!collapseProperties;Repaint();}
            if(count>0&&w>=246)Label(R(toggle.x-55,y,50,26),count+L(" 層"," 層"),dim,10,false,TextAnchor.MiddleRight);
            y+=31;
            float h=r.height-31;
            if(collapseProperties){
                if(showPsd)Psd(g,c,R(x,y,w,h));else LayerList(g,c,R(x,y,w,h));
                return;
            }
            bool showLayers=h>=84;
            float propertyHeight=PropertyPaneHeight(h,showLayers);
            Properties(g,c,R(x,y,w,propertyHeight));
            if(showLayers){
                y+=propertyHeight+7;h-=propertyHeight+7;
                if(showPsd)Psd(g,c,R(x,y,w,h));else LayerList(g,c,R(x,y,w,h));
            }
        }
        PsdIndex.Row PsdLayerTarget(Channel c)
            => IsPsdWorkspace(c)&&!showPsdChannelGrade?c.psd.active:null;

        void ApplyPsdRasterGrade(Group g,Channel c,PsdIndex.Row row,Vector4 tone,PhotoLevels levels)
        {
            if(row==null||!row.gradeEditable||row.tone==tone&&row.layerLevels.Same(levels))return;
            RememberPsdAttributes(g,c,row,new PsdAttributes(row));
            row.tone=tone;row.layerLevels=levels;Changed(g,c);
        }

        void Properties(Group g,Channel c,Rect r){
            Box(r,card,7);
            float w=r.width-26;
            var e=focus;
            var prior=new LayerAttributes(c,e);var psdRow=PsdLayerTarget(c);
            bool canGrade=psdRow==null||psdRow.gradeEditable;
            var area=R(r.x+8,r.y+4,r.width-12,r.height-8);
            float textureSide=PropertyTextureSize(w);
            bool original=showOriginalLayerTone&&e==null;
            float content=psdRow!=null&&!canGrade?57:psdRow!=null||original?179:e!=null?240:textureSide+(c.number==0?167:219)+(!string.IsNullOrEmpty(c.psdNote)?42:0);
            if(canGrade&&showLevelsInProperties)content+=115;
            scroll=GUI.BeginScrollView(area,scroll,R(0,0,w,content));
            try{
                EditorGUI.BeginChangeCheck();
                float y=2;
                if(psdRow!=null){
                    if(Btn(R(0,y,21,21),16,L("回主色","メインカラーに戻る"))){
                        ShowChannelProperties(c);
                    }
                    Label(R(26,y,w-52,22),psdRow.name,text,12,true);
                    if(canGrade&&Btn(R(w-26,y,24,22),21,L("重置此圖層色調","このレイヤーの色調をリセット")))
                        ApplyPsdRasterGrade(g,c,psdRow,Channel.Neutral,psdRow.layerLevels);
                    y+=26;
                    float opacity=LayerOpacity(y,w,psdRow.opacity/255f);
                    ApplyPsdLayerOpacity(g,c,psdRow,Mathf.RoundToInt(opacity*255f));
                    y+=24;
                }else if(original){
                    if(Btn(R(0,y,21,21),16,L("回主色","メインカラーに戻る")))ShowChannelProperties(c);
                    Label(R(26,y,w-52,22),L("原始像素層","元のピクセルレイヤー"),text,12,true);
                    if(Btn(R(w-26,y,24,22),21,L("重置此圖層色調","このレイヤーの色調をリセット"))){c.baseTone=Channel.Neutral;GUI.changed=true;}
                    y+=26;
                    float opacity=LayerOpacity(y,w,c.BaseOpacity);
                    if(opacity!=c.BaseOpacity)c.baseTransparency=1f-opacity;
                    y+=24;
                }else if(e==null){
                    Label(R(1,y,56,22),L("主色 ","メイン ")+(c.number+1),text,12,true);
                    if(c.number>0)c.enabled=EditorGUI.Toggle(R(58,y+2,18,18),c.enabled);
                    var thumbnail=R(78,y+1,textureSide,textureSide);
                    Box(thumbnail,field,4);
                    if(c.input)EditorGUI.DrawTextureTransparent(thumbnail,c.input,ScaleMode.ScaleToFit);
                    else Icon(R(thumbnail.center.x-8,thumbnail.center.y-8,16,16),12,dim);
                    var select=R(thumbnail.xMax+7,y+1,Mathf.Min(65,w-thumbnail.xMax-8),20);
                    DrawTextureSelect(g,c,thumbnail,select,Event.current);
                    y+=textureSide+9;
                    if(!string.IsNullOrEmpty(c.psdNote)){GUI.Label(R(2,y,w-5,40),new GUIContent(L("PSD 無法完整合成，顯示 Unity 匯入圖。","PSDを完全に合成できないため、Unityの読み込み画像を表示しています。"),c.psdNote),EditorStyles.wordWrappedMiniLabel);y+=42;}
                    // Main 2/3 already store channel opacity in the tint alpha. Keep
                    // a single control for it and preserve it when the RGB picker edits.
                    float alpha=c.color.a;
                    c.color=EditorGUI.ColorField(R(1,y,w-39,19),new GUIContent(L("顏色","カラー")),c.color,true,c.number==0,true);
                    if(c.number>0)c.color.a=alpha;
                    if(Btn(R(w-28,y-3,25,24),21,L("重置色調","色調をリセット"))){c.tone=Channel.Neutral;GUI.changed=true;}
                    y+=24;
                    if(c.number>0){
                        float opacity=Range(y,w,L("整體不透明度","全体の不透明度"),alpha*100f,0,100,labelWidth:89);
                        if(opacity!=alpha*100f)c.color.a=opacity*.01f;
                        y+=24;
                        c.blend=EditorGUI.Popup(R(1,y,w-3,19),L("混合","合成"),c.blend,new[]{L("一般","通常"),L("加算","加算"),L("濾色","スクリーン"),L("相乘","乗算")});y+=24;
                    }
                }else{
                    if(Btn(R(0,y,21,21),16,L("回主色","メインカラーに戻る")))ShowChannelProperties(c);
                    e.title=EditorGUI.TextField(R(25,y+1,w-28,19),e.title);
                    y+=25;
                    e.amount=LayerOpacity(y,w,e.amount);y+=24;
                    if(e.paint){

                        if(Pill(R(0,y,w,23),L("編輯筆刷圖層","ブラシレイヤーを編集")))tool=4;y+=27;
                    }else if(!e.levels){e.tint=EditorGUI.ColorField(R(1,y,w-3,19),L("染色","着色"),e.tint);y+=24;}
                }
                if(canGrade){
                    Vector4 v=psdRow!=null?psdRow.tone:original?c.baseTone:e==null?c.tone:e.tone;
                    var levels=psdRow!=null?psdRow.layerLevels:original?c.baseLevels:e==null?c.levels:e.LevelsProfile;
                    showLevelsInProperties=EditorGUI.Foldout(R(0,y+94,w-28,19),showLevelsInProperties,L("色階","レベル補正"),true);
                    DrawCombinedGrade(y,w,ref v,ref levels,showLevelsInProperties);
                    if(psdRow!=null)ApplyPsdRasterGrade(g,c,psdRow,v,levels);
                    else if(original){c.baseTone=v;c.baseLevels=levels;}
                    else if(e==null){c.tone=v;c.levels=levels;}
                    else{e.tone=v;e.LevelsProfile=levels;}
                    y+=showLevelsInProperties?228:113;
                }
                if(e!=null&&Pill(R(0,y,w,20),L("重置此圖層色調","このレイヤーの色調をリセット"))){e.tone=Channel.Neutral;GUI.changed=true;}
                if(e!=null)y+=23;
                if(e!=null&&(e.mask>=0||e.region!=new Vector4(0,0,1,1))){
                    if(Pill(R(0,y,w,21),L("清除選區   ","選択を解除   ")+e.maskName)){
                        e.mask=-1;if(e.alpha)DestroyImmediate(e.alpha);e.maskName=null;
                        region=e.region=new Vector4(0,0,1,1);GUI.changed=true;
                    }
                }
                if(EditorGUI.EndChangeCheck()&&!prior.Same(c,e)){
                    SaveLayerAttributes(g,c,e,prior);
                    Run(()=>UpdateLayerAttributes(g,c,e,prior));
                }
            }finally{GUI.EndScrollView();}
        }

        void LayerList(Group g,Channel c,Rect r){
            Box(r,card,7);
            float w=r.width;
            Label(R(r.x+9,r.y,w-102,29),L("主色 ","メイン ")+(c.number+1)+L("   /   圖層","   /   レイヤー"),text,11,true);
            using(new EditorGUI.DisabledScope(!c.input)){
                if(Btn(R(r.xMax-90,r.y+1,26,26),8,L("新增色調校正＋色階圖層","色調補正＋レベル補正レイヤーを追加")))Run(()=>AddCombinedGradeLayer(g,c));
                if(Btn(R(r.xMax-62,r.y+1,26,26),4,L("新增繪製圖層","描画レイヤーを追加")))Run(()=>NewLayer(g,c,true));
                if(Btn(R(r.xMax-34,r.y+1,26,26),15,L("刪除目前圖層","選択中のレイヤーを削除"))&&focus!=null&&EditorUtility.DisplayDialog(L("刪除圖層","レイヤーを削除"),focus.title,L("刪除","削除"),L("取消","キャンセル"))){
                    Run(()=>DeleteMaterialLayer(g,c,focus));
                }
            }
            if(HandleLayerPngDrop(g,c,R(r.x+2,r.y+1,w-129,27)))return;
            float rw=w-18;
            var listRect=R(r.x+2,r.y+29,w-4,r.height-32);
            bool pngInside=listRect.Contains(Event.current.mousePosition);
            float rowsHeight=(c.edits.Count+1)*36;
            layerScroll=GUI.BeginScrollView(listRect,layerScroll,R(0,0,rw,rowsHeight+24));
            try{
                HandleLayerListBlank(c,Event.current,pngInside,rw,rowsHeight);
                for(int j=0;j<=c.edits.Count;j++){
                    int i=c.edits.Count-j-1;
                    var e=i<0?null:c.edits[i];float y=j*36;
                    var row=R(1,y,rw-1,34);
                    if(pngInside&&HandleLayerPngDrop(g,c,row,e,null,Event.current.mousePosition.y<row.center.y?-1:1))break;
                    bool picked=e!=null?e==focus:showOriginalLayerTone&&focus==null;
                    Box(row,picked?marked:row.Contains(Event.current.mousePosition)?hover:field,4);
                    if(e!=null){
                        if(Btn(R(2,y+4,25,25),e.enabled?9:10,L("切換可見性","表示を切り替え"))){SaveLayerAttributes(g,c,e,new LayerAttributes(c,e));e.enabled=!e.enabled;Run(()=>UpdateLayer(g,c));}
                        if(e.paint&&e.canvas)EditorGUI.DrawTextureTransparent(R(32,y+4,26,26),e.canvas);
                        else Icon(R(35,y+8,17,17),e.levels?7:8,dim);
                        if(i<c.edits.Count-1&&Btn(R(rw-50,y+4,23,25),19,L("上移","上へ"))){
                            Run(()=>ReorderLayer(g,c,e,c.edits[i+1],true));break;
                        }
                        if(i>0&&Btn(R(rw-25,y+4,23,25),20,L("下移","下へ"))){
                            Run(()=>ReorderLayer(g,c,e,c.edits[i-1],false));break;
                        }
                    }else{
                        Icon(R(7,y+8,16,16),9,dim);
                        if(c.input)EditorGUI.DrawTextureTransparent(R(32,y+4,26,26),c.input);
                    }
                    Label(R(64,y,rw-116,34),e==null?(c.input?c.input.name:L("從 Project 拖入圖片","Projectから画像をドロップ")):e.title,e==focus?text:dim);
                    var title=R(29,y,rw-81,34);
                    if(e!=null&&!e.replaceBase)EditorGUIUtility.AddCursorRect(title,MouseCursor.MoveArrow);
                    if(pngInside&&MaterialLayerEvent(g,c,e,row,row))break;
                }
            }finally{GUI.EndScrollView();}
            HandleLayerPngDrop(g,c,listRect);
        }
    }
}
