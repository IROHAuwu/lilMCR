using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using liltoon_MCR;
using Unity.Collections;
using UnityEngine;

[assembly: InternalsVisibleTo("lilMCR.BodyStudio.NDMF")]

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Auto-classifies avatar renderers into body reference meshes, target clothing meshes
    /// (native, Modular Avatar Merge Armature, and direct bone-parented renderers), and exclusions.
    /// Also provides shared BlendShape-aware mesh evaluation, LBS skinning, and BVH signed-distance queries.
    /// </summary>
    public static class BodyStudioClothingDetector
    {
        private const string LidObjectName = "lilMCR_EyeAOGuard_Lid";

        private static readonly string[] BodyExactNames =
        {
            "body", "avatarbody", "basebody", "bodymesh", "body_base", "素体", "体", "からだ"
        };

        private static readonly string[] ClothingNameHints =
        {
            "cloth", "dress", "shirt", "skirt", "pants", "shorts", "shoe", "boot", "sock",
            "stocking", "tights", "bra", "panties", "underwear", "jacket", "coat", "hoodie",
            "sweater", "glove", "sleeve", "collar", "ribbon", "belt", "apron", "cape",
            "vest", "blazer", "uniform", "bikini", "swim", "lingerie", "outfit", "costume",
            "服", "衣装", "スカート", "シャツ", "パンツ", "靴", "靴下", "下着"
        };

        // Names of clothes that also contain "body".
        private static readonly string[] BodyGarmentHints =
        {
            "suit", "leotard", "harness", "wear", "corset", "bodycon", "スーツ"
        };

        private static readonly string[] BodyMatHints =
        {
            "body", "skin", "素体", "肌"
        };

        private static readonly string[] NonBodyMatHints =
        {
            "cloth", "hair", "eye", "lash", "brow", "teeth", "tooth", "tongue", "outfit", "dress"
        };

        private static readonly string[] DefaultExcludeNameTokens =
        {
            "hair", "ahoge", "twintail", "ponytail", "odango", "kemono", "mimi", "cushion",
            "eyelash", "eyebrow", "lash", "brow", "teeth", "tooth", "tongue", "halo",
            "髪", "前髪", "横髪", "後髪", "耳", "尻尾", "しっぽ", "羽", "翼", "アホ毛", "角"
        };

        private static readonly string[] HarmlessCjkWords =
        {
            "羽織", "羽衣", "合羽", "羽絨", "羽绒", "角帯", "角色", "三角", "四角"
        };

        private static readonly string[] DefaultExcludeDelimitedTokens =
        {
            "bang", "bangs", "ear", "ears", "tail", "tails", "wing", "wings",
            "horn", "horns", "eye", "eyes", "iris", "pupil", "sclera",
            "tear", "blush", "afk", "prop", "toast", "jam"
        };

        private static readonly string[] KeepClothAccessoryTokens =
        {
            "cloth", "dress", "shirt", "hood", "ribbon", "pin", "clip",
            "band", "acc", "hat", "cap", "ornament"
        };

        private static readonly string[] HairMaterialExcludeTokens =
        {
            "hair", "髪", "bang", "kemono"
        };

        private static Type s_cachedSheerHairType;
        private static FieldInfo s_cachedSheerHairField;
        private static Type s_cachedSheerItemType;
        private static FieldInfo s_cachedSheerItemRendererField;

        public static BodyClothingClassification Detect(GameObject avatarRoot, MacaronBodyStudio studio, bool estimateClearance = true)
        {
            return Detect(avatarRoot, studio != null ? studio.cloth : null, estimateClearance);
        }

        public static BodyClothingClassification Detect(GameObject avatarRoot, BodyClothSettings clothSettings, bool estimateClearance = true)
        {
            var result = new BodyClothingClassification();
            if (avatarRoot == null) return result;

            Transform rootTf = avatarRoot.transform;
            Transform mcrContainer = MacaronContainer.FindRoot(avatarRoot);
            SkinnedMeshRenderer visemeFace = FindVisemeSkinnedMesh(avatarRoot);
            bool visemeIsUnifiedBody = visemeFace != null
                && BodyStudioBoneResolver.IsUnifiedBodyVisemeMesh(avatarRoot, visemeFace);
            SkinnedMeshRenderer unifiedVisemeBody = visemeIsUnifiedBody ? visemeFace : null;
            ScanAvatarMonoBehaviours(
                avatarRoot,
                out HashSet<Renderer> sheerHairRenderers,
                out HashSet<Transform> hairCompTransforms,
                out HashSet<Transform> mergeArmatureTransforms);
            var headMeshes = new BodyStudioHeadMeshes(avatarRoot);

            List<Renderer> allRenderers = MacaronCore.AvatarRenderers(avatarRoot);
            var validCandidates = new List<Renderer>(allRenderers.Count);

            for (int i = 0; i < allRenderers.Count; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null) continue;
                if (mcrContainer != null && r.transform.IsChildOf(mcrContainer)) continue;
                if (BodyStudioBoneResolver.IsEditorOnly(r.transform, rootTf)) continue;

                Mesh mesh = GetSharedMesh(r);
                if (mesh == null || mesh.vertexCount == 0 || !HasAnyTriangles(mesh)) continue;

                if (IsDefaultExcluded(r, rootTf, visemeFace, visemeIsUnifiedBody, sheerHairRenderers, hairCompTransforms, headMeshes))
                {
                    result.ExcludedRenderers.Add(r);
                    continue;
                }

                validCandidates.Add(r);
            }

            // 1. Identify body reference renderers (manual override or heuristic scoring).
            var bodySet = new HashSet<Renderer>();
            if (clothSettings != null &&
                clothSettings.bodyReferenceRenderers != null &&
                clothSettings.bodyReferenceRenderers.Count > 0)
            {
                for (int i = 0; i < clothSettings.bodyReferenceRenderers.Count; i++)
                {
                    Renderer br = clothSettings.bodyReferenceRenderers[i];
                    if (br != null && br.transform.IsChildOf(rootTf) && GetSharedMesh(br) != null
                        && !BodyStudioBoneResolver.IsEditorOnly(br.transform, rootTf))
                    {
                        if (bodySet.Add(br)) result.BodyRenderers.Add(br);
                    }
                }
            }

            if (result.BodyRenderers.Count == 0 && validCandidates.Count > 0)
            {
                SelectAutoBodyRenderers(avatarRoot, validCandidates, mergeArmatureTransforms, unifiedVisemeBody, bodySet, result.BodyRenderers);
            }

            // Build rest-pose BVH on body reference meshes only when clearance estimation is requested.
            bool respectShapes = clothSettings == null || clothSettings.respectActiveBlendShapes;
            BodySurfaceBvh bodyBvh = estimateClearance && result.BodyRenderers.Count > 0
                ? BodySurfaceBvh.BuildFromRenderers(result.BodyRenderers, respectShapes)
                : null;

            // 2. Classify remaining valid renderers as clothing targets (preserving user-exclusion flag).
            for (int i = 0; i < validCandidates.Count; i++)
            {
                Renderer r = validCandidates[i];
                if (bodySet.Contains(r)) continue;

                bool userExcluded = clothSettings != null && clothSettings.IsRendererExcluded(r);
                if (userExcluded) result.ExcludedRenderers.Add(r);

                Mesh mesh = GetSharedMesh(r);
                bool directParented = IsDirectBoneParented(r);
                float meanClearance = bodyBvh != null
                    ? EstimateMeanPositiveClearance(r, bodyBvh, respectShapes)
                    : 0f;

                string reason = directParented
                    ? "DirectBoneParented"
                    : (HasMergeArmatureAncestor(r.transform, rootTf, mergeArmatureTransforms) ? "MergeArmature" : "SkinnedClothing");

                result.ClothingTargets.Add(new BodyClothingTarget
                {
                    Renderer = r,
                    VertexCount = mesh != null ? mesh.vertexCount : 0,
                    MeanOriginalClearance = meanClearance,
                    IsExcludedByUser = userExcluded,
                    IsDirectBoneParented = directParented,
                    Reason = reason,
                });
            }

            return result;
        }

        public static Mesh GetSharedMesh(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            if (r is MeshRenderer)
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                return mf != null ? mf.sharedMesh : null;
            }
            return null;
        }

        public static void SetSharedMesh(Renderer r, Mesh mesh)
        {
            if (r is SkinnedMeshRenderer smr)
            {
                smr.sharedMesh = mesh;
            }
            else if (r is MeshRenderer)
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf != null) mf.sharedMesh = mesh;
            }
        }

        internal static bool IsDirectBoneParented(Renderer r)
        {
            if (r is MeshRenderer) return true;
            if (r is SkinnedMeshRenderer smr)
            {
                return smr.bones == null || smr.bones.Length == 0;
            }
            return false;
        }

        private static bool HasStrongClothingName(string objName)
        {
            if (string.IsNullOrEmpty(objName)) return false;
            string lower = objName.ToLowerInvariant();
            if (ContainsAny(lower, ClothingNameHints)) return true;
            if (ContainsDelimitedToken(objName, KeepClothAccessoryTokens)) return true;
            return false;
        }

        /// <summary>Lower-case name without the words that only contain a token for hair and face parts ("Brown" has "brow").</summary>
        private static string LowerForExcludeTokens(string name)
        {
            string low = name.ToLowerInvariant();
            low = BodyStudioBoneResolver.BlankWord(low, name, "brown", "eye");
            low = BodyStudioBoneResolver.BlankWord(low, name, "flash");
            low = BodyStudioBoneResolver.BlankWord(low, name, "splash");
            low = BodyStudioBoneResolver.BlankWord(low, name, "slash");
            low = BodyStudioBoneResolver.BlankWord(low, name, "clash");
            for (int i = 0; i < HarmlessCjkWords.Length; i++)
                low = low.Replace(HarmlessCjkWords[i], " ");
            return low;
        }

        private static bool IsHardNonClothPropOrKemono(string objName)
        {
            if (string.IsNullOrEmpty(objName)) return false;
            string lower = objName.ToLowerInvariant();
            if (lower.Contains("kemono") || lower.Contains("cushion")) return true;
            if (ContainsDelimitedToken(objName, new[] { "afk" })) return true;
            if (lower.Contains("hair") && !lower.Contains("mohair")) return true;
            return false;
        }

        private static bool IsHairOrKemonoOrPropName(string objName)
        {
            if (string.IsNullOrEmpty(objName)) return false;
            if (IsHardNonClothPropOrKemono(objName)) return true;

            string lower = objName.ToLowerInvariant();
            if (lower.Contains("mohair") && !lower.Contains("hair_") && !lower.Contains("_hair") && !lower.Contains(" hair"))
                return false;

            if (HasStrongClothingName(objName)) return false;

            if (ContainsAny(LowerForExcludeTokens(objName), DefaultExcludeNameTokens)) return true;
            if (ContainsDelimitedToken(objName, DefaultExcludeDelimitedTokens)) return true;
            return false;
        }

        private static bool ContainsDelimitedToken(string text, string[] tokens)
        {
            if (string.IsNullOrEmpty(text) || tokens == null || tokens.Length == 0) return false;
            List<string> words = TokenizeIdentifier(text);
            for (int w = 0; w < words.Count; w++)
            {
                string word = words[w];
                for (int t = 0; t < tokens.Length; t++)
                {
                    if (string.Equals(word, tokens[t], StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        internal static bool HasWord(string name, string word)
        {
            return !string.IsNullOrEmpty(name) && TokenizeIdentifier(name).Contains(word);
        }

        private static List<string> TokenizeIdentifier(string text)
        {
            var words = new List<string>(8);
            if (string.IsNullOrEmpty(text)) return words;

            int start = -1;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (!char.IsLetterOrDigit(c))
                {
                    if (start >= 0)
                    {
                        words.Add(text.Substring(start, i - start).ToLowerInvariant());
                        start = -1;
                    }
                    continue;
                }

                if (start < 0)
                {
                    start = i;
                    continue;
                }

                char prev = text[i - 1];
                bool split = (char.IsLower(prev) && char.IsUpper(c))
                    || (char.IsLetter(prev) && char.IsDigit(c))
                    || (char.IsDigit(prev) && char.IsLetter(c))
                    || (i + 1 < text.Length && char.IsUpper(prev) && char.IsUpper(c) && char.IsLower(text[i + 1]));

                if (split)
                {
                    words.Add(text.Substring(start, i - start).ToLowerInvariant());
                    start = i;
                }
            }

            if (start >= 0)
                words.Add(text.Substring(start).ToLowerInvariant());

            return words;
        }

        private static bool HasHairMaterial(Renderer r)
        {
            if (r == null) return false;
            Material[] mats = r.sharedMaterials;
            if (mats == null || mats.Length == 0) return false;

            int validCount = 0;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                validCount++;
                string mn = m.name.ToLowerInvariant();
                if (mn.Contains("mohair")) return false;
                if (!ContainsAny(mn, HairMaterialExcludeTokens))
                    return false;
            }
            return validCount > 0;
        }

        private static bool HasAnyTriangles(Mesh mesh)
        {
            int subCount = mesh.subMeshCount;
            for (int s = 0; s < subCount; s++)
            {
                if (mesh.GetTopology(s) == MeshTopology.Triangles && mesh.GetIndexCount(s) >= 3)
                    return true;
            }
            return false;
        }

        private static bool IsDefaultExcluded(
            Renderer r,
            Transform avatarRoot,
            SkinnedMeshRenderer visemeFace,
            bool visemeIsUnifiedBody,
            HashSet<Renderer> sheerHairRenderers,
            HashSet<Transform> hairCompTransforms,
            BodyStudioHeadMeshes headMeshes)
        {
            bool isUnifiedVisemeBody = visemeIsUnifiedBody && visemeFace != null && r == visemeFace;
            if (visemeFace != null && r == visemeFace && !isUnifiedVisemeBody) return true;
            if (sheerHairRenderers.Contains(r)) return true;

            if (isUnifiedVisemeBody)
            {
                for (Transform cur = r.transform; cur != null; cur = cur.parent)
                {
                    if (string.Equals(cur.name, LidObjectName, StringComparison.Ordinal))
                        return true;
                    if (hairCompTransforms.Contains(cur))
                        return true;
                    if (cur == avatarRoot) break;
                }
                return false;
            }

            if (string.Equals(r.gameObject.name, "Face", StringComparison.OrdinalIgnoreCase))
                return true;

            if (IsHairOrKemonoOrPropName(r.gameObject.name))
                return true;

            bool strongClothName = HasStrongClothingName(r.gameObject.name);
            if (!strongClothName && HasHairMaterial(r))
                return true;

            if (headMeshes.Contains(r, strongClothName))
                return true;

            for (Transform cur = r.transform; cur != null; cur = cur.parent)
            {
                if (string.Equals(cur.name, LidObjectName, StringComparison.Ordinal))
                    return true;

                if (hairCompTransforms.Contains(cur))
                    return true;

                if (cur != r.transform && cur != avatarRoot && !strongClothName)
                {
                    if (ContainsAny(LowerForExcludeTokens(cur.name), DefaultExcludeNameTokens) || ContainsDelimitedToken(cur.name, DefaultExcludeDelimitedTokens))
                        return true;
                }

                if (cur == avatarRoot) break;
            }

            return false;
        }

        private static void SelectAutoBodyRenderers(
            GameObject avatarRoot,
            List<Renderer> candidates,
            HashSet<Transform> mergeArmatureTransforms,
            SkinnedMeshRenderer unifiedVisemeBody,
            HashSet<Renderer> bodySet,
            List<Renderer> bodyList)
        {
            Transform rootTf = avatarRoot.transform;
            var torsoBones = CollectTorsoBones(avatarRoot);
            var activeScored = new List<(Renderer r, int score)>(candidates.Count);
            var allScored = new List<(Renderer r, int score)>(candidates.Count);
            int bestActiveScore = int.MinValue;
            int bestAllScore = int.MinValue;

            for (int i = 0; i < candidates.Count; i++)
            {
                if (!(candidates[i] is SkinnedMeshRenderer smr)) continue;
                bool isUnifiedBody = unifiedVisemeBody != null && smr == unifiedVisemeBody;
                if (!isUnifiedBody && HasMergeArmatureAncestor(smr.transform, rootTf, mergeArmatureTransforms)) continue;

                int score = ScoreBodyCandidate(smr, torsoBones, isUnifiedBody);
                allScored.Add((smr, score));
                if (score > bestAllScore) bestAllScore = score;

                if (smr.enabled && smr.gameObject.activeInHierarchy)
                {
                    activeScored.Add((smr, score));
                    if (score > bestActiveScore) bestActiveScore = score;
                }
            }

            // Prefer active & enabled body renderers whenever at least one plausible active body exists,
            // so swapping from a hidden default body to an active outfit/kisekae body tracks the visible body.
            bool useActiveOnly = activeScored.Count > 0 && bestActiveScore >= 40;
            var scored = useActiveOnly ? activeScored : allScored;
            int bestScore = useActiveOnly ? bestActiveScore : bestAllScore;

            // A "Bodysuit" scores like a body. It is one only when no other mesh is named like a body (70 is out of reach without).
            int bestRealBody = int.MinValue;
            for (int i = 0; i < scored.Count; i++)
            {
                if (scored[i].score > bestRealBody && !IsBodyGarment(scored[i].r)) bestRealBody = scored[i].score;
            }
            if (bestRealBody >= 70)
            {
                scored.RemoveAll(c => IsBodyGarment(c.r));
                bestScore = bestRealBody;
            }

            if (scored.Count == 0) return;

            if (bestScore >= 100)
            {
                for (int i = 0; i < scored.Count; i++)
                {
                    if (scored[i].score >= 95 && bodySet.Add(scored[i].r))
                        bodyList.Add(scored[i].r);
                }
                if (bodyList.Count > 0) return;
            }

            if (bestScore >= 40)
            {
                for (int i = 0; i < scored.Count; i++)
                {
                    if (scored[i].score >= bestScore - 15 && scored[i].score >= 40 && bodySet.Add(scored[i].r))
                        bodyList.Add(scored[i].r);
                }
                if (bodyList.Count > 0) return;
            }

            // Fallback: single highest-scoring SkinnedMeshRenderer with positive score.
            Renderer best = null;
            int top = 0;
            for (int i = 0; i < scored.Count; i++)
            {
                if (scored[i].score > top)
                {
                    top = scored[i].score;
                    best = scored[i].r;
                }
            }
            if (best != null && bodySet.Add(best))
                bodyList.Add(best);
        }

        private static bool IsBodyGarment(Renderer r)
        {
            return ContainsAny(r.gameObject.name, BodyGarmentHints);
        }

        private static int ScoreBodyCandidate(SkinnedMeshRenderer smr, HashSet<Transform> torsoBones, bool isUnifiedVisemeBody)
        {
            int score = 0;
            string name = smr.gameObject.name.Trim();
            string lower = name.ToLowerInvariant();

            bool exactBody = false;
            for (int i = 0; i < BodyExactNames.Length; i++)
            {
                if (string.Equals(lower, BodyExactNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    exactBody = true;
                    break;
                }
            }
            if (exactBody || isUnifiedVisemeBody) score += 100;

            bool hasClothHint = !isUnifiedVisemeBody && ContainsAny(lower, ClothingNameHints);
            if (!exactBody && !isUnifiedVisemeBody && !hasClothHint && (lower.Contains("body") || lower.Contains("素体") || lower.Contains("肌")))
                score += 45;
            if (hasClothHint) score -= 60;

            Material[] mats = smr.sharedMaterials;
            if (mats != null)
            {
                bool hasSkinMat = false;
                bool hasNonBodyMat = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;
                    string mn = m.name.ToLowerInvariant();
                    if (ContainsAny(mn, BodyMatHints)) hasSkinMat = true;
                    if (ContainsAny(LowerForExcludeTokens(m.name), NonBodyMatHints)) hasNonBodyMat = true;
                }
                if (hasSkinMat && !hasNonBodyMat) score += 25;
                else if (hasSkinMat) score += 10;
            }

            var bones = torsoBones.Count > 0 ? smr.bones : null;
            if (bones != null)
            {
                int hits = 0;
                for (int i = 0; i < bones.Length; i++)
                {
                    Transform b = BodyStudioBoneResolver.UnwrapVirtualScaleBone(bones[i]);
                    if (b != null && torsoBones.Contains(b))
                        hits++;
                }
                if (hits >= 3) score += 25;
                else if (hits >= 1) score += 10;
            }

            Mesh mesh = smr.sharedMesh;
            if (mesh != null && mesh.vertexCount >= 1500) score += 10;

            return score;
        }

        private static bool ContainsAny(string text, string[] needles)
        {
            for (int i = 0; i < needles.Length; i++)
            {
                if (text.IndexOf(needles[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static HashSet<Transform> CollectTorsoBones(GameObject avatarRoot)
        {
            var set = new HashSet<Transform>();
            BodyBoneMap map = BodyStudioBoneResolver.Resolve(avatarRoot);
            if (map == null || !map.IsHumanoid) return set;

            Transform[] keys =
            {
                map.Hips,
                map.Spine,
                map.Chest,
                map.UpperChest,
                map.LeftUpperLeg,
                map.RightUpperLeg,
                map.LeftUpperArm,
                map.RightUpperArm,
            };
            for (int i = 0; i < keys.Length; i++)
            {
                if (keys[i] != null) set.Add(keys[i]);
            }
            return set;
        }

        private static SkinnedMeshRenderer FindVisemeSkinnedMesh(GameObject avatarRoot)
        {
            Component[] comps = avatarRoot.GetComponents<Component>();
            for (int i = 0; i < comps.Length; i++)
            {
                Component c = comps[i];
                if (c == null) continue;
                Type t = c.GetType();
                if (t.Name != "VRCAvatarDescriptor") continue;

                FieldInfo fi = t.GetField("VisemeSkinnedMesh", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fi != null && fi.GetValue(c) is SkinnedMeshRenderer fSmr) return fSmr;

                PropertyInfo pi = t.GetProperty("VisemeSkinnedMesh", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (pi != null && pi.GetValue(c, null) is SkinnedMeshRenderer pSmr) return pSmr;
            }
            return null;
        }

        private static void ScanAvatarMonoBehaviours(
            GameObject avatarRoot,
            out HashSet<Renderer> sheerHairRenderers,
            out HashSet<Transform> hairCompTransforms,
            out HashSet<Transform> mergeArmatureTransforms)
        {
            sheerHairRenderers = new HashSet<Renderer>();
            hairCompTransforms = new HashSet<Transform>();
            mergeArmatureTransforms = new HashSet<Transform>();

            MonoBehaviour[] mbs = avatarRoot.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < mbs.Length; i++)
            {
                MonoBehaviour mb = mbs[i];
                if (mb == null) continue;
                Type t = mb.GetType();
                string typeName = t.Name;

                if (typeName == "MacaronHair")
                {
                    hairCompTransforms.Add(mb.transform);
                }
                else if (typeName == "ModularAvatarMergeArmature")
                {
                    mergeArmatureTransforms.Add(mb.transform);
                }
                else if (typeName == "MacaronSheerHair")
                {
                    hairCompTransforms.Add(mb.transform);
                    if (s_cachedSheerHairType != t)
                    {
                        s_cachedSheerHairType = t;
                        s_cachedSheerHairField = t.GetField("hair", BindingFlags.Instance | BindingFlags.Public);
                    }
                    if (s_cachedSheerHairField == null) continue;
                    if (!(s_cachedSheerHairField.GetValue(mb) is System.Collections.IEnumerable list)) continue;

                    foreach (object item in list)
                    {
                        if (item == null) continue;
                        Type it = item.GetType();
                        if (s_cachedSheerItemType != it)
                        {
                            s_cachedSheerItemType = it;
                            s_cachedSheerItemRendererField = it.GetField("renderer", BindingFlags.Instance | BindingFlags.Public);
                        }
                        if (s_cachedSheerItemRendererField != null && s_cachedSheerItemRendererField.GetValue(item) is Renderer r && r != null)
                            sheerHairRenderers.Add(r);
                    }
                }
            }
        }

        private static bool HasMergeArmatureAncestor(Transform tf, Transform avatarRoot, HashSet<Transform> mergeArmatureTransforms)
        {
            for (Transform cur = tf; cur != null; cur = cur.parent)
            {
                if (mergeArmatureTransforms.Contains(cur))
                    return true;
                if (cur == avatarRoot) break;
            }
            return false;
        }

        private static float EstimateMeanPositiveClearance(Renderer r, BodySurfaceBvh bodyBvh, bool respectShapes)
        {
            Mesh mesh = GetSharedMesh(r);
            if (mesh == null || mesh.vertexCount == 0) return 0f;

            Vector3[] worldPos = BodyStudioMeshEval.EvaluateRestWorldPositions(r, mesh, respectShapes, null, out _);
            int n = worldPos.Length;
            int step = n > 1200 ? Math.Max(1, n / 1200) : 1;

            double sumPos = 0.0;
            int countPos = 0;
            int[] stack = new int[64];

            for (int i = 0; i < n; i += step)
            {
                bodyBvh.QueryClosest(worldPos[i], out float signedDist, out _, out _, stack);
                if (signedDist > 0f)
                {
                    sumPos += signedDist;
                    countPos++;
                }
            }

            return countPos > 0 ? (float)(sumPos / countPos) : 0f;
        }
    }

    /// <summary>
    /// Shared BlendShape-aware mesh evaluation and variable-bone-count LBS skinning utilities.
    /// </summary>
    internal static class BodyStudioMeshEval
    {
        public static int ComputeActiveBlendShapeHash(
            Renderer renderer,
            Mesh mesh,
            Renderer weightSourceRenderer = null)
        {
            if (mesh == null || mesh.blendShapeCount == 0) return 0;
            SkinnedMeshRenderer weightSmr = (weightSourceRenderer ?? renderer) as SkinnedMeshRenderer;
            if (weightSmr == null) return 0;
            int bsCount = weightSmr.sharedMesh != null
                ? Math.Min(mesh.blendShapeCount, weightSmr.sharedMesh.blendShapeCount)
                : mesh.blendShapeCount;
            unchecked
            {
                int hash = 17;
                for (int s = 0; s < bsCount; s++)
                {
                    float w = weightSmr.GetBlendShapeWeight(s);
                    if (Mathf.Abs(w) >= 1e-4f)
                        hash = ((hash * 31) ^ s) * 31 ^ Mathf.RoundToInt(w * 100f);
                }
                return hash == 17 ? 0 : hash;
            }
        }

        public static void ReadRestMeshWithActiveShapeDeltas(
            Renderer renderer,
            Mesh mesh,
            bool respectActiveBlendShapes,
            out Vector3[] positions,
            out Vector3[] normals,
            out Vector3[] activeDeltaPos,
            out Vector3[] activeDeltaNrm,
            Renderer weightSourceRenderer = null)
        {
            positions = mesh.vertices;
            int vc = positions.Length;
            normals = mesh.normals;
            if (normals == null || normals.Length != vc)
                normals = ComputeAreaWeightedNormals(positions, mesh);

            activeDeltaPos = null;
            activeDeltaNrm = null;

            if (!respectActiveBlendShapes || mesh.blendShapeCount == 0)
                return;

            SkinnedMeshRenderer weightSmr = (weightSourceRenderer ?? renderer) as SkinnedMeshRenderer;
            if (weightSmr == null) return;

            int bsCount = mesh.blendShapeCount;
            if (weightSmr.sharedMesh != null)
                bsCount = Math.Min(bsCount, weightSmr.sharedMesh.blendShapeCount);

            Vector3[] dv0 = null, dn0 = null;
            Vector3[] dv1 = null, dn1 = null;

            for (int s = 0; s < bsCount; s++)
            {
                float weight = weightSmr.GetBlendShapeWeight(s);
                if (Mathf.Abs(weight) < 1e-4f) continue;

                int frameCount = mesh.GetBlendShapeFrameCount(s);
                if (frameCount <= 0) continue;

                if (dv0 == null)
                {
                    dv0 = new Vector3[vc];
                    dn0 = new Vector3[vc];
                    activeDeltaPos = new Vector3[vc];
                    activeDeltaNrm = new Vector3[vc];
                }

                if (frameCount == 1)
                {
                    float fw = mesh.GetBlendShapeFrameWeight(s, 0);
                    if (Mathf.Abs(fw) < 1e-6f) continue;
                    float factor = weight / fw;
                    mesh.GetBlendShapeFrameVertices(s, 0, dv0, dn0, null);
                    for (int i = 0; i < vc; i++)
                    {
                        activeDeltaPos[i] += dv0[i] * factor;
                        activeDeltaNrm[i] += dn0[i] * factor;
                    }
                    continue;
                }

                int upper = 0;
                while (upper < frameCount && mesh.GetBlendShapeFrameWeight(s, upper) < weight)
                    upper++;

                if (upper == 0)
                {
                    float fw = mesh.GetBlendShapeFrameWeight(s, 0);
                    if (Mathf.Abs(fw) < 1e-6f) continue;
                    float factor = weight / fw;
                    mesh.GetBlendShapeFrameVertices(s, 0, dv0, dn0, null);
                    for (int i = 0; i < vc; i++)
                    {
                        activeDeltaPos[i] += dv0[i] * factor;
                        activeDeltaNrm[i] += dn0[i] * factor;
                    }
                }
                else if (upper >= frameCount)
                {
                    float fw = mesh.GetBlendShapeFrameWeight(s, frameCount - 1);
                    float factor = Mathf.Abs(fw) > 1e-6f ? weight / fw : 1f;
                    mesh.GetBlendShapeFrameVertices(s, frameCount - 1, dv0, dn0, null);
                    for (int i = 0; i < vc; i++)
                    {
                        activeDeltaPos[i] += dv0[i] * factor;
                        activeDeltaNrm[i] += dn0[i] * factor;
                    }
                }
                else
                {
                    if (dv1 == null)
                    {
                        dv1 = new Vector3[vc];
                        dn1 = new Vector3[vc];
                    }
                    float w0 = mesh.GetBlendShapeFrameWeight(s, upper - 1);
                    float w1 = mesh.GetBlendShapeFrameWeight(s, upper);
                    float span = w1 - w0;
                    float t = Mathf.Abs(span) > 1e-6f ? (weight - w0) / span : 1f;
                    mesh.GetBlendShapeFrameVertices(s, upper - 1, dv0, dn0, null);
                    mesh.GetBlendShapeFrameVertices(s, upper, dv1, dn1, null);
                    for (int i = 0; i < vc; i++)
                    {
                        activeDeltaPos[i] += Vector3.LerpUnclamped(dv0[i], dv1[i], t);
                        activeDeltaNrm[i] += Vector3.LerpUnclamped(dn0[i], dn1[i], t);
                    }
                }
            }

            if (activeDeltaPos == null)
                return;

            for (int i = 0; i < vc; i++)
            {
                positions[i] += activeDeltaPos[i];
                Vector3 bn = normals[i] + activeDeltaNrm[i];
                float sq = bn.sqrMagnitude;
                normals[i] = sq > 1e-12f ? bn * (1f / Mathf.Sqrt(sq)) : Vector3.up;
            }
        }

        public static void ReadRestMeshWithBlendShapes(
            Renderer renderer,
            Mesh mesh,
            bool respectActiveBlendShapes,
            out Vector3[] positions,
            out Vector3[] normals,
            Renderer weightSourceRenderer = null)
        {
            ReadRestMeshWithActiveShapeDeltas(
                renderer,
                mesh,
                respectActiveBlendShapes,
                out positions,
                out normals,
                out _,
                out _,
                weightSourceRenderer);
        }

        private static readonly List<int> s_triScratch = new List<int>(4096);

        public static Vector3[] ComputeAreaWeightedNormals(Vector3[] positions, Mesh mesh)
        {
            int vc = positions.Length;
            var normals = new Vector3[vc];
            int subCount = mesh.subMeshCount;
            try
            {
                for (int s = 0; s < subCount; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    s_triScratch.Clear();
                    mesh.GetTriangles(s_triScratch, s);
                    int count = s_triScratch.Count;
                    for (int t = 0; t + 2 < count; t += 3)
                    {
                        int a = s_triScratch[t], b = s_triScratch[t + 1], c = s_triScratch[t + 2];
                        if ((uint)a >= (uint)vc || (uint)b >= (uint)vc || (uint)c >= (uint)vc) continue;
                        Vector3 fn = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                        normals[a] += fn;
                        normals[b] += fn;
                        normals[c] += fn;
                    }
                }
            }
            finally
            {
                s_triScratch.Clear();
            }
            for (int i = 0; i < vc; i++)
            {
                float sq = normals[i].sqrMagnitude;
                normals[i] = sq > 1e-16f ? normals[i] * (1f / Mathf.Sqrt(sq)) : Vector3.up;
            }
            return normals;
        }

        public static int[] CollectAllTriangles(Mesh mesh)
        {
            int subCount = mesh.subMeshCount;
            if (subCount == 1)
            {
                return mesh.GetTopology(0) == MeshTopology.Triangles
                    ? mesh.GetTriangles(0)
                    : Array.Empty<int>();
            }
            int total = 0;
            for (int s = 0; s < subCount; s++)
            {
                if (mesh.GetTopology(s) == MeshTopology.Triangles)
                    total += (int)mesh.GetIndexCount(s);
            }
            if (total == 0) return Array.Empty<int>();
            var result = new int[total];
            int offset = 0;
            try
            {
                for (int s = 0; s < subCount; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    s_triScratch.Clear();
                    mesh.GetTriangles(s_triScratch, s);
                    int count = s_triScratch.Count;
                    s_triScratch.CopyTo(0, result, offset, count);
                    offset += count;
                }
            }
            finally
            {
                s_triScratch.Clear();
            }
            return result;
        }

        public static bool ResolveBoneWorldMatrix(
            Transform bone,
            IReadOnlyDictionary<Transform, Matrix4x4> overrides,
            out Matrix4x4 worldMatrix)
        {
            if (bone == null)
            {
                worldMatrix = Matrix4x4.identity;
                return false;
            }
            if (overrides != null && overrides.TryGetValue(bone, out worldMatrix))
                return true;

            // Walk ancestors for child/virtual bones (e.g. direct bone-parented or MA scale bones).
            if (overrides != null && overrides.Count > 0)
            {
                Matrix4x4 localChain = Matrix4x4.identity;
                Transform cur = bone;
                while (cur != null)
                {
                    if (overrides.TryGetValue(cur, out Matrix4x4 ancWorld))
                    {
                        worldMatrix = ancWorld * localChain;
                        return true;
                    }
                    localChain = Matrix4x4.TRS(cur.localPosition, cur.localRotation, cur.localScale) * localChain;
                    cur = cur.parent;
                }
            }

            worldMatrix = bone.localToWorldMatrix;
            return true;
        }

        private static readonly List<Matrix4x4> bindScratch = new List<Matrix4x4>(256);

        public static Matrix4x4[] BuildSkinningMatrices(
            Renderer renderer,
            Mesh mesh,
            IReadOnlyDictionary<Transform, Matrix4x4> boneWorldMatrices)
        {
            if (!(renderer is SkinnedMeshRenderer smr)) return null;
            Transform[] bones = smr.bones;
            if (bones == null || bones.Length == 0) return null;
            mesh.GetBindposes(bindScratch);
            int count = bones.Length;
            var mats = new Matrix4x4[count];

            for (int b = 0; b < count; b++)
            {
                Transform bone = bones[b];
                Matrix4x4 bind = b < bindScratch.Count ? bindScratch[b] : Matrix4x4.identity;
                if (bone != null && ResolveBoneWorldMatrix(bone, boneWorldMatrices, out Matrix4x4 world))
                    mats[b] = world * bind;
                else
                    mats[b] = renderer.transform.localToWorldMatrix * bind;
            }
            return mats;
        }

        public static Vector3[] EvaluateRestWorldPositions(
            Renderer renderer,
            Mesh mesh,
            bool respectActiveBlendShapes,
            IReadOnlyDictionary<Transform, Matrix4x4> boneWorldMatrices,
            out Vector3[] worldNormals)
        {
            ReadRestMeshWithBlendShapes(renderer, mesh, respectActiveBlendShapes, out Vector3[] localPos, out Vector3[] localNrm);
            return EvaluateWorldPositionsFromRest(renderer, mesh, localPos, localNrm, boneWorldMatrices, out worldNormals);
        }

        public static Vector3[] EvaluateWorldPositionsFromRest(
            Renderer renderer,
            Mesh mesh,
            Vector3[] localPos,
            Vector3[] localNrm,
            IReadOnlyDictionary<Transform, Matrix4x4> boneWorldMatrices,
            out Vector3[] worldNormals)
        {
            int vc = localPos.Length;
            var worldPos = new Vector3[vc];
            worldNormals = new Vector3[vc];

            Matrix4x4[] skinMats = BuildSkinningMatrices(renderer, mesh, boneWorldMatrices);
            if (skinMats == null)
            {
                ResolveBoneWorldMatrix(renderer.transform, boneWorldMatrices, out Matrix4x4 objToWorld);
                Matrix4x4 normalMat = objToWorld.inverse.transpose;
                for (int i = 0; i < vc; i++)
                {
                    worldPos[i] = objToWorld.MultiplyPoint3x4(localPos[i]);
                    Vector3 wn = normalMat.MultiplyVector(localNrm[i]);
                    float sq = wn.sqrMagnitude;
                    worldNormals[i] = sq > 1e-12f ? wn * (1f / Mathf.Sqrt(sq)) : Vector3.up;
                }
                return worldPos;
            }

            EvaluateSkinned(localPos, localNrm, mesh, skinMats, renderer.transform.localToWorldMatrix, worldPos, worldNormals, null);
            return worldPos;
        }

        public static void EvaluateSkinned(
            Vector3[] localPos,
            Vector3[] localNrm,
            Mesh mesh,
            Matrix4x4[] skinMats,
            Matrix4x4 fallbackWorld,
            Vector3[] outWorldPos,
            Vector3[] outWorldNormals,
            Matrix4x4[] outBlendedMatrices)
        {
            int vc = localPos.Length;
            NativeArray<byte> counts = mesh.GetBonesPerVertex();
            NativeArray<BoneWeight1> weights = mesh.GetAllBoneWeights();

            // Mesh.GetBonesPerVertex() and GetAllBoneWeights() return borrowed Allocator.None views owned by Mesh.
            bool hasVarWeights = counts.IsCreated && counts.Length == vc && weights.IsCreated;
            if (hasVarWeights)
            {
                int cursor = 0;
                for (int v = 0; v < vc; v++)
                {
                    byte c = counts[v];
                    Matrix4x4 m = ZeroMatrix();
                    float wSum = 0f;
                    for (int k = 0; k < c && cursor + k < weights.Length; k++)
                    {
                        BoneWeight1 bw = weights[cursor + k];
                        if (bw.weight <= 0f || (uint)bw.boneIndex >= (uint)skinMats.Length) continue;
                        AccumulateScaledMatrix(ref m, in skinMats[bw.boneIndex], bw.weight);
                        wSum += bw.weight;
                    }
                    cursor += c;

                    if (wSum < 1e-4f) m = fallbackWorld;
                    else if (Mathf.Abs(wSum - 1f) > 1e-4f) ScaleMatrix(ref m, 1f / wSum);

                    if (outBlendedMatrices != null) outBlendedMatrices[v] = m;
                    outWorldPos[v] = m.MultiplyPoint3x4(localPos[v]);
                    if (outWorldNormals != null)
                        outWorldNormals[v] = TransformNormalSafe(in m, localNrm[v]);
                }
                return;
            }

            BoneWeight[] bw4 = mesh.boneWeights;
            bool has4 = bw4 != null && bw4.Length == vc;
            for (int v = 0; v < vc; v++)
            {
                Matrix4x4 m = fallbackWorld;
                if (has4)
                {
                    BoneWeight bw = bw4[v];
                    Matrix4x4 acc = ZeroMatrix();
                    float wSum = 0f;
                    AddWeight(ref acc, ref wSum, skinMats, bw.boneIndex0, bw.weight0);
                    AddWeight(ref acc, ref wSum, skinMats, bw.boneIndex1, bw.weight1);
                    AddWeight(ref acc, ref wSum, skinMats, bw.boneIndex2, bw.weight2);
                    AddWeight(ref acc, ref wSum, skinMats, bw.boneIndex3, bw.weight3);
                    if (wSum >= 1e-4f)
                    {
                        if (Mathf.Abs(wSum - 1f) > 1e-4f) ScaleMatrix(ref acc, 1f / wSum);
                        m = acc;
                    }
                }
                if (outBlendedMatrices != null) outBlendedMatrices[v] = m;
                outWorldPos[v] = m.MultiplyPoint3x4(localPos[v]);
                if (outWorldNormals != null)
                    outWorldNormals[v] = TransformNormalSafe(in m, localNrm[v]);
            }
        }

        private static void AddWeight(ref Matrix4x4 acc, ref float wSum, Matrix4x4[] mats, int idx, float w)
        {
            if (w <= 0f || (uint)idx >= (uint)mats.Length) return;
            AccumulateScaledMatrix(ref acc, in mats[idx], w);
            wSum += w;
        }

        public static Vector3 TransformNormalSafe(in Matrix4x4 m, Vector3 n)
        {
            // Cofactor transpose (adjugate transpose) handles non-uniform scale without requiring matrix.inverse.
            Vector3 c0 = new Vector3(m.m00, m.m10, m.m20);
            Vector3 c1 = new Vector3(m.m01, m.m11, m.m21);
            Vector3 c2 = new Vector3(m.m02, m.m12, m.m22);
            Vector3 r0 = Vector3.Cross(c1, c2);
            Vector3 r1 = Vector3.Cross(c2, c0);
            Vector3 r2 = Vector3.Cross(c0, c1);
            float det = Vector3.Dot(c0, r0);
            Vector3 tn = new Vector3(
                r0.x * n.x + r1.x * n.y + r2.x * n.z,
                r0.y * n.x + r1.y * n.y + r2.y * n.z,
                r0.z * n.x + r1.z * n.y + r2.z * n.z);
            if (det < 0f) tn = -tn;
            float sq = tn.sqrMagnitude;
            if (sq > 1e-16f) return tn * (1f / Mathf.Sqrt(sq));
            Vector3 fallback = m.MultiplyVector(n);
            float fsq = fallback.sqrMagnitude;
            return fsq > 1e-16f ? fallback * (1f / Mathf.Sqrt(fsq)) : Vector3.up;
        }

        public static void PackTop4Weights(Mesh mesh, int vertCount, out Vector4[] outIndices, out Vector4[] outWeights)
        {
            outIndices = new Vector4[vertCount];
            outWeights = new Vector4[vertCount];

            NativeArray<byte> counts = mesh.GetBonesPerVertex();
            NativeArray<BoneWeight1> all = mesh.GetAllBoneWeights();
            // Mesh.GetBonesPerVertex() and GetAllBoneWeights() return borrowed Allocator.None views owned by Mesh.
            if (counts.IsCreated && counts.Length == vertCount && all.IsCreated)
            {
                int cursor = 0;
                for (int v = 0; v < vertCount; v++)
                {
                    byte c = counts[v];
                    int i0 = 0, i1 = 0, i2 = 0, i3 = 0;
                    float w0 = 0f, w1 = 0f, w2 = 0f, w3 = 0f;
                    for (int k = 0; k < c && cursor + k < all.Length; k++)
                    {
                        BoneWeight1 bw = all[cursor + k];
                        if (bw.weight <= 0f) continue;
                        if (bw.weight > w0)
                        {
                            w3 = w2; i3 = i2; w2 = w1; i2 = i1; w1 = w0; i1 = i0; w0 = bw.weight; i0 = bw.boneIndex;
                        }
                        else if (bw.weight > w1)
                        {
                            w3 = w2; i3 = i2; w2 = w1; i2 = i1; w1 = bw.weight; i1 = bw.boneIndex;
                        }
                        else if (bw.weight > w2)
                        {
                            w3 = w2; i3 = i2; w2 = bw.weight; i2 = bw.boneIndex;
                        }
                        else if (bw.weight > w3)
                        {
                            w3 = bw.weight; i3 = bw.boneIndex;
                        }
                    }
                    cursor += c;
                    float sum = w0 + w1 + w2 + w3;
                    if (sum > 1e-6f)
                    {
                        float inv = 1f / sum;
                        w0 *= inv; w1 *= inv; w2 *= inv; w3 *= inv;
                    }
                    outIndices[v] = new Vector4(i0, i1, i2, i3);
                    outWeights[v] = new Vector4(w0, w1, w2, w3);
                }
                return;
            }

            BoneWeight[] bw4 = mesh.boneWeights;
            if (bw4 != null && bw4.Length == vertCount)
            {
                for (int v = 0; v < vertCount; v++)
                {
                    BoneWeight bw = bw4[v];
                    outIndices[v] = new Vector4(bw.boneIndex0, bw.boneIndex1, bw.boneIndex2, bw.boneIndex3);
                    outWeights[v] = new Vector4(bw.weight0, bw.weight1, bw.weight2, bw.weight3);
                }
            }
        }

        private static Matrix4x4 ZeroMatrix()
        {
            return new Matrix4x4();
        }

        private static void AccumulateScaledMatrix(ref Matrix4x4 dst, in Matrix4x4 src, float w)
        {
            dst.m00 += src.m00 * w; dst.m01 += src.m01 * w; dst.m02 += src.m02 * w; dst.m03 += src.m03 * w;
            dst.m10 += src.m10 * w; dst.m11 += src.m11 * w; dst.m12 += src.m12 * w; dst.m13 += src.m13 * w;
            dst.m20 += src.m20 * w; dst.m21 += src.m21 * w; dst.m22 += src.m22 * w; dst.m23 += src.m23 * w;
            dst.m30 += src.m30 * w; dst.m31 += src.m31 * w; dst.m32 += src.m32 * w; dst.m33 += src.m33 * w;
        }

        private static void ScaleMatrix(ref Matrix4x4 dst, float s)
        {
            dst.m00 *= s; dst.m01 *= s; dst.m02 *= s; dst.m03 *= s;
            dst.m10 *= s; dst.m11 *= s; dst.m12 *= s; dst.m13 *= s;
            dst.m20 *= s; dst.m21 *= s; dst.m22 *= s; dst.m23 *= s;
            dst.m30 *= s; dst.m31 *= s; dst.m32 *= s; dst.m33 *= s;
        }
    }

    /// <summary>The spot of a surface that a cloth vertex lay over before the pose changed.</summary>
    internal readonly struct BodySurfaceAnchor
    {
        public const float MinFacingDot = 0.35f;

        public readonly Vector3 Point;
        public readonly Vector3 Normal;
        public readonly float RadiusSq;
        public bool IsValid => RadiusSq > 0f;

        /// <summary>clearance: distance of the vertex to the surface. The spot below a vertex shifts more the higher it floats.</summary>
        public BodySurfaceAnchor(Vector3 point, Vector3 normal, float clearance)
        {
            Point = point;
            Normal = normal;
            float radius = 0.03f + 0.5f * Mathf.Abs(clearance);
            RadiusSq = radius * radius;
        }
    }

    /// <summary>
    /// Flat-array AABB BVH with Baerentzen & Aanaes angle-weighted pseudonormals
    /// for exact O(log M) closest-point signed distance queries on reference surfaces.
    /// </summary>
    internal sealed class BodySurfaceBvh
    {
        private struct BvhNode
        {
            public Vector3 Min;
            public Vector3 Max;
            public int LeftOrStart;
            public int RightOrCount;
            public bool IsLeaf;
        }

        private readonly struct PosKey : IEquatable<PosKey>
        {
            private readonly int x, y, z;
            public PosKey(Vector3 v, float scale = 10000f)
            {
                x = Mathf.RoundToInt(v.x * scale);
                y = Mathf.RoundToInt(v.y * scale);
                z = Mathf.RoundToInt(v.z * scale);
            }
            public bool Equals(PosKey other) => x == other.x && y == other.y && z == other.z;
            public override bool Equals(object obj) => obj is PosKey o && Equals(o);
            public override int GetHashCode()
            {
                unchecked { return (((x * 397) ^ y) * 397) ^ z; }
            }
        }

        private const int LeafMaxTris = 4;

        private readonly Vector3[] _verts;
        private readonly int[] _tris;
        private readonly int _triCount;
        private readonly Vector3[] _faceNormals;
        private readonly Vector3[] _vertPseudoNormals;
        private readonly Vector3[] _edgePseudoNormals; // 3 per triangle: (0,1), (1,2), (2,0)
        private readonly byte[] _triBoundaryFlags;     // bits 0..2: open edges (01,12,20), bits 3..5: open verts (0,1,2)
        private readonly int[] _triOrder;
        private readonly Vector3[] _triMin;
        private readonly Vector3[] _triMax;
        private readonly Vector3[] _triCentroid;
        private readonly BvhNode[] _nodes;
        private int _nodeCount;
        private Vector3[] _restFaceNormals;
        private Vector3[] _restVerts;
        private Vector3[] _restTriMin;
        private Vector3[] _restTriMax;

        public int TriangleCount => _triCount;
        public Vector3[] Vertices => _verts;
        public int[] Triangles => _tris;
        public Vector3 RootMin => _triCount > 0 ? _nodes[0].Min : Vector3.zero;
        public Vector3 RootMax => _triCount > 0 ? _nodes[0].Max : Vector3.zero;

        private const float WorldDegenerateCrossSqThreshold = 1e-16f;

        private BodySurfaceBvh(Vector3[] verts, int[] tris, bool alreadyFiltered = false)
        {
            _verts = verts ?? Array.Empty<Vector3>();
            _tris = alreadyFiltered
                ? (tris ?? Array.Empty<int>())
                : FilterDegenerateTriangles(_verts, tris, WorldDegenerateCrossSqThreshold);
            _triCount = _tris.Length / 3;
            _faceNormals = new Vector3[_triCount];
            _vertPseudoNormals = new Vector3[_verts.Length];
            _edgePseudoNormals = new Vector3[_triCount * 3];
            _triBoundaryFlags = new byte[_triCount];
            _triOrder = new int[_triCount];
            _triMin = new Vector3[_triCount];
            _triMax = new Vector3[_triCount];
            _triCentroid = new Vector3[_triCount];
            _nodes = new BvhNode[Math.Max(1, _triCount * 2)];

            BuildGeometryData();
            if (_triCount > 0)
            {
                BuildRecursive(0, _triCount);
            }
        }

        /// <summary>Stores where each triangle was before the pose changed. restVerts uses the vertex indices of this surface.</summary>
        public void AttachRestSurface(Vector3[] restVerts)
        {
            if (restVerts == null || restVerts.Length != _verts.Length) return;
            var normals = new Vector3[_triCount];
            _restTriMin = new Vector3[_triCount];
            _restTriMax = new Vector3[_triCount];
            for (int t = 0; t < _triCount; t++)
            {
                Vector3 a = restVerts[_tris[t * 3]];
                Vector3 b = restVerts[_tris[t * 3 + 1]];
                Vector3 c = restVerts[_tris[t * 3 + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                float mag = n.magnitude;
                normals[t] = mag > 1e-12f ? n / mag : _faceNormals[t];
                _restTriMin[t] = Vector3.Min(a, Vector3.Min(b, c));
                _restTriMax[t] = Vector3.Max(a, Vector3.Max(b, c));
            }
            _restFaceNormals = normals;
            _restVerts = restVerts;
        }

        private static bool IsDegenerateTriangle(Vector3 a, Vector3 b, Vector3 c, float minCrossSq = WorldDegenerateCrossSqThreshold)
        {
            float crossSq = Vector3.Cross(b - a, c - a).sqrMagnitude;
            return !(crossSq > minCrossSq) || float.IsInfinity(crossSq);
        }

        private static float ComputeObjectDegenerateCrossSq(Vector3[] verts, Mesh mesh)
        {
            float diagSq = mesh != null ? mesh.bounds.size.sqrMagnitude : 0f;
            if (!(diagSq > 1e-16f) && verts != null && verts.Length > 0)
            {
                Vector3 bMin = verts[0];
                Vector3 bMax = verts[0];
                int step = Math.Max(1, verts.Length / 512);
                for (int i = step; i < verts.Length; i += step)
                {
                    bMin = Vector3.Min(bMin, verts[i]);
                    bMax = Vector3.Max(bMax, verts[i]);
                }
                diagSq = (bMax - bMin).sqrMagnitude;
            }
            // Scale-invariant object-space threshold (preserves valid millimeter skin faces on Scale=100 FBXs).
            return Mathf.Max(1e-30f, diagSq * diagSq * 1e-18f);
        }

        private static bool HasAnyActiveBlendShapeWeight(SkinnedMeshRenderer smr, Mesh mesh)
        {
            if (smr == null || mesh == null || mesh.blendShapeCount <= 0) return false;
            int limit = smr.sharedMesh != null
                ? Math.Min(mesh.blendShapeCount, smr.sharedMesh.blendShapeCount)
                : mesh.blendShapeCount;
            for (int s = 0; s < limit; s++)
            {
                if (Mathf.Abs(smr.GetBlendShapeWeight(s)) > 1e-3f)
                    return true;
            }
            return false;
        }

        private static int[] FilterDegenerateTriangles(Vector3[] verts, int[] tris, float minCrossSq = WorldDegenerateCrossSqThreshold)
        {
            if (verts == null || tris == null || verts.Length == 0 || tris.Length < 3)
                return Array.Empty<int>();

            int vc = verts.Length;
            var kept = new List<int>(tris.Length);
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int ia = tris[t];
                int ib = tris[t + 1];
                int ic = tris[t + 2];
                if ((uint)ia >= (uint)vc || (uint)ib >= (uint)vc || (uint)ic >= (uint)vc)
                    continue;
                if (IsDegenerateTriangle(verts[ia], verts[ib], verts[ic], minCrossSq))
                    continue;
                kept.Add(ia);
                kept.Add(ib);
                kept.Add(ic);
            }
            return kept.Count == tris.Length ? tris : kept.ToArray();
        }

        /// <summary>
        /// Filters out degenerate zero-area triangles as well as triangles collapsed to a line or point
        /// by MA Shape Changer / body-hide BlendShapes (shrunk below minAreaRatio of their unblended area).
        /// </summary>
        internal static int[] CollectActiveNonCollapsedTriangles(
            Renderer renderer,
            Mesh mesh,
            bool respectShapes,
            float minAreaRatio = 0.05f,
            Renderer weightSource = null)
        {
            if (mesh == null) return Array.Empty<int>();
            Renderer effectiveRenderer = weightSource ?? renderer;
            bool evalShapes = respectShapes
                && effectiveRenderer is SkinnedMeshRenderer smr
                && HasAnyActiveBlendShapeWeight(smr, mesh);

            if (!evalShapes)
            {
                Vector3[] rawVerts = mesh.vertices;
                int[] allTris = BodyStudioMeshEval.CollectAllTriangles(mesh);
                return FilterDegenerateTriangles(rawVerts, allTris, ComputeObjectDegenerateCrossSq(rawVerts, mesh));
            }

            BodyStudioMeshEval.ReadRestMeshWithBlendShapes(
                renderer, mesh, true, out Vector3[] blendedVerts, out _, weightSource);
            return FilterByTriangleArea(mesh, blendedVerts, minAreaRatio, compareOrigArea: true);
        }

        internal static int[] FilterNonCollapsedTriangles(
            Renderer renderer,
            Mesh mesh,
            Vector3[] blendedVerts,
            bool respectShapes,
            float minAreaRatio = 0.05f,
            Renderer weightSource = null,
            int[] precollectedTris = null)
        {
            if (mesh == null) return Array.Empty<int>();
            Renderer effectiveRenderer = weightSource ?? renderer;
            bool compareOrigArea = respectShapes
                && blendedVerts != null
                && effectiveRenderer is SkinnedMeshRenderer smr
                && HasAnyActiveBlendShapeWeight(smr, mesh);
            return FilterByTriangleArea(mesh, blendedVerts, minAreaRatio, compareOrigArea, precollectedTris);
        }

        private static int[] FilterByTriangleArea(
            Mesh mesh,
            Vector3[] blendedVerts,
            float minAreaRatio,
            bool compareOrigArea,
            int[] precollectedTris = null)
        {
            int[] allTris = precollectedTris ?? BodyStudioMeshEval.CollectAllTriangles(mesh);
            Vector3[] checkVerts = blendedVerts ?? mesh.vertices;
            if (checkVerts == null || checkVerts.Length == 0 || allTris.Length < 3)
                return Array.Empty<int>();

            float objMinCrossSq = ComputeObjectDegenerateCrossSq(checkVerts, mesh);
            if (!compareOrigArea)
                return FilterDegenerateTriangles(checkVerts, allTris, objMinCrossSq);

            Vector3[] unblendedVerts = mesh.vertices;
            if (unblendedVerts == null || unblendedVerts.Length != blendedVerts.Length)
                return FilterDegenerateTriangles(checkVerts, allTris, objMinCrossSq);

            float ratio = float.IsNaN(minAreaRatio) || minAreaRatio < 0f ? 0f : minAreaRatio;
            float minAreaRatioSq = ratio * ratio;
            int vc = blendedVerts.Length;

            // Weld unblended vertices (scale-invariant) and detect vertices pulled into collapsed (< minAreaRatio)
            // edges by body-hide BlendShapes (e.g. Hip_OFF, Knee_OFF, MA ShapeChanger), so stretched conical
            // transition/cap triangles bridging unhidden rims to collapsed bone points are excluded cleanly.
            float diagSq = mesh.bounds.size.sqrMagnitude;
            if (!(diagSq > 1e-16f))
            {
                Vector3 bMin = unblendedVerts[0], bMax = unblendedVerts[0];
                int step = Math.Max(1, vc / 512);
                for (int i = step; i < vc; i += step)
                {
                    bMin = Vector3.Min(bMin, unblendedVerts[i]);
                    bMax = Vector3.Max(bMax, unblendedVerts[i]);
                }
                diagSq = (bMax - bMin).sqrMagnitude;
            }
            float diag = Mathf.Sqrt(Mathf.Max(1e-24f, diagSq));
            float weldScale = 15000f / Mathf.Max(1e-6f, diag);
            float minOrigEdgeSq = Mathf.Max(1e-28f, diagSq * 1e-12f);

            var unblendedWeld = new int[vc];
            var weldLookup = new Dictionary<PosKey, int>(vc);
            int weldCount = 0;
            for (int i = 0; i < vc; i++)
            {
                var key = new PosKey(unblendedVerts[i], weldScale);
                if (!weldLookup.TryGetValue(key, out int wid))
                {
                    wid = weldCount++;
                    weldLookup.Add(key, wid);
                }
                unblendedWeld[i] = wid;
            }

            var collapsedWeld = new bool[weldCount];
            for (int t = 0; t + 2 < allTris.Length; t += 3)
            {
                int ia = allTris[t];
                int ib = allTris[t + 1];
                int ic = allTris[t + 2];
                if ((uint)ia >= (uint)vc || (uint)ib >= (uint)vc || (uint)ic >= (uint)vc)
                    continue;
                MarkCollapsedEdgeVertices(unblendedVerts, blendedVerts, unblendedWeld, collapsedWeld, ia, ib, minOrigEdgeSq, minAreaRatioSq);
                MarkCollapsedEdgeVertices(unblendedVerts, blendedVerts, unblendedWeld, collapsedWeld, ib, ic, minOrigEdgeSq, minAreaRatioSq);
                MarkCollapsedEdgeVertices(unblendedVerts, blendedVerts, unblendedWeld, collapsedWeld, ic, ia, minOrigEdgeSq, minAreaRatioSq);
            }

            var kept = new List<int>(allTris.Length);

            for (int t = 0; t + 2 < allTris.Length; t += 3)
            {
                int ia = allTris[t];
                int ib = allTris[t + 1];
                int ic = allTris[t + 2];
                if ((uint)ia >= (uint)vc || (uint)ib >= (uint)vc || (uint)ic >= (uint)vc)
                    continue;

                if (collapsedWeld[unblendedWeld[ia]]
                    || collapsedWeld[unblendedWeld[ib]]
                    || collapsedWeld[unblendedWeld[ic]])
                    continue;

                float curCrossSq = Vector3.Cross(
                    blendedVerts[ib] - blendedVerts[ia],
                    blendedVerts[ic] - blendedVerts[ia]).sqrMagnitude;
                if (!(curCrossSq > objMinCrossSq) || float.IsInfinity(curCrossSq))
                    continue;

                float origCrossSq = Vector3.Cross(
                    unblendedVerts[ib] - unblendedVerts[ia],
                    unblendedVerts[ic] - unblendedVerts[ia]).sqrMagnitude;
                if (!float.IsNaN(origCrossSq) && !float.IsInfinity(origCrossSq)
                    && origCrossSq > objMinCrossSq
                    && curCrossSq < origCrossSq * minAreaRatioSq)
                    continue;

                kept.Add(ia);
                kept.Add(ib);
                kept.Add(ic);
            }

            return kept.Count == allTris.Length ? allTris : kept.ToArray();
        }

        private static void MarkCollapsedEdgeVertices(
            Vector3[] unblended,
            Vector3[] blended,
            int[] unblendedWeld,
            bool[] collapsedWeld,
            int i0,
            int i1,
            float minOrigEdgeSq,
            float minRatioSq)
        {
            float origSq = (unblended[i1] - unblended[i0]).sqrMagnitude;
            if (!(origSq > minOrigEdgeSq) || float.IsInfinity(origSq)) return;
            float curSq = (blended[i1] - blended[i0]).sqrMagnitude;
            if (curSq >= origSq * minRatioSq) return;

            float minMoveSq = origSq * 0.16f;
            if ((blended[i0] - unblended[i0]).sqrMagnitude >= minMoveSq)
                collapsedWeld[unblendedWeld[i0]] = true;
            if ((blended[i1] - unblended[i1]).sqrMagnitude >= minMoveSq)
                collapsedWeld[unblendedWeld[i1]] = true;
        }

        internal static byte[] ComputeTriangleBoundaryFlags(Vector3[] verts, int[] tris)
        {
            int triCount = tris != null ? tris.Length / 3 : 0;
            if (verts == null || verts.Length == 0 || triCount == 0)
                return Array.Empty<byte>();

            int vc = verts.Length;
            Vector3 bMin = verts[0], bMax = verts[0];
            int step = Math.Max(1, vc / 512);
            for (int i = step; i < vc; i += step)
            {
                bMin = Vector3.Min(bMin, verts[i]);
                bMax = Vector3.Max(bMax, verts[i]);
            }
            float diag = (bMax - bMin).magnitude;
            float weldScale = diag > 1e-6f ? (15000f / diag) : 10000f;

            var weldId = new int[vc];
            var posToWeld = new Dictionary<PosKey, int>(vc);
            int weldCount = 0;
            for (int i = 0; i < vc; i++)
            {
                var key = new PosKey(verts[i], weldScale);
                if (!posToWeld.TryGetValue(key, out int id))
                {
                    id = weldCount++;
                    posToWeld.Add(key, id);
                }
                weldId[i] = id;
            }

            var edgeCounts = new Dictionary<ulong, int>(triCount * 2, MacaronEdgeKeyComparer.Instance);
            for (int t = 0; t < triCount; t++)
            {
                int ia = tris[t * 3];
                int ib = tris[t * 3 + 1];
                int ic = tris[t * 3 + 2];
                if ((uint)ia >= (uint)vc || (uint)ib >= (uint)vc || (uint)ic >= (uint)vc) continue;
                int wa = weldId[ia], wb = weldId[ib], wc = weldId[ic];
                if (wa == wb || wb == wc || wc == wa) continue;
                IncrementEdgeCount(edgeCounts, wa, wb);
                IncrementEdgeCount(edgeCounts, wb, wc);
                IncrementEdgeCount(edgeCounts, wc, wa);
            }

            var openWeld = new bool[weldCount];
            foreach (var kv in edgeCounts)
            {
                if (kv.Value != 1) continue;
                openWeld[(int)(kv.Key >> 32)] = true;
                openWeld[(int)(kv.Key & 0xFFFFFFFFu)] = true;
            }

            var flags = new byte[triCount];
            for (int t = 0; t < triCount; t++)
            {
                int ia = tris[t * 3];
                int ib = tris[t * 3 + 1];
                int ic = tris[t * 3 + 2];
                if ((uint)ia >= (uint)vc || (uint)ib >= (uint)vc || (uint)ic >= (uint)vc) continue;
                int wa = weldId[ia], wb = weldId[ib], wc = weldId[ic];
                byte f = 0;
                if (wa != wb && edgeCounts.TryGetValue(EdgeKey(wa, wb), out int c0) && c0 == 1) f |= 1;
                if (wb != wc && edgeCounts.TryGetValue(EdgeKey(wb, wc), out int c1) && c1 == 1) f |= 2;
                if (wc != wa && edgeCounts.TryGetValue(EdgeKey(wc, wa), out int c2) && c2 == 1) f |= 4;
                if (openWeld[wa]) f |= 8;
                if (openWeld[wb]) f |= 16;
                if (openWeld[wc]) f |= 32;
                flags[t] = f;
            }
            return flags;
        }

        private static void IncrementEdgeCount(Dictionary<ulong, int> map, int w0, int w1)
        {
            if (w0 == w1) return;
            ulong key = EdgeKey(w0, w1);
            map.TryGetValue(key, out int c);
            map[key] = c + 1;
        }

        public static BodySurfaceBvh BuildFromRenderers(
            IReadOnlyList<Renderer> renderers,
            bool respectActiveBlendShapes,
            IReadOnlyDictionary<Transform, Matrix4x4> boneWorldMatrices = null)
        {
            var vertList = new List<Vector3>(16384);
            var triList = new List<int>(49152);

            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                Mesh mesh = BodyStudioClothingDetector.GetSharedMesh(r);
                if (mesh == null || mesh.vertexCount == 0) continue;

                BodyStudioMeshEval.ReadRestMeshWithBlendShapes(
                    r, mesh, respectActiveBlendShapes, out Vector3[] localPos, out Vector3[] localNrm);
                int[] activeTris = FilterNonCollapsedTriangles(r, mesh, localPos, respectActiveBlendShapes);
                if (activeTris.Length < 3) continue;

                Vector3[] worldPos = BodyStudioMeshEval.EvaluateWorldPositionsFromRest(
                    r, mesh, localPos, localNrm, boneWorldMatrices, out _);
                int baseVertex = vertList.Count;
                vertList.AddRange(worldPos);

                for (int t = 0; t + 2 < activeTris.Length; t += 3)
                {
                    int a = activeTris[t];
                    int b = activeTris[t + 1];
                    int c = activeTris[t + 2];
                    if ((uint)a >= (uint)worldPos.Length || (uint)b >= (uint)worldPos.Length || (uint)c >= (uint)worldPos.Length)
                        continue;
                    if (IsDegenerateTriangle(worldPos[a], worldPos[b], worldPos[c], WorldDegenerateCrossSqThreshold))
                        continue;
                    triList.Add(baseVertex + a);
                    triList.Add(baseVertex + b);
                    triList.Add(baseVertex + c);
                }
            }

            return new BodySurfaceBvh(vertList.ToArray(), triList.ToArray(), alreadyFiltered: true);
        }

        public static BodySurfaceBvh BuildFromWorldSurface(Vector3[] verts, int[] tris)
        {
            if (verts == null || tris == null || verts.Length == 0 || tris.Length < 3)
                return new BodySurfaceBvh(Array.Empty<Vector3>(), Array.Empty<int>(), alreadyFiltered: true);
            return new BodySurfaceBvh(verts, FilterDegenerateTriangles(verts, tris), alreadyFiltered: true);
        }

        public static BodySurfaceBvh BuildFromWorldSurfaces(IReadOnlyList<(Vector3[] verts, int[] tris)> surfaces)
        {
            if (surfaces == null || surfaces.Count == 0)
                return new BodySurfaceBvh(Array.Empty<Vector3>(), Array.Empty<int>(), alreadyFiltered: true);

            var vertList = new List<Vector3>(16384);
            var triList = new List<int>(49152);
            for (int i = 0; i < surfaces.Count; i++)
            {
                Vector3[] v = surfaces[i].verts;
                int[] t = surfaces[i].tris;
                if (v == null || t == null || v.Length == 0 || t.Length < 3) continue;
                int baseV = vertList.Count;
                vertList.AddRange(v);
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    int a = t[k];
                    int b = t[k + 1];
                    int c = t[k + 2];
                    if ((uint)a >= (uint)v.Length || (uint)b >= (uint)v.Length || (uint)c >= (uint)v.Length)
                        continue;
                    if (IsDegenerateTriangle(v[a], v[b], v[c]))
                        continue;
                    triList.Add(baseV + a);
                    triList.Add(baseV + b);
                    triList.Add(baseV + c);
                }
            }
            return new BodySurfaceBvh(vertList.ToArray(), triList.ToArray(), alreadyFiltered: true);
        }

        private void BuildGeometryData()
        {
            // Weld positions to compute continuous angle-weighted vertex and edge pseudonormals across UV seams.
            int vc = _verts.Length;
            if (vc == 0 || _triCount == 0) return;

            Vector3 gMin = _verts[0], gMax = _verts[0];
            int step = Math.Max(1, vc / 512);
            for (int i = step; i < vc; i += step)
            {
                gMin = Vector3.Min(gMin, _verts[i]);
                gMax = Vector3.Max(gMax, _verts[i]);
            }
            float diag = (gMax - gMin).magnitude;
            float weldScale = diag > 1e-6f ? (15000f / diag) : 10000f;

            var weldId = new int[vc];
            var posToWeld = new Dictionary<PosKey, int>(vc);
            var weldCount = 0;
            for (int i = 0; i < vc; i++)
            {
                var key = new PosKey(_verts[i], weldScale);
                if (!posToWeld.TryGetValue(key, out int id))
                {
                    id = weldCount++;
                    posToWeld.Add(key, id);
                }
                weldId[i] = id;
            }

            var weldNormSum = new Vector3[weldCount];
            var edgeNormSum = new Dictionary<ulong, Vector3>(_triCount * 2, MacaronEdgeKeyComparer.Instance);
            var edgeCounts = new Dictionary<ulong, int>(_triCount * 2, MacaronEdgeKeyComparer.Instance);

            for (int t = 0; t < _triCount; t++)
            {
                _triOrder[t] = t;
                int ia = _tris[t * 3];
                int ib = _tris[t * 3 + 1];
                int ic = _tris[t * 3 + 2];

                Vector3 a = _verts[ia];
                Vector3 b = _verts[ib];
                Vector3 c = _verts[ic];

                _triMin[t] = Vector3.Min(a, Vector3.Min(b, c));
                _triMax[t] = Vector3.Max(a, Vector3.Max(b, c));
                _triCentroid[t] = (a + b + c) * (1f / 3f);

                Vector3 ab = b - a;
                Vector3 ac = c - a;
                Vector3 bc = c - b;
                Vector3 cross = Vector3.Cross(ab, ac);
                float crossMag = cross.magnitude;
                if (!(crossMag > 1e-12f))
                {
                    continue;
                }
                Vector3 fn = cross * (1f / crossMag);
                _faceNormals[t] = fn;

                float angA = SafeAngle(ab, ac);
                float angB = SafeAngle(-ab, bc);
                float angC = SafeAngle(-ac, -bc);

                int wa = weldId[ia], wb = weldId[ib], wc = weldId[ic];
                weldNormSum[wa] += fn * angA;
                weldNormSum[wb] += fn * angB;
                weldNormSum[wc] += fn * angC;

                AccumulateEdgeNormal(edgeNormSum, wa, wb, fn);
                AccumulateEdgeNormal(edgeNormSum, wb, wc, fn);
                AccumulateEdgeNormal(edgeNormSum, wc, wa, fn);
                IncrementEdgeCount(edgeCounts, wa, wb);
                IncrementEdgeCount(edgeCounts, wb, wc);
                IncrementEdgeCount(edgeCounts, wc, wa);
            }

            var openWeld = new bool[weldCount];
            foreach (var kv in edgeCounts)
            {
                if (kv.Value != 1) continue;
                openWeld[(int)(kv.Key >> 32)] = true;
                openWeld[(int)(kv.Key & 0xFFFFFFFFu)] = true;
            }

            for (int i = 0; i < vc; i++)
            {
                Vector3 n = weldNormSum[weldId[i]];
                float sq = n.sqrMagnitude;
                _vertPseudoNormals[i] = sq > 1e-16f ? n * (1f / Mathf.Sqrt(sq)) : Vector3.zero;
            }

            for (int t = 0; t < _triCount; t++)
            {
                int ia = _tris[t * 3];
                int ib = _tris[t * 3 + 1];
                int ic = _tris[t * 3 + 2];
                int wa = weldId[ia], wb = weldId[ib], wc = weldId[ic];
                _edgePseudoNormals[t * 3 + 0] = LookupEdgeNormal(edgeNormSum, wa, wb, _faceNormals[t]);
                _edgePseudoNormals[t * 3 + 1] = LookupEdgeNormal(edgeNormSum, wb, wc, _faceNormals[t]);
                _edgePseudoNormals[t * 3 + 2] = LookupEdgeNormal(edgeNormSum, wc, wa, _faceNormals[t]);

                byte f = 0;
                if (wa != wb && edgeCounts.TryGetValue(EdgeKey(wa, wb), out int c0) && c0 == 1) f |= 1;
                if (wb != wc && edgeCounts.TryGetValue(EdgeKey(wb, wc), out int c1) && c1 == 1) f |= 2;
                if (wc != wa && edgeCounts.TryGetValue(EdgeKey(wc, wa), out int c2) && c2 == 1) f |= 4;
                if (openWeld[wa]) f |= 8;
                if (openWeld[wb]) f |= 16;
                if (openWeld[wc]) f |= 32;
                _triBoundaryFlags[t] = f;
            }
        }

        private static float SafeAngle(Vector3 u, Vector3 v)
        {
            float lu = u.magnitude;
            float lv = v.magnitude;
            if (lu <= 1e-8f || lv <= 1e-8f) return 0f;
            float d = Mathf.Clamp(Vector3.Dot(u, v) / (lu * lv), -1f, 1f);
            return Mathf.Acos(d);
        }

        private static void AccumulateEdgeNormal(Dictionary<ulong, Vector3> map, int w0, int w1, Vector3 fn)
        {
            if (w0 == w1) return;
            ulong key = EdgeKey(w0, w1);
            map.TryGetValue(key, out Vector3 acc);
            map[key] = acc + fn;
        }

        private static Vector3 LookupEdgeNormal(Dictionary<ulong, Vector3> map, int w0, int w1, Vector3 fallback)
        {
            if (w0 == w1) return fallback;
            if (map.TryGetValue(EdgeKey(w0, w1), out Vector3 acc))
            {
                float sq = acc.sqrMagnitude;
                if (sq > 1e-16f) return acc * (1f / Mathf.Sqrt(sq));
            }
            return fallback;
        }

        private static ulong EdgeKey(int a, int b)
        {
            int lo = a < b ? a : b;
            int hi = a < b ? b : a;
            return ((ulong)(uint)lo << 32) | (uint)hi;
        }

        private int BuildRecursive(int start, int count)
        {
            int nodeIdx = _nodeCount++;
            Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            Vector3 cMin = bMin;
            Vector3 cMax = bMax;

            for (int i = start; i < start + count; i++)
            {
                int t = _triOrder[i];
                bMin = Vector3.Min(bMin, _triMin[t]);
                bMax = Vector3.Max(bMax, _triMax[t]);
                cMin = Vector3.Min(cMin, _triCentroid[t]);
                cMax = Vector3.Max(cMax, _triCentroid[t]);
            }

            if (count <= LeafMaxTris)
            {
                _nodes[nodeIdx] = new BvhNode
                {
                    Min = bMin,
                    Max = bMax,
                    LeftOrStart = start,
                    RightOrCount = count,
                    IsLeaf = true
                };
                return nodeIdx;
            }

            Vector3 cExt = cMax - cMin;
            int axis = cExt.x >= cExt.y && cExt.x >= cExt.z ? 0 : (cExt.y >= cExt.z ? 1 : 2);
            float split = 0.5f * (cMin[axis] + cMax[axis]);

            int mid = start;
            for (int i = start; i < start + count; i++)
            {
                int t = _triOrder[i];
                if (_triCentroid[t][axis] < split)
                {
                    int tmp = _triOrder[mid];
                    _triOrder[mid] = t;
                    _triOrder[i] = tmp;
                    mid++;
                }
            }

            if (mid == start || mid == start + count)
                mid = start + count / 2;

            int left = BuildRecursive(start, mid - start);
            int right = BuildRecursive(mid, start + count - mid);

            _nodes[nodeIdx] = new BvhNode
            {
                Min = bMin,
                Max = bMax,
                LeftOrStart = left,
                RightOrCount = right,
                IsLeaf = false
            };
            return nodeIdx;
        }

        public bool QueryClosest(
            Vector3 p,
            out float signedDist,
            out Vector3 outwardNormal,
            out Vector3 closestPoint,
            int[] stackScratch)
        {
            return QueryClosest(p, float.MaxValue, out signedDist, out outwardNormal, out closestPoint, stackScratch);
        }

        public bool QueryClosest(
            Vector3 p,
            float maxDistSq,
            out float signedDist,
            out Vector3 outwardNormal,
            out Vector3 closestPoint,
            int[] stackScratch)
        {
            return QueryClosestNear(p, maxDistSq, default, out signedDist, out outwardNormal, out closestPoint, stackScratch);
        }

        /// <summary>
        /// Closest point among the triangles that belong to <paramref name="anchor"/>: those that were near it and faced the
        /// same way before the pose changed. A point next to one leg never finds the other leg, however far they overlap.
        /// Needs <see cref="AttachRestSurface"/>; the default anchor accepts every triangle.
        /// </summary>
        public bool QueryClosestNear(
            Vector3 p,
            float maxDistSq,
            in BodySurfaceAnchor anchor,
            out float signedDist,
            out Vector3 outwardNormal,
            out Vector3 closestPoint,
            int[] stackScratch)
        {
            return QueryFiltered(p, maxDistSq, in anchor, null, null, Vector3.zero, out signedDist, out outwardNormal, out closestPoint, stackScratch);
        }

        /// <summary>
        /// <see cref="QueryClosestNear"/> for another garment. Leaves out the triangles that had restPos behind them before the
        /// pose changed, because they lay on top of it, and those that touch one of the ignored vertices.
        /// </summary>
        public bool QueryClosestUnder(
            Vector3 p,
            float maxDistSq,
            in BodySurfaceAnchor anchor,
            Vector3 restPos,
            bool[] ignoredVerts,
            out float signedDist,
            out Vector3 outwardNormal,
            out Vector3 closestPoint,
            int[] stackScratch)
        {
            return QueryFiltered(p, maxDistSq, in anchor, restPos, ignoredVerts, Vector3.zero, out signedDist, out outwardNormal, out closestPoint, stackScratch);
        }

        /// <summary>
        /// Closest point of the part of this surface that lies under p and faces <paramref name="up"/>, the direction away from
        /// the skin. The underside of a bow above p or the lining of a jacket around it does not count.
        /// </summary>
        public bool QueryBelow(
            Vector3 p, Vector3 up, float maxDistSq, bool[] ignoredVerts,
            out float dist, out Vector3 normal, out Vector3 closestPoint, int[] stackScratch)
        {
            return QueryFiltered(p, maxDistSq, default, null, ignoredVerts, up, out dist, out normal, out closestPoint, stackScratch) && dist > 0f;
        }

        /// <summary>Whether a line from p along <paramref name="up"/> goes out through this surface within maxDist.</summary>
        public bool Covers(Vector3 p, Vector3 up, float maxDist, int[] stackScratch)
        {
            if (_triCount == 0) return false;
            Vector3 end = p + up * maxDist;
            Vector3 segMin = Vector3.Min(p, end);
            Vector3 segMax = Vector3.Max(p, end);

            int sp = 0;
            stackScratch[sp++] = 0;
            while (sp > 0)
            {
                ref readonly BvhNode node = ref _nodes[stackScratch[--sp]];
                if (!AabbOverlaps(segMin, segMax, node.Min, node.Max)) continue;
                if (!node.IsLeaf)
                {
                    if (sp + 1 < stackScratch.Length)
                    {
                        stackScratch[sp++] = node.LeftOrStart;
                        stackScratch[sp++] = node.RightOrCount;
                    }
                    continue;
                }

                int last = node.LeftOrStart + node.RightOrCount;
                for (int k = node.LeftOrStart; k < last; k++)
                {
                    int t = _triOrder[k];
                    float facing = Vector3.Dot(_faceNormals[t], up);
                    if (facing <= 1e-4f) continue;
                    Vector3 a = _verts[_tris[t * 3]];
                    float along = Vector3.Dot(a - p, _faceNormals[t]) / facing;
                    if (along <= 0f || along > maxDist) continue;
                    Vector3 b = _verts[_tris[t * 3 + 1]];
                    Vector3 c = _verts[_tris[t * 3 + 2]];
                    Vector3 hit = p + up * along;
                    if (Vector3.Dot(Vector3.Cross(b - a, hit - a), _faceNormals[t]) >= 0f
                        && Vector3.Dot(Vector3.Cross(c - b, hit - b), _faceNormals[t]) >= 0f
                        && Vector3.Dot(Vector3.Cross(a - c, hit - c), _faceNormals[t]) >= 0f)
                        return true;
                }
            }
            return false;
        }

        private bool QueryFiltered(
            Vector3 p,
            float maxDistSq,
            in BodySurfaceAnchor anchor,
            Vector3? restPos,
            bool[] ignoredVerts,
            Vector3 up,    // only what lies under p along this direction, zero: everything
            out float signedDist,
            out Vector3 outwardNormal,
            out Vector3 closestPoint,
            int[] stackScratch)
        {
            if (_triCount == 0 || AabbDistSq(p, _nodes[0].Min, _nodes[0].Max) >= maxDistSq)
            {
                signedDist = 1f;
                outwardNormal = Vector3.up;
                closestPoint = p;
                return false;
            }

            bool useAnchor = anchor.IsValid && _restFaceNormals != null;
            bool useUp = up != Vector3.zero;
            bool useRestPos = useAnchor && restPos.HasValue;
            Vector3 rest = restPos.GetValueOrDefault();
            float bestDistSq = maxDistSq;
            int bestTri = -1;
            int bestRegionKind = 2;
            Vector3 bestQ = p;
            Vector3 bestPseudo = Vector3.up;

            int sp = 0;
            stackScratch[sp++] = 0;

            while (sp > 0)
            {
                int nIdx = stackScratch[--sp];
                ref readonly BvhNode node = ref _nodes[nIdx];
                if (AabbDistSq(p, node.Min, node.Max) >= bestDistSq) continue;

                if (node.IsLeaf)
                {
                    int end = node.LeftOrStart + node.RightOrCount;
                    for (int k = node.LeftOrStart; k < end; k++)
                    {
                        int t = _triOrder[k];
                        if (useAnchor
                            && (Vector3.Dot(_restFaceNormals[t], anchor.Normal) < BodySurfaceAnchor.MinFacingDot
                                || AabbDistSq(anchor.Point, _restTriMin[t], _restTriMax[t]) > anchor.RadiusSq))
                            continue;
                        if (useUp && Vector3.Dot(_faceNormals[t], up) <= 0f) continue;
                        int ia = _tris[t * 3];
                        int ib = _tris[t * 3 + 1];
                        int ic = _tris[t * 3 + 2];
                        if (ignoredVerts != null && (ignoredVerts[ia] || ignoredVerts[ib] || ignoredVerts[ic])) continue;
                        if (useRestPos && Vector3.Dot(rest - _restVerts[ia], _restFaceNormals[t]) < 0f) continue;

                        Vector3 q = ClosestPointOnTriangle(
                            p, _verts[ia], _verts[ib], _verts[ic],
                            out int regionKind, out int regionLocalIdx);
                        if (useUp && Vector3.Dot(p - q, up) <= 0f) continue;

                        float dSq = (p - q).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            if (regionKind != 2)
                            {
                                Vector3 candDiff = p - q;
                                Vector3 va = _verts[ia];
                                Vector3 vb = _verts[ib];
                                Vector3 vc = _verts[ic];
                                Vector3 fn = _faceNormals[t];
                                float dNrm = Vector3.Dot(candDiff, fn);
                                Vector3 dTan = candDiff - fn * dNrm;
                                float maxEdgeSq = Mathf.Max(
                                    (vb - va).sqrMagnitude,
                                    Mathf.Max((vc - vb).sqrMagnitude, (va - vc).sqrMagnitude));
                                float minOverhang = Mathf.Clamp(0.25f * Mathf.Sqrt(maxEdgeSq), 0.0005f, 0.003f);
                                bool triTouchesOpenRim = _triBoundaryFlags[t] != 0;
                                float overhangThresh = triTouchesOpenRim
                                    ? Mathf.Max(minOverhang, 0.45f * Mathf.Abs(dNrm))
                                    : Mathf.Max(minOverhang * 1.5f, 1.15f * Mathf.Abs(dNrm));
                                if (dTan.sqrMagnitude > overhangThresh * overhangThresh)
                                    continue;
                            }
                            bestDistSq = dSq;
                            bestTri = t;
                            bestRegionKind = regionKind;
                            bestQ = q;
                            bestPseudo = SelectPseudonormal(t, ia, ib, ic, regionKind, regionLocalIdx);
                        }
                    }
                }
                else
                {
                    int left = node.LeftOrStart;
                    int right = node.RightOrCount;
                    float dL = AabbDistSq(p, _nodes[left].Min, _nodes[left].Max);
                    float dR = AabbDistSq(p, _nodes[right].Min, _nodes[right].Max);

                    if (dL < dR)
                    {
                        if (dR < bestDistSq && sp < stackScratch.Length) stackScratch[sp++] = right;
                        if (dL < bestDistSq && sp < stackScratch.Length) stackScratch[sp++] = left;
                    }
                    else
                    {
                        if (dL < bestDistSq && sp < stackScratch.Length) stackScratch[sp++] = left;
                        if (dR < bestDistSq && sp < stackScratch.Length) stackScratch[sp++] = right;
                    }
                }
            }

            if (bestTri < 0)
            {
                signedDist = 1f;
                outwardNormal = Vector3.up;
                closestPoint = p;
                return false;
            }

            Vector3 diff = p - bestQ;

            float dist = Mathf.Sqrt(bestDistSq);
            float sign = Vector3.Dot(diff, bestPseudo) >= 0f ? 1f : -1f;
            signedDist = sign * dist;
            closestPoint = bestQ;

            if (sign > 0f && dist > 1e-5f)
            {
                Vector3 dir = diff * (1f / dist);
                outwardNormal = Vector3.Dot(dir, bestPseudo) > 0.85f ? dir : bestPseudo;
            }
            else
            {
                outwardNormal = bestPseudo;
            }
            return true;
        }

        /// <summary>
        /// Finds the closest triangle that lies above or below p like another cloth layer: the offset runs along both the normal
        /// at p and the face normal, and no corner is marked with ringId (the direct neighbourhood of p). Returns -1 if none.
        /// </summary>
        public int QueryStackedTriangle(
            Vector3 p, Vector3 normal, float maxDist, int[] vertToWeld, int[] ringMark, int ringId, int[] stackScratch)
        {
            const float sameSpotSq = 1e-10f;
            const float minAlong = 0.7f;
            float bestDistSq = maxDist * maxDist;
            int bestTri = -1;
            if (_triCount == 0) return -1;

            int sp = 0;
            stackScratch[sp++] = 0;
            while (sp > 0)
            {
                ref readonly BvhNode node = ref _nodes[stackScratch[--sp]];
                if (AabbDistSq(p, node.Min, node.Max) >= bestDistSq) continue;
                if (!node.IsLeaf)
                {
                    if (sp + 2 <= stackScratch.Length)
                    {
                        stackScratch[sp++] = node.LeftOrStart;
                        stackScratch[sp++] = node.RightOrCount;
                    }
                    continue;
                }

                int end = node.LeftOrStart + node.RightOrCount;
                for (int k = node.LeftOrStart; k < end; k++)
                {
                    int t = _triOrder[k];
                    int ia = _tris[t * 3], ib = _tris[t * 3 + 1], ic = _tris[t * 3 + 2];
                    Vector3 diff = p - ClosestPointOnTriangle(p, _verts[ia], _verts[ib], _verts[ic], out _, out _);
                    float dSq = diff.sqrMagnitude;
                    if (dSq >= bestDistSq) continue;
                    if (ringMark[vertToWeld[ia]] == ringId || ringMark[vertToWeld[ib]] == ringId || ringMark[vertToWeld[ic]] == ringId)
                        continue;
                    if (dSq > sameSpotSq)
                    {
                        float min = minAlong * Mathf.Sqrt(dSq);
                        if (Mathf.Abs(Vector3.Dot(diff, normal)) < min || Mathf.Abs(Vector3.Dot(diff, _faceNormals[t])) < min) continue;
                    }
                    bestDistSq = dSq;
                    bestTri = t;
                }
            }
            return bestTri;
        }

        public static bool QueryMultiBvh(
            IReadOnlyList<BodySurfaceBvh> bvhs,
            Vector3 p,
            float maxDistSq,
            out float signedDist,
            out Vector3 outwardNormal,
            out Vector3 closestPoint,
            int[] stackScratch)
        {
            return QueryMultiBvhNear(bvhs, p, maxDistSq, default, out signedDist, out outwardNormal, out closestPoint, stackScratch);
        }

        public static bool QueryMultiBvhNear(
            IReadOnlyList<BodySurfaceBvh> bvhs,
            Vector3 p,
            float maxDistSq,
            in BodySurfaceAnchor anchor,
            out float signedDist,
            out Vector3 outwardNormal,
            out Vector3 closestPoint,
            int[] stackScratch)
        {
            signedDist = 1f;
            outwardNormal = Vector3.up;
            closestPoint = p;
            if (bvhs == null || bvhs.Count == 0) return false;

            float bestDistSq = maxDistSq;
            bool found = false;

            for (int i = 0; i < bvhs.Count; i++)
            {
                BodySurfaceBvh bvh = bvhs[i];
                if (bvh == null || bvh.TriangleCount == 0) continue;
                if (AabbDistSq(p, bvh.RootMin, bvh.RootMax) >= bestDistSq) continue;

                if (bvh.QueryClosestNear(p, bestDistSq, in anchor, out float sd, out Vector3 n, out Vector3 q, stackScratch))
                {
                    float dSq = sd * sd;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        signedDist = sd;
                        outwardNormal = n;
                        closestPoint = q;
                        found = true;
                    }
                }
            }

            return found;
        }

        public static bool AabbOverlaps(Vector3 minA, Vector3 maxA, Vector3 minB, Vector3 maxB)
        {
            return minA.x <= maxB.x && maxA.x >= minB.x
                && minA.y <= maxB.y && maxA.y >= minB.y
                && minA.z <= maxB.z && maxA.z >= minB.z;
        }

        private Vector3 SelectPseudonormal(int tri, int ia, int ib, int ic, int regionKind, int localIdx)
        {
            // regionKind: 0 = vertex, 1 = edge, 2 = face
            if (regionKind == 0)
            {
                Vector3 vn = localIdx == 0 ? _vertPseudoNormals[ia]
                    : (localIdx == 1 ? _vertPseudoNormals[ib] : _vertPseudoNormals[ic]);
                return vn.sqrMagnitude > 0.5f ? vn : _faceNormals[tri];
            }
            if (regionKind == 1)
            {
                Vector3 en = _edgePseudoNormals[tri * 3 + localIdx];
                return en.sqrMagnitude > 0.5f ? en : _faceNormals[tri];
            }
            return _faceNormals[tri];
        }

        public static float AabbDistSq(Vector3 p, Vector3 min, Vector3 max)
        {
            float dx = p.x < min.x ? min.x - p.x : (p.x > max.x ? p.x - max.x : 0f);
            float dy = p.y < min.y ? min.y - p.y : (p.y > max.y ? p.y - max.y : 0f);
            float dz = p.z < min.z ? min.z - p.z : (p.z > max.z ? p.z - max.z : 0f);
            return dx * dx + dy * dy + dz * dz;
        }

        // Ericson Voronoi-region closest point on triangle (a, b, c)
        private static Vector3 ClosestPointOnTriangle(
            Vector3 p, Vector3 a, Vector3 b, Vector3 c,
            out int regionKind, out int localIdx)
        {
            Vector3 ab = b - a;
            Vector3 ac = c - a;
            Vector3 ap = p - a;
            float d1 = Vector3.Dot(ab, ap);
            float d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f)
            {
                regionKind = 0; localIdx = 0;
                return a;
            }

            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp);
            float d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3)
            {
                regionKind = 0; localIdx = 1;
                return b;
            }

            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                float denomAb = d1 - d3;
                float v = denomAb > 1e-12f ? d1 / denomAb : 0f;
                regionKind = 1; localIdx = 0; // edge ab
                return a + v * ab;
            }

            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp);
            float d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6)
            {
                regionKind = 0; localIdx = 2;
                return c;
            }

            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                float denomAc = d2 - d6;
                float w = denomAc > 1e-12f ? d2 / denomAc : 0f;
                regionKind = 1; localIdx = 2; // edge ca
                return a + w * ac;
            }

            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
            {
                float denomBc = (d4 - d3) + (d5 - d6);
                float w = denomBc > 1e-12f ? (d4 - d3) / denomBc : 0f;
                regionKind = 1; localIdx = 1; // edge bc
                return b + w * (c - b);
            }

            float sumBary = va + vb + vc;
            if (sumBary <= 1e-12f)
            {
                regionKind = 0; localIdx = 0;
                return a;
            }
            float denom = 1f / sumBary;
            float bv = vb * denom;
            float bw = vc * denom;
            regionKind = 2; localIdx = 0;
            return a + ab * bv + ac * bw;
        }
    }

    /// <summary>
    /// Welded cloth topology graph storing resolution-independent Laplacian weights,
    /// dihedral crease attenuation [20 deg, 40 deg], and rigid accessory islands.
    /// </summary>
    internal sealed class BodyClothGraph
    {
        private readonly struct PosKey : IEquatable<PosKey>
        {
            private readonly int x, y, z;
            public PosKey(Vector3 v, float invCell = 10000f)
            {
                x = Mathf.RoundToInt(v.x * invCell);
                y = Mathf.RoundToInt(v.y * invCell);
                z = Mathf.RoundToInt(v.z * invCell);
            }
            public bool Equals(PosKey other) => x == other.x && y == other.y && z == other.z;
            public override bool Equals(object obj) => obj is PosKey o && Equals(o);
            public override int GetHashCode()
            {
                unchecked { return (((x * 397) ^ y) * 397) ^ z; }
            }
        }

        public readonly int OrigVertCount;
        public readonly int WeldCount;
        public readonly int[] VertToWeld;
        public readonly int[][] WeldToVerts;

        // CSR adjacency on welded vertices
        public readonly int[] AdjOffsets;
        public readonly int[] AdjNeighbors;
        public readonly float[] AdjEdgeWeights;   // full PCG weight (with h^4 + crease vector preservation)
        public readonly float[] AdjSmoothWeights; // GPU K3 smoothing weight (attenuated across >40 deg creases)
        public readonly float[] VertStiffness;    // per-weld (h_ref / h_i)^4 clamped
        public readonly float[] OrigVertStiffness;

        // Per weld, where its joints to other cloth layers start in the adjacency (after its mesh edges). Null without joints.
        public int[] LinkStart { get; private set; }

        // Rigid islands (in welded vertex indices)
        public readonly List<int[]> RigidIslands = new List<int[]>();
        public readonly bool[] IsWeldRigid;
        public bool HasSewnRigidPiece { get; private set; }    // a locked submesh that shares mesh edges with soft cloth
        internal BodyClothGuard.RigidPieces RigidPieces;       // rest data of the islands, made when first needed

        // Original CSR for GPU K3 (indexed by original vertex index)
        public readonly uint[] OrigAdjOffsets;
        public readonly uint[] OrigAdjNeighbors;
        public readonly float[] OrigAdjSmoothWeights;

        private BodyClothGraph(
            int origVertCount,
            int weldCount,
            int[] vertToWeld,
            int[][] weldToVerts,
            int[] adjOffsets,
            int[] adjNeighbors,
            float[] adjEdgeWeights,
            float[] adjSmoothWeights,
            float[] vertStiffness,
            bool[] isWeldRigid,
            uint[] origAdjOffsets,
            uint[] origAdjNeighbors,
            float[] origAdjSmoothWeights)
        {
            OrigVertCount = origVertCount;
            WeldCount = weldCount;
            VertToWeld = vertToWeld;
            WeldToVerts = weldToVerts;
            AdjOffsets = adjOffsets;
            AdjNeighbors = adjNeighbors;
            AdjEdgeWeights = adjEdgeWeights;
            AdjSmoothWeights = adjSmoothWeights;
            VertStiffness = vertStiffness;
            IsWeldRigid = isWeldRigid;
            OrigAdjOffsets = origAdjOffsets;
            OrigAdjNeighbors = origAdjNeighbors;
            OrigAdjSmoothWeights = origAdjSmoothWeights;

            OrigVertStiffness = new float[origVertCount];
            for (int v = 0; v < origVertCount; v++)
            {
                OrigVertStiffness[v] = vertStiffness[vertToWeld[v]];
            }
        }

        internal void AddRigidIslands(List<int[]> islands)
        {
            RigidIslands.AddRange(islands);
            for (int i = 0; i < islands.Count; i++)
            {
                foreach (int w in islands[i])
                {
                    for (int e = AdjOffsets[w]; e < AdjOffsets[w + 1]; e++)
                    {
                        if (!IsWeldRigid[AdjNeighbors[e]]) HasSewnRigidPiece = true;
                    }
                }
            }
        }

        /// <summary>A copy whose solver adjacency also joins the given weld pairs. The preview arrays stay as they are.</summary>
        public BodyClothGraph WithLinks(List<(int a, int b)> links)
        {
            if (links == null || links.Count == 0) return this;

            var extra = new int[WeldCount + 1];
            for (int i = 0; i < links.Count; i++)
            {
                extra[links[i].a]++;
                extra[links[i].b]++;
            }
            var offsets = new int[WeldCount + 1];
            for (int w = 0; w < WeldCount; w++)
                offsets[w + 1] = offsets[w] + (AdjOffsets[w + 1] - AdjOffsets[w]) + extra[w];

            int total = offsets[WeldCount];
            var neighbors = new int[total];
            var edgeWeights = new float[total];
            var smoothWeights = new float[total];
            var next = new int[WeldCount];
            var linkStart = new int[WeldCount];
            for (int w = 0; w < WeldCount; w++)
            {
                int count = AdjOffsets[w + 1] - AdjOffsets[w];
                Array.Copy(AdjNeighbors, AdjOffsets[w], neighbors, offsets[w], count);
                Array.Copy(AdjEdgeWeights, AdjOffsets[w], edgeWeights, offsets[w], count);
                Array.Copy(AdjSmoothWeights, AdjOffsets[w], smoothWeights, offsets[w], count);
                next[w] = linkStart[w] = offsets[w] + count;
            }
            for (int i = 0; i < links.Count; i++)
            {
                (int a, int b) = links[i];
                float weight = 0.5f * (VertStiffness[a] + VertStiffness[b]);
                neighbors[next[a]] = b;
                edgeWeights[next[a]] = weight;
                smoothWeights[next[a]++] = 1f;
                neighbors[next[b]] = a;
                edgeWeights[next[b]] = weight;
                smoothWeights[next[b]++] = 1f;
            }

            var linked = new BodyClothGraph(
                OrigVertCount, WeldCount, VertToWeld, WeldToVerts,
                offsets, neighbors, edgeWeights, smoothWeights,
                VertStiffness, IsWeldRigid,
                OrigAdjOffsets, OrigAdjNeighbors, OrigAdjSmoothWeights);
            linked.LinkStart = linkStart;
            linked.RigidIslands.AddRange(RigidIslands);
            linked.HasSewnRigidPiece = HasSewnRigidPiece;
            return linked;
        }

        private static float ComputeMeshToWorldScale(Renderer renderer, Mesh mesh)
        {
            if (renderer is SkinnedMeshRenderer smr && smr != null && mesh != null)
            {
                Transform[] bones = smr.bones;
                Matrix4x4[] bindposes = mesh.bindposes;
                if (bones != null && bindposes != null)
                {
                    int count = Mathf.Min(bones.Length, bindposes.Length);
                    if (count > 0)
                    {
                        var scales = new List<float>(count);
                        for (int i = 0; i < count; i++)
                        {
                            Transform b = bones[i];
                            if (b == null) continue;
                            Matrix4x4 m = b.localToWorldMatrix * bindposes[i];
                            float sx = new Vector3(m.m00, m.m10, m.m20).magnitude;
                            float sy = new Vector3(m.m01, m.m11, m.m21).magnitude;
                            float sz = new Vector3(m.m02, m.m12, m.m22).magnitude;
                            float ms = Mathf.Max(sx, Mathf.Max(sy, sz));
                            if (ms > 1e-4f && !float.IsNaN(ms) && !float.IsInfinity(ms))
                                scales.Add(ms);
                        }
                        if (scales.Count > 0)
                        {
                            scales.Sort();
                            return scales[scales.Count / 2];
                        }
                    }
                }
            }
            if (renderer != null)
            {
                Vector3 ls = renderer.transform.lossyScale;
                float ms = Mathf.Max(Mathf.Abs(ls.x), Mathf.Max(Mathf.Abs(ls.y), Mathf.Abs(ls.z)));
                if (ms > 1e-4f) return ms;
            }
            return 1f;
        }

        public static BodyClothGraph Build(
            Renderer renderer,
            Mesh mesh,
            Vector3[] restPositions,
            BodyClothSettings settings)
        {
            int vc = restPositions.Length;
            float worldScale = ComputeMeshToWorldScale(renderer, mesh);
            float invWeldCell = 10000f * worldScale;
            double ws2 = (double)worldScale * worldScale;
            float minTriAreaSq = (float)(1e-16 / (ws2 * ws2));
            float minEdgeLen = 1e-6f / worldScale;
            float minH = 1e-5f / worldScale;
            var vertToWeld = new int[vc];
            var posMap = new Dictionary<PosKey, int>(vc);
            int weldCount = 0;

            for (int v = 0; v < vc; v++)
            {
                var key = new PosKey(restPositions[v], invWeldCell);
                if (!posMap.TryGetValue(key, out int wid))
                {
                    wid = weldCount++;
                    posMap.Add(key, wid);
                }
                vertToWeld[v] = wid;
            }

            var weldMemberCounts = new int[weldCount];
            for (int v = 0; v < vc; v++) weldMemberCounts[vertToWeld[v]]++;
            var weldToVerts = new int[weldCount][];
            for (int w = 0; w < weldCount; w++) weldToVerts[w] = new int[weldMemberCounts[w]];
            Array.Clear(weldMemberCounts, 0, weldCount);
            for (int v = 0; v < vc; v++)
            {
                int w = vertToWeld[v];
                weldToVerts[w][weldMemberCounts[w]++] = v;
            }

            var weldPos = new Vector3[weldCount];
            for (int w = 0; w < weldCount; w++)
                weldPos[w] = restPositions[weldToVerts[w][0]];

            // Collect triangle adjacency & dihedral angles across welded edges.
            var edgeFaces = new Dictionary<ulong, (Vector3 n0, int count, Vector3 n1)>(vc * 3, MacaronEdgeKeyComparer.Instance);
            var manualRigidWeld = new bool[weldCount];
            Material[] mats = renderer != null ? renderer.sharedMaterials : null;
            int subCount = mesh.subMeshCount;

            for (int sm = 0; sm < subCount; sm++)
            {
                if (mesh.GetTopology(sm) != MeshTopology.Triangles) continue;
                int[] tris = mesh.GetTriangles(sm);
                Material mat = mats != null && sm < mats.Length ? mats[sm] : null;
                bool lockedSubMesh = settings != null && settings.IsSubMeshLockedRigid(renderer, sm, mat);

                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int ia = tris[t], ib = tris[t + 1], ic = tris[t + 2];
                    if ((uint)ia >= (uint)vc || (uint)ib >= (uint)vc || (uint)ic >= (uint)vc) continue;
                    int wa = vertToWeld[ia], wb = vertToWeld[ib], wc = vertToWeld[ic];
                    if (lockedSubMesh)
                    {
                        manualRigidWeld[wa] = true;
                        manualRigidWeld[wb] = true;
                        manualRigidWeld[wc] = true;
                    }
                    if (wa == wb || wb == wc || wc == wa) continue;

                    Vector3 fn = Vector3.Cross(weldPos[wb] - weldPos[wa], weldPos[wc] - weldPos[wa]);
                    float sq = fn.sqrMagnitude;
                    if (sq <= minTriAreaSq) continue;
                    fn *= 1f / Mathf.Sqrt(sq);

                    RegisterEdgeFace(edgeFaces, wa, wb, fn);
                    RegisterEdgeFace(edgeFaces, wb, wc, fn);
                    RegisterEdgeFace(edgeFaces, wc, wa, fn);
                }
            }

            // Build unique undirected neighbor lists per welded vertex.
            var nbrLists = new List<(int nbr, float len, float dihedralDeg)>[weldCount];
            for (int w = 0; w < weldCount; w++) nbrLists[w] = new List<(int, float, float)>(6);

            float creaseMin = settings != null ? settings.creaseMinDeg : 20f;
            float creaseMax = settings != null ? settings.creaseMaxDeg : 40f;

            foreach (var kv in edgeFaces)
            {
                int a = (int)(kv.Key >> 32);
                int b = (int)(kv.Key & 0xFFFFFFFFu);
                float len = Vector3.Distance(weldPos[a], weldPos[b]);
                if (len < minEdgeLen) continue;

                float dihedralDeg = 0f;
                if (kv.Value.count >= 2)
                {
                    float d = Mathf.Clamp(Vector3.Dot(kv.Value.n0, kv.Value.n1), -1f, 1f);
                    dihedralDeg = Mathf.Acos(d) * Mathf.Rad2Deg;
                }

                nbrLists[a].Add((b, len, dihedralDeg));
                nbrLists[b].Add((a, len, dihedralDeg));
            }

            // Compute local mean edge length h_i and median reference h_ref.
            var localH = new float[weldCount];
            var validH = new List<float>(weldCount);
            for (int w = 0; w < weldCount; w++)
            {
                var list = nbrLists[w];
                if (list.Count == 0) continue;
                float sumL = 0f;
                for (int k = 0; k < list.Count; k++) sumL += list[k].len;
                float h = sumL / list.Count;
                localH[w] = h;
                if (h > minH) validH.Add(h);
            }

            float hRef = 0.01f / worldScale;
            if (validH.Count > 0)
            {
                validH.Sort();
                hRef = Mathf.Max(1e-4f / worldScale, validH[validH.Count / 2]);
            }

            var vertStiff = new float[weldCount];
            for (int w = 0; w < weldCount; w++)
            {
                float h = localH[w] > minH ? localH[w] : hRef;
                float ratio = hRef / h;
                float pow4 = ratio * ratio * ratio * ratio;
                vertStiff[w] = Mathf.Clamp(pow4, 0.05f, 25f);
            }

            // Build welded CSR arrays.
            var adjOffsets = new int[weldCount + 1];
            int totalEdges = 0;
            for (int w = 0; w < weldCount; w++)
            {
                adjOffsets[w] = totalEdges;
                totalEdges += nbrLists[w].Count;
            }
            adjOffsets[weldCount] = totalEdges;

            var adjNeighbors = new int[totalEdges];
            var adjEdgeWeights = new float[totalEdges];
            var adjSmoothWeights = new float[totalEdges];

            for (int w = 0; w < weldCount; w++)
            {
                var list = nbrLists[w];
                int at = adjOffsets[w];
                for (int k = 0; k < list.Count; k++)
                {
                    int nb = list[k].nbr;
                    float deg = list[k].dihedralDeg;
                    float smoothT = SmoothStep(creaseMin, creaseMax, deg);
                    float smoothFactor = 1f - smoothT;

                    float baseStiff = 0.5f * (vertStiff[w] + vertStiff[nb]);
                    // Above 40 deg: boost relative edge-vector weight to preserve pleats/collars while attenuating cross-crease smoothing.
                    float edgeVecWeight = baseStiff * Mathf.Lerp(1f, 3.0f, smoothT);

                    adjNeighbors[at] = nb;
                    adjEdgeWeights[at] = edgeVecWeight;
                    adjSmoothWeights[at] = Mathf.Max(0.02f, smoothFactor);
                    at++;
                }
            }

            // Connected components & rigid island detection.
            var isWeldRigid = new bool[weldCount];
            var rigidIslands = new List<int[]>();
            DetectRigidIslands(mesh, vc, weldCount, weldToVerts, weldPos, nbrLists, manualRigidWeld, settings, worldScale, isWeldRigid, rigidIslands);

            // Build original-vertex CSR for GPU K3_SmoothField (zero-allocation per-frame).
            var origOffsets = new uint[vc + 1];
            int origTotal = 0;
            for (int v = 0; v < vc; v++)
            {
                origOffsets[v] = (uint)origTotal;
                int w = vertToWeld[v];
                origTotal += nbrLists[w].Count;
            }
            origOffsets[vc] = (uint)origTotal;

            var origNeighbors = new uint[origTotal];
            var origSmoothWeights = new float[origTotal];
            for (int v = 0; v < vc; v++)
            {
                int w = vertToWeld[v];
                int wStart = adjOffsets[w];
                int wEnd = adjOffsets[w + 1];
                uint oAt = origOffsets[v];
                for (int e = wStart; e < wEnd; e++)
                {
                    int nbW = adjNeighbors[e];
                    origNeighbors[oAt] = (uint)weldToVerts[nbW][0];
                    origSmoothWeights[oAt] = adjSmoothWeights[e];
                    oAt++;
                }
            }

            var result = new BodyClothGraph(
                vc, weldCount, vertToWeld, weldToVerts,
                adjOffsets, adjNeighbors, adjEdgeWeights, adjSmoothWeights,
                vertStiff, isWeldRigid,
                origOffsets, origNeighbors, origSmoothWeights);
            result.AddRigidIslands(rigidIslands);
            return result;
        }

        private static void DetectRigidIslands(
            Mesh mesh,
            int origVertCount,
            int wc,
            int[][] weldToVerts,
            Vector3[] weldPos,
            List<(int nbr, float len, float dihedralDeg)>[] nbrLists,
            bool[] manualRigidWeld,
            BodyClothSettings settings,
            float worldScale,
            bool[] isWeldRigid,
            List<int[]> rigidIslands)
        {
            bool autoDetect = settings == null || settings.autoDetectRigidIslands;

            // Gather distinct active bone indices per welded vertex for bone-spread check.
            int[] primaryBone = new int[wc];
            for (int i = 0; i < wc; i++) primaryBone[i] = -1;
            if (autoDetect && mesh != null)
            {
                BoneWeight[] bw4 = mesh.boneWeights;
                if (bw4 != null && bw4.Length == origVertCount)
                {
                    for (int w = 0; w < wc; w++)
                    {
                        BoneWeight bw = bw4[weldToVerts[w][0]];
                        if (bw.weight0 >= bw.weight1 && bw.weight0 >= bw.weight2 && bw.weight0 >= bw.weight3 && bw.weight0 > 0.05f)
                            primaryBone[w] = bw.boneIndex0;
                        else if (bw.weight1 >= bw.weight2 && bw.weight1 >= bw.weight3 && bw.weight1 > 0.05f)
                            primaryBone[w] = bw.boneIndex1;
                        else if (bw.weight2 >= bw.weight3 && bw.weight2 > 0.05f)
                            primaryBone[w] = bw.boneIndex2;
                        else if (bw.weight3 > 0.05f)
                            primaryBone[w] = bw.boneIndex3;
                    }
                }
            }

            var visited = new bool[wc];
            var queue = new Queue<int>(256);
            var comp = new List<int>(256);
            var compBones = new HashSet<int>();
            int maxAutoVerts = Math.Max(4, wc / 4);    // the size below decides: a detailed bell has thousands of vertices

            for (int start = 0; start < wc; start++)
            {
                if (visited[start]) continue;
                visited[start] = true;
                queue.Clear();
                comp.Clear();
                compBones.Clear();
                queue.Enqueue(start);

                bool hasManualRigid = false;
                Vector3 bMin = weldPos[start];
                Vector3 bMax = weldPos[start];

                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    comp.Add(cur);
                    if (manualRigidWeld[cur]) hasManualRigid = true;
                    if (primaryBone[cur] >= 0) compBones.Add(primaryBone[cur]);
                    bMin = Vector3.Min(bMin, weldPos[cur]);
                    bMax = Vector3.Max(bMax, weldPos[cur]);

                    var nbrs = nbrLists[cur];
                    for (int k = 0; k < nbrs.Count; k++)
                    {
                        int nb = nbrs[k].nbr;
                        if (!visited[nb])
                        {
                            visited[nb] = true;
                            queue.Enqueue(nb);
                        }
                    }
                }

                float diag = Vector3.Distance(bMin, bMax) * worldScale;
                bool isAutoRigid = autoDetect
                    && comp.Count >= 4
                    && comp.Count <= maxAutoVerts
                    && diag > 1e-4f
                    && diag <= 0.065f
                    && compBones.Count <= 2;

                if (isAutoRigid)
                {
                    int[] island = comp.ToArray();
                    rigidIslands.Add(island);
                    for (int i = 0; i < island.Length; i++)
                        isWeldRigid[island[i]] = true;
                }
                else if (hasManualRigid)
                {
                    // The lock covers its own vertices only, not the rest of the garment they are connected to.
                    for (int i = 0; i < comp.Count; i++)
                    {
                        if (!manualRigidWeld[comp[i]] || isWeldRigid[comp[i]]) continue;
                        var island = new List<int> { comp[i] };
                        isWeldRigid[comp[i]] = true;
                        for (int at = 0; at < island.Count; at++)
                        {
                            var nbrs = nbrLists[island[at]];
                            for (int k = 0; k < nbrs.Count; k++)
                            {
                                int nb = nbrs[k].nbr;
                                if (!manualRigidWeld[nb] || isWeldRigid[nb]) continue;
                                isWeldRigid[nb] = true;
                                island.Add(nb);
                            }
                        }
                        rigidIslands.Add(island.ToArray());
                    }
                }
            }
        }

        private static void RegisterEdgeFace(
            Dictionary<ulong, (Vector3 n0, int count, Vector3 n1)> map,
            int a, int b, Vector3 fn)
        {
            ulong key = a < b
                ? (((ulong)(uint)a << 32) | (uint)b)
                : (((ulong)(uint)b << 32) | (uint)a);

            if (map.TryGetValue(key, out var entry))
            {
                if (entry.count == 1)
                    map[key] = (entry.n0, 2, fn);
                else
                    map[key] = (entry.n0, entry.count + 1, entry.n1);
            }
            else
            {
                map.Add(key, (fn, 1, fn));
            }
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float span = Mathf.Max(1e-4f, edge1 - edge0);
            float t = Mathf.Clamp01((x - edge0) / span);
            return t * t * (3f - 2f * t);
        }
    }
}
