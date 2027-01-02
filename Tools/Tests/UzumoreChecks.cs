// Copy to Assets/Editor of a disposable lilMCR project. Run -batchmode -force-d3d11 -executeMethod UzumoreChecks.Run
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

public static class UzumoreChecks
{
    const int Size = 192;
    static Camera cam;
    static Texture2D read;
    static Material coat, body;
    static MeshFilter outside, inside;
    static int failures;
    static string folder;
    static void Require(bool ok, string reason)
    {
        if (!ok) { failures++; Debug.LogError("UZTEST FAIL " + reason); }
    }

    // Both sheets cover the entire central field of view. They are parallel in object space.
    static Mesh Sheet(int cuts, float halfDepth, float offset, float radius)
    {
        var mesh = new Mesh();
        var v = new Vector3[(cuts+1)*2];
        var tri = new int[6*cuts];
        for (int i=0; i<=cuts; i++)
        {
            float t = 2f*i/cuts - 1f;
            v[i*2] = new Vector3(t*radius, -radius, offset + t*halfDepth);
            v[i*2+1] = v[i*2]+Vector3.up*(2*radius);
            if (i == cuts) continue;
            int j=2*i, k=6*i;
            tri[k]=j; tri[k+1]=j+1; tri[k+2]=j+2;
            tri[k+3]=j+2; tri[k+4]=j+1; tri[k+5]=j+3;
        }
        mesh.vertices=v; mesh.triangles=tri; mesh.RecalculateNormals();
        // Like a full garment that extends into view, keep both renderers in the frustum.
        // An entirely offscreen quad would otherwise be CPU-culled before the vertex shader runs.
        mesh.bounds=new Bounds(Vector3.zero,Vector3.one);
        return mesh;
    }
    static MeshFilter Layer(string name, Color tint, float bias, out Material mat)
    {
        var go=new GameObject(name);
        var sh=AssetDatabase.LoadAssetAtPath<Shader>("Assets/!Macaron_edit/lilMCR/lts.lilcontainer");
        mat=new Material(sh);
        mat.SetFloat("_AsUnlit",1);
        mat.SetFloat("_Cull",0);
        mat.SetFloat("_ZWrite",1);
        mat.SetFloat("_MCR_AdjActive",1);
        mat.SetFloat("_MCR_UzuEnable",1);
        mat.SetFloat("_MCR_UzuAmount",.15f);
        mat.SetFloat("_MCR_UzuBrightness",1);
        mat.SetFloat("_MCR_UzuBias",bias);
        mat.SetFloat("_MCR_UzuBackReject",0);
        mat.SetColor("_Color",tint);
        go.AddComponent<MeshRenderer>().sharedMaterial=mat;
        return go.AddComponent<MeshFilter>();
    }
    static void Sheets(int outer, int inner, float slope, float depth, float gap=.002f)
    {
        if (outside.sharedMesh) Object.DestroyImmediate(outside.sharedMesh);
        if (inside.sharedMesh) Object.DestroyImmediate(inside.sharedMesh);
        // Increase the extent only for distant views where the original 16 cm patch leaves the frustum corners bare.
        float radius=Mathf.Max(.08f,(depth+gap+slope)*.6f);
        outside.sharedMesh=Sheet(outer,slope,depth,radius);
        inside.sharedMesh=Sheet(inner,slope,depth+gap,radius);
    }
    static int Measure(string name, bool mustCover=true)
    {
        var prev=RenderTexture.active;
        cam.Render();
        RenderTexture.active=cam.targetTexture;
        read.ReadPixels(new Rect(0,0,Size,Size),0,0);
        RenderTexture.active=prev;
        int green=0, red=0;
        var colors=read.GetPixels32();
        foreach (var c in colors)
        {
            if (c.g>c.r*2 && c.g>c.b*2) green++;
            if (c.r>c.g*2 && c.r>c.b*2) red++;
        }
        if (!name.StartsWith("sweep-") || green!=Size*Size)
            File.WriteAllBytes(Path.Combine(folder,name+".png"),read.EncodeToPNG());
        Debug.Log($"UZTEST {name} outer={green} inner={red} other={Size*Size-green-red} center={colors[Size*Size/2+Size/2]}");
        if (mustCover) Require(green==Size*Size,name);
        return red;
    }
    static void Compile()
    {
        var sh=AssetDatabase.LoadAssetAtPath<Shader>("Assets/!Macaron_edit/lilMCR/ltspass_opaque.lilcontainer");
        var sub=ShaderUtil.GetShaderData(sh).GetSubshader(0);
        for (int i=0; i<sub.PassCount; i++)
        {
            var pass=sub.GetPass(i);
            foreach (var kw in i==0? new[]{"DIRECTIONAL","DIRECTIONAL _MCR_INDENT_ON _MCR_MASKS_ON"}:new[]{""})
            foreach (var stage in new[]{ShaderType.Vertex,ShaderType.Fragment})
            {
                var r=pass.CompileVariant(stage,kw.Length==0?new string[0]:kw.Split(' '),ShaderCompilerPlatform.D3D,BuildTarget.StandaloneWindows64);
                string key=i+"_"+pass.Name+"_"+stage+"_"+kw.Replace(' ','_');
                Require(r.Success,key+" "+string.Join(" ",r.Messages.Select(m=>m.message)));
                if (r.Success) File.WriteAllBytes(Path.Combine(folder,key+".bin"),r.ShaderData);
            }
        }
    }
    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable project only");
        try
        {
            Debug.Log("UZTEST "+Application.unityVersion+" "+SystemInfo.graphicsDeviceType+" "+SystemInfo.graphicsDeviceName);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            folder=Path.GetFullPath("Library/UzumoreResults");
            Directory.CreateDirectory(folder);
            cam=new GameObject("perspective").AddComponent<Camera>();
            cam.enabled=false; cam.fieldOfView=60; cam.farClipPlane=10; cam.nearClipPlane=.01f;
            cam.clearFlags=CameraClearFlags.SolidColor; cam.backgroundColor=Color.blue;
            cam.renderingPath=RenderingPath.Forward; cam.allowHDR=false; cam.allowMSAA=false;
            cam.targetTexture=new RenderTexture(Size,Size,24,RenderTextureFormat.ARGB32);
            read=new Texture2D(Size,Size,TextureFormat.RGBA32,false);
            outside=Layer("Coat",Color.green,.0015f,out coat);
            inside=Layer("Body",Color.red,.002f,out body);
            Sheets(16,16,.02f,0);
            Measure("equal");
            Sheets(1,16,.02f,0);
            Measure("coarse");
            coat.renderQueue=2001; body.renderQueue=2000;
            Measure("reversed");
            coat.renderQueue=2000;
            outside.gameObject.SetActive(false);
            Require(Measure("body-only",false)==Size*Size,"inner reference");
            outside.gameObject.SetActive(true);
            Sheets(1,16,.02f,.08f);
            Measure("far");
            Sheets(1,16,0,-.02f);
            Measure("inside");
            coat.SetFloat("_MCR_UzuEnable",0);
            Require(Measure("disabled",false)==Size*Size,"disabled");
            coat.SetFloat("_MCR_UzuEnable",1);
            coat.SetFloat("_MCR_UzuIsLocal",1);
            Require(Measure("own",false)==Size*Size,"own");
            coat.SetFloat("_MCR_UzuSelf",1);
            Measure("own-enabled");
            coat.SetFloat("_MCR_UzuIsLocal",0);
            coat.SetFloat("_MCR_UzuSelf",0);
            coat.SetFloat("_MCR_UzuAmount",.06f);
            body.SetFloat("_MCR_UzuAmount",.06f);
            Measure("short");
            coat.SetFloat("_MCR_UzuAmount",.15f);
            body.SetFloat("_MCR_UzuAmount",.15f);
            coat.EnableKeyword("_MCR_MASKS_ON");
            coat.SetFloat("_MCR_UzuMaskAmount",1);
            coat.SetTexture("_MCR_UzuMask",Texture2D.blackTexture);
            Require(Measure("black-mask",false)==Size*Size,"black mask");
            coat.SetTexture("_MCR_UzuMask",Texture2D.whiteTexture);
            Measure("white-mask");
            coat.DisableKeyword("_MCR_MASKS_ON");
            coat.SetFloat("_MCR_AdjActive",0);
            Require(Measure("menu-off",false)==Size*Size,"menu off");
            coat.SetFloat("_MCR_AdjActive",1);
            coat.SetVector("_MCR_AvatarBasisZ",new Vector4(0,0,1,0));
            coat.SetFloat("_MCR_UzuBackReject",1);
            Require(Measure("back-reject",false)==Size*Size,"back reject");
            coat.SetFloat("_MCR_UzuBackReject",0);
            cam.orthographic=true; cam.orthographicSize=.04f;
            Measure("ortho",false);
            Require(read.GetPixels32().All(c=>c.b>200),"orthographic camera");
            cam.orthographic=false;
            Sheets(1,16,0,-.16f);
            Measure("rear",false);
            Require(read.GetPixels32().All(c=>c.b>200),"outside reach");
            foreach(int offset in new[]{-20,-10,-5,0})
            {
                Sheets(1,16,.02f,offset*.001f);
                foreach (float bias in new[]{0f,.001f,.0015f,.002f,.01f})
                {
                    coat.SetFloat("_MCR_UzuBias",bias);
                    body.SetFloat("_MCR_UzuBias",bias);
                    Measure("same-layer-"+Mathf.RoundToInt(bias*10000)+"-"+offset);
                }
            }
            // Camera motion and translation must not introduce a world-origin or world-Z dependency.
            coat.SetFloat("_MCR_UzuBias",.0015f);
            body.SetFloat("_MCR_UzuBias",.002f);
            foreach(var tr in new[]{cam.transform,outside.transform,inside.transform})
                tr.SetPositionAndRotation(new Vector3(1.8f,1.3f,-3),Quaternion.Euler(30,60,12));
            Measure("tilted");
            foreach(var tr in new[]{cam.transform,outside.transform,inside.transform})
                tr.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
            foreach(float near in new[]{.01f,.03f,.05f})
            {
                cam.nearClipPlane=near;
                foreach (int layer in new[]{0,1})
                {
                    coat.SetFloat("_MCR_UzuBias",.001f+layer*.0005f);
                    body.SetFloat("_MCR_UzuBias",.0015f+layer*.0005f);
                    for(int depth=-10;depth<=135;depth+=5)
                    {
                        Sheets(1,16,.02f,depth*.001f);
                        Measure("sweep-"+layer+"-"+Mathf.RoundToInt(near*1000)+"-"+depth);
                    }
                }
            }
            Compile();
        }
        catch(Exception e) { failures++; Debug.LogError("UZTEST "+e); }
        Debug.Log("UZTEST failures="+failures);
        EditorApplication.Exit(failures==0?0:1);
    }
}
