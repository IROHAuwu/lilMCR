using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Soft bridge for VRCFury (Toggles, FullController menus, SPS, Move/Reorder/SetIcon/OverrideMenuSettings).
    /// Zero compile-time assembly dependency: uses cached Reflection + SerializedObject and safely degrades to no-op
    /// when VRCFury is absent or a future version changes private field names.
    /// </summary>
    internal static class MSVrcFury
    {
        const string UndoName = "lilMCR Menu Studio";

        static bool s_initialized;
        static Type s_vrcFuryType;
        static FieldInfo s_contentField;
        static FieldInfo s_configField;
        static FieldInfo s_configFeaturesField;

        static Type s_toggleType;
        static Type s_fullControllerType;
        static Type s_spsOptionsType;
        static Type s_moveMenuItemType;
        static Type s_reorderMenuItemType;
        static Type s_setIconType;
        static Type s_overrideMenuSettingsType;
        static Type s_hapticPlugType;
        static Type s_hapticSocketType;

        static Type s_guidWrapperType;
        static FieldInfo s_guidObjRefField;
        static FieldInfo s_guidIdField;
        static FieldInfo s_guidLegacyField;

        // Cached Toggle fields
        static FieldInfo s_togName, s_togEnableIcon, s_togIcon, s_togSlider, s_togHoldButton, s_togDefaultOn, s_togSaved, s_togUseGlobalParam, s_togGlobalParam, s_togAddMenuItem;
        // Cached FullController fields
        static FieldInfo s_fcMenus, s_fcLegacyMenu, s_fcLegacySubmenu, s_fcEntryMenu, s_fcEntryPrefix;
        // Cached SpsOptions / Plug / Socket fields
        static FieldInfo s_spsMenuPath, s_spsMenuIcon, s_spsAutoModeAvailable;
        static FieldInfo s_plugEnableSps;
        static FieldInfo s_socketName, s_socketAddMenuItem, s_socketMenuIcon;
        // Cached MoveMenuItem / ReorderMenuItem / SetIcon / OverrideMenuSettings fields
        static FieldInfo s_moveFromPath, s_moveToPath;
        static FieldInfo s_reorderPath, s_reorderPos;
        static FieldInfo s_setIconPath, s_setIconTex;
        static FieldInfo s_ovrNextText, s_ovrNextIcon;

        public static bool Available
        {
            get { EnsureInit(); return s_vrcFuryType != null; }
        }

        static void EnsureInit()
        {
            if (s_initialized) return;
            s_initialized = true;
            try
            {
                const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (s_vrcFuryType == null) s_vrcFuryType = asm.GetType("VF.Model.VRCFury", false);
                    if (s_toggleType == null) s_toggleType = asm.GetType("VF.Model.Feature.Toggle", false);
                    if (s_fullControllerType == null) s_fullControllerType = asm.GetType("VF.Model.Feature.FullController", false);
                    if (s_spsOptionsType == null) s_spsOptionsType = asm.GetType("VF.Model.Feature.SpsOptions", false);
                    if (s_moveMenuItemType == null) s_moveMenuItemType = asm.GetType("VF.Model.Feature.MoveMenuItem", false);
                    if (s_reorderMenuItemType == null) s_reorderMenuItemType = asm.GetType("VF.Model.Feature.ReorderMenuItem", false);
                    if (s_setIconType == null) s_setIconType = asm.GetType("VF.Model.Feature.SetIcon", false);
                    if (s_overrideMenuSettingsType == null) s_overrideMenuSettingsType = asm.GetType("VF.Model.Feature.OverrideMenuSettings", false);
                    if (s_hapticPlugType == null) s_hapticPlugType = asm.GetType("VF.Component.VRCFuryHapticPlug", false);
                    if (s_hapticSocketType == null) s_hapticSocketType = asm.GetType("VF.Component.VRCFuryHapticSocket", false);
                    if (s_guidWrapperType == null) s_guidWrapperType = asm.GetType("VF.Model.GuidWrapper", false);
                }

                if (s_vrcFuryType != null)
                {
                    s_contentField = s_vrcFuryType.GetField("content", Flags);
                    s_configField = s_vrcFuryType.GetField("config", Flags);
                    if (s_configField != null)
                        s_configFeaturesField = s_configField.FieldType.GetField("features", Flags);
                }

                if (s_guidWrapperType != null)
                {
                    s_guidObjRefField = s_guidWrapperType.GetField("objRef", Flags);
                    s_guidIdField = s_guidWrapperType.GetField("id", Flags);
                    s_guidLegacyField = s_guidWrapperType.GetField("guid", Flags);
                }

                if (s_toggleType != null)
                {
                    s_togName = s_toggleType.GetField("name", Flags);
                    s_togEnableIcon = s_toggleType.GetField("enableIcon", Flags);
                    s_togIcon = s_toggleType.GetField("icon", Flags);
                    s_togSlider = s_toggleType.GetField("slider", Flags);
                    s_togHoldButton = s_toggleType.GetField("holdButton", Flags);
                    s_togDefaultOn = s_toggleType.GetField("defaultOn", Flags);
                    s_togSaved = s_toggleType.GetField("saved", Flags);
                    s_togUseGlobalParam = s_toggleType.GetField("useGlobalParam", Flags);
                    s_togGlobalParam = s_toggleType.GetField("globalParam", Flags);
                    s_togAddMenuItem = s_toggleType.GetField("addMenuItem", Flags);
                }

                if (s_fullControllerType != null)
                {
                    s_fcMenus = s_fullControllerType.GetField("menus", Flags);
                    s_fcLegacyMenu = s_fullControllerType.GetField("menu", Flags);
                    s_fcLegacySubmenu = s_fullControllerType.GetField("submenu", Flags);
                    var entryType = s_fullControllerType.GetNestedType("MenuEntry", Flags);
                    if (entryType != null)
                    {
                        s_fcEntryMenu = entryType.GetField("menu", Flags);
                        s_fcEntryPrefix = entryType.GetField("prefix", Flags);
                    }
                }

                if (s_spsOptionsType != null)
                {
                    s_spsMenuPath = s_spsOptionsType.GetField("menuPath", Flags);
                    s_spsMenuIcon = s_spsOptionsType.GetField("menuIcon", Flags);
                    s_spsAutoModeAvailable = s_spsOptionsType.GetField("autoModeAvailable", Flags);
                }

                if (s_hapticPlugType != null)
                    s_plugEnableSps = s_hapticPlugType.GetField("enableSps", Flags);

                if (s_hapticSocketType != null)
                {
                    s_socketName = s_hapticSocketType.GetField("name", Flags);
                    s_socketAddMenuItem = s_hapticSocketType.GetField("addMenuItem", Flags);
                    s_socketMenuIcon = s_hapticSocketType.GetField("menuIcon", Flags);
                }

                if (s_moveMenuItemType != null)
                {
                    s_moveFromPath = s_moveMenuItemType.GetField("fromPath", Flags);
                    s_moveToPath = s_moveMenuItemType.GetField("toPath", Flags);
                }

                if (s_reorderMenuItemType != null)
                {
                    s_reorderPath = s_reorderMenuItemType.GetField("path", Flags);
                    s_reorderPos = s_reorderMenuItemType.GetField("position", Flags);
                }

                if (s_setIconType != null)
                {
                    s_setIconPath = s_setIconType.GetField("path", Flags);
                    s_setIconTex = s_setIconType.GetField("icon", Flags);
                }

                if (s_overrideMenuSettingsType != null)
                {
                    s_ovrNextText = s_overrideMenuSettingsType.GetField("nextText", Flags);
                    s_ovrNextIcon = s_overrideMenuSettingsType.GetField("nextIcon", Flags);
                }
            }
            catch
            {
                s_vrcFuryType = null;
            }
        }

        public static bool IsVrcFuryComponent(Component c)
        {
            EnsureInit();
            return c != null && s_vrcFuryType != null && s_vrcFuryType.IsInstanceOfType(c);
        }

        public static bool IsEditorOnly(Transform t, Transform stop)
        {
            for (var c = t; c != null; c = c.parent)
            {
                if (c.CompareTag("EditorOnly")) return true;
                if (c == stop) break;
            }
            return false;
        }

        public static List<string> SplitPath(string path)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(path)) return result;
            var cur = new StringBuilder();
            for (int i = 0; i < path.Length; i++)
            {
                char ch = path[i];
                if (ch == '\\' && i + 1 < path.Length && path[i + 1] == '/')
                {
                    cur.Append('/');
                    i++;
                }
                else if (ch == '/')
                {
                    string seg = cur.ToString().Trim();
                    if (seg.Length > 0) result.Add(seg);
                    cur.Length = 0;
                }
                else
                {
                    cur.Append(ch);
                }
            }
            string tail = cur.ToString().Trim();
            if (tail.Length > 0) result.Add(tail);
            return result;
        }

        public static string EscapeSegment(string segment)
        {
            if (string.IsNullOrEmpty(segment)) return "";
            return segment.Replace("/", "\\/");
        }

        public static string JoinPath(IList<string> segments)
        {
            if (segments == null || segments.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < segments.Count; i++)
            {
                if (string.IsNullOrEmpty(segments[i])) continue;
                if (sb.Length > 0) sb.Append('/');
                sb.Append(EscapeSegment(segments[i]));
            }
            return sb.ToString();
        }

        public static string CombinePath(string folderPath, string leafSegment)
        {
            string escapedLeaf = EscapeSegment(leafSegment);
            if (string.IsNullOrEmpty(folderPath)) return escapedLeaf;
            if (string.IsNullOrEmpty(escapedLeaf)) return folderPath;
            return folderPath + "/" + escapedLeaf;
        }

        static T ReadGuid<T>(object wrapper) where T : Object
        {
            if (wrapper == null) return null;
            if (s_guidObjRefField != null)
            {
                var direct = s_guidObjRefField.GetValue(wrapper) as T;
                if (direct != null) return direct;
            }
            string id = s_guidIdField != null ? s_guidIdField.GetValue(wrapper) as string : null;
            if (string.IsNullOrEmpty(id) && s_guidLegacyField != null)
                id = s_guidLegacyField.GetValue(wrapper) as string;
            if (string.IsNullOrEmpty(id)) return null;
            int colon = id.IndexOf(':');
            string guid = colon >= 0 ? id.Substring(0, colon) : id;
            long localId = 0;
            if (colon >= 0) long.TryParse(id.Substring(colon + 1), out localId);
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(assetPath)) return null;
            if (localId != 0)
            {
                foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(assetPath))
                {
                    var candidate = obj as T;
                    if (candidate == null) continue;
                    string g;
                    long fid;
                    if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(candidate, out g, out fid) && fid == localId)
                        return candidate;
                }
            }
            return AssetDatabase.LoadAssetAtPath<T>(assetPath);
        }

        static bool WriteGuidProperty(SerializedProperty guidProp, Object obj)
        {
            if (guidProp == null) return false;
            var objRef = guidProp.FindPropertyRelative("objRef");
            var idProp = guidProp.FindPropertyRelative("id");
            if (objRef == null && idProp == null) return false;
            if (objRef != null && objRef.propertyType == SerializedPropertyType.ObjectReference)
                objRef.objectReferenceValue = obj;
            if (idProp != null && idProp.propertyType == SerializedPropertyType.String)
            {
                string nextId = "";
                string g;
                long fid;
                if (obj != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out g, out fid))
                    nextId = g + ":" + fid;
                idProp.stringValue = nextId;
            }
            return true;
        }

        static List<object> CollectFeatures(Component vfComp, out bool fromLegacyConfig)
        {
            fromLegacyConfig = false;
            var list = new List<object>();
            if (vfComp == null) return list;
            if (s_contentField != null)
            {
                var c = s_contentField.GetValue(vfComp);
                if (c != null) list.Add(c);
            }
            if (list.Count == 0 && s_configField != null && s_configFeaturesField != null)
            {
                var cfg = s_configField.GetValue(vfComp);
                var feats = cfg != null ? s_configFeaturesField.GetValue(cfg) as IList : null;
                if (feats != null)
                {
                    foreach (var f in feats) if (f != null) list.Add(f);
                    if (list.Count > 0) fromLegacyConfig = true;
                }
            }
            return list;
        }

        static bool GetBool(FieldInfo fi, object target, bool defVal = false)
        {
            if (fi == null || target == null) return defVal;
            object v = fi.GetValue(target);
            return v is bool ? (bool)v : defVal;
        }

        static string GetString(FieldInfo fi, object target)
        {
            return fi != null && target != null ? fi.GetValue(target) as string ?? "" : "";
        }

        sealed class IconRule
        {
            public string path;
            public Texture2D icon;
            public bool applied;
        }

        sealed class MoveRule
        {
            public string fromPath;
            public string toPath;
        }

        sealed class ReorderRule
        {
            public string path;
            public int position;
        }

        /// <summary>Populates VRCFury Toggles, FullController menus, SPS menus, and previews Move/SetIcon/Reorder rules.</summary>
        public static void ApplyToModel(MSModel model)
        {
            EnsureInit();
            if (model == null || model.avatar == null || s_vrcFuryType == null) return;

            var avatarGo = model.avatar.gameObject;
            var root = model.avatar.transform;

            var vfComponents = avatarGo.GetComponentsInChildren(s_vrcFuryType, true);
            var moveRules = new List<MoveRule>();
            var reorderRules = new List<ReorderRule>();
            var iconRules = new List<IconRule>();

            Component spsOptionsComp = null;
            object spsOptionsFeat = null;

            foreach (var comp in vfComponents)
            {
                if (comp == null || IsEditorOnly(comp.transform, root)) continue;
                var beh = comp as Behaviour;
                if (beh != null && !beh.enabled) continue;
                // Inactive GameObjects with VRCFury toggles/full controllers still contribute if activeSelf or toggled by others;
                // VRCFury checks IsEditorOnly only, matching MenuEstimator.

                bool legacy;
                foreach (var feat in CollectFeatures(comp, out legacy))
                {
                    if (feat == null) continue;
                    var ft = feat.GetType();
                    if (ft == s_spsOptionsType)
                    {
                        if (spsOptionsComp == null) { spsOptionsComp = comp; spsOptionsFeat = feat; }
                    }
                    else if (ft == s_moveMenuItemType)
                    {
                        string fromP = GetString(s_moveFromPath, feat);
                        string toP = GetString(s_moveToPath, feat);
                        if (!string.IsNullOrEmpty(fromP))
                            moveRules.Add(new MoveRule { fromPath = fromP, toPath = toP });
                    }
                    else if (ft == s_reorderMenuItemType)
                    {
                        string p = GetString(s_reorderPath, feat);
                        if (!string.IsNullOrEmpty(p) && s_reorderPos != null)
                        {
                            object posObj = s_reorderPos.GetValue(feat);
                            reorderRules.Add(new ReorderRule { path = p, position = posObj is int ? (int)posObj : 0 });
                        }
                    }
                    else if (ft == s_setIconType)
                    {
                        string p = GetString(s_setIconPath, feat);
                        var tex = s_setIconTex != null ? ReadGuid<Texture2D>(s_setIconTex.GetValue(feat)) : null;
                        if (!string.IsNullOrEmpty(p))
                            iconRules.Add(new IconRule { path = p, icon = tex });
                    }
                }
            }

            // 1. FullController menus
            foreach (var comp in vfComponents)
            {
                if (comp == null || IsEditorOnly(comp.transform, root)) continue;
                var beh = comp as Behaviour;
                if (beh != null && !beh.enabled) continue;
                bool legacy;
                foreach (var feat in CollectFeatures(comp, out legacy))
                {
                    if (feat == null || feat.GetType() != s_fullControllerType) continue;
                    AddFullControllerMenus(model, comp, feat);
                }
            }

            // 2. VRCFury Toggles
            foreach (var comp in vfComponents)
            {
                if (comp == null || IsEditorOnly(comp.transform, root)) continue;
                var beh = comp as Behaviour;
                if (beh != null && !beh.enabled) continue;
                bool legacy;
                foreach (var feat in CollectFeatures(comp, out legacy))
                {
                    if (feat == null || feat.GetType() != s_toggleType) continue;
                    AddToggle(model, comp, feat, legacy);
                }
            }

            // 3. SPS (FeatureOrder.MoveSpsMenus happens before MoveMenuItems)
            AddSpsMenus(model, spsOptionsComp, spsOptionsFeat);

            // 4. Simulate MoveMenuItem + SetIcon (MenuChangesService.BetweenSteps pattern)
            ApplyIcons(model, iconRules);
            foreach (var mr in moveRules)
            {
                if (ApplyMoveRule(model, mr.fromPath, mr.toPath))
                    ApplyIcons(model, iconRules);
            }
            ApplyIcons(model, iconRules);

            // 5. Simulate ReorderMenuItem (FinalizeMenuService)
            foreach (var rr in reorderRules)
                ApplyReorderRule(model, rr.path, rr.position);

            // 6. Refresh slot count / page hierarchy titles & prune empty virtual folders left behind
            PruneEmptyVirtualFolders(model, model.root);
        }

        static void AddFullControllerMenus(MSModel model, Component comp, object feat)
        {
            var addedAny = false;
            var entries = s_fcMenus != null ? s_fcMenus.GetValue(feat) as IList : null;
            if (entries != null)
            {
                foreach (var e in entries)
                {
                    if (e == null) continue;
                    var menu = s_fcEntryMenu != null ? ReadGuid<VRCExpressionsMenu>(s_fcEntryMenu.GetValue(e)) : null;
                    string prefix = s_fcEntryPrefix != null ? GetString(s_fcEntryPrefix, e) : "";
                    if (menu == null) continue;
                    MergeMenuIntoPath(model, menu, SplitPath(prefix), comp);
                    addedAny = true;
                }
            }
            if (!addedAny && s_fcLegacyMenu != null)
            {
                var menu = ReadGuid<VRCExpressionsMenu>(s_fcLegacyMenu.GetValue(feat));
                string prefix = s_fcLegacySubmenu != null ? GetString(s_fcLegacySubmenu, feat) : "";
                if (menu != null) MergeMenuIntoPath(model, menu, SplitPath(prefix), comp);
            }
        }

        static void MergeMenuIntoPath(MSModel model, VRCExpressionsMenu menu, List<string> prefixSegs, Component vfComp)
        {
            if (menu == null || menu.controls == null) return;
            MSPage targetPage = EnsureFolderPath(model, prefixSegs, vfComp, MSSlotKind.VrcFuryVirtualFolder);
            if (targetPage == null) return;
            string folderVfPath = JoinPath(prefixSegs);

            foreach (var ctrl in menu.controls)
            {
                if (ctrl == null) continue;
                string leaf = ctrl.name ?? "";
                string itemPath = CombinePath(folderVfPath, leaf);

                if (ctrl.type == VRCExpressionsMenu.Control.ControlType.SubMenu)
                {
                    var existing = FindMatchingSlot(targetPage, leaf, VRCExpressionsMenu.Control.ControlType.SubMenu);
                    if (existing != null && existing.submenu != null)
                    {
                        if (ctrl.icon != null && existing.icon == null) existing.icon = ctrl.icon;
                        if (ctrl.subMenu != null)
                        {
                            var childSegs = new List<string>(prefixSegs) { leaf };
                            MergeMenuIntoPath(model, ctrl.subMenu, childSegs, vfComp);
                        }
                        continue;
                    }
                }

                var slot = CreateSlotFromControl(ctrl);
                slot.kind = MSSlotKind.VrcFuryAsset;
                slot.vfComponent = vfComp;
                slot.vfSourcePath = itemPath;
                slot.vfCurrentPath = itemPath;
                slot.vfReadOnlySchema = true;
                slot.asset = menu;
                if (ctrl.type == VRCExpressionsMenu.Control.ControlType.SubMenu && ctrl.subMenu != null)
                {
                    slot.submenu = model.PageForAsset(targetPage, ctrl.subMenu, leaf, null, null);
                    if (slot.submenu != null)
                    {
                        slot.submenu.vfFolderPath = itemPath;
                        TagSubtreeAsVrcFury(model, slot.submenu, vfComp, itemPath);
                    }
                }
                targetPage.slots.Add(slot);
            }
        }

        static void TagSubtreeAsVrcFury(MSModel model, MSPage page, Component vfComp, string folderPath)
        {
            if (page == null) return;
            page.vfFolderPath = folderPath;
            foreach (var s in page.slots)
            {
                if (s == null) continue;
                if (s.kind == MSSlotKind.Asset) s.kind = MSSlotKind.VrcFuryAsset;
                if (s.vfComponent == null) s.vfComponent = vfComp;
                s.vfReadOnlySchema = true;
                string childPath = CombinePath(folderPath, s.name);
                if (string.IsNullOrEmpty(s.vfSourcePath)) s.vfSourcePath = childPath;
                if (string.IsNullOrEmpty(s.vfCurrentPath)) s.vfCurrentPath = childPath;
                if (s.submenu != null) TagSubtreeAsVrcFury(model, s.submenu, vfComp, childPath);
            }
        }

        static void AddToggle(MSModel model, Component comp, object feat, bool legacy)
        {
            if (!GetBool(s_togAddMenuItem, feat, true)) return;
            string rawPath = GetString(s_togName, feat);
            bool enableIcon = GetBool(s_togEnableIcon, feat, false);
            var tex = enableIcon && s_togIcon != null ? ReadGuid<Texture2D>(s_togIcon.GetValue(feat)) : null;
            if (string.IsNullOrEmpty(rawPath) && tex == null) return;

            var segs = SplitPath(rawPath);
            if (segs.Count == 0) segs.Add(comp.gameObject.name);

            string leaf = segs[segs.Count - 1];
            var parentSegs = segs.GetRange(0, segs.Count - 1);
            MSPage targetPage = EnsureFolderPath(model, parentSegs, comp, MSSlotKind.VrcFuryVirtualFolder);
            if (targetPage == null) return;

            bool isSlider = GetBool(s_togSlider, feat, false);
            bool isHold = GetBool(s_togHoldButton, feat, false);
            bool defaultOn = GetBool(s_togDefaultOn, feat, false);
            bool saved = GetBool(s_togSaved, feat, false);
            bool useGlobal = GetBool(s_togUseGlobalParam, feat, false);
            string globalParam = useGlobal ? GetString(s_togGlobalParam, feat) : "";
            string normalizedPath = JoinPath(segs);

            targetPage.slots.Add(new MSSlot
            {
                kind = MSSlotKind.VrcFuryToggle,
                name = leaf,
                icon = tex,
                type = isSlider
                    ? VRCExpressionsMenu.Control.ControlType.RadialPuppet
                    : (isHold ? VRCExpressionsMenu.Control.ControlType.Button : VRCExpressionsMenu.Control.ControlType.Toggle),
                parameter = isSlider ? "" : globalParam,
                subParameters = isSlider ? new[] { globalParam } : new string[0],
                value = 1f,
                vfComponent = comp,
                vfSourcePath = normalizedPath,
                vfCurrentPath = normalizedPath,
                vfSlider = isSlider,
                vfHoldButton = isHold,
                vfDefaultOn = defaultOn,
                vfSaved = saved,
                vfReadOnlySchema = legacy,
            });
        }

        static void AddSpsMenus(MSModel model, Component spsOptComp, object spsOptFeat)
        {
            var root = model.avatar.transform;
            var plugs = s_hapticPlugType != null ? model.avatar.GetComponentsInChildren(s_hapticPlugType, true) : new Component[0];
            var sockets = s_hapticSocketType != null ? model.avatar.GetComponentsInChildren(s_hapticSocketType, true) : new Component[0];

            bool hasPlug = false;
            foreach (var p in plugs)
            {
                if (p == null || IsEditorOnly(p.transform, root)) continue;
                if (GetBool(s_plugEnableSps, p, true)) { hasPlug = true; break; }
            }

            var activeSockets = new List<Component>();
            foreach (var s in sockets)
            {
                if (s == null || IsEditorOnly(s.transform, root)) continue;
                activeSockets.Add(s);
            }

            if (!hasPlug && activeSockets.Count == 0 && spsOptComp == null) return;

            string basePath = spsOptFeat != null ? GetString(s_spsMenuPath, spsOptFeat) : "";
            if (string.IsNullOrWhiteSpace(basePath)) basePath = "SPS";
            var spsTex = spsOptFeat != null && s_spsMenuIcon != null ? ReadGuid<Texture2D>(s_spsMenuIcon.GetValue(spsOptFeat)) : null;

            var segs = SplitPath(basePath);
            if (segs.Count == 0) segs.Add("SPS");
            string spsFolderName = segs[segs.Count - 1];
            var parentSegs = segs.GetRange(0, segs.Count - 1);

            MSPage parentPage = EnsureFolderPath(model, parentSegs, spsOptComp, MSSlotKind.VrcFuryVirtualFolder);
            if (parentPage == null) return;

            string normalizedSpsPath = JoinPath(segs);
            var spsPage = new MSPage
            {
                key = new object(),
                parent = parentPage,
                title = spsFolderName,
                vfFolderPath = normalizedSpsPath,
                isVrcFuryVirtual = true,
            };
            model.pages[spsPage.key] = spsPage;

            var spsSlot = new MSSlot
            {
                kind = MSSlotKind.VrcFurySps,
                name = spsFolderName,
                icon = spsTex,
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                submenu = spsPage,
                vfComponent = spsOptComp,
                vfSpsOptions = spsOptComp,
                vfSourcePath = normalizedSpsPath,
                vfCurrentPath = normalizedSpsPath,
            };
            parentPage.slots.Add(spsSlot);

            bool autoAvail = spsOptFeat == null || GetBool(s_spsAutoModeAvailable, spsOptFeat, true);
            if (autoAvail)
            {
                spsPage.slots.Add(new MSSlot
                {
                    kind = MSSlotKind.VrcFurySps,
                    name = "Auto",
                    type = VRCExpressionsMenu.Control.ControlType.Toggle,
                    vfIsSpsChild = true,
                    vfComponent = spsOptComp,
                    vfSpsOptions = spsOptComp,
                    vfSourcePath = CombinePath(normalizedSpsPath, "Auto"),
                    vfCurrentPath = CombinePath(normalizedSpsPath, "Auto"),
                });
            }

            foreach (var sock in activeSockets)
            {
                if (!GetBool(s_socketAddMenuItem, sock, true)) continue;
                string sockName = GetString(s_socketName, sock);
                if (string.IsNullOrWhiteSpace(sockName)) sockName = sock.gameObject.name;
                var sockIcon = s_socketMenuIcon != null ? ReadGuid<Texture2D>(s_socketMenuIcon.GetValue(sock)) : null;
                string itemPath = CombinePath(normalizedSpsPath, sockName);
                spsPage.slots.Add(new MSSlot
                {
                    kind = MSSlotKind.VrcFurySps,
                    name = sockName,
                    icon = sockIcon,
                    type = VRCExpressionsMenu.Control.ControlType.Toggle,
                    vfIsSpsChild = true,
                    vfComponent = sock,
                    vfSpsOptions = spsOptComp,
                    vfSourcePath = itemPath,
                    vfCurrentPath = itemPath,
                });
            }
        }

        static MSPage EnsureFolderPath(MSModel model, IList<string> segments, Component ownerComp, MSSlotKind folderKind)
        {
            MSPage cur = model.root;
            if (cur == null || segments == null || segments.Count == 0) return cur;

            var built = new List<string>(segments.Count);
            for (int i = 0; i < segments.Count; i++)
            {
                string seg = segments[i];
                if (string.IsNullOrEmpty(seg)) continue;
                built.Add(seg);
                string curVfPath = JoinPath(built);

                MSSlot found = FindMatchingSlot(cur, seg, VRCExpressionsMenu.Control.ControlType.SubMenu);
                if (found != null)
                {
                    if (found.submenu == null)
                    {
                        var page = new MSPage
                        {
                            key = new object(),
                            parent = cur,
                            title = seg,
                            vfFolderPath = curVfPath,
                            isVrcFuryVirtual = found.kind == MSSlotKind.VrcFuryVirtualFolder,
                        };
                        model.pages[page.key] = page;
                        found.submenu = page;
                    }
                    if (string.IsNullOrEmpty(found.submenu.vfFolderPath))
                        found.submenu.vfFolderPath = curVfPath;
                    cur = found.submenu;
                    continue;
                }

                var sub = new MSPage
                {
                    key = new object(),
                    parent = cur,
                    title = seg,
                    vfFolderPath = curVfPath,
                    isVrcFuryVirtual = true,
                };
                model.pages[sub.key] = sub;
                cur.slots.Add(new MSSlot
                {
                    kind = folderKind,
                    name = seg,
                    type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    submenu = sub,
                    vfComponent = ownerComp,
                    vfSourcePath = curVfPath,
                    vfCurrentPath = curVfPath,
                });
                cur = sub;
            }
            return cur;
        }

        static MSSlot FindMatchingSlot(MSPage page, string unescapedName, VRCExpressionsMenu.Control.ControlType? typeFilter = null)
        {
            if (page == null) return null;
            for (int i = 0; i < page.slots.Count; i++)
            {
                var s = page.slots[i];
                if (s == null || s.kind == MSSlotKind.More) continue;
                if (typeFilter.HasValue && s.type != typeFilter.Value) continue;
                string slotPlain = MSEdit.PlainName(s.name);
                if (string.Equals(s.name, unescapedName, StringComparison.Ordinal) ||
                    string.Equals(slotPlain, MSEdit.PlainName(unescapedName), StringComparison.Ordinal))
                    return s;
            }
            return null;
        }

        static bool FindSlotByPath(MSModel model, string vfPath, out MSPage parentPage, out MSSlot slot)
        {
            parentPage = null;
            slot = null;
            var segs = SplitPath(vfPath);
            if (segs.Count == 0 || model == null || model.root == null) return false;

            MSPage cur = model.root;
            for (int i = 0; i < segs.Count - 1; i++)
            {
                var folder = FindMatchingSlot(cur, segs[i], VRCExpressionsMenu.Control.ControlType.SubMenu);
                if (folder == null || folder.submenu == null) return false;
                cur = folder.submenu;
            }
            var target = FindMatchingSlot(cur, segs[segs.Count - 1], null);
            if (target == null) return false;
            parentPage = cur;
            slot = target;
            return true;
        }

        static void ApplyIcons(MSModel model, List<IconRule> rules)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                var r = rules[i];
                if (r.applied) continue;
                MSPage parent;
                MSSlot s;
                if (FindSlotByPath(model, r.path, out parent, out s))
                {
                    s.icon = r.icon;
                    r.applied = true;
                }
            }
        }

        static bool ApplyMoveRule(MSModel model, string fromPath, string toPath)
        {
            MSPage fromParent;
            MSSlot slot;
            if (!FindSlotByPath(model, fromPath, out fromParent, out slot)) return false;

            fromParent.slots.Remove(slot);
            if (string.IsNullOrWhiteSpace(toPath))
            {
                PruneVirtualUpward(model, fromParent);
                return true;
            }

            var toSegs = SplitPath(toPath);
            if (toSegs.Count == 0)
            {
                PruneVirtualUpward(model, fromParent);
                return true;
            }

            string newLeaf = toSegs[toSegs.Count - 1];
            var targetParentSegs = toSegs.GetRange(0, toSegs.Count - 1);
            MSPage toParent = EnsureFolderPath(model, targetParentSegs, slot.vfComponent, MSSlotKind.VrcFuryVirtualFolder);
            if (toParent == null) return false;

            slot.name = newLeaf;
            string normalizedTo = JoinPath(toSegs);
            UpdateSubtreePaths(slot, normalizedTo, toParent);
            toParent.slots.Add(slot);
            PruneVirtualUpward(model, fromParent);
            return true;
        }

        static void UpdateSubtreePaths(MSSlot slot, string newPath, MSPage newParent, HashSet<MSPage> visited = null)
        {
            if (slot == null) return;
            slot.vfCurrentPath = newPath;
            if (slot.submenu == null) return;
            if (visited == null) visited = new HashSet<MSPage>();
            if (!visited.Add(slot.submenu)) return;
            slot.submenu.parent = newParent;
            slot.submenu.title = slot.name;
            slot.submenu.vfFolderPath = newPath;
            foreach (var c in slot.submenu.slots)
            {
                if (c == null || c.kind == MSSlotKind.More) continue;
                UpdateSubtreePaths(c, CombinePath(newPath, c.name), slot.submenu, visited);
            }
        }

        static void ApplyReorderRule(MSModel model, string path, int position)
        {
            MSPage parent;
            MSSlot slot;
            if (!FindSlotByPath(model, path, out parent, out slot)) return;
            int oldIdx = parent.slots.IndexOf(slot);
            if (oldIdx < 0) return;
            parent.slots.RemoveAt(oldIdx);
            int targetIdx = position < 0
                ? Mathf.Max(0, parent.slots.Count + position + 1)
                : Mathf.Clamp(position, 0, parent.slots.Count);
            parent.slots.Insert(targetIdx, slot);
        }

        static void PruneVirtualUpward(MSModel model, MSPage page)
        {
            var cur = page;
            var visited = new HashSet<MSPage>();
            while (cur != null && visited.Add(cur) && !cur.IsRoot && cur.isVrcFuryVirtual && cur.slots.Count == 0 && cur.parent != null)
            {
                var p = cur.parent;
                for (int i = p.slots.Count - 1; i >= 0; i--)
                {
                    if (p.slots[i].submenu == cur && p.slots[i].kind == MSSlotKind.VrcFuryVirtualFolder)
                        p.slots.RemoveAt(i);
                }
                model.pages.Remove(cur.key);
                cur = p;
            }
        }

        static void PruneEmptyVirtualFolders(MSModel model, MSPage page, HashSet<MSPage> visited = null)
        {
            if (page == null) return;
            if (visited == null) visited = new HashSet<MSPage>();
            if (!visited.Add(page)) return;
            for (int i = page.slots.Count - 1; i >= 0; i--)
            {
                var s = page.slots[i];
                if (s.submenu != null) PruneEmptyVirtualFolders(model, s.submenu, visited);
                if (s.kind == MSSlotKind.VrcFuryVirtualFolder && (s.submenu == null || s.submenu.slots.Count == 0))
                {
                    if (s.submenu != null) model.pages.Remove(s.submenu.key);
                    page.slots.RemoveAt(i);
                }
            }
        }

        static MSSlot CreateSlotFromControl(VRCExpressionsMenu.Control c)
        {
            var slot = new MSSlot
            {
                name = c.name ?? "",
                icon = c.icon,
                type = c.type,
                parameter = c.parameter != null ? c.parameter.name ?? "" : "",
                value = c.value,
            };
            if (c.subParameters != null)
            {
                slot.subParameters = new string[c.subParameters.Length];
                for (int i = 0; i < c.subParameters.Length; i++)
                    slot.subParameters[i] = c.subParameters[i] != null ? c.subParameters[i].name ?? "" : "";
            }
            return slot;
        }

        // ===========================================================================================================
        // Non-destructive Undo-able Write-backs (SerializedObject + Undo, Root-only override rules)
        // ===========================================================================================================

        public static bool CanEditToggle(MSSlot slot)
        {
            return slot != null && slot.kind == MSSlotKind.VrcFuryToggle && slot.vfComponent != null && !slot.vfReadOnlySchema;
        }

        public static bool RenameToggle(MSSlot slot, string newLeafName)
        {
            if (!CanEditToggle(slot) || string.IsNullOrEmpty(newLeafName)) return false;
            var so = new SerializedObject(slot.vfComponent);
            var content = so.FindProperty("content");
            var nameProp = content != null ? content.FindPropertyRelative("name") : null;
            if (nameProp == null || nameProp.propertyType != SerializedPropertyType.String) return false;

            var segs = SplitPath(nameProp.stringValue);
            string newPath = segs.Count <= 1
                ? EscapeSegment(newLeafName)
                : JoinPath(segs.GetRange(0, segs.Count - 1)) + "/" + EscapeSegment(newLeafName);

            Undo.RecordObject(slot.vfComponent, UndoName);
            nameProp.stringValue = newPath;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(slot.vfComponent);
            RewriteRulePaths(slot.vfComponent.GetComponentInParent<VRCAvatarDescriptor>(true), slot.vfCurrentPath, newPath);
            return true;
        }

        public static bool MoveToggle(MSSlot slot, string targetFolderPath, string overrideLeafName = null)
        {
            if (!CanEditToggle(slot)) return false;
            var so = new SerializedObject(slot.vfComponent);
            var content = so.FindProperty("content");
            var nameProp = content != null ? content.FindPropertyRelative("name") : null;
            if (nameProp == null || nameProp.propertyType != SerializedPropertyType.String) return false;

            string leaf = !string.IsNullOrEmpty(overrideLeafName) ? overrideLeafName : slot.name;
            string nextPath = CombinePath(targetFolderPath, leaf);

            Undo.RecordObject(slot.vfComponent, UndoName);
            nameProp.stringValue = nextPath;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(slot.vfComponent);
            return true;
        }

        public static bool SetToggleIcon(MSSlot slot, Texture2D icon)
        {
            if (!CanEditToggle(slot)) return false;
            var so = new SerializedObject(slot.vfComponent);
            var content = so.FindProperty("content");
            var enableProp = content != null ? content.FindPropertyRelative("enableIcon") : null;
            var iconProp = content != null ? content.FindPropertyRelative("icon") : null;
            if (enableProp == null || iconProp == null) return false;

            Undo.RecordObject(slot.vfComponent, UndoName);
            enableProp.boolValue = icon != null;
            WriteGuidProperty(iconProp, icon);
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(slot.vfComponent);
            return true;
        }

        public static bool SetToggleOptions(MSSlot slot, bool defaultOn, bool saved)
        {
            if (!CanEditToggle(slot)) return false;
            var so = new SerializedObject(slot.vfComponent);
            var content = so.FindProperty("content");
            if (content == null) return false;
            var defProp = content.FindPropertyRelative("defaultOn");
            var savProp = content.FindPropertyRelative("saved");
            if (defProp == null || savProp == null) return false;

            Undo.RecordObject(slot.vfComponent, UndoName);
            defProp.boolValue = defaultOn;
            savProp.boolValue = saved;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(slot.vfComponent);
            return true;
        }

        public static Component DuplicateToggle(MSSlot slot, MSModel model)
        {
            if (!CanEditToggle(slot)) return null;
            var src = slot.vfComponent;
            var go = src.gameObject;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                var copy = Undo.AddComponent(go, src.GetType());
                if (copy == null) return null;
                EditorUtility.CopySerialized(src, copy);

                var so = new SerializedObject(copy);
                var content = so.FindProperty("content");
                var nameProp = content != null ? content.FindPropertyRelative("name") : null;
                if (nameProp == null || nameProp.propertyType != SerializedPropertyType.String)
                {
                    Undo.DestroyObjectImmediate(copy);
                    return null;
                }

                string origPath = nameProp.stringValue;
                var segs = SplitPath(origPath);
                string folder = segs.Count > 1 ? JoinPath(segs.GetRange(0, segs.Count - 1)) : "";
                string baseLeaf = segs.Count > 0 ? segs[segs.Count - 1] : src.gameObject.name;

                string candidateLeaf = baseLeaf + " (Copy)";
                int n = 2;
                while (PathExists(model, CombinePath(folder, candidateLeaf)))
                    candidateLeaf = baseLeaf + " (Copy " + (n++) + ")";

                nameProp.stringValue = CombinePath(folder, candidateLeaf);
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(copy);
                return copy;
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }

        static bool PathExists(MSModel model, string vfPath)
        {
            MSPage dummyP;
            MSSlot dummyS;
            return FindSlotByPath(model, vfPath, out dummyP, out dummyS);
        }

        public static bool CanDirectDestroyComponent(Component comp)
        {
            if (comp == null || EditorUtility.IsPersistent(comp)) return false;
            return !PrefabUtility.IsPartOfPrefabInstance(comp) || PrefabUtility.IsAddedComponentOverride(comp);
        }

        public static bool DeleteOrHide(MSSlot slot, VRCAvatarDescriptor avatar)
        {
            if (slot == null || avatar == null) return false;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                return DeleteOrHideInternal(slot, avatar);
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }

        static bool DeleteOrHideInternal(MSSlot slot, VRCAvatarDescriptor avatar)
        {
            if (slot.kind == MSSlotKind.VrcFuryToggle && slot.vfComponent != null)
            {
                if (CanDirectDestroyComponent(slot.vfComponent))
                {
                    RemoveAvatarRootRulesForPath(avatar, slot.vfSourcePath, slot.vfCurrentPath);
                    Undo.DestroyObjectImmediate(slot.vfComponent);
                    return true;
                }
                return UpsertMoveMenuItem(avatar, slot.vfSourcePath, slot.vfCurrentPath, "");
            }

            if (slot.kind == MSSlotKind.VrcFuryVirtualFolder && slot.submenu != null)
            {
                var leaves = new List<MSSlot>();
                CollectAllLeafSlots(slot.submenu, leaves);
                if (leaves.Count == 0) return false;
                bool any = false;
                foreach (var leaf in leaves)
                    if (DeleteOrHideInternal(leaf, avatar)) any = true;
                return any;
            }

            if (slot.kind == MSSlotKind.VrcFuryAsset || slot.kind == MSSlotKind.VrcFurySps)
            {
                return UpsertMoveMenuItem(avatar, slot.vfSourcePath, slot.vfCurrentPath, "");
            }

            return false;
        }

        static void CollectAllLeafSlots(MSPage page, List<MSSlot> outList, HashSet<MSPage> visited = null)
        {
            if (page == null) return;
            if (visited == null) visited = new HashSet<MSPage>();
            if (!visited.Add(page)) return;
            foreach (var s in page.slots)
            {
                if (s == null || s.kind == MSSlotKind.More) continue;
                if (s.kind == MSSlotKind.VrcFuryVirtualFolder && s.submenu != null)
                    CollectAllLeafSlots(s.submenu, outList, visited);
                else
                    outList.Add(s);
            }
        }

        public static bool MoveSlotOrFolder(MSSlot slot, string targetFolderPath, VRCAvatarDescriptor avatar, string newLeafName = null)
        {
            if (slot == null || avatar == null) return false;
            string leaf = !string.IsNullOrEmpty(newLeafName) ? newLeafName : slot.name;
            string toPath = CombinePath(targetFolderPath, leaf);

            if (slot.kind == MSSlotKind.VrcFuryToggle && !slot.vfReadOnlySchema)
            {
                if (!string.IsNullOrEmpty(slot.vfCurrentPath) && slot.vfCurrentPath != slot.vfSourcePath)
                    return UpsertMoveMenuItem(avatar, slot.vfSourcePath, slot.vfCurrentPath, toPath);
                return MoveToggle(slot, targetFolderPath, newLeafName);
            }

            if (slot.kind == MSSlotKind.VrcFurySps && !slot.vfIsSpsChild)
            {
                return MoveOrRenameSpsRoot(avatar, toPath, slot.vfSpsOptions);
            }

            if (slot.kind == MSSlotKind.VrcFuryVirtualFolder && slot.submenu != null)
            {
                // If every descendant inside this virtual folder is an editable VRCFury Toggle,
                // move them directly so VRCFury never leaves an orphaned empty SubMenu at Root.
                var leaves = new List<MSSlot>();
                CollectAllLeafSlots(slot.submenu, leaves);
                bool allEditableToggles = leaves.Count > 0;
                foreach (var l in leaves)
                {
                    if (l.kind != MSSlotKind.VrcFuryToggle || l.vfReadOnlySchema || l.vfComponent == null
                        || !string.Equals(l.vfCurrentPath, l.vfSourcePath, StringComparison.Ordinal))
                    {
                        allEditableToggles = false;
                        break;
                    }
                }
                if (allEditableToggles)
                {
                    Undo.IncrementCurrentGroup();
                    int group = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName(UndoName);
                    try
                    {
                        string oldPrefix = slot.vfCurrentPath;
                        foreach (var l in leaves)
                        {
                            string rel = l.vfCurrentPath;
                            if (!string.IsNullOrEmpty(oldPrefix) && rel.StartsWith(oldPrefix + "/", StringComparison.Ordinal))
                                rel = rel.Substring(oldPrefix.Length + 1);
                            else
                                rel = EscapeSegment(l.name);
                            string dst = string.IsNullOrEmpty(toPath) ? rel : toPath + "/" + rel;
                            var so = new SerializedObject(l.vfComponent);
                            var content = so.FindProperty("content");
                            var nameProp = content != null ? content.FindPropertyRelative("name") : null;
                            if (nameProp != null)
                            {
                                Undo.RecordObject(l.vfComponent, UndoName);
                                nameProp.stringValue = dst;
                                so.ApplyModifiedProperties();
                                EditorUtility.SetDirty(l.vfComponent);
                            }
                        }
                        if (!string.IsNullOrEmpty(oldPrefix) && !string.Equals(oldPrefix, toPath, StringComparison.Ordinal))
                            RewriteRulePaths(avatar, oldPrefix, toPath);
                        return true;
                    }
                    finally
                    {
                        Undo.CollapseUndoOperations(group);
                    }
                }
            }

            return UpsertMoveMenuItem(avatar, slot.vfSourcePath, slot.vfCurrentPath, toPath);
        }

        public static bool MoveOrRenameSpsRoot(VRCAvatarDescriptor avatar, string newMenuPath, Component existingOptComp = null)
        {
            EnsureInit();
            if (avatar == null || s_vrcFuryType == null || s_spsOptionsType == null) return false;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                var comp = FindExistingSingleFeature(avatar, s_spsOptionsType) ?? existingOptComp;
                bool created = false;
                if (comp == null)
                {
                    // SpsOptions carries [FeatureRootOnly] & [FeatureOnlyOneAllowed]: attach directly to avatar.gameObject.
                    comp = CreateRootFeatureComponent(avatar, s_spsOptionsType);
                    created = comp != null;
                }
                if (comp == null) return false;

                var so = new SerializedObject(comp);
                var content = so.FindProperty("content");
                var pathProp = content != null ? content.FindPropertyRelative("menuPath") : null;
                if (pathProp == null || pathProp.propertyType != SerializedPropertyType.String)
                {
                    if (created) Undo.DestroyObjectImmediate(comp);
                    return false;
                }

                Undo.RecordObject(comp, UndoName);
                pathProp.stringValue = newMenuPath ?? "SPS";
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(comp);
                return true;
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }

        public static bool SetSpsIcon(VRCAvatarDescriptor avatar, Texture2D icon, Component existingOptComp = null)
        {
            EnsureInit();
            if (avatar == null || s_vrcFuryType == null || s_spsOptionsType == null) return false;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                var comp = FindExistingSingleFeature(avatar, s_spsOptionsType) ?? existingOptComp;
                bool created = false;
                if (comp == null)
                {
                    comp = CreateRootFeatureComponent(avatar, s_spsOptionsType);
                    created = comp != null;
                }
                if (comp == null) return false;

                var so = new SerializedObject(comp);
                var content = so.FindProperty("content");
                var iconProp = content != null ? content.FindPropertyRelative("menuIcon") : null;
                if (iconProp == null)
                {
                    if (created) Undo.DestroyObjectImmediate(comp);
                    return false;
                }

                Undo.RecordObject(comp, UndoName);
                WriteGuidProperty(iconProp, icon);
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(comp);
                return true;
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }

        public static bool UpsertMoveMenuItem(VRCAvatarDescriptor avatar, string sourcePath, string currentPath, string toPath)
        {
            EnsureInit();
            if (avatar == null || s_vrcFuryType == null || s_moveMenuItemType == null) return false;
            if (string.IsNullOrEmpty(sourcePath) && string.IsNullOrEmpty(currentPath)) return false;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                // Check existing MoveMenuItem on avatar root that produced currentPath or matches sourcePath.
                Component match = null;
                foreach (var c in avatar.GetComponents(s_vrcFuryType))
                {
                    if (c == null || s_contentField == null) continue;
                    var f = s_contentField.GetValue(c);
                    if (f == null || f.GetType() != s_moveMenuItemType) continue;
                    string fFrom = GetString(s_moveFromPath, f);
                    string fTo = GetString(s_moveToPath, f);
                    if ((!string.IsNullOrEmpty(currentPath) && string.Equals(fTo, currentPath, StringComparison.Ordinal)) ||
                        string.Equals(fFrom, sourcePath, StringComparison.Ordinal))
                    {
                        match = c;
                        break;
                    }
                }

                // A new rule runs after the ones that brought the control to currentPath (its folder may have been moved).
                string origFrom = match != null ? GetString(s_moveFromPath, s_contentField.GetValue(match)) : (!string.IsNullOrEmpty(currentPath) ? currentPath : sourcePath);

                if (match != null && !string.IsNullOrEmpty(toPath) && string.Equals(origFrom, toPath, StringComparison.Ordinal)
                    && CanDirectDestroyComponent(match))
                {
                    Undo.DestroyObjectImmediate(match);
                    RewriteRulePaths(avatar, currentPath, toPath);
                    return true;
                }

                bool created = false;
                if (match == null)
                {
                    if (!string.IsNullOrEmpty(toPath) && string.Equals(origFrom, toPath, StringComparison.Ordinal))
                        return true;
                    match = CreateRootFeatureComponent(avatar, s_moveMenuItemType);
                    created = match != null;
                }
                if (match == null) return false;

                var so = new SerializedObject(match);
                var content = so.FindProperty("content");
                var pFrom = content != null ? content.FindPropertyRelative("fromPath") : null;
                var pTo = content != null ? content.FindPropertyRelative("toPath") : null;
                if (pFrom == null || pTo == null)
                {
                    if (created) Undo.DestroyObjectImmediate(match);
                    return false;
                }

                Undo.RecordObject(match, UndoName);
                pFrom.stringValue = origFrom;
                pTo.stringValue = toPath ?? "";
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(match);

                if (!string.IsNullOrEmpty(toPath) && !string.IsNullOrEmpty(currentPath) && currentPath != toPath)
                    RewriteRulePaths(avatar, currentPath, toPath);

                return true;
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }

        public static bool UpsertSetIcon(VRCAvatarDescriptor avatar, string path, Texture2D icon)
        {
            EnsureInit();
            if (avatar == null || s_vrcFuryType == null || s_setIconType == null || string.IsNullOrEmpty(path)) return false;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                Component match = null;
                foreach (var c in avatar.GetComponents(s_vrcFuryType))
                {
                    if (c == null || s_contentField == null) continue;
                    var f = s_contentField.GetValue(c);
                    if (f != null && f.GetType() == s_setIconType && string.Equals(GetString(s_setIconPath, f), path, StringComparison.Ordinal))
                    {
                        match = c;
                        break;
                    }
                }
                bool created = false;
                if (match == null)
                {
                    match = CreateRootFeatureComponent(avatar, s_setIconType);
                    created = match != null;
                }
                if (match == null) return false;

                var so = new SerializedObject(match);
                var content = so.FindProperty("content");
                var pPath = content != null ? content.FindPropertyRelative("path") : null;
                var pIcon = content != null ? content.FindPropertyRelative("icon") : null;
                if (pPath == null || pIcon == null)
                {
                    if (created) Undo.DestroyObjectImmediate(match);
                    return false;
                }

                Undo.RecordObject(match, UndoName);
                pPath.stringValue = path;
                WriteGuidProperty(pIcon, icon);
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(match);
                return true;
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }

        public static bool UpsertReorderMenuItem(VRCAvatarDescriptor avatar, string path, int position)
        {
            EnsureInit();
            if (avatar == null || s_vrcFuryType == null || s_reorderMenuItemType == null || string.IsNullOrEmpty(path)) return false;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                Component match = null;
                bool later = false;
                foreach (var c in avatar.GetComponents(s_vrcFuryType))
                {
                    if (c == null || s_contentField == null) continue;
                    var f = s_contentField.GetValue(c);
                    if (f == null || f.GetType() != s_reorderMenuItemType) continue;
                    if (match != null) { later = true; break; }
                    if (string.Equals(GetString(s_reorderPath, f), path, StringComparison.Ordinal)) match = c;
                }
                // Rules run in component order: the newest position must be set last, or a later rule shifts it.
                if (later && CanDirectDestroyComponent(match))
                {
                    Undo.DestroyObjectImmediate(match);
                    match = null;
                }
                bool created = false;
                if (match == null)
                {
                    match = CreateRootFeatureComponent(avatar, s_reorderMenuItemType);
                    created = match != null;
                }
                if (match == null) return false;

                var so = new SerializedObject(match);
                var content = so.FindProperty("content");
                var pPath = content != null ? content.FindPropertyRelative("path") : null;
                var pPos = content != null ? content.FindPropertyRelative("position") : null;
                if (pPath == null || pPos == null)
                {
                    if (created) Undo.DestroyObjectImmediate(match);
                    return false;
                }

                Undo.RecordObject(match, UndoName);
                pPath.stringValue = path;
                pPos.intValue = position;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(match);
                return true;
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }

        public static bool TryGetOverrideMenuSettings(VRCAvatarDescriptor avatar, out Component comp, out string nextText, out Texture2D nextIcon)
        {
            comp = null;
            nextText = "";
            nextIcon = null;
            EnsureInit();
            if (avatar == null || s_vrcFuryType == null || s_overrideMenuSettingsType == null) return false;

            foreach (var c in avatar.GetComponentsInChildren(s_vrcFuryType, true))
            {
                if (c == null || IsEditorOnly(c.transform, avatar.transform)) continue;
                var beh = c as Behaviour;
                if (beh != null && !beh.enabled) continue;
                bool legacy;
                foreach (var feat in CollectFeatures(c, out legacy))
                {
                    if (feat == null || feat.GetType() != s_overrideMenuSettingsType) continue;
                    comp = c;
                    nextText = GetString(s_ovrNextText, feat);
                    nextIcon = s_ovrNextIcon != null ? ReadGuid<Texture2D>(s_ovrNextIcon.GetValue(feat)) : null;
                    return true;
                }
            }
            return false;
        }

        static Component FindExistingSingleFeature(VRCAvatarDescriptor avatar, Type featureType)
        {
            foreach (var c in avatar.GetComponentsInChildren(s_vrcFuryType, true))
            {
                if (c == null || IsEditorOnly(c.transform, avatar.transform) || s_contentField == null) continue;
                var f = s_contentField.GetValue(c);
                if (f != null && f.GetType() == featureType) return c;
            }
            return null;
        }

        static Component CreateRootFeatureComponent(VRCAvatarDescriptor avatar, Type featureType)
        {
            if (s_contentField == null || featureType == null || s_vrcFuryType == null) return null;
            var comp = Undo.AddComponent(avatar.gameObject, s_vrcFuryType);
            if (comp == null) return null;
            var feat = Activator.CreateInstance(featureType);
            s_contentField.SetValue(comp, feat);
            EditorUtility.SetDirty(comp);
            return comp;
        }

        static void RewriteRulePaths(VRCAvatarDescriptor avatar, string oldPrefix, string newPrefix)
        {
            if (avatar == null || string.IsNullOrEmpty(oldPrefix)) return;
            foreach (var c in avatar.GetComponents(s_vrcFuryType))
            {
                if (c == null || s_contentField == null) continue;
                var f = s_contentField.GetValue(c);
                if (f == null) continue;
                var ft = f.GetType();
                string propName = ft == s_setIconType || ft == s_reorderMenuItemType ? "path" : null;
                if (propName == null) continue;
                string cur = ft == s_setIconType ? GetString(s_setIconPath, f) : GetString(s_reorderPath, f);
                if (cur != oldPrefix && !cur.StartsWith(oldPrefix + "/", StringComparison.Ordinal)) continue;
                string next;
                if (cur == oldPrefix) next = newPrefix ?? "";
                else if (string.IsNullOrEmpty(newPrefix)) next = cur.Substring(oldPrefix.Length + 1);
                else next = newPrefix + cur.Substring(oldPrefix.Length);
                var so = new SerializedObject(c);
                var content = so.FindProperty("content");
                var p = content != null ? content.FindPropertyRelative(propName) : null;
                if (p == null) continue;
                Undo.RecordObject(c, UndoName);
                p.stringValue = next;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(c);
            }
        }

        static void RemoveAvatarRootRulesForPath(VRCAvatarDescriptor avatar, string srcPath, string curPath)
        {
            if (avatar == null) return;
            bool hasSrc = !string.IsNullOrEmpty(srcPath);
            bool hasCur = !string.IsNullOrEmpty(curPath);
            if (!hasSrc && !hasCur) return;
            foreach (var c in avatar.GetComponents(s_vrcFuryType))
            {
                if (c == null || !CanDirectDestroyComponent(c) || s_contentField == null) continue;
                var f = s_contentField.GetValue(c);
                if (f == null) continue;
                var ft = f.GetType();
                bool hit = false;
                if (ft == s_moveMenuItemType)
                {
                    string fp = GetString(s_moveFromPath, f);
                    string tp = GetString(s_moveToPath, f);
                    hit = (hasSrc && fp == srcPath) || (hasCur && tp == curPath);
                }
                else if (ft == s_setIconType)
                {
                    string p = GetString(s_setIconPath, f);
                    hit = (hasSrc && p == srcPath) || (hasCur && p == curPath);
                }
                else if (ft == s_reorderMenuItemType)
                {
                    string p = GetString(s_reorderPath, f);
                    hit = (hasSrc && p == srcPath) || (hasCur && p == curPath);
                }
                if (hit) Undo.DestroyObjectImmediate(c);
            }
        }
    }
}
