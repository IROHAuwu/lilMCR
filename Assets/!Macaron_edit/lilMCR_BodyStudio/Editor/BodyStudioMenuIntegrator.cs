using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Manages Modular Avatar menu, parameter, and animator-merge components on &lt;AvatarRoot&gt;/lilMCR/lilMCR_BodyStudio
    /// for the opt-in Layer 3 in-game body toggle. Uses reflection so the Editor assembly compiles cleanly even when
    /// Modular Avatar or VRChat SDK3 is absent.
    /// </summary>
    public static class BodyStudioMenuIntegrator
    {
        private const string MANamespace = "nadena.dev.modular_avatar.core.";
        private const string PresetChildPrefix = "BS_Preset_";
        private const BindingFlags MemberFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Dictionary<string, Type> s_typeCache = new Dictionary<string, Type>();

        public static bool IsModularAvatarAvailable
        {
            get
            {
                return MAType("ModularAvatarMenuItem") != null
                    && MAType("ModularAvatarParameters") != null
                    && MAType("ModularAvatarMergeAnimator") != null;
            }
        }

        public static void SyncInGameToggleSetup(GameObject avatarRoot, MacaronBodyStudio studio)
        {
            SyncInGameToggleSetupInternal(avatarRoot, studio, recordUndo: true);
        }

        public static void CleanupInGameToggleSetup(GameObject avatarRoot)
        {
            CleanupInGameToggleSetupInternal(avatarRoot, recordUndo: true);
        }

        internal static void SyncInGameToggleSetupInternal(GameObject avatarRoot, MacaronBodyStudio studio, bool recordUndo)
        {
            if (avatarRoot == null) return;
            if (studio == null || studio.toggle == null || !studio.toggle.enabled || !IsModularAvatarAvailable)
            {
                CleanupInGameToggleSetupInternal(avatarRoot, recordUndo);
                return;
            }

            studio.toggle.Clamp();
            BodyToggleSettings toggle = studio.toggle;

            Transform rootT = MacaronContainer.EnsureRoot(avatarRoot, recordUndo);
            if (rootT != null && studio.transform.parent == avatarRoot.transform && (!recordUndo || MacaronContainer.CanRestructure(studio.gameObject)))
            {
                if (recordUndo) Undo.SetTransformParent(studio.transform, rootT, false, "Body Studio Toggle Setup");
                else studio.transform.SetParent(rootT, false);
            }

            GameObject go = studio.gameObject;
            Type tInstaller = MAType("ModularAvatarMenuInstaller");
            Type tItem = MAType("ModularAvatarMenuItem");
            Type tParams = MAType("ModularAvatarParameters");
            Type tConfig = MAType("ParameterConfig");
            if (tInstaller == null || tItem == null || tParams == null || tConfig == null)
                return;

            // The controls below are rebuilt on every sync, also at build: keep the icons the user gave them.
            Texture2D rootIcon = GetIcon(go.GetComponent(tItem));
            if (rootIcon == null) rootIcon = MacaronLightAdjuster.MenuIcon("MCR_Icon_Body");
            var presetIcons = new List<KeyValuePair<string, Texture2D>>();
            foreach (GameObject child in CollectGeneratedPresetChildren(studio.transform, tItem))
            {
                Component item = child.activeSelf ? child.GetComponent(tItem) : null;
                if (item != null)
                    presetIcons.Add(new KeyValuePair<string, Texture2D>(GetMember(GetMember(item, "Control"), "name") as string, GetIcon(item)));
            }

            // Remove previous generated preset children before rebuilding
            RemovePresetChildren(studio.transform, tItem, recordUndo);

            // Synced parameter declaration (single source of truth for bit count & saved state)
            string paramName = GetPrimaryParameterName(toggle);
            int effectivePresetCount = GetEffectivePresetCount(toggle);
            bool isBinary = toggle.mode == BodyToggleMode.Binary || effectivePresetCount < 2;
            Component existingMaParams = go.GetComponent(tParams);

            IList paramList = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(tConfig));
            object cfg = Activator.CreateInstance(tConfig);
            SetMember(cfg, "nameOrPrefix", paramName, true);
            SetMember(cfg, "remapTo", "", false);
            SetEnum(cfg, "syncType", isBinary ? "Bool" : "Int", true);
            if (!isBinary)
            {
                int maxPresetIndex = Math.Max(1, effectivePresetCount - 1);
                // Preserve already-generated encoding during non-destructive build (unless too narrow for preset count);
                // apply lossless minimal bitWidth on explicit regenerate/Add-or-Update or fresh config.
                if (recordUndo || !TryCopyExistingIntEncoding(existingMaParams, paramName, cfg, ComputeMinUnsignedIntBits(maxPresetIndex)))
                {
                    ApplyUnsignedIntBitWidthConfig(cfg, maxPresetIndex);
                }
            }
            float defaultVal = isBinary
                ? (toggle.defaultToCustom ? 1f : 0f)
                : Mathf.Clamp(toggle.defaultPresetIndex, 0, effectivePresetCount - 1);
            SetMember(cfg, "defaultValue", defaultVal, true);
            SetMember(cfg, "hasExplicitDefaultValue", true, false);
            SetMember(cfg, "saved", toggle.saved, false);
            SetMember(cfg, "localOnly", false, false);
            SetMember(cfg, "isPrefix", false, false);
            SetMember(cfg, "internalParameter", false, false);
            paramList.Add(cfg);

            Component maParams = existingMaParams != null ? existingMaParams : GetOrAddComponent(go, tParams, recordUndo);
            if (maParams != null)
            {
                if (recordUndo) Undo.RecordObject(maParams, "Body Studio Parameters");
                SetMember(maParams, "parameters", paramList, true);
                if (recordUndo) MarkDirty(maParams);
            }

            // Menu installer + root menu item
            Component installer = GetOrAddComponent(go, tInstaller, recordUndo);
            if (recordUndo) MarkDirty(installer);

            Component rootItem = GetOrAddComponent(go, tItem, recordUndo);
            if (rootItem != null)
            {
                if (recordUndo) Undo.RecordObject(rootItem, "Body Studio Menu Item");
                string displayName = string.IsNullOrWhiteSpace(toggle.menuDisplayName) ? "Body Studio" : toggle.menuDisplayName;

                if (isBinary)
                {
                    object ctrl = CreateVrcMenuControl(displayName, "Toggle", paramName, 1f, rootIcon);
                    if (ctrl != null) SetMember(rootItem, "Control", ctrl, false);
                    SetMember(rootItem, "label", displayName, false);
                    SetMember(rootItem, "isSynced", false, false);
                    SetMember(rootItem, "automaticValue", false, false);
                    SetMember(rootItem, "isSaved", toggle.saved, false);
                    SetMember(rootItem, "isDefault", toggle.defaultToCustom, false);
                }
                else
                {
                    object ctrl = CreateVrcMenuControl(displayName, "SubMenu", "", 1f, rootIcon);
                    if (ctrl != null) SetMember(rootItem, "Control", ctrl, false);
                    SetEnum(rootItem, "MenuSource", "Children", false);
                    SetMember(rootItem, "label", displayName, false);
                    SetMember(rootItem, "isSynced", false, false);

                    int presetCount = GetEffectivePresetCount(toggle);
                    var reusableChildren = CollectGeneratedPresetChildren(studio.transform, tItem);
                    var usedChildren = new HashSet<GameObject>();
                    for (int i = 0; i < presetCount; i++)
                    {
                        string presetName = GetPresetDisplayName(toggle, i);
                        string childName = PresetChildPrefix + i + "_" + SanitizeObjectName(presetName);
                        string indexPrefix = PresetChildPrefix + i + "_";
                        GameObject childGo = null;
                        for (int r = 0; r < reusableChildren.Count; r++)
                        {
                            GameObject cand = reusableChildren[r];
                            if (cand != null && !usedChildren.Contains(cand) && cand.name.StartsWith(indexPrefix, StringComparison.Ordinal))
                            {
                                childGo = cand;
                                break;
                            }
                        }
                        if (childGo == null)
                        {
                            for (int r = 0; r < reusableChildren.Count; r++)
                            {
                                GameObject cand = reusableChildren[r];
                                if (cand != null && !usedChildren.Contains(cand))
                                {
                                    childGo = cand;
                                    break;
                                }
                            }
                        }

                        if (childGo != null)
                        {
                            usedChildren.Add(childGo);
                            if (recordUndo) Undo.RecordObject(childGo, "Body Studio Preset Menu Item");
                            if (!childGo.activeSelf) childGo.SetActive(true);
                            if (MacaronContainer.CanRestructure(childGo) && childGo.name != childName)
                                childGo.name = childName;
                            if (recordUndo)
                            {
                                PrefabUtility.RecordPrefabInstancePropertyModifications(childGo);
                                EditorUtility.SetDirty(childGo);
                            }
                        }
                        else
                        {
                            childGo = new GameObject(childName);
                            if (recordUndo)
                            {
                                Undo.RegisterCreatedObjectUndo(childGo, "Body Studio Preset Menu Item");
                                Undo.SetTransformParent(childGo.transform, studio.transform, false, "Body Studio Preset Menu Item");
                            }
                            else
                            {
                                childGo.transform.SetParent(studio.transform, false);
                            }
                        }

                        Component childItem = GetOrAddComponent(childGo, tItem, recordUndo);
                        if (recordUndo) Undo.RecordObject(childItem, "Body Studio Preset Menu Item");
                        // By name, or by position when the preset was only renamed.
                        int iconIndex = presetIcons.FindIndex(p => p.Key == presetName);
                        if (iconIndex < 0 && presetIcons.Count == presetCount) iconIndex = i;
                        Texture2D presetIcon = iconIndex >= 0 ? presetIcons[iconIndex].Value : null;
                        if (presetIcon == null) presetIcon = MacaronLightAdjuster.MenuIcon("MCR_Icon_BodyPreset");
                        object childCtrl = CreateVrcMenuControl(presetName, "Toggle", paramName, i, presetIcon);
                        if (childCtrl != null) SetMember(childItem, "Control", childCtrl, false);
                        SetMember(childItem, "label", presetName, false);
                        SetMember(childItem, "isSynced", false, false);
                        SetMember(childItem, "automaticValue", false, false);
                        SetMember(childItem, "isSaved", toggle.saved, false);
                        SetMember(childItem, "isDefault", i == toggle.defaultPresetIndex, false);
                        if (recordUndo) MarkDirty(childItem);
                    }

                    // Disable any prefab-native leftover preset children that could not be destroyed.
                    for (int r = 0; r < reusableChildren.Count; r++)
                    {
                        GameObject leftover = reusableChildren[r];
                        if (leftover != null && !usedChildren.Contains(leftover) && leftover.activeSelf)
                        {
                            if (recordUndo) Undo.RecordObject(leftover, "Body Studio Preset Menu Item");
                            leftover.SetActive(false);
                            if (recordUndo)
                            {
                                PrefabUtility.RecordPrefabInstancePropertyModifications(leftover);
                                EditorUtility.SetDirty(leftover);
                            }
                        }
                    }
                }
                if (recordUndo) MarkDirty(rootItem);
            }

            if (recordUndo)
            {
                MacaronLightAdjuster.ConsolidateRootMenu(avatarRoot);
                EditorUtility.SetDirty(go);
            }
        }

        internal static void CleanupInGameToggleSetupInternal(GameObject avatarRoot, bool recordUndo)
        {
            if (avatarRoot == null) return;

            Transform bodyTf = MacaronContainer.FindBodyStudio(avatarRoot);
            if (bodyTf == null)
            {
                MacaronBodyStudio found = avatarRoot.GetComponentInChildren<MacaronBodyStudio>(true);
                if (found != null) bodyTf = found.transform;
            }

            if (bodyTf != null)
            {
                Type tItem = MAType("ModularAvatarMenuItem");
                RemovePresetChildren(bodyTf, tItem, recordUndo);

                string[] maTypeNames =
                {
                    "ModularAvatarMenuItem",
                    "ModularAvatarMenuInstaller",
                    "ModularAvatarParameters",
                    "ModularAvatarMergeAnimator",
                };
                foreach (string tn in maTypeNames)
                {
                    Type t = MAType(tn);
                    if (t == null) continue;
                    Component comp = bodyTf.GetComponent(t);
                    if (comp != null) DestroyComponent(comp, recordUndo);
                }

                if (recordUndo) EditorUtility.SetDirty(bodyTf.gameObject);
            }

            if (recordUndo)
            {
                MacaronLightAdjuster.CleanupRootMenuIfEmpty(avatarRoot);
            }
        }

        internal static string GetPrimaryParameterName(BodyToggleSettings toggle)
        {
            string prefix = (toggle != null && !string.IsNullOrWhiteSpace(toggle.parameterPrefix))
                ? toggle.parameterPrefix.TrimEnd('/')
                : MacaronBodyStudio.ParameterPrefix;

            bool isBinary = toggle == null || toggle.mode == BodyToggleMode.Binary || GetEffectivePresetCount(toggle) < 2;
            return isBinary ? prefix + "/Enabled" : prefix + "/Preset";
        }

        internal static int GetEffectivePresetCount(BodyToggleSettings toggle)
        {
            if (toggle == null || toggle.presets == null) return 0;
            return Mathf.Min(BodyToggleSettings.MaxPresets, toggle.presets.Count);
        }

        internal static string GetPresetDisplayName(BodyToggleSettings toggle, int index)
        {
            if (toggle != null && toggle.presets != null && index >= 0 && index < toggle.presets.Count)
            {
                string n = toggle.presets[index]?.name;
                if (!string.IsNullOrWhiteSpace(n)) return n;
            }
            return index == 0 ? "Original" : ("Preset " + index);
        }

        private static List<GameObject> CollectGeneratedPresetChildren(Transform parent, Type tMenuItem)
        {
            var list = new List<GameObject>();
            if (parent == null) return list;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child == null) continue;
                bool isGeneratedPreset = child.name.StartsWith(PresetChildPrefix, StringComparison.Ordinal);
                if (!isGeneratedPreset && tMenuItem != null && child.GetComponent(tMenuItem) != null && child.childCount == 0)
                {
                    object ctrl = GetMember(child.GetComponent(tMenuItem), "Control");
                    object param = ctrl != null ? GetMember(ctrl, "parameter") : null;
                    string pName = param != null ? GetMember(param, "name") as string : null;
                    if (!string.IsNullOrEmpty(pName) && pName.StartsWith(MacaronBodyStudio.ParameterPrefix, StringComparison.Ordinal))
                        isGeneratedPreset = true;
                }
                if (isGeneratedPreset) list.Add(child.gameObject);
            }
            return list;
        }

        private static void RemovePresetChildren(Transform parent, Type tMenuItem, bool recordUndo)
        {
            if (parent == null) return;
            var children = CollectGeneratedPresetChildren(parent, tMenuItem);
            for (int i = children.Count - 1; i >= 0; i--)
            {
                GameObject go = children[i];
                if (go == null) continue;
                if (!recordUndo || MacaronContainer.CanRestructure(go))
                {
                    DestroyObject(go, recordUndo);
                }
                else if (go.activeSelf)
                {
                    Undo.RecordObject(go, "Body Studio Preset Menu Item");
                    go.SetActive(false);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                    EditorUtility.SetDirty(go);
                }
            }
        }

        private static string SanitizeObjectName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Preset";
            char[] chars = raw.Trim().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] == '/' || chars[i] == '\\') chars[i] = '_';
            }
            return new string(chars);
        }

        private static Component GetOrAddComponent(GameObject go, Type t, bool recordUndo)
        {
            if (go == null || t == null) return null;
            Component existing = go.GetComponent(t);
            if (existing != null) return existing;
            return recordUndo ? Undo.AddComponent(go, t) : go.AddComponent(t);
        }

        private static void DestroyComponent(Component c, bool recordUndo)
        {
            if (c == null) return;
            if (recordUndo && PrefabUtility.IsPartOfPrefabInstance(c) && !PrefabUtility.IsAddedComponentOverride(c))
                return;
            if (recordUndo) Undo.DestroyObjectImmediate(c);
            else UnityEngine.Object.DestroyImmediate(c);
        }

        private static void DestroyObject(GameObject go, bool recordUndo)
        {
            if (go == null) return;
            if (recordUndo) Undo.DestroyObjectImmediate(go);
            else UnityEngine.Object.DestroyImmediate(go);
        }

        internal static void MarkDirty(Component c)
        {
            if (c == null) return;
            EditorUtility.SetDirty(c);
            if (PrefabUtility.IsPartOfPrefabInstance(c))
                PrefabUtility.RecordPrefabInstancePropertyModifications(c);
        }

        internal static Type MAType(string shortName)
        {
            return FindType(MANamespace + shortName);
        }

        internal static Type FindType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            if (s_typeCache.TryGetValue(fullName, out Type cached)) return cached;
            Type found = null;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { found = asm.GetType(fullName, false); }
                catch { found = null; }
                if (found != null) break;
            }
            s_typeCache[fullName] = found;
            return found;
        }

        internal static object GetMember(object target, string name)
        {
            if (target == null) return null;
            Type t = target.GetType();
            FieldInfo f = t.GetField(name, MemberFlags);
            if (f != null) return f.GetValue(target);
            PropertyInfo p = t.GetProperty(name, MemberFlags);
            return p != null && p.CanRead ? p.GetValue(target, null) : null;
        }

        internal static bool SetMember(object target, string name, object value, bool required)
        {
            if (target == null) return false;
            Type t = target.GetType();
            FieldInfo f = t.GetField(name, MemberFlags);
            if (f != null) { f.SetValue(target, value); return true; }
            PropertyInfo p = t.GetProperty(name, MemberFlags);
            if (p != null && p.CanWrite) { p.SetValue(target, value, null); return true; }
            if (required) Debug.LogWarning("[lilMCR Body Studio] Modular Avatar member not found: " + t.FullName + "." + name);
            return false;
        }

        internal static bool SetEnum(object target, string name, string enumValueName, bool required)
        {
            if (target == null) return false;
            Type t = target.GetType();
            FieldInfo f = t.GetField(name, MemberFlags);
            PropertyInfo p = f == null ? t.GetProperty(name, MemberFlags) : null;
            Type et = f != null ? f.FieldType : (p != null ? p.PropertyType : null);
            if (et == null || !et.IsEnum)
            {
                if (required) Debug.LogWarning("[lilMCR Body Studio] Enum member not found: " + t.FullName + "." + name);
                return false;
            }
            try
            {
                object parsed = Enum.Parse(et, enumValueName);
                return SetMember(target, name, parsed, required);
            }
            catch
            {
                if (required) Debug.LogWarning("[lilMCR Body Studio] Enum value not found: " + et.FullName + "." + enumValueName);
                return false;
            }
        }

        private static bool? s_sdkSupportsVariableBitWidth;

        private static bool SdkSupportsVariableBitWidth()
        {
            if (s_sdkSupportsVariableBitWidth.HasValue) return s_sdkSupportsVariableBitWidth.Value;
            bool ok = false;
            try
            {
                Type pt = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters+Parameter");
                if (pt != null)
                {
                    FieldInfo bwF = pt.GetField("bitWidth", MemberFlags);
                    PropertyInfo bwP = bwF == null ? pt.GetProperty("bitWidth", MemberFlags) : null;
                    FieldInfo flipF = pt.GetField("flippedRepresentation", MemberFlags);
                    PropertyInfo flipP = flipF == null ? pt.GetProperty("flippedRepresentation", MemberFlags) : null;
                    bool hasBw = (bwF != null && !bwF.IsInitOnly) || (bwP != null && bwP.CanRead && bwP.CanWrite);
                    bool hasFlip = (flipF != null && !flipF.IsInitOnly) || (flipP != null && flipP.CanRead && flipP.CanWrite);
                    ok = hasBw && hasFlip;
                }
            }
            catch { ok = false; }
            s_sdkSupportsVariableBitWidth = ok;
            return ok;
        }

        internal static int ComputeMinUnsignedIntBits(int maxVal)
        {
            if (maxVal <= 0) return 2;
            for (int bits = 2; bits <= 8; bits++)
            {
                if (((1 << bits) - 1) >= maxVal) return bits;
            }
            return 8;
        }

        private static void ApplyUnsignedIntBitWidthConfig(object boxedConfig, int maxVal)
        {
            if (boxedConfig == null || !SdkSupportsVariableBitWidth()) return;
            try
            {
                Type t = boxedConfig.GetType();
                FieldInfo bwField = t.GetField("bitWidth", MemberFlags);
                FieldInfo repField = t.GetField("representation", MemberFlags);
                if (bwField == null || bwField.FieldType != typeof(int) || repField == null || !repField.FieldType.IsEnum) return;
                object unsignedVal;
                try { unsignedVal = Enum.Parse(repField.FieldType, "Unsigned"); }
                catch { return; }
                bwField.SetValue(boxedConfig, ComputeMinUnsignedIntBits(maxVal));
                repField.SetValue(boxedConfig, unsignedVal);
            }
            catch { }
        }

        private static bool TryCopyExistingIntEncoding(Component existingMaParams, string paramName, object targetBoxedConfig, int minRequiredBits)
        {
            if (existingMaParams == null || string.IsNullOrEmpty(paramName) || targetBoxedConfig == null) return false;
            try
            {
                IList list = GetMember(existingMaParams, "parameters") as IList;
                if (list == null) return false;
                for (int i = 0; i < list.Count; i++)
                {
                    object item = list[i];
                    if (item == null) continue;
                    string name = GetMember(item, "nameOrPrefix") as string;
                    if (!string.Equals(name, paramName, StringComparison.Ordinal)) continue;
                    object syncObj = GetMember(item, "syncType");
                    if (syncObj == null || !string.Equals(syncObj.ToString(), "Int", StringComparison.Ordinal)) return false;

                    object oldBwObj = GetMember(item, "bitWidth");
                    int oldBw = oldBwObj is int bwVal ? bwVal : 0;
                    object oldRep = GetMember(item, "representation");
                    bool oldIsSigned = oldRep != null && string.Equals(oldRep.ToString(), "Signed", StringComparison.OrdinalIgnoreCase);
                    int requiredBitsForRep = oldIsSigned ? (minRequiredBits + 1) : minRequiredBits;
                    // Never preserve an explicit bitWidth that is too narrow to represent all positive preset indices.
                    if (oldBw > 0 && oldBw < requiredBitsForRep) return false;

                    Type t = targetBoxedConfig.GetType();
                    FieldInfo bwField = t.GetField("bitWidth", MemberFlags);
                    FieldInfo repField = t.GetField("representation", MemberFlags);
                    if (bwField != null && bwField.FieldType == typeof(int))
                    {
                        bwField.SetValue(targetBoxedConfig, oldBw);
                    }
                    if (repField != null && repField.FieldType.IsEnum)
                    {
                        if (oldRep != null && oldRep.GetType() == repField.FieldType) repField.SetValue(targetBoxedConfig, oldRep);
                    }
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static Texture2D GetIcon(Component menuItem)
        {
            return menuItem != null ? GetMember(GetMember(menuItem, "Control"), "icon") as Texture2D : null;
        }

        internal static object CreateVrcMenuControl(string name, string controlTypeName, string paramName, float value, Texture2D icon = null)
        {
            Type ctrlType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu+Control");
            if (ctrlType == null) return null;

            object ctrl = Activator.CreateInstance(ctrlType);
            SetMember(ctrl, "name", name, false);
            SetMember(ctrl, "icon", icon, false);
            SetEnum(ctrl, "type", controlTypeName, false);
            SetMember(ctrl, "value", value, false);

            Type paramType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu+Control+Parameter");
            if (paramType != null)
            {
                object paramObj = Activator.CreateInstance(paramType);
                SetMember(paramObj, "name", paramName ?? "", false);
                SetMember(ctrl, "parameter", paramObj, false);
                SetMember(ctrl, "subParameters", Array.CreateInstance(paramType, 0), false);
            }

            Type labelType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu+Control+Label");
            if (labelType != null)
            {
                SetMember(ctrl, "labels", Array.CreateInstance(labelType, 0), false);
            }

            return ctrl;
        }
    }
}
