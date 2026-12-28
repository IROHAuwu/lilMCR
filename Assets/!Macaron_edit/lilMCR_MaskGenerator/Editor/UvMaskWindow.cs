using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace LilMCR.MaskGenerator
{
    // Independent Editor-only tool. Does not change mesh, source texture or shader code.
    public sealed class UvMaskWindow : EditorWindow
    {
        Renderer source;
        int slot, mode = 1, sizeIndex = 2, padding = 2, target;
        Mesh mesh;
        Material material;
        Texture background;
        int loadedSlot;
        Vector2 loadedScale, loadedOffset;
        int loadedVertexCount = -1, loadedIndexCount = -1, loadedMeshHash;
        double lastMeshHashCheckTime;
        const double MeshHashCheckInterval = 0.5;
        readonly List<int> fingerprintTrisScratch = new List<int>();
        readonly List<Vector2> fingerprintUvScratch = new List<Vector2>();
        Vector2[] uv;
        int[] indices, islands;
        bool[] selected;
        // uv / indices as they land on the 0-1 texture (see MapToTexture). The preview, picking and the export use these.
        Vector2[] texUv;
        int[] texTris, texOwner, texWire;
        bool uvOutside;
        readonly LinkedList<bool[]> history = new LinkedList<bool[]>();   // newest last, at most 32
        Vector2 pan;
        float zoom = 1;
        bool painting, panning, erase;
        Vector3[] lines, screenUV;
        static Material overlayMat;
        readonly Vector2[] clipPolyA = new Vector2[12];
        readonly Vector2[] clipPolyB = new Vector2[12];
        const int GridSize = 64;
        List<int>[] cells;
        readonly List<int> broadTriangles = new List<int>();
        readonly HashSet<int> hitIslands = new HashSet<int>();
        readonly Dictionary<int, List<int>> islandMembers = new Dictionary<int, List<int>>();
        Rect cachedImage;
        bool screenDirty = true;
        // The part of "lines" inside the canvas, packed to its front; wireWidth 0 = not clipped yet.
        int lineCount;
        float wireWidth, wireHeight;
        int selectedCount;
        string error;
        Texture2D exported;
        Texture2D savedMask;                     // a saved mask being applied again
        string saveName = "";                    // name the next generated mask is saved under
        string autoSaveName;                     // the default name last shown (replaced while the user has not typed)
        bool showWire = true;
        float brushSize = 12;                    // brush radius in screen pixels
        const float MinBrush = 1, MaxBrush = 150;
        int[] visitStamp;
        int stamp;
        Vector2 lastPaint;
        bool hasLastPaint;
        static readonly int[] Sizes = { 512, 1024, 2048, 4096 };
        static readonly string[] SizeLabels = { "512", "1024", "2048", "4096" };
        static readonly string[] Targets = { "全域遮罩（含 PCSS）", "AO 遮罩", "Contact Shadow 遮罩", "不產生陰影遮罩", "埋入遮罩", "PCSS 遮罩", "部位細節遮罩", "PCSS 不產生陰影遮罩", "肌膚按壓遮罩", "水滴遮罩", "透光遮罩" };
        readonly List<Material> matScratch = new List<Material>(8);
        string[] cachedSlotLabels;
        int cachedSlotLabelsSig;
        int cachedLang = -1;
        string[] cachedModeLabels;
        GUIContent cachedBrushLabel;
        GUIContent[] cachedTargetOptions;
        GUIContent[] cachedTargetPopupLabels;
        GUIContent cachedSaveNameLabel;
        GUIContent cachedExportBtn;
        GUIContent cachedSavedMasksBtn;
        GUIContent cachedSavedMasksBtnMeasure;

        void EnsureLocalizedGui()
        {
            int lang = MaskText.Current;
            if(cachedLang == lang && cachedTargetOptions != null) return;
            cachedLang = lang;
            cachedSlotLabels = null;
            cachedModeLabels = new[] { MaskText.T("三角面"), MaskText.T("UV 島") };
            cachedBrushLabel = new GUIContent(MaskText.T("筆刷大小"), MaskText.T("左鍵拖曳以圓形筆刷選取；Shift＋左鍵取消；[ / ] 調整筆刷大小；中鍵移動；滾輪縮放。重疊 UV 共用遮罩。"));
            cachedTargetOptions = Array.ConvertAll(Targets, t => new GUIContent(MaskText.T(t)));
            cachedTargetPopupLabels = new GUIContent[Targets.Length];
            string applyLabel = MaskText.T("套用目標");
            for(int i = 0; i < Targets.Length; i++)
            {
                string tip = i == UzumoreTarget
                    ? MaskText.T("白色 = 有埋入效果（鏡頭穿入時推回）／黑色 = 排除（不推回，例如脖子、背後）。選中的面輸出為黑色，其餘為白色。")
                    : i == 3
                        ? MaskText.T("白色 = 正常產生陰影／黑色 = 不產生陰影。選中的面輸出為黑色，其餘為白色。")
                    : i == PcssTarget
                        ? MaskText.T("白色 = 有 PCSS 影子／黑色 = 沒有 PCSS 影子（只影響 PCSS，不影響 AO 與 Contact Shadow）。選中的面輸出為黑色，其餘為白色。")
                    : i == SkinTarget
                        ? MaskText.T("白色 = 有部位細節效果／黑色 = 排除（不套用細紋與高光）。選中的面輸出為黑色，其餘為白色。")
                    : i == PcssCasterTarget
                        ? MaskText.T("白色 = 正常產生 PCSS 影子／黑色 = 不產生 PCSS 影子（只影響 PCSS 專用光源，不影響 AO、Contact Shadow 與其他光源）。選中的面輸出為黑色，其餘為白色。")
                    : i == IndentTarget
                        ? MaskText.T("白色 = 可凹陷／黑色 = 排除（不產生肌膚按壓凹陷）。選中的面輸出為黑色，其餘為白色。")
                    : i == DropletTarget
                        ? MaskText.T("白色 = 有水滴／黑色 = 沒有水滴。選中的面輸出為黑色，其餘為白色。")
                    : i == TransTarget
                        ? MaskText.T("白色 = 會透光／黑色 = 不透光。選中的面輸出為黑色，其餘為白色。")
                        : MaskText.T("白色 = 有效果／黑色 = 排除效果。選中的面輸出為黑色，其餘為白色。");
                cachedTargetPopupLabels[i] = new GUIContent(applyLabel, tip);
            }
            cachedSaveNameLabel = new GUIContent(MaskText.T("儲存名稱"),
                MaskText.T("生成的遮罩用這個名稱儲存。之後可以在「已儲存的遮罩」清單中一鍵套用。"));
            cachedExportBtn = new GUIContent(
                MaskText.T("生成並套用"),
                MaskText.T("生成成功後會自動套用至目前材質的指定遮罩，強度設為 1；AO 遮罩反轉設為關閉。共用此材質的物件都會受影響，材質修改可用 Unity Undo 復原。"));
            cachedSavedMasksBtnMeasure = new GUIContent(MaskText.T("已儲存的遮罩…"));
            cachedSavedMasksBtn = new GUIContent(MaskText.T("已儲存的遮罩…"),
                MaskText.T("列出以前儲存的遮罩。按名稱直接套用到目前材質；「編輯」讀回成選取範圍再修改。"));
        }

        string[] GetSlotLabels(List<Material> mats)
        {
            unchecked
            {
                int sig = mats.Count * 397;
                for(int i = 0; i < mats.Count; i++)
                    sig = sig * 31 + (mats[i] != null ? mats[i].GetInstanceID() : 0);
                if(cachedSlotLabels != null && cachedSlotLabels.Length == mats.Count && cachedSlotLabelsSig == sig)
                    return cachedSlotLabels;
                cachedSlotLabels = new string[mats.Count];
                string noMat = MaskText.T("無材質");
                for(int i = 0; i < mats.Count; i++)
                    cachedSlotLabels[i] = i + ": " + (mats[i] == null ? noMat : mats[i].name);
                cachedSlotLabelsSig = sig;
                return cachedSlotLabels;
            }
        }
        static readonly string[] Properties = { "_MCR_GlobalMask", "_MCR_OccMask", "_MCR_ShadowMask", "_MCR_CasterMask", "_MCR_UzuMask", "_lilMCRPCSS_Mask", "_MCR_SkinMask", "_lilMCRPCSS_CasterMask", "_MCR_IndentMask", "_MCR_DropletMask", "_lilMCRPCSS_TransMask" };
        static readonly string[] FileSuffixes = { "_MCR_Mask", "_MCR_OccMask", "_MCR_ShadowMask", "_MCR_CasterMask", "_MCR_UzuMask", "_PCSS_Mask", "_MCR_SkinMask", "_PCSS_CasterMask", "_IndentMask", "_DropletMask", "_TransmissionMask" };
        // Index of the Uzumore target (white = pushed back, black = excluded).
        const int UzumoreTarget = 4;
        // Index of the lilMCR PCSS target (PCSS-only mask; lilMCR PCSS materials only).
        const int PcssTarget = 5;
        // Index of the Part Detail target (white = detail applied, black = excluded).
        const int SkinTarget = 6;
        // Index of the lilMCR PCSS caster mask target (PCSS-only no-shadow casting mask; lilMCR PCSS materials only).
        const int PcssCasterTarget = 7;
        // Index of the Contact Indent mask target (white = indents, black = excluded).
        const int IndentTarget = 8;
        // Index of the droplet mask target (white = wet, black = dry).
        const int DropletTarget = 9;
        // Index of the transmission mask target (white = lets light through, black = does not; lilMCR PCSS materials only).
        const int TransTarget = 10;

        [MenuItem("Macaron/Mask Generator マスク生成", false, 30)]
        static void Open() { GetWindow<UvMaskWindow>(MaskText.T("UV 遮罩生成器")).minSize = new Vector2(600, 650); }

        // Called by the converter through reflection; the add-on remains optional.
        public static void OpenFor(GameObject avatar)
        {
            var window = GetWindow<UvMaskWindow>();
            window.minSize = new Vector2(600, 650);
            window.source = null; window.slot = 0;
            // Only the mesh named "body" opens by default (object name first, then mesh asset name; case-insensitive).
            // Without one the window stays empty.
            window.source = FindBody(avatar);
            if(window.source != null)
            {
                var mats = window.source.sharedMaterials;
                for(int i = 0; i < mats.Length; i++)
                {
                    Material um = UnwrapPreviewMaterial(mats[i]);
                    if(um != null && um.HasProperty("_MCR_GlobalMask")) { window.slot = i; break; }
                }
            }
            window.Load(); window.Show(); window.Focus();
        }

        static Renderer FindBody(GameObject avatar)
        {
            if(avatar == null) return null;
            Renderer byMeshName = null;
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                Mesh m;
                if(r is SkinnedMeshRenderer) m = ((SkinnedMeshRenderer)r).sharedMesh;
                else if(r is MeshRenderer) { var f = r.GetComponent<MeshFilter>(); m = f != null ? f.sharedMesh : null; }
                else continue;
                if(string.Equals(r.gameObject.name, "body", StringComparison.OrdinalIgnoreCase)) return r;
                if(byMeshName == null && m != null && string.Equals(m.name, "body", StringComparison.OrdinalIgnoreCase)) byMeshName = r;
            }
            return byMeshName;
        }

        void OnEnable()
        {
            Selection.selectionChanged += Repaint; wantsMouseMove = true;
            // A script reload or Play Mode keeps the plain arrays (and so the selection) but not the pick grid.
            if(selected != null && islands != null && uv != null && indices != null && cells == null) { MapUv(); BuildPickGrid(); }
        }
        void OnFocus() { lastMeshHashCheckTime = 0; cachedSlotLabels = null; }

        void OnProjectChange()
        {
            cachedSlotLabels = null;
            Repaint();
        }
        void OnDisable() { Selection.selectionChanged -= Repaint; ReleaseOverlayMaterial(); }

        // The overlay material is shared by every window and recreated lazily by OverlayMaterial().
        [InitializeOnLoadMethod]
        static void RegisterOverlayCleanup()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ReleaseOverlayMaterial;
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseOverlayMaterial;
        }

        static void ReleaseOverlayMaterial()
        {
            if(overlayMat != null) UnityEngine.Object.DestroyImmediate(overlayMat);
            overlayMat = null;
        }

        void OnGUI()
        {
            titleContent.text = MaskText.T("UV 遮罩生成器");
            MaskText.LanguagePopup();
            EnsureLocalizedGui();
            EditorGUILayout.LabelField(target == 3 ? MaskText.T("選中的 UV 面 → 黑色 → 不產生陰影")
                : target == UzumoreTarget ? MaskText.T("選中的 UV 面 → 黑色 → 排除埋入（不推回）")
                : target == PcssTarget ? MaskText.T("選中的 UV 面 → 黑色 → 沒有 PCSS 影子")
                : target == SkinTarget ? MaskText.T("選中的 UV 面 → 黑色 → 排除部位細節")
                : target == PcssCasterTarget ? MaskText.T("選中的 UV 面 → 黑色 → 不產生 PCSS 影子")
                : target == IndentTarget ? MaskText.T("選中的 UV 面 → 黑色 → 排除肌膚按壓凹陷")
                : target == DropletTarget ? MaskText.T("選中的 UV 面 → 黑色 → 沒有水滴")
                : target == TransTarget ? MaskText.T("選中的 UV 面 → 黑色 → 不透光")
                : MaskText.T("選中的 UV 面 → 黑色遮罩 → 不受效果影響"), EditorStyles.boldLabel);
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                source = (Renderer)EditorGUILayout.ObjectField(MaskText.T("模型 Renderer"), source, typeof(Renderer), true);
                if(EditorGUI.EndChangeCheck()) { slot = 0; Load(); }
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(GUILayout.Button(MaskText.T("使用目前選取物件")))
                    {
                        source = Selection.activeGameObject == null ? null : Selection.activeGameObject.GetComponent<Renderer>();
                        slot = 0; Load();
                    }
                    if(GUILayout.Button(MaskText.T("重新讀取 UV"))) Load();
                    if(GUILayout.Button(MaskText.T("重設視野"))) { zoom = 1; pan = Vector2.zero; }
                }
                if(source == null && (selected != null || material != null || mesh != null)) Load();
                if(source != null)
                {
                    matScratch.Clear();
                    source.GetSharedMaterials(matScratch);
                    RefreshBinding(matScratch, false);
                    string[] labels = GetSlotLabels(matScratch);
                    EditorGUI.BeginChangeCheck();
                    slot = EditorGUILayout.Popup(MaskText.T("材質槽 / Submesh"), slot, labels);
                    if(EditorGUI.EndChangeCheck()) Load();
                }
            }
            if(!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(MaskText.T(error), MessageType.Warning);
            using(new EditorGUILayout.HorizontalScope())
            {
                mode = GUILayout.Toolbar(mode, cachedModeLabels);
                showWire = GUILayout.Toggle(showWire, MaskText.T("網格"), GUILayout.Width(100));
                using(new EditorGUI.DisabledScope(selected == null))
                {
                    if(GUILayout.Button(MaskText.T("全選"))) ChangeAll(0);
                    if(GUILayout.Button(MaskText.T("清除"))) ChangeAll(1);
                    if(GUILayout.Button(MaskText.T("反選"))) ChangeAll(2);
                }
                using(new EditorGUI.DisabledScope(history.Count == 0))
                    if(GUILayout.Button(MaskText.T("復原"))) { selected = history.Last.Value; history.RemoveLast(); selectedCount = 0; foreach(bool v in selected) if(v) selectedCount++; exported = null; }
            }
            brushSize = EditorGUILayout.Slider(cachedBrushLabel, brushSize, MinBrush, MaxBrush);
            Rect canvas = GUILayoutUtility.GetRect(100, 100, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawCanvas(canvas);
            int count = selectedCount;
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(string.Format(MaskText.T("已選 {0} / {1} 個三角面（橘色）"), count, selected == null ? 0 : selected.Length), EditorStyles.miniBoldLabel);
                sizeIndex = EditorGUILayout.Popup(MaskText.T("輸出大小"), sizeIndex, SizeLabels);
                padding = EditorGUILayout.IntSlider(MaskText.T("黑色區域擴張（像素）"), padding, 0, 16);
                target = EditorGUILayout.Popup(cachedTargetPopupLabels[Mathf.Clamp(target, 0, cachedTargetPopupLabels.Length - 1)], target, cachedTargetOptions);
                GUILayout.Space(2f);
                string autoName = DefaultMaskName();
                if(string.IsNullOrEmpty(saveName) || saveName == autoSaveName) saveName = autoName;
                autoSaveName = autoName;
                saveName = EditorGUILayout.TextField(cachedSaveNameLabel, saveName);
                using(new EditorGUI.DisabledScope(selected == null || material == null || !material.HasProperty(Properties[target])))
                    if(GUILayout.Button(cachedExportBtn, GUILayout.Height(30))) Export();
            }
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(MaskText.T("使用已儲存的遮罩"), EditorStyles.miniBoldLabel);
                Rect listButton = GUILayoutUtility.GetRect(cachedSavedMasksBtnMeasure, GUI.skin.button, GUILayout.Height(24));
                if(GUI.Button(listButton, cachedSavedMasksBtn))
                    PopupWindow.Show(listButton, new MaskLibraryPopup(this));
            }
            if(material != null && !material.HasProperty(Properties[target]))
                EditorGUILayout.HelpBox(MaskText.T(target == PcssTarget || target == PcssCasterTarget || target == TransTarget
                    ? "PCSS 遮罩只適用於 lilMCR PCSS 材質（Macaron/PCSS）。請先用 lilMCR PCSS Setup 轉換材質。"
                    : "目前材質不支援此遮罩目標，請選擇 lilMCR 或 lilMCR PCSS 材質。"), MessageType.Warning);
            if(material != null && Exceeds64TextureBudget(material))
                EditorGUILayout.HelpBox(BudgetWarningText(material), MessageType.Warning);
            if(uvOutside && selected != null)
                EditorGUILayout.HelpBox(MaskText.T(OutsideHint), MessageType.Info);
        }

        Mesh SourceMesh()
        {
            if(source is SkinnedMeshRenderer skin) return skin.sharedMesh;
            var filter = source.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }

        static bool s_unwrapBound;
        static MethodInfo s_unwrapMatMethod;

        static Material UnwrapPreviewMaterial(Material m)
        {
            if(m == null) return null;
            if(!s_unwrapBound)
            {
                s_unwrapBound = true;
                try
                {
                    foreach(Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        Type core = asm.GetType("liltoon_MCR.MacaronCore");
                        if(core == null) continue;
                        s_unwrapMatMethod = core.GetMethod("UnwrapPreviewMaterial", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Material) }, null);
                        break;
                    }
                }
                catch { s_unwrapMatMethod = null; }
            }
            if(s_unwrapMatMethod != null)
            {
                try
                {
                    var res = s_unwrapMatMethod.Invoke(null, new object[] { m }) as Material;
                    if(res != null) return res;
                }
                catch { }
            }
            return m;
        }

        // External material changes do not trigger the slot popup's change check.
        // Preserve painting for a material-only swap, but never finish a pending write
        // against a different binding from the one the user saw.
        static int HashMeshSubmeshData(int vCount, int[] tris, Vector2[] rawUv)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + vCount;
                h = h * 31 + (tris != null ? tris.Length : 0);
                if(tris != null)
                {
                    for(int i = 0; i < tris.Length; i++)
                        h = h * 31 + tris[i];
                }
                if(rawUv != null)
                {
                    h = h * 31 + rawUv.Length;
                    for(int i = 0; i < rawUv.Length; i++)
                    {
                        h = h * 31 + rawUv[i].x.GetHashCode();
                        h = h * 31 + rawUv[i].y.GetHashCode();
                    }
                }
                return h;
            }
        }

        static int HashMeshSubmeshData(int vCount, List<int> tris, List<Vector2> rawUv)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + vCount;
                h = h * 31 + (tris != null ? tris.Count : 0);
                if(tris != null)
                {
                    for(int i = 0; i < tris.Count; i++)
                        h = h * 31 + tris[i];
                }
                if(rawUv != null)
                {
                    h = h * 31 + rawUv.Count;
                    for(int i = 0; i < rawUv.Count; i++)
                    {
                        h = h * 31 + rawUv[i].x.GetHashCode();
                        h = h * 31 + rawUv[i].y.GetHashCode();
                    }
                }
                return h;
            }
        }

        static bool TryComputeMeshSubmeshFingerprint(Mesh m, int submesh, List<int> trisScratch, List<Vector2> uvScratch, out int vCount, out int iCount, out int hash)
        {
            vCount = -1; iCount = -1; hash = 0;
            if(m == null || submesh < 0 || submesh >= m.subMeshCount) return false;
            if(m.GetTopology(submesh) != UnityEngine.MeshTopology.Triangles) return false;
            vCount = m.vertexCount;
            trisScratch.Clear();
            m.GetTriangles(trisScratch, submesh);
            uvScratch.Clear();
            m.GetUVs(0, uvScratch);
            iCount = trisScratch.Count;
            hash = HashMeshSubmeshData(vCount, trisScratch, uvScratch);
            return true;
        }

        bool RefreshBinding(IReadOnlyList<Material> slots = null, bool forceMeshHash = false)
        {
            if(source == null) { Load(); return false; }
            Mesh current = SourceMesh();
            if(slots == null)
            {
                matScratch.Clear();
                source.GetSharedMaterials(matScratch);
                slots = matScratch;
            }
            Material rawNext = current != null && slot >= 0 && slot < slots.Count && slot < current.subMeshCount ? slots[slot] : null;
            Material next = UnwrapPreviewMaterial(rawNext);
            bool meshMutated = false;
            if(current != null && current == mesh && slot == loadedSlot && loadedVertexCount >= 0)
            {
                if(slot < 0 || slot >= current.subMeshCount
                   || current.GetTopology(slot) != UnityEngine.MeshTopology.Triangles
                   || current.vertexCount != loadedVertexCount
                   || (int)current.GetIndexCount(slot) != loadedIndexCount)
                {
                    meshMutated = true;
                }
                else
                {
                    double now = EditorApplication.timeSinceStartup;
                    bool shouldHash = forceMeshHash
                        || (!painting
                            && (Event.current == null || Event.current.type == EventType.Repaint)
                            && now - lastMeshHashCheckTime >= MeshHashCheckInterval);
                    if(shouldHash)
                    {
                        lastMeshHashCheckTime = now;
                        int curV, curI, curH;
                        if(!TryComputeMeshSubmeshFingerprint(current, slot, fingerprintTrisScratch, fingerprintUvScratch, out curV, out curI, out curH)
                           || curV != loadedVertexCount || curI != loadedIndexCount || curH != loadedMeshHash)
                            meshMutated = true;
                    }
                }
            }
            if(current != mesh || slot != loadedSlot || meshMutated || (next == null) != (material == null))
            {
                Load();
                return false;
            }
            if(next == null)
            {
                if(selected != null) Load();
                return false;
            }
            bool hasMain = next.HasProperty("_MainTex");
            Vector2 scale = hasMain ? next.GetTextureScale("_MainTex") : Vector2.one;
            Vector2 offset = hasMain ? next.GetTextureOffset("_MainTex") : Vector2.zero;
            if(!scale.Equals(loadedScale) || !offset.Equals(loadedOffset))
            {
                Load();
                return false;
            }
            Texture main = hasMain ? next.GetTexture("_MainTex") : null;
            if(next == material && main == background) return true;
            material = next;
            background = main;
            exported = null;
            return false;
        }

        bool ConfirmBinding()
        {
            if(RefreshBinding(null, true)) return true;
            ShowNotification(new GUIContent(MaskText.T("目標已變更或無效。請確認材質槽和選取範圍後再試。")));
            Repaint();
            return false;
        }

        void Load()
        {
            uv = null; indices = null; selected = null; islands = null; lines = null;
            cells = null; screenUV = null; screenDirty = true; selectedCount = 0;
            broadTriangles.Clear(); islandMembers.Clear(); hitIslands.Clear();
            texUv = null; texTris = texOwner = texWire = null; uvOutside = false;
            material = null; mesh = null; background = null; exported = null;
            history.Clear(); error = null; pan = Vector2.zero; zoom = 1;
            painting = panning = false; hasLastPaint = false; visitStamp = null;
            loadedSlot = slot;
            loadedVertexCount = -1; loadedIndexCount = -1; loadedMeshHash = 0;
            if(source == null) return;
            mesh = SourceMesh();
            if(mesh == null) { error = "找不到 Mesh；請選擇 SkinnedMeshRenderer 或 MeshRenderer。"; return; }
            var mats = source.sharedMaterials;
            if(slot < 0 || slot >= mats.Length || slot >= mesh.subMeshCount) { error = "材質槽沒有對應的 Submesh。"; return; }
            material = UnwrapPreviewMaterial(mats[slot]);
            if(material == null) { error = "此槽沒有材質。"; return; }
            bool hasMain = material.HasProperty("_MainTex");
            background = hasMain ? material.GetTexture("_MainTex") : null;
            loadedScale = hasMain ? material.GetTextureScale("_MainTex") : Vector2.one;
            loadedOffset = hasMain ? material.GetTextureOffset("_MainTex") : Vector2.zero;
            try
            {
                if(mesh.GetTopology(slot) != UnityEngine.MeshTopology.Triangles) throw new InvalidOperationException("只支援三角形拓撲。");
                var verts = mesh.vertices;
                var coords = mesh.uv;
                var tris = mesh.GetTriangles(slot);
                if(verts.Length != mesh.vertexCount || coords.Length != mesh.vertexCount || tris.Length == 0)
                    throw new InvalidOperationException("沒有有效的 UV0 或三角面。");
                loadedVertexCount = mesh.vertexCount;
                loadedIndexCount = tris.Length;
                loadedMeshHash = HashMeshSubmeshData(loadedVertexCount, tris, coords);
                lastMeshHashCheckTime = EditorApplication.timeSinceStartup;
                for(int i = 0; i < coords.Length; i++) coords[i] = Vector2.Scale(coords[i], loadedScale) + loadedOffset;
                foreach(int v in tris)
                {
                    var p = coords[v];
                    if(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsInfinity(p.x) || float.IsInfinity(p.y))
                        throw new InvalidOperationException("UV 含有無效數值（NaN 或無限大），無法使用。請檢查模型的 UV0。");
                }
                uv = coords; indices = tris; selected = new bool[tris.Length / 3];
                islands = BuildIslands(verts, coords, tris);
                MapUv();
                BuildPickGrid();
                error = "使用 UV0 與 MainTex Tiling/Offset。UV 動畫、旋轉、Parallax 或其他動態 UV 變形不在本工具預覽範圍內。";
            }
            catch(Exception ex) { uv = null; indices = null; selected = null; error = ex.Message; }
        }

        static int Root(int[] parents, int a)
        {
            while(parents[a] != a) { parents[a] = parents[parents[a]]; a = parents[a]; }
            return a;
        }

        private readonly struct PosUvKey : IEquatable<PosUvKey>
        {
            private readonly float px, py, pz, ux, uy;

            public PosUvKey(Vector3 pos, Vector2 uvCoord)
            {
                px = pos.x == 0f ? 0f : pos.x;
                py = pos.y == 0f ? 0f : pos.y;
                pz = pos.z == 0f ? 0f : pos.z;
                ux = uvCoord.x == 0f ? 0f : uvCoord.x;
                uy = uvCoord.y == 0f ? 0f : uvCoord.y;
            }

            public bool Equals(PosUvKey other)
            {
                return px == other.px && py == other.py && pz == other.pz && ux == other.ux && uy == other.uy;
            }

            public override bool Equals(object obj) { return obj is PosUvKey other && Equals(other); }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = px.GetHashCode();
                    h = h * 397 ^ py.GetHashCode();
                    h = h * 397 ^ pz.GetHashCode();
                    h = h * 397 ^ ux.GetHashCode();
                    h = h * 397 ^ uy.GetHashCode();
                    return h;
                }
            }
        }

        // Same mixing as liltoon_MCR.MacaronEdgeKeyComparer; this tool stays independent of the core assembly.
        sealed class EdgeKeyComparer : IEqualityComparer<ulong>
        {
            public static readonly EdgeKeyComparer Instance = new EdgeKeyComparer();
            public bool Equals(ulong a, ulong b) { return a == b; }
            public int GetHashCode(ulong key) { return unchecked((int)((key * 0x9E3779B97F4A7C15UL) >> 32)); }
        }

        // Adjacency matches both 3D vertex position and UV0 so hard-normal splits stay connected while separate mesh parts touching in UV do not merge.
        internal static int[] BuildIslands(Vector3[] verts, Vector2[] coords, int[] tris)
        {
            int n = tris.Length / 3;
            var parents = new int[n];
            var points = new Dictionary<PosUvKey, int>();
            var pointOf = new int[verts.Length];      // 0 = not looked up yet
            var edges = new Dictionary<ulong, int>(EdgeKeyComparer.Instance);
            for(int i = 0; i < n; i++) parents[i] = i;
            for(int t = 0; t < n; t++) for(int e = 0; e < 3; e++)
            {
                int va = tris[t * 3 + e], vb = tris[t * 3 + (e + 1) % 3];
                int ia = pointOf[va] - 1, ib = pointOf[vb] - 1;
                if(ia < 0)
                {
                    var a = new PosUvKey(verts[va], coords[va]);
                    if(!points.TryGetValue(a, out ia)) { ia = points.Count; points.Add(a, ia); }
                    pointOf[va] = ia + 1;
                }
                if(ib < 0)
                {
                    var b = new PosUvKey(verts[vb], coords[vb]);
                    if(!points.TryGetValue(b, out ib)) { ib = points.Count; points.Add(b, ib); }
                    pointOf[vb] = ib + 1;
                }
                if(ia == ib) continue;
                ulong key = ((ulong)(uint)Math.Min(ia, ib) << 32) | (uint)Math.Max(ia, ib);
                int other;
                if(edges.TryGetValue(key, out other)) parents[Root(parents, t)] = Root(parents, other);
                else edges.Add(key, t);
            }
            for(int i = 0; i < n; i++) parents[i] = Root(parents, i);
            return parents;
        }

        const string OutsideHint = "這個材質有超出 0–1 的 UV 格（例如 UDIM Discard），已依貼圖的 Repeat 模式環繞對應到 0–1 貼圖上。對應後重疊的部位會共用同一塊遮罩。";
        const float UvTolerance = 1e-4f;
        // Tiles looked at on each side of a triangle's own tile. Only broken UVs reach further.
        const int MaxTiles = 64;

        void MapUv()
        {
            uvOutside = MapToTexture(uv, indices, out texUv, out texTris, out texOwner, out texWire);
            visitStamp = new int[texOwner.Length]; stamp = 0;
            lines = new Vector3[texWire.Length > 0 ? texWire.Length : texTris.Length * 2];
            screenUV = new Vector3[texUv.Length]; screenDirty = true;
        }

        static bool InTile(Vector2 p)
        {
            return p.x >= -UvTolerance && p.x <= 1f + UvTolerance && p.y >= -UvTolerance && p.y <= 1f + UvTolerance;
        }

        // The shaders sample masks with a repeat sampler, so UVs outside 0-1 (UDIM Discard tiles, seams slightly over the
        // border) read the same 0-1 texture. A triangle moves as a whole into the tile of its centroid: wrapping single
        // vertices would tear a triangle that ends exactly at 1.0. One that still crosses the border is cut there, and
        // every part moves to where the sampler reads it. Islands keep the original UVs, so tiles stay separate.
        // owner = source triangle of each output triangle; wire = point pairs of the source edges, empty when every output
        // triangle is a whole source triangle at its original place. Returns whether any UV is outside 0-1.
        internal static bool MapToTexture(Vector2[] coords, int[] tris, out Vector2[] points, out int[] parts, out int[] owner, out int[] wire)
        {
            int n = tris.Length / 3;
            bool outside = false;
            foreach(int v in tris) if(!InTile(coords[v])) { outside = true; break; }
            if(!outside)
            {
                points = coords; parts = tris; wire = new int[0];
                owner = new int[n];
                for(int t = 0; t < n; t++) owner[t] = t;
                return false;
            }
            var pointList = new List<Vector2>(coords);
            var partList = new List<int>(tris.Length);
            var ownerList = new List<int>(n);
            var wireList = new List<int>(tris.Length * 2);
            var bufA = new Vector2[12]; var bufB = new Vector2[12];
            for(int t = 0; t < n; t++)
            {
                int ia = tris[t * 3], ib = tris[t * 3 + 1], ic = tris[t * 3 + 2];
                Vector2 a = coords[ia], b = coords[ib], c = coords[ic];
                Vector2 center = (a + b + c) / 3f;
                var tile = new Vector2(Mathf.Floor(center.x), Mathf.Floor(center.y));
                if(tile != Vector2.zero)
                {
                    a -= tile; b -= tile; c -= tile;
                    ia = pointList.Count; ib = ia + 1; ic = ia + 2;
                    pointList.Add(a); pointList.Add(b); pointList.Add(c);
                }
                if((InTile(a) && InTile(b) && InTile(c)) || !AddWrapped(t, a, b, c, pointList, partList, ownerList, wireList, bufA, bufB))
                {
                    partList.Add(ia); partList.Add(ib); partList.Add(ic); ownerList.Add(t);
                    wireList.Add(ia); wireList.Add(ib); wireList.Add(ib); wireList.Add(ic); wireList.Add(ic); wireList.Add(ia);
                }
            }
            points = pointList.ToArray(); parts = partList.ToArray(); owner = ownerList.ToArray(); wire = wireList.ToArray();
            return true;
        }

        // Cuts one triangle at the tile borders. False when no part has an area (the triangle has none either).
        static bool AddWrapped(int t, Vector2 a, Vector2 b, Vector2 c, List<Vector2> points, List<int> parts, List<int> owner, List<int> wire, Vector2[] bufA, Vector2[] bufB)
        {
            int x0 = FirstTile(a.x, b.x, c.x), x1 = LastTile(a.x, b.x, c.x);
            int y0 = FirstTile(a.y, b.y, c.y), y1 = LastTile(a.y, b.y, c.y);
            // An inscribed circle with a radius of a tile diagonal contains a whole tile: the texture is covered.
            float perimeter = (b - a).magnitude + (c - b).magnitude + (a - c).magnitude;
            bool full = Mathf.Abs(Cross(b - a, c - a)) >= 1.4143f * perimeter;
            if(full)
            {
                bufA[0] = Vector2.zero; bufA[1] = Vector2.right; bufA[2] = Vector2.one; bufA[3] = Vector2.up;
                AddPart(t, bufA, 4, points, parts, owner);
            }
            bool any = full;
            for(int y = y0; y <= y1; y++) for(int x = x0; x <= x1; x++)
            {
                var tile = new Vector2(x, y);
                Vector2 p = a - tile, q = b - tile, r = c - tile;
                if(!full)
                {
                    if(!AddPart(t, bufA, ClipPolygonRect(p, q, r, 1f, 1f, bufA, bufB), points, parts, owner)) continue;
                    any = true;
                }
                AddWire(p, q, points, wire); AddWire(q, r, points, wire); AddWire(r, p, points, wire);
            }
            return any;
        }

        // A triangle that only touches a border does not reach the next tile. Its own tile (0) is always included.
        static int FirstTile(float a, float b, float c)
        {
            return Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a, Mathf.Min(b, c)) + UvTolerance), -MaxTiles, 0);
        }

        static int LastTile(float a, float b, float c)
        {
            return Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(a, Mathf.Max(b, c)) - UvTolerance), 0, MaxTiles);
        }

        static bool AddPart(int t, Vector2[] poly, int count, List<Vector2> points, List<int> parts, List<int> owner)
        {
            float area = 0f;
            for(int i = 1; i + 1 < count; i++) area += Cross(poly[i] - poly[0], poly[i + 1] - poly[0]);
            if(!(Mathf.Abs(area) > 1e-12f)) return false;
            int first = points.Count;
            for(int i = 0; i < count; i++) points.Add(poly[i]);
            for(int i = 1; i + 1 < count; i++) { parts.Add(first); parts.Add(first + i); parts.Add(first + i + 1); owner.Add(t); }
            return true;
        }

        static void AddWire(Vector2 a, Vector2 b, List<Vector2> points, List<int> wire)
        {
            if(!ClipLineRect(ref a, ref b, 1f, 1f)) return;
            wire.Add(points.Count); points.Add(a);
            wire.Add(points.Count); points.Add(b);
        }

        void SetSelected(int t, bool value)
        {
            if(selected[t] == value) return;
            selected[t] = value; selectedCount += value ? 1 : -1;
        }

        void BuildPickGrid()
        {
            cells = new List<int>[GridSize * GridSize];
            for(int t = 0; t < selected.Length; t++)
            {
                List<int> members;
                if(!islandMembers.TryGetValue(islands[t], out members))
                    islandMembers.Add(islands[t], members = new List<int>());
                members.Add(t);
            }
            for(int t = 0; t < texOwner.Length; t++)
            {
                Vector2 a = texUv[texTris[3*t]], b = texUv[texTris[3*t+1]], c = texUv[texTris[3*t+2]];
                double area = Math.Abs((double)(b.x-a.x)*(c.y-a.y) - (double)(b.y-a.y)*(c.x-a.x));
                // The same cross-product tolerance as Inside expands tiny triangles.
                // Put these in a bounded fallback list instead of missing edge hits.
                if(area < 1e-8) { broadTriangles.Add(t); continue; }
                double e = 1e-8 / area;
                double sx = a.x+b.x+c.x, sy = a.y+b.y+c.y;
                double loX = Math.Min(a.x,Math.Min(b.x,c.x))*(1+3*e)-sx*e-1e-6;
                double hiX = Math.Max(a.x,Math.Max(b.x,c.x))*(1+3*e)-sx*e+1e-6;
                double loY = Math.Min(a.y,Math.Min(b.y,c.y))*(1+3*e)-sy*e-1e-6;
                double hiY = Math.Max(a.y,Math.Max(b.y,c.y))*(1+3*e)-sy*e+1e-6;
                int x0 = Mathf.Clamp((int)Math.Floor(loX*GridSize),0,GridSize-1);
                int x1 = Mathf.Clamp((int)Math.Floor(hiX*GridSize),0,GridSize-1);
                int y0 = Mathf.Clamp((int)Math.Floor(loY*GridSize),0,GridSize-1);
                int y1 = Mathf.Clamp((int)Math.Floor(hiY*GridSize),0,GridSize-1);
                if((x1-x0+1)*(y1-y0+1)>64) { broadTriangles.Add(t); continue; }
                for(int y=y0;y<=y1;y++) for(int x=x0;x<=x1;x++)
                {
                    int cell = y*GridSize+x;
                    if(cells[cell] == null) cells[cell] = new List<int>();
                    cells[cell].Add(t);
                }
            }
        }

        // t = index into texOwner: a whole triangle, or one part of a triangle that crosses the texture border.
        void PickTriangle(int t, Vector2 p, float r)
        {
            if(visitStamp[t] == stamp) return;
            visitStamp[t] = stamp;
            if(!TouchesCircle(p, r, texUv[texTris[3*t]], texUv[texTris[3*t+1]], texUv[texTris[3*t+2]])) return;
            if(mode == 0) SetSelected(texOwner[t],!erase); else hitIslands.Add(islands[texOwner[t]]);
        }

        // Triangle and circle overlap: center inside the triangle, or an edge within the radius.
        static bool TouchesCircle(Vector2 p, float r, Vector2 a, Vector2 b, Vector2 c)
        {
            if(Inside(p, a, b, c)) return true;
            float r2 = r * r;
            return SegmentDistSq(p, a, b) <= r2 || SegmentDistSq(p, b, c) <= r2 || SegmentDistSq(p, c, a) <= r2;
        }

        static float SegmentDistSq(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len = Vector2.Dot(ab, ab);
            float t = len > 0 ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len) : 0;
            return (a + ab * t - p).sqrMagnitude;
        }

        // p and r in UV units.
        void PaintAt(Vector2 p, float r)
        {
            hitIslands.Clear();
            if(++stamp == int.MaxValue) { stamp = 1; Array.Clear(visitStamp, 0, visitStamp.Length); }
            if(cells == null)
            {
                for(int t=0;t<texOwner.Length;t++) PickTriangle(t,p,r);
            }
            else if(p.x+r >= 0 && p.x-r <= 1 && p.y+r >= 0 && p.y-r <= 1)
            {
                int x0 = Mathf.Clamp((int)Math.Floor((p.x-r)*GridSize),0,GridSize-1);
                int x1 = Mathf.Clamp((int)Math.Floor((p.x+r)*GridSize),0,GridSize-1);
                int y0 = Mathf.Clamp((int)Math.Floor((p.y-r)*GridSize),0,GridSize-1);
                int y1 = Mathf.Clamp((int)Math.Floor((p.y+r)*GridSize),0,GridSize-1);
                for(int y=y0;y<=y1;y++) for(int x=x0;x<=x1;x++)
                {
                    var candidates = cells[y*GridSize+x];
                    if(candidates != null) foreach(int t in candidates) PickTriangle(t,p,r);
                }
                foreach(int t in broadTriangles) PickTriangle(t,p,r);
            }
            if(mode == 1) foreach(int island in hitIslands)
                foreach(int t in islandMembers[island]) SetSelected(t,!erase);
        }

        // Fills the gap between two mouse events so a fast drag does not skip triangles.
        void PaintStroke(Vector2 p, float r)
        {
            if(hasLastPaint)
            {
                float step = Mathf.Max(r * 0.5f, 1e-4f);
                float dist = Vector2.Distance(lastPaint, p);
                int n = Mathf.Min(Mathf.CeilToInt(dist / step), 256);
                for(int i = 1; i < n; i++) PaintAt(Vector2.Lerp(lastPaint, p, (float)i / n), r);
            }
            PaintAt(p, r);
            lastPaint = p; hasLastPaint = true;
        }

        void UpdateScreenCache(Rect image)
        {
            if(!screenDirty && cachedImage == image) return;
            for(int i=0;i<texUv.Length;i++) screenUV[i] = ToScreen(texUv[i],image);
            if(texWire.Length > 0) for(int i=0;i<texWire.Length;i++) lines[i] = screenUV[texWire[i]];
            else for(int t=0;t<texOwner.Length;t++)
            {
                Vector3 a=screenUV[texTris[t*3]],b=screenUV[texTris[t*3+1]],c=screenUV[texTris[t*3+2]];
                int k=t*6; lines[k]=a;lines[k+1]=b;lines[k+2]=b;lines[k+3]=c;lines[k+4]=c;lines[k+5]=a;
            }
            cachedImage=image;screenDirty=false;wireWidth=0f;
        }
        void ClipWire(float w, float h)
        {
            if(wireWidth == w && wireHeight == h) return;
            // A clipped wire has lost what lies outside the old size.
            if(wireWidth != 0f) { screenDirty = true; UpdateScreenCache(cachedImage); }
            lineCount = 0;
            for(int i = 0; i + 1 < lines.Length; i += 2)
            {
                Vector2 a = lines[i], b = lines[i + 1];
                if(!ClipLineRect(ref a, ref b, w, h)) continue;
                lines[lineCount++] = a; lines[lineCount++] = b;
            }
            wireWidth = w; wireHeight = h;
        }
        void Remember()
        {
            if(selected == null) return;
            if(history.Count >= 32) history.RemoveFirst();   // drop the oldest step only
            history.AddLast((bool[])selected.Clone()); exported = null;
        }
        void ChangeAll(int action)
        {
            RefreshBinding(null, true);
            if(selected == null) return;
            Remember();
            for(int i = 0; i < selected.Length; i++) SetSelected(i, action == 0 || (action == 2 && !selected[i]));
        }
        static Vector2 ToScreen(Vector2 p, Rect r) { return new Vector2(r.x + p.x * r.width, r.yMax - p.y * r.height); }
        static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }
        internal static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float area = Cross(b - a, c - a);
            if(Mathf.Abs(area) < 1e-12f) return false;
            float x = Cross(b - a, p - a), y = Cross(c - b, p - b), z = Cross(a - c, p - c);
            return area > 0 ? x >= -1e-8f && y >= -1e-8f && z >= -1e-8f : x <= 1e-8f && y <= 1e-8f && z <= 1e-8f;
        }

        static Material OverlayMaterial()
        {
            if(overlayMat == null)
            {
                Shader s = Shader.Find("Hidden/Internal-Colored");
                if(s != null)
                {
                    overlayMat = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
                    overlayMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    overlayMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    overlayMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                    overlayMat.SetInt("_ZWrite", 0);
                }
            }
            return overlayMat;
        }

        static bool ClipLineRect(ref Vector2 a, ref Vector2 b, float w, float h)
        {
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            float t0 = 0f, t1 = 1f;
            if(!ClipTest(-dx, a.x, ref t0, ref t1)) return false;
            if(!ClipTest(dx, w - a.x, ref t0, ref t1)) return false;
            if(!ClipTest(-dy, a.y, ref t0, ref t1)) return false;
            if(!ClipTest(dy, h - a.y, ref t0, ref t1)) return false;
            if(t1 < 1f) b = new Vector2(a.x + t1 * dx, a.y + t1 * dy);
            if(t0 > 0f) a = new Vector2(a.x + t0 * dx, a.y + t0 * dy);
            return true;
        }

        static bool ClipTest(float p, float q, ref float t0, ref float t1)
        {
            if(Mathf.Abs(p) < 1e-8f) return q >= 0f;
            float r = q / p;
            if(p < 0f)
            {
                if(r > t1) return false;
                if(r > t0) t0 = r;
            }
            else
            {
                if(r < t0) return false;
                if(r < t1) t1 = r;
            }
            return true;
        }

        internal static int ClipPolygonRect(Vector2 a, Vector2 b, Vector2 c, float w, float h, Vector2[] polyA, Vector2[] polyB)
        {
            polyA[0] = a; polyA[1] = b; polyA[2] = c;
            int n = 3;
            for(int edge = 0; edge < 4; edge++)
            {
                Vector2[] src = (edge & 1) == 0 ? polyA : polyB;
                Vector2[] dst = (edge & 1) == 0 ? polyB : polyA;
                int outCount = 0;
                if(n > 0)
                {
                    Vector2 prev = src[n - 1];
                    bool prevIn = IsInsideClipEdge(prev, edge, w, h);
                    for(int i = 0; i < n; i++)
                    {
                        Vector2 cur = src[i];
                        bool curIn = IsInsideClipEdge(cur, edge, w, h);
                        if(curIn)
                        {
                            if(!prevIn) dst[outCount++] = IntersectClipEdge(prev, cur, edge, w, h);
                            dst[outCount++] = cur;
                        }
                        else if(prevIn)
                        {
                            dst[outCount++] = IntersectClipEdge(prev, cur, edge, w, h);
                        }
                        prev = cur;
                        prevIn = curIn;
                    }
                }
                n = outCount;
                if(n == 0) return 0;
            }
            return n;
        }

        static bool IsInsideClipEdge(Vector2 p, int edge, float w, float h)
        {
            switch(edge)
            {
                case 0: return p.x >= 0f;
                case 1: return p.x <= w;
                case 2: return p.y >= 0f;
                default: return p.y <= h;
            }
        }

        static Vector2 IntersectClipEdge(Vector2 a, Vector2 b, int edge, float w, float h)
        {
            float t;
            switch(edge)
            {
                case 0: t = (0f - a.x) / (b.x - a.x); return new Vector2(0f, a.y + t * (b.y - a.y));
                case 1: t = (w - a.x) / (b.x - a.x); return new Vector2(w, a.y + t * (b.y - a.y));
                case 2: t = (0f - a.y) / (b.y - a.y); return new Vector2(a.x + t * (b.x - a.x), 0f);
                default: t = (h - a.y) / (b.y - a.y); return new Vector2(a.x + t * (b.x - a.x), h);
            }
        }

        static void EmitClippedTriangle(Vector2 v0, Vector2 v1, Vector2 v2, float w, float h, Vector2[] bufA, Vector2[] bufB)
        {
            float minX = Mathf.Min(v0.x, Mathf.Min(v1.x, v2.x));
            float maxX = Mathf.Max(v0.x, Mathf.Max(v1.x, v2.x));
            if(maxX < 0f || minX > w) return;
            float minY = Mathf.Min(v0.y, Mathf.Min(v1.y, v2.y));
            float maxY = Mathf.Max(v0.y, Mathf.Max(v1.y, v2.y));
            if(maxY < 0f || minY > h) return;

            if(minX >= 0f && maxX <= w && minY >= 0f && maxY <= h)
            {
                GL.Vertex3(v0.x, v0.y, 0f);
                GL.Vertex3(v1.x, v1.y, 0f);
                GL.Vertex3(v2.x, v2.y, 0f);
                return;
            }

            int count = ClipPolygonRect(v0, v1, v2, w, h, bufA, bufB);
            for(int i = 1; i + 1 < count; i++)
            {
                GL.Vertex3(bufA[0].x, bufA[0].y, 0f);
                GL.Vertex3(bufA[i].x, bufA[i].y, 0f);
                GL.Vertex3(bufA[i + 1].x, bufA[i + 1].y, 0f);
            }
        }

        static void DrawClippedCircle(Vector2 center, float radius, float w, float h, int segments = 36)
        {
            if(center.x + radius < 0f || center.x - radius > w || center.y + radius < 0f || center.y - radius > h) return;
            float step = Mathf.PI * 2f / segments;
            Vector2 prev = new Vector2(center.x + radius, center.y);
            for(int i = 1; i <= segments; i++)
            {
                float ang = i * step;
                Vector2 next = new Vector2(center.x + Mathf.Cos(ang) * radius, center.y + Mathf.Sin(ang) * radius);
                Vector2 a = prev, b = next;
                if(ClipLineRect(ref a, ref b, w, h))
                {
                    GL.Vertex3(a.x, a.y, 0f);
                    GL.Vertex3(b.x, b.y, 0f);
                }
                prev = next;
            }
        }

        void DrawCanvas(Rect canvas)
        {
            GUI.Box(canvas, GUIContent.none);
            GUI.BeginGroup(canvas);
            try
            {
                var ev = Event.current;
                float cw = canvas.width;
                float ch = canvas.height;
                float side = Mathf.Max(1, Mathf.Min(cw, ch) - 16) * zoom;
                var image = new Rect((cw - side) * 0.5f + pan.x, (ch - side) * 0.5f + pan.y, side, side);
                bool hovering = new Rect(0, 0, cw, ch).Contains(ev.mousePosition);
                if(ev.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(image, new Color(0.25f, 0.25f, 0.25f));
                    if(background != null) GUI.DrawTexture(image, background, ScaleMode.StretchToFill, false);
                    if(indices != null)
                    {
                        if(showWire || selectedCount > 0) UpdateScreenCache(image);
                        Material mat = OverlayMaterial();
                        if(mat != null)
                        {
                            mat.SetPass(0);
                            if(selectedCount > 0)
                            {
                                GL.Begin(GL.TRIANGLES);
                                GL.Color(new Color(1, 0.55f, 0, 0.45f));
                                for(int t = 0; t < texOwner.Length; t++) if(selected[texOwner[t]])
                                {
                                    Vector2 v0 = screenUV[texTris[t * 3]];
                                    Vector2 v1 = screenUV[texTris[t * 3 + 1]];
                                    Vector2 v2 = screenUV[texTris[t * 3 + 2]];
                                    EmitClippedTriangle(v0, v1, v2, cw, ch, clipPolyA, clipPolyB);
                                }
                                GL.End();
                            }
                            if(showWire && lines != null)
                            {
                                ClipWire(cw, ch);
                                GL.Begin(GL.LINES);
                                GL.Color(new Color(1, 0.15f, 0.15f, 0.85f));
                                for(int i = 0; i < lineCount; i++) GL.Vertex3(lines[i].x, lines[i].y, 0f);
                                GL.End();
                            }
                            if(hovering && !panning && selected != null)
                            {
                                GL.Begin(GL.LINES);
                                GL.Color(erase && painting ? new Color(0.4f, 0.8f, 1f, 0.9f) : new Color(1f, 1f, 1f, 0.9f));
                                DrawClippedCircle(ev.mousePosition, brushSize, cw, ch);
                                GL.End();
                            }
                        }
                    }
                }
                if(ev.type == EventType.MouseMove && hovering) Repaint();
                if(ev.type == EventType.KeyDown && hovering && (ev.keyCode == KeyCode.LeftBracket || ev.keyCode == KeyCode.RightBracket))
                {
                    brushSize = Mathf.Clamp(brushSize * (ev.keyCode == KeyCode.RightBracket ? 1.25f : 0.8f), MinBrush, MaxBrush);
                    ev.Use(); Repaint();
                }
                if(ev.type == EventType.ScrollWheel && hovering)
                {
                    float next = Mathf.Clamp(zoom * Mathf.Pow(1.12f, -ev.delta.y), 0.25f, 16);
                    Vector2 center = new Vector2(canvas.width, canvas.height) * 0.5f;
                    pan = ev.mousePosition - center - (ev.mousePosition - center - pan) * (next / zoom);
                    zoom = next; ev.Use(); Repaint();
                }
                if(ev.type == EventType.MouseDown && hovering && ev.button == 2) { panning = true; ev.Use(); }
                if(ev.type == EventType.MouseDrag && panning) { pan += ev.delta; ev.Use(); Repaint(); }
                if(ev.type == EventType.MouseDown && hovering && ev.button == 0 && selected != null)
                { Remember(); painting = true; erase = ev.shift; hasLastPaint = false; }
                if(painting && hovering && (ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag))
                {
                    Vector2 p = new Vector2((ev.mousePosition.x - image.x) / side, 1 - (ev.mousePosition.y - image.y) / side);
                    PaintStroke(p, brushSize / side);
                    ev.Use(); Repaint();
                }
                if(ev.rawType == EventType.MouseUp) { painting = false; panning = false; hasLastPaint = false; }
            }
            finally { GUI.EndGroup(); }
        }

        // The mask of the current selection, from the same geometry as the preview and picking.
        Color32[] RasterizeSelection(int size, int expand)
        {
            var picked = new bool[texOwner.Length];
            for(int t = 0; t < picked.Length; t++) picked[t] = selected[texOwner[t]];
            return Rasterize(texUv, texTris, picked, size, expand, uvOutside);
        }

        static int Wrap(int i, int size) { return i < 0 ? i + size : i >= size ? i - size : i; }

        // Extends lo..hi by the x range of the edge inside pixel row y.
        static void RowSpan(Vector2 a, Vector2 b, int y, ref float lo, ref float hi)
        {
            if(Mathf.Max(a.y, b.y) < y || Mathf.Min(a.y, b.y) > y + 1) return;
            float dy = b.y - a.y, t0 = 0f, t1 = 1f;
            if(dy != 0f) { t0 = Mathf.Clamp01((y - a.y) / dy); t1 = Mathf.Clamp01((y + 1 - a.y) / dy); }
            float p = a.x + (b.x - a.x) * t0, q = a.x + (b.x - a.x) * t1;
            lo = Mathf.Min(lo, Mathf.Min(p, q)); hi = Mathf.Max(hi, Mathf.Max(p, q));
        }

        // wrap: the expansion continues at the opposite border, as the repeat sampler reads it.
        internal static Color32[] Rasterize(Vector2[] coords, int[] tris, bool[] selection, int size, int expand, bool wrap)
        {
            var black = new bool[size * size];
            Vector2[] offsets = { new Vector2(.25f, .25f), new Vector2(.75f, .25f), new Vector2(.25f, .75f), new Vector2(.75f, .75f) };
            for(int t = 0; t < selection.Length; t++) if(selection[t])
            {
                Vector2 a = coords[tris[t * 3]] * size, b = coords[tris[t * 3 + 1]] * size, c = coords[tris[t * 3 + 2]] * size;
                int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), 0, size - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))), 0, size - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), 0, size - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))), 0, size - 1);
                // Wide triangles are narrowed row by row: a thin one across the texture covers few of its bounding pixels.
                bool narrow = x1 - x0 > 8;
                for(int y = y0; y <= y1; y++)
                {
                    int from = x0, to = x1;
                    if(narrow)
                    {
                        float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
                        RowSpan(a, b, y, ref lo, ref hi); RowSpan(b, c, y, ref lo, ref hi); RowSpan(c, a, y, ref lo, ref hi);
                        if(lo > hi) continue;
                        from = Mathf.Max(x0, Mathf.FloorToInt(lo) - 1); to = Mathf.Min(x1, Mathf.CeilToInt(hi) + 1);
                    }
                    for(int x = from; x <= to; x++)
                    {
                        if(black[y * size + x]) continue;
                        foreach(var offset in offsets) if(Inside(new Vector2(x, y) + offset, a, b, c)) { black[y * size + x] = true; break; }
                    }
                }
            }
            if(expand > 0)
            {
                var temp = new bool[black.Length];
                int first = wrap ? -expand : 0;
                // Sliding windows: O(pixel count), independent of padding radius.
                for(int y = 0; y < size; y++)
                {
                    int sum = 0;
                    for(int x = first; x < size + expand; x++)
                    {
                        if((wrap || x < size) && black[y * size + Wrap(x, size)]) sum++;
                        int remove = x - 2 * expand - 1;
                        if(remove >= first && black[y * size + Wrap(remove, size)]) sum--;
                        if(x >= expand) temp[y * size + x - expand] = sum > 0;
                    }
                }
                // All columns together, row by row: walking down single columns misses the cache on every pixel.
                var sums = new int[size];
                for(int y = first; y < size + expand; y++)
                {
                    if(wrap || y < size)
                    {
                        int row = Wrap(y, size) * size;
                        for(int x = 0; x < size; x++) if(temp[row + x]) sums[x]++;
                    }
                    int remove = y - 2 * expand - 1;
                    if(remove >= first)
                    {
                        int row = Wrap(remove, size) * size;
                        for(int x = 0; x < size; x++) if(temp[row + x]) sums[x]--;
                    }
                    if(y >= expand)
                    {
                        int row = (y - expand) * size;
                        for(int x = 0; x < size; x++) black[row + x] = sums[x] > 0;
                    }
                }
            }
            var pixels = new Color32[black.Length];
            for(int i = 0; i < pixels.Length; i++) { byte v = black[i] ? (byte)0 : (byte)255; pixels[i] = new Color32(v, v, v, 255); }
            return pixels;
        }

        string DefaultMaskName()
        {
            string suffix = FileSuffixes[target];
            if(source == null) return "Avatar" + suffix;
            Transform avatar = null;
            // No dependency on the VRChat SDK: prefer its descriptor, then the top-most Animator.
            for(Transform t = source.transform; t != null; t = t.parent)
            {
                bool descriptor = false;
                foreach(Component component in t.GetComponents<Component>())
                    if(component != null && component.GetType().Name == "VRCAvatarDescriptor") { descriptor = true; break; }
                if(descriptor) { avatar = t; break; }
                if(t.GetComponent<Animator>() != null) avatar = t;
            }
            if(avatar == null) avatar = source.transform.root;
            string name = avatar.name;
            foreach(char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim().TrimEnd('.');
            return (string.IsNullOrEmpty(name) ? "Avatar" : name) + suffix;
        }

        void Export()
        {
            if(!ConfirmBinding() || selected == null || !material.HasProperty(Properties[target])) return;
            string fileName = SanitizeName(saveName);
            if(string.IsNullOrEmpty(fileName)) fileName = SanitizeName(DefaultMaskName());
            EnsureLibraryFolder();
            string path = LibraryFolder + "/" + fileName + ".png";
            if(File.Exists(path) && !EditorUtility.DisplayDialog(MaskText.T("名稱已存在"),
                string.Format(MaskText.T("已經有名為「{0}」的遮罩。要覆蓋嗎？使用它的材質也會一起更新。"), fileName),
                MaskText.T("覆蓋"), MaskText.T("取消"))) return;
            if(background != null && AssetDatabase.LoadAssetAtPath<Texture>(path) == background) { EditorUtility.DisplayDialog(MaskText.T("無法覆蓋"), MaskText.T("請勿覆蓋目前作為背景的主貼圖。"), MaskText.T("確定")); return; }
            Texture2D tex = null;
            try
            {
                EditorUtility.DisplayProgressBar(MaskText.T("輸出遮罩"), MaskText.T("填入 UV 三角面與擴張邊界…"), .3f);
                int size = Sizes[sizeIndex];
                tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
                tex.SetPixels32(RasterizeSelection(size, padding)); tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Default; importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.None;
                // The shaders read the red channel only. High quality compression on other platforms; PC uses BC4 below.
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.maxTextureSize = size; importer.mipmapEnabled = true;
                importer.streamingMipmaps = true;
                // The shaders sample masks with lilToon's shared repeat sampler; match it so preview and result agree.
                importer.wrapMode = TextureWrapMode.Repeat; importer.filterMode = FilterMode.Bilinear;
                importer.userData = MakeLibraryMeta(target, mesh, indices);
                // PC: single-channel BC4 (4 bits per pixel, half of BC7, and finer gray steps for a one-channel image).
                // The PNG on disk stays a black / white image; the shaders read .r, which BC4 stores exactly as before.
                // Other platforms keep the default compression.
                TextureImporterPlatformSettings pc = importer.GetPlatformTextureSettings("Standalone");
                pc.overridden = true;
                pc.format = TextureImporterFormat.BC4;
                pc.maxTextureSize = size;
                importer.SetPlatformTextureSettings(pc);
                importer.SaveAndReimport();
                exported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if(exported == null) throw new InvalidOperationException("遮罩匯入失敗，材質未套用。");
                if(Apply()) EditorGUIUtility.PingObject(exported);
            }
            catch(Exception ex) { Debug.LogException(ex); EditorUtility.DisplayDialog(MaskText.T("輸出失敗"), MaskText.T(ex.Message), MaskText.T("確定")); }
            finally { if(tex != null) DestroyImmediate(tex); EditorUtility.ClearProgressBar(); }
        }

        static bool Exceeds64TextureBudget(Material m)
        {
            if(m == null || m.shader == null || !m.HasProperty("_MCR_Active")) return false;
            if(!m.HasProperty("_MCR_SkinEnable") || m.GetFloat("_MCR_SkinEnable") <= 0.5f) return false;
            bool usesDepth = (m.HasProperty("_MCR_OccEnable") && m.GetFloat("_MCR_OccEnable") >= 0.5f)
                || (m.HasProperty("_MCR_ShadowEnable") && m.GetFloat("_MCR_ShadowEnable") >= 0.5f)
                || (m.HasProperty("_MCR_DepthRimEnable") && m.GetFloat("_MCR_DepthRimEnable") >= 0.5f);
            bool useIndent = m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f;
            // Same rule as the core check: an assigned _MCR_IndentMask counts whenever Skin Press is on, whatever the
            // mask source, because _MCR_MASKS_ON (and so the texture slot) is enabled for it.
            bool useIndentMask = useIndent;
            bool hasMasks = false;
            foreach(string prop in new[] { "_MCR_GlobalMask", "_MCR_OccMask", "_MCR_ShadowMask", "_MCR_UzuMask" })
            {
                if(m.HasProperty(prop) && m.GetTexture(prop) != null) { hasMasks = true; break; }
            }
            if(!hasMasks && useIndentMask && m.HasProperty("_MCR_IndentMask") && m.GetTexture("_MCR_IndentMask") != null)
            {
                hasMasks = true;
            }
            if(!hasMasks && m.HasProperty("_MCR_DropletMask") && m.GetTexture("_MCR_DropletMask") != null && m.GetFloat("_MCR_DropletEnable") > 0.5f)
            {
                hasMasks = true;
            }
            if(!hasMasks) return false;
            string sn = m.shader.name;
            if(sn.IndexOf("Lite", StringComparison.OrdinalIgnoreCase) >= 0 ||
               sn.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0 ||
               sn.IndexOf("Gem", StringComparison.OrdinalIgnoreCase) >= 0 ||
               sn.IndexOf("OutlineOnly", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            bool isRefraction = sn.IndexOf("Refraction", StringComparison.OrdinalIgnoreCase) >= 0;
            if(!usesDepth && !(isRefraction && useIndent)) return false;
            return sn.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   isRefraction ||
                   sn.IndexOf("Overlay", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (sn.IndexOf("Multi", StringComparison.OrdinalIgnoreCase) >= 0 && m.renderQueue >= 2450);
        }

        static string BudgetWarningText(Material m)
        {
            bool indentMask = m != null
                && m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f
                && m.HasProperty("_MCR_IndentMask") && m.GetTexture("_MCR_IndentMask") != null;
            if(indentMask)
                return MaskText.T("此半透明／折射材質同時開啟「部位細節」、肌膚按壓凹陷與專用遮罩可能超過 GPU 的 64 貼圖限制。建議將凹陷遮罩改用「共用整體遮罩 G 通道」（並清除專用遮罩），或改用不透明／Cutout 材質。");
            return MaskText.T("此半透明／折射材質同時開啟「部位細節」與一般遮罩可能超過 GPU 的 64 貼圖限制。請關閉其中一項或改用不透明材質。");
        }

        bool ApplySaved()
        {
            if(savedMask == null || !ConfirmBinding() || !material.HasProperty(Properties[target])) return false;
            if(background != null && savedMask == background)
            {
                ShowNotification(new GUIContent(MaskText.T("這張是目前材質的主貼圖，不是遮罩。")));
                return false;
            }
            exported = savedMask;
            if(!Apply()) return false;
            EditorGUIUtility.PingObject(savedMask);
            return true;
        }

        //------------------------------------------------------------------------------------------
        // Mask library: every generated mask is saved by name in one folder, with what it was made for in the
        // importer's userData, so it can be applied again from a list instead of searched for among the textures.

        internal const string LibraryFolder = "Assets/lilMCR/MaskLibrary";
        const string MetaTag = "lilMCRMask";

        internal sealed class LibraryEntry
        {
            public string Path, Name, Mesh;
            public int Target = -1, Triangles = -1;
            public DateTime Time;
        }

        static void EnsureLibraryFolder()
        {
            if(AssetDatabase.IsValidFolder(LibraryFolder)) return;
            if(!AssetDatabase.IsValidFolder("Assets/lilMCR")) AssetDatabase.CreateFolder("Assets", "lilMCR");
            AssetDatabase.CreateFolder("Assets/lilMCR", "MaskLibrary");
        }

        static string SanitizeName(string name)
        {
            if(name == null) return "";
            foreach(char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim().TrimEnd('.');
        }

        static string MakeLibraryMeta(int maskTarget, Mesh m, int[] tris)
        {
            string meshName = m != null ? m.name.Replace("|", "_") : "";
            return MetaTag + "|" + maskTarget + "|" + (tris != null ? tris.Length / 3 : -1) + "|" + meshName;
        }

        internal static List<LibraryEntry> LoadLibrary()
        {
            var list = new List<LibraryEntry>();
            if(!AssetDatabase.IsValidFolder(LibraryFolder)) return list;
            foreach(string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { LibraryFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var entry = new LibraryEntry { Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path), Mesh = "" };
                var importer = AssetImporter.GetAtPath(path);
                string[] meta = importer != null && importer.userData != null ? importer.userData.Split('|') : new string[0];
                if(meta.Length >= 4 && meta[0] == MetaTag)
                {
                    int.TryParse(meta[1], out entry.Target);
                    int.TryParse(meta[2], out entry.Triangles);
                    entry.Mesh = meta[3];
                }
                try { entry.Time = File.GetLastWriteTime(path); } catch(Exception) { entry.Time = DateTime.MinValue; }
                list.Add(entry);
            }
            return list;
        }

        internal string CurrentMeshName { get { return mesh != null ? mesh.name : null; } }
        internal int CurrentTriangles { get { return indices != null ? indices.Length / 3 : -1; } }
        internal bool CanEditSelection { get { return selected != null; } }
        internal static string TargetLabel(int maskTarget)
        {
            return maskTarget >= 0 && maskTarget < Targets.Length ? MaskText.T(Targets[maskTarget]) : MaskText.T("未知用途");
        }

        // One click in the list: the mask goes to the slot it was made for (its own target), on the current material.
        internal void ApplyLibraryEntry(LibraryEntry entry)
        {
            if(!ConfirmBinding()) return;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(entry.Path);
            if(tex == null) return;
            if(entry.Target >= 0 && entry.Target < Properties.Length) target = entry.Target;
            if(material == null || !material.HasProperty(Properties[target]))
            {
                ShowNotification(new GUIContent(MaskText.T("目前材質沒有這個遮罩欄位。請先選擇模型與材質槽。")));
                Repaint();
                return;
            }
            savedMask = tex;
            if(!ApplySaved()) return;
            ShowNotification(new GUIContent(string.Format(MaskText.T("已套用「{0}」。"), entry.Name)));
            Repaint();
        }

        // "Edit": the mask's black area becomes the selection again; generating saves under the same name.
        internal void EditLibraryEntry(LibraryEntry entry)
        {
            if(!ConfirmBinding()) return;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(entry.Path);
            if(tex == null || selected == null) return;
            if(entry.Target >= 0 && entry.Target < Properties.Length) target = entry.Target;
            LoadSelectionFromMask(tex);
            saveName = entry.Name;
            ShowNotification(new GUIContent(string.Format(MaskText.T("已把「{0}」讀回成選取範圍。"), entry.Name)));
        }

        internal static bool DeleteLibraryEntry(LibraryEntry entry)
        {
            if(!EditorUtility.DisplayDialog(MaskText.T("刪除遮罩"),
                string.Format(MaskText.T("要刪除「{0}」嗎？正在使用它的材質會失去這張遮罩。"), entry.Name),
                MaskText.T("刪除"), MaskText.T("取消"))) return false;
            return AssetDatabase.DeleteAsset(entry.Path);
        }

        sealed class MaskLibraryPopup : PopupWindowContent
        {
            readonly UvMaskWindow owner;
            List<LibraryEntry> entries;
            Vector2 scroll;

            public MaskLibraryPopup(UvMaskWindow owner) { this.owner = owner; Refresh(); }

            void Refresh()
            {
                entries = LoadLibrary();
                string meshName = owner.CurrentMeshName;
                // This model's masks first, newest first.
                entries.Sort((a, b) =>
                {
                    bool am = meshName != null && a.Mesh == meshName, bm = meshName != null && b.Mesh == meshName;
                    if(am != bm) return am ? -1 : 1;
                    return b.Time.CompareTo(a.Time);
                });
            }

            private GUIStyle entryStyle;

            public override Vector2 GetWindowSize()
            {
                int rows = entries == null ? 0 : entries.Count;
                return new Vector2(420, Mathf.Clamp(34 + Mathf.Max(rows, 1) * 38, 80, 440));
            }

            public override void OnGUI(Rect rect)
            {
                EditorGUILayout.LabelField(MaskText.T("已儲存的遮罩"), EditorStyles.boldLabel);
                if(entries.Count == 0)
                {
                    EditorGUILayout.LabelField(MaskText.T("還沒有儲存的遮罩。用「生成並套用」生成後會出現在這裡。"), EditorStyles.wordWrappedMiniLabel);
                    return;
                }
                string meshName = owner.CurrentMeshName;
                int tris = owner.CurrentTriangles;
                scroll = EditorGUILayout.BeginScrollView(scroll);
                if(entryStyle == null)
                    entryStyle = new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft, richText = false, wordWrap = false, fixedHeight = 34 };
                foreach(LibraryEntry e in entries)
                {
                    bool sameMesh = meshName != null && e.Mesh == meshName;
                    bool uvMismatch = sameMesh && e.Triangles >= 0 && tris >= 0 && e.Triangles != tris;
                    string info = TargetLabel(e.Target) + "　" + (string.IsNullOrEmpty(e.Mesh) ? "" : e.Mesh)
                        + (sameMesh ? (uvMismatch ? "　" + MaskText.T("（網格已改變）") : "　" + MaskText.T("（目前模型）")) : "");
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        var content = new GUIContent(e.Name + "\n" + info, MaskText.T("按一下直接套用到目前材質。"));
                        if(GUILayout.Button(content, entryStyle)) { owner.ApplyLibraryEntry(e); editorWindow.Close(); GUIUtility.ExitGUI(); }
                        using(new EditorGUI.DisabledScope(!owner.CanEditSelection))
                            if(GUILayout.Button(new GUIContent(MaskText.T("編輯"), MaskText.T("把遮罩的黑色部分讀回成橘色選取，可以再修改後用同一個名稱重新生成。")), GUILayout.Width(52), GUILayout.Height(34)))
                            { owner.EditLibraryEntry(e); editorWindow.Close(); GUIUtility.ExitGUI(); }
                        if(GUILayout.Button(new GUIContent("✕", MaskText.T("刪除這個遮罩。")), GUILayout.Width(26), GUILayout.Height(34)))
                        {
                            // The confirmation dialog takes the focus away and closes the popup; it is reopened afterwards.
                            DeleteLibraryEntry(e);
                            editorWindow.Close();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                EditorGUILayout.EndScrollView();
            }
        }

        // Black (red < 0.5) at a triangle's UV centroid selects it. The texture is read through a render texture so
        // compressed or non-readable imports work too.
        void LoadSelectionFromMask(Texture2D tex)
        {
            if(tex == null || selected == null) return;
            bool[] picked = ReadMaskSelection(tex, uv, indices);
            Remember();
            for(int t = 0; t < selected.Length; t++) SetSelected(t, picked[t]);
            Repaint();
        }

        internal static bool[] ReadMaskSelection(Texture tex, Vector2[] coords, int[] tris)
        {
            int w = tex.width, h = tex.height;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var read = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            Color32[] pixels;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                read.Apply();
                pixels = read.GetPixels32();
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(rt); DestroyImmediate(read); }
            var result = new bool[tris.Length / 3];
            for(int t = 0; t < result.Length; t++)
            {
                Vector2 c = (coords[tris[t * 3]] + coords[tris[t * 3 + 1]] + coords[tris[t * 3 + 2]]) / 3f;
                int x = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(c.x, 1f) * w), 0, w - 1);
                int y = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(c.y, 1f) * h), 0, h - 1);
                result[t] = pixels[y * w + x].r < 128;
            }
            return result;
        }

        bool Apply()
        {
            if(exported == null || !ConfirmBinding() || material == null || !material.HasProperty(Properties[target])) return false;
            if(!EditorUtility.IsPersistent(material))
            {
                ShowNotification(new GUIContent(MaskText.T("目前槽位為暫存預覽材質，請先關閉預覽後再套用。")));
                return false;
            }
            Undo.RecordObject(material, "Apply lilMCR UV mask");
            string prop = Properties[target];
            material.SetTexture(prop, exported);
            if(material.GetTexture(prop) != exported) return false;
            // The Skin Press mask only counts for _MCR_MASKS_ON while Skin Press is on (same rule as the core sync).
            bool indentOff = prop == "_MCR_IndentMask" && (!material.HasProperty("_MCR_IndentEnable") || material.GetFloat("_MCR_IndentEnable") <= 0.5f);
            // The droplet mask counts only while the droplets are on.
            bool dropletOff = prop == "_MCR_DropletMask" && (!material.HasProperty("_MCR_DropletEnable") || material.GetFloat("_MCR_DropletEnable") <= 0.5f);
            if(prop.StartsWith("_MCR_") && prop != "_MCR_SkinMask" && prop != "_MCR_CasterMask" && !indentOff && !dropletOff) material.EnableKeyword("_MCR_MASKS_ON");
            if(prop == "_MCR_CasterMask" || prop == "_lilMCRPCSS_CasterMask") material.DisableKeyword("_MCR_NO_CASTER_MASK");
            if(material.HasProperty(prop + "Amount")) material.SetFloat(prop + "Amount", 1);
            if(target == 0 || target == 3) { material.SetTextureScale(prop, Vector2.one); material.SetTextureOffset(prop, Vector2.zero); }
            if(target == 1 && material.HasProperty("_MCR_OccMaskFlip")) material.SetFloat("_MCR_OccMaskFlip", 0);
            if(target == IndentTarget && material.HasProperty("_MCR_IndentMaskSource")) material.SetFloat("_MCR_IndentMaskSource", 0);
            if(Exceeds64TextureBudget(material))
                Debug.LogWarning("[lilMCR] " + material.name + ": " + BudgetWarningText(material));
            EditorUtility.SetDirty(material); AssetDatabase.SaveAssetIfDirty(material);
            return true;
        }
    }
}
