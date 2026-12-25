#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace liltoon_MCR
{
    public static class MacaronWorldShadowReceivers
    {
        const int Bit = 128;
        static readonly string[] Groups = { "_Stencil", "_OutlineStencil" };

        const string CopySuffix = "_WSR";
        public const string MaterialFolderName = "WorldShadowMaterials";

        /// <summary>The fixed folder of an avatar's receiver materials, created when missing.</summary>
        public static string MaterialFolder(string avatarFolder)
        {
            string folder = avatarFolder.Replace('\\', '/').TrimEnd('/') + "/" + MaterialFolderName;
            MacaronCore.EnsureFolder(folder);
            return folder;
        }

        // Receiver copies of the avatar's materials.
        //   - Materials that do not test the stencil (Always / Disabled, Keep / Replace) write bit 128: the projection
        //     skips every pixel that carries it. A material that already writes a value keeps it in the lower bits.
        //   - Materials that test the stencil (Equal / NotEqual...: eyebrows through hair, FakeShadow) cannot write the
        //     bit and are reported. Their test must not see it either: the writers they depend on now store value | 128,
        //     so the copy reads and writes the lower 7 bits only (ReadMask / WriteMask & 127). Without that every such
        //     effect of the avatar stopped working once World Shadow was created.
        //   - A copy made by an earlier run that only this avatar uses is updated in place (with Undo): Create / Update
        //     no longer leaves one more set of materials behind each time, and material-swap animations that point
        //     at the copies keep the current capture key.
        //   - Materials that an animation clip or an MA toggle puts on get a copy too, and the clip key is moved to it. A clip
        //     shared with another avatar keeps its material and is named in the result.
        //   - Every copy is kept in "folder" (the avatar's fixed WorldShadowMaterials folder). A copy an earlier
        //     version left in a per-generation "WorldShadow N" folder is moved there (same GUID, references stay).
        public static string Apply(GameObject avatar, string folder, Vector4? capture = null)
        {
            var copies = new Dictionary<Material, Material>();
            var created = new List<Material>();
            var failed = new HashSet<Material>();
            var skipped = new HashSet<string>();
            Transform module = MacaronContainer.FindWorldShadow(avatar);
            Dictionary<string, Material> stored = null;     // copies already in the folder, by their source
            HashSet<Material> worn = null;                  // materials on this avatar's renderers right now
            // Clips and MA Material Setter / Swap put these on a renderer in game: collected while "From" still matches the renderers.
            List<Material> switched = SwitchedMaterials(avatar, module);
            HashSet<string> externalPaths = CollectExternalCopyPaths(avatar, module, folder, switched);
            // An avatar that already has its receiver folder keeps it (a renamed avatar, Create / Update and Repair
            // would otherwise point at different folders and move the copies back and forth).
            folder = HomeFolder(avatar, module, folder, externalPaths);
            // The receiver copy of a material, or null when it stays as it is.
            Material Receiver(Material source)
            {
                if(failed.Contains(source)) return null;
                bool canMark = CanMark(source);
                bool keyed = capture.HasValue && source.HasProperty("_MCR_WorldCapture");
                if(!canMark)
                {
                    skipped.Add(source.name);
                    if(ConflictsWithMarkBit(source))
                        Debug.LogWarning("[lilMCR World Shadow] Material '" + source.name + "' uses a custom stencil test exclusively on bit 128; its stencil ReadMask will be left untouched.");
                }
                bool own = IsOwnCopy(source) && !IsExternal(source, externalPaths);
                // Nothing to change on this material.
                if(canMark ? IsMarked(source) && !capture.HasValue : !keyed && !ReadsMarkBit(source))
                {
                    if(own) Relocate(source, folder);
                    return null;
                }
                Material copy;
                if(!copies.TryGetValue(source,out copy))
                {
                    string sourceKey = own ? null : SourceKey(source);
                    bool refresh = false;
                    if(own) copy = source;
                    else if(sourceKey != null)
                    {
                        // The copy an earlier run made of this material is still in the folder: it is used
                        // again, not doubled as "X_WSR 1".
                        if(stored == null) stored = StoredCopies(folder);
                        Material found;
                        if(stored.TryGetValue(sourceKey, out found) && found != null)
                        {
                            if(!IsExternal(found, externalPaths))
                            {
                                copy = found;
                                // Still worn by the avatar (a part added later was given the source instead of
                                // the copy): the copy is the one in use and holds every adjustment made since
                                // (Batch Settings, quality tier, masks, the capture key), so it is taken as it
                                // is. Not worn (the renderers went back to the source: Undo after an earlier
                                // Create): it is brought up to date from the source.
                                if(worn == null) worn = Worn(avatar, module, switched);
                                refresh = !worn.Contains(found);
                            }
                        }
                    }
                    bool inPlace = copy != null;
                    if(inPlace) Undo.RecordObject(copy, "Macaron World Shadow Receiver");
                    else
                    {
                        bool orphan = source.isVariant && source.parent == null;
                        if(!orphan)
                        {
                            copy = new Material(source) { name = CopyName(source.name) };
                            if(copy.isVariant) copy.parent = null;
                        }
                        if((copy == null || copy.isVariant) && source.shader != null)
                        {
                            if(copy != null) UnityEngine.Object.DestroyImmediate(copy);
                            copy = new Material(source.shader) { name = CopyName(source.name) };
                            copy.CopyPropertiesFromMaterial(source);
                        }
                        if(copy == null) return null;
                    }
                    if(refresh)
                    {
                        if(copy.isVariant) copy.parent = null;
                        if(copy.shader != source.shader) copy.shader = source.shader;
                        copy.CopyPropertiesFromMaterial(source);
                    }
                    // Marks the material as a receiver copy (its name may end in " 1" when the file name was
                    // taken) and remembers which material it was made from.
                    copy.SetOverrideTag(CopyTag, "1");
                    if(sourceKey != null) copy.SetOverrideTag(SourceTag, sourceKey);
                    if(canMark) Mark(copy);
                    else Unmask(copy);
                    if(keyed) copy.SetVector("_MCR_WorldCapture", capture.Value);
                    // Capture key set -> capture pass on; copies without a key keep it off.
                    MacaronCore.SyncCapturePass(copy);
                    MacaronCore.SyncShaderKeywords(copy);
                    if(inPlace)
                    {
                        EditorUtility.SetDirty(copy);
                        Relocate(copy, folder);
                    }
                    else
                    {
                        string path=AssetDatabase.GenerateUniqueAssetPath(folder+"/"+MacaronCore.SafeFileName(copy.name)+".mat");
                        try { if(!string.IsNullOrEmpty(path)) AssetDatabase.CreateAsset(copy, path); }
                        catch(System.Exception e) { Debug.LogException(e); }
                        if(string.IsNullOrEmpty(AssetDatabase.GetAssetPath(copy)))
                        {
                            UnityEngine.Object.DestroyImmediate(copy);
                            skipped.Add(source.name);
                            failed.Add(source);
                            return null;
                        }
                        created.Add(copy);
                    }
                    RecordOrigin(copy, source);
                    copies.Add(source,copy);
                }
                return copy;
            }

            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(module != null && r.transform.IsChildOf(module)) continue;
                var materials = r.sharedMaterials; bool changed = false;
                for(int i=0;i<materials.Length;i++)
                {
                    Material source = MacaronCore.UnwrapPreviewMaterial(materials[i]); if(source == null) continue;
                    Material copy = Receiver(source);
                    if(copy != null && materials[i] != copy) { materials[i]=copy; changed=true; }
                }
                if(changed)
                {
                    Undo.RecordObject(r,"Macaron Exclude Avatar Receiver"); r.sharedMaterials=materials;
                    EditorUtility.SetDirty(r);
                    if(PrefabUtility.IsPartOfPrefabInstance(r)) PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                }
            }
            foreach(Material m in switched) if(m != null) Receiver(m);
            var replaced = new Dictionary<Material, Material>();
            foreach(KeyValuePair<Material, Material> kv in copies) if(kv.Key != kv.Value) replaced.Add(kv.Key, kv.Value);
            List<string> kept = MacaronCore.RemapAvatarClipMaterials(avatar, replaced, "Macaron World Shadow Receiver");
            if(kept.Count > 0) MacaronCore.DeleteUnusedCopies(avatar, created);
            if(copies.Count > 0) MacaronCore.InvalidateOwnershipCache();
            string result = skipped.Count == 0 ? ML.T(" 已排除角色接收世界落影。") :
                ML.F(" 以下材質未能自動排除（不支援或已有自訂 Stencil）：{0}。這些部位仍可能收到投影。", string.Join(", ",skipped));
            foreach(string clip in kept) result += "\n" + ML.F("注意  {0} : 這個動畫也被其他角色使用（或是唯讀），仍會切換回共用的原材質。", clip);
            return result;
        }

        // Materials that the avatar's clips and MA toggles put on its own renderers (not the World Shadow module's).
        static List<Material> SwitchedMaterials(GameObject avatar, Transform module)
        {
            var result = new List<Material>();
            var all = MacaronCore.CollectClipMaterials(avatar);
            all.AddRange(MacaronCore.CollectSwitchedMaterials(avatar));
            foreach(KeyValuePair<Material, Renderer> kv in all)
                if(module == null || !kv.Value.transform.IsChildOf(module)) result.Add(MacaronCore.UnwrapPreviewMaterial(kv.Key));
            return result;
        }

        const string CopyTag = "MCR_WSR";               // override tag "1" on every receiver copy
        const string SourceTag = "MCR_WSRSource";       // override tag: "guid:localId" of the material it was made from
        // "_WSR", or "_WSR 1" (Unity's numbering when the file name was taken), at the end of a name.
        static readonly System.Text.RegularExpressions.Regex CopySuffixPattern = new System.Text.RegularExpressions.Regex(@"_WSR( \d+)?$");

        static string CopyName(string name)
        {
            const string legacySuffix = " (World Shadow Receiver Excluded)";
            while(true)
            {
                if(name.EndsWith(legacySuffix, System.StringComparison.Ordinal)) { name = name.Substring(0, name.Length - legacySuffix.Length); continue; }
                var match = CopySuffixPattern.Match(name);
                if(!match.Success) break;
                name = name.Substring(0, match.Index);
            }
            return name + CopySuffix;
        }

        // "guid:localId" of a material asset, null for a material that is not an asset.
        static string SourceKey(Material m)
        {
            string guid; long id;
            return AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out guid, out id) && !string.IsNullOrEmpty(guid) ? guid + ":" + id : null;
        }

        // Receiver copies stored in the folder, by the material they were made from.
        static Dictionary<string, Material> StoredCopies(string folder)
        {
            var result = new Dictionary<string, Material>();
            if(!AssetDatabase.IsValidFolder(folder)) return result;
            foreach(string guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
            {
                Material m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if(m == null) continue;
                string key = m.GetTag(SourceTag, false, "");
                if(key.Length > 0 && !result.ContainsKey(key)) result.Add(key, m);
            }
            return result;
        }

        // Collects all candidate _WSR copies (on avatar + stored in candidate folders) and queries cross-avatar ownership once.
        static HashSet<string> CollectExternalCopyPaths(GameObject avatar, Transform module, string defaultFolder, List<Material> switched)
        {
            var candidateFolders = new HashSet<string>(System.StringComparer.Ordinal);
            if(!string.IsNullOrEmpty(defaultFolder)) candidateFolders.Add(defaultFolder);
            var candidatePaths = new HashSet<string>(System.StringComparer.Ordinal);
            foreach(Material m in Worn(avatar, module, switched))
            {
                if(!IsOwnCopy(m)) continue;
                string mp = AssetDatabase.GetAssetPath(m);
                if(!string.IsNullOrEmpty(mp))
                {
                    candidatePaths.Add(mp);
                    string dir = System.IO.Path.GetDirectoryName(mp).Replace('\\', '/');
                    if(System.IO.Path.GetFileName(dir) == MaterialFolderName) candidateFolders.Add(dir);
                }
            }
            foreach(string dir in candidateFolders)
            {
                if(!AssetDatabase.IsValidFolder(dir)) continue;
                foreach(string guid in AssetDatabase.FindAssets("t:Material", new[] { dir }))
                {
                    string p = AssetDatabase.GUIDToAssetPath(guid);
                    if(!string.IsNullOrEmpty(p)) candidatePaths.Add(p);
                }
            }
            return MacaronCore.FindExternallyReferencedAssets(avatar, candidatePaths);
        }

        static bool IsExternal(Material m, HashSet<string> externalPaths)
        {
            string p = m != null ? AssetDatabase.GetAssetPath(m) : null;
            return !string.IsNullOrEmpty(p) && externalPaths != null && externalPaths.Contains(p);
        }

        // The receiver folder the avatar already uses (where one of its own non-shared copies is), else the given one.
        static string HomeFolder(GameObject avatar, Transform module, string folder, HashSet<string> externalPaths)
        {
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(module != null && r.transform.IsChildOf(module)) continue;
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null || !IsOwnCopy(m) || IsExternal(m, externalPaths)) continue;
                    string dir = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(m)).Replace('\\','/');
                    if(dir != folder && System.IO.Path.GetFileName(dir) == MaterialFolderName) return dir;
                }
            }
            return folder;
        }

        /// <summary>True for a World Shadow receiver copy made by this tool.</summary>
        public static bool IsReceiverCopy(Material m) { return m != null && IsOwnCopy(m); }

        // What "Restore the original materials" of the Converter puts back for this copy: the converter's record of
        // the source when it has one (a converted material: straight back to the avatar's original), else the source
        // itself (FakeShadow, Overlay, FurOnly and other materials that were never converted). Without a record such
        // a copy stayed on the avatar after Restore: deleting the generated folder then left the part without a
        // material, and a copy that writes value | 128 broke the stencil effects of the restored materials.
        static void RecordOrigin(Material copy, Material source)
        {
            if(copy == source) return;
            string path = AssetDatabase.GetAssetPath(copy);
            var importer = string.IsNullOrEmpty(path) ? null : AssetImporter.GetAtPath(path);
            if(importer == null) return;
            string sourcePath = AssetDatabase.GetAssetPath(source);
            var origin = string.IsNullOrEmpty(sourcePath) ? null : AssetImporter.GetAtPath(sourcePath);
            string data = origin != null ? origin.userData : null;
            if(string.IsNullOrEmpty(data) || !data.StartsWith(MacaronConverter.SourceTag, System.StringComparison.Ordinal))
            {
                string key = SourceKey(source);
                if(key == null) return;
                data = MacaronConverter.SourceTag + key;
            }
            if(importer.userData == data) return;
            importer.userData = data;
            // Save the material first, then write the .meta through a reimport. Writing only the .meta right after
            // CreateAsset left the asset database with an older timestamp than the file, and Unity logged
            // "Import Error Code:(4)" every time the material was drawn until it was reimported.
            AssetDatabase.SaveAssetIfDirty(copy);
            importer.SaveAndReimport();
        }

        // Moves a copy of an earlier version from its "WorldShadow N" folder into the avatar's receiver folder (same GUID:
        // every reference stays). A copy elsewhere is the output another tool made of a receiver copy, tags included: that
        // tool finds its files by their folder.
        static void Relocate(Material m, string folder)
        {
            string current = AssetDatabase.GetAssetPath(m);
            if(string.IsNullOrEmpty(current) || !AssetDatabase.IsMainAsset(m)) return;
            string parent = System.IO.Path.GetDirectoryName(current).Replace('\\','/');
            if(parent == folder || !System.IO.Path.GetFileName(parent).StartsWith("WorldShadow", System.StringComparison.Ordinal)) return;
            string error = AssetDatabase.MoveAsset(current, AssetDatabase.GenerateUniqueAssetPath(folder+"/"+System.IO.Path.GetFileName(current)));
            if(!string.IsNullOrEmpty(error)) Debug.LogWarning("[lilMCR World Shadow] " + error);
        }

        // A material asset this tool created earlier.
        static bool IsOwnCopy(Material m)
        {
            if(!AssetDatabase.Contains(m)) return false;
            return m.GetTag(CopyTag, false, "") == "1" || CopySuffixPattern.IsMatch(m.name);
        }

        // Materials on the avatar's own renderers (not the World Shadow module's) and those its clips and MA toggles switch to.
        static HashSet<Material> Worn(GameObject avatar, Transform module, List<Material> switched)
        {
            var worn = new HashSet<Material>();
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(module != null && r.transform.IsChildOf(module)) continue;
                foreach(Material m in r.sharedMaterials) if(m != null) worn.Add(m);
            }
            foreach(Material m in switched) if(m != null) worn.Add(m);
            return worn;
        }

        // Writes bit 128, keeping a value the material already writes (Always + Replace) in the lower bits.
        static void Mark(Material m)
        {
            foreach(string group in Groups)
            {
                if(!m.HasProperty(group+"Ref")) continue;
                bool writes = m.GetInt(group+"Comp") == (int)CompareFunction.Always && m.GetInt(group+"Pass") == (int)StencilOp.Replace;
                m.SetInt(group+"Ref", writes ? m.GetInt(group+"Ref") | Bit : Bit);
                m.SetInt(group+"WriteMask", writes ? m.GetInt(group+"WriteMask") | Bit : Bit);
                m.SetInt(group+"Comp", (int)CompareFunction.Always);
                m.SetInt(group+"Pass", (int)StencilOp.Replace);
            }
        }

        // A group that tests the stencil against a value below 128.
        static bool GroupReads(Material m,string g)
        {
            if(!m.HasProperty(g+"Ref") || !m.HasProperty(g+"Comp") || !m.HasProperty(g+"ReadMask")) return false;
            int comp = m.GetInt(g+"Comp");
            return comp != (int)CompareFunction.Always && comp != (int)CompareFunction.Disabled && (m.GetInt(g+"Ref") & Bit) == 0;
        }

        // True when unmasking bit 128 from ReadMask would zero the mask and break a custom stencil test
        // that specifically relies on bit 128 (e.g. Equal Ref=0 ReadMask=128).
        static bool GroupReadMaskDependsOnlyOnMarkBit(Material m, string g)
        {
            if(!GroupReads(m, g)) return false;
            int readMask = m.GetInt(g + "ReadMask");
            return (readMask & Bit) != 0 && (readMask & ~Bit & 255) == 0;
        }

        static bool ConflictsWithMarkBit(Material m)
        {
            foreach(string g in Groups)
                if(GroupReadMaskDependsOnlyOnMarkBit(m, g)) return true;
            return false;
        }

        // True when a stencil test of the material still sees bit 128 (or could clear it) and can be
        // safely unmasked without collapsing its ReadMask to 0.
        static bool ReadsMarkBit(Material m)
        {
            foreach(string g in Groups)
            {
                if(!GroupReads(m, g)) continue;
                if(GroupReadMaskDependsOnlyOnMarkBit(m, g)) continue;
                if((m.GetInt(g + "ReadMask") & Bit) != 0) return true;
                if(m.HasProperty(g + "WriteMask") && (m.GetInt(g + "WriteMask") & Bit) != 0) return true;
            }
            return false;
        }

        // Stencil tests ignore bit 128 and leave it as the materials underneath wrote it,
        // without altering any custom stencil group that exclusively tests bit 128.
        static void Unmask(Material m)
        {
            foreach(string g in Groups)
            {
                if(!GroupReads(m, g)) continue;
                if(GroupReadMaskDependsOnlyOnMarkBit(m, g))
                {
                    Debug.LogWarning("[lilMCR World Shadow] Skipped unmasking stencil bit 128 on material '" + m.name + "' (" + g + ") because its ReadMask exclusively tests bit 128; modifying it would break custom stencil visibility.");
                    continue;
                }
                m.SetInt(g + "ReadMask", m.GetInt(g + "ReadMask") & ~Bit & 255);
                if(m.HasProperty(g + "WriteMask")) m.SetInt(g + "WriteMask", m.GetInt(g + "WriteMask") & ~Bit & 255);
            }
        }

        static bool GroupMarked(Material m,string g)
        {
            return (m.GetInt(g+"Ref") & Bit)!=0 && (m.GetInt(g+"WriteMask") & Bit)!=0 &&
                m.GetInt(g+"Comp")== (int)CompareFunction.Always && m.GetInt(g+"Pass")== (int)StencilOp.Replace &&
                m.GetInt(g+"Fail")== (int)StencilOp.Keep && m.GetInt(g+"ZFail")== (int)StencilOp.Keep;
        }
        static bool IsMarked(Material m)
        {
            foreach(string g in Groups) if(m.HasProperty(g+"Ref") && !GroupMarked(m,g)) return false;
            return true;
        }
        static bool CanMark(Material m)
        {
            if(!m.HasProperty("_StencilRef")) return false;
            foreach(string g in Groups)
            {
                if(!m.HasProperty(g+"Ref")) continue;
                foreach(string suffix in new[]{"WriteMask","Comp","Pass","Fail","ZFail"})
                    if(!m.HasProperty(g+suffix)) return false;
                if(GroupMarked(m,g)) continue;
                bool supportedPass = m.GetInt(g+"Pass")==(int)StencilOp.Keep ||
                    m.GetInt(g+"Pass")==(int)StencilOp.Replace;
                if((m.GetInt(g+"Comp")!=(int)CompareFunction.Always && m.GetInt(g+"Comp")!=(int)CompareFunction.Disabled) || !supportedPass ||
                    m.GetInt(g+"Fail")!=(int)StencilOp.Keep || m.GetInt(g+"ZFail")!=(int)StencilOp.Keep) return false;
            }
            return true;
        }
    }
}
#endif
