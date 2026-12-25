#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using System.Linq;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// Clothes that are taken off and put on in game. What lies under them has to know whether they are there, or it would step
    /// back from the camera and leave room for clothes that nobody sees. Every animation that switches such clothes switches a
    /// number in the materials below them as well, with the same keys, so both always agree: whatever menu, layer or tool it
    /// comes from, and without a parameter of its own. UV6 names a group for every vertex, and the texture of the breasts lists
    /// for each group which clothes cover it and what has to be on for those to be seen. mcr_indent.hlsl reads both.
    /// </summary>
    internal sealed class MacaronIndentSwitches
    {
        internal const string Property = "_MCR_IndentWorn";
        const int Vectors = 6;
        // The first half is on in a material that says nothing about it, the second half off.
        const int Half = 2 * Vectors, Slots = 2 * Half;
        const int FirstGroup = 2, LastGroup = 63;         // 0: covered, or nothing to cover. 1: bare for good.
        const int Terms = 63;
        const int Never = -2, Always = -1;

        sealed class Switch
        {
            public bool on;                     // while the avatar is built
            public bool changes;
            public readonly List<(AnimationClip clip, Transform root, EditorCurveBinding binding)> curves = new List<(AnimationClip, Transform, EditorCurveBinding)>();
            public int id = -1, slot = -1, count;
        }

        sealed class Key
        {
            public int[] needs;                 // sorted
            public int count;
            public readonly HashSet<Renderer> renderers = new HashSet<Renderer>();
            public List<int[]> terms;           // of switches that got a place
            public byte group;
        }

        readonly GameObject avatar;
        readonly List<Switch> switches = new List<Switch>();
        readonly int[][] of;                    // per renderer: what has to be on for it to be seen. Null: never seen
        readonly bool[] worn;
        readonly List<int[]> needs = new List<int[]>();
        readonly Dictionary<string, int> needIds = new Dictionary<string, int>();
        readonly Dictionary<string, Key> keys = new Dictionary<string, Key>();
        readonly List<List<int[]>> groups = new List<List<int[]>>();

        /// <summary>Nothing here is ever switched.</summary>
        public bool None { get { return switches.Count == 0; } }

        public MacaronIndentSwitches(GameObject avatar, List<Renderer> renderers)
        {
            this.avatar = avatar;
            of = new int[renderers.Count][];
            worn = new bool[renderers.Count];
            var found = new Dictionary<UnityEngine.Object, Switch>();
            Transform top = avatar.transform;
            foreach (Renderer r in renderers)
            {
                if (!found.ContainsKey(r)) found[r] = new Switch { on = r.enabled };
                for (Transform t = r.transform; t != null && t != top; t = t.parent)
                    if (!found.ContainsKey(t.gameObject)) found[t.gameObject] = new Switch { on = t.gameObject.activeSelf };
            }
            var reachable = new Dictionary<Transform, bool>();
            foreach (MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar))
            {
                if (scoped.Clip == null) continue;
                Transform root = scoped.PathRoot != null ? scoped.PathRoot : top;
                foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(scoped.Clip))
                {
                    bool active = b.propertyName == "m_IsActive" && b.type == typeof(GameObject);
                    if (!active && (b.propertyName != "m_Enabled" || !typeof(Renderer).IsAssignableFrom(b.type))) continue;
                    Transform t = string.IsNullOrEmpty(b.path) ? root : root.Find(b.path);
                    if (t == null) continue;
                    UnityEngine.Object target = active ? t.gameObject : (UnityEngine.Object)t.GetComponent(b.type);
                    if (target == null || !found.TryGetValue(target, out Switch s)) continue;
                    AnimationCurve curve = AnimationUtility.GetEditorCurve(scoped.Clip, b);
                    if (curve == null || curve.length == 0) continue;
                    s.curves.Add((scoped.Clip, root, b));
                    foreach (Keyframe k in curve.keys) s.changes |= k.value > 0.5f != s.on;
                    // An animator further down cannot reach everything. Then this one stays as it is now.
                    if (!reachable.TryGetValue(root, out bool all)) reachable[root] = all = renderers.All(r => PathOf(r, root) != null);
                    if (!all) s.id = -2;
                }
            }
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                worn[i] = r.enabled && r.gameObject.activeInHierarchy;
                var ids = new List<int>();
                bool never = Asks(found[r], ids);
                for (Transform t = r.transform; t != null && t != top; t = t.parent) never |= Asks(found[t.gameObject], ids);
                if (never) continue;
                ids.Sort();
                of[i] = ids.ToArray();
            }
        }

        // True when this keeps it out of sight for good.
        bool Asks(Switch s, List<int> ids)
        {
            if (!s.changes || s.id == -2) return !s.on;
            if (s.id < 0) { s.id = switches.Count; switches.Add(s); }
            ids.Add(s.id);
            return false;
        }

        static string PathOf(Renderer r, Transform root)
        {
            if (!r.transform.IsChildOf(root)) return null;
            string path = AnimationUtility.CalculateTransformPath(r.transform, root);
            // Two objects of the same name: an animation finds the first one.
            return (path.Length == 0 ? root : root.Find(path)) == r.transform && r.GetComponent(r.GetType()) == r ? path : null;
        }

        /// <summary>For something on one renderer: per renderer that could cover it, when that one is seen while this one is.</summary>
        public int[] Between(int renderer)
        {
            var result = new int[of.Length];
            for (int i = 0; i < of.Length; i++)
            {
                if (of[i] == null) { result[i] = Never; continue; }
                int[] rest = of[renderer] == null ? of[i] : of[i].Except(of[renderer]).ToArray();
                if (rest.Length == 0) { result[i] = of[renderer] == null && !worn[i] ? Never : Always; continue; }
                string name = Name(rest);
                if (!needIds.TryGetValue(name, out int id)) { needIds[name] = id = needs.Count; needs.Add(rest); }
                result[i] = id;
            }
            return result;
        }

        /// <summary>Collects what covers one vertex. False: something always does, so there is nothing to ask.</summary>
        public static bool Add(int code, List<int> found)
        {
            if (code == Always) return false;
            if (code >= 0 && !found.Contains(code)) found.Add(code);
            return true;
        }

        static string Name(IEnumerable<int> ids) { return string.Join(",", ids); }

        public object KeyOf(int[] found, Renderer r)
        {
            string name = Name(found);
            if (!keys.TryGetValue(name, out Key key)) keys[name] = key = new Key { needs = found };
            key.count++;
            key.renderers.Add(r);
            return key;
        }

        /// <summary>Once every vertex has asked. The clothes over the most vertices come first, should there be too many.</summary>
        public void Settle()
        {
            foreach (Key k in keys.Values)
                foreach (int id in k.needs.SelectMany(n => needs[n]).Distinct()) switches[id].count += k.count;
            var free = new[] { 0, Half };
            Switch[] wanted = switches.Where(s => s.count > 0).OrderByDescending(s => s.count).ThenBy(s => s.id).ToArray();
            void Place(Switch s, int half) { if (s.slot < 0 && free[half] < (half + 1) * Half) s.slot = free[half]++; }
            // What is on now and finds no place would cover for good, so nothing else may take its half before all of them had their turn.
            foreach (Switch s in wanted) Place(s, s.on ? 0 : 1);
            foreach (Switch s in wanted) Place(s, s.on ? 1 : 0);
            foreach (Key k in keys.Values)
            {
                k.terms = new List<int[]>();
                foreach (int n in k.needs)
                {
                    // Without a place it counts as it is now.
                    if (needs[n].Any(id => switches[id].slot < 0 && !switches[id].on)) continue;
                    k.terms.Add(needs[n].Where(id => switches[id].slot >= 0).ToArray());
                }
                // A blouse of an outfit says nothing new where its skirt, which only needs the outfit, covers too.
                k.terms = k.terms.Where((t, i) => !k.terms.Where((o, j) => j != i && o.All(t.Contains) && (o.Length < t.Length || j < i)).Any())
                    .OrderBy(Name, StringComparer.Ordinal).ToList();
            }
            foreach (var same in keys.Values.Where(k => k.terms.Count > 0 && k.terms.Count <= Terms && k.terms.All(t => t.Length > 0))
                .GroupBy(k => string.Join(";", k.terms.Select(t => Name(t)))).OrderByDescending(g => g.Sum(k => k.count)).ThenBy(g => g.Key, StringComparer.Ordinal))
            {
                if (groups.Count > LastGroup - FirstGroup) break;
                foreach (Key k in same) k.group = (byte)(FirstGroup + groups.Count);
                groups.Add(same.First().terms);
            }
        }

        /// <summary>0: stays as it is now.</summary>
        public static byte GroupOf(object key) { return ((Key)key).group; }

        /// <summary>The animations, the texture and the materials, once all of them are final.</summary>
        public void Write(Func<UnityEngine.Object, bool> isTemporary, Action<UnityEngine.Object> save)
        {
            var asks = new Dictionary<Switch, HashSet<Renderer>>();
            foreach (Key k in keys.Values.Where(k => k.group > 0))
                foreach (int id in k.terms.SelectMany(t => t).Distinct())
                {
                    if (!asks.TryGetValue(switches[id], out HashSet<Renderer> set)) asks[switches[id]] = set = new HashSet<Renderer>();
                    set.UnionWith(k.renderers);
                }
            if (asks.Count == 0) return;
            var session = new MacaronBuildClipUtility.BuildClipSession(avatar, isTemporary, save);
            var added = new Dictionary<(AnimationClip, Transform), List<(EditorCurveBinding, AnimationCurve)>>();
            foreach (Switch s in switches)
            {
                if (!asks.TryGetValue(s, out HashSet<Renderer> set)) continue;
                foreach ((AnimationClip clip, Transform root, EditorCurveBinding binding) in s.curves)
                {
                    AnimationCurve curve = Stepped(AnimationUtility.GetEditorCurve(clip, binding));
                    if (!added.TryGetValue((clip, root), out var list)) added[(clip, root)] = list = new List<(EditorCurveBinding, AnimationCurve)>();
                    foreach (Renderer r in set)
                        if (r != null) list.Add((EditorCurveBinding.FloatCurve(PathOf(r, root), r.GetType(), "material." + Property + s.slot / 4 + "." + "xyzw"[s.slot % 4]), curve));
                }
            }
            foreach (var x in added)
                AnimationUtility.SetEditorCurves(session.GetWritableClip(x.Key.Item1, x.Key.Item2), x.Value.Select(c => c.Item1).ToArray(), x.Value.Select(c => c.Item2).ToArray());
            session.CommitRebindings();

            var renderers = new HashSet<Renderer>(asks.Values.SelectMany(s => s));
            foreach (Material m in Materials(renderers).Where(isTemporary))
                foreach (Switch s in asks.Keys)
                {
                    Vector4 v = m.GetVector(Property + s.slot / 4);
                    v[s.slot % 4] = s.on ? 1f : 0f;
                    m.SetVector(Property + s.slot / 4, v);
                }
        }

        // Something is there or not, also between two keys.
        static AnimationCurve Stepped(AnimationCurve from)
        {
            var curve = new AnimationCurve(from.keys) { preWrapMode = from.preWrapMode, postWrapMode = from.postWrapMode };
            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyBroken(curve, i, true);
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
            }
            return curve;
        }

        // The ones they wear and the ones an animation gives them.
        HashSet<Material> Materials(ICollection<Renderer> renderers)
        {
            var result = new HashSet<Material>();
            void Take(Material m) { if (m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast) && m.HasProperty(Property + 0)) result.Add(m); }
            foreach (Renderer r in renderers) foreach (Material m in r.sharedMaterials) Take(m);
            foreach (MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar))
            {
                Transform root = scoped.PathRoot != null ? scoped.PathRoot : avatar.transform;
                foreach (EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(scoped.Clip))
                {
                    if (!typeof(Renderer).IsAssignableFrom(b.type) || !MacaronBuildClipUtility.TryParseMaterialSlotIndex(b.propertyName, out _)) continue;
                    Transform t = string.IsNullOrEmpty(b.path) ? root : root.Find(b.path);
                    if (t == null || !(t.GetComponent(b.type) is Renderer r) || !renderers.Contains(r)) continue;
                    foreach (ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(scoped.Clip, b)) Take(k.value as Material);
                }
            }
            return result;
        }

        /// <summary>
        /// The third quarter of the texture of the breasts: a column per group, a row per piece of clothing over it. Red, green
        /// and blue hold what has to be on for that one, eight switches each. No alpha ends the list. After this the texture is
        /// final, and nothing needs it in main memory any longer.
        /// </summary>
        public static void Seal(MacaronIndentSwitches switches, IEnumerable<Renderer> renderers)
        {
            foreach (Texture2D picture in renderers.Where(r => r != null).SelectMany(r => r.sharedMaterials)
                .Where(m => m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast)).Select(m => m.GetTexture("_MCR_IndentBreastShape") as Texture2D).Where(t => t != null).Distinct().ToList())
            {
                if (!picture.isReadable) continue;
                if (switches != null)
                    for (int g = 0; g < switches.groups.Count; g++)
                        for (int i = 0; i < switches.groups[g].Count; i++)
                        {
                            var need = new Vector3Int();
                            foreach (int id in switches.groups[g][i])
                            {
                                int slot = switches.switches[id].slot;
                                need[slot / 8] |= 1 << slot % 8;
                            }
                            picture.SetPixel(FirstGroup + g, picture.width + i, new Color(need.x, need.y, need.z, 1f));
                        }
                picture.Apply(false, true);
                EditorUtility.SetDirty(picture);
            }
        }
    }
}
#endif
