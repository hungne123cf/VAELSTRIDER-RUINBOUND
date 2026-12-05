using System.Collections.Generic;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Cơ Sở Dữ Liệu Nhiệm Vụ Sinh Tồn (bảng tĩnh song ngữ, 0 AssetDatabase).
/// - Hành Trình (Journey): 12 bước tuần tự dẫn người mới qua toàn bộ vòng lặp sinh tồn.
/// - Bể Nhiệm Vụ Hằng Ngày (DailyPool): mỗi bình minh bốc 3 mẫu khác loại theo seed DayNumber (tất định).
/// - Phần thưởng CHỈ dùng tài nguyên đã hoàn thiện (Gỗ, Đá, Thịt, Thịt Nướng, Tinh Thể Xanh, EXP).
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
        string s = rewardExp > 0 ? $"+{rewardExp} EXP" : "";
        if (hasRewardItem && rewardAmount > 0)
        {
            string item = $"+{rewardAmount} {SurvivalInventorySystem.GetItemNameVN(rewardItem)}";
            s = string.IsNullOrEmpty(s) ? item : s + "  " + item;
        }
        return s;
    }
}

public static class SurvivalQuestDatabase
{
    public const int DAILY_COUNT = 3;
    public const int DAILY_BONUS_EXP = 30;
    public const SurvivalItemType DAILY_BONUS_ITEM = SurvivalItemType.StarCrystal;
    public const int DAILY_BONUS_AMOUNT = 1;

    private static SurvivalQuestDef Q(string id, SurvivalQuestEventType evt, int param, int min, int max,
        string vi, string en, int exp, SurvivalItemType? item = null, int amount = 0)
    {
        return new SurvivalQuestDef
        {
            id = id, evt = evt, param = param, minTarget = min, maxTarget = max,
            titleVi = vi, titleEn = en, rewardExp = exp,
            hasRewardItem = item.HasValue && amount > 0,
            rewardItem = item ?? SurvivalItemType.Wood,
            rewardAmount = amount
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
    };

    private static Dictionary<string, SurvivalQuestDef> dailyLookup;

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
