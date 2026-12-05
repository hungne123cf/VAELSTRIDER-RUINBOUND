using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Chu Kỳ Ngày & Đêm Sinh Tồn (Day & Night Cycle + Paper UI Dial)
/// - Hiển thị đồng hồ Mặt Trời / Mặt Trăng từ bộ Paper UI System (Dawn -> Day -> Noon -> Night).
/// - Đổi màu ánh sáng môi trường mượt mà (không gây lag trên Android) + quầng sáng ấm quanh Player vào ban đêm.
/// - Ban đêm: quái rớt thêm Tinh Thể Sao quý hiếm!
/// </summary>
public class SurvivalDayNightCycle : MonoBehaviour
{
    public static SurvivalDayNightCycle Instance { get; private set; }
    public static bool IsNightTime => Instance != null && Instance.isNight;
    public static event System.Action<int> OnNewDay;

    [Header("Thời Lượng Chu Kỳ Ngày & Đêm")]
    [Tooltip("Tổng số giây cho 1 ngày trọn vẹn (7200s = 2 tiếng / ngày)")]
    [SerializeField] private float fullDayDurationSeconds = 7200f;

    [Range(0f, 1f)]
    [SerializeField] private float timeOfDay = 0.28f; // Bắt đầu vào buổi sáng trong trẻo

    public int DayNumber { get; private set; } = 1;
    public float TimeOfDay => timeOfDay;
    public bool IsRaining => !SurvivalIndoorDoorPortal.IsPlayerIndoors && rainIntensity > 0.25f;
    public float RainIntensity => SurvivalIndoorDoorPortal.IsPlayerIndoors ? 0f : rainIntensity;
    private bool isNight = false;

    // Hệ thống thời tiết Mưa động (60 FPS Android)
    private bool targetRainState = false;
    private float rainIntensity = 0f;
    private float weatherSwitchTimer = 140f; // Trận mưa đầu tiên có thể xuất hiện sau ~2.3 phút
    private float lakeRainRippleTimer = 0f;
    private ParticleSystem rainParticles;
    private GameObject rainEmitterObj;
    private Camera cachedMainCam;

    public void RestoreTime(int savedDay, float savedTimeOfDay)
    {
        DayNumber = Mathf.Max(1, savedDay);
        timeOfDay = Mathf.Clamp01(savedTimeOfDay);
        UpdateAtmosphereAndClock();
    }

    private Sprite spDawn, spDay, spNoon, spNight;
    private Canvas clockCanvas;
    private Canvas atmosphereCanvas;
    private Image clockDialImg;
    private TextMeshProUGUI dayPhaseText;
    private Image screenAtmosphereOverlay;

    private Transform cachedPlayer;
    private SpriteRenderer cachedPlayerSr;
    private SpriteRenderer playerNightLantern;

    // Cache tránh rebuild UI Canvas & cấp phát string mỗi frame (60 FPS Android!)
    private float atmosphereTickTimer = 0f;
    private int lastDisplayedDay = -1;
    private string lastDisplayedPhase = "";
    private Color lastOverlayColor = new Color(-1f, -1f, -1f, -1f);

    // Theo dõi trạng thái chiến đấu Sinh Tồn để chuyển mượt Light Ambient 1 <-> Action 1 -> Victory!
    private float combatBgmCheckTimer = 0f;
    private float calmHoldTimer = 0f;
    private bool currentlyInCombatBgm = false;
    private bool killedMonsterInCurrentFight = false;

    void OnEnable()
    {
        SurvivalCreatureAI.OnCreatureDied += HandleSurvivalMonsterKilled;
    }

    void OnDisable()
    {
        SurvivalCreatureAI.OnCreatureDied -= HandleSurvivalMonsterKilled;
    }

    private void HandleSurvivalMonsterKilled(SurvivalCreatureAI dead)
    {
        killedMonsterInCurrentFight = true;
    }

    public static SurvivalDayNightCycle EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalDayNightCycle>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalDayNightCycle");
        Instance = go.AddComponent<SurvivalDayNightCycle>();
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

        spDawn  = LoadClockSprite("Survival/Clock/clock_dawn");
        spDay   = LoadClockSprite("Survival/Clock/clock_day");
        spNoon  = LoadClockSprite("Survival/Clock/clock_noon");
        spNight = LoadClockSprite("Survival/Clock/clock_night");

        BuildClockAndAtmosphereUI();
        LocalizationManager.OnLanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged()
    {
        lastDisplayedPhase = "";
        lastDisplayedDay = -1;
        UpdateAtmosphereAndClock();
    }

    void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= OnLanguageChanged;
        if (Instance == this) Instance = null;
        if (clockCanvas != null) Destroy(clockCanvas.gameObject);
        if (atmosphereCanvas != null) Destroy(atmosphereCanvas.gameObject);
        if (playerNightLantern != null) Destroy(playerNightLantern.gameObject);
        if (rainEmitterObj != null) Destroy(rainEmitterObj);
    }

    private Sprite LoadClockSprite(string resPath)
    {
        Sprite sp = Resources.Load<Sprite>(resPath);
        if (sp == null)
        {
            Texture2D tex = Resources.Load<Texture2D>(resPath);
            if (tex != null)
            {
                tex.filterMode = FilterMode.Point;
                sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 16f);
            }
        }
        return sp;
    }

    private void BuildClockAndAtmosphereUI()
    {
        GameObject canvasObj = new GameObject("SurvivalDayNight_Canvas");
        clockCanvas = canvasObj.AddComponent<Canvas>();
        clockCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        clockCanvas.sortingOrder = 20; // Nằm dưới toàn bộ Settings / FullscreenMap / Popup!

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        // 1. Lớp phủ ánh sáng Ngày/Đêm tách riêng Canvas:
        //    - Khi chơi bình thường: sortingOrder = 26 -> dịu tối đồng đều cả map lẫn toàn bộ nút HUD (HP, Độ No, Bag, Cần Câu, Attack/Dash/Skill)!
        //    - Khi mở Bag / Sổ Tay / Crafting / Settings / Map: tự hạ xuống -50 để bảng chữ luôn sáng rõ!
        GameObject atmCanvasObj = new GameObject("SurvivalAtmosphere_Canvas");
        atmosphereCanvas = atmCanvasObj.AddComponent<Canvas>();
        atmosphereCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        atmosphereCanvas.sortingOrder = 26;

        GameObject overlayObj = new GameObject("AtmosphereTint");
        overlayObj.transform.SetParent(atmCanvasObj.transform, false);
        var oRt = overlayObj.AddComponent<RectTransform>();
        oRt.anchorMin = Vector2.zero;
        oRt.anchorMax = Vector2.one;
        oRt.offsetMin = Vector2.zero;
        oRt.offsetMax = Vector2.zero;
        screenAtmosphereOverlay = overlayObj.AddComponent<Image>();
        screenAtmosphereOverlay.color = new Color(0f, 0f, 0f, 0f);
        screenAtmosphereOverlay.raycastTarget = false;
        screenAtmosphereOverlay.enabled = false;

        // 2. Đồng hồ Ngày/Đêm phong cách Paper UI (góc trên chính giữa, lệch phải nhẹ tránh MatchTimer)
        GameObject widget = new GameObject("DayNightClockWidget");
        widget.transform.SetParent(canvasObj.transform, false);
        var wRt = widget.AddComponent<RectTransform>();
        wRt.anchorMin = new Vector2(0.5f, 1f);
        wRt.anchorMax = new Vector2(0.5f, 1f);
        wRt.pivot = new Vector2(0.5f, 1f);
        wRt.anchoredPosition = new Vector2(0f, -14f);
        wRt.sizeDelta = new Vector2(230f, 92f);

        var bg = widget.AddComponent<Image>();
        bg.color = new Color(0.16f, 0.13f, 0.10f, 0.85f);
        bg.raycastTarget = false;
        var ol = widget.AddComponent<Outline>();
        ol.effectColor = new Color(0.76f, 0.62f, 0.36f, 0.9f);
        ol.effectDistance = new Vector2(2f, -2f);

        // Mặt đồng hồ tròn (sprite Paper UI)
        GameObject dialObj = new GameObject("ClockDial");
        dialObj.transform.SetParent(widget.transform, false);
        var dRt = dialObj.AddComponent<RectTransform>();
        dRt.anchorMin = new Vector2(0f, 0.5f);
        dRt.anchorMax = new Vector2(0f, 0.5f);
        dRt.pivot = new Vector2(0f, 0.5f);
        dRt.anchoredPosition = new Vector2(10f, 0f);
        dRt.sizeDelta = new Vector2(74f, 74f);
        clockDialImg = dialObj.AddComponent<Image>();
        clockDialImg.sprite = spDay;
        clockDialImg.preserveAspect = true;
        clockDialImg.raycastTarget = false;

        // Chữ NGÀY 1 / BAN NGÀY
        GameObject txtObj = new GameObject("DayPhaseText");
        txtObj.transform.SetParent(widget.transform, false);
        var tRt = txtObj.AddComponent<RectTransform>();
        tRt.anchorMin = new Vector2(0f, 0f);
        tRt.anchorMax = new Vector2(1f, 1f);
        tRt.offsetMin = new Vector2(92f, 6f);
        tRt.offsetMax = new Vector2(-10f, -6f);
        dayPhaseText = txtObj.AddComponent<TextMeshProUGUI>();
        dayPhaseText.fontSize = 19;
        dayPhaseText.fontStyle = FontStyles.Bold;
        dayPhaseText.color = new Color(0.98f, 0.93f, 0.78f);
        dayPhaseText.alignment = TextAlignmentOptions.MidlineLeft;
        dayPhaseText.raycastTarget = false;

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(canvasObj);
    }

    void Update()
    {
        bool modalBlocking =
            (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) ||
            (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy) ||
            (MobileControlsLayoutEditor.Instance != null);
        if (clockCanvas != null && clockCanvas.enabled == modalBlocking)
        {
            clockCanvas.enabled = !modalBlocking;
        }
        if (atmosphereCanvas != null)
        {
            bool anyPopupOpen = modalBlocking ||
                (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) ||
                (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen);
            int desiredOrder = anyPopupOpen ? -50 : 26;
            if (atmosphereCanvas.sortingOrder != desiredOrder)
                atmosphereCanvas.sortingOrder = desiredOrder;
        }

        if (Time.timeScale <= 0.001f) return;

        timeOfDay += Time.deltaTime / Mathf.Max(30f, fullDayDurationSeconds);
        if (timeOfDay >= 1f)
        {
            timeOfDay -= 1f;
            DayNumber++;
            OnNewDay?.Invoke(DayNumber);
            if (SurvivalInventorySystem.Instance != null)
            {
                SurvivalInventorySystem.Instance.ShowToast(LocalizationManager.T(
                    $"BÌNH MINH NGÀY {DayNumber} ĐÃ ĐẾN!",
                    $"DAWN OF DAY {DayNumber} HAS ARRIVED!"));
            }
        }

        // Cập nhật chu kỳ thời tiết Mưa động (mượt & siêu nhẹ 60 FPS)
        UpdateRainWeather(Time.deltaTime);

        // Chỉ cập nhật màu khí quyển 4 lần/giây thay vì 60 lần/giây để tránh rebuild Canvas liên tục
        atmosphereTickTimer -= Time.deltaTime;
        if (atmosphereTickTimer <= 0f)
        {
            atmosphereTickTimer = 0.25f;
            UpdateAtmosphereAndClock();
        }
        UpdateSurvivalCombatMusic();
    }

    private void UpdateSurvivalCombatMusic()
    {
        combatBgmCheckTimer -= Time.deltaTime;
        if (combatBgmCheckTimer > 0f) return;
        combatBgmCheckTimer = 0.25f;

        bool anyMonsterFighting = SurvivalBossGolem.IsBossEngaged;
        var creatures = SurvivalCreatureAI.ActiveCreatures;
        for (int i = 0; i < creatures.Count; i++)
        {
            var c = creatures[i];
            if (c != null && c.gameObject.activeInHierarchy && c.IsInCombatWithPlayer)
            {
                anyMonsterFighting = true;
                break;
            }
        }

        if (anyMonsterFighting)
        {
            calmHoldTimer = 1.8f;
            if (!currentlyInCombatBgm)
            {
                currentlyInCombatBgm = true;
                killedMonsterInCurrentFight = false;
                SoundManager.Instance?.SetSurvivalCombatMusic(true);
            }
        }
        else if (currentlyInCombatBgm)
        {
            calmHoldTimer -= 0.25f;
            if (calmHoldTimer <= 0f)
            {
                currentlyInCombatBgm = false;
                if (killedMonsterInCurrentFight)
                {
                    killedMonsterInCurrentFight = false;
                    SoundManager.Instance?.PlaySurvivalVictoryMusic();
                }
                else
                {
                    SoundManager.Instance?.SetSurvivalCombatMusic(false);
                }
            }
        }
    }

    void LateUpdate()
    {
        UpdatePlayerNightLantern();
        UpdateRainEmitterFollowCamera();
    }

    private void UpdateRainWeather(float dt)
    {
        weatherSwitchTimer -= dt;
        if (weatherSwitchTimer <= 0f)
        {
            targetRainState = !targetRainState;
            // Mưa kéo dài 90–180s, trời quang kéo dài 160–320s
            weatherSwitchTimer = targetRainState ? Random.Range(90f, 180f) : Random.Range(160f, 320f);
        }

        float target = targetRainState ? 1f : 0f;
        rainIntensity = Mathf.MoveTowards(rainIntensity, target, dt * 0.20f);

        // QUY TẮC BẮT BUỘC: Trong hang tuyệt đối KHÔNG có mưa, KHÔNG có gợn sóng hồ, KHÔNG có sấm sét!
        bool indoors = SurvivalIndoorDoorPortal.IsPlayerIndoors;
        if (indoors)
        {
            if (rainParticles != null && (rainParticles.isPlaying || rainParticles.particleCount > 0))
            {
                rainParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            SurvivalRainLightningSystem.Instance?.TickStorm(dt, false);
            return;
        }

        if (rainIntensity > 0.02f)
        {
            EnsureRainParticleSystem();
            if (rainParticles != null)
            {
                var emission = rainParticles.emission;
                float maxRate = Application.isMobilePlatform ? 40f : 75f;
                emission.rateOverTime = Mathf.Lerp(0f, maxRate, rainIntensity);
                if (!rainParticles.isPlaying) rainParticles.Play();
            }

            // Tạo gợn sóng hạt mưa rơi lăn tăn trên mặt hồ gần Player!
            if (rainIntensity > 0.25f && cachedPlayer != null)
            {
                lakeRainRippleTimer -= dt;
                if (lakeRainRippleTimer <= 0f)
                {
                    lakeRainRippleTimer = 0.16f;
                    Vector2 dropPos = (Vector2)cachedPlayer.position + Random.insideUnitCircle * 11f;
                    InteractivePixelWater2D.CreateWorldSplash(dropPos, 0.55f, 1);
                }
            }
        }
        else if (rainParticles != null && rainParticles.isPlaying)
        {
            rainParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        // Kích hoạt sấm sét khi trời đang mưa ngoài trời
        SurvivalRainLightningSystem.EnsureInstance().TickStorm(dt, IsRaining);
    }

    private void EnsureRainParticleSystem()
    {
        if (rainParticles != null) return;

        rainEmitterObj = new GameObject("SurvivalRainEmitter");
        rainParticles = rainEmitterObj.AddComponent<ParticleSystem>();

        var main = rainParticles.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Application.isMobilePlatform ? 55 : 110;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.85f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(18f, 24f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.09f);
        main.startColor = new Color(0.76f, 0.88f, 1f, 0.62f);
        main.gravityModifier = 0f;

        // Mưa rơi xiên nhẹ từ phải-trên xuống trái-dưới (cả x, y, z cùng chế độ TwoConstants để Unity không báo lỗi!)
        var vel = rainParticles.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-4.5f, -3.5f);
        vel.y = new ParticleSystem.MinMaxCurve(-20f, -16f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var shape = rainParticles.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(28f, 2f, 1f);

        var emission = rainParticles.emission;
        emission.rateOverTime = 0f;

        var pr = rainEmitterObj.GetComponent<ParticleSystemRenderer>();
        pr.renderMode = ParticleSystemRenderMode.Stretch;
        pr.velocityScale = 0.045f;
        pr.lengthScale = 1.6f;
        pr.sortingOrder = 16450; // Phủ trên tán lá cây & dưới UI
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null)
        {
            Material m = new Material(sh);
            m.mainTexture = Texture2D.whiteTexture;
            pr.sharedMaterial = m;
        }
    }

    private void UpdateRainEmitterFollowCamera()
    {
        if (rainEmitterObj == null || rainIntensity <= 0.01f) return;
        if (cachedMainCam == null) cachedMainCam = Camera.main ?? FindAnyObjectByType<Camera>();
        if (cachedMainCam == null) return;

        Vector3 cp = cachedMainCam.transform.position;
        float topOffset = cachedMainCam.orthographic ? cachedMainCam.orthographicSize + 1.5f : 9f;
        rainEmitterObj.transform.position = new Vector3(cp.x + 2.5f, cp.y + topOffset, 0f);
    }

    private void UpdateAtmosphereAndClock()
    {
        // Phân chia 4 pha:
        // 0.00 - 0.18: Bình Minh (Dawn)
        // 0.18 - 0.58: Ban Ngày (Day)
        // 0.58 - 0.74: Hoàng Hôn (Dusk)
        // 0.74 - 1.00: Ban Đêm (Night - tối sâu hơn rõ rệt!)
        // Ban đêm tối sâu đồng đều cả map lẫn toàn bộ nút HUD (alpha = 0.92)
        Color nightDeep = new Color(0.005f, 0.01f, 0.03f, 0.92f);
        Color tint;
        Sprite dial;
        string phaseLabel;
        bool nowNight = false;

        if (timeOfDay < 0.18f)
        {
            float t = timeOfDay / 0.18f;
            tint = Color.Lerp(nightDeep, new Color(1f, 0.72f, 0.35f, 0.10f), t);
            dial = spDawn ?? spDay;
            phaseLabel = LocalizationManager.T("BÌNH MINH", "DAWN");
        }
        else if (timeOfDay < 0.58f)
        {
            tint = new Color(0f, 0f, 0f, 0f);
            dial = spDay;
            phaseLabel = LocalizationManager.T("BAN NGÀY", "DAY");
        }
        else if (timeOfDay < 0.74f)
        {
            float t = (timeOfDay - 0.58f) / 0.16f;
            tint = Color.Lerp(new Color(0.95f, 0.48f, 0.18f, 0.14f), nightDeep, t);
            dial = spNoon ?? spDawn;
            phaseLabel = LocalizationManager.T("HOÀNG HÔN", "DUSK");
        }
        else
        {
            tint = nightDeep;
            dial = spNight;
            phaseLabel = LocalizationManager.T("BAN ĐÊM", "NIGHT");
            nowNight = true;
        }

        // Phủ thêm lớp màu trời mưa âm u khi ban ngày/hoàng hôn ngoài trời (trong hang & ban đêm KHÔNG phủ tint mưa!)
        if (!SurvivalIndoorDoorPortal.IsPlayerIndoors && rainIntensity > 0.02f)
        {
            if (!nowNight)
            {
                Color rainTint = new Color(0.05f, 0.09f, 0.16f, Mathf.Clamp01(tint.a + 0.24f * rainIntensity));
                tint = Color.Lerp(tint, rainTint, rainIntensity * 0.65f);
            }
            if (IsRaining) phaseLabel += LocalizationManager.T(" • MƯA", " • RAIN");
        }

        if (cachedPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) p = pc.gameObject;
            }
            if (p != null) cachedPlayer = p.transform;
        }

        // Khi đứng gần Lửa Trại đang cháy vào ban đêm: bừng sáng ấm áp cả khu vực xung quanh lẫn các nút HUD!
        if (tint.a > 0.30f && cachedPlayer != null && SurvivalCampfire.ActiveCampfires.Count > 0)
        {
            float bestFactor = 0f;
            Vector2 pPos = cachedPlayer.position;
            const float lightRadius = 10.5f;
            for (int i = 0; i < SurvivalCampfire.ActiveCampfires.Count; i++)
            {
                var cf = SurvivalCampfire.ActiveCampfires[i];
                if (cf == null || !cf.IsLit) continue;
                float d = Vector2.Distance(pPos, cf.transform.position);
                if (d < lightRadius)
                {
                    float f = Mathf.Clamp01(1f - (d / lightRadius));
                    // Đứng trong bán kính 3.5m quanh lửa gần như sáng tối đa
                    float boosted = Mathf.Clamp01(f * 1.45f);
                    if (boosted > bestFactor) bestFactor = boosted;
                }
            }
            if (bestFactor > 0.01f)
            {
                Color warmFireTint = new Color(0.16f, 0.09f, 0.03f, 0.14f);
                tint = Color.Lerp(tint, warmFireTint, bestFactor);
            }
        }

        if (nowNight && !isNight && SurvivalInventorySystem.Instance != null)
        {
            SurvivalInventorySystem.Instance.ShowToast(LocalizationManager.T("MÀN ĐÊM BUÔNG XUỐNG!", "NIGHT HAS FALLEN!"));
        }
        isNight = nowNight;

        if (screenAtmosphereOverlay != null &&
            (Mathf.Abs(lastOverlayColor.r - tint.r) > 0.004f || Mathf.Abs(lastOverlayColor.a - tint.a) > 0.004f))
        {
            lastOverlayColor = tint;
            screenAtmosphereOverlay.color = tint;
            bool needOverlay = tint.a > 0.005f;
            if (screenAtmosphereOverlay.enabled != needOverlay)
                screenAtmosphereOverlay.enabled = needOverlay;
        }
        if (clockDialImg != null && dial != null && clockDialImg.sprite != dial) clockDialImg.sprite = dial;
        if (dayPhaseText != null && (lastDisplayedDay != DayNumber || lastDisplayedPhase != phaseLabel))
        {
            lastDisplayedDay = DayNumber;
            lastDisplayedPhase = phaseLabel;
            string dayPrefix = LocalizationManager.T("NGÀY", "DAY");
            dayPhaseText.text = $"{dayPrefix} {DayNumber}\n<size=14><color=#FDE68A>{phaseLabel}</color></size>";
        }
    }

    private void UpdatePlayerNightLantern()
    {
        // Đã tắt quầng sáng tự động quanh Player ban đêm để dành cơ chế chế tạo & cầm Đuốc (Torch) và Lửa Trại!
        if (playerNightLantern != null && playerNightLantern.enabled)
        {
            playerNightLantern.enabled = false;
        }
    }
}
