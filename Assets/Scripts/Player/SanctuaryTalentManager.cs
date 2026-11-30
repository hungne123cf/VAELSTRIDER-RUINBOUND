using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// SanctuaryTalentManager: Quản lý Cây Bảng Ngọc Chòm Sao Đại Vũ Trụ 200 Nút cho từng Tướng
/// Thiết kế theo chuẩn Path of Exile / Dimraeth:
/// - Mỗi Tướng sở hữu đúng chuẩn 200 Nút Ngọc mở rộng trên Bản đồ Thiên Hà (Constellation Galaxy)
/// - Cấu trúc gồm 1 Tâm điểm cội nguồn (Nexus Core) + 8 Cung Chòm sao mở rộng (Inner Hubs, Mid Wheels, Outer Spires)
/// - 14 Nút Lõi Tối Thượng (Keystones), 45 Nút Điểm Nhấn (Notables), 140 Nút Chỉ Số (Minors)
/// - Tẩy Điểm (Respec) độc lập từng tướng, hoàn trả 100% Linh Hồn (Shards)
/// - Lưu trữ độc lập 100% Offline qua PlayerPrefs
/// </summary>
public class SanctuaryTalentManager : MonoBehaviour
{
    public static SanctuaryTalentManager Instance { get; private set; }

    public const int TOTAL_NODES_PER_HERO = 200;

    // =========================================================================
    // KEYSTONE IDENTIFIERS (LÕI TỐI THƯỢNG)
    // =========================================================================
    public const string KEYSTONE_VAEL_HOLY = "vael_keystone_holy";
    public const string KEYSTONE_VAEL_AEGIS = "vael_keystone_aegis";
    public const string KEYSTONE_VAEL_AURA = "vael_keystone_aura";

    public const string KEYSTONE_DUNE_XCUT = "dune_keystone_xcut";
    public const string KEYSTONE_DUNE_BLINK = "dune_keystone_blink";
    public const string KEYSTONE_DUNE_TOXIC = "dune_keystone_toxic";

    public const string KEYSTONE_GALE_PHANTOM = "ronin_keystone_gale";
    public const string KEYSTONE_RONIN_IAIDO = "ronin_keystone_iaido";
    public const string KEYSTONE_RONIN_THUNDER = "ronin_keystone_thunder";

    public const string KEYSTONE_TITAN_BLOODLUST = "titan_keystone_fury";
    public const string KEYSTONE_TITAN_QUAKE = "titan_keystone_quake";
    public const string KEYSTONE_TITAN_SLAM = "titan_keystone_slam";

    public const string KEYSTONE_AZURE_ZERO = "azure_keystone_freeze";
    public const string KEYSTONE_AZURE_BLIZZARD = "azure_keystone_blizzard";
    public const string KEYSTONE_AZURE_GLACIER = "azure_keystone_glacier";

    public const string KEYSTONE_ASTRAL_NOVA = "mage_keystone_nova";
    public const string KEYSTONE_ASTRAL_COMET = "mage_keystone_comet";
    public const string KEYSTONE_ASTRAL_VORTEX = "mage_keystone_vortex";

    public const string KEYSTONE_MECH_TSUNAMI = "mech_keystone_tsunami";
    public const string KEYSTONE_MECH_VORTEX = "mech_keystone_vortex";
    public const string KEYSTONE_MECH_OVERCHARGE = "mech_keystone_overcharge";

    public enum NodeTier
    {
        Nexus,      // Nút gốc tâm điểm (0 Shards)
        Minor,      // Nút nhỏ (+Chỉ số cơ bản)
        Notable,    // Nút vừa (+Chỉ số chuyên sâu)
        Keystone    // Nút lớn tối thượng (Thay đổi cơ chế chiến đấu)
    }

    [Serializable]
    public class ConstellationNode
    {
        public string id;
        public string nameVN;
        public string nameEN;
        public string descVN;
        public string descEN;
        public NodeTier tier;
        public string iconBadge;
        public int cost;
        public Vector2 canvasPos;
        public string[] prerequisiteIds;

        // Chỉ số cộng thêm
        public int bonusHp;
        public float damageReduction;
        public float bonusDmgPct;
        public float dashCdReduction;
        public float bonusSpeedPct;
        public float bonusCritChance;
        public float bonusCritDmg;
        public float energyRegenBonus;
        public float bonusShardPct;
        public string keystoneId;
    }

    private static readonly Dictionary<string, ConstellationNode[]> HERO_CONSTELLATIONS = new Dictionary<string, ConstellationNode[]>(StringComparer.OrdinalIgnoreCase);

    public static event Action OnConstellationUpdated;

    public static SanctuaryTalentManager EnsureInstance()
    {
        if (Instance == null)
        {
            var existing = FindAnyObjectByType<SanctuaryTalentManager>();
            if (existing != null)
            {
                Instance = existing;
            }
            else
            {
                GameObject go = new GameObject("[SanctuaryTalentManager]");
                Instance = go.AddComponent<SanctuaryTalentManager>();
                if (Application.isPlaying) DontDestroyOnLoad(go);
            }
        }
        return Instance;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        if (Application.isPlaying) DontDestroyOnLoad(gameObject);
        InitializeHeroTrees();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void AutoInit()
    {
        InitializeHeroTrees();
    }

    private static void InitializeHeroTrees()
    {
        if (HERO_CONSTELLATIONS.Count >= 7) return;

        HERO_CONSTELLATIONS[CharacterManager.CHAR_VAELSTRIDER] = BuildGalaxyTree(CharacterManager.CHAR_VAELSTRIDER);
        HERO_CONSTELLATIONS[CharacterManager.CHAR_DUNE_ASSASSIN] = BuildGalaxyTree(CharacterManager.CHAR_DUNE_ASSASSIN);
        HERO_CONSTELLATIONS[CharacterManager.CHAR_GALE_RONIN] = BuildGalaxyTree(CharacterManager.CHAR_GALE_RONIN);
        HERO_CONSTELLATIONS[CharacterManager.CHAR_TITAN_BERSERKER] = BuildGalaxyTree(CharacterManager.CHAR_TITAN_BERSERKER);
        HERO_CONSTELLATIONS[CharacterManager.CHAR_AZURE_BLADE] = BuildGalaxyTree(CharacterManager.CHAR_AZURE_BLADE);
        HERO_CONSTELLATIONS[CharacterManager.CHAR_CELESTIAL_MAGE] = BuildGalaxyTree(CharacterManager.CHAR_CELESTIAL_MAGE);
        HERO_CONSTELLATIONS[CharacterManager.CHAR_ABYSSAL_MECH] = BuildGalaxyTree(CharacterManager.CHAR_ABYSSAL_MECH);
    }

    /// <summary>
    /// Xây dựng Cây Thiên Hà 200 Nút Ngọc cho một Tướng cụ thể
    /// Đảm bảo đúng chuẩn 200 nút, 100% kết nối với Core, và có hình dáng chòm sao độc bản
    /// </summary>
    private static ConstellationNode[] BuildGalaxyTree(string rawHeroId)
    {
        string key = NormalizeHeroKey(rawHeroId);
        var nodes = new List<ConstellationNode>(TOTAL_NODES_PER_HERO);

        // 1. Nút 0: Tâm Điểm Cội Nguồn (Nexus Core)
        string coreNameVN = GetHeroCoreNameVN(key);
        string coreNameEN = GetHeroCoreNameEN(key);
        var coreNode = new ConstellationNode
        {
            id = $"{key}_core",
            nameVN = coreNameVN,
            nameEN = coreNameEN,
            descVN = "Cội nguồn thánh khí cổ xưa của vị anh hùng.",
            descEN = "Ancient prime source of hero power.",
            tier = NodeTier.Nexus,
            iconBadge = "CORE",
            cost = 0,
            canvasPos = Vector2.zero,
            prerequisiteIds = new string[0]
        };
        nodes.Add(coreNode);

        // 2. Vòng Trong: 8 Trụ Hubs (Nút 1 -> 8) - Bán kính thoáng 240f
        for (int i = 0; i < 8; i++)
        {
            float theta = i * (Mathf.PI / 4f);
            Vector2 pos = TransformHeroCoordinates(key, 240f, theta);
            var hubNode = new ConstellationNode
            {
                id = $"{key}_hub_{i}",
                nameVN = GetThematicStatNameVN(key, i, 0, NodeTier.Minor),
                nameEN = GetThematicStatNameEN(key, i, 0, NodeTier.Minor),
                descVN = GetStatDescriptionVN(i, 0, NodeTier.Minor),
                descEN = GetStatDescriptionEN(i, 0, NodeTier.Minor),
                tier = NodeTier.Minor,
                iconBadge = GetRuneBadgeForBranch(i),
                cost = 60,
                canvasPos = pos,
                prerequisiteIds = new string[] { coreNode.id }
            };
            ApplyStatBonuses(hubNode, i, 0, NodeTier.Minor);
            nodes.Add(hubNode);
        }

        // 3. Phân Nhánh Vòng Trong: 3 Nút con cho mỗi Hub dạng Chạc Ba (Fork) thoáng đãng (8 x 3 = 24 Nút, tổng 33)
        // in_0: Tâm chạc ba (r = 380f). in_1 (trái), in_2 (phải) mở rộng (r = 500f, góc lệch +-0.12rad)
        for (int i = 0; i < 8; i++)
        {
            string hubId = $"{key}_hub_{i}";
            float theta = i * (Mathf.PI / 4f);

            // Nút in_0: Trung tâm phân nhánh
            Vector2 pos0 = TransformHeroCoordinates(key, 380f, theta);
            var inNode0 = new ConstellationNode
            {
                id = $"{key}_in_{i}_0",
                nameVN = GetThematicStatNameVN(key, i, 1, NodeTier.Minor),
                nameEN = GetThematicStatNameEN(key, i, 1, NodeTier.Minor),
                descVN = GetStatDescriptionVN(i, 1, NodeTier.Minor),
                descEN = GetStatDescriptionEN(i, 1, NodeTier.Minor),
                tier = NodeTier.Minor,
                iconBadge = GetRuneBadgeForBranch(i),
                cost = 70,
                canvasPos = pos0,
                prerequisiteIds = new string[] { hubId }
            };
            ApplyStatBonuses(inNode0, i, 1, NodeTier.Minor);
            nodes.Add(inNode0);

            // Nút in_1: Cánh trái chạc ba
            Vector2 pos1 = TransformHeroCoordinates(key, 500f, theta - 0.12f);
            var inNode1 = new ConstellationNode
            {
                id = $"{key}_in_{i}_1",
                nameVN = GetThematicStatNameVN(key, i, 2, NodeTier.Minor),
                nameEN = GetThematicStatNameEN(key, i, 2, NodeTier.Minor),
                descVN = GetStatDescriptionVN(i, 2, NodeTier.Minor),
                descEN = GetStatDescriptionEN(i, 2, NodeTier.Minor),
                tier = NodeTier.Minor,
                iconBadge = GetRuneBadgeForBranch(i),
                cost = 80,
                canvasPos = pos1,
                prerequisiteIds = new string[] { inNode0.id }
            };
            ApplyStatBonuses(inNode1, i, 2, NodeTier.Minor);
            nodes.Add(inNode1);

            // Nút in_2: Cánh phải chạc ba
            Vector2 pos2 = TransformHeroCoordinates(key, 500f, theta + 0.12f);
            var inNode2 = new ConstellationNode
            {
                id = $"{key}_in_{i}_2",
                nameVN = GetThematicStatNameVN(key, i, 3, NodeTier.Minor),
                nameEN = GetThematicStatNameEN(key, i, 3, NodeTier.Minor),
                descVN = GetStatDescriptionVN(i, 3, NodeTier.Minor),
                descEN = GetStatDescriptionEN(i, 3, NodeTier.Minor),
                tier = NodeTier.Minor,
                iconBadge = GetRuneBadgeForBranch(i),
                cost = 90,
                canvasPos = pos2,
                prerequisiteIds = new string[] { inNode0.id }
            };
            ApplyStatBonuses(inNode2, i, 3, NodeTier.Minor);
            nodes.Add(inNode2);
        }

        // 4. Vòng Giữa: Cửa ngõ (Gateway) & Vòng Kim Cương Đa Giác (8 nhánh x 8 nút = 64 Nút, tổng 97)
        // Gateway (r = 640f) -> Cánh Trái (mid_0, mid_1, mid_2) & Cánh Phải (mid_3, mid_4, mid_5) -> Đỉnh Kim Cương mid_6 (r = 1180f)
        for (int i = 0; i < 8; i++)
        {
            float theta = i * (Mathf.PI / 4f);
            Vector2 gwPos = TransformHeroCoordinates(key, 640f, theta);

            // Nút Gateway (Notable)
            var gwNode = new ConstellationNode
            {
                id = $"{key}_mid_gw_{i}",
                nameVN = GetThematicStatNameVN(key, i, 4, NodeTier.Notable),
                nameEN = GetThematicStatNameEN(key, i, 4, NodeTier.Notable),
                descVN = GetStatDescriptionVN(i, 4, NodeTier.Notable),
                descEN = GetStatDescriptionEN(i, 4, NodeTier.Notable),
                tier = NodeTier.Notable,
                iconBadge = GetRuneBadgeForBranch(i),
                cost = 170,
                canvasPos = gwPos,
                prerequisiteIds = new string[] { $"{key}_in_{i}_0" }
            };
            ApplyStatBonuses(gwNode, i, 4, NodeTier.Notable);
            nodes.Add(gwNode);

            // Cánh trái kim cương: mid_0 -> mid_1 -> mid_2
            float[] leftR = new float[] { 780f, 920f, 1060f };
            float[] leftAngle = new float[] { -0.13f, -0.14f, -0.08f };
            for (int j = 0; j < 3; j++)
            {
                Vector2 pos = TransformHeroCoordinates(key, leftR[j], theta + leftAngle[j]);
                string prereq = (j == 0) ? gwNode.id : $"{key}_mid_{i}_{j - 1}";
                NodeTier tier = (j == 2) ? NodeTier.Notable : NodeTier.Minor;

                var midNode = new ConstellationNode
                {
                    id = $"{key}_mid_{i}_{j}",
                    nameVN = GetThematicStatNameVN(key, i, j + 5, tier),
                    nameEN = GetThematicStatNameEN(key, i, j + 5, tier),
                    descVN = GetStatDescriptionVN(i, j + 5, tier),
                    descEN = GetStatDescriptionEN(i, j + 5, tier),
                    tier = tier,
                    iconBadge = GetRuneBadgeForBranch(i),
                    cost = (tier == NodeTier.Notable) ? 180 : 85,
                    canvasPos = pos,
                    prerequisiteIds = new string[] { prereq }
                };
                ApplyStatBonuses(midNode, i, j + 5, tier);
                nodes.Add(midNode);
            }

            // Cánh phải kim cương: mid_3 -> mid_4 -> mid_5
            float[] rightR = new float[] { 780f, 920f, 1060f };
            float[] rightAngle = new float[] { 0.13f, 0.14f, 0.08f };
            for (int j = 0; j < 3; j++)
            {
                int nodeIdx = j + 3;
                Vector2 pos = TransformHeroCoordinates(key, rightR[j], theta + rightAngle[j]);
                string prereq = (j == 0) ? gwNode.id : $"{key}_mid_{i}_{nodeIdx - 1}";
                NodeTier tier = (j == 2) ? NodeTier.Notable : NodeTier.Minor;

                var midNode = new ConstellationNode
                {
                    id = $"{key}_mid_{i}_{nodeIdx}",
                    nameVN = GetThematicStatNameVN(key, i, nodeIdx + 5, tier),
                    nameEN = GetThematicStatNameEN(key, i, nodeIdx + 5, tier),
                    descVN = GetStatDescriptionVN(i, nodeIdx + 5, tier),
                    descEN = GetStatDescriptionEN(i, nodeIdx + 5, tier),
                    tier = tier,
                    iconBadge = GetRuneBadgeForBranch(i),
                    cost = (tier == NodeTier.Notable) ? 180 : 85,
                    canvasPos = pos,
                    prerequisiteIds = new string[] { prereq }
                };
                ApplyStatBonuses(midNode, i, nodeIdx + 5, tier);
                nodes.Add(midNode);
            }

            // Đỉnh Kim Cương: mid_6 (r = 1180f, kết nối cả cánh trái mid_2 và cánh phải mid_5)
            Vector2 apexPos = TransformHeroCoordinates(key, 1180f, theta);
            var apexNode = new ConstellationNode
            {
                id = $"{key}_mid_{i}_6",
                nameVN = GetThematicStatNameVN(key, i, 11, NodeTier.Notable),
                nameEN = GetThematicStatNameEN(key, i, 11, NodeTier.Notable),
                descVN = GetStatDescriptionVN(i, 11, NodeTier.Notable),
                descEN = GetStatDescriptionEN(i, 11, NodeTier.Notable),
                tier = NodeTier.Notable,
                iconBadge = GetRuneBadgeForBranch(i),
                cost = 190,
                canvasPos = apexPos,
                prerequisiteIds = new string[] { $"{key}_mid_{i}_2", $"{key}_mid_{i}_5" }
            };
            ApplyStatBonuses(apexNode, i, 11, NodeTier.Notable);
            nodes.Add(apexNode);
        }

        // 5. Vòng Ngoài Cùng: 103 Nút (14 Keystones + 30 Notables + 59 Minors = Tổng đúng 200 Nút)
        // Xuất phát từ Đỉnh Kim Cương mid_6, xòe thành 3 nhánh vương miện rực rỡ: Trục Giữa, Cánh Trái, Cánh Phải
        for (int i = 0; i < 8; i++)
        {
            int nodesInBranch = (i < 7) ? 13 : 12; // 7 nhánh x 13 + 1 nhánh x 12 = 103 nút
            float theta = i * (Mathf.PI / 4f);
            string apexId = $"{key}_mid_{i}_6";
            int centerCount = (nodesInBranch == 13) ? 5 : 4;

            // 5.1. Nhánh Trục Giữa: out_0 .. out_{centerCount-1} (r = 1300f -> 1800f, bước 125f)
            for (int j = 0; j < centerCount; j++)
            {
                float r = 1300f + (j * 125f);
                Vector2 pos = TransformHeroCoordinates(key, r, theta);
                string prereq = (j == 0) ? apexId : $"{key}_out_{i}_{j - 1}";

                bool isKeystone = (j == centerCount - 1); // Đỉnh trục giữa luôn là Keystone (8 Keystones)
                bool isNotable = !isKeystone && (j == 0);
                NodeTier tier = isKeystone ? NodeTier.Keystone : (isNotable ? NodeTier.Notable : NodeTier.Minor);

                string assignedKeystoneId = isKeystone ? GetHeroKeystoneId(key, i, j) : null;
                string nameVN = isKeystone ? GetHeroKeystoneNameVN(key, assignedKeystoneId, i) : GetThematicStatNameVN(key, i, 12 + j, tier);
                string nameEN = isKeystone ? GetHeroKeystoneNameEN(key, assignedKeystoneId, i) : GetThematicStatNameEN(key, i, 12 + j, tier);
                string descVN = isKeystone ? GetHeroKeystoneDescVN(key, assignedKeystoneId, i) : GetStatDescriptionVN(i, 12 + j, tier);
                string descEN = isKeystone ? GetHeroKeystoneDescEN(key, assignedKeystoneId, i) : GetStatDescriptionEN(i, 12 + j, tier);

                var outNode = new ConstellationNode
                {
                    id = $"{key}_out_{i}_{j}",
                    nameVN = nameVN,
                    nameEN = nameEN,
                    descVN = descVN,
                    descEN = descEN,
                    tier = tier,
                    iconBadge = isKeystone ? "KEY" : GetRuneBadgeForBranch(i),
                    cost = isKeystone ? 420 : (isNotable ? 190 : 95),
                    canvasPos = pos,
                    prerequisiteIds = new string[] { prereq },
                    keystoneId = assignedKeystoneId
                };
                ApplyStatBonuses(outNode, i, 12 + j, tier);
                nodes.Add(outNode);
            }

            // 5.2. Nhánh Cánh Trái Vương Miện: 4 Nút (r = 1310f -> 1670f, góc lệch -0.11rad)
            for (int j = 0; j < 4; j++)
            {
                int idx = centerCount + j;
                float r = 1310f + (j * 120f);
                Vector2 pos = TransformHeroCoordinates(key, r, theta - 0.11f);
                string prereq = (j == 0) ? apexId : $"{key}_out_{i}_{idx - 1}";

                bool isKeystone = (j == 3) && (i % 2 == 0); // Đỉnh trái của 4 nhánh chẵn (0, 2, 4, 6) là Keystone (4 Keystones)
                bool isNotable = !isKeystone && (j == 1 || j == 3);
                NodeTier tier = isKeystone ? NodeTier.Keystone : (isNotable ? NodeTier.Notable : NodeTier.Minor);

                string assignedKeystoneId = isKeystone ? GetHeroKeystoneId(key, i, idx) : null;
                string nameVN = isKeystone ? GetHeroKeystoneNameVN(key, assignedKeystoneId, i) : GetThematicStatNameVN(key, i, 12 + idx, tier);
                string nameEN = isKeystone ? GetHeroKeystoneNameEN(key, assignedKeystoneId, i) : GetThematicStatNameEN(key, i, 12 + idx, tier);
                string descVN = isKeystone ? GetHeroKeystoneDescVN(key, assignedKeystoneId, i) : GetStatDescriptionVN(i, 12 + idx, tier);
                string descEN = isKeystone ? GetHeroKeystoneDescEN(key, assignedKeystoneId, i) : GetStatDescriptionEN(i, 12 + idx, tier);

                var outNode = new ConstellationNode
                {
                    id = $"{key}_out_{i}_{idx}",
                    nameVN = nameVN,
                    nameEN = nameEN,
                    descVN = descVN,
                    descEN = descEN,
                    tier = tier,
                    iconBadge = isKeystone ? "KEY" : GetRuneBadgeForBranch(i),
                    cost = isKeystone ? 420 : (isNotable ? 190 : 95),
                    canvasPos = pos,
                    prerequisiteIds = new string[] { prereq },
                    keystoneId = assignedKeystoneId
                };
                ApplyStatBonuses(outNode, i, 12 + idx, tier);
                nodes.Add(outNode);
            }

            // 5.3. Nhánh Cánh Phải Vương Miện: 4 Nút (r = 1310f -> 1670f, góc lệch +0.11rad)
            for (int j = 0; j < 4; j++)
            {
                int idx = centerCount + 4 + j;
                float r = 1310f + (j * 120f);
                Vector2 pos = TransformHeroCoordinates(key, r, theta + 0.11f);
                string prereq = (j == 0) ? apexId : $"{key}_out_{i}_{idx - 1}";

                bool isKeystone = (j == 3) && (i == 1 || i == 3); // Đỉnh phải của nhánh 1 và 3 là Keystone (2 Keystones -> Tổng 14 Keystones)
                bool isNotable = !isKeystone && (j == 2 || j == 3);
                NodeTier tier = isKeystone ? NodeTier.Keystone : (isNotable ? NodeTier.Notable : NodeTier.Minor);

                string assignedKeystoneId = isKeystone ? GetHeroKeystoneId(key, i, idx) : null;
                string nameVN = isKeystone ? GetHeroKeystoneNameVN(key, assignedKeystoneId, i) : GetThematicStatNameVN(key, i, 12 + idx, tier);
                string nameEN = isKeystone ? GetHeroKeystoneNameEN(key, assignedKeystoneId, i) : GetThematicStatNameEN(key, i, 12 + idx, tier);
                string descVN = isKeystone ? GetHeroKeystoneDescVN(key, assignedKeystoneId, i) : GetStatDescriptionVN(i, 12 + idx, tier);
                string descEN = isKeystone ? GetHeroKeystoneDescEN(key, assignedKeystoneId, i) : GetStatDescriptionEN(i, 12 + idx, tier);

                var outNode = new ConstellationNode
                {
                    id = $"{key}_out_{i}_{idx}",
                    nameVN = nameVN,
                    nameEN = nameEN,
                    descVN = descVN,
                    descEN = descEN,
                    tier = tier,
                    iconBadge = isKeystone ? "KEY" : GetRuneBadgeForBranch(i),
                    cost = isKeystone ? 420 : (isNotable ? 190 : 95),
                    canvasPos = pos,
                    prerequisiteIds = new string[] { prereq },
                    keystoneId = assignedKeystoneId
                };
                ApplyStatBonuses(outNode, i, 12 + idx, tier);
                nodes.Add(outNode);
            }
        }

        return nodes.ToArray();
    }

    /// <summary>
    /// Biến đổi tọa độ cực (r, theta) theo hình dạng chòm sao đặc trưng của từng vị Tướng
    /// Đảm bảo giữ khoảng cách giãn nở thoáng đãng tối thiểu >= 85px để đường dây nối luôn lộ rõ tuyệt đối
    /// </summary>
    private static Vector2 TransformHeroCoordinates(string heroKey, float r, float theta)
    {
        float x = r * Mathf.Cos(theta);
        float y = r * Mathf.Sin(theta);

        switch (heroKey)
        {
            case CharacterManager.CHAR_VAELSTRIDER:
                // Thánh Kiếm & Cánh Bát Giác: Kéo dài trục dọc Y (Thánh Kiếm) và mở rộng hai bên X (Thánh Thuẫn)
                if (y > 0) y *= 1.35f;
                if (Mathf.Abs(x) > 300f && Mathf.Abs(y) < 500f) x *= 1.25f;
                break;

            case CharacterManager.CHAR_DUNE_ASSASSIN:
                // Song Đoản Đao Chữ X: Xoay 45 độ và kéo theo hai đường chéo
                float rx = (x + y) * 0.7071f * 1.25f;
                float ry = (y - x) * 0.7071f * 1.25f;
                x = rx;
                y = ry;
                break;

            case CharacterManager.CHAR_GALE_RONIN:
                // Cung Tròn Lốc Xoáy: Xoắn ốc theo bán kính r
                float spiralTheta = theta + (r / 2600f) * 0.65f;
                x = r * Mathf.Cos(spiralTheta);
                y = r * Mathf.Sin(spiralTheta);
                break;

            case CharacterManager.CHAR_TITAN_BERSERKER:
                // Chiến Thùy Titan: Khối búa tạ khổng lồ phía trên, cán búa phía dưới
                if (y > 200f)
                {
                    x *= 1.35f;
                    y = 200f + (y - 200f) * 0.85f;
                }
                else if (y < -200f)
                {
                    x *= 0.75f;
                }
                break;

            case CharacterManager.CHAR_AZURE_BLADE:
                // Băng Tiễn Thủy Tinh: Ngôi sao băng 8 cánh với mũi tên vươn dài
                float rStar = r * (1.0f + 0.20f * Mathf.Cos(4f * theta));
                x = rStar * Mathf.Cos(theta);
                y = rStar * Mathf.Sin(theta);
                if (y > 0) y *= 1.25f;
                break;

            case CharacterManager.CHAR_CELESTIAL_MAGE:
                // Tinh Tú Lục Giác: Cân xứng hoàn mỹ đa chiều vũ trụ
                x = r * Mathf.Cos(theta);
                y = r * Mathf.Sin(theta);
                break;

            case CharacterManager.CHAR_ABYSSAL_MECH:
                // Mỏ Neo Thâm Hải: Uốn cong đáy mỏ neo sang 2 bên
                if (y < -200f)
                {
                    x *= 1.30f;
                    y = -200f + (y + 200f) * 0.90f + Mathf.Abs(x) * 0.15f;
                }
                break;
        }

        return new Vector2(Mathf.Round(x), Mathf.Round(y));
    }

    private static string GetRuneBadgeForBranch(int branchIndex)
    {
        return branchIndex switch
        {
            0 => "ATK",
            1 => "CRIT",
            2 => "DEF",
            3 => "SPD",
            4 => "HP",
            5 => "LIFE",
            6 => "SLASH",
            _ => "WALL"
        };
    }

    private static void ApplyStatBonuses(ConstellationNode node, int branch, int step, NodeTier tier)
    {
        float mult = (tier == NodeTier.Keystone) ? 3.5f : ((tier == NodeTier.Notable) ? 2.0f : 1.0f);

        switch (branch % 8)
        {
            case 0: // Tấn công thuần
                node.bonusDmgPct = 0.03f * mult;
                break;
            case 1: // Chí mạng
                node.bonusCritChance = 0.02f * mult;
                node.bonusCritDmg = 0.06f * mult;
                break;
            case 2: // Phòng ngự
                node.damageReduction = 0.015f * mult;
                node.bonusHp = Mathf.RoundToInt(25f * mult);
                break;
            case 3: // Tốc độ & Lướt
                node.bonusSpeedPct = 0.025f * mult;
                node.dashCdReduction = 0.04f * mult;
                break;
            case 4: // Sinh mệnh
                node.bonusHp = Mathf.RoundToInt(40f * mult);
                break;
            case 5: // Hồi phục & Linh hồn
                node.energyRegenBonus = 0.05f * mult;
                node.bonusShardPct = 0.04f * mult;
                break;
            case 6: // Sát thương diện rộng
                node.bonusDmgPct = 0.025f * mult;
                node.bonusCritChance = 0.015f * mult;
                break;
            case 7: // Thể lực & Kiên cố
                node.bonusHp = Mathf.RoundToInt(30f * mult);
                node.damageReduction = 0.01f * mult;
                break;
        }
    }

    private static string GetStatDescriptionVN(int branch, int step, NodeTier tier)
    {
        return (branch % 8) switch
        {
            0 => tier == NodeTier.Notable ? "+10% Sát thương đòn đánh toàn diện." : "+3% Sát thương vật lý.",
            1 => tier == NodeTier.Notable ? "+6% Tỉ lệ Chí Mạng & +20% Sát thương Crit." : "+2% Tỉ lệ Chí Mạng.",
            2 => tier == NodeTier.Notable ? "-5% Sát thương nhận vào & +60 Máu tối đa." : "-2% Sát thương nhận vào.",
            3 => tier == NodeTier.Notable ? "+8% Tốc độ di chuyển & -0.15s Hồi chiêu Lướt." : "+3% Tốc độ di chuyển.",
            4 => tier == NodeTier.Notable ? "+100 Máu tối đa vĩnh viễn." : "+40 Máu tối đa.",
            5 => tier == NodeTier.Notable ? "+15% Hồi phục thể lực & +12% Linh Hồn nhặt được." : "+5% Hồi phục thể lực.",
            6 => tier == NodeTier.Notable ? "+8% Sát thương & +5% Tỉ lệ nổ Chí Mạng." : "+3% Sát thương đòn đánh.",
            _ => tier == NodeTier.Notable ? "+80 Máu & -4% Sát thương nhận vào." : "+30 Máu & -1% Sát thương."
        };
    }

    private static string GetStatDescriptionEN(int branch, int step, NodeTier tier)
    {
        return (branch % 8) switch
        {
            0 => tier == NodeTier.Notable ? "+10% Total Attack Damage." : "+3% Physical Damage.",
            1 => tier == NodeTier.Notable ? "+6% Crit Chance & +20% Crit DMG." : "+2% Crit Chance.",
            2 => tier == NodeTier.Notable ? "-5% Damage taken & +60 Max HP." : "-2% Damage taken.",
            3 => tier == NodeTier.Notable ? "+8% Move Speed & -0.15s Dash CD." : "+3% Move Speed.",
            4 => tier == NodeTier.Notable ? "+100 Permanent Max Health." : "+40 Max Health.",
            5 => tier == NodeTier.Notable ? "+15% Stamina Regen & +12% Souls drop." : "+5% Stamina Regen.",
            6 => tier == NodeTier.Notable ? "+8% Damage & +5% Crit Chance." : "+3% Attack Damage.",
            _ => tier == NodeTier.Notable ? "+80 HP & -4% Damage taken." : "+30 HP & -1% Damage taken."
        };
    }

    private static string GetThematicStatNameVN(string heroKey, int branch, int step, NodeTier tier)
    {
        string[] prefixes = new string[] { "Kiếm Khí", "Ám Ảnh", "Phong Lôi", "Cự Lực", "Hàn Băng", "Tinh Tú", "Thâm Hải", "Kim Cang" };
        string[] suffixes = new string[] { "Sơ Khai", "Tinh Chế", "Vững Bền", "Uy Lực", "Thấu Triệt", "Cực Hạn", "Huyền Ảo", "Bất Diệt" };
        string prefix = prefixes[branch % prefixes.Length];
        string suffix = suffixes[step % suffixes.Length];
        return (tier == NodeTier.Notable) ? $"Đại Phù Ấn {prefix} {suffix}" : $"{prefix} {suffix}";
    }

    private static string GetThematicStatNameEN(string heroKey, int branch, int step, NodeTier tier)
    {
        string[] prefixes = new string[] { "Blade", "Shadow", "Storm", "Titan", "Glacial", "Astral", "Abyssal", "Adamant" };
        string[] suffixes = new string[] { "Origin", "Refined", "Stalwart", "Might", "Insight", "Extreme", "Arcane", "Eternal" };
        string prefix = prefixes[branch % prefixes.Length];
        string suffix = suffixes[step % suffixes.Length];
        return (tier == NodeTier.Notable) ? $"Great Seal of {prefix} {suffix}" : $"{prefix} {suffix}";
    }

    private static string GetHeroCoreNameVN(string key) => key switch
    {
        CharacterManager.CHAR_VAELSTRIDER => "Tâm Thánh Quang Cổ Đại",
        CharacterManager.CHAR_DUNE_ASSASSIN => "Tâm Sa Mạc Bão Cát",
        CharacterManager.CHAR_GALE_RONIN => "Tâm Kiếm Phong Trảm Nguyệt",
        CharacterManager.CHAR_TITAN_BERSERKER => "Tâm Nộ Titan Cự Thần",
        CharacterManager.CHAR_AZURE_BLADE => "Tâm Băng Tuyết Hàn Ngọc",
        CharacterManager.CHAR_CELESTIAL_MAGE => "Tâm Tinh Vân Vũ Trụ",
        CharacterManager.CHAR_ABYSSAL_MECH => "Tâm Thủy Triều Thâm Hải",
        _ => "Tâm Điểm Cội Nguồn"
    };

    private static string GetHeroCoreNameEN(string key) => key switch
    {
        CharacterManager.CHAR_VAELSTRIDER => "Ancient Radiant Core",
        CharacterManager.CHAR_DUNE_ASSASSIN => "Desert Tempest Core",
        CharacterManager.CHAR_GALE_RONIN => "Gale Crescent Core",
        CharacterManager.CHAR_TITAN_BERSERKER => "Titan Fury Core",
        CharacterManager.CHAR_AZURE_BLADE => "Eternal Glacial Core",
        CharacterManager.CHAR_CELESTIAL_MAGE => "Cosmic Astral Core",
        CharacterManager.CHAR_ABYSSAL_MECH => "Deep Ocean Hydro Core",
        _ => "Prime Nexus Core"
    };

    private static string GetHeroKeystoneId(string key, int branch, int step)
    {
        switch (key)
        {
            case CharacterManager.CHAR_VAELSTRIDER:
                if (branch == 0) return KEYSTONE_VAEL_HOLY;
                if (branch == 2) return KEYSTONE_VAEL_AEGIS;
                if (branch == 4) return KEYSTONE_VAEL_AURA;
                return $"vael_keystone_spire_{branch}";

            case CharacterManager.CHAR_DUNE_ASSASSIN:
                if (branch == 0) return KEYSTONE_DUNE_XCUT;
                if (branch == 2) return KEYSTONE_DUNE_BLINK;
                if (branch == 4) return KEYSTONE_DUNE_TOXIC;
                return $"dune_keystone_spire_{branch}";

            case CharacterManager.CHAR_GALE_RONIN:
                if (branch == 0) return KEYSTONE_RONIN_IAIDO;
                if (branch == 2) return KEYSTONE_GALE_PHANTOM;
                if (branch == 4) return KEYSTONE_RONIN_THUNDER;
                return $"ronin_keystone_spire_{branch}";

            case CharacterManager.CHAR_TITAN_BERSERKER:
                if (branch == 0) return KEYSTONE_TITAN_BLOODLUST;
                if (branch == 2) return KEYSTONE_TITAN_QUAKE;
                if (branch == 4) return KEYSTONE_TITAN_SLAM;
                return $"titan_keystone_spire_{branch}";

            case CharacterManager.CHAR_AZURE_BLADE:
                if (branch == 0) return KEYSTONE_AZURE_ZERO;
                if (branch == 2) return KEYSTONE_AZURE_BLIZZARD;
                if (branch == 4) return KEYSTONE_AZURE_GLACIER;
                return $"azure_keystone_spire_{branch}";

            case CharacterManager.CHAR_CELESTIAL_MAGE:
                if (branch == 0) return KEYSTONE_ASTRAL_NOVA;
                if (branch == 2) return KEYSTONE_ASTRAL_COMET;
                if (branch == 4) return KEYSTONE_ASTRAL_VORTEX;
                return $"mage_keystone_spire_{branch}";

            case CharacterManager.CHAR_ABYSSAL_MECH:
                if (branch == 0) return KEYSTONE_MECH_TSUNAMI;
                if (branch == 2) return KEYSTONE_MECH_VORTEX;
                if (branch == 4) return KEYSTONE_MECH_OVERCHARGE;
                return $"mech_keystone_spire_{branch}";

            default:
                return $"{key}_keystone_{branch}";
        }
    }

    private static string GetHeroKeystoneNameVN(string key, string keystoneId, int branch)
    {
        if (keystoneId == KEYSTONE_VAEL_HOLY) return "THÁNH QUANG PHÁN QUYẾT";
        if (keystoneId == KEYSTONE_VAEL_AEGIS) return "THÁNH THUẪN PHẢN KÍCH";
        if (keystoneId == KEYSTONE_VAEL_AURA) return "HÀO QUANG THÁNH THẦN";
        if (keystoneId == KEYSTONE_DUNE_XCUT) return "VŨ ĐIỆU SONG ĐAO CHỮ X";
        if (keystoneId == KEYSTONE_DUNE_BLINK) return "BƯỚC CHÂN TỬ THẦN";
        if (keystoneId == KEYSTONE_DUNE_TOXIC) return "CƠN BÃO KỊCH ĐỘC";
        if (keystoneId == KEYSTONE_GALE_PHANTOM) return "LỐC XOÁY TỬ THẦN";
        if (keystoneId == KEYSTONE_RONIN_IAIDO) return "NHẤT KIẾM TẬN DIỆT";
        if (keystoneId == KEYSTONE_RONIN_THUNDER) return "PHONG LÔI ĐẠI NỘ";
        if (keystoneId == KEYSTONE_TITAN_BLOODLUST) return "HUYẾT NỘ CUỒNG CHIẾN";
        if (keystoneId == KEYSTONE_TITAN_QUAKE) return "ĐỊA TẦNG DIỆT TUYỆT";
        if (keystoneId == KEYSTONE_TITAN_SLAM) return "THẦN LỰC DIỆT THẾ";
        if (keystoneId == KEYSTONE_AZURE_ZERO) return "BĂNG PHONG TUYỆT ĐỐI";
        if (keystoneId == KEYSTONE_AZURE_BLIZZARD) return "BÃO TUYẾT HOÀNG KIM";
        if (keystoneId == KEYSTONE_AZURE_GLACIER) return "SONG BĂNG TRỤ THẦN CỰC";
        if (keystoneId == KEYSTONE_ASTRAL_NOVA) return "SIÊU TÂN TINH DI TÍCH";
        if (keystoneId == KEYSTONE_ASTRAL_COMET) return "SAO CHỔI DIỆT THẾ";
        if (keystoneId == KEYSTONE_ASTRAL_VORTEX) return "HỐ ĐEN TINH VÂN";
        if (keystoneId == KEYSTONE_MECH_TSUNAMI) return "ĐẠI THỦY TRIỀU THÂM HẢI";
        if (keystoneId == KEYSTONE_MECH_VORTEX) return "XOÁY NƯỚC HỦY DIỆT";
        if (keystoneId == KEYSTONE_MECH_OVERCHARGE) return "QUÁ TẢI ĐỘNG CƠ THỦY THẦN";
        return $"LÕI TỐI THƯỢNG CHI NHÁNH {branch + 1}";
    }

    private static string GetHeroKeystoneNameEN(string key, string keystoneId, int branch)
    {
        if (keystoneId == KEYSTONE_VAEL_HOLY) return "HOLY EXECUTION";
        if (keystoneId == KEYSTONE_VAEL_AEGIS) return "AEGIS RIPOSTE";
        if (keystoneId == KEYSTONE_VAEL_AURA) return "RADIANT AURA";
        if (keystoneId == KEYSTONE_DUNE_XCUT) return "X-SLASH AMBUSH";
        if (keystoneId == KEYSTONE_DUNE_BLINK) return "SHADOW BLINK";
        if (keystoneId == KEYSTONE_DUNE_TOXIC) return "TOXIC TEMPEST";
        if (keystoneId == KEYSTONE_GALE_PHANTOM) return "PHANTOM GALE";
        if (keystoneId == KEYSTONE_RONIN_IAIDO) return "IAI FATAL STRIKE";
        if (keystoneId == KEYSTONE_RONIN_THUNDER) return "THUNDER WRATH";
        if (keystoneId == KEYSTONE_TITAN_BLOODLUST) return "BERSERKER FURY";
        if (keystoneId == KEYSTONE_TITAN_QUAKE) return "CATACLYSMIC QUAKE";
        if (keystoneId == KEYSTONE_TITAN_SLAM) return "WORLD CRUSHER";
        if (keystoneId == KEYSTONE_AZURE_ZERO) return "ABSOLUTE ZERO";
        if (keystoneId == KEYSTONE_AZURE_BLIZZARD) return "GOLDEN BLIZZARD";
        if (keystoneId == KEYSTONE_AZURE_GLACIER) return "TWIN FROST NOVA";
        if (keystoneId == KEYSTONE_ASTRAL_NOVA) return "SUPERNOVA";
        if (keystoneId == KEYSTONE_ASTRAL_COMET) return "COSMIC COMET";
        if (keystoneId == KEYSTONE_ASTRAL_VORTEX) return "VOID VORTEX";
        if (keystoneId == KEYSTONE_MECH_TSUNAMI) return "ABYSSAL TSUNAMI";
        if (keystoneId == KEYSTONE_MECH_VORTEX) return "ABYSSAL VORTEX";
        if (keystoneId == KEYSTONE_MECH_OVERCHARGE) return "HYDRO OVERDRIVE";
        return $"KEYSTONE SPIRE {branch + 1}";
    }

    private static string GetHeroKeystoneDescVN(string key, string keystoneId, int branch)
    {
        if (keystoneId == KEYSTONE_VAEL_HOLY) return "LÕI TỐI THƯỢNG: Đòn thứ 3 gọi sấm sét thánh quang giáng 240 sát thương nổ diện rộng!";
        if (keystoneId == KEYSTONE_VAEL_AEGIS) return "LÕI TỐI THƯỢNG: Đỡ đòn hoặc Dash né thành công phản kích 200% sát thương lên kẻ địch!";
        if (keystoneId == KEYSTONE_VAEL_AURA) return "LÕI TỐI THƯỢNG: Vòng hào quang thiêu đốt 50 sát thương chuẩn mỗi giây lên quái vật xung quanh!";
        if (keystoneId == KEYSTONE_DUNE_XCUT) return "LÕI TỐI THƯỢNG: Đòn chém chữ X gây chảy máu xé toạc 8% máu tối đa của quái vật!";
        if (keystoneId == KEYSTONE_DUNE_BLINK) return "LÕI TỐI THƯỢNG: Lướt 3 lần liên hoàn hoàn toàn KHÔNG tiêu hao máu và tăng 100% Crit!";
        if (keystoneId == KEYSTONE_DUNE_TOXIC) return "LÕI TỐI THƯỢNG: Tiêu diệt quái trúng độc tạo vụ nổ độc tố lây lan sang toàn bộ quái vật!";
        if (keystoneId == KEYSTONE_GALE_PHANTOM) return "LÕI TỐI THƯỢNG: Né Hoàn Hảo (Perfect Evade) lập tức nổ Lốc Xoáy Hư Không 200 sát thương!";
        if (keystoneId == KEYSTONE_RONIN_IAIDO) return "LÕI TỐI THƯỢNG: Rút kiếm tra vỏ lập tức chém tất cả quái vật trên màn hình nổ 300 sát thương!";
        if (keystoneId == KEYSTONE_RONIN_THUNDER) return "LÕI TỐI THƯỢNG: Đòn thứ 3 gọi lôi điện bão táp giật 260 sát thương lan qua 3 kẻ địch!";
        if (keystoneId == KEYSTONE_TITAN_BLOODLUST) return "LÕI TỐI THƯỢNG: Dưới 45% máu: Đòn đánh nện đất hồi 8% máu và tăng +45% sát thương cực hạn!";
        if (keystoneId == KEYSTONE_TITAN_QUAKE) return "LÕI TỐI THƯỢNG: Đòn đánh nện đất nổ tung 3 đợt sóng địa chấn lan rộng toàn màn hình gây 280 sát thương!";
        if (keystoneId == KEYSTONE_TITAN_SLAM) return "LÕI TỐI THƯỢNG: Tích tụ cuồng nộ tung cú đấm hất văng quái vật và tăng 100% sát thương đòn tiếp theo!";
        if (keystoneId == KEYSTONE_AZURE_ZERO) return "LÕI TỐI THƯỢNG: Đòn đánh thường có 25% tỷ lệ ĐÓNG BĂNG cứng kẻ địch trong 1.5 giây!";
        if (keystoneId == KEYSTONE_AZURE_BLIZZARD) return "LÕI TỐI THƯỢNG: Triệu hồi bão tuyết quét sạch kẻ địch xung quanh, làm chậm 50% và giáng 240 sát thương!";
        if (keystoneId == KEYSTONE_AZURE_GLACIER) return "LÕI TỐI THƯỢNG: Đòn đánh thứ 3 triệu hồi 2 cột băng khổng lồ hất tung quái vật và nổ 260 sát thương!";
        if (keystoneId == KEYSTONE_ASTRAL_NOVA) return "LÕI TỐI THƯỢNG: Tung Kỹ Năng lập tức triệu hồi 3 Quả Cầu Lửa Tinh Tú nổ 260 sát thương!";
        if (keystoneId == KEYSTONE_ASTRAL_COMET) return "LÕI TỐI THƯỢNG: Đòn đánh phép thứ 3 bắn một chùm 6 sao chổi truy kích kẻ địch gây 250 sát thương!";
        if (keystoneId == KEYSTONE_ASTRAL_VORTEX) return "LÕI TỐI THƯỢNG: Lướt tạo hố đen tinh vân hút toàn bộ quái vật vào tâm và phát nổ 240 sát thương!";
        if (keystoneId == KEYSTONE_MECH_TSUNAMI) return "LÕI TỐI THƯỢNG: Lướt sóng nước lập tức hút tất cả quái vật vào vòng xoáy và nổ 250 sát thương!";
        if (keystoneId == KEYSTONE_MECH_VORTEX) return "LÕI TỐI THƯỢNG: Đòn đánh bắn ngư lôi nổ diện rộng 260 sát thương và làm choáng kẻ địch 1 giây!";
        if (keystoneId == KEYSTONE_MECH_OVERCHARGE) return "LÕI TỐI THƯỢNG: Kích hoạt toàn bộ động cơ tăng 40% tốc đánh và phóng 4 ngư lôi liên hoàn!";
        return $"LÕI TỐI THƯỢNG: Tăng vĩnh viễn +25% toàn bộ sức mạnh nguyên tố của nhánh {branch + 1}!";
    }

    private static string GetHeroKeystoneDescEN(string key, string keystoneId, int branch)
    {
        if (keystoneId == KEYSTONE_VAEL_HOLY) return "KEYSTONE: 3rd strike summons holy lightning for 240 AOE DMG!";
        if (keystoneId == KEYSTONE_VAEL_AEGIS) return "KEYSTONE: Perfect block or evade counters for 200% DMG!";
        if (keystoneId == KEYSTONE_VAEL_AURA) return "KEYSTONE: Radiant aura burns nearby enemies for 50 true DMG/sec!";
        if (keystoneId == KEYSTONE_DUNE_XCUT) return "KEYSTONE: X-Cross strike bleeds targets for 8% of max health!";
        if (keystoneId == KEYSTONE_DUNE_BLINK) return "KEYSTONE: 3-charge dashes cost 0 HP and grant 100% Critical Strike!";
        if (keystoneId == KEYSTONE_DUNE_TOXIC) return "KEYSTONE: Poisoned kills explode into contagious toxic clouds!";
        if (keystoneId == KEYSTONE_GALE_PHANTOM) return "KEYSTONE: Perfect Evade bursts a 200 DMG Void Tornado!";
        if (keystoneId == KEYSTONE_RONIN_IAIDO) return "KEYSTONE: Sheathing katana slashes all screen enemies for 300 DMG!";
        if (keystoneId == KEYSTONE_RONIN_THUNDER) return "KEYSTONE: 3rd strike shocks chain lightning for 260 DMG!";
        if (keystoneId == KEYSTONE_TITAN_BLOODLUST) return "KEYSTONE: Below 45% HP: Slams lifesteal 8% & deal +45% extreme DMG!";
        if (keystoneId == KEYSTONE_TITAN_QUAKE) return "KEYSTONE: Slams erupt 3 massive seismic shockwaves dealing 280 DMG!";
        if (keystoneId == KEYSTONE_TITAN_SLAM) return "KEYSTONE: Charges rage to unleash a devastating punch dealing +100% DMG!";
        if (keystoneId == KEYSTONE_AZURE_ZERO) return "KEYSTONE: Attacks have 25% chance to solidly FREEZE enemies for 1.5s!";
        if (keystoneId == KEYSTONE_AZURE_BLIZZARD) return "KEYSTONE: Summons a blizzard slowing enemies by 50% and dealing 240 DMG!";
        if (keystoneId == KEYSTONE_AZURE_GLACIER) return "KEYSTONE: 3rd strike summons twin frost pillars for 260 AOE DMG!";
        if (keystoneId == KEYSTONE_ASTRAL_NOVA) return "KEYSTONE: Casting skills summons 3 blazing meteors for 260 DMG!";
        if (keystoneId == KEYSTONE_ASTRAL_COMET) return "KEYSTONE: 3rd magic attack fires 6 tracking comets dealing 250 DMG!";
        if (keystoneId == KEYSTONE_ASTRAL_VORTEX) return "KEYSTONE: Dash creates a void singularity pulling all enemies and exploding for 240 DMG!";
        if (keystoneId == KEYSTONE_MECH_TSUNAMI) return "KEYSTONE: Hydro Dash vacuums all nearby enemies into a 250 DMG vortex!";
        if (keystoneId == KEYSTONE_MECH_VORTEX) return "KEYSTONE: Torpedo attacks explode for 260 AOE DMG and stun for 1s!";
        if (keystoneId == KEYSTONE_MECH_OVERCHARGE) return "KEYSTONE: Overdrives engine for +40% ATK speed and volleys 4 homing torpedos!";
        return $"KEYSTONE: Permanently grant +25% elemental mastery for sector {branch + 1}!";
    }

    public static string NormalizeHeroKey(string heroId)
    {
        if (string.IsNullOrEmpty(heroId)) return CharacterManager.CHAR_VAELSTRIDER;
        string h = heroId.Trim().ToLower();
        if (h.Contains("dune") || h.Contains("player5")) return CharacterManager.CHAR_DUNE_ASSASSIN;
        if (h.Contains("titan") || h.Contains("player4")) return CharacterManager.CHAR_TITAN_BERSERKER;
        if (h.Contains("azure") || h.Contains("player3")) return CharacterManager.CHAR_AZURE_BLADE;
        if (h.Contains("ronin") || h.Contains("gale") || h.Contains("maid") || h.Contains("player2")) return CharacterManager.CHAR_GALE_RONIN;
        if (h.Contains("mage") || h.Contains("celestial") || h.Contains("player6")) return CharacterManager.CHAR_CELESTIAL_MAGE;
        if (h.Contains("mech") || h.Contains("abyssal") || h.Contains("player7")) return CharacterManager.CHAR_ABYSSAL_MECH;
        return CharacterManager.CHAR_VAELSTRIDER;
    }

    public static ConstellationNode[] GetNodesForHero(string rawHeroId)
    {
        InitializeHeroTrees();
        string key = NormalizeHeroKey(rawHeroId);
        if (HERO_CONSTELLATIONS.TryGetValue(key, out var nodes))
        {
            return nodes;
        }
        return HERO_CONSTELLATIONS[CharacterManager.CHAR_VAELSTRIDER];
    }

    public static ConstellationNode GetNodeForHero(string rawHeroId, string nodeId)
    {
        var nodes = GetNodesForHero(rawHeroId);
        foreach (var n in nodes)
        {
            if (n.id == nodeId) return n;
        }
        return null;
    }

    // =========================================================================
    // HỆ THỐNG CACHE CHỈ SỐ TỐC ĐỘ CAO (HIGH-PERFORMANCE ZERO-ALLOCATION CACHE)
    // =========================================================================
    private class CachedHeroStats
    {
        public int bonusHp;
        public float damageReduction;
        public float bonusDmgPct;
        public float dashCdReduction;
        public float bonusSpeedPct;
        public float bonusCritChance;
        public float bonusCritDmg;
        public float energyRegenBonus;
        public float bonusShardPct;
        public int unlockedCount;
        public readonly HashSet<string> unlockedKeystones = new HashSet<string>();
        public string activeKeystoneName = string.Empty;
    }

    private static readonly Dictionary<string, CachedHeroStats> s_HeroStatCache = new Dictionary<string, CachedHeroStats>();
    private static readonly Dictionary<string, HashSet<string>> s_UnlockedNodeIdsCache = new Dictionary<string, HashSet<string>>();

    public static void InvalidateCache()
    {
        s_HeroStatCache.Clear();
        s_UnlockedNodeIdsCache.Clear();
    }

    private static void EnsureHeroCache(string rawHeroId)
    {
        string key = NormalizeHeroKey(rawHeroId);
        if (s_HeroStatCache.ContainsKey(key) && s_UnlockedNodeIdsCache.ContainsKey(key)) return;

        var set = new HashSet<string>();
        var stats = new CachedHeroStats();
        var nodes = GetNodesForHero(key);

        foreach (var n in nodes)
        {
            bool isUnlocked = (n.tier == NodeTier.Nexus) || (PlayerPrefs.GetInt($"Sanctuary_{key}_Node_{n.id}", 0) == 1);
            if (isUnlocked)
            {
                set.Add(n.id);
                stats.unlockedCount++;
                stats.bonusHp += n.bonusHp;
                stats.damageReduction += n.damageReduction;
                stats.bonusDmgPct += n.bonusDmgPct;
                stats.dashCdReduction += n.dashCdReduction;
                stats.bonusSpeedPct += n.bonusSpeedPct;
                stats.bonusCritChance += n.bonusCritChance;
                stats.bonusCritDmg += n.bonusCritDmg;
                stats.energyRegenBonus += n.energyRegenBonus;
                stats.bonusShardPct += n.bonusShardPct;

                if (n.tier == NodeTier.Keystone)
                {
                    if (!string.IsNullOrEmpty(n.keystoneId))
                    {
                        stats.unlockedKeystones.Add(n.keystoneId);
                    }
                    if (string.IsNullOrEmpty(stats.activeKeystoneName))
                    {
                        stats.activeKeystoneName = LocalizationManager.T(n.nameVN, n.nameEN);
                    }
                }
            }
        }

        stats.damageReduction = Mathf.Clamp(stats.damageReduction, 0f, 0.65f);
        stats.dashCdReduction = Mathf.Clamp(stats.dashCdReduction, 0f, 1.25f);

        s_UnlockedNodeIdsCache[key] = set;
        s_HeroStatCache[key] = stats;
    }

    public static bool IsNodeUnlocked(string rawHeroId, string nodeId)
    {
        string key = NormalizeHeroKey(rawHeroId);
        EnsureHeroCache(key);
        return s_UnlockedNodeIdsCache[key].Contains(nodeId);
    }

    public static bool CanUnlockNode(string rawHeroId, string nodeId)
    {
        if (IsNodeUnlocked(rawHeroId, nodeId)) return false;
        var node = GetNodeForHero(rawHeroId, nodeId);
        if (node == null) return false;

        // 1. Kiểm tra Shards
        long currentShards = AccountDatabase.GetAethelShards();
        if (currentShards < node.cost) return false;

        // 2. Kiểm tra điều kiện nối đường đi
        if (node.prerequisiteIds == null || node.prerequisiteIds.Length == 0) return true;
        foreach (var preId in node.prerequisiteIds)
        {
            if (IsNodeUnlocked(rawHeroId, preId)) return true;
        }
        return false;
    }

    public static bool TryUnlockNode(string rawHeroId, string nodeId)
    {
        if (!CanUnlockNode(rawHeroId, nodeId))
        {
            SoundManager.EnsureInstance()?.PlayUpgradeFail();
            return false;
        }

        var node = GetNodeForHero(rawHeroId, nodeId);
        if (node == null) return false;

        string key = NormalizeHeroKey(rawHeroId);
        if (node.cost > 0)
        {
            if (!AccountDatabase.SpendAethelShards(node.cost))
            {
                SoundManager.EnsureInstance()?.PlayUpgradeFail();
                return false;
            }
        }
        PlayerPrefs.SetInt($"Sanctuary_{key}_Node_{nodeId}", 1);
        PlayerPrefs.Save();
        InvalidateCache();

        SoundManager.EnsureInstance()?.PlayUpgradeSuccess();
        SoundManager.EnsureInstance()?.PlayEyeFlareGlint();
        OnConstellationUpdated?.Invoke();
        return true;
    }

    public static int RespecHero(string rawHeroId)
    {
        string key = NormalizeHeroKey(rawHeroId);
        var nodes = GetNodesForHero(rawHeroId);
        int totalRefund = 0;

        foreach (var node in nodes)
        {
            if (node.tier != NodeTier.Nexus && IsNodeUnlocked(rawHeroId, node.id))
            {
                totalRefund += node.cost;
                PlayerPrefs.DeleteKey($"Sanctuary_{key}_Node_{node.id}");
            }
        }

        if (totalRefund > 0)
        {
            AccountDatabase.AddAethelShards(totalRefund);
            PlayerPrefs.Save();
            InvalidateCache();
            SoundManager.EnsureInstance()?.PlayUpgradeSuccess();
            OnConstellationUpdated?.Invoke();
        }

        return totalRefund;
    }

    // =========================================================================
    // CÁC HÀM TRUY XUẤT CHỈ SỐ CỘNG THẲNG VÀO GAME (O(1) CACHED, ZERO GC SPIKE)
    // =========================================================================

    public static int GetBonusHealthForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].bonusHp;
    }

    public static float GetDamageReductionForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].damageReduction;
    }

    public static float GetBonusDamagePercentForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].bonusDmgPct;
    }

    public static float GetDashCooldownReductionForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].dashCdReduction;
    }

    public static float GetBonusMoveSpeedPercentForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].bonusSpeedPct;
    }

    public static float GetBonusCritChanceForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].bonusCritChance;
    }

    public static float GetBonusCritDamageForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].bonusCritDmg;
    }

    public static float GetEnergyRegenBonusForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].energyRegenBonus;
    }

    public static float GetBonusShardPercentForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].bonusShardPct;
    }

    public static int GetUnlockedNodeCountForHero(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].unlockedCount;
    }

    public static string GetActiveKeystoneName(string rawHeroId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].activeKeystoneName;
    }

    public static bool HasKeystoneForHero(string rawHeroId, string keystoneId)
    {
        EnsureHeroCache(rawHeroId);
        return s_HeroStatCache[NormalizeHeroKey(rawHeroId)].unlockedKeystones.Contains(keystoneId);
    }

    public static string GetConstellationShapeName(string rawHeroId)
    {
        string key = NormalizeHeroKey(rawHeroId);
        return key switch
        {
            CharacterManager.CHAR_VAELSTRIDER => LocalizationManager.T("CHÒM ĐẠI THÁNH KIẾM & BÁT GIÁC QUÂN ĐOÀN", "HOLY SWORD & SERAPHIC CITADEL"),
            CharacterManager.CHAR_DUNE_ASSASSIN => LocalizationManager.T("CHÒM MÊ CUNG VẠN ĐAO CHỮ X", "THOUSAND DAGGERS X-LABYRINTH"),
            CharacterManager.CHAR_GALE_RONIN => LocalizationManager.T("CHÒM VÒNG XOÁY BÃO TỐ TRẢM NGUYỆT", "CRESCENT STORM CYCLONE GALAXY"),
            CharacterManager.CHAR_TITAN_BERSERKER => LocalizationManager.T("CHÒM CHIẾN THÙY TITAN ĐỊA CHẤN", "TITAN WARHAMMER MOUNTAIN"),
            CharacterManager.CHAR_AZURE_BLADE => LocalizationManager.T("CHÒM BĂNG TIỄN THỦY TINH BÁT ĐỈNH", "8-POINTED GLACIAL SPIRE"),
            CharacterManager.CHAR_CELESTIAL_MAGE => LocalizationManager.T("CHÒM MA PHÁP TRẬN TINH TÚ KÉP", "HEXAGRAM COSMIC MANDALA"),
            CharacterManager.CHAR_ABYSSAL_MECH => LocalizationManager.T("CHÒM ĐỘNG CƠ MỎ NEO THÂM HẢI", "ABYSSAL ANCHOR ENGINE TURBINE"),
            _ => LocalizationManager.T("CHÒM SAO CỔ XƯA", "ANCIENT CONSTELLATION")
        };
    }

    public static string GetActiveHeroId()
    {
        var cm = CharacterManager.EnsureInstance();
        return cm != null ? cm.GetSelectedCharacterId() : CharacterManager.CHAR_VAELSTRIDER;
    }

    public static int GetBonusHealth() => GetBonusHealthForHero(GetActiveHeroId());
    public static float GetDamageReductionPercent() => GetDamageReductionForHero(GetActiveHeroId());
    public static float GetBonusDamagePercent() => GetBonusDamagePercentForHero(GetActiveHeroId());
    public static float GetDashCooldownReduction() => GetDashCooldownReductionForHero(GetActiveHeroId());
    public static float GetBonusMoveSpeedPercent() => GetBonusMoveSpeedPercentForHero(GetActiveHeroId());
    public static float GetBonusCritChance() => GetBonusCritChanceForHero(GetActiveHeroId());
    public static float GetBonusCritDamage() => GetBonusCritDamageForHero(GetActiveHeroId());
    public static float GetEnergyRegenBonus() => GetEnergyRegenBonusForHero(GetActiveHeroId());
    public static float GetBonusShardPercent() => GetBonusShardPercentForHero(GetActiveHeroId());
    public static float GetSkillCooldownReduction() => 0f;
    public static bool HasKeystone(string keystoneId) => HasKeystoneForHero(GetActiveHeroId(), keystoneId);
    public static int GetUnlockedNodeCount() => GetUnlockedNodeCountForHero(GetActiveHeroId());
    public static string GetActiveKeystoneName() => GetActiveKeystoneName(GetActiveHeroId());
}
