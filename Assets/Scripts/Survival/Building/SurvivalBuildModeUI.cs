using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Giao diện Xây Nhà Có Sẵn & Sửa Nhà Hư Hại (Survival Blueprint House Builder) chuẩn Mobile-First:
/// - Nút tròn Btn_SurvivalBuild (88x88) hiện khi đứng gần Bàn Chế Tạo (< 12m) HOẶC gần nhà bị hư hại (< 10m).
/// - Thanh Hotbar gọn sạch ở đáy màn hình gồm 6 mẫu nhà dựng sẵn (icon nhà riêng biệt + thời gian xây).
/// - Canh khung mặt bằng Xanh/Đỏ cả căn nhà trên bản đồ (theo hướng nhìn hoặc chạm 1 ngón) -> bấm XÂY -> tự thi công trong 3.5s - 10s!
/// - Khi đứng gần nhà bị quái/sét làm hư hại -> hiện nút SỬA NHÀ để khôi phục đúng các phần bị hỏng/vỡ!
/// </summary>
public class SurvivalBuildModeUI : MonoBehaviour
{
    public static SurvivalBuildModeUI Instance { get; private set; }

    [SerializeField] private Canvas buildCanvas;
    [SerializeField] private GameObject buildToggleBtnObj;
    [SerializeField] private Button buildToggleBtn;
    [SerializeField] private Image buildToggleRingImg;
    [SerializeField] private Image buildToggleIconImg;

    [SerializeField] private GameObject buildBarPanel;
    [SerializeField] private TextMeshProUGUI hintBannerText;
    [SerializeField] private Button placeBtn;
    [SerializeField] private Image placeBtnBg;
    [SerializeField] private TextMeshProUGUI placeBtnText;
    [SerializeField] private Button repairBtn;
    [SerializeField] private TextMeshProUGUI repairBtnText;
    [SerializeField] private Button exitBtn;
    [SerializeField] private TextMeshProUGUI exitBtnText;

    [SerializeField] private Button[] blueprintButtons;
    [SerializeField] private Image[] blueprintBorders;
    [SerializeField] private Image[] blueprintIcons;
    [SerializeField] private TextMeshProUGUI[] blueprintTimeTexts;

    public bool IsBuildModeActive { get; private set; }

    private SurvivalHouseBlueprintId selectedBlueprintId = SurvivalHouseBlueprintId.WoodHut;
    private Vector2Int targetOriginCell;
    private bool hasManualTapOrigin = false;
    private Vector2Int manualTapOrigin;
    private Vector3 manualTapPlayerPos;
    private bool canBuildCurrent = false;
    private bool hasNearbyDamagedHouse = false;
    private HouseRepairInfo nearbyRepairInfo;

    private GameObject footprintGhostObj;
    private SpriteRenderer footprintFillSr;
    private SpriteRenderer footprintDoorSr;
    private Transform cachedPlayerTf;
    private PlayerController cachedPlayerCtrl;
    private Camera cachedMainCam;
    private float proximityCheckTimer = 0f;
    private bool isNearWorkbench = false;

    private static readonly Color GhostValidColor   = new Color(0.32f, 0.96f, 0.48f, 0.44f);
    private static readonly Color GhostNoMatsColor  = new Color(0.98f, 0.78f, 0.22f, 0.44f);
    private static readonly Color GhostInvalidColor = new Color(0.98f, 0.28f, 0.26f, 0.44f);
    private static readonly Color BtnValidBg        = new Color(0.20f, 0.64f, 0.32f, 0.96f);
    private static readonly Color BtnInvalidBg      = new Color(0.34f, 0.34f, 0.36f, 0.88f);
    private static readonly Color SlotSelectedCol   = new Color(0.98f, 0.94f, 0.78f, 1f);
    private static readonly Color SlotNormalCol     = new Color(0.26f, 0.25f, 0.28f, 0.92f);
    private static readonly Color CostOkCol         = new Color(1.00f, 0.96f, 0.84f, 1f);
    private static readonly Color CostMissingCol    = new Color(1.00f, 0.42f, 0.38f, 1f);

    private static Sprite cachedFootprintSprite;

    public static SurvivalBuildModeUI EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalBuildModeUI>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = BuildHierarchy(null, out var ui);
        Instance = ui;
        return Instance;
    }

    private void Awake()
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

        if (buildCanvas == null) buildCanvas = GetComponent<Canvas>();
        if (buildCanvas != null)
        {
            buildCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            buildCanvas.sortingOrder = 28;
        }
        var raycaster = GetComponent<GraphicRaycaster>();
        if (raycaster == null) raycaster = gameObject.AddComponent<GraphicRaycaster>();
        raycaster.enabled = true;

        if (buildToggleBtn == null && buildToggleBtnObj != null)
            buildToggleBtn = buildToggleBtnObj.GetComponent<Button>();

        WireButtonCallbacks();
        ApplyRuntimeSprites();
        BuildFootprintGhost();

        if (buildBarPanel != null) buildBarPanel.SetActive(false);
        if (buildToggleBtnObj != null) buildToggleBtnObj.SetActive(false);
        if (repairBtn != null) repairBtn.gameObject.SetActive(false);

        LocalizationManager.OnLanguageChanged += RefreshLocalizedTexts;
        RefreshLocalizedTexts();
    }

    private void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= RefreshLocalizedTexts;
        if (footprintGhostObj != null) Destroy(footprintGhostObj);
        if (Instance == this) Instance = null;
    }

    private void WireButtonCallbacks()
    {
        if (buildToggleBtn != null)
        {
            buildToggleBtn.onClick.RemoveAllListeners();
            buildToggleBtn.onClick.AddListener(EnterBuildMode);
        }
        if (placeBtn != null)
        {
            placeBtn.onClick.RemoveAllListeners();
            placeBtn.onClick.AddListener(OnBuildClicked);
        }
        if (repairBtn != null)
        {
            repairBtn.onClick.RemoveAllListeners();
            repairBtn.onClick.AddListener(OnRepairClicked);
        }
        if (exitBtn != null)
        {
            exitBtn.onClick.RemoveAllListeners();
            exitBtn.onClick.AddListener(ExitBuildMode);
        }

        if (blueprintButtons != null)
        {
            for (int i = 0; i < blueprintButtons.Length; i++)
            {
                if (blueprintButtons[i] == null) continue;
                int captured = i;
                blueprintButtons[i].onClick.RemoveAllListeners();
                blueprintButtons[i].onClick.AddListener(() => SelectBlueprint((SurvivalHouseBlueprintId)captured));
            }
        }
    }

    private void ApplyRuntimeSprites()
    {
        if (buildToggleBtn != null && buildToggleBtn.image != null)
        {
            Sprite core = SoulslikeHUDStyler.GetActionButtonCoreSprite();
            if (core != null) buildToggleBtn.image.sprite = core;
            buildToggleBtn.image.raycastTarget = true;
            buildToggleBtn.interactable = true;
        }
        if (buildToggleRingImg != null)
        {
            Sprite ring = SoulslikeHUDStyler.GetActionButtonRingSprite();
            if (ring != null) buildToggleRingImg.sprite = ring;
            buildToggleRingImg.raycastTarget = false;
        }
        if (buildToggleIconImg != null)
        {
            buildToggleIconImg.sprite = SurvivalBuildPieceDatabase.GetBuildButtonIcon();
            buildToggleIconImg.preserveAspect = true;
            buildToggleIconImg.raycastTarget = false;
        }
        if (blueprintIcons != null)
        {
            for (int i = 0; i < blueprintIcons.Length && i < SurvivalHouseBlueprints.All.Length; i++)
            {
                if (blueprintIcons[i] != null)
                {
                    blueprintIcons[i].sprite = SurvivalHouseBlueprints.GetPreviewIcon((SurvivalHouseBlueprintId)i);
                    blueprintIcons[i].preserveAspect = true;
                }
            }
        }
    }

    private void BuildFootprintGhost()
    {
        footprintGhostObj = new GameObject("SurvivalHouseFootprintGhost");
        footprintFillSr = footprintGhostObj.AddComponent<SpriteRenderer>();
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) footprintFillSr.material = new Material(sh);
        footprintFillSr.sprite = GetFootprintSprite();
        footprintFillSr.sortingOrder = 15600;

        // Đánh dấu vị trí cửa chính ở cạnh đáy mặt bằng nhà
        GameObject doorMark = new GameObject("DoorMarker");
        doorMark.transform.SetParent(footprintGhostObj.transform, false);
        footprintDoorSr = doorMark.AddComponent<SpriteRenderer>();
        if (sh != null) footprintDoorSr.material = new Material(sh);
        footprintDoorSr.sprite = SurvivalBuildPieceDatabase.GetPrimarySprite(SurvivalBuildPieceType.DoorWood);
        footprintDoorSr.sortingOrder = 15605;

        footprintGhostObj.SetActive(false);
    }

    private static Sprite GetFootprintSprite()
    {
        if (cachedFootprintSprite != null) return cachedFootprintSprite;
        Texture2D tex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        Color[] px = new Color[32 * 32];
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                bool edge = x < 2 || x >= 30 || y < 2 || y >= 30;
                px[y * 32 + x] = edge ? new Color(1f, 1f, 1f, 1f) : new Color(1f, 1f, 1f, 0.55f);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, false);
        cachedFootprintSprite = Sprite.Create(tex, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f), 32f);
        return cachedFootprintSprite;
    }

    public void EnterBuildMode()
    {
        EnterBuildMode(selectedBlueprintId);
    }

    public void EnterBuildMode(SurvivalHouseBlueprintId initialId)
    {
        if (PlayerHealth.IsPlayerDead || SurvivalIndoorDoorPortal.IsPlayerIndoors) return;
        selectedBlueprintId = initialId;
        SurvivalBuildingGrid.EnsureInstance();
        SurvivalHouseBuilder.EnsureInstance();
        SurvivalStructurePlacer.Instance?.CancelPlacement();

        IsBuildModeActive = true;
        hasManualTapOrigin = false;
        if (buildBarPanel != null) buildBarPanel.SetActive(true);
        if (buildToggleBtnObj != null) buildToggleBtnObj.SetActive(false);
        if (footprintGhostObj != null) footprintGhostObj.SetActive(true);

        SelectBlueprint(selectedBlueprintId);
        RefreshSlotStates();
        UpdateFootprintPreview();
    }

    public void ExitBuildMode()
    {
        IsBuildModeActive = false;
        hasManualTapOrigin = false;
        if (buildBarPanel != null) buildBarPanel.SetActive(false);
        if (footprintGhostObj != null) footprintGhostObj.SetActive(false);
    }

    private void SelectBlueprint(SurvivalHouseBlueprintId id)
    {
        selectedBlueprintId = id;
        RefreshSlotStates();
        RefreshLocalizedTexts();
        UpdateFootprintPreview();
    }

    private void OnBuildClicked()
    {
        if (!IsBuildModeActive) return;
        var builder = SurvivalHouseBuilder.EnsureInstance();
        var def = SurvivalHouseBlueprints.Get(selectedBlueprintId);

        if (builder == null || !canBuildCurrent)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
            if (!SurvivalHouseBlueprints.HasEnoughMaterials(def))
            {
                SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                    $"Thiếu nguyên liệu! Cần {SurvivalHouseBlueprints.GetCostText(def)}.",
                    $"Not enough materials! Need {SurvivalHouseBlueprints.GetCostText(def)}."));
            }
            else
            {
                SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                    "Mặt bằng bị vướng cây/đá/nước/nhà khác! Hãy chọn chỗ đất trống rộng hơn.",
                    "Footprint blocked by trees/rocks/water/buildings! Pick a clearer spot."));
            }
            return;
        }

        if (builder.StartBuildingBlueprint(def, targetOriginCell))
        {
            ExitBuildMode();
        }
    }

    private void OnRepairClicked()
    {
        var builder = SurvivalHouseBuilder.Instance;
        if (builder == null || !hasNearbyDamagedHouse) return;
        if (builder.RepairHouse(nearbyRepairInfo))
        {
            hasNearbyDamagedHouse = false;
            if (repairBtn != null) repairBtn.gameObject.SetActive(false);
            RefreshSlotStates();
        }
    }

    private void Update()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;

        bool modalBlocking =
            (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) ||
            (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy) ||
            (MobileControlsLayoutEditor.Instance != null) ||
            (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) ||
            (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen) ||
            (SurvivalStorageChestUI.Instance != null && SurvivalStorageChestUI.Instance.IsOpen) ||
            (SurvivalBedUI.Instance != null && SurvivalBedUI.Instance.IsOpen);

        if (buildCanvas != null && buildCanvas.enabled == modalBlocking)
            buildCanvas.enabled = !modalBlocking;

        if (modalBlocking || Time.timeScale <= 0.001f) return;

        if (PlayerHealth.IsPlayerDead)
        {
            if (IsBuildModeActive) ExitBuildMode();
            if (buildToggleBtnObj != null && buildToggleBtnObj.activeSelf) buildToggleBtnObj.SetActive(false);
            return;
        }

        proximityCheckTimer -= Time.deltaTime;
        if (proximityCheckTimer <= 0f)
        {
            proximityCheckTimer = 0.25f;
            UpdateProximityAndRepairCheck();
        }

        if (!IsBuildModeActive)
        {
            if (buildToggleBtnObj != null && buildToggleBtnObj.activeSelf)
                buildToggleBtnObj.SetActive(false);
            return;
        }

        if (SurvivalIndoorDoorPortal.IsPlayerIndoors)
        {
            ExitBuildMode();
            return;
        }

        HandleMapTapPlacement();
        UpdateFootprintPreview();
    }

    private void UpdateProximityAndRepairCheck()
    {
        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
            {
                cachedPlayerTf = p.transform;
                cachedPlayerCtrl = p.GetComponent<PlayerController>();
            }
            else return;
        }

        bool inDeepWater = InteractivePixelWater2D.CurrentPlayerWaterDepth > 0.65f;
        bool indoors = SurvivalIndoorDoorPortal.IsPlayerIndoors;
        float radius = IsBuildModeActive
            ? SurvivalBuildPieceDatabase.WORKBENCH_BUILD_RADIUS + 2f
            : SurvivalBuildPieceDatabase.WORKBENCH_BUILD_RADIUS;
        float rSq = radius * radius;

        bool nearWb = false;
        if (!inDeepWater && !indoors)
        {
            Vector2 pPos = cachedPlayerTf.position;
            var tables = SurvivalCraftingTable.ActiveTables;
            for (int i = 0; i < tables.Count; i++)
            {
                var t = tables[i];
                if (t == null) continue;
                if (((Vector2)t.transform.position - pPos).sqrMagnitude <= rSq)
                {
                    nearWb = true;
                    break;
                }
            }
        }
        isNearWorkbench = nearWb;

        // Kiểm tra có căn nhà hư hại nào gần Player không (< 10m)
        var builder = SurvivalHouseBuilder.Instance;
        hasNearbyDamagedHouse = !inDeepWater && !indoors && builder != null &&
                                builder.TryFindDamagedHouseNear(cachedPlayerTf.position, 10f, out nearbyRepairInfo);

        // Nút xây nhà đã chuyển hẳn vào Sổ Tay Sinh Tồn (mục XÂY NHÀ) để HUD gọn sạch — luôn giữ ẩn nút nổi
        if (buildToggleBtnObj != null && buildToggleBtnObj.activeSelf)
            buildToggleBtnObj.SetActive(false);

        if (repairBtn != null)
        {
            bool showRepair = IsBuildModeActive && hasNearbyDamagedHouse;
            if (repairBtn.gameObject.activeSelf != showRepair)
                repairBtn.gameObject.SetActive(showRepair);
            if (showRepair && repairBtnText != null)
            {
                repairBtnText.text = LocalizationManager.T(
                    $"SỬA ({nearbyRepairInfo.woodCost}G/{nearbyRepairInfo.stoneCost}Đ)",
                    $"FIX ({nearbyRepairInfo.woodCost}W/{nearbyRepairInfo.stoneCost}S)");
            }
        }
    }

    private bool TryGetPointerDownScreenPos(out Vector2 screenPos)
    {
        screenPos = Vector2.zero;
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.touchCount == 1 && Input.GetTouch(0).phase == TouchPhase.Began)
        {
            screenPos = Input.GetTouch(0).position;
            return true;
        }
        if (Input.GetMouseButtonDown(0))
        {
            screenPos = Input.mousePosition;
            return true;
        }
#elif ENABLE_INPUT_SYSTEM
        if (UnityEngine.InputSystem.Touchscreen.current != null &&
            UnityEngine.InputSystem.Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
        {
            screenPos = UnityEngine.InputSystem.Touchscreen.current.primaryTouch.position.ReadValue();
            return true;
        }
        if (UnityEngine.InputSystem.Mouse.current != null &&
            UnityEngine.InputSystem.Mouse.current.leftButton.wasPressedThisFrame)
        {
            screenPos = UnityEngine.InputSystem.Mouse.current.position.ReadValue();
            return true;
        }
#endif
        return false;
    }

    private void HandleMapTapPlacement()
    {
        if (cachedPlayerTf == null) return;
        if (!TryGetPointerDownScreenPos(out Vector2 screenPos)) return;

        if (EventSystem.current != null)
        {
            if (EventSystem.current.IsPointerOverGameObject()) return;
            if (Input.touchCount > 0 && EventSystem.current.IsPointerOverGameObject(Input.GetTouch(0).fingerId)) return;
        }

        if (cachedMainCam == null) cachedMainCam = Camera.main;
        if (cachedMainCam == null) return;

        Vector3 wp = cachedMainCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -cachedMainCam.transform.position.z));
        wp.z = 0f;

        if (Vector2.Distance(wp, cachedPlayerTf.position) <= 8.5f)
        {
            var def = SurvivalHouseBlueprints.Get(selectedBlueprintId);
            manualTapOrigin = new Vector2Int(
                Mathf.FloorToInt(wp.x - def.width * 0.5f),
                Mathf.FloorToInt(wp.y - def.height * 0.5f));
            manualTapPlayerPos = cachedPlayerTf.position;
            hasManualTapOrigin = true;
        }
    }

    private void UpdateFootprintPreview()
    {
        if (cachedPlayerTf == null) return;
        var builder = SurvivalHouseBuilder.EnsureInstance();
        var def = SurvivalHouseBlueprints.Get(selectedBlueprintId);
        if (builder == null || def == null) return;

        if (hasManualTapOrigin && Vector2.Distance(cachedPlayerTf.position, manualTapPlayerPos) > 2.5f)
            hasManualTapOrigin = false;

        if (hasManualTapOrigin)
        {
            targetOriginCell = manualTapOrigin;
        }
        else
        {
            Vector2 dir = cachedPlayerCtrl != null ? cachedPlayerCtrl.GetFacingDirection() : Vector2.up;
            if (dir.sqrMagnitude < 0.01f) dir = Vector2.up;
            dir.Normalize();

            float pushDist = Mathf.Max(def.width, def.height) * 0.5f + 1.4f;
            Vector2 aimCenter = (Vector2)cachedPlayerTf.position + dir * pushDist;
            targetOriginCell = new Vector2Int(
                Mathf.FloorToInt(aimCenter.x - def.width * 0.5f),
                Mathf.FloorToInt(aimCenter.y - def.height * 0.5f));
        }

        bool validSpot = builder.CanPlaceBlueprint(def, targetOriginCell);
        bool hasMats = SurvivalHouseBlueprints.HasEnoughMaterials(def);
        canBuildCurrent = validSpot && hasMats;

        Vector3 centerWorld = new Vector3(targetOriginCell.x + def.width * 0.5f, targetOriginCell.y + def.height * 0.5f, 0f);
        if (footprintFillSr != null)
        {
            Sprite ext = SurvivalHouseBlueprints.GetExteriorSprite(def.id);
            if (ext != null && footprintFillSr.sprite != ext)
                footprintFillSr.sprite = ext;

            if (footprintGhostObj != null)
            {
                footprintGhostObj.transform.position = centerWorld;
                if (ext != null && ext.bounds.size.x > 0.01f && ext.bounds.size.y > 0.01f)
                {
                    footprintGhostObj.transform.localScale = new Vector3(
                        def.width / ext.bounds.size.x,
                        def.height / ext.bounds.size.y,
                        1f);
                }
                else
                {
                    footprintGhostObj.transform.localScale = new Vector3(def.width, def.height, 1f);
                }
            }

            // Xanh = đất trống & đủ đồ; Vàng = đất trống nhưng thiếu nguyên liệu; Đỏ = đất bị vướng vật cản
            footprintFillSr.color = !validSpot
                ? new Color(1f, 0.32f, 0.30f, 0.72f)
                : (hasMats ? new Color(0.55f, 1f, 0.62f, 0.78f) : new Color(1f, 0.85f, 0.35f, 0.74f));
        }
        if (footprintDoorSr != null)
        {
            footprintDoorSr.enabled = false; // Ảnh ngôi nhà 3/4 đã có sẵn cửa chính rõ ràng!
        }

        if (placeBtn != null) placeBtn.interactable = canBuildCurrent;
        if (placeBtnBg != null) placeBtnBg.color = canBuildCurrent ? BtnValidBg : BtnInvalidBg;
    }

    private void RefreshSlotStates()
    {
        int count = SurvivalHouseBlueprints.All.Length;
        for (int i = 0; i < count; i++)
        {
            var def = SurvivalHouseBlueprints.All[i];
            bool isSel = def.id == selectedBlueprintId;
            bool hasMats = SurvivalHouseBlueprints.HasEnoughMaterials(def);

            if (blueprintBorders != null && i < blueprintBorders.Length && blueprintBorders[i] != null)
            {
                blueprintBorders[i].color = isSel ? SlotSelectedCol : SlotNormalCol;
                blueprintBorders[i].transform.localScale = isSel ? new Vector3(1.08f, 1.08f, 1f) : Vector3.one;
            }
            if (blueprintIcons != null && i < blueprintIcons.Length && blueprintIcons[i] != null)
                blueprintIcons[i].color = hasMats ? Color.white : new Color(0.55f, 0.55f, 0.55f, 0.72f);
            if (blueprintTimeTexts != null && i < blueprintTimeTexts.Length && blueprintTimeTexts[i] != null)
            {
                blueprintTimeTexts[i].text = $"{def.buildDurationSeconds:0.#}s";
                blueprintTimeTexts[i].color = hasMats ? CostOkCol : CostMissingCol;
            }
        }
    }

    private void RefreshLocalizedTexts()
    {
        var def = SurvivalHouseBlueprints.Get(selectedBlueprintId);
        if (hintBannerText != null && def != null)
        {
            string name = LocalizationManager.T(def.nameVi, def.nameEn);
            string cost = SurvivalHouseBlueprints.GetCostText(def);
            bool ok = SurvivalHouseBlueprints.HasEnoughMaterials(def);
            hintBannerText.text = $"{name} ({def.width}x{def.height})  -  {cost}  -  {def.buildDurationSeconds:0.#}s";
            hintBannerText.color = ok ? CostOkCol : CostMissingCol;
        }
        if (placeBtnText != null) placeBtnText.text = LocalizationManager.T("XÂY", "BUILD");
        if (exitBtnText != null) exitBtnText.text = "X";
        RefreshSlotStates();
    }

    // ─── DỰNG HIERARCHY CHUẨN CHO SCENE BAKER ───────────────────────────────

    public static GameObject BuildHierarchy(Transform parent, out SurvivalBuildModeUI ui)
    {
        GameObject canvasObj = new GameObject("SurvivalBuildMode_Canvas");
        if (parent != null) canvasObj.transform.SetParent(parent, false);

        var canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 28;
        canvasObj.layer = 5;

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasObj.AddComponent<GraphicRaycaster>();

        ui = canvasObj.AddComponent<SurvivalBuildModeUI>();
        ui.buildCanvas = canvas;

        // 1. Nút tròn Btn_SurvivalBuild (88x88, dưới Btn_SurvivalBag)
        GameObject toggleObj = new GameObject("Btn_SurvivalBuild", typeof(RectTransform));
        toggleObj.transform.SetParent(canvasObj.transform, false);
        var tRt = toggleObj.GetComponent<RectTransform>();
        tRt.anchorMin = new Vector2(1f, 0f);
        tRt.anchorMax = new Vector2(1f, 0f);
        tRt.pivot = new Vector2(0.5f, 0.5f);
        tRt.anchoredPosition = new Vector2(-115f, 395f);
        tRt.sizeDelta = new Vector2(88f, 88f);

        var tBg = toggleObj.AddComponent<Image>();
        Sprite coreSpr = SoulslikeHUDStyler.GetActionButtonCoreSprite();
        if (coreSpr != null) tBg.sprite = coreSpr;
        tBg.color = new Color(0.08f, 0.10f, 0.14f, 0.94f);
        var tBtn = toggleObj.AddComponent<Button>();
        tBtn.targetGraphic = tBg;

        GameObject ringObj = new GameObject("Ring", typeof(RectTransform));
        ringObj.transform.SetParent(toggleObj.transform, false);
        var rRt = ringObj.GetComponent<RectTransform>();
        rRt.anchorMin = Vector2.zero;
        rRt.anchorMax = Vector2.one;
        rRt.offsetMin = Vector2.zero;
        rRt.offsetMax = Vector2.zero;
        var ringImg = ringObj.AddComponent<Image>();
        Sprite ringSpr = SoulslikeHUDStyler.GetActionButtonRingSprite();
        if (ringSpr != null) ringImg.sprite = ringSpr;
        ringImg.color = Color.white;
        ringImg.raycastTarget = false;

        GameObject iconObj = new GameObject("Icon", typeof(RectTransform));
        iconObj.transform.SetParent(toggleObj.transform, false);
        var iRt = iconObj.GetComponent<RectTransform>();
        iRt.anchorMin = new Vector2(0.18f, 0.18f);
        iRt.anchorMax = new Vector2(0.82f, 0.82f);
        iRt.offsetMin = Vector2.zero;
        iRt.offsetMax = Vector2.zero;
        var iconImg = iconObj.AddComponent<Image>();
        iconImg.sprite = SurvivalBuildPieceDatabase.GetBuildButtonIcon();
        iconImg.preserveAspect = true;
        iconImg.raycastTarget = false;

        ui.buildToggleBtnObj = toggleObj;
        ui.buildToggleBtn = tBtn;
        ui.buildToggleRingImg = ringImg;
        ui.buildToggleIconImg = iconImg;

        // 2. Thanh Hotbar chọn 6 kiểu nhà dựng sẵn (gọn sạch như Minecraft)
        GameObject barPanel = new GameObject("BuildModeBar", typeof(RectTransform));
        barPanel.transform.SetParent(canvasObj.transform, false);
        var bRt = barPanel.GetComponent<RectTransform>();
        bRt.anchorMin = new Vector2(0.5f, 0f);
        bRt.anchorMax = new Vector2(0.5f, 0f);
        bRt.pivot = new Vector2(0.5f, 0f);
        bRt.anchoredPosition = new Vector2(0f, 18f);
        bRt.sizeDelta = new Vector2(960f, 96f);

        var barBg = barPanel.AddComponent<Image>();
        barBg.color = new Color(0.10f, 0.10f, 0.12f, 0.86f);
        var barOl = barPanel.AddComponent<Outline>();
        barOl.effectColor = new Color(0.04f, 0.04f, 0.05f, 0.96f);
        barOl.effectDistance = new Vector2(3f, -3f);
        ui.buildBarPanel = barPanel;

        // 1 nhãn nổi gọn phía trên hotbar: Tên mẫu nhà + kích thước + chi phí + thời gian xây
        GameObject hintPill = new GameObject("SelectedHousePill", typeof(RectTransform));
        hintPill.transform.SetParent(barPanel.transform, false);
        var hpRt = hintPill.GetComponent<RectTransform>();
        hpRt.anchorMin = new Vector2(0.5f, 1f);
        hpRt.anchorMax = new Vector2(0.5f, 1f);
        hpRt.pivot = new Vector2(0.5f, 0f);
        hpRt.anchoredPosition = new Vector2(-80f, 8f);
        hpRt.sizeDelta = new Vector2(540f, 36f);
        var hpBg = hintPill.AddComponent<Image>();
        hpBg.color = new Color(0.08f, 0.08f, 0.10f, 0.82f);
        hpBg.raycastTarget = false;

        GameObject hintObj = new GameObject("HintBanner", typeof(RectTransform));
        hintObj.transform.SetParent(hintPill.transform, false);
        var hRt = hintObj.GetComponent<RectTransform>();
        hRt.anchorMin = Vector2.zero;
        hRt.anchorMax = Vector2.one;
        hRt.offsetMin = new Vector2(10f, 2f);
        hRt.offsetMax = new Vector2(-10f, -2f);
        var hintTxt = hintObj.AddComponent<TextMeshProUGUI>();
        hintTxt.fontSize = 21f;
        hintTxt.fontStyle = FontStyles.Bold;
        hintTxt.color = CostOkCol;
        hintTxt.alignment = TextAlignmentOptions.Center;
        hintTxt.enableAutoSizing = true;
        hintTxt.fontSizeMin = 13f;
        hintTxt.fontSizeMax = 21f;
        hintTxt.raycastTarget = false;
        ui.hintBannerText = hintTxt;

        // 6 ô vuông icon ngôi nhà mini sắc nét
        int count = SurvivalHouseBlueprints.All.Length;
        ui.blueprintButtons = new Button[count];
        ui.blueprintBorders = new Image[count];
        ui.blueprintIcons = new Image[count];
        ui.blueprintTimeTexts = new TextMeshProUGUI[count];

        float slotSz = 80f;
        float gap = 8f;
        float startX = -466f + slotSz * 0.5f;

        for (int i = 0; i < count; i++)
        {
            var def = SurvivalHouseBlueprints.All[i];
            GameObject slotObj = new GameObject($"HouseSlot_{i}", typeof(RectTransform));
            slotObj.transform.SetParent(barPanel.transform, false);
            var sRt = slotObj.GetComponent<RectTransform>();
            sRt.anchorMin = new Vector2(0.5f, 0.5f);
            sRt.anchorMax = new Vector2(0.5f, 0.5f);
            sRt.pivot = new Vector2(0.5f, 0.5f);
            sRt.anchoredPosition = new Vector2(startX + i * (slotSz + gap), 0f);
            sRt.sizeDelta = new Vector2(slotSz, slotSz);

            var borderImg = slotObj.AddComponent<Image>();
            borderImg.color = SlotNormalCol;
            var btn = slotObj.AddComponent<Button>();
            btn.targetGraphic = borderImg;

            GameObject innerObj = new GameObject("Inner", typeof(RectTransform));
            innerObj.transform.SetParent(slotObj.transform, false);
            var inRt = innerObj.GetComponent<RectTransform>();
            inRt.anchorMin = Vector2.zero;
            inRt.anchorMax = Vector2.one;
            inRt.offsetMin = new Vector2(4f, 4f);
            inRt.offsetMax = new Vector2(-4f, -4f);
            var inImg = innerObj.AddComponent<Image>();
            inImg.color = new Color(0.18f, 0.18f, 0.21f, 0.94f);
            inImg.raycastTarget = false;

            GameObject pIconObj = new GameObject("Icon", typeof(RectTransform));
            pIconObj.transform.SetParent(innerObj.transform, false);
            var piRt = pIconObj.GetComponent<RectTransform>();
            piRt.anchorMin = new Vector2(0.06f, 0.12f);
            piRt.anchorMax = new Vector2(0.94f, 0.96f);
            piRt.offsetMin = Vector2.zero;
            piRt.offsetMax = Vector2.zero;
            var piImg = pIconObj.AddComponent<Image>();
            piImg.sprite = SurvivalHouseBlueprints.GetPreviewIcon(def.id);
            piImg.preserveAspect = true;
            piImg.raycastTarget = false;

            GameObject timeObj = new GameObject("Time", typeof(RectTransform));
            timeObj.transform.SetParent(innerObj.transform, false);
            var tmRt = timeObj.GetComponent<RectTransform>();
            tmRt.anchorMin = new Vector2(0f, 0f);
            tmRt.anchorMax = new Vector2(1f, 0f);
            tmRt.pivot = new Vector2(0.5f, 0f);
            tmRt.anchoredPosition = new Vector2(0f, 1f);
            tmRt.sizeDelta = new Vector2(-4f, 20f);
            var tmTxt = timeObj.AddComponent<TextMeshProUGUI>();
            tmTxt.fontSize = 15f;
            tmTxt.fontStyle = FontStyles.Bold;
            tmTxt.color = CostOkCol;
            tmTxt.alignment = TextAlignmentOptions.BottomRight;
            tmTxt.outlineWidth = 0.25f;
            tmTxt.outlineColor = Color.black;
            tmTxt.text = $"{def.buildDurationSeconds:0.#}s";
            tmTxt.raycastTarget = false;

            ui.blueprintButtons[i] = btn;
            ui.blueprintBorders[i] = borderImg;
            ui.blueprintIcons[i] = piImg;
            ui.blueprintTimeTexts[i] = tmTxt;
        }

        // Nút hành động bên phải: XÂY / SỬA / X
        ui.placeBtn = CreateActionBtn(barPanel.transform, "Btn_BuildHouse", new Vector2(138f, 10f), new Vector2(128f, 76f), BtnValidBg, out ui.placeBtnBg, out ui.placeBtnText);
        ui.repairBtn = CreateActionBtn(barPanel.transform, "Btn_RepairHouse", new Vector2(288f, 10f), new Vector2(158f, 76f), new Color(0.76f, 0.48f, 0.14f, 0.96f), out _, out ui.repairBtnText);
        ui.exitBtn = CreateActionBtn(barPanel.transform, "Btn_ExitBuild", new Vector2(424f, 10f), new Vector2(68f, 76f), new Color(0.62f, 0.18f, 0.18f, 0.96f), out _, out ui.exitBtnText);

        ui.hintBannerText.text = "Chòi Gỗ (5x5) - 22 Gỗ + 2 Đá - 4s";
        ui.placeBtnText.text = "XÂY";
        ui.repairBtnText.text = "SỬA";
        ui.exitBtnText.text = "X";

        barPanel.SetActive(false);
        toggleObj.SetActive(false);

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(canvasObj);
        return canvasObj;
    }

    private static Button CreateActionBtn(Transform parent, string name, Vector2 pos, Vector2 size, Color bgCol, out Image bgImg, out TextMeshProUGUI txt)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.transform.SetParent(parent, false);
        var rt = obj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        bgImg = obj.AddComponent<Image>();
        bgImg.color = bgCol;
        var btn = obj.AddComponent<Button>();
        btn.targetGraphic = bgImg;

        GameObject tObj = new GameObject("Label", typeof(RectTransform));
        tObj.transform.SetParent(obj.transform, false);
        var tRt = tObj.GetComponent<RectTransform>();
        tRt.anchorMin = Vector2.zero;
        tRt.anchorMax = Vector2.one;
        tRt.offsetMin = new Vector2(6f, 2f);
        tRt.offsetMax = new Vector2(-6f, -2f);

        txt = tObj.AddComponent<TextMeshProUGUI>();
        txt.fontSize = 22f;
        txt.fontStyle = FontStyles.Bold;
        txt.color = Color.white;
        txt.alignment = TextAlignmentOptions.Center;
        txt.enableAutoSizing = true;
        txt.fontSizeMin = 13f;
        txt.fontSizeMax = 22f;
        txt.raycastTarget = false;
        return btn;
    }
}
