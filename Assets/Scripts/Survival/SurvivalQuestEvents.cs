using System;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Kênh Sự Kiện Nhiệm Vụ Sinh Tồn (Survival Quest Event Bus)
/// - Mọi cơ chế gameplay Sinh Tồn chỉ cần gọi 1 dòng SurvivalQuestEvents.Raise(...) tại ĐÚNG NGUỒN phát sinh
///   (cây đổ, đá vỡ, cá cắn câu, chế tạo, nướng chín...). KHÔNG đếm lúc nhặt đồ để tránh lách luật vứt/nhặt lại.
/// - 0 cấp phát bộ nhớ, 0 Update(); tự bỏ qua ngoài Chế Độ Sinh Tồn (cô lập 100% với Story).
/// - QUY TẮC: Mọi cơ chế Sinh Tồn mới sau này BẮT BUỘC raise sự kiện ở đây để có thể dùng làm nhiệm vụ.
/// </summary>
public enum SurvivalQuestEventType
{
    TreeFelled = 0,
    RockBroken = 1,
    FishCaught = 2,
    BigFishCaught = 3,          // Cá cỡ Lớn (L) hoặc Khổng Lồ (XL)
    Crafted = 4,                // param = (int)SurvivalItemType của vật phẩm chế ra
    Placed = 5,                 // param = (int)SurvivalItemType của công trình đặt xuống
    CampfireIgnited = 6,
    NightCampfireIgnited = 7,
    Cooked = 8,                 // Món chín bật ra khỏi Lửa Trại
    AteCooked = 9,              // Ăn 1 món chín
    KilledGobu = 10,
    KilledGoru = 11,
    BossKilled = 12,
    FishSpeciesCaught = 13,     // param = speciesIdx (0..14 trên fish_anim_sheet.png)
    RareFishCaught = 14,        // Bóng Khổng Lồ XL (Kỳ Nhông Hồng / Sao Biển)
    AnyEnemyKilled = 15,        // Mọi quái Sinh Tồn bị hạ (Gobu + Goru + Boss)
    DaySurvived = 16,           // Qua mỗi Bình Minh ngày mới
    SurvivalLevelReached = 17,  // Lên cấp Sinh Tồn
    BuildPiecePlaced = 18,      // param = (int)SurvivalBuildPieceType
    RoomEnclosed = 19,          // Hoàn thành 1 phòng kín có lợp Mái Gỗ
    SleptInBed = 20,            // Ngủ qua đêm trên Giường
    ItemStored = 21,            // Cất vật phẩm vào Rương
    RaidSurvived = 22           // Sống sót qua đêm đột kích Trăng Máu
}

public static class SurvivalQuestEvents
{
    /// <summary>(loại sự kiện, số lượng, tham số phụ)</summary>
    public static event Action<SurvivalQuestEventType, int, int> OnEvent;

    public static void Raise(SurvivalQuestEventType type, int amount = 1, int param = -1)
    {
        if (amount <= 0) return;
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        OnEvent?.Invoke(type, amount, param);
    }
}
