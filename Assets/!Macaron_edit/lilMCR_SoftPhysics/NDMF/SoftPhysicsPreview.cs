using System;
using System.Collections.Generic;
using System.Reflection;
using liltoon_MCR;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// Edit Mode preview. It builds a copy of the avatar in memory with the real build passes, moves the copy into a
    /// preview scene and drives it with SoftSim. The avatar in the open scene is only read.
    /// </summary>
    internal sealed class SoftPreviewWindow : EditorWindow
    {
        enum Motion { Still, UpDown, LeftRight, HalfTurn, Walk, Run, Jump, Clip }

        // Body angles (tilt back and forth, roll to the side) and a camera that shows them well.
        static readonly Vector2[] Poses =
        {
            Vector2.zero, new Vector2(65f, 0f), new Vector2(90f, 0f), new Vector2(-90f, 0f), new Vector2(0f, 90f), new Vector2(180f, 0f),
        };
        static readonly Vector2[] Views =
        {
            new Vector2(35f, 5f), new Vector2(70f, 5f), new Vector2(80f, -5f), new Vector2(75f, 15f), new Vector2(15f, 10f), new Vector2(35f, 5f),
        };

        /// <summary>Slider ranges and first values of a motion: how far, and how hard or fast (0 = no such slider).</summary>
        struct Range
        {
            public float least, most, start, weakest, strongest, strength;
        }

        static readonly Range[] Ranges =
        {
            new Range(),
            new Range { least = 1f, most = 20f, start = 5f, weakest = 0.5f, strongest = 4f, strength = 2f },            // cm, times a second
            new Range { least = 1f, most = 20f, start = 5f, weakest = 0.5f, strongest = 4f, strength = 1.6f },
            new Range { least = 30f, most = 360f, start = 180f, weakest = 90f, strongest = 900f, strength = 360f },     // degrees, degrees a second
            new Range { weakest = 0.5f, strongest = 2f, strength = 1f },                                                // times as fast as recorded
            new Range { weakest = 0.5f, strongest = 2f, strength = 1f },
            new Range { least = 5f, most = 100f, start = 44f },
            new Range { weakest = 0.1f, strongest = 2f, strength = 1f },
        };

        [SerializeField] MacaronSoftPhysics settings;
        [SerializeField] Vector2 body;              // degrees, x = tilt, y = roll
        [SerializeField] float heading;             // degrees, around the vertical; only the mouse turns it
        [SerializeField] bool tumble;
        [SerializeField] Motion motion = Motion.Still;
        [SerializeField] float[] far = Array.ConvertAll(Ranges, r => r.start);
        [SerializeField] float[] hard = Array.ConvertAll(Ranges, r => r.strength);
        [SerializeField] AnimationClip clip;        // the user's own
        [SerializeField] bool playing = true, loop = true;
        [SerializeField] bool bodyOnly;
        [SerializeField] Vector2 orbit = new Vector2(35f, 5f);
        [SerializeField] float zoom = 1f;

        PreviewRenderUtility preview;
        GameObject cameraParent;
        Camera ballCamera;                  // never renders, it only tells the rotation handle where it is
        RenderTexture ballImage;
        GameObject holder;
        SoftPlan plan;
        SoftSim sim;
        SoftTouch touch;
        SoftDents dents;
        SoftClip player;
        Vector3 middle;                     // between the shoulders, on the chest bone
        Vector3 follow;                     // how far the camera went after an animation, metres
        readonly List<Object> made = new List<Object>();
        readonly List<Renderer> clothes = new List<Renderer>();
        Quaternion turned;                  // the body angles, eased
        float byHand;                       // seconds in which the body still follows the mouse without delay
        Vector4 moved, movedBefore;         // metres, and degrees around the body's own axis
        float phase, blend = 1f, unit = 1f, carry;
        double last, lastSeen, woken;
        int went = 1;                       // steps of the last picture
        double front;                       // when Unity was last the program in front
        System.Threading.Timer waker;
        string problem;
        int builtFrom, asked;               // settings the shapes were generated with, and the ones wanted now
        double askedAt;
        bool keep;                          // the next copy goes on where this one is
        SoftTuning tuned;
        SoftPressLook looked;
        Rect view = new Rect(0f, 0f, 400f, 400f);
        Texture image;
        Vector2 scroll;
        GUIStyle caption;
        enum Drag { None, View, Body, Touch }
        Drag drag;
        SoftPart hover;
        Vector3 hoverAt;
        float hoverSize;
        SerializedObject serialized;

        [InitializeOnLoadMethod]
        static void Register() { SoftPhysicsInspector.OpenPreview = Open; }

        internal static void Open(MacaronSoftPhysics target)
        {
            var w = GetWindow<SoftPreviewWindow>();
            w.titleContent = new GUIContent(SoftText.T("Soft Physics 柔體物理"));
            w.minSize = new Vector2(860f, 480f);
            w.settings = target;
            w.serialized = null;
            w.Rebuild();
        }

        void OnEnable()
        {
            wantsMouseMove = true;
            if (far.Length != Ranges.Length || hard.Length != Ranges.Length)    // the window was open in an older version
            {
                far = Array.ConvertAll(Ranges, r => r.start);
                hard = Array.ConvertAll(Ranges, r => r.strength);
                motion = Motion.Still;
            }
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.playModeStateChanged += OnPlayMode;
            last = EditorApplication.timeSinceStartup;
        }

        void OnDisable()
        {
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Clear;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.delayCall -= Rebuild;
            Clear();
        }

        // Once, however often it is asked for, and never for a window that is gone.
        void RebuildSoon()
        {
            EditorApplication.delayCall -= Rebuild;
            EditorApplication.delayCall += Rebuild;
        }

        void OnPlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode) Clear();
        }

        // ---------------------------------------------------------------- copy

        internal bool Ready { get { return sim != null; } }
        internal string Problem { get { return problem; } }
        internal SoftSim Sim { get { return sim; } }
        internal SoftPlan Plan { get { return plan; } }
        internal SoftTouch Touch { get { return touch; } }
        internal SoftClip Player { get { return player; } }

        internal void Rebuild()
        {
            if (this == null) return;       // destroyed; what it made would stay behind
            EditorApplication.delayCall -= Rebuild;
            Kept before = keep ? Keep() : null;
            keep = false;
            Clear();
            problem = null;
            if (settings == null) return;
            builtFrom = asked = Signature();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { problem = SoftText.T("Play Mode 中不能使用預覽。"); return; }
            Transform source = MacaronCore.FindAvatarRoot(settings.transform);
            if (source == null) { problem = SoftText.T("請把這個元件放在角色底下。"); return; }
            if (SoftPhysicsInspector.Off(settings, source)) { problem = SoftText.T("元件是關閉的，上傳時不會套用。"); return; }

            GameObject copy = null;
            HashSet<int> loaded = Loaded();
            Action<SoftPlan, SoftRigResult> take = (p, r) => plan = p;
            SoftPhysicsPlugin.Built += take;
            try
            {
                EditorUtility.DisplayProgressBar("lilMCR Soft Physics", SoftText.T("正在建立預覽用的複本…"), 0.5f);
                copy = Instantiate(source.gameObject);
                copy.name = source.name + " (Soft Physics Preview)";
                copy.SetActive(true);
                foreach (MacaronSoftPhysics c in copy.GetComponentsInChildren<MacaronSoftPhysics>(true)) c.wholeRange = true;
                Process(copy);
                if (plan == null || !plan.Ok) problem = plan != null ? SoftText.Issue(plan) : SoftText.T("複本建置失敗，請看 Console 的訊息。");
                else
                {
                    Stage(source.gameObject, copy);
                    copy = null;
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                sim = null;         // half of a preview is none
                problem = SoftText.T("複本建置失敗，請看 Console 的訊息。");
            }
            finally
            {
                SoftPhysicsPlugin.Built -= take;
                if (copy != null) { Collect(source.gameObject, copy); DestroyImmediate(copy); }
                CollectSince(loaded);
                EditorUtility.ClearProgressBar();
            }
            if (sim == null) Clear(true);
            else if (before != null) Return(before);
        }

        // Transforming holds everything that changes the figure; Optimizing only costs time here.
        static void Process(GameObject copy)
        {
            // null keeps every generated asset in memory.
            using (new OverrideTemporaryDirectoryScope(null))
            {
                MethodInfo partly = typeof(AvatarProcessor).GetMethod("ProcessAvatar", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
                    null, new[] { typeof(GameObject), typeof(BuildPhase) }, null);
                if (partly == null) { AvatarProcessor.ProcessAvatar(copy); return; }
                try { partly.Invoke(null, new object[] { copy, BuildPhase.Transforming }); }
                catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            }
        }

        void Stage(GameObject source, GameObject copy)
        {
            Collect(source, copy);
            foreach (Animator a in copy.GetComponentsInChildren<Animator>(true)) a.enabled = false;
            LowerArms();
            sim = new SoftSim(plan, copy);
            unit = Mathf.Max(0.01f, (plan.frame.origin.y - copy.transform.position.y) / 1.2f);
            touch = new SoftTouch(plan, sim, copy, unit);
            dents = new SoftDents(copy);
            if (dents.Renderers.Count > 0 && MacaronIndentBridge.PrepareBreastPreview != null)
                made.AddRange(MacaronIndentBridge.PrepareBreastPreview(plan.animator, dents.Renderers));

            preview = new PreviewRenderUtility();
            preview.camera.allowHDR = false;
            preview.camera.nearClipPlane = 0.02f * unit;
            preview.camera.farClipPlane = 60f * unit;
            preview.cameraFieldOfView = ViewAngle;
            cameraParent = new GameObject("MCR_SoftPreviewCamera") { hideFlags = HideFlags.HideAndDontSave };
            preview.AddSingleGO(cameraParent);
            ballCamera = new GameObject("MCR_SoftPreviewBall", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave }.GetComponent<Camera>();
            ballCamera.enabled = false;
            ballCamera.orthographic = true;
            preview.AddSingleGO(ballCamera.gameObject);
            holder = new GameObject("MCR_SoftPreview") { hideFlags = HideFlags.HideAndDontSave };
            preview.AddSingleGO(holder);

            // The holder sits between the shoulders and faces forward, so poses turn around the chest.
            holder.transform.SetPositionAndRotation(plan.frame.origin, Quaternion.Euler(0f, plan.frame.rotation.eulerAngles.y, 0f));
            preview.AddSingleGO(copy);
            copy.transform.SetParent(holder.transform, true);
            middle = plan.chest.InverseTransformPoint(plan.frame.origin);
            player = new SoftClip(plan.animator, preview.AddSingleGO);
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.HideAndDontSave;

            foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
            {
                if (r is SkinnedMeshRenderer s)
                {
                    s.updateWhenOffscreen = true;                   // the stored bounds belong to the original pose
                    s.forceMatrixRecalculationPerRender = true;     // outside the player loop the skin would keep its first pose
                }
                if (r.enabled && r.gameObject.activeInHierarchy && r != plan.body) clothes.Add(r);
            }
            Press();
            Look();
            if (plan.inner != null) made.Add(plan.inner.Picture);
            tuned = plan.tuning;
            Restart();
        }

        float Scale { get { return Mathf.Max(1e-4f, Mathf.Abs(plan.animator.transform.lossyScale.x)); } }

        void Press() { dents.SetPress(sim.Press / Scale, plan.Deepest / Scale, plan.ArmsPush); }

        void Look()
        {
            looked = settings.look;
            dents.SetLook(SoftDents.LookOf(plan, looked, Scale));
        }

        // Most avatars are modelled with their arms out, where they hide the chest from the side.
        void LowerArms()
        {
            foreach (bool right in new[] { false, true })
            {
                Transform upper = plan.animator.GetBoneTransform(right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
                Transform lower = plan.animator.GetBoneTransform(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
                if (upper == null || lower == null) continue;
                Vector3 now = lower.position - upper.position, down = plan.frame.rotation * new Vector3(right ? 0.45f : -0.45f, -1f, -0.15f);
                if (Vector3.Angle(now, down) > 5f) upper.rotation = Quaternion.FromToRotation(now, down) * upper.rotation;
            }
        }

        // Everything the build made in memory belongs to this window.
        void Collect(GameObject source, GameObject copy)
        {
            var kept = new HashSet<Object>();
            foreach (Renderer r in source.GetComponentsInChildren<Renderer>(true)) Assets(r, a => kept.Add(a));
            foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
                Assets(r, a => { if (!EditorUtility.IsPersistent(a) && kept.Add(a)) made.Add(a); });
        }

        static void Assets(Renderer r, Action<Object> found)
        {
            Mesh mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.TryGetComponent(out MeshFilter f) ? f.sharedMesh : null;
            if (mesh != null) found(mesh);
            foreach (Material m in r.sharedMaterials)
                if (m != null) found(m);
        }

        // A build also copies all controllers and menus of the avatar, several thousand objects, some of them more than once.
        // Unity never removes them by itself while the scene stays open, so every rebuild made the editor slower.
        static readonly Type[] Built =
        {
            typeof(UnityEngine.Motion), typeof(RuntimeAnimatorController), typeof(AnimatorStateMachine), typeof(AnimatorState), typeof(AnimatorTransitionBase),
            typeof(StateMachineBehaviour), typeof(AvatarMask), typeof(VRCExpressionsMenu), typeof(VRCExpressionParameters),
            typeof(Avatar),
            typeof(Mesh),       // skinned ones: the steps between the avatar's own and the last one
            typeof(Material),   // lilToon's: what an animation puts on, and steps in between. With the pictures made for them
        };

        static HashSet<int> Loaded()
        {
            var ids = new HashSet<int>();
            foreach (Type t in Built)
                foreach (Object o in Resources.FindObjectsOfTypeAll(t)) ids.Add(o.GetInstanceID());
            foreach (Object o in Resources.FindObjectsOfTypeAll(typeof(Texture))) ids.Add(o.GetInstanceID());
            return ids;
        }

        // What came since then and is no file. What a tool keeps for its next build is marked to stay.
        void CollectSince(HashSet<int> before)
        {
            bool New(Object o) { return o != null && !before.Contains(o.GetInstanceID()) && !EditorUtility.IsPersistent(o) && (o.hideFlags & HideFlags.DontUnloadUnusedAsset) == 0; }
            foreach (Type t in Built)
                foreach (Object o in Resources.FindObjectsOfTypeAll(t))
                    if (New(o) && (!(o is Mesh mesh) || mesh.bindposeCount > 0) && (!(o is Material m) || (m.shader != null && m.shader.name.Contains("lilToon")))) made.Add(o);
            var pictures = new HashSet<Object>();
            foreach (Object o in made)
                if (o is Material m && m != null)
                    foreach (int id in m.GetTexturePropertyNameIDs())
                        if (New(m.GetTexture(id))) pictures.Add(m.GetTexture(id));
            made.AddRange(pictures);
        }

        void Clear() { Clear(false); }

        void Clear(bool keepProblem)
        {
            Wake(false);
            player?.Dispose();
            player = null;
            sim = null;
            touch = null;
            dents = null;
            plan = null;
            drag = Drag.None;
            hover = SoftPart.None;
            image = null;
            clothes.Clear();
            if (holder != null) DestroyImmediate(holder);
            if (cameraParent != null) DestroyImmediate(cameraParent);
            if (ballCamera != null) DestroyImmediate(ballCamera.gameObject);
            if (ballImage != null) DestroyImmediate(ballImage);
            holder = cameraParent = null;
            if (preview != null) { preview.Cleanup(); preview = null; }
            foreach (Object o in made)
                if (o != null) DestroyImmediate(o);
            made.Clear();
            if (!keepProblem) problem = null;
        }

        // A new copy for a changed setting goes on where the last one was.
        sealed class Kept
        {
            public float phase, time;
            public bool playing;
            public SoftTouch.Kept arms;
        }

        Kept Keep() { return sim == null ? null : new Kept { phase = phase, time = player.Time, playing = playing, arms = touch.Keep() }; }

        void Return(Kept k)
        {
            phase = k.phase;
            moved = Move(0f);
            Place();
            if (player.Clip != null) { player.Seek(k.time); playing = k.playing; }
            else touch.Return(k.arms);
            sim.Reset();
        }

        // A setting that needs a new copy gets one by itself, once the mouse has let go of it.
        void Refresh(double now)
        {
            if (settings == null || builtFrom == 0) return;
            int wanted = Signature();
            if (wanted != asked) { asked = wanted; askedAt = now; }
            if (wanted == builtFrom || now - askedAt < 0.3 || GUIUtility.hotControl != 0) return;
            keep = true;
            Rebuild();
        }

        // Settings that are baked into the copy. The others take effect while it runs.
        int Signature()
        {
            unchecked
            {
                int h = (int)settings.quality;
                h = h * 397 ^ (settings.leftBone != null ? settings.leftBone.GetInstanceID() : 0);
                h = h * 397 ^ (settings.rightBone != null ? settings.rightBone.GetInstanceID() : 0);
                h = h * 397 ^ (settings.bodyRenderer != null ? settings.bodyRenderer.GetInstanceID() : 0);
                if (settings.excludedRenderers != null)
                    foreach (Renderer r in settings.excludedRenderers) h = h * 397 ^ (r != null ? r.GetInstanceID() : 0);
                h = h * 397 ^ (settings.skinPress ? 1 : 0);
                h = h * 397 ^ (settings.divide ? 1 : 0);
                h = h * 397 ^ (settings.enabled && settings.gameObject.activeInHierarchy ? 1 : 0);
                return h != 0 ? h : 1;
            }
        }

        // ---------------------------------------------------------------- time

        void Restart()
        {
            phase = carry = 0f;
            blend = 1f;
            moved = Move(0f);
            turned = Pose;
            follow = Vector3.zero;
            Place();
            Play();
            touch.Restore();
            player.Seek(0f);
            sim.Reset();
        }

        // What moves the skeleton itself. Everything else moves the avatar as a whole.
        AnimationClip Playing
        {
            get
            {
                switch (motion)
                {
                    case Motion.Walk: return SoftMotions.Walk;
                    case Motion.Run: return SoftMotions.Run;
                    case Motion.Clip: return clip != null && SoftClip.Check(clip) == SoftClipIssue.None ? clip : null;
                    default: return null;
                }
            }
        }

        void Play()
        {
            AnimationClip next = Playing;
            if (player.Clip != next)
            {
                player.Play(next);
                playing = true;
            }
            bool own = motion == Motion.Clip;
            player.playing = !own || playing;
            player.loop = !own || loop;
            player.speed = hard[(int)motion];
            touch.Animate(player.Busy);
        }

        void Seek(float seconds)
        {
            player.Seek(seconds);
            sim.Reset();
        }

        Quaternion Pose { get { return Quaternion.Euler(body.x, heading, body.y); } }

        // Every rotation has two sets of angles. The one closer to the present keeps the sliders from jumping.
        void SetPose(Quaternion q)
        {
            Vector3 e = q.eulerAngles, now = new Vector3(body.x, heading, body.y), best = now;
            float least = float.MaxValue;
            foreach (Vector3 way in new[] { e, new Vector3(180f - e.x, e.y + 180f, e.z + 180f) })
            {
                float far = 0f;
                for (int i = 0; i < 3; i++) far += Mathf.Abs(Mathf.DeltaAngle(now[i], way[i]));
                if (far >= least) continue;
                least = far;
                best = way;
            }
            body = new Vector2(Mathf.DeltaAngle(0f, best.x), Mathf.DeltaAngle(0f, best.z));
            heading = Mathf.DeltaAngle(0f, best.y);
            tumble = false;
            byHand = 0.3f;
        }

        // Behind another program, also one that lies next to it, Unity comes by only 18 times a second, some seconds after the last
        // click. This call wakes it up from any thread. It is internal, so without it the preview goes at Unity's pace.
        static readonly Action Signal = FindSignal();

        static Action FindSignal()
        {
            MethodInfo m = typeof(EditorApplication).GetMethod("SignalTick", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);
            return m != null && m.ReturnType == typeof(void) ? (Action)Delegate.CreateDelegate(typeof(Action), m) : null;
        }

        const double Behind = 600.0;        // a preview that was forgotten behind a game slows down after this time

        void Wake(bool on)
        {
            if (on == (waker != null) || Signal == null) return;
            if (on) waker = new System.Threading.Timer(_ => Signal(), null, 0, 8);
            else { waker.Dispose(); waker = null; }
        }

        void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (UnityEditorInternal.InternalEditorUtility.isApplicationActive || front == 0.0) front = now;
            Wake(sim != null && now - lastSeen <= 0.5 && now - front < Behind);
            if (now - lastSeen > 0.5)
            {
                // Hidden behind another tab: no work, and asking for a picture does nothing. But the editor may also have stood
                // still that long itself, and then only the mouse would wake this up again.
                last = now;
                if (now - woken < 0.25) return;
                woken = now;
                Repaint();
                return;
            }
            Refresh(now);
            if (sim == null) { last = now; return; }
            // Whole steps, and the rest of the time counts for the next picture. The editor comes by a little early or late. One step
            // is still the right one then: none and two in turns look like dropped frames. The same goes for two on a slow screen.
            double due = (now - last) / SoftSimChain.Step;
            if (due < 0.25) return;
            int steps = Math.Abs(due - went) < 0.75 ? went : Math.Max(1, (int)Math.Min(Math.Round(due), MostSteps + 1));
            if (steps > MostSteps) { steps = MostSteps; last = now; }
            else last += steps * SoftSimChain.Step;
            went = steps;
            if (holder == null || plan.body == null) { Clear(); Repaint(); return; }
            if (settings != null)
            {
                SoftTuning t = SoftTuning.Resolve(settings.feel, settings.sliders);
                if (!t.Equals(tuned)) Adjust(t);
                if (!settings.look.Equals(looked)) Look();
            }
            Run(steps);
            Draw();
            Repaint();
        }

        void Adjust(SoftTuning t)
        {
            tuned = t;
            plan.Adjust(t);
            SoftRig.Resize(plan);
            sim.Tune(t);
            Press();
        }

        internal void Advance(float seconds)
        {
            int steps = 0;
            for (carry += seconds; carry >= SoftSimChain.Step; carry -= SoftSimChain.Step) steps++;
            Run(steps);
        }

        const int MostSteps = 6;        // after a pause it goes on where it was

        void Run(int steps)
        {
            Play();
            for (; steps > 0; steps--)
            {
                if (tumble) body.x = Mathf.Repeat(body.x + 36f * SoftSimChain.Step + 180f, 360f) - 180f;
                turned = Quaternion.RotateTowards(turned, Pose, (byHand > 0f ? 900f : 240f) * SoftSimChain.Step);
                byHand -= SoftSimChain.Step;
                blend = Mathf.Min(1f, blend + 4f * SoftSimChain.Step);
                moved = Vector4.Lerp(movedBefore, Move(SoftSimChain.Step), Mathf.SmoothStep(0f, 1f, blend));
                Place();
                player.Step(SoftSimChain.Step);
                touch.Animate(player.Busy);
                Vector3 off = player.Busy ? plan.chest.TransformPoint(middle) - holder.transform.position : Vector3.zero;
                follow = Vector3.Lerp(follow, off, 0.07f);
                touch.Advance();
                sim.Advance();
            }
            if (motion == Motion.Clip && player.Clip != null) playing = player.playing;     // it stops by itself at the end
            sim.Show();
            dents.Show(touch.limbs);
        }

        void Place()
        {
            holder.transform.SetPositionAndRotation(turned * (Vector3)moved * unit, turned * Quaternion.Euler(0f, moved.w, 0f));
        }

        void Choose(Motion next)
        {
            if (next == motion) return;
            motion = next;
            movedBefore = moved;
            phase = blend = 0f;
        }

        // Along the body's own axes: a half turn that is played lying down rolls the body over.
        Vector4 Move(float step)
        {
            float size = far[(int)motion], rate = hard[(int)motion];
            switch (motion)
            {
                case Motion.UpDown:
                    phase = Mathf.Repeat(phase + step * rate, 1f);
                    return new Vector4(0f, 0.01f * size * Mathf.Sin(2f * Mathf.PI * phase), 0f, 0f);
                case Motion.LeftRight:
                    phase = Mathf.Repeat(phase + step * rate, 1f);
                    return new Vector4(0.01f * size * Mathf.Sin(2f * Mathf.PI * phase), 0f, 0f, 0f);
                case Motion.HalfTurn:
                {
                    const float pause = 0.8f;
                    float turn = 1.5f * size / rate;    // smooth start and stop; the middle runs at the chosen speed
                    phase = Mathf.Repeat(phase + step / (turn + pause), 2f);
                    float t = Mathf.SmoothStep(0f, 1f, Mathf.Repeat(phase, 1f) * (turn + pause) / turn);
                    return new Vector4(0f, 0f, 0f, size * (phase < 1f ? t - 0.5f : 0.5f - t));
                }
                case Motion.Jump:
                {
                    float air = 2f * Mathf.Sqrt(2f * 0.01f * size / 9.81f), all = air + 0.8f;
                    phase = Mathf.Repeat(phase + step / all, 1f);
                    float t = phase * all / air;
                    return new Vector4(0f, t < 1f ? 0.04f * size * t * (1f - t) : 0f, 0f, 0f);
                }
                default: return Vector4.zero;
            }
        }

        // ---------------------------------------------------------------- picture

        const float ViewAngle = 28f;

        void Camera(out Vector3 at, out Quaternion look)
        {
            look = Quaternion.Euler(orbit.y, 180f + orbit.x, 0f);
            at = follow + turned * new Vector3(0f, -0.12f * unit, 0.05f * unit) - look * Vector3.forward * (1.6f * unit / zoom);
        }

        // Half of the picture at distance 1.
        Vector2 Half
        {
            get
            {
                float y = Mathf.Tan(0.5f * ViewAngle * Mathf.Deg2Rad);
                return new Vector2(y * Mathf.Max(16f, view.width) / Mathf.Max(16f, view.height), y);
            }
        }

        /// <summary>From the camera through a point of the window.</summary>
        internal Ray RayAt(Vector2 mouse)
        {
            Camera(out Vector3 at, out Quaternion look);
            Vector2 half = Half;
            float x = 2f * (mouse.x - view.x) / Mathf.Max(16f, view.width) - 1f, y = 1f - 2f * (mouse.y - view.y) / Mathf.Max(16f, view.height);
            return new Ray(at, look * new Vector3(x * half.x, y * half.y, 1f).normalized);
        }

        /// <summary>The point of the window where this is drawn, z = pixels per metre there.</summary>
        internal Vector3 PointAt(Vector3 world)
        {
            Camera(out Vector3 at, out Quaternion look);
            Vector3 p = Quaternion.Inverse(look) * (world - at);
            Vector2 half = Half;
            float z = Mathf.Max(1e-4f, p.z);
            return new Vector3(view.x + 0.5f * view.width * (1f + p.x / (z * half.x)), view.y + 0.5f * view.height * (1f - p.y / (z * half.y)), 0.5f * view.height / (z * half.y));
        }

        void Draw()
        {
            foreach (Renderer r in clothes)
                if (r != null) r.enabled = !bodyOnly;
            bool begun = false;
            RenderTexture active = RenderTexture.active;
            try
            {
                preview.BeginPreview(new Rect(0f, 0f, Mathf.Max(16f, view.width), Mathf.Max(16f, view.height)), GUIStyle.none);
                begun = true;
                Camera cam = preview.camera;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = EditorGUIUtility.isProSkin ? new Color(0.145f, 0.145f, 0.185f, 1f) : new Color(0.87f, 0.88f, 0.92f, 1f);
                Camera(out Vector3 at, out Quaternion look);
                cam.transform.SetPositionAndRotation(at, look);
                preview.lights[0].type = preview.lights[1].type = LightType.Directional;
                preview.lights[0].intensity = 1.1f;
                preview.lights[0].color = Color.white;
                preview.lights[0].transform.rotation = look * Quaternion.Euler(25f, -30f, 0f);
                preview.lights[1].intensity = 0.4f;
                preview.lights[1].color = new Color(0.88f, 0.92f, 1f, 1f);
                preview.lights[1].transform.rotation = look * Quaternion.Euler(-16f, 145f, 0f);
                preview.ambientColor = new Color(0.4f, 0.4f, 0.44f, 1f);
                // NDMF's own preview skips cameras that have a parent; this copy is already built.
                cam.transform.SetParent(cameraParent.transform, true);
                try { cam.Render(); }
                finally { cam.transform.SetParent(null, true); }
                image = preview.EndPreview();
                begun = false;
            }
            finally
            {
                if (begun) preview.EndPreview();
                RenderTexture.active = active;
            }
        }

        // ---------------------------------------------------------------- window

        void OnGUI()
        {
            if (Event.current.type == EventType.Repaint) lastSeen = EditorApplication.timeSinceStartup;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(300f))) Settings();
                using (new EditorGUILayout.VerticalScope()) Stage();
            }
        }

        void Settings()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUI.BeginChangeCheck();
            var next = (MacaronSoftPhysics)EditorGUILayout.ObjectField(SoftText.T("Soft Physics 柔體物理"), settings, typeof(MacaronSoftPhysics), true);
            if (EditorGUI.EndChangeCheck())
            {
                settings = next;
                serialized = null;
                RebuildSoon();
            }
            if (settings != null)
            {
                if (serialized == null || serialized.targetObject != settings) serialized = new SerializedObject(settings);
                serialized.Update();
                SoftPhysicsInspector.DrawSettings(serialized);
                serialized.ApplyModifiedProperties();
                GUILayout.Space(6f);
                SoftPhysicsInspector.DrawReset(serialized);
                EditorGUILayout.HelpBox(SoftText.T("所有設定都會自動反映，需要重新建立的項目約等幾秒。模型本身改變後，請按「重新產生」。\n滑鼠可以直接拉動胸部，或拖著手掌、手臂去碰。趴著是懸空垂下的樣子，不含床面；幅度是近似值，最後請在遊戲內確認。"), MessageType.Info);
            }
            EditorGUILayout.EndScrollView();
        }

        void Stage()
        {
            if (sim != null) Controls();
            if (sim != null && !plan.skinPress && plan.noDents != SoftNoDents.None) EditorGUILayout.HelpBox(SoftText.NoDents(plan), MessageType.Warning);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (sim != null) bodyOnly = GUILayout.Toggle(bodyOnly, SoftText.T("只看身體"), GUILayout.Width(110f));
                if (sim != null && touch.limbs.Length > 0)
                    using (new EditorGUI.DisabledScope(touch.Animated))
                    {
                        if (GUILayout.Button(SoftText.T("手舉到胸旁"), GUILayout.Width(120f))) touch.Raise();
                        if (GUILayout.Button(SoftText.T("手放下"), GUILayout.Width(100f))) touch.Lower();
                    }
                GUILayout.FlexibleSpace();
                bool stale = sim != null && settings != null && Signature() != builtFrom;
                if (stale) GUILayout.Label(SoftText.T("設定已改變"), EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(settings == null))
                    if (GUILayout.Button(SoftText.T("重新產生"), GUILayout.Width(110f))) RebuildSoon();
            }
            Rect r = GUILayoutUtility.GetRect(100f, 4000f, 100f, 4000f);
            if (Event.current.type == EventType.Repaint) view = r;
            if (sim != null)
            {
                Drop(r);
                if (image != null) GUI.DrawTexture(r, image, ScaleMode.StretchToFill, false);
                TurnBall(BallRect(view));       // r is not known yet in a layout event, and that is when handles look for the mouse
            }
            Mouse(r);
            if (sim == null)
            {
                EditorGUI.HelpBox(new Rect(r.x + 8f, r.y + 8f, r.width - 16f, 44f),
                    problem ?? SoftText.T(settings == null ? "請選擇角色上的 Soft Physics 元件。" : "請按「重新產生」。"), MessageType.Info);
                return;
            }
            Ring(r);
            string help = drag == Drag.Touch || (drag == Drag.None && hover != SoftPart.None)
                ? SoftText.T((drag == Drag.Touch ? touch.Part : hover) == SoftPart.Breast ? "拖曳拉動，放開後彈回" : "拖曳移動手臂，碰到身體會貼著表面；拖曳時轉滾輪調整壓的深度")
                : SoftText.T(touch.Animated ? "可以拉動胸部，手臂由動畫控制。拖曳空白處轉視角，右鍵拖曳或右下角的圓球翻轉全身，滾輪縮放"
                    : "拖曳胸部、手掌或手臂可直接移動，拖曳空白處轉視角，右鍵拖曳或右下角的圓球翻轉全身，滾輪縮放");
            Caption(new Rect(r.x, r.yMax - 20f, r.width, 20f), SoftText.F("左 {0:0}°　右 {1:0}°", sim.LeftAngle, sim.RightAngle) + "　" + help);
            string gravity = SoftText.T("重力 ↓");
            if (sim.Field != null && plan.quality >= SoftQuality.High)
                gravity += "　" + SoftText.Gravity(sim.Field);
            Caption(new Rect(r.x, r.y, r.width, 20f), gravity);
        }

        // White on a dark band: readable over any clothes and in both editor themes.
        void Caption(Rect r, string text)
        {
            if (caption == null)
            {
                caption = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(8, 8, 0, 0) };
                caption.normal.textColor = caption.hover.textColor = Color.white;
            }
            EditorGUI.DrawRect(r, new Color(0f, 0f, 0f, 0.6f));
            GUI.Label(r, text, caption);
        }

        // Only there while a copy is running.
        void Controls()
        {
            int pose = Mathf.Abs(heading) > 0.01f ? -1 : Array.FindIndex(Poses, p => p == body);
            int next = GUILayout.Toolbar(pose, new[]
            {
                SoftText.T("站立"), SoftText.T("前傾"), SoftText.T("趴著"), SoftText.T("仰躺"), SoftText.T("側躺"), SoftText.T("倒立"),
            });
            if (next != pose && next >= 0)
            {
                body = Poses[next];
                heading = 0f;
                orbit = Views[next];
                tumble = false;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                float width = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 86f;
                EditorGUI.BeginChangeCheck();
                body.x = EditorGUILayout.Slider(SoftText.T("前後翻轉（度）"), body.x, -180f, 180f);
                if (EditorGUI.EndChangeCheck()) tumble = false;
                body.y = EditorGUILayout.Slider(SoftText.T("左右翻轉（度）"), body.y, -180f, 180f);
                EditorGUIUtility.labelWidth = width;
                tumble = GUILayout.Toggle(tumble, SoftText.T("自動翻一圈"), "Button", GUILayout.Width(96f));
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                Choose((Motion)GUILayout.SelectionGrid((int)motion, new[]
                {
                    SoftText.T("靜止"), SoftText.T("上下晃"), SoftText.T("左右晃"), SoftText.T("左右轉半圈"), SoftText.T("走路"), SoftText.T("跑步"), SoftText.T("跳躍"), SoftText.T("動畫檔案"),
                }, 4));
                if (GUILayout.Button(SoftText.T("推一下"), GUILayout.Width(80f), GUILayout.ExpandHeight(true))) sim.Push(holder.transform.rotation * new Vector3(0.4f, 1.6f, 0f) * unit);
            }
            if (motion == Motion.Clip) ClipField();
            if (motion == Motion.Still || (motion == Motion.Clip && player.Clip == null)) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                int m = (int)motion;
                Range range = Ranges[m];
                float width = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 108f;
                bool turn = motion == Motion.HalfTurn;
                if (range.most > 0f) far[m] = EditorGUILayout.Slider(SoftText.T(turn ? "幅度（度）" : "幅度（公分）"), far[m], range.least, range.most);
                if (range.strength > 0f)
                    hard[m] = EditorGUILayout.Slider(SoftText.T(range.most <= 0f ? "速度（倍）" : turn ? "強度（度／秒）" : "強度（次／秒）"), hard[m], range.weakest, range.strongest);
                EditorGUIUtility.labelWidth = width;
            }
        }

        // The user's own animation: which one, and where it is.
        void ClipField()
        {
            Rect r = EditorGUILayout.GetControlRect();
            Drop(r);
            clip = (AnimationClip)EditorGUI.ObjectField(r, SoftText.T("動畫檔案"), clip, typeof(AnimationClip), false);
            if (clip == null)
            {
                EditorGUILayout.HelpBox(SoftText.T("把動畫檔案拖到這裡或下面的畫面：.anim，或是含有動畫的 FBX。必須是人形（Humanoid）動畫。"), MessageType.Info);
                return;
            }
            if (SoftClip.Check(clip) != SoftClipIssue.None)
            {
                EditorGUILayout.HelpBox(SoftText.T("這個檔案不是人形（Humanoid）動畫，不能播放。如果是 FBX，請選取它，在 Inspector 的 Rig 把 Animation Type 改成 Humanoid 再套用。"), MessageType.Warning);
                return;
            }
            if (player.Clip != clip) return;        // starts with the next step
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(SoftText.T(playing ? "暫停" : "播放"), GUILayout.Width(80f)))
                {
                    playing = !playing;
                    if (playing && player.Time >= player.Length) Seek(0f);
                }
                EditorGUI.BeginChangeCheck();
                float at = EditorGUILayout.Slider(Mathf.Round(100f * player.Time) / 100f, 0f, player.Length);
                if (EditorGUI.EndChangeCheck()) Seek(at);
                GUILayout.Label(SoftText.F("／ {0:0.0} 秒", player.Length), GUILayout.Width(70f));
                loop = GUILayout.Toggle(loop, SoftText.T("循環"), GUILayout.Width(80f));
            }
        }

        // Also takes a model file, which the field alone would refuse.
        void Drop(Rect r)
        {
            Event e = Event.current;
            if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !r.Contains(e.mousePosition)) return;
            AnimationClip found = SoftClip.Find(DragAndDrop.objectReferences);
            if (found == null) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                clip = found;
                Choose(Motion.Clip);
                GUI.changed = true;
            }
            e.Use();
        }

        const float BallSize = 190f;        // Unity draws its handles about 90 points to each side

        static Rect BallRect(Rect r) { return new Rect(r.xMax - BallSize, r.yMax - BallSize - 20f, BallSize, BallSize); }

        // Unity's own rotation handle, seen from the same side as the avatar.
        void TurnBall(Rect r)
        {
            if (ballCamera == null) return;
            Camera(out _, out Quaternion look);
            ballCamera.transform.SetPositionAndRotation(look * new Vector3(0f, 0f, -10f), look);
            ballCamera.orthographicSize = 1f;
            // Without an image of its own Unity cuts a camera off at the size of the Game view, whatever window it draws in.
            int size = Mathf.Max(1, Mathf.RoundToInt(BallSize * EditorGUIUtility.pixelsPerPoint));
            if (ballImage == null || ballImage.width != size)
            {
                if (ballImage != null) { ballCamera.targetTexture = null; DestroyImmediate(ballImage); }
                ballImage = new RenderTexture(size, size, 24) { antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
            }
            ballCamera.targetTexture = ballImage;
            bool draw = Event.current.type == EventType.Repaint;
            RenderTexture active = RenderTexture.active;
            if (draw)
            {
                // What lies behind it, so its fine lines blend as they would in the window.
                if (image != null) Graphics.Blit(image, ballImage, new Vector2(r.width / view.width, r.height / view.height), new Vector2((r.x - view.x) / view.width, (view.yMax - r.yMax) / view.height));
                RenderTexture.active = ballImage;
                GL.Clear(true, image == null, Color.clear);
            }
            Handles.SetCamera(r, ballCamera);
            // Handles think that their camera fills the window. Here it only fills a corner of it.
            Event e = Event.current;
            Vector2 mouse = e.mousePosition;
            e.mousePosition = mouse + HandleUtility.WorldToGUIPoint(Vector3.zero) - r.center;
            Handles.RotationHandleIds ids = Handles.RotationHandleIds.@default;
            if (e.type == EventType.Layout || e.type == EventType.MouseMove)
            {
                if (r.Contains(mouse)) FindRing(ids, look * Vector3.forward);
            }
            else
            {
                EditorGUI.BeginChangeCheck();
                Quaternion next = Handles.RotationHandle(ids, Pose, Vector3.zero);
                if (EditorGUI.EndChangeCheck()) SetPose(next);
            }
            e.mousePosition = mouse;
            RenderTexture.active = active;
            Handles.BeginGUI();             // back to the window
            if (draw) GUI.DrawTexture(r, ballImage, ScaleMode.StretchToFill, false);
        }

        // What a click would take. Unity measures its rings from the height of the window and the ball between them from the height
        // of the camera, so in a window the rings are looked for in the wrong place and every click takes the ball.
        void FindRing(Handles.RotationHandleIds ids, Vector3 forward)
        {
            float size = HandleUtility.GetHandleSize(Vector3.zero);
            // The ball only wins where no ring is near: it has the largest distance that still counts.
            const float Least = 5f, Near = Least / 10f;     // a ring is taken up to 10 points beside it
            if (HandleUtility.DistanceToCircle(Vector3.zero, size) <= 0f) HandleUtility.AddControl(ids.xyz, Least);
            Quaternion pose = Pose;
            Ring(ids.x, pose * Vector3.right);
            Ring(ids.y, pose * Vector3.up);
            Ring(ids.z, pose * Vector3.forward);
            HandleUtility.AddControl(ids.cameraAxis, Near * RingDistance(forward, ballCamera.transform.right, 360f, 1.1f * size));

            // Only the half in front is drawn.
            void Ring(int id, Vector3 axis)
            {
                Vector3 from = Vector3.Cross(axis, forward);
                if (from.sqrMagnitude < 1e-6f) from = Vector3.Cross(axis, pose * Vector3.one);
                HandleUtility.AddControl(id, Near * RingDistance(axis, from.normalized, 180f, size));
            }
        }

        // From the mouse to a part of a circle around the middle of the ball, in points.
        static float RingDistance(Vector3 axis, Vector3 from, float angle, float radius)
        {
            const int Steps = 60;
            Vector3 mouse = Event.current.mousePosition, last = HandleUtility.WorldToGUIPoint(radius * from);
            float least = float.MaxValue;
            for (int i = 1; i <= Steps; i++)
            {
                Vector3 next = HandleUtility.WorldToGUIPoint(radius * (Quaternion.AngleAxis(angle * i / Steps, axis) * from));
                least = Mathf.Min(least, HandleUtility.DistancePointLine(mouse, last, next));
                last = next;
            }
            return least;
        }

        // Shows what the mouse would take. A line around it is easier to see on skin than a color.
        void Ring(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (drag == Drag.None && hover != SoftPart.None) EditorGUIUtility.AddCursorRect(r, MouseCursor.Pan);
            else if (drag == Drag.Touch) EditorGUIUtility.AddCursorRect(r, MouseCursor.MoveArrow);
            if (drag != Drag.None || hover == SoftPart.None) return;
            Vector3 p = PointAt(hoverAt);
            GUI.BeginClip(r);
            Color color = Handles.color;
            var at = new Vector3(p.x - r.x, p.y - r.y, 0f);
            float size = Mathf.Clamp(hoverSize * p.z, 6f, 400f);
            Handles.color = new Color(0f, 0f, 0f, 0.5f);
            Handles.DrawWireDisc(at, Vector3.forward, size + 1.5f);
            Handles.color = new Color(1f, 1f, 1f, 0.9f);
            Handles.DrawWireDisc(at, Vector3.forward, size);
            Handles.color = color;
            GUI.EndClip();
        }

        void Mouse(Rect r)
        {
            Event e = Event.current;
            int id = GUIUtility.GetControlID("MCR_SoftOrbit".GetHashCode(), FocusType.Passive, r);
            Vector3 forward = Vector3.forward;
            if (sim != null)
            {
                Camera(out _, out Quaternion look);
                forward = look * Vector3.forward;
            }
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseMove:
                    hover = SoftPart.None;
                    if (sim != null && r.Contains(e.mousePosition) && !BallRect(r).Contains(e.mousePosition)) Hover(e.mousePosition);
                    break;
                case EventType.MouseDown:
                    if (!r.Contains(e.mousePosition)) break;
                    GUIUtility.hotControl = id;
                    drag = e.button == 1 && sim != null ? Drag.Body : Drag.View;
                    if (e.button == 0 && !e.alt && sim != null && !BallRect(r).Contains(e.mousePosition) && touch.Take(RayAt(e.mousePosition), forward)) drag = Drag.Touch;
                    e.Use();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id) break;
                    GUIUtility.hotControl = 0;
                    Release();
                    if (sim != null && r.Contains(e.mousePosition)) Hover(e.mousePosition);
                    e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    if (drag == Drag.Touch)
                    {
                        if (sim != null) touch.Aim(RayAt(e.mousePosition), forward);
                    }
                    else if (drag == Drag.Body)
                    {
                        // What faces the camera goes where the mouse goes. Gravity stays where it is.
                        Camera(out _, out Quaternion look);
                        SetPose(look * Quaternion.Euler(-0.5f * e.delta.y, -0.5f * e.delta.x, 0f) * Quaternion.Inverse(look) * Pose);
                    }
                    else
                    {
                        orbit.x = Mathf.Repeat(orbit.x + 0.5f * e.delta.x + 180f, 360f) - 180f;
                        orbit.y = Mathf.Clamp(orbit.y + 0.5f * e.delta.y, -85f, 85f);
                    }
                    e.Use();
                    break;
                case EventType.ScrollWheel:
                    if (!r.Contains(e.mousePosition)) break;
                    if (drag == Drag.Touch && sim != null)
                    {
                        if (touch.Part != SoftPart.Breast) touch.Press(-0.0015f * unit * e.delta.y);
                    }
                    else zoom = Mathf.Clamp(zoom * Mathf.Pow(0.95f, e.delta.y), 0.3f, 4f);
                    e.Use();
                    break;
                case EventType.Repaint:
                    // The mouse button can come up where this window does not hear of it.
                    if (drag != Drag.None && GUIUtility.hotControl != id) Release();
                    break;
            }
        }

        void Hover(Vector2 mouse)
        {
            hover = touch.Find(RayAt(mouse), out bool right, out Vector3 at, out hoverSize);
            // The ring goes around the whole breast, but around the place on an arm.
            hoverAt = hover == SoftPart.Breast ? sim.Skin(right) : at;
        }

        void Release()
        {
            drag = Drag.None;
            touch?.Release();
        }
    }
}
