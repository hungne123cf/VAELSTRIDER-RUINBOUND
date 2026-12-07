using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Rương chứa đồ trong Chế Độ Sinh Tồn (20 ô theo loại vật phẩm, không giới hạn số lượng mỗi loại,
/// không tính cân nặng, không rơi khi chết — chỉ rơi toàn bộ đồ nếu rương bị phá vỡ).
/// </summary>
public class SurvivalStorageChest : MonoBehaviour
{
    private SurvivalBuildPiece piece;
    private int[] storedItems;
    private Transform cachedPlayerTf;
    private Camera cachedMainCam;

    private static int ItemTypeCount => Enum.GetValues(typeof(SurvivalItemType)).Length;

    public void Bind(SurvivalBuildPiece owner)
    {
        piece = owner;
        EnsureArray();
    }

    private void EnsureArray()
    {
        int len = ItemTypeCount;
        if (storedItems == null || storedItems.Length != len)
        {
            int[] next = new int[len];
            if (storedItems != null)
                Array.Copy(storedItems, next, Mathf.Min(storedItems.Length, len));
            storedItems = next;
        }
    }

    public int GetCount(SurvivalItemType type)
    {
        EnsureArray();
        int idx = (int)type;
        return (idx >= 0 && idx < storedItems.Length) ? storedItems[idx] : 0;
    }

    public void AddItem(SurvivalItemType type, int amount)
    {
        if (amount <= 0) return;
        EnsureArray();
        int idx = (int)type;
        if (idx >= 0 && idx < storedItems.Length)
            storedItems[idx] += amount;
    }

    public bool TakeItem(SurvivalItemType type, int amount)
    {
        if (amount <= 0) return false;
        EnsureArray();
        int idx = (int)type;
        if (idx < 0 || idx >= storedItems.Length || storedItems[idx] < amount)
            return false;
        storedItems[idx] -= amount;
        return true;
    }

    public int[] ExportItems()
    {
        EnsureArray();
        return (int[])storedItems.Clone();
    }

    public void ImportItems(int[] data)
    {
        EnsureArray();
        if (data == null) return;
        int n = Mathf.Min(storedItems.Length, data.Length);
        for (int i = 0; i < n; i++)
            storedItems[i] = Mathf.Max(0, data[i]);
    }

    public void SetOpenVisual(bool open)
    {
        if (piece != null) piece.SetChestOpenVisual(open);
    }

    public void DropAllStoredItemsOnBreak()
    {
        EnsureArray();
        var types = (SurvivalItemType[])Enum.GetValues(typeof(SurvivalItemType));
        for (int i = 0; i < types.Length && i < storedItems.Length; i++)
        {
            int qty = storedItems[i];
            if (qty <= 0) continue;
            Vector3 offset = new Vector3(UnityEngine.Random.Range(-0.45f, 0.45f), UnityEngine.Random.Range(-0.35f, 0.35f), 0f);
            SurvivalLootDrop.Spawn(types[i], transform.position + offset, qty, 0.6f);
            storedItems[i] = 0;
        }
    }

    private void Update()
    {
        if (piece == null || PlayerHealth.IsPlayerDead || Time.timeScale <= 0.001f) return;
        if (SurvivalBuildModeUI.Instance != null && SurvivalBuildModeUI.Instance.IsBuildModeActive) return;
        if (SurvivalStorageChestUI.Instance != null && SurvivalStorageChestUI.Instance.IsOpen) return;
        if (SurvivalBedUI.Instance != null && SurvivalBedUI.Instance.IsOpen) return;
        if (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) return;
        if (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen) return;

        bool tapped = false;
        Vector2 screenPos = Vector2.zero;
        int pointerId = -1;

        if (Input.touchCount == 1 && Input.GetTouch(0).phase == TouchPhase.Began)
        {
            var t = Input.GetTouch(0);
            tapped = true;
            screenPos = t.position;
            pointerId = t.fingerId;
        }
        else if (Input.GetMouseButtonDown(0))
        {
            tapped = true;
            screenPos = Input.mousePosition;
        }

        if (!tapped) return;

        if (EventSystem.current != null)
        {
            bool overUI = pointerId >= 0
                ? EventSystem.current.IsPointerOverGameObject(pointerId)
                : EventSystem.current.IsPointerOverGameObject();
            if (overUI) return;
        }

        if (cachedMainCam == null) cachedMainCam = Camera.main;
        if (cachedMainCam == null) return;

        Vector3 wp = cachedMainCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -cachedMainCam.transform.position.z));
        wp.z = 0f;
        var chestSr = GetComponent<SpriteRenderer>();
        if (!SurvivalChair.IsTapInsideSpriteBounds(wp, chestSr, transform.position, 0.88f, 0.32f)) return;

        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayerTf = p.transform;
            else return;
        }

        if (Vector2.Distance(cachedPlayerTf.position, transform.position) <= 2.9f)
        {
            SurvivalStorageChestUI.EnsureInstance()?.OpenForChest(this);
        }
        else
        {
            SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                "Hãy lại gần Rương hơn để mở!",
                "Move closer to the Chest to open!"));
        }
    }
}

/// <summary>
/// Giao diện Rương Đồ Full Màn Hình (đồng bộ Paper UI Sinh Tồn):
/// - Cột trái: Túi Đồ của Player (20 loại vật phẩm).
/// - Cột phải: Rương Đồ (20 ô theo loại, không giới hạn số lượng, không tính cân nặng).
/// - Chạm chọn ô rồi bấm CHUYỂN +1 hoặc CHUYỂN TẤT CẢ.
/// - Bake sẵn vào Map4_CrimsonLair.unity qua SurvivalBuildingSceneBaker.
/// </summary>
public class SurvivalStorageChestUI : MonoBehaviour
{
    public static SurvivalStorageChestUI Instance { get; private set; }

    [SerializeField] private Canvas chestCanvas;
    [SerializeField] private GameObject rootPanel;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI bagHeaderText;
    [SerializeField] private TextMeshProUGUI chestHeaderText;
    [SerializeField] private TextMeshProUGUI selectionInfoText;
    [SerializeField] private Button moveOneBtn;
    [SerializeField] private TextMeshProUGUI moveOneBtnText;
    [SerializeField] private Button moveAllBtn;
    [SerializeField] private TextMeshProUGUI moveAllBtnText;
    [SerializeField] private Button closeBtn;
    [SerializeField] private TextMeshProUGUI closeBtnText;

    [SerializeField] private Button[] bagSlotButtons;
    [SerializeField] private Image[] bagSlotBorders;
    [SerializeField] private Image[] bagSlotIcons;
    [SerializeField] private TextMeshProUGUI[] bagSlotCounts;

    [SerializeField] private Button[] chestSlotButtons;
    [SerializeField] private Image[] chestSlotBorders;
    [SerializeField] private Image[] chestSlotIcons;
    [SerializeField] private TextMeshProUGUI[] chestSlotCounts;

    private SurvivalStorageChest activeChest;
    private SurvivalItemType selectedItem = SurvivalItemType.Wood;
    private bool hasSelection = false;
    private bool selectedFromBag = true;

    // Danh sách vật phẩm thực tế đang hiển thị ở từng ô (ô trống = -1, không hiện icon mờ!)
    private readonly int[] bagDisplayedTypes = new int[20];
    private readonly int[] chestDisplayedTypes = new int[20];

    // Kéo-thả vật phẩm kiểu Minecraft (cầm kéo thẳng từ Túi sang Rương hoặc ngược lại)
    private Image dragGhostImg;
    private RectTransform dragGhostRt;
    private bool isDragging = false;
    private bool dragFromBag = true;
    private SurvivalItemType dragItemType;
    private RectTransform bagGridAreaRt;
    private RectTransform chestGridAreaRt;

    private static readonly Color BorderSelected = new Color(0.95f, 0.78f, 0.30f, 1f);
    private static readonly Color BorderNormal   = new Color(0.38f, 0.31f, 0.23f, 0.95f);

    public bool IsOpen => rootPanel != null && rootPanel.activeSelf;

    public void RefreshIfOpen()
    {
        if (IsOpen && activeChest != null)
            RefreshUI();
    }

    public static SurvivalStorageChestUI EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalStorageChestUI>();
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
        WireCallbacks();
        if (rootPanel != null) rootPanel.SetActive(false);
        LocalizationManager.OnLanguageChanged += RefreshUI;
    }

    private void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= RefreshUI;
        if (Instance == this) Instance = null;
    }

    private void WireCallbacks()
    {
        if (moveOneBtn != null)
        {
            moveOneBtn.onClick.RemoveAllListeners();
            moveOneBtn.onClick.AddListener(TakeAllFromChest);
        }
        if (moveAllBtn != null)
        {
            moveAllBtn.onClick.RemoveAllListeners();
            moveAllBtn.onClick.AddListener(StoreAllFromBag);
        }
        if (closeBtn != null)
        {
            closeBtn.onClick.RemoveAllListeners();
            closeBtn.onClick.AddListener(Close);
        }

        EnsureDragHelpers();

        if (bagSlotButtons != null)
        {
            for (int i = 0; i < bagSlotButtons.Length; i++)
            {
                if (bagSlotButtons[i] == null) continue;
                int captured = i;
                bagSlotButtons[i].onClick.RemoveAllListeners();
                bagSlotButtons[i].onClick.AddListener(() => OnSlotClicked(captured, fromBag: true));
                AttachSlotDragHandler(bagSlotButtons[i].gameObject, captured, fromBag: true);
            }
        }
        if (chestSlotButtons != null)
        {
            for (int i = 0; i < chestSlotButtons.Length; i++)
            {
                if (chestSlotButtons[i] == null) continue;
                int captured = i;
                chestSlotButtons[i].onClick.RemoveAllListeners();
                chestSlotButtons[i].onClick.AddListener(() => OnSlotClicked(captured, fromBag: false));
                AttachSlotDragHandler(chestSlotButtons[i].gameObject, captured, fromBag: false);
            }
        }
    }

    private void EnsureDragHelpers()
    {
        if (dragGhostImg == null && rootPanel != null)
        {
            GameObject gObj = new GameObject("DragGhostIcon", typeof(RectTransform));
            gObj.transform.SetParent(rootPanel.transform, false);
            dragGhostRt = gObj.GetComponent<RectTransform>();
            dragGhostRt.sizeDelta = new Vector2(86f, 86f);
            dragGhostImg = gObj.AddComponent<Image>();
            dragGhostImg.preserveAspect = true;
            dragGhostImg.raycastTarget = false;
            gObj.SetActive(false);
        }
    }

    private void AttachSlotDragHandler(GameObject slotObj, int slotIdx, bool fromBag)
    {
        var drag = slotObj.GetComponent<ChestSlotDragHandler>();
        if (drag == null) drag = slotObj.AddComponent<ChestSlotDragHandler>();
        drag.Bind(this, slotIdx, fromBag);
    }

    internal void BeginSlotDrag(int slotIdx, bool fromBag, Vector2 screenPos)
    {
        int typeId = fromBag
            ? (slotIdx >= 0 && slotIdx < bagDisplayedTypes.Length ? bagDisplayedTypes[slotIdx] : -1)
            : (slotIdx >= 0 && slotIdx < chestDisplayedTypes.Length ? chestDisplayedTypes[slotIdx] : -1);
        if (typeId < 0) return;

        dragFromBag = fromBag;
        dragItemType = (SurvivalItemType)typeId;
        isDragging = true;

        EnsureDragHelpers();
        if (dragGhostImg != null)
        {
            dragGhostImg.sprite = SurvivalInventorySystem.GetItemSprite(dragItemType);
            dragGhostImg.gameObject.SetActive(true);
            UpdateDragPosition(screenPos);
        }
    }

    internal void UpdateDragPosition(Vector2 screenPos)
    {
        if (!isDragging || dragGhostRt == null) return;
        dragGhostRt.position = screenPos;
    }

    internal void EndSlotDrag(Vector2 screenPos)
    {
        if (!isDragging) return;
        isDragging = false;
        if (dragGhostImg != null) dragGhostImg.gameObject.SetActive(false);

        if (activeChest == null || rootPanel == null) return;

        // Nửa trái màn hình = Túi Đồ, nửa phải màn hình = Rương -> thả sang bên kia là chuyển nguyên chồng đồ!
        float midX = Screen.width * 0.5f;
        bool droppedOnChestSide = screenPos.x >= midX;

        if (dragFromBag && droppedOnChestSide)
        {
            selectedItem = dragItemType;
            selectedFromBag = true;
            hasSelection = true;
            TransferSelected(int.MaxValue);
        }
        else if (!dragFromBag && !droppedOnChestSide)
        {
            selectedItem = dragItemType;
            selectedFromBag = false;
            hasSelection = true;
            TransferSelected(int.MaxValue);
        }
    }

    private void OnSlotClicked(int slotIdx, bool fromBag)
    {
        int typeId = fromBag
            ? (slotIdx >= 0 && slotIdx < bagDisplayedTypes.Length ? bagDisplayedTypes[slotIdx] : -1)
            : (slotIdx >= 0 && slotIdx < chestDisplayedTypes.Length ? chestDisplayedTypes[slotIdx] : -1);
        if (typeId < 0)
        {
            hasSelection = false;
            RefreshUI();
            return;
        }
        selectedItem = (SurvivalItemType)typeId;
        selectedFromBag = fromBag;
        hasSelection = true;
        RefreshUI();
    }

    public void OpenForChest(SurvivalStorageChest chest)
    {
        if (chest == null) return;
        activeChest = chest;
        activeChest.SetOpenVisual(true);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
        if (rootPanel != null) rootPanel.SetActive(true);
        RefreshUI();
    }

    public void Close()
    {
        if (activeChest != null)
        {
            activeChest.SetOpenVisual(false);
            activeChest = null;
        }
        if (rootPanel != null) rootPanel.SetActive(false);
    }

    private void StoreAllFromBag()
    {
        if (activeChest == null) return;
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null) return;

        var types = (SurvivalItemType[])Enum.GetValues(typeof(SurvivalItemType));
        int totalMoved = 0;
        for (int i = 0; i < types.Length; i++)
        {
            int qty = inv.GetCount(types[i]);
            if (qty <= 0) continue;
            if (inv.ConsumeItem(types[i], qty))
            {
                activeChest.AddItem(types[i], qty);
                totalMoved += qty;
            }
        }

        if (totalMoved > 0)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
            SurvivalQuestEvents.Raise(SurvivalQuestEventType.ItemStored, totalMoved, -1);
            SurvivalWorldSaveManager.Instance?.SaveWorldState();
        }
        else if (SoundManager.Instance != null)
        {
            SoundManager.Instance.PlayError();
        }
        RefreshUI();
    }

    private void TakeAllFromChest()
    {
        if (activeChest == null) return;
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null) return;

        var types = (SurvivalItemType[])Enum.GetValues(typeof(SurvivalItemType));
        int totalMoved = 0;
        for (int i = 0; i < types.Length; i++)
        {
            int qty = activeChest.GetCount(types[i]);
            if (qty <= 0) continue;
            if (activeChest.TakeItem(types[i], qty))
            {
                inv.AddItemSilent(types[i], qty);
                totalMoved += qty;
            }
        }

        if (totalMoved > 0)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
            SurvivalWorldSaveManager.Instance?.SaveWorldState();
        }
        else if (SoundManager.Instance != null)
        {
            SoundManager.Instance.PlayError();
        }
        RefreshUI();
    }

    private void TransferSelected(int maxQty)
    {
        if (activeChest == null || !hasSelection) return;
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null) return;

        if (selectedFromBag)
        {
            int avail = inv.GetCount(selectedItem);
            int move = Mathf.Min(avail, maxQty);
            if (move <= 0)
            {
                if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
                return;
            }
            if (inv.ConsumeItem(selectedItem, move))
            {
                activeChest.AddItem(selectedItem, move);
                SurvivalQuestEvents.Raise(SurvivalQuestEventType.ItemStored, move, (int)selectedItem);
                SurvivalWorldSaveManager.Instance?.SaveWorldState();
            }
        }
        else
        {
            int avail = activeChest.GetCount(selectedItem);
            int move = Mathf.Min(avail, maxQty);
            if (move <= 0)
            {
                if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
                return;
            }
            if (activeChest.TakeItem(selectedItem, move))
            {
                inv.AddItemSilent(selectedItem, move);
                SurvivalWorldSaveManager.Instance?.SaveWorldState();
            }
        }

        if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
        RefreshUI();
    }

    private void RefreshUI()
    {
        if (!IsOpen || activeChest == null) return;
        var inv = SurvivalInventorySystem.Instance;

        if (titleText != null)
            titleText.text = LocalizationManager.T("RƯƠNG CHỨA ĐỒ (KHÔNG CÂN NẶNG)", "STORAGE CHEST (WEIGHT-FREE)");
        if (bagHeaderText != null)
            bagHeaderText.text = LocalizationManager.T("TÚI ĐỒ CỦA BẠN", "YOUR BAG");
        if (chestHeaderText != null)
            chestHeaderText.text = LocalizationManager.T("TRONG RƯƠNG (AN TOÀN KHI CHẾT)", "IN CHEST (SAFE ON DEATH)");
        if (closeBtnText != null)
            closeBtnText.text = LocalizationManager.T("ĐÓNG", "CLOSE");

        var types = (SurvivalItemType[])Enum.GetValues(typeof(SurvivalItemType));

        // 1. Gom các vật phẩm THỰC SỰ CÓ vào lưới Túi Đồ (ô trống để TRỐNG HOÀN TOÀN kiểu Minecraft, không hiện icon mờ!)
        for (int i = 0; i < 20; i++)
        {
            bagDisplayedTypes[i] = -1;
            chestDisplayedTypes[i] = -1;
        }

        int bagSlotIdx = 0;
        int chestSlotIdx = 0;
        for (int i = 0; i < types.Length; i++)
        {
            var t = types[i];
            int bQty = inv != null ? inv.GetCount(t) : 0;
            if (bQty > 0 && bagSlotIdx < 20)
                bagDisplayedTypes[bagSlotIdx++] = (int)t;

            int cQty = activeChest.GetCount(t);
            if (cQty > 0 && chestSlotIdx < 20)
                chestDisplayedTypes[chestSlotIdx++] = (int)t;
        }

        for (int i = 0; i < 20; i++)
        {
            // Ô Túi Đồ
            int bt = bagDisplayedTypes[i];
            bool hasBagItem = bt >= 0;
            if (bagSlotIcons != null && i < bagSlotIcons.Length && bagSlotIcons[i] != null)
            {
                bagSlotIcons[i].enabled = hasBagItem;
                if (hasBagItem)
                {
                    bagSlotIcons[i].sprite = SurvivalInventorySystem.GetItemSprite((SurvivalItemType)bt);
                    bagSlotIcons[i].color = Color.white;
                }
            }
            if (bagSlotCounts != null && i < bagSlotCounts.Length && bagSlotCounts[i] != null)
                bagSlotCounts[i].text = hasBagItem && inv != null ? inv.GetCount((SurvivalItemType)bt).ToString() : "";
            if (bagSlotBorders != null && i < bagSlotBorders.Length && bagSlotBorders[i] != null)
                bagSlotBorders[i].color = (hasSelection && selectedFromBag && hasBagItem && (int)selectedItem == bt) ? BorderSelected : BorderNormal;

            // Ô Rương Đồ
            int ct = chestDisplayedTypes[i];
            bool hasChestItem = ct >= 0;
            if (chestSlotIcons != null && i < chestSlotIcons.Length && chestSlotIcons[i] != null)
            {
                chestSlotIcons[i].enabled = hasChestItem;
                if (hasChestItem)
                {
                    chestSlotIcons[i].sprite = SurvivalInventorySystem.GetItemSprite((SurvivalItemType)ct);
                    chestSlotIcons[i].color = Color.white;
                }
            }
            if (chestSlotCounts != null && i < chestSlotCounts.Length && chestSlotCounts[i] != null)
                chestSlotCounts[i].text = hasChestItem ? activeChest.GetCount((SurvivalItemType)ct).ToString() : "";
            if (chestSlotBorders != null && i < chestSlotBorders.Length && chestSlotBorders[i] != null)
                chestSlotBorders[i].color = (hasSelection && !selectedFromBag && hasChestItem && (int)selectedItem == ct) ? BorderSelected : BorderNormal;
        }

        int srcQty = 0;
        if (hasSelection)
        {
            srcQty = selectedFromBag
                ? (inv != null ? inv.GetCount(selectedItem) : 0)
                : activeChest.GetCount(selectedItem);
            if (srcQty <= 0) hasSelection = false;
        }

        if (selectionInfoText != null)
        {
            selectionInfoText.text = LocalizationManager.T(
                "Kéo thả vật phẩm qua lại giữa Túi và Rương",
                "Drag & drop items between Bag and Chest");
        }

        // Bỏ nút Cất +1: thay bằng 2 nút toàn bộ rõ ràng: LẤY TẤT CẢ (xanh) & CẤT TẤT CẢ (vàng)
        bool hasAnyInBag = bagSlotIdx > 0;
        bool hasAnyInChest = chestSlotIdx > 0;

        if (moveOneBtnText != null)
            moveOneBtnText.text = LocalizationManager.T("LẤY TẤT CẢ", "TAKE ALL");
        if (moveAllBtnText != null)
            moveAllBtnText.text = LocalizationManager.T("CẤT TẤT CẢ", "STORE ALL");

        if (moveOneBtn != null) moveOneBtn.interactable = hasAnyInChest;
        if (moveAllBtn != null) moveAllBtn.interactable = hasAnyInBag;
    }

    // ─── DỰNG HIERARCHY CHUẨN CHO SCENE BAKER ───────────────────────────────

    public static GameObject BuildHierarchy(Transform parent, out SurvivalStorageChestUI ui)
    {
        GameObject canvasObj = new GameObject("SurvivalChest_Canvas");
        if (parent != null) canvasObj.transform.SetParent(parent, false);

        var canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30;

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasObj.AddComponent<GraphicRaycaster>();

        ui = canvasObj.AddComponent<SurvivalStorageChestUI>();
        ui.chestCanvas = canvas;

        GameObject root = new GameObject("ChestModalRoot", typeof(RectTransform));
        root.transform.SetParent(canvasObj.transform, false);
        var rRt = root.GetComponent<RectTransform>();
        rRt.anchorMin = Vector2.zero;
        rRt.anchorMax = Vector2.one;
        rRt.offsetMin = Vector2.zero;
        rRt.offsetMax = Vector2.zero;
        var backdrop = root.AddComponent<Image>();
        backdrop.color = new Color(0.06f, 0.05f, 0.04f, 0.92f);
        ui.rootPanel = root;

        // Khung chính giữa
        GameObject win = new GameObject("ChestWindow", typeof(RectTransform));
        win.transform.SetParent(root.transform, false);
        var wRt = win.GetComponent<RectTransform>();
        wRt.anchorMin = new Vector2(0.5f, 0.5f);
        wRt.anchorMax = new Vector2(0.5f, 0.5f);
        wRt.pivot = new Vector2(0.5f, 0.5f);
        wRt.sizeDelta = new Vector2(1580f, 860f);
        var wBg = win.AddComponent<Image>();
        wBg.color = new Color(0.16f, 0.13f, 0.10f, 0.98f);
        var wOl = win.AddComponent<Outline>();
        wOl.effectColor = new Color(0.78f, 0.64f, 0.36f, 0.95f);
        wOl.effectDistance = new Vector2(3f, -3f);

        ui.titleText = MakeText(win.transform, "Title", new Vector2(0f, 384f), new Vector2(1200f, 52f), 34f, FontStyles.Bold, new Color(0.98f, 0.91f, 0.68f));
        ui.bagHeaderText = MakeText(win.transform, "BagHeader", new Vector2(-390f, 318f), new Vector2(680f, 40f), 25f, FontStyles.Bold, new Color(0.92f, 0.88f, 0.78f));
        ui.chestHeaderText = MakeText(win.transform, "ChestHeader", new Vector2(390f, 318f), new Vector2(680f, 40f), 25f, FontStyles.Bold, new Color(0.96f, 0.84f, 0.54f));

        // 2 lưới 5x4 = 20 ô mỗi bên
        BuildGridSlots(win.transform, "BagSlot", -390f, 60f, out ui.bagSlotButtons, out ui.bagSlotBorders, out ui.bagSlotIcons, out ui.bagSlotCounts);
        BuildGridSlots(win.transform, "ChestSlot", 390f, 60f, out ui.chestSlotButtons, out ui.chestSlotBorders, out ui.chestSlotIcons, out ui.chestSlotCounts);

        // Thanh thao tác đáy
        ui.selectionInfoText = MakeText(win.transform, "SelectionInfo", new Vector2(0f, -262f), new Vector2(1200f, 42f), 25f, FontStyles.Bold, new Color(0.98f, 0.94f, 0.80f));
        ui.moveOneBtn = MakeButton(win.transform, "Btn_MoveOne", new Vector2(-280f, -346f), new Vector2(300f, 64f), new Color(0.22f, 0.56f, 0.34f, 1f), out ui.moveOneBtnText);
        ui.moveAllBtn = MakeButton(win.transform, "Btn_MoveAll", new Vector2(60f, -346f), new Vector2(300f, 64f), new Color(0.68f, 0.44f, 0.14f, 1f), out ui.moveAllBtnText);
        ui.closeBtn = MakeButton(win.transform, "Btn_CloseChest", new Vector2(400f, -346f), new Vector2(220f, 64f), new Color(0.58f, 0.18f, 0.18f, 1f), out ui.closeBtnText);

        ui.titleText.text = "RƯƠNG CHỨA ĐỒ";
        ui.bagHeaderText.text = "TÚI ĐỒ CỦA BẠN";
        ui.chestHeaderText.text = "TRONG RƯƠNG";
        ui.moveOneBtnText.text = "CẤT +1 VÀO RƯƠNG";
        ui.moveAllBtnText.text = "CẤT TẤT CẢ";
        ui.closeBtnText.text = "ĐÓNG";
        root.SetActive(false);

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(canvasObj);
        return canvasObj;
    }

    private static void BuildGridSlots(Transform parent, string prefix, float centerX, float centerY,
        out Button[] buttons, out Image[] borders, out Image[] icons, out TextMeshProUGUI[] counts)
    {
        const int cols = 5;
        const int rows = 4;
        const int total = 20;
        const float slotSize = 114f;
        const float gap = 14f;

        buttons = new Button[total];
        borders = new Image[total];
        icons = new Image[total];
        counts = new TextMeshProUGUI[total];

        float gridW = cols * slotSize + (cols - 1) * gap;
        float gridH = rows * slotSize + (rows - 1) * gap;
        float startX = centerX - gridW * 0.5f + slotSize * 0.5f;
        float startY = centerY + gridH * 0.5f - slotSize * 0.5f;

        for (int i = 0; i < total; i++)
        {
            int r = i / cols;
            int c = i % cols;
            float x = startX + c * (slotSize + gap);
            float y = startY - r * (slotSize + gap);

            GameObject slotObj = new GameObject($"{prefix}_{i}", typeof(RectTransform));
            slotObj.transform.SetParent(parent, false);
            var rt = slotObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(slotSize, slotSize);

            var borderImg = slotObj.AddComponent<Image>();
            borderImg.color = BorderNormal;
            var btn = slotObj.AddComponent<Button>();
            btn.targetGraphic = borderImg;

            GameObject inner = new GameObject("Inner", typeof(RectTransform));
            inner.transform.SetParent(slotObj.transform, false);
            var inRt = inner.GetComponent<RectTransform>();
            inRt.anchorMin = Vector2.zero;
            inRt.anchorMax = Vector2.one;
            inRt.offsetMin = new Vector2(3f, 3f);
            inRt.offsetMax = new Vector2(-3f, -3f);
            var inImg = inner.AddComponent<Image>();
            inImg.color = new Color(0.22f, 0.18f, 0.14f, 0.96f);
            inImg.raycastTarget = false;

            GameObject iconObj = new GameObject("Icon", typeof(RectTransform));
            iconObj.transform.SetParent(inner.transform, false);
            var iRt = iconObj.GetComponent<RectTransform>();
            iRt.anchorMin = new Vector2(0.14f, 0.18f);
            iRt.anchorMax = new Vector2(0.86f, 0.90f);
            iRt.offsetMin = Vector2.zero;
            iRt.offsetMax = Vector2.zero;
            var iImg = iconObj.AddComponent<Image>();
            iImg.preserveAspect = true;
            iImg.raycastTarget = false;

            GameObject cntObj = new GameObject("Count", typeof(RectTransform));
            cntObj.transform.SetParent(inner.transform, false);
            var cRt = cntObj.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 0f);
            cRt.anchorMax = new Vector2(1f, 0f);
            cRt.pivot = new Vector2(0.5f, 0f);
            cRt.anchoredPosition = new Vector2(0f, 3f);
            cRt.sizeDelta = new Vector2(-8f, 26f);
            var cTxt = cntObj.AddComponent<TextMeshProUGUI>();
            cTxt.fontSize = 20f;
            cTxt.fontStyle = FontStyles.Bold;
            cTxt.color = new Color(1f, 0.95f, 0.72f);
            cTxt.alignment = TextAlignmentOptions.BottomRight;
            cTxt.raycastTarget = false;

            buttons[i] = btn;
            borders[i] = borderImg;
            icons[i] = iImg;
            counts[i] = cTxt;
        }
    }

    private static TextMeshProUGUI MakeText(Transform parent, string name, Vector2 pos, Vector2 size, float fontSize, FontStyles style, Color col)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.transform.SetParent(parent, false);
        var rt = obj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var tmp = obj.AddComponent<TextMeshProUGUI>();
        tmp.fontSize = fontSize;
        tmp.fontStyle = style;
        tmp.color = col;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 15f;
        tmp.fontSizeMax = fontSize;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static Button MakeButton(Transform parent, string name, Vector2 pos, Vector2 size, Color bgCol, out TextMeshProUGUI label)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.transform.SetParent(parent, false);
        var rt = obj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = obj.AddComponent<Image>();
        img.color = bgCol;
        var btn = obj.AddComponent<Button>();
        btn.targetGraphic = img;

        GameObject lObj = new GameObject("Label", typeof(RectTransform));
        lObj.transform.SetParent(obj.transform, false);
        var lRt = lObj.GetComponent<RectTransform>();
        lRt.anchorMin = Vector2.zero;
        lRt.anchorMax = Vector2.one;
        lRt.offsetMin = new Vector2(8f, 4f);
        lRt.offsetMax = new Vector2(-8f, -4f);
        label = lObj.AddComponent<TextMeshProUGUI>();
        label.fontSize = 24f;
        label.fontStyle = FontStyles.Bold;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true;
        label.fontSizeMin = 15f;
        label.fontSizeMax = 24f;
        label.raycastTarget = false;
        return btn;
    }
}

/// <summary>
/// Hỗ trợ cầm kéo-thả (Drag & Drop) vật phẩm trực tiếp giữa Túi Đồ và Rương kiểu Minecraft.
/// </summary>
public class ChestSlotDragHandler : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    private SurvivalStorageChestUI owner;
    private int slotIndex;
    private bool isFromBag;

    public void Bind(SurvivalStorageChestUI ui, int index, bool fromBag)
    {
        owner = ui;
        slotIndex = index;
        isFromBag = fromBag;
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        owner?.BeginSlotDrag(slotIndex, isFromBag, eventData.position);
    }

    public void OnDrag(PointerEventData eventData)
    {
        owner?.UpdateDragPosition(eventData.position);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        owner?.EndSlotDrag(eventData.position);
    }
}
