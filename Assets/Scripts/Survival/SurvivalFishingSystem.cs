using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Câu Cá Sinh Tồn 4 Hướng (Chuẩn Play Together + Mẫu 1 Thanh Lực Ném)
/// - Nhấn GIỮ nút Câu Cá (vòng tròn đồng-vàng đồng bộ cụm chiêu) -> hiện Thanh Lực Ném Ngang (Mẫu 1) trên đầu Player
///   với 5 vùng tỉ lệ: Đỏ (Trượt 0%) / Vàng (Thường 75%) / Xanh Lá (Chuẩn 95%) / Vàng Kim (Hoàn Hảo 100% + ưu tiên bóng hiếm!).
/// - Thả tay -> ném phao ra khoảng cách tương ứng lực ném (càng chuẩn càng xa lòng hồ).
/// - Chuẩn Play Together: Bóng cá thật dưới hồ quay đầu bơi lại ngửi phao -> Nhử mồi (rỉa nhẹ 1–3 nhịp, giật sớm sẽ làm
///   cá hoảng sợ chạy mất!) -> Cắn thật (phao chìm + dấu "!" + nút đỏ đập nhịp) -> Giật cần kéo con cá lộ nguyên màu thật!
/// - Cô lập 100% trong Chế Độ Sinh Tồn (Map4_CrimsonLair), 0 AssetDatabase, tối ưu 60 FPS Android.
/// </summary>
public class SurvivalFishingSystem : MonoBehaviour
{
    public static SurvivalFishingSystem Instance { get; private set; }

    private enum FishingState
    {
        Idle,
        Charging,   // Nhấn giữ đo lực ném (Mẫu 1 ngang trên đầu)
        Casting,    // Phao bay vòng cung xuống hồ
        Waiting,    // Bóng cá bơi tới & nhử mồi (1-3 nhịp rỉa nhẹ)
        Biting,     // Cá cắn thật! Phao chìm + "!" + nút đỏ
        Reeling     // Giật cần kéo cá lộ màu thật lên bờ
    }

    private enum CastDirection
    {
        Down,
        Up,
        Left,
        Right
    }

    private enum CastQuality
    {
        Fail,
        Normal,
        Good,
        Perfect
    }

    private const int FRAMES_PER_STRIP = 6;
    private const int FRAME_W = 96;
    private const int FRAME_H = 80;
    private const float PLAYER_PPU = 32f;
    private const int BOBBER_SPECIES_IDX = 15; // Row 3, Col 3 trên fish_anim_sheet.png

    private static Sprite[] castDownFrames;
    private static Sprite[] reelDownFrames;
    private static Sprite[] castUpFrames;
    private static Sprite[] castLeftFrames;
    private static Sprite[] castRightFrames;
    private static Sprite[] chargeDownFrames;
    private static Sprite[] chargeUpFrames;
    private static Sprite[] chargeLeftFrames;
    private static Sprite[] chargeRightFrames;
    private static Sprite btnIconIdle;
    private static Sprite btnIconBite;
    private static Sprite btnIconReel;
    private static bool fishingSpritesLoaded = false;

    private FishingState state = FishingState.Idle;
    private CastDirection currentDir = CastDirection.Down;
    private Vector2 currentCardinalVec = Vector2.down;
    private float stateTimer = 0f;
    private float biteWindowDuration = 1.40f;
    private float rippleTimer = 0f;
    private float bobberAnimTimer = 0f;
    private int bobberAnimFrame = 0;
    private float probeTimer = 0f;

    // Thanh lực ném & kéo cá hardcore (toàn bộ Đỏ + duy nhất 1 vùng Xanh 5% di chuyển qua lại!)
    private const float GREEN_ZONE_WIDTH = 0.05f;
    private float castPower = 0f;         // 0..1 vị trí kim
    private float castPowerDir = 1f;      // +1 phải, -1 trái
    private float greenZoneCenter = 0.5f; // 0.025..0.975 tâm vùng xanh 5%
    private float greenZoneDir = -1f;     // hướng di chuyển vùng xanh
    private float greenZoneSpeed = 0.42f; // tốc độ di chuyển vùng xanh
    private float bitePointerSpeed = 1.08f; // tốc độ di chuyển thanh trắng khi cá cắn (tăng mạnh theo độ hiếm)
    private RectTransform greenZoneRt;
    private bool isPerfectCast = false;

    // Cơ chế Play Together: Bóng cá bơi tới & nhử mồi (1–3 lần rỉa nhẹ trước khi cắn thật)
    private SurvivalLakeEcosystem.FishShadowHandle activeShadow;
    private int nibblesRemaining = 2;
    private float nibbleCooldown = 1.0f;
    private float bobberDipOffset = 0f;
    private float attractFallbackTimer = 0f;

    // Cache Player
    private Transform playerTf;
    private PlayerController playerCtrl;
    private SpriteRenderer playerSr;
    private Animator playerAnimator;
    private Rigidbody2D playerRb;
    private bool originalFlipX = false;
    private bool animatorPausedByFishing = false;

    // Fishing World Visuals
    private Vector2 targetWaterPoint;
    private Vector2 detectedWaterPoint;
    private Vector2 detectedCardinalDir;
    private bool isNearLake = false;

    private GameObject bobberObj;
    private SpriteRenderer bobberSr;
    private GameObject chargeRodObj;
    private SpriteRenderer chargeRodSr;
    private Vector3 castLaunchStartPos;
    private LineRenderer fishingLine;
    private GameObject alertObj;
    private TextMeshPro alertText;

    // Caught Fish Leap Visual (Lộ nguyên màu thật khi kéo khỏi mặt nước!)
    private GameObject leapFishObj;
    private SpriteRenderer leapFishSr;
    private int caughtSpeciesIdx = 0;
    private SurvivalLakeEcosystem.ShadowSize caughtShadowSize = SurvivalLakeEcosystem.ShadowSize.Medium;

    // Mobile-First Icon-Only Circular Button (đồng bộ cụm nút chiêu)
    private Canvas fishCanvas;
    private GameObject fishBtnObj;
    private RectTransform fishBtnRt;
    private CanvasGroup fishBtnCg;
    private Image fishBtnBg;
    private Image fishBtnIconImg;
    private GameObject fishLockOverlayObj;
    private Image fishLockIconImg;
    private float userButtonScale = 1.25f;

    // Mẫu 1: Thanh Lực Ném Ngang (Paper UI) trên đầu nhân vật
    private GameObject castGaugeRoot;
    private RectTransform castGaugeRt;
    private TextMeshProUGUI castGaugeTitle;
    private RectTransform castPointerRt;
    private const float GAUGE_BAR_W = 296f;

    // Banner thông báo kết quả câu cá (chữ to rõ, hiện lần lượt 2 dòng, giữ lâu 3s để dễ đọc trên điện thoại)
    private GameObject catchBannerRoot;
    private CanvasGroup catchBannerCg;
    private TextMeshProUGUI catchSpeciesText;
    private CanvasGroup catchLootCg;
    private TextMeshProUGUI catchLootText;
    private float catchBannerElapsed = -1f;
    private const float CATCH_LOOT_DELAY = 0.65f;
    private const float CATCH_HOLD_DURATION = 3.0f;
    private const float CATCH_FADE_DURATION = 0.5f;

    private static readonly Color CoreBgNormal  = new Color(0.08f, 0.10f, 0.14f, 0.94f);
    private static readonly Color CoreBgCharge  = new Color(0.24f, 0.18f, 0.08f, 0.96f);
    private static readonly Color CoreBgWaiting = new Color(0.08f, 0.22f, 0.34f, 0.96f);
    private static readonly Color CoreBgBite    = new Color(0.76f, 0.16f, 0.12f, 0.98f);
    private static readonly Color CoreBgReel    = new Color(0.14f, 0.56f, 0.32f, 0.98f);

    public bool IsFishing => state != FishingState.Idle;

    public static SurvivalFishingSystem EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalFishingSystem>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalFishingSystem");
        Instance = go.AddComponent<SurvivalFishingSystem>();
        return Instance;
    }

    void Awake()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene())
        {
            Destroy(gameObject);
            return;
        }
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        EnsureFishingSpritesLoaded();
        BuildFishingUI();
        BuildWorldVisuals();
    }

    void OnDestroy()
    {
        if (activeShadow != null) { activeShadow.Release(); activeShadow = null; }
        RestorePlayerAnimatorAndMovement();
        if (Instance == this) Instance = null;
        if (fishCanvas != null) Destroy(fishCanvas.gameObject);
        if (bobberObj != null) Destroy(bobberObj);
        if (chargeRodObj != null) Destroy(chargeRodObj);
        if (fishingLine != null) Destroy(fishingLine.gameObject);
        if (alertObj != null) Destroy(alertObj);
        if (leapFishObj != null) Destroy(leapFishObj);
    }

    private static void EnsureFishingSpritesLoaded()
    {
        if (fishingSpritesLoaded) return;
        fishingSpritesLoaded = true;

        castDownFrames    = LoadStrip("Survival/Fishing/fish_cast_down");
        reelDownFrames    = LoadStrip("Survival/Fishing/fish_reel_down");
        castUpFrames      = LoadStrip("Survival/Fishing/fish_cast_up");
        castLeftFrames    = LoadStrip("Survival/Fishing/fish_cast_left");
        castRightFrames   = LoadStrip("Survival/Fishing/fish_cast_right");

        chargeDownFrames  = LoadStrip("Survival/Fishing/fish_charge_down");
        chargeUpFrames    = LoadStrip("Survival/Fishing/fish_charge_up");
        chargeLeftFrames  = LoadStrip("Survival/Fishing/fish_charge_left");
        chargeRightFrames = LoadStrip("Survival/Fishing/fish_charge_right");

        btnIconIdle = LoadSingleIcon("Survival/Fishing/btn_fish_idle");
        btnIconBite = LoadSingleIcon("Survival/Fishing/btn_fish_bite");
        btnIconReel = LoadSingleIcon("Survival/Fishing/btn_fish_reel");
    }

    private static Sprite LoadSingleIcon(string resPath)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return null;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 32f);
    }

    private static Sprite[] LoadStrip(string resPath)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return null;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        int count = Mathf.Max(1, tex.width / FRAME_W);
        Sprite[] frames = new Sprite[count];
        for (int i = 0; i < count; i++)
        {
            int px = i * FRAME_W;
            if (px + FRAME_W <= tex.width && tex.height >= FRAME_H)
            {
                frames[i] = Sprite.Create(tex, new Rect(px, 0, FRAME_W, FRAME_H), new Vector2(0.5f, 0f), PLAYER_PPU);
            }
        }
        return frames;
    }

    private void CachePlayer()
    {
        if (playerTf != null) return;
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null)
        {
            var pc = FindAnyObjectByType<PlayerController>();
            if (pc != null) p = pc.gameObject;
        }
        if (p != null)
        {
            playerTf = p.transform;
            playerCtrl = p.GetComponent<PlayerController>();
            playerSr = p.GetComponent<SpriteRenderer>();
            playerAnimator = p.GetComponent<Animator>();
            playerRb = p.GetComponent<Rigidbody2D>();
        }
    }

    void Update()
    {
        bool modalBlocking =
            (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) ||
            (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy) ||
            (MobileControlsLayoutEditor.Instance != null) ||
            (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) ||
            (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen);
        if (fishCanvas != null && fishCanvas.enabled == modalBlocking)
            fishCanvas.enabled = !modalBlocking;

        if (Time.timeScale <= 0.001f) return;

        UpdateCatchBanner(Time.deltaTime);

        CachePlayer();
        if (playerTf == null) return;

        if (PlayerHealth.IsPlayerDead)
        {
            if (IsFishing) CancelFishing(false);
            SetFishButtonVisible(false);
            return;
        }

        // Khi đang bơi sâu (hiện thanh thể lực bơi) hoặc bị Boss choáng: khóa hoàn toàn nút Câu Cá + hiện ổ khóa vàng!
        bool fishLocked = InteractivePixelWater2D.IsPlayerDeepSwimming || SurvivalBossGolem.IsPlayerStunned;
        if (fishLocked && IsFishing)
        {
            CancelFishing(false);
        }
        if (fishLockOverlayObj != null)
        {
            if (fishLockOverlayObj.activeSelf != fishLocked)
                fishLockOverlayObj.SetActive(fishLocked);
            if (fishLocked && fishLockIconImg != null)
            {
                float pulse = 1f + Mathf.Sin(Time.time * 6f) * 0.08f;
                fishLockIconImg.transform.localScale = new Vector3(pulse, pulse, 1f);
            }
        }

        float dt = Time.deltaTime;

        if (state == FishingState.Idle)
        {
            probeTimer -= dt;
            if (probeTimer <= 0f)
            {
                probeTimer = 0.15f;
                Vector2 facing = playerCtrl != null ? playerCtrl.GetFacingDirection() : Vector2.down;
                isNearLake = InteractivePixelWater2D.TryFindFishingTarget(
                    playerTf.position, facing, out detectedWaterPoint, out detectedCardinalDir);
                SetFishButtonVisible(isNearLake);
                if (isNearLake) UpdateButtonVisual(btnIconIdle, CoreBgNormal, 1f);
            }
            return;
        }

        SetFishButtonVisible(true);

        // Nếu mặt nước nơi thả phao vừa bị đóng băng -> tự thu cần ngừng câu ngay!
        if (InteractivePixelWater2D.IsLakeFrozen || InteractivePixelWater2D.IsPointOnFrozenIce(targetWaterPoint))
        {
            CancelFishing(false);
            return;
        }

        // Nếu đang chờ cá mà đẩy Joystick di chuyển mạnh -> thu cần mượt mà
        if ((state == FishingState.Waiting || state == FishingState.Biting) && playerCtrl != null)
        {
            if (playerCtrl.MoveInput.sqrMagnitude > 0.35f)
            {
                CancelFishing(false);
                return;
            }
        }

        stateTimer += dt;
        UpdateBobberSpriteAnim(dt);

        switch (state)
        {
            case FishingState.Charging:
                UpdateCharging(dt);
                break;
            case FishingState.Casting:
                UpdateCasting(dt);
                break;
            case FishingState.Waiting:
                UpdateWaiting(dt);
                break;
            case FishingState.Biting:
                UpdateBiting(dt);
                break;
            case FishingState.Reeling:
                UpdateReeling(dt);
                break;
        }
    }

    void LateUpdate()
    {
        if (!IsFishing || playerTf == null) return;
        UpdateFishingLine();
        if (state == FishingState.Charging || state == FishingState.Biting) UpdateCastGaugeScreenPosition();
    }

    // ─── ĐIỀU KHIỂN NHẤN GIỮ & THẢ NÚT CÂU CÁ (MOBILE-FIRST) ──────────────

    private void OnFishPointerDown()
    {
        if (PlayerHealth.IsPlayerDead || Time.timeScale <= 0.001f) return;
        if (InteractivePixelWater2D.IsPlayerDeepSwimming || InteractivePixelWater2D.IsLakeFrozen || SurvivalBossGolem.IsPlayerStunned) return;
        CachePlayer();
        if (playerTf == null) return;

        if (state == FishingState.Idle)
        {
            Vector2 facing = playerCtrl != null ? playerCtrl.GetFacingDirection() : Vector2.down;
            if (InteractivePixelWater2D.TryFindFishingTarget(playerTf.position, facing, out Vector2 waterPt, out Vector2 cardDir))
            {
                StartChargingCast(waterPt, cardDir);
            }
        }
        else if (state == FishingState.Waiting)
        {
            // Bấm giật sớm khi cá mới chỉ đang bơi tới hoặc nhử mồi -> làm cá sợ chạy mất!
            if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
            if (activeShadow != null && activeShadow.HasReachedBobber)
            {
                DamagePopup.CreateText(
                    new Vector3(targetWaterPoint.x, targetWaterPoint.y + 0.7f, 0f),
                    LocalizationManager.T("Giật sớm quá!", "Too early!"),
                    new Color(1f, 0.72f, 0.36f));
                CancelFishing(true);
            }
            else
            {
                CancelFishing(false);
            }
        }
        else if (state == FishingState.Biting)
        {
            // Cá đang cắn -> PHẢI bấm trúng vùng Xanh 5% đang di chuyển mới giật được cá!
            if (castGaugeRoot != null) castGaugeRoot.SetActive(false);
            if (IsPointerInGreenZone())
            {
                DamagePopup.CreateText(
                    playerTf.position + new Vector3(0f, 2.0f, 0f),
                    LocalizationManager.T("GIẬT CHUẨN!", "PERFECT PULL!"),
                    new Color(0.32f, 0.96f, 0.48f));
                StartReelingCatch();
            }
            else
            {
                if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
                DamagePopup.CreateText(
                    new Vector3(targetWaterPoint.x, targetWaterPoint.y + 0.7f, 0f),
                    LocalizationManager.T("Kéo trượt! Cá tuột mất!", "Missed! Fish escaped!"),
                    new Color(1f, 0.38f, 0.32f));
                CancelFishing(true);
            }
        }
    }

    private void OnFishPointerUp()
    {
        if (state == FishingState.Charging)
        {
            ReleaseChargingCast();
        }
    }

    // ─── PHA 1: GIỮ NÚT ĐO LỰC NÉM (MẪU 1 NGANG TRÊN ĐẦU PLAYER) ──────────

    private void StartChargingCast(Vector2 baseWaterPt, Vector2 cardDir)
    {
        detectedWaterPoint = baseWaterPt;
        currentCardinalVec = cardDir;
        currentDir = VectorToCastDir(cardDir);
        state = FishingState.Charging;
        stateTimer = 0f;
        castPower = 0.05f;
        castPowerDir = 1f;
        ResetMovingGreenZone(0.42f);

        LockPlayerForFishing(cardDir);

        // Ẩn cần rời giả (dùng bộ hoạt ảnh 4 hướng vẽ tay fish_charge_* siêu mượt!)
        if (chargeRodObj != null) chargeRodObj.SetActive(false);
        if (bobberObj != null) bobberObj.SetActive(false);
        if (fishingLine != null) fishingLine.enabled = false;
        ApplyChargeAnimationFrame();

        if (castGaugeRoot != null) castGaugeRoot.SetActive(true);
        UpdateCastGaugeVisual();
        UpdateCastGaugeScreenPosition();
        UpdateButtonVisual(btnIconIdle, CoreBgCharge, 0.95f);
    }

    private void ResetMovingGreenZone(float speed)
    {
        greenZoneCenter = Random.Range(0.20f, 0.85f);
        greenZoneDir = Random.value < 0.5f ? -1f : 1f;
        greenZoneSpeed = speed;
    }

    private void StepMovingGauge(float dt, float pointerSpeed)
    {
        castPower += castPowerDir * dt * pointerSpeed;
        if (castPower >= 1f) { castPower = 1f; castPowerDir = -1f; }
        else if (castPower <= 0f) { castPower = 0f; castPowerDir = 1f; }

        float half = GREEN_ZONE_WIDTH * 0.5f;
        greenZoneCenter += greenZoneDir * dt * greenZoneSpeed;
        if (greenZoneCenter >= 1f - half) { greenZoneCenter = 1f - half; greenZoneDir = -1f; }
        else if (greenZoneCenter <= half) { greenZoneCenter = half; greenZoneDir = 1f; }
    }

    private bool IsPointerInGreenZone()
    {
        return Mathf.Abs(castPower - greenZoneCenter) <= (GREEN_ZONE_WIDTH * 0.5f + 0.008f);
    }

    private void UpdateCharging(float dt)
    {
        StepMovingGauge(dt, 0.96f);
        ApplyChargeAnimationFrame();
        UpdateCastGaugeVisual();
    }

    private void ApplyChargeAnimationFrame()
    {
        Sprite[] strip = GetChargeStrip(currentDir);
        if (strip == null || strip.Length == 0)
        {
            ApplyPlayerFishingFrame(GetCastStrip(currentDir), 2);
            return;
        }

        // Chạy 1 lần mượt từ dưới lên tư thế giơ tay kéo cần ra sau (0.24s), sau đó GIỮ CỨNG 1 khung hình đó
        // suốt lúc thanh lực chạy qua lại cho đến khi người chơi thả tay chọn lực xong!
        int holdFrame = (currentDir == CastDirection.Right) ? Mathf.Min(4, strip.Length - 1) : (strip.Length - 1);
        const float raiseDuration = 0.24f;
        float tRaise = Mathf.Clamp01(stateTimer / raiseDuration);
        int idx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(0f, holdFrame, tRaise)), 0, holdFrame);
        ApplyPlayerFishingFrame(strip, idx);
    }

    private Sprite[] GetChargeStrip(CastDirection dir)
    {
        switch (dir)
        {
            case CastDirection.Up:    return chargeUpFrames ?? chargeDownFrames;
            case CastDirection.Left:  return chargeLeftFrames ?? chargeDownFrames;
            case CastDirection.Right: return chargeRightFrames ?? chargeDownFrames;
            default:                  return chargeDownFrames;
        }
    }

    private void ReleaseChargingCast()
    {
        if (castGaugeRoot != null) castGaugeRoot.SetActive(false);

        // Chỉ thành công khi thả trúng đúng vùng Xanh 5% đang di chuyển!
        if (!IsPointerInGreenZone())
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
            DamagePopup.CreateText(
                playerTf.position + new Vector3(0f, 1.9f, 0f),
                LocalizationManager.T("Ném trượt!", "Cast missed!"),
                new Color(1f, 0.38f, 0.32f));
            FinishFishingCleanly();
            return;
        }

        isPerfectCast = true;
        float desiredDist = Mathf.Lerp(2.8f, 5.2f, castPower);
        targetWaterPoint = FindWaterPointByPower(playerTf.position, currentCardinalVec, desiredDist, detectedWaterPoint);

        DamagePopup.CreateText(
            playerTf.position + new Vector3(0f, 2.0f, 0f),
            LocalizationManager.T("NÉM CHUẨN!", "PERFECT CAST!"),
            new Color(0.32f, 0.96f, 0.48f));

        BeginCastArc();
    }

    private static bool HasProFishingRod()
    {
        return SurvivalInventorySystem.Instance != null &&
               SurvivalInventorySystem.Instance.GetCount(SurvivalItemType.ProFishingRod) > 0;
    }

    private static CastQuality EvaluateCastQuality(float p, out float successChance, out float desiredDist)
    {
        bool pro = HasProFishingRod();
        float minGood = pro ? 0.56f : 0.62f;
        float minPerf = pro ? 0.72f : 0.76f;
        float maxPerf = pro ? 0.88f : 0.84f;

        if (p < 0.24f || p > maxPerf)
        {
            successChance = 0f;
            desiredDist = 1.6f;
            return CastQuality.Fail;
        }
        if (p < minGood)
        {
            successChance = pro ? 0.85f : 0.75f;
            desiredDist = Mathf.Lerp(2.1f, 3.0f, (p - 0.24f) / Mathf.Max(0.01f, minGood - 0.24f));
            return CastQuality.Normal;
        }
        if (p < minPerf)
        {
            successChance = 0.95f;
            desiredDist = Mathf.Lerp(3.2f, 4.4f, (p - minGood) / Mathf.Max(0.01f, minPerf - minGood));
            return CastQuality.Good;
        }
        successChance = 1.0f;
        desiredDist = 5.4f;
        return CastQuality.Perfect;
    }

    private static Vector2 FindWaterPointByPower(Vector2 playerPos, Vector2 castDir, float desiredDist, Vector2 fallbackWaterPt)
    {
        Vector2 dir = castDir.sqrMagnitude > 0.01f ? castDir.normalized : Vector2.down;
        // Tìm điểm xa nhất vẫn nằm trong mặt nước (tối đa desiredDist)
        for (float d = desiredDist; d >= 1.8f; d -= 0.45f)
        {
            Vector2 cand = playerPos + dir * d;
            if (InteractivePixelWater2D.IsAnyPointInWater(cand, 0.08f))
                return cand;
        }
        return fallbackWaterPt;
    }

    // ─── PHA 2: QUĂNG CẦN & PHAO BAY XUỐNG HỒ ──────────────────────────────

    private void BeginCastArc()
    {
        castLaunchStartPos = GetRodTipWorldPos() + new Vector3(0f, 0.45f, 0f);
        if (chargeRodObj != null) chargeRodObj.SetActive(false);

        state = FishingState.Casting;
        stateTimer = 0f;
        rippleTimer = 0f;
        bobberDipOffset = 0f;

        if (SoundManager.Instance != null) SoundManager.Instance.PlaySwordSlash();

        if (bobberObj != null)
        {
            bobberObj.SetActive(true);
            bobberObj.transform.localScale = Vector3.one * 0.65f;
            Sprite[] bobFrames = SurvivalLakeEcosystem.GetSpeciesFrames(BOBBER_SPECIES_IDX);
            if (bobberSr != null && bobFrames != null && bobFrames.Length > 0 && bobFrames[0] != null)
                bobberSr.sprite = bobFrames[0];
            bobberObj.transform.position = castLaunchStartPos;
        }
        if (fishingLine != null) fishingLine.enabled = true;
        if (alertObj != null) alertObj.SetActive(false);
        if (leapFishObj != null) leapFishObj.SetActive(false);

        UpdateButtonVisual(btnIconIdle, CoreBgWaiting, 1f);
    }

    private void UpdateCasting(float dt)
    {
        const float castDuration = 0.44f;
        float t = Mathf.Clamp01(stateTimer / castDuration);

        // Quăng mạnh cần về phía trước (chạy khung 3 -> 4 -> 5 mượt mà!)
        Sprite[] strip = GetCastStrip(currentDir);
        int castFrame = Mathf.Clamp(Mathf.FloorToInt(Mathf.Lerp(3f, 5.99f, t)), 0, FRAMES_PER_STRIP - 1);
        ApplyPlayerFishingFrame(strip, castFrame);

        if (bobberObj != null)
        {
            Vector3 endPos = new Vector3(targetWaterPoint.x, targetWaterPoint.y, 0f);
            Vector3 cur = Vector3.Lerp(castLaunchStartPos, endPos, t);
            cur.y += Mathf.Sin(t * Mathf.PI) * 1.15f;
            bobberObj.transform.position = cur;
        }

        if (stateTimer >= castDuration)
        {
            state = FishingState.Waiting;
            stateTimer = 0f;
            if (bobberObj != null)
            {
                bobberObj.transform.position = new Vector3(targetWaterPoint.x, targetWaterPoint.y, 0f);
                bobberObj.transform.localScale = Vector3.one * 0.95f;
            }
            InteractivePixelWater2D.CreateWorldSplash(targetWaterPoint, 2.2f, 3);

            // Hút bóng cá gần phao nhất trong hồ quay đầu bơi tới ngửi phao (Play Together!)
            bool bonusRare = isPerfectCast || HasProFishingRod();
            activeShadow = SurvivalLakeEcosystem.AttractNearestShadowToBobber(targetWaterPoint, bonusRare, 9.5f);
            nibblesRemaining = Random.Range(1, 4); // 1 đến 3 lần nhử mồi
            nibbleCooldown = Random.Range(0.75f, 1.35f);
            attractFallbackTimer = Random.Range(2.4f, 3.8f);

            UpdateButtonVisual(btnIconIdle, CoreBgWaiting, 1f);
        }
    }

    // ─── PHA 3: BÓNG CÁ BƠI TỚI & NHỬ MỒI (FAKE BITES) ────────────────────

    private void UpdateWaiting(float dt)
    {
        Sprite[] strip = GetCastStrip(currentDir);
        int holdFrame = (Mathf.FloorToInt(stateTimer * 2.2f) % 2 == 0) ? 5 : 4;
        ApplyPlayerFishingFrame(strip, holdFrame);

        // Phao nhấp nhô + hồi dần sau mỗi nhịp rỉa mồi
        bobberDipOffset = Mathf.MoveTowards(bobberDipOffset, 0f, dt * 0.45f);
        if (bobberObj != null)
        {
            float bob = Mathf.Sin(stateTimer * 3.8f) * 0.045f + bobberDipOffset;
            bobberObj.transform.position = new Vector3(targetWaterPoint.x, targetWaterPoint.y + bob, 0f);
        }

        rippleTimer += dt;
        if (rippleTimer >= 1.2f)
        {
            rippleTimer = 0f;
            InteractivePixelWater2D.CreateWorldSplash(targetWaterPoint, 0.75f, 2);
        }

        // Kiểm tra xem bóng cá đã bơi tới sát phao chưa
        bool shadowAtBobber = (activeShadow != null && activeShadow.IsValid && activeShadow.HasReachedBobber);
        if (!shadowAtBobber)
        {
            // Nếu hồ khu vực đó tạm hết bóng cá, chờ nhẹ rồi tự kích hoạt cắn câu
            if (activeShadow == null || !activeShadow.IsValid)
            {
                attractFallbackTimer -= dt;
                if (attractFallbackTimer <= 0f) TriggerRealBite();
            }
            return;
        }

        // Bóng cá đã áp sát phao -> thực hiện các nhịp nhử mồi (Fake Nibble) trước khi cắn thật!
        nibbleCooldown -= dt;
        if (nibbleCooldown <= 0f)
        {
            if (nibblesRemaining > 0)
            {
                nibblesRemaining--;
                nibbleCooldown = Random.Range(0.85f, 1.55f);
                activeShadow.TriggerNibbleLunge();
                bobberDipOffset = -0.075f; // Phao nhún nhẹ 1 cái (chưa chìm!)
                InteractivePixelWater2D.CreateWorldSplash(targetWaterPoint, 1.35f, 2);
            }
            else
            {
                TriggerRealBite();
            }
        }
    }

    private void TriggerRealBite()
    {
        state = FishingState.Biting;
        stateTimer = 0f;
        rippleTimer = 0f;

        // Cá cắn thật: mở thanh lực đỏ + vùng xanh 5% di chuyển để canh bấm kéo cá!
        SurvivalLakeEcosystem.ShadowSize sz = (activeShadow != null && activeShadow.IsValid)
            ? activeShadow.Size
            : SurvivalLakeEcosystem.ShadowSize.Medium;

        float biteGreenSpeed;
        switch (sz)
        {
            case SurvivalLakeEcosystem.ShadowSize.Small:
                biteWindowDuration = 3.40f;
                bitePointerSpeed = 0.85f;
                biteGreenSpeed = 0.36f;
                break;
            case SurvivalLakeEcosystem.ShadowSize.Large:
                biteWindowDuration = 2.85f;
                bitePointerSpeed = 1.55f;
                biteGreenSpeed = 0.78f;
                break;
            case SurvivalLakeEcosystem.ShadowSize.Giant:
                biteWindowDuration = 2.65f;
                bitePointerSpeed = 2.05f;
                biteGreenSpeed = 1.10f;
                break;
            default: // Medium
                biteWindowDuration = 3.10f;
                bitePointerSpeed = 1.15f;
                biteGreenSpeed = 0.52f;
                break;
        }

        castPower = Random.value < 0.5f ? 0.05f : 0.95f;
        castPowerDir = castPower < 0.5f ? 1f : -1f;
        ResetMovingGreenZone(biteGreenSpeed);
        if (castGaugeRoot != null) castGaugeRoot.SetActive(true);
        UpdateCastGaugeVisual();
        UpdateCastGaugeScreenPosition();

        InteractivePixelWater2D.CreateWorldSplash(targetWaterPoint, 3.6f, 4);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();

        if (alertObj != null)
        {
            alertObj.SetActive(true);
            alertObj.transform.position = new Vector3(targetWaterPoint.x, targetWaterPoint.y + 0.85f, 0f);
        }
        UpdateButtonVisual(btnIconBite, CoreBgBite, 1.08f);
    }

    // ─── PHA 4: CÁ CẮN THẬT (BẤM GIẬT CẦN!) ───────────────────────────────

    private void UpdateBiting(float dt)
    {
        Sprite[] strip = GetCastStrip(currentDir);
        int shakeFrame = (Mathf.FloorToInt(stateTimer * 14f) % 2 == 0) ? 4 : 5;
        ApplyPlayerFishingFrame(strip, shakeFrame);

        // Chạy thanh lực kéo cá (cả kim trắng lẫn đốm xanh 5% di chuyển nhanh hơn theo độ hiếm sinh vật)
        StepMovingGauge(dt, bitePointerSpeed);
        UpdateCastGaugeVisual();

        if (fishBtnRt != null)
        {
            float btnPulse = 1.04f + Mathf.Sin(stateTimer * 18f) * 0.06f;
            fishBtnRt.localScale = Vector3.one * (userButtonScale * btnPulse);
        }

        if (bobberObj != null)
        {
            float plunge = -0.15f + Mathf.Sin(stateTimer * 32f) * 0.06f;
            bobberObj.transform.position = new Vector3(targetWaterPoint.x, targetWaterPoint.y + plunge, 0f);
        }

        if (alertObj != null)
        {
            float pulse = 1.0f + Mathf.Sin(stateTimer * 20f) * 0.22f;
            alertObj.transform.localScale = Vector3.one * pulse;
            alertObj.transform.position = new Vector3(targetWaterPoint.x, targetWaterPoint.y + 0.85f + Mathf.Sin(stateTimer * 14f) * 0.08f, 0f);
        }

        rippleTimer += dt;
        if (rippleTimer >= 0.28f)
        {
            rippleTimer = 0f;
            InteractivePixelWater2D.CreateWorldSplash(targetWaterPoint, 2.4f, 3);
        }

        // Quá thời gian -> cá tuột mất & bóng cá biến mất!
        if (stateTimer >= biteWindowDuration)
        {
            DamagePopup.CreateText(
                new Vector3(targetWaterPoint.x, targetWaterPoint.y + 0.7f, 0f),
                LocalizationManager.T("Cá tuột mất!", "Fish escaped!"),
                new Color(0.88f, 0.88f, 0.88f));
            CancelFishing(true);
        }
    }

    // ─── PHA 5: GIẬT CẦN KÉO LÊN — LỘ NGUYÊN MÀU THẬT! ─────────────────────

    private void StartReelingCatch()
    {
        state = FishingState.Reeling;
        stateTimer = 0f;

        if (alertObj != null) alertObj.SetActive(false);
        if (bobberObj != null) bobberObj.SetActive(false);
        if (fishingLine != null) fishingLine.enabled = false;

        InteractivePixelWater2D.CreateWorldSplash(targetWaterPoint, 3.8f, 4);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayItemPickup();

        // Lấy CHÍNH XÁC loài & cỡ bóng từ bóng cá vừa cắn phao!
        if (activeShadow != null && activeShadow.IsValid)
        {
            caughtSpeciesIdx = activeShadow.SpeciesIdx;
            caughtShadowSize = activeShadow.Size;
            activeShadow.ConsumeCaught();
            activeShadow = null;
        }
        else
        {
            caughtSpeciesIdx = PickFallbackSpeciesIdx();
            caughtShadowSize = SurvivalLakeEcosystem.ShadowSize.Medium;
        }

        // Lúc này con cá nhảy lên mới LỘ NGUYÊN MÀU SẮC THẬT (Color.white)!
        if (leapFishObj != null && leapFishSr != null)
        {
            Sprite[] frames = SurvivalLakeEcosystem.GetSpeciesFrames(caughtSpeciesIdx);
            if (frames != null && frames.Length > 0 && frames[0] != null)
            {
                leapFishSr.sprite = frames[0];
                leapFishSr.color = Color.white;
                leapFishObj.SetActive(true);
                leapFishObj.transform.position = new Vector3(targetWaterPoint.x, targetWaterPoint.y, 0f);
                leapFishObj.transform.localScale = Vector3.one * 1.25f;
            }
        }

        // Hiện banner to rõ, hiện lần lượt (Dòng 1: Tên loài -> sau 0.65s hiện Dòng 2: Vật phẩm nhận được), giữ lâu 3s
        {
            SurvivalItemType previewDrop = MapSpeciesToLootItem(caughtSpeciesIdx, out int previewAmt);
            string spName = GetSpeciesDisplayName(caughtSpeciesIdx);
            string lootName = SurvivalInventorySystem.GetItemNameVN(previewDrop);
            Color popCol = caughtShadowSize == SurvivalLakeEcosystem.ShadowSize.Giant
                ? new Color(1f, 0.86f, 0.25f)
                : (caughtShadowSize == SurvivalLakeEcosystem.ShadowSize.Large
                    ? new Color(0.45f, 0.92f, 1f)
                    : new Color(0.98f, 0.96f, 0.86f));
            ShowCatchBanner($"{spName}!", $"+{previewAmt} {lootName.ToUpper()}", popCol);
        }

        UpdateButtonVisual(btnIconReel, CoreBgReel, 1.06f);
    }

    private void UpdateReeling(float dt)
    {
        const float flyDuration = 0.48f;
        const float showcaseDuration = 0.36f;
        const float totalDuration = flyDuration + showcaseDuration;

        float tFly = Mathf.Clamp01(stateTimer / flyDuration);

        if (currentDir == CastDirection.Down && reelDownFrames != null && reelDownFrames.Length > 0)
        {
            ApplyPlayerFishingFrame(reelDownFrames, Mathf.FloorToInt(tFly * (reelDownFrames.Length - 0.01f)));
        }
        else
        {
            Sprite[] strip = GetCastStrip(currentDir);
            int revIdx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(5f, 2f, tFly)), 0, FRAMES_PER_STRIP - 1);
            ApplyPlayerFishingFrame(strip, revIdx);
        }

        if (leapFishObj != null && leapFishObj.activeSelf)
        {
            if (stateTimer <= flyDuration)
            {
                Vector3 startPos = new Vector3(targetWaterPoint.x, targetWaterPoint.y, 0f);
                Vector3 endPos = playerTf.position + new Vector3(0f, 1.85f, 0f);
                Vector3 pos = Vector3.Lerp(startPos, endPos, tFly);
                pos.y += Mathf.Sin(tFly * Mathf.PI) * 1.45f;
                leapFishObj.transform.position = pos;
                leapFishObj.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(0f, 360f, tFly));
            }
            else
            {
                float holdT = (stateTimer - flyDuration) / showcaseDuration;
                leapFishObj.transform.position = playerTf.position + new Vector3(0f, 1.85f + holdT * 0.25f, 0f);
                leapFishObj.transform.rotation = Quaternion.identity;
                float sizeBoost = caughtShadowSize == SurvivalLakeEcosystem.ShadowSize.Giant ? 1.75f : 1.45f;
                leapFishObj.transform.localScale = Vector3.one * (sizeBoost + Mathf.Sin(holdT * Mathf.PI) * 0.22f);
            }
        }

        if (stateTimer >= totalDuration)
        {
            if (leapFishObj != null)
            {
                leapFishObj.SetActive(false);
                leapFishObj.transform.rotation = Quaternion.identity;
                leapFishObj.transform.localScale = Vector3.one * 1.25f;
            }

            SurvivalItemType dropType = MapSpeciesToLootItem(caughtSpeciesIdx, out int dropAmount);
            SurvivalLootDrop.Spawn(dropType, playerTf.position + new Vector3(0f, 0.45f, 0f), dropAmount);
            SurvivalQuestEvents.Raise(SurvivalQuestEventType.FishCaught);
            SurvivalQuestEvents.Raise(SurvivalQuestEventType.FishSpeciesCaught, 1, caughtSpeciesIdx);
            if (caughtShadowSize >= SurvivalLakeEcosystem.ShadowSize.Large)
                SurvivalQuestEvents.Raise(SurvivalQuestEventType.BigFishCaught);
            if (caughtShadowSize == SurvivalLakeEcosystem.ShadowSize.Giant)
                SurvivalQuestEvents.Raise(SurvivalQuestEventType.RareFishCaught);

            FinishFishingCleanly();
        }
    }

    private void CancelFishing(bool scareShadow)
    {
        if (activeShadow != null)
        {
            if (scareShadow) activeShadow.ScareAway();
            else activeShadow.Release();
            activeShadow = null;
        }
        FinishFishingCleanly();
    }

    private void FinishFishingCleanly()
    {
        state = FishingState.Idle;
        stateTimer = 0f;
        isPerfectCast = false;
        if (castGaugeRoot != null) castGaugeRoot.SetActive(false);
        if (chargeRodObj != null) chargeRodObj.SetActive(false);
        if (bobberObj != null) bobberObj.SetActive(false);
        if (fishingLine != null) fishingLine.enabled = false;
        if (alertObj != null) alertObj.SetActive(false);
        if (leapFishObj != null) leapFishObj.SetActive(false);

        RestorePlayerAnimatorAndMovement();
        UpdateButtonVisual(btnIconIdle, CoreBgNormal, 1f);
    }

    private void LockPlayerForFishing(Vector2 cardDir)
    {
        if (playerCtrl != null)
        {
            playerCtrl.SetFacingDirection(cardDir);
            playerCtrl.SetCanMove(false);
        }
        if (playerRb != null) playerRb.linearVelocity = Vector2.zero;
        if (playerSr != null) originalFlipX = playerSr.flipX;
        if (playerAnimator != null && playerAnimator.enabled)
        {
            playerAnimator.enabled = false;
            animatorPausedByFishing = true;
        }
    }

    private void RestorePlayerAnimatorAndMovement()
    {
        if (playerAnimator != null && animatorPausedByFishing)
        {
            playerAnimator.enabled = true;
            animatorPausedByFishing = false;
        }
        if (playerSr != null) playerSr.flipX = originalFlipX;
        if (playerCtrl != null) playerCtrl.SetCanMove(true);
    }

    // ─── HỖ TRỢ SPRITE, ĐẦU CẦN, DÂY CÂU & THANH LỰC MẪU 1 ────────────────

    private Sprite[] GetCastStrip(CastDirection dir)
    {
        switch (dir)
        {
            case CastDirection.Up:    return castUpFrames ?? castDownFrames;
            case CastDirection.Left:  return castLeftFrames ?? castDownFrames;
            case CastDirection.Right: return castRightFrames ?? castDownFrames;
            default:                  return castDownFrames;
        }
    }

    private void ApplyPlayerFishingFrame(Sprite[] strip, int idx)
    {
        if (playerSr == null || strip == null || strip.Length == 0) return;
        idx = Mathf.Clamp(idx, 0, strip.Length - 1);
        if (strip[idx] != null)
        {
            playerSr.sprite = strip[idx];
            playerSr.flipX = false;
        }
    }

    private Vector3 GetRodTipWorldPos()
    {
        if (playerTf == null) return Vector3.zero;
        Vector3 basePos = playerTf.position;
        switch (currentDir)
        {
            case CastDirection.Down:  return basePos + new Vector3(0.32f, 0.45f, 0f);
            case CastDirection.Up:    return basePos + new Vector3(-0.48f, 1.32f, 0f);
            case CastDirection.Left:  return basePos + new Vector3(-0.78f, 1.12f, 0f);
            case CastDirection.Right: return basePos + new Vector3(0.78f, 1.12f, 0f);
            default:                  return basePos + new Vector3(0f, 0.9f, 0f);
        }
    }

    private void UpdateBobberSpriteAnim(float dt)
    {
        if (bobberObj == null || !bobberObj.activeSelf || bobberSr == null) return;
        // Khi phao còn đang lơ lửng trên không (Charging / Casting) -> giữ yên frame 0 (không chạy vòng sóng nước!)
        if (state == FishingState.Charging || state == FishingState.Casting) return;
        Sprite[] frames = SurvivalLakeEcosystem.GetSpeciesFrames(BOBBER_SPECIES_IDX);
        if (frames == null || frames.Length == 0) return;

        float fps = (state == FishingState.Biting) ? 14f : 6f;
        bobberAnimTimer += dt * fps;
        if (bobberAnimTimer >= 1f)
        {
            bobberAnimTimer -= 1f;
            bobberAnimFrame = (bobberAnimFrame + 1) % frames.Length;
            if (frames[bobberAnimFrame] != null) bobberSr.sprite = frames[bobberAnimFrame];
        }
    }

    private void UpdateFishingLine()
    {
        if (fishingLine == null || !fishingLine.enabled || bobberObj == null || !bobberObj.activeSelf) return;

        Vector3 p0 = GetRodTipWorldPos();
        Vector3 p2 = bobberObj.transform.position + new Vector3(0f, 0.08f, 0f);
        float sag = (state == FishingState.Biting) ? 0.02f : 0.22f;
        Vector3 p1 = (p0 + p2) * 0.5f + new Vector3(0f, -sag, 0f);

        const int segs = 10;
        fishingLine.positionCount = segs + 1;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float inv = 1f - t;
            Vector3 pt = inv * inv * p0 + 2f * inv * t * p1 + t * t * p2;
            pt.z = 0f;
            fishingLine.SetPosition(i, pt);
        }
    }

    private void UpdateCastGaugeScreenPosition()
    {
        if (castGaugeRt == null || playerTf == null) return;
        Camera cam = Camera.main ?? FindAnyObjectByType<Camera>();
        if (cam == null) return;

        Vector3 sp = cam.WorldToScreenPoint(playerTf.position + new Vector3(0f, 2.55f, 0f));
        float factor = (fishCanvas != null && fishCanvas.scaleFactor > 0.01f) ? fishCanvas.scaleFactor : 1f;
        Vector2 localPos = new Vector2(
            (sp.x - Screen.width * 0.5f) / factor,
            (sp.y - Screen.height * 0.5f) / factor
        );
        // Giữ gọn bên trong khung màn hình
        localPos.x = Mathf.Clamp(localPos.x, -760f, 760f);
        localPos.y = Mathf.Clamp(localPos.y, -380f, 440f);
        castGaugeRt.anchoredPosition = localPos;
    }

    private void UpdateCastGaugeVisual()
    {
        if (greenZoneRt != null)
        {
            float half = GREEN_ZONE_WIDTH * 0.5f;
            greenZoneRt.anchorMin = new Vector2(Mathf.Clamp01(greenZoneCenter - half), 0f);
            greenZoneRt.anchorMax = new Vector2(Mathf.Clamp01(greenZoneCenter + half), 1f);
            greenZoneRt.offsetMin = Vector2.zero;
            greenZoneRt.offsetMax = Vector2.zero;
        }

        if (castPointerRt != null)
        {
            float x = -GAUGE_BAR_W * 0.5f + castPower * GAUGE_BAR_W;
            castPointerRt.anchoredPosition = new Vector2(x, 0f);
        }

        if (castGaugeTitle != null)
        {
            bool hit = IsPointerInGreenZone();
            if (state == FishingState.Biting)
            {
                castGaugeTitle.text = hit
                    ? LocalizationManager.T("KÉO NGAY! (TRÚNG)", "PULL NOW! (HIT)")
                    : LocalizationManager.T("CANH VÙNG XANH ĐỂ KÉO!", "HIT GREEN ZONE TO PULL!");
            }
            else
            {
                castGaugeTitle.text = hit
                    ? LocalizationManager.T("THẢ NGAY! (CHUẨN)", "RELEASE! (PERFECT)")
                    : LocalizationManager.T("CANH VÙNG XANH (5%)", "AIM GREEN ZONE (5%)");
            }
            castGaugeTitle.color = hit ? new Color(0.10f, 0.52f, 0.18f, 1f) : new Color(0.68f, 0.14f, 0.12f, 1f);
        }
    }

    private static CastDirection VectorToCastDir(Vector2 v)
    {
        if (Mathf.Abs(v.x) >= Mathf.Abs(v.y))
            return v.x >= 0f ? CastDirection.Right : CastDirection.Left;
        return v.y >= 0f ? CastDirection.Up : CastDirection.Down;
    }

    private static int PickFallbackSpeciesIdx()
    {
        int[] indices = new int[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 12, 14 };
        return indices[Random.Range(0, indices.Length)];
    }

    private static string GetSpeciesDisplayName(int spIdx)
    {
        switch (spIdx)
        {
            case 0:  return LocalizationManager.T("CÁ HỒI", "SALMON");
            case 1:  return LocalizationManager.T("CÁ HỀ", "CLOWNFISH");
            case 2:  return LocalizationManager.T("CÁ BƠN", "FLOUNDER");
            case 3:  return LocalizationManager.T("BẠCH TUỘC", "OCTOPUS");
            case 4:  return LocalizationManager.T("CÁ THÁI DƯƠNG", "SUNFISH");
            case 5:  return LocalizationManager.T("CÁ BETTA XANH", "BLUE BETTA");
            case 6:  return LocalizationManager.T("ỐC HỒ", "LAKE SNAIL");
            case 7:  return LocalizationManager.T("KỲ NHÔNG HỒNG", "PINK AXOLOTL");
            case 8:  return LocalizationManager.T("CÁ BÓNG ĐÊM", "SHADOW FISH");
            case 9:  return LocalizationManager.T("CÁ CHÉP VÀNG", "GOLD CARP");
            case 12: return LocalizationManager.T("SÒ HỒ", "LAKE CLAM");
            case 14: return LocalizationManager.T("SAO BIỂN", "STARFISH");
            default: return LocalizationManager.T("CÁ HỒ", "LAKE FISH");
        }
    }

    private static SurvivalItemType MapSpeciesToLootItem(int spIdx, out int amount)
    {
        amount = 1;
        switch (spIdx)
        {
            case 3:  return SurvivalItemType.OctopusMeat;     // Bạch Tuộc -> Xúc Tu
            case 6:
            case 12: return SurvivalItemType.ShellfishMeat;   // Ốc & Sò -> Thịt Sò Ốc
            case 7:
            case 14: return SurvivalItemType.RareSeafood;     // Kỳ Nhông & Sao Biển -> Mỹ Vị Hồ
            case 8:
            case 9:  amount = 2; return SurvivalItemType.Fish; // Cá Đen / Cá Chép Vàng (Bóng Lớn) -> x2 Phi Lê Cá
            default: return SurvivalItemType.Fish;
        }
    }

    // ─── KHỞI TẠO VISUAL THẾ GIỚI & UI (NÚT TRÒN + MẪU 1 THANH LỰC) ────────

    private void BuildWorldVisuals()
    {
        Shader unlitSh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        Material sharedMat = unlitSh != null ? new Material(unlitSh) : null;

        bobberObj = new GameObject("SurvivalFishingBobber");
        bobberSr = bobberObj.AddComponent<SpriteRenderer>();
        bobberSr.sortingOrder = 16240;
        if (sharedMat != null) bobberSr.sharedMaterial = sharedMat;
        bobberObj.transform.localScale = Vector3.one * 0.95f;
        Sprite[] bobFrames = SurvivalLakeEcosystem.GetSpeciesFrames(BOBBER_SPECIES_IDX);
        if (bobFrames != null && bobFrames.Length > 0) bobberSr.sprite = bobFrames[0];
        bobberObj.SetActive(false);

        GameObject lineObj = new GameObject("SurvivalFishingLine");
        fishingLine = lineObj.AddComponent<LineRenderer>();
        fishingLine.useWorldSpace = true;
        fishingLine.startWidth = 0.032f;
        fishingLine.endWidth = 0.024f;
        fishingLine.sortingOrder = 16245;
        if (sharedMat != null) fishingLine.sharedMaterial = sharedMat;
        fishingLine.startColor = new Color(0.95f, 0.95f, 0.92f, 0.85f);
        fishingLine.endColor = new Color(0.85f, 0.92f, 0.95f, 0.72f);
        fishingLine.enabled = false;

        alertObj = new GameObject("SurvivalFishingAlert");
        alertText = alertObj.AddComponent<TextMeshPro>();
        alertText.text = "!";
        alertText.fontSize = 9f;
        alertText.fontStyle = FontStyles.Bold;
        alertText.alignment = TextAlignmentOptions.Center;
        alertText.color = new Color(1f, 0.88f, 0.16f, 1f);
        alertText.sortingOrder = 16300;
        alertObj.SetActive(false);

        leapFishObj = new GameObject("SurvivalFishingLeapFish");
        leapFishSr = leapFishObj.AddComponent<SpriteRenderer>();
        leapFishSr.sortingOrder = 16260;
        if (sharedMat != null) leapFishSr.sharedMaterial = sharedMat;
        leapFishObj.transform.localScale = Vector3.one * 1.25f;
        leapFishObj.SetActive(false);
    }

    private void BuildFishingUI()
    {
        GameObject canvasObj = new GameObject("SurvivalFishing_Canvas");
        fishCanvas = canvasObj.AddComponent<Canvas>();
        fishCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        fishCanvas.sortingOrder = 22; // Nằm dưới SurvivalPaperUI_Canvas (25) để không bao giờ đè Bag/Sổ Tay

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasObj.AddComponent<GraphicRaycaster>();

        // 1. Nút CÂU CÁ vòng tròn đồng-vàng (Nhấn GIỮ để đo lực, THẢ để ném!)
        fishBtnObj = new GameObject("Btn_SurvivalFish");
        fishBtnObj.transform.SetParent(canvasObj.transform, false);
        fishBtnRt = fishBtnObj.AddComponent<RectTransform>();
        fishBtnRt.anchorMin = new Vector2(1f, 0f);
        fishBtnRt.anchorMax = new Vector2(1f, 0f);
        fishBtnRt.pivot = new Vector2(0.5f, 0.5f);
        fishBtnRt.sizeDelta = new Vector2(88f, 88f);
        fishBtnCg = fishBtnObj.AddComponent<CanvasGroup>();

        fishBtnBg = fishBtnObj.AddComponent<Image>();
        Sprite coreSpr = SoulslikeHUDStyler.GetActionButtonCoreSprite();
        if (coreSpr != null) fishBtnBg.sprite = coreSpr;
        fishBtnBg.color = CoreBgNormal;

        // Dùng EventTrigger PointerDown + PointerUp để hỗ trợ Nhấn Giữ (đo lực) & Bấm Nhanh (giật cần)!
        var trigger = fishBtnObj.AddComponent<EventTrigger>();
        var downEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
        downEntry.callback.AddListener(_ => OnFishPointerDown());
        trigger.triggers.Add(downEntry);

        var upEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
        upEntry.callback.AddListener(_ => OnFishPointerUp());
        trigger.triggers.Add(upEntry);

        GameObject ringObj = new GameObject("RingFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        ringObj.transform.SetParent(fishBtnObj.transform, false);
        var ringRt = ringObj.GetComponent<RectTransform>();
        ringRt.anchorMin = Vector2.zero;
        ringRt.anchorMax = Vector2.one;
        ringRt.sizeDelta = Vector2.zero;
        var ringImg = ringObj.GetComponent<Image>();
        ringImg.sprite = SoulslikeHUDStyler.GetActionButtonRingSprite();
        ringImg.color = Color.white;
        ringImg.raycastTarget = false;

        GameObject iconObj = new GameObject("FishIcon");
        iconObj.transform.SetParent(fishBtnObj.transform, false);
        var iRt = iconObj.AddComponent<RectTransform>();
        iRt.anchorMin = new Vector2(0.18f, 0.18f);
        iRt.anchorMax = new Vector2(0.82f, 0.82f);
        iRt.offsetMin = Vector2.zero;
        iRt.offsetMax = Vector2.zero;
        fishBtnIconImg = iconObj.AddComponent<Image>();
        fishBtnIconImg.sprite = btnIconIdle;
        fishBtnIconImg.preserveAspect = true;
        fishBtnIconImg.raycastTarget = false;

        // Lớp phủ ổ khóa vàng đồng bộ 100% với MobileActionButton khi đang bơi sâu / bị choáng
        fishLockOverlayObj = new GameObject("SwimLockOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        fishLockOverlayObj.transform.SetParent(fishBtnObj.transform, false);
        var lRt = fishLockOverlayObj.GetComponent<RectTransform>();
        lRt.anchorMin = Vector2.zero;
        lRt.anchorMax = Vector2.one;
        lRt.offsetMin = Vector2.zero;
        lRt.offsetMax = Vector2.zero;
        var lBg = fishLockOverlayObj.GetComponent<Image>();
        lBg.sprite = coreSpr;
        lBg.color = new Color(0.05f, 0.04f, 0.04f, 0.72f);
        lBg.raycastTarget = false;

        GameObject lockIcGo = new GameObject("LockIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        lockIcGo.transform.SetParent(fishLockOverlayObj.transform, false);
        var liRt = lockIcGo.GetComponent<RectTransform>();
        liRt.anchorMin = new Vector2(0.24f, 0.24f);
        liRt.anchorMax = new Vector2(0.76f, 0.76f);
        liRt.offsetMin = Vector2.zero;
        liRt.offsetMax = Vector2.zero;
        fishLockIconImg = lockIcGo.GetComponent<Image>();
        fishLockIconImg.sprite = WhiteIconLoader.GetSprite("Locker-Locked") ?? WhiteIconLoader.GetSprite("lock");
        fishLockIconImg.color = new Color(1f, 0.85f, 0.25f, 0.95f);
        fishLockIconImg.preserveAspect = true;
        fishLockIconImg.raycastTarget = false;
        fishLockOverlayObj.SetActive(false);

        // 2. Mẫu 1: Thanh Lực Ném Ngang Paper UI trên đầu nhân vật
        BuildCastGaugeHorizontal(canvasObj.transform);

        ApplyCustomControlLayout();
        fishBtnObj.SetActive(false);

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(canvasObj);
    }

    private void BuildCastGaugeHorizontal(Transform parent)
    {
        Color paperBg = new Color(0.93f, 0.87f, 0.74f, 0.96f);
        Color paperDark = new Color(0.24f, 0.16f, 0.08f, 1f);

        castGaugeRoot = new GameObject("FishingCastGauge_M1", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        castGaugeRoot.transform.SetParent(parent, false);
        castGaugeRt = castGaugeRoot.GetComponent<RectTransform>();
        castGaugeRt.anchorMin = new Vector2(0.5f, 0.5f);
        castGaugeRt.anchorMax = new Vector2(0.5f, 0.5f);
        castGaugeRt.pivot = new Vector2(0.5f, 0.5f);
        castGaugeRt.sizeDelta = new Vector2(GAUGE_BAR_W + 28f, 68f);

        var bgImg = castGaugeRoot.GetComponent<Image>();
        bgImg.color = paperBg;
        bgImg.raycastTarget = false;
        var ol = castGaugeRoot.AddComponent<Outline>();
        ol.effectColor = paperDark;
        ol.effectDistance = new Vector2(3f, -3f);

        // Dòng chữ LỰC NÉM + Vùng tỉ lệ (luôn 1 dòng gọn đẹp cả tiếng Việt lẫn tiếng Anh!)
        GameObject titleObj = new GameObject("Title", typeof(RectTransform), typeof(CanvasRenderer));
        titleObj.transform.SetParent(castGaugeRoot.transform, false);
        var tRt = titleObj.GetComponent<RectTransform>();
        tRt.anchorMin = new Vector2(0f, 1f);
        tRt.anchorMax = new Vector2(1f, 1f);
        tRt.pivot = new Vector2(0.5f, 1f);
        tRt.anchoredPosition = new Vector2(0f, -6f);
        tRt.sizeDelta = new Vector2(-16f, 24f);
        castGaugeTitle = titleObj.AddComponent<TextMeshProUGUI>();
        castGaugeTitle.text = LocalizationManager.T("LỰC: 0%", "CAST: 0%");
        castGaugeTitle.fontSize = 14f;
        castGaugeTitle.enableAutoSizing = true;
        castGaugeTitle.fontSizeMin = 10f;
        castGaugeTitle.fontSizeMax = 14f;
        castGaugeTitle.textWrappingMode = TextWrappingModes.NoWrap;
        castGaugeTitle.fontStyle = FontStyles.Bold;
        castGaugeTitle.alignment = TextAlignmentOptions.Center;
        castGaugeTitle.color = paperDark;
        castGaugeTitle.raycastTarget = false;

        // Khung thanh 5 vùng màu
        GameObject barFrame = new GameObject("BarFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        barFrame.transform.SetParent(castGaugeRoot.transform, false);
        var bfRt = barFrame.GetComponent<RectTransform>();
        bfRt.anchorMin = new Vector2(0.5f, 0f);
        bfRt.anchorMax = new Vector2(0.5f, 0f);
        bfRt.pivot = new Vector2(0.5f, 0f);
        bfRt.anchoredPosition = new Vector2(0f, 10f);
        bfRt.sizeDelta = new Vector2(GAUGE_BAR_W, 20f);
        var bfImg = barFrame.GetComponent<Image>();
        bfImg.color = paperDark;
        bfImg.raycastTarget = false;
        var bfOl = barFrame.AddComponent<Outline>();
        bfOl.effectColor = paperDark;
        bfOl.effectDistance = new Vector2(2f, -2f);

        // Thanh hoàn toàn màu ĐỎ, chỉ có duy nhất 1 vùng Xanh Lá 5% tự di chuyển qua lại!
        AddGaugeZone(barFrame.transform, 0.00f, 1.00f, new Color(0.80f, 0.18f, 0.16f, 1f));
        GameObject greenObj = new GameObject("MovingGreenZone", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        greenObj.transform.SetParent(barFrame.transform, false);
        greenZoneRt = greenObj.GetComponent<RectTransform>();
        greenZoneRt.anchorMin = new Vector2(0.475f, 0f);
        greenZoneRt.anchorMax = new Vector2(0.525f, 1f);
        greenZoneRt.offsetMin = Vector2.zero;
        greenZoneRt.offsetMax = Vector2.zero;
        var gImg = greenObj.GetComponent<Image>();
        gImg.color = new Color(0.22f, 0.86f, 0.34f, 1f);
        gImg.raycastTarget = false;

        // Kim chỉ trắng nổi bật chạy qua lại
        GameObject ptrObj = new GameObject("Pointer", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        ptrObj.transform.SetParent(barFrame.transform, false);
        castPointerRt = ptrObj.GetComponent<RectTransform>();
        castPointerRt.anchorMin = new Vector2(0.5f, 0.5f);
        castPointerRt.anchorMax = new Vector2(0.5f, 0.5f);
        castPointerRt.pivot = new Vector2(0.5f, 0.5f);
        castPointerRt.sizeDelta = new Vector2(6f, 28f);
        var pImg = ptrObj.GetComponent<Image>();
        pImg.color = Color.white;
        pImg.raycastTarget = false;
        var pOl = ptrObj.AddComponent<Outline>();
        pOl.effectColor = paperDark;
        pOl.effectDistance = new Vector2(1.5f, -1.5f);

        castGaugeRoot.SetActive(false);

        // 3. Banner kết quả câu cá (chữ to rõ, hiện lần lượt 2 dòng, giữ lâu 3s không chồng chữ)
        catchBannerRoot = new GameObject("CatchNoticePanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        catchBannerRoot.transform.SetParent(fishCanvas.transform, false);
        var cbRt = catchBannerRoot.GetComponent<RectTransform>();
        cbRt.anchorMin = new Vector2(0.5f, 0.78f);
        cbRt.anchorMax = new Vector2(0.5f, 0.78f);
        cbRt.pivot = new Vector2(0.5f, 0.5f);
        cbRt.anchoredPosition = Vector2.zero;
        cbRt.sizeDelta = new Vector2(640f, 132f);
        var cbBg = catchBannerRoot.GetComponent<Image>();
        cbBg.color = new Color(0.10f, 0.08f, 0.06f, 0.88f);
        cbBg.raycastTarget = false;
        var cbOl = catchBannerRoot.AddComponent<Outline>();
        cbOl.effectColor = new Color(0.76f, 0.60f, 0.32f, 0.95f);
        cbOl.effectDistance = new Vector2(3f, -3f);
        catchBannerCg = catchBannerRoot.GetComponent<CanvasGroup>();
        catchBannerCg.blocksRaycasts = false;
        catchBannerCg.interactable = false;

        GameObject spTxtObj = new GameObject("SpeciesText", typeof(RectTransform), typeof(CanvasRenderer));
        spTxtObj.transform.SetParent(catchBannerRoot.transform, false);
        var spRt = spTxtObj.GetComponent<RectTransform>();
        spRt.anchorMin = new Vector2(0f, 0.48f);
        spRt.anchorMax = new Vector2(1f, 0.96f);
        spRt.offsetMin = new Vector2(18f, 0f);
        spRt.offsetMax = new Vector2(-18f, -4f);
        catchSpeciesText = spTxtObj.AddComponent<TextMeshProUGUI>();
        catchSpeciesText.fontSize = 36f;
        catchSpeciesText.fontStyle = FontStyles.Bold;
        catchSpeciesText.alignment = TextAlignmentOptions.Center;
        catchSpeciesText.textWrappingMode = TextWrappingModes.NoWrap;
        catchSpeciesText.raycastTarget = false;

        GameObject lootTxtObj = new GameObject("LootText", typeof(RectTransform), typeof(CanvasRenderer), typeof(CanvasGroup));
        lootTxtObj.transform.SetParent(catchBannerRoot.transform, false);
        var ltRt = lootTxtObj.GetComponent<RectTransform>();
        ltRt.anchorMin = new Vector2(0f, 0.04f);
        ltRt.anchorMax = new Vector2(1f, 0.48f);
        ltRt.offsetMin = new Vector2(18f, 4f);
        ltRt.offsetMax = new Vector2(-18f, 0f);
        catchLootCg = lootTxtObj.GetComponent<CanvasGroup>();
        catchLootCg.alpha = 0f;
        catchLootText = lootTxtObj.AddComponent<TextMeshProUGUI>();
        catchLootText.fontSize = 28f;
        catchLootText.fontStyle = FontStyles.Bold;
        catchLootText.color = new Color(0.98f, 0.95f, 0.84f, 1f);
        catchLootText.alignment = TextAlignmentOptions.Center;
        catchLootText.textWrappingMode = TextWrappingModes.NoWrap;
        catchLootText.raycastTarget = false;

        catchBannerRoot.SetActive(false);
    }

    private void ShowCatchBanner(string speciesLine, string lootLine, Color speciesColor)
    {
        if (catchBannerRoot == null || catchSpeciesText == null || catchLootText == null) return;
        catchSpeciesText.text = speciesLine;
        catchSpeciesText.color = speciesColor;
        catchLootText.text = lootLine;
        catchBannerElapsed = 0f;
        if (catchBannerCg != null) catchBannerCg.alpha = 1f;
        if (catchLootCg != null) catchLootCg.alpha = 0f;
        catchBannerRoot.SetActive(true);
    }

    private void UpdateCatchBanner(float dt)
    {
        if (catchBannerElapsed < 0f || catchBannerRoot == null) return;
        catchBannerElapsed += dt;

        // Hiện lần lượt dòng 2 (+1 vật phẩm) sau 0.65s để người chơi đọc kịp tên loài trước
        if (catchLootCg != null)
        {
            if (catchBannerElapsed < CATCH_LOOT_DELAY)
                catchLootCg.alpha = 0f;
            else
                catchLootCg.alpha = Mathf.Clamp01((catchBannerElapsed - CATCH_LOOT_DELAY) / 0.25f);
        }

        if (catchBannerElapsed >= CATCH_HOLD_DURATION)
        {
            float fadeT = (catchBannerElapsed - CATCH_HOLD_DURATION) / CATCH_FADE_DURATION;
            if (fadeT >= 1f)
            {
                catchBannerElapsed = -1f;
                catchBannerRoot.SetActive(false);
            }
            else if (catchBannerCg != null)
            {
                catchBannerCg.alpha = 1f - fadeT;
            }
        }
    }

    private static void AddGaugeZone(Transform barParent, float xMin, float xMax, Color col)
    {
        GameObject z = new GameObject("Zone", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        z.transform.SetParent(barParent, false);
        var rt = z.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(xMin, 0f);
        rt.anchorMax = new Vector2(xMax, 1f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var img = z.GetComponent<Image>();
        img.color = col;
        img.raycastTarget = false;
    }

    public void ApplyCustomControlLayout()
    {
        if (fishBtnRt == null) return;
        float posX = PlayerPrefs.GetFloat("Game_Controls_SurvivalFish_PosX", MobileControlsLayoutEditor.DEFAULT_SURVIVAL_FISH_X);
        float posY = PlayerPrefs.GetFloat("Game_Controls_SurvivalFish_PosY", MobileControlsLayoutEditor.DEFAULT_SURVIVAL_FISH_Y);
        userButtonScale = Mathf.Clamp(PlayerPrefs.GetFloat("Game_Controls_ButtonScale", 1.25f), 0.70f, 2.00f);
        float opacity = Mathf.Clamp(PlayerPrefs.GetFloat("Game_Controls_Opacity", 1.0f), 0.30f, 1.0f);

        fishBtnRt.anchoredPosition = new Vector2(posX, posY);
        fishBtnRt.localScale = Vector3.one * userButtonScale;
        if (fishBtnCg != null) fishBtnCg.alpha = opacity;
    }

    private void SetFishButtonVisible(bool visible)
    {
        if (fishBtnObj != null && fishBtnObj.activeSelf != visible)
            fishBtnObj.SetActive(visible);
    }

    private void UpdateButtonVisual(Sprite icon, Color bgCol, float scale)
    {
        if (fishBtnIconImg != null && icon != null && fishBtnIconImg.sprite != icon)
            fishBtnIconImg.sprite = icon;
        if (fishBtnBg != null) fishBtnBg.color = bgCol;
        if (fishBtnRt != null) fishBtnRt.localScale = Vector3.one * (userButtonScale * scale);
    }
}
