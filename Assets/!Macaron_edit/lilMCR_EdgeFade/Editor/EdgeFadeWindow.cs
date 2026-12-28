using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace lilMCR.EdgeFade
{
    /// <summary>
    /// Edge Fade window: pick a renderer and material slot, click the UV islands to fade, adjust, check the result in
    /// the Scene and the mask view, then Apply. Nothing is added to the avatar: Apply writes a transparent copy of the
    /// material plus the generated mask into the project and puts it into the slot (Undo / Restore bring the original
    /// back). The Scene preview draws a hidden copy of the renderer with the preview material while the original is
    /// switched off for rendering only, so the scene itself is not changed.
    /// </summary>
    internal sealed class EdgeFadeWindow : EditorWindow
    {
        [SerializeField] EdgeFadeSettings settings = new EdgeFadeSettings();
        [SerializeField] Renderer targetRenderer;
        [SerializeField] int slot;
        [SerializeField] bool scenePreview = true;
        [SerializeField] int[] savedTriangles = Array.Empty<int>();
        [SerializeField] int[] savedEdge = Array.Empty<int>();
        [SerializeField] int savedTriangleCount;
        [SerializeField] string meshSyncWarning;

        internal Renderer TargetRenderer => targetRenderer;
        internal int Slot => slot;

        readonly EdgeFadeTarget target = new EdgeFadeTarget();
        Mesh mesh;
        Material loadedSlotMaterial;
        int[] tris;
        int[] island;               // per triangle
        Vector2[] uv;
        Vector4 st = new Vector4(1, 1, 0, 0);
        Texture tex;
        HashSet<int> selected = new HashSet<int>();
        HashSet<int> edgeSelected = new HashSet<int>();     // selected triangles shaped by the mesh edge
        int hoverIsland = -1;
        float zoom = 1f;
        Vector2 pan;
        static Material lineMat;
        int view;                   // 0 texture, 1 result mask
        bool showWire = true;
        readonly Vector2[] clipA = new Vector2[12], clipB = new Vector2[12];
        // The UV view tests every triangle per mouse move and draws all lines per repaint: both keep what only a new mesh or view changes.
        Vector2[] corners, cornersUv;
        int[] cornersTris;
        Vector4 cornersSt;
        readonly List<Vector2> wire = new List<Vector2>();
        Vector2[] wireCorners;
        Rect wireCanvas;
        float wireWidth, wireHeight;
        Vector2 scroll;

        EdgeFadeResult preview;
        Texture2D maskGray;
        double previewAt = -1;
        string lastApply;
        bool lastApplyOk;
        bool applied;               // the slot holds a material made by Apply

        // Scene preview
        const string PreviewCoordinatorId = "lilMCR.EdgeFade";
        const double BackgroundSyncInterval = 0.15;
        static readonly HashSet<EdgeFadeWindow> s_instances = new HashSet<EdgeFadeWindow>();
        static bool s_coordinatorRegistered;

        GameObject previewObject;
        Renderer previewRenderer;
        Renderer hiddenRenderer;
        bool originalForceRenderingOff;
        bool suspendedByCoordinator;
        Material suspendedSlotMaterial;
        double nextSceneSyncAt;
        Mesh cachedPreviewMesh;
        int cachedBlendShapeCount;
        float[] cachedBlendWeights;
        Vector3 lastSyncPos;
        Quaternion lastSyncRot;
        Vector3 lastSyncScale;
        bool lastSyncActive;
        bool hasLastSyncState;

        [InitializeOnLoadMethod]
        static void RegisterPreviewCoordinator()
        {
            if (s_coordinatorRegistered) return;
            s_coordinatorRegistered = true;
            MacaronPreviewCoordinator.RegisterLivePreview(new MacaronLivePreviewRegistration
            {
                Id = PreviewCoordinatorId,
                OwnerWindowTypeName = nameof(EdgeFadeWindow),
                IsActive = IsAnyPreviewActive,
                Suspend = SuspendAllPreviews,
                Resume = ResumeAllPreviews,
                UnwrapMaterial = UnwrapPreviewMaterial,
                RestoreCloneForBuild = RestoreCloneForBuild,
            });
            AssemblyReloadEvents.beforeAssemblyReload -= OnStaticBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnStaticBeforeAssemblyReload;
        }

        static void OnStaticBeforeAssemblyReload()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= OnStaticBeforeAssemblyReload;
            s_coordinatorRegistered = false;
            MacaronPreviewCoordinator.UnregisterLivePreview(PreviewCoordinatorId);
            DestroyLineMat();
        }

        static bool IsAnyPreviewActive()
        {
            foreach (var w in s_instances)
                if (w != null && (w.previewObject != null || w.hiddenRenderer != null || w.suspendedByCoordinator))
                    return true;
            return false;
        }

        static void SuspendAllPreviews()
        {
            if (s_instances.Count == 0) return;
            foreach (var w in new List<EdgeFadeWindow>(s_instances))
                if (w != null) w.SuspendPreview();
        }

        static void ResumeAllPreviews()
        {
            if (s_instances.Count == 0) return;
            foreach (var w in new List<EdgeFadeWindow>(s_instances))
                if (w != null) w.ResumePreview();
        }

        static Material UnwrapPreviewMaterial(Material mat)
        {
            if (mat == null) return null;
            foreach (var w in s_instances)
            {
                if (w == null || w.preview == null) continue;
                var outputs = w.preview.outputs;
                for (int i = 0; i < outputs.Count; i++)
                {
                    if (outputs[i].material == mat && outputs[i].source != null)
                        return outputs[i].source;
                }
            }
            return null;
        }

        static int RestoreCloneForBuild(GameObject avatarRoot)
        {
            if (avatarRoot == null || s_instances.Count == 0) return 0;
            int restored = 0;
            foreach (var w in s_instances)
            {
                if (w == null || w.hiddenRenderer == null || w.originalForceRenderingOff) continue;
                Transform srcRoot = MacaronCore.FindAvatarRoot(w.hiddenRenderer.transform);
                if (srcRoot == null) srcRoot = w.hiddenRenderer.transform.root;
                Renderer targetRendererOnClone = null;
                if (avatarRoot == srcRoot.gameObject)
                {
                    targetRendererOnClone = w.hiddenRenderer;
                }
                else
                {
                    Transform cloneTf = MacaronCore.Counterpart(srcRoot, w.hiddenRenderer.transform, avatarRoot.transform);
                    if (cloneTf != null) targetRendererOnClone = cloneTf.GetComponent(w.hiddenRenderer.GetType()) as Renderer;
                }
                if (targetRendererOnClone != null && targetRendererOnClone.forceRenderingOff)
                {
                    targetRendererOnClone.forceRenderingOff = false;
                    restored++;
                }
            }
            return restored;
        }

        static void DestroyLineMat()
        {
            if (lineMat != null) DestroyImmediate(lineMat);
            lineMat = null;
        }

        [MenuItem("Macaron/Edge Fade 眉・アイラインのぼかし", false, 50)]
        static void Open()
        {
            var w = GetWindow<EdgeFadeWindow>();
            w.titleContent = new GUIContent(EFText.T("邊緣淡出"));
            w.minSize = new Vector2(760, 560);
            var go = Selection.activeGameObject;
            if (go != null && !EditorUtility.IsPersistent(go))
            {
                var r = go.GetComponent<Renderer>();
                if (r == null)
                {
                    var avatar = EdgeFadeApply.FindAvatarRoot(go);
                    foreach (var s in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        string n = s.name.ToLowerInvariant();
                        if (n == "body" || n.Contains("face") || n.Contains("head")) { r = s; break; }
                    }
                }
                if (r != null && r != w.targetRenderer) { w.targetRenderer = r; w.slot = 0; w.savedTriangles = Array.Empty<int>(); w.savedEdge = Array.Empty<int>(); w.savedTriangleCount = 0; w.lastApply = null; w.meshSyncWarning = null; w.LoadTarget(true); }
            }
            w.Show();
        }

        void OnEnable()
        {
            RegisterPreviewCoordinator();
            s_instances.Add(this);
            wantsMouseMove = true;
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            EditorApplication.playModeStateChanged += OnPlayMode;
            MacaronUndoHelper.Subscribe(OnUndoRedo);
            Undo.postprocessModifications -= OnPostprocessModifications;
            Undo.postprocessModifications += OnPostprocessModifications;
            LoadTarget(false);
        }

        void OnDisable()
        {
            s_instances.Remove(this);
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            MacaronUndoHelper.Unsubscribe(OnUndoRedo);
            Undo.postprocessModifications -= OnPostprocessModifications;
            suspendedByCoordinator = false;
            suspendedSlotMaterial = null;
            EndScenePreview();
            ClearPreview();
            if (s_instances.Count == 0) DestroyLineMat();
        }

        UndoPropertyModification[] OnPostprocessModifications(UndoPropertyModification[] modifications)
        {
            if (previewObject != null && hiddenRenderer != null && modifications != null)
            {
                Transform hiddenTf = hiddenRenderer.transform;
                for (int i = 0; i < modifications.Length; i++)
                {
                    Object targetObj = modifications[i].currentValue != null ? modifications[i].currentValue.target : null;
                    if (targetObj == hiddenRenderer || targetObj == hiddenTf)
                    {
                        nextSceneSyncAt = 0;
                        break;
                    }
                }
            }
            return modifications;
        }

        void OnBeforeAssemblyReload()
        {
            suspendedByCoordinator = false;
            suspendedSlotMaterial = null;
            EndScenePreview();
            ClearPreview();
            DestroyLineMat();
        }

        void OnPlayMode(PlayModeStateChange s)
        {
            suspendedByCoordinator = false;
            suspendedSlotMaterial = null;
            EndScenePreview();
        }

        void OnUndoRedo()
        {
            if (targetRenderer == null)
            {
                if (mesh != null) { LoadTarget(false); Repaint(); }
                return;
            }
            var currentMesh = EdgeFadeApply.MeshOf(targetRenderer);
            var mats = targetRenderer.sharedMaterials ?? Array.Empty<Material>();
            int clampedSlot = currentMesh != null && currentMesh.subMeshCount > 0
                ? Mathf.Clamp(slot, 0, Mathf.Max(0, Mathf.Min(mats.Length, currentMesh.subMeshCount) - 1))
                : 0;
            var currentMat = clampedSlot < mats.Length ? MacaronCore.UnwrapPreviewMaterial(mats[clampedSlot]) : null;
            int currentSubTriCount = EdgeFadeMeshEditSync.GetSubMeshTriCount(currentMesh, clampedSlot);
            bool meshChanged = currentMesh != mesh;
            bool slotChanged = targetRenderer != target.renderer || slot != target.slot;
            bool matChanged = currentMat != loadedSlotMaterial;
            bool triCountChanged = currentMesh != null && (tris == null || Math.Max(0, currentSubTriCount) * 3 != tris.Length);
            bool selChanged = !MatchesSet(selected, savedTriangles) || !MatchesSet(edgeSelected, savedEdge);
            if (!meshChanged && !slotChanged && !matChanged && !triCountChanged && !selChanged)
            {
                if (previewObject != null) SyncScenePreviewImmediate();
                return;
            }

            if (meshChanged && savedTriangles != null && savedTriangles.Length > 0 &&
                savedTriangleCount > 0 && currentSubTriCount >= 0 && savedTriangleCount != currentSubTriCount)
            {
                var info = EdgeFadeApply.ReadInfo(currentMat);
                if (info != null && info.triangleCount == currentSubTriCount)
                {
                    LoadTarget(true);
                    Repaint();
                    return;
                }
                int oldCount = savedTriangleCount;
                savedTriangles = Array.Empty<int>();
                savedEdge = Array.Empty<int>();
                lastApply = null;
                meshSyncWarning = EFText.F(
                    "網格三角面數已變更（{0} → {1}），已清除先前儲存的選取範圍，請重新選取。",
                    oldCount, currentSubTriCount);
            }
            LoadTarget(false);
            Repaint();
        }

        static bool MatchesSet(HashSet<int> set, int[] arr)
        {
            int len = arr != null ? arr.Length : 0;
            if (set.Count != len) return false;
            for (int i = 0; i < len; i++)
                if (!set.Contains(arr[i])) return false;
            return true;
        }

        internal void RefreshAfterMeshEdit()
        {
            LoadTarget(false);
            Repaint();
        }

        internal void SyncSelectionAfterMeshEdit(MacaronMeshEditEvent evt)
        {
            if (evt == null || evt.NewMesh == null) return;

            bool hadSelection = savedTriangles != null && savedTriangles.Length > 0;
            int prevSubTriCount = EdgeFadeMeshEditSync.GetPreviousSubMeshTriCount(evt, slot);
            int newSubTriCount = EdgeFadeMeshEditSync.GetSubMeshTriCount(evt.NewMesh, slot);
            int trackedTriCount = savedTriangleCount > 0 ? savedTriangleCount : target.triangleCount;

            Undo.RecordObject(this, "lilMCR Mesh Edit Sync Edge Fade");

            if (evt.Operation == MacaronMeshEditOperation.Restore &&
                (!evt.NewMesh.isReadable || (evt.PreviousMesh != null && !evt.PreviousMesh.isReadable)))
            {
                if (hadSelection)
                {
                    savedTriangles = Array.Empty<int>();
                    savedEdge = Array.Empty<int>();
                    lastApply = null;
                    meshSyncWarning = EFText.T("還原後的網格無法讀取幾何資料，無法對應先前的選取範圍，已清除選取，請重新選取。");
                }
                LoadTarget(false);
                EditorUtility.SetDirty(this);
                Repaint();
                return;
            }

            if (hadSelection && prevSubTriCount >= 0 && trackedTriCount > 0 && trackedTriCount != prevSubTriCount)
            {
                savedTriangles = Array.Empty<int>();
                savedEdge = Array.Empty<int>();
                lastApply = null;
                meshSyncWarning = EFText.F(
                    "網格三角面數已變更（{0} → {1}），已清除先前儲存的選取範圍，請重新選取。",
                    trackedTriCount, Mathf.Max(0, newSubTriCount));
                LoadTarget(false);
                EditorUtility.SetDirty(this);
                Repaint();
                return;
            }

            if (hadSelection && prevSubTriCount < 0 && newSubTriCount >= 0 && trackedTriCount > 0 && trackedTriCount != newSubTriCount)
            {
                savedTriangles = Array.Empty<int>();
                savedEdge = Array.Empty<int>();
                lastApply = null;
                meshSyncWarning = EFText.F(
                    "網格三角面數已變更（{0} → {1}），已清除先前儲存的選取範圍，請重新選取。",
                    trackedTriCount, newSubTriCount);
                LoadTarget(false);
                EditorUtility.SetDirty(this);
                Repaint();
                return;
            }

            int[] remappedTris = evt.RemapTrianglesForSubMesh(slot, savedTriangles, out _);
            int[] remappedEdge = remappedTris.Length > 0
                ? EdgeFadeMeshEditSync.IntersectSortedSubset(
                    evt.RemapTrianglesForSubMesh(slot, savedEdge, out _), remappedTris)
                : Array.Empty<int>();

            savedTriangles = remappedTris;
            savedEdge = remappedEdge;

            if (hadSelection && remappedTris.Length == 0)
            {
                lastApply = null;
                meshSyncWarning = EFText.T("先前選取的三角面已在網格編輯中全數移除，已清除選取範圍，請重新選取。");
            }
            else if (remappedTris.Length > 0)
            {
                meshSyncWarning = null;
            }

            LoadTarget(false);
            EditorUtility.SetDirty(this);
            Repaint();
        }

        /// <summary>Reads mesh, UVs and the slot's state. fromSlot: take the selection and settings stored by an earlier Apply.</summary>
        void LoadTarget(bool fromSlot)
        {
            suspendedByCoordinator = false;
            suspendedSlotMaterial = null;
            EndScenePreview();
            mesh = null; tris = null; island = null; tex = null; applied = false; loadedSlotMaterial = null;
            if (fromSlot) meshSyncWarning = null;
            target.renderer = targetRenderer; target.slot = slot; target.originalMaterial = null;
            if (targetRenderer == null) return;
            mesh = EdgeFadeApply.MeshOf(targetRenderer);
            if (mesh == null || mesh.subMeshCount == 0) return;
            var mats = MacaronPreviewCoordinator.UnwrapRendererMaterials(targetRenderer);
            slot = Mathf.Clamp(slot, 0, Mathf.Max(0, Mathf.Min(mats.Length, mesh.subMeshCount) - 1));
            target.slot = slot;
            tris = mesh.GetTopology(slot) == MeshTopology.Triangles ? mesh.GetTriangles(slot) : Array.Empty<int>();
            var list = new List<Vector2>(); mesh.GetUVs(0, list); uv = list.ToArray();
            if (uv.Length != mesh.vertexCount) uv = new Vector2[mesh.vertexCount];
            island = Islands(tris, mesh.vertexCount);

            var current = slot < mats.Length ? mats[slot] : null;
            loadedSlotMaterial = current;
            var info = EdgeFadeApply.ReadInfo(current);
            int n = tris.Length / 3;
            if (info != null)
            {
                applied = true;
                target.originalMaterial = EdgeFadeApply.LoadOriginal(info);
                if (fromSlot)
                {
                    if (!string.IsNullOrEmpty(info.settings)) JsonUtility.FromJsonOverwrite(info.settings, settings);
                    if (info.triangleCount > 0 && info.triangleCount != n)
                    {
                        savedTriangles = Array.Empty<int>();
                        savedEdge = Array.Empty<int>();
                        lastApply = null;
                        meshSyncWarning = EFText.F(
                            "網格三角面數已變更（{0} → {1}），已清除先前儲存的選取範圍，請重新選取。",
                            info.triangleCount, n);
                    }
                    else
                    {
                        savedTriangles = info.triangles ?? Array.Empty<int>();
                        savedEdge = info.edgeTriangles ?? Array.Empty<int>();
                    }
                }
            }
            var mat = EdgeFadeBaker.SourceMaterial(target, mats);
            tex = mat != null && mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
            st = mat != null && mat.HasProperty("_MainTex")
                ? new Vector4(mat.GetTextureScale("_MainTex").x, mat.GetTextureScale("_MainTex").y, mat.GetTextureOffset("_MainTex").x, mat.GetTextureOffset("_MainTex").y)
                : new Vector4(1, 1, 0, 0);
            selected = new HashSet<int>(savedTriangles ?? Array.Empty<int>());
            edgeSelected = new HashSet<int>(savedEdge ?? Array.Empty<int>());
            selected.RemoveWhere(i => i < 0 || i >= n);
            edgeSelected.IntersectWith(selected);
            SyncTarget();
            RequestPreview();
        }

        void SyncTarget()
        {
            var arr = new List<int>(selected); arr.Sort();
            var edges = new List<int>(edgeSelected); edges.Sort();
            savedTriangles = arr.ToArray();
            savedEdge = edges.ToArray();
            savedTriangleCount = tris != null ? tris.Length / 3 : 0;
            target.triangles = savedTriangles;
            target.edgeTriangles = savedEdge;
            target.triangleCount = savedTriangleCount;
        }

        void RequestPreview() { previewAt = EditorApplication.timeSinceStartup + 0.2; }

        void ClearPreview()
        {
            preview?.Destroy(); preview = null;
            if (maskGray != null) DestroyImmediate(maskGray);
            maskGray = null;
        }

        void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (previewObject != null && now >= nextSceneSyncAt)
            {
                nextSceneSyncAt = now + BackgroundSyncInterval;
                SyncScenePreview();
            }
            if (previewAt < 0 || now < previewAt) return;
            previewAt = -1;
            ClearPreview();
            if (targetRenderer == null || mesh == null) { EndScenePreview(); Repaint(); return; }
            var job = settings.Clone();
            if (selected.Count > 0) job.targets.Add(target);
            try { preview = EdgeFadeBaker.Build(job, EdgeFadeApply.MeshOf, MacaronPreviewCoordinator.UnwrapRendererMaterials); }
            catch (Exception e) { preview = new EdgeFadeResult(); preview.warnings.Add(e.Message); }
            if (preview.outputs.Count > 0)
            {
                maskGray = Gray(preview.outputs[0].maskView);
                if (scenePreview && !suspendedByCoordinator) ShowScenePreview(preview.outputs[0].material);
                else if (!scenePreview) EndScenePreview();
            }
            else EndScenePreview();
            Repaint();
        }

        static Texture2D Gray(Texture2D mask)
        {
            if (mask == null) return null;
            int w = mask.width, h = mask.height;
            var src = mask.GetPixelData<byte>(0);
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) { byte v = src[i]; px[i] = new Color32(v, v, v, 255); }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels32(px); t.Apply();
            return t;
        }

        //------------------------------------------------------------------------------------------
        // Scene preview: a hidden copy with the preview material; the original only stops rendering.

        void ShowScenePreview(Material m)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || targetRenderer == null || m == null) { EndScenePreview(); return; }
            if (previewObject == null || hiddenRenderer != targetRenderer)
            {
                EndScenePreview();
                previewObject = EditorUtility.CreateGameObjectWithHideFlags("lilMCR_EdgeFade_Preview", HideFlags.HideAndDontSave);
                // Prefab Mode draws its own scene only.
                if (EditorSceneManager.IsPreviewScene(targetRenderer.gameObject.scene)) SceneManager.MoveGameObjectToScene(previewObject, targetRenderer.gameObject.scene);
                if (targetRenderer is SkinnedMeshRenderer s)
                {
                    var c = previewObject.AddComponent<SkinnedMeshRenderer>();
                    c.sharedMesh = s.sharedMesh; c.bones = s.bones; c.rootBone = s.rootBone;
                    c.localBounds = s.localBounds; c.quality = s.quality; c.updateWhenOffscreen = true;
                    previewRenderer = c;
                }
                else
                {
                    previewObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                    previewRenderer = previewObject.AddComponent<MeshRenderer>();
                }
                previewRenderer.shadowCastingMode = targetRenderer.shadowCastingMode;
                previewRenderer.receiveShadows = targetRenderer.receiveShadows;
                previewRenderer.lightProbeUsage = targetRenderer.lightProbeUsage;
                previewRenderer.reflectionProbeUsage = targetRenderer.reflectionProbeUsage;
                previewRenderer.probeAnchor = targetRenderer.probeAnchor;
                hiddenRenderer = targetRenderer;
                originalForceRenderingOff = hiddenRenderer.forceRenderingOff;
                PauseNdmfPreview(true);
            }
            var mats = MacaronPreviewCoordinator.UnwrapRendererMaterials(targetRenderer);
            if (slot < mats.Length) mats[slot] = m;
            previewRenderer.sharedMaterials = mats;
            hiddenRenderer.forceRenderingOff = true;    // not serialized: the scene is not modified
            SyncScenePreviewImmediate();
            SceneView.RepaintAll();
        }

        void SyncScenePreviewImmediate()
        {
            nextSceneSyncAt = EditorApplication.timeSinceStartup + BackgroundSyncInterval;
            SyncScenePreview();
        }

        void SyncScenePreview()
        {
            if (previewObject == null) return;
            if (hiddenRenderer == null) { EndScenePreview(); return; }

            Transform t = hiddenRenderer.transform;
            Vector3 pos = t.position;
            Quaternion rot = t.rotation;
            Vector3 scale = t.lossyScale;
            bool active = hiddenRenderer.gameObject.activeInHierarchy && hiddenRenderer.enabled;

            Transform pt = previewObject.transform;
            bool posChanged = !hasLastSyncState || pos.x != lastSyncPos.x || pos.y != lastSyncPos.y || pos.z != lastSyncPos.z;
            bool rotChanged = !hasLastSyncState || rot.x != lastSyncRot.x || rot.y != lastSyncRot.y || rot.z != lastSyncRot.z || rot.w != lastSyncRot.w;
            if (posChanged || rotChanged)
            {
                pt.SetPositionAndRotation(pos, rot);
                lastSyncPos = pos;
                lastSyncRot = rot;
            }
            if (!hasLastSyncState || scale.x != lastSyncScale.x || scale.y != lastSyncScale.y || scale.z != lastSyncScale.z)
            {
                pt.localScale = scale;
                lastSyncScale = scale;
            }
            if (!hasLastSyncState || active != lastSyncActive || previewObject.activeSelf != active)
            {
                previewObject.SetActive(active);
                lastSyncActive = active;
            }

            if (hiddenRenderer is SkinnedMeshRenderer s && previewRenderer is SkinnedMeshRenderer c)
            {
                Mesh sm = s.sharedMesh;
                Mesh cm = c.sharedMesh;
                if (sm != null && cm != null)
                {
                    bool resetWeights = !hasLastSyncState;
                    int smCount = sm.blendShapeCount;
                    if (sm != cachedPreviewMesh || smCount != cachedBlendShapeCount)
                    {
                        cachedPreviewMesh = sm;
                        cachedBlendShapeCount = smCount;
                        if (cachedBlendWeights == null || cachedBlendWeights.Length < cachedBlendShapeCount)
                            cachedBlendWeights = new float[cachedBlendShapeCount];
                        resetWeights = true;
                    }
                    int count = sm == cm ? cachedBlendShapeCount : Mathf.Min(cachedBlendShapeCount, cm.blendShapeCount);
                    for (int i = 0; i < count; i++)
                    {
                        float w = s.GetBlendShapeWeight(i);
                        if (resetWeights)
                        {
                            cachedBlendWeights[i] = w;
                            if (c.GetBlendShapeWeight(i) != w) c.SetBlendShapeWeight(i, w);
                        }
                        else if (cachedBlendWeights[i] != w)
                        {
                            cachedBlendWeights[i] = w;
                            c.SetBlendShapeWeight(i, w);
                        }
                    }
                }
                else
                {
                    cachedPreviewMesh = null;
                    cachedBlendShapeCount = 0;
                }
            }
            hasLastSyncState = true;
        }

        Material CurrentUnwrappedSlotMaterial()
        {
            if (targetRenderer == null) return null;
            var mats = targetRenderer.sharedMaterials;
            if (mats == null || slot < 0 || slot >= mats.Length) return null;
            return MacaronCore.UnwrapPreviewMaterial(mats[slot]);
        }

        void SuspendPreview()
        {
            if (previewObject == null && hiddenRenderer == null) return;
            suspendedSlotMaterial = CurrentUnwrappedSlotMaterial();
            suspendedByCoordinator = true;
            EndScenePreview();
        }

        void ResumePreview()
        {
            if (!suspendedByCoordinator) return;
            Material prevMat = suspendedSlotMaterial;
            suspendedByCoordinator = false;
            suspendedSlotMaterial = null;
            if (!scenePreview || targetRenderer == null || mesh == null || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            if (CurrentUnwrappedSlotMaterial() == prevMat &&
                preview != null && preview.outputs.Count > 0 && preview.outputs[0].material != null)
            {
                ShowScenePreview(preview.outputs[0].material);
            }
            else
            {
                LoadTarget(false);
            }
        }

        // NDMF draws its own copy of a renderer that any NDMF preview (Sheer Hair, Skin Press, Color Changer ...) touches
        // and hides everything else drawn in its place, so this preview would not show. Exclude only this avatar via
        // MacaronPreviewCoordinator (refcounted) instead of toggling NDMF's global EnablePreviewsUI switch.
        void PauseNdmfPreview(bool pause)
        {
            if (pause)
            {
                if (targetRenderer == null) return;
                if (!MacaronPreviewCoordinator.AcquireNdmfAvatarExclusion(this, targetRenderer.gameObject, out string exclError)
                    && !string.IsNullOrEmpty(exclError))
                {
                    Debug.LogWarning("[lilMCR Edge Fade] " + exclError);
                }
            }
            else
            {
                MacaronPreviewCoordinator.ReleaseNdmfAvatarExclusion(this);
            }
        }

        void EndScenePreview()
        {
            PauseNdmfPreview(false);
            if (hiddenRenderer != null) hiddenRenderer.forceRenderingOff = originalForceRenderingOff;
            hiddenRenderer = null;
            if (previewObject != null) DestroyImmediate(previewObject);
            previewObject = null; previewRenderer = null;
            cachedPreviewMesh = null;
            cachedBlendShapeCount = 0;
            hasLastSyncState = false;
            nextSceneSyncAt = 0;
            SceneView.RepaintAll();
        }

        //------------------------------------------------------------------------------------------
        // GUI

        void OnGUI()
        {
            ML.LanguagePopup();
            EditorGUILayout.HelpBox(EFText.T("讓眉毛、眼線、眼睛等薄片網格的邊緣柔和地變透明，不需要自己畫遮罩。選擇網格與材質槽，在右邊點選要處理的 UV 島，確認 Scene 中的預覽後按「套用」：會產生半透明材質與遮罩貼圖並替換到網格上（不會在角色上新增物件）。"), MessageType.None);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                var r = (Renderer)EditorGUILayout.ObjectField(EFText.T("網格"), targetRenderer, typeof(Renderer), true);
                if (EditorGUI.EndChangeCheck() && (r == null || !EditorUtility.IsPersistent(r)))
                {
                    targetRenderer = r; slot = 0; savedTriangles = Array.Empty<int>(); savedEdge = Array.Empty<int>(); savedTriangleCount = 0;
                    lastApply = null; meshSyncWarning = null;
                    LoadTarget(true);
                }
                if (targetRenderer != null)
                {
                    var mats = MacaronPreviewCoordinator.UnwrapRendererMaterials(targetRenderer);
                    var names = new string[mats.Length];
                    for (int i = 0; i < mats.Length; i++) names[i] = i + ": " + (mats[i] != null ? mats[i].name : "None");
                    int s = EditorGUILayout.Popup(slot, names, GUILayout.Width(220));
                    if (s != slot) { slot = s; savedTriangles = Array.Empty<int>(); savedEdge = Array.Empty<int>(); savedTriangleCount = 0; lastApply = null; meshSyncWarning = null; LoadTarget(true); }
                }
            }
            if (targetRenderer == null || mesh == null || tris == null)
            {
                EditorGUILayout.HelpBox(EFText.T("請指定要處理的網格（Skinned Mesh Renderer 或 Mesh Renderer）。"), MessageType.Info);
                return;
            }
            if (!string.IsNullOrEmpty(meshSyncWarning))
                EditorGUILayout.HelpBox(meshSyncWarning, MessageType.Warning);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(376)))
                {
                    scroll = EditorGUILayout.BeginScrollView(scroll);
                    EditorGUI.BeginChangeCheck();
                    EditorGUIUtility.labelWidth = 170f;
                    DrawSettings();
                    EditorGUIUtility.labelWidth = 0f;
                    if (EditorGUI.EndChangeCheck()) { nextSceneSyncAt = 0; RequestPreview(); }
                    DrawResult();
                    EditorGUILayout.EndScrollView();
                    DrawApply();
                }
                using (new EditorGUILayout.VerticalScope())
                    DrawUv();
            }
        }

        static float Slider(string label, string tip, float v, float min, float max)
        {
            return EditorGUILayout.Slider(new GUIContent(label, tip), v, min, max);
        }

        void DrawSettings()
        {
            var c = settings;
            EditorGUILayout.LabelField(EFText.T("預設"), EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(EFText.T("自然"))) Preset(0.12f, 0.6f);
                if (GUILayout.Button(EFText.T("柔和"))) Preset(0.25f, 0.8f);
                if (GUILayout.Button(EFText.T("銳利"))) Preset(0.07f, 0.6f);
            }

            GUILayout.Space(4);
            EditorGUILayout.LabelField(EFText.T("顏色判斷（橘色的 UV 島）"), EditorStyles.miniBoldLabel);
            c.autoKey = EditorGUILayout.Toggle(new GUIContent(EFText.T("自動判斷底色"), EFText.T("用 UV 島外圈的顏色當作底色（通常是白色）。")), c.autoKey);
            if (!c.autoKey) c.keyColor = EditorGUILayout.ColorField(EFText.T("底色"), c.keyColor);
            c.tolerance = Slider(EFText.T("容許度"), EFText.T("和底色的差距在這個值以下的顏色完全透明。"), c.tolerance, 0f, 0.3f);
            c.transition = Slider(EFText.T("過渡寬度"), EFText.T("越大，從透明到不透明的過渡越柔和。"), c.transition, 0.005f, 0.3f);
            c.connectedOnly = EditorGUILayout.Toggle(new GUIContent(EFText.T("只處理與外圈相連的底色"), EFText.T("被圖案包住的小塊同色部分（高光等）保持不透明。")), c.connectedOnly);
            c.unmix = Slider(EFText.T("去除底色殘邊"), EFText.T("0 = 保留原色；1 = 完全扣除混入邊緣的底色。"), c.unmix, 0f, 1f);

            GUILayout.Space(4);
            EditorGUILayout.LabelField(EFText.T("外圈漸層（所有 UV 島）"), EditorStyles.miniBoldLabel);
            c.widthMode = (EdgeFadeSettings.WidthMode)EditorGUILayout.Popup(new GUIContent(EFText.T("寬度單位")), (int)c.widthMode, new[] { new GUIContent(EFText.T("相對（形狀大小的比例）")), new GUIContent(EFText.T("固定（公釐）")) });
            if (c.widthMode == EdgeFadeSettings.WidthMode.Relative) c.width = Slider(EFText.T("漸層寬度"), EFText.T("從輪廓到中心的距離中，有多少比例用來淡出。"), c.width, 0.01f, 1f);
            else c.widthMm = Slider(EFText.T("漸層寬度 (mm)"), null, c.widthMm, 0.1f, 20f);
            c.edgeOffset = Slider(EFText.T("邊緣偏移"), EFText.T("正值 = 從更內側開始淡出；負值 = 邊緣保留更多顏色。"), c.edgeOffset, -0.5f, 0.5f);
            c.curve = (EdgeFadeSettings.Curve)EditorGUILayout.Popup(new GUIContent(EFText.T("曲線")), (int)c.curve, new[] { new GUIContent("Smoothstep"), new GUIContent(EFText.T("線性")) });
            c.gamma = Slider(EFText.T("曲線強度 (gamma)"), EFText.T("大於 1 = 邊緣更快變透明；小於 1 = 邊緣保留更多。"), c.gamma, 0.2f, 4f);
            c.alphaMin = Slider(EFText.T("最低不透明度"), null, c.alphaMin, 0f, 1f);
            c.alphaMax = Slider(EFText.T("最高不透明度"), null, c.alphaMax, 0f, 1f);
            c.selectionBorder = EditorGUILayout.Toggle(new GUIContent(EFText.T("選取範圍的邊界也淡出"), EFText.T("網格邊緣判斷的 UV 島：只選了網格片的一部分時，選取範圍與未選取部分的交界也當作邊緣。")), c.selectionBorder);

            GUILayout.Space(4);
            EditorGUILayout.LabelField(EFText.T("輸出"), EditorStyles.miniBoldLabel);
            c.renderMode = (EdgeFadeSettings.RenderMode)EditorGUILayout.Popup(new GUIContent(EFText.T("描繪模式"), EFText.T("半透明：漸層最平滑（建議）。Alpha to Coverage：保留深度寫入，排序問題最少，但沒有 MSAA 時等於裁切。保持：只替換貼圖。")),
                (int)c.renderMode, new[] { new GUIContent(EFText.T("半透明（建議）")), new GUIContent("Alpha to Coverage"), new GUIContent(EFText.T("保持原本模式")) });
            c.maskMode = (EdgeFadeSettings.MaskMode)EditorGUILayout.Popup(new GUIContent(EFText.T("透明度的套用方式"), EFText.T("自動：原本不透明的材質用「取代」（貼圖原本的透明度沒有被用過，可能是任意值），原本就半透明的用「相乘」。")),
                (int)c.maskMode, new[] { new GUIContent(EFText.T("自動（建議）")), new GUIContent(EFText.T("相乘")), new GUIContent(EFText.T("取代")) });
            if (c.renderMode == EdgeFadeSettings.RenderMode.Transparent)
            {
                c.renderQueue = EditorGUILayout.IntSlider(new GUIContent(EFText.T("Render Queue"), EFText.T("2501 以上不會被畫進深度貼圖，世界 AO 不會在薄片邊緣產生光暈。建議：眉毛 2501、眼線 2502、睫毛 2503。材質還包含皮膚時會自動改用 2460，讓皮膚保有 SSAO 和接觸影。")), c.renderQueue, 2501, 3100);
                c.cutoff = Slider("Cutoff", EFText.T("透明度低於這個值的像素不畫。太大會切掉淡出的部分，建議 0.001。"), c.cutoff, 0f, 0.5f);
                c.cullMode = (EdgeFadeSettings.FadeCull)EditorGUILayout.Popup(
                    new GUIContent(EFText.T("背面剔除"), EFText.T("雙層封閉的眼睛／虹膜若保留 Cull Off，半透明前景會與背面互搶深度而產生鋸齒破面。建議剔除背面；單層雙面薄片需從背面觀看時再選「保持原本設定」。")),
                    (int)c.cullMode,
                    new[] { new GUIContent(EFText.T("剔除背面（建議）")), new GUIContent(EFText.T("保持原本設定")) });
            }
            int[] sizes = { 512, 1024, 2048, 4096 };
            int cur = Array.IndexOf(sizes, c.maskResolution); if (cur < 0) cur = 1;
            c.maskResolution = sizes[EditorGUILayout.Popup(EFText.T("遮罩解析度"), cur, new[] { "512", "1024", "2048", "4096" })];
        }

        void Preset(float width, float gamma)
        {
            settings.widthMode = EdgeFadeSettings.WidthMode.Relative;
            settings.width = width; settings.curve = EdgeFadeSettings.Curve.Smoothstep; settings.gamma = gamma; settings.edgeOffset = 0f;
            settings.alphaMin = 0f; settings.alphaMax = 1f;
            GUI.changed = true;
        }

        void DrawResult()
        {
            if (preview == null) return;
            foreach (var w in preview.warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            if (preview.outputs.Count > 0 && !string.IsNullOrEmpty(preview.outputs[0].info))
                EditorGUILayout.LabelField(preview.outputs[0].info, EditorStyles.wordWrappedMiniLabel);
        }

        void DrawApply()
        {
            GUILayout.Space(4);
            bool newScene = EditorGUILayout.ToggleLeft(EFText.T("在 Scene 中預覽"), scenePreview);
            if (newScene != scenePreview) { scenePreview = newScene; if (!scenePreview) { suspendedByCoordinator = false; suspendedSlotMaterial = null; EndScenePreview(); } else RequestPreview(); }
            if (scenePreview) EditorGUILayout.LabelField(EFText.T("Scene 預覽期間會暫停 NDMF 預覽，關閉預覽或視窗後自動恢復。"), EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(selected.Count == 0))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(applied ? EFText.T("重新套用") : EFText.T("套用"), GUILayout.Height(30)))
                {
                    EndScenePreview();
                    var messages = new List<string>();
                    bool ok = false;
                    try { ok = EdgeFadeApply.Apply(settings, target, messages); }
                    catch (Exception e) { Debug.LogException(e); messages.Add(e.Message); }
                    lastApply = string.Join("\n", messages);
                    lastApplyOk = ok;
                    meshSyncWarning = null;
                    LoadTarget(false);
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(!applied))
                if (GUILayout.Button(EFText.T("還原原本的材質")))
                {
                    EndScenePreview();
                    lastApplyOk = EdgeFadeApply.Restore(targetRenderer, slot);
                    lastApply = lastApplyOk ? EFText.T("已還原。產生的檔案沒有刪除。") : EFText.T("找不到原本的材質。");
                    meshSyncWarning = null;
                    LoadTarget(false);
                    GUIUtility.ExitGUI();
                }
            if (!string.IsNullOrEmpty(lastApply)) EditorGUILayout.HelpBox(lastApply, lastApplyOk ? MessageType.Info : MessageType.Warning);
            EditorGUILayout.LabelField(EFText.F("儲存位置：{0}", EdgeFadeApply.FolderFor(targetRenderer)), EditorStyles.wordWrappedMiniLabel);
        }

        void DrawUv()
        {
            EditorGUILayout.HelpBox(EFText.T("左鍵：加入／移除 UV 島。右鍵：切換判斷方式（橘色 = 顏色判斷：接近底色且在外圈的部分變透明；藍色 = 只從網格邊緣淡出）。滾輪縮放、中鍵拖曳移動。"), MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(EFText.T("新加入的 UV 島"), GUILayout.Width(110));
                settings.source = (EdgeFadeSettings.Source)GUILayout.Toolbar((int)settings.source, new[] { EFText.T("顏色判斷"), EFText.T("網格邊緣") });
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(EFText.T("清除"))) { selected.Clear(); edgeSelected.Clear(); Commit(); }
                if (GUILayout.Button(EFText.T("全部改為顏色判斷"))) { edgeSelected.Clear(); Commit(); }
                if (GUILayout.Button(EFText.T("全部改為網格邊緣"))) { edgeSelected.UnionWith(selected); Commit(); }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(EFText.T("重設檢視"))) { zoom = 1f; pan = Vector2.zero; }
                showWire = GUILayout.Toggle(showWire, EFText.T("網格線"), "Button", MacaronGUI.FitWidth(EFText.T("網格線"), GUI.skin.button, 60f));
                view = GUILayout.Toolbar(view, new[] { EFText.T("貼圖"), EFText.T("結果遮罩") });
            }
            EditorGUILayout.LabelField(EFText.F("已選 {0} 個三角面（網格邊緣 {1}）", selected.Count, edgeSelected.Count), EditorStyles.miniLabel);

            Rect area = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float size = Mathf.Min(area.width, area.height) * zoom;
            var canvas = new Rect(area.x + (area.width - size) * 0.5f + pan.x, area.y + (area.height - size) * 0.5f + pan.y, size, size);
            var e = Event.current;
            if (area.Contains(e.mousePosition))
            {
                if (e.type == EventType.ScrollWheel) { float z = Mathf.Clamp(zoom * (e.delta.y > 0 ? 0.9f : 1.1f), 0.5f, 16f); pan *= z / zoom; zoom = z; e.Use(); }
                if (e.type == EventType.MouseDrag && e.button == 2) { pan += e.delta; e.Use(); }
                if (e.type == EventType.MouseMove) { int h = IslandAt(canvas, e.mousePosition); if (h != hoverIsland) { hoverIsland = h; Repaint(); } }
                if (e.type == EventType.MouseDown && (e.button == 0 || e.button == 1))
                {
                    int isl = IslandAt(canvas, e.mousePosition);
                    if (isl >= 0)
                    {
                        bool on = false, edge = false;
                        for (int i = 0; i < island.Length; i++) if (island[i] == isl && selected.Contains(i)) { on = true; edge = edgeSelected.Contains(i); break; }
                        if (e.button == 0)
                        {
                            bool asEdge = settings.source == EdgeFadeSettings.Source.MeshEdge;
                            for (int i = 0; i < island.Length; i++)
                            {
                                if (island[i] != isl) continue;
                                if (on) { selected.Remove(i); edgeSelected.Remove(i); }
                                else { selected.Add(i); if (asEdge) edgeSelected.Add(i); }
                            }
                            Commit();
                        }
                        else if (on)
                        {
                            for (int i = 0; i < island.Length; i++)
                            {
                                if (island[i] != isl || !selected.Contains(i)) continue;
                                if (edge) edgeSelected.Remove(i); else edgeSelected.Add(i);
                            }
                            Commit();
                        }
                    }
                    e.Use();
                }
                if (e.type == EventType.ContextClick) e.Use();
            }
            if (e.type != EventType.Repaint) return;
            // GL draws ignore GUI clipping: everything is cut to the canvas by hand, the way the other lilMCR UV windows do.
            GUI.BeginGroup(area);
            try
            {
                var local = new Rect(canvas.x - area.x, canvas.y - area.y, canvas.width, canvas.height);
                EditorGUI.DrawRect(new Rect(0, 0, area.width, area.height), new Color(0.25f, 0.25f, 0.25f));
                if (view == 1 && maskGray != null) GUI.DrawTexture(local, maskGray, ScaleMode.StretchToFill, false);
                else if (tex != null) GUI.DrawTexture(local, tex, ScaleMode.StretchToFill, false);
                DrawTriangles(local, area.width, area.height);
            }
            finally { GUI.EndGroup(); }
        }

        void Commit()
        {
            meshSyncWarning = null;
            SyncTarget();
            RequestPreview();
            Repaint();
        }

        internal static int[] Islands(int[] tris, int vertexCount)
        {
            int n = tris.Length / 3;
            var parent = new int[vertexCount];
            for (int i = 0; i < vertexCount; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            for (int i = 0; i < n; i++)
            {
                int a = Find(tris[i * 3]), b = Find(tris[i * 3 + 1]), c = Find(tris[i * 3 + 2]);
                if (a != b) parent[a] = b;
                b = Find(b); c = Find(c);
                if (b != c) parent[b] = c;
            }
            var id = new int[n];
            for (int i = 0; i < n; i++) id[i] = Find(tris[i * 3]);
            return id;
        }

        static Vector2 ToCanvas(Rect canvas, Vector2 p) { return new Vector2(canvas.x + p.x * canvas.width, canvas.y + (1f - p.y) * canvas.height); }

        void ReadCorners()
        {
            if (cornersUv == uv && cornersTris == tris && cornersSt.Equals(st)) return;
            cornersUv = uv; cornersTris = tris; cornersSt = st;
            corners = new Vector2[tris.Length / 3 * 3];
            for (int i = 0; i < corners.Length; i += 3)
                EdgeFadeBaker.TriangleUv(uv, tris, i / 3, st, out corners[i], out corners[i + 1], out corners[i + 2]);
        }

        void TriangleOnCanvas(Rect canvas, int i, out Vector2 a, out Vector2 b, out Vector2 c)
        {
            a = ToCanvas(canvas, corners[i * 3]); b = ToCanvas(canvas, corners[i * 3 + 1]); c = ToCanvas(canvas, corners[i * 3 + 2]);
        }

        // False: p is so far beside the triangle's range on this axis that no tile of it can be hit.
        static bool Near(float p, float a, float b, float c, float margin, bool inTexture)
        {
            float lo = (a < b ? a < c ? a : c : b < c ? b : c) - margin, hi = (a > b ? a > c ? a : c : b > c ? b : c) + margin;
            return !(p < lo || p > hi) || inTexture && (lo <= 0f || hi >= 1f);
        }

        int IslandAt(Rect canvas, Vector2 mouse)
        {
            bool inTexture = canvas.Contains(mouse);
            ReadCorners();
            float u = (mouse.x - canvas.x) / canvas.width, v = 1f - (mouse.y - canvas.y) / canvas.height, margin = 2f / canvas.width;
            for (int i = 0; i < tris.Length / 3; i++)
            {
                int k = i * 3;
                if (!Near(u, corners[k].x, corners[k + 1].x, corners[k + 2].x, margin, inTexture)
                    || !Near(v, corners[k].y, corners[k + 1].y, corners[k + 2].y, margin, inTexture)) continue;
                TriangleOnCanvas(canvas, i, out Vector2 a, out Vector2 b, out Vector2 c);
                if (InTri(mouse, a, b, c)) return island[i];
                if (!inTexture) continue;
                // The part of a triangle past the tile border is baked at the opposite side of the texture.
                RectInt tiles = Tiles(canvas, a, b, c);
                for (int y = tiles.yMin; y <= tiles.yMax; y++)
                    for (int x = tiles.xMin; x <= tiles.xMax; x++)
                        if ((x != 0 || y != 0) && InTri(mouse + new Vector2(x * canvas.width, y * canvas.height), a, b, c)) return island[i];
            }
            return -1;
        }

        // First and last tile (counted from the texture, inclusive) that a triangle on the canvas reaches.
        static RectInt Tiles(Rect canvas, Vector2 a, Vector2 b, Vector2 c)
        {
            Vector2 lo = Vector2.Min(a, Vector2.Min(b, c)) - canvas.position, hi = Vector2.Max(a, Vector2.Max(b, c)) - canvas.position;
            const float e = 1e-4f;      // a card that ends exactly on the border stays in its tile
            int x0 = Mathf.FloorToInt(lo.x / canvas.width + e), x1 = Mathf.CeilToInt(hi.x / canvas.width - e) - 1;
            int y0 = Mathf.FloorToInt(lo.y / canvas.height + e), y1 = Mathf.CeilToInt(hi.y / canvas.height - e) - 1;
            return new RectInt(x0, y0, x1 - x0, y1 - y0);
        }

        static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
            float d2 = (c.x - b.x) * (p.y - b.y) - (c.y - b.y) * (p.x - b.x);
            float d3 = (a.x - c.x) * (p.y - c.y) - (a.y - c.y) * (p.x - c.x);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return neg != pos;      // neither: the triangle has no area in UV space and cannot be clicked
        }

        void DrawTriangles(Rect canvas, float w, float h)
        {
            if (lineMat == null)
            {
                lineMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                lineMat.SetInt("_Cull", 0);
                lineMat.SetInt("_ZWrite", 0);
                lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            ReadCorners();
            lineMat.SetPass(0);
            GL.PushMatrix();
            GL.Begin(GL.TRIANGLES);
            // Same colors as Mask Generator / Sheer Hair / Mesh Editor: orange = selected, white = under the cursor;
            // the light blue of their secondary state marks islands shaped by the mesh edge.
            for (int i = 0; i < tris.Length / 3; i++)
            {
                bool on = selected.Contains(i), hover = island[i] == hoverIsland;
                if (!on && !hover) continue;
                float alpha = hover ? 0.6f : 0.45f;
                GL.Color(!on ? new Color(1f, 1f, 1f, 0.3f) : edgeSelected.Contains(i) ? new Color(0.4f, 0.8f, 1f, alpha) : new Color(1f, 0.55f, 0f, alpha));
                TriangleOnCanvas(canvas, i, out Vector2 a, out Vector2 b, out Vector2 c);
                EmitTriangle(a, b, c, w, h);
                // Also mark the pixels at the opposite side that this triangle changes.
                RectInt tiles = Tiles(canvas, a, b, c);
                for (int y = Mathf.Max(tiles.yMin, -1); y <= Mathf.Min(tiles.yMax, 1); y++)
                    for (int x = Mathf.Max(tiles.xMin, -1); x <= Mathf.Min(tiles.xMax, 1); x++)
                    {
                        if (x == 0 && y == 0) continue;
                        var shift = new Vector2(-x * canvas.width, -y * canvas.height);
                        EmitTriangle(a + shift, b + shift, c + shift, w, h);
                    }
            }
            GL.End();
            if (showWire)
            {
                ClipWire(canvas, w, h);
                GL.Begin(GL.LINES);
                GL.Color(new Color(1f, 0.15f, 0.15f, 0.85f));
                foreach (Vector2 p in wire) GL.Vertex3(p.x, p.y, 0);
                GL.End();
            }
            GL.PopMatrix();
        }

        void EmitTriangle(Vector2 a, Vector2 b, Vector2 c, float w, float h)
            => MacaronUv.EmitClippedTriangle(a, b, c, w, h, clipA, clipB);

        void ClipWire(Rect canvas, float w, float h)
        {
            if (wireCorners == corners && wireCanvas.Equals(canvas) && wireWidth == w && wireHeight == h) return;
            wireCorners = corners; wireCanvas = canvas; wireWidth = w; wireHeight = h;
            wire.Clear();
            for (int i = 0; i < tris.Length / 3; i++)
            {
                TriangleOnCanvas(canvas, i, out Vector2 a, out Vector2 b, out Vector2 c);
                AddLine(a, b, w, h); AddLine(b, c, w, h); AddLine(c, a, w, h);
            }
        }

        void AddLine(Vector2 a, Vector2 b, float w, float h)
        {
            if (!MacaronUv.ClipLineRect(ref a, ref b, w, h, reconstructEndpoints: true)) return;
            wire.Add(a); wire.Add(b);
        }
    }
}
