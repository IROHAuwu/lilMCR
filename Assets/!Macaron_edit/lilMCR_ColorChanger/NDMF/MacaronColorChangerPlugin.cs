using System.Linq;
using nadena.dev.ndmf;
using UnityEngine;

[assembly: ExportsPlugin(typeof(liltoon_MCR.ColorChanger.MacaronColorChangerPlugin))]

namespace liltoon_MCR.ColorChanger
{
    public class MacaronColorChangerPlugin : Plugin<MacaronColorChangerPlugin>
    {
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
        }

        static void Execute(BuildContext ctx)
        {
            GameObject avatar = ctx.AvatarRootObject;

            // A window preview left on the avatar must not reach the build: put the original materials back first.
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                Material[] current = r.sharedMaterials;
                Material[] restored = System.Array.ConvertAll<Material, Material>(current, CCPreview.OriginalOf);
                if(!restored.SequenceEqual(current)) r.sharedMaterials = restored;
            }

            var comps = avatar.GetComponentsInChildren<MacaronColorChanger>(true).ToList();
            foreach(var comp in comps)
            {
                if(comp == null) continue;
                using(var session = new CCSession())
                {
                    try
                    {
                        session.Analyze(comp.Scope, comp);
                        CCSession.Result result = session.Generate(comp);
                        var perSlot = result.perSlot.ToList();
                        var map = CCOutput.Persist(result, obj => AddToContainer(ctx, obj));
                        result.perSlot.Clear();
                        CCOutput.Assign(session.slots, map, perSlot, false);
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

        static void AddToContainer(BuildContext ctx, Object obj)
        {
            if(obj == null) return;
            ctx.AssetSaver.SaveAsset(obj);
        }
    }
}
