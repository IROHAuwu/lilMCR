using System.Collections.Generic;
using System.Collections.Immutable;
using lilMCR.MenuStudio;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using UnityEditor.Animations;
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
            // before and after modular-avatar in Transforming. Its menu is made in the first of them, which already runs
            // before this one: NDMF orders passes without a constraint by the plugin's type name.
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
            var controller = MSAnim.BuildController(root, generated, parameters, RenamedParameters(ctx));
            if (controller == null) return;
            foreach (var o in generated)
                if (o != null) ctx.AssetSaver.SaveAsset(o);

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

        /// <summary>The names the menu items' parameters have in the finished avatar (MA Parameters may rename them per accessory).</summary>
        static Dictionary<string, List<string>> RenamedParameters(BuildContext ctx)
        {
            var names = new Dictionary<string, List<string>>();
            if (ctx.AvatarRootObject.GetComponentInChildren<MacaronMenuSnapshot>(true) == null) return names;
            var info = ParameterInfo.ForContext(ctx);
            foreach (var item in ctx.AvatarRootObject.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                string raw = MSEdit.ParamOf(item);
                if (raw.Length == 0) continue;
                string final = info.GetParameterRemappingsAt(item.gameObject).TryGetValue((ParameterNamespace.Animator, raw), out var map)
                    ? map.ParameterName : raw;
                if (!names.TryGetValue(raw, out var list)) names[raw] = list = new List<string>();
                if (!list.Contains(final)) list.Add(final);
            }
            return names;
        }

        static void Titles(BuildContext ctx)
        {
            var root = ctx.AvatarRootObject;
            var avatar = root != null ? root.GetComponent<VRCAvatarDescriptor>() : null;
            if (avatar == null) return;
            var titles = root.GetComponentsInChildren<MacaronMenuTitle>(true);
            if (titles.Length == 0) return;
            // lilycalInventory's controls are in the menu asset by now, while its components stay until after MA.
            var model = new MSModel(avatar, true);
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

    [ParameterProviderFor(typeof(MacaronMenuRadial))]
    internal sealed class MenuRadialParameterProvider : IParameterProvider
    {
        private readonly MacaronMenuRadial _radial;

        public MenuRadialParameterProvider(MacaronMenuRadial radial)
        {
            _radial = radial;
        }

        public IEnumerable<ProvidedParameter> GetSuppliedParameters(BuildContext context = null)
        {
            if (_radial == null || !_radial.enabled || !_radial.gameObject.activeInHierarchy) yield break;
            if (string.IsNullOrEmpty(_radial.parameter) || _radial.drives.Count == 0) yield break;

            yield return new ProvidedParameter(
                _radial.parameter,
                ParameterNamespace.Animator,
                _radial,
                MenuStudioPlugin.Instance,
                AnimatorControllerParameterType.Float)
            {
                WantSynced = true,
                DefaultValue = _radial.defaultValue,
            };
        }

        public void RemapParameters(ref ImmutableDictionary<(ParameterNamespace, string), ParameterMapping> nameMap, BuildContext context = null)
        {
        }

        public void ObserveDependencies(ComputeContext context)
        {
            if (_radial != null) context.Observe(_radial);
        }
    }

    [ParameterProviderFor(typeof(MacaronMenuPuppet))]
    internal sealed class MenuPuppetParameterProvider : IParameterProvider
    {
        private readonly MacaronMenuPuppet _puppet;

        public MenuPuppetParameterProvider(MacaronMenuPuppet puppet)
        {
            _puppet = puppet;
        }

        public IEnumerable<ProvidedParameter> GetSuppliedParameters(BuildContext context = null)
        {
            if (_puppet == null || !_puppet.enabled || !_puppet.gameObject.activeInHierarchy) yield break;
            if (string.IsNullOrEmpty(_puppet.parameterX) || string.IsNullOrEmpty(_puppet.parameterY) || _puppet.drives.Count == 0) yield break;

            foreach (string name in new[] { _puppet.parameterX, _puppet.parameterY })
                yield return new ProvidedParameter(
                    name,
                    ParameterNamespace.Animator,
                    _puppet,
                    MenuStudioPlugin.Instance,
                    AnimatorControllerParameterType.Float)
                {
                    WantSynced = true,
                    DefaultValue = 0f,
                };
        }

        public void RemapParameters(ref ImmutableDictionary<(ParameterNamespace, string), ParameterMapping> nameMap, BuildContext context = null)
        {
        }

        public void ObserveDependencies(ComputeContext context)
        {
            if (_puppet != null) context.Observe(_puppet);
        }
    }

    [ParameterProviderFor(typeof(MacaronMenuCycle))]
    internal sealed class MenuCycleParameterProvider : IParameterProvider
    {
        private readonly MacaronMenuCycle _cycle;

        public MenuCycleParameterProvider(MacaronMenuCycle cycle)
        {
            _cycle = cycle;
        }

        public IEnumerable<ProvidedParameter> GetSuppliedParameters(BuildContext context = null)
        {
            if (_cycle == null || !_cycle.enabled || !_cycle.gameObject.activeInHierarchy) yield break;
            int n = _cycle.stateNames != null ? _cycle.stateNames.Count : 0;
            if (string.IsNullOrEmpty(_cycle.parameter) || n < 2) yield break;

            yield return new ProvidedParameter(
                _cycle.parameter,
                ParameterNamespace.Animator,
                _cycle,
                MenuStudioPlugin.Instance,
                AnimatorControllerParameterType.Int)
            {
                WantSynced = true,
                DefaultValue = 0f,
            };

            yield return new ProvidedParameter(
                _cycle.PressParameter,
                ParameterNamespace.Animator,
                _cycle,
                MenuStudioPlugin.Instance,
                AnimatorControllerParameterType.Bool)
            {
                WantSynced = false,
                DefaultValue = 0f,
            };
        }

        public void RemapParameters(ref ImmutableDictionary<(ParameterNamespace, string), ParameterMapping> nameMap, BuildContext context = null)
        {
        }

        public void ObserveDependencies(ComputeContext context)
        {
            if (_cycle != null) context.Observe(_cycle);
        }
    }

    [ParameterProviderFor(typeof(MacaronMenuSnapshot))]
    internal sealed class MenuSnapshotParameterProvider : IParameterProvider
    {
        private readonly MacaronMenuSnapshot _snapshot;

        public MenuSnapshotParameterProvider(MacaronMenuSnapshot snapshot)
        {
            _snapshot = snapshot;
        }

        public IEnumerable<ProvidedParameter> GetSuppliedParameters(BuildContext context = null)
        {
            if (_snapshot == null || !_snapshot.enabled || !_snapshot.gameObject.activeInHierarchy) yield break;
            if (string.IsNullOrEmpty(_snapshot.pressParameter) || _snapshot.values == null || _snapshot.values.Count == 0) yield break;

            yield return new ProvidedParameter(
                _snapshot.pressParameter,
                ParameterNamespace.Animator,
                _snapshot,
                MenuStudioPlugin.Instance,
                AnimatorControllerParameterType.Bool)
            {
                WantSynced = false,
                DefaultValue = 0f,
            };
        }

        public void RemapParameters(ref ImmutableDictionary<(ParameterNamespace, string), ParameterMapping> nameMap, BuildContext context = null)
        {
        }

        public void ObserveDependencies(ComputeContext context)
        {
            if (_snapshot != null) context.Observe(_snapshot);
        }
    }
}
