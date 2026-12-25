using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    public class CCWindow : EditorWindow
    {
        const string MenuPath = MacaronCore.MenuRoot + "Color Changer 色替え";
        const string PreviewPref = "lilMCR.ColorChanger.Preview";

        [MenuItem(MenuPath, false, 45)]
        static void Open()
        {
            var w = GetWindow<CCWindow>();
            w.minSize = new Vector2(460, 560);
            if(w.target == null && Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject))
                w.SetTarget(Selection.activeGameObject);
            w.Show();
        }

        public static void OpenFor(GameObject go)
        {
            var w = GetWindow<CCWindow>();
            w.minSize = new Vector2(460, 560);
            if(w.target != go) w.SetTarget(go);
            w.Show();
            w.Focus();
        }

        [SerializeField] GameObject target;
        [SerializeField] int tab;
        [SerializeField] int source;
        [SerializeField] int category;
        [SerializeField] int genMode;
        [SerializeField] int librarySort;
        [SerializeField] Vector2 scroll;
        [SerializeField] Color pickMain = new Color(0.55f, 0.62f, 0.86f);
        [SerializeField] string saveName = "";
        // An unsaved draft survives script reloads (it lives on a hidden object that is rebuilt on enable).
        [SerializeField] string draftJson;
        [SerializeField] bool draftJsonInitialized;

        // Keep inactive targets as data, not extra hidden objects or live preview sessions.
        [Serializable]
        sealed class TargetDraft
        {
            public GameObject owner;
            public string json;
            public bool initialized;
        }
        [SerializeField] List<TargetDraft> parkedDrafts = new List<TargetDraft>();

        CCSession session;
        MacaronColorChanger working;
        GameObject draftHolder;
        bool analyzed;
        bool draftInitialized;

        static bool s_stylesProSkin;
        static bool s_stylesReady;
        static GUIStyle s_sceneHintStyle;
        static GUIStyle s_matRowStyle;
        static GUIStyle s_matRowBoldStyle;
        static GUIStyle s_effectHeaderStyle;
        static GUIStyle s_effectHeaderMutedStyle;
        static GUIStyle s_removeLinkStyle;
        static GUIStyle s_stripEndLeftStyle;
        static GUIStyle s_stripEndRightStyle;
        static GUIStyle s_chipAccentStyle;
        static GUIStyle s_chipMutedStyle;

        static void EnsureStyles()
        {
            if(s_stylesReady && s_stylesProSkin == EditorGUIUtility.isProSkin && s_sceneHintStyle != null) return;
            s_stylesReady = false;
            s_stylesProSkin = EditorGUIUtility.isProSkin;
            s_sceneHintStyle = new GUIStyle(EditorStyles.boldLabel);
            s_sceneHintStyle.normal.textColor = Color.white;
            s_matRowStyle = new GUIStyle(EditorStyles.label) { fontStyle = FontStyle.Normal, clipping = TextClipping.Clip };
            s_matRowBoldStyle = new GUIStyle(EditorStyles.label) { fontStyle = FontStyle.Bold, clipping = TextClipping.Clip };
            s_matRowBoldStyle.normal.textColor = new Color(1f, 0.6f, 0.75f);
            s_effectHeaderStyle = new GUIStyle(EditorStyles.boldLabel);
            s_effectHeaderMutedStyle = new GUIStyle(EditorStyles.boldLabel);
            s_effectHeaderMutedStyle.normal.textColor = CCUI.Muted;
            s_removeLinkStyle = new GUIStyle(EditorStyles.miniLabel);
            s_removeLinkStyle.normal.textColor = new Color(0.9f, 0.45f, 0.45f);
            s_stripEndLeftStyle = new GUIStyle(EditorStyles.miniLabel) { fontSize = 9 };
            s_stripEndLeftStyle.normal.textColor = CCUI.Muted;
            s_stripEndRightStyle = new GUIStyle(s_stripEndLeftStyle) { alignment = TextAnchor.UpperRight };
            s_chipAccentStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter, fontSize = 9 };
            s_chipAccentStyle.normal.textColor = MacaronGUI.Accent;
            s_chipMutedStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter, fontSize = 9 };
            s_chipMutedStyle.normal.textColor = CCUI.Muted;
            s_stylesReady = true;
        }
        bool regen;
        bool recovering;
        double lastRegen;
        string error;

        bool materialListOpen, showFamilies, partSwitchesOpen;
        readonly HashSet<CCGradient> openGradients = new HashSet<CCGradient>();
        List<CCPalette> photoPalettes, avatarPalettes, savedPalettes;
        List<CCCluster> photoColors;
        string pickedPhoto;
        string avatarNote;
        readonly System.Random rng = new System.Random();

        static string T(string s) { return CCText.T(s); }
        static string F(string s, params object[] a) { return CCText.F(s, a); }

        void OnEnable()
        {
            titleContent = new GUIContent("lilMCR · Color Changer");
            MacaronUndoHelper.Subscribe(OnUndo);
            EditorApplication.update += OnUpdate;
            AssemblyReloadEvents.beforeAssemblyReload += StoreDraft;
            CCPreview.ExternalChange += OnExternalChange;
            SceneView.duringSceneGui += OnPartOverlay;
            if(target != null)
            {
                SetTarget(target);
                if(!string.IsNullOrEmpty(draftJson) && IsDraft)
                {
                    try { EditorJsonUtility.FromJsonOverwrite(draftJson, working); draftInitialized = draftJsonInitialized; }
                    catch(Exception e) { Debug.LogException(e); }
                }
            }
            draftJson = null;
        }

        void OnExternalChange()
        {
            if(reanalyzePending) return;
            EditorApplication.delayCall += () =>
            {
                if(this == null || target == null || working == null || reanalyzePending) return;
                if(session != null) { session.Dispose(); session = null; }
                analyzed = false;
                Analyze();
                regen = true;
                ShowNotification(new GUIContent(T("材質已被其他工具變更，已重新解析")));
                Repaint();
            };
        }

        void OnDisable()
        {
            MacaronUndoHelper.Unsubscribe(OnUndo);
            EditorApplication.update -= OnUpdate;
            AssemblyReloadEvents.beforeAssemblyReload -= StoreDraft;
            CCPreview.ExternalChange -= OnExternalChange;
            SceneView.duringSceneGui -= OnPartOverlay;
            SceneView.duringSceneGui -= OnPartSceneGUI;
            if(picker == this) SetPicking(false);
            CCPreview.Stop();
            if(session != null) { session.Dispose(); session = null; }
            StoreDraft();
            DestroyDraft();
            ResumeSheerHair();
        }

        // The Sheer Hair NDMF preview conflicts with this window's color preview: it stays off while the window is
        // shown (shared with Photo Craft, so neither tool switches it back on while the other is still open).
        bool sheerHairWarned;
        void OnFocus() { PauseSheerHair(); if(session != null) session.ForgetSwitches(); }
        void OnBecameVisible() { PauseSheerHair(); }
        void OnBecameInvisible() { ResumeSheerHair(); }
        void PauseSheerHair()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) return;
            Exception e;
            if(!MacaronHairPreviewPause.Acquire(this, out e)) WarnSheerHair(e);
        }
        void ResumeSheerHair()
        {
            Exception e;
            if(!MacaronHairPreviewPause.Release(this, out e)) WarnSheerHair(e);
        }
        void WarnSheerHair(Exception e)
        {
            if(sheerHairWarned) return;
            sheerHairWarned = true;
            Debug.LogWarning("[lilMCR Color Changer] " + T("無法切換 Sheer Hair 預覽，請檢查 NDMF 設定。") + " " + e.GetBaseException().Message);
        }

        void StoreDraft()
        {
            if(!IsDraft) { draftJson = null; return; }
            draftJson = EditorJsonUtility.ToJson(working);
            draftJsonInitialized = draftInitialized;
        }

        string lastRules;
        string lastMeshKey;
        bool reanalyzePending;

        internal GameObject Target { get { return target; } }
        internal MacaronColorChanger WorkingComponent { get { return working; } }
        internal bool IsDraftWindow { get { return IsDraft; } }

        internal void RefreshAfterMeshEdit()
        {
            flashSlot = null;
            flashPart = -1;
            if(flashSlots.Count > 0) flashSlots.Clear();
            if(pickGroup != null && (working == null || working.partGroups == null || !working.partGroups.Contains(pickGroup)))
                SetPartPick(null);
            if(openGroup != null && (working == null || working.partGroups == null || !working.partGroups.Contains(openGroup)))
                openGroup = null;
            ScheduleReanalyze();
        }

        void ScheduleReanalyze()
        {
            if(reanalyzePending) return;
            reanalyzePending = true;
            EditorApplication.delayCall += () =>
            {
                reanalyzePending = false;
                if(this == null || target == null || working == null) return;
                CCMesh.FlushCache();
                if(analyzed)
                {
                    if(session != null) { session.Dispose(); session = null; }
                    analyzed = false;
                    Analyze();
                }
                else
                {
                    CCPreview.Stop();
                    if(session != null) { session.Dispose(); session = null; }
                }
                regen = true;
                Repaint();
                SceneView.RepaintAll();
            };
        }

        string lastWorkingJson;

        void OnUndo()
        {
            lastWorkingJson = null;
            if(target != null && working == null)
            {
                // "Apply" was undone: keep its settings in the window.
                TargetDraft undone = applied != null && applied.owner == target ? applied : null;
                SetTarget(target);
                if(undone != null && IsDraft)
                {
                    JsonUtility.FromJsonOverwrite(undone.json, working);
                    draftInitialized = true;
                }
                Analyze();
            }
            else if(target != null && IsDraft && MacaronColorChanger.FindFor(target) != null)
                SetTarget(target); // the component came back: edit it instead of adding a second one
            string rules = RulesKey();
            string meshes = MeshKey();
            bool rulesChanged = analyzed && lastRules != null && rules != lastRules;
            bool meshesChanged = analyzed && lastMeshKey != null && meshes != lastMeshKey;
            lastRules = rules;
            lastMeshKey = meshes;
            if(meshesChanged)
            {
                CCMesh.FlushCache();
                RefreshAfterMeshEdit();
            }
            else if(rulesChanged)
            {
                ScheduleReanalyze();
            }
            regen = true;
            Repaint();
        }

        string RulesKey()
        {
            if(working == null || working.materialRules == null) return "";
            return string.Join(";", working.materialRules.Where(r => r != null).Select(r => r.key + "=" + (int)r.category).ToArray());
        }

        string MeshKey()
        {
            if(target == null) return "";
            var sb = new System.Text.StringBuilder();
            foreach(Renderer r in target.GetComponentsInChildren<Renderer>(true))
            {
                if(!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
                if(CCMesh.IsEditorOnly(r, target.transform)) continue;
                Mesh m = CCMesh.SharedMesh(r);
                sb.Append(r.GetInstanceID()).Append(':').Append(m != null ? m.GetInstanceID() : 0).Append(';');
            }
            return sb.ToString();
        }

        static bool PreviewOn
        {
            get { return EditorPrefs.GetBool(PreviewPref, true); }
            set { EditorPrefs.SetBool(PreviewPref, value); }
        }

        void OnUpdate()
        {
            if(flashSlots.Count > 0)
            {
                if(EditorApplication.timeSinceStartup >= flashUntil) StopFlash();
                else SceneView.RepaintAll();
            }
            if(!regen || !analyzed || session == null) return;
            if(EditorApplication.timeSinceStartup - lastRegen < 0.06) return;
            regen = false;
            lastRegen = EditorApplication.timeSinceStartup;
            RefreshPreview();
        }

        void RefreshPreview()
        {
            if(session == null || !analyzed || working == null || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if(!PreviewOn) { CCPreview.Stop(); return; }
            CCSession.Result shown = CCPreview.Current;
            int textures = shown != null ? shown.textures.Count : 0;
            try
            {
                CCSession.Result r = session.Generate(working, shown, false);
                CCPreview.Show(session.slots.Select(s => s.renderer), r);
                error = null;
            }
            catch(Exception e)
            {
                // The preview that is shown has lost textures to the failed one.
                if(shown != null && shown.textures.Count != textures) CCPreview.Stop();
                error = e.Message;
                Debug.LogException(e);
            }
            Repaint();
        }

        void DestroyDraft()
        {
            if(draftHolder != null) DestroyImmediate(draftHolder);
            draftHolder = null;
        }

        void SetTarget(GameObject go)
        {
            lastWorkingJson = null;
            parkedDrafts.RemoveAll(d => d == null || d.owner == null || d.owner == target);
            if(target != null && IsDraft)
                parkedDrafts.Add(new TargetDraft { owner = target, json = JsonUtility.ToJson(working), initialized = draftInitialized });
            if(picker == this) SetPicking(false);
            if(pickGroup != null || openGroup != null) StopPartPicking();
            if(flashSlots.Count > 0) StopFlash();
            openGradients.Clear();
            CCPreview.Stop();
            if(session != null) { session.Dispose(); session = null; }
            analyzed = false;
            lastMeshKey = null;
            error = null;
            avatarPalettes = null; avatarNote = null;
            draftInitialized = false;
            if(go != null)
            {
                var own = go.GetComponent<MacaronColorChanger>();
                if(own != null && own.Scope != go) go = own.Scope;
            }
            target = go;
            DestroyDraft();
            working = null;
            if(go == null) return;
            TargetDraft previous = parkedDrafts.Find(d => d.owner == go);
            if(previous != null) parkedDrafts.Remove(previous);
            working = MacaronColorChanger.FindFor(go);
            if(working == null)
            {
                draftHolder = new GameObject("lilMCR Color Changer (draft)") { hideFlags = HideFlags.HideAndDontSave };
                working = draftHolder.AddComponent<MacaronColorChanger>();
                bool avatar = CCMaterials.IsAvatarRoot(go);
                working.outfit.enabled = false;
                working.hair.enabled = false;
                if(previous != null)
                {
                    JsonUtility.FromJsonOverwrite(previous.json, working);
                    draftInitialized = previous.initialized;
                }
                if(!avatar) tab = 0;
            }
            else Analyze();
        }

        bool IsDraft { get { return working != null && draftHolder != null && working.gameObject == draftHolder; } }

        void Analyze()
        {
            if(target == null || working == null) { analyzed = false; return; }
            CCPreview.Stop();
            if(session == null) session = new CCSession();
            try
            {
                EditorUtility.DisplayProgressBar("lilMCR Color Changer", T("解析中…"), 0.3f);
                session.Analyze(target, working);
                analyzed = true;
                lastRules = RulesKey();
                lastMeshKey = MeshKey();
                error = null;
                if(!session.HasOutfit && (session.FoundHair || session.HasEyes)) tab = 1;
                if(IsDraft && !draftInitialized)
                {
                    draftInitialized = true;
                    var hj = session.hairJobs.Where(j => j.category == CCCategory.Hair).OrderByDescending(j => j.meshArea).FirstOrDefault();
                    if(hj != null)
                    {
                        Color hc = CCMath.LabToSrgb(hj.reference);
                        working.hair.color = hc;
                        working.hair.earTailColor = hc;
                        foreach(var g in working.hair.gradients) g.colorA = hc;
                    }
                    var ej = session.eyeJobs.FirstOrDefault(j => j.iris != null);
                    if(ej != null)
                    {
                        Color ec = CCMath.LabToSrgb(ej.reference);
                        working.eyes.top = working.eyes.bottom = working.eyes.rightTop = working.eyes.rightBottom = ec;
                    }
                    if(session.FoundHair && !session.HasOutfit) working.hair.enabled = true;
                }
            }
            catch(Exception e)
            {
                analyzed = false;
                error = e.Message;
                Debug.LogException(e);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            lastWorkingJson = null;
            regen = true;
        }

        void OnGUI()
        {
            titleContent.text = "lilMCR · Color Changer";
            MacaronGUI.Banner("lilMCR · Color Changer", T("衣裝、頭髮、眼睛換色。上傳時才套用，不會修改原本的檔案。"));
            ML.LanguagePopup();

            if(Shader.Find(CCGpu.ShaderName) == null)
            {
                EditorGUILayout.HelpBox(T("找不到換色用的著色器，請重新匯入 lilMCR Color Changer。"), MessageType.Error);
                return;
            }

            if(target != null && working == null)
            {
                // Applied component was deleted or undone. Recover between two repaints: leaving in the middle of a layout logs an error.
                if(!recovering)
                {
                    recovering = true;
                    EditorApplication.delayCall += () =>
                    {
                        recovering = false;
                        if(this == null || target == null || working != null) return;
                        CCPreview.Stop();
                        SetTarget(target);
                        if(!analyzed) Analyze();
                        Repaint();
                    };
                }
                return;
            }

            EventType evType = Event.current != null ? Event.current.type : EventType.Ignore;
            bool mayEdit = evType != EventType.Layout && evType != EventType.Repaint
                && evType != EventType.MouseMove && evType != EventType.MouseEnterWindow
                && evType != EventType.MouseLeaveWindow && evType != EventType.Ignore;
            if(working != null && lastWorkingJson == null && analyzed)
                lastWorkingJson = EditorJsonUtility.ToJson(working);
            if(working != null && mayEdit) Undo.RecordObject(working, "lilMCR Color Changer");
            EditorGUI.BeginChangeCheck();

            if(target == null)
            {
                GUILayout.Space(6f);
                var dropped = CCUI.DropZone(T("把角色或衣裝拖到這裡"), T("放整個角色：衣裝、頭髮、眼睛都能換\n只放衣裝：只換衣裝"));
                if(dropped != null) { SetTarget(dropped); Analyze(); GUIUtility.ExitGUI(); }
                GUILayout.Space(6f);
                using(new EditorGUI.DisabledScope(Selection.activeGameObject == null || EditorUtility.IsPersistent(Selection.activeGameObject)))
                {
                    if(GUILayout.Button(Selection.activeGameObject != null ? F("使用目前選取的「{0}」", Selection.activeGameObject.name) : T("使用目前選取物件"), GUILayout.Height(26f)))
                    {
                        SetTarget(Selection.activeGameObject);
                        Analyze();
                        GUIUtility.ExitGUI();
                    }
                }
                EditorGUI.EndChangeCheck();
                return;
            }

            DrawTarget();
            if(!analyzed || session == null) { EditorGUI.EndChangeCheck(); return; }

            DrawTabs();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Space(4f);
            if(tab == 0) DrawOutfit(); else if(tab == 1) DrawHairEyes(); else DrawMeshes();
            DrawAdvancedMaterials();
            GUILayout.Space(6f);
            EditorGUILayout.EndScrollView();

            if(EditorGUI.EndChangeCheck() && working != null)
            {
                string json = EditorJsonUtility.ToJson(working);
                if(json != lastWorkingJson)
                {
                    lastWorkingJson = json;
                    EditorUtility.SetDirty(working);
                    if(!IsDraft) PrefabUtility.RecordPrefabInstancePropertyModifications(working);
                    regen = true;
                }
            }
            DrawFinish();
        }

        void DrawTarget()
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                var go = (GameObject)EditorGUILayout.ObjectField(target, typeof(GameObject), true);
                if(EditorGUI.EndChangeCheck())
                {
                    if(go != null && EditorUtility.IsPersistent(go)) { EditorUtility.DisplayDialog("lilMCR Color Changer", T("請放場景裡的物件，不是 Project 裡的 Prefab。"), "OK"); go = target; }
                    if(go != target) { SetTarget(go); if(go != null) Analyze(); GUIUtility.ExitGUI(); }
                }
                if(GUILayout.Button(new GUIContent(analyzed ? T("重新解析") : T("解析"), T("材質或模型改過之後，按這裡重新讀取")), EditorStyles.miniButton, GUILayout.Width(80f)))
                {
                    Analyze();
                    GUIUtility.ExitGUI();
                }
            }
            if(!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
            if(!analyzed || session == null)
            {
                if(MacaronGUI.BigButton(T("解析"), 32f)) { Analyze(); GUIUtility.ExitGUI(); }
                return;
            }

            using(new EditorGUILayout.HorizontalScope())
            {
                int outfit = session.materials.Count(m => m.category == CCCategory.Outfit);
                int hair = session.materials.Count(m => m.category == CCCategory.Hair || m.category == CCCategory.EarTail);
                int face = session.materials.Count(m => m.category == CCCategory.Eye || m.category == CCCategory.Lash || m.category == CCCategory.Brow);
                string found = F("找到 衣裝 {0}・頭髮 {1}・眼周 {2}", outfit, hair, face);
                bool on = PreviewOn && CCPreview.Active;
                CCUI.Status(on ? new Color(0.45f, 0.85f, 0.55f) : CCUI.Muted, (on ? T("預覽中") : PreviewOn ? T("尚未換色") : T("預覽已關閉")) + "　" + found);
                GUILayout.FlexibleSpace();
                if(GUILayout.Button(new GUIContent("↶", T("復原（Ctrl+Z）")), EditorStyles.miniButtonLeft, GUILayout.Width(24f))) EditorApplication.delayCall += () => { Undo.PerformUndo(); Repaint(); };
                if(GUILayout.Button(new GUIContent("↷", T("重做（Ctrl+Y）")), EditorStyles.miniButtonRight, GUILayout.Width(24f))) EditorApplication.delayCall += () => { Undo.PerformRedo(); Repaint(); };
                var cmp = new GUIContent(T("按住看原色"), T("按住時顯示原本的顏色，放開回到換色後"));
                using(new EditorGUI.DisabledScope(!CCPreview.Active))
                    CCUI.HoldToCompare(cmp, EditorStyles.miniButton.CalcSize(cmp).x + 12f);
                var pvc = new GUIContent(T("預覽"), T("在場景裡即時顯示換色結果"));
                bool pv = GUILayout.Toggle(PreviewOn, pvc, EditorStyles.miniButton, GUILayout.Width(EditorStyles.miniButton.CalcSize(pvc).x + 14f));
                if(pv != PreviewOn) { PreviewOn = pv; if(pv) regen = true; else CCPreview.Stop(); }
            }
            foreach(string w in session.warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            GUILayout.Space(4f);
        }

        void DrawAdvancedMaterials()
        {
            materialListOpen = MacaronGUI.InsetFoldout(materialListOpen, F("材質分類（{0}）", session.materials.Count));
            if(materialListOpen) DrawMaterialList();
        }

        static readonly string[] CategoryNames = { "衣裝", "頭髮", "耳朵・尾巴", "眼睛", "睫毛", "眉毛", "不變更" };

        void DrawMaterialList()
        {
            EditorGUILayout.LabelField(T("自動判斷不對的時候，在這裡改。改完會重新解析。點材質名稱會在場景中標示用到它的網格。"), EditorStyles.wordWrappedMiniLabel);
            DrawPickButton();
            bool changed = false;
            foreach(var m in session.materials)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    EnsureStyles();
                    bool hl = highlighted == m.material;
                    var style = hl ? s_matRowBoldStyle : s_matRowStyle;
                    if(GUILayout.Button(new GUIContent(m.material != null ? m.material.name : "-", T("點一下在場景中標示")), style, GUILayout.MinWidth(120f)))
                        Highlight(m.material);
                    GUILayout.Label(!m.supported ? T("不支援") : m.lilMCR ? "lilMCR" : "lilToon", EditorStyles.miniLabel, MacaronGUI.FitWidth(T("不支援"), EditorStyles.miniLabel, 52f));
                    using(new EditorGUI.DisabledScope(!m.supported))
                    {
                        string why = m.byEyeBones ? T("依據：網格在 LeftEye／RightEye 骨骼上")
                                   : string.IsNullOrEmpty(m.autoWhy) ? T("依據：名稱裡沒有線索，當作衣裝")
                                   : F("依據：名稱裡的「{0}」", m.autoWhy);
                        if(m.category != m.auto) why = F("手動設定（自動判斷是「{0}」）", T(CategoryNames[(int)m.auto])) + "\n" + why;
                        int sel = EditorGUILayout.Popup((int)m.category, CCText.TA(CategoryNames), GUILayout.Width(110f));
                        GUI.Label(GUILayoutUtility.GetLastRect(), new GUIContent("", why));
                        if(sel != (int)m.category)
                        {
                            SetRule(m, (CCCategory)sel);
                            changed = true;
                        }
                    }
                }
            }
            if(changed)
            {
                EditorUtility.SetDirty(working);
                EditorApplication.delayCall += () => { Analyze(); Repaint(); };
            }
        }

        Material highlighted;

        List<CCSlot> flashSlots = new List<CCSlot>();
        double flashUntil;
        const double FlashTime = 1.6;

        void Highlight(Material m)
        {
            var list = session.slots.Where(s => !s.boneEye && (s.material == m || CCPreview.OriginalOf(s.material) == m)).ToList();
            Flash(list, m);
        }

        void HighlightRenderer(Renderer r)
        {
            if(r == null) return;
            Flash(session.slots.Where(s => s.renderer == r && !s.boneEye).ToList(), null);
        }

        void Flash(List<CCSlot> list, Material m)
        {
            bool same = flashSlots.Count > 0 && EditorApplication.timeSinceStartup < flashUntil && list.Count == flashSlots.Count && list.All(flashSlots.Contains);
            if(same) { StopFlash(); return; }
            highlighted = m;
            flashSlots = list;
            flashUntil = EditorApplication.timeSinceStartup + FlashTime;
            SceneView.RepaintAll();
        }

        void StopFlash()
        {
            flashSlots = new List<CCSlot>();
            flashUntil = 0;
            highlighted = null;
            SceneView.RepaintAll();
            Repaint();
        }

        void DrawFlash()
        {
            if(flashSlots.Count == 0 || Event.current.type != EventType.Repaint) return;
            slotLines.Clear();
            foreach(var s in flashSlots)
            {
                Bounds _;
                Vector3[] pos = CCMesh.LivePositions(s, out _);
                if(pos == null) continue;
                for(int t = 0; t + 2 < s.triangles.Length && !slotLines.Full; t += 3)
                {
                    Vector3 a = pos[s.triangles[t]], b = pos[s.triangles[t + 1]], c = pos[s.triangles[t + 2]];
                    slotLines.AddTriangle(a, b, c);
                }
            }
            float k = Mathf.Clamp01((float)((flashUntil - EditorApplication.timeSinceStartup) / FlashTime));
            var z = Handles.zTest;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;
            Handles.color = new Color(0.35f, 0.9f, 1f, 0.2f + 0.7f * k);
            var lines = slotLines.Segments();
            if(lines.Length > 0) Handles.DrawLines(lines);
            Handles.zTest = z;
        }

        void StopPartPicking()
        {
            if(pickGroup != null) SetPartPick(null);
            openGroup = null;
            flashSlot = null; flashPart = -1;
            SceneView.RepaintAll();
        }

        static CCWindow picker;
        CCCategory? quickPick;

        void QuickPickButton(CCCategory cat)
        {
            bool on = picker == this && quickPick == cat;
            var c = GUI.backgroundColor;
            if(on) GUI.backgroundColor = new Color(1f, 0.6f, 0.75f);
            string label = on ? T("點選中（Esc）") : cat == CCCategory.Hair ? T("點選→頭髮") : T("點選→衣裝");
            var gc = new GUIContent((on ? "● " : "◎ ") + label,
                cat == CCCategory.Hair ? T("按下後在 Scene 點網格，那個材質就會設為頭髮（可以連續點，Esc 或再按一次結束）")
                                       : T("按下後在 Scene 點網格，那個材質就會設為衣裝（可以連續點，Esc 或再按一次結束）"));
            bool nOn = GUILayout.Toggle(on, gc, EditorStyles.miniButton, GUILayout.Width(EditorStyles.miniButton.CalcSize(gc).x + 12f), GUILayout.Height(20f));
            GUI.backgroundColor = c;
            if(nOn != on)
            {
                quickPick = nOn ? (CCCategory?)cat : null;
                SetPicking(nOn);
            }
        }

        void DrawPickButton()
        {
            bool on = picker == this && quickPick == null;
            var c = GUI.backgroundColor;
            if(on) GUI.backgroundColor = new Color(1f, 0.6f, 0.75f);
            bool nOn = GUILayout.Toggle(on, new GUIContent(on ? T("點選中…（在場景點網格，按 Esc 結束）") : T("從場景點選網格"),
                T("在 Scene 視窗點角色身上的部位，可以直接改那個材質的分類，或給那個網格個別換色")), "Button", GUILayout.Height(22f));
            GUI.backgroundColor = c;
            if(nOn != on) { quickPick = null; SetPicking(nOn); }
        }

        void SetPicking(bool on)
        {
            if(!on) quickPick = null;
            if(on && pickGroup != null) { pickGroup = null; SceneView.duringSceneGui -= OnPartSceneGUI; }
            SceneView.duringSceneGui -= OnSceneGUI;
            if(picker != null && picker != this) SceneView.duringSceneGui -= picker.OnSceneGUI;
            picker = on ? this : null;
            if(on) SceneView.duringSceneGui += OnSceneGUI;
            SceneView.RepaintAll();
        }

        void OnSceneGUI(SceneView sv)
        {
            if(picker != this || session == null || !analyzed) return;
            Event e = Event.current;
            Handles.BeginGUI();
            var box = new Rect(10f, 10f, 330f, 24f);
            EditorGUI.DrawRect(box, new Color(0f, 0f, 0f, 0.6f));
            string hint = quickPick == CCCategory.Hair ? T("Color Changer：點網格設為「頭髮」（Esc 結束）")
                        : quickPick == CCCategory.Outfit ? T("Color Changer：點網格設為「衣裝」（Esc 結束）")
                        : T("Color Changer：點網格來選擇（Esc 結束）");
            EnsureStyles();
            GUI.Label(new Rect(box.x + 8f, box.y + 4f, box.width, 18f), hint, s_sceneHintStyle);
            Handles.EndGUI();
            if(e.type == EventType.Layout) HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            if(e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { SetPicking(false); e.Use(); Repaint(); return; }
            if(e.type != EventType.MouseDown || e.button != 0 || e.alt) return;
            int matIndex;
            GameObject go = MacaronCore.ResolveOriginalObject(HandleUtility.PickGameObject(e.mousePosition, out matIndex));
            Renderer rd = go != null ? go.GetComponent<Renderer>() : null;
            CCSlot slot = rd != null ? session.slots.FirstOrDefault(s => s.renderer == rd && s.submesh == matIndex) ?? session.slots.FirstOrDefault(s => s.renderer == rd) : null;
            e.Use();
            if(slot == null) { ShowNotification(new GUIContent(T("這個物件不在換色對象裡"))); return; }
            Selection.activeGameObject = rd.gameObject;
            Material orig = CCPreview.OriginalOf(slot.material);
            CCMaterialEntry entry = session.materials.FirstOrDefault(m => m.material == orig || m.key == CCMaterials.Key(orig));
            if(quickPick.HasValue)
            {
                if(entry == null || !entry.supported) { ShowNotification(new GUIContent(T("這個材質不是 lilToon／lilMCR，無法換色"))); return; }
                CCCategory qc = quickPick.Value;
                if(entry.category != qc)
                {
                    Undo.RecordObject(working, "Category");
                    SetRule(entry, qc);
                    EditorUtility.SetDirty(working);
                    if(qc == CCCategory.Outfit) working.outfit.enabled = true; else working.hair.enabled = true;
                    EditorApplication.delayCall += () => { Analyze(); regen = true; Repaint(); };
                }
                ShowNotification(new GUIContent(F(qc == CCCategory.Hair ? "「{0}」設為頭髮" : "「{0}」設為衣裝", orig != null ? orig.name : rd.name)));
                highlighted = orig;
                Repaint();
                return;
            }
            var menu = new GenericMenu();
            menu.AddDisabledItem(new GUIContent(rd.name + " / " + (orig != null ? orig.name : "-")));
            menu.AddSeparator("");
            if(entry != null && entry.supported)
            {
                string[] cats = CCText.TA(CategoryNames);
                for(int i = 0; i < cats.Length; i++)
                {
                    int ci = i;
                    menu.AddItem(new GUIContent(T("材質分類") + "/" + cats[i]), (int)entry.category == i, () =>
                    {
                        Undo.RecordObject(working, "Category");
                        SetRule(entry, (CCCategory)ci);
                        EditorUtility.SetDirty(working);
                        EditorApplication.delayCall += () => { Analyze(); regen = true; Repaint(); };
                    });
                }
            }
            menu.AddItem(new GUIContent(T("個別換色：整個網格")), false, () => AddMeshColor(slot, true));
            if(rd.sharedMaterials.Length > 1)
                menu.AddItem(new GUIContent(T("個別換色：只有這個材質")), false, () => AddMeshColor(slot, false));
            if(entry != null) menu.AddItem(new GUIContent(T("在清單中標示這個材質")), false, () => { materialListOpen = true; highlighted = orig; Repaint(); });
            menu.ShowAsContext();
        }

        void AddMeshColor(CCSlot slot, bool wholeMesh)
        {
            Undo.RecordObject(working, "Part group");
            var g = NewGroup(Category(slot) == CCCategory.Hair);
            foreach(var s in session.slots.Where(x => x.renderer == slot.renderer && !x.boneEye && (wholeMesh || x.submesh == slot.submesh)))
                AddAllParts(g, s);
            tab = g.hair ? 1 : 2;
            if(g.hair) showHairParts = true;
            EditorUtility.SetDirty(working);
            regen = true;
            Repaint();
        }

        CCCategory Category(CCSlot s) { return session.Category(CCPreview.OriginalOf(s.material)); }

        CCPartGroup openGroup;
        CCPartGroup pickGroup;
        CCSlot flashSlot; int flashPart = -1;
        bool showHairParts;

        CCPartGroup NewGroup(bool hair)
        {
            if(working.partGroups == null) working.partGroups = new List<CCPartGroup>();
            int n = working.partGroups.Count(x => x != null && x.hair == hair) + 1;
            Color start = hair ? working.hair.pop : new Color(0.95f, 0.55f, 0.70f, 1f);
            var g = new CCPartGroup { hair = hair, color = start, colorB = Color.Lerp(start, Color.white, 0.5f), label = hair ? F("挑染 {0}", n) : F("組 {0}", n) };
            working.partGroups.Add(g);
            openGroup = g;
            return g;
        }

        static HashSet<int> PartIds(CCPartGroup g, CCSlot s) =>
            new HashSet<int>(g.parts.Where(p => p.path == s.partPath && p.submesh == s.submesh).Select(p => p.part));

        static void AddAllParts(CCPartGroup g, CCSlot s, HashSet<int> have = null)
        {
            if(CCMesh.IslandCount(s) == 0) return;
            if(have == null) have = PartIds(g, s);
            foreach(int id in s.islandIds)
                if(have.Add(id))
                    g.parts.Add(new CCPartRef { path = s.partPath, submesh = s.submesh, part = id });
        }

        void DrawPartGroups(bool hair)
        {
            if(working.partGroups == null) working.partGroups = new List<CCPartGroup>();
            CCPartGroup remove = null;
            foreach(var g in working.partGroups.Where(x => x != null && x.hair == hair).ToList())
            {
                bool open = openGroup == g;
                bool picking = pickGroup == g;
                using(new EditorGUILayout.HorizontalScope())
                {
                    g.enabled = EditorGUILayout.Toggle(g.enabled, GUILayout.Width(16f));
                    Rect sw = GUILayoutUtility.GetRect(30f, 18f, GUILayout.Width(30f));
                    if(g.gradient)
                    {
                        EditorGUI.DrawRect(new Rect(sw.x, sw.y, sw.width, sw.height / 2f), g.color);
                        EditorGUI.DrawRect(new Rect(sw.x, sw.y + sw.height / 2f, sw.width, sw.height / 2f), g.colorB);
                    }
                    else EditorGUI.DrawRect(sw, g.color);
                    string name = (string.IsNullOrEmpty(g.label) ? T(g.hair ? "挑染" : "組") : g.label) + "　" + F("{0} 個部分", g.parts.Count);
                    if(GUILayout.Button((open ? "▼ " : "▶ ") + name, EditorStyles.label))
                    {
                        if(open) StopPartPicking();
                        else { if(pickGroup != null && pickGroup != g) SetPartPick(null); openGroup = g; }
                        SceneView.RepaintAll();
                    }
                    var c = GUI.backgroundColor;
                    if(picking) GUI.backgroundColor = new Color(1f, 0.6f, 0.75f);
                    var pc = new GUIContent(picking ? T("● 點選中") : T("◎ 點選部分"),
                        T("按下後在 Scene 點想要的部分加入／移出這個分組（Shift＋點：整個網格）。Esc 或再按一次結束"));
                    bool np = GUILayout.Toggle(picking, pc, EditorStyles.miniButton, GUILayout.Width(EditorStyles.miniButton.CalcSize(pc).x + 12f));
                    GUI.backgroundColor = c;
                    if(np != picking) SetPartPick(np ? g : null);
                    if(GUILayout.Button(new GUIContent("✕", T("刪除")), EditorStyles.miniButton, GUILayout.Width(24f))) remove = g;
                }
                if(!open) continue;
                EditorGUI.indentLevel++;
                g.label = EditorGUILayout.TextField(T("名稱"), g.label);
                g.onTop = EditorGUILayout.ToggleLeft(new GUIContent(g.hair ? T("疊在頭髮換色之上") : T("疊在衣裝換色之上"),
                    T("關（預設）：從原本的顏色直接換成這個顏色，不受衣裝／頭髮分頁的設定影響。\n開：以衣裝／頭髮換色後的結果為底再換色。")), g.onTop);
                DrawMeshColorBody(g);
                foreach(var m in g.parts.GroupBy(x => x.path + "\n" + x.submesh).ToList())
                {
                    var f = m.First();
                    var slot = session.slots.FirstOrDefault(x => x.partPath == f.path && x.submesh == f.submesh);
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(EditorGUI.indentLevel * 12f);
                        string mesh = slot != null ? SlotLabel(slot) : f.path + T("（找不到）");
                        if(GUILayout.Button(F("{0}：{1} 個部分", mesh, m.Count()), EditorStyles.miniLabel) && slot != null) HighlightRenderer(slot.renderer);
                        if(GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(24f)))
                        {
                            g.parts.RemoveAll(x => x.path == f.path && x.submesh == f.submesh);
                            GUI.changed = true;
                        }
                    }
                }
                if(g.parts.Count == 0) EditorGUILayout.LabelField(T("還沒有選任何部分：按「◎ 點選部分」再到 Scene 點。"), EditorStyles.wordWrappedMiniLabel);
                EditorGUI.indentLevel--;
                GUILayout.Space(4f);
            }
            if(remove != null)
            {
                working.partGroups.Remove(remove);
                if(openGroup == remove) openGroup = null;
                if(pickGroup == remove) SetPartPick(null);
                GUI.changed = true;
            }
            if(GUILayout.Button(hair ? T("＋ 新增挑染分組（新增後到 Scene 點髮束）") : T("＋ 新增分組（新增後到 Scene 點部分）")))
            {
                Undo.RecordObject(working, "Part group");
                SetPartPick(NewGroup(hair));
                GUI.changed = true;
            }
        }

        string SlotLabel(CCSlot s)
        {
            var o = CCPreview.OriginalOf(s.material);
            return s.renderer.sharedMaterials.Length > 1 ? s.renderer.name + " / " + (o != null ? o.name : "#" + s.submesh) : s.renderer.name;
        }

        void SetPartPick(CCPartGroup g)
        {
            pickGroup = g;
            if(g != null) { openGroup = g; SetPicking(false); }
            SceneView.duringSceneGui -= OnPartSceneGUI;
            if(g != null) SceneView.duringSceneGui += OnPartSceneGUI;
            SceneView.RepaintAll();
            Repaint();
        }

        void OnPartSceneGUI(SceneView sv)
        {
            if(pickGroup == null || session == null) return;
            Event e = Event.current;
            Handles.BeginGUI();
            var box = new Rect(10f, 10f, 420f, 24f);
            EditorGUI.DrawRect(box, new Color(0f, 0f, 0f, 0.6f));
            EnsureStyles();
            GUI.Label(new Rect(box.x + 8f, box.y + 4f, box.width, 18f), F("Color Changer：點部分加入／移出「{0}」（Shift＋點：整個網格，Esc 結束）", pickGroup.label), s_sceneHintStyle);
            Handles.EndGUI();
            if(e.type == EventType.Layout) HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            if(e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { SetPartPick(null); e.Use(); return; }
            if(e.type != EventType.MouseDown || e.button != 0 || e.alt) return;
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            CCSlot hit = null; int tri = -1; float best = float.MaxValue;
            foreach(var s in session.slots)
            {
                if(s.boneEye || s.renderer == null) continue;
                Renderer hitTarget = MacaronCore.ResolvePreviewRenderer(s.renderer);
                if(hitTarget == null || !hitTarget.enabled || !hitTarget.gameObject.activeInHierarchy) continue;
                float d;
                int t = CCMesh.Raycast(s, ray, out d);
                if(t >= 0 && d < best) { best = d; hit = s; tri = t; }
            }
            e.Use();
            if(hit == null) return;
            Undo.RecordObject(working, "Pick part");
            if(e.shift)
            {
                CCMesh.IslandCount(hit);
                var have = PartIds(pickGroup, hit);
                bool all = hit.islandIds.All(have.Contains);
                if(all) pickGroup.parts.RemoveAll(p => p.path == hit.partPath && p.submesh == hit.submesh);
                else AddAllParts(pickGroup, hit, have);
            }
            else
            {
                int id = CCMesh.PartOf(hit, tri);
                var existing = pickGroup.parts.FirstOrDefault(p => p.path == hit.partPath && p.submesh == hit.submesh && p.part == id);
                if(existing != null) pickGroup.parts.Remove(existing);
                else pickGroup.parts.Add(new CCPartRef { path = hit.partPath, submesh = hit.submesh, part = id });
                flashSlot = hit; flashPart = id;
            }
            EditorUtility.SetDirty(working);
            regen = true;
            Repaint();
            SceneView.RepaintAll();
        }

        // Handles.DrawLines draws the entire array. Reuse it while the count is stable
        // and trim on selection changes so previous triangles never leak into the overlay.
        sealed class OverlayLines
        {
            readonly int limit;
            Vector3[] points = Array.Empty<Vector3>();
            int count;

            public OverlayLines(int limit) => this.limit = limit;
            public bool Full => count >= limit;
            public void Clear() => count = 0;

            public void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
            {
                if (count + 6 > points.Length)
                    Array.Resize(ref points, Math.Min(limit, Math.Max(count + 6, points.Length * 2)));
                points[count++] = a; points[count++] = b;
                points[count++] = b; points[count++] = c;
                points[count++] = c; points[count++] = a;
            }

            public Vector3[] Segments()
            {
                if (count == 0) return Array.Empty<Vector3>();
                if (points.Length != count) Array.Resize(ref points, count);
                return points;
            }
        }

        // The original part overlay accepted one final triangle at exactly 90000 vertices.
        readonly OverlayLines partLines = new OverlayLines(90006);
        readonly OverlayLines flashLines = new OverlayLines(90006);
        readonly OverlayLines slotLines = new OverlayLines(150000);
        readonly HashSet<int> overlayPartIds = new HashSet<int>();

        void OnPartOverlay(SceneView sv)
        {
            if(session == null) return;
            DrawFlash();
            if(openGroup == null || Event.current.type != EventType.Repaint) return;
            partLines.Clear();
            flashLines.Clear();
            foreach(var grp in openGroup.parts.GroupBy(x => x.path + "\n" + x.submesh))
            {
                var f = grp.First();
                var s = session.slots.FirstOrDefault(x => x.partPath == f.path && x.submesh == f.submesh && !x.boneEye);
                if(s == null || CCMesh.IslandCount(s) == 0) continue;
                Bounds _;
                Vector3[] pos = CCMesh.LivePositions(s, out _);
                if(pos == null) continue;
                overlayPartIds.Clear();
                foreach(var part in grp) overlayPartIds.Add(part.part);
                for(int t = 0; t < s.triIsland.Length; t++)
                {
                    int id = s.islandIds[s.triIsland[t]];
                    if(!overlayPartIds.Contains(id)) continue;
                    bool fl = s == flashSlot && id == flashPart;
                    var list = fl ? flashLines : partLines;
                    if(list.Full) continue;
                    Vector3 a = pos[s.triangles[t * 3]], b = pos[s.triangles[t * 3 + 1]], c = pos[s.triangles[t * 3 + 2]];
                    list.AddTriangle(a, b, c);
                }
            }
            var z = Handles.zTest;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;
            Handles.color = new Color(1f, 0.45f, 0.75f, 0.9f);
            var lines = partLines.Segments();
            if(lines.Length > 0) Handles.DrawLines(lines);
            Handles.color = new Color(1f, 0.95f, 0.3f, 1f);
            var flash = flashLines.Segments();
            if(flash.Length > 0) Handles.DrawLines(flash);
            Handles.zTest = z;
        }

        void DrawMeshes()
        {
            CCUI.BeginCard(T("部分換色"), T("按「新增分組」，再到 Scene 點想換色的部分（UV 或網格上分開的一塊就算一個部分；Shift＋點選整個網格）。同一分組的部分一起換色，可以加漸層。共用同一張貼圖的其他網格不受影響。"));
            DrawPartGroups(false);
            CCUI.EndCard();
        }

        void DrawMeshColorBody(CCMeshColor mc)
        {
                mc.color = EditorGUILayout.ColorField(new GUIContent(mc.gradient ? T("上方顏色") : T("顏色")), mc.color, true, false, false, GUILayout.Height(22f));
                mc.gradient = EditorGUILayout.ToggleLeft(new GUIContent(T("漸層"), T("由下往上，從第二個顏色漸變到上方顏色")), mc.gradient);
                if(mc.gradient)
                {
                    mc.colorB = EditorGUILayout.ColorField(new GUIContent(T("下方顏色")), mc.colorB, true, false, false, GUILayout.Height(22f));
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.PrefixLabel(new GUIContent(T("漸層範圍"), T("0 = 網格最下方，1 = 最上方")));
                        float a = mc.start, b = mc.end;
                        EditorGUILayout.MinMaxSlider(ref a, ref b, 0f, 1f);
                        mc.start = a; mc.end = b;
                    }
                    mc.perMesh = EditorGUILayout.ToggleLeft(new GUIContent(T("依每個部分各自計算"),
                        T("勾選：UV 或網格上分開的每一塊各自從自己的底部到頂部算一次漸層。\n不勾：選到的部分合起來算一次。")), mc.perMesh);
                    if(GUILayout.Button(T("上下顏色對調"), EditorStyles.miniButton))
                    {
                        Color t = mc.color; mc.color = mc.colorB; mc.colorB = t;
                    }
                }
                mc.lightness = CCUI.EndsSlider(new GUIContent(T("明暗來源"), T("換色後的明暗要照原本的樣子，還是照所選顏色")), mc.lightness, 0f, 1f, 0.85f, T("原本的明暗"), T("新顏色的明暗"));
                mc.shading = CCUI.EndsSlider(new GUIContent(T("畫上去的陰影"), T("貼圖本身畫的陰影和高光要留多少")), mc.shading, 0f, 2f, 1f, T("淡"), T("濃"));
                mc.keepWhite = EditorGUILayout.ToggleLeft(new GUIContent(T("白色部分不變"), T("印花、蕾絲、高光等白色部分保留白色")), mc.keepWhite);
                if(session.FoundHair) DrawMeshSuggestions(mc);
        }

        void DrawMeshSuggestions(CCMeshColor mc)
        {
            DrawAccentSuggestions(working.hair, c => { mc.color = c; GUI.changed = true; }, mc.color);
        }

        void SetRule(CCMaterialEntry m, CCCategory c)
        {
            if(working != null) Undo.RecordObject(working, "lilMCR Color Changer");
            var rules = (working.materialRules ?? new CCMaterialRule[0]).Where(r => r != null && r.key != m.key).ToList();
            if(c != m.auto) rules.Add(new CCMaterialRule { key = m.key, displayName = m.material.name, category = c });
            // The automatic category needs a rule while one of another material reaches this one. It has no name, so it reaches no further.
            else if(CCSession.InheritsRule(m.material, rules)) rules.Add(new CCMaterialRule { key = m.key, category = c });
            working.materialRules = rules.ToArray();
            m.category = c;
        }

        void DrawTabs()
        {
            string dotO = working.outfit.enabled ? " ●" : "";
            string dotH = working.hair.enabled || working.eyes.recolor ? " ●" : "";
            string dotM = working.partGroups != null && working.partGroups.Any(g => g != null && !g.hair && g.enabled && g.parts.Count > 0) ? " ●" : "";
            int nt = CCUI.Segmented(tab, new[] { T("衣裝") + dotO, T("髮・瞳") + dotH, T("部分換色") + dotM }, 28f);
            if(nt != tab) { StopPartPicking(); StopFlash(); }
            tab = nt;
        }

        static readonly string[] RoleNames = { "基底", "搭配", "點綴", "細節" };
        static readonly string[] RoleTips =
        {
            "面積最大的顏色（通常是布料的底色）",
            "第二大的顏色（拼接、裙子、袖子等）",
            "小面積、最搶眼的顏色（緞帶、滾邊、印花）",
            "第四種主要顏色，只有衣裝本身有四種主要顏色時才會用到",
        };
        static readonly string[] SourceModes = { "瀏覽色票", "自動生成" };
        static readonly string[] GenModes = { "從一個顏色", "配合角色髮瞳", "從圖片" };
        const string FavChip = "★ 收藏";

        void DrawOutfit()
        {
            CCOutfitSettings o = working.outfit;
            if(!session.HasOutfit)
            {
                EditorGUILayout.HelpBox(T("沒有可以換色的衣裝材質。按下面的按鈕再點場景裡的衣服，或在下方「材質分類」把材質設成「衣裝」。"), MessageType.Info);
                using(new EditorGUILayout.HorizontalScope()) { QuickPickButton(CCCategory.Outfit); GUILayout.FlexibleSpace(); }
                return;
            }

            bool wasOn = o.enabled;
            o.enabled = CCUI.BeginCard(T("衣裝配色"), o.enabled ? (string.IsNullOrEmpty(o.paletteName) ? T("點色塊可以直接改顏色") : F("使用中：{0}", T(o.paletteName))) : T("打開左邊的開關開始換色"), o.enabled, true,
                () => QuickPickButton(CCCategory.Outfit));
            if(o.enabled && !wasOn && !o.customized)
            {
                Color[] own = session.DetectedColors(o);
                o.baseColor = own[0]; o.pair = own[1]; o.pop = own[2]; o.detail = own[3];
                o.paletteName = "";
            }
            EditorGUI.BeginChangeCheck();
            if(o.enabled)
            {
                CCUI.PaletteStrip(CCText.TA(RoleNames), i => o.Get(i), (i, c) => { o.Set(i, c); o.paletteName = ""; GUI.changed = true; }, CCText.TA(RoleTips));
                DrawOutfitQuickActions(o);
                GUILayout.Space(6f);
                source = Mathf.Clamp(source, 0, SourceModes.Length - 1);
                source = CCUI.Segmented(source, CCText.TA(SourceModes));
                GUILayout.Space(4f);
                if(source == 0) DrawLibrary();
                else
                {
                    genMode = Mathf.Clamp(CCUI.Chips(genMode, CCText.TA(GenModes)), 0, GenModes.Length - 1);
                    GUILayout.Space(2f);
                    if(genMode == 0) DrawFromMain();
                    else if(genMode == 1) DrawFromAvatar();
                    else DrawFromPhoto();
                }
            }
            if(EditorGUI.EndChangeCheck() && o.enabled) o.customized = true;
            CCUI.EndCard();
            if(!o.enabled) return;
            EditorGUI.BeginChangeCheck();
            session.AssignRoles(o);

            CCUI.BeginCard(T("色調"), session.dyeActive ? T("有黑白灰的區域被分到配色裡：上色後依原本的明暗比例保留陰影與皺褶。") : null);
            o.lightness = CCUI.EndsSlider(new GUIContent(T("明暗來源"), T("換色後的明暗要照原本的布料，還是照新顏色")), o.lightness, 0f, 1f, 0.85f, T("原本的明暗"), T("新顏色的明暗"));
            o.brightness = CCUI.Slider(new GUIContent(T("亮度"), T("換色部分整體變亮或變暗")), o.brightness, -0.5f, 0.5f, 0f);
            o.contrast = CCUI.Slider(new GUIContent(T("對比度"), T("換色部分的明暗差，1 = 不變")), o.contrast, 0f, 2f, 1f);
            o.saturation = CCUI.Slider(new GUIContent(T("彩度"), T("換色部分的鮮豔程度，1 = 不變，0 = 灰階")), o.saturation, 0f, 2f, 1f);
            if(session.dyeActive)
                o.dyeLight = CCUI.EndsSlider(new GUIContent(T("染色濃淡"), T("黑白灰區域上色時，要用配色本身的亮度，還是保留原本的亮度")), o.dyeLight, 0f, 1f, 0f, T("配色的亮度"), T("原本的亮度"));
            CCUI.EndCard();

            CCUI.BeginCard(T("特殊部分"), T("這些部分要怎麼處理，可以分別決定。"));
            {
                int dyedCount = session.families.Count(f => f.dyed);
                o.neutralUse = CCUI.EndsSlider(new GUIContent(T("黑白灰參與"),
                    T("黑、白、灰區域有多容易被分到配色。\n中間：依整件衣裝判斷，例如彩色部分不夠撐起基底色時才上色。\n最左：一律保持黑白灰。最右：盡量上色。") + "\n"
                    + (dyedCount > 0 ? F("目前有 {0} 個黑白灰顏色被上色", dyedCount) : T("目前沒有黑白灰被上色"))),
                    o.neutralUse, 0f, 1f, 0.5f, T("保持黑白灰"), T("盡量上色"));
                o.protectMetal = CCUI.LabeledSwitch(T("保護金屬光澤"), o.protectMetal, T("材質設定成金屬（Metallic）的金色、銀色部分，以及白色、銀色的小零件（鈕扣、鉚釘、扣環）不換色"));
                o.protectSkin = CCUI.LabeledSwitch(T("保護膚色"), o.protectSkin, T("衣裝貼圖裡畫有皮膚（露出的手臂、腿等）時，把接近膚色的顏色鎖住不換"));
                float moved = session.BalancedShare;
                o.balanceParts = CCUI.LabeledSwitch(T("部位配色平衡"), o.balanceParts,
                    T("同一個顏色佔掉大部分畫面時，把同色的次要衣件（襪子、鞋子、帽子等）改用搭配色或點綴色，讓整體接近基底六成、搭配三成、點綴一成") + "\n"
                    + (moved > 0f ? F("目前有約 {0}% 的畫面改用搭配色／點綴色", (moved * 100f).ToString("0")) : T("目前不需要調整")));
                float share = session.OrnamentShare;
                string smallTip = T("鈕扣、扣環、拉鍊頭、小飾片等小零件") + "\n" + (share > 0f ? F("這件衣裝的小零件約佔 {0}%", (share * 100f).ToString("0.0")) : T("這件衣裝沒有找到小零件"));
                using(new EditorGUI.DisabledScope(share <= 0f))
                {
                    o.ornamentMode = CCUI.ChoiceRow(new GUIContent(T("小零件"), smallTip), Mathf.Clamp(o.ornamentMode, 0, 3),
                        CCText.TA(new[] { "跟所在部位", "點綴色", "細節色", "不換色" }));
                }
                bool anyPlainNeutral = session.families.Any(f => f.neutral && !f.dyed && f.role == CCRole.Auto && f.autoRole == CCRole.Auto);
                using(new EditorGUI.DisabledScope(!anyPlainNeutral))
                    o.neutralTint = CCUI.EndsSlider(new GUIContent(T("黑白偏色"), anyPlainNeutral
                        ? T("沒有染色的黑、白、灰要帶多少配色的色調")
                        : T("目前所有黑、白、灰都已染色或已指定，這個設定不會有效果")), o.neutralTint, 0f, 1f, 0.5f, T("純黑白"), T("帶配色色調"));
                o.linkColorProperties = CCUI.LabeledSwitch(T("影色、邊緣光、MatCap、描邊的顏色一起換"), o.linkColorProperties,
                    T("關掉時只換貼圖本身，材質上的其他顏色維持原樣"));
            }
            CCUI.EndCard();

            CCUI.BeginCard(T("逐色微調"), T("自動結果不滿意時，在這裡一個顏色、一個部件地改。"));
            showFamilies = MacaronGUI.InsetFoldout(showFamilies, F("原色對照表（{0}）", session.families.Count));
            if(showFamilies) DrawFamilies(o);
            if(session.outfitParts.Count > 1)
            {
                partSwitchesOpen = MacaronGUI.InsetFoldout(partSwitchesOpen, F("部件開關（{0}）", session.outfitParts.Count));
                if(partSwitchesOpen) DrawPartSwitches(o);
            }
            if(EditorGUI.EndChangeCheck()) o.customized = true;
            using(new EditorGUI.DisabledScope(o.overrides.Count == 0 && o.keptParts.Count == 0))
            {
                if(GUILayout.Button(T("全部改回自動"), EditorStyles.miniButton))
                {
                    o.overrides.Clear();
                    o.keptParts.Clear();
                    GUI.changed = true;
                }
            }
            CCUI.EndCard();
        }

        void DrawOutfitQuickActions(CCOutfitSettings o)
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button(new GUIContent(T("隨機"), T("隨機產生一組好看的配色")), EditorStyles.miniButtonLeft))
                    ApplyPalette(CCPalettes.Random(rng));
                if(GUILayout.Button(new GUIContent(T("基底⇄搭配"), T("交換基底色和搭配色")), EditorStyles.miniButtonMid))
                {
                    Color m = o.baseColor; o.baseColor = o.pair; o.pair = m; o.paletteName = ""; GUI.changed = true;
                }
                if(GUILayout.Button(new GUIContent(T("點綴⇄細節"), T("交換點綴色和細節色")), EditorStyles.miniButtonMid))
                {
                    Color a = o.pop; o.pop = o.detail; o.detail = a; o.paletteName = ""; GUI.changed = true;
                }
                if(GUILayout.Button(new GUIContent("☆ " + T("收藏"), T("把目前的四個顏色加入收藏（在「瀏覽色票」的「★ 收藏」裡）")), EditorStyles.miniButtonRight))
                {
                    string n = string.IsNullOrEmpty(o.paletteName) ? "MyColor" : T(o.paletteName);
                    if(SaveFavorite(n, o)) o.paletteName = n;
                    GUIUtility.ExitGUI();
                }
            }
        }

        bool SaveFavorite(string name, CCOutfitSettings colors)
        {
            if(CCPalettes.Exists(name) && !EditorUtility.DisplayDialog("lilMCR Color Changer", F("收藏裡已經有「{0}」，要覆蓋嗎？", name), T("覆蓋"), T("取消")))
                return false;
            CCPalettes.Save(name, colors);
            savedPalettes = null;
            ShowNotification(new GUIContent(F("已收藏「{0}」", name)));
            return true;
        }

        void DrawPaletteGrid(IList<CCPalette> list, Action<CCPalette> onDelete = null)
        {
            if(list == null || list.Count == 0) return;
            float width = EditorGUIUtility.currentViewWidth - 48f;
            int cols = Mathf.Max(2, Mathf.FloorToInt(width / 96f));
            float cellW = width / cols;
            for(int i = 0; i < list.Count; i += cols)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    for(int c = 0; c < cols; c++)
                    {
                        if(i + c >= list.Count) { GUILayout.Space(cellW); continue; }
                        CCPalette p = list[i + c];
                        Rect r = GUILayoutUtility.GetRect(cellW - 4f, 46f, GUILayout.Width(cellW - 4f));
                        CCOutfitSettings o = working.outfit;
                        bool selected = o.paletteName == p.name && p.colors[0] == o.baseColor && p.colors[1] == o.pair && p.colors[2] == o.pop && p.colors[3] == o.detail;
                        if(onDelete != null)
                        {
                            Rect x = new Rect(r.xMax - 15f, r.y + 28f, 15f, 15f);
                            if(GUI.Button(x, new GUIContent("×", T("從收藏移除")), EditorStyles.miniLabel)) { onDelete(p); continue; }
                        }
                        if(CCUI.PaletteTicket(r, p.colors, CCUI.RoleShare4, T(p.name), selected)) ApplyPalette(p);
                    }
                }
            }
        }

        void ApplyPalette(CCPalette p)
        {
            Undo.RecordObject(working, "lilMCR Color Changer");
            CCOutfitSettings o = working.outfit;
            o.baseColor = p.colors[0]; o.pair = p.colors[1]; o.pop = p.colors[2]; o.detail = p.colors[3];
            o.paletteName = p.name;
            o.enabled = true;
            o.customized = true;
            EditorUtility.SetDirty(working);
            GUI.changed = true;
            regen = true;
        }

        void DrawLibrary()
        {
            if(savedPalettes == null) savedPalettes = CCPalettes.Saved();
            var chips = new List<string> { T("全部") };
            chips.AddRange(CCText.TA(CCPalettes.Categories));
            chips.Add(savedPalettes.Count > 0 ? T(FavChip) + " " + savedPalettes.Count : T(FavChip));
            int fav = chips.Count - 1;
            category = Mathf.Clamp(CCUI.Chips(category, chips.ToArray()), 0, fav);

            if(category == fav) { DrawFavorites(); return; }
            IEnumerable<CCPalette> list = category == 0 ? CCPalettes.BuiltIn : CCPalettes.BuiltIn.Where(p => p.category == CCPalettes.Categories[category - 1]);
            using(new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                librarySort = EditorGUILayout.Popup(librarySort, CCText.TA(new[] { "預設排序", "接近目前基底色" }), EditorStyles.miniPullDown, GUILayout.Width(120f));
            }
            if(librarySort == 1)
            {
                Vector3 m = CCMath.SrgbToLab(working.outfit.baseColor);
                list = list.OrderBy(p => (CCMath.SrgbToLab(p.colors[0]) - m).magnitude);
            }
            DrawPaletteGrid(list.ToList());
        }

        void DrawFavorites()
        {
            if(savedPalettes.Count == 0)
                EditorGUILayout.LabelField(T("還沒有收藏。調好顏色後按上面的「☆ 收藏」，或在下面取名後收藏。收藏是一組一個檔案，可以複製給別人。"), EditorStyles.wordWrappedMiniLabel);
            CCPalette del = null;
            DrawPaletteGrid(savedPalettes, p => del = p);
            if(del != null && EditorUtility.DisplayDialog("lilMCR Color Changer", F("從收藏移除「{0}」？（檔案會移到垃圾桶）", del.name), T("移除"), T("取消")))
            {
                CCPalettes.Delete(del);
                savedPalettes = null;
                GUIUtility.ExitGUI();
            }
            using(new EditorGUILayout.HorizontalScope())
            {
                saveName = EditorGUILayout.TextField(T("名稱"), saveName);
                if(GUILayout.Button(T("收藏目前配色"), GUILayout.Width(110f)))
                {
                    string n = string.IsNullOrWhiteSpace(saveName) ? "MyColor" : saveName.Trim();
                    if(SaveFavorite(n, working.outfit)) working.outfit.paletteName = n;
                    GUIUtility.ExitGUI();
                }
                if(GUILayout.Button(new GUIContent("↻", T("重新讀取收藏")), EditorStyles.miniButton, GUILayout.Width(24f))) savedPalettes = null;
            }
        }

        void DrawFromMain()
        {
            EditorGUILayout.LabelField(T("選一個想要的顏色，用色相環的規則搭出整組配色。"), EditorStyles.wordWrappedMiniLabel);
            using(new EditorGUILayout.HorizontalScope())
            {
                pickMain = EditorGUILayout.ColorField(new GUIContent(T("起點顏色")), pickMain, true, false, false);
                if(GUILayout.Button(new GUIContent(T("用目前基底色"), T("把起點顏色設成目前的基底色")), EditorStyles.miniButton, MacaronGUI.FitWidth(T("用目前基底色"), EditorStyles.miniButton, 90f)))
                    pickMain = working.outfit.baseColor;
            }
            DrawPaletteGrid(CCPalettes.FromMain(pickMain));
        }

        void DrawFromAvatar()
        {
            if(avatarPalettes == null)
            {
                EditorGUILayout.LabelField(T("讀取角色本身的髮色和瞳色，搭出和角色合得來的配色。"), EditorStyles.wordWrappedMiniLabel);
                if(GUILayout.Button(T("讀取髮色與瞳色")))
                {
                    Color hair, eye; bool hh, he;
                    try
                    {
                        EditorUtility.DisplayProgressBar("lilMCR Color Changer", T("解析中…"), 0.5f);
                        CCPalettes.ReadAvatarColors(target, out hair, out eye, out hh, out he);
                    }
                    finally { EditorUtility.ClearProgressBar(); }
                    if(!hh && !he) avatarNote = T("找不到頭髮和眼睛的材質。衣裝要放在角色底下才讀得到。");
                    else
                    {
                        if(!hh) hair = eye;
                        if(!he) eye = hair;
                        avatarPalettes = CCPalettes.FromAvatar(hair, eye);
                        avatarNote = null;
                    }
                    GUIUtility.ExitGUI();
                }
                if(avatarNote != null) EditorGUILayout.HelpBox(avatarNote, MessageType.Info);
                return;
            }
            DrawPaletteGrid(avatarPalettes);
            if(GUILayout.Button(T("重新讀取"), EditorStyles.miniButton)) avatarPalettes = null;
        }

        void DrawFromPhoto()
        {
            Rect drop = GUILayoutUtility.GetRect(10f, 40f, GUILayout.ExpandWidth(true));
            Texture2D dropped; string droppedFile;
            string dropText = pickedPhoto == null ? T("把圖片拖到這裡（Project 裡的貼圖，或桌面上的 PNG / JPG）") : F("目前：{0}　（拖入另一張可以換）", pickedPhoto);
            if(CCUI.ImageDrop(drop, dropText, out dropped, out droppedFile))
            {
                if(dropped != null) UsePhoto(dropped, dropped.name);
                else LoadPhotoFile(droppedFile);
                GUIUtility.ExitGUI();
            }
            using(new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if(GUILayout.Button(T("選擇圖片檔…"), EditorStyles.miniButton, GUILayout.Width(100f)))
                {
                    string path = EditorUtility.OpenFilePanel(T("選擇圖片"), CCPalettes.LastPhotoDir, "png,jpg,jpeg");
                    if(!string.IsNullOrEmpty(path)) LoadPhotoFile(path);
                    GUIUtility.ExitGUI();
                }
            }
            if(photoPalettes == null)
            {
                EditorGUILayout.LabelField(T("插畫、風景、截圖都可以：先找出圖片裡的主要顏色，再依亮部、暗部、焦點等不同角度組成配色。"), EditorStyles.wordWrappedMiniLabel);
                return;
            }
            if(photoColors != null)
            {
                Rect r = GUILayoutUtility.GetRect(10f, 12f, GUILayout.ExpandWidth(true));
                float total = photoColors.Sum(c => c.weight);
                float x = r.x;
                for(int i = 0; i < photoColors.Count; i++)
                {
                    float w = i == photoColors.Count - 1 ? r.xMax - x : r.width * photoColors[i].weight / Mathf.Max(total, 1e-5f);
                    var radii = new Vector4(i == 0 ? 4f : 0f, i == photoColors.Count - 1 ? 4f : 0f, i == photoColors.Count - 1 ? 4f : 0f, i == 0 ? 4f : 0f);
                    CCUI.RoundRectCorners(new Rect(x, r.y, w, r.height), CCMath.LabToSrgb(photoColors[i].lab), radii);
                    x += w;
                }
                GUILayout.Space(2f);
            }
            DrawPaletteGrid(photoPalettes);
            if(GUILayout.Button(new GUIContent(T("再抽幾組"), T("從圖片的顏色裡隨機挑選、重新分配角色"))))
                photoPalettes = CCPalettes.FromPhoto(photoColors).Concat(CCPalettes.ShuffleFromPhoto(photoColors, rng, 4)).ToList();
        }

        void LoadPhotoFile(string path)
        {
            if(string.IsNullOrEmpty(path)) return;
            CCPalettes.LastPhotoDir = System.IO.Path.GetDirectoryName(path);
            Texture2D t = CCPalettes.LoadPhoto(path);
            if(t == null) { ShowNotification(new GUIContent(T("讀不到這張圖片"))); return; }
            UsePhoto(t, System.IO.Path.GetFileName(path));
            DestroyImmediate(t);
        }

        void UsePhoto(Texture2D t, string name)
        {
            photoColors = CCPalettes.PhotoColors(t);
            photoPalettes = CCPalettes.FromPhoto(photoColors);
            pickedPhoto = name;
        }

        static readonly string[] RolePopup = { "自動", "基底", "搭配", "點綴", "細節", "保持原色" };

        void DrawFamilies(CCOutfitSettings o)
        {
            EditorGUILayout.LabelField(T("每一列是衣裝裡的一個原色：膠囊左半是原色、右半是換色後，下面的細條是面積。右邊選單可以改成別的配色角色，或選「自訂顏色…」。"), EditorStyles.wordWrappedMiniLabel);
            familiesByMesh = CCUI.LabeledSwitch(T("按網格分開列出"), familiesByMesh, T("同一個原色出現在好幾個網格時是連動的；只想改某一個網格，請用「部分換色」分頁。"));
            var matched = session.MatchOverrides(o.overrides);
            if(!familiesByMesh)
            {
                foreach(var f in session.families) DrawFamilyRow(f, o, matched, f.area);
                return;
            }
            var shown = new HashSet<CCFamily>();
            foreach(var grp in session.outfitJobs.SelectMany(j => j.slots.Select(sl => new { j, sl })).Where(x => x.sl.renderer != null).GroupBy(x => x.sl.renderer))
            {
                var fam = new Dictionary<CCFamily, float>();
                foreach(var x in grp.Select(g => g.j).Distinct())
                    foreach(var g in x.groups)
                        if(g.family != null) { float v; fam.TryGetValue(g.family, out v); fam[g.family] = v + g.frac; }
                if(fam.Count == 0) continue;
                float tot = fam.Values.Sum();
                GUILayout.Space(2f);
                bool open = openMeshes.Contains(grp.Key);
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(GUILayout.Button(open ? "▼" : "▶", EditorStyles.label, GUILayout.Width(14f)))
                    {
                        if(open) openMeshes.Remove(grp.Key); else openMeshes.Add(grp.Key);
                        open = !open;
                    }
                    if(GUILayout.Button(new GUIContent(grp.Key.name, T("點一下在場景中標示")), EditorStyles.boldLabel)) HighlightRenderer(grp.Key);
                    if(!open)
                        foreach(var kv in fam.OrderByDescending(k => k.Value).Take(6))
                        {
                            Rect sw = GUILayoutUtility.GetRect(12f, 12f, GUILayout.Width(12f));
                            sw.y += 3f;
                            EditorGUI.DrawRect(sw, kv.Key.Result);
                        }
                    GUILayout.FlexibleSpace();
                    if(GUILayout.Button(new GUIContent(T("個別換色"), T("給這個網格自己的顏色")), EditorStyles.miniButton, MacaronGUI.FitWidth(T("個別換色"), EditorStyles.miniButton, 70f)))
                        AddMeshColor(grp.First().sl, true);
                }
                if(!open) continue;
                EditorGUI.indentLevel++;
                foreach(var kv in fam.OrderByDescending(k => k.Value))
                {
                    if(kv.Value / Mathf.Max(tot, 1e-6f) < 0.01f) continue;
                    DrawFamilyRow(kv.Key, o, matched, kv.Value / Mathf.Max(tot, 1e-6f), shown.Contains(kv.Key));
                    shown.Add(kv.Key);
                }
                EditorGUI.indentLevel--;
            }
        }

        bool familiesByMesh = true;
        readonly HashSet<Renderer> openMeshes = new HashSet<Renderer>();

        void DrawFamilyRow(CCFamily f, CCOutfitSettings o, Dictionary<string, CCFamilyOverride> matched, float share, bool linked = false)
        {
            {
                CCFamilyOverride ov;
                matched.TryGetValue(f.key, out ov);
                int indent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;
                using(new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(indent * 12f);
                    string tip = F("{0} → {1}　面積 {2}%", CCMath.Hex(f.Source), CCMath.Hex(f.Result), (share * 100f).ToString("0"));
                    if(linked) tip += "\n" + T("這個顏色在上面的網格也有，改一邊兩邊都會變");
                    CCUI.BeforeAfter(f.Source, f.Result, share, tip);
                    GUILayout.Label(linked ? "↔" : "", EditorStyles.miniLabel, GUILayout.Width(14f));

                    bool use = ov != null && ov.useColor;
                    int custom = RolePopup.Length;
                    int cur = use ? custom : ov == null || ov.role == CCRole.Auto ? 0 : (int)ov.role + 1;
                    var names = CCText.TA(RolePopup).ToList();
                    names[0] = F("自動：{0}", AutoLabel(f));
                    names.Add(T("自訂顏色…"));
                    int sel = EditorGUILayout.Popup(cur, names.ToArray(), GUILayout.MinWidth(110f));
                    Color col = ov != null && use ? ov.color : f.Result;
                    Color nc = col;
                    if(sel == custom) nc = EditorGUILayout.ColorField(GUIContent.none, col, true, false, false, GUILayout.Width(50f));
                    if(sel != cur || nc != col)
                    {
                        if(working != null) Undo.RecordObject(working, "lilMCR Color Changer");
                        if(ov == null) { ov = new CCFamilyOverride { key = f.key, color = f.Result }; o.overrides.Add(ov); }
                        ov.key = f.key;
                        ov.useColor = sel == custom;
                        ov.role = sel == 0 || sel == custom ? CCRole.Auto : (CCRole)(sel - 1);
                        ov.color = sel == custom && !use ? f.Result : nc;
                        if(ov.role == CCRole.Auto && !ov.useColor) o.overrides.Remove(ov);
                    }
                }
                EditorGUI.indentLevel = indent;
            }
        }

        string AutoLabel(CCFamily f)
        {
            if(f.autoRole == CCRole.Lock) return T(f.metal ? "金銀・原色" : CCMath.IsSkinLike(f.lab) && !f.neutral ? "膚色・原色" : "原色");
            if(f.autoRole >= CCRole.Base && f.autoRole <= CCRole.Detail) return T(RoleNames[(int)f.autoRole]) + (f.dyed ? T("・染色") : "");
            if(f.neutral) return f.dyed ? T("跟隨染色") : T("黑白");
            return T("跟隨");
        }

        void DrawPartSwitches(CCOutfitSettings o)
        {
            EditorGUILayout.LabelField(T("開關打開的部件會換色；關掉的部件保持原本的顏色。"), EditorStyles.wordWrappedMiniLabel);
            foreach(string p in session.outfitParts)
            {
                bool kept = o.keptParts.Contains(p);
                bool recolor = CCUI.LabeledSwitch(string.IsNullOrEmpty(p) ? target.name : p, !kept);
                if(recolor == kept) { if(!recolor) o.keptParts.Add(p); else o.keptParts.Remove(p); }
            }
        }

        void DrawHairEyes()
        {
            CCHairSettings h = working.hair;
            CCEyeSettings e = working.eyes;
            if(!session.FoundHair && !session.HasEyes)
            {
                EditorGUILayout.HelpBox(T("找不到頭髮或眼睛的材質。按下面的按鈕再點場景裡的頭髮，或在下方「材質分類」指定。"), MessageType.Info);
                using(new EditorGUILayout.HorizontalScope()) { QuickPickButton(CCCategory.Hair); GUILayout.FlexibleSpace(); }
                return;
            }

            if(!session.FoundHair)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(T("沒有找到頭髮材質。"), EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                    QuickPickButton(CCCategory.Hair);
                    GUILayout.FlexibleSpace();
                }
            }
            if(session.FoundHair)
            {
                h.enabled = CCUI.BeginCard(T("頭髮"), h.enabled ? null : T("打開左邊的開關開始換色"), h.enabled, true,
                    () => QuickPickButton(CCCategory.Hair));
                if(h.enabled)
                {
                    h.recolor = true;
                    if(session.hairColors != null)
                        h.mode = CCUI.ChoiceRow(new GUIContent(T("換色方式"),
                            T("單色重染：整頭換成一個髮色，再加內側色、漸層等效果。\n保留原本配色：頭髮本來就有好幾種顏色（挑染、漸層）時，每個原色各自換色。")),
                            h.mode, CCText.TA(new[] { "單色重染", "保留原本配色" }));
                    else h.mode = 0;
                    if(session.hairColors != null)
                    {
                        bool next = CCUI.LabeledSwitch(T("自動挑染"), h.autoStreaks,
                            T("自動挑出幾束細的髮束（左右成對）改用點綴色或搭配色，大片的頭髮維持原本的分配。開啟後會用「保留原本配色」的方式換色。"));
                        if(next && !h.autoStreaks) h.mode = 1;
                        h.autoStreaks = next;
                        if(h.autoStreaks)
                        {
                            session.hairColors.AssignRoles(CCSession.HairAsOutfit(h));
                            float share = session.StreakShare(h);
                            EditorGUILayout.LabelField(share > 0.001f ? F("目前約 {0}% 的頭髮成為挑染", (share * 100f).ToString("0")) : T("這款頭髮沒有找到適合挑染的細髮束"), EditorStyles.miniLabel);
                        }
                    }
                    if(h.autoStreaks && session.hairColors != null) h.mode = 1;
                    if(h.mode == 1)
                        EditorGUILayout.LabelField(T("先找出頭髮原本有哪些顏色（底色、挑染、漸層色…），再分別換成基底／搭配／點綴色或自訂的顏色。"), EditorStyles.wordWrappedMiniLabel);
                    CCUI.PaletteStrip(CCText.TA(h.mode == 1 ? new[] { "基底", "搭配", "點綴" } : new[] { "基底・髮色", "搭配・內側", "點綴・漸層" }),
                        i => i == 0 ? h.color : i == 1 ? h.innerColor : h.pop,
                        (i, c) => { SetHairColor(h, i, c); h.paletteName = null; });
                    showHairSets = MacaronGUI.InsetFoldout(showHairSets, string.IsNullOrEmpty(h.paletteName) ? T("髮色色票") : F("髮色色票（使用中：{0}）", T(h.paletteName)));
                    if(showHairSets) DrawHairSets(h);
                    DrawOutfitSuggestions(h);

                    CCUI.SubHeading(T("質感"));
                    h.lightness = CCUI.EndsSlider(new GUIContent(T("明暗來源"), T("換色後的明暗要照原本的頭髮，還是照新髮色")), h.lightness, 0f, 1f, 1f, T("原本的明暗"), T("新顏色的明暗"));
                    if(h.mode == 0) h.shading = CCUI.EndsSlider(new GUIContent(T("畫上去的陰影"), T("貼圖本身畫的陰影和高光要留多少")), h.shading, 0f, 2f, 1f, T("淡"), T("濃"));
                    h.brightness = CCUI.Slider(new GUIContent(T("亮度"), T("頭髮整體變亮或變暗")), h.brightness, -0.5f, 0.5f, 0f);
                    h.contrast = CCUI.Slider(new GUIContent(T("對比度"), T("頭髮的明暗差，1 = 不變")), h.contrast, 0f, 2f, 1f);
                    h.saturation = CCUI.Slider(new GUIContent(T("彩度"), T("頭髮的鮮豔程度，1 = 不變，0 = 灰階")), h.saturation, 0f, 2f, 1f);
                    if(session.HasEarTail)
                    {
                        CCUI.SubHeading(T("耳朵・尾巴"));
                        using(new EditorGUILayout.HorizontalScope())
                        {
                            h.earTailMode = CCUI.ChoiceRow(new GUIContent(T("顏色")), h.earTailMode, CCText.TA(new[] { "跟髮色", "自訂", "原色" }));
                            if(h.earTailMode == 1) h.earTailColor = EditorGUILayout.ColorField(GUIContent.none, h.earTailColor, true, false, false, GUILayout.Width(56f));
                        }
                    }
                }
                CCUI.EndCard();

                if(h.enabled)
                {
                    if(h.mode == 1)
                    {
                        CCUI.BeginCard(T("原色對照"), null);
                        DrawHairColorGroups(h);
                        CCUI.EndCard();
                    }
                    else DrawHairEffects(h);

                    int ng = working.partGroups != null ? working.partGroups.Count(x => x != null && x.hair) : 0;
                    CCUI.BeginCard(F("挑染（{0}）", ng), T("在 Scene 點髮束加入挑染，同一組的髮束一起換色，也可以加漸層。"));
                    bool wasShown = showHairParts;
                    showHairParts = MacaronGUI.InsetFoldout(showHairParts, ng == 0 ? T("新增挑染") : T("挑染清單"));
                    if(wasShown && !showHairParts && ((pickGroup != null && pickGroup.hair) || (openGroup != null && openGroup.hair))) StopPartPicking();
                    if(showHairParts) DrawPartGroups(true);
                    CCUI.EndCard();
                }
            }

            if(!h.enabled && ((pickGroup != null && pickGroup.hair) || (openGroup != null && openGroup.hair))) StopPartPicking();
            DrawEyesAndLashes(e);
        }

        void DrawEyesAndLashes(CCEyeSettings e)
        {
            if(session.HasEyes)
            {
                string how = session.eyeBoneMaterials > 0 ? T("由 LeftEye／RightEye 骨骼找到眼睛，只換眼球的部分") : T("由材質名稱找到眼睛");
                e.recolor = CCUI.BeginCard(T("眼睛"), e.recolor ? how : how + "　" + T("打開左邊的開關開始換色"), e.recolor, true);
                if(e.recolor)
                {
                    bool odd = session.OddEyeSupported;
                    string[] styles = odd ? CCText.TA(new[] { "單色", "上下漸層", "左右不同", "上下＋左右" }) : CCText.TA(new[] { "單色", "上下漸層" });
                    int style = (e.twoTone ? 1 : 0) + (e.oddEye && odd ? 2 : 0);
                    int ns = CCUI.ChoiceRow(new GUIContent(T("樣式"), odd ? T("上下漸層：瞳孔上半和下半不同色。\n左右不同：左右眼各自的顏色（異色瞳）。") : T("上下漸層：瞳孔上半和下半不同色。\n這個角色左右眼共用同一塊貼圖，無法左右分開上色。")),
                        Mathf.Min(style, styles.Length - 1), styles);
                    if(ns != style) { e.twoTone = (ns & 1) != 0; e.oddEye = (ns & 2) != 0; GUI.changed = true; }

                    var labels = new List<string>();
                    var get = new List<Func<Color>>();
                    var set = new List<Action<Color>>();
                    bool lr = e.oddEye && odd;
                    labels.Add(T(lr ? (e.twoTone ? "左・上" : "左眼") : (e.twoTone ? "上" : "瞳色"))); get.Add(() => e.top); set.Add(c => e.top = c);
                    if(e.twoTone) { labels.Add(T(lr ? "左・下" : "下")); get.Add(() => e.bottom); set.Add(c => e.bottom = c); }
                    if(lr) { labels.Add(T(e.twoTone ? "右・上" : "右眼")); get.Add(() => e.rightTop); set.Add(c => e.rightTop = c); }
                    if(lr && e.twoTone) { labels.Add(T("右・下")); get.Add(() => e.rightBottom); set.Add(c => e.rightBottom = c); }
                    CCUI.PaletteStrip(labels.ToArray(), i => get[i](), (i, c) => { set[i](c); GUI.changed = true; });

                    CCUI.SubHeading(T("質感"));
                    e.lightness = CCUI.EndsSlider(new GUIContent(T("明暗來源"), T("換色後的明暗要照原本的瞳孔，還是照新瞳色")), e.lightness, 0f, 1f, 0.85f, T("原本的明暗"), T("新顏色的明暗"));
                    e.shading = CCUI.EndsSlider(new GUIContent(T("畫上去的紋路"), T("瞳孔貼圖本身畫的明暗和紋路要留多少")), e.shading, 0f, 2f, 1f, T("淡"), T("濃"));
                    e.brightness = CCUI.Slider(new GUIContent(T("亮度"), T("瞳孔整體變亮或變暗")), e.brightness, -0.5f, 0.5f, 0f);
                    e.contrast = CCUI.Slider(new GUIContent(T("對比度"), T("瞳孔的明暗差，1 = 不變")), e.contrast, 0f, 2f, 1f);
                    e.saturation = CCUI.Slider(new GUIContent(T("彩度"), T("瞳孔的鮮豔程度，1 = 不變，0 = 灰階")), e.saturation, 0f, 2f, 1f);
                }
                CCUI.EndCard();
            }
            else
            {
                CCUI.BeginCard(T("眼睛"), session.EyeBonesFound
                    ? T("LeftEye／RightEye 骨骼上沒有網格，也找不到名稱含 eye、瞳、目 的材質。可以在下方「材質分類」指定。")
                    : T("這個角色沒有設定 LeftEye／RightEye 骨骼，也找不到名稱含 eye、瞳、目 的材質。可以在下方「材質分類」指定。"));
                CCUI.EndCard();
            }
        }

        void DrawOutfitSuggestions(CCHairSettings h)
        {
            Color[] outfit = OutfitColors();
            if(outfit == null) return;
            using(new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(new GUIContent(T("配合衣裝"), working.outfit.enabled ? T("依衣裝的新配色推薦髮色") : T("依衣裝原本的顏色推薦髮色")));
                CCUI.FramedSwatches(CCPalettes.HairFromOutfit(outfit), h.color, c => h.color = c);
            }
        }

        bool showHairSets = true;
        int hairCategory;

        bool showHairGroups = true;

        void DrawHairColorGroups(CCHairSettings h)
        {
            CCSession hs = session.hairColors;
            CCUI.Divider();
            CCOutfitSettings proxy = CCSession.HairAsOutfit(h);
            hs.AssignRoles(proxy);
            showHairGroups = MacaronGUI.InsetFoldout(showHairGroups, F("頭髮的原色對照表（{0}）", hs.families.Count));
            if(!showHairGroups) return;
            EditorGUILayout.LabelField(T("膠囊左半是頭髮原本的顏色、右半是換色後。角色會依整體的明暗關係自動分配；可以改角色或選「自訂顏色…」。"), EditorStyles.wordWrappedMiniLabel);
            var matched = hs.MatchOverrides(proxy.overrides);
            foreach(var f in hs.families) DrawFamilyRow(f, proxy, matched, f.area);
        }

        static void SetHairColor(CCHairSettings h, int i, Color c)
        {
            if(i == 0) h.color = c;
            else if(i == 1) h.innerColor = c;
            else
            {
                h.pop = c;
                foreach(var g in h.gradients) if(g != null && !g.keepB) g.colorB = c;
            }
        }

        void DrawHairSets(CCHairSettings h)
        {
            string[] cats = CCText.TA(new[] { "全部" }.Concat(CCPalettes.HairCategories).Concat(new[] { FavChip }).ToArray());
            hairCategory = Mathf.Clamp(CCUI.Chips(hairCategory, cats), 0, cats.Length - 1);
            bool mine = hairCategory == cats.Length - 1;
            if(mine && savedPalettes == null) savedPalettes = CCPalettes.Saved();
            var list = mine ? savedPalettes.ToList()
                     : hairCategory == 0 ? CCPalettes.HairSets.ToList()
                     : CCPalettes.HairSets.Where(p => p.category == CCPalettes.HairCategories[hairCategory - 1]).ToList();
            if(mine && list.Count == 0) EditorGUILayout.LabelField(T("還沒有收藏。"), EditorStyles.miniLabel);
            CCPalette del = null;
            float width = EditorGUIUtility.currentViewWidth - 48f;
            int cols = Mathf.Max(2, Mathf.FloorToInt(width / 96f));
            float cellW = width / cols;
            for(int i = 0; i < list.Count; i += cols)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    for(int c = 0; c < cols; c++)
                    {
                        if(i + c >= list.Count) { GUILayout.Space(cellW); continue; }
                        CCPalette p = list[i + c];
                        Rect r = GUILayoutUtility.GetRect(cellW - 4f, 46f, GUILayout.Width(cellW - 4f));
                        bool selected = h.paletteName == p.name && h.color == p.colors[0] && h.innerColor == p.colors[1] && h.pop == p.colors[2];
                        if(mine)
                        {
                            Rect x = new Rect(r.xMax - 15f, r.y + 28f, 15f, 15f);
                            if(GUI.Button(x, new GUIContent("×", T("從收藏移除")), EditorStyles.miniLabel)) { del = p; continue; }
                        }
                        if(CCUI.PaletteTicket(r, p.colors, CCUI.RoleShare3, T(p.name), selected))
                        {
                            for(int k = 0; k < 3; k++) SetHairColor(h, k, p.colors[k]);
                            h.paletteName = p.name;
                            GUI.changed = true;
                        }
                    }
                }
            }
            if(!mine) return;
            if(del != null && EditorUtility.DisplayDialog("lilMCR Color Changer", F("從收藏移除「{0}」？（檔案會移到垃圾桶）", del.name), T("移除"), T("取消")))
            {
                CCPalettes.Delete(del);
                savedPalettes = null;
                GUIUtility.ExitGUI();
            }
            using(new EditorGUILayout.HorizontalScope())
            {
                saveName = EditorGUILayout.TextField(T("名稱"), saveName);
                if(GUILayout.Button(T("收藏目前髮色"), GUILayout.Width(110f)))
                {
                    string n = string.IsNullOrWhiteSpace(saveName) ? "MyHair" : saveName.Trim();
                    if(SaveFavorite(n, CCSession.HairAsOutfit(h))) h.paletteName = n;
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.LabelField(T("和衣裝共用同一份收藏：基底、搭配、點綴依序對應。"), EditorStyles.miniLabel);
        }

        void DrawAccentSuggestions(CCHairSettings h, Action<Color> set, Color current)
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(new GUIContent(T("配合髮色"), T("依目前的髮色推薦")));
                CCUI.FramedSwatches(CCPalettes.AccentsFromHair(h.color), current, set);
            }
            Color[] outfit = OutfitColors();
            if(outfit == null) return;
            using(new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(new GUIContent(T("配合衣裝"), working.outfit.enabled ? T("依衣裝的新配色推薦") : T("依衣裝原本的顏色推薦")));
                CCUI.FramedSwatches(CCPalettes.HairAccentsFromOutfit(outfit), current, set);
            }
        }

        Color[] OutfitColors()
        {
            CCOutfitSettings o = working.outfit;
            if(o.enabled && session.HasOutfit) return new[] { o.baseColor, o.pair, o.pop, o.detail };
            var fams = session.families.Where(f => !f.metal).OrderByDescending(f => f.area).Take(4).Select(f => f.Source).ToList();
            if(fams.Count == 0) return null;
            while(fams.Count < 4) fams.Add(fams[fams.Count - 1]);
            return fams.ToArray();
        }

        static readonly string[] GradientKinds = { "髮梢染", "下半段", "左右分色", "前後分色" };
        static readonly string[] GradientKindShort = { "髮梢", "上下", "左右", "前後" };
        bool innerOpen = true;

        void DrawHairEffects(CCHairSettings h)
        {
            int left = CCHairSettings.MaxGradients - h.gradients.Count;
            CCUI.BeginCard(T("髮型效果"), left > 0 ? F("由上往下疊加。漸層還能再加 {0} 層。", left) : T("由上往下疊加。漸層已經加滿了。"), null, false, () =>
            {
                if(GUILayout.Button(new GUIContent(T("＋ 加入效果"), T("內側色、髮梢染、下半段、左右分色、前後分色")), EditorStyles.miniPullDown, GUILayout.Width(96f)))
                {
                    var menu = new GenericMenu();
                    if(h.inner) menu.AddDisabledItem(new GUIContent(T("內側色（已加入）")));
                    else menu.AddItem(new GUIContent(T("內側色")), false, () => { Undo.RecordObject(working, "lilMCR Color Changer"); h.inner = true; innerOpen = true; EditorUtility.SetDirty(working); regen = true; Repaint(); });
                    menu.AddSeparator("");
                    for(int k = 0; k < GradientKinds.Length; k++)
                    {
                        CCGradientKind kind = (CCGradientKind)k;
                        if(left <= 0) menu.AddDisabledItem(new GUIContent(T(GradientKinds[k])));
                        else menu.AddItem(new GUIContent(T(GradientKinds[k])), false, () => { Undo.RecordObject(working, "lilMCR Color Changer"); AddPresetGradient(h, kind); EditorUtility.SetDirty(working); regen = true; Repaint(); });
                    }
                    menu.ShowAsContext();
                }
            });

            if(!h.inner && h.gradients.Count == 0)
                EditorGUILayout.LabelField(T("還沒有效果。按右上角的「＋ 加入效果」：內側色是靠近頭皮那一側的頭髮換色，漸層可以從髮梢、上下、左右或前後漸變。"), EditorStyles.wordWrappedMiniLabel);

            if(h.inner) DrawInnerRow(h);
            DrawGradientRows(h);
            if(h.gradients.Count > 0)
            {
                Color current = h.gradients.FirstOrDefault(g => g != null && !g.keepB) != null ? h.gradients.First(g => g != null && !g.keepB).colorB : Color.clear;
                CCUI.SubHeading(T("漸層的顏色"));
                DrawAccentSuggestions(h, c => { foreach(var g in h.gradients) if(g != null && !g.keepB) g.colorB = c; }, current);
            }
            CCUI.EndCard();
        }

        bool EffectHeader(ref bool enabled, bool open, string name, Action<Rect> preview, Action onRemove, Rect? grip = null)
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                if(grip.HasValue) GUILayout.Space(16f);
                enabled = CCUI.Switch(enabled);
                GUILayout.Space(4f);
                Rect pr = GUILayoutUtility.GetRect(44f, 18f, GUILayout.Width(44f));
                if(Event.current.type == EventType.Repaint) preview(new Rect(pr.x, pr.y + 3f, pr.width, 12f));
                GUILayout.Space(4f);
                EnsureStyles();
                var st = enabled ? s_effectHeaderStyle : s_effectHeaderMutedStyle;
                Rect nameRect = GUILayoutUtility.GetRect(new GUIContent(name), st, GUILayout.ExpandWidth(true));
                Event e = Event.current;
                if(e.type == EventType.ContextClick && nameRect.Contains(e.mousePosition))
                {
                    var menu = new GenericMenu();
                    menu.AddItem(new GUIContent(T("移除這個效果")), false, () => { Undo.RecordObject(working, "lilMCR Color Changer"); onRemove(); EditorUtility.SetDirty(working); regen = true; Repaint(); });
                    menu.ShowAsContext();
                    e.Use();
                }
                if(GUI.Button(nameRect, new GUIContent((open ? "▾ " : "▸ ") + name, T("點一下展開或收合；右鍵可以移除")), st)) open = !open;
            }
            return open;
        }

        bool RemoveLink()
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                EnsureStyles();
                var st = s_removeLinkStyle;
                Rect r = GUILayoutUtility.GetRect(new GUIContent(T("移除這個效果")), st);
                EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
                return GUI.Button(r, T("移除這個效果"), st);
            }
        }

        void DrawInnerRow(CCHairSettings h)
        {
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bool on = true;
                innerOpen = EffectHeader(ref on, innerOpen, T("內側色"), r =>
                {
                    CCUI.RoundRectCorners(new Rect(r.x, r.y, r.width * 0.5f, r.height), h.color, new Vector4(6f, 0f, 0f, 6f));
                    CCUI.RoundRectCorners(new Rect(r.x + r.width * 0.5f, r.y, r.width * 0.5f, r.height), h.innerColor, new Vector4(0f, 6f, 6f, 0f));
                }, () => h.inner = false);
                if(!on) { h.inner = false; GUI.changed = true; return; }
                if(!innerOpen) return;
                EditorGUILayout.LabelField(T("從外面不太看得到、靠近頭皮那一側的頭髮換成另一個顏色。頭髮擺動或從下面看時會露出來。"), EditorStyles.wordWrappedMiniLabel);
                h.innerColor = EditorGUILayout.ColorField(new GUIContent(T("內側的顏色")), h.innerColor, true, false, false, GUILayout.Height(22f));
                DrawAccentSuggestions(h, c => h.innerColor = c, h.innerColor);
                h.innerRange = CCUI.EndsSlider(new GUIContent(T("範圍")), h.innerRange, -1f, 1f, 0f, T("只有最內側"), T("延伸到外側"));
                h.innerSoftness = CCUI.EndsSlider(new GUIContent(T("交界")), h.innerSoftness, 0f, 1f, 0.5f, T("清楚"), T("柔和"));
                if(RemoveLink()) { h.inner = false; GUI.changed = true; }
            }
        }

        int dragGradient = -1;
        readonly List<Rect> gradientRowRects = new List<Rect>();

        void DrawGradientRows(CCHairSettings h)
        {
            int remove = -1;
            Event ev = Event.current;
            if(ev.type == EventType.Repaint) gradientRowRects.Clear();
            for(int i = 0; i < h.gradients.Count; i++)
            {
                CCGradient g = h.gradients[i];
                int index = i;
                Rect row = EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                if(ev.type == EventType.Repaint)
                {
                    gradientRowRects.Add(row);
                    if(dragGradient == i) CCUI.RoundRect(row, MacaronGUI.Accent, 4f, 2f);
                }
                Rect grip = new Rect(row.x + 4f, row.y + 4f, 14f, 18f);
                bool open = openGradients.Contains(g);
                bool en = g.enabled;
                bool no = EffectHeader(ref en, open, T(GradientKinds[(int)g.kind]), r => DrawGradientBar(r, g, h), () => { openGradients.Remove(g); h.gradients.Remove(g); }, grip);
                if(h.gradients.Count > 1) GripHandle(grip, index);
                if(en != g.enabled) { g.enabled = en; GUI.changed = true; }
                if(no != open) { if(no) openGradients.Add(g); else openGradients.Remove(g); }
                if(no)
                {
                    g.kind = (CCGradientKind)CCUI.ChoiceRow(new GUIContent(T("方向")), (int)g.kind, CCText.TA(GradientKindShort));
                    GUILayout.Space(2f);
                    GradientStrip(g, h, EndNames(g.kind));
                    g.strength = CCUI.EndsSlider(new GUIContent(T("濃度")), g.strength, 0f, 1f, 1f, T("淡"), T("滿"));
                    if(g.kind != CCGradientKind.Tips)
                        g.perMesh = CCUI.LabeledSwitch(T("每一束各自計算"), g.perMesh,
                            T("開：每一塊分開的髮束、髮片各自從自己的一端算起。\n關：整頭頭髮當成一塊來算。"));
                    if(session.HasEarTail) g.includeEarTail = CCUI.LabeledSwitch(T("耳朵・尾巴也套用"), g.includeEarTail);
                    if(RemoveLink()) remove = i;
                }
                EditorGUILayout.EndVertical();
            }
            if(remove >= 0) { openGradients.Remove(h.gradients[remove]); h.gradients.RemoveAt(remove); GUI.changed = true; }

            if(dragGradient >= 0)
            {
                if(ev.type == EventType.MouseDrag && gradientRowRects.Count == h.gradients.Count)
                {
                    int target = dragGradient;
                    for(int k = 0; k < gradientRowRects.Count; k++)
                        if(ev.mousePosition.y >= gradientRowRects[k].yMin && ev.mousePosition.y <= gradientRowRects[k].yMax) target = k;
                    if(target != dragGradient)
                    {
                        var moved = h.gradients[dragGradient];
                        h.gradients.RemoveAt(dragGradient);
                        h.gradients.Insert(target, moved);
                        dragGradient = target;
                        GUI.changed = true;
                    }
                    ev.Use();
                    Repaint();
                }
                else if(ev.rawType == EventType.MouseUp)
                {
                    dragGradient = -1;
                    GUIUtility.hotControl = 0;
                    Repaint();
                }
            }
        }

        void GripHandle(Rect grip, int index)
        {
            EditorGUIUtility.AddCursorRect(grip, MouseCursor.Pan);
            if(Event.current.type == EventType.Repaint)
            {
                Color c = CCUI.Muted;
                for(int y = 0; y < 3; y++)
                    for(int x = 0; x < 2; x++)
                        CCUI.RoundRect(new Rect(grip.x + 3f + x * 5f, grip.y + 4f + y * 4.5f, 2.5f, 2.5f), c, 1.25f);
            }
            GUI.Label(grip, new GUIContent("", T("拖曳可以調整順序（上面的先套用）")));
            int id = GUIUtility.GetControlID(FocusType.Passive, grip);
            Event e = Event.current;
            if(e.type == EventType.MouseDown && e.button == 0 && grip.Contains(e.mousePosition))
            {
                dragGradient = index;
                GUIUtility.hotControl = id;
                e.Use();
            }
        }

        void GradientStrip(CCGradient g, CCHairSettings h, string[] ends)
        {
            Rect area = GUILayoutUtility.GetRect(10f, 68f, GUILayout.ExpandWidth(true));
            Rect bar = new Rect(area.x + 12f, area.y + 2f, area.width - 24f, 18f);
            if(Event.current.type == EventType.Repaint)
            {
                DrawGradientBar(bar, g, h);
                CCUI.RoundRect(bar, CCUI.CardBorder, 9f, 1f);
                EnsureStyles();
                GUI.Label(new Rect(bar.x, area.yMax - 12f, 80f, 12f), T(ends[0]), s_stripEndLeftStyle);
                GUI.Label(new Rect(bar.xMax - 80f, area.yMax - 12f, 80f, 12f), T(ends[1]), s_stripEndRightStyle);
            }
            float s = g.start, en = g.end;
            StripStop(bar, ref s, 0f, en - 0.02f, ref g.keepA, ref g.colorA, h.color, 0);
            StripStop(bar, ref en, s + 0.02f, 1f, ref g.keepB, ref g.colorB, h.color, 1);
            if(s != g.start || en != g.end) { g.start = s; g.end = en; GUI.changed = true; }
        }

        void StripStop(Rect bar, ref float pos, float min, float max, ref bool keep, ref Color color, Color hair, int which)
        {
            float x = bar.x + bar.width * pos;
            Rect notch = new Rect(x - 6f, bar.y - 2f, 12f, bar.height + 6f);
            Rect swatch = new Rect(Mathf.Clamp(x - 14f, bar.x - 12f, bar.xMax - 16f), bar.yMax + 5f, 28f, 16f);
            Rect chip = new Rect(swatch.x - 2f, swatch.yMax + 1f, 32f, 12f);
            int id = GUIUtility.GetControlID(FocusType.Passive, notch);
            Event e = Event.current;
            if(e.type == EventType.Repaint)
            {
                bool hot = GUIUtility.hotControl == id;
                CCUI.RoundRect(new Rect(x - 3f, bar.y - 3f, 6f, bar.height + 6f), Color.white, 3f);
                CCUI.RoundRect(new Rect(x - 3f, bar.y - 3f, 6f, bar.height + 6f), hot ? MacaronGUI.Accent : new Color(0f, 0f, 0f, 0.5f), 3f, hot ? 2f : 1f);
            }
            EditorGUIUtility.AddCursorRect(notch, MouseCursor.ResizeHorizontal);
            switch(e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if(e.button == 0 && notch.Contains(e.mousePosition)) { GUIUtility.hotControl = id; e.Use(); }
                    break;
                case EventType.MouseDrag:
                    if(GUIUtility.hotControl == id)
                    {
                        pos = Mathf.Clamp((e.mousePosition.x - bar.x) / bar.width, Mathf.Max(0f, min), Mathf.Min(1f, max));
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if(GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
            }
            Color shown = keep ? hair : color;
            Color picked = EditorGUI.ColorField(swatch, GUIContent.none, shown, false, false, false);
            if(picked != shown) { color = picked; keep = false; GUI.changed = true; }
            EnsureStyles();
            var cs = keep ? s_chipAccentStyle : s_chipMutedStyle;
            if(GUI.Button(chip, new GUIContent((keep ? "● " : "○ ") + T("髮色"), T("這一端用頭髮本來的顏色")), cs)) { keep = !keep; GUI.changed = true; }
            GUI.Label(new Rect(x - 6f, bar.y - 2f, 12f, bar.height + 6f), new GUIContent("", which == 0 ? T("拖曳：從這裡開始變色") : T("拖曳：到這裡變完")));
        }

        void AddPresetGradient(CCHairSettings h, CCGradientKind kind)
        {
            switch(kind)
            {
                case CCGradientKind.Tips: AddGradient(h, kind, true, h.color, false, h.pop, 0.35f, 0.9f); break;
                case CCGradientKind.Hem: AddGradient(h, kind, true, h.color, false, h.pop, 0.45f, 0.9f); break;
                case CCGradientKind.LeftRight: AddGradient(h, kind, true, h.color, false, new Color(0.95f, 0.95f, 0.97f), 0.46f, 0.54f); break;
                default: AddGradient(h, kind, true, h.color, false, new Color(0.30f, 0.28f, 0.40f), 0.4f, 0.65f); break;
            }
        }

        static string[] EndNames(CCGradientKind k)
        {
            switch(k)
            {
                case CCGradientKind.Tips: return new[] { "靠髮根", "靠髮梢" };
                case CCGradientKind.Hem: return new[] { "上段", "下段" };
                case CCGradientKind.LeftRight: return new[] { "左", "右" };
                default: return new[] { "前", "後" };
            }
        }

        void AddGradient(CCHairSettings h, CCGradientKind kind, bool keepA, Color a, bool keepB, Color b, float start, float end)
        {
            var g = new CCGradient { kind = kind, keepA = keepA, colorA = a, keepB = keepB, colorB = b, start = start, end = end, strength = 1f };
            h.gradients.Add(g);
            openGradients.Add(g);
            GUI.changed = true;
        }

        static void DrawGradientBar(Rect r, CCGradient g, CCHairSettings h)
        {
            if(Event.current.type != EventType.Repaint) return;
            Color hairBase = h.recolor ? h.color : Color.gray;
            Color a = g.keepA ? hairBase : g.colorA, b = g.keepB ? hairBase : g.colorB;
            const int steps = 16;
            for(int i = 0; i < steps; i++)
            {
                float t = (i + 0.5f) / steps;
                float s = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(g.start, g.end, t));
                Color c = Color.Lerp(hairBase, Color.Lerp(a, b, s), g.strength);
                if(!g.enabled) c = Color.Lerp(c, Color.gray, 0.6f);
                float rad = r.height * 0.5f;
                var radii = new Vector4(i == 0 ? rad : 0f, i == steps - 1 ? rad : 0f, i == steps - 1 ? rad : 0f, i == 0 ? rad : 0f);
                CCUI.RoundRectCorners(new Rect(r.x + r.width * i / steps, r.y, r.width / steps + 0.5f, r.height), c, radii);
            }
        }

        void DrawFinish()
        {
            Rect line = GUILayoutUtility.GetRect(10f, 1f, GUILayout.ExpandWidth(true));
            if(Event.current.type == EventType.Repaint) EditorGUI.DrawRect(line, CCUI.CardBorder);
            GUILayout.Space(4f);
            bool nothing = !working.outfit.enabled && !working.hair.enabled && !working.eyes.recolor
                        && !(working.partGroups != null && working.partGroups.Any(g => g != null && g.enabled && g.parts.Count > 0));
#if !LILMCR_NDMF
            EditorGUILayout.HelpBox(T("「套用」需要 NDMF（安裝 Modular Avatar 等工具時會一起裝好）。沒有 NDMF 時請用右邊的「烘焙成新貼圖」。"), MessageType.Warning);
#endif
            using(new EditorGUILayout.HorizontalScope())
            {
                float half = (EditorGUIUtility.currentViewWidth - 34f - 24f) / 2f;
                if(IsDraft)
                {
                    using(new EditorGUI.DisabledScope(nothing))
                    using(new EditorGUILayout.VerticalScope(GUILayout.Width(half)))
                    {
                        if(MacaronGUI.BigButton(new GUIContent(nothing ? T("先選好顏色再套用") : T("✓ 套用（上傳時自動換色）"), T("在角色底下加入「lilMCR Color Changer」物件，設定存在物件上。上傳或進入 Play 時才產生換色後的貼圖，原本的貼圖和材質都不會被改。")), 34f))
                        {
                            ApplyNonDestructive();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                else
                {
                    using(new EditorGUILayout.VerticalScope(GUILayout.Height(34f), GUILayout.Width(half)))
                    {
                        GUILayout.FlexibleSpace();
                        CCUI.Status(new Color(0.45f, 0.85f, 0.55f), F("已套用，設定在「{0}」物件上（刪掉它就取消換色）。記得存檔場景。", working.gameObject.name));
                        GUILayout.FlexibleSpace();
                    }
                }
                using(new EditorGUI.DisabledScope(nothing))
                {
                    if(GUILayout.Button(new GUIContent(T("烘焙成新貼圖"), F("現在就把換色結果做成 PNG 和材質（存到 {0}/{1}/），換到角色上。可以 Undo。", CCOutput.GeneratedFolder, CCSession.SafeFileName(target.name))), GUILayout.Width(half), GUILayout.Height(34f)))
                        EditorApplication.delayCall += DoExport;
                }
                if(GUILayout.Button(new GUIContent("⋯", T("更多：遮罩圖、移除換色元件")), GUILayout.Width(34f), GUILayout.Height(34f)))
                {
                    var menu = new GenericMenu();
                    bool outfitOn = session.HasOutfit && working.outfit.enabled;
                    if(outfitOn) menu.AddItem(new GUIContent(T("遮罩圖（繪圖軟體用）…")), false, () => EditorApplication.delayCall += DoMasks);
                    else menu.AddDisabledItem(new GUIContent(T("遮罩圖（繪圖軟體用）…")));
                    if(!IsDraft)
                    {
                        menu.AddSeparator("");
                        menu.AddItem(new GUIContent(T("移除換色元件")), false, () => EditorApplication.delayCall += RemoveComponent);
                    }
                    menu.ShowAsContext();
                }
            }
            GUILayout.Space(4f);
        }

        TargetDraft applied;

        void ApplyNonDestructive()
        {
            applied = new TargetDraft { owner = target, json = JsonUtility.ToJson(working), initialized = true };
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Color Changer");
            Transform parent = CCMaterials.IsAvatarRoot(target) ? MacaronContainer.EnsureRoot(target) : target.transform;
            var holder = new GameObject(MacaronColorChanger.HolderName);
            Undo.RegisterCreatedObjectUndo(holder, "lilMCR Color Changer");
            Undo.SetTransformParent(holder.transform, parent, false, "lilMCR Color Changer");
            holder.transform.localPosition = Vector3.zero;
            holder.transform.localRotation = Quaternion.identity;
            holder.transform.localScale = Vector3.one;
            holder.transform.SetAsLastSibling();
            var comp = Undo.AddComponent<MacaronColorChanger>(holder);
            // Record the settings too, so a redo brings them back with the component.
            Undo.RecordObject(comp, "lilMCR Color Changer");
            EditorUtility.CopySerialized(working, comp);
            comp.scope = target.transform;
            EditorUtility.SetDirty(comp);
            Undo.CollapseUndoOperations(group);
            DestroyDraft();
            working = comp;
            EditorGUIUtility.PingObject(holder);
            ShowNotification(new GUIContent(T("已套用：上傳時會自動換色")));
            regen = true;
        }

        void RemoveComponent()
        {
            if(IsDraft || working == null) return;
            if(!EditorUtility.DisplayDialog("lilMCR Color Changer", T("移除 lilMCR Color Changer 元件？之後上傳就不會再換色（目前的顏色設定會留在視窗裡）。"), T("移除"), T("取消"))) return;
            var holder = new GameObject("lilMCR Color Changer (draft)") { hideFlags = HideFlags.HideAndDontSave };
            var draft = holder.AddComponent<MacaronColorChanger>();
            EditorUtility.CopySerialized(working, draft);
            DestroyApplied(working);
            draftHolder = holder;
            working = draft;
            regen = true;
            Repaint();
        }

        static void DestroyApplied(MacaronColorChanger comp)
        {
            GameObject go = comp.gameObject;
            Transform parent = go.transform.parent;
            bool holderOnly = comp.Scope != go && go.name != MacaronContainer.RootName
                && go.transform.childCount == 0 && go.GetComponents<Component>().Length == 2;
            if(holderOnly)
            {
                Undo.DestroyObjectImmediate(go);
                if(parent != null && parent.name == MacaronContainer.RootName && parent.parent != null)
                    MacaronContainer.CleanupEmptyRoot(parent.parent.gameObject);
            }
            else Undo.DestroyObjectImmediate(comp);
        }

        void DoExport()
        {
            if(!EditorUtility.DisplayDialog("lilMCR Color Changer",
                F("把換色結果烘焙成新貼圖，存到 {0}，並換到「{1}」的材質上（可以 Undo）。\n\n之後想再調整，請按「重新解析」。", CCOutput.GeneratedFolder + "/" + CCSession.SafeFileName(target.name), target.name)
                + (IsDraft ? "" : "\n\n" + T("已套用的換色元件會一起移除，避免上傳時又換一次色。")), T("烘焙"), T("取消"))) return;
            try
            {
                EditorUtility.DisplayProgressBar("lilMCR Color Changer", T("烘焙中…"), 0.5f);
                CCPreview.Stop();
                string folder;
                using(CCSession.Result r = session.Generate(working, null, true))
                {
                    folder = CCOutput.Export(session, r, target.name);
                }
                if(!IsDraft)
                {
                    var holder = new GameObject("lilMCR Color Changer (draft)") { hideFlags = HideFlags.HideAndDontSave };
                    var draft = holder.AddComponent<MacaronColorChanger>();
                    EditorUtility.CopySerialized(working, draft);
                    DestroyApplied(working);
                    draftHolder = holder;
                    working = draft;
                }
                working.outfit.enabled = false;
                working.hair.enabled = false;
                working.eyes.recolor = false;
                working.eyes.lashMode = 0;
                working.eyes.browMode = 0;
                if(working.partGroups != null) foreach(var g in working.partGroups) if(g != null) g.enabled = false;
                analyzed = false;
                if(session != null) { session.Dispose(); session = null; }
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(folder));
            }
            catch(Exception e)
            {
                Debug.LogException(e);
                EditorUtility.DisplayDialog("lilMCR Color Changer", e.Message, "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        void DoMasks()
        {
            string folder = EditorUtility.SaveFolderPanel(T("遮罩圖要存在哪裡"), Application.dataPath, "");
            if(string.IsNullOrEmpty(folder)) return;
            folder = System.IO.Path.Combine(folder, CCSession.SafeFileName(target.name) + "_ColorMasks_" + DateTime.Now.ToString("yyMMdd-HHmmss"));
            try
            {
                EditorUtility.DisplayProgressBar("lilMCR Color Changer", T("輸出中…"), 0.5f);
                CCOutput.ExportMasks(session, working.outfit, folder);
                EditorUtility.RevealInFinder(folder);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }
}
