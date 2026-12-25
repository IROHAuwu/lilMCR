using liltoon_MCR;
using nadena.dev.ndmf;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
#if LILMCR_MA
using nadena.dev.modular_avatar.core;
using Control = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control;
#endif
using Object = UnityEngine.Object;

namespace lilMCR.SoftPhysics
{
    /// <summary>What the menu step made, read by the main pass after Modular Avatar has merged it.</summary>
    internal sealed class SoftMenuState
    {
        public GameObject root;
        public string motion, shape;    // parameter names, null when the menu does not have them
    }

    /// <summary>The in-game menu. Modular Avatar installs it, so it needs no asset and leaves the avatar's own menu alone.</summary>
    internal static class SoftMenuBuilder
    {
        public const string Motion = "MCR_Soft/Motion";
        public const string Shape = "MCR_Soft/Shape";

        public static void Create(BuildContext ctx)
        {
#if LILMCR_MA
            GameObject avatar = ctx.AvatarRootObject;
            MacaronSoftPhysics settings = SoftPhysicsPlugin.Active(avatar);
            if (settings == null || settings.menu == SoftMenu.None) return;
            SoftPlan plan = SoftPlan.Create(avatar, settings, true);
            // Bones and skin may still come with an outfit. If they do not, the main pass says so and takes the menu out again.
            if (!plan.Ok && plan.issue != SoftIssue.NoBones && plan.issue != SoftIssue.NoSkin) return;
            // Automatic quality is decided once more when all parts are on the avatar. Without shapes the entry goes, see Remove.
            bool shapes = settings.quality != SoftQuality.Low;
            var state = ctx.GetState<SoftMenuState>();
            var parameters = new List<ParameterConfig>();

            var root = new GameObject("MCR_SoftMenu");
            state.root = root;
            root.SetActive(false);
            Transform container = MacaronContainer.FindRoot(avatar);
            var owner = container != null && container.gameObject.activeInHierarchy ? container.GetComponent<ModularAvatarMenuItem>() : null;
            bool nested = owner != null && owner.enabled && owner.MenuSource == SubmenuSource.Children
                && owner.Control != null && owner.Control.type == Control.ControlType.SubMenu;
            root.transform.SetParent(nested ? container : avatar.transform, false);
            if (!nested) root.AddComponent<ModularAvatarMenuInstaller>();
            Item(root, SoftText.T("柔體物理"), Control.ControlType.SubMenu, null);

            state.motion = Motion;
            parameters.Add(Config(Motion, ParameterSyncType.Bool));
            Item(Child(root, "Motion"), SoftText.T("晃動"), Control.ControlType.Toggle, Motion);
            if (shapes)
            {
                bool strength = settings.menu == SoftMenu.Strength;
                state.shape = Shape;
                parameters.Add(Config(Shape, strength ? ParameterSyncType.Float : ParameterSyncType.Bool));
                Item(Child(root, "Shape"), SoftText.T("變形"), strength ? Control.ControlType.RadialPuppet : Control.ControlType.Toggle, Shape);
            }
            root.AddComponent<ModularAvatarParameters>().parameters = parameters;
            root.SetActive(true);
#endif
        }

#if LILMCR_MA
        static GameObject Child(GameObject root, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            return go;
        }

        static void Item(GameObject go, string label, Control.ControlType type, string parameter)
        {
            var item = go.AddComponent<ModularAvatarMenuItem>();
            bool radial = type == Control.ControlType.RadialPuppet;
            item.Control = new Control
            {
                name = label,
                type = type,
                value = 1f,
                parameter = new Control.Parameter { name = radial || parameter == null ? "" : parameter },
                subParameters = radial ? new[] { new Control.Parameter { name = parameter } } : new Control.Parameter[0],
                labels = new Control.Label[0],
            };
            item.label = label;
            item.MenuSource = SubmenuSource.Children;
            item.automaticValue = false;
        }

        static ParameterConfig Config(string name, ParameterSyncType type)
        {
            return new ParameterConfig
            {
                nameOrPrefix = name, remapTo = "", syncType = type,
                defaultValue = 1f, hasExplicitDefaultValue = true, saved = true,
            };
        }
#endif

        /// <summary>The build ended up without what these parameters control, so the menu must not offer it. Edits what Modular Avatar made, never an asset of the user.</summary>
        public static void Remove(BuildContext ctx, params string[] names)
        {
            bool Ours(string name) { return name != null && System.Array.IndexOf(names, name) >= 0; }
            var d = ctx.AvatarRootObject.GetComponent<VRCAvatarDescriptor>();
            if (d == null) return;
            HashSet<VRCExpressionsMenu> seen = new HashSet<VRCExpressionsMenu>(), emptied = new HashSet<VRCExpressionsMenu>();
            void Clear(VRCExpressionsMenu menu)
            {
                if (menu == null || !seen.Add(menu) || menu.controls == null) return;
                foreach (VRCExpressionsMenu.Control c in menu.controls) Clear(c?.subMenu);
                if (!ctx.IsTemporaryAsset(menu)) return;
                int removed = menu.controls.RemoveAll(c => c != null && (Ours(c.parameter?.name) || (c.subParameters != null && System.Array.Exists(c.subParameters, p => Ours(p?.name)))
                    || (c.subMenu != null && emptied.Contains(c.subMenu))));
                if (removed > 0 && menu.controls.Count == 0) emptied.Add(menu);
            }
            Clear(d.expressionsMenu);
            VRCExpressionParameters list = d.expressionParameters;
            if (list != null && list.parameters != null && ctx.IsTemporaryAsset(list))
                list.parameters = System.Array.FindAll(list.parameters, p => p == null || !Ours(p.name));
        }

        /// <summary>Modular Avatar has consumed the components by now; only empty objects are left.</summary>
        public static void Clean(BuildContext ctx)
        {
            var state = ctx.GetState<SoftMenuState>();
            if (state.root != null && state.root.GetComponentsInChildren<Component>(true).Length == state.root.GetComponentsInChildren<Transform>(true).Length)
                Object.DestroyImmediate(state.root);
        }
    }
}
