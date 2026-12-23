#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEngine;
using VRC.SDK3.Dynamics.Contact.Components;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// How much of each breast bone's movement a vertex takes along. When the two breasts press each other, the shader has to
    /// know which one a vertex belongs to: once they overlap, neither its place nor its normal tells. The result goes into UV6.
    /// </summary>
    internal static class MacaronIndentShares
    {
        /// <summary>Per vertex of each renderer: negative on the left, positive on the right. Renderers that have none are left out.</summary>
        internal static Dictionary<Renderer, float[]> Measure(GameObject avatar)
        {
            var result = new Dictionary<Renderer, float[]>();
            Transform left = null, right = null;
            foreach (VRCContactSender s in avatar.GetComponentsInChildren<VRCContactSender>(true))
            {
                if (s.collisionTags == null) continue;
                if (s.collisionTags.Contains(MacaronBreastPress.TagLeft)) left = s.transform.parent;
                else if (s.collisionTags.Contains(MacaronBreastPress.TagRight)) right = s.transform.parent;
            }
            if (left == null || right == null || left.IsChildOf(right) || right.IsChildOf(left)) return result;
            foreach (SkinnedMeshRenderer r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null || !Array.Exists(r.sharedMaterials, IsBreast)) continue;
                float[] shares = Of(r, left, right);
                if (shares != null) result[r] = shares;
            }
            return result;
        }

        static float[] Of(SkinnedMeshRenderer r, Transform left, Transform right)
        {
            Mesh mesh = r.sharedMesh;
            Transform[] bones = r.bones;
            var side = new int[bones.Length];
            bool any = false;
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                side[i] = bones[i].IsChildOf(right) ? 1 : bones[i].IsChildOf(left) ? -1 : 0;
                any |= side[i] != 0;
            }
            if (!any) return null;

            var shares = new float[mesh.vertexCount];
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            if (counts.Length != shares.Length) return null;
            int at = 0;
            for (int v = 0; v < shares.Length; v++)
            {
                float total = 0f, sum = 0f;
                for (int c = counts[v]; c > 0; c--, at++)
                {
                    BoneWeight1 w = weights[at];
                    total += w.weight;
                    if (w.boneIndex >= 0 && w.boneIndex < side.Length) sum += side[w.boneIndex] * w.weight;
                }
                shares[v] = total > 1e-6f ? sum / total : 0f;
            }

            // Another Skin Press material on the same vertices would take the value for a hand.
            Material[] materials = r.sharedMaterials;
            for (int i = 0; i < materials.Length && mesh.subMeshCount > 0; i++)
            {
                Material m = materials[i];
                if (m == null || IsBreast(m) || !m.HasProperty("_MCR_IndentEnable")) continue;
                if (m.GetFloat("_MCR_IndentEnable") < 0.5f && !m.IsKeywordEnabled(MacaronCore.KeywordIndent)) continue;
                foreach (int v in mesh.GetIndices(Mathf.Min(i, mesh.subMeshCount - 1))) shares[v] = 0f;
            }
            return shares;
        }

        static bool IsBreast(Material m) { return m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast); }
    }
}
#endif
