using System.Collections.Generic;
using System.Runtime.CompilerServices;
using liltoon_MCR;

[assembly: InternalsVisibleTo("lilMCR.SoftPhysics.NDMF")]

namespace lilMCR.SoftPhysics
{
    /// <summary>UI text, written in Traditional Chinese and shown in the language lilMCR uses (ML.Current).</summary>
    internal static class SoftText
    {
        public static string T(string zh)
        {
            switch (ML.Current)
            {
                case ML.Language.ChineseTraditional: return zh;
                case ML.Language.Japanese: return Column(zh, 2);
                case ML.Language.Korean: return Column(zh, 3);
                default: return Column(zh, 1);
            }
        }

        public static string F(string zh, params object[] args) { return string.Format(T(zh), args); }

        /// <summary>0 = zh, 1 = en, 2 = ja, 3 = ko.</summary>
        public static string Column(string zh, int column)
        {
            if (zh == null || column == 0 || !Table.TryGetValue(zh, out string[] row)) return zh;
            return row[column - 1];
        }

        public static string[] Qualities()
        {
            return new[] { T("輕量"), T("中"), T("高"), T("最高"), T("自動偵測評級") };
        }

        public static string QualityHelp(SoftQuality q)
        {
            switch (q)
            {
                case SoftQuality.Low: return T("只調整主骨的手感與擺動範圍。");
                case SoftQuality.Medium: return T("主骨手感，加上壓扁與拉伸。");
                case SoftQuality.High: return T("再加上順著重力流動的形狀與四區分層晃動，衣服一起變形。");
                case SoftQuality.Ultra: return T("再加上自己的手臂會推到胸部，手和手臂壓下時先凹陷再推開。");
                default: return T("在不讓 VRChat 評級變差的範圍內，選擇最高品質：PhysBone、碰撞體、Contact 與 Constraint 的各項數量都留在「Medium」以內；原本就超過的，維持在現有評級。");
            }
        }

        public static string[] Menus()
        {
            return new[] { T("不加入"), T("晃動與變形開關"), T("晃動開關＋變形強度") };
        }

        /// <summary>What gravity does to the depth, after the limits.</summary>
        public static string Gravity(SoftField field)
        {
            return F("仰躺時約壓扁 {0:0}%，趴下時約拉長 {1:0}%", 100f * field.Amount(SoftShape.FlowBack), 100f * field.Amount(SoftShape.FlowFront));
        }

        /// <summary>Synced bits the in-game menu uses.</summary>
        public static int MenuBits(SoftMenu menu, bool motionOnly)
        {
#if LILMCR_MA
            return menu == SoftMenu.None ? 0 : motionOnly ? 1 : menu == SoftMenu.Strength ? 9 : 2;
#else
            return 0;
#endif
        }

        public static string[] Feels()
        {
            return new[] { T("寫實自然"), T("緊實運動"), T("集中內衣"), T("重質感寫實"), T("雲朵蓬軟"), T("活力果凍"), T("動漫劇彈"), T("極致Ｑ彈") };
        }

#if LILMCR_VRCSDK_AVATARS
        public static string Issue(SoftPlan plan)
        {
            switch (plan.issue)
            {
                case SoftIssue.NoHumanoid: return T("角色不是 Humanoid，或缺少手臂、頸部骨骼。");
                case SoftIssue.NoBones: return T("找不到左右胸部骨骼，請在「骨骼與網格」手動指定。");
                case SoftIssue.SameSide: return F("左右骨骼不是各自獨立的（{0}）。", plan.detail);
                case SoftIssue.NoSkin: return T("找不到跟著胸部骨骼移動的身體網格。");
                case SoftIssue.BadScale: return F("骨骼「{0}」的縮放不是等比例。", plan.detail);
                case SoftIssue.SharedChain: return F("PhysBone「{0}」同時控制胸部與其他部位，為了不影響其他部位而停止套用。", plan.detail);
                default: return "";
            }
        }

        /// <summary>Why nothing is dented, empty when it is.</summary>
        public static string NoDents(SoftPlan plan)
        {
            switch (plan.noDents)
            {
                case SoftNoDents.Quality: return T("品質不是「最高」，所以手和手臂碰到胸部時不會凹陷。");
                case SoftNoDents.Off: return T("「柔軟按壓」是關閉的，所以手和手臂碰到胸部時不會凹陷。");
                case SoftNoDents.NoModule: return T("沒有匯入 lilMCR_Indent（Skin Press），所以手和手臂碰到胸部時不會凹陷。");
                case SoftNoDents.Material: return F("手和手臂碰到胸部時不會凹陷：胸部的材質 {0} 不支援。可以用 lilToon 或 lilMCR（Lite 除外）。", plan.noDentsOn);
                case SoftNoDents.Contacts: return T("為了不讓評級變差，「自動偵測評級」省略了凹陷。要有凹陷請把品質改成「最高」。");
                default: return "";
            }
        }
#endif

        // zh -> { en, ja, ko }
        static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            { "Soft Physics 柔體物理", new[] { "Soft Physics", "Soft Physics 胸物理", "Soft Physics 소프트 물리" } },
            { "上傳時才套用到複本，場景中的角色不會被修改。", new[] { "Applied to a copy at upload. The avatar in your scene is not changed.", "アップロード時にコピーへ適用します。シーン内のアバターは変更されません。", "업로드할 때 복사본에만 적용됩니다. 씬의 아바타는 변경되지 않습니다." } },
            { "請先在 Hierarchy 選擇角色。", new[] { "Select an avatar in the Hierarchy first.", "先に Hierarchy でアバターを選択してください。", "먼저 Hierarchy에서 아바타를 선택하세요." } },
            { "品質", new[] { "Quality", "品質", "품질" } },
            { "手感", new[] { "Feel", "揺れ方", "느낌" } },
            { "輕量", new[] { "Low", "軽量", "가벼움" } },
            { "中", new[] { "Medium", "中", "중간" } },
            { "高", new[] { "High", "高", "높음" } },
            { "最高", new[] { "Ultra", "最高", "최고" } },
            { "自動偵測評級", new[] { "Auto-detect rank", "ランク自動判定", "등급 자동 감지" } },
            { "只調整主骨的手感與擺動範圍。", new[] { "Only tunes the feel and the swing range of the main bones.", "メインボーンの揺れ方と揺れ幅だけを調整します。", "메인 본의 느낌과 흔들림 범위만 조정합니다." } },
            { "主骨手感，加上壓扁與拉伸。", new[] { "Main bone feel, plus squash and stretch.", "メインボーンの揺れ方に、つぶれと伸びを加えます。", "메인 본의 느낌에 눌림과 늘어남을 더합니다." } },
            { "再加上順著重力流動的形狀與四區分層晃動，衣服一起變形。", new[] { "Also lets the shape follow gravity and moves it in four soft zones, together with the clothes.", "さらに、重力に合わせて形が流れ、4 つの部分に分かれて揺れます。服も一緒に変形します。", "여기에 중력을 따라 흐르는 형태와 4구역으로 나뉜 흔들림을 더하며, 옷도 함께 변형됩니다." } },
            { "再加上自己的手臂會推到胸部，手和手臂壓下時先凹陷再推開。", new[] { "Also lets your own arms push the chest; hands and arms dent it first, then push it away.", "さらに、自分の腕でも胸が押されます。手や腕で押すと、まずへこんでから押しのけられます。", "여기에 자신의 팔도 가슴을 밀 수 있으며, 손이나 팔로 누르면 먼저 들어간 뒤 밀려납니다." } },
            { "在不讓 VRChat 評級變差的範圍內，選擇最高品質：PhysBone、碰撞體、Contact 與 Constraint 的各項數量都留在「Medium」以內；原本就超過的，維持在現有評級。", new[] { "Picks the highest quality that does not lower the VRChat rank: every count of PhysBones, colliders, contacts and constraints stays within \"Medium\", or within the rank the avatar already has.", "VRChat のランクを下げない範囲で最も高い品質を選びます。PhysBone・コライダー・Contact・Constraint の各項目は「Medium」以内、すでに超えている場合は今のランクのままにします。", "VRChat 등급을 낮추지 않는 범위에서 가장 높은 품질을 선택합니다. PhysBone, 콜라이더, Contact, Constraint의 각 항목은 'Medium' 이내로, 이미 넘은 경우 현재 등급을 유지합니다." } },
            { "寫實自然", new[] { "Natural", "自然", "자연스러움" } },
            { "緊實運動", new[] { "Firm", "引き締まった", "탄탄함" } },
            { "集中內衣", new[] { "Supported", "ブラ着用", "브라 착용" } },
            { "重質感寫實", new[] { "Heavy", "重め", "묵직함" } },
            { "雲朵蓬軟", new[] { "Cloud", "ふわふわ", "폭신함" } },
            { "活力果凍", new[] { "Jelly", "ぷるぷる", "젤리" } },
            { "動漫劇彈", new[] { "Anime", "アニメ風", "애니메이션풍" } },
            { "極致Ｑ彈", new[] { "Extreme", "最大の弾み", "최대 탄력" } },
            { "彈跳", new[] { "Bounce", "弾み", "튕김" } },
            { "越高晃動越慢、越大。", new[] { "Higher values swing slower and wider.", "高いほどゆっくり大きく揺れます。", "높을수록 느리고 크게 흔들립니다." } },
            { "擺動範圍", new[] { "Swing range", "揺れ幅", "흔들림 범위" } },
            { "大幅晃動時可以擺多遠。擺得越大阻力越大，不會突然停住。", new[] { "How far they go in large movements. Large swings meet more and more resistance instead of a hard stop.", "大きく動いた時にどこまで揺れるかです。大きく揺れるほど抵抗が増え、急に止まりません。", "크게 움직일 때 어디까지 흔들리는지입니다. 크게 흔들릴수록 저항이 커지며 갑자기 멈추지 않습니다." } },
            { "左右晃動", new[] { "Sideways", "左右の揺れ", "좌우 흔들림" } },
            { "往左右擺的幅度。擺得越大阻力越大，不會突然停住。", new[] { "How far they swing sideways. Large swings meet more and more resistance instead of a hard stop.", "左右に揺れる幅です。大きく揺れるほど抵抗が増え、急に止まりません。", "좌우로 흔들리는 폭입니다. 크게 흔들릴수록 저항이 커지며 갑자기 멈추지 않습니다." } },
            { "餘震", new[] { "Aftershock", "余韻", "여진" } },
            { "停下後繼續晃動的時間。", new[] { "How long it keeps moving after you stop.", "止まった後に揺れ続ける長さです。", "멈춘 뒤 계속 흔들리는 시간입니다." } },
            { "托高", new[] { "Support", "支え", "받쳐줌" } },
            { "像穿著內衣一樣支撐，越高越穩。", new[] { "Support like a bra. Higher is steadier.", "ブラのように支えます。高いほど安定します。", "브라처럼 받쳐 줍니다. 높을수록 안정적입니다." } },
            { "壓扁與拉伸", new[] { "Squash and stretch", "つぶれと伸び", "눌림과 늘어남" } },
            { "晃動或被推擠時的變形量。需要「中」以上。", new[] { "How much it deforms when moving or pushed. Needs Medium or higher.", "揺れたり押されたりした時の変形量です。「中」以上が必要です。", "흔들리거나 밀릴 때의 변형량입니다. '중간' 이상이 필요합니다." } },
            { "重力流向", new[] { "Gravity flow", "重力の流れ", "중력 흐름" } },
            { "側身、倒立時順著重力偏過去的量。需要「高」以上。", new[] { "How far it moves over with gravity on your side or upside down. Needs High or higher.", "横向きや逆さまの時に、重力に沿って寄る量です。「高」以上が必要です。", "옆으로 눕거나 거꾸로일 때 중력을 따라 쏠리는 양입니다. '높음' 이상이 필요합니다." } },
            { "重力壓扁", new[] { "Gravity flatten", "重力でつぶれる量", "중력 눌림" } },
            { "仰躺時被重力壓扁的量。需要「高」以上。", new[] { "How flat gravity presses it when you lie on your back. Needs High or higher.", "仰向けの時に、重力でつぶれる量です。「高」以上が必要です。", "바로 누웠을 때 중력에 눌리는 양입니다. '높음' 이상이 필요합니다." } },
            { "躺下左右偏移", new[] { "Sideways offset on back", "仰向けの左右のずれ", "누웠을 때 좌우 치우침" } },
            { "只影響仰躺：沿著身體的弧線往左右兩側偏移的量，0% 是留在正上方。站立時的左右晃動不受影響。需要「高」以上。", new[] { "On your back only: how far each side moves outward along the curve of the body. At 0% they stay on top. Swinging sideways while standing is not affected. Needs High or higher.", "仰向けの時だけに効きます。体の丸みに沿って左右へずれる量です。0% では真上に留まります。立っている時の左右の揺れには影響しません。「高」以上が必要です。", "바로 누웠을 때만 적용됩니다. 몸의 곡선을 따라 양옆으로 치우치는 양이며, 0%면 위에 그대로 있습니다. 서 있을 때의 좌우 흔들림에는 영향이 없습니다. '높음' 이상이 필요합니다." } },
            { "重力拉長", new[] { "Gravity stretch", "重力で伸びる量", "중력 늘어남" } },
            { "趴下、前傾、側躺時被重力往下拉長的量。需要「高」以上。", new[] { "How much gravity pulls it longer when you face down, lean forward or lie on your side. Needs High or higher.", "うつ伏せ、前かがみ、横向きに寝た時に、重力で下へ伸びる量です。「高」以上が必要です。", "엎드리거나 앞으로 숙이거나 옆으로 누울 때 중력에 아래로 늘어나는 양입니다. '높음' 이상이 필요합니다." } },
            { "仰躺時約壓扁 {0:0}%，趴下時約拉長 {1:0}%", new[] { "About {0:0}% flatter on the back, about {1:0}% longer face down", "仰向けで約 {0:0}% つぶれ、うつ伏せで約 {1:0}% 伸びます", "바로 누우면 약 {0:0}% 눌리고, 엎드리면 약 {1:0}% 늘어납니다" } },
            { "部分變形量已自動降低，避免衣服與身體互相穿過。", new[] { "Some of the deformation was reduced so clothes and body do not pass through each other.", "服と体が互いに突き抜けないよう、一部の変形量を自動で下げました。", "옷과 몸이 서로 뚫고 지나가지 않도록 일부 변형량을 자동으로 낮췄습니다." } },
            { "左 {0:0}°　右 {1:0}°", new[] { "Left {0:0}°  Right {1:0}°", "左 {0:0}°　右 {1:0}°", "왼쪽 {0:0}°  오른쪽 {1:0}°" } },
            { "拖曳胸部、手掌或手臂可直接移動，拖曳空白處轉視角，右鍵拖曳或右下角的圓球翻轉全身，滾輪縮放", new[] { "Drag the chest, a hand or an arm to move it. Drag empty space: view, right drag or the ball: turn the body, scroll: zoom", "胸・手のひら・腕はドラッグで直接動かせます。何もない所のドラッグで視点、右ドラッグか右下の球で体を回転、ホイールで拡大", "가슴, 손바닥, 팔은 드래그로 직접 움직일 수 있습니다. 빈 곳 드래그: 시점, 오른쪽 버튼 드래그 또는 오른쪽 아래의 구: 몸 회전, 휠: 확대" } },
            { "拖曳拉動，放開後彈回", new[] { "Drag to pull, let go to spring back", "ドラッグで引っ張り、離すと戻ります", "드래그로 당기고, 놓으면 되돌아옵니다" } },
            { "拖曳移動手臂，碰到身體會貼著表面；拖曳時轉滾輪調整壓的深度", new[] { "Drag to move the arm; it stays on the surface where it meets the body. Scroll while dragging: how deep it presses", "ドラッグで腕を動かします。体に当たると表面に沿います。ドラッグ中のホイールで押す深さを調整", "드래그로 팔을 움직입니다. 몸에 닿으면 표면을 따라갑니다. 드래그 중 휠: 누르는 깊이" } },
            { "手舉到胸旁", new[] { "Hands to chest", "手を胸の横へ", "손을 가슴 옆으로" } },
            { "手放下", new[] { "Hands down", "手を下ろす", "손 내리기" } },
            { "重力 ↓", new[] { "Gravity ↓", "重力 ↓", "중력 ↓" } },
            { "趴著", new[] { "Face down", "うつ伏せ", "엎드리기" } },
            { "前後翻轉（度）", new[] { "Tilt (deg)", "前後の回転（度）", "앞뒤 회전(도)" } },
            { "左右翻轉（度）", new[] { "Roll (deg)", "左右の回転（度）", "좌우 회전(도)" } },
            { "自動翻一圈", new[] { "Auto turn", "自動で一周", "자동 회전" } },
            { "上下晃", new[] { "Up/down", "上下に揺らす", "위아래" } },
            { "左右晃", new[] { "Side to side", "左右に揺らす", "좌우" } },
            { "左右轉半圈", new[] { "Half turns", "左右に半回転", "좌우 반 바퀴" } },
            { "幅度（公分）", new[] { "Distance (cm)", "幅（cm）", "폭(cm)" } },
            { "幅度（度）", new[] { "Angle (deg)", "角度（度）", "각도(도)" } },
            { "強度（次／秒）", new[] { "Strength (per s)", "強さ（回/秒）", "세기(회/초)" } },
            { "強度（度／秒）", new[] { "Strength (deg/s)", "強さ（度/秒）", "세기(도/초)" } },
            { "所有設定都會自動反映，需要重新建立的項目約等幾秒。模型本身改變後，請按「重新產生」。\n滑鼠可以直接拉動胸部，或拖著手掌、手臂去碰。趴著是懸空垂下的樣子，不含床面；幅度是近似值，最後請在遊戲內確認。", new[] { "Every setting shows by itself; the ones that need a new copy take a few seconds. After changing the model itself, press \"Rebuild\".\nPull the chest with the mouse, or drag a hand or an arm onto it. Face down means hanging freely, without a bed. Amounts are approximate, so check the final result in game.", "すべての設定は自動で反映されます。作り直しが必要な項目は数秒かかります。モデル自体を変えた後は「再生成」を押してください。\nマウスで胸を直接引っ張ったり、手のひらや腕をドラッグして触れたりできます。うつ伏せは宙に垂れた状態で、床は含まれません。揺れ幅は近似値です。最後にゲーム内で確認してください。", "모든 설정은 자동으로 반영되며, 다시 만들어야 하는 항목은 몇 초 걸립니다. 모델 자체를 바꾼 뒤에는 '다시 생성'을 누르세요.\n마우스로 가슴을 직접 당기거나 손바닥과 팔을 드래그해 닿게 할 수 있습니다. 엎드리기는 공중에 매달린 상태이며 침대는 포함되지 않습니다. 폭은 근사값이므로 마지막에는 게임에서 확인하세요." } },
            { "骨骼與網格", new[] { "Bones and meshes", "ボーンとメッシュ", "본과 메시" } },
            { "左側骨骼（空白 = 自動）", new[] { "Left bone (empty = auto)", "左のボーン（空欄 = 自動）", "왼쪽 본 (비움 = 자동)" } },
            { "右側骨骼（空白 = 自動）", new[] { "Right bone (empty = auto)", "右のボーン（空欄 = 自動）", "오른쪽 본 (비움 = 자동)" } },
            { "身體網格（空白 = 自動）", new[] { "Body mesh (empty = auto)", "体のメッシュ（空欄 = 自動）", "몸 메시 (비움 = 자동)" } },
            { "不要變形的網格", new[] { "Meshes to leave alone", "変形させないメッシュ", "변형하지 않을 메시" } },
            { "排除的衣服不會跟著身體變形，可能穿模。", new[] { "Excluded clothes do not deform with the body and may clip.", "除外した服は体と一緒に変形しないため、貫通することがあります。", "제외한 옷은 몸과 함께 변형되지 않아 뚫릴 수 있습니다." } },
            { "需要 VRChat Avatars SDK 3.7.0 以上。", new[] { "Requires VRChat Avatars SDK 3.7.0 or newer.", "VRChat Avatars SDK 3.7.0 以上が必要です。", "VRChat Avatars SDK 3.7.0 이상이 필요합니다." } },
            { "需要 NDMF 1.8.0 以上才會套用（更新 Modular Avatar 時會一起更新）。", new[] { "Requires NDMF 1.8.0 or newer to apply (updated together with Modular Avatar).", "適用には NDMF 1.8.0 以上が必要です（Modular Avatar の更新時に一緒に更新されます）。", "적용하려면 NDMF 1.8.0 이상이 필요합니다 (Modular Avatar를 업데이트하면 함께 업데이트됩니다)." } },
            { "請把這個元件放在角色底下。", new[] { "Place this component under an avatar.", "このコンポーネントをアバターの下に置いてください。", "이 컴포넌트를 아바타 아래에 두세요." } },
            { "這個角色有多個 Soft Physics，只會套用第一個啟用的。", new[] { "This avatar has several Soft Physics components. Only the first enabled one is applied.", "このアバターには Soft Physics が複数あります。有効な最初の 1 つだけが適用されます。", "이 아바타에는 Soft Physics가 여러 개 있습니다. 활성화된 첫 번째 것만 적용됩니다." } },
            { "無法套用，上傳時角色會維持原樣：{0}", new[] { "Cannot apply; the avatar will upload unchanged: {0}", "適用できません。アバターは元のままアップロードされます：{0}", "적용할 수 없습니다. 아바타는 원래대로 업로드됩니다: {0}" } },
            { "上傳時的結果", new[] { "Result at upload", "アップロード時の結果", "업로드 시 결과" } },
            { "品質：{0}", new[] { "Quality: {0}", "品質：{0}", "품질: {0}" } },
            { "骨骼：{0}、{1}", new[] { "Bones: {0}, {1}", "ボーン：{0}、{1}", "본: {0}, {1}" } },
            { "身體網格：{0}", new[] { "Body mesh: {0}", "体のメッシュ：{0}", "몸 메시: {0}" } },
            { "沿用角色原本的 PhysBone，只在複本上改數值。", new[] { "Uses the avatar's own PhysBones and changes the values on the copy only.", "アバター元の PhysBone を使い、コピー上の数値だけを変更します。", "아바타의 기존 PhysBone을 사용하고 복사본의 값만 변경합니다." } },
            { "角色原本的胸部 PhysBone 是關閉的，會在複本上打開；同一邊有好幾條、由選單挑選的則維持原樣。", new[] { "The avatar's chest PhysBones are switched off; they are switched on in the copy. Where a menu picks from several on one side, they keep their state.", "アバター元の胸の PhysBone がオフのため、コピー上でオンにします。片側に複数あり、メニューで選ぶものは元の状態のままです。", "아바타의 가슴 PhysBone이 꺼져 있어 복사본에서 켭니다. 한쪽에 여러 개가 있고 메뉴로 고르는 것은 원래 상태를 유지합니다." } },
            { "角色沒有胸部 PhysBone，會在複本上新增。", new[] { "The avatar has no chest PhysBones; they are added on the copy.", "アバターに胸の PhysBone がないため、コピーに追加します。", "아바타에 가슴 PhysBone이 없어 복사본에 추가합니다." } },
            { "新增：PhysBone {0}、碰撞體 {1}、Contact {2}，同步參數 {3} bit", new[] { "Added: {0} PhysBones, {1} colliders, {2} contacts, {3} synced parameter bits", "追加：PhysBone {0}、コライダー {1}、Contact {2}、同期パラメーター {3} bit", "추가: PhysBone {0}, 콜라이더 {1}, Contact {2}, 동기화 파라미터 {3} bit" } },
            { "左右各分成中心與下緣、內側、外側四區，外圍會稍晚跟上（最多 {0:0.#} 度）。", new[] { "Each side is split into a core and three outer zones (below, inside, outside) that trail slightly behind (up to {0:0.#} degrees).", "左右それぞれを中心・下・内側・外側の 4 つに分け、外側が少し遅れて動きます（最大 {0:0.#} 度）。", "좌우를 각각 중심, 아래, 안쪽, 바깥쪽의 4개 구역으로 나누며, 바깥 구역이 조금 늦게 따라옵니다 (최대 {0:0.#}도)." } },
            { "沒有使用四區權重：網格的骨骼權重已滿，或「自動偵測評級」為了留在上限內而省略。", new[] { "The four zones are not used: the mesh has no free bone weights, or \"Auto-detect rank\" left them out to stay within the limits.", "4 分割は使用しません。メッシュのボーンウェイトに空きがないか、「ランク自動判定」が上限内に収めるために省略しました。", "4구역 분할을 사용하지 않습니다. 메시의 본 웨이트에 여유가 없거나, '등급 자동 감지'가 한도를 지키기 위해 생략했습니다." } },
            { "遊戲內選單", new[] { "In-game menu", "ゲーム内メニュー", "게임 내 메뉴" } },
            { "不加入", new[] { "None", "追加しない", "추가 안 함" } },
            { "晃動與變形開關", new[] { "Motion and shape switches", "揺れと変形のオン・オフ", "흔들림과 변형 켜기/끄기" } },
            { "晃動開關＋變形強度", new[] { "Motion switch + shape strength", "揺れのオン・オフ＋変形の強さ", "흔들림 켜기/끄기 + 변형 강도" } },
            { "在遊戲選單加入「柔體物理」，使用 {0} bit 同步參數。", new[] { "Adds \"Soft Physics\" to the in-game menu and uses {0} synced parameter bits.", "ゲーム内メニューに「胸物理」を追加します。同期パラメーターを {0} bit 使います。", "게임 메뉴에 '소프트 물리'를 추가하며 동기화 파라미터를 {0} bit 사용합니다." } },
            { "角色其他部分約用了 {0} / {1} bit，加入後還剩 {2} bit。", new[] { " The rest of the avatar uses about {0} of {1} bits, which leaves {2}.", "アバターの他の部分は約 {0} / {1} bit を使っていて、追加後の残りは {2} bit です。", " 아바타의 다른 부분이 약 {0} / {1} bit를 사용하며, 추가 후 {2} bit가 남습니다." } },
            { "角色其他部分約用了 {0} / {1} bit，加入後會超過上限 {2} bit，無法上傳。請改成「不加入」，或使用 lilMCR 的參數壓縮。", new[] { " The rest of the avatar uses about {0} of {1} bits, so this goes {2} bits over the limit and the avatar cannot be uploaded. Choose \"None\" or use lilMCR's parameter compression.", "アバターの他の部分は約 {0} / {1} bit を使っていて、追加すると上限を {2} bit 超え、アップロードできません。「追加しない」にするか、lilMCR のパラメーター圧縮を使ってください。", " 아바타의 다른 부분이 약 {0} / {1} bit를 사용하므로 추가하면 한도를 {2} bit 넘어 업로드할 수 없습니다. '추가 안 함'을 선택하거나 lilMCR의 파라미터 압축을 사용하세요." } },
            { "遊戲內選單需要 Modular Avatar 1.10 以上，目前不會產生。", new[] { "The in-game menu needs Modular Avatar 1.10 or newer and is not created now.", "ゲーム内メニューには Modular Avatar 1.10 以上が必要なため、現在は作成されません。", "게임 내 메뉴에는 Modular Avatar 1.10 이상이 필요하므로 지금은 생성되지 않습니다." } },
            { "柔體物理", new[] { "Soft Physics", "胸物理", "소프트 물리" } },
            { "晃動", new[] { "Motion", "揺れ", "흔들림" } },
            { "變形", new[] { "Shape", "変形", "변형" } },
            { "Play Mode 中不能使用預覽。", new[] { "The preview is not available in Play Mode.", "Play Mode 中はプレビューを使えません。", "Play Mode에서는 미리보기를 사용할 수 없습니다." } },
            { "元件是關閉的，上傳時不會套用。", new[] { "The component is disabled and will not be applied at upload.", "コンポーネントがオフのため、アップロード時に適用されません。", "컴포넌트가 꺼져 있어 업로드할 때 적용되지 않습니다." } },
            { "正在建立預覽用的複本…", new[] { "Building a copy for the preview…", "プレビュー用のコピーを作成しています…", "미리보기용 복사본을 만드는 중…" } },
            { "複本建置失敗，請看 Console 的訊息。", new[] { "Building the copy failed. See the Console.", "コピーのビルドに失敗しました。Console を確認してください。", "복사본 빌드에 실패했습니다. Console을 확인하세요." } },
            { "站立", new[] { "Stand", "立つ", "서기" } },
            { "仰躺", new[] { "On back", "仰向け", "눕기" } },
            { "前傾", new[] { "Lean", "前かがみ", "숙이기" } },
            { "側躺", new[] { "On side", "横向き", "옆으로 눕기" } },
            { "倒立", new[] { "Upside down", "逆さま", "거꾸로" } },
            { "靜止", new[] { "Still", "静止", "정지" } },
            { "走路", new[] { "Walk", "歩く", "걷기" } },
            { "跑步", new[] { "Run", "走る", "달리기" } },
            { "動畫檔案", new[] { "Animation file", "アニメーション", "애니메이션 파일" } },
            { "速度（倍）", new[] { "Speed (x)", "速さ（倍）", "속도(배)" } },
            { "播放", new[] { "Play", "再生", "재생" } },
            { "暫停", new[] { "Pause", "一時停止", "일시 정지" } },
            { "循環", new[] { "Loop", "ループ", "반복" } },
            { "／ {0:0.0} 秒", new[] { "/ {0:0.0} s", "／ {0:0.0} 秒", "/ {0:0.0}초" } },
            { "把動畫檔案拖到這裡或下面的畫面：.anim，或是含有動畫的 FBX。必須是人形（Humanoid）動畫。", new[] { "Drag an animation here or onto the picture below: an .anim file, or an FBX with an animation in it. It has to be a Humanoid animation.", "アニメーションをここか下の画面にドラッグしてください。.anim、またはアニメーション入りの FBX が使えます。Humanoid のアニメーションが必要です。", "애니메이션을 여기나 아래 화면으로 드래그하세요. .anim 또는 애니메이션이 들어 있는 FBX를 쓸 수 있습니다. Humanoid 애니메이션이어야 합니다." } },
            { "這個檔案不是人形（Humanoid）動畫，不能播放。如果是 FBX，請選取它，在 Inspector 的 Rig 把 Animation Type 改成 Humanoid 再套用。", new[] { "This is not a Humanoid animation and cannot be played. If it is an FBX, select it, set Animation Type to Humanoid under Rig in the Inspector, and apply.", "Humanoid のアニメーションではないため、再生できません。FBX の場合は、選択して Inspector の Rig で Animation Type を Humanoid に変え、適用してください。", "Humanoid 애니메이션이 아니어서 재생할 수 없습니다. FBX라면 파일을 선택하고 Inspector의 Rig에서 Animation Type을 Humanoid로 바꾼 뒤 적용하세요." } },
            { "可以拉動胸部，手臂由動畫控制。拖曳空白處轉視角，右鍵拖曳或右下角的圓球翻轉全身，滾輪縮放", new[] { "Drag the chest to pull it; the animation moves the arms. Drag: view, right drag or ball: body, scroll: zoom", "胸はドラッグで動かせます。腕はアニメーションが動かします。何もない所のドラッグで視点、右ドラッグか右下の球で体を回転、ホイールで拡大", "가슴은 드래그로 당길 수 있고, 팔은 애니메이션이 움직입니다. 드래그: 시점, 오른쪽 드래그·구: 몸 회전, 휠: 확대" } },
            { "跳躍", new[] { "Jump", "ジャンプ", "점프" } },
            { "推一下", new[] { "Push", "押す", "밀기" } },
            { "只看身體", new[] { "Body only", "体だけ表示", "몸만 보기" } },
            { "設定已改變", new[] { "Settings changed", "設定が変わりました", "설정이 변경됨" } },
            { "重新產生", new[] { "Rebuild", "再生成", "다시 생성" } },
            { "請選擇角色上的 Soft Physics 元件。", new[] { "Select the Soft Physics component on an avatar.", "アバターの Soft Physics コンポーネントを選択してください。", "아바타의 Soft Physics 컴포넌트를 선택하세요." } },
            { "請按「重新產生」。", new[] { "Press \"Rebuild\".", "「再生成」を押してください。", "'다시 생성'을 누르세요." } },
            { "柔軟按壓（Skin Press）", new[] { "Soft press (Skin Press)", "やわらかい押し込み(Skin Press)", "부드러운 눌림 (Skin Press)" } },
            { "手和手臂壓到胸部時會軟軟凹陷，左右互相擠壓時會貼平。只改胸部，其他部位維持原樣。需要「最高」。", new[] { "Hands and arms dent the chest softly, and the two sides flatten where they press each other. Only the chest changes. Needs Ultra.", "手や腕で押した時にやわらかくへこみ、左右が押し合うと平らになります。胸以外は変わりません。「最高」が必要です。", "손이나 팔로 누르면 부드럽게 들어가고, 좌우가 서로 눌리면 평평해집니다. 가슴 외에는 바뀌지 않습니다. '최고'가 필요합니다." } },
            { "柔軟按壓：胸部材質會套用，左右靠攏時會互相貼平。", new[] { "Soft press: applied to the chest materials; the two sides flatten when they meet.", "やわらかい押し込み：胸のマテリアルに適用します。左右が触れると平らになります。", "부드러운 눌림: 가슴 머티리얼에 적용되며, 좌우가 닿으면 평평해집니다." } },
            { "柔軟按壓：胸部材質會套用。有衣服的材質不支援（不是 lilToon 或 lilMCR），那些衣服不會凹陷，左右也不會互相貼平。", new[] { "Soft press: applied to the chest materials. Some clothes have an unsupported material (neither lilToon nor lilMCR): they do not dent, and the two sides do not flatten.", "やわらかい押し込み：胸のマテリアルに適用します。対応していないマテリアル（lilToon・lilMCR 以外）の服はへこまず、左右も平らになりません。", "부드러운 눌림: 가슴 머티리얼에 적용됩니다. 지원하지 않는 머티리얼(lilToon, lilMCR 이외)의 옷은 들어가지 않으며, 좌우도 평평해지지 않습니다." } },
            { "使用原版 lilToon 的胸部材質（{0} 個）會在複本上換成 lilMCR 版本來產生凹陷，外觀不變，原本的材質不會被修改。", new[] { "{0} plain lilToon material(s) on the chest move to the lilMCR shader on the copy so that they can dent. They look the same, and your materials are not changed.", "胸の通常の lilToon マテリアル（{0} 個）は、へこみのためにコピー上で lilMCR 版に切り替わります。見た目は同じで、元のマテリアルは変更されません。", "가슴의 일반 lilToon 머티리얼({0}개)은 눌림을 위해 복사본에서 lilMCR 버전으로 바뀝니다. 겉모습은 같고 원본 머티리얼은 변경되지 않습니다." } },
            { "品質不是「最高」，所以手和手臂碰到胸部時不會凹陷。", new[] { "The quality is not Ultra, so hands and arms leave no dents in the chest.", "品質が「最高」ではないため、手や腕が触れても胸はへこみません。", "품질이 '최고'가 아니므로 손이나 팔이 닿아도 가슴이 들어가지 않습니다." } },
            { "「柔軟按壓」是關閉的，所以手和手臂碰到胸部時不會凹陷。", new[] { "\"Soft press\" is off, so hands and arms leave no dents in the chest.", "「やわらかい押し込み」がオフのため、手や腕が触れても胸はへこみません。", "'부드러운 눌림'이 꺼져 있으므로 손이나 팔이 닿아도 가슴이 들어가지 않습니다." } },
            { "沒有匯入 lilMCR_Indent（Skin Press），所以手和手臂碰到胸部時不會凹陷。", new[] { "lilMCR_Indent (Skin Press) is not in the project, so hands and arms leave no dents in the chest.", "lilMCR_Indent（Skin Press）がプロジェクトにないため、手や腕が触れても胸はへこみません。", "프로젝트에 lilMCR_Indent(Skin Press)가 없으므로 손이나 팔이 닿아도 가슴이 들어가지 않습니다." } },
            { "手和手臂碰到胸部時不會凹陷：胸部的材質 {0} 不支援。可以用 lilToon 或 lilMCR（Lite 除外）。", new[] { "Hands and arms leave no dents in the chest: its material {0} is not supported. lilToon and lilMCR work, except Lite.", "手や腕が触れても胸はへこみません。胸のマテリアル {0} は対応していません。lilToon と lilMCR が使えます（Lite を除く）。", "손이나 팔이 닿아도 가슴이 들어가지 않습니다. 가슴 머티리얼 {0}은(는) 지원되지 않습니다. lilToon과 lilMCR을 사용할 수 있습니다(Lite 제외)." } },
            { "為了不讓評級變差，「自動偵測評級」省略了凹陷。要有凹陷請把品質改成「最高」。", new[] { "\"Auto-detect rank\" left the dents out to keep the performance rank. Set the quality to Ultra to have them.", "ランクを下げないよう、「ランク自動判定」ではへこみを省いています。へこませるには品質を「最高」にしてください。", "등급이 나빠지지 않도록 '등급 자동 감지'에서 눌림을 뺐습니다. 눌림을 쓰려면 품질을 '최고'로 바꾸세요." } },
            { "接觸細分", new[] { "Contact tessellation", "接触テッセレーション", "접촉 테셀레이션" } },
            { "在被碰到的地方把網格切細（目標邊長 2 mm），凹陷的輪廓更平滑。只在 PC 版生效；材質或 Skin Press 元件已經設定過接觸細分時，沿用那邊的數值。", new[] { "Divides the mesh more finely where something touches it (target edge 2 mm), for smoother dents. PC only. If the material or a Skin Press component already has contact tessellation set up, those values are used.", "触れられた所のメッシュを細かく分割し（目標エッジ長 2 mm）、へこみの輪郭をなめらかにします。PC 版のみ有効です。マテリアルや Skin Press コンポーネントで設定済みの場合は、その値を使います。", "닿은 곳의 메시를 더 잘게 나누어(목표 엣지 길이 2 mm) 눌림의 윤곽을 부드럽게 합니다. PC에서만 적용됩니다. 머티리얼이나 Skin Press 컴포넌트에 이미 설정되어 있으면 그 값을 사용합니다." } },
            { "互相擠壓", new[] { "Press together", "左右の押し合い", "서로 눌림" } },
            { "左右兩側靠攏時互相壓平的量，0% 是只碰到表面。需要「最高」與「柔軟按壓」。", new[] { "How flat the two sides press each other when they are pushed together. At 0% they only touch. Needs Ultra and Soft press.", "左右が寄った時に、互いに押しつぶし合う量です。0% では表面が触れるだけです。「最高」と「やわらかい押し込み」が必要です。", "좌우가 모일 때 서로 눌려 평평해지는 양입니다. 0%면 표면만 닿습니다. '최고'와 '부드러운 눌림'이 필요합니다." } },
            { "凹陷外觀", new[] { "Dent look", "へこみの見た目", "눌림 모양" } },
            { "邊緣柔和度", new[] { "Edge softness", "縁のやわらかさ", "가장자리 부드러움" } },
            { "凹陷往外擴散多遠。1 是依胸部大小決定的寬度。", new[] { "How far the dent spreads. 1 is the width that fits the size of the chest.", "へこみがどこまで広がるかです。1 は胸の大きさに合わせた幅です。", "눌림이 얼마나 퍼지는지입니다. 1은 가슴 크기에 맞춘 폭입니다." } },
            { "周圍隆起", new[] { "Bulge", "周りの盛り上がり", "주변 융기" } },
            { "凹陷周圍被擠起來的量。", new[] { "How much the skin rises around the dent.", "へこみの周りが押し上げられる量です。", "눌린 곳 주변이 밀려 올라오는 양입니다." } },
            { "立體感", new[] { "Relief", "立体感", "입체감" } },
            { "凹陷處明暗變化的強弱。", new[] { "How strongly light and shade show the shape of the dent.", "へこみの明暗の強さです。", "눌린 곳의 명암 변화 세기입니다." } },
            { "按壓泛紅", new[] { "Blush", "押された時の赤み", "눌림 홍조" } },
            { "被壓住的皮膚變色的強度與顏色。", new[] { "Strength and color of the skin where it is pressed.", "押された肌の色の変化の強さと色です。", "눌린 피부의 변색 세기와 색입니다." } },
            { "凹陷陰影", new[] { "Dent shading", "へこみの影", "눌림 그림자" } },
            { "凹陷內側變暗的強度與顏色。", new[] { "Strength and color of the darker inside of the dent.", "へこみの内側の暗さと色です。", "눌린 안쪽이 어두워지는 세기와 색입니다." } },
            { "接觸陰影", new[] { "Contact shadow", "接触影", "접촉 그림자" } },
            { "手和手臂靠近時落在皮膚上的陰影強度與顏色。", new[] { "Strength and color of the shadow that a hand or arm close to the skin casts on it.", "手や腕が近づいた時に肌に落ちる影の強さと色です。", "손이나 팔이 가까이 올 때 피부에 지는 그림자의 세기와 색입니다." } },
            { "接觸陰影範圍", new[] { "Contact shadow range", "接触影の範囲", "접촉 그림자 범위" } },
            { "手和手臂離多遠就開始有陰影。", new[] { "How far away a hand or arm starts to cast the shadow.", "手や腕がどの距離から影を落とし始めるかです。", "손이나 팔이 얼마나 떨어져 있을 때부터 그림자가 생기는지입니다." } },
            { "接觸陰影柔和度", new[] { "Contact shadow softness", "接触影のやわらかさ", "접촉 그림자 부드러움" } },
            { "越高陰影邊緣越淡。", new[] { "Higher values fade the edge of the shadow more.", "高いほど影の縁が薄くなります。", "높을수록 그림자 가장자리가 옅어집니다." } },
            { "只影響胸部。材質本身已開啟肌膚按壓時，沒有改過的項目沿用材質的設定。", new[] { "Only the chest changes. If a material already uses Skin Press, items you have not changed keep the material's values.", "胸だけに効きます。マテリアルで Skin Press がすでにオンの場合、変更していない項目はマテリアルの設定を使います。", "가슴에만 적용됩니다. 머티리얼에서 이미 Skin Press를 켠 경우, 바꾸지 않은 항목은 머티리얼 설정을 따릅니다." } },
            { "手臂粗細", new[] { "Arm thickness", "腕の太さ", "팔 굵기" } },
            { "會推到胸部的手臂有多粗。100% 是依模型量出來的粗細，0% 是手臂不推胸部。袖子很蓬或手臂穿進胸部時可以調高。需要「最高」。", new[] { "How thick the arms are that push the chest. 100% is the size measured on the model, 0% keeps the arms from pushing. Raise it for wide sleeves or when an arm goes into the chest. Needs Ultra.", "胸を押す腕の太さです。100% はモデルから測った太さ、0% では腕で押されません。袖が広い時や腕が胸に入り込む時は上げてください。「最高」が必要です。", "가슴을 미는 팔의 굵기입니다. 100%는 모델에서 측정한 굵기이고, 0%면 팔이 가슴을 밀지 않습니다. 소매가 넓거나 팔이 가슴을 파고들 때 높이세요. '최고'가 필요합니다." } },
            { "凹陷深度", new[] { "Dent depth", "へこみの深さ", "눌림 깊이" } },
            { "手和手臂先壓出多深的凹陷，才把胸部推開。需要「最高」與「柔軟按壓」。", new[] { "How deep hands and arms sink in before the chest is pushed away. Needs Ultra and Soft press.", "手や腕がどれだけへこませてから胸を押しのけるかです。「最高」と「やわらかい押し込み」が必要です。", "손과 팔이 얼마나 깊이 누른 뒤에 가슴을 밀어내는지입니다. '최고'와 '부드러운 눌림'이 필요합니다." } },
            { "手臂：上臂半徑約 {0:0.0} cm、前臂約 {1:0.0} cm，沿用角色原有的碰撞體 {2} 個。", new[] { "Arms: upper arm radius about {0:0.0} cm, lower arm about {1:0.0} cm; {2} of the avatar's own colliders are reused.", "腕：上腕の半径は約 {0:0.0} cm、前腕は約 {1:0.0} cm。アバターのコライダーを {2} 個再利用します。", "팔: 위팔 반지름 약 {0:0.0} cm, 아래팔 약 {1:0.0} cm. 아바타의 기존 콜라이더 {2}개를 재사용합니다." } },
            { "有 {0} 個碰撞體裝在身體上，會卡住胸部，所以胸部不使用它們（其他部位照常）。", new[] { "{0} colliders sit on the body and would hold the chest in place, so the chest does not use them (other parts still do).", "体に付いた {0} 個のコライダーは胸の動きを止めてしまうため、胸では使いません（他の部位はそのままです）。", "몸에 붙은 콜라이더 {0}개는 가슴의 움직임을 막으므로 가슴에서는 사용하지 않습니다(다른 부위는 그대로)." } },
            { "開啟預覽（不用進 Play Mode）", new[] { "Open preview (no Play Mode needed)", "プレビューを開く（Play Mode 不要）", "미리보기 열기 (Play Mode 불필요)" } },
            { "複製設定碼", new[] { "Copy settings code", "設定コードをコピー", "설정 코드 복사" } },
            { "貼上設定碼", new[] { "Paste settings code", "設定コードを貼り付け", "설정 코드 붙여넣기" } },
            { "剪貼簿裡沒有 Soft Physics 設定碼。", new[] { "The clipboard has no Soft Physics settings code.", "クリップボードに Soft Physics の設定コードがありません。", "클립보드에 Soft Physics 설정 코드가 없습니다." } },
            { "滑桿重設", new[] { "Reset sliders", "スライダーをリセット", "슬라이더 초기화" } },
            { "角色不是 Humanoid，或缺少手臂、頸部骨骼。", new[] { "The avatar is not Humanoid, or has no arm or neck bones.", "アバターが Humanoid ではないか、腕または首のボーンがありません。", "아바타가 Humanoid가 아니거나 팔 또는 목 본이 없습니다." } },
            { "找不到左右胸部骨骼，請在「骨骼與網格」手動指定。", new[] { "No left and right breast bones were found. Set them under \"Bones and meshes\".", "左右の胸ボーンが見つかりません。「ボーンとメッシュ」で指定してください。", "좌우 가슴 본을 찾을 수 없습니다. '본과 메시'에서 지정하세요." } },
            { "左右骨骼不是各自獨立的（{0}）。", new[] { "The left and right bones are not separate ({0}).", "左右のボーンが独立していません（{0}）。", "좌우 본이 서로 분리되어 있지 않습니다 ({0})." } },
            { "找不到跟著胸部骨骼移動的身體網格。", new[] { "No body mesh follows the breast bones.", "胸ボーンに追従する体のメッシュが見つかりません。", "가슴 본을 따라 움직이는 몸 메시를 찾을 수 없습니다." } },
            { "骨骼「{0}」的縮放不是等比例。", new[] { "The scale of bone \"{0}\" is not uniform.", "ボーン「{0}」のスケールが均一ではありません。", "본 '{0}'의 스케일이 균일하지 않습니다." } },
            { "PhysBone「{0}」同時控制胸部與其他部位，為了不影響其他部位而停止套用。", new[] { "PhysBone \"{0}\" drives the chest and other parts together. Nothing was applied, to leave the other parts as they are.", "PhysBone「{0}」が胸と他の部位を同時に動かしています。他の部位に影響しないよう、適用しません。", "PhysBone '{0}'이(가) 가슴과 다른 부위를 함께 움직입니다. 다른 부위에 영향을 주지 않도록 적용하지 않습니다." } },
            { "Soft Physics 沒有套用，角色維持原樣：{0}", new[] { "Soft Physics was not applied and the avatar stays as it was: {0}", "Soft Physics は適用されず、アバターは元のままです：{0}", "Soft Physics가 적용되지 않았으며 아바타는 그대로입니다: {0}" } },
            { "動畫控制器原本把參數「{0}」當成 Bool 或 Int 使用。PhysBone 的長度是 Float，所以在上傳的複本上換成 Float，相關的條件也換成相同意思的寫法。", new[] { "The animator used the parameter \"{0}\" as a Bool or Int. The length of a PhysBone is a Float, so the uploaded copy now uses a Float, with the conditions rewritten to mean the same.", "アニメーターはパラメーター「{0}」を Bool または Int として使っていました。PhysBone の長さは Float なので、アップロード用のコピーでは Float に変え、条件も同じ意味に書き換えました。", "애니메이터가 파라미터 '{0}'을(를) Bool 또는 Int로 사용하고 있었습니다. PhysBone의 길이는 Float이므로 업로드용 복사본에서는 Float으로 바꾸고 조건도 같은 의미로 고쳤습니다." } },
            { "參數「{0}」是 Soft Physics 使用的名稱，但角色的其他動畫圖層也用到它，兩邊會互相影響。請把角色原本的參數改名。", new[] { "Soft Physics uses the parameter name \"{0}\", but other animation layers of the avatar use it too, so they affect each other. Please rename the avatar's own parameter.", "パラメーター名「{0}」は Soft Physics が使いますが、アバターの他のレイヤーでも使われており、互いに影響します。アバター側のパラメーター名を変更してください。", "파라미터 이름 '{0}'은(는) Soft Physics가 사용하지만 아바타의 다른 레이어에서도 사용되어 서로 영향을 줍니다. 아바타 쪽 파라미터 이름을 바꿔 주세요." } },
            { "「{0}」的 PhysBone 數值由動畫控制，播放該動畫時會蓋過 Soft Physics 的手感。", new[] { "The PhysBone values of \"{0}\" are animated; while that animation plays it overrides the Soft Physics feel.", "「{0}」の PhysBone の数値はアニメーションで制御されています。再生中は Soft Physics の揺れ方が上書きされます。", "'{0}'의 PhysBone 값은 애니메이션으로 제어됩니다. 재생 중에는 Soft Physics의 느낌을 덮어씁니다." } },
        };
    }
}
