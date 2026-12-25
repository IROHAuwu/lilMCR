using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Soft bridge for lilycalInventory (MenuFolder, Prop, ItemToggler, SmoothChanger, CostumeChanger, Preset, AutoDresser).
    /// Zero compile-time assembly dependency: uses cached Reflection + SerializedObject, deduplicates shared
    /// ModularAvatarMenuItem references, and NEVER reparents clothing/mesh/bone GameObjects.
    /// </summary>
    internal static class MSLilycal
    {
        const string UndoName = "lilMCR Menu Studio";
        const string ProxyTag = "[MS LI Proxy]";

        static bool s_initialized;
        static Type s_menuBaseType;
        static Type s_menuFolderType;
        static Type s_propType;
        static Type s_itemTogglerType;
        static Type s_smoothChangerType;
        static Type s_costumeChangerType;
        static Type s_presetType;
        static Type s_autoDresserType;
        static Type s_autoDresserSettingsType;

        static FieldInfo s_menuNameField;
        static FieldInfo s_parentOverrideField;
        static FieldInfo s_iconField;
        static FieldInfo s_parentOverrideMAField;
        static FieldInfo s_framesField;
        static FieldInfo s_costumesField;
        static FieldInfo s_costumeMenuNameField;
        static FieldInfo s_costumeIconField;
        static FieldInfo s_costumeParentOverrideField;
        static FieldInfo s_costumeParentOverrideMAField;
        static FieldInfo s_costumeAutoDresserField;

        public static bool Available
        {
            get { EnsureInit(); return s_menuBaseType != null; }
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
                    if (s_menuBaseType == null) s_menuBaseType = asm.GetType("jp.lilxyzw.lilycalinventory.runtime.MenuBaseComponent", false);
                    if (s_menuFolderType == null) s_menuFolderType = asm.GetType("jp.lilxyzw.lilycalinventory.runtime.MenuFolder", false);
                    if (s_propType == null) s_propType = asm.GetType("jp.lilxyzw.lilycalinventory.runtime.Prop", false);
                    if (s_itemTogglerType == null) s_itemTogglerType = asm.GetType("jp.lilxyzw.lilycalinventory.runtime.ItemToggler", false);
                    if (s_smoothChangerType == null) s_smoothChangerType = asm.GetType("jp.lilxyzw.lilycalinventory.runtime.SmoothChanger", false);
                    if (s_costumeChangerType == null) s_costumeChangerType = asm.GetType("jp.lilxyzw.lilycalinventory.runtime.CostumeChanger", false);
                    if (s_presetType == null) s_presetType = asm.GetType("jp.lilxyzw.lilycalinventory.runtime.Preset", false);
                    if (s_autoDresserType == null) s_autoDresserType = asm.GetType("jp.lilxyzw.lilycalinventory.runtime.AutoDresser", false);
                    if (s_autoDresserSettingsType == null) s_autoDresserSettingsType = asm.GetType("jp.lilxyzw.lilycalinventory.runtime.AutoDresserSettings", false);
                }

                if (s_menuBaseType != null)
                {
                    s_menuNameField = s_menuBaseType.GetField("menuName", Flags);
                    s_parentOverrideField = s_menuBaseType.GetField("parentOverride", Flags);
                    s_iconField = s_menuBaseType.GetField("icon", Flags);
                    s_parentOverrideMAField = s_menuBaseType.GetField("parentOverrideMA", Flags);
                }
                if (s_smoothChangerType != null)
                    s_framesField = s_smoothChangerType.GetField("frames", Flags);
                if (s_costumeChangerType != null)
                {
                    s_costumesField = s_costumeChangerType.GetField("costumes", Flags);
                    if (s_costumesField != null && s_costumesField.FieldType.IsArray)
                    {
                        var ct = s_costumesField.FieldType.GetElementType();
                        if (ct != null)
                        {
                            s_costumeMenuNameField = ct.GetField("menuName", Flags);
                            s_costumeIconField = ct.GetField("icon", Flags);
                            s_costumeParentOverrideField = ct.GetField("parentOverride", Flags);
                            s_costumeParentOverrideMAField = ct.GetField("parentOverrideMA", Flags);
                            s_costumeAutoDresserField = ct.GetField("autoDresser", Flags);
                        }
                    }
                }
            }
            catch
            {
                s_menuBaseType = null;
            }
        }

        public static bool IsMenuFolder(Component c)
        {
            EnsureInit();
            return c != null && s_menuFolderType != null && s_menuFolderType.IsInstanceOfType(c);
        }

        public static bool IsMenuBaseComponent(Component c)
        {
            EnsureInit();
            return c != null && s_menuBaseType != null && s_menuBaseType.IsInstanceOfType(c);
        }

        /// <summary>
        /// True when moving this Transform via SetParent could break an outfit, mesh, or bone hierarchy
        /// (or sits alongside an active lilycalInventory component on a non-menu object).
        /// </summary>
        public static bool IsProtectedTransform(Transform t, MSModel model = null)
        {
            if (t == null) return false;
            EnsureInit();
            if (s_menuBaseType != null)
            {
                var comps = t.GetComponents(s_menuBaseType);
                for (int i = 0; i < comps.Length; i++)
                {
                    if (comps[i] == null) continue;
                    // Even MenuFolder cannot safely move if its GO also owns renderers or animator/bones.
                    if (!IsMenuFolder(comps[i])) return true;
                }
            }
            return IsClothingOrStructuralObject(t.gameObject, model);
        }

        public static bool IsClothingOrStructuralObject(GameObject go, MSModel model = null)
        {
            if (go == null) return true;
            if (go.GetComponent<VRCAvatarDescriptor>() != null) return true;
            if (go.GetComponent<Animator>() != null) return true;
            if (go.GetComponentInChildren<Renderer>(true) != null) return true;
            if (go.GetComponentInChildren<MeshFilter>(true) != null) return true;

            var avatar = go.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (avatar != null)
            {
                var t = go.transform;
                if (model != null && model.avatar == avatar) return model.IsBoneAncestor(t);
                foreach (var smr in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null) continue;
                    if (smr.rootBone != null && smr.rootBone.IsChildOf(t)) return true;
                    var bones = smr.bones;
                    if (bones != null)
                    {
                        for (int i = 0; i < bones.Length; i++)
                            if (bones[i] != null && bones[i].IsChildOf(t)) return true;
                    }
                }
            }
            return false;
        }

        public static bool IsMenuStudioProxy(GameObject go)
        {
            if (go == null) return false;
            return go.GetComponent<MacaronMenuProxyMarker>() != null || go.name.EndsWith(ProxyTag, StringComparison.Ordinal);
        }

        static bool IsProxyReferencedByOtherLI(VRCAvatarDescriptor avatar, ModularAvatarMenuItem proxy, Component ignoreComp, int ignoreCostumeIndex)
        {
            EnsureInit();
            if (proxy == null) return false;
            if (avatar == null || s_menuBaseType == null) return true;
            foreach (var c in avatar.GetComponentsInChildren(s_menuBaseType, true))
            {
                if (c == null) continue;
                if (c != ignoreComp || ignoreCostumeIndex >= 0)
                {
                    if (GetParentOverrideMA(c) == proxy) return true;
                }
                if (s_costumeChangerType != null && s_costumeChangerType.IsInstanceOfType(c)
                    && s_costumesField != null && s_costumeParentOverrideMAField != null)
                {
                    var costumes = s_costumesField.GetValue(c) as Array;
                    if (costumes == null) continue;
                    for (int i = 0; i < costumes.Length; i++)
                    {
                        if (c == ignoreComp && i == ignoreCostumeIndex) continue;
                        var el = costumes.GetValue(i);
                        if (el != null && s_costumeParentOverrideMAField.GetValue(el) as ModularAvatarMenuItem == proxy)
                            return true;
                    }
                }
            }
            return false;
        }

        static bool IsEditorOnly(Transform t, Transform stop)
        {
            for (var c = t; c != null; c = c.parent)
            {
                if (c.CompareTag("EditorOnly")) return true;
                if (c == stop) break;
            }
            return false;
        }

        static bool IsBehaviourEnabled(Component c)
        {
            var b = c as Behaviour;
            return b == null || b.enabled;
        }

        static Component GetParentOverride(Component comp)
        {
            if (comp == null || s_parentOverrideField == null) return null;
            return s_parentOverrideField.GetValue(comp) as Component;
        }

        static ModularAvatarMenuItem GetParentOverrideMA(Component comp)
        {
            if (comp == null || s_parentOverrideMAField == null) return null;
            return s_parentOverrideMAField.GetValue(comp) as ModularAvatarMenuItem;
        }

        static Component ResolveFolderParent(Component comp)
        {
            var ov = GetParentOverride(comp);
            if (ov != null) return ov;
            var avatar = comp.GetComponentInParent<VRCAvatarDescriptor>(true);
            var stop = avatar != null ? avatar.transform : null;
            for (var t = comp.transform.parent; t != null && t != stop; t = t.parent)
            {
                var mf = s_menuFolderType != null ? t.GetComponent(s_menuFolderType) : null;
                if (mf != null) return mf;
            }
            return null;
        }

        static bool HasDisabledFolderAncestor(Component comp)
        {
            var scanned = new HashSet<Component>();
            var cur = comp;
            while (cur != null && scanned.Add(cur))
            {
                if (GetParentOverrideMA(cur) != null) return false;
                var p = ResolveFolderParent(cur);
                if (p == null) return false;
                if (!IsBehaviourEnabled(p)) return true;
                cur = p;
            }
            return false;
        }

        /// <summary>Collects all ModularAvatarMenuItem components referenced by lilycalInventory parentOverrideMA.</summary>
        public static void CollectBoundMAItems(VRCAvatarDescriptor avatar, HashSet<ModularAvatarMenuItem> targetSet)
        {
            EnsureInit();
            if (avatar == null || targetSet == null || s_menuBaseType == null) return;
            foreach (var c in avatar.GetComponentsInChildren(s_menuBaseType, true))
            {
                if (c == null || IsEditorOnly(c.transform, avatar.transform)) continue;
                var ma = GetParentOverrideMA(c);
                if (ma != null) targetSet.Add(ma);
                if (s_costumeChangerType != null && s_costumeChangerType.IsInstanceOfType(c) && s_costumesField != null)
                {
                    var arr = s_costumesField.GetValue(c) as Array;
                    if (arr != null && s_costumeParentOverrideMAField != null)
                    {
                        foreach (var item in arr)
                        {
                            var cma = item != null ? s_costumeParentOverrideMAField.GetValue(item) as ModularAvatarMenuItem : null;
                            if (cma != null) targetSet.Add(cma);
                        }
                    }
                }
            }
        }

        /// <summary>Injects lilycalInventory controls into MSModel while deduplicating shared ModularAvatarMenuItem slots.</summary>
        public static void ApplyToModel(MSModel model)
        {
            EnsureInit();
            if (model == null || model.avatar == null || s_menuBaseType == null) return;

            var root = model.avatar.transform;
            // Index existing MA slots by ModularAvatarMenuItem for deduplication.
            var maSlotByItem = new Dictionary<ModularAvatarMenuItem, MSSlot>();
            var maPageByOwner = new Dictionary<ModularAvatarMenuItem, MSPage>();
            IndexExistingMASlots(model.root, maSlotByItem, maPageByOwner, new HashSet<MSPage>());

            var raw = model.avatar.GetComponentsInChildren(s_menuBaseType, true);
            var activeList = new List<Component>();
            var absorbedDressers = new HashSet<Component>();
            s_hierarchyOrder.Clear();
            for (int i = 0; i < raw.Length; i++) if (raw[i] != null) s_hierarchyOrder[raw[i]] = i;

            foreach (var c in raw)
            {
                if (c == null || IsEditorOnly(c.transform, root) || !IsBehaviourEnabled(c)) continue;
                if (HasDisabledFolderAncestor(c)) continue;
                activeList.Add(c);

                if (s_costumeChangerType != null && s_costumeChangerType.IsInstanceOfType(c) && s_costumesField != null && s_costumeAutoDresserField != null)
                {
                    var arr = s_costumesField.GetValue(c) as Array;
                    if (arr != null)
                    {
                        foreach (var item in arr)
                        {
                            var ad = item != null ? s_costumeAutoDresserField.GetValue(item) as Component : null;
                            if (ad != null) absorbedDressers.Add(ad);
                        }
                    }
                }
            }

            if (activeList.Count == 0) return;

            // Map each MenuFolder -> its MSPage
            var folderPages = new Dictionary<Component, MSPage>();
            var folderSlotPending = new Dictionary<Component, MSSlot>();

            // First pass: resolve MenuFolders (both bound via parentOverrideMA and standalone)
            foreach (var c in activeList)
            {
                if (s_menuFolderType == null || !s_menuFolderType.IsInstanceOfType(c)) continue;
                var ma = GetParentOverrideMA(c);
                string name = RawMenuName(c);
                var icon = s_iconField != null ? s_iconField.GetValue(c) as Texture2D : null;

                if (ma != null)
                {
                    MSSlot existingSlot;
                    if (maSlotByItem.TryGetValue(ma, out existingSlot))
                    {
                        existingSlot.liComponent = c;
                        existingSlot.liSourceObject = c.gameObject;
                    }
                    MSPage existingPage;
                    if (maPageByOwner.TryGetValue(ma, out existingPage))
                    {
                        existingPage.liFolder = c;
                        folderPages[c] = existingPage;
                    }
                    continue;
                }

                var subPage = new MSPage
                {
                    key = c,
                    title = name,
                    liFolder = c,
                };
                model.pages[c] = subPage;
                folderPages[c] = subPage;

                var slot = new MSSlot
                {
                    kind = MSSlotKind.LilycalInventory,
                    name = name,
                    icon = icon,
                    type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    submenu = subPage,
                    liComponent = c,
                    liSourceObject = c.gameObject,
                    liParentFolder = ResolveFolderParent(c),
                    liOrder = OrderOf(c),
                };
                folderSlotPending[c] = slot;
            }

            // Parent standalone MenuFolders (including '/' splitting in menuName)
            foreach (var kv in folderSlotPending)
            {
                var folder = kv.Key;
                var slot = kv.Value;
                var folderPage = folderPages[folder];
                var baseParent = GetBasePage(model, ResolveFolderParent(folder), folderPages);
                string leaf;
                MSPage targetParent = ResolveSlashPath(model, baseParent, GetFieldMenuName(folder), out leaf, folder);
                slot.name = string.IsNullOrEmpty(leaf) ? folder.gameObject.name : leaf;
                folderPage.parent = targetParent;
                folderPage.title = slot.name;
                targetParent.slots.Add(slot);
            }

            // Collect AutoDressers (not absorbed into CostumeChanger) & AutoDresserSettings
            Component dresserSettings = null;
            int settingsCount = 0;
            var freeDressers = new List<Component>();
            foreach (var c in activeList)
            {
                if (s_autoDresserSettingsType != null && s_autoDresserSettingsType.IsInstanceOfType(c))
                {
                    if (MacaronCore.IsActiveInAvatar(c.transform, root)) { dresserSettings = c; settingsCount++; }
                }
                else if (s_autoDresserType != null && s_autoDresserType.IsInstanceOfType(c) && !absorbedDressers.Contains(c))
                    freeDressers.Add(c);
            }

            if (settingsCount != 1) dresserSettings = null;   // lilycalInventory uses them only when there is one
            if (freeDressers.Count > 0)
                AddAutoDressers(model, freeDressers, dresserSettings, folderPages, maSlotByItem);

            // Second pass: add Prop / ItemToggler / SmoothChanger / Preset / CostumeChanger
            foreach (var c in activeList)
            {
                if (s_menuFolderType != null && s_menuFolderType.IsInstanceOfType(c)) continue;
                if (s_autoDresserType != null && s_autoDresserType.IsInstanceOfType(c)) continue;
                if (s_autoDresserSettingsType != null && s_autoDresserSettingsType.IsInstanceOfType(c)) continue;

                if (s_smoothChangerType != null && s_smoothChangerType.IsInstanceOfType(c))
                {
                    var frames = s_framesField != null ? s_framesField.GetValue(c) as Array : null;
                    if (frames == null || frames.Length == 0) continue;
                }

                if (s_costumeChangerType != null && s_costumeChangerType.IsInstanceOfType(c))
                {
                    AddCostumeChanger(model, c, folderPages, maSlotByItem, maPageByOwner);
                    continue;
                }

                var ctrlType = s_smoothChangerType != null && s_smoothChangerType.IsInstanceOfType(c)
                    ? VRCExpressionsMenu.Control.ControlType.RadialPuppet
                    : (s_presetType != null && s_presetType.IsInstanceOfType(c)
                        ? VRCExpressionsMenu.Control.ControlType.Button
                        : VRCExpressionsMenu.Control.ControlType.Toggle);

                var ma = GetParentOverrideMA(c);
                if (ma != null)
                {
                    MSSlot maSlot;
                    if (maSlotByItem.TryGetValue(ma, out maSlot))
                    {
                        maSlot.liComponent = c;
                        maSlot.liSourceObject = c.gameObject;
                        maSlot.liParentFolder = ResolveFolderParent(c);
                    }
                    continue;
                }

                var baseParent = GetBasePage(model, ResolveFolderParent(c), folderPages);
                string leaf;
                MSPage targetPage = ResolveSlashPath(model, baseParent, RawMenuName(c), out leaf, c);
                var tex = s_iconField != null ? s_iconField.GetValue(c) as Texture2D : null;
                targetPage.slots.Add(new MSSlot
                {
                    kind = MSSlotKind.LilycalInventory,
                    name = leaf,
                    icon = tex,
                    type = ctrlType,
                    parameter = RawMenuName(c),
                    value = 1f,
                    liComponent = c,
                    liSourceObject = c.gameObject,
                    liParentFolder = ResolveFolderParent(c),
                    liOrder = OrderOf(c),
                });
            }
            SortPages(model);
            s_hierarchyOrder.Clear();
        }

        static readonly Dictionary<Component, int> s_hierarchyOrder = new Dictionary<Component, int>();

        /// <summary>Position in the hierarchy; the object lilycalInventory adds for dressers without settings comes first (-1).</summary>
        static int OrderOf(Component c)
        {
            int i;
            return c != null && s_hierarchyOrder.TryGetValue(c, out i) ? i : -1;
        }

        /// <summary>
        /// The order of the built menu. lilycalInventory adds all kinds together in hierarchy order to the avatar's menu,
        /// before MA adds what installers bring. Under an MA menu item it adds children one kind after the other instead.
        /// </summary>
        static void SortPages(MSModel model)
        {
            foreach (var page in model.pages.Values)
            {
                var own = page.slots.FindAll(s => s.kind == MSSlotKind.LilycalInventory);
                if (own.Count == 0) continue;
                bool underItem = MSModel.PathTo(page).Exists(p => p.owner != null);
                page.slots.RemoveAll(s => s.kind == MSSlotKind.LilycalInventory);
                int at = underItem ? -1 : page.slots.FindIndex(s => s.installer != null);
                page.slots.InsertRange(at >= 0 ? at : page.slots.Count,
                    own.OrderBy(s => underItem ? KindRank(s) : 0).ThenBy(s => s.liOrder).ToList());
            }
        }

        static int KindRank(MSSlot s)
        {
            if (s.liAutoDresser) return 3;
            if (s.liComponent == null || IsMenuFolder(s.liComponent)) return 0;
            if (s_smoothChangerType != null && s_smoothChangerType.IsInstanceOfType(s.liComponent)) return 2;
            if (s_costumeChangerType != null && s_costumeChangerType.IsInstanceOfType(s.liComponent)) return 3;
            if (s_presetType != null && s_presetType.IsInstanceOfType(s.liComponent)) return 4;
            return 1;
        }

        static void AddCostumeChanger(
            MSModel model,
            Component changer,
            Dictionary<Component, MSPage> folderPages,
            Dictionary<ModularAvatarMenuItem, MSSlot> maSlotByItem,
            Dictionary<ModularAvatarMenuItem, MSPage> maPageByOwner)
        {
            var costumes = s_costumesField != null ? s_costumesField.GetValue(changer) as Array : null;
            if (costumes == null || costumes.Length == 0) return;

            var changerMA = GetParentOverrideMA(changer);
            MSPage changerPage = null;

            if (changerMA != null)
            {
                MSSlot maSlot;
                if (maSlotByItem.TryGetValue(changerMA, out maSlot))
                {
                    maSlot.liComponent = changer;
                    maSlot.liSourceObject = changer.gameObject;
                }
                maPageByOwner.TryGetValue(changerMA, out changerPage);
                if (changerPage == null && maSlotByItem.TryGetValue(changerMA, out var ownerSlot))
                {
                    if (ownerSlot.submenu == null)
                    {
                        ownerSlot.submenu = new MSPage { key = changer, parent = model.root, title = ownerSlot.name, owner = changerMA };
                        model.pages[changer] = ownerSlot.submenu;
                    }
                    changerPage = ownerSlot.submenu;
                }
            }
            else
            {
                bool hasUnboundCostume = false;
                foreach (var item in costumes)
                {
                    if (item == null) continue;
                    var po = s_costumeParentOverrideField != null ? s_costumeParentOverrideField.GetValue(item) as Component : null;
                    var poma = s_costumeParentOverrideMAField != null ? s_costumeParentOverrideMAField.GetValue(item) as ModularAvatarMenuItem : null;
                    if (po == null && poma == null) { hasUnboundCostume = true; break; }
                }

                if (hasUnboundCostume)
                {
                    var baseParent = GetBasePage(model, ResolveFolderParent(changer), folderPages);
                    string leaf;
                    MSPage targetPage = ResolveSlashPath(model, baseParent, RawMenuName(changer), out leaf, changer);
                    var tex = s_iconField != null ? s_iconField.GetValue(changer) as Texture2D : null;

                    changerPage = new MSPage
                    {
                        key = changer,
                        parent = targetPage,
                        title = leaf,
                    };
                    model.pages[changer] = changerPage;
                    targetPage.slots.Add(new MSSlot
                    {
                        kind = MSSlotKind.LilycalInventory,
                        name = leaf,
                        icon = tex,
                        type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                        submenu = changerPage,
                        liComponent = changer,
                        liSourceObject = changer.gameObject,
                        liParentFolder = ResolveFolderParent(changer),
                        liOrder = OrderOf(changer),
                    });
                }
            }

            for (int i = 0; i < costumes.Length; i++)
            {
                var item = costumes.GetValue(i);
                if (item == null) continue;
                var poma = s_costumeParentOverrideMAField != null ? s_costumeParentOverrideMAField.GetValue(item) as ModularAvatarMenuItem : null;
                if (poma != null)
                {
                    MSSlot maSlot;
                    if (maSlotByItem.TryGetValue(poma, out maSlot))
                    {
                        maSlot.liComponent = changer;
                        maSlot.liCostumeIndex = i;
                        maSlot.liSourceObject = changer.gameObject;
                    }
                    continue;
                }

                var ovFolder = s_costumeParentOverrideField != null ? s_costumeParentOverrideField.GetValue(item) as Component : null;
                MSPage parentPage = ovFolder != null ? GetBasePage(model, ovFolder, folderPages) : (changerPage ?? model.root);
                string rawName = s_costumeMenuNameField != null ? s_costumeMenuNameField.GetValue(item) as string : null;
                if (string.IsNullOrEmpty(rawName))
                {
                    var ad = s_costumeAutoDresserField != null ? s_costumeAutoDresserField.GetValue(item) as Component : null;
                    rawName = ad != null ? RawMenuName(ad) : "Costume " + (i + 1);
                }
                string leaf;
                MSPage targetPage = ResolveSlashPath(model, parentPage, rawName, out leaf, changer);
                var icon = s_costumeIconField != null ? s_costumeIconField.GetValue(item) as Texture2D : null;

                targetPage.slots.Add(new MSSlot
                {
                    kind = MSSlotKind.LilycalInventory,
                    name = leaf,
                    icon = icon,
                    type = VRCExpressionsMenu.Control.ControlType.Toggle,
                    liComponent = changer,
                    liCostumeIndex = i,
                    liParentFolder = ovFolder,
                    liSourceObject = changer.gameObject,
                    liOrder = OrderOf(changer),
                });
            }
        }

        static void AddAutoDressers(
            MSModel model,
            List<Component> dressers,
            Component settingsComp,
            Dictionary<Component, MSPage> folderPages,
            Dictionary<ModularAvatarMenuItem, MSSlot> maSlotByItem)
        {
            string groupName = settingsComp != null ? RawMenuName(settingsComp) : "AutoDresser";   // the names lilycalInventory uses
            var groupIcon = settingsComp != null && s_iconField != null ? s_iconField.GetValue(settingsComp) as Texture2D : null;
            var settingsMA = GetParentOverrideMA(settingsComp);
            MSPage groupPage = null;

            bool anyUnbound = false;
            foreach (var d in dressers) if (GetParentOverrideMA(d) == null && ResolveFolderParent(d) == null) { anyUnbound = true; break; }

            if (anyUnbound && settingsMA == null)
            {
                var baseParent = settingsComp != null ? GetBasePage(model, ResolveFolderParent(settingsComp), folderPages) : model.root;
                string leaf;
                MSPage targetParent = ResolveSlashPath(model, baseParent, groupName, out leaf, settingsComp);
                groupPage = new MSPage
                {
                    key = settingsComp != null ? (object)settingsComp : "LI AutoDresser",
                    parent = targetParent,
                    title = leaf,
                };
                model.pages[groupPage.key] = groupPage;
                targetParent.slots.Add(new MSSlot
                {
                    kind = MSSlotKind.LilycalInventory,
                    name = leaf,
                    icon = groupIcon,
                    type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    submenu = groupPage,
                    liComponent = settingsComp,
                    liSourceObject = settingsComp != null ? settingsComp.gameObject : null,
                    liAutoDresser = true,
                    liOrder = OrderOf(settingsComp),
                });
            }

            foreach (var d in dressers)
            {
                var dma = GetParentOverrideMA(d);
                if (dma != null)
                {
                    MSSlot maSlot;
                    if (maSlotByItem.TryGetValue(dma, out maSlot))
                    {
                        maSlot.liComponent = d;
                        maSlot.liSourceObject = d.gameObject;
                        maSlot.liAutoDresser = true;
                    }
                    continue;
                }
                var folder = ResolveFolderParent(d);
                MSPage targetBase = folder != null ? GetBasePage(model, folder, folderPages) : (groupPage ?? model.root);
                string leaf;
                MSPage targetPage = ResolveSlashPath(model, targetBase, RawMenuName(d), out leaf, settingsComp);
                var icon = s_iconField != null ? s_iconField.GetValue(d) as Texture2D : null;
                targetPage.slots.Add(new MSSlot
                {
                    kind = MSSlotKind.LilycalInventory,
                    name = leaf,
                    icon = icon,
                    type = VRCExpressionsMenu.Control.ControlType.Toggle,
                    liComponent = d,
                    liParentFolder = folder,
                    liSourceObject = d.gameObject,
                    liAutoDresser = true,
                    liOrder = OrderOf(settingsComp),   // the dressers become choices of one Costume Changer there
                });
            }
        }

        static void IndexExistingMASlots(MSPage page, Dictionary<ModularAvatarMenuItem, MSSlot> slotsByItem, Dictionary<ModularAvatarMenuItem, MSPage> pagesByOwner, HashSet<MSPage> visited)
        {
            if (page == null || !visited.Add(page)) return;
            if (page.owner != null && !pagesByOwner.ContainsKey(page.owner))
                pagesByOwner[page.owner] = page;
            foreach (var s in page.slots)
            {
                if (s == null) continue;
                if (s.item != null && !slotsByItem.ContainsKey(s.item))
                    slotsByItem[s.item] = s;
                if (s.submenu != null)
                    IndexExistingMASlots(s.submenu, slotsByItem, pagesByOwner, visited);
            }
        }

        static MSPage GetBasePage(MSModel model, Component folder, Dictionary<Component, MSPage> folderPages)
        {
            MSPage p;
            if (folder != null && folderPages.TryGetValue(folder, out p)) return p;
            return model.root;
        }

        static MSPage ResolveSlashPath(MSModel model, MSPage basePage, string rawName, out string leaf, Component contextComp)
        {
            string s = rawName ?? "";
            var parts = s.Split('/');
            if (parts.Length <= 1)
            {
                leaf = s;
                return basePage;
            }
            MSPage cur = basePage;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string folderName = parts[i];
                if (string.IsNullOrEmpty(folderName)) continue;
                MSSlot found = null;
                foreach (var existing in cur.slots)
                {
                    // What an installer brings joins the menu later, so it cannot take these controls.
                    if (existing.installer == null && existing.type == VRCExpressionsMenu.Control.ControlType.SubMenu &&
                        string.Equals(MSEdit.PlainName(existing.name), MSEdit.PlainName(folderName), StringComparison.Ordinal))
                    {
                        found = existing;
                        break;
                    }
                }
                if (found != null && found.submenu != null)
                {
                    cur = found.submenu;
                    continue;
                }
                var sub = new MSPage
                {
                    key = (cur.key, "LI/" + folderName),   // same key after a rebuild: the window stays on this page
                    parent = cur,
                    title = folderName,
                };
                model.pages[sub.key] = sub;
                cur.slots.Add(new MSSlot
                {
                    kind = MSSlotKind.LilycalInventory,
                    name = folderName,
                    type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    submenu = sub,
                    liComponent = null,
                    liSourceObject = null,
                    liOrder = OrderOf(contextComp),
                });
                cur = sub;
            }
            leaf = parts[parts.Length - 1];
            return cur;
        }

        static string GetFieldMenuName(Component comp)
        {
            string val = comp != null && s_menuNameField != null ? s_menuNameField.GetValue(comp) as string : null;
            return !string.IsNullOrEmpty(val) ? val : (comp != null ? comp.gameObject.name : "");
        }

        static string RawMenuName(Component comp)
        {
            return GetFieldMenuName(comp);
        }

        // ===========================================================================================================
        // Safe Non-Destructive Write-backs (ZERO SetParent on clothing / Mesh / bone GameObjects)
        // ===========================================================================================================

        public static bool CanEdit(MSSlot slot)
        {
            return slot != null && slot.liComponent != null && !EditorUtility.IsPersistent(slot.liComponent);
        }

        public static bool Rename(MSSlot slot, string newName)
        {
            if (!CanEdit(slot)) return false;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);

            bool ok = false;
            var so = new SerializedObject(slot.liComponent);
            if (slot.liCostumeIndex >= 0)
            {
                var arr = so.FindProperty("costumes");
                if (arr != null && slot.liCostumeIndex < arr.arraySize)
                {
                    var el = arr.GetArrayElementAtIndex(slot.liCostumeIndex);
                    var np = el != null ? el.FindPropertyRelative("menuName") : null;
                    if (np != null && np.propertyType == SerializedPropertyType.String)
                    {
                        Undo.RecordObject(slot.liComponent, UndoName);
                        np.stringValue = PreservePrefixAndSetLeaf(np.stringValue, newName);
                        so.ApplyModifiedProperties();
                        EditorUtility.SetDirty(slot.liComponent);
                        ok = true;
                    }
                }
            }
            else
            {
                var np = so.FindProperty("menuName");
                if (np != null && np.propertyType == SerializedPropertyType.String)
                {
                    Undo.RecordObject(slot.liComponent, UndoName);
                    np.stringValue = PreservePrefixAndSetLeaf(np.stringValue, newName);
                    so.ApplyModifiedProperties();
                    EditorUtility.SetDirty(slot.liComponent);
                    ok = true;
                }
            }

            if (slot.item != null)
            {
                MSEdit.Rename(slot.item, newName);
                ok = true;
            }
            Undo.CollapseUndoOperations(group);
            return ok;
        }

        static string PreservePrefixAndSetLeaf(string raw, string leaf)
        {
            if (string.IsNullOrEmpty(raw)) return leaf ?? "";
            int slash = raw.LastIndexOf('/');
            return slash >= 0 ? raw.Substring(0, slash + 1) + (leaf ?? "") : (leaf ?? "");
        }

        public static bool SetIcon(MSSlot slot, Texture2D icon)
        {
            if (!CanEdit(slot)) return false;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);

            bool ok = false;
            var so = new SerializedObject(slot.liComponent);
            if (slot.liCostumeIndex >= 0)
            {
                var arr = so.FindProperty("costumes");
                if (arr != null && slot.liCostumeIndex < arr.arraySize)
                {
                    var el = arr.GetArrayElementAtIndex(slot.liCostumeIndex);
                    var ip = el != null ? el.FindPropertyRelative("icon") : null;
                    if (ip != null && ip.propertyType == SerializedPropertyType.ObjectReference)
                    {
                        Undo.RecordObject(slot.liComponent, UndoName);
                        ip.objectReferenceValue = icon;
                        so.ApplyModifiedProperties();
                        EditorUtility.SetDirty(slot.liComponent);
                        ok = true;
                    }
                }
            }
            else
            {
                var ip = so.FindProperty("icon");
                if (ip != null && ip.propertyType == SerializedPropertyType.ObjectReference)
                {
                    Undo.RecordObject(slot.liComponent, UndoName);
                    ip.objectReferenceValue = icon;
                    so.ApplyModifiedProperties();
                    EditorUtility.SetDirty(slot.liComponent);
                    ok = true;
                }
            }

            if (slot.item != null)
            {
                MSEdit.SetIcon(slot.item, icon);
                ok = true;
            }
            Undo.CollapseUndoOperations(group);
            return ok;
        }

        public static bool CanMove(MSSlot slot, out string blockReason)
        {
            blockReason = "";
            if (!CanEdit(slot)) { blockReason = "在 Prefab 內或唯讀項目，無法移動。"; return false; }
            if (slot.item != null && slot.liSourceObject != null && slot.item.gameObject == slot.liSourceObject)
            {
                if (PrefabUtility.IsPartOfPrefabInstance(slot.item) && !PrefabUtility.IsAddedComponentOverride(slot.item))
                {
                    blockReason = "此物件同時掛著原本的 MA Menu Item 且位於服裝 Prefab 內，無法在不破壞服裝的情況下單獨拆出移動。";
                    return false;
                }
            }
            return true;
        }

        /// <param name="parent">The page's object and the place on it, as MSEdit found it.</param>
        public static bool MoveToPage(MSSlot slot, MSPage targetPage, Transform parent, int sibling)
        {
            string reason;
            if (!CanMove(slot, out reason) || targetPage == null) return false;

            // Target 1: lilycalInventory MenuFolder
            if (targetPage.liFolder != null && s_menuFolderType != null && s_menuFolderType.IsInstanceOfType(targetPage.liFolder))
            {
                return MoveToLIFolder(slot, targetPage.liFolder);
            }

            // Target 2: MA Object-based page -> use proxy ModularAvatarMenuItem under targetPage.childRoot
            // STRICT GUARD: NEVER call SetParent on clothing / Mesh / bone GameObjects (slot.liSourceObject).
            if (targetPage.Editable && targetPage.childRoot != null)
            {
                return MoveViaProxyToMAPage(slot, parent, sibling);
            }

            return false;
        }

        static void ResolveSerializedFields(SerializedObject so, int costumeIndex,
            out SerializedProperty poProp, out SerializedProperty maProp, out SerializedProperty nameProp)
        {
            if (costumeIndex >= 0)
            {
                var arr = so.FindProperty("costumes");
                if (arr == null || costumeIndex >= arr.arraySize)
                {
                    poProp = maProp = nameProp = null;
                    return;
                }
                var el = arr.GetArrayElementAtIndex(costumeIndex);
                poProp = el.FindPropertyRelative("parentOverride");
                maProp = el.FindPropertyRelative("parentOverrideMA");
                nameProp = el.FindPropertyRelative("menuName");
            }
            else
            {
                poProp = so.FindProperty("parentOverride");
                maProp = so.FindProperty("parentOverrideMA");
                nameProp = so.FindProperty("menuName");
            }
        }

        static bool StripMenuNameSlash(SerializedProperty nameProp)
        {
            if (nameProp == null || nameProp.propertyType != SerializedPropertyType.String) return false;
            string raw = nameProp.stringValue;
            int slash = raw != null ? raw.LastIndexOf('/') : -1;
            if (slash < 0) return false;
            nameProp.stringValue = raw.Substring(slash + 1);
            return true;
        }

        static bool MoveToLIFolder(MSSlot slot, Component targetFolder)
        {
            if (slot.liComponent == null || slot.liComponent == targetFolder) return false;
            // Prevent MenuFolder cycle
            if (IsMenuFolder(slot.liComponent))
            {
                var visited = new HashSet<Component>();
                for (var cur = targetFolder; cur != null && visited.Add(cur); cur = ResolveFolderParent(cur))
                    if (cur == slot.liComponent) return false;
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                var so = new SerializedObject(slot.liComponent);
                SerializedProperty poProp, maProp, nameProp;
                ResolveSerializedFields(so, slot.liCostumeIndex, out poProp, out maProp, out nameProp);
                if (poProp == null) return false;

                Undo.RecordObject(slot.liComponent, UndoName);
                poProp.objectReferenceValue = targetFolder;
                StripMenuNameSlash(nameProp);
                var oldProxy = maProp != null ? maProp.objectReferenceValue as ModularAvatarMenuItem : null;
                if (maProp != null) maProp.objectReferenceValue = null;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(slot.liComponent);

                var avatar = slot.liComponent.GetComponentInParent<VRCAvatarDescriptor>(true);
                if (oldProxy != null && IsMenuStudioProxy(oldProxy.gameObject) && oldProxy.transform.childCount == 0
                    && !IsClothingOrStructuralObject(oldProxy.gameObject) && MSModel.CanRestructure(oldProxy.transform)
                    && !IsProxyReferencedByOtherLI(avatar, oldProxy, slot.liComponent, slot.liCostumeIndex))
                {
                    Undo.DestroyObjectImmediate(oldProxy.gameObject);
                }
                return true;
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }

        static bool MoveViaProxyToMAPage(MSSlot slot, Transform parent, int sibling)
        {
            if (slot.liComponent == null) return false;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                var avatar = slot.liComponent.GetComponentInParent<VRCAvatarDescriptor>(true);

                // Case A: Already uses an independent menu-only proxy object not shared with other LI components
                if (slot.item != null && slot.liSourceObject != null && slot.item.gameObject != slot.liSourceObject
                    && MSModel.CanRestructure(slot.item.transform) && !IsProtectedTransform(slot.item.transform)
                    && !IsProxyReferencedByOtherLI(avatar, slot.item, slot.liComponent, slot.liCostumeIndex))
                {
                    if (!MSEdit.MoveObject(slot.item.transform, parent, sibling)) return false;

                    var soExisting = new SerializedObject(slot.liComponent);
                    SerializedProperty poExisting, maExisting, nameExisting;
                    ResolveSerializedFields(soExisting, slot.liCostumeIndex, out poExisting, out maExisting, out nameExisting);
                    bool needsClearPo = poExisting != null && poExisting.objectReferenceValue != null;
                    bool hasSlash = nameExisting != null && nameExisting.propertyType == SerializedPropertyType.String
                        && nameExisting.stringValue != null && nameExisting.stringValue.IndexOf('/') >= 0;
                    if (needsClearPo || hasSlash)
                    {
                        Undo.RecordObject(slot.liComponent, UndoName);
                        if (needsClearPo) poExisting.objectReferenceValue = null;
                        StripMenuNameSlash(nameExisting);
                        soExisting.ApplyModifiedProperties();
                        EditorUtility.SetDirty(slot.liComponent);
                    }
                    return true;
                }

                // Case B: Create a dedicated lightweight menu-only proxy MA Menu Item inside targetPage.childRoot
                var ctrlType = slot.type == VRCExpressionsMenu.Control.ControlType.SubMenu && slot.liCostumeIndex < 0 && IsMenuFolder(slot.liComponent)
                    ? VRCExpressionsMenu.Control.ControlType.SubMenu
                    : slot.type;
                var proxy = MSEdit.CreateProxyMenuItemForLI(parent, sibling, MSEdit.PlainName(slot.name), slot.icon, ctrlType);
                if (proxy == null) return false;

                var oldCoLocatedItem = (slot.item != null && slot.liSourceObject != null && slot.item.gameObject == slot.liSourceObject)
                    ? slot.item
                    : null;

                var so = new SerializedObject(slot.liComponent);
                SerializedProperty poProp, maProp, nameProp;
                ResolveSerializedFields(so, slot.liCostumeIndex, out poProp, out maProp, out nameProp);
                if (maProp == null)
                {
                    Undo.DestroyObjectImmediate(proxy.gameObject);
                    return false;
                }

                Undo.RecordObject(slot.liComponent, UndoName);
                maProp.objectReferenceValue = proxy;
                if (poProp != null) poProp.objectReferenceValue = null;
                StripMenuNameSlash(nameProp);
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(slot.liComponent);

                if (oldCoLocatedItem != null)
                {
                    // Copy rich label if any before removing the co-located MA component (never touch the clothing GO itself).
                    if (!string.IsNullOrEmpty(oldCoLocatedItem.label)) proxy.label = oldCoLocatedItem.label;
                    if (oldCoLocatedItem.Control != null && oldCoLocatedItem.Control.parameter != null && !string.IsNullOrEmpty(oldCoLocatedItem.Control.parameter.name))
                        proxy.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = oldCoLocatedItem.Control.parameter.name };
                    if ((!PrefabUtility.IsPartOfPrefabInstance(oldCoLocatedItem) || PrefabUtility.IsAddedComponentOverride(oldCoLocatedItem))
                        && !IsProxyReferencedByOtherLI(avatar, oldCoLocatedItem, slot.liComponent, slot.liCostumeIndex))
                    {
                        Undo.DestroyObjectImmediate(oldCoLocatedItem);
                    }
                }

                return true;
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }
    }
}
