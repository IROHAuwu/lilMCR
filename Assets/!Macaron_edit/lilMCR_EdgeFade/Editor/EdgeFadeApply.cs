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

        /// <summary>What Apply stored on a generated material or on the one that another tool copied, or null for any other material.</summary>
        public static AppliedInfo ReadInfo(Material m)
        {
            return FindInfo(m, out _);
        }

        /// <summary>owner: the material whose import data holds the result.</summary>
        internal static AppliedInfo FindInfo(Material m, out Material owner)
        {
            owner = m;
            var info = ReadOwnInfo(m);
            if (info != null || m == null) return info;
            // World Shadow, PCSS and the shared-material isolation put a copy into the slot whose import data names this material.
            owner = MacaronConverter.FindSource(m);
            // A conversion from lilToon is no such copy: the stored original does not fit it.
            return owner != null && MacaronCore.IsMacaronShader(owner.shader) == MacaronCore.IsMacaronShader(m.shader) ? ReadOwnInfo(owner) : null;
        }

        static AppliedInfo ReadOwnInfo(Material m)
        {
            if (m == null) return null;
            string path = AssetDatabase.GetAssetPath(m);
            if (string.IsNullOrEmpty(path)) return null;
            var importer = AssetImporter.GetAtPath(path);
            if (importer == null || string.IsNullOrEmpty(importer.userData) || !importer.userData.Contains("lilMCR.EdgeFade")) return null;
            try { return JsonUtility.FromJson<AppliedInfo>(importer.userData); }
            catch { return null; }
        }

        /// <summary>The settings of the Apply that made the material.</summary>
        internal static EdgeFadeSettings ReadSettings(AppliedInfo info)
        {
            var settings = new EdgeFadeSettings();
            if (!string.IsNullOrEmpty(info.settings)) JsonUtility.FromJsonOverwrite(info.settings, settings);
            return settings;
        }

        /// <summary>
        /// Updates an applied Edge Fade material's importer userData inside the caller's active Undo group
        /// via EdgeFadeFileUndo so Ctrl+Z restores the material metadata atomically with mesh edits.
        /// </summary>
        internal static bool UpdateAppliedInfoWithUndo(Material m, AppliedInfo info)
        {
            if (m == null || info == null) return false;
            string path = AssetDatabase.GetAssetPath(m);
            if (!IsOutput(path)) return false;
            var importer = AssetImporter.GetAtPath(path);
            if (importer == null) return false;

            if (string.IsNullOrEmpty(info.tool)) info.tool = "lilMCR.EdgeFade";
            string metadata = JsonUtility.ToJson(info);
            if (importer.userData == metadata) return false;

            string stem = path.Substring(0, path.Length - 4);
            EdgeFadeFileUndo history = null;
            try
            {
                history = EdgeFadeFileUndo.Begin(stem);
                if (history == null) return false;
                importer.userData = metadata;
                importer.SaveAndReimport();
                history.Commit(stem);
                return true;
            }
            catch (Exception ex)
            {
                if (history != null)
                {
                    try { history.Rollback(); }
                    catch (Exception rollbackEx) { Debug.LogWarning("[lilMCR Edge Fade] " + rollbackEx.Message); }
                }
                Debug.LogWarning("[lilMCR Edge Fade] Failed to update applied metadata for '" + path + "': " + ex.Message);
                return false;
            }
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
            var sourceMats = MacaronPreviewCoordinator.UnwrapRendererMaterials(t.renderer);
            if (t.slot < 0 || t.slot >= sourceMats.Length) return false;
            var source = EdgeFadeBaker.SourceMaterial(t, sourceMats);
            if (source == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string srcGuid, out long srcId))
            {
                messages.Add(EFText.T("原本的材質不是專案中的檔案，無法套用。"));
                return false;
            }
            var job = settings.Clone();
            job.targets.Add(t);
            var result = EdgeFadeBaker.Build(job, MeshOf, MacaronPreviewCoordinator.UnwrapRendererMaterials);
            messages.AddRange(result.warnings);
            if (result.outputs.Count == 0)
            {
                result.Destroy();
                messages.Add(EFText.T("沒有可以套用的對象。請先選取範圍。"));
                return false;
            }
            var o = result.outputs[0];
            string folder = FolderFor(t.renderer);
            EdgeFadeFileUndo history = null;
            try
            {
                MacaronCore.EnsureFolder(folder);
                string basePath = BasePath(folder, o, sourceMats[t.slot]);
                history = EdgeFadeFileUndo.Begin(basePath, t.renderer.gameObject.scene);
                AssetDatabase.StartAssetEditing();
                try
                {
                    if (o.mask != null) WritePng(o.mask, basePath + "_Mask.png", true);
                    if (o.main != null) WritePng(o.main, basePath + "_Main.png", false);
                }
                finally { AssetDatabase.StopAssetEditing(); }

                if (o.mask != null) o.material.SetTexture("_AlphaMask", Import(basePath + "_Mask.png", source.GetTexture("_MainTex"), true, o.mask.width, o.mask.height));
                if (o.main != null) o.material.SetTexture("_MainTex", Import(basePath + "_Main.png", source.GetTexture("_MainTex"), false, o.main.width, o.main.height));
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
                AssetDatabase.SaveAssetIfDirty(mat);
                var importer = AssetImporter.GetAtPath(basePath + ".mat");
                string metadata = JsonUtility.ToJson(info);
                if (importer.userData != metadata)
                {
                    importer.userData = metadata;
                    importer.SaveAndReimport();
                }

                Undo.RecordObject(t.renderer, "lilMCR Edge Fade Apply");
                var mats = t.renderer.sharedMaterials;
                mats[t.slot] = mat;
                t.renderer.sharedMaterials = mats;
                if (PrefabUtility.IsPartOfPrefabInstance(t.renderer)) PrefabUtility.RecordPrefabInstancePropertyModifications(t.renderer);
                EditorUtility.SetDirty(t.renderer);
                MacaronMaterialEvents.Notify(t.renderer, sourceMats[t.slot], mat);
                t.originalMaterial = source;
                AssetDatabase.SaveAssets();
                if (history != null) history.Commit(basePath);
                messages.Insert(0, EFText.F("已套用。檔案儲存在 {0}", folder));
                return true;
            }
            catch
            {
                if (history != null)
                {
                    try { history.Rollback(); }
                    catch (Exception e) { Debug.LogWarning("[lilMCR Edge Fade] " + e.Message); }
                }
                throw;
            }
            finally { result.Destroy(); }
        }

        /// <summary>Puts the original material back into a slot that holds a generated one. Returns false when there is none.</summary>
        public static bool Restore(Renderer renderer, int slot)
        {
            if (renderer == null) return false;
            var mats = renderer.sharedMaterials;
            if (slot < 0 || slot >= mats.Length) return false;
            var current = MacaronCore.UnwrapPreviewMaterial(mats[slot]);
            var original = LoadOriginal(ReadInfo(current));
            if (original == null) return false;
            Undo.RecordObject(renderer, "lilMCR Edge Fade Restore");
            mats[slot] = original;
            renderer.sharedMaterials = mats;
            if (PrefabUtility.IsPartOfPrefabInstance(renderer)) PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            EditorUtility.SetDirty(renderer);
            MacaronMaterialEvents.Notify(renderer, current, original);
            return true;
        }

        internal static bool IsOutput(string path) =>
            !string.IsNullOrEmpty(path) && path.StartsWith(MacaronCore.GeneratedDir + "/", StringComparison.OrdinalIgnoreCase) &&
            path.IndexOf("/EdgeFade/", StringComparison.OrdinalIgnoreCase) >= 0 &&
            path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase);

        static bool CanReuse(EdgeFadeOutput o, Material current, string path)
        {
            if (current == null || current == o.source || !IsOutput(path)) return false;
            var info = ReadInfo(current);
            if (info == null || info.tool != "lilMCR.EdgeFade" || LoadOriginal(info) != o.source) return false;
            // Never overwrite a similarly named unrelated file, or change the set of files
            // behind an existing Undo snapshot when switching between output modes.
            string stem = path.Substring(0, path.Length - 4);
            var paths = new List<string> { path };
            var images = new HashSet<Texture>();
            bool Owns(string suffix, string prop, bool used)
            {
                string file = stem + suffix;
                if (!used) return !File.Exists(file);
                var texture = current.HasProperty(prop) ? current.GetTexture(prop) : null;
                if (!texture || !File.Exists(file) || !string.Equals(AssetDatabase.GetAssetPath(texture), file, StringComparison.OrdinalIgnoreCase)) return false;
                if (o.source.HasProperty(prop) && o.source.GetTexture(prop) == texture) return false;
                paths.Add(file);
                images.Add(texture);
                return true;
            }
            if (!Owns("_Mask.png", "_AlphaMask", o.mask != null) || !Owns("_Main.png", "_MainTex", o.main != null)) return false;
            // The core ownership scan skips the current avatar. Check its other slots too,
            // including inactive renderers, and direct uses of these textures in loaded materials. NDMF preview
            // proxies and their in-memory material copies are rebuilt from this slot and own nothing.
            bool UsesImages(Material m) => m && m.shader &&
                ((m.HasProperty("_AlphaMask") && images.Contains(m.GetTexture("_AlphaMask"))) ||
                 (m.HasProperty("_MainTex") && images.Contains(m.GetTexture("_MainTex"))));
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (!r) continue;
                var slots = r.sharedMaterials;
                for (int i = 0; i < slots.Length; ++i)
                    if ((r != o.renderer || i != o.slot) &&
                        (MacaronCore.UnwrapPreviewMaterial(slots[i]) == current || UsesImages(slots[i])) &&
                        !MacaronCore.IsNdmfPreviewObject(r.gameObject)) return false;
            }
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m != current && EditorUtility.IsPersistent(m) && UsesImages(m)) return false;
            return MacaronCore.FindExternallyReferencedAssets(FindAvatarRoot(o.renderer.gameObject), paths).Count == 0;
        }

        static string BasePath(string folder, EdgeFadeOutput o, Material current)
        {
            string p = current != null ? AssetDatabase.GetAssetPath(current) : null;
            if (CanReuse(o, current, p)) return p.Substring(0, p.Length - 4);
            string name = MacaronCore.SafeFileName(o.source.name + "_EdgeFade");
            string basePath = folder + "/" + name;
            for (int i = 2; File.Exists(basePath + ".mat") || File.Exists(basePath + "_Mask.png") || File.Exists(basePath + "_Main.png"); i++)
                basePath = folder + "/" + name + "_" + i;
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
                try
                {
                    tmp.SetPixels32(px);
                    png = tmp.EncodeToPNG();
                }
                finally { Object.DestroyImmediate(tmp); }
            }
            else png = tex.EncodeToPNG();
            File.WriteAllBytes(path, png);
        }

        static Texture2D Import(string path, Texture like, bool mask, int width, int height)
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
                importer.maxTextureSize = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(width, height)), 32, 8192);
                importer.SaveAndReimport();
            }
            var imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!imported) throw new IOException("Unable to import Edge Fade texture: " + path);
            return imported;
        }

        static Material SaveMaterial(Material copy, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                if (existing.isVariant && !copy.isVariant) existing.parent = null;
                existing.shader = copy.shader;
                existing.CopyPropertiesFromMaterial(copy);
                existing.shaderKeywords = copy.shaderKeywords;
                existing.renderQueue = copy.renderQueue;
                EditorUtility.SetDirty(existing);
                return existing;
            }
            var mat = new Material(copy) { name = Path.GetFileNameWithoutExtension(path), hideFlags = HideFlags.None };
            AssetDatabase.CreateAsset(mat, path);
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != mat) throw new IOException("Unable to create Edge Fade material: " + path);
            return mat;
        }
    }

    // Unity's renderer Undo stores references, not the contents of an overwritten PNG.
    // Only privately-owned, generated outputs use this transient history. Every revision of the files is kept under
    // Temp/; one undo marker per material holds the revision number, so Unity owns the undo/redo stack, including
    // multi-step and grouped Undo.
    internal sealed class EdgeFadeFileUndo
    {
        [Serializable]
        sealed class Image
        {
            public string guid;
            [NonSerialized] public byte[] bytes;
            public int size, aniso;
            public TextureWrapMode wrap, wrapU, wrapV, wrapW;
            public FilterMode filter;
            public bool srgb;

            internal static Image Read(string path)
            {
                if (!File.Exists(path)) return null;
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (!imp) throw new IOException("Cannot read Edge Fade texture settings: " + path);
                return new Image {
                    guid = AssetDatabase.AssetPathToGUID(path), bytes = File.ReadAllBytes(path),
                    size = imp.maxTextureSize, aniso = imp.anisoLevel,
                    wrap = imp.wrapMode, wrapU = imp.wrapModeU, wrapV = imp.wrapModeV, wrapW = imp.wrapModeW,
                    filter = imp.filterMode, srgb = imp.sRGBTexture
                };
            }

            internal bool Matches(string path)
            {
                if (string.IsNullOrEmpty(guid) || AssetDatabase.AssetPathToGUID(path) != guid || !File.Exists(path))
                    return false;
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null || imp.maxTextureSize != size || imp.anisoLevel != aniso ||
                    imp.wrapMode != wrap || imp.wrapModeU != wrapU || imp.wrapModeV != wrapV || imp.wrapModeW != wrapW ||
                    imp.filterMode != filter || imp.sRGBTexture != srgb)
                    return false;
                return System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(path), bytes);
            }

            internal void Restore(string path)
            {
                if (string.IsNullOrEmpty(guid) || AssetDatabase.AssetPathToGUID(path) != guid)
                    throw new IOException("Edge Fade texture was replaced: " + path);
                File.WriteAllBytes(path, bytes);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                imp.maxTextureSize = size; imp.anisoLevel = aniso;
                imp.wrapMode = wrap; imp.wrapModeU = wrapU; imp.wrapModeV = wrapV; imp.wrapModeW = wrapW;
                imp.filterMode = filter; imp.sRGBTexture = srgb;
                imp.SaveAndReimport();
            }
        }

        [Serializable]
        sealed class Snapshot
        {
            public string guid, material, metadata;
            public Image mask, main;

            internal static Snapshot Read(string stem)
            {
                string path = stem + ".mat";
                return new Snapshot {
                    guid = AssetDatabase.AssetPathToGUID(path),
                    material = EditorJsonUtility.ToJson(AssetDatabase.LoadAssetAtPath<Material>(path)),
                    metadata = AssetImporter.GetAtPath(path).userData,
                    mask = Image.Read(stem + "_Mask.png"), main = Image.Read(stem + "_Main.png")
                };
            }

            internal void Save(string file)
            {
                Directory.CreateDirectory(SnapshotDir);
                if (mask != null) File.WriteAllBytes(file + ".mask", mask.bytes);
                if (main != null) File.WriteAllBytes(file + ".main", main.bytes);
                File.WriteAllText(file + ".json", JsonUtility.ToJson(this));
            }

            internal static Snapshot Load(string file)
            {
                if (!File.Exists(file + ".json")) throw new IOException("Edge Fade could not follow Undo / Redo (too many steps back).");
                var s = JsonUtility.FromJson<Snapshot>(File.ReadAllText(file + ".json"));
                // JsonUtility writes a missing inline class as an empty instance.
                if (string.IsNullOrEmpty(s.mask?.guid)) s.mask = null; else s.mask.bytes = File.ReadAllBytes(file + ".mask");
                if (string.IsNullOrEmpty(s.main?.guid)) s.main = null; else s.main.bytes = File.ReadAllBytes(file + ".main");
                return s;
            }
        }

        const string StateKey = "lilMCR.EdgeFade.FileHistory";
        const string SnapshotDir = "Temp/lilMCR/EdgeFadeHistory";
        const string MarkerName = "lilMCR Edge Fade Revision ";
        const int MaxSnapshots = 20;   // per material

        [Serializable]
        sealed class Entry
        {
            public string guid;
            public int revision;   // the revision the files have now
            public int marker;     // instance ID of the object registered with Undo
        }

        // SessionState survives script reloads, like the undo history it follows.
        [Serializable]
        sealed class History
        {
            public int lastRevision;
            public List<Entry> entries = new List<Entry>();

            internal static History Load()
            {
                string json = SessionState.GetString(StateKey, "");
                return json.Length == 0 ? new History() : JsonUtility.FromJson<History>(json);
            }
            internal void Save() { SessionState.SetString(StateKey, JsonUtility.ToJson(this)); }
        }

        Snapshot before;
        UnityEngine.SceneManagement.Scene scene;

        static string SnapshotFile(string guid, int revision) => SnapshotDir + "/" + guid + "_" + revision;

        internal static EdgeFadeFileUndo Begin(string stem, UnityEngine.SceneManagement.Scene scene = default)
        {
            string path = stem + ".mat";
            if (!File.Exists(path)) return null;
            return new EdgeFadeFileUndo { before = Snapshot.Read(stem), scene = scene };
        }

        internal void Commit(string stem)
        {
            var history = History.Load();
            var entry = history.entries.Find(e => e.guid == before.guid);
            if (entry == null) history.entries.Add(entry = new Entry { guid = before.guid });
            int next = ++history.lastRevision;
            before.Save(SnapshotFile(entry.guid, entry.revision));
            Snapshot.Read(stem).Save(SnapshotFile(entry.guid, next));

            var marker = MacaronUndoHelper.GetOrCreateMarker(ref entry.marker, MarkerName + entry.revision, scene);
            marker.name = MarkerName + entry.revision;
            Undo.RegisterCompleteObjectUndo(marker, "lilMCR Edge Fade Reapply");
            marker.name = MarkerName + next;
            Prune(entry.guid, entry.revision, next);
            entry.revision = next;
            history.Save();
        }

        // A new step clears Unity's redo history, so revisions between the previous and the new one are unreachable.
        static void Prune(string guid, int previous, int next)
        {
            var kept = new List<int>();
            foreach (string file in Directory.GetFiles(SnapshotDir, guid + "_*.json"))
            {
                if (!int.TryParse(Path.GetFileNameWithoutExtension(file).Substring(guid.Length + 1), out int r)) continue;
                if (r > previous && r != next) Delete(guid, r);
                else kept.Add(r);
            }
            kept.Sort();
            for (int i = 0; i < kept.Count - MaxSnapshots; i++) Delete(guid, kept[i]);
        }
        static void Delete(string guid, int revision)
        {
            foreach (string ext in new[] { ".json", ".mask", ".main" }) File.Delete(SnapshotFile(guid, revision) + ext);
        }

        [InitializeOnLoadMethod]
        static void Register() { MacaronUndoHelper.Subscribe(Replay); }

        static void Replay()
        {
            if (SessionState.GetString(StateKey, "").Length == 0) return;
            var history = History.Load();
            bool changed = false;
            foreach (var e in history.entries)
            {
                if (!MacaronUndoHelper.TryGetRevision(e.marker, MarkerName, out int wanted) || wanted == e.revision) continue;
                try
                {
                    Restore(Snapshot.Load(SnapshotFile(e.guid, wanted)), Snapshot.Load(SnapshotFile(e.guid, e.revision)));
                    e.revision = wanted;
                    changed = true;
                }
                catch (Exception ex) { Debug.LogWarning("[lilMCR Edge Fade] " + ex.Message); }
            }
            if (changed) history.Save();
        }

        /// <summary>Puts the files back to how they were at Begin, after a failure.</summary>
        internal void Rollback() { Restore(before, null); }

        // displayed: what the files should hold now. Anything else was changed outside this history and is left alone.
        static void Restore(Snapshot state, Snapshot displayed)
        {
            string path = AssetDatabase.GUIDToAssetPath(state.guid);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Edge Fade material was moved or removed.");
            string stem = path.Substring(0, path.Length - 4);
            string mask = stem + "_Mask.png", main = stem + "_Main.png";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat || !EdgeFadeApply.IsOutput(path))
                throw new IOException("Missing or unowned Edge Fade material: " + path);
            if (displayed != null)
            {
                if (AssetImporter.GetAtPath(path).userData != displayed.metadata)
                    throw new IOException("Edge Fade metadata changed outside this operation: " + path);
                if (displayed.mask != null && !displayed.mask.Matches(mask))
                    throw new IOException("Edge Fade mask changed outside this operation: " + mask);
                if (displayed.main != null && !displayed.main.Matches(main))
                    throw new IOException("Edge Fade main texture changed outside this operation: " + main);
            }
            if (state.mask != null) state.mask.Restore(mask);
            if (state.main != null) state.main.Restore(main);
            EditorJsonUtility.FromJsonOverwrite(state.material, mat);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);
            var importer = AssetImporter.GetAtPath(path);
            if (importer.userData != state.metadata)
            {
                importer.userData = state.metadata;
                importer.SaveAndReimport();
            }
        }
    }
}
