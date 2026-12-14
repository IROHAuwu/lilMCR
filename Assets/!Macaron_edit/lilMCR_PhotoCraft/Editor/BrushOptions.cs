using static Chromaloom.PhotoCraftText;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        [SerializeField] int brushBlend;
        bool brushEyedropper;
        [SerializeField] float brushOpacity=1f,eraserOpacity=1f,brushFlow=1f;
        [SerializeField] List<Color> savedSwatches=new List<Color>();
        readonly List<Color> recentSwatches=new List<Color>();
        static readonly Color[] brushSwatches={new Color32(25,25,29,255),new Color32(248,248,251,255),
            new Color32(242,105,126,255),new Color32(246,159,79,255),new Color32(244,216,116,255),
            new Color32(112,197,155,255),new Color32(116,160,242,255),new Color32(183,145,239,255)};

        // PhotoCraft v0.24.6 options_bar/paint.rs: tip picker, settings, Mode, Opacity, Flow.
        // These are the Unity editor equivalents for the supported raster tools.
        static float PaintBarHeight(float width)=>width>=470?62:width>=315?90:116;
        float CurrentBrushOpacity=>Mathf.Clamp01(tool==5?eraserOpacity:brushOpacity);

        void SetBrushColor(Color color)
        {
            brush=new Color(color.r,color.g,color.b,1);
            RememberSwatch(brush);
            Repaint();
        }

        void RememberSwatch(Color color)
        {
            Color32 key=color;
            if(recentSwatches.Count>0&&((Color32)recentSwatches[0]).Equals(key))return;
            recentSwatches.RemoveAll(x=>((Color32)x).Equals(key));
            recentSwatches.Insert(0,color);
            if(recentSwatches.Count>8)recentSwatches.RemoveAt(8);
        }

        float BrushPercent(Rect r,string name,float current)
        {
            Label(R(r.x,r.y,r.width-55,r.height),name,dim,10);
            var value=R(r.xMax-55,r.y+3,39,18);
            EditorGUI.BeginChangeCheck();
            int p=EditorGUI.DelayedIntField(value,Mathf.RoundToInt(current*100));
            if(EditorGUI.EndChangeCheck())current=Mathf.Clamp(p,0,100)*.01f;
            if(GUI.Button(R(r.xMax-16,r.y+3,16,18),new GUIContent("▾",name),EditorStyles.miniButton))
                PopupWindow.Show(r,new BrushSlider(name,current,v=>{
                    if(this){SetBrushPercent(name,v);Repaint();}
                }));
            return current;
        }

        void SetBrushPercent(string name,float value)
        {
            if(name==L("流量","流量"))brushFlow=value;
            else if(tool==5)eraserOpacity=value;
            else brushOpacity=value;
        }

        void BrushOptions(Rect r)
        {
            bool erase=tool==5,compact=r.width<470;
            float x=r.x+5,y=r.y+3;
            Label(R(x,y,25,24),erase?"E":"B",text,11,true,TextAnchor.MiddleCenter);x+=27;

            var settings=R(x,y,26,24);
            if(Btn(settings,8,L("筆刷設定","ブラシ設定")))PopupWindow.Show(settings,new BrushTipPicker(this));
            x+=30;
            Box(R(x,y+3,1,18),border);x+=7;
            Label(R(x,y,37,24),L("模式","モード"),dim,10);x+=37;
            if(erase)Label(R(x,y,65,24),L("筆刷","ブラシ"),text,10);
            else brushBlend=EditorGUI.Popup(R(x,y+3,74,18),brushBlend,new[]{L("正常","通常"),L("色彩增值","乗算"),L("濾色","スクリーン"),L("清除","消去")});
            x+=79;
            if(compact){x=r.x+8;y+=27;}
            float optionWidth=compact?Mathf.Min(110,(r.width-16)*.5f):100;
            float p=BrushPercent(R(x,y,optionWidth,24),L("不透明度","不透明度"),CurrentBrushOpacity);
            if(erase)eraserOpacity=p;else brushOpacity=p;
            x+=optionWidth+5;
            brushFlow=BrushPercent(R(x,y,optionWidth-11,24),L("流量","流量"),brushFlow);x+=optionWidth-6;
            if(r.width<315){x=r.x+8;y+=27;}
            DrawBrushColorTools(R(x,y,Mathf.Max(0,r.xMax-x-4),24),erase);
            var line=R(r.x+6,r.yMax-28,r.width-12,24);
            DrawTopTipSliders(line);
        }

        int brushPreviewControl;
        bool brushTipPreview;
        Texture2D brushPreviewMask;
        readonly Color32[] brushPreviewPixels=new Color32[80*80];
        Vector3 brushPreviewShape;

        static float BrushDiameterLimit(Channel c)=>
            2*Mathf.Max(128,c!=null&&c.input?c.input.height/4:128);

        void DrawTopTipSliders(Rect r)
        {
            var e=Event.current;
            bool down=e.rawType==EventType.MouseDown&&e.button==0&&r.Contains(e.mousePosition);
            float half=r.width*.5f;
            radius=.5f*BrushTipRange(R(r.x,r.y,half-5,r.height),L("大小","サイズ"),radius*2,2,BrushDiameterLimit(selected));
            softness=1-.01f*BrushTipRange(R(r.x+half,r.y,half,r.height),L("硬度","硬さ"),(1-softness)*100,0,100);
            if(down&&GUIUtility.hotControl!=0){
                brushPreviewControl=GUIUtility.hotControl;brushTipPreview=true;Repaint();
            }
            if(brushPreviewControl!=0&&(e.rawType==EventType.MouseUp||GUIUtility.hotControl!=brushPreviewControl))
                ClearTipPreview();
        }

        static float BrushTipRange(Rect r,string name,float value,float min,float max)
        {
            float label=Mathf.Min(48,r.width*.36f);
            Label(R(r.x,r.y,label,r.height),name,dim,10);
            float next=GUI.HorizontalSlider(R(r.x+label,r.y+6,r.width-label-42,16),value,min,max);
            EditorGUI.BeginChangeCheck();
            int number=EditorGUI.DelayedIntField(R(r.xMax-38,r.y+3,38,18),Mathf.RoundToInt(value));
            if(EditorGUI.EndChangeCheck())next=number;
            return Mathf.Clamp(Mathf.Round(next),min,max);
        }

        void ClearTipPreview()
        {
            if(brushTipPreview){brushTipPreview=false;brushPreviewControl=0;Repaint();}
        }

        static float PreviewTipAlpha(Vector3 profile,float distance)
        {
            if(distance>=profile.z)return 0;
            float x=Mathf.Max(0,distance-profile.x)/profile.y;
            float k=Mathf.Clamp01(1-x*x/64);
            k*=k;k*=k;k*=k;k*=k;k*=k;k*=k;
            return k;
        }

        void DrawBrushPreview(Rect view,float zoomScale)
        {
            if(!brushTipPreview||compare||Event.current.type!=EventType.Repaint)return;
            var shape=TipShape(radius,1-softness);
            const int n=80;
            if(!brushPreviewMask){
                brushPreviewMask=new Texture2D(n,n,TextureFormat.RGBA32,false,true){
                    hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
                brushPreviewShape=Vector3.zero;
            }
            if(brushPreviewShape!=shape){
                for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                    float dx=(2*(x+.5f)/n-1)*shape.z,dy=(2*(y+.5f)/n-1)*shape.z;
                    byte a=(byte)Mathf.RoundToInt(PreviewTipAlpha(shape,Mathf.Sqrt(dx*dx+dy*dy))*255);
                    brushPreviewPixels[y*n+x]=new Color32(255,255,255,a);
                }
                brushPreviewMask.SetPixels32(brushPreviewPixels);brushPreviewMask.Apply(false);
                brushPreviewShape=shape;
            }
            float pixels=Mathf.Max(.5f,shape.z*zoomScale);
            var center=view.center;
            Color prev=GUI.color;
            float previewAlpha=CurrentBrushOpacity*brushFlow;
            GUI.color=tool==5?new Color(1,1,1,previewAlpha):new Color(brush.r,brush.g,brush.b,previewAlpha);
            GUI.DrawTexture(R(center.x-pixels,center.y-pixels,2*pixels,2*pixels),brushPreviewMask);
            GUI.color=prev;
        }

        void DrawBrushColorTools(Rect r,bool erase)
        {
            if(r.width<79)return;
            float x=r.x;
            using(new EditorGUI.DisabledScope(erase)){
                var chip=R(x,r.y+3,23,18);
                DrawNativeBrushColor(chip);
                if(Btn(R(x+24,r.y,24,24),3,L("畫布取色  I","キャンバスから色を採取  I"),brushEyedropper))
                    ToggleBrushEyedropper();
                var palette=R(x+49,r.y+3,Mathf.Min(43,r.width-49),18);
                if(GUI.Button(palette,new GUIContent(L("色票","色見本")),EditorStyles.miniButton))
                    PopupWindow.Show(palette,new BrushPalette(this));
            }
        }

        void ToggleBrushEyedropper()
        {
            brushEyedropper=!brushEyedropper;
            Repaint();
        }

        bool TakeBrushSample(Vector2 uv)
        {
            if(!brushEyedropper||!display)return false;
            SetBrushColor(PickCanvasColor(display,uv));
            brushEyedropper=false;
            return true;
        }

        static void DrawTip(Vector2 center,float hardness)
        {
            for(int i=7;i>0;i--)
                Box(new Rect(center.x-i,center.y-i,i*2,i*2),
                    new Color(text.r,text.g,text.b,Mathf.Lerp(.13f,.94f,hardness)),i);
        }

        sealed class BrushSlider : PopupWindowContent
        {
            readonly string label;
            readonly System.Action<float> change;
            float value;
            internal BrushSlider(string label,float value,System.Action<float> change)
            {this.label=label;this.value=value;this.change=change;}
            public override Vector2 GetWindowSize()=>new Vector2(198,44);
            public override void OnGUI(Rect r)
            {
                GUI.Label(new Rect(8,1,182,17),label,EditorStyles.miniLabel);
                EditorGUI.BeginChangeCheck();
                value=Mathf.Round(EditorGUI.Slider(new Rect(8,19,182,18),value*100,0,100))*.01f;
                if(EditorGUI.EndChangeCheck())change(value);
            }
        }

        sealed class BrushTipPicker : PopupWindowContent
        {
            readonly PhotoCraft owner;

            internal BrushTipPicker(PhotoCraft owner){this.owner=owner;}
            public override Vector2 GetWindowSize()=>new Vector2(244,122);
            public override void OnClose(){if(owner)owner.ClearTipPreview();}
            public override void OnGUI(Rect r)
            {
                if(!owner){editorWindow.Close();return;}
                EditorGUI.BeginChangeCheck();
                var c=owner.selected;
                float max=BrushDiameterLimit(c);
                owner.radius=.5f*EditorGUI.IntSlider(new Rect(8,7,228,18),L("大小 (px)","サイズ (px)"),Mathf.RoundToInt(owner.radius*2),2,(int)max);
                owner.softness=1-EditorGUI.IntSlider(new Rect(8,31,228,18),L("硬度 (%)","硬さ (%)"),Mathf.RoundToInt((1-owner.softness)*100),0,100)*.01f;
                if(EditorGUI.EndChangeCheck()){
                    owner.brushTipPreview=GUIUtility.hotControl!=0;
                    owner.Repaint();
                }
                if(Event.current.rawType==EventType.MouseUp)owner.ClearTipPreview();

                Box(new Rect(8,61,228,1),border);
                for(int i=0;i<2;i++){
                    var row=new Rect(8+i*116,70,111,43);
                    if(GUI.Button(row,new GUIContent(i==0?L("柔圓","ソフト円"):L("硬圓","ハード円")),EditorStyles.miniButton)){
                        owner.softness=1-i;owner.Repaint();editorWindow.Close();return;
                    }
                    DrawTip(new Vector2(row.center.x,row.y+8),i);
                }
            }
        }

        // ColorField is Unity's native RGB/HSV/hex picker. Its intermediate
        // notifications update the brush swatch, not the recent-color list.
        static readonly System.Reflection.PropertyInfo NativePickerVisibility=
            typeof(EditorGUI).Assembly.GetType("UnityEditor.ColorPicker")?.GetProperty("visible");
        bool brushColorInFlight;
        Color nativeBrushStart;
        bool IsNativePickerOpen()=>NativePickerVisibility!=null&&NativePickerVisibility.GetValue(null,null) is bool visible&&visible;

        void DrawNativeBrushColor(Rect chip)
        {
            bool prior=GUI.changed;
            EditorGUI.BeginChangeCheck();
            var next=EditorGUI.ColorField(chip,GUIContent.none,brush,false,false,false);
            if(EditorGUI.EndChangeCheck()){
                if(IsNativePickerOpen())TrackNativeBrushColor(next);
                else{
                    FinishNativeBrushColor();
                    SetBrushColor(next);
                }
            }
            GUI.changed=prior;
        }

        void TrackNativeBrushColor(Color next)
        {
            if(!brushColorInFlight){
                nativeBrushStart=brush;brushColorInFlight=true;
                EditorApplication.update+=WaitForNativeBrushPicker;
            }
            brush=new Color(next.r,next.g,next.b,1);
            Repaint();
        }

        void WaitForNativeBrushPicker()
        {
            if(IsNativePickerOpen())return;
            FinishNativeBrushColor();
        }

        void FinishNativeBrushColor()
        {
            EditorApplication.update-=WaitForNativeBrushPicker;
            if(!brushColorInFlight)return;
            brushColorInFlight=false;
            // Unity's Escape restores the original value and sends one final
            // ColorPickerChanged before destroying the native window.
            if(!((Color32)brush).Equals((Color32)nativeBrushStart))RememberSwatch(brush);
            Repaint();
        }

        sealed class BrushPalette : PopupWindowContent
        {
            readonly PhotoCraft owner;
            internal BrushPalette(PhotoCraft owner){this.owner=owner;}
            public override Vector2 GetWindowSize()=>new Vector2(244,172);
            public override void OnGUI(Rect rect)
            {
                if(!owner){editorWindow.Close();return;}
                DrawRow(L("預設","プリセット"),brushSwatches,7,false);
                DrawRow(L("最近用色","最近使った色"),owner.recentSwatches,49,false);
                DrawRow(L("自訂色票","カスタム色見本"),owner.savedSwatches,91,true);
                using(new EditorGUI.DisabledScope(owner.savedSwatches.Count>=8))
                    if(GUI.Button(new Rect(8,141,228,22),L("加入目前顏色","現在の色を追加"))){
                        Color32 current=owner.brush;
                        if(!owner.savedSwatches.Exists(c=>((Color32)c).Equals(current)))owner.savedSwatches.Add(owner.brush);
                        editorWindow.Repaint();
                    }
            }

            void DrawRow(string title,IList<Color> items,float y,bool custom)
            {
                EditorGUI.LabelField(new Rect(8,y,224,16),title,EditorStyles.miniLabel);
                for(int i=0;i<8;i++){
                    var r=new Rect(8+i*29,y+17,24,20);
                    if(i>=items.Count){EditorGUI.DrawRect(r,field);continue;}
                    Color col=items[i];
                    EditorGUI.DrawRect(r,col);
                    if(GUI.Button(r,new GUIContent("", "#"+ColorUtility.ToHtmlStringRGB(col)),GUIStyle.none)){
                        owner.SetBrushColor(col);editorWindow.Close();return;
                    }
                    if(custom&&Event.current.type==EventType.ContextClick&&r.Contains(Event.current.mousePosition)){
                        int index=i;
                        var menu=new GenericMenu();
                        menu.AddItem(new GUIContent(L("用目前顏色覆寫","現在の色で上書き")),false,()=>{
                            if(owner&&index<owner.savedSwatches.Count)owner.savedSwatches[index]=owner.brush;
                        });
                        menu.AddItem(new GUIContent(L("移除色票","色見本を削除")),false,()=>{
                            if(owner&&index<owner.savedSwatches.Count)owner.savedSwatches.RemoveAt(index);
                        });
                        menu.ShowAsContext();Event.current.Use();
                    }
                }
            }
        }
    }
}
