
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Macaron.Hair
{
    /// <summary>Shared Sheer Hair validation for the SDK preflight and the NDMF transform.</summary>
    public static class HairBuildValidation
    {
        public static bool NeedsHair(MacaronSheerHair s)
        {
            return s && (s.enabled && s.gameObject.activeInHierarchy) && (s.sheerBangs || s.castShadow);
        }

        // The SDK reads authoring renderers. NDMF and its preview must validate their actual
        // input meshes and material arrays because another build pass may have changed them.
        static bool HasTriangles(RendererState state, int slot)
        {
            return state != null && state.mesh && slot >= 0 && slot < state.mesh.subMeshCount &&
                   state.mesh.GetTopology(slot) == MeshTopology.Triangles && state.mesh.GetIndexCount(slot) >= 3 &&
                   state.materials != null && slot < state.materials.Length && state.materials[slot] &&
                   state.materials[slot].shader && !HairBuilder.IsFakeShadowMaterial(state.materials[slot]);
        }

        internal static bool UsableSlot(RendererState state, int slot)
        {
            return HasTriangles(state, slot) && HairBuilder.IsLilToonMaterial(state.materials[slot]);
        }

        // Create independent masks, including the union of duplicate entries. Never rewrite
        // the inspector's selection, even for a renderer that has no usable slots.
        static List<HairTarget> CollectHair(MacaronSheerHair s, IReadOnlyDictionary<Renderer, RendererState> input,
            List<string> warnings)
        {
            var targets = new List<HairTarget>();
            if (s.hair == null) return targets;
            var byRenderer = new Dictionary<Renderer, HairTarget>();
            foreach (var entry in s.hair)
            {
                if (entry == null || !entry.renderer || entry.renderer == s.face) continue;
                var renderer = entry.renderer;
                if (!byRenderer.TryGetValue(renderer, out var target))
                {
                    target = new HairTarget { renderer = renderer, slots = 0 };
                    byRenderer.Add(renderer, target);
                    targets.Add(target);
                }
                if (!input.TryGetValue(renderer, out var state) || state == null || !state.mesh) continue;
                int count = Mathf.Min(32, state.mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                    if (entry.Has(i) && UsableSlot(state, i)) target.slots |= 1 << i;
            }
            if (warnings != null)
                foreach (var target in targets)
                    if (target.slots == 0) warnings.Add(HT.F("已略過「{0}」，沒有勾選可用的頭髮材質槽。", target.renderer.name));
            targets.RemoveAll(t => t.slots == 0);
            return targets;
        }

        public static bool HasHairRenderer(MacaronSheerHair s)
        {
            return s && CollectHair(s, HairInput.FromRenderers(s), null).Count != 0;
        }

        internal static string Prepare(MacaronSheerHair s, IReadOnlyDictionary<Renderer, RendererState> input,
            out List<HairTarget> targets, out List<FaceSelection> selection, List<string> warnings = null)
        {
            targets = null;
            selection = new List<FaceSelection>();
            if (s.face && !HairInput.OnAvatar(s, s.face)) return HT.T("這個臉部 Renderer 屬於別的角色，請改選這個角色自己的臉部。");
            if (!s.face || !input.TryGetValue(s.face, out var face) || face == null || !face.mesh)
                return HT.T("請指定有網格的臉部 Renderer。");

            targets = CollectHair(s, input, warnings);
            if (targets.Count == 0) return Details;

            if (s.sheerBangs)
            {
                bool removed = false;
                if (s.selection != null)
                    foreach (var area in s.selection)
                    {
                        if (area?.triangles == null || area.triangles.Length == 0) continue;
                        int slot = area.subMesh;
                        if (!HasTriangles(face, slot)) return InvalidArea;
                        int count = (int)(face.mesh.GetIndexCount(slot) / 3);
                        var picked = area;
                        if (WithoutRemovedFaces(face, area, count, out int[] left))
                        {
                            removed = true;
                            if (left.Length == 0) continue;
                            picked = new FaceSelection { subMesh = slot, triangleCount = count, triangles = left };
                        }
                        if (picked.triangleCount != 0 && picked.triangleCount != count) return InvalidArea;
                        foreach (int triangle in picked.triangles)
                            if (triangle < 0 || triangle >= count) return InvalidArea;
                        selection.Add(picked);
                    }
                if (selection.Count == 0 && removed) warnings?.Add(HT.T("透髮區域的面都已被其他工具（例如 Modular Avatar）移除，因此不套用透髮。"));
                else if (selection.Count == 0) return HT.T("請選取透髮的眼睛或眉毛區域，或關閉透髮。");
            }
            if (s.castShadow)
            {
                for (int i = 0; i < face.mesh.subMeshCount && i < 32; i++)
                    if (s.IsReceiver(i) && UsableSlot(face, i)) return null;
                return HT.T("請勾選可接收假影的臉部材質槽，或關閉假影。");
            }
            return null;
        }

        // Another tool (Modular Avatar: Shape Changer, Mesh Cutter) removed faces of the slot since the area was selected.
        static bool WithoutRemovedFaces(RendererState face, FaceSelection area, int count, out int[] left)
        {
            left = null;
            int slot = area.subMesh;
            if (!face.before || face.before == face.mesh || slot >= face.before.subMeshCount ||
                face.before.GetTopology(slot) != MeshTopology.Triangles) return false;
            int before = (int)(face.before.GetIndexCount(slot) / 3);
            if (before == count || area.triangleCount != 0 && area.triangleCount != before) return false;
            foreach (int triangle in area.triangles)
                if (triangle < 0 || triangle >= before) return false;
            int[] numbers = SelectionUtil.NumbersAfterRemoval(face.before, face.mesh, slot);
            if (numbers == null) return false;
            left = area.triangles.Select(t => numbers[t]).Where(t => t >= 0).ToArray();
            return true;
        }

        static string InvalidArea => HT.T("臉部網格、材質槽或三角形已失效，請重新選取透髮區域。");

        public static string Problem(MacaronSheerHair s)
        {
            return NeedsHair(s) ? Prepare(s, HairInput.FromRenderers(s), out _, out _) : null;
        }

        public static MacaronSheerHair FirstInvalid(GameObject root, out string reason)
        {
            reason = null;
            if (!root) return null;
            foreach (var s in root.GetComponentsInChildren<MacaronSheerHair>(true))
            {
                reason = Problem(s);
                if (reason != null) return s;
            }
            return null;
        }

        public static MacaronSheerHair FirstMissingHair(GameObject root) => FirstInvalid(root, out _);

        public static string Title => HT.T("Sheer Hair 設定未完成");
        public static string Details => HT.T("請指定頭髮 Renderer，並勾選至少一個含三角形的 lilToon 或 lilMCR 頭髮材質槽。FakeShadow 不能單獨使用。");
        public static string Okay => HT.T("確定");
        public static string Locate => HT.T("定位 Sheer Hair 元件");

        public static string PathWithin(GameObject root, Component component)
        {
            return root && component ? AnimationUtility.CalculateTransformPath(component.transform, root.transform) : "";
        }

        public static void Focus(MacaronSheerHair component)
        {
            if (!component) return;
            Selection.activeGameObject = component.gameObject;
            InternalEditorUtility.SetIsInspectorExpanded(component, true);
            EditorGUIUtility.PingObject(component.gameObject);
            ActiveEditorTracker.sharedTracker.ForceRebuild();
        }
    }
}

