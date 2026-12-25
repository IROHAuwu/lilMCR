using System;
using System.Collections.Generic;
using System.Linq;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// lilMCR Menu Studio: the avatar's final expressions menu on an 8-slot wheel. Drag to reorder, drop on the middle of
    /// a slot to make a folder, create controls, style names, pick icons. Every edit is an ordinary MA object.
    /// </summary>
    [CustomEditor(typeof(MacaronMenuStudioRoot))]
    internal sealed class MacaronMenuStudioRootEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            MacaronGUI.Banner("lilMCR Menu Studio", MSText.T("這個物件裡是 Avatar 自己的選單（MA 物件）。"));
            ML.LanguagePopup();
            if (MacaronGUI.BigButton(MSText.T("開啟 Menu Studio"), 28)) MenuStudioWindow.OpenFor(((Component)target).GetComponentInParent<VRCAvatarDescriptor>(true));
        }
    }

    internal sealed class MenuStudioWindow : EditorWindow
    {
        const float WheelSize = 380f;
        const float IconHalf = 23f;     // wheel icons are 46 px, about VRChat's icon-to-slot ratio
        const float DwellSeconds = 0.3f;
        const float DragStartPixels = 6f;

        // New V2 EditorPrefs keys (strictly isolated so existing user EditorPrefs are never overwritten)
        const string PrefIconScale = "lilMCR.MenuStudio.IconScale";
        const string PrefMoreLabel = "lilMCR.MenuStudio.MoreLabel";
        const string PrefShowMoreIndex = "lilMCR.MenuStudio.ShowMoreIndex";

        VRCAvatarDescriptor avatar;
        MSModel model;
        MSDoctor doctor;
        MSPage page;
        int split;                     // which VRChat page of the current menu (MA splits over 8)
        MSSlot selected;
        bool needsRebuild = true;
        bool forceNextRebuild = true;
        bool doctorDirty = true;
        int lastFingerprint;
        double lastBuild;
        bool previewMode;
        bool showDoctor;
        bool showDisplaySettings;
        float iconScale = 1f;
        string moreLabel = "";
        bool showMoreIndex;
        Vector2 rightScroll;
        string renameBuffer;
        MSSlot renameFor;
        bool focusRename;

        // drag state
        MSSlot dragSlot;
        Vector2 dragStart;
        bool dragging;
        bool overTrash;
        // reorder preview: where each slot is drawn (eased toward its place in the order it would have after the drop)
        readonly Dictionary<MSSlot, float> slotAngle = new Dictionary<MSSlot, float>();
        int previewHole = -1;          // wheel sector the dragged slot would land in (-1 = no reorder preview)          // the dragged slot is over the trash can under the wheel
        Vector2 trashCenter;
        const float TrashRadius = 22f;
        int hoverSector = -1;
        double hoverSince;
        int hoverZone;                 // -1 before, 1 after, 0 middle
        bool groupReady;
        // drag look: the picked slot follows the mouse as a semi-transparent bubble, the hole stays behind
        Vector2 dragMouse;
        double dragBeganAt;
        float[] hoverAnim = new float[0];   // per-slot hover highlight, eased
        double lastAnimTime;
        bool animating;
        // after a drop: the bubble glides to where the slot went and fades
        double dropAnimAt = -1;
        Vector2 dropFrom, dropTo;
        MSSlot dropSlot;
        const float GhostRadius = 30f;
        const float PickupSeconds = 0.12f;
        const float DropSeconds = 0.16f;

        // per-control preview
        float radialT;
        Vector2 puppetXY;
        int cycleState;

        // icon studio
        GameObject captureTarget;
        float captureYaw, capturePitch, captureZoom = 1f;
        Color iconTint = Color.white;
        bool showIconLibrary, showIconStudio;
        object panelsFor;   // the selection the icon library / capture panels were opened for

        // exclusive group
        bool showExclusive, showMore;
        // what the open panel lists, collected once per model: the scan of the avatar is too much for every GUI event
        HashSet<string> exclusiveParams;
        List<KeyValuePair<string, ModularAvatarMenuItem>> exclusiveRows;
        MSModel exclusiveFor;
        int externalHover = -1;     // slot under a Hierarchy drag (-1 = none)
        int externalFrac = -1;      // -1 before / 1 after

        static GUIStyle s_slotLabel, s_centerLabel, s_crumb, s_badge;
        static GUIStyle s_slotShadow;

        [MenuItem(MacaronCore.MenuRoot + "Menu Studio メニュー編集", false, 60)]
        static void Open()
        {
            var w = GetWindow<MenuStudioWindow>();
            w.titleContent = new GUIContent("Menu Studio");
            w.minSize = new Vector2(760, 560);
            w.PickFromSelection();
            w.Show();
        }

        public static void OpenFor(VRCAvatarDescriptor a)
        {
            var w = GetWindow<MenuStudioWindow>();
            w.titleContent = new GUIContent("Menu Studio");
            w.minSize = new Vector2(760, 560);
            if (a != null)
            {
                if (a != w.avatar) MSPreview.EndAll();
                w.avatar = a; w.page = null; w.selected = null; w.needsRebuild = true;
            }
            w.Show();
        }

        void OnEnable()
        {
            iconScale = Mathf.Clamp(EditorPrefs.GetFloat(PrefIconScale, 1f), 0.7f, 1.4f);
            moreLabel = EditorPrefs.GetString(PrefMoreLabel, "");
            showMoreIndex = EditorPrefs.GetBool(PrefShowMoreIndex, false);

            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            MacaronUndoHelper.Subscribe(ForceDirty);
            Undo.postprocessModifications += OnPostprocessModifications;
            Selection.selectionChanged += OnSelection;
            MSPreview.Ended += OnPreviewEnded;
            wantsMouseMove = true;
        }

        void OnDisable()
        {
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            MacaronUndoHelper.Unsubscribe(ForceDirty);
            Undo.postprocessModifications -= OnPostprocessModifications;
            Selection.selectionChanged -= OnSelection;
            MSPreview.Ended -= OnPreviewEnded;
            MSPreview.EndAll();
        }

        void OnPreviewEnded()
        {
            previewMode = false;
            Repaint();
        }

        void ForceDirty()
        {
            exclusiveFor = null;
            forceNextRebuild = true;
            doctorDirty = true;
            needsRebuild = true;
            Repaint();
        }

        void OnHierarchyChanged()
        {
            if (model != null) model.boneAncestors = null;
            if (avatar == null) return;
            if (needsRebuild || forceNextRebuild) { Repaint(); return; }

            int fp = MSModel.ComputeHierarchyFingerprint(avatar);
            if (!forceNextRebuild && fp == lastFingerprint) return;
            needsRebuild = true;
            Repaint();
        }

        static bool IrrelevantToMenu(UndoPropertyModification mod)
        {
            var pm = mod.currentValue;
            if (pm == null) return false;
            var target = pm.target;
            if (target is Material || target is Texture || target is AnimationClip) return true;
            string path = pm.propertyPath ?? "";
            if (target is Transform)
                return path.StartsWith("m_Local", StringComparison.Ordinal) ||
                       path.StartsWith("m_ConstrainProportionsScale", StringComparison.Ordinal);
            return target is SkinnedMeshRenderer && path.StartsWith("m_BlendShapeWeights", StringComparison.Ordinal);
        }

        UndoPropertyModification[] OnPostprocessModifications(UndoPropertyModification[] mods)
        {
            if (avatar == null || mods == null) return mods;
            for (int i = 0; i < mods.Length; i++)
            {
                if (IrrelevantToMenu(mods[i])) continue;
                var target = mods[i].currentValue != null ? mods[i].currentValue.target : null;
                var comp = target as Component;
                var go = target as GameObject;
                Transform tr = comp != null ? comp.transform : (go != null ? go.transform : null);
                if (tr == null || tr.IsChildOf(avatar.transform))
                {
                    if (model != null) model.boneAncestors = null;
                    forceNextRebuild = true;
                    doctorDirty = true;
                    needsRebuild = true;
                    break;
                }
            }
            return mods;
        }

        void OnSelection()
        {
            if (avatar == null) PickFromSelection();
        }

        void PickFromSelection()
        {
            var go = Selection.activeGameObject;
            if (go == null) return;
            var d = go.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (d != null && d != avatar) { MSPreview.EndAll(); avatar = d; page = null; selected = null; ForceDirty(); }
        }

        void Update()
        {
            if (dragging || needsRebuild || animating) Repaint();   // dwell timer, animations, throttled rebuild
        }

        void Rebuild()
        {
            needsRebuild = false;
            forceNextRebuild = false;
            lastBuild = EditorApplication.timeSinceStartup;
            lastFingerprint = MSModel.ComputeHierarchyFingerprint(avatar);

            object pageKey = page != null ? page.key : null;
            string pageVfPath = page != null ? page.vfFolderPath : null;
            int keepSplit = split;
            var selItem = selected != null ? selected.item : null;
            var selTarget = selected != null ? selected.installTarget : null;
            var selAsset = selected != null ? selected.asset : null;
            int selIndex = selected != null ? selected.assetIndex : -1;
            string selVfPath = selected != null ? selected.vfCurrentPath : null;
            var selVfComp = selected != null ? selected.vfComponent : null;
            var selLiComp = selected != null ? selected.liComponent : null;
            int selLiCostumeIdx = selected != null ? selected.liCostumeIndex : -1;

            model = avatar != null ? new MSModel(avatar) : null;
            doctor = avatar != null ? MSDoctor.Analyze(avatar, model, showDoctor) : null;
            doctorDirty = !showDoctor;
            bannerExtracted = MSModel.FindAvatarMenuRoot(avatar) != null;
            bannerShown = avatar != null && (!bannerExtracted || MSEdit.HasMenuAssets(avatar));
            bannerAdoptable = bannerExtracted ? null : MSEdit.FindAdoptable(avatar);

            page = null;
            if (model != null)
            {
                if (pageKey != null) model.pages.TryGetValue(pageKey, out page);
                if (page == null && !string.IsNullOrEmpty(pageVfPath))
                {
                    foreach (var p in model.pages.Values)
                        if (string.Equals(p.vfFolderPath, pageVfPath, StringComparison.Ordinal)) { page = p; break; }
                }
                if (page == null) page = model.root;
            }
            split = page != null ? Mathf.Clamp(keepSplit, 0, page.SplitPages(moreLabel, showMoreIndex).Count - 1) : 0;
            selected = null;
            if (page != null)
            {
                // Two VRCFury toggles may have one path: the one of the same component first.
                if (selVfComp != null && !string.IsNullOrEmpty(selVfPath))
                    selected = page.slots.Find(s => s.vfComponent == selVfComp && string.Equals(s.vfCurrentPath, selVfPath, StringComparison.Ordinal));
                if (selected == null) foreach (var s in page.slots)
                {
                    if ((selItem != null && s.item == selItem && s.installTarget == selTarget)
                        || (!string.IsNullOrEmpty(selVfPath) && string.Equals(s.vfCurrentPath, selVfPath, StringComparison.Ordinal))
                        || (selLiComp != null && s.liComponent == selLiComp && s.liCostumeIndex == selLiCostumeIdx)
                        || (selItem == null && selAsset != null && s.asset == selAsset && s.assetIndex == selIndex))
                    { selected = s; break; }
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------------

        void OnGUI()
        {
            InitStyles();
            // the icon library and capture panels belong to one item: picking another one closes them
            object current = selected == null ? null : selected.item != null ? (object)selected.item : selected.liComponent != null ? (object)(selected.liComponent.GetInstanceID() + ":" + selected.liCostumeIndex) : selected.vfComponent != null ? (object)(selected.vfComponent.GetInstanceID() + ":" + selected.vfCurrentPath) : selected.asset != null ? (object)selected.asset : selected;
            if (!Equals(current, panelsFor))
            {
                panelsFor = current;
                showIconLibrary = false;
                showIconStudio = false;
                captureTarget = null;
                MSFx.ClearCache();
                // the dial / pad preview belongs to the item too
                if (MSPreview.Active) MSPreview.StopSampling();
                if (!previewMode) MSPreview.ClearDriveParams();
                radialT = -1f;
                puppetXY = Vector2.zero;
                cycleState = 0;
            }
            MacaronGUI.Banner("lilMCR Menu Studio", MSText.T("用 8 格圓盤整理 Expression 選單；結果都是一般的 MA 物件。"));
            if (ML.LanguagePopup()) exclusiveFor = null;

            using (new EditorGUILayout.HorizontalScope())
            {
                var a = (VRCAvatarDescriptor)EditorGUILayout.ObjectField(MSText.T("Avatar"), avatar, typeof(VRCAvatarDescriptor), true);
                if (a != avatar) { MSPreview.EndAll(); previewMode = false; avatar = a; page = null; selected = null; ForceDirty(); }
                if (GUILayout.Button(MSText.T("重新整理"), GUILayout.Width(80))) ForceDirty();
                showDisplaySettings = GUILayout.Toggle(showDisplaySettings, new GUIContent(EditorGUIUtility.IconContent("_Popup").image, MSText.T("顯示與分頁設定")), GUI.skin.button, GUILayout.Width(28));
            }
            if (showDisplaySettings) DrawDisplaySettings();
            if (avatar == null)
            {
                EditorGUILayout.HelpBox(MSText.T("請在 Hierarchy 選擇 Avatar，或拖到上面的欄位。"), MessageType.Info);
                return;
            }
            // Hierarchy changes come in bursts (dragging in the Scene): rebuild at most four times a second during Layout.
            if (model == null || (needsRebuild && EditorApplication.timeSinceStartup - lastBuild > 0.25))
            {
                if (Event.current.type == EventType.Layout) Rebuild();
                else Repaint();
            }
            if (model == null || page == null) return;

            DrawOwnMenuBanner();

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(WheelSize + 10)))
                {
                    DrawBreadcrumb();
                    DrawPreviewBar();
                    DrawWheel();
                    DrawToolbar();
                }
                using (var sv = new EditorGUILayout.ScrollViewScope(rightScroll))
                {
                    rightScroll = sv.scrollPosition;
                    DrawProperties();
                }
            }
            DrawDoctor();
        }

        static void InitStyles()
        {
            if (s_slotLabel != null) return;
            s_slotLabel = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter, wordWrap = true, clipping = TextClipping.Clip, richText = true, fontSize = 11 };
            s_slotLabel.normal.textColor = Color.white;
            s_slotShadow = new GUIStyle(s_slotLabel);
            s_slotShadow.normal.textColor = new Color(0f, 0f, 0f, 0.7f);
            s_centerLabel = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = true, fontSize = 12 };
            s_centerLabel.normal.textColor = Color.white;
            s_crumb = new GUIStyle(EditorStyles.miniButton) { fontStyle = FontStyle.Bold };
            s_badge = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 9 };
            s_badge.normal.textColor = Color.white;
        }

        void DrawDisplaySettings()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    float nextScale = EditorGUILayout.Slider(MSText.T("圖示預覽大小"), iconScale, 0.7f, 1.4f);
                    if (!Mathf.Approximately(nextScale, iconScale))
                    {
                        iconScale = nextScale;
                        EditorPrefs.SetFloat(PrefIconScale, iconScale);
                    }
                    if (GUILayout.Button(MSText.T("重設"), GUILayout.Width(48)))
                    {
                        iconScale = 1f;
                        EditorPrefs.SetFloat(PrefIconScale, iconScale);
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    float labelWidth = EditorGUIUtility.labelWidth;
                    EditorGUIUtility.labelWidth = Mathf.Max(labelWidth, EditorStyles.label.CalcSize(new GUIContent(MSText.T("分頁按鈕名稱（空白＝預設）"))).x + 6f);
                    string nextLabel = EditorGUILayout.TextField(MSText.T("分頁按鈕名稱（空白＝預設）"), moreLabel);
                    EditorGUIUtility.labelWidth = labelWidth;
                    if (nextLabel != moreLabel)
                    {
                        moreLabel = nextLabel ?? "";
                        EditorPrefs.SetString(PrefMoreLabel, moreLabel);
                    }
                    bool nextIdx = EditorGUILayout.ToggleLeft(MSText.T("顯示頁碼"), showMoreIndex, GUILayout.Width(Mathf.Max(84f, EditorStyles.label.CalcSize(new GUIContent(MSText.T("顯示頁碼"))).x + 22f)));
                    if (nextIdx != showMoreIndex)
                    {
                        showMoreIndex = nextIdx;
                        EditorPrefs.SetBool(PrefShowMoreIndex, showMoreIndex);
                    }
                }
            }
        }

        // read in Rebuild: scanning the avatar for them on every GUI event costs a lot
        bool bannerExtracted, bannerShown;
        GameObject bannerAdoptable;

        void DrawOwnMenuBanner()
        {
            if (!bannerShown) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var adoptable = bannerAdoptable;
                EditorGUILayout.LabelField(bannerExtracted ? MSText.T("還有選單沒有轉成可編輯。") : MSText.T("這個選單還不能編輯。"), EditorStyles.boldLabel);
                if (MacaronGUI.BigButton(MSText.T("開始編輯"), 26))
                {
                    MSEdit.ConvertAllToObjects(avatar);
                    needsRebuild = true;
                    GUIUtility.ExitGUI();
                }
                if (adoptable != null && GUILayout.Button(MSText.F("改用現有的「{0}」作為自己的選單", adoptable.name)))
                {
                    MSEdit.Adopt(adoptable);
                    needsRebuild = true;
                    GUIUtility.ExitGUI();
                }
            }
        }

        void DrawBreadcrumb()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var path = MSModel.PathTo(page);
                for (int i = 0; i < path.Count; i++)
                {
                    string label = i == 0 ? MSText.T("根選單") : MSEdit.PlainName(path[i].title);
                    if (string.IsNullOrEmpty(label)) label = "…";
                    if (GUILayout.Button(label, s_crumb, GUILayout.MaxWidth(110))) Navigate(path[i]);
                    if (i < path.Count - 1) GUILayout.Label("›", GUILayout.Width(10));
                }
                GUILayout.FlexibleSpace();
            }
            var pages = page.SplitPages(moreLabel, showMoreIndex);
            if (pages.Count > 1)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(MSText.F("超過 8 格，VRChat 會分成 {0} 頁：", pages.Count), EditorStyles.miniLabel);
                    for (int i = 0; i < pages.Count; i++)
                        if (GUILayout.Toggle(split == i, (i + 1).ToString(), EditorStyles.miniButton, GUILayout.Width(26)) && split != i) { split = i; selected = null; }
                    GUILayout.FlexibleSpace();
                }
            }
        }

        void Navigate(MSPage p)
        {
            if (p == null) return;
            page = p;
            split = 0;
            selected = null;
            showExclusive = false;
            MSPreview.StopSampling();
            if (!previewMode) MSPreview.ClearDriveParams();
        }

        // ---------------------------------------------------------------------------------------------------------------
        // The wheel

        // VRChat-like wheel colors (dark teal ring, grey center).
        static readonly Color WheelEdge = new Color(0.055f, 0.16f, 0.17f);
        static readonly Color WheelInner = new Color(0.12f, 0.30f, 0.31f);
        static readonly Color WheelRim = new Color(0.14f, 0.36f, 0.37f);
        static readonly Color WheelCenter = new Color(0.22f, 0.23f, 0.26f);
        static readonly Color WheelCenterRing = new Color(0.30f, 0.31f, 0.35f);

        static readonly System.Text.RegularExpressions.Regex s_tag = new System.Text.RegularExpressions.Regex("<(/?)([a-zA-Z-]+)(=[^>]*)?>");

        /// <summary>
        /// A control name as VRChat shows it, for the wheel: bold / italic / color / size / mark / underline / strikethrough are kept (size scaled to the
        /// wheel), other tags dropped, and a center-title line (voffset) left out — the center shows that.
        /// </summary>
        static string WheelText(string raw, bool keepColor)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var lines = raw.Split('\n');
            var keep = new System.Text.StringBuilder();
            foreach (var line in lines)
            {
                if (line.IndexOf("voffset", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (keep.Length > 0) keep.Append('\n');
                keep.Append(line);
            }
            return s_tag.Replace(keep.ToString(), mt =>
            {
                string tag = mt.Groups[2].Value.ToLowerInvariant();
                bool close = mt.Groups[1].Value == "/";
                if (tag == "b" || tag == "i" || tag == "mark" || tag == "u" || tag == "s") return mt.Value;
                if (tag == "color") return keepColor ? mt.Value : "";
                if (tag == "size")
                {
                    if (close) return "</size>";
                    float v;
                    string arg = mt.Groups[3].Value.TrimStart('=').Trim((char)34, ' ', '%');
                    if (!float.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) return "<size=11>";
                    // VRChat's control label is about 24 units; the wheel label is 11 px.
                    return "<size=" + Mathf.Clamp(Mathf.RoundToInt(v * 11f / 24f), 6, 22) + ">";
                }
                return "";
            });
        }

        /// <summary>VRChat's submenu badge: a dark round chip with a list (three dots and lines) at the icon's corner.</summary>
        static void DrawSubmenuBadge(Vector2 at)
        {
            Handles.BeginGUI();
            Handles.color = new Color(0f, 0f, 0f, 0.35f);
            Handles.DrawSolidDisc(at + new Vector2(0f, 1f), Vector3.forward, 9.5f);
            Handles.color = new Color(0.26f, 0.27f, 0.30f);
            Handles.DrawSolidDisc(at, Vector3.forward, 9f);
            Handles.EndGUI();
            for (int i = -1; i <= 1; i++)
            {
                float y = at.y + i * 3.5f - 1f;
                EditorGUI.DrawRect(new Rect(at.x - 5f, y, 2f, 2f), Color.white);
                EditorGUI.DrawRect(new Rect(at.x - 2f, y, 7f, 2f), Color.white);
            }
        }

        struct MSDecor { public int kind; public int start, end; public Color color; }   // kind 0 mark, 1 underline, 2 strikethrough

        /// <summary>
        /// Draws a label with VRChat's rich text. IMGUI has no mark / u / s, so those tags are taken out of the string and
        /// drawn by hand: each span is located with the style's own cursor positions (line by line, so wrapped text works).
        /// </summary>
        static void ShadowLabel(Rect r, string rich, GUIStyle style, GUIStyle shadow)
        {
            var decor = new List<MSDecor>();
            var open = new List<MSDecor>();
            var sb = new System.Text.StringBuilder();
            int last = 0;
            foreach (System.Text.RegularExpressions.Match mt in s_tag.Matches(rich ?? ""))
            {
                sb.Append(rich, last, mt.Index - last);
                last = mt.Index + mt.Length;
                string tag = mt.Groups[2].Value.ToLowerInvariant();
                int kind = tag == "mark" ? 0 : tag == "u" ? 1 : tag == "s" ? 2 : -1;
                if (kind < 0) { sb.Append(mt.Value); continue; }
                if (mt.Groups[1].Value != "/")
                {
                    Color c = kind == 0 ? new Color(1f, 1f, 0f, 0.5f) : Color.white;
                    string arg = mt.Groups[3].Value.TrimStart('=').Trim((char)34, ' ');
                    Color parsed;
                    if (arg.Length > 0 && ColorUtility.TryParseHtmlString(arg, out parsed)) c = parsed;
                    open.Add(new MSDecor { kind = kind, start = sb.Length, color = c });
                }
                else
                {
                    for (int k = open.Count - 1; k >= 0; k--)
                        if (open[k].kind == kind) { var d = open[k]; d.end = sb.Length; decor.Add(d); open.RemoveAt(k); break; }
                }
            }
            sb.Append(rich ?? "", last, (rich ?? "").Length - last);
            foreach (var d in open) { var e = d; e.end = sb.Length; decor.Add(e); }
            string text = sb.ToString();
            var content = new GUIContent(text);

            if (Event.current.type == EventType.Repaint)
                foreach (var d in decor) if (d.kind == 0) DrawDecor(r, style, content, d);
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), s_tag.Replace(text, mt => mt.Groups[2].Value.ToLowerInvariant() == "color" ? "" : mt.Value), shadow);
            GUI.Label(r, text, style);
            if (Event.current.type == EventType.Repaint)
                foreach (var d in decor) if (d.kind != 0) DrawDecor(r, style, content, d);
        }

        static void DrawDecor(Rect r, GUIStyle style, GUIContent content, MSDecor d)
        {
            if (d.end <= d.start) return;
            float lineH = style.lineHeight > 0 ? style.lineHeight : 13f;
            Color old = GUI.color;
            float x0 = 0f, x1 = 0f, y = float.MinValue;
            for (int i = d.start; i <= d.end; i++)
            {
                Vector2 p = style.GetCursorPixelPosition(r, content, i);
                bool newLine = y != float.MinValue && Mathf.Abs(p.y - y) > 1f;
                if (newLine || i == d.end)
                {
                    if (!newLine) x1 = p.x;
                    FillDecor(d, x0, x1, y, lineH, old.a);
                    if (!newLine) break;
                    y = float.MinValue;
                }
                if (y == float.MinValue) { y = p.y; x0 = p.x; }
                x1 = p.x;
            }
            GUI.color = old;
        }

        static void FillDecor(MSDecor d, float x0, float x1, float y, float h, float alpha)
        {
            if (x1 - x0 < 0.5f) return;
            Color c = d.color; c.a *= alpha;
            if (d.kind == 0) EditorGUI.DrawRect(new Rect(x0 - 1f, y, x1 - x0 + 2f, h), c);
            else EditorGUI.DrawRect(new Rect(x0, d.kind == 1 ? y + h - 2f : y + h * 0.5f, x1 - x0, 1f), c);
        }

        Vector2 WheelSlotCenter(Rect rect, int count, int k)
        {
            Vector2 c = rect.center;
            float R = WheelSize * 0.5f - 6f;
            float r = R * 0.3f;
            float a = 360f / (count + 1);
            return c + Dir(k * a) * (r + (R - r) * 0.52f);
        }

        static Vector2 Dir(float degrees)
        {
            float r = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(r), -Mathf.Cos(r));
        }

        static readonly Color PreviewAmber = new Color(1f, 0.72f, 0.3f);

        void DrawPreviewBar()
        {
            if (!previewMode) return;
            var bar = GUILayoutUtility.GetRect(10, 20, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(bar, new Color(PreviewAmber.r, PreviewAmber.g, PreviewAmber.b, 0.85f));
            var st = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter };
            st.normal.textColor = new Color(0.2f, 0.12f, 0f);
            GUI.Label(bar, MSText.T("預覽中（不會改到預設值）"), st);
        }

        void DrawWheel()
        {
            var pages = page.SplitPages(moreLabel, showMoreIndex);
            split = Mathf.Clamp(split, 0, pages.Count - 1);
            var shown = pages[split];
            int offset = 0;
            for (int i = 0; i < split; i++) offset += MSPage.MaxControls - 1;

            Rect rect = GUILayoutUtility.GetRect(WheelSize, WheelSize, GUILayout.Width(WheelSize), GUILayout.Height(WheelSize));
            Vector2 c = rect.center;
            float R = WheelSize * 0.5f - 6f;
            float r = R * 0.3f;
            int m = shown.Count + 1;                    // + Back at the top
            float a = 360f / m;
            var e = Event.current;
            bool pro = EditorGUIUtility.isProSkin;

            // hit test
            int sector = -1;
            float frac = 0;
            bool inCenter = false;
            if (rect.Contains(e.mousePosition))
            {
                Vector2 v = e.mousePosition - c;
                float dist = v.magnitude;
                if (dist < r) inCenter = true;
                else if (dist <= R)
                {
                    float ang = Mathf.Atan2(v.x, -v.y) * Mathf.Rad2Deg;
                    if (ang < 0) ang += 360f;
                    sector = Mathf.RoundToInt(ang / a) % m;
                    float start = sector * a - a * 0.5f;
                    float rel = ang - start;
                    if (rel < 0) rel += 360f;
                    if (rel > 360f - 0.001f) rel -= 360f;
                    frac = Mathf.Clamp01(rel / a);
                }
            }

            // While a slot is dragged onto an edge, show the order it would have after the drop.
            var order = shown;
            previewHole = -1;
            if (dragging && dragSlot != null && !overTrash && !groupReady && sector > 0 && hoverZone != 0 && MSEdit.CanDropIntoPage(dragSlot, page))
            {
                int from = shown.IndexOf(dragSlot);
                if (from >= 0)
                {
                    int to = sector - 1 + (hoverZone > 0 ? 1 : 0);
                    if (from < to) to--;
                    int last = shown.Count - 1;
                    if (shown.Count > 0 && shown[last].kind == MSSlotKind.More) last--;   // the next-page slot stays last
                    to = Mathf.Clamp(to, 0, Mathf.Max(0, last));
                    order = new List<MSSlot>(shown);
                    order.RemoveAt(from);
                    order.Insert(to, dragSlot);
                    previewHole = to + 1;
                }
            }

            if (e.type == EventType.Repaint)
            {
                // Eased hover highlight per slot (no snapping when the mouse crosses slots).
                double now = EditorApplication.timeSinceStartup;
                float dt = Mathf.Clamp((float)(now - lastAnimTime), 0f, 0.1f);
                lastAnimTime = now;
                if (hoverAnim.Length != m) hoverAnim = new float[m];
                animating = false;
                for (int k = 0; k < m; k++)
                {
                    float target = k == sector ? 1f : 0f;
                    hoverAnim[k] = Mathf.MoveTowards(hoverAnim[k], target, dt * 10f);
                    if (hoverAnim[k] > 0f && hoverAnim[k] < 1f) animating = true;
                }
                // Folder dwell also while the mouse rests (no drag events then).
                if (dragging && hoverZone == 0 && sector > 0 && sector <= shown.Count && shown[sector - 1] != dragSlot
                    && shown[sector - 1].kind != MSSlotKind.More && now - hoverSince > DwellSeconds)
                    groupReady = true;
                if (dropAnimAt >= 0 && now - dropAnimAt < DropSeconds) animating = true;
                if (slotAngle.Count > 64) slotAngle.Clear();
                float ease = 1f - Mathf.Exp(-dt * 16f);
                for (int j = 0; j < order.Count; j++)
                {
                    float target = (j + 1) * a, cur;
                    if (!slotAngle.TryGetValue(order[j], out cur)) cur = target;
                    cur = Mathf.Lerp(cur, target, ease);
                    if (Mathf.Abs(cur - target) < 0.2f) cur = target; else animating = true;
                    slotAngle[order[j]] = cur;
                }

                Handles.BeginGUI();
                if (previewMode)
                {
                    Handles.color = PreviewAmber;
                    Handles.DrawSolidDisc(c, Vector3.forward, R + 6);
                }
                // VRChat look: teal ring with a soft radial gradient, thin dividers, grey center with rings.
                Handles.color = WheelRim;
                Handles.DrawSolidDisc(c, Vector3.forward, R + 3);
                const int bands = 24;
                for (int b = 0; b < bands; b++)
                {
                    float t = (float)b / (bands - 1);
                    Handles.color = Color.Lerp(WheelEdge, WheelInner, Mathf.SmoothStep(0f, 1f, t));
                    Handles.DrawSolidDisc(c, Vector3.forward, Mathf.Lerp(R, r, t));
                }
                for (int k = 0; k < m; k++)
                {
                    MSSlot s = k == 0 ? null : order[k - 1];
                    float lift = 0f;
                    if (k < hoverAnim.Length) lift += 0.08f * hoverAnim[k];
                    if (s != null && s == selected) lift += 0.14f;
                    Color over = new Color(0.6f, 1f, 1f, lift);     // a lighter teal, as VRChat highlights
                    if (dragging && s != null && s == dragSlot) over = new Color(0f, 0f, 0f, 0.45f);    // where it goes (or the hole left behind)
                    if (dragging && k == sector && groupReady && k > 0) over = new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.55f);
                    if (!dragging && k == externalHover && k > 0 && DragAndDrop.objectReferences.Length > 0
                        && s != null && s.PropertiesEditable && s.type == VRCExpressionsMenu.Control.ControlType.Toggle)
                        over = new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.55f);
                    if (over.a <= 0.001f) continue;
                    Handles.color = over;
                    Vector2 from = Dir(k * a - a * 0.5f);
                    Handles.DrawSolidArc(c, Vector3.forward, new Vector3(from.x, from.y, 0), a, R);
                }
                Handles.color = new Color(1f, 1f, 1f, 0.07f);
                for (int k = 0; k < m; k++)
                {
                    Vector2 d = Dir(k * a - a * 0.5f);
                    Handles.DrawAAPolyLine(1.5f, new Vector3(c.x + d.x * r, c.y + d.y * r), new Vector3(c.x + d.x * R, c.y + d.y * R));
                }
                Handles.color = new Color(0.08f, 0.2f, 0.21f);
                Handles.DrawSolidDisc(c, Vector3.forward, r + 3);
                Handles.color = WheelCenter;
                Handles.DrawSolidDisc(c, Vector3.forward, r);
                Handles.color = WheelCenterRing;
                foreach (float f in new[] { 0.62f, 0.42f, 0.22f }) Handles.DrawWireDisc(c, Vector3.forward, r * f);
                // Hierarchy drag: where the new toggle will go
                if (!dragging && externalHover > 0 && externalHover <= shown.Count && externalHover == sector && DragAndDrop.objectReferences.Length > 0
                    && !(shown[externalHover - 1].PropertiesEditable && shown[externalHover - 1].type == VRCExpressionsMenu.Control.ControlType.Toggle))
                {
                    float edge = externalFrac > 0 ? sector * a + a * 0.5f : sector * a - a * 0.5f;
                    Vector2 d = Dir(edge);
                    Handles.color = MacaronGUI.AccentDark;
                    Handles.DrawAAPolyLine(6f, new Vector3(c.x + d.x * r, c.y + d.y * r), new Vector3(c.x + d.x * R, c.y + d.y * R));
                }
                Handles.EndGUI();
            }

            // labels and icons
            float iconHalf = IconHalf * iconScale;
            for (int k = 0; k < m; k++)
            {
                float ang = k * a;
                float eased;
                if (k > 0 && slotAngle.TryGetValue(shown[k - 1], out eased)) ang = eased;
                Vector2 d = Dir(ang);
                Vector2 p = c + d * (r + (R - r) * 0.52f);
                if (k == 0)
                {
                    // the top slot: a red "no" sign at the outermost level (nothing to go back to), else VRChat's back icon
                    if (page.IsRoot && split == 0)
                    {
                        var block = MSIcons.UI("Block");
                        if (block != null) GUI.DrawTexture(new Rect(p.x - iconHalf, p.y - iconHalf, iconHalf * 2, iconHalf * 2), block, ScaleMode.ScaleToFit, true);
                        continue;
                    }
                    var back = MSIcons.UI("Back");
                    if (back != null) GUI.DrawTexture(new Rect(p.x - iconHalf, p.y - iconHalf - 8, iconHalf * 2, iconHalf * 2), back, ScaleMode.ScaleToFit, true);
                    ShadowLabel(new Rect(p.x - 40, p.y + (back != null ? iconHalf - 6 : -8), 80, 16), split > 0 ? MSText.T("上一頁") : MSText.T("返回"), s_slotLabel, s_slotShadow);
                    continue;
                }
                var s = shown[k - 1];
                var icon = s.kind == MSSlotKind.More ? MSIcons.UI("More") : s.icon;
                Color oldGui = GUI.color;
                if (dragging && s == dragSlot) GUI.color = new Color(1f, 1f, 1f, 0.35f);   // a faint placeholder where it will land
                if (icon != null) GUI.DrawTexture(new Rect(p.x - iconHalf, p.y - iconHalf - 8, iconHalf * 2, iconHalf * 2), icon, ScaleMode.ScaleToFit, true);
                string name = WheelText(s.name, true);
                if (s.kind == MSSlotKind.More) name = s.name;
                if (string.IsNullOrEmpty(MSEdit.PlainName(name))) name = "<color=#9aa>" + MSText.T("（留白）") + "</color>";
                ShadowLabel(new Rect(p.x - 40, p.y + (icon != null ? iconHalf - 6 : -8), 80, 34), name, s_slotLabel, s_slotShadow);
                // source badge (SPS / VF / LI) or mint/grey dot
                string badge = s.kind == MSSlotKind.More ? "" : s.SourceBadge;
                if (!string.IsNullOrEmpty(badge))
                {
                    Color badgeCol = s.IsSps ? new Color(0.92f, 0.48f, 0.25f, 0.9f)
                        : (s.IsVrcFury ? new Color(0.55f, 0.42f, 0.95f, 0.9f)
                        : new Color(0.18f, 0.68f, 0.52f, 0.9f));
                    Rect br = new Rect(p.x - iconHalf - 2f, p.y - iconHalf - 12f, badge.Length * 6.5f + 6f, 13f);
                    EditorGUI.DrawRect(br, badgeCol);
                    GUI.Label(br, badge, s_badge);
                }
                else
                {
                    Color mark = s.kind == MSSlotKind.More ? Color.clear : s.Foreign ? MacaronGUI.Mint : !s.PropertiesEditable ? new Color(0.6f, 0.6f, 0.65f) : Color.clear;
                    if (mark.a > 0f) EditorGUI.DrawRect(new Rect(p.x - 3, p.y - iconHalf - 16, 6, 6), mark);
                }
                if (previewMode && s.type == VRCExpressionsMenu.Control.ControlType.Toggle && (s.item != null || !string.IsNullOrEmpty(s.parameter)))
                {
                    bool on = MSPreview.IsSlotOn(s, avatar);
                    Rect dot = new Rect(p.x + iconHalf - 6, p.y - iconHalf - 10, 8, 8);
                    EditorGUI.DrawRect(new Rect(dot.x - 1, dot.y - 1, dot.width + 2, dot.height + 2), new Color(0f, 0f, 0f, 0.65f));
                    EditorGUI.DrawRect(dot, on ? new Color(0.4f, 1f, 0.5f) : new Color(0.4f, 0.4f, 0.45f));
                }
                if (s.IsSubMenu && s.kind != MSSlotKind.More) DrawSubmenuBadge(new Vector2(p.x + iconHalf - 4, p.y + iconHalf - 14));
                GUI.color = oldGui;
            }

            // center: title preview or menu name
            var title = MSModel.TitleFor(page, avatar);
            string center = title != null && title.titleEnabled && !string.IsNullOrEmpty(title.text)
                ? "<color=#" + ColorUtility.ToHtmlStringRGB(title.color) + ">" + (title.bold ? "<b>" + title.text + "</b>" : title.text) + "</color>"
                : (page.IsRoot ? "Expressions" : MSEdit.PlainName(page.title));
            GUI.Label(new Rect(c.x - r + 4, c.y - r + 4, (r - 4) * 2, (r - 4) * 2), center, s_centerLabel);
            if (page.slots.Count == 0 && page.Editable)
                GUI.Label(new Rect(c.x - R * 0.8f, c.y + r + 8, R * 1.6f, 36), MSText.T("從 Hierarchy 拖衣服或物件到這裡"), s_slotLabel);

            // trash can under the wheel: drop a slot on it to delete it
            Rect trashRow = GUILayoutUtility.GetRect(WheelSize, TrashRadius * 2f + 8f, GUILayout.Width(WheelSize));
            trashCenter = new Vector2(trashRow.center.x, trashRow.center.y);
            if (e.type == EventType.Repaint) DrawTrash();

            if (e.type == EventType.Repaint) DrawDragGhost(c, R, r, a, shown, sector);

            HandleWheelInput(e, rect, shown, offset, sector, frac, inCenter);
        }

        /// <summary>Only Menu Studio's own items (and VRCFury items via delete/hide) can be thrown away; accessory/asset/LI clothing cannot.</summary>
        static bool CanTrash(MSSlot s)
        {
            if (s == null || s.kind == MSSlotKind.More) return false;
            if (s.IsVrcFury) return !string.IsNullOrEmpty(s.vfCurrentPath) || !string.IsNullOrEmpty(s.vfSourcePath);
            return s.item != null && s.PropertiesEditable && !s.IsLilycal
                && (s.installTarget != null || !MSLilycal.IsProtectedTransform(s.item.transform, s.ownerModel));
        }

        void DrawTrash()
        {
            bool live = dragging && CanTrash(dragSlot);
            bool hot = live && overTrash;
            float rad = TrashRadius * (hot ? 1.15f : 1f);
            Handles.BeginGUI();
            Handles.color = new Color(0f, 0f, 0f, 0.3f);
            Handles.DrawSolidDisc(trashCenter + new Vector2(0f, 2f), Vector3.forward, rad + 1f);
            Handles.color = hot ? new Color(0.85f, 0.30f, 0.32f) : live ? new Color(0.36f, 0.22f, 0.24f) : WheelCenter;
            Handles.DrawSolidDisc(trashCenter, Vector3.forward, rad);
            Handles.color = hot ? new Color(1f, 0.6f, 0.6f) : new Color(1f, 1f, 1f, live ? 0.35f : 0.12f);
            Handles.DrawWireDisc(trashCenter, Vector3.forward, rad);
            Handles.EndGUI();
            var icon = MSIcons.UI("Trash");
            if (icon != null)
            {
                Color old = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, live ? 1f : 0.45f);
                float h = rad * 1.25f;
                GUI.DrawTexture(new Rect(trashCenter.x - h * 0.5f, trashCenter.y - h * 0.5f, h, h), icon, ScaleMode.ScaleToFit, true);
                GUI.color = old;
            }
        }

        /// <summary>Deletes (or hides for VRCFury prefab/asset items) a slot dropped on the trash. One Undo step.</summary>
        void TrashSlot(MSSlot s)
        {
            int inside = s.submenu != null ? s.submenu.slots.Count : 0;
            bool isHideOnly = s.IsVrcFury && (s.kind != MSSlotKind.VrcFuryToggle || !MSVrcFury.CanDirectDestroyComponent(s.vfComponent));
            string confirm = isHideOnly
                ? MSText.F("要把「{0}」從選單中隱藏嗎？（可用 Ctrl+Z 復原）", MSEdit.PlainName(s.name))
                : MSText.F("「{0}」裡面還有 {1} 個項目，一起刪除？", MSEdit.PlainName(s.name), inside);
            int hidden = !s.IsVrcFury && (s.installTarget == null || MSEdit.IsItemOfAccessory(s)) ? MSVrcFury.CountUndeletable(s.submenu) : 0;
            if (hidden > 0) confirm += "\n\n" + MSText.F("其中 {0} 個 VRCFury 項目不能刪除，只會從選單隱藏。", hidden);
            if ((isHideOnly || inside > 0) && !EditorUtility.DisplayDialog("Menu Studio", confirm, isHideOnly ? MSText.T("從選單隱藏") : MSText.T("刪除"), MSText.T("取消")))
                return;
            Restructure(new[] { s }, () =>
            {
                MSEdit.Delete(s, avatar);
                if (selected == s) selected = null;
                ShowNotification(new GUIContent(isHideOnly ? MSText.T("已從選單隱藏（Ctrl+Z 可復原）") : MSText.T("已刪除（Ctrl+Z 可復原）")), 1.5f);
                return true;
            }, true);
        }

        /// <summary>
        /// The dragged slot as a semi-transparent bubble under the mouse (picked up with a small grow), a ring that fills
        /// while it rests on another slot ("make a folder"), and after a drop a short glide to where it went.
        /// </summary>
        void DrawDragGhost(Vector2 c, float R, float r, float a, List<MSSlot> shown, int sector)
        {
            double now = EditorApplication.timeSinceStartup;
            MSSlot s = null;
            Vector2 pos;
            float alpha = 0.85f;
            float scale = 1f;
            if (dragging && dragSlot != null)
            {
                s = dragSlot;
                pos = dragMouse + new Vector2(0f, -4f);
                float t = Mathf.Clamp01((float)(now - dragBeganAt) / PickupSeconds);
                if (t < 1f) animating = true;
                scale = Mathf.Lerp(0.8f, 1f, 1f - (1f - t) * (1f - t));
                if (overTrash && CanTrash(s)) { scale *= 0.75f; alpha = 0.6f; }
            }
            else if (dropAnimAt >= 0 && dropSlot != null && now - dropAnimAt < DropSeconds)
            {
                s = dropSlot;
                float t = Mathf.Clamp01((float)(now - dropAnimAt) / DropSeconds);
                float ease = 1f - (1f - t) * (1f - t);
                pos = Vector2.Lerp(dropFrom, dropTo, ease);
                alpha = 0.85f * (1f - t);
                scale = Mathf.Lerp(1f, 0.85f, ease);
            }
            else return;

            float rad = GhostRadius * scale;
            bool pro = EditorGUIUtility.isProSkin;
            Color fill = Color.Lerp(WheelInner, Color.white, 0.12f);
            Handles.BeginGUI();
            Handles.color = new Color(0f, 0f, 0f, 0.22f * alpha);
            Handles.DrawSolidDisc(pos + new Vector2(0f, 4f), Vector3.forward, rad + 2f);
            Handles.color = new Color(fill.r, fill.g, fill.b, alpha);
            Handles.DrawSolidDisc(pos, Vector3.forward, rad);
            Handles.color = new Color(1f, 1f, 1f, 0.6f * alpha);
            Handles.DrawWireDisc(pos, Vector3.forward, rad);
            // folder dwell: a ring that fills, solid when the folder will be made
            if (dragging && hoverZone == 0 && sector > 0 && sector <= shown.Count && shown[sector - 1] != dragSlot && shown[sector - 1].kind != MSSlotKind.More)
            {
                float prog = groupReady ? 1f : Mathf.Clamp01((float)(now - hoverSince) / DwellSeconds);
                if (prog < 1f) animating = true;
                Handles.color = MacaronGUI.AccentDark;
                int segs = Mathf.Max(2, Mathf.CeilToInt(48 * prog));
                var pts = new Vector3[segs + 1];
                for (int i = 0; i <= segs; i++)
                {
                    float ang = 360f * prog * i / segs;
                    Vector2 d = Dir(ang);
                    pts[i] = new Vector3(pos.x + d.x * (rad + 4f), pos.y + d.y * (rad + 4f), 0f);
                }
                Handles.DrawAAPolyLine(4f, pts);
            }
            Handles.EndGUI();

            Color oldGui = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            if (s.icon != null) GUI.DrawTexture(new Rect(pos.x - 17 * scale, pos.y - 24 * scale, 34 * scale, 34 * scale), s.icon, ScaleMode.ScaleToFit, true);
            string name = WheelText(s.name, true);
            if (string.IsNullOrEmpty(MSEdit.PlainName(name))) name = MSText.T("（留白）");
            if (dragging && groupReady) name = MSText.T("合成資料夾");
            ShadowLabel(new Rect(pos.x - 40, pos.y + (s.icon != null ? 11 : -8) * scale, 80, 30), name, s_slotLabel, s_slotShadow);
            GUI.color = oldGui;
        }

        void HandleWheelInput(Event e, Rect rect, List<MSSlot> shown, int offset, int sector, float frac, bool inCenter)
        {
            int wheelControlId = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.DragExited || (e.type == EventType.DragUpdated && !rect.Contains(e.mousePosition)))
            {
                if (externalHover != -1) { externalHover = -1; Repaint(); }
            }
            // Hierarchy objects dropped on the wheel: onto a toggle = add them to it, elsewhere = a new toggle.
            if ((e.type == EventType.DragUpdated || e.type == EventType.DragPerform) && rect.Contains(e.mousePosition) && !dragging)
            {
                var objs = new List<GameObject>();
                foreach (var o in DragAndDrop.objectReferences) { var go = o as GameObject; if (go != null) objs.Add(go); }
                int hover = objs.Count > 0 && page.Editable ? sector : -1;
                int ef = frac > 0.5f ? 1 : -1;
                if (hover != externalHover || ef != externalFrac) { externalHover = hover; externalFrac = ef; Repaint(); }
                if (objs.Count > 0 && page.Editable)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    if (e.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        MSSlot onto = sector > 0 ? shown[sector - 1] : null;
                        int index = sector > 0 ? offset + sector - 1 + (frac > 0.5f ? 1 : 0) : int.MaxValue;
                        var dropPage = page;
                        // Dialogs are not shown inside the drag event itself.
                        EditorApplication.delayCall += () => MSPreview.WithOriginals(() => DropObjects(dropPage, index, onto, objs));
                        GUIUtility.ExitGUI();
                    }
                    e.Use();
                }
                return;
            }

            switch (e.type)
            {
                case EventType.MouseDown:
                    if (!rect.Contains(e.mousePosition)) return;
                    if (e.button == 1 && sector > 0 && sector <= shown.Count)
                    {
                        var ctxSlot = shown[sector - 1];
                        if (ctxSlot.kind != MSSlotKind.More)
                        {
                            selected = ctxSlot;
                            ShowSlotContextMenu(ctxSlot);
                            e.Use();
                        }
                        return;
                    }
                    if (e.button != 0) return;
                    if (inCenter)
                    {
                        if (split > 0) split--;
                        else if (page.parent != null) Navigate(page.parent);
                        e.Use();
                        return;
                    }
                    if (sector == 0)
                    {
                        if (split > 0) split--;
                        else if (page.parent != null) Navigate(page.parent);
                        e.Use();
                        return;
                    }
                    if (sector > 0)
                    {
                        var s = shown[sector - 1];
                        if (s.kind == MSSlotKind.More && s.submenu != null) { Navigate(s.submenu); e.Use(); return; }
                        if (s.kind == MSSlotKind.More) { split++; selected = null; e.Use(); return; }
                        selected = s;
                        renameFor = null;
                        showExclusive = false;
                        dragSlot = s;
                        dragStart = e.mousePosition;
                        if (e.clickCount == 2 && s.submenu != null) { Navigate(s.submenu); dragSlot = null; }
                        else if (previewMode && (s.type == VRCExpressionsMenu.Control.ControlType.Toggle || s.type == VRCExpressionsMenu.Control.ControlType.Button) && (s.item != null || !string.IsNullOrEmpty(s.parameter)))
                            MSPreview.ToggleSlot(s, avatar);
                        GUIUtility.hotControl = wheelControlId;
                        e.Use();
                    }
                    break;

                case EventType.MouseDrag:
                    if (dragSlot == null) return;
                    if (!dragging && (e.mousePosition - dragStart).magnitude > DragStartPixels && (MSEdit.CanMove(dragSlot) || dragSlot.NeedsUnpack))
                    {
                        dragging = true;
                        dragBeganAt = EditorApplication.timeSinceStartup;
                    }
                    dragMouse = e.mousePosition;
                    if (dragging)
                    {
                        Repaint();
                        overTrash = (e.mousePosition - trashCenter).magnitude <= TrashRadius + 8f;
                        if (overTrash) { hoverSector = -1; groupReady = false; e.Use(); break; }
                        int zone = frac < 0.25f ? -1 : frac > 0.75f ? 1 : 0;
                        if (sector != hoverSector || zone != hoverZone)
                        {
                            hoverSector = sector;
                            hoverZone = zone;
                            hoverSince = EditorApplication.timeSinceStartup;
                            groupReady = false;
                        }
                        // Folder only after a short, still dwell on the middle of another control.
                        if (zone == 0 && sector > 0 && shown[sector - 1] != dragSlot && shown[sector - 1].kind != MSSlotKind.More
                            && EditorApplication.timeSinceStartup - hoverSince > DwellSeconds && e.delta.magnitude < 3f)
                            groupReady = true;
                        e.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (dragSlot == null) return;
                    if (dragging && overTrash)
                    {
                        var gone = dragSlot;
                        if (CanTrash(gone))
                        {
                            dropSlot = gone;
                            dropFrom = e.mousePosition + new Vector2(0f, -4f);
                            dropTo = trashCenter;
                            dropAnimAt = EditorApplication.timeSinceStartup;
                            animating = true;
                            EditorApplication.delayCall += () => TrashSlot(gone);   // dialogs are not shown inside the mouse event
                        }
                        else ShowNotification(new GUIContent(MSText.T("配件或選單資產的項目不能刪除")), 1.5f);
                    }
                    else if (dragging)
                    {
                        // Glide the bubble into the slot it lands on (or back home when dropped outside).
                        dropSlot = dragSlot;
                        dropFrom = e.mousePosition + new Vector2(0f, -4f);
                        dropTo = previewHole > 0 ? WheelSlotCenter(rect, shown.Count, previewHole)
                            : sector > 0 ? WheelSlotCenter(rect, shown.Count, sector) : WheelSlotCenter(rect, shown.Count, shown.IndexOf(dragSlot) + 1);
                        dropAnimAt = EditorApplication.timeSinceStartup;
                        animating = true;
                        var src0 = dragSlot; var shown0 = shown; int off0 = offset, sec0 = sector, zone0 = hoverZone; bool group0 = groupReady;
                        var dst0 = sec0 > 0 && sec0 <= shown0.Count ? shown0[sec0 - 1] : null;
                        var involved = new List<MSSlot> { src0 };
                        bool mergeChoice = group0 && dst0 != null && src0.IsSubMenu && dst0.IsSubMenu;   // asks later, per choice
                        if (group0 && dst0 != null && dst0 != src0 && !mergeChoice) involved.Add(dst0);
                        if (!mergeChoice && involved.Exists(x => AsksUnpackToMove(x)))
                            EditorApplication.delayCall += () => Restructure(involved, () => { Drop(src0, shown0, off0, sec0, group0, zone0); return true; });
                        else MSPreview.WithOriginals(() => Drop(src0, shown0, off0, sec0, group0, zone0));
                    }
                    dragSlot = null;
                    dragging = false;
                    overTrash = false;
                    groupReady = false;
                    hoverSector = -1;
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
            }
        }

        /// <summary>
        /// Runs a move / delete / merge. Slots inside a prefab's own content are unpacked first (after asking); the unpack
        /// and the action are one Undo step.
        /// </summary>
        /// <summary>Moving needs an unpack only when the slot cannot be placed with an Install Target instead.</summary>
        static bool AsksUnpackToMove(MSSlot s) { return s != null && s.NeedsUnpack && !MSEdit.CanMove(s); }

        /// <summary>Deleting or emptying the object itself needs an unpack whenever it is a prefab's own child.</summary>
        static bool AsksUnpackToChange(MSSlot s) { return s != null && s.NeedsUnpack && (s.installTarget == null || MSEdit.IsItemOfAccessory(s)); }

        void Restructure(IList<MSSlot> slots, Func<bool> action, bool changesObject = false)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Menu Studio");
            var ts = new List<Transform>();
            string label = "";
            foreach (var s in slots)
            {
                if (!(changesObject ? AsksUnpackToChange(s) : AsksUnpackToMove(s))) continue;
                ts.Add(s.item.transform);
                if (label.Length == 0) label = MSEdit.PlainName(s.name);
            }
            MSPreview.WithOriginals(() =>
            {
                if (ts.Count > 0 && !MSEdit.EnsureRestructurable(ts, avatar != null ? avatar.gameObject : null, label)) return;
                if (action()) ForceDirty();
            });
            Undo.CollapseUndoOperations(group);
        }

        void Drop(MSSlot src, List<MSSlot> shown, int offset, int sector, bool groupReady, int hoverZone)
        {
            int part = offset / (MSPage.MaxControls - 1);
            if (sector == 0 && part > 0)
            {
                // Onto Previous: the end of the page before.
                if (MSEdit.MoveOnWheel(src, page, offset, part - 1, avatar)) ForceDirty();
                return;
            }
            if (sector == 0 && page.parent != null && MSEdit.CanDropIntoPage(src, page.parent))
            {
                // Onto Back: up one level, at the end of the parent menu.
                if (MSEdit.Move(src, page.parent, int.MaxValue, avatar)) ForceDirty();
                return;
            }
            if (sector <= 0) return;
            var dst = shown[sector - 1];
            if (dst == src) return;
            int dstIndex = offset + sector - 1;
            if (groupReady && dst.kind != MSSlotKind.More)
            {
                if (src.IsSubMenu && dst.IsSubMenu && dst.submenu != null)
                {
                    var menu = new GenericMenu();
                    var a = src; var b = dst;
                    // Merging takes the folder's contents out of it (may need an unpack); nesting moves the folder as a whole.
                    if (MSEdit.CanMergeSubmenus(a, b))
                        menu.AddItem(new GUIContent(MSText.T("展開合併（裡面的項目全部併入）")), false, () => Restructure(new[] { a }, () => MSEdit.MergeSubmenus(a, b), true));
                    if (MSEdit.CanDropIntoPage(a, b.submenu))
                        menu.AddItem(new GUIContent(MSText.T("巢狀放入（整個資料夾放進去）")), false, () => Restructure(new[] { a }, () => MSEdit.Nest(a, b, avatar)));
                    int total = (b.submenu != null ? b.submenu.slots.Count : 0) + (a.submenu != null ? a.submenu.slots.Count : 0);
                    if (total > VRCExpressionsMenu.MAX_CONTROLS)
                        menu.AddDisabledItem(new GUIContent(MSText.F("合併後 {0} 格，會自動分頁", total)));
                    menu.ShowAsContext();
                    return;
                }
                if (dst.IsSubMenu && dst.submenu != null && MSEdit.CanDropIntoPage(src, dst.submenu))
                {
                    if (MSEdit.Nest(src, dst, avatar)) ForceDirty();
                    return;
                }
                if (!page.Editable) return;
                var folder = MSEdit.Group(src, dst, page, dstIndex, MSText.T("新資料夾"), avatar);
                if (folder != null)
                {
                    ForceDirty();
                    Rebuild();
                    SelectNew(folder, true);
                }
                return;
            }
            if (dst.kind == MSSlotKind.More && dst.submenu != null && !src.IsVrcFury)
            {
                if (MSEdit.CanDropIntoPage(src, dst.submenu) && MSEdit.Move(src, dst.submenu, 0, avatar)) ForceDirty();
                return;
            }
            bool next = dst.kind == MSSlotKind.More && dst.submenu == null;
            if (MSEdit.MoveOnWheel(src, page, next ? dstIndex : dstIndex + (hoverZone > 0 ? 1 : 0), next ? part + 1 : part, avatar)) ForceDirty();
        }

        void ShowSlotContextMenu(MSSlot s)
        {
            var menu = new GenericMenu();
            if (s.submenu != null)
                menu.AddItem(new GUIContent(MSText.T("開啟資料夾")), false, () => Navigate(s.submenu));
            if (MSEdit.CanEditNameOrIcon(s))
                menu.AddItem(new GUIContent(MSText.T("重新命名")), false, () => { selected = s; renameFor = s; focusRename = true; Repaint(); });

            string dupReason;
            if (MSEdit.CanDuplicate(s, out dupReason))
                menu.AddItem(new GUIContent(MSText.T("複製項目")), false, () => MSPreview.WithOriginals(() => { if (MSEdit.Duplicate(s, model)) ForceDirty(); }));
            else if (!string.IsNullOrEmpty(dupReason))
                menu.AddDisabledItem(new GUIContent(MSText.T("複製項目") + " (" + MSText.T(dupReason) + ")"));

            if (MSEdit.CanMove(s) || s.NeedsUnpack)
            {
                string moveRoot = MSText.T("移到其他選單…") + "/";
                foreach (var kv in model.pages)
                {
                    var p = kv.Value;
                    if (p == page || !MSEdit.CanDropIntoPage(s, p)) continue;
                    if (s.submenu != null && IsInside(p, s.submenu)) continue;
                    string path = "";
                    foreach (var x in MSModel.PathTo(p)) path += (path.Length > 0 ? " › " : "") + (x.IsRoot ? MSText.T("根選單") : MSEdit.PlainName(x.title));
                    var target = p;
                    var slotRef = s;
                    menu.AddItem(new GUIContent(moveRoot + path.Replace("/", "∕")), false, () => Restructure(new[] { slotRef }, () => { bool ok = MSEdit.Move(slotRef, target, int.MaxValue, avatar); if (ok) selected = null; return ok; }));
                }
            }

            if (CanTrash(s))
            {
                bool isHideOnly = s.IsVrcFury && (s.kind != MSSlotKind.VrcFuryToggle || !MSVrcFury.CanDirectDestroyComponent(s.vfComponent));
                var slotRef = s;
                menu.AddSeparator("");
                menu.AddItem(new GUIContent(isHideOnly ? MSText.T("從選單隱藏") : MSText.T("刪除")), false, () => TrashSlot(slotRef));
            }

            var srcObj = (Object)(s.item != null ? (Object)s.item.gameObject : (s.liComponent != null ? (Object)s.liComponent : s.vfComponent));
            if (srcObj != null)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent(MSText.T("選取來源物件")), false, () => { Selection.activeObject = srcObj; EditorGUIUtility.PingObject(srcObj); });
            }
            menu.ShowAsContext();
        }

        /// <summary>
        /// Hierarchy objects dropped on the wheel. Onto a toggle: added to it. Elsewhere: a new toggle; when the objects hold
        /// two or more meshes (an outfit with its bones), the user picks one toggle for the whole thing, or one toggle per
        /// mesh gathered in a new submenu (bones stay on, only the mesh objects switch).
        /// </summary>
        void DropObjects(MSPage dropPage, int index, MSSlot onto, List<GameObject> objs)
        {
            externalHover = -1;
            if (this == null || dropPage == null || avatar == null) return;
            var assets = objs.FindAll(o => o != null && EditorUtility.IsPersistent(o));
            if (assets.Count > 0)
            {
                EditorUtility.DisplayDialog("lilMCR Menu Studio", MSText.T("請從 Hierarchy 拖物件，不是從 Project。"), MSText.T("確定"));
                return;
            }
            var outside = new List<string>();
            foreach (var o in objs) if (o != null && !o.transform.IsChildOf(avatar.transform)) outside.Add(o.name);
            if (outside.Count > 0)
            {
                EditorUtility.DisplayDialog("lilMCR Menu Studio",
                    MSText.F("這些物件不在「{0}」裡面：{1}\n\n請先把它們放進模型（衣服可用 MA 的 Setup Outfit），再拖進來。", avatar.name, string.Join("、", outside.ToArray())),
                    MSText.T("確定"));
                return;
            }
            if (onto != null && onto.PropertiesEditable && onto.type == VRCExpressionsMenu.Control.ControlType.Toggle)
            {
                AddToToggle(onto.item, objs);
                return;
            }

            // An outfit that brings its own MA menu already shows on the wheel (mint slots): a second set would duplicate it.
            ModularAvatarMenuInstaller own = null;
            foreach (var o in objs)
            {
                if (o == null) continue;
                foreach (var mi in o.GetComponentsInChildren<ModularAvatarMenuInstaller>(true))
                    if (mi.enabled && mi.gameObject.activeInHierarchy) { own = mi; break; }
                if (own != null) break;
            }
            if (own != null)
            {
                int pick = EditorUtility.DisplayDialogComplex("lilMCR Menu Studio",
                    MSText.F("「{0}」已經自帶選單（圓盤上的綠色格子）。還要另外做開關嗎？", objs[0].name),
                    MSText.T("另外做開關"), MSText.T("取消"), MSText.T("選取它的選單"));
                if (pick == 1) return;
                if (pick == 2) { Selection.activeObject = own.gameObject; EditorGUIUtility.PingObject(own.gameObject); return; }
            }

            List<GameObject> meshes;
            List<GameObject> blocked;
            MSEdit.FindSwitchableMeshes(objs, out meshes, out blocked);
            int choice = 0;   // 0 = one toggle
            if (meshes.Count + blocked.Count >= 2)
            {
                string groupName = MSEdit.PlainName(objs[0].name);
                string msg = MSText.F("拖進來的物件裡有 {0} 個網格。", meshes.Count + blocked.Count);
                if (blocked.Count > 0)
                    msg += "\n\n" + MSText.F("其中 {0} 個網格的物件下面有其他網格用到的骨頭，分開時不會替它們做開關：{1}", blocked.Count, string.Join("、", blocked.ConvertAll(g => g.name).ToArray()));
                choice = EditorUtility.DisplayDialogComplex("lilMCR Menu Studio", msg,
                    MSText.T("整體做成一個開關"),
                    MSText.T("取消"),
                    MSText.F("每個網格各一個開關（放進「{0}」分類）", groupName));
                if (choice == 1) return;
                if (choice == 2 && meshes.Count == 0) choice = 0;
                if (choice == 2)
                {
                    var folder = MSEdit.CreateToggleGroupFor(dropPage, index, groupName, meshes);
                    if (folder != null) { needsRebuild = true; Repaint(); }
                    return;
                }
            }
            var item = MSEdit.CreateToggleFor(dropPage, index, objs);
            if (item != null) { needsRebuild = true; Repaint(); }
        }

        void AddToToggle(ModularAvatarMenuItem item, List<GameObject> objs)
        {
            var toggle = item.GetComponent<ModularAvatarObjectToggle>();
            if (toggle == null) toggle = Undo.AddComponent<ModularAvatarObjectToggle>(item.gameObject);
            Undo.RecordObject(toggle, "lilMCR Menu Studio");
            var list = toggle.Objects != null ? new List<ToggledObject>(toggle.Objects) : new List<ToggledObject>();
            foreach (var o in objs) list.Add(new ToggledObject { Object = MSEdit.Reference(o), Active = !o.activeSelf });
            toggle.Objects = list;
            EditorUtility.SetDirty(toggle);
            needsRebuild = true;
        }

        void DrawToolbar()
        {
            GUILayout.Space(4);
            using (new EditorGUI.DisabledScope(!page.Editable))
            {
                var addRect = GUILayoutUtility.GetRect(new GUIContent(MSText.T("＋ 新增")), GUI.skin.button, GUILayout.Height(26));
                if (GUI.Button(addRect, MSText.T("＋ 新增")))
                {
                    var menu = new GenericMenu();
                    menu.AddItem(new GUIContent(MSText.T("資料夾")), false, () => Create(MSNewKind.SubMenu, MSText.T("新資料夾")));
                    menu.AddItem(new GUIContent(MSText.T("開關")), false, () => Create(MSNewKind.Toggle, MSText.T("新開關")));
                    menu.AddItem(new GUIContent(MSText.T("圓盤（Radial）")), false, () => Create(MSNewKind.Radial, "Radial"));
                    menu.AddItem(new GUIContent(MSText.T("2D 搖桿")), false, () => Create(MSNewKind.Puppet, MSText.T("2D 搖桿")));
                    menu.AddItem(new GUIContent(MSText.T("循環鈕")), false, () => Create(MSNewKind.Cycle, MSText.T("循環切換")));
                    menu.AddItem(new GUIContent(MSText.T("快照")), false, () => Create(MSNewKind.Snapshot, MSText.T("快照")));
                    menu.AddSeparator("");
                    menu.AddItem(new GUIContent(MSText.T("留白格")), false, () => Create(MSNewKind.Spacer, " "));
                    menu.DropDown(addRect);
                }
            }
            GUILayout.Space(3);
            Color oldBg = GUI.backgroundColor;
            if (previewMode) GUI.backgroundColor = PreviewAmber;
            bool nextPreview = GUILayout.Toggle(previewMode,
                new GUIContent(MSText.T("預覽模式"), MSText.T("預覽中：點開關會切換 MA 的預設狀態並顯示在 Scene；關掉預覽或關閉視窗時全部還原。")),
                GUI.skin.button, GUILayout.Height(24));
            GUI.backgroundColor = oldBg;
            if (nextPreview != previewMode)
            {
                previewMode = nextPreview;
                if (!previewMode) MSPreview.EndAll();
            }
            if (!page.Editable)
                EditorGUILayout.LabelField(page.IsRoot ? MSText.T("先按上面的「開始編輯」。") : MSText.T("這一頁不能編輯。"), EditorStyles.miniLabel);
        }

        /// <summary>Selects a control that was just made. On a long page it can be behind "More".</summary>
        void SelectNew(ModularAvatarMenuItem item, bool rename)
        {
            foreach (var p in new[] { page }.Concat(model.pages.Values.ToList()))
                foreach (var s in p.slots)
                {
                    if (s.item != item) continue;
                    if (p != page) Navigate(p);
                    split = Mathf.Max(0, p.SplitPages(moreLabel, showMoreIndex).FindIndex(shown => shown.Contains(s)));
                    selected = s; renameFor = s; renameBuffer = item.name; focusRename = rename;
                    return;
                }
        }

        void Create(MSNewKind kind, string name)
        {
            int index = selected != null ? page.slots.IndexOf(selected) + 1 : int.MaxValue;
            if (index <= 0) index = int.MaxValue;
            var item = MSEdit.CreateItem(page, index, kind, name);
            if (item == null) return;
            var snap = item.GetComponent<MacaronMenuSnapshot>();
            if (snap != null && avatar != null) snap.values = MSComponentGUI.CaptureNow(avatar.gameObject, snap);   // starts as the look right now
            Rebuild();
            SelectNew(item, kind != MSNewKind.Spacer);
            Repaint();   // runs from the + Add menu, outside a GUI pass, so no ExitGUI here
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Properties of the selected control

        void DrawProperties()
        {
            if (selected == null)
            {
                EditorGUILayout.LabelField(MSText.T("點一格來編輯"), EditorStyles.centeredGreyMiniLabel);
                return;
            }
            var s = selected;
            // own items get two boxes of their own (look, then settings); third-party editable slots get dedicated panels
            using ((s.PropertiesEditable || s.IsVrcFury || s.IsLilycal) ? new EditorGUILayout.VerticalScope() : new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(MSEdit.PlainName(s.name), EditorStyles.boldLabel);
                string src = SourceText(s);
                if (src.Length > 0) EditorGUILayout.LabelField(src, EditorStyles.miniLabel);
                EditorGUILayout.LabelField(TypeText(s), EditorStyles.miniLabel);

                if (s.Foreign)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(MSText.T("選取配件"))) { Selection.activeObject = s.installer.gameObject; EditorGUIUtility.PingObject(s.installer.gameObject); }
                        if (s.installTarget != null && GUILayout.Button(MSText.T("放回配件原本的位置"))) { MSEdit.RemovePlacement(s); ForceDirty(); GUIUtility.ExitGUI(); }
                    }
                }
                bool convertible = !s.PropertiesEditable && s.kind == MSSlotKind.Asset && s.installer != null
                    && s.installer.menuToAppend == s.asset && !EditorUtility.IsPersistent(s.installer)
                    && !MSEdit.IsFaceEmoInstaller(s.installer) && !MSEdit.IsFaceEmoMenuAsset(s.asset);
                if (convertible && MacaronGUI.BigButton(MSText.T("轉成 MA 物件以便編輯"), 24))
                {
                    MSEdit.ConvertInstallerAsset(s.installer);
                    ForceDirty();
                    GUIUtility.ExitGUI();
                }
                if (s.PropertiesEditable && !s.IsLilycal) DrawOwnControl(s);
                else if (s.IsVrcFury) DrawVrcFuryControl(s);
                else if (s.IsLilycal) DrawLilycalControl(s);
                else if (s.Foreign)
                {
                    DrawFxRadialSlider(s);
                    EditorGUILayout.LabelField(MSText.T("來自配件，可以拖到別的位置"), EditorStyles.miniLabel);
                    DrawMoveTo(s);
                }
                else if (s.kind == MSSlotKind.Asset)
                {
                    DrawFxRadialSlider(s);
                    if (!convertible) EditorGUILayout.LabelField(MSText.T("不能編輯"), EditorStyles.miniLabel);
                    if (s.asset != null && GUILayout.Button(MSText.T("選取選單資產"))) { Selection.activeObject = s.asset; EditorGUIUtility.PingObject(s.asset); }
                }
            }
        }

        void DrawVrcFuryControl(MSSlot s)
        {
            if (renameFor != s) { renameFor = s; renameBuffer = s.name; }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUI.SetNextControlName("MS_Rename");
                string next = EditorGUILayout.DelayedTextField(MSText.T("名稱"), renameBuffer);
                if (focusRename) { EditorGUI.FocusTextInControl("MS_Rename"); focusRename = false; }
                if (next != renameBuffer)
                {
                    renameBuffer = next;
                    if (MSEdit.RenameSlot(s, next, avatar)) ForceDirty();
                }
                DrawSlotIconField(s);
            }
            GUILayout.Space(2);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (MSVrcFury.CanEditToggle(s))
                {
                    EditorGUI.BeginChangeCheck();
                    bool def = EditorGUILayout.Toggle(MSText.T("預設開啟"), s.vfDefaultOn);
                    bool saved = EditorGUILayout.Toggle(MSText.T("切換世界時保留"), s.vfSaved);
                    if (EditorGUI.EndChangeCheck())
                    {
                        if (MSVrcFury.SetToggleOptions(s, def, saved)) ForceDirty();
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    string dupReason;
                    bool canDup = MSEdit.CanDuplicate(s, out dupReason);
                    using (new EditorGUI.DisabledScope(!canDup))
                    {
                        if (GUILayout.Button(new GUIContent(MSText.T("複製項目"), canDup ? "" : MSText.T(dupReason))))
                        {
                            if (MSEdit.Duplicate(s, model)) { ForceDirty(); GUIUtility.ExitGUI(); }
                        }
                    }
                    bool isHideOnly = s.kind != MSSlotKind.VrcFuryToggle || !MSVrcFury.CanDirectDestroyComponent(s.vfComponent);
                    if (CanTrash(s) && GUILayout.Button(isHideOnly ? MSText.T("從選單隱藏") : MSText.T("刪除")))
                    {
                        TrashSlot(s);
                        GUIUtility.ExitGUI();
                    }
                }
                if (s.vfComponent != null && GUILayout.Button(MSText.T("選取來源物件")))
                {
                    Selection.activeObject = s.vfComponent;
                    EditorGUIUtility.PingObject(s.vfComponent);
                }
                DrawMoveTo(s);
            }
        }

        void DrawLilycalControl(MSSlot s)
        {
            if (renameFor != s)
            {
                renameFor = s;
                renameBuffer = s.item != null ? (string.IsNullOrEmpty(s.item.label) ? s.item.name : s.item.label) : s.name;
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUI.SetNextControlName("MS_Rename");
                string next = EditorGUILayout.DelayedTextField(MSText.T("名稱"), renameBuffer);
                if (focusRename) { EditorGUI.FocusTextInControl("MS_Rename"); focusRename = false; }
                if (next != renameBuffer)
                {
                    renameBuffer = next;
                    if (MSEdit.RenameSlot(s, next, avatar)) ForceDirty();
                }
                DrawSlotIconField(s);
            }
            GUILayout.Space(2);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (s.item != null)
                    EditorGUILayout.HelpBox(MSText.T("已整合共用 MA Menu Item（不重複顯示）。移動時只搬動選單代理物件，不會移動服裝本體 Transform。"), MessageType.Info);
                else
                    EditorGUILayout.HelpBox(MSText.T("移動時將透過 LI MenuFolder 或選單代理物件調整位置，絕不搬動服裝／網格本體 Transform。"), MessageType.Info);

                string moveReason;
                bool canMove = MSLilycal.CanMove(s, out moveReason);
                if (!canMove && !string.IsNullOrEmpty(moveReason))
                    EditorGUILayout.HelpBox(MSText.T(moveReason), MessageType.Warning);

                if (s.liComponent != null && GUILayout.Button(MSText.T("選取來源物件")))
                {
                    Selection.activeObject = s.liComponent;
                    EditorGUIUtility.PingObject(s.liComponent);
                }
                DrawMoveTo(s);
            }
        }

        void DrawSlotIconField(MSSlot s)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var tex = (Texture2D)EditorGUILayout.ObjectField(MSText.T("圖示"), s.icon, typeof(Texture2D), false);
                if (tex != s.icon) { if (MSEdit.SetSlotIcon(s, tex, avatar)) ForceDirty(); }
                if (GUILayout.Button(MSText.T("圖示庫"), EditorStyles.miniButtonLeft, GUILayout.Width(56))) showIconLibrary = !showIconLibrary;
                if (GUILayout.Button(MSText.T("拍攝"), EditorStyles.miniButtonRight, GUILayout.Width(44)))
                {
                    showIconStudio = !showIconStudio;
                    if (captureTarget == null) captureTarget = s.liSourceObject != null ? s.liSourceObject : (s.vfComponent != null ? s.vfComponent.gameObject : null);
                }
            }
            if (showIconLibrary)
            {
                var suggest = MSIcons.Suggest(s.name);
                if (suggest.Count > 0)
                {
                    EditorGUILayout.LabelField(MSText.T("依名稱推薦："), EditorStyles.miniBoldLabel);
                    SlotIconGrid(s, suggest);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(MSText.T("顏色"), GUILayout.Width(40));
                    iconTint = EditorGUILayout.ColorField(iconTint);
                }
                SlotIconGrid(s, MSIcons.Library);
                if (MSIcons.Library.Count == 0) EditorGUILayout.HelpBox(MSText.T("找不到內建圖示（lilMCR_MenuStudio/Icons）。"), MessageType.Warning);
            }
            if (showIconStudio)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    captureTarget = (GameObject)EditorGUILayout.ObjectField(MSText.T("拍攝物件"), captureTarget, typeof(GameObject), true);
                    captureYaw = EditorGUILayout.Slider(MSText.T("左右角度"), captureYaw, -180, 180);
                    capturePitch = EditorGUILayout.Slider(MSText.T("上下角度"), capturePitch, -80, 80);
                    captureZoom = EditorGUILayout.Slider(MSText.T("放大"), captureZoom, 0.5f, 3f);
                    using (new EditorGUI.DisabledScope(captureTarget == null))
                        if (GUILayout.Button(MSText.T("拍攝 128×128 去背縮圖並套用")))
                        {
                            var icon = MSIcons.Capture(captureTarget, captureYaw, capturePitch, captureZoom, captureTarget.name);
                            if (icon != null) { if (MSEdit.SetSlotIcon(s, icon, avatar)) ForceDirty(); }
                            else ShowNotification(new GUIContent(MSText.T("這個物件沒有可以拍的 Renderer。")));
                            GUIUtility.ExitGUI();
                        }
                }
            }
        }

        void SlotIconGrid(MSSlot s, List<Texture2D> icons)
        {
            const float cell = 34;
            int perRow = Mathf.Max(1, (int)((position.width - WheelSize - 60) / (cell + 2)));
            for (int i = 0; i < icons.Count; i += perRow)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int j = i; j < Mathf.Min(i + perRow, icons.Count); j++)
                    {
                        var rect = GUILayoutUtility.GetRect(cell, cell, GUILayout.Width(cell), GUILayout.Height(cell));
                        EditorGUI.DrawRect(rect, EditorGUIUtility.isProSkin ? new Color(0.2f, 0.2f, 0.24f) : new Color(0.3f, 0.3f, 0.35f));
                        GUI.color = iconTint;
                        GUI.DrawTexture(new Rect(rect.x + 3, rect.y + 3, cell - 6, cell - 6), icons[j], ScaleMode.ScaleToFit, true);
                        GUI.color = Color.white;
                        if (GUI.Button(rect, new GUIContent("", MSIcons.KeyOf(icons[j])), GUIStyle.none))
                        {
                            var tex = MSIcons.Tinted(icons[j], iconTint);
                            if (MSEdit.SetSlotIcon(s, tex, avatar)) ForceDirty();
                            GUIUtility.ExitGUI();
                        }
                    }
                    GUILayout.FlexibleSpace();
                }
            }
        }

        void DrawFxRadialSlider(MSSlot s)
        {
            if (!previewMode || s == null || avatar == null || s.type != VRCExpressionsMenu.Control.ControlType.RadialPuppet) return;
            if (s.item != null && s.item.GetComponent<MacaronMenuRadial>() != null) return;
            if (s.subParameters == null || s.subParameters.Length == 0 || string.IsNullOrEmpty(s.subParameters[0])) return;
            string p = s.subParameters[0];
            float cur = MSPreview.GetFxParam(avatar, p);
            float next = EditorGUILayout.Slider(MSText.T("預覽位置"), cur, 0f, 1f);
            if (!Mathf.Approximately(next, cur)) MSPreview.SetFxParam(avatar, p, next);
        }

        string SourceText(MSSlot s)
        {
            if (s.kind == MSSlotKind.More) return "";
            if (s.IsSps) return s.vfIsSpsChild ? MSText.T("來源：VRCFury SPS 動態項目") : MSText.T("來源：VRCFury SPS 主選單");
            if (s.kind == MSSlotKind.VrcFuryToggle) return MSText.T("來源：VRCFury Toggle");
            if (s.kind == MSSlotKind.VrcFuryAsset) return MSText.T("來源：VRCFury Full Controller（唯讀資產）");
            if (s.kind == MSSlotKind.VrcFuryVirtualFolder) return MSText.T("來源：VRCFury 虛擬資料夾");
            if (s.IsLilycal) return s.item != null ? MSText.T("來源：lilycalInventory ＋ 共用 MA Menu Item") : MSText.T("來源：lilycalInventory");
            if (s.Editable) return "";
            if (s.Foreign) return MSText.F("配件「{0}」", s.installer.gameObject.name);
            if (s.kind == MSSlotKind.Asset) return MSText.T("選單檔");
            return MSText.T("在 Prefab 內，不能移動");
        }

        static string TypeText(MSSlot s)
        {
            string t;
            switch (s.type)
            {
                case VRCExpressionsMenu.Control.ControlType.Toggle: t = MSText.T("開關"); break;
                case VRCExpressionsMenu.Control.ControlType.Button: t = MSText.T("按鈕"); break;
                case VRCExpressionsMenu.Control.ControlType.SubMenu: t = MSText.T("子選單"); break;
                case VRCExpressionsMenu.Control.ControlType.RadialPuppet: t = "Radial"; break;
                case VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet: t = MSText.T("2D 搖桿"); break;
                case VRCExpressionsMenu.Control.ControlType.FourAxisPuppet: t = MSText.T("四向搖桿"); break;
                default: t = "?"; break;
            }
            if (s.item != null && s.item.GetComponent<MacaronMenuSnapshot>() != null) t = MSText.T("快照");
            string p = !string.IsNullOrEmpty(s.parameter) ? s.parameter : (s.subParameters.Length > 0 ? string.Join(", ", s.subParameters) : MSText.T("自動"));
            return t + " · " + MSText.T("參數") + "：" + p;
        }

        void DrawOwnControl(MSSlot s)
        {
            var item = s.item;
            // name + rich text
            if (renameFor != s) { renameFor = s; renameBuffer = string.IsNullOrEmpty(item.label) ? item.name : item.label; }
            // look: name, style and icon in their own box
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUI.SetNextControlName("MS_Rename");
                string next = EditorGUILayout.DelayedTextField(MSText.T("名稱"), renameBuffer);
                if (focusRename) { EditorGUI.FocusTextInControl("MS_Rename"); focusRename = false; }
                if (next != renameBuffer) { renameBuffer = next; MSEdit.Rename(item, next); ForceDirty(); }
                DrawStyler(item);
                DrawIcon(item, s);
            }
            GUILayout.Space(2);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                DrawControlSettings(s, item);
        }

        void DrawControlSettings(MSSlot s, ModularAvatarMenuItem item)
        {

            // toggle / button settings
            if (s.type == VRCExpressionsMenu.Control.ControlType.Toggle || s.type == VRCExpressionsMenu.Control.ControlType.Button)
            {
                if (item.GetComponent<MacaronMenuCycle>() == null && item.GetComponent<MacaronMenuSnapshot>() == null)
                {
                    EditorGUI.BeginChangeCheck();
                    bool def;
                    using (new EditorGUI.DisabledScope(previewMode)) def = EditorGUILayout.Toggle(MSText.T("預設開啟"), item.isDefault);
                    bool saved = item.isSaved, synced = item.isSynced;
                    showMore = EditorGUILayout.Foldout(showMore, MSText.T("更多"), true);
                    if (showMore)
                    {
                        saved = EditorGUILayout.Toggle(MSText.T("切換世界時保留"), item.isSaved);
                        synced = EditorGUILayout.Toggle(MSText.T("其他人也看得到"), item.isSynced);
                    }
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(item, "lilMCR Menu Studio");
                        if (!previewMode && !MSPreview.Active) item.isDefault = def;
                        item.isSaved = saved;
                        item.isSynced = synced;
                        EditorUtility.SetDirty(item);
                        ForceDirty();
                    }
                    DrawReactiveSummary(item);
                }
            }

            // Menu Studio's own controls
            var radial = item.GetComponent<MacaronMenuRadial>();
            if (radial != null)
                MSComponentGUI.Radial(radial, ref radialT, t =>
                {
                    MSPreview.RecordDriveParam(avatar, radial.parameter, t);
                    MSPreview.ApplyDrives(radial.drives, d => MSAnim.Evaluate(d, t));
                });
            else
                DrawFxRadialSlider(s);
            var puppet = item.GetComponent<MacaronMenuPuppet>();
            if (puppet != null)
                MSComponentGUI.Puppet(puppet, ref puppetXY, xy => MSPreview.ApplyDrives(puppet.drives, d => MSAnim.EvaluatePuppet(d, xy)));
            var cycle = item.GetComponent<MacaronMenuCycle>();
            if (cycle != null)
                MSComponentGUI.Cycle(cycle, ref cycleState, k =>
                {
                    MSPreview.RecordDriveParam(avatar, cycle.parameter, k);
                    MSPreview.ApplyDrives(cycle.drives, d => MSAnim.KeyOr(d, k));
                });
            var snap = item.GetComponent<MacaronMenuSnapshot>();
            if (snap != null) MSComponentGUI.Snapshot(snap, avatar.gameObject);

            if (s.IsSubMenu && item.MenuSource == SubmenuSource.MenuAsset && !MSEdit.IsFaceEmoMenuAsset(item.Control.subMenu) && GUILayout.Button(MSText.T("把這個子選單轉成 MA 物件（才能整理裡面）")))
            {
                MSEdit.ConvertSubmenuToObjects(item);
                ForceDirty();
                GUIUtility.ExitGUI();
            }

            GUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (s.type == VRCExpressionsMenu.Control.ControlType.Toggle && GUILayout.Button(new GUIContent(MSText.T("互斥…"), MSText.T("勾選要和它互斥的開關：同時只會開一個。"))))
                {
                    showExclusive = !showExclusive;
                    exclusiveFor = null;
                }
            }
            if (showExclusive && s.type == VRCExpressionsMenu.Control.ControlType.Toggle) DrawExclusive(item);
            DrawMoveTo(s);
        }

        void DrawStyler(ModularAvatarMenuItem item)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(MSText.T("樣式"), GUILayout.Width(EditorGUIUtility.labelWidth - 4));
                // bold / italic switch on and off; color / highlight replace the previous one (never stacked)
                string cur = Label(item);
                bool bold = HasTag(cur, "b"), italic = HasTag(cur, "i");
                if (GUILayout.Toggle(bold, "<b>B</b>", new GUIStyle(EditorStyles.miniButtonLeft) { richText = true }, GUILayout.Width(26)) != bold) SetTag(item, "b", bold ? null : "<b>");
                if (GUILayout.Toggle(italic, "<i>I</i>", new GUIStyle(EditorStyles.miniButtonMid) { richText = true }, GUILayout.Width(26)) != italic) SetTag(item, "i", italic ? null : "<i>");
                if (GUILayout.Button(MSText.T("上色"), EditorStyles.miniButtonMid, GUILayout.Width(40))) SetTag(item, "color", "<color=#" + ColorUtility.ToHtmlStringRGB(iconTint) + ">");
                if (GUILayout.Button(MSText.T("螢光"), EditorStyles.miniButtonMid, GUILayout.Width(40))) SetTag(item, "mark", "<mark=#" + ColorUtility.ToHtmlStringRGB(iconTint) + "60>");
                if (GUILayout.Button(MSText.T("清除"), EditorStyles.miniButtonRight, GUILayout.Width(40))) { MSEdit.Rename(item, MSEdit.PlainName(Label(item))); renameFor = null; ForceDirty(); }
                iconTint = EditorGUILayout.ColorField(GUIContent.none, iconTint, false, false, false, GUILayout.Width(40));
            }
        }

        static string Label(ModularAvatarMenuItem item)
        {
            return string.IsNullOrEmpty(item.label) ? item.name : item.label;
        }

        static bool HasTag(string label, string tag)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(label ?? "", "<" + tag + "(=[^>]*)?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        /// <summary>Takes every open / close of this tag out of the name, then wraps the whole name in the new one (null = just remove).</summary>
        void SetTag(ModularAvatarMenuItem item, string tag, string open)
        {
            string label = System.Text.RegularExpressions.Regex.Replace(Label(item), "</?" + tag + "(=[^>]*)?>", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (open != null) label = open + label + "</" + tag + ">";
            MSEdit.Rename(item, label);
            renameFor = null;
            ForceDirty();
        }

        void DrawIcon(ModularAvatarMenuItem item, MSSlot s)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var tex = (Texture2D)EditorGUILayout.ObjectField(MSText.T("圖示"), item.Control.icon, typeof(Texture2D), false);
                if (tex != item.Control.icon) { MSEdit.SetIcon(item, tex); ForceDirty(); }
                if (GUILayout.Button(MSText.T("圖示庫"), EditorStyles.miniButtonLeft, GUILayout.Width(56))) showIconLibrary = !showIconLibrary;
                if (GUILayout.Button(MSText.T("拍攝"), EditorStyles.miniButtonRight, GUILayout.Width(44))) { showIconStudio = !showIconStudio; if (captureTarget == null) captureTarget = GuessTarget(item); }
            }
            if (showIconLibrary)
            {
                var suggest = MSIcons.Suggest(Label(item));
                if (suggest.Count > 0)
                {
                    EditorGUILayout.LabelField(MSText.T("依名稱推薦："), EditorStyles.miniBoldLabel);
                    IconGrid(item, suggest);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(MSText.T("顏色"), GUILayout.Width(40));
                    iconTint = EditorGUILayout.ColorField(iconTint);
                }
                IconGrid(item, MSIcons.Library);
                if (MSIcons.Library.Count == 0) EditorGUILayout.HelpBox(MSText.T("找不到內建圖示（lilMCR_MenuStudio/Icons）。"), MessageType.Warning);
            }
            if (showIconStudio)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    captureTarget = (GameObject)EditorGUILayout.ObjectField(MSText.T("拍攝物件"), captureTarget, typeof(GameObject), true);
                    captureYaw = EditorGUILayout.Slider(MSText.T("左右角度"), captureYaw, -180, 180);
                    capturePitch = EditorGUILayout.Slider(MSText.T("上下角度"), capturePitch, -80, 80);
                    captureZoom = EditorGUILayout.Slider(MSText.T("放大"), captureZoom, 0.5f, 3f);
                    using (new EditorGUI.DisabledScope(captureTarget == null))
                        if (GUILayout.Button(MSText.T("拍攝 128×128 去背縮圖並套用")))
                        {
                            var icon = MSIcons.Capture(captureTarget, captureYaw, capturePitch, captureZoom, captureTarget.name);
                            if (icon != null) { MSEdit.SetIcon(item, icon); ForceDirty(); }
                            else ShowNotification(new GUIContent(MSText.T("這個物件沒有可以拍的 Renderer。")));
                            GUIUtility.ExitGUI();
                        }
                }
            }
        }

        static GameObject GuessTarget(ModularAvatarMenuItem item)
        {
            var toggle = item.GetComponent<ModularAvatarObjectToggle>();
            if (toggle != null && toggle.Objects != null)
                foreach (var o in toggle.Objects) { var g = o.Object != null ? o.Object.Get(toggle) : null; if (g != null) return g; }
            return null;
        }

        void IconGrid(ModularAvatarMenuItem item, List<Texture2D> icons)
        {
            const float cell = 34;
            int perRow = Mathf.Max(1, (int)((position.width - WheelSize - 60) / (cell + 2)));
            for (int i = 0; i < icons.Count; i += perRow)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int j = i; j < Mathf.Min(i + perRow, icons.Count); j++)
                    {
                        var rect = GUILayoutUtility.GetRect(cell, cell, GUILayout.Width(cell), GUILayout.Height(cell));
                        EditorGUI.DrawRect(rect, EditorGUIUtility.isProSkin ? new Color(0.2f, 0.2f, 0.24f) : new Color(0.3f, 0.3f, 0.35f));
                        GUI.color = iconTint;
                        GUI.DrawTexture(new Rect(rect.x + 3, rect.y + 3, cell - 6, cell - 6), icons[j], ScaleMode.ScaleToFit, true);
                        GUI.color = Color.white;
                        if (GUI.Button(rect, new GUIContent("", MSIcons.KeyOf(icons[j])), GUIStyle.none))
                        {
                            var tex = MSIcons.Tinted(icons[j], iconTint);
                            MSEdit.SetIcon(item, tex);
                            ForceDirty();
                            GUIUtility.ExitGUI();
                        }
                    }
                    GUILayout.FlexibleSpace();
                }
            }
        }

        void DrawReactiveSummary(ModularAvatarMenuItem item)
        {
            var reactives = item.GetComponentsInChildren<ReactiveComponent>(true);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (reactives.Length == 0)
                {
                    // toggles from the avatar's own menu: what its animator layers switch with this parameter
                    var p = item.Control != null && item.Control.parameter != null ? item.Control.parameter.name : "";
                    bool isInt = false;
                    if (avatar.expressionParameters != null && avatar.expressionParameters.parameters != null)
                        foreach (var ep in avatar.expressionParameters.parameters)
                            if (ep != null && ep.name == p) isInt = ep.valueType == VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Int;
                    var fx = MSFx.TargetsOf(avatar, p, item.Control != null ? item.Control.value : 1f, isInt);
                    if (fx.Count == 0) EditorGUILayout.LabelField(MSText.T("還沒有開關目標。"), EditorStyles.miniLabel);
                    else
                    {
                        EditorGUILayout.LabelField(MSText.F("由角色原本的動畫切換（{0}）", p), EditorStyles.miniBoldLabel);
                        int shownRows = 0;
                        foreach (var t in fx)
                        {
                            if (shownRows++ >= 10) { EditorGUILayout.LabelField(MSText.F("…還有 {0} 個", fx.Count - 10), EditorStyles.miniLabel); break; }
                            string nm = t.transform != null ? t.transform.name : t.path;
                            string row = nm + "  ·  " + string.Join("、", new List<string>(t.what).ToArray());
                            using (new EditorGUI.DisabledScope(t.transform == null))
                                if (GUILayout.Button(row, EditorStyles.miniLabel)) { EditorGUIUtility.PingObject(t.transform.gameObject); Selection.activeObject = t.transform.gameObject; }
                        }
                    }
                }
                foreach (var rc in reactives) DrawReactiveRows(rc);
                var drop = GUILayoutUtility.GetRect(10, 24, GUILayout.ExpandWidth(true));
                GUI.Box(drop, MSText.T("把物件拖到這裡：開啟時切換這些物件"), EditorStyles.helpBox);
                var e = Event.current;
                if ((e.type == EventType.DragUpdated || e.type == EventType.DragPerform) && drop.Contains(e.mousePosition))
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    if (e.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        var objs = MSEdit.AcceptTargets(DragAndDrop.objectReferences, item);
                        if (objs.Count > 0) MSPreview.WithOriginals(() => AddToToggle(item, objs));
                    }
                    e.Use();
                }
            }
        }

        bool IsIntParameter(string p)
        {
            if (avatar == null || avatar.expressionParameters == null || avatar.expressionParameters.parameters == null) return false;
            foreach (var ep in avatar.expressionParameters.parameters)
                if (ep != null && ep.name == p) return ep.valueType == VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Int;
            return false;
        }

        /// <summary>
        /// A toggle that works through the avatar's own animator (its parameter is listened to there). Joining an
        /// exclusive group renames the parameter, which would cut it off, so such toggles are not offered.
        /// </summary>
        bool DrivenByAnimator(ModularAvatarMenuItem it, HashSet<string> mergeParams)
        {
            if (it == null || it.Control == null || it.GetComponentsInChildren<ReactiveComponent>(true).Length > 0) return false;
            string p = it.Control.parameter != null ? it.Control.parameter.name : "";
            if (string.IsNullOrEmpty(p) || avatar == null) return false;
            if (MSFx.TargetsOf(avatar, p, it.Control.value, IsIntParameter(p)).Count > 0) return true;
            // an accessory's own animator merged by MA listens to it too
            return mergeParams.Contains(p);
        }

        /// <summary>"Folder / Sub folder" of a menu item, for grouping the exclusive list.</summary>
        string MenuPath(ModularAvatarMenuItem it)
        {
            var parts = new List<string>();
            for (var t = it.transform.parent; t != null && (avatar == null || t != avatar.transform); t = t.parent)
            {
                var up = t.GetComponent<ModularAvatarMenuItem>();
                if (up != null) parts.Insert(0, MSEdit.ShownName(up.gameObject));
            }
            return parts.Count == 0 ? MSText.T("根選單") : string.Join(" / ", parts.ToArray());
        }

        static GUIStyle s_rowName;

        /// <summary>The objects an MA reactive component changes, one row each: name (click = select), what happens, ✕.</summary>
        void DrawReactiveRows(ReactiveComponent rc)
        {
            if (s_rowName == null) s_rowName = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip };
            string[] showHide = { MSText.T("顯示"), MSText.T("隱藏") };
            var ot = rc as ModularAvatarObjectToggle;
            if (ot != null && ot.Objects != null)
            {
                for (int i = 0; i < ot.Objects.Count; i++)
                {
                    var o = ot.Objects[i];
                    var go = o.Object != null ? o.Object.Get(ot) : null;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (!ObjectName(go)) continue;
                        int was = o.Active ? 0 : 1;
                        int now = GUILayout.Toolbar(was, showHide, EditorStyles.miniButton, GUILayout.Width(90));
                        bool remove = GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(22));
                        if (now != was || remove)
                        {
                            Undo.RecordObject(ot, "lilMCR Menu Studio");
                            var list = new List<ToggledObject>(ot.Objects);
                            if (remove) list.RemoveAt(i);
                            else { o.Active = now == 0; list[i] = o; }
                            ot.Objects = list;
                            EditorUtility.SetDirty(ot);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(ot);
                            ForceDirty();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                return;
            }
            var sc = rc as ModularAvatarShapeChanger;
            if (sc != null && sc.Shapes != null)
            {
                for (int i = 0; i < sc.Shapes.Count; i++)
                {
                    var sh = sc.Shapes[i];
                    var go = sh.Object != null ? sh.Object.Get(sc) : null;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (!ObjectName(go)) continue;
                        string what = sh.ShapeName + "  " + (sh.ChangeType == ShapeChangeType.Delete ? MSText.T("刪除") : "→ " + Mathf.RoundToInt(sh.Value));
                        GUILayout.Label(what, EditorStyles.miniLabel, GUILayout.Width(120));
                        if (GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(22)))
                        {
                            Undo.RecordObject(sc, "lilMCR Menu Studio");
                            var list = new List<ChangedShape>(sc.Shapes);
                            list.RemoveAt(i);
                            sc.Shapes = list;
                            EditorUtility.SetDirty(sc);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(sc);
                            ForceDirty();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                return;
            }
            var ms = rc as ModularAvatarMaterialSetter;
            if (ms != null && ms.Objects != null)
            {
                for (int i = 0; i < ms.Objects.Count; i++)
                {
                    var m = ms.Objects[i];
                    var go = m.Object != null ? m.Object.Get(ms) : null;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (!ObjectName(go)) continue;
                        GUILayout.Label("→ " + (m.Material != null ? m.Material.name : "-"), EditorStyles.miniLabel, GUILayout.Width(120));
                        if (GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(22)))
                        {
                            Undo.RecordObject(ms, "lilMCR Menu Studio");
                            var list = new List<MaterialSwitchObject>(ms.Objects);
                            list.RemoveAt(i);
                            ms.Objects = list;
                            EditorUtility.SetDirty(ms);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(ms);
                            ForceDirty();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                return;
            }
            // another reactive component: name only
            if (rc != null) EditorGUILayout.LabelField(rc.GetType().Name.Replace("ModularAvatar", "MA "), EditorStyles.miniLabel);
        }

        /// <summary>The object's icon and name (click selects it); a missing object shows as such. False = nothing more to draw.</summary>
        bool ObjectName(GameObject go)
        {
            if (go == null)
            {
                var c = GUI.color; GUI.color = new Color(1f, 0.6f, 0.6f);
                GUILayout.Label(MSText.T("（找不到物件）"), EditorStyles.miniLabel);
                GUI.color = c;
                return true;
            }
            var content = new GUIContent(go.name, AssetPreview.GetMiniThumbnail(go));
            if (GUILayout.Button(content, s_rowName, GUILayout.Height(18), GUILayout.MinWidth(60)))
            {
                Selection.activeObject = go;
                EditorGUIUtility.PingObject(go);
            }
            return true;
        }

        /// <summary>Tick the toggles (anywhere in the menu) this one is exclusive with; each tick applies at once (Undo-able).</summary>
        void DrawExclusive(ModularAvatarMenuItem item)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (avatar == null) return;
                if (exclusiveFor == null || exclusiveFor != model) CollectExclusive();
                var mergeParams = exclusiveParams;
                if (DrivenByAnimator(item, mergeParams))
                {
                    EditorGUILayout.LabelField(MSText.T("這個開關由角色原本的動畫控制，不能設互斥。"), EditorStyles.wordWrappedMiniLabel);
                    return;
                }
                EditorGUILayout.LabelField(MSText.F("和「{0}」互斥（同時只會開一個）：", MSEdit.ShownName(item.gameObject)), EditorStyles.miniBoldLabel);
                string group = MSEdit.ParamOf(item);
                var rows = exclusiveRows.FindAll(r => r.Value != null && r.Value != item);
                if (rows.Count == 0) { EditorGUILayout.LabelField(MSText.T("選單裡沒有其他開關。"), EditorStyles.miniLabel); return; }
                string folder = null;
                foreach (var row in rows)
                {
                    if (row.Key != folder) { folder = row.Key; GUILayout.Space(2); EditorGUILayout.LabelField(folder, EditorStyles.miniBoldLabel); }
                    var it = row.Value;
                    bool locked = DrivenByAnimator(it, mergeParams);
                    bool on = !string.IsNullOrEmpty(group) && MSEdit.ParamOf(it) == group;
                    using (new EditorGUI.DisabledScope(locked))
                    {
                        var label = new GUIContent("   " + MSEdit.ShownName(it.gameObject), locked ? MSText.T("由角色原本的動畫控制，不能設互斥。") : "");
                        bool next = EditorGUILayout.ToggleLeft(label, on);
                        if (next != on && !locked)
                        {
                            MSEdit.SetExclusiveWith(item, it, next, avatar.gameObject);
                            ForceDirty();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
        }

        void CollectExclusive()
        {
            exclusiveFor = model;
            exclusiveParams = new HashSet<string>();
            foreach (var merge in avatar.GetComponentsInChildren<ModularAvatarMergeAnimator>(true))
                if (merge.animator is UnityEditor.Animations.AnimatorController ctrl && ctrl != null && !MSVrcFury.IsEditorOnly(merge.transform, avatar.transform))
                    foreach (var cp in ctrl.parameters) exclusiveParams.Add(cp.name);
            MSFx.AddMergeMotionParameters(avatar.gameObject, exclusiveParams);
            var rows = new List<KeyValuePair<string, ModularAvatarMenuItem>>();
            foreach (var it in avatar.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                if (it.Control == null || it.Control.type != VRCExpressionsMenu.Control.ControlType.Toggle || MSVrcFury.IsEditorOnly(it.transform, avatar.transform)) continue;
                if (EditorUtility.IsPersistent(it) || it.GetComponent<MacaronMenuCycle>() != null || it.GetComponent<MacaronMenuSnapshot>() != null) continue;
                rows.Add(new KeyValuePair<string, ModularAvatarMenuItem>(MenuPath(it), it));
            }
            exclusiveRows = rows.OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
        }

        void DrawMoveTo(MSSlot s)
        {
            if ((!MSEdit.CanMove(s) && !s.NeedsUnpack) || MSEdit.StaysInItsMenu(s)) return;   // Restructure asks to unpack only if an Install Target can't do it
            if (GUILayout.Button(MSText.T("移到其他選單…")))
            {
                var menu = new GenericMenu();
                foreach (var kv in model.pages)
                {
                    var p = kv.Value;
                    if (!MSEdit.CanDropIntoPage(s, p) || p == page) continue;
                    if (s.submenu != null && IsInside(p, s.submenu)) continue;
                    string path = "";
                    foreach (var x in MSModel.PathTo(p)) path += (path.Length > 0 ? " › " : "") + (x.IsRoot ? MSText.T("根選單") : MSEdit.PlainName(x.title));
                    var target = p;
                    menu.AddItem(new GUIContent(path.Replace("/", "∕")), false, () => Restructure(new[] { s }, () => { bool ok = MSEdit.Move(s, target, int.MaxValue, avatar); if (ok) selected = null; return ok; }));
                }
                menu.ShowAsContext();
            }
        }

        static bool IsInside(MSPage p, MSPage ancestor)
        {
            for (var x = p; x != null; x = x.parent) if (x == ancestor) return true;
            return false;
        }

        void DrawDoctor()
        {
            if (doctor == null) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                float ratio = Mathf.Clamp01(doctor.bitsUsed / (float)MSDoctor.BitBudget);
                var rect = GUILayoutUtility.GetRect(10, 18, GUILayout.ExpandWidth(true));
                EditorGUI.ProgressBar(rect, ratio, MSText.F("同步參數 {0} / {1} bits", doctor.bitsUsed, MSDoctor.BitBudget));
                int errors = 0;
                foreach (var i in doctor.issues) if (i.error) errors++;
                string label = doctorDirty
                    ? MSText.T("選單健檢（展開進行完整掃描）")
                    : MSText.F("選單健檢：{0} 個錯誤、{1} 個提醒", errors, doctor.issues.Count - errors);
                bool nextShow = MacaronGUI.InsetFoldout(showDoctor, label);
                if (nextShow != showDoctor)
                {
                    showDoctor = nextShow;
                    if (showDoctor && doctorDirty && avatar != null)
                    {
                        doctor = MSDoctor.Analyze(avatar, model, true);
                        doctorDirty = false;
                    }
                }
                if (!showDoctor) return;
                foreach (var issue in doctor.issues)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.HelpBox(issue.message, issue.error ? MessageType.Error : MessageType.Warning);
                        if (issue.context != null && GUILayout.Button(MSText.T("選取"), GUILayout.Width(44), GUILayout.Height(36)))
                        { Selection.activeObject = issue.context; EditorGUIUtility.PingObject(issue.context); }
                    }
                }
                if (doctor.issues.Count == 0) EditorGUILayout.LabelField(MSText.T("沒有發現問題。"), EditorStyles.miniLabel);
                if (doctor.bitsUsed > MSDoctor.BitBudget * 0.8f)
                    EditorGUILayout.HelpBox(MSText.T("參數快滿了（可用 Param Compressor）"), MessageType.Info);
            }
        }
    }
}
