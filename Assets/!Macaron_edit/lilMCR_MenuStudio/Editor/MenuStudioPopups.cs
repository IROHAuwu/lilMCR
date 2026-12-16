using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditorInternal;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>Searchable list (type to filter). Each entry is (shown text, value).</summary>
    internal sealed class MSSearchPopup : AdvancedDropdown
    {
        readonly string title;
        readonly List<KeyValuePair<string, string>> items;
        readonly Action<string> pick;

        MSSearchPopup(string title, List<KeyValuePair<string, string>> items, Action<string> pick) : base(new AdvancedDropdownState())
        {
            this.title = title;
            this.items = items;
            this.pick = pick;
            minimumSize = new Vector2(260, 260);   // long lilToon property descriptions stay readable in a narrow panel
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(title);
            for (int i = 0; i < items.Count; i++) root.AddChild(new AdvancedDropdownItem(items[i].Key) { id = i });
            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item.id >= 0 && item.id < items.Count && pick != null) pick(items[item.id].Value);
            InternalEditorUtility.RepaintAllViews();
        }

        /// <summary>A field-like button that opens the search list.</summary>
        public static void Field(string label, string shown, string title, List<KeyValuePair<string, string>> items, Action<string> pick)
        {
            var rect = EditorGUILayout.GetControlRect();
            rect = EditorGUI.PrefixLabel(rect, new GUIContent(label));
            if (EditorGUI.DropdownButton(rect, new GUIContent(string.IsNullOrEmpty(shown) ? MSText.T("選擇…") : shown), FocusType.Keyboard))
                new MSSearchPopup(title, items, pick).Show(rect);
        }
    }

    /// <summary>The small "?" sheet: every gesture of the wheel in a few lines.</summary>
    internal sealed class MSHelpPopup : PopupWindowContent
    {
        static readonly string[] Lines =
        {
            "從 Hierarchy 拖物件到圓盤 → 新開關",
            "拖一格到格子左右邊緣 → 插入",
            "拖一格到另一格中間停一下 → 合成資料夾",
            "拖到「返回」→ 移到上一層",
            "雙擊資料夾 → 進入",
        };

        public override Vector2 GetWindowSize() { return new Vector2(300, 22 + Lines.Length * 20); }

        public override void OnGUI(Rect rect)
        {
            GUILayout.Space(4);
            foreach (var l in Lines) GUILayout.Label(MSText.T(l));
        }
    }
}
