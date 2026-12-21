using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static liltoon_MCR.NeckSeam.NeckText;

namespace liltoon_MCR.NeckSeam
{
    public sealed class MacaronNeckWindow : EditorWindow
    {
        [SerializeField] GameObject avatar;
        [SerializeField] SkinnedMeshRenderer source, target;
        [SerializeField] int sourceSlot, targetSlot;
        [SerializeField] Transform anchor;
        [SerializeField] Vector3 offset;
        [SerializeField] float radiusCm = 12, width = 1;
        [SerializeField] int size = 2048, page, partPage, direction;
        [SerializeField] bool shadow, advanced, color = true, normal = true, material = true, weights = true, showDots = true;
        Vector2 scroll;
        NeckPlan plan;
        readonly List<UnityEngine.Object> liveObjects = new List<UnityEngine.Object>();
        Dictionary<SkinnedMeshRenderer, (Material[] materials, Mesh mesh, Transform[] bones)> liveState;
        Material previewSource, previewTarget;
        Mesh previewSourceMesh, previewTargetMesh;
        string error, savedFolder;
        bool moveCenter, showAfter = true;
        double refreshAt = -1;

        [MenuItem(MacaronCore.MenuRoot + "Neck Seam 首のつなぎ目", false, 46)]
        static void Open()
        {
            var w = GetWindow<MacaronNeckWindow>();
            var go = Selection.activeGameObject;
            if (IsSceneObject(go)) OpenFor(MacaronCore.FindAvatarRoot(go.transform).gameObject);
            else { w.Show(); w.Focus(); }
        }

        public static void OpenFor(GameObject go)
        {
            var w = GetWindow<MacaronNeckWindow>();
            if (w.avatar != go) w.SetAvatar(go);
            w.Show();
            w.Focus();
        }

        sealed class CachedAnchorOffset
        {
            public SkinnedMeshRenderer OrigRenderer, ProxyRenderer;
            public Mesh OrigMesh, ProxyMesh;
            public Transform OrigAnchor, MappedAnchor;
            public float Radius;
            public Vector3 BoneOffset;
        }

        sealed class CachedDots
        {
            public Renderer Renderer;
            public Mesh Mesh;
            public Vector3 Position;
            public Quaternion Rotation;
            public int PoseSig;
            public Vector3[] Points;
        }

        readonly Dictionary<SkinnedMeshRenderer, CachedAnchorOffset> anchorOffsetCache = new Dictionary<SkinnedMeshRenderer, CachedAnchorOffset>();
        readonly List<Vector3[]> drawDots = new List<Vector3[]>();
        readonly Dictionary<NeckPart, CachedDots> dotCache = new Dictionary<NeckPart, CachedDots>();

        void OnEnable()
        {
            minSize = new Vector2(440, 540);
            titleContent = new GUIContent("lilMCR · " + Title);
            SceneView.duringSceneGui += DrawScene;
            UndoHook(true);
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += ClearPlan;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            NeckLive.Dropped += OnDropped;
        }

        void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) { ClearPlan(); Repaint(); }
        }

        // Another tool changed a previewed renderer: the preview was built from the old materials, so start over.
        void OnDropped()
        {
            ResetPreview();
            ShowNotification(new GUIContent(Pick("材質已被其他工具變更，預覽已關閉。", "Another tool changed the materials. The preview was closed.",
                "他のツールでマテリアルが変更されたため、プレビューを閉じました。", "다른 도구가 머티리얼을 변경하여 미리보기를 닫았습니다.")));
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= DrawScene;
            UndoHook(false);
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= ClearPlan;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            NeckLive.Dropped -= OnDropped;
            ClearPlan();
            SceneView.RepaintAll();
        }

        static bool IsSceneObject(GameObject go) => go && go.scene.IsValid() && !EditorUtility.IsPersistent(go);
        bool Owned(Component c) => avatar && c && c.transform.IsChildOf(avatar.transform);
        Vector3 Center
        {
            get
            {
                ResolveEffectiveAnchor(out var effectiveAnchor, out var deformBoneOffset);
                return effectiveAnchor ? effectiveAnchor.TransformPoint(offset + deformBoneOffset) : Vector3.zero;
            }
        }
        NeckDirection Direction => (NeckDirection)Mathf.Clamp(direction, 0, 2);

        void ResolveEffectiveAnchor(out Transform effectiveAnchor, out Vector3 deformBoneOffset)
        {
            effectiveAnchor = anchor;
            deformBoneOffset = Vector3.zero;
            if (!anchor) return;

            bool hasMapped = false;
            Transform fallbackMapped = anchor;
            SkinnedMeshRenderer first = target ? target : source;
            SkinnedMeshRenderer second = source && source != first ? source : null;

            if (TryResolveAnchorOnRenderer(first, anchor, out var mappedA, out var deltaA, out bool hasDeformA))
            {
                if (hasDeformA) { effectiveAnchor = mappedA; deformBoneOffset = deltaA; return; }
                fallbackMapped = mappedA;
                hasMapped = true;
            }
            if (second && TryResolveAnchorOnRenderer(second, anchor, out var mappedB, out var deltaB, out bool hasDeformB))
            {
                if (hasDeformB) { effectiveAnchor = mappedB; deformBoneOffset = deltaB; return; }
                if (!hasMapped) fallbackMapped = mappedB;
            }
            effectiveAnchor = fallbackMapped;
        }

        bool TryResolveAnchorOnRenderer(SkinnedMeshRenderer origSmr, Transform origAnchor,
            out Transform mappedAnchor, out Vector3 deformBoneOffset, out bool hasDeform)
        {
            mappedAnchor = origAnchor;
            deformBoneOffset = Vector3.zero;
            hasDeform = false;
            if (!origSmr || !origAnchor) return false;

            var origMesh = NeckLive.OriginalMesh(origSmr);
            if (!origMesh) return false;
            if (!MacaronCore.TryResolvePreviewGeometry(origSmr, origMesh, out var targetR, out var targetMesh, allowAppendedVertices: true))
                return false;
            if (targetR == origSmr || !(targetR is SkinnedMeshRenderer proxySmr) || !targetMesh)
                return false;

            var origBones = origSmr.bones;
            int boneIdx = origBones != null ? Array.IndexOf(origBones, origAnchor) : -1;
            var proxyBones = proxySmr.bones;
            if (boneIdx >= 0 && proxyBones != null && boneIdx < proxyBones.Length && proxyBones[boneIdx])
                mappedAnchor = proxyBones[boneIdx];

            if (targetMesh == origMesh)
                return mappedAnchor != origAnchor;

            if (anchorOffsetCache.TryGetValue(origSmr, out var cache)
                && cache.OrigRenderer == origSmr && cache.ProxyRenderer == proxySmr
                && cache.OrigMesh == origMesh && cache.ProxyMesh == targetMesh
                && cache.OrigAnchor == origAnchor && cache.MappedAnchor == mappedAnchor
                && Mathf.Approximately(cache.Radius, radiusCm))
            {
                deformBoneOffset = cache.BoneOffset;
                hasDeform = deformBoneOffset.sqrMagnitude > 1e-10f;
                return hasDeform || mappedAnchor != origAnchor;
            }

            bool ok = TryComputeBoneLocalDeformOffset(origSmr, origMesh, proxySmr, targetMesh, origAnchor, mappedAnchor, boneIdx, radiusCm * .01f, out var computed);
            Vector3 storedOffset = ok ? computed : Vector3.zero;
            anchorOffsetCache[origSmr] = new CachedAnchorOffset
            {
                OrigRenderer = origSmr,
                ProxyRenderer = proxySmr,
                OrigMesh = origMesh,
                ProxyMesh = targetMesh,
                OrigAnchor = origAnchor,
                MappedAnchor = mappedAnchor,
                Radius = radiusCm,
                BoneOffset = storedOffset
            };
            deformBoneOffset = storedOffset;
            hasDeform = storedOffset.sqrMagnitude > 1e-10f;
            return hasDeform || mappedAnchor != origAnchor;
        }

        static bool TryComputeBoneLocalDeformOffset(SkinnedMeshRenderer origSmr, Mesh origMesh, SkinnedMeshRenderer proxySmr,
            Mesh proxyMesh, Transform origAnchor, Transform mappedAnchor, int boneIdx, float searchRadius, out Vector3 boneOffset)
        {
            boneOffset = Vector3.zero;
            int origVertCount = origMesh.vertexCount;
            if (origVertCount <= 0 || proxyMesh.vertexCount < origVertCount) return false;

            if (origMesh.isReadable && proxyMesh.isReadable && boneIdx >= 0)
            {
                var origBinds = origMesh.bindposes;
                var proxyBinds = proxyMesh.bindposes;
                if (boneIdx < origBinds.Length && boneIdx < proxyBinds.Length && MatricesClose(origBinds[boneIdx], proxyBinds[boneIdx]))
                {
                    var per = origMesh.GetBonesPerVertex();
                    var all = origMesh.GetAllBoneWeights();
                    if (per.Length == origVertCount)
                    {
                        var strong = new List<(int vertex, float weight)>();
                        var weak = new List<(int vertex, float weight)>();
                        int cursor = 0;
                        for (int v = 0; v < origVertCount; v++)
                        {
                            int n = per[v];
                            for (int j = 0; j < n; j++, cursor++)
                            {
                                var bw = all[cursor];
                                if (bw.boneIndex != boneIdx || bw.weight <= 0.01f) continue;
                                if (bw.weight >= 0.5f) strong.Add((v, bw.weight));
                                else if (strong.Count == 0) weak.Add((v, bw.weight));
                            }
                        }
                        var chosen = strong.Count > 0 ? strong : weak;
                        if (chosen.Count == 0) return false;

                        var origVerts = origMesh.vertices;
                        var proxyVerts = proxyMesh.vertices;
                        if (origVerts.Length == origVertCount && proxyVerts.Length >= origVertCount)
                        {
                            var origBind = origBinds[boneIdx];
                            int step = Math.Max(1, chosen.Count / 64);
                            Vector3 sum = Vector3.zero;
                            float wSum = 0f;
                            for (int i = 0; i < chosen.Count; i += step)
                            {
                                int v = chosen[i].vertex;
                                float w = chosen[i].weight;
                                sum += origBind.MultiplyVector(proxyVerts[v] - origVerts[v]) * w;
                                wSum += w;
                            }
                            if (wSum > 1e-6f)
                            {
                                boneOffset = sum / wSum;
                                return true;
                            }
                        }
                        return false;
                    }
                }
            }

            // Fallback for unreadable meshes or unweighted anchor transforms: sample nearest vertices via BakeMesh.
            var origBaked = new Mesh();
            var proxyBaked = new Mesh();
            try
            {
                origSmr.BakeMesh(origBaked, false);
                proxySmr.BakeMesh(proxyBaked, false);
                var p0 = origBaked.vertices;
                var p1 = proxyBaked.vertices;
                if (p0.Length == 0 || p1.Length < p0.Length) return false;
                var m0 = Matrix4x4.TRS(origSmr.transform.position, origSmr.transform.rotation, Vector3.one);
                var m1 = Matrix4x4.TRS(proxySmr.transform.position, proxySmr.transform.rotation, Vector3.one);
                Vector3 anchorPos = origAnchor.position;
                float r2 = Mathf.Max(searchRadius * 1.5f, 0.08f);
                r2 *= r2;
                var near = new List<int>();
                for (int v = 0; v < p0.Length; v++)
                {
                    if ((m0.MultiplyPoint3x4(p0[v]) - anchorPos).sqrMagnitude <= r2) near.Add(v);
                }
                if (near.Count == 0) return false;
                int step = Math.Max(1, near.Count / 64);
                Vector3 worldSum = Vector3.zero;
                int count = 0;
                for (int i = 0; i < near.Count; i += step)
                {
                    int v = near[i];
                    worldSum += m1.MultiplyPoint3x4(p1[v]) - m0.MultiplyPoint3x4(p0[v]);
                    count++;
                }
                if (count > 0)
                {
                    boneOffset = mappedAnchor.InverseTransformVector(worldSum / count);
                    return true;
                }
                return false;
            }
            finally
            {
                DestroyImmediate(origBaked);
                DestroyImmediate(proxyBaked);
            }
        }

        static bool MatricesClose(Matrix4x4 a, Matrix4x4 b)
        {
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    if (Mathf.Abs(a[r, c] - b[r, c]) > 1e-4f) return false;
            return true;
        }

        static int PoseSignature(SkinnedMeshRenderer smr)
        {
            unchecked
            {
                int h = smr.transform.lossyScale.GetHashCode();
                var bones = smr.bones;
                if (bones != null)
                {
                    for (int i = 0; i < bones.Length; i++)
                    {
                        var bone = bones[i];
                        if (!bone) continue;
                        h = h * 31 + bone.position.GetHashCode();
                        h = h * 31 + bone.rotation.GetHashCode();
                    }
                }
                var mesh = smr.sharedMesh;
                int count = mesh ? mesh.blendShapeCount : 0;
                for (int i = 0; i < count; i++) h = h * 31 + smr.GetBlendShapeWeight(i).GetHashCode();
                return h;
            }
        }

        Vector3[] ResolveDisplayDots(NeckPart part)
        {
            if (part == null || part.Dots == null) return null;
            var field = part.Field;
            if (field == null || !part.Renderer || !field.Mesh) return part.Dots;

            if (!MacaronCore.TryResolvePreviewGeometry(part.Renderer, field.Mesh, out var targetR, out var targetMesh, allowAppendedVertices: true))
                return part.Dots;
            if (targetR == field.DisplayRenderer && targetMesh == field.DisplayMesh)
                return part.Dots;
            if (!(targetR is SkinnedMeshRenderer targetSmr) || !targetMesh || part.DotVertices == null || part.DotVertices.Length == 0)
                return part.Dots;

            Vector3 pos = targetSmr.transform.position;
            Quaternion rot = targetSmr.transform.rotation;
            int signature = PoseSignature(targetSmr);
            if (dotCache.TryGetValue(part, out var cached)
                && cached.PoseSig == signature
                && cached.Renderer == targetR && cached.Mesh == targetMesh
                && (cached.Position - pos).sqrMagnitude < 1e-10f
                && Quaternion.Angle(cached.Rotation, rot) < 1e-3f)
            {
                return cached.Points;
            }

            var baked = new Mesh();
            try
            {
                targetSmr.BakeMesh(baked, false);
                var verts = baked.vertices;
                var matrix = Matrix4x4.TRS(pos, rot, Vector3.one);
                var pts = new Vector3[part.DotVertices.Length];
                for (int i = 0; i < pts.Length; i++)
                {
                    int vIdx = part.DotVertices[i];
                    pts[i] = (uint)vIdx < (uint)verts.Length ? matrix.MultiplyPoint3x4(verts[vIdx]) : part.Dots[i];
                }
                dotCache[part] = new CachedDots { Renderer = targetR, Mesh = targetMesh, Position = pos, Rotation = rot, PoseSig = signature, Points = pts };
                return pts;
            }
            finally { DestroyImmediate(baked); }
        }

        void SetAvatar(GameObject go)
        {
            avatar = go;
            source = target = null;
            anchor = null;
            offset = Vector3.zero;
            sourceSlot = targetSlot = 0;
            moveCenter = false;
            if (IsSceneObject(avatar))
            {
                var anim = avatar.GetComponentInChildren<Animator>(true);
                if (anim && anim.isHuman && anim.avatar && anim.avatar.isValid)
                {
                    anchor = anim.GetBoneTransform(HumanBodyBones.Neck);
                    if (!anchor) anchor = anim.GetBoneTransform(HumanBodyBones.Head);
                }
                var meshes = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Suggest(meshes, true, out source, out sourceSlot);
                Suggest(meshes, false, out target, out targetSlot);
            }
            ResetPreview();
        }

        static void Suggest(SkinnedMeshRenderer[] meshes, bool head, out SkinnedMeshRenderer best, out int slot)
        {
            best = null;
            slot = 0;
            int highest = 0;
            foreach (var renderer in meshes)
            {
                if (!renderer.sharedMesh) continue;
                var mats = renderer.sharedMaterials;
                for (int i = 0; i < Mathf.Min(mats.Length, renderer.sharedMesh.subMeshCount); i++)
                {
                    var mat = MacaronCore.UnwrapPreviewMaterial(mats[i]);
                    if (!mat) continue;
                    string n = mat.name.ToLowerInvariant();
                    string r = renderer.name.ToLowerInvariant();
                    bool named = head ? n.Contains("face") || n.Contains("head") || n.Contains("顔") || n.Contains("臉") :
                        n.Contains("body") || n.Contains("skin") || n.Contains("身体") || n.Contains("身體");
                    bool meshNamed = head ? r == "head" || r == "face" : r == "body";
                    if (!named && (!meshNamed || mats.Length != 1)) continue;
                    bool opaque = mat.renderQueue <= 2450;
                    int score = (named ? 4 : 0) + (meshNamed ? 2 : 0) + (opaque ? 1 : 0);
                    if (score == highest) best = null;
                    if (score <= highest) continue;
                    highest = score;
                    best = renderer;
                    slot = i;
                }
            }
        }

        void ClearPlan()
        {
            NeckLive.Restore();
            liveState = null;
            foreach (var o in liveObjects) if (o) DestroyImmediate(o);
            liveObjects.Clear();
            plan?.Dispose();
            plan = null;
            refreshAt = -1;
            previewSource = previewTarget = null;
            previewSourceMesh = previewTargetMesh = null;
            anchorOffsetCache.Clear();
            dotCache.Clear();
        }

        void SettingsChanged()
        {
            if (plan != null) { refreshAt = EditorApplication.timeSinceStartup + .35; error = null; }
            else ResetPreview();
        }

        void Tick()
        {
            if (refreshAt < 0 || EditorApplication.timeSinceStartup < refreshAt || GUIUtility.hotControl != 0) return;
            if (MacaronPreviewCoordinator.IsMaterialToolFocused("MacaronNeckWindow")) return;
            refreshAt = -1;
            Material a = Original(source, sourceSlot), b = Original(target, targetSlot);
            if (Problem(a, b) == null) Generate(a, b, false);
            Repaint();
        }

        static Material Original(SkinnedMeshRenderer r, int slot) => NeckLive.OriginalMaterial(r, slot);

        // lilMCR listens on Undo.undoRedoEvent (Unity 2022.2+), not Undo.undoRedoPerformed: one throwing handler there
        // (the VRChat SDK's Expressions Menu editor after its menu is closed) stops every handler after it.
#if UNITY_2022_2_OR_NEWER
        void UndoHook(bool on) { Undo.undoRedoEvent -= UndoEvent; if (on) Undo.undoRedoEvent += UndoEvent; }
        void UndoEvent(in UndoRedoInfo info) { ResetPreview(); }
#else
        void UndoHook(bool on) { Undo.undoRedoPerformed -= ResetPreview; if (on) Undo.undoRedoPerformed += ResetPreview; }
#endif

        void ResetPreview()
        {
            ClearPlan();
            savedFolder = null;
            error = null;
            Repaint();
            SceneView.RepaintAll();
        }

        // Unity 2022 exposes this overload only internally. Resolve once and keep
        // DotHandleCap as the fallback for editors with a different wire material API.
        static readonly Action<UnityEngine.Rendering.CompareFunction> ApplyWire = BindWireMaterial();
        static Action<UnityEngine.Rendering.CompareFunction> BindWireMaterial()
        {
            var method = typeof(HandleUtility).GetMethod("ApplyWireMaterial",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                null, new[] { typeof(UnityEngine.Rendering.CompareFunction) }, null);
            return method == null ? null : Delegate.CreateDelegate(typeof(Action<UnityEngine.Rendering.CompareFunction>), method, false)
                as Action<UnityEngine.Rendering.CompareFunction>;
        }

        static void EmitDots(Vector3[] dots, float[] amounts, Color dim, Color full, Vector3 right, Vector3 up)
        {
            int count = Mathf.Min(dots.Length, amounts.Length);
            var matrix = Handles.matrix;
            for (int i = 0; i < count; i++)
            {
                float size = HandleUtility.GetHandleSize(dots[i]) * .008f;
                var p = matrix.MultiplyPoint(dots[i]);
                var x = right * size;
                var y = up * size;
                var color = Color.Lerp(dim, full, amounts[i]);
                color.a *= .99f;
                GL.Color(color);
                GL.Vertex(p + x + y);
                GL.Vertex(p + x - y);
                GL.Vertex(p - x - y);
                GL.Vertex(p - x + y);
            }
        }

        void DrawScene(SceneView scene)
        {
            if (showDots && plan != null && Event.current.type == EventType.Repaint)
            {
                var dim = new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, .25f);
                var full = new Color(1f, .55f, .75f, 1f);
                var cam = Camera.current;
                var savedColor = Handles.color;
                bool begun = false;
                try
                {
                    // Bake any stale meshes before starting the GL batch.
                    foreach (var part in plan.Parts) drawDots.Add(ResolveDisplayDots(part));
                    int partIndex = 0;
                    foreach (var part in plan.Parts)
                    {
                        var dots = drawDots[partIndex++];
                        if (dots == null || part.DotAmounts == null) continue;
                        if (ApplyWire == null || cam == null)
                        {
                            int count = Mathf.Min(dots.Length, part.DotAmounts.Length);
                            for (int i = 0; i < count; i++)
                            {
                                Handles.color = Color.Lerp(dim, full, part.DotAmounts[i]);
                                Handles.DotHandleCap(0, dots[i], Quaternion.identity, HandleUtility.GetHandleSize(dots[i]) * .008f, EventType.Repaint);
                            }
                            continue;
                        }
                        if (!begun)
                        {
                            ApplyWire(Handles.zTest);
                            GL.Begin(GL.QUADS);
                            begun = true;
                        }
                        EmitDots(dots, part.DotAmounts, dim, full, cam.transform.right, cam.transform.up);
                    }
                }
                finally
                {
                    if (begun) GL.End();
                    drawDots.Clear();
                    Handles.color = savedColor;
                }
            }
            if (!moveCenter || !Owned(anchor)) return;
            ResolveEffectiveAnchor(out var effectiveAnchor, out var deformBoneOffset);
            if (!effectiveAnchor) return;
            using (new Handles.DrawingScope(MacaronGUI.Accent))
            {
                var c = effectiveAnchor.TransformPoint(offset + deformBoneOffset);
                float r = radiusCm * .01f;
                Handles.DrawWireDisc(c, Vector3.up, r);
                Handles.DrawWireDisc(c, Vector3.right, r);
                Handles.DrawWireDisc(c, Vector3.forward, r);
                EditorGUI.BeginChangeCheck();
                Vector3 next = Handles.PositionHandle(c, Quaternion.identity);
                if (EditorGUI.EndChangeCheck())
                {
                    offset = effectiveAnchor.InverseTransformPoint(next) - deformBoneOffset;
                    SettingsChanged();
                }
            }
        }

        void OnGUI()
        {
            string title = "lilMCR · " + Title;
            titleContent.text = title;
            MacaronGUI.Banner(title + "  " + NeckText.Version, Pick("沿著頭身接縫，讓顏色與陰影自然銜接。",
                "Blends color and shading smoothly across the neck seam.",
                "首の境界で色と陰影をなめらかにつなぎます。", "목 경계에서 색과 음영을 자연스럽게 이어 줍니다."));
            ML.LanguagePopup();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            MacaronGUI.Step(1, ML.T("選擇角色"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var go = (GameObject)EditorGUILayout.ObjectField(avatar, typeof(GameObject), true);
                if (go != avatar) SetAvatar(go);
                if (!IsSceneObject(avatar))
                    EditorGUILayout.HelpBox(ML.T("從 Hierarchy 拖曳角色到上方欄位。"), MessageType.Info);
            }
            MacaronGUI.Step(2, Pick("頭部與身體", "Head and body", "頭と体", "머리와 바디"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                MeshField(Pick("頭部", "Head", "頭", "머리"), ref source, ref sourceSlot);
                GUILayout.Space(4);
                MeshField(Pick("身體", "Body", "体", "바디"), ref target, ref targetSlot);
                GUILayout.Space(4);
                var next = (Transform)EditorGUILayout.ObjectField(Pick("頸部定位", "Neck anchor", "首の基準", "목 기준점"), anchor, typeof(Transform), true);
                if (next != anchor) { anchor = next; offset = Vector3.zero; }
                if (EditorGUI.EndChangeCheck()) ResetPreview();
                ReadableNotice(source);
                if (target && target != source) ReadableNotice(target);
            }
            MacaronGUI.Step(3, Pick("銜接方式", "How to blend", "なじませ方", "혼합 방식"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) DrawBlend();
            MacaronGUI.Step(4, Pick("預覽與套用", "Preview and apply", "プレビューと適用", "미리보기 및 적용"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) DrawPreview();
            EditorGUILayout.EndScrollView();
        }

        void ReadableNotice(SkinnedMeshRenderer r)
        {
            var mesh = NeckLive.OriginalMesh(r);
            if (!mesh || mesh.isReadable) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.HelpBox(Pick("「" + mesh.name + "」未開啟 Read/Write：無法寫入法線與骨骼權重，UV 切開處的距離也可能不連續。",
                    "\"" + mesh.name + "\" is not Read/Write enabled: normals and bone weights cannot be written, and distances may break at UV splits.",
                    "「" + mesh.name + "」の Read/Write が無効です。法線とボーンウェイトを書き込めず、UV の切れ目で距離が途切れることがあります。",
                    "\"" + mesh.name + "\"의 Read/Write가 꺼져 있습니다. 노멀과 본 웨이트를 쓸 수 없고 UV 분할부에서 거리가 끊길 수 있습니다."), MessageType.Warning);
                using (new EditorGUI.DisabledScope(!NeckOutput.CanFixReadable(mesh)))
                    if (GUILayout.Button(new GUIContent(
                        Pick("修正", "Fix", "修正", "수정"),
                        Pick("會修改原始模型檔（FBX）的 Read/Write 匯入設定；若多個角色共用同一模型檔，會一併套用。",
                             "Modifies the source model asset (FBX) Read/Write import setting; affects all avatars sharing this FBX.",
                             "元のモデルファイル（FBX）の Read/Write インポート設定を変更します。同じ FBX を共有する他のアバターにも影響します。",
                             "원본 모델 파일(FBX)의 Read/Write 가져오기 설정을 변경합니다. 이 FBX를 공유하는 다른 아바타에도 영향을 줍니다.")),
                        GUILayout.Width(52), GUILayout.Height(38)))
                    {
                        NeckOutput.FixReadable(mesh);
                        ResetPreview();
                    }
            }
        }

        void MeshField(string label, ref SkinnedMeshRenderer renderer, ref int slot)
        {
            var next = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(label, renderer, typeof(SkinnedMeshRenderer), true);
            if (next != renderer) { renderer = next; slot = 0; }
            var original = NeckLive.OriginalMesh(renderer);
            if (!renderer || !original) return;
            var mats = NeckLive.OriginalMaterials(renderer);
            int count = Mathf.Min(mats.Length, original.subMeshCount);
            if (count == 0) return;
            var names = new string[count];
            for (int i = 0; i < count; i++)
                names[i] = (i + 1) + "   " + (mats[i] ? mats[i].name : "—");
            using (new EditorGUI.IndentLevelScope())
                slot = EditorGUILayout.Popup(Pick("材質槽", "Material slot", "マテリアルスロット", "머티리얼 슬롯"), Mathf.Clamp(slot, 0, count - 1), names);
        }

        void DrawBlend()
        {
            EditorGUI.BeginChangeCheck();
            direction = GUILayout.Toolbar(Mathf.Clamp(direction, 0, 2), new[] {
                Pick("頭 → 身體", "Head → Body", "頭 → 体", "머리 → 바디"),
                Pick("身體 → 頭", "Body → Head", "体 → 頭", "바디 → 머리"),
                Pick("兩側取中間", "Meet halfway", "両側の中間", "양쪽 중간") }, GUILayout.Height(22));
            string hint = Direction == NeckDirection.HeadToBody
                ? Pick("身體靠近接縫處改成頭部的樣子，頭部不變。", "The body near the seam takes on the head's look. The head is unchanged.", "境界付近の体を頭に合わせます。頭は変わりません。", "경계 근처 바디를 머리에 맞춥니다. 머리는 그대로입니다.")
                : Direction == NeckDirection.BodyToHead
                ? Pick("頭部靠近接縫處改成身體的樣子，身體不變。", "The head near the seam takes on the body's look. The body is unchanged.", "境界付近の頭を体に合わせます。体は変わりません。", "경계 근처 머리를 바디에 맞춥니다. 바디는 그대로입니다.")
                : Pick("頭與身體各自往兩者的中間值靠攏，兩邊都會輸出新材質。", "Head and body both move toward a value halfway between them. Both get new materials.", "頭と体の両方を中間の値に寄せます。両方に新しいマテリアルを出力します。", "머리와 바디 모두 중간 값으로 맞춥니다. 양쪽 모두 새 머티리얼이 출력됩니다.");
            EditorGUILayout.LabelField(hint, EditorStyles.wordWrappedMiniLabel);
            GUILayout.Space(2);
            using (new EditorGUILayout.HorizontalScope())
            {
                color = EditorGUILayout.ToggleLeft(Pick("顏色（主貼圖）", "Color (main texture)", "色（メインテクスチャ）", "색상 (메인 텍스처)"), color);
                normal = EditorGUILayout.ToggleLeft(Pick("陰影（法線）", "Shading (normals)", "陰影（法線）", "음영 (노멀)"), normal);
            }
            weights = EditorGUILayout.ToggleLeft(new GUIContent(Pick("骨骼權重", "Bone weights", "ボーンウェイト", "본 웨이트"),
                Pick("接縫附近的頂點改用另一側的骨骼權重，轉頭時接縫不會裂開。", "Vertices near the seam take the other side's bone weights, so the seam does not open when the head turns.",
                    "境界付近の頂点に反対側のウェイトを使い、首を動かしても境界が開かないようにします。", "경계 근처 정점이 반대쪽 본 웨이트를 사용해 고개를 돌려도 경계가 벌어지지 않습니다.")), weights);
            material = EditorGUILayout.ToggleLeft(new GUIContent(Pick("材質（陰影・MatCap・邊緣光・自發光）", "Material (shadow, MatCap, rim, emission)", "マテリアル（影・MatCap・リム・発光）", "머티리얼 (그림자·MatCap·림·발광)"),
                Pick("兩側的陰影強度、MatCap、邊緣光、自發光不同時，只在接縫附近漸變過去，其他地方維持原樣。", "Where shadow strength, MatCap, rim light or emission differ, they fade across near the seam only.",
                    "影の強さ・MatCap・リム・発光が異なる場合、境界付近だけでなじませます。", "그림자 강도·MatCap·림·발광이 다르면 경계 근처에서만 자연스럽게 맞춥니다.")), material);
            width = Mathf.Exp(EditorGUILayout.Slider(new GUIContent(Pick("融合寬度", "Blend width", "なじませ幅", "혼합 폭"),
                Pick("依脖子粗細自動換算。往左窄、往右寬；中間是標準。顏色差會沿著皮膚表面逐漸淡出，不需要調整曲線或強度。",
                    "Scaled to the neck automatically. Left is narrower, right is wider; the middle is the default. The difference fades out along the skin surface, with no curve or strength to tune.",
                    "首の太さに合わせて自動で換算します。左ほど狭く、右ほど広く、中央が標準です。差は肌の表面に沿って自然に消えていくので、カーブや強さの調整は不要です。",
                    "목 굵기에 맞춰 자동으로 환산합니다. 왼쪽은 좁게, 오른쪽은 넓게, 가운데가 기본입니다. 차이는 피부 표면을 따라 자연스럽게 사라지므로 곡선이나 강도를 조정할 필요가 없습니다.")),
                Mathf.Log(Mathf.Clamp(width, .25f, 4f)), Mathf.Log(.25f), Mathf.Log(4f)));
            if (plan != null && plan.Parts.Count > 0)
                EditorGUILayout.LabelField(Pick("目前影響範圍約 ", "Currently reaches about ", "現在の影響範囲 約 ", "현재 영향 범위 약 ")
                    + (plan.Parts[0].Field.Limit * 100f).ToString("0.0") + " cm", EditorStyles.miniLabel);
            if (EditorGUI.EndChangeCheck()) SettingsChanged();
            advanced = MacaronGUI.InsetFoldout(advanced, Pick("細節", "More", "詳細", "자세히"));
            if (advanced) DrawAdvanced();
        }

        void DrawAdvanced()
        {
            EditorGUI.BeginChangeCheck();
            size = EditorGUILayout.IntPopup(Pick("貼圖長邊上限", "Max texture dimension", "テクスチャの最大辺", "텍스처 최대 크기"), size,
                new[] { "1024", "2048", "4096" }, new[] { 1024, 2048, 4096 });
            radiusCm = EditorGUILayout.Slider(Pick("搜尋半徑 (cm)", "Search radius (cm)", "検索半径 (cm)", "검색 반경 (cm)"), radiusCm, 1f, 40f);
            if (EditorGUI.EndChangeCheck()) SettingsChanged();
            bool nextMove = EditorGUILayout.ToggleLeft(Pick("在 Scene 調整搜尋中心", "Move search center in Scene", "Scene で検索中心を移動", "Scene에서 검색 중심 이동"), moveCenter);
            if (nextMove != moveCenter) { moveCenter = nextMove; SceneView.RepaintAll(); }
            bool nextDots = EditorGUILayout.ToggleLeft(Pick("在 Scene 顯示影響範圍", "Show affected area in Scene", "Scene に影響範囲を表示", "Scene에 영향 범위 표시"), showDots);
            if (nextDots != showDots) { showDots = nextDots; SceneView.RepaintAll(); }
            bool available = NeckOutput.HasShadowSettings(Original(source, sourceSlot), Original(target, targetSlot));
            using (new EditorGUI.DisabledScope(!available))
            {
                bool next = EditorGUILayout.ToggleLeft(Pick("同步陰影參數（整個材質槽）", "Match shadow settings (whole slot)", "影設定を合わせる（スロット全体）", "그림자 설정 맞추기 (슬롯 전체)"), shadow && available);
                if (next != shadow) { shadow = next; SettingsChanged(); }
            }
            EditorGUILayout.LabelField(Pick("共享或重疊 UV 的部位會一起變色。接縫附近的 UV 需位於 0–1。", "Shared or overlapping UVs also share the color change. UVs near the seam must fit the 0–1 tile.",
                "UV が重なる部分は同時に色が変わります。境界付近の UV は 0–1 に収めてください。", "겹치는 UV는 색이 함께 바뀝니다. 경계 근처 UV는 0–1 범위여야 합니다."), EditorStyles.wordWrappedMiniLabel);
        }

        string Problem(Material a, Material b)
        {
            if (!IsSceneObject(avatar) || !Owned(source) || !Owned(target) || !Owned(anchor))
                return Pick("請指定同一場景角色的頭部、身體與頸部定位骨。", "Choose head, body and a neck anchor belonging to the scene avatar.", "同じアバターの頭・体・首の基準ボーンを指定してください。", "같은 씬 아바타의 머리, 바디, 목 기준 본을 지정하세요.");
            if (!a || !b || (source == target && sourceSlot == targetSlot))
                return Pick("請選擇兩個不同且有材質的網格或材質槽。", "Choose two distinct mesh slots with materials.", "マテリアルのある異なるスロットを指定してください。", "머티리얼이 있는 서로 다른 슬롯을 선택하세요.");
            if (!color && !normal && !material && !weights)
                return Pick("請至少開啟顏色、材質、陰影或骨骼權重其中一項。", "Turn on color, material, shading or bone weights.", "色・マテリアル・陰影・ボーンウェイトの少なくとも一つをオンにしてください。", "색상·머티리얼·음영·본 웨이트 중 하나 이상을 켜세요.");
            if ((color || material) && (!a.HasTexture(NeckLook.Main) || !b.HasTexture(NeckLook.Main)))
                return Pick("兩側材質都需要支援 _MainTex。", "Both materials must support _MainTex.", "両方に _MainTex が必要です。", "두 머티리얼 모두 _MainTex를 지원해야 합니다.");
            if ((weights && (!NeckLive.OriginalMesh(target).isReadable || !NeckLive.OriginalMesh(source).isReadable)) ||
                (normal && ((Direction != NeckDirection.BodyToHead && !NeckLive.OriginalMesh(target).isReadable) ||
                (Direction != NeckDirection.HeadToBody && !NeckLive.OriginalMesh(source).isReadable))))
                return Pick("寫入法線或骨骼權重需要網格開啟 Read/Write（見上方「修正」）。", "Writing normals or bone weights needs Read/Write on the meshes (see Fix above).", "法線やボーンウェイトの書き込みにはメッシュの Read/Write が必要です（上の「修正」）。", "노멀이나 본 웨이트를 쓰려면 메시의 Read/Write가 필요합니다 (위의 '수정').");
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return Pick("請在編輯模式下預覽與套用。", "Preview and apply in Edit Mode.", "編集モードでプレビュー・適用してください。", "편집 모드에서 미리보기 및 적용하세요.");
            return null;
        }

        void DrawPreview()
        {
            Material a = Original(source, sourceSlot), b = Original(target, targetSlot);
            string problem = Problem(a, b);
            if (plan != null && (problem != null || a != previewSource || b != previewTarget ||
                NeckLive.OriginalMesh(source) != previewSourceMesh || NeckLive.OriginalMesh(target) != previewTargetMesh)) ResetPreview();
            if (problem != null) EditorGUILayout.HelpBox(problem, MessageType.Info);
            using (new EditorGUI.DisabledScope(problem != null))
            {
                if (GUILayout.Button(plan == null ? Pick("在 Scene 中預覽", "Preview in Scene", "Scene でプレビュー", "Scene에서 미리보기")
                    : Pick("重新產生預覽", "Refresh preview", "プレビューを更新", "미리보기 새로고침"), GUILayout.Height(28))) Generate(a, b, true);
            }
            if (plan != null)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool after = GUILayout.Toolbar(showAfter ? 1 : 0, new[] { Pick("套用前", "Before", "適用前", "적용 전"), Pick("套用後", "After", "適用後", "적용 후") }, GUILayout.Height(22)) == 1;
                    if (after != showAfter) { showAfter = after; ShowLive(); }
                    if (GUILayout.Button(Pick("對焦接縫", "Frame seam", "境界を表示", "경계로 이동"), GUILayout.Width(90), GUILayout.Height(22))) FrameSeam();
                }
                EditorGUILayout.LabelField(refreshAt >= 0 ? Pick("更新中…", "Updating…", "更新中…", "업데이트 중…")
                    : Pick("結果直接顯示在 Scene 的角色上，可自由旋轉、平移、縮放。調整設定會自動更新；尚未儲存。", "The result is shown on the avatar in the Scene view; orbit, pan and zoom freely. Changing settings updates it. Nothing is saved yet.",
                        "結果は Scene のアバターに直接表示されます。設定を変えると自動で更新されます。まだ保存されていません。", "결과가 Scene의 아바타에 바로 표시됩니다. 설정을 바꾸면 자동으로 갱신됩니다. 아직 저장되지 않았습니다."),
                    EditorStyles.wordWrappedMiniLabel);
                page = GUILayout.Toolbar(Mathf.Clamp(page, 0, 2), new[] { Pick("原圖", "Original", "元画像", "원본"),
                    Pick("合成", "Blended", "合成", "합성"), Pick("範圍", "Range", "範囲", "범위") }, EditorStyles.miniButton);
                DrawImage();
                EditorGUILayout.LabelField(Summary(), EditorStyles.wordWrappedMiniLabel);
                // A pending refresh still displays the previous plan, not the user's new settings.
                using (new EditorGUI.DisabledScope(refreshAt >= 0))
                if (MacaronGUI.BigButton(Pick("儲存並套用", "Save and apply", "保存して適用", "저장하고 적용"), 34))
                {
                    try
                    {
                        NeckLive.Restore();
                        savedFolder = NeckOutput.Save(plan, avatar.name, shadow);
                        ClearPlan();
                        error = null;
                        var folder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(savedFolder);
                        if (folder) EditorGUIUtility.PingObject(folder);
                    }
                    catch (Exception ex) { error = ex.Message; ShowLive(); }
                }
            }
            if (!string.IsNullOrEmpty(savedFolder))
                EditorGUILayout.HelpBox(Pick("已套用。Ctrl+Z 可一次還原所有材質槽與網格。", "Applied. One Undo restores every slot and mesh.",
                    "適用しました。Undo 1 回ですべてのスロットとメッシュが元に戻ります。", "적용했습니다. 실행 취소 한 번으로 모든 슬롯과 메시가 복원됩니다.") + "\n" + savedFolder, MessageType.Info);
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
        }

        string Summary()
        {
            var parts = new List<string>();
            foreach (var p in plan.Parts)
            {
                string line = (p.IsHead ? Pick("頭", "Head", "頭", "머리") : Pick("身體", "Body", "体", "바디")) + ":";
                if (p.Color) line += " " + p.Color.width + "×" + p.Color.height + " · " + p.Texels + " px";
                if (p.NormalCount > 0) line += " · " + Pick("法線 ", "normals ", "法線 ", "노멀 ") + p.NormalCount;
                if (p.WeightCount > 0) line += " · " + Pick("權重 ", "weights ", "ウェイト ", "웨이트 ") + p.WeightCount;
                foreach (var l in p.Layers) line += " · " + l.Channel.MaskProperty.TrimStart('_');
                parts.Add(line);
            }
            return string.Join("\n", parts);
        }

        void DrawImage()
        {
            if (plan.Parts.Count > 1)
            {
                var labels = new string[plan.Parts.Count];
                for (int i = 0; i < labels.Length; i++) labels[i] = plan.Parts[i].IsHead ? Pick("頭部", "Head", "頭", "머리") : Pick("身體", "Body", "体", "바디");
                partPage = GUILayout.Toolbar(Mathf.Clamp(partPage, 0, labels.Length - 1), labels, EditorStyles.miniButton);
            }
            var part = plan.Parts[Mathf.Clamp(partPage, 0, plan.Parts.Count - 1)];
            Rect r = GUILayoutUtility.GetRect(40, 180, GUILayout.ExpandWidth(true));
            if (!part.Color)
            {
                EditorGUI.HelpBox(r, Pick("顏色未開啟，不會輸出主貼圖。", "Color is off, so no main texture is written.", "色がオフのため、メインテクスチャは出力されません。", "색상이 꺼져 있어 메인 텍스처가 출력되지 않습니다."), MessageType.Info);
                return;
            }
            Texture image = page == 2 ? part.Mask : page == 1 ? (Texture)part.Color : part.Material.GetTexture(NeckLook.Main);
            EditorGUI.DrawPreviewTexture(r, image ? image : Texture2D.whiteTexture, null, ScaleMode.ScaleToFit);
            if (page == 1 && part.Baked)
                EditorGUILayout.LabelField(Pick("此材質的主色與色調校正已寫入貼圖，新材質會重設這些設定。", "This material's main color and tone correction are written into the texture and reset on the new material.",
                    "このマテリアルのメインカラーと色調補正はテクスチャに焼き込まれ、新しいマテリアルではリセットされます。", "이 머티리얼의 메인 색상과 색조 보정은 텍스처에 구워지고 새 머티리얼에서는 초기화됩니다."), EditorStyles.wordWrappedMiniLabel);
        }

        void BuildLive()
        {
            liveState = new Dictionary<SkinnedMeshRenderer, (Material[] materials, Mesh mesh, Transform[] bones)>();
            var renderers = new List<SkinnedMeshRenderer>();
            foreach (var p in plan.Parts) if (!renderers.Contains(p.Renderer)) renderers.Add(p.Renderer);
            foreach (var r in renderers)
            {
                var mats = NeckLive.OriginalMaterials(r);
                if (mats == null) continue;
                bool changedMats = false;
                foreach (var part in plan.Parts)
                {
                    if (part.Renderer != r || !NeckOutput.ChangesMaterialPublic(part, shadow)) continue;
                    var m = NeckOutput.MakeMaterial(part, part.Color, shadow);
                    m.hideFlags = HideFlags.HideAndDontSave;
                    liveObjects.Add(m);
                    mats[part.Slot] = m;
                    changedMats = true;
                }
                Mesh mesh = null;
                Transform[] bones = null;
                var moved = plan.Parts.FindAll(p => p.Renderer == r && NeckMesh.Changes(p));
                if (moved.Count > 0)
                {
                    var built = NeckMesh.Build(r, moved);
                    mesh = built.Mesh;
                    bones = built.Bones;
                    mesh.hideFlags = HideFlags.HideAndDontSave;
                    liveObjects.Add(mesh);
                }
                if (changedMats || mesh) liveState[r] = (changedMats ? mats : null, mesh, bones);
            }
        }

        void ShowLive()
        {
            if (plan != null && showAfter && liveState != null) NeckLive.Show(liveState);
            else NeckLive.Restore();
        }

        void FrameSeam()
        {
            var view = SceneView.lastActiveSceneView;
            if (!view || plan == null) return;
            bool any = false;
            var box = new Bounds();
            foreach (var p in plan.Parts)
            {
                var dots = ResolveDisplayDots(p);
                bool useDots = dots != null && dots != p.Dots && dots.Length > 0;
                if (useDots)
                {
                    foreach (var d in dots)
                    {
                        if (!any) { box = new Bounds(d, Vector3.zero); any = true; }
                        else box.Encapsulate(d);
                    }
                }
                else
                {
                    foreach (var seed in p.Field.Seeds)
                    {
                        if (!any) { box = new Bounds(seed.Point, Vector3.zero); any = true; }
                        else box.Encapsulate(seed.Point);
                    }
                }
            }
            if (!any) return;
            float reach = 0f;
            foreach (var p in plan.Parts) reach = Mathf.Max(reach, p.Field.Limit);
            box.Expand(reach * 1.5f);
            view.Frame(box, false);
            view.Focus();
        }

        void Generate(Material a, Material b, bool frame)
        {
            bool keepPage = plan != null;
            ResetPreview();
            var settings = new NeckSettings
            {
                Center = Center, Radius = radiusCm * .01f, Width = width,
                MaxSize = size, Color = color, Normal = normal, Material = material, MatchShadow = shadow,
                Weights = weights, Direction = Direction
            };
            try
            {
                plan = NeckPlan.Build(source, sourceSlot, target, targetSlot, settings,
                    (text, t) => EditorUtility.DisplayProgressBar(Title, text, t));
                previewSource = a; previewTarget = b;
                previewSourceMesh = NeckLive.OriginalMesh(source); previewTargetMesh = NeckLive.OriginalMesh(target);
                if (!keepPage) { page = 1; partPage = 0; showAfter = true; }
                BuildLive();
                ShowLive();
                if (frame) FrameSeam();
            }
            catch (Exception ex) { ClearPlan(); error = ex.Message; }
            finally { EditorUtility.ClearProgressBar(); SceneView.RepaintAll(); }
        }
    }
}
