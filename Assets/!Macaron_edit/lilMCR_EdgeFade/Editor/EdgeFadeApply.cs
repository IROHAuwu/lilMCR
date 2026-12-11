using System;
using System.Collections.Generic;
using System.IO;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace lilMCR.EdgeFade
{
    /// <summary>
    /// Apply: writes the generated mask (and the main texture when its background color was taken out) as PNG files and
    /// a transparent copy of the material under Assets/lilMCR/Generated/&lt;Avatar&gt;/EdgeFade, and puts the copy into the
    /// slot. The copy's import data remembers the original material, the selection and the settings, so the window can
    /// re-edit it, apply again (same files) or restore the original. Apply and Restore are undoable.
    /// </summary>
    internal static class EdgeFadeApply
    {
        [Serializable]
        internal sealed class AppliedInfo
        {
            public string tool = "lilMCR.EdgeFade";
            public string originalGuid;
            public long originalLocalId;
            public int triangleCount;
            public int[] triangles;
            public int[] edgeTriangles;
            public string settings;
        }

        internal static GameObject FindAvatarRoot(GameObject go)
        {
            if (go == null) return null;
            for (var t = go.transform; t != null; t = t.parent)
                foreach (var c in t.GetComponents<Component>())
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") return t.gameObject;
            var anim = go.GetComponentInParent<Animator>();
            return anim != null ? anim.gameObject : go.transform.root.gameObject;
        }

        internal static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer s) return s.sharedMesh;
            var f = r != null ? r.GetComponent<MeshFilter>() : null;
            return f != null ? f.sharedMesh : null;
        }

        public static string FolderFor(Renderer r)
        {
            var avatar = r != null ? FindAvatarRoot(r.gameObject) : null;
            string safe = avatar != null ? MacaronCore.SafeFileName(avatar.name) : "Avatar";
            return MacaronCore.GeneratedDir + "/" + safe + "/EdgeFade";
        }

        /// <summary>What Apply stored on a generated material, or null for any other material.</summary>
        public static AppliedInfo ReadInfo(Material m)
        {
            if (m == null) return null;
            string path = AssetDatabase.GetAssetPath(m);
            if (string.IsNullOrEmpty(path)) return null;
            var importer = AssetImporter.GetAtPath(path);
            if (importer == null || string.IsNullOrEmpty(importer.userData) || !importer.userData.Contains("lilMCR.EdgeFade")) return null;
            try { return JsonUtility.FromJson<AppliedInfo>(importer.userData); }
            catch { return null; }
        }

        public static Material LoadOriginal(AppliedInfo info)
        {
            if (info == null || string.IsNullOrEmpty(info.originalGuid)) return null;
            string path = AssetDatabase.GUIDToAssetPath(info.originalGuid);
            if (string.IsNullOrEmpty(path)) return null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is Material m && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out string _, out long id) && id == info.originalLocalId)
                    return m;
            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        public static bool Apply(EdgeFadeSettings settings, EdgeFadeTarget t, List<string> messages)
        {
            if (t == null || t.renderer == null) { messages.Add(EFText.T("沒有可以套用的對象。請先選取範圍。")); return false; }
            var mats = t.renderer.sharedMaterials;
            if (t.slot < 0 || t.slot >= mats.Length) return false;
            var source = EdgeFadeBaker.SourceMaterial(t, mats);
            if (source == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string srcGuid, out long srcId))
            {
                messages.Add(EFText.T("原本的材質不是專案中的檔案，無法套用。"));
                return false;
            }
            var job = settings.Clone();
            job.targets.Add(t);
            var result = EdgeFadeBaker.Build(job, MeshOf, r => r.sharedMaterials);
            messages.AddRange(result.warnings);
            if (result.outputs.Count == 0)
            {
                result.Destroy();
                messages.Add(EFText.T("沒有可以套用的對象。請先選取範圍。"));
                return false;
            }
            var o = result.outputs[0];
            string folder = FolderFor(t.renderer);
            try
            {
                MacaronCore.EnsureFolder(folder);
                string basePath = BasePath(folder, o, mats[t.slot]);
                AssetDatabase.StartAssetEditing();
                try
                {
                    if (o.mask != null) WritePng(o.mask, basePath + "_Mask.png", true);
                    if (o.main != null) WritePng(o.main, basePath + "_Main.png", false);
                }
                finally { AssetDatabase.StopAssetEditing(); }

                if (o.mask != null) o.material.SetTexture("_AlphaMask", Import(basePath + "_Mask.png", source.GetTexture("_MainTex"), true));
                if (o.main != null) o.material.SetTexture("_MainTex", Import(basePath + "_Main.png", source.GetTexture("_MainTex"), false));
                var mat = SaveMaterial(o.material, basePath + ".mat");
                var info = new AppliedInfo
                {
                    originalGuid = srcGuid,
                    originalLocalId = srcId,
                    triangleCount = t.triangleCount,
                    triangles = t.triangles,
                    edgeTriangles = t.edgeTriangles,
                    settings = JsonUtility.ToJson(settings),
                };
                var importer = AssetImporter.GetAtPath(basePath + ".mat");
                importer.userData = JsonUtility.ToJson(info);
                importer.SaveAndReimport();

                Undo.RecordObject(t.renderer, "lilMCR Edge Fade Apply");
                mats = t.renderer.sharedMaterials;
                mats[t.slot] = mat;
                t.renderer.sharedMaterials = mats;
                EditorUtility.SetDirty(t.renderer);
                t.originalMaterial = source;
                AssetDatabase.SaveAssets();
                messages.Insert(0, EFText.F("已套用。檔案儲存在 {0}", folder));
                return true;
            }
            finally { result.Destroy(); }
        }

        /// <summary>Puts the original material back into a slot that holds a generated one. Returns false when there is none.</summary>
        public static bool Restore(Renderer renderer, int slot)
        {
            if (renderer == null) return false;
            var mats = renderer.sharedMaterials;
            if (slot < 0 || slot >= mats.Length) return false;
            var original = LoadOriginal(ReadInfo(mats[slot]));
            if (original == null) return false;
            Undo.RecordObject(renderer, "lilMCR Edge Fade Restore");
            mats[slot] = original;
            renderer.sharedMaterials = mats;
            EditorUtility.SetDirty(renderer);
            return true;
        }

        static string BasePath(string folder, EdgeFadeOutput o, Material current)
        {
            // Applying again keeps the files of the first time.
            string p = current != null ? AssetDatabase.GetAssetPath(current) : null;
            if (!string.IsNullOrEmpty(p) && ReadInfo(current) != null && p.EndsWith(".mat")) return p.Substring(0, p.Length - 4);
            string name = MacaronCore.SafeFileName(o.source.name + "_EdgeFade");
            string basePath = folder + "/" + name;
            for (int i = 2; File.Exists(basePath + ".mat"); i++) basePath = folder + "/" + name + "_" + i;
            return basePath;
        }

        static void WritePng(Texture2D tex, string path, bool gray)
        {
            byte[] png;
            if (gray)
            {
                int w = tex.width, h = tex.height;
                var src = tex.GetPixelData<byte>(0);
                var px = new Color32[w * h];
                for (int i = 0; i < px.Length; i++) { byte v = src[i]; px[i] = new Color32(v, v, v, 255); }
                var tmp = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
                tmp.SetPixels32(px); tmp.Apply();
                png = tmp.EncodeToPNG();
                Object.DestroyImmediate(tmp);
            }
            else png = tex.EncodeToPNG();
            File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path);
        }

        static Texture2D Import(string path, Texture like, bool mask)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.mipmapEnabled = true;
                importer.streamingMipmaps = true;           // VRChat requires mip streaming on every texture
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                if (mask)
                {
                    importer.sRGBTexture = false;
                    importer.alphaSource = TextureImporterAlphaSource.None;
                    // Same wrap as the main texture it is sampled with (the preview mask clamps when there is none).
                    importer.wrapMode = like != null ? like.wrapMode : TextureWrapMode.Clamp;
                    importer.filterMode = FilterMode.Bilinear;
                }
                else
                {
                    var src = like != null ? AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(like)) as TextureImporter : null;
                    importer.sRGBTexture = src == null || src.sRGBTexture;
                    importer.alphaSource = TextureImporterAlphaSource.FromInput;
                    importer.alphaIsTransparency = false;
                    if (src != null) { importer.wrapMode = src.wrapMode; importer.filterMode = src.filterMode; importer.anisoLevel = src.anisoLevel; }
                }
                // Never smaller than the file: a texture that is not a power of two (1500 px) keeps its size (2048 cap).
                var size = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                importer.maxTextureSize = size != null ? Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(size.width, size.height)), 32, 8192) : 2048;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Material SaveMaterial(Material copy, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                existing.shader = copy.shader;
                existing.CopyPropertiesFromMaterial(copy);
                existing.shaderKeywords = copy.shaderKeywords;
                existing.renderQueue = copy.renderQueue;
                EditorUtility.SetDirty(existing);
                return existing;
            }
            var mat = new Material(copy) { name = Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
