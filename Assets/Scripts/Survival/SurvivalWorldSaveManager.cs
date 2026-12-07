using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Lưu Thế Giới Sinh Tồn Riêng (Minecraft-style World Save)
/// - Tách biệt 100% khỏi chế độ Story (lưu tại Application.persistentDataPath/survival_world_save.json).
/// - Lưu: Ngày/Giờ, Vị trí Player, Cấp độ & EXP Sinh Tồn, Độ No, Toàn bộ Túi Đồ, Cấp Rèn, Lửa Trại đã dựng,
///   và Túi Đồ Rớt Tại Chỗ Chết (SurvivalDeathBag).
/// </summary>
public class SurvivalWorldSaveManager : MonoBehaviour
{
    public static SurvivalWorldSaveManager Instance { get; private set; }

    [Serializable]
    public class SurvivalWorldData
    {
        public bool hasSave = false;
        public int dayNumber = 1;
        public float timeOfDay = 0.28f;
        public float playerX = 0f;
        public float playerY = 0f;
        public float hunger = 100f;
        public int survivalLevel = 1;
        public int survivalExp = 0;
        public int weaponForgeLevel = 0;
        public int equippedToolId = -1;
        public int stoneToolDurability = 0;
        public int proRodDurability = 0;

        public int[] itemCounts = new int[16];
        public List<float> campfireX = new List<float>();
        public List<float> campfireY = new List<float>();
        public List<float> craftTableX = new List<float>();
        public List<float> craftTableY = new List<float>();

        // Túi đồ rớt khi chết (nếu người chơi chưa nhặt lại)
        public bool hasDeathBag = false;
        public float deathBagX = 0f;
        public float deathBagY = 0f;
        public int[] deathBagItems = new int[16];

        // Danh sách các cánh cửa/phong ấn đã giải đố mở khóa vĩnh viễn
        public List<string> unlockedDoorIds = new List<string>();

        // Tiến độ hệ thống Nhiệm Vụ Sinh Tồn (Hành Trình + Hằng Ngày)
        public SurvivalQuestSaveData quests = new SurvivalQuestSaveData();

        // Chỉ số sinh tồn nâng cao (Nhiệt Độ, Độ Ướt, Lý Trí) & độ dày tuyết mùa Đông
        public bool hasStatusData = false;
        public float bodyTemp = 36.5f;
        public float wetness = 0f;
        public float sanity = 100f;
        public float snowCoverage = -1f;

        // Hệ thống Xây Nhà Có Sẵn & Sửa Nhà (tương thích ngược: save cũ = danh sách rỗng)
        public List<SurvivalBuildPieceSave> buildPieces = new List<SurvivalBuildPieceSave>();
        public List<BuiltHouseSave> builtHouses = new List<BuiltHouseSave>();
        public bool hasBedSpawn = false;
        public int bedCellX = 0;
        public int bedCellY = 0;

        // NPC Nông Dân Tự Động & Vườn Cà Chua
        public FarmerSaveData farmer = new FarmerSaveData();
    }

    private static readonly HashSet<string> unlockedDoors = new HashSet<string>();

    public static bool IsDoorUnlocked(string doorId)
    {
        return !string.IsNullOrEmpty(doorId) && unlockedDoors.Contains(doorId);
    }

    public static void MarkDoorUnlocked(string doorId)
    {
        if (string.IsNullOrEmpty(doorId)) return;
        if (unlockedDoors.Add(doorId))
        {
            if (Instance != null) Instance.SaveWorldState();
        }
    }

    private static string SaveFilePath => Path.Combine(Application.persistentDataPath, "survival_world_save.json");
    private float autoSaveTimer = 15f;
    private bool pendingDebouncedSave = false;
    private float debounceSaveTimer = 0f;
    private readonly object fileWriteLock = new object();
    private SurvivalDeathBag activeDeathBag;

    public static SurvivalWorldSaveManager EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalWorldSaveManager>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalWorldSaveManager");
        Instance = go.AddComponent<SurvivalWorldSaveManager>();
        return Instance;
    }

    public static bool IsSurvivalScene()
    {
        string n = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        return !string.IsNullOrEmpty(n) && (n.Contains("Map4") || n.Contains("Crimson") || n.Contains("Survival"));
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    void Start()
    {
        if (IsSurvivalScene())
        {
            SurvivalBuildingGrid.EnsureInstance();
            SurvivalHouseBuilder.EnsureInstance();
            SurvivalBuildModeUI.EnsureInstance();
            SurvivalBloodMoonRaid.EnsureInstance();
            SurvivalWinterSnowSystem.EnsureInstance();
            SurvivalSunShadowSystem.EnsureInstance();
            SurvivalFarmerNPC.EnsureInstance();
        }
        LoadWorldState();
        SurvivalAntiWallStuckGuard.EnsureInstance();
    }

    void Update()
    {
        if (Time.timeScale <= 0.001f) return;
        float dt = Time.deltaTime;
        if (pendingDebouncedSave)
        {
            debounceSaveTimer -= dt;
            if (debounceSaveTimer <= 0f)
            {
                pendingDebouncedSave = false;
                WriteWorldState(asyncWrite: true);
            }
        }
        autoSaveTimer -= dt;
        if (autoSaveTimer <= 0f)
        {
            autoSaveTimer = 15f;
            WriteWorldState(asyncWrite: true);
        }
    }

    void OnApplicationPause(bool paused)
    {
        if (paused) FlushSaveImmediate();
    }

    void OnApplicationQuit()
    {
        FlushSaveImmediate();
    }

    void OnDestroy()
    {
        // KHÔNG gọi SaveWorldState() ở OnDestroy để tránh trường hợp Unity hủy SurvivalInventorySystem trước rồi ghi đè số 0!
        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// Lên lịch lưu thế giới (debounce 1.2s + ghi đĩa nền không chặn Main Thread -> 0ms khựng trên Android!).
    /// </summary>
    public void SaveWorldState()
    {
        if (!IsSurvivalScene()) return;
        pendingDebouncedSave = true;
        debounceSaveTimer = 1.2f;
    }

    public void FlushSaveImmediate()
    {
        pendingDebouncedSave = false;
        WriteWorldState(asyncWrite: false);
    }

    private void WriteWorldState(bool asyncWrite)
    {
        if (!IsSurvivalScene()) return;
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null) return; // Tuyệt đối không ghi đè khi Inventory chưa sẵn sàng hoặc đã bị hủy

        try
        {
            var data = new SurvivalWorldData { hasSave = true };

            if (SurvivalDayNightCycle.Instance != null)
            {
                data.dayNumber = SurvivalDayNightCycle.Instance.DayNumber;
                data.timeOfDay = SurvivalDayNightCycle.Instance.TimeOfDay;
            }
            data.snowCoverage = SurvivalWinterSnowSystem.SnowCoverage;

            data.hunger = inv.currentHunger;
            data.weaponForgeLevel = inv.WeaponForgeLevel;
            data.equippedToolId = inv.GetEquippedToolId();
            data.stoneToolDurability = inv.GetToolDurability(SurvivalItemType.StoneTool);
            data.proRodDurability = inv.GetToolDurability(SurvivalItemType.ProFishingRod);
            var types = (SurvivalItemType[])Enum.GetValues(typeof(SurvivalItemType));
            data.itemCounts = new int[types.Length];
            for (int i = 0; i < types.Length; i++)
                data.itemCounts[i] = inv.GetCount(types[i]);

            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
            {
                data.playerX = p.transform.position.x;
                data.playerY = p.transform.position.y;
            }

            if (PlayerLevelSystem.Instance != null)
            {
                data.survivalLevel = PlayerLevelSystem.Instance.CurrentLevel;
                data.survivalExp = PlayerLevelSystem.Instance.CurrentExp;
            }

            // Dùng danh sách tĩnh ActiveCampfires / ActiveTables thay vì FindObjectsByType toàn scene (0ms lag!)
            var campfires = SurvivalCampfire.ActiveCampfires;
            for (int i = 0; i < campfires.Count; i++)
            {
                var cf = campfires[i];
                if (cf == null) continue;
                data.campfireX.Add(cf.transform.position.x);
                data.campfireY.Add(cf.transform.position.y);
            }

            var tables = SurvivalCraftingTable.ActiveTables;
            for (int i = 0; i < tables.Count; i++)
            {
                var tb = tables[i];
                if (tb == null) continue;
                data.craftTableX.Add(tb.transform.position.x);
                data.craftTableY.Add(tb.transform.position.y);
            }

            if (activeDeathBag != null)
            {
                data.hasDeathBag = true;
                data.deathBagX = activeDeathBag.transform.position.x;
                data.deathBagY = activeDeathBag.transform.position.y;
                data.deathBagItems = activeDeathBag.ExportItemsArray();
            }

            foreach (string id in unlockedDoors)
            {
                if (!string.IsNullOrEmpty(id)) data.unlockedDoorIds.Add(id);
            }

            if (SurvivalQuestManager.Instance != null)
            {
                data.quests = SurvivalQuestManager.Instance.ExportState();
            }

            if (SurvivalStatusSystem.Instance != null)
            {
                data.hasStatusData = true;
                data.bodyTemp = SurvivalStatusSystem.Instance.BodyTemperature;
                data.wetness = SurvivalStatusSystem.Instance.Wetness;
                data.sanity = SurvivalStatusSystem.Instance.Sanity;
            }

            if (SurvivalBuildingGrid.Instance != null)
            {
                data.buildPieces = SurvivalBuildingGrid.Instance.ExportState();
                data.hasBedSpawn = SurvivalBuildingGrid.Instance.HasBedSpawn;
                data.bedCellX = SurvivalBuildingGrid.Instance.BedSpawnCell.x;
                data.bedCellY = SurvivalBuildingGrid.Instance.BedSpawnCell.y;
            }
            if (SurvivalHouseBuilder.Instance != null)
            {
                data.builtHouses = SurvivalHouseBuilder.Instance.ExportHouses();
            }
            if (SurvivalFarmerNPC.Instance != null)
            {
                data.farmer = SurvivalFarmerNPC.Instance.ExportSaveData();
            }

            string json = JsonUtility.ToJson(data, false);
            string targetPath = SaveFilePath;
            if (asyncWrite)
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        lock (fileWriteLock)
                        {
                            File.WriteAllText(targetPath, json);
                        }
                    }
                    catch { }
                });
            }
            else
            {
                lock (fileWriteLock)
                {
                    File.WriteAllText(targetPath, json);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SurvivalWorldSave] Không thể lưu thế giới: {ex.Message}");
        }
    }

    public void LoadWorldState()
    {
        if (!IsSurvivalScene() || !File.Exists(SaveFilePath)) return;

        try
        {
            string json = File.ReadAllText(SaveFilePath);
            var data = JsonUtility.FromJson<SurvivalWorldData>(json);
            if (data == null || !data.hasSave) return;

            if (SurvivalDayNightCycle.Instance != null)
            {
                SurvivalDayNightCycle.Instance.RestoreTime(data.dayNumber, data.timeOfDay);
            }
            SurvivalWinterSnowSystem.EnsureInstance()?.RestoreSnowCoverage(data.snowCoverage, data.dayNumber, data.timeOfDay);

            SurvivalQuestManager.EnsureInstance()?.ImportState(data.quests);
            if (data.hasStatusData)
            {
                SurvivalStatusSystem.EnsureInstance()?.RestoreState(data.bodyTemp, data.wetness, data.sanity);
            }

            var inv = SurvivalInventorySystem.EnsureInstance();
            if (inv != null)
            {
                inv.RestoreInventoryState(data.itemCounts, data.hunger, data.weaponForgeLevel);
                inv.RestoreToolState(data.equippedToolId, data.stoneToolDurability, data.proRodDurability);
            }

            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null && (Mathf.Abs(data.playerX) > 0.01f || Mathf.Abs(data.playerY) > 0.01f))
            {
                p.transform.position = new Vector3(data.playerX, data.playerY, p.transform.position.z);
            }

            if (PlayerLevelSystem.Instance != null && data.survivalLevel > 1)
            {
                PlayerLevelSystem.Instance.RestoreSurvivalLevel(data.survivalLevel, data.survivalExp);
            }

            if (data.campfireX != null && data.campfireY != null)
            {
                int count = Mathf.Min(data.campfireX.Count, data.campfireY.Count);
                for (int i = 0; i < count; i++)
                {
                    SurvivalCampfire.SpawnAt(new Vector3(data.campfireX[i], data.campfireY[i], 0f));
                }
            }

            if (data.craftTableX != null && data.craftTableY != null)
            {
                int count = Mathf.Min(data.craftTableX.Count, data.craftTableY.Count);
                for (int i = 0; i < count; i++)
                {
                    SurvivalCraftingTable.SpawnAt(new Vector3(data.craftTableX[i], data.craftTableY[i], 0f));
                }
            }

            unlockedDoors.Clear();
            if (data.unlockedDoorIds != null)
            {
                for (int i = 0; i < data.unlockedDoorIds.Count; i++)
                {
                    if (!string.IsNullOrEmpty(data.unlockedDoorIds[i]))
                        unlockedDoors.Add(data.unlockedDoorIds[i]);
                }
            }

            if (data.hasDeathBag && data.deathBagItems != null)
            {
                SpawnDeathBag(new Vector3(data.deathBagX, data.deathBagY, 0f), data.deathBagItems);
            }

            if (data.buildPieces != null && data.buildPieces.Count > 0)
            {
                SurvivalBuildingGrid.EnsureInstance()?.ImportState(
                    data.buildPieces, data.hasBedSpawn, data.bedCellX, data.bedCellY);
            }
            if (data.builtHouses != null && data.builtHouses.Count > 0)
            {
                SurvivalHouseBuilder.EnsureInstance()?.ImportHouses(data.builtHouses);

                // Nếu Player đang ở trong Phòng Nội Thất của nhà mình lúc thoát game -> khóa trạng thái Indoor NGAY LẬP TỨC (trước LateUpdate) để không bị đẩy ra ngoài!
                if (p != null && SurvivalHouseInteriorRoom.TryFindRoomContaining(p.transform.position, out var loadedRoom))
                {
                    SurvivalIndoorDoorPortal.EnterPlayerHouseInteriorImmediate(
                        p.transform.position, loadedRoom.BoundsMin, loadedRoom.BoundsMax);
                }
            }
            if (data.farmer != null && data.farmer.hasGarden)
            {
                SurvivalFarmerNPC.EnsureInstance()?.ImportSaveData(data.farmer);
            }

            Debug.Log($"<color=#34D399>[SURVIVAL WORLD]</color> Đã tải lại thế giới Sinh Tồn (Ngày {data.dayNumber}, Cấp {data.survivalLevel}, {data.campfireX.Count} lửa trại)!");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SurvivalWorldSave] Lỗi tải thế giới: {ex.Message}");
        }
    }

    /// <summary>
    /// Xử lý tử trận riêng cho Chế Độ Sinh Tồn:
    /// - Rớt toàn bộ đồ vào Túi Đồ tại vị trí chết (chạy lại nhặt sẽ lấy lại 100% đồ).
    /// - Reset Cấp độ về 1 (phải cày cấp lại từ đầu).
    /// - Hồi sinh ngay tại điểm xuất phát trong thế giới hiện tại.
    /// </summary>
    public void HandleSurvivalPlayerDeath(PlayerHealth playerHealth)
    {
        if (!IsSurvivalScene() || playerHealth == null) return;

        // Phát nhạc Death.mp3 riêng cho Chế Độ Sinh Tồn
        SoundManager.Instance?.PlaySurvivalDeathMusic();

        Vector3 deathPos = playerHealth.transform.position;
        var inv = SurvivalInventorySystem.EnsureInstance();

        // 1. Lấy toàn bộ đồ đang có rớt vào Túi Đồ tại chỗ chết
        int[] droppedItems = inv.ExtractAllItemsForDeathBag();
        bool anyItem = false;
        for (int i = 0; i < droppedItems.Length; i++) if (droppedItems[i] > 0) { anyItem = true; break; }
        if (anyItem)
        {
            SpawnDeathBag(deathPos, droppedItems);
        }

        // 2. Reset Cấp độ về Cấp 1 (cày cấp lại từ đầu)
        if (PlayerLevelSystem.Instance != null)
        {
            PlayerLevelSystem.Instance.ResetSurvivalLevelToOne();
        }

        // 3. Hồi sinh tại Giường (nếu đã đặt điểm hồi sinh trong phòng kín) hoặc điểm xuất phát + khôi phục Camera ngoài trời!
        Vector3 spawnPos = Vector3.zero;
        if (SurvivalBuildingGrid.Instance != null && SurvivalBuildingGrid.Instance.TryGetBedSpawn(out Vector3 bedPos))
        {
            spawnPos = SurvivalIndoorDoorPortal.FindSafeTeleportLanding(bedPos);
        }
        playerHealth.RespawnInSurvivalWorld(spawnPos);
        SurvivalIndoorDoorPortal.ForceRestoreOutdoorCamera(spawnPos);
        inv.ResetHungerFull();
        SurvivalStatusSystem.Instance?.ResetOnRespawn();

        inv.ShowToast(anyItem
            ? LocalizationManager.T(
                "BẠN ĐÃ TỬ TRẬN! Cấp về 1 — Hãy quay lại chỗ chết nhặt lại TÚI ĐỒ!",
                "YOU DIED! Level reset to 1 — Return to recover your DEATH BAG!")
            : LocalizationManager.T(
                "BẠN ĐÃ TỬ TRẬN! Cấp độ đã đặt lại về 1.",
                "YOU DIED! Level reset to 1."));

        SaveWorldState();
    }

    private void SpawnDeathBag(Vector3 pos, int[] items)
    {
        if (activeDeathBag != null) Destroy(activeDeathBag.gameObject);
        activeDeathBag = SurvivalDeathBag.SpawnAt(pos, items, () =>
        {
            activeDeathBag = null;
            SaveWorldState();
        });
    }
}

/// <summary>
/// Túi Đồ rớt tại vị trí Player tử trận trong Chế Độ Sinh Tồn.
/// Khi Player chạy lại chạm vào -> thu hồi 100% toàn bộ đồ đã rơi!
/// </summary>
public class SurvivalDeathBag : MonoBehaviour
{
    private int[] storedItems;
    private Action onCollected;
    private Transform cachedPlayer;
    private float bobTimer;
    private Vector3 basePos;

    public static SurvivalDeathBag SpawnAt(Vector3 pos, int[] items, Action onPickedUp)
    {
        GameObject go = new GameObject("SurvivalDeathBag");
        go.transform.position = pos;

        var bag = go.AddComponent<SurvivalDeathBag>();
        bag.storedItems = items != null ? (int[])items.Clone() : new int[8];
        bag.onCollected = onPickedUp;
        bag.basePos = pos;
        bag.BuildVisual();
        return bag;
    }

    public int[] ExportItemsArray() => storedItems != null ? (int[])storedItems.Clone() : new int[8];

    private void BuildVisual()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        Material mat = sh != null ? new Material(sh) : null;

        // Quầng sáng vàng nổi bật giúp dễ tìm lại túi
        GameObject glow = new GameObject("BagGlow");
        glow.transform.SetParent(transform, false);
        var gSr = glow.AddComponent<SpriteRenderer>();
        gSr.sprite = ProceduralSpriteUtility.GetSoftCircleSprite();
        if (mat != null) gSr.material = mat;
        gSr.color = new Color(1f, 0.85f, 0.25f, 0.45f);
        gSr.sortingOrder = 5180;
        glow.transform.localScale = new Vector3(2.2f, 2.2f, 1f);

        // Sprite chiếc túi thật
        var sr = gameObject.AddComponent<SpriteRenderer>();
        Sprite bagSp = Resources.Load<Sprite>("Survival/icon_bag");
        if (bagSp == null)
        {
            Texture2D tex = Resources.Load<Texture2D>("Survival/icon_bag");
            if (tex != null)
            {
                tex.filterMode = FilterMode.Point;
                bagSp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 16f);
            }
        }
        sr.sprite = bagSp ?? SurvivalInventorySystem.GetItemSprite(SurvivalItemType.Wood);
        if (mat != null) sr.material = mat;
        sr.sortingOrder = 5200;
        transform.localScale = new Vector3(1.1f, 1.1f, 1f);
    }

    void Update()
    {
        bobTimer += Time.deltaTime * 3.5f;
        transform.position = basePos + new Vector3(0f, Mathf.Sin(bobTimer) * 0.12f, 0f);

        if (cachedPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayer = p.transform;
            else return;
        }

        if (Vector2.Distance(transform.position, cachedPlayer.position) <= 1.6f)
        {
            var inv = SurvivalInventorySystem.EnsureInstance();
            var types = (SurvivalItemType[])Enum.GetValues(typeof(SurvivalItemType));
            int total = 0;
            for (int i = 0; i < types.Length && i < storedItems.Length; i++)
            {
                if (storedItems[i] > 0)
                {
                    inv.AddItemSilent(types[i], storedItems[i]);
                    total += storedItems[i];
                }
            }
            inv.ShowToast(LocalizationManager.T(
                $"ĐÃ NHẶT LẠI TÚI ĐỒ (+{total} vật phẩm)!",
                $"DEATH BAG RECOVERED (+{total} items)!"));
            onCollected?.Invoke();
            Destroy(gameObject);
        }
    }
}
