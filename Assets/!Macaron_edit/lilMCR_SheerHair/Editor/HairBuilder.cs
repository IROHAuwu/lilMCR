using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

[assembly: InternalsVisibleTo("lilMCR.SheerHair.NDMF")]

namespace Macaron.Hair
{
    /// <summary>Mesh and materials of one renderer, before or after the build.</summary>
    internal sealed class RendererState
    {
        public Mesh mesh;
        public Material[] materials;
        /// <summary>The mesh of the renderer before other tools worked on it. Null when not known.</summary>
        public Mesh before;
        public RendererState(Mesh mesh, Material[] materials) { this.mesh = mesh; this.materials = materials; }
    }

    internal static class HairInput
    {
        // A component copied to another avatar still points at the renderers of the first one. They are not part of this
        // avatar's build copy: writing to them would change the scene.
        public static bool OnAvatar(MacaronSheerHair s, Renderer r) { return r.transform.IsChildOf(OutermostAvatar(s.transform)); }

        static Transform OutermostAvatar(Transform t)
        {
            Transform avatar = null, animated = null;
            for (var p = t; p != null; p = p.parent)
            {
                if (p.GetComponent<Animator>()) animated = p;
                foreach (var c in p.GetComponents<Component>())
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") avatar = p;
            }
            return avatar ? avatar : animated ? animated : t.root;
        }

        public static IEnumerable<Renderer> Renderers(MacaronSheerHair s)
        {
            var set = new List<Renderer>();
            var root = OutermostAvatar(s.transform);
            if (s.face != null && s.face.transform.IsChildOf(root)) set.Add(s.face);
            if (s.hair != null)
                foreach (var h in s.hair)
                    if (h != null && h.renderer != null && h.renderer.transform.IsChildOf(root) && !set.Contains(h.renderer)) set.Add(h.renderer);
            return set;
        }

        public static Dictionary<Renderer, RendererState> FromRenderers(MacaronSheerHair s)
        {
            var d = new Dictionary<Renderer, RendererState>();
            foreach (var r in Renderers(s)) d[r] = new RendererState(HairBuilder.GetMesh(r), r.sharedMaterials);
            return d;
        }

        public static void Assign(Renderer r, RendererState state)
        {
            if (r is SkinnedMeshRenderer smr) smr.sharedMesh = state.mesh;
            else { var f = r.GetComponent<MeshFilter>(); if (f) f.sharedMesh = state.mesh; }
            r.sharedMaterials = state.materials;
        }
    }

    /// <summary>Last preview message per component, shown in the inspector.</summary>
    internal static class HairPreviewStatus
    {
        static readonly Dictionary<int, string> messages = new Dictionary<int, string>();
        static readonly Dictionary<int, ML.Language> languages = new Dictionary<int, ML.Language>();
        public static void Set(MacaronSheerHair s, string message)
        {
            if (s == null) return;
            if (message == null) messages.Remove(s.GetInstanceID()); else messages[s.GetInstanceID()] = message;
            languages[s.GetInstanceID()] = ML.Current;
        }
        public static string Get(MacaronSheerHair s)
        {
            if (s == null || !messages.TryGetValue(s.GetInstanceID(), out var m)) return null;
            // The language was changed after the preview wrote this text.
            if (languages[s.GetInstanceID()] != ML.Current) Set(s, m = HairBuildValidation.Problem(s) ?? m);
            return m;
        }
    }

    internal sealed class HairBuildResult
    {
        public readonly Dictionary<Renderer, RendererState> outputs = new Dictionary<Renderer, RendererState>();
        public readonly List<Object> created = new List<Object>();
        public readonly List<(Material source, Material clone)> materialClones = new List<(Material, Material)>();
        public readonly List<string> warnings = new List<string>();
        public string error;

        public void Destroy()
        {
            foreach (var o in created)
            {
                if (o is Mesh mesh) MacaronPreviewSlots.Remove(mesh);
                if (o != null && !EditorUtility.IsPersistent(o)) Object.DestroyImmediate(o);
            }
            created.Clear();
            materialClones.Clear();
        }
    }

    /// <summary>
    /// Builds the sheer hair and the fake shadow. Pure function of the settings and the input meshes /
    /// materials: the NDMF build pass and the NDMF preview both call it.
    ///
    /// Stencil bits: M marker (8), S sheer area (16), F shadow receiver (64), D already shaded (32),
    /// 1 / 2 sheer level; bit 128 (lilMCR World Shadow) is kept as the materials wrote it.
    ///
    /// Draw order (render queue, Qf = latest face queue involved, Qh = latest hair queue):
    ///   face                     receivers write M|F and clear S|D            (queue unchanged)
    ///   Qf+1  eye / brow mask    writes M|S|level                             (sheer only)
    ///   fake shadow              where M|F is set and D is not: multiply, flip D
    ///   hair                     skips M|S                                    (queue unchanged when possible)
    ///   translucent hair         over M|S|level, blended, flip S
    /// The shadow sits just before the hair when the hair already draws after the face, so the hair covers it
    /// with its real alpha. When hair and face share a queue, opaque / cutout hair keeps its queue: it clears F
    /// where it is drawn and the shadow is drawn after it. Only translucent hair in the face's queue is moved.
    /// </summary>
    internal static class HairBuilder
    {
        public const int BitMarker = 8, BitSee = 16, BitShaded = 32, BitFace = 64, BitWorldShadow = 128, LevelMask = 3;
        public const string MaskShaderName = "Hidden/Macaron/HairMask";
        public const string ShadowShaderName = "Hidden/Macaron/HairFakeShadow";
        public const string DepthShaderName = "Hidden/Macaron/HairDepth";
        const string EyeCapDepthShaderName = "Hidden/Macaron/EyeAOCapDepth";
        const int ForwardChannel = 7;


        public static bool IsLilToonMaterial(Material m)
        {
            return m != null && m.shader != null && m.HasProperty("_lilToonVersion") && m.HasProperty("_StencilRef");
        }

        public static bool IsFakeShadowMaterial(Material m)
        {
            return m != null && m.shader != null && m.shader.name.IndexOf("FakeShadow", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// True when the material has no enabled forward pass that renders into the main camera buffer
        /// (e.g. EyeAOCapDepth, which only has a ShadowCaster pass for the camera depth texture).
        /// </summary>
        internal static bool IsNonForwardDepthOnly(Material m)
        {
            if (m == null || m.shader == null) return false;
            var shader = m.shader;
            if (shader.name == EyeCapDepthShaderName) return true;
#if UNITY_2021_2_OR_NEWER
            int passCount = shader.passCount;
            if (passCount <= 0) return false;
            var lightModeTag = new ShaderTagId("LightMode");
            for (int i = 0; i < passCount; i++)
            {
                var tag = shader.FindPassTagValue(i, lightModeTag);
                // In Built-in RP Forward rendering, passes without a LightMode tag render in the main pass.
                if (tag == ShaderTagId.none) return false;
                string mode = tag.name;
                if (string.IsNullOrEmpty(mode)) return false;
                if ((mode.Equals("ForwardBase", StringComparison.OrdinalIgnoreCase)
                     || mode.Equals("ForwardAdd", StringComparison.OrdinalIgnoreCase)
                     || mode.Equals("Always", StringComparison.OrdinalIgnoreCase)
                     || mode.Equals("Vertex", StringComparison.OrdinalIgnoreCase)
                     || mode.Equals("VertexLM", StringComparison.OrdinalIgnoreCase)
                     || mode.Equals("VertexLMRGBM", StringComparison.OrdinalIgnoreCase))
                    && m.GetShaderPassEnabled(mode))
                {
                    return false;
                }
            }
            return true;
#else
            return m.FindPass("MACARON_EYE_AO_CAP") >= 0;
#endif
        }

        public static Mesh GetMesh(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            if (r is MeshRenderer) { var f = r.GetComponent<MeshFilter>(); return f ? f.sharedMesh : null; }
            return null;
        }

        public static Transform FindAvatarRoot(Transform t)
        {
            Transform found = null;
            for (var p = t; p != null; p = p.parent)
                foreach (var c in p.GetComponents<Component>())
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") found = p;
            if (found) return found;
            var animator = t.GetComponentInParent<Animator>();
            return animator ? animator.transform : t.root;
        }

        /// <summary>Records build-time material clones into MacaronBuildMaterialMap for downstream NDMF passes.</summary>
        internal static void RecordBuildClones(GameObject avatarRoot, HairBuildResult result)
        {
            if (avatarRoot == null || result == null || result.materialClones.Count == 0) return;
            for (int i = 0; i < result.materialClones.Count; i++)
            {
                var pair = result.materialClones[i];
                MacaronBuildMaterialMap.RecordClone(avatarRoot, pair.source, pair.clone);
            }
        }

        //------------------------------------------------------------------------------------------
        // Build

        /// <param name="input">Current state of every renderer the settings reference (keys are the settings' renderers).</param>
        /// <param name="isPluginBuild">True when called from the NDMF build pass (<c>HairPlugin.Apply</c>) so split-area animation clips are synced.</param>
        public static HairBuildResult Build(MacaronSheerHair s, IReadOnlyDictionary<Renderer, RendererState> input, bool isPluginBuild = false)
        {
            var result = new HairBuildResult();
            works.Clear();
            try { BuildInto(s, input, result, isPluginBuild); }
            catch { result.Destroy(); throw; }
            finally { works.Clear(); }
            return result;
        }

        sealed class Work
        {
            public Renderer renderer;
            public Mesh mesh;                       // writable copy
            public List<Material> materials;        // one per sub mesh
            public int originalSubMeshes;
        }

        static void BuildInto(MacaronSheerHair s, IReadOnlyDictionary<Renderer, RendererState> input, HairBuildResult result, bool isPluginBuild)
        {
            if (!HairBuildValidation.NeedsHair(s)) return;
            // Resolve slots before adopting a FakeShadow or cloning any mesh. An excluded
            // renderer must never reach Begin(), which removes the existing shadow.
            result.error = HairBuildValidation.Prepare(s, input, out var hairTargets, out var selection, result.warnings);
            if (result.error != null) return;
            var faceIn = input[s.face];
            var faceGeometry = faceIn.mesh;
            bool see = s.sheerBangs && selection.Count > 0;
            bool shadow = s.castShadow;

            var faceMats = PadMaterials(faceIn.materials, faceGeometry.subMeshCount);
            var look = ShadowLook.From(s);
            var receivers = new List<int>();

            // An avatar's own lilToon FakeShadow expects the hair to overwrite the face's stencil value with whatever
            // the hair material was set to; the sheer hair rewrites the hair's stencil settings, so that shadow
            // could show on the hair. It is drawn here instead, with its own color / texture / direction, on the
            // face materials that write its stencil value.
            bool adopted = false;
            if (see && !shadow)
            {
                var own = FindFakeShadow(hairTargets.Select(h => input[h.renderer]));
                if (own != null)
                {
                    look = ShadowLook.From(own, s.shadowUseHairAlpha);
                    for (int i = 0; i < faceGeometry.subMeshCount; i++)
                        if (HairBuildValidation.UsableSlot(faceIn, i) && WritesStencilFor(faceMats[i], own)) receivers.Add(i);
                    if (receivers.Count == 0)
                        for (int i = 0; i < faceGeometry.subMeshCount; i++)
                            if (s.IsReceiver(i) && HairBuildValidation.UsableSlot(faceIn, i)) receivers.Add(i);
                    shadow = adopted = receivers.Count > 0;
                }
            }

            // Face receivers (fake shadow)
            if (shadow && !adopted)
                for (int i = 0; i < faceGeometry.subMeshCount; i++)
                    if (s.IsReceiver(i) && HairBuildValidation.UsableSlot(faceIn, i)) receivers.Add(i);
            if (shadow && receivers.Count == 0) { result.warnings.Add(HT.T("假影：沒有勾選接收假影的臉部材質，假影未套用。")); shadow = false; }
            if (!see && !shadow) return;

            int qFace = 0;
            foreach (int i in receivers) if (!IsNonForwardDepthOnly(faceMats[i])) qFace = Math.Max(qFace, faceMats[i].renderQueue);
            if (see) foreach (var sel in selection) if (faceMats[sel.subMesh] != null && !IsNonForwardDepthOnly(faceMats[sel.subMesh])) qFace = Math.Max(qFace, faceMats[sel.subMesh].renderQueue);
            if (qFace <= 0) qFace = 2000;
            int qMask = qFace + 1;
            // The sheer mask has to draw between the face and the hair.
            int qHairFloor = see ? qMask + 1 : 0;

            // Where the shadow goes. Hair drawn after the shadow covers it with its real alpha, which is the best
            // look for translucent hair; hair drawn before it clears the receiver mark instead (exact for opaque /
            // cutout hair). So:
            //   - the hair already comes after the face (and mask): shadow just before the earliest hair;
            //   - otherwise, opaque / cutout hair: shadow after the hair, the hair clears the mark;
            //   - otherwise (translucent hair in the face's queue): the hair is moved after the shadow.
            var hairSlots = new List<Material>();
            foreach (var target in hairTargets)
            {
                var mats = input[target.renderer].materials ?? Array.Empty<Material>();
                for (int i = 0; i < mats.Length; i++)
                    if (target.Has(i)) hairSlots.Add(mats[i]);
            }
            int qHairMinSrc = hairSlots.Count > 0 ? hairSlots.Min(m => Math.Max(m.renderQueue, qHairFloor)) : qFace + 2;
            bool translucentHair = hairSlots.Any(m => IsSemiTransparent(m));
            int qShadowEarly = qHairMinSrc - 1;
            bool shadowBefore = shadow && qShadowEarly > Math.Max(qFace, see ? qMask : 0);
            bool shadowAfter = shadow && !shadowBefore && !translucentHair;
            if (shadow && !shadowBefore && !shadowAfter)
            {
                qHairFloor = Math.Max(qHairFloor, (see ? qMask : qFace) + 2);
                qShadowEarly = qHairFloor - 1;
                shadowBefore = true;
            }
            if (qHairFloor > 2500)
                result.warnings.Add(HT.F("臉部材質的 Render Queue 太大（{0}），頭髮需要排到 2500 之後，不會寫入深度貼圖（lilMCR 的 AO／接觸影可能變淡）。", qFace));

            var clones = new Dictionary<(Material, string), Material>();
            Material Cached(Material src, string role, Func<Material, Material> make)
            {
                if (!clones.TryGetValue((src, role), out var m))
                {
                    m = make(src);
                    if (m != null)
                    {
                        m.name = src.name + " (" + role + ")";
                        result.created.Add(m);
                        if (src != null && !ReferenceEquals(src, m)) result.materialClones.Add((src, m));
                    }
                    clones.Add((src, role), m);
                }
                return m;
            }

            // ---- Face
            var levels = Levels(s);
            var face = Begin(s.face, faceIn, result, shadow, false);
            foreach (int i in receivers)
            {
                var src = face.materials[i];
                if (!IsLilToonMaterial(src)) { result.warnings.Add(HT.F("假影：臉部材質 {0} 不是 lilToon／lilMCR，略過。", src.name)); continue; }
                bool noCS = s.receiverContactShadowOff && !adopted;
                face.materials[i] = Cached(src, noCS ? "Hair Receiver NoCS" : "Hair Receiver", m => MakeReceiver(m, noCS));
            }
            if (see)
            {
                levels = AddMask(s, face, selection, receivers, qMask, result);
                if (s.areaOcclusionOff)
                {
                    var areaSources = isPluginBuild ? null : face.materials.ToArray();
                    var areaSplits = SplitArea(face, selection, face.originalSubMeshes, src => Cached(src, "Hair Area", MakeAreaMaterial));
                    if (!isPluginBuild)
                        foreach (var (origSub, newSub, _) in areaSplits)
                            MacaronPreviewSlots.Add(face.mesh, newSub, origSub, areaSources[origSub], MakeAreaMaterial);
                    if (areaSplits.Count > 0 && isPluginBuild)
                    {
                        var recvSet = new HashSet<int>(receivers);
                        bool noCS = s.receiverContactShadowOff && !adopted;
                        SyncSplitAreaClips(
                            s,
                            areaSplits,
                            pair =>
                            {
                                Material matSrc = recvSet.Contains(pair.origSub) && IsLilToonMaterial(pair.mat)
                                    ? Cached(pair.mat, noCS ? "Hair Receiver NoCS" : "Hair Receiver", m => MakeReceiver(m, noCS))
                                    : pair.mat;
                                return Cached(matSrc, "Hair Area", MakeAreaMaterial);
                            },
                            result);
                    }
                }
            }

            // ---- Hair
            var translucentWork = new List<(Work work, int slot, Material src)>();
            var shadowWork = new List<(Work work, int slot, Material src)>();
            int qHairMax = 0;
            foreach (var target in hairTargets)
            {
                var w = Begin(target.renderer, input[target.renderer], result, shadow, true, !adopted);
                for (int i = 0; i < w.originalSubMeshes; i++)
                {
                    if (!target.Has(i)) continue;
                    var src = w.materials[i];
                    int q = Math.Max(src.renderQueue, qHairFloor);
                    qHairMax = Math.Max(qHairMax, q);
                    string role = "Hair " + q + (see ? " See" : "") + (shadowAfter ? " Mark" : "");
                    w.materials[i] = Cached(src, role, m => MakeHair(m, q, see, shadowAfter));
                    if (shadow) shadowWork.Add((w, i, src));
                    if (see) translucentWork.Add((w, i, src));
                }
            }

            // The shadow after every hair draw, then the translucent copies (else a later hair would cover the eyes again).
            int qAfterHair = Math.Max(Math.Max(qHairMax, qFace), qHairFloor) + 1;
            int qShadow = shadowBefore ? qShadowEarly : qAfterHair;
            void AddHairLayer(Work w, int slot, int[] tris, Material src, string role, Func<Material, Material> make)
            {
                var mat = Cached(src, role, make);
                if (mat == null) return;
                if (!isPluginBuild) MacaronPreviewSlots.Add(w.mesh, w.mesh.subMeshCount, slot, src, make);
                AddSubMesh(w, tris, mat);
            }
            foreach (var (w, slot, src) in shadowWork)
                AddHairLayer(w, slot, w.mesh.GetTriangles(slot), src, "Hair Fake Shadow", m => MakeShadow(look, m, qShadow));
            if (see)
            {
                // After the face's own overlays too (eye highlights etc.): the hair depth written below would hide them.
                // Exclude non-forward depth-only materials (e.g. EyeAOCapDepth at queue 2499) that never draw into the main buffer.
                int qFaceLast = face.materials
                    .Where(m => m != null && m.shader != null && m.shader.name != MaskShaderName && !IsNonForwardDepthOnly(m))
                    .Select(m => m.renderQueue)
                    .DefaultIfEmpty(0)
                    .Max();
                int qDepth = Math.Max(Math.Max(qAfterHair, qShadow + 1), qFaceLast + 1);
                int qT = qDepth + 1;
                var depthShader = ShaderOrFail(DepthShaderName);
                foreach (var (w, slot, src) in translucentWork)
                {
                    var tris = w.mesh.GetTriangles(slot);
                    // Nearest hair surface first, so only it is blended over the eyes (see MacaronHairDepth.shader).
                    AddHairLayer(w, slot, tris, src, "Hair Sheer Depth", m => MakeDepth(depthShader, m, qDepth));
                    foreach (int level in levels)
                    {
                        float opacity = LevelOpacity(s, level);
                        bool occOff = s.areaOcclusionOff;
                        AddHairLayer(w, slot, tris, src, "Hair Sheer " + level, m => MakeTranslucent(m, level, opacity, qT, occOff, result.warnings));
                    }
                }
            }

            foreach (var w in works.Values)
            {
                w.mesh.UploadMeshData(false);
                result.outputs[w.renderer] = new RendererState(w.mesh, w.materials.ToArray());
            }
        }

        // Works are collected per build call; Build is not re-entrant (editor main thread only).
        static readonly Dictionary<Renderer, Work> works = new Dictionary<Renderer, Work>();

        static Work Begin(Renderer r, RendererState state, HairBuildResult result, bool dropFakeShadow, bool isHair, bool reportDrop = true)
        {
            if (works.TryGetValue(r, out var existing)) return existing;
            var mesh = Object.Instantiate(state.mesh);
            mesh.name = state.mesh.name + " (lilMCR Sheer Hair)";
            result.created.Add(mesh);
            int sub = mesh.subMeshCount;
            var mats = (state.materials ?? Array.Empty<Material>()).ToList();
            var extras = mats.Count > sub ? mats.GetRange(sub, mats.Count - sub) : new List<Material>();
            if (mats.Count > sub) mats.RemoveRange(sub, mats.Count - sub);
            // Unity does not draw a sub mesh without a material slot. The slots added here must not make it visible.
            for (int i = mats.Count; i < sub; i++) { mats.Add(null); mesh.SetTriangles(Array.Empty<int>(), i, false); }
            var w = new Work { renderer = r, mesh = mesh, materials = mats, originalSubMeshes = sub };
            // Materials beyond the sub mesh count draw the last sub mesh again. New sub meshes are added below, so
            // turn those into explicit sub meshes first. An existing FakeShadow material on the hair is replaced.
            foreach (var extra in extras)
            {
                if (extra == null) continue;
                if (dropFakeShadow && isHair && IsFakeShadowMaterial(extra)) continue;
                if (sub > 0) AddSubMesh(w, mesh.GetTriangles(sub - 1), extra);
            }
            if (dropFakeShadow && isHair)
                for (int i = 0; i < sub; i++)
                    if (IsFakeShadowMaterial(mats[i]))
                    {
                        mats[i] = null;
                        mesh.SetTriangles(Array.Empty<int>(), i, false);
                        if (reportDrop) result.warnings.Add(HT.F("{0}：原本的 FakeShadow 材質已由本工具的假影取代。", r.name));
                    }
            works[r] = w;
            return w;
        }

        static void AddSubMesh(Work w, int[] triangles, Material material)
        {
            var m = w.mesh;
            int index = m.subMeshCount;
            m.subMeshCount = index + 1;
            m.SetTriangles(triangles, index, false);
            w.materials.Add(material);
        }

        static List<Material> PadMaterials(Material[] mats, int count)
        {
            var list = (mats ?? Array.Empty<Material>()).Take(count).ToList();
            while (list.Count < count) list.Add(null);
            return list;
        }

        //------------------------------------------------------------------------------------------
        // lilMCR: the hair is in the camera depth texture over the eyes, so lilMCR's occlusion / contact shadow would
        // darken the eyes seen through it (and print the dither of transparent hair depth). The selected triangles
        // move to their own sub mesh whose material copy has lilMCR's effect off (_MCR_Active = 0).

        static List<(int origSub, int newSub, bool fullReplaced)> SplitArea(Work face, List<FaceSelection> selection, int originalSubMeshes, Func<Material, Material> areaMaterial)
        {
            var splits = new List<(int origSub, int newSub, bool fullReplaced)>();
            var mesh = face.mesh;
            var positions = mesh.vertices;
            var picks = new Dictionary<int, HashSet<int>>();
            // The selected triangles.
            var bounds = new Bounds();
            bool hasBounds = false;
            foreach (var sel in selection)
            {
                var tris = mesh.GetTriangles(sel.subMesh);
                int count = tris.Length / 3;
                var set = new HashSet<int>(sel.triangles.Where(t => t >= 0 && t < count));
                if (set.Count == 0) continue;
                picks[sel.subMesh] = set;
                foreach (int t in set)
                    for (int k = 0; k < 3; k++)
                    {
                        var p = positions[tris[t * 3 + k]];
                        if (!hasBounds) { bounds = new Bounds(p, Vector3.zero); hasBounds = true; } else bounds.Encapsulate(p);
                    }
            }
            if (!hasBounds) return splits;
            // Edge Fade can put the sclera and a depth-writing translucent overlay in the same
            // slot. Moving only the selected sclera to the end lets the overlay reject it on
            // ZTest. Include nearby overlay triangles even in explicitly selected slots, then
            // emit each area in original slot and triangle order. Only AddMask uses the exact pick.
            bounds.Expand(bounds.size.magnitude * 0.05f);
            for (int i = 0; i < originalSubMeshes; i++)
            {
                if (mesh.GetTopology(i) != MeshTopology.Triangles) continue;
                var src = face.materials[i];
                if (src == null || !src.HasProperty("_MCR_Active") || !IsSemiTransparent(src)) continue;
                var tris = mesh.GetTriangles(i);
                if (!picks.TryGetValue(i, out var set)) set = new HashSet<int>();
                for (int t = 0; t < tris.Length / 3; t++)
                {
                    // A long lash can cross the selected region with its centroid outside.
                    var triBounds = new Bounds(positions[tris[t * 3]], Vector3.zero);
                    triBounds.Encapsulate(positions[tris[t * 3 + 1]]);
                    triBounds.Encapsulate(positions[tris[t * 3 + 2]]);
                    if (bounds.Intersects(triBounds)) set.Add(t);
                }
                if (set.Count > 0) picks[i] = set;
            }
            bool appendedArea = false;
            foreach (var pair in picks.OrderBy(p => p.Key))
            {
                int sub = pair.Key;
                var picked = pair.Value;
                var src = face.materials[sub];
                if (src == null || !src.HasProperty("_MCR_Active")) continue;
                var tris = mesh.GetTriangles(sub);
                int count = tris.Length / 3;
                var mat = areaMaterial(src);
                // After the first split, even a fully selected overlay must follow the
                // appended area. Animated materials can share a render queue later.
                if (picked.Count == count && !appendedArea) { face.materials[sub] = mat; splits.Add((sub, sub, true)); continue; }
                var keep = new List<int>((count - picked.Count) * 3);
                var moved = new List<int>(picked.Count * 3);
                for (int t = 0; t < count; t++)
                {
                    var list = picked.Contains(t) ? moved : keep;
                    list.Add(tris[t * 3]); list.Add(tris[t * 3 + 1]); list.Add(tris[t * 3 + 2]);
                }
                mesh.SetTriangles(keep, sub, false);
                int newSub = face.mesh.subMeshCount;
                AddSubMesh(face, moved.ToArray(), mat);
                appendedArea = true;
                // Keep the original slot (possibly empty) and copy its animated keys to newSub.
                splits.Add((sub, newSub, false));
            }
            return splits;
        }

        static bool IsTemporaryBuildAsset(Object obj)
        {
            if (obj == null || !EditorUtility.IsPersistent(obj)) return true;
            string path = AssetDatabase.GetAssetPath(obj);
            if (string.IsNullOrEmpty(path)) return true;
            Object main = AssetDatabase.LoadMainAssetAtPath(path);
            string fullName = main != null ? main.GetType().FullName : null;
            return fullName != null && fullName.StartsWith("nadena.dev.ndmf.", StringComparison.Ordinal);
        }

        static void SyncSplitAreaClips(
            MacaronSheerHair s,
            List<(int origSub, int newSub, bool fullReplaced)> splits,
            Func<(int origSub, Material mat), Material> resolveAreaMat,
            HairBuildResult result)
        {
            if (s == null || s.face == null || splits == null || splits.Count == 0) return;
            Transform avatarRoot = FindAvatarRoot(s.transform);
            if (avatarRoot == null) return;

            var byOrigSub = new Dictionary<int, (int newSub, bool fullReplaced)>();
            foreach (var sp in splits) byOrigSub[sp.origSub] = (sp.newSub, sp.fullReplaced);

            var session = new MacaronBuildClipUtility.BuildClipSession(
                avatarRoot.gameObject,
                IsTemporaryBuildAsset,
                obj => { if (obj != null) result.created.Add(obj); });

            var processedClips = new HashSet<(AnimationClip, Transform)>();
            foreach (MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatarRoot.gameObject))
            {
                AnimationClip rawClip = scoped.Clip;
                Transform pathRoot = scoped.PathRoot != null ? scoped.PathRoot : avatarRoot;
                if (rawClip == null || !processedClips.Add((rawClip, pathRoot))) continue;
                AnimationClip writableClip = null;
                foreach (EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(rawClip))
                {
                    if (!typeof(Renderer).IsAssignableFrom(binding.type)) continue;
                    if (!MacaronBuildClipUtility.TryParseMaterialSlotIndex(binding.propertyName, out int slotIndex)) continue;
                    if (!byOrigSub.TryGetValue(slotIndex, out var split)) continue;

                    Transform t = string.IsNullOrEmpty(binding.path) ? pathRoot : pathRoot.Find(binding.path);
                    Renderer r = t != null ? t.GetComponent(binding.type) as Renderer : null;
                    if (r != s.face) continue;

                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(rawClip, binding);
                    if (keys == null || keys.Length == 0) continue;

                    if (split.fullReplaced)
                    {
                        bool changed = false;
                        for (int i = 0; i < keys.Length; i++)
                        {
                            var srcMat = keys[i].value as Material;
                            if (srcMat == null || !srcMat.HasProperty("_MCR_Active")) continue;
                            Material areaMat = resolveAreaMat((slotIndex, srcMat));
                            if (areaMat != null && areaMat != srcMat)
                            {
                                keys[i].value = areaMat;
                                changed = true;
                            }
                        }
                        if (changed)
                        {
                            if (writableClip == null) writableClip = session.GetWritableClip(rawClip, pathRoot);
                            AnimationUtility.SetObjectReferenceCurve(writableClip, binding, keys);
                        }
                    }
                    else
                    {
                        var newKeys = new ObjectReferenceKeyframe[keys.Length];
                        for (int i = 0; i < keys.Length; i++)
                        {
                            var srcMat = keys[i].value as Material;
                            Material dstMat = (srcMat != null && srcMat.HasProperty("_MCR_Active"))
                                ? resolveAreaMat((slotIndex, srcMat))
                                : srcMat;
                            newKeys[i] = new ObjectReferenceKeyframe { time = keys[i].time, value = dstMat };
                        }
                        EditorCurveBinding newBinding = binding;
                        newBinding.propertyName = "m_Materials.Array.data[" + split.newSub + "]";
                        if (writableClip == null) writableClip = session.GetWritableClip(rawClip, pathRoot);
                        AnimationUtility.SetObjectReferenceCurve(writableClip, newBinding, newKeys);
                    }
                }
            }

            session.CommitRebindings();
        }

        static bool IsSemiTransparent(Material m)
        {
            return m.renderQueue > 2450 || m.shader.name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static Material CloneStandalone(Material src, Shader overrideShader = null)
        {
            var m = overrideShader != null ? new Material(overrideShader) : new Material(src);
            if (m.isVariant) m.parent = null;
            if (overrideShader != null)
            {
                m.CopyPropertiesFromMaterial(src);
                m.shaderKeywords = src.shaderKeywords;
                m.renderQueue = src.renderQueue;
                m.enableInstancing = src.enableInstancing;
                m.doubleSidedGI = src.doubleSidedGI;
            }
            return m;
        }

        // A clone keeps animated keywords (depth / dynamic occ / indent / skin) that build-time keyword sync preserved on src.
        static void SyncKeywordsFromSource(Material m, Material src, bool allowDepthAndOcc)
        {
            bool allowIndent = src != null ? src.IsKeywordEnabled(MacaronCore.KeywordIndent) : m.IsKeywordEnabled(MacaronCore.KeywordIndent);
            bool allowSkin = src != null ? src.IsKeywordEnabled(MacaronCore.KeywordSkin) : m.IsKeywordEnabled(MacaronCore.KeywordSkin);
            bool allowDepth = false;
            bool allowDynamicOcc = false;
            if (allowDepthAndOcc && src != null)
            {
                allowDepth = !src.IsKeywordEnabled(MacaronCore.KeywordNoDepthFx) && !MacaronCore.UsesDepthFeatures(src);
                allowDynamicOcc = !src.IsKeywordEnabled(MacaronCore.KeywordNoDepthFx)
                    && !src.IsKeywordEnabled(MacaronCore.KeywordOccSSAO)
                    && !src.IsKeywordEnabled(MacaronCore.KeywordOccRay)
                    && !src.IsKeywordEnabled(MacaronCore.KeywordOccGTAO)
                    && !src.IsKeywordEnabled(MacaronCore.KeywordOccSoft);
            }
            MacaronCore.SyncShaderKeywordsForBuild(m, allowDepth, allowIndent, allowDynamicOcc, allowSkin);
        }

        static readonly string[] IndentAuxFloatProps =
        {
            "_MCR_Active", "_MCR_AdjActive", "_MCR_LocalOnly", "_MCR_AdjLocalOnly", "_MCR_UzuIsLocal",
            "_MCR_IndentEnable", "_MCR_IndentAdjActive", "_MCR_IndentAmount", "_MCR_IndentMaxDepth",
            "_MCR_IndentSoftness", "_MCR_IndentSharpness", "_MCR_IndentBulge", "_MCR_IndentSideSquish",
            "_MCR_IndentNormalStrength", "_MCR_IndentBackFade", "_MCR_IndentRadiusScale", "_MCR_IndentPalmScale",
            "_MCR_IndentCustomRadius", "_MCR_IndentCustomHeight", "_MCR_IndentExcludeOwnHands",
            "_MCR_IndentShadowSoftness", "_MCR_IndentMaskAmount", "_MCR_IndentMaskSource", "_MCR_IndentUV6Ready",
            "_MCR_IndentSoftMask", "_MCR_IndentSoftMin",
        };

        static void CopyIndentToAux(Material hair, Material target)
        {
            if (hair == null || target == null) return;
            bool hasIndent = hair.IsKeywordEnabled(MacaronCore.KeywordIndent)
                || (hair.HasProperty("_MCR_IndentEnable") && hair.GetFloat("_MCR_IndentEnable") > 0.5f);
            if (!hasIndent) return;
            foreach (string p in IndentAuxFloatProps)
                if (hair.HasProperty(p) && target.HasProperty(p)) target.SetFloat(p, hair.GetFloat(p));
            if (hair.HasProperty("_MCR_GlobalMask") && target.HasProperty("_MCR_GlobalMask"))
            {
                target.SetTexture("_MCR_GlobalMask", hair.GetTexture("_MCR_GlobalMask"));
                target.SetTextureScale("_MCR_GlobalMask", hair.GetTextureScale("_MCR_GlobalMask"));
                target.SetTextureOffset("_MCR_GlobalMask", hair.GetTextureOffset("_MCR_GlobalMask"));
            }
            if (hair.HasProperty("_MCR_IndentMask") && target.HasProperty("_MCR_IndentMask"))
                target.SetTexture("_MCR_IndentMask", hair.GetTexture("_MCR_IndentMask"));
            target.EnableKeyword(MacaronCore.KeywordIndent);
        }

        static void DisableDepthFxAndSync(Material m)
        {
            bool keepIndent = m.IsKeywordEnabled(MacaronCore.KeywordIndent)
                || (m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f);
            if (!keepIndent && m.HasProperty("_MCR_Active")) m.SetFloat("_MCR_Active", 0f);
            // The switches below may be animated on the whole renderer. Skin Press syncs the keywords once more and must leave them off here.
            if (keepIndent) m.SetOverrideTag(MacaronCore.KeywordNoDepthFx, "1");
            if (m.HasProperty("_MCR_OccEnable")) m.SetFloat("_MCR_OccEnable", 0f);
            if (m.HasProperty("_MCR_ShadowEnable")) m.SetFloat("_MCR_ShadowEnable", 0f);
            if (m.HasProperty("_MCR_DepthRimEnable")) m.SetFloat("_MCR_DepthRimEnable", 0f);
            if (m.HasProperty("_MCR_UzuEnable")) m.SetFloat("_MCR_UzuEnable", 0f);
            // Disable occlusion, contact shadow, depth rim, and uzumore masks, while preserving Skin Press masks if active.
            bool keepGlobalForIndent = keepIndent && m.HasProperty("_MCR_IndentMaskSource") && m.GetFloat("_MCR_IndentMaskSource") > 0.5f;
            foreach (var prop in MacaronCore.MaskTextureProps)
            {
                if (keepIndent && prop == "_MCR_IndentMask") continue;
                // The droplets stay on with Skin Press: keep them out of the masked parts.
                if (keepIndent && prop == MacaronCore.PropDropletMask) continue;
                if (keepGlobalForIndent && prop == "_MCR_GlobalMask") continue;
                if (m.HasProperty(prop)) m.SetTexture(prop, null);
            }
            if (MacaronCore.IsMacaronMaterial(m))
                SyncKeywordsFromSource(m, m, false);
            else if (m.HasProperty("_MCR_Active"))
            {
                m.EnableKeyword("_MCR_NO_DEPTH_FX");
                if (!keepIndent) m.DisableKeyword("_MCR_MASKS_ON");
            }
        }

        static Material MakeAreaMaterial(Material src)
        {
            var m = CloneStandalone(src);
            DisableDepthFxAndSync(m);
            if (MacaronCore.IsMacaronMaterial(m)) MacaronCore.SyncCapturePass(m);
            return m;
        }

        //------------------------------------------------------------------------------------------
        // Mask (eye / brow area)

        /// <summary>Returns the sheer levels the mask can write.</summary>
        static int[] AddMask(MacaronSheerHair s, Work face, List<FaceSelection> selection, List<int> receivers, int queue, HairBuildResult result)
        {
            var mesh = face.mesh;
            var onReceivers = new List<int>();
            var elsewhere = new List<int>();
            var used = new HashSet<int>();
            var fading = s.followFade ? FadingAreas(s, face, selection) : null;
            var faded = new List<(int slot, List<int> triangles)>();
            int cull = 2;
            foreach (var sel in selection)
            {
                HashSet<int> own = null;
                if (fading != null && fading.TryGetValue(sel.subMesh, out own)) faded.Add((sel.subMesh, new List<int>(own.Count * 3)));
                var tris = mesh.GetTriangles(sel.subMesh);
                int count = tris.Length / 3;
                var target = receivers.Contains(sel.subMesh) ? onReceivers : elsewhere;
                foreach (int t in sel.triangles)
                {
                    if (t < 0 || t >= count) continue;
                    if (own != null && own.Contains(t))
                    {
                        var list = faded[faded.Count - 1].triangles;
                        for (int k = 0; k < 3; k++) { list.Add(tris[t * 3 + k]); used.Add(tris[t * 3 + k]); }
                        continue;
                    }
                    for (int k = 0; k < 3; k++) { target.Add(tris[t * 3 + k]); used.Add(tris[t * 3 + k]); }
                }
                var src = face.materials[sel.subMesh];
                if (src != null && src.HasProperty("_Cull") && src.GetInt("_Cull") == 0) cull = 0;
            }
            var levels = Levels(s);
            if (used.Count == 0) return levels;

            if (s.angleFade) WriteForward(s, mesh, used, result);

            var shader = ShaderOrFail(MaskShaderName);
            // On receivers the face already wrote M|F: add S + level. Elsewhere (eye materials) also clear F, so a
            // stale bit from whatever was drawn there before cannot let the fake shadow onto the eyes.
            foreach (int level in levels)
            {
                if (onReceivers.Count > 0) AddSubMesh(face, onReceivers.ToArray(), MakeMask(s, shader, level, BitMarker | BitSee | LevelMask, cull, queue, result));
                if (elsewhere.Count > 0) AddSubMesh(face, elsewhere.ToArray(), MakeMask(s, shader, level, BitMarker | BitSee | LevelMask | BitFace, cull, queue, result));
            }
            if (faded.Count == 0) return levels;
            foreach (var (slot, triangles) in faded)
            {
                if (triangles.Count == 0) continue;
                var area = triangles.ToArray();
                float full = HairFade.FullAlpha(face.mesh, face.materials[slot], area);
                foreach (int level in AllLevels)
                {
                    int write = BitMarker | BitSee | LevelMask | (receivers.Contains(slot) ? 0 : BitFace);
                    var mask = MakeMask(s, shader, level, write, cull, queue, result);
                    CopyAlphaToMask(face.materials[slot], mask);
                    mask.SetFloat("_MHFull", full);
                    AddSubMesh(face, area, mask);
                }
            }
            return AllLevels;
        }

        /// <summary>Per slot, the selected triangles over which the material's own transparency limits the sheer bangs.</summary>
        static Dictionary<int, HashSet<int>> FadingAreas(MacaronSheerHair s, Work face, List<FaceSelection> selection)
        {
            if (!selection.Any(sel => HairFade.KindOf(face.materials[sel.subMesh]) != HairFade.Kind.None)) return null;
            var picked = new Dictionary<int, HashSet<int>>();
            foreach (var sel in selection)
            {
                int count = (int)(face.mesh.GetIndexCount(sel.subMesh) / 3);
                if (!picked.TryGetValue(sel.subMesh, out var set)) picked.Add(sel.subMesh, set = new HashSet<int>());
                foreach (int t in sel.triangles) if (t >= 0 && t < count) set.Add(t);
            }
            var forward = MeshForward(s);
            var areas = new Dictionary<int, HashSet<int>>();
            foreach (int slot in picked.Keys)
            {
                if (picked[slot].Count == 0 || HairFade.KindOf(face.materials[slot]) == HairFade.Kind.None) continue;
                var own = HairFade.FadingTriangles(face.mesh, face.materials, face.originalSubMeshes, picked, slot, forward);
                if (own.Count > 0) areas.Add(slot, own);
            }
            return areas;
        }

        static void CopyAlphaToMask(Material source, Material mask)
        {
            if (source.HasProperty("_MainTex"))
            {
                mask.SetTexture("_MainTex", source.GetTexture("_MainTex"));
                mask.SetTextureScale("_MainTex", source.GetTextureScale("_MainTex"));
                mask.SetTextureOffset("_MainTex", source.GetTextureOffset("_MainTex"));
            }
            if (source.HasProperty("_Color")) mask.SetColor("_Color", source.GetColor("_Color"));
            CopyAlphaMask(source, mask);
            mask.SetFloat("_MHCutoff", source.HasProperty("_Cutoff") ? source.GetFloat("_Cutoff") : 0.5f);
            mask.SetFloat("_MHCutout", HairFade.KindOf(source) == HairFade.Kind.Cutout ? 1f : 0f);
            mask.EnableKeyword("_MH_ALPHA_ON");
        }

        static readonly int[] AllLevels = { 1, 2, 3 };

        /// <summary>Sheer levels: 1..3 with the side fade (3 = front), only 3 without. A fading material needs all of them.</summary>
        public static int[] Levels(MacaronSheerHair s) { return s.angleFade ? AllLevels : new[] { 3 }; }

        static float LevelOpacity(MacaronSheerHair s, int level)
        {
            return Mathf.Lerp(1f, Mathf.Clamp01(s.hairOpacity), level / 3f);
        }

        static Material MakeMask(MacaronSheerHair s, Shader shader, int level, int writeMask, int cull, int queue, HairBuildResult result)
        {
            var m = new Material(shader) { name = "lilMCR Sheer Hair Mask " + level, renderQueue = queue };
            m.SetInt("_MHRef", BitMarker | BitSee | level);
            m.SetFloat("_MHLevel", level);
            m.SetInt("_MHWrite", writeMask);
            m.SetInt("_MHCull", cull);
            float a = Mathf.Clamp(s.fadeStart, 0f, 89f), b = Mathf.Clamp(Mathf.Max(s.fadeEnd, a + 1f), 1f, 90f);
            m.SetVector("_MHFade", new Vector4(s.angleFade ? 1f : 0f, Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Cos(b * Mathf.Deg2Rad), 0f));
            result.created.Add(m);
            return m;
        }

        static Vector3 MeshForward(MacaronSheerHair s)
        {
            var forward = s.face.transform.InverseTransformDirection(FindAvatarRoot(s.transform).forward).normalized;
            return forward.sqrMagnitude < 0.5f ? Vector3.forward : forward;
        }

        // TEXCOORD7.xyz = the avatar's forward direction in each selected vertex's tangent frame. The mask shader
        // rebuilds it from the skinned normal / tangent, so the fade follows the head.
        static void WriteForward(MacaronSheerHair s, Mesh mesh, HashSet<int> vertices, HairBuildResult result)
        {
            var forward = MeshForward(s);
            if (!mesh.HasVertexAttribute(VertexAttribute.Normal)) mesh.RecalculateNormals();
            if (!mesh.HasVertexAttribute(VertexAttribute.Tangent)) mesh.RecalculateTangents();
            var normals = mesh.normals;
            var tangents = mesh.tangents;
            var data = new List<Vector4>();
            if (mesh.HasVertexAttribute(VertexAttribute.TexCoord7))
            {
                mesh.GetUVs(ForwardChannel, data);
                result.warnings.Add(HT.T("臉部網格的 UV8 原本有資料，選取區域的頂點已被側面淡出使用。"));
            }
            if (data.Count != mesh.vertexCount) { data.Clear(); data.AddRange(new Vector4[mesh.vertexCount]); }
            foreach (int v in vertices)
            {
                var n = normals[v].normalized;
                var t4 = tangents[v];
                var t = new Vector3(t4.x, t4.y, t4.z);
                t = (t - n * Vector3.Dot(n, t)).normalized;
                if (t.sqrMagnitude < 0.5f) { data[v] = new Vector4(0, 0, 0, 0); continue; }
                var b = Vector3.Cross(n, t) * (t4.w < 0 ? -1f : 1f);
                data[v] = new Vector4(Vector3.Dot(forward, t), Vector3.Dot(forward, b), Vector3.Dot(forward, n), 1f);
            }
            mesh.SetUVs(ForwardChannel, data);
        }

        //------------------------------------------------------------------------------------------
        // Materials

        static Shader ShaderOrFail(string name)
        {
            var shader = Shader.Find(name);
            if (shader == null) throw new InvalidOperationException(HT.F("找不到 Shader「{0}」。請確認 lilMCR_SheerHair 已完整匯入。", name));
            return shader;
        }

        static bool WritesWorldShadow(Material m, string g)
        {
            return m.HasProperty(g + "Ref") && m.HasProperty(g + "Comp") && m.HasProperty(g + "Pass") && m.HasProperty(g + "WriteMask")
                && m.GetInt(g + "Comp") == (int)CompareFunction.Always && m.GetInt(g + "Pass") == (int)StencilOp.Replace
                && (m.GetInt(g + "Ref") & BitWorldShadow) != 0 && (m.GetInt(g + "WriteMask") & BitWorldShadow) != 0;
        }

        static void SetStencil(Material m, string g, int reference, int read, int write, CompareFunction comp, StencilOp pass)
        {
            if (!m.HasProperty(g + "Ref")) return;
            m.SetInt(g + "Ref", reference);
            if (m.HasProperty(g + "ReadMask")) m.SetInt(g + "ReadMask", read);
            if (m.HasProperty(g + "WriteMask")) m.SetInt(g + "WriteMask", write);
            if (m.HasProperty(g + "Comp")) m.SetInt(g + "Comp", (int)comp);
            if (m.HasProperty(g + "Pass")) m.SetInt(g + "Pass", (int)pass);
            if (m.HasProperty(g + "Fail")) m.SetInt(g + "Fail", (int)StencilOp.Keep);
            if (m.HasProperty(g + "ZFail")) m.SetInt(g + "ZFail", (int)StencilOp.Keep);
        }

        // Face slots that receive the shadow: always write M|F (and clear S). The World Shadow bit stays.
        static Material MakeReceiver(Material src, bool contactShadowOff)
        {
            var m = CloneStandalone(src);
            // lilMCR's contact shadow under the bangs doubles the fake shadow: optional off on the receivers.
            if (contactShadowOff && m.HasProperty("_MCR_ShadowEnable")) m.SetFloat("_MCR_ShadowEnable", 0f);
            int ws = WritesWorldShadow(src, "_Stencil") ? BitWorldShadow : 0;
            SetStencil(m, "_Stencil", BitMarker | BitFace | ws, 255, BitMarker | BitFace | BitSee | BitShaded | LevelMask | ws, CompareFunction.Always, StencilOp.Replace);
            if (MacaronCore.IsMacaronMaterial(m))
            {
                SyncKeywordsFromSource(m, src, true);
                MacaronCore.SyncCapturePass(m);
            }
            return m;
        }

        // Every stencil group a material has (lilToon: _Stencil, _OutlineStencil, and the extra pass groups of some
        // variants), found from its shader's properties.
        static IEnumerable<string> StencilGroupsOf(Material m)
        {
            var sh = m.shader;
            int n = sh.GetPropertyCount();
            for (int i = 0; i < n; i++)
            {
                string name = sh.GetPropertyName(i);
                if (name.EndsWith("StencilRef", StringComparison.Ordinal)) yield return name.Substring(0, name.Length - 3);
            }
        }

        // Hair: with the shadow on, every pass clears the receiver bit F where it is drawn (so the shadow drawn
        // later stays off the hair); with sheer on, it skips the eye mark M|S. World Shadow receivers keep
        // writing bit 128.
        static Material MakeHair(Material src, int queue, bool see, bool clearsReceiver)
        {
            var m = CloneStandalone(src);
            m.renderQueue = queue;
            if (!see && !clearsReceiver) return m;
            foreach (var g in StencilGroupsOf(m).ToList())
            {
                bool ws = WritesWorldShadow(src, g);
                int write = (clearsReceiver ? BitFace : 0) | (ws ? BitWorldShadow : 0);
                int reference = (see ? BitMarker | BitSee : 0) | (ws ? BitWorldShadow : 0);
                SetStencil(m, g, reference, see ? BitMarker | BitSee : 0, write,
                    see ? CompareFunction.NotEqual : CompareFunction.Always, write != 0 ? StencilOp.Replace : StencilOp.Keep);
            }
            return m;
        }

        /// <summary>Color / texture / direction of a fake shadow: from the component, or from an existing FakeShadow material.</summary>
        internal sealed class ShadowLook
        {
            public Color color;
            public Texture texture;
            public Vector2 textureScale = Vector2.one, textureOffset = Vector2.zero;
            public Vector4 vector;
            public bool useHairAlpha;

            public static ShadowLook From(MacaronSheerHair s)
            {
                return new ShadowLook
                {
                    color = s.shadowTint, texture = s.shadowTexture, useHairAlpha = s.shadowUseHairAlpha,
                    vector = new Vector4(s.shadowDirection.x, s.shadowDirection.y, s.shadowDirection.z, s.shadowOffset),
                };
            }

            public static ShadowLook From(Material m, bool useHairAlpha)
            {
                var look = new ShadowLook { color = Color.white, useHairAlpha = useHairAlpha, vector = new Vector4(0f, 0f, 1f, 0f) };
                if (m.HasProperty("_Color")) look.color = m.GetColor("_Color");
                if (m.HasProperty("_MainTex"))
                {
                    look.texture = m.GetTexture("_MainTex");
                    look.textureScale = m.GetTextureScale("_MainTex");
                    look.textureOffset = m.GetTextureOffset("_MainTex");
                }
                if (m.HasProperty("_FakeShadowVector")) look.vector = m.GetVector("_FakeShadowVector");
                return look;
            }
        }

        /// <summary>The first lilToon FakeShadow material on the hair renderers, if any.</summary>
        static Material FindFakeShadow(IEnumerable<RendererState> hair)
        {
            foreach (var state in hair)
                if (state.materials != null)
                    foreach (var m in state.materials)
                        if (IsFakeShadowMaterial(m) && m.HasProperty("_FakeShadowVector")) return m;
            return null;
        }

        /// <summary>True when the face material writes the stencil value the FakeShadow material tests for.</summary>
        static bool WritesStencilFor(Material face, Material shadow)
        {
            if (face == null || shadow == null || !face.HasProperty("_StencilRef") || !shadow.HasProperty("_StencilRef")) return false;
            if (shadow.GetInt("_StencilComp") != (int)CompareFunction.Equal) return false;
            int read = shadow.HasProperty("_StencilReadMask") ? shadow.GetInt("_StencilReadMask") : 255;
            int write = face.HasProperty("_StencilWriteMask") ? face.GetInt("_StencilWriteMask") : 255;
            return face.GetInt("_StencilComp") == (int)CompareFunction.Always && face.GetInt("_StencilPass") == (int)StencilOp.Replace
                && (write & read) == read && (face.GetInt("_StencilRef") & read) == (shadow.GetInt("_StencilRef") & read);
        }

        // lilToon: mask = saturate(tex * _AlphaMaskScale + _AlphaMaskValue), then 1 Replace (alpha = mask),
        // 2 Multiply (alpha *= mask), 3 Add, 4 Subtract. Only Multiply keeps _Color.a, so with Replace / Add / Subtract
        // the opacity has to scale the mask term as well, or the slider does nothing (Replace) or too little.
        // Exact while tex * scale + value stays within 0..1; above 1 (clamped by lilToon) the pixel ends up at most
        // min(1, opacity * (tex * scale + value)) instead of opacity.
        static void ScaleAlphaMask(Material src, Material m, float opacity)
        {
            if (!m.HasProperty("_AlphaMaskMode") || !m.HasProperty("_AlphaMaskScale") || !m.HasProperty("_AlphaMaskValue")) return;
            int mode = Mathf.RoundToInt(src.GetFloat("_AlphaMaskMode"));
            if (mode != 1 && mode != 3 && mode != 4) return;
            m.SetFloat("_AlphaMaskScale", src.GetFloat("_AlphaMaskScale") * opacity);
            m.SetFloat("_AlphaMaskValue", src.GetFloat("_AlphaMaskValue") * opacity);
        }

        static float CopyAlphaMask(Material hair, Material target)
        {
            float mode = hair.HasProperty("_AlphaMaskMode") ? hair.GetFloat("_AlphaMaskMode") : 0f;
            if (mode > 0.5f && hair.HasProperty("_AlphaMask"))
            {
                var maskTex = hair.GetTexture("_AlphaMask");
                // null falls back to the shader default "white". Never assign Texture2D.whiteTexture: it is a built-in
                // DontSave texture, NDMF would serialize it into the build assets and destroy it on cleanup (editor crash).
                target.SetTexture("_MHAlphaMask", maskTex);
                target.SetTextureScale("_MHAlphaMask", hair.GetTextureScale("_AlphaMask"));
                target.SetTextureOffset("_MHAlphaMask", hair.GetTextureOffset("_AlphaMask"));
                target.SetFloat("_MHAlphaMaskMode", mode);
                target.SetFloat("_MHAlphaMaskScale", hair.HasProperty("_AlphaMaskScale") ? hair.GetFloat("_AlphaMaskScale") : 1f);
                target.SetFloat("_MHAlphaMaskValue", hair.HasProperty("_AlphaMaskValue") ? hair.GetFloat("_AlphaMaskValue") : 0f);
                return mode;
            }
            target.SetFloat("_MHAlphaMaskMode", 0f);
            return 0f;
        }

        static Material MakeShadow(ShadowLook s, Material hair, int queue)
        {
            var m = new Material(ShaderOrFail(ShadowShaderName)) { renderQueue = queue };
            m.SetColor("_Color", s.color);
            m.SetTexture("_MainTex", s.texture);
            m.SetTextureScale("_MainTex", s.textureScale);
            m.SetTextureOffset("_MainTex", s.textureOffset);
            var tex = hair.HasProperty("_MainTex") ? hair.GetTexture("_MainTex") : null;
            m.SetTexture("_MHAlphaTex", tex);
            if (hair.HasProperty("_MainTex"))
            {
                m.SetTextureScale("_MHAlphaTex", hair.GetTextureScale("_MainTex"));
                m.SetTextureOffset("_MHAlphaTex", hair.GetTextureOffset("_MainTex"));
            }
            m.SetColor("_MHAlphaColor", hair.HasProperty("_Color") ? hair.GetColor("_Color") : Color.white);
            float alphaMaskMode = CopyAlphaMask(hair, m);
            bool usesAlpha = !IsOpaqueShader(hair.shader) && (tex != null || alphaMaskMode > 0.5f);
            float cutoff = hair.HasProperty("_Cutoff") ? hair.GetFloat("_Cutoff") : 0.5f;
            m.SetFloat("_MHCutoff", IsCutoutShader(hair.shader) ? cutoff : Mathf.Max(cutoff, 0.5f));
            m.SetFloat("_MHUseAlpha", s.useHairAlpha && usesAlpha ? 1f : 0f);
            m.SetVector("_FakeShadowVector", s.vector);
            m.SetInt("_MHCull", (int)UnityEngine.Rendering.CullMode.Back);   // front faces only
            // Receiver mark present, not yet shaded; the first draw flips D.
            m.SetInt("_MHRef", BitMarker | BitFace);
            m.SetInt("_MHRead", BitMarker | BitFace | BitShaded);
            m.SetInt("_MHWrite", BitShaded);
            CopyIndentToAux(hair, m);
            return m;
        }

        // Depth only, over the eye mark (any level), alpha-tested like the hair so the soft strand edges stay blended.
        static Material MakeDepth(Shader shader, Material hair, int queue)
        {
            var m = new Material(shader) { renderQueue = queue };
            var tex = hair.HasProperty("_MainTex") ? hair.GetTexture("_MainTex") : null;
            m.SetTexture("_MainTex", tex);
            if (hair.HasProperty("_MainTex"))
            {
                m.SetTextureScale("_MainTex", hair.GetTextureScale("_MainTex"));
                m.SetTextureOffset("_MainTex", hair.GetTextureOffset("_MainTex"));
            }
            m.SetColor("_Color", hair.HasProperty("_Color") ? hair.GetColor("_Color") : Color.white);
            float alphaMaskMode = CopyAlphaMask(hair, m);
            bool usesAlpha = !IsOpaqueShader(hair.shader) && (tex != null || alphaMaskMode > 0.5f);
            float cutoff = hair.HasProperty("_Cutoff") ? hair.GetFloat("_Cutoff") : 0.5f;
            m.SetFloat("_MHUseAlpha", usesAlpha ? 1f : 0f);
            m.SetFloat("_MHCutoff", IsCutoutShader(hair.shader) ? cutoff : Mathf.Max(cutoff, 0.5f));
            m.SetInt("_MHCull", hair.HasProperty("_Cull") ? hair.GetInt("_Cull") : (int)CullMode.Back);
            m.SetInt("_MHRef", BitMarker | BitSee);
            m.SetInt("_MHRead", BitMarker | BitSee);
            CopyIndentToAux(hair, m);
            return m;
        }

        static Material MakeTranslucent(Material src, int level, float opacity, int queue, bool occlusionOff, List<string> warnings)
        {
            var shader = TransparentVariant(src.shader);
            if (shader == null)
            {
                warnings.Add(HT.F("透髮：找不到 {0} 的透明版本，{1} 在眼睛前會維持不透明。", src.shader.name, src.name));
                shader = src.shader;
            }
            var m = CloneStandalone(src, shader);
            m.renderQueue = queue;
            if (m.HasProperty("_Color")) { var c = src.GetColor("_Color"); c.a *= opacity; m.SetColor("_Color", c); }
            ScaleAlphaMask(src, m, opacity);
            if (m.HasProperty("_Cutoff"))
            {
                float cut = IsCutoutShader(src.shader) ? src.GetFloat("_Cutoff") * opacity
                    : IsOpaqueShader(src.shader) ? 0.001f : Mathf.Max(0.001f, src.GetFloat("_Cutoff") * opacity);
                m.SetFloat("_Cutoff", cut);
            }
            if (m.HasProperty("_TransparentMode")) m.SetFloat("_TransparentMode", 2f);
            m.SetInt("_ZWrite", 0);
            if (m.HasProperty("_ZTest")) m.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            if (m.HasProperty("_AlphaToMask")) m.SetInt("_AlphaToMask", 0);
            SetIf(m, "_SrcBlend", (int)BlendMode.One);
            SetIf(m, "_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            SetIf(m, "_SrcBlendAlpha", (int)BlendMode.One);
            SetIf(m, "_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
            SetIf(m, "_BlendOp", (int)BlendOp.Add);
            SetIf(m, "_BlendOpAlpha", (int)BlendOp.Add);
            m.SetOverrideTag("RenderType", "Transparent");
            // Over the eye mark only; Invert clears S, so overlapping layers / back faces blend once.
            SetStencil(m, "_Stencil", BitMarker | BitSee | level, BitMarker | BitSee | LevelMask, BitSee, CompareFunction.Equal, StencilOp.Invert);
            // Not in shadow maps, depth texture, World Shadow capture, or PCSS shadow pass: the opaque hair already is.
            m.SetShaderPassEnabled("ShadowCaster", false);
            if (m.HasProperty("_MCR_WorldCapture")) m.SetVector("_MCR_WorldCapture", Vector4.zero);
            if (MacaronCore.IsMacaronMaterial(m))
            {
                SyncKeywordsFromSource(m, src, !occlusionOff);
                MacaronCore.SyncCapturePass(m);
            }
            m.SetShaderPassEnabled("MCR_WORLD_CAPTURE", false);
            m.SetShaderPassEnabled("LILMCR_PCSS_SHADOW", false);
            // lilMCR on this layer would read the camera depth texture, where (semi-)transparent hair is stored with
            // lilMCR's 8x8 ordered dither: its occlusion / contact shadow prints that pattern as dark squares on the
            // hair over the eyes. The layer is only a tint over the eyes, so lilMCR's depth fx are off on it.
            if (occlusionOff) DisableDepthFxAndSync(m);
            return m;
        }

        static void SetIf(Material m, string p, int v) { if (m.HasProperty(p)) m.SetInt(p, v); }

        //------------------------------------------------------------------------------------------
        // lilToon / lilMCR shader variants

        static string Kind(Shader shader, out string root, out bool lite, out bool tess, out bool outline, out bool lilToonNaming)
        {
            string n = shader.name;
            lilToonNaming = false; root = null;
            lite = n.Contains("Lite");
            tess = n.Contains("Tessellation");
            outline = n.Contains("Outline") && !n.Contains("OutlineOnly");
            if (n.Contains("Transparent")) return "Transparent";
            if (n.Contains("Multi") || n.Contains("Fur") || n.Contains("Gem") || n.Contains("Refraction") || n.Contains("Overlay") || n.Contains("OutlineOnly") || n.Contains("FakeShadow")) return "Unsupported";
            string kind = n.Contains("Cutout") ? "Cutout" : "Opaque";
            string body = n.StartsWith("Hidden/", StringComparison.Ordinal) ? n.Substring(7) : n;
            if (body.StartsWith("lilToon", StringComparison.Ordinal)) { lilToonNaming = true; root = "lilToon"; return kind; }
            string[] suffixes =
            {
                "/lilToonLite", "/lilToon", "/Lite/CutoutOutline", "/Lite/OpaqueOutline", "/Lite/Cutout",
                "/Tessellation/CutoutOutline", "/Tessellation/OpaqueOutline", "/Tessellation/Cutout", "/Tessellation/Opaque",
                "/CutoutOutline", "/OpaqueOutline", "/Cutout"
            };
            foreach (var suffix in suffixes)
                if (body.EndsWith(suffix, StringComparison.Ordinal)) { root = body.Substring(0, body.Length - suffix.Length); return kind; }
            return "Unsupported";
        }

        public static bool IsOpaqueShader(Shader s) { return s != null && Kind(s, out _, out _, out _, out _, out _) == "Opaque"; }
        public static bool IsCutoutShader(Shader s) { return s != null && Kind(s, out _, out _, out _, out _, out _) == "Cutout"; }

        /// <summary>Transparent variant (without outline) of a lilToon / lilMCR shader; null when unknown.</summary>
        public static Shader TransparentVariant(Shader shader)
        {
            string kind = Kind(shader, out string root, out bool lite, out bool tess, out bool outline, out bool lilToonNaming);
            if (kind == "Transparent")
            {
                if (!outline) return shader;
                var plain = Shader.Find(shader.name.Replace("TransparentOutline", "Transparent"));
                return plain != null ? plain : shader;
            }
            if (kind == "Unsupported") return null;
            string name = lilToonNaming
                ? "Hidden/lilToon" + (lite ? "Lite" : "") + (tess ? "Tessellation" : "") + "Transparent"
                : "Hidden/" + root + (lite ? "/Lite" : "") + (tess ? "/Tessellation" : "") + "/Transparent";
            var found = Shader.Find(name);
            if (found == null && !lilToonNaming && root.EndsWith("/PCSS", StringComparison.Ordinal))
                found = Shader.Find("Hidden/" + root.Substring(0, root.Length - 5) + (lite ? "/Lite" : "") + (tess ? "/Tessellation" : "") + "/Transparent");
            return found;
        }
    }
}
