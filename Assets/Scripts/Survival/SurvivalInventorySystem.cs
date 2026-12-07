using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public enum SurvivalItemType
{
    Wood,
    Meat,
    Fish,
    Herb,
    Iron,
    Honey,
    Gold,
    StarCrystal,
    OctopusMeat,
    ShellfishMeat,
    RareSeafood,
    CraftingTable,
    Campfire,
    StoneTool,
    ProFishingRod,
    CookedMeal,
    CookedMeat,
    CookedFish,
    CookedOctopus,
    CookedShellfish,
    Bed,
    Chest,
    Tomato,
    Strawberry,
    Scallion,
    Potato,
    Onion
}

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Túi Đồ, Độ No, Nhặt Đồ & Chế Tạo Sinh Tồn (Paper UI Style)
/// - Quản lý 8 loại tài nguyên sinh tồn (Gỗ, Thịt, Cá, Thảo Dược, Đá/Sắt, Mật Ong, Vàng, Tinh Thể Sao).
/// - Thanh Độ No (Hunger) giảm nhẹ theo thời gian; ăn Thịt / Cá / Mật Ong để hồi Máu + Độ No.
/// - Chế tạo Lửa Trại (sưởi ấm & chiếu sáng ban đêm + hồi máu), Bình Máu, và Cường Hóa Vũ Khí.
/// - 100% Resources.Load, chuẩn 60 FPS Android, không dùng emoji/Tofu.
/// </summary>
public class SurvivalInventorySystem : MonoBehaviour
{
    public static SurvivalInventorySystem Instance { get; private set; }

    private readonly Dictionary<SurvivalItemType, int> inventory = new Dictionary<SurvivalItemType, int>();
    private static readonly Dictionary<SurvivalItemType, Sprite> itemSprites = new Dictionary<SurvivalItemType, Sprite>();

    [Header("Độ No (Hunger)")]
    public float maxHunger = 100f;
    public float currentHunger = 100f;
    [SerializeField] private float hungerDrainPerSecond = 0.25f;
    private float starvationTickTimer = 0f;

    public int WeaponForgeLevel { get; private set; } = 0;

    // Hệ thống Thanh Độ Bền Cần Câu Vàng (giống Minecraft: câu càng nhiều càng mòn tới vỡ!)
    public const int MAX_DURABILITY_STONE_TOOL = 30;
    public const int MAX_DURABILITY_PRO_ROD = 45;
    private readonly Dictionary<SurvivalItemType, int> toolDurability = new Dictionary<SurvivalItemType, int>();
    private readonly Dictionary<SurvivalItemType, RectTransform> slotDurabilityFillRts = new Dictionary<SurvivalItemType, RectTransform>();
    private readonly Dictionary<SurvivalItemType, Image> slotDurabilityFillImgs = new Dictionary<SurvivalItemType, Image>();
    private readonly Dictionary<SurvivalItemType, GameObject> slotDurabilityBgs = new Dictionary<SurvivalItemType, GameObject>();

    // UI References
    private Canvas uiCanvas;
    private RectTransform hungerBarFillRt;
    private Image hungerBarFillImg;
    private TextMeshProUGUI hungerValueText;
    private int lastDisplayedHungerPct = -1;

    private GameObject bagModalPanel;
    public bool IsBagOpen => bagModalPanel != null && bagModalPanel.activeSelf;
    private RectTransform bagBtnRt;
    private CanvasGroup bagBtnCg;
    private Image bagCoreImg;
    private Image bagRingImg;
    private RectTransform bookBtnRt;
    private CanvasGroup bookBtnCg;
    private bool bagIsOverloaded = false;
    private bool bagIsHeavy = false;
    private TextMeshProUGUI bagModalTitleText;
    private TextMeshProUGUI bagCloseBtnText;
    private TextMeshProUGUI detailUseBtnText;
    private TextMeshProUGUI detailDropBtnText;
    private GameObject itemDetailPopup;
    private Image detailIconImg;
    private TextMeshProUGUI detailTitleText;
    private TextMeshProUGUI detailDescText;
    private GameObject detailUseBtnObj;
    private SurvivalItemType selectedDetailItem = SurvivalItemType.Meat;
    private readonly Dictionary<SurvivalItemType, TextMeshProUGUI> bagSlotNameTexts = new Dictionary<SurvivalItemType, TextMeshProUGUI>();
    private readonly Dictionary<SurvivalItemType, TextMeshProUGUI> bagSlotCountTexts = new Dictionary<SurvivalItemType, TextMeshProUGUI>();
    private readonly Dictionary<SurvivalItemType, TextMeshProUGUI> bagSlotWeightTexts = new Dictionary<SurvivalItemType, TextMeshProUGUI>();
    private TextMeshProUGUI detailWeightText;
    private TextMeshProUGUI bagWeightSummaryText;
    private RectTransform bagWeightFillRt;
    private Image bagWeightFillImg;
    private TextMeshProUGUI forgeLevelLabel;

    public static SurvivalInventorySystem EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalInventorySystem>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }

        GameObject go = new GameObject("SurvivalInventorySystem");
        Instance = go.AddComponent<SurvivalInventorySystem>();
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

        foreach (SurvivalItemType t in System.Enum.GetValues(typeof(SurvivalItemType)))
        {
            inventory[t] = 0;
        }
        currentHunger = maxHunger;

        PreloadSprites();
        BuildSurvivalUI();
        RefreshUI();
        LocalizationManager.OnLanguageChanged += RefreshLocalizedTexts;
    }

    private void RefreshLocalizedTexts()
    {
        if (bagModalTitleText != null)
            bagModalTitleText.text = LocalizationManager.T("TÚI ĐỒ SINH TỒN", "SURVIVAL BAG");
        if (bagCloseBtnText != null)
            bagCloseBtnText.text = LocalizationManager.T("ĐÓNG", "CLOSE");
        if (detailUseBtnText != null)
            detailUseBtnText.text = LocalizationManager.T("DÙNG", "USE");
        if (detailDropBtnText != null)
            detailDropBtnText.text = LocalizationManager.T("GỠ BỎ (-1)", "DROP (-1)");

        foreach (var kv in bagSlotNameTexts)
        {
            if (kv.Value != null) kv.Value.text = GetItemNameVN(kv.Key);
        }
        RefreshUI();
        RefreshItemDetailPopup();
    }

    void Start()
    {
        // Ẩn triệt để khung Linh Hồn (ShardsUI / ShardsCounter) chỉ riêng trong Chế Độ Sinh Tồn
        HideStoryShardBarInSurvival();
        Invoke(nameof(HideStoryShardBarInSurvival), 0.35f);
        Invoke(nameof(HideStoryShardBarInSurvival), 1.20f);
    }

    private void HideStoryShardBarInSurvival()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;

        // Ẩn trực tiếp mọi component ShardsUI (đảm bảo thanh Linh Hồn không bao giờ thò ra dưới thanh Độ No!)
        var shardUis = FindObjectsByType<ShardsUI>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < shardUis.Length; i++)
        {
            if (shardUis[i] != null) shardUis[i].gameObject.SetActive(false);
        }

        string[] exactHideNames = new string[] { "ShardsCounter", "Row_AETHEL SHARDS", "ShardIcon", "ShardsPanel" };
        foreach (string targetName in exactHideNames)
        {
            GameObject go = GameObject.Find(targetName);
            if (go != null) go.SetActive(false);
        }

        var allRects = FindObjectsByType<RectTransform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < allRects.Length; i++)
        {
            if (allRects[i] == null) continue;
            string n = allRects[i].gameObject.name;
            if (n.Equals("ShardsCounter", System.StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Row_AETHEL SHARDS", System.StringComparison.OrdinalIgnoreCase) ||
                n.Equals("ShardsPanel", System.StringComparison.OrdinalIgnoreCase))
            {
                allRects[i].gameObject.SetActive(false);
            }
        }
    }

    void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= RefreshLocalizedTexts;
        if (Instance == this) Instance = null;
        if (uiCanvas != null) Destroy(uiCanvas.gameObject);
    }

    private static void PreloadSprites()
    {
        if (itemSprites.Count > 0) return;
        LoadItemSprite(SurvivalItemType.Wood,          "Survival/Items/item_wood");
        LoadItemSprite(SurvivalItemType.Meat,          "Survival/Items/item_meat");
        LoadItemSprite(SurvivalItemType.Fish,          "Survival/Items/item_fish_fillet");
        LoadItemSprite(SurvivalItemType.Herb,          "Survival/Items/item_herb");
        LoadItemSprite(SurvivalItemType.Iron,          "Survival/Items/item_iron");
        LoadItemSprite(SurvivalItemType.Honey,         "Survival/Items/item_honey");
        LoadItemSprite(SurvivalItemType.Gold,          "Survival/Items/item_gold");
        LoadItemSprite(SurvivalItemType.StarCrystal,   "Survival/Items/item_star");
        LoadItemSprite(SurvivalItemType.OctopusMeat,   "Survival/Items/item_octopus_meat");
        LoadItemSprite(SurvivalItemType.ShellfishMeat, "Survival/Items/item_shellfish_meat");
        LoadFullTextureItemSprite(SurvivalItemType.RareSeafood,   "Survival/Items/item_rare_seafood");
        LoadItemSprite(SurvivalItemType.CraftingTable, "Survival/Items/item_crafting_table");
        LoadFullTextureItemSprite(SurvivalItemType.Campfire, "Survival/Crafting/world_campfire_out");
        LoadItemSprite(SurvivalItemType.StoneTool,     "Survival/Items/item_stone_tool");
        LoadItemSprite(SurvivalItemType.ProFishingRod, "Survival/Items/item_pro_rod");
        LoadItemSprite(SurvivalItemType.CookedMeal,    "Survival/Items/item_cooked_meal");
        LoadFullTextureItemSprite(SurvivalItemType.CookedMeat,      "Survival/Items/item_cooked_meat");
        LoadFullTextureItemSprite(SurvivalItemType.CookedFish,      "Survival/Items/item_cooked_fish");
        LoadFullTextureItemSprite(SurvivalItemType.CookedOctopus,   "Survival/Items/item_cooked_octopus");
        LoadFullTextureItemSprite(SurvivalItemType.CookedShellfish, "Survival/Items/item_cooked_shellfish");
        LoadFullTextureItemSprite(SurvivalItemType.Bed,             "Survival/Building/bed");
        LoadFullTextureItemSprite(SurvivalItemType.Chest,           "Survival/Building/chest_closed");
        LoadFullTextureItemSprite(SurvivalItemType.Tomato,          "Survival/Farming/item_tomato");
        LoadFullTextureItemSprite(SurvivalItemType.Strawberry,      "Survival/Farming/item_strawberry");
        LoadFullTextureItemSprite(SurvivalItemType.Scallion,        "Survival/Farming/item_scallion");
        LoadFullTextureItemSprite(SurvivalItemType.Potato,          "Survival/Farming/item_potato");
        LoadFullTextureItemSprite(SurvivalItemType.Onion,           "Survival/Farming/item_onion");
    }

    private static void LoadFullTextureItemSprite(SurvivalItemType type, string resPath)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex != null)
        {
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            itemSprites[type] = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 32f);
        }
    }

    private static void LoadItemSprite(SurvivalItemType type, string resPath)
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
        else if (sp.texture != null)
        {
            sp.texture.filterMode = FilterMode.Point;
        }
        if (sp != null) itemSprites[type] = sp;
    }

    public static Sprite GetItemSprite(SurvivalItemType type)
    {
        PreloadSprites();
        return itemSprites.TryGetValue(type, out Sprite sp) ? sp : null;
    }

    public static string GetItemNameVN(SurvivalItemType type)
    {
        switch (type)
        {
            case SurvivalItemType.Wood:          return LocalizationManager.T("Gỗ", "Wood");
            case SurvivalItemType.Meat:          return LocalizationManager.T("Thịt", "Meat");
            case SurvivalItemType.Fish:          return LocalizationManager.T("Phi Lê Cá", "Fish Fillet");
            case SurvivalItemType.OctopusMeat:   return LocalizationManager.T("Xúc Tu", "Tentacle");
            case SurvivalItemType.ShellfishMeat: return LocalizationManager.T("Thịt Sò Ốc", "Shellfish");
            case SurvivalItemType.RareSeafood:   return LocalizationManager.T("Mỹ Vị Hồ", "Rare Delicacy");
            case SurvivalItemType.CraftingTable: return LocalizationManager.T("Bàn Chế Tạo", "Craft Table");
            case SurvivalItemType.Campfire:      return LocalizationManager.T("Lửa Trại", "Campfire");
            case SurvivalItemType.StoneTool:     return LocalizationManager.T("Công Cụ Đá", "Stone Tool");
            case SurvivalItemType.ProFishingRod:   return LocalizationManager.T("Cần Câu Vàng", "Golden Rod");
            case SurvivalItemType.CookedMeal:      return LocalizationManager.T("Xiên Nướng", "Roast Skewer");
            case SurvivalItemType.CookedMeat:      return LocalizationManager.T("Thịt Nướng", "Grilled Steak");
            case SurvivalItemType.CookedFish:      return LocalizationManager.T("Cá Nướng", "Grilled Fish");
            case SurvivalItemType.CookedOctopus:   return LocalizationManager.T("Xúc Tu Nướng", "Grilled Tentacle");
            case SurvivalItemType.CookedShellfish: return LocalizationManager.T("Sò Ốc Nướng", "Roasted Shellfish");
            case SurvivalItemType.StarCrystal:     return LocalizationManager.T("Tinh Thể Xanh", "Azure Crystal");
            case SurvivalItemType.Iron:            return LocalizationManager.T("Đá", "Stone");
            case SurvivalItemType.Bed:             return LocalizationManager.T("Giường Ngủ", "Bed");
            case SurvivalItemType.Chest:           return LocalizationManager.T("Rương Đồ", "Storage Chest");
            case SurvivalItemType.Tomato:          return LocalizationManager.T("Cà Chua", "Tomato");
            case SurvivalItemType.Strawberry:      return LocalizationManager.T("Dâu Tây", "Strawberry");
            case SurvivalItemType.Scallion:        return LocalizationManager.T("Hành Lá", "Scallion");
            case SurvivalItemType.Potato:          return LocalizationManager.T("Khoai Tây", "Potato");
            case SurvivalItemType.Onion:           return LocalizationManager.T("Hành Tây", "Onion");
            default: return type.ToString();
        }
    }

    /// <summary>
    /// Quy đổi mỗi loại thịt/hải sản sống sang đúng món chín tương ứng khi nướng trên Lửa Trại!
    /// </summary>
    public static SurvivalItemType GetCookedVariant(SurvivalItemType rawType)
    {
        switch (rawType)
        {
            case SurvivalItemType.Meat:          return SurvivalItemType.CookedMeat;
            case SurvivalItemType.Fish:          return SurvivalItemType.CookedFish;
            case SurvivalItemType.OctopusMeat:   return SurvivalItemType.CookedOctopus;
            case SurvivalItemType.ShellfishMeat: return SurvivalItemType.CookedShellfish;
            default:                             return SurvivalItemType.CookedMeal;
        }
    }

    /// <summary>
    /// Trọng lượng thực tế (kg) của từng loại vật phẩm trong Chế Độ Sinh Tồn.
    /// </summary>
    public static float GetItemUnitWeight(SurvivalItemType type)
    {
        switch (type)
        {
            case SurvivalItemType.Wood:            return 0.8f;
            case SurvivalItemType.Iron:            return 1.5f;
            case SurvivalItemType.Meat:            return 0.4f;
            case SurvivalItemType.Fish:            return 0.4f;
            case SurvivalItemType.OctopusMeat:     return 0.45f;
            case SurvivalItemType.ShellfishMeat:   return 0.35f;
            case SurvivalItemType.RareSeafood:     return 0.5f;
            case SurvivalItemType.CookedMeal:      return 0.35f;
            case SurvivalItemType.CookedMeat:      return 0.35f;
            case SurvivalItemType.CookedFish:      return 0.30f;
            case SurvivalItemType.CookedOctopus:   return 0.35f;
            case SurvivalItemType.CookedShellfish: return 0.30f;
            case SurvivalItemType.CraftingTable:   return 4.0f;
            case SurvivalItemType.Campfire:        return 3.5f;
            case SurvivalItemType.Bed:             return 4.5f;
            case SurvivalItemType.Chest:           return 3.8f;
            case SurvivalItemType.ProFishingRod:   return 1.2f;
            case SurvivalItemType.StarCrystal:     return 0.5f;
            case SurvivalItemType.Tomato:          return 0.25f;
            case SurvivalItemType.Strawberry:      return 0.20f;
            case SurvivalItemType.Scallion:        return 0.15f;
            case SurvivalItemType.Potato:          return 0.30f;
            case SurvivalItemType.Onion:           return 0.25f;
            default:                               return 0.2f;
        }
    }

    public float GetTotalBagWeight()
    {
        float total = 0f;
        foreach (var kv in inventory)
        {
            if (kv.Value > 0) total += kv.Value * GetItemUnitWeight(kv.Key);
        }
        return total;
    }

    public float GetMaxCarryWeight()
    {
        int lv = PlayerLevelSystem.Instance != null ? Mathf.Max(1, PlayerLevelSystem.Instance.CurrentLevel) : 1;
        return 120f + (lv - 1) * 15f;
    }

    public float GetEncumbranceSpeedMultiplier()
    {
        float maxW = Mathf.Max(1f, GetMaxCarryWeight());
        float ratio = GetTotalBagWeight() / maxW;
        if (ratio >= 1.0f) return 0.55f; // Quá tải: di chuyển nặng nề 55%
        if (ratio >= 0.80f) return 0.82f; // Nặng: giảm nhẹ còn 82%
        return 1.0f;
    }

    public int GetCount(SurvivalItemType type) => inventory.TryGetValue(type, out int v) ? v : 0;

    public void AddItem(SurvivalItemType type, int amount = 1)
    {
        if (amount <= 0) return;
        int prev = GetCount(type);
        inventory[type] = prev + amount;
        if (prev == 0 && IsDurableTool(type)) toolDurability[type] = GetMaxDurability(type);
        ShowToast($"+{amount} {GetItemNameVN(type)}");
        RefreshUI();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    public void AddItemSilent(SurvivalItemType type, int amount)
    {
        if (amount <= 0) return;
        int prev = GetCount(type);
        inventory[type] = prev + amount;
        if (prev == 0 && IsDurableTool(type)) toolDurability[type] = GetMaxDurability(type);
        RefreshUI();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    // ─── HỆ THỐNG ĐỘ BỀN CẦN CÂU (MINECRAFT DURABILITY) ────────────────────

    public static bool IsDurableTool(SurvivalItemType t)
    {
        return t == SurvivalItemType.ProFishingRod;
    }

    public static int GetMaxDurability(SurvivalItemType t)
    {
        if (t == SurvivalItemType.ProFishingRod) return MAX_DURABILITY_PRO_ROD;
        return 0;
    }

    public int GetToolDurability(SurvivalItemType t)
    {
        if (!IsDurableTool(t) || GetCount(t) <= 0) return 0;
        if (!toolDurability.TryGetValue(t, out int d) || d <= 0)
        {
            d = GetMaxDurability(t);
            toolDurability[t] = d;
        }
        return d;
    }

    public int GetEquippedToolId() => -1;

    public void ConsumeToolDurability(SurvivalItemType t, int amount = 1)
    {
        if (!IsDurableTool(t) || GetCount(t) <= 0) return;
        int cur = GetToolDurability(t) - amount;
        if (cur <= 0)
        {
            inventory[t] = Mathf.Max(0, GetCount(t) - 1);
            toolDurability[t] = GetCount(t) > 0 ? GetMaxDurability(t) : 0;
            if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
            Transform p = FindPlayerTransform();
            if (p != null)
            {
                DamagePopup.CreateText(p.position + new Vector3(0f, 1.95f, 0f),
                    LocalizationManager.T($"{GetItemNameVN(t)} đã gãy!", $"{GetItemNameVN(t)} broke!"),
                    new Color(1f, 0.35f, 0.28f));
            }
        }
        else
        {
            toolDurability[t] = cur;
        }
        RefreshUI();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    public void RestoreToolState(int savedEquippedId, int savedStoneDur, int savedRodDur)
    {
        toolDurability[SurvivalItemType.ProFishingRod] = savedRodDur > 0 ? savedRodDur : (GetCount(SurvivalItemType.ProFishingRod) > 0 ? MAX_DURABILITY_PRO_ROD : 0);
        RefreshUI();
    }

    public int[] ExtractAllItemsForDeathBag()
    {
        var types = (SurvivalItemType[])System.Enum.GetValues(typeof(SurvivalItemType));
        int[] dropped = new int[types.Length];
        for (int i = 0; i < types.Length; i++)
        {
            dropped[i] = GetCount(types[i]);
            inventory[types[i]] = 0;
        }
        RefreshUI();
        return dropped;
    }

    public void RestoreInventoryState(int[] counts, float savedHunger, int savedForgeLevel)
    {
        var types = (SurvivalItemType[])System.Enum.GetValues(typeof(SurvivalItemType));
        if (counts != null)
        {
            for (int i = 0; i < types.Length && i < counts.Length; i++)
                inventory[types[i]] = Mathf.Max(0, counts[i]);
        }
        currentHunger = Mathf.Clamp(savedHunger, 0f, maxHunger);
        WeaponForgeLevel = Mathf.Max(0, savedForgeLevel);
        RefreshUI();
    }

    public void ResetHungerFull()
    {
        currentHunger = maxHunger;
        starvationTickTimer = 0f;
        UpdateHungerBar();
    }

    public bool ConsumeItem(SurvivalItemType type, int amount)
    {
        if (GetCount(type) < amount) return false;
        inventory[type] -= amount;
        RefreshUI();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        return true;
    }

    void Update()
    {
        // Tự động ẩn HUD Sinh Tồn khi mở Settings, Bản Đồ Toàn Cảnh hoặc Trình Tùy Chỉnh Nút để không bao giờ đè lên popup!
        bool modalBlocking =
            (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) ||
            (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy) ||
            (MobileControlsLayoutEditor.Instance != null);
        if (uiCanvas != null && uiCanvas.enabled == modalBlocking)
        {
            uiCanvas.enabled = !modalBlocking;
        }

        if (Time.timeScale <= 0.001f || PlayerHealth.IsPlayerDead) return;

        // Chớp đỏ nút Túi Đồ tròn khi mang quá tải (hoặc cam nhẹ khi túi nặng) — sạch HUD, dễ nhận biết ngay!
        if (bagCoreImg != null && bagRingImg != null)
        {
            if (bagIsOverloaded)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 8.5f);
                bagCoreImg.color = Color.Lerp(new Color(0.28f, 0.05f, 0.05f, 0.96f), new Color(0.78f, 0.14f, 0.12f, 0.98f), pulse);
                bagRingImg.color = Color.Lerp(new Color(1f, 0.45f, 0.38f, 1f), new Color(1f, 0.18f, 0.14f, 1f), pulse);
            }
            else if (bagIsHeavy)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 4.5f);
                bagCoreImg.color = Color.Lerp(new Color(0.10f, 0.10f, 0.12f, 0.94f), new Color(0.42f, 0.24f, 0.06f, 0.96f), pulse);
                bagRingImg.color = Color.Lerp(Color.white, new Color(1f, 0.72f, 0.25f, 1f), pulse);
            }
            else
            {
                bagCoreImg.color = new Color(0.08f, 0.10f, 0.14f, 0.94f);
                bagRingImg.color = Color.white;
            }
        }

        float dt = Time.deltaTime;

        // Giảm Độ No theo thời gian sinh tồn
        if (currentHunger > 0f)
        {
            currentHunger = Mathf.Max(0f, currentHunger - hungerDrainPerSecond * dt);
            UpdateHungerBar();
        }

        // Cơ chế Đói: Khi thanh Độ No dưới 20% -> cứ mỗi 3 giây trừ 5% Máu tối đa!
        if (currentHunger < maxHunger * 0.20f)
        {
            starvationTickTimer += dt;
            if (starvationTickTimer >= 3.0f)
            {
                starvationTickTimer = 0f;
                var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
                if (ph != null && !ph.IsDead)
                {
                    int dmg = Mathf.Max(1, Mathf.RoundToInt(ph.MaxHealth * 0.05f));
                    ph.TakeDamage(dmg);
                    ShowToast($"ĐÓI BỤNG! -{dmg} MÁU — HÃY ĂN THỊT / CÁ");
                }
            }
        }
        else
        {
            starvationTickTimer = 0f;
        }
    }

    public void ShowToast(string msg)
    {
        // Đã tắt thanh thông báo đen giữa màn hình theo yêu cầu UI gọn sạch
    }

    public void ApplyCustomControlLayout()
    {
        if (bagBtnRt == null) return;
        float posX = PlayerPrefs.GetFloat("Game_Controls_SurvivalBag_PosX", MobileControlsLayoutEditor.DEFAULT_SURVIVAL_BAG_X);
        float posY = PlayerPrefs.GetFloat("Game_Controls_SurvivalBag_PosY", MobileControlsLayoutEditor.DEFAULT_SURVIVAL_BAG_Y);
        float scale = Mathf.Clamp(PlayerPrefs.GetFloat("Game_Controls_ButtonScale", 1.25f), 0.70f, 2.00f);
        float opacity = Mathf.Clamp(PlayerPrefs.GetFloat("Game_Controls_Opacity", 1.0f), 0.30f, 1.0f);

        bagBtnRt.anchoredPosition = new Vector2(posX, posY);
        bagBtnRt.localScale = Vector3.one * scale;
        if (bagBtnCg != null) bagBtnCg.alpha = opacity;

        // Nút Sổ Công Thức nằm độc lập ngay bên trái nút Túi Đồ (đồng bộ scale & opacity)
        if (bookBtnRt != null)
        {
            bookBtnRt.anchoredPosition = new Vector2(posX - 102f * scale, posY);
            bookBtnRt.localScale = Vector3.one * scale;
            if (bookBtnCg != null) bookBtnCg.alpha = opacity;
        }
    }

    public void ToggleBagModal()
    {
        if (bagModalPanel == null) return;
        bool next = !bagModalPanel.activeSelf;
        bagModalPanel.SetActive(next);
        if (next && itemDetailPopup != null)
        {
            itemDetailPopup.SetActive(true);
            RefreshItemDetailPopup();
        }
        else if (!next && itemDetailPopup != null)
        {
            itemDetailPopup.SetActive(false);
        }
        RefreshUI();
        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.PlayButtonClick();
            SoundManager.Instance.SetSurvivalBagMusic(next);
        }
    }

    private void OpenItemDetailPopup(SurvivalItemType type)
    {
        selectedDetailItem = type;
        if (itemDetailPopup == null) return;

        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        itemDetailPopup.SetActive(true);
        RefreshItemDetailPopup();
    }

    private void CloseItemDetailPopup()
    {
        if (itemDetailPopup != null) itemDetailPopup.SetActive(false);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
    }

    private void RefreshItemDetailPopup()
    {
        if (itemDetailPopup == null || !itemDetailPopup.activeSelf) return;

        int cnt = GetCount(selectedDetailItem);
        if (detailIconImg != null) detailIconImg.sprite = GetItemSprite(selectedDetailItem);
        if (detailTitleText != null) detailTitleText.text = $"{GetItemNameVN(selectedDetailItem).ToUpper()}  (x{cnt})";
        if (detailWeightText != null)
        {
            float unitW = GetItemUnitWeight(selectedDetailItem);
            float totalW = unitW * cnt;
            detailWeightText.text = LocalizationManager.T(
                $"Trọng lượng: {unitW:0.##} kg / cái  •  Tổng: {totalW:0.#} kg",
                $"Weight: {unitW:0.##} kg each  •  Total: {totalW:0.#} kg");
        }

        if (detailDescText != null)
        {
            switch (selectedDetailItem)
            {
                case SurvivalItemType.Meat:
                    detailDescText.text = LocalizationManager.T(
                        "Thịt sống từ Gobu/Goru. ĂN SỐNG SẼ MẤT -15 MÁU!\nHãy nướng trên Lửa Trại thành Thịt Nướng!",
                        "Raw meat from Gobu/Goru. EATING RAW DEALS -15 HP!\nGrill on a Campfire into Grilled Steak!");
                    break;
                case SurvivalItemType.Fish:
                    detailDescText.text = LocalizationManager.T(
                        "Phi lê cá sống. ĂN SỐNG SẼ MẤT -12 MÁU!\nHãy nướng trên Lửa Trại thành Cá Nướng.",
                        "Raw fish fillet. EATING RAW DEALS -12 HP!\nGrill on a Campfire into Grilled Fish.");
                    break;
                case SurvivalItemType.OctopusMeat:
                    detailDescText.text = LocalizationManager.T(
                        "Xúc tu bạch tuộc sống. ĂN SỐNG SẼ MẤT -14 MÁU!\nNướng trên Lửa Trại thành Xúc Tu Nướng.",
                        "Raw octopus tentacle. EATING RAW DEALS -14 HP!\nGrill on a Campfire into Grilled Tentacle.");
                    break;
                case SurvivalItemType.ShellfishMeat:
                    detailDescText.text = LocalizationManager.T(
                        "Thịt sò ốc sống. ĂN SỐNG SẼ MẤT -12 MÁU!\nNướng trên Lửa Trại thành Sò Ốc Nướng.",
                        "Raw shellfish meat. EATING RAW DEALS -12 HP!\nGrill on a Campfire into Roasted Shellfish.");
                    break;
                case SurvivalItemType.RareSeafood:
                    detailDescText.text = LocalizationManager.T(
                        "Mỹ vị quý hiếm từ Kỳ Nhông & Sao Biển.\nĂn trực tiếp hồi +65 Máu và +55% Độ No!",
                        "Rare delicacy from Axolotl & Starfish.\nEat directly to restore +65 HP and +55% Hunger!");
                    break;
                case SurvivalItemType.Wood:
                    detailDescText.text = LocalizationManager.T(
                        "Khúc gỗ khai thác từ cây rừng.\nNguyên liệu cơ bản để chế tạo và dựng công trình.",
                        "Timber harvested from forest trees.\nCore material for crafting and building.");
                    break;
                case SurvivalItemType.Iron:
                    detailDescText.text = LocalizationManager.T(
                        "Đá thô khai thác từ trụ đá và Cua Đá Goru.\nNguyên liệu cứng để chế tạo trang bị và công trình.",
                        "Rough stone mined from rock pillars and Goru.\nSturdy material for crafting gear and structures.");
                    break;
                case SurvivalItemType.CraftingTable:
                    detailDescText.text = LocalizationManager.T(
                        "Bàn Chế Tạo kiểu Minecraft (dùng vĩnh viễn).\nBấm ĐẶT XUỐNG để mở lưới chế tạo 3x3!",
                        "Minecraft-style Workbench (never wears out).\nTap PLACE to open the 3x3 crafting grid!");
                    break;
                case SurvivalItemType.Campfire:
                    detailDescText.text = LocalizationManager.T(
                        "Lửa Trại chiếu sáng ban đêm & NƯỚNG THỊT/CÁ.\nCẩn thận: Nước mưa sẽ làm tắt lửa!",
                        "Campfire lights the dark night & COOKS MEAT/FISH.\nWarning: Rain will extinguish the fire!");
                    break;
                case SurvivalItemType.ProFishingRod:
                    {
                        int dur = GetToolDurability(SurvivalItemType.ProFishingRod);
                        detailDescText.text = LocalizationManager.T(
                            $"Cần Câu Vàng (Độ bền: {dur}/{MAX_DURABILITY_PRO_ROD}).\nTự động kích hoạt khi câu cá: mở rộng vùng Chuẩn/Hoàn Hảo & tăng bóng hiếm!",
                            $"Golden Rod (Durability: {dur}/{MAX_DURABILITY_PRO_ROD}).\nAuto-active while fishing: widens Good/Perfect zones & boosts rare fish!");
                    }
                    break;
                case SurvivalItemType.CookedMeal:
                    detailDescText.text = LocalizationManager.T(
                        "Xiên nướng tổng hợp (chế ở Bàn 3x3: 1 Gỗ + 1 Thịt/Cá).\nDùng để hồi +70 Máu và +75% Độ No!",
                        "Savory roast skewer (3x3 Table: 1 Wood + 1 Meat/Fish).\nUse to restore +70 HP and +75% Hunger!");
                    break;
                case SurvivalItemType.CookedMeat:
                    detailDescText.text = LocalizationManager.T(
                        "Thịt nướng cháy cạnh thơm lừng (nướng tại Lửa Trại).\nDùng để hồi +60 Máu và +65% Độ No!",
                        "Juicy seared steak (grilled at a Campfire).\nUse to restore +60 HP and +65% Hunger!");
                    break;
                case SurvivalItemType.CookedFish:
                    detailDescText.text = LocalizationManager.T(
                        "Phi lê cá nướng vàng giòn (nướng tại Lửa Trại).\nDùng để hồi +52 Máu và +60% Độ No!",
                        "Golden grilled fish fillet (grilled at a Campfire).\nUse to restore +52 HP and +60% Hunger!");
                    break;
                case SurvivalItemType.CookedOctopus:
                    detailDescText.text = LocalizationManager.T(
                        "Xúc tu nướng giòn rụm (nướng tại Lửa Trại).\nDùng để hồi +58 Máu và +64% Độ No!",
                        "Char-grilled octopus tentacle (grilled at a Campfire).\nUse to restore +58 HP and +64% Hunger!");
                    break;
                case SurvivalItemType.CookedShellfish:
                    detailDescText.text = LocalizationManager.T(
                        "Sò ốc nướng mỡ hành béo ngậy (nướng tại Lửa Trại).\nDùng để hồi +50 Máu và +58% Độ No!",
                        "Roasted herb-butter shellfish (grilled at a Campfire).\nUse to restore +50 HP and +58% Hunger!");
                    break;
                case SurvivalItemType.StarCrystal:
                    detailDescText.text = LocalizationManager.T(
                        "Lõi tinh thể xanh quý hiếm rơi từ Boss Vệ Thần Đá (góc Đông Bắc).\nNguyên liệu cao cấp để chế tạo trang bị Sinh Tồn đặc biệt!",
                        "Rare azure core dropped by the Azure Crystal Sentinel Boss (Northeast).\nHigh-tier material for crafting special survival gear!");
                    break;
                case SurvivalItemType.Bed:
                    detailDescText.text = LocalizationManager.T(
                        "Giường ngủ chế tạo từ Bàn 3x3 (5 Gỗ + 1 Đá).\nBấm ĐẶT XUỐNG trong nhà để đặt điểm hồi sinh và ngủ qua đêm!",
                        "Bed crafted at the 3x3 Table (5 Wood + 1 Stone).\nTap PLACE inside a house to set respawn point and sleep through the night!");
                    break;
                case SurvivalItemType.Chest:
                    detailDescText.text = LocalizationManager.T(
                        "Rương chứa đồ chế tạo từ Bàn 3x3 (8 Gỗ + 1 Đá).\nBấm ĐẶT XUỐNG để cất trữ vật phẩm không tính cân nặng, an toàn khi chết!",
                        "Storage Chest crafted at the 3x3 Table (8 Wood + 1 Stone).\nTap PLACE to store items weight-free and safe on death!");
                    break;
                case SurvivalItemType.Tomato:
                    detailDescText.text = LocalizationManager.T(
                        "Cà chua chín mọng do Nông Dân tự trồng và thu hoạch bỏ vào rương nhà.\nĂn trực tiếp hồi +32 Máu, +35% Độ No và +8 Tinh Thần!",
                        "Fresh ripe tomato grown and harvested by your Farmer NPC.\nEat directly to restore +32 HP, +35% Hunger, and +8 Sanity!");
                    break;
                case SurvivalItemType.Strawberry:
                    detailDescText.text = LocalizationManager.T(
                        "Dâu tây đỏ ngọt do Nông Dân tự chăm bón & thu hoạch bỏ vào rương nhà.\nĂn trực tiếp hồi +35 Máu, +30% Độ No và +15 Tinh Thần!",
                        "Sweet ripe strawberry grown by your Farmer NPC.\nEat directly to restore +35 HP, +30% Hunger, and +15 Sanity!");
                    break;
                case SurvivalItemType.Scallion:
                    detailDescText.text = LocalizationManager.T(
                        "Hành lá tươi xanh từ vườn nhà Nông Dân.\nĂn trực tiếp hồi +20 Máu, +28% Độ No và +6 Tinh Thần!",
                        "Fresh green scallion harvested from your home garden.\nEat directly to restore +20 HP, +28% Hunger, and +6 Sanity!");
                    break;
                case SurvivalItemType.Potato:
                    detailDescText.text = LocalizationManager.T(
                        "Khoai tây chắc củ từ vườn nhà Nông Dân.\nĂn trực tiếp hồi +28 Máu và +45% Độ No!",
                        "Hearty potato harvested from your home garden.\nEat directly to restore +28 HP and +45% Hunger!");
                    break;
                case SurvivalItemType.Onion:
                    detailDescText.text = LocalizationManager.T(
                        "Hành tây thơm ngọt từ vườn nhà Nông Dân.\nĂn trực tiếp hồi +26 Máu, +34% Độ No và +8 Tinh Thần!",
                        "Crisp onion harvested from your home garden.\nEat directly to restore +26 HP, +34% Hunger, and +8 Sanity!");
                    break;
                default:
                    detailDescText.text = LocalizationManager.T(
                        "Tài nguyên thu thập được trong thế giới sinh tồn.",
                        "Resource gathered in the survival wilderness.");
                    break;
            }
        }

        // Hiện nút DÙNG với đồ ăn, hoặc nút ĐẶT XUỐNG với Bàn Chế Tạo, Lửa Trại, Giường, Rương
        if (detailUseBtnObj != null)
        {
            bool isPlaceable = selectedDetailItem == SurvivalItemType.CraftingTable ||
                               selectedDetailItem == SurvivalItemType.Campfire ||
                               selectedDetailItem == SurvivalItemType.Bed ||
                               selectedDetailItem == SurvivalItemType.Chest;
            bool isEdible = selectedDetailItem == SurvivalItemType.Meat ||
                            selectedDetailItem == SurvivalItemType.Fish ||
                            selectedDetailItem == SurvivalItemType.OctopusMeat ||
                            selectedDetailItem == SurvivalItemType.ShellfishMeat ||
                            selectedDetailItem == SurvivalItemType.RareSeafood ||
                            selectedDetailItem == SurvivalItemType.CookedMeal ||
                            selectedDetailItem == SurvivalItemType.CookedMeat ||
                            selectedDetailItem == SurvivalItemType.CookedFish ||
                            selectedDetailItem == SurvivalItemType.CookedOctopus ||
                            selectedDetailItem == SurvivalItemType.CookedShellfish ||
                            selectedDetailItem == SurvivalItemType.Tomato ||
                            selectedDetailItem == SurvivalItemType.Strawberry ||
                            selectedDetailItem == SurvivalItemType.Scallion ||
                            selectedDetailItem == SurvivalItemType.Potato ||
                            selectedDetailItem == SurvivalItemType.Onion;
            detailUseBtnObj.SetActive(isEdible || isPlaceable);
            if (detailUseBtnText != null)
            {
                detailUseBtnText.text = isPlaceable
                    ? LocalizationManager.T("ĐẶT XUỐNG", "PLACE")
                    : LocalizationManager.T("DÙNG", "USE");
            }
        }
    }

    private void OnDetailUseClicked()
    {
        if (selectedDetailItem == SurvivalItemType.CraftingTable ||
            selectedDetailItem == SurvivalItemType.Campfire ||
            selectedDetailItem == SurvivalItemType.Bed ||
            selectedDetailItem == SurvivalItemType.Chest)
        {
            if (GetCount(selectedDetailItem) > 0)
            {
                if (bagModalPanel != null) bagModalPanel.SetActive(false);
                if (itemDetailPopup != null) itemDetailPopup.SetActive(false);
                if (SoundManager.Instance != null)
                {
                    SoundManager.Instance.PlayButtonClick();
                    SoundManager.Instance.SetSurvivalBagMusic(false);
                }
                SurvivalStructurePlacer.EnsureInstance()?.BeginPlacement(selectedDetailItem);
            }
            return;
        }
        if (selectedDetailItem == SurvivalItemType.CookedMeal)
        {
            if (ConsumeItem(SurvivalItemType.CookedMeal, 1))
                HealAndFeed(70, 75f, LocalizationManager.T("Đã ăn Xiên Nướng (+70 Máu, +75 No)", "Ate Roast Skewer (+70 HP, +75 Hunger)"), true);
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.CookedMeat)
        {
            if (ConsumeItem(SurvivalItemType.CookedMeat, 1))
                HealAndFeed(60, 65f, LocalizationManager.T("Đã ăn Thịt Nướng (+60 Máu, +65 No)", "Ate Grilled Steak (+60 HP, +65 Hunger)"), true);
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.CookedFish)
        {
            if (ConsumeItem(SurvivalItemType.CookedFish, 1))
                HealAndFeed(52, 60f, LocalizationManager.T("Đã ăn Cá Nướng (+52 Máu, +60 No)", "Ate Grilled Fish (+52 HP, +60 Hunger)"), true);
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.CookedOctopus)
        {
            if (ConsumeItem(SurvivalItemType.CookedOctopus, 1))
                HealAndFeed(58, 64f, LocalizationManager.T("Đã ăn Xúc Tu Nướng (+58 Máu, +64 No)", "Ate Grilled Tentacle (+58 HP, +64 Hunger)"), true);
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.CookedShellfish)
        {
            if (ConsumeItem(SurvivalItemType.CookedShellfish, 1))
                HealAndFeed(50, 58f, LocalizationManager.T("Đã ăn Sò Ốc Nướng (+50 Máu, +58 No)", "Ate Roasted Shellfish (+50 HP, +58 Hunger)"), true);
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.Tomato)
        {
            if (ConsumeItem(SurvivalItemType.Tomato, 1))
            {
                HealAndFeed(32, 35f, LocalizationManager.T("Đã ăn Cà Chua tươi (+32 Máu, +35 No, +8 Tinh Thần)", "Ate Fresh Tomato (+32 HP, +35 Hunger, +8 Sanity)"), false);
                SurvivalStatusSystem.Instance?.AddSanity(8f);
            }
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.Strawberry)
        {
            if (ConsumeItem(SurvivalItemType.Strawberry, 1))
            {
                HealAndFeed(35, 30f, LocalizationManager.T("Đã ăn Dâu Tây ngọt (+35 Máu, +30 No, +15 Tinh Thần)", "Ate Sweet Strawberry (+35 HP, +30 Hunger, +15 Sanity)"), false);
                SurvivalStatusSystem.Instance?.AddSanity(15f);
            }
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.Scallion)
        {
            if (ConsumeItem(SurvivalItemType.Scallion, 1))
            {
                HealAndFeed(20, 28f, LocalizationManager.T("Đã ăn Hành Lá tươi (+20 Máu, +28 No, +6 Tinh Thần)", "Ate Fresh Scallion (+20 HP, +28 Hunger, +6 Sanity)"), false);
                SurvivalStatusSystem.Instance?.AddSanity(6f);
            }
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.Potato)
        {
            if (ConsumeItem(SurvivalItemType.Potato, 1))
            {
                HealAndFeed(28, 45f, LocalizationManager.T("Đã ăn Khoai Tây (+28 Máu, +45 No)", "Ate Hearty Potato (+28 HP, +45 Hunger)"), false);
            }
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.Onion)
        {
            if (ConsumeItem(SurvivalItemType.Onion, 1))
            {
                HealAndFeed(26, 34f, LocalizationManager.T("Đã ăn Hành Tây (+26 Máu, +34 No, +8 Tinh Thần)", "Ate Crisp Onion (+26 HP, +34 Hunger, +8 Sanity)"), false);
                SurvivalStatusSystem.Instance?.AddSanity(8f);
            }
            RefreshItemDetailPopup();
            return;
        }
        if (selectedDetailItem == SurvivalItemType.Meat)
        {
            EatRawFood(SurvivalItemType.Meat, 15, 18f);
            RefreshItemDetailPopup();
        }
        else if (selectedDetailItem == SurvivalItemType.Fish)
        {
            EatRawFood(SurvivalItemType.Fish, 12, 16f);
            RefreshItemDetailPopup();
        }
        else if (selectedDetailItem == SurvivalItemType.OctopusMeat)
        {
            EatRawFood(SurvivalItemType.OctopusMeat, 14, 20f);
            RefreshItemDetailPopup();
        }
        else if (selectedDetailItem == SurvivalItemType.ShellfishMeat)
        {
            EatRawFood(SurvivalItemType.ShellfishMeat, 12, 15f);
            RefreshItemDetailPopup();
        }
        else if (selectedDetailItem == SurvivalItemType.RareSeafood)
        {
            if (ConsumeItem(SurvivalItemType.RareSeafood, 1))
                HealAndFeed(65, 55f, LocalizationManager.T("Đã dùng Mỹ Vị Hồ (+65 Máu, +55 No)", "Used Rare Delicacy (+65 HP, +55 Hunger)"));
            RefreshItemDetailPopup();
        }
    }

    private void EatRawFood(SurvivalItemType type, int hpPenalty, float hungerGain)
    {
        if (!ConsumeItem(type, 1)) return;
        currentHunger = Mathf.Min(maxHunger, currentHunger + hungerGain);
        UpdateHungerBar();

        var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
        if (ph != null && !ph.IsDead)
        {
            ph.TakeDamage(hpPenalty);
        }
        Transform p = FindPlayerTransform();
        if (p != null)
        {
            DamagePopup.CreateText(p.position + new Vector3(0f, 1.9f, 0f),
                LocalizationManager.T($"Ăn đồ sống! -{hpPenalty} Máu", $"Raw food! -{hpPenalty} HP"),
                new Color(0.95f, 0.32f, 0.25f));
        }
        if (SoundManager.Instance != null) SoundManager.Instance.PlayPlayerHurt();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    private void OnDetailDropOneClicked()
    {
        if (ConsumeItem(selectedDetailItem, 1))
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
            Transform p = FindPlayerTransform();
            Vector3 dropOrigin = p != null ? p.position + new Vector3(0f, 0.35f, 0f) : Vector3.zero;
            // Văng vật phẩm ra ngoài mặt đất và khóa nhặt trong 10 giây!
            SurvivalLootDrop.Spawn(selectedDetailItem, dropOrigin, 1, 10.0f);
            RefreshItemDetailPopup();
        }
    }

    // ─── HÀNH ĐỘNG SỬ DỤNG & CHẾ TẠO ──────────────────────────────────────

    private void OnOpenEncyclopediaClicked()
    {
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        if (bagModalPanel != null && bagModalPanel.activeSelf)
        {
            bagModalPanel.SetActive(false);
            if (itemDetailPopup != null) itemDetailPopup.SetActive(false);
            if (SoundManager.Instance != null) SoundManager.Instance.SetSurvivalBagMusic(false);
        }
        SurvivalCraftingSystem.EnsureInstance()?.OpenEncyclopediaModal();
    }

    public bool TryHandCraftTable()
    {
        if (ConsumeItem(SurvivalItemType.Wood, 4))
        {
            AddItemSilent(SurvivalItemType.CraftingTable, 1);
            if (SoundManager.Instance != null) SoundManager.Instance.PlayItemPickup();
            SurvivalQuestEvents.Raise(SurvivalQuestEventType.Crafted, 1, (int)SurvivalItemType.CraftingTable);
            return true;
        }
        if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
        Transform p = FindPlayerTransform();
        if (p != null)
        {
            DamagePopup.CreateText(p.position + new Vector3(0f, 1.8f, 0f),
                LocalizationManager.T("Cần 4 Gỗ!", "Need 4 Wood!"),
                new Color(1f, 0.45f, 0.35f));
        }
        return false;
    }

    public void EatMeat()
    {
        if (!ConsumeItem(SurvivalItemType.Meat, 1))
        {
            ShowToast("Cần 1 Thịt Tươi!");
            return;
        }
        HealAndFeed(35, 40f, "Đã ăn Thịt (+35 Máu, +40 No)");
    }

    public void EatFish()
    {
        if (!ConsumeItem(SurvivalItemType.Fish, 1))
        {
            ShowToast("Cần 1 Cá Tươi!");
            return;
        }
        HealAndFeed(30, 35f, "Đã ăn Cá Tươi (+30 Máu, +35 No)");
    }

    public void EatHoney()
    {
        if (!ConsumeItem(SurvivalItemType.Honey, 1))
        {
            ShowToast("Cần 1 Mật Ong!");
            return;
        }
        HealAndFeed(50, 25f, "Đã dùng Mật Ong (+50 Máu, +25 No)");
    }

    public void CraftCampfire()
    {
        if (GetCount(SurvivalItemType.Wood) < 3 || GetCount(SurvivalItemType.Iron) < 2)
        {
            ShowToast("Cần 3 Gỗ + 2 Đá/Sắt để dựng Lửa Trại!");
            return;
        }
        ConsumeItem(SurvivalItemType.Wood, 3);
        ConsumeItem(SurvivalItemType.Iron, 2);

        Transform p = FindPlayerTransform();
        Vector3 spawnPos = p != null ? p.position + new Vector3(0f, -0.8f, 0f) : Vector3.zero;
        SurvivalCampfire.SpawnAt(spawnPos);

        ShowToast("Đã dựng Lửa Trại! Đứng gần để sưởi ấm & hồi máu");
        if (bagModalPanel != null) bagModalPanel.SetActive(false);
    }

    public void CraftHealthPotion()
    {
        if (GetCount(SurvivalItemType.Herb) < 2)
        {
            ShowToast("Cần 2 Thảo Dược để chế Bình Máu!");
            return;
        }
        ConsumeItem(SurvivalItemType.Herb, 2);
        var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
        if (ph != null) ph.Heal(45);
        ShowToast("Đã pha Thảo Dược (+45 Máu)!");
    }

    public void CraftWeaponForge()
    {
        if (GetCount(SurvivalItemType.Iron) < 4 || GetCount(SurvivalItemType.Wood) < 2)
        {
            ShowToast("Cần 4 Đá/Sắt + 2 Gỗ để cường hóa vũ khí!");
            return;
        }
        ConsumeItem(SurvivalItemType.Iron, 4);
        ConsumeItem(SurvivalItemType.Wood, 2);

        WeaponForgeLevel++;
        PlayerLevelSystem.Instance?.ApplySurvivalLevelStatBonuses(healDelta: false);
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        ShowToast($"Cường hóa Vũ Khí Cấp {WeaponForgeLevel} (+{WeaponForgeLevel * 6} ATK)!");
        RefreshUI();
    }

    private void HealAndFeed(int healAmount, float hungerAmount, string msg, bool isCookedDish = false)
    {
        currentHunger = Mathf.Min(maxHunger, currentHunger + hungerAmount);
        var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
        if (ph != null) ph.Heal(healAmount);
        UpdateHungerBar();
        ShowToast(msg);
        if (isCookedDish)
        {
            SurvivalQuestEvents.Raise(SurvivalQuestEventType.AteCooked);
            SurvivalStatusSystem.Instance?.OnAteCookedFood();
        }
    }

    private Transform FindPlayerTransform()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null)
        {
            var pc = FindAnyObjectByType<PlayerController>();
            if (pc != null) p = pc.gameObject;
        }
        return p != null ? p.transform : null;
    }

    // ─── UI PHONG CÁCH PAPER BOOK (SỔ TAY SINH TỒN) ────────────────────────

    private void BuildSurvivalUI()
    {
        GameObject canvasObj = new GameObject("SurvivalPaperUI_Canvas");
        uiCanvas = canvasObj.AddComponent<Canvas>();
        uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        uiCanvas.sortingOrder = 25;

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        canvasObj.AddComponent<GraphicRaycaster>();

        Color paperBg    = new Color(0.93f, 0.87f, 0.74f, 0.96f);
        Color paperDark  = new Color(0.32f, 0.23f, 0.14f, 1f);
        Color paperEdge  = new Color(0.55f, 0.42f, 0.26f, 1f);

        // 1. Ẩn thanh Độ No ngang cũ vì đã nâng cấp thành Huy Hiệu Tròn Bao Tử đồng bộ cùng 3 huy hiệu Nhiệt Độ / Ướt / Lý Trí trong SurvivalStatusSystem!
        GameObject hudStrip = CreatePanel(canvasObj.transform, "SurvivalHUDStrip",
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(138f, -124f), new Vector2(280f, 22f), new Color(0.05f, 0.06f, 0.10f, 0.94f));
        AddOutline(hudStrip, new Color(0.42f, 0.34f, 0.20f, 0.88f), 1.5f);
        hudStrip.SetActive(false);

        // Thanh fill full-bleed bên trong giống hệt thanh Năng Lượng & XP
        GameObject barBg = CreatePanel(hudStrip.transform, "HungerBarBg",
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(0.05f, 0.06f, 0.10f, 0.01f));
        barBg.GetComponent<RectTransform>().offsetMin = new Vector2(2f, 2f);
        barBg.GetComponent<RectTransform>().offsetMax = new Vector2(-2f, -2f);

        GameObject barFillObj = CreatePanel(barBg.transform, "Fill",
            new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(0.84f, 0.50f, 0.14f, 0.96f));
        hungerBarFillRt = barFillObj.GetComponent<RectTransform>();
        hungerBarFillRt.offsetMin = Vector2.zero;
        hungerBarFillRt.offsetMax = Vector2.zero;
        hungerBarFillImg = barFillObj.GetComponent<Image>();

        // Dải bóng sáng mảnh 3px ở cạnh trên giống hệt thanh HP/Energy/XP
        GameObject shineObj = CreatePanel(barFillObj.transform, "TopShine",
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            Vector2.zero, new Vector2(0f, 3f), new Color(1f, 0.92f, 0.72f, 0.24f));
        shineObj.GetComponent<Image>().raycastTarget = false;

        // Icon bao tử pixel-art nhỏ gọn nằm tinh tế bên mép trái trong thanh
        GameObject stomachObj = new GameObject("StomachIcon");
        stomachObj.transform.SetParent(hudStrip.transform, false);
        var stRt = stomachObj.AddComponent<RectTransform>();
        stRt.anchorMin = new Vector2(0f, 0.5f);
        stRt.anchorMax = new Vector2(0f, 0.5f);
        stRt.pivot = new Vector2(0f, 0.5f);
        stRt.anchoredPosition = new Vector2(5f, 0f);
        stRt.sizeDelta = new Vector2(16f, 16f);
        var stImg = stomachObj.AddComponent<Image>();
        stImg.sprite = CreateStomachIconSprite();
        stImg.preserveAspect = true;
        stImg.raycastTarget = false;

        // Chữ phần trăm căn phải gọn gàng bên trong thanh (đồng bộ 100% với "100%" và "52 / 60 XP"!)
        hungerValueText = CreateText(hudStrip.transform, "HungerVal", "100%", 13, new Color(0.96f, 0.90f, 0.76f),
            Vector2.zero, Vector2.zero, TextAlignmentOptions.Right);
        hungerValueText.rectTransform.anchorMin = Vector2.zero;
        hungerValueText.rectTransform.anchorMax = Vector2.one;
        hungerValueText.rectTransform.offsetMin = new Vector2(26f, 0f);
        hungerValueText.rectTransform.offsetMax = new Vector2(-8f, 0f);
        hungerValueText.fontStyle = FontStyles.Bold;
        hungerValueText.raycastTarget = false;

        // 1B. Nút TÚI ĐỒ vòng tròn viền đồng-vàng đồng bộ 100% với cụm nút chiêu & trình Tùy Chỉnh Nút (chỉ icon, bỏ chữ!)
        GameObject bagBtnObj = new GameObject("Btn_SurvivalBag", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        bagBtnObj.transform.SetParent(canvasObj.transform, false);
        bagBtnRt = bagBtnObj.GetComponent<RectTransform>();
        bagBtnRt.anchorMin = new Vector2(1f, 0f);
        bagBtnRt.anchorMax = new Vector2(1f, 0f);
        bagBtnRt.pivot = new Vector2(0.5f, 0.5f);
        bagBtnRt.anchoredPosition = new Vector2(MobileControlsLayoutEditor.DEFAULT_SURVIVAL_BAG_X, MobileControlsLayoutEditor.DEFAULT_SURVIVAL_BAG_Y);
        bagBtnRt.sizeDelta = new Vector2(88f, 88f);
        bagBtnCg = bagBtnObj.GetComponent<CanvasGroup>();

        bagCoreImg = bagBtnObj.GetComponent<Image>();
        Sprite bagCoreSpr = SoulslikeHUDStyler.GetActionButtonCoreSprite();
        if (bagCoreSpr != null) bagCoreImg.sprite = bagCoreSpr;
        bagCoreImg.color = new Color(0.08f, 0.10f, 0.14f, 0.94f);

        var bagBtn = bagBtnObj.AddComponent<Button>();
        bagBtn.targetGraphic = bagCoreImg;
        bagBtn.onClick.AddListener(ToggleBagModal);

        // Vòng viền đồng-vàng bọc ngoài giống hệt nút chiêu
        GameObject bagRingObj = new GameObject("RingFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        bagRingObj.transform.SetParent(bagBtnObj.transform, false);
        var bagRingRt = bagRingObj.GetComponent<RectTransform>();
        bagRingRt.anchorMin = Vector2.zero;
        bagRingRt.anchorMax = Vector2.one;
        bagRingRt.sizeDelta = Vector2.zero;
        bagRingImg = bagRingObj.GetComponent<Image>();
        bagRingImg.sprite = SoulslikeHUDStyler.GetActionButtonRingSprite();
        bagRingImg.color = Color.white;
        bagRingImg.raycastTarget = false;

        // Icon chiếc túi căn giữa tròn trịa
        GameObject bagIconObj = new GameObject("BagIcon");
        bagIconObj.transform.SetParent(bagBtnObj.transform, false);
        var biRt = bagIconObj.AddComponent<RectTransform>();
        biRt.anchorMin = new Vector2(0.18f, 0.18f);
        biRt.anchorMax = new Vector2(0.82f, 0.82f);
        biRt.offsetMin = Vector2.zero;
        biRt.offsetMax = Vector2.zero;
        var biImg = bagIconObj.AddComponent<Image>();
        Sprite bagSp = Resources.Load<Sprite>("Survival/icon_bag");
        if (bagSp == null)
        {
            Texture2D bTex = Resources.Load<Texture2D>("Survival/icon_bag");
            if (bTex != null) { bTex.filterMode = FilterMode.Point; bagSp = Sprite.Create(bTex, new Rect(0, 0, bTex.width, bTex.height), new Vector2(0.5f, 0.5f), 16f); }
        }
        if (bagSp != null) biImg.sprite = bagSp;
        biImg.preserveAspect = true;
        biImg.raycastTarget = false;

        // 1C. Nút SỔ CÔNG THỨC / SỔ TAY tách riêng ngay cạnh nút Túi Đồ (đồng bộ khung đồng-vàng, không để trong Bag)
        GameObject bookBtnObj = new GameObject("Btn_SurvivalBook", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        bookBtnObj.transform.SetParent(canvasObj.transform, false);
        bookBtnRt = bookBtnObj.GetComponent<RectTransform>();
        bookBtnRt.anchorMin = new Vector2(1f, 0f);
        bookBtnRt.anchorMax = new Vector2(1f, 0f);
        bookBtnRt.pivot = new Vector2(0.5f, 0.5f);
        bookBtnRt.sizeDelta = new Vector2(88f, 88f);
        bookBtnCg = bookBtnObj.GetComponent<CanvasGroup>();

        var bookCoreImg = bookBtnObj.GetComponent<Image>();
        if (bagCoreSpr != null) bookCoreImg.sprite = bagCoreSpr;
        bookCoreImg.color = new Color(0.08f, 0.10f, 0.14f, 0.94f);

        var bookBtn = bookBtnObj.AddComponent<Button>();
        bookBtn.targetGraphic = bookCoreImg;
        bookBtn.onClick.AddListener(OnOpenEncyclopediaClicked);

        GameObject bookRingObj = new GameObject("RingFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        bookRingObj.transform.SetParent(bookBtnObj.transform, false);
        var bookRingRt = bookRingObj.GetComponent<RectTransform>();
        bookRingRt.anchorMin = Vector2.zero;
        bookRingRt.anchorMax = Vector2.one;
        bookRingRt.sizeDelta = Vector2.zero;
        var bookRingImg = bookRingObj.GetComponent<Image>();
        bookRingImg.sprite = SoulslikeHUDStyler.GetActionButtonRingSprite();
        bookRingImg.color = Color.white;
        bookRingImg.raycastTarget = false;

        GameObject bookIconObj = new GameObject("BookIcon");
        bookIconObj.transform.SetParent(bookBtnObj.transform, false);
        var bkRt = bookIconObj.AddComponent<RectTransform>();
        bkRt.anchorMin = new Vector2(0.18f, 0.18f);
        bkRt.anchorMax = new Vector2(0.82f, 0.82f);
        bkRt.offsetMin = Vector2.zero;
        bkRt.offsetMax = Vector2.zero;
        var bkImg = bookIconObj.AddComponent<Image>();
        Sprite bookSp = Resources.Load<Sprite>("Survival/icon_book");
        if (bookSp == null)
        {
            Texture2D bkTex = Resources.Load<Texture2D>("Survival/icon_book");
            if (bkTex != null) { bkTex.filterMode = FilterMode.Point; bookSp = Sprite.Create(bkTex, new Rect(0, 0, bkTex.width, bkTex.height), new Vector2(0.5f, 0.5f), 16f); }
        }
        if (bookSp != null) bkImg.sprite = bookSp;
        bkImg.preserveAspect = true;
        bkImg.raycastTarget = false;

        ApplyCustomControlLayout();

        // 2. Modal Túi Đồ Sinh Tồn FULL MÀN HÌNH (nền tối phủ kín HUD chiến đấu + khung sổ giấy lớn 5x3 ô bên trái + bảng chi tiết bên phải!)
        bagModalPanel = CreatePanel(canvasObj.transform, "SurvivalPaperBookModal",
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(0.06f, 0.04f, 0.03f, 0.86f));
        bagModalPanel.GetComponent<RectTransform>().offsetMin = Vector2.zero;
        bagModalPanel.GetComponent<RectTransform>().offsetMax = Vector2.zero;

        GameObject bagInner = CreatePanel(bagModalPanel.transform, "BagFullFrame",
            new Vector2(0.035f, 0.045f), new Vector2(0.965f, 0.955f), new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, paperBg);
        bagInner.GetComponent<RectTransform>().offsetMin = Vector2.zero;
        bagInner.GetComponent<RectTransform>().offsetMax = Vector2.zero;
        AddOutline(bagInner, paperDark, 5f);

        bagModalTitleText = CreateText(bagInner.transform, "Title", LocalizationManager.T("TÚI ĐỒ SINH TỒN", "SURVIVAL BAG"), 36, paperDark,
            new Vector2(0f, -20f), new Vector2(560f, 48f), TextAlignmentOptions.Center);
        bagModalTitleText.rectTransform.anchorMin = new Vector2(0.5f, 1f);
        bagModalTitleText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        bagModalTitleText.rectTransform.pivot = new Vector2(0.5f, 1f);
        bagModalTitleText.fontStyle = FontStyles.Bold;

        GameObject closeBtnObj = CreateButton(bagInner.transform, "Btn_Close", LocalizationManager.T("ĐÓNG", "CLOSE"),
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-26f, -18f), new Vector2(150f, 52f), new Color(0.76f, 0.28f, 0.24f), Color.white, ToggleBagModal);
        bagCloseBtnText = closeBtnObj.GetComponentInChildren<TextMeshProUGUI>();
        if (bagCloseBtnText != null) bagCloseBtnText.fontSize = 18f;

        // Đường kẻ phân cách header
        CreatePanel(bagInner.transform, "HeaderDivider",
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -84f), new Vector2(-52f, 3f), new Color(0.52f, 0.39f, 0.24f, 0.65f));

        // 21 ô tài nguyên, đồ ăn sống/chín, nông sản vườn nhà & công trình chế tạo (Lưới 6 cột x 4 hàng gọn đẹp!)
        SurvivalItemType[] activeItems = new SurvivalItemType[]
        {
            SurvivalItemType.Wood,
            SurvivalItemType.Iron,
            SurvivalItemType.StarCrystal,
            SurvivalItemType.Meat,
            SurvivalItemType.Fish,
            SurvivalItemType.OctopusMeat,
            SurvivalItemType.ShellfishMeat,
            SurvivalItemType.RareSeafood,
            SurvivalItemType.CookedMeal,
            SurvivalItemType.CookedMeat,
            SurvivalItemType.CookedFish,
            SurvivalItemType.CookedOctopus,
            SurvivalItemType.CookedShellfish,
            SurvivalItemType.CraftingTable,
            SurvivalItemType.Campfire,
            SurvivalItemType.Bed,
            SurvivalItemType.Chest,
            SurvivalItemType.Strawberry,
            SurvivalItemType.Scallion,
            SurvivalItemType.Potato,
            SurvivalItemType.Onion
        };

        for (int i = 0; i < activeItems.Length; i++)
        {
            SurvivalItemType t = activeItems[i];
            int col = i % 6;
            int row = i / 6;
            float sx = 24f + col * 195f;
            float sy = -106f - row * 170f;

            GameObject slot = CreatePanel(bagInner.transform, "Slot_" + t,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(sx, sy), new Vector2(184f, 158f), new Color(0.86f, 0.79f, 0.65f, 1f));
            AddOutline(slot, paperEdge, 2.5f);

            var slotBtn = slot.AddComponent<Button>();
            SurvivalItemType capturedType = t;
            slotBtn.onClick.AddListener(() => OpenItemDetailPopup(capturedType));

            GameObject iconObj = new GameObject("Icon");
            iconObj.transform.SetParent(slot.transform, false);
            var iconRt = iconObj.AddComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0.5f, 1f);
            iconRt.anchorMax = new Vector2(0.5f, 1f);
            iconRt.pivot = new Vector2(0.5f, 1f);
            iconRt.anchoredPosition = new Vector2(0f, -8f);
            iconRt.sizeDelta = new Vector2(64f, 64f);
            var iconImg = iconObj.AddComponent<Image>();
            iconImg.sprite = GetItemSprite(t);
            iconImg.preserveAspect = true;

            var nameTxt = CreateText(slot.transform, "Name", GetItemNameVN(t), 17, paperDark,
                new Vector2(8f, -76f), new Vector2(258f, 26f), TextAlignmentOptions.Center);
            nameTxt.fontStyle = FontStyles.Bold;
            nameTxt.textWrappingMode = TextWrappingModes.NoWrap;
            nameTxt.enableAutoSizing = true;
            nameTxt.fontSizeMin = 12f;
            nameTxt.fontSizeMax = 17f;
            bagSlotNameTexts[t] = nameTxt;

            var cntTxt = CreateText(slot.transform, "Count", "x0", 22, new Color(0.55f, 0.25f, 0.08f),
                new Vector2(8f, -104f), new Vector2(258f, 26f), TextAlignmentOptions.Center);
            cntTxt.fontStyle = FontStyles.Bold;
            bagSlotCountTexts[t] = cntTxt;

            var wTxt = CreateText(slot.transform, "Weight", $"{GetItemUnitWeight(t):0.##} kg", 13, new Color(0.38f, 0.28f, 0.18f),
                new Vector2(8f, -132f), new Vector2(258f, 20f), TextAlignmentOptions.Center);
            wTxt.fontStyle = FontStyles.Bold;
            wTxt.textWrappingMode = TextWrappingModes.NoWrap;
            wTxt.enableAutoSizing = true;
            wTxt.fontSizeMin = 10f;
            wTxt.fontSizeMax = 13f;
            bagSlotWeightTexts[t] = wTxt;

            // Thanh Độ Bền (Durability Bar) kiểu Minecraft ngay đáy ô cho Cần Câu Vàng!
            if (IsDurableTool(t))
            {
                GameObject durBg = CreatePanel(slot.transform, "DurBarBg",
                    new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 10f), new Vector2(180f, 10f), new Color(0.14f, 0.10f, 0.08f, 1f));
                GameObject durFill = CreatePanel(durBg.transform, "Fill",
                    new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0.5f),
                    Vector2.zero, Vector2.zero, new Color(0.26f, 0.86f, 0.34f, 1f));
                var dfRt = durFill.GetComponent<RectTransform>();
                dfRt.offsetMin = Vector2.zero; dfRt.offsetMax = Vector2.zero;
                slotDurabilityBgs[t] = durBg;
                slotDurabilityFillRts[t] = dfRt;
                slotDurabilityFillImgs[t] = durFill.GetComponent<Image>();
                durBg.SetActive(false);
            }
        }

        // Thanh Tổng Trọng Lượng Túi Đồ nằm gọn ngay dưới lưới 5x3 bên trái!
        GameObject weightPanel = CreatePanel(bagInner.transform, "BagWeightPanel",
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(30f, -792f), new Vector2(1144f, 66f), new Color(0.88f, 0.81f, 0.67f, 1f));
        AddOutline(weightPanel, paperEdge, 2.5f);

        bagWeightSummaryText = CreateText(weightPanel.transform, "WeightSummary", "", 18, paperDark,
            new Vector2(18f, -6f), new Vector2(1108f, 26f), TextAlignmentOptions.Left);
        bagWeightSummaryText.fontStyle = FontStyles.Bold;

        GameObject wBarBg = CreatePanel(weightPanel.transform, "WeightBarBg",
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 10f), new Vector2(-36f, 18f), new Color(0.18f, 0.14f, 0.10f, 1f));
        GameObject wBarFill = CreatePanel(wBarBg.transform, "Fill",
            new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(0.24f, 0.68f, 0.32f, 1f));
        bagWeightFillRt = wBarFill.GetComponent<RectTransform>();
        bagWeightFillRt.offsetMin = Vector2.zero;
        bagWeightFillRt.offsetMax = Vector2.zero;
        bagWeightFillImg = wBarFill.GetComponent<Image>();

        // Bảng Chi Tiết Vật Phẩm gắn gọn bên phải màn hình (không bao giờ che lưới đồ!)
        itemDetailPopup = CreatePanel(bagInner.transform, "ItemDetailPopup",
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-28f, -112f), new Vector2(530f, 746f), new Color(0.96f, 0.91f, 0.80f, 1f));
        AddOutline(itemDetailPopup, paperDark, 3f);

        GameObject dIconBg = CreatePanel(itemDetailPopup.transform, "DetailIconBg",
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -28f), new Vector2(148f, 148f), new Color(0.86f, 0.79f, 0.65f, 1f));
        AddOutline(dIconBg, paperEdge, 2.5f);

        GameObject dIconObj = new GameObject("DetailIcon");
        dIconObj.transform.SetParent(dIconBg.transform, false);
        var dIconRt = dIconObj.AddComponent<RectTransform>();
        dIconRt.anchorMin = new Vector2(0.12f, 0.12f);
        dIconRt.anchorMax = new Vector2(0.88f, 0.88f);
        dIconRt.offsetMin = Vector2.zero;
        dIconRt.offsetMax = Vector2.zero;
        detailIconImg = dIconObj.AddComponent<Image>();
        detailIconImg.preserveAspect = true;

        detailTitleText = CreateText(itemDetailPopup.transform, "DetailTitle", "", 26, paperDark,
            new Vector2(24f, -192f), new Vector2(482f, 38f), TextAlignmentOptions.Center);
        detailTitleText.fontStyle = FontStyles.Bold;
        detailTitleText.textWrappingMode = TextWrappingModes.NoWrap;
        detailTitleText.enableAutoSizing = true;
        detailTitleText.fontSizeMin = 18f;
        detailTitleText.fontSizeMax = 26f;

        detailWeightText = CreateText(itemDetailPopup.transform, "DetailWeight", "", 16, new Color(0.56f, 0.28f, 0.08f),
            new Vector2(24f, -234f), new Vector2(482f, 28f), TextAlignmentOptions.Center);
        detailWeightText.fontStyle = FontStyles.Bold;
        detailWeightText.textWrappingMode = TextWrappingModes.NoWrap;
        detailWeightText.enableAutoSizing = true;
        detailWeightText.fontSizeMin = 12f;
        detailWeightText.fontSizeMax = 16f;

        detailDescText = CreateText(itemDetailPopup.transform, "DetailDesc", "", 20, new Color(0.36f, 0.26f, 0.16f),
            new Vector2(28f, -274f), new Vector2(474f, 240f), TextAlignmentOptions.TopLeft);
        detailDescText.textWrappingMode = TextWrappingModes.Normal;

        // Nút DÙNG / ĐẶT XUỐNG to rõ cho mobile
        detailUseBtnObj = CreateButton(itemDetailPopup.transform, "Btn_DetailUse", LocalizationManager.T("DÙNG", "USE"),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 96f), new Vector2(420f, 58f), new Color(0.24f, 0.58f, 0.30f), Color.white, OnDetailUseClicked);
        detailUseBtnText = detailUseBtnObj.GetComponentInChildren<TextMeshProUGUI>();
        if (detailUseBtnText != null) detailUseBtnText.fontSize = 20f;

        // Nút GỠ BỎ (-1)
        GameObject dropBtnObj = CreateButton(itemDetailPopup.transform, "Btn_DetailDrop", LocalizationManager.T("GỠ BỎ (-1)", "DROP (-1)"),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 24f), new Vector2(420f, 56f), new Color(0.68f, 0.34f, 0.24f), Color.white, OnDetailDropOneClicked);
        detailDropBtnText = dropBtnObj.GetComponentInChildren<TextMeshProUGUI>();
        if (detailDropBtnText != null) detailDropBtnText.fontSize = 19f;

        itemDetailPopup.SetActive(false);
        bagModalPanel.SetActive(false);

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(canvasObj);
    }

    /// <summary>
    /// Vẽ icon cái bao tử pixel-art 16x16 sắc nét cho thanh Độ No.
    /// </summary>
    private static Sprite CreateStomachIconSprite()
    {
        int w = 16, h = 16;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color32 clear = new Color32(0, 0, 0, 0);
        Color32 edge  = new Color32(68, 28, 22, 255);
        Color32 fill  = new Color32(238, 128, 108, 255);
        Color32 light = new Color32(252, 178, 158, 255);
        Color32 shade = new Color32(198, 86, 72, 255);

        string[] map = new string[]
        {
            ".....OO.........",
            "....OFO.........",
            "....OFO.........",
            "....OFO...OOO...",
            "....OFO..OLLFO..",
            "...OFFO.OLFFFO..",
            "..OFLFFOOFFFFO..",
            "..OFLFFFFFFFFO..",
            "..OFFFFFFFFSO...",
            "..OFFFFFFFSO....",
            "...OFFFFFSO.....",
            "...OSSSSSO..OO..",
            "....OOOOO..OFO..",
            "...........OFO..",
            "............OO..",
            "................"
        };

        Color32[] px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            string row = map[h - 1 - y];
            for (int x = 0; x < w; x++)
            {
                char ch = row[x];
                px[y * w + x] = ch == 'O' ? edge : (ch == 'F' ? fill : (ch == 'L' ? light : (ch == 'S' ? shade : clear)));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 16f);
    }

    private void CreateCraftRow(Transform parent, float x, float y, string title, string sub, UnityEngine.Events.UnityAction onClick, Color btnColor)
    {
        GameObject row = CreatePanel(parent, "Craft_" + title,
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(x, y), new Vector2(400f, 58f), new Color(0.87f, 0.80f, 0.67f, 1f));
        AddOutline(row, new Color(0.55f, 0.42f, 0.26f, 1f), 1.5f);

        var t1 = CreateText(row.transform, "Title", title, 17, new Color(0.24f, 0.16f, 0.08f),
            new Vector2(12f, -6f), new Vector2(280f, 24f), TextAlignmentOptions.Left);
        t1.fontStyle = FontStyles.Bold;

        CreateText(row.transform, "Sub", sub, 14, new Color(0.42f, 0.32f, 0.20f),
            new Vector2(12f, -32f), new Vector2(280f, 22f), TextAlignmentOptions.Left);

        CreateButton(row.transform, "ActionBtn", "DÙNG",
            new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-8f, 0f), new Vector2(88f, 40f), btnColor, Color.white, onClick);
    }

    private void UpdateHungerBar()
    {
        float ratio = Mathf.Clamp01(currentHunger / maxHunger);
        int pct = Mathf.RoundToInt(currentHunger);
        // CHỈ cập nhật RectTransform & Text khi phần trăm thực sự thay đổi -> 0 rebuild Canvas mỗi frame!
        if (pct == lastDisplayedHungerPct) return;
        lastDisplayedHungerPct = pct;

        if (hungerBarFillRt != null)
        {
            hungerBarFillRt.anchorMax = new Vector2(ratio, 1f);
            hungerBarFillRt.offsetMin = Vector2.zero;
            hungerBarFillRt.offsetMax = Vector2.zero;
        }
        if (hungerBarFillImg != null)
        {
            hungerBarFillImg.color = ratio < 0.20f
                ? new Color(0.90f, 0.22f, 0.20f, 1f)  // Đỏ cảnh báo đói (<20%)
                : new Color(0.90f, 0.58f, 0.20f, 1f); // Cam ấm bình thường
        }
        if (hungerValueText != null) hungerValueText.text = $"{pct}%";
    }

    private void RefreshUI()
    {
        UpdateHungerBar();
        foreach (var kv in bagSlotCountTexts)
        {
            if (kv.Value != null) kv.Value.text = $"x{GetCount(kv.Key)}";
        }
        foreach (var kv in bagSlotWeightTexts)
        {
            if (kv.Value == null) continue;
            int c = GetCount(kv.Key);
            float uw = GetItemUnitWeight(kv.Key);
            kv.Value.text = c > 0 ? $"{uw * c:0.#} kg" : $"{uw:0.##} kg";
        }

        // Cập nhật Thanh Tổng Trọng Lượng Túi Đồ & trạng thái chớp đỏ cho nút Túi Đồ tròn!
        float curW = GetTotalBagWeight();
        float maxW = GetMaxCarryWeight();
        float wRatio = Mathf.Clamp01(curW / Mathf.Max(1f, maxW));
        bagIsOverloaded = curW >= maxW;
        bagIsHeavy = !bagIsOverloaded && wRatio >= 0.80f;

        if (bagWeightSummaryText != null)
        {
            string statusTag = bagIsOverloaded
                ? LocalizationManager.T("  (QUÁ TẢI -45% TỐC ĐỘ!)", "  (OVERLOADED -45% SPD!)")
                : (bagIsHeavy ? LocalizationManager.T("  (NẶNG -18% TỐC ĐỘ)", "  (HEAVY -18% SPD)") : "");
            bagWeightSummaryText.text = LocalizationManager.T(
                $"TRỌNG LƯỢNG TÚI:  {curW:0.#} / {maxW:0.#} KG{statusTag}",
                $"BAG WEIGHT:  {curW:0.#} / {maxW:0.#} KG{statusTag}");
            bagWeightSummaryText.color = bagIsOverloaded
                ? new Color(0.76f, 0.16f, 0.14f)
                : (bagIsHeavy ? new Color(0.76f, 0.44f, 0.06f) : new Color(0.28f, 0.20f, 0.12f));
        }
        if (bagWeightFillRt != null)
        {
            bagWeightFillRt.anchorMax = new Vector2(wRatio, 1f);
            bagWeightFillRt.offsetMin = Vector2.zero;
            bagWeightFillRt.offsetMax = Vector2.zero;
        }
        if (bagWeightFillImg != null)
        {
            bagWeightFillImg.color = bagIsOverloaded
                ? new Color(0.84f, 0.22f, 0.18f, 1f)
                : (bagIsHeavy ? new Color(0.92f, 0.62f, 0.14f, 1f) : new Color(0.24f, 0.68f, 0.32f, 1f));
        }
        // Cập nhật Thanh Độ Bền (Durability Bar) cho Cần Câu Vàng
        foreach (var kv in slotDurabilityBgs)
        {
            SurvivalItemType t = kv.Key;
            bool show = GetCount(t) > 0;
            if (kv.Value != null && kv.Value.activeSelf != show) kv.Value.SetActive(show);
            if (!show) continue;

            float ratio = Mathf.Clamp01(GetToolDurability(t) / (float)Mathf.Max(1, GetMaxDurability(t)));
            if (slotDurabilityFillRts.TryGetValue(t, out var rt) && rt != null)
            {
                rt.anchorMax = new Vector2(ratio, 1f);
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
            if (slotDurabilityFillImgs.TryGetValue(t, out var img) && img != null)
            {
                img.color = ratio > 0.5f
                    ? new Color(0.24f, 0.82f, 0.32f, 1f)
                    : (ratio > 0.22f ? new Color(0.94f, 0.72f, 0.16f, 1f) : new Color(0.90f, 0.24f, 0.20f, 1f));
            }
        }
        if (forgeLevelLabel != null)
        {
            forgeLevelLabel.text = $"Cấp Rèn Vũ Khí: +{WeaponForgeLevel} (+{WeaponForgeLevel * 15}% DMG)";
        }
    }

    // ─── UI HELPERS ────────────────────────────────────────────────────────

    private static GameObject CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size, Color bgColor)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.AddComponent<Image>();
        img.color = bgColor;
        return go;
    }

    private static TextMeshProUGUI CreateText(Transform parent, string name, string content, float fontSize, Color color, Vector2 pos, Vector2 size, TextAlignmentOptions align)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = content;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = align;
        return tmp;
    }

    private static GameObject CreateButton(Transform parent, string name, string label, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size, Color bgColor, Color txtColor, UnityEngine.Events.UnityAction onClick)
    {
        GameObject go = CreatePanel(parent, name, anchorMin, anchorMax, pivot, pos, size, bgColor);
        var btn = go.AddComponent<Button>();
        btn.onClick.AddListener(onClick);
        var txt = CreateText(go.transform, "Label", label, 16, txtColor, Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
        txt.rectTransform.anchorMin = Vector2.zero;
        txt.rectTransform.anchorMax = Vector2.one;
        txt.rectTransform.anchoredPosition = Vector2.zero;
        txt.rectTransform.sizeDelta = Vector2.zero;
        txt.fontStyle = FontStyles.Bold;
        return go;
    }

    private static void AddOutline(GameObject go, Color col, float width)
    {
        var ol = go.AddComponent<Outline>();
        ol.effectColor = col;
        ol.effectDistance = new Vector2(width, -width);
    }
}

/// <summary>
/// Vật phẩm sinh tồn rơi ra đất (bật parabol nhẹ, tự hút về Player khi lại gần).
/// </summary>
public class SurvivalLootDrop : MonoBehaviour
{
    private SurvivalItemType itemType;
    private int amount = 1;
    private Vector3 startPos;
    private Vector3 targetPos;
    private float popTime = 0f;
    private float groundWaitTimer = 0.85f; // Nằm rõ trên mặt đất 0.85s để người chơi nhìn thấy rõ icon Gỗ/Đá/Thịt trước khi hút!
    private const float POP_DURATION = 0.42f;
    private Transform cachedPlayer;

    public static void Spawn(SurvivalItemType type, Vector3 origin, int count = 1, float pickupDelay = 0.85f)
    {
        for (int i = 0; i < count; i++)
        {
            GameObject go = new GameObject("SurvivalDrop_" + type);
            go.transform.position = origin;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = SurvivalInventorySystem.GetItemSprite(type);
            Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            Material mat = sh != null ? new Material(sh) : null;
            if (mat != null) sr.material = mat;
            sr.sortingOrder = 16250; // Luôn nổi rõ trên cỏ, đá và tán cây

            // Chuẩn hóa kích thước mọi vật phẩm rơi về đúng 0.62m (thu nhỏ gọn gàng đồng đều như Bàn Chế Tạo, không bị to khổng lồ với sprite 64x64 PPU=32!)
            float targetWorldSize = 0.62f;
            float itemScale = 0.95f;
            if (sr.sprite != null)
            {
                float maxDim = Mathf.Max(sr.sprite.bounds.size.x, sr.sprite.bounds.size.y);
                if (maxDim > 0.01f) itemScale = targetWorldSize / maxDim;
            }
            go.transform.localScale = new Vector3(itemScale, itemScale, 1f);

            // Quầng sáng vàng nhẹ dưới chân vật phẩm — luôn giữ bán kính ~1.25m ngoài world dù vật phẩm có bị scale nhỏ!
            GameObject glow = new GameObject("DropGlow");
            glow.transform.SetParent(go.transform, false);
            var gSr = glow.AddComponent<SpriteRenderer>();
            gSr.sprite = ProceduralSpriteUtility.GetSoftCircleSprite();
            if (mat != null) gSr.material = mat;
            gSr.color = new Color(1f, 0.92f, 0.55f, 0.42f);
            gSr.sortingOrder = 16249;
            float invScale = itemScale > 0.01f ? (1.25f / itemScale) : 1.25f;
            glow.transform.localScale = new Vector3(invScale, invScale, 1f);

            var drop = go.AddComponent<SurvivalLootDrop>();
            drop.itemType = type;
            drop.amount = 1;
            drop.groundWaitTimer = Mathf.Max(0.1f, pickupDelay);
            drop.startPos = origin;
            float minDist = pickupDelay >= 5f ? 1.5f : 0.85f;
            float maxDist = pickupDelay >= 5f ? 2.2f : 1.65f;
            Vector2 scatter = Random.insideUnitCircle.normalized * Random.Range(minDist, maxDist);
            drop.targetPos = origin + new Vector3(scatter.x, scatter.y, 0f);
        }
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (popTime < POP_DURATION)
        {
            popTime += dt;
            float t = Mathf.Clamp01(popTime / POP_DURATION);
            Vector3 p = Vector3.Lerp(startPos, targetPos, t);
            p.y += Mathf.Sin(t * Mathf.PI) * 0.72f;
            transform.position = p;
            return;
        }

        // Nhấp nhô nhẹ trên mặt đất đủ lâu (0.85s) để nhìn rõ icon vật phẩm rơi ra
        if (groundWaitTimer > 0f)
        {
            groundWaitTimer -= dt;
            transform.position = targetPos + new Vector3(0f, Mathf.Sin(Time.time * 6f) * 0.08f, 0f);
            return;
        }

        if (cachedPlayer == null)
        {
            GameObject pObj = GameObject.FindGameObjectWithTag("Player");
            if (pObj != null) cachedPlayer = pObj.transform;
            else return;
        }

        float dist = Vector2.Distance(transform.position, cachedPlayer.position);
        if (dist < 2.8f)
        {
            transform.position = Vector3.MoveTowards(transform.position, cachedPlayer.position, 8.5f * dt);
            if (dist < 0.48f)
            {
                SurvivalInventorySystem.EnsureInstance().AddItem(itemType, amount);
                Destroy(gameObject);
            }
        }
    }
}

/// <summary>
/// Lửa Trại Sinh Tồn: chiếu sáng xua bóng đêm & hồi máu cho Player khi đứng gần.
/// </summary>
public class SurvivalCampfire : MonoBehaviour
{
    public static readonly List<SurvivalCampfire> ActiveCampfires = new List<SurvivalCampfire>();
    private static Sprite[] cachedLitFrames;
    private static Sprite[] cachedOutFrames;

    public bool IsLit { get; private set; } = false;
    public bool HasFuel { get; private set; } = false;

    private class CookingSlot
    {
        public SurvivalItemType rawItem;
        public float timeRemaining;
        public GameObject visualObj;
    }

    private readonly List<CookingSlot> cookingSlots = new List<CookingSlot>(4);
    private static readonly Vector3[] GrillOffsets = new Vector3[]
    {
        new Vector3(-0.28f, 0.34f, 0f),
        new Vector3( 0.28f, 0.34f, 0f),
        new Vector3(-0.22f, 0.14f, 0f),
        new Vector3( 0.22f, 0.14f, 0f),
    };

    private SpriteRenderer mainSr;
    private SpriteRenderer glowSr;
    private float healTimer = 0f;
    private float burnTickTimer = 0f;
    private float playerBurnRemain = 0f;
    private float animPhase = 0f;
    private float spriteAnimTimer = 0f;
    private int spriteAnimFrame = 0;
    private float rainWetTimer = 0f;
    private int hitsTaken = 0;
    private float shakeTimer = 0f;
    private Vector3 basePos;
    private Transform cachedPlayer;
    private SpriteRenderer cachedPlayerSr;

    public int ActiveCookingCount => cookingSlots.Count;

    private static Sprite[] LoadCampfireStrip(string resPath, string fallbackSingle)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex != null && tex.height > 0)
        {
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            int fw = tex.height; // 64x64 mỗi khung
            int count = Mathf.Max(1, tex.width / fw);
            Sprite[] arr = new Sprite[count];
            for (int i = 0; i < count; i++)
            {
                arr[i] = Sprite.Create(tex, new Rect(i * fw, 0, fw, tex.height), new Vector2(0.5f, 0.22f), 44f);
            }
            return arr;
        }
        Texture2D fb = Resources.Load<Texture2D>(fallbackSingle);
        if (fb != null)
        {
            fb.filterMode = FilterMode.Point;
            fb.wrapMode = TextureWrapMode.Clamp;
            return new Sprite[] { Sprite.Create(fb, new Rect(0, 0, fb.width, fb.height), new Vector2(0.5f, 0.22f), 44f) };
        }
        return null;
    }

    public static Sprite GetLitSprite()
    {
        if (cachedLitFrames == null) cachedLitFrames = LoadCampfireStrip("Survival/Crafting/campfire_lit_anim", "Survival/Crafting/world_campfire_lit");
        return (cachedLitFrames != null && cachedLitFrames.Length > 0) ? cachedLitFrames[0] : null;
    }

    public static Sprite GetOutSprite()
    {
        if (cachedOutFrames == null) cachedOutFrames = LoadCampfireStrip("Survival/Crafting/campfire_out_anim", "Survival/Crafting/world_campfire_out");
        return (cachedOutFrames != null && cachedOutFrames.Length > 0) ? cachedOutFrames[0] : null;
    }

    public static SurvivalCampfire SpawnAt(Vector3 pos)
    {
        GameObject go = new GameObject("SurvivalCampfire");
        go.transform.position = new Vector3(pos.x, pos.y, 0f);

        // Không đặt collider cứng chặn bước để Player có thể vô tình dẫm lên lửa trại -> kích hoạt hiệu ứng BỊ BỎNG (giống Minecraft!)
        var cf = go.AddComponent<SurvivalCampfire>();
        cf.basePos = go.transform.position;
        cf.BuildVisuals();
        return cf;
    }

    void OnEnable()
    {
        if (!ActiveCampfires.Contains(this)) ActiveCampfires.Add(this);
    }

    void OnDisable()
    {
        ActiveCampfires.Remove(this);
    }

    void OnDestroy()
    {
        if (cachedPlayerSr != null) cachedPlayerSr.color = Color.white;
        for (int i = 0; i < cookingSlots.Count; i++)
        {
            if (cookingSlots[i].visualObj != null) Destroy(cookingSlots[i].visualObj);
        }
        cookingSlots.Clear();
    }

    private void BuildVisuals()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        Material mat = sh != null ? new Material(sh) : null;
        Sprite circle = ProceduralSpriteUtility.GetSoftCircleSprite();

        mainSr = gameObject.AddComponent<SpriteRenderer>();
        // Vừa đặt ra sẽ ở trạng thái TẮT (out), cần cho củi vô rồi chém 1 nhát đánh lửa mới cháy!
        mainSr.sprite = GetOutSprite();
        if (mat != null) mainSr.material = mat;
        mainSr.sortingOrder = AutoDepthSort.GetSortingOrderForY(transform.position.y);

        GameObject glowObj = new GameObject("WarmGlow");
        glowObj.transform.SetParent(transform, false);
        glowObj.transform.localPosition = new Vector3(0f, 0.35f, 0f);
        glowSr = glowObj.AddComponent<SpriteRenderer>();
        glowSr.sprite = circle;
        if (mat != null) glowSr.material = mat;
        glowSr.color = new Color(1f, 0.58f, 0.16f, 0.34f);
        glowSr.sortingOrder = 15800;
        glowObj.transform.localScale = new Vector3(9.5f, 9.5f, 1f);
        glowSr.enabled = false;
    }

    /// <summary>
    /// Đặt tối đa 4 miếng thịt/hải sản sống lên Lửa Trại nướng trong 3.5 giây -> chín sẽ TỰ QUĂNG ra xung quanh lửa trại!
    /// </summary>
    public bool TryStartCooking(SurvivalItemType rawType)
    {
        if (!IsLit) return false;
        if (cookingSlots.Count >= 4)
        {
            DamagePopup.CreateText(transform.position + new Vector3(0f, 1.2f, 0f),
                LocalizationManager.T("Lửa trại đang nướng đầy (4/4)!", "Campfire grill is full (4/4)!"),
                new Color(1f, 0.72f, 0.32f));
            return false;
        }

        var inv = SurvivalInventorySystem.Instance;
        if (inv == null || !inv.ConsumeItem(rawType, 1)) return false;

        int slotIdx = cookingSlots.Count;
        GameObject vis = new GameObject("GrillingFood_" + slotIdx);
        vis.transform.SetParent(transform, false);
        vis.transform.localPosition = GrillOffsets[slotIdx % GrillOffsets.Length];
        vis.transform.localScale = Vector3.one * 0.42f;
        var sr = vis.AddComponent<SpriteRenderer>();
        sr.sprite = SurvivalInventorySystem.GetItemSprite(rawType);
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) sr.material = new Material(sh);
        sr.sortingOrder = (mainSr != null ? mainSr.sortingOrder : 5000) + 2;

        cookingSlots.Add(new CookingSlot
        {
            rawItem = rawType,
            timeRemaining = 3.5f,
            visualObj = vis
        });

        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        return true;
    }

    /// <summary>
    /// Bước 1 nhóm lửa: Bỏ 1 Gỗ làm củi vào bếp lửa đang tắt. Sau đó chém 1 nhát bằng Attack để tạo ma sát đánh lửa!
    /// </summary>
    public bool TryAddFirewood()
    {
        if (IsLit || HasFuel) return false;
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null || !inv.ConsumeItem(SurvivalItemType.Wood, 1))
        {
            DamagePopup.CreateText(transform.position + new Vector3(0f, 1.2f, 0f),
                LocalizationManager.T("Cần 1 Gỗ làm củi!", "Need 1 Wood for firewood!"),
                new Color(1f, 0.55f, 0.35f));
            return false;
        }

        HasFuel = true;
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        DamagePopup.CreateText(transform.position + new Vector3(0f, 1.25f, 0f),
            LocalizationManager.T("Đã cho củi! Chém 1 nhát để đánh lửa!", "Wood added! Strike once to spark fire!"),
            new Color(1f, 0.86f, 0.35f));
        return true;
    }

    public void OnHitByPlayer()
    {
        shakeTimer = 0.18f;

        // Bước 2 nhóm lửa: Bếp đã có củi -> Chém 1 nhát tạo lực ma sát làm bếp lửa BÙNG CHÁY!
        if (!IsLit && HasFuel)
        {
            if (SurvivalDayNightCycle.Instance != null && SurvivalDayNightCycle.Instance.IsRaining)
            {
                if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();
                DamagePopup.CreateText(transform.position + new Vector3(0f, 1.2f, 0f),
                    LocalizationManager.T("Đang mưa không đánh lửa được!", "Too wet in the rain to spark!"),
                    new Color(0.65f, 0.85f, 1f));
                return;
            }

            IsLit = true;
            HasFuel = false;
            rainWetTimer = 0f;
            hitsTaken = 0;
            spriteAnimFrame = 0;
            if (mainSr != null) mainSr.sprite = GetLitSprite();
            if (glowSr != null) glowSr.enabled = true;
            if (SoundManager.Instance != null) SoundManager.Instance.PlayItemPickup();
            DamagePopup.CreateText(transform.position + new Vector3(0f, 1.25f, 0f),
                LocalizationManager.T("ĐÃ NHÓM LỬA!", "FIRE IGNITED!"),
                new Color(1f, 0.72f, 0.20f));
            SurvivalQuestEvents.Raise(SurvivalQuestEventType.CampfireIgnited);
            if (SurvivalDayNightCycle.IsNightTime)
                SurvivalQuestEvents.Raise(SurvivalQuestEventType.NightCampfireIgnited);
            return;
        }

        // Phá vỡ bếp lửa (3 nhát -> thu hồi 100% Lửa Trại + đồ đang nướng dở!)
        hitsTaken++;
        if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();

        if (hitsTaken >= 3)
        {
            DestroyCampfireDropItems();
        }
    }

    public void DestroyByLightning()
    {
        DestroyCampfireDropItems();
    }

    private void DestroyCampfireDropItems()
    {
        for (int i = 0; i < cookingSlots.Count; i++)
        {
            SurvivalLootDrop.Spawn(cookingSlots[i].rawItem, basePos + new Vector3(0f, 0.3f, 0f), 1);
            if (cookingSlots[i].visualObj != null) Destroy(cookingSlots[i].visualObj);
        }
        cookingSlots.Clear();

        SurvivalLootDrop.Spawn(SurvivalItemType.Campfire, basePos + new Vector3(0f, 0.3f, 0f), 1);
        Destroy(gameObject);
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (shakeTimer > 0f)
        {
            shakeTimer -= dt;
            float s = Mathf.Sin(shakeTimer * 48f) * 0.08f * (shakeTimer / 0.18f);
            transform.position = basePos + new Vector3(s, 0f, 0f);
            if (shakeTimer <= 0f) transform.position = basePos;
        }

        // Nước mưa rơi trúng sẽ làm tắt Lửa Trại sau ~5.5 giây!
        if (IsLit && SurvivalDayNightCycle.Instance != null && SurvivalDayNightCycle.Instance.IsRaining)
        {
            rainWetTimer += dt;
            if (rainWetTimer >= 5.5f)
            {
                IsLit = false;
                if (mainSr != null) mainSr.sprite = GetOutSprite();
                if (glowSr != null) glowSr.enabled = false;
                DamagePopup.CreateText(transform.position + new Vector3(0f, 1.15f, 0f),
                    LocalizationManager.T("Mưa làm tắt lửa trại!", "Rain extinguished the campfire!"),
                    new Color(0.65f, 0.85f, 1f));
            }
        }
        else if (IsLit)
        {
            rainWetTimer = Mathf.Max(0f, rainWetTimer - dt);
        }

        // Giảm cooldown làm mới debuff Thiêu Đốt khi đứng trong lửa
        if (burnTickTimer > 0f) burnTickTimer -= dt;

        // Chạy animation 8 frame mượt mà (lửa cháy 9 FPS / khói tắt 5.5 FPS)
        Sprite[] activeFrames = IsLit ? cachedLitFrames : cachedOutFrames;
        if (activeFrames == null)
        {
            if (IsLit) GetLitSprite(); else GetOutSprite();
            activeFrames = IsLit ? cachedLitFrames : cachedOutFrames;
        }
        if (mainSr != null && activeFrames != null && activeFrames.Length > 1)
        {
            float fps = IsLit ? 9.0f : 5.5f;
            spriteAnimTimer += dt * fps;
            if (spriteAnimTimer >= 1f)
            {
                spriteAnimTimer -= 1f;
                spriteAnimFrame = (spriteAnimFrame + 1) % activeFrames.Length;
                mainSr.sprite = activeFrames[spriteAnimFrame];
            }
        }

        if (!IsLit) return;

        // 1. Nướng đồ ăn trên lửa -> Chín xong QUĂNG Xiên Nướng ra xung quanh Lửa Trại!
        for (int i = cookingSlots.Count - 1; i >= 0; i--)
        {
            var slot = cookingSlots[i];
            slot.timeRemaining -= dt;
            if (slot.visualObj != null)
            {
                float sizzle = Mathf.Sin(Time.time * 16f + i) * 0.025f;
                Vector3 baseOff = GrillOffsets[i % GrillOffsets.Length];
                slot.visualObj.transform.localPosition = baseOff + new Vector3(0f, sizzle, 0f);
            }

            if (slot.timeRemaining <= 0f)
            {
                if (slot.visualObj != null) Destroy(slot.visualObj);
                cookingSlots.RemoveAt(i);

                // Quăng ĐÚNG loại thịt/hải sản đã chín văng ra xung quanh Lửa Trại để người chơi chạy tới nhặt!
                SurvivalItemType cookedOut = SurvivalInventorySystem.GetCookedVariant(slot.rawItem);
                float ang = Random.Range(0f, Mathf.PI * 2f);
                Vector3 popOrigin = transform.position + new Vector3(Mathf.Cos(ang) * 0.85f, Mathf.Sin(ang) * 0.65f + 0.25f, 0f);
                SurvivalLootDrop.Spawn(cookedOut, popOrigin, 1, 0.35f);
                SurvivalQuestEvents.Raise(SurvivalQuestEventType.Cooked);
                if (SoundManager.Instance != null) SoundManager.Instance.PlayItemPickup();
            }
        }

        animPhase += dt * 6.5f;
        float flicker = 0.94f + Mathf.Sin(animPhase) * 0.06f;
        if (glowSr != null) glowSr.transform.localScale = new Vector3(9.4f * flicker, 9.4f * flicker, 1f);

        if (cachedPlayer == null)
        {
            GameObject pObj = GameObject.FindGameObjectWithTag("Player");
            if (pObj != null)
            {
                cachedPlayer = pObj.transform;
                cachedPlayerSr = pObj.GetComponent<SpriteRenderer>() ?? pObj.GetComponentInChildren<SpriteRenderer>();
            }
            else return;
        }

        // Đo từ đế giày thực tế của Player tới tâm đống lửa
        Vector2 shoePos = (Vector2)cachedPlayer.position + new Vector2(0f, 0.55f);
        float dist = Vector2.Distance((Vector2)transform.position + new Vector2(0f, 0.22f), shoePos);

        // 2. Dẫm thẳng lên đống lửa đang cháy -> Áp dụng nguyên hiệu ứng THIÊU ĐỐT (PlayerBurnDebuff) từ Story Mode (3 ngọn lửa pixel + tàn lửa + trừ máu theo nhịp)!
        if (dist <= 0.68f && !PlayerHealth.IsPlayerDead)
        {
            if (burnTickTimer <= 0f)
            {
                burnTickTimer = 0.25f;
                PlayerBurnDebuff.Apply(cachedPlayer.gameObject, 3.0f, 0.045f, singleFootFlame: true);
            }
        }
        // 3. Đứng gần ở khoảng cách an toàn (1.1m .. 4.5m) -> Sưởi ấm & hồi Máu!
        else if (dist <= 4.5f)
        {
            healTimer += dt;
            if (healTimer >= 1.0f)
            {
                healTimer = 0f;
                var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
                if (ph != null && !ph.IsDead) ph.Heal(4);
            }
        }
    }
}
