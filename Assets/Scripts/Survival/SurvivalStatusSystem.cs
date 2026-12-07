using UnityEngine;
using UnityEngine.UI;
using TMPro;

public enum SurvivalSeason
{
    Spring = 0, // Xuân: mưa & sấm sét nhiều
    Summer = 1, // Hạ: nóng bức, lội nước giải nhiệt
    Autumn = 2, // Thu: ôn hòa
    Winter = 3  // Đông: lạnh sâu, tuyết rơi, cần Lửa Trại
}

public enum SurvivalMoonPhase
{
    NewMoon = 0,
    Waxing = 1,
    FullMoon = 2,   // Ngày 4, 12, 20... đêm sáng hơn nhẹ
    Waning = 3,
    BloodMoon = 4   // Ngày 8, 16, 24... đêm đỏ thẫm, quái hung hãn hơn
}

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Chỉ Số Sinh Tồn Toàn Diện (SurvivalStatusSystem)
/// Quản lý đồng bộ 5 cơ chế chuẩn Don't Starve (60 FPS Android, chạy 4 Hz, 0 GC alloc):
/// 1. Nhiệt Độ Cơ Thể & Môi Trường (°C): Cóng lạnh (< 5°C) / Say nắng (> 42°C) -> sưởi Lửa Trại / giải nhiệt Hồ Nước.
/// 2. Độ Ướt (0–100%): Tăng khi đi mưa hoặc bơi hồ; hong khô cạnh Lửa Trại; ướt làm tụt thân nhiệt & tăng sát thương sét.
/// 3. Lý Trí (0–100%): Tụt trong đêm tối / hang ngầm / ướt / đói; hồi khi đứng gần Lửa Trại, ban ngày hoặc ăn món chín.
/// 4. Chu kỳ 4 Mùa (3 ngày/mùa): Xuân / Hạ / Thu / Đông (đổi nhiệt độ, tỉ lệ mưa, tuyết mùa Đông).
/// 5. Chu kỳ Mặt Trăng (8 ngày/vòng): Trăng Non / Trăng Tròn / Trăng Máu.
/// </summary>
public class SurvivalStatusSystem : MonoBehaviour
{
    public static SurvivalStatusSystem Instance { get; private set; }

    public const int DAYS_PER_SEASON = 3;

    public float BodyTemperature { get; private set; } = 36.5f;
    public float AmbientTemperature { get; private set; } = 22f;
    public float Wetness { get; private set; } = 0f;     // 0..100
    public float Sanity { get; private set; } = 100f;    // 0..100
    public void AddSanity(float amount) => Sanity = Mathf.Clamp(Sanity + amount, 0f, 100f);

    public bool IsFreezing => BodyTemperature < 5f;
    public bool IsOverheating => BodyTemperature > 42f;
    public bool IsLowSanity => Sanity < 20f;
    public bool IsWet => Wetness >= 40f;

    public SurvivalSeason CurrentSeason
    {
        get
        {
            int day = SurvivalDayNightCycle.Instance != null ? Mathf.Max(1, SurvivalDayNightCycle.Instance.DayNumber) : 1;
            int idx = ((day - 1) / DAYS_PER_SEASON) % 4;
            return (SurvivalSeason)idx;
        }
    }

    public SurvivalMoonPhase CurrentMoonPhase
    {
        get
        {
            int day = SurvivalDayNightCycle.Instance != null ? Mathf.Max(1, SurvivalDayNightCycle.Instance.DayNumber) : 1;
            int cycle = ((day - 1) % 8) + 1; // 1..8
            if (cycle == 4) return SurvivalMoonPhase.FullMoon;
            if (cycle == 8) return SurvivalMoonPhase.BloodMoon;
            if (cycle == 1) return SurvivalMoonPhase.NewMoon;
            return cycle < 4 ? SurvivalMoonPhase.Waxing : SurvivalMoonPhase.Waning;
        }
    }

    public float GetStatusSpeedMultiplier()
    {
        if (IsFreezing) return 0.85f;
        if (IsOverheating) return 0.90f;
        return 1f;
    }

    private Transform cachedPlayer;
    private float simTickTimer = 0f;
    private float hazardDamageTimer = 0f;

    // UI References (5 huy hiệu tròn lớn có Icon pixel-art kiểu Don't Starve ngay dưới thanh XP: Bao Tử / Nhiệt / Ướt / Trí / Mùa)
    private Canvas statusCanvas;
    private Image hungerFillImg, tempFillImg, wetFillImg, sanityFillImg;
    private Image hungerRingImg, tempRingImg, wetRingImg, sanityRingImg;
    private TextMeshProUGUI hungerText, tempText, wetText, sanityText;
    private RectTransform seasonNeedleRt;
    private TextMeshProUGUI seasonText;
    private Image lowSanityVignette;

    private static Sprite iconHungerSprite, iconThermoSprite, iconDropSprite, iconBrainSprite, circleMaskSprite;
    private static Sprite seasonWheelSprite, seasonNeedleSprite;

    private int lastShownHunger = -1;
    private int lastShownTemp = -999;
    private int lastShownWet = -1;
    private int lastShownSanity = -1;
    private string lastShownSeason = "";

    public static SurvivalStatusSystem EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalStatusSystem>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalStatusSystem");
        Instance = go.AddComponent<SurvivalStatusSystem>();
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

        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        BuildMiniStatusHUD();
        LocalizationManager.OnLanguageChanged += OnLanguageChanged;
    }

    void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= OnLanguageChanged;
        if (statusCanvas != null) Destroy(statusCanvas.gameObject);
        if (Instance == this) Instance = null;
    }

    private void OnLanguageChanged()
    {
        lastShownHunger = -1;
        lastShownTemp = -999;
        lastShownWet = -1;
        lastShownSanity = -1;
        lastShownSeason = "";
        RefreshMiniHUD();
    }

    public void RestoreState(float savedTemp, float savedWet, float savedSanity)
    {
        BodyTemperature = Mathf.Clamp(savedTemp, -5f, 52f);
        Wetness = Mathf.Clamp(savedWet, 0f, 100f);
        Sanity = Mathf.Clamp(savedSanity, 0f, 100f);
        lastShownTemp = -999;
        lastShownWet = -1;
        lastShownSanity = -1;
        RefreshMiniHUD();
    }

    public void ResetOnRespawn()
    {
        BodyTemperature = 36.5f;
        Wetness = 0f;
        Sanity = 100f;
        hazardDamageTimer = 0f;
        lastShownTemp = -999;
        lastShownWet = -1;
        lastShownSanity = -1;
        RefreshMiniHUD();
    }

    /// <summary>Gọi khi ăn món nướng chín: hồi Lý Trí và làm ấm nhẹ cơ thể.</summary>
    public void OnAteCookedFood()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        Sanity = Mathf.Min(100f, Sanity + 18f);
        if (BodyTemperature < 36.5f)
            BodyTemperature = Mathf.Min(37.5f, BodyTemperature + 4.5f);
        RefreshMiniHUD();
    }

    // ─── TÊN SONG NGỮ MÙA & MẶT TRĂNG ────────────────────────────────────────

    public string GetSeasonName()
    {
        switch (CurrentSeason)
        {
            case SurvivalSeason.Spring: return LocalizationManager.T("XUÂN", "SPRING");
            case SurvivalSeason.Summer: return LocalizationManager.T("HẠ", "SUMMER");
            case SurvivalSeason.Autumn: return LocalizationManager.T("THU", "AUTUMN");
            default:                    return LocalizationManager.T("ĐÔNG", "WINTER");
        }
    }

    public string GetMoonName()
    {
        switch (CurrentMoonPhase)
        {
            case SurvivalMoonPhase.FullMoon:  return LocalizationManager.T("TRĂNG TRÒN", "FULL MOON");
            case SurvivalMoonPhase.BloodMoon: return LocalizationManager.T("TRĂNG MÁU", "BLOOD MOON");
            case SurvivalMoonPhase.NewMoon:   return LocalizationManager.T("TRĂNG NON", "NEW MOON");
            default:                          return LocalizationManager.T("TRĂNG KHUYẾT", "CRESCENT");
        }
    }

    // ─── VÒNG LẶP MÔ PHỎNG 4 HZ (0% LAG ANDROID) ─────────────────────────────

    void Update()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;

        bool hideHud =
            (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) ||
            (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy) ||
            (MobileControlsLayoutEditor.Instance != null) ||
            (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) ||
            (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen) ||
            (SurvivalStorageChestUI.Instance != null && SurvivalStorageChestUI.Instance.IsOpen) ||
            (SurvivalNpcDialogueUI.Instance != null && SurvivalNpcDialogueUI.Instance.IsOpen) ||
            (SurvivalBedUI.Instance != null && SurvivalBedUI.Instance.IsOpen);

        if (statusCanvas != null && statusCanvas.enabled == hideHud)
            statusCanvas.enabled = !hideHud;

        if (Time.timeScale <= 0.001f || PlayerHealth.IsPlayerDead) return;

        simTickTimer -= Time.deltaTime;
        if (simTickTimer > 0f) return;
        const float tickDt = 0.25f;
        simTickTimer = tickDt;

        if (cachedPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayer = p.transform;
        }

        StepSimulation(tickDt);
        RefreshMiniHUD();
    }

    private void StepSimulation(float dt)
    {
        bool indoors = SurvivalIndoorDoorPortal.IsPlayerIndoors;
        bool inPlayerHouse = SurvivalIndoorDoorPortal.IsPlayerInHouseInterior;
        bool sheltered = SurvivalBuildingGrid.IsPlayerInShelter || inPlayerHouse;
        bool isNight = SurvivalDayNightCycle.IsNightTime;
        bool isRaining = SurvivalDayNightCycle.Instance != null && SurvivalDayNightCycle.Instance.IsRaining;
        float waterDepth = InteractivePixelWater2D.CurrentPlayerWaterDepth;
        bool inWater = !indoors && waterDepth > 0.12f;

        // 1. Kiểm tra Lửa Trại đang cháy gần Player (< 8m)
        float fireWarmthFactor = 0f;
        if (cachedPlayer != null && SurvivalCampfire.ActiveCampfires.Count > 0)
        {
            Vector2 pPos = cachedPlayer.position;
            for (int i = 0; i < SurvivalCampfire.ActiveCampfires.Count; i++)
            {
                var cf = SurvivalCampfire.ActiveCampfires[i];
                if (cf == null || !cf.IsLit) continue;
                float d = Vector2.Distance(pPos, cf.transform.position);
                if (d < 8.0f)
                {
                    float f = 1f - (d / 8.0f);
                    if (f > fireWarmthFactor) fireWarmthFactor = f;
                }
            }
            if (inPlayerHouse && SurvivalIndoorFireplace.IsPlayerNearLitFireplace(pPos))
            {
                fireWarmthFactor = Mathf.Max(fireWarmthFactor, 0.95f);
            }
        }

        // 2. Tính Độ Ướt (0..100%)
        float wetDelta = -3.2f; // tự khô chậm khi trời tạnh
        if (inWater) wetDelta = 18f;
        else if (isRaining && !indoors && !sheltered) wetDelta = (CurrentSeason == SurvivalSeason.Winter) ? 3.5f : 7.5f;
        if (fireWarmthFactor > 0.05f) wetDelta -= 18f * fireWarmthFactor; // đứng cạnh lửa hong khô cực nhanh!
        Wetness = Mathf.Clamp(Wetness + wetDelta * dt, 0f, 100f);

        // 3. Tính Nhiệt Độ Môi Trường (°C) theo Mùa + Ngày/Đêm + Mưa + Hang
        float baseAmbient;
        if (indoors)
        {
            baseAmbient = inPlayerHouse ? 21f : 16f;
        }
        else
        {
            switch (CurrentSeason)
            {
                case SurvivalSeason.Spring: baseAmbient = isNight ? 12f : 22f; break;
                case SurvivalSeason.Summer: baseAmbient = isNight ? 26f : 43f; break;
                case SurvivalSeason.Autumn: baseAmbient = isNight ? 13f : 23f; break;
                default:                    baseAmbient = isNight ? -8f : 2f;  break; // Winter
            }
            if (isRaining && !sheltered) baseAmbient -= 5f;
            if (sheltered) baseAmbient = Mathf.Lerp(baseAmbient, 18f, 0.6f);
        }
        AmbientTemperature = baseAmbient;

        // Nhiệt độ mục tiêu của cơ thể: cân bằng tự nhiên quanh 36.5°C khi môi trường dễ chịu, lệch mạnh khi quá nóng/lạnh/ướt
        float targetBodyTemp = 36.5f;
        if (baseAmbient < 12f)
            targetBodyTemp = Mathf.Lerp(36.5f, baseAmbient + 4f, Mathf.Clamp01((12f - baseAmbient) / 20f));
        else if (baseAmbient > 35f)
            targetBodyTemp = Mathf.Lerp(36.5f, baseAmbient + 4f, Mathf.Clamp01((baseAmbient - 35f) / 10f));

        // Ướt kéo thân nhiệt tụt thêm; Lội hồ giải nhiệt mùa Hạ (hoặc làm lạnh buốt mùa Đông)
        targetBodyTemp -= (Wetness / 100f) * 8.5f;
        if (inWater) targetBodyTemp -= 7.5f;

        // Lửa Trại sưởi ấm an toàn về ~39°C (không gây say nắng)
        if (fireWarmthFactor > 0.05f)
        {
            float fireTarget = Mathf.Max(targetBodyTemp, 38.5f);
            targetBodyTemp = Mathf.Lerp(targetBodyTemp, fireTarget, Mathf.Clamp01(fireWarmthFactor * 1.4f));
        }

        float tempRate = (fireWarmthFactor > 0.1f || inWater) ? 1.8f : 0.42f;
        BodyTemperature = Mathf.MoveTowards(BodyTemperature, targetBodyTemp, tempRate * dt);

        // 4. Tính Lý Trí (0..100%)
        float sanityDelta = 0f;
        if (fireWarmthFactor > 0.1f)
        {
            sanityDelta += 2.2f * fireWarmthFactor;
        }
        else if (inPlayerHouse)
        {
            sanityDelta += 1.2f; // Trong phòng nội thất nhà lớn ấm cúng hồi Lý Trí nhanh
        }
        else if (sheltered && !indoors)
        {
            sanityDelta += 0.9f; // Trong phòng kín có mái hồi Lý Trí đều
        }
        else if (isNight && !indoors)
        {
            if (CurrentMoonPhase == SurvivalMoonPhase.FullMoon) sanityDelta += 0.25f;
            else if (CurrentMoonPhase == SurvivalMoonPhase.BloodMoon) sanityDelta -= 1.35f;
            else sanityDelta -= 0.85f;
        }
        else if (indoors)
        {
            sanityDelta -= 0.55f;
        }
        else
        {
            sanityDelta += 0.45f; // Ban ngày nắng ấm hồi nhẹ Lý Trí
        }

        if (Wetness > 55f) sanityDelta -= 0.40f;
        if (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.currentHunger < 20f)
            sanityDelta -= 0.45f;

        Sanity = Mathf.Clamp(Sanity + sanityDelta * dt, 0f, 100f);

        // 5. Hậu quả khi chạm ngưỡng nguy hiểm (Cóng lạnh / Say nắng / Cạn Lý Trí)
        if (IsFreezing || IsOverheating || Sanity <= 0.5f)
        {
            hazardDamageTimer += dt;
            if (hazardDamageTimer >= 3.5f)
            {
                hazardDamageTimer = 0f;
                var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
                if (ph != null && !ph.IsDead)
                {
                    if (IsFreezing)
                    {
                        ph.TakeTrueDamageIgnoreAll(Mathf.Max(4, Mathf.RoundToInt(ph.MaxHealth * 0.03f)));
                        ShowStatusPopup(LocalizationManager.T("CÓNG LẠNH! HÃY ĐỐT LỬA!", "FREEZING! LIGHT A FIRE!"), new Color(0.45f, 0.88f, 1f));
                    }
                    else if (IsOverheating)
                    {
                        ph.TakeTrueDamageIgnoreAll(Mathf.Max(4, Mathf.RoundToInt(ph.MaxHealth * 0.03f)));
                        ShowStatusPopup(LocalizationManager.T("SAY NẮNG! LỘI NƯỚC NGAY!", "OVERHEATING! COOL OFF IN WATER!"), new Color(1f, 0.48f, 0.25f));
                    }
                    else if (Sanity <= 0.5f)
                    {
                        ph.TakeTrueDamageIgnoreAll(Mathf.Max(3, Mathf.RoundToInt(ph.MaxHealth * 0.025f)));
                        ShowStatusPopup(LocalizationManager.T("HOẢNG LOẠN! ĂN ĐỒ CHÍN / ĐỨNG GẦN LỬA!", "INSANITY! EAT COOKED FOOD / STAY BY FIRE!"), new Color(0.82f, 0.48f, 1f));
                    }
                }
            }
        }
        else
        {
            hazardDamageTimer = 0f;
        }
    }

    private void ShowStatusPopup(string msg, Color col)
    {
        if (cachedPlayer != null)
            DamagePopup.CreateText(cachedPlayer.position + new Vector3(0f, 2.0f, 0f), msg, col);
    }

    // ─── HUD 3 HUY HIỆU TRÒN LỚN CÓ ICON PIXEL-ART KIỂU DON'T STARVE ──────────

    private static void EnsureStatusIcons()
    {
        if (circleMaskSprite == null) circleMaskSprite = ProceduralSpriteUtility.GetSoftCircleSprite();
        if (iconHungerSprite == null) iconHungerSprite = BuildPixelIcon(new string[]
        {
            "......XXXX......",
            ".....XMMMMX.....",
            "....XMMLLMMX....",
            "....XMMMMMMX....",
            ".....XXMMMMX....",
            "......XMMMMMX...",
            "....XXXMMMMMMX..",
            "...XMMLLMMMMMX..",
            "..XMMLLMMMMMMX..",
            "..XMMMMMMMMMMX..",
            "..XMMMMMMMMMX...",
            "...XMMMMMMMX....",
            "....XMMMMMX.....",
            ".....XMMXX......",
            "......XX........",
            "................"
        });
        if (iconThermoSprite == null) iconThermoSprite = BuildPixelIcon(new string[]
        {
            "......XXXX......",
            ".....XWWWWX.....",
            ".....XWRRWX.....",
            ".....XWRRWX.....",
            ".....XWRRWX.....",
            ".....XWRRWX.....",
            ".....XWRRWX.....",
            ".....XWRRWX.....",
            "....XWWRRWWX....",
            "...XWRRRRRRWX...",
            "...XWRRHHHRWX...",
            "...XWRRRRRRWX...",
            "...XWRRRRRRWX...",
            "....XWRRRRWX....",
            ".....XXXXXX.....",
            "................"
        });
        if (iconDropSprite == null) iconDropSprite = BuildPixelIcon(new string[]
        {
            ".......XX.......",
            "......XBBX......",
            "......XBBX......",
            ".....XBBBBX.....",
            "....XBHHBBBX....",
            "....XBHBBBBX....",
            "...XBHBBBBBBX...",
            "...XBBBBBBBBX...",
            "..XBBBBBBBBBBX..",
            "..XBBBBBBBBBBX..",
            "..XBBBBBBBBBBX..",
            "...XBBBBBBBBX...",
            "...XBBBBBBBBX...",
            "....XBBBBBBX....",
            ".....XXXXXX.....",
            "................"
        });
        if (iconBrainSprite == null) iconBrainSprite = BuildPixelIcon(new string[]
        {
            "....XXXXXXXX....",
            "..XXPPPPPPPPXX..",
            ".XPPPLPPPPPLPPX.",
            ".XPPPPXPPXPPPPX.",
            "XPPPLPPXXPPLPPPX",
            "XPPPPPPXXPPPPPPX",
            "XPPXXPPXXPPXXPPX",
            "XPPPPPPXXPPPPPPX",
            "XPPLPPPXXPPPLPPX",
            ".XPPPXPPPPXPPPX.",
            ".XPPPPPPPPPPPPX.",
            "..XXPPXPPXPPXX..",
            "....XXPXXPXX....",
            "......XXXX......",
            "................",
            "................"
        });
    }

    private static Sprite BuildPixelIcon(string[] rows)
    {
        int h = rows.Length;
        int w = rows[0].Length;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        Color32[] px = new Color32[w * h];

        for (int y = 0; y < h; y++)
        {
            string line = rows[h - 1 - y];
            for (int x = 0; x < w; x++)
            {
                char ch = x < line.Length ? line[x] : '.';
                Color32 c;
                switch (ch)
                {
                    case 'X': c = new Color32(26, 18, 14, 255); break;     // viền tối
                    case 'W': c = new Color32(236, 232, 220, 255); break;  // thủy tinh nhiệt kế
                    case 'R': c = new Color32(235, 76, 62, 255); break;    // thủy ngân đỏ
                    case 'H': c = new Color32(255, 245, 235, 255); break;  // điểm sáng bóng
                    case 'B': c = new Color32(68, 178, 248, 255); break;   // giọt nước xanh
                    case 'P': c = new Color32(238, 168, 174, 255); break;  // bộ não hồng ấm
                    case 'L': c = new Color32(252, 206, 210, 255); break;  // điểm sáng não/bao tử
                    case 'M': c = new Color32(218, 128, 86, 255); break;   // bao tử cam nâu ấm
                    default:  c = new Color32(0, 0, 0, 0); break;
                }
                px[y * w + x] = c;
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 16f);
    }

    private void BuildMiniStatusHUD()
    {
        EnsureStatusIcons();

        GameObject canvasObj = new GameObject("SurvivalStatus_Canvas");
        statusCanvas = canvasObj.AddComponent<Canvas>();
        statusCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        statusCanvas.sortingOrder = 24; // Nằm dưới SurvivalAtmosphere_Canvas (26) để dịu tối đồng đều ban đêm

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        // Viền mờ tím ảo giác khi Lý Trí < 20% (mặc định ẩn)
        GameObject vigObj = new GameObject("LowSanityOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        vigObj.transform.SetParent(canvasObj.transform, false);
        var vRt = vigObj.GetComponent<RectTransform>();
        vRt.anchorMin = Vector2.zero; vRt.anchorMax = Vector2.one;
        vRt.offsetMin = Vector2.zero; vRt.offsetMax = Vector2.zero;
        lowSanityVignette = vigObj.GetComponent<Image>();
        lowSanityVignette.color = new Color(0.28f, 0.06f, 0.40f, 0f);
        lowSanityVignette.raycastTarget = false;
        lowSanityVignette.enabled = false;

        // 5 huy hiệu tròn lớn kiểu Don't Starve xếp 1 hàng ngay dưới thanh XP: Bao Tử / Nhiệt Kế / Giọt Nước / Bộ Não / Đồng Hồ 4 Mùa!
        const float startX = 114f;
        const float startY = -128f;
        const float stepX = 84f;

        CreateStatusBadge(canvasObj.transform, "HungerBadge", startX, startY, iconHungerSprite,
            new Color(0.92f, 0.58f, 0.14f, 0.85f), out hungerFillImg, out hungerRingImg, out hungerText);
        CreateStatusBadge(canvasObj.transform, "TempBadge", startX + stepX, startY, iconThermoSprite,
            new Color(0.86f, 0.48f, 0.16f, 0.85f), out tempFillImg, out tempRingImg, out tempText);
        CreateStatusBadge(canvasObj.transform, "WetBadge", startX + stepX * 2f, startY, iconDropSprite,
            new Color(0.18f, 0.58f, 0.90f, 0.85f), out wetFillImg, out wetRingImg, out wetText);
        CreateStatusBadge(canvasObj.transform, "SanityBadge", startX + stepX * 3f, startY, iconBrainSprite,
            new Color(0.86f, 0.62f, 0.16f, 0.85f), out sanityFillImg, out sanityRingImg, out sanityText);
        CreateSeasonBadge(canvasObj.transform, startX + stepX * 4f, startY);

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(canvasObj);
        RefreshMiniHUD();
    }

    private void CreateStatusBadge(Transform parent, string name, float x, float y, Sprite iconSp, Color fillColor,
        out Image fillImg, out Image ringImg, out TextMeshProUGUI valTxt)
    {
        const float badgeSize = 64f;

        GameObject holder = new GameObject(name, typeof(RectTransform));
        holder.transform.SetParent(parent, false);
        var hRt = holder.GetComponent<RectTransform>();
        hRt.anchorMin = new Vector2(0f, 1f); hRt.anchorMax = new Vector2(0f, 1f); hRt.pivot = new Vector2(0f, 1f);
        hRt.anchoredPosition = new Vector2(x, y);
        hRt.sizeDelta = new Vector2(82f, 102f);

        // 1. Nền tròn tối của huy hiệu
        GameObject circleBg = new GameObject("CircleBg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        circleBg.transform.SetParent(holder.transform, false);
        var cbRt = circleBg.GetComponent<RectTransform>();
        cbRt.anchorMin = new Vector2(0.5f, 1f); cbRt.anchorMax = new Vector2(0.5f, 1f); cbRt.pivot = new Vector2(0.5f, 1f);
        cbRt.anchoredPosition = Vector2.zero;
        cbRt.sizeDelta = new Vector2(badgeSize, badgeSize);
        var cbImg = circleBg.GetComponent<Image>();
        cbImg.sprite = circleMaskSprite;
        cbImg.color = new Color(0.08f, 0.07f, 0.06f, 0.92f);
        cbImg.raycastTarget = false;

        // 2. Mực màu dâng từ đáy lên theo % (Filled Vertical)
        GameObject fillObj = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        fillObj.transform.SetParent(circleBg.transform, false);
        var fRt = fillObj.GetComponent<RectTransform>();
        fRt.anchorMin = new Vector2(0.10f, 0.10f); fRt.anchorMax = new Vector2(0.90f, 0.90f);
        fRt.offsetMin = Vector2.zero; fRt.offsetMax = Vector2.zero;
        fillImg = fillObj.GetComponent<Image>();
        fillImg.sprite = circleMaskSprite;
        fillImg.type = Image.Type.Filled;
        fillImg.fillMethod = Image.FillMethod.Vertical;
        fillImg.fillOrigin = (int)Image.OriginVertical.Bottom;
        fillImg.fillAmount = 1f;
        fillImg.color = fillColor;
        fillImg.raycastTarget = false;

        // 3. Icon pixel-art sắc nét ở chính giữa
        GameObject icObj = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        icObj.transform.SetParent(circleBg.transform, false);
        var iRt = icObj.GetComponent<RectTransform>();
        iRt.anchorMin = new Vector2(0.18f, 0.18f); iRt.anchorMax = new Vector2(0.82f, 0.82f);
        iRt.offsetMin = Vector2.zero; iRt.offsetMax = Vector2.zero;
        var icImg = icObj.GetComponent<Image>();
        icImg.sprite = iconSp;
        icImg.preserveAspect = true;
        icImg.raycastTarget = false;

        // 4. Viền vòng tròn đồng-vàng trơn đồng bộ 100% với Avatar & nút Sinh Tồn
        GameObject ringObj = new GameObject("Ring", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        ringObj.transform.SetParent(circleBg.transform, false);
        var rRt = ringObj.GetComponent<RectTransform>();
        rRt.anchorMin = Vector2.zero; rRt.anchorMax = Vector2.one;
        rRt.offsetMin = Vector2.zero; rRt.offsetMax = Vector2.zero;
        ringImg = ringObj.GetComponent<Image>();
        ringImg.sprite = SoulslikeHUDStyler.GetActionButtonRingSprite();
        ringImg.color = Color.white;
        ringImg.raycastTarget = false;

        // 5. Hộp số TO RÕ ngay bên dưới vòng tròn (cỡ 24 dễ đọc trên điện thoại!)
        GameObject numBox = SurvivalQuestUI.Panel(holder.transform, "NumBox",
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 0f), new Vector2(80f, 34f), new Color(0.10f, 0.08f, 0.06f, 0.92f));
        SurvivalQuestUI.AddOutline(numBox, new Color(0.68f, 0.54f, 0.30f, 0.92f), 1.8f);

        valTxt = SurvivalQuestUI.Text(numBox.transform, "Val", "", 24, Color.white, Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
        SurvivalQuestUI.Stretch(valTxt.rectTransform, new Vector2(2f, 0f), new Vector2(-2f, 0f));
        valTxt.fontStyle = FontStyles.Bold;
        valTxt.enableAutoSizing = true;
        valTxt.fontSizeMin = 17f;
        valTxt.fontSizeMax = 24f;
    }

    private void CreateSeasonBadge(Transform parent, float x, float y)
    {
        EnsureSeasonWheelSprites();
        const float badgeSize = 64f;

        GameObject holder = new GameObject("SeasonBadge", typeof(RectTransform));
        holder.transform.SetParent(parent, false);
        var hRt = holder.GetComponent<RectTransform>();
        hRt.anchorMin = new Vector2(0f, 1f); hRt.anchorMax = new Vector2(0f, 1f); hRt.pivot = new Vector2(0f, 1f);
        hRt.anchoredPosition = new Vector2(x, y);
        hRt.sizeDelta = new Vector2(82f, 102f);

        // Mặt đồng hồ tròn 4 mùa (Xuân / Hạ / Thu / Đông)
        GameObject wheel = new GameObject("SeasonWheel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        wheel.transform.SetParent(holder.transform, false);
        var wRt = wheel.GetComponent<RectTransform>();
        wRt.anchorMin = new Vector2(0.5f, 1f); wRt.anchorMax = new Vector2(0.5f, 1f); wRt.pivot = new Vector2(0.5f, 1f);
        wRt.anchoredPosition = Vector2.zero;
        wRt.sizeDelta = new Vector2(badgeSize, badgeSize);
        var wImg = wheel.GetComponent<Image>();
        wImg.sprite = seasonWheelSprite;
        wImg.preserveAspect = true;
        wImg.raycastTarget = false;

        // Kim xoay chỉ mùa
        GameObject needle = new GameObject("SeasonNeedle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        needle.transform.SetParent(wheel.transform, false);
        seasonNeedleRt = needle.GetComponent<RectTransform>();
        seasonNeedleRt.anchorMin = new Vector2(0.5f, 0.5f); seasonNeedleRt.anchorMax = new Vector2(0.5f, 0.5f);
        seasonNeedleRt.pivot = new Vector2(0.5f, 0.15f);
        seasonNeedleRt.anchoredPosition = Vector2.zero;
        seasonNeedleRt.sizeDelta = new Vector2(8f, 28f);
        var nImg = needle.GetComponent<Image>();
        nImg.sprite = seasonNeedleSprite;
        nImg.color = new Color(0.10f, 0.08f, 0.06f, 0.95f);
        nImg.raycastTarget = false;

        // Viền đồng-vàng đồng bộ 100% với 4 huy hiệu bên cạnh
        GameObject ring = new GameObject("Ring", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        ring.transform.SetParent(wheel.transform, false);
        var rRt = ring.GetComponent<RectTransform>();
        rRt.anchorMin = Vector2.zero; rRt.anchorMax = Vector2.one; rRt.offsetMin = Vector2.zero; rRt.offsetMax = Vector2.zero;
        var rImg = ring.GetComponent<Image>();
        rImg.sprite = SoulslikeHUDStyler.GetActionButtonRingSprite();
        rImg.raycastTarget = false;

        // Hộp tên mùa to rõ ngay bên dưới vòng tròn
        GameObject numBox = SurvivalQuestUI.Panel(holder.transform, "NumBox",
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 0f), new Vector2(80f, 34f), new Color(0.10f, 0.08f, 0.06f, 0.92f));
        SurvivalQuestUI.AddOutline(numBox, new Color(0.68f, 0.54f, 0.30f, 0.92f), 1.8f);

        seasonText = SurvivalQuestUI.Text(numBox.transform, "Val", "", 22, Color.white, Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
        SurvivalQuestUI.Stretch(seasonText.rectTransform, new Vector2(2f, 0f), new Vector2(-2f, 0f));
        seasonText.fontStyle = FontStyles.Bold;
        seasonText.enableAutoSizing = true;
        seasonText.fontSizeMin = 14f;
        seasonText.fontSizeMax = 22f;
    }

    private static void EnsureSeasonWheelSprites()
    {
        if (seasonWheelSprite == null)
        {
            const int sz = 64;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            Color32[] px = new Color32[sz * sz];
            float half = (sz - 1) * 0.5f;

            Color32 cSpring = new Color32(106, 178, 86, 255);
            Color32 cSummer = new Color32(204, 78, 52, 255);
            Color32 cAutumn = new Color32(226, 178, 92, 255);
            Color32 cWinter = new Color32(114, 176, 222, 255);
            Color32 cDivider = new Color32(46, 32, 20, 255);

            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r > 0.92f) { px[y * sz + x] = new Color32(0, 0, 0, 0); continue; }

                    float deg = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
                    if (deg < 0f) deg += 360f;

                    Color32 col = deg < 90f ? cSpring
                                : (deg < 180f ? cSummer
                                : (deg < 270f ? cAutumn : cWinter));

                    float mod30 = deg % 30f;
                    if (r > 0.22f && (mod30 < 2.2f || mod30 > 27.8f))
                    {
                        col.r = (byte)(col.r * 0.72f);
                        col.g = (byte)(col.g * 0.72f);
                        col.b = (byte)(col.b * 0.72f);
                    }
                    float mod90 = deg % 90f;
                    if (mod90 < 2.5f || mod90 > 87.5f) col = cDivider;

                    px[y * sz + x] = col;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            seasonWheelSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), sz);
        }

        if (seasonNeedleSprite == null)
        {
            Texture2D nt = new Texture2D(6, 24, TextureFormat.RGBA32, false);
            nt.filterMode = FilterMode.Point;
            Color32[] npx = new Color32[6 * 24];
            for (int y = 0; y < 24; y++)
            {
                int halfW = y < 18 ? 2 : (y < 21 ? 1 : 0);
                for (int x = 0; x < 6; x++)
                {
                    bool inside = Mathf.Abs(x - 2.5f) <= halfW + 0.5f;
                    npx[y * 6 + x] = inside ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
                }
            }
            nt.SetPixels32(npx);
            nt.Apply(false, false);
            seasonNeedleSprite = Sprite.Create(nt, new Rect(0, 0, 6, 24), new Vector2(0.5f, 0.15f), 24f);
        }
    }

    private void RefreshMiniHUD()
    {
        float curHunger = SurvivalInventorySystem.Instance != null ? SurvivalInventorySystem.Instance.currentHunger : 100f;
        int hInt = Mathf.RoundToInt(curHunger);
        int tInt = Mathf.RoundToInt(BodyTemperature);
        int wInt = Mathf.RoundToInt(Wetness);
        int sInt = Mathf.RoundToInt(Sanity);

        if (hInt != lastShownHunger && hungerText != null)
        {
            lastShownHunger = hInt;
            hungerText.text = $"{hInt}%";
            bool starving = curHunger < 20f;
            if (hungerFillImg != null)
            {
                hungerFillImg.fillAmount = Mathf.Clamp01(curHunger / 100f);
                hungerFillImg.color = starving ? new Color(0.92f, 0.22f, 0.18f, 0.92f) : new Color(0.92f, 0.58f, 0.14f, 0.85f);
            }
            if (hungerRingImg != null)
                hungerRingImg.color = starving ? new Color(1f, 0.42f, 0.32f, 1f) : Color.white;
            hungerText.color = starving ? new Color(1f, 0.45f, 0.35f) : Color.white;
        }

        if (tInt != lastShownTemp && tempText != null)
        {
            lastShownTemp = tInt;
            tempText.text = $"{tInt}C";
            if (tempFillImg != null)
            {
                tempFillImg.fillAmount = Mathf.Clamp01((BodyTemperature + 5f) / 50f);
                tempFillImg.color = IsFreezing ? new Color(0.22f, 0.72f, 0.98f, 0.88f)
                                  : (IsOverheating ? new Color(0.95f, 0.25f, 0.16f, 0.92f)
                                                   : new Color(0.82f, 0.52f, 0.18f, 0.78f));
            }
            if (tempRingImg != null)
                tempRingImg.color = IsFreezing ? new Color(0.55f, 0.92f, 1f, 1f)
                                  : (IsOverheating ? new Color(1f, 0.45f, 0.35f, 1f) : Color.white);
            tempText.color = IsFreezing ? new Color(0.55f, 0.92f, 1f)
                           : (IsOverheating ? new Color(1f, 0.50f, 0.32f) : Color.white);
        }

        if (wInt != lastShownWet && wetText != null)
        {
            lastShownWet = wInt;
            wetText.text = $"{wInt}%";
            if (wetFillImg != null)
            {
                wetFillImg.fillAmount = Mathf.Clamp01(Wetness / 100f);
                wetFillImg.color = wInt >= 50 ? new Color(0.16f, 0.62f, 0.98f, 0.92f) : new Color(0.22f, 0.52f, 0.82f, 0.78f);
            }
            if (wetRingImg != null)
                wetRingImg.color = wInt >= 50 ? new Color(0.55f, 0.90f, 1f, 1f) : Color.white;
            wetText.color = wInt >= 50 ? new Color(0.55f, 0.90f, 1f) : Color.white;
        }

        if (sInt != lastShownSanity && sanityText != null)
        {
            lastShownSanity = sInt;
            sanityText.text = $"{sInt}%";
            if (sanityFillImg != null)
            {
                sanityFillImg.fillAmount = Mathf.Clamp01(Sanity / 100f);
                sanityFillImg.color = IsLowSanity ? new Color(0.68f, 0.22f, 0.88f, 0.92f) : new Color(0.86f, 0.62f, 0.16f, 0.82f);
            }
            if (sanityRingImg != null)
                sanityRingImg.color = IsLowSanity ? new Color(0.90f, 0.55f, 1f, 1f) : Color.white;
            sanityText.color = IsLowSanity ? new Color(0.92f, 0.58f, 1f) : Color.white;
        }

        if (lowSanityVignette != null)
        {
            bool showVig = Sanity < 20f;
            if (lowSanityVignette.enabled != showVig) lowSanityVignette.enabled = showVig;
            if (showVig)
            {
                float a = Mathf.Lerp(0.05f, 0.26f, 1f - (Sanity / 20f));
                lowSanityVignette.color = new Color(0.28f, 0.06f, 0.40f, a);
            }
        }

        // Cập nhật huy hiệu Đồng Hồ 4 Mùa riêng biệt (tên mùa + kim xoay)
        if (seasonText != null)
        {
            string sName = GetSeasonName();
            if (sName != lastShownSeason)
            {
                lastShownSeason = sName;
                seasonText.text = sName;
                seasonText.color = CurrentSeason == SurvivalSeason.Spring ? new Color(0.55f, 0.94f, 0.58f)
                                 : (CurrentSeason == SurvivalSeason.Summer ? new Color(1f, 0.62f, 0.36f)
                                 : (CurrentSeason == SurvivalSeason.Autumn ? new Color(0.98f, 0.82f, 0.38f)
                                                                           : new Color(0.56f, 0.88f, 1f)));
            }
        }
        if (seasonNeedleRt != null && SurvivalDayNightCycle.Instance != null)
        {
            int cycleDays = DAYS_PER_SEASON * 4;
            float dayProgress = ((SurvivalDayNightCycle.Instance.DayNumber - 1) % cycleDays) + SurvivalDayNightCycle.Instance.TimeOfDay;
            seasonNeedleRt.localEulerAngles = new Vector3(0f, 0f, -(dayProgress / cycleDays) * 360f);
        }
    }
}
