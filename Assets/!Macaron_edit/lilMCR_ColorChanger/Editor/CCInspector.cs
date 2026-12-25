using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    [CustomEditor(typeof(MacaronColorChanger))]
    public class CCInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            var c = (MacaronColorChanger)target;
            if(c == null) return;
            MacaronGUI.Banner("lilMCR · Color Changer", CCText.T("上傳或進入 Play 時換色，不會修改原本的檔案。"));
            using(new EditorGUILayout.HorizontalScope())
            {
                if(c.outfit.enabled) MacaronGUI.Chip(CCText.T("衣裝"), MacaronGUI.Mint, 60f);
                if(c.hair.enabled) MacaronGUI.Chip(CCText.T("頭髮"), MacaronGUI.Lemon, 60f);
                if(c.eyes.recolor) MacaronGUI.Chip(CCText.T("瞳色"), MacaronGUI.Lemon, 60f);
                GUILayout.FlexibleSpace();
            }
#if !LILMCR_NDMF
            EditorGUILayout.HelpBox(CCText.T("這個元件需要 NDMF 才會在上傳時換色（安裝 Modular Avatar 等工具時會一起裝好）。沒有 NDMF 時，請在換色視窗用「烘焙成新貼圖」。"), MessageType.Warning);
#endif
            EditorGUI.BeginChangeCheck();
            var sc = (Transform)EditorGUILayout.ObjectField(new GUIContent(CCText.T("換色對象"), CCText.T("要換色的角色或衣裝。空白 = 這個物件本身")), c.scope, typeof(Transform), true);
            if(EditorGUI.EndChangeCheck()) { Undo.RecordObject(c, "Scope"); c.scope = sc; EditorUtility.SetDirty(c); PrefabUtility.RecordPrefabInstancePropertyModifications(c); }
            Transform avatar = MacaronCore.FindAvatarRoot(c.transform);
            if(avatar != null && !c.Scope.transform.IsChildOf(avatar)) EditorGUILayout.HelpBox(CCText.T(CCText.OtherAvatar), MessageType.Warning);
            if(MacaronGUI.BigButton(CCText.T("開啟換色視窗"), 32f)) CCWindow.OpenFor(c.Scope);
        }
    }
}
