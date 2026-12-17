using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace lilMCR.FaceFix
{
    internal static class FaceFixPreviewState
    {
        public static event Action ToggleChanged;

        static int s_targetCompId;
        static string s_testShapeName = "";
        static float s_testWeight;
        // The Scene preview runs only after the user turns it on, and only while a Face Fix Inspector is showing.
        // Leaving the component turns it off again, so adding or selecting a Face Fix never starts a preview by itself.
        static bool s_userWants;
        // Stack of currently shown Face Fix Inspectors: top entry is the active preview target.
        static readonly List<int> s_inspectedStack = new List<int>();
        static int s_revision;

        public static int Revision => s_revision;

        public static bool PreviewEnabled => s_inspectedStack.Count > 0 && s_userWants;
        public static int PreviewComponentId => PreviewEnabled ? s_inspectedStack[s_inspectedStack.Count - 1] : 0;
        public static bool IsPreviewing(MacaronFaceFix comp) => comp != null && PreviewComponentId == comp.GetInstanceID();
        public static bool UserWantsPreview => s_userWants;
        public static int TargetComponentId => s_targetCompId;
        public static string TestShapeName => s_testShapeName;
        public static float TestWeight => s_testWeight;

        // The Inspector's button.
        public static void SetPreviewEnabled(bool enabled)
        {
            if (s_userWants == enabled) return;
            int before = PreviewComponentId;
            s_userWants = enabled;
            NotifyIfChanged(before);
        }

        // Inspector OnEnable / OnDisable (stacked: a locked second Inspector may show another component too).
        public static void InspectorShown(MacaronFaceFix comp)
        {
            int before = PreviewComponentId;
            if (comp != null) s_inspectedStack.Add(comp.GetInstanceID());
            NotifyIfChanged(before);
        }

        public static void InspectorHidden(MacaronFaceFix comp)
        {
            int before = PreviewComponentId;
            if (comp == null)
            {
                if (s_inspectedStack.Count > 0)
                    s_inspectedStack.RemoveAt(s_inspectedStack.Count - 1);
            }
            else
            {
                int idx = s_inspectedStack.LastIndexOf(comp.GetInstanceID());
                if (idx >= 0) s_inspectedStack.RemoveAt(idx);
            }
            if (s_inspectedStack.Count == 0)
                s_userWants = false;   // leaving the component ends the preview; it starts off next time
            NotifyIfChanged(before);
        }

        public static void RequestRefresh()
        {
            s_revision++;
            if (!PreviewEnabled) return;
            ToggleChanged?.Invoke();
            SceneView.RepaintAll();
        }

        static void NotifyIfChanged(int before)
        {
            if (before == PreviewComponentId) return;
            ToggleChanged?.Invoke();
            SceneView.RepaintAll();
        }

        public static void SetTestState(MacaronFaceFix comp, string shapeName, float weight)
        {
            int id = comp != null ? comp.GetInstanceID() : 0;
            shapeName = shapeName ?? "";
            weight = Mathf.Clamp(weight, 0f, 100f);
            if (s_targetCompId == id && string.Equals(s_testShapeName, shapeName, StringComparison.Ordinal)
                && Mathf.Approximately(s_testWeight, weight))
                return;
            s_targetCompId = id;
            s_testShapeName = shapeName;
            s_testWeight = weight;
            SceneView.RepaintAll();
        }

        public static void ClearTestFor(MacaronFaceFix comp)
        {
            if (comp == null || s_targetCompId != comp.GetInstanceID()) return;
            s_targetCompId = 0;
            s_testShapeName = "";
            s_testWeight = 0f;
            SceneView.RepaintAll();
        }
    }
}
