using System.Collections.Generic;
using liltoon_MCR;

namespace liltoon_MCR.MeshEditor
{
    /// <summary>
    /// 4-language localization table for lilMCR_MeshEditor. Keys are Traditional Chinese and formatted via ML.Current.
    /// </summary>
    internal static class MT
    {
        public static string T(string zh)
        {
            if (zh == null) return null;
            ML.Language lang = ML.Current;
            if (lang == ML.Language.ChineseTraditional || !Table.TryGetValue(zh, out string[] row)) return zh;
            switch (lang)
            {
                case ML.Language.Japanese: return row[1];
                case ML.Language.Korean: return row[2];
                default: return row[0];
            }
        }

        public static string F(string zh, params object[] args)
        {
            return string.Format(T(zh), args);
        }

        // zh -> { en, ja, ko }
        private static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            {
                "網格編輯器",
                new[] { "Mesh Editor", "メッシュ編集", "메시 에디터" }
            },
            {
                "選取 UV 或 Scene 網格三角面以刪除、獨立拆分、翻轉法線或左右鏡像，完整保留骨骼權重、形態鍵與 PhysBone。",
                new[] {
                    "Pick UV or Scene mesh triangles to delete, detach, flip normals, or mirror L↔R while preserving bones, BlendShapes, and PhysBones.",
                    "UV または Scene 上で三角面を選択し、削除・分離・法線反転・左右ミラーを行います。ボーンウェイト・ブレンドシェイプ・PhysBone を維持します。",
                    "UV 또는 Scene에서 메시 삼각면을 선택해 삭제·분리·노멀 반전·좌우 미러링을 수행하며 본 웨이트·블렌드셰이프·PhysBone을 유지합니다."
                }
            },
            {
                "模型 Renderer",
                new[] { "Renderer", "レンダラー", "렌더러" }
            },
            {
                "使用目前選取物件",
                new[] { "Use Selected Object", "選択中を使用", "선택 오브젝트 사용" }
            },
            {
                "重新讀取網格",
                new[] { "Reload Mesh", "メッシュ再読込", "메시 다시 불러오기" }
            },
            {
                "重設視野",
                new[] { "Reset View", "表示リセット", "뷰 초기화" }
            },
            {
                "無材質",
                new[] { "No material", "マテリアルなし", "머티리얼 없음" }
            },
            {
                "材質槽 / Submesh",
                new[] { "Material slot / Submesh", "マテリアルスロット / Submesh", "머티리얼 슬롯 / Submesh" }
            },
            {
                "三角面",
                new[] { "Triangles", "三角形", "삼각형" }
            },
            {
                "UV 島",
                new[] { "UV Islands", "UV アイランド", "UV 아일랜드" }
            },
            {
                "3D 連通塊",
                new[] { "3D Shells", "3D 連結パーツ", "3D 연결 덩어리" }
            },
            {
                "網格",
                new[] { "Wireframe", "ワイヤー", "와이어프레임" }
            },
            {
                "全選",
                new[] { "Select All", "すべて選択", "모두 선택" }
            },
            {
                "清除",
                new[] { "Clear", "クリア", "지우기" }
            },
            {
                "反選",
                new[] { "Invert", "選択反転", "선택 반전" }
            },
            {
                "復原",
                new[] { "Undo", "元に戻す", "실행 취소" }
            },
            {
                "點擊 Scene 選取網格",
                new[] { "Pick in Scene", "Scene クリック選択", "Scene에서 클릭 선택" }
            },
            {
                "按下後可直接在 Scene 視窗左鍵點擊或拖曳選取 3D 網格並同步高亮 UV 圖（Shift 取消，Alt 旋轉視角）。",
                new[] {
                    "When active, left-click or drag in the Scene View to pick 3D triangles and highlight them in UV (Shift removes, Alt orbits).",
                    "オンにすると Scene ビュー上で左クリック／ドラッグして 3D メッシュを選択し、UV 図にリアルタイムで強調表示します（Shift で解除、Alt でカメラ操作）。",
                    "활성화하면 Scene 뷰에서 좌클릭/드래그로 3D 메시를 선택하고 UV 뷰에 즉시 하이라이트합니다(Shift 해제, Alt 카메라 회전)."
                }
            },
            {
                "Scene 高亮顯示",
                new[] { "Scene Highlight", "Scene ハイライト", "Scene 하이라이트" }
            },
            {
                "在 Scene 視窗即時以橘色／青色標記目前 UV 選取與滑鼠懸停的三角面。",
                new[] {
                    "Highlights selected (orange) and hovered (cyan) UV triangles live on the 3D mesh in the Scene View.",
                    "UV 図で選択・ホバー中の三角面を Scene ビュー上の 3D メッシュへリアルタイム表示します。",
                    "UV에서 선택하거나 가리킨 삼각면을 Scene 뷰의 3D 메시 위에 실시간으로 표시합니다."
                }
            },
            {
                "聚焦 Scene",
                new[] { "Focus Scene", "Scene フォーカス", "Scene 포커스" }
            },
            {
                "聚焦 UV",
                new[] { "Focus UV", "UV フォーカス", "UV 포커스" }
            },
            {
                "筆刷大小",
                new[] { "Brush Size", "ブラシサイズ", "브러시 크기" }
            },
            {
                "左鍵拖曳以圓形筆刷選取；Shift＋左鍵取消；[ / ] 調整筆刷大小；中鍵移動；滾輪縮放。",
                new[] {
                    "Left-drag to select, Shift+left-drag to deselect, [ / ] for brush size, middle-drag to pan, wheel to zoom.",
                    "左ドラッグで選択、Shift＋左ドラッグで解除、[ / ] でサイズ変更、中ドラッグで移動、ホイールで拡大縮小。",
                    "왼쪽 드래그로 선택, Shift+드래그로 해제, [ / ] 브러시 크기, 휠 클릭 이동, 스크롤 확대/축소."
                }
            },
            {
                "已選 {0} / {1} 個三角面（涉及 {2} 根骨骼、{3} 個 PhysBone）",
                new[] {
                    "Selected {0} / {1} triangles ({2} weighted bones, {3} linked PhysBone(s))",
                    "選択中 {0} / {1} 三角面（ボーン {2} 本・連動 PhysBone {3} 個）",
                    "선택됨 {0} / {1} 삼각면 (가중 본 {2}개, 연동 PhysBone {3}개)"
                }
            },
            {
                "獨立時從原網格移除",
                new[] { "Remove from Original when Detaching", "分離時に元メッシュから削除", "분리 시 원본 메시에서 제거" }
            },
            {
                "翻轉法線時保留正面（雙面化）",
                new[] { "Keep Original Faces on Flip (Double-Sided)", "法線反転時に表面も残す（両面化）", "노멀 반전 시 앞면 유지(양면화)" }
            },
            {
                "左右鏡像獨立為新物件",
                new[] { "Detach Mirrored Mesh as New Object", "左右ミラー結果を別オブジェクトとして分離", "좌우 미러 결과를 새 오브젝트로 분리" }
            },
            {
                "自動鏡像缺少的骨骼與 VRCPhysBone",
                new[] { "Auto-Mirror Missing Bones & VRCPhysBone", "不足ボーンと VRCPhysBone を自動ミラー", "없는 본과 VRCPhysBone 자동 미러링" }
            },
            {
                "刪除選取面 (Delete)",
                new[] { "Delete Selected", "選択面を削除", "선택 면 삭제" }
            },
            {
                "獨立為新物件 (Detach)",
                new[] { "Detach to New Object", "新規オブジェクトに分離", "새 오브젝트로 분리" }
            },
            {
                "翻轉法線 (Flip Normals)",
                new[] { "Flip Normals", "法線反転", "노멀 반전" }
            },
            {
                "完全獨立（含骨骼）",
                new[] { "Detach with Own Bones", "完全分離（ボーン付き）", "완전 분리 (본 포함)" }
            },
            {
                "獨立為新物件，並複製它用到的骨骼（往上保留到主幹，其餘不用的骨骼不複製）與相關 PhysBone，以 MA Merge Armature 合併回角色。",
                new[] { "Detach as a new object with a copy of the bones it uses (plus their parents up to the main skeleton; unused bones are left out) and the related PhysBones, merged back into the avatar with MA Merge Armature.", "新しいオブジェクトとして分離し、使用しているボーン（親をたどって主幹まで。使わないボーンは除外）と関連する PhysBone を複製して、MA Merge Armature でアバターに統合します。", "새 오브젝트로 분리하고, 사용하는 본(부모를 따라 주 골격까지, 사용하지 않는 본은 제외)과 관련 PhysBone을 복제해 MA Merge Armature로 아바타에 병합합니다." }
            },
            {
                "上下翻轉 180°",
                new[] { "Flip Upside Down 180°", "上下反転 180°", "상하 반전 180°" }
            },
            {
                "以選取部分的中心為軸，沿角色前後方向原地轉半圈（上下顛倒）。",
                new[] { "Turns the selection half a turn in place around the avatar's front-back axis through its centre (upside down).", "選択部分の中心を軸に、アバターの前後方向を軸としてその場で半回転します（上下逆さま）。", "선택 부분의 중심을 기준으로 아바타의 앞뒤 축을 따라 제자리에서 반 바퀴 돌립니다(상하 반전)." }
            },
            {
                "已將 {0} 個三角面原地上下翻轉 180°。（可用 Ctrl+Z 復原）",
                new[] { "Flipped {0} triangles upside down in place (180°). (Ctrl+Z to undo)", "{0} 個の三角面をその場で上下反転（180°）しました。（Ctrl+Z で元に戻せます）", "삼각형 {0}개를 제자리에서 상하 반전(180°)했습니다. (Ctrl+Z로 되돌리기)" }
            },
            {
                "完全獨立只支援有骨骼的 SkinnedMeshRenderer。",
                new[] { "Detach with Own Bones only works on a SkinnedMeshRenderer with bones.", "完全分離はボーンのある SkinnedMeshRenderer のみ対応しています。", "완전 분리는 본이 있는 SkinnedMeshRenderer만 지원합니다." }
            },
            {
                "找不到角色根物件（VRC Avatar Descriptor），無法建立獨立骨架。",
                new[] { "No avatar root (VRC Avatar Descriptor) found, so an own skeleton cannot be created.", "アバターのルート（VRC Avatar Descriptor）が見つからないため、独立したボーンを作成できません。", "아바타 루트(VRC Avatar Descriptor)를 찾을 수 없어 독립 골격을 만들 수 없습니다." }
            },
            {
                "選取的面沒有骨骼權重，無法建立獨立骨架；請改用「獨立為新物件」。",
                new[] { "The selected faces have no bone weights, so an own skeleton cannot be created; use \"Detach to New Object\" instead.", "選択した面にボーンウェイトがないため、独立したボーンを作成できません。「新規オブジェクトに分離」を使ってください。", "선택한 면에 본 웨이트가 없어 독립 골격을 만들 수 없습니다. \"새 오브젝트로 분리\"를 사용하세요." }
            },
            {
                "骨骼不在角色底下，無法建立獨立骨架。",
                new[] { "The bones are not under the avatar, so an own skeleton cannot be created.", "ボーンがアバターの下にないため、独立したボーンを作成できません。", "본이 아바타 아래에 없어 독립 골격을 만들 수 없습니다." }
            },
            {
                "已將 {0} 個三角面完全獨立至「{1}」：複製 {2} 根骨骼、{3} 個 PhysBone，並以 MA Merge Armature 在建置時合併回角色骨架。原物件保留 {4} 個三角面。（可用 Ctrl+Z 復原）",
                new[] { "Fully detached {0} triangles to \"{1}\": copied {2} bones and {3} PhysBones, merged back into the avatar skeleton at build time with MA Merge Armature. {4} triangles remain on the original. (Ctrl+Z to undo)", "{0} 個の三角面を「{1}」に完全分離しました：ボーン {2} 本・PhysBone {3} 個を複製し、ビルド時に MA Merge Armature でアバターのボーンに統合します。元のオブジェクトには {4} 個の三角面が残っています。（Ctrl+Z で元に戻せます）", "삼각형 {0}개를 \"{1}\"(으)로 완전 분리했습니다: 본 {2}개, PhysBone {3}개를 복제했고 빌드 시 MA Merge Armature로 아바타 골격에 병합됩니다. 원본에는 삼각형 {4}개가 남아 있습니다. (Ctrl+Z로 되돌리기)" }
            },
            {
                "已將 {0} 個三角面完全獨立至「{1}」：複製 {2} 根骨骼、{3} 個 PhysBone。未安裝 Modular Avatar，新骨架不會跟著角色動作。原物件保留 {4} 個三角面。（可用 Ctrl+Z 復原）",
                new[] { "Fully detached {0} triangles to \"{1}\": copied {2} bones and {3} PhysBones. Modular Avatar is not installed, so the new skeleton will not follow the avatar. {4} triangles remain on the original. (Ctrl+Z to undo)", "{0} 個の三角面を「{1}」に完全分離しました：ボーン {2} 本・PhysBone {3} 個を複製しました。Modular Avatar が入っていないため、新しいボーンはアバターの動きに追従しません。元のオブジェクトには {4} 個の三角面が残っています。（Ctrl+Z で元に戻せます）", "삼각형 {0}개를 \"{1}\"(으)로 완전 분리했습니다: 본 {2}개, PhysBone {3}개를 복제했습니다. Modular Avatar가 설치되어 있지 않아 새 골격은 아바타를 따라 움직이지 않습니다. 원본에는 삼각형 {4}개가 남아 있습니다. (Ctrl+Z로 되돌리기)" }
            },
            {
                "左右鏡像 (Mirror L↔R)",
                new[] { "Mirror L↔R", "左右ミラー (L↔R)", "좌우 미러 (L↔R)" }
            },
            {
                "找不到 Mesh；請選擇 SkinnedMeshRenderer 或 MeshRenderer。",
                new[] { "Mesh not found; select a SkinnedMeshRenderer or MeshRenderer.", "メッシュが見つかりません。SkinnedMeshRenderer または MeshRenderer を選択してください。", "메시를 찾을 수 없습니다. SkinnedMeshRenderer 또는 MeshRenderer를 선택하세요." }
            },
            {
                "材質槽沒有對應的 Submesh。",
                new[] { "The material slot has no matching submesh.", "このマテリアルスロットに対応する Submesh がありません。", "이 머티리얼 슬롯에 해당하는 Submesh가 없습니다." }
            },
            {
                "選取資料與目前的網格不一致（網格可能已在視窗外被更換），請重新選取。",
                new[] { "The selection does not match the current mesh (it may have been replaced outside this window). Please select again.", "選択データが現在のメッシュと一致しません（ウィンドウ外でメッシュが差し替えられた可能性があります）。もう一度選択してください。", "선택 데이터가 현재 메시와 일치하지 않습니다(창 밖에서 메시가 교체되었을 수 있습니다). 다시 선택하세요." }
            },
            {
                "此槽沒有三角面或尚未載入。",
                new[] { "This submesh has no triangles or failed to load.", "このスロットに三角面がありません。", "이 슬롯에 삼각면이 없습니다." }
            },
            {
                "只支援三角形拓撲。",
                new[] { "Only triangle topology is supported.", "三角形トポロジのみ対応しています。", "삼각형 토폴로지만 지원합니다." }
            },
            {
                "提示：UV 圖可超出 0–1 顯示；點擊 Scene 可直接挑選任何面片。",
                new[] {
                    "Tip: Scene picking works on any triangle regardless of UV range.",
                    "ヒント：Scene クリック選択は UV 範囲を問わず任意の面を選択できます。",
                    "팁: Scene 선택은 UV 범위와 무관하게 모든 면을 직접 고를 수 있습니다."
                }
            },
            {
                "目前未選取任何三角面。",
                new[] { "No triangles are selected.", "三角面が選択されていません。", "선택된 삼각면이 없습니다." }
            },
            {
                "無法刪除整個網格（請至少保留 1 個未選取的三角面，或直接停用 Renderer）。",
                new[] {
                    "Cannot delete every remaining triangle in the mesh (keep at least 1 triangle or disable the Renderer).",
                    "メッシュの全三角面は削除できません（1 つ以上残すか Renderer を無効にしてください）。",
                    "메시의 모든 삼각면을 삭제할 수 없습니다 (최소 1개 남기거나 Renderer를 비활성화하세요)."
                }
            },
            {
                "已刪除 {0} 個三角面，剩餘 {1} 個；骨骼與 {2} 個 PhysBone 綁定保持完整。（可用 Ctrl+Z 復原）",
                new[] {
                    "Deleted {0} triangles ({1} remaining); bones and {2} PhysBone chain(s) kept intact. (Ctrl+Z to undo)",
                    "{0} 個の三角面を削除（残り {1}）。ボーンと {2} 個の PhysBone は維持されています。（Ctrl+Z で元に戻せます）",
                    "{0}개의 삼각면을 삭제했습니다(남은 {1}개). 본과 {2}개 PhysBone 연동이 유지됩니다. (Ctrl+Z로 실행 취소)"
                }
            },
            {
                "已獨立 {0} 個三角面至「{1}」，原物件保留 {2} 個；骨骼與 {3} 個 PhysBone 連動完整。（可用 Ctrl+Z 復原）",
                new[] {
                    "Detached {0} triangles to '{1}' ({2} kept on source); bones and {3} PhysBone chain(s) remain bound. (Ctrl+Z to undo)",
                    "{0} 個の三角面を「{1}」へ分離しました（元 {2} 個残存）。ボーンと {3} 個の PhysBone 連動はそのまま維持されます。（Ctrl+Z で元に戻せます）",
                    "{0}개 삼각면을 '{1}'(으)로 분리했습니다(원본 {2}개 유지). 본 및 {3}개 PhysBone 연동이 유지됩니다. (Ctrl+Z로 실행 취소)"
                }
            },
            {
                "已翻轉 {0} 個三角面法線（邊界頂點已自動拆離、{1}；骨骼／形態鍵／{2} 個 PhysBone 完整保留）。",
                new[] {
                    "Flipped normals on {0} triangles (boundary vertices split cleanly, {1}; bones, BlendShapes, and {2} PhysBone chain(s) preserved).",
                    "{0} 個の三角面の法線を反転しました（境界頂点を自動分離、{1}、ボーン／シェイプキー／PhysBone {2} 個を維持）。",
                    "{0}개 삼각면의 노멀을 반전했습니다(경계 정점 자동 분리, {1}, 본·블렌드셰이프·PhysBone {2}개 유지)."
                }
            },
            {
                "雙面模式",
                new[] { "double-sided", "両面化", "양면 모드" }
            },
            {
                "單面翻轉",
                new[] { "single-sided flip", "片面反転", "단면 반전" }
            },
            {
                "已左右鏡像 {0} 個三角面（對應 {1} 根骨骼、新建 {2} 根對稱骨骼、鏡像 {3} 個 PhysBone）。",
                new[] {
                    "Mirrored {0} triangles L↔R ({1} bones remapped, {2} new mirror bone(s) created, {3} PhysBone(s) mirrored).",
                    "{0} 個の三角面を左右ミラーしました（ボーン {1} 本対応、新規ボーン {2} 本、PhysBone {3} 個ミラー）。",
                    "{0}개 삼각면을 좌우 미러링했습니다(본 {1}개 매핑, 새 본 {2}개 생성, PhysBone {3}개 미러링)."
                }
            },
            {
                "目前已經是原版網格，或找不到原版網格資產紀錄。",
                new[] {
                    "This renderer is already using the original mesh, or no original mesh asset record was found.",
                    "すでに元のメッシュを使用しているか、元メッシュの記録が見つかりません。",
                    "이미 원본 메시를 사용 중이거나 원본 메시 기록을 찾을 수 없습니다."
                }
            },
            {
                "已一鍵換回原版網格「{0}」（{1}）。（可用 Ctrl+Z 復原）",
                new[] {
                    "Restored original mesh '{0}' ({1}). (Ctrl+Z to undo)",
                    "元のメッシュ「{0}」（{1}）に復元しました。（Ctrl+Z で元に戻せます）",
                    "원본 메시 '{0}'({1})로 복원했습니다. (Ctrl+Z로 실행 취소)"
                }
            },
            {
                "原版網格：{0}",
                new[] {
                    "Original Mesh: {0}",
                    "元のメッシュ：{0}",
                    "원본 메시: {0}"
                }
            },
            {
                "目前為原版網格（或尚無編輯紀錄）",
                new[] {
                    "Using original mesh (or no edit history)",
                    "元のメッシュ使用中（または編集履歴なし）",
                    "원본 메시 사용 중 (또는 편집 기록 없음)"
                }
            },
            {
                "換回原版網格",
                new[] {
                    "Restore Original Mesh",
                    "元のメッシュに戻す",
                    "원본 메시 복원"
                }
            },
            {
                "將目前物件的 Mesh 一鍵切回編輯前的原版網格資產（支援 Ctrl+Z 復原，不刪除已產生的資產）。",
                new[] {
                    "One-click switch back to the original mesh asset before editing (supports Ctrl+Z undo; keeps generated assets).",
                    "編集前の元のメッシュアセットへワンクリックで切り替えます（Ctrl+Z で元に戻せます。生成済みアセットは削除しません）。",
                    "편집 전 원본 메시 에셋으로 한 번에 되돌립니다 (Ctrl+Z 실행 취소 지원, 생성된 에셋은 삭제하지 않음)."
                }
            },
            {
                "請先退出播放模式再編輯 Mesh。",
                new[] {
                    "Exit Play Mode before editing meshes.",
                    "メッシュを編集する前に再生モードを終了してください。",
                    "메시를 편집하기 전에 플레이 모드를 종료하세요."
                }
            },
            {
                "所選 Submesh 不是三角形拓撲，無法執行此操作。",
                new[] {
                    "The selected submesh is not made of triangles, so this operation cannot be used.",
                    "選択した Submesh は三角形で構成されていないため、この操作は実行できません。",
                    "선택한 Submesh가 삼각형으로 구성되어 있지 않아 이 작업을 실행할 수 없습니다."
                }
            },
            {
                "此網格包含非三角形（Lines/Points/Quads）Submesh；為避免損壞未編輯拓撲，此操作不支援混合拓撲網格。",
                new[] {
                    "This mesh has a submesh that is not made of triangles (Lines/Points/Quads). To avoid damaging it, this operation does not support meshes with mixed topology.",
                    "このメッシュには三角形以外（Lines/Points/Quads）の Submesh が含まれています。未編集部分の破損を防ぐため、この操作は混在トポロジーのメッシュに対応していません。",
                    "이 메시에는 삼각형이 아닌(Lines/Points/Quads) Submesh가 포함되어 있습니다. 편집하지 않은 부분의 손상을 막기 위해 이 작업은 혼합 토폴로지 메시를 지원하지 않습니다."
                }
            }
        };
    }
}
