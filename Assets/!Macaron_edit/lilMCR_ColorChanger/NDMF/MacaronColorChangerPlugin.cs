using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using UnityEngine;

[assembly: ExportsPlugin(typeof(liltoon_MCR.ColorChanger.MacaronColorChangerPlugin))]

namespace liltoon_MCR.ColorChanger
{
    public class MacaronColorChangerPlugin : Plugin<MacaronColorChangerPlugin>
    {
        private sealed class ClipRemapState
        {
            public readonly Dictionary<Material, Material> GlobalRemap = new Dictionary<Material, Material>();
            public readonly List<CCOutput.SlotClipRemap> SlotRemap = new List<CCOutput.SlotClipRemap>();
        }

        public override string QualifiedName => "liltoon_MCR.color-changer";
        public override string DisplayName => "lilMCR Color Changer";

        protected override void Configure()
        {
            InPhase(BuildPhase.Resolving)
                .BeforePlugin("nadena.dev.modular-avatar")
                .BeforePlugin("meltzzz.morphia")
                .BeforePlugin("jp.lilxyzw.lilycalinventory")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR Color Changer", ctx => Execute(ctx));

            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .BeforePlugin("macaron.lilmcr-hair")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR Color Changer: remap animation clips", ctx => RemapClips(ctx));
        }

        static void Execute(BuildContext ctx)
        {
            GameObject avatar = ctx.AvatarRootObject;

            // A window preview left on the avatar must not reach the build: put the original materials back first.
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                Material[] current = r.sharedMaterials;
                Material[] restored = System.Array.ConvertAll<Material, Material>(current, MacaronCore.UnwrapPreviewMaterial);
                if(!restored.SequenceEqual(current)) r.sharedMaterials = restored;
            }

            var comps = avatar.GetComponentsInChildren<MacaronColorChanger>(true).ToList();
            if(comps.Count == 0) return;

            MacaronCore.AnimatedMaterials animated = MacaronCore.CollectAnimatedMaterials(avatar);
            ClipRemapState state = ctx.GetState<ClipRemapState>();

            foreach(var comp in comps)
            {
                if(comp == null || !comp.enabled || SwitchedOff(comp)) continue;
                // A component copied to another avatar still names the first one, which is no build copy.
                if(!comp.Scope.transform.IsChildOf(avatar.transform))
                {
                    Debug.LogWarning("[lilMCR Color Changer] " + comp.name + ": " + CCText.T(CCText.OtherAvatar), comp);
                    continue;
                }
                using(var session = new CCSession())
                {
                    try
                    {
                        session.Analyze(comp.Scope, comp);
                        using(CCSession.Result result = session.Generate(comp))
                        {
                            var perSlot = result.perSlot.ToList();
                            var map = CCOutput.Persist(result, obj => AddToContainer(ctx, obj), animated);
                            result.perSlot.Clear();
                            CCOutput.Assign(session.slots, map, perSlot, false);
                            MacaronBuildMaterialMap.RecordClones(avatar, map);
                            foreach(var p in perSlot)
                            {
                                if(p != null && p.original != null && p.material != null && p.material != p.original)
                                    MacaronBuildMaterialMap.RecordClone(avatar, p.original, p.material);
                            }
                            RecordRemaps(state, session.slots, map, perSlot);
                        }
                    }
                    catch(System.Exception e)
                    {
                        Debug.LogError("[lilMCR Color Changer] " + comp.name + ": " + e);
                    }
                }
            }
            foreach(var comp in comps)
            {
                if(comp == null) continue;
                GameObject go = comp.gameObject;
                bool holderOnly = comp.Scope != go && go.name != "lilMCR" && go.transform.childCount == 0 && go.GetComponents<Component>().Length == 2;
                Object.DestroyImmediate(comp);
                if(holderOnly) Object.DestroyImmediate(go);
            }
        }

        // Off = the component's object, or one between it and its target, is inactive. A target that starts hidden (an outfit
        // for a menu toggle) is still recolored.
        internal static bool SwitchedOff(MacaronColorChanger comp)
        {
            Transform target = comp.Scope.transform;
            if(!comp.transform.IsChildOf(target)) return !comp.gameObject.activeInHierarchy;
            for(Transform t = comp.transform; t != null && t != target; t = t.parent) if(!t.gameObject.activeSelf) return true;
            return false;
        }

        // earlier: how many entries other components left. This component's own clones are new, so none of its entries can be an original here.
        static void RecordSlotRemap(ClipRemapState state, int earlier, Renderer renderer, int slotIndex, Material original, Material recolored)
        {
            if(renderer == null || slotIndex < 0 || original == null || recolored == null || recolored == original) return;
            bool updated = false;
            for(int i = 0; i < earlier; i++)
            {
                CCOutput.SlotClipRemap prev = state.SlotRemap[i];
                if(prev.renderer == renderer && prev.slotIndex == slotIndex && prev.recolored == original)
                {
                    prev.recolored = recolored;
                    state.SlotRemap[i] = prev;
                    updated = true;
                }
            }
            if(!updated)
            {
                state.SlotRemap.Add(new CCOutput.SlotClipRemap
                {
                    renderer = renderer,
                    slotIndex = slotIndex,
                    original = original,
                    recolored = recolored
                });
            }
        }

        static void RecordRemaps(ClipRemapState state, List<CCSlot> slots, Dictionary<Material, Material> map, List<CCSession.SlotMaterial> perSlot)
        {
            int earlier = state.SlotRemap.Count;
            if(slots != null && map != null && map.Count > 0)
            {
                var seen = new HashSet<(Renderer, int)>();
                foreach(var s in slots)
                {
                    if(s == null || s.renderer == null || s.submesh < 0 || !seen.Add((s.renderer, s.submesh))) continue;
                    foreach(var kv in map)
                    {
                        if(kv.Key != null && kv.Value != null && kv.Value != kv.Key)
                            RecordSlotRemap(state, earlier, s.renderer, s.submesh, kv.Key, kv.Value);
                    }
                }
            }
            if(perSlot != null)
            {
                foreach(var p in perSlot)
                {
                    if(p == null) continue;
                    RecordSlotRemap(state, earlier, p.renderer, p.index, p.original, p.material);
                }
            }
        }

        static void RemapClips(BuildContext ctx)
        {
            ClipRemapState state = ctx.GetState<ClipRemapState>();
            if(state.GlobalRemap.Count == 0 && state.SlotRemap.Count == 0) return;
            CCOutput.RemapBuildClips(
                ctx.AvatarRootObject,
                state.GlobalRemap,
                state.SlotRemap,
                obj => ctx.IsTemporaryAsset(obj),
                obj => AddToContainer(ctx, obj));
        }

        static void AddToContainer(BuildContext ctx, Object obj)
        {
            if(obj == null) return;
            ctx.AssetSaver.SaveAsset(obj);
        }
    }
}
