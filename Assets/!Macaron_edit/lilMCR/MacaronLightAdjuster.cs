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
        private const string PcssShadowYawLayerName = "Macaron PCSS Shadow Yaw";
        private const string PcssShadowPitchLayerName = "Macaron PCSS Shadow Pitch";
        private const string ShadowLockLayerName = "Macaron Shadow World Lock";
        private const string ShadowFixParam = "Macaron/ShadowFix";
        private const string ShadowYawParam = "Macaron/ShadowYaw";
        private const string ShadowPitchParam = "Macaron/ShadowPitch";
        private const string ShadowLockParam = "Macaron/ShadowLock";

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
            controller.AddParameter("Macaron/LocalOnly", AnimatorControllerParameterType.Bool);
            controller.AddParameter("IsLocal", AnimatorControllerParameterType.Bool);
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
            void Transition(int from, params (AnimatorConditionMode mode, string parameter)[] conditions)
            {
                var tr = states[from].AddTransition(states[1-from]); tr.hasExitTime = false; tr.duration = 0;
                foreach(var c in conditions) tr.AddCondition(c.mode, 0, c.parameter);
            }
            // Local Only on another player's client: the shaders capture nothing there (mcr_world_capture_match.hlsl),
            // so the camera and the projection stay off.
            Transition(0, (AnimatorConditionMode.If, parameter), (AnimatorConditionMode.If, "Macaron/Active"), (AnimatorConditionMode.IfNot, "Macaron/LocalOnly"));
            Transition(0, (AnimatorConditionMode.If, parameter), (AnimatorConditionMode.If, "Macaron/Active"), (AnimatorConditionMode.If, "IsLocal"));
            Transition(1, (AnimatorConditionMode.IfNot, parameter));
            Transition(1, (AnimatorConditionMode.IfNot, "Macaron/Active"));
            Transition(1, (AnimatorConditionMode.If, "Macaron/LocalOnly"), (AnimatorConditionMode.IfNot, "IsLocal"));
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
                if(i != 4) ApplyUnsigned7BitFloatConfig(setting);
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

        private enum SubMenuGroup { None, LightDirection, ShadowDirection }

        private struct Control
        {
            public string Label;      // l10n key
            public string Parameter;  // avatar parameter (0..1)
            public string Property;   // shader property
            public float Default;     // parameter default (0..1)
            public Vector2[] Keys;    // (parameter, property value)
            public SubMenuGroup Group;// submenu grouping ("光源方向" / "陰影方向")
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
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(1f, 1f) }, Group = SubMenuGroup.LightDirection, Icon = "MCR_Icon_LightFix" },
            new Control { Label = "左右", Parameter = "Macaron/LightYaw", Property = "_MCR_AdjLightYaw", Default = 0.5f,
                          Keys = new[] { new Vector2(0f, -180f), new Vector2(1f, 180f) }, Group = SubMenuGroup.LightDirection, Icon = "MCR_Icon_Yaw" },
            new Control { Label = "上下", Parameter = "Macaron/LightPitch", Property = "_MCR_AdjLightPitch", Default = 0.75f,
                          Keys = new[] { new Vector2(0f, -90f), new Vector2(1f, 90f) }, Group = SubMenuGroup.LightDirection, Icon = "MCR_Icon_Pitch" },
            // Shadow direction (Contact Shadow + optional PCSS Key Light): off by default so unused avatars spend 0 extra sync bits.
            new Control { Label = "固定陰影方向", Parameter = ShadowFixParam, Property = "_MCR_AdjShadowStrength", Default = 0f,
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(1f, 1f) }, Group = SubMenuGroup.ShadowDirection, OffByDefault = true, Icon = "MCR_Icon_LightFix" },
            new Control { Label = "左右", Parameter = ShadowYawParam, Property = "_MCR_AdjShadowYaw", Default = 0.5f,
                          Keys = new[] { new Vector2(0f, -180f), new Vector2(1f, 180f) }, Group = SubMenuGroup.ShadowDirection, OffByDefault = true, Icon = "MCR_Icon_ShadowYaw" },
            new Control { Label = "上下", Parameter = ShadowPitchParam, Property = "_MCR_AdjShadowPitch", Default = 0.75f,
                          Keys = new[] { new Vector2(0f, -90f), new Vector2(1f, 90f) }, Group = SubMenuGroup.ShadowDirection, OffByDefault = true, Icon = "MCR_Icon_ShadowPitch" },
            // Keeps the current direction in the world while the avatar turns (MacaronShadowLock.cs).
            new Control { Label = "鎖定世界方向", Parameter = ShadowLockParam, Property = "_MCR_AdjShadowLock", Default = 0f,
                          Keys = new[] { new Vector2(0f, 0f), new Vector2(1f, 1f) }, Group = SubMenuGroup.ShadowDirection, Toggle = true, OffByDefault = true, Icon = "MCR_Icon_ShadowFreeze" },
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

        internal static Type FindType(string fullName)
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
        private const string ShadowDirectionKey = "ShadowDirection";

        private struct Item { public string Key; public string Label; public bool OffByDefault; }
        private static Item[] items;

        private static string SubMenuLabelKey(SubMenuGroup group)
        {
            return group == SubMenuGroup.ShadowDirection ? "陰影方向" : "光源方向";
        }

        private static string SubMenuIconName(SubMenuGroup group)
        {
            return "MCR_Icon_DirectionSub";
        }

        private static string SubMenuRowKey(SubMenuGroup group)
        {
            return group == SubMenuGroup.ShadowDirection ? "__sub:ShadowDirection" : "__sub:LightDirection";
        }

        private static string ItemKey(Control c)
        {
            if(c.Group == SubMenuGroup.LightDirection) return DirectionKey;
            if(c.Group == SubMenuGroup.ShadowDirection) return ShadowDirectionKey;
            return c.Parameter;
        }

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
                        string label = c.Group != SubMenuGroup.None ? SubMenuLabelKey(c.Group) : c.Label;
                        list.Add(new Item { Key = key, Label = label, OffByDefault = c.OffByDefault });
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
#if VRC_SDK_VRCSDK3
            MacaronShadowLock.Remove(avatar);
#endif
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
            MacaronControllerHistory.ApplyPending();
            Transform existing = FindAdjuster(avatar);
            // Update the controller this avatar already uses (keeps its GUID); new adjusters get their own file
            // so avatars with the same name never overwrite each other.
            AnimatorController reuse = null;
            Component oldMerge = null;
            if(existing != null)
            {
                oldMerge = existing.GetComponent(tMerge);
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
            float shadowYawDefault, shadowPitchDefault;
            ResolveShadowDirectionParamDefaults(avatar, renderers, out shadowYawDefault, out shadowPitchDefault);
            var keptParameters = existing != null
                ? CollectParameterEdits(existing.GetComponent(tParams), oldMerge != null ? GetMember(oldMerge, "animator") as AnimatorController : null)
                : new Dictionary<string, KeyValuePair<object, bool>>();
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
            // Before the controller: its clips use the paths of these objects.
            if(Array.Exists(controls, c => c.Parameter == ShadowLockParam)) MacaronShadowLock.Ensure(avatar, go.transform);
            else MacaronShadowLock.Remove(avatar);

            // The rebuild is one undo step with the menu objects.
            if(reuse != null) MacaronControllerHistory.BeforeRebuild(reuse);
            AnimatorController controller = BuildController(avatar.transform, renderers, controls, controllerPath, reuse, uzumore, shadowYawDefault, shadowPitchDefault);
            if(reuse != null) MacaronControllerHistory.AfterRebuild(controllerPath, oldMerge, "Macaron Light Adjuster");
            else MacaronControllerHistory.ForgetObjectUndo(controllerPath);
            MacaronCore.MarkAssetExclusiveForAvatar(controllerPath, avatar);

            var menuItems = new Dictionary<string, Component>();
            if(!added) CollectAdjusterMenu(go.transform, tItem, controls, menuItems);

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
                float paramDefault = EffectiveControlDefault(c, shadowYawDefault, shadowPitchDefault);
                KeyValuePair<object, bool> kept;
                bool isNew = !keptParameters.TryGetValue(c.Parameter, out kept);
                bool keepDefault = !isNew && kept.Value && c.Parameter != ShadowYawParam && c.Parameter != ShadowPitchParam;
                object cfg = isNew ? Activator.CreateInstance(tConfig) : kept.Key;   // struct: boxed copy, fields set on the box
                SetField(cfg, "nameOrPrefix", c.Parameter, true);
                SetEnumField(cfg, "syncType", c.Toggle ? "Bool" : "Float", true);
                if(!c.Toggle && (isNew || !(GetMember(cfg, "bitWidth") is int bits && bits != 0))) ApplyUnsigned7BitFloatConfig(cfg);
                if(!keepDefault)
                {
                    SetField(cfg, "defaultValue", paramDefault, true);
                    SetField(cfg, "hasExplicitDefaultValue", true, false);
                }
                if(isNew)
                {
                    SetField(cfg, "remapTo", "", false);
                    SetField(cfg, "internalParameter", false, false);
                    SetField(cfg, "saved", true, false);
                    SetField(cfg, "localOnly", false, false);
                }
                SetField(cfg, "isPrefix", false, false);
                list.Add(cfg);
            }
            AddUserParameters(list, parameters);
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

            var subMenus = new Dictionary<SubMenuGroup, GameObject>();
            foreach(Control c in controls)
            {
                Transform parent = go.transform;
                // The submenu is not needed when the user moved its rows somewhere else and deleted it.
                if(c.Group != SubMenuGroup.None && (menuItems.ContainsKey(SubMenuRowKey(c.Group)) || !menuItems.ContainsKey(c.Parameter)))
                {
                    GameObject subGo;
                    if(!subMenus.TryGetValue(c.Group, out subGo))
                    {
                        string subLabel = ML.T(SubMenuLabelKey(c.Group));
                        Component dm = AdjusterItem(menuItems, SubMenuRowKey(c.Group), go.transform, subLabel, tItem);
                        subGo = dm.gameObject;
                        SetSubMenu(dm, subLabel, LoadMenuIcon(SubMenuIconName(c.Group)));
                        Dirty(dm);
                        subMenus[c.Group] = subGo;
                    }
                    parent = subGo.transform;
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
                WriteControl(mi, control);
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

        //------------------------------------------------------------------------------------------
        // Build: every menu entry lilMCR generates belongs into the lilMCR menu.

        public const string BuildMenuName = "lilMCR_Menu";

        /// <summary>A menu icon of lilMCR/Icons by its file name, null when it is missing.</summary>
        public static Texture2D MenuIcon(string name)
        {
#if VRC_SDK_VRCSDK3
            return LoadMenuIcon(name);
#else
            return null;
#endif
        }

        /// <summary>
        /// Build copy only, before Modular Avatar. Puts an object with a generated menu item into the lilMCR menu, which
        /// is made when the avatar has none. An entry the user arranged (inside another submenu, by an install target or
        /// into another menu) stays there.
        /// </summary>
        public static void PlaceInRootMenu(GameObject avatar, GameObject entry)
        {
#if VRC_SDK_VRCSDK3
            if(!Available || avatar == null || entry == null) return;
            Type tInstaller = MAType("ModularAvatarMenuInstaller");
            Type tItem = MAType("ModularAvatarMenuItem");
            Component own = entry.GetComponent(tInstaller);
            if(ShowsChildren(entry.transform.parent, tItem))
            {
                if(own != null) UnityEngine.Object.DestroyImmediate(own);   // would show the entry a second time
                return;
            }
            Type tTarget = MAType("ModularAvatarMenuInstallTarget");
            if(own != null && (!IsDefaultMenuInstaller(own) || (tTarget != null && Array.Exists(avatar.GetComponentsInChildren(tTarget, true),
                t => GetMember(t, "installer") as UnityEngine.Object == own)))) return;

            Transform menu = MacaronContainer.FindRoot(avatar);
            if(!ShowsChildren(menu, tItem) || menu.GetComponent(tItem) == null)
            {
                menu = avatar.transform.Find(BuildMenuName);
                if(menu == null)
                {
                    menu = new GameObject(BuildMenuName).transform;
                    menu.SetParent(avatar.transform, false);
                    menu.gameObject.AddComponent(tInstaller);
                    SetSubMenu(menu.gameObject.AddComponent(tItem), "lilMCR", LoadMenuIcon("MCR_Icon_LightRoot"));
                }
            }
            if(own == null && menu.gameObject.activeInHierarchy)
            {
                entry.transform.SetParent(menu, false);
                return;
            }
            // The entry has to stay where it is: its clips use its path, or the lilMCR object is switched off, which would
            // switch off what the entry controls. The menu refers to it instead.
            if(own == null) own = entry.AddComponent(tInstaller);
            if(tTarget == null) return;
            var link = new GameObject(entry.name);
            link.transform.SetParent(menu, false);
            SetMember(link.AddComponent(tTarget), "installer", own, true);
#endif
        }

        /// <summary>Build copy only: modules an older version left outside the lilMCR object get into the menu too.</summary>
        public static void PlaceModulesInRootMenu(GameObject avatar)
        {
#if VRC_SDK_VRCSDK3
            if(!Available || avatar == null) return;
            Type tItem = MAType("ModularAvatarMenuItem");
            foreach(Transform module in new[] { FindAdjuster(avatar), MacaronContainer.FindWorldShadow(avatar) })
            {
                if(module == null || module.GetComponent(tItem) == null || module.GetComponent(MAType("ModularAvatarMenuInstaller")) == null) continue;
                if(!ShowsChildren(module.parent, tItem)) PlaceInRootMenu(avatar, module.gameObject);
            }
#endif
        }

#if VRC_SDK_VRCSDK3
        // Modular Avatar lists the menu items directly below such an object, whether or not it is active.
        private static bool ShowsChildren(Transform t, Type tItem)
        {
            if(t == null) return false;
            Component item = t.GetComponent(tItem);
            if(item != null)
            {
                var control = GetMember(item, "Control") as VRCExpressionsMenu.Control;
                return control != null && control.type == VRCExpressionsMenu.Control.ControlType.SubMenu
                    && GetMember(item, "MenuSource")?.ToString() == "Children"
                    && GetMember(item, "menuSource_otherObjectChildren") as UnityEngine.Object == null;
            }
            Type tGroup = MAType("ModularAvatarMenuGroup");
            Component group = tGroup != null ? t.GetComponent(tGroup) : null;
            return group != null && GetMember(group, "targetObject") as UnityEngine.Object == null;
        }
#endif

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
            MacaronControllerHistory.ApplyPending();
            Component oldMerge = masterGo.GetComponent(tMerge);
            AnimatorController reuse = oldMerge != null ? GetMember(oldMerge, "animator") as AnimatorController : null;
            string reusePath = reuse != null ? AssetDatabase.GetAssetPath(reuse) : "";
            if(string.IsNullOrEmpty(reusePath) || !System.IO.Path.GetFileName(reusePath).StartsWith("MacaronActiveOnly", StringComparison.Ordinal)) reuse = null;
            if(reuse != null && !IsActiveOnlyController(reuse)) reuse = null;
            if(reuse != null && MacaronCore.IsAssetReferencedOutsideAvatar(reusePath, avatar)) reuse = null;

            string controllerPath = reuse != null ? reusePath : AssetDatabase.GenerateUniqueAssetPath(folder + "/" + ActiveOnlyControllerName);
            if(reuse != null) MacaronControllerHistory.BeforeRebuild(reuse);
            AnimatorController controller = BuildMasterActiveController(avatar.transform, TargetRenderers(avatar), controllerPath, reuse);
            if(reuse != null) MacaronControllerHistory.AfterRebuild(controllerPath, oldMerge, "lilMCR Master Switch");
            else MacaronControllerHistory.ForgetObjectUndo(controllerPath);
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
            // As UnityEngine.Object: an empty field of a loaded component holds an object that only Unity's == treats as null.
            if(GetMember(installer, "menuToAppend") as UnityEngine.Object != null) return false;
            if(GetMember(installer, "installTargetMenu") as UnityEngine.Object != null) return false;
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
            WriteControl(mi, new VRCExpressionsMenu.Control
            {
                name = label,
                icon = icon,
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = paramName },
                subParameters = new VRCExpressionsMenu.Control.Parameter[0],
                labels = new VRCExpressionsMenu.Control.Label[0],
                value = 1f,
            });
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
                // First in the menu, until the user moves it.
                if(msGo.transform.GetSiblingIndex() != 0) Undo.SetSiblingIndex(msGo.transform, 0, "lilMCR Master Switch");
            }
            else
            {
                msGo = existing.gameObject;
            }

            Component mi = GetOrAdd(msGo, tItem);
            Undo.RecordObject(mi, "lilMCR Master Switch");
            SetToggleMenuItem(mi, ML.T("lilMCR 總開關"), ActiveParam, LoadMenuIcon("MCR_Icon_MasterSwitch"));
            Dirty(mi);

            if(tParams != null && tConfig != null)
            {
                Component parameters = GetOrAdd(msGo, tParams);
                if(!CollectParameterEdits(parameters, null).ContainsKey(ActiveParam))
                {
                    Undo.RecordObject(parameters, "lilMCR Master Switch");
                    IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(tConfig));
                    list.Add(MakeBoolParamConfig(tConfig, ActiveParam, 1f));
                    AddUserParameters(list, parameters);
                    SetMember(parameters, "parameters", list, true);
                    Dirty(parameters);
                }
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
        private static bool MatchesSubMenuName(string name, SubMenuGroup group)
        {
            if(string.IsNullOrEmpty(name)) return false;
            if(group == SubMenuGroup.ShadowDirection)
                return name == ML.T("陰影方向") || name == "陰影方向" || name == "Shadow direction" || name == "影の方向" || name == "그림자 방향";
            if(group == SubMenuGroup.LightDirection)
                return name == ML.T("光源方向") || name == "光源方向" || name == "Light direction" || name == "光源の向き" || name == "광원 방향";
            return false;
        }

        private static SubMenuGroup DetectSubMenuGroup(Transform subRoot, Type itemType, string fallbackName)
        {
            if(subRoot != null)
            {
                for(int i = 0; i < subRoot.childCount; i++)
                {
                    Transform grand = subRoot.GetChild(i);
                    Component gi = grand.GetComponent(itemType);
                    if(gi == null) continue;
                    var gm = GetMember(gi, "Control") as VRCExpressionsMenu.Control;
                    if(gm == null) continue;
                    string p = gm.type == VRCExpressionsMenu.Control.ControlType.Toggle
                        ? gm.parameter?.name
                        : (gm.subParameters != null && gm.subParameters.Length == 1 ? gm.subParameters[0]?.name : null);
                    if(string.IsNullOrEmpty(p)) continue;
                    int idx = Array.FindIndex(Controls, c => c.Parameter == p && c.Group != SubMenuGroup.None);
                    if(idx >= 0) return Controls[idx].Group;
                }
            }
            if(MatchesSubMenuName(fallbackName, SubMenuGroup.ShadowDirection)) return SubMenuGroup.ShadowDirection;
            if(MatchesSubMenuName(fallbackName, SubMenuGroup.LightDirection)) return SubMenuGroup.LightDirection;
            return SubMenuGroup.None;
        }

        // Finds the rows of an earlier update wherever the user moved them below the adjuster. Our own rows are known by
        // control type and parameter: a new name, icon or place does not add a second row. A row that was not edited
        // is taken first, because the other one may be a copy the user made.
        private static void CollectAdjusterMenu(Transform parent, Type itemType, Control[] wanted,
            Dictionary<string, Component> rows)
        {
            for(int pass = 0; pass < 2; pass++)
            for(int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                Component item = child.GetComponent(itemType);
                if(item == null || rows.ContainsValue(item)) continue;
                var menu = GetMember(item, "Control") as VRCExpressionsMenu.Control;
                if(menu == null) continue;
                bool edited = menu.name != child.name;
                string key;
                bool keep;
                if(menu.type == VRCExpressionsMenu.Control.ControlType.SubMenu)
                {
                    SubMenuGroup detected = DetectSubMenuGroup(child, itemType, child.name);
                    edited |= detected == SubMenuGroup.None || menu.icon != LoadMenuIcon(SubMenuIconName(detected));
                    if(edited != (pass == 1)) continue;
                    CollectAdjusterMenu(child, itemType, wanted, rows);
                    // A submenu without our name or icon is the user's own, whatever was moved into it.
                    if(detected == SubMenuGroup.None || (menu.name != child.name && menu.icon != LoadMenuIcon(SubMenuIconName(detected)))) continue;
                    key = SubMenuRowKey(detected);
                    if(rows.ContainsKey(key)) continue;
                    keep = Array.Exists(wanted, c => c.Group == detected);
                }
                else
                {
                    bool toggle = menu.type == VRCExpressionsMenu.Control.ControlType.Toggle;
                    if(!toggle && (menu.type != VRCExpressionsMenu.Control.ControlType.RadialPuppet ||
                        menu.subParameters == null || menu.subParameters.Length != 1)) continue;
                    key = toggle ? menu.parameter?.name : menu.subParameters[0]?.name;
                    int index = Array.FindIndex(Controls, c => c.Parameter == key && c.Toggle == toggle);
                    if(index < 0) continue;
                    edited |= menu.icon != LoadMenuIcon(Controls[index].Icon);
                    if(edited != (pass == 1) || rows.ContainsKey(key)) continue;
                    keep = Array.Exists(wanted, c => c.Parameter == key);
                }
                if(keep) rows.Add(key, item);
                else if(child.GetComponents<Component>().Length != 2) continue;
                else if(MacaronContainer.CanRestructure(child.gameObject))
                {
                    if(child.childCount == 0) Undo.DestroyObjectImmediate(child.gameObject);
                }
                // Inside a Prefab the object stays, but it no longer shows an item that controls nothing.
                else if(child.GetComponentsInChildren(itemType, true).Length == 1) Undo.DestroyObjectImmediate(item);
            }
        }

        private static Component AdjusterItem(Dictionary<string, Component> rows, string key,
            Transform parent, string label, Type itemType)
        {
            Component item;
            if(!rows.TryGetValue(key, out item)) item = Undo.AddComponent(CreateChild(parent, label), itemType);
            Undo.RecordObject(item, "Macaron Light Adjuster");
            var old = GetMember(item, "Control") as VRCExpressionsMenu.Control;
            if(item.name != label && old != null && item.name == old.name)
            {
                Undo.RecordObject(item.gameObject, "Macaron Light Adjuster");
                item.gameObject.name = label;
            }
            return item;
        }

        // Modular Avatar shows "label" in game. Control.name keeps the text this tool wrote last, so another label is the
        // user's. An edited label and an icon that is not one of ours are kept.
        private static void WriteControl(Component mi, VRCExpressionsMenu.Control control)
        {
            var old = GetMember(mi, "Control") as VRCExpressionsMenu.Control;
            string shown = GetMember(mi, "label") as string;
            bool keepLabel = old != null && !string.IsNullOrEmpty(old.name) && !string.IsNullOrEmpty(shown) && shown != old.name;
            if(old != null && old.icon != null && !old.icon.name.StartsWith("MCR_Icon_", StringComparison.Ordinal)) control.icon = old.icon;
            SetMember(mi, "Control", control, true);
            if(!keepLabel) SetMember(mi, "label", control.name, false);
        }

        // MA Parameters entries of an earlier update, by name. Value: the user changed the default value. This tool writes
        // the same default into the controller, so a default that differs from it is the user's.
        // Entries the user added to the component for their own menu items. The tools only own the names under "Macaron/".
        private static void AddUserParameters(IList list, Component parameters)
        {
            IList current = GetMember(parameters, "parameters") as IList;
            if(current == null) return;
            foreach(object cfg in current)
            {
                string name = GetMember(cfg, "nameOrPrefix") as string;
                if(name == null || !name.StartsWith("Macaron/", StringComparison.Ordinal)) list.Add(cfg);
            }
        }

        private static Dictionary<string, KeyValuePair<object, bool>> CollectParameterEdits(Component parameters, AnimatorController controller)
        {
            var result = new Dictionary<string, KeyValuePair<object, bool>>();
            IList list = parameters != null ? GetMember(parameters, "parameters") as IList : null;
            if(list == null) return result;
            foreach(object cfg in list)
            {
                string name = GetMember(cfg, "nameOrPrefix") as string;
                if(string.IsNullOrEmpty(name) || result.ContainsKey(name)) continue;
                bool edited = false;
                if(controller != null)
                    foreach(AnimatorControllerParameter p in controller.parameters)
                        if(p.name == name)
                            edited = GetMember(cfg, "defaultValue") is float value
                                && Mathf.Abs(value - (p.type == AnimatorControllerParameterType.Bool ? (p.defaultBool ? 1f : 0f) : p.defaultFloat)) > 1e-4f;
                result.Add(name, new KeyValuePair<object, bool>(cfg, edited));
            }
            return result;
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
            Undo.SetTransformParent(go.transform, parent, false, "Macaron Light Adjuster");
            return go;
        }

        private static void SetSubMenu(Component mi, string label, Texture2D icon = null)
        {
            WriteControl(mi, new VRCExpressionsMenu.Control
            {
                name = label,
                icon = icon,
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = "" },
                subParameters = new VRCExpressionsMenu.Control.Parameter[0],
                labels = new VRCExpressionsMenu.Control.Label[0],
            });
            SetEnum(mi, "MenuSource", "Children", true);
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

        private static bool? s_sdkSupportsVariableBitWidth;

        // Pure reflection check for VRChat SDK 3.10.6+ variable bit width support (zero compile-time 3.10.6 symbols).
        private static bool SdkSupportsVariableBitWidth()
        {
            if(s_sdkSupportsVariableBitWidth.HasValue) return s_sdkSupportsVariableBitWidth.Value;
            bool ok = false;
#if VRC_SDK_VRCSDK3
            try
            {
                Type pt = typeof(VRCExpressionParameters.Parameter);
                const BindingFlags bf = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                FieldInfo bwF = pt.GetField("bitWidth", bf);
                PropertyInfo bwP = bwF == null ? pt.GetProperty("bitWidth", bf) : null;
                FieldInfo flipF = pt.GetField("flippedRepresentation", bf);
                PropertyInfo flipP = flipF == null ? pt.GetProperty("flippedRepresentation", bf) : null;
                bool hasBw = (bwF != null && !bwF.IsInitOnly) || (bwP != null && bwP.CanRead && bwP.CanWrite);
                bool hasFlip = (flipF != null && !flipF.IsInitOnly) || (flipP != null && flipP.CanRead && flipP.CanWrite);
                ok = hasBw && hasFlip;
            }
            catch { ok = false; }
#endif
            s_sdkSupportsVariableBitWidth = ok;
            return ok;
        }

        // Lossless 0..1 Radial Float encoding (7-bit Unsigned = 127 steps, identical to legacy 8-bit Signed [0..1]).
        // Atomic: sets both bitWidth and representation together only when SDK 3.10.6+ and MA 1.20+ both support them.
        private static void ApplyUnsigned7BitFloatConfig(object boxedConfig)
        {
            if(boxedConfig == null || !SdkSupportsVariableBitWidth()) return;
            try
            {
                Type t = boxedConfig.GetType();
                FieldInfo bwField = t.GetField("bitWidth", MemberFlags);
                FieldInfo repField = t.GetField("representation", MemberFlags);
                if(bwField == null || bwField.FieldType != typeof(int) || repField == null || !repField.FieldType.IsEnum) return;
                object unsignedVal;
                try { unsignedVal = Enum.Parse(repField.FieldType, "Unsigned"); }
                catch { return; }
                bwField.SetValue(boxedConfig, 7);
                repField.SetValue(boxedConfig, unsignedVal);
            }
            catch { }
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
        //     (checked when this is generated; the build looks again, see SyncLocalOnlyLightsForBuild).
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

            bool anyMacaron, anyPcss, allMacaronLocalOnly, allPcssLocalOnly;
            ReadLocalOnly(controller, avatarRoot, renderers, out anyMacaron, out allMacaronLocalOnly, out anyPcss, out allPcssLocalOnly);
            AddDepthLightLayer(controller, avatarRoot, depthLights, pcssLights, hasActive, hasLocalOnly,
                anyMacaron && allMacaronLocalOnly, anyPcss && allPcssLocalOnly, null);
        }

        // Which materials of the avatar are Local Only. An animated switch counts as not Local Only.
        private static void ReadLocalOnly(AnimatorController controller, Transform avatarRoot, List<Renderer> renderers,
            out bool anyMacaron, out bool allMacaronLocalOnly, out bool anyPcss, out bool allPcssLocalOnly)
        {
            anyMacaron = false;
            allMacaronLocalOnly = true;
            anyPcss = false;
            allPcssLocalOnly = true;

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
        }

        // saveClip: where the clips are stored (null = in the controller asset).
        private static void AddDepthLightLayer(AnimatorController controller, Transform avatarRoot, List<Light> depthLights, List<Light> pcssLights,
            bool hasActive, bool hasLocalOnly, bool depthStaticLocalOnly, bool pcssStaticLocalOnly, Action<UnityEngine.Object> saveClip)
        {
            if(depthLights.Count > 0 && pcssLights.Count > 0 && depthStaticLocalOnly == pcssStaticLocalOnly)
            {
                var merged = new List<Light>(depthLights.Count + pcssLights.Count);
                var seen = new HashSet<Light>();
                foreach(Light l in depthLights) if(seen.Add(l)) merged.Add(l);
                foreach(Light l in pcssLights) if(seen.Add(l)) merged.Add(l);
                AddManagedLightLayer(controller, avatarRoot, merged, DepthLightLayerName, "Depth Light", hasActive, hasLocalOnly, depthStaticLocalOnly, saveClip);
                return;
            }

            AddManagedLightLayer(controller, avatarRoot, depthLights, DepthLightLayerName, "Depth Light", hasActive, hasLocalOnly, depthStaticLocalOnly, saveClip);
            AddManagedLightLayer(controller, avatarRoot, pcssLights, PcssLightLayerName, "PCSS Light", hasActive, hasLocalOnly, pcssStaticLocalOnly, saveClip);
        }

        // True for a layer of AddManagedLightLayer that turns the lights off on every other client.
        private static bool IsStaticLocalOnlyLayer(AnimatorControllerLayer layer)
        {
            if(layer == null || layer.stateMachine == null || (layer.name != DepthLightLayerName && layer.name != PcssLightLayerName)) return false;
            foreach(ChildAnimatorState cs in layer.stateMachine.states)
            {
                if(cs.state == null || cs.state.name != "On") continue;
                foreach(AnimatorStateTransition t in cs.state.transitions)
                {
                    AnimatorCondition[] conditions = t.conditions;
                    if(conditions.Length == 1 && conditions[0].parameter == "IsLocal" && conditions[0].mode == AnimatorConditionMode.IfNot) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// NDMF Resolving hook (before Modular Avatar merges the FX controllers). The light layers keep the lights off on every
        /// other client when all materials were Local Only at the last "Add / Update". If a material others can see needs a
        /// light now (Local Only switched off, or a part added), the layers are made again in the build's copy of the controller.
        /// </summary>
        public static bool SyncLocalOnlyLightsForBuild(GameObject avatar, Func<UnityEngine.Object, bool> isTemporaryAsset, Action<UnityEngine.Object> saveTempAsset)
        {
#if VRC_SDK_VRCSDK3
            if(!Available || avatar == null) return false;
            Transform existing = FindAdjuster(avatar);
            if(existing == null) return false;
            Type tMerge = MAType("ModularAvatarMergeAnimator");
            Component merge = tMerge != null ? existing.GetComponent(tMerge) : null;
            AnimatorController ctrl = merge != null ? GetMember(merge, "animator") as AnimatorController : null;
            if(ctrl == null) return false;
            var localOnlyLayers = new List<AnimatorControllerLayer>();
            foreach(AnimatorControllerLayer l in ctrl.layers) if(IsStaticLocalOnlyLayer(l)) localOnlyLayers.Add(l);
            if(localOnlyLayers.Count == 0 || !IsGeneratedController(ctrl)) return false;

            bool anyMacaron, anyPcss, allMacaronLocalOnly, allPcssLocalOnly;
            ReadLocalOnly(ctrl, avatar.transform, TargetRenderers(avatar), out anyMacaron, out allMacaronLocalOnly, out anyPcss, out allPcssLocalOnly);
            bool othersNeedDepth = anyMacaron && !allMacaronLocalOnly;
            bool othersNeedPcss = anyPcss && !allPcssLocalOnly;
            List<Light> depthLights = FindRigLights(avatar.transform, MacaronCore.DepthSourceName);
            List<Light> pcssLights = FindRigLights(avatar.transform, PcssRigName);
            var needed = new HashSet<string>();
            if(othersNeedDepth) foreach(Light l in depthLights) needed.Add(AnimationUtility.CalculateTransformPath(l.transform, avatar.transform));
            if(othersNeedPcss) foreach(Light l in pcssLights) needed.Add(AnimationUtility.CalculateTransformPath(l.transform, avatar.transform));
            bool stale = false;
            foreach(AnimatorControllerLayer l in localOnlyLayers)
                foreach(ChildAnimatorState cs in l.stateMachine.states)
                {
                    AnimationClip clip = cs.state != null ? cs.state.motion as AnimationClip : null;
                    if(clip == null) continue;
                    foreach(EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip)) stale |= needed.Contains(b.path);
                }
            if(!stale) return false;

            bool alreadyTemp = isTemporaryAsset != null && isTemporaryAsset(ctrl);
            AnimatorController target = AssetDatabase.Contains(ctrl) && !alreadyTemp
                ? MacaronBuildClipUtility.CloneControllerStandalone(ctrl, avatar, saveTempAsset)
                : ctrl;
            if(target == null) return false;
            target.layers = Array.FindAll(target.layers, l => l.name != DepthLightLayerName && l.name != PcssLightLayerName);
            bool hasActive = false, hasLocalOnly = false;
            foreach(AnimatorControllerParameter p in target.parameters)
            {
                if(p.name == ActiveParam) hasActive = true;
                else if(p.name == "Macaron/LocalOnly") hasLocalOnly = true;
            }
            AddDepthLightLayer(target, avatar.transform, depthLights, pcssLights, hasActive, hasLocalOnly, !othersNeedDepth, !othersNeedPcss,
                saveTempAsset ?? (_ => { }));
            if(target != ctrl) SetMember(merge, "animator", target, true);
            return true;
#else
            return false;
#endif
        }

        private static void AddManagedLightLayer(
            AnimatorController controller,
            Transform avatarRoot,
            List<Light> lights,
            string layerName,
            string clipPrefix,
            bool hasActive,
            bool hasLocalOnly,
            bool staticLocalOnly,
            Action<UnityEngine.Object> saveClip)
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
                if(saveClip != null) saveClip(clip);
                else AssetDatabase.AddObjectToAsset(clip, controller);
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

        // Ensures the PCSS rig has the Heading/Direction/Key Light spherical pivot without altering Light ID, Cookie,
        // Range, SpotAngle, ShadowResolution, Preview mask, or initial world direction. Uses LilMCRPcssSetup via
        // reflection when lilMCR.PCSS.Editor is present (preserving .asmdef isolation), with a self-contained fallback.
        private static bool EnsurePcssSphericalPivot(
            GameObject avatar,
            out Transform headingTf,
            out Transform dirTf,
            out float initialYawDeg,
            out float initialPitchDeg)
        {
            headingTf = null;
            dirTf = null;
            initialYawDeg = 0f;
            initialPitchDeg = 0f;
            if(avatar == null) return false;

            Transform rig = MacaronContainer.FindPcssRig(avatar);
            if(rig == null || !rig.gameObject.activeSelf) return false;
            Light light = rig.GetComponentInChildren<Light>(true);
            if(light == null) return false;

            bool ready = false;
            bool handledBySetup = false;
            Type pcssSetup = FindType("lilMCR.PCSS.LilMCRPcssSetup");
            if(pcssSetup != null)
            {
                MethodInfo ensureMethod = pcssSetup.GetMethod(
                    "EnsureSphericalPivotForAdjuster",
                    BindingFlags.Public | BindingFlags.Static);
                if(ensureMethod != null)
                {
                    handledBySetup = true;
                    object[] args = { avatar, 0f, 0f };
                    try
                    {
                        object res = ensureMethod.Invoke(null, args);
                        if(res is bool ok && ok)
                        {
                            initialYawDeg = args[1] is float y ? y : 0f;
                            initialPitchDeg = args[2] is float p ? p : 0f;
                            ready = true;
                        }
                    }
                    catch { ready = false; }
                }
            }

            // Never fall back to reparenting when LilMCRPcssSetup.EnsureSphericalPivotForAdjuster
            // explicitly refused the upgrade (e.g. legacy Key Light animation curves or Prefab Instance).
            if(!ready && !handledBySetup)
            {
                ready = EnsurePcssSphericalPivotFallback(avatar, rig, light, out initialYawDeg, out initialPitchDeg);
            }

            if(!ready)
            {
                Debug.LogWarning("[lilMCR Light Adjuster] lilMCR_PCSS_Light could not be upgraded to Heading/Direction pivot (legacy animations or Prefab Instance); contact shadow direction will still work without reparenting the light.");
                return false;
            }

            headingTf = rig.Find("Heading");
            dirTf = headingTf != null ? headingTf.Find("Direction") : null;
            return headingTf != null && dirTf != null && light.transform.parent == dirTf;
        }

        private static float EffectiveControlDefault(Control c, float shadowYawDefault, float shadowPitchDefault)
        {
            if(c.Parameter == ShadowYawParam) return shadowYawDefault;
            if(c.Parameter == ShadowPitchParam) return shadowPitchDefault;
            return c.Default;
        }

        private static void DirectionToYawPitch(Vector3 direction, out float yawDeg, out float pitchDeg)
        {
            Vector3 d = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
            pitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg, -89f, 89f);
            float horizSq = d.x * d.x + d.z * d.z;
            yawDeg = horizSq > 1e-8f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : 0f;
        }

        private static void YawPitchToNormalizedParams(float yawDeg, float pitchDeg, out float yawNorm, out float pitchNorm)
        {
            yawNorm = Mathf.Clamp01((Mathf.Clamp(yawDeg, -180f, 180f) + 180f) / 360f);
            pitchNorm = Mathf.Clamp01((Mathf.Clamp(pitchDeg, -90f, 90f) + 90f) / 180f);
        }

        private static bool TryReadPcssRigYawPitch(GameObject avatar, out float yawDeg, out float pitchDeg)
        {
            yawDeg = 0f;
            pitchDeg = 0f;
            if(avatar == null) return false;
            Transform rig = MacaronContainer.FindPcssRig(avatar);
            if(rig == null || !rig.gameObject.activeSelf) return false;
            Light light = rig.GetComponentInChildren<Light>(true);
            if(light == null) return false;

            Transform headingTf = rig.Find("Heading");
            Transform dirTf = headingTf != null ? headingTf.Find("Direction") : null;
            if(headingTf != null && dirTf != null && light.transform.parent == dirTf)
            {
                yawDeg = -Mathf.DeltaAngle(0f, headingTf.localEulerAngles.y);
                pitchDeg = Mathf.Clamp(-Mathf.DeltaAngle(0f, dirTf.localEulerAngles.x), -89f, 89f);
                return true;
            }

            Vector3 centerWS = EstimateAvatarCenterWS(avatar);
            Vector3 vecWS = light.transform.position - centerWS;
            if(vecWS.sqrMagnitude < 1e-8f) return false;
            vecWS.Normalize();
            Transform root = avatar.transform;
            Vector3 d = new Vector3(Vector3.Dot(vecWS, -root.right), Vector3.Dot(vecWS, root.up), Vector3.Dot(vecWS, root.forward));
            DirectionToYawPitch(d, out yawDeg, out pitchDeg);
            return true;
        }

        /// <summary>
        /// Resolves the initial normalized [0..1] parameter defaults for Macaron/ShadowYaw and Macaron/ShadowPitch
        /// from the avatar's current state:
        ///   1. Enabled avatar-space Contact Shadow material direction (_MCR_ShadowEnable > 0.5 && _MCR_ShadowSpace == 0)
        ///   2. Active PCSS light rig direction (PCSS-only / non-avatar contact shadow)
        ///   3. Enabled world-space Contact Shadow direction: the shader reads the menu angles on the world axes for it
        ///   4. Any avatar-space lilMCR material direction
        ///   5. Shader fallback defaults (Yaw=0 -> 0.5, Pitch=45 -> 0.75)
        /// </summary>
        public static void ResolveShadowDirectionParamDefaults(GameObject avatar, List<Renderer> renderers, out float yawNorm, out float pitchNorm)
        {
            yawNorm = 0.5f;
            pitchNorm = 0.75f;
            if(avatar == null) return;

            var seen = new HashSet<Material>();
            var mats = new List<Material>();
            if(renderers != null)
            {
                foreach(Renderer r in renderers)
                {
                    if(r == null || r.sharedMaterials == null) continue;
                    foreach(Material m in r.sharedMaterials)
                    {
                        Material unwrapped = MacaronCore.UnwrapPreviewMaterial(m);
                        if(unwrapped != null && MacaronCore.IsMacaronMaterial(unwrapped) && seen.Add(unwrapped))
                            mats.Add(unwrapped);
                    }
                }
            }
            if(mats.Count == 0)
            {
                foreach(Material m in MacaronCore.CollectAvatarMaterials(avatar))
                {
                    if(m != null && MacaronCore.IsMacaronMaterial(m) && seen.Add(m))
                        mats.Add(m);
                }
            }

            // 1. Average enabled avatar-space contact shadow directions (handles uniform or subtly differing materials).
            Vector3 enabledSum = Vector3.zero;
            int enabledCount = 0;
            Vector3 anyAvatarSum = Vector3.zero;
            int anyAvatarCount = 0;
            Vector3 worldSum = Vector3.zero;
            for(int i = 0; i < mats.Count; i++)
            {
                Material m = mats[i];
                if(!m.HasProperty(MacaronCore.PropShadowDirection) || !m.HasProperty(MacaronCore.PropShadowSpace)) continue;
                int space = Mathf.RoundToInt(m.GetFloat(MacaronCore.PropShadowSpace));
                if(space == 1) continue;
                Vector4 v = m.GetVector(MacaronCore.PropShadowDirection);
                Vector3 d = new Vector3(v.x, v.y, v.z);
                if(d.sqrMagnitude < 1e-6f) continue;
                d.Normalize();

                bool shadowOn = (!m.HasProperty("_MCR_Active") || m.GetFloat("_MCR_Active") > 0.5f)
                    && m.HasProperty("_MCR_ShadowEnable") && m.GetFloat("_MCR_ShadowEnable") > 0.5f;
                if(space == 2)
                {
                    if(shadowOn) worldSum += d;
                    continue;
                }

                anyAvatarSum += d;
                anyAvatarCount++;
                if(shadowOn)
                {
                    enabledSum += d;
                    enabledCount++;
                }
            }

            if(enabledCount > 0 && enabledSum.sqrMagnitude > 1e-6f)
            {
                float yawDeg, pitchDeg;
                DirectionToYawPitch(enabledSum / enabledCount, out yawDeg, out pitchDeg);
                YawPitchToNormalizedParams(yawDeg, pitchDeg, out yawNorm, out pitchNorm);
                return;
            }

            // 2. PCSS-only or Contact Shadow disabled / non-avatar space: follow PCSS rig direction.
            float pcssYaw, pcssPitch;
            if(TryReadPcssRigYawPitch(avatar, out pcssYaw, out pcssPitch))
            {
                YawPitchToNormalizedParams(pcssYaw, pcssPitch, out yawNorm, out pitchNorm);
                return;
            }

            // 3. World-space Contact Shadow without a PCSS light.
            if(worldSum.sqrMagnitude > 1e-6f)
            {
                float yawDeg, pitchDeg;
                DirectionToYawPitch(worldSum, out yawDeg, out pitchDeg);
                YawPitchToNormalizedParams(yawDeg, pitchDeg, out yawNorm, out pitchNorm);
                return;
            }

            // 4. Fallback to any avatar-space material direction even if Contact Shadow is currently toggled off.
            if(anyAvatarCount > 0 && anyAvatarSum.sqrMagnitude > 1e-6f)
            {
                float yawDeg, pitchDeg;
                DirectionToYawPitch(anyAvatarSum / anyAvatarCount, out yawDeg, out pitchDeg);
                YawPitchToNormalizedParams(yawDeg, pitchDeg, out yawNorm, out pitchNorm);
            }
        }

        internal static void Dirty(Component c)
        {
            if(c == null) return;
            EditorUtility.SetDirty(c);
            if(PrefabUtility.IsPartOfPrefabInstance(c)) PrefabUtility.RecordPrefabInstancePropertyModifications(c);
        }

        private static bool UpdateMaShadowDirectionDefaults(Component parameters, float yawNorm, float pitchNorm, bool recordUndo)
        {
            if(parameters == null) return false;
            IList list = GetMember(parameters, "parameters") as IList;
            if(list == null || list.Count == 0) return false;

            bool changed = false;
            for(int i = 0; i < list.Count; i++)
            {
                object cfg = list[i];
                if(cfg == null) continue;
                string name = GetMember(cfg, "nameOrPrefix") as string;
                if(name != ShadowYawParam && name != ShadowPitchParam) continue;
                float target = name == ShadowYawParam ? yawNorm : pitchNorm;
                object curObj = GetMember(cfg, "defaultValue");
                float cur = curObj is float f ? f : float.NaN;
                // A zero MA value without the explicit flag inherits the animator default.
                object explicitDefault = GetMember(cfg, "hasExplicitDefaultValue");
                if(Mathf.Abs(cur - target) <= 1e-4f && !(explicitDefault is bool hasDefault && !hasDefault)) continue;

                if(!changed && recordUndo) Undo.RecordObject(parameters, "lilMCR Sync Shadow Direction Defaults");
                SetField(cfg, "defaultValue", target, false);
                SetField(cfg, "hasExplicitDefaultValue", true, false);
                list[i] = cfg;   // write boxed struct back into the List<ParameterConfig>
                changed = true;
            }
            if(changed && recordUndo) Dirty(parameters);
            return changed;
        }

        private static bool UpdateControllerShadowDirectionDefaults(AnimatorController ctrl, float yawNorm, float pitchNorm)
        {
            if(ctrl == null) return false;
            AnimatorControllerParameter[] ps = ctrl.parameters;
            if(ps == null || ps.Length == 0) return false;
            bool changed = false;
            for(int i = 0; i < ps.Length; i++)
            {
                if(ps[i] == null) continue;
                if(ps[i].name == ShadowYawParam && Mathf.Abs(ps[i].defaultFloat - yawNorm) > 1e-4f)
                {
                    ps[i].defaultFloat = yawNorm;
                    changed = true;
                }
                else if(ps[i].name == ShadowPitchParam && Mathf.Abs(ps[i].defaultFloat - pitchNorm) > 1e-4f)
                {
                    ps[i].defaultFloat = pitchNorm;
                    changed = true;
                }
            }
            if(changed) ctrl.parameters = ps;
            return changed;
        }

        private static bool ControllerHasShadowDirectionParams(AnimatorController ctrl)
        {
            if(ctrl == null || ctrl.parameters == null) return false;
            bool hasFix = false, hasYaw = false, hasPitch = false;
            foreach(AnimatorControllerParameter p in ctrl.parameters)
            {
                if(p == null) continue;
                if(p.name == ShadowFixParam) hasFix = true;
                else if(p.name == ShadowYawParam) hasYaw = true;
                else if(p.name == ShadowPitchParam) hasPitch = true;
            }
            return hasFix && hasYaw && hasPitch;
        }

        private static bool PcssInactiveCurveMatches(AnimatorController ctrl, string layerName, string path, string axis, float expectedAngle)
        {
            if(ctrl == null || ctrl.layers == null) return true;
            foreach(AnimatorControllerLayer lyr in ctrl.layers)
            {
                if(lyr == null || lyr.name != layerName || lyr.stateMachine == null) continue;
                foreach(ChildAnimatorState cs in lyr.stateMachine.states)
                {
                    if(cs.state == null || cs.state.name != "Active") continue;
                    AnimationClip active = cs.state.motion as AnimationClip;
                    if(active != null && HasStalePivotBinding(active, path)) return false;
                }
                foreach(ChildAnimatorState cs in lyr.stateMachine.states)
                {
                    if(cs.state == null || cs.state.name != "Inactive") continue;
                    AnimationClip clip = cs.state.motion as AnimationClip;
                    if(clip == null) return false;
                    foreach(EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
                    {
                        if(b.type == typeof(Transform) && b.path == path && b.propertyName == "localEulerAnglesRaw." + axis)
                        {
                            AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                            if(curve == null || curve.length == 0) return false;
                            return Mathf.Abs(Mathf.DeltaAngle(curve.Evaluate(0f), expectedAngle)) <= 0.05f;
                        }
                    }
                    return false;
                }
            }
            return false;
        }

        /// <summary>
        /// Syncs the Light Adjuster's Macaron/ShadowYaw and Macaron/ShadowPitch default values (MA Parameters +
        /// AnimatorController parameter defaults) to match the avatar's current material / PCSS shadow direction.
        /// Never modifies the PCSS light rig or its Inactive angle (Option A: independent PCSS vs Contact Shadow).
        /// </summary>
        public static bool SyncShadowDirectionDefaults(GameObject avatar, bool recordUndo = true)
        {
#if VRC_SDK_VRCSDK3
            if(!Available || avatar == null || EditorUtility.IsPersistent(avatar)) return false;
            Transform existing = FindAdjuster(avatar);
            if(existing == null) return false;

            Type tParams = MAType("ModularAvatarParameters");
            Type tMerge = MAType("ModularAvatarMergeAnimator");
            Component parameters = tParams != null ? existing.GetComponent(tParams) : null;
            Component merge = tMerge != null ? existing.GetComponent(tMerge) : null;
            AnimatorController ctrl = merge != null ? GetMember(merge, "animator") as AnimatorController : null;

            bool hasShadowInMa = false;
            if(parameters != null)
            {
                IList list = GetMember(parameters, "parameters") as IList;
                if(list != null)
                {
                    for(int i = 0; i < list.Count; i++)
                    {
                        string n = list[i] != null ? GetMember(list[i], "nameOrPrefix") as string : null;
                        if(n == ShadowYawParam || n == ShadowPitchParam) { hasShadowInMa = true; break; }
                    }
                }
            }
            bool hasShadowInCtrl = ControllerHasShadowDirectionParams(ctrl);
            if(!hasShadowInMa && !hasShadowInCtrl) return false;

            float yawNorm, pitchNorm;
            ResolveShadowDirectionParamDefaults(avatar, TargetRenderers(avatar), out yawNorm, out pitchNorm);

            bool changed = false;
            if(hasShadowInMa)
            {
                changed |= UpdateMaShadowDirectionDefaults(parameters, yawNorm, pitchNorm, recordUndo);
            }

            if(hasShadowInCtrl)
            {
                string ctrlPath = AssetDatabase.GetAssetPath(ctrl);
                if(!string.IsNullOrEmpty(ctrlPath)
                   && System.IO.Path.GetFileName(ctrlPath).StartsWith("MacaronLightAdjuster")
                   && IsGeneratedController(ctrl))
                {
                    // Check whether controller defaults actually differ before cloning a shared controller.
                    bool needsCtrlUpdate = false;
                    foreach(AnimatorControllerParameter p in ctrl.parameters)
                    {
                        if(p == null) continue;
                        if(p.name == ShadowYawParam && Mathf.Abs(p.defaultFloat - yawNorm) > 1e-4f) needsCtrlUpdate = true;
                        else if(p.name == ShadowPitchParam && Mathf.Abs(p.defaultFloat - pitchNorm) > 1e-4f) needsCtrlUpdate = true;
                    }
                    if(needsCtrlUpdate)
                    {
                        if(MacaronCore.IsAssetReferencedOutsideAvatar(ctrlPath, avatar))
                        {
                            string folder = MacaronCore.GeneratedDir + "/" + MacaronCore.SafeFileName(avatar.name);
                            MacaronCore.EnsureFolder(folder);
                            string copyPath = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + ControllerName);
                            if(!AssetDatabase.CopyAsset(ctrlPath, copyPath)) return changed;
                            AnimatorController cloned = AssetDatabase.LoadAssetAtPath<AnimatorController>(copyPath);
                            if(cloned == null) return changed;
                            if(recordUndo) Undo.RecordObject(merge, "lilMCR Sync Shadow Direction Defaults");
                            SetMember(merge, "animator", cloned, true);
                            Dirty(merge);
                            ctrl = cloned;
                            ctrlPath = copyPath;
                        }
                        if(recordUndo) Undo.RecordObject(ctrl, "lilMCR Sync Shadow Direction Defaults");
                        if(UpdateControllerShadowDirectionDefaults(ctrl, yawNorm, pitchNorm))
                        {
                            EditorUtility.SetDirty(ctrl);
                            MacaronCore.MarkAssetExclusiveForAvatar(ctrlPath, avatar);
                            changed = true;
                        }
                    }
                }
            }
            return changed;
#else
            return false;
#endif
        }

        /// <summary>
        /// Syncs ShadowDirection defaults for every open-scene avatar that uses any of the edited materials
        /// (for example when edited from Material Inspector or Batch Settings in Folder/Project mode).
        /// </summary>
        public static void SyncShadowDirectionDefaultsForMaterials(IEnumerable<Material> editedMaterials)
        {
#if VRC_SDK_VRCSDK3
            if(!Available || editedMaterials == null) return;
            var targetMats = new HashSet<Material>();
            foreach(Material m in editedMaterials)
            {
                Material unwrapped = MacaronCore.UnwrapPreviewMaterial(m);
                if(unwrapped != null && MacaronCore.IsMacaronMaterial(unwrapped)) targetMats.Add(unwrapped);
            }
            if(targetMats.Count == 0) return;

            var syncedAvatars = new HashSet<GameObject>();
            foreach(VRCAvatarDescriptor desc in UnityEngine.Object.FindObjectsOfType<VRCAvatarDescriptor>(true))
            {
                if(desc == null || EditorUtility.IsPersistent(desc.gameObject)) continue;
                GameObject avatar = desc.gameObject;
                if(syncedAvatars.Contains(avatar) || FindAdjuster(avatar) == null) continue;
                bool usesAny = false;
                foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
                {
                    if(r == null || r.sharedMaterials == null) continue;
                    foreach(Material sm in r.sharedMaterials)
                    {
                        if(targetMats.Contains(MacaronCore.UnwrapPreviewMaterial(sm))) { usesAny = true; break; }
                    }
                    if(usesAny) break;
                }
                if(usesAny)
                {
                    syncedAvatars.Add(avatar);
                    SyncShadowDirectionDefaults(avatar, true);
                }
            }
#endif
        }

        private static bool HasStalePivotBinding(AnimationClip clip, string path)
        {
            foreach(EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip))
                if(binding.type == typeof(Transform) && binding.path != path &&
                   binding.propertyName.StartsWith("localEulerAnglesRaw.", StringComparison.Ordinal)) return true;
            return false;
        }

        // Reparenting a rig changes both generated states. Preserve the authored timing and never edit a shared clip.
        private static AnimationClip RebindPivotClip(AnimationClip source, string path, Action<UnityEngine.Object> save)
        {
            AnimationClip copy = UnityEngine.Object.Instantiate(source);
            copy.name = source.name;
            foreach(EditorCurveBinding binding in AnimationUtility.GetCurveBindings(source))
            {
                if(binding.type != typeof(Transform) || binding.path == path ||
                   !binding.propertyName.StartsWith("localEulerAnglesRaw.", StringComparison.Ordinal)) continue;
                AnimationCurve curve = AnimationUtility.GetEditorCurve(source, binding);
                AnimationUtility.SetEditorCurve(copy, binding, null);
                EditorCurveBinding target = binding;
                target.path = path;
                AnimationUtility.SetEditorCurve(copy, target, curve);
            }
            save?.Invoke(copy);
            return copy;
        }

        private static AnimationClip CloneClipWithConstantEuler(AnimationClip src, string path, float x, float y, float z, Action<UnityEngine.Object> saveTempAsset)
        {
            AnimationClip clone = new AnimationClip { name = src != null ? src.name : "PCSS Inactive" };
            SetConstantEuler(clone, path, x, y, z);
            ConfigureNonLooping(clone);
            if(saveTempAsset != null) saveTempAsset(clone);
            return clone;
        }

        /// <summary>
        /// Non-destructive NDMF Resolving hook (runs before Modular Avatar merges parameters and FX controllers).
        /// Syncs Macaron/ShadowYaw &amp; Macaron/ShadowPitch defaults AND (if the PCSS rig was manually rotated in
        /// Scene View) updates PCSS Shadow Yaw/Pitch Inactive clips strictly on build-cloned components/assets
        /// via MacaronBuildClipUtility.CloneControllerStandalone, never mutating disk assets or Undo.
        /// </summary>
        public static bool SyncShadowDirectionForBuild(GameObject avatar, Func<UnityEngine.Object, bool> isTemporaryAsset, Action<UnityEngine.Object> saveTempAsset)
        {
#if VRC_SDK_VRCSDK3
            if(!Available || avatar == null) return false;
            Transform existing = FindAdjuster(avatar);
            if(existing == null) return false;

            Type tParams = MAType("ModularAvatarParameters");
            Type tMerge = MAType("ModularAvatarMergeAnimator");
            Component parameters = tParams != null ? existing.GetComponent(tParams) : null;
            Component merge = tMerge != null ? existing.GetComponent(tMerge) : null;
            AnimatorController ctrl = merge != null ? GetMember(merge, "animator") as AnimatorController : null;

            bool hasShadowInMa = false;
            if(parameters != null)
            {
                IList list = GetMember(parameters, "parameters") as IList;
                if(list != null)
                {
                    for(int i = 0; i < list.Count; i++)
                    {
                        string n = list[i] != null ? GetMember(list[i], "nameOrPrefix") as string : null;
                        if(n == ShadowYawParam || n == ShadowPitchParam) { hasShadowInMa = true; break; }
                    }
                }
            }
            bool hasShadowInCtrl = ControllerHasShadowDirectionParams(ctrl);
            if(!hasShadowInMa && !hasShadowInCtrl) return false;

            float yawNorm, pitchNorm;
            ResolveShadowDirectionParamDefaults(avatar, TargetRenderers(avatar), out yawNorm, out pitchNorm);

            bool changed = false;
            if(hasShadowInMa)
            {
                changed |= UpdateMaShadowDirectionDefaults(parameters, yawNorm, pitchNorm, false);
            }

            if(hasShadowInCtrl && IsGeneratedController(ctrl))
            {
                bool needsParamUpdate = false;
                foreach(AnimatorControllerParameter p in ctrl.parameters)
                {
                    if(p == null) continue;
                    if(p.name == ShadowYawParam && Mathf.Abs(p.defaultFloat - yawNorm) > 1e-4f) needsParamUpdate = true;
                    else if(p.name == ShadowPitchParam && Mathf.Abs(p.defaultFloat - pitchNorm) > 1e-4f) needsParamUpdate = true;
                }

                float pcssYaw, pcssPitch;
                bool hasPcssPivot = TryReadPcssRigYawPitch(avatar, out pcssYaw, out pcssPitch);
                Transform pcssRig = hasPcssPivot ? MacaronContainer.FindPcssRig(avatar) : null;
                Transform headingTf = pcssRig != null ? pcssRig.Find("Heading") : null;
                Transform dirTf = headingTf != null ? headingTf.Find("Direction") : null;
                bool hasPcssLayers = false;
                foreach(AnimatorControllerLayer lyr in ctrl.layers)
                {
                    if(lyr != null && (lyr.name == PcssShadowYawLayerName || lyr.name == PcssShadowPitchLayerName))
                    {
                        hasPcssLayers = true;
                        break;
                    }
                }
                string headingPath = headingTf != null ? AnimationUtility.CalculateTransformPath(headingTf, avatar.transform) : null;
                string dirPath = dirTf != null ? AnimationUtility.CalculateTransformPath(dirTf, avatar.transform) : null;
                bool needsPcssInactiveUpdate = hasPcssPivot && hasPcssLayers && headingTf != null && dirTf != null
                    && (!PcssInactiveCurveMatches(ctrl, PcssShadowYawLayerName, headingPath, "y", -pcssYaw)
                        || !PcssInactiveCurveMatches(ctrl, PcssShadowPitchLayerName, dirPath, "x", -pcssPitch));

                if(needsParamUpdate || needsPcssInactiveUpdate)
                {
                    bool alreadyTemp = isTemporaryAsset != null && isTemporaryAsset(ctrl);
                    AnimatorController targetCtrl = (AssetDatabase.Contains(ctrl) && !alreadyTemp)
                        ? MacaronBuildClipUtility.CloneControllerStandalone(ctrl, avatar, saveTempAsset)
                        : ctrl;

                    if(targetCtrl != null)
                    {
                        if(targetCtrl != ctrl)
                        {
                            SetMember(merge, "animator", targetCtrl, true);
                        }
                        if(needsParamUpdate)
                        {
                            UpdateControllerShadowDirectionDefaults(targetCtrl, yawNorm, pitchNorm);
                        }
                        if(needsPcssInactiveUpdate)
                        {
                            AnimatorControllerLayer[] layers = targetCtrl.layers;
                            for(int i = 0; i < layers.Length; i++)
                            {
                                AnimatorControllerLayer lyr = layers[i];
                                if(lyr == null || lyr.stateMachine == null) continue;
                                if(lyr.name != PcssShadowYawLayerName && lyr.name != PcssShadowPitchLayerName) continue;
                                foreach(ChildAnimatorState cs in lyr.stateMachine.states)
                                {
                                    if(cs.state == null) continue;
                                    AnimationClip origClip = cs.state.motion as AnimationClip;
                                    if(cs.state.name == "Active" && origClip != null)
                                    {
                                        string path = lyr.name == PcssShadowYawLayerName ? headingPath : dirPath;
                                        if(HasStalePivotBinding(origClip, path))
                                            cs.state.motion = RebindPivotClip(origClip, path, saveTempAsset);
                                    }
                                    if(cs.state.name != "Inactive") continue;
                                    if(lyr.name == PcssShadowYawLayerName)
                                        cs.state.motion = CloneClipWithConstantEuler(origClip, headingPath, 0f, -pcssYaw, 0f, saveTempAsset);
                                    else
                                        cs.state.motion = CloneClipWithConstantEuler(origClip, dirPath, -pcssPitch, 0f, 0f, saveTempAsset);
                                }
                            }
                            targetCtrl.layers = layers;
                        }
                        changed = true;
                    }
                }
            }
            return changed;
#else
            return false;
#endif
        }

        private static bool EnsurePcssSphericalPivotFallback(
            GameObject avatar,
            Transform rig,
            Light light,
            out float initialYawDeg,
            out float initialPitchDeg)
        {
            initialYawDeg = 0f;
            initialPitchDeg = 0f;
            Transform headingTf = rig.Find("Heading");
            Transform dirTf = headingTf != null ? headingTf.Find("Direction") : null;
            if(headingTf != null && dirTf != null && light.transform.parent == dirTf)
            {
                initialYawDeg = -Mathf.DeltaAngle(0f, headingTf.localEulerAngles.y);
                initialPitchDeg = Mathf.Clamp(-Mathf.DeltaAngle(0f, dirTf.localEulerAngles.x), -89f, 89f);
                return true;
            }

            if(!MacaronContainer.CanRestructure(light.gameObject)) return false;

            Transform root = avatar.transform;
            Vector3 centerWS = EstimateAvatarCenterWS(avatar);
            Vector3 vecWS = light.transform.position - centerWS;
            float distance = vecWS.magnitude;
            if(distance < 1e-4f) return false;

            Vector3 dirWS = vecWS / distance;
            Vector3 d = new Vector3(Vector3.Dot(dirWS, -root.right), Vector3.Dot(dirWS, root.up), Vector3.Dot(dirWS, root.forward));
            if(d.sqrMagnitude > 1e-6f) d.Normalize(); else d = Vector3.forward;
            initialPitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg, -89f, 89f);
            float horizSq = d.x * d.x + d.z * d.z;
            initialYawDeg = horizSq > 1e-8f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : 0f;

            if(headingTf == null)
            {
                GameObject hGo = new GameObject("Heading");
                Undo.RegisterCreatedObjectUndo(hGo, "lilMCR PCSS Spherical Pivot");
                Undo.SetTransformParent(hGo.transform, rig, false, "lilMCR PCSS Spherical Pivot");
                headingTf = hGo.transform;
            }
            if(dirTf == null)
            {
                GameObject dGo = new GameObject("Direction");
                Undo.RegisterCreatedObjectUndo(dGo, "lilMCR PCSS Spherical Pivot");
                Undo.SetTransformParent(dGo.transform, headingTf, false, "lilMCR PCSS Spherical Pivot");
                dirTf = dGo.transform;
            }
            if(light.transform.parent != dirTf)
            {
                Undo.SetTransformParent(light.transform, dirTf, false, "lilMCR PCSS Spherical Pivot");
            }

            Undo.RecordObject(rig, "lilMCR PCSS Spherical Pivot");
            Undo.RecordObject(headingTf, "lilMCR PCSS Spherical Pivot");
            Undo.RecordObject(dirTf, "lilMCR PCSS Spherical Pivot");
            Undo.RecordObject(light.transform, "lilMCR PCSS Spherical Pivot");

            rig.localPosition = rig.parent != null ? rig.parent.InverseTransformPoint(centerWS) : centerWS;
            rig.rotation = root.rotation;
            rig.localScale = Vector3.one;
            headingTf.gameObject.SetActive(true);
            headingTf.localPosition = Vector3.zero;
            headingTf.localRotation = Quaternion.Euler(0f, -initialYawDeg, 0f);
            headingTf.localScale = Vector3.one;
            dirTf.gameObject.SetActive(true);
            dirTf.localPosition = Vector3.zero;
            dirTf.localRotation = Quaternion.Euler(-initialPitchDeg, 0f, 0f);
            dirTf.localScale = Vector3.one;

            Matrix4x4 rigMat = rig.localToWorldMatrix;
            float rigScale = Mathf.Max((rigMat.GetColumn(0).magnitude + rigMat.GetColumn(1).magnitude + rigMat.GetColumn(2).magnitude) / 3f, 1e-4f);
            light.transform.localPosition = new Vector3(0f, 0f, distance / rigScale);
            light.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            light.transform.localScale = Vector3.one;

            EditorUtility.SetDirty(rig);
            EditorUtility.SetDirty(headingTf);
            EditorUtility.SetDirty(dirTf);
            EditorUtility.SetDirty(light.transform);
            return true;
        }

        private static Vector3 EstimateAvatarCenterWS(GameObject avatar)
        {
            Animator animator = avatar.GetComponent<Animator>();
            if(animator != null && animator.isHuman)
            {
                Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                if(chest == null) chest = animator.GetBoneTransform(HumanBodyBones.Spine);
                if(chest != null) return chest.position;
            }
            bool has = false;
            Bounds b = new Bounds(avatar.transform.position + Vector3.up * 0.8f, Vector3.one);
            List<Renderer> rs = TargetRenderers(avatar);
            if(rs.Count == 0) rs = MacaronCore.AvatarRenderers(avatar);
            foreach(Renderer r in rs)
            {
                if(r == null) continue;
                if(!has) { b = r.bounds; has = true; }
                else b.Encapsulate(r.bounds);
            }
            return b.center;
        }

        private static void SetConstantEuler(AnimationClip clip, string path, float x, float y, float z)
        {
            const float endTime = 1f / 60f;
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "localEulerAnglesRaw.x"), AnimationCurve.Constant(0f, endTime, x));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "localEulerAnglesRaw.y"), AnimationCurve.Constant(0f, endTime, y));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "localEulerAnglesRaw.z"), AnimationCurve.Constant(0f, endTime, z));
        }

        private static void ConfigureNonLooping(AnimationClip clip)
        {
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
        }

        private static void AddPcssShadowDirectionAxisLayer(
            AnimatorController controller,
            string layerName,
            string clipPrefix,
            string transformPath,
            string axis,
            float inactiveAngle,
            AnimationCurve activeCurve,
            string motionTimeParam,
            bool hasActive)
        {
            controller.AddLayer(layerName);
            AnimatorControllerLayer[] ls = controller.layers;
            int index = ls.Length - 1;
            ls[index].defaultWeight = 1f;
            AnimatorStateMachine sm = ls[index].stateMachine;

            AnimationClip inactiveClip = new AnimationClip { name = clipPrefix + " Inactive" };
            SetConstantEuler(
                inactiveClip,
                transformPath,
                axis == "x" ? inactiveAngle : 0f,
                axis == "y" ? inactiveAngle : 0f,
                axis == "z" ? inactiveAngle : 0f);
            ConfigureNonLooping(inactiveClip);
            AssetDatabase.AddObjectToAsset(inactiveClip, controller);

            AnimationClip activeClip = new AnimationClip { name = clipPrefix + " Active" };
            SetWorldShadowEuler(activeClip, transformPath, axis, activeCurve);
            ConfigureNonLooping(activeClip);
            AssetDatabase.AddObjectToAsset(activeClip, controller);

            AnimatorState inactive = sm.AddState("Inactive");
            inactive.motion = inactiveClip;
            inactive.writeDefaultValues = false;
            inactive.timeParameterActive = false;
            inactive.timeParameter = "";

            AnimatorState active = sm.AddState("Active");
            active.motion = activeClip;
            active.writeDefaultValues = false;
            active.timeParameterActive = true;
            active.timeParameter = motionTimeParam;

            sm.defaultState = inactive;

            AnimatorStateTransition toActive = inactive.AddTransition(active);
            toActive.hasExitTime = false;
            toActive.duration = 0f;
            toActive.AddCondition(AnimatorConditionMode.Greater, 0.01f, ShadowFixParam);
            if(hasActive) toActive.AddCondition(AnimatorConditionMode.If, 0f, ActiveParam);

            AnimatorStateTransition toInactiveFix = active.AddTransition(inactive);
            toInactiveFix.hasExitTime = false;
            toInactiveFix.duration = 0f;
            // Less is strict. Use the next float above 0.01f to include the exact cutoff.
            toInactiveFix.AddCondition(AnimatorConditionMode.Less, 0.010000001f, ShadowFixParam);

            if(hasActive)
            {
                AnimatorStateTransition toInactiveMaster = active.AddTransition(inactive);
                toInactiveMaster.hasExitTime = false;
                toInactiveMaster.duration = 0f;
                toInactiveMaster.AddCondition(AnimatorConditionMode.IfNot, 0f, ActiveParam);
            }

            controller.layers = ls;
        }

        // Drives the PCSS spherical pivot (Heading yaw + Direction pitch) when ShadowDirection is enabled and
        // lilMCR_PCSS_Light is present. When inactive (ShadowFix <= 0.01 or Active == false), holds the light's
        // initial Editor (yaw, pitch) so turning the override off returns seamlessly with Write Defaults = false.
        private static void AddPcssShadowDirectionLayers(AnimatorController controller, Transform avatarRoot, bool hasActive)
        {
            if(controller == null || avatarRoot == null) return;
            Transform headingTf, dirTf;
            float initialYawDeg, initialPitchDeg;
            if(!EnsurePcssSphericalPivot(avatarRoot.gameObject, out headingTf, out dirTf, out initialYawDeg, out initialPitchDeg))
                return;

            string headingPath = AnimationUtility.CalculateTransformPath(headingTf, avatarRoot);
            string dirPath = AnimationUtility.CalculateTransformPath(dirTf, avatarRoot);

            // Yaw: ShadowYaw [0..1] -> shader yaw [-180..+180] -> Heading.localEulerAnglesRaw.y [+180..-180].
            // Intermediate keys every 45 deg preserve the full 360-degree revolution under quaternion conversion.
            AnimationCurve yawCurve = new AnimationCurve();
            for(int k = 0; k <= 8; k++)
            {
                yawCurve.AddKey(new Keyframe(k / 8f, 180f - 45f * k, -360f, -360f));
            }
            for(int k = 0; k < yawCurve.length; k++)
            {
                AnimationUtility.SetKeyLeftTangentMode(yawCurve, k, AnimationUtility.TangentMode.Linear);
                AnimationUtility.SetKeyRightTangentMode(yawCurve, k, AnimationUtility.TangentMode.Linear);
            }

            // Pitch: ShadowPitch [0..1] -> shader clamp(lerp(-90, 90, t), -89, 89) -> Direction.localEulerAnglesRaw.x [+89..-89].
            // Clamped-linear knees at 1/180 and 179/180 match shader clamp(-89, 89) exactly across all t in [0..1].
            AnimationCurve pitchCurve = new AnimationCurve(
                new Keyframe(0f, 89f, 0f, 0f),
                new Keyframe(1f / 180f, 89f, 0f, -180f),
                new Keyframe(0.5f, 0f, -180f, -180f),
                new Keyframe(179f / 180f, -89f, -180f, 0f),
                new Keyframe(1f, -89f, 0f, 0f));
            for(int k = 0; k < pitchCurve.length; k++)
            {
                AnimationUtility.SetKeyLeftTangentMode(pitchCurve, k, AnimationUtility.TangentMode.Linear);
                AnimationUtility.SetKeyRightTangentMode(pitchCurve, k, AnimationUtility.TangentMode.Linear);
            }

            AddPcssShadowDirectionAxisLayer(
                controller,
                PcssShadowYawLayerName,
                "PCSS Shadow Yaw",
                headingPath,
                "y",
                -initialYawDeg,
                yawCurve,
                ShadowYawParam,
                hasActive);

            AddPcssShadowDirectionAxisLayer(
                controller,
                PcssShadowPitchLayerName,
                "PCSS Shadow Pitch",
                dirPath,
                "x",
                -initialPitchDeg,
                pitchCurve,
                ShadowPitchParam,
                hasActive);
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
            MacaronControllerHistory.ApplyPending();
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

            MacaronControllerHistory.BeforeRebuild(ctrl);
            string layersBefore = ManagedLayerSignature(ctrl);
            Undo.ClearUndo(ctrl);
            AnimatorControllerLayer[] ls = ctrl.layers;
            for(int i = ls.Length - 1; i >= 0; i--)
            {
                if(!IsManagedLayer(ls[i].name)) continue;
                var sm = ls[i].stateMachine;
                List<UnityEngine.Object> ownedSubAssets = CollectOwnedLayerSubAssets(sm, ctrlPath);
                ArrayUtility.RemoveAt(ref ls, i);   // RemoveLayer would leave an undo step that changes nothing
                ctrl.layers = ls;
                foreach(UnityEngine.Object sub in ownedSubAssets)
                {
                    if(sub != null && sub != ctrl) RemoveSubAsset(sub, ctrl);
                }
            }

            bool hasActive = false;
            bool hasLocalOnly = false;
            bool hasShadowFix = false;
            bool hasShadowYaw = false;
            bool hasShadowPitch = false;
            bool hasShadowLock = false;
            foreach(AnimatorControllerParameter p in ctrl.parameters)
            {
                if(p.name == "Macaron/Active") hasActive = true;
                else if(p.name == "Macaron/LocalOnly") hasLocalOnly = true;
                else if(p.name == ShadowFixParam) hasShadowFix = true;
                else if(p.name == ShadowYawParam) hasShadowYaw = true;
                else if(p.name == ShadowPitchParam) hasShadowPitch = true;
                else if(p.name == ShadowLockParam) hasShadowLock = true;
            }
            // Upgrade PCSS spherical pivot (and add PCSS direction layers) BEFORE AddDepthLightLayer so Key Light's
            // dynamic path in Macaron PCSS Light / Depth Light always reflects Heading/Direction/Key Light.
            if(hasShadowFix && hasShadowYaw && hasShadowPitch)
            {
                AddPcssShadowDirectionLayers(ctrl, avatar.transform, hasActive);
                float yawNorm, pitchNorm;
                ResolveShadowDirectionParamDefaults(avatar, TargetRenderers(avatar), out yawNorm, out pitchNorm);
                UpdateControllerShadowDirectionDefaults(ctrl, yawNorm, pitchNorm);
                Type tParams = MAType("ModularAvatarParameters");
                Component parameters = tParams != null ? existing.GetComponent(tParams) : null;
                UpdateMaShadowDirectionDefaults(parameters, yawNorm, pitchNorm, true);
            }
            if(hasShadowLock) MacaronShadowLock.AddFreezeLayer(ctrl, avatar.transform, TargetRenderers(avatar));
            AddDepthLightLayer(ctrl, avatar.transform, TargetRenderers(avatar), hasActive, hasLocalOnly);
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            // A light that was added or removed takes its layers with it on Undo / Redo. The same lights again (a new
            // direction: the build writes its angles) are no step of their own.
            if(ManagedLayerSignature(ctrl) != layersBefore) MacaronControllerHistory.AfterRebuild(ctrlPath, merge, "Macaron Light Adjuster Sync");
            else MacaronControllerHistory.AfterEdit(ctrlPath);
            MacaronCore.MarkAssetExclusiveForAvatar(ctrlPath, avatar);
#endif
        }

        private static bool IsManagedLayer(string name)
        {
            return name == DepthLightLayerName || name == PcssLightLayerName
                || name == PcssShadowYawLayerName || name == PcssShadowPitchLayerName || name == ShadowLockLayerName;
        }

        // Which lights the managed layers drive and how many transitions they have, without the animated values.
        private static string ManagedLayerSignature(AnimatorController controller)
        {
            var s = new System.Text.StringBuilder();
            foreach(AnimatorControllerLayer l in controller.layers)
            {
                if(!IsManagedLayer(l.name) || l.stateMachine == null) continue;
                s.Append('\n').Append(l.name);
                foreach(ChildAnimatorState cs in l.stateMachine.states)
                {
                    if(cs.state == null) continue;
                    s.Append('|').Append(cs.state.transitions.Length);
                    AnimationClip clip = cs.state.motion as AnimationClip;
                    if(clip == null) continue;
                    foreach(EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip)) s.Append(';').Append(b.path);
                }
            }
            return s.ToString();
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

        private static AnimatorController BuildController(
            Transform avatarRoot,
            List<Renderer> renderers,
            Control[] controls,
            string path,
            AnimatorController reuse,
            bool uzumore,
            float shadowYawDefault = 0.5f,
            float shadowPitchDefault = 0.75f)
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
                float defVal = EffectiveControlDefault(controls[i], shadowYawDefault, shadowPitchDefault);
                ps[i] = new AnimatorControllerParameter
                {
                    name = controls[i].Parameter,
                    type = controls[i].Toggle ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Float,
                    defaultBool = defVal > 0.5f,
                    defaultFloat = defVal,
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

            bool hasActive = false;
            bool hasShadowFix = false;
            bool hasShadowYaw = false;
            bool hasShadowPitch = false;
            foreach(Control c in controls)
            {
                if(c.Parameter == ActiveParam) hasActive = true;
                else if(c.Parameter == ShadowFixParam) hasShadowFix = true;
                else if(c.Parameter == ShadowYawParam) hasShadowYaw = true;
                else if(c.Parameter == ShadowPitchParam) hasShadowPitch = true;
            }

            // PCSS physical light direction linkage (also ensures Heading/Direction pivot BEFORE Depth/PCSS Light
            // on/off layer captures Key Light's transform path).
            if(hasShadowFix && hasShadowYaw && hasShadowPitch)
            {
                AddPcssShadowDirectionLayers(controller, avatarRoot, hasActive);
            }
#if VRC_SDK_VRCSDK3
            if(Array.Exists(controls, c => c.Parameter == ShadowLockParam))
            {
                MacaronShadowLock.AddMeasureLayers(controller, avatarRoot, renderers);
                MacaronShadowLock.AddFreezeLayer(controller, avatarRoot, renderers);
            }
#endif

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
