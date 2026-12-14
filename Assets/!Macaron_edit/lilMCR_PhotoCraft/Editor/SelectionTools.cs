using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Chromaloom.PhotoCraftText;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        // Tool grouping follows PhotoCraft v0.24.6 panels/tool_commands.rs;
        // selection geometry is a Unity-native implementation.
        enum SelectionKind { Rectangle, Ellipse, Row, Column, Lasso, Polygon, Brush, Wand }
        enum SelectionOp { Replace, Add, Subtract, Intersect }
        const int MaxSelectionPoints=1024,MaxSelectionTerms=16,SelectionTexelBudget=16*1024*1024,WandTexelBudget=4*1024*1024;
        static readonly Vector4 FullSelection=new Vector4(0,0,1,1);
        sealed class SelectionTerm
        {
            internal readonly SelectionKind kind;
            internal readonly SelectionOp op;
            internal readonly Vector4 bounds;
            internal readonly Vector2[] points;
            internal readonly Vector2 radius;
            internal readonly uint[] bits;
            internal readonly int width,height;
            internal SelectionTerm(SelectionKind kind,SelectionOp op,Vector4 bounds,Vector2[] points=null,
                Vector2 radius=default,uint[] bits=null,int width=0,int height=0)
            {this.kind=kind;this.op=op;this.bounds=bounds;this.points=points;this.radius=radius;this.bits=bits;this.width=width;this.height=height;}
            internal SelectionTerm AsReplacement()=>new SelectionTerm(kind,SelectionOp.Replace,bounds,points,radius,bits,width,height);
        }
        [SerializeField] SelectionKind selectionKind;
        [SerializeField] SelectionOp selectionOp;
        [SerializeField] int wandTolerance=32,selectionBrushRadius=24;
        SelectionTerm[] selectionTerms;
        SelectionTerm[] cachedSelection;
        Texture2D selectionTexture;
        RectInt selectionTextureBox;
        int selectionWidth,selectionHeight;
        Material selectionOverlay;
        readonly List<Vector2> selectionTrack=new List<Vector2>();
        SelectionOp gestureSelectionOp;
        Vector2 selectionStart,selectionEnd;
        int selectionControl;

        static string SelectionLabel(SelectionKind kind)
        {
            switch(kind){
                case SelectionKind.Ellipse: return L("橢圓選區","楕円形選択");
                case SelectionKind.Row: return L("單列選區","一行選択");
                case SelectionKind.Column: return L("單欄選區","一列選択");
                case SelectionKind.Lasso: return L("自由套索","なげなわ");
                case SelectionKind.Polygon: return L("多邊形套索","多角形なげなわ");
                case SelectionKind.Brush: return L("選區筆刷","選択ブラシ");
                case SelectionKind.Wand: return L("魔術棒","自動選択");
                default:return L("矩形選區","長方形選択");
            }
        }

        void DrawSelectionOptions(Rect r)
        {
            bool numeric=selectionKind==SelectionKind.Brush||selectionKind==SelectionKind.Wand;
            float w=Mathf.Min(156,(r.width-(numeric?84:14))*.5f);
            var kinds=new string[8];
            for(int i=0;i<kinds.Length;i++)kinds[i]=SelectionLabel((SelectionKind)i);
            var next=(SelectionKind)EditorGUI.Popup(R(r.x+5,r.y+5,w,19),(int)selectionKind,kinds);
            if(next!=selectionKind){CancelSelectionGesture();selectionKind=next;}
            selectionOp=(SelectionOp)EditorGUI.Popup(R(r.x+w+10,r.y+5,w,19),(int)selectionOp,
                new[]{L("新選區","新規選択"),L("加入  Shift","追加  Shift"),L("減去  Alt","削除  Alt"),L("交集  Shift+Alt","共通  Shift+Alt")});
            if(numeric){
                var entry=R(r.xMax-67,r.y+5,63,19);
                if(selectionKind==SelectionKind.Brush)
                    selectionBrushRadius=Mathf.Clamp(EditorGUI.DelayedIntField(entry,selectionBrushRadius),1,512);
                else if(selectionKind==SelectionKind.Wand)
                    wandTolerance=Mathf.Clamp(EditorGUI.DelayedIntField(entry,wandTolerance),0,255);
                EditorGUI.LabelField(R(r.xMax-67,r.y-5,66,13),
                    selectionKind==SelectionKind.Brush?L("半徑 px","半径 px"):L("容差","許容値"),EditorStyles.miniLabel);
            }else Label(R(r.x+w*2+13,r.y,r.width-w*2-18,30),
                selectionKind==SelectionKind.Polygon?L("雙擊或 Enter 結束","ダブルクリックまたはEnterで確定"):"",dim,10);
        }

        void SelectionShortcut(bool lasso,bool cycle)
        {
            CancelSelectionGesture();
            if(lasso)selectionKind=cycle&&selectionKind==SelectionKind.Lasso?SelectionKind.Polygon:SelectionKind.Lasso;
            else selectionKind=cycle&&(int)selectionKind<4?
                (SelectionKind)(((int)selectionKind+1)%4):SelectionKind.Rectangle;
            Repaint();
        }

        void SelectMagicWand()
        {
            CancelSelectionGesture();selectionKind=SelectionKind.Wand;Repaint();
        }

        void CancelSelectionGesture()
        {
            if(selectionControl!=0&&GUIUtility.hotControl==selectionControl)GUIUtility.hotControl=0;
            selectionControl=0;selectionTrack.Clear();
        }

        void ReleaseSelectionTexture()
        {
            if(selectionTexture)DestroyImmediate(selectionTexture);
            selectionTexture=null;cachedSelection=null;
        }

        void ResetSelectionShape()
        {
            CancelSelectionGesture();
            selectionTerms=null;region=FullSelection;ReleaseLiquify();ReleaseSelectionTexture();
        }

        void DisposeSelection()
        {
            ResetSelectionShape();
            if(selectionOverlay)DestroyImmediate(selectionOverlay);
            selectionOverlay=null;
        }

        static long SelectionStateBytes(SelectionTerm[] terms)
        {
            if(terms==null)return 0;
            long bytes=0;
            foreach(var t in terms)bytes+=64+8L*(t.points?.LongLength??0)+4L*(t.bits?.LongLength??0);
            return bytes;
        }

        Action TakeSelectionSessionState()
        {
            var savedTerms=selectionTerms;
            var savedBounds=region;
            return ()=>{
                CancelSelectionGesture();
                var currentTerms=selectionTerms;var currentRegion=region;
                selectionTerms=savedTerms;region=savedBounds;
                savedTerms=currentTerms;savedBounds=currentRegion;ReleaseLiquify();
                ReleaseSelectionTexture();Repaint();
            };
        }

        void ClearSelectionWithUndo(Channel c)
        {
            if(selectionTerms==null&&region==FullSelection)return;
            var restore=TakeSelectionSessionState();
            long bytes=SelectionStateBytes(selectionTerms);
            ResetSelectionShape();
            RememberLayout(c,restore,bytes);Repaint();
        }

        static Vector4 SelectionBounds(Vector2 a,Vector2 b)
            => new Vector4(Mathf.Min(a.x,b.x),Mathf.Min(a.y,b.y),Mathf.Max(a.x,b.x),Mathf.Max(a.y,b.y));

        static Vector4 CombineBounds(Vector4 lhs,Vector4 rhs,SelectionOp op)
        {
            if(op==SelectionOp.Add)return new Vector4(Mathf.Min(lhs.x,rhs.x),Mathf.Min(lhs.y,rhs.y),Mathf.Max(lhs.z,rhs.z),Mathf.Max(lhs.w,rhs.w));
            if(op==SelectionOp.Subtract)return lhs;
            if(op==SelectionOp.Intersect)
            {
                float x=Mathf.Max(lhs.x,rhs.x),y=Mathf.Max(lhs.y,rhs.y);
                return new Vector4(x,y,Mathf.Max(x,Mathf.Min(lhs.z,rhs.z)),Mathf.Max(y,Mathf.Min(lhs.w,rhs.w)));
            }
            return rhs;
        }

        static bool RectangleOnly(SelectionKind k)=>k==SelectionKind.Rectangle;
        static bool ComplexSelection(SelectionTerm[] terms)=>terms!=null&&terms.Length!=0&&(terms.Length!=1||!RectangleOnly(terms[0].kind));

        void CommitSelection(Group g,Channel c,SelectionTerm term)
        {
            var restore=TakeSelectionSessionState();
            var old=selectionTerms;
            if(old==null&&region!=FullSelection)old=new[]{new SelectionTerm(SelectionKind.Rectangle,SelectionOp.Replace,region)};
            if(old==null&&term.op==SelectionOp.Subtract)return;
            bool replace=term.op==SelectionOp.Replace||old==null;
            int len=replace?1:old.Length+1;
            if(len>MaxSelectionTerms){message=L("選區已達 16 個組合；請重新建立選區。","選択範囲が16個の組み合わせに達しました。新しい選択範囲を作成してください。");return;}
            var next=new SelectionTerm[len];
            if(!replace)Array.Copy(old,next,old.Length);
            next[len-1]=replace?term.AsReplacement():term;
            Vector4 nextBounds=replace?term.bounds:CombineBounds(region,term.bounds,term.op);
            var d=IsPsdWorkspace(c)?c.psd:null;
            var box=PixelRegion(nextBounds,d!=null?d.width:c.input.width,d!=null?d.height:c.input.height);
            if(box.width<=0||box.height<=0){
                ClearSelectionWithUndo(c);return;
            }
            if(ComplexSelection(next)&&(long)box.width*box.height>SelectionTexelBudget)
            {
                message=L("不規則選區超過 1,677 萬像素；請縮小範圍。","不規則な選択範囲が1,677万ピクセルを超えています。範囲を縮めてください。");return;
            }
            selectionTerms=next;region=nextBounds;ReleaseLiquify();ReleaseSelectionTexture();
            var adjust=focus!=null&&!focus.paint&&c.edits.Contains(focus)&&!IsPsdWorkspace(c)&&!ComplexSelection(next)?focus:null;
            var editRegion=adjust!=null?adjust.region:FullSelection;
            if(adjust!=null){adjust.region=region;UpdateLayer(g,c);}
            RememberLayout(c,()=>{
                restore();
                if(adjust!=null&&c.edits.Contains(adjust)){
                    var swap=adjust.region;adjust.region=editRegion;editRegion=swap;UpdateLayer(g,c);
                }
            },Math.Max(SelectionStateBytes(old),SelectionStateBytes(next)));
            Repaint();
        }

        void CompleteSelectionGesture(Group g,Channel c)
        {
            var bounds=SelectionBounds(selectionStart,selectionEnd);
            Vector2[] points=null;
            if(selectionKind==SelectionKind.Polygon||selectionKind==SelectionKind.Lasso||selectionKind==SelectionKind.Brush){
                if(selectionTrack.Count<(selectionKind==SelectionKind.Brush?1:3)){CancelSelectionGesture();return;}
                points=selectionTrack.ToArray();
                bounds=new Vector4(points[0].x,points[0].y,points[0].x,points[0].y);
                for(int i=1;i<points.Length;i++)bounds=CombineBounds(bounds,SelectionBounds(points[i],points[i]),SelectionOp.Add);
            }
            var d=IsPsdWorkspace(c)?c.psd:null;
            int w=d!=null?d.width:c.input.width,h=d!=null?d.height:c.input.height;
            Vector2 brushShape=Vector2.zero;
            if(selectionKind==SelectionKind.Brush){
                brushShape=new Vector2(selectionBrushRadius/(float)w,selectionBrushRadius/(float)h);
                bounds=new Vector4(Mathf.Clamp01(bounds.x-brushShape.x),Mathf.Clamp01(bounds.y-brushShape.y),
                    Mathf.Clamp01(bounds.z+brushShape.x),Mathf.Clamp01(bounds.w+brushShape.y));
            }
            if(selectionKind==SelectionKind.Row){
                int y=SamplePixel(selectionEnd,w,h).y;bounds=new Vector4(0,y/(float)h,1,(y+1)/(float)h);
            }
            if(selectionKind==SelectionKind.Column){
                int x=SamplePixel(selectionEnd,w,h).x;bounds=new Vector4(x/(float)w,0,(x+1)/(float)w,1);
            }
            CancelSelectionGesture();
            if(bounds.z<=bounds.x||bounds.w<=bounds.y){
                if(gestureSelectionOp==SelectionOp.Replace)ClearSelectionWithUndo(c);
                return;
            }
            CommitSelection(g,c,new SelectionTerm(selectionKind,gestureSelectionOp,bounds,points,brushShape));
        }

        static SelectionOp SelectionModifiers(Event ev,SelectionOp fallback)
            => ev.shift&&ev.alt?SelectionOp.Intersect:ev.shift?SelectionOp.Add:ev.alt?SelectionOp.Subtract:fallback;

        void AddSelectionPoint(Vector2 p)
        {
            if(selectionTrack.Count>=MaxSelectionPoints)return;
            if(selectionTrack.Count==0||(p-selectionTrack[selectionTrack.Count-1]).sqrMagnitude>1e-8f)selectionTrack.Add(p);
        }

        bool SelectionCanvasEvent(Group g,Channel c,Rect rect,Vector2 mp,bool inside,int id,Event ev)
        {
            if(tool!=2||brushEyedropper||spacePan){if(selectionControl!=0||selectionTrack.Count!=0)CancelSelectionGesture();return false;}
            if(selectionControl!=0&&(ev.rawType==EventType.MouseUp||GUIUtility.hotControl!=selectionControl)){
                selectionEnd=Pointer(rect,mp);
                if(selectionKind==SelectionKind.Lasso||selectionKind==SelectionKind.Brush)AddSelectionPoint(selectionEnd);
                CompleteSelectionGesture(g,c);if(ev.type!=EventType.Used)ev.Use();return true;
            }
            if(ev.type==EventType.KeyDown&&ev.keyCode==KeyCode.Escape&&(selectionControl!=0||selectionTrack.Count!=0)){
                CancelSelectionGesture();ev.Use();Repaint();return true;
            }
            if(selectionKind==SelectionKind.Polygon&&selectionTrack.Count!=0&&ev.type==EventType.KeyDown&&
                (ev.keyCode==KeyCode.Return||ev.keyCode==KeyCode.KeypadEnter)){
                CompleteSelectionGesture(g,c);ev.Use();return true;
            }
            if(ev.type==EventType.MouseDown&&ev.button==0&&inside&&rect.Contains(mp)){
                GUI.FocusControl(null);EditorGUIUtility.editingTextField=false;
                var uv=Pointer(rect,mp);
                if(selectionKind==SelectionKind.Wand){
                    var operation=SelectionModifiers(ev,selectionOp);
                    Run(()=>CommitMagicWand(g,c,uv,operation));
                }else if(selectionKind==SelectionKind.Polygon){
                    if(selectionTrack.Count==0)gestureSelectionOp=SelectionModifiers(ev,selectionOp);
                    AddSelectionPoint(uv);selectionEnd=uv;
                    if(ev.clickCount>1)CompleteSelectionGesture(g,c);
                }else{
                    selectionTrack.Clear();selectionStart=selectionEnd=uv;
                    gestureSelectionOp=SelectionModifiers(ev,selectionOp);
                    if(selectionKind==SelectionKind.Lasso||selectionKind==SelectionKind.Brush)AddSelectionPoint(uv);
                    selectionControl=id;GUIUtility.hotControl=id;
                }
                ev.Use();Repaint();return true;
            }
            if(ev.type==EventType.MouseDrag&&selectionControl!=0&&GUIUtility.hotControl==selectionControl){
                selectionEnd=Pointer(rect,mp);
                if(selectionKind==SelectionKind.Lasso||selectionKind==SelectionKind.Brush)AddSelectionPoint(selectionEnd);
                ev.Use();Repaint();return true;
            }
            if(ev.type==EventType.MouseMove&&selectionKind==SelectionKind.Polygon&&selectionTrack.Count>0){selectionEnd=Pointer(rect,mp);Repaint();}
            return false;
        }

        static Vector2 SelectionGuiPoint(Rect image,Vector2 uv)=>new Vector2(image.x+uv.x*image.width,image.y+(1-uv.y)*image.height);

        // The solid cyan layer frame in LayerOutline is a visual guide only.
        // Black and white dashes represent the actual document-space selection.
        static void DrawSelectionMarquee(Rect bounds)
        {
            if(Event.current.type!=EventType.Repaint||bounds.width<=0||bounds.height<=0)return;
            Vector3 a=new Vector3(bounds.xMin,bounds.yMin),b=new Vector3(bounds.xMax,bounds.yMin);
            Vector3 c=new Vector3(bounds.xMax,bounds.yMax),d=new Vector3(bounds.xMin,bounds.yMax);
            Handles.BeginGUI();
            var prior=Handles.color;
            try{
                Handles.color=Color.black;Handles.DrawPolyLine(a,b,c,d,a);
                Handles.color=Color.white;
                Handles.DrawDottedLine(a,b,4);Handles.DrawDottedLine(b,c,4);
                Handles.DrawDottedLine(c,d,4);Handles.DrawDottedLine(d,a,4);
            }finally{Handles.color=prior;Handles.EndGUI();}
        }

        void DrawSelectionDraft(Rect image)
        {
            if(Event.current.type!=EventType.Repaint||tool!=2||
                selectionControl==0&&selectionTrack.Count==0)return;
            Handles.BeginGUI();
            var previous=Handles.color;
            try{
                Handles.color=Color.white;
                if(selectionTrack.Count>0){
                    for(int j=1;j<selectionTrack.Count;j++)
                        Handles.DrawDottedLine(SelectionGuiPoint(image,selectionTrack[j-1]),SelectionGuiPoint(image,selectionTrack[j]),4);
                    var last=SelectionGuiPoint(image,selectionEnd);
                    Handles.DrawDottedLine(SelectionGuiPoint(image,selectionTrack[selectionTrack.Count-1]),last,4);
                    if(selectionKind==SelectionKind.Brush&&selected!=null&&selected.input){
                        var d=IsPsdWorkspace(selected)?selected.psd:null;
                        Handles.DrawWireDisc(last,Vector3.forward,selectionBrushRadius*image.width/(d!=null?d.width:selected.input.width));
                    }
                    return;
                }
                var a=SelectionGuiPoint(image,selectionStart);
                var b=SelectionGuiPoint(image,selectionEnd);
                if(selectionKind==SelectionKind.Row){Handles.DrawLine(new Vector2(image.x,b.y),new Vector2(image.xMax,b.y));return;}
                if(selectionKind==SelectionKind.Column){Handles.DrawLine(new Vector2(b.x,image.y),new Vector2(b.x,image.yMax));return;}
                if(selectionKind==SelectionKind.Ellipse){
                    var m=(a+b)*.5f;var rad=(b-a)*.5f;
                    Vector2 last=m+new Vector2(rad.x,0);
                    for(int j=1;j<=48;j++){
                        float angle=j*2*Mathf.PI/48;
                        Vector2 next=m+new Vector2(Mathf.Cos(angle)*rad.x,Mathf.Sin(angle)*rad.y);
                        if((j&1)==0)Handles.DrawLine(last,next);last=next;
                    }
                }else{
                    var c=new Vector2(a.x,b.y);var d=new Vector2(b.x,a.y);
                    Handles.DrawDottedLine(a,c,4);Handles.DrawDottedLine(c,b,4);Handles.DrawDottedLine(b,d,4);Handles.DrawDottedLine(d,a,4);
                }
            }finally{Handles.color=previous;Handles.EndGUI();}
        }

        static bool WandMatch(Color32 color,Color32 seed,int tolerance)
        {
            if(Math.Abs(color.a-seed.a)>tolerance)return false;
            if(seed.a==0)return color.a<=tolerance;
            return Mathf.Max(Math.Abs(color.r-seed.r),Mathf.Max(Math.Abs(color.g-seed.g),Math.Abs(color.b-seed.b)))<=tolerance;
        }

        static bool WandContains(uint[] bits,int index)=>(bits[index>>5]&(1u<<(index&31)))!=0;

        static SelectionTerm FloodWand(Unity.Collections.NativeArray<Color32> source,int w,int h,Vector2Int seed,
            int tolerance,SelectionOp operation)
        {
            if(w<=0||h<=0||source.Length<w*h||(long)w*h>WandTexelBudget)
                throw new ArgumentOutOfRangeException(nameof(source));
            var bits=new uint[(w*h+31)/32];
            var color=source[seed.y*w+seed.x];
            var stack=new Stack<int>();
            stack.Push(seed.y*w+seed.x);
            int xmin=seed.x,xmax=seed.x,ymin=seed.y,ymax=seed.y;
            bool Accept(int i)=>!WandContains(bits,i)&&WandMatch(source[i],color,tolerance);
            while(stack.Count>0){
                int at=stack.Pop(),y=at/w,x=at-y*w;
                if(!Accept(at))continue;
                int lx=x,rx=x;
                while(lx>0&&Accept(y*w+lx-1))lx--;
                while(rx+1<w&&Accept(y*w+rx+1))rx++;
                xmin=Math.Min(xmin,lx);xmax=Math.Max(xmax,rx);ymin=Math.Min(ymin,y);ymax=Math.Max(ymax,y);
                bool above=false,below=false;
                for(int t=lx;t<=rx;t++){
                    int i=y*w+t;
                    bits[i>>5]|=1u<<(i&31);
                    bool a=y>0&&Accept(i-w),b=y+1<h&&Accept(i+w);
                    if(a&&!above)stack.Push(i-w);
                    if(b&&!below)stack.Push(i+w);
                    above=a;below=b;
                }
            }
            var box=new RectInt(xmin,ymin,xmax-xmin+1,ymax-ymin+1);
            if(box.width!=w||box.height!=h){
                var crop=new uint[(box.width*box.height+31)/32];
                for(int y=0;y<box.height;y++)
                    for(int x=0;x<box.width;x++)
                        if(WandContains(bits,(y+box.y)*w+x+box.x)){
                            int index=y*box.width+x;crop[index>>5]|=1u<<(index&31);
                        }
                bits=crop;
            }
            return new SelectionTerm(SelectionKind.Wand,operation,
                new Vector4(xmin/(float)w,ymin/(float)h,(xmax+1)/(float)w,(ymax+1)/(float)h),null,default,bits,box.width,box.height);
        }

        void CommitMagicWand(Group g,Channel c,Vector2 uv,SelectionOp operation)
        {
            Texture source=display?(Texture)display:c.Output;
            if(!source)return;
            var d=IsPsdWorkspace(c)?c.psd:null;
            int w=d!=null?d.width:c.input.width,h=d!=null?d.height:c.input.height;
            if((long)w*h>WandTexelBudget){
                message=L("魔術棒支援最多 419 萬像素；較大貼圖請用套索。","自動選択は419万ピクセルまでです。大きな画像ではなげなわを使ってください。");
                Repaint();return;
            }
            RenderTexture tmp=null;
            Texture2D pixels=null;
            var old=RenderTexture.active;bool gamma=GL.sRGBWrite;
            try{
                if(source.width!=w||source.height!=h){
                    tmp=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                    GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                    Graphics.Blit(source,tmp);source=tmp;
                }
                pixels=ReadClipboard(source,new RectInt(0,0,w,h),true);
                var result=FloodWand(pixels.GetRawTextureData<Color32>(),w,h,SamplePixel(uv,w,h),wandTolerance,operation);
                CommitSelection(g,c,result);
            }finally{
                if(pixels)DestroyImmediate(pixels);
                if(tmp)RenderTexture.ReleaseTemporary(tmp);
                GL.sRGBWrite=gamma;RenderTexture.active=old;
            }
        }

        static void AddCircleSpan(Vector2 p,Vector2 radius,float y,List<Vector2> spans)
        {
            float dy=(y-p.y)/radius.y;
            if(Mathf.Abs(dy)>=1)return;
            float r=radius.x*Mathf.Sqrt(1-dy*dy);
            spans.Add(new Vector2(p.x-r,p.x+r));
        }

        static void CapsuleSpans(Vector2 a,Vector2 b,Vector2 radius,float y,List<Vector2> spans)
        {
            if(y<Mathf.Min(a.y,b.y)-radius.y||y>=Mathf.Max(a.y,b.y)+radius.y)return;
            AddCircleSpan(b,radius,y,spans);
            var d=new Vector2((b.x-a.x)/radius.x,(b.y-a.y)/radius.y);
            if(d.sqrMagnitude<1e-10f)return;
            d=new Vector2(-d.y,d.x).normalized;
            var n=Vector2.Scale(d,radius);
            Vector2 v0=a+n,v1=b+n,v2=b-n,v3=a-n;
            float low=float.PositiveInfinity,high=float.NegativeInfinity;
            void Edge(Vector2 p,Vector2 q){
                if(!((p.y<=y&&y<q.y)||(q.y<=y&&y<p.y)))return;
                float x=p.x+(y-p.y)*(q.x-p.x)/(q.y-p.y);
                low=Mathf.Min(low,x);high=Mathf.Max(high,x);
            }
            Edge(v0,v1);Edge(v1,v2);Edge(v2,v3);Edge(v3,v0);
            if(low<high)spans.Add(new Vector2(low,high));
        }

        static void SelectionSpans(SelectionTerm t,float y,List<float> edges,List<Vector2> spans)
        {
            edges.Clear();
            if(y<t.bounds.y||y>=t.bounds.w)return;
            if(t.kind==SelectionKind.Wand){
                float uvY=(y-t.bounds.y)/(t.bounds.w-t.bounds.y);
                int py=Mathf.Clamp(Mathf.FloorToInt(uvY*t.height),0,t.height-1);
                int row=py*t.width;
                float x0=t.bounds.x,dx=(t.bounds.z-t.bounds.x)/t.width;
                bool live=false;
                for(int x=0;x<t.width;x++){
                    bool on=WandContains(t.bits,row+x);
                    if(on!=live){edges.Add(x0+x*dx);live=on;}
                }
                if(live)edges.Add(t.bounds.z);
            }else if(t.kind==SelectionKind.Brush){
                spans.Clear();
                AddCircleSpan(t.points[0],t.radius,y,spans);
                for(int i=1;i<t.points.Length;i++)CapsuleSpans(t.points[i-1],t.points[i],t.radius,y,spans);
                spans.Sort((a,b)=>a.x.CompareTo(b.x));
                if(spans.Count>0){
                    var current=spans[0];
                    for(int i=1;i<spans.Count;i++){
                        var next=spans[i];
                        if(next.x<=current.y){current.y=Mathf.Max(current.y,next.y);continue;}
                        edges.Add(current.x);edges.Add(current.y);current=next;
                    }
                    edges.Add(current.x);edges.Add(current.y);
                }
            }else if(t.kind==SelectionKind.Ellipse){
                float rx=(t.bounds.z-t.bounds.x)*.5f,ry=(t.bounds.w-t.bounds.y)*.5f;
                float cy=t.bounds.y+ry,cx=t.bounds.x+rx;
                float dy=(y-cy)/ry;
                float r=rx*Mathf.Sqrt(Mathf.Max(0,1-dy*dy));
                edges.Add(cx-r);edges.Add(cx+r);
            }else if(t.points!=null){
                var a=t.points[t.points.Length-1];
                foreach(var b in t.points){
                    if((a.y<=y&&y<b.y)||(b.y<=y&&y<a.y))
                        edges.Add(a.x+(y-a.y)*(b.x-a.x)/(b.y-a.y));
                    a=b;
                }
                edges.Sort();
            }else{
                edges.Add(t.bounds.x);edges.Add(t.bounds.z);
            }
        }

        static byte[] RasterSelection(SelectionTerm[] terms,RectInt bounds,int w,int h)
        {
            var output=new byte[checked(bounds.width*bounds.height)];
            var edges=new List<float>(24);
            var spans=new List<Vector2>(24);
            for(int y=0;y<bounds.height;y++){
                float center=(bounds.y+y+.5f)/h;
                int rowOffset=y*bounds.width;
                foreach(var term in terms){
                    SelectionSpans(term,center,edges,spans);
                    if(term.op==SelectionOp.Replace)Array.Clear(output,rowOffset,bounds.width);
                    int preceding=0;
                    for(int j=1;j<edges.Count;j+=2){
                        int x0=Mathf.Clamp(Mathf.CeilToInt(edges[j-1]*w-.5f)-bounds.x,preceding,bounds.width);
                        int x1=Mathf.Clamp(Mathf.CeilToInt(edges[j]*w-.5f)-bounds.x,x0,bounds.width);
                        if(term.op==SelectionOp.Intersect)Array.Clear(output,rowOffset+preceding,x0-preceding);
                        else if(term.op==SelectionOp.Subtract)Array.Clear(output,rowOffset+x0,x1-x0);
                        else for(int x=x0;x<x1;x++)output[rowOffset+x]=255;
                        preceding=x1;
                    }
                    if(term.op==SelectionOp.Intersect)Array.Clear(output,rowOffset+preceding,bounds.width-preceding);
                }
            }
            return output;
        }

        PsdIndex.UserMask MakePsdShapeMask(PsdIndex d,PsdIndex.Row row,PsdIndex.MaskEdit op)
        {
            bool comp=ComplexSelection(selectionTerms);
            bool useShape=op==PsdIndex.MaskEdit.FromSelection||op==PsdIndex.MaskEdit.Reveal||op==PsdIndex.MaskEdit.Hide;
            if(!comp||!useShape)return d.MakeMaskEdit(row,op,region);
            var box=PixelRegion(region,d.width,d.height);
            if((long)box.width*box.height>SelectionTexelBudget)
                throw new InvalidOperationException("Photo Craft selection texture exceeds the mask budget.");
            var pixels=RasterSelection(selectionTerms,box,d.width,d.height);
            return d.MakeMaskEdit(row,op,region,box,pixels);
        }

        Texture2D SelectionTexture(int w,int h)
        {
            if(!ComplexSelection(selectionTerms))return null;
            if(cachedSelection==selectionTerms&&selectionWidth==w&&selectionHeight==h)return selectionTexture;
            ReleaseSelectionTexture();
            var box=PixelRegion(region,w,h);
            cachedSelection=selectionTerms;selectionWidth=w;selectionHeight=h;selectionTextureBox=box;
            if(box.width==0||box.height==0)return null;
            bool tooLarge=(long)box.width*box.height>SelectionTexelBudget;
            if(tooLarge)message=L("此檢視的選區太大；請縮小選區後再編輯。","この表示では選択範囲が広すぎるため、選択範囲を縮めてください。");
            var pixels=tooLarge?new byte[1]:RasterSelection(selectionTerms,box,w,h);
            selectionTexture=new Texture2D(tooLarge?1:box.width,tooLarge?1:box.height,TextureFormat.R8,false,true){
                hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point};
            selectionTexture.LoadRawTextureData(pixels);selectionTexture.Apply(false,true);
            return selectionTexture;
        }

        bool DrawComplexSelection(Channel c,Rect image)
        {
            if(!ComplexSelection(selectionTerms))return false;
            if(Event.current.type!=EventType.Repaint)return true;
            var d=IsPsdWorkspace(c)?c.psd:null;
            int w=d!=null?d.width:c.input.width,h=d!=null?d.height:c.input.height;
            var mask=SelectionTexture(w,h);
            if(!mask)return true;
            if(!selectionOverlay){
                var shader=Shader.Find("Hidden/Chromaloom/SelectionOverlay");
                if(!shader)return false;
                selectionOverlay=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            }
            var a=SelectionGuiPoint(image,new Vector2(selectionTextureBox.xMin/(float)w,selectionTextureBox.yMax/(float)h));
            var b=SelectionGuiPoint(image,new Vector2(selectionTextureBox.xMax/(float)w,selectionTextureBox.yMin/(float)h));
            var drawRect=new Rect(a.x,a.y,Mathf.Max(1f,b.x-a.x),Mathf.Max(1f,b.y-a.y));
            selectionOverlay.SetColor("_Tint",accent);
            EditorGUI.DrawPreviewTexture(drawRect,mask,selectionOverlay,ScaleMode.StretchToFill);
            return true;
        }

        void BindBrushShape(Material fx,int w,int h,Vector2 offset)
        {
            var mask=SelectionTexture(w,h);
            fx.SetFloat("_ShapeEnabled",mask?1:0);
            if(!mask)return;
            fx.SetTexture("_ShapeMask",mask);
            fx.SetVector("_ShapeRect",new Vector4(selectionTextureBox.x-offset.x,selectionTextureBox.y-offset.y,selectionTextureBox.width,selectionTextureBox.height));
        }

        bool BindClipboardShape(Material fx,int w,int h,RectInt documentArea)
        {
            var mask=SelectionTexture(w,h);
            if(!mask)return false;
            Vector4 box=new Vector4((documentArea.x-selectionTextureBox.x)/(float)selectionTextureBox.width,
                (documentArea.y-selectionTextureBox.y)/(float)selectionTextureBox.height,
                documentArea.width/(float)selectionTextureBox.width,documentArea.height/(float)selectionTextureBox.height);
            fx.SetTexture("_ShapeMask",mask);fx.SetVector("_ShapeRect",box);
            return true;
        }

        Texture2D ReadMaskedClipboard(Texture source,RectInt local,RectInt area,int w,int h)
        {
            if(!ComplexSelection(selectionTerms))return ReadClipboard(source,local);
            var prev=RenderTexture.active;
            bool gamma=GL.sRGBWrite;
            RenderTexture crop=null,masked=null;
            Texture2D image=null;
            try{
                var fx=Fx;
                if(!BindClipboardShape(fx,w,h,area))return ReadClipboard(source,local);
                crop=RenderTexture.GetTemporary(local.width,local.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                masked=RenderTexture.GetTemporary(local.width,local.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                Graphics.Blit(source,crop,new Vector2(local.width/(float)source.width,local.height/(float)source.height),
                    new Vector2(local.x/(float)source.width,local.y/(float)source.height));
                fx.SetFloat("_Mode",10);
                Graphics.Blit(crop,masked,fx);
                image=new Texture2D(local.width,local.height,TextureFormat.RGBA32,false,false)
                    {filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
                RenderTexture.active=masked;
                image.ReadPixels(new Rect(0,0,local.width,local.height),0,0,false);
                image.Apply(false,true);
                return image;
            }catch{if(image)DestroyImmediate(image);throw;}
            finally{
                GL.sRGBWrite=gamma;RenderTexture.active=prev;
                if(crop)RenderTexture.ReleaseTemporary(crop);
                if(masked)RenderTexture.ReleaseTemporary(masked);
            }
        }

        void ClearMaskedClipboard(RenderTexture dest,RectInt local,RectInt area,int w,int h)
        {
            if(!ComplexSelection(selectionTerms)||!BindClipboardShape(Fx,w,h,area)){
                WriteClipboard(Fx,dest,local,null);return;
            }
            var fx=Fx;
            var prev=RenderTexture.active;
            bool gamma=GL.sRGBWrite;
            var tmp=RenderTexture.GetTemporary(dest.descriptor);
            try{
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                fx.SetFloat("_Mode",11);
                fx.SetVector("_PixelRect",new Vector4(local.x/(float)dest.width,local.y/(float)dest.height,
                    local.width/(float)dest.width,local.height/(float)dest.height));
                Graphics.Blit(dest,tmp,fx);Graphics.CopyTexture(tmp,dest);
            }finally{GL.sRGBWrite=gamma;RenderTexture.active=prev;RenderTexture.ReleaseTemporary(tmp);}
        }
    }
}
