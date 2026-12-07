using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using System.Collections.Generic;

/// <summary>
/// Hệ thống Bản Đồ Toàn Màn Hình Hiện Đại (Modern Fullscreen Map & Tactical Overview).
/// Thiết kế chuẩn Action RPG Dark Fantasy (Hades, Diablo, Dead Cells):
/// - Sơ đồ phòng & Sương mù khám phá (Fog of War)
/// - Radar thời gian thực: Quái thường & Boss (Chấm Đỏ), Player (Mũi tên Xanh Ngọc), Đài Thần Bí (Vàng Kim), Rương (Cam Vàng), Cổng (Lam Ngọc)
/// - Hỗ trợ Kéo lia bản đồ (Drag/Pan), Thu phóng (Zoom), Căn giữa (Focus Player)
/// - Bảng Thống Kê Tiến Độ Khám Phá & Gợi Ý Nâng Cấp Chiến Thuật
/// </summary>
public class FullscreenMapUI : MonoBehaviour, IDragHandler, IBeginDragHandler, IPointerClickHandler
{
    public static FullscreenMapUI Instance { get; private set; }

    [Header("State")]
    private bool isOpen = false;
    public bool IsOpen => isOpen;

    [Header("UI Hierarchy")]
    private CanvasGroup canvasGroup;
    private RectTransform rootRt;
    private RectTransform mapViewportRt;
    private RectTransform mapContentRt;
    private RectTransform roomsContainerRt;
    private RectTransform markersContainerRt;

    // Panels
    private TextMeshProUGUI titleText;
    private TextMeshProUGUI subtitleText;
    private TextMeshProUGUI statsText;
    private TextMeshProUGUI hintText;
    private Button btnOpenShrine;
    private TextMeshProUGUI zoomLevelText;

    // Player Marker
    private RectTransform playerMarkerRt;
    private Image playerMarkerImg;

    // Zoom & Pan mượt mà (Google-Maps style: hỗ trợ cả New Input System Touchscreen lẫn Legacy Input trên Android!)
    private float currentZoom = 1.0f;
    private float targetZoom = 1.0f;
    private const float MIN_ZOOM = 0.45f;
    private const float MAX_ZOOM = 3.2f;
    private bool isPinching = false;
    private float prevPinchDist = 0f;
    private Vector2 prevPinchMid = Vector2.zero;
    private float pinchSuppressUntil = 0f;
    private Canvas cachedMapCanvas;
    private const float MAP_SCALE = 12f; // 1 mét trong game = 12 pixel trên Map Content

    // Entity Markers Pool
    private List<GameObject> activeMarkers = new List<GameObject>();
    private Queue<GameObject> markerPool = new Queue<GameObject>();

    // Teammate Markers Pool
    private List<GameObject> activeTeammateMarkers = new List<GameObject>();
    private Queue<GameObject> teammateMarkerPool = new Queue<GameObject>();

    // Room Visuals Cache
    private List<GameObject> roomVisuals = new List<GameObject>();

    // Tracking
    private Transform playerTransform;
    private float updateTimer = 0f;

    // Mobile-First Survival Teleport UI (CHỈ kích hoạt trong Chế Độ Sinh Tồn, 0% đụng Story Mode!)
    private GameObject storyStatsPanelObj;
    private GameObject storyHintPanelObj;
    private GameObject survivalQuickWpBar;
    private GameObject survivalCampWpBtnObj;
    private TextMeshProUGUI wpHomeBtnTxt;
    private TextMeshProUGUI wpBossBtnTxt;
    private TextMeshProUGUI wpCampBtnTxt;
    private GameObject survivalTeleConfirmBar;
    private TextMeshProUGUI survivalTeleTargetTxt;
    private TextMeshProUGUI survivalTeleGoBtnTxt;
    private TextMeshProUGUI survivalTeleCancelBtnTxt;
    private RectTransform survivalTargetPinRt;
    private Vector2 pendingTeleWorldPos;
    private bool hasPendingTeleTarget = false;
    private Vector2 dragStartScreenPos;

    // Procedural Sprites
    private static Sprite circleFillSprite;
    private static Sprite diamondFillSprite;
    private static Sprite arrowFillSprite;
    private static Sprite skullSprite;
    private static Sprite chestSprite;
    private static Sprite shrineSprite;
    private static Sprite portalSprite;
    private static Sprite squareBorderSprite;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        EnsureProceduralSprites();
    }

    void Start()
    {
        FindPlayer();
    }

    void Update()
    {
        // Phím tắt M, Tab hoặc ESC để đóng/mở bản đồ
        if (Input.GetKeyDown(KeyCode.M) || Input.GetKeyDown(KeyCode.Tab))
        {
            ToggleMap();
        }
        else if (isOpen && Input.GetKeyDown(KeyCode.Escape))
        {
            CloseMap();
        }

        if (!isOpen) return;

        float unscaledDt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

        // 1. Cuộn chuột trên PC (hỗ trợ cả New Input System & Legacy Input)
        float scroll = 0f;
#if ENABLE_INPUT_SYSTEM
        if (UnityEngine.InputSystem.Mouse.current != null)
            scroll = UnityEngine.InputSystem.Mouse.current.scroll.ReadValue().y / 120f;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Mathf.Abs(scroll) < 0.001f)
            scroll = Input.GetAxis("Mouse ScrollWheel") * 10f;
#endif
        if (Mathf.Abs(scroll) > 0.01f)
        {
            targetZoom = Mathf.Clamp(targetZoom * Mathf.Pow(1.18f, scroll), MIN_ZOOM, MAX_ZOOM);
        }

        // 2. Cử chỉ chụm/mở 2 ngón tay (Pinch-to-Zoom) chuẩn Android trên cả New Input System lẫn Legacy Input!
        if (TryGetTwoActiveTouches(out Vector2 p0, out Vector2 p1))
        {
            float curDist = Vector2.Distance(p0, p1);
            Vector2 curMid = (p0 + p1) * 0.5f;

            if (!isPinching)
            {
                isPinching = true;
                prevPinchDist = Mathf.Max(12f, curDist);
                prevPinchMid = curMid;
            }
            else if (curDist > 12f && prevPinchDist > 12f)
            {
                float ratio = curDist / prevPinchDist;
                float prevTarget = targetZoom;
                targetZoom = Mathf.Clamp(targetZoom * ratio, MIN_ZOOM, MAX_ZOOM);

                // Kéo lia mượt theo tâm 2 ngón tay & giữ điểm giữa 2 ngón cố định trên bản đồ (chuẩn Google Maps!)
                if (mapContentRt != null)
                {
                    if (cachedMapCanvas == null) cachedMapCanvas = GetComponentInParent<Canvas>();
                    float sf = (cachedMapCanvas != null && cachedMapCanvas.scaleFactor > 0.01f) ? cachedMapCanvas.scaleFactor : 1f;
                    Vector2 midDelta = (curMid - prevPinchMid) / sf;
                    mapContentRt.anchoredPosition += midDelta;

                    if (mapViewportRt != null && Mathf.Abs(targetZoom - prevTarget) > 0.0005f)
                    {
                        RectTransformUtility.ScreenPointToLocalPointInRectangle(mapViewportRt, curMid, null, out Vector2 vpLocal);
                        float scaleRatio = targetZoom / Mathf.Max(0.01f, prevTarget);
                        mapContentRt.anchoredPosition = vpLocal + (mapContentRt.anchoredPosition - vpLocal) * scaleRatio;
                    }
                }
                prevPinchDist = curDist;
                prevPinchMid = curMid;
            }
            pinchSuppressUntil = Time.unscaledTime + 0.16f;
        }
        else if (isPinching)
        {
            isPinching = false;
            pinchSuppressUntil = Time.unscaledTime + 0.16f;
        }

        // 3. Nội suy mượt cấp số mũ (không khựng giật khi zoom trên điện thoại!)
        if (Mathf.Abs(currentZoom - targetZoom) > 0.0008f)
        {
            float prevZ = currentZoom;
            currentZoom = Mathf.Lerp(currentZoom, targetZoom, 1f - Mathf.Exp(-20f * unscaledDt));
            if (Mathf.Abs(currentZoom - targetZoom) < 0.001f) currentZoom = targetZoom;

            if (mapContentRt != null)
            {
                // Nếu zoom từ chuột/nút (không phải pinch) -> giữ tâm màn hình cố định khi phóng to/thu nhỏ
                if (!isPinching && prevZ > 0.01f)
                    mapContentRt.anchoredPosition *= (currentZoom / prevZ);
                mapContentRt.localScale = Vector3.one * currentZoom;
            }
            if (zoomLevelText != null)
                zoomLevelText.text = $"{Mathf.RoundToInt(currentZoom * 100f)}%";
        }

        // Cập nhật vị trí các chấm thực thể thời gian thực
        updateTimer += Time.unscaledDeltaTime;
        if (updateTimer >= 0.04f)
        {
            updateTimer = 0f;
            UpdateRealtimeEntities();
            UpdateStatsAndHints();
        }
    }

    private static bool TryGetTwoActiveTouches(out Vector2 pos0, out Vector2 pos1)
    {
        pos0 = Vector2.zero;
        pos1 = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
        var ts = UnityEngine.InputSystem.Touchscreen.current;
        if (ts != null)
        {
            int found = 0;
            var touches = ts.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                var t = touches[i];
                if (!t.press.isPressed) continue;
                if (found == 0) pos0 = t.position.ReadValue();
                else if (found == 1)
                {
                    pos1 = t.position.ReadValue();
                    return true;
                }
                found++;
            }
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.touchCount >= 2)
        {
            pos0 = Input.GetTouch(0).position;
            pos1 = Input.GetTouch(1).position;
            return true;
        }
#endif
        return false;
    }

    private void FindPlayer()
    {
        var pc = Object.FindAnyObjectByType<PlayerController>();
        if (pc != null) playerTransform = pc.transform;
    }

    public void ToggleMap()
    {
        if (isOpen) CloseMap();
        else OpenMap();
    }

    public void OpenMap()
    {
        isOpen = true;
        GameAutoBootstrap.SetGameplayHUDVisible(false); // Ẩn hoàn toàn Avatar HUD & HealthBar để Bản Đồ Toàn Cảnh độc tôn, không bị che tiêu đề
        FindPlayer();
        EnsureUIConstructed();

        // Nâng sorting layer lên mức ưu tiên cao nhất
        var c = GetComponent<Canvas>();
        if (c == null) c = gameObject.AddComponent<Canvas>();
        c.overrideSorting = true;
        c.sortingOrder = 9999;
        var ray = GetComponent<GraphicRaycaster>();
        if (ray == null) gameObject.AddComponent<GraphicRaycaster>();

        gameObject.SetActive(true);
        transform.SetAsLastSibling();

        if (canvasGroup != null)
        {
            canvasGroup.alpha = 1f;
            canvasGroup.interactable = true;
            canvasGroup.blocksRaycasts = true;
        }

        // Tạm dừng/Làm chậm nhẹ để người chơi quan sát an toàn
        bool isMulti = PvPMatchManager.IsCoopModeActive || PvPMatchManager.IsPvPModeActive || (PvPNetworkManager.Instance != null && PvPNetworkManager.Instance.IsRunning);
        if (!isMulti) Time.timeScale = 0.05f;
        else Time.timeScale = 1.0f;

        string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (titleText != null)
        {
            if (sceneName.Contains("Map2") || sceneName.Contains("Valley"))
                titleText.text = $"<b>{LocalizationManager.T("TÀN TÍCH THUNG LŨNG", "VALLEY OF THE ANCIENTS")}</b>";
            else if (sceneName.Contains("Map3") || sceneName.Contains("Forgotten"))
                titleText.text = $"<b>{LocalizationManager.T("KÝ ỨC BỊ LÃNG QUÊN", "FORGOTTEN MEMORIES")}</b>";
            else if (sceneName.Contains("Map4") || sceneName.Contains("Crimson") || sceneName.Contains("Survival"))
                titleText.text = $"<b>{LocalizationManager.T("SINH TỒN KHÁM PHÁ", "EXPLORATION SURVIVAL")}</b>";
            else
                titleText.text = $"<b>{LocalizationManager.T("PHẾ TÍCH NGẬP NƯỚC", "SUNKEN SEPULCHER")}</b>";
        }
        if (subtitleText != null)
        {
            subtitleText.text = LocalizationManager.T("BẢN ĐỒ TÁC CHIẾN TOÀN CẢNH | TÀN TÍCH CỔ ĐẠI", "TACTICAL OVERVIEW MAP | ANCIENT RUINS");
        }

        // Xây dựng lại layout phòng
        BuildRoomLayout();

        // Căn giữa vào vị trí nhân vật
        FocusOnPlayer();

        // Cập nhật thực thể ngay lập tức
        UpdateRealtimeEntities();
        UpdateStatsAndHints();
        RefreshSurvivalTeleportBar();

        SoundManager.EnsureInstance()?.PlayMenuHover();
    }

    public void CloseMap()
    {
        isOpen = false;
        if (canvasGroup != null)
        {
            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }
        gameObject.SetActive(false);

        // Khôi phục hiển thị đầy đủ Gameplay HUD (Avatar, HealthBar, Minimap, JoyStick)
        GameAutoBootstrap.SetGameplayHUDVisible(true);

        // Khôi phục tốc độ game
        Time.timeScale = 1.0f;

        SoundManager.EnsureInstance()?.PlayButtonClick();
    }

    public void RefreshMap()
    {
        if (isOpen)
        {
            BuildRoomLayout();
            UpdateRealtimeEntities();
            UpdateStatsAndHints();
        }
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (isPinching || Time.unscaledTime < pinchSuppressUntil) return;
        dragStartScreenPos = eventData.position;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (mapContentRt == null || isPinching || Time.unscaledTime < pinchSuppressUntil) return;
        // Chia theo canvas.scaleFactor để tốc độ kéo lia khớp 1:1 với ngón tay trên mọi độ phân giải điện thoại!
        if (cachedMapCanvas == null) cachedMapCanvas = GetComponentInParent<Canvas>();
        float sf = (cachedMapCanvas != null && cachedMapCanvas.scaleFactor > 0.01f) ? cachedMapCanvas.scaleFactor : 1f;
        mapContentRt.anchoredPosition += eventData.delta / sf;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        // Chạm 1 ngón vào bất kỳ đâu trên bản đồ Sinh Tồn -> chọn điểm Dịch Chuyển (bỏ qua nếu vừa kéo lia hoặc vừa pinch!)
        if (!isOpen || !SurvivalWorldSaveManager.IsSurvivalScene() || mapContentRt == null) return;
        if (isPinching || Time.unscaledTime < pinchSuppressUntil) return;
        if (eventData.dragging || Vector2.Distance(eventData.pressPosition, eventData.position) > 16f) return;
        if (mapViewportRt != null && !RectTransformUtility.RectangleContainsScreenPoint(mapViewportRt, eventData.position, eventData.pressEventCamera)) return;

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(mapContentRt, eventData.position, eventData.pressEventCamera, out Vector2 localPt))
        {
            Vector2 worldPos = localPt / MAP_SCALE;
            SelectTeleportTarget(worldPos, LocalizationManager.T(
                $"ĐIỂM ĐÃ CHỌN ({Mathf.RoundToInt(worldPos.x)}, {Mathf.RoundToInt(worldPos.y)})",
                $"TARGET ({Mathf.RoundToInt(worldPos.x)}, {Mathf.RoundToInt(worldPos.y)})"), false);
        }
    }

    public void AdjustZoom(float delta)
    {
        targetZoom = Mathf.Clamp(targetZoom + delta, MIN_ZOOM, MAX_ZOOM);
        currentZoom = targetZoom;
        if (mapContentRt != null)
        {
            mapContentRt.localScale = Vector3.one * currentZoom;
        }
        if (zoomLevelText != null)
        {
            zoomLevelText.text = $"{Mathf.RoundToInt(currentZoom * 100f)}%";
        }
    }

    public void FocusOnPlayer()
    {
        if (playerTransform == null) FindPlayer();
        if (mapContentRt == null) return;

        if (playerTransform != null)
        {
            Vector2 pPos = new Vector2(playerTransform.position.x, playerTransform.position.y);
            mapContentRt.anchoredPosition = -pPos * MAP_SCALE * currentZoom;
        }
        else
        {
            mapContentRt.anchoredPosition = Vector2.zero;
        }
    }

    private void BuildRoomLayout()
    {
        foreach (var r in roomVisuals)
        {
            if (r != null) Destroy(r);
        }
        roomVisuals.Clear();

        if (roomsContainerRt == null) return;

        // 0. ĐỒNG BỘ 100% ĐỊA HÌNH THỰC TẾ TỪ TILEMAP (GIỐNG HỆT MINIMAP RADAR)
        Vector2 terrOrigin, terrSize;
        Sprite terrSprite = MinimapHUD.GetOrBuildTerrainSprite(out terrOrigin, out terrSize);
        if (terrSprite != null && terrSize.x > 0 && terrSize.y > 0)
        {
            GameObject terrObj = new GameObject("RealtimeTerrainGraphic", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            terrObj.layer = 5;
            terrObj.transform.SetParent(roomsContainerRt, false);

            RectTransform tRt = terrObj.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0.5f, 0.5f);
            tRt.anchorMax = new Vector2(0.5f, 0.5f);
            tRt.pivot = new Vector2(0f, 0f); // Pivot góc dưới trái tại minX, minY
            tRt.anchoredPosition = terrOrigin * MAP_SCALE;
            tRt.sizeDelta = terrSize * MAP_SCALE;

            Image tImg = terrObj.GetComponent<Image>();
            tImg.sprite = terrSprite;
            tImg.type = Image.Type.Simple;
            tImg.color = Color.white;

            roomVisuals.Add(terrObj);
        }

        // 0B. Trong Chế Độ Sinh Tồn: Vẽ các Điểm Đánh Dấu Quan Trọng (Nhà, Đấu Trường Boss Đá, Lửa Trại, Bàn Chế Tạo)!
        if (SurvivalWorldSaveManager.IsSurvivalScene())
        {
            Vector2 homePinPos = (SurvivalBuildingGrid.Instance != null && SurvivalBuildingGrid.Instance.TryGetBedSpawn(out Vector3 bedPin))
                ? (Vector2)bedPin
                : Vector2.zero;
            CreateSurvivalMapPin(homePinPos, LocalizationManager.T("NHÀ", "HOME"), new Color(0.28f, 0.90f, 0.52f), 26f, diamondFillSprite);
            CreateSurvivalMapPin(SurvivalBossGolem.ARENA_CENTER, LocalizationManager.T("BOSS ĐÁ", "BOSS"), new Color(0.26f, 0.78f, 1f), 34f, skullSprite ?? circleFillSprite);
            for (int i = 0; i < SurvivalCampfire.ActiveCampfires.Count; i++)
            {
                var cf = SurvivalCampfire.ActiveCampfires[i];
                if (cf != null)
                    CreateSurvivalMapPin(cf.transform.position, LocalizationManager.T("TRẠI", "CAMP"), new Color(1f, 0.58f, 0.16f), 22f, circleFillSprite);
            }
            for (int i = 0; i < SurvivalCraftingTable.ActiveTables.Count; i++)
            {
                var tb = SurvivalCraftingTable.ActiveTables[i];
                if (tb != null)
                    CreateSurvivalMapPin(tb.transform.position, "", new Color(0.95f, 0.80f, 0.40f), 16f, circleFillSprite);
            }
        }

        string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

        // 1. Kiểm tra nếu có DungeonRoomManager (Map 1)
        if (DungeonRoomManager.Instance != null && DungeonRoomManager.Instance.rooms.Count > 0)
        {
            var rooms = DungeonRoomManager.Instance.rooms;
            var currentRoom = DungeonRoomManager.Instance.currentRoom;

            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                if (r == null) continue;

                GameObject rObj = new GameObject($"RoomVisual_{i}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                rObj.layer = 5;
                rObj.transform.SetParent(roomsContainerRt, false);

                RectTransform rRt = rObj.GetComponent<RectTransform>();
                rRt.anchoredPosition = new Vector2(r.roomCenter.x, r.roomCenter.y) * MAP_SCALE;
                Vector2 roomDimensions = r.roomBounds.size.sqrMagnitude > 1f ? r.roomBounds.size : new Vector2(18f, 14f);
                rRt.sizeDelta = roomDimensions * MAP_SCALE;

                Image rImg = rObj.GetComponent<Image>();
                rImg.sprite = squareBorderSprite;
                rImg.type = Image.Type.Sliced;

                bool isCurrent = (r == currentRoom);
                bool isCleared = r.isCleared;

                if (isCurrent)
                {
                    rImg.color = new Color(0.15f, 0.65f, 1f, 0.35f); // Lam ngọc viền phòng hiện tại
                }
                else if (isCleared)
                {
                    rImg.color = new Color(0.12f, 0.5f, 0.25f, 0.20f); // Đã dọn sạch: Xanh lá mờ
                }
                else
                {
                    rImg.color = new Color(0.18f, 0.12f, 0.14f, 0.25f); // Chưa vào: Tối
                }

                // Nhãn tên phòng
                GameObject labelObj = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer));
                labelObj.layer = 5;
                labelObj.transform.SetParent(rObj.transform, false);
                RectTransform lblRt = labelObj.GetComponent<RectTransform>();
                lblRt.anchorMin = new Vector2(0.5f, 1f);
                lblRt.anchorMax = new Vector2(0.5f, 1f);
                lblRt.pivot = new Vector2(0.5f, 1f);
                lblRt.anchoredPosition = new Vector2(0f, -8f);
                lblRt.sizeDelta = new Vector2(240f, 36f);

                var tmp = labelObj.AddComponent<TextMeshProUGUI>();
                tmp.text = $"<b>{r.GetLocalizedTitle()}</b>";
                tmp.fontSize = 20f;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.color = isCurrent ? new Color(1f, 0.9f, 0.3f) : new Color(0.92f, 0.92f, 0.92f, 0.9f);

                roomVisuals.Add(rObj);
            }
        }
        else if (sceneName.Contains("Map2") || sceneName.Contains("Valley"))
        {
            // 2. Map 2 (Thung Lũng Cổ Xưa) - Hiển thị các Khu Vực Chiến Thuật & Hành Lang
            var map2Zones = new (string titleVN, string titleEN, Vector2 center, Vector2 size, Color color)[]
            {
                ("KHU TRUNG TÂM", "STARTING SANCTUARY", new Vector2(0f, 0f), new Vector2(38f, 26f), new Color(0.18f, 0.45f, 0.70f, 0.22f)),
                ("HÀNH LANG NAM", "SOUTH PASSAGE", new Vector2(0f, -16.5f), new Vector2(8f, 7f), new Color(0.15f, 0.25f, 0.40f, 0.18f)),
                ("PHÒNG QUÁI NAM", "SOUTH TRIAL CHAMBER", new Vector2(0f, -28f), new Vector2(24f, 16f), new Color(0.60f, 0.22f, 0.18f, 0.22f)),
                ("LỐI VÀO ĐẠI ĐIỆN", "SANCTUM GATE", new Vector2(0f, -39f), new Vector2(8f, 6f), new Color(0.15f, 0.25f, 0.40f, 0.18f)),
                ("ĐẠI ĐIỆN GOR'MOK", "GOR'MOK LAIR [BOSS]", new Vector2(0f, -53f), new Vector2(28f, 22f), new Color(0.75f, 0.15f, 0.20f, 0.30f)),
                ("HÀNH LANG ĐÔNG", "EAST PASSAGE", new Vector2(22.5f, 0f), new Vector2(7f, 8f), new Color(0.15f, 0.25f, 0.40f, 0.18f)),
                ("PHÒNG QUÁI ĐÔNG", "EAST BATTLE ROOM", new Vector2(35f, 0f), new Vector2(18f, 20f), new Color(0.60f, 0.22f, 0.18f, 0.22f)),
                ("LỐI QUA BÓNG MA", "SHADOW GATEWAY", new Vector2(47f, 0f), new Vector2(6f, 8f), new Color(0.15f, 0.25f, 0.40f, 0.18f)),
                ("SÀN ĐẤU BÓNG MA", "SHADOW DOPPELGANGER [BOSS]", new Vector2(62f, 0f), new Vector2(24f, 24f), new Color(0.55f, 0.15f, 0.65f, 0.30f))
            };

            foreach (var zone in map2Zones)
            {
                GameObject rObj = new GameObject($"Zone_{zone.titleEN}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                rObj.layer = 5;
                rObj.transform.SetParent(roomsContainerRt, false);

                RectTransform rRt = rObj.GetComponent<RectTransform>();
                rRt.anchoredPosition = zone.center * MAP_SCALE;
                rRt.sizeDelta = zone.size * MAP_SCALE;

                Image rImg = rObj.GetComponent<Image>();
                rImg.sprite = squareBorderSprite;
                rImg.type = Image.Type.Sliced;
                rImg.color = zone.color;

                if (zone.size.x >= 15f && zone.size.y >= 12f)
                {
                    GameObject labelObj = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer));
                    labelObj.layer = 5;
                    labelObj.transform.SetParent(rObj.transform, false);
                    RectTransform lblRt = labelObj.GetComponent<RectTransform>();
                    lblRt.anchorMin = new Vector2(0.5f, 1f);
                    lblRt.anchorMax = new Vector2(0.5f, 1f);
                    lblRt.pivot = new Vector2(0.5f, 1f);
                    lblRt.anchoredPosition = new Vector2(0f, -6f);
                    lblRt.sizeDelta = new Vector2(zone.size.x * MAP_SCALE * 0.95f, 32f);

                    var tmp = labelObj.AddComponent<TextMeshProUGUI>();
                    tmp.text = $"<b>{LocalizationManager.T(zone.titleVN, zone.titleEN)}</b>";
                    tmp.fontSize = 18f;
                    tmp.alignment = TextAlignmentOptions.Center;
                    tmp.color = new Color(1f, 0.92f, 0.65f, 0.95f);
                }

                roomVisuals.Add(rObj);
            }
        }
        else
        {
            // 3. Với các Map đấu trường khác - Tạo khung đại sảnh chuẩn
            GameObject arenaObj = new GameObject("ArenaVisual", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            arenaObj.layer = 5;
            arenaObj.transform.SetParent(roomsContainerRt, false);
            RectTransform aRt = arenaObj.GetComponent<RectTransform>();
            aRt.anchoredPosition = Vector2.zero;
            aRt.sizeDelta = new Vector2(60f, 45f) * MAP_SCALE;

            Image aImg = arenaObj.GetComponent<Image>();
            aImg.sprite = squareBorderSprite;
            aImg.type = Image.Type.Sliced;
            aImg.color = new Color(0.15f, 0.3f, 0.45f, 0.25f);

            roomVisuals.Add(arenaObj);
        }
    }

    private void UpdateRealtimeEntities()
    {
        // Thu hồi toàn bộ Marker cũ về Pool
        for (int i = 0; i < activeMarkers.Count; i++)
        {
            activeMarkers[i].SetActive(false);
            markerPool.Enqueue(activeMarkers[i]);
        }
        activeMarkers.Clear();

        for (int i = 0; i < activeTeammateMarkers.Count; i++)
        {
            activeTeammateMarkers[i].SetActive(false);
            teammateMarkerPool.Enqueue(activeTeammateMarkers[i]);
        }
        activeTeammateMarkers.Clear();

        if (playerTransform == null) FindPlayer();

        // 1. Cập nhật vị trí và hướng nhìn Player
        if (playerTransform != null && playerMarkerRt != null)
        {
            playerMarkerRt.gameObject.SetActive(true);
            playerMarkerRt.anchoredPosition = new Vector2(playerTransform.position.x, playerTransform.position.y) * MAP_SCALE;
            float facing = playerTransform.localScale.x > 0 ? 1f : -1f;
            playerMarkerRt.localScale = new Vector3(facing, 1f, 1f);
            if (playerMarkerImg != null && playerMarkerImg.sprite == null)
            {
                playerMarkerImg.sprite = MinimapHUD.GetPlayerAvatarSprite();
            }
        }

        // 1b. Quét Đồng Đội Co-op trên Bản Đồ Toàn Cảnh (Avatar, Viền Ngọc Bích và Tên Hiển Thị)
        bool isCoopMatch = PvPMatchManager.IsCoopModeActive || (PvPNetworkManager.Instance != null && PvPNetworkManager.Instance.IsRunning && !PvPMatchManager.IsPvPModeActive);
        if (isCoopMatch)
        {
            var teammates = Object.FindObjectsByType<PvPRemoteOpponent>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var tm in teammates)
            {
                if (tm == null || !tm.gameObject.activeInHierarchy) continue;
                Vector2 tmWorldPos = new Vector2(tm.transform.position.x, tm.transform.position.y);
                Sprite tmSprite = MinimapHUD.GetAvatarSpriteForHero(tm.OpponentHeroId) ?? MinimapHUD.GetPlayerAvatarSprite();
                string tmLabel = string.IsNullOrEmpty(tm.OpponentName) ? "ĐỒNG ĐỘI" : tm.OpponentName;
                SpawnTeammateMarker(tmWorldPos, tmSprite, tm.transform.localScale.x >= 0 ? 1f : -1f, tmLabel);
            }
        }

        // 1c. Quét NPC Nông Dân Sinh Tồn trên Bản Đồ Toàn Cảnh (giống hệt icon Player!)
        if (SurvivalFarmerNPC.Instance != null && SurvivalFarmerNPC.Instance.IsNpcActiveInWorld)
        {
            Vector2 npcPos = (Vector2)SurvivalFarmerNPC.Instance.NpcWorldPos;
            Sprite npcSpr = SurvivalFarmerNPC.GetFarmerAvatarSprite();
            if (npcSpr != null)
            {
                SpawnTeammateMarker(npcPos, npcSpr, SurvivalFarmerNPC.Instance.NpcFacingSign, "LINA");
            }
        }

        // 2. Quét Kẻ Thù Thường & Boss (Chấm ĐỎ và Đầu Lâu Đỏ)
        var enemies = MinimapHUD.GetAllEnemies();
        foreach (var enemy in enemies)
        {
            if (enemy == null || !enemy.activeInHierarchy) continue;

            bool isBoss = enemy.name.Contains("Boss") || enemy.name.Contains("King") || enemy.name.Contains("Golem") || enemy.name.Contains("Cocoon") || enemy.name.Contains("Titan");
            Vector2 worldPos = new Vector2(enemy.transform.position.x, enemy.transform.position.y);

            if (isBoss)
            {
                // Boss: Chấm Đỏ Lớn Rực Lửa (24x24)
                SpawnEntityMarker(worldPos, new Color(1f, 0.15f, 0.25f, 1f), new Vector2(24f, 24f), skullSprite, "BOSS");
            }
            else
            {
                // Quái thường: Chấm Đỏ Tròn (12x12)
                SpawnEntityMarker(worldPos, new Color(1f, 0.30f, 0.30f, 0.95f), new Vector2(12f, 12f), circleFillSprite, "");
            }
        }

        // 2b. Đánh dấu vị trí quái dự kiến trong các phòng chưa dọn sạch (Dungeon Map 1)
        if (DungeonRoomManager.Instance != null && DungeonRoomManager.Instance.rooms != null)
        {
            foreach (var r in DungeonRoomManager.Instance.rooms)
            {
                if (r == null || r.isCleared || r.enemySpawns == null) continue;
                if (r != DungeonRoomManager.Instance.currentRoom)
                {
                    bool isBossRoom = (r.roomType == DungeonRoom.RoomType.TitanSanctum);
                    for (int s = 0; s < r.enemySpawns.Count; s++)
                    {
                        Vector2 spPos = new Vector2(r.enemySpawns[s].x, r.enemySpawns[s].y);
                        if (isBossRoom)
                        {
                            SpawnEntityMarker(spPos, new Color(1f, 0.2f, 0.2f, 0.85f), new Vector2(22f, 22f), skullSprite, "BOSS");
                        }
                        else
                        {
                            SpawnEntityMarker(spPos, new Color(1f, 0.35f, 0.35f, 0.75f), new Vector2(10f, 10f), circleFillSprite, "");
                        }
                    }
                }
            }
        }

        // 3. Quét Bàn Thờ Cổ (Ancient Shrine - Vàng Kim)
        var shrines = Object.FindObjectsByType<AncientShrine>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var s in shrines)
        {
            if (s == null) continue;
            Vector2 pos = new Vector2(s.transform.position.x, s.transform.position.y);
            SpawnEntityMarker(pos, new Color(1f, 0.85f, 0.15f, 1f), new Vector2(20f, 20f), shrineSprite, LocalizationManager.T("ĐÀI THẦN BÍ", "SHRINE"));
        }

        // 4. Quét Rương Kho Báu (Treasure Chest - Cam Vàng)
        var chests = Object.FindObjectsByType<TreasureChest>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var c in chests)
        {
            if (c == null) continue;
            Vector2 pos = new Vector2(c.transform.position.x, c.transform.position.y);
            SpawnEntityMarker(pos, new Color(1f, 0.65f, 0.1f, 1f), new Vector2(18f, 18f), chestSprite, LocalizationManager.T("RƯƠNG", "CHEST"));
        }

        // 5. Quét Cổng Dịch Chuyển (Ruin Portal - Lam Ngọc)
        var portals = Object.FindObjectsByType<RuinPortal>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var p in portals)
        {
            if (p == null) continue;
            Vector2 pos = new Vector2(p.transform.position.x, p.transform.position.y);
            SpawnEntityMarker(pos, new Color(0.15f, 0.9f, 1f, 1f), new Vector2(22f, 22f), portalSprite, LocalizationManager.T("CỔNG THOÁT", "PORTAL"));
        }

        // 6. Quét Bình Máu Rơi (Health Potions - Xanh Lá)
        var potions = Object.FindObjectsByType<HealthPotion>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var hp in potions)
        {
            if (hp == null) continue;
            Vector2 pos = new Vector2(hp.transform.position.x, hp.transform.position.y);
            SpawnEntityMarker(pos, new Color(0.2f, 1f, 0.4f, 0.9f), new Vector2(10f, 10f), circleFillSprite, "");
        }
    }

    private void SpawnEntityMarker(Vector2 worldPos, Color color, Vector2 size, Sprite spr, string label)
    {
        if (markersContainerRt == null) return;

        GameObject mObj;
        if (markerPool.Count > 0)
        {
            mObj = markerPool.Dequeue();
            mObj.SetActive(true);
        }
        else
        {
            mObj = new GameObject("EntityMarker", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            mObj.layer = 5;
            mObj.transform.SetParent(markersContainerRt, false);

            GameObject txtObj = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer));
            txtObj.layer = 5;
            txtObj.transform.SetParent(mObj.transform, false);
            RectTransform tRt = txtObj.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0.5f, 0f);
            tRt.anchorMax = new Vector2(0.5f, 0f);
            tRt.pivot = new Vector2(0.5f, 1f);
            tRt.anchoredPosition = new Vector2(0f, -2f);
            tRt.sizeDelta = new Vector2(140f, 20f);

            var tTmp = txtObj.AddComponent<TextMeshProUGUI>();
            tTmp.fontSize = 12.5f;
            tTmp.alignment = TextAlignmentOptions.Center;
            tTmp.fontStyle = FontStyles.Bold;
        }

        RectTransform rt = mObj.GetComponent<RectTransform>();
        rt.anchoredPosition = worldPos * MAP_SCALE;
        rt.sizeDelta = size;

        Image img = mObj.GetComponent<Image>();
        img.sprite = spr;
        img.color = color;

        var lbl = mObj.GetComponentInChildren<TextMeshProUGUI>();
        if (lbl != null)
        {
            lbl.text = label;
            lbl.color = color;
            lbl.gameObject.SetActive(!string.IsNullOrEmpty(label));
        }

        activeMarkers.Add(mObj);
    }

    private void SpawnTeammateMarker(Vector2 worldPos, Sprite spr, float facingX, string label)
    {
        if (markersContainerRt == null) return;

        GameObject mObj;
        if (teammateMarkerPool.Count > 0)
        {
            mObj = teammateMarkerPool.Dequeue();
            mObj.SetActive(true);
        }
        else
        {
            mObj = new GameObject("TeammateMarker", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            mObj.layer = 5;
            mObj.transform.SetParent(markersContainerRt, false);

            var outline = mObj.AddComponent<Outline>();
            outline.effectColor = new Color(0.20f, 0.95f, 1f, 0.95f);
            outline.effectDistance = new Vector2(2f, 2f);

            GameObject txtObj = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer));
            txtObj.layer = 5;
            txtObj.transform.SetParent(mObj.transform, false);
            RectTransform tRt = txtObj.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0.5f, 1f);
            tRt.anchorMax = new Vector2(0.5f, 1f);
            tRt.pivot = new Vector2(0.5f, 0f);
            tRt.anchoredPosition = new Vector2(0f, 4f);
            tRt.sizeDelta = new Vector2(140f, 26f);

            var tmp = txtObj.AddComponent<TextMeshProUGUI>();
            tmp.fontSize = 20f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(0.40f, 0.95f, 1f, 1f);
            tmp.raycastTarget = false;
            SoulslikeHUDStyler.SetSafeOutline(tmp, 0.40f, Color.black);
        }

        RectTransform rt = mObj.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(32f, 32f);
        rt.anchoredPosition = worldPos * MAP_SCALE;
        rt.localScale = new Vector3(facingX, 1f, 1f);

        Image img = mObj.GetComponent<Image>();
        img.sprite = spr;
        img.color = Color.white;
        img.preserveAspect = true;
        img.raycastTarget = false;

        var labelTmp = mObj.GetComponentInChildren<TextMeshProUGUI>();
        if (labelTmp != null)
        {
            labelTmp.transform.localScale = new Vector3(facingX, 1f, 1f);
            labelTmp.text = $"<b>{label.ToUpper()}</b>";
        }

        activeTeammateMarkers.Add(mObj);
    }

    private void UpdateStatsAndHints()
    {
        // 1. Cập nhật Tiêu đề bản đồ theo Scene
        string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (titleText != null)
        {
            if (sceneName.Contains("Map2"))
            {
                titleText.text = LocalizationManager.T("THUNG LŨNG TÀN TÍCH", "VALLEY RUIN");
                subtitleText.text = LocalizationManager.T("VÙNG NÚI CỔ ĐẠI | SƯƠNG MÙ CHIẾN TRANH", "ANCIENT VALE | FOG OF WAR");
            }
            else if (sceneName.Contains("Map3"))
            {
                titleText.text = LocalizationManager.T("KÝ ỨC LÃNG QUÊN", "FORGOTTEN MEMORIES");
                subtitleText.text = LocalizationManager.T("RỪNG PHẾ TÍCH | ĐẠI CHIẾN CHÚA TỂ NHỆN", "RUINED WOODS | SPIDER LORD'S LAIR");
            }
            else if (sceneName.Contains("Map4") || sceneName.Contains("Crimson") || sceneName.Contains("Survival"))
            {
                titleText.text = LocalizationManager.T("SINH TỒN KHÁM PHÁ", "EXPLORATION SURVIVAL");
                subtitleText.text = LocalizationManager.T("THẾ GIỚI MỞ HOANG DÃ | KHÁM PHÁ, THU THẬP & SINH TỒN", "UNTAMED OPEN WORLD | EXPLORE, GATHER & SURVIVE");
            }
            else
            {
                titleText.text = LocalizationManager.T("PHẾ TÍCH NGẬP NƯỚC", "SUNKEN SEPULCHER");
                subtitleText.text = LocalizationManager.T("TẦNG 1 - TÀN TÍCH CỔ | KHÁM PHÁ TOÀN CẢNH", "FLOOR 1 - ANCIENT RUINS | DUNGEON OVERVIEW");
            }
        }

        // 2. Cập nhật Thống kê Tiến độ
        var aliveEnemies = MinimapHUD.GetAllEnemies();
        int enemyCount = aliveEnemies.Count;

        int shards = PlayerPrefs.GetInt("AethelShards", 0);
        int clearedRooms = 0;
        int totalRooms = 1;
        if (DungeonRoomManager.Instance != null && DungeonRoomManager.Instance.rooms.Count > 0)
        {
            totalRooms = DungeonRoomManager.Instance.rooms.Count;
            foreach (var r in DungeonRoomManager.Instance.rooms)
            {
                if (r != null && r.isCleared) clearedRooms++;
            }
        }

        if (statsText != null)
        {
            statsText.text = $"{LocalizationManager.T("PHÒNG ĐÃ DỌN", "ROOMS CLEARED")}: <color=#2ED573><b>{clearedRooms}/{totalRooms}</b></color>\n" +
                             $"{LocalizationManager.T("KẺ THÙ", "ENEMIES")}: <color=#FF4757><b>{enemyCount} {LocalizationManager.T("Quái", "Foes")}</b></color>\n" +
                             $"{LocalizationManager.T("LINH HỒN", "SHARDS")}: <color=#00D2D3><b>{shards:N0}</b></color>";
        }

        // 3. Gợi ý Nâng Cấp Thông Minh (Smart Tactical Hints)
        if (hintText != null)
        {
            var pHealth = Object.FindAnyObjectByType<PlayerHealth>();
            float hpPercent = pHealth != null && pHealth.MaxHealth > 0 ? (float)pHealth.CurrentHealth / pHealth.MaxHealth : 1f;

            if (hpPercent < 0.4f)
            {
                hintText.text = $"<color=#FF4757><b>{LocalizationManager.T("CẢNH BÁO NGUY CẤP:", "CRITICAL HEALTH:")}</b></color>\n" +
                                $"{LocalizationManager.T("Máu dưới 40%! Tìm Bình Máu (chấm xanh) hoặc ghé Đài Thần Bí để hồi phục.", "Health critical! Gather Potions (green dots) or visit a Shrine.")}";
            }
            else if (shards >= 150)
            {
                hintText.text = $"<color=#FFD700><b>* {LocalizationManager.T("GỢI Ý CƯỜNG HÓA:", "UPGRADE AVAILABLE:")}</b></color>\n" +
                                $"{LocalizationManager.T("Đang có dồi dào Linh Hồn! Hãy đến Đài Thần Bí để nâng cấp Sát Thương và Thể Lực.", "You hold abundant Shards! Visit Ancient Shrine to boost ATK & HP.")}";
            }
            else if (enemyCount > 0)
            {
                hintText.text = $"<color=#70A1FF><b>️ {LocalizationManager.T("CHIẾN THUẬT:", "TACTIC:")}</b></color>\n" +
                                $"{LocalizationManager.T("Dùng Lướt (Dash) để né đòn quét và tập trung hạ gục các chấm đỏ.", "Use Dash to dodge incoming swings and focus down red blips.")}";
            }
            else
            {
                hintText.text = $"<color=#2ED573><b>{LocalizationManager.T("KHU VỰC AN TOÀN:", "AREA SECURE:")}</b></color>\n" +
                                $"{LocalizationManager.T("Mọi phòng đã dọn sạch! Hãy nhặt rương báu và tiến vào Cổng Dịch Chuyển.", "Area cleared! Collect remaining chests and enter the Ruin Portal.")}";
            }
        }
    }

    public static FullscreenMapUI EnsureUIExists()
    {
        EnsureProceduralSprites();

        if (Instance != null) return Instance;

        Canvas canvas = GameAutoBootstrap.GetMainGameplayCanvas();
        if (canvas == null) return null;

        Transform existing = canvas.transform.Find("FullscreenMapModal");
        if (existing != null)
        {
            Instance = existing.GetComponent<FullscreenMapUI>();
            if (Instance != null) return Instance;
        }

        GameObject rootObj = new GameObject("FullscreenMapModal", typeof(RectTransform), typeof(CanvasRenderer), typeof(CanvasGroup));
        rootObj.layer = 5;
        rootObj.transform.SetParent(canvas.transform, false);

        var comp = rootObj.AddComponent<FullscreenMapUI>();
        comp.EnsureUIConstructed();

        Instance = comp;
        comp.CloseMap(); // Mặc định đóng khi vừa khởi tạo

        return comp;
    }

    private void EnsureUIConstructed()
    {
        if (mapViewportRt != null) return;

        EnsureProceduralSprites();

        canvasGroup = GetComponent<CanvasGroup>();
        rootRt = GetComponent<RectTransform>();
        rootRt.anchorMin = Vector2.zero;
        rootRt.anchorMax = Vector2.one;
        rootRt.sizeDelta = Vector2.zero;

        // 1. Dark Backdrop Overlay (Mờ sương tối)
        GameObject backdrop = new GameObject("DarkBackdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        backdrop.layer = 5;
        backdrop.transform.SetParent(transform, false);
        RectTransform bdRt = backdrop.GetComponent<RectTransform>();
        bdRt.anchorMin = Vector2.zero;
        bdRt.anchorMax = Vector2.one;
        bdRt.sizeDelta = Vector2.zero;
        Image bdImg = backdrop.GetComponent<Image>();
        bdImg.color = new Color(0.02f, 0.03f, 0.06f, 0.88f);

        // 2. Khung viền chính của Bản Đồ (Map Frame) - Phóng to Fullscreen Toàn Màn Hình
        GameObject frameObj = new GameObject("MapWindowFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        frameObj.layer = 5;
        frameObj.transform.SetParent(transform, false);
        RectTransform frameRt = frameObj.GetComponent<RectTransform>();
        frameRt.anchorMin = new Vector2(0.015f, 0.015f);
        frameRt.anchorMax = new Vector2(0.985f, 0.985f);
        frameRt.sizeDelta = Vector2.zero;
        Image fImg = frameObj.GetComponent<Image>();
        fImg.sprite = SoulslikeHUDStyler.GetDarkFantasyPanelBg();
        fImg.type = Image.Type.Sliced;
        fImg.color = Color.white;
        WhiteIconLoader.ApplyGothicFrame(frameObj, Color.white, 0.40f);

        // 3. Thanh Header trên cùng (Title & Close Button)
        GameObject headerObj = new GameObject("HeaderBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        headerObj.layer = 5;
        headerObj.transform.SetParent(frameObj.transform, false);
        RectTransform hRt = headerObj.GetComponent<RectTransform>();
        hRt.anchorMin = new Vector2(0f, 1f);
        hRt.anchorMax = new Vector2(1f, 1f);
        hRt.pivot = new Vector2(0.5f, 1f);
        hRt.anchoredPosition = Vector2.zero;
        hRt.sizeDelta = new Vector2(0f, 65f);
        Image hImg = headerObj.GetComponent<Image>();
        hImg.sprite = SoulslikeHUDStyler.GetRunicPlaqueSprite();
        hImg.type = Image.Type.Sliced;
        hImg.color = Color.white;

        // Text Tiêu Đề
        GameObject titleObj = new GameObject("TitleText", typeof(RectTransform), typeof(CanvasRenderer));
        titleObj.layer = 5;
        titleObj.transform.SetParent(headerObj.transform, false);
        RectTransform tRt = titleObj.GetComponent<RectTransform>();
        tRt.anchorMin = new Vector2(0f, 0.35f);
        tRt.anchorMax = new Vector2(1f, 1f);
        tRt.offsetMin = new Vector2(25f, 0f);
        tRt.offsetMax = new Vector2(-90f, -2f);
        titleText = titleObj.AddComponent<TextMeshProUGUI>();
        titleText.text = "<b>PHẾ TÍCH NGẬP NƯỚC</b>";
        titleText.fontSize = 36f;
        titleText.color = new Color(0.98f, 0.88f, 0.55f);
        titleText.alignment = TextAlignmentOptions.Left;

        // Text Subtitle
        GameObject subObj = new GameObject("SubText", typeof(RectTransform), typeof(CanvasRenderer));
        subObj.layer = 5;
        subObj.transform.SetParent(headerObj.transform, false);
        RectTransform sRt = subObj.GetComponent<RectTransform>();
        sRt.anchorMin = new Vector2(0f, 0f);
        sRt.anchorMax = new Vector2(1f, 0.42f);
        sRt.offsetMin = new Vector2(25f, 2f);
        sRt.offsetMax = new Vector2(-90f, 0f);
        subtitleText = subObj.AddComponent<TextMeshProUGUI>();
        subtitleText.text = "TẦNG 1 - TÀN TÍCH CỔ ĐẠI | KHÁM PHÁ TOÀN CẢNH";
        subtitleText.fontSize = 24f;
        subtitleText.color = new Color(0.80f, 0.85f, 0.95f, 0.85f);
        subtitleText.alignment = TextAlignmentOptions.Left;
        SoulslikeHUDStyler.StyleHeader(titleText, subtitleText);

        // Nút Đóng [X] - Kích thước lớn dễ bấm trên màn cảm ứng
        GameObject closeObj = new GameObject("Btn_Close", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        closeObj.layer = 5;
        closeObj.transform.SetParent(headerObj.transform, false);
        RectTransform cRt = closeObj.GetComponent<RectTransform>();
        cRt.anchorMin = new Vector2(1f, 0.5f);
        cRt.anchorMax = new Vector2(1f, 0.5f);
        cRt.pivot = new Vector2(1f, 0.5f);
        cRt.anchoredPosition = new Vector2(-15f, 0f);
        cRt.sizeDelta = new Vector2(50f, 50f);
        Button cBtn = closeObj.GetComponent<Button>();
        cBtn.onClick.AddListener(CloseMap);
        SoulslikeHUDStyler.StyleCloseButton(cBtn);

        // 4. Khu Vực Viewport Bản Đồ (Có Mask cắt góc)
        GameObject viewportObj = new GameObject("MapViewport", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Mask));
        viewportObj.layer = 5;
        viewportObj.transform.SetParent(frameObj.transform, false);
        mapViewportRt = viewportObj.GetComponent<RectTransform>();
        mapViewportRt.anchorMin = Vector2.zero;
        mapViewportRt.anchorMax = Vector2.one;
        mapViewportRt.offsetMin = new Vector2(10f, 10f);
        mapViewportRt.offsetMax = new Vector2(-10f, -72f);

        Image vpImg = viewportObj.GetComponent<Image>();
        vpImg.color = new Color(0.02f, 0.04f, 0.08f, 1f);
        Mask vpMask = viewportObj.GetComponent<Mask>();
        vpMask.showMaskGraphic = true;

        // 5. Map Content (Nơi chứa các phòng và chấm thực thể, di chuyển khi kéo)
        GameObject contentObj = new GameObject("MapContent", typeof(RectTransform));
        contentObj.layer = 5;
        contentObj.transform.SetParent(viewportObj.transform, false);
        mapContentRt = contentObj.GetComponent<RectTransform>();
        mapContentRt.anchorMin = new Vector2(0.5f, 0.5f);
        mapContentRt.anchorMax = new Vector2(0.5f, 0.5f);
        mapContentRt.pivot = new Vector2(0.5f, 0.5f);
        mapContentRt.anchoredPosition = Vector2.zero;
        mapContentRt.sizeDelta = new Vector2(4000f, 4000f);

        // Grid lines nền bản đồ
        GameObject gridObj = new GameObject("GridBackground", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        gridObj.layer = 5;
        gridObj.transform.SetParent(contentObj.transform, false);
        RectTransform gRt = gridObj.GetComponent<RectTransform>();
        gRt.anchorMin = Vector2.zero;
        gRt.anchorMax = Vector2.one;
        gRt.sizeDelta = Vector2.zero;
        Image gImg = gridObj.GetComponent<Image>();
        gImg.color = new Color(0.08f, 0.12f, 0.18f, 0.45f);

        // Container các Phòng
        GameObject roomsObj = new GameObject("RoomsContainer", typeof(RectTransform));
        roomsObj.layer = 5;
        roomsObj.transform.SetParent(contentObj.transform, false);
        roomsContainerRt = roomsObj.GetComponent<RectTransform>();
        roomsContainerRt.anchorMin = Vector2.zero;
        roomsContainerRt.anchorMax = Vector2.one;
        roomsContainerRt.sizeDelta = Vector2.zero;

        // Container các Chấm Marker Thực Thể
        GameObject markersObj = new GameObject("MarkersContainer", typeof(RectTransform));
        markersObj.layer = 5;
        markersObj.transform.SetParent(contentObj.transform, false);
        markersContainerRt = markersObj.GetComponent<RectTransform>();
        markersContainerRt.anchorMin = Vector2.zero;
        markersContainerRt.anchorMax = Vector2.one;
        markersContainerRt.sizeDelta = Vector2.zero;

        // Player Marker: AVATAR CHÂN DUNG CỦA PLAYER TRÊN BẢN ĐỒ TOÀN CẢNH
        GameObject pMarkerObj = new GameObject("PlayerMarker", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        pMarkerObj.layer = 5;
        pMarkerObj.transform.SetParent(markersContainerRt, false);
        playerMarkerRt = pMarkerObj.GetComponent<RectTransform>();
        playerMarkerRt.sizeDelta = new Vector2(32f, 32f);
        playerMarkerImg = pMarkerObj.GetComponent<Image>();
        playerMarkerImg.sprite = MinimapHUD.GetPlayerAvatarSprite();
        playerMarkerImg.color = Color.white;
        playerMarkerImg.preserveAspect = true;

        var pMarkerOutline = pMarkerObj.AddComponent<Outline>();
        pMarkerOutline.effectColor = new Color(1f, 0.88f, 0.35f, 0.95f);
        pMarkerOutline.effectDistance = new Vector2(2f, 2f);

        // Nhãn ◆ BẠN ◆ trên đầu Avatar Player (thay [ ] bằng ◆ để không bao giờ bị chữ z)
        GameObject pLblObj = new GameObject("PlayerLabel", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        pLblObj.layer = 5;
        pLblObj.transform.SetParent(pMarkerObj.transform, false);
        RectTransform plRt = pLblObj.GetComponent<RectTransform>();
        plRt.anchorMin = new Vector2(0.5f, 1f);
        plRt.anchorMax = new Vector2(0.5f, 1f);
        plRt.pivot = new Vector2(0.5f, 0f);
        plRt.anchoredPosition = new Vector2(0f, 4f);
        plRt.sizeDelta = new Vector2(120f, 24f);
        var pLblTmp = pLblObj.GetComponent<TextMeshProUGUI>();
        pLblTmp.text = "<b><color=#55EFC4>BẠN</color></b>";
        pLblTmp.fontSize = 20f;
        pLblTmp.fontStyle = FontStyles.Bold;
        pLblTmp.alignment = TextAlignmentOptions.Center;
        SoulslikeHUDStyler.SetSafeOutline(pLblTmp, 0.40f, Color.black);

        // 6. Bảng Thống Kê Dưới Góc Trái (Dungeon Stats Panel) - Phóng to hiển thị rõ
        GameObject statsPanel = new GameObject("StatsPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        storyStatsPanelObj = statsPanel;
        statsPanel.layer = 5;
        statsPanel.transform.SetParent(frameObj.transform, false);
        RectTransform stRt = statsPanel.GetComponent<RectTransform>();
        stRt.anchorMin = new Vector2(0f, 0f);
        stRt.anchorMax = new Vector2(0f, 0f);
        stRt.pivot = new Vector2(0f, 0f);
        stRt.anchoredPosition = new Vector2(25f, 25f);
        stRt.sizeDelta = new Vector2(420f, 130f);
        Image stImg = statsPanel.GetComponent<Image>();
        stImg.color = new Color(0.05f, 0.08f, 0.14f, 0.94f);
        var stOutline = statsPanel.AddComponent<Outline>();
        stOutline.effectColor = new Color(0.2f, 0.45f, 0.7f, 0.7f);

        GameObject stTxtObj = new GameObject("StatsText", typeof(RectTransform), typeof(CanvasRenderer));
        stTxtObj.layer = 5;
        stTxtObj.transform.SetParent(statsPanel.transform, false);
        RectTransform stTxtRt = stTxtObj.GetComponent<RectTransform>();
        stTxtRt.anchorMin = Vector2.zero;
        stTxtRt.anchorMax = Vector2.one;
        stTxtRt.offsetMin = new Vector2(16f, 10f);
        stTxtRt.offsetMax = new Vector2(-16f, -10f);
        statsText = stTxtObj.AddComponent<TextMeshProUGUI>();
        statsText.fontSize = 24f;
        statsText.color = Color.white;
        statsText.lineSpacing = 4f;

        // 7. Bảng Gợi Ý Chiến Thuật Dưới Góc Phải (Upgrade & Tactical Hints)
        GameObject hintPanel = new GameObject("HintPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        storyHintPanelObj = hintPanel;
        hintPanel.layer = 5;
        hintPanel.transform.SetParent(frameObj.transform, false);
        RectTransform hntRt = hintPanel.GetComponent<RectTransform>();
        hntRt.anchorMin = new Vector2(1f, 0f);
        hntRt.anchorMax = new Vector2(1f, 0f);
        hntRt.pivot = new Vector2(1f, 0f);
        hntRt.anchoredPosition = new Vector2(-25f, 25f);
        hntRt.sizeDelta = new Vector2(500f, 130f);
        Image hntImg = hintPanel.GetComponent<Image>();
        hntImg.color = new Color(0.05f, 0.08f, 0.14f, 0.94f);
        var hntOutline = hintPanel.AddComponent<Outline>();
        hntOutline.effectColor = new Color(0.2f, 0.45f, 0.7f, 0.7f);

        GameObject hntTxtObj = new GameObject("HintText", typeof(RectTransform), typeof(CanvasRenderer));
        hntTxtObj.layer = 5;
        hntTxtObj.transform.SetParent(hintPanel.transform, false);
        RectTransform hntTxtRt = hntTxtObj.GetComponent<RectTransform>();
        hntTxtRt.anchorMin = Vector2.zero;
        hntTxtRt.anchorMax = Vector2.one;
        hntTxtRt.offsetMin = new Vector2(16f, 10f);
        hntTxtRt.offsetMax = new Vector2(-16f, -10f);
        hintText = hntTxtObj.AddComponent<TextMeshProUGUI>();
        hintText.fontSize = 24f;
        hintText.color = Color.white;

        // 8. Đã thay thế hoàn toàn cụm nút bấm cũ (+, -, TARGET) bằng:
        // Cử chỉ chạm 2 ngón tay (Pinch-to-zoom) siêu mượt trên Mobile & Cuộn chuột trên PC!
        // Giúp bản đồ toàn cảnh rộng rãi, thanh thoát chuẩn Dark Fantasy.

        // 9. Hệ Thống Dịch Chuyển Nhanh Mobile-First (CHỈ hiển thị trong Chế Độ Sinh Tồn!)
        BuildSurvivalTeleportUI(frameObj.transform);
    }

    private void CreateSurvivalMapPin(Vector2 worldPos, string label, Color col, float sizePx, Sprite spr)
    {
        if (roomsContainerRt == null) return;
        GameObject pin = new GameObject("SurvivalPin_" + label, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        pin.layer = 5;
        pin.transform.SetParent(roomsContainerRt, false);
        var rt = pin.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f); rt.anchorMax = new Vector2(0.5f, 0.5f); rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = worldPos * MAP_SCALE;
        rt.sizeDelta = new Vector2(sizePx, sizePx);
        var img = pin.GetComponent<Image>();
        img.sprite = spr ?? circleFillSprite;
        img.color = col;
        img.raycastTarget = false;

        if (!string.IsNullOrEmpty(label))
        {
            GameObject lObj = new GameObject("Lbl", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            lObj.layer = 5;
            lObj.transform.SetParent(pin.transform, false);
            var lRt = lObj.GetComponent<RectTransform>();
            lRt.anchorMin = new Vector2(0.5f, 1f); lRt.anchorMax = new Vector2(0.5f, 1f); lRt.pivot = new Vector2(0.5f, 0f);
            lRt.anchoredPosition = new Vector2(0f, 4f);
            lRt.sizeDelta = new Vector2(140f, 24f);
            var tmp = lObj.GetComponent<TextMeshProUGUI>();
            tmp.text = label;
            tmp.fontSize = 18f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = col;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            SoulslikeHUDStyler.SetSafeOutline(tmp, 0.42f, Color.black);
        }
        roomVisuals.Add(pin);
    }

    private void BuildSurvivalTeleportUI(Transform frameParent)
    {
        // Chấm đích khi người chơi chạm 1 ngón vào bản đồ
        if (markersContainerRt != null)
        {
            GameObject pinObj = new GameObject("SurvivalTeleTargetPin", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            pinObj.layer = 5;
            pinObj.transform.SetParent(markersContainerRt, false);
            survivalTargetPinRt = pinObj.GetComponent<RectTransform>();
            survivalTargetPinRt.anchorMin = new Vector2(0.5f, 0.5f); survivalTargetPinRt.anchorMax = new Vector2(0.5f, 0.5f);
            survivalTargetPinRt.pivot = new Vector2(0.5f, 0.5f);
            survivalTargetPinRt.sizeDelta = new Vector2(36f, 36f);
            var pImg = pinObj.GetComponent<Image>();
            pImg.sprite = diamondFillSprite ?? circleFillSprite;
            pImg.color = new Color(0.25f, 0.96f, 1f, 0.96f);
            pImg.raycastTarget = false;
            pinObj.SetActive(false);
        }

        // Thanh Nút Điểm Nhanh góc dưới trái (to rõ, bấm 1 chạm bằng ngón cái trên điện thoại!)
        survivalQuickWpBar = new GameObject("SurvivalQuickWaypoints", typeof(RectTransform));
        survivalQuickWpBar.layer = 5;
        survivalQuickWpBar.transform.SetParent(frameParent, false);
        var qRt = survivalQuickWpBar.GetComponent<RectTransform>();
        qRt.anchorMin = new Vector2(0f, 0f); qRt.anchorMax = new Vector2(0f, 0f); qRt.pivot = new Vector2(0f, 0f);
        qRt.anchoredPosition = new Vector2(24f, 24f);
        qRt.sizeDelta = new Vector2(640f, 70f);

        wpHomeBtnTxt = CreateSurvivalTeleButton(survivalQuickWpBar.transform, "Btn_WP_Home",
            LocalizationManager.T("VỀ NHÀ", "HOME"), new Vector2(0f, 0f), new Vector2(186f, 64f),
            new Color(0.18f, 0.52f, 0.34f, 0.96f), () =>
            {
                Vector2 homePos = (SurvivalBuildingGrid.Instance != null && SurvivalBuildingGrid.Instance.TryGetBedSpawn(out Vector3 bedSpawn))
                    ? (Vector2)bedSpawn
                    : Vector2.zero;
                SelectTeleportTarget(homePos, LocalizationManager.T("NHÀ (GIƯỜNG / ĐIỂM XUẤT PHÁT)", "HOME (BED / SPAWN)"), true);
            });

        wpBossBtnTxt = CreateSurvivalTeleButton(survivalQuickWpBar.transform, "Btn_WP_Boss",
            LocalizationManager.T("BOSS ĐÁ", "BOSS ARENA"), new Vector2(200f, 0f), new Vector2(204f, 64f),
            new Color(0.14f, 0.42f, 0.68f, 0.96f), () =>
            {
                // Hạ cánh ngay ngoài rìa Đấu Trường (176, 274) để người chơi chủ động bước vào đấu Boss!
                SelectTeleportTarget(SurvivalBossGolem.ARENA_CENTER + new Vector2(0f, -14f),
                    LocalizationManager.T("ĐẤU TRƯỜNG BOSS ĐÁ", "AZURE BOSS ARENA"), true);
            });

        wpCampBtnTxt = CreateSurvivalTeleButton(survivalQuickWpBar.transform, "Btn_WP_Camp",
            LocalizationManager.T("LỬA TRẠI", "CAMPFIRE"), new Vector2(418f, 0f), new Vector2(196f, 64f),
            new Color(0.74f, 0.38f, 0.12f, 0.96f), () =>
            {
                if (SurvivalCampfire.ActiveCampfires.Count > 0)
                {
                    var cf = SurvivalCampfire.ActiveCampfires[SurvivalCampfire.ActiveCampfires.Count - 1];
                    if (cf != null)
                    {
                        Vector2 p = (Vector2)cf.transform.position + new Vector2(0f, -1.5f);
                        SelectTeleportTarget(p, LocalizationManager.T("LỬA TRẠI CỦA BẠN", "YOUR CAMPFIRE"), true);
                    }
                }
            });
        survivalCampWpBtnObj = wpCampBtnTxt.transform.parent.gameObject;

        // Thanh Xác Nhận Dịch Chuyển góc dưới phải (hiện ngay khi chạm vào bất kỳ đâu trên bản đồ hoặc chọn điểm nhanh!)
        survivalTeleConfirmBar = new GameObject("SurvivalTeleConfirmBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        survivalTeleConfirmBar.layer = 5;
        survivalTeleConfirmBar.transform.SetParent(frameParent, false);
        var cRt = survivalTeleConfirmBar.GetComponent<RectTransform>();
        cRt.anchorMin = new Vector2(1f, 0f); cRt.anchorMax = new Vector2(1f, 0f); cRt.pivot = new Vector2(1f, 0f);
        cRt.anchoredPosition = new Vector2(-24f, 24f);
        cRt.sizeDelta = new Vector2(610f, 118f);
        survivalTeleConfirmBar.GetComponent<Image>().color = new Color(0.06f, 0.10f, 0.16f, 0.96f);
        var cOl = survivalTeleConfirmBar.AddComponent<Outline>();
        cOl.effectColor = new Color(0.28f, 0.80f, 1f, 0.90f);
        cOl.effectDistance = new Vector2(2.5f, -2.5f);

        GameObject tObj = new GameObject("TargetTxt", typeof(RectTransform), typeof(CanvasRenderer));
        tObj.layer = 5;
        tObj.transform.SetParent(survivalTeleConfirmBar.transform, false);
        var tRt = tObj.GetComponent<RectTransform>();
        tRt.anchorMin = new Vector2(0f, 1f); tRt.anchorMax = new Vector2(1f, 1f); tRt.pivot = new Vector2(0.5f, 1f);
        tRt.anchoredPosition = new Vector2(0f, -10f); tRt.sizeDelta = new Vector2(-24f, 32f);
        survivalTeleTargetTxt = tObj.AddComponent<TextMeshProUGUI>();
        survivalTeleTargetTxt.fontSize = 20f;
        survivalTeleTargetTxt.fontStyle = FontStyles.Bold;
        survivalTeleTargetTxt.color = new Color(0.76f, 0.96f, 1f);
        survivalTeleTargetTxt.alignment = TextAlignmentOptions.Center;

        survivalTeleGoBtnTxt = CreateSurvivalTeleButton(survivalTeleConfirmBar.transform, "Btn_TeleGo",
            LocalizationManager.T("DỊCH CHUYỂN", "TELEPORT"), new Vector2(20f, 14f), new Vector2(370f, 56f),
            new Color(0.14f, 0.62f, 0.44f, 1f), ExecuteSurvivalTeleport);

        survivalTeleCancelBtnTxt = CreateSurvivalTeleButton(survivalTeleConfirmBar.transform, "Btn_TeleCancel",
            LocalizationManager.T("HỦY", "CANCEL"), new Vector2(406f, 14f), new Vector2(184f, 56f),
            new Color(0.58f, 0.22f, 0.20f, 1f), ClearTeleportTarget);

        survivalQuickWpBar.SetActive(false);
        survivalTeleConfirmBar.SetActive(false);
    }

    private static TextMeshProUGUI CreateSurvivalTeleButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, Color bgCol, UnityEngine.Events.UnityAction onClick)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.layer = 5;
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(0f, 0f); rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        go.GetComponent<Image>().color = bgCol;
        var ol = go.AddComponent<Outline>();
        ol.effectColor = new Color(0.88f, 0.80f, 0.56f, 0.85f);
        ol.effectDistance = new Vector2(2f, -2f);
        go.GetComponent<Button>().onClick.AddListener(onClick);

        GameObject txtObj = new GameObject("Lbl", typeof(RectTransform), typeof(CanvasRenderer));
        txtObj.layer = 5;
        txtObj.transform.SetParent(go.transform, false);
        var tRt = txtObj.GetComponent<RectTransform>();
        tRt.anchorMin = Vector2.zero; tRt.anchorMax = Vector2.one; tRt.offsetMin = new Vector2(8f, 0f); tRt.offsetMax = new Vector2(-8f, 0f);
        var tmp = txtObj.AddComponent<TextMeshProUGUI>();
        tmp.text = label;
        tmp.fontSize = 20f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = Color.white;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 13f;
        tmp.fontSizeMax = 20f;
        return tmp;
    }

    private void RefreshSurvivalTeleportBar()
    {
        bool isSurv = SurvivalWorldSaveManager.IsSurvivalScene();
        if (storyStatsPanelObj != null) storyStatsPanelObj.SetActive(!isSurv);
        if (storyHintPanelObj != null) storyHintPanelObj.SetActive(!isSurv);
        if (survivalQuickWpBar != null) survivalQuickWpBar.SetActive(isSurv);

        if (!isSurv)
        {
            ClearTeleportTarget();
            return;
        }

        if (subtitleText != null)
            subtitleText.text = LocalizationManager.T(
                "CHẠM BẤT KỲ ĐÂU TRÊN BẢN ĐỒ HOẶC CHỌN ĐIỂM NHANH ĐỂ DỊCH CHUYỂN",
                "TAP ANYWHERE ON MAP OR USE QUICK WAYPOINTS TO TELEPORT");

        if (wpHomeBtnTxt != null) wpHomeBtnTxt.text = LocalizationManager.T("VỀ NHÀ", "HOME");
        if (wpBossBtnTxt != null) wpBossBtnTxt.text = LocalizationManager.T("BOSS ĐÁ", "BOSS ARENA");
        if (wpCampBtnTxt != null) wpCampBtnTxt.text = LocalizationManager.T("LỬA TRẠI", "CAMPFIRE");
        if (survivalCampWpBtnObj != null) survivalCampWpBtnObj.SetActive(SurvivalCampfire.ActiveCampfires.Count > 0);
        if (survivalTeleGoBtnTxt != null) survivalTeleGoBtnTxt.text = LocalizationManager.T("DỊCH CHUYỂN", "TELEPORT");
        if (survivalTeleCancelBtnTxt != null) survivalTeleCancelBtnTxt.text = LocalizationManager.T("HỦY", "CANCEL");

        ClearTeleportTarget();
    }

    private void SelectTeleportTarget(Vector2 worldPos, string label, bool panToTarget)
    {
        pendingTeleWorldPos = worldPos;
        hasPendingTeleTarget = true;

        if (survivalTargetPinRt != null)
        {
            survivalTargetPinRt.anchoredPosition = worldPos * MAP_SCALE;
            survivalTargetPinRt.gameObject.SetActive(true);
            survivalTargetPinRt.SetAsLastSibling();
        }
        if (panToTarget && mapContentRt != null)
        {
            mapContentRt.anchoredPosition = -worldPos * MAP_SCALE * currentZoom;
        }
        if (survivalTeleTargetTxt != null) survivalTeleTargetTxt.text = label;
        if (survivalTeleConfirmBar != null) survivalTeleConfirmBar.SetActive(true);
        SoundManager.EnsureInstance()?.PlayButtonClick();
    }

    private void ClearTeleportTarget()
    {
        hasPendingTeleTarget = false;
        if (survivalTargetPinRt != null) survivalTargetPinRt.gameObject.SetActive(false);
        if (survivalTeleConfirmBar != null) survivalTeleConfirmBar.SetActive(false);
    }

    private void ExecuteSurvivalTeleport()
    {
        if (!hasPendingTeleTarget || !SurvivalWorldSaveManager.IsSurvivalScene()) return;
        if (PlayerHealth.IsPlayerDead) return;
        if (SurvivalBossGolem.IsBossEngaged || (SurvivalIndoorDoorPortal.IsPlayerIndoors && !SurvivalIndoorDoorPortal.IsPlayerInHouseInterior))
        {
            SoundManager.EnsureInstance()?.PlayError();
            if (survivalTeleTargetTxt != null)
                survivalTeleTargetTxt.text = LocalizationManager.T("ĐANG BỊ PHONG ẤN TRONG HẦM NGỤC / ĐẤU TRƯỜNG!", "SEALED INSIDE DUNGEON / BOSS ARENA!");
            return;
        }
        if (playerTransform == null) FindPlayer();
        if (playerTransform == null) return;

        // Nếu điểm dịch chuyển là Giường bên trong Phòng Nội Thất của nhà người chơi -> đưa thẳng vào phòng và kích hoạt Indoor ngay lập tức!
        if (SurvivalHouseInteriorRoom.TryFindRoomContaining(pendingTeleWorldPos, out var targetHouseRoom))
        {
            Rect r = targetHouseRoom.InnerFloorRect;
            Vector2 insidePos = new Vector2(
                Mathf.Clamp(pendingTeleWorldPos.x, r.xMin + 0.35f, r.xMax - 0.35f),
                Mathf.Clamp(pendingTeleWorldPos.y, r.yMin + 0.35f, r.yMax - 0.35f));
            playerTransform.position = new Vector3(insidePos.x, insidePos.y, playerTransform.position.z);
            SurvivalIndoorDoorPortal.EnterPlayerHouseInteriorImmediate(insidePos, targetHouseRoom.BoundsMin, targetHouseRoom.BoundsMax);
        }
        else
        {
            Vector2 safePos = FindSafeTeleportPosition(pendingTeleWorldPos);
            playerTransform.position = new Vector3(safePos.x, safePos.y, playerTransform.position.z);
            if (SurvivalIndoorDoorPortal.IsPlayerInHouseInterior)
                SurvivalIndoorDoorPortal.ExitPlayerHouseInteriorImmediate(safePos);
        }

        var rb = playerTransform.GetComponent<Rigidbody2D>();
        if (rb != null) rb.linearVelocity = Vector2.zero;

        ClearTeleportTarget();
        CloseMap();

        SoundManager.EnsureInstance()?.PlayPortalSpawn();
        SurvivalBossGolem.SpawnTeleportInVfx(playerTransform.position + new Vector3(0f, 0.55f, 0f));
        DamagePopup.CreateText(playerTransform.position + new Vector3(0f, 1.95f, 0f),
            LocalizationManager.T("ĐÃ DỊCH CHUYỂN!", "TELEPORTED!"),
            new Color(0.32f, 0.92f, 1f));
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    private UnityEngine.Tilemaps.Tilemap teleTmMatDat, teleTmTuong, teleTmThanh, teleTmDa, teleTmCayGoc, teleTmMatHo;
    private BoundsInt teleMapBounds;
    private bool teleTilemapsCached = false;

    private void EnsureTeleportTilemapsCached()
    {
        if (teleTilemapsCached && teleTmMatDat != null) return;
        Grid g = FindAnyObjectByType<Grid>();
        if (g == null) return;

        UnityEngine.Tilemaps.Tilemap GetTm(string n)
        {
            Transform t = g.transform.Find(n);
            return t != null ? t.GetComponent<UnityEngine.Tilemaps.Tilemap>() : null;
        }

        teleTmMatDat = GetTm("MatDat");
        teleTmTuong  = GetTm("Tuong");
        teleTmThanh  = GetTm("BacThem_Thanh");
        teleTmDa     = GetTm("Da");
        teleTmCayGoc = GetTm("Cay_Goc");
        teleTmMatHo  = GetTm("MatHo");

        if (teleTmMatDat != null)
        {
            teleTmMatDat.CompressBounds();
            teleMapBounds = teleTmMatDat.cellBounds;
            teleTilemapsCached = true;
        }
    }

    private Vector2 FindSafeTeleportPosition(Vector2 desired)
    {
        EnsureTeleportTilemapsCached();

        // Kẹp trước điểm mong muốn vào sâu bên trong khung tường bao ngoài (tránh dải tường xanh dày 3-4 ô ở viền map!)
        if (teleTilemapsCached && teleTmMatDat != null)
        {
            Vector3 minW = teleTmMatDat.CellToWorld(new Vector3Int(teleMapBounds.xMin + 2, teleMapBounds.yMin + 2, 0));
            Vector3 maxW = teleTmMatDat.CellToWorld(new Vector3Int(teleMapBounds.xMax - 3, teleMapBounds.yMax - 5, 0));
            desired.x = Mathf.Clamp(desired.x, minW.x, maxW.x);
            desired.y = Mathf.Clamp(desired.y, minW.y, maxW.y);
        }

        // Quét vòng xoắn ốc rộng (0..14m) kiểm tra CẢ Tilemap lẫn Collider -> TUYỆT ĐỐI KHÔNG BAO GIỜ KẸT TƯỜNG!
        if (IsTeleportSpotClear(desired)) return desired;
        for (float r = 0.8f; r <= 14.0f; r += 0.8f)
        {
            for (int a = 0; a < 16; a++)
            {
                float ang = a * (Mathf.PI * 2f / 16f);
                Vector2 cand = desired + new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r);
                if (IsTeleportSpotClear(cand)) return cand;
            }
        }
        return Vector2.zero; // Fallback an toàn về Nhà (0, 0) thay vì rơi vào tường!
    }

    private bool IsTeleportSpotClear(Vector2 pos)
    {
        if (InteractivePixelWater2D.IsAnyPointInWater(pos, 0.35f)) return false;

        // 1. Kiểm tra trực tiếp các ô Tilemap cứng (vì CompositeCollider2D dạng Outlines bị rỗng ở giữa tường dày 3 ô!)
        if (teleTilemapsCached && teleTmMatDat != null)
        {
            Vector3Int c = teleTmMatDat.WorldToCell(new Vector3(pos.x, pos.y, 0f));
            if (c.x < teleMapBounds.xMin + 2 || c.x > teleMapBounds.xMax - 3 ||
                c.y < teleMapBounds.yMin + 2 || c.y > teleMapBounds.yMax - 5)
                return false;

            if (!teleTmMatDat.HasTile(c)) return false;

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    Vector3Int nb = new Vector3Int(c.x + dx, c.y + dy, 0);
                    if (teleTmTuong  != null && teleTmTuong.HasTile(nb))  return false;
                    if (teleTmThanh  != null && teleTmThanh.HasTile(nb))  return false;
                    if (teleTmDa     != null && teleTmDa.HasTile(nb))     return false;
                    if (teleTmCayGoc != null && teleTmCayGoc.HasTile(nb)) return false;
                    if (teleTmMatHo  != null && teleTmMatHo.HasTile(nb))  return false;
                }
            }
        }

        // 2. Kiểm tra thêm Physics2D Collider cho công trình / đạo cụ rời
        Collider2D[] hits = Physics2D.OverlapCircleAll(pos + new Vector2(0f, 0.45f), 0.55f);
        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i];
            if (col == null || col.isTrigger) continue;
            if (col.CompareTag("Player")) continue;
            return false;
        }
        return true;
    }

    private void CreateControlButton(Transform parent, string label, Vector2 pos, UnityEngine.Events.UnityAction onClick)
    {
        GameObject btnObj = new GameObject($"Btn_{label}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        btnObj.layer = 5;
        btnObj.transform.SetParent(parent, false);
        RectTransform rt = btnObj.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(58f, 58f);

        Image img = btnObj.GetComponent<Image>();
        img.color = new Color(0.1f, 0.16f, 0.26f, 0.95f);
        var outline = btnObj.AddComponent<Outline>();
        outline.effectColor = new Color(0.3f, 0.6f, 0.9f, 0.7f);

        Button btn = btnObj.GetComponent<Button>();
        btn.onClick.AddListener(onClick);

        GameObject txtObj = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer));
        txtObj.layer = 5;
        txtObj.transform.SetParent(btnObj.transform, false);
        RectTransform tRt = txtObj.GetComponent<RectTransform>();
        tRt.anchorMin = Vector2.zero;
        tRt.anchorMax = Vector2.one;
        tRt.sizeDelta = Vector2.zero;
        var tmp = txtObj.AddComponent<TextMeshProUGUI>();
        tmp.text = $"<b>{label}</b>";
        tmp.fontSize = 22f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;
    }

    private static void EnsureProceduralSprites()
    {
        if (circleFillSprite != null) return;

        // 1. Circle Fill (32x32)
        Texture2D tCirc = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        Vector2 cCirc = new Vector2(15.5f, 15.5f);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), cCirc);
                if (d <= 14f)
                {
                    float alpha = Mathf.Clamp01((14f - d) * 2.5f);
                    tCirc.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
                else tCirc.SetPixel(x, y, Color.clear);
            }
        }
        tCirc.Apply();
        circleFillSprite = Sprite.Create(tCirc, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));

        // 2. Diamond Fill (32x32)
        Texture2D tDia = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                float dx = Mathf.Abs(x - 15.5f) / 14f;
                float dy = Mathf.Abs(y - 15.5f) / 14f;
                if (dx + dy <= 1f) tDia.SetPixel(x, y, Color.white);
                else tDia.SetPixel(x, y, Color.clear);
            }
        }
        tDia.Apply();
        diamondFillSprite = Sprite.Create(tDia, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));

        // 3. Arrow Fill (32x32)
        Texture2D tArr = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                float nx = (x - 15.5f) / 15.5f;
                float ny = y / 31f;
                if (ny >= Mathf.Abs(nx) * 0.85f && y >= 4) tArr.SetPixel(x, y, Color.white);
                else tArr.SetPixel(x, y, Color.clear);
            }
        }
        tArr.Apply();
        arrowFillSprite = Sprite.Create(tArr, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));

        // 4. Skull Sprite (32x32)
        Texture2D tSkull = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 17f));
                if (d <= 12f)
                {
                    // Eye sockets
                    bool leftEye = (Vector2.Distance(new Vector2(x, y), new Vector2(11f, 17f)) < 3f);
                    bool rightEye = (Vector2.Distance(new Vector2(x, y), new Vector2(20f, 17f)) < 3f);
                    if (leftEye || rightEye) tSkull.SetPixel(x, y, Color.clear);
                    else tSkull.SetPixel(x, y, Color.white);
                }
                else if (y <= 8 && Mathf.Abs(x - 15.5f) <= 7f)
                {
                    tSkull.SetPixel(x, y, Color.white);
                }
                else tSkull.SetPixel(x, y, Color.clear);
            }
        }
        tSkull.Apply();
        skullSprite = Sprite.Create(tSkull, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));

        // 5. Chest Sprite (32x32)
        Texture2D tChest = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                if (x >= 4 && x <= 27 && y >= 6 && y <= 25)
                {
                    if (y == 16 || (x >= 14 && x <= 17 && y >= 13 && y <= 19))
                        tChest.SetPixel(x, y, new Color(1f, 0.9f, 0.4f, 1f));
                    else
                        tChest.SetPixel(x, y, Color.white);
                }
                else tChest.SetPixel(x, y, Color.clear);
            }
        }
        tChest.Apply();
        chestSprite = Sprite.Create(tChest, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));

        // 6. Shrine Sprite (32x32)
        Texture2D tShrine = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                float dx = Mathf.Abs(x - 15.5f) / 14f;
                float dy = Mathf.Abs(y - 15.5f) / 14f;
                if (dx + dy <= 1f && (dx + dy >= 0.5f || (dx < 0.2f && dy < 0.2f)))
                    tShrine.SetPixel(x, y, Color.white);
                else tShrine.SetPixel(x, y, Color.clear);
            }
        }
        tShrine.Apply();
        shrineSprite = Sprite.Create(tShrine, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));

        // 7. Portal Sprite (32x32)
        Texture2D tPortal = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f));
                if (d <= 14f && (d >= 10f || d <= 5f))
                    tPortal.SetPixel(x, y, Color.white);
                else tPortal.SetPixel(x, y, Color.clear);
            }
        }
        tPortal.Apply();
        portalSprite = Sprite.Create(tPortal, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));

        // 8. Square Sliced Border Sprite (32x32 with 4px border)
        Texture2D tBorder = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                if (x < 3 || x >= 29 || y < 3 || y >= 29)
                    tBorder.SetPixel(x, y, Color.white);
                else
                    tBorder.SetPixel(x, y, new Color(1f, 1f, 1f, 0.25f));
            }
        }
        tBorder.Apply();
        squareBorderSprite = Sprite.Create(tBorder, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(4, 4, 4, 4));
    }
}
