using UnityEngine;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ thống Độ Khó Chinh Phạt (Game Difficulty System)
/// Thiết kế chuẩn Roguelike / Soulslike:
/// - Bình Thường (Normal): Cõi Nguyên Bản, chỉ số chuẩn, 100% Linh Hồn
/// - Khó (Hard): Thử Thách Tàn Tích (+35% Quái, +65% HP, +40% DMG, Quái có Khiên Hộ Thể, Boss thêm Giáp, +60% Linh Hồn)
/// - Cực Khó (Nightmare / Cực Hạn): Địa Ngục Ác Mộng (+75% Quái, +180% HP, +120% DMG, Quái Bất Tử 3s khi hấp hối, Quái phát nổ Huyết Thiêu, Boss HP x3 & Phase Cuồng Nộ, Thưởng Gấp 3 Linh Hồn)
/// </summary>
public enum GameDifficulty
{
    Normal = 0,     // Bình Thường
    Hard = 1,       // Khó
    Nightmare = 2   // Cực Khó
}

public static class GameDifficultyManager
{
    private const string PREF_DIFFICULTY = "Vaelstrider_GameDifficulty";
    private static GameDifficulty _currentDifficulty = GameDifficulty.Normal;
    private static bool _initialized = false;

    public static GameDifficulty CurrentDifficulty
    {
        get
        {
            EnsureLoaded();
            return _currentDifficulty;
        }
        set
        {
            _currentDifficulty = value;
            _initialized = true;
            try
            {
                PlayerPrefs.SetInt(PREF_DIFFICULTY, (int)value);
                PlayerPrefs.Save();
            }
            catch { }
            Debug.Log($"<color=#F59E0B>[DIFFICULTY]</color> Thiết lập cấp độ: {_currentDifficulty} ({GetDifficultyNameVN(_currentDifficulty)})");
        }
    }

    private static void EnsureLoaded()
    {
        if (_initialized) return;
        int saved = PlayerPrefs.GetInt(PREF_DIFFICULTY, 0);
        _currentDifficulty = (GameDifficulty)Mathf.Clamp(saved, 0, 2);
        _initialized = true;
    }

    // ─── CÁC HỆ SỐ KHUẾCH ĐẠI CHỈ SỐ (MULTIPLIERS) ─────────────────────────

    /// <summary>
    /// Hệ số máu của quái thường
    /// </summary>
    public static float EnemyHealthMultiplier => CurrentDifficulty switch
    {
        GameDifficulty.Hard => 1.65f,
        GameDifficulty.Nightmare => 2.80f,
        _ => 1.0f
    };

    /// <summary>
    /// Hệ số sát thương của quái thường và đòn đánh
    /// </summary>
    public static float EnemyDamageMultiplier => CurrentDifficulty switch
    {
        GameDifficulty.Hard => 1.40f,
        GameDifficulty.Nightmare => 2.20f,
        _ => 1.0f
    };

    /// <summary>
    /// Hệ số tốc độ di chuyển và tốc đánh của quái
    /// </summary>
    public static float EnemySpeedMultiplier => CurrentDifficulty switch
    {
        GameDifficulty.Hard => 1.15f,
        GameDifficulty.Nightmare => 1.30f,
        _ => 1.0f
    };

    /// <summary>
    /// Hệ số số lượng quái sinh ra trong mỗi đợt (Spawn Count)
    /// </summary>
    public static float SpawnCountMultiplier => CurrentDifficulty switch
    {
        GameDifficulty.Hard => 1.35f,       // +35% quái
        GameDifficulty.Nightmare => 1.75f,  // +75% quái
        _ => 1.0f
    };

    /// <summary>
    /// Hệ số máu của Trùm / Boss
    /// </summary>
    public static float BossHealthMultiplier => CurrentDifficulty switch
    {
        GameDifficulty.Hard => 1.85f,       // Gần gấp đôi
        GameDifficulty.Nightmare => 3.00f,  // Gấp 3 lần
        _ => 1.0f
    };

    /// <summary>
    /// Hệ số giáp vật lý và kháng phép của quái và boss
    /// </summary>
    public static float ArmorMultiplier => CurrentDifficulty switch
    {
        GameDifficulty.Hard => 1.50f,
        GameDifficulty.Nightmare => 2.20f,
        _ => 1.0f
    };

    /// <summary>
    /// Hệ số Linh Hồn (Aethel Shards) nhận được khi tiêu diệt quái và hoàn thành phòng
    /// </summary>
    public static float ShardsMultiplier => CurrentDifficulty switch
    {
        GameDifficulty.Hard => 1.60f,       // +60% Linh Hồn
        GameDifficulty.Nightmare => 3.00f,  // GẤP 3 LẦN Linh Hồn
        _ => 1.0f
    };

    // ─── CÁC CƠ CHẾ ĐỘC QUYỀN THEO ĐỘ KHÓ (EXCLUSIVE AFFLICTIONS) ─────────────

    /// <summary>
    /// Quái hấp hối kích hoạt Khiên Bất Tử 3 giây (Cực Khó)
    /// </summary>
    public static bool HasImmortalityEffect => CurrentDifficulty == GameDifficulty.Nightmare;

    /// <summary>
    /// Xác quái phát nổ Huyết Thiêu sau khi chết (Cực Khó)
    /// </summary>
    public static bool HasCorpseExplosion => CurrentDifficulty == GameDifficulty.Nightmare;

    /// <summary>
    /// Quái Tinh Anh có Khiên Giảm Sát Thương (Khó & Cực Khó)
    /// </summary>
    public static bool HasEliteArmor => CurrentDifficulty >= GameDifficulty.Hard;

    /// <summary>
    /// Quái và Boss sở hữu Giáp Ảo (Virtual Shield) bảo vệ (Khó & Cực Khó)
    /// </summary>
    public static bool HasVirtualShield => CurrentDifficulty >= GameDifficulty.Hard;

    /// <summary>
    /// Boss có Phase Cuồng Nộ Tối Thượng (Cực Khó)
    /// </summary>
    public static bool HasBossEnrage => CurrentDifficulty == GameDifficulty.Nightmare;

    // ─── THÔNG TIN HIỂN THỊ (LOCALIZATION & THEMING) ────────────────────────

    public static string GetDifficultyNameVN(GameDifficulty diff) => diff switch
    {
        GameDifficulty.Hard => "THỬ THÁCH (KHÓ)",
        GameDifficulty.Nightmare => "ÁC MỘNG (CỰC KHÓ)",
        _ => "BÌNH THƯỜNG"
    };

    public static string GetDifficultyNameEN(GameDifficulty diff) => diff switch
    {
        GameDifficulty.Hard => "RUIN TRIAL (HARD)",
        GameDifficulty.Nightmare => "HELLBOUND (NIGHTMARE)",
        _ => "RECKONING (NORMAL)"
    };

    public static string GetDifficultyBadgeVN(GameDifficulty diff) => diff switch
    {
        GameDifficulty.Hard => "NGUY HIỂM",
        GameDifficulty.Nightmare => "DIỆT VONG",
        _ => "AN TOÀN"
    };

    public static string GetDifficultyBadgeEN(GameDifficulty diff) => diff switch
    {
        GameDifficulty.Hard => "CHALLENGING",
        GameDifficulty.Nightmare => "EXTREME",
        _ => "STANDARD"
    };

    public static Color GetDifficultyColor(GameDifficulty diff) => diff switch
    {
        GameDifficulty.Hard => new Color(1f, 0.50f, 0.15f, 1f),      // Cam lửa rực
        GameDifficulty.Nightmare => new Color(0.95f, 0.18f, 0.35f, 1f), // Đỏ thẫm ác mộng
        _ => new Color(0.35f, 0.85f, 1f, 1f)                       // Xanh lam thiên thanh
    };
}
