using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Object = UnityEngine.Object;

namespace lilMCR.SoftPhysics
{
    internal enum SoftClipIssue
    {
        None,
        NotHuman,
    }

    /// <summary>
    /// Plays a Humanoid animation clip on the preview copy. Unity's own Humanoid system plays it on a hidden skeleton without
    /// meshes, and only the pose is taken over. So nothing else in the clip (materials, objects switched on or off) reaches the
    /// copy, and a clip that moves only some of the body, such as a hand sign, leaves the rest standing as it was.
    /// </summary>
    internal sealed class SoftClip : IDisposable
    {
        const float EaseTime = 0.3f;        // seconds from one pose into another

        sealed class Bone
        {
            public HumanBodyBones name;
            public Transform real, ghost;
            public bool moves;
            public Quaternion rest, from;
            public Vector3 restAt, fromAt;  // only the hips move
        }

        readonly List<Bone> bones = new List<Bone>();
        readonly GameObject ghost;
        readonly Animator animator;
        PlayableGraph graph;
        AnimationClipPlayable playable;
        AnimationClip clip;
        float eased = 1f;
        bool stale;

        public bool playing = true, loop = true;
        public float speed = 1f;

        /// <param name="avatar">Stands the way it should stand whenever no clip moves it.</param>
        /// <param name="add">Puts the hidden skeleton where nobody sees it.</param>
        public SoftClip(Animator avatar, Action<GameObject> add)
        {
            Transform root = avatar.transform;
            ghost = new GameObject("MCR_SoftPreviewSkeleton") { hideFlags = HideFlags.HideAndDontSave };
            add(ghost);
            ghost.transform.localScale = root.localScale;
            var made = new Dictionary<Transform, Transform> { { root, ghost.transform } };
            for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++)
            {
                Transform t = avatar.GetBoneTransform(b);
                if (t == null || !t.IsChildOf(root)) continue;
                bones.Add(new Bone { name = b, real = t, ghost = Copy(t, made), rest = t.localRotation, restAt = t.localPosition });
            }
            animator = ghost.AddComponent<Animator>();
            animator.avatar = avatar.avatar;
            animator.applyRootMotion = false;       // as in VRChat, where a clip does not carry the avatar away
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.fireEvents = false;
            AnimationUtility.onCurveWasModified += Modified;
        }

        static Transform Copy(Transform t, Dictionary<Transform, Transform> made)
        {
            if (made.TryGetValue(t, out Transform known)) return known;
            Transform c = new GameObject(t.name) { hideFlags = HideFlags.HideAndDontSave }.transform;
            c.SetParent(Copy(t.parent, made), false);
            c.localPosition = t.localPosition;
            c.localRotation = t.localRotation;
            c.localScale = t.localScale;
            made.Add(t, c);
            return c;
        }

        public void Dispose()
        {
            AnimationUtility.onCurveWasModified -= Modified;
            if (graph.IsValid()) graph.Destroy();
            if (ghost != null) Object.DestroyImmediate(ghost);
        }

        // Somebody edits it in the Animation window while it plays here.
        void Modified(AnimationClip changed, EditorCurveBinding binding, AnimationUtility.CurveModifiedType type) { stale |= changed == clip; }

        // ---------------------------------------------------------------- what it can play

        public static SoftClipIssue Check(AnimationClip c)
        {
            return c != null && (c.legacy || !c.isHumanMotion || c.length <= 0f) ? SoftClipIssue.NotHuman : SoftClipIssue.None;
        }

        /// <summary>The first clip among dragged assets. A model file holds its clips inside.</summary>
        public static AnimationClip Find(Object[] assets)
        {
            foreach (Object o in assets)
            {
                if (o is AnimationClip c) return c;
                string path = o is GameObject ? AssetDatabase.GetAssetPath(o) : null;
                if (string.IsNullOrEmpty(path) || !(AssetImporter.GetAtPath(path) is ModelImporter)) continue;
                foreach (Object inside in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
                    if (inside is AnimationClip found && (found.hideFlags & HideFlags.HideInHierarchy) == 0) return found;
            }
            return null;
        }

        // Muscles that a clip leaves out would pull the avatar into a crouch, and without a place for the body it would sit in the
        // floor. Its other layers hold these bones in game; here they stay as they are.
        static void Mark(AnimationClip c, List<Bone> bones)
        {
            var moved = new HashSet<string>();
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(c))
                if (b.type == typeof(Animator)) moved.Add(Muscle(b.propertyName));
            string[] muscles = HumanTrait.MuscleName;
            foreach (Bone b in bones)
            {
                b.moves = b.name == HumanBodyBones.Hips && (moved.Contains("RootT.y") || moved.Contains("RootQ.w"));
                for (int axis = 0; axis < 3 && !b.moves; axis++)
                {
                    int m = HumanTrait.MuscleFromBone((int)b.name, axis);
                    b.moves = m >= 0 && moved.Contains(muscles[m]);
                }
            }
        }

        // Clips say "LeftHand.Index.1 Stretched" where HumanTrait says "Left Index 1 Stretched".
        static string Muscle(string property)
        {
            foreach (string side in new[] { "Left", "Right" })
                if (property.StartsWith(side + "Hand.", StringComparison.Ordinal)) return side + " " + property.Substring(side.Length + 5).Replace('.', ' ');
            return property;
        }

        // ---------------------------------------------------------------- time

        public AnimationClip Clip { get { return clip; } }
        /// <summary>It moves the copy, or is on the way back to how it stood.</summary>
        public bool Busy { get { return !ReferenceEquals(clip, null) || eased < 1f; } }
        public float Time { get; private set; }
        public float Length { get { return clip != null ? clip.length : 0f; } }

        /// <summary>Null lets the copy go back to how it stood.</summary>
        public void Play(AnimationClip next)
        {
            Ease();
            clip = next != null && Check(next) == SoftClipIssue.None ? next : null;
            Time = 0f;
            Load();
        }

        void Load()
        {
            stale = false;
            if (graph.IsValid()) graph.Destroy();
            if (clip == null) return;
            Mark(clip, bones);
            graph = PlayableGraph.Create("MCR_SoftClip");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(false);
            AnimationPlayableOutput.Create(graph, "Pose", animator).SetSourcePlayable(playable);
            graph.Play();
        }

        void Ease()
        {
            eased = 0f;
            foreach (Bone b in bones)
            {
                b.from = b.real.localRotation;
                b.fromAt = b.real.localPosition;
            }
        }

        /// <summary>Straight to this moment, without a way there.</summary>
        public void Seek(float seconds)
        {
            Time = Mathf.Clamp(seconds, 0f, Length);
            eased = 1f;
            Step(0f);
        }

        /// <summary>Before anything that looks at where the bones are.</summary>
        public void Step(float seconds)
        {
            if (ReferenceEquals(clip, null) && eased >= 1f && seconds > 0f) return;
            if (!ReferenceEquals(clip, null) && clip == null) Play(null);       // the file was deleted
            if (clip != null)
            {
                if (stale) { Load(); Time = Mathf.Min(Time, Length); }
                if (playing) Run(seconds * speed);
                playable.SetTime(Time);
                graph.Evaluate(0f);
            }
            eased = Mathf.Min(1f, eased + seconds / EaseTime);
            float share = Mathf.SmoothStep(0f, 1f, eased);
            foreach (Bone b in bones)
            {
                bool moves = clip != null && b.moves;
                Quaternion to = moves ? b.ghost.localRotation : b.rest;
                b.real.localRotation = eased < 1f ? Quaternion.Slerp(b.from, to, share) : to;
                if (b.name != HumanBodyBones.Hips) continue;
                Vector3 at = moves ? b.ghost.localPosition : b.restAt;
                b.real.localPosition = eased < 1f ? Vector3.Lerp(b.fromAt, at, share) : at;
            }
        }

        void Run(float seconds)
        {
            Time += seconds;
            if (Time < Length) return;
            if (!loop) { Time = Length; playing = false; return; }
            // One that is not made to repeat ends in another pose than it starts with.
            if (!clip.isLooping) Ease();
            Time = Mathf.Repeat(Time, Length);
        }
    }

    /// <summary>
    /// Walking and running of a woman, recorded from a person. Taken from the Microsoft Rocketbox library (MIT License, see
    /// THIRD_PARTY_NOTICES.txt) and turned into Humanoid clips that repeat on the spot.
    /// </summary>
    internal static class SoftMotions
    {
        const string WalkId = "5a1c0e8f7d3b4c62a94e1f0b6d28c731", RunId = "b7e2469d15f84a0c8c3d92a6e40f7b18";

        static AnimationClip walk, run;

        public static AnimationClip Walk { get { return Load(ref walk, WalkId); } }
        public static AnimationClip Run { get { return Load(ref run, RunId); } }

        static AnimationClip Load(ref AnimationClip clip, string id)
        {
            if (clip == null) clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(id));
            return clip;
        }
    }
}
