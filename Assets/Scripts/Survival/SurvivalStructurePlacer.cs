using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Canh Vị Trí Đặt Công Trình (Placement Preview Mode)
/// - Khi bấm ĐẶT XUỐNG (Bàn Chế Tạo / Lửa Trại) trong Túi Đồ, bật bóng mờ (Ghost Preview) bám theo hướng nhân vật
///   và tự căn lưới 0.5m để xây căn cứ thẳng hàng đẹp mắt!
/// - Kiểm tra hợp lệ thời gian thực:
///   + Xanh lá = Đất trống hợp lệ (có thể bấm ĐẶT).
///   + Đỏ = Bị vướng cây / đá / tường / bàn khác / mặt hồ nước (khóa nút ĐẶT).
/// - Thanh xác nhận gọn gàng ở đáy màn hình (ĐẶT / HỦY), 100% song ngữ VI <-> EN, Mobile-First.
/// </summary>
public class SurvivalStructurePlacer : MonoBehaviour
{
    public static SurvivalStructurePlacer Instance { get; private set; }

    private bool isPlacing = false;
    private SurvivalItemType placingItem;
    private bool canPlaceHere = false;
    private Vector3 currentTargetPos;

    private Transform playerTf;
    private PlayerController playerCtrl;

    private GameObject ghostObj;
    private SpriteRenderer ghostSr;

    private Canvas placerCanvas;
    private GameObject actionBarObj;
    private Button confirmBtn;
    private Image confirmBtnBg;
    private TextMeshProUGUI confirmBtnText;
    private TextMeshProUGUI cancelBtnText;
    private TextMeshProUGUI hintBannerText;

    private static readonly Color GhostValidColor   = new Color(0.45f, 1.00f, 0.55f, 0.72f);
    private static readonly Color GhostInvalidColor = new Color(1.00f, 0.35f, 0.32f, 0.72f);
    private static readonly Color BtnValidBg        = new Color(0.20f, 0.62f, 0.30f, 1f);
    private static readonly Color BtnInvalidBg      = new Color(0.42f, 0.42f, 0.42f, 0.90f);

    public bool IsPlacing => isPlacing;

    public static SurvivalStructurePlacer EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalStructurePlacer>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalStructurePlacer");
        Instance = go.AddComponent<SurvivalStructurePlacer>();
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

        BuildGhostVisual();
        BuildPlacerUI();
        LocalizationManager.OnLanguageChanged += RefreshLocalizedTexts;
    }

    void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= RefreshLocalizedTexts;
        if (Instance == this) Instance = null;
        if (ghostObj != null) Destroy(ghostObj);
        if (placerCanvas != null) Destroy(placerCanvas.gameObject);
    }

    public void BeginPlacement(SurvivalItemType itemType)
    {
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null || inv.GetCount(itemType) <= 0) return;

        placingItem = itemType;
        isPlacing = true;

        if (ghostSr != null)
        {
            if (itemType == SurvivalItemType.CraftingTable)
                ghostSr.sprite = SurvivalCraftingTable.GetTableSprite();
            else if (itemType == SurvivalItemType.Campfire)
                ghostSr.sprite = SurvivalCampfire.GetOutSprite();
            else if (itemType == SurvivalItemType.Bed)
                ghostSr.sprite = SurvivalBuildPieceDatabase.GetPrimarySprite(SurvivalBuildPieceType.Bed);
            else if (itemType == SurvivalItemType.Chest)
                ghostSr.sprite = SurvivalBuildPieceDatabase.GetPrimarySprite(SurvivalBuildPieceType.Chest);
            ghostObj.transform.localScale = Vector3.one;
        }

        if (ghostObj != null) ghostObj.SetActive(true);
        if (actionBarObj != null) actionBarObj.SetActive(true);
        RefreshLocalizedTexts();
        UpdatePlacementPreview();
    }

    public void CancelPlacement()
    {
        isPlacing = false;
        if (ghostObj != null) ghostObj.SetActive(false);
        if (actionBarObj != null) actionBarObj.SetActive(false);
    }

    private void OnConfirmClicked()
    {
        if (!isPlacing || !canPlaceHere)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
            return;
        }

        var inv = SurvivalInventorySystem.Instance;
        if (inv == null || !inv.ConsumeItem(placingItem, 1))
        {
            CancelPlacement();
            return;
        }

        if (placingItem == SurvivalItemType.CraftingTable)
        {
            SurvivalCraftingTable.SpawnAt(currentTargetPos);
        }
        else if (placingItem == SurvivalItemType.Campfire)
        {
            SurvivalCampfire.SpawnAt(currentTargetPos);
        }
        else if (placingItem == SurvivalItemType.Bed || placingItem == SurvivalItemType.Chest)
        {
            var grid = SurvivalBuildingGrid.EnsureInstance();
            if (grid != null)
            {
                var pType = placingItem == SurvivalItemType.Bed
                    ? SurvivalBuildPieceType.Bed
                    : SurvivalBuildPieceType.Chest;
                Vector2Int cell = grid.WorldToCell(currentTargetPos);
                grid.PlacePiece(pType, cell, consumeMaterials: false, saveNow: false);
            }
        }

        if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
        SurvivalQuestEvents.Raise(SurvivalQuestEventType.Placed, 1, (int)placingItem);
        SurvivalWorldSaveManager.Instance?.SaveWorldState();

        // Nếu vẫn còn thêm cái nữa trong túi thì thoát gọn (tránh đặt lỡ tay 2 cái liên tiếp)
        CancelPlacement();
    }

    void Update()
    {
        bool modalBlocking =
            (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) ||
            (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy) ||
            (MobileControlsLayoutEditor.Instance != null);
        if (placerCanvas != null && placerCanvas.enabled == modalBlocking)
            placerCanvas.enabled = !modalBlocking;

        if (!isPlacing) return;

        if (PlayerHealth.IsPlayerDead || Time.timeScale <= 0.001f)
        {
            if (PlayerHealth.IsPlayerDead) CancelPlacement();
            return;
        }

        UpdatePlacementPreview();
    }

    private void UpdatePlacementPreview()
    {
        if (playerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
            {
                playerTf = p.transform;
                playerCtrl = p.GetComponent<PlayerController>();
            }
            else return;
        }

        Vector2 dir = playerCtrl != null ? playerCtrl.GetFacingDirection() : Vector2.down;
        if (dir.sqrMagnitude < 0.01f) dir = Vector2.down;
        dir.Normalize();

        // Vị trí mục tiêu phía trước mặt Player 1.55m, tự căn gọn vào lưới 0.5m cho thẳng hàng!
        Vector2 rawPos = (Vector2)playerTf.position + new Vector2(0f, 0.25f) + dir * 1.55f;
        float snapX = Mathf.Round(rawPos.x * 2f) * 0.5f;
        float snapY = Mathf.Round(rawPos.y * 2f) * 0.5f;
        currentTargetPos = new Vector3(snapX, snapY, 0f);

        canPlaceHere = CheckPositionValid(new Vector2(snapX, snapY));

        if (ghostObj != null)
        {
            ghostObj.transform.position = currentTargetPos;
        }
        if (ghostSr != null)
        {
            ghostSr.color = canPlaceHere ? GhostValidColor : GhostInvalidColor;
            ghostSr.sortingOrder = AutoDepthSort.GetSortingOrderForY(snapY, 5);
        }

        if (confirmBtn != null) confirmBtn.interactable = canPlaceHere;
        if (confirmBtnBg != null) confirmBtnBg.color = canPlaceHere ? BtnValidBg : BtnInvalidBg;
    }

    private bool CheckPositionValid(Vector2 pos)
    {
        // 0. Nếu đang ở trong Phòng Nội Thất nhà -> BẮT BUỘC vị trí đặt phải nằm gọn bên trong sàn phòng, cấm đặt xuyên tường ra khoảng đen!
        if (SurvivalIndoorDoorPortal.IsPlayerInHouseInterior)
        {
            if (!SurvivalHouseInteriorRoom.IsPointInsideAnyInteriorFloor(pos))
                return false;
        }

        // 1. Cấm đặt xuống giữa hồ nước
        if (InteractivePixelWater2D.IsAnyPointInWater(pos, 0.04f)) return false;

        // 2. Cấm đặt đè lên cây, đá, tường, thành cầu thang, bàn chế tạo khác
        Collider2D[] hits = Physics2D.OverlapBoxAll(pos + new Vector2(0f, 0.22f), new Vector2(0.92f, 0.52f), 0f);
        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i];
            if (col == null || col.isTrigger) continue;
            if (playerTf != null && (col.transform == playerTf || col.transform.IsChildOf(playerTf))) continue;
            return false;
        }

        // 3. Cấm đặt quá sát một Bàn Chế Tạo hoặc Lửa Trại đã có
        if (SurvivalBuildingGrid.Instance != null &&
            SurvivalBuildingGrid.Instance.HasStructureAt(SurvivalBuildingGrid.Instance.WorldToCell(pos)))
            return false;

        for (int i = 0; i < SurvivalCraftingTable.ActiveTables.Count; i++)
        {
            var t = SurvivalCraftingTable.ActiveTables[i];
            if (t != null && ((Vector2)t.transform.position - pos).sqrMagnitude < 1.20f * 1.20f) return false;
        }
        for (int i = 0; i < SurvivalCampfire.ActiveCampfires.Count; i++)
        {
            var c = SurvivalCampfire.ActiveCampfires[i];
            if (c != null && ((Vector2)c.transform.position - pos).sqrMagnitude < 1.15f * 1.15f) return false;
        }

        return true;
    }

    private void RefreshLocalizedTexts()
    {
        if (hintBannerText != null)
        {
            string itemName = SurvivalInventorySystem.GetItemNameVN(placingItem);
            hintBannerText.text = LocalizationManager.T(
                $"Di chuyển để canh vị trí đặt {itemName}",
                $"Move to aim placement for {itemName}");
        }
        if (confirmBtnText != null)
            confirmBtnText.text = LocalizationManager.T("ĐẶT", "PLACE");
        if (cancelBtnText != null)
            cancelBtnText.text = LocalizationManager.T("HỦY", "CANCEL");
    }

    private void BuildGhostVisual()
    {
        ghostObj = new GameObject("SurvivalPlacementGhost");
        ghostSr = ghostObj.AddComponent<SpriteRenderer>();
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) ghostSr.material = new Material(sh);
        ghostSr.sortingOrder = 15000;
        ghostObj.SetActive(false);
    }

    private void BuildPlacerUI()
    {
        GameObject canvasObj = new GameObject("SurvivalPlacer_Canvas");
        placerCanvas = canvasObj.AddComponent<Canvas>();
        placerCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        placerCanvas.sortingOrder = 26;

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasObj.AddComponent<GraphicRaycaster>();

        Color paperBg = new Color(0.93f, 0.87f, 0.74f, 0.96f);
        Color paperDark = new Color(0.24f, 0.16f, 0.08f, 1f);

        actionBarObj = new GameObject("PlacementActionBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        actionBarObj.transform.SetParent(canvasObj.transform, false);
        var rt = actionBarObj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, 34f);
        rt.sizeDelta = new Vector2(390f, 96f);
        actionBarObj.GetComponent<Image>().color = paperBg;
        var ol = actionBarObj.AddComponent<Outline>();
        ol.effectColor = paperDark;
        ol.effectDistance = new Vector2(3f, -3f);

        // Dòng hướng dẫn ngắn
        GameObject hObj = new GameObject("Hint", typeof(RectTransform), typeof(CanvasRenderer));
        hObj.transform.SetParent(actionBarObj.transform, false);
        var hRt = hObj.GetComponent<RectTransform>();
        hRt.anchorMin = new Vector2(0f, 1f); hRt.anchorMax = new Vector2(1f, 1f); hRt.pivot = new Vector2(0.5f, 1f);
        hRt.anchoredPosition = new Vector2(0f, -6f); hRt.sizeDelta = new Vector2(-16f, 26f);
        hintBannerText = hObj.AddComponent<TextMeshProUGUI>();
        hintBannerText.fontSize = 15f;
        hintBannerText.fontStyle = FontStyles.Bold;
        hintBannerText.alignment = TextAlignmentOptions.Center;
        hintBannerText.color = paperDark;

        // Nút ĐẶT (Xanh lá khi hợp lệ, xám khi bị cản)
        GameObject cBtnObj = CreateBarButton(actionBarObj.transform, "Btn_ConfirmPlace", new Vector2(-86f, 12f), new Vector2(156f, 44f), BtnValidBg, OnConfirmClicked, out confirmBtnText);
        confirmBtn = cBtnObj.GetComponent<Button>();
        confirmBtnBg = cBtnObj.GetComponent<Image>();

        // Nút HỦY
        CreateBarButton(actionBarObj.transform, "Btn_CancelPlace", new Vector2(86f, 12f), new Vector2(156f, 44f), new Color(0.74f, 0.28f, 0.24f, 1f), CancelPlacement, out cancelBtnText);

        actionBarObj.SetActive(false);

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(canvasObj);
    }

    private static GameObject CreateBarButton(Transform parent, string name, Vector2 pos, Vector2 size, Color bg, UnityEngine.Events.UnityAction onClick, out TextMeshProUGUI lbl)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0f); rt.anchorMax = new Vector2(0.5f, 0f); rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        go.GetComponent<Image>().color = bg;
        var ol = go.AddComponent<Outline>();
        ol.effectColor = new Color(0.20f, 0.14f, 0.08f, 1f);
        ol.effectDistance = new Vector2(2f, -2f);
        go.GetComponent<Button>().onClick.AddListener(onClick);

        GameObject tObj = new GameObject("Lbl", typeof(RectTransform), typeof(CanvasRenderer));
        tObj.transform.SetParent(go.transform, false);
        var tRt = tObj.GetComponent<RectTransform>();
        tRt.anchorMin = Vector2.zero; tRt.anchorMax = Vector2.one; tRt.sizeDelta = Vector2.zero;
        lbl = tObj.AddComponent<TextMeshProUGUI>();
        lbl.fontSize = 18f;
        lbl.fontStyle = FontStyles.Bold;
        lbl.alignment = TextAlignmentOptions.Center;
        lbl.color = Color.white;
        return go;
    }
}
