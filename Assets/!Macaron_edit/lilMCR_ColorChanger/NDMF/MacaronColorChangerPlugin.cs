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

            CCOutput.CollectAnimatedMaterialSets(
                avatar,
                out HashSet<Material> animatedDepth,
                out HashSet<Material> animatedIndent,
                out HashSet<Material> animatedOcc,
                out HashSet<Material> animatedSkin);
            ClipRemapState state = ctx.GetState<ClipRemapState>();

            foreach(var comp in comps)
            {
                if(comp == null || !comp.enabled || !comp.gameObject.activeInHierarchy) continue;
                using(var session = new CCSession())
                {
                    try
                    {
                        session.Analyze(comp.Scope, comp);
                        using(CCSession.Result result = session.Generate(comp))
                        {
                            var perSlot = result.perSlot.ToList();
                            var map = CCOutput.Persist(result, obj => AddToContainer(ctx, obj), animatedDepth, animatedIndent, animatedOcc, animatedSkin);
                            result.perSlot.Clear();
                            CCOutput.Assign(session.slots, map, perSlot, false);
                            MacaronBuildMaterialMap.RecordClones(avatar, map);
                            foreach(var p in perSlot)
                            {
                                if(p != null && p.original != null && p.material != null && p.material != p.original)
                                    MacaronBuildMaterialMap.RecordClone(avatar, p.original, p.material);
                            }
                            RecordRemaps(state, map, perSlot);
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

        static void RecordRemaps(ClipRemapState state, Dictionary<Material, Material> map, List<CCSession.SlotMaterial> perSlot)
        {
            if(map != null && map.Count > 0)
            {
                foreach(Material k in state.GlobalRemap.Keys.ToList())
                {
                    Material cur = state.GlobalRemap[k];
                    if(cur != null && map.TryGetValue(cur, out Material next))
                        state.GlobalRemap[k] = next;
                }
                for(int i = 0; i < state.SlotRemap.Count; i++)
                {
                    CCOutput.SlotClipRemap prev = state.SlotRemap[i];
                    if(prev.recolored != null && map.TryGetValue(prev.recolored, out Material next))
                    {
                        prev.recolored = next;
                        state.SlotRemap[i] = prev;
                    }
                }
                foreach(var kv in map)
                {
                    if(kv.Key != null && kv.Value != null && kv.Value != kv.Key)
                        state.GlobalRemap[kv.Key] = kv.Value;
                }
            }
            if(perSlot != null)
            {
                foreach(var p in perSlot)
                {
                    if(p == null || p.renderer == null || p.original == null || p.material == null || p.material == p.original) continue;
                    bool updated = false;
                    for(int i = 0; i < state.SlotRemap.Count; i++)
                    {
                        CCOutput.SlotClipRemap prev = state.SlotRemap[i];
                        if(prev.renderer == p.renderer && prev.slotIndex == p.index && prev.recolored == p.original)
                        {
                            prev.recolored = p.material;
                            state.SlotRemap[i] = prev;
                            updated = true;
                        }
                    }
                    if(!updated)
                    {
                        state.SlotRemap.Add(new CCOutput.SlotClipRemap
                        {
                            renderer = p.renderer,
                            slotIndex = p.index,
                            original = p.original,
                            recolored = p.material
                        });
                    }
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
