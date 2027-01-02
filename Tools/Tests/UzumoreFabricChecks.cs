using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

// In a disposable Unity 2022.3 project copy to Assets/Editor and run with
// -batchmode -force-d3d11 -executeMethod UzumoreFabricChecks.Run.
// No reference shader is needed. Optionally add an isolated copy of the previous shader
// at Assets/OriginalUzu with a unique ShaderName and use -uzuReference for paired captures.
public static class UzumoreFabricChecks
{
    const int W=720,H=496;
    static string dst;
    static Camera cam;
    static Texture2D read;
    static float Wrap(float x,float period) => Mathf.Abs(x-period*Mathf.Round(x/period));
    static Color C(int r,int g,int b) => new Color32((byte)r,(byte)g,(byte)b,255);
    static Texture2D Fabric(bool inner)
    {
        int N=1024;
        var tex=new Texture2D(N,N,TextureFormat.RGBA32,true);
        tex.wrapMode=TextureWrapMode.Repeat;tex.anisoLevel=8;tex.filterMode=FilterMode.Trilinear;
        Color32[] pixels=new Color32[N*N];
        for(int j=0;j<N;j++)
        for(int i=0;i<N;i++)
        {
            float x=(i+.5f)/N*80-40,y=(j+.5f)/N*80-40;
            float thread=1+.055f*Mathf.Cos(i*1.5707963f)*Mathf.Cos(j*1.5707963f)+.032f*Mathf.Cos((i+j)*.78539816f);
            Color c;
            if(inner)
            {
                c=C(220,74,78);
                float u=Wrap(x+5*Mathf.Floor(y/5+.5f),10),v=Wrap(y,5);
                if(u*u+v*v<.66f)c=C(255,218,183);
                if(Wrap(x-y,10)<.13f)c=Color.Lerp(c,C(136,41,60),.32f);
            }
            else
            {
                c=C(30,57,91);
                float a=Wrap(x,20), b=Wrap(y,20);
                if(a<4)c=Color.Lerp(c,C(70,138,156),.62f);
                if(b<4)c=Color.Lerp(c,C(78,157,171),.54f);
                if(a<.50f||b<.50f)c=C(210,233,211);
                if(Mathf.Abs(a-1.1f)<.14f||Mathf.Abs(b-1.1f)<.14f)c=C(160,197,201);
                if(a>9.8f||b>9.8f)c=C(239,173,91);
                float d=Wrap(x+5,80);
                if(d<3.6f)c=C(22,42,67);
                if(d<3.1f)c=C(37,68,100);
                if(Mathf.Abs(d-2.22f)<.18f && Wrap(y,2.5f)<.83f)c=C(245,206,145);
                if(d<.3f)c=C(16,37,52);
                else if(d<.6f)c=C(75,106,125);
            }
            c*=thread;c.a=1;pixels[j*N+i]=c;
        }
        tex.SetPixels32(pixels);tex.Apply(true,false);return tex;
    }
    static Mesh Surface(bool inner,int style)
    {
        // Split the exact same triangles 16 ways per edge on the lining. Its only
        // geometric difference is a 2 mm translation away from the camera.
        int n=inner?16:1;
        var v=new List<Vector3>();var idx=new List<int>();var uv=new List<Vector2>();
        Vector3 Node(int i,int j)
        {
            float x=(i-.5f)*.040f,y=(j-.5f)*.036f;
            float d=((i&1)==0?-.019f:.019f);
            if(style==1)d=((i+j)&1)==0?-.018f:.018f;
            if(style==2)d=((i&1)==0?-.013f:.013f)+((j&1)==0?-.007f:.007f);
            if(style==3)d=0.25f*x;
            return new Vector3(x,y,d);
        }
        void Tri(Vector3 a,Vector3 b,Vector3 c)
        {
            for(int y=0;y<=n;y++)
            {
                int len=n+1-y;
                for(int x=0;x<len;x++)
                {
                    Vector3 p=a+(b-a)*(x/(float)n)+(c-a)*(y/(float)n);
                    int k=v.Count;
                    if(x<len-1)
                    {
                        idx.Add(k);idx.Add(k+1);idx.Add(k+len);
                        if(x<len-2){idx.Add(k+1);idx.Add(k+len+1);idx.Add(k+len);}
                    }
                    v.Add(p+Vector3.forward*(inner?.002f:0));
                    uv.Add(new Vector2(.5f+p.x/.08f,.5f+p.y/.08f));
                }
            }
        }
        for(int j=-4;j<=4;j++)for(int i=-4;i<=4;i++)
        {
            var a=Node(i,j);var b=Node(i,j+1);var c=Node(i+1,j);var d=Node(i+1,j+1);
            Tri(a,b,c);Tri(c,b,d);
        }
        var m=new Mesh();m.SetVertices(v);m.SetUVs(0,uv);m.SetTriangles(idx,0);
        m.RecalculateNormals();m.RecalculateTangents();m.bounds=new Bounds(Vector3.zero,Vector3.one);
        return m;
    }
    static Material Mat(string path,bool inner)
    {
        var sh=AssetDatabase.LoadAssetAtPath<Shader>("Assets/"+path+"/lts.lilcontainer");
        var m=new Material(sh);
        m.SetFloat("_AsUnlit",.74f);m.SetFloat("_Cull",0);m.SetFloat("_ZWrite",1);m.SetFloat("_MCR_AdjActive",1);
        m.SetFloat("_MCR_UzuEnable",1);m.SetFloat("_MCR_UzuAmount",.15f);m.SetFloat("_MCR_UzuBrightness",1);
        m.SetFloat("_MCR_UzuBias",inner?.002f:.0015f);m.SetFloat("_MCR_UzuBackReject",0);
        return m;
    }
    static Color32[] Render()
    {
        var prev=RenderTexture.active;cam.Render();RenderTexture.active=cam.targetTexture;
        read.ReadPixels(new Rect(0,0,W,H),0,0);RenderTexture.active=prev;
        return read.GetPixels32();
    }
    public static void Run()
    {
        if(!Application.isBatchMode)throw new Exception();
        try
        {
            bool paired=Array.IndexOf(Environment.GetCommandLineArgs(),"-uzuReference")>=0;
            dst=Path.GetFullPath("Library/UzumoreFabric");Directory.CreateDirectory(dst);
            int failed=0, measured=0;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            cam=new GameObject("cam").AddComponent<Camera>();cam.enabled=false;
            cam.fieldOfView=60;cam.aspect=W/(float)H;cam.farClipPlane=10;
            cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=Color.black;
            cam.renderingPath=RenderingPath.Forward;cam.allowHDR=false;cam.allowMSAA=false;
            cam.targetTexture=new RenderTexture(W,H,24,RenderTextureFormat.ARGB32);
            read=new Texture2D(W,H,TextureFormat.RGBA32,false);
            var sun=new GameObject("key").AddComponent<Light>();sun.type=LightType.Directional;
            sun.transform.rotation=Quaternion.Euler(22,35,0);sun.intensity=1.05f;
            var fab=new[]{Fabric(false),Fabric(true)};
            var materials=new Material[2,2];
            var layers=new MeshRenderer[2];
            for(int i=0;i<2;i++){
                var go=new GameObject(i==0?"outer":"lining");
                go.transform.rotation=Quaternion.AngleAxis(-19,Vector3.forward);
                go.AddComponent<MeshFilter>();layers[i]=go.AddComponent<MeshRenderer>();
                if(paired) materials[0,i]=Mat("OriginalUzu",i==1);
                materials[1,i]=Mat("!Macaron_edit/lilMCR",i==1);
            }
            Debug.Log("FABRIC "+SystemInfo.graphicsDeviceType+" "+materials[1,0].shader.name);
            var single=new Texture2D(W,H,TextureFormat.RGBA32,false);
            var pair=paired?new Texture2D(W*2+8,H,TextureFormat.RGBA32,false):null;
            for(int kind=0;kind<4;kind++)
            {
                for(int i=0;i<2;i++)layers[i].GetComponent<MeshFilter>().sharedMesh=Surface(i==1,kind);
                foreach(int near in new[]{30,50,10})
                {
                    cam.nearClipPlane=near*.001f;
                    foreach(int delta in new[]{-10,-5,0,5,10,15,20,25,70})
                    {
                        if(delta==70&&near!=30)continue;
                        int depth=delta+near;
                        string key="form"+kind+"_n"+near+"_z"+depth;
                        cam.transform.position=new Vector3(.003f,.002f,-depth*.001f);
                        var leaks=new int[2];var miss=new int[2];
                        for(int pass=paired?0:1;pass<2;pass++)
                        {
                            for(int i=0;i<2;i++){
                                var mat=materials[pass,i];layers[i].sharedMaterial=mat;
                                mat.SetTexture("_MainTex",Texture2D.whiteTexture);
                                mat.SetColor("_Color",i==1?Color.red:Color.green);
                            }
                            // Count visibility with solid IDs, independent of fabric colour and stitching.
                            foreach(var p in Render()){
                                if(p.r>2*p.g && p.r>2*p.b) leaks[pass]++;
                                else if(!(p.g>2*p.r && p.g>2*p.b))miss[pass]++;
                            }
                            for(int i=0;i<2;i++){
                                materials[pass,i].SetTexture("_MainTex",fab[i]);
                                materials[pass,i].SetColor("_Color",Color.white);
                            }
                            var pixels=Render();
                            single.SetPixels32(pixels);if(paired)pair.SetPixels32(pass*(W+8),0,W,H,pixels);
                            File.WriteAllBytes(Path.Combine(dst,key+(pass==0?"_A.png":"_B.png")),single.EncodeToPNG());
                        }
                        if(paired) File.WriteAllBytes(Path.Combine(dst,key+".png"),pair.EncodeToPNG());
                        measured++;
                        if(leaks[1]!=0 || miss[1]!=0 || (paired && miss[0]!=0))failed++;
                        if(!paired) Debug.Log($"FABRIC {key} red={leaks[1]} missing={miss[1]}");
                        else Debug.Log($"FABRIC {key} red={leaks[0]}->{leaks[1]} missing={miss[0]}/{miss[1]}");
                    }
                }
            }
            Debug.Log($"FABRIC RESULT measured={measured} failed={failed}");
            EditorApplication.Exit(measured==100 && failed==0?0:1);
        }catch(Exception ex){ Debug.LogError("FABRIC FAIL "+ex); EditorApplication.Exit(1); }
    }
}
