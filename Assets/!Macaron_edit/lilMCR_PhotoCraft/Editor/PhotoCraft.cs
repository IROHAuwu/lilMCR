using static Chromaloom.PhotoCraftText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Object=UnityEngine.Object;

namespace Chromaloom
{
    public sealed partial class PhotoCraft : EditorWindow
    {
        [MenuItem("Macaron/Photo Craft テクスチャ編集", false, 51)]
        public static void Open(){
            // Unity docks next to an existing Inspector only on first creation.
            // An existing Photo Craft tab keeps the position chosen by the user.
            var inspector=typeof(Editor).Assembly.GetType("UnityEditor.InspectorWindow");
            var w=inspector!=null?GetWindow<PhotoCraft>("PhotoCraft",true,inspector):GetWindow<PhotoCraft>("PhotoCraft");
            w.PauseHair();
            w.minSize=new Vector2(268,595);
            if(!w.model)w.Bind(Selection.activeGameObject);
        }
        class Group {
            public Material original,source;
            public readonly List<int> slots=new List<int>();
            public readonly HashSet<int> activeSlots=new HashSet<int>();
            public Channel[] channels;
            public int tab,leftAt;
            public bool dirty,psdPreview;
            public void Init(Material m){
                original=source=m;psdPreview=false;
                channels=Enumerable.Range(0,3).Select(n=>{var c=new Channel();c.Init(m,n);return c;}).ToArray();
            }
        }
        readonly List<Group> groups=new List<Group>();
        [SerializeField] GameObject model;
        [SerializeField] Renderer mesh;
        Material fx;
        Vector2 scroll;
        int current;
        Edit focus;
        bool compare;
        Vector2 from;
        float radius=32,softness=.35f;
        [SerializeField] Color brush=new Color(1,.38f,.5f,1);
        string message;
        bool failed;
        static readonly Color accent=new Color32(139,124,246,255);
        static readonly Color[] palette={new Color(.27f,.77f,.72f),new Color(.45f,.66f,1),new Color(.91f,.57f,.81f)};
        void OnEnable(){
            RegisterPreviewCoordinator();
            s_instances.Add(this);
            titleContent=new GUIContent("PhotoCraft");
            minSize=new Vector2(268,595);
            if(mesh)Scan();
            EditorApplication.playModeStateChanged+=Play;
            EditorApplication.hierarchyChanged-=OnHierarchyChanged;
            EditorApplication.hierarchyChanged+=OnHierarchyChanged;
            AssemblyReloadEvents.beforeAssemblyReload-=OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload+=OnBeforeAssemblyReload;
            liltoon_MCR.MacaronUndoHelper.Subscribe(Sync);
        }
        void Play(PlayModeStateChange state){
            if(state==PlayModeStateChange.ExitingEditMode){
                if(groups.Any(g=>g.dirty)){
                    int choice=EditorUtility.DisplayDialogComplex(
                        L("未儲存的編輯","未保存の変更"),
                        L("進入播放模式會清除未儲存的主色編輯。要分別儲存目前的編輯嗎？","再生モードに入ると未保存の変更は失われます。編集中のマテリアルを個別に保存しますか？"),
                        L("儲存並播放","保存して再生"),
                        L("放棄並播放","破棄して再生"),
                        L("取消播放","再生をキャンセル"));
                    if(choice==2){EditorApplication.isPlaying=false;return;}
                    if(choice==0){
                        bool savedAll=true;
                        foreach(var g in groups.Where(x=>x.dirty).ToArray()){
                            try{Save(g,false,true);}
                            catch(Exception e){message=e.GetBaseException().Message;failed=true;savedAll=false;break;}
                        }
                        if(!savedAll){EditorApplication.isPlaying=false;Repaint();return;}
                    }
                }
                ResumeHair();Clear();hasUnsavedChanges=false;
            }else if(state==PlayModeStateChange.EnteredEditMode){
                if(mesh&&groups.Count==0)Scan();
                Repaint();
            }
        }
        void OnBeforeAssemblyReload(){CleanupResources();}
        void CleanupResources(){
            suspendedByCoordinator=false;
            EndLayerTransform(true);
            if(transformMaterial){DestroyImmediate(transformMaterial);transformMaterial=null;}
            FinishNativeBrushColor();
            DisposeLiquify();
            DisposeSelection();
            if(brushPreviewMask){DestroyImmediate(brushPreviewMask);brushPreviewMask=null;}
            ResumeHair();
            ClearClipboard();
            Clear();
            if(fx){DestroyImmediate(fx);fx=null;}
            if(layerBoundsMaterial){DestroyImmediate(layerBoundsMaterial);layerBoundsMaterial=null;}
        }
        void OnDisable(){
            s_instances.Remove(this);
            EditorApplication.playModeStateChanged-=Play;
            EditorApplication.hierarchyChanged-=OnHierarchyChanged;
            AssemblyReloadEvents.beforeAssemblyReload-=OnBeforeAssemblyReload;
            liltoon_MCR.MacaronUndoHelper.Unsubscribe(Sync);
            CleanupResources();
        }
        void OnHierarchyChanged(){InvalidateMeshCache();}
        void Sync(){
            InvalidateMeshCache();
            var materials=mesh?mesh.sharedMaterials:null;
            if(materials!=null&&groups.Any(g=>!Matches(g,materials)))
                // Only the changed materials are read again; unsaved edits of the others stay.
                Scan(groups.Where(g=>g.dirty&&Matches(g,materials)).ToList());
            Repaint();
        }
        static bool Matches(Group g,int i,Material[] materials)=>materials!=null&&i>=0&&i<materials.Length&&liltoon_MCR.MacaronCore.UnwrapPreviewMaterial(materials[i])==g.original;
        static bool Matches(Group g,Material[] materials){
            foreach(int i in g.slots)if(!Matches(g,i,materials))return false;
            return true;
        }
        bool Matches(Group g)=>mesh&&Matches(g,mesh.sharedMaterials);
        void Bind(GameObject go){
            Clear();model=go;mesh=null;InvalidateMeshCache();
            if(go){var rs=Meshes();mesh=rs.Length>0?rs[0]:null;Scan();}
        }
        GameObject cachedMeshesModel;
        Renderer[] cachedMeshes;
        string[] cachedMeshLabels;
        readonly List<Renderer> meshScanScratch=new List<Renderer>(16);
        void InvalidateMeshCache(){cachedMeshesModel=null;cachedMeshes=null;cachedMeshLabels=null;cachedGroupLabels=null;}
        Renderer[] Meshes(){
            if(!model){InvalidateMeshCache();return Array.Empty<Renderer>();}
            if(cachedMeshes!=null&&cachedMeshesModel==model){
                bool valid=true;
                foreach(var renderer in cachedMeshes)if(!renderer){valid=false;break;}
                if(valid)return cachedMeshes;
                InvalidateMeshCache();
            }
            meshScanScratch.Clear();
            model.GetComponentsInChildren(true,meshScanScratch);
            int count=0;
            for(int i=0;i<meshScanScratch.Count;i++){
                var r=meshScanScratch[i];
                if(r is SkinnedMeshRenderer||r is MeshRenderer)meshScanScratch[count++]=r;
            }
            cachedMeshes=count==0?Array.Empty<Renderer>():meshScanScratch.GetRange(0,count).ToArray();
            meshScanScratch.Clear();
            cachedMeshesModel=model;
            cachedMeshLabels=null;
            return cachedMeshes;
        }
        string[] MeshLabels(Renderer[] rs){
            if(cachedMeshLabels!=null&&ReferenceEquals(rs,cachedMeshes)&&cachedMeshLabels.Length==rs.Length){
                bool match=true;
                for(int i=0;i<rs.Length;i++){if(rs[i]==null){match=false;break;}}
                if(match)return cachedMeshLabels;
            }
            cachedMeshLabels=new string[rs.Length];
            for(int i=0;i<rs.Length;i++)cachedMeshLabels[i]=i+"    "+(rs[i]?rs[i].name:"—");
            return cachedMeshLabels;
        }
        void Scan(List<Group> keep=null){
            if(keep!=null)groups.RemoveAll(keep.Contains);
            Clear();
            if(keep!=null)groups.AddRange(keep);
            if(!mesh||EditorUtility.IsPersistent(mesh)||!mesh.gameObject.scene.IsValid())return;
            var mats=liltoon_MCR.MacaronPreviewCoordinator.UnwrapRendererMaterials(mesh);
            for(int i=0;i<mats.Length;i++){
                var m=mats[i];
                if(!m||!m.shader||!m.HasProperty("_MainTex")||!m.HasProperty("_MainTexHSVG"))continue;
                var g=groups.Find(x=>x.original==m);
                if(g==null){g=new Group();g.Init(m);groups.Add(g);}
                if(!g.slots.Contains(i))g.slots.Add(i);
            }
            if(keep==null||keep.Count==0)return;
            groups.Sort((a,b)=>a.slots.Min().CompareTo(b.slots.Min()));
            foreach(var g in keep)Preview(g);
        }
        void Restore(Group g){
            if(mesh){
                foreach(int i in g.activeSlots)
                    liltoon_MCR.MacaronPreviewCoordinator.RemovePropertyBlockLayer(mesh,i,MpbLayerId);
            }
            g.activeSlots.Clear();SyncDirectPreview();SceneView.RepaintAll();
        }
        void Clear(){
            suspendedByCoordinator=false;
            EndLayerTransform(true);ReleaseLiquify();ResetSelectionShape();moveDrag=null;queuedLayerDrag=null;ResetView();ReleaseCanvas();
            foreach(var g in groups){Restore(g);foreach(var c in g.channels)c.Clear();}
            groups.Clear();current=0;focus=null;compare=false;ClearUndo();
        }
        bool Discard()=>!groups.Any(g=>g.dirty)||EditorUtility.DisplayDialog(L("切換模型","モデルの切り替え"),L("未儲存的編輯會清除。","未保存の編集内容は失われます。"),L("切換","切り替え"),L("取消","キャンセル"));
        void Run(Action fn){
            message=null;failed=false;
            try{fn();}catch(ExitGUIException){throw;}catch(Exception e){message=e.GetBaseException().Message;failed=true;}
            Repaint();
        }
        Material Fx{
            get{
                if(!fx){
                    var shader=Shader.Find("Hidden/Chromaloom/Composite");
                    if(!shader||!shader.isSupported)throw new Exception(L("無法載入合成著色器","合成シェーダーを読み込めません。"));
                    fx=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                }
                return fx;
            }
        }
        void Preview(Group g){
            if(compare||suspendedByCoordinator){Restore(g);return;}
            var materials=mesh?mesh.sharedMaterials:null;
            foreach(int i in g.slots){
                if(!Matches(g,i,materials))throw new Exception(L("材質已變更，請重新讀取。","マテリアルが変更されました。再読み込みしてください。"));
                var sourceMat=g.source;
                // The channels are written to the material on the model; after "reopen draft" its shader can differ from the draft's.
                var target=g.original;
                var groupRef=g;
                bool copyGradation=g.original!=g.source&&sourceMat&&sourceMat.HasProperty("_MainGradationStrength");
                float gradation=copyGradation?sourceMat.GetFloat("_MainGradationStrength"):0f;
                liltoon_MCR.MacaronPreviewCoordinator.SetPropertyBlockLayer(mesh,i,MpbLayerId,mp=>{
                    if(!sourceMat||!target||groupRef.channels==null)return;
                    foreach(var c in groupRef.channels)c.Set(target,mp);
                    if(copyGradation)mp.SetFloat("_MainGradationStrength",gradation);
                },MpbLayerPriority);
                g.activeSlots.Add(i);
            }
            if(!hasDirectPreviewExclusion)SyncDirectPreview();
            SceneView.RepaintAll();EditorApplication.QueuePlayerLoopUpdate();
        }
        // Lazily prepare visible PSD channels for this material only. Unity can import a flattened
        // PSD compatibility image on white, regardless of the alpha in its actual pixel layers.
        // Preparing the display is not an edit and must not set either dirty flag.
        void DisplayGroupChannel(Group g,Channel channel)
        {
            foreach(var c in g.channels)
                if(c.psd!=null&&c.input&&(c.enabled||c==channel)&&(!c.result||!c.psd.HasPreview))
                    c.Render(Fx,g.original.HasProperty(c.hsvg));
            bool previous=g.psdPreview;
            g.psdPreview=g.channels.Any(c=>c.enabled&&c.psd!=null&&c.result);
            RefreshCanvas(channel,g.original);
            if(!compare&&(g.psdPreview||previous))Preview(g);
        }

        void UpdateLayer(Group g,Channel c){
            c.Render(Fx,g.original.HasProperty(c.hsvg));
            UpdateLayerAppearance(g,c);
        }
        void UpdateLayerAppearance(Group g,Channel c){
            g.dirty=true;
            RefreshCanvas(c,g.original);Preview(g);
        }
        void Add(Group g,Channel c,bool paint){
            focus=new Edit{paint=paint,title=(paint?L("繪製 ","描画 "):L("調整 ","調整 "))+(c.edits.Count+1)};
            var created=focus;c.edits.Add(created);
            Run(()=>UpdateLayer(g,c));
            RememberMaterialLayer(g,c,created,c.edits.Count-1,false);
        }
        static void Validate(Material m,Channel[] cs){
            if(!cs[0].input)throw new Exception(L("主色 1 需要一張貼圖。","メイン1にテクスチャを指定してください。"));
            bool Extra(string key)=>m.HasProperty(key)&&Mathf.Abs(m.GetFloat(key))>.0001f;
            bool Animated(string key)=>m.HasProperty(key)&&m.GetVector(key)!=Vector4.zero;
            foreach(var c in cs.Where(x=>x.enabled)){
                if(!c.input)throw new Exception(L("啟用的主色缺少圖片。","有効なメインカラーにテクスチャがありません。"));
                if(c.color.maxColorComponent>1.0001f)throw new Exception(L("HDR 顏色無法合成至一般 PNG，請分別儲存。","HDRカラーは通常のPNGに統合できません。個別に保存してください。"));
                if(c.number==0)continue;
                string p=c.tex;
                if(Extra(p+"_UVMode")||Extra(p+"AlphaMode")||Extra(p+"IsDecal")||Extra(p+"IsMSDF")||
                    Extra(p+"ShouldFlipMirror")||Extra(p+"IsLeftOnly")||Extra(p+"IsRightOnly")||
                    Animated(p+"_ScrollRotate")||
                    (m.HasProperty("_Main"+c.suffix+"DissolveParams")&&m.GetVector("_Main"+c.suffix+"DissolveParams").x!=0)||
                    (m.HasProperty("_Main"+c.suffix+"EnableLighting")&&m.GetFloat("_Main"+c.suffix+"EnableLighting")!=1))
                    throw new Exception(L("主色 ","メイン ")+(c.number+1)+L(" 含特殊 UV、透明度、貼花或光照，請分別儲存。"," は特殊なUV・透明度・デカール・ライティングを使用しています。個別に保存してください。"));
            }
            if(cs.Skip(1).Any(x=>x.enabled)&&(m.GetTextureScale("_MainTex")!=Vector2.one||m.GetTextureOffset("_MainTex")!=Vector2.zero||Animated("_MainTex_ScrollRotate")))
                throw new Exception(L("不同 UV 空間無法合併，請分別儲存。","UVが異なるため統合できません。個別に保存してください。"));
        }
        static Texture2D Read(Texture t,Material baker=null){
            var old=RenderTexture.active;bool srgb=GL.sRGBWrite;
            var rt=RenderTexture.GetTemporary(t.width,t.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            try{
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                if(baker)Graphics.Blit(t,rt,baker);else Graphics.Blit(t,rt);
                RenderTexture.active=rt;
                var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false,false);
                tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();return tex;
            }finally{GL.sRGBWrite=srgb;RenderTexture.active=old;RenderTexture.ReleaseTemporary(rt);}
        }
        internal static Texture2D Merge(Material m,Channel[] cs){
            Validate(m,cs);
            bool Ready(Shader s)=>s&&s.isSupported&&!ShaderUtil.ShaderHasError(s);
            bool hasCustom=false,needsCustomTone=false;
            for(int i=1;i<cs.Length;i++){
                if(!m.HasProperty(cs[i].hsvg))continue;
                hasCustom=true;
                if(cs[i].enabled&&cs[i].input&&!cs[i].MaterialTone.Equals(Channel.Neutral))needsCustomTone=true;
            }
            Shader shader=null;
            bool useCustom=false;
            if(hasCustom){
                var customShader=Shader.Find("Hidden/Macaron/LayerToneBaker");
                if(Ready(customShader)){shader=customShader;useCustom=true;}
                else if(needsCustomTone)throw new Exception(L("主色烘焙器未就緒","メインカラーのベイク用シェーダーが見つかりません。"));
            }
            if(!shader){
                shader=Shader.Find("Hidden/ltsother_baker");
                if(!Ready(shader))throw new Exception(L("主色烘焙器未就緒","メインカラーのベイク用シェーダーが見つかりません。"));
            }
            var bake=new Material(shader);
            try{
                bake.CopyPropertiesFromMaterial(m);
                bake.shaderKeywords=Array.Empty<string>();
                foreach(var c in cs)c.Set(bake);
                if(useCustom){
                    bake.SetVector("_MCR_BakeMain2ndHSVG",cs.Length>1&&cs[1].enabled&&m.HasProperty(cs[1].hsvg)?cs[1].MaterialTone:Channel.Neutral);
                    bake.SetVector("_MCR_BakeMain3rdHSVG",cs.Length>2&&cs[2].enabled&&m.HasProperty(cs[2].hsvg)?cs[2].MaterialTone:Channel.Neutral);
                }
                return Read(cs[0].Output,bake);
            }finally{DestroyImmediate(bake);}
        }
        static readonly string[] ImportPlatforms={"Standalone","Android","iPhone"};
        static bool HasAlpha(Texture2D tex){
            foreach(var p in tex.GetPixels32())if(p.a<255)return true;
            return false;
        }
        // The size and format of one platform only. A format that cannot hold the edited picture is left to Unity.
        static void CopyPlatformSettings(TextureImporter from,TextureImporter to,bool alpha){
            foreach(var platform in ImportPlatforms){
                var s=from.GetPlatformTextureSettings(platform);
                if(!s.overridden)continue;
                string f=s.format.ToString();
                bool astc=f.StartsWith("ASTC"),color=astc||s.format==TextureImporterFormat.Automatic||f.Contains("RGB")||f.StartsWith("DXT")||f=="BC7"||f=="BC6H";
                bool opaque=!astc&&(f.StartsWith("DXT1")||f=="BC6H"||f.Contains("RGB")&&!f.Contains("RGBA")&&!f.Contains("ARGB"));
                if(!color||alpha&&opaque)s.format=TextureImporterFormat.Automatic;
                to.SetPlatformTextureSettings(s);
            }
        }
        // fillTransparent: transparent pixels have no color of their own (a PSD composite), so Unity takes it from their neighbors.
        static Texture2D Export(Texture2D tex,string path,Texture2D src,bool fillTransparent){
            var srcImp=AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(src)) as TextureImporter;
            bool overridden=srcImp&&ImportPlatforms.Any(p=>srcImp.GetPlatformTextureSettings(p).overridden),alpha;
            try{alpha=overridden&&HasAlpha(tex);File.WriteAllBytes(path,tex.EncodeToPNG());}finally{DestroyImmediate(tex);}
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var imp=AssetImporter.GetAtPath(path) as TextureImporter;
            if(!imp)throw new IOException(L("PNG 匯入失敗","PNGをインポートできませんでした。"));
            imp.sRGBTexture=true;imp.mipmapEnabled=src.mipmapCount>1;imp.streamingMipmaps=imp.mipmapEnabled;
            imp.textureCompression=srcImp?srcImp.textureCompression:TextureImporterCompression.CompressedHQ;
            imp.maxTextureSize=Mathf.Clamp(Mathf.NextPowerOfTwo(Math.Max(src.width,src.height)),32,16384);
            imp.filterMode=src.filterMode;imp.wrapModeU=src.wrapModeU;imp.wrapModeV=src.wrapModeV;imp.anisoLevel=src.anisoLevel;
            if(srcImp)imp.alphaIsTransparency=srcImp.alphaIsTransparency;
            if(fillTransparent)imp.alphaIsTransparency=true;
            if(overridden)CopyPlatformSettings(srcImp,imp,alpha);
            imp.npotScale=TextureImporterNPOTScale.None;imp.alphaSource=TextureImporterAlphaSource.FromInput;
            imp.SaveAndReimport();
            var output=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(!output)throw new IOException(L("貼圖載入失敗","テクスチャを読み込めませんでした。"));
            return output;
        }
        [Serializable] class RecipeSnapshot {public Channel[] channels;}
        void Save(Group g,bool merge,bool allowExitingEditMode=false){
            if(!Matches(g))throw new Exception(L("模型已改變","モデルが変更されました。"));
            if((!allowExitingEditMode&&EditorApplication.isPlayingOrWillChangePlaymode)||EditorApplication.isPlaying||AnimationMode.InAnimationMode())throw new Exception(L("請先退出播放或動畫預覽","再生またはアニメーションのプレビューを終了してください。"));
            if(!AssetDatabase.Contains(g.source)||g.channels.Any(c=>c.input&&!AssetDatabase.Contains(c.input)))throw new Exception(L("請使用專案內的材質和貼圖。","プロジェクト内のマテリアルとテクスチャを使用してください。"));
            foreach(var c in g.channels)c.Render(Fx,g.original.HasProperty(c.hsvg));
            if(merge)Validate(g.original,g.channels);
            const string folder="Assets/lilMCR/PhotoCraft";
            if(!AssetDatabase.IsValidFolder("Assets/lilMCR"))AssetDatabase.CreateFolder("Assets","lilMCR");
            if(!AssetDatabase.IsValidFolder(folder))AssetDatabase.CreateFolder("Assets/lilMCR","PhotoCraft");
            string dir=AssetDatabase.GenerateUniqueAssetPath(folder+"/"+string.Concat(g.source.name.Select(ch=>Path.GetInvalidFileNameChars().Contains(ch)?'_':ch))+"_"+DateTime.Now.ToString("MMdd_HHmmss"));
            if(string.IsNullOrEmpty(AssetDatabase.CreateFolder(folder,Path.GetFileName(dir))))throw new IOException(L("目錄建立失敗","フォルダーを作成できませんでした。"));
            // A reopened draft starts from the current material, as its preview does; only the main color comes from the draft.
            var copy=new Material(g.original){hideFlags=HideFlags.None};
            if(copy.isVariant)copy.parent=null;
            if(g.original!=g.source&&copy.HasProperty("_MainGradationStrength")&&g.source.HasProperty("_MainGradationStrength"))
                copy.SetFloat("_MainGradationStrength",g.source.GetFloat("_MainGradationStrength"));
            var recipe=CreateInstance<ColorRecipe>();
            recipe.start=g.source;recipe.channels=g.channels;
            string draft=dir+"/Layers.asset";
            bool committed=false;
            try{
                if(merge){
                    var image=Export(Merge(copy,g.channels),dir+"/Main.png",g.channels[0].input,false);
                    foreach(var c in g.channels){
                        if(!copy.HasProperty(c.tex))continue;
                        copy.SetTexture(c.tex,c.number==0?image:null);
                        if(c.number>0)copy.SetFloat(c.use,0);
                        if(copy.HasProperty(c.hsvg))copy.SetVector(c.hsvg,Channel.Neutral);
                        copy.SetColor(c.tint,Color.white);
                    }
                    if(copy.HasProperty("_MainGradationStrength"))copy.SetFloat("_MainGradationStrength",0);
                }else{
                    foreach(var c in g.channels){
                        c.Set(copy);
                        // Without a result the picture is unchanged: the material keeps the original texture.
                        if(c.input&&c.result)copy.SetTexture(c.tex,Export(Read(c.Output),dir+"/Main"+(c.number+1)+".png",c.input,c.psd!=null&&c.psd.HasPreview));
                    }
                }
                if(liltoon_MCR.MacaronCore.IsMacaronMaterial(copy)){
                    liltoon_MCR.MacaronCore.SyncShaderKeywords(copy);
                    liltoon_MCR.MacaronCore.SyncCapturePass(copy);
                }
                var savedInputs=g.channels.Select(c=>c.input).ToArray();
                try{
                    foreach(var c in g.channels)if(c.psd!=null&&c.psd.dirty){
                        string psdPath=dir+"/Main"+(c.number+1)+"_Layers.psd";
                        c.psd.Save(psdPath,false);
                        AssetDatabase.ImportAsset(psdPath,ImportAssetOptions.ForceSynchronousImport);
                        // The default import limits the draft to 2048; a reopened draft must keep the working size.
                        if(AssetImporter.GetAtPath(psdPath) is TextureImporter psdImport){
                            psdImport.maxTextureSize=Mathf.Clamp(Mathf.NextPowerOfTwo(Math.Max(c.input.width,c.input.height)),32,16384);
                            if(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(c.input)) is TextureImporter inputImport){
                                // The next save takes the settings of its textures from here.
                                psdImport.npotScale=inputImport.npotScale;psdImport.textureCompression=inputImport.textureCompression;
                                psdImport.alphaIsTransparency=inputImport.alphaIsTransparency;
                                foreach(var platform in ImportPlatforms){
                                    var s=inputImport.GetPlatformTextureSettings(platform);
                                    if(s.overridden)psdImport.SetPlatformTextureSettings(s);
                                }
                            }
                            psdImport.anisoLevel=c.input.anisoLevel;
                            psdImport.wrapModeU=c.input.wrapModeU;psdImport.wrapModeV=c.input.wrapModeV;psdImport.filterMode=c.input.filterMode;
                            psdImport.mipmapEnabled=c.input.mipmapCount>1;psdImport.SaveAndReimport();
                        }
                        var imported=AssetDatabase.LoadAssetAtPath<Texture2D>(psdPath);
                        if(!imported)throw new IOException(L("PSD 匯入失敗，未套用","PSDをインポートできなかったため適用しませんでした。"));
                        c.input=imported;
                    }
                recipe.channels=JsonUtility.FromJson<RecipeSnapshot>(JsonUtility.ToJson(new RecipeSnapshot{channels=g.channels})).channels;
                for(int i=0;i<g.channels.Length;i++){
                    recipe.channels[i].psdLayerTones=g.channels[i].psd?.SnapshotTones();
                    recipe.channels[i].psdLayerLevels=g.channels[i].psd?.SnapshotLevels();
                }
                }finally{foreach(var c in g.channels)c.input=savedInputs[c.number];}
                AssetDatabase.CreateAsset(recipe,draft);
                foreach(var c in g.channels)foreach(var e in c.edits)if(e.paint&&(e.canvas||e.ink)){
                    var image=Read(e.canvas?(Texture)e.canvas:e.ink);image.name="Main"+(c.number+1)+" "+e.title;
                    try{AssetDatabase.AddObjectToAsset(image,recipe);}
                    catch{DestroyImmediate(image);throw;}
                    recipe.channels[c.number].edits[c.edits.IndexOf(e)].ink=image;
                }
                EditorUtility.SetDirty(recipe);AssetDatabase.SaveAssetIfDirty(recipe);
                string path=dir+"/Color.mat";
                AssetDatabase.CreateAsset(copy,path);
                if(!AssetDatabase.Contains(copy)||!AssetDatabase.Contains(recipe))throw new IOException(L("資產建立失敗","アセットの作成に失敗しました。"));
                if(!Matches(g))throw new Exception(L("目標已變更，未套用","対象が変わったため適用できませんでした。"));
                committed=true;
                Restore(g);
                var mats=mesh.sharedMaterials;
                foreach(int i in g.slots)mats[i]=copy;
                Undo.RecordObject(mesh,"PhotoCraft");mesh.sharedMaterials=mats;
                PrefabUtility.RecordPrefabInstancePropertyModifications(mesh);
                liltoon_MCR.MacaronMaterialEvents.Notify(mesh,g.original,copy);
                foreach(var c in g.channels)c.Clear();
                ReleaseCanvas();g.Init(copy);g.dirty=false;g.tab=0;focus=null;ClearUndo();
                message=L("已套用   ","適用しました   ")+path;
                EditorGUIUtility.PingObject(copy);
            }finally{
                if(!AssetDatabase.Contains(copy))DestroyImmediate(copy);
                if(!AssetDatabase.Contains(recipe))DestroyImmediate(recipe);
                if(!committed&&AssetDatabase.IsValidFolder(dir))AssetDatabase.DeleteAsset(dir);
            }
        }
        void Reopen(Group g){
            string assetPath=AssetDatabase.GetAssetPath(g.original);
            if(string.IsNullOrEmpty(assetPath))throw new Exception(L("此材質沒有同目錄的 Layers.asset。","マテリアルと同じフォルダーに Layers.asset がありません。"));
            string path=Path.GetDirectoryName(assetPath).Replace('\\','/')+"/Layers.asset";
            var draft=AssetDatabase.LoadAssetAtPath<ColorRecipe>(path);
            if(!draft||!draft.start)throw new Exception(L("此材質沒有同目錄的 Layers.asset。","マテリアルと同じフォルダーに Layers.asset がありません。"));
            if(g.dirty&&!EditorUtility.DisplayDialog(L("開啟編輯稿","編集データを開く"),L("取代此組尚未儲存的編輯？","このマテリアルの未保存の変更を破棄しますか？"),L("開啟","開く"),L("取消","キャンセル")))return;
            var tmp=Instantiate(draft);
            Restore(g);foreach(var c in g.channels)c.Clear();
            ReleaseCanvas();focus=null;ClearUndo();g.source=tmp.start;g.channels=tmp.channels;DestroyImmediate(tmp);
            foreach(var c in g.channels){c.Index();c.Render(Fx,g.original.HasProperty(c.hsvg));}
            g.dirty=true;RefreshCanvas(g.channels[g.tab],g.original);Preview(g);
        }
    }
}