using System;
using System.Collections.Generic;
using System.IO;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Built-in icon library (white 128 px icons in lilMCR_MenuStudio/Icons, tinted copies on demand), keyword
    /// suggestions by control name, and the thumbnail studio that renders an object of the avatar into an icon.
    /// Only icons a menu item really uses end up in the upload.
    /// </summary>
    internal static class MSIcons
    {
        public const string Prefix = "MS_Icon_";
        public const string OutFolder = MSEdit.AssetFolder + "/Icons";

        // icon key -> keywords (English / Chinese / Japanese, lower case)
        static readonly Dictionary<string, string[]> Keywords = new Dictionary<string, string[]>
        {
            { "Clothes", new[] { "cloth", "outfit", "shirt", "jacket", "coat", "dress", "top", "衣", "服", "外套", "上衣", "裙", "服装", "ジャケット", "コート", "トップス", "ワンピ" } },
            { "Hat", new[] { "hat", "cap", "hood", "帽", "ハット", "キャップ", "フード" } },
            { "Glasses", new[] { "glass", "megane", "眼鏡", "眼镜", "メガネ", "めがね", "サングラス" } },
            { "Hair", new[] { "hair", "bang", "髪", "髮", "头发", "ヘア", "前髪", "後ろ髪", "ツイン" } },
            { "Ear", new[] { "ear", "kemomimi", "耳", "獸耳", "ケモミミ", "けもみみ" } },
            { "Tail", new[] { "tail", "尾", "しっぽ", "尻尾", "テール" } },
            { "Wing", new[] { "wing", "羽", "翼", "翅", "ウィング", "はね" } },
            { "Shoes", new[] { "shoe", "boot", "sock", "heel", "鞋", "靴", "襪", "ブーツ", "ソックス", "ニーソ" } },
            { "Accessory", new[] { "accessor", "ring", "necklace", "earring", "choker", "ribbon", "飾", "項鍊", "耳環", "アクセ", "リボン", "チョーカー", "ピアス" } },
            { "Light", new[] { "light", "lamp", "glow", "燈", "灯", "光", "ライト" } },
            { "Effect", new[] { "effect", "particle", "sparkle", "fx", "特效", "效果", "エフェクト", "パーティクル", "キラキラ" } },
            { "Heart", new[] { "heart", "love", "愛", "心", "ハート" } },
            { "Face", new[] { "face", "expression", "emote", "smile", "表情", "臉", "顔", "かお", "エモート" } },
            { "Eye", new[] { "eye", "pupil", "眼", "目", "瞳", "アイ" } },
            { "Music", new[] { "music", "sound", "audio", "voice", "song", "音", "歌", "サウンド", "ボイス" } },
            { "Palette", new[] { "color", "colour", "hue", "tint", "顏色", "色", "カラー", "染" } },
            { "Gear", new[] { "setting", "option", "config", "system", "設定", "系統", "システム", "オプション" } },
            { "Reset", new[] { "reset", "default", "restore", "還原", "重置", "リセット", "デフォルト" } },
            { "Camera", new[] { "camera", "photo", "pic", "相機", "攝影", "カメラ", "撮影", "写真" } },
            { "Power", new[] { "power", "on/off", "enable", "toggle", "開關", "电源", "電源", "オンオフ" } },
            { "Folder", new[] { "folder", "menu", "group", "資料夾", "選單", "フォルダ", "メニュー" } },
        };

        static List<Texture2D> s_library;

        public static List<Texture2D> Library
        {
            get
            {
                if (s_library == null || s_library.Exists(t => t == null))
                {
                    s_library = new List<Texture2D>();
                    foreach (var guid in AssetDatabase.FindAssets(Prefix + " t:Texture2D"))
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        if (!Path.GetFileName(path).StartsWith(Prefix, StringComparison.Ordinal)) continue;
                        if (path.Replace('\\', '/').IndexOf("lilMCR_MenuStudio/Icons/", StringComparison.Ordinal) < 0) continue;   // not the tinted copies
                        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                        if (tex != null) s_library.Add(tex);
                    }
                    s_library.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                }
                return s_library;
            }
        }

        /// <summary>A library icon by its key (e.g. "Folder" for MS_Icon_Folder).</summary>
        public static Texture2D ByKey(string key)
        {
            foreach (var t in Library) if (t != null && t.name == Prefix + key) return t;
            return null;
        }

        static readonly Dictionary<string, Texture2D> s_ui = new Dictionary<string, Texture2D>();

        /// <summary>The wheel's own system icons (MS_UI_More, MS_UI_Back), drawn in VRChat's style.</summary>
        public static Texture2D UI(string name)
        {
            Texture2D t;
            if (s_ui.TryGetValue(name, out t) && t != null) return t;
            t = null;
            foreach (var guid in AssetDatabase.FindAssets("MS_UI_" + name + " t:Texture2D"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.Replace('\\', '/').IndexOf("lilMCR_MenuStudio/Icons/", StringComparison.Ordinal) < 0) continue;
                t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (t != null) break;
            }
            s_ui[name] = t;
            return t;
        }

        public static string KeyOf(Texture2D tex)
        {
            if (tex == null || !tex.name.StartsWith(Prefix, StringComparison.Ordinal)) return "";
            return tex.name.Substring(Prefix.Length);
        }

        /// <summary>Library icons whose keywords appear in the control's name, best first.</summary>
        public static List<Texture2D> Suggest(string controlName)
        {
            var result = new List<Texture2D>();
            if (string.IsNullOrEmpty(controlName)) return result;
            string n = MSEdit.PlainName(controlName).ToLowerInvariant();
            foreach (var tex in Library)
            {
                string[] words;
                if (!Keywords.TryGetValue(KeyOf(tex), out words)) continue;
                foreach (var w in words)
                    if (n.Contains(w)) { result.Add(tex); break; }
            }
            return result;
        }

        /// <summary>A colored copy of a white library icon (saved once per color under Assets/lilMCR/MenuStudio/Icons).</summary>
        public static Texture2D Tinted(Texture2D white, Color color)
        {
            if (white == null) return null;
            if (color == Color.white) return white;
            string hex = ColorUtility.ToHtmlStringRGB(color);
            MacaronCore.EnsureFolder(OutFolder);
            string path = OutFolder + "/" + white.name + "_" + hex + ".png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;
            Texture2D src = ReadableCopy(white);
            try
            {
                var px = src.GetPixels();
                for (int i = 0; i < px.Length; i++)
                {
                    var p = px[i];
                    px[i] = new Color(p.r * color.r, p.g * color.g, p.b * color.b, p.a);
                }
                src.SetPixels(px);
                src.Apply();
                File.WriteAllBytes(path, src.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(src);
            }
            AssetDatabase.ImportAsset(path);
            ConfigureIconImporter(path);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Uncompressed-alpha UI texture, 256 max (VRChat resizes menu icons to 256 anyway).</summary>
        static void ConfigureIconImporter(string path)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return;
            ti.textureType = TextureImporterType.Default;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.maxTextureSize = 256;
            ti.SaveAndReimport();
        }

        /// <summary>A readable CPU copy of any texture (through a render texture).</summary>
        static Texture2D ReadableCopy(Texture2D tex)
        {
            var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                copy.Apply();
                return copy;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Thumbnail studio

        struct CaptureItem
        {
            public Mesh mesh;
            public Matrix4x4 matrix;
            public Material[] materials;
        }

        static Bounds TransformBounds(Matrix4x4 m, Bounds b)
        {
            Vector3 center = m.MultiplyPoint3x4(b.center);
            Vector3 ext = b.extents;
            Vector3 axisX = m.MultiplyVector(new Vector3(ext.x, 0f, 0f));
            Vector3 axisY = m.MultiplyVector(new Vector3(0f, ext.y, 0f));
            Vector3 axisZ = m.MultiplyVector(new Vector3(0f, 0f, ext.z));
            Vector3 worldExt = new Vector3(
                Mathf.Abs(axisX.x) + Mathf.Abs(axisY.x) + Mathf.Abs(axisZ.x),
                Mathf.Abs(axisX.y) + Mathf.Abs(axisY.y) + Mathf.Abs(axisZ.y),
                Mathf.Abs(axisX.z) + Mathf.Abs(axisY.z) + Mathf.Abs(axisZ.z));
            return new Bounds(center, worldExt * 2f);
        }

        /// <summary>
        /// The renderers that show when the object itself is shown: clothing that is hidden in the scene still gets its icon,
        /// while the parts switched off inside it stay out.
        /// </summary>
        static Renderer[] VisibleRenderers(GameObject target)
        {
            if (target.activeInHierarchy) return target.GetComponentsInChildren<Renderer>(false);
            return Array.FindAll(target.GetComponentsInChildren<Renderer>(true), r =>
            {
                for (var t = r.transform; t != target.transform; t = t.parent)
                    if (!t.gameObject.activeSelf) return false;
                return true;
            });
        }

        /// <summary>
        /// Renders the renderers under an object (alone, on a transparent background) into a 128 px icon, from the
        /// front by default. yaw / pitch turn the camera around the object. Skinned meshes are baked in their current pose,
        /// sampling active NDMF preview proxies when present so Body Studio deformations appear accurately.
        /// </summary>
        public static Texture2D Capture(GameObject target, float yaw, float pitch, float zoom, string fileName)
        {
            if (target == null) return null;
            var renderers = VisibleRenderers(target);
            if (renderers.Length == 0) return null;
            const int size = 128;
            var pru = new PreviewRenderUtility();
            var baked = new List<Mesh>();
            var items = new List<CaptureItem>(renderers.Length);
            RenderTexture rt = null;
            RenderTexture prevActive = null;
            bool activeCaptured = false;
            Texture2D big = null;
            Texture2D small = null;
            Texture2D result = null;
            try
            {
                bool hasBounds = false;
                Bounds bounds = default;
                foreach (var r in renderers)
                {
                    if (r == null) continue;
                    Mesh sourceMesh = MacaronCore.GetRendererSharedMesh(r);
                    Renderer targetR;
                    Mesh targetMesh;
                    if (!MacaronCore.TryResolvePreviewGeometry(r, sourceMesh, out targetR, out targetMesh, allowAppendedVertices: true))
                        continue;
                    if (targetR == null || targetMesh == null) continue;

                    Mesh mesh;
                    Matrix4x4 matrix;
                    Bounds itemBounds;
                    var targetSmr = targetR as SkinnedMeshRenderer;
                    if (targetSmr != null)
                    {
                        mesh = new Mesh();
                        baked.Add(mesh);
                        targetSmr.BakeMesh(mesh);
                        if (mesh.vertexCount == 0) continue;
                        mesh.RecalculateBounds();
                        matrix = Matrix4x4.TRS(targetR.transform.position, targetR.transform.rotation, Vector3.one);
                        itemBounds = TransformBounds(matrix, mesh.bounds);
                    }
                    else
                    {
                        mesh = targetMesh;
                        if (mesh.vertexCount == 0) continue;
                        matrix = targetR.transform.localToWorldMatrix;
                        itemBounds = TransformBounds(matrix, mesh.bounds);
                    }

                    var mats = targetR.sharedMaterials;
                    if (mats == null || mats.Length == 0) mats = r.sharedMaterials;
                    if (mats == null || mats.Length == 0) continue;

                    if (!hasBounds) { bounds = itemBounds; hasBounds = true; }
                    else bounds.Encapsulate(itemBounds);

                    items.Add(new CaptureItem { mesh = mesh, matrix = matrix, materials = mats });
                }
                if (items.Count == 0 || !hasBounds) return null;

                float radius = Mathf.Max(bounds.extents.magnitude, 0.01f);

                var cam = pru.camera;
                pru.cameraFieldOfView = 30f;
                cam.fieldOfView = 30f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0, 0, 0, 0);
                cam.nearClipPlane = radius * 0.05f;
                cam.farClipPlane = radius * 20f;
                var rot = Quaternion.Euler(pitch, 180f + yaw, 0);   // avatar faces +Z; the camera looks at its front
                float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(zoom, 0.1f);
                cam.transform.position = bounds.center - rot * Vector3.forward * dist;
                cam.transform.rotation = rot;
                pru.lights[0].intensity = 1.1f;
                pru.lights[0].transform.rotation = Quaternion.Euler(40f, 180f + yaw - 30f, 0);
                pru.lights[1].intensity = 0.6f;
                pru.ambientColor = new Color(0.45f, 0.45f, 0.5f);

                rt = RenderTexture.GetTemporary(size * 2, size * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;
                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    for (int s = 0; s < item.mesh.subMeshCount; s++)
                    {
                        var m = item.materials[Mathf.Min(s, item.materials.Length - 1)];
                        if (m != null) pru.DrawMesh(item.mesh, item.matrix, m, s);
                    }
                }
                pru.Render(false, false);

                prevActive = RenderTexture.active;
                activeCaptured = true;
                RenderTexture.active = rt;
                big = new Texture2D(size * 2, size * 2, TextureFormat.RGBA32, false);
                big.ReadPixels(new Rect(0, 0, size * 2, size * 2), 0, 0);
                big.Apply();
                RenderTexture.active = prevActive;
                activeCaptured = false;
                cam.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                rt = null;

                // 2x2 average down to 128 (smooth edges).
                small = new Texture2D(size, size, TextureFormat.RGBA32, false);
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        Color c = big.GetPixel(x * 2, y * 2) + big.GetPixel(x * 2 + 1, y * 2) + big.GetPixel(x * 2, y * 2 + 1) + big.GetPixel(x * 2 + 1, y * 2 + 1);
                        small.SetPixel(x, y, c * 0.25f);
                    }
                small.Apply();
                UnityEngine.Object.DestroyImmediate(big);
                big = null;

                MacaronCore.EnsureFolder(OutFolder);
                string path = AssetDatabase.GenerateUniqueAssetPath(OutFolder + "/" + MacaronCore.SafeFileName(fileName) + ".png");
                File.WriteAllBytes(path, small.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(small);
                small = null;
                AssetDatabase.ImportAsset(path);
                ConfigureIconImporter(path);
                result = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            finally
            {
                if (activeCaptured) RenderTexture.active = prevActive;
                if (pru.camera != null) pru.camera.targetTexture = null;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (big != null) UnityEngine.Object.DestroyImmediate(big);
                if (small != null) UnityEngine.Object.DestroyImmediate(small);
                foreach (var m in baked)
                    if (m != null) UnityEngine.Object.DestroyImmediate(m);
                pru.Cleanup();
            }
            return result;
        }
    }
}
