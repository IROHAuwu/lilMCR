using System;
using System.Collections.Generic;
using System.Reflection;
using nadena.dev.modular_avatar.core;
using nadena.dev.modular_avatar.core.menu;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace lilMCR.MenuStudio
{
    /// <summary>Where a control of the final menu comes from.</summary>
    internal enum MSSlotKind
    {
        MenuItem,             // an MA Menu Item in the hierarchy
        Asset,                // a control of a VRCExpressionsMenu asset (the avatar's own menu, or an installer's asset)
        More,                 // the page-split "More" control MA adds (display only; with a submenu where VRCFury adds to a split page)
        VrcFuryToggle,        // VRCFury Toggle feature
        VrcFuryAsset,         // control from a VRCFury FullController menu asset
        VrcFurySps,           // VRCFury SPS folder or generated socket item
        VrcFuryVirtualFolder, // virtual submenu folder formed by '/' in VRCFury paths
        LilycalInventory,     // lilycalInventory menu component
    }

    /// <summary>One control of the final menu, with where it came from.</summary>
    internal sealed class MSSlot
    {
        internal MSModel ownerModel;
        public MSSlotKind kind;
        public string name = "";
        public Texture2D icon;
        public VRCExpressionsMenu.Control.ControlType type;
        public string parameter = "";
        public float value;
        public string[] subParameters = new string[0];
        public MSPage submenu;

        public ModularAvatarMenuItem item;              // kind == MenuItem (or deduplicated LI proxy)
        public VRCExpressionsMenu asset;                // kind == Asset / VrcFuryAsset
        public int assetIndex;                          // kind == Asset
        /// <summary>Outermost menu installer this control was installed through (null = the avatar's own menu).</summary>
        public ModularAvatarMenuInstaller installer;
        /// <summary>Install Target component that placed the installer here (null = its default place).</summary>
        public Component installTarget;

        // VRCFury metadata
        public Component vfComponent;
        public Component vfSpsOptions;
        public string vfSourcePath = "";
        public string vfCurrentPath = "";
        public bool vfSlider;
        public bool vfHoldButton;
        public bool vfDefaultOn;
        public bool vfSaved;
        public bool vfIsSpsChild;
        public bool vfReadOnlySchema;
        /// <summary>VRCFury sorts every menu page by this before its reorder rules (0 = was there before VRCFury ran).</summary>
        public int vfOrder;

        // lilycalInventory metadata
        public Component liComponent;
        public int liCostumeIndex = -1;
        public Component liParentFolder;
        public GameObject liSourceObject;
        public bool liAutoDresser;
        /// <summary>Place among the lilycalInventory controls of a page (see MSLilycal.SortPages).</summary>
        public int liOrder;

        public bool IsVrcFury
        {
            get
            {
                return kind == MSSlotKind.VrcFuryToggle || kind == MSSlotKind.VrcFuryAsset
                    || kind == MSSlotKind.VrcFurySps || kind == MSSlotKind.VrcFuryVirtualFolder;
            }
        }

        public bool IsSps { get { return kind == MSSlotKind.VrcFurySps || vfIsSpsChild; } }
        public bool IsLilycal { get { return kind == MSSlotKind.LilycalInventory || liComponent != null; } }

        public string SourceBadge
        {
            get
            {
                if (IsSps) return "SPS";
                if (IsVrcFury) return "VF";
                if (IsLilycal) return "LI";
                return "";
            }
        }

        /// <summary>An MA Menu Item this tool may move and edit (in the scene, not inside another prefab's or outfit mesh's contents).</summary>
        public bool Editable
        {
            get
            {
                return kind == MSSlotKind.MenuItem && item != null && MSModel.CanRestructure(item.transform)
                    && !MSLilycal.IsProtectedTransform(item.transform, ownerModel);
            }
        }

        /// <summary>
        /// Name, icon, default, exclusive group and drives can be changed: any MA Menu Item in the scene. Inside a prefab
        /// instance this is stored as a prefab override (revertable), so no unpack is needed.
        /// </summary>
        public bool PropertiesEditable { get { return kind == MSSlotKind.MenuItem && item != null && !EditorUtility.IsPersistent(item); } }

        /// <summary>Can be edited but sits inside a prefab's own content: moving or deleting it needs an unpack first.</summary>
        public bool NeedsUnpack { get { return PropertiesEditable && !Editable && PrefabUtility.IsPartOfPrefabInstance(item); } }

        /// <summary>Comes from a menu installer that is not the avatar's own menu object (an outfit or gimmick).</summary>
        public bool Foreign { get { return installer != null && !MSModel.IsAvatarMenuInstaller(installer); } }

        public bool IsSubMenu { get { return type == VRCExpressionsMenu.Control.ControlType.SubMenu; } }

        /// <summary>The object that is moved when this slot is dragged (menu item, or the install target / installer).</summary>
        public Transform MoveHandle
        {
            get
            {
                if (installTarget != null) return installTarget.transform;
                // A menu item that is also an installer belongs to an accessory: it is placed with an Install Target.
                if (Editable && item.GetComponent<ModularAvatarMenuInstaller>() == null) return item.transform;
                return null;
            }
        }
    }

    /// <summary>One menu (before page splitting), the controls on it, and where new controls can be put.</summary>
    internal sealed class MSPage
    {
        public object key;
        public string title = "";
        public readonly List<MSSlot> slots = new List<MSSlot>();
        /// <summary>What Modular Avatar puts on this page of a menu it splits, before VRCFury changes the page (null = not split).</summary>
        public List<MSSlot> builtSlots;
        /// <summary>The object whose children are this page's menu items (null = not object based).</summary>
        public GameObject childRoot;
        /// <summary>Asset this page shows, when it is not object based.</summary>
        public VRCExpressionsMenu asset;
        /// <summary>Menu item whose submenu this is (null for the root page).</summary>
        public ModularAvatarMenuItem owner;
        /// <summary>lilycalInventory MenuFolder this page represents (null if not an LI folder).</summary>
        public Component liFolder;
        /// <summary>VRCFury '/' folder path of this page (empty for root).</summary>
        public string vfFolderPath = "";
        public bool isVrcFuryVirtual;
        public MSPage parent;
        public bool IsRoot { get { return parent == null; } }
        /// <summary>New MA items can be created directly under this page's Hierarchy object.</summary>
        public bool Editable { get { return childRoot != null && MSModel.CanRestructure(childRoot.transform, true); } }

        /// <summary>Controls on one page; an SDK without a limit still shows 8.</summary>
        public static int MaxControls { get { return VRCExpressionsMenu.MAX_CONTROLS > 1000 ? 8 : VRCExpressionsMenu.MAX_CONTROLS; } }

        /// <summary>The page as VRChat shows it: splits pages over 8 controls into 7 + "More".</summary>
        public List<List<MSSlot>> SplitPages()
        {
            return SplitPages(null, false);
        }

        public List<List<MSSlot>> SplitPages(string customMoreLabel, bool showPageNumber)
        {
            var pages = new List<List<MSSlot>>();
            var rest = new List<MSSlot>(slots);
            int max = MaxControls;
            while (rest.Count > max)
            {
                int keep = max - 1;
                var page = rest.GetRange(0, keep);
                int nextPageIndex = pages.Count + 2;
                string label = !string.IsNullOrEmpty(customMoreLabel) ? customMoreLabel : MSText.T("下一頁");
                if (showPageNumber) label += " (" + nextPageIndex + ")";
                page.Add(new MSSlot { kind = MSSlotKind.More, name = label, type = VRCExpressionsMenu.Control.ControlType.SubMenu });
                pages.Add(page);
                rest.RemoveRange(0, keep);
            }
            pages.Add(rest);
            return pages;
        }
    }

    /// <summary>
    /// The avatar's final expressions menu, resolved the way Modular Avatar resolves it (MA's VirtualMenu), but through
    /// MA's public NodeContext so every control remembers the menu item / asset / installer it came from.
    /// Disabled installers and objects tagged EditorOnly (NDMF deletes them before MA) are skipped, installers pulled by an
    /// Install Target appear there instead, and loops are cut.
    /// </summary>
    internal sealed class MSModel
    {
        public readonly VRCAvatarDescriptor avatar;
        internal HashSet<Transform> boneAncestors;

        internal bool IsBoneAncestor(Transform target)
        {
            if (boneAncestors != null) return boneAncestors.Contains(target);
            var ancestors = new HashSet<Transform>();
            void AddChain(Transform bone)
            {
                for (var t = bone; t != null && ancestors.Add(t); t = t.parent) { }
            }
            foreach (var smr in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null) continue;
                AddChain(smr.rootBone);
                var bones = smr.bones;
                if (bones != null) foreach (var bone in bones) AddChain(bone);
            }
            boneAncestors = ancestors;
            return ancestors.Contains(target);
        }
        public MSPage root;
        public readonly Dictionary<object, MSPage> pages = new Dictionary<object, MSPage>();
        public readonly List<string> warnings = new List<string>();

        readonly Dictionary<object, List<ModularAvatarMenuInstaller>> targetToInstallers = new Dictionary<object, List<ModularAvatarMenuInstaller>>();
        readonly Dictionary<ModularAvatarMenuInstaller, List<Component>> installerToTargets = new Dictionary<ModularAvatarMenuInstaller, List<Component>>();
        readonly Dictionary<VirtualMenuNode, MSPage> nodePages = new Dictionary<VirtualMenuNode, MSPage>();
        readonly Queue<Action> pending = new Queue<Action>();
        readonly bool lilycalBuilt;
        static readonly object RootKey = new object();

        // ---- reflection into MA internals (kept tolerant: a missing member only loses that detail) ----
        static Type s_installTargetType;
        static FieldInfo s_installTargetInstaller;
        static FieldInfo s_nodesUnderRoot;
        static ConstructorInfo s_nodeCtor;

        internal static Type InstallTargetType
        {
            get
            {
                if (s_installTargetType == null)
                    s_installTargetType = typeof(ModularAvatarMenuItem).Assembly.GetType("nadena.dev.modular_avatar.core.ModularAvatarMenuInstallTarget");
                return s_installTargetType;
            }
        }

        internal static ModularAvatarMenuInstaller InstallerOfTarget(Component target)
        {
            if (target == null) return null;
            if (s_installTargetInstaller == null && InstallTargetType != null)
                s_installTargetInstaller = InstallTargetType.GetField("installer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return s_installTargetInstaller != null ? s_installTargetInstaller.GetValue(target) as ModularAvatarMenuInstaller : null;
        }

        internal static void SetInstallerOfTarget(Component target, ModularAvatarMenuInstaller installer)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty("installer");
            if (p == null) return;
            p.objectReferenceValue = installer;
            so.ApplyModifiedProperties();
        }

        // Page keys are MA's MenuNodesUnder (object based pages) or a menu asset; only the first has a root object.
        static GameObject NodesUnderRoot(object nodesUnder)
        {
            if (nodesUnder == null || nodesUnder is UnityEngine.Object) return null;
            var type = nodesUnder.GetType();
            if (type.Name != "MenuNodesUnder") return null;
            if (s_nodesUnderRoot == null || s_nodesUnderRoot.DeclaringType != type)
                s_nodesUnderRoot = type.GetField("root", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return s_nodesUnderRoot != null ? s_nodesUnderRoot.GetValue(nodesUnder) as GameObject : null;
        }

        static VirtualMenuNode NewNode(object key)
        {
            if (s_nodeCtor == null)
                s_nodeCtor = typeof(VirtualMenuNode).GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(object) }, null);
            return s_nodeCtor != null ? (VirtualMenuNode)s_nodeCtor.Invoke(new[] { key }) : null;
        }

        /// <summary>Menu objects this tool may move (scene objects that are not inside a prefab instance's own content).</summary>
        internal static bool CanRestructure(Transform t, bool asParent = false)
        {
            if (t == null || EditorUtility.IsPersistent(t)) return false;
            if (!PrefabUtility.IsPartOfPrefabInstance(t)) return true;
            // Inside a prefab instance: an object added in the scene can move; a prefab's own child cannot be reparented.
            // New children can still be added under any object (stored as an override).
            return asParent || PrefabUtility.IsAddedGameObjectOverride(t.gameObject) || PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject);
        }

        /// <summary>The installer that installs the avatar's own extracted menu ("Avatar Menu" made by Extract menu / Menu Studio).</summary>
        internal static bool IsAvatarMenuInstaller(ModularAvatarMenuInstaller installer)
        {
            return installer != null && installer.GetComponent<MacaronMenuStudioRoot>() != null;
        }

        public MSModel(VRCAvatarDescriptor avatar) : this(avatar, false) { }

        /// <param name="lilycalBuilt">lilycalInventory already added its controls to the menu asset (during a build).</param>
        internal MSModel(VRCAvatarDescriptor avatar, bool lilycalBuilt)
        {
            this.avatar = avatar;
            this.lilycalBuilt = lilycalBuilt;
            Build();
        }

        void Build()
        {
            if (avatar == null) return;
            foreach (var installer in avatar.GetComponentsInChildren<ModularAvatarMenuInstaller>(true))
            {
                if (!installer.enabled) continue;
                if (installer.menuToAppend == null && installer.GetComponent<MenuSource>() == null) continue;
                if (IsEditorOnly(installer)) continue;
                object target = installer.installTargetMenu != null ? (object)installer.installTargetMenu : RootKey;
                List<ModularAvatarMenuInstaller> list;
                if (!targetToInstallers.TryGetValue(target, out list)) targetToInstallers[target] = list = new List<ModularAvatarMenuInstaller>();
                list.Add(installer);
            }
            if (InstallTargetType != null)
            {
                foreach (Component t in avatar.GetComponentsInChildren(InstallTargetType, true))
                {
                    var inst = InstallerOfTarget(t);
                    if (inst == null || IsEditorOnly(t)) continue;
                    List<Component> list;
                    if (!installerToTargets.TryGetValue(inst, out list)) installerToTargets[inst] = list = new List<Component>();
                    list.Add(t);
                }
            }
            // An installer pulled by any install target is installed only there.
            foreach (var kv in targetToInstallers) kv.Value.RemoveAll(i => installerToTargets.ContainsKey(i));

            root = new MSPage { key = RootKey, title = "Root", asset = avatar.expressionsMenu };
            pages[RootKey] = root;
            var ctx = new Ctx(this, root);
            if (avatar.expressionsMenu != null)
            {
                ctx.PushMenuContents(avatar.expressionsMenu);
            }
            List<ModularAvatarMenuInstaller> rootInstallers;
            if (targetToInstallers.TryGetValue(RootKey, out rootInstallers))
                foreach (var i in rootInstallers) ctx.PushNode(i);
            // The root page is object based when the avatar's own menu was extracted to MA objects.
            foreach (var s in root.slots)
            {
                if (s.installer != null && IsAvatarMenuInstaller(s.installer)) { root.childRoot = s.installer.gameObject; break; }
            }
            if (root.childRoot == null)
            {
                var own = FindAvatarMenuRoot(avatar);
                if (own != null) root.childRoot = own;
            }
            FillPending();

            // Soft integrations: lilycalInventory builds into MA/NDMF before MA, while VRCFury merges & rewrites at preprocess.
            try { if (!lilycalBuilt) MSLilycal.ApplyToModel(this); }
            catch (Exception e) { warnings.Add("lilycalInventory: " + e.Message); }

            try { MSVrcFury.ApplyToModel(this); }
            catch (Exception e) { warnings.Add("VRCFury: " + e.Message); }
        }

        bool IsEditorOnly(Component c)
        {
            return MSVrcFury.IsEditorOnly(c.transform, avatar.transform);
        }

        void FillPending()
        {
            int guard = 0;
            while (pending.Count > 0 && guard++ < 10000) pending.Dequeue()();
        }

        sealed class AssetPageKey
        {
            public readonly MSPage parent;
            public readonly VRCExpressionsMenu asset;

            public AssetPageKey(MSPage parent, VRCExpressionsMenu asset)
            {
                this.parent = parent;
                this.asset = asset;
            }

            public override bool Equals(object obj)
            {
                var other = obj as AssetPageKey;
                if (other == null || !ReferenceEquals(asset, other.asset)) return false;
                // By the parent's key, not its page: the open page is found again after the model was rebuilt.
                return ReferenceEquals(parent, other.parent) || (parent != null && other.parent != null && Equals(parent.key, other.parent.key));
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h1 = parent != null && parent.key != null ? parent.key.GetHashCode() : 0;
                    int h2 = asset != null ? asset.GetHashCode() : 0;
                    return (h1 * 397) ^ h2;
                }
            }
        }

        internal static bool HasAncestorAsset(MSPage page, VRCExpressionsMenu asset)
        {
            if (asset == null) return false;
            for (var p = page; p != null; p = p.parent)
                if (ReferenceEquals(p.asset, asset)) return true;
            return false;
        }

        internal MSPage PageForAsset(MSPage parent, VRCExpressionsMenu expMenu, string title, ModularAvatarMenuInstaller installer, Component target)
        {
            if (expMenu == null || HasAncestorAsset(parent, expMenu)) return null;
            var key = new AssetPageKey(parent, expMenu);
            MSPage existing;
            if (pages.TryGetValue(key, out existing)) return existing;
            var page = new MSPage { key = key, parent = parent, title = title, asset = expMenu };
            pages[key] = page;
            var childCtx = new Ctx(this, page, installer, target);
            childCtx.PushMenuContents(expMenu);
            FillPending();   // the submenus below it: the queue of the first pass is already done here
            return page;
        }

        internal static string BuildFolderPathForPage(MSPage page)
        {
            if (page == null || page.IsRoot) return "";
            if (!string.IsNullOrEmpty(page.vfFolderPath)) return page.vfFolderPath;
            return MSVrcFury.CombinePath(BuildFolderPathForPage(page.parent), MSEdit.PlainName(page.title));
        }

        /// <summary>Fast structural fingerprint so irrelevant scene hierarchy changes do not rebuild the whole model.</summary>
        internal static int ComputeHierarchyFingerprint(VRCAvatarDescriptor avatar)
        {
            if (avatar == null) return 0;
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + avatar.GetInstanceID();
                if (avatar.expressionsMenu != null)
                    hash = hash * 31 + avatar.expressionsMenu.GetInstanceID();
                var transforms = avatar.GetComponentsInChildren<Transform>(true);
                hash = hash * 31 + transforms.Length;
                for (int i = 0; i < transforms.Length; i++)
                {
                    var t = transforms[i];
                    if (t == null) continue;
                    hash = hash * 31 + t.GetInstanceID();
                    hash = hash * 31 + (t.gameObject.activeSelf ? 1 : 0) + (t.CompareTag("EditorOnly") ? 2 : 0);
                    hash = hash * 31 + t.GetSiblingIndex();
                    if (t.parent != null) hash = hash * 31 + t.parent.GetInstanceID();
                }
                var maItems = avatar.GetComponentsInChildren<ModularAvatarMenuItem>(true);
                hash = hash * 31 + maItems.Length * 13;
                for (int i = 0; i < maItems.Length; i++)
                {
                    var it = maItems[i];
                    if (it == null) continue;
                    hash = hash * 31 + (it.enabled ? 1 : 0);
                    hash = hash * 31 + (it.label != null ? it.label.GetHashCode() : 0);
                    if (it.Control != null && it.Control.icon != null)
                        hash = hash * 31 + it.Control.icon.GetInstanceID();
                }
                var installers = avatar.GetComponentsInChildren<ModularAvatarMenuInstaller>(true);
                hash = hash * 31 + installers.Length * 29;
                for (int i = 0; i < installers.Length; i++)
                {
                    var inst = installers[i];
                    if (inst == null) continue;
                    hash = hash * 31 + (inst.enabled ? 1 : 0);
                    if (inst.installTargetMenu != null) hash = hash * 31 + inst.installTargetMenu.GetInstanceID();
                }
                hash = hash * 31 + avatar.GetComponentsInChildren<ModularAvatarMenuGroup>(true).Length;
                return hash;
            }
        }

        internal static GameObject FindAvatarMenuRoot(VRCAvatarDescriptor avatar)
        {
            if (avatar == null) return null;
            var mark = avatar.GetComponentInChildren<MacaronMenuStudioRoot>(true);
            return mark != null ? mark.gameObject : null;
        }

        MSPage PageFor(object key, MSPage parent, string title, Ctx from, Func<Ctx, bool> fill)
        {
            MSPage page;
            if (pages.TryGetValue(key, out page)) return page;
            page = new MSPage { key = key, parent = parent, title = title };
            pages[key] = page;
            pending.Enqueue(() => fill(from.Child(page)));
            return page;
        }

        /// <summary>NodeContext that records the source of every control it receives.</summary>
        sealed class Ctx : NodeContext
        {
            readonly MSModel model;
            readonly MSPage page;
            readonly HashSet<object> visiting = new HashSet<object>();
            ModularAvatarMenuItem currentItem;
            ModularAvatarMenuInstaller currentInstaller;
            Component currentTarget;
            VRCExpressionsMenu currentAsset;
            int currentAssetIndex;

            public Ctx(MSModel model, MSPage page, ModularAvatarMenuInstaller installer = null, Component target = null)
            {
                this.model = model;
                this.page = page;
                currentInstaller = installer;
                currentTarget = target;
            }

            /// <summary>Submenus keep the installer / install target of the control that opened them.</summary>
            public Ctx Child(MSPage child)
            {
                return new Ctx(model, child, currentInstaller, currentTarget);
            }

            public void PushMenuContents(VRCExpressionsMenu expMenu)
            {
                if (expMenu == null || visiting.Contains(expMenu)) return;
                visiting.Add(expMenu);
                var prevAsset = currentAsset;
                var prevItem = currentItem;
                try
                {
                    currentAsset = expMenu;
                    currentItem = null;
                    if (expMenu.controls != null)
                    {
                        for (int i = 0; i < expMenu.controls.Count; i++)
                        {
                            currentAssetIndex = i;
                            PushControl(expMenu.controls[i]);
                        }
                    }
                    List<ModularAvatarMenuInstaller> installers;
                    if (model.targetToInstallers.TryGetValue(expMenu, out installers))
                        foreach (var inst in installers) PushNode(inst);
                }
                finally
                {
                    currentAsset = prevAsset;
                    currentItem = prevItem;
                    visiting.Remove(expMenu);
                }
            }

            public void PushNode(MenuSource source)
            {
                if (source == null || visiting.Contains(source)) return;
                var comp = source as Component;
                if (comp != null && model.IsEditorOnly(comp)) return;
                visiting.Add(source);
                var prevItem = currentItem;
                var prevTarget = currentTarget;
                try
                {
                    var item = source as ModularAvatarMenuItem;
                    if (item != null) currentItem = item;
                    if (comp != null && model.InstallTargetIs(comp))
                    {
                        // Install Target: it pulls its installer here.
                        if (currentTarget == null) currentTarget = comp;
                        PushNode(InstallerOfTarget(comp));
                    }
                    else
                    {
                        source.Visit(this);
                    }
                }
                catch (Exception e)
                {
                    model.warnings.Add(e.Message);
                }
                finally
                {
                    currentItem = prevItem;
                    currentTarget = prevTarget;
                    visiting.Remove(source);
                }
            }

            public void PushNode(ModularAvatarMenuInstaller installer)
            {
                if (installer == null || visiting.Contains(installer) || model.IsEditorOnly(installer)) return;
                visiting.Add(installer);
                var prevInstaller = currentInstaller;
                try
                {
                    // The outermost installer decides where a control "belongs" (the accessory that brought it).
                    if (currentInstaller == null) currentInstaller = installer;
                    var src = installer.GetComponent<MenuSource>();
                    if (src != null) PushNode(src);
                    else if (installer.menuToAppend != null) PushMenuContents(installer.menuToAppend);
                }
                finally
                {
                    currentInstaller = prevInstaller;
                    visiting.Remove(installer);
                }
            }

            public void PushControl(VRCExpressionsMenu.Control control)
            {
                if (control == null) return;
                var slot = NewSlot();
                slot.kind = MSSlotKind.Asset;
                slot.asset = currentAsset;
                slot.assetIndex = currentAssetIndex;
                Fill(slot, control);
                if (control.type == VRCExpressionsMenu.Control.ControlType.SubMenu && control.subMenu != null)
                {
                    var sub = control.subMenu;
                    if (!MSModel.HasAncestorAsset(page, sub))
                    {
                        var key = new AssetPageKey(page, sub);
                        slot.submenu = model.PageFor(key, page, control.name, this, c => { c.PushMenuContents(sub); return true; });
                        if (slot.submenu.asset == null) slot.submenu.asset = sub;
                    }
                }
                page.slots.Add(slot);
            }

            public void PushControl(VirtualControl control)
            {
                if (control == null) return;
                var slot = NewSlot();
                slot.kind = currentItem != null ? MSSlotKind.MenuItem : MSSlotKind.Asset;
                slot.item = currentItem;
                Fill(slot, control);
                if (control.SubmenuNode != null)
                {
                    MSPage sub;
                    if (model.nodePages.TryGetValue(control.SubmenuNode, out sub))
                    {
                        slot.submenu = sub;
                        if (sub.owner == null) sub.owner = currentItem;
                        if (string.IsNullOrEmpty(sub.title) || sub.title == "?") sub.title = control.name;
                    }
                }
                page.slots.Add(slot);
            }

            public VirtualMenuNode NodeFor(VRCExpressionsMenu menu)
            {
                if (menu == null || MSModel.HasAncestorAsset(page, menu)) return null;
                var key = new AssetPageKey(page, menu);
                return model.NodeFor(key, page, currentItem, this, c => { c.PushMenuContents(menu); return true; }, menu);
            }

            public VirtualMenuNode NodeFor(MenuSource source)
            {
                if (source == null) return null;
                return model.NodeFor(source, page, currentItem, this, c => { c.PushNode(source); return true; }, null);
            }

            MSSlot NewSlot()
            {
                return new MSSlot { ownerModel = model, installer = currentInstaller, installTarget = currentTarget };
            }

            static void Fill(MSSlot slot, VRCExpressionsMenu.Control c)
            {
                slot.name = c.name ?? "";
                slot.icon = c.icon;
                slot.type = c.type;
                slot.parameter = c.parameter != null ? c.parameter.name ?? "" : "";
                slot.value = c.value;
                if (c.subParameters != null)
                {
                    slot.subParameters = new string[c.subParameters.Length];
                    for (int i = 0; i < c.subParameters.Length; i++)
                        slot.subParameters[i] = c.subParameters[i] != null ? c.subParameters[i].name ?? "" : "";
                }
            }
        }

        bool InstallTargetIs(Component c)
        {
            return InstallTargetType != null && InstallTargetType.IsInstanceOfType(c);
        }

        VirtualMenuNode NodeFor(object key, MSPage parent, ModularAvatarMenuItem owner, Ctx from, Func<Ctx, bool> fill, VRCExpressionsMenu explicitAsset = null)
        {
            var page = PageFor(key, parent, "?", from, fill);
            if (page.owner == null) page.owner = owner;
            var go = NodesUnderRoot(key);
            if (go != null && page.childRoot == null) page.childRoot = go;
            var asset = explicitAsset != null ? explicitAsset : key as VRCExpressionsMenu;
            if (asset != null && page.asset == null) page.asset = asset;
            foreach (var kv in nodePages) if (kv.Value == page) return kv.Key;
            var node = NewNode(key);
            if (node == null)
            {
                warnings.Add("Modular Avatar internal API changed (VirtualMenuNode): submenus cannot be shown.");
                return null;
            }
            nodePages[node] = page;
            return node;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Helpers used by the window and the build.

        /// <summary>Breadcrumb from the root to this page.</summary>
        public static List<MSPage> PathTo(MSPage page)
        {
            var list = new List<MSPage>();
            for (var p = page; p != null; p = p.parent) list.Insert(0, p);
            return list;
        }

        /// <summary>
        /// The control on a page of n controls that sits straight below the center. VRChat puts a Back button at the top
        /// and the n controls clockwise after it, n + 1 slots evenly around the wheel. Ties go to the earlier control
        /// (8 controls: the 4th).
        /// </summary>
        public static int BottomSlot(int count)
        {
            if (count <= 0) return -1;
            int best = 0;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                float angle = 360f * (i + 1) / (count + 1);
                float diff = Mathf.Abs(angle - 180f);
                if (diff < bestDiff - 0.01f) { bestDiff = diff; best = i; }
            }
            return best;
        }

        /// <summary>
        /// Rich text of a center title. It is added as a second line of the bottom control's name, so the control keeps
        /// its own name; voffset lifts that line to the center.
        /// </summary>
        public static string TitleText(MacaronMenuTitle t)
        {
            if (t == null || !t.titleEnabled || string.IsNullOrEmpty(t.text)) return "";
            string text = t.text.Replace("\r", "").Replace("\n", " ");
            string open = (t.bold ? "<b>" : "") + "<color=#" + ColorUtility.ToHtmlStringRGBA(t.color) + ">"
                + "<size=" + Mathf.Max(1, t.size) + "><line-height=100%><voffset=" + t.voffsetEm.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "em>";
            string close = "</voffset></line-height></size></color>" + (t.bold ? "</b>" : "");
            return open + text + close;
        }

        /// <summary>Title component that belongs to a page (on its submenu item, or the root title).</summary>
        public static MacaronMenuTitle TitleFor(MSPage page, VRCAvatarDescriptor avatar)
        {
            if (page == null) return null;
            if (page.IsRoot)
            {
                if (avatar == null) return null;
                foreach (var t in avatar.GetComponentsInChildren<MacaronMenuTitle>(true))
                    if (t.GetComponent<ModularAvatarMenuItem>() == null) return t;
                return null;
            }
            if (page.owner != null) return page.owner.GetComponent<MacaronMenuTitle>();
            return null;
        }
    }
}
