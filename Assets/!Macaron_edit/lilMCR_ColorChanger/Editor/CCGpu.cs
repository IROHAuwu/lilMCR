using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace liltoon_MCR.ColorChanger
{
    public class CCUvMesh
    {
        public readonly List<Vector3> uv = new List<Vector3>();
        public readonly List<Vector4> attrA = new List<Vector4>();
        public readonly List<Vector4> attrB = new List<Vector4>();
        public readonly List<int> tris = new List<int>();
        // Copies of triangles that reach over the texture border, moved to where a repeating texture shows them.
        public readonly List<int> wrapped = new List<int>();

        public bool Empty { get { return tris.Count == 0; } }
        public bool Wraps { get { return wrapped.Count > 0; } }

        public void Add(CCUvMesh other)
        {
            int baseIndex = uv.Count;
            uv.AddRange(other.uv);
            attrA.AddRange(other.attrA);
            attrB.AddRange(other.attrB);
            for(int i = 0; i < other.tris.Count; i++) tris.Add(other.tris[i] + baseIndex);
            for(int i = 0; i < other.wrapped.Count; i++) wrapped.Add(other.wrapped[i] + baseIndex);
        }

        // The wrapped copies come first: a triangle that really lies on a texel is drawn over them.
        public Mesh ToMesh(bool wrap = false)
        {
            var m = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(uv);
            m.SetUVs(1, attrA);
            m.SetUVs(2, attrB);
            if(wrap && Wraps)
            {
                var all = new List<int>(wrapped.Count + tris.Count);
                all.AddRange(wrapped);
                all.AddRange(tris);
                m.SetTriangles(all, 0, false);
            }
            else m.SetTriangles(tris, 0, false);
            m.bounds = new Bounds(new Vector3(0.5f, 0.5f, 0f), new Vector3(4f, 4f, 4f));
            return m;
        }
    }

    public static class CCGpu
    {
        public const int PassRasterA = 0, PassRasterB = 1, PassDilate = 2, PassPalette = 3, PassTransfer = 4,
            PassHair = 5, PassIris = 6, PassMask = 7, PassDecode = 8, PassLayer = 9, PassVisible = 10;

        public const string ShaderName = "Hidden/lilMCR/ColorChanger";
        static Material material;
        static int flipY = -1;

        static CCGpu()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
        }

        static void Cleanup()
        {
            if(material != null)
            {
                UnityEngine.Object.DestroyImmediate(material);
                material = null;
            }
        }

        public static Material Mat
        {
            get
            {
                if(material == null)
                {
                    Shader s = Shader.Find(ShaderName);
                    if(s == null) throw new InvalidOperationException("[lilMCR Color Changer] shader not found: " + ShaderName);
                    material = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
                }
                return material;
            }
        }

        public static RenderTexture NewColorRT(int w, int h)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                hideFlags = HideFlags.HideAndDontSave,
                useMipMap = true,
                autoGenerateMips = true,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4,
            };
            rt.Create();
            return rt;
        }

        public static RenderTexture NewMaskRT(int w, int h)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { hideFlags = HideFlags.HideAndDontSave };
            rt.Create();
            return rt;
        }

        public static RenderTexture NewDataRT(int w, int h, bool point = false)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = point ? FilterMode.Point : FilterMode.Bilinear,
            };
            rt.Create();
            return rt;
        }

        public static void Release(RenderTexture rt)
        {
            if(rt == null) return;
            if(RenderTexture.active == rt) RenderTexture.active = null;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
        }

        public static void Clear(RenderTexture rt, Color c)
        {
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(true, true, c);
            RenderTexture.active = prev;
        }

        public static void Raster(CCUvMesh src, RenderTexture rt, bool attributesB, bool wrap = false)
        {
            Clear(rt, new Color(0, 0, 0, 0));
            if(src == null || src.Empty) return;
            Mesh mesh = src.ToMesh(wrap);
            RenderTexture prev = RenderTexture.active;
            bool pushed = false;
            try
            {
                Material m = Mat;
                m.SetFloat("_FlipY", FlipY ? 1f : 0f);
                RenderTexture.active = rt;
                GL.PushMatrix();
                pushed = true;
                GL.LoadIdentity();
                m.SetPass(attributesB ? PassRasterB : PassRasterA);
                Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
            }
            finally
            {
                if(pushed) GL.PopMatrix();
                RenderTexture.active = prev;
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        public static void Dilate(RenderTexture rt, int iterations, bool average)
        {
            if(iterations <= 0) return;
            RenderTexture prev = RenderTexture.active;
            RenderTexture tmp = RenderTexture.GetTemporary(rt.descriptor);
            FilterMode keep = rt.filterMode;
            try
            {
                tmp.filterMode = FilterMode.Point;
                tmp.wrapMode = rt.wrapMode;
                rt.filterMode = FilterMode.Point;
                Material m = Mat;
                m.SetFloat("_Average", average ? 1f : 0f);
                RenderTexture source = rt, destination = tmp;
                for(int i = 0; i < iterations; i++)
                {
                    Graphics.Blit(source, destination, m, PassDilate);
                    RenderTexture swap = source;
                    source = destination;
                    destination = swap;
                }
                if(source != rt) Graphics.Blit(source, rt);
            }
            finally
            {
                rt.filterMode = keep;
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(tmp);
            }
        }

        public static Texture2D ReadBack(RenderTexture rt, bool linear, bool mips = false)
        {
            var tex = new Texture2D(rt.width, rt.height, rt.format == RenderTextureFormat.ARGBHalf ? TextureFormat.RGBAHalf : TextureFormat.RGBA32, mips, linear)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            RenderTexture prev = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                tex.Apply(mips);
                return tex;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(tex);
                throw;
            }
            finally
            {
                RenderTexture.active = prev;
            }
        }

        public static Color[] ReadColors(Texture src, int w, int h)
        {
            RenderTexture prev = RenderTexture.active;
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D t = null;
            try
            {
                Graphics.Blit(src, rt);
                t = ReadBack(rt, false);
                return t.GetPixels();
            }
            finally
            {
                if(t != null) UnityEngine.Object.DestroyImmediate(t);
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        public static Color[] ReadData(RenderTexture rt)
        {
            Texture2D t = ReadBack(rt, true);
            try { return t.GetPixels(); }
            finally { UnityEngine.Object.DestroyImmediate(t); }
        }

        public static bool FlipY
        {
            get
            {
                if(flipY >= 0) return flipY == 1;
                flipY = 0;
                var probe = new CCUvMesh();
                probe.uv.Add(new Vector3(0f, 0f, 0f)); probe.uv.Add(new Vector3(1f, 0f, 0f)); probe.uv.Add(new Vector3(0f, 0.3f, 0f));
                for(int i = 0; i < 3; i++) { probe.attrA.Add(Vector4.one); probe.attrB.Add(Vector4.one); }
                probe.tris.Add(0); probe.tris.Add(1); probe.tris.Add(2);
                RenderTexture rt = NewDataRT(16, 16, true);
                Raster(probe, rt, false);
                Texture2D t = ReadBack(rt, true);
                bool lowerHit = t.GetPixelBilinear(0.1f, 0.06f).a > 0.5f;
                bool upperHit = t.GetPixelBilinear(0.1f, 0.94f).a > 0.5f;
                UnityEngine.Object.DestroyImmediate(t);
                Release(rt);
                flipY = (!lowerHit && upperHit) ? 1 : 0;
                return flipY == 1;
            }
        }

        public static Vector2Int OutputSize(Texture src)
        {
            int w = Mathf.Clamp(src.width, 4, 4096), h = Mathf.Clamp(src.height, 4, 4096);
            return new Vector2Int(w, h);
        }

        public static Texture2D Bake(RenderTexture rt, string name, bool hasAlpha)
        {
            return FinishBake(ReadBack(rt, false, true), rt, name, hasAlpha);
        }

        public static Texture2D BakeAutoAlpha(RenderTexture rt, string name)
        {
            Texture2D tex = ReadBack(rt, false, true);
            try
            {
                return FinishBake(tex, rt, name, HasBaseMipAlpha(tex));
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(tex);
                throw;
            }
        }

        private static bool HasBaseMipAlpha(Texture2D tex)
        {
            // Scan the uncompressed base mip, matching the original non-mipmapped probe.
            if(tex.format == TextureFormat.RGBA32)
            {
                var pixels = tex.GetPixelData<Color32>(0);
                for(int i = 0; i < pixels.Length; i++) if(pixels[i].a < 253) return true;
            }
            else
            {
                var pixels = tex.GetPixels(0);
                for(int i = 0; i < pixels.Length; i++) if(pixels[i].a < 0.99f) return true;
            }
            return false;
        }

        private static Texture2D FinishBake(Texture2D tex, RenderTexture rt, string name, bool hasAlpha)
        {
            tex.name = name;
            tex.hideFlags = HideFlags.None;
            tex.wrapModeU = rt.wrapModeU;
            tex.wrapModeV = rt.wrapModeV;
            tex.wrapModeW = rt.wrapModeW;
            tex.filterMode = rt.filterMode;
            tex.anisoLevel = 4;
            BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
            TextureFormat fmt;
            if(target == BuildTarget.Android || target == BuildTarget.iOS) fmt = TextureFormat.ASTC_6x6;
            else fmt = hasAlpha ? TextureFormat.DXT5 : TextureFormat.DXT1;
            if(tex.width % 4 == 0 && tex.height % 4 == 0)
                EditorUtility.CompressTexture(tex, fmt, TextureCompressionQuality.Normal);
            SetBuildFlags(tex);
            return tex;
        }

        // Streamed mip maps, and no second copy of the pixels in main memory: the flags of an imported texture.
        // Set on the serialized object, so that the pixels stay with the texture until the build saves it.
        static void SetBuildFlags(Texture2D tex)
        {
            using(var so = new SerializedObject(tex))
            {
                SerializedProperty streaming = so.FindProperty("m_StreamingMipmaps"), readable = so.FindProperty("m_IsReadable");
                if(streaming != null) streaming.boolValue = true;
                if(readable != null) readable.boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        public static bool HasAlpha(Texture2D tex)
        {
            Color[] px = tex.GetPixels(tex.mipmapCount > 2 ? 2 : 0);
            for(int i = 0; i < px.Length; i++) if(px[i].a < 0.99f) return true;
            return false;
        }
    }
}
