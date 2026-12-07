using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Tilemaps;
using TMPro;

[Serializable]
public class FarmPlotSaveData
{
    public float x;
    public float y;
    public int cropKind;    // 0=Strawberry, 1=Scallion, 2=Potato, 3=Onion
    public int stage;       // 0=Untilled, 1=Tilled, 2=Seeded, 3=Sprout, 4=Growing, 5=Flowering, 6=Ripe
    public bool isWatered;
    public float growth;
    public int harvestedOnDay = -1;
}

[Serializable]
public class FarmerSaveData
{
    public bool hasGarden;
    public int boundHouseOriginX;
    public int boundHouseOriginY;
    public int totalHarvested;
    public float treeGrowth;
    public int lastWorkDay = 1;
    public int harvestedPlotsToday = 0;
    public bool isWorkingEnabled = false;
    public bool fenceBuilt = false;
    public int fenceBuiltCount = 0;
    public List<FarmPlotSaveData> plots = new List<FarmPlotSaveData>();
}

/// <summary>
/// VAELSTRIDER: RUINBOUND - NPC Nông Dân Tự Động (Autonomous Farmer NPC — Peasant_A)
/// Vườn rào gỗ 4 luống trồng đủ 4 loại nông sản (Dâu Tây, Hành Lá, Khoai Tây, Hành Tây) kèm biển gỗ & cây lớn dần:
///   1. Đào đất (farmer_dig)
///   2. Gieo hạt (farmer_collect)
///   3. Tưới nước (farmer_water)
///   4. Chờ cây lớn qua 6 giai đoạn từ crops_sheet.png
///   5. Thu hoạch nông sản (farmer_collect)
///   6. Bưng thùng nông sản qua cổng hàng rào gỗ về bỏ thẳng vào Rương trong nhà Player (farmer_carry_walk)
///   7. Quay lại vườn và lặp vô hạn không cần người chơi ra lệnh!
/// - Chỉ hoạt động trên Map4_CrimsonLair (Survival Mode).
/// - 100% Resources.Load, 60 FPS Android Mobile-First.
/// </summary>
public class SurvivalFarmerNPC : MonoBehaviour
{
    public static SurvivalFarmerNPC Instance { get; private set; }

    private enum FarmerState
    {
        WaitingForHouse,
        Idle,
        WalkToFencePiece,
        BuildingFence,
        WalkToPlot,
        Digging,
        Planting,
        Watering,
        Harvesting,
        CarryToHouse,
        WalkToHouseForNight,
        EnterHouseDoor,
        WalkIndoorToChest,
        DepositAtChest,
        WalkIndoorToBed,
        SleepingIndoors,
        WalkIndoorToExit,
        ExitHouseDoor,
        WalkBackToGarden,
        RestingForDay
    }

    private enum CropKind
    {
        Strawberry = 0, // Dâu Tây
        Scallion   = 1, // Hành Lá
        Potato     = 2, // Khoai Tây
        Onion      = 3  // Hành Tây
    }

    private enum PlotStage
    {
        Untilled  = 0,
        Tilled    = 1,
        Seeded    = 2, // Growth visual 0
        Sprout    = 3, // Growth visual 1
        Growing   = 4, // Growth visual 2-3
        Flowering = 5, // Growth visual 4
        Ripe      = 6  // Growth visual 5 (Chín!)
    }

    private class FarmPlot
    {
        public GameObject root;
        public SpriteRenderer soilSr;
        public SpriteRenderer cropSr;
        public SpriteRenderer signSr;
        public Vector3 worldPos;
        public CropKind cropKind;
        public PlotStage stage = PlotStage.Untilled;
        public bool isWatered = false;
        public float growth = 0f; // 0..1 across Seeded -> Ripe
        public int harvestedOnDay = -1;
    }

    // Animation sheets (64x64 frames, sliced at PPU=22 to match Player height 1:1)
    private Sprite[] animIdle;
    private Sprite[] animWalk;
    private Sprite[] animDig;
    private Sprite[] animCollect;
    private Sprite[] animWater;
    private Sprite[] animCarryWalk;
    private Sprite[] animCarryIdle;

    // Farming sprites from user's uploaded sheets
    private Sprite spSoilUntilled;
    private Sprite spSoilTilled;
    private Sprite spSoilWatered;
    private readonly Sprite[,] cropStages = new Sprite[4, 6]; // [cropKind, stage 0..5]
    private readonly Sprite[] cropSigns = new Sprite[4];
    private readonly Sprite[] treeStages = new Sprite[5];
    private Sprite spCarryCrate;
    private Sprite spShadow;
    private Sprite spWhitePixel;

    // Fence tiles sliced from fence_sheet.png (48x80 = 3x5 of 16x16)
    private Sprite spFenceTL, spFenceTR, spFenceBL, spFenceBR;
    private Sprite spFenceVertL, spFenceVertR, spFenceHoriz, spFenceGateL, spFenceGateR;

    // Visual & Physics components (y hệt Player: Rigidbody2D + CircleCollider2D không xuyên tường/nhà/cây/đá!)
    private GameObject npcRoot;
    private Rigidbody2D npcRb;
    private CircleCollider2D npcCol;
    private SpriteRenderer npcSr;
    private SpriteRenderer shadowSr;
    private SpriteRenderer carryCrateSr;
    private SpriteRenderer carryCropBadgeSr;
    private TextMeshPro worldStatusText;

    // A* Pathfinding waypoints né hoàn toàn nhà, tường, hàng rào, cây, đá & hồ nước
    private readonly List<Vector3> currentPath = new List<Vector3>(32);
    private int currentWaypointIdx = 0;
    private float stuckTimer = 0f;
    private Vector3 lastProgressPos;
    private bool playerCollisionIgnored = false;

    // Garden decor (fences + growing tree)
    private GameObject gardenDecorRoot;
    private SpriteRenderer gardenTreeSr;
    private float treeGrowth = 0.35f; // Starts as a cute sapling, grows into a lush shade tree!

    // State
    private FarmerState state = FarmerState.WaitingForHouse;
    private FarmerState pendingWorkState = FarmerState.Digging;
    private float stateTimer = 0f;
    private float animTimer = 0f;
    private float vfxTickTimer = 0f;
    private float houseScanTimer = 0f;
    private float popupTimer = 0f;
    private bool facingLeft = false;

    private BuiltHouseSave boundHouse;
    private Vector3 gardenCenter;
    private readonly List<FarmPlot> plots = new List<FarmPlot>(4);
    private int activePlotIndex = -1;
    private int carriedQty = 0;
    private CropKind carriedCropKind = CropKind.Strawberry;
    private Vector3 moveTarget;
    private int totalHarvested = 0;
    private int lastWorkDay = 1;
    private int harvestedPlotsToday = 0;
    private bool isWorkingEnabled = false;
    private bool fenceBuilt = false;
    private int fenceBuiltCount = 0;
    private GameObject fenceOnlyRoot;
    private readonly List<GameObject> fencePieces = new List<GameObject>(40);
    private GameObject unifiedFieldBedObj;
    private FarmerSaveData pendingSaveData;

    private static Sprite cachedFarmerAvatar;
    private static Sprite cachedFarmerPortrait;
    private static Sprite cachedFarmerPortraitHappy;
    private static Sprite cachedFarmerPortraitThinking;
    private static Sprite cachedFarmerPortraitRelax;

    private static Sprite LoadPortraitResource(string resPath)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return null;
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
    }

    public static Sprite GetFarmerPortraitSprite()
    {
        if (cachedFarmerPortrait == null) cachedFarmerPortrait = LoadPortraitResource("Survival/NPC/Farmer/farmer_portrait");
        return cachedFarmerPortrait ?? GetFarmerAvatarSprite();
    }

    public static Sprite GetFarmerPortraitHappy()
    {
        if (cachedFarmerPortraitHappy == null) cachedFarmerPortraitHappy = LoadPortraitResource("Survival/NPC/Farmer/farmer_portrait_happy");
        return cachedFarmerPortraitHappy ?? GetFarmerPortraitSprite();
    }

    public static Sprite GetFarmerPortraitThinking()
    {
        if (cachedFarmerPortraitThinking == null) cachedFarmerPortraitThinking = LoadPortraitResource("Survival/NPC/Farmer/farmer_portrait_thinking");
        return cachedFarmerPortraitThinking ?? GetFarmerPortraitSprite();
    }

    public static Sprite GetFarmerPortraitRelax()
    {
        if (cachedFarmerPortraitRelax == null) cachedFarmerPortraitRelax = LoadPortraitResource("Survival/NPC/Farmer/farmer_portrait_relax");
        return cachedFarmerPortraitRelax ?? GetFarmerPortraitSprite();
    }

    public Vector3 NpcWorldPos => npcRoot != null ? npcRoot.transform.position : Vector3.zero;
    public bool IsNpcActiveInWorld => npcRoot != null && npcRoot.activeInHierarchy && !isNpcInsideHouse && !SurvivalIndoorDoorPortal.IsPlayerIndoors;
    public float NpcFacingSign => facingLeft ? -1f : 1f;
    public bool IsWorkingEnabled => isWorkingEnabled;

    public static Sprite GetFarmerAvatarSprite()
    {
        if (cachedFarmerAvatar != null) return cachedFarmerAvatar;
        Texture2D tex = Resources.Load<Texture2D>("Survival/NPC/Farmer/farmer_avatar");
        if (tex != null)
        {
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            cachedFarmerAvatar = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 24f);
        }
        return cachedFarmerAvatar;
    }

    // Door & Indoor real-walk state (cất vào rương thật trong nhà & vào nhà ngủ ban đêm cùng Player!)
    private SurvivalInteractiveHouseDoor activeHouseDoor;
    private SurvivalStorageChest activeIndoorChest;
    private SurvivalBed activeIndoorBed;
    private bool isNpcInsideHouse = false;
    private bool enteringForSleep = false;
    private Vector3 doorOutsidePos;
    private Vector2 lastNpcSnowStepPos;
    private bool hasLastNpcSnowStepPos = false;
    private float sleepZzzTimer = 0f;

    // Cached map tilemaps for strict open-ground placement check
    private Tilemap cachedMatDatMap;
    private readonly List<Tilemap> cachedObstacleMaps = new List<Tilemap>(10);
    private bool tilemapsCached = false;

    private Camera cachedMainCam;

    private const int GRID_COLS = 6;   // Mảnh ruộng lớn 6x6 = 36 luống (gấp ~9-10 lần trước!)
    private const int GRID_ROWS = 6;
    private const float PLOT_STEP = 0.96f;
    private const float FENCE_PITCH = 0.94f;
    private const float NPC_PPU = 28f; // Khớp đúng tỷ lệ chiều cao 1:1 với Player!
    private const float WALK_SPEED = 2.65f;
    private const float CARRY_SPEED = 2.15f;
    private const float WATERED_GROW_SECONDS = 38f;
    private const float DRY_GROW_SECONDS = 86f;
    private const int PRODUCE_PER_HARVEST = 3;

    public int TotalHarvested => totalHarvested;
    public bool HasGarden => plots.Count > 0;

    public static SurvivalFarmerNPC EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalFarmerNPC>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalFarmerNPC_Manager");
        Instance = go.AddComponent<SurvivalFarmerNPC>();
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
        LoadAllAssets();
        BuildNpcVisual();
        SurvivalDayNightCycle.OnNewDay += HandleNewDayGrowthBoost;
    }

    private void OnDestroy()
    {
        SurvivalDayNightCycle.OnNewDay -= HandleNewDayGrowthBoost;
        if (Instance == this) Instance = null;
    }

    private void LoadAllAssets()
    {
        animIdle      = SliceHorizontalSheet("Survival/NPC/Farmer/farmer_idle", 64, 64, NPC_PPU);
        animWalk      = SliceHorizontalSheet("Survival/NPC/Farmer/farmer_walk", 64, 64, NPC_PPU);
        animDig       = SliceHorizontalSheet("Survival/NPC/Farmer/farmer_dig", 64, 64, NPC_PPU);
        animCollect   = SliceHorizontalSheet("Survival/NPC/Farmer/farmer_collect", 64, 64, NPC_PPU);
        animWater     = SliceHorizontalSheet("Survival/NPC/Farmer/farmer_water", 64, 64, NPC_PPU);
        animCarryWalk = SliceHorizontalSheet("Survival/NPC/Farmer/farmer_carry_walk", 64, 64, NPC_PPU);
        animCarryIdle = SliceHorizontalSheet("Survival/NPC/Farmer/farmer_carry_idle", 64, 64, NPC_PPU);

        spSoilUntilled = LoadSingleSprite("Survival/Farming/soil_untilled", 26f);
        spSoilTilled   = LoadSingleSprite("Survival/Farming/soil_tilled", 26f);
        spSoilWatered  = LoadSingleSprite("Survival/Farming/soil_watered", 26f);
        spCarryCrate   = LoadSingleSprite("Survival/Farming/carry_tomato_crate", 34f);

        LoadCropsSheet();
        LoadFenceSheet();
        LoadTreeGrowthSheet();

        spShadow = CreateShadowSprite();
        spWhitePixel = CreatePixelSprite();
    }

    private void LoadCropsSheet()
    {
        Texture2D tex = Resources.Load<Texture2D>("Survival/Farming/crops_sheet");
        if (tex == null) return;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        // 224x128: 4 rows of 32px (top-to-bottom: 0=Strawberry, 1=Scallion, 2=Potato, 3=Onion)
        int[][] stageCols = new int[][]
        {
            new int[] { 0, 1, 2, 3, 4, 5 }, // Strawberry
            new int[] { 0, 1, 2, 3, 4, 5 }, // Scallion
            new int[] { 0, 1, 2, 3, 5, 6 }, // Potato (skip intermediate col 4 to fit 6 stages)
            new int[] { 0, 1, 2, 3, 4, 5 }  // Onion
        };

        for (int row = 0; row < 4; row++)
        {
            int unityY = tex.height - (row + 1) * 32;
            if (unityY < 0) continue;

            for (int s = 0; s < 6; s++)
            {
                int col = stageCols[row][s];
                cropStages[row, s] = Sprite.Create(
                    tex,
                    new Rect(col * 16, unityY, 16, 32),
                    new Vector2(0.5f, 0.12f),
                    16f);
            }

            // Wooden crop sign is at col 13 (x = 208)
            if (tex.width >= 224)
            {
                cropSigns[row] = Sprite.Create(
                    tex,
                    new Rect(13 * 16, unityY, 16, 32),
                    new Vector2(0.5f, 0.12f),
                    20f);
            }
        }
    }

    private void LoadFenceSheet()
    {
        Texture2D tex = Resources.Load<Texture2D>("Survival/Farming/fence_sheet");
        if (tex == null || tex.width < 48 || tex.height < 80) return;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        const float ppu = 16f;
        Vector2 pivot = new Vector2(0.5f, 0.25f);
        spFenceTL    = Sprite.Create(tex, new Rect(0,  64, 16, 16), pivot, ppu);
        spFenceTR    = Sprite.Create(tex, new Rect(32, 64, 16, 16), pivot, ppu);
        spFenceVertL = Sprite.Create(tex, new Rect(0,  48, 16, 16), pivot, ppu);
        spFenceVertR = Sprite.Create(tex, new Rect(32, 48, 16, 16), pivot, ppu);
        spFenceBL    = Sprite.Create(tex, new Rect(0,  32, 16, 16), pivot, ppu);
        spFenceHoriz = Sprite.Create(tex, new Rect(16, 32, 16, 16), pivot, ppu);
        spFenceBR    = Sprite.Create(tex, new Rect(32, 32, 16, 16), pivot, ppu);
        // 2 cột cửa rào riêng ở hàng đáy fence_sheet.png (đúng hình người dùng chọn!)
        spFenceGateL = Sprite.Create(tex, new Rect(16,  0, 16, 16), pivot, ppu);
        spFenceGateR = Sprite.Create(tex, new Rect(32,  0, 16, 16), pivot, ppu);
    }

    private void LoadTreeGrowthSheet()
    {
        Texture2D tex = Resources.Load<Texture2D>("Survival/Farming/tree_growth_sheet");
        if (tex == null || tex.width < 160 || tex.height < 48) return;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        for (int i = 0; i < 5; i++)
        {
            treeStages[i] = Sprite.Create(tex, new Rect(i * 32, 0, 32, 48), new Vector2(0.5f, 0.10f), 18f);
        }
    }

    private static Sprite[] SliceHorizontalSheet(string resPath, int frameW, int frameH, float ppu)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return Array.Empty<Sprite>();
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        int count = Mathf.Max(1, tex.width / frameW);
        Sprite[] list = new Sprite[count];
        Vector2 pivot = new Vector2(0.5f, 0.22f);
        for (int i = 0; i < count; i++)
        {
            list[i] = Sprite.Create(tex, new Rect(i * frameW, 0, frameW, Mathf.Min(frameH, tex.height)), pivot, ppu);
        }
        return list;
    }

    private static Sprite LoadSingleSprite(string resPath, float ppu)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return null;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), ppu);
    }

    private static Sprite CreateShadowSprite()
    {
        const int w = 24, h = 12;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float nx = (x - (w - 1) * 0.5f) / (w * 0.48f);
                float ny = (y - (h - 1) * 0.5f) / (h * 0.48f);
                float d = nx * nx + ny * ny;
                float a = d <= 1f ? Mathf.Lerp(0.38f, 0.08f, d) : 0f;
                tex.SetPixel(x, y, new Color(0f, 0f, 0f, a));
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 28f);
    }

    private static Sprite CreatePixelSprite()
    {
        Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        Color[] cols = new Color[16];
        for (int i = 0; i < cols.Length; i++) cols[i] = Color.white;
        tex.SetPixels(cols);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 32f);
    }

    private static SurvivalItemType CropToItemType(CropKind kind)
    {
        switch (kind)
        {
            case CropKind.Strawberry: return SurvivalItemType.Strawberry;
            case CropKind.Scallion:   return SurvivalItemType.Scallion;
            case CropKind.Potato:     return SurvivalItemType.Potato;
            case CropKind.Onion:      return SurvivalItemType.Onion;
            default:                  return SurvivalItemType.Strawberry;
        }
    }

    private void BuildNpcVisual()
    {
        npcRoot = new GameObject("FarmerNPC_PeasantA");
        npcRoot.transform.SetParent(transform, false);
        npcRoot.SetActive(false);

        // Vật lý 2D y hệt Player: va chạm cứng với tường, nhà, cây, đá, hàng rào (TUYỆT ĐỐI không đi xuyên!)
        npcRb = npcRoot.AddComponent<Rigidbody2D>();
        npcRb.bodyType = RigidbodyType2D.Dynamic;
        npcRb.gravityScale = 0f;
        npcRb.constraints = RigidbodyConstraints2D.FreezeRotation;
        npcRb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        npcRb.interpolation = RigidbodyInterpolation2D.Interpolate;
        npcRb.linearDamping = 6f;

        npcCol = npcRoot.AddComponent<CircleCollider2D>();
        npcCol.radius = 0.24f;
        npcCol.offset = new Vector2(0f, 0.14f);

        npcSr = npcRoot.AddComponent<SpriteRenderer>();
        if (animIdle.Length > 0) npcSr.sprite = animIdle[0];

        // Ground shadow
        GameObject shObj = new GameObject("Shadow");
        shObj.transform.SetParent(npcRoot.transform, false);
        shObj.transform.localPosition = new Vector3(0f, 0.03f, 0f);
        shObj.transform.localScale = Vector3.one * 0.82f;
        shadowSr = shObj.AddComponent<SpriteRenderer>();
        shadowSr.sprite = spShadow;
        shadowSr.sortingOrder = -438;

        // Overhead harvest crate
        GameObject crateObj = new GameObject("CarryHarvestCrate");
        crateObj.transform.SetParent(npcRoot.transform, false);
        crateObj.transform.localPosition = new Vector3(0f, 1.08f, 0f);
        crateObj.transform.localScale = Vector3.one * 0.82f;
        carryCrateSr = crateObj.AddComponent<SpriteRenderer>();
        carryCrateSr.sprite = spCarryCrate;
        carryCrateSr.enabled = false;

        // Specific harvested crop badge floating cleanly on top of the crate
        GameObject badgeObj = new GameObject("CarryCropBadge");
        badgeObj.transform.SetParent(crateObj.transform, false);
        badgeObj.transform.localPosition = new Vector3(0f, 0.24f, 0f);
        badgeObj.transform.localScale = Vector3.one * 0.85f;
        carryCropBadgeSr = badgeObj.AddComponent<SpriteRenderer>();
        carryCropBadgeSr.enabled = false;

        // Subtle overhead status popup
        GameObject txtObj = new GameObject("WorldStatusPopup");
        txtObj.transform.SetParent(npcRoot.transform, false);
        txtObj.transform.localPosition = new Vector3(0f, 1.98f, 0f);
        worldStatusText = txtObj.AddComponent<TextMeshPro>();
        worldStatusText.fontSize = 2.6f;
        worldStatusText.alignment = TextAlignmentOptions.Center;
        worldStatusText.color = new Color(1f, 0.94f, 0.65f, 1f);
        worldStatusText.text = "";
        worldStatusText.sortingOrder = 17500;
        GameFontManager.EnsureInitialized();
        if (GameFontManager.BodyFont != null) worldStatusText.font = GameFontManager.BodyFont;
    }

    private void Update()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        if (Time.timeScale <= 0.001f) return;

        float dt = Time.deltaTime;

        houseScanTimer -= dt;
        if (houseScanTimer <= 0f)
        {
            houseScanTimer = 1.25f;
            EnsureBoundToPlayerHouse();
        }

        if (boundHouse == null || plots.Count == 0 || npcRoot == null || !npcRoot.activeSelf)
            return;

        // Cho phép Player và NPC lướt qua nhau nhẹ nhàng (không đẩy nhau kẹt cửa), nhưng CẢ HAI đều bị chặn bởi tường/nhà/cây/đá!
        if (!playerCollisionIgnored && npcCol != null)
        {
            var pc = FindAnyObjectByType<PlayerController>();
            if (pc != null)
            {
                var pCols = pc.GetComponentsInChildren<Collider2D>(true);
                for (int i = 0; i < pCols.Length; i++)
                {
                    if (pCols[i] != null) Physics2D.IgnoreCollision(npcCol, pCols[i], true);
                }
                playerCollisionIgnored = true;
            }
        }

        // Dừng làm & đứng yên lắng nghe khi đang mở khung đối thoại (trò chuyện xong mới làm tiếp!)
        if (SurvivalNpcDialogueUI.Instance != null && SurvivalNpcDialogueUI.Instance.IsOpen)
        {
            StopNpcVelocity();
            UpdateAnimationAndSorting(dt, !SurvivalIndoorDoorPortal.IsPlayerIndoors, forceChatIdle: true);
            return;
        }

        UpdateAllCropGrowth(dt);

        // Hiển thị NPC đúng theo không gian: ngoài trời khi cả 2 ở ngoài, TRONG NHÀ khi cả 2 cùng ở trong nhà!
        bool visibleToPlayer = (isNpcInsideHouse == SurvivalIndoorDoorPortal.IsPlayerIndoors);
        if (npcSr != null && npcSr.enabled != visibleToPlayer)
        {
            npcSr.enabled = visibleToPlayer;
            if (shadowSr != null) shadowSr.enabled = visibleToPlayer;
            if (!visibleToPlayer)
            {
                if (carryCrateSr != null) carryCrateSr.enabled = false;
                if (carryCropBadgeSr != null) carryCropBadgeSr.enabled = false;
            }
        }

        UpdateFarmerStateMachine(dt);
        UpdateNpcSnowFootprints();
        UpdateAnimationAndSorting(dt, visibleToPlayer);

        if (visibleToPlayer) HandleTapInspect();
    }

    private void EnsureBoundToPlayerHouse()
    {
        var hb = SurvivalHouseBuilder.Instance;
        if (hb == null || hb.BuiltHouses == null || hb.BuiltHouses.Count == 0)
        {
            if (boundHouse != null)
            {
                boundHouse = null;
                state = FarmerState.WaitingForHouse;
                if (npcRoot != null) npcRoot.SetActive(false);
            }
            return;
        }

        bool stillValid = false;
        if (boundHouse != null)
        {
            for (int i = 0; i < hb.BuiltHouses.Count; i++)
            {
                var h = hb.BuiltHouses[i];
                if (h == boundHouse && h.completed) { stillValid = true; break; }
            }
        }
        if (stillValid && plots.Count > 0) return;

        BuiltHouseSave chosen = null;
        if (pendingSaveData != null && pendingSaveData.hasGarden)
        {
            for (int i = 0; i < hb.BuiltHouses.Count; i++)
            {
                var h = hb.BuiltHouses[i];
                if (h.completed && h.originX == pendingSaveData.boundHouseOriginX && h.originY == pendingSaveData.boundHouseOriginY)
                {
                    chosen = h;
                    break;
                }
            }
        }
        if (chosen == null)
        {
            for (int i = 0; i < hb.BuiltHouses.Count; i++)
            {
                var h = hb.BuiltHouses[i];
                if (h.completed && hb.FindChestForHouse(h) != null)
                {
                    chosen = h;
                    break;
                }
            }
        }
        if (chosen == null)
        {
            for (int i = 0; i < hb.BuiltHouses.Count; i++)
            {
                if (hb.BuiltHouses[i].completed)
                {
                    chosen = hb.BuiltHouses[i];
                    break;
                }
            }
        }

        if (chosen == null) return;

        boundHouse = chosen;
        SetupGardenForHouse(boundHouse);
    }

    private void SetupGardenForHouse(BuiltHouseSave house)
    {
        ClearPlots();

        var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)house.blueprintId);

        bool hasMatching36Save = pendingSaveData != null && pendingSaveData.hasGarden &&
                                 pendingSaveData.plots != null && pendingSaveData.plots.Count == GRID_COLS * GRID_ROWS;

        if (hasMatching36Save)
        {
            totalHarvested = pendingSaveData.totalHarvested;
            treeGrowth = Mathf.Clamp01(pendingSaveData.treeGrowth > 0.01f ? pendingSaveData.treeGrowth : 0.35f);
            lastWorkDay = Mathf.Max(1, pendingSaveData.lastWorkDay);
            harvestedPlotsToday = Mathf.Max(0, pendingSaveData.harvestedPlotsToday);
            isWorkingEnabled = pendingSaveData.isWorkingEnabled;
            fenceBuilt = pendingSaveData.fenceBuilt;
            fenceBuiltCount = Mathf.Max(0, pendingSaveData.fenceBuiltCount);

            Vector3 sum = Vector3.zero;
            for (int i = 0; i < pendingSaveData.plots.Count; i++)
                sum += new Vector3(pendingSaveData.plots[i].x, pendingSaveData.plots[i].y, 0f);
            Vector3 savedCenter = sum / pendingSaveData.plots.Count;

            bool savedLocationValid = IsGardenAreaCompletelyClear(savedCenter, house, def)
                && CanReachHouseFromGarden(savedCenter, house);
            Vector3 finalCenter = savedLocationValid ? savedCenter : FindBestGardenOriginNearHouse(house, def);

            for (int r = 0; r < GRID_ROWS; r++)
            {
                for (int c = 0; c < GRID_COLS; c++)
                {
                    int idx = r * GRID_COLS + c;
                    var ps = pendingSaveData.plots[idx];
                    Vector3 pos = GetPlotWorldPos(finalCenter, c, r);
                    CropKind ck = GetCropKindForGridCell(c, r);
                    bool showSign = (c == 0 || c == 3) && (r == 0 || r == 3);
                    CreateFarmPlot(pos, ck, (PlotStage)Mathf.Clamp(ps.stage, 0, 6), ps.isWatered, Mathf.Clamp01(ps.growth), ps.harvestedOnDay, showSign);
                }
            }
            gardenCenter = finalCenter;
            pendingSaveData = null;
        }
        else
        {
            Vector3 basePos = FindBestGardenOriginNearHouse(house, def);
            for (int r = 0; r < GRID_ROWS; r++)
            {
                for (int c = 0; c < GRID_COLS; c++)
                {
                    Vector3 pos = GetPlotWorldPos(basePos, c, r);
                    CropKind ck = GetCropKindForGridCell(c, r);
                    // 1 biển gỗ đại diện gọn đẹp ở góc mỗi ô 3x3 (4 biển cho 4 loại cây!)
                    bool showSign = (c == 0 || c == 3) && (r == 0 || r == 3);
                    CreateFarmPlot(pos, ck, PlotStage.Untilled, false, 0f, -1, showSign);
                }
            }
            gardenCenter = basePos;
            treeGrowth = 0.35f;
            lastWorkDay = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1;
            harvestedPlotsToday = 0;
            fenceBuilt = false;
            fenceBuiltCount = 0;
            pendingSaveData = null;
        }

        BuildGardenFenceAndTree(gardenCenter);

        npcRoot.transform.position = GetGardenGateOutsidePos(gardenCenter);
        npcRoot.SetActive(true);
        state = FarmerState.Idle;
        stateTimer = 0.6f;
        carriedQty = 0;
        if (carryCrateSr != null) carryCrateSr.enabled = false;
        if (carryCropBadgeSr != null) carryCropBadgeSr.enabled = false;
    }

    private static Vector3 GetPlotWorldPos(Vector3 center, int col, int row)
    {
        float x = center.x + (col - (GRID_COLS - 1) * 0.5f) * PLOT_STEP;
        float y = center.y + ((GRID_ROWS - 1) * 0.5f - row) * PLOT_STEP;
        return new Vector3(x, y, 0f);
    }

    private static CropKind GetCropKindForGridCell(int col, int row)
    {
        bool rightHalf = col >= GRID_COLS / 2;
        bool bottomHalf = row >= GRID_ROWS / 2;
        if (!bottomHalf && !rightHalf) return CropKind.Strawberry; // 3x3 trên-trái: Dâu Tây
        if (!bottomHalf && rightHalf)  return CropKind.Scallion;   // 3x3 trên-phải: Hành Lá
        if (bottomHalf && !rightHalf)  return CropKind.Potato;     // 3x3 dưới-trái: Khoai Tây
        return CropKind.Onion;                                     // 3x3 dưới-phải: Hành Tây
    }

    private static Vector3 GetGardenGateOutsidePos(Vector3 center)
    {
        return new Vector3(center.x, center.y - 4.45f, 0f);
    }

    private void BuildGardenFenceAndTree(Vector3 center)
    {
        if (gardenDecorRoot != null) Destroy(gardenDecorRoot);
        fencePieces.Clear();

        gardenDecorRoot = new GameObject("FarmGardenDecor");
        gardenDecorRoot.transform.SetParent(transform, false);

        // Không tạo mảng nâu phủ sẵn cả ruộng — chỉ khi NPC đào tới ô nào thì ô đó mới hóa đất nâu liền khít!
        unifiedFieldBedObj = null;

        // 2. Hàng rào gỗ 9x9 khối (31 khối riêng lẻ) để NPC đi tới XÂY TỪNG KHỐI MỘT quanh ruộng lớn!
        fenceOnlyRoot = new GameObject("SeamlessGardenFence");
        fenceOnlyRoot.transform.SetParent(gardenDecorRoot.transform, false);

        const float p = FENCE_PITCH; // 0.94m khít 0px
        float yB = center.y - 4f * p;
        float yT = center.y + 4f * p;
        float xL = center.x - 4f * p;
        float xR = center.x + 4f * p;

        // Xếp thứ tự liên tục ngược chiều kim đồng hồ bắt đầu từ cổng trước để NPC đi xây từng cọc siêu tự nhiên!
        // A. Cột cửa phải -> cạnh dưới phải -> góc dưới phải
        AddFenceBuildPiece(new Vector3(center.x + 1f * p, yB, 0f), spFenceGateR, true);
        AddFenceBuildPiece(new Vector3(center.x + 2f * p, yB, 0f), spFenceHoriz, true);
        AddFenceBuildPiece(new Vector3(center.x + 3f * p, yB, 0f), spFenceHoriz, true);
        AddFenceBuildPiece(new Vector3(xR, yB, 0f), spFenceBR, true);

        // B. Cạnh phải đi lên trên (7 khối)
        for (int iy = -3; iy <= 3; iy++)
            AddFenceBuildPiece(new Vector3(xR, center.y + iy * p, 0f), spFenceVertR, true);

        // C. Góc trên phải -> cạnh trên đi sang trái -> góc trên trái (9 khối)
        AddFenceBuildPiece(new Vector3(xR, yT, 0f), spFenceTR, true);
        for (int ix = 3; ix >= -3; ix--)
            AddFenceBuildPiece(new Vector3(center.x + ix * p, yT, 0f), spFenceHoriz, true);
        AddFenceBuildPiece(new Vector3(xL, yT, 0f), spFenceTL, true);

        // D. Cạnh trái đi xuống dưới (7 khối)
        for (int iy = 3; iy >= -3; iy--)
            AddFenceBuildPiece(new Vector3(xL, center.y + iy * p, 0f), spFenceVertL, true);

        // E. Góc dưới trái -> cạnh dưới trái -> cột cửa trái (4 khối)
        AddFenceBuildPiece(new Vector3(xL, yB, 0f), spFenceBL, true);
        AddFenceBuildPiece(new Vector3(center.x - 3f * p, yB, 0f), spFenceHoriz, true);
        AddFenceBuildPiece(new Vector3(center.x - 2f * p, yB, 0f), spFenceHoriz, true);
        AddFenceBuildPiece(new Vector3(center.x - 1f * p, yB, 0f), spFenceGateL, true);

        if (fenceBuilt) fenceBuiltCount = fencePieces.Count;
        for (int i = 0; i < fencePieces.Count; i++)
        {
            fencePieces[i].SetActive(i < fenceBuiltCount);
        }

        // 3. Cây xanh góc vườn tự lớn dần theo ngày
        GameObject treeObj = new GameObject("GardenShadeTree");
        treeObj.transform.SetParent(gardenDecorRoot.transform, false);
        Vector3 treePos = new Vector3(xR + 1.05f, yT + 0.15f, 0f);
        treeObj.transform.position = treePos;
        gardenTreeSr = treeObj.AddComponent<SpriteRenderer>();
        gardenTreeSr.sortingOrder = AutoDepthSort.GetSortingOrderForY(treePos.y);
        RefreshGardenTreeVisual();
    }

    private void AddFenceBuildPiece(Vector3 pos, Sprite sp, bool addCollider)
    {
        if (sp == null || fenceOnlyRoot == null) return;
        GameObject fObj = new GameObject($"FencePiece_{fencePieces.Count}");
        fObj.transform.SetParent(fenceOnlyRoot.transform, false);
        fObj.transform.position = pos;
        var sr = fObj.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(pos.y);

        if (addCollider)
        {
            var col = fObj.AddComponent<BoxCollider2D>();
            col.size = new Vector2(0.84f, 0.34f);
            col.offset = new Vector2(0f, 0.08f);
        }
        fencePieces.Add(fObj);
    }

    private void RefreshGardenTreeVisual()
    {
        if (gardenTreeSr == null) return;
        // Map treeGrowth (0..1) -> treeStages[0..3] (seed -> sapling -> young tree -> full lush tree!)
        int idx = Mathf.Clamp(Mathf.FloorToInt(treeGrowth * 3.99f), 0, 3);
        if (treeStages[idx] != null)
            gardenTreeSr.sprite = treeStages[idx];
    }

    private void EnsureTilemapsCached()
    {
        if (tilemapsCached) return;
        tilemapsCached = true;
        cachedObstacleMaps.Clear();
        var maps = FindObjectsByType<Tilemap>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < maps.Length; i++)
        {
            var tm = maps[i];
            if (tm == null) continue;
            string n = tm.gameObject.name;
            if (n.Equals("MatDat", StringComparison.OrdinalIgnoreCase))
            {
                cachedMatDatMap = tm;
            }
            else if (n.Equals("MatHo", StringComparison.OrdinalIgnoreCase) ||
                     n.Equals("Tuong", StringComparison.OrdinalIgnoreCase) ||
                     n.Equals("Da", StringComparison.OrdinalIgnoreCase) ||
                     n.Equals("Cay", StringComparison.OrdinalIgnoreCase) ||
                     n.Equals("Cay_Goc", StringComparison.OrdinalIgnoreCase) ||
                     n.StartsWith("DatCao", StringComparison.OrdinalIgnoreCase) ||
                     n.StartsWith("BacThem", StringComparison.OrdinalIgnoreCase))
            {
                cachedObstacleMaps.Add(tm);
            }
        }
    }

    private Vector3 FindBestGardenOriginNearHouse(BuiltHouseSave house, HouseBlueprintDef def)
    {
        EnsureTilemapsCached();
        float cx = house.originX + def.width * 0.5f;
        float cy = house.originY + def.height * 0.5f;

        // Quét vòng tròn mở rộng thật xa (8.5m -> 38m) để tìm bãi cỏ RỘNG & TRỐNG HOÀN TOÀN cho mảnh ruộng 6x6 (~9.5m x 9m)!
        float[] radii = { 8.8f, 11.0f, 13.5f, 16.5f, 19.5f, 23.0f, 27.0f, 32.0f, 37.5f };
        float[] anglesDeg = { 0f, 180f, 25f, 155f, 55f, 125f, 90f, -25f, -155f, -50f, -130f, 10f, 170f, 40f, 140f, 75f, 105f, -75f, -105f };

        for (int r = 0; r < radii.Length; r++)
        {
            float rad = radii[r];
            for (int a = 0; a < anglesDeg.Length; a++)
            {
                float radAngle = anglesDeg[a] * Mathf.Deg2Rad;
                Vector3 candidate = new Vector3(
                    Mathf.Round(cx + Mathf.Cos(radAngle) * rad),
                    Mathf.Round(cy + Mathf.Sin(radAngle) * rad),
                    0f);
                if (IsGardenAreaCompletelyClear(candidate, house, def) && CanReachHouseFromGarden(candidate, house))
                    return candidate;
            }
        }
        return new Vector3(house.originX + def.width + 9.5f, house.originY + 3f, 0f);
    }

    private bool CanReachHouseFromGarden(Vector3 gardenPos, BuiltHouseSave house)
    {
        if (SurvivalHouseBuilder.Instance == null || house == null) return true;
        Vector3 gate = GetGardenGateOutsidePos(gardenPos);
        Vector3 door = SurvivalHouseBuilder.Instance.GetHouseFrontDoorWorldPos(house);
        var testPath = new List<Vector3>(64);
        return TryBuildAStarPath(gate, door, testPath, out bool reachedGoal) && reachedGoal;
    }

    /// <summary>
    /// Kiểm tra toàn bộ bãi ruộng lớn 9.6m x 9.0m (gồm hàng rào 9x9 + 36 luống + cây xanh) phải là đất cỏ TRỐNG HOÀN TOÀN:
    /// - Không nằm chắn trước cửa / mặt tiền nhà.
    /// - Không đè lên nhà, công trình, cây, đá, tường, cầu thang, vách đá cao, hay hồ nước.
    /// </summary>
    private bool IsGardenAreaCompletelyClear(Vector3 center, BuiltHouseSave primaryHouse, HouseBlueprintDef primaryDef)
    {
        EnsureTilemapsCached();

        // 1. Cấm tuyệt đối nằm chắn trước mặt tiền / cửa ra vào nhà chính!
        float frontMinX = primaryHouse.originX - 4.8f;
        float frontMaxX = primaryHouse.originX + primaryDef.width + 4.8f;
        float frontMinY = primaryHouse.originY - 7.5f;
        float frontMaxY = primaryHouse.originY + 2.5f;
        if (center.x >= frontMinX && center.x <= frontMaxX && center.y >= frontMinY && center.y <= frontMaxY)
            return false;

        // 2. Cấm đè lên hoặc áp sát bất kỳ ngôi nhà nào đã xây
        var hb = SurvivalHouseBuilder.Instance;
        if (hb != null && hb.BuiltHouses != null)
        {
            for (int i = 0; i < hb.BuiltHouses.Count; i++)
            {
                var h = hb.BuiltHouses[i];
                var d = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)h.blueprintId);
                if (center.x >= h.originX - 5.4f && center.x <= h.originX + d.width + 5.4f &&
                    center.y >= h.originY - 5.4f && center.y <= h.originY + d.height + 5.4f)
                    return false;
            }
        }

        // 3. Kiểm tra 25 điểm (5x5) phủ kín toàn bộ bãi ruộng 9.6m x 9.0m!
        float[] xs = { -4.4f, -2.2f, 0f, 2.2f, 4.9f };
        float[] ys = { -4.4f, -2.2f, 0f, 2.2f, 4.4f };
        for (int ix = 0; ix < xs.Length; ix++)
        {
            for (int iy = 0; iy < ys.Length; iy++)
            {
                Vector3 wp = new Vector3(center.x + xs[ix], center.y + ys[iy], 0f);
                if (InteractivePixelWater2D.Instance != null && InteractivePixelWater2D.Instance.IsPointInDeepWater(wp))
                    return false;

                if (cachedMatDatMap != null)
                {
                    Vector3Int cell = cachedMatDatMap.WorldToCell(wp);
                    if (!cachedMatDatMap.HasTile(cell)) return false;
                }

                for (int m = 0; m < cachedObstacleMaps.Count; m++)
                {
                    var om = cachedObstacleMaps[m];
                    if (om == null) continue;
                    Vector3Int cell = om.WorldToCell(wp);
                    if (om.HasTile(cell)) return false;
                }
            }
        }

        // 4. Quét toàn bộ Box Collider cứng trong vùng bãi ruộng 9.6m x 9.0m
        Collider2D[] hits = Physics2D.OverlapBoxAll(center + new Vector3(0.25f, 0f, 0f), new Vector2(9.6f, 9.0f), 0f);
        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i];
            if (col == null || col.isTrigger) continue;
            if (col.GetComponent<PlayerController>() != null) continue;
            if (gardenDecorRoot != null && col.transform.IsChildOf(gardenDecorRoot.transform)) continue;
            return false;
        }

        return true;
    }

    private void ClearPlots()
    {
        for (int i = 0; i < plots.Count; i++)
        {
            if (plots[i] != null && plots[i].root != null)
                Destroy(plots[i].root);
        }
        plots.Clear();
        if (gardenDecorRoot != null)
        {
            Destroy(gardenDecorRoot);
            gardenDecorRoot = null;
            gardenTreeSr = null;
        }
    }

    private void CreateFarmPlot(Vector3 worldPos, CropKind cropKind, PlotStage stage, bool watered, float growth, int harvestedDay = -1, bool showSign = false)
    {
        GameObject root = new GameObject($"FarmPlot_{cropKind}_{plots.Count}");
        root.transform.SetParent(transform, false);
        root.transform.position = worldPos;

        GameObject soilObj = new GameObject("Soil");
        soilObj.transform.SetParent(root.transform, false);
        soilObj.transform.localScale = Vector3.one * 1.12f; // Phủ sát mép ô kế bên 0px khe hở khi đã đào!
        var soilSr = soilObj.AddComponent<SpriteRenderer>();
        soilSr.sortingOrder = -435;

        GameObject cropObj = new GameObject("Crop");
        cropObj.transform.SetParent(root.transform, false);
        cropObj.transform.localPosition = new Vector3(0f, -0.08f, 0f);
        var cropSr = cropObj.AddComponent<SpriteRenderer>();
        cropSr.sortingOrder = AutoDepthSort.GetSortingOrderForY(worldPos.y);

        SpriteRenderer signSr = null;
        if (showSign)
        {
            GameObject signObj = new GameObject("CropSign");
            signObj.transform.SetParent(root.transform, false);
            signObj.transform.localPosition = new Vector3(-0.42f, 0.36f, 0f);
            signSr = signObj.AddComponent<SpriteRenderer>();
            signSr.sprite = cropSigns[(int)cropKind];
            signSr.sortingOrder = AutoDepthSort.GetSortingOrderForY(worldPos.y + 0.36f);
        }

        FarmPlot plot = new FarmPlot
        {
            root = root,
            soilSr = soilSr,
            cropSr = cropSr,
            signSr = signSr,
            worldPos = worldPos,
            cropKind = cropKind,
            stage = stage,
            isWatered = watered,
            growth = growth,
            harvestedOnDay = harvestedDay
        };
        RefreshPlotVisual(plot);
        plots.Add(plot);
    }

    private void RefreshPlotVisual(FarmPlot plot)
    {
        if (plot == null) return;
        // Chỉ hiện đất nâu khi NPC THỰC SỰ đã đào tới ô đó (chưa đào -> để nguyên cỏ/tuyết tự nhiên!)
        bool isDug = plot.stage != PlotStage.Untilled;
        if (plot.soilSr != null)
        {
            plot.soilSr.enabled = isDug;
            if (isDug)
                plot.soilSr.sprite = plot.isWatered ? spSoilWatered : spSoilTilled;
        }
        if (plot.signSr != null)
        {
            plot.signSr.enabled = fenceBuilt && plot.signSr.sprite != null;
        }

        if (plot.cropSr != null)
        {
            if (isDug && plot.stage >= PlotStage.Seeded)
            {
                int visualStage = Mathf.Clamp(Mathf.FloorToInt(plot.growth * 5.01f), 0, 5);
                if (plot.stage == PlotStage.Ripe) visualStage = 5;
                Sprite sp = cropStages[(int)plot.cropKind, visualStage];
                plot.cropSr.enabled = sp != null;
                plot.cropSr.sprite = sp;
            }
            else
            {
                plot.cropSr.enabled = false;
            }
        }
    }

    private void RefreshAllPlotVisuals()
    {
        for (int i = 0; i < plots.Count; i++)
            RefreshPlotVisual(plots[i]);
    }

    private void UpdateAllCropGrowth(float dt)
    {
        bool isRaining = SurvivalDayNightCycle.Instance != null && SurvivalDayNightCycle.Instance.IsRaining;
        bool isWinter = SurvivalStatusSystem.Instance != null && SurvivalStatusSystem.Instance.CurrentSeason == SurvivalSeason.Winter;

        // Grow decorative shade tree smoothly over time
        if (treeGrowth < 1f)
        {
            treeGrowth = Mathf.Min(1f, treeGrowth + dt / 240f);
            RefreshGardenTreeVisual();
        }

        for (int i = 0; i < plots.Count; i++)
        {
            FarmPlot p = plots[i];
            if (isRaining && !isWinter && p.stage >= PlotStage.Seeded && p.stage < PlotStage.Ripe && !p.isWatered)
            {
                p.isWatered = true;
                RefreshPlotVisual(p);
            }

            if (p.stage >= PlotStage.Seeded && p.stage < PlotStage.Ripe)
            {
                float baseDuration = p.isWatered ? WATERED_GROW_SECONDS : DRY_GROW_SECONDS;
                float mult = isWinter ? 0.65f : 1.0f;
                int prevVis = Mathf.Clamp(Mathf.FloorToInt(p.growth * 5.01f), 0, 5);
                p.growth = Mathf.Min(1f, p.growth + (dt * mult) / baseDuration);
                int newVis = Mathf.Clamp(Mathf.FloorToInt(p.growth * 5.01f), 0, 5);

                PlotStage nextStage = p.stage;
                if (p.growth >= 1f) nextStage = PlotStage.Ripe;
                else if (p.growth >= 0.78f) nextStage = PlotStage.Flowering;
                else if (p.growth >= 0.45f) nextStage = PlotStage.Growing;
                else if (p.growth >= 0.20f) nextStage = PlotStage.Sprout;

                if (nextStage != p.stage || newVis != prevVis)
                {
                    if (nextStage == PlotStage.Flowering && p.stage != PlotStage.Flowering)
                        p.isWatered = false; // Dry out mid-growth so Farmer waters again!
                    p.stage = nextStage;
                    RefreshPlotVisual(p);
                }
            }

            if (p.cropSr != null && p.cropSr.enabled && p.stage >= PlotStage.Growing)
            {
                float sway = Mathf.Sin(Time.time * 2.2f + i * 1.4f) * (p.stage == PlotStage.Ripe ? 2.5f : 1.4f);
                p.cropSr.transform.localRotation = Quaternion.Euler(0f, 0f, sway);
            }
        }
    }

    private void HandleNewDayGrowthBoost(int newDay)
    {
        // Ngày mới bắt đầu: reset giới hạn 1 mảnh ruộng / ngày để NPC tiếp tục canh tác vòng mới!
        lastWorkDay = Mathf.Max(1, newDay);
        harvestedPlotsToday = 0;

        treeGrowth = Mathf.Min(1f, treeGrowth + 0.25f);
        RefreshGardenTreeVisual();

        for (int i = 0; i < plots.Count; i++)
        {
            var p = plots[i];
            p.harvestedOnDay = -1;
            if (p.stage >= PlotStage.Seeded && p.stage < PlotStage.Ripe)
            {
                p.growth = Mathf.Min(1f, p.growth + 0.45f);
                if (p.growth >= 1f) p.stage = PlotStage.Ripe;
                else if (p.growth >= 0.78f) p.stage = PlotStage.Flowering;
                else if (p.growth >= 0.45f) p.stage = PlotStage.Growing;
                else if (p.growth >= 0.20f) p.stage = PlotStage.Sprout;
                RefreshPlotVisual(p);
            }
        }
        if (state == FarmerState.RestingForDay)
        {
            state = FarmerState.Idle;
            stateTimer = 0.8f;
        }
    }

    private int GetCurrentDay()
    {
        return SurvivalDayNightCycle.Instance != null ? Mathf.Max(1, SurvivalDayNightCycle.Instance.DayNumber) : 1;
    }

    private void SyncDailyWorkReset()
    {
        int today = GetCurrentDay();
        if (today != lastWorkDay)
        {
            lastWorkDay = today;
            harvestedPlotsToday = 0;
            for (int i = 0; i < plots.Count; i++) plots[i].harvestedOnDay = -1;
            if (state == FarmerState.RestingForDay)
            {
                state = FarmerState.Idle;
                stateTimer = 0.6f;
            }
        }
    }

    private bool HasFinishedTodayQuota()
    {
        if (plots.Count == 0) return false;
        int today = GetCurrentDay();
        for (int i = 0; i < plots.Count; i++)
        {
            if (plots[i].harvestedOnDay != today) return false;
        }
        return true;
    }

    private void UpdateFarmerStateMachine(float dt)
    {
        SyncDailyWorkReset();

        switch (state)
        {
            case FarmerState.Idle:
                StopNpcVelocity();
                // Trời tối (Ban Đêm): KHÔNG làm ruộng nữa -> tự đi về nhà mở cửa vào ngủ cùng Player!
                if (SurvivalDayNightCycle.IsNightTime && !isNpcInsideHouse && boundHouse != null)
                {
                    enteringForSleep = true;
                    moveTarget = SurvivalHouseBuilder.Instance.GetHouseFrontDoorWorldPos(boundHouse);
                    BeginPathTo(moveTarget);
                    state = FarmerState.WalkToHouseForNight;
                    animTimer = 0f;
                    break;
                }
                // Chỉ làm việc khi Player đã trò chuyện & giao việc cho NPC!
                if (!isWorkingEnabled)
                {
                    break;
                }
                stateTimer -= dt;
                if (stateTimer <= 0f)
                {
                    // Bước 0 bắt buộc: Đi tới XÂY TỪNG KHỐI HÀNG RÀO GỖ một quanh mảnh ruộng TRƯỚC rồi mới xới đất -> trồng cây!
                    if (!fenceBuilt && fenceBuiltCount < fencePieces.Count)
                    {
                        Vector3 piecePos = fencePieces[fenceBuiltCount].transform.position;
                        // Đứng lùi vào phía trong vườn 0.62m so với vị trí cột rào sắp đóng
                        Vector3 dirIn = (gardenCenter - piecePos);
                        dirIn.z = 0f;
                        Vector3 standPos = piecePos + (dirIn.sqrMagnitude > 0.01f ? dirIn.normalized * 0.62f : Vector3.down * 0.62f);
                        moveTarget = standPos;
                        BeginPathTo(moveTarget);
                        state = FarmerState.WalkToFencePiece;
                        animTimer = 0f;
                        break;
                    }
                    if (!fenceBuilt && fenceBuiltCount >= fencePieces.Count)
                    {
                        fenceBuilt = true;
                        if (unifiedFieldBedObj != null) unifiedFieldBedObj.SetActive(true);
                        RefreshAllPlotVisuals();
                        SurvivalWorldSaveManager.Instance?.SaveWorldState();
                    }
                    if (HasFinishedTodayQuota())
                    {
                        state = FarmerState.RestingForDay;
                        animTimer = 0f;
                    }
                    else if (PickNextPlotTask(out int idx, out FarmerState workState))
                    {
                        activePlotIndex = idx;
                        float sideOffset = (npcRoot.transform.position.x <= plots[idx].worldPos.x) ? -0.52f : 0.52f;
                        moveTarget = plots[idx].worldPos + new Vector3(sideOffset, -0.04f, 0f);
                        pendingWorkState = workState;
                        BeginPathTo(moveTarget);
                        state = FarmerState.WalkToPlot;
                        animTimer = 0f;
                    }
                    else
                    {
                        stateTimer = 1.6f;
                    }
                }
                break;

            case FarmerState.WalkToFencePiece:
                if (FollowPath(WALK_SPEED, dt))
                {
                    StopNpcVelocity();
                    if (fenceBuiltCount < fencePieces.Count)
                        facingLeft = fencePieces[fenceBuiltCount].transform.position.x < npcRoot.transform.position.x;
                    state = FarmerState.BuildingFence;
                    stateTimer = 0.28f;
                    animTimer = 0f;
                }
                break;

            case FarmerState.BuildingFence:
                StopNpcVelocity();
                stateTimer -= dt;
                if (stateTimer <= 0f)
                {
                    if (fenceBuiltCount < fencePieces.Count)
                    {
                        GameObject piece = fencePieces[fenceBuiltCount];
                        if (piece != null)
                        {
                            piece.SetActive(true);
                            SpawnPixelBurst(piece.transform.position, new Color(0.68f, 0.45f, 0.24f, 1f), 4);
                        }
                        fenceBuiltCount++;
                        SoundManager.Instance?.PlayHitImpact();
                    }

                    if (fenceBuiltCount >= fencePieces.Count)
                    {
                        fenceBuilt = true;
                        if (unifiedFieldBedObj != null) unifiedFieldBedObj.SetActive(true);
                        RefreshAllPlotVisuals();
                        ShowFloatingPopup(LocalizationManager.T("Xong hàng rào!", "Fence complete!"));
                        SurvivalWorldSaveManager.Instance?.SaveWorldState();
                        state = FarmerState.Idle;
                        stateTimer = 0.45f;
                    }
                    else
                    {
                        // Lưu định kỳ mỗi 6 khối & đi ngay sang cọc rào tiếp theo!
                        if (fenceBuiltCount % 6 == 0) SurvivalWorldSaveManager.Instance?.SaveWorldState();
                        Vector3 nextPos = fencePieces[fenceBuiltCount].transform.position;
                        Vector3 dirIn = (gardenCenter - nextPos);
                        dirIn.z = 0f;
                        moveTarget = nextPos + (dirIn.sqrMagnitude > 0.01f ? dirIn.normalized * 0.62f : Vector3.down * 0.62f);
                        BeginPathTo(moveTarget);
                        state = FarmerState.WalkToFencePiece;
                        animTimer = 0f;
                    }
                }
                break;

            case FarmerState.RestingForDay:
                StopNpcVelocity();
                // Tối đến thì vẫn đi về nhà ngủ cùng Player!
                if (SurvivalDayNightCycle.IsNightTime && !isNpcInsideHouse && boundHouse != null)
                {
                    enteringForSleep = true;
                    moveTarget = SurvivalHouseBuilder.Instance.GetHouseFrontDoorWorldPos(boundHouse);
                    BeginPathTo(moveTarget);
                    state = FarmerState.WalkToHouseForNight;
                    animTimer = 0f;
                }
                break;

            case FarmerState.WalkToPlot:
                if (FollowPath(WALK_SPEED, dt))
                {
                    StopNpcVelocity();
                    if (activePlotIndex >= 0 && activePlotIndex < plots.Count)
                        facingLeft = plots[activePlotIndex].worldPos.x < npcRoot.transform.position.x;
                    state = pendingWorkState;
                    animTimer = 0f;
                    vfxTickTimer = 0.25f;
                    stateTimer = GetDurationForWorkState(state);
                }
                break;

            case FarmerState.Digging:
                StopNpcVelocity();
                stateTimer -= dt;
                vfxTickTimer -= dt;
                if (vfxTickTimer <= 0f && activePlotIndex >= 0 && activePlotIndex < plots.Count)
                {
                    vfxTickTimer = 0.42f;
                    SpawnPixelBurst(plots[activePlotIndex].worldPos, new Color(0.56f, 0.38f, 0.22f, 1f), 4);
                }
                if (stateTimer <= 0f)
                {
                    if (activePlotIndex >= 0 && activePlotIndex < plots.Count)
                    {
                        plots[activePlotIndex].stage = PlotStage.Tilled;
                        plots[activePlotIndex].isWatered = false;
                        plots[activePlotIndex].growth = 0f;
                        RefreshPlotVisual(plots[activePlotIndex]);
                        SpawnPixelBurst(plots[activePlotIndex].worldPos, new Color(0.62f, 0.42f, 0.24f, 1f), 6);
                    }
                    state = FarmerState.Idle;
                    stateTimer = 0.45f;
                }
                break;

            case FarmerState.Planting:
                stateTimer -= dt;
                vfxTickTimer -= dt;
                if (vfxTickTimer <= 0f && activePlotIndex >= 0 && activePlotIndex < plots.Count)
                {
                    vfxTickTimer = 0.45f;
                    SpawnPixelBurst(plots[activePlotIndex].worldPos, new Color(0.95f, 0.82f, 0.36f, 1f), 4);
                }
                if (stateTimer <= 0f)
                {
                    if (activePlotIndex >= 0 && activePlotIndex < plots.Count)
                    {
                        plots[activePlotIndex].stage = PlotStage.Seeded;
                        plots[activePlotIndex].growth = 0f;
                        RefreshPlotVisual(plots[activePlotIndex]);
                    }
                    state = FarmerState.Idle;
                    stateTimer = 0.45f;
                }
                break;

            case FarmerState.Watering:
                stateTimer -= dt;
                vfxTickTimer -= dt;
                if (vfxTickTimer <= 0f && activePlotIndex >= 0 && activePlotIndex < plots.Count)
                {
                    vfxTickTimer = 0.22f;
                    SpawnPixelBurst(plots[activePlotIndex].worldPos + new Vector3(0f, 0.12f, 0f), new Color(0.38f, 0.76f, 1f, 0.95f), 4);
                }
                if (stateTimer <= 0f)
                {
                    if (activePlotIndex >= 0 && activePlotIndex < plots.Count)
                    {
                        plots[activePlotIndex].isWatered = true;
                        RefreshPlotVisual(plots[activePlotIndex]);
                    }
                    state = FarmerState.Idle;
                    stateTimer = 0.45f;
                }
                break;

            case FarmerState.Harvesting:
                stateTimer -= dt;
                if (stateTimer <= 0f)
                {
                    if (activePlotIndex >= 0 && activePlotIndex < plots.Count)
                    {
                        var p = plots[activePlotIndex];
                        carriedCropKind = p.cropKind;
                        p.stage = PlotStage.Untilled;
                        p.isWatered = false;
                        p.growth = 0f;
                        p.harvestedOnDay = GetCurrentDay();
                        harvestedPlotsToday = Mathf.Min(plots.Count, harvestedPlotsToday + 1);
                        RefreshPlotVisual(p);
                        SpawnPixelBurst(p.worldPos, new Color(0.95f, 0.82f, 0.28f, 1f), 7);
                    }
                    carriedQty = PRODUCE_PER_HARVEST;
                    if (carryCropBadgeSr != null)
                        carryCropBadgeSr.sprite = SurvivalInventorySystem.GetItemSprite(CropToItemType(carriedCropKind));

                    moveTarget = SurvivalHouseBuilder.Instance.GetHouseFrontDoorWorldPos(boundHouse);
                    BeginPathTo(moveTarget);
                    state = FarmerState.CarryToHouse;
                    animTimer = 0f;
                }
                break;

            case FarmerState.CarryToHouse:
                if (FollowPath(CARRY_SPEED, dt))
                {
                    StopNpcVelocity();
                    enteringForSleep = false;
                    BeginEnterHouseDoor();
                }
                break;

            case FarmerState.WalkToHouseForNight:
                if (!SurvivalDayNightCycle.IsNightTime)
                {
                    // Trời vừa sáng lại -> quay về vườn
                    moveTarget = GetGardenGateOutsidePos(gardenCenter);
                    BeginPathTo(moveTarget);
                    state = FarmerState.WalkBackToGarden;
                    animTimer = 0f;
                    break;
                }
                if (FollowPath(WALK_SPEED, dt))
                {
                    StopNpcVelocity();
                    enteringForSleep = true;
                    BeginEnterHouseDoor();
                }
                break;

            case FarmerState.EnterHouseDoor:
                StopNpcVelocity();
                stateTimer -= dt;
                if (stateTimer <= 0f)
                {
                    // Đóng cửa ngoài sau lưng và bước thật vào bên trong phòng nội thất của ngôi nhà!
                    if (activeHouseDoor != null && activeHouseDoor.IsOpen)
                        activeHouseDoor.SetOpenState(false, playSound: true, syncPair: true);
                    activeHouseDoor = null;

                    var hb = SurvivalHouseBuilder.Instance;
                    var room = hb != null ? hb.GetInteriorRoomForHouse(boundHouse) : null;
                    if (room != null && room.EntranceSpawnPoint != null)
                    {
                        isNpcInsideHouse = true;
                        hasLastNpcSnowStepPos = false;
                        npcRoot.transform.position = room.EntranceSpawnPoint.position;
                    }
                    else
                    {
                        // Nhà nhỏ không tách phòng riêng -> bước thẳng vào tâm nhà
                        isNpcInsideHouse = false;
                        npcRoot.transform.position = hb != null ? hb.GetHouseWorldCenter(boundHouse) : doorOutsidePos;
                    }
                    if (npcCol != null) npcCol.enabled = true;

                    if (enteringForSleep || (carriedQty <= 0 && SurvivalDayNightCycle.IsNightTime))
                    {
                        activeIndoorBed = hb != null ? hb.FindBedForHouse(boundHouse) : null;
                        Vector3 bedTarget = activeIndoorBed != null
                            ? activeIndoorBed.transform.position + new Vector3(0.55f, -0.25f, 0f)
                            : npcRoot.transform.position + new Vector3(-1.2f, 1.4f, 0f);
                        moveTarget = bedTarget;
                        BeginDirectIndoorWalk(moveTarget);
                        state = FarmerState.WalkIndoorToBed;
                    }
                    else
                    {
                        activeIndoorChest = hb != null ? hb.FindChestForHouse(boundHouse) : null;
                        Vector3 chestTarget = activeIndoorChest != null
                            ? activeIndoorChest.transform.position + new Vector3(0f, -0.68f, 0f)
                            : npcRoot.transform.position + new Vector3(1.2f, 1.4f, 0f);
                        moveTarget = chestTarget;
                        BeginDirectIndoorWalk(moveTarget);
                        state = FarmerState.WalkIndoorToChest;
                    }
                    animTimer = 0f;
                }
                break;

            case FarmerState.WalkIndoorToChest:
                if (MoveDirectIndoor(moveTarget, CARRY_SPEED, dt))
                {
                    StopNpcVelocity();
                    if (activeIndoorChest != null)
                    {
                        activeIndoorChest.SetOpenVisual(true);
                        if (SurvivalIndoorDoorPortal.IsPlayerIndoors)
                            SoundManager.Instance?.PlayChestOpen();
                    }
                    state = FarmerState.DepositAtChest;
                    stateTimer = 0.75f;
                    animTimer = 0f;
                }
                break;

            case FarmerState.DepositAtChest:
                StopNpcVelocity();
                stateTimer -= dt;
                if (stateTimer <= 0f)
                {
                    DepositCarriedProduceToHouseChest();
                    if (activeIndoorChest != null)
                        activeIndoorChest.SetOpenVisual(false);
                    activeIndoorChest = null;

                    // Nếu lúc cất xong đã tối -> đi thẳng sang Giường ngủ luôn!
                    if (SurvivalDayNightCycle.IsNightTime)
                    {
                        activeIndoorBed = SurvivalHouseBuilder.Instance != null ? SurvivalHouseBuilder.Instance.FindBedForHouse(boundHouse) : null;
                        moveTarget = activeIndoorBed != null
                            ? activeIndoorBed.transform.position + new Vector3(0.55f, -0.25f, 0f)
                            : npcRoot.transform.position + new Vector3(-1.2f, 0f, 0f);
                        BeginDirectIndoorWalk(moveTarget);
                        state = FarmerState.WalkIndoorToBed;
                    }
                    else
                    {
                        BeginWalkIndoorToExit();
                    }
                    animTimer = 0f;
                }
                break;

            case FarmerState.WalkIndoorToBed:
                if (MoveDirectIndoor(moveTarget, WALK_SPEED, dt))
                {
                    StopNpcVelocity();
                    state = FarmerState.SleepingIndoors;
                    sleepZzzTimer = 0.4f;
                    animTimer = 0f;
                }
                break;

            case FarmerState.SleepingIndoors:
                StopNpcVelocity();
                sleepZzzTimer -= dt;
                if (sleepZzzTimer <= 0f)
                {
                    sleepZzzTimer = 2.4f;
                    if (isNpcInsideHouse == SurvivalIndoorDoorPortal.IsPlayerIndoors)
                        ShowFloatingPopup("z Z");
                }
                // Khi Bình Minh lên -> thức dậy đi ra cửa trở lại vườn!
                if (!SurvivalDayNightCycle.IsNightTime)
                {
                    activeIndoorBed = null;
                    enteringForSleep = false;
                    BeginWalkIndoorToExit();
                    animTimer = 0f;
                }
                break;

            case FarmerState.WalkIndoorToExit:
                if (MoveDirectIndoor(moveTarget, WALK_SPEED, dt))
                {
                    StopNpcVelocity();
                    var room = SurvivalHouseBuilder.Instance != null ? SurvivalHouseBuilder.Instance.GetInteriorRoomForHouse(boundHouse) : null;
                    if (room != null && room.ExitDoor != null && !room.ExitDoor.IsOpen)
                        room.ExitDoor.SetOpenState(true, playSound: SurvivalIndoorDoorPortal.IsPlayerIndoors, syncPair: true);
                    state = FarmerState.ExitHouseDoor;
                    stateTimer = 0.40f;
                    animTimer = 0f;
                }
                break;

            case FarmerState.ExitHouseDoor:
                StopNpcVelocity();
                stateTimer -= dt;
                if (stateTimer <= 0f)
                {
                    var hb = SurvivalHouseBuilder.Instance;
                    var room = hb != null ? hb.GetInteriorRoomForHouse(boundHouse) : null;
                    if (room != null && room.ExitDoor != null && room.ExitDoor.IsOpen)
                        room.ExitDoor.SetOpenState(false, playSound: SurvivalIndoorDoorPortal.IsPlayerIndoors, syncPair: true);

                    isNpcInsideHouse = false;
                    hasLastNpcSnowStepPos = false;
                    Vector3 outDoor = hb != null ? hb.GetHouseFrontDoorWorldPos(boundHouse) : doorOutsidePos;
                    npcRoot.transform.position = outDoor;
                    if (npcCol != null) npcCol.enabled = true;

                    moveTarget = GetGardenGateOutsidePos(gardenCenter);
                    BeginPathTo(moveTarget);
                    state = FarmerState.WalkBackToGarden;
                    animTimer = 0f;
                }
                break;

            case FarmerState.WalkBackToGarden:
                if (FollowPath(WALK_SPEED, dt))
                {
                    StopNpcVelocity();
                    if (HasFinishedTodayQuota())
                    {
                        state = FarmerState.RestingForDay;
                        ShowFloatingPopup(LocalizationManager.T("Xong vụ hôm nay!", "Done for today!"));
                    }
                    else
                    {
                        state = FarmerState.Idle;
                        stateTimer = 0.7f;
                    }
                    animTimer = 0f;
                }
                break;
        }
    }

    private static float GetDurationForWorkState(FarmerState work)
    {
        switch (work)
        {
            case FarmerState.Digging:    return 0.65f;
            case FarmerState.Planting:   return 0.55f;
            case FarmerState.Watering:   return 0.72f;
            case FarmerState.Harvesting: return 0.65f;
            default:                     return 0.60f;
        }
    }

    private void SetNpcVisualAlpha(float a)
    {
        if (npcSr != null) { var c = npcSr.color; c.a = a; npcSr.color = c; }
        if (shadowSr != null) { var c = shadowSr.color; c.a = a; shadowSr.color = c; }
        if (carryCrateSr != null) { var c = carryCrateSr.color; c.a = a; carryCrateSr.color = c; }
        if (carryCropBadgeSr != null) { var c = carryCropBadgeSr.color; c.a = a; carryCropBadgeSr.color = c; }
    }

    private bool PickNextPlotTask(out int plotIdx, out FarmerState workState)
    {
        int today = GetCurrentDay();
        for (int i = 0; i < plots.Count; i++)
            if (plots[i].harvestedOnDay != today && plots[i].stage == PlotStage.Ripe)
            { plotIdx = i; workState = FarmerState.Harvesting; return true; }

        for (int i = 0; i < plots.Count; i++)
            if (plots[i].harvestedOnDay != today && plots[i].stage >= PlotStage.Seeded && plots[i].stage < PlotStage.Ripe && !plots[i].isWatered)
            { plotIdx = i; workState = FarmerState.Watering; return true; }

        for (int i = 0; i < plots.Count; i++)
            if (plots[i].harvestedOnDay != today && plots[i].stage == PlotStage.Tilled)
            { plotIdx = i; workState = FarmerState.Planting; return true; }

        for (int i = 0; i < plots.Count; i++)
            if (plots[i].harvestedOnDay != today && plots[i].stage == PlotStage.Untilled)
            { plotIdx = i; workState = FarmerState.Digging; return true; }

        plotIdx = -1;
        workState = FarmerState.Idle;
        return false;
    }

    private void StopNpcVelocity()
    {
        if (npcRb != null && npcRb.linearVelocity.sqrMagnitude > 0.0001f)
            npcRb.linearVelocity = Vector2.zero;
    }

    private void BeginPathTo(Vector3 target)
    {
        currentPath.Clear();
        currentWaypointIdx = 0;
        stuckTimer = 0f;
        lastProgressPos = npcRoot.transform.position;

        if (!TryBuildAStarPath(npcRoot.transform.position, target, currentPath, out _) || currentPath.Count == 0)
        {
            currentPath.Add(new Vector3(target.x, target.y, 0f));
        }
    }

    private bool FollowPath(float speed, float dt)
    {
        if (currentPath.Count == 0 || currentWaypointIdx >= currentPath.Count)
        {
            StopNpcVelocity();
            return true;
        }

        // Chậm lại nhẹ -10% khi lội tuyết dày mùa Đông giống hệt Player!
        float effectiveSpeed = speed;
        if (SurvivalWinterSnowSystem.SnowCoverage >= 0.60f)
            effectiveSpeed *= 0.90f;

        Vector3 cur = npcRoot.transform.position;
        Vector3 wp = currentPath[currentWaypointIdx];
        Vector2 delta = (Vector2)(wp - cur);
        float dist = delta.magnitude;
        float arriveRadius = (currentWaypointIdx == currentPath.Count - 1) ? 0.22f : 0.34f;

        if (dist <= arriveRadius)
        {
            currentWaypointIdx++;
            if (currentWaypointIdx >= currentPath.Count)
            {
                StopNpcVelocity();
                return true;
            }
            wp = currentPath[currentWaypointIdx];
            delta = (Vector2)(wp - cur);
            dist = delta.magnitude;
        }

        if (dist > 0.01f)
        {
            Vector2 dir = delta / dist;
            if (Mathf.Abs(dir.x) > 0.05f) facingLeft = dir.x < 0f;
            if (npcRb != null)
                npcRb.linearVelocity = dir * effectiveSpeed;
            else
                npcRoot.transform.position = cur + (Vector3)(dir * Mathf.Min(dist, effectiveSpeed * dt));
        }

        // Chống kẹt góc tường/cây/đá: nếu 0.65s không tiến thêm -> tự tìm đường A* né lại!
        if (Vector2.Distance(cur, lastProgressPos) > 0.14f)
        {
            lastProgressPos = cur;
            stuckTimer = 0f;
        }
        else
        {
            stuckTimer += dt;
            if (stuckTimer >= 0.65f)
            {
                stuckTimer = 0f;
                BeginPathTo(moveTarget);
            }
        }
        return false;
    }

    private bool IsWalkableNode(Vector2 worldPos)
    {
        EnsureTilemapsCached();
        if (InteractivePixelWater2D.Instance != null && InteractivePixelWater2D.Instance.IsPointInDeepWater(worldPos))
            return false;

        // Bắt buộc phải đứng trên nền MatDat hợp lệ và KHÔNG đè lên vách đá cao (DatCao), tường, đá, gốc cây, mặt hồ!
        if (cachedMatDatMap != null)
        {
            Vector3Int cell = cachedMatDatMap.WorldToCell(worldPos);
            if (!cachedMatDatMap.HasTile(cell)) return false;
        }
        for (int m = 0; m < cachedObstacleMaps.Count; m++)
        {
            var om = cachedObstacleMaps[m];
            if (om == null) continue;
            string n = om.gameObject.name;
            if (n.Equals("Cay", StringComparison.OrdinalIgnoreCase)) continue; // Tán cây trên cao vẫn đi dưới được
            if (om.HasTile(om.WorldToCell(worldPos))) return false;
        }

        // Kiểm tra collider cứng (nhà, tường, cây, đá, hàng rào) — bỏ qua Player & chính NPC!
        Collider2D[] hits = Physics2D.OverlapCircleAll(worldPos + new Vector2(0f, 0.14f), 0.28f);
        for (int i = 0; i < hits.Length; i++)
        {
            var c = hits[i];
            if (c == null || c.isTrigger) continue;
            if (c == npcCol) continue;
            if (c.GetComponent<PlayerController>() != null) continue;
            return false;
        }
        return true;
    }

    /// <summary>
    /// Tìm đường A* đầy đủ (lưới 0.80m, tối đa 1800 nút) đảm bảo đi vòng qua vách đá (DatCao), nhà, tường, cây, đá & hồ nước — KHÔNG BAO GIỜ kẹt ngõ cụt!
    /// </summary>
    private bool TryBuildAStarPath(Vector3 startWorld, Vector3 goalWorld, List<Vector3> outPath, out bool reachedGoal)
    {
        outPath.Clear();
        reachedGoal = false;
        const float step = 0.80f;
        Vector2Int start = new Vector2Int(Mathf.RoundToInt(startWorld.x / step), Mathf.RoundToInt(startWorld.y / step));
        Vector2Int goal  = new Vector2Int(Mathf.RoundToInt(goalWorld.x / step),  Mathf.RoundToInt(goalWorld.y / step));

        if (start == goal)
        {
            outPath.Add(new Vector3(goalWorld.x, goalWorld.y, 0f));
            reachedGoal = true;
            return true;
        }

        var open = new List<Vector2Int>(128) { start };
        var openSet = new HashSet<Vector2Int> { start };
        var cameFrom = new Dictionary<Vector2Int, Vector2Int>(512);
        var gScore = new Dictionary<Vector2Int, float>(512) { [start] = 0f };
        var fScore = new Dictionary<Vector2Int, float>(512) { [start] = Vector2Int.Distance(start, goal) };
        var closed = new HashSet<Vector2Int>();

        Vector2Int[] dirs =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(-1, 1), new Vector2Int(1, -1), new Vector2Int(-1, -1)
        };

        Vector2Int bestReached = start;
        float bestGoalDist = Vector2Int.Distance(start, goal);
        int iterations = 0;

        while (open.Count > 0 && iterations < 1800)
        {
            iterations++;
            int bestIdx = 0;
            float bestF = fScore[open[0]];
            for (int i = 1; i < open.Count; i++)
            {
                float fi = fScore[open[i]];
                if (fi < bestF) { bestF = fi; bestIdx = i; }
            }

            Vector2Int current = open[bestIdx];
            open.RemoveAt(bestIdx);
            openSet.Remove(current);

            float dGoal = Vector2Int.Distance(current, goal);
            if (dGoal < bestGoalDist) { bestGoalDist = dGoal; bestReached = current; }

            if (current == goal || dGoal <= 1.15f)
            {
                bestReached = current;
                reachedGoal = true;
                break;
            }

            closed.Add(current);

            for (int d = 0; d < dirs.Length; d++)
            {
                Vector2Int nb = current + dirs[d];
                if (closed.Contains(nb)) continue;

                Vector2 nbWorld = new Vector2(nb.x * step, nb.y * step);
                bool isNearGoal = Vector2Int.Distance(nb, goal) <= 1.05f;
                if (!isNearGoal && !IsWalkableNode(nbWorld)) continue;

                // Chống cắt chéo góc vách đá / tường / hàng rào!
                if (d >= 4)
                {
                    Vector2 sideA = new Vector2((current.x + dirs[d].x) * step, current.y * step);
                    Vector2 sideB = new Vector2(current.x * step, (current.y + dirs[d].y) * step);
                    if (!IsWalkableNode(sideA) || !IsWalkableNode(sideB)) continue;
                }

                float moveCost = (d >= 4) ? 1.414f : 1.0f;
                float tentativeG = gScore[current] + moveCost;

                if (!gScore.TryGetValue(nb, out float prevG) || tentativeG < prevG)
                {
                    cameFrom[nb] = current;
                    gScore[nb] = tentativeG;
                    fScore[nb] = tentativeG + Vector2Int.Distance(nb, goal);
                    if (openSet.Add(nb)) open.Add(nb);
                }
            }
        }

        // Truy ngược lộ trình từ bestReached về start
        var rev = new List<Vector3>(64);
        Vector2Int trace = bestReached;
        while (trace != start && cameFrom.TryGetValue(trace, out Vector2Int prev))
        {
            rev.Add(new Vector3(trace.x * step, trace.y * step, 0f));
            trace = prev;
        }
        rev.Reverse();
        for (int i = 0; i < rev.Count; i++) outPath.Add(rev[i]);
        if (reachedGoal) outPath.Add(new Vector3(goalWorld.x, goalWorld.y, 0f));
        return outPath.Count > 0;
    }

    private void BeginEnterHouseDoor()
    {
        doorOutsidePos = npcRoot.transform.position;
        activeHouseDoor = SurvivalHouseBuilder.Instance != null
            ? SurvivalHouseBuilder.Instance.FindFrontDoorForHouse(boundHouse)
            : null;
        if (activeHouseDoor != null && !activeHouseDoor.IsOpen)
            activeHouseDoor.SetOpenState(true, playSound: !SurvivalIndoorDoorPortal.IsPlayerIndoors, syncPair: true);
        if (npcCol != null) npcCol.enabled = false;
        state = FarmerState.EnterHouseDoor;
        stateTimer = 0.42f;
        animTimer = 0f;
    }

    private void BeginWalkIndoorToExit()
    {
        var hb = SurvivalHouseBuilder.Instance;
        var room = hb != null ? hb.GetInteriorRoomForHouse(boundHouse) : null;
        if (room != null && room.EntranceSpawnPoint != null)
        {
            moveTarget = room.EntranceSpawnPoint.position;
            BeginDirectIndoorWalk(moveTarget);
            state = FarmerState.WalkIndoorToExit;
        }
        else
        {
            isNpcInsideHouse = false;
            moveTarget = GetGardenGateOutsidePos(gardenCenter);
            BeginPathTo(moveTarget);
            state = FarmerState.WalkBackToGarden;
        }
    }

    private void BeginDirectIndoorWalk(Vector3 target)
    {
        // Tắt collider khi đi lại gọn gàng bên trong phòng nội thất chật (tránh vướng bàn ghế)
        if (npcCol != null) npcCol.enabled = false;
        moveTarget = target;
    }

    private bool MoveDirectIndoor(Vector3 target, float speed, float dt)
    {
        Vector3 cur = npcRoot.transform.position;
        Vector3 delta = target - cur;
        delta.z = 0f;
        float dist = delta.magnitude;
        if (dist <= 0.14f)
        {
            npcRoot.transform.position = new Vector3(target.x, target.y, 0f);
            return true;
        }
        if (Mathf.Abs(delta.x) > 0.04f) facingLeft = delta.x < 0f;
        npcRoot.transform.position = cur + (delta / dist) * Mathf.Min(dist, speed * dt);
        return false;
    }

    private void UpdateNpcSnowFootprints()
    {
        if (isNpcInsideHouse || npcRoot == null || !npcRoot.activeSelf) return;
        if (SurvivalWinterSnowSystem.Instance == null || SurvivalWinterSnowSystem.SnowCoverage < 0.25f) return;

        Vector2 footPos = new Vector2(npcRoot.transform.position.x, npcRoot.transform.position.y + 0.08f);
        if (!hasLastNpcSnowStepPos)
        {
            lastNpcSnowStepPos = footPos;
            hasLastNpcSnowStepPos = true;
            return;
        }
        Vector2 delta = footPos - lastNpcSnowStepPos;
        float dist = delta.magnitude;
        if (dist >= 0.26f && dist <= 3.0f)
        {
            SurvivalWinterSnowSystem.Instance.StampNpcSnowStep(footPos, delta / dist);
            lastNpcSnowStepPos = footPos;
        }
        else if (dist > 3.0f)
        {
            lastNpcSnowStepPos = footPos;
        }
    }

    private void DepositCarriedProduceToHouseChest()
    {
        int qty = Mathf.Max(1, carriedQty);
        SurvivalItemType itemType = CropToItemType(carriedCropKind);
        string itemName = SurvivalInventorySystem.GetItemNameVN(itemType);

        carriedQty = 0;
        if (carryCrateSr != null) carryCrateSr.enabled = false;
        if (carryCropBadgeSr != null) carryCropBadgeSr.enabled = false;

        SurvivalStorageChest chest = activeIndoorChest != null
            ? activeIndoorChest
            : (SurvivalHouseBuilder.Instance != null ? SurvivalHouseBuilder.Instance.FindChestForHouse(boundHouse) : null);

        if (chest != null)
        {
            // Cất CHỈ vào Rương trong nhà (TUYỆT ĐỐI không tự cộng vào Túi Đồ Player — Player phải mở Rương tự lấy!)
            chest.AddItem(itemType, qty);
            totalHarvested += qty;
            SurvivalStorageChestUI.Instance?.RefreshIfOpen();
            ShowFloatingPopup($"+{qty} {itemName} → {LocalizationManager.T("Rương", "Chest")}");
        }
        else
        {
            // Nếu nhà chưa có Rương -> thả vật phẩm xuống sàn nhà chứ KHÔNG tự nhét vào Balo Player!
            Vector3 dropPos = npcRoot != null ? npcRoot.transform.position : doorOutsidePos;
            SurvivalLootDrop.Spawn(itemType, dropPos, qty, 0.5f);
            totalHarvested += qty;
        }

        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    private void ShowFloatingPopup(string msg)
    {
        if (worldStatusText == null) return;
        worldStatusText.text = msg;
        worldStatusText.color = new Color(1f, 0.92f, 0.56f, 1f);
        popupTimer = 2.6f;
    }

    private void UpdateAnimationAndSorting(float dt, bool visible, bool forceChatIdle = false)
    {
        Sprite[] clip = animIdle;
        float fps = 5.5f;
        if (forceChatIdle)
        {
            clip = carriedQty > 0 ? animCarryIdle : animIdle;
            fps = 5.0f;
        }
        else
        {
            switch (state)
            {
                case FarmerState.WalkToFencePiece:
                case FarmerState.WalkToPlot:
                case FarmerState.WalkToHouseForNight:
                case FarmerState.WalkIndoorToBed:
                case FarmerState.WalkIndoorToExit:
                case FarmerState.WalkBackToGarden:
                    clip = animWalk; fps = 8.5f; break;
                case FarmerState.BuildingFence:
                case FarmerState.Digging:
                    clip = animDig; fps = 7.5f; break;
                case FarmerState.Planting:
                case FarmerState.Harvesting:
                    clip = animCollect; fps = 7.5f; break;
                case FarmerState.Watering:
                    clip = animWater; fps = 7.0f; break;
                case FarmerState.CarryToHouse:
                case FarmerState.WalkIndoorToChest:
                    clip = animCarryWalk; fps = 8.0f; break;
                case FarmerState.DepositAtChest:
                case FarmerState.EnterHouseDoor:
                case FarmerState.ExitHouseDoor:
                    clip = carriedQty > 0 ? animCarryIdle : animIdle; fps = 5.5f; break;
                case FarmerState.SleepingIndoors:
                    clip = animIdle; fps = 2.5f; break;
                default:
                    clip = animIdle; fps = 5.0f; break;
            }
        }

        animTimer += dt * fps;
        if (clip != null && clip.Length > 0 && npcSr != null)
        {
            int frameIdx = ((int)animTimer) % clip.Length;
            npcSr.sprite = clip[frameIdx];
            npcSr.flipX = facingLeft;
        }

        int sortOrder = AutoDepthSort.GetSortingOrderForY(npcRoot.transform.position.y);
        if (npcSr != null) npcSr.sortingOrder = sortOrder;
        bool carrying = carriedQty > 0 && visible;
        if (carryCrateSr != null)
        {
            carryCrateSr.sortingOrder = sortOrder + 2;
            if (carryCrateSr.enabled != carrying) carryCrateSr.enabled = carrying;
            if (carrying)
            {
                float bob = Mathf.Sin(animTimer * 1.1f) * 0.03f;
                carryCrateSr.transform.localPosition = new Vector3(0f, 1.08f + bob, 0f);
            }
        }
        if (carryCropBadgeSr != null)
        {
            carryCropBadgeSr.sortingOrder = sortOrder + 3;
            bool showBadge = carrying && carryCropBadgeSr.sprite != null;
            if (carryCropBadgeSr.enabled != showBadge) carryCropBadgeSr.enabled = showBadge;
        }

        if (popupTimer > 0f && worldStatusText != null)
        {
            popupTimer -= dt;
            float alpha = Mathf.Clamp01(popupTimer / 0.6f);
            Color c = worldStatusText.color;
            c.a = visible ? alpha : 0f;
            worldStatusText.color = c;
            if (popupTimer <= 0f) worldStatusText.text = "";
        }
        else if (worldStatusText != null && !string.IsNullOrEmpty(worldStatusText.text))
        {
            worldStatusText.text = "";
        }
    }

    private void SpawnPixelBurst(Vector3 pos, Color color, int count)
    {
        if (SurvivalIndoorDoorPortal.IsPlayerIndoors || spWhitePixel == null) return;
        for (int i = 0; i < count; i++)
        {
            GameObject p = new GameObject("FarmFx");
            p.transform.position = pos + new Vector3(UnityEngine.Random.Range(-0.22f, 0.22f), UnityEngine.Random.Range(-0.08f, 0.14f), 0f);
            var sr = p.AddComponent<SpriteRenderer>();
            sr.sprite = spWhitePixel;
            sr.color = color;
            sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(pos.y) + 8;
            var mover = p.AddComponent<FarmMicroParticle>();
            mover.Init(new Vector2(UnityEngine.Random.Range(-0.9f, 0.9f), UnityEngine.Random.Range(1.2f, 2.3f)), 0.42f);
        }
    }

    private void HandleTapInspect()
    {
        if (PlayerHealth.IsPlayerDead) return;
        if (SurvivalBuildModeUI.Instance != null && SurvivalBuildModeUI.Instance.IsBuildModeActive) return;
        if (SurvivalStorageChestUI.Instance != null && SurvivalStorageChestUI.Instance.IsOpen) return;
        if (SurvivalBedUI.Instance != null && SurvivalBedUI.Instance.IsOpen) return;
        if (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) return;
        if (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen) return;
        if (SurvivalNpcDialogueUI.Instance != null && SurvivalNpcDialogueUI.Instance.IsOpen) return;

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
        Vector3 npcCenter = npcRoot.transform.position + new Vector3(0f, 0.65f, 0f);
        if (Vector2.Distance(wp, npcCenter) <= 1.15f)
        {
            // Nếu NPC đang ở trong nhà / cạnh Giường buổi tối -> mở hội thoại chuyển tiếp đi ngủ & bàn chuyện ngày mai!
            SurvivalBed bed = activeIndoorBed != null ? activeIndoorBed
                : (SurvivalHouseBuilder.Instance != null ? SurvivalHouseBuilder.Instance.FindBedForHouse(boundHouse) : null);
            if (bed != null && IsNpcBesideBed(bed))
            {
                OpenBedsideNightDialogue(bed);
            }
            else
            {
                OpenFarmerDialogue();
            }
        }
    }

    public bool IsNpcBesideBed(SurvivalBed bed)
    {
        if (bed == null || npcRoot == null || !npcRoot.activeInHierarchy) return false;
        if (state == FarmerState.SleepingIndoors || state == FarmerState.WalkIndoorToBed) return true;
        if (isNpcInsideHouse && Vector2.Distance(npcRoot.transform.position, bed.transform.position) <= 2.8f) return true;
        return false;
    }

    /// <summary>
    /// Hội thoại chuyển tiếp 2 chiều buổi tối cạnh Giường giữa Bạn và Lina:
    /// Nói qua nói lại về ngày hôm nay, kế hoạch ngày mai, đặt điểm hồi sinh và chọn đi ngủ cùng nhau tới Bình Minh!
    /// </summary>
    public void OpenBedsideNightDialogue(SurvivalBed bed)
    {
        var ui = SurvivalNpcDialogueUI.EnsureInstance();
        if (ui == null) return;
        if (SurvivalBedUI.Instance != null && SurvivalBedUI.Instance.IsOpen)
            SurvivalBedUI.Instance.Close();

        var player = FindAnyObjectByType<PlayerController>();
        if (player != null && npcRoot != null)
            facingLeft = player.transform.position.x < npcRoot.transform.position.x;

        string linaName = LocalizationManager.T("Lina - Nông Dân", "Lina - Farmer");
        string playerName = LocalizationManager.T("Bạn", "You");

        string opening = LocalizationManager.T(
            "Khuya rồi đấy... Ngoài kia trời tối om, gió lạnh lắm. Hôm nay bạn đi khám phá ngoài kia có mệt không?",
            "It's getting late... It's pitch dark and freezing outside. Are you tired from exploring today?");

        var turn1Choices = new List<NpcDialogueChoice>
        {
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Hơi mệt một chút, nhưng về tới nhà ấm áp hẳn ra.", "A bit tired, but coming home feels so warm."),
                badgeText = "+",
                badgeColor = new Color(0.96f, 0.80f, 0.34f, 1f),
                onSelected = () =>
                {
                    // Chuyển tiếp: Bạn nói -> chạm khung thoại -> Lina đáp -> mở lựa chọn kế hoạch ngày mai & đi ngủ!
                    ui.ShowTurn(playerName, GetFarmerPortraitRelax(),
                        LocalizationManager.T(
                            "\"Hơi mệt một chút, nhưng về tới nhà thấy ánh đèn ấm áp cùng bạn ở đây là đỡ mệt hẳn.\"",
                            "\"A little tired, but coming back to a warm home with you here makes it all better.\""),
                        BuildContinueOnlyChoice(ui, () =>
                        {
                            ui.ShowTurn(linaName, GetFarmerPortraitHappy(),
                                LocalizationManager.T(
                                    "Hehe, nghe bạn nói vậy mình vui lắm! Hôm nay mình cũng đã chăm vườn và cất nông sản vào rương gọn gàng rồi.\nThế ngày mai bạn tính làm gì tiếp nào?",
                                    "Hehe, that makes me so happy to hear! I finished tending the farm and storing crops in the chest too.\nWhat's your plan for tomorrow?"),
                                BuildBedsideTomorrowChoices(ui, bed, linaName, playerName));
                        }),
                        onContinueTap: () =>
                        {
                            ui.ShowTurn(linaName, GetFarmerPortraitHappy(),
                                LocalizationManager.T(
                                    "Hehe, nghe bạn nói vậy mình vui lắm! Hôm nay mình cũng đã chăm vườn và cất nông sản vào rương gọn gàng rồi.\nThế ngày mai bạn tính làm gì tiếp nào?",
                                    "Hehe, that makes me so happy to hear! I finished tending the farm and storing crops in the chest too.\nWhat's your plan for tomorrow?"),
                                BuildBedsideTomorrowChoices(ui, bed, linaName, playerName));
                        });
                }
            },
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Hôm nay thu gom được kha khá đồ. Mai làm gì tiếp?", "Gathered plenty today. What should we do tomorrow?"),
                badgeText = "?",
                badgeColor = new Color(0.48f, 0.78f, 0.96f, 1f),
                onSelected = () =>
                {
                    ui.ShowTurn(playerName, GetFarmerPortraitThinking(),
                        LocalizationManager.T(
                            "\"Hôm nay mình đi thu thập được kha khá tài nguyên rồi. Bạn thấy ngày mai chúng ta nên ưu tiên việc gì trước?\"",
                            "\"I gathered plenty of resources today. What do you think we should focus on tomorrow?\""),
                        BuildContinueOnlyChoice(ui, () =>
                        {
                            ui.ShowTurn(linaName, GetFarmerPortraitThinking(),
                                LocalizationManager.T(
                                    "Để mình xem nào... Mảnh ruộng Dâu Tây, Hành và Khoai Tây sáng mai sẽ lớn nhanh lắm.\nMình sẽ lo trọn việc đồng áng và cất vào rương, còn bạn cứ yên tâm đi thám hiểm hoặc nâng cấp nhà nhé!",
                                    "Let's see... Our Strawberries, Scallions, and Potatoes will grow fast at dawn.\nI'll handle all the farming and fill the chest, while you explore or upgrade our base!"),
                                BuildBedsideTomorrowChoices(ui, bed, linaName, playerName));
                        }),
                        onContinueTap: () =>
                        {
                            ui.ShowTurn(linaName, GetFarmerPortraitThinking(),
                                LocalizationManager.T(
                                    "Để mình xem nào... Mảnh ruộng Dâu Tây, Hành và Khoai Tây sáng mai sẽ lớn nhanh lắm.\nMình sẽ lo trọn việc đồng áng và cất vào rương, còn bạn cứ yên tâm đi thám hiểm hoặc nâng cấp nhà nhé!",
                                    "Let's see... Our Strawberries, Scallions, and Potatoes will grow fast at dawn.\nI'll handle all the farming and fill the chest, while you explore or upgrade our base!"),
                                BuildBedsideTomorrowChoices(ui, bed, linaName, playerName));
                        });
                }
            },
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Chúng ta đi ngủ luôn thôi, mai còn dậy sớm!", "Let's go to sleep now so we can wake up early!"),
                badgeText = "!",
                badgeColor = new Color(0.45f, 0.86f, 0.56f, 1f),
                onSelected = () => PlaySleepTogetherSequence(ui, bed, linaName, playerName)
            },
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Để mình đặt điểm hồi sinh tại giường này đã.", "Let me set my respawn point at this bed first."),
                badgeText = "*",
                badgeColor = new Color(0.84f, 0.72f, 0.44f, 1f),
                onSelected = () =>
                {
                    SurvivalBedUI.EnsureInstance()?.SetSpawnDirectly(bed);
                    ui.ShowTurn(linaName, GetFarmerPortraitHappy(),
                        LocalizationManager.T(
                            "Xong rồi nhé! Ngôi nhà này giờ là chốn về an toàn của bạn rồi. Bạn muốn nghỉ ngơi luôn hay trò chuyện thêm?",
                            "All set! This house is now your safe home base. Ready to sleep now or chat a bit more?"),
                        BuildBedsideTomorrowChoices(ui, bed, linaName, playerName));
                }
            }
        };

        ui.Open(linaName, GetFarmerPortraitRelax(), opening, turn1Choices);
    }

    private List<NpcDialogueChoice> BuildContinueOnlyChoice(SurvivalNpcDialogueUI ui, Action onNext)
    {
        return new List<NpcDialogueChoice>
        {
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Tiếp tục...", "Continue..."),
                badgeText = ">",
                badgeColor = new Color(0.96f, 0.84f, 0.46f, 1f),
                onSelected = onNext
            }
        };
    }

    private List<NpcDialogueChoice> BuildBedsideTomorrowChoices(SurvivalNpcDialogueUI ui, SurvivalBed bed, string linaName, string playerName)
    {
        return new List<NpcDialogueChoice>
        {
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Mai bạn cứ chăm vườn & cất đồ vào rương nhé!", "Keep tending the farm & filling the chest tomorrow!"),
                badgeText = "+",
                badgeColor = new Color(0.96f, 0.80f, 0.34f, 1f),
                onSelected = () =>
                {
                    isWorkingEnabled = true;
                    SurvivalWorldSaveManager.Instance?.SaveWorldState();
                    ui.ShowTurn(playerName, GetFarmerPortraitHappy(),
                        LocalizationManager.T(
                            "\"Sáng mai nhờ bạn tiếp tục chăm mảnh ruộng và cất nông sản vào rương nhé, mình sẽ đi săn thêm gỗ và đá!\"",
                            "\"Tomorrow please keep tending the field and storing the harvest — I'll gather more wood and stone!\""),
                        BuildContinueOnlyChoice(ui, () =>
                        {
                            ui.ShowTurn(linaName, GetFarmerPortraitHappy(),
                                LocalizationManager.T(
                                    "Nhất trí luôn! Hứa với bạn sáng mai mình sẽ dậy từ tinh mơ ra ruộng ngay. Giờ thì cả hai mình đi ngủ giữ sức nhé?",
                                    "Deal! I promise I'll head out to the field at the crack of dawn. Shall we both get some sleep now?"),
                                BuildFinalSleepChoices(ui, bed, linaName, playerName));
                        }),
                        onContinueTap: () =>
                        {
                            ui.ShowTurn(linaName, GetFarmerPortraitHappy(),
                                LocalizationManager.T(
                                    "Nhất trí luôn! Hứa với bạn sáng mai mình sẽ dậy từ tinh mơ ra ruộng ngay. Giờ thì cả hai mình đi ngủ giữ sức nhé?",
                                    "Deal! I promise I'll head out to the field at the crack of dawn. Shall we both get some sleep now?"),
                                BuildFinalSleepChoices(ui, bed, linaName, playerName));
                        });
                }
            },
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Mai cứ làm thong thả thôi, giữ sức khỏe nhé.", "Take it easy tomorrow and stay healthy."),
                badgeText = "-",
                badgeColor = new Color(0.45f, 0.86f, 0.56f, 1f),
                onSelected = () =>
                {
                    ui.ShowTurn(playerName, GetFarmerPortraitRelax(),
                        LocalizationManager.T(
                            "\"Mai bạn cứ làm từ từ thôi đừng cố quá sức, trời mùa này lạnh lắm đấy.\"",
                            "\"Take it slow tomorrow and don't overwork yourself — the weather can get pretty harsh.\""),
                        BuildContinueOnlyChoice(ui, () =>
                        {
                            ui.ShowTurn(linaName, GetFarmerPortraitRelax(),
                                LocalizationManager.T(
                                    "Cảm ơn bạn quan tâm mình nhé! Bạn cũng đừng thức khuya quá. Chúng ta đi ngủ thôi nào?",
                                    "Thank you for caring about me! You shouldn't stay up too late either. Ready to sleep now?"),
                                BuildFinalSleepChoices(ui, bed, linaName, playerName));
                        }),
                        onContinueTap: () =>
                        {
                            ui.ShowTurn(linaName, GetFarmerPortraitRelax(),
                                LocalizationManager.T(
                                    "Cảm ơn bạn quan tâm mình nhé! Bạn cũng đừng thức khuya quá. Chúng ta đi ngủ thôi nào?",
                                    "Thank you for caring about me! You shouldn't stay up too late either. Ready to sleep now?"),
                                BuildFinalSleepChoices(ui, bed, linaName, playerName));
                        });
                }
            },
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Thôi khuya rồi, cả hai mình đi ngủ thôi!", "It's late, let's both go to sleep now!"),
                badgeText = "!",
                badgeColor = new Color(0.48f, 0.78f, 0.96f, 1f),
                onSelected = () => PlaySleepTogetherSequence(ui, bed, linaName, playerName)
            },
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Chờ mình một lát nhé.", "Give me a moment first."),
                badgeText = "X",
                badgeColor = new Color(0.78f, 0.82f, 0.88f, 1f),
                onSelected = () => ui.Close()
            }
        };
    }

    private List<NpcDialogueChoice> BuildFinalSleepChoices(SurvivalNpcDialogueUI ui, SurvivalBed bed, string linaName, string playerName)
    {
        return new List<NpcDialogueChoice>
        {
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Đi ngủ cùng nhau thôi! (Đến Bình Minh)", "Let's sleep together! (Until Dawn)"),
                badgeText = "!",
                badgeColor = new Color(0.45f, 0.86f, 0.56f, 1f),
                onSelected = () => PlaySleepTogetherSequence(ui, bed, linaName, playerName)
            },
            new NpcDialogueChoice
            {
                label = LocalizationManager.T("Để mình kiểm tra rương đồ chút rồi ngủ sau.", "Let me check the chest first."),
                badgeText = "X",
                badgeColor = new Color(0.78f, 0.82f, 0.88f, 1f),
                onSelected = () => ui.Close()
            }
        };
    }

    private void PlaySleepTogetherSequence(SurvivalNpcDialogueUI ui, SurvivalBed bed, string linaName, string playerName)
    {
        Action triggerBothSleep = () =>
        {
            ui.Close();
            state = FarmerState.SleepingIndoors;
            sleepZzzTimer = 0.2f;
            ShowFloatingPopup("z Z");
            if (bed != null)
                SurvivalBedUI.EnsureInstance()?.TriggerSleepDirectly(bed);
        };

        ui.ShowTurn(linaName, GetFarmerPortraitRelax(),
            LocalizationManager.T(
                "Ừa, chúc bạn ngủ thật ngon nhé! Hẹn gặp lại bạn vào Bình Minh ngày mai...",
                "Alright, sweet dreams! See you at Dawn tomorrow..."),
            new List<NpcDialogueChoice>
            {
                new NpcDialogueChoice
                {
                    label = LocalizationManager.T("Chúc ngủ ngon, Lina! (Đi ngủ)", "Goodnight, Lina! (Sleep)"),
                    badgeText = "!",
                    badgeColor = new Color(0.96f, 0.80f, 0.34f, 1f),
                    onSelected = triggerBothSleep
                }
            },
            onContinueTap: triggerBothSleep);
    }

    private void OpenFarmerDialogue()
    {
        var ui = SurvivalNpcDialogueUI.EnsureInstance();
        if (ui == null) return;

        // Quay mặt về phía người chơi khi trò chuyện
        var player = FindAnyObjectByType<PlayerController>();
        if (player != null && npcRoot != null)
            facingLeft = player.transform.position.x < npcRoot.transform.position.x;

        string speaker = LocalizationManager.T("Lina - Nông Dân", "Lina - Farmer");
        string greeting;
        if (!isWorkingEnabled)
        {
            greeting = LocalizationManager.T(
                "Xin chào! Mình là Lina, mình vừa tìm thấy một bãi đất trống màu mỡ gần nhà bạn.\nBạn có muốn nhờ mình đào đất, trồng trọt rồi thu hoạch cất vào rương trong nhà giúp không?",
                "Hello! I'm Lina — I found a fertile open patch of land near your house.\nWould you like me to till, grow crops, and store the harvest in your house chest?");
        }
        else if (HasFinishedTodayQuota())
        {
            greeting = LocalizationManager.T(
                $"Chào bạn! Hôm nay mình đã thu hoạch xong cả mảnh ruộng ({harvestedPlotsToday}/{plots.Count} luống) và cất gọn vào rương trong nhà rồi.\nMai trời sáng mình sẽ bắt đầu vụ mới nhé!",
                $"Hi there! I've finished harvesting today's field ({harvestedPlotsToday}/{plots.Count} plots) and stored everything in your house chest.\nI'll start fresh at dawn tomorrow!");
        }
        else
        {
            greeting = LocalizationManager.T(
                $"Chào bạn! Mình đang chăm sóc 4 luống Dâu Tây, Hành Lá, Khoai Tây và Hành Tây đây.\nBạn cần mình giúp gì thêm không?",
                $"Hello! I'm busy tending our Strawberries, Scallions, Potatoes, and Onions.\nDo you need anything else?");
        }

        ui.Open(speaker, GetFarmerPortraitSprite(), greeting, BuildFarmerDialogueChoices(ui));
    }

    private List<NpcDialogueChoice> BuildFarmerDialogueChoices(SurvivalNpcDialogueUI ui)
    {
        var choices = new List<NpcDialogueChoice>(4);

        if (!isWorkingEnabled)
        {
            choices.Add(new NpcDialogueChoice
            {
                label = LocalizationManager.T("Nhờ bạn chăm vườn & cất vào rương giúp nhé!", "Please farm & store harvests in my chest!"),
                badgeText = "+",
                badgeColor = new Color(0.96f, 0.80f, 0.34f, 1f),
                responsePortrait = GetFarmerPortraitHappy(),
                onSelected = () =>
                {
                    isWorkingEnabled = true;
                    RefreshAllPlotVisuals();
                    if (state == FarmerState.RestingForDay && !HasFinishedTodayQuota())
                        state = FarmerState.Idle;
                    stateTimer = 0.25f;
                    SurvivalWorldSaveManager.Instance?.SaveWorldState();
                    ui.UpdateDialogue(
                        LocalizationManager.T(
                            "Được luôn! Mình sẽ dựng hàng rào gỗ quanh ruộng trước, rồi xới đất, gieo hạt, tưới nước và mang cất gọn vào rương trong nhà bạn.\nMỗi ngày mình sẽ làm và thu hoạch trọn vẹn 1 mảnh ruộng nhé!",
                            "You got it! I'll build the wooden fence first, then till, plant, water, and carry the ripe harvest right into your house chest.\nI'll complete one full field harvest every day!"),
                        BuildFarmerDialogueChoices(ui));
                }
            });
        }
        else
        {
            choices.Add(new NpcDialogueChoice
            {
                label = LocalizationManager.T("Hôm nay bạn tạm nghỉ tay một lát nhé!", "Take a break from farming for now!"),
                badgeText = "-",
                badgeColor = new Color(0.90f, 0.62f, 0.36f, 1f),
                responsePortrait = GetFarmerPortraitRelax(),
                onSelected = () =>
                {
                    isWorkingEnabled = false;
                    if (state == FarmerState.WalkToPlot || state == FarmerState.Digging || state == FarmerState.Planting || state == FarmerState.Watering)
                        state = FarmerState.Idle;
                    SurvivalWorldSaveManager.Instance?.SaveWorldState();
                    ui.UpdateDialogue(
                        LocalizationManager.T(
                            "Vâng, mình sẽ đứng nghỉ bên cổng vườn. Khi nào bạn muốn mình trồng tiếp cứ lại nói chuyện với mình nhé!",
                            "Sure thing! I'll rest by the garden gate. Just talk to me whenever you want me to farm again!"),
                        BuildFarmerDialogueChoices(ui));
                }
            });
        }

        choices.Add(new NpcDialogueChoice
        {
            label = LocalizationManager.T("Tình hình mảnh ruộng hôm nay thế nào rồi?", "How is today's farm progress?"),
            badgeText = "!",
            badgeColor = new Color(0.45f, 0.86f, 0.56f, 1f),
            responsePortrait = GetFarmerPortraitThinking(),
            onSelected = () =>
            {
                ui.UpdateDialogue(
                    LocalizationManager.T(
                        $"Hôm nay mình đã thu hoạch được {harvestedPlotsToday}/{plots.Count} luống (tổng cộng đã cất vào rương {totalHarvested} nông sản).\nTrời mưa sẽ giúp đất tự ẩm và cây lớn nhanh hơn nhiều đấy!",
                        $"Today's progress: {harvestedPlotsToday}/{plots.Count} plots harvested (total stored in chest: {totalHarvested} crops).\nNatural rain waters the soil and helps everything grow even faster!"),
                    BuildFarmerDialogueChoices(ui));
            }
        });

        choices.Add(new NpcDialogueChoice
        {
            label = LocalizationManager.T("Vùng đất này trồng được những cây gì?", "What crops grow well here?"),
            badgeText = "?",
            badgeColor = new Color(0.48f, 0.78f, 0.96f, 1f),
            responsePortrait = GetFarmerPortraitThinking(),
            onSelected = () =>
            {
                ui.UpdateDialogue(
                    LocalizationManager.T(
                        "Đất ở đây màu mỡ lắm! Mình trồng đủ 4 loại: Dâu Tây ngọt giúp hồi Tinh Thần, Khoai Tây chắc bụng, cùng Hành Lá và Hành Tây tươi.\nBạn cứ mở rương trong nhà để lấy ăn bất cứ lúc nào nhé!",
                        "The soil here is super fertile! I grow 4 crops: sweet Strawberries for Sanity, hearty Potatoes for Hunger, plus fresh Scallions and Onions.\nCheck your house chest anytime to grab them!"),
                    BuildFarmerDialogueChoices(ui));
            }
        });

        choices.Add(new NpcDialogueChoice
        {
            label = LocalizationManager.T("Tạm biệt nhé!", "Goodbye for now!"),
            badgeText = "X",
            badgeColor = new Color(0.78f, 0.82f, 0.88f, 1f),
            responsePortrait = GetFarmerPortraitRelax(),
            onSelected = () => ui.Close()
        });

        return choices;
    }

    // ─── SAVE / LOAD PERSISTENCE ────────────────────────────────────────────

    public FarmerSaveData ExportSaveData()
    {
        var data = new FarmerSaveData
        {
            hasGarden = boundHouse != null && plots.Count > 0,
            boundHouseOriginX = boundHouse != null ? boundHouse.originX : 0,
            boundHouseOriginY = boundHouse != null ? boundHouse.originY : 0,
            totalHarvested = totalHarvested,
            treeGrowth = treeGrowth,
            lastWorkDay = lastWorkDay,
            harvestedPlotsToday = harvestedPlotsToday,
            isWorkingEnabled = isWorkingEnabled,
            fenceBuilt = fenceBuilt,
            fenceBuiltCount = fenceBuiltCount
        };
        for (int i = 0; i < plots.Count; i++)
        {
            var p = plots[i];
            data.plots.Add(new FarmPlotSaveData
            {
                x = p.worldPos.x,
                y = p.worldPos.y,
                cropKind = (int)p.cropKind,
                stage = (int)p.stage,
                isWatered = p.isWatered,
                growth = p.growth,
                harvestedOnDay = p.harvestedOnDay
            });
        }
        return data;
    }

    public void ImportSaveData(FarmerSaveData data)
    {
        pendingSaveData = data;
        if (data != null)
        {
            totalHarvested = data.totalHarvested;
            treeGrowth = Mathf.Clamp01(data.treeGrowth > 0.01f ? data.treeGrowth : 0.35f);
            lastWorkDay = Mathf.Max(1, data.lastWorkDay);
            harvestedPlotsToday = Mathf.Max(0, data.harvestedPlotsToday);
            isWorkingEnabled = data.isWorkingEnabled;
            fenceBuilt = data.fenceBuilt;
            fenceBuiltCount = Mathf.Max(0, data.fenceBuiltCount);
        }
        houseScanTimer = 0f;
        EnsureBoundToPlayerHouse();
    }
}

/// <summary>Hạt bụi đất / giọt nước / hạt giống siêu nhẹ tự hủy (60 FPS Android).</summary>
public class FarmMicroParticle : MonoBehaviour
{
    private Vector2 vel;
    private float life;
    private float maxLife;
    private SpriteRenderer sr;

    public void Init(Vector2 velocity, float duration)
    {
        vel = velocity;
        life = duration;
        maxLife = duration;
        sr = GetComponent<SpriteRenderer>();
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        life -= dt;
        if (life <= 0f)
        {
            Destroy(gameObject);
            return;
        }
        vel.y -= 6.5f * dt;
        transform.position += (Vector3)(vel * dt);
        if (sr != null)
        {
            Color c = sr.color;
            c.a = Mathf.Clamp01(life / maxLife);
            sr.color = c;
        }
    }
}
