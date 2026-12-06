using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Cổng Chuyển Cảnh Trong Nhà / Ngoài Trời (2D RPG Indoor Door Portal)
/// - Gắn lên GameObject có Collider2D (isTrigger = true) ngay khung cửa.
/// - Khi Player bước vào: màn hình tối dần mượt (0.22s) -> dịch chuyển tức thì -> sáng lại (0.22s).
/// - Tự động điều chỉnh CameraFollow (tắt clamp biên ngoài trời khi vào phòng kín, bật lại khi ra ngoài)
///   và snap Camera ngay lập tức trong lúc màn hình đen để không bị giật/lia camera.
/// - Hoàn toàn không cần load scene mới -> giữ nguyên 100% trạng thái Sinh Tồn (lửa trại, ngày đêm, túi đồ).
/// </summary>
[RequireComponent(typeof(BoxCollider2D))]
public class SurvivalIndoorDoorPortal : MonoBehaviour
{
    [Header("Điểm Đích Khi Bước Qua Cửa")]
    [Tooltip("Transform điểm xuất hiện ở đầu bên kia (gán sẵn trong Hierarchy)")]
    [SerializeField] private Transform destinationPoint;

    [Tooltip("Đánh dấu TRUE nếu đi qua cửa này là VÀO TRONG NHÀ, FALSE nếu là RA NGOÀI TRỜI")]
    [SerializeField] private bool destinationIsIndoor = true;

    [Header("Giới Hạn Camera Phòng Trong Nhà (Khóa Sát Tường, Không Lộ Ngoài Map)")]
    [SerializeField] private bool useIndoorCameraBounds = false;
    [SerializeField] private Vector2 indoorBoundsMin = Vector2.zero;
    [SerializeField] private Vector2 indoorBoundsMax = Vector2.zero;

    [Header("Tên Khu Vực Hiển Thị (Song Ngữ VI / EN)")]
    [SerializeField] private string areaNameVi = "ĐỀN CỔ PHẾ TÍCH";
    [SerializeField] private string areaNameEn = "ANCIENT RUIN SANCTUARY";

    [Header("Minigame Phong Ấn Mở Cửa (Isle of Glass)")]
    [Tooltip("Bật để yêu cầu người chơi giải minigame Khảm Kính Cổ Ngữ mới mở được cửa")]
    [SerializeField] private bool requirePuzzleUnlock = false;

    [Tooltip("Tắt (mặc định) = mỗi lần đi qua đều phải giải 1 bài mới ngẫu nhiên; Bật = chỉ giải 1 lần vĩnh viễn")]
    [SerializeField] private bool unlockPermanently = false;

    [Tooltip("Mã định danh cửa (chỉ dùng nếu bật unlockPermanently)")]
    [SerializeField] private string doorId = "";

    [Tooltip("0 = 4x4 Cửa Vào (dễ hơn), 1 = 5x5 Ánh Sao Cửa Ra (khó hơn), 2 = 6x6 Đại Phong Ấn")]
    [SerializeField] private int puzzlePresetIndex = 0;

    [Header("Cấu Hình Chuyển Cảnh")]
    [SerializeField] private float fadeDuration = 0.22f;
    [SerializeField] private float holdBlackDuration = 0.08f;
    [SerializeField] private float retriggerCooldown = 1.0f;

    public static bool IsPlayerIndoors { get; private set; }
    public static bool IsPlayerInHouseInterior { get; private set; }

    /// <summary>Đồng bộ tức thì (cùng frame, KHÔNG chờ yield) khi Load Save hoặc Dịch Chuyển thẳng vào Phòng Nội Thất nhà người chơi.</summary>
    public static void EnterPlayerHouseInteriorImmediate(Vector2 playerPos, Vector2 boundsMin, Vector2 boundsMax)
    {
        IsPlayerIndoors = true;
        IsPlayerInHouseInterior = true;

        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            if (!hasSavedOutdoorBg)
            {
                savedOutdoorBgColor = mainCam.backgroundColor;
                hasSavedOutdoorBg = true;
            }
            mainCam.backgroundColor = new Color(0.05f, 0.05f, 0.07f, 1f);
        }

        if (CameraFollow.Instance != null)
        {
            CameraFollow.Instance.SetMapBounds(boundsMin, boundsMax);
            Vector3 camPos = CameraFollow.Instance.transform.position;
            CameraFollow.Instance.transform.position = CameraFollow.Instance.ClampPositionToBounds(new Vector3(playerPos.x, playerPos.y, camPos.z));
        }
    }

    /// <summary>Thoát tức thì trạng thái Phòng Nội Thất khi người chơi dịch chuyển từ trong nhà ra ngoài bản đồ.</summary>
    public static void ExitPlayerHouseInteriorImmediate(Vector2 outdoorPos)
    {
        IsPlayerIndoors = false;
        IsPlayerInHouseInterior = false;

        Camera mainCam = Camera.main;
        if (mainCam != null && hasSavedOutdoorBg)
            mainCam.backgroundColor = savedOutdoorBgColor;

        if (CameraFollow.Instance != null)
        {
            CameraFollow.Instance.AutoDetectMapBounds();
            Vector3 camPos = CameraFollow.Instance.transform.position;
            CameraFollow.Instance.transform.position = CameraFollow.Instance.ClampPositionToBounds(new Vector3(outdoorPos.x, outdoorPos.y, camPos.z));
        }
    }
    private static bool isTransitioning = false;
    private static float globalCooldownUntil = 0f;
    private bool isPlayerHousePortal = false;

    // UI Fade Overlay dùng chung cho mọi cửa (tạo 1 lần duy nhất, 0 rác bộ nhớ)
    private static Canvas fadeCanvas;
    private static Image fadeImage;
    private static TextMeshProUGUI bannerText;
    private static CanvasGroup bannerGroup;

    private static Color savedOutdoorBgColor = new Color(0.47f, 0.58f, 0.27f, 1f);
    private static bool hasSavedOutdoorBg = false;

    // Khóa chiến đấu (khi chưa diệt hết quái & Boss trong hang -> chặn giải mã ra ngoài!)
    private bool isCombatLocked = false;
    private string combatLockMsgVi = "Hạ gục hết quái & Boss mới được giải mã ra ngoài!";
    private string combatLockMsgEn = "Defeat all monsters & the Boss to unlock the exit!";
    private float nextLockPopupTime = 0f;

    public static void ForceRestoreOutdoorCamera(Vector3 targetWorldPos)
    {
        IsPlayerIndoors = false;
        IsPlayerInHouseInterior = false;

        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            mainCam.backgroundColor = hasSavedOutdoorBg ? savedOutdoorBgColor : new Color(0.47f, 0.58f, 0.27f, 1f);
        }

        if (CameraFollow.Instance != null)
        {
            CameraFollow.Instance.AutoDetectMapBounds();
            Vector3 camPos = CameraFollow.Instance.transform.position;
            CameraFollow.Instance.transform.position = CameraFollow.Instance.ClampPositionToBounds(new Vector3(targetWorldPos.x, targetWorldPos.y, camPos.z));
        }
        else if (mainCam != null)
        {
            Vector3 camPos = mainCam.transform.position;
            mainCam.transform.position = new Vector3(targetWorldPos.x, targetWorldPos.y, camPos.z);
        }
    }

    /// <summary>
    /// Quét điểm đáp an toàn chống kẹt tường tuyệt đối khi dịch chuyển qua cổng.
    /// </summary>
    public static Vector3 FindSafeTeleportLanding(Vector3 desiredPos)
    {
        if (IsLandingSpotClear(desiredPos)) return desiredPos;

        for (float r = 0.4f; r <= 2.4f; r += 0.4f)
        {
            for (int deg = 0; deg < 360; deg += 45)
            {
                float rad = deg * Mathf.Deg2Rad;
                Vector3 cand = desiredPos + new Vector3(Mathf.Cos(rad) * r, Mathf.Sin(rad) * r, 0f);
                if (IsLandingSpotClear(cand)) return cand;
            }
        }
        return desiredPos;
    }

    private static bool IsLandingSpotClear(Vector3 pos)
    {
        Collider2D[] hits = Physics2D.OverlapCircleAll(pos, 0.42f);
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i] == null || hits[i].isTrigger) continue;
            if (hits[i].CompareTag("Player") || hits[i].CompareTag("Enemy")) continue;
            return false;
        }
        return true;
    }

    public void SetCombatLocked(bool locked, string msgVi = null, string msgEn = null)
    {
        isCombatLocked = locked;
        if (!string.IsNullOrEmpty(msgVi)) combatLockMsgVi = msgVi;
        if (!string.IsNullOrEmpty(msgEn)) combatLockMsgEn = msgEn;
    }

    public void Configure(Transform destination, bool isIndoor, string nameVi, string nameEn)
    {
        destinationPoint = destination;
        destinationIsIndoor = isIndoor;
        areaNameVi = nameVi;
        areaNameEn = nameEn;
    }

    public void ConfigureForPlayerHouse(Transform destination, bool isIndoor, string nameVi, string nameEn, Vector2 boundsMin, Vector2 boundsMax)
    {
        destinationPoint = destination;
        destinationIsIndoor = isIndoor;
        areaNameVi = nameVi;
        areaNameEn = nameEn;
        useIndoorCameraBounds = isIndoor;
        indoorBoundsMin = boundsMin;
        indoorBoundsMax = boundsMax;
        isPlayerHousePortal = true;
        requirePuzzleUnlock = false;
    }

    private void Reset()
    {
        var col = GetComponent<BoxCollider2D>();
        if (col != null)
        {
            col.isTrigger = true;
            col.size = new Vector2(1.4f, 0.9f);
        }
    }

    private void Start()
    {
        // Nếu người chơi vừa thoát game/Play Mode khi đang ở TRONG HANG rồi vào lại:
        // SurvivalWorldSaveManager sẽ đặt Player lại trong hang, ta phải đồng bộ lại CameraFollow sang biên phòng hang
        // để Camera không bị kẹt ở mép bản đồ ngoài trời!
        if (destinationIsIndoor && useIndoorCameraBounds)
        {
            StartCoroutine(SyncCameraIfLoadedIndoors());
        }
    }

    private IEnumerator SyncCameraIfLoadedIndoors()
    {
        // Đợi 1 frame để SurvivalWorldSaveManager.Start() và CameraFollow.Start() chạy xong hoàn toàn
        yield return null;

        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null) yield break;

        Vector3 pos = p.transform.position;
        bool insideThisRoom = pos.x >= indoorBoundsMin.x && pos.x <= indoorBoundsMax.x
                           && pos.y >= indoorBoundsMin.y && pos.y <= indoorBoundsMax.y;
        if (!insideThisRoom) yield break;

        IsPlayerIndoors = true;
        IsPlayerInHouseInterior = isPlayerHousePortal;

        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            if (!hasSavedOutdoorBg)
            {
                savedOutdoorBgColor = mainCam.backgroundColor;
                hasSavedOutdoorBg = true;
            }
            mainCam.backgroundColor = new Color(0.05f, 0.05f, 0.07f, 1f);
        }

        if (CameraFollow.Instance != null)
        {
            CameraFollow.Instance.SetMapBounds(indoorBoundsMin, indoorBoundsMax);
            Vector3 camPos = CameraFollow.Instance.transform.position;
            CameraFollow.Instance.transform.position = CameraFollow.Instance.ClampPositionToBounds(new Vector3(pos.x, pos.y, camPos.z));
        }

        if (!isPlayerHousePortal)
            CaveDungeonWaveController.NotifyPlayerEnteredCave();
    }

    private void OnTriggerStay2D(Collider2D other)
    {
        if (isPlayerHousePortal) OnTriggerEnter2D(other);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (isTransitioning) return;
        if (Time.unscaledTime < globalCooldownUntil) return;
        if (destinationPoint == null) return;

        // Nhận diện Player chuẩn xác (Tag "Player" hoặc component PlayerController)
        Transform playerTransform = null;
        if (other.CompareTag("Player"))
        {
            playerTransform = other.transform;
        }
        else
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc != null) playerTransform = pc.transform;
        }

        if (playerTransform == null) return;
        if (SurvivalRuneMosaicPuzzleUI.IsOpen) return;

        // Nếu cửa đang bị phong ấn chiến đấu (chưa diệt hết quái + Boss trong hang) -> báo rõ & không cho mở!
        if (isCombatLocked)
        {
            if (Time.unscaledTime >= nextLockPopupTime)
            {
                nextLockPopupTime = Time.unscaledTime + 1.8f;
                DamagePopup.CreateText(playerTransform.position + new Vector3(0f, 1.5f, 0f),
                    LocalizationManager.T(combatLockMsgVi, combatLockMsgEn),
                    new Color(1f, 0.42f, 0.38f));
            }
            return;
        }

        // Nếu cửa có phong ấn -> mở 1 bài Minigame Khảm Kính mới mỗi lần đi qua (trừ khi bật unlockPermanently và đã giải)
        bool alreadyUnlocked = unlockPermanently && !string.IsNullOrEmpty(doorId) && SurvivalWorldSaveManager.IsDoorUnlocked(doorId);
        if (requirePuzzleUnlock && !alreadyUnlocked)
        {
            Rigidbody2D rb = playerTransform.GetComponent<Rigidbody2D>();
            if (rb != null) rb.linearVelocity = Vector2.zero;

            var puzzleUI = SurvivalRuneMosaicPuzzleUI.EnsureInstance();
            puzzleUI.OpenPuzzle(
                puzzlePresetIndex,
                onSolved: () =>
                {
                    if (unlockPermanently && !string.IsNullOrEmpty(doorId))
                        SurvivalWorldSaveManager.MarkDoorUnlocked(doorId);

                    if (this != null && playerTransform != null)
                    {
                        StartCoroutine(TransitionRoutine(playerTransform));
                    }
                },
                onClosed: () =>
                {
                    globalCooldownUntil = Time.unscaledTime + 1.5f;
                }
            );
            return;
        }

        StartCoroutine(TransitionRoutine(playerTransform));
    }

    private IEnumerator TransitionRoutine(Transform player)
    {
        isTransitioning = true;
        EnsureFadeUI();

        Rigidbody2D rb = player.GetComponent<Rigidbody2D>();
        if (rb != null) rb.linearVelocity = Vector2.zero;

        // 1. Fade to Black
        yield return FadeAlpha(0f, 1f, fadeDuration);

        // 2. Teleport Player tới điểm đáp AN TOÀN (chống kẹt tường tuyệt đối) + đồng bộ Camera
        Vector3 destPos = FindSafeTeleportLanding(destinationPoint.position);
        destPos.z = player.position.z;
        player.position = destPos;
        if (rb != null) rb.linearVelocity = Vector2.zero;

        IsPlayerIndoors = destinationIsIndoor;
        IsPlayerInHouseInterior = destinationIsIndoor && isPlayerHousePortal;

        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            if (destinationIsIndoor)
            {
                if (!hasSavedOutdoorBg)
                {
                    savedOutdoorBgColor = mainCam.backgroundColor;
                    hasSavedOutdoorBg = true;
                }
                mainCam.backgroundColor = new Color(0.05f, 0.05f, 0.07f, 1f);
            }
            else if (hasSavedOutdoorBg)
            {
                mainCam.backgroundColor = savedOutdoorBgColor;
            }
        }

        if (CameraFollow.Instance != null)
        {
            if (destinationIsIndoor && useIndoorCameraBounds)
            {
                // Khóa chặt khung nhìn Camera sát đúng tường cuối của phòng trong hang (như chế độ Story)
                CameraFollow.Instance.SetMapBounds(indoorBoundsMin, indoorBoundsMax);
            }
            else if (!destinationIsIndoor)
            {
                // Khôi phục biên bản đồ ngoài trời chuẩn xác
                CameraFollow.Instance.AutoDetectMapBounds();
            }
            else
            {
                CameraFollow.Instance.EnableBoundsClamp = false;
            }

            Vector3 camPos = CameraFollow.Instance.transform.position;
            Vector3 snapped = CameraFollow.Instance.ClampPositionToBounds(new Vector3(destPos.x, destPos.y, camPos.z));
            CameraFollow.Instance.transform.position = snapped;
        }
        else if (mainCam != null)
        {
            Vector3 camPos = mainCam.transform.position;
            mainCam.transform.position = new Vector3(destPos.x, destPos.y, camPos.z);
        }

        // Cập nhật Sorting Order ngay sau khi dịch chuyển
        var ads = player.GetComponent<AutoDepthSort>();
        if (ads != null) ads.UpdateOrder();

        if (holdBlackDuration > 0f)
            yield return new WaitForSecondsRealtime(holdBlackDuration);

        // 3. Fade Back In
        yield return FadeAlpha(1f, 0f, fadeDuration);

        globalCooldownUntil = Time.unscaledTime + retriggerCooldown;
        isTransitioning = false;

        // 4. Hiện tên khu vực nhẹ nhàng ở phía trên màn hình
        if (!string.IsNullOrEmpty(areaNameVi) || !string.IsNullOrEmpty(areaNameEn))
        {
            string title = LocalizationManager.T(areaNameVi, areaNameEn);
            StartCoroutine(ShowAreaBannerRoutine(title));
        }

        // 5. Nếu vừa bước vào Hang -> kích hoạt ngay chuỗi 4 đợt quái + Boss Mecha-Stone Golem!
        if (destinationIsIndoor)
        {
            if (!isPlayerHousePortal)
            CaveDungeonWaveController.NotifyPlayerEnteredCave();
        }
    }

    private static IEnumerator FadeAlpha(float from, float to, float duration)
    {
        if (fadeImage == null) yield break;
        fadeImage.gameObject.SetActive(true);
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            float a = Mathf.Lerp(from, to, Mathf.Clamp01(t / Mathf.Max(0.01f, duration)));
            fadeImage.color = new Color(0f, 0f, 0f, a);
            yield return null;
        }
        fadeImage.color = new Color(0f, 0f, 0f, to);
        if (to <= 0.001f) fadeImage.gameObject.SetActive(false);
    }

    private static IEnumerator ShowAreaBannerRoutine(string title)
    {
        if (bannerText == null || bannerGroup == null) yield break;
        bannerText.text = title;
        bannerGroup.gameObject.SetActive(true);

        float t = 0f;
        while (t < 0.3f)
        {
            t += Time.unscaledDeltaTime;
            bannerGroup.alpha = Mathf.Clamp01(t / 0.3f);
            yield return null;
        }
        bannerGroup.alpha = 1f;
        yield return new WaitForSecondsRealtime(1.6f);

        t = 0f;
        while (t < 0.45f)
        {
            t += Time.unscaledDeltaTime;
            bannerGroup.alpha = 1f - Mathf.Clamp01(t / 0.45f);
            yield return null;
        }
        bannerGroup.alpha = 0f;
        bannerGroup.gameObject.SetActive(false);
    }

    private static void EnsureFadeUI()
    {
        if (fadeCanvas != null && fadeImage != null) return;

        GameObject canvasGo = new GameObject("SurvivalDoorFade_Canvas");
        fadeCanvas = canvasGo.AddComponent<Canvas>();
        fadeCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        fadeCanvas.sortingOrder = 200;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        // Fullscreen black fade
        GameObject imgGo = new GameObject("FadeOverlay");
        imgGo.transform.SetParent(canvasGo.transform, false);
        fadeImage = imgGo.AddComponent<Image>();
        fadeImage.color = new Color(0f, 0f, 0f, 0f);
        fadeImage.raycastTarget = false;
        var rt = fadeImage.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        imgGo.SetActive(false);

        // Area Name Banner
        GameObject bannerGo = new GameObject("AreaBanner");
        bannerGo.transform.SetParent(canvasGo.transform, false);
        bannerGroup = bannerGo.AddComponent<CanvasGroup>();
        bannerGroup.alpha = 0f;
        bannerGroup.blocksRaycasts = false;
        var brt = bannerGo.AddComponent<RectTransform>();
        brt.anchorMin = new Vector2(0.5f, 0.84f);
        brt.anchorMax = new Vector2(0.5f, 0.84f);
        brt.sizeDelta = new Vector2(680f, 64f);

        var bgImg = bannerGo.AddComponent<Image>();
        bgImg.color = new Color(0.06f, 0.05f, 0.08f, 0.72f);
        bgImg.raycastTarget = false;

        GameObject txtGo = new GameObject("Title");
        txtGo.transform.SetParent(bannerGo.transform, false);
        bannerText = txtGo.AddComponent<TextMeshProUGUI>();
        bannerText.alignment = TextAlignmentOptions.Center;
        bannerText.fontSize = 32;
        bannerText.color = new Color(0.96f, 0.89f, 0.72f, 1f);
        bannerText.raycastTarget = false;
        var trt = bannerText.rectTransform;
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = Vector2.zero;

        bannerGo.SetActive(false);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = destinationIsIndoor ? new Color(0.25f, 0.85f, 1f, 0.55f) : new Color(0.35f, 1f, 0.45f, 0.55f);
        var col = GetComponent<BoxCollider2D>();
        Vector3 size = col != null ? new Vector3(col.size.x, col.size.y, 0.1f) : new Vector3(1.4f, 0.9f, 0.1f);
        Vector3 center = col != null ? transform.TransformPoint(col.offset) : transform.position;
        Gizmos.DrawCube(center, size);

        if (destinationPoint != null)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(center, destinationPoint.position);
            Gizmos.DrawWireSphere(destinationPoint.position, 0.35f);
        }
    }
}
