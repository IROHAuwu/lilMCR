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
    /// number in the materials below them as well, with the same curve, so both always agree: whatever menu, layer or tool it
    /// comes from, also half way between two animations, and without a parameter of its own. The number is the value of the
    /// object less what it was in the build. So zero is always right as long as no animation has a say, and zero is what an
    /// animator with Write Defaults takes when the first material of the renderer is another shader's. UV6 names a group for every vertex, and the texture of the breasts lists
    /// for each group which clothes cover it and what has to be on for those to be seen. mcr_indent.hlsl reads both.
    /// </summary>
    internal sealed class MacaronIndentSwitches
    {
        internal const string Property = "_MCR_IndentSwitched";
        const int Vectors = 6;
        const int Slots = 4 * Vectors;
        const int FirstGroup = 2, LastGroup = 63;         // 0: covered, or nothing to cover. 1: bare for good.
        const int Terms = 63;
        const int Never = -2, Always = -1;
        const float Least = 0.001f;                       // for Unity an object is on when the animated value is further from zero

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
        readonly bool[] named;                  // an animation can reach it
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
            named = renderers.Select(r => PathOf(r, avatar.transform) != null).ToArray();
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
                    foreach (Keyframe k in curve.keys) s.changes |= Mathf.Abs(k.value) > Least != s.on;
                    // An animator further down cannot reach everything the others can. Then this one stays as it is now.
                    if (!reachable.TryGetValue(root, out bool all)) reachable[root] = all = root == top || !renderers.Where((r, i) => named[i] && PathOf(r, root) == null).Any();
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

        /// <summary>For something on one renderer: per renderer that could cover it, when that one is seen while this one is. Null when no animation
        /// can reach this one: what is on it stays as it is now.</summary>
        public int[] Between(int renderer)
        {
            if (!named[renderer]) return null;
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

        /// <summary>
        /// Once every vertex has asked. Should there be too many, what is on now comes first, for without a place it would cover for
        /// good. After that the clothes over the most vertices.
        /// </summary>
        public void Settle()
        {
            foreach (Key k in keys.Values)
                foreach (int id in k.needs.SelectMany(n => needs[n]).Distinct()) switches[id].count += k.count;
            int free = 0;
            foreach (Switch s in switches.Where(s => s.count > 0).OrderByDescending(s => s.on).ThenByDescending(s => s.count).ThenBy(s => s.id).Take(Slots)) s.slot = free++;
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

        /// <summary>The animations. Nothing may replace a clip between the constructor and this.</summary>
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
                    AnimationCurve curve = Switched(AnimationUtility.GetEditorCurve(clip, binding), s.on);
                    if (!added.TryGetValue((clip, root), out var list)) added[(clip, root)] = list = new List<(EditorCurveBinding, AnimationCurve)>();
                    foreach (Renderer r in set)
                        if (r != null) list.Add((EditorCurveBinding.FloatCurve(PathOf(r, root), r.GetType(), "material." + Property + s.slot / 4 + "." + "xyzw"[s.slot % 4]), curve));
                }
            }
            foreach (var x in added)
                AnimationUtility.SetEditorCurves(session.GetWritableClip(x.Key.Item1, x.Key.Item2), x.Value.Select(c => c.Item1).ToArray(), x.Value.Select(c => c.Item2).ToArray());
            session.CommitRebindings();
        }

        static AnimationCurve Switched(AnimationCurve from, bool on)
        {
            Keyframe[] keys = from.keys;
            if (on) for (int i = 0; i < keys.Length; i++) keys[i].value -= 1f;
            from.keys = keys;       // the curve is a copy already, and keeps its tangents and wrap modes
            return from;
        }

        /// <summary>
        /// The third quarter of the texture of the breasts: a column per group, a row per piece of clothing over it. Red, green
        /// and blue hold what has to be on for that one, eight switches each. No alpha ends the list. The first column holds what was
        /// on when the avatar was built. After this the texture is final, and nothing needs it in main memory any longer.
        /// </summary>
        public static void Seal(MacaronIndentSwitches switches, IEnumerable<Renderer> renderers)
        {
            foreach (Texture2D picture in renderers.Where(r => r != null).SelectMany(r => r.sharedMaterials)
                .Where(m => m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast)).Select(m => m.GetTexture("_MCR_IndentBreastShape") as Texture2D).Where(t => t != null).Distinct().ToList())
            {
                if (!picture.isReadable) continue;
                if (switches != null)
                {
                    picture.SetPixel(0, picture.width, Bits(switches.switches.Where(s => s.on && s.slot >= 0)));
                    for (int g = 0; g < switches.groups.Count; g++)
                        for (int i = 0; i < switches.groups[g].Count; i++)
                            picture.SetPixel(FirstGroup + g, picture.width + i, Bits(switches.groups[g][i].Select(id => switches.switches[id])));
                }
                picture.Apply(false, true);
                EditorUtility.SetDirty(picture);
            }
        }

        static Color Bits(IEnumerable<Switch> of)
        {
            var bits = new Vector3Int();
            foreach (Switch s in of) bits[s.slot / 8] |= 1 << s.slot % 8;
            return new Color(bits.x, bits.y, bits.z, 1f);
        }
    }
}
#endif
