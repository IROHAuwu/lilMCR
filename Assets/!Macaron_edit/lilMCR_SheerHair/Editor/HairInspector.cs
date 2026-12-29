using System;
using System.Collections.Generic;
using System.Linq;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace Macaron.Hair
{
    [CustomEditor(typeof(MacaronSheerHair))]
    internal sealed class HairInspector : Editor
    {
        enum Mode { None, PickHair }
        static Mode mode;

        MacaronSheerHair s;
        FaceMeshCache cache;
        Renderer hoverRenderer;
        Renderer hoverCacheRenderer;
        FaceMeshCache hoverCache;
        List<Renderer> cachedCandidates;
        Transform cachedCandidatesRoot;
        Renderer cachedCandidatesFace;
        readonly List<Material> matScratch = new List<Material>(8);

        static Material UnwrapMat(Material m) => MacaronCore.UnwrapPreviewMaterial(m);

        static readonly string[] HairWords = { "hair", "kami", "bang", "fringe", "maegami", "髪", "髮", "前髪", "前髮" };

        //------------------------------------------------------------------------------------------
        // Menu / setup

        [MenuItem(MacaronCore.MenuRoot + "Sheer Hair 前髪の透け・疑似影", false, 47)]
        static void MenuAdd()
        {
            var go = Selection.activeGameObject;
            if (go == null) { EditorUtility.DisplayDialog("lilMCR Sheer Hair", HT.T("請先在 Hierarchy 選取角色（Avatar 根物件）。"), HT.T("確定")); return; }
            var root = HairBuilder.FindAvatarRoot(go.transform);
            // One per avatar, on its own child object (like Macaron World Shadow / Light Adjuster).
            var s = root.GetComponentInChildren<MacaronSheerHair>(true);
            if (s == null)
            {
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Add lilMCR Sheer Hair");
                Transform container = MacaronContainer.EnsureRoot(root.gameObject);
                var obj = new GameObject(MacaronSheerHair.ObjectName);
                Undo.RegisterCreatedObjectUndo(obj, "Add lilMCR Sheer Hair");
                Undo.SetTransformParent(obj.transform, container != null ? container : root, false, "Add lilMCR Sheer Hair");
                obj.transform.localPosition = Vector3.zero;
                obj.transform.localRotation = Quaternion.identity;
                obj.transform.localScale = Vector3.one;
                s = Undo.AddComponent<MacaronSheerHair>(obj);
                AutoSetup(s);
                Undo.CollapseUndoOperations(group);
            }
            Selection.activeGameObject = s.gameObject;
            EditorGUIUtility.PingObject(s.gameObject);
        }

        internal static void AutoSetup(MacaronSheerHair s)
        {
            Undo.RecordObject(s, "lilMCR Sheer Hair Auto Setup");
            var root = HairBuilder.FindAvatarRoot(s.transform);
            if (s.face == null) s.face = GuessFace(root);
            if (s.hair == null) s.hair = new List<HairTarget>();
            if (s.hair.Count == 0)
            {
                var candidates = Candidates(root, s.face);
                // Prefer renderers named like hair; material names only when no renderer name matches
                // (ears / tails often share the hair material).
                var byName = candidates.Where(r => NameLooksLikeHair(r.name)).ToList();
                var picked = byName.Count > 0 ? byName : candidates.Where(r => OnHead(root, r) && LooksLikeHair(r)).ToList();
                foreach (var r in picked) s.hair.Add(new HairTarget { renderer = r, slots = -1 });
            }
            if (s.face != null)
            {
                var mats = s.face.sharedMaterials;
                int bits = 0;
                for (int i = 0; i < mats.Length && i < 32; i++)
                {
                    var um = UnwrapMat(mats[i]);
                    if (HairBuilder.IsLilToonMaterial(um) && um.renderQueue <= 2450 && !um.shader.name.Contains("Transparent")) bits |= 1 << i;
                }
                s.receiverSlots = bits != 0 ? bits : 1;
            }
            ImportFakeShadow(s, false);
            EditorUtility.SetDirty(s);
        }

        static Renderer GuessFace(Transform root)
        {
            foreach (var c in root.GetComponents<Component>())
            {
                if (c == null || c.GetType().Name != "VRCAvatarDescriptor") continue;
                var f = c.GetType().GetField("VisemeSkinnedMesh");
                if (f != null && f.GetValue(c) is SkinnedMeshRenderer v && v != null) return v;
            }
            SkinnedMeshRenderer best = null;
            int bestScore = -1;
            foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null) continue;
                string n = r.name.ToLowerInvariant();
                int score = r.sharedMesh.blendShapeCount + (n == "body" || n == "face" || n == "head" ? 1000 : 0);
                if (score > bestScore) { bestScore = score; best = r; }
            }
            return best;
        }

        static Transform Head(Transform root)
        {
            var a = root.GetComponent<Animator>();
            return a != null && a.isHuman ? a.GetBoneTransform(HumanBodyBones.Head) : null;
        }

        // Renderers attached to the head (bones or transform under the head bone).
        static List<Renderer> Candidates(Transform root, Renderer face)
        {
            var list = new List<Renderer>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == face || !(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                if (HairBuilder.GetMesh(r) == null) continue;
                if (OnHead(root, r) || NameLooksLikeHair(r.name)) list.Add(r);
            }
            return list.OrderByDescending(LooksLikeHair).ThenBy(r => r.name).ToList();
        }

        static bool NameLooksLikeHair(string name)
        {
            string n = name.ToLowerInvariant();
            return HairWords.Any(w => n.Contains(w));
        }

        static bool OnHead(Transform root, Renderer r)
        {
            var head = Head(root);
            if (head == null) return true;
            if (FollowsHead(r.transform, root, head)) return true;
            if (!(r is SkinnedMeshRenderer smr) || smr.sharedMesh == null || smr.bones == null) return false;
            // Bone lists often hold the whole skeleton: look at the bones the vertices are weighted to.
            var key = (smr.sharedMesh.GetInstanceID(), head.GetInstanceID(), smr.GetInstanceID());
            if (onHeadCache.TryGetValue(key, out bool cached) && EditorApplication.timeSinceStartup < onHeadCacheUntil) return cached;
            var bones = smr.bones;
            var used = new HashSet<int>();
            foreach (var w in smr.sharedMesh.GetAllBoneWeights()) if (w.weight > 0.2f) used.Add(w.boneIndex);
            int onHead = 0;
            foreach (int i in used)
                if (i >= 0 && i < bones.Length && bones[i] != null && FollowsHead(bones[i], root, head)) onHead++;
            bool result = used.Count > 0 && onHead * 2 >= used.Count;
            if (EditorApplication.timeSinceStartup >= onHeadCacheUntil) { onHeadCache.Clear(); onHeadCacheUntil = EditorApplication.timeSinceStartup + 2.0; }
            onHeadCache[key] = result;
            return result;
        }

        // Short-lived: adding or retargeting a Bone Proxy changes the answer without touching the mesh.
        static readonly Dictionary<(int, int, int), bool> onHeadCache = new Dictionary<(int, int, int), bool>();
        static double onHeadCacheUntil;

        // Under the head bone, or under an object that a Modular Avatar Bone Proxy attaches to the head (or a bone
        // below it) at build time. In the editor a Bone Proxy does not reparent anything, so a hair prefab placed at
        // the avatar root and proxied to the head is not under the head bone yet.
        static bool FollowsHead(Transform t, Transform root, Transform head)
        {
            for (var p = t; p != null && p != root; p = p.parent)
            {
                if (p == head) return true;
                var target = BoneProxyTarget(p, root);
                if (target != null && (target == head || target.IsChildOf(head))) return true;
            }
            return t.IsChildOf(head);
        }

        // Reflection, so the tool keeps compiling without Modular Avatar.
        static Transform BoneProxyTarget(Transform t, Transform root)
        {
            foreach (var c in t.GetComponents<Component>())
            {
                if (c == null || c.GetType().Name != "ModularAvatarBoneProxy") continue;
                var type = c.GetType();
                try
                {
                    if (type.GetProperty("target")?.GetValue(c) is Transform direct && direct != null) return direct;
                }
                catch (Exception) { }
                // Older Modular Avatar: humanoid bone + sub path.
                var boneField = type.GetField("boneReference");
                var subField = type.GetField("subPath");
                if (boneField == null || !(boneField.GetValue(c) is HumanBodyBones bone) || bone == HumanBodyBones.LastBone) continue;
                var animator = root.GetComponent<Animator>();
                var b = animator != null && animator.isHuman ? animator.GetBoneTransform(bone) : null;
                if (b == null) continue;
                var sub = subField?.GetValue(c) as string;
                return string.IsNullOrEmpty(sub) ? b : (b.Find(sub) ?? b);
            }
            return null;
        }

        static bool LooksLikeHair(Renderer r)
        {
            if (NameLooksLikeHair(r.name)) return true;
            return r.sharedMaterials.Any(m => m != null && HairWords.Any(w => m.name.ToLowerInvariant().Contains(w)) && !HairBuilder.IsFakeShadowMaterial(m));
        }

        static void ImportFakeShadow(MacaronSheerHair s, bool report)
        {
            foreach (var h in s.hair)
            {
                if (h?.renderer == null) continue;
                foreach (var m in h.renderer.sharedMaterials)
                {
                    if (!HairBuilder.IsFakeShadowMaterial(m) || !m.HasProperty("_FakeShadowVector")) continue;
                    var v = m.GetVector("_FakeShadowVector");
                    s.shadowDirection = new Vector3(v.x, v.y, v.z);
                    s.shadowOffset = Mathf.Clamp(v.w, 0f, 0.03f);
                    if (m.HasProperty("_Color")) s.shadowTint = m.GetColor("_Color");
                    if (m.HasProperty("_MainTex")) s.shadowTexture = m.GetTexture("_MainTex");
                    if (report) EditorUtility.DisplayDialog("lilMCR Sheer Hair", HT.F("已從 {0} 匯入假影設定。", m.name), HT.T("確定"));
                    return;
                }
            }
            if (report) EditorUtility.DisplayDialog("lilMCR Sheer Hair", HT.T("所選頭髮上沒有 lilToon FakeShadow 材質。"), HT.T("確定"));
        }

        //------------------------------------------------------------------------------------------

        void OnEnable()
        {
            s = target as MacaronSheerHair;
            UndoHook(true);
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            SceneView.duringSceneGui += DrawScene;
        }

        void OnDisable()
        {
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            UndoHook(false);
            SceneView.duringSceneGui -= DrawScene;
            CleanupCaches();
            if (picker == this) SetPicking(false);
        }

        void OnHierarchyChanged()
        {
            cachedCandidates = null;
        }

        void OnBeforeAssemblyReload()
        {
            CleanupCaches();
            if (picker == this)
            {
                SceneView.beforeSceneGui -= BeforeSceneGui;
                foreach (var kv in pickMeshes) kv.Value?.Dispose();
                pickMeshes.Clear();
                pickHover = null;
                picker = null;
                mode = Mode.None;
            }
        }

        void CleanupCaches()
        {
            cache?.Dispose();
            cache = null;
            hoverCache?.Dispose();
            hoverCache = null;
            hoverCacheRenderer = null;
        }

        // lilMCR listens on Undo.undoRedoEvent (Unity 2022.2+), not Undo.undoRedoPerformed: one throwing handler there
        // (the VRChat SDK's Expressions Menu editor after its menu is closed) stops every handler after it.
#if UNITY_2022_2_OR_NEWER
        void UndoHook(bool on) { Undo.undoRedoEvent -= UndoEvent; if (on) Undo.undoRedoEvent += UndoEvent; }
        void UndoEvent(in UndoRedoInfo info) { OnUndo(); }
#else
        void UndoHook(bool on) { Undo.undoRedoPerformed -= OnUndo; if (on) Undo.undoRedoPerformed += OnUndo; }
#endif

        void OnUndo() { cachedCandidates = null; Repaint(); SceneView.RepaintAll(); HairUvWindow.RepaintIfOpen(); }

        FaceMeshCache Cache()
        {
            var mesh = s.face ? HairBuilder.GetMesh(s.face) : null;
            if (mesh == null) { cache?.Dispose(); cache = null; return null; }
            if (cache == null || cache.source != mesh) { cache?.Dispose(); cache = FaceMeshCache.Create(mesh); }
            return cache;
        }

        //------------------------------------------------------------------------------------------
        // Inspector (same look as the lilMCR windows: banner, numbered steps, boxed blocks)

        public override void OnInspectorGUI()
        {
            if (s == null) s = target as MacaronSheerHair;
            if (s == null) return;
            serializedObject.Update();
            var root = HairBuilder.FindAvatarRoot(s.transform);

            MacaronGUI.Banner("lilMCR Sheer Hair · " + HT.T("透髮・假影"), HT.T("眼睛透過瀏海，瀏海影子落在臉上。"));
            ML.LanguagePopup();
            if (Shader.Find(HairBuilder.MaskShaderName) == null || Shader.Find(HairBuilder.ShadowShaderName) == null || Shader.Find(HairBuilder.DepthShaderName) == null)
                EditorGUILayout.HelpBox(HT.T("找不到 lilMCR Sheer Hair 的 Shader，請重新匯入套件。"), MessageType.Error);
#if LILMCR_NDMF
            DrawPreviewPauseNotice();
            string status = HairPreviewStatus.Get(s);
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.Warning);
#else
            EditorGUILayout.HelpBox(HT.T("這個元件需要 NDMF 才會在預覽與上傳時套用（安裝 Modular Avatar 等工具時會一起裝好）。"), MessageType.Warning);
#endif
            DrawSwapWarning(root);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(HT.T("建置時由 NDMF 套用，場景中的角色不會被修改；Scene 中顯示的是 NDMF 預覽（Tools ▸ NDMF ▸ Preview 可開關）。"), EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button(new GUIContent(HT.T("自動設定"), HT.T("重新偵測臉部、頭髮、接收材質，並匯入原本的 FakeShadow 設定。")), GUILayout.Width(90))) AutoSetup(s);
            }
            GUILayout.Space(4f);

            // 1. Face
            MacaronGUI.Step(1, HT.T("臉部"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                var face = (Renderer)EditorGUILayout.ObjectField(HT.T("臉部 Renderer"), s.face, typeof(Renderer), true);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(s, "Face");
                    s.face = face;
                    s.selection.Clear();
                    EditorUtility.SetDirty(s);
                    HairUvWindow.RepaintIfOpen();
                }
                if (s.face == null) EditorGUILayout.HelpBox(HT.T("請指定臉部（通常是 Body 或 Face）。"), MessageType.Warning);
            }
            if (s.face == null) { serializedObject.ApplyModifiedProperties(); return; }
            GUILayout.Space(8f);
            EditorGUIUtility.labelWidth = MacaronGUI.WideLabels;

            // 2. Hair
            MacaronGUI.Step(2, HT.T("頭髮"), HT.T("瀏海、側髮等會擋住臉的頭髮。"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) DrawHairList(root);
            GUILayout.Space(8f);

            // 3. Sheer
            MacaronGUI.Step(3, HT.T("透髮"), HT.T("眼睛、眉毛透過瀏海顯示。"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                Toggle(ref s.sheerBangs, HT.T("啟用透髮"));
                if (s.sheerBangs) DrawSheer();
            }
            GUILayout.Space(8f);

            // 4. Fake shadow
            MacaronGUI.Step(4, HT.T("假影"), HT.T("瀏海投在臉上的影子；頭髮蓋住的地方不會畫，所以不會出現在頭髮上。"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var label = HT.T("啟用假影");
                    Toggle(ref s.castShadow, label, GUILayout.Width(EditorStyles.boldLabel.CalcSize(new GUIContent(label)).x + 24f));
                    GUILayout.FlexibleSpace();
                    DrawContactShadowButton();
                }
                if (s.castShadow) DrawFakeShadow();
                else if (s.sheerBangs && s.SelectedTriangleCount() > 0 && HasExistingFakeShadowMaterial())
                    EditorGUILayout.HelpBox(HT.T("頭髮上原本的 FakeShadow 會沿用它的顏色與方向，改用不會畫到頭髮上的方式繪製（瀏海不再覆寫它的 Stencil 值）。"), MessageType.Info);
            }
            EditorGUIUtility.labelWidth = 0f;

            serializedObject.ApplyModifiedProperties();
        }

        bool HasExistingFakeShadowMaterial()
        {
            if (s == null || s.hair == null) return false;
            for (int i = 0; i < s.hair.Count; i++)
            {
                var h = s.hair[i];
                if (h == null || h.renderer == null) continue;
                matScratch.Clear();
                h.renderer.GetSharedMaterials(matScratch);
                for (int m = 0; m < matScratch.Count; m++)
                {
                    if (HairBuilder.IsFakeShadowMaterial(matScratch[m]))
                    {
                        matScratch.Clear();
                        return true;
                    }
                }
            }
            matScratch.Clear();
            return false;
        }

        void Toggle(ref bool value, string label, params GUILayoutOption[] options)
        {
            EditorGUI.BeginChangeCheck();
            bool v = EditorGUILayout.ToggleLeft(label, value, EditorStyles.boldLabel, options);
            if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(s, label); value = v; EditorUtility.SetDirty(s); }
        }

        void Field<T>(string undo, ref T value, Func<T, T> draw)
        {
            EditorGUI.BeginChangeCheck();
            T v = draw(value);
            if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(s, undo); value = v; EditorUtility.SetDirty(s); }
        }

        static GUIContent C(string zh, string tipZh = null) { return new GUIContent(HT.T(zh), tipZh == null ? null : HT.T(tipZh)); }

        //------------------------------------------------------------------------------------------
        // Material swap animations

        string swapWarning;
        double swapCheckedAt = -100;

        void DrawPreviewPauseNotice()
        {
            if (MacaronHairPreviewPause.IsHairPreviewEnabled()) return;
            if (MacaronHairPreviewPause.HasActiveOwners)
            {
                string who = MacaronHairPreviewPause.ActiveOwnerSummary();
                EditorGUILayout.HelpBox(HT.F("Sheer Hair 預覽目前已由下列工具暫停：{0}。Play Mode 與上傳不受影響，關閉該工具視窗後會自動恢復。", who), MessageType.Info);
            }
            else
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(HT.T("NDMF 預覽目前停用了 Sheer Hair，Scene 中不會顯示效果（Play Mode 與上傳不受影響）。"), EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button(HT.T("重新啟用"), GUILayout.Width(84f), GUILayout.Height(22f)))
                    {
                        if (!MacaronHairPreviewPause.ForceEnablePreview(out Exception err) && err != null)
                            Debug.LogWarning("[lilMCR Sheer Hair] " + err.GetBaseException().Message);
                        SceneView.RepaintAll();
                        Repaint();
                    }
                }
            }
        }

        void DrawSwapWarning(Transform root)
        {
            if (Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup - swapCheckedAt > 5)
            {
                swapCheckedAt = EditorApplication.timeSinceStartup;
                swapWarning = FindSwapClips(root);
            }
            if (!string.IsNullOrEmpty(swapWarning))
                EditorGUILayout.HelpBox(HT.F("以下動畫會替換臉部／頭髮的材質，播放時透髮與假影會暫時失效：\n{0}", swapWarning), MessageType.Warning);
        }

        string FindSwapClips(Transform root)
        {
            var paths = new HashSet<string>();
            foreach (var r in HairInput.Renderers(s)) if (r != null) paths.Add(AnimationUtility.CalculateTransformPath(r.transform, root));
            if (paths.Count == 0) return null;
            var controllers = new HashSet<RuntimeAnimatorController>();
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                var type = c.GetType();
                if (type.Name == "VRCAvatarDescriptor")
                {
                    foreach (var fieldName in new[] { "baseAnimationLayers", "specialAnimationLayers" })
                    {
                        if (!(type.GetField(fieldName)?.GetValue(c) is Array layers)) continue;
                        foreach (var layer in layers)
                            if (layer?.GetType().GetField("animatorController")?.GetValue(layer) is RuntimeAnimatorController rc && rc != null) controllers.Add(rc);
                    }
                }
                else if (type.Name == "ModularAvatarMergeAnimator")
                {
                    if (type.GetField("animator")?.GetValue(c) is RuntimeAnimatorController rc && rc != null) controllers.Add(rc);
                }
                else if (c is Animator a && a.runtimeAnimatorController != null) controllers.Add(a.runtimeAnimatorController);
            }
            var hits = new List<string>();
            foreach (var clip in controllers.SelectMany(MacaronCore.CollectControllerClips).Distinct())
            {
                if (clip == null) continue;
                foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    if (!b.propertyName.StartsWith("m_Materials", StringComparison.Ordinal)) continue;
                    if (!paths.Contains(b.path) && !paths.Any(p => p.EndsWith("/" + b.path, StringComparison.Ordinal))) continue;
                    hits.Add(clip.name);
                    break;
                }
                if (hits.Count >= 8) break;
            }
            return hits.Count > 0 ? string.Join("、", hits) : null;
        }

        //------------------------------------------------------------------------------------------
        // Hair list (chip-like toggle rows, hover highlights the mesh in the Scene)

        void DrawHairList(Transform root)
        {
            if (cachedCandidates == null || cachedCandidatesRoot != root || cachedCandidatesFace != s.face)
            {
                cachedCandidates = Candidates(root, s.face);
                cachedCandidatesRoot = root;
                cachedCandidatesFace = s.face;
            }
            var candidates = new List<Renderer>(cachedCandidates);
            foreach (var h in s.hair) if (h?.renderer != null && !candidates.Contains(h.renderer)) candidates.Insert(0, h.renderer);

            EditorGUILayout.LabelField(HT.T("點一下加入／移除。滑鼠移到按鈕上會在 Scene 標示該網格。"), EditorStyles.wordWrappedMiniLabel);
            Renderer hovered = null;
            var old = GUI.backgroundColor;
            foreach (var r in candidates)
            {
                var entry = s.hair.FirstOrDefault(h => h?.renderer == r);
                bool on = entry != null;
                var rect = EditorGUILayout.GetControlRect(false, 20f);
                GUI.backgroundColor = on ? MacaronGUI.Accent : old;
                var style = new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft, fontStyle = on ? FontStyle.Bold : FontStyle.Normal };
                if (GUI.Button(rect, (on ? "✔  " : "     ") + r.name, style))
                {
                    Undo.RecordObject(s, "Hair");
                    if (on) s.hair.Remove(entry); else s.hair.Add(new HairTarget { renderer = r, slots = -1 });
                    EditorUtility.SetDirty(s);
                }
                GUI.backgroundColor = old;
                if (rect.Contains(Event.current.mousePosition)) hovered = r;

                if (on)
                {
                    // A saved mask can become empty after swapping meshes. Keep even the
                    // last usable slot selectable so it can be repaired in place.
                    matScratch.Clear();
                    r.GetSharedMaterials(matScratch);
                    var mats = new Material[matScratch.Count];
                    for (int k = 0; k < matScratch.Count; k++) mats[k] = UnwrapMat(matScratch[k]);
                    var state = new RendererState(HairBuilder.GetMesh(r), mats);
                    bool selectedSlot = false;
                    using (new EditorGUI.IndentLevelScope())
                    {
                        for (int i = 0; i < mats.Length && i < 32; i++)
                        {
                            if (!HairBuildValidation.UsableSlot(state, i)) continue;
                            bool has = entry.Has(i);
                            bool v = EditorGUILayout.ToggleLeft(i + ": " + (mats[i] ? mats[i].name : HT.T("（空）")), has);
                            selectedSlot |= v;
                            if (v != has) { Undo.RecordObject(s, "Hair slot"); entry.slots = v ? entry.slots | (1 << i) : entry.slots & ~(1 << i); EditorUtility.SetDirty(s); }
                        }
                    }
                    if (!selectedSlot) EditorGUILayout.HelpBox(HT.F("已略過「{0}」，沒有勾選可用的頭髮材質槽。", r.name), MessageType.Warning);
                }
            }
            if (hovered != hoverRenderer) { hoverRenderer = hovered; SceneView.RepaintAll(); }
            if (Event.current.type == EventType.MouseMove) Repaint();

            GUILayout.Space(2f);
            using (new EditorGUILayout.HorizontalScope())
            {
                bool picking = mode == Mode.PickHair;
                GUI.backgroundColor = picking ? MacaronGUI.Accent : old;
                bool p = GUILayout.Toggle(picking, HT.T(picking ? "Scene 點選中…（再按一次結束）" : "在 Scene 點選頭髮"), "Button", GUILayout.Height(22f));
                GUI.backgroundColor = old;
                if (p != picking) SetPicking(p);
                if (GUILayout.Button(HT.T("清空"), GUILayout.Width(60), GUILayout.Height(22f))) { Undo.RecordObject(s, "Hair"); s.hair.Clear(); EditorUtility.SetDirty(s); addError = null; }
            }

            // Manual add: any mesh of this avatar, for hair the detection misses.
            var added = (Renderer)EditorGUILayout.ObjectField(
                new GUIContent(HT.T("追加網格"), HT.T("把這個角色底下的網格拖進來，加入頭髮清單（偵測不到的頭髮可用這個方式加入）。")),
                null, typeof(Renderer), true);
            if (added != null) addError = AddHairManually(root, added);
            if (!string.IsNullOrEmpty(addError)) EditorGUILayout.HelpBox(addError, MessageType.Warning);

            if (s.hair.Count == 0) EditorGUILayout.HelpBox(HT.T("請至少選擇一個頭髮。"), MessageType.Warning);
        }

        string addError;

        string AddHairManually(Transform root, Renderer r)
        {
            if (r == s.face) return HT.T("臉部 Renderer 不能加入頭髮清單。");
            if (!(r is SkinnedMeshRenderer || r is MeshRenderer) || HairBuilder.GetMesh(r) == null || EditorUtility.IsPersistent(r)
                || (r.transform != root && !r.transform.IsChildOf(root)))
                return HT.T("只能加入這個角色底下、有網格的 Skinned Mesh Renderer 或 Mesh Renderer。");
            if (s.hair.Any(h => h?.renderer == r)) return null;
            Undo.RecordObject(s, "Hair");
            s.hair.Add(new HairTarget { renderer = r, slots = -1 });
            EditorUtility.SetDirty(s);
            return null;
        }

        bool AnyMacaronMaterialOnFaceOrHair()
        {
            if (s.face != null)
            {
                matScratch.Clear();
                s.face.GetSharedMaterials(matScratch);
                for (int i = 0; i < matScratch.Count; i++)
                {
                    var m = UnwrapMat(matScratch[i]);
                    if (m != null && m.HasProperty("_MCR_Active")) return true;
                }
            }
            if (s.hair != null)
            {
                for (int h = 0; h < s.hair.Count; h++)
                {
                    var hr = s.hair[h]?.renderer;
                    if (hr == null) continue;
                    matScratch.Clear();
                    hr.GetSharedMaterials(matScratch);
                    for (int i = 0; i < matScratch.Count; i++)
                    {
                        var m = UnwrapMat(matScratch[i]);
                        if (m != null && m.HasProperty("_MCR_Active")) return true;
                    }
                }
            }
            return false;
        }

        //------------------------------------------------------------------------------------------
        // Sheer

        void DrawSheer()
        {
            var c = Cache();
            int count = s.SelectedTriangleCount();
            EditorGUILayout.LabelField(HT.T("透出區域"), EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField(count > 0 ? HT.F("已選 {0} 個三角面（橘色）", count) : HT.T("尚未選取眼睛／眉毛。"),
                count > 0 ? EditorStyles.label : EditorStyles.boldLabel);
            if (GUILayout.Button(HT.T("UV 選取…"), GUILayout.Height(26f))) HairUvWindow.Open(s);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (c != null && GUILayout.Button(HT.T("選取眼睛類材質"))) SelectEyeMaterials(c);
                if (GUILayout.Button(HT.T("清除選取"))) { Undo.RecordObject(s, "Clear"); s.selection.Clear(); EditorUtility.SetDirty(s); SceneView.RepaintAll(); HairUvWindow.RepaintIfOpen(); }
            }

            GUILayout.Space(4f);
            Field("Opacity", ref s.hairOpacity, v => EditorGUILayout.Slider(C("瀏海不透明度", "眼睛前方的頭髮保留多少。0＝完全透出眼睛，1＝不透。"), v, 0f, 1f));
            if (AnyMacaronMaterialOnFaceOrHair())
                Field("Area", ref s.areaOcclusionOff, v => EditorGUILayout.Toggle(C("透出區域關閉 lilMCR 遮蔽", "瀏海在深度貼圖裡蓋住眼睛，lilMCR 的 AO／接觸影會把透出的眼睛壓暗，並在半透明瀏海上留下方塊點。開啟後選取區域與其上的半透明瀏海不計算 lilMCR 遮蔽。"), v));
            Field("Follow fade", ref s.followFade, v => EditorGUILayout.Toggle(C("跟隨眉眼的淡出", "眉毛、睫毛本身變透明的地方（例如用 Edge Fade 淡出的邊緣），瀏海也漸漸恢復成不透明，不會露出一圈皮膚亮邊。"), v));
            Field("Fade", ref s.angleFade, v => EditorGUILayout.Toggle(C("側面淡出", "從側面／上下看時漸漸恢復成不透明的頭髮。"), v));
            if (s.angleFade)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    float a = s.fadeStart, b = s.fadeEnd;
                    EditorGUI.BeginChangeCheck();
                    EditorGUILayout.MinMaxSlider(new GUIContent(HT.T("淡出角度") + "  " + a.ToString("0") + "° → " + b.ToString("0") + "°"), ref a, ref b, 0f, 90f);
                    if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(s, "Fade"); s.fadeStart = Mathf.Round(a); s.fadeEnd = Mathf.Max(Mathf.Round(b), s.fadeStart + 1); EditorUtility.SetDirty(s); }
                }
            }
        }

        void SelectEyeMaterials(FaceMeshCache c)
        {
            string[] words = { "eye", "iris", "pupil", "hitomi", "瞳", "目", "眼", "brow", "mayu", "眉", "lash", "matsuge", "まつげ", "睫" };
            matScratch.Clear();
            s.face.GetSharedMaterials(matScratch);
            Undo.RecordObject(s, "Select eyes");
            int found = 0;
            for (int i = 0; i < c.triangles.Length && i < matScratch.Count; i++)
            {
                var um = UnwrapMat(matScratch[i]);
                if (um == null) continue;
                string n = um.name.ToLowerInvariant();
                if (!words.Any(w => n.Contains(w))) continue;
                int count = c.triangles[i].Length / 3;
                SelectionUtil.Store(s, i, count, new HashSet<int>(Enumerable.Range(0, count)));
                found++;
            }
            EditorUtility.SetDirty(s);
            SceneView.RepaintAll();
            HairUvWindow.RepaintIfOpen();
            if (found == 0) EditorUtility.DisplayDialog("lilMCR Sheer Hair", HT.T("臉部沒有名稱像眼睛／眉毛的材質。請用「UV 選取…」選取。"), HT.T("確定"));
        }

        //------------------------------------------------------------------------------------------
        // Fake shadow

        // lilMCR contact shadow of the receiving face materials (non-destructive: only the build copies change).
        void DrawContactShadowButton()
        {
            matScratch.Clear();
            s.face.GetSharedMaterials(matScratch);
            bool any = false;
            for (int i = 0; i < matScratch.Count && i < 32; i++)
            {
                var um = UnwrapMat(matScratch[i]);
                if (s.IsReceiver(i) && um != null && um.HasProperty("_MCR_ShadowEnable")) any = true;
            }
            if (!any) return;
            var old = GUI.backgroundColor;
            if (s.receiverContactShadowOff) GUI.backgroundColor = MacaronGUI.Accent;
            var label = new GUIContent(HT.T(s.receiverContactShadowOff ? "接觸影：已關閉" : "關閉接觸影"),
                HT.T("關閉接收假影的臉部材質的 lilMCR 接觸影，避免和假影重疊變得太黑。只在建置時套用，不會修改原本的材質；再按一次恢復。"));
            if (GUILayout.Button(label, GUILayout.Width(130)))
            {
                Undo.RecordObject(s, "Contact shadow");
                s.receiverContactShadowOff = !s.receiverContactShadowOff;
                EditorUtility.SetDirty(s);
            }
            GUI.backgroundColor = old;
        }

        void DrawFakeShadow()
        {
            matScratch.Clear();
            s.face.GetSharedMaterials(matScratch);
            EditorGUILayout.LabelField(HT.T("接收假影的臉部材質"), EditorStyles.miniBoldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                for (int i = 0; i < matScratch.Count && i < 32; i++)
                {
                    var um = UnwrapMat(matScratch[i]);
                    bool has = s.IsReceiver(i);
                    bool v = EditorGUILayout.ToggleLeft(i + ": " + (um ? um.name : HT.T("（空）")), has);
                    if (v != has) { Undo.RecordObject(s, "Receiver"); s.receiverSlots = v ? s.receiverSlots | (1 << i) : s.receiverSlots & ~(1 << i); EditorUtility.SetDirty(s); }
                }
            }
            GUILayout.Space(2f);
            Field("Color", ref s.shadowTint, v => EditorGUILayout.ColorField(C("影子顏色", "乘在臉上的顏色；Alpha＝強度。"), v));
            Field("Texture", ref s.shadowTexture, v => (Texture)EditorGUILayout.ObjectField(C("影子顏色貼圖", "依頭髮 UV 乘上的顏色，與 lilToon FakeShadow 的主貼圖相同（可空）。"), v, typeof(Texture), false, GUILayout.Height(EditorGUIUtility.singleLineHeight)));
            Field("Direction", ref s.shadowDirection, v => EditorGUILayout.Vector3Field(C("方向", "加在光源方向上的偏移（與 lilToon FakeShadow 的「向き」相同）。"), v));
            Field("Offset", ref s.shadowOffset, v => EditorGUILayout.Slider(C("距離 (m)", "影子離開頭髮的距離。"), v, 0f, 0.03f));
            Field("Alpha", ref s.shadowUseHairAlpha, v => EditorGUILayout.Toggle(C("依頭髮透明度裁切", "髮片／透明頭髮只投出髮絲形狀，不會投出四邊形。"), v));
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(HT.T("原本的 lilToon FakeShadow 材質會自動移除，由此取代。"), EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button(HT.T("從現有 FakeShadow 匯入"), MacaronGUI.FitWidth(HT.T("從現有 FakeShadow 匯入"), GUI.skin.button, 170f))) { Undo.RecordObject(s, "Import"); ImportFakeShadow(s, true); EditorUtility.SetDirty(s); }
            }
        }

        //------------------------------------------------------------------------------------------
        // Scene view


        // Hair picking runs in SceneView.beforeSceneGui: the click is taken before the Scene view's own selection
        // (and NDMF's proxy selection redirect) can see it. Meshes are baked once when picking starts.
        static HairInspector picker;
        readonly List<KeyValuePair<Renderer, FaceMeshCache>> pickMeshes = new List<KeyValuePair<Renderer, FaceMeshCache>>();
        Renderer pickHover;

        void SetPicking(bool on)
        {
            if (picker != null && picker != this) picker.SetPicking(false);
            SceneView.beforeSceneGui -= BeforeSceneGui;
            foreach (var kv in pickMeshes) kv.Value.Dispose();
            pickMeshes.Clear();
            pickHover = null;
            if (on && s != null)
            {
                picker = this;
                mode = Mode.PickHair;
                var root = HairBuilder.FindAvatarRoot(s.transform);
                foreach (var r in root.GetComponentsInChildren<Renderer>())
                {
                    if (r == s.face || !(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                    var targetRenderer = liltoon_MCR.MacaronCore.ResolvePreviewRenderer(r) ?? r;
                    var mesh = HairBuilder.GetMesh(targetRenderer) ?? HairBuilder.GetMesh(r);
                    if (mesh == null) continue;
                    var c = FaceMeshCache.CreateLight(mesh);
                    c.Bake(r);
                    pickMeshes.Add(new KeyValuePair<Renderer, FaceMeshCache>(r, c));
                }
                SceneView.beforeSceneGui += BeforeSceneGui;
            }
            else
            {
                if (picker == this) picker = null;
                mode = Mode.None;
            }
            SceneView.RepaintAll();
            Repaint();
        }

        Renderer PickAt(Vector2 mouse)
        {
            var ray = HandleUtility.GUIPointToWorldRay(mouse);
            Renderer best = null;
            float bestDist = float.MaxValue;
            foreach (var kv in pickMeshes)
            {
                if (kv.Key == null) continue;
                kv.Value.RefreshIfNeeded(kv.Key);
                if (!kv.Value.HasWorldBounds || !kv.Value.WorldBounds.IntersectRay(ray)) continue;
                if (kv.Value.Raycast(ray, out _, out _, out var p))
                {
                    float d = Vector3.Distance(ray.origin, p);
                    if (d < bestDist) { bestDist = d; best = kv.Key; }
                }
            }
            return best;
        }

        static void BeforeSceneGui(SceneView view)
        {
            var p = picker;
            if (p == null || p.s == null || mode != Mode.PickHair) { SceneView.beforeSceneGui -= BeforeSceneGui; return; }
            var e = Event.current;
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            if (e.alt) return;   // keep orbiting
            if (e.type == EventType.MouseMove)
            {
                var h = p.PickAt(e.mousePosition);
                if (h != p.pickHover) { p.pickHover = h; view.Repaint(); }
                return;
            }
            if (e.button != 0) return;
            if (e.type == EventType.MouseDown)
            {
                var hit = p.PickAt(e.mousePosition);
                if (hit != null)
                {
                    Undo.RecordObject(p.s, "Pick hair");
                    var entry = p.s.hair.FirstOrDefault(h => h?.renderer == hit);
                    if (entry != null) p.s.hair.Remove(entry); else p.s.hair.Add(new HairTarget { renderer = hit, slots = -1 });
                    EditorUtility.SetDirty(p.s);
                    p.Repaint();
                    view.Repaint();
                }
                e.Use();
            }
            else if (e.type == EventType.MouseUp || e.type == EventType.MouseDrag) e.Use();
        }

        // Hooked to the Scene view directly so the highlights also show while Gizmos are turned off.
        void DrawScene(SceneView view)
        {
            if (s == null || s.face == null || view == null || view.camera == null) return;
            var e = Event.current;
            if (e.type != EventType.Repaint) return;
            Handles.SetCamera(view.camera);
            drawCamera = view.camera;
            if (hoverRenderer != null) DrawRendererOverlay(hoverRenderer, new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.4f));
            if (mode == Mode.PickHair && picker == this)
            {
                foreach (var kv in pickMeshes)
                {
                    if (kv.Key == null) continue;
                    bool isSelected = s.hair.Any(h => h?.renderer == kv.Key);
                    bool isHovered = kv.Key == pickHover;
                    if (!isSelected && !isHovered) continue;
                    kv.Value.RefreshIfNeeded(kv.Key);
                    if (isSelected) DrawCached(kv.Value, new Color(MacaronGUI.Mint.r, MacaronGUI.Mint.g, MacaronGUI.Mint.b, 0.3f));
                    if (isHovered) DrawCached(kv.Value, new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.45f));
                }
            }
        }

        static Camera drawCamera;

        static void DrawCached(FaceMeshCache c, Color color)
        {
            for (int sub = 0; sub < c.triangles.Length; sub++) DrawTriangles(c, sub, color);
        }

        static void DrawTriangles(FaceMeshCache c, int sub, Color color)
        {
            if (c.world == null || c.triangles == null || sub < 0 || sub >= c.triangles.Length) return;
            var idx = c.triangles[sub];
            if (idx == null || idx.Length < 3) return;
            int end = idx.Length - idx.Length % 3;
            HairUvWindow.OverlayMaterial().SetPass(0);
            GL.PushMatrix();
            if (drawCamera != null)
            {
                GL.LoadProjectionMatrix(drawCamera.projectionMatrix);
                GL.modelview = drawCamera.worldToCameraMatrix;
            }
            GL.Begin(GL.TRIANGLES);
            GL.Color(color);
            for (int i = 0; i < end; i += 3)
            {
                GL.Vertex(c.world[idx[i]]);
                GL.Vertex(c.world[idx[i + 1]]);
                GL.Vertex(c.world[idx[i + 2]]);
            }
            GL.End();
            GL.PopMatrix();
        }

        void DrawRendererOverlay(Renderer r, Color color)
        {
            if (r == null) return;
            var targetRenderer = liltoon_MCR.MacaronCore.ResolvePreviewRenderer(r) ?? r;
            var mesh = HairBuilder.GetMesh(targetRenderer) ?? HairBuilder.GetMesh(r);
            if (mesh == null) return;
            if (hoverCache == null || hoverCacheRenderer != r)
            {
                hoverCache?.Dispose();
                hoverCache = FaceMeshCache.CreateLight(mesh);
                hoverCacheRenderer = r;
            }
            hoverCache.RefreshIfNeeded(r);
            if (hoverCache.world == null) return;
            for (int sub = 0; sub < hoverCache.triangles.Length; sub++) DrawTriangles(hoverCache, sub, color);
        }
    }
}
