#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if VRC_SDK_VRCSDK3
using VRC.SDK3.Avatars.Components;
#endif

namespace liltoon_MCR
{

    //==============================================================================================
    // Small GUI pieces shared by the windows and the Inspector
    //==============================================================================================
    // Cross-assembly optional bridge populated by lilMCR_Indent.Editor when installed.
    // Keeps liltoon_MCR.Editor compilable if the lilMCR_Indent module is removed.
    //==============================================================================================

    public static class MacaronIndentBridge
    {
        public static Func<GameObject, bool> HasIndent;
        public static Func<GameObject, Renderer, bool> HasTarget;
        public static Func<Material, Material> GetPreviewSource;
        public static Action SyncPreviewSourceEdits;
        public static Func<GameObject, Renderer, int, Material, bool> GetSlotEnabled;
        public static Func<GameObject, Renderer, int, Material, bool, string> SetMaterialSlot;
        public static Func<GameObject, bool, string> AddOrUpdateIndent;
        public static Func<GameObject, string> RemoveIndent;
        public static Action<GameObject, Action> DrawEmbeddedAvatarPanel;
        public static Action<GameObject> OpenSetupWindow;
        public static Action OnUnifiedWindowClosed;
        public static bool IsAvailable { get { return AddOrUpdateIndent != null; } }

        /// <summary>Build time: can this material take the breast profile of Skin Press?</summary>
        public static Func<Material, bool> SupportsBreastPress;
        /// <summary>Returns the mutual press the breasts have room for: 0 when an outfit animation can swap in a material without it.</summary>
        public static Func<MacaronBreastPress, float> ApplyBreastPress;
        /// <summary>For a preview copy that stops before Skin Press runs: makes these renderers ready and returns the new meshes.</summary>
        public static Func<Animator, IReadOnlyList<Renderer>, List<Mesh>> PrepareBreastPreview;
        /// <summary>For the same copy: a changed look on one of its materials.</summary>
        public static Action<Material, MacaronBreastLook> SetBreastLook;
    }

    /// <summary>
    /// How dents look on the breasts. A material that uses Skin Press itself keeps its own value for everything that is
    /// null here. The strength of a color is its alpha.
    /// </summary>
    public struct MacaronBreastLook
    {
        public float softness, bulge;                                   // softness in metres at avatar scale 1
        public Color? tint, crease, shadow;
        public float? shadowRange, shadowSoftness, normals;
        /// <summary>Share of the mutual press by which a whole breast gives way once the room is used up. 0: only its skin goes flat.</summary>
        public float yields;
        /// <summary>The skin between the breasts at rest, which the contact follows: a grid of distance to the middle and share of the
        /// breast's movement. frame: the grid from its center to its edges, and how much higher and further in front the right mark is.</summary>
        public Texture2D shape;
        public Vector4 frame;
    }

    /// <summary>What lilMCR Soft Physics asks Skin Press for. Lengths are metres at avatar scale 1.</summary>
    public sealed class MacaronBreastPress
    {
        // Contact tags of the senders that mark the breasts and the avatar's own arms, in the bit order mcr_indent.hlsl reads.
        public const string TagLeft = "MCR_SoftBreastL", TagRight = "MCR_SoftBreastR", TagArm = "MCR_SoftArm";
        public const string Parameter = "MCR_SoftPair";
        /// <summary>The materials take 0 as "the breasts do not feel each other", which would let them pass through.</summary>
        public const float LeastPress = 0.0005f;

        public GameObject avatar;
        public readonly List<KeyValuePair<Renderer, int>> slots = new List<KeyValuePair<Renderer, int>>();
        public float depth;
        public MacaronBreastLook look;
        /// <summary>The avatar's skin. Under clothes it steps back further than they do, so they stay in front in large movements.</summary>
        public Renderer skin;
        public bool divide;         // PC: finer triangles where something touches ("contact tessellation")
        public float press;         // how far each side may be pushed flat against the other before only the whole breast gives way
        public Action<UnityEngine.Object> save;
        public Func<UnityEngine.Object, bool> isTemporary;
    }

    //==============================================================================================

    public static class MacaronGUI
    {
        // Pale blue-violet palette
        public static readonly Color Accent = new Color(0.74f, 0.72f, 0.96f);      // lavender
        public static readonly Color AccentDark = new Color(0.44f, 0.42f, 0.68f);  // deep periwinkle (banner)
        public static readonly Color Mint = new Color(0.70f, 0.82f, 0.98f);        // pale sky blue (positive chip)
        public static readonly Color Lemon = new Color(0.86f, 0.78f, 0.98f);       // pale lilac (secondary chip / light dot)
        public static readonly Color Neutral = new Color(0.80f, 0.80f, 0.88f);     // grey-lavender (inactive chip)

        private static GUIStyle titleStyle, smallTitleStyle, subtitleStyle, bannerStyle, stepStyle, chipStyle, badgeStyle, centerMini, bigButtonStyle;
        private static Texture2D bannerGradient;
        private static readonly Texture2D[] stepBadges = new Texture2D[10];

        [InitializeOnLoadMethod]
        private static void RegisterTextureCleanup()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ReleaseTextures;
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseTextures;
        }

        private static void ReleaseTextures()
        {
            if(bannerGradient != null)
            {
                UnityEngine.Object.DestroyImmediate(bannerGradient);
                bannerGradient = null;
            }
            for(int i = 0; i < stepBadges.Length; i++)
            {
                if(stepBadges[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(stepBadges[i]);
                    stepBadges[i] = null;
                }
            }
        }

        private static void InitStyles()
        {
            if(titleStyle == null)
            {
                titleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 16 };
                titleStyle.normal.textColor = Color.white;
                subtitleStyle = new GUIStyle(EditorStyles.label) { wordWrap = true };
                subtitleStyle.normal.textColor = new Color(1f, 1f, 1f, 0.86f);
                smallTitleStyle = new GUIStyle(titleStyle) { fontSize = 13 };
                // Only measures the banner: 52 high with one line of text below the title, higher when the text wraps.
                bannerStyle = new GUIStyle(subtitleStyle)
                {
                    margin = new RectOffset(0, 0, 0, 0),
                    padding = new RectOffset(12 + subtitleStyle.padding.left, 12 + subtitleStyle.padding.right, 0, 0)
                };
                bannerStyle.padding.top = 52 - Mathf.CeilToInt(bannerStyle.CalcHeight(new GUIContent("A"), 1000f));
                stepStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 13,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    contentOffset = Vector2.zero
                };
                chipStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    contentOffset = Vector2.zero
                };
                chipStyle.normal.textColor = new Color(0.12f, 0.12f, 0.16f);
                badgeStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 11,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    contentOffset = Vector2.zero
                };
                badgeStyle.normal.textColor = new Color(0.14f, 0.12f, 0.24f);
                centerMini = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            }
            if(bannerGradient == null)
            {
                bannerGradient = new Texture2D(1, 16, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                Color top = new Color(0.49f, 0.46f, 0.74f, 1f);
                Color bot = new Color(0.37f, 0.35f, 0.59f, 1f);
                for(int y = 0; y < 16; y++)
                {
                    float t = y / 15f;
                    bannerGradient.SetPixel(0, y, Color.Lerp(bot, top, t));
                }
                bannerGradient.Apply();
            }
        }

        private static float SdSegment(float px, float py, float ax, float ay, float bx, float by)
        {
            float pax = px - ax, pay = py - ay;
            float bax = bx - ax, bay = by - ay;
            float h = Mathf.Clamp01((pax * bax + pay * bay) / (bax * bax + bay * bay + 1e-9f));
            float dx = pax - bax * h, dy = pay - bay * h;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static float Dist2(float dx, float dy) { return Mathf.Sqrt(dx * dx + dy * dy); }

        private static float SdArcSafe(float px, float py, float cx, float cy, float r, float a0Deg, float a1Deg)
        {
            float ang = Mathf.Atan2(py - cy, px - cx) * Mathf.Rad2Deg;
            float d = ((ang - a0Deg) % 360f + 360f) % 360f;
            float span = ((a1Deg - a0Deg) % 360f + 360f) % 360f;
            if(span <= 0.001f) span = 360f;
            if(d <= span) return Mathf.Abs(Dist2(px - cx, py - cy) - r);
            float r0 = a0Deg * Mathf.Deg2Rad, r1 = a1Deg * Mathf.Deg2Rad;
            float d0 = Dist2(px - (cx + r * Mathf.Cos(r0)), py - (cy + r * Mathf.Sin(r0)));
            float d1 = Dist2(px - (cx + r * Mathf.Cos(r1)), py - (cy + r * Mathf.Sin(r1)));
            return Mathf.Min(d0, d1);
        }

        private static float DigitDist(int n, float x, float y)
        {
            switch(n)
            {
                case 1:
                    return Mathf.Min(
                        SdSegment(x, y, 0.03f, -0.43f, 0.03f, 0.43f),
                        Mathf.Min(
                            SdSegment(x, y, 0.03f, 0.43f, -0.17f, 0.27f),
                            SdSegment(x, y, -0.18f, -0.43f, 0.22f, -0.43f)));
                case 2:
                {
                    float prx = 0.24f * Mathf.Cos(-15f * Mathf.Deg2Rad);
                    float pry = 0.19f + 0.24f * Mathf.Sin(-15f * Mathf.Deg2Rad);
                    return Mathf.Min(
                        SdArcSafe(x, y, 0f, 0.19f, 0.24f, -15f, 165f),
                        Mathf.Min(
                            SdSegment(x, y, prx, pry, -0.25f, -0.42f),
                            SdSegment(x, y, -0.25f, -0.42f, 0.26f, -0.42f)));
                }
                case 3:
                    return Mathf.Min(
                        SdArcSafe(x, y, -0.02f, 0.22f, 0.21f, -90f, 155f),
                        Mathf.Min(
                            SdArcSafe(x, y, -0.02f, -0.21f, 0.23f, -155f, 90f),
                            SdSegment(x, y, -0.07f, 0.01f, -0.02f, 0.01f)));
                case 4:
                    return Mathf.Min(
                        SdSegment(x, y, 0.12f, -0.43f, 0.12f, 0.43f),
                        Mathf.Min(
                            SdSegment(x, y, 0.12f, 0.43f, -0.27f, -0.14f),
                            SdSegment(x, y, -0.27f, -0.14f, 0.28f, -0.14f)));
                case 5:
                    return Mathf.Min(
                        SdSegment(x, y, 0.22f, 0.42f, -0.20f, 0.42f),
                        Mathf.Min(
                            SdSegment(x, y, -0.20f, 0.42f, -0.22f, 0.04f),
                            SdArcSafe(x, y, -0.01f, -0.18f, 0.25f, -155f, 115f)));
                case 6:
                    return Mathf.Min(
                        SdArcSafe(x, y, 0f, -0.18f, 0.24f, 0f, 360f),
                        SdArcSafe(x, y, 0.04f, 0.02f, 0.28f, 75f, 200f));
                case 7:
                    return Mathf.Min(
                        SdSegment(x, y, -0.25f, 0.42f, 0.25f, 0.42f),
                        SdSegment(x, y, 0.25f, 0.42f, -0.08f, -0.43f));
                case 8:
                    return Mathf.Min(
                        SdArcSafe(x, y, 0f, 0.22f, 0.20f, 0f, 360f),
                        SdArcSafe(x, y, 0f, -0.20f, 0.23f, 0f, 360f));
                case 9:
                    return Mathf.Min(
                        SdArcSafe(x, y, 0f, 0.18f, 0.24f, 0f, 360f),
                        SdArcSafe(x, y, -0.04f, -0.02f, 0.28f, -105f, 20f));
                default:
                    return 10f;
            }
        }

        private static Texture2D GetStepBadge(int n)
        {
            if(n < 1 || n > 9) return null;
            if(stepBadges[n] != null) return stepBadges[n];
            const int sz = 64;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, true)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            Color ink = new Color(0.14f, 0.12f, 0.24f, 1f);
            Color ringCol = Color.white;
            const float stroke = 0.095f;
            const float aa = 2.2f / sz;
            Color[] pixels = new Color[sz * sz];
            for(int j = 0; j < sz; j++)
            {
                float y = ((j + 0.5f) / sz) * 2f - 1f;
                int row = j * sz;
                for(int i = 0; i < sz; i++)
                {
                    float x = ((i + 0.5f) / sz) * 2f - 1f;
                    float r = Dist2(x, y);
                    float circA = Mathf.Clamp01((0.94f - r) / aa + 0.5f);
                    if(circA <= 0f) { pixels[row + i] = Color.clear; continue; }
                    float rim = Mathf.Clamp01(1f - Mathf.Abs(r - 0.89f) / (aa * 1.4f)) * 0.22f;
                    Color baseCol = Color.Lerp(Accent, ringCol, rim);
                    float dd = DigitDist(n, x, y);
                    float digA = Mathf.Clamp01((stroke - dd) / (aa * 1.1f) + 0.5f);
                    Color finalCol = Color.Lerp(baseCol, ink, digA);
                    finalCol.a = circA;
                    pixels[row + i] = finalCol;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(true);
            stepBadges[n] = tex;
            return tex;
        }

        public static void Banner(string title, string subtitle)
        {
            InitStyles();
            Rect r = GUILayoutUtility.GetRect(new GUIContent(subtitle), bannerStyle, GUILayout.ExpandWidth(true));
            if(Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(r, bannerGradient, ScaleMode.StretchToFill);
                EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1f), new Color(1f, 1f, 1f, 0.16f));
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 2.5f, r.width, 2.5f), Accent);
            }
            bool fits = titleStyle.CalcSize(new GUIContent(title)).x <= r.width - 24f;
            GUI.Label(new Rect(r.x + 12f, r.y + 6f, r.width - 24f, 22f), title, fits ? titleStyle : smallTitleStyle);
            GUI.Label(new Rect(r.x + 12f, r.y + 27f, r.width - 24f, r.height - 32f), subtitle, subtitleStyle);
            GUILayout.Space(6f);
        }

        //------------------------------------------------------------------------------------------
        // Rows that break into more lines when the window is too narrow for the current language

        // Borders of the window, a box and the scroll bar.
        private const float RowInset = 40f;

        /// <summary>How many of these fit side by side: all of them, or as many equal columns as there is room for.</summary>
        private static int Columns(GUIContent[] items, float inset, bool equal)
        {
            float room = EditorGUIUtility.currentViewWidth - RowInset - inset - EditorGUI.indentLevel * 15f, sum, widest;
            Widths(items, out sum, out widest);
            if((equal ? widest * items.Length : sum) <= room) return items.Length;
            return Mathf.Clamp(Mathf.FloorToInt(room / widest), 1, items.Length);
        }

        private static void Widths(GUIContent[] items, out float sum, out float widest)
        {
            sum = 0f; widest = 1f;
            GUIStyle style = GUI.skin.button;
            foreach(GUIContent item in items)
            {
                float w = style.CalcSize(item).x + style.margin.left;
                sum += w;
                widest = Mathf.Max(widest, w);
            }
        }

        /// <summary>GUILayout.Toolbar that breaks into more lines instead of pushing its last buttons out of the window.
        /// inset: what else is on the same line. height: of one line, 0 = as Unity draws it.</summary>
        public static int Toolbar(int selected, GUIContent[] items, float inset = 0f, float height = 0f)
        {
            int columns = Columns(items, inset, true);
            if(columns >= items.Length) return height > 0f ? GUILayout.Toolbar(selected, items, GUILayout.Height(height)) : GUILayout.Toolbar(selected, items);
            int lines = (items.Length + columns - 1) / columns;
            return height > 0f ? GUILayout.SelectionGrid(selected, items, columns, GUILayout.Height(height * lines)) : GUILayout.SelectionGrid(selected, items, columns);
        }

        public static int Toolbar(int selected, string[] items, float inset = 0f, float height = 0f)
        {
            return Toolbar(selected, Array.ConvertAll(items, x => new GUIContent(x)), inset, height);
        }

        /// <summary>Width of a button: the usual one, or more when the text of this language needs it.</summary>
        public static GUILayoutOption FitWidth(string text, GUIStyle style, float usual)
        {
            return GUILayout.Width(Mathf.Max(usual, Mathf.Ceil(style.CalcSize(new GUIContent(text)).x)));
        }

        /// <summary>Label width for an Inspector whose labels are long in some languages. Set labelWidth back to 0 afterwards.</summary>
        public static float WideLabels { get { return Mathf.Max(EditorGUIUtility.labelWidth, Mathf.Min(230f, EditorGUIUtility.currentViewWidth * 0.5f)); } }

        /// <summary>Row of a material property. MaterialEditor draws sliders at Unity's own label width, which cuts long
        /// labels, so sliders are drawn here. whole: the property is an [IntRange].</summary>
        public static void PropertyRow(MaterialEditor editor, MaterialProperty p, GUIContent label, bool whole = false)
        {
            if(p.type != MaterialProperty.PropType.Range) { editor.ShaderProperty(p, label); return; }
            Rect rect = EditorGUILayout.GetControlRect(true, MaterialEditor.GetDefaultPropertyHeight(p), EditorStyles.layerMaskField);
#if UNITY_2022_1_OR_NEWER
            MaterialEditor.BeginProperty(rect, p);
#endif
            bool showMixed = EditorGUI.showMixedValue;
            try
            {
                EditorGUI.showMixedValue = p.hasMixedValue;
                EditorGUI.BeginChangeCheck();
                Vector2 limits = p.rangeLimits;
                float next = whole
                    ? EditorGUI.IntSlider(rect, label, Mathf.RoundToInt(p.floatValue), Mathf.RoundToInt(limits.x), Mathf.RoundToInt(limits.y))
                    : EditorGUI.Slider(rect, label, p.floatValue, limits.x, limits.y);
                if(EditorGUI.EndChangeCheck()) p.floatValue = next;
            }
            finally
            {
                EditorGUI.showMixedValue = showMixed;
#if UNITY_2022_1_OR_NEWER
                MaterialEditor.EndProperty();
#endif
            }
        }

        /// <summary>Popup whose label gives up spare width when the shown entry needs it.</summary>
        public static int PopupRow(GUIContent label, int selected, GUIContent[] options)
        {
            Rect rect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight, EditorStyles.popup);
            float oldWidth = EditorGUIUtility.labelWidth;
            if(selected >= 0 && selected < options.Length)
            {
                float entry = EditorStyles.popup.CalcSize(options[selected]).x + 4f;
                float text = EditorStyles.label.CalcSize(label).x + EditorGUI.indentLevel * 15f + 4f;
                EditorGUIUtility.labelWidth = Mathf.Min(oldWidth, Mathf.Max(rect.width - entry, text));
            }
            int picked = EditorGUI.Popup(rect, label, selected, options);
            EditorGUIUtility.labelWidth = oldWidth;
            return picked;
        }

        public static void Step(int number, string title, string tooltip = null)
        {
            InitStyles();
            Rect r = GUILayoutUtility.GetRect(10f, 24f, GUILayout.ExpandWidth(true));
            GUIContent content = tooltip == null ? new GUIContent(title) : new GUIContent(title, tooltip);
            Rect badge = new Rect(r.x + 1f, r.y + 3f, 18f, 18f);
            Texture2D badgeTex = GetStepBadge(number);
            if(Event.current.type == EventType.Repaint)
            {
                bool pro = EditorGUIUtility.isProSkin;
                if(badgeTex != null)
                {
                    GUI.DrawTexture(badge, badgeTex, ScaleMode.ScaleToFit, true);
                }
                else
                {
                    GUI.DrawTexture(badge, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, Accent, 0f, 9f);
                }

                float titleW = stepStyle.CalcSize(content).x;
                float lineX = r.x + 26f + titleW + 8f;
                if(lineX < r.xMax - 8f)
                {
                    Color rule = pro ? new Color(Accent.r, Accent.g, Accent.b, 0.22f) : new Color(AccentDark.r, AccentDark.g, AccentDark.b, 0.25f);
                    EditorGUI.DrawRect(new Rect(lineX, badge.center.y, r.xMax - lineX - 2f, 1f), rule);
                }
            }
            if(badgeTex == null) GUI.Label(badge, number.ToString(), badgeStyle);
            GUI.Label(new Rect(r.x + 26f, r.y, r.width - 26f, r.height), content, stepStyle);
        }

        public static void Chip(string text, Color color, float width, string tooltip = null)
        {
            InitStyles();
            Rect r = GUILayoutUtility.GetRect(width, 20f, GUILayout.Width(width));
            if(Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, 4f);
                Color border = new Color(color.r * 0.62f, color.g * 0.62f, color.b * 0.68f, 0.55f);
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, border, 1f, 4f);
            }
            GUI.Label(r, tooltip == null ? new GUIContent(text) : new GUIContent(text, tooltip), chipStyle);
        }

        // Style buttons per row (the block grows by rows as styles are added).
        private const int StylesPerRow = 4;

        /// <summary>The quality tier buttons in one row and, under them, the style buttons in a block of their own.
        /// Returns the tier clicked, or -1.</summary>
        public static int TierButtons(int highlighted = -1)
        {
            int clicked = -1;
            Color old = GUI.backgroundColor;
            var tiers = new int[MacaronCore.TierStyleFirst];
            for(int i = 0; i < tiers.Length; i++) tiers[i] = i;
            TierRows(tiers, tiers.Length, highlighted, ref clicked);
            GUILayout.Space(2f);
            EditorGUILayout.LabelField(ML.T(MacaronCore.TierStyleHeader), EditorStyles.miniBoldLabel);
            TierRows(MacaronCore.TierStyleOrder, StylesPerRow, highlighted, ref clicked);
            GUI.backgroundColor = old;
            return clicked;
        }

        private static void TierRows(int[] order, int most, int highlighted, ref int clicked)
        {
            Color old = GUI.backgroundColor;
            GUIContent[] items = Array.ConvertAll(order, i => new GUIContent(ML.T(MacaronCore.TierLabels[i]), ML.T(MacaronCore.TierTooltips[i])));
            int columns = most;
            for(int first = 0; first < items.Length; first += most)
            {
                var row = new GUIContent[Mathf.Min(most, items.Length - first)];
                Array.Copy(items, first, row, 0, row.Length);
                int fits = Columns(row, 0f, false);
                if(fits < row.Length) columns = Mathf.Min(columns, fits);
            }
            for(int first = 0; first < items.Length; first += columns)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    for(int n = 0; n < columns; n++)
                    {
                        // An unfinished row keeps the button width of a full one.
                        if(first + n >= items.Length) { GUILayout.Label(GUIContent.none, GUILayout.Height(24f)); continue; }
                        GUI.backgroundColor = order[first + n] == highlighted ? Accent : old;
                        if(GUILayout.Button(items[first + n], GUILayout.Height(24f))) clicked = order[first + n];
                    }
                }
            }
            GUI.backgroundColor = old;
        }

        public static bool BigButton(string text, float height)
        {
            return BigButton(new GUIContent(text), height);
        }

        public static bool BigButton(GUIContent content, float height)
        {
            if(bigButtonStyle == null)
            {
                bigButtonStyle = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, fontSize = 13 };
            }
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = Accent;
            bool clicked = GUILayout.Button(content, bigButtonStyle, GUILayout.Height(height));
            GUI.backgroundColor = old;
            return clicked;
        }

        //------------------------------------------------------------------------------------------
        // Foldouts
        //
        // Parent header  = full width, same look as lilToon's own section headers (lilEditorGUI.Foldout).
        // Child header   = lined up with lilToon's own child boxes (the margins of lilEditorGUI.boxOuter), a little lower
        //                  than the parent header, so a child (AO, contact shadow, PCSS ...) is told apart from its parent
        //                  (Macaron) by its width and height, with the same text size as lilToon.
        // InsetFoldout   = small foldout used inside a box ("進階設定"); its arrow is moved well inside the box border.

        public const float ChildIndent = 14f;
        private const float InsetArrow = 14f;
        // Arrow of the header foldouts: clear of the rounded left border of the header box.
        private const float HeaderArrowX = 10f;
        private static GUIStyle childHeaderStyle, parentHeaderStyle;
        private static bool headerSkinPro;

        private static void InitHeaders()
        {
            if(childHeaderStyle != null && headerSkinPro == EditorGUIUtility.isProSkin) return;
            headerSkinPro = EditorGUIUtility.isProSkin;
            GUIStyle module = GUI.skin.FindStyle("ShurikenModuleTitle") ?? EditorStyles.helpBox;
            parentHeaderStyle = new GUIStyle(module)
            {
                font = EditorStyles.label.font,
                fontSize = EditorStyles.label.fontSize,
                fontStyle = EditorStyles.label.fontStyle,
                border = new RectOffset(15, 7, 4, 4),
                contentOffset = new Vector2(HeaderArrowX + 16f, -2f),
                fixedHeight = 22f
            };
            childHeaderStyle = new GUIStyle(module)
            {
                font = EditorStyles.label.font,
                fontSize = EditorStyles.label.fontSize,
                fontStyle = EditorStyles.label.fontStyle,
                border = new RectOffset(15, 7, 4, 4),
                contentOffset = new Vector2(HeaderArrowX + 16f, -2f),
                fixedHeight = 20f
            };
        }

        private static bool HeaderFoldout(Rect rect, string title, bool open, GUIStyle style)
        {
            Event e = Event.current;
            if(e.type == EventType.Repaint)
            {
                style.Draw(rect, new GUIContent(title), false, false, false, false);
                if(open)
                {
                    Color bar = EditorGUIUtility.isProSkin ? Accent : AccentDark;
                    EditorGUI.DrawRect(new Rect(rect.x + 2f, rect.y + 3f, 2.5f, rect.height - 6f), bar);
                }
                Rect arrow = new Rect(rect.x + HeaderArrowX, rect.y + Mathf.Max(1f, (rect.height - 13f) * 0.5f - 1f), 13f, 13f);
                EditorStyles.foldout.Draw(arrow, false, false, open, false);
            }
            if(e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                open = !open;
                e.Use();
            }
            return open;
        }

        /// <summary>Full-width section header (lilToon style). Used for parents in windows (lilToon draws its own in the Inspector).</summary>
        public static bool ParentFoldout(string title, bool open)
        {
            InitHeaders();
            Rect rect = GUILayoutUtility.GetRect(16f, 22f, parentHeaderStyle, GUILayout.ExpandWidth(true));
            return HeaderFoldout(rect, title, open, parentHeaderStyle);
        }

        /// <summary>Child section header, lined up with lilToon's child boxes (boxOuter margins) and a little lower than the
        /// parent header. Draw the child's box with lilEditorGUI.boxOuter right below it so both edges line up.</summary>
        public static bool ChildFoldout(string title, bool open)
        {
            InitHeaders();
            RectOffset margin = global::lilToon.lilEditorGUI.boxOuter.margin;
            Rect rect = GUILayoutUtility.GetRect(16f, 20f, childHeaderStyle, GUILayout.ExpandWidth(true));
            rect.xMin += margin.left;
            rect.xMax -= margin.right;
            return HeaderFoldout(rect, title, open, childHeaderStyle);
        }

        /// <summary>Foldout inside a box: the arrow sits a few pixels inside the box instead of on its border.</summary>
        public static bool InsetFoldout(bool open, string title)
        {
            Rect r = EditorGUILayout.GetControlRect();
            int indent = EditorGUI.indentLevel;
            r.xMin += InsetArrow + indent * 15f;
            EditorGUI.indentLevel = 0;
            try
            {
                return EditorGUI.Foldout(r, open, title, true);
            }
            finally
            {
                EditorGUI.indentLevel = indent;
            }
        }

        /// <summary>Indents everything drawn inside it by ChildIndent (child header + its box), so children are narrower than the parent.</summary>
        // GUI.Scope skips CloseScope while the GUI is exiting (GUIUtility.ExitGUI), like Unity's own layout scopes.
        public sealed class ChildScope : GUI.Scope
        {
            public ChildScope() : this(ChildIndent) { }

            public ChildScope(float indent)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(indent);
                EditorGUILayout.BeginVertical();
            }

            protected override void CloseScope()
            {
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndHorizontal();
            }
        }

        /// <summary>Row of buttons, one pressed (selected -1 = none, for mixed values). Returns the selected index.
        /// The label gives up spare width before the buttons break into two lines.</summary>
        public static int TabRow(GUIContent label, int selected, GUIContent[] tabs)
        {
            float oldWidth = EditorGUIUtility.labelWidth, indent = EditorGUI.indentLevel * 15f, sum, widest;
            Widths(tabs, out sum, out widest);
            float text = EditorStyles.label.CalcSize(label).x + indent + 4f;
            float spare = EditorGUIUtility.currentViewWidth - RowInset - indent - widest * tabs.Length;
            EditorGUIUtility.labelWidth = Mathf.Min(oldWidth, Mathf.Max(spare, text));
            try
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.PrefixLabel(label);
                    return Toolbar(selected, tabs, EditorGUIUtility.labelWidth);
                }
            }
            finally { EditorGUIUtility.labelWidth = oldWidth; }
        }

        /// <summary>Why the shadow pattern and the transmission are greyed out.</summary>
        public static void PcfLockNote()
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField(ML.T("PCF 不支援，請切換為 PCSS。"), EditorStyles.wordWrappedMiniLabel);
            EditorGUI.indentLevel--;
        }

        //------------------------------------------------------------------------------------------
        // Light direction pad
        //
        // A disc = the light seen from the front (avatar space) / from the camera / along world Z.
        // Center = light straight from the front, rim = light from the side. "前 / 後" picks the hemisphere.
        // The arrow shows where the shadow falls.

        private static readonly int PadHash = "MacaronDirectionPad".GetHashCode();

        /// <returns>true when the user changed the direction.</returns>
        /// <param name="resetDirection">Direction of the "恢復預設方向" button (the conversion direction); null = shader default.</param>
        /// <param name="castsShadow">false for a rim light: the text leaves out where the shadow falls.</param>
        public static bool DirectionPad(ref Vector3 direction, int space, bool mixed, Vector3? resetDirection = null, bool castsShadow = true)
        {
            InitStyles();
            Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.up;
            bool changed = false;

            float size = Mathf.Clamp(EditorGUIUtility.currentViewWidth * 0.36f, 110f, 150f);

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(EditorGUI.indentLevel * 15f + 4f);
            Rect pad = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));

            EditorGUILayout.BeginVertical();
            bool front = dir.z >= 0f;
            int sel = Toolbar(front ? 0 : 1, new[] { ML.T("光在前方"), ML.T("光在後方") }, size + 4f);
            if(sel != (front ? 0 : 1))
            {
                float z = Mathf.Max(Mathf.Abs(dir.z), 0.3f) * (sel == 0 ? 1f : -1f);
                Vector2 xy = new Vector2(dir.x, dir.y);
                float xyLen = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
                xy = xy.sqrMagnitude > 1e-6f ? xy.normalized * xyLen : new Vector2(0f, xyLen);
                dir = new Vector3(xy.x, xy.y, z);
                changed = true;
            }

            GUILayout.Space(4f);
            string axisTip = ML.T(space == 0 ? "以「從正面看角色」時的左右為準。" : (space == 1 ? "以畫面的上下左右為準。" : "圓盤 = 世界 X / Y，前後 = 世界 Z。"));
            if(mixed) EditorGUILayout.LabelField(new GUIContent(ML.T("（多個材質的方向不同）"), axisTip), EditorStyles.wordWrappedMiniLabel);
            else
            {
                string text = Describe(dir, space);         // line 1 = where the light comes from, line 2 = the shadow
                if(!castsShadow) text = text.Substring(0, text.IndexOf('\n'));
                EditorGUILayout.LabelField(new GUIContent(text, axisTip), EditorStyles.wordWrappedLabel);
            }
            if(GUILayout.Button(ML.T("恢復預設方向"), EditorStyles.miniButton))
            {
                dir = resetDirection.HasValue && resetDirection.Value.sqrMagnitude > 1e-6f
                    ? resetDirection.Value.normalized : MacaronCore.DefaultDirection();
                changed = true;
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();

            // Mouse
            int id = GUIUtility.GetControlID(PadHash, FocusType.Passive, pad);
            Event e = Event.current;
            Vector2 c = pad.center;
            float radius = pad.width * 0.5f - 8f;
            switch(e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if(e.button == 0 && pad.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl = id;
                        dir = FromPad(e.mousePosition, c, radius, front);
                        changed = true;
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if(GUIUtility.hotControl == id)
                    {
                        dir = FromPad(e.mousePosition, c, radius, front);
                        changed = true;
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if(GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        e.Use();
                    }
                    break;
                case EventType.Repaint:
                    DrawPad(pad, c, radius, dir, space, mixed);
                    break;
            }

            if(changed)
            {
                direction = dir.normalized;
                GUI.changed = true;
            }
            return changed;
        }

        private static Vector3 FromPad(Vector2 mouse, Vector2 c, float radius, bool front)
        {
            Vector2 v = (mouse - c) / radius;
            v.y = -v.y;
            if(v.magnitude > 1f) v.Normalize();
            float z = Mathf.Sqrt(Mathf.Max(0f, 1f - v.sqrMagnitude));
            z = Mathf.Max(z, 0.02f) * (front ? 1f : -1f);
            return new Vector3(v.x, v.y, z).normalized;
        }

        private static void DrawPad(Rect pad, Vector2 c, float radius, Vector3 dir, int space, bool mixed)
        {
            bool pro = EditorGUIUtility.isProSkin;
            Color padBg = pro ? new Color(0.15f, 0.15f, 0.20f, 1f) : new Color(0.86f, 0.86f, 0.94f, 1f);
            Color padBorder = pro ? new Color(Accent.r, Accent.g, Accent.b, 0.30f) : new Color(AccentDark.r, AccentDark.g, AccentDark.b, 0.38f);
            GUI.DrawTexture(pad, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, padBg, 0f, 4f);
            GUI.DrawTexture(pad, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, padBorder, 1f, 4f);

            // Faint tint on the disc: shows where it can be dragged
            Handles.color = pro ? new Color(Accent.r, Accent.g, Accent.b, 0.06f) : new Color(AccentDark.r, AccentDark.g, AccentDark.b, 0.08f);
            Handles.DrawSolidDisc(new Vector3(c.x, c.y, 0f), Vector3.forward, radius);

            Color guide = pro ? new Color(1f, 1f, 1f, 0.18f) : new Color(0f, 0f, 0f, 0.20f);
            Handles.color = guide;
            Handles.DrawWireDisc(new Vector3(c.x, c.y, 0f), Vector3.forward, radius);
            Handles.DrawWireDisc(new Vector3(c.x, c.y, 0f), Vector3.forward, radius * 0.5f);
            Handles.DrawLine(new Vector3(c.x - radius, c.y, 0f), new Vector3(c.x + radius, c.y, 0f));
            Handles.DrawLine(new Vector3(c.x, c.y - radius, 0f), new Vector3(c.x, c.y + radius, 0f));

            // Figure (avatar space) or screen frame (camera / world)
            Color figure = pro ? new Color(0.76f, 0.76f, 0.95f, 0.55f) : new Color(0.32f, 0.30f, 0.52f, 0.45f);
            Handles.color = figure;
            if(space == 0)
            {
                Handles.DrawSolidDisc(new Vector3(c.x, c.y - radius * 0.36f, 0f), Vector3.forward, radius * 0.2f);
                Rect body = new Rect(c.x - radius * 0.24f, c.y - radius * 0.12f, radius * 0.48f, radius * 0.72f);
                GUI.DrawTexture(body, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, figure, 0f, 6f);
            }
            else
            {
                Rect frame = new Rect(c.x - radius * 0.42f, c.y - radius * 0.28f, radius * 0.84f, radius * 0.56f);
                Handles.DrawSolidRectangleWithOutline(frame, new Color(figure.r, figure.g, figure.b, 0.12f), figure);
            }

            if(mixed) return;

            Vector2 lightPx = c + new Vector2(dir.x, -dir.y) * radius;
            bool front = dir.z >= 0f;

            // Shadow arrow: opposite of the light, length = how much it is a side light
            Vector2 toShadow = -(lightPx - c);
            float side = toShadow.magnitude / radius;
            if(side > 0.05f)
            {
                Vector2 n = toShadow.normalized;
                Vector2 start = c + n * radius * 0.08f;
                Vector2 end = c + n * radius * (0.25f + 0.55f * side);
                Handles.color = new Color(0.24f, 0.20f, 0.48f, pro ? 0.95f : 0.85f);
                Handles.DrawAAPolyLine(4f, new Vector3(start.x, start.y, 0f), new Vector3(end.x, end.y, 0f));
                Vector2 left = new Vector2(-n.y, n.x);
                Vector3[] head =
                {
                    new Vector3(end.x + n.x * 7f, end.y + n.y * 7f, 0f),
                    new Vector3(end.x + left.x * 5f, end.y + left.y * 5f, 0f),
                    new Vector3(end.x - left.x * 5f, end.y - left.y * 5f, 0f)
                };
                Handles.DrawAAConvexPolygon(head);
            }

            // Light
            Handles.color = new Color(1f, 1f, 1f, 0.35f);
            Handles.DrawAAPolyLine(1.5f, new Vector3(c.x, c.y, 0f), new Vector3(lightPx.x, lightPx.y, 0f));
            if(front)
            {
                Handles.color = new Color(Lemon.r, Lemon.g, Lemon.b, 0.28f);
                Handles.DrawSolidDisc(new Vector3(lightPx.x, lightPx.y, 0f), Vector3.forward, 10.5f);
                Handles.color = Lemon;
                Handles.DrawSolidDisc(new Vector3(lightPx.x, lightPx.y, 0f), Vector3.forward, 6.5f);
            }
            else
            {
                Handles.color = new Color(Lemon.r, Lemon.g, Lemon.b, 0.55f);
                Handles.DrawWireDisc(new Vector3(lightPx.x, lightPx.y, 0f), Vector3.forward, 7f);
                Handles.DrawWireDisc(new Vector3(lightPx.x, lightPx.y, 0f), Vector3.forward, 5f);
            }

            GUI.Label(new Rect(pad.x, pad.yMax - 16f, pad.width, 14f), ML.T(front ? "● 光在前方" : "○ 光在後方"), centerMini);
        }

        public static string Describe(Vector3 dir, int space)
        {
            int h = dir.x < -0.3f ? -1 : (dir.x > 0.3f ? 1 : 0);    // -1 left, 1 right
            int v = dir.y > 0.3f ? 1 : (dir.y < -0.3f ? -1 : 0);     // 1 up, -1 down
            int d = dir.z > 0.35f ? 1 : (dir.z < -0.35f ? -1 : 0);   // 1 front, -1 back, 0 side
            switch(ML.Current)
            {
                case ML.Language.English:
                {
                    string from = DescribeEn(h, v, "front");
                    string to = (h != 0 || v != 0) ? DescribeEn(-h, -v, null) : "straight behind (barely visible)";
                    string side = d > 0 ? "front" : (d < 0 ? "back" : "side");
                    return "Light from the " + from + " (" + side + ")\nShadow falls to the " + to;
                }
                case ML.Language.Korean:
                {
                    string from = DescribeKo(h, v, "정면");
                    string to = (h != 0 || v != 0) ? DescribeKo(-h, -v, null) : "바로 뒤 (거의 보이지 않음)";
                    string side = d > 0 ? "앞쪽" : (d < 0 ? "뒤쪽" : "측면");
                    return from + "·" + side + "에서 빛이 비침\n그림자 방향: " + to;
                }
                case ML.Language.Japanese:
                {
                    string from = DescribeJa(h, v, "正面");
                    string to = (h != 0 || v != 0) ? DescribeJa(-h, -v, null) : "真後ろ（ほぼ見えない）";
                    string side = d > 0 ? "前方" : (d < 0 ? "後方" : "側面");
                    return from + "・" + side + "から光が当たる\n影の向き：" + to;
                }
                default:
                {
                    string hs = h < 0 ? "左" : (h > 0 ? "右" : "");
                    string vs = v > 0 ? "上" : (v < 0 ? "下" : "");
                    string ds = d > 0 ? "前方" : (d < 0 ? "後方" : "側面");
                    string from = (hs + vs).Length > 0 ? (hs + vs) : "正";
                    string sh = h < 0 ? "右" : (h > 0 ? "左" : "");
                    string sv = v > 0 ? "下" : (v < 0 ? "上" : "");
                    string to = (sh + sv).Length > 0 ? (sh + sv) : "正後方（幾乎看不到）";
                    return "光從" + from + "・" + ds + "照過來\n影子落向：" + to;
                }
            }
        }

        private static string DescribeEn(int h, int v, string center)
        {
            string hs = h < 0 ? "left" : (h > 0 ? "right" : "");
            string vs = v > 0 ? "upper" : (v < 0 ? "lower" : "");
            if(hs.Length == 0 && vs.Length == 0) return center;
            if(hs.Length == 0) return v > 0 ? "top" : "bottom";
            return vs.Length > 0 ? vs + " " + hs : hs;
        }

        private static string DescribeKo(int h, int v, string center)
        {
            string hs = h < 0 ? "왼쪽" : (h > 0 ? "오른쪽" : "");
            string vs = v > 0 ? "위" : (v < 0 ? "아래" : "");
            if(hs.Length == 0 && vs.Length == 0) return center;
            if(hs.Length == 0) return vs;
            return vs.Length > 0 ? hs + " " + vs : hs;
        }

        private static string DescribeJa(int h, int v, string center)
        {
            string vs = v > 0 ? "上" : (v < 0 ? "下" : "");
            string hs = h < 0 ? "左" : (h > 0 ? "右" : "");
            if(hs.Length == 0 && vs.Length == 0) return center;
            return hs + vs;
        }

        //------------------------------------------------------------------------------------------
        // Skin Press live 2D cross-section preview diagram

        private const int IndentCurveSamples = 48;
        private static readonly Vector3[] indentCurvePts = new Vector3[IndentCurveSamples + 1];
        private static readonly float[] indentCurveY = new float[IndentCurveSamples + 1];
        private static readonly float[] indentDentArr = new float[IndentCurveSamples + 1];
        private static readonly float[] indentShadowArr = new float[IndentCurveSamples + 1];

        /// <summary>
        /// Draws a live cross-section diagram of a finger pressing into skin, reflecting Depth, Softness,
        /// Bulge, Blush, and Contact Shadow in real time.
        /// </summary>
        public static void IndentPreviewCard(
            bool enabled,
            float maxDepth,
            float softness,
            float bulge,
            float sharpness,
            float tintStrength,
            Color tintColor,
            float shadowIntensity,
            Color shadowColor,
            bool mixed)
        {
            InitStyles();
            Rect card = GUILayoutUtility.GetRect(10f, 108f, GUILayout.ExpandWidth(true));
            Rect plot = new Rect(card.x + 8f, card.y + 6f, Mathf.Max(40f, card.width - 16f), card.height - 28f);
            Rect info = new Rect(card.x + 8f, card.yMax - 20f, Mathf.Max(40f, card.width - 16f), 16f);

            if(Event.current.type == EventType.Repaint)
            {
                bool pro = EditorGUIUtility.isProSkin;
                Color bg = pro ? new Color(0.15f, 0.15f, 0.20f, 1f) : new Color(0.89f, 0.89f, 0.95f, 1f);
                Color border = pro ? new Color(Accent.r, Accent.g, Accent.b, 0.30f) : new Color(AccentDark.r, AccentDark.g, AccentDark.b, 0.38f);
                GUI.DrawTexture(card, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, bg, 0f, 6f);
                GUI.DrawTexture(card, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, border, 1f, 6f);

                float effDepth = mixed ? 0.006f : Mathf.Clamp(maxDepth, 0f, 0.025f);
                float effSoft = mixed ? 0.012f : Mathf.Clamp(softness, 0.003f, 0.045f);
                float effBulge = mixed ? 0.15f : Mathf.Clamp(bulge, 0f, 0.6f);
                float effSharp = mixed ? 1f : Mathf.Clamp(sharpness, 0.4f, 2.5f);
                float effTint = (enabled && !mixed) ? Mathf.Clamp01(tintStrength) : (enabled ? 0.25f : 0.05f);
                float effShadow = (enabled && !mixed) ? Mathf.Clamp01(shadowIntensity) : (enabled ? 0.35f : 0.05f);
                Color effTintCol = mixed ? new Color(0.96f, 0.54f, 0.54f, 1f) : tintColor;
                Color effShadowCol = mixed ? new Color(0.68f, 0.56f, 0.58f, 1f) : shadowColor;

                float restY = plot.y + plot.height * 0.42f;
                float bottomY = plot.yMax - 2f;
                float maxDepthPx = Mathf.Max(8f, (bottomY - restY) * 0.68f);
                float depthPx = (effDepth / 0.020f) * maxDepthPx * (enabled ? 1f : 0.35f);
                depthPx = Mathf.Clamp(depthPx, enabled ? 2f : 1f, maxDepthPx);

                const float halfSpanM = 0.036f;
                const float fingerRadiusM = 0.006f;
                float pxPerM = (plot.width * 0.5f) / halfSpanM;
                float fingerRPx = Mathf.Clamp(fingerRadiusM * pxPerM, 10f, 20f);
                float cx = plot.center.x;
                float tipBottomY = restY + depthPx;

                for(int i = 0; i <= IndentCurveSamples; i++)
                {
                    float u = (i / (float)IndentCurveSamples) * 2f - 1f;
                    float x = cx + u * (plot.width * 0.5f);
                    float distM = Mathf.Abs(u) * halfSpanM;

                    float dent;
                    if(distM <= fingerRadiusM)
                    {
                        float k = distM / fingerRadiusM;
                        float cap = Mathf.Sqrt(Mathf.Max(0f, 1f - k * k * 0.72f));
                        float edgeWeight = Mathf.Clamp01(effSoft / (effSoft + 0.004f));
                        dent = Mathf.Lerp(cap, 1f - k * k * 0.32f, 0.35f * edgeWeight);
                    }
                    else
                    {
                        float t = Mathf.Clamp01(1f - (distM - fingerRadiusM) / effSoft);
                        float smooth = t * t * (3f - 2f * t);
                        dent = 0.68f * Mathf.Pow(smooth, effSharp);
                    }

                    // Side bulge peaking cleanly outside finger shoulder
                    float bDist = Mathf.Max(0f, distM - fingerRadiusM * 0.85f);
                    float bCenter = effSoft * 0.55f + 0.002f;
                    float bWidth = Mathf.Max(0.004f, effSoft * 0.55f);
                    float bArg = (bDist - bCenter) / bWidth;
                    float bulgeLift = effBulge * Mathf.Exp(-bArg * bArg * 1.6f) * (enabled ? 0.55f : 0.15f);

                    float y = Mathf.Clamp(restY + depthPx * (dent - bulgeLift), plot.y + 8f, bottomY - 3f);
                    indentCurveY[i] = y;
                    indentDentArr[i] = Mathf.Clamp01(dent);
                    indentShadowArr[i] = Mathf.Clamp01(Mathf.Exp(-(distM * distM) / (effSoft * effSoft * 0.75f + 1e-5f)));
                    indentCurvePts[i] = new Vector3(x, y, 0f);
                }

                Color prevHandles = Handles.color;
                try
                {
                    // Skin base color & per-slice blush / contact shadow gradient
                    Color skinBase = pro
                        ? new Color(0.95f, 0.79f, 0.72f, enabled ? 0.36f : 0.16f)
                        : new Color(0.96f, 0.78f, 0.70f, enabled ? 0.55f : 0.25f);
                    for(int i = 0; i < IndentCurveSamples; i++)
                    {
                        float x0 = indentCurvePts[i].x;
                        float x1 = indentCurvePts[i + 1].x;
                        float y0 = indentCurveY[i];
                        float y1 = indentCurveY[i + 1];
                        float dentAvg = 0.5f * (indentDentArr[i] + indentDentArr[i + 1]);
                        float shdAvg = 0.5f * (indentShadowArr[i] + indentShadowArr[i + 1]);

                        Color slice = skinBase;
                        if(effTint > 0.001f)
                        {
                            Color blush = effTintCol;
                            blush.a = slice.a;
                            slice = Color.Lerp(slice, blush, Mathf.Clamp01(dentAvg * effTint * 0.95f));
                        }
                        if(effShadow > 0.001f)
                        {
                            Color shd = effShadowCol;
                            shd.a = slice.a;
                            slice = Color.Lerp(slice, shd, Mathf.Clamp01(shdAvg * effShadow * 0.65f));
                        }

                        Handles.color = slice;
                        Handles.DrawAAConvexPolygon(
                            new Vector3(x0, y0, 0f),
                            new Vector3(x1, y1, 0f),
                            new Vector3(x1, bottomY, 0f),
                            new Vector3(x0, bottomY, 0f));
                    }

                    // Reference rest-surface line
                    Handles.color = pro ? new Color(1f, 1f, 1f, 0.14f) : new Color(0f, 0f, 0f, 0.16f);
                    Handles.DrawLine(new Vector3(plot.x, restY, 0f), new Vector3(plot.xMax, restY, 0f));

                    // Deformed surface contour
                    Handles.color = enabled
                        ? (pro ? new Color(0.98f, 0.85f, 0.79f, 0.92f) : new Color(0.45f, 0.30f, 0.26f, 0.92f))
                        : (pro ? new Color(0.75f, 0.75f, 0.82f, 0.45f) : new Color(0.45f, 0.45f, 0.52f, 0.45f));
                    Handles.DrawAAPolyLine(2.2f, indentCurvePts);

                    // Stylized fingertip capsule pressing into center pit
                    float tipCenterY = tipBottomY - fingerRPx * 0.82f;
                    float stemTopY = Mathf.Max(plot.y + 2f, tipCenterY - fingerRPx * 1.4f);
                    Color fingerFill = pro
                        ? new Color(Accent.r, Accent.g, Accent.b, enabled ? 0.28f : 0.12f)
                        : new Color(AccentDark.r, AccentDark.g, AccentDark.b, enabled ? 0.24f : 0.10f);
                    Color fingerStroke = pro
                        ? new Color(Accent.r, Accent.g, Accent.b, enabled ? 0.90f : 0.40f)
                        : new Color(AccentDark.r, AccentDark.g, AccentDark.b, enabled ? 0.85f : 0.40f);

                    Handles.color = fingerFill;
                    Handles.DrawSolidDisc(new Vector3(cx, tipCenterY, 0f), Vector3.forward, fingerRPx);
                    if(tipCenterY > stemTopY)
                    {
                        Handles.DrawAAConvexPolygon(
                            new Vector3(cx - fingerRPx, stemTopY, 0f),
                            new Vector3(cx + fingerRPx, stemTopY, 0f),
                            new Vector3(cx + fingerRPx, tipCenterY, 0f),
                            new Vector3(cx - fingerRPx, tipCenterY, 0f));
                    }
                    Handles.color = fingerStroke;
                    Handles.DrawWireArc(new Vector3(cx, tipCenterY, 0f), Vector3.forward, Vector3.left, 180f, fingerRPx);
                    Handles.DrawAAPolyLine(1.8f,
                        new Vector3(cx - fingerRPx, stemTopY, 0f),
                        new Vector3(cx - fingerRPx, tipCenterY, 0f));
                    Handles.DrawAAPolyLine(1.8f,
                        new Vector3(cx + fingerRPx, stemTopY, 0f),
                        new Vector3(cx + fingerRPx, tipCenterY, 0f));
                }
                finally
                {
                    Handles.color = prevHandles;
                }

                // Footer metrics + live blush/shadow color dots
                string summary;
                if(mixed) summary = ML.T("多材質數值混合（拖曳下方滑桿可統一）");
                else if(!enabled) summary = ML.T("目前未啟用（勾選上方開關即可即時預覽效果）");
                else summary = ML.F("深度 {0:0.0} mm · 柔軟 {1:0.0} mm · 擠出 {2:0}%", maxDepth * 1000f, softness * 1000f, bulge * 100f);

                string blushText = ML.T("泛紅"), shadowText = ML.T("陰影");
                float blushW = Mathf.Max(30f, EditorStyles.miniLabel.CalcSize(new GUIContent(blushText)).x);
                float shadowW = Mathf.Max(30f, EditorStyles.miniLabel.CalcSize(new GUIContent(shadowText)).x);
                float dotsW = !mixed ? 36f + blushW + shadowW : 0f;
                GUI.Label(new Rect(info.x, info.y, info.width - dotsW, info.height), summary, EditorStyles.miniLabel);

                if(!mixed)
                {
                    float rx = info.xMax;
                    Color swatchBorder = pro ? new Color(1f, 1f, 1f, 0.25f) : new Color(0f, 0f, 0f, 0.25f);
                    Color shdSwatch = new Color(shadowColor.r, shadowColor.g, shadowColor.b, Mathf.Lerp(0.25f, 1f, shadowIntensity));
                    Rect shdBox = new Rect(rx - 12f, info.y + 3f, 10f, 10f);
                    GUI.DrawTexture(shdBox, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, shdSwatch, 0f, 2f);
                    GUI.DrawTexture(shdBox, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, swatchBorder, 1f, 2f);
                    Rect shdLbl = new Rect(shdBox.x - 2f - shadowW, info.y, shadowW, info.height);
                    GUI.Label(shdLbl, shadowText, EditorStyles.miniLabel);

                    Color blushSwatch = new Color(tintColor.r, tintColor.g, tintColor.b, Mathf.Lerp(0.25f, 1f, tintStrength));
                    Rect blushBox = new Rect(shdLbl.x - 16f, info.y + 3f, 10f, 10f);
                    GUI.DrawTexture(blushBox, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, blushSwatch, 0f, 2f);
                    GUI.DrawTexture(blushBox, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, swatchBorder, 1f, 2f);
                    Rect blushLbl = new Rect(blushBox.x - 2f - blushW, info.y, blushW, info.height);
                    GUI.Label(blushLbl, blushText, EditorStyles.miniLabel);
                }
            }
            GUILayout.Space(4f);
        }
    }
}
#endif
