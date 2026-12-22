using System;
using System.Collections.Generic;
using System.Reflection;
using liltoon_MCR;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// Edit Mode preview. It builds a copy of the avatar in memory with the real build passes, moves the copy into a
    /// preview scene and drives it with SoftSim. The avatar in the open scene is only read.
    /// </summary>
    internal sealed class SoftPreviewWindow : EditorWindow
    {
        enum Pose { Stand, Back, Forward, Side, Upside }
        enum Motion { Still, Walk, Jump, Turn }

        static readonly Quaternion[] Poses =
        {
            Quaternion.identity, Quaternion.Euler(-90f, 0f, 0f), Quaternion.Euler(65f, 0f, 0f), Quaternion.Euler(0f, 0f, 90f), Quaternion.Euler(180f, 0f, 0f),
        };
        static readonly Vector2[] Views =
        {
            new Vector2(35f, 5f), new Vector2(90f, 20f), new Vector2(70f, 5f), new Vector2(15f, 10f), new Vector2(35f, 5f),
        };

        [SerializeField] MacaronSoftPhysics settings;
        [SerializeField] Pose pose;
        [SerializeField] Motion motion = Motion.Walk;
        [SerializeField] bool bodyOnly;
        [SerializeField] Vector2 orbit = new Vector2(35f, 5f);
        [SerializeField] float zoom = 1f;

        PreviewRenderUtility preview;
        GameObject cameraParent;
        GameObject holder;
        SoftPlan plan;
        SoftSim sim;
        readonly List<Object> made = new List<Object>();
        readonly List<Renderer> clothes = new List<Renderer>();
        Quaternion turned;                  // pose, eased
        float time, unit = 1f, carry;
        double last, lastSeen;
        string problem;
        int builtFrom;                      // settings the shapes were generated with
        SoftTuning tuned;
        Rect view = new Rect(0f, 0f, 400f, 400f);
        Texture image;
        Vector2 scroll;
        SerializedObject serialized;

        [InitializeOnLoadMethod]
        static void Register() { SoftPhysicsInspector.OpenPreview = Open; }

        internal static void Open(MacaronSoftPhysics target)
        {
            var w = GetWindow<SoftPreviewWindow>();
            w.titleContent = new GUIContent("Soft Physics");
            w.minSize = new Vector2(620f, 420f);
            w.settings = target;
            w.serialized = null;
            w.Rebuild();
        }

        void OnEnable()
        {
            wantsMouseMove = false;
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
            Clear();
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

        internal void Rebuild()
        {
            Clear();
            problem = null;
            if (settings == null) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) { problem = SoftText.T("Play Mode 中不能使用預覽。"); return; }
            Transform source = MacaronCore.FindAvatarRoot(settings.transform);
            if (source == null) { problem = SoftText.T("請把這個元件放在角色底下。"); return; }
            if (!settings.enabled || !settings.gameObject.activeInHierarchy) { problem = SoftText.T("元件是關閉的，上傳時不會套用。"); return; }

            GameObject copy = null;
            Action<SoftPlan, SoftRigResult> take = (p, r) => plan = p;
            SoftPhysicsPlugin.Built += take;
            try
            {
                EditorUtility.DisplayProgressBar("lilMCR Soft Physics", SoftText.T("正在建立預覽用的複本…"), 0.5f);
                copy = Instantiate(source.gameObject);
                copy.name = source.name + " (Soft Physics Preview)";
                copy.SetActive(true);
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
                problem = SoftText.T("複本建置失敗，請看 Console 的訊息。");
            }
            finally
            {
                SoftPhysicsPlugin.Built -= take;
                if (copy != null) { Collect(source.gameObject, copy); DestroyImmediate(copy); }
                EditorUtility.ClearProgressBar();
            }
            if (sim == null) Clear(true);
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
            sim = new SoftSim(plan, copy);
            unit = Mathf.Max(0.01f, (plan.frame.origin.y - copy.transform.position.y) / 1.2f);

            preview = new PreviewRenderUtility();
            preview.camera.allowHDR = false;
            preview.camera.nearClipPlane = 0.02f * unit;
            preview.camera.farClipPlane = 60f * unit;
            preview.cameraFieldOfView = 28f;
            cameraParent = new GameObject("MCR_SoftPreviewCamera") { hideFlags = HideFlags.HideAndDontSave };
            preview.AddSingleGO(cameraParent);
            holder = new GameObject("MCR_SoftPreview") { hideFlags = HideFlags.HideAndDontSave };
            preview.AddSingleGO(holder);

            // The holder sits between the shoulders and faces forward, so poses turn around the chest.
            holder.transform.SetPositionAndRotation(plan.frame.origin, Quaternion.Euler(0f, plan.frame.rotation.eulerAngles.y, 0f));
            preview.AddSingleGO(copy);
            copy.transform.SetParent(holder.transform, true);
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.HideAndDontSave;

            foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
            {
                // The stored bounds belong to the original pose.
                if (r is SkinnedMeshRenderer s) s.updateWhenOffscreen = true;
                if (r.enabled && r.gameObject.activeInHierarchy && r != plan.body) clothes.Add(r);
            }
            builtFrom = Signature();
            tuned = plan.tuning;
            Restart();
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

        void Clear() { Clear(false); }

        void Clear(bool keepProblem)
        {
            sim = null;
            plan = null;
            image = null;
            clothes.Clear();
            if (holder != null) DestroyImmediate(holder);
            if (cameraParent != null) DestroyImmediate(cameraParent);
            holder = cameraParent = null;
            if (preview != null) { preview.Cleanup(); preview = null; }
            foreach (Object o in made)
                if (o != null) DestroyImmediate(o);
            made.Clear();
            if (!keepProblem) problem = null;
        }

        // Settings that are baked into the copy. The others take effect while it runs.
        int Signature()
        {
            unchecked
            {
                SoftTuning t = SoftTuning.Resolve(settings.feel, settings.sliders);
                int h = (int)settings.quality;
                h = h * 397 ^ t.squash.GetHashCode();
                h = h * 397 ^ t.flow.GetHashCode();
                h = h * 397 ^ (settings.leftBone != null ? settings.leftBone.GetInstanceID() : 0);
                h = h * 397 ^ (settings.rightBone != null ? settings.rightBone.GetInstanceID() : 0);
                h = h * 397 ^ (settings.bodyRenderer != null ? settings.bodyRenderer.GetInstanceID() : 0);
                if (settings.excludedRenderers != null)
                    foreach (Renderer r in settings.excludedRenderers) h = h * 397 ^ (r != null ? r.GetInstanceID() : 0);
                return h;
            }
        }

        // ---------------------------------------------------------------- time

        void Restart()
        {
            time = carry = 0f;
            turned = Poses[(int)pose];
            Place();
            sim.Reset();
        }

        void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            float dt = Mathf.Min(0.1f, (float)(now - last));
            if (sim == null || now - lastSeen > 0.5) { last = now; return; }     // hidden behind another tab: no work
            if (dt < SoftSimChain.Step) return;
            last = now;
            if (holder == null || plan.body == null) { Clear(); Repaint(); return; }
            if (settings != null)
            {
                SoftTuning t = SoftTuning.Resolve(settings.feel, settings.sliders);
                if (!t.Equals(tuned)) { tuned = t; sim.Tune(t); }
            }
            Advance(dt);
            Draw();
            Repaint();
        }

        internal void Advance(float seconds)
        {
            carry += seconds;
            while (carry >= SoftSimChain.Step)
            {
                carry -= SoftSimChain.Step;
                time += SoftSimChain.Step;
                turned = Quaternion.RotateTowards(turned, Poses[(int)pose], 240f * SoftSimChain.Step);
                Place();
                sim.Advance();
            }
            sim.Show();
        }

        void Place()
        {
            Vector3 p = Vector3.zero;
            float yaw = 0f;
            switch (motion)
            {
                case Motion.Walk:
                    p = new Vector3(0.015f * Mathf.Sin(2f * Mathf.PI * time), 0.022f * Mathf.Sin(4f * Mathf.PI * time), 0f);
                    break;
                case Motion.Jump:
                    float air = Mathf.Repeat(time, 1.4f) / 0.6f;    // 0.6 s in the air, 0.44 m high
                    if (air < 1f) p.y = 0.44f * 4f * air * (1f - air);
                    break;
                case Motion.Turn:
                    float phase = Mathf.Repeat(time, 2.4f);
                    yaw = 50f * (phase < 1.2f ? Mathf.SmoothStep(-1f, 1f, phase / 0.35f) : Mathf.SmoothStep(1f, -1f, (phase - 1.2f) / 0.35f));
                    break;
            }
            holder.transform.SetPositionAndRotation(p * unit, Quaternion.Euler(0f, yaw, 0f) * turned);
        }

        // ---------------------------------------------------------------- picture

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
                Quaternion look = Quaternion.Euler(orbit.y, 180f + orbit.x, 0f);
                Vector3 center = turned * new Vector3(0f, -0.12f * unit, 0.05f * unit);
                cam.transform.SetPositionAndRotation(center - look * Vector3.forward * (1.6f * unit / zoom), look);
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
            var next = (MacaronSoftPhysics)EditorGUILayout.ObjectField("Soft Physics", settings, typeof(MacaronSoftPhysics), true);
            if (EditorGUI.EndChangeCheck())
            {
                settings = next;
                serialized = null;
                EditorApplication.delayCall += Rebuild;
            }
            if (settings != null)
            {
                if (serialized == null || serialized.targetObject != settings) serialized = new SerializedObject(settings);
                serialized.Update();
                SoftPhysicsInspector.DrawSettings(serialized);
                serialized.ApplyModifiedProperties();
                GUILayout.Space(6f);
                EditorGUILayout.HelpBox(SoftText.T("手感會立即反映。品質、壓扁與拉伸、重力流向改變後，請按「重新產生」。\n預覽不含手的碰撞與抓取，幅度是近似值，最後請在遊戲內確認。"), MessageType.Info);
            }
            EditorGUILayout.EndScrollView();
        }

        void Stage()
        {
            int nextPose = GUILayout.Toolbar((int)pose, new[] { SoftText.T("站立"), SoftText.T("仰躺"), SoftText.T("前傾"), SoftText.T("側躺"), SoftText.T("倒立") });
            if (nextPose != (int)pose)
            {
                pose = (Pose)nextPose;
                orbit = Views[nextPose];
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                motion = (Motion)GUILayout.Toolbar((int)motion, new[] { SoftText.T("靜止"), SoftText.T("走路"), SoftText.T("跳躍"), SoftText.T("轉身") });
                using (new EditorGUI.DisabledScope(sim == null))
                    if (GUILayout.Button(SoftText.T("推一下"), GUILayout.Width(80f))) sim.Push(holder.transform.rotation * new Vector3(0.4f, 1.6f, 0f) * unit);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                bodyOnly = GUILayout.Toggle(bodyOnly, SoftText.T("只看身體"), GUILayout.Width(110f));
                GUILayout.FlexibleSpace();
                bool stale = sim != null && settings != null && Signature() != builtFrom;
                if (stale) GUILayout.Label(SoftText.T("設定已改變"), EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(settings == null))
                    if (GUILayout.Button(SoftText.T("重新產生"), GUILayout.Width(110f))) EditorApplication.delayCall += Rebuild;
            }
            Rect r = GUILayoutUtility.GetRect(100f, 4000f, 100f, 4000f);
            if (Event.current.type == EventType.Repaint) view = r;
            Orbit(r);
            if (sim == null)
            {
                EditorGUI.HelpBox(new Rect(r.x + 8f, r.y + 8f, r.width - 16f, 44f),
                    problem ?? SoftText.T(settings == null ? "請選擇角色上的 Soft Physics 元件。" : "請按「重新產生」。"), MessageType.Info);
                return;
            }
            if (image != null) GUI.DrawTexture(r, image, ScaleMode.StretchToFill, false);
            GUI.Label(new Rect(r.x + 8f, r.yMax - 22f, r.width - 16f, 18f),
                SoftText.F("左 {0:0}°　右 {1:0}°　拖曳旋轉，滾輪縮放", sim.LeftAngle, sim.RightAngle), EditorStyles.miniLabel);
        }

        void Orbit(Rect r)
        {
            Event e = Event.current;
            int id = GUIUtility.GetControlID("MCR_SoftOrbit".GetHashCode(), FocusType.Passive, r);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (r.Contains(e.mousePosition)) { GUIUtility.hotControl = id; e.Use(); }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    orbit.x = Mathf.Repeat(orbit.x + 0.5f * e.delta.x + 180f, 360f) - 180f;
                    orbit.y = Mathf.Clamp(orbit.y + 0.5f * e.delta.y, -85f, 85f);
                    e.Use();
                    break;
                case EventType.ScrollWheel:
                    if (!r.Contains(e.mousePosition)) break;
                    zoom = Mathf.Clamp(zoom * Mathf.Pow(0.95f, e.delta.y), 0.3f, 4f);
                    e.Use();
                    break;
            }
        }
    }
}
