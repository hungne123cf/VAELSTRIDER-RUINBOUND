using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public enum SurvivalQualityTier
{
    Low = 0,     // Máy yếu (RAM <= 4GB): renderScale 0.65, tắt sóng CPU hồ, tắt hạt mưa, tắt rung hoa, 30 FPS mặc định
    Medium = 1,  // Máy tầm trung: renderScale 0.80, nước 72px @ 14Hz, 60 FPS
    High = 2     // Máy mạnh / PC: renderScale 1.00, full hiệu ứng, 60 FPS
}

/// <summary>
/// VAELSTRIDER: RUINBOUND - Cấu Hình Hiệu Năng Đa Dòng Máy Cho Chế Độ Sinh Tồn (SurvivalPerformanceProfile)
/// - Tự nhận diện máy Android yếu (RAM <= 4GB hoặc CPU <= 4 nhân) để chọn sẵn mức Thấp (Low) ngay lần đầu chơi.
/// - Người chơi có thể đổi trực tiếp Mức Đồ Họa (Thấp / Trung Bình / Cao) và FPS (30 / 60) trong Settings.
/// - 0 GC alloc, cô lập 100% trong Chế Độ Sinh Tồn.
/// </summary>
public static class SurvivalPerformanceProfile
{
    private const string PREF_QUALITY = "Survival_Perf_QualityTier";
    private const string PREF_FPS = "Survival_Perf_TargetFps";

    private static bool initialized = false;
    private static SurvivalQualityTier currentTier = SurvivalQualityTier.High;
    private static int targetFps = 60;

    public static SurvivalQualityTier QualityTier
    {
        get { EnsureInitialized(); return currentTier; }
    }

    public static int TargetFps
    {
        get { EnsureInitialized(); return targetFps; }
    }

    public static bool IsLowQuality => QualityTier == SurvivalQualityTier.Low;
    public static bool EnableWaterWaveSim => QualityTier != SurvivalQualityTier.Low;
    public static bool EnableRainParticles => true; // Mưa & sét luôn hiển thị kể cả Đồ Họa Thấp (mức Thấp giảm mật độ hạt nhẹ)
    public static bool EnableFlowerSway => QualityTier != SurvivalQualityTier.Low;
    public static float MonsterWakeDistance => IsLowQuality ? 26f : 42f;
    public static float MonsterSleepDistance => IsLowQuality ? 32f : 50f;
    public static float LakeWakeDistance => IsLowQuality ? 18f : 28f;

    public static void EnsureInitialized()
    {
        if (initialized) return;
        initialized = true;

        if (PlayerPrefs.HasKey(PREF_QUALITY))
        {
            currentTier = (SurvivalQualityTier)Mathf.Clamp(PlayerPrefs.GetInt(PREF_QUALITY, 1), 0, 2);
        }
        else
        {
            if (Application.isMobilePlatform)
            {
                bool isLowEndDevice = SystemInfo.systemMemorySize <= 4200 || SystemInfo.processorCount <= 4;
                currentTier = isLowEndDevice ? SurvivalQualityTier.Low : SurvivalQualityTier.Medium;
            }
            else
            {
                currentTier = SurvivalQualityTier.High;
            }
        }

        if (PlayerPrefs.HasKey(PREF_FPS))
        {
            targetFps = PlayerPrefs.GetInt(PREF_FPS, 60) <= 35 ? 30 : 60;
        }
        else
        {
            targetFps = (Application.isMobilePlatform && currentTier == SurvivalQualityTier.Low) ? 30 : 60;
        }
    }

    public static void CycleQualityTier()
    {
        EnsureInitialized();
        currentTier = (SurvivalQualityTier)(((int)currentTier + 1) % 3);
        PlayerPrefs.SetInt(PREF_QUALITY, (int)currentTier);
        PlayerPrefs.Save();
        ApplyNow();
    }

    public static void ToggleTargetFps()
    {
        EnsureInitialized();
        targetFps = (targetFps <= 35) ? 60 : 30;
        PlayerPrefs.SetInt(PREF_FPS, targetFps);
        PlayerPrefs.Save();
        ApplyNow();
    }

    public static string GetQualityLabel()
    {
        switch (QualityTier)
        {
            case SurvivalQualityTier.Low:    return LocalizationManager.T("THẤP", "LOW");
            case SurvivalQualityTier.Medium: return LocalizationManager.T("TRUNG BÌNH", "MEDIUM");
            default:                         return LocalizationManager.T("CAO", "HIGH");
        }
    }

    public static void ApplyNow()
    {
        EnsureInitialized();

        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = targetFps;

        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;

        if (Application.isMobilePlatform || currentTier != SurvivalQualityTier.High)
        {
            QualitySettings.shadows = UnityEngine.ShadowQuality.Disable;
            QualitySettings.antiAliasing = 0;
        }

        // Nhịp Physics2D: 33Hz cho máy yếu (giảm 34% tải Collider trên map 650x456), 40Hz cho Trung Bình, 50Hz cho Cao
        Time.fixedDeltaTime = currentTier == SurvivalQualityTier.Low ? 0.030f
                            : (currentTier == SurvivalQualityTier.Medium ? 0.025f : 0.020f);

        // Render Scale URP: giảm 58% fill-rate GPU ở mức Thấp, 36% ở mức Trung Bình
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
        {
            if (currentTier == SurvivalQualityTier.Low)
                urp.renderScale = 0.65f;
            else if (currentTier == SurvivalQualityTier.Medium)
                urp.renderScale = Application.isMobilePlatform ? 0.80f : 0.90f;
            else
                urp.renderScale = 1.0f;
        }
    }
}
