using static Chromaloom.PhotoCraftText;
using System;
using UnityEditor;
using UnityEngine;
using Row=Chromaloom.PsdIndex.Row;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        // The inverse mapping, density falloff and tool curves are adapted from
        // PhotoCraft v0.24.6 crates/algo/src/liquify.rs, MIT or Apache-2.0.
        const int LiquifyTool=9;
        const long LiquifyMemoryLimit=96L*1024*1024;
        sealed class LiquifyState
        {
            public Channel channel;
            public Edit layer;
            public Row row;
            public RenderTexture target,source,field;
            public Vector2 offset,document;
            public Vector4 selection;
            public int cell;
            public bool deformed;
        }

        [SerializeField] int liquifyMode;
        [SerializeField] float liquifySize=64,liquifyDensity=50,liquifyPressure=65,liquifyRate=60;
        LiquifyState liquifyState;
        Material liquifyMaterial;
        int liquifyControl;
        Group liquifyGroup;
        Channel liquifyChannel;
        Vector2 liquifyPoint;
        bool liquifyStrokeBlocked;
        double liquifyTick;
        static string[] LiquifyNames=>new[]{
            L("向前推移","前方ワープ"),L("重建","再構築"),L("平滑變形","変形を滑らかに"),
            L("順時針旋轉","右回転"),L("逆時針旋轉","左回転"),L("收縮","縮小"),
            L("膨脹","膨張"),L("向左推移","左へ押し出す")};

        static float LiquifyOptionsHeight(float w)=>w<550?55:31;

        void LiquifyOptions(Channel c,Rect r)
        {
            float x=r.x+5,y=r.y+4,w=r.width-10;
            bool compact=r.width<550;
            float modeWidth=compact?Mathf.Clamp(w*.36f,76,130):125;
            liquifyMode=EditorGUI.Popup(R(x,y,modeWidth,18),liquifyMode,LiquifyNames);
            var label=R(x+modeWidth+7,y,w-modeWidth-7,19);
            if(compact)Label(label,L("液化 · 選取像素層後在畫布拖曳","ゆがみ · ピクセルレイヤー上をドラッグ"),dim,10);
            if(compact){y+=26;}else{x+=modeWidth+7;w-=modeWidth+7;}
            float part=w*.25f;
            float max=c.input?Mathf.Clamp(c.input.height,64,2048):2048;
            liquifySize=LiquifySlider(R(x,y,part-3,19),L("大小","サイズ"),liquifySize,2,max);
            liquifyDensity=LiquifySlider(R(x+part,y,part-3,19),L("密度","密度"),liquifyDensity,0,100);
            liquifyPressure=LiquifySlider(R(x+2*part,y,part-3,19),L("力道","筆圧"),liquifyPressure,0,100);
            liquifyRate=LiquifySlider(R(x+3*part,y,part-3,19),L("速率","速度"),liquifyRate,0,100);
        }

        static float LiquifySlider(Rect r,string label,float value,float min,float max)
        {
            float left=Mathf.Min(31,r.width*.34f);
            Label(R(r.x,r.y,left,19),label,dim,9);
            EditorGUI.BeginChangeCheck();
            float x=GUI.HorizontalSlider(R(r.x+left,r.y+4,r.width-left-30,14),value,min,max);
            if(EditorGUI.EndChangeCheck())value=x;
            var typed=EditorGUI.DelayedIntField(R(r.xMax-28,r.y+1,28,17),Mathf.RoundToInt(value));
            if(typed!=Mathf.RoundToInt(value))value=typed;
            return Mathf.Clamp(Mathf.Round(value),min,max);
        }

        void FinishLiquifyGesture()
        {
            if(liquifyControl==0)return;
            if(GUIUtility.hotControl==liquifyControl)GUIUtility.hotControl=0;
            liquifyControl=0;liquifyGroup=null;liquifyChannel=null;
            FinishStrokeHistory();
            Repaint();
        }

        void ReleaseLiquify()
        {
            FinishLiquifyGesture();
            if(liquifyState!=null){
                if(liquifyState.source)DestroyImmediate(liquifyState.source);
                if(liquifyState.field)DestroyImmediate(liquifyState.field);
                liquifyState=null;
            }
        }

        void DisposeLiquify()
        {
            ReleaseLiquify();
            if(liquifyMaterial)DestroyImmediate(liquifyMaterial);
            liquifyMaterial=null;
        }

        Material LiquifyFx()
        {
            if(!liquifyMaterial){
                var shader=Shader.Find("Hidden/Chromaloom/Liquify");
                if(!shader||!shader.isSupported)
                    throw new InvalidOperationException(L("此裝置不支援液化著色器。","この環境はゆがみシェーダーに対応していません。"));
                liquifyMaterial=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            }
            return liquifyMaterial;
        }

        static long LiquifyBytes(int w,int h,int cell,int fieldBytes)=>4L*w*h+
            (long)((w+cell-1)/cell)*((h+cell-1)/cell)*fieldBytes;
        static Vector2 LiquifyLocal(LiquifyState s,Vector2 uv)=>Vector2.Scale(uv,s.document)-s.offset;
        static RectInt LiquifySelection(LiquifyState s)
        {
            var sel=PixelRegion(s.selection,(int)s.document.x,(int)s.document.y);
            return CropIntersection(new RectInt(0,0,s.target.width,s.target.height),
                new RectInt(sel.x-(int)s.offset.x,sel.y-(int)s.offset.y,sel.width,sel.height));
        }

        bool EnsureLiquifyTarget(Group g,Channel c)
        {
            var d=IsPsdWorkspace(c)?c.psd:null;
            var row=d?.active;
            Edit layer=null;
            int w=d!=null?d.width:c.input.width,h=d!=null?d.height:c.input.height;
            if(d!=null&&!PsdIndex.CanPaint(row)){
                message=L("液化需要選取可見、未鎖定的 PSD 像素層。","ゆがみには表示中でロックされていないPSDピクセルレイヤーが必要です。");
                return false;
            }
            int tw=row!=null?row.w:w,th=row!=null?row.h:h;
            // Reserve the immutable source plus field. Regional scratch is separately bounded by brush size.
            var fieldFormat=SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGFloat)
              ?RenderTextureFormat.RGFloat
              :SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf)
                ?RenderTextureFormat.RGHalf
                :SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat)
                  ?RenderTextureFormat.ARGBFloat:RenderTextureFormat.ARGBHalf;
            int bpp=fieldFormat==RenderTextureFormat.RGHalf?4
              :fieldFormat==RenderTextureFormat.ARGBFloat?16:8;
            int cell=Mathf.Max(1,Mathf.CeilToInt(Mathf.Max(tw,th)/1536f));
            while(cell<16&&4L*tw*th<=LiquifyMemoryLimit&&LiquifyBytes(tw,th,cell,bpp)>LiquifyMemoryLimit)cell++;
            if(LiquifyBytes(tw,th,cell,bpp)>LiquifyMemoryLimit||
               !SystemInfo.SupportsRenderTextureFormat(fieldFormat)){
                message=L("這個像素層超出液化的顯示記憶體上限。","このピクセルレイヤーはゆがみのVRAM上限を超えています。");
                return false;
            }
            RenderTexture target;
            Vector2 offset;
            bool createdBase=false;
            if(row!=null){
                d.BeginPaint(row);
                target=row.paint;
                offset=new Vector2(row.x,h-row.y-row.h);
            }else{
                layer=focus!=null&&c.edits.Contains(focus)?focus:null;
                if(layer!=null&&(!layer.paint||!layer.enabled)||layer==null&&c.psd!=null){
                    message=L("請選取可見的像素繪製層；PSD 原圖請在 PSD 圖層中選取。","表示中のピクセルレイヤー、またはPSDのピクセルレイヤーを選択してください。");
                    return false;
                }
                if(layer==null){
                    layer=c.edits.Find(x=>x.replaceBase);
                    if(layer==null){layer=EditableBase(c);createdBase=true;}
                }
                var active=RenderTexture.active;
                try{c.Canvas(layer);}finally{RenderTexture.active=active;}
                target=layer.canvas;
                offset=layer.replaceBase?Vector2.zero:(Vector2)layer.offset;
            }
            if(liquifyState!=null&&liquifyState.channel==c&&liquifyState.target==target&&
               liquifyState.offset==offset&&liquifyState.selection==region)return true;

            // Changing targets must not interrupt this gesture's hot control.
            if(liquifyState!=null){
                DestroyImmediate(liquifyState.source);DestroyImmediate(liquifyState.field);liquifyState=null;
            }
            var old=RenderTexture.active;
            RenderTexture src=null,field=null;
            try{
                LiquifyFx();
                src=new RenderTexture(TileDescriptor(target,tw,th)){
                    hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
                field=new RenderTexture((tw+cell-1)/cell,(th+cell-1)/cell,0,fieldFormat,RenderTextureReadWrite.Linear){
                    hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
                if(!src.Create()||!field.Create())throw new InvalidOperationException("Photo Craft liquify allocation failed.");
                Graphics.CopyTexture(target,src);
                RenderTexture.active=field;GL.Clear(false,true,Color.clear);
                if(createdBase){
                    if(!RememberMaterialLayer(g,c,layer,0,false)){
                        c.edits.Remove(layer);layer.Clear();
                        DestroyImmediate(src);DestroyImmediate(field);
                        message=L("底圖工作副本超出 Undo 記憶體上限，請先儲存。","背景の作業コピーが履歴メモリ上限を超えています。先に保存してください。");
                        return false;
                    }
                    focus=layer;
                }
                liquifyState=new LiquifyState{channel=c,layer=layer,row=row,target=target,source=src,field=field,
                    offset=offset,document=new Vector2(w,h),cell=cell,selection=region};
                return true;
            }catch{
                if(src)DestroyImmediate(src);if(field)DestroyImmediate(field);
                if(createdBase){c.edits.Remove(layer);layer.Clear();}
                throw;
            }
            finally{RenderTexture.active=old;}
        }

        static RectInt LiquifyFieldBox(LiquifyState s,Vector2 p,float r)
        {
            float k=1f/s.cell;
            int l=Mathf.FloorToInt((p.x-r)*k-.5f),b=Mathf.FloorToInt((p.y-r)*k-.5f);
            int h=Mathf.CeilToInt((p.y+r)*k+.5f),w=Mathf.CeilToInt((p.x+r)*k+.5f);
            return CropIntersection(new RectInt(l,b,w-l,h-b),new RectInt(0,0,s.field.width,s.field.height));
        }
        static RectInt LiquifyUnion(RectInt a,RectInt b)
        {
            if(a.width==0||a.height==0)return b;
            if(b.width==0||b.height==0)return a;
            int x=Mathf.Min(a.xMin,b.xMin),y=Mathf.Min(a.yMin,b.yMin);
            return new RectInt(x,y,Mathf.Max(a.xMax,b.xMax)-x,Mathf.Max(a.yMax,b.yMax)-y);
        }

        void LiquifyDab(LiquifyState s,Material fx,RectInt box,Vector2 p,Vector2 delta,float r,float amount)
        {
            if(box.width==0||box.height==0)return;
            var rt=RenderTexture.GetTemporary(TileDescriptor(s.field,box.width,box.height));
            try{
                fx.SetTexture("_Field",s.field);
                fx.SetVector("_Box",new Vector4(box.x,box.y,box.width,box.height));
                fx.SetVector("_Brush",new Vector4(p.x,p.y,r,amount));
                fx.SetVector("_Move",new Vector4(delta.x,delta.y,liquifyPressure*.01f,liquifyDensity*.01f));
                fx.SetFloat("_Rate",liquifyRate*.01f);fx.SetFloat("_Kind",liquifyMode);
                GL.sRGBWrite=false;
                // Source and destination never alias. The scratch only covers this dab's affected nodes.
                Graphics.Blit(Texture2D.blackTexture,rt,fx,0);
                CopyBlock(rt,0,0,box.width,box.height,s.field,box.x,box.y);
            }finally{RenderTexture.ReleaseTemporary(rt);}
        }

        void ApplyLiquify(Group g,Channel c,Vector2 fromUv,Vector2 toUv,float elapsed=1)
        {
            if(liquifyPressure<=0||liquifyMode>=1&&liquifyMode<=6&&liquifyRate<=0)return;
            bool moves=liquifyMode==0||liquifyMode==7;
            if(moves&&(toUv-fromUv).sqrMagnitude<1e-12f)return;
            if((liquifyMode==1||liquifyMode==2)&&(liquifyState==null||!liquifyState.deformed))return;
            if(!EnsureLiquifyTarget(g,c)){liquifyStrokeBlocked=true;return;}
            var s=liquifyState;
            if((liquifyMode==1||liquifyMode==2)&&!s.deformed)return;
            var a=LiquifyLocal(s,fromUv);var b=LiquifyLocal(s,toUv);
            float r=Mathf.Max(s.cell,liquifySize*.5f*(s.document.y/c.input.height));
            float length=Vector2.Distance(a,b);
            int count=Mathf.Clamp(Mathf.CeilToInt(length/Mathf.Max(1,r*.2f)),1,48);
            var step=(b-a)/count;
            RectInt nodes=new RectInt();
            for(int i=1;i<=count;i++)nodes=LiquifyUnion(nodes,LiquifyFieldBox(s,a+step*i,r));
            if(nodes.width==0||nodes.height==0)return;
            int f=s.cell;
            var sel=LiquifySelection(s);
            var box=CropIntersection(new RectInt((nodes.x-1)*f,(nodes.y-1)*f,(nodes.width+2)*f,(nodes.height+2)*f),sel);
            if(box.width==0||box.height==0)return;
            if(pendingHistory==null)BeginStrokeHistory(c,s.target,s.layer,s.row);
            pendingHistory.brushFlow=1; // Preserve the recoverable part if a giant stroke hits the budget.
            CaptureHistory(box);
            if(pendingHistory.limited||pendingHistory.overflow){liquifyStrokeBlocked=true;return;}
            var old=RenderTexture.active;bool gamma=GL.sRGBWrite;
            var fx=LiquifyFx();
            try{
                fx.SetVector("_Grid",new Vector4(s.field.width,s.field.height,s.cell,0));
                fx.SetVector("_ImageSize",new Vector4(s.target.width,s.target.height,0,0));
                fx.SetVector("_SelRect",new Vector4(sel.x,sel.y,sel.xMax,sel.yMax));
                BindBrushShape(fx,(int)s.document.x,(int)s.document.y,s.offset);
                for(int i=1;i<=count;i++)
                    LiquifyDab(s,fx,LiquifyFieldBox(s,a+step*i,r),a+step*i,
                        Vector2.ClampMagnitude(step,r*.2f),r,Mathf.Clamp(elapsed,0.05f,3));
                var rt=RenderTexture.GetTemporary(TileDescriptor(s.target,box.width,box.height));
                try{
                    fx.SetTexture("_Field",s.field);fx.SetTexture("_Source",s.source);
                    fx.SetVector("_Box",new Vector4(box.x,box.y,box.width,box.height));
                    GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                    Graphics.Blit(Texture2D.blackTexture,rt,fx,1);
                    CopyBlock(rt,0,0,box.width,box.height,s.target,box.x,box.y);
                }finally{RenderTexture.ReleaseTemporary(rt);}
                s.deformed=true;
            }finally{GL.sRGBWrite=gamma;RenderTexture.active=old;}
            if(s.row!=null){s.row.pixelRevision++;s.row.outlineRevision++;Changed(g,c,s.row,pendingHistory);}
            else{s.layer.outlineRevision++;UpdateLayer(g,c);}
        }

        bool LiquifyCanvas(Group g,Channel c,Rect rect,Vector2 mp,int id,bool inside,Event ev)
        {
            if(liquifyControl!=0&&(ev.rawType==EventType.MouseUp||ev.type==EventType.KeyDown&&ev.keyCode==KeyCode.Escape)){
                FinishLiquifyGesture();if(ev.type!=EventType.Used)ev.Use();return true;
            }
            if(tool!=LiquifyTool)return false;
            var uv=CanvasStrokePointer(rect,mp);
            if(ev.type==EventType.Repaint&&inside&&rect.Contains(mp)){
                float r=liquifySize*.5f*rect.height/c.input.height;
                Handles.BeginGUI();var prev=Handles.color;
                Handles.color=Color.black;Handles.DrawWireDisc(mp,Vector3.forward,r+1);
                Handles.color=Color.white;Handles.DrawWireDisc(mp,Vector3.forward,r);Handles.color=prev;Handles.EndGUI();
            }
            bool movingMode=liquifyMode==0||liquifyMode==7;
            if(inside&&ev.type==EventType.MouseDown&&ev.button==0&&rect.Contains(mp)&&!ev.alt&&!spacePan){
                GUI.FocusControl(null);EditorGUIUtility.editingTextField=false;
                liquifyControl=GUIUtility.hotControl=id;liquifyPoint=uv;
                liquifyGroup=g;liquifyChannel=c;liquifyStrokeBlocked=false;liquifyTick=EditorApplication.timeSinceStartup;
                if(!movingMode)Run(()=>ApplyLiquify(g,c,uv,uv));
                ev.Use();Repaint();return true;
            }
            if(liquifyControl!=0&&GUIUtility.hotControl==liquifyControl){
                if(liquifyGroup!=g||liquifyChannel!=c){FinishLiquifyGesture();return true;}
                if(ev.type==EventType.MouseDrag){
                    if(!liquifyStrokeBlocked)Run(()=>ApplyLiquify(g,c,liquifyPoint,uv));
                    if(failed)liquifyStrokeBlocked=true;
                    liquifyPoint=uv;liquifyTick=EditorApplication.timeSinceStartup;
                    ev.Use();Repaint();return true;
                }
                if(ev.type==EventType.Repaint&&!movingMode&&!liquifyStrokeBlocked&&liquifyPressure>0&&liquifyRate>0){
                    double now=EditorApplication.timeSinceStartup;
                    if(now-liquifyTick>=1d/30d){
                        float dt=(float)(now-liquifyTick)*30;liquifyTick=now;
                        Run(()=>ApplyLiquify(g,c,liquifyPoint,liquifyPoint,dt));
                        if(failed)liquifyStrokeBlocked=true;
                    }
                    Repaint();
                }
                return ev.type!=EventType.Repaint;
            }
            return false;
        }
    }
}
