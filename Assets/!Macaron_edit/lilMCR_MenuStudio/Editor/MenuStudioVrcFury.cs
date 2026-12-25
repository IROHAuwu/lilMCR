using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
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
        static Type s_hapticSocketEditorType;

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
        static FieldInfo s_spsLegacyModeAvailable, s_spsLegacySocketCompatibility, s_spsAddDpsTipLight;
        static FieldInfo s_socketName, s_socketAddMenuItem, s_socketMenuIcon, s_socketEnableAuto;
        static MethodInfo s_socketGetMenuName;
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
                    if (s_hapticSocketEditorType == null) s_hapticSocketEditorType = asm.GetType("VF.Inspector.VRCFuryHapticSocketEditor", false);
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
                    s_spsLegacyModeAvailable = s_spsOptionsType.GetField("legacyModeAvailable", Flags);
                    s_spsLegacySocketCompatibility = s_spsOptionsType.GetField("legacySocketCompatibility", Flags);
                    s_spsAddDpsTipLight = s_spsOptionsType.GetField("addDpsTipLight", Flags);
                }

                if (s_hapticSocketType != null)
                {
                    s_socketName = s_hapticSocketType.GetField("name", Flags);
                    s_socketAddMenuItem = s_hapticSocketType.GetField("addMenuItem", Flags);
                    s_socketMenuIcon = s_hapticSocketType.GetField("menuIcon", Flags);
                    s_socketEnableAuto = s_hapticSocketType.GetField("enableAuto", Flags);
                    if (s_hapticSocketEditorType != null)
                        s_socketGetMenuName = s_hapticSocketEditorType.GetMethod("GetMenuName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                            null, new[] { s_hapticSocketType }, null);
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

        // VRCFury sorts every page by the number of the build step that made the control. Its services are numbered before
        // the components, and those in hierarchy order; the SPS service's name sorts before the menu change service's.
        const int OrderSps = 1;
        const int OrderMenuChanges = 2;
        const int OrderFirstFeature = 3;

        struct Feature
        {
            public Component comp;
            public object model;
            public bool legacy;
            public int order;
        }

        /// <summary>Populates VRCFury Toggles, FullController menus, SPS menus, and previews Move/SetIcon/Reorder rules.</summary>
        public static void ApplyToModel(MSModel model)
        {
            EnsureInit();
            if (model == null || model.avatar == null || s_vrcFuryType == null) return;

            var avatarGo = model.avatar.gameObject;
            var root = model.avatar.transform;

            s_normalized.Clear();
            var features = new List<Feature>();
            foreach (var comp in avatarGo.GetComponentsInChildren(s_vrcFuryType, true))
            {
                if (comp == null || IsEditorOnly(comp.transform, root)) continue;
                var beh = comp as Behaviour;
                if (beh != null && !beh.enabled) continue;
                // Inactive GameObjects with VRCFury toggles/full controllers still contribute if activeSelf or toggled by others;
                // VRCFury checks IsEditorOnly only, matching MenuEstimator.
                bool legacy;
                foreach (var feat in CollectFeatures(comp, out legacy))
                    features.Add(new Feature { comp = comp, model = feat, legacy = legacy, order = OrderFirstFeature + features.Count });
            }

            var moveRules = new List<MoveRule>();
            var reorderRules = new List<ReorderRule>();
            var iconRules = new List<IconRule>();
            Component spsOptionsComp = null;
            object spsOptionsFeat = null;

            foreach (var f in features)
            {
                var feat = f.model;
                var ft = feat.GetType();
                if (ft == s_spsOptionsType)
                {
                    if (spsOptionsComp == null) { spsOptionsComp = f.comp; spsOptionsFeat = feat; }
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

            bool changesMenu = features.Count > 0 || ActiveComponents(model, s_hapticSocketType).Count > 0 || ActiveComponents(model, s_hapticPlugType).Count > 0;
            var splits = changesMenu ? SplitAsModularAvatar(model) : new List<MaSplit>();

            // Same order as the build steps: a folder belongs to whatever made it first.
            foreach (var f in features)
                if (f.model.GetType() == s_fullControllerType) AddFullControllerMenus(model, f.comp, f.model, f.order);
            string spsPath = AddSpsMenus(model, spsOptionsComp, spsOptionsFeat);
            foreach (var f in features)
                if (f.model.GetType() == s_toggleType) AddToggle(model, f.comp, f.model, f.legacy, f.order);

            // VRCFury collects older SPS menus in its SPS folder before the rules of the avatar.
            if (spsPath != "SPS") moveRules.Insert(0, new MoveRule { fromPath = "SPS", toPath = spsPath });
            moveRules.Insert(0, new MoveRule { fromPath = "Sockets", toPath = spsPath });
            moveRules.Insert(0, new MoveRule { fromPath = "Holes", toPath = spsPath });

            if (s_withoutMoves) moveRules.Clear();
            // Simulate MoveMenuItem + SetIcon (MenuChangesService.BetweenSteps pattern)
            if (changesMenu)
            {
                ApplyIcons(model, iconRules);
                foreach (var mr in moveRules)
                {
                    if (ApplyMoveRule(model, mr.fromPath, mr.toPath))
                        ApplyIcons(model, iconRules);
                }
            }

            // Simulate ReorderMenuItem (FinalizeMenuService)
            SortPages(model);
            foreach (var rr in reorderRules)
                ApplyReorderRule(model, rr.path, rr.position);
            JoinUntouched(model, splits);
        }

        /// <summary>A page over the limit and the page Modular Avatar moves the rest of it to.</summary>
        sealed class MaSplit
        {
            public MSPage page, rest;
            public List<MSSlot> pageSlots, restSlots;
        }

        /// <summary>
        /// MA builds the menu before VRCFury and has split its long pages by then: what VRCFury adds comes after "More", and
        /// it does not find a folder that is behind it.
        /// </summary>
        static List<MaSplit> SplitAsModularAvatar(MSModel model)
        {
            var splits = new List<MaSplit>();
            int max = VRCExpressionsMenu.MAX_CONTROLS;
            if (max > 1000) return splits;   // such an SDK has no limit MA could split at
            foreach (var first in model.pages.Values.ToList())
            {
                for (var page = first; page.slots.Count > max;)
                {
                    var rest = new MSPage
                    {
                        key = new object(),
                        parent = page,
                        title = "More",
                        childRoot = page.childRoot,
                        vfFolderPath = CombinePath(MSModel.BuildFolderPathForPage(page), "More"),
                    };
                    rest.slots.AddRange(page.slots.GetRange(max - 1, page.slots.Count - max + 1));
                    page.slots.RemoveRange(max - 1, rest.slots.Count);
                    page.builtSlots = page.slots.ToList();
                    rest.builtSlots = rest.slots.ToList();
                    page.slots.Add(new MSSlot { kind = MSSlotKind.More, name = "More", type = VRCExpressionsMenu.Control.ControlType.SubMenu, submenu = rest });
                    SetParent(rest.slots, page, rest);
                    model.pages[rest.key] = rest;
                    splits.Add(new MaSplit { page = page, rest = rest, pageSlots = page.slots.ToList(), restSlots = rest.slots.ToList() });
                    page = rest;
                }
            }
            return splits;
        }

        /// <summary>Where VRCFury changed nothing the page is shown whole again, and only split for display.</summary>
        static void JoinUntouched(MSModel model, List<MaSplit> splits)
        {
            for (int i = splits.Count - 1; i >= 0; i--)
            {
                var s = splits[i];
                if (!s.page.slots.SequenceEqual(s.pageSlots) || !s.rest.slots.SequenceEqual(s.restSlots)) continue;
                s.page.slots.RemoveAt(s.page.slots.Count - 1);
                s.page.slots.AddRange(s.rest.slots);
                s.page.builtSlots = s.page.slots.ToList();
                foreach (var folder in s.rest.slots)
                    if (folder.submenu != null && folder.submenu.parent == s.rest) folder.submenu.vfFolderPath = MSModel.BuildFolderPathForPage(folder.submenu);   // it is still behind "More" for VRCFury
                SetParent(s.rest.slots, s.rest, s.page);
                model.pages.Remove(s.rest.key);
            }
        }

        static void SetParent(List<MSSlot> slots, MSPage from, MSPage to)
        {
            foreach (var s in slots)
                if (s.submenu != null && s.submenu.parent == from) s.submenu.parent = to;
        }

        static void SortPages(MSModel model)
        {
            foreach (var page in model.pages.Values)
            {
                bool sorted = true;
                for (int i = 1; i < page.slots.Count && sorted; i++) sorted = page.slots[i - 1].vfOrder <= page.slots[i].vfOrder;
                if (sorted) continue;
                var order = page.slots.OrderBy(s => s.vfOrder).ToList();   // stable, unlike List.Sort
                page.slots.Clear();
                page.slots.AddRange(order);
            }
        }

        static void AddFullControllerMenus(MSModel model, Component comp, object feat, int order)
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
                    MergeMenuIntoPath(model, menu, SplitPath(prefix), comp, order);
                    addedAny = true;
                }
            }
            if (!addedAny && s_fcLegacyMenu != null)
            {
                var menu = ReadGuid<VRCExpressionsMenu>(s_fcLegacyMenu.GetValue(feat));
                string prefix = s_fcLegacySubmenu != null ? GetString(s_fcLegacySubmenu, feat) : "";
                if (menu != null) MergeMenuIntoPath(model, menu, SplitPath(prefix), comp, order);
            }
        }

        static void MergeMenuIntoPath(MSModel model, VRCExpressionsMenu menu, List<string> prefixSegs, Component vfComp, int order)
        {
            if (menu == null || menu.controls == null) return;
            MSPage targetPage = EnsureFolderPath(model, prefixSegs, vfComp, order);
            if (targetPage == null) return;
            MergeMenuIntoPage(model, menu, targetPage, JoinPath(prefixSegs), vfComp, order, new Dictionary<VRCExpressionsMenu, MSPage>());
        }

        static void MergeMenuIntoPage(MSModel model, VRCExpressionsMenu menu, MSPage targetPage, string folderVfPath, Component vfComp, int order, Dictionary<VRCExpressionsMenu, MSPage> seen)
        {
            seen[menu] = targetPage;
            if (menu.controls == null) return;
            var sameName = new Dictionary<string, int>();
            foreach (var ctrl in menu.controls)
            {
                if (ctrl == null) continue;
                string leaf = ctrl.name ?? "";
                string itemPath = CombinePath(folderVfPath, leaf);
                bool opens = ctrl.type == VRCExpressionsMenu.Control.ControlType.SubMenu && ctrl.subMenu != null;
                MSPage known = null;

                if (opens)
                {
                    // The second submenu of one name joins the second folder of that name.
                    int nth;
                    sameName.TryGetValue(leaf, out nth);
                    sameName[leaf] = nth + 1;
                    // A menu asset that is linked twice stays one menu with two controls that open it.
                    var existing = seen.TryGetValue(ctrl.subMenu, out known) ? null : FindMatchingSlots(targetPage, leaf, true).ElementAtOrDefault(nth);
                    if (existing != null)
                    {
                        if (ctrl.icon != null && existing.icon == null) existing.icon = ctrl.icon;
                        MergeMenuIntoPage(model, ctrl.subMenu, SubmenuOf(model, existing, targetPage, itemPath), itemPath, vfComp, order, seen);
                        continue;
                    }
                }

                var slot = CreateSlotFromControl(ctrl);
                slot.kind = MSSlotKind.VrcFuryAsset;
                slot.vfComponent = vfComp;
                slot.vfSourcePath = itemPath;
                slot.vfCurrentPath = itemPath;
                slot.vfReadOnlySchema = true;
                slot.vfOrder = order;
                slot.asset = menu;
                if (known != null)
                {
                    if (!MSModel.PathTo(targetPage).Contains(known)) slot.submenu = known;   // a loop is cut here as elsewhere
                }
                else if (opens)
                {
                    slot.submenu = model.PageForAsset(targetPage, ctrl.subMenu, leaf, null, null);
                    if (slot.submenu != null)
                    {
                        seen[ctrl.subMenu] = slot.submenu;
                        slot.submenu.vfFolderPath = itemPath;
                        TagSubtreeAsVrcFury(model, slot.submenu, vfComp, itemPath, order);
                    }
                }
                targetPage.slots.Add(slot);
            }
        }

        static void TagSubtreeAsVrcFury(MSModel model, MSPage page, Component vfComp, string folderPath, int order)
        {
            if (page == null) return;
            page.vfFolderPath = folderPath;
            foreach (var s in page.slots)
            {
                if (s == null) continue;
                if (s.kind == MSSlotKind.Asset) s.kind = MSSlotKind.VrcFuryAsset;
                if (s.vfComponent == null) { s.vfComponent = vfComp; s.vfOrder = order; }
                s.vfReadOnlySchema = true;
                string childPath = CombinePath(folderPath, s.name);
                if (string.IsNullOrEmpty(s.vfSourcePath)) s.vfSourcePath = childPath;
                if (string.IsNullOrEmpty(s.vfCurrentPath)) s.vfCurrentPath = childPath;
                if (s.submenu != null) TagSubtreeAsVrcFury(model, s.submenu, vfComp, childPath, order);
            }
        }

        static void AddToggle(MSModel model, Component comp, object feat, bool legacy, int order)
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
            MSPage targetPage = EnsureFolderPath(model, parentSegs, comp, order);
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
                vfOrder = order,
            });
        }

        /// <summary>The SPS menu as VRCFury builds it: the folder only appears with something in it. Returns the folder's path.</summary>
        static string AddSpsMenus(MSModel model, Component spsOptComp, object spsOptFeat)
        {
            string basePath = spsOptFeat != null ? GetString(s_spsMenuPath, spsOptFeat) : "";
            var segs = SplitPath(basePath);
            if (segs.Count == 0) segs.Add("SPS");
            string normalizedSpsPath = JoinPath(segs);

            var sockets = ActiveComponents(model, s_hapticSocketType);
            // Without the component VRCFury uses the options' defaults, which differ between its versions.
            object options = spsOptFeat;
            if (options == null && s_spsOptionsType != null)
            {
                try { options = Activator.CreateInstance(s_spsOptionsType, true); }
                catch (Exception) { }
            }
            bool auto = GetBool(s_spsAutoModeAvailable, options, true)
                && sockets.Any(s => GetBool(s_socketAddMenuItem, s, true) && GetBool(s_socketEnableAuto, s, true));
            bool tipLight = GetBool(s_spsLegacySocketCompatibility, options) && GetBool(s_spsAddDpsTipLight, options);
            bool legacyMode = sockets.Count > 0
                ? tipLight || GetBool(s_spsLegacyModeAvailable, options)
                : tipLight && ActiveComponents(model, s_hapticPlugType).Count > 0;
            if (!auto && !legacyMode && !sockets.Any(s => GetBool(s_socketAddMenuItem, s, true))) return normalizedSpsPath;

            var spsTex = spsOptFeat != null && s_spsMenuIcon != null ? ReadGuid<Texture2D>(s_spsMenuIcon.GetValue(spsOptFeat)) : null;
            string spsFolderName = segs[segs.Count - 1];
            MSPage parentPage = EnsureFolderPath(model, segs.GetRange(0, segs.Count - 1), spsOptComp, OrderSps);
            if (parentPage == null) return normalizedSpsPath;

            // A folder of that name the avatar already has takes the SPS controls.
            var spsSlot = FindMatchingSlots(parentPage, spsFolderName, true).FirstOrDefault();
            if (spsSlot == null)
            {
                spsSlot = new MSSlot
                {
                    kind = MSSlotKind.VrcFurySps,
                    name = spsFolderName,
                    type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    vfComponent = spsOptComp,
                    vfSpsOptions = spsOptComp,
                    vfSourcePath = normalizedSpsPath,
                    vfCurrentPath = normalizedSpsPath,
                    vfOrder = OrderSps,
                };
                parentPage.slots.Add(spsSlot);
            }
            if (spsTex != null) spsSlot.icon = spsTex;
            var spsPage = SubmenuOf(model, spsSlot, parentPage, normalizedSpsPath);

            void Add(MSPage page, string name, Texture2D icon, Component comp, string itemPath, int order)
            {
                page.slots.Add(new MSSlot
                {
                    kind = MSSlotKind.VrcFurySps,
                    name = name,
                    icon = icon,
                    type = VRCExpressionsMenu.Control.ControlType.Toggle,
                    vfIsSpsChild = true,
                    vfComponent = comp,
                    vfSpsOptions = spsOptComp,
                    vfSourcePath = itemPath,
                    vfCurrentPath = itemPath,
                    vfOrder = order,
                });
            }

            if (auto) Add(spsPage, "Auto", null, spsOptComp, CombinePath(normalizedSpsPath, "Auto"), OrderSps);
            var usedNames = new HashSet<string>();
            foreach (var sock in sockets)
            {
                string baseName = SocketMenuName(sock);
                string sockName = baseName;
                for (int n = 2; !usedNames.Add(sockName); n++) sockName = baseName + "_" + n;
                if (!GetBool(s_socketAddMenuItem, sock, true)) continue;
                var sockIcon = s_socketMenuIcon != null ? ReadGuid<Texture2D>(s_socketMenuIcon.GetValue(sock)) : null;
                // VRCFury reads the name as a path: a '/' in it opens folders.
                var path = new List<string>(segs);
                path.AddRange(SplitPath(sockName));
                if (path.Count == segs.Count) path.Add(sockName);
                var page = path.Count == segs.Count + 1 ? spsPage : EnsureFolderPath(model, path.GetRange(0, path.Count - 1), sock, OrderSps);
                Add(page, path[path.Count - 1], sockIcon, sock, JoinPath(path), OrderSps);
            }
            if (legacyMode) Add(spsPage, "Legacy Mode", null, spsOptComp, CombinePath(normalizedSpsPath, "Legacy Mode"), int.MaxValue);
            return normalizedSpsPath;
        }

        static List<Component> ActiveComponents(MSModel model, Type type)
        {
            var list = new List<Component>();
            if (type == null) return list;
            foreach (var c in model.avatar.GetComponentsInChildren(type, true))
                if (c != null && !IsEditorOnly(c.transform, model.avatar.transform)) list.Add(c);
            return list;
        }

        /// <summary>The name VRCFury gives a socket's control: without one of its own it is a cleaned up object name.</summary>
        static string SocketMenuName(Component socket)
        {
            string name = GetString(s_socketName, socket);
            if (!string.IsNullOrWhiteSpace(name)) return name;
            if (s_socketGetMenuName != null)
            {
                try { name = s_socketGetMenuName.Invoke(null, new object[] { socket }) as string; }
                catch (Exception) { }
            }
            return string.IsNullOrWhiteSpace(name) ? socket.gameObject.name : name;
        }

        /// <summary>The page a folder opens; a folder without one gets an empty page.</summary>
        static MSPage SubmenuOf(MSModel model, MSSlot folder, MSPage parent, string vfPath)
        {
            if (folder.submenu == null)
            {
                folder.submenu = new MSPage
                {
                    key = new object(),
                    parent = parent,
                    title = folder.name,
                    isVrcFuryVirtual = folder.kind == MSSlotKind.VrcFuryVirtualFolder || folder.kind == MSSlotKind.VrcFurySps,
                };
                model.pages[folder.submenu.key] = folder.submenu;
            }
            if (string.IsNullOrEmpty(folder.submenu.vfFolderPath)) folder.submenu.vfFolderPath = vfPath;
            return folder.submenu;
        }

        static MSPage EnsureFolderPath(MSModel model, IList<string> segments, Component ownerComp, int order)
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

                var folder = FindMatchingSlots(cur, seg, true).FirstOrDefault();
                if (folder == null)
                {
                    folder = new MSSlot
                    {
                        kind = MSSlotKind.VrcFuryVirtualFolder,
                        name = seg,
                        type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                        vfComponent = ownerComp,
                        vfSourcePath = curVfPath,
                        vfCurrentPath = curVfPath,
                        vfOrder = order,
                    };
                    cur.slots.Add(folder);
                }
                cur = SubmenuOf(model, folder, cur, curVfPath);
            }
            return cur;
        }

        static readonly Dictionary<string, string> s_normalized = new Dictionary<string, string>();

        static string Normalize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string result;
            if (s_normalized.TryGetValue(name, out result)) return result;
            result = Regex.Replace(name.ToLower(), @"<.*?>", "").Replace("\n", " ").Replace("\\n", " ");
            return s_normalized[name] = Regex.Replace(result, @"\s\s+", " ").Trim();
        }

        /// <summary>
        /// The controls of a page VRCFury means by a name (MenuManager.FindControlsWithName): every exact match, else every
        /// one equal without tags, case and extra spaces, else those with such a part between their tags.
        /// </summary>
        static List<MSSlot> FindMatchingSlots(MSPage page, string unescapedName, bool submenusOnly = false)
        {
            if (page == null) return new List<MSSlot>();
            var candidates = page.slots.FindAll(s => s != null && (!submenusOnly || s.IsSubMenu));
            var found = candidates.FindAll(s => string.Equals(s.name, unescapedName, StringComparison.Ordinal));
            if (found.Count > 0) return found;
            string wanted = Normalize(unescapedName);
            if (wanted.Length == 0) return found;
            found = candidates.FindAll(s => Normalize(s.name) == wanted);
            if (found.Count > 0) return found;
            return candidates.FindAll(s => s.name != null && (s.name.IndexOf('<') >= 0 || s.name.IndexOf('`') >= 0)
                && Regex.Replace(s.name, @"<.*?>", "`").Split('`').Any(part => Normalize(part) == wanted));
        }

        static bool FindSlotsByPath(MSModel model, string vfPath, out MSPage parentPage, out List<MSSlot> slots)
        {
            parentPage = null;
            slots = null;
            var segs = SplitPath(vfPath);
            if (segs.Count == 0 || model == null || model.root == null) return false;

            MSPage cur = model.root;
            for (int i = 0; i < segs.Count - 1; i++)
            {
                var folder = FindMatchingSlots(cur, segs[i], true).FirstOrDefault();
                if (folder == null || folder.submenu == null) return false;
                cur = folder.submenu;
            }
            slots = FindMatchingSlots(cur, segs[segs.Count - 1]);
            parentPage = cur;
            return slots.Count > 0;
        }

        static void ApplyIcons(MSModel model, List<IconRule> rules)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                var r = rules[i];
                if (r.applied) continue;
                MSPage parent;
                List<MSSlot> slots;
                if (FindSlotsByPath(model, r.path, out parent, out slots))
                {
                    foreach (var s in slots) s.icon = r.icon;
                    r.applied = true;
                }
            }
        }

        // A folder stays when a rule takes its last control out, as in the built menu.
        static bool ApplyMoveRule(MSModel model, string fromPath, string toPath)
        {
            MSPage fromParent;
            List<MSSlot> slots;
            if (!FindSlotsByPath(model, fromPath, out fromParent, out slots)) return false;

            var toSegs = SplitPath(toPath);
            if (toSegs.Count == 0)
            {
                fromParent.slots.RemoveAll(slots.Contains);
                return true;
            }

            string newLeaf = toSegs[toSegs.Count - 1];
            string normalizedTo = JoinPath(toSegs);
            if (fromPath == toPath)
            {
                foreach (var slot in slots)
                {
                    slot.name = newLeaf;
                    UpdateSubtreePaths(slot, normalizedTo, fromParent);
                }
                return true;
            }

            fromParent.slots.RemoveAll(slots.Contains);
            MSPage toParent = EnsureFolderPath(model, toSegs.GetRange(0, toSegs.Count - 1), slots[0].vfComponent, OrderMenuChanges);
            if (toParent == null) return false;
            foreach (var slot in slots) slot.name = newLeaf;
            MergeSlots(slots, toParent, JoinPath(toSegs.GetRange(0, toSegs.Count - 1)), true, new HashSet<(MSPage, MSPage)>());
            return true;
        }

        /// <summary>Puts controls on a page the way a move rule does: a submenu joins the folder of its name there.</summary>
        static void MergeSlots(List<MSSlot> from, MSPage to, string toPath, bool allIntoFirst, HashSet<(MSPage, MSPage)> done)
        {
            var sameName = new Dictionary<string, int>();
            foreach (var slot in from.ToArray())
            {
                string path = CombinePath(toPath, slot.name);
                MSSlot folder = null;
                if (slot.IsSubMenu && slot.submenu != null)
                {
                    int nth = 0;
                    if (!allIntoFirst) sameName.TryGetValue(slot.name, out nth);
                    sameName[slot.name] = nth + 1;
                    folder = FindMatchingSlots(to, slot.name, true).ElementAtOrDefault(nth);
                }
                if (folder == null)
                {
                    UpdateSubtreePaths(slot, path, to);
                    to.slots.Add(slot);
                }
                else if (folder.submenu == null)
                {
                    folder.submenu = slot.submenu;
                    UpdateSubtreePaths(folder, path, to);
                }
                else if (folder.submenu != slot.submenu && done.Add((slot.submenu, folder.submenu)))
                {
                    MergeSlots(slot.submenu.slots, folder.submenu, path, false, done);
                }
            }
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
                if (c == null) continue;
                UpdateSubtreePaths(c, CombinePath(newPath, c.name), slot.submenu, visited);
            }
        }

        static void ApplyReorderRule(MSModel model, string path, int position)
        {
            MSPage parent;
            List<MSSlot> slots;
            if (!FindSlotsByPath(model, path, out parent, out slots)) return;
            parent.slots.RemoveAll(slots.Contains);
            if (position < 0) position += parent.slots.Count;
            parent.slots.InsertRange(Mathf.Clamp(position, 0, parent.slots.Count), slots);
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
            List<MSSlot> dummyS;
            return FindSlotsByPath(model, vfPath, out dummyP, out dummyS);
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
                    DeleteToggles(new[] { slot }, avatar);
                    return true;
                }
                return UpsertMoveMenuItem(avatar, slot.vfSourcePath, slot.vfCurrentPath, "");
            }

            if (slot.kind == MSSlotKind.VrcFuryVirtualFolder && slot.submenu != null)
            {
                var leaves = new List<MSSlot>();
                CollectAllLeafSlots(slot.submenu, leaves);
                // VRCFury would leave the folder in the menu when only its controls are taken out.
                if (!leaves.TrueForAll(l => l.kind == MSSlotKind.VrcFuryToggle && CanDirectDestroyComponent(l.vfComponent)) || leaves.Count == 0)
                    return UpsertMoveMenuItem(avatar, slot.vfSourcePath, slot.vfCurrentPath, "");
                DeleteToggles(leaves, avatar);
                return true;
            }

            if (slot.kind == MSSlotKind.VrcFuryAsset || slot.kind == MSSlotKind.VrcFurySps)
            {
                return UpsertMoveMenuItem(avatar, slot.vfSourcePath, slot.vfCurrentPath, "");
            }

            return false;
        }

        /// <summary>Takes the toggles out, and the rules of the avatar that no other control needs.</summary>
        static void DeleteToggles(IList<MSSlot> toggles, VRCAvatarDescriptor avatar)
        {
            foreach (var slot in toggles)
                if (slot.vfComponent != null) Undo.DestroyObjectImmediate(slot.vfComponent);
            HashSet<string> used = null;
            foreach (var slot in toggles) RemoveAvatarRootRulesForPath(avatar, slot.vfSourcePath, slot.vfCurrentPath, ref used);
        }

        /// <summary>The paths of every control in the menu: where it ends up, and with firstPaths also where rules find it first.</summary>
        static HashSet<string> MenuPaths(VRCAvatarDescriptor avatar, bool firstPaths = true)
        {
            var paths = new HashSet<string>();
            foreach (var page in new MSModel(avatar).pages.Values)
                foreach (var s in page.slots)
                {
                    if (firstPaths) paths.Add(s.vfSourcePath ?? "");
                    paths.Add(!string.IsNullOrEmpty(s.vfCurrentPath) ? s.vfCurrentPath : CombinePath(MSModel.BuildFolderPathForPage(page), s.name));
                }
            paths.Remove("");
            return paths;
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

        // ---- VRCFury's controls inside MA folders. Only their path puts them there, so they have to follow the folder. ----

        sealed class FolderContents
        {
            public MSPage page;
            public object folder;
            public string path;
            /// <summary>The controls, each with the path of its VRCFury folder below this one.</summary>
            public readonly List<(MSSlot slot, string folder)> controls = new List<(MSSlot, string)>();
        }

        /// <summary>What a page shows, in a form that survives a change of the menu (null = nothing in the scene).</summary>
        static object FolderOf(MSPage page)
        {
            if (page.owner != null) return page.owner;
            if (page.childRoot != null) return page.childRoot;
            if (page.liFolder != null) return page.liFolder;
            return page.asset != null ? page.asset : null;
        }

        /// <summary>The VRCFury controls of this page and of every folder below it that is not VRCFury's own; outer folders first.</summary>
        static List<FolderContents> CollectContents(MSPage page, List<FolderContents> found = null, HashSet<MSPage> visited = null)
        {
            if (found == null) found = new List<FolderContents>();
            if (visited == null) visited = new HashSet<MSPage>();
            if (page == null || !visited.Add(page)) return found;
            var contents = new FolderContents { page = page, folder = FolderOf(page), path = MSModel.BuildFolderPathForPage(page) };
            void Add(MSPage p, string folder)
            {
                foreach (var s in p.slots)
                {
                    if (s.kind == MSSlotKind.VrcFuryVirtualFolder && s.submenu != null)
                    {
                        if (visited.Add(s.submenu)) Add(s.submenu, CombinePath(folder, s.name));
                    }
                    else if (s.IsVrcFury) contents.controls.Add((s, folder));
                }
            }
            Add(page, "");
            if (contents.controls.Count > 0) found.Add(contents);
            foreach (var s in page.slots) if (!s.IsVrcFury) CollectContents(s.submenu, found, visited);
            return found;
        }

        /// <summary>The path of every folder VRCFury can find now; one that is in the menu twice or has no name is left out.</summary>
        static Dictionary<object, string> FolderPaths(MSModel model)
        {
            var paths = new Dictionary<object, string>();
            foreach (var page in model.pages.Values)
            {
                object folder = page.IsRoot ? null : FolderOf(page);
                if (folder == null) continue;
                bool named = !string.IsNullOrEmpty(page.vfFolderPath) || MSModel.PathTo(page).Skip(1).All(p => MSEdit.PlainName(p.title).Length > 0);
                paths[folder] = named && !paths.ContainsKey(folder) ? MSModel.BuildFolderPathForPage(page) : null;
            }
            return paths;
        }

        /// <summary>The same as MA builds the folders, before a move rule of VRCFury takes one elsewhere.</summary>
        static Dictionary<object, string> BuiltFolderPaths(VRCAvatarDescriptor avatar)
        {
            s_withoutMoves = true;
            try { return FolderPaths(new MSModel(avatar)); }
            finally { s_withoutMoves = false; }
        }

        static bool s_keeping, s_withoutMoves;
        // While the controls of several folders move one after the other, a rule still finds the ones that go last at the old
        // path. So the path changes are collected, and the rules follow when everything is in place.
        static bool s_rulesLater;
        static readonly List<(string from, string to)> s_ruleMoves = new List<(string, string)>();

        /// <summary>
        /// Runs a change of the MA menu and takes the VRCFury controls along whose folder has another path after it: it was
        /// renamed or moved, or it went behind "More" or came back from there. One Undo step.
        /// </summary>
        public static void KeepInFolders(VRCAvatarDescriptor avatar, Action change)
        {
            if (s_keeping || avatar == null || !Available
                || avatar.GetComponentInChildren(s_vrcFuryType, true) == null && (s_hapticSocketType == null || avatar.GetComponentInChildren(s_hapticSocketType, true) == null))
            {
                change();
                return;
            }
            var before = CollectContents(new MSModel(avatar).root).FindAll(c => !c.page.IsRoot && c.folder != null);
            // A folder that gets back the name such a rule starts from would be caught by the rule.
            var built = before.Exists(c => HasMoveRuleTo(avatar, c.path)) ? BuiltFolderPaths(avatar) : null;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            s_keeping = true;
            try
            {
                change();
                if (before.Count == 0) return;
                Undo.FlushUndoRecordObjects();
                var now = FolderPaths(new MSModel(avatar));
                var builtNow = built != null ? BuiltFolderPaths(avatar) : null;
                s_rulesLater = true;
                foreach (var c in before)
                {
                    string path;
                    if (!now.TryGetValue(c.folder, out path) || path == null) continue;
                    string was, moved;
                    if (path == c.path && built != null && built.TryGetValue(c.folder, out was) && builtNow.TryGetValue(c.folder, out moved)
                        && moved != null && moved != was) path = moved;
                    if (path != c.path) MoveContents(avatar, c, path);
                }
                RewriteRulePaths(avatar, s_ruleMoves);
            }
            finally
            {
                s_keeping = s_rulesLater = false;
                s_ruleMoves.Clear();
                Undo.CollapseUndoOperations(group);
            }
        }

        /// <summary>The VRCFury controls of a folder whose controls all went to another one. Only inside KeepInFolders.</summary>
        public static void MoveContents(VRCAvatarDescriptor avatar, List<MSPage> from, MSPage to)
        {
            var contents = CollectContents(from[0]).FindAll(c => from.Contains(c.page));
            if (avatar == null || contents.Count == 0) return;
            string path;
            if (!FolderPaths(new MSModel(avatar)).TryGetValue(FolderOf(to), out path) || path == null) return;
            s_rulesLater = true;
            foreach (var c in contents) if (c.path != path) MoveContents(avatar, c, path);
            s_rulesLater = false;
        }

        /// <summary>The VRCFury controls in a folder that is gone, and in the folders below it.</summary>
        public static void DeleteContents(VRCAvatarDescriptor avatar, MSPage page)
        {
            if (avatar == null) return;
            foreach (var c in CollectContents(page)) MoveContents(avatar, c, null);
        }

        /// <summary>How many VRCFury controls DeleteContents can only take out of the menu.</summary>
        public static int CountUndeletable(MSPage page)
        {
            return CollectContents(page).Sum(c => c.controls.Count(x => !CanDeleteToggle(x.slot)));
        }

        static bool CanDeleteToggle(MSSlot slot)
        {
            return slot.kind == MSSlotKind.VrcFuryToggle && CanDirectDestroyComponent(slot.vfComponent);
        }

        /// <param name="path">The folder's new path (null = the controls go).</param>
        static void MoveContents(VRCAvatarDescriptor avatar, FolderContents contents, string path)
        {
            if (path == null) DeleteToggles(contents.controls.Select(x => x.slot).Where(CanDeleteToggle).ToList(), avatar);
            string Target(string folder) => folder.Length == 0 ? path : path.Length == 0 ? folder : path + "/" + folder;
            var rest = new List<(MSSlot slot, string folder)>();
            foreach (var x in contents.controls)
            {
                if (path == null)
                {
                    if (CanDeleteToggle(x.slot)) continue;
                    if (HasMoveRuleTo(avatar, x.slot.vfCurrentPath)) DeleteOrHide(x.slot, avatar);
                    else rest.Add(x);
                }
                else if (HasMoveRuleTo(avatar, x.slot.vfCurrentPath) || (x.slot.kind == MSSlotKind.VrcFurySps && !x.slot.vfIsSpsChild)
                    || (CanEditToggle(x.slot) && x.slot.vfSourcePath == x.slot.vfCurrentPath))
                    MoveSlotOrFolder(x.slot, Target(x.folder), avatar);
                else rest.Add(x);
            }
            if (rest.Count > 0)
            {
                // Prefabs and menu assets keep their paths: VRCFury makes a folder of the old name for them, and that one is
                // moved as a whole, or it would stay in the menu without its controls.
                MSPage parent;
                List<MSSlot> left;
                var model = new MSModel(avatar);
                if (FindSlotsByPath(model, contents.path, out parent, out left))
                {
                    if (HasMoveRuleTo(avatar, contents.path) || left.TrueForAll(s => s.IsVrcFury && s.IsSubMenu))
                    {
                        // The folders above it that hold nothing else go with it.
                        List<string> old = SplitPath(contents.path), next = SplitPath(path);
                        while (parent.isVrcFuryVirtual && parent.slots.Count == left.Count && old.Count > 1
                            && (path == null || next.Count > 1 && next[next.Count - 1] == old[old.Count - 1]))
                        {
                            old.RemoveAt(old.Count - 1);
                            if (path != null) next.RemoveAt(next.Count - 1);
                            if (!FindSlotsByPath(model, JoinPath(old), out parent, out left)) break;
                        }
                        UpsertMoveMenuItem(avatar, JoinPath(old), JoinPath(old), JoinPath(next));
                    }
                    else foreach (var x in rest)
                    {
                        if (path == null) DeleteOrHide(x.slot, avatar);
                        else MoveSlotOrFolder(x.slot, Target(x.folder), avatar);
                    }
                }
            }
            if (path != null) RewriteRulePaths(avatar, contents.path, path);
        }

        static bool HasMoveRuleTo(VRCAvatarDescriptor avatar, string path)
        {
            if (s_contentField == null) return false;
            foreach (var c in avatar.GetComponents(s_vrcFuryType))
            {
                var f = c != null ? s_contentField.GetValue(c) : null;
                if (f != null && f.GetType() == s_moveMenuItemType && GetString(s_moveToPath, f) == path) return true;
            }
            return false;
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
                    // Rules run in component order: the last one of a path decides.
                    if (f != null && f.GetType() == s_setIconType && string.Equals(GetString(s_setIconPath, f), path, StringComparison.Ordinal)) match = c;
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
            if (s_rulesLater) s_ruleMoves.Add((oldPrefix, newPrefix));
            else RewriteRulePaths(avatar, new List<(string from, string to)> { (oldPrefix, newPrefix) });
        }

        /// <summary>Each icon and order rule follows the longest path it is on or below, once.</summary>
        static void RewriteRulePaths(VRCAvatarDescriptor avatar, List<(string from, string to)> moves)
        {
            if (moves.Count == 0) return;
            HashSet<string> used = null;
            foreach (var c in avatar.GetComponents(s_vrcFuryType))
            {
                if (c == null || s_contentField == null) continue;
                var f = s_contentField.GetValue(c);
                if (f == null) continue;
                var ft = f.GetType();
                string propName = ft == s_setIconType || ft == s_reorderMenuItemType ? "path" : null;
                if (propName == null) continue;
                string cur = ft == s_setIconType ? GetString(s_setIconPath, f) : GetString(s_reorderPath, f);
                string oldPrefix = null, newPrefix = null;
                foreach (var m in moves)
                    if ((oldPrefix == null || m.from.Length > oldPrefix.Length) && (cur == m.from || cur.StartsWith(m.from + "/", StringComparison.Ordinal)))
                    {
                        oldPrefix = m.from;
                        newPrefix = m.to;
                    }
                if (oldPrefix == null) continue;
                string next;
                if (cur == oldPrefix) next = newPrefix ?? "";
                else if (string.IsNullOrEmpty(newPrefix)) next = cur.Substring(oldPrefix.Length + 1);
                else next = newPrefix + cur.Substring(oldPrefix.Length);
                // Another control of the same path stays where it is: it keeps the rule, the moved one gets a copy.
                if (used == null) used = MenuPaths(avatar, false);
                Component target = c;
                if (used.Contains(cur))
                {
                    target = Undo.AddComponent(avatar.gameObject, s_vrcFuryType);
                    if (target == null) continue;
                    EditorUtility.CopySerialized(c, target);
                }
                var so = new SerializedObject(target);
                var content = so.FindProperty("content");
                var p = content != null ? content.FindPropertyRelative(propName) : null;
                if (p == null) continue;
                Undo.RecordObject(target, UndoName);
                p.stringValue = next;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(target);
            }
        }

        static void RemoveAvatarRootRulesForPath(VRCAvatarDescriptor avatar, string srcPath, string curPath, ref HashSet<string> used)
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
                string first = "", second = "";
                if (ft == s_moveMenuItemType)
                {
                    string fp = first = GetString(s_moveFromPath, f);
                    string tp = second = GetString(s_moveToPath, f);
                    hit = (hasSrc && fp == srcPath) || (hasCur && tp == curPath);
                }
                else if (ft == s_setIconType)
                {
                    string p = first = GetString(s_setIconPath, f);
                    hit = (hasSrc && p == srcPath) || (hasCur && p == curPath);
                }
                else if (ft == s_reorderMenuItemType)
                {
                    string p = first = GetString(s_reorderPath, f);
                    hit = (hasSrc && p == srcPath) || (hasCur && p == curPath);
                }
                if (!hit) continue;
                if (used == null) used = MenuPaths(avatar);
                if (!used.Contains(first) && !used.Contains(second)) Undo.DestroyObjectImmediate(c);
            }
        }
    }
}
