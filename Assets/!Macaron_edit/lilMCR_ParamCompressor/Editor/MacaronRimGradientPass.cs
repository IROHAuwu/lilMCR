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
    /// What depends on the size of the finished avatar (after Modular Avatar, Body Studio and Avatar Optimizer).
    /// Offset Rim height gradient:
    ///  - measures the avatar's height and the origin of every mesh again, as the build may have changed both, and gives
    ///    meshes with another origin their own copy of a shared material, also in the clips that swap materials;
    ///  - follows VRChat's avatar scaling. The object matrix of a skinned mesh carries no scale, so the shader gets it
    ///    from the built-in parameter ScaleFactor (no synced parameter).
    /// lilMCR PCSS light:
    ///  - gives materials whose light reach is too short for a skinned mesh of this avatar the right one;
    ///  - the light's range and the reach on skinned meshes follow ScaleFactor in the same layer. Unity scales neither.
    /// Does nothing when no material uses the gradient and the avatar has no PCSS light.
    /// </summary>
    public static class MacaronRimGradientPass
    {
        private const string LayerName = "lilMCR Offset Rim Scale";
        private const string ScaleParameter = "ScaleFactor";
        private const float ScaleMax = 1000f;     // a 1D blend between 0 and this is linear in ScaleFactor
        private const float SameHeight = 0.005f;  // origins closer than this (part of the body height) share a material

        private const string PcssLayerName = "lilMCR PCSS Scale";
        private const string PcssCookiePrefix = "lilMCR_PCSS_Cookie_";      // LilMCRPcssSetup
        private const string PcssHeadingName = "Heading";                   // LilMCRPcssSetup
        private const float PcssReachMargin = 0.75f;                        // LilMCRPcssSetup.ReachMargin
        private const string PropPcssReach = "_lilMCRPCSS_Reach";
        private const string RangeCurve = "m_Range", ReachCurve = "material." + PropPcssReach;
        private const string DefaultFxGuid = "d40be620cf6c698439a2f0a5144919fe";    // vrc_AvatarV3FaceLayer

        /// <summary>A value that is Value x ScaleFactor in VRChat.</summary>
        private struct Scaled { public EditorCurveBinding Binding; public float Value; }

        private static Scaled Follow(BuildContext ctx, Component target, string property, float value)
        {
            string path = AnimationUtility.CalculateTransformPath(target.transform, ctx.AvatarRootTransform);
            return new Scaled { Binding = EditorCurveBinding.FloatCurve(path, target.GetType(), property), Value = value };
        }

        private struct Measured { public Material Material; public Vector4 Body; public Vector3 Up; }

        public static void Execute(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            var rim = new List<Scaled>();
            var pcss = new List<Scaled>();
            try
            {
                foreach(Renderer r in Measure(ctx)) rim.Add(Follow(ctx, r, "material." + MacaronCore.PropRimScale, 1f));
            }
            catch(Exception e)
            {
                Debug.LogWarning("[lilMCR] Offset Rim gradient: " + e.Message);
            }
            try
            {
                pcss = MeasurePcss(ctx);
            }
            catch(Exception e)
            {
                Debug.LogWarning("[lilMCR PCSS] Avatar scale: " + e.Message);
            }
            try
            {
                if(rim.Count + pcss.Count > 0) AddScaleLayer(ctx, rim, pcss);
            }
            catch(Exception e)
            {
                Debug.LogWarning("[lilMCR] Avatar scale: " + e.Message);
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
            MeasureSwapped(ctx, skinned, written, bodyHeight);
            return skinned;
        }

        private static void MeasureSwapped(BuildContext ctx, List<Renderer> skinned, Dictionary<Material, List<Measured>> written, float bodyHeight)
        {
            var listed = new HashSet<Renderer>(skinned);
            ForEachSwapped(ctx, MacaronCore.UsesRimGradient, (r, source) =>
            {
                if(bodyHeight <= 0f) bodyHeight = MacaronUzumore.BodyHeight(ctx.AvatarRootObject);
                if(r is SkinnedMeshRenderer && listed.Add(r)) skinned.Add(r);
                return MaterialFor(ctx, r, source, bodyHeight, written);
            });
        }

        // The materials that clips put into a slot, including the worn one when a clip switches back to it. visit returns the
        // material that the clip shall use.
        private static void ForEachSwapped(BuildContext ctx, Predicate<Material> uses, Func<Renderer, Material, Material> visit)
        {
            GameObject avatar = ctx.AvatarRootObject;
            var session = new MacaronBuildClipUtility.BuildClipSession(avatar, o => ctx.IsTemporaryAsset(o), o => MacaronParamCompressorPass.SaveAsset(ctx, o));
            foreach(MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar))
            {
                AnimationClip writable = null;
                foreach(EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(scoped.Clip))
                {
                    int slot;
                    if(!typeof(Renderer).IsAssignableFrom(binding.type) || !MacaronBuildClipUtility.TryParseMaterialSlotIndex(binding.propertyName, out slot)) continue;
                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(scoped.Clip, binding);
                    if(keys == null || !Array.Exists(keys, k => uses(k.value as Material))) continue;
                    Transform t = Target(scoped, binding);
                    Renderer r = t != null ? t.GetComponent<Renderer>() : null;
                    if(!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;

                    bool changed = false;
                    for(int i = 0; i < keys.Length; i++)
                    {
                        var source = keys[i].value as Material;
                        if(!uses(source)) continue;
                        Material own = visit(r, source);
                        if(own == source) continue;
                        keys[i].value = own;
                        changed = true;
                    }
                    if(!changed) continue;
                    if(writable == null) writable = session.GetWritableClip(scoped.Clip, scoped.PathRoot);
                    AnimationUtility.SetObjectReferenceCurve(writable, binding, keys);
                }
            }
            session.CommitRebindings();
        }

        private static Transform Target(MacaronCore.ScopedAnimationClip scoped, EditorCurveBinding binding)
        {
            return string.IsNullOrEmpty(binding.path) ? scoped.PathRoot : scoped.PathRoot.Find(binding.path);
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

        //------------------------------------------------------------------------------------------
        // lilMCR PCSS light

        private static bool UsesPcss(Material m) { return m != null && m.HasProperty(PropPcssReach); }

        // Range of the light and reach of the skinned meshes that can draw its shadow, at the uploaded size. A MeshRenderer has
        // the scale in its object matrix: the shader scales the reach by itself there.
        private static List<Scaled> MeasurePcss(BuildContext ctx)
        {
            var result = new List<Scaled>();
            GameObject avatar = ctx.AvatarRootObject;
            // By the cookie, as a build tool may have moved or renamed the light.
            Light[] lights = Array.FindAll(avatar.GetComponentsInChildren<Light>(true),
                l => l.cookie != null && l.cookie.name.StartsWith(PcssCookiePrefix, StringComparison.Ordinal));
            if(lights.Length == 0) return result;

            bool used = false;
            float needed = 0f;
            var skinned = new List<Renderer>();
            var drawn = new Dictionary<Renderer, List<Material>>();
            Func<Renderer, Material, Material> note = (r, m) =>
            {
                used = true;
                if(!(r is SkinnedMeshRenderer)) return m;
                List<Material> materials;
                if(!drawn.TryGetValue(r, out materials))
                {
                    drawn[r] = materials = new List<Material>();
                    skinned.Add(r);
                    needed = Mathf.Max(needed, NeededReach((SkinnedMeshRenderer)r, lights));
                }
                if(!materials.Contains(m)) materials.Add(m);
                return m;
            };
            foreach(Renderer r in MacaronCore.AvatarRenderers(avatar))
                foreach(Material m in r.sharedMaterials)
                    if(UsesPcss(m)) note(r, m);
            ForEachSwapped(ctx, UsesPcss, note);
            if(!used) return result;

            Dictionary<Material, Material> raised = RaiseReach(ctx, skinned, drawn, needed);

            // Values that the avatar animates itself are left to it.
            var taken = new HashSet<(Transform, string)>();
            foreach(MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar))
                foreach(EditorCurveBinding binding in AnimationUtility.GetCurveBindings(scoped.Clip))
                    if(binding.propertyName == ReachCurve || (binding.propertyName == RangeCurve && binding.type == typeof(Light)))
                        taken.Add((Target(scoped, binding), binding.propertyName));

            foreach(Light l in lights)
                if(!taken.Contains((l.transform, RangeCurve))) result.Add(Follow(ctx, l, RangeCurve, l.range));
            foreach(Renderer r in skinned)
            {
                if(taken.Contains((r.transform, ReachCurve))) continue;
                float reach = 0f;
                foreach(Material m in drawn[r])
                {
                    Material own;
                    reach = Mathf.Max(reach, (raised.TryGetValue(m, out own) ? own : m).GetFloat(PropPcssReach));
                }
                result.Add(Follow(ctx, r, ReachCurve, reach));
            }
            return result;
        }

        // As LilMCRPcssSetup.EnsureRig: for every direction the menu can turn the light to.
        private static float NeededReach(SkinnedMeshRenderer r, Light[] lights)
        {
            Vector3 origin = (r.rootBone != null ? r.rootBone : r.transform).position;
            float distance = 0f;
            foreach(Light l in lights)
            {
                Vector3 light = l.transform.position;
                distance = Mathf.Max(distance, Vector3.Distance(origin, light));
                Transform heading = l.transform.parent != null ? l.transform.parent.parent : null;
                if(heading != null && heading.name == PcssHeadingName)
                    distance = Mathf.Max(distance, Vector3.Distance(origin, heading.position) + Vector3.Distance(heading.position, light));
            }
            return distance + PcssReachMargin;
        }

        // Materials set up by a version that divided the reach by the scale of the bones, or for other meshes. Returns the
        // material to use for each one that was too short; a reach that is long enough stays as it is.
        private static Dictionary<Material, Material> RaiseReach(BuildContext ctx, List<Renderer> skinned, Dictionary<Renderer, List<Material>> drawn, float needed)
        {
            GameObject avatar = ctx.AvatarRootObject;
            var raised = new Dictionary<Material, Material>();
            bool copied = false;
            foreach(Renderer r in skinned)
            {
                foreach(Material m in drawn[r])
                {
                    if(raised.ContainsKey(m) || m.GetFloat(PropPcssReach) >= needed * 0.999f) continue;
                    // IsTemporaryAsset is also true for a material that lives in the user's scene.
                    bool own = ctx.IsTemporaryAsset(m) && (EditorUtility.IsPersistent(m)
                        || MacaronBuildMaterialMap.ResolveOriginal(avatar, m) != m || ObjectRegistry.GetReference(m).Object != m);
                    Material target = own ? m : MacaronParamCompressorPass.CloneStandaloneForBuild(m);
                    if(target == null) continue;
                    if(!own)
                    {
                        MacaronParamCompressorPass.SaveAsset(ctx, target);
                        MacaronBuildMaterialMap.RecordClone(avatar, m, target);
                        copied = true;
                    }
                    target.SetFloat(PropPcssReach, needed);
                    EditorUtility.SetDirty(target);
                    raised[m] = target;
                }
            }
            if(!copied) return raised;

            Func<Renderer, Material, Material> replace = (r, m) =>
            {
                Material target;
                return raised.TryGetValue(m, out target) ? target : m;
            };
            foreach(Renderer r in MacaronCore.AvatarRenderers(avatar))
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for(int i = 0; i < mats.Length; i++)
                {
                    if(!UsesPcss(mats[i])) continue;
                    Material target = replace(r, mats[i]);
                    changed |= target != mats[i];
                    mats[i] = target;
                }
                if(changed) r.sharedMaterials = mats;
            }
            ForEachSwapped(ctx, UsesPcss, replace);
            return raised;
        }

        // An avatar without its own FX layer plays VRChat's default one: a copy of it, as NDMF makes for Modular Avatar.
        private static AnimatorController DefaultFx(BuildContext ctx, VRCAvatarDescriptor descriptor)
        {
            VRCAvatarDescriptor.CustomAnimLayer[] layers = descriptor.baseAnimationLayers;
            int i = layers != null ? Array.FindIndex(layers, l => l.type == VRCAvatarDescriptor.AnimLayerType.FX) : -1;
            if(i < 0 || (!layers[i].isDefault && layers[i].animatorController != null)) return null;

            var source = AssetDatabase.LoadAssetAtPath<AnimatorController>(AssetDatabase.GUIDToAssetPath(DefaultFxGuid));
            AnimatorController fx = source != null
                ? MacaronBuildClipUtility.CloneControllerStandalone(source, ctx.AvatarRootObject, o => MacaronParamCompressorPass.SaveAsset(ctx, o)) : null;
            if(fx == null)
            {
                fx = new AnimatorController { name = "FX" };
                MacaronParamCompressorPass.SaveAsset(ctx, fx);
            }
            layers[i].isDefault = false;
            layers[i].animatorController = fx;
            layers[i].mask = fx.layers.Length > 0 ? fx.layers[0].avatarMask : null;
            descriptor.baseAnimationLayers = layers;
            descriptor.customizeAnimationLayers = true;
            return fx;
        }

        //------------------------------------------------------------------------------------------

        private static void AddScaleLayer(BuildContext ctx, List<Scaled> rim, List<Scaled> pcss)
        {
            string layerName = rim.Count > 0 ? LayerName : PcssLayerName;
            VRCAvatarDescriptor descriptor = ctx.AvatarRootObject.GetComponent<VRCAvatarDescriptor>();
            AnimatorController fx = descriptor != null ? MacaronParamCompressorPass.WritableFx(ctx, descriptor) : null;
            if(fx == null && descriptor != null && pcss.Count > 0) fx = DefaultFx(ctx, descriptor);
            if(fx == null) return;      // no FX layer: everything keeps the size of the upload
            foreach(AnimatorControllerParameter p in fx.parameters)
                if(p.name == ScaleParameter && p.type != AnimatorControllerParameterType.Float) return;

            int on = 0, off = 0;
            foreach(AnimatorControllerLayer l in fx.layers) MacaronParamCompressorPass.CountWriteDefaults(l.stateMachine, ref on, ref off);
            MacaronParamCompressorPass.EnsureParam(fx, ScaleParameter, AnimatorControllerParameterType.Float, 1f);

            var tree = new BlendTree
            {
                name = layerName, blendType = BlendTreeType.Simple1D, blendParameter = ScaleParameter,
                useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy
            };
            MacaronParamCompressorPass.SaveAsset(ctx, tree);
            foreach(float scale in new[] { 0f, ScaleMax })
            {
                var clip = new AnimationClip { name = layerName + (scale > 0f ? " Max" : " 0") };
                foreach(List<Scaled> values in new[] { rim, pcss })
                    foreach(Scaled s in values)
                        AnimationUtility.SetEditorCurve(clip, s.Binding, AnimationCurve.Constant(0f, 1f / 60f, s.Value * scale));
                MacaronParamCompressorPass.SaveAsset(ctx, clip);
                tree.AddChild(clip, scale);
            }

            var machine = new AnimatorStateMachine { name = layerName, hideFlags = HideFlags.HideInHierarchy };
            MacaronParamCompressorPass.SaveAsset(ctx, machine);
            AnimatorState state = machine.AddState("Scale", new Vector3(250f, 0f));
            state.motion = tree;
            state.writeDefaultValues = on > off;
            machine.defaultState = state;
            fx.AddLayer(new AnimatorControllerLayer
            {
                name = fx.MakeUniqueLayerName(layerName), blendingMode = AnimatorLayerBlendingMode.Override, defaultWeight = 1f, stateMachine = machine
            });
        }
    }
}
