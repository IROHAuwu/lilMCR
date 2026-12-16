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
            var px = src.GetPixels();
            for (int i = 0; i < px.Length; i++)
            {
                var p = px[i];
                px[i] = new Color(p.r * color.r, p.g * color.g, p.b * color.b, p.a);
            }
            src.SetPixels(px);
            src.Apply();
            File.WriteAllBytes(path, src.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(src);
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
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var copy = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
            copy.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return copy;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Thumbnail studio

        /// <summary>
        /// Renders the renderers under an object (alone, on a transparent background) into a 128 px icon, from the
        /// front by default. yaw / pitch turn the camera around the object. Skinned meshes are baked in their current pose.
        /// </summary>
        public static Texture2D Capture(GameObject target, float yaw, float pitch, float zoom, string fileName)
        {
            if (target == null) return null;
            var renderers = target.GetComponentsInChildren<Renderer>(false);
            if (renderers.Length == 0) return null;
            const int size = 128;
            var pru = new PreviewRenderUtility();
            var baked = new List<Mesh>();
            Texture2D result = null;
            try
            {
                Bounds bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);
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

                var rt = RenderTexture.GetTemporary(size * 2, size * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;
                foreach (var r in renderers)
                {
                    Mesh mesh = null;
                    Matrix4x4 matrix = r.transform.localToWorldMatrix;
                    var smr = r as SkinnedMeshRenderer;
                    if (smr != null)
                    {
                        mesh = new Mesh();
                        smr.BakeMesh(mesh);
                        baked.Add(mesh);
                        matrix = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
                    }
                    else
                    {
                        var mf = r.GetComponent<MeshFilter>();
                        mesh = mf != null ? mf.sharedMesh : null;
                    }
                    if (mesh == null) continue;
                    var mats = r.sharedMaterials;
                    for (int s = 0; s < mesh.subMeshCount; s++)
                    {
                        var m = mats.Length > 0 ? mats[Mathf.Min(s, mats.Length - 1)] : null;
                        if (m != null) pru.DrawMesh(mesh, matrix, m, s);
                    }
                }
                pru.Render(false, false);

                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var big = new Texture2D(size * 2, size * 2, TextureFormat.RGBA32, false);
                big.ReadPixels(new Rect(0, 0, size * 2, size * 2), 0, 0);
                big.Apply();
                RenderTexture.active = prev;
                cam.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);

                // 2x2 average down to 128 (smooth edges).
                var small = new Texture2D(size, size, TextureFormat.RGBA32, false);
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        Color c = big.GetPixel(x * 2, y * 2) + big.GetPixel(x * 2 + 1, y * 2) + big.GetPixel(x * 2, y * 2 + 1) + big.GetPixel(x * 2 + 1, y * 2 + 1);
                        small.SetPixel(x, y, c * 0.25f);
                    }
                small.Apply();
                UnityEngine.Object.DestroyImmediate(big);

                MacaronCore.EnsureFolder(OutFolder);
                string path = AssetDatabase.GenerateUniqueAssetPath(OutFolder + "/" + MacaronCore.SafeFileName(fileName) + ".png");
                File.WriteAllBytes(path, small.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(small);
                AssetDatabase.ImportAsset(path);
                ConfigureIconImporter(path);
                result = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            finally
            {
                foreach (var m in baked) UnityEngine.Object.DestroyImmediate(m);
                pru.Cleanup();
            }
            return result;
        }
    }
}
