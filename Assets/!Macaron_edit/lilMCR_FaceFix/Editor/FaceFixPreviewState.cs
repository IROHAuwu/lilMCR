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
        static bool s_previewEnabled = true;

        public static bool PreviewEnabled => s_previewEnabled;
        public static int TargetComponentId => s_targetCompId;
        public static string TestShapeName => s_testShapeName;
        public static float TestWeight => s_testWeight;

        public static void SetPreviewEnabled(bool enabled)
        {
            if (s_previewEnabled == enabled) return;
            s_previewEnabled = enabled;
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
