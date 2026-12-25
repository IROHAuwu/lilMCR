using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace lilMCR.MenuStudio
{
    internal sealed class MSIssue
    {
        public bool error;
        public string message;
        public UnityEngine.Object context;
    }

    /// <summary>Synced parameter budget and a check of the menu for controls that do nothing or point at nothing.</summary>
    internal sealed class MSDoctor
    {
        public const int BitBudget = 256;
        private static bool s_bwPropResolved;
        private static System.Reflection.PropertyInfo s_numericBitWidthProp;
        private static System.Reflection.PropertyInfo s_bitUsageProp;
        private static bool s_vrcParamBwResolved;
        private static System.Reflection.FieldInfo s_vrcParamBwField;
        private static System.Reflection.PropertyInfo s_vrcParamBwProp;
        public int bitsUsed;
        public readonly List<MSIssue> issues = new List<MSIssue>();
        /// <summary>Synced parameters by name: bits and the component that declares them.</summary>
        public readonly List<KeyValuePair<string, int>> parameters = new List<KeyValuePair<string, int>>();

        /// <summary>The avatar's components without those below an EditorOnly object, which the build deletes.</summary>
        static IEnumerable<T> Uploaded<T>(VRCAvatarDescriptor avatar) where T : Component
        {
            return avatar.GetComponentsInChildren<T>(true).Where(c => c != null && !MSVrcFury.IsEditorOnly(c.transform, avatar.transform));
        }

        public static MSDoctor Analyze(VRCAvatarDescriptor avatar, MSModel model, bool fullCheck = true)
        {
            var d = new MSDoctor();
            if (avatar == null) return d;
            d.CountBits(avatar);
            if (d.bitsUsed > BitBudget)
            {
                bool hasCompressor = false;
                foreach (var comp in Uploaded<Component>(avatar))
                {
                    if (comp != null && comp.GetType().Name == "MacaronParamCompressor"
                        && comp.gameObject.activeInHierarchy && (!(comp is Behaviour b) || b.enabled))
                    {
                        hasCompressor = true;
                        break;
                    }
                }
                d.issues.Insert(0, new MSIssue
                {
                    error = !hasCompressor,
                    message = hasCompressor
                        ? MSText.F("同步參數 {0} / {1} bits（已掛載 lilMCR Param Compressor，建置時將自動壓縮）。", d.bitsUsed, BitBudget)
                        : MSText.F("同步參數 {0} / {1} bits，超過上限，上傳會失敗。", d.bitsUsed, BitBudget),
                    context = avatar
                });
            }
            if (fullCheck) d.CheckItems(avatar, model);
            else if (model != null)
            {
                foreach (var w in model.warnings) d.issues.Add(new MSIssue { message = w });
            }
            d.CheckThirdPartyOverrides(avatar);
            return d;
        }

        void CheckThirdPartyOverrides(VRCAvatarDescriptor avatar)
        {
            Component ovrComp;
            string nextText;
            Texture2D nextIcon;
            if (MSVrcFury.TryGetOverrideMenuSettings(avatar, out ovrComp, out nextText, out nextIcon))
            {
                issues.Add(new MSIssue
                {
                    message = MSText.F("偵測到 VRCFury「Override Menu Settings」（分頁文字：{0}），實際上傳時「下一頁」按鈕的外觀會由 VRCFury 覆寫。", string.IsNullOrEmpty(nextText) ? "Next" : nextText),
                    context = ovrComp,
                });
            }
        }

        void CountBits(VRCAvatarDescriptor avatar)
        {
            var seen = new Dictionary<string, int>();
            var localOnlyPress = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cy in Uploaded<MacaronMenuCycle>(avatar))
            {
                if (cy != null && cy.enabled && cy.gameObject.activeInHierarchy && !string.IsNullOrEmpty(cy.parameter)
                    && cy.stateNames != null && cy.stateNames.Count >= 2)
                {
                    localOnlyPress.Add(cy.PressParameter);
                    if (!seen.ContainsKey(cy.parameter))
                        seen[cy.parameter] = 8;
                }
            }
            foreach (var sn in Uploaded<MacaronMenuSnapshot>(avatar))
            {
                if (sn != null && sn.enabled && sn.gameObject.activeInHierarchy && !string.IsNullOrEmpty(sn.pressParameter)
                    && sn.values != null && sn.values.Count > 0)
                    localOnlyPress.Add(sn.pressParameter);
            }
            try
            {
                // NDMF's parameter view: everything MA (and other NDMF tools) will declare at build.
                var list = ParameterInfo.ForUI.GetParametersForObject(avatar.gameObject);
                if (list != null)
                {
                    foreach (var p in list)
                    {
                        if (p == null || p.Namespace != ParameterNamespace.Animator) continue;
                        if (!p.WantSynced || p.IsAnimatorOnly || p.ParameterType == null) continue;
                        string name = p.EffectiveName;
                        if (string.IsNullOrEmpty(name) || localOnlyPress.Contains(name) || seen.ContainsKey(name)) continue;
                        int bits = p.ParameterType == AnimatorControllerParameterType.Bool ? 1 : 8;
                        if (p.ParameterType != AnimatorControllerParameterType.Bool)
                        {
                            // NumericBitWidth was added in newer NDMF versions; check via cached reflection.
                            if (!s_bwPropResolved)
                            {
                                s_bwPropResolved = true;
                                s_numericBitWidthProp = typeof(ProvidedParameter).GetProperty("NumericBitWidth", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                                s_bitUsageProp = s_numericBitWidthProp == null
                                    ? typeof(ProvidedParameter).GetProperty("BitUsage", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                                    : null;
                            }
                            if (s_numericBitWidthProp != null)
                            {
                                object bwObj = s_numericBitWidthProp.GetValue(p, null);
                                if (bwObj is int bw && bw > 0) bits = Mathf.Clamp(bw, 1, 8);
                            }
                            else if (s_bitUsageProp != null)
                            {
                                object buObj = s_bitUsageProp.GetValue(p, null);
                                if (buObj is int bu && bu > 0) bits = Mathf.Clamp(bu, 1, 8);
                            }
                        }
                        seen[name] = bits;
                    }
                }
            }
            catch (Exception e)
            {
                issues.Add(new MSIssue { message = MSText.T("無法讀取 NDMF 參數資訊：") + e.Message });
            }
            // The avatar's own Expression Parameters asset.
            var asset = avatar.expressionParameters;
            if (asset != null && asset.parameters != null)
            {
                foreach (var p in asset.parameters)
                {
                    if (p == null || string.IsNullOrEmpty(p.name) || !p.networkSynced || localOnlyPress.Contains(p.name) || seen.ContainsKey(p.name)) continue;
                    seen[p.name] = GetVrcParamBitWidth(p);
                }
            }
            foreach (var kv in seen) { bitsUsed += kv.Value; parameters.Add(kv); }
            parameters.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
        }

        private static int GetVrcParamBitWidth(VRCExpressionParameters.Parameter p)
        {
            if (p.valueType == VRCExpressionParameters.ValueType.Bool) return 1;
            if (!s_vrcParamBwResolved)
            {
                s_vrcParamBwResolved = true;
                var t = typeof(VRCExpressionParameters.Parameter);
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                s_vrcParamBwField = t.GetField("bitWidth", flags);
                if (s_vrcParamBwField == null)
                    s_vrcParamBwProp = t.GetProperty("bitWidth", flags) ?? t.GetProperty("BitWidth", flags);
            }
            object raw = s_vrcParamBwField != null ? s_vrcParamBwField.GetValue(p)
                : (s_vrcParamBwProp != null ? s_vrcParamBwProp.GetValue(p, null) : null);
            if (raw is byte bwByte && bwByte > 0) return Mathf.Clamp(bwByte, 1, 8);
            if (raw is int bwInt && bwInt > 0) return Mathf.Clamp(bwInt, 1, 8);
            if (raw is IConvertible conv)
            {
                int bw = conv.ToInt32(null);
                if (bw > 0) return Mathf.Clamp(bw, 1, 8);
            }
            return 8;
        }

        void CheckItems(VRCAvatarDescriptor avatar, MSModel model)
        {
            var animatorParams = new HashSet<string>();
            CollectAnimatorParameters(avatar, animatorParams);
            var liBoundItems = new HashSet<ModularAvatarMenuItem>();
            MSLilycal.CollectBoundMAItems(avatar, liBoundItems);

            // A control also works when it only changes a parameter another item reacts to ("None" of an exclusive group).
            var items = Uploaded<ModularAvatarMenuItem>(avatar).ToList();
            var reactives = new HashSet<ModularAvatarMenuItem>();
            var driven = new HashSet<ModularAvatarMenuItem>();
            foreach (var item in items)
            {
                if (item == null || item.Control == null) continue;
                bool ours = item.GetComponent<MacaronMenuRadial>() != null || item.GetComponent<MacaronMenuPuppet>() != null
                    || item.GetComponent<MacaronMenuCycle>() != null || item.GetComponent<MacaronMenuSnapshot>() != null
                    || liBoundItems.Contains(item);
                bool reactive = item.GetComponentInChildren<ReactiveComponent>(true) != null;
                if (ours) driven.Add(item);
                if (reactive) reactives.Add(item);
                if ((ours || reactive) && item.Control.parameter != null) animatorParams.Add(item.Control.parameter.name ?? "");
                if (ours && item.Control.subParameters != null)
                    foreach (var p in item.Control.subParameters) if (p != null) animatorParams.Add(p.name ?? "");
            }
            foreach (var cycle in Uploaded<MacaronMenuCycle>(avatar)) animatorParams.Add(cycle.parameter ?? "");
            animatorParams.Remove("");

            foreach (var item in items)
            {
                if (item == null || item.Control == null) continue;
                var c = item.Control;
                string name = MSEdit.PlainName(string.IsNullOrEmpty(item.label) ? item.name : item.label);
                if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu)
                {
                    if (item.MenuSource == SubmenuSource.MenuAsset && c.subMenu == null)
                        issues.Add(new MSIssue { error = true, message = MSText.F("「{0}」是子選單，但沒有指定選單。", name), context = item });
                    continue;
                }
                bool reactive = reactives.Contains(item), ours = driven.Contains(item);
                string param = c.parameter != null ? c.parameter.name : "";
                bool spacer = string.IsNullOrEmpty(param) && c.type == VRCExpressionsMenu.Control.ControlType.Button && string.IsNullOrWhiteSpace(item.name) && string.IsNullOrEmpty(item.label);
                if (spacer) continue;
                if (c.type == VRCExpressionsMenu.Control.ControlType.Toggle || c.type == VRCExpressionsMenu.Control.ControlType.Button)
                {
                    if (!reactive && !ours && (string.IsNullOrEmpty(param) || !animatorParams.Contains(param)))
                        issues.Add(new MSIssue { message = MSText.F("「{0}」沒有作用：沒有開關元件，動畫也沒有用到它的參數。", name), context = item });
                }
                else if (c.subParameters != null && !ours)
                {
                    bool any = false;
                    foreach (var p in c.subParameters) if (p != null && animatorParams.Contains(p.name)) any = true;
                    if (!any) issues.Add(new MSIssue { message = MSText.F("「{0}」的參數動畫沒有用到。", name), context = item });
                }
            }

            foreach (var toggle in Uploaded<ModularAvatarObjectToggle>(avatar))
            {
                if (toggle.Objects == null) continue;
                foreach (var o in toggle.Objects)
                    if (o.Object == null || o.Object.Get(toggle) == null)
                        issues.Add(new MSIssue { error = true, message = MSText.F("「{0}」的開關目標已不存在。", toggle.name), context = toggle });
            }
            foreach (var shape in Uploaded<ModularAvatarShapeChanger>(avatar))
            {
                if (shape.Shapes == null) continue;
                foreach (var s in shape.Shapes)
                    if (s == null || s.Object == null || s.Object.Get(shape) == null)
                        issues.Add(new MSIssue { error = true, message = MSText.F("「{0}」的形態鍵目標已不存在。", shape.name), context = shape });
            }
            foreach (var r in Uploaded<MacaronMenuRadial>(avatar)) CheckDrives(r.drives, r);
            foreach (var r in Uploaded<MacaronMenuPuppet>(avatar)) CheckDrives(r.drives, r);
            foreach (var r in Uploaded<MacaronMenuCycle>(avatar)) CheckDrives(r.drives, r);

            if (model != null)
            {
                foreach (var w in model.warnings) issues.Add(new MSIssue { message = w });
            }
        }

        void CheckDrives(List<MSDrive> drives, Component owner)
        {
            if (drives == null) return;
            foreach (var d in drives)
                if (d == null || d.target == null)
                    issues.Add(new MSIssue { error = true, message = MSText.F("「{0}」有一個驅動的目標已不存在。", owner.name), context = owner });
        }

        static void CollectAnimatorParameters(VRCAvatarDescriptor avatar, HashSet<string> names)
        {
            var controllers = new List<RuntimeAnimatorController>();
            if (avatar.baseAnimationLayers != null) foreach (var l in avatar.baseAnimationLayers) if (l.animatorController != null) controllers.Add(l.animatorController);
            if (avatar.specialAnimationLayers != null) foreach (var l in avatar.specialAnimationLayers) if (l.animatorController != null) controllers.Add(l.animatorController);
            foreach (var m in Uploaded<ModularAvatarMergeAnimator>(avatar)) if (m.animator != null) controllers.Add(m.animator);
            foreach (var rc in controllers)
            {
                var ac = rc as AnimatorController;
                if (ac == null)
                {
                    var ov = rc as AnimatorOverrideController;
                    if (ov != null) ac = ov.runtimeAnimatorController as AnimatorController;
                }
                if (ac == null) continue;
                foreach (var p in ac.parameters) names.Add(p.name);
            }
            MSFx.AddMergeMotionParameters(avatar.gameObject, names);
        }
    }
}
