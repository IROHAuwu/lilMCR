#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace liltoon_MCR
{
    // Shared by AO/contact shadow, depth rim, and world projection. PCSS's ForcePixel spot light
    // serves a different pass and must not be converted into this directional trigger.
    public static class MacaronDepthSource
    {
        /// <summary>True when avatar has a World Shadow rig, any lilMCR material (on renderers or animation clips)
        /// with depth features enabled, or any animation clip driving depth feature enable switches.</summary>
        public static bool NeedsDepthSource(GameObject avatar)
        {
            if(avatar == null) return false;
            return NeededWhateverMaterialsUse(avatar) || MacaronPrereqCache.HasAnyDepthFeatureEnabled(MacaronCore.CollectAvatarMaterials(avatar));
        }

        /// <summary>True when a World Shadow rig, or an animation or menu that can switch a depth feature on, needs the light.</summary>
        internal static bool NeededWhateverMaterialsUse(GameObject avatar)
        {
            return MacaronContainer.FindWorldShadow(avatar) != null || MacaronCore.HasAnimatedDepthProps(avatar);
        }

        /// <summary>
        /// Ensures an active, enabled Directional shadow light exists for avatar (creating under lilMCR/lilMCR_DepthSource
        /// when absent, or re-enabling/updating an existing canonical or legacy depth source in place).
        /// Returns true when a new holder object was created.
        /// </summary>
        public static bool Ensure(GameObject avatar)
        {
            if(avatar == null) return false;
            Transform holder = MacaronContainer.FindDepthSource(avatar);
            bool created = holder == null;
            if(created)
            {
                Transform container = MacaronContainer.EnsureRoot(avatar);
                var go = new GameObject(MacaronContainer.DepthSourceName);
                Undo.RegisterCreatedObjectUndo(go, "lilMCR Shared Depth Source");
                Undo.SetTransformParent(go.transform, container, false, "lilMCR Shared Depth Source");
                holder = go.transform;
            }
            else if(holder.parent != null && holder.parent.name == MacaronContainer.RootName)
            {
                MacaronContainer.EnsureRoot(avatar);
            }
            Light light = holder.GetComponentInChildren<Light>(true);
            // Reuse a depth light left under the World Shadow object. Only this exact owned path is touched;
            // other avatar / world lights are never collected or changed.
            Transform ws = MacaronContainer.FindWorldShadow(avatar);
            Transform legacy = ws != null ? ws.Find("Depth Source") : null;
            if(legacy != null && legacy.GetComponent<Light>() != null && MacaronContainer.CanRestructure(legacy.gameObject))
            {
                if(light == null)
                {
                    Undo.SetTransformParent(legacy, holder, false, "lilMCR Share Depth Light");
                    Undo.RecordObject(legacy.gameObject, "lilMCR Share Depth Light");
                    legacy.name = "Depth Light";
                    light = legacy.GetComponent<Light>();
                }
                else Undo.DestroyObjectImmediate(legacy.gameObject);
            }
            if(light == null)
            {
                var go = new GameObject("Depth Light");
                Undo.RegisterCreatedObjectUndo(go, "lilMCR Shared Depth Light");
                Undo.SetTransformParent(go.transform, holder, false, "lilMCR Shared Depth Light");
                light = Undo.AddComponent<Light>(go);
            }
            Undo.RecordObject(holder.gameObject, "lilMCR Shared Depth Light");
            Undo.RecordObject(light.gameObject, "lilMCR Shared Depth Light");
            Undo.RecordObject(light, "lilMCR Shared Depth Light");
            holder.gameObject.SetActive(true);
            light.gameObject.SetActive(true);
            light.enabled = true;
            light.type = LightType.Directional;
            light.color = Color.black;
            light.intensity = 0.001f;
            light.shadows = LightShadows.Hard;
            light.shadowStrength = 1f;
            light.shadowResolution = LightShadowResolution.Low;
            light.renderMode = LightRenderMode.ForceVertex;
            light.cullingMask = (1 << Layer("StereoLeft", 15)) | (1 << Layer("MirrorReflection", 18));
            light.lightmapBakeType = LightmapBakeType.Realtime;
            EditorUtility.SetDirty(holder.gameObject);
            EditorUtility.SetDirty(light.gameObject);
            EditorUtility.SetDirty(light);
            if(PrefabUtility.IsPartOfPrefabInstance(holder.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(holder.gameObject);
            if(PrefabUtility.IsPartOfPrefabInstance(light.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(light.gameObject);
            if(PrefabUtility.IsPartOfPrefabInstance(light)) PrefabUtility.RecordPrefabInstancePropertyModifications(light);
            MacaronPrereqCache.Invalidate();
            return created;
        }

        /// <summary>
        /// 1-click install / re-enable of the Depth Source, synced with Light Adjuster's managed-light FX layer
        /// in a single collapsed Undo step. Immediately unlocks depth-dependent UI across all open windows.
        /// </summary>
        public static bool InstallAndSync(GameObject avatar)
        {
            if(avatar == null || EditorUtility.IsPersistent(avatar)) return false;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Install Depth Source");
            int group = Undo.GetCurrentGroup();
            bool created = Ensure(avatar);
            MacaronLightAdjuster.SyncManagedLights(avatar);
            Undo.CollapseUndoOperations(group);
            MacaronPrereqCache.Invalidate();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            return created;
        }

        /// <summary>
        /// Removes the avatar's lilMCR Depth Source (or disables it cleanly if it is a non-restructurable Prefab Instance child).
        /// Returns true when a depth source was found and removed/disabled.
        /// </summary>
        public static bool Remove(GameObject avatar)
        {
            if(avatar == null || EditorUtility.IsPersistent(avatar)) return false;
            Transform holder = MacaronContainer.FindDepthSource(avatar);
            if(holder == null) return false;
            if(MacaronContainer.CanRestructure(holder.gameObject))
            {
                Undo.DestroyObjectImmediate(holder.gameObject);
                MacaronContainer.CleanupEmptyRoot(avatar);
            }
            else
            {
                Undo.RecordObject(holder.gameObject, "lilMCR Disable Depth Source");
                holder.gameObject.SetActive(false);
                EditorUtility.SetDirty(holder.gameObject);
                if(PrefabUtility.IsPartOfPrefabInstance(holder.gameObject))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(holder.gameObject);
                foreach(Light l in holder.GetComponentsInChildren<Light>(true))
                {
                    if(l == null) continue;
                    Undo.RecordObject(l, "lilMCR Disable Depth Source");
                    l.enabled = false;
                    EditorUtility.SetDirty(l);
                    if(PrefabUtility.IsPartOfPrefabInstance(l))
                        PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                }
            }
            MacaronPrereqCache.Invalidate();
            return true;
        }

        /// <summary>Removes the Depth Source and its light menu layer in one Undo step. Checks the avatar again first:
        /// returns false and changes nothing when something needs the light.</summary>
        public static bool RemoveUnused(GameObject avatar)
        {
            if(avatar == null || EditorUtility.IsPersistent(avatar)) return false;
            bool removed = false;
            if(!NeedsDepthSource(avatar))
            {
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("lilMCR Remove Depth Source");
                int group = Undo.GetCurrentGroup();
                removed = Remove(avatar);
                if(removed) MacaronLightAdjuster.SyncManagedLights(avatar);
                Undo.CollapseUndoOperations(group);
            }
            MacaronPrereqCache.Invalidate();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            return removed;
        }

        /// <summary>Notice and button for a light nothing uses. Returns true when the button was pressed.</summary>
        internal static bool DrawUnusedNotice(GameObject avatar)
        {
            EditorGUILayout.HelpBox(ML.T("這個角色的材質、動畫和選單都沒有用到深度光源，但它仍會算 1 盞燈，也會增加顯示卡的負擔。如果角色上有其他著色器需要它，請保留。"), MessageType.Info);
            if(!GUILayout.Button(ML.T("移除深度光源"), GUILayout.Height(22f))) return false;
            RemoveUnused(avatar);
            return true;
        }

        /// <summary>
        /// Disables Occlusion, Contact Shadow, and Depth Rim on avatar's lilMCR materials while keeping _MCR_Active = 1
        /// (so PCSS continues running), enables _MCR_NO_DEPTH_FX, removes/disables the Depth Source only when
        /// no remaining material, animation or World Shadow needs it, and syncs Light Adjuster in a single Undo group.
        /// Isolates any material referenced outside avatar (fast YAML ownership check) so other avatars / Prefabs are never mutated.
        /// </summary>
        public static int DisableDepthFeaturesForPcssOnly(GameObject avatar, ICollection<Material> exclude = null)
        {
            if(avatar == null || EditorUtility.IsPersistent(avatar)) return 0;

            var candidates = new List<Material>();
            var candidatePaths = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<Material>();
            void AddCandidate(Material m)
            {
                if(m == null || !seen.Add(m) || !MacaronCore.IsMacaronMaterial(m)) return;
                if(exclude != null && exclude.Contains(m)) return;
                bool needsChange = MacaronCore.UsesDepthFeatures(m)
                    || (m.HasProperty("_MCR_Active") && m.GetFloat("_MCR_Active") <= 0.5f)
                    || !m.IsKeywordEnabled(MacaronCore.KeywordNoDepthFx);
                if(!needsChange) return;
                candidates.Add(m);
                string p = AssetDatabase.GetAssetPath(m);
                if(!string.IsNullOrEmpty(p)) candidatePaths.Add(p);
            }
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(r == null) continue;
                foreach(Material m in r.sharedMaterials) AddCandidate(m);
            }
            // Also include lilMCR materials swapped in by avatar animation clips (MS-17).
            foreach(AnimationClip clip in MacaronCore.CollectAvatarAnimationClips(avatar))
            {
                if(clip == null) continue;
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    if(!typeof(Renderer).IsAssignableFrom(b.type)) continue;
                    var keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                    if(keys == null) continue;
                    foreach(ObjectReferenceKeyframe k in keys) AddCandidate(k.value as Material);
                }
            }
            // And the ones Modular Avatar's Material Setter / Swap switch to.
            foreach(KeyValuePair<Material, Renderer> kv in MacaronCore.CollectSwitchedMaterials(avatar)) AddCandidate(kv.Key);

            HashSet<string> externalPaths = candidatePaths.Count > 0
                ? MacaronCore.FindExternallyReferencedAssets(avatar, candidatePaths)
                : new HashSet<string>(StringComparer.Ordinal);

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Switch to PCSS-Only");
            int group = Undo.GetCurrentGroup();

            var remap = new Dictionary<Material, Material>();
            var isolatedMeta = new List<KeyValuePair<Material, Material>>();
            var resolved = new List<Material>(candidates.Count);
            string matFolder = MacaronCore.ConvertedMaterialsDir + "/" + MacaronCore.SafeFileName(avatar.name);
            bool ensuredFolder = false;

            for(int i = 0; i < candidates.Count; i++)
            {
                Material src = candidates[i];
                string srcPath = AssetDatabase.GetAssetPath(src);
                bool shared = !string.IsNullOrEmpty(srcPath) && externalPaths.Contains(srcPath);
                if(!shared)
                {
                    Undo.RecordObject(src, "lilMCR Switch to PCSS-Only");
                    resolved.Add(src);
                    continue;
                }

                Material copy = CloneStandaloneMaterial(src);
                if(copy == null)
                {
                    Debug.LogWarning("[lilMCR] Skipped shared material while switching to PCSS-Only (failed to isolate copy): " + src.name, src);
                    continue;
                }
                if(!ensuredFolder)
                {
                    MacaronCore.EnsureFolder(matFolder);
                    ensuredFolder = true;
                }
                string copyPath = AssetDatabase.GenerateUniqueAssetPath(matFolder + "/" + MacaronCore.SafeFileName(copy.name) + ".mat");
                try { AssetDatabase.CreateAsset(copy, copyPath); }
                catch(Exception) { }
                if(string.IsNullOrEmpty(AssetDatabase.GetAssetPath(copy)))
                {
                    UnityEngine.Object.DestroyImmediate(copy);
                    Debug.LogWarning("[lilMCR] Skipped shared material while switching to PCSS-Only (failed to save copy): " + src.name, src);
                    continue;
                }
                MacaronCore.MarkAssetExclusiveForAvatar(copyPath, avatar);
                remap[src] = copy;
                isolatedMeta.Add(new KeyValuePair<Material, Material>(copy, src));
                resolved.Add(copy);
            }

            if(remap.Count > 0)
            {
                foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
                {
                    if(r == null) continue;
                    Material[] slots = r.sharedMaterials;
                    bool changed = false;
                    for(int i = 0; i < slots.Length; i++)
                    {
                        Material repl;
                        if(slots[i] != null && remap.TryGetValue(slots[i], out repl))
                        {
                            slots[i] = repl;
                            changed = true;
                        }
                    }
                    if(changed)
                    {
                        Undo.RecordObject(r, "lilMCR Switch to PCSS-Only");
                        r.sharedMaterials = slots;
                        EditorUtility.SetDirty(r);
                        if(PrefabUtility.IsPartOfPrefabInstance(r)) PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                    }
                }
                List<string> kept = MacaronCore.RemapAvatarClipMaterials(avatar, remap, "lilMCR Switch to PCSS-Only");
                if(kept.Count > 0)
                {
                    Debug.LogWarning("[lilMCR] These animation clips are shared with other avatars (or read-only), so they still switch to the original material "
                        + "with its depth effects. Give this avatar its own copy of the clip to fix it:\n" + string.Join("\n", kept));
                    HashSet<Material> unused = MacaronCore.DeleteUnusedCopies(avatar, remap.Values);
                    resolved.RemoveAll(unused.Contains);
                    isolatedMeta.RemoveAll(kv => unused.Contains(kv.Key));
                }
            }

            for(int i = 0; i < resolved.Count; i++)
            {
                Material m = resolved[i];
                if(m.HasProperty("_MCR_Active") && m.GetFloat("_MCR_Active") <= 0.5f) m.SetFloat("_MCR_Active", 1f);
                if(m.HasProperty("_MCR_OccEnable")) m.SetFloat("_MCR_OccEnable", 0f);
                if(m.HasProperty("_MCR_ShadowEnable")) m.SetFloat("_MCR_ShadowEnable", 0f);
                if(m.HasProperty("_MCR_DepthRimEnable")) m.SetFloat("_MCR_DepthRimEnable", 0f);
                MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
            }

            if(!NeedsDepthSource(avatar))
            {
                Remove(avatar);
            }
            MacaronLightAdjuster.SyncManagedLights(avatar);
            Undo.CollapseUndoOperations(group);

            if(resolved.Count > 0) AssetDatabase.SaveAssets();
            for(int i = 0; i < isolatedMeta.Count; i++)
            {
                PreserveSourceMetadata(isolatedMeta[i].Key, isolatedMeta[i].Value);
            }

            MacaronPrereqCache.Invalidate();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            return resolved.Count;
        }

        private static Material CloneStandaloneMaterial(Material source)
        {
            if(source == null || source.shader == null) return null;
            Material copy = null;
            bool orphan = source.isVariant && source.parent == null;
            if(!orphan)
            {
                try { copy = new Material(source); }
                catch(Exception) { copy = null; }
                if(copy != null && copy.isVariant) copy.parent = null;
                if(copy != null && copy.isVariant)
                {
                    UnityEngine.Object.DestroyImmediate(copy);
                    copy = null;
                }
            }
            if(copy == null)
            {
                try
                {
                    copy = new Material(source.shader);
                    copy.CopyPropertiesFromMaterial(source);
                    if(copy.isVariant) copy.parent = null;
                }
                catch(Exception) { copy = null; }
            }
            if(copy != null)
            {
                copy.name = source.name.Replace(" (Instance)", string.Empty).TrimEnd();
                if(source.renderQueue != source.shader.renderQueue) copy.renderQueue = source.renderQueue;
            }
            return copy;
        }

        private static void PreserveSourceMetadata(Material copy, Material original)
        {
            if(copy == null || original == null) return;
            string copyPath = AssetDatabase.GetAssetPath(copy);
            AssetImporter dstImporter = string.IsNullOrEmpty(copyPath) ? null : AssetImporter.GetAtPath(copyPath);
            if(dstImporter == null) return;

            string origPath = AssetDatabase.GetAssetPath(original);
            AssetImporter srcImporter = string.IsNullOrEmpty(origPath) ? null : AssetImporter.GetAtPath(origPath);
            string data = srcImporter != null ? srcImporter.userData : null;
            if(string.IsNullOrEmpty(data) || !data.StartsWith(MacaronConverter.SourceTag, StringComparison.Ordinal))
            {
                string guid;
                long localId;
                if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(original, out guid, out localId) || string.IsNullOrEmpty(guid)) return;
                data = MacaronConverter.SourceTag + guid + ":" + localId;
            }
            if(dstImporter.userData == data) return;
            dstImporter.userData = data;
            AssetDatabase.SaveAssetIfDirty(copy);
            dstImporter.SaveAndReimport();
        }

        static int Layer(string name, int fallback) { int n = LayerMask.NameToLayer(name); return n < 0 ? fallback : n; }
    }
}
#endif
