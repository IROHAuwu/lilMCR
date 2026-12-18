#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using System.Collections;
using System.Reflection;
#if VRC_SDK_VRCSDK3
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
#endif

namespace liltoon_MCR
{
    /// <summary>
    /// Macaron Light Adjuster
    /// Non-destructive avatar menu (Modular Avatar) for brightness, color temperature, saturation, a fixed
    /// light direction and a lightweight on / off switch.
    ///
    /// How it works:
    ///  - The Macaron shader has hidden _MCR_Adj* properties with neutral defaults (custom_insert.hlsl, Macaron_Adjust).
    ///  - One animator layer per menu value: a single Motion Time state whose clip writes the property on every
    ///    renderer that has a Macaron material. Only these hidden properties are animated, so per-material settings
    ///    (_Color, _LightMaxLimit, ...) are never overwritten and no texture is baked.
    ///  - A child object "Macaron Light Adjuster" carries MA Merge Animator (FX), MA Parameters and MA Menu Installer /
    ///    Menu Items. Modular Avatar merges it at build time; delete the object to remove everything.
    ///  - The animator controller is saved next to the converted materials. "Add / Update" rebuilds it, so renderers
    ///    added later (outfits) are included after running it again.
    /// </summary>
    public static class MacaronLightAdjuster
    {
        public const string ObjectName = MacaronContainer.LightAdjusterName;
        public const string ControllerName = "MacaronLightAdjuster.controller";
        private const string PcssRigName = MacaronContainer.PcssLightName;
        private const string DepthLightLayerName = "Macaron Depth Light";
        private const string PcssLightLayerName = "Macaron PCSS Light";

        // Enable cameras through animation on both local and remote avatars.
        // Capture ownership is checked in the shaders, not by IsLocal.
        public static string InstallWorldShadowMenu(GameObject avatar, GameObject root, string folder)
        {
#if VRC_SDK_VRCSDK3
            if(!Available) return ML.T(" 未安裝 Modular Avatar：僅建立投影，沒有遊戲內開關。");
            const string parameter = "Macaron/WorldShadow";
            var controller = AnimatorController.CreateAnimatorControllerAtPath(folder + "/WorldShadow.controller");
            controller.AddParameter(parameter, AnimatorControllerParameterType.Bool);
            var cp = controller.parameters; cp[0].defaultBool = true; controller.parameters = cp;
            controller.AddParameter(new AnimatorControllerParameter { name = "Macaron/Active", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            var sm = controller.layers[0].stateMachine;
            AnimatorState[] states = new AnimatorState[2];
            for(int i=0;i<2;i++)
            {
                var clip = new AnimationClip { name = i == 0 ? "Off" : "On" };
                string path = AnimationUtility.CalculateTransformPath(root.transform, avatar.transform);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path + "/" + MacaronWorldShadow.CapturePath, typeof(Camera), "m_Enabled"), AnimationCurve.Constant(0,1,i));
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path + "/" + MacaronWorldShadow.ProjectionPath, typeof(MeshRenderer), "m_Enabled"), AnimationCurve.Constant(0,1,i));
                AssetDatabase.AddObjectToAsset(clip, controller);
                states[i] = sm.AddState(clip.name); states[i].motion = clip; states[i].writeDefaultValues = false;
            }
            sm.defaultState = states[0];
            for(int i=0;i<2;i++)
            {
                var tr = states[i].AddTransition(states[1-i]); tr.hasExitTime = false; tr.duration = 0;
                tr.AddCondition(i == 0 ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, parameter);
                if(i == 0) { tr.AddCondition(AnimatorConditionMode.If, 0, "Macaron/Active"); }
            }
            var inactive = states[1].AddTransition(states[0]); inactive.hasExitTime = false; inactive.duration = 0;
            inactive.AddCondition(AnimatorConditionMode.IfNot, 0, "Macaron/Active");
            var merge = GetOrAdd(root, MAType("ModularAvatarMergeAnimator"));
            SetMember(merge, "animator", controller, true);
            SetMember(merge, "layerType", VRCAvatarDescriptor.AnimLayerType.FX, true);
            SetEnum(merge, "pathMode", "Absolute", true);
            SetMember(merge, "matchAvatarWriteDefaults", true, false); Dirty(merge);
            Type config = MAType("ParameterConfig");
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(config));
            object cfg = Activator.CreateInstance(config);
            SetField(cfg, "nameOrPrefix", parameter, true); SetEnumField(cfg, "syncType", "Bool", true);
            SetField(cfg, "defaultValue", 1f, true); SetField(cfg, "hasExplicitDefaultValue", true, false);
            SetField(cfg, "saved", true, false); list.Add(cfg);
            var parameters = GetOrAdd(root, MAType("ModularAvatarParameters"));
            SetMember(parameters, "parameters", list, true); Dirty(parameters);
            Dirty(GetOrAdd(root, MAType("ModularAvatarMenuInstaller")));
            var item = GetOrAdd(root, MAType("ModularAvatarMenuItem"));
            SetSubMenu(item, ML.T("世界落影"), LoadMenuIcon("MCR_Icon_WorldShadowRoot")); Dirty(item);
            var toggle = GetOrAdd(CreateChild(root.transform, ML.T("開關")), MAType("ModularAvatarMenuItem"));
            SetMember(toggle, "Control", new VRCExpressionsMenu.Control {
                name = ML.T("開關"), icon = LoadMenuIcon("MCR_Icon_ShadowToggle"),
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = parameter }, value = 1,
                subParameters = new VRCExpressionsMenu.Control.Parameter[0], labels = new VRCExpressionsMenu.Control.Label[0]
            }, true);
            Dirty(toggle);
            string[] names = {ML.T("強度"), ML.T("柔度"), ML.T("方向（360°）"), ML.T("長短與傾角"), ML.T("固定方向")};
            string[] icons = {"MCR_Icon_ShadowStrength", "MCR_Icon_ShadowSoftness", "MCR_Icon_ShadowYaw", "MCR_Icon_ShadowPitch", "MCR_Icon_ShadowFreeze"};
            string[] props = {"_Strength", "_Softness"};
            var projection = MacaronWorldShadow.FindProjection(root.transform).GetComponent<Renderer>();
            var aim = root.transform.Find("Heading/Direction");
            var fixedRotation = root.GetComponent<VRCRotationConstraint>();
            string rootPath = AnimationUtility.CalculateTransformPath(root.transform, avatar.transform);
            float pitch = Mathf.DeltaAngle(0, aim.localEulerAngles.x);
            float yaw = Mathf.DeltaAngle(0, aim.parent.localEulerAngles.y);
            string[] keys = {"Strength", "Softness", "YawV2", "PitchV2", "Fixed"};
            for(int i=0;i<5;i++)
            {
                string key = "Macaron/WorldShadow" + keys[i];
                float max = i==0 ? 1 : 6;
                float value = i < 2 ? projection.sharedMaterial.GetFloat(props[i])/max : i == 2 ? 0.5f : i == 3 ? 0.5f : (fixedRotation.FreezeToWorld ? 1f : 0f);
                controller.AddParameter(new AnimatorControllerParameter { name=key, type=i == 4 ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Float, defaultFloat=value, defaultBool=value > 0.5f });
                controller.AddLayer(names[i]);
                var layers=controller.layers; layers[layers.Length-1].defaultWeight=1; controller.layers=layers;
                var state=layers[layers.Length-1].stateMachine.AddState("Value");
                var clip=new AnimationClip { name=names[i] };
                if(i < 2)
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(projection.transform,avatar.transform),typeof(MeshRenderer),"material."+props[i]), AnimationCurve.Linear(0,0,1,max));
                else if(i == 2)
                {
                    var turn = new AnimationCurve();
                    // Intermediate keys preserve a full revolution even if Unity converts
                    // Euler rotation bindings to quaternion interpolation during import.
                    for(int k=0;k<=8;k++) turn.AddKey(new Keyframe(k/8f, yaw-180+45*k, 360, 360));
                    SetWorldShadowEuler(clip, rootPath+"/Heading", "y", turn);
                }
                else if(i == 3)
                {
                    float first = 2*(pitch-90), second = 2*(-90-pitch);
                    var tilt = new AnimationCurve(new Keyframe(0,90,first,first),
                        new Keyframe(0.5f,pitch,first,second), new Keyframe(1,-90,second,second));
                    SetWorldShadowEuler(clip, rootPath+"/Heading/Direction", "x", tilt);
                }
                else
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rootPath,typeof(VRCRotationConstraint),"FreezeToWorld"), AnimationCurve.Linear(0,0,1,1));
                if(i == 4)
                {
                    ConfigureBoolStates(controller, layers[layers.Length-1].stateMachine, state, clip, key, value > 0.5f);
                    UnityEngine.Object.DestroyImmediate(clip);
                }
                else
                {
                    AssetDatabase.AddObjectToAsset(clip,controller);
                    state.motion=clip; state.writeDefaultValues=false; state.timeParameter=key; state.timeParameterActive=true;
                }
                object setting=Activator.CreateInstance(config);
                SetField(setting,"nameOrPrefix",key,true); SetEnumField(setting,"syncType",i == 4 ? "Bool" : "Float",true);
                SetField(setting,"defaultValue",value,true); SetField(setting,"hasExplicitDefaultValue",true,false); SetField(setting,"saved",true,false); list.Add(setting);
                var radial=GetOrAdd(CreateChild(root.transform,names[i]),MAType("ModularAvatarMenuItem"));
                SetMember(radial,"Control",new VRCExpressionsMenu.Control {
                    name=names[i], icon=LoadMenuIcon(icons[i]),
                    type=i == 4 ? VRCExpressionsMenu.Control.ControlType.Toggle : VRCExpressionsMenu.Control.ControlType.RadialPuppet,
                    parameter=new VRCExpressionsMenu.Control.Parameter {name=i == 4 ? key : ""}, value=1,
                    subParameters=i == 4 ? new VRCExpressionsMenu.Control.Parameter[0] : new[] { new VRCExpressionsMenu.Control.Parameter { name=key } },
                    labels=new VRCExpressionsMenu.Control.Label[0]
                },true); Dirty(radial);
            }
            SetMember(parameters,"parameters",list,true); Dirty(parameters);
            AddWorldShadowScaleLayer(controller, avatar, root);
            ConsolidateRootMenu(avatar);
            return ML.T(" 已加入世界落影選單開關。");
#else
            return ML.T(" 未安裝 VRChat SDK：僅建立投影，沒有遊戲內開關。");
#endif
        }

        // Avatar scaling (VRChat built-in ScaleFactor, 1 at the uploaded size). The rig scales with the avatar, but a
        // camera's size and clip planes ignore transform scale: they follow ScaleFactor here, so the capture and the
        // projection volume stay in the same units. Macaron_IsWorldCapture accepts the scaled values.
        const string ScaleParameter = "ScaleFactor";
        const float ScaleBlendMax = 1000f;
        static void AddWorldShadowScaleLayer(AnimatorController controller, GameObject avatar, GameObject root)
        {
            Transform captureTransform = root.transform.Find(MacaronWorldShadow.CapturePath);
            Camera camera = captureTransform != null ? captureTransform.GetComponent<Camera>() : null;
            if(camera == null) return;
            string path = AnimationUtility.CalculateTransformPath(captureTransform, avatar.transform);
            controller.AddParameter(new AnimatorControllerParameter { name = ScaleParameter, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            controller.AddLayer("Macaron World Shadow Scale");
            var layers = controller.layers; layers[layers.Length-1].defaultWeight = 1; controller.layers = layers;
            var tree = new BlendTree { name = "Scale", blendType = BlendTreeType.Simple1D, blendParameter = ScaleParameter, useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(tree, controller);
            // Two end clips; a 1D blend between them is exactly linear in ScaleFactor.
            foreach(float t in new[] { 0f, ScaleBlendMax })
            {
                var clip = new AnimationClip { name = t == 0f ? "Scale 0" : "Scale Max" };
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Camera), "orthographic size"), AnimationCurve.Constant(0, 1, camera.orthographicSize * t));
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Camera), "near clip plane"), AnimationCurve.Constant(0, 1, camera.nearClipPlane * t));
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Camera), "far clip plane"), AnimationCurve.Constant(0, 1, camera.farClipPlane * t));
                AssetDatabase.AddObjectToAsset(clip, controller);
                tree.AddChild(clip, t);
            }
            var state = layers[layers.Length-1].stateMachine.AddState("Scale");
            state.motion = tree; state.writeDefaultValues = false;
            layers[layers.Length-1].stateMachine.defaultState = state;
        }

        static void SetWorldShadowEuler(AnimationClip clip, string path, string axis, AnimationCurve curve)
        {
            // Explicitly bind all axes: partially animated Euler rotations can reset
            // authored axes on Animator layers. Heading and elevation have separate pivots.
            foreach(string component in new[] {"x", "y", "z"})
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "localEulerAnglesRaw."+component),
                    component == axis ? curve : AnimationCurve.Constant(0,1,0));
        }

        // Menu texts follow the lilMCR language setting (Auto = lilToon's language). They are written into the
        // avatar when it is generated, so run "Add or Update" again after changing the language.
        private static string RootLabel { get { return ML.T("lilMCR 光照"); } }
        private static string DialogTitle { get { return ML.T("lilMCR 光照調節器"); } }

        public enum Result { Added, Updated, NoModularAvatar, NoMaterials, NoControls }

        private struct Control
        {
            public string Label;      // l10n key
            public string Parameter;  // avatar parameter (0..1)
            public string Property;   // shader property
            public float Default;     // parameter default (0..1)
            public Vector2[] Keys;    // (parameter, property value)
            public bool Direction;    // in the "light direction" sub menu
            public bool Toggle;       // on / off menu toggle (parameter 0 / 1) instead of a radial puppet
            public bool OffByDefault; // item not selected in the Converter until the user turns it on
            public string Icon;       // texture filename (without .png) in lilMCR/Icons/
        }

        private static readonly Control[] Controls =
        {
            // Lightweight switch: off skips every lilMCR rendering feature (occlusion, contact shadow and any later feature).
            // The light adjustments below are cheap and stay active.
            new Control { Label = "lilMCR 總開關", Parameter = "Macaron/Active", Property = "_MCR_AdjActive", Default = 1f,
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(1f, 1f) }, Toggle = true, Icon = "MCR_Icon_MasterSwitch" },
            // Local Only from the menu (mcr_local_only.hlsl): on = lilMCR only on the wearer's own client. A synced Bool,
            // so other players' clients know it. Off in game by default, and the item itself is not added unless chosen.
            new Control { Label = "僅自己可見", Parameter = "Macaron/LocalOnly", Property = "_MCR_AdjLocalOnly", Default = 0f,
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(1f, 1f) }, Toggle = true, OffByDefault = true, Icon = "MCR_Icon_LocalOnly" },
            new Control { Label = "亮度", Parameter = "Macaron/Brightness", Property = "_MCR_AdjBrightness", Default = 0.5f,
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(0.5f, 1f), new Vector2(1f, 5f) }, Icon = "MCR_Icon_Brightness" },
            new Control { Label = "固定亮度", Parameter = "Macaron/FixedBrightness", Property = "_MCR_AdjFixedBrightness", Default = 0f,
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(1f, 1f) }, Icon = "MCR_Icon_FixedBrightness" },
            new Control { Label = "光源顏色影響", Parameter = "Macaron/LightColorInfluence", Property = "_MCR_AdjLightColorInfluence", Default = 1f,
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(1f, 1f) }, Icon = "MCR_Icon_LightColor" },
            new Control { Label = "色溫", Parameter = "Macaron/ColorTemperature", Property = "_MCR_AdjTemperature", Default = 0.5f,
                          Keys = new[] { new Vector2(0f, -1f), new Vector2(1f, 1f) }, Icon = "MCR_Icon_Temperature" },
            new Control { Label = "彩度", Parameter = "Macaron/Saturation", Property = "_MCR_AdjSaturation", Default = 0.5f,
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(0.5f, 1f), new Vector2(1f, 2f) }, Icon = "MCR_Icon_Saturation" },
            // Direction defaults match the shader (strength 0 = off, pitch 45°), so the avatar looks the same with or
            // without the menu until the user changes it.
            new Control { Label = "固定方向強度", Parameter = "Macaron/LightFix", Property = "_MCR_AdjLightStrength", Default = 0f,
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(1f, 1f) }, Direction = true, Icon = "MCR_Icon_LightFix" },
            new Control { Label = "左右", Parameter = "Macaron/LightYaw", Property = "_MCR_AdjLightYaw", Default = 0.5f,
                          Keys = new[] { new Vector2(0f, -180f), new Vector2(1f, 180f) }, Direction = true, Icon = "MCR_Icon_Yaw" },
            new Control { Label = "上下", Parameter = "Macaron/LightPitch", Property = "_MCR_AdjLightPitch", Default = 0.75f,
                          Keys = new[] { new Vector2(0f, -90f), new Vector2(1f, 90f) }, Direction = true, Icon = "MCR_Icon_Pitch" },
        };

        //------------------------------------------------------------------------------------------
        // Modular Avatar is looked up by reflection. No compile-time reference / asmdef define is needed,
        // so the tool works regardless of assembly compile order or define state. VRChat Avatars SDK types come from
        // the precompiled VRCSDK3A.dll (auto referenced, VRC_SDK_VRCSDK3 define).

        private const string MANamespace = "nadena.dev.modular_avatar.core.";
        private static readonly Dictionary<string, Type> typeCache = new Dictionary<string, Type>();
#if VRC_SDK_VRCSDK3
        private static readonly Dictionary<string, Texture2D> iconCache = new Dictionary<string, Texture2D>();

        private static Texture2D LoadMenuIcon(string name)
        {
            if(string.IsNullOrEmpty(name)) return null;
            Texture2D tex;
            if(iconCache.TryGetValue(name, out tex) && tex != null) return tex;
            tex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/!Macaron_edit/lilMCR/Icons/" + name + ".png");
            if(tex == null)
            {
                string file = name + ".png";
                foreach(string guid in AssetDatabase.FindAssets(name + " t:Texture2D"))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if(path.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase))
                    {
                        tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                        if(tex != null) break;
                    }
                }
            }
            if(tex != null) iconCache[name] = tex;
            return tex;
        }
#endif

        private static Type FindType(string fullName)
        {
            Type t;
            if(typeCache.TryGetValue(fullName, out t)) return t;   // cleared on domain reload
            t = null;
            foreach(Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { t = asm.GetType(fullName, false); } catch { t = null; }
                if(t != null) break;
            }
            typeCache[fullName] = t;
            return t;
        }

        internal static Type MAType(string name) { return FindType(MANamespace + name); }

        //------------------------------------------------------------------------------------------
        // Item selection (converter window). The three light direction controls are one item. Saved in EditorPrefs.

        private const string PrefItemPrefix = "Macaron.LightAdjuster.Item.";
        private const string DirectionKey = "Direction";

        private struct Item { public string Key; public string Label; public bool OffByDefault; }
        private static Item[] items;

        private static string ItemKey(Control c) { return c.Direction ? DirectionKey : c.Parameter; }

        private static Item[] Items
        {
            get
            {
                if(items == null)
                {
                    List<Item> list = new List<Item>();
                    foreach(Control c in Controls)
                    {
                        string key = ItemKey(c);
                        if(list.Exists(x => x.Key == key)) continue;
                        list.Add(new Item { Key = key, Label = c.Direction ? "光源方向" : c.Label, OffByDefault = c.OffByDefault });
                    }
                    items = list.ToArray();
                }
                return items;
            }
        }

        public static int ItemCount { get { return Items.Length; } }
        public static string ItemLabel(int i) { return ML.T(Items[i].Label); }
        public static bool ItemEnabled(int i) { return EditorPrefs.GetBool(PrefItemPrefix + Items[i].Key, !Items[i].OffByDefault); }
        public static void SetItemEnabled(int i, bool value) { EditorPrefs.SetBool(PrefItemPrefix + Items[i].Key, value); }

        public static bool AnyItemEnabled
        {
            get
            {
                for(int i = 0; i < ItemCount; i++) if(ItemEnabled(i)) return true;
                return false;
            }
        }

        private static Control[] SelectedControls()
        {
            List<Control> list = new List<Control>();
            foreach(Control c in Controls) if(EditorPrefs.GetBool(PrefItemPrefix + ItemKey(c), !c.OffByDefault)) list.Add(c);
            return list.ToArray();
        }

        public static bool Available
        {
            get
            {
#if VRC_SDK_VRCSDK3
                return MAType("ModularAvatarMergeAnimator") != null
                    && MAType("ModularAvatarParameters") != null
                    && MAType("ModularAvatarMenuInstaller") != null
                    && MAType("ModularAvatarMenuItem") != null
                    && MAType("ParameterConfig") != null;
#else
                return false;
#endif
            }
        }

        public static string ResultMessage(Result r)
        {
            switch(r)
            {
                case Result.Added: return ML.F("已加入光照調節器（Modular Avatar 選單：{0}）。", RootLabel);
                case Result.Updated: return ML.F("已更新光照調節器（Modular Avatar 選單：{0}）。", RootLabel);
                case Result.NoControls: return ML.T("沒有選擇任何光照項目，沒有加入光照調節器。");
                case Result.NoModularAvatar: return ML.T("專案沒有 Modular Avatar（或 VRChat Avatars SDK），沒有加入光照調節器。");
                default: return ML.T("這個角色沒有 lilMCR 材質，沒有加入光照調節器。");
            }
        }

        //------------------------------------------------------------------------------------------
        // Menu

        [MenuItem(MacaronCore.MenuRoot + "Light Adjuster 光調整/Add or Update 追加・更新 (Selected Avatar)", false, 31)]
        private static void MenuAdd()
        {
            GameObject avatar = SelectedAvatar();
            if(avatar == null) return;
            Result r = Generate(avatar);
            EditorUtility.DisplayDialog(DialogTitle, ResultMessage(r), "OK");
        }

        [MenuItem(MacaronCore.MenuRoot + "Light Adjuster 光調整/Add or Update 追加・更新 (Selected Avatar)", true)]
        [MenuItem(MacaronCore.MenuRoot + "Light Adjuster 光調整/Remove 削除 (Selected Avatar)", true)]
        private static bool MenuValidate()
        {
            return SelectedAvatar() != null;
        }

        [MenuItem(MacaronCore.MenuRoot + "Light Adjuster 光調整/Remove 削除 (Selected Avatar)", false, 32)]
        private static void MenuRemove()
        {
            GameObject avatar = SelectedAvatar();
            if(avatar == null) return;
            Transform t = FindAdjuster(avatar);
            if(t == null)
            {
                EditorUtility.DisplayDialog(DialogTitle, ML.T("這個角色沒有光照調節器。"), "OK");
                return;
            }
            if(!EditorUtility.DisplayDialog(DialogTitle, ML.F("從「{0}」移除光照調節器物件？（可用 Ctrl+Z 復原；產生的動畫檔不會刪除）", avatar.name), ML.T("移除"), ML.T("取消"))) return;
            if(!MacaronContainer.CanRestructure(t.gameObject))
            {
                EditorUtility.DisplayDialog(DialogTitle, ML.T("光照調節器屬於 Prefab 內部結構，請在 Prefab 模式（Prefab Stage）中移除。"), "OK");
                return;
            }
            Undo.DestroyObjectImmediate(t.gameObject);
            CleanupRootMenuIfEmpty(avatar);
        }

        private static GameObject SelectedAvatar()
        {
            GameObject go = Selection.activeGameObject;
            if(go == null || EditorUtility.IsPersistent(go)) return null;
            Transform root = MacaronCore.FindAvatarRoot(go.transform);
            return root != null ? root.gameObject : null;
        }

        public static Transform FindAdjuster(GameObject avatar)
        {
            return MacaronContainer.FindLightAdjuster(avatar);
        }

        //------------------------------------------------------------------------------------------
        // Generate

        /// <summary>Adds (or rebuilds) the adjuster on the avatar. Assets go to the avatar's generated folder.</summary>
        public static Result Generate(GameObject avatar)
        {
            if(avatar == null) return Result.NoMaterials;
            string folder = MacaronCore.GeneratedDir + "/" + MacaronCore.SafeFileName(avatar.name);
            return Generate(avatar, folder);
        }

        public static Result Generate(GameObject avatar, string folder)
        {
#if VRC_SDK_VRCSDK3
            if(!Available) return Result.NoModularAvatar;
            List<Renderer> renderers = TargetRenderers(avatar);
            if(renderers.Count == 0) return Result.NoMaterials;
            Control[] controls = SelectedControls();
            // Uzumore / Local Only: the controller also carries the IsLocal layer (Uzumore's own view not pushed back,
            // Local Only's effect on the wearer's client), even with no menu item.
            bool uzumore = MacaronUzumore.Uses(renderers);
            if(controls.Length == 0 && !uzumore) return Result.NoControls;

            Type tMerge = MAType("ModularAvatarMergeAnimator");
            Type tParams = MAType("ModularAvatarParameters");
            Type tInstaller = MAType("ModularAvatarMenuInstaller");
            Type tItem = MAType("ModularAvatarMenuItem");
            Type tConfig = MAType("ParameterConfig");

            MacaronCore.EnsureFolder(folder);
            Transform existing = FindAdjuster(avatar);
            // Update the controller this avatar already uses (keeps its GUID); new adjusters get their own file
            // so avatars with the same name never overwrite each other.
            AnimatorController reuse = null;
            if(existing != null)
            {
                Component oldMerge = existing.GetComponent(tMerge);
                reuse = oldMerge != null ? GetMember(oldMerge, "animator") as AnimatorController : null;
                string reusePath = reuse != null ? AssetDatabase.GetAssetPath(reuse) : "";
                if(string.IsNullOrEmpty(reusePath) || !System.IO.Path.GetFileName(reusePath).StartsWith("MacaronLightAdjuster")) reuse = null;
                // The file name alone does not prove the contents are generated: a controller with any layer or
                // parameter this tool never writes is the user's own and is kept; this avatar gets a new file.
                if(reuse != null && !IsGeneratedController(reuse)) reuse = null;
                // A duplicated avatar still points at the original's controller (including unloaded Prefabs/Scenes): give it its own file instead.
                if(reuse != null && MacaronCore.IsAssetReferencedOutsideAvatar(reusePath, avatar)) reuse = null;
            }
            string controllerPath = reuse != null ? AssetDatabase.GetAssetPath(reuse) : AssetDatabase.GenerateUniqueAssetPath(folder + "/" + ControllerName);
            AnimatorController controller = BuildController(avatar.transform, renderers, controls, controllerPath, reuse, uzumore);
            MacaronCore.MarkAssetExclusiveForAvatar(controllerPath, avatar);

            bool added = existing == null;
            GameObject go;
            if(added)
            {
                Transform container = MacaronContainer.EnsureRoot(avatar);
                go = new GameObject(MacaronContainer.LightAdjusterName);
                Undo.RegisterCreatedObjectUndo(go, "lilMCR Add Light Adjuster");
                Undo.SetTransformParent(go.transform, container, false, "lilMCR Add Light Adjuster");
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
            }
            else
            {
                go = existing.gameObject;
            }
            var menuItems = new Dictionary<string, Component>();
            if(!added) CollectAdjusterMenu(go.transform, tItem, controls, menuItems, false);

            // MA Merge Animator (FX, absolute paths: clip paths are relative to the avatar root)
            Component merge = GetOrAdd(go, tMerge);
            Undo.RecordObject(merge, "Macaron Light Adjuster");
            SetMember(merge, "animator", controller, true);
            SetMember(merge, "layerType", VRCAvatarDescriptor.AnimLayerType.FX, true);
            SetEnum(merge, "pathMode", "Absolute", true);
            SetMember(merge, "matchAvatarWriteDefaults", true, false);
            SetMember(merge, "deleteAttachedAnimator", true, false);
            Dirty(merge);

            // MA Parameters (Bool toggles / Float radials, synced, saved, explicit default)
            Component parameters = GetOrAdd(go, tParams);
            Undo.RecordObject(parameters, "Macaron Light Adjuster");
            IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(tConfig));
            foreach(Control c in controls)
            {
                object cfg = Activator.CreateInstance(tConfig);   // struct: boxed copy, fields set on the box
                SetField(cfg, "nameOrPrefix", c.Parameter, true);
                SetField(cfg, "remapTo", "", false);
                SetEnumField(cfg, "syncType", c.Toggle ? "Bool" : "Float", true);
                SetField(cfg, "defaultValue", c.Default, true);
                SetField(cfg, "hasExplicitDefaultValue", true, false);
                SetField(cfg, "saved", true, false);
                SetField(cfg, "localOnly", false, false);
                SetField(cfg, "isPrefix", false, false);
                SetField(cfg, "internalParameter", false, false);
                list.Add(cfg);
            }
            SetMember(parameters, "parameters", list, true);
            Dirty(parameters);

            // MA Menu Installer + root sub menu (children). Only the Uzumore IsLocal layer (no light item chosen): no menu.
            if(controls.Length == 0)
            {
                Component oldItem = go.GetComponent(tItem);
                if(oldItem != null) Undo.DestroyObjectImmediate(oldItem);
                Component oldInstaller = go.GetComponent(tInstaller);
                if(oldInstaller != null) Undo.DestroyObjectImmediate(oldInstaller);
                CleanupRootMenuIfEmpty(avatar);
                EditorUtility.SetDirty(go);
                AssetDatabase.SaveAssets();
                return added ? Result.Added : Result.Updated;
            }
            Dirty(GetOrAdd(go, tInstaller));
            Component root = GetOrAdd(go, tItem);
            Undo.RecordObject(root, "Macaron Light Adjuster");
            SetSubMenu(root, RootLabel, LoadMenuIcon("MCR_Icon_LightRoot"));
            Dirty(root);

            GameObject dirMenu = null;
            foreach(Control c in controls)
            {
                Transform parent = go.transform;
                if(c.Direction)
                {
                    if(dirMenu == null)
                    {
                        Component dm = AdjusterItem(menuItems, "", go.transform, ML.T("光源方向"), tItem);
                        dirMenu = dm.gameObject;
                        SetSubMenu(dm, ML.T("光源方向"), LoadMenuIcon("MCR_Icon_DirectionSub"));
                        Dirty(dm);
                    }
                    parent = dirMenu.transform;
                }
                Component mi = AdjusterItem(menuItems, c.Parameter, parent, ML.T(c.Label), tItem);
                Texture2D icon = LoadMenuIcon(c.Icon);
                VRCExpressionsMenu.Control control = c.Toggle
                    ? new VRCExpressionsMenu.Control
                    {
                        name = ML.T(c.Label),
                        icon = icon,
                        type = VRCExpressionsMenu.Control.ControlType.Toggle,
                        parameter = new VRCExpressionsMenu.Control.Parameter { name = c.Parameter },
                        subParameters = new VRCExpressionsMenu.Control.Parameter[0],
                        labels = new VRCExpressionsMenu.Control.Label[0],
                        value = 1f,
                    }
                    : new VRCExpressionsMenu.Control
                    {
                        name = ML.T(c.Label),
                        icon = icon,
                        type = VRCExpressionsMenu.Control.ControlType.RadialPuppet,
                        parameter = new VRCExpressionsMenu.Control.Parameter { name = "" },
                        subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = c.Parameter } },
                        labels = new VRCExpressionsMenu.Control.Label[0],
                        value = 1f,
                    };
                SetMember(mi, "Control", control, true);
                SetMember(mi, "label", ML.T(c.Label), false);
                SetMember(mi, "isSynced", true, false);
                SetMember(mi, "isSaved", true, false);
                Dirty(mi);
            }

            ConsolidateRootMenu(avatar);
            EditorUtility.SetDirty(go);
            AssetDatabase.SaveAssets();
            return added ? Result.Added : Result.Updated;
#else
            return Result.NoModularAvatar;
#endif
        }

        //------------------------------------------------------------------------------------------
        // Unified Root Menu & Master Switch (Skin Press shares the single lilMCR Master Switch)

        private const string ActiveOnlyControllerName = "MacaronActiveOnly.controller";
        private const string ActiveParam = "Macaron/Active";
        private const string ActiveOnlyLayerName = "Macaron Master Active";

        private static bool IsActiveOnlyController(AnimatorController controller)
        {
            if(controller == null || controller.layers == null || controller.layers.Length != 1) return false;
            return controller.layers[0].name == ActiveOnlyLayerName;
        }

        private static void StripMasterFallbackMerge(Transform masterTf, Type tMerge)
        {
            if(masterTf == null || tMerge == null) return;
            Component m = masterTf.GetComponent(tMerge);
            if(m == null) return;
            AnimatorController ctrl = GetMember(m, "animator") as AnimatorController;
            if(ctrl == null || IsActiveOnlyController(ctrl))
            {
                Undo.DestroyObjectImmediate(m);
            }
        }

        private static void StripLegacyIndentMenuComponents(GameObject indentObj)
        {
            if(!Available || indentObj == null) return;
            string[] typeNames = { "ModularAvatarMergeAnimator", "ModularAvatarParameters", "ModularAvatarMenuItem", "ModularAvatarMenuInstaller" };
            foreach(string tn in typeNames)
            {
                Type t = MAType(tn);
                if(t == null) continue;
                Component c = indentObj.GetComponent(t);
                if(c != null) Undo.DestroyObjectImmediate(c);
            }
        }

        public static void ConsolidateRootMenu(GameObject avatar)
        {
#if VRC_SDK_VRCSDK3
            if(!Available || avatar == null) return;
            Transform rootT = MacaronContainer.FindRoot(avatar);
            if(rootT == null) return;

            Type tInstaller = MAType("ModularAvatarMenuInstaller");
            Type tItem = MAType("ModularAvatarMenuItem");
            Type tParams = MAType("ModularAvatarParameters");
            Type tConfig = MAType("ParameterConfig");
            Type tMerge = MAType("ModularAvatarMergeAnimator");
            if(tInstaller == null || tItem == null) return;

            // With a Light Adjuster the Skin Press ActiveOnly fallback is never kept: either the adjuster drives
            // Macaron/Active itself, or the user left the master switch out and lilMCR stays on (intended).
            if(FindAdjuster(avatar) != null)
            {
                StripMasterFallbackMerge(rootT.Find(MacaronContainer.MasterSwitchName), tMerge);
            }
            bool masterDriven = IsMasterSwitchDriven(avatar);
            if(!masterDriven) RemoveRootMasterSwitch(rootT, tItem, tParams);

            var eligibleChildren = new List<Transform>();
            Transform[] candidates =
            {
                FindAdjuster(avatar),
                MacaronContainer.FindWorldShadow(avatar),
                MacaronContainer.FindBodyStudio(avatar),
            };
            foreach(Transform child in candidates)
            {
                if(child == null || child.parent != rootT) continue;
                if(child.GetComponent(tItem) == null) continue;
                Component childInst = child.GetComponent(tInstaller);
                if(childInst == null || IsDefaultMenuInstaller(childInst))
                {
                    eligibleChildren.Add(child);
                }
            }
            if(eligibleChildren.Count == 0) return;

            GameObject rootGo = rootT.gameObject;
            Component rootInstaller = GetOrAdd(rootGo, tInstaller);
            Dirty(rootInstaller);
            Component rootItem = GetOrAdd(rootGo, tItem);
            Undo.RecordObject(rootItem, "lilMCR Unified Root Menu");
            SetSubMenu(rootItem, "lilMCR", LoadMenuIcon("MCR_Icon_LightRoot"));
            Dirty(rootItem);

            if(masterDriven) EnsureRootMasterSwitch(rootT, tItem, tParams, tConfig);

            foreach(Transform child in eligibleChildren)
            {
                Component childInst = child.GetComponent(tInstaller);
                if(childInst != null && IsDefaultMenuInstaller(childInst))
                {
                    Undo.DestroyObjectImmediate(childInst);
                }
                if(child.name == MacaronContainer.LightAdjusterName)
                {
                    StripDuplicateActiveItemFromAdjuster(child, tItem);
                }
            }
            EditorUtility.SetDirty(rootGo);
#endif
        }

        public static void CleanupRootMenuIfEmpty(GameObject avatar)
        {
#if VRC_SDK_VRCSDK3
            if(avatar == null) return;
            Transform rootT = MacaronContainer.FindRoot(avatar);
            if(rootT == null) return;

            Type tInstaller = Available ? MAType("ModularAvatarMenuInstaller") : null;
            Type tItem = Available ? MAType("ModularAvatarMenuItem") : null;
            Type tMerge = Available ? MAType("ModularAvatarMergeAnimator") : null;

            bool hasAdjuster = FindAdjuster(avatar) != null;
            Transform indentTf = MacaronContainer.FindIndent(avatar);
            bool hasIndentHolder = indentTf != null && indentTf.gameObject != null;

            Transform master = rootT.Find(MacaronContainer.MasterSwitchName);
            if(hasAdjuster || !hasIndentHolder)
            {
                StripMasterFallbackMerge(master, tMerge);
            }
            if(master != null && Available && !IsMasterSwitchDriven(avatar))
            {
                RemoveRootMasterSwitch(rootT, tItem, MAType("ModularAvatarParameters"));
                master = rootT.Find(MacaronContainer.MasterSwitchName);
            }

            bool hasAnyMenuChild = false;
            for(int i = 0; i < rootT.childCount; i++)
            {
                Transform c = rootT.GetChild(i);
                if(c == null || c.name == MacaronContainer.MasterSwitchName) continue;
                if(tItem != null && c.GetComponent(tItem) != null)
                {
                    hasAnyMenuChild = true;
                    break;
                }
            }
            bool keepMasterForIndent = master != null && tMerge != null && master.GetComponent(tMerge) != null && hasIndentHolder;

            if(!hasAnyMenuChild && !keepMasterForIndent && MacaronContainer.CanRestructure(rootT.gameObject))
            {
                if(master != null && MacaronContainer.CanRestructure(master.gameObject))
                {
                    Undo.DestroyObjectImmediate(master.gameObject);
                }
                if(tInstaller != null)
                {
                    Component inst = rootT.GetComponent(tInstaller);
                    if(inst != null && IsDefaultMenuInstaller(inst)) Undo.DestroyObjectImmediate(inst);
                }
                if(tItem != null)
                {
                    Component item = rootT.GetComponent(tItem);
                    if(item != null) Undo.DestroyObjectImmediate(item);
                }
            }
#endif
            MacaronContainer.CleanupEmptyRoot(avatar);
        }

        public static string InstallIndentMenu(GameObject avatar, GameObject indentObj, string folder)
        {
#if VRC_SDK_VRCSDK3
            if(avatar == null || indentObj == null) return "";
            StripLegacyIndentMenuComponents(indentObj);
            if(!Available) return ML.T(" 未安裝 Modular Avatar：僅建立元件，沒有遊戲內開關。");
            if(string.IsNullOrEmpty(folder)) folder = MacaronCore.GeneratedDir + "/" + MacaronCore.SafeFileName(avatar.name);

            Transform rootT = MacaronContainer.EnsureRoot(avatar);
            if(FindAdjuster(avatar) != null)
            {
                // The Light Adjuster owns the master switch. Built without it, no switch is added for Skin Press.
                ConsolidateRootMenu(avatar);
                EditorUtility.SetDirty(indentObj);
                return AdjusterDrivesActive(avatar)
                    ? ML.T(" 已併入 lilMCR 總開關（不額外新增獨立開關）。")
                    : ML.T(" 光照調節器未包含總開關：Skin Press 維持常開。");
            }

            Type tMerge = MAType("ModularAvatarMergeAnimator");
            Type tParams = MAType("ModularAvatarParameters");
            Type tItem = MAType("ModularAvatarMenuItem");
            Type tInstaller = MAType("ModularAvatarMenuInstaller");
            Type tConfig = MAType("ParameterConfig");
            if(tMerge == null || tParams == null || tItem == null || tInstaller == null || tConfig == null)
                return ML.T(" 未安裝 Modular Avatar：僅建立元件，沒有遊戲內開關。");

            GameObject rootGo = rootT.gameObject;
            Dirty(GetOrAdd(rootGo, tInstaller));
            Component rootItem = GetOrAdd(rootGo, tItem);
            Undo.RecordObject(rootItem, "lilMCR Unified Root Menu");
            SetSubMenu(rootItem, "lilMCR", LoadMenuIcon("MCR_Icon_LightRoot"));
            Dirty(rootItem);

            EnsureRootMasterSwitch(rootT, tItem, tParams, tConfig);
            GameObject masterGo = rootT.Find(MacaronContainer.MasterSwitchName).gameObject;

            MacaronCore.EnsureFolder(folder);
            Component oldMerge = masterGo.GetComponent(tMerge);
            AnimatorController reuse = oldMerge != null ? GetMember(oldMerge, "animator") as AnimatorController : null;
            string reusePath = reuse != null ? AssetDatabase.GetAssetPath(reuse) : "";
            if(string.IsNullOrEmpty(reusePath) || !System.IO.Path.GetFileName(reusePath).StartsWith("MacaronActiveOnly", StringComparison.Ordinal)) reuse = null;
            if(reuse != null && !IsActiveOnlyController(reuse)) reuse = null;
            if(reuse != null && MacaronCore.IsAssetReferencedOutsideAvatar(reusePath, avatar)) reuse = null;

            string controllerPath = reuse != null ? reusePath : AssetDatabase.GenerateUniqueAssetPath(folder + "/" + ActiveOnlyControllerName);
            AnimatorController controller = BuildMasterActiveController(avatar.transform, TargetRenderers(avatar), controllerPath, reuse);
            MacaronCore.MarkAssetExclusiveForAvatar(controllerPath, avatar);

            Component merge = GetOrAdd(masterGo, tMerge);
            Undo.RecordObject(merge, "lilMCR Master Switch");
            SetMember(merge, "animator", controller, true);
            SetMember(merge, "layerType", VRCAvatarDescriptor.AnimLayerType.FX, true);
            SetEnum(merge, "pathMode", "Absolute", true);
            SetMember(merge, "matchAvatarWriteDefaults", true, false);
            SetMember(merge, "deleteAttachedAnimator", true, false);
            Dirty(merge);

            EditorUtility.SetDirty(masterGo);
            EditorUtility.SetDirty(indentObj);
            AssetDatabase.SaveAssets();
            return ML.T(" 已併入 lilMCR 總開關（不額外新增獨立開關）。");
#else
            return ML.T(" 未安裝 VRChat SDK：僅建立元件，沒有遊戲內開關。");
#endif
        }

        public static void RemoveIndentMenu(GameObject avatar, GameObject indentObj)
        {
#if VRC_SDK_VRCSDK3
            StripLegacyIndentMenuComponents(indentObj);
            if(avatar != null && FindAdjuster(avatar) == null)
            {
                Transform rootT = MacaronContainer.FindRoot(avatar);
                if(rootT != null)
                {
                    StripMasterFallbackMerge(rootT.Find(MacaronContainer.MasterSwitchName), MAType("ModularAvatarMergeAnimator"));
                }
            }
            CleanupRootMenuIfEmpty(avatar);
#endif
        }

#if VRC_SDK_VRCSDK3
        private static bool IsDefaultMenuInstaller(Component installer)
        {
            if(installer == null) return false;
            object enabledObj = GetMember(installer, "enabled");
            if(enabledObj is bool en && !en) return false;
            if(GetMember(installer, "menuToAppend") != null) return false;
            if(GetMember(installer, "installTargetMenu") != null) return false;
            return true;
        }

        private static object MakeBoolParamConfig(Type tConfig, string name, float defaultVal)
        {
            object cfg = Activator.CreateInstance(tConfig);
            SetField(cfg, "nameOrPrefix", name, true);
            SetField(cfg, "remapTo", "", false);
            SetEnumField(cfg, "syncType", "Bool", true);
            SetField(cfg, "defaultValue", defaultVal, true);
            SetField(cfg, "hasExplicitDefaultValue", true, false);
            SetField(cfg, "saved", true, false);
            SetField(cfg, "localOnly", false, false);
            SetField(cfg, "isPrefix", false, false);
            SetField(cfg, "internalParameter", false, false);
            return cfg;
        }

        private static void SetToggleMenuItem(Component mi, string label, string paramName, Texture2D icon)
        {
            SetMember(mi, "Control", new VRCExpressionsMenu.Control
            {
                name = label,
                icon = icon,
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = paramName },
                subParameters = new VRCExpressionsMenu.Control.Parameter[0],
                labels = new VRCExpressionsMenu.Control.Label[0],
                value = 1f,
            }, true);
            SetMember(mi, "label", label, false);
            SetMember(mi, "isSynced", true, false);
            SetMember(mi, "isSaved", true, false);
        }

        private static void EnsureRootMasterSwitch(Transform rootT, Type tItem, Type tParams, Type tConfig)
        {
            Transform existing = rootT.Find(MacaronContainer.MasterSwitchName);
            GameObject msGo;
            if(existing == null)
            {
                msGo = new GameObject(MacaronContainer.MasterSwitchName);
                Undo.RegisterCreatedObjectUndo(msGo, "lilMCR Master Switch");
                Undo.SetTransformParent(msGo.transform, rootT, false, "lilMCR Master Switch");
            }
            else
            {
                msGo = existing.gameObject;
            }
            msGo.transform.SetSiblingIndex(0);

            Component mi = GetOrAdd(msGo, tItem);
            Undo.RecordObject(mi, "lilMCR Master Switch");
            SetToggleMenuItem(mi, ML.T("lilMCR 總開關"), ActiveParam, LoadMenuIcon("MCR_Icon_MasterSwitch"));
            Dirty(mi);

            if(tParams != null && tConfig != null)
            {
                Component parameters = GetOrAdd(msGo, tParams);
                Undo.RecordObject(parameters, "lilMCR Master Switch");
                IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(tConfig));
                list.Add(MakeBoolParamConfig(tConfig, ActiveParam, 1f));
                SetMember(parameters, "parameters", list, true);
                Dirty(parameters);
            }
            EditorUtility.SetDirty(msGo);
        }

        // lilMCR_MasterSwitch is kept only while something really drives Macaron/Active. Decided from the generated
        // controllers, never from the Light Adjuster item selection (EditorPrefs are per machine): the Light Adjuster's
        // controller has the parameter, or Skin Press's ActiveOnly fallback is merged on the switch.
        internal static bool AdjusterDrivesActive(GameObject avatar)
        {
            Transform adj = FindAdjuster(avatar);
            Type tMerge = MAType("ModularAvatarMergeAnimator");
            if(adj == null || tMerge == null) return false;
            Component merge = adj.GetComponent(tMerge);
            AnimatorController ctrl = merge != null ? GetMember(merge, "animator") as AnimatorController : null;
            if(ctrl == null) return false;
            foreach(AnimatorControllerParameter p in ctrl.parameters)
                if(p != null && p.name == ActiveParam) return true;
            return false;
        }

        private static bool HasActiveOnlyFallback(Transform masterTf)
        {
            Type tMerge = MAType("ModularAvatarMergeAnimator");
            if(masterTf == null || tMerge == null) return false;
            Component merge = masterTf.GetComponent(tMerge);
            return merge != null && IsActiveOnlyController(GetMember(merge, "animator") as AnimatorController);
        }

        internal static bool IsMasterSwitchDriven(GameObject avatar)
        {
            if(avatar == null) return false;
            if(AdjusterDrivesActive(avatar)) return true;
            Transform rootT = MacaronContainer.FindRoot(avatar);
            return rootT != null && HasActiveOnlyFallback(rootT.Find(MacaronContainer.MasterSwitchName));
        }

        private static void RemoveRootMasterSwitch(Transform rootT, Type tItem, Type tParams)
        {
            Transform master = rootT != null ? rootT.Find(MacaronContainer.MasterSwitchName) : null;
            if(master == null) return;
            if(MacaronContainer.CanRestructure(master.gameObject))
            {
                Undo.DestroyObjectImmediate(master.gameObject);
                return;
            }
            // Inside a Prefab: the object stays, but it no longer shows a toggle that drives nothing.
            Component mi = tItem != null ? master.GetComponent(tItem) : null;
            if(mi != null) Undo.DestroyObjectImmediate(mi);
            Component ps = tParams != null ? master.GetComponent(tParams) : null;
            if(ps != null) Undo.DestroyObjectImmediate(ps);
        }

        private static void StripDuplicateActiveItemFromAdjuster(Transform adj, Type tItem)
        {
            for(int i = adj.childCount - 1; i >= 0; i--)
            {
                Transform c = adj.GetChild(i);
                if(c == null) continue;
                Component item = c.GetComponent(tItem);
                if(item == null) continue;
                VRCExpressionsMenu.Control ctrl = GetMember(item, "Control") as VRCExpressionsMenu.Control;
                if(ctrl != null && ctrl.parameter != null && ctrl.parameter.name == ActiveParam)
                {
                    Undo.DestroyObjectImmediate(c.gameObject);
                }
            }
            // If adjuster had ONLY the master switch item, remove its now-empty submenu item (keep MergeAnimator FX layer).
            bool hasRemainingMenu = false;
            for(int i = 0; i < adj.childCount; i++)
            {
                Transform c = adj.GetChild(i);
                if(c != null && c.GetComponent(tItem) != null) { hasRemainingMenu = true; break; }
            }
            if(!hasRemainingMenu)
            {
                Component adjItem = adj.GetComponent(tItem);
                if(adjItem != null) Undo.DestroyObjectImmediate(adjItem);
            }
        }

        private static AnimatorController BuildMasterActiveController(Transform avatarRoot, List<Renderer> renderers, string path, AnimatorController reuse)
        {
            AnimatorController controller = reuse;
            if(controller != null)
            {
                Undo.ClearUndo(controller);
                controller.layers = new AnimatorControllerLayer[0];
                controller.parameters = new AnimatorControllerParameter[0];
                foreach(UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                    if(o != null && o != controller) RemoveSubAsset(o, controller);
            }
            else
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            }

            controller.parameters = new[]
            {
                new AnimatorControllerParameter { name = ActiveParam, type = AnimatorControllerParameterType.Bool, defaultBool = true },
            };

            if(controller.layers.Length == 0) controller.AddLayer(ActiveOnlyLayerName);
            else
            {
                AnimatorControllerLayer[] ls0 = controller.layers;
                ls0[0].name = ActiveOnlyLayerName;
                controller.layers = ls0;
            }
            AnimatorControllerLayer[] ls = controller.layers;
            ls[0].defaultWeight = 1f;
            AnimatorStateMachine sm = ls[0].stateMachine;

            AnimatorState[] states = new AnimatorState[2];
            for(int i = 0; i < 2; i++)
            {
                AnimationClip clip = new AnimationClip { name = ActiveOnlyLayerName + (i == 0 ? " Off" : " On") };
                AnimationCurve curve = AnimationCurve.Constant(0f, 1f / 60f, i);
                if(renderers != null)
                {
                    foreach(Renderer r in renderers)
                    {
                        if(r == null) continue;
                        string rPath = AnimationUtility.CalculateTransformPath(r.transform, avatarRoot);
                        clip.SetCurve(rPath, r.GetType(), "material._MCR_AdjActive", curve);
                    }
                }
                AssetDatabase.AddObjectToAsset(clip, controller);
                states[i] = sm.AddState(i == 0 ? "Off" : "On");
                states[i].motion = clip;
                states[i].writeDefaultValues = false;
            }

            AnimatorState off = states[0];
            AnimatorState on = states[1];
            sm.defaultState = on;

            AnimatorStateTransition toOn = off.AddTransition(on);
            toOn.hasExitTime = false; toOn.duration = 0f;
            toOn.AddCondition(AnimatorConditionMode.If, 0f, ActiveParam);

            AnimatorStateTransition toOffActive = on.AddTransition(off);
            toOffActive.hasExitTime = false; toOffActive.duration = 0f;
            toOffActive.AddCondition(AnimatorConditionMode.IfNot, 0f, ActiveParam);

            controller.layers = ls;
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }
#endif

#if VRC_SDK_VRCSDK3
        // A user may add objects or MA controls under either menu. Recognize our own rows by
        // control shape, parameter and icon, not a translated GameObject name alone.
        private static void CollectAdjusterMenu(Transform parent, Type itemType, Control[] wanted,
            Dictionary<string, Component> rows, bool direction)
        {
            for(int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                Component item = child.GetComponent(itemType);
                if(item == null) continue;
                var menu = GetMember(item, "Control") as VRCExpressionsMenu.Control;
                if(menu == null || menu.name != child.name) continue;
                string key;
                bool keep;
                if(!direction && menu.type == VRCExpressionsMenu.Control.ControlType.SubMenu)
                {
                    if(menu.icon != LoadMenuIcon("MCR_Icon_DirectionSub") ||
                       (menu.icon == null && child.name != ML.T("光源方向")) || rows.ContainsKey("")) continue;
                    CollectAdjusterMenu(child, itemType, wanted, rows, true);
                    key = "";
                    keep = Array.Exists(wanted, c => c.Direction);
                }
                else
                {
                    bool toggle = menu.type == VRCExpressionsMenu.Control.ControlType.Toggle;
                    if(!toggle && (menu.type != VRCExpressionsMenu.Control.ControlType.RadialPuppet ||
                        menu.subParameters == null || menu.subParameters.Length != 1)) continue;
                    key = toggle ? menu.parameter?.name : menu.subParameters[0]?.name;
                    int index = Array.FindIndex(Controls, c => c.Parameter == key && c.Direction == direction && c.Toggle == toggle);
                    if(index < 0 || menu.icon != LoadMenuIcon(Controls[index].Icon) ||
                       (menu.icon == null && child.name != ML.T(Controls[index].Label)) || rows.ContainsKey(key)) continue;
                    keep = Array.Exists(wanted, c => c.Parameter == key);
                }
                if(keep) rows.Add(key, item);
                else if(child.childCount == 0 && child.GetComponents<Component>().Length == 2 &&
                        MacaronContainer.CanRestructure(child.gameObject))
                    Undo.DestroyObjectImmediate(child.gameObject);
            }
        }

        private static Component AdjusterItem(Dictionary<string, Component> rows, string key,
            Transform parent, string label, Type itemType)
        {
            Component item;
            if(!rows.TryGetValue(key, out item)) return CreateChild(parent, label).AddComponent(itemType);
            Undo.RecordObject(item, "Macaron Light Adjuster");
            if(item.name != label)
            {
                Undo.RecordObject(item.gameObject, "Macaron Light Adjuster");
                item.gameObject.name = label;
            }
            return item;
        }

        internal static Component GetOrAdd(GameObject go, Type t)
        {
            Component c = go.GetComponent(t);
            return c != null ? c : Undo.AddComponent(go, t);
        }

        private static GameObject CreateChild(Transform parent, string name)
        {
            GameObject go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Macaron Light Adjuster");
            go.transform.SetParent(parent, false);
            return go;
        }

        internal static void Dirty(Component c)
        {
            if(c == null) return;
            EditorUtility.SetDirty(c);
            if(PrefabUtility.IsPartOfPrefabInstance(c)) PrefabUtility.RecordPrefabInstancePropertyModifications(c);
        }

        private static void SetSubMenu(Component mi, string label, Texture2D icon = null)
        {
            SetMember(mi, "Control", new VRCExpressionsMenu.Control
            {
                name = label,
                icon = icon,
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = "" },
                subParameters = new VRCExpressionsMenu.Control.Parameter[0],
                labels = new VRCExpressionsMenu.Control.Label[0],
            }, true);
            SetEnum(mi, "MenuSource", "Children", true);
            SetMember(mi, "label", label, false);
        }
#endif

        private const BindingFlags MemberFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Sets a field or property; logs a warning when a required member is missing (MA API changed).</summary>
        internal static object GetMember(object target, string name)
        {
            Type t = target.GetType();
            FieldInfo f = t.GetField(name, MemberFlags);
            if(f != null) return f.GetValue(target);
            PropertyInfo p = t.GetProperty(name, MemberFlags);
            return p != null && p.CanRead ? p.GetValue(target, null) : null;
        }

        internal static bool SetMember(object target, string name, object value, bool required)
        {
            Type t = target.GetType();
            FieldInfo f = t.GetField(name, MemberFlags);
            if(f != null) { f.SetValue(target, value); return true; }
            PropertyInfo p = t.GetProperty(name, MemberFlags);
            if(p != null && p.CanWrite) { p.SetValue(target, value, null); return true; }
            if(required) Debug.LogWarning("[lilMCR Light Adjuster] Modular Avatar member not found: " + t.FullName + "." + name);
            return false;
        }

        internal static bool SetEnum(object target, string name, string valueName, bool required)
        {
            Type t = target.GetType();
            FieldInfo f = t.GetField(name, MemberFlags);
            PropertyInfo p = f == null ? t.GetProperty(name, MemberFlags) : null;
            Type et = f != null ? f.FieldType : (p != null ? p.PropertyType : null);
            if(et == null || !et.IsEnum)
            {
                if(required) Debug.LogWarning("[lilMCR Light Adjuster] Modular Avatar enum member not found: " + t.FullName + "." + name);
                return false;
            }
            object v;
            try { v = Enum.Parse(et, valueName); }
            catch { if(required) Debug.LogWarning("[lilMCR Light Adjuster] Enum value not found: " + et.FullName + "." + valueName); return false; }
            return SetMember(target, name, v, required);
        }

        // Fields of a boxed struct (ParameterConfig).
        private static bool SetField(object boxed, string name, object value, bool required)
        {
            FieldInfo f = boxed.GetType().GetField(name, MemberFlags);
            if(f == null)
            {
                if(required) Debug.LogWarning("[lilMCR Light Adjuster] Modular Avatar field not found: " + boxed.GetType().FullName + "." + name);
                return false;
            }
            f.SetValue(boxed, value);
            return true;
        }

        private static bool SetEnumField(object boxed, string name, string valueName, bool required)
        {
            FieldInfo f = boxed.GetType().GetField(name, MemberFlags);
            if(f == null || !f.FieldType.IsEnum)
            {
                if(required) Debug.LogWarning("[lilMCR Light Adjuster] Modular Avatar field not found: " + boxed.GetType().FullName + "." + name);
                return false;
            }
            f.SetValue(boxed, Enum.Parse(f.FieldType, valueName));
            return true;
        }

        /// <summary>Renderers below the avatar that use at least one Macaron material.</summary>
        public static List<Renderer> TargetRenderers(GameObject avatar)
        {
            List<Renderer> list = new List<Renderer>();
            foreach(Renderer r in MacaronCore.AvatarRenderers(avatar))
            {
                foreach(Material m in r.sharedMaterials)
                {
                    if(MacaronCore.IsMacaronMaterial(m)) { list.Add(r); break; }
                }
            }
            return list;
        }

        // Bool parameters use endpoint states, never a float motion-time binding.
        private static void ConfigureBoolStates(AnimatorController controller, AnimatorStateMachine sm,
            AnimatorState off, AnimationClip source, string parameter, bool defaultOn)
        {
            var on = sm.AddState(off.name + " On");
            var states = new[] { off, on };
            for(int i = 0; i < 2; i++)
            {
                var clip = new AnimationClip { name = source.name + (i == 0 ? " Off" : " On") };
                foreach(var binding in AnimationUtility.GetCurveBindings(source))
                {
                    float value = AnimationUtility.GetEditorCurve(source, binding).Evaluate(i);
                    AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Constant(0, 1f / 60f, value));
                }
                AssetDatabase.AddObjectToAsset(clip, controller);
                states[i].motion = clip;
                states[i].timeParameterActive = false;
                states[i].timeParameter = "";
                states[i].writeDefaultValues = false;
            }
            var enable = off.AddTransition(on);
            enable.hasExitTime = false; enable.duration = 0;
            enable.AddCondition(AnimatorConditionMode.If, 0, parameter);
            var disable = on.AddTransition(off);
            disable.hasExitTime = false; disable.duration = 0;
            disable.AddCondition(AnimatorConditionMode.IfNot, 0, parameter);
            sm.defaultState = defaultOn ? on : off;
        }
        // The Depth Light (MacaronDepthSource) makes Unity render the camera depth texture: every opaque object of the scene
        // is drawn once more for it, on every client that sees this avatar. This layer disables the Light component
        // while no lilMCR feature of this avatar can use the depth texture on that client:
        //   - the menu's main switch (Macaron/Active) is off: occlusion, contact shadow and World Shadow are all off;
        //   - Local Only on another player's client (IsLocal false): nothing of lilMCR is drawn there. Local Only is
        //     either the menu item (Macaron/LocalOnly) or the material switch on every Macaron material of the avatar
        //     (checked when this is generated: run "Add / Update" again after changing the material switch).
        // No layer when none of these can happen. A client whose animator does not run keeps the light on, as before.
        private static List<Light> FindRigLights(Transform avatarRoot, string rigName)
        {
            var lights = new List<Light>();
            var seen = new HashSet<Light>();
            if(avatarRoot == null || string.IsNullOrEmpty(rigName)) return lights;
            Transform holder = (rigName == PcssRigName || rigName == MacaronContainer.LegacyPcssLightName)
                ? MacaronContainer.FindPcssRig(avatarRoot.gameObject)
                : MacaronContainer.FindDepthSource(avatarRoot.gameObject);
            if(holder == null) return lights;
            foreach(Light l in holder.GetComponentsInChildren<Light>(true))
            {
                if(l != null && seen.Add(l)) lights.Add(l);
            }
            return lights;
        }

        // Depth Light & PCSS Light: disabled while nothing on this client can use them (main switch off, or Local Only on remote clients).
        private static void AddDepthLightLayer(AnimatorController controller, Transform avatarRoot, List<Renderer> renderers, Control[] controls)
        {
            bool hasActive = false;
            bool hasLocalOnly = false;
            foreach(Control c in controls)
            {
                if(c.Parameter == "Macaron/Active") hasActive = true;
                if(c.Parameter == "Macaron/LocalOnly") hasLocalOnly = true;
            }
            AddDepthLightLayer(controller, avatarRoot, renderers, hasActive, hasLocalOnly);
        }

        private static void AddDepthLightLayer(AnimatorController controller, Transform avatarRoot, List<Renderer> renderers, bool hasActive, bool hasLocalOnly)
        {
            List<Light> depthLights = FindRigLights(avatarRoot, MacaronCore.DepthSourceName);
            List<Light> pcssLights = FindRigLights(avatarRoot, PcssRigName);
            if(depthLights.Count == 0 && pcssLights.Count == 0) return;

            bool anyMacaron = false;
            bool allMacaronLocalOnly = true;
            bool anyPcss = false;
            bool allPcssLocalOnly = true;

            var uniqueMaterials = new HashSet<Material>();
            if(renderers != null)
            {
                foreach(Renderer r in renderers)
                {
                    if(r == null || r.sharedMaterials == null) continue;
                    foreach(Material m in r.sharedMaterials)
                    {
                        if(m != null) uniqueMaterials.Add(m);
                    }
                }
            }
            if(avatarRoot != null)
            {
                foreach(Material m in MacaronCore.CollectAvatarMaterials(avatarRoot.gameObject))
                {
                    if(m != null) uniqueMaterials.Add(m);
                }
            }

            foreach(Material m in uniqueMaterials)
            {
                if(!MacaronCore.IsMacaronMaterial(m)) continue;
                bool localOnly = m.HasProperty("_MCR_LocalOnly") && m.GetFloat("_MCR_LocalOnly") >= 0.5f;
                anyMacaron = true;
                if(!localOnly) allMacaronLocalOnly = false;
                if(m.HasProperty("_lilMCRPCSS_Enable"))
                {
                    anyPcss = true;
                    if(!localOnly) allPcssLocalOnly = false;
                }
            }

            if(avatarRoot != null && (allMacaronLocalOnly || allPcssLocalOnly))
            {
                string selfControllerPath = controller != null ? AssetDatabase.GetAssetPath(controller) : null;
                foreach(UnityEngine.Object dep in EditorUtility.CollectDependencies(new UnityEngine.Object[] { avatarRoot.gameObject }))
                {
                    AnimationClip clip = dep as AnimationClip;
                    if(clip == null) continue;
                    if(!string.IsNullOrEmpty(selfControllerPath) && string.Equals(AssetDatabase.GetAssetPath(clip), selfControllerPath, StringComparison.Ordinal))
                        continue;
                    EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                    if(bindings == null) continue;
                    bool animatesLocalOnly = false;
                    for(int i = 0; i < bindings.Length; i++)
                    {
                        if(string.Equals(bindings[i].propertyName, "material._MCR_LocalOnly", StringComparison.Ordinal))
                        {
                            animatesLocalOnly = true;
                            break;
                        }
                    }
                    if(animatesLocalOnly)
                    {
                        allMacaronLocalOnly = false;
                        allPcssLocalOnly = false;
                        break;
                    }
                }
            }

            bool depthStaticLocalOnly = anyMacaron && allMacaronLocalOnly;
            bool pcssStaticLocalOnly = anyPcss && allPcssLocalOnly;

            if(depthLights.Count > 0 && pcssLights.Count > 0 && depthStaticLocalOnly == pcssStaticLocalOnly)
            {
                var merged = new List<Light>(depthLights.Count + pcssLights.Count);
                var seen = new HashSet<Light>();
                foreach(Light l in depthLights) if(seen.Add(l)) merged.Add(l);
                foreach(Light l in pcssLights) if(seen.Add(l)) merged.Add(l);
                AddManagedLightLayer(controller, avatarRoot, merged, DepthLightLayerName, "Depth Light", hasActive, hasLocalOnly, depthStaticLocalOnly);
                return;
            }

            AddManagedLightLayer(controller, avatarRoot, depthLights, DepthLightLayerName, "Depth Light", hasActive, hasLocalOnly, depthStaticLocalOnly);
            AddManagedLightLayer(controller, avatarRoot, pcssLights, PcssLightLayerName, "PCSS Light", hasActive, hasLocalOnly, pcssStaticLocalOnly);
        }

        private static void AddManagedLightLayer(
            AnimatorController controller,
            Transform avatarRoot,
            List<Light> lights,
            string layerName,
            string clipPrefix,
            bool hasActive,
            bool hasLocalOnly,
            bool staticLocalOnly)
        {
            if(lights == null || lights.Count == 0) return;
            if(!hasActive && !hasLocalOnly && !staticLocalOnly) return;

            const string activeParam = "Macaron/Active";
            const string localOnlyParam = "Macaron/LocalOnly";
            const string isLocalParam = "IsLocal";

            if(hasLocalOnly || staticLocalOnly)
            {
                bool hasParam = false;
                foreach(AnimatorControllerParameter p in controller.parameters) if(p.name == isLocalParam) { hasParam = true; break; }
                if(!hasParam) controller.AddParameter(isLocalParam, AnimatorControllerParameterType.Bool);
            }

            controller.AddLayer(layerName);
            AnimatorControllerLayer[] ls = controller.layers;
            int index = ls.Length - 1;
            ls[index].defaultWeight = 1f;
            AnimatorStateMachine sm = ls[index].stateMachine;

            AnimatorState[] states = new AnimatorState[2];
            for(int i = 0; i < 2; i++)
            {
                AnimationClip clip = new AnimationClip { name = clipPrefix + (i == 0 ? " Off" : " On") };
                foreach(Light light in lights)
                {
                    string path = AnimationUtility.CalculateTransformPath(light.transform, avatarRoot);
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Light), "m_Enabled"),
                        AnimationCurve.Constant(0f, 1f / 60f, i));
                }
                AssetDatabase.AddObjectToAsset(clip, controller);
                states[i] = sm.AddState(i == 0 ? "Off" : "On");
                states[i].motion = clip;
                states[i].writeDefaultValues = false;   // MA "Match Avatar Write Defaults" adjusts this at build
            }
            AnimatorState off = states[0];
            AnimatorState on = states[1];
            sm.defaultState = on;

            // On -> Off: any one reason.
            if(hasActive)
            {
                AnimatorStateTransition t = on.AddTransition(off);
                t.hasExitTime = false; t.duration = 0f;
                t.AddCondition(AnimatorConditionMode.IfNot, 0f, activeParam);
            }
            if(staticLocalOnly || hasLocalOnly)
            {
                AnimatorStateTransition t = on.AddTransition(off);
                t.hasExitTime = false; t.duration = 0f;
                if(!staticLocalOnly) t.AddCondition(AnimatorConditionMode.If, 0f, localOnlyParam);
                t.AddCondition(AnimatorConditionMode.IfNot, 0f, isLocalParam);
            }

            // Off -> On: the main switch is on, and this client draws lilMCR (not Local Only, or the wearer's own client).
            int alternatives = (!staticLocalOnly && hasLocalOnly) ? 2 : 1;
            for(int a = 0; a < alternatives; a++)
            {
                AnimatorStateTransition t = off.AddTransition(on);
                t.hasExitTime = false; t.duration = 0f;
                if(hasActive) t.AddCondition(AnimatorConditionMode.If, 0f, activeParam);
                if(staticLocalOnly) t.AddCondition(AnimatorConditionMode.If, 0f, isLocalParam);
                else if(hasLocalOnly) t.AddCondition(a == 0 ? AnimatorConditionMode.IfNot : AnimatorConditionMode.If, 0f, a == 0 ? localOnlyParam : isLocalParam);
            }
            controller.layers = ls;
        }

        /// <summary>
        /// Refreshes the Light Adjuster controller's managed-light layer (Depth Light + PCSS Light) after adding or removing
        /// a light independently (for example running PCSS Setup after Light Adjuster was already created).
        /// Respects cross-avatar controller ownership so duplicated avatars are never overwritten in place.
        /// </summary>
        public static void SyncManagedLights(GameObject avatar)
        {
#if VRC_SDK_VRCSDK3
            if(!Available || avatar == null) return;
            Transform existing = FindAdjuster(avatar);
            if(existing == null) return;
            Type tMerge = MAType("ModularAvatarMergeAnimator");
            Component merge = tMerge != null ? existing.GetComponent(tMerge) : null;
            AnimatorController ctrl = merge != null ? GetMember(merge, "animator") as AnimatorController : null;
            string ctrlPath = ctrl != null ? AssetDatabase.GetAssetPath(ctrl) : "";
            if(string.IsNullOrEmpty(ctrlPath) || !System.IO.Path.GetFileName(ctrlPath).StartsWith("MacaronLightAdjuster")) return;
            if(!IsGeneratedController(ctrl)) return;

            if(MacaronCore.IsAssetReferencedOutsideAvatar(ctrlPath, avatar))
            {
                string folder = MacaronCore.GeneratedDir + "/" + MacaronCore.SafeFileName(avatar.name);
                MacaronCore.EnsureFolder(folder);
                string copyPath = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + ControllerName);
                if(!AssetDatabase.CopyAsset(ctrlPath, copyPath)) return;
                AnimatorController cloned = AssetDatabase.LoadAssetAtPath<AnimatorController>(copyPath);
                if(cloned == null) return;
                Undo.RecordObject(merge, "Macaron Light Adjuster Sync");
                SetMember(merge, "animator", cloned, true);
                Dirty(merge);
                ctrl = cloned;
                ctrlPath = copyPath;
            }

            Undo.ClearUndo(ctrl);
            AnimatorControllerLayer[] ls = ctrl.layers;
            for(int i = ls.Length - 1; i >= 0; i--)
            {
                if(ls[i].name != DepthLightLayerName && ls[i].name != PcssLightLayerName) continue;
                var sm = ls[i].stateMachine;
                List<UnityEngine.Object> ownedSubAssets = CollectOwnedLayerSubAssets(sm, ctrlPath);
                ctrl.RemoveLayer(i);
                foreach(UnityEngine.Object sub in ownedSubAssets)
                {
                    if(sub != null && sub != ctrl) RemoveSubAsset(sub, ctrl);
                }
            }

            bool hasActive = false;
            bool hasLocalOnly = false;
            foreach(AnimatorControllerParameter p in ctrl.parameters)
            {
                if(p.name == "Macaron/Active") hasActive = true;
                else if(p.name == "Macaron/LocalOnly") hasLocalOnly = true;
            }
            AddDepthLightLayer(ctrl, avatar.transform, TargetRenderers(avatar), hasActive, hasLocalOnly);
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            MacaronCore.MarkAssetExclusiveForAvatar(ctrlPath, avatar);
#endif
        }

        // True when every layer and parameter of the controller is one the Light Adjuster writes (BuildController,
        // AddDepthLightLayer / AddManagedLightLayer, MacaronUzumore.AddIsLocalLayer): its contents can be rebuilt.
        // Legacy controllers made by earlier versions match too (same names), so they keep their GUID.
        private static bool IsGeneratedController(AnimatorController controller)
        {
            if(controller == null) return false;
            foreach(AnimatorControllerLayer l in controller.layers)
            {
                string n = l != null ? l.name : null;
                if(string.IsNullOrEmpty(n)) return false;
                if(n == "Base Layer") continue;   // left by CreateAnimatorControllerAtPath when no menu item is chosen
                if(!n.StartsWith("Macaron ", StringComparison.Ordinal)) return false;
                if(l.syncedLayerIndex >= 0 || l.avatarMask != null) return false;
            }
            foreach(AnimatorControllerParameter p in controller.parameters)
            {
                string n = p != null ? p.name : null;
                if(string.IsNullOrEmpty(n)) return false;
                if(n == "IsLocal") continue;
                if(!n.StartsWith("Macaron/", StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static List<UnityEngine.Object> CollectOwnedLayerSubAssets(AnimatorStateMachine sm, string controllerPath)
        {
            var result = new List<UnityEngine.Object>();
            var seen = new HashSet<UnityEngine.Object>();
            if(sm == null || string.IsNullOrEmpty(controllerPath)) return result;
            Action<UnityEngine.Object> addIfOwned = obj =>
            {
                if(obj != null && AssetDatabase.GetAssetPath(obj) == controllerPath && seen.Add(obj)) result.Add(obj);
            };
            addIfOwned(sm);
            foreach(ChildAnimatorState cs in sm.states)
            {
                AnimatorState st = cs.state;
                if(st == null) continue;
                addIfOwned(st);
                if(st.motion != null) addIfOwned(st.motion);
                foreach(AnimatorStateTransition tr in st.transitions) addIfOwned(tr);
            }
            return result;
        }

        // Detaches and destroys AnimatorController sub-assets directly when rebuilding in place.
        // Calling Undo.DestroyObjectImmediate on persistent sub-assets mixed with AddObjectToAsset/SaveAssets
        // leaves orphaned or corrupted sub-assets and stale Undo references to deleted objects.
        private static void RemoveSubAsset(UnityEngine.Object obj, UnityEngine.Object mainAsset)
        {
            if(obj == null || obj == mainAsset) return;
            if(EditorUtility.IsPersistent(obj))
            {
                if(AssetDatabase.IsMainAsset(obj)) return;
                if(AssetDatabase.IsSubAsset(obj)) AssetDatabase.RemoveObjectFromAsset(obj);
                UnityEngine.Object.DestroyImmediate(obj, true);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        private static AnimatorController BuildController(Transform avatarRoot, List<Renderer> renderers, Control[] controls, string path, AnimatorController reuse, bool uzumore)
        {
            // Generated contents are rebuilt every time; an existing asset is cleared in place so its GUID stays.
            AnimatorController controller = reuse;
            if(controller != null)
            {
                Undo.ClearUndo(controller);
                controller.layers = new AnimatorControllerLayer[0];
                controller.parameters = new AnimatorControllerParameter[0];
                foreach(UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                    if(o != null && o != controller) RemoveSubAsset(o, controller);
            }
            else
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            }

            AnimatorControllerParameter[] ps = new AnimatorControllerParameter[controls.Length];
            for(int i = 0; i < controls.Length; i++)
            {
                ps[i] = new AnimatorControllerParameter
                {
                    name = controls[i].Parameter,
                    type = controls[i].Toggle ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Float,
                    defaultBool = controls[i].Default > 0.5f,
                    defaultFloat = controls[i].Default,
                };
            }
            controller.parameters = ps;

            for(int i = 0; i < controls.Length; i++)
            {
                Control c = controls[i];
                string layerName = "Macaron " + c.Property.Replace("_MCR_Adj", "");
                if(i < controller.layers.Length)
                {
                    AnimatorControllerLayer[] ls0 = controller.layers;
                    ls0[i].name = layerName;
                    controller.layers = ls0;
                }
                else
                {
                    controller.AddLayer(layerName);
                }

                AnimationClip clip = new AnimationClip { name = layerName };
                AnimationCurve curve = new AnimationCurve();
                foreach(Vector2 k in c.Keys) curve.AddKey(new Keyframe(k.x, k.y));
                for(int k = 0; k < curve.length; k++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
                }
                foreach(Renderer r in renderers)
                {
                    string p = AnimationUtility.CalculateTransformPath(r.transform, avatarRoot);
                    clip.SetCurve(p, r.GetType(), "material." + c.Property, curve);
                }
                AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = false;
                AnimationUtility.SetAnimationClipSettings(clip, settings);

                AnimatorControllerLayer[] ls = controller.layers;
                ls[i].defaultWeight = 1f;
                AnimatorStateMachine sm = ls[i].stateMachine;
                AnimatorState state = sm.AddState(c.Parameter.Replace("Macaron/", ""));
                if(c.Toggle)
                {
                    ConfigureBoolStates(controller, sm, state, clip, c.Parameter, c.Default > 0.5f);
                    UnityEngine.Object.DestroyImmediate(clip);
                }
                else
                {
                    AssetDatabase.AddObjectToAsset(clip, controller);
                    state.motion = clip;
                    state.timeParameterActive = true;
                    state.timeParameter = c.Parameter;
                    state.writeDefaultValues = false;   // MA "Match Avatar Write Defaults" adjusts this at build
                    sm.defaultState = state;
                }
                controller.layers = ls;
            }

            // Depth Light: off whenever nothing on this client needs the camera depth texture.
            AddDepthLightLayer(controller, avatarRoot, renderers, controls);

            // Uzumore / Local Only: _MCR_UzuIsLocal = 1 on the wearer's own client (MacaronUzumore.cs).
            if(uzumore) MacaronUzumore.AddIsLocalLayer(controller, avatarRoot, renderers);

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }
    }
}
#endif
