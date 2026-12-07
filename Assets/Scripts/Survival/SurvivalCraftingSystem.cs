using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Bàn Chế Tạo Đặt Trong Thế Giới Sinh Tồn (Minecraft Crafting Table)
/// - Hiển thị sprite Resources/Survival/Crafting/crafttable (64x64 Point) với Collider chân bàn & Y-sorting.
/// - Khi Player đứng gần (<= 2.7m), SurvivalCraftingSystem sẽ hiện nút tròn mở Lưới Chế Tạo 3x3!
/// - Đánh 3 nhát bằng Attack có thể đập thu hồi Bàn Chế Tạo trở lại Túi Đồ.
/// </summary>
public class SurvivalCraftingTable : MonoBehaviour
{
    public static readonly List<SurvivalCraftingTable> ActiveTables = new List<SurvivalCraftingTable>();
    private static Sprite cachedTableSprite;

    private int hitsTaken = 0;
    private float shakeTimer = 0f;
    private Vector3 basePos;

    public static Sprite GetTableSprite()
    {
        if (cachedTableSprite != null) return cachedTableSprite;
        Texture2D tex = Resources.Load<Texture2D>("Survival/Crafting/crafttable");
        if (tex != null)
        {
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            cachedTableSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.2f), 44f);
        }
        return cachedTableSprite;
    }

    public static SurvivalCraftingTable SpawnAt(Vector3 worldPos)
    {
        GameObject go = new GameObject("SurvivalCraftingTable");
        go.transform.position = new Vector3(worldPos.x, worldPos.y, 0f);

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GetTableSprite();
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) sr.material = new Material(sh);
        // Sắp xếp chiều sâu chuẩn 100% AutoDepthSort (không bị hiện tượng đứng đè lên mặt bàn!)
        sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(worldPos.y);

        // Collider bọc đủ toàn bộ mặt & chân bàn để Player không thể lấn chân lên mặt bàn!
        var col = go.AddComponent<BoxCollider2D>();
        col.offset = new Vector2(0f, 0.46f);
        col.size = new Vector2(1.18f, 0.84f);

        var tbl = go.AddComponent<SurvivalCraftingTable>();
        tbl.basePos = go.transform.position;
        return tbl;
    }

    void OnEnable()
    {
        if (!ActiveTables.Contains(this)) ActiveTables.Add(this);
    }

    void OnDisable()
    {
        ActiveTables.Remove(this);
    }

    void Update()
    {
        if (shakeTimer > 0f)
        {
            shakeTimer -= Time.deltaTime;
            float s = Mathf.Sin(shakeTimer * 48f) * 0.08f * (shakeTimer / 0.18f);
            transform.position = basePos + new Vector3(s, 0f, 0f);
            if (shakeTimer <= 0f) transform.position = basePos;
        }
    }

    public void OnHitByPlayer()
    {
        hitsTaken++;
        shakeTimer = 0.18f;
        if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();

        if (hitsTaken >= 3)
        {
            DestroyTableDropItem();
        }
    }

    public void DestroyByLightning()
    {
        DestroyTableDropItem();
    }

    private void DestroyTableDropItem()
    {
        SurvivalLootDrop.Spawn(SurvivalItemType.CraftingTable, basePos + new Vector3(0f, 0.3f, 0f), 1);
        Destroy(gameObject);
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }
}

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Chế Tạo Lưới 3x3 Kéo-Thả Chuẩn Minecraft (Survival Crafting System)
/// - Nút tròn viền đồng-vàng đồng bộ cụm chiêu (tùy chỉnh trong MobileControlsLayoutEditor) hiện khi đứng gần Bàn Chế Tạo.
/// - Người chơi TỰ KÉO-THẢ từng nguyên liệu từ dải Túi Đồ bên dưới vào 9 ô lưới 3x3 (hỗ trợ cả cảm ứng Android & chuột PC!).
/// - Sổ Công Thức bên trái cho phép xem bóng gợi ý vị trí xếp (không tự xếp hộ, giữ nguyên cảm giác tự tay xếp như Minecraft!).
/// - Đóng bảng chế tạo luôn trả lại 100% nguyên liệu còn trên lưới về Túi Đồ — không bao giờ mất đồ.
/// - 100% song ngữ VI <-> EN linh hoạt theo LocalizationManager.
/// </summary>
public class SurvivalCraftingSystem : MonoBehaviour
{
    public static SurvivalCraftingSystem Instance { get; private set; }

    private struct CraftRecipe
    {
        public SurvivalItemType outputItem;
        public int outputAmount;
        public bool shapeless;
        public SurvivalItemType?[] pattern; // 9 ô (row-major 0..8) nếu shaped
        public string hintVi;
        public string hintEn;
    }

    private static readonly SurvivalItemType[] DraggableMaterials = new SurvivalItemType[]
    {
        SurvivalItemType.Wood,
        SurvivalItemType.Iron,
        SurvivalItemType.Meat,
        SurvivalItemType.Fish,
        SurvivalItemType.OctopusMeat,
        SurvivalItemType.ShellfishMeat,
        SurvivalItemType.RareSeafood
    };

    private List<CraftRecipe> recipes;
    private readonly SurvivalItemType?[] gridItems = new SurvivalItemType?[9];
    private int selectedHintRecipeIdx = -1;
    private int matchedRecipeIdx = -1;

    // World & Player cache
    private Transform playerTf;
    private float probeTimer = 0f;
    private bool isNearTable = false;
    private SurvivalCampfire nearestCampfire = null;

    // UI References
    private Canvas craftCanvas;
    private GameObject craftBtnObj;
    private RectTransform craftBtnRt;
    private CanvasGroup craftBtnCg;
    private Image craftBtnIconImg;

    private GameObject modalPanel;
    private GameObject campfireModalPanel;
    private TextMeshProUGUI campfireTitleText;
    private TextMeshProUGUI campfireStatusText;
    private GameObject campfireRelightBtnObj;
    private TextMeshProUGUI campfireRelightBtnText;
    private readonly Dictionary<SurvivalItemType, TextMeshProUGUI> cookRowCountTexts = new Dictionary<SurvivalItemType, TextMeshProUGUI>();
    private readonly Dictionary<SurvivalItemType, TextMeshProUGUI> cookRowNameTexts = new Dictionary<SurvivalItemType, TextMeshProUGUI>();

    // Sổ Bách Khoa Mở 2 Trang Lật Qua Lật Lại (Humble Gift Paper UI Book Style!)
    private GameObject encyclopediaModalPanel;
    private TextMeshProUGUI encTitleText;
    private TextMeshProUGUI encCloseBtnText;
    private TextMeshProUGUI encLeftHeaderText;
    private TextMeshProUGUI encRightHeaderText;
    private TextMeshProUGUI encLeftPageNumText;
    private TextMeshProUGUI encRightPageNumText;
    private GameObject encPrevBtnObj;
    private GameObject encNextBtnObj;
    private TextMeshProUGUI encPrevBtnText;
    private TextMeshProUGUI encNextBtnText;
    private Transform encLeftPageContent;
    private Transform encRightPageContent;
    private RectTransform encFlipLeafRt;
    private Image encFlipLeafImg;
    private readonly List<RectTransform> encBookmarkTabRts = new List<RectTransform>();
    private readonly List<TextMeshProUGUI> encBookmarkTabLabels = new List<TextMeshProUGUI>();
    private int encCurrentSpread = 0; // 0 = Craft (p.1-2), 1 = Cooked (p.3-4), 2 = Materials (p.5-6)
    private bool encIsFlipping = false;
    private Coroutine encFlipCoroutine;
    private TextMeshProUGUI modalTitleText;
    private TextMeshProUGUI closeBtnText;
    private TextMeshProUGUI clearBtnText;
    private TextMeshProUGUI recipeHeaderText;
    private TextMeshProUGUI invStripLabelText;
    private TextMeshProUGUI craftActionBtnText;
    private TextMeshProUGUI outputNameText;

    private readonly RectTransform[] gridSlotRts = new RectTransform[9];
    private readonly Image[] gridItemImgs = new Image[9];
    private readonly Image[] gridGhostImgs = new Image[9];
    private Image outputIconImg;
    private Image outputSlotBg;
    private Button craftActionBtn;

    private readonly List<TextMeshProUGUI> recipeBtnLabels = new List<TextMeshProUGUI>();
    private readonly Dictionary<SurvivalItemType, TextMeshProUGUI> matCountTexts = new Dictionary<SurvivalItemType, TextMeshProUGUI>();

    // Drag ghost icon
    private GameObject dragGhostObj;
    private RectTransform dragGhostRt;
    private Image dragGhostImg;
    private bool isDraggingMaterial = false;
    private SurvivalItemType draggingMaterialType;

    public bool IsModalOpen => modalPanel != null && modalPanel.activeSelf;
    public bool IsAnyModalOpen =>
        (modalPanel != null && modalPanel.activeSelf) ||
        (encyclopediaModalPanel != null && encyclopediaModalPanel.activeSelf) ||
        (campfireModalPanel != null && campfireModalPanel.activeSelf);

    public static SurvivalCraftingSystem EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalCraftingSystem>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalCraftingSystem");
        Instance = go.AddComponent<SurvivalCraftingSystem>();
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

        InitRecipes();
        BuildCraftingUI();
        LocalizationManager.OnLanguageChanged += RefreshLocalizedTexts;
    }

    void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= RefreshLocalizedTexts;
        ReturnAllGridItemsToBag(false);
        if (Instance == this) Instance = null;
        if (craftCanvas != null) Destroy(craftCanvas.gameObject);
    }

    private void InitRecipes()
    {
        SurvivalItemType? W = SurvivalItemType.Wood;
        SurvivalItemType? S = SurvivalItemType.Iron; // Đá
        SurvivalItemType? M = SurvivalItemType.Meat; // Gợi ý minh họa cho Xiên Nướng
        SurvivalItemType? _ = null;

        recipes = new List<CraftRecipe>
        {
            // 1. Lửa Trại: Chụm 3 Gỗ quanh 1 Đá ở tâm
            new CraftRecipe
            {
                outputItem = SurvivalItemType.Campfire,
                outputAmount = 1,
                shapeless = false,
                pattern = new SurvivalItemType?[]
                {
                    _, W, _,
                    W, S, W,
                    _, _, _
                },
                hintVi = "Lửa Trại",
                hintEn = "Campfire"
            },
            // 2. Xiên Nướng (Shapeless: 1 Gỗ + 1 bất kỳ loại Thịt / Hải Sản nào đặt ở đâu trên lưới cũng được!)
            new CraftRecipe
            {
                outputItem = SurvivalItemType.CookedMeal,
                outputAmount = 1,
                shapeless = true,
                pattern = new SurvivalItemType?[]
                {
                    _, _, _,
                    W, M, _,
                    _, _, _
                },
                hintVi = "Xiên Nướng",
                hintEn = "Roast Skewer"
            },
            // 3. Giường Ngủ: 5 Gỗ + 1 Đá (hình chiếc giường 3x2: hàng trên Gỗ-Đá-Gỗ, hàng dưới Gỗ-Gỗ-Gỗ)
            new CraftRecipe
            {
                outputItem = SurvivalItemType.Bed,
                outputAmount = 1,
                shapeless = false,
                pattern = new SurvivalItemType?[]
                {
                    W, S, W,
                    W, W, W,
                    _, _, _
                },
                hintVi = "Giường Ngủ",
                hintEn = "Bed"
            },
            // 4. Rương Đồ: 8 Gỗ bao quanh 1 Đá ở tâm (chuẩn công thức Rương Minecraft 3x3)
            new CraftRecipe
            {
                outputItem = SurvivalItemType.Chest,
                outputAmount = 1,
                shapeless = false,
                pattern = new SurvivalItemType?[]
                {
                    W, W, W,
                    W, S, W,
                    W, W, W
                },
                hintVi = "Rương Đồ",
                hintEn = "Storage Chest"
            }
        };
    }

    void Update()
    {
        bool modalBlocking =
            (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) ||
            (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy) ||
            (MobileControlsLayoutEditor.Instance != null);
        if (craftCanvas != null && craftCanvas.enabled == modalBlocking)
            craftCanvas.enabled = !modalBlocking;

        if (Time.timeScale <= 0.001f || PlayerHealth.IsPlayerDead)
        {
            if (IsModalOpen && PlayerHealth.IsPlayerDead) CloseCraftingModal();
            return;
        }

        if (playerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) playerTf = p.transform;
            if (playerTf == null) return;
        }

        probeTimer -= Time.deltaTime;
        if (probeTimer <= 0f)
        {
            probeTimer = 0.18f;
            isNearTable = IsPlayerNearAnyCraftingTable();
            nearestCampfire = FindNearestCampfire();

            // BỎ nút tròn nổi Btn_SurvivalCraft — người chơi chạm thẳng trực tiếp vào Bàn Chế Tạo / Lửa Trại trong thế giới!
            if (craftBtnObj != null && craftBtnObj.activeSelf)
                craftBtnObj.SetActive(false);

            if (!isNearTable && IsModalOpen) CloseCraftingModal();
            if (nearestCampfire == null && campfireModalPanel != null && campfireModalPanel.activeSelf)
                campfireModalPanel.SetActive(false);
        }

        HandleDirectWorldTapInteract();
    }

    /// <summary>
    /// Chạm trực tiếp (Mobile Touch / PC Mouse) vào Bàn Chế Tạo hoặc Lửa Trại trong thế giới để mở ngay popup tương ứng!
    /// </summary>
    private void HandleDirectWorldTapInteract()
    {
        if (IsModalOpen) return;
        if (campfireModalPanel != null && campfireModalPanel.activeSelf) return;
        if (SurvivalRuneMosaicPuzzleUI.IsOpen) return;
        if (SurvivalStructurePlacer.Instance != null && SurvivalStructurePlacer.Instance.IsPlacing) return;

        bool pressed = false;
        Vector2 screenPos = Vector2.zero;
        int pointerId = -1;

#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.touchCount > 0)
        {
            UnityEngine.Touch t = Input.GetTouch(0);
            if (t.phase == UnityEngine.TouchPhase.Began)
            {
                pressed = true;
                screenPos = t.position;
                pointerId = t.fingerId;
            }
        }
        else if (Input.GetMouseButtonDown(0))
        {
            pressed = true;
            screenPos = Input.mousePosition;
            pointerId = -1;
        }
#elif ENABLE_INPUT_SYSTEM
        if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
        {
            pressed = true;
            screenPos = Touchscreen.current.primaryTouch.position.ReadValue();
            pointerId = Touchscreen.current.primaryTouch.touchId.ReadValue();
        }
        else if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            pressed = true;
            screenPos = Mouse.current.position.ReadValue();
            pointerId = -1;
        }
#endif

        if (!pressed) return;

        // Bỏ qua nếu người chơi đang chạm vào bất kỳ nút UI / Joystick nào trên HUD
        if (EventSystem.current != null)
        {
            if (pointerId >= 0 && EventSystem.current.IsPointerOverGameObject(pointerId)) return;
            if (pointerId < 0 && EventSystem.current.IsPointerOverGameObject()) return;
        }

        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 wPos = cam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -cam.transform.position.z));
        Vector2 tapWorld = new Vector2(wPos.x, wPos.y);
        Vector2 playerPos = playerTf.position;

        // 1. Kiểm tra chạm trực tiếp vào Bàn Chế Tạo
        for (int i = 0; i < SurvivalCraftingTable.ActiveTables.Count; i++)
        {
            var table = SurvivalCraftingTable.ActiveTables[i];
            if (table == null) continue;
            if (Vector2.Distance(tapWorld, (Vector2)table.transform.position) <= 1.15f)
            {
                if (Vector2.Distance(playerPos, (Vector2)table.transform.position) <= 3.8f)
                {
                    isNearTable = true;
                    if (campfireModalPanel != null) campfireModalPanel.SetActive(false);
                    OpenCraftingModal();
                }
                else
                {
                    DamagePopup.CreateText(table.transform.position + new Vector3(0f, 1.1f, 0f),
                        LocalizationManager.T("Lại gần hơn để dùng Bàn Chế Tạo!", "Move closer to use Crafting Table!"),
                        new Color(1f, 0.85f, 0.45f));
                }
                return;
            }
        }

        // 2. Kiểm tra chạm trực tiếp vào Lửa Trại / Bếp Lửa
        for (int i = 0; i < SurvivalCampfire.ActiveCampfires.Count; i++)
        {
            var fire = SurvivalCampfire.ActiveCampfires[i];
            if (fire == null) continue;
            if (Vector2.Distance(tapWorld, (Vector2)fire.transform.position) <= 1.15f)
            {
                if (Vector2.Distance(playerPos, (Vector2)fire.transform.position) <= 3.8f)
                {
                    nearestCampfire = fire;
                    if (IsModalOpen) CloseCraftingModal();
                    if (campfireModalPanel != null && !campfireModalPanel.activeSelf)
                        ToggleCampfireModal();
                }
                else
                {
                    DamagePopup.CreateText(fire.transform.position + new Vector3(0f, 1.1f, 0f),
                        LocalizationManager.T("Lại gần hơn để dùng Lửa Trại!", "Move closer to use Campfire!"),
                        new Color(1f, 0.85f, 0.45f));
                }
                return;
            }
        }
    }

    private SurvivalCampfire FindNearestCampfire()
    {
        if (playerTf == null || SurvivalCampfire.ActiveCampfires.Count == 0) return null;
        Vector2 p = playerTf.position;
        SurvivalCampfire best = null;
        float bestD2 = 3.85f * 3.85f;
        for (int i = 0; i < SurvivalCampfire.ActiveCampfires.Count; i++)
        {
            var c = SurvivalCampfire.ActiveCampfires[i];
            if (c == null) continue;
            float d2 = ((Vector2)c.transform.position - p).sqrMagnitude;
            if (d2 <= bestD2) { bestD2 = d2; best = c; }
        }
        return best;
    }

    private bool IsPlayerNearAnyCraftingTable()
    {
        if (playerTf == null || SurvivalCraftingTable.ActiveTables.Count == 0) return false;
        Vector2 p = playerTf.position;
        const float maxR2 = 3.85f * 3.85f;
        for (int i = 0; i < SurvivalCraftingTable.ActiveTables.Count; i++)
        {
            var t = SurvivalCraftingTable.ActiveTables[i];
            if (t == null) continue;
            if (((Vector2)t.transform.position - p).sqrMagnitude <= maxR2) return true;
        }
        return false;
    }

    // ─── MỞ / ĐÓNG BẢNG CHẾ TẠO 3x3 ────────────────────────────────────────

    public void ToggleCraftingModal()
    {
        if (isNearTable)
        {
            if (campfireModalPanel != null) campfireModalPanel.SetActive(false);
            if (modalPanel == null) return;
            if (modalPanel.activeSelf) CloseCraftingModal();
            else OpenCraftingModal();
        }
        else if (nearestCampfire != null)
        {
            if (IsModalOpen) CloseCraftingModal();
            ToggleCampfireModal();
        }
    }

    public void ToggleCampfireModal()
    {
        if (campfireModalPanel == null) return;
        bool next = !campfireModalPanel.activeSelf;
        campfireModalPanel.SetActive(next);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        if (next) RefreshCampfireModal();
    }

    private void RefreshCampfireModal()
    {
        if (campfireModalPanel == null || !campfireModalPanel.activeSelf) return;
        bool lit = nearestCampfire != null && nearestCampfire.IsLit;
        bool hasFuel = nearestCampfire != null && nearestCampfire.HasFuel;
        if (campfireTitleText != null)
            campfireTitleText.text = LocalizationManager.T("NẤU ĂN LỬA TRẠI", "CAMPFIRE COOKING");
        if (campfireStatusText != null)
        {
            if (lit)
            {
                campfireStatusText.text = LocalizationManager.T(
                    "Lửa đang cháy — Chọn thịt/hải sản sống để nướng chín!",
                    "Fire is lit — Tap raw meat/seafood to grill!");
                campfireStatusText.color = new Color(0.24f, 0.50f, 0.18f);
            }
            else if (hasFuel)
            {
                campfireStatusText.text = LocalizationManager.T(
                    "Đã có củi! Hãy đóng bảng và CHÉM 1 NHÁT vào bếp lửa để đánh lửa!",
                    "Wood loaded! Close & STRIKE the campfire once to spark a fire!");
                campfireStatusText.color = new Color(0.76f, 0.44f, 0.06f);
            }
            else
            {
                campfireStatusText.text = LocalizationManager.T(
                    "Bếp lửa đang tắt — Bấm CHO CỦI (1 Gỗ) rồi chém 1 nhát để nhóm lửa!",
                    "Campfire is unlit — Tap ADD WOOD (1 Wood), then strike to ignite!");
                campfireStatusText.color = new Color(0.76f, 0.22f, 0.16f);
            }
        }
        if (campfireRelightBtnObj != null) campfireRelightBtnObj.SetActive(!lit && !hasFuel);
        if (campfireRelightBtnText != null) campfireRelightBtnText.text = LocalizationManager.T("CHO CỦI (1 GỖ)", "ADD WOOD (1 WOOD)");

        var inv = SurvivalInventorySystem.Instance;
        if (inv != null)
        {
            foreach (var kv in cookRowCountTexts)
            {
                if (kv.Value != null) kv.Value.text = $"x{inv.GetCount(kv.Key)}";
            }
            foreach (var kv in cookRowNameTexts)
            {
                if (kv.Value != null)
                {
                    SurvivalItemType cooked = SurvivalInventorySystem.GetCookedVariant(kv.Key);
                    kv.Value.text = $"{SurvivalInventorySystem.GetItemNameVN(kv.Key)} → {SurvivalInventorySystem.GetItemNameVN(cooked)}";
                }
            }
        }
    }

    private void OnGrillRawItemClicked(SurvivalItemType rawType)
    {
        if (nearestCampfire == null || !nearestCampfire.IsLit)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
            RefreshCampfireModal();
            return;
        }
        // Đặt miếng thịt/hải sản lên vỉ Lửa Trại nướng trong 3.5s -> chín tự quăng ra xung quanh Lửa Trại!
        if (nearestCampfire.TryStartCooking(rawType))
        {
            RefreshCampfireModal();
        }
        else if (SoundManager.Instance != null)
        {
            SoundManager.Instance.PlayError();
        }
    }

    private void OnCampfireRelightClicked()
    {
        if (nearestCampfire != null && nearestCampfire.TryAddFirewood())
        {
            // Đóng bảng ngay để người chơi tiện tay vung kiếm chém 1 nhát đánh lửa!
            if (campfireModalPanel != null) campfireModalPanel.SetActive(false);
        }
    }

    public void OpenEncyclopediaModal()
    {
        OpenEncyclopediaAtSpread(encCurrentSpread);
    }

    public void OpenEncyclopediaAtSpread(int spreadIdx)
    {
        if (encyclopediaModalPanel == null) return;
        encCurrentSpread = Mathf.Clamp(spreadIdx, 0, ENC_TOTAL_SPREADS - 1);
        encyclopediaModalPanel.SetActive(true);
        if (encFlipCoroutine != null) { StopCoroutine(encFlipCoroutine); encFlipCoroutine = null; }
        encIsFlipping = false;
        if (encFlipLeafRt != null) encFlipLeafRt.gameObject.SetActive(false);
        RenderEncyclopediaSpread(encCurrentSpread);
    }

    public void RefreshEncyclopediaIfOpen()
    {
        if (encyclopediaModalPanel != null && encyclopediaModalPanel.activeSelf)
        {
            RenderEncyclopediaSpread(encCurrentSpread);
        }
    }

    public void CloseEncyclopediaModal()
    {
        if (encFlipCoroutine != null) { StopCoroutine(encFlipCoroutine); encFlipCoroutine = null; }
        encIsFlipping = false;
        if (encFlipLeafRt != null) encFlipLeafRt.gameObject.SetActive(false);
        if (encyclopediaModalPanel != null) encyclopediaModalPanel.SetActive(false);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
    }

    public void OpenCraftingModal()
    {
        if (modalPanel == null) return;
        modalPanel.SetActive(true);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        RefreshAllSlots();
    }

    public void CloseCraftingModal()
    {
        if (modalPanel == null) return;
        CancelDragVisual();
        ReturnAllGridItemsToBag(true);
        modalPanel.SetActive(false);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
    }

    // ─── KÉO-THẢ NGUYÊN LIỆU CHUẨN MINECRAFT ───────────────────────────────

    internal void BeginDragFromInventory(SurvivalItemType itemType, PointerEventData eventData)
    {
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null || inv.GetCount(itemType) <= 0)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
            return;
        }

        isDraggingMaterial = true;
        draggingMaterialType = itemType;

        if (dragGhostObj != null && dragGhostImg != null)
        {
            dragGhostImg.sprite = SurvivalInventorySystem.GetItemSprite(itemType);
            dragGhostObj.SetActive(true);
            UpdateDragGhostPosition(eventData);
        }
    }

    internal void UpdateDragFromInventory(PointerEventData eventData)
    {
        if (!isDraggingMaterial) return;
        UpdateDragGhostPosition(eventData);
    }

    internal void EndDragFromInventory(PointerEventData eventData)
    {
        if (!isDraggingMaterial) return;
        isDraggingMaterial = false;
        if (dragGhostObj != null) dragGhostObj.SetActive(false);

        // Kiểm tra xem ngón tay / chuột vừa thả trúng ô nào trong 9 ô lưới 3x3!
        int targetCell = FindGridCellUnderScreenPoint(eventData.position, eventData.pressEventCamera);
        if (targetCell >= 0)
        {
            TryPlaceMaterialInCell(targetCell, draggingMaterialType);
        }
    }

    private void CancelDragVisual()
    {
        isDraggingMaterial = false;
        if (dragGhostObj != null) dragGhostObj.SetActive(false);
    }

    private void UpdateDragGhostPosition(PointerEventData eventData)
    {
        if (dragGhostRt == null || craftCanvas == null) return;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            craftCanvas.GetComponent<RectTransform>(),
            eventData.position,
            eventData.pressEventCamera,
            out Vector2 localPt);
        dragGhostRt.anchoredPosition = localPt;
    }

    private int FindGridCellUnderScreenPoint(Vector2 screenPos, Camera cam)
    {
        for (int i = 0; i < 9; i++)
        {
            if (gridSlotRts[i] != null && RectTransformUtility.RectangleContainsScreenPoint(gridSlotRts[i], screenPos, cam))
                return i;
        }
        return -1;
    }

    private void TryPlaceMaterialInCell(int cellIdx, SurvivalItemType itemType)
    {
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null || cellIdx < 0 || cellIdx >= 9) return;

        // Nếu ô đó đang có nguyên liệu cũ -> trả nguyên liệu cũ về túi trước!
        if (gridItems[cellIdx].HasValue)
        {
            inv.AddItemSilent(gridItems[cellIdx].Value, 1);
            gridItems[cellIdx] = null;
        }

        if (inv.ConsumeItem(itemType, 1))
        {
            gridItems[cellIdx] = itemType;
            if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
            RefreshAllSlots();
        }
    }

    private void OnGridCellClicked(int cellIdx)
    {
        if (cellIdx < 0 || cellIdx >= 9 || !gridItems[cellIdx].HasValue) return;
        var inv = SurvivalInventorySystem.Instance;
        if (inv != null) inv.AddItemSilent(gridItems[cellIdx].Value, 1);
        gridItems[cellIdx] = null;
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        RefreshAllSlots();
    }

    private void ReturnAllGridItemsToBag(bool refreshUi)
    {
        var inv = SurvivalInventorySystem.Instance;
        bool returnedAny = false;
        for (int i = 0; i < 9; i++)
        {
            if (gridItems[i].HasValue)
            {
                if (inv != null) inv.AddItemSilent(gridItems[i].Value, 1);
                gridItems[i] = null;
                returnedAny = true;
            }
        }
        if (refreshUi && returnedAny) RefreshAllSlots();
    }

    private void OnClearGridClicked()
    {
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        ReturnAllGridItemsToBag(true);
    }

    private void OnRecipeHintClicked(int idx)
    {
        selectedHintRecipeIdx = (selectedHintRecipeIdx == idx) ? -1 : idx;
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        RefreshAllSlots();
    }

    // ─── KHỚP CÔNG THỨC 3x3 & CHẾ TẠO THÀNH PHẨM ───────────────────────────

    private int EvaluateMatchingRecipe()
    {
        for (int r = 0; r < recipes.Count; r++)
        {
            var rec = recipes[r];
            if (rec.shapeless)
            {
                // Xiên Nướng: đúng 1 Gỗ + đúng 1 bất kỳ loại Thịt/Hải sản (tổng đúng 2 ô có đồ)
                int woodCount = 0;
                int rawMeatCount = 0;
                int otherCount = 0;
                for (int i = 0; i < 9; i++)
                {
                    if (!gridItems[i].HasValue) continue;
                    var t = gridItems[i].Value;
                    if (t == SurvivalItemType.Wood) woodCount++;
                    else if (IsRawMeatOrSeafood(t)) rawMeatCount++;
                    else otherCount++;
                }
                if (woodCount == 1 && rawMeatCount == 1 && otherCount == 0) return r;
            }
            else if (MatchesShapedPattern(rec.pattern))
            {
                return r;
            }
        }
        return -1;
    }

    private static bool IsRawMeatOrSeafood(SurvivalItemType t)
    {
        return t == SurvivalItemType.Meat ||
               t == SurvivalItemType.Fish ||
               t == SurvivalItemType.OctopusMeat ||
               t == SurvivalItemType.ShellfishMeat ||
               t == SurvivalItemType.RareSeafood;
    }

    private bool MatchesShapedPattern(SurvivalItemType?[] pattern)
    {
        // Hỗ trợ dịch chuyển hình công thức trong lưới 3x3 giống hệt Minecraft (ví dụ đặt Lửa Trại hàng trên hay hàng dưới đều khớp!)
        GetPatternBounds(pattern, out int pMinR, out int pMaxR, out int pMinC, out int pMaxC);
        GetPatternBounds(gridItems, out int gMinR, out int gMaxR, out int gMinC, out int gMaxC);
        if (gMinR > gMaxR) return false; // Lưới trống

        int pH = pMaxR - pMinR + 1;
        int pW = pMaxC - pMinC + 1;
        int gH = gMaxR - gMinR + 1;
        int gW = gMaxC - gMinC + 1;
        if (pH != gH || pW != gW) return false;

        for (int r = 0; r < pH; r++)
        {
            for (int c = 0; c < pW; c++)
            {
                var pVal = pattern[(pMinR + r) * 3 + (pMinC + c)];
                var gVal = gridItems[(gMinR + r) * 3 + (gMinC + c)];
                if (pVal != gVal) return false;
            }
        }
        return true;
    }

    private static void GetPatternBounds(SurvivalItemType?[] arr, out int minR, out int maxR, out int minC, out int maxC)
    {
        minR = 3; maxR = -1; minC = 3; maxC = -1;
        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                if (arr[r * 3 + c].HasValue)
                {
                    if (r < minR) minR = r;
                    if (r > maxR) maxR = r;
                    if (c < minC) minC = c;
                    if (c > maxC) maxC = c;
                }
            }
        }
    }

    private void OnCraftExecuteClicked()
    {
        if (matchedRecipeIdx < 0 || matchedRecipeIdx >= recipes.Count) return;
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null) return;

        var rec = recipes[matchedRecipeIdx];
        // Tiêu thụ sạch nguyên liệu đang đặt trên lưới 3x3
        for (int i = 0; i < 9; i++) gridItems[i] = null;

        inv.AddItemSilent(rec.outputItem, rec.outputAmount);
        SurvivalQuestEvents.Raise(SurvivalQuestEventType.Crafted, rec.outputAmount, (int)rec.outputItem);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayItemPickup();

        if (playerTf != null)
        {
            DamagePopup.CreateText(
                playerTf.position + new Vector3(0f, 1.95f, 0f),
                $"+{rec.outputAmount} {SurvivalInventorySystem.GetItemNameVN(rec.outputItem)}",
                new Color(0.45f, 0.98f, 0.62f));
        }

        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        RefreshAllSlots();
    }

    private void RefreshAllSlots()
    {
        var inv = SurvivalInventorySystem.Instance;

        // 1. Cập nhật 9 ô lưới 3x3 + bóng gợi ý từ Sổ Công Thức (nếu đang chọn xem gợi ý)
        SurvivalItemType?[] hintPat = (selectedHintRecipeIdx >= 0 && selectedHintRecipeIdx < recipes.Count)
            ? recipes[selectedHintRecipeIdx].pattern
            : null;

        for (int i = 0; i < 9; i++)
        {
            if (gridItemImgs[i] != null)
            {
                if (gridItems[i].HasValue)
                {
                    gridItemImgs[i].sprite = SurvivalInventorySystem.GetItemSprite(gridItems[i].Value);
                    gridItemImgs[i].enabled = true;
                }
                else
                {
                    gridItemImgs[i].enabled = false;
                }
            }

            if (gridGhostImgs[i] != null)
            {
                if (!gridItems[i].HasValue && hintPat != null && hintPat[i].HasValue)
                {
                    gridGhostImgs[i].sprite = SurvivalInventorySystem.GetItemSprite(hintPat[i].Value);
                    gridGhostImgs[i].enabled = true;
                }
                else
                {
                    gridGhostImgs[i].enabled = false;
                }
            }
        }

        // 2. Kiểm tra thành phẩm
        matchedRecipeIdx = EvaluateMatchingRecipe();
        bool canCraft = matchedRecipeIdx >= 0;
        if (outputIconImg != null)
        {
            if (canCraft)
            {
                outputIconImg.sprite = SurvivalInventorySystem.GetItemSprite(recipes[matchedRecipeIdx].outputItem);
                outputIconImg.enabled = true;
            }
            else
            {
                outputIconImg.enabled = false;
            }
        }
        if (outputSlotBg != null)
            outputSlotBg.color = canCraft ? new Color(0.76f, 0.92f, 0.72f, 1f) : new Color(0.84f, 0.78f, 0.65f, 1f);
        if (outputNameText != null)
            outputNameText.text = canCraft
                ? SurvivalInventorySystem.GetItemNameVN(recipes[matchedRecipeIdx].outputItem)
                : LocalizationManager.T("Kéo nguyên liệu vào", "Drag materials here");
        if (craftActionBtn != null) craftActionBtn.interactable = canCraft;

        // 3. Cập nhật số lượng nguyên liệu còn lại trong dải Túi Đồ bên dưới
        if (inv != null)
        {
            foreach (var kv in matCountTexts)
            {
                if (kv.Value != null) kv.Value.text = $"x{inv.GetCount(kv.Key)}";
            }
        }
    }

    private void RefreshLocalizedTexts()
    {
        if (modalTitleText != null)
            modalTitleText.text = LocalizationManager.T("BÀN CHẾ TẠO (3x3)", "CRAFTING TABLE (3x3)");
        if (closeBtnText != null)
            closeBtnText.text = LocalizationManager.T("ĐÓNG", "CLOSE");
        if (clearBtnText != null)
            clearBtnText.text = LocalizationManager.T("XÓA LƯỚI", "CLEAR");
        if (recipeHeaderText != null)
            recipeHeaderText.text = LocalizationManager.T("SỔ CÔNG THỨC", "RECIPE BOOK");
        if (invStripLabelText != null)
            invStripLabelText.text = LocalizationManager.T(
                "GIỮ & KÉO NGUYÊN LIỆU VÀO LƯỚI 3x3 (CHẠM Ô ĐỂ LẤY LẠI)",
                "DRAG MATERIALS INTO 3x3 GRID (TAP CELL TO RETURN)");
        if (craftActionBtnText != null)
            craftActionBtnText.text = LocalizationManager.T("CHẾ TẠO", "CRAFT");

        for (int i = 0; i < recipeBtnLabels.Count && i < recipes.Count; i++)
        {
            if (recipeBtnLabels[i] != null)
                recipeBtnLabels[i].text = LocalizationManager.T(recipes[i].hintVi, recipes[i].hintEn);
        }
        RefreshAllSlots();
        if (encyclopediaModalPanel != null && encyclopediaModalPanel.activeSelf)
            RenderEncyclopediaSpread(encCurrentSpread);
    }

    // ─── DỰNG UI BÀN CHẾ TẠO 3x3 + NÚT TRÒN TƯƠNG TÁC ──────────────────────

    private void BuildCraftingUI()
    {
        GameObject canvasObj = new GameObject("SurvivalCrafting_Canvas");
        craftCanvas = canvasObj.AddComponent<Canvas>();
        craftCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        craftCanvas.sortingOrder = 26;

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasObj.AddComponent<GraphicRaycaster>();

        // 1. Nút tròn đồng-vàng mở Bàn Chế Tạo (chỉ hiện khi đứng gần Bàn Chế Tạo!)
        craftBtnObj = new GameObject("Btn_SurvivalCraft", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        craftBtnObj.transform.SetParent(canvasObj.transform, false);
        craftBtnRt = craftBtnObj.GetComponent<RectTransform>();
        craftBtnRt.anchorMin = new Vector2(1f, 0f);
        craftBtnRt.anchorMax = new Vector2(1f, 0f);
        craftBtnRt.pivot = new Vector2(0.5f, 0.5f);
        craftBtnRt.sizeDelta = new Vector2(88f, 88f);
        craftBtnCg = craftBtnObj.GetComponent<CanvasGroup>();

        var coreImg = craftBtnObj.GetComponent<Image>();
        Sprite coreSpr = SoulslikeHUDStyler.GetActionButtonCoreSprite();
        if (coreSpr != null) coreImg.sprite = coreSpr;
        coreImg.color = new Color(0.14f, 0.11f, 0.08f, 0.96f);

        var openBtn = craftBtnObj.AddComponent<Button>();
        openBtn.targetGraphic = coreImg;
        openBtn.onClick.AddListener(ToggleCraftingModal);

        GameObject ringObj = new GameObject("RingFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        ringObj.transform.SetParent(craftBtnObj.transform, false);
        var rRt = ringObj.GetComponent<RectTransform>();
        rRt.anchorMin = Vector2.zero; rRt.anchorMax = Vector2.one; rRt.sizeDelta = Vector2.zero;
        var rImg = ringObj.GetComponent<Image>();
        rImg.sprite = SoulslikeHUDStyler.GetActionButtonRingSprite();
        rImg.raycastTarget = false;

        GameObject icObj = new GameObject("CraftIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        icObj.transform.SetParent(craftBtnObj.transform, false);
        var icRt = icObj.GetComponent<RectTransform>();
        icRt.anchorMin = new Vector2(0.18f, 0.18f); icRt.anchorMax = new Vector2(0.82f, 0.82f);
        icRt.offsetMin = Vector2.zero; icRt.offsetMax = Vector2.zero;
        var icImg = icObj.GetComponent<Image>();
        icImg.sprite = SurvivalCraftingTable.GetTableSprite();
        icImg.preserveAspect = true;
        icImg.raycastTarget = false;
        craftBtnIconImg = icImg;

        ApplyCustomControlLayout();
        craftBtnObj.SetActive(false);

        // 2. Modal Bàn Chế Tạo 3x3 Paper UI Book FULL MÀN HÌNH (đồng bộ Túi Đồ Sinh Tồn!)
        Color paperBg = new Color(0.93f, 0.87f, 0.74f, 0.98f);
        Color paperDark = new Color(0.24f, 0.16f, 0.08f, 1f);
        Color slotBg = new Color(0.84f, 0.77f, 0.63f, 1f);

        modalPanel = CreatePanel(canvasObj.transform, "CraftingTableModal",
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(0.06f, 0.04f, 0.03f, 0.86f));
        modalPanel.GetComponent<RectTransform>().offsetMin = Vector2.zero;
        modalPanel.GetComponent<RectTransform>().offsetMax = Vector2.zero;

        GameObject craftInner = CreatePanel(modalPanel.transform, "CraftFullFrame",
            new Vector2(0.035f, 0.045f), new Vector2(0.965f, 0.955f), new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, paperBg);
        craftInner.GetComponent<RectTransform>().offsetMin = Vector2.zero;
        craftInner.GetComponent<RectTransform>().offsetMax = Vector2.zero;
        AddOutline(craftInner, paperDark, 5f);

        modalTitleText = CreateText(craftInner.transform, "Title",
            LocalizationManager.T("BÀN CHẾ TẠO (3x3)", "CRAFTING TABLE (3x3)"),
            36, paperDark, new Vector2(0f, -20f), new Vector2(680f, 48f), TextAlignmentOptions.Center);
        modalTitleText.rectTransform.anchorMin = new Vector2(0.5f, 1f);
        modalTitleText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        modalTitleText.rectTransform.pivot = new Vector2(0.5f, 1f);
        modalTitleText.fontStyle = FontStyles.Bold;

        GameObject closeObj = CreateButton(craftInner.transform, "Btn_Close",
            LocalizationManager.T("ĐÓNG", "CLOSE"),
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-26f, -18f), new Vector2(150f, 52f), new Color(0.76f, 0.28f, 0.24f), Color.white, CloseCraftingModal);
        closeBtnText = closeObj.GetComponentInChildren<TextMeshProUGUI>();
        if (closeBtnText != null) closeBtnText.fontSize = 18f;

        // Đường kẻ phân cách header
        CreatePanel(craftInner.transform, "HeaderDivider",
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -84f), new Vector2(-52f, 3f), new Color(0.52f, 0.39f, 0.24f, 0.65f));

        // 2A. Sổ Công Thức bên trái (chiếm trọn cột trái 28% chiều rộng, phóng to dễ bấm trên Mobile!)
        GameObject bookPanel = CreatePanel(craftInner.transform, "RecipeBookPanel",
            new Vector2(0.025f, 0.265f), new Vector2(0.305f, 0.885f), new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(0.88f, 0.81f, 0.68f, 1f));
        bookPanel.GetComponent<RectTransform>().offsetMin = Vector2.zero;
        bookPanel.GetComponent<RectTransform>().offsetMax = Vector2.zero;
        AddOutline(bookPanel, paperDark, 3f);

        recipeHeaderText = CreateText(bookPanel.transform, "Header",
            LocalizationManager.T("SỔ CÔNG THỨC", "RECIPE BOOK"),
            24, paperDark, new Vector2(0f, -14f), new Vector2(440f, 34f), TextAlignmentOptions.Center);
        recipeHeaderText.rectTransform.anchorMin = new Vector2(0.5f, 1f);
        recipeHeaderText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        recipeHeaderText.rectTransform.pivot = new Vector2(0.5f, 1f);
        recipeHeaderText.fontStyle = FontStyles.Bold;

        recipeBtnLabels.Clear();
        int recipeCount = Mathf.Max(1, recipes.Count);
        float recipeZoneTop = 0.89f;
        float recipeZoneBottom = 0.04f;
        float recipeSlice = (recipeZoneTop - recipeZoneBottom) / recipeCount;
        for (int i = 0; i < recipes.Count; i++)
        {
            int captured = i;
            float yMax = recipeZoneTop - i * recipeSlice - 0.012f;
            float yMin = recipeZoneTop - (i + 1) * recipeSlice + 0.012f;
            GameObject rBtn = CreatePanel(bookPanel.transform, "Recipe_" + i,
                new Vector2(0.045f, yMin), new Vector2(0.955f, yMax), new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, new Color(0.95f, 0.90f, 0.79f, 1f));
            rBtn.GetComponent<RectTransform>().offsetMin = Vector2.zero;
            rBtn.GetComponent<RectTransform>().offsetMax = Vector2.zero;
            AddOutline(rBtn, paperDark, 2f);
            var btn = rBtn.AddComponent<Button>();
            btn.onClick.AddListener(() => OnRecipeHintClicked(captured));

            GameObject ri = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            ri.transform.SetParent(rBtn.transform, false);
            var riRt = ri.GetComponent<RectTransform>();
            riRt.anchorMin = new Vector2(0f, 0.5f); riRt.anchorMax = new Vector2(0f, 0.5f); riRt.pivot = new Vector2(0f, 0.5f);
            riRt.anchoredPosition = new Vector2(18f, 0f); riRt.sizeDelta = new Vector2(76f, 76f);
            var riImg = ri.GetComponent<Image>();
            riImg.sprite = SurvivalInventorySystem.GetItemSprite(recipes[i].outputItem);
            riImg.preserveAspect = true;
            riImg.raycastTarget = false;

            var rLbl = CreateText(rBtn.transform, "Lbl",
                LocalizationManager.T(recipes[i].hintVi, recipes[i].hintEn),
                22, paperDark, Vector2.zero, Vector2.zero, TextAlignmentOptions.MidlineLeft);
            rLbl.rectTransform.anchorMin = new Vector2(0f, 0f);
            rLbl.rectTransform.anchorMax = new Vector2(1f, 1f);
            rLbl.rectTransform.offsetMin = new Vector2(108f, 6f);
            rLbl.rectTransform.offsetMax = new Vector2(-14f, -6f);
            rLbl.fontStyle = FontStyles.Bold;
            rLbl.enableAutoSizing = true;
            rLbl.fontSizeMin = 15f;
            rLbl.fontSizeMax = 22f;
            rLbl.raycastTarget = false;
            recipeBtnLabels.Add(rLbl);
        }

        // 2B. Lưới Chế Tạo 3x3 ở giữa (9 ô lớn phóng to sắc nét, căn giữa hoàn hảo!)
        GameObject gridZone = new GameObject("GridZone", typeof(RectTransform));
        gridZone.transform.SetParent(craftInner.transform, false);
        var gzRt = gridZone.GetComponent<RectTransform>();
        gzRt.anchorMin = new Vector2(0.32f, 0.265f);
        gzRt.anchorMax = new Vector2(0.69f, 0.885f);
        gzRt.offsetMin = Vector2.zero;
        gzRt.offsetMax = Vector2.zero;

        const float cellSize = 154f;
        const float cellGap = 14f;
        float gridTotalW = 3f * cellSize + 2f * cellGap;
        float gridLeft = -gridTotalW * 0.5f + cellSize * 0.5f;
        float gridTopY = cellSize + cellGap + 26f;

        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                int idx = r * 3 + c;
                float cx = gridLeft + c * (cellSize + cellGap);
                float cy = gridTopY - r * (cellSize + cellGap);

                GameObject cellObj = CreatePanel(gridZone.transform, "GridSlot_" + idx,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(cx, cy), new Vector2(cellSize, cellSize), slotBg);
                AddOutline(cellObj, paperDark, 3.5f);
                gridSlotRts[idx] = cellObj.GetComponent<RectTransform>();

                int capturedIdx = idx;
                var cellBtn = cellObj.AddComponent<Button>();
                cellBtn.onClick.AddListener(() => OnGridCellClicked(capturedIdx));

                // Bóng gợi ý mờ (khi người chơi bấm xem Sổ Công Thức)
                GameObject gObj = new GameObject("Ghost", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                gObj.transform.SetParent(cellObj.transform, false);
                var gRt = gObj.GetComponent<RectTransform>();
                gRt.anchorMin = new Vector2(0.14f, 0.14f); gRt.anchorMax = new Vector2(0.86f, 0.86f);
                gRt.offsetMin = Vector2.zero; gRt.offsetMax = Vector2.zero;
                var gImg = gObj.GetComponent<Image>();
                gImg.color = new Color(1f, 1f, 1f, 0.34f);
                gImg.preserveAspect = true;
                gImg.raycastTarget = false;
                gImg.enabled = false;
                gridGhostImgs[idx] = gImg;

                // Icon nguyên liệu thật người chơi đã kéo vào
                GameObject itObj = new GameObject("Item", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                itObj.transform.SetParent(cellObj.transform, false);
                var itRt = itObj.GetComponent<RectTransform>();
                itRt.anchorMin = new Vector2(0.12f, 0.12f); itRt.anchorMax = new Vector2(0.88f, 0.88f);
                itRt.offsetMin = Vector2.zero; itRt.offsetMax = Vector2.zero;
                var itImg = itObj.GetComponent<Image>();
                itImg.preserveAspect = true;
                itImg.raycastTarget = false;
                itImg.enabled = false;
                gridItemImgs[idx] = itImg;
            }
        }

        // Nút XÓA LƯỚI căn giữa ngay dưới lưới 3x3
        GameObject clearObj = CreateButton(gridZone.transform, "Btn_ClearGrid",
            LocalizationManager.T("XÓA LƯỚI", "CLEAR"),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, gridTopY - 2f * (cellSize + cellGap) - cellSize * 0.5f - 36f),
            new Vector2(210f, 48f), new Color(0.55f, 0.42f, 0.28f), Color.white, OnClearGridClicked);
        clearBtnText = clearObj.GetComponentInChildren<TextMeshProUGUI>();
        if (clearBtnText != null) clearBtnText.fontSize = 18f;

        // 2C. Mũi tên -> + Ô Thành Phẩm bên phải (rộng rãi, sắc nét, nút CHẾ TẠO to dễ bấm!)
        GameObject outZone = new GameObject("OutputZone", typeof(RectTransform));
        outZone.transform.SetParent(craftInner.transform, false);
        var ozRt = outZone.GetComponent<RectTransform>();
        ozRt.anchorMin = new Vector2(0.695f, 0.265f);
        ozRt.anchorMax = new Vector2(0.975f, 0.885f);
        ozRt.offsetMin = Vector2.zero;
        ozRt.offsetMax = Vector2.zero;

        var arrowTxt = CreateText(outZone.transform, "Arrow", "→", 68, paperDark,
            new Vector2(18f, 52f), new Vector2(84f, 84f), TextAlignmentOptions.Center);
        arrowTxt.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        arrowTxt.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        arrowTxt.rectTransform.pivot = new Vector2(0f, 0.5f);
        arrowTxt.fontStyle = FontStyles.Bold;

        GameObject outSlot = CreatePanel(outZone.transform, "OutputSlot",
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(36f, 66f), new Vector2(186f, 186f), slotBg);
        AddOutline(outSlot, paperDark, 4.5f);
        outputSlotBg = outSlot.GetComponent<Image>();
        var outSlotBtn = outSlot.AddComponent<Button>();
        outSlotBtn.onClick.AddListener(OnCraftExecuteClicked);

        GameObject outIc = new GameObject("OutIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        outIc.transform.SetParent(outSlot.transform, false);
        var oRt = outIc.GetComponent<RectTransform>();
        oRt.anchorMin = new Vector2(0.14f, 0.14f); oRt.anchorMax = new Vector2(0.86f, 0.86f);
        oRt.offsetMin = Vector2.zero; oRt.offsetMax = Vector2.zero;
        outputIconImg = outIc.GetComponent<Image>();
        outputIconImg.preserveAspect = true;
        outputIconImg.raycastTarget = false;
        outputIconImg.enabled = false;

        outputNameText = CreateText(outZone.transform, "OutputName", "", 22, paperDark,
            new Vector2(36f, -58f), new Vector2(360f, 38f), TextAlignmentOptions.Center);
        outputNameText.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
        outputNameText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        outputNameText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        outputNameText.fontStyle = FontStyles.Bold;
        outputNameText.textWrappingMode = TextWrappingModes.NoWrap;
        outputNameText.enableAutoSizing = true;
        outputNameText.fontSizeMin = 15f;
        outputNameText.fontSizeMax = 22f;

        GameObject craftBtn = CreateButton(outZone.transform, "Btn_CraftExecute",
            LocalizationManager.T("CHẾ TẠO", "CRAFT"),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(36f, -132f), new Vector2(260f, 68f), new Color(0.22f, 0.58f, 0.28f), Color.white, OnCraftExecuteClicked);
        craftActionBtn = craftBtn.GetComponent<Button>();
        craftActionBtnText = craftBtn.GetComponentInChildren<TextMeshProUGUI>();
        if (craftActionBtnText != null) craftActionBtnText.fontSize = 24f;

        // 2D. Dải Nguyên Liệu Kéo-Thả ở đáy FULL CHIỀU NGANG (7 ô chia đều 100% bề rộng!)
        GameObject stripZone = new GameObject("MaterialStripZone", typeof(RectTransform));
        stripZone.transform.SetParent(craftInner.transform, false);
        var szRt = stripZone.GetComponent<RectTransform>();
        szRt.anchorMin = new Vector2(0.025f, 0.025f);
        szRt.anchorMax = new Vector2(0.975f, 0.245f);
        szRt.offsetMin = Vector2.zero;
        szRt.offsetMax = Vector2.zero;

        invStripLabelText = CreateText(stripZone.transform, "InvHint",
            LocalizationManager.T("GIỮ & KÉO NGUYÊN LIỆU VÀO LƯỚI 3x3 (CHẠM Ô ĐỂ LẤY LẠI)", "DRAG MATERIALS INTO 3x3 GRID (TAP CELL TO RETURN)"),
            20, new Color(0.42f, 0.28f, 0.14f), new Vector2(0f, -2f), new Vector2(1400f, 32f), TextAlignmentOptions.Center);
        invStripLabelText.rectTransform.anchorMin = new Vector2(0.5f, 1f);
        invStripLabelText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        invStripLabelText.rectTransform.pivot = new Vector2(0.5f, 1f);
        invStripLabelText.fontStyle = FontStyles.Bold;

        matCountTexts.Clear();
        int matTotal = DraggableMaterials.Length;
        for (int i = 0; i < matTotal; i++)
        {
            SurvivalItemType mat = DraggableMaterials[i];
            float xMin = (float)i / matTotal;
            float xMax = (float)(i + 1) / matTotal;
            GameObject mSlot = CreatePanel(stripZone.transform, "MatDrag_" + mat,
                new Vector2(xMin, 0f), new Vector2(xMax, 0.80f), new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, new Color(0.86f, 0.79f, 0.65f, 1f));
            var msRt = mSlot.GetComponent<RectTransform>();
            msRt.offsetMin = new Vector2(8f, 4f);
            msRt.offsetMax = new Vector2(-8f, -4f);
            AddOutline(mSlot, paperDark, 2.5f);

            var dragger = mSlot.AddComponent<CraftMaterialDragger>();
            dragger.Init(this, mat);

            GameObject mIc = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            mIc.transform.SetParent(mSlot.transform, false);
            var mRt = mIc.GetComponent<RectTransform>();
            mRt.anchorMin = new Vector2(0.5f, 1f); mRt.anchorMax = new Vector2(0.5f, 1f); mRt.pivot = new Vector2(0.5f, 1f);
            mRt.anchoredPosition = new Vector2(0f, -14f); mRt.sizeDelta = new Vector2(82f, 82f);
            var mImg = mIc.GetComponent<Image>();
            mImg.sprite = SurvivalInventorySystem.GetItemSprite(mat);
            mImg.preserveAspect = true;
            mImg.raycastTarget = false;

            var cTxt = CreateText(mSlot.transform, "Cnt", "x0", 24, new Color(0.55f, 0.25f, 0.08f),
                new Vector2(0f, 12f), new Vector2(180f, 34f), TextAlignmentOptions.Center);
            cTxt.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            cTxt.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            cTxt.rectTransform.pivot = new Vector2(0.5f, 0f);
            cTxt.fontStyle = FontStyles.Bold;
            cTxt.raycastTarget = false;
            matCountTexts[mat] = cTxt;
        }

        // Icon bay theo tay khi đang kéo nguyên liệu
        dragGhostObj = new GameObject("CraftDragGhost", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        dragGhostObj.transform.SetParent(canvasObj.transform, false);
        dragGhostRt = dragGhostObj.GetComponent<RectTransform>();
        dragGhostRt.sizeDelta = new Vector2(96f, 96f);
        dragGhostImg = dragGhostObj.GetComponent<Image>();
        dragGhostImg.preserveAspect = true;
        dragGhostImg.raycastTarget = false;
        dragGhostObj.SetActive(false);

        modalPanel.SetActive(false);

        // 3. Modal Nấu Ăn Lửa Trại (nướng Thịt / Cá / Xúc Tu / Sò Ốc thành Xiên Nướng + Nhóm lại khi mưa tắt!)
        BuildCampfireCookingModal(canvasObj.transform, paperBg, paperDark);

        // 4. Sổ Bách Khoa Toàn Thư Công Thức & Vật Phẩm Sinh Tồn (tự động cập nhật mọi vật phẩm trong game!)
        BuildEncyclopediaModal(canvasObj.transform, paperBg, paperDark);

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(canvasObj);
    }

    private void BuildCampfireCookingModal(Transform parent, Color paperBg, Color paperDark)
    {
        // Modal Nấu Ăn Lửa Trại FULL MÀN HÌNH (đồng bộ Túi Đồ & Bàn Chế Tạo!)
        campfireModalPanel = CreatePanel(parent, "CampfireCookingModal",
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(0.06f, 0.04f, 0.03f, 0.86f));
        campfireModalPanel.GetComponent<RectTransform>().offsetMin = Vector2.zero;
        campfireModalPanel.GetComponent<RectTransform>().offsetMax = Vector2.zero;

        GameObject cfInner = CreatePanel(campfireModalPanel.transform, "CampfireFullFrame",
            new Vector2(0.035f, 0.045f), new Vector2(0.965f, 0.955f), new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, paperBg);
        cfInner.GetComponent<RectTransform>().offsetMin = Vector2.zero;
        cfInner.GetComponent<RectTransform>().offsetMax = Vector2.zero;
        AddOutline(cfInner, paperDark, 5f);

        campfireTitleText = CreateText(cfInner.transform, "Title",
            LocalizationManager.T("NẤU ĂN LỬA TRẠI", "CAMPFIRE COOKING"),
            36, paperDark, new Vector2(0f, -20f), new Vector2(720f, 48f), TextAlignmentOptions.Center);
        campfireTitleText.rectTransform.anchorMin = new Vector2(0.5f, 1f);
        campfireTitleText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        campfireTitleText.rectTransform.pivot = new Vector2(0.5f, 1f);
        campfireTitleText.fontStyle = FontStyles.Bold;

        GameObject cfCloseBtn = CreateButton(cfInner.transform, "Btn_CloseCF",
            LocalizationManager.T("ĐÓNG", "CLOSE"),
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-26f, -18f), new Vector2(150f, 52f), new Color(0.76f, 0.28f, 0.24f), Color.white, ToggleCampfireModal);
        var cfCloseTxt = cfCloseBtn.GetComponentInChildren<TextMeshProUGUI>();
        if (cfCloseTxt != null) cfCloseTxt.fontSize = 18f;

        // Đường kẻ phân cách header
        CreatePanel(cfInner.transform, "HeaderDivider",
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -84f), new Vector2(-52f, 3f), new Color(0.52f, 0.39f, 0.24f, 0.65f));

        // Dòng trạng thái lửa nằm gọn dưới đường kẻ ngang (1 dòng duy nhất, không bao giờ đè nút Đóng!)
        campfireStatusText = CreateText(cfInner.transform, "Status", "", 24, paperDark,
            Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
        campfireStatusText.rectTransform.anchorMin = new Vector2(0.04f, 0.835f);
        campfireStatusText.rectTransform.anchorMax = new Vector2(0.96f, 0.90f);
        campfireStatusText.rectTransform.offsetMin = Vector2.zero;
        campfireStatusText.rectTransform.offsetMax = Vector2.zero;
        campfireStatusText.fontStyle = FontStyles.Bold;
        campfireStatusText.textWrappingMode = TextWrappingModes.NoWrap;
        campfireStatusText.enableAutoSizing = true;
        campfireStatusText.fontSizeMin = 16f;
        campfireStatusText.fontSizeMax = 24f;

        campfireRelightBtnObj = CreateButton(cfInner.transform, "Btn_Relight",
            LocalizationManager.T("NHÓM LẠI (1 GỖ)", "RELIGHT (1 WOOD)"),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 22f), new Vector2(380f, 66f), new Color(0.84f, 0.44f, 0.14f), Color.white, OnCampfireRelightClicked);
        campfireRelightBtnText = campfireRelightBtnObj.GetComponentInChildren<TextMeshProUGUI>();
        if (campfireRelightBtnText != null) campfireRelightBtnText.fontSize = 22f;
        campfireRelightBtnObj.SetActive(false);

        SurvivalItemType[] rawFoods = new SurvivalItemType[]
        {
            SurvivalItemType.Meat,
            SurvivalItemType.Fish,
            SurvivalItemType.OctopusMeat,
            SurvivalItemType.ShellfishMeat
        };

        // Vùng 4 hàng nướng thịt/hải sản chiếm trọn trung tâm màn hình
        GameObject rowsContainer = new GameObject("CookRowsContainer", typeof(RectTransform));
        rowsContainer.transform.SetParent(cfInner.transform, false);
        var rcRt = rowsContainer.GetComponent<RectTransform>();
        rcRt.anchorMin = new Vector2(0.04f, 0.12f);
        rcRt.anchorMax = new Vector2(0.96f, 0.82f);
        rcRt.offsetMin = Vector2.zero;
        rcRt.offsetMax = Vector2.zero;

        cookRowCountTexts.Clear();
        cookRowNameTexts.Clear();
        float rowSlice = 1f / rawFoods.Length;
        for (int i = 0; i < rawFoods.Length; i++)
        {
            SurvivalItemType raw = rawFoods[i];
            SurvivalItemType cooked = SurvivalInventorySystem.GetCookedVariant(raw);
            float yMax = 1f - i * rowSlice;
            float yMin = 1f - (i + 1) * rowSlice;

            GameObject row = CreatePanel(rowsContainer.transform, "CookRow_" + raw,
                new Vector2(0f, yMin), new Vector2(1f, yMax), new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, new Color(0.87f, 0.80f, 0.67f, 1f));
            var rowRt = row.GetComponent<RectTransform>();
            rowRt.offsetMin = new Vector2(0f, 10f);
            rowRt.offsetMax = new Vector2(0f, -10f);
            AddOutline(row, paperDark, 2.5f);

            // Icon đồ sống bên trái
            GameObject ic = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            ic.transform.SetParent(row.transform, false);
            var iRt = ic.GetComponent<RectTransform>();
            iRt.anchorMin = new Vector2(0f, 0.5f); iRt.anchorMax = new Vector2(0f, 0.5f); iRt.pivot = new Vector2(0f, 0.5f);
            iRt.anchoredPosition = new Vector2(28f, 0f); iRt.sizeDelta = new Vector2(104f, 104f);
            var iImg = ic.GetComponent<Image>();
            iImg.sprite = SurvivalInventorySystem.GetItemSprite(raw);
            iImg.preserveAspect = true;
            iImg.raycastTarget = false;

            // Icon món chín tương ứng ngay bên trái nút NƯỚNG
            GameObject cIc = new GameObject("CookedIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            cIc.transform.SetParent(row.transform, false);
            var ciRt = cIc.GetComponent<RectTransform>();
            ciRt.anchorMin = new Vector2(1f, 0.5f); ciRt.anchorMax = new Vector2(1f, 0.5f); ciRt.pivot = new Vector2(1f, 0.5f);
            ciRt.anchoredPosition = new Vector2(-286f, 0f); ciRt.sizeDelta = new Vector2(104f, 104f);
            var ciImg = cIc.GetComponent<Image>();
            ciImg.sprite = SurvivalInventorySystem.GetItemSprite(cooked);
            ciImg.preserveAspect = true;
            ciImg.raycastTarget = false;

            var nameT = CreateText(row.transform, "Name",
                $"{SurvivalInventorySystem.GetItemNameVN(raw)} → {SurvivalInventorySystem.GetItemNameVN(cooked)}",
                28, paperDark, Vector2.zero, Vector2.zero, TextAlignmentOptions.MidlineLeft);
            nameT.rectTransform.anchorMin = new Vector2(0f, 0.48f);
            nameT.rectTransform.anchorMax = new Vector2(1f, 0.92f);
            nameT.rectTransform.offsetMin = new Vector2(158f, 0f);
            nameT.rectTransform.offsetMax = new Vector2(-410f, 0f);
            nameT.fontStyle = FontStyles.Bold;
            nameT.textWrappingMode = TextWrappingModes.NoWrap;
            nameT.enableAutoSizing = true;
            nameT.fontSizeMin = 18f;
            nameT.fontSizeMax = 28f;
            cookRowNameTexts[raw] = nameT;

            var cntT = CreateText(row.transform, "Cnt", "x0", 26, new Color(0.55f, 0.25f, 0.08f),
                Vector2.zero, Vector2.zero, TextAlignmentOptions.MidlineLeft);
            cntT.rectTransform.anchorMin = new Vector2(0f, 0.10f);
            cntT.rectTransform.anchorMax = new Vector2(0.5f, 0.50f);
            cntT.rectTransform.offsetMin = new Vector2(158f, 0f);
            cntT.rectTransform.offsetMax = Vector2.zero;
            cntT.fontStyle = FontStyles.Bold;
            cookRowCountTexts[raw] = cntT;

            SurvivalItemType captured = raw;
            GameObject grillBtn = CreateButton(row.transform, "Btn_Grill", LocalizationManager.T("NƯỚNG", "GRILL"),
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-26f, 0f), new Vector2(230f, 84f), new Color(0.82f, 0.42f, 0.14f), Color.white,
                () => OnGrillRawItemClicked(captured));
            var grillTxt = grillBtn.GetComponentInChildren<TextMeshProUGUI>();
            if (grillTxt != null) grillTxt.fontSize = 24f;
        }

        campfireModalPanel.SetActive(false);
    }

    private static Sprite LoadBookUiSprite(string resPath)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return null;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 32f);
    }

    private void BuildEncyclopediaModal(Transform parent, Color paperBg, Color paperDark)
    {
        // Nền tối FULL MÀN HÌNH che sạch nút chiến đấu & túi đồ phía sau!
        encyclopediaModalPanel = CreatePanel(parent, "SurvivalEncyclopediaModal",
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(0.05f, 0.04f, 0.03f, 0.90f));
        encyclopediaModalPanel.GetComponent<RectTransform>().offsetMin = Vector2.zero;
        encyclopediaModalPanel.GetComponent<RectTransform>().offsetMax = Vector2.zero;

        // Bìa sách gỗ/da cổ điển FULL MÀN HÌNH (1520 x 900, chừa lề phải cho 3 thẻ Bookmark!)
        GameObject bookCover = CreatePanel(encyclopediaModalPanel.transform, "BookCoverFrame",
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(-46f, -12f), new Vector2(1520f, 900f), new Color(0.36f, 0.22f, 0.13f, 1f));
        Sprite coverSp = LoadBookUiSprite("Survival/Book/book_cover");
        if (coverSp != null)
        {
            var covImg = bookCover.GetComponent<Image>();
            covImg.sprite = coverSp;
            covImg.color = Color.white;
        }
        AddOutline(bookCover, new Color(0.16f, 0.09f, 0.05f, 1f), 5f);

        // 5 Thẻ Đánh Dấu Trang (Bookmark Tabs) nhô ra mép phải cuốn sách!
        encBookmarkTabRts.Clear();
        encBookmarkTabLabels.Clear();
        Color[] tabColors = new Color[]
        {
            new Color(0.76f, 0.28f, 0.22f, 1f), // Đỏ: Chế tạo
            new Color(0.82f, 0.52f, 0.16f, 1f), // Vàng cam: Món chín
            new Color(0.24f, 0.52f, 0.30f, 1f), // Xanh rừng: Tài nguyên
            new Color(0.23f, 0.37f, 0.62f, 1f), // Xanh lam cổ ngữ: Nhiệm vụ
            new Color(0.56f, 0.34f, 0.16f, 1f)  // Nâu gỗ: Xây dựng
        };
        string[] tabNamesVi = new string[] { "CHẾ TẠO", "MÓN CHÍN", "TÀI NGUYÊN", "NHIỆM VỤ", "XÂY NHÀ" };
        string[] tabNamesEn = new string[] { "CRAFT", "COOKED", "LOOT", "QUESTS", "BUILD" };
        for (int t = 0; t < 5; t++)
        {
            int capturedTab = t;
            GameObject tabObj = CreatePanel(bookCover.transform, "BookmarkTab_" + t,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f),
                new Vector2(-4f, -100f - t * 88f), new Vector2(168f, 70f), tabColors[t]);
            AddOutline(tabObj, new Color(0.18f, 0.10f, 0.06f, 1f), 3f);
            var tbBtn = tabObj.AddComponent<Button>();
            tbBtn.onClick.AddListener(() => FlipToEncyclopediaSpread(capturedTab));

            var tbTxt = CreateText(tabObj.transform, "Lbl",
                LocalizationManager.T(tabNamesVi[t], tabNamesEn[t]),
                19, Color.white, Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
            tbTxt.rectTransform.anchorMin = Vector2.zero; tbTxt.rectTransform.anchorMax = Vector2.one;
            tbTxt.rectTransform.offsetMin = new Vector2(10f, 0f); tbTxt.rectTransform.offsetMax = new Vector2(-6f, 0f);
            tbTxt.fontStyle = FontStyles.Bold;
            tbTxt.textWrappingMode = TextWrappingModes.NoWrap;
            tbTxt.enableAutoSizing = true;
            tbTxt.fontSizeMin = 13f;
            tbTxt.fontSizeMax = 19f;

            encBookmarkTabRts.Add(tabObj.GetComponent<RectTransform>());
            encBookmarkTabLabels.Add(tbTxt);
        }

        // Xấp mép giấy xếp tầng tạo chiều dày cuốn sách
        GameObject stack2 = CreatePanel(bookCover.transform, "PageStack_Outer",
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, -6f), new Vector2(1454f, 822f), new Color(0.76f, 0.68f, 0.54f, 1f));
        AddOutline(stack2, new Color(0.32f, 0.22f, 0.12f, 1f), 2.5f);

        GameObject stack1 = CreatePanel(bookCover.transform, "PageStack_Mid",
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, -2f), new Vector2(1438f, 812f), new Color(0.85f, 0.78f, 0.64f, 1f));
        AddOutline(stack1, new Color(0.36f, 0.25f, 0.14f, 1f), 2f);

        // Khung 2 Trang Mở (Trái & Phải) cực rộng rãi
        Color pageCream = new Color(0.95f, 0.90f, 0.79f, 1f);
        GameObject spreadObj = CreatePanel(bookCover.transform, "OpenPagesSpread",
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, 2f), new Vector2(1422f, 800f), pageCream);
        AddOutline(spreadObj, new Color(0.38f, 0.26f, 0.14f, 1f), 2.5f);

        // Tiêu đề chương trang Trái & trang Phải
        encLeftHeaderText = CreateText(spreadObj.transform, "LeftHeader", "", 22, new Color(0.46f, 0.26f, 0.10f),
            new Vector2(36f, -54f), new Vector2(630f, 34f), TextAlignmentOptions.Center);
        encLeftHeaderText.fontStyle = FontStyles.Bold;

        encRightHeaderText = CreateText(spreadObj.transform, "RightHeader", "", 22, new Color(0.46f, 0.26f, 0.10f),
            new Vector2(756f, -54f), new Vector2(630f, 34f), TextAlignmentOptions.Center);
        encRightHeaderText.fontStyle = FontStyles.Bold;

        // Đường kẻ mực trang trí dưới tiêu đề mỗi trang
        CreatePanel(spreadObj.transform, "LeftDivider",
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(46f, -94f), new Vector2(610f, 3f), new Color(0.62f, 0.48f, 0.30f, 0.65f));
        CreatePanel(spreadObj.transform, "RightDivider",
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(766f, -94f), new Vector2(610f, 3f), new Color(0.62f, 0.48f, 0.30f, 0.65f));

        // Vùng chứa nội dung Trang Trái (rộng 644px, cao 600px -> không bao giờ chồng chữ!)
        GameObject leftBox = new GameObject("LeftPageContent", typeof(RectTransform));
        leftBox.transform.SetParent(spreadObj.transform, false);
        var lbRt = leftBox.GetComponent<RectTransform>();
        lbRt.anchorMin = new Vector2(0f, 0f); lbRt.anchorMax = new Vector2(0f, 1f); lbRt.pivot = new Vector2(0f, 1f);
        lbRt.anchoredPosition = new Vector2(34f, -112f); lbRt.sizeDelta = new Vector2(644f, -190f);
        encLeftPageContent = leftBox.transform;

        // Vùng chứa nội dung Trang Phải
        GameObject rightBox = new GameObject("RightPageContent", typeof(RectTransform));
        rightBox.transform.SetParent(spreadObj.transform, false);
        var rbRt = rightBox.GetComponent<RectTransform>();
        rbRt.anchorMin = new Vector2(1f, 0f); rbRt.anchorMax = new Vector2(1f, 1f); rbRt.pivot = new Vector2(1f, 1f);
        rbRt.anchoredPosition = new Vector2(-34f, -112f); rbRt.sizeDelta = new Vector2(644f, -190f);
        encRightPageContent = rightBox.transform;

        // Số trang ở đáy 2 trang
        encLeftPageNumText = CreateText(spreadObj.transform, "LeftPageNum", "1", 20, new Color(0.45f, 0.32f, 0.18f),
            new Vector2(320f, -752f), new Vector2(72f, 30f), TextAlignmentOptions.Center);
        encLeftPageNumText.fontStyle = FontStyles.Bold;

        encRightPageNumText = CreateText(spreadObj.transform, "RightPageNum", "2", 20, new Color(0.45f, 0.32f, 0.18f),
            new Vector2(1030f, -752f), new Vector2(72f, 30f), TextAlignmentOptions.Center);
        encRightPageNumText.fontStyle = FontStyles.Bold;

        // Nút Lật Trang Trước & Trang Sau (dùng ký tự ASCII < và > chuẩn font, 0 lỗi ô vuông Tofu!)
        encPrevBtnObj = CreateButton(spreadObj.transform, "Btn_PrevPage",
            LocalizationManager.T("< TRƯỚC", "< PREV"),
            new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(34f, 18f), new Vector2(162f, 48f), new Color(0.56f, 0.38f, 0.22f), Color.white,
            () => FlipToEncyclopediaSpread(encCurrentSpread - 1));
        encPrevBtnText = encPrevBtnObj.GetComponentInChildren<TextMeshProUGUI>();
        if (encPrevBtnText != null) encPrevBtnText.fontSize = 18f;

        encNextBtnObj = CreateButton(spreadObj.transform, "Btn_NextPage",
            LocalizationManager.T("SAU >", "NEXT >"),
            new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-34f, 18f), new Vector2(162f, 48f), new Color(0.56f, 0.38f, 0.22f), Color.white,
            () => FlipToEncyclopediaSpread(encCurrentSpread + 1));
        encNextBtnText = encNextBtnObj.GetComponentInChildren<TextMeshProUGUI>();
        if (encNextBtnText != null) encNextBtnText.fontSize = 18f;

        // Bóng gáy sách dọc chính giữa (tạo chiều sâu 3D tách 2 trang thật!)
        GameObject spineObj = new GameObject("CenterSpineShadow", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        spineObj.transform.SetParent(spreadObj.transform, false);
        var spRt = spineObj.GetComponent<RectTransform>();
        spRt.anchorMin = new Vector2(0.5f, 0f); spRt.anchorMax = new Vector2(0.5f, 1f); spRt.pivot = new Vector2(0.5f, 0.5f);
        spRt.anchoredPosition = Vector2.zero; spRt.sizeDelta = new Vector2(76f, 0f);
        var spImg = spineObj.GetComponent<Image>();
        Sprite spineSp = LoadBookUiSprite("Survival/Book/book_spine_shadow");
        if (spineSp != null) spImg.sprite = spineSp;
        else spImg.color = new Color(0.22f, 0.13f, 0.06f, 0.38f);
        spImg.raycastTarget = false;

        // Tờ giấy động dùng cho Animation Lật Trang Qua Gáy Sách!
        GameObject leafObj = new GameObject("FlippingPageLeaf", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        leafObj.transform.SetParent(spreadObj.transform, false);
        encFlipLeafRt = leafObj.GetComponent<RectTransform>();
        encFlipLeafRt.anchorMin = new Vector2(0.5f, 0f); encFlipLeafRt.anchorMax = new Vector2(0.5f, 1f);
        encFlipLeafRt.pivot = new Vector2(0f, 0.5f);
        encFlipLeafRt.anchoredPosition = Vector2.zero;
        encFlipLeafRt.sizeDelta = new Vector2(708f, -6f);
        encFlipLeafImg = leafObj.GetComponent<Image>();
        encFlipLeafImg.color = new Color(0.93f, 0.87f, 0.74f, 0.98f);
        encFlipLeafImg.raycastTarget = false;
        AddOutline(leafObj, new Color(0.38f, 0.25f, 0.12f, 0.8f), 2.5f);
        leafObj.SetActive(false);

        // Dải Ruy-Băng Tiêu Đề (Humble Gift Cutout Ribbon) vắt ngang đỉnh gáy sách!
        GameObject ribbonObj = new GameObject("TopRibbonBanner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        ribbonObj.transform.SetParent(bookCover.transform, false);
        var rbBannerRt = ribbonObj.GetComponent<RectTransform>();
        rbBannerRt.anchorMin = new Vector2(0.5f, 1f); rbBannerRt.anchorMax = new Vector2(0.5f, 1f); rbBannerRt.pivot = new Vector2(0.5f, 0.5f);
        rbBannerRt.anchoredPosition = new Vector2(0f, -8f); rbBannerRt.sizeDelta = new Vector2(620f, 108f);
        var rbImg = ribbonObj.GetComponent<Image>();
        Sprite ribSp = LoadBookUiSprite("Survival/Book/book_ribbon");
        if (ribSp != null)
        {
            rbImg.sprite = ribSp;
            rbImg.preserveAspect = false;
        }
        else
        {
            rbImg.color = new Color(0.92f, 0.85f, 0.70f, 1f);
        }
        rbImg.raycastTarget = false;

        encTitleText = CreateText(ribbonObj.transform, "Title",
            LocalizationManager.T("SỔ TAY SINH TỒN", "SURVIVAL FIELD GUIDE"),
            28, paperDark, Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
        encTitleText.rectTransform.anchorMin = Vector2.zero; encTitleText.rectTransform.anchorMax = Vector2.one;
        encTitleText.rectTransform.offsetMin = new Vector2(68f, 22f); encTitleText.rectTransform.offsetMax = new Vector2(-68f, -10f);
        encTitleText.fontStyle = FontStyles.Bold;
        encTitleText.textWrappingMode = TextWrappingModes.NoWrap;
        encTitleText.enableAutoSizing = true;
        encTitleText.fontSizeMin = 18f;
        encTitleText.fontSizeMax = 28f;

        // Nút ĐÓNG đỏ gọn ở góc trên phải bìa sách
        GameObject cObj = CreateButton(bookCover.transform, "Btn_CloseEnc",
            LocalizationManager.T("ĐÓNG", "CLOSE"),
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-24f, -16f), new Vector2(142f, 50f), new Color(0.76f, 0.26f, 0.22f), Color.white, CloseEncyclopediaModal);
        encCloseBtnText = cObj.GetComponentInChildren<TextMeshProUGUI>();
        if (encCloseBtnText != null) encCloseBtnText.fontSize = 18f;

        encyclopediaModalPanel.SetActive(false);
    }

    private struct EncEntry
    {
        public SurvivalItemType item;
        public string recipeVi;
        public string recipeEn;
        public bool handCraftTable;
    }

    private static readonly int ENC_TOTAL_SPREADS = 5;

    private void FlipToEncyclopediaSpread(int targetSpread)
    {
        targetSpread = Mathf.Clamp(targetSpread, 0, ENC_TOTAL_SPREADS - 1);
        if (targetSpread == encCurrentSpread || encIsFlipping) return;
        int dir = targetSpread > encCurrentSpread ? 1 : -1;
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        if (encFlipCoroutine != null) StopCoroutine(encFlipCoroutine);
        encFlipCoroutine = StartCoroutine(AnimateBookPageFlip(targetSpread, dir));
    }

    private System.Collections.IEnumerator AnimateBookPageFlip(int targetSpread, int dir)
    {
        encIsFlipping = true;
        if (encFlipLeafRt == null || encFlipLeafImg == null)
        {
            encCurrentSpread = targetSpread;
            RenderEncyclopediaSpread(encCurrentSpread);
            encIsFlipping = false;
            yield break;
        }

        // Nửa đầu: Tờ giấy nhấc lên và khép về gáy sách (scaleX: 1 -> 0)
        encFlipLeafRt.gameObject.SetActive(true);
        encFlipLeafRt.pivot = dir > 0 ? new Vector2(0f, 0.5f) : new Vector2(1f, 0.5f);
        encFlipLeafRt.anchoredPosition = Vector2.zero;
        const float halfDur = 0.13f;
        Color brightPaper = new Color(0.95f, 0.90f, 0.79f, 0.98f);
        Color shadedPaper = new Color(0.72f, 0.63f, 0.48f, 0.98f);

        float t = 0f;
        while (t < halfDur)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / halfDur);
            float ease = u * u;
            encFlipLeafRt.localScale = new Vector3(Mathf.Lerp(1f, 0.02f, ease), 1f, 1f);
            encFlipLeafImg.color = Color.Lerp(brightPaper, shadedPaper, ease);
            yield return null;
        }

        // Đúng khoảnh khắc tờ giấy dựng đứng ở gáy sách -> đổi nội dung sang trang mới!
        encCurrentSpread = targetSpread;
        RenderEncyclopediaSpread(encCurrentSpread);

        // Nửa sau: Tờ giấy mở trải ra sang trang đối diện (scaleX: 0 -> 1)
        encFlipLeafRt.pivot = dir > 0 ? new Vector2(1f, 0.5f) : new Vector2(0f, 0.5f);
        t = 0f;
        while (t < halfDur)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / halfDur);
            float ease = 1f - (1f - u) * (1f - u);
            encFlipLeafRt.localScale = new Vector3(Mathf.Lerp(0.02f, 1f, ease), 1f, 1f);
            encFlipLeafImg.color = Color.Lerp(shadedPaper, brightPaper, ease);
            yield return null;
        }

        encFlipLeafRt.localScale = Vector3.one;
        encFlipLeafRt.gameObject.SetActive(false);
        encIsFlipping = false;
        encFlipCoroutine = null;
    }

    private void RenderEncyclopediaSpread(int spreadIdx)
    {
        if (encLeftPageContent == null || encRightPageContent == null) return;
        for (int i = encLeftPageContent.childCount - 1; i >= 0; i--) Destroy(encLeftPageContent.GetChild(i).gameObject);
        for (int i = encRightPageContent.childCount - 1; i >= 0; i--) Destroy(encRightPageContent.GetChild(i).gameObject);

        if (encTitleText != null)
            encTitleText.text = LocalizationManager.T("SỔ TAY SINH TỒN", "SURVIVAL FIELD GUIDE");
        if (encCloseBtnText != null)
            encCloseBtnText.text = LocalizationManager.T("ĐÓNG", "CLOSE");
        if (encPrevBtnText != null)
            encPrevBtnText.text = LocalizationManager.T("< TRƯỚC", "< PREV");
        if (encNextBtnText != null)
            encNextBtnText.text = LocalizationManager.T("SAU >", "NEXT >");
        if (encPrevBtnObj != null) encPrevBtnObj.SetActive(spreadIdx > 0);
        if (encNextBtnObj != null) encNextBtnObj.SetActive(spreadIdx < ENC_TOTAL_SPREADS - 1);

        if (encLeftPageNumText != null) encLeftPageNumText.text = (spreadIdx * 2 + 1).ToString();
        if (encRightPageNumText != null) encRightPageNumText.text = (spreadIdx * 2 + 2).ToString();

        // Cập nhật vị trí nhô ra & chữ song ngữ cho 5 thẻ Bookmark bên phải
        string[] tabVi = new string[] { "CHẾ TẠO", "MÓN CHÍN", "TÀI NGUYÊN", "NHIỆM VỤ", "XÂY NHÀ" };
        string[] tabEn = new string[] { "CRAFT", "COOKED", "LOOT", "QUESTS", "BUILD" };
        for (int i = 0; i < encBookmarkTabRts.Count; i++)
        {
            bool active = (i == spreadIdx);
            if (encBookmarkTabRts[i] != null)
                encBookmarkTabRts[i].anchoredPosition = new Vector2(active ? 12f : -4f, -100f - i * 88f);
            if (i < encBookmarkTabLabels.Count && encBookmarkTabLabels[i] != null)
                encBookmarkTabLabels[i].text = LocalizationManager.T(tabVi[i], tabEn[i]);
        }

        if (spreadIdx == 3)
        {
            SurvivalQuestManager.EnsureInstance()?.BuildBookPages(
                encLeftPageContent, encRightPageContent, encLeftHeaderText, encRightHeaderText);
            GameFontManager.EnsureInitialized();
            GameFontManager.ApplyFontsGlobally(encyclopediaModalPanel);
            return;
        }

        if (spreadIdx == 4)
        {
            RenderBuildingHandbookPages();
            GameFontManager.EnsureInitialized();
            GameFontManager.ApplyFontsGlobally(encyclopediaModalPanel);
            return;
        }

        // Phân trang rõ ràng theo 3 chương đầu (mỗi chương 2 trang Trái - Phải)
        EncEntry[] leftItems;
        EncEntry[] rightItems;

        if (spreadIdx == 0)
        {
            if (encLeftHeaderText != null) encLeftHeaderText.text = LocalizationManager.T("CHƯƠNG I — CÔNG TRÌNH", "CH. I — STRUCTURES");
            if (encRightHeaderText != null) encRightHeaderText.text = LocalizationManager.T("CHƯƠNG I — CHẾ BIẾN", "CH. I — COOKING");
            leftItems = new EncEntry[]
            {
                new EncEntry { item = SurvivalItemType.CraftingTable,
                    recipeVi = "Chế tay: 4 Gỗ.\nDùng vĩnh viễn (đập thu 100%). Mở lưới 3x3!",
                    recipeEn = "Hand-craft: 4 Wood.\nInfinite use (100% return). Opens 3x3 grid!", handCraftTable = true },
                new EncEntry { item = SurvivalItemType.Campfire,
                    recipeVi = "Bàn 3x3: 3 Gỗ chụm quanh 1 Đá.\nCho 1 Gỗ + chém 1 phát để đánh lửa!",
                    recipeEn = "3x3 Table: 3 Wood around 1 Stone.\nAdd 1 Wood + strike once to spark fire!" },
                new EncEntry { item = SurvivalItemType.Bed,
                    recipeVi = "Bàn 3x3: Hàng trên Gỗ-Đá-Gỗ, hàng dưới 3 Gỗ (5 Gỗ + 1 Đá).\nĐặt trong nhà để hồi sinh & ngủ qua đêm!",
                    recipeEn = "3x3 Table: Top Wood-Stone-Wood, bottom 3 Wood (5 Wood + 1 Stone).\nPlace inside to set respawn & sleep!" }
            };
            rightItems = new EncEntry[]
            {
                new EncEntry { item = SurvivalItemType.Chest,
                    recipeVi = "Bàn 3x3: 8 Gỗ bao quanh 1 Đá ở tâm.\nCất đồ không tính cân nặng, an toàn khi chết!",
                    recipeEn = "3x3 Table: 8 Wood around 1 Stone center.\nWeight-free storage, safe on death!" },
                new EncEntry { item = SurvivalItemType.CookedMeal,
                    recipeVi = "Bàn 3x3: 1 Gỗ + 1 Thịt/Hải sản bất kỳ.\nĂn hồi +70 Máu và +75% Độ No!",
                    recipeEn = "3x3 Table: 1 Wood + Any 1 Raw Meat/Seafood.\nRestores +70 HP and +75% Hunger!" }
            };
        }
        else if (spreadIdx == 1)
        {
            if (encLeftHeaderText != null) encLeftHeaderText.text = LocalizationManager.T("CHƯƠNG II — NƯỚNG TRÊN LỬA", "CH. II — CAMPFIRE GRILL");
            if (encRightHeaderText != null) encRightHeaderText.text = LocalizationManager.T("CHƯƠNG II — HẢI SẢN CHÍN", "CH. II — GRILLED SEAFOOD");
            leftItems = new EncEntry[]
            {
                new EncEntry { item = SurvivalItemType.CookedMeat,
                    recipeVi = "Nướng Lửa Trại: 1 Thịt Sống (3.5 giây).\nHồi +60 Máu, +65% Độ No!",
                    recipeEn = "Campfire Grill: 1 Raw Meat (3.5s).\nRestores +60 HP, +65% Hunger!" },
                new EncEntry { item = SurvivalItemType.CookedFish,
                    recipeVi = "Nướng Lửa Trại: 1 Phi Lê Cá (3.5 giây).\nHồi +52 Máu, +60% Độ No!",
                    recipeEn = "Campfire Grill: 1 Fish Fillet (3.5s).\nRestores +52 HP, +60% Hunger!" }
            };
            rightItems = new EncEntry[]
            {
                new EncEntry { item = SurvivalItemType.CookedOctopus,
                    recipeVi = "Nướng Lửa Trại: 1 Xúc Tu (3.5 giây).\nHồi +58 Máu, +64% Độ No!",
                    recipeEn = "Campfire Grill: 1 Tentacle (3.5s).\nRestores +58 HP, +64% Hunger!" },
                new EncEntry { item = SurvivalItemType.CookedShellfish,
                    recipeVi = "Nướng Lửa Trại: 1 Thịt Sò Ốc (3.5 giây).\nHồi +50 Máu, +58% Độ No!",
                    recipeEn = "Campfire Grill: 1 Shellfish (3.5s).\nRestores +50 HP, +58% Hunger!" }
            };
        }
        else
        {
            if (encLeftHeaderText != null) encLeftHeaderText.text = LocalizationManager.T("CHƯƠNG III — KHAI THÁC & SĂN", "CH. III — GATHER & HUNT");
            if (encRightHeaderText != null) encRightHeaderText.text = LocalizationManager.T("CHƯƠNG III — HẢI SẢN HỒ", "CH. III — LAKE CATCHES");
            leftItems = new EncEntry[]
            {
                new EncEntry { item = SurvivalItemType.Wood,
                    recipeVi = "Chặt cây rừng (cây càng to chặt càng lâu & rớt càng nhiều Gỗ; tự tái sinh).",
                    recipeEn = "Chop forest trees (bigger trees take more hits & drop more Wood; regrows)." },
                new EncEntry { item = SurvivalItemType.Iron,
                    recipeVi = "Đập tảng đá/trụ đá (đá càng to đập càng lâu & rớt càng nhiều Đá!) hoặc săn Goru.",
                    recipeEn = "Mine rocks (bigger boulders take more hits & drop more Stone!) or hunt Goru." },
                new EncEntry { item = SurvivalItemType.Meat,
                    recipeVi = "Săn Gobu & Goru - Cảnh báo: Ăn sống mất -15 Máu!",
                    recipeEn = "Hunt Gobu & Goru - Warning: Eating raw deals -15 HP!" },
                new EncEntry { item = SurvivalItemType.StarCrystal,
                    recipeVi = "Hạ Boss Vệ Thần Đá Tinh Thể (góc Đông Bắc bản đồ) - Rớt 3-5 Tinh Thể!",
                    recipeEn = "Defeat Azure Crystal Sentinel Boss (Northeast) - Drops 3-5 Crystals!" }
            };
            rightItems = new EncEntry[]
            {
                new EncEntry { item = SurvivalItemType.Fish,
                    recipeVi = "Câu bóng S/M/L dưới hồ - Nướng chín trước khi ăn!",
                    recipeEn = "Fish S/M/L lake shadows - Grill before eating!" },
                new EncEntry { item = SurvivalItemType.OctopusMeat,
                    recipeVi = "Câu bóng Lớn (L) - Nướng chín thành Xúc Tu Nướng!",
                    recipeEn = "Fish Large (L) shadows - Grill into Grilled Tentacle!" },
                new EncEntry { item = SurvivalItemType.ShellfishMeat,
                    recipeVi = "Câu bóng Nhỏ (S) - Nướng thành Sò Ốc Nướng!",
                    recipeEn = "Fish Small (S) shadows - Grill into Roasted Shellfish!" },
                new EncEntry { item = SurvivalItemType.RareSeafood,
                    recipeVi = "Câu bóng Khổng Lồ (XL) hiếm - Ăn ngay +65 Máu!",
                    recipeEn = "Rare Giant (XL) shadows - Eat directly +65 HP!" }
            };
        }

        PopulateBookPageCards(encLeftPageContent, leftItems);
        PopulateBookPageCards(encRightPageContent, rightItems);

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(encyclopediaModalPanel);
    }

    private void RenderBuildingHandbookPages()
    {
        if (encLeftHeaderText != null)
            encLeftHeaderText.text = LocalizationManager.T("CHƯƠNG V — NHÀ GỖ & THÁP", "CH. V — WOOD & TOWER");
        if (encRightHeaderText != null)
            encRightHeaderText.text = LocalizationManager.T("CHƯƠNG V — CĂN CỨ LỚN", "CH. V — LARGE BASES");

        var leftIds = new SurvivalHouseBlueprintId[]
        {
            SurvivalHouseBlueprintId.WoodHut,
            SurvivalHouseBlueprintId.WatchTower,
            SurvivalHouseBlueprintId.WoodBarn
        };
        var rightIds = new SurvivalHouseBlueprintId[]
        {
            SurvivalHouseBlueprintId.WoodCabin,
            SurvivalHouseBlueprintId.StoneKeep
        };

        PopulateHouseBlueprintCards(encLeftPageContent, leftIds);
        PopulateHouseBlueprintCards(encRightPageContent, rightIds);
    }

    private void PopulateHouseBlueprintCards(Transform pageParent, SurvivalHouseBlueprintId[] ids)
    {
        if (pageParent == null || ids == null) return;
        Color paperDark = new Color(0.24f, 0.16f, 0.08f, 1f);
        const float cardH = 182f;
        const float gap = 18f;

        for (int i = 0; i < ids.Length; i++)
        {
            var def = SurvivalHouseBlueprints.Get(ids[i]);
            GameObject card = CreatePanel(pageParent, "HouseCard_" + def.id,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -i * (cardH + gap)), new Vector2(0f, cardH), new Color(0.91f, 0.85f, 0.72f, 1f));
            AddOutline(card, new Color(0.46f, 0.34f, 0.20f, 0.9f), 2f);

            const float iconBoxSz = 88f;
            GameObject icBox = CreatePanel(card.transform, "IconFrame",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(16f, 0f), new Vector2(iconBoxSz, iconBoxSz), new Color(0.84f, 0.77f, 0.63f, 1f));
            AddOutline(icBox, paperDark, 2f);

            GameObject ic = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            ic.transform.SetParent(icBox.transform, false);
            var iRt = ic.GetComponent<RectTransform>();
            iRt.anchorMin = new Vector2(0.08f, 0.08f); iRt.anchorMax = new Vector2(0.92f, 0.92f);
            iRt.offsetMin = Vector2.zero; iRt.offsetMax = Vector2.zero;
            var iImg = ic.GetComponent<Image>();
            iImg.sprite = SurvivalHouseBlueprints.GetPreviewIcon(def.id);
            iImg.preserveAspect = true;

            float textLeft = 16f + iconBoxSz + 18f;
            float txtW = 644f - textLeft - 18f;
            string titleLine = $"{LocalizationManager.T(def.nameVi, def.nameEn)} ({def.width}x{def.height})";
            var titleT = CreateText(card.transform, "Name", titleLine,
                22, paperDark, new Vector2(textLeft, -14f), new Vector2(txtW, 32f), TextAlignmentOptions.Left);
            titleT.fontStyle = FontStyles.Bold;
            titleT.textWrappingMode = TextWrappingModes.NoWrap;
            titleT.enableAutoSizing = true;
            titleT.fontSizeMin = 15f;
            titleT.fontSizeMax = 22f;

            string costLine = $"{SurvivalHouseBlueprints.GetCostText(def)}  -  {def.buildDurationSeconds:0.#}s\n{LocalizationManager.T(def.descVi, def.descEn)}";
            var descT = CreateText(card.transform, "Desc", costLine,
                15, new Color(0.36f, 0.25f, 0.14f), new Vector2(textLeft, -46f), new Vector2(txtW, 74f), TextAlignmentOptions.TopLeft);
            descT.textWrappingMode = TextWrappingModes.Normal;

            var inv = SurvivalInventorySystem.Instance;
            int haveWood = inv != null ? inv.GetCount(SurvivalItemType.Wood) : 0;
            int haveStone = inv != null ? inv.GetCount(SurvivalItemType.Iron) : 0;
            bool canAfford = haveWood >= def.woodCost && haveStone >= def.stoneCost;
            var capturedId = def.id;
            Color btnCol = canAfford ? new Color(0.22f, 0.58f, 0.30f) : new Color(0.46f, 0.42f, 0.36f);
            string missingLabel;
            if (haveStone < def.stoneCost)
                missingLabel = LocalizationManager.T($"THIẾU ĐÁ ({haveStone}/{def.stoneCost})", $"NEED STONE ({haveStone}/{def.stoneCost})");
            else
                missingLabel = LocalizationManager.T($"THIẾU GỖ ({haveWood}/{def.woodCost})", $"NEED WOOD ({haveWood}/{def.woodCost})");
            GameObject buildBtn = CreateButton(card.transform, "Btn_Build_" + def.id,
                canAfford
                    ? LocalizationManager.T("XÂY NHÀ", "BUILD HOUSE")
                    : missingLabel,
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(textLeft, 12f), new Vector2(270f, 42f), btnCol, Color.white, () =>
                {
                    CloseEncyclopediaModal();
                    SurvivalBuildModeUI.EnsureInstance()?.EnterBuildMode(capturedId);
                });
            var bLbl = buildBtn.GetComponentInChildren<TextMeshProUGUI>();
            if (bLbl != null)
            {
                bLbl.textWrappingMode = TextWrappingModes.NoWrap;
                bLbl.enableAutoSizing = true;
                bLbl.fontSizeMin = 12f;
                bLbl.fontSizeMax = 17f;
            }
        }
    }

    private void PopulateBookPageCards(Transform pageParent, EncEntry[] items)
    {
        if (pageParent == null || items == null || items.Length == 0) return;
        Color paperDark = new Color(0.24f, 0.16f, 0.08f, 1f);
        float cardH = items.Length >= 4 ? 136f : (items.Length == 3 ? 182f : 268f);
        float gap = items.Length >= 4 ? 14f : 20f;

        for (int i = 0; i < items.Length; i++)
        {
            var e = items[i];
            GameObject card = CreatePanel(pageParent, "BookCard_" + e.item,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -i * (cardH + gap)), new Vector2(0f, cardH), new Color(0.91f, 0.85f, 0.72f, 1f));
            AddOutline(card, new Color(0.46f, 0.34f, 0.20f, 0.9f), 2f);

            // Khung ô icon vuông bên trái
            float iconBoxSz = items.Length >= 4 ? 76f : 92f;
            GameObject icBox = CreatePanel(card.transform, "IconFrame",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(16f, 0f), new Vector2(iconBoxSz, iconBoxSz), new Color(0.84f, 0.77f, 0.63f, 1f));
            AddOutline(icBox, paperDark, 2f);

            GameObject ic = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            ic.transform.SetParent(icBox.transform, false);
            var iRt = ic.GetComponent<RectTransform>();
            iRt.anchorMin = new Vector2(0.12f, 0.12f); iRt.anchorMax = new Vector2(0.88f, 0.88f);
            iRt.offsetMin = Vector2.zero; iRt.offsetMax = Vector2.zero;
            var iImg = ic.GetComponent<Image>();
            iImg.sprite = SurvivalInventorySystem.GetItemSprite(e.item);
            iImg.preserveAspect = true;

            float textLeft = 16f + iconBoxSz + 18f;
            float txtW = 644f - textLeft - 18f;
            var titleT = CreateText(card.transform, "Name", SurvivalInventorySystem.GetItemNameVN(e.item),
                22, paperDark, new Vector2(textLeft, -14f), new Vector2(txtW, 32f), TextAlignmentOptions.Left);
            titleT.fontStyle = FontStyles.Bold;
            titleT.textWrappingMode = TextWrappingModes.NoWrap;
            titleT.enableAutoSizing = true;
            titleT.fontSizeMin = 15f;
            titleT.fontSizeMax = 22f;

            float descH = e.handCraftTable ? (cardH - 120f) : (cardH - 58f);
            var descT = CreateText(card.transform, "Desc", LocalizationManager.T(e.recipeVi, e.recipeEn),
                17, new Color(0.36f, 0.25f, 0.14f), new Vector2(textLeft, -50f), new Vector2(txtW, Mathf.Max(46f, descH)), TextAlignmentOptions.TopLeft);
            descT.textWrappingMode = TextWrappingModes.Normal;

            if (e.handCraftTable)
            {
                GameObject craftBtn = CreateButton(card.transform, "Btn_CraftTbl",
                    LocalizationManager.T("CHẾ TAY (4 GỖ)", "HAND-CRAFT (4 WOOD)"),
                    new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                    new Vector2(textLeft, 16f), new Vector2(290f, 48f), new Color(0.24f, 0.58f, 0.30f), Color.white, () =>
                    {
                        if (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.TryHandCraftTable())
                        {
                            CloseEncyclopediaModal();
                        }
                    });
                var cLbl = craftBtn.GetComponentInChildren<TextMeshProUGUI>();
                if (cLbl != null)
                {
                    cLbl.textWrappingMode = TextWrappingModes.NoWrap;
                    cLbl.enableAutoSizing = true;
                    cLbl.fontSizeMin = 13f;
                    cLbl.fontSizeMax = 18f;
                }
            }
        }
    }

    public void ApplyCustomControlLayout()
    {
        if (craftBtnRt == null) return;
        float posX = PlayerPrefs.GetFloat("Game_Controls_SurvivalCraft_PosX", MobileControlsLayoutEditor.DEFAULT_SURVIVAL_CRAFT_X);
        float posY = PlayerPrefs.GetFloat("Game_Controls_SurvivalCraft_PosY", MobileControlsLayoutEditor.DEFAULT_SURVIVAL_CRAFT_Y);
        float scale = Mathf.Clamp(PlayerPrefs.GetFloat("Game_Controls_ButtonScale", 1.25f), 0.70f, 2.00f);
        float opacity = Mathf.Clamp(PlayerPrefs.GetFloat("Game_Controls_Opacity", 1.0f), 0.30f, 1.0f);

        craftBtnRt.anchoredPosition = new Vector2(posX, posY);
        craftBtnRt.localScale = Vector3.one * scale;
        if (craftBtnCg != null) craftBtnCg.alpha = opacity;
    }

    // ─── UI HELPERS ────────────────────────────────────────────────────────

    private static GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size, Color bg)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        go.GetComponent<Image>().color = bg;
        return go;
    }

    private static void AddOutline(GameObject go, Color col, float thickness)
    {
        var ol = go.AddComponent<Outline>();
        ol.effectColor = col;
        ol.effectDistance = new Vector2(thickness, -thickness);
    }

    private static TextMeshProUGUI CreateText(Transform parent, string name, string txt, float size, Color col, Vector2 pos, Vector2 box, TextAlignmentOptions align)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = pos; rt.sizeDelta = box;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = txt; tmp.fontSize = size; tmp.color = col; tmp.alignment = align;
        return tmp;
    }

    private static GameObject CreateButton(Transform parent, string name, string label, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size, Color bg, Color txtCol, UnityEngine.Events.UnityAction onClick)
    {
        GameObject go = CreatePanel(parent, name, aMin, aMax, pivot, pos, size, bg);
        AddOutline(go, new Color(0.20f, 0.14f, 0.08f, 1f), 2f);
        var btn = go.AddComponent<Button>();
        btn.onClick.AddListener(onClick);
        var t = CreateText(go.transform, "Lbl", label, 15, txtCol, Vector2.zero, size, TextAlignmentOptions.Center);
        t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one;
        t.rectTransform.offsetMin = Vector2.zero; t.rectTransform.offsetMax = Vector2.zero;
        t.fontStyle = FontStyles.Bold;
        return go;
    }
}

/// <summary>
/// Xử lý kéo-thả từng nguyên liệu từ dải Túi Đồ vào lưới 3x3 (hỗ trợ cả cảm ứng Android & chuột PC!).
/// </summary>
public class CraftMaterialDragger : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    private SurvivalCraftingSystem owner;
    private SurvivalItemType itemType;

    public void Init(SurvivalCraftingSystem system, SurvivalItemType type)
    {
        owner = system;
        itemType = type;
    }

    public void OnBeginDrag(PointerEventData eventData) => owner?.BeginDragFromInventory(itemType, eventData);
    public void OnDrag(PointerEventData eventData)      => owner?.UpdateDragFromInventory(eventData);
    public void OnEndDrag(PointerEventData eventData)   => owner?.EndDragFromInventory(eventData);
}
