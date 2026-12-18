using System.Collections.Generic;
using lilMCR.MenuStudio;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

[assembly: ExportsPlugin(typeof(MenuStudioPlugin))]

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Build side of Menu Studio (on the build copy only):
    /// 1. Generating, before MA: Radial / 2D stick / Cycle / Snapshot become one FX controller, handed to MA Merge
    ///    Animator, with their parameters declared through MA Parameters.
    /// 2. Transforming, before MA builds the menu: center titles are written into the name of the control that ends up
    ///    straight below the center of their page.
    /// </summary>
    public sealed class MenuStudioPlugin : Plugin<MenuStudioPlugin>
    {
        public override string QualifiedName { get { return "macaron.lilmcr-menu-studio"; } }
        public override string DisplayName { get { return "lilMCR Menu Studio"; } }

        protected override void Configure()
        {
            InPhase(BuildPhase.Generating)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR Menu Studio: generate controls", ctx => Generate(ctx));
            // Note: do NOT add AfterPlugin("jp.lilxyzw.lilycalinventory") here; lilycalInventory runs passes both
            // before and after modular-avatar in Transforming, while its menu creation already completes in Resolving.
            // Likewise, do NOT add AfterPlugin("macaron.lilmcr-body-studio") here: BodyStudio runs passes both before
            // and after modular-avatar in Transforming, so BodyStudio Pass 0 orders itself via
            // BeforePlugin("macaron.lilmcr-menu-studio") instead to avoid a cycle.
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("macaron.lilmcr-eye-ao-guard")
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR Menu Studio: center titles", ctx => Titles(ctx));
        }

        static void Generate(BuildContext ctx)
        {
            var root = ctx.AvatarRootObject;
            if (root == null) return;
            var generated = new List<Object>();
            var parameters = new List<ParameterConfig>();
            var controller = MSAnim.BuildController(root, generated, parameters);
            if (controller == null) return;
            foreach (var o in generated)
                if (o is AnimationClip || o is UnityEditor.Animations.BlendTree) ctx.AssetSaver.SaveAsset(o);

            var holder = new GameObject("lilMCR Menu Studio FX");
            holder.transform.SetParent(root.transform, false);
            var merge = holder.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = controller;
            merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.pathMode = MergeAnimatorPathMode.Absolute;
            merge.matchAvatarWriteDefaults = true;
            merge.deleteAttachedAnimator = true;
            var param = holder.AddComponent<ModularAvatarParameters>();
            param.parameters = parameters;
        }

        static void Titles(BuildContext ctx)
        {
            var root = ctx.AvatarRootObject;
            var avatar = root != null ? root.GetComponent<VRCAvatarDescriptor>() : null;
            if (avatar == null) return;
            var titles = root.GetComponentsInChildren<MacaronMenuTitle>(true);
            if (titles.Length == 0) return;
            var model = new MSModel(avatar);
            foreach (var t in titles)
            {
                if (!t.enabled || !t.gameObject.activeInHierarchy || !t.titleEnabled || string.IsNullOrEmpty(t.text)) continue;
                MSPage page = null;
                var owner = t.GetComponent<ModularAvatarMenuItem>();
                if (owner == null) page = model.root;
                else
                    foreach (var kv in model.pages)
                        if (kv.Value.owner == owner) { page = kv.Value; break; }
                if (page == null) continue;
                var first = page.SplitPages()[0];
                int index = t.slotOverride >= 0 ? t.slotOverride : MSModel.BottomSlot(first.Count);
                if (index < 0 || index >= first.Count) continue;
                var slot = first[index];
                if (slot.kind != MSSlotKind.MenuItem || slot.item == null)
                {
                    Debug.LogWarning("[lilMCR Menu Studio] " + t.name + ": the control below the center comes from a menu asset; the title was skipped.");
                    continue;
                }
                var item = slot.item;
                string own = string.IsNullOrEmpty(item.label) ? item.gameObject.name : item.label;
                item.label = own + "\n" + MSModel.TitleText(t);
            }
        }
    }
}
