using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 4 bậc độ khó cho 500 Nhiệm Vụ Hệ Thống & Hợp Đồng Vô Hạn.
/// </summary>
public enum SurvivalQuestDifficulty
{
    Medium = 0,     // Trung Bình
    Hard = 1,       // Khó
    Extreme = 2,    // Cực Khó
    Demon = 3       // Ác Quỷ
}

/// <summary>
/// VAELSTRIDER: RUINBOUND - Cơ Sở Dữ Liệu Nhiệm Vụ Sinh Tồn (bảng tĩnh song ngữ, 0 AssetDatabase).
/// - Hành Trình (Journey): 12 bước tuần tự dẫn người mới qua toàn bộ vòng lặp sinh tồn.
/// - Hằng Ngày (DailyPool): mỗi bình minh bốc 3 mẫu khác loại theo seed DayNumber.
/// - Hệ Thống Thành Tích (SystemQuests): đúng 500 nhiệm vụ (25 chuỗi x 20 bậc) chia 4 cấp
///   Trung Bình / Khó / Cực Khó / Ác Quỷ — độ khó càng cao phần thưởng càng khủng.
/// - Hợp Đồng Vô Hạn (Endless): nhận xong tự sinh hợp đồng mới mãi mãi, scale mục tiêu & thưởng vô tận.
/// - Chỉ dùng ký tự ASCII trong chuỗi (không dùng ký tự mũi tên/dấu tích dễ vỡ ô vuông Tofu).
/// </summary>
public sealed class SurvivalQuestDef
{
    public string id;
    public SurvivalQuestEventType evt;
    public int param = -1;              // -1 = mọi loại
    public int minTarget = 1;
    public int maxTarget = 1;
    public string titleVi;              // {0} = số lượng mục tiêu
    public string titleEn;
    public int rewardExp;
    public bool hasRewardItem;
    public SurvivalItemType rewardItem;
    public int rewardAmount;

    // Metadata dành cho 500 Nhiệm Vụ Hệ Thống & Vô Hạn
    public SurvivalQuestDifficulty difficulty = SurvivalQuestDifficulty.Medium;
    public int trackIndex = -1;         // 0..24 cho SystemQuests
    public int tierIndex = -1;          // 0..19 trong track

    public string GetTitle(int target)
    {
        return string.Format(LocalizationManager.T(titleVi, titleEn), target);
    }

    public bool Matches(SurvivalQuestEventType type, int p)
    {
        return evt == type && (param < 0 || param == p);
    }

    public string GetRewardText()
    {
        string s = rewardExp > 0 ? $"+{rewardExp:N0} EXP" : "";
        if (hasRewardItem && rewardAmount > 0)
        {
            string item = $"+{rewardAmount} {SurvivalInventorySystem.GetItemNameVN(rewardItem)}";
            s = string.IsNullOrEmpty(s) ? item : s + "  " + item;
        }
        return s;
    }
}

/// <summary>
/// Một chuỗi thành tích (1 trong 25 nhánh tạo nên 500 Nhiệm Vụ Hệ Thống).
/// </summary>
public sealed class SurvivalSystemTrack
{
    public int trackIndex;
    public string code;
    public SurvivalQuestEventType evt;
    public int param;
    public string titleVi;
    public string titleEn;
    public int[] targets;       // 20 mốc
    public float expMult;       // hệ số thưởng EXP theo độ hiếm/khó của nhánh
    public SurvivalItemType itemMed;
    public SurvivalItemType itemHard;
    public SurvivalItemType itemExtreme;
    public SurvivalItemType itemDemon;
}

public static class SurvivalQuestDatabase
{
    public const int DAILY_COUNT = 3;
    public const int DAILY_BONUS_EXP = 30;
    public const SurvivalItemType DAILY_BONUS_ITEM = SurvivalItemType.StarCrystal;
    public const int DAILY_BONUS_AMOUNT = 1;

    public const int SYSTEM_TRACK_COUNT = 25;
    public const int SYSTEM_TIERS_PER_TRACK = 20;
    public const int SYSTEM_QUEST_TOTAL = SYSTEM_TRACK_COUNT * SYSTEM_TIERS_PER_TRACK; // 500 nhiệm vụ!

    public static string GetDifficultyLabel(SurvivalQuestDifficulty d)
    {
        switch (d)
        {
            case SurvivalQuestDifficulty.Medium:  return LocalizationManager.T("TRUNG BÌNH", "MEDIUM");
            case SurvivalQuestDifficulty.Hard:    return LocalizationManager.T("KHÓ", "HARD");
            case SurvivalQuestDifficulty.Extreme: return LocalizationManager.T("CỰC KHÓ", "EXTREME");
            default:                              return LocalizationManager.T("ÁC QUỶ", "DEMON");
        }
    }

    public static Color GetDifficultyColor(SurvivalQuestDifficulty d)
    {
        switch (d)
        {
            case SurvivalQuestDifficulty.Medium:  return new Color(0.14f, 0.54f, 0.40f, 1f);
            case SurvivalQuestDifficulty.Hard:    return new Color(0.82f, 0.44f, 0.08f, 1f);
            case SurvivalQuestDifficulty.Extreme: return new Color(0.76f, 0.14f, 0.14f, 1f);
            default:                              return new Color(0.46f, 0.10f, 0.60f, 1f);
        }
    }

    private static SurvivalQuestDef Q(string id, SurvivalQuestEventType evt, int param, int min, int max,
        string vi, string en, int exp, SurvivalItemType? item = null, int amount = 0,
        SurvivalQuestDifficulty diff = SurvivalQuestDifficulty.Medium, int trackIdx = -1, int tierIdx = -1)
    {
        return new SurvivalQuestDef
        {
            id = id, evt = evt, param = param, minTarget = min, maxTarget = max,
            titleVi = vi, titleEn = en, rewardExp = exp,
            hasRewardItem = item.HasValue && amount > 0,
            rewardItem = item ?? SurvivalItemType.Wood,
            rewardAmount = amount,
            difficulty = diff,
            trackIndex = trackIdx,
            tierIndex = tierIdx
        };
    }

    // ─── HÀNH TRÌNH (12 BƯỚC TUẦN TỰ) ─────────────────────────────────────
    public static readonly SurvivalQuestDef[] Journey = new SurvivalQuestDef[]
    {
        Q("j01_trees",   SurvivalQuestEventType.TreeFelled, -1, 3, 3,
            "Đốn ngã {0} cây", "Fell {0} trees", 15),
        Q("j02_rocks",   SurvivalQuestEventType.RockBroken, -1, 2, 2,
            "Đập vỡ {0} tảng đá", "Break {0} rocks", 15),
        Q("j03_table",   SurvivalQuestEventType.Crafted, (int)SurvivalItemType.CraftingTable, 1, 1,
            "Chế tạo Bàn Chế Tạo (Sổ Tay)", "Craft a Workbench (Field Guide)", 20),
        Q("j04_place",   SurvivalQuestEventType.Placed, (int)SurvivalItemType.CraftingTable, 1, 1,
            "Đặt Bàn Chế Tạo xuống đất", "Place the Workbench", 0, SurvivalItemType.Wood, 3),
        Q("j05_fire",    SurvivalQuestEventType.Crafted, (int)SurvivalItemType.Campfire, 1, 1,
            "Chế tạo Lửa Trại ở Bàn 3x3", "Craft a Campfire at the 3x3 table", 20),
        Q("j06_ignite",  SurvivalQuestEventType.CampfireIgnited, -1, 1, 1,
            "Đặt và nhóm Lửa Trại", "Place and ignite a Campfire", 25),
        Q("j07_fish",    SurvivalQuestEventType.FishCaught, -1, 1, 1,
            "Câu được {0} con cá", "Catch {0} fish", 25),
        Q("j08_cook",    SurvivalQuestEventType.Cooked, -1, 1, 1,
            "Nướng {0} món trên Lửa Trại", "Grill {0} dish on a Campfire", 25, SurvivalItemType.Wood, 2),
        Q("j09_eat",     SurvivalQuestEventType.AteCooked, -1, 1, 1,
            "Ăn {0} món chín", "Eat {0} cooked dish", 20),
        Q("j10_gobu",    SurvivalQuestEventType.KilledGobu, -1, 5, 5,
            "Hạ {0} Gobu", "Defeat {0} Gobu", 30, SurvivalItemType.CookedMeat, 2),
        Q("j11_goru",    SurvivalQuestEventType.KilledGoru, -1, 2, 2,
            "Hạ {0} Cua Đá Goru", "Defeat {0} Goru Rock Crabs", 40, SurvivalItemType.Iron, 4),
        Q("j12_boss",    SurvivalQuestEventType.BossKilled, -1, 1, 1,
            "Hạ Vệ Thần Đá Tinh Thể (Đông Bắc)", "Defeat the Azure Crystal Sentinel (NE)", 150, SurvivalItemType.StarCrystal, 2),
        Q("j13_house",   SurvivalQuestEventType.RoomEnclosed, -1, 1, 1,
            "Dựng căn nhà đầu tiên (phòng kín có mái)", "Build your first roofed shelter room", 60, SurvivalItemType.Wood, 8),
        Q("j14_sleep",   SurvivalQuestEventType.SleptInBed, -1, 1, 1,
            "Ngủ một đêm trên Giường", "Sleep one night in a Bed", 50, SurvivalItemType.Iron, 4),
    };

    // ─── BỂ NHIỆM VỤ HẰNG NGÀY (mỗi mẫu 1 loại sự kiện khác nhau) ─────────
    public static readonly SurvivalQuestDef[] DailyPool = new SurvivalQuestDef[]
    {
        Q("d_trees",     SurvivalQuestEventType.TreeFelled, -1, 5, 8,
            "Đốn ngã {0} cây", "Fell {0} trees", 20, SurvivalItemType.Iron, 2),
        Q("d_rocks",     SurvivalQuestEventType.RockBroken, -1, 4, 6,
            "Đập vỡ {0} tảng đá", "Break {0} rocks", 20, SurvivalItemType.Wood, 3),
        Q("d_fish",      SurvivalQuestEventType.FishCaught, -1, 2, 4,
            "Câu được {0} con cá", "Catch {0} fish", 25),
        Q("d_bigfish",   SurvivalQuestEventType.BigFishCaught, -1, 1, 1,
            "Câu {0} cá cỡ Lớn trở lên (L/XL)", "Catch {0} Large+ fish (L/XL)", 40),
        Q("d_cook",      SurvivalQuestEventType.Cooked, -1, 3, 3,
            "Nướng {0} món trên Lửa Trại", "Grill {0} dishes on a Campfire", 25),
        Q("d_eat",       SurvivalQuestEventType.AteCooked, -1, 2, 2,
            "Ăn {0} món chín", "Eat {0} cooked dishes", 15, SurvivalItemType.CookedMeat, 1),
        Q("d_gobu",      SurvivalQuestEventType.KilledGobu, -1, 6, 10,
            "Hạ {0} Gobu", "Defeat {0} Gobu", 25, SurvivalItemType.Meat, 2),
        Q("d_goru",      SurvivalQuestEventType.KilledGoru, -1, 2, 3,
            "Hạ {0} Cua Đá Goru", "Defeat {0} Goru Rock Crabs", 30, SurvivalItemType.Iron, 3),
        Q("d_nightfire", SurvivalQuestEventType.NightCampfireIgnited, -1, 1, 1,
            "Nhóm Lửa Trại vào Ban Đêm", "Ignite a Campfire at Night", 20),
        Q("d_place",     SurvivalQuestEventType.Placed, -1, 1, 1,
            "Đặt {0} công trình", "Place {0} structure", 15),
        Q("d_buildwall", SurvivalQuestEventType.BuildPiecePlaced, -1, 6, 10,
            "Đặt {0} mảnh xây dựng căn cứ", "Place {0} base building pieces", 25, SurvivalItemType.Wood, 4),
        Q("d_store",     SurvivalQuestEventType.ItemStored, -1, 15, 25,
            "Cất {0} vật phẩm vào Rương", "Store {0} items in a Chest", 20),
        Q("d_sleep",     SurvivalQuestEventType.SleptInBed, -1, 1, 1,
            "Ngủ qua đêm trên Giường trong nhà", "Sleep through the night in a Bed", 30, SurvivalItemType.CookedMeat, 1),
    };

    // ─── 500 NHIỆM VỤ HỆ THỐNG (25 CHUỖI x 20 BẬC = 500 NHIỆM VỤ) ─────────
    // 4 thang mốc chuẩn cho 20 bậc (0..4 Trung Bình, 5..9 Khó, 10..14 Cực Khó, 15..19 Ác Quỷ)
    private static readonly int[] TIERS_RARE = new int[]
    {
        1, 2, 3, 5, 8,
        12, 18, 25, 35, 50,
        65, 80, 100, 130, 165,
        200, 260, 350, 500, 750
    };
    private static readonly int[] TIERS_LARGE = new int[]
    {
        2, 4, 7, 10, 15,
        22, 32, 45, 60, 80,
        100, 130, 170, 220, 280,
        360, 480, 650, 900, 1200
    };
    private static readonly int[] TIERS_COMMON = new int[]
    {
        3, 6, 10, 15, 22,
        32, 45, 65, 90, 120,
        160, 210, 280, 360, 460,
        600, 800, 1050, 1400, 2000
    };
    private static readonly int[] TIERS_MASS = new int[]
    {
        10, 20, 35, 55, 80,
        120, 175, 250, 350, 500,
        700, 950, 1250, 1650, 2200,
        3000, 4000, 5500, 7500, 10000
    };
    private static readonly int[] TIERS_BOSS = new int[]
    {
        1, 2, 3, 5, 7,
        10, 14, 18, 24, 32,
        42, 55, 70, 90, 115,
        150, 200, 275, 380, 500
    };
    private static readonly int[] TIERS_CRAFT = new int[]
    {
        2, 4, 7, 12, 18,
        26, 36, 50, 70, 95,
        125, 165, 220, 290, 380,
        500, 680, 900, 1200, 1600
    };

    // Thưởng EXP gốc theo 20 bậc (nhân với expMult của từng nhánh; bậc 12 = mốc 100 Kỳ Nhông -> ~10,000 EXP!)
    private static readonly int[] BASE_TIER_EXP = new int[]
    {
        60, 110, 180, 280, 420,          // 0..4   Trung Bình
        650, 950, 1350, 1900, 2600,      // 5..9   Khó
        3600, 4800, 6250, 8200, 10800,   // 10..14 Cực Khó
        14500, 19500, 26000, 36000, 50000 // 15..19 Ác Quỷ
    };

    private static SurvivalSystemTrack[] systemTracks;
    private static SurvivalQuestDef[] systemQuests;
    private static Dictionary<string, SurvivalQuestDef> dailyLookup;

    public static SurvivalSystemTrack[] SystemTracks
    {
        get { EnsureSystemQuestsBuilt(); return systemTracks; }
    }

    public static SurvivalQuestDef[] SystemQuests
    {
        get { EnsureSystemQuestsBuilt(); return systemQuests; }
    }

    private static SurvivalSystemTrack Track(int idx, string code, SurvivalQuestEventType evt, int param,
        string vi, string en, int[] targets, float expMult,
        SurvivalItemType med, SurvivalItemType hard, SurvivalItemType ext, SurvivalItemType dem)
    {
        return new SurvivalSystemTrack
        {
            trackIndex = idx, code = code, evt = evt, param = param,
            titleVi = vi, titleEn = en, targets = targets, expMult = expMult,
            itemMed = med, itemHard = hard, itemExtreme = ext, itemDemon = dem
        };
    }

    private static void EnsureSystemQuestsBuilt()
    {
        if (systemQuests != null) return;

        systemTracks = new SurvivalSystemTrack[]
        {
            // 1-2: 2 loài Khổng Lồ Cực Hiếm (mốc 100 con = 10,000 EXP!)
            Track(0,  "axolotl",  SurvivalQuestEventType.FishSpeciesCaught, 7,
                "Câu được {0} Kỳ Nhông Hồng", "Catch {0} Pink Axolotls", TIERS_RARE, 1.60f,
                SurvivalItemType.CookedFish, SurvivalItemType.RareSeafood, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(1,  "starfish", SurvivalQuestEventType.FishSpeciesCaught, 14,
                "Câu được {0} Sao Biển", "Catch {0} Starfish", TIERS_RARE, 1.60f,
                SurvivalItemType.CookedFish, SurvivalItemType.RareSeafood, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),

            // 3-5: 3 loài Bóng Lớn (L)
            Track(2,  "octopus",  SurvivalQuestEventType.FishSpeciesCaught, 3,
                "Câu được {0} Bạch Tuộc", "Catch {0} Octopuses", TIERS_LARGE, 1.25f,
                SurvivalItemType.CookedOctopus, SurvivalItemType.CookedOctopus, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(3,  "goldcarp", SurvivalQuestEventType.FishSpeciesCaught, 9,
                "Câu được {0} Cá Chép Vàng", "Catch {0} Gold Carps", TIERS_LARGE, 1.25f,
                SurvivalItemType.CookedFish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(4,  "shadowf",  SurvivalQuestEventType.FishSpeciesCaught, 8,
                "Câu được {0} Cá Bóng Đêm", "Catch {0} Shadow Fish", TIERS_LARGE, 1.25f,
                SurvivalItemType.CookedFish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),

            // 6-12: 7 loài Cá & Sò Ốc phổ thông
            Track(5,  "salmon",   SurvivalQuestEventType.FishSpeciesCaught, 0,
                "Câu được {0} Cá Hồi", "Catch {0} Salmon", TIERS_COMMON, 0.95f,
                SurvivalItemType.Wood, SurvivalItemType.CookedFish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),
            Track(6,  "clownf",   SurvivalQuestEventType.FishSpeciesCaught, 1,
                "Câu được {0} Cá Hề", "Catch {0} Clownfish", TIERS_COMMON, 0.95f,
                SurvivalItemType.Wood, SurvivalItemType.CookedFish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),
            Track(7,  "flounder", SurvivalQuestEventType.FishSpeciesCaught, 2,
                "Câu được {0} Cá Bơn", "Catch {0} Flounders", TIERS_COMMON, 0.95f,
                SurvivalItemType.Wood, SurvivalItemType.CookedFish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),
            Track(8,  "sunfish",  SurvivalQuestEventType.FishSpeciesCaught, 4,
                "Câu được {0} Cá Thái Dương", "Catch {0} Sunfish", TIERS_COMMON, 0.95f,
                SurvivalItemType.Wood, SurvivalItemType.CookedFish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),
            Track(9,  "betta",    SurvivalQuestEventType.FishSpeciesCaught, 5,
                "Câu được {0} Cá Betta Xanh", "Catch {0} Blue Bettas", TIERS_COMMON, 0.95f,
                SurvivalItemType.Wood, SurvivalItemType.CookedFish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),
            Track(10, "snail",    SurvivalQuestEventType.FishSpeciesCaught, 6,
                "Câu được {0} Ốc Hồ", "Catch {0} Lake Snails", TIERS_COMMON, 0.95f,
                SurvivalItemType.Iron, SurvivalItemType.CookedShellfish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),
            Track(11, "clam",     SurvivalQuestEventType.FishSpeciesCaught, 12,
                "Câu được {0} Sò Hồ", "Catch {0} Lake Clams", TIERS_COMMON, 0.95f,
                SurvivalItemType.Iron, SurvivalItemType.CookedShellfish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),

            // 13-15: Tổng câu cá, Cá Lớn & Mỹ Vị Hồ
            Track(12, "allfish",  SurvivalQuestEventType.FishCaught, -1,
                "Câu tổng cộng {0} sinh vật nước", "Catch {0} aquatic creatures total", TIERS_MASS, 1.00f,
                SurvivalItemType.CookedFish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(13, "bigfish",  SurvivalQuestEventType.BigFishCaught, -1,
                "Câu {0} sinh vật cỡ Lớn trở lên (L/XL)", "Catch {0} Large+ creatures (L/XL)", TIERS_LARGE, 1.30f,
                SurvivalItemType.CookedMeal, SurvivalItemType.RareSeafood, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(14, "rarefish", SurvivalQuestEventType.RareFishCaught, -1,
                "Câu {0} sinh vật Khổng Lồ Hiếm (XL)", "Catch {0} Giant Rare creatures (XL)", TIERS_RARE, 1.75f,
                SurvivalItemType.RareSeafood, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),

            // 16-22: Khai thác, Chế tạo, Xây dựng & Ẩm thực
            Track(15, "trees",    SurvivalQuestEventType.TreeFelled, -1,
                "Đốn ngã {0} cây rừng", "Fell {0} forest trees", TIERS_MASS, 0.85f,
                SurvivalItemType.Wood, SurvivalItemType.Iron, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),
            Track(16, "rocks",    SurvivalQuestEventType.RockBroken, -1,
                "Đập vỡ {0} tảng đá", "Break {0} rocks", TIERS_MASS, 0.90f,
                SurvivalItemType.Iron, SurvivalItemType.Wood, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),
            Track(17, "cook",     SurvivalQuestEventType.Cooked, -1,
                "Nướng chín {0} món trên Lửa Trại", "Grill {0} dishes on a Campfire", TIERS_COMMON, 1.00f,
                SurvivalItemType.CookedMeat, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(18, "eat",      SurvivalQuestEventType.AteCooked, -1,
                "Thưởng thức {0} món chín", "Eat {0} cooked dishes", TIERS_COMMON, 0.90f,
                SurvivalItemType.CookedMeat, SurvivalItemType.CookedFish, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal),
            Track(19, "craft",    SurvivalQuestEventType.Crafted, -1,
                "Chế tạo {0} vật phẩm sinh tồn", "Craft {0} survival items", TIERS_CRAFT, 1.05f,
                SurvivalItemType.Wood, SurvivalItemType.Iron, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(20, "place",    SurvivalQuestEventType.Placed, -1,
                "Đặt {0} công trình ra thế giới", "Place {0} structures in the world", TIERS_CRAFT, 1.05f,
                SurvivalItemType.Wood, SurvivalItemType.Iron, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(21, "ignite",   SurvivalQuestEventType.CampfireIgnited, -1,
                "Nhóm lửa {0} lần trên Lửa Trại", "Ignite Campfires {0} times", TIERS_CRAFT, 1.05f,
                SurvivalItemType.Wood, SurvivalItemType.CookedMeat, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),

            // 23-25: Chiến đấu & Săn Boss Vệ Thần Đá
            Track(22, "gobu",     SurvivalQuestEventType.KilledGobu, -1,
                "Tiêu diệt {0} Gobu", "Defeat {0} Gobu", TIERS_MASS, 0.95f,
                SurvivalItemType.CookedMeat, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(23, "goru",     SurvivalQuestEventType.KilledGoru, -1,
                "Tiêu diệt {0} Cua Đá Goru", "Defeat {0} Goru Rock Crabs", TIERS_COMMON, 1.20f,
                SurvivalItemType.Iron, SurvivalItemType.CookedMeal, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
            Track(24, "boss",     SurvivalQuestEventType.BossKilled, -1,
                "Hạ gục {0} lần Vệ Thần Đá Tinh Thể", "Defeat the Azure Crystal Sentinel {0} times", TIERS_BOSS, 2.20f,
                SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal, SurvivalItemType.StarCrystal),
        };

        systemQuests = new SurvivalQuestDef[SYSTEM_QUEST_TOTAL];
        int qIdx = 0;
        for (int t = 0; t < systemTracks.Length; t++)
        {
            var tr = systemTracks[t];
            for (int tier = 0; tier < SYSTEM_TIERS_PER_TRACK; tier++)
            {
                SurvivalQuestDifficulty diff = (SurvivalQuestDifficulty)(tier / 5); // 0..4 Med, 5..9 Hard, 10..14 Ext, 15..19 Demon
                int target = tr.targets[tier];
                int rawExp = Mathf.RoundToInt(BASE_TIER_EXP[tier] * tr.expMult);
                // Làm tròn đẹp về bội số 10 hoặc 50
                int exp = rawExp >= 1000 ? ((rawExp + 25) / 50) * 50 : ((rawExp + 5) / 10) * 10;

                SurvivalItemType rewItem;
                int rewAmt;
                switch (diff)
                {
                    case SurvivalQuestDifficulty.Medium:
                        rewItem = tr.itemMed;
                        rewAmt = 2 + (tier % 5);
                        break;
                    case SurvivalQuestDifficulty.Hard:
                        rewItem = tr.itemHard;
                        rewAmt = rewItem == SurvivalItemType.StarCrystal ? 1 + (tier - 5) : 3 + (tier - 5) * 2;
                        break;
                    case SurvivalQuestDifficulty.Extreme:
                        rewItem = tr.itemExtreme;
                        rewAmt = rewItem == SurvivalItemType.StarCrystal ? 3 + (tier - 10) * 2 : 6 + (tier - 10) * 2;
                        break;
                    default: // Demon
                        rewItem = tr.itemDemon;
                        rewAmt = 12 + (tier - 15) * 8; // 12, 20, 28, 36, 44 Tinh Thể Xanh!
                        break;
                }

                systemQuests[qIdx++] = Q(
                    $"sys_{tr.code}_{tier + 1:00}",
                    tr.evt, tr.param, target, target,
                    tr.titleVi, tr.titleEn, exp, rewItem, rewAmt,
                    diff, t, tier);
            }
        }
    }

    // ─── HỢP ĐỒNG VÔ HẠN (ENDLESS CONTRACTS — KHÔNG BAO GIỜ HẾT!) ─────────
    /// <summary>
    /// Sinh Hợp Đồng Vô Hạn thứ contractNumber (1, 2, 3... -> vô cực) tất định theo seed.
    /// Độ khó tự luân phiên Trung Bình -> Khó -> Cực Khó -> Ác Quỷ và scale mục tiêu + EXP vô hạn.
    /// </summary>
    public static SurvivalQuestDef GenerateEndlessContract(int contractNumber)
    {
        EnsureSystemQuestsBuilt();
        int n = Mathf.Max(1, contractNumber);
        var rng = new System.Random(n * 104729 + 31337);

        // Chu kỳ độ khó: 1=Trung Bình, 2=Khó, 3=Cực Khó, 4=Ác Quỷ, rồi lặp lại với hệ số vòng (cycle) tăng mãi mãi!
        int cycle = (n - 1) / 4; // 0, 1, 2, 3... -> vô cực
        SurvivalQuestDifficulty diff = (SurvivalQuestDifficulty)((n - 1) % 4);

        // Chọn ngẫu nhiên 1 trong 25 nhánh (tránh trùng nhánh liên tiếp bằng seed)
        int trackIdx = rng.Next(0, systemTracks.Length);
        var tr = systemTracks[trackIdx];

        // Chọn mốc cơ sở theo độ khó + tăng tuyến tính theo cycle
        int baseTier = (int)diff * 5 + rng.Next(0, 3); // 0..2 Med, 5..7 Hard, 10..12 Ext, 15..17 Demon
        int baseTarget = tr.targets[Mathf.Clamp(baseTier, 0, SYSTEM_TIERS_PER_TRACK - 1)];
        float cycleScale = 1f + cycle * 0.25f;
        int target = Mathf.Max(1, Mathf.RoundToInt(baseTarget * 0.35f * cycleScale));

        // Thưởng EXP scale vô hạn theo độ khó & số hợp đồng
        float diffMult = diff == SurvivalQuestDifficulty.Medium ? 1.0f
                       : (diff == SurvivalQuestDifficulty.Hard ? 2.2f
                       : (diff == SurvivalQuestDifficulty.Extreme ? 4.8f : 10.0f));
        int exp = Mathf.RoundToInt(250f * diffMult * tr.expMult * (1f + cycle * 0.35f));
        exp = exp >= 1000 ? ((exp + 25) / 50) * 50 : ((exp + 5) / 10) * 10;

        SurvivalItemType rewItem = diff >= SurvivalQuestDifficulty.Extreme ? SurvivalItemType.StarCrystal : tr.itemHard;
        int rewAmt = diff == SurvivalQuestDifficulty.Demon ? (5 + cycle * 2)
                   : (diff == SurvivalQuestDifficulty.Extreme ? (2 + cycle)
                   : (diff == SurvivalQuestDifficulty.Hard ? (2 + cycle / 2) : 2));

        return Q(
            $"endless_{n}",
            tr.evt, tr.param, target, target,
            tr.titleVi, tr.titleEn, exp, rewItem, rewAmt,
            diff, trackIdx, -1);
    }

    public static SurvivalQuestDef FindDaily(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (dailyLookup == null)
        {
            dailyLookup = new Dictionary<string, SurvivalQuestDef>();
            for (int i = 0; i < DailyPool.Length; i++) dailyLookup[DailyPool[i].id] = DailyPool[i];
        }
        return dailyLookup.TryGetValue(id, out var d) ? d : null;
    }

    /// <summary>
    /// Bốc 3 nhiệm vụ hằng ngày tất định theo số ngày (tải lại save cùng ngày ra đúng bộ cũ, không reroll được).
    /// </summary>
    public static void RollDaily(int dayNumber, List<string> outIds, List<int> outTargets)
    {
        outIds.Clear();
        outTargets.Clear();
        var rng = new System.Random(dayNumber * 7919 + 17);

        int n = DailyPool.Length;
        int[] order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        for (int i = n - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
        }

        for (int k = 0; k < DAILY_COUNT && k < n; k++)
        {
            var def = DailyPool[order[k]];
            outIds.Add(def.id);
            outTargets.Add(rng.Next(def.minTarget, def.maxTarget + 1));
        }
    }
}
