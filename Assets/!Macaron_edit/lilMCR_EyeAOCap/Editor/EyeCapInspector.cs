using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.EyeAOCap
{
    [CustomEditor(typeof(MacaronEyeAOCap))]
    internal sealed class EyeCapInspector : Editor
    {
        public const string ShaderName = "Hidden/Macaron/EyeAOCapDepth";

        CapAnalysis analysis;
        string analysisKey;
        // Indices only. The positions come from previewWorld, which is baked again whenever the preview may have moved.
        HashSet<int[]> previewOutlines;
        readonly List<int> lidBoundary = new List<int>();
        Vector3[] loopPoints = Array.Empty<Vector3>();
        readonly Vector3[] edgePoints = new Vector3[2];
        Mesh previewBakeMesh;
        readonly List<Vector3> previewWorld = new List<Vector3>();
        // What previewWorld was baked from.
        const double PreviewBakeMaxAge = 0.25;      // seconds; another tool may edit the preview mesh without telling us
        SkinnedMeshRenderer bakedFrom;
        Mesh bakedMesh;
        int bakedRevision;
        double bakedTime;
        readonly List<Matrix4x4> bakedPose = new List<Matrix4x4>();
        readonly List<float> bakedWeights = new List<float>();

        [MenuItem("Macaron/Eye AO Guard 白目のAO対策", false, 48)]
        static void AddToSelectedAvatar()
        {
            var avatar = FindAvatarRoot(Selection.activeGameObject);
            if (avatar == null)
            {
                EditorUtility.DisplayDialog("lilMCR", EyeCapText.T("請先在 Hierarchy 選擇角色。"), "OK");
                return;
            }
            var existing = avatar.GetComponentInChildren<MacaronEyeAOCap>(true);
            if (existing != null) { Selection.activeObject = existing.gameObject; EditorGUIUtility.PingObject(existing); return; }

            Transform root = MacaronContainer.EnsureRoot(avatar);
            var go = new GameObject(MacaronEyeAOCap.ObjectName);
            Undo.RegisterCreatedObjectUndo(go, "lilMCR Eye AO Guard");
            Undo.SetTransformParent(go.transform, root, false, "lilMCR Eye AO Guard");
            var c = Undo.AddComponent<MacaronEyeAOCap>(go);
            c.sourceRenderer = GuessFace(avatar);
            if (c.sourceRenderer != null) c.blinkShapeName = GuessBlink(avatar, c.sourceRenderer);
            Selection.activeObject = go;
        }

        [MenuItem("Macaron/Eye AO Guard 白目のAO対策", true)]
        static bool AddToSelectedAvatarValidate() { return Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject); }

        internal static GameObject FindAvatarRoot(GameObject go)
        {
            if (go == null) return null;
            for (var t = go.transform; t != null; t = t.parent)
                foreach (var c in t.GetComponents<Component>())
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") return t.gameObject;
            var anim = go.GetComponentInParent<Animator>();
            return anim != null ? anim.gameObject : go.transform.root.gameObject;
        }

        /// <summary>The face: the renderer whose mesh has vertices nearest the eyes and the most shape keys.</summary>
        internal static SkinnedMeshRenderer GuessFace(GameObject avatar)
        {
            SkinnedMeshRenderer best = null; int bestScore = -1;
            foreach (var r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null) continue;
                string n = r.name.ToLowerInvariant();
                int score = r.sharedMesh.blendShapeCount;
                if (n == "body" || n.Contains("face") || n.Contains("head")) score += 1000;
                if (n.Contains("hair") || n.Contains("cloth")) score -= 1000;
                if (score > bestScore) { bestScore = score; best = r; }
            }
            return best;
        }

        internal static string GuessBlink(GameObject avatar, SkinnedMeshRenderer face)
        {
            var mesh = face.sharedMesh;
            // The descriptor's eyelid blink shape, when set.
            foreach (var c in avatar.GetComponents<Component>())
            {
                if (c == null || c.GetType().Name != "VRCAvatarDescriptor") continue;
                var so = new SerializedObject(c);
                var ids = so.FindProperty("customEyeLookSettings.eyelidsBlendshapes");
                var mesh2 = so.FindProperty("customEyeLookSettings.eyelidsSkinnedMesh");
                if (ids != null && ids.isArray && ids.arraySize > 0 && mesh2 != null && mesh2.objectReferenceValue == face)
                {
                    int i = ids.GetArrayElementAtIndex(0).intValue;
                    if (i >= 0 && i < mesh.blendShapeCount) return mesh.GetBlendShapeName(i);
                }
            }
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                string n = mesh.GetBlendShapeName(i).ToLowerInvariant();
                if (n == "blink" || n.Contains("blink") || n.Contains("まばたき") || n == "eye_close") return mesh.GetBlendShapeName(i);
            }
            return "";
        }

        internal static void EyeBones(MacaronEyeAOCap c, out Transform left, out Transform right, out Transform head)
        {
            left = right = head = null;
            var avatar = FindAvatarRoot(c.gameObject);
            var anim = avatar != null ? avatar.GetComponent<Animator>() : null;
            if (anim == null || !anim.isHuman) return;
            left = anim.GetBoneTransform(HumanBodyBones.LeftEye);
            right = anim.GetBoneTransform(HumanBodyBones.RightEye);
            head = anim.GetBoneTransform(HumanBodyBones.Head);
        }

        internal static bool InvalidateCacheFor(Renderer sourceRenderer)
        {
            bool any = false;
            var inspectors = Resources.FindObjectsOfTypeAll<EyeCapInspector>();
            for (int i = 0; i < inspectors.Length; i++)
            {
                var insp = inspectors[i];
                if (insp == null) continue;
                var cap = insp.target as MacaronEyeAOCap;
                if (sourceRenderer != null && (cap == null || cap.sourceRenderer != sourceRenderer)) continue;
                insp.analysis = null;
                insp.analysisKey = null;
                insp.Repaint();
                any = true;
            }
            return any;
        }

        CapAnalysis GetAnalysis(MacaronEyeAOCap c)
        {
            string key = c.sourceRenderer ? c.sourceRenderer.GetInstanceID() + "|" + (c.sourceRenderer.sharedMesh ? c.sourceRenderer.sharedMesh.GetInstanceID() : 0) : "0";
            key += "|" + (int)c.rimMode + "|" + c.blinkShapeName + "|" + c.weldEpsilon.ToString("R") + "|" + c.manualVertexCount;
            if (c.manualHoles != null)
                foreach (var t in c.manualHoles) key += "," + t;
            if (analysis != null && key == analysisKey) return analysis;
            EyeBones(c, out var l, out var r, out var h);
            try { analysis = EyeCapBuilder.Analyze(c.sourceRenderer, c, l, r, h); }
            catch (Exception e) { analysis = new CapAnalysis(); analysis.warnings.Add(e.Message); }
            previewOutlines = new HashSet<int[]>(EyeCapBuilder.ChosenOutlines(analysis, c));
            lidBoundary.Clear();
            if (EyeCapBuilder.UsesLidPatch(analysis, c) && analysis.lidTriangles.Count > 0)
                CollectLidBoundary(analysis.lidTriangles, lidBoundary);
            analysisKey = key;
            SceneView.RepaintAll();
            return analysis;
        }

        // Same look as the other lilMCR components: banner, numbered steps, boxed blocks.
        public override void OnInspectorGUI()
        {
            var c = (MacaronEyeAOCap)target;
            serializedObject.Update();

            MacaronGUI.Banner("lilMCR Eye AO Guard · " + EyeCapText.T("眼白 AO 防止"), EyeCapText.T("避免世界 AO 壓暗眼白。"));
            ML.LanguagePopup();
#if !LILMCR_NDMF
            EditorGUILayout.HelpBox(EyeCapText.T("需要 NDMF。"), MessageType.Warning);
#endif
            if (Shader.Find(ShaderName) == null)
                EditorGUILayout.HelpBox(EyeCapText.T("找不到 Shader，請重新匯入套件。"), MessageType.Error);
            GUILayout.Space(4f);

            // 1. Face
            MacaronGUI.Step(1, EyeCapText.T("臉部"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("sourceRenderer"), new GUIContent(EyeCapText.T("臉部 Renderer")));
                if (c.sourceRenderer == null && GUILayout.Button(EyeCapText.T("自動尋找臉部")))
                {
                    var avatar = FindAvatarRoot(c.gameObject);
                    if (avatar != null)
                    {
                        Undo.RecordObject(c, "lilMCR Eye AO Guard");
                        c.sourceRenderer = GuessFace(avatar);
                        if (c.sourceRenderer != null && string.IsNullOrEmpty(c.blinkShapeName)) c.blinkShapeName = GuessBlink(avatar, c.sourceRenderer);
                        serializedObject.Update();
                    }
                }
                DrawDuplicateWarning(c);
            }
            serializedObject.ApplyModifiedProperties();
            if (c.sourceRenderer == null) return;
            GUILayout.Space(8f);

            var a = GetAnalysis(c);

            // 2. Eye holes
            MacaronGUI.Step(2, EyeCapText.T("眼洞"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                serializedObject.Update();
                var mode = serializedObject.FindProperty("rimMode");
                int m = EditorGUILayout.Popup(new GUIContent(EyeCapText.T("眼洞的找法"), EyeCapText.T("自動：臉部網格在眼睛骨骼附近的開口。眨眼區域：眨眼 Shape Key 會移動的範圍。手動：在 UV 選取視窗中點選眼洞。")),
                    mode.enumValueIndex, new[] { new GUIContent(EyeCapText.T("自動")), new GUIContent(EyeCapText.T("眨眼區域")), new GUIContent(EyeCapText.T("手動")) });
                if (m != mode.enumValueIndex) mode.enumValueIndex = m;
                serializedObject.ApplyModifiedProperties();
                if (c.rimMode == MacaronEyeAOCap.RimMode.BlinkRegion) DrawBlinkPopup(c);
                if (c.rimMode == MacaronEyeAOCap.RimMode.Manual)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(EyeCapText.T("開啟 UV 選取視窗"), GUILayout.Height(24))) EyeCapUvWindow.Open(c);
                        EditorGUILayout.LabelField(EyeCapText.F("已選 {0} 個", c.manualHoles.Count), GUILayout.Width(80));
                    }
                }
                foreach (var w in a.warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            }
            GUILayout.Space(8f);

            // 3. Shape
            MacaronGUI.Step(3, EyeCapText.T("形狀"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                serializedObject.Update();
                EditorGUILayout.Slider(serializedObject.FindProperty("inset"), 0f, 0.005f, new GUIContent(EyeCapText.T("往內退 (m)"), EyeCapText.T("整片蓋子往眼睛內側退的距離，保留眼瞼邊緣的深度（睫毛與眼瞼的接觸陰影）。")));
                EditorGUILayout.Slider(serializedObject.FindProperty("domeHeight"), 0f, 0.01f, new GUIContent(EyeCapText.T("中央隆起 (m)"), EyeCapText.T("蓋子中央往外隆起的高度，讓蓋子接上臉的弧度，眼睛邊緣的 AO 殘留會更少。建議 3–6 mm；0 = 平的蓋子。")));
                serializedObject.ApplyModifiedProperties();
            }
            GUILayout.Space(8f);

            // 4. Output
            MacaronGUI.Step(4, EyeCapText.T("輸出"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                serializedObject.Update();
                var output = serializedObject.FindProperty("outputMode");
                int o = EditorGUILayout.Popup(new GUIContent(EyeCapText.T("輸出方式"), EyeCapText.T("獨立 Renderer：不投影，用 Modular Avatar 同步 Shape Key（建議）。子網格：加在臉部網格上，任何臉部動畫都會同步，但會跟臉一起投影。")),
                    output.enumValueIndex, new[] { new GUIContent(EyeCapText.T("獨立 Renderer（建議）")), new GUIContent(EyeCapText.T("臉部子網格")) });
                if (o != output.enumValueIndex) output.enumValueIndex = o;
                if (c.outputMode == MacaronEyeAOCap.OutputMode.SeparateRenderer)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("menuToggle"), new GUIContent(EyeCapText.T("加入選單開關")));
                    using (new EditorGUI.DisabledScope(!c.menuToggle))
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("defaultOn"), new GUIContent(EyeCapText.T("預設開啟")));
                }
                serializedObject.ApplyModifiedProperties();
            }
            GUILayout.Space(8f);

            // 5. Preview
            if (PreviewSwitch(out _) != null)
            {
                MacaronGUI.Step(5, EyeCapText.T("預覽"));
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawPreviewToggle(c.sourceRenderer);
            }
        }

        void DrawDuplicateWarning(MacaronEyeAOCap c)
        {
            if (c.sourceRenderer == null) return;
            var root = FindAvatarRoot(c.gameObject);
            if (root == null) return;
            // The build applies the first one in hierarchy order.
            foreach (var other in root.GetComponentsInChildren<MacaronEyeAOCap>(true))
            {
                if (other == c) break;
                if (other.sourceRenderer == c.sourceRenderer && other.enabled && other.gameObject.activeInHierarchy)
                {
                    EditorGUILayout.HelpBox(EyeCapText.F("{0} 已經有另一個 Eye AO Guard，這個不會套用。", c.sourceRenderer.name), MessageType.Warning);
                    break;
                }
            }
        }

        /// <summary>
        /// The NDMF Scene preview builds the lid on every change and is heavy, so it runs only after the user turns it
        /// on here and only while this Inspector is showing the component: it is switched off again when the
        /// Inspector goes away (another object selected, window closed, scripts reloaded). The switch lives in the
        /// NDMF assembly and is reached by name so this Inspector works without NDMF too.
        /// </summary>
        static System.Reflection.PropertyInfo PreviewSwitch(out object owner)
        {
            owner = null;
            var type = Type.GetType("lilMCR.EyeAOCap.EyeCapPreviewFilter, lilMCR.EyeAOCap.NDMF");
            var node = type?.GetField("Toggle", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(null);
            owner = node?.GetType().GetProperty("IsEnabled")?.GetValue(node);
            return owner?.GetType().GetProperty("Value");
        }

        static void SetPreview(bool on)
        {
            object owner;
            var prop = PreviewSwitch(out owner);
            if (prop == null || (bool)prop.GetValue(owner) == on) return;
            prop.SetValue(owner, on);
            SceneView.RepaintAll();
        }

        void OnEnable()
        {
            SetPreview(false);    // a value left on from an earlier session never starts by itself
            AssemblyReloadEvents.beforeAssemblyReload -= DisposePreviewResources;
            AssemblyReloadEvents.beforeAssemblyReload += DisposePreviewResources;
        }

        void OnDisable()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= DisposePreviewResources;
            DisposePreviewResources();
            SetPreview(false);
        }

        void DisposePreviewResources()
        {
            if (previewBakeMesh != null)
            {
                UnityEngine.Object.DestroyImmediate(previewBakeMesh);
                previewBakeMesh = null;
            }
            previewWorld.Clear();
            bakedFrom = null;
        }

        static GUIStyle s_previewButton;

        static void DrawPreviewToggle(SkinnedMeshRenderer face)
        {
            object owner;
            var prop = PreviewSwitch(out owner);
            if (prop == null) return;
            bool on = (bool)prop.GetValue(owner);
            if (face != null && face.sharedMesh != null && face.sharedMaterials.Length > face.sharedMesh.subMeshCount)
            {
                if (on) SetPreview(false);
                EditorGUILayout.LabelField(EyeCapText.T("臉部有額外材質欄位，無法預覽。"), EditorStyles.wordWrappedMiniLabel);
                return;
            }
            if (s_previewButton == null)
                s_previewButton = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, fontSize = 13 };
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = on ? MacaronGUI.AccentDark : MacaronGUI.Accent;
            string label = on ? "■  " + EyeCapText.T("停止預覽") : "▶  " + EyeCapText.T("Scene 預覽");
            if (GUILayout.Button(label, s_previewButton, GUILayout.Height(30f))) SetPreview(!on);
            GUI.backgroundColor = old;
            EditorGUILayout.LabelField(EyeCapText.T("離開此元件時自動關閉。"), EditorStyles.centeredGreyMiniLabel);
        }

        void DrawBlinkPopup(MacaronEyeAOCap c)
        {
            var mesh = c.sourceRenderer ? c.sourceRenderer.sharedMesh : null;
            if (mesh == null) return;
            var names = new string[mesh.blendShapeCount];
            for (int i = 0; i < names.Length; i++) names[i] = mesh.GetBlendShapeName(i);
            int cur = Array.IndexOf(names, c.blinkShapeName);
            int next = EditorGUILayout.Popup(EyeCapText.T("眨眼 Shape Key"), cur, names);
            if (next != cur && next >= 0)
            {
                Undo.RecordObject(c, "lilMCR Eye AO Guard");
                c.blinkShapeName = names[next];
                serializedObject.Update();
            }
        }

        IReadOnlyList<Vector3> ResolveDrawWorld(SkinnedMeshRenderer face, CapAnalysis a)
        {
            if (face == null || a.mesh == null) return a.world;
            if (!MacaronCore.TryResolvePreviewGeometry(face, a.mesh, out Renderer targetR, out Mesh targetMesh, allowAppendedVertices: true))
                return a.world;
            var targetSmr = targetR as SkinnedMeshRenderer;
            if (targetSmr == null || targetSmr == face || targetMesh == null || targetMesh.vertexCount < a.mesh.vertexCount)
                return a.world;
            if (previewBakeMesh == null)
                previewBakeMesh = new Mesh { name = "lilMCR_EyeAOGuard_PreviewBake", hideFlags = HideFlags.HideAndDontSave };
            if (!PreviewBakeIsCurrent(targetSmr, targetMesh)
                && !EyeCapBuilder.BakeWorldInto(targetSmr, previewBakeMesh, previewWorld))
            {
                bakedFrom = null;
                return a.world;
            }
            return previewWorld.Count >= a.mesh.vertexCount ? previewWorld : a.world;
        }

        /// <summary>True when nothing that moves the preview vertices changed since the last bake. Otherwise stores the new state.</summary>
        bool PreviewBakeIsCurrent(SkinnedMeshRenderer smr, Mesh mesh)
        {
            double now = EditorApplication.timeSinceStartup;
            bool same = bakedFrom == smr && bakedMesh == mesh && bakedRevision == MacaronCore.PreviewGeometryRevision
                && now - bakedTime < PreviewBakeMaxAge;
            bakedFrom = smr;
            bakedMesh = mesh;
            bakedRevision = MacaronCore.PreviewGeometryRevision;

            Transform[] bones = smr.bones;
            same &= bakedPose.Count == bones.Length + 1;
            if (!same) bakedPose.Clear();
            for (int i = 0; i <= bones.Length; i++)
            {
                Transform t = i < bones.Length ? bones[i] : smr.transform;
                Matrix4x4 m = t != null ? t.localToWorldMatrix : Matrix4x4.zero;
                if (i >= bakedPose.Count) bakedPose.Add(m);
                else if (!bakedPose[i].Equals(m)) { bakedPose[i] = m; same = false; }
            }

            int shapes = mesh.blendShapeCount;
            same &= bakedWeights.Count == shapes;
            if (bakedWeights.Count != shapes) bakedWeights.Clear();
            for (int i = 0; i < shapes; i++)
            {
                float w = smr.GetBlendShapeWeight(i);
                if (i >= bakedWeights.Count) bakedWeights.Add(w);
                else if (bakedWeights[i] != w) { bakedWeights[i] = w; same = false; }
            }

            if (!same) bakedTime = now;
            return same;
        }

        void OnSceneGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            var c = (MacaronEyeAOCap)target;
            if (c.sourceRenderer == null) return;
            var a = GetAnalysis(c);
            if (a.mesh == null || a.world == null) return;
            // Sample world-space overlay positions from the active NDMF preview proxy when present,
            // while keeping analysis/manualHoles indices anchored to c.sourceRenderer.sharedMesh's prefix vertices.
            IReadOnlyList<Vector3> world = ResolveDrawWorld(c.sourceRenderer, a);
            if (world == null) return;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
            Handles.color = Color.green;
            foreach (var o in previewOutlines) DrawLoop(world, o, 4f);
            for (int i = 0; i < lidBoundary.Count; i += 2)
            {
                int p = lidBoundary[i], q = lidBoundary[i + 1];
                if ((uint)p >= (uint)world.Count || (uint)q >= (uint)world.Count) continue;
                edgePoints[0] = world[p];
                edgePoints[1] = world[q];
                Handles.DrawAAPolyLine(3f, edgePoints);
            }
        }

        static void CollectLidBoundary(List<int> triangles, List<int> edges)
        {
            var count = new Dictionary<long, int>(MacaronEdgeKeyComparer.Instance);
            for (int i = 0; i + 2 < triangles.Count; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    int p = triangles[i + k], q = triangles[i + (k + 1) % 3];
                    long key = p < q ? ((long)p << 32) | (uint)q : ((long)q << 32) | (uint)p;
                    count.TryGetValue(key, out int m);
                    count[key] = m + 1;
                }
            foreach (var pair in count)
            {
                if (pair.Value != 1) continue;
                edges.Add((int)(pair.Key >> 32));
                edges.Add((int)(pair.Key & 0xffffffff));
            }
        }

        void DrawLoop(IReadOnlyList<Vector3> world, int[] loop, float width)
        {
            if (loop == null || loop.Length < 2) return;
            if (loopPoints.Length < loop.Length + 1) loopPoints = new Vector3[loop.Length + 1];
            var pts = loopPoints;
            for (int i = 0; i < loop.Length; i++)
            {
                int idx = loop[i];
                if ((uint)idx >= (uint)world.Count) return;
                pts[i] = world[idx];
            }
            pts[loop.Length] = pts[0];
            Handles.DrawAAPolyLine(width, loop.Length + 1, pts);
        }
    }
}
