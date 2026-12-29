#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Contact.Components;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// Breast profile of Skin Press, requested by lilMCR Soft Physics through MacaronIndentBridge. Works on the build copy:
    /// a material without Skin Press gets it on the breasts only, one that uses it keeps its settings everywhere else.
    /// A plain lilToon material is moved to the lilMCR shader for that, with all other lilMCR effects off.
    /// </summary>
    internal static class MacaronIndentBreast
    {
        const string PropEnable = "_MCR_IndentEnable";
        const string PropMode = "_MCR_IndentBreastMode";
        const float ModeOnly = 1f, ModeProfile = 2f;
        // How much of its step back from the camera a material makes under clothes. What is under two layers goes further than the
        // one between them, so the order stays.
        const float StepOfSkin = 1f, StepOfClothes = 0.2f;

        [InitializeOnLoadMethod]
        static void Register()
        {
            MacaronIndentBridge.SupportsBreastPress = Supports;
            MacaronIndentBridge.ApplyBreastPress = Prepare;
            MacaronIndentBridge.PrepareBreastPreview = Preview;
            MacaronIndentBridge.SetBreastLook = Look;
        }

        // The materials with the breast profile were made for this copy by Prepare, so they can be changed in place.
        static List<Mesh> Preview(Animator animator, IReadOnlyList<Renderer> renderers)
        {
            var made = new List<Mesh>();
            Dictionary<Renderer, SmoothNormalBaker.Cover[]> layers = MacaronIndentLayers.Measure(animator.gameObject);
            Dictionary<Renderer, float[]> shares = MacaronIndentShares.Measure(animator.gameObject);
            foreach (Renderer r in renderers)
            {
                foreach (Material m in r.sharedMaterials) Divide(m);
                var skin = r as SkinnedMeshRenderer;
                if (skin == null || skin.sharedMesh == null) continue;
                Mesh baked = SmoothNormalBaker.BakeSmoothNormalsAndHandMask(skin.sharedMesh, skin, animator, true, true,
                    layers.TryGetValue(r, out SmoothNormalBaker.Cover[] covers) ? covers : null, shares.TryGetValue(r, out float[] own) ? own : null);
                if (baked == null) continue;
                made.Add(baked);
                skin.sharedMesh = baked;
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast)) m.SetFloat("_MCR_IndentUV6Ready", 1f);
            }
            return made;
        }

        static void Look(Material m, MacaronBreastLook look)
        {
            Color Of(Color? wanted, string color, string strength)
            {
                if (wanted.HasValue) return wanted.Value;
                Color own = m.GetColor(color);
                own.a = Mathf.Clamp01(own.a) * Mathf.Clamp01(m.GetFloat(strength));
                return own;
            }
            m.SetFloat("_MCR_IndentBreastSoftness", look.softness);
            m.SetFloat("_MCR_IndentBreastBulge", look.bulge);
            m.SetColor("_MCR_IndentBreastTint", Of(look.tint, "_MCR_IndentTintColor", "_MCR_IndentTintStrength"));
            m.SetColor("_MCR_IndentBreastCrease", Of(look.crease, "_MCR_IndentCreaseColor", "_MCR_IndentCreaseStrength"));
            m.SetColor("_MCR_IndentBreastShadow", Of(look.shadow, "_MCR_IndentShadowColor", "_MCR_IndentShadowIntensity"));
            m.SetVector("_MCR_IndentBreastLook", new Vector4(look.shadowRange ?? m.GetFloat("_MCR_IndentShadowSoftness"),
                look.shadowSoftness ?? m.GetFloat("_MCR_IndentShadowFalloff"), look.normals ?? m.GetFloat("_MCR_IndentNormalStrength"), look.yields));
            float step = m.GetVector("_MCR_IndentBreastFrame").w;
            m.SetVector("_MCR_IndentBreastFrame", new Vector4(look.frame.x, look.frame.y, look.frame.z, step));
            m.SetTexture("_MCR_IndentBreastShape", look.shape);
        }

        // In a build the main pass changes the shader, once Avatar Optimizer is through.
        static void Divide(Material m)
        {
            if (m == null || !m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast) || !MacaronIndentTessellation.GetMaterialTessEnabled(m)) return;
            if (MacaronIndentTessellation.CanUpgradeOrConfigureTessellation(UnityEditor.EditorUserBuildSettings.activeBuildTarget, true, true, m.shader, null, out Shader shader, out bool already))
                MacaronIndentTessellation.ApplyTessellationToClone(m, shader, already, true, false,
                    MacaronIndentTessellation.GetMaterialTessMaxFactor(m), MacaronIndentTessellation.GetMaterialTessTargetEdge(m));
        }

        /// <summary>Skin Press works on the breasts and nowhere else on this material, and only that divides its triangles.</summary>
        internal static bool OnlyBreasts(Material m)
        {
            return m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast) && m.GetFloat(PropMode) < 1.5f
                && (MacaronIndentTessellation.GetMaterialTessMode(m) > 0.5f || m.shader.name.IndexOf("Tessellation", StringComparison.OrdinalIgnoreCase) < 0);
        }

        static bool Uses(Material m)
        {
            return m.GetFloat(PropEnable) > 0.5f || m.IsKeywordEnabled(MacaronCore.KeywordIndent);
        }

        internal static bool Supports(Material m)
        {
            if (m == null || m.shader == null) return false;
            bool lilMcr = MacaronCore.IsMacaronMaterial(m);
            Shader shader = lilMcr ? m.shader : MacaronConverter.ShaderForLilToon(m);
            if (shader == null || shader.FindPropertyIndex(PropMode) < 0 || shader.FindPropertyIndex(PropEnable) < 0) return false;
            // These lilToon families are compiled without Skin Press.
            string name = shader.name;
            if (name.IndexOf("Lite", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("FakeShadow", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (!lilMcr || Uses(m)) return true;     // a plain copy uses no other textures
            // Turning it on must not push the material over the texture limit.
            var probe = new Material(m);
            probe.SetFloat(PropEnable, 1f);
            bool fits = !MacaronCore.Exceeds64TextureBudget(probe);
            UnityEngine.Object.DestroyImmediate(probe);
            return fits;
        }

        internal static float Prepare(MacaronBreastPress request)
        {
            GameObject avatar = request.avatar;
            // Skin Press can be switched per mesh on its component while the material says something else. Settle that first:
            // below, a material that says "off" gets the effect on the breasts only.
            var wanted = new HashSet<(Renderer, int)>();
            foreach (KeyValuePair<Renderer, int> slot in request.slots) wanted.Add((slot.Key, slot.Value));
            MacaronIndentPlugin.ApplyMaterialSlots(avatar, request.isTemporary, request.save, wanted);

            var copies = new Dictionary<Material, Material>();
            // Clothes that share a material with the skin count as skin.
            var ofSkin = new HashSet<Material>();
            void Step(Material copy, Renderer r)
            {
                if (r == request.skin) ofSkin.Add(copy);
                Vector4 frame = copy.GetVector("_MCR_IndentBreastFrame");
                frame.w = ofSkin.Contains(copy) ? StepOfSkin : StepOfClothes;
                copy.SetVector("_MCR_IndentBreastFrame", frame);
            }
            Material Convert(Material source)
            {
                if (copies.TryGetValue(source, out Material copy)) return copy;
                if (!Supports(source)) return copies[source] = null;
                bool lilMcr = MacaronCore.IsMacaronMaterial(source);
                copy = lilMcr ? new Material(source) : MacaronConverter.PlainCopy(source);
                if (copy == null) return copies[source] = null;
                copy.name = source.name + "_MCR_Breast";
                if (copy.isVariant) copy.parent = null;
                bool uses = lilMcr && Uses(source);
                copy.SetFloat(PropMode, uses ? ModeProfile : ModeOnly);
                copy.SetFloat("_MCR_IndentBreastDepth", request.depth);
                Look(copy, request.look);
                // One that the user has already set up keeps its numbers.
                if (request.divide && !MacaronIndentTessellation.GetMaterialTessEnabled(copy))
                {
                    copy.SetFloat(MacaronIndent.PropTessEnable, 1f);
                    copy.SetFloat(MacaronIndent.PropTessMaxFactor, MacaronIndent.DefaultTessMaxFactor);
                    copy.SetFloat(MacaronIndent.PropTessTargetEdge, MacaronIndent.DefaultTessTargetEdge);
                }
                if (!uses) copy.SetFloat(PropEnable, 1f);
                if (lilMcr && !uses)
                {
                    // The mask was left over from an earlier use of Skin Press; with the effect off nobody could see it.
                    // A material that is only off on this mesh still uses its mask elsewhere, so that one is current.
                    if (!Uses(MacaronBuildMaterialMap.ResolveOriginal(avatar, source)))
                    {
                        copy.SetFloat("_MCR_IndentMaskAmount", 0f);
                        copy.SetFloat("_MCR_IndentSoftMask", 0f);
                    }
                    else if (copy.GetTexture("_MCR_IndentMask") != null) copy.EnableKeyword(MacaronCore.KeywordMasks);
                }
                copy.EnableKeyword(MacaronCore.KeywordIndent);
                copy.EnableKeyword(MacaronCore.KeywordIndentBreast);
                request.save(copy);
                MacaronBuildMaterialMap.RecordClone(avatar, source, copy);
                return copies[source] = copy;
            }

            var done = new HashSet<(Renderer, int)>();
            var targets = new List<Renderer>();
            foreach (KeyValuePair<Renderer, int> slot in request.slots)
            {
                Material[] materials = slot.Key.sharedMaterials;
                if (slot.Value >= materials.Length || materials[slot.Value] == null) continue;
                Material copy = Convert(materials[slot.Value]);
                if (copy == null) continue;
                Step(copy, slot.Key);
                materials[slot.Value] = copy;
                slot.Key.sharedMaterials = materials;
                done.Add((slot.Key, slot.Value));
                if (!targets.Contains(slot.Key)) targets.Add(slot.Key);
            }
            if (targets.Count == 0) return 0f;
            ConvertSwaps(request, done, Convert, Step);
            // A material that cannot take part stays as it is. The others then only keep to their own side, without giving way or
            // coming out, and the wall in the middle stops the breasts where they touch.
            bool all = true;
            foreach (Material copy in copies.Values) all &= copy != null;
            float press = all ? request.press : 0f;
            foreach (Material copy in copies.Values)
            {
                if (copy == null) continue;
                copy.SetFloat("_MCR_IndentBreastPress", Mathf.Max(press, MacaronBreastPress.LeastPress));
                if (all) continue;
                Vector4 look = copy.GetVector("_MCR_IndentBreastLook");
                look.w = 0f;
                copy.SetVector("_MCR_IndentBreastLook", look);
            }
            Cover(avatar, targets);
            return press;
        }

        // Outfit animations that put another material into the slot.
        static void ConvertSwaps(MacaronBreastPress request, HashSet<(Renderer, int)> slots, Func<Material, Material> convert,
            Action<Material, Renderer> step)
        {
            var session = new MacaronBuildClipUtility.BuildClipSession(request.avatar, request.isTemporary, request.save);
            foreach (MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(request.avatar))
            {
                AnimationClip clip = scoped.Clip;
                Transform root = scoped.PathRoot != null ? scoped.PathRoot : request.avatar.transform;
                if (clip == null || root == null) continue;
                AnimationClip writable = null;
                foreach (EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    if (!typeof(Renderer).IsAssignableFrom(binding.type)
                        || !MacaronBuildClipUtility.TryParseMaterialSlotIndex(binding.propertyName, out int slot)) continue;
                    Transform t = string.IsNullOrEmpty(binding.path) ? root : root.Find(binding.path);
                    var r = t != null ? t.GetComponent(binding.type) as Renderer : null;
                    if (r == null || !slots.Contains((r, slot))) continue;
                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                    bool changed = false;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        var m = keys[i].value as Material;
                        if (m == null || m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast)) continue;
                        Material copy = convert(m);
                        if (copy == null) continue;
                        step(copy, r);
                        keys[i].value = copy;
                        changed = true;
                    }
                    if (!changed) continue;
                    if (writable == null) writable = session.GetWritableClip(clip, root);
                    AnimationUtility.SetObjectReferenceCurve(writable, binding, keys);
                }
            }
            session.CommitRebindings();
        }

        // The main Skin Press pass bakes normals and adds hand receivers for the targets of a component.
        static void Cover(GameObject avatar, List<Renderer> targets)
        {
            MacaronIndent owner = null;
            foreach (MacaronIndent c in avatar.GetComponentsInChildren<MacaronIndent>(true))
            {
                if (!c.enabled || !c.gameObject.activeInHierarchy) continue;
                if (c.autoDetectRenderers) return;
                if (owner == null) owner = c;
                if (c.targetRenderers != null) targets.RemoveAll(r => c.targetRenderers.Contains(r));
            }
            if (targets.Count == 0) return;
            if (owner == null)
            {
                var go = new GameObject(MacaronIndent.ObjectName);
                go.transform.SetParent(avatar.transform, false);
                owner = go.AddComponent<MacaronIndent>();
                owner.allowSelf = owner.allowOthers = true;
                owner.installMenu = false;
            }
            if (owner.targetRenderers == null) owner.targetRenderers = new List<Renderer>();
            owner.targetRenderers.AddRange(targets);
        }

        /// <summary>
        /// One receiver per four meshes tells their materials where the two breasts and the arms near them are. Only this avatar's own senders count.
        /// Runs after Avatar Optimizer, when the meshes are final.
        /// </summary>
        internal static void CreateReceivers(GameObject avatar, List<Renderer> renderers)
        {
            VRCContactSender left = null, right = null;
            foreach (VRCContactSender s in avatar.GetComponentsInChildren<VRCContactSender>(true))
            {
                if (s.collisionTags == null) continue;
                if (s.collisionTags.Contains(MacaronBreastPress.TagLeft)) left = s;
                else if (s.collisionTags.Contains(MacaronBreastPress.TagRight)) right = s;
            }
            if (left == null || right == null) return;
            var used = new List<Renderer>();
            foreach (Renderer r in renderers)
                foreach (Material m in r != null ? r.sharedMaterials : Array.Empty<Material>())
                    if (m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast)) { used.Add(r); break; }
            if (used.Count == 0) return;

            Transform root = left.transform;
            while (root != null && !right.transform.IsChildOf(root)) root = root.parent;
            if (root == null) root = avatar.transform;
            float scale = Mathf.Max(1e-4f, Mathf.Abs(root.lossyScale.x));
            Vector3 l = left.transform.position, r2 = right.transform.position;
            // Its own transform tells the materials where the middle between both is and which way the chest faces.
            Vector3 middle = l + Mathf.Abs(left.transform.lossyScale.y) * left.transform.right;
            // The breasts with room to swing, and no more: an arm in range costs a little on every pixel of the skin.
            float reach = 0.5f * (r2 - l).magnitude + 1.6f * Mathf.Max(Mathf.Abs(left.transform.lossyScale.x), Mathf.Abs(right.transform.lossyScale.x));
            const int perReceiver = ContactReceiver.SHADER_MAX_UPDATED_RENDERERS;
            for (int start = 0; start < used.Count; start += perReceiver)
            {
                var go = new GameObject("MCR_SoftPair");
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(middle, left.transform.rotation);
                var rx = go.AddComponent<VRCContactReceiver>();
                rx.parameter = string.Empty;
                rx.separateShaderParameter = MacaronBreastPress.Parameter;
                rx.writeToMaterials = true;
                rx.writeToMaterialsContactTags = true;
                rx.receiverType = ContactReceiver.ReceiverType.Constant;
                rx.allowSelf = true;
                rx.allowOthers = false;
                rx.localOnly = false;
                rx.rootTransform = go.transform;
                rx.shapeType = ContactBase.ShapeType.Sphere;
                rx.position = Vector3.zero;
                rx.radius = Mathf.Min(3f, reach / scale);
                rx.collisionTags = new List<string> { MacaronBreastPress.TagLeft, MacaronBreastPress.TagRight, MacaronBreastPress.TagArm };
                rx.shaderTargetRenderers = used.GetRange(start, Math.Min(perReceiver, used.Count - start)).ToArray();
            }
        }
    }
}
#endif
