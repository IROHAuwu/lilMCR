using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// The VRChat-looking controls of the side panel: a radial dial, a 2D puppet pad and a key track. Each sets
    /// GUI.changed when the user moves something, so they sit inside the usual change checks.
    /// </summary>
    internal static class MSDials
    {
        static readonly Color Base = new Color(0.055f, 0.16f, 0.17f);
        static readonly Color Track = new Color(0.14f, 0.36f, 0.37f);
        static readonly Color Fill = new Color(0.45f, 0.88f, 0.88f);
        static readonly Color Center = new Color(0.22f, 0.23f, 0.26f);
        const float Size = 164f;

        static int s_mode;          // dial: 1 = default marker, 2 = preview ring
        static int s_key = -1;      // key track: index being dragged
        static GUIStyle s_percent, s_tiny;

        static void Styles()
        {
            if (s_percent != null) return;
            s_percent = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 18 };
            s_percent.normal.textColor = Color.white;
            s_tiny = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
            s_tiny.normal.textColor = MacaronGUI.Accent;
        }

        static Vector2 Dir(float t) { float r = t * Mathf.PI * 2f; return new Vector2(Mathf.Sin(r), -Mathf.Cos(r)); }

        static float AngleT(Vector2 c, Vector2 m)
        {
            var d = m - c;
            float ang = Mathf.Atan2(d.x, -d.y) * Mathf.Rad2Deg;
            if (ang < 0f) ang += 360f;
            return ang / 360f;
        }

        /// <summary>Keeps a drag from jumping across the top (100% to 0% or back).</summary>
        static float NoWrap(float t, float old) { return Mathf.Abs(t - old) > 0.5f ? (old > 0.5f ? 1f : 0f) : t; }

        static Rect Square()
        {
            Rect row = GUILayoutUtility.GetRect(10f, Size + 12f, GUILayout.ExpandWidth(true));
            return new Rect(row.center.x - Size * 0.5f, row.y + 6f, Size, Size);
        }

        /// <summary>
        /// VRChat's radial: the ring fills clockwise from the top. Drag the ring to preview; drag the lavender marker
        /// to set the default (the preview follows it). Dots on the ring are the drives' key positions.
        /// </summary>
        public static void Radial(ref float preview, ref float def, IList<MSDrive> drives)
        {
            Styles();
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Rect r = Square();
            Vector2 c = r.center;
            float R = Size * 0.5f - 12f, ri = R * 0.62f;
            Vector2 marker = c + Dir(def) * (R + 5f);
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button != 0) break;
                    if ((e.mousePosition - marker).magnitude < 11f) s_mode = 1;
                    else if ((e.mousePosition - c).magnitude <= R + 4f) { s_mode = 2; preview = AngleT(c, e.mousePosition); GUI.changed = true; }
                    else break;
                    GUIUtility.hotControl = id; e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    if (s_mode == 1) { def = NoWrap(AngleT(c, e.mousePosition), def); preview = def; }
                    else preview = NoWrap(AngleT(c, e.mousePosition), preview);
                    GUI.changed = true; e.Use();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
                case EventType.Repaint:
                    Handles.BeginGUI();
                    Handles.color = Track; Handles.DrawSolidDisc(c, Vector3.forward, R + 2f);
                    Handles.color = Base; Handles.DrawSolidDisc(c, Vector3.forward, R);
                    if (preview > 0.0005f)
                    {
                        Handles.color = new Color(Fill.r, Fill.g, Fill.b, 0.85f);
                        Handles.DrawSolidArc(c, Vector3.forward, new Vector3(0f, -1f, 0f), preview * 360f, R);
                    }
                    Handles.color = Center; Handles.DrawSolidDisc(c, Vector3.forward, ri);
                    Handles.color = new Color(1f, 1f, 1f, 0.8f);
                    if (drives != null)
                        foreach (var d in drives)
                            if (d != null && d.keys != null)
                                foreach (var k in d.keys) Handles.DrawSolidDisc(c + Dir(k.time) * (ri + R) * 0.5f, Vector3.forward, 2.2f);
                    // preview knob at the end of the fill
                    Vector2 knob = c + Dir(preview) * (ri + R) * 0.5f;
                    Handles.color = new Color(0f, 0f, 0f, 0.35f); Handles.DrawSolidDisc(knob + new Vector2(0f, 1f), Vector3.forward, 7f);
                    Handles.color = Color.white; Handles.DrawSolidDisc(knob, Vector3.forward, 6f);
                    // default marker
                    Handles.color = MacaronGUI.Accent;
                    Handles.DrawAAPolyLine(2.5f, c + Dir(def) * ri, c + Dir(def) * R);
                    Handles.DrawSolidDisc(marker, Vector3.forward, s_mode == 1 && GUIUtility.hotControl == id ? 7f : 5.5f);
                    Handles.EndGUI();
                    GUI.Label(new Rect(c.x - ri, c.y - 14f, ri * 2f, 24f), Mathf.RoundToInt(preview * 100f) + "%", s_percent);
                    GUI.Label(new Rect(c.x - ri, c.y + 8f, ri * 2f, 14f), MSText.T("預設") + " " + Mathf.RoundToInt(def * 100f) + "%", s_tiny);
                    break;
            }
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Pan);
        }

        /// <summary>VRChat's 2D puppet: drag the dot to preview; letting go brings it back to the center.</summary>
        public static void Puppet(ref Vector2 xy)
        {
            Styles();
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Rect r = Square();
            Vector2 c = r.center;
            float R = Size * 0.5f - 6f, reach = R - 12f;
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button != 0 || (e.mousePosition - c).magnitude > R) break;
                    xy = ToXY(c, reach, e.mousePosition);
                    GUI.changed = true; GUIUtility.hotControl = id; e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    xy = ToXY(c, reach, e.mousePosition); GUI.changed = true; e.Use();
                    break;
                case EventType.MouseUp:
                    // like VRChat: letting go springs the stick back to the center
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; xy = Vector2.zero; GUI.changed = true; e.Use(); }
                    break;
                case EventType.Repaint:
                    Handles.BeginGUI();
                    Handles.color = Track; Handles.DrawSolidDisc(c, Vector3.forward, R + 2f);
                    Handles.color = Base; Handles.DrawSolidDisc(c, Vector3.forward, R);
                    Handles.color = new Color(1f, 1f, 1f, 0.10f);
                    Handles.DrawWireDisc(c, Vector3.forward, reach * 0.5f);
                    Handles.DrawAAPolyLine(1.5f, c + new Vector2(-reach, 0f), c + new Vector2(reach, 0f));
                    Handles.DrawAAPolyLine(1.5f, c + new Vector2(0f, -reach), c + new Vector2(0f, reach));
                    // the four directions
                    Handles.color = new Color(1f, 1f, 1f, 0.55f);
                    for (int i = 0; i < 4; i++)
                    {
                        Vector2 d = Dir(i * 0.25f), n = new Vector2(-d.y, d.x);
                        Vector2 tip = c + d * (R - 4f), b = c + d * (R - 10f);
                        Handles.DrawAAConvexPolygon(tip, b + n * 5f, b - n * 5f);
                    }
                    Vector2 dot = c + new Vector2(xy.x, -xy.y) * reach;
                    Handles.color = new Color(Fill.r, Fill.g, Fill.b, 0.5f);
                    Handles.DrawAAPolyLine(3f, c, dot);
                    Handles.color = new Color(0f, 0f, 0f, 0.35f); Handles.DrawSolidDisc(dot + new Vector2(0f, 1.5f), Vector3.forward, 10f);
                    Handles.color = Color.white; Handles.DrawSolidDisc(dot, Vector3.forward, 9f);
                    Handles.color = Fill; Handles.DrawSolidDisc(dot, Vector3.forward, 4f);
                    Handles.EndGUI();
                    break;
            }
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Pan);
        }

        static Vector2 ToXY(Vector2 c, float reach, Vector2 m)
        {
            var v = (m - c) / reach;
            v.y = -v.y;
            return Vector2.ClampMagnitude(v, 1f);
        }

        /// <summary>Which of the puppet's five poses (rest, up, right, down, left) the stick is nearest to.</summary>
        public static int NearestPose(Vector2 xy)
        {
            if (xy.magnitude < 0.35f) return 0;
            if (Mathf.Abs(xy.y) >= Mathf.Abs(xy.x)) return xy.y > 0 ? 1 : 3;
            return xy.x > 0 ? 2 : 4;
        }

        /// <summary>
        /// One drive's keys on a 0–100% track. Drag a dot to move it (the preview follows), click an empty spot to add a
        /// key there, right-click a dot to remove it (at least two stay). Returns the key that was picked, or -1.
        /// </summary>
        public static int KeyTrack(MSDrive d, ref float preview)
        {
            Styles();
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Rect row = GUILayoutUtility.GetRect(10f, 24f, GUILayout.ExpandWidth(true));
            float x0 = row.x + 10f, x1 = row.xMax - 10f, y = row.center.y;
            System.Func<float, float> X = t => Mathf.Lerp(x0, x1, t);
            int near = -1; float best = 9f;
            Event e = Event.current;
            for (int k = 0; k < d.keys.Count; k++)
            {
                float dist = Mathf.Abs(e.mousePosition.x - X(d.keys[k].time));
                if (dist < best && Mathf.Abs(e.mousePosition.y - y) < 10f) { best = dist; near = k; }
            }
            int picked = -1;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (!row.Contains(e.mousePosition)) break;
                    float t = Mathf.InverseLerp(x0, x1, e.mousePosition.x);
                    if (e.button == 1)
                    {
                        if (near >= 0 && d.keys.Count > 2) { d.keys.RemoveAt(near); GUI.changed = true; e.Use(); }
                        break;
                    }
                    if (e.button != 0) break;
                    if (near >= 0) { s_key = near; preview = d.keys[near].time; picked = near; }
                    else { d.keys.Add(new MSKey(t, MSAnim.Evaluate(d, t))); s_key = d.keys.Count - 1; preview = t; picked = s_key; }
                    GUI.changed = true; GUIUtility.hotControl = id; e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id || s_key < 0 || s_key >= d.keys.Count) break;
                    var key = d.keys[s_key];
                    key.time = Mathf.Clamp01(Mathf.InverseLerp(x0, x1, e.mousePosition.x));
                    d.keys[s_key] = key;
                    preview = key.time; picked = s_key;
                    GUI.changed = true; e.Use();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; s_key = -1; e.Use(); }
                    break;
                case EventType.Repaint:
                    EditorGUI.DrawRect(new Rect(x0, y - 2f, x1 - x0, 4f), Track);
                    EditorGUI.DrawRect(new Rect(x0, y - 2f, (x1 - x0) * Mathf.Clamp01(preview), 4f), new Color(Fill.r, Fill.g, Fill.b, 0.6f));
                    EditorGUI.DrawRect(new Rect(X(preview) - 0.5f, y - 8f, 1f, 16f), Color.white);
                    Handles.BeginGUI();
                    for (int k = 0; k < d.keys.Count; k++)
                    {
                        bool hot = (GUIUtility.hotControl == id && k == s_key) || k == near;
                        Handles.color = MacaronGUI.Accent;
                        Handles.DrawSolidDisc(new Vector2(X(d.keys[k].time), y), Vector3.forward, hot ? 6.5f : 5f);
                    }
                    if (near < 0 && GUIUtility.hotControl == 0 && row.Contains(e.mousePosition))
                    {
                        Handles.color = new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.35f);
                        Handles.DrawSolidDisc(new Vector2(Mathf.Clamp(e.mousePosition.x, x0, x1), y), Vector3.forward, 5f);
                    }
                    Handles.EndGUI();
                    break;
            }
            if (row.Contains(e.mousePosition) && e.type == EventType.MouseMove) HandleUtility.Repaint();
            return picked;
        }
    }
}
