using System;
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
        // The Scene preview runs only while a Face Fix Inspector is showing (on by default there), so a preview left on
        // does not keep running in the background. "Stop Preview" is remembered for the session: coming back keeps it off.
        static int s_inspectorCount;
        static bool s_userStopped;

        public static bool PreviewEnabled => s_inspectorCount > 0 && !s_userStopped;
        public static bool UserWantsPreview => !s_userStopped;
        public static int TargetComponentId => s_targetCompId;
        public static string TestShapeName => s_testShapeName;
        public static float TestWeight => s_testWeight;

        // The Inspector's button.
        public static void SetPreviewEnabled(bool enabled)
        {
            if (s_userStopped == !enabled) return;
            bool before = PreviewEnabled;
            s_userStopped = !enabled;
            NotifyIfChanged(before);
        }

        // Inspector OnEnable / OnDisable (counted: a locked second Inspector may show it too).
        public static void InspectorShown()
        {
            bool before = PreviewEnabled;
            s_inspectorCount++;
            NotifyIfChanged(before);
        }

        public static void InspectorHidden()
        {
            bool before = PreviewEnabled;
            s_inspectorCount = Math.Max(0, s_inspectorCount - 1);
            NotifyIfChanged(before);
        }

        static void NotifyIfChanged(bool before)
        {
            if (before == PreviewEnabled) return;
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
