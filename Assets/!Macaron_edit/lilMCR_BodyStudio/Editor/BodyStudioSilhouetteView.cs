using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Interactive 2D orthographic Front/Side character preview pane with live skeleton deformation,
    /// bone-projected region picking, hover tooltips, modified markers, and read-only proportion card.
    /// </summary>
    internal sealed class BodyStudioSilhouetteView : IDisposable
    {
        private readonly BodyStudioAvatarPreview2D preview2D = new BodyStudioAvatarPreview2D();
        private BodyStudioRegionId hoveredRegion = BodyStudioRegionId.None;
        private bool showRegionMarkers = true;

        private GUIStyle tooltipStyle;
        private GUIStyle cardLabelStyle;
        private GUIStyle cardValueStyle;
        private GUIStyle miniCenteredStyle;
        private GUIStyle viewTagStyle;

        public BodyStudioRegionId HoveredRegion => hoveredRegion;
        public BodyStudioAvatarPreview2D Preview2D => preview2D;

        public static string GetRegionDisplayName(BodyStudioRegionId region, BodyStudioTab tab)
        {
            switch (region)
            {
                case BodyStudioRegionId.OverallHeight: return BodyStudioLocalization.T("全身比例");
                case BodyStudioRegionId.Head: return BodyStudioLocalization.T("頭部");
                case BodyStudioRegionId.Neck: return BodyStudioLocalization.T("頸部");
                case BodyStudioRegionId.Shoulders: return BodyStudioLocalization.T("肩膀與鎖骨");
                case BodyStudioRegionId.Chest: return BodyStudioLocalization.T("胸部");
                case BodyStudioRegionId.TorsoWaist: return BodyStudioLocalization.T("軀幹與腰部");
                case BodyStudioRegionId.Hips: return BodyStudioLocalization.T("骨盆與臀部");
                case BodyStudioRegionId.UpperArm:
                    return tab == BodyStudioTab.Main ? BodyStudioLocalization.T("手臂") : BodyStudioLocalization.T("上臂");
                case BodyStudioRegionId.LowerArm:
                    return tab == BodyStudioTab.Main ? BodyStudioLocalization.T("手臂") : BodyStudioLocalization.T("前臂");
                case BodyStudioRegionId.Hand: return BodyStudioLocalization.T("手部與手指");
                case BodyStudioRegionId.UpperLeg: return BodyStudioLocalization.T("大腿");
                case BodyStudioRegionId.LowerLeg: return BodyStudioLocalization.T("小腿");
                case BodyStudioRegionId.Foot: return BodyStudioLocalization.T("腳部");
                default: return BodyStudioLocalization.T("未選取部位");
            }
        }

        public static BodyStudioRegionId NormalizeRegionForTab(BodyStudioRegionId region, BodyStudioTab tab)
        {
            if (tab == BodyStudioTab.Main && region == BodyStudioRegionId.LowerArm)
                return BodyStudioRegionId.UpperArm;
            return region;
        }

        public void MarkDraftDirty()
        {
            preview2D.MarkDraftDirty();
        }

        public void InvalidateRender()
        {
            preview2D.Invalidate();
        }

        public bool ProcessPendingRender()
        {
            return preview2D.ProcessPendingRender();
        }

        /// <summary>
        /// Draws the left interactive 2D avatar preview column (tab bar, Front/Side mode toggle,
        /// Overall Height pill, live 2D Front/Side render canvases, and bottom measurement card).
        /// </summary>
        public bool Draw(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyStudioDraft draft,
            BodyEstimatedMetrics metrics,
            bool hasHumanoid,
            ref BodyStudioTab activeTab,
            ref BodyStudioViewSide viewSide,
            ref BodyStudioRegionId selectedRegion,
            float paneHeight,
            out bool tabChanged,
            out bool regionClicked)
        {
            InitStyles();
            tabChanged = false;
            regionClicked = false;
            bool changed = false;

            // 1. Main / Fine Parts / Presets tab toggle
            int nextTab = GUILayout.Toolbar(
                (int)activeTab,
                new[]
                {
                    BodyStudioLocalization.T("主部位"),
                    BodyStudioLocalization.T("細小部位"),
                    BodyStudioLocalization.T("預設庫"),
                },
                GUILayout.Height(24f));
            if (nextTab != (int)activeTab)
            {
                activeTab = (BodyStudioTab)nextTab;
                selectedRegion = NormalizeRegionForTab(selectedRegion, activeTab);
                tabChanged = true;
                changed = true;
            }

            GUILayout.Space(4f);

            // 2. View mode toggle (Both / Front / Side) + joint markers toggle
            using (new EditorGUILayout.HorizontalScope())
            {
                int nextView = GUILayout.Toolbar(
                    (int)viewSide,
                    new[]
                    {
                        BodyStudioLocalization.T("正+側"),
                        BodyStudioLocalization.T("正面"),
                        BodyStudioLocalization.T("側面"),
                    },
                    GUILayout.Height(21f));
                if (nextView != (int)viewSide)
                {
                    viewSide = (BodyStudioViewSide)nextView;
                    hoveredRegion = BodyStudioRegionId.None;
                    changed = true;
                }

                showRegionMarkers = GUILayout.Toggle(
                    showRegionMarkers,
                    new GUIContent("◎", BodyStudioLocalization.T("顯示／隱藏部位點擊標記")),
                    EditorStyles.miniButton,
                    GUILayout.Width(26f),
                    GUILayout.Height(21f));
            }

            GUILayout.Space(4f);

            // 3. Overall Height quick pill
            bool heightSelected = selectedRegion == BodyStudioRegionId.OverallHeight;
            bool heightModified = draft != null && draft.IsRegionModified(BodyStudioRegionId.OverallHeight, BodyStudioTab.Main);
            if (DrawOverallHeightButton(heightSelected, heightModified))
            {
                selectedRegion = BodyStudioRegionId.OverallHeight;
                regionClicked = true;
                changed = true;
            }

            GUILayout.Space(4f);

            // 4. Real-Time 2D Front & Side Render Area
            // When paneHeight <= 0 (wide dual-pane), let IMGUI flex the canvas between min 140px and available space
            // so status/doctor banners above never push the measurement card, pose bar, or bottom action bar off-window.
            Rect outerRect;
            if (paneHeight <= 0f)
            {
                outerRect = GUILayoutUtility.GetRect(180f, 4096f, 140f, 4096f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            }
            else
            {
                float canvasHeight = Mathf.Max(230f, paneHeight - 210f);
                outerRect = GUILayoutUtility.GetRect(180f, canvasHeight, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            }
            if (DrawLivePreviewArea(avatarRoot, boneMap, draft, activeTab, viewSide, outerRect, ref selectedRegion))
            {
                regionClicked = true;
                changed = true;
            }

            GUILayout.Space(6f);

            // 5. Bottom Real-Time Measurement Card (Read-Only)
            DrawMeasurementCard(metrics, hasHumanoid);

            return changed;
        }

        private bool DrawOverallHeightButton(bool isSelected, bool isModified)
        {
            Rect r = GUILayoutUtility.GetRect(10f, 22f, GUILayout.ExpandWidth(true));
            bool pro = EditorGUIUtility.isProSkin;
            Event e = Event.current;
            bool isHover = r.Contains(e.mousePosition);

            if (e.type == EventType.Repaint)
            {
                Color bg = isSelected
                    ? new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, pro ? 0.34f : 0.42f)
                    : (isHover
                        ? new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.16f)
                        : (pro ? new Color(0.18f, 0.18f, 0.23f, 1f) : new Color(0.88f, 0.88f, 0.94f, 1f)));
                Color border = isSelected
                    ? MacaronGUI.Accent
                    : (pro ? new Color(1f, 1f, 1f, 0.14f) : new Color(0f, 0f, 0f, 0.16f));

                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, bg, 0f, 4f);
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, border, isSelected ? 1.5f : 1f, 4f);

                GUI.Label(r, BodyStudioLocalization.T("全身比例"), miniCenteredStyle);

                if (isModified)
                {
                    Rect dot = new Rect(r.xMax - 14f, r.center.y - 3.5f, 7f, 7f);
                    DrawStatusDot(dot);
                }
            }

            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                e.Use();
                return true;
            }
            return false;
        }

        private bool DrawLivePreviewArea(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyStudioDraft draft,
            BodyStudioTab activeTab,
            BodyStudioViewSide viewSide,
            Rect outerRect,
            ref BodyStudioRegionId selectedRegion)
        {
            bool pro = EditorGUIUtility.isProSkin;
            bool clicked = false;

            if (Event.current.type == EventType.Repaint)
            {
                Color bg = pro ? new Color(0.12f, 0.12f, 0.16f, 1f) : new Color(0.90f, 0.90f, 0.95f, 1f);
                Color border = pro
                    ? new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.28f)
                    : new Color(MacaronGUI.AccentDark.r, MacaronGUI.AccentDark.g, MacaronGUI.AccentDark.b, 0.30f);
                GUI.DrawTexture(outerRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, bg, 0f, 6f);
                GUI.DrawTexture(outerRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, border, 1f, 6f);
            }

            if (avatarRoot == null || !avatarRoot.activeInHierarchy)
            {
                GUI.Label(outerRect, BodyStudioLocalization.T("點擊部位進行調整"), miniCenteredStyle);
                return false;
            }

            // Left height ruler strip
            Rect rulerRect = new Rect(outerRect.x + 5f, outerRect.y + 8f, 12f, Mathf.Max(20f, outerRect.height - 16f));
            Rect viewsArea = new Rect(rulerRect.xMax + 4f, outerRect.y + 6f, Mathf.Max(40f, outerRect.xMax - rulerRect.xMax - 10f), Mathf.Max(40f, outerRect.height - 12f));

            bool renderFront = viewSide == BodyStudioViewSide.Both || viewSide == BodyStudioViewSide.Front;
            bool renderSide = viewSide == BodyStudioViewSide.Both || viewSide == BodyStudioViewSide.Side;

            Rect frontRect = Rect.zero;
            Rect sideRect = Rect.zero;
            if (viewSide == BodyStudioViewSide.Both)
            {
                float frontW = Mathf.Floor((viewsArea.width - 4f) * 0.64f);
                frontRect = new Rect(viewsArea.x, viewsArea.y, frontW, viewsArea.height);
                sideRect = new Rect(frontRect.xMax + 4f, viewsArea.y, viewsArea.width - frontW - 4f, viewsArea.height);
            }
            else if (viewSide == BodyStudioViewSide.Front)
            {
                frontRect = viewsArea;
            }
            else
            {
                sideRect = viewsArea;
            }

            if (Event.current.type == EventType.Repaint)
            {
                preview2D.RequestRender(avatarRoot, boneMap, draft, frontRect, sideRect, renderFront, renderSide);
                DrawHeightRuler(rulerRect, selectedRegion == BodyStudioRegionId.OverallHeight || hoveredRegion == BodyStudioRegionId.OverallHeight, pro);
            }

            // Hit-test mouse across ruler + visible viewports (never mutate hover state during Layout).
            Event e = Event.current;
            if (e.type != EventType.Layout)
            {
                BodyStudioRegionId newHover = HitTest(rulerRect, frontRect, sideRect, renderFront, renderSide, activeTab, e.mousePosition);
                if (outerRect.Contains(e.mousePosition))
                {
                    if (newHover != hoveredRegion)
                    {
                        hoveredRegion = newHover;
                        HandleUtility.Repaint();
                    }
                }
                else if (hoveredRegion != BodyStudioRegionId.None)
                {
                    hoveredRegion = BodyStudioRegionId.None;
                    HandleUtility.Repaint();
                }
            }

            if (e.type == EventType.MouseDown && e.button == 0 && outerRect.Contains(e.mousePosition))
            {
                BodyStudioRegionId hit = HitTest(rulerRect, frontRect, sideRect, renderFront, renderSide, activeTab, e.mousePosition);
                if (hit != BodyStudioRegionId.None)
                {
                    selectedRegion = hit;
                    clicked = true;
                    e.Use();
                }
            }

            if (e.type == EventType.Repaint)
            {
                if (renderFront)
                {
                    DrawSingleViewport(
                        frontRect,
                        preview2D.FrontTexture,
                        preview2D.FrontMarkers,
                        preview2D.BaselineTopV(true),
                        preview2D.BaselineBottomV(true),
                        BodyStudioLocalization.T("正面"),
                        draft,
                        activeTab,
                        selectedRegion,
                        pro);
                }
                if (renderSide)
                {
                    DrawSingleViewport(
                        sideRect,
                        preview2D.SideTexture,
                        preview2D.SideMarkers,
                        preview2D.BaselineTopV(false),
                        preview2D.BaselineBottomV(false),
                        BodyStudioLocalization.T("側面"),
                        draft,
                        activeTab,
                        selectedRegion,
                        pro);
                }

                // Floating tooltip on hover
                if (hoveredRegion != BodyStudioRegionId.None && outerRect.Contains(e.mousePosition))
                {
                    DrawFloatingTooltip(outerRect, e.mousePosition, hoveredRegion, activeTab, draft);
                }
            }

            return clicked;
        }

        private void DrawHeightRuler(Rect rulerRect, bool highlight, bool pro)
        {
            Color col = highlight
                ? MacaronGUI.Accent
                : (pro ? new Color(1f, 1f, 1f, 0.24f) : new Color(0.25f, 0.25f, 0.35f, 0.34f));
            GUI.DrawTexture(new Rect(rulerRect.center.x - 1f, rulerRect.y + 4f, 2f, rulerRect.height - 8f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, col, 0f, 0f);
            for (int t = 0; t <= 8; t++)
            {
                float y = Mathf.Lerp(rulerRect.y + 6f, rulerRect.yMax - 6f, t / 8f);
                float tickW = (t % 4 == 0) ? 9f : 5f;
                GUI.DrawTexture(new Rect(rulerRect.center.x - tickW * 0.5f, y, tickW, 1f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, col, 0f, 0f);
            }
        }

        private void DrawSingleViewport(
            Rect rect,
            RenderTexture tex,
            IReadOnlyList<BodyStudioAvatarPreview2D.RegionMarker> markers,
            float baseTopV,
            float baseBottomV,
            string title,
            BodyStudioDraft draft,
            BodyStudioTab activeTab,
            BodyStudioRegionId selectedRegion,
            bool pro)
        {
            Color cardBg = pro ? new Color(0.145f, 0.145f, 0.185f, 1f) : new Color(0.87f, 0.88f, 0.92f, 1f);
            Color cardBorder = pro ? new Color(1f, 1f, 1f, 0.10f) : new Color(0f, 0f, 0f, 0.12f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, cardBg, 0f, 4f);

            if (tex != null)
            {
                GUI.DrawTexture(rect, tex, ScaleMode.StretchToFill, false);
            }
            else
            {
                GUI.Label(rect, BodyStudioLocalization.T("預覽準備中…"), miniCenteredStyle);
            }

            // Subtle baseline top/bottom reference hairlines so height changes are instantly readable
            Color refLine = pro ? new Color(1f, 1f, 1f, 0.14f) : new Color(0.15f, 0.18f, 0.30f, 0.18f);
            float topY = rect.y + baseTopV * rect.height;
            float botY = rect.y + baseBottomV * rect.height;
            if (topY > rect.y + 4f && topY < rect.yMax - 4f)
                GUI.DrawTexture(new Rect(rect.x + 4f, topY, rect.width - 8f, 1f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, refLine, 0f, 0f);
            if (botY > rect.y + 4f && botY < rect.yMax - 4f)
                GUI.DrawTexture(new Rect(rect.x + 4f, botY, rect.width - 8f, 1f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, refLine, 0f, 0f);

            // Region joint markers overlay (layered: unmodified -> modified -> hovered -> selected,
            // each with a dark high-contrast halo so dots remain clearly legible over bright/white outfits).
            for (int layer = 0; layer < 4; layer++)
            {
                for (int i = 0; i < markers.Count; i++)
                {
                    BodyStudioAvatarPreview2D.RegionMarker mk = markers[i];
                    BodyStudioRegionId normReg = NormalizeRegionForTab(mk.Region, activeTab);
                    bool isSel = normReg == selectedRegion;
                    bool isHov = !isSel && normReg == hoveredRegion;
                    bool isMod = draft != null && draft.IsRegionModified(normReg, activeTab);

                    if (!showRegionMarkers && !isSel && !isHov && !isMod) continue;

                    int mkLayer = isSel ? 3 : (isHov ? 2 : (isMod ? 1 : 0));
                    if (mkLayer != layer) continue;

                    Vector2 p = new Vector2(
                        rect.x + mk.TopUV.x * rect.width,
                        rect.y + mk.TopUV.y * rect.height);
                    if (!rect.Contains(p)) continue;

                    if (isSel || isHov)
                    {
                        float ringR = isSel ? 9.5f : 8.2f;
                        float haloR = ringR + 1.6f;
                        Color ringCol = isSel
                            ? new Color(0.36f, 0.78f, 1.00f, 1.00f)
                            : new Color(1.00f, 1.00f, 1.00f, 0.98f);
                        GUI.DrawTexture(new Rect(p.x - haloR, p.y - haloR, haloR * 2f, haloR * 2f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, new Color(0.04f, 0.06f, 0.12f, 0.78f), 3.2f, haloR);
                        GUI.DrawTexture(new Rect(p.x - ringR, p.y - ringR, ringR * 2f, ringR * 2f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, new Color(ringCol.r, ringCol.g, ringCol.b, 0.28f), 0f, ringR);
                        GUI.DrawTexture(new Rect(p.x - ringR, p.y - ringR, ringR * 2f, ringR * 2f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, ringCol, 2.0f, ringR);
                    }

                    float dotR = (isSel || isHov) ? 4.4f : (isMod ? 4.3f : 3.6f);
                    float backR = dotR + 1.6f;
                    Color backCol = new Color(0.04f, 0.06f, 0.13f, 0.92f);
                    Color dotCol = isMod
                        ? new Color(0.16f, 0.95f, 0.73f, 1.00f)
                        : (isSel
                            ? new Color(0.38f, 0.80f, 1.00f, 1.00f)
                            : new Color(0.97f, 0.99f, 1.00f, 0.97f));

                    GUI.DrawTexture(new Rect(p.x - backR, p.y - backR, backR * 2f, backR * 2f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, backCol, 0f, backR);
                    GUI.DrawTexture(new Rect(p.x - dotR, p.y - dotR, dotR * 2f, dotR * 2f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, dotCol, 0f, dotR);

                    if (isSel || isHov || isMod)
                    {
                        const float specR = 1.5f;
                        GUI.DrawTexture(new Rect(p.x - specR, p.y - specR, specR * 2f, specR * 2f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, new Color(1f, 1f, 1f, 0.92f), 0f, specR);
                    }
                }
            }

            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, cardBorder, 1f, 4f);

            // Top-left view badge
            Rect badgeRect = new Rect(rect.x + 5f, rect.y + 5f, 36f, 17f);
            Color badgeBg = pro ? new Color(0f, 0f, 0f, 0.52f) : new Color(1f, 1f, 1f, 0.76f);
            GUI.DrawTexture(badgeRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, badgeBg, 0f, 3f);
            GUI.Label(badgeRect, title, viewTagStyle);
        }

        private BodyStudioRegionId HitTest(
            Rect rulerRect,
            Rect frontRect,
            Rect sideRect,
            bool hasFront,
            bool hasSide,
            BodyStudioTab activeTab,
            Vector2 mousePos)
        {
            if (rulerRect.Contains(mousePos))
                return BodyStudioRegionId.OverallHeight;

            if (hasFront && frontRect.Contains(mousePos))
            {
                BodyStudioRegionId hit = HitTestMarkers(frontRect, preview2D.FrontMarkers, activeTab, mousePos);
                if (hit != BodyStudioRegionId.None) return hit;
            }

            if (hasSide && sideRect.Contains(mousePos))
            {
                BodyStudioRegionId hit = HitTestMarkers(sideRect, preview2D.SideMarkers, activeTab, mousePos);
                if (hit != BodyStudioRegionId.None) return hit;
            }

            return BodyStudioRegionId.None;
        }

        private static BodyStudioRegionId HitTestMarkers(
            Rect rect,
            IReadOnlyList<BodyStudioAvatarPreview2D.RegionMarker> markers,
            BodyStudioTab activeTab,
            Vector2 mousePos)
        {
            BodyStudioRegionId best = BodyStudioRegionId.None;
            float bestDistSq = float.MaxValue;

            for (int i = 0; i < markers.Count; i++)
            {
                BodyStudioAvatarPreview2D.RegionMarker mk = markers[i];
                Vector2 p = new Vector2(
                    rect.x + mk.TopUV.x * rect.width,
                    rect.y + mk.TopUV.y * rect.height);
                float maxR = Mathf.Max(14f, mk.RadiusPx + 6f);
                float d2 = (mousePos - p).sqrMagnitude;
                if (d2 <= maxR * maxR && d2 < bestDistSq)
                {
                    bestDistSq = d2;
                    best = NormalizeRegionForTab(mk.Region, activeTab);
                }
            }
            return best;
        }

        private void DrawFloatingTooltip(Rect bounds, Vector2 mousePos, BodyStudioRegionId region, BodyStudioTab tab, BodyStudioDraft draft)
        {
            string name = GetRegionDisplayName(region, tab);
            bool mod = draft != null && draft.IsRegionModified(region, tab);
            string status = mod ? BodyStudioLocalization.T("已修改") : BodyStudioLocalization.T("預設值");
            string text = name + " · " + status;

            Vector2 size = tooltipStyle.CalcSize(new GUIContent(text));
            float w = size.x + 14f;
            float h = 22f;
            float tx = Mathf.Clamp(mousePos.x + 12f, bounds.x + 4f, bounds.xMax - w - 4f);
            float ty = Mathf.Clamp(mousePos.y - 26f, bounds.y + 4f, bounds.yMax - h - 4f);
            var tipRect = new Rect(tx, ty, w, h);

            bool pro = EditorGUIUtility.isProSkin;
            Color bg = pro ? new Color(0.08f, 0.08f, 0.12f, 0.94f) : new Color(0.98f, 0.98f, 1.00f, 0.96f);
            Color border = mod ? MacaronGUI.Mint : MacaronGUI.Accent;
            GUI.DrawTexture(tipRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, bg, 0f, 4f);
            GUI.DrawTexture(tipRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, border, 1f, 4f);
            GUI.Label(new Rect(tipRect.x + 7f, tipRect.y, tipRect.width - 10f, tipRect.height), text, tooltipStyle);
        }

        private static void DrawStatusDot(Rect dot)
        {
            GUI.DrawTexture(dot, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, MacaronGUI.Mint, 0f, dot.width * 0.5f);
        }

        private void DrawMeasurementCard(BodyEstimatedMetrics metrics, bool hasHumanoid)
        {
            bool pro = EditorGUIUtility.isProSkin;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(BodyStudioLocalization.T("即時比例估算（僅供參考）"), EditorStyles.miniBoldLabel);

                if (!hasHumanoid || !metrics.IsValid)
                {
                    EditorGUILayout.LabelField(BodyStudioLocalization.T("尚未解析 Humanoid 骨架"), EditorStyles.wordWrappedMiniLabel);
                    return;
                }

                DrawMetricRow(
                    BodyStudioLocalization.T("預估身高"),
                    BodyStudioLocalization.F("{0:0.0} → {1:0.0} cm", metrics.OriginalHeightMeters * 100f, metrics.DeformedHeightMeters * 100f));
                DrawMetricRow(
                    BodyStudioLocalization.T("頭身比"),
                    BodyStudioLocalization.F("{0:0.0} → {1:0.0}", metrics.OriginalHeadRatio, metrics.DeformedHeadRatio));
                DrawMetricRow(
                    BodyStudioLocalization.T("腿身長比"),
                    BodyStudioLocalization.F("{0:0.0}% → {1:0.0}%", metrics.OriginalLegRatio * 100f, metrics.DeformedLegRatio * 100f));
                DrawMetricRow(
                    BodyStudioLocalization.T("肩寬變化"),
                    BodyStudioLocalization.F("{0:+0.0;-0.0;0.0} cm", metrics.ShoulderWidthDeltaMeters * 100f));

                if (pro)
                    GUILayout.Space(1f);
            }
        }

        private void DrawMetricRow(string label, string value)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(label, cardLabelStyle);
                GUILayout.FlexibleSpace();
                GUILayout.Label(value, cardValueStyle);
            }
        }

        private void InitStyles()
        {
            if (tooltipStyle == null)
            {
                tooltipStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(0, 0, 0, 0),
                };
                tooltipStyle.normal.textColor = EditorGUIUtility.isProSkin ? Color.white : new Color(0.12f, 0.12f, 0.18f);
            }
            if (cardLabelStyle == null)
            {
                cardLabelStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    padding = new RectOffset(0, 0, 0, 0),
                };
            }
            if (cardValueStyle == null)
            {
                cardValueStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleRight,
                    padding = new RectOffset(0, 0, 0, 0),
                };
            }
            if (miniCenteredStyle == null)
            {
                miniCenteredStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true,
                };
            }
            if (viewTagStyle == null)
            {
                viewTagStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(2, 2, 0, 0),
                };
                viewTagStyle.normal.textColor = EditorGUIUtility.isProSkin ? Color.white : new Color(0.14f, 0.14f, 0.22f);
            }
        }

        public void Dispose()
        {
            preview2D.Dispose();
        }
    }
}
