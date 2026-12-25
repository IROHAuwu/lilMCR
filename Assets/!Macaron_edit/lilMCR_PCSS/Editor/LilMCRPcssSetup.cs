#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace lilMCR.PCSS
{
    /// <summary>
    /// Per-avatar setup of lilMCR PCSS (Macaron > lilMCR PCSS > Setup):
    ///  - switches the avatar's Macaron materials to the PCSS variants (same material, same values, Undo),
    ///  - creates the dedicated light "lilMCR_PCSS_Light" under the avatar root.
    /// Remove does the reverse. Macaron's own tools keep working on these materials.
    ///
    /// The light:
    ///  - black (_LightColor0 = 0): the world and other players get no light from it.
    ///  - its cookie carries the lilMCR signature and a per-avatar light ID (1..511, three base-8 digits in the corners);
    ///    the avatar's materials store the same ID, so another lilMCR avatar's light nearby is ignored.
    ///  - culling mask Player / PlayerLocal / MirrorReflection. Default (the avatar in the Unity editor) only with
    ///    "Editor preview", which Apply turns off again and which is never uploaded (LilMCRPcssBuildHook).
    ///  - the shadow is an extra multiply pass: it only darkens what Macaron drew; without the light nothing changes.
    /// </summary>
    public static class LilMCRPcssSetup
    {
        public const string RigName = liltoon_MCR.MacaronContainer.PcssLightName;
        public const string HeadingName = "Heading";
        public const string DirectionName = "Direction";
        public const string KeyLightName = "Key Light";
        public const string AssetFolder = liltoon_MCR.MacaronCore.GeneratedDir + "/lilMCR_PCSS";   // light cookies
        private const string LegacyAssetFolder = liltoon_MCR.MacaronCore.LegacyConvertedMaterialsDir + "/lilMCR_PCSS_Generated";
        private const string TransitionAssetFolder = liltoon_MCR.MacaronCore.ConvertedMaterialsDir + "/lilMCR_PCSS_Generated";

        public const string PropEnable = "_lilMCRPCSS_Enable";
        public const string PropReach = "_lilMCRPCSS_Reach";
        public const string PropLightId = "_lilMCRPCSS_LightId";
        public const string PropMaxLevel = "_lilMCRPCSS_MaxLevel";

        //------------------------------------------------------------------------------------------
        // Editor preview button (top of both windows)

        private static GUIStyle previewStyle;

        public static void PreviewButton(GameObject avatar)
        {
            if(avatar == null || FindLight(avatar) == null) return;
            bool on = IsEditorPreview(avatar);
            Color bg = GUI.backgroundColor;
            GUI.backgroundColor = on ? liltoon_MCR.MacaronGUI.Mint : liltoon_MCR.MacaronGUI.Lemon;
            string label = on ? PcssText.S("編輯器預覽：開（點擊關閉）") : PcssText.S("編輯器預覽：關（點擊在 Unity 中預覽影子）");
            string tip = PcssText.S("開啟後光源也會作用在 Default 圖層（Unity 編輯器中的角色）。關閉統一調整視窗或按「套用」時會自動關閉；上傳的角色不會帶有這個設定。");
            if(previewStyle == null) previewStyle = new GUIStyle(GUI.skin.button) { wordWrap = true, padding = new RectOffset(6, 6, 6, 7) };
            if(GUILayout.Button(new GUIContent(label, tip), previewStyle, GUILayout.ExpandWidth(true))) SetEditorPreview(avatar, !on);
            GUI.backgroundColor = bg;
        }

        // Cookie layout: must match lilmcr_pcss.hlsl (LMP_UV_*).
        private const string CookiePrefix = "lilMCR_PCSS_Cookie_";
        private const int CookieSize = 32;
        private const int MarkerBlock = 4;
        private const byte Signature = 64;            // 0.25
        private const int MaxLightId = 511;           // 3 digits base 8

        // Black light (color black, intensity 1 -> _LightColor0 = 0). Nothing else gets light from it; only this avatar's
        // materials react to it (the multiply shadow pass).
        private const float LightIntensity = 1f;
        private const float MaxLevel = 0.0005f;       // materials accept the light up to this _LightColor0 level
        private const float ReachMargin = 0.75f;      // meters added to the farthest renderer origin (body animation)

        //------------------------------------------------------------------------------------------
        // Avatar helpers

        // Same rule as Macaron's tools, so every window picks the same root for a selection.
        public static Transform FindAvatarRoot(Transform t)
        {
            return liltoon_MCR.MacaronCore.FindAvatarRoot(t);
        }

        public static GameObject SelectedAvatar()
        {
            GameObject go = Selection.activeGameObject;
            if(go == null || EditorUtility.IsPersistent(go)) return null;
            Transform root = FindAvatarRoot(go.transform);
            return root != null ? root.gameObject : null;
        }

        public static List<Renderer> AvatarRenderers(GameObject avatar)
        {
            List<Renderer> list = new List<Renderer>();
            if(avatar == null) return list;
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(r is SkinnedMeshRenderer || r is MeshRenderer) list.Add(r);
            }
            return list;
        }

        private static Transform ObjectSpaceTransform(Renderer r)
        {
            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            return smr != null && smr.rootBone != null ? smr.rootBone : r.transform;
        }

        public static bool IsMacaron(Material m) { return m != null && m.shader != null && LilMCRPcssGenerator.IsSourceName(m.shader.name); }
        public static bool IsPcss(Material m) { return m != null && m.shader != null && LilMCRPcssGenerator.IsPcssName(m.shader.name); }

        /// <summary>Macaron and PCSS materials of the avatar (each once).</summary>
        public static List<Material> AvatarMaterials(GameObject avatar)
        {
            List<Material> list = new List<Material>();
            HashSet<Material> seen = new HashSet<Material>();
            foreach(Renderer r in AvatarRenderers(avatar))
            {
                foreach(Material m in r.sharedMaterials)
                {
                    Material unwrapped = liltoon_MCR.MacaronCore.UnwrapPreviewMaterial(m);
                    if((IsMacaron(unwrapped) || IsPcss(unwrapped)) && seen.Add(unwrapped)) list.Add(unwrapped);
                }
            }
            return list;
        }

        /// <summary>PCSS materials of the avatar (each once): the worn ones, then those that only an animation clip or an
        /// MA Material Setter / Swap puts on. They all need the values of the avatar's light. Reads every clip: not for GUI events.</summary>
        internal static List<Material> AvatarPcssMaterials(GameObject avatar)
        {
            List<Material> list = AvatarMaterials(avatar).FindAll(IsPcss);
            if(avatar == null) return list;
            var seen = new HashSet<Material>(list);
            foreach(AnimationClip clip in liltoon_MCR.MacaronCore.CollectAvatarAnimationClips(avatar))
            {
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    if(!typeof(Renderer).IsAssignableFrom(b.type)) continue;
                    foreach(ObjectReferenceKeyframe key in AnimationUtility.GetObjectReferenceCurve(clip, b))
                    {
                        Material m = key.value as Material;
                        if(IsPcss(m) && seen.Add(m)) list.Add(m);
                    }
                }
            }
            foreach(KeyValuePair<Material, Renderer> kv in liltoon_MCR.MacaronCore.CollectSwitchedMaterials(avatar))
                if(IsPcss(kv.Key) && seen.Add(kv.Key)) list.Add(kv.Key);
            return list;
        }

        private static List<Renderer> TargetRenderers(GameObject avatar)
        {
            List<Renderer> list = new List<Renderer>();
            foreach(Renderer r in AvatarRenderers(avatar))
            {
                foreach(Material m in r.sharedMaterials)
                {
                    Material unwrapped = liltoon_MCR.MacaronCore.UnwrapPreviewMaterial(m);
                    if(IsMacaron(unwrapped) || IsPcss(unwrapped)) { list.Add(r); break; }
                }
            }
            return list;
        }

        public static string AvatarFolder(GameObject avatar)
        {
            return AssetFolder + "/" + liltoon_MCR.MacaronCore.SafeFileName(avatar.name);
        }

        //------------------------------------------------------------------------------------------
        // Direction of a new light (avatar space, x = right seen from the front, y = up, z = front). Change it in
        // Batch Settings. A little to the viewer's left, about 22 degrees up.

        private static readonly Vector3 DefaultDirectionVector = new Vector3(-0.1343283f, 0.3731343f, 0.9180015f);

        public static Vector3 DefaultDirection() { return DefaultDirectionVector.normalized; }

        /// <summary>Default direction of the light, used when a new light is created (Setup, conversion) and by the
        /// direction pad's "恢復預設方向". Always the add-on's own default: the PCSS light does not follow the contact
        /// shadow direction chosen in the Converter.</summary>
        public static Vector3 ConvertedDirection(GameObject avatar)
        {
            return DefaultDirection();
        }

        //------------------------------------------------------------------------------------------
        // Apply / remove

        public struct Result
        {
            public int Materials;
            public int LightId;
            public List<string> Missing;
            /// <summary>Other avatars / objects in the open scenes that use the same materials (they change too).</summary>
            public List<string> SharedWith;
        }

        /// <summary>Turns lilMCR PCSS on for the avatar.</summary>
        public static Result Apply(GameObject avatar, bool? selfOnly = null)
        {
            List<Material> selected = AvatarMaterials(avatar);
            foreach(Material m in AvatarPcssMaterials(avatar)) if(!selected.Contains(m)) selected.Add(m);
            return ApplyTargets(avatar, selfOnly, selected);
        }

        /// <summary>Converter bridge: filter before isolation so excluded renderer slots and animation bindings stay intact.</summary>
        public static bool ApplyConverted(GameObject avatar, ICollection<Material> converted)
        {
            if(avatar == null || converted == null || converted.Count == 0) return false;
            var allowed = new HashSet<Material>(converted);
            List<Material> selected = AvatarMaterials(avatar);
            selected.RemoveAll(m => !allowed.Contains(m));
            return selected.Count > 0 && ApplyTargets(avatar, null, selected).Materials > 0;
        }

        private static Result ApplyTargets(GameObject avatar, bool? selfOnly, List<Material> selected)
        {
            bool sharedSelfOnly = selfOnly ?? LilMCRPcssSharedShadow.Get(avatar);
            Result res = new Result { Missing = new List<string>(), SharedWith = new List<string>() };
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR PCSS Apply");
            int group = Undo.GetCurrentGroup();

            // A Material Variant cannot change its shader (Unity 2022): one that needs the PCSS shader gets an ordinary
            // copy with every inherited value, like the Converter does.
            List<Material> targets = IsolateSharedMaterials(avatar, selected, "lilMCR PCSS Apply", m => m.isVariant && IsMacaron(m));

            bool hadLight = FindLight(avatar) != null;
            Vector3 direction;
            // An existing light keeps its direction (set in Batch Settings); a new one starts from the default direction.
            if(!CurrentDirection(avatar, out direction)) direction = ConvertedDirection(avatar);
            int lightId;
            float reach = EnsureRig(avatar, direction, false, out lightId);
            res.LightId = lightId;
            // Apply tier default shadow resolution only when creating a new light or when unset, preserving manual overrides.
            int avatarTier = liltoon_MCR.MacaronCore.AppliedTier(avatar);
            int currentShadowRes = GetShadowResolution(avatar);
            if(avatarTier >= 0 && (!hadLight || currentShadowRes <= 0) && currentShadowRes != TierShadowResolution(avatarTier))
                SetShadowResolution(avatar, TierShadowResolution(avatarTier));
            Vector4? signature = ProjectionSignature(FindLight(avatar), avatar);

            foreach(Material m in targets)
            {
                Undo.RecordObject(m, "lilMCR PCSS Apply");
                if(IsMacaron(m))
                {
                    string target = LilMCRPcssGenerator.ToPcssName(m.shader.name);
                    Shader s = Shader.Find(target);
                    if(s == null) { if(!res.Missing.Contains(target)) res.Missing.Add(target); continue; }
                    if(!SwapShader(m, s))
                    {
                        Debug.LogWarning("[lilMCR PCSS] Could not switch the shader of " + m.name + " to " + target + "; left as it is.", m);
                        continue;
                    }
                    // Initialize only a conversion into PCSS, not an update of an existing PCSS material.
                    // Explicit assignment also clears stale saved values from earlier shader swaps.
                    if(m.HasProperty("_lilMCRPCSS_MinBlur")) m.SetFloat("_lilMCRPCSS_MinBlur", 3f);
                    if(m.HasProperty("_lilMCRPCSS_ShadowSaturation")) m.SetFloat("_lilMCRPCSS_ShadowSaturation", 0.1f);
                    // PCSS values of the material's quality tier (they could not be written before the swap).
                    int tier = liltoon_MCR.MacaronCore.AppliedTier(m);
                    if(tier >= 0) liltoon_MCR.MacaronCore.ApplyTierValues(m, tier, "_lilMCRPCSS_");
                }
                m.SetFloat(PropEnable, 1f);
                m.SetFloat(PropReach, reach);
                SetProjectionSignature(m, signature);
                m.SetFloat(PropLightId, lightId);
                if(m.HasProperty(LilMCRPcssSharedShadow.Property)) m.SetFloat(LilMCRPcssSharedShadow.Property, sharedSelfOnly ? 1f : 0f);
                if(m.HasProperty(PropMaxLevel)) m.SetFloat(PropMaxLevel, MaxLevel);
                liltoon_MCR.MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
                res.Materials++;
            }

            if(targets.Count > 0) UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            liltoon_MCR.MacaronLightAdjuster.SyncManagedLights(avatar);
            liltoon_MCR.MacaronPrereqCache.Invalidate();
            Undo.CollapseUndoOperations(group);
            AssetDatabase.SaveAssets();
            return res;
        }

        // Clones any material still referenced outside avatar (open scenes, unloaded prefabs/variants, animations) into
        // an avatar-exclusive folder and rebinds avatar's renderers, so neither Apply nor Remove mutates another avatar.
        // mustCopy: materials that need an avatar-exclusive ordinary copy even when nothing else uses them (a Material Variant
        // whose shader has to change). The copies are also bound in the avatar's own animation clips that swap materials,
        // so an outfit toggle does not put the original back.
        internal static List<Material> IsolateSharedMaterials(GameObject avatar, List<Material> materials, string undoName, Func<Material, bool> mustCopy = null)
        {
            var resolved = new List<Material>();
            if(avatar == null || materials == null || materials.Count == 0) return resolved;

            var candidatePaths = new HashSet<string>(StringComparer.Ordinal);
            foreach(Material m in materials)
            {
                if(m == null) continue;
                string p = AssetDatabase.GetAssetPath(m);
                if(!string.IsNullOrEmpty(p)) candidatePaths.Add(p);
            }

            HashSet<string> externalPaths = candidatePaths.Count > 0
                ? liltoon_MCR.MacaronCore.FindExternallyReferencedAssets(avatar, candidatePaths)
                : new HashSet<string>(StringComparer.Ordinal);

            var remap = new Dictionary<Material, Material>();
            string matFolder = AvatarFolder(avatar) + "/Materials";
            bool ensuredFolder = false;

            foreach(Material m in materials)
            {
                if(m == null) continue;
                string srcPath = AssetDatabase.GetAssetPath(m);
                bool copyNeeded = !string.IsNullOrEmpty(srcPath) && (externalPaths.Contains(srcPath) || (mustCopy != null && mustCopy(m)));
                if(!copyNeeded)
                {
                    resolved.Add(m);
                    continue;
                }

                Material clone = CloneMaterialAsset(m);
                if(clone == null)
                {
                    Debug.LogWarning("[lilMCR PCSS] Skipped shared material (failed to isolate copy): " + m.name);
                    continue;
                }

                if(!ensuredFolder)
                {
                    liltoon_MCR.MacaronCore.EnsureFolder(matFolder);
                    ensuredFolder = true;
                }
                string copyPath = AssetDatabase.GenerateUniqueAssetPath(matFolder + "/" + liltoon_MCR.MacaronCore.SafeFileName(m.name) + ".mat");
                try { AssetDatabase.CreateAsset(clone, copyPath); }
                catch(Exception) { }
                if(string.IsNullOrEmpty(AssetDatabase.GetAssetPath(clone)))
                {
                    UnityEngine.Object.DestroyImmediate(clone);
                    Debug.LogWarning("[lilMCR PCSS] Skipped shared material (failed to save copy): " + m.name);
                    continue;
                }
                PreserveMaterialSourceMetadata(clone, copyPath, m, srcPath);
                liltoon_MCR.MacaronCore.MarkAssetExclusiveForAvatar(copyPath, avatar);
                remap[m] = clone;
                resolved.Add(clone);
            }

            if(remap.Count > 0)
            {
                foreach(Renderer r in AvatarRenderers(avatar))
                {
                    Material[] slots = r.sharedMaterials;
                    bool changed = false;
                    for(int i = 0; i < slots.Length; i++)
                    {
                        Material replacement;
                        if(slots[i] != null && remap.TryGetValue(slots[i], out replacement))
                        {
                            slots[i] = replacement;
                            changed = true;
                        }
                    }
                    if(changed)
                    {
                        Undo.RecordObject(r, undoName);
                        r.sharedMaterials = slots;
                        EditorUtility.SetDirty(r);
                        if(PrefabUtility.IsPartOfPrefabInstance(r)) PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                    }
                }
                RemapAvatarClips(avatar, remap, undoName);
                // A clip that could not be changed keeps the original: drop the copy that nothing uses.
                var used = new HashSet<Material>(AvatarMaterials(avatar));
                used.UnionWith(AvatarPcssMaterials(avatar));
                foreach(Material copy in remap.Values)
                {
                    if(used.Contains(copy)) continue;
                    resolved.Remove(copy);
                    AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(copy));
                }
            }
            return resolved;
        }

        // Material-swap keys in the avatar's own clips follow the copies; a shared or read-only clip is reported.
        private static void RemapAvatarClips(GameObject avatar, Dictionary<Material, Material> remap, string undoName)
        {
            List<string> kept = liltoon_MCR.MacaronCore.RemapAvatarClipMaterials(avatar, remap, undoName);
            if(kept.Count > 0)
            {
                Debug.LogWarning("[lilMCR PCSS] These animation clips are shared with other avatars (or read-only), so they still switch to the original material; "
                    + "that part shows no lilMCR PCSS shadow while the clip is active. Give this avatar its own copy of the clip to fix it:\n" + string.Join("\n", kept));
            }
        }

        private static Material CloneMaterialAsset(Material source)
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
            if(copy != null && source.renderQueue != source.shader.renderQueue)
                copy.renderQueue = source.renderQueue;
            return copy;
        }

        private static void PreserveMaterialSourceMetadata(Material copy, string copyPath, Material source, string sourcePath)
        {
            if(copy == null || string.IsNullOrEmpty(copyPath)) return;
            var dstImporter = AssetImporter.GetAtPath(copyPath);
            if(dstImporter == null) return;

            var srcImporter = !string.IsNullOrEmpty(sourcePath) ? AssetImporter.GetAtPath(sourcePath) : null;
            string data = srcImporter != null ? srcImporter.userData : null;
            if(string.IsNullOrEmpty(data) || !data.StartsWith(liltoon_MCR.MacaronConverter.SourceTag, StringComparison.Ordinal))
            {
                string guid;
                long localId;
                if(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out guid, out localId) && !string.IsNullOrEmpty(guid))
                    data = liltoon_MCR.MacaronConverter.SourceTag + guid + ":" + localId;
            }
            if(string.IsNullOrEmpty(data) || dstImporter.userData == data) return;
            dstImporter.userData = data;
            AssetDatabase.SaveAssetIfDirty(copy);
            dstImporter.SaveAndReimport();
        }

        private static bool IsManagedCookiePath(string path, out string matchedRoot)
        {
            matchedRoot = null;
            if(string.IsNullOrEmpty(path)) return false;
            string[] roots = { AssetFolder, LegacyAssetFolder, TransitionAssetFolder };
            for(int i = 0; i < roots.Length; i++)
            {
                if(path.StartsWith(roots[i] + "/", StringComparison.Ordinal))
                {
                    matchedRoot = roots[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Takes lilMCR PCSS off the avatar: materials back to lilMCR and the light removed (Undo).
        /// deleteFiles also deletes this light's cookie (no Undo) when nothing else still uses it. Returns the material count.
        /// </summary>
        public static int Remove(GameObject avatar, bool deleteFiles)
        {
            Light light = FindLight(avatar);
            string cookiePath = light != null && light.cookie != null && IdFromCookie(light.cookie) > 0 ? AssetDatabase.GetAssetPath(light.cookie) : "";
            int n = Remove(avatar);
            if(deleteFiles)
            {
                string matchedRoot;
                if(IsManagedCookiePath(cookiePath, out matchedRoot) && !CookieInUse(cookiePath, avatar))
                {
                    string folder = Path.GetDirectoryName(cookiePath).Replace('\\', '/');
                    AssetDatabase.DeleteAsset(cookiePath);
                    if(AssetDatabase.IsValidFolder(folder) && AssetDatabase.FindAssets("", new[] { folder }).Length == 0)
                        AssetDatabase.DeleteAsset(folder);
                    if(AssetDatabase.IsValidFolder(matchedRoot) && AssetDatabase.FindAssets("", new[] { matchedRoot }).Length == 0)
                        AssetDatabase.DeleteAsset(matchedRoot);
                }
                ForgetCoverage(avatar);
                AssetDatabase.Refresh();
            }
            return n;
        }

        // Another light in the open scenes, or another prefab/variant/scene on disk, still references the cookie: keep it.
        private static bool CookieInUse(string cookiePath, GameObject avatar)
        {
            foreach(Light l in UnityEngine.Object.FindObjectsOfType<Light>(true))
            {
                if(l == null || EditorUtility.IsPersistent(l)) continue;
                if(avatar != null && l.transform.IsChildOf(avatar.transform)) continue;
                if(l.cookie != null && AssetDatabase.GetAssetPath(l.cookie) == cookiePath) return true;
            }
            return liltoon_MCR.MacaronCore.IsAssetReferencedOutsideAvatar(cookiePath, null);
        }

        public static int Remove(GameObject avatar)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR PCSS Remove");
            int group = Undo.GetCurrentGroup();
            int n = 0;

            var pcssTargets = new List<Material>();
            foreach(Material m in AvatarPcssMaterials(avatar))
            {
                if(Shader.Find(LilMCRPcssGenerator.ToSourceName(m.shader.name)) != null)
                    pcssTargets.Add(m);
            }

            List<Material> targets = IsolateSharedMaterials(avatar, pcssTargets, "lilMCR PCSS Remove", m => m.isVariant);
            foreach(Material m in targets)
            {
                if(!IsPcss(m)) continue;
                Shader s = Shader.Find(LilMCRPcssGenerator.ToSourceName(m.shader.name));
                if(s == null) continue;
                Undo.RecordObject(m, "lilMCR PCSS Remove");
                if(!SwapShader(m, s))
                {
                    Debug.LogWarning("[lilMCR PCSS] Could not switch the shader of " + m.name + " back to " + s.name + "; left as it is.", m);
                    continue;
                }
                EditorUtility.SetDirty(m);
                n++;
            }
            Transform rig = FindRig(avatar);
            if(rig != null)
            {
                if(liltoon_MCR.MacaronContainer.CanRestructure(rig.gameObject))
                {
                    Undo.DestroyObjectImmediate(rig.gameObject);
                    liltoon_MCR.MacaronContainer.CleanupEmptyRoot(avatar);
                }
                else
                {
                    Undo.RecordObject(rig.gameObject, "lilMCR PCSS Remove");
                    rig.gameObject.SetActive(false);
                    EditorUtility.SetDirty(rig.gameObject);
                    if(PrefabUtility.IsPartOfPrefabInstance(rig.gameObject))
                        PrefabUtility.RecordPrefabInstancePropertyModifications(rig.gameObject);
                    foreach(Light l in rig.GetComponentsInChildren<Light>(true))
                    {
                        if(l == null) continue;
                        Undo.RecordObject(l, "lilMCR PCSS Remove");
                        l.enabled = false;
                        EditorUtility.SetDirty(l);
                        if(PrefabUtility.IsPartOfPrefabInstance(l))
                            PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                    }
                }
            }
            liltoon_MCR.MacaronLightAdjuster.SyncManagedLights(avatar);
            liltoon_MCR.MacaronPrereqCache.Invalidate();
            Undo.CollapseUndoOperations(group);
            AssetDatabase.SaveAssets();
            return n;
        }

        // Shader swap that keeps every value (same property names) and the render queue,
        // and keeps lilMCR local keywords / world capture pass state in sync.
        // False (nothing changed) when the material refuses the shader, e.g. a Material Variant.
        private static bool SwapShader(Material m, Shader s)
        {
            if(m == null || s == null) return false;
            if(m.shader == s) return true;
            if(m.isVariant) return false;   // Unity 2022 refuses and logs "Trying to set shader on a Material Variant"
            int queue = m.renderQueue;
            bool custom = queue != m.shader.renderQueue;
            m.shader = s;
            if(m.shader != s) return false;
            if(custom) m.renderQueue = queue;
            liltoon_MCR.MacaronCore.SyncShaderKeywords(m);
            liltoon_MCR.MacaronCore.SyncCapturePass(m);
            return true;
        }

        public static Transform FindRig(GameObject avatar)
        {
            return liltoon_MCR.MacaronContainer.FindPcssRig(avatar);
        }

        public static Light FindLight(GameObject avatar)
        {
            Transform rig = FindRig(avatar);
            return rig != null ? rig.GetComponentInChildren<Light>(true) : null;
        }

        /// <summary>True when the avatar has at least one non-lilMCR material using a lilToon shader.</summary>
        public static bool HasConvertibleLilToonMaterials(GameObject avatar)
        {
            if(avatar == null) return false;
            foreach(Renderer r in AvatarRenderers(avatar))
            {
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null || m.shader == null || IsMacaron(m) || IsPcss(m)) continue;
                    if(m.shader.name.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            return false;
        }

        //------------------------------------------------------------------------------------------
        // Rig

        /// <summary>Converts an avatar-space direction (x = right seen from the front / avatar left, y = up, z = front)
        /// into spherical yaw/pitch degrees matching custom_insert.hlsl.</summary>
        public static void DirectionToYawPitch(Vector3 direction, out float yawDeg, out float pitchDeg)
        {
            Vector3 d = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
            pitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg, -89f, 89f);
            float horizSq = d.x * d.x + d.z * d.z;
            yawDeg = horizSq > 1e-8f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : 0f;
        }

        /// <summary>Converts spherical yaw/pitch degrees into an avatar-space unit direction matching custom_insert.hlsl.</summary>
        public static Vector3 YawPitchToDirection(float yawDeg, float pitchDeg)
        {
            float yaw = yawDeg * Mathf.Deg2Rad;
            float pitch = Mathf.Clamp(pitchDeg, -89f, 89f) * Mathf.Deg2Rad;
            float cp = Mathf.Cos(pitch);
            return new Vector3(Mathf.Sin(yaw) * cp, Mathf.Sin(pitch), Mathf.Cos(yaw) * cp);
        }

        private static float UniformScaleOf(Transform t)
        {
            if(t == null) return 1f;
            Matrix4x4 m = t.localToWorldMatrix;
            float s = (m.GetColumn(0).magnitude + m.GetColumn(1).magnitude + m.GetColumn(2).magnitude) / 3f;
            return Mathf.Max(s, 1e-4f);
        }

        /// <summary>Computes a localScale for a child aligned with its parent so its world scale becomes uniform.</summary>
        private static Vector3 UniformCompensatedLocalScale(Transform parent)
        {
            if(parent == null) return Vector3.one;
            Matrix4x4 m = parent.localToWorldMatrix;
            float sx = Mathf.Max(m.GetColumn(0).magnitude, 1e-4f);
            float sy = Mathf.Max(m.GetColumn(1).magnitude, 1e-4f);
            float sz = Mathf.Max(m.GetColumn(2).magnitude, 1e-4f);
            float avg = (sx + sy + sz) / 3f;
            if(Mathf.Abs(sx - avg) <= 1e-4f && Mathf.Abs(sy - avg) <= 1e-4f && Mathf.Abs(sz - avg) <= 1e-4f)
                return Vector3.one;
            return new Vector3(avg / sx, avg / sy, avg / sz);
        }

        static LilMCRPcssSetup()
        {
            liltoon_MCR.MacaronUndoHelper.Subscribe(EndDirectionDrag);
        }

        private static int legacyAvatarId, legacyLightId;
        private static string legacyPath;
        private static bool legacyValid, legacyResult;

        // The materials that the first SetDirection of a drag has isolated: the rest of the drag writes to these only.
        private static List<Material> dragTargets;
        private static int dragAvatarId;

        internal static void EndDirectionDrag()
        {
            legacyValid = false;
            dragTargets = null;
        }

        private static bool LegacyCurvesCached(GameObject avatar, Light light, bool reuse, out bool fresh,
            out string path, out int clips, out int curves)
        {
            string currentPath = AnimationUtility.CalculateTransformPath(light.transform, avatar.transform);
            if(reuse && legacyValid && legacyAvatarId == avatar.GetInstanceID()
                && legacyLightId == light.GetInstanceID() && legacyPath == currentPath)
            {
                fresh = false;
                path = currentPath;
                clips = curves = 0;
                return legacyResult;
            }
            fresh = true;
            legacyValid = false;
            legacyResult = HasLegacyLightAnimationCurves(avatar, light.transform, out path, out clips, out curves);
            legacyAvatarId = avatar.GetInstanceID();
            legacyLightId = light.GetInstanceID();
            legacyPath = currentPath;
            legacyValid = true;
            return legacyResult;
        }

        private static bool HasLegacyLightAnimationCurves(GameObject avatar, Transform lightTf, out string oldPathFromAvatar, out int affectedClips, out int affectedCurves)
        {
            oldPathFromAvatar = avatar != null && lightTf != null ? AnimationUtility.CalculateTransformPath(lightTf, avatar.transform) : string.Empty;
            affectedClips = 0;
            affectedCurves = 0;
            if(avatar == null || lightTf == null) return false;

            List<liltoon_MCR.MacaronCore.ScopedAnimationClip> scopedClips = liltoon_MCR.MacaronCore.CollectAvatarScopedAnimationClips(avatar);
            if(scopedClips == null || scopedClips.Count == 0) return false;

            var visited = new HashSet<(AnimationClip, Transform)>();
            for(int c = 0; c < scopedClips.Count; c++)
            {
                AnimationClip clip = scopedClips[c].Clip;
                Transform pathRoot = scopedClips[c].PathRoot;
                if(clip == null || pathRoot == null) continue;
                if(!lightTf.IsChildOf(pathRoot) && lightTf != pathRoot) continue;
                // Deduplicate by (clip, pathRoot) so a clip seen on a child Animator never masks the avatar-root scope.
                if(!visited.Add((clip, pathRoot))) continue;

                string pathFromRoot = AnimationUtility.CalculateTransformPath(lightTf, pathRoot);
                if(string.IsNullOrEmpty(pathFromRoot)) continue;

                EditorCurveBinding[] floatBindings = AnimationUtility.GetCurveBindings(clip);
                EditorCurveBinding[] objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
                int clipMatches = 0;
                if(floatBindings != null)
                {
                    for(int i = 0; i < floatBindings.Length; i++)
                    {
                        if(MatchesTransformPath(floatBindings[i].path, pathFromRoot)) clipMatches++;
                    }
                }
                if(objBindings != null)
                {
                    for(int i = 0; i < objBindings.Length; i++)
                    {
                        if(MatchesTransformPath(objBindings[i].path, pathFromRoot)) clipMatches++;
                    }
                }
                if(clipMatches > 0)
                {
                    affectedClips++;
                    affectedCurves += clipMatches;
                }
            }
            return affectedClips > 0;
        }

        private static bool MatchesTransformPath(string path, string prefix)
        {
            if(string.IsNullOrEmpty(path) || string.IsNullOrEmpty(prefix)) return false;
            if(string.Equals(path, prefix, StringComparison.Ordinal)) return true;
            return path.Length > prefix.Length && path.StartsWith(prefix, StringComparison.Ordinal) && path[prefix.Length] == '/';
        }

        private static bool EnsurePivotChildren(Transform rig, Light light, string undoLabel, out Transform headingTf, out Transform dirTf, out bool hierarchyChanged)
        {
            headingTf = rig != null ? rig.Find(HeadingName) : null;
            dirTf = headingTf != null ? headingTf.Find(DirectionName) : null;
            hierarchyChanged = false;
            if(rig == null) return false;

            if(light != null && (dirTf == null || light.transform.parent != dirTf))
            {
                if(!liltoon_MCR.MacaronContainer.CanRestructure(light.gameObject)) return false;
            }

            if(headingTf == null)
            {
                GameObject headingGo = new GameObject(HeadingName);
                Undo.RegisterCreatedObjectUndo(headingGo, undoLabel);
                Undo.SetTransformParent(headingGo.transform, rig, false, undoLabel);
                headingTf = headingGo.transform;
                hierarchyChanged = true;
            }
            if(dirTf == null)
            {
                GameObject dirGo = new GameObject(DirectionName);
                Undo.RegisterCreatedObjectUndo(dirGo, undoLabel);
                Undo.SetTransformParent(dirGo.transform, headingTf, false, undoLabel);
                dirTf = dirGo.transform;
                hierarchyChanged = true;
            }
            if(light != null && light.transform.parent != dirTf)
            {
                Undo.SetTransformParent(light.transform, dirTf, false, undoLabel);
                hierarchyChanged = true;
            }
            return true;
        }

        /// <summary>
        /// Upgrades an existing PCSS rig (legacy flat or spherical) to guarantee the Heading/Direction/Key Light
        /// spherical pivot without altering Light ID, Cookie, Range, SpotAngle, ShadowResolution, Preview mask, or
        /// initial world direction. Returns true when the pivot is ready and outputs initial (yawDeg, pitchDeg).
        /// </summary>
        public static bool EnsureSphericalPivotForAdjuster(GameObject avatar, out float initialYawDeg, out float initialPitchDeg)
        {
            initialYawDeg = 0f;
            initialPitchDeg = 0f;
            if(avatar == null) return false;
            Transform rig = FindRig(avatar);
            if(rig == null || !rig.gameObject.activeSelf) return false;
            Light light = rig.GetComponentInChildren<Light>(true);
            if(light == null) return false;

            Transform headingTf = rig.Find(HeadingName);
            Transform dirTf = headingTf != null ? headingTf.Find(DirectionName) : null;
            if(headingTf != null && dirTf != null && light.transform.parent == dirTf)
            {
                initialYawDeg = -Mathf.DeltaAngle(0f, headingTf.localEulerAngles.y);
                initialPitchDeg = Mathf.Clamp(-Mathf.DeltaAngle(0f, dirTf.localEulerAngles.x), -89f, 89f);
                return true;
            }

            Transform root = avatar.transform;
            Bounds bounds = AvatarBounds(avatar);
            Vector3 centerWS = AvatarCenter(avatar, bounds);
            Vector3 vecWS = light.transform.position - centerWS;
            float distance = vecWS.magnitude;
            if(distance < 1e-4f) return false;

            Vector3 dirWS = vecWS / distance;
            Vector3 d = new Vector3(Vector3.Dot(dirWS, -root.right), Vector3.Dot(dirWS, root.up), Vector3.Dot(dirWS, root.forward));
            DirectionToYawPitch(d, out initialYawDeg, out initialPitchDeg);

            if(HasLegacyLightAnimationCurves(avatar, light.transform, out string oldLightPath, out int legacyClips, out int legacyCurves))
            {
                Debug.LogWarning("[lilMCR PCSS] Kept legacy Key Light hierarchy at '" + oldLightPath
                    + "' because " + legacyCurves + " animation curve(s) in " + legacyClips
                    + " clip(s) reference this path. Migrate or duplicate those animations before upgrading to the spherical pivot.");
                return false;
            }
            bool hierarchyChanged;
            if(!EnsurePivotChildren(rig, light, "lilMCR PCSS Spherical Pivot", out headingTf, out dirTf, out hierarchyChanged))
                return false;

            Undo.RecordObject(rig, "lilMCR PCSS Spherical Pivot");
            Undo.RecordObject(headingTf.gameObject, "lilMCR PCSS Spherical Pivot");
            Undo.RecordObject(headingTf, "lilMCR PCSS Spherical Pivot");
            Undo.RecordObject(dirTf.gameObject, "lilMCR PCSS Spherical Pivot");
            Undo.RecordObject(dirTf, "lilMCR PCSS Spherical Pivot");
            Undo.RecordObject(light.transform, "lilMCR PCSS Spherical Pivot");

            rig.localPosition = rig.parent != null ? rig.parent.InverseTransformPoint(centerWS) : centerWS;
            rig.rotation = root.rotation;
            rig.localScale = UniformCompensatedLocalScale(rig.parent);

            headingTf.gameObject.SetActive(true);
            headingTf.localPosition = Vector3.zero;
            headingTf.localRotation = Quaternion.Euler(0f, -initialYawDeg, 0f);
            headingTf.localScale = Vector3.one;

            dirTf.gameObject.SetActive(true);
            dirTf.localPosition = Vector3.zero;
            dirTf.localRotation = Quaternion.Euler(-initialPitchDeg, 0f, 0f);
            dirTf.localScale = Vector3.one;

            float localDistance = distance / UniformScaleOf(rig);
            light.transform.localPosition = new Vector3(0f, 0f, localDistance);
            light.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            light.transform.localScale = Vector3.one;

            EditorUtility.SetDirty(rig);
            EditorUtility.SetDirty(headingTf.gameObject);
            EditorUtility.SetDirty(headingTf);
            EditorUtility.SetDirty(dirTf.gameObject);
            EditorUtility.SetDirty(dirTf);
            EditorUtility.SetDirty(light.transform);
            if(PrefabUtility.IsPartOfPrefabInstance(rig)) PrefabUtility.RecordPrefabInstancePropertyModifications(rig);
            if(PrefabUtility.IsPartOfPrefabInstance(headingTf.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(headingTf.gameObject);
            if(PrefabUtility.IsPartOfPrefabInstance(headingTf)) PrefabUtility.RecordPrefabInstancePropertyModifications(headingTf);
            if(PrefabUtility.IsPartOfPrefabInstance(dirTf.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(dirTf.gameObject);
            if(PrefabUtility.IsPartOfPrefabInstance(dirTf)) PrefabUtility.RecordPrefabInstancePropertyModifications(dirTf);
            if(PrefabUtility.IsPartOfPrefabInstance(light.transform)) PrefabUtility.RecordPrefabInstancePropertyModifications(light.transform);
            return true;
        }

        /// <summary>
        /// Creates or updates the light for a direction in avatar space. Returns the reach (meters) the materials need,
        /// and the light ID.
        /// </summary>
        public static float EnsureRig(GameObject avatar, Vector3 direction, bool keepPreview, out int lightId)
        {
            bool hierarchyChanged;
            return EnsureRig(avatar, direction, keepPreview, out lightId, out hierarchyChanged);
        }

        private static float EnsureRig(GameObject avatar, Vector3 direction, bool keepPreview, out int lightId, out bool hierarchyChanged, bool reuseLegacy = false)
        {
            hierarchyChanged = false;
            Transform root = avatar.transform;
            Bounds bounds = AvatarBounds(avatar);
            Vector3 centerWS = AvatarCenter(avatar, bounds);
            // Tight radius (the cone decides how many shadow-map texels land on the avatar), times the user's coverage.
            float radius = AvatarRadius(avatar, centerWS, bounds) * GetCoverage(avatar);

            Vector3 d = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
            float yawDeg, pitchDeg;
            DirectionToYawPitch(d, out yawDeg, out pitchDeg);
            Vector3 clampedD = YawPitchToDirection(yawDeg, pitchDeg);
            // avatar space -> world: x = right seen from the front (= the avatar's left), y = up, z = the avatar's front
            Vector3 dirWS = (-root.right * clampedD.x + root.up * clampedD.y + root.forward * clampedD.z).normalized;

            float distance = Mathf.Max(1.2f, radius * 2.2f);
            Vector3 lightWS = centerWS + dirWS * distance;
            // Cover the radius plus the soft cone edge, nothing more.
            float spotAngle = Mathf.Clamp(2f * Mathf.Atan(radius * 1.08f / distance) * Mathf.Rad2Deg, 10f, 120f);

            Transform rig = FindRig(avatar);
            string undoName = rig == null ? "lilMCR PCSS Add Light" : "lilMCR PCSS Update Light";
            Transform headingTf = null;
            Transform dirTf = null;
            Light light;
            bool usePivot;
            if(rig == null)
            {
                Transform container = liltoon_MCR.MacaronContainer.EnsureRoot(avatar);
                GameObject holder = new GameObject(RigName);
                Undo.RegisterCreatedObjectUndo(holder, "lilMCR PCSS Add Light");
                Undo.SetTransformParent(holder.transform, container, false, "lilMCR PCSS Add Light");
                rig = holder.transform;

                bool dummyChanged;
                usePivot = EnsurePivotChildren(rig, null, "lilMCR PCSS Add Light", out headingTf, out dirTf, out dummyChanged);
                GameObject lightObject = new GameObject(KeyLightName);
                Undo.RegisterCreatedObjectUndo(lightObject, "lilMCR PCSS Add Light");
                Undo.SetTransformParent(lightObject.transform, usePivot ? dirTf : rig, false, "lilMCR PCSS Add Light");
                light = Undo.AddComponent<Light>(lightObject);
                hierarchyChanged = true;
            }
            else
            {
                if(rig.parent != null && rig.parent.name == liltoon_MCR.MacaronContainer.RootName)
                    liltoon_MCR.MacaronContainer.EnsureRoot(avatar);
                light = rig.GetComponentInChildren<Light>(true);
                if(light == null)
                {
                    usePivot = EnsurePivotChildren(rig, null, "lilMCR PCSS Add Light", out headingTf, out dirTf, out hierarchyChanged);
                    GameObject lightObject = new GameObject(KeyLightName);
                    Undo.RegisterCreatedObjectUndo(lightObject, "lilMCR PCSS Add Light");
                    Undo.SetTransformParent(lightObject.transform, usePivot ? dirTf : rig, false, "lilMCR PCSS Add Light");
                    light = Undo.AddComponent<Light>(lightObject);
                    hierarchyChanged = true;
                }
                else
                {
                    headingTf = rig.Find(HeadingName);
                    dirTf = headingTf != null ? headingTf.Find(DirectionName) : null;
                    bool alreadyOnPivot = headingTf != null && dirTf != null && light.transform.parent == dirTf;
                    if(alreadyOnPivot)
                    {
                        usePivot = true;
                        hierarchyChanged = false;
                    }
                    else if(LegacyCurvesCached(avatar, light, reuseLegacy, out bool fresh, out string oldLightPath, out int legacyClips, out int legacyCurves))
                    {
                    if(fresh) Debug.LogWarning("[lilMCR PCSS] Kept legacy Key Light hierarchy at '" + oldLightPath
                            + "' because " + legacyCurves + " animation curve(s) in " + legacyClips
                            + " clip(s) reference this path. Migrate or duplicate those animations before upgrading to the spherical pivot.");
                        usePivot = false;
                        hierarchyChanged = false;
                    }
                    else
                    {
                        usePivot = EnsurePivotChildren(rig, light, "lilMCR PCSS Update Light", out headingTf, out dirTf, out hierarchyChanged);
                    }
                }
            }
            // A new light is recorded too: redo would bring it back without its direction and settings otherwise.
            Undo.RecordObject(rig.gameObject, undoName);
            Undo.RecordObject(rig, undoName);
            if(usePivot)
            {
                Undo.RecordObject(headingTf.gameObject, undoName);
                Undo.RecordObject(headingTf, undoName);
                Undo.RecordObject(dirTf.gameObject, undoName);
                Undo.RecordObject(dirTf, undoName);
            }
            Undo.RecordObject(light.transform, undoName);
            Undo.RecordObject(light, undoName);
            Undo.RecordObject(light.gameObject, undoName);

            // Keep the light ID of an existing light (materials set up earlier keep matching); otherwise pick a new one.
            lightId = IdFromCookie(light.cookie);
            if(lightId <= 0) lightId = UnityEngine.Random.Range(1, MaxLightId + 1);

            rig.gameObject.SetActive(true);
            light.gameObject.SetActive(true);
            if(usePivot)
            {
                rig.localPosition = rig.parent != null ? rig.parent.InverseTransformPoint(centerWS) : centerWS;
                rig.rotation = root.rotation;
                rig.localScale = UniformCompensatedLocalScale(rig.parent);

                headingTf.gameObject.SetActive(true);
                headingTf.localPosition = Vector3.zero;
                headingTf.localRotation = Quaternion.Euler(0f, -yawDeg, 0f);
                headingTf.localScale = Vector3.one;

                dirTf.gameObject.SetActive(true);
                dirTf.localPosition = Vector3.zero;
                dirTf.localRotation = Quaternion.Euler(-pitchDeg, 0f, 0f);
                dirTf.localScale = Vector3.one;

                float localDistance = distance / UniformScaleOf(rig);
                light.transform.localPosition = new Vector3(0f, 0f, localDistance);
                light.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                light.transform.localScale = Vector3.one;
                lightWS = light.transform.position;
            }
            else
            {
                Vector3 up = Mathf.Abs(Vector3.Dot(dirWS, root.up)) > 0.98f ? root.forward : root.up;
                rig.localPosition = Vector3.zero;
                rig.localRotation = Quaternion.identity;
                rig.localScale = Vector3.one;
                light.transform.position = lightWS;
                light.transform.rotation = Quaternion.LookRotation(centerWS - lightWS, up);
                light.transform.localScale = Vector3.one;
            }

            light.enabled = true;
            light.type = LightType.Spot;
            light.color = Color.black;
            light.intensity = LightIntensity;
            light.range = distance + radius * 1.1f + 0.2f;      // just past the far side of the avatar
            // Encode the cookie ID in a sub-degree part of the cone angle.
            // Round upward so the original coverage is never reduced.
            light.spotAngle = Mathf.Ceil(spotAngle) + lightId / 1024f;
            if(light.cookie == null || IdFromCookie(light.cookie) != lightId)
                light.cookie = EnsureCookie(AvatarFolder(avatar), lightId);
            light.shadows = LightShadows.Hard;                  // filtered by lilMCR PCSS
            light.shadowStrength = 1f;
            light.shadowResolution = UnityEngine.Rendering.LightShadowResolution.VeryHigh;
            if(light.shadowCustomResolution <= 0) light.shadowCustomResolution = DefaultShadowResolution;
            light.shadowRadius = GetCoverage(avatar);           // see CoverageFromLight
            light.shadowBias = 0f;
            light.shadowNormalBias = 0f;
            // Keep the reserved self-depth band close to the emitter rather than near the avatar.
            // A distant near plane lets nearby foreign hair/props enter that band.
            light.shadowNearPlane = 0.01f;
            light.renderMode = LightRenderMode.ForcePixel;   // must be a pixel light (ForwardAdd)
            light.lightmapBakeType = LightmapBakeType.Realtime;
            bool preview = keepPreview && (light.cullingMask & DefaultLayerBit) != 0;
            light.cullingMask = RuntimeLayers() | (preview ? DefaultLayerBit : 0);   // Apply turns the editor preview off
            EditorUtility.SetDirty(light);
            EditorUtility.SetDirty(light.transform);
            EditorUtility.SetDirty(light.gameObject);
            EditorUtility.SetDirty(rig);
            EditorUtility.SetDirty(rig.gameObject);
            if(usePivot)
            {
                EditorUtility.SetDirty(headingTf);
                EditorUtility.SetDirty(headingTf.gameObject);
                EditorUtility.SetDirty(dirTf);
                EditorUtility.SetDirty(dirTf.gameObject);
                if(PrefabUtility.IsPartOfPrefabInstance(headingTf.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(headingTf.gameObject);
                if(PrefabUtility.IsPartOfPrefabInstance(headingTf)) PrefabUtility.RecordPrefabInstancePropertyModifications(headingTf);
                if(PrefabUtility.IsPartOfPrefabInstance(dirTf.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(dirTf.gameObject);
                if(PrefabUtility.IsPartOfPrefabInstance(dirTf)) PrefabUtility.RecordPrefabInstancePropertyModifications(dirTf);
            }
            if(PrefabUtility.IsPartOfPrefabInstance(rig.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(rig.gameObject);
            if(PrefabUtility.IsPartOfPrefabInstance(rig)) PrefabUtility.RecordPrefabInstancePropertyModifications(rig);
            if(PrefabUtility.IsPartOfPrefabInstance(light.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(light.gameObject);
            if(PrefabUtility.IsPartOfPrefabInstance(light.transform)) PrefabUtility.RecordPrefabInstancePropertyModifications(light.transform);
            if(PrefabUtility.IsPartOfPrefabInstance(light)) PrefabUtility.RecordPrefabInstancePropertyModifications(light);

            // Reach: farthest object-space origin of a renderer (what the shader compares against) plus a margin.
            // Use the worst-case sphere distance (centerWS -> origin + distance) so rotating the spherical pivot
            // to any angle in game never drops shadows on distant sub-meshes, and normalize by each renderer's
            // world X-axis scale so the shader's scale-adjusted reach stays valid under runtime Avatar Scaling.
            float reach = 0f;
            foreach(Renderer r in TargetRenderers(avatar))
            {
                Transform t = ObjectSpaceTransform(r);
                float dist = Mathf.Max(Vector3.Distance(t.position, lightWS), Vector3.Distance(t.position, centerWS) + distance);
                float scaleX = Mathf.Max(t.localToWorldMatrix.GetColumn(0).magnitude, 0.01f);
                reach = Mathf.Max(reach, (dist + ReachMargin) / scaleX);
            }
            if(reach <= 0f)
            {
                float rootScale = Mathf.Max(avatar.transform.localToWorldMatrix.GetColumn(0).magnitude, 0.01f);
                reach = (distance + radius + ReachMargin) / rootScale;
            }
            return reach;
        }

        // Computed once per avatar (it walks the renderers) and written to every material.
        public static Vector4? ProjectionSignature(Light light, GameObject avatar)
        {
            if(light == null) return null;
            float halfAngle = light.spotAngle * Mathf.Deg2Rad * 0.5f;
            float cotangent = 1f / Mathf.Tan(halfAngle);
            // Less than half an ID step; compare matrix values without per-vertex atan.
            float tolerance = (1f + cotangent * cotangent) * Mathf.Deg2Rad * (0.35f / 1024f) * 0.5f;
            Bounds bounds = AvatarBounds(avatar);
            Vector3 center = AvatarCenter(avatar, bounds);
            float radius = AvatarRadius(avatar, center, bounds) * GetCoverage(avatar);
            float originalNear = Mathf.Max(0.1f, Vector3.Distance(light.transform.position, center) - radius * 1.5f);
            // Extend the original caster interval toward the light for pose margin.
            float sourceNear = originalNear * 0.5f;
            return new Vector4(cotangent, tolerance, sourceNear / light.range, 0f);
        }

        private static void SetProjectionSignature(Material material, Vector4? signature)
        {
            if(signature.HasValue && material.HasProperty("_lilMCRPCSS_Projection")) material.SetVector("_lilMCRPCSS_Projection", signature.Value);
        }

        // VRChat avatar layers. Other players standing inside the light's narrow cone still draw one extra (black, so
        // invisible) pass and cast into the shadow map; the cone and range are kept as small as the avatar allows.
        private static int RuntimeLayers()
        {
            return (1 << LayerOr("Player", 9)) | (1 << LayerOr("PlayerLocal", 10)) | (1 << LayerOr("MirrorReflection", 18));
        }

        private const int DefaultLayerBit = 1 << 0;

        public static bool IsEditorPreview(GameObject avatar)
        {
            Light l = FindLight(avatar);
            return l != null && (l.cullingMask & DefaultLayerBit) != 0;
        }

        public static void SetEditorPreview(GameObject avatar, bool on)
        {
            Light l = FindLight(avatar);
            if(l == null) return;
            Undo.RecordObject(l, "lilMCR PCSS Editor Preview");
            l.cullingMask = on ? (l.cullingMask | DefaultLayerBit) : (l.cullingMask & ~DefaultLayerBit);
            EditorUtility.SetDirty(l);
        }

        /// <summary>For the avatar that is being built (a copy): the light keeps the runtime layers only, without Undo.
        /// Every lilMCR PCSS light under the avatar is covered. Returns true when the preview was on.</summary>
        public static bool ClearEditorPreviewForBuild(GameObject avatar)
        {
            if(avatar == null) return false;
            bool cleared = false;
            foreach(Light l in avatar.GetComponentsInChildren<Light>(true))
            {
                if((l.cullingMask & DefaultLayerBit) == 0) continue;
                Transform t = l.transform;
                // By the cookie (the light may have been moved or renamed by a build tool), or by the rig's name.
                bool ours = l.cookie != null && l.cookie.name.StartsWith(CookiePrefix, StringComparison.Ordinal);
                for(; !ours && t != null && t != avatar.transform.parent; t = t.parent)
                    if(t.name == RigName) { ours = true; break; }
                if(!ours) continue;
                l.cullingMask &= ~DefaultLayerBit;
                cleared = true;
            }
            return cleared;
        }

        private static int LayerOr(string name, int fallback)
        {
            int layer = LayerMask.NameToLayer(name);
            return layer >= 0 ? layer : fallback;
        }

        //------------------------------------------------------------------------------------------
        // Direction and shadow map resolution (Batch Settings)
        //   Avatar space as Macaron: x = right seen from the front (= the avatar's left), y = up, z = the avatar's front.

        public const int DefaultShadowResolution = 2048;
        public static readonly int[] ShadowResolutions = { 1024, 2048, 4096, 8192 };

        /// <summary>Direction (avatar space) from the avatar center to the existing light. false when there is no light.</summary>
        public static bool CurrentDirection(GameObject avatar, out Vector3 direction)
        {
            direction = Vector3.forward;
            Light l = FindLight(avatar);
            if(l == null) return false;
            Transform root = avatar.transform;
            Vector3 w = l.transform.position - AvatarCenter(avatar, AvatarBounds(avatar));
            if(w.sqrMagnitude < 1e-8f) return false;
            w.Normalize();
            direction = new Vector3(Vector3.Dot(w, -root.right), Vector3.Dot(w, root.up), Vector3.Dot(w, root.forward));
            return true;
        }

        /// <summary>Moves the light to the direction (avatar space) and updates the materials' reach. Keeps the editor preview.</summary>
        public static void SetDirection(GameObject avatar, Vector3 direction)
        {
            SetDirection(avatar, direction, true);
        }

        /// <param name="isolate">false while the user drags the direction pad or the coverage slider: the mouse down that
        /// started the drag has already isolated the materials. The ownership check behind IsolateSharedMaterials reads the
        /// project's scenes and prefabs (seconds) each time its 2 s cache runs out, which froze the drag every few seconds.</param>
        public static void SetDirection(GameObject avatar, Vector3 direction, bool isolate)
        {
            if(FindLight(avatar) == null) return;
            List<Material> targets;
            if(isolate)
            {
                targets = IsolateSharedMaterials(avatar, AvatarPcssMaterials(avatar).FindAll(m => m.HasProperty(PropReach)), "lilMCR PCSS Direction");
                dragTargets = targets;
                dragAvatarId = avatar.GetInstanceID();
            }
            else targets = dragTargets != null && dragAvatarId == avatar.GetInstanceID() ? dragTargets : AvatarMaterials(avatar);
            int id;
            bool hierarchyChanged;
            float reach = EnsureRig(avatar, direction, true, out id, out hierarchyChanged, !isolate);
            Vector4? signature = ProjectionSignature(FindLight(avatar), avatar);
            foreach(Material m in targets)
            {
                if(!IsPcss(m) || !m.HasProperty(PropReach)) continue;
                Undo.RecordObject(m, "lilMCR PCSS Direction");
                m.SetFloat(PropReach, reach);
                SetProjectionSignature(m, signature);
                EditorUtility.SetDirty(m);
            }
            if(hierarchyChanged)
            {
                liltoon_MCR.MacaronLightAdjuster.SyncManagedLights(avatar);
            }
        }

        public static int GetShadowResolution(GameObject avatar)
        {
            Light l = FindLight(avatar);
            return l != null && l.shadowCustomResolution > 0 ? l.shadowCustomResolution : DefaultShadowResolution;
        }

        /// <summary>Shadow map resolution of a Macaron quality tier: Lightest 1K, Light / Standard the default (2K), High 4K, Overkill 8K.</summary>
        public static int TierShadowResolution(int tier)
        {
            if(tier == liltoon_MCR.MacaronCore.TierLightest) return 1024;
            if(tier == liltoon_MCR.MacaronCore.TierHigh) return 4096;
            if(tier == liltoon_MCR.MacaronCore.TierOverkill) return 8192;
            return DefaultShadowResolution;
        }

        // Macaron's tier buttons (Converter, Batch Settings, this add-on's Batch) also set the light's resolution.
        [InitializeOnLoadMethod]
        private static void RegisterTierHook()
        {
            liltoon_MCR.MacaronCore.TierAppliedToAvatar -= OnTierApplied;
            liltoon_MCR.MacaronCore.TierAppliedToAvatar += OnTierApplied;
        }

        private static void OnTierApplied(GameObject avatar, int tier)
        {
            if(FindLight(avatar) == null) return;
            int resolution = TierShadowResolution(tier);
            if(GetShadowResolution(avatar) != resolution) SetShadowResolution(avatar, resolution);
        }

        public static void SetShadowResolution(GameObject avatar, int resolution)
        {
            Light l = FindLight(avatar);
            if(l == null) return;
            Undo.RecordObject(l, "lilMCR PCSS Shadow Resolution");
            l.shadowCustomResolution = resolution;
            EditorUtility.SetDirty(l);
        }

        // Humanoid: farthest main bone from the center + a margin for the head top / hair; otherwise the Macaron
        // renderers' bounds. (Renderer bounds of skinned meshes are often far larger than the body.)
        private static readonly HumanBodyBones[] RadiusBones =
        {
            HumanBodyBones.Head, HumanBodyBones.Hips, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
            HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
        };
        private const float BoneMargin = 0.22f;

        private static float AvatarRadius(GameObject avatar, Vector3 center, Bounds bounds)
        {
            Animator animator = avatar.GetComponent<Animator>();
            if(animator != null && animator.isHuman)
            {
                float r = 0f;
                foreach(HumanBodyBones b in RadiusBones)
                {
                    Transform t = animator.GetBoneTransform(b);
                    if(t != null) r = Mathf.Max(r, Vector3.Distance(center, t.position));
                }
                if(r > 0.1f) return r + BoneMargin;
            }
            return Mathf.Max(bounds.extents.magnitude * 0.85f, 0.3f);
        }

        // Coverage: how much larger than the computed radius the light covers (Batch Settings), per avatar.
        public const float DefaultCoverage = 0.5f;
        // Keyed by the avatar's object ID (stable across scene reopen and unique per avatar). Unsaved scenes have no
        // ID yet and use the name, as earlier versions did; that value is also the fallback when reading.
        private static readonly Dictionary<int, string> coverageKeys = new Dictionary<int, string>();
        private static string LegacyCoverageKey(GameObject avatar) { return "lilMCR.PCSS.Coverage." + avatar.name; }
        private static string CoverageKey(GameObject avatar)
        {
            string key;
            if(coverageKeys.TryGetValue(avatar.GetInstanceID(), out key)) return key;
            GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(avatar);
            key = id.identifierType != 0 && !id.assetGUID.Empty() ? "lilMCR.PCSS.Coverage." + id.ToString() : LegacyCoverageKey(avatar);
            if(key != LegacyCoverageKey(avatar)) coverageKeys[avatar.GetInstanceID()] = key;
            return key;
        }
        public static float GetCoverage(GameObject avatar)
        {
            float v = CoverageFromLight(avatar);
            if(v > 0f) return Mathf.Clamp(v, 0.5f, 2f);
            string key = CoverageKey(avatar);
            if(LilMCRPcssCoverageStore.Instance.TryGet(key, out v)) return Mathf.Clamp(v, 0.5f, 2f);
            if(EditorPrefs.HasKey(key)) return Mathf.Clamp(EditorPrefs.GetFloat(key, DefaultCoverage), 0.5f, 2f);
            return Mathf.Clamp(EditorPrefs.GetFloat(LegacyCoverageKey(avatar), DefaultCoverage), 0.5f, 2f);
        }

        // The saved keys do not follow a duplicated avatar, a scene saved under a new name or closed without saving, or a
        // move to another PC, so the value on the light comes first: a field that only light baking uses and that is not in
        // the build. 0: made before this copy.
        private static float CoverageFromLight(GameObject avatar)
        {
            Light l = FindLight(avatar);
            return l != null ? l.shadowRadius : 0f;
        }

        // Saved on the light; without one in EditorPrefs, where an in-memory copy records Undo.
        public static void SetCoverage(GameObject avatar, float k)
        {
            string key = CoverageKey(avatar);
            LilMCRPcssCoverageStore store = LilMCRPcssCoverageStore.Instance;
            float current = GetCoverage(avatar);
            store.Set(key, current);
            Undo.RecordObject(store.Holder, "lilMCR PCSS Coverage");
            k = Mathf.Clamp(k, 0.5f, 2f);
            store.Set(key, k);
            EditorPrefs.SetFloat(key, k);
            WriteCoverage(avatar, k, "lilMCR PCSS Coverage");
        }

        private static void WriteCoverage(GameObject avatar, float k, string undoName)
        {
            Light l = FindLight(avatar);
            if(l == null || l.shadowRadius == k) return;
            Undo.RecordObject(l, undoName);
            l.shadowRadius = k;
            EditorUtility.SetDirty(l);
            if(PrefabUtility.IsPartOfPrefabInstance(l)) PrefabUtility.RecordPrefabInstancePropertyModifications(l);
        }

        /// <summary>Writes the coverage values restored by Undo / Redo back to EditorPrefs.</summary>
        public static void SaveCoverageAfterUndo()
        {
            LilMCRPcssCoverageStore store = LilMCRPcssCoverageStore.Instance;
            for(int i = 0; i < store.Keys.Count; i++) EditorPrefs.SetFloat(store.Keys[i], store.Values[i]);
        }

        private static void ForgetCoverage(GameObject avatar)
        {
            string key = CoverageKey(avatar);
            LilMCRPcssCoverageStore.Instance.Remove(key);
            EditorPrefs.DeleteKey(key);
            EditorPrefs.DeleteKey(LegacyCoverageKey(avatar));
            WriteCoverage(avatar, 0f, "lilMCR PCSS Remove");        // the light is still there (switched off) when it belongs to a prefab
        }

        /// <summary>Approximate size of one shadow-map texel on the avatar (millimeters).</summary>
        public static float TexelSizeMM(GameObject avatar)
        {
            Light l = FindLight(avatar);
            if(l == null) return 0f;
            float d = Vector3.Distance(l.transform.position, AvatarCenter(avatar, AvatarBounds(avatar)));
            float width = 2f * d * Mathf.Tan(l.spotAngle * 0.5f * Mathf.Deg2Rad);
            return width / Mathf.Max(GetShadowResolution(avatar), 1) * 1000f;
        }

        private static Bounds AvatarBounds(GameObject avatar)
        {
            bool has = false;
            Bounds b = new Bounds(avatar.transform.position + Vector3.up * 0.8f, Vector3.one);
            List<Renderer> rs = TargetRenderers(avatar);
            if(rs.Count == 0) rs = AvatarRenderers(avatar);
            foreach(Renderer r in rs)
            {
                if(!has) { b = r.bounds; has = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }

        // Chest (humanoid) or the bounds center.
        private static Vector3 AvatarCenter(GameObject avatar, Bounds bounds)
        {
            Animator animator = avatar.GetComponent<Animator>();
            if(animator != null && animator.isHuman)
            {
                Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                if(chest == null) chest = animator.GetBoneTransform(HumanBodyBones.Spine);
                if(chest != null) return chest.position;
            }
            return bounds.center;
        }

        //------------------------------------------------------------------------------------------
        // Cookie (signature + light ID): must match Templates/lilmcr_pcss.hlsl

        private static int IdFromCookie(Texture cookie)
        {
            if(cookie == null || !cookie.name.StartsWith(CookiePrefix, StringComparison.Ordinal)) return 0;
            int id;
            return int.TryParse(cookie.name.Substring(CookiePrefix.Length), out id) && id >= 1 && id <= MaxLightId ? id : 0;
        }

        private static byte DigitGray(int digit)
        {
            return (byte)Mathf.RoundToInt(255f * (digit + 0.5f) / 8f);
        }

        public static Texture2D EnsureCookie(string folder, int lightId)
        {
            liltoon_MCR.MacaronCore.EnsureFolder(folder);
            string path = folder + "/" + CookiePrefix + lightId + ".png";
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(existing != null) return existing;

            byte d2 = DigitGray((lightId >> 6) & 7);
            byte d1 = DigitGray((lightId >> 3) & 7);
            byte d0 = DigitGray(lightId & 7);

            Color32[] px = new Color32[CookieSize * CookieSize];
            float c = (CookieSize - 1) * 0.5f;
            int hi = CookieSize - MarkerBlock;
            for(int y = 0; y < CookieSize; y++)
            {
                for(int x = 0; x < CookieSize; x++)
                {
                    byte g;
                    bool left = x < MarkerBlock, right = x >= hi, bottom = y < MarkerBlock, top = y >= hi;
                    if(bottom && left) g = Signature;
                    else if(bottom && right) g = d2;
                    else if(top && left) g = d1;
                    else if(top && right) g = d0;
                    else
                    {
                        float r = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / (CookieSize * 0.5f);
                        float t = Mathf.InverseLerp(0.75f, 1f, r);
                        g = (byte)Mathf.RoundToInt(255f * (1f - t * t * (3f - 2f * t)));
                    }
                    px[y * CookieSize + x] = new Color32(g, g, g, 255);
                }
            }
            Texture2D tex = new Texture2D(CookieSize, CookieSize, TextureFormat.RGBA32, false, true);
            try
            {
                tex.SetPixels32(px);
                tex.Apply(false);
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if(ti != null)
            {
                ti.textureType = TextureImporterType.Cookie;
                ti.alphaSource = TextureImporterAlphaSource.FromGrayScale;
                ti.sRGBTexture = false;
                ti.mipmapEnabled = false;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.filterMode = FilterMode.Bilinear;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
#endif
