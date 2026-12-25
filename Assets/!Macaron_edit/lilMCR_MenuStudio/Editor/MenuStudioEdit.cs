using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using nadena.dev.modular_avatar.core.menu;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

[assembly: InternalsVisibleTo("lilMCR.MenuStudio.NDMF")]

namespace lilMCR.MenuStudio
{
    /// <summary>What a new control is.</summary>
    internal enum MSNewKind { SubMenu, Toggle, Spacer, Radial, Puppet, Cycle, Snapshot }

    /// <summary>
    /// Every change Menu Studio makes to the avatar: all of them are ordinary MA objects and components, recorded with
    /// Undo. Nothing is written into menu assets or accessory prefabs.
    /// </summary>
    internal static class MSEdit
    {
        const string UndoName = "lilMCR Menu Studio";
        public const string AssetFolder = "Assets/lilMCR/MenuStudio";

        // ---------------------------------------------------------------------------------------------------------------
        // The avatar's own menu as MA objects.

        /// <summary>An MA "Extract menu" object (installer + menu group directly under the avatar) not yet adopted.</summary>
        public static GameObject FindAdoptable(VRCAvatarDescriptor avatar)
        {
            if (avatar == null) return null;
            foreach (Transform t in avatar.transform)
            {
                var inst = t.GetComponent<ModularAvatarMenuInstaller>();
                if (inst == null || inst.installTargetMenu != null || inst.menuToAppend != null) continue;
                if (t.GetComponent<ModularAvatarMenuGroup>() == null) continue;
                if (t.GetComponent<MacaronMenuStudioRoot>() != null) continue;
                return t.gameObject;
            }
            return null;
        }

        /// <summary>
        /// "Start editing": the avatar's own menu and every menu asset under it become MA objects in one go — submenus at
        /// any depth and the menu assets accessories append through their installers. Menu asset files are not changed.
        /// A submenu that refers back to a menu above it (a loop) stays a link. One Undo step.
        /// </summary>
        public static void ConvertAllToObjects(VRCAvatarDescriptor avatar)
        {
            if (avatar == null) return;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            ExtractOwnMenu(avatar);
            foreach (var inst in avatar.GetComponentsInChildren<ModularAvatarMenuInstaller>(true))
                if (AppendsAsset(inst) && !EditorUtility.IsPersistent(inst) && !IsFaceEmoInstaller(inst)) ConvertInstallerAsset(inst);
            for (int pass = 0; pass < 32; pass++)
            {
                bool any = false;
                foreach (var item in avatar.GetComponentsInChildren<ModularAvatarMenuItem>(true))
                {
                    if (item.Control == null || item.MenuSource != SubmenuSource.MenuAsset || item.Control.subMenu == null) continue;
                    if (item.Control.type != VRCExpressionsMenu.Control.ControlType.SubMenu) continue;
                    if (LoopsBack(item) || IsFaceEmoMenuAsset(item.Control.subMenu)) continue;
                    if (ConvertSubmenuToObjects(item)) any = true;
                }
                if (!any) break;
            }
            Undo.CollapseUndoOperations(group);
        }

        /// <summary>Menu asset links still left under the avatar (something "Start editing" can still convert).</summary>
        public static bool HasMenuAssets(VRCAvatarDescriptor avatar)
        {
            if (avatar == null) return false;
            foreach (var inst in avatar.GetComponentsInChildren<ModularAvatarMenuInstaller>(true))
                if (AppendsAsset(inst) && !EditorUtility.IsPersistent(inst) && !IsFaceEmoInstaller(inst) && !MSVrcFury.IsEditorOnly(inst.transform, avatar.transform)) return true;
            foreach (var item in avatar.GetComponentsInChildren<ModularAvatarMenuItem>(true))
                if (item.Control != null && item.Control.type == VRCExpressionsMenu.Control.ControlType.SubMenu
                    && !MSVrcFury.IsEditorOnly(item.transform, avatar.transform)
                    && item.MenuSource == SubmenuSource.MenuAsset && item.Control.subMenu != null
                    && MSModel.CanRestructure(item.transform, true) && !LoopsBack(item)
                    && !IsFaceEmoMenuAsset(item.Control.subMenu)) return true;
            return false;
        }

        /// <summary>MA ignores the menu asset of an installer whose object has a menu item or group of its own.</summary>
        static bool AppendsAsset(ModularAvatarMenuInstaller inst)
        {
            return inst.menuToAppend != null && inst.GetComponent<MenuSource>() == null;
        }

        /// <summary>
        /// Installers that install into a menu asset that is being replaced by objects: MA would no longer find that menu
        /// and drop their controls. They follow it with an Install Target (into the root menu they need none).
        /// </summary>
        static void KeepInstallersOf(VRCExpressionsMenu menu, Transform submenu, VRCAvatarDescriptor avatar)
        {
            if (menu == null || avatar == null) return;
            foreach (var inst in avatar.GetComponentsInChildren<ModularAvatarMenuInstaller>(true))
            {
                if (inst.installTargetMenu != menu) continue;
                if (submenu != null)
                {
                    if (submenu.IsChildOf(inst.transform)) continue;
                    if (!HasInstallTarget(inst, avatar) && CreateInstallTarget(submenu, inst) == null) continue;
                }
                Undo.RecordObject(inst, UndoName);
                inst.installTargetMenu = null;
                EditorUtility.SetDirty(inst);
                PrefabUtility.RecordPrefabInstancePropertyModifications(inst);
            }
        }

        static bool HasInstallTarget(ModularAvatarMenuInstaller installer, VRCAvatarDescriptor avatar)
        {
            if (MSModel.InstallTargetType == null) return false;
            foreach (Component t in avatar.GetComponentsInChildren(MSModel.InstallTargetType, true))
                if (MSModel.InstallerOfTarget(t) == installer) return true;
            return false;
        }

        static Transform CreateInstallTarget(Transform parent, ModularAvatarMenuInstaller installer)
        {
            var go = new GameObject(PlainName(installer.gameObject.name));
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            Undo.SetTransformParent(go.transform, parent, UndoName);
            ResetLocal(go.transform);
            var target = Undo.AddComponent(go, MSModel.InstallTargetType);
            if (target == null) { Undo.DestroyObjectImmediate(go); return null; }
            MSModel.SetInstallerOfTarget(target, installer);
            return go.transform;
        }

        /// <summary>True when a VRCExpressionsMenu asset belongs to FaceEmo and must stay dynamic.</summary>
        internal static bool IsFaceEmoMenuAsset(VRCExpressionsMenu menu)
        {
            if (menu == null) return false;
            string menuPath = AssetDatabase.GetAssetPath(menu);
            if (!string.IsNullOrEmpty(menuPath) && (
                menuPath.IndexOf("/FaceEmo/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                menuPath.IndexOf("/jp.suzuryg.face-emo/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                string.Equals(System.IO.Path.GetFileName(menuPath), "FaceEmo_ExMenu.asset", StringComparison.OrdinalIgnoreCase)))
                return true;
            if (!string.IsNullOrEmpty(menu.name) && (
                string.Equals(menu.name, "FaceEmo_ExMenu", StringComparison.OrdinalIgnoreCase) ||
                menu.name.StartsWith("FaceEmo_", StringComparison.OrdinalIgnoreCase)))
                return true;
            return false;
        }

        /// <summary>
        /// Installers generated by FaceEmo stay as dynamic asset installers so "Start editing" does not sever
        /// FaceEmo_ExMenu or add prefab overrides onto FaceEmoPrefab.
        /// </summary>
        internal static bool IsFaceEmoInstaller(ModularAvatarMenuInstaller inst)
        {
            if (inst == null) return false;
            var avatar = inst.GetComponentInParent<VRCAvatarDescriptor>(true);
            Transform stop = avatar != null ? avatar.transform : null;
            Transform prefabRoot = PrefabUtility.GetNearestPrefabInstanceRoot(inst.gameObject) != null
                ? PrefabUtility.GetNearestPrefabInstanceRoot(inst.gameObject).transform : null;
            for (Transform t = inst.transform; t != null; t = t.parent)
            {
                if (t == stop) break;
                foreach (var c in t.GetComponents<Component>())
                {
                    if (c == null) continue;
                    string fn = c.GetType().FullName;
                    if (!string.IsNullOrEmpty(fn) && fn.StartsWith("Suzuryg.FaceEmo.", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                if (prefabRoot == null || t == prefabRoot) break;
            }
            if (IsFaceEmoMenuAsset(inst.menuToAppend)) return true;
            string prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(inst.gameObject);
            if (!string.IsNullOrEmpty(prefabPath) && (
                prefabPath.IndexOf("/FaceEmo/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                string.Equals(System.IO.Path.GetFileName(prefabPath), "FaceEmoPrefab.prefab", StringComparison.OrdinalIgnoreCase)))
                return true;
            return false;
        }

        // A submenu asset equal to one an ancestor item was converted from: converting it again would never end.
        static bool LoopsBack(ModularAvatarMenuItem item)
        {
            var asset = item.Control.subMenu;
            for (var t = item.transform.parent; t != null; t = t.parent)
            {
                var up = t.GetComponent<ModularAvatarMenuItem>();
                if (up != null && up.Control != null && up.Control.subMenu == asset) return true;
                var src = t.GetComponent<MacaronMenuSourceAsset>();
                if (src != null && src.asset == (ScriptableObject)asset) return true;
            }
            return false;
        }

        public static void Adopt(GameObject menuRoot)
        {
            if (menuRoot == null || menuRoot.GetComponent<MacaronMenuStudioRoot>() != null) return;
            Undo.AddComponent<MacaronMenuStudioRoot>(menuRoot);
        }

        /// <summary>
        /// Moves the avatar's own menu asset into MA objects (like MA's "Extract menu"): an "Avatar Menu" object with an
        /// installer, a menu group and one menu item per control; the descriptor then points at an empty placeholder
        /// menu. Submenus stay as assets until converted. The original menu asset is not changed.
        /// </summary>
        public static GameObject ExtractOwnMenu(VRCAvatarDescriptor avatar)
        {
            if (avatar == null) return null;
            var existing = MSModel.FindAvatarMenuRoot(avatar);
            if (existing != null) return existing;
            var adopt = FindAdoptable(avatar);
            if (adopt != null && (avatar.expressionsMenu == null || avatar.expressionsMenu.controls == null || avatar.expressionsMenu.controls.Count == 0))
            {
                Adopt(adopt);
                return adopt;
            }

            var root = new GameObject("Avatar Menu");
            Undo.RegisterCreatedObjectUndo(root, UndoName);
            Undo.SetTransformParent(root.transform, avatar.transform, UndoName);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;
            Undo.AddComponent<ModularAvatarMenuInstaller>(root);
            Undo.AddComponent<ModularAvatarMenuGroup>(root);
            Undo.AddComponent<MacaronMenuStudioRoot>(root);

            var menu = avatar.expressionsMenu;
            if (menu != null && menu.controls != null && menu.controls.Count > 0)
            {
                foreach (var c in menu.controls) CreateItemFromControl(root.transform, c);
                KeepInstallersOf(menu, null, avatar);
                Undo.RecordObject(avatar, UndoName);
                avatar.expressionsMenu = PlaceholderMenu(avatar);
                EditorUtility.SetDirty(avatar);
                PrefabUtility.RecordPrefabInstancePropertyModifications(avatar);
            }
            return root;
        }

        static VRCExpressionsMenu PlaceholderMenu(VRCAvatarDescriptor avatar)
        {
            MacaronCore.EnsureFolder(AssetFolder);
            string path = AssetFolder + "/" + MacaronCore.SafeFileName(avatar.name) + "_EmptyMenu.asset";
            var existing = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(path);
            if (existing != null && (existing.controls == null || existing.controls.Count == 0)) return existing;
            path = AssetDatabase.GenerateUniqueAssetPath(path);
            var asset = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            return asset;
        }

        static ModularAvatarMenuItem CreateItemFromControl(Transform parent, VRCExpressionsMenu.Control c)
        {
            var go = new GameObject(string.IsNullOrEmpty(c.name) ? " " : PlainName(c.name));
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            Undo.SetTransformParent(go.transform, parent, UndoName);
            ResetLocal(go.transform);
            var item = Undo.AddComponent<ModularAvatarMenuItem>(go);
            item.Control = CloneControl(c);
            item.label = c.name != PlainName(c.name) ? c.name : "";
            item.isSynced = true;
            item.isSaved = true;
            item.automaticValue = false;   // keep the asset's exact parameter values
            item.MenuSource = c.type == VRCExpressionsMenu.Control.ControlType.SubMenu ? SubmenuSource.MenuAsset : SubmenuSource.Children;
            EditorUtility.SetDirty(item);
            return item;
        }

        static VRCExpressionsMenu.Control CloneControl(VRCExpressionsMenu.Control c)
        {
            var type = (int)c.type != 0 ? c.type : VRCExpressionsMenu.Control.ControlType.Button;
            var subs = c.subParameters ?? new VRCExpressionsMenu.Control.Parameter[0];
            var labels = c.labels ?? new VRCExpressionsMenu.Control.Label[0];
            return new VRCExpressionsMenu.Control
            {
                type = type,
                name = c.name,
                icon = c.icon,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = c.parameter != null ? c.parameter.name : "" },
                subMenu = c.subMenu,
                subParameters = subs.Select(p => new VRCExpressionsMenu.Control.Parameter { name = p != null ? p.name : "" }).ToArray(),
                labels = labels.ToArray(),
                style = c.style,
                value = c.value,
            };
        }

        /// <summary>A submenu that comes from an asset becomes MA objects (one menu item per control).</summary>
        public static bool ConvertSubmenuToObjects(ModularAvatarMenuItem item)
        {
            if (item == null || item.Control == null || item.MenuSource != SubmenuSource.MenuAsset) return false;
            if (IsFaceEmoMenuAsset(item.Control.subMenu)) return false;
            if (!MSModel.CanRestructure(item.transform, true)) return false;
            var menu = item.Control.subMenu;
            Undo.RecordObject(item, UndoName);
            if (menu != null && menu.controls != null)
                foreach (var c in menu.controls) CreateItemFromControl(item.transform, c);
            KeepInstallersOf(menu, item.transform, item.GetComponentInParent<VRCAvatarDescriptor>(true));
            item.MenuSource = SubmenuSource.Children;
            item.Control.subMenu = null;
            if (menu != null)
            {
                var src = item.GetComponent<MacaronMenuSourceAsset>() ?? Undo.AddComponent<MacaronMenuSourceAsset>(item.gameObject);
                src.asset = menu;
            }
            EditorUtility.SetDirty(item);
            return true;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Moving.

        /// <summary>
        /// Where a control stands among the others of a page once it is dropped in front of the slot at the index.
        /// </summary>
        /// <param name="shownPage">The part of a long page (as the wheel shows it) it has to be on, -1 = any.</param>
        /// <param name="moves">The slots that move along; they leave their places first.</param>
        /// <param name="stay">The others, in their order.</param>
        /// <param name="first">The first place on the shown part.</param>
        static int PlaceOnPage(MSSlot slot, MSPage page, int index, int shownPage, Predicate<MSSlot> moves, out List<MSSlot> stay, out int first)
        {
            stay = page.slots.FindAll(s => !moves(s));
            int at = page.slots.Take(index).Count(s => !moves(s));
            first = 0;
            if (shownPage < 0) return at;
            int size = MSPage.MaxControls - 1;
            first = shownPage * size;
            bool last = page.slots.Count - first <= MSPage.MaxControls;
            if (!last && page.slots.IndexOf(slot) >= first + size) at = Mathf.Min(at, first + size - (page.slots.Count - stay.Count));
            return Mathf.Max(at, first);
        }

        /// <summary>
        /// Where in the hierarchy a control has to be to get a place on a page: the one rule for everything that is moved to
        /// or made on an object based page. Modular Avatar fills the pages of a long menu one after the other from the
        /// children of one object, so a control that leaves a page pulls the next ones over. VRCFury's controls have no
        /// place in that row, and all controls of one accessory go together.
        /// </summary>
        /// <param name="slot">The control that moves (null = a new one).</param>
        static bool FindPlace(MSSlot slot, MSPage page, int index, int shownPage, out Transform parent, out int sibling)
        {
            parent = page != null && page.childRoot != null ? page.childRoot.transform : null;
            sibling = parent != null ? parent.childCount : 0;
            if (parent == null) return false;

            var row = new List<MSSlot>();
            int start = 0, end = 0;
            foreach (var p in PagesOfOneMenu(page))
            {
                if (p == page) start = row.Count;
                row.AddRange(p.builtSlots ?? p.slots.FindAll(s => !s.IsVrcFury && s.kind != MSSlotKind.More));
                if (p == page) end = row.Count;
            }
            Predicate<MSSlot> moves = s => MovesWith(slot, s);
            int from = row.IndexOf(slot);
            if (from < 0) from = row.FindIndex(moves);
            if (index == int.MaxValue && from < end) return true;   // the end of the menu
            int count = row.RemoveAll(moves);

            List<MSSlot> stay;
            int first;
            int place = PlaceOnPage(slot, page, index, shownPage, moves, out stay, out first);
            int InRow(int i)
            {
                for (int k = i; k < stay.Count; k++) { int r = row.IndexOf(stay[k]); if (r >= 0) return r; }
                for (int k = stay.Count - 1; k >= 0; k--) { int r = row.IndexOf(stay[k]); if (r >= 0) return r + 1; }
                return Mathf.Min(start, row.Count);
            }
            int at = InRow(place), lowest = Mathf.Max(start, InRow(first));
            if (count > 0)
            {
                if (from >= end) at = Mathf.Min(at, end - count);
                at = Mathf.Clamp(at, start, row.Count);
            }

            // Not between two controls of one accessory: they have one place.
            int before = at;
            while (before > 0 && before < row.Count && HaveOneHandle(row[before - 1], row[before])) before--;
            if (before == at || before >= lowest) at = before;
            else while (at < row.Count && HaveOneHandle(row[at - 1], row[at])) at++;

            for (; at < row.Count; at++)
            {
                var h = row[at].MoveHandle;
                if (h == null) h = row[at].item != null ? row[at].item.transform : null;
                if (h != null && h.parent == parent) { sibling = h.GetSiblingIndex(); break; }
            }
            return true;
        }

        static bool HaveOneHandle(MSSlot a, MSSlot b)
        {
            var h = a.MoveHandle;
            return h != null && h == b.MoveHandle;
        }

        /// <summary>An accessory is moved by its Install Target (or gets one), with every control it brings.</summary>
        static bool MovesWith(MSSlot slot, MSSlot other)
        {
            if (slot == null) return false;
            if (slot == other) return true;
            if (slot.MoveHandle != null) return HaveOneHandle(slot, other);
            return slot.Foreign && !slot.IsLilycal && other.installer == slot.installer && other.installTarget == null && other.MoveHandle == null;
        }

        /// <summary>The pages Modular Avatar splits a menu into where VRCFury adds to it: all show children of one object.</summary>
        static List<MSPage> PagesOfOneMenu(MSPage page)
        {
            var pages = new List<MSPage> { page };
            while (RestOf(pages[0].parent) == pages[0]) pages.Insert(0, pages[0].parent);
            for (var p = RestOf(page); p != null; p = RestOf(p)) pages.Add(p);
            return pages;
        }

        /// <summary>The page behind "More" of a page that was split as Modular Avatar does.</summary>
        static MSPage RestOf(MSPage page)
        {
            if (page != null)
                foreach (var s in page.slots)
                    if (s.kind == MSSlotKind.More && s.submenu != null && s.submenu.childRoot == page.childRoot) return s.submenu;
            return null;
        }

        /// <summary>Creates a lightweight menu-only MA Menu Item proxy for a lilycalInventory component without moving the outfit object.</summary>
        public static ModularAvatarMenuItem CreateProxyMenuItemForLI(Transform parent, int sibling, string name, Texture2D icon, VRCExpressionsMenu.Control.ControlType type)
        {
            if (parent == null) return null;
            string plain = string.IsNullOrEmpty(name) ? "LI Item" : PlainName(name);
            var go = new GameObject(plain);
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            Undo.SetTransformParent(go.transform, parent, UndoName);
            ResetLocal(go.transform);
            Undo.SetSiblingIndex(go.transform, Mathf.Clamp(sibling, 0, parent.childCount - 1), UndoName);

            var item = Undo.AddComponent<ModularAvatarMenuItem>(go);
            Undo.AddComponent<MacaronMenuProxyMarker>(go);
            item.Control = new VRCExpressionsMenu.Control
            {
                name = "",
                icon = icon,
                type = type,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = "" },
                subParameters = type == VRCExpressionsMenu.Control.ControlType.RadialPuppet
                    ? new[] { new VRCExpressionsMenu.Control.Parameter { name = "" } }
                    : new VRCExpressionsMenu.Control.Parameter[0],
                labels = new VRCExpressionsMenu.Control.Label[0],
                value = 1,
            };
            if (!string.IsNullOrEmpty(name) && name != plain) item.label = name;
            item.isSynced = true;
            item.isSaved = true;
            item.automaticValue = false;
            item.MenuSource = SubmenuSource.Children;
            EditorUtility.SetDirty(item);
            return item;
        }

        /// <summary>Moves the menu object of a control to the place FindPlace gave.</summary>
        internal static bool MoveObject(Transform handle, Transform parent, int sibling)
        {
            if (handle == null || parent == null || handle == parent || parent.IsChildOf(handle)) return false;   // into itself
            if (handle.parent == parent && handle.GetSiblingIndex() < sibling) sibling--;
            Undo.RegisterFullObjectHierarchyUndo(parent.gameObject, UndoName);
            if (handle.parent != parent) Undo.SetTransformParent(handle, parent, UndoName);
            handle.SetSiblingIndex(Mathf.Clamp(sibling, 0, parent.childCount - 1));
            Touch(handle);
            return true;
        }

        /// <summary>Can the slot be moved (MA object, Install Target, VRCFury override, or LI proxy)?</summary>
        public static bool CanMove(MSSlot slot)
        {
            if (slot == null || slot.kind == MSSlotKind.More) return false;
            if (slot.IsVrcFury)
                return !string.IsNullOrEmpty(slot.vfSourcePath) || !string.IsNullOrEmpty(slot.vfCurrentPath);
            if (slot.IsLilycal)
            {
                string dummy;
                return MSLilycal.CanMove(slot, out dummy);
            }
            if (slot.MoveHandle != null && MSModel.CanRestructure(slot.MoveHandle)) return true;
            return slot.installer != null && !MSModel.IsAvatarMenuInstaller(slot.installer);
        }

        public static bool CanDropIntoPage(MSSlot slot, MSPage targetPage)
        {
            if (slot == null || targetPage == null) return false;
            if (slot.IsVrcFury) return targetPage.Editable || targetPage.isVrcFuryVirtual || targetPage.IsRoot;
            if (slot.IsLilycal) return targetPage.Editable || targetPage.liFolder != null;
            if (StaysInItsMenu(slot) && (targetPage.childRoot == null || targetPage.childRoot.transform != slot.item.transform.parent)) return false;
            // An accessory placed inside its own menu is a loop: MA would show none of it.
            if (slot.Foreign && targetPage.childRoot != null && targetPage.childRoot.transform.IsChildOf(slot.installer.transform)
                && (slot.installTarget != null || slot.MoveHandle == null)) return false;
            return targetPage.Editable;
        }

        static readonly HashSet<string> s_toolNames = new HashSet<string>
        {
            MacaronContainer.DepthSourceName, MacaronContainer.PcssLightName, MacaronContainer.LightAdjusterName, MacaronContainer.WorldShadowName,
            MacaronContainer.ParamCompressorName, MacaronContainer.ColorChangerName, MacaronContainer.SheerHairName, MacaronContainer.IndentName,
            MacaronContainer.LegacyIndentName, MacaronContainer.BodyStudioName, MacaronContainer.MasterSwitchName, MacaronContainer.LegacyDepthSourceName,
            MacaronContainer.LegacyLightAdjusterName, MacaronContainer.LegacyWorldShadowName, MacaronContainer.LegacyParamCompressorName,
            MacaronContainer.LegacyColorChangerName, MacaronContainer.LegacySheerHairName,
        };

        /// <summary>
        /// The lilMCR object or one of its tools (also where older versions put them): their clips and their own windows
        /// find these objects by name and place.
        /// </summary>
        internal static bool IsToolObject(Transform t)
        {
            var parent = t != null ? t.parent : null;
            if (parent == null) return false;
            if (parent.GetComponent<VRCAvatarDescriptor>() != null) return t.name == MacaronContainer.RootName || s_toolNames.Contains(t.name);
            return parent.name == MacaronContainer.RootName && IsToolObject(parent) && s_toolNames.Contains(t.name);
        }

        /// <summary>A tool of lilMCR that would be moved as an object: it can change its place in its menu, not the menu.</summary>
        internal static bool StaysInItsMenu(MSSlot slot)
        {
            return slot != null && slot.item != null && slot.MoveHandle == slot.item.transform && IsToolObject(slot.item.transform);
        }

        static VRCAvatarDescriptor ResolveAvatar(MSSlot slot, MSPage page)
        {
            if (page != null && page.childRoot != null)
            {
                var d = page.childRoot.GetComponentInParent<VRCAvatarDescriptor>(true);
                if (d != null) return d;
            }
            if (page != null && page.liFolder != null)
            {
                var d = page.liFolder.GetComponentInParent<VRCAvatarDescriptor>(true);
                if (d != null) return d;
            }
            if (slot != null && slot.vfComponent != null)
            {
                var d = slot.vfComponent.GetComponentInParent<VRCAvatarDescriptor>(true);
                if (d != null) return d;
            }
            if (slot != null && slot.liComponent != null)
            {
                var d = slot.liComponent.GetComponentInParent<VRCAvatarDescriptor>(true);
                if (d != null) return d;
            }
            return slot != null && slot.item != null ? slot.item.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
        }

        /// <summary>
        /// Moves a slot to a position of a page. Own menu items move as objects; accessories get an Install Target;
        /// VRCFury items update their Toggle path or Root Move/Reorder rules; lilycalInventory uses an LI folder or MA proxy.
        /// </summary>
        public static bool Move(MSSlot slot, MSPage page, int index, VRCAvatarDescriptor avatar = null)
        {
            return MoveOnWheel(slot, page, index, -1, avatar);
        }

        /// <param name="shownPage">Which part of a long page, as the wheel shows it, the slot has to end up on (-1 = any).</param>
        public static bool MoveOnWheel(MSSlot slot, MSPage page, int index, int shownPage, VRCAvatarDescriptor avatar)
        {
            if (!CanMove(slot) || page == null || !CanDropIntoPage(slot, page)) return false;

            if (slot.IsVrcFury)
            {
                var av = avatar != null ? avatar : ResolveAvatar(slot, page);
                if (av == null) return false;
                string targetFolderPath = MSModel.BuildFolderPathForPage(page);
                string curFolderPath = ParentFolderPath(slot.vfCurrentPath);
                bool sameFolder = string.Equals(targetFolderPath, curFolderPath, StringComparison.Ordinal);

                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(UndoName);

                bool ok = true;
                string finalPath = slot.vfCurrentPath;
                if (!sameFolder)
                {
                    ok = MSVrcFury.MoveSlotOrFolder(slot, targetFolderPath, av);
                    finalPath = MSVrcFury.CombinePath(targetFolderPath, slot.name);
                }
                if (ok && index != int.MaxValue && !string.IsNullOrEmpty(finalPath))
                {
                    // VRCFury takes every control of the name out before it inserts them again.
                    List<MSSlot> stay;
                    int first;
                    int place = PlaceOnPage(slot, page, index, shownPage, s => s.name == slot.name, out stay, out first);
                    MSVrcFury.UpsertReorderMenuItem(av, finalPath, place);
                }
                Undo.CollapseUndoOperations(group);
                return ok;
            }

            bool moved = false;
            MSVrcFury.KeepInFolders(avatar != null ? avatar : ResolveAvatar(slot, page), () => moved = MoveObjectSlot(slot, page, index, shownPage));
            return moved;
        }

        static bool MoveObjectSlot(MSSlot slot, MSPage page, int index, int shownPage)
        {
            Transform parent;
            int sibling;
            bool placed = FindPlace(slot, page, index, shownPage, out parent, out sibling);
            if (slot.IsLilycal) return MSLilycal.MoveToPage(slot, page, parent, sibling);
            if (!placed || !page.Editable) return false;

            Transform handle = slot.MoveHandle;
            // Accessory without a movable object of its own: create the install target here.
            if (handle == null || !MSModel.CanRestructure(handle)) handle = CreateInstallTarget(parent, slot.installer);
            return MoveObject(handle, parent, sibling);
        }

        static string ParentFolderPath(string vfPath)
        {
            var segs = MSVrcFury.SplitPath(vfPath);
            if (segs.Count <= 1) return "";
            return MSVrcFury.JoinPath(segs.GetRange(0, segs.Count - 1));
        }

        /// <summary>Puts two slots into a new folder at the position of the second one.</summary>
        public static ModularAvatarMenuItem Group(MSSlot dragged, MSSlot target, MSPage page, int targetIndex, string folderName, VRCAvatarDescriptor avatar = null)
        {
            if (!CanMove(dragged) || !CanMove(target) || page == null || !page.Editable) return null;
            if (!CanDropIntoPage(dragged, page) || !CanDropIntoPage(target, page)) return null;
            if (StaysInItsMenu(dragged) || StaysInItsMenu(target)) return null;
            var av = avatar != null ? avatar : ResolveAvatar(dragged, page);
            ModularAvatarMenuItem folder = null;
            MSVrcFury.KeepInFolders(av, () =>
            {
                folder = CreateItem(page, targetIndex, MSNewKind.SubMenu, folderName);
                if (folder == null) return;
                var sub = new MSPage { childRoot = folder.gameObject, parent = page, title = folder.name };
                var both = new[] { target, dragged };
                foreach (var s in both) if (!s.IsVrcFury) Move(s, sub, int.MaxValue, av);
                if (!both.Any(s => s.IsVrcFury)) return;
                // Only the path puts them into the folder, and on a long page that can lead through "More".
                sub = new MSModel(av).pages.Values.FirstOrDefault(p => p.owner == folder) ?? sub;
                foreach (var s in both) if (s.IsVrcFury) Move(s, sub, int.MaxValue, av);
            });
            return folder;
        }

        public static bool CanMergeSubmenus(MSSlot dragged, MSSlot target)
        {
            if (dragged == null || target == null || dragged.submenu == null || target.submenu == null) return false;
            if (!dragged.Editable || dragged.submenu.childRoot == null || !target.submenu.Editable) return false;
            return !IsToolObject(dragged.item.transform) && !IsToolObject(dragged.submenu.childRoot.transform);
        }

        /// <summary>Submenu onto submenu: every control of the dragged one joins the target, and the dragged folder goes.</summary>
        public static bool MergeSubmenus(MSSlot dragged, MSSlot target)
        {
            if (!CanMergeSubmenus(dragged, target)) return false;
            var from = dragged.submenu.childRoot.transform;
            var to = target.submenu.childRoot.transform;
            if (from == to || to.IsChildOf(from)) return false;
            var avatar = to.GetComponentInParent<VRCAvatarDescriptor>(true);
            MSVrcFury.KeepInFolders(avatar, () =>
            {
                Undo.RegisterFullObjectHierarchyUndo(to.gameObject, UndoName);
                var children = new List<Transform>();
                foreach (Transform c in from) children.Add(c);
                foreach (var c in children)
                {
                    if (!MSModel.CanRestructure(c)) continue;
                    Undo.SetTransformParent(c, to, UndoName);
                    c.SetAsLastSibling();
                }
                if (from.childCount != 0) return;
                if (from == dragged.item.transform) Undo.DestroyObjectImmediate(dragged.item.gameObject);
                MSVrcFury.MoveContents(avatar, PagesOfOneMenu(dragged.submenu), target.submenu);
            });
            return true;
        }

        /// <summary>Submenu onto submenu: the dragged one goes inside the target as one control.</summary>
        public static bool Nest(MSSlot dragged, MSSlot target, VRCAvatarDescriptor avatar = null)
        {
            if (dragged == null || target == null || target.submenu == null) return false;
            return Move(dragged, target.submenu, int.MaxValue, avatar);
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Creating.

        /// <summary>Creates a new MA Menu Item of this kind at a position of an object-based page.</summary>
        public static ModularAvatarMenuItem CreateItem(MSPage page, int index, MSNewKind kind, string name)
        {
            if (page == null || !page.Editable) return null;
            ModularAvatarMenuItem item = null;
            MSVrcFury.KeepInFolders(ResolveAvatar(null, page), () => item = MakeItem(page, index, kind, name));
            return item;
        }

        /// <summary>VRCFury finds a folder by its name alone: with a second one of that name its controls go to the first.</summary>
        static string FreeFolderName(MSPage page, string name)
        {
            string plain = PlainName(name), free = name;
            if (plain.Length == 0) return name;
            var used = new HashSet<string>(PagesOfOneMenu(page).SelectMany(p => p.slots).Select(s => PlainName(s.name)));
            for (int i = 2; used.Contains(PlainName(free)); i++) free = name + " " + i;
            return free;
        }

        static ModularAvatarMenuItem MakeItem(MSPage page, int index, MSNewKind kind, string name)
        {
            Transform parent;
            int sibling;
            if (!FindPlace(null, page, index, -1, out parent, out sibling)) return null;
            if (kind == MSNewKind.SubMenu) name = FreeFolderName(page, name);
            var go = new GameObject(string.IsNullOrEmpty(name) ? " " : name);
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            Undo.SetTransformParent(go.transform, parent, UndoName);
            ResetLocal(go.transform);
            Undo.SetSiblingIndex(go.transform, Mathf.Clamp(sibling, 0, parent.childCount - 1), UndoName);
            var item = Undo.AddComponent<ModularAvatarMenuItem>(go);
            item.Control = new VRCExpressionsMenu.Control
            {
                name = "",
                parameter = new VRCExpressionsMenu.Control.Parameter { name = "" },
                subParameters = new VRCExpressionsMenu.Control.Parameter[0],
                labels = new VRCExpressionsMenu.Control.Label[0],
                value = 1,
            };
            item.isSynced = true;
            item.isSaved = true;
            item.isDefault = false;
            item.automaticValue = true;
            item.MenuSource = SubmenuSource.Children;
            string baseName = MacaronCore.SafeFileName(name);
            if (string.IsNullOrEmpty(baseName)) baseName = "Item";
            string param = UniqueParameter(page, "MS/" + baseName);
            switch (kind)
            {
                case MSNewKind.SubMenu:
                    item.Control.type = VRCExpressionsMenu.Control.ControlType.SubMenu;
                    item.Control.icon = MSIcons.ByKey("Folder");   // a new folder looks like one
                    break;
                case MSNewKind.Toggle:
                    item.Control.type = VRCExpressionsMenu.Control.ControlType.Toggle;   // empty parameter: MA picks one
                    break;
                case MSNewKind.Spacer:
                    item.Control.type = VRCExpressionsMenu.Control.ControlType.Button;
                    go.name = " ";
                    break;
                case MSNewKind.Radial:
                {
                    item.Control.type = VRCExpressionsMenu.Control.ControlType.RadialPuppet;
                    item.Control.subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = param } };
                    var radial = Undo.AddComponent<MacaronMenuRadial>(go);
                    radial.parameter = param;
                    break;
                }
                case MSNewKind.Puppet:
                {
                    item.Control.type = VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet;
                    item.Control.subParameters = new[]
                    {
                        new VRCExpressionsMenu.Control.Parameter { name = param + "_X" },
                        new VRCExpressionsMenu.Control.Parameter { name = param + "_Y" },
                    };
                    item.Control.labels = new[]
                    {
                        new VRCExpressionsMenu.Control.Label { name = "Up" }, new VRCExpressionsMenu.Control.Label { name = "Right" },
                        new VRCExpressionsMenu.Control.Label { name = "Down" }, new VRCExpressionsMenu.Control.Label { name = "Left" },
                    };
                    var puppet = Undo.AddComponent<MacaronMenuPuppet>(go);
                    puppet.parameterX = param + "_X";
                    puppet.parameterY = param + "_Y";
                    break;
                }
                case MSNewKind.Cycle:
                {
                    var cycle = Undo.AddComponent<MacaronMenuCycle>(go);
                    cycle.parameter = param;
                    item.Control.type = VRCExpressionsMenu.Control.ControlType.Button;
                    item.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = cycle.PressParameter };
                    item.isSynced = false;
                    item.isSaved = false;
                    item.automaticValue = false;
                    break;
                }
                case MSNewKind.Snapshot:
                {
                    var snap = Undo.AddComponent<MacaronMenuSnapshot>(go);
                    snap.pressParameter = param + "_Press";
                    item.Control.type = VRCExpressionsMenu.Control.ControlType.Button;
                    item.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = snap.pressParameter };
                    item.isSynced = false;
                    item.isSaved = false;
                    item.automaticValue = false;
                    break;
                }
            }
            EditorUtility.SetDirty(item);
            return item;
        }

        /// <summary>
        /// Gives an automatic-parameter toggle a fixed, unique name so other controls (Snapshot) can refer to it.
        /// Behaviour is unchanged: MA would have made one parameter for it alone; this is that same parameter, named now.
        /// </summary>
        public static string NameAutomaticParameter(ModularAvatarMenuItem item, GameObject avatarRoot)
        {
            if (item == null || item.Control == null) return "";
            if (item.Control.parameter != null && !string.IsNullOrEmpty(item.Control.parameter.name)) return item.Control.parameter.name;
            string name = UniqueParameterUnder(avatarRoot != null ? avatarRoot.transform : item.transform.root, "MS/" + PlainName(item.gameObject.name));
            Undo.RecordObject(item, "Menu Studio");
            if (item.Control.parameter == null) item.Control.parameter = new VRCExpressionsMenu.Control.Parameter();
            item.Control.parameter.name = name;
            EditorUtility.SetDirty(item);
            return name;
        }

        static string UniqueParameter(MSPage page, string baseName)
        {
            var root = page != null && page.childRoot != null ? page.childRoot.transform.root : null;
            return UniqueParameterUnder(root, baseName);
        }

        static string UniqueParameterUnder(Transform root, string baseName)
        {
            var used = new HashSet<string>();
            if (root != null)
            {
                foreach (var it in root.GetComponentsInChildren<ModularAvatarMenuItem>(true))
                {
                    if (it.Control == null) continue;
                    if (it.Control.parameter != null && !string.IsNullOrEmpty(it.Control.parameter.name)) used.Add(it.Control.parameter.name);
                    if (it.Control.subParameters != null) foreach (var p in it.Control.subParameters) if (p != null && !string.IsNullOrEmpty(p.name)) used.Add(p.name);
                }
                foreach (var r in root.GetComponentsInChildren<MacaronMenuRadial>(true))
                    if (r != null && !string.IsNullOrEmpty(r.parameter)) used.Add(r.parameter);
                foreach (var p in root.GetComponentsInChildren<MacaronMenuPuppet>(true))
                {
                    if (p == null) continue;
                    if (!string.IsNullOrEmpty(p.parameterX)) used.Add(p.parameterX);
                    if (!string.IsNullOrEmpty(p.parameterY)) used.Add(p.parameterY);
                }
                foreach (var cy in root.GetComponentsInChildren<MacaronMenuCycle>(true))
                {
                    if (cy == null || string.IsNullOrEmpty(cy.parameter)) continue;
                    used.Add(cy.parameter);
                    used.Add(cy.PressParameter);
                }
                foreach (var sn in root.GetComponentsInChildren<MacaronMenuSnapshot>(true))
                    if (sn != null && !string.IsNullOrEmpty(sn.pressParameter)) used.Add(sn.pressParameter);
            }
            string name = baseName;
            for (int i = 2; used.Contains(name) || used.Contains(name + "_X") || used.Contains(name + "_Y") || used.Contains(name + "_Next") || used.Contains(name + "_Press"); i++) name = baseName + i;
            return name;
        }

        /// <summary>
        /// Objects that can be driven: scene objects inside the owner's avatar. Anything else (a prefab asset, another
        /// avatar's object) is refused with one short message.
        /// </summary>
        public static List<GameObject> AcceptTargets(IList<UnityEngine.Object> objects, UnityEngine.Object owner)
        {
            var ok = new List<GameObject>();
            var bad = new List<string>();
            var comp = owner as Component;
            var avatar = comp != null ? comp.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            foreach (var o in objects)
            {
                var go = o as GameObject;
                if (go == null) continue;
                if (EditorUtility.IsPersistent(go) || (avatar != null && !go.transform.IsChildOf(avatar.transform))) bad.Add(go.name);
                else ok.Add(go);
            }
            if (bad.Count > 0)
            {
                // Not inside a drag event or a layout pass: a native dialog there breaks IMGUI.
                string msg = MSText.F("「{0}」不在這個模型裡。請從 Hierarchy 拖這個模型底下的物件。", string.Join("、", bad.ToArray()));
                EditorApplication.delayCall += () => EditorUtility.DisplayDialog("lilMCR Menu Studio", msg, MSText.T("確定"));
            }
            return ok;
        }

        /// <summary>What a dropped object most likely should drive: its blend shapes if it has any, else on/off.</summary>
        public static MSDriveKind GuessKind(GameObject go)
        {
            var smr = go != null ? go.GetComponent<SkinnedMeshRenderer>() : null;
            return smr != null && smr.sharedMesh != null && smr.sharedMesh.blendShapeCount > 0 ? MSDriveKind.BlendShape : MSDriveKind.ObjectActive;
        }

        /// <summary>
        /// Mesh objects (Skinned Mesh Renderer / Mesh Renderer) under the dropped objects. A mesh object that is also the
        /// parent of bones another mesh uses cannot be switched alone (the other mesh would vanish too): it goes to blocked.
        /// </summary>
        public static void FindSwitchableMeshes(IList<GameObject> roots, out List<GameObject> meshes, out List<GameObject> blocked)
        {
            meshes = new List<GameObject>();
            blocked = new List<GameObject>();
            var seen = new HashSet<GameObject>();
            var renderers = new List<Renderer>();
            foreach (var r in roots)
                if (r != null)
                    foreach (var rd in r.GetComponentsInChildren<Renderer>(true))
                        if ((rd is SkinnedMeshRenderer || (rd is MeshRenderer && rd.GetComponent<MeshFilter>() != null)) && seen.Add(rd.gameObject))
                            renderers.Add(rd);
            foreach (var rd in renderers)
            {
                bool holdsOthers = false;
                foreach (var other in renderers)
                {
                    if (other == rd || other.transform.IsChildOf(rd.transform) == false && !UsesBoneUnder(other, rd.transform)) continue;
                    holdsOthers = true; break;
                }
                (holdsOthers ? blocked : meshes).Add(rd.gameObject);
            }
        }

        static bool UsesBoneUnder(Renderer r, Transform t)
        {
            var smr = r as SkinnedMeshRenderer;
            if (smr == null) return false;
            if (smr.rootBone != null && smr.rootBone.IsChildOf(t)) return true;
            var bones = smr.bones;
            if (bones != null) foreach (var b in bones) if (b != null && b.IsChildOf(t)) return true;
            return false;
        }

        /// <summary>A new submenu holding one toggle per mesh object.</summary>
        public static ModularAvatarMenuItem CreateToggleGroupFor(MSPage page, int index, string groupName, IList<GameObject> meshes)
        {
            if (meshes == null || meshes.Count == 0) return null;
            if (page == null) return null;
            ModularAvatarMenuItem folder = null;
            MSVrcFury.KeepInFolders(ResolveAvatar(null, page), () =>
            {
                folder = CreateItem(page, index, MSNewKind.SubMenu, groupName);
                if (folder == null) return;
                var sub = new MSPage { childRoot = folder.gameObject, parent = page };
                foreach (var m in meshes) CreateToggleFor(sub, int.MaxValue, new[] { m });
            });
            return folder;
        }

        /// <summary>The constructor that takes an object only exists since Modular Avatar 1.15.</summary>
        public static AvatarObjectReference Reference(GameObject o)
        {
            var reference = new AvatarObjectReference();
            reference.Set(o);
            return reference;
        }

        /// <summary>A toggle that switches these objects (each to the opposite of how it is now).</summary>
        public static ModularAvatarMenuItem CreateToggleFor(MSPage page, int index, IList<GameObject> objects)
        {
            if (objects == null || objects.Count == 0) return null;
            var item = CreateItem(page, index, MSNewKind.Toggle, PlainName(objects[0].name));
            if (item == null) return null;
            var toggle = Undo.AddComponent<ModularAvatarObjectToggle>(item.gameObject);
            var list = new List<ToggledObject>();
            foreach (var o in objects)
                if (o != null) list.Add(new ToggledObject { Object = Reference(o), Active = !o.activeSelf });
            toggle.Objects = list;
            EditorUtility.SetDirty(toggle);
            return item;
        }

        /// <summary>One shared parameter makes MA menu items mutually exclusive (one selected at a time).</summary>
        public static string ParamOf(ModularAvatarMenuItem item)
        {
            return item != null && item.Control != null && item.Control.parameter != null ? (item.Control.parameter.name ?? "") : "";
        }

        /// <summary>
        /// Puts other into item's exclusive group (join) or takes it out (leave). The group is a shared parameter; item gets
        /// one on first use. Only one toggle of a group may be the default, so a joining default is cleared when the group
        /// already has one.
        /// </summary>
        public static void SetExclusiveWith(ModularAvatarMenuItem item, ModularAvatarMenuItem other, bool join, GameObject avatarRoot)
        {
            if (item == null || other == null || item.Control == null || other.Control == null) return;
            string group = ParamOf(item);
            if (join)
            {
                if (string.IsNullOrEmpty(group))
                {
                    group = UniqueParameterUnder(avatarRoot != null ? avatarRoot.transform : item.transform.root, "MS/" + PlainName(item.gameObject.name) + "_Group");
                    Undo.RecordObject(item, UndoName);
                    item.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = group };
                    item.automaticValue = true;
                    EditorUtility.SetDirty(item);
                }
                bool groupHasDefault = false;
                var root = avatarRoot != null ? avatarRoot.transform : item.transform.root;
                foreach (var it in root.GetComponentsInChildren<ModularAvatarMenuItem>(true))
                    if (it != other && it.isDefault && ParamOf(it) == group) { groupHasDefault = true; break; }
                Undo.RecordObject(other, UndoName);
                other.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = group };
                other.automaticValue = true;
                if (groupHasDefault) other.isDefault = false;
                EditorUtility.SetDirty(other);
                var members = new List<ModularAvatarMenuItem>();
                foreach (var it in root.GetComponentsInChildren<ModularAvatarMenuItem>(true)) if (ParamOf(it) == group) members.Add(it);
                FixGroupValues(members);
            }
            else if (!string.IsNullOrEmpty(group) && ParamOf(other) == group)
            {
                Undo.RecordObject(other, UndoName);
                other.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = "" };   // back to its own automatic parameter
                other.automaticValue = true;
                other.Control.value = 1;
                EditorUtility.SetDirty(other);
            }
        }

        /// <summary>
        /// Gives every toggle of an exclusive group its own fixed value (1, 2, 3…) so a snapshot can name each one.
        /// The group behaves the same; only MA's automatic numbering becomes explicit.
        /// </summary>
        public static void FixGroupValues(IList<ModularAvatarMenuItem> group)
        {
            if (group == null || group.Count < 2) return;
            var used = new HashSet<int>();
            foreach (var it in group) if (it != null && !it.automaticValue) used.Add(Mathf.RoundToInt(it.Control.value));
            int next = 1;
            foreach (var it in group)
            {
                if (it == null || !it.automaticValue) continue;
                while (used.Contains(next) || next == 0) next++;
                Undo.RecordObject(it, UndoName);
                it.automaticValue = false;
                it.Control.value = next;
                used.Add(next);
                EditorUtility.SetDirty(it);
            }
        }

        public static void MakeExclusive(IList<ModularAvatarMenuItem> items, string parameter)
        {
            if (items == null || items.Count < 2 || string.IsNullOrEmpty(parameter)) return;
            foreach (var it in items)
            {
                if (it == null || it.Control == null) continue;
                Undo.RecordObject(it, UndoName);
                it.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = parameter };
                it.automaticValue = true;
                EditorUtility.SetDirty(it);
            }
        }

        /// <summary>
        /// Makes these objects movable by unpacking the prefab instances they sit in, after asking. Only the prefabs that
        /// contain them are unpacked, one level at a time (never "completely"), and the unpack is Undo-able. Unpacking the
        /// avatar's own prefab gets its own, clearer warning.
        /// </summary>
        public static bool EnsureRestructurable(IList<Transform> objects, GameObject avatarRoot, string itemName)
        {
            var need = new List<Transform>();
            foreach (var t in objects) if (t != null && !MSModel.CanRestructure(t)) need.Add(t);
            if (need.Count == 0) return true;
            // Prefabs that contain the objects, nearest first.
            var chain = new List<GameObject>();
            foreach (var t in need)
                for (var r = PrefabUtility.GetNearestPrefabInstanceRoot(t.gameObject); r != null;
                     r = r.transform.parent != null ? PrefabUtility.GetNearestPrefabInstanceRoot(r.transform.parent.gameObject) : null)
                    if (!chain.Contains(r)) chain.Add(r);
            if (chain.Count == 0) return false;
            var names = chain.ConvertAll(g => g.name).ToArray();
            string prefabs = string.Join("、", names);
            bool avatarToo = avatarRoot != null && chain.Contains(avatarRoot);
            string msg = avatarToo
                ? MSText.F("「{0}」在整個模型的 Prefab「{1}」裡。要單獨移動或刪除它，必須 Unpack 整個模型 Prefab。\n\n確定要 Unpack 嗎？（可用 Ctrl+Z 復原）", itemName, avatarRoot.name)
                : MSText.F("「{0}」位於 Prefab「{1}」裡，需要先 Unpack 才能單獨移動或刪除。\n\n要現在 Unpack 嗎？（可用 Ctrl+Z 復原）", itemName, prefabs);
            if (!EditorUtility.DisplayDialog("lilMCR Menu Studio", msg, avatarToo ? MSText.T("Unpack 整個模型並繼續") : MSText.T("Unpack 並繼續"), MSText.T("取消")))
                return false;
            foreach (var t in need)
            {
                for (int guard = 0; guard < 16 && t != null && !MSModel.CanRestructure(t); guard++)
                {
                    var root = PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject);
                    if (root == null) break;
                    PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
                }
            }
            foreach (var t in need) if (t == null || !MSModel.CanRestructure(t)) return false;
            return true;
        }

        /// <summary>
        /// An installer that appends an old-style menu asset: its controls become MA Menu Items under the installer
        /// (a Menu Group lists them) and the asset is no longer referenced. The asset file itself is not changed.
        /// </summary>
        public static bool ConvertInstallerAsset(ModularAvatarMenuInstaller installer)
        {
            if (installer == null || !AppendsAsset(installer)) return false;
            if (IsFaceEmoInstaller(installer)) return false;
            var menu = installer.menuToAppend;
            Undo.RecordObject(installer, UndoName);
            if (installer.GetComponent<ModularAvatarMenuGroup>() == null) Undo.AddComponent<ModularAvatarMenuGroup>(installer.gameObject);
            if (menu.controls != null) foreach (var c in menu.controls) CreateItemFromControl(installer.transform, c);
            KeepInstallersOf(menu, installer.transform, installer.GetComponentInParent<VRCAvatarDescriptor>(true));
            installer.menuToAppend = null;
            EditorUtility.SetDirty(installer);
            return true;
        }

        public static void Delete(MSSlot slot, VRCAvatarDescriptor avatar = null)
        {
            if (slot == null) return;
            if (slot.IsVrcFury)
            {
                MSVrcFury.DeleteOrHide(slot, avatar != null ? avatar : ResolveAvatar(slot, slot.submenu));
                return;
            }
            var av = avatar != null ? avatar : ResolveAvatar(slot, slot.submenu);
            MSVrcFury.KeepInFolders(av, () =>
            {
                if (!(slot.Editable && IsItemOfAccessory(slot)) && RemovePlacement(slot)) return;
                if (!slot.Editable) return;
                Undo.DestroyObjectImmediate(slot.item.gameObject);
                MSVrcFury.DeleteContents(av, slot.submenu);
            });
        }

        /// <summary>
        /// A menu item inside a placed accessory, one of several it may bring: deleting it must not take the Install Target
        /// away, or the others would leave the page. The installer's own item stands for the whole accessory.
        /// </summary>
        public static bool IsItemOfAccessory(MSSlot slot)
        {
            return slot != null && slot.installTarget != null && slot.item != null
                && slot.item.GetComponent<ModularAvatarMenuInstaller>() == null
                && !MSLilycal.IsProtectedTransform(slot.item.transform, slot.ownerModel);
        }

        /// <summary>Removes the Install Target of an accessory: it goes back to its own place.</summary>
        public static bool RemovePlacement(MSSlot slot)
        {
            if (slot == null || slot.installTarget == null || !MSModel.CanRestructure(slot.installTarget.transform)) return false;
            MSVrcFury.KeepInFolders(slot.installTarget.GetComponentInParent<VRCAvatarDescriptor>(true), () => Undo.DestroyObjectImmediate(slot.installTarget.gameObject));
            return true;
        }

        public static bool CanDuplicate(MSSlot slot, out string reason)
        {
            reason = "";
            if (slot == null || slot.kind == MSSlotKind.More) { reason = "不可複製的項目。"; return false; }
            if (slot.IsSps) { reason = "SPS 系統動態產生的選單不可直接複製。"; return false; }
            if (MSVrcFury.CanEditToggle(slot)) return true;
            if (slot.Editable && !slot.IsLilycal) return true;   // not an item that sits on the clothes themselves
            reason = "僅支援複製可編輯的 MA 項目與 VRCFury Toggle。";
            return false;
        }

        public static bool Duplicate(MSSlot slot, MSModel model)
        {
            string reason;
            if (!CanDuplicate(slot, out reason)) return false;
            if (MSVrcFury.CanEditToggle(slot))
                return MSVrcFury.DuplicateToggle(slot, model) != null;

            if (slot.kind == MSSlotKind.MenuItem && slot.item != null && !slot.IsLilycal && MSModel.CanRestructure(slot.item.transform))
            {
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(UndoName);

                MSVrcFury.KeepInFolders(model != null ? model.avatar : null, () =>
                {
                    var clone = Object.Instantiate(slot.item.gameObject, slot.item.transform.parent);
                    Undo.RegisterCreatedObjectUndo(clone, UndoName);
                    clone.name = PlainName(slot.item.gameObject.name) + " (Copy)";
                    Undo.SetSiblingIndex(clone.transform, slot.item.transform.GetSiblingIndex() + 1, UndoName);
                    var item = clone.GetComponent<ModularAvatarMenuItem>();
                    if (item != null && !string.IsNullOrEmpty(item.label)) item.label = item.label + " (Copy)";
                    ReassignClonedControlParameters(clone, item);
                    SeparateClonedToggles(clone, slot.item.gameObject);
                    Touch(clone.transform);
                });
                Undo.CollapseUndoOperations(group);
                return true;
            }
            return false;
        }

        /// <summary>
        /// A copied toggle with a parameter Menu Studio named would answer to the original's value. A copy inside an
        /// exclusive group becomes one more choice of it; a copy of a whole group (or a lone toggle) gets its own parameter.
        /// </summary>
        static void SeparateClonedToggles(GameObject clone, GameObject source)
        {
            var avatar = clone.GetComponentInParent<VRCAvatarDescriptor>(true);
            Transform root = avatar != null ? avatar.transform : clone.transform.root;
            var copies = new Dictionary<string, List<ModularAvatarMenuItem>>();
            foreach (var it in clone.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                string p = ParamOf(it);
                if (it.Control == null || it.Control.type != VRCExpressionsMenu.Control.ControlType.Toggle || !p.StartsWith("MS/", StringComparison.Ordinal)) continue;
                List<ModularAvatarMenuItem> l;
                if (!copies.TryGetValue(p, out l)) copies[p] = l = new List<ModularAvatarMenuItem>();
                l.Add(it);
            }
            foreach (var kv in copies)
            {
                var members = new List<ModularAvatarMenuItem>();
                bool others = false;
                foreach (var it in root.GetComponentsInChildren<ModularAvatarMenuItem>(true))
                {
                    if (ParamOf(it) != kv.Key) continue;
                    members.Add(it);
                    if (!it.transform.IsChildOf(clone.transform) && !it.transform.IsChildOf(source.transform)) others = true;
                }
                string own = others ? kv.Key : UniqueParameterUnder(root, kv.Key);
                foreach (var it in kv.Value)
                {
                    it.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = own };
                    if (others) { it.automaticValue = true; it.isDefault = false; }
                    EditorUtility.SetDirty(it);
                }
                if (others) FixGroupValues(members);
            }
        }

        static void ReassignClonedControlParameters(GameObject clone, ModularAvatarMenuItem item)
        {
            if (clone == null) return;
            Transform root = clone.transform.root;
            // Recurse through the entire cloned subtree so duplicating a SubMenu also gives unique
            // parameters to every child Radial, Puppet, Cycle, and Snapshot inside it (BUG-034).
            foreach (var tr in clone.GetComponentsInChildren<Transform>(true))
            {
                if (tr == null) continue;
                GameObject go = tr.gameObject;
                var nodeItem = go == clone ? item : go.GetComponent<ModularAvatarMenuItem>();
                ReassignSingleControlParameters(go, nodeItem, root);
            }
        }

        static void ReassignSingleControlParameters(GameObject go, ModularAvatarMenuItem item, Transform root)
        {
            if (go == null) return;
            string baseName = "MS/" + PlainName(go.name);
            var radial = go.GetComponent<MacaronMenuRadial>();
            if (radial != null)
            {
                string param = UniqueParameterUnder(root, baseName);
                radial.parameter = param;
                if (item != null && item.Control != null)
                    item.Control.subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = param } };
                EditorUtility.SetDirty(radial);
                if (item != null) EditorUtility.SetDirty(item);
                return;
            }
            var puppet = go.GetComponent<MacaronMenuPuppet>();
            if (puppet != null)
            {
                string param = UniqueParameterUnder(root, baseName);
                puppet.parameterX = param + "_X";
                puppet.parameterY = param + "_Y";
                if (item != null && item.Control != null)
                {
                    item.Control.subParameters = new[]
                    {
                        new VRCExpressionsMenu.Control.Parameter { name = puppet.parameterX },
                        new VRCExpressionsMenu.Control.Parameter { name = puppet.parameterY },
                    };
                }
                EditorUtility.SetDirty(puppet);
                if (item != null) EditorUtility.SetDirty(item);
                return;
            }
            var cycle = go.GetComponent<MacaronMenuCycle>();
            if (cycle != null)
            {
                string param = UniqueParameterUnder(root, baseName);
                cycle.parameter = param;
                if (item != null && item.Control != null)
                    item.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = cycle.PressParameter };
                EditorUtility.SetDirty(cycle);
                if (item != null) EditorUtility.SetDirty(item);
                return;
            }
            var snap = go.GetComponent<MacaronMenuSnapshot>();
            if (snap != null)
            {
                string param = UniqueParameterUnder(root, baseName);
                snap.pressParameter = param + "_Press";
                if (item != null && item.Control != null)
                    item.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = snap.pressParameter };
                EditorUtility.SetDirty(snap);
                if (item != null) EditorUtility.SetDirty(item);
            }
        }

        public static bool CanEditNameOrIcon(MSSlot slot)
        {
            return slot != null && (slot.PropertiesEditable || MSVrcFury.CanEditToggle(slot)
                || (slot.IsVrcFury && !string.IsNullOrEmpty(slot.vfCurrentPath))
                || MSLilycal.CanEdit(slot));
        }

        public static bool RenameSlot(MSSlot slot, string label, VRCAvatarDescriptor avatar)
        {
            if (slot == null || string.IsNullOrEmpty(label)) return false;
            if (slot.IsLilycal && slot.liComponent != null)
            {
                bool ok = false;
                MSVrcFury.KeepInFolders(slot.submenu != null ? avatar : null, () => ok = MSLilycal.Rename(slot, label));
                return ok;
            }
            if (slot.PropertiesEditable)
            {
                Rename(slot.item, label);
                return true;
            }
            if (MSVrcFury.CanEditToggle(slot) && string.Equals(slot.vfCurrentPath, slot.vfSourcePath, StringComparison.Ordinal))
                return MSVrcFury.RenameToggle(slot, label);
            if (slot.kind == MSSlotKind.VrcFurySps && !slot.vfIsSpsChild)
                return MSVrcFury.MoveOrRenameSpsRoot(avatar, MSVrcFury.CombinePath(ParentFolderPath(slot.vfCurrentPath), label), slot.vfSpsOptions);
            if (slot.IsVrcFury && !string.IsNullOrEmpty(slot.vfCurrentPath))
                return MSVrcFury.MoveSlotOrFolder(slot, ParentFolderPath(slot.vfCurrentPath), avatar, label);
            return false;
        }

        public static bool SetSlotIcon(MSSlot slot, Texture2D icon, VRCAvatarDescriptor avatar)
        {
            if (slot == null) return false;
            if (slot.IsLilycal && slot.liComponent != null)
                return MSLilycal.SetIcon(slot, icon);
            if (slot.PropertiesEditable)
            {
                SetIcon(slot.item, icon);
                return true;
            }
            if (MSVrcFury.CanEditToggle(slot))
                return MSVrcFury.SetToggleIcon(slot, icon);
            if (slot.kind == MSSlotKind.VrcFurySps && !slot.vfIsSpsChild)
                return MSVrcFury.SetSpsIcon(avatar, icon, slot.vfSpsOptions);
            if (slot.IsVrcFury && !string.IsNullOrEmpty(slot.vfCurrentPath))
                return MSVrcFury.UpsertSetIcon(avatar, slot.vfCurrentPath, icon);
            return false;
        }

        /// <summary>
        /// Gives a control another name. The object is named like its control, unless something refers to the object by its
        /// name: then only the label, which MA shows instead, is written.
        /// </summary>
        public static void Rename(ModularAvatarMenuItem item, string label)
        {
            if (item == null) return;
            bool folder = item.Control != null && item.Control.type == VRCExpressionsMenu.Control.ControlType.SubMenu
                && PlainName(label) != ShownName(item.gameObject);
            MSVrcFury.KeepInFolders(folder ? item.GetComponentInParent<VRCAvatarDescriptor>(true) : null, () => SetName(item, label ?? ""));
        }

        static void SetName(ModularAvatarMenuItem item, string label)
        {
            Undo.RecordObject(item, UndoName);
            string plain = PlainName(label);
            bool nameObject = CanNameObject(item, plain);
            if (label != plain || !nameObject) item.label = label.Length > 0 ? label : " ";   // without a label MA shows the object's name
            else item.label = "";
            if (nameObject && (label == plain || plain.Length > 0))   // rich text stays in the label; the object keeps a readable name
            {
                Undo.RecordObject(item.gameObject, UndoName);
                item.gameObject.name = plain.Length > 0 ? plain : " ";
            }
            EditorUtility.SetDirty(item);
        }

        static bool CanNameObject(ModularAvatarMenuItem item, string name)
        {
            var t = item.transform;
            if (t.name == name) return true;
            if (MSLilycal.IsProtectedTransform(t)) return false;
            // Something else than a menu below it: other tools (VRCFury, say) may have a path to it.
            foreach (var c in item.GetComponentsInChildren<Component>(true))
            {
                string space = c != null && !(c is Transform) ? c.GetType().Namespace ?? "" : null;
                if (space != null && !space.StartsWith("nadena.dev.", StringComparison.Ordinal) && space != "lilMCR.MenuStudio") return false;
            }
            for (var p = t; p != null; p = p.parent)
                // The Light Adjuster keeps another label of its own items (they have a Control.name) but not another object name.
                if (IsToolObject(p) && (p == t || (item.Control != null && !string.IsNullOrEmpty(item.Control.name)))) return false;
            if (t.parent != null && name.Length > 0)
                foreach (Transform other in t.parent)
                    if (other != t && other.name == name) return false;   // the paths to that object would lead here
            var avatar = item.GetComponentInParent<VRCAvatarDescriptor>(true);
            return avatar == null || !IsAnimatedByPath(t, avatar.transform);
        }

        /// <summary>An animation of the avatar has a path to the object or through it.</summary>
        static bool IsAnimatedByPath(Transform t, Transform avatar)
        {
            var paths = new Dictionary<Transform, string>();
            foreach (var scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar.gameObject))
            {
                if (!t.IsChildOf(scoped.PathRoot) || t == scoped.PathRoot) continue;
                string path;
                if (!paths.TryGetValue(scoped.PathRoot, out path)) paths[scoped.PathRoot] = path = AnimationUtility.CalculateTransformPath(t, scoped.PathRoot);
                bool Leads(EditorCurveBinding b) => b.path == path || b.path.StartsWith(path + "/", StringComparison.Ordinal);
                if (AnimationUtility.GetCurveBindings(scoped.Clip).Any(Leads) || AnimationUtility.GetObjectReferenceCurveBindings(scoped.Clip).Any(Leads)) return true;
            }
            return false;
        }

        /// <summary>The name an object's control has in the menu, without rich text tags.</summary>
        public static string ShownName(GameObject go)
        {
            var item = go.GetComponent<ModularAvatarMenuItem>();
            return PlainName(item != null && !string.IsNullOrEmpty(item.label) ? item.label : go.name);
        }

        public static void SetIcon(ModularAvatarMenuItem item, Texture2D icon)
        {
            if (item == null || item.Control == null) return;
            Undo.RecordObject(item, UndoName);
            item.Control.icon = icon;
            EditorUtility.SetDirty(item);
        }

        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>The control's name without rich text tags.</summary>
        public static string PlainName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length);
            bool tag = false;
            foreach (char ch in s)
            {
                if (ch == '<') { tag = true; continue; }
                if (ch == '>' && tag) { tag = false; continue; }
                if (!tag && ch != '\n' && ch != '\r') sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        static void ResetLocal(Transform t)
        {
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one;
        }

        static void Touch(Transform t)
        {
            EditorUtility.SetDirty(t.gameObject);
            if (PrefabUtility.IsPartOfPrefabInstance(t)) PrefabUtility.RecordPrefabInstancePropertyModifications(t);
        }
    }
}
