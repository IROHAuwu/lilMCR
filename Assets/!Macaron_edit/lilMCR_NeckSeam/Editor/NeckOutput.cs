using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace liltoon_MCR.NeckSeam
{
    internal static class NeckOutput
    {
        const string Root = "Assets/lilMCR/NeckSeam";

        static readonly string[] ShadowFloats = {
            "_ShadowStrength", "_ShadowBorder", "_ShadowBlur", "_ShadowNormalStrength", "_ShadowReceive",
            "_ShadowMainStrength", "_ShadowEnvStrength", "_ShadowBorderRange",
            "_Shadow2ndBorder", "_Shadow2ndBlur", "_Shadow3rdBorder", "_Shadow3rdBlur",
            "_MCR_ShadowIntensity", "_MCR_ShadowAlbedoTint"
        };
        static readonly string[] ShadowColors = {
            "_ShadowColor", "_Shadow2ndColor", "_Shadow3rdColor", "_ShadowBorderColor", "_MCR_ShadowColor"
        };

        internal static bool HasShadowSettings(Material source, Material target)
        {
            if (!source || !target) return false;
            foreach (string key in ShadowFloats)
                if (source.HasFloat(key) && target.HasFloat(key)) return true;
            foreach (string key in ShadowColors)
                if (source.HasColor(key) && target.HasColor(key)) return true;
            return false;
        }

        static bool ChangesMaterial(NeckPart part, bool matchShadow) =>
            part.Color || part.Layers.Count > 0 || (matchShadow && HasShadowSettings(part.Reference, part.Material));

        internal static bool ChangesMaterialPublic(NeckPart part, bool matchShadow) => ChangesMaterial(part, matchShadow);

        internal static Material MakeMaterial(NeckPart part, Texture texture, bool matchShadow, Func<NeckMaterialLayer, Texture> maskFor = null)
        {
            var src = part.Material;
            var copy = src.isVariant && src.parent == null && src.shader != null
                ? new Material(src.shader) { name = src.name + "_Neck" }
                : new Material(src) { name = src.name + "_Neck" };
            if (copy.isVariant) copy.parent = null;
            if (src.isVariant && src.parent == null && src.shader != null)
            {
                copy.CopyPropertiesFromMaterial(src);
                copy.shaderKeywords = src.shaderKeywords;
                copy.renderQueue = src.renderQueue;
                copy.enableInstancing = src.enableInstancing;
                copy.doubleSidedGI = src.doubleSidedGI;
            }
            if (texture)
            {
                copy.SetTexture(NeckLook.Main, texture);
                if (part.Baked) NeckLook.Neutralize(copy);
            }
            if (matchShadow && part.Reference)
            {
                foreach (string key in ShadowFloats)
                    if (part.Reference.HasFloat(key) && copy.HasFloat(key)) copy.SetFloat(key, part.Reference.GetFloat(key));
                foreach (string key in ShadowColors)
                    if (part.Reference.HasColor(key) && copy.HasColor(key)) copy.SetColor(key, part.Reference.GetColor(key));
            }
            foreach (var layer in part.Layers) layer.Apply(copy, maskFor != null ? maskFor(layer) : layer.Mask);
            if (MacaronCore.IsMacaronMaterial(copy))
            {
                MacaronCore.SyncShaderKeywords(copy);
                MacaronCore.SyncCapturePass(copy);
            }
            return copy;
        }

        static string EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
            return cur;
        }

        static readonly HashSet<char> NotInNames = new HashSet<char>(Path.GetInvalidFileNameChars()) { '/', '\\' };

        static string Safe(string name)
        {
            var text = new System.Text.StringBuilder(name.Length);
            foreach (char ch in name.Trim()) text.Append(NotInNames.Contains(ch) ? '_' : ch);
            return text.Length > 0 ? text.ToString() : "Avatar";
        }

        internal static string Save(NeckPlan plan, string avatarName, bool matchShadow)
        {
            foreach (var part in plan.Parts)
            {
                var mats = part.Renderer ? part.Renderer.sharedMaterials : null;
                if (mats == null || part.Slot >= mats.Length || mats[part.Slot] != part.Material || part.Renderer.sharedMesh != part.Field.Mesh)
                    throw new InvalidOperationException(NeckText.Pick("材質或網格已變更，請重新產生預覽。", "A material or mesh changed. Generate the preview again.",
                        "マテリアルまたはメッシュが変更されました。プレビューを作り直してください。", "머티리얼 또는 메시가 변경되었습니다. 미리보기를 다시 생성하세요."));
            }
            string parent = EnsureFolder(Root);
            string folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(parent, Safe(avatarName)));
            if (string.IsNullOrEmpty(folder)) throw new IOException("Unable to create a folder in " + parent);

            var renderers = new List<SkinnedMeshRenderer>();
            foreach (var part in plan.Parts) if (!renderers.Contains(part.Renderer)) renderers.Add(part.Renderer);
            var before = new Dictionary<SkinnedMeshRenderer, (Material[] materials, Mesh mesh, Transform[] bones)>();
            var created = new List<Object>();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Neck Seam");
            try
            {
                var newMaterials = new Dictionary<NeckPart, Material>();
                foreach (var part in plan.Parts)
                {
                    if (!ChangesMaterial(part, matchShadow)) continue;
                    string stem = folder + "/" + (part.IsHead ? "Head" : "Body") + "_" + Safe(part.Material.name);
                    Texture2D main = null;
                    if (part.Color)
                    {
                        var original = part.Material.GetTexture(NeckLook.Main);
                        main = WriteTexture(stem + "_Main.png", part.Color, true, original);
                        WriteTexture(stem + "_Mask.png", part.Mask, false, original);
                    }
                    var masks = new Dictionary<NeckMaterialLayer, Texture>();
                    foreach (var layer in part.Layers)
                        masks[layer] = WriteTexture(stem + layer.Channel.MaskProperty + ".png", layer.Mask, false, part.Material.GetTexture(NeckLook.Main));
                    var material = MakeMaterial(part, main, matchShadow, l => masks[l]);
                    string path = stem + ".mat";
                    AssetDatabase.CreateAsset(material, path);
                    created.Add(material);
                    if (AssetDatabase.LoadAssetAtPath<Material>(path) != material) throw new IOException("Unable to save " + path);
                    newMaterials[part] = material;
                }
                var newMeshes = new Dictionary<SkinnedMeshRenderer, NeckMeshResult>();
                foreach (var renderer in renderers)
                {
                    var mine = plan.Parts.FindAll(p => p.Renderer == renderer && NeckMesh.Changes(p));
                    if (mine.Count == 0) continue;
                    var built = NeckMesh.Build(renderer, mine);
                    var mesh = built.Mesh;
                    string stem = folder + "/" + Safe(renderer.sharedMesh.name);
                    string path = stem + "_Neck.asset";
                    // Different source renderers may have the same mesh name or sanitize to it.
                    for (int suffix = 2; File.Exists(path) || !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)); ++suffix)
                        path = stem + "_" + suffix + "_Neck.asset";
                    created.Add(mesh);
                    AssetDatabase.CreateAsset(mesh, path);
                    if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != mesh) throw new IOException("Unable to save " + path);
                    newMeshes[renderer] = built;
                }
                foreach (var renderer in renderers)
                {
                    var mats = renderer.sharedMaterials;
                    before[renderer] = ((Material[])mats.Clone(), renderer.sharedMesh, renderer.bones);
                    Undo.RecordObject(renderer, "lilMCR Neck Seam");
                    foreach (var pair in newMaterials)
                        if (pair.Key.Renderer == renderer) mats[pair.Key.Slot] = pair.Value;
                    renderer.sharedMaterials = mats;
                    if (newMeshes.TryGetValue(renderer, out var built))
                    {
                        renderer.bones = built.Bones;
                        renderer.sharedMesh = built.Mesh;
                    }
                    PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                    EditorUtility.SetDirty(renderer);
                }
                foreach (var pair in newMaterials) MacaronMaterialEvents.Notify(pair.Key.Renderer, pair.Key.Material, pair.Value);
                foreach (var pair in newMeshes) NotifyMeshChanged(pair.Key, before[pair.Key].mesh, pair.Value.Mesh);
                Undo.CollapseUndoOperations(group);
                AssetDatabase.SaveAssets();
                return folder;
            }
            catch
            {
                foreach (var pair in before)
                {
                    pair.Key.sharedMaterials = pair.Value.materials;
                    pair.Key.sharedMesh = pair.Value.mesh;
                    pair.Key.bones = pair.Value.bones;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(pair.Key);
                }
                foreach (var o in created) if (o && !EditorUtility.IsPersistent(o)) Object.DestroyImmediate(o);
                AssetDatabase.DeleteAsset(folder);
                throw;
            }
        }

        // Face Fix compares the renderer's mesh with its permanent bake; without this it would be applied twice in the build.
        internal static void NotifyMeshChanged(SkinnedMeshRenderer renderer, Mesh previous, Mesh current)
        {
            var same = new IReadOnlyList<int>[current.vertexCount];
            for (int v = 0; v < same.Length; v++) same[v] = new[] { v };
            MacaronMeshEditEvents.Notify(new MacaronMeshEditEvent
            {
                // Only normals and weights change, so no slot is edited and every vertex keeps its index.
                Operation = MacaronMeshEditOperation.Flip,
                AvatarRoot = MacaronCore.FindAvatarRoot(renderer.transform),
                SourceRenderer = renderer,
                PreviousMesh = previous,
                NewMesh = current,
                SourceMeshChanged = true,
                OldToNewVertices = same,
            });
        }

        static Texture2D WriteTexture(string path, Texture2D pixels, bool srgb, Texture original)
        {
            byte[] png = pixels.EncodeToPNG();
            if (png == null || png.Length == 0) throw new IOException("PNG encoding failed: " + path);
            File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) throw new IOException("Unable to import " + path);
            importer.sRGBTexture = srgb;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(pixels.width, pixels.height)), 32, 8192);
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = !original || original.mipmapCount > 1;
            // VRChat requires Mip Streaming on every mip-mapped texture of an avatar.
            importer.streamingMipmaps = importer.mipmapEnabled;
            if (original)
            {
                importer.wrapModeU = original.wrapModeU;
                importer.wrapModeV = original.wrapModeV;
                importer.filterMode = original.filterMode;
                importer.anisoLevel = original.anisoLevel;
            }
            importer.SaveAndReimport();
            var imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!imported) throw new IOException("Unable to read " + path);
            return imported;
        }

        internal static bool CanFixReadable(Mesh mesh) =>
            mesh && !mesh.isReadable && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(mesh)) is ModelImporter;

        internal static void FixReadable(Mesh mesh)
        {
            if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(mesh)) is ModelImporter importer && !importer.isReadable)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
            }
        }
    }
}
