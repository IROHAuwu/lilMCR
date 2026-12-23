using System;
using System.Collections.Generic;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace liltoon_MCR
{
    /// <summary>
    /// Offset Rim height gradient on the finished avatar (after Modular Avatar, Body Studio and Avatar Optimizer):
    ///  - measures the avatar's height and the origin of every mesh again, as the build may have changed both, and gives
    ///    meshes with another origin their own copy of a shared material;
    ///  - follows VRChat's avatar scaling. The object matrix of a skinned mesh carries no scale, so the shader gets it
    ///    from the built-in parameter ScaleFactor (no synced parameter).
    /// Does nothing when no material uses the gradient.
    /// </summary>
    public static class MacaronRimGradientPass
    {
        private const string LayerName = "lilMCR Offset Rim Scale";
        private const string ScaleParameter = "ScaleFactor";
        private const float ScaleMax = 1000f;     // a 1D blend between 0 and this is linear in ScaleFactor
        private const float SameHeight = 0.005f;  // origins closer than this (part of the body height) share a material

        private struct Measured { public Material Material; public Vector4 Body; public Vector3 Up; }

        public static void Execute(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            try
            {
                List<Renderer> skinned = Measure(ctx);
                if(skinned.Count > 0) AddScaleLayer(ctx, skinned);
            }
            catch(Exception e)
            {
                Debug.LogWarning("[lilMCR] Offset Rim gradient: " + e.Message);
            }
        }

        // Returns the skinned renderers that draw the gradient.
        private static List<Renderer> Measure(BuildContext ctx)
        {
            GameObject avatar = ctx.AvatarRootObject;
            var skinned = new List<Renderer>();
            var written = new Dictionary<Material, List<Measured>>();
            float bodyHeight = 0f;
            foreach(Renderer r in MacaronCore.AvatarRenderers(avatar))
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false, uses = false;
                for(int i = 0; i < mats.Length; i++)
                {
                    Material source = mats[i];
                    if(!MacaronCore.UsesRimGradient(source)) continue;
                    uses = true;
                    if(bodyHeight <= 0f) bodyHeight = MacaronUzumore.BodyHeight(avatar);
                    Material own = MaterialFor(ctx, r, source, bodyHeight, written);
                    if(own == null || own == source) continue;
                    mats[i] = own;
                    changed = true;
                }
                if(changed) r.sharedMaterials = mats;
                if(uses && r is SkinnedMeshRenderer) skinned.Add(r);
            }
            return skinned;
        }

        private static Material MaterialFor(BuildContext ctx, Renderer r, Material source, float bodyHeight, Dictionary<Material, List<Measured>> written)
        {
            Transform root = ctx.AvatarRootTransform;
            Vector3 x, up, z;
            MacaronCore.ComputeAvatarBasis(r, root, out x, out up, out z);
            Vector4 body = MacaronCore.ComputeRimBody(r, root, up, bodyHeight);

            List<Measured> versions;
            if(!written.TryGetValue(source, out versions)) written[source] = versions = new List<Measured>();
            foreach(Measured v in versions)
            {
                if(Mathf.Abs(v.Body.x - body.x) <= 0.01f * body.x && Mathf.Abs(v.Body.y - body.y) <= SameHeight && Vector3.Dot(v.Up, up) > 0.9999f)
                    return v.Material;
            }

            // The first mesh keeps the build's own material; a file of the project is never changed.
            Material target = source;
            if(versions.Count > 0 || (EditorUtility.IsPersistent(source) && !ctx.IsTemporaryAsset(source)))
            {
                target = MacaronParamCompressorPass.CloneStandaloneForBuild(source);
                if(target == null) return source;
                MacaronParamCompressorPass.SaveAsset(ctx, target);
                MacaronBuildMaterialMap.RecordClone(ctx.AvatarRootObject, source, target);
            }
            MacaronCore.WriteAvatarBasis(target, r, root, bodyHeight);
            versions.Add(new Measured { Material = target, Body = body, Up = up });
            return target;
        }

        private static void AddScaleLayer(BuildContext ctx, List<Renderer> renderers)
        {
            VRCAvatarDescriptor descriptor = ctx.AvatarRootObject.GetComponent<VRCAvatarDescriptor>();
            AnimatorController fx = descriptor != null ? MacaronParamCompressorPass.WritableFx(ctx, descriptor) : null;
            if(fx == null) return;      // no FX layer: the gradient keeps the size of the upload
            foreach(AnimatorControllerParameter p in fx.parameters)
                if(p.name == ScaleParameter && p.type != AnimatorControllerParameterType.Float) return;

            int on = 0, off = 0;
            foreach(AnimatorControllerLayer l in fx.layers) MacaronParamCompressorPass.CountWriteDefaults(l.stateMachine, ref on, ref off);
            MacaronParamCompressorPass.EnsureParam(fx, ScaleParameter, AnimatorControllerParameterType.Float, 1f);

            var tree = new BlendTree
            {
                name = LayerName, blendType = BlendTreeType.Simple1D, blendParameter = ScaleParameter,
                useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy
            };
            MacaronParamCompressorPass.SaveAsset(ctx, tree);
            foreach(float scale in new[] { 0f, ScaleMax })
            {
                var clip = new AnimationClip { name = LayerName + (scale > 0f ? " Max" : " 0") };
                foreach(Renderer r in renderers)
                {
                    string path = AnimationUtility.CalculateTransformPath(r.transform, ctx.AvatarRootTransform);
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), "material." + MacaronCore.PropRimScale),
                        AnimationCurve.Constant(0f, 1f / 60f, scale));
                }
                MacaronParamCompressorPass.SaveAsset(ctx, clip);
                tree.AddChild(clip, scale);
            }

            var machine = new AnimatorStateMachine { name = LayerName, hideFlags = HideFlags.HideInHierarchy };
            MacaronParamCompressorPass.SaveAsset(ctx, machine);
            AnimatorState state = machine.AddState("Scale", new Vector3(250f, 0f));
            state.motion = tree;
            state.writeDefaultValues = on > off;
            machine.defaultState = state;
            fx.AddLayer(new AnimatorControllerLayer
            {
                name = fx.MakeUniqueLayerName(LayerName), blendingMode = AnimatorLayerBlendingMode.Override, defaultWeight = 1f, stateMachine = machine
            });
        }
    }
}
