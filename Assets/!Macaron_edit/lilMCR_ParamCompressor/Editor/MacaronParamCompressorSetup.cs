using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace liltoon_MCR
{
    /// <summary>
    /// Adds the lilMCR Param Compressor to an avatar as a plain unpacked GameObject under &lt;AvatarRoot&gt;/lilMCR/
    /// (non-destructive: nothing on the avatar or its assets is changed; delete the object to undo).
    /// Registers itself with the upload-failure notice of lilMCR.
    /// </summary>
    [InitializeOnLoad]
    public static class MacaronParamCompressorSetup
    {
        public const string ObjectName = MacaronContainer.ParamCompressorName;
        public const string PrefabFileName = "lilMCR Param Compressor.prefab";
        public const string PrefabFolder = MacaronCore.GeneratedDir;
        public const string LegacyPrefabFolder = MacaronCore.LegacyGeneratedDir;
        public const string PrefabPath = PrefabFolder + "/" + PrefabFileName;
        public const string LegacyPrefabPath = LegacyPrefabFolder + "/" + PrefabFileName;
        private const string MenuPath = MacaronCore.MenuRoot + "Param Compressor パラメータ圧縮/Add 追加 (Selected Avatar)";

        static MacaronParamCompressorSetup()
        {
            MacaronParamNotice.AddCompressor = Add;
            MacaronParamNotice.HasCompressor = Has;
            MacaronParamNotice.DrawEstimate = DrawEstimate;
            MacaronParamNotice.SupportsNativeVariableWidth = () => VrcParamApi.SupportsNativeVariableWidth;
        }

        // Chart in the upload-failure notice (default settings, or the avatar's own compressor settings).
        private static void DrawEstimate(GameObject avatar)
        {
            if(avatar == null) return;
            MacaronParamCompressor settings = avatar.GetComponentInChildren<MacaronParamCompressor>(true);
            MacaronParamEstimate.Result r = MacaronParamEstimate.Cached(avatar, settings, false);
            if(MacaronParamEstimate.DrawChart(avatar, r, settings)) MacaronParamEstimate.Cached(avatar, settings, true);
        }

        public static bool Has(GameObject avatar)
        {
            return avatar != null && avatar.GetComponentInChildren<MacaronParamCompressor>(true) != null;
        }

        /// <summary>Adds an unpacked compressor GameObject under the avatar's lilMCR container (or returns the existing one). Undo-able.</summary>
        public static GameObject Add(GameObject avatar)
        {
            if(avatar == null) return null;
            MacaronParamCompressor existing = avatar.GetComponentInChildren<MacaronParamCompressor>(true);
            if(existing != null) return existing.gameObject;

            Transform container = MacaronContainer.EnsureRoot(avatar);
            var instance = new GameObject(MacaronContainer.ParamCompressorName);
            Undo.RegisterCreatedObjectUndo(instance, "Add lilMCR Param Compressor");
            Undo.SetTransformParent(instance.transform, container, false, "Add lilMCR Param Compressor");
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            instance.transform.SetAsLastSibling();
            instance.AddComponent<MacaronParamCompressor>();
            EditorSceneManager.MarkSceneDirty(avatar.scene);
            return instance;
        }

        //------------------------------------------------------------------------------------------
        // Menu (the same as the notice's "Add" button, for adding it before an upload fails)

        [MenuItem(MenuPath, false, 33)]
        private static void AddToSelected()
        {
            Transform root = MacaronCore.FindAvatarRoot(Selection.activeGameObject.transform);
            if(root == null) return;
            if(Has(root.gameObject))
            {
                EditorUtility.DisplayDialog("lilMCR", ML.T("這個角色已經加入 parameters 壓縮。"), "OK");
                return;
            }
            string dialogText = ML.T(VrcParamApi.SupportsNativeVariableWidth ? MacaronParamNotice.NativeIssuesText : MacaronParamNotice.IssuesText);
            if(!EditorUtility.DisplayDialog(ML.T("添加 parameters 壓縮"), dialogText, ML.T("添加"), ML.T("取消"))) return;
            GameObject added = Add(root.gameObject);
            if(added != null)
            {
                Selection.activeGameObject = added;
                EditorGUIUtility.PingObject(added);
            }
        }

        [MenuItem(MenuPath, true)]
        private static bool AddToSelectedValidate()
        {
            return Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject);
        }
    }

    //==============================================================================================

    [CustomEditor(typeof(MacaronParamCompressor))]
    public class MacaronParamCompressorEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            ML.LanguagePopup();
            bool nativeSupported = VrcParamApi.SupportsNativeVariableWidth;

            EditorGUILayout.HelpBox(ML.T("上傳時，只有同步參數超過 VRChat 上限（256 bit）才會壓縮；沒有超過時不做任何改變。不會修改原本的動畫或參數檔案，刪除這個物件即可還原。"), MessageType.Info);

            if(!nativeSupported)
            {
                EditorGUILayout.HelpBox(ML.T("目前 VRChat SDK 低於 3.10.6：將自動使用時分輪流壓縮。升級至 SDK 3.10.6+ 可啟用 0 延遲的官方原生可變位元最佳化。"), MessageType.Info);
            }

            serializedObject.Update();
            EditorGUI.BeginChangeCheck();

            SerializedProperty propUseNative = serializedObject.FindProperty("useNativeVariableWidth");
            SerializedProperty propOptFloat = serializedObject.FindProperty("optimizeFloatBitWidth");
            SerializedProperty propMinFloat = serializedObject.FindProperty("minFloatBitWidth");
            SerializedProperty propAllowTdm = serializedObject.FindProperty("allowTimeDivisionFallback");
            SerializedProperty propMaxSteps = serializedObject.FindProperty("maxSyncSteps");
            SerializedProperty propExBools = serializedObject.FindProperty("excludeBools");
            SerializedProperty propExInts = serializedObject.FindProperty("excludeInts");
            SerializedProperty propExFloats = serializedObject.FindProperty("excludeFloats");
            SerializedProperty propExNames = serializedObject.FindProperty("excludedNames");
            SerializedProperty propExPrefixes = serializedObject.FindProperty("excludedPrefixes");
            SerializedProperty propExSuffixes = serializedObject.FindProperty("excludedSuffixes");

            if(nativeSupported)
            {
                EditorGUILayout.PropertyField(propUseNative, new GUIContent(ML.T("優先使用官方原生可變位元（SDK 3.10.6+，0 延遲）")));
                using(new EditorGUI.DisabledScope(!propUseNative.boolValue))
                {
                    EditorGUI.indentLevel++;
                    EditorGUILayout.PropertyField(propOptFloat, new GUIContent(ML.T("允許最佳化 Float 位元與符號（[0, 1] 轉無符號）")));
                    using(new EditorGUI.DisabledScope(!propOptFloat.boolValue || propExFloats.boolValue))
                    {
                        EditorGUILayout.PropertyField(propMinFloat, new GUIContent(ML.T("Float 最低位元下限")));
                    }
                    EditorGUI.indentLevel--;
                }

                GUILayout.Space(4f);
                EditorGUILayout.PropertyField(propAllowTdm, new GUIContent(ML.T("超標時允許退回時分壓縮（非官方，含延遲風險）")));

                using(new EditorGUI.DisabledScope(!propAllowTdm.boolValue))
                {
                    EditorGUI.indentLevel++;
                    EditorGUILayout.PropertyField(propMaxSteps, new GUIContent(ML.T("最多輪流次數"), ML.T("會使用能低於上限的最少次數；次數越多，其他玩家看到的延遲越長。")));
                    EditorGUILayout.PropertyField(propExBools, new GUIContent(ML.T("不壓縮 Bool")));
                    EditorGUI.indentLevel--;
                }

                GUILayout.Space(4f);
                EditorGUILayout.PropertyField(propExInts, new GUIContent(ML.T("不壓縮 Int")));
                EditorGUILayout.PropertyField(propExFloats, new GUIContent(ML.T("不壓縮 Float")));
                EditorGUILayout.PropertyField(propExNames, new GUIContent(ML.T("不壓縮的完整名稱")), true);
                EditorGUILayout.PropertyField(propExPrefixes, new GUIContent(ML.T("不壓縮的名稱開頭")), true);
                EditorGUILayout.PropertyField(propExSuffixes, new GUIContent(ML.T("不壓縮的名稱結尾")), true);
            }
            else
            {
                EditorGUILayout.PropertyField(propMaxSteps, new GUIContent(ML.T("最多輪流次數"), ML.T("會使用能低於上限的最少次數；次數越多，其他玩家看到的延遲越長。")));
                EditorGUILayout.PropertyField(propExBools, new GUIContent(ML.T("不壓縮 Bool")));
                EditorGUILayout.PropertyField(propExInts, new GUIContent(ML.T("不壓縮 Int")));
                EditorGUILayout.PropertyField(propExFloats, new GUIContent(ML.T("不壓縮 Float")));
                EditorGUILayout.PropertyField(propExNames, new GUIContent(ML.T("不壓縮的完整名稱")), true);
                EditorGUILayout.PropertyField(propExPrefixes, new GUIContent(ML.T("不壓縮的名稱開頭")), true);
                EditorGUILayout.PropertyField(propExSuffixes, new GUIContent(ML.T("不壓縮的名稱結尾")), true);
            }

            bool changed = EditorGUI.EndChangeCheck();
            serializedObject.ApplyModifiedProperties();

            // Compute estimate first so we only show the yellow TDM warning when time-division is actually active or SDK < 3.10.6.
            var compressor = (MacaronParamCompressor)target;
            Transform root = compressor != null ? MacaronCore.FindAvatarRoot(compressor.transform) : null;
            MacaronParamEstimate.Result r = null;
            if(root != null && !EditorUtility.IsPersistent(compressor))
            {
                r = MacaronParamEstimate.Cached(root.gameObject, compressor, changed);
            }

            bool showTdmWarning = !nativeSupported || (propAllowTdm.boolValue && (r == null || r.Compresses));
            if(showTdmWarning)
            {
                GUILayout.Space(4f);
                EditorGUILayout.HelpBox(ML.T(MacaronParamNotice.TimeDivisionWarningText), MessageType.Warning);
            }

            if(r != null)
            {
                GUILayout.Space(6f);
                if(MacaronParamEstimate.DrawChart(root.gameObject, r, compressor))
                {
                    MacaronParamEstimate.Cached(root.gameObject, compressor, true);
                    Repaint();
                }
            }

            GUILayout.Space(6f);
            EditorGUILayout.HelpBox(ML.T(nativeSupported && propUseNative.boolValue ? MacaronParamNotice.NativeIssuesText : MacaronParamNotice.IssuesText), MessageType.None);
        }
    }
}
