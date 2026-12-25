#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Rendering;
#if VRC_SDK_VRCSDK3
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.Dynamics;
#endif

namespace liltoon_MCR
{
    // Editor-only authoring tool. The generated objects use only Unity / VRChat components (and Modular Avatar for the menu).
    public class MacaronWorldShadow : EditorWindow
    {
        public const string ObjectName = MacaronContainer.WorldShadowName;
        public const string CapturePath = "Heading/Direction/Capture";
        public const string ProjectionPath = "Heading/Direction/Projection";
        // VRChat places the name plate and the chat box above the renderer bounds it measures while the avatar loads, inactive
        // objects included. The projection volume is far taller than the avatar, so its mesh is stored VolumeScale times
        // smaller and rests in the middle of the avatar; Direction.anim gives it its real size and place RevealDelay seconds
        // after loading. The rest scale stays 1, so the volume is small whether or not the scale is measured. A power of two
        // keeps the shader's positions exact.
        public const float VolumeScale = 1024f;
        public const float RevealDelay = 2f;
        GameObject avatar;
        List<MacaronContainer.LegacyObjectInfo> legacyRootObjects = new List<MacaronContainer.LegacyObjectInfo>();
        bool legacyDirty = true;
        public const int DefaultResolution = 1024;
        int resolution = DefaultResolution;
        [SerializeField] int directionSource;
        float strength = 0.4f, softness = 1.5f;
        Color tint = new Color(0.35f,0.38f,0.43f,1);
        string status;
        MessageType statusType;
        Vector2 scroll;
        bool showMaintenance;
        ML.Language statusLanguage;

        // ---- lilMCR PCSS dependency ------------------------------------------------------------
        // World Shadow only works on avatars that use lilMCR PCSS. PCSS is an optional add-on, so it is
        // looked up by reflection (no assembly reference): removing the PCSS folder stays safe.
        const string PcssSetupType = "lilMCR.PCSS.LilMCRPcssSetup, lilMCR.PCSS.Editor";
        const string PcssWindowType = "lilMCR.PCSS.LilMCRPcssWindow, lilMCR.PCSS.Editor";

        // Looked up once per script reload (importing or removing the add-on also reloads scripts).
        static bool pcssLookedUp;
        static Type pcssSetup;
        static System.Reflection.MethodInfo pcssIsPcss;
        static void LookUpPcss()
        {
            if(pcssLookedUp) return;
            pcssLookedUp = true;
            pcssSetup = Type.GetType(PcssSetupType);
            pcssIsPcss = pcssSetup == null ? null : pcssSetup.GetMethod("IsPcss", new[] { typeof(Material) });
        }

        /// <summary>True when the lilMCR PCSS add-on is imported in the project.</summary>
        public static bool PcssInstalled { get { LookUpPcss(); return pcssSetup != null; } }

        /// <summary>True when the avatar has at least one material switched to lilMCR PCSS.</summary>
        public static bool HasPcss(GameObject avatar)
        {
            if(avatar == null) return false;
            LookUpPcss();
            var isPcss = pcssIsPcss;
            if(isPcss == null) return false;
            var previous = MacaronContainer.FindWorldShadow(avatar);
            foreach(var r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(previous != null && r.transform.IsChildOf(previous)) continue;
                foreach(var m in r.sharedMaterials)
                    if(m != null && (bool)isPcss.Invoke(null, new object[] { m })) return true;
            }
            return false;
        }

        static void OpenPcssSetup()
        {
            var type = Type.GetType(PcssWindowType);
            var open = type == null ? null : type.GetMethod("Open", Type.EmptyTypes);
            if(open != null) open.Invoke(null, null);
        }

        // Greys out the menu entry while the lilMCR PCSS add-on is not imported.
        [MenuItem("Macaron/World Shadow ワールド影", true)]
        static bool OpenValidate() { return PcssInstalled; }

        [MenuItem("Macaron/World Shadow ワールド影", false, 10)]
        public static void Open()
        {
            if(!PcssInstalled)
            {
                EditorUtility.DisplayDialog(ML.T("lilMCR 世界落影"), ML.T("世界落影需要 lilMCR PCSS。請先匯入 lilMCR_PCSS 資料夾。"), "OK");
                return;
            }
            var w = GetWindow<MacaronWorldShadow>();
            // Unity keeps an EditorWindow's fields (including private ones) across script reloads and layouts, so a
            // window opened before still holds its old value: every open from the menu starts at the default quality.
            w.resolution = DefaultResolution;
            w.titleContent = new GUIContent(ML.T("lilMCR 世界落影"));
            w.minSize = new Vector2(420f, 500f);
            var selected = Selection.activeGameObject;
            if(selected != null)
            {
                var root = MacaronCore.FindAvatarRoot(selected.transform);
                w.avatar = root != null ? root.gameObject : selected;
            }
            w.legacyDirty = true;
        }

        public static void OpenFor(GameObject target)
        {
            Open();
            if(!PcssInstalled) return;
            var w = GetWindow<MacaronWorldShadow>();
            w.avatar = target;
            w.legacyDirty = true;
        }

        void OnHierarchyChange() { legacyDirty = true; Repaint(); }
        void OnFocus() { legacyDirty = true; }

        void OnGUI()
        {
            if(statusLanguage != ML.Current) { status = null; statusLanguage = ML.Current; }
            MacaronGUI.Banner(ML.T("lilMCR 世界落影"), ML.T("預設使用 lilMCR 光照方向，可改為沿用材質方向。PC 支援本地與遠端投影。"));
            if(ML.LanguagePopup()) status = null;
            titleContent.text = ML.T("lilMCR 世界落影");
            scroll = EditorGUILayout.BeginScrollView(scroll);
            MacaronGUI.Step(1, ML.T("選擇角色"));
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                avatar = (GameObject)EditorGUILayout.ObjectField(ML.T("角色"), avatar, typeof(GameObject), true);
                if(EditorGUI.EndChangeCheck()) { status = null; legacyDirty = true; }
                if(avatar == null)
                    EditorGUILayout.LabelField(ML.T("從 Hierarchy 拖曳角色到上方欄位。"), EditorStyles.wordWrappedMiniLabel);
                else if(EditorUtility.IsPersistent(avatar))
                    EditorGUILayout.HelpBox(ML.T("請放入場景（Hierarchy）中的角色，而不是 Project 裡的 Prefab。"), MessageType.Warning);
                else
                {
                    if(legacyDirty)
                    {
                        legacyRootObjects = MacaronContainer.FindLegacyRootObjects(avatar);
                        legacyDirty = false;
                    }
                    if(legacyRootObjects.Count > 0)
                    {
                        EditorGUILayout.HelpBox(ML.F("偵測到 {0} 個舊版根目錄物件，可整合至單一 lilMCR/ 資料夾（不影響既有功能）。", legacyRootObjects.Count), MessageType.Info);
                        if(GUILayout.Button(ML.T("整理舊版物件至 lilMCR/ 資料夾"), EditorStyles.miniButton, GUILayout.Height(22f)))
                        {
                            var mr = MacaronContainer.MigrateLegacyObjects(avatar, true);
                            if(!mr.Cancelled && !string.IsNullOrEmpty(mr.Summary))
                            {
                                status = mr.Summary;
                                statusType = mr.SkippedPrefabCount > 0 ? MessageType.Warning : MessageType.Info;
                                legacyDirty = true;
                            }
                        }
                    }
                }
            }

            bool pcssInstalled = PcssInstalled;
            bool pcssReady = pcssInstalled && avatar != null && !EditorUtility.IsPersistent(avatar) && HasPcss(avatar);
            if(!pcssInstalled)
                EditorGUILayout.HelpBox(ML.T("世界落影需要 lilMCR PCSS。請先匯入 lilMCR_PCSS 資料夾。"), MessageType.Error);
            else if(avatar != null && !EditorUtility.IsPersistent(avatar) && !pcssReady)
            {
                EditorGUILayout.HelpBox(ML.T("此角色尚未套用 lilMCR PCSS。請先用 lilMCR PCSS 設定套用後，再建立世界落影。"), MessageType.Warning);
                if(GUILayout.Button(ML.T("開啟 lilMCR PCSS 設定"), GUILayout.Height(26f))) OpenPcssSetup();
            }
            else if(pcssReady && MacaronPrereqCache.IsDepthLocked(MacaronPrereqCache.GetDepthStatus(avatar)))
            {
                EditorGUILayout.HelpBox(ML.T("此角色目前沒有深度光源（僅 PCSS 模式）；建立世界落影時會自動加入 lilMCR_DepthSource（+1 盞 Directional Light）。"), MessageType.Info);
            }

            GUILayout.Space(8f);
            MacaronGUI.Step(2, ML.T("世界落影設定"));
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                directionSource = EditorGUILayout.Popup(ML.T("方向來源"), directionSource, ML.TA(new[] { "lilMCR 預設光向（45°）", "沿用材質接觸陰影方向" }));
                resolution = EditorGUILayout.IntPopup(ML.T("品質"), resolution, ML.TA(new[] {"輕量 512", "標準 1024", "精細 2048"}), new[] {512,1024,2048});
                strength = EditorGUILayout.Slider(ML.T("強度"), strength, 0, 1);
                softness = EditorGUILayout.Slider(ML.T("柔度"), softness, 0, 6);
                tint = EditorGUILayout.ColorField(ML.T("陰影透射色"), tint);
            }

            GUILayout.Space(8f);
            MacaronGUI.Step(3, ML.T("建立 / 更新"));
            using(new EditorGUI.DisabledScope(avatar == null || EditorUtility.IsPersistent(avatar)))
            {
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    string createTip = ML.T("遊戲內選單可調整固定／跟隨角色、360° 方向與陰影長短。變更語言後請重新建立／更新，套用遊戲內選單文字。");
                    // Shown, not only a tooltip: other players do not see the shadow without it.
                    EditorGUILayout.LabelField(ML.T("遠端顯示需要對方保留你的攝影機（好友或 Show Avatar）。請使用更新後的 lilMCR／PCSS；其他角色擋住捕捉視線時，影子可能有缺口。"), EditorStyles.wordWrappedMiniLabel);
                    GUILayout.Space(2f);
                    bool create;
                    using(new EditorGUI.DisabledScope(!pcssReady))
                        create = MacaronGUI.BigButton(new GUIContent(ML.T("建立 / 更新"), createTip), 36f);
                    if(create)
                    {
                        try
                        {
                            Vector3 direction; int space;
                            if(directionSource == 0) { direction = DefaultLightDirection(); space = 0; }
                            else ReadDirection(avatar, out direction, out space);
                            status = Generate(avatar, MacaronCore.GeneratedDir + "/" + MacaronCore.SafeFileName(avatar.name), space, direction, resolution, strength, softness, tint);
                            statusType = MessageType.Info;
                        }
                        catch(Exception e) { status = e.Message; statusType = MessageType.Error; Debug.LogException(e); }
                    }
                    if(!string.IsNullOrEmpty(status))
                    {
                        GUILayout.Space(4f);
                        EditorGUILayout.HelpBox(status, statusType);
                    }
                }

                GUILayout.Space(8f);
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    showMaintenance = MacaronGUI.InsetFoldout(showMaintenance, ML.T("維護與移除"));
                    if(showMaintenance)
                    {
                        GUILayout.Space(2f);
                        if(GUILayout.Button(ML.T("修復角色接收 / 共用深度光（保留投影設定）")))
                        {
                            try { status = RepairExisting(avatar); statusType = MessageType.Info; }
                            catch(Exception e) { status = e.Message; statusType = MessageType.Error; Debug.LogException(e); }
                        }
                        GUILayout.Space(4f);
                        if(GUILayout.Button(ML.T("移除世界落影")))
                        {
                            var old = MacaronContainer.FindWorldShadow(avatar);
                            if(old != null && !MacaronContainer.CanRestructure(old.gameObject))
                            {
                                status = ML.T("世界落影物件屬於 Prefab 內部結構，請在 Prefab 模式（Prefab Stage）中移除。");
                                statusType = MessageType.Warning;
                            }
                            else
                            {
                                Undo.IncrementCurrentGroup();
                                int group = Undo.GetCurrentGroup();
                                if(old != null)
                                {
                                    Undo.DestroyObjectImmediate(old.gameObject);
                                    MacaronLightAdjuster.CleanupRootMenuIfEmpty(avatar);
                                }
                                int skippedShared = ClearCaptureKeys(avatar);
                                Undo.CollapseUndoOperations(group);
                                legacyDirty = true;
                                status = skippedShared > 0
                                    ? ML.F("已移除場景物件，產生的資產保留。有 {0} 個材質仍被其他角色共用，未清除其投影資料。", skippedShared)
                                    : ML.T("已移除場景物件，產生的資產保留。");
                                statusType = MessageType.Info;
                            }
                        }
                    }
                }
            }
            EditorGUILayout.EndScrollView();
        }

        // Without the module nothing captures: drop the capture keys on avatar-exclusive materials so their capture pass
        // turns off again. Shared materials referenced by another avatar / prefab keep their keys untouched.
        static int ClearCaptureKeys(GameObject avatar)
        {
            var candidates = new List<Material>();
            var candidatePaths = new HashSet<string>(StringComparer.Ordinal);
            foreach(Material m in MacaronCore.CollectAvatarMaterials(avatar))
            {
                if(m == null || !m.HasProperty("_MCR_WorldCapture") || m.GetVector("_MCR_WorldCapture") == Vector4.zero) continue;
                candidates.Add(m);
                string path = AssetDatabase.GetAssetPath(m);
                if(!string.IsNullOrEmpty(path)) candidatePaths.Add(path);
            }
            if(candidates.Count == 0) return 0;

            HashSet<string> externalPaths = candidatePaths.Count > 0
                ? MacaronCore.FindExternallyReferencedAssets(avatar, candidatePaths)
                : new HashSet<string>(StringComparer.Ordinal);

            int cleared = 0;
            int skippedShared = 0;
            foreach(Material m in candidates)
            {
                string path = AssetDatabase.GetAssetPath(m);
                if(!string.IsNullOrEmpty(path) && externalPaths.Contains(path))
                {
                    skippedShared++;
                    continue;
                }
                Undo.RecordObject(m, "Macaron Remove World Shadow");
                m.SetVector("_MCR_WorldCapture", Vector4.zero);
                MacaronCore.SyncCapturePass(m);
                EditorUtility.SetDirty(m);
                cleared++;
            }
            if(cleared > 0) AssetDatabase.SaveAssets();
            return skippedShared;
        }

        public static string RepairExisting(GameObject avatar)
        {
            var module=MacaronContainer.FindWorldShadow(avatar);
            if(module==null) throw new InvalidOperationException(ML.T("角色尚未建立世界落影，請使用建立 / 更新。"));
            var projection=FindProjection(module);
            var renderer=projection == null ? null : projection.GetComponent<Renderer>();
            if(renderer == null || renderer.sharedMaterial == null) throw new InvalidOperationException(ML.T("角色尚未建立世界落影，請使用建立 / 更新。"));
            string path=AssetDatabase.GetAssetPath(renderer.sharedMaterial);
            // The projection material sits in its "WorldShadow N" folder: the avatar's folder is the one above it.
            string folder=string.IsNullOrEmpty(path) ? MacaronCore.GeneratedDir+"/"+MacaronCore.SafeFileName(avatar.name) : System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(path)).Replace('\\','/');
            if(string.IsNullOrEmpty(folder) || !folder.StartsWith("Assets", StringComparison.Ordinal)) folder=MacaronCore.GeneratedDir+"/"+MacaronCore.SafeFileName(avatar.name);
            folder=MacaronWorldShadowReceivers.MaterialFolder(folder);
            Undo.IncrementCurrentGroup(); int group=Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Macaron Repair World Shadow");
            MacaronDepthSource.Ensure(avatar);
            string result=MacaronWorldShadowReceivers.Apply(avatar,folder);
            MacaronCore.SyncCapturePasses(avatar);
            var capture = module.GetComponentInChildren<Camera>(true);
            // A module made before the owner-key capture has no key on its projection material.
            bool legacyModule = !renderer.sharedMaterial.HasProperty("_CaptureKey") || renderer.sharedMaterial.GetFloat("_CaptureKey") <= 0;
            if(capture != null && !legacyModule)
            {
                Undo.RecordObject(capture, "Repair capture layers");
                capture.renderingPath = RenderingPath.Forward;
                capture.cullingMask = (1 << Layer("MirrorReflection",18)) | (1 << Layer("Player",9));
            }
            Undo.RecordObject(renderer.sharedMaterial, "Repair projection queue");
            renderer.sharedMaterial.renderQueue = 2499;
            if(legacyModule) result += ML.T(" 舊版模組請執行建立 / 更新，以換成支援遠端顯示的角色識別捕捉與選單。");
            Undo.CollapseUndoOperations(group); AssetDatabase.SaveAssets();
            return ML.T("已修復接收設定並統一深度方向光；保留原本的投影方向、品質與顏色。")+result;
        }

        public static Vector3 DefaultLightDirection()
        {
            // Use the Light Adjuster shader defaults, not the low contact-shadow angle.
            var shader = MacaronCore.MainShader;
            int yawIndex = shader == null ? -1 : shader.FindPropertyIndex("_MCR_AdjLightYaw");
            int pitchIndex = shader == null ? -1 : shader.FindPropertyIndex("_MCR_AdjLightPitch");
            float yaw = (yawIndex < 0 ? 0 : shader.GetPropertyDefaultFloatValue(yawIndex)) * Mathf.Deg2Rad;
            float pitch = (pitchIndex < 0 ? 45 : shader.GetPropertyDefaultFloatValue(pitchIndex)) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(yaw)*Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw)*Mathf.Cos(pitch)).normalized;
        }

        public static void ReadDirection(GameObject avatar, out Vector3 direction, out int space)
        {
            direction = MacaronCore.DefaultDirection(); space = MacaronCore.DefaultSpace();
            bool found = false;
            foreach(var r in avatar.GetComponentsInChildren<Renderer>(true))
            foreach(var m in r.sharedMaterials)
            {
                if(m == null || !m.HasProperty("_MCR_ShadowDirection")) continue;
                Vector3 d = m.GetVector("_MCR_ShadowDirection");
                int s = Mathf.RoundToInt(m.GetFloat("_MCR_ShadowSpace"));
                if(found && (s != space || Vector3.Angle(d, direction) > 0.1f))
                    throw new InvalidOperationException(ML.T("角色材質的陰影方向不一致。請先用角色轉換器統一方向。"));
                direction = d; space = s; found = true;
            }
        }

        public static string Generate(GameObject avatar, string folder, int space, Vector3 direction,
            int resolution = DefaultResolution, float strength = 0.4f, float softness = 1.5f, Color? tint = null)
        {
            if(avatar == null || EditorUtility.IsPersistent(avatar)) throw new ArgumentException(ML.T("請選擇場景角色。"));
            if(!PcssInstalled) throw new InvalidOperationException(ML.T("世界落影需要 lilMCR PCSS。請先匯入 lilMCR_PCSS 資料夾。"));
            if(!HasPcss(avatar)) throw new InvalidOperationException(ML.T("此角色尚未套用 lilMCR PCSS。請先用 lilMCR PCSS 設定套用後，再建立世界落影。"));
            if(space == 1) throw new InvalidOperationException(ML.T("世界落影不支援觀看相機座標。請在轉換器選擇跟隨角色或世界座標，再建立落影。"));
            var shader = Shader.Find("Hidden/liltoon_MCR/WorldShadow");
            if(shader == null) throw new InvalidOperationException(ML.T("找不到 WorldShadow Shader。"));
            Vector3 scale = avatar.transform.lossyScale;
            if(Mathf.Abs(scale.x-scale.y)>0.001f || Mathf.Abs(scale.y-scale.z)>0.001f || scale.x <= 0)
                throw new InvalidOperationException(ML.T("世界落影需要角色根物件使用正值等比例縮放。"));
            if(direction.sqrMagnitude < 0.000001f) direction = Vector3.up;
            direction.Normalize();
            Vector3 light = space == 0 ? -avatar.transform.right*direction.x + avatar.transform.up*direction.y + avatar.transform.forward*direction.z : direction;
            light.Normalize();
            var bounds = new Bounds(avatar.transform.position + avatar.transform.up, Vector3.one * 0.1f);
            bool hasBounds = false;
            var previous = MacaronContainer.FindWorldShadow(avatar);
            // Reject an immutable previous rig before creating assets or changing the lamp and receivers.
            if(previous != null && !MacaronContainer.CanRestructure(previous.gameObject))
                throw new InvalidOperationException(ML.T("既有的世界落影物件屬於 Prefab 內部結構，請先在 Prefab 模式（Prefab Stage）開啟此角色後再更新。"));
            foreach(var r in avatar.GetComponentsInChildren<Renderer>(false))
            {
                if(previous != null && r.transform.IsChildOf(previous)) continue;
                if(!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
                if(!hasBounds) { bounds = r.bounds; hasBounds = true; } else bounds.Encapsulate(r.bounds);
            }
            var unsupported = new HashSet<string>();
            int supported = 0;
            foreach(var r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(previous != null && r.transform.IsChildOf(previous)) continue;
                foreach(var m in r.sharedMaterials)
                {
                    if(m == null) continue;
                    if(m.HasProperty("_MCR_WorldCapture")) supported++;
                    else unsupported.Add(m.name);
                }
            }
            if(supported == 0) throw new InvalidOperationException(ML.T("遠端世界陰影需要更新後的 lilMCR 或 lilMCR PCSS 材質，請先轉換角色材質。"));
            // Two float channels (depth + tick, capture key): half the memory and bandwidth of the earlier ARGBFloat.
            RenderTextureFormat mapFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGFloat)
                ? RenderTextureFormat.RGFloat : RenderTextureFormat.ARGBFloat;
            if(!SystemInfo.SupportsRenderTextureFormat(mapFormat))
                throw new InvalidOperationException(ML.T("目前裝置不支援世界陰影所需的浮點數貼圖。"));
            float radius = Mathf.Max(0.5f, bounds.extents.magnitude);
            float extent = radius * 1.5f;
            // Per-generation key: stored with signed, linear depth data in a floating RT.
            int captureKey = (Guid.NewGuid().GetHashCode() & 0x7fffff) + 1024;
            float near = 0.01f + (captureKey / 8389632f) * 0.01f;
            float far = radius * (3 + 2 / 0.15f);
            MacaronCore.EnsureFolder(folder);
            // Unique asset set per generation avoids cross-avatar edits and keeps Undo references valid.
            string assets = AssetDatabase.GenerateUniqueAssetPath(folder + "/WorldShadow");
            AssetDatabase.CreateFolder(folder, System.IO.Path.GetFileName(assets));
            var rt = new RenderTexture(resolution, resolution, 24, mapFormat, RenderTextureReadWrite.Linear)
            { name = "MCR World Owned Depth", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, antiAliasing = 1 };
            AssetDatabase.CreateAsset(rt, assets + "/Depth.renderTexture");
            var material = new Material(shader) { name = "MCR World Shadow" };
            material.SetTexture("_ShadowMap", rt);
            material.SetFloat("_CaptureKey", captureKey);
            material.SetFloat("_Extent", extent); material.SetFloat("_Near", near); material.SetFloat("_Far", far);
            material.SetFloat("_VolumeScale", VolumeScale);
            material.SetFloat("_Strength", strength); material.SetFloat("_Softness", softness);
            if(tint.HasValue) material.SetColor("_Tint", tint.Value);
            material.SetFloat("_Bias", Mathf.Max(0.008f, extent / resolution * 3));
            AssetDatabase.CreateAsset(material, assets + "/Projection.mat");
            var mesh = Volume(extent, near, far);
            AssetDatabase.CreateAsset(mesh, assets + "/Volume.asset");
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Macaron World Shadow");
            MacaronDepthSource.Ensure(avatar);
            // The avatar's receiver materials live in one fixed folder next to the per-generation ones: an old
            // "WorldShadow N" folder then holds nothing the avatar still uses and can be deleted safely.
            string receivers = MacaronWorldShadowReceivers.Apply(avatar, MacaronWorldShadowReceivers.MaterialFolder(folder), new Vector4(extent, near, far, captureKey));
            MacaronCore.SyncCapturePasses(avatar);
            if(previous != null) Undo.DestroyObjectImmediate(previous.gameObject);
            Transform container = MacaronContainer.EnsureRoot(avatar);
            var root = new GameObject(MacaronContainer.WorldShadowName);
            root.transform.SetParent(container, false);
            Quaternion frame = space == 0 ? avatar.transform.rotation : Quaternion.identity;
            root.transform.SetPositionAndRotation(avatar.transform.position, frame);
            root.transform.localScale = Vector3.one / scale.x;
#if VRC_SDK_VRCSDK3
            var constraint = root.AddComponent<VRCRotationConstraint>();
            constraint.Sources.Add(new VRCConstraintSource(avatar.transform, 1));
            constraint.RotationOffset = root.transform.localEulerAngles;
            constraint.RotationAtRest = root.transform.localEulerAngles;
            constraint.GlobalWeight = 1; constraint.Locked = true; constraint.IsActive = true;
            constraint.SolveInLocalSpace = false;
            constraint.RebakeOffsetsWhenUnfrozen = false;
            constraint.FreezeToWorld = space == 2;
            constraint.ApplyConfigurationChanges();
#else
            // Editor preview only. World freezing requires the VRChat constraint component.
            var constraint = root.AddComponent<RotationConstraint>();
            constraint.AddSource(new ConstraintSource { sourceTransform = avatar.transform, weight = 1 });
            constraint.rotationOffset = root.transform.localEulerAngles;
            constraint.weight = 1; constraint.locked = true; constraint.constraintActive = true;
#endif
            var heading = new GameObject("Heading"); heading.transform.SetParent(root.transform, false);
            heading.transform.localPosition = Quaternion.Inverse(frame) * (bounds.center-avatar.transform.position);
            var aim = new GameObject("Direction"); aim.transform.SetParent(heading.transform, false);
            Vector3 localLight = Quaternion.Inverse(frame) * light;
            float azimuth = Mathf.Atan2(-localLight.x, -localLight.z) * Mathf.Rad2Deg;
            float elevation = Mathf.Asin(Mathf.Clamp(localLight.y,-1,1)) * Mathf.Rad2Deg;
            heading.transform.localRotation = Quaternion.Euler(0, azimuth, 0);
            aim.transform.localRotation = Quaternion.Euler(elevation, 0, 0);
            var capture = new GameObject("Capture"); capture.transform.SetParent(aim.transform, false);
            capture.transform.localPosition = new Vector3(0,0,-radius*2);
            var camera = capture.AddComponent<Camera>();
            camera.renderingPath = RenderingPath.Forward;
            camera.orthographic = true; camera.orthographicSize = extent; camera.aspect = 1;
            camera.nearClipPlane = near; camera.farClipPlane = far; camera.targetTexture = rt;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(1,0,0,0);
            camera.allowHDR = false; camera.allowMSAA = false; camera.useOcclusionCulling = false;
            camera.stereoTargetEye = StereoTargetEyeMask.None; camera.depth = -90;
            // Local complete avatar and remote avatars. Only tagged owner samples cast.
            camera.cullingMask = (1 << Layer("MirrorReflection",18)) | (1 << Layer("Player",9));
            var volume = new GameObject("Projection"); volume.transform.SetParent(aim.transform, false);
            volume.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = volume.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.allowOcclusionWhenDynamic = false;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            // Capture and Projection are saved inactive; the Animator on Direction plays Direction.anim, which turns them on
            // (Projection after RevealDelay, together with its real size and place, the one of Capture).
            // If animations do not run on this avatar (e.g. blocked by Safety), the capture camera and volume stay off.
            capture.SetActive(false);
            volume.SetActive(false);
            var directionAnimator = aim.AddComponent<Animator>();
            directionAnimator.runtimeAnimatorController = DirectionController(assets, capture.transform.localPosition);
            directionAnimator.applyRootMotion = false;
            directionAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Undo.RegisterCreatedObjectUndo(root, "Macaron World Shadow");
            string menu = MacaronLightAdjuster.InstallWorldShadowMenu(avatar, root, assets);
            Undo.CollapseUndoOperations(group);
            AssetDatabase.SaveAssets();
            return ML.T("世界落影已建立，使用選定方向。") + receivers + menu +
                (unsupported.Count == 0 ? "" : ML.F(" 以下材質不支援角色識別，不會作為世界陰影來源：{0}。", string.Join(", ", unsupported)));
        }

        public static Transform FindProjection(Transform module)
        {
            return module.Find(ProjectionPath) ?? module.Find("Projection");
        }

        // Direction.anim: switch clip that activates "Capture" and "Projection" (paths relative to Direction).
        static UnityEditor.Animations.AnimatorController DirectionController(string folder, Vector3 position)
        {
            var clip = new AnimationClip { name = "Direction" };
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Capture", typeof(GameObject), "m_IsActive"), new AnimationCurve(new Keyframe(0, 1)));
            SetReveal(clip, "Projection", Vector3.one, position);
            AssetDatabase.CreateAsset(clip, folder + "/Direction.anim");
            var controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(folder + "/Direction.controller");
            AddDirectionState(controller, clip);
            return controller;
        }

        static void AddDirectionState(UnityEditor.Animations.AnimatorController controller, AnimationClip clip)
        {
            var machine = controller.layers[0].stateMachine;
            var state = machine.AddState("Direction");
            state.motion = clip; state.writeDefaultValues = false;
            machine.defaultState = state;
        }

        // The volume stays off, small and inside the avatar for RevealDelay seconds, then turns on at its real size and place
        // in the same frame.
        static void SetReveal(AnimationClip clip, string path, Vector3 rest, Vector3 position)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"), Step(0, 1));
            for(int i=0;i<3;i++)
            {
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalScale." + "xyz"[i]), Step(rest[i], rest[i] * VolumeScale));
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition." + "xyz"[i]), Step(0, position[i]));
            }
        }

        static AnimationCurve Step(float before, float after)
        {
            return new AnimationCurve(new Keyframe(0, before, 0, float.PositiveInfinity), new Keyframe(RevealDelay, after, float.PositiveInfinity, 0));
        }

        /// <summary>
        /// Gives a module made by an earlier version the small volume, on the build copy only: the avatar needs a new
        /// upload, not a new Create / Update. Same shadow. False when there is nothing to change.
        /// The new objects are not saved here; NDMF stores everything the built avatar references.
        /// </summary>
        public static bool UpgradeForBuild(GameObject avatar)
        {
            var module = MacaronContainer.FindWorldShadow(avatar);
            var projection = module == null ? null : FindProjection(module);
            if(projection == null) return false;
            var filter = projection.GetComponent<MeshFilter>();
            var renderer = projection.GetComponent<MeshRenderer>();
            var animator = projection.parent.GetComponent<Animator>();
            var mesh = filter == null ? null : filter.sharedMesh;
            var material = renderer == null ? null : renderer.sharedMaterial;
            if(mesh == null || material == null || animator == null) return false;
            if(!material.HasProperty("_VolumeScale") || material.GetFloat("_VolumeScale") != 1f) return false;
            // Only the controller this tool makes: one layer whose default state turns the projection on.
            var controller = animator.runtimeAnimatorController as UnityEditor.Animations.AnimatorController;
            if(controller == null || controller.layers.Length != 1) return false;
            var current = controller.layers[0].stateMachine.defaultState;
            var source = current == null ? null : current.motion as AnimationClip;
            if(source == null || AnimationUtility.GetEditorCurve(source, EditorCurveBinding.FloatCurve(projection.name, typeof(GameObject), "m_IsActive")) == null) return false;

            var clip = UnityEngine.Object.Instantiate(source); clip.name = source.name;
            SetReveal(clip, projection.name, projection.localScale, projection.localPosition);
            var delayed = new UnityEditor.Animations.AnimatorController { name = controller.name };
            delayed.AddLayer("Base Layer");
            AddDirectionState(delayed, clip);
            var small = UnityEngine.Object.Instantiate(mesh); small.name = mesh.name;
            var vertices = small.vertices;
            for(int i=0;i<vertices.Length;i++) vertices[i] /= VolumeScale;
            small.vertices = vertices; small.RecalculateBounds();
            var scaled = new Material(material) { name = material.name };
            scaled.SetFloat("_VolumeScale", VolumeScale);
            projection.gameObject.SetActive(false);
            projection.localPosition = Vector3.zero;
            filter.sharedMesh = small; renderer.sharedMaterial = scaled; animator.runtimeAnimatorController = delayed;
            return true;
        }

        static int Layer(string name, int fallback) { int l = LayerMask.NameToLayer(name); return l < 0 ? fallback : l; }
        static Mesh Volume(float e, float n, float f)
        {
            e /= VolumeScale; n /= VolumeScale; f /= VolumeScale;
            var m = new Mesh { name = "MCR Shadow Volume" };
            m.vertices = new[] {new Vector3(-e,-e,n),new Vector3(e,-e,n),new Vector3(e,e,n),new Vector3(-e,e,n),
                new Vector3(-e,-e,f),new Vector3(e,-e,f),new Vector3(e,e,f),new Vector3(-e,e,f)};
            m.triangles = new[] {0,2,1,0,3,2,4,5,6,4,6,7,0,1,5,0,5,4,3,7,6,3,6,2,0,4,7,0,7,3,1,2,6,1,6,5};
            m.RecalculateBounds(); return m;
        }
    }
}
#endif
