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
            MacaronParamNotice.ResetEstimate = MacaronParamEstimate.Invalidate;
            MacaronParamNotice.SupportsNativeVariableWidth = () => VrcParamApi.SupportsNativeVariableWidth;
        }

        // Chart in the upload-failure notice (default settings, or the avatar's own compressor settings).
        private static void DrawEstimate(GameObject avatar)
        {
            if(avatar == null) return;
            // Without a working one: the settings that Add would switch on.
            MacaronParamCompressor settings = FindWorking(avatar) ?? FindReusable(avatar);
            MacaronParamEstimate.Result r = MacaronParamEstimate.Cached(avatar, settings, false);
            if(MacaronParamEstimate.DrawChart(avatar, r, settings)) MacaronParamEstimate.Cached(avatar, settings, true);
        }

        public static bool Has(GameObject avatar)
        {
            return FindWorking(avatar) != null;
        }

        // The component the build uses: the build ignores one that is switched off.
        private static MacaronParamCompressor FindWorking(GameObject avatar)
        {
            if(avatar == null) return null;
            foreach(MacaronParamCompressor c in avatar.GetComponentsInChildren<MacaronParamCompressor>(true))
                if(IsWorking(c, avatar.transform)) return c;
            return null;
        }

        internal static bool IsWorking(MacaronParamCompressor c, Transform avatar)
        {
            return c != null && c.enabled && MacaronCore.IsActiveInAvatar(c.transform, avatar);
        }

        // A switched-off compressor that can be switched on again without showing anything else of the avatar.
        private static MacaronParamCompressor FindReusable(GameObject avatar)
        {
            Transform container = MacaronContainer.FindRoot(avatar);
            foreach(MacaronParamCompressor c in avatar.GetComponentsInChildren<MacaronParamCompressor>(true))
                if(c.transform == avatar.transform || c.transform.parent == container || MacaronCore.IsActiveInAvatar(c.transform.parent, avatar.transform)) return c;
            return null;
        }

        /// <summary>Adds an unpacked compressor GameObject under the avatar's lilMCR container, or switches the existing one on. Undo-able.</summary>
        public static GameObject Add(GameObject avatar)
        {
            if(avatar == null) return null;
            MacaronParamCompressor existing = FindWorking(avatar);
            if(existing != null) return existing.gameObject;

            existing = FindReusable(avatar);
            if(existing != null)
            {
                if(existing.gameObject != avatar && existing.transform.parent == MacaronContainer.FindRoot(avatar)) MacaronContainer.EnsureRoot(avatar);
                if(existing.gameObject != avatar && !existing.gameObject.activeSelf)
                {
                    Undo.RecordObject(existing.gameObject, "Add lilMCR Param Compressor");
                    existing.gameObject.SetActive(true);
                    if(PrefabUtility.IsPartOfPrefabInstance(existing.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(existing.gameObject);
                }
                if(!existing.enabled)
                {
                    Undo.RecordObject(existing, "Add lilMCR Param Compressor");
                    existing.enabled = true;
                    if(PrefabUtility.IsPartOfPrefabInstance(existing)) PrefabUtility.RecordPrefabInstancePropertyModifications(existing);
                }
                EditorSceneManager.MarkSceneDirty(avatar.scene);
                return existing.gameObject;
            }

            Transform container = MacaronContainer.EnsureRoot(avatar);
            var instance = new GameObject(MacaronContainer.ParamCompressorName);
            Undo.RegisterCreatedObjectUndo(instance, "Add lilMCR Param Compressor");
            Undo.SetTransformParent(instance.transform, container, false, "Add lilMCR Param Compressor");
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            instance.transform.SetAsLastSibling();
            Undo.AddComponent<MacaronParamCompressor>(instance);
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
        SerializedProperty propUseNative;
        SerializedProperty propOptFloat;
        SerializedProperty propMinFloat;
        SerializedProperty propAllowTdm;
        SerializedProperty propMaxSteps;
        SerializedProperty propExBools;
        SerializedProperty propExInts;
        SerializedProperty propExFloats;
        SerializedProperty propExNames;
        SerializedProperty propExPrefixes;
        SerializedProperty propExSuffixes;

        static ML.Language s_cachedLang = (ML.Language)(-1);
        static GUIContent s_lblUseNative;
        static GUIContent s_lblOptFloat;
        static GUIContent s_lblMinFloat;
        static GUIContent s_lblAllowTdm;
        static GUIContent s_lblMaxSteps;
        static GUIContent s_lblExBools;
        static GUIContent s_lblExInts;
        static GUIContent s_lblExFloats;
        static GUIContent s_lblExNames;
        static GUIContent s_lblExPrefixes;
        static GUIContent s_lblExSuffixes;

        void OnEnable()
        {
            MacaronParamEstimate.Invalidate();
            BindProperties();
        }

        void BindProperties()
        {
            propUseNative = serializedObject.FindProperty("useNativeVariableWidth");
            propOptFloat = serializedObject.FindProperty("optimizeFloatBitWidth");
            propMinFloat = serializedObject.FindProperty("minFloatBitWidth");
            propAllowTdm = serializedObject.FindProperty("allowTimeDivisionFallback");
            propMaxSteps = serializedObject.FindProperty("maxSyncSteps");
            propExBools = serializedObject.FindProperty("excludeBools");
            propExInts = serializedObject.FindProperty("excludeInts");
            propExFloats = serializedObject.FindProperty("excludeFloats");
            propExNames = serializedObject.FindProperty("excludedNames");
            propExPrefixes = serializedObject.FindProperty("excludedPrefixes");
            propExSuffixes = serializedObject.FindProperty("excludedSuffixes");
        }

        static void EnsureLabels()
        {
            ML.Language lang = ML.Current;
            if(s_cachedLang == lang && s_lblUseNative != null) return;
            s_cachedLang = lang;
            s_lblUseNative = new GUIContent(ML.T("優先使用官方原生可變位元（SDK 3.10.6+，0 延遲）"));
            s_lblOptFloat = new GUIContent(ML.T("允許最佳化 Float 位元與符號（[0, 1] 轉無符號）"));
            s_lblMinFloat = new GUIContent(ML.T("Float 最低位元下限"));
            s_lblAllowTdm = new GUIContent(ML.T("超標時允許退回時分壓縮（非官方，含延遲風險）"));
            s_lblMaxSteps = new GUIContent(ML.T("最多輪流次數"), ML.T("會使用能低於上限的最少次數；次數越多，其他玩家看到的延遲越長。"));
            s_lblExBools = new GUIContent(ML.T("不壓縮 Bool"));
            s_lblExInts = new GUIContent(ML.T("不壓縮 Int"));
            s_lblExFloats = new GUIContent(ML.T("不壓縮 Float"));
            s_lblExNames = new GUIContent(ML.T("不壓縮的完整名稱"));
            s_lblExPrefixes = new GUIContent(ML.T("不壓縮的名稱開頭"));
            s_lblExSuffixes = new GUIContent(ML.T("不壓縮的名稱結尾"));
        }

        // These labels are too long for the label column: the box goes in front and the text uses the whole line.
        static void ToggleLine(SerializedProperty property, GUIContent label)
        {
            Rect r = EditorGUILayout.GetControlRect();
            using(var scope = new EditorGUI.PropertyScope(r, label, property))
            {
                EditorGUI.BeginChangeCheck();
                bool on = EditorGUI.ToggleLeft(r, new GUIContent(scope.content) { tooltip = scope.content.text }, property.boolValue);
                if(EditorGUI.EndChangeCheck()) property.boolValue = on;
            }
        }

        public override void OnInspectorGUI()
        {
            ML.LanguagePopup();
            EnsureLabels();
            bool nativeSupported = VrcParamApi.SupportsNativeVariableWidth;

            EditorGUILayout.HelpBox(ML.T("上傳時，只有同步參數超過 VRChat 上限（256 bit）才會壓縮；沒有超過時不做任何改變。不會修改原本的動畫或參數檔案，刪除這個物件即可還原。"), MessageType.Info);

            if(!nativeSupported)
            {
                EditorGUILayout.HelpBox(ML.T("目前 VRChat SDK 低於 3.10.6：將自動使用時分輪流壓縮。升級至 SDK 3.10.6+ 可啟用 0 延遲的官方原生可變位元最佳化。"), MessageType.Info);
            }

            serializedObject.Update();
            if(propUseNative == null) BindProperties();
            EditorGUI.BeginChangeCheck();
            EditorGUIUtility.labelWidth = MacaronGUI.WideLabels;

            if(nativeSupported)
            {
                ToggleLine(propUseNative, s_lblUseNative);
                using(new EditorGUI.DisabledScope(!propUseNative.boolValue))
                {
                    EditorGUI.indentLevel++;
                    ToggleLine(propOptFloat, s_lblOptFloat);
                    using(new EditorGUI.DisabledScope(!propOptFloat.boolValue || propExFloats.boolValue))
                    {
                        EditorGUILayout.PropertyField(propMinFloat, s_lblMinFloat);
                    }
                    EditorGUI.indentLevel--;
                }

                GUILayout.Space(4f);
                ToggleLine(propAllowTdm, s_lblAllowTdm);

                using(new EditorGUI.DisabledScope(!propAllowTdm.boolValue))
                {
                    EditorGUI.indentLevel++;
                    EditorGUILayout.PropertyField(propMaxSteps, s_lblMaxSteps);
                    EditorGUILayout.PropertyField(propExBools, s_lblExBools);
                    EditorGUI.indentLevel--;
                }

                GUILayout.Space(4f);
                EditorGUILayout.PropertyField(propExInts, s_lblExInts);
                EditorGUILayout.PropertyField(propExFloats, s_lblExFloats);
                EditorGUILayout.PropertyField(propExNames, s_lblExNames, true);
                EditorGUILayout.PropertyField(propExPrefixes, s_lblExPrefixes, true);
                EditorGUILayout.PropertyField(propExSuffixes, s_lblExSuffixes, true);
            }
            else
            {
                EditorGUILayout.PropertyField(propMaxSteps, s_lblMaxSteps);
                EditorGUILayout.PropertyField(propExBools, s_lblExBools);
                EditorGUILayout.PropertyField(propExInts, s_lblExInts);
                EditorGUILayout.PropertyField(propExFloats, s_lblExFloats);
                EditorGUILayout.PropertyField(propExNames, s_lblExNames, true);
                EditorGUILayout.PropertyField(propExPrefixes, s_lblExPrefixes, true);
                EditorGUILayout.PropertyField(propExSuffixes, s_lblExSuffixes, true);
            }

            EditorGUIUtility.labelWidth = 0f;
            bool changed = EditorGUI.EndChangeCheck();
            serializedObject.ApplyModifiedProperties();

            // Compute estimate first so we only show the yellow TDM warning when time-division is actually active or SDK < 3.10.6.
            var compressor = (MacaronParamCompressor)target;
            Transform root = compressor != null ? MacaronCore.FindAvatarRoot(compressor.transform) : null;
            MacaronParamEstimate.Result r = null;
            // No estimate for a component that is switched off: the build ignores it.
            if(root != null && !EditorUtility.IsPersistent(compressor) && MacaronParamCompressorSetup.IsWorking(compressor, root))
            {
                r = MacaronParamEstimate.Cached(root.gameObject, compressor, changed && !EditorGUIUtility.editingTextField);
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
