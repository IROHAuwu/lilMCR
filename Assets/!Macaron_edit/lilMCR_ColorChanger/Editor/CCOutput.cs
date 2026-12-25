using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    public static class CCOutput
    {
        // Everything the color changer writes lives under one root, split by kind.
        public const string Root = "Assets/lilMCR/ColorChanger";
        public const string GeneratedFolder = Root + "/Generated";
        public const string PaletteRoot = Root + "/Palettes";

        public struct SlotClipRemap
        {
            public Renderer renderer;
            public int slotIndex;
            public Material original;
            public Material recolored;
        }

        /// <summary>animated: what the avatar's clips switch on (a build), or null (files kept in the project).</summary>
        public static Dictionary<Material, Material> Persist(
            CCSession.Result r,
            Action<UnityEngine.Object> save,
            MacaronCore.AnimatedMaterials animated = null)
        {
            var baked = new Dictionary<RenderTexture, Texture2D>();
            var map = new Dictionary<Material, Material>();
            var entries = new List<(Material srcKey, Material mat, bool isGlobal)>();
            foreach(var kv in r.materials) entries.Add((kv.Key, kv.Value, true));
            foreach(var p in r.perSlot) entries.Add((p.original, p.material, false));
            foreach(var entry in entries)
            {
                Material srcKey = entry.srcKey;
                Material m = entry.mat;
                if(m == null) continue;
                if(m.isVariant) m.parent = null;
                m.hideFlags = HideFlags.None;
                foreach(string prop in CCMaterials.TextureProps(m).ToList())
                {
                    var rt = m.GetTexture(prop) as RenderTexture;
                    if(rt == null || !r.textures.Contains(rt)) continue;
                    Texture2D t;
                    if(!baked.TryGetValue(rt, out t))
                    {
                        t = CCGpu.BakeAutoAlpha(rt, rt.name);
                        baked[rt] = t;
                        save(t);
                    }
                    m.SetTexture(prop, t);
                }
                if(MacaronCore.IsMacaronMaterial(m))
                {
                    if(animated != null) animated.SyncClone(m, srcKey);
                    else MacaronCore.SyncShaderKeywords(m);
                    MacaronCore.SyncCapturePass(m);
                }
                save(m);
                if(entry.isGlobal && srcKey != null) map[srcKey] = m;
            }
            r.materials.Clear();
            foreach(var t in r.textures) CCGpu.Release(t);
            r.textures.Clear();
            return map;
        }

        public static void RemapBuildClips(
            GameObject avatar,
            Dictionary<Material, Material> globalRemap,
            List<SlotClipRemap> slotRemaps,
            Func<UnityEngine.Object, bool> isTemporary,
            Action<UnityEngine.Object> saveAsset)
        {
            if(avatar == null) return;
            var slotLookup = new Dictionary<(Renderer, int, Material), Material>();
            if(slotRemaps != null)
            {
                foreach(SlotClipRemap s in slotRemaps)
                {
                    if(s.renderer != null && s.slotIndex >= 0 && s.original != null && s.recolored != null && s.recolored != s.original)
                        slotLookup[(s.renderer, s.slotIndex, s.original)] = s.recolored;
                }
            }
            if(slotLookup.Count == 0 && (globalRemap == null || globalRemap.Count == 0)) return;

            Transform root = avatar.transform;
            var session = new MacaronBuildClipUtility.BuildClipSession(avatar, isTemporary, saveAsset);
            var processedClips = new HashSet<(AnimationClip, Transform)>();
            foreach(MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar))
            {
                AnimationClip rawClip = scoped.Clip;
                Transform pathRoot = scoped.PathRoot != null ? scoped.PathRoot : root;
                if(rawClip == null || !processedClips.Add((rawClip, pathRoot))) continue;
                AnimationClip writableClip = null;
                foreach(EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(rawClip))
                {
                    if(!typeof(Renderer).IsAssignableFrom(binding.type)) continue;
                    int slotIndex;
                    if(!MacaronBuildClipUtility.TryParseMaterialSlotIndex(binding.propertyName, out slotIndex)) continue;

                    Transform t = string.IsNullOrEmpty(binding.path) ? pathRoot : pathRoot.Find(binding.path);
                    Renderer r = t != null ? t.GetComponent(binding.type) as Renderer : null;

                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(rawClip, binding);
                    bool changed = false;
                    for(int i = 0; i < keys.Length; i++)
                    {
                        Material src = keys[i].value as Material;
                        if(src == null) continue;
                        Material replacement = null;
                        if(!(r != null && slotLookup.TryGetValue((r, slotIndex, src), out replacement)))
                        {
                            if(globalRemap != null) globalRemap.TryGetValue(src, out replacement);
                        }
                        if(replacement != null && replacement != src)
                        {
                            keys[i].value = replacement;
                            changed = true;
                        }
                    }
                    if(changed)
                    {
                        if(writableClip == null) writableClip = session.GetWritableClip(rawClip, pathRoot);
                        AnimationUtility.SetObjectReferenceCurve(writableClip, binding, keys);
                    }
                }
            }
            session.CommitRebindings();
        }

        public static void Assign(IEnumerable<CCSlot> slots, Dictionary<Material, Material> map, List<CCSession.SlotMaterial> perSlot, bool undo)
        {
            foreach(Renderer rd in slots.Select(s => s.renderer).Distinct())
            {
                if(rd == null) continue;
                Material[] mats = rd.sharedMaterials;
                var replaced = undo ? new List<KeyValuePair<Material, Material>>() : null;
                bool changed = false;
                for(int i = 0; i < mats.Length; i++)
                {
                    Material n;
                    Material o = CCPreview.OriginalOf(mats[i]);
                    var own = perSlot != null ? perSlot.FirstOrDefault(p => p.renderer == rd && p.index == i && p.material != null) : null;
                    if(own != null) { mats[i] = own.material; changed = true; }
                    else if(o != null && map.TryGetValue(o, out n)) { mats[i] = n; changed = true; }
                    else if(o != mats[i]) { mats[i] = o; changed = true; }
                    if(undo && o != null && mats[i] != o) replaced.Add(new KeyValuePair<Material, Material>(o, mats[i]));
                }
                if(!changed) continue;
                if(undo) Undo.RecordObject(rd, "lilMCR Color Changer");
                rd.sharedMaterials = mats;
                if(!undo) continue;
                PrefabUtility.RecordPrefabInstancePropertyModifications(rd);
                MacaronMaterialEvents.Notify(MacaronCore.FindAvatarRoot(rd.transform), replaced);
            }
        }

        public static string EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string cur = parts[0];
            for(int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if(!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
            return cur;
        }

        public static string Export(CCSession session, CCSession.Result r, string name)
        {
            string folder = EnsureFolder(GeneratedFolder + "/" + CCSession.SafeFileName(name) + "/" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            var written = new Dictionary<RenderTexture, string>();
            var used = UsedNames(folder);
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach(var rt in r.textures)
                {
                    string file = Unique(used, CCSession.SafeFileName(rt.name.Replace(" (lilMCR Color)", "")) + "_Color", ".png");
                    string path = folder + "/" + file;
                    Texture2D t = CCGpu.ReadBack(rt, false);
                    File.WriteAllBytes(path, t.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(t);
                    written[rt] = path;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            AssetDatabase.Refresh();
            foreach(var kv in written)
            {
                var imp = AssetImporter.GetAtPath(kv.Value) as TextureImporter;
                if(imp == null) continue;
                imp.sRGBTexture = true;
                imp.mipmapEnabled = true;
                imp.wrapModeU = kv.Key.wrapModeU;
                imp.wrapModeV = kv.Key.wrapModeV;
                imp.wrapModeW = kv.Key.wrapModeW;
                imp.filterMode = kv.Key.filterMode;
                Texture2D source;
                r.sources.TryGetValue(kv.Key, out source);
                imp.alphaIsTransparency = source == null || source.alphaIsTransparency;
                imp.maxTextureSize = Mathf.Max(kv.Key.width, kv.Key.height) > 2048 ? 4096 : 2048;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                imp.streamingMipmaps = true;
                CopyPlatformSettings(source, imp);
                imp.SaveAndReimport();
            }

            var map = new Dictionary<Material, Material>();
            var matNames = UsedNames(folder);
            var all = r.materials.Select(kv => kv).Concat(r.perSlot.Select(p => new KeyValuePair<Material, Material>(p.original, p.material))).ToList();
            var slotMats = new HashSet<Material>(r.perSlot.Select(p => p.material));
            foreach(var kv in all)
            {
                Material m = kv.Value;
                if(m == null) continue;
                if(m.isVariant) m.parent = null;
                foreach(string prop in CCMaterials.TextureProps(m).ToList())
                {
                    var rt = m.GetTexture(prop) as RenderTexture;
                    string p;
                    if(rt != null && written.TryGetValue(rt, out p)) m.SetTexture(prop, AssetDatabase.LoadAssetAtPath<Texture2D>(p));
                }
                if(MacaronCore.IsMacaronMaterial(m))
                {
                    MacaronCore.SyncShaderKeywords(m);
                    MacaronCore.SyncCapturePass(m);
                }
                m.hideFlags = HideFlags.None;
                bool slotOwn = slotMats.Contains(m);
                string file = Unique(matNames, CCSession.SafeFileName(kv.Key.name) + (slotOwn ? "_Mesh" : "_Color"), ".mat");
                AssetDatabase.CreateAsset(m, folder + "/" + file);
                if(!slotOwn) map[kv.Key] = m;
            }
            var perSlot = r.perSlot.ToList();
            r.materials.Clear();
            r.perSlot.Clear();
            foreach(var t in r.textures) CCGpu.Release(t);
            r.textures.Clear();
            AssetDatabase.SaveAssets();

            CCPreview.Stop();
            Assign(session.slots, map, perSlot, true);
            return folder;
        }

        // The size and format that the source has for one platform only. A format without color stays out: the recolored picture needs it.
        static void CopyPlatformSettings(Texture2D source, TextureImporter target)
        {
            var from = source != null ? AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(source)) as TextureImporter : null;
            if(from == null) return;
            foreach(string platform in new[] { "Standalone", "Android", "iPhone" })
            {
                TextureImporterPlatformSettings s = from.GetPlatformTextureSettings(platform);
                if(!s.overridden) continue;
                switch(s.format)
                {
                    case TextureImporterFormat.Alpha8: case TextureImporterFormat.R8: case TextureImporterFormat.R16: case TextureImporterFormat.RFloat: case TextureImporterFormat.RHalf:
                    case TextureImporterFormat.RG16: case TextureImporterFormat.RG32: case TextureImporterFormat.RGFloat: case TextureImporterFormat.RGHalf:
                    case TextureImporterFormat.BC4: case TextureImporterFormat.BC5: case TextureImporterFormat.EAC_R: case TextureImporterFormat.EAC_R_SIGNED:
                    case TextureImporterFormat.EAC_RG: case TextureImporterFormat.EAC_RG_SIGNED:
                        s.format = TextureImporterFormat.Automatic;
                        break;
                }
                target.SetPlatformTextureSettings(s);
            }
        }

        // Different jobs can normalize to the same name. Also protect files from an earlier
        // export in the same second, including case-only differences on Windows.
        static HashSet<string> UsedNames(string folder)
        {
            return new HashSet<string>(Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p)),
                StringComparer.OrdinalIgnoreCase);
        }

        static string Unique(HashSet<string> used, string stem, string ext)
        {
            string n = stem + ext;
            int i = 2;
            while(!used.Add(n)) n = stem + "_" + (i++) + ext;
            return n;
        }

        public static void ExportMasks(CCSession session, CCOutfitSettings settings, string folder)
        {
            Directory.CreateDirectory(folder);
            var used = UsedNames(folder);
            var files = new List<string>();
            session.MakeMasks(settings, (name, mask) =>
            {
                string file = Unique(used, Path.GetFileNameWithoutExtension(name), ".png");
                byte[] png = mask.EncodeToPNG();
                using(var output = new FileStream(Path.Combine(folder, file), FileMode.CreateNew, FileAccess.Write))
                    output.Write(png, 0, png.Length);
                files.Add(file);
            });
            string data = Application.dataPath.Replace('\\', '/');
            string full = Path.GetFullPath(folder).Replace('\\', '/');
            if(full != data && !full.StartsWith(data + "/", StringComparison.Ordinal)) return;
            AssetDatabase.Refresh();
            // Inside the project: VRChat requires Mip Streaming on every mip-mapped avatar texture.
            string assets = "Assets" + full.Substring(data.Length);
            foreach(string file in files)
            {
                var imp = AssetImporter.GetAtPath(assets + "/" + file) as TextureImporter;
                if(imp == null || (imp.streamingMipmaps || !imp.mipmapEnabled)) continue;
                imp.streamingMipmaps = true;
                imp.SaveAndReimport();
            }
        }
    }
}
