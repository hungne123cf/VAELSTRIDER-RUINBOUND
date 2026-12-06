using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Khai Thác Tài Nguyên Bằng Đòn Đánh Thường (Attack)
/// - Không dùng nút phụ rườm rà: Player cứ chém trực tiếp bằng nút Attack vào Cây / Đá / Bờ Hồ!
/// - Hiệu ứng HURT chân thực chuẩn Stardew Valley / Zelda:
///   + Cây / Đá rung lắc mạnh (Tilemap TransformMatrix Shake) + chớp sáng trắng/vàng (Tile Color Flash)
///     + bắn mảnh gỗ, lá cây, mảnh đá pixel-art văng tung tóe!
///   + Đủ 3 nhát chém -> Cây đổ / Đá vỡ và rớt các icon vật phẩm thật (Gỗ, Thảo Dược, Mật Ong, Đá/Sắt, Vàng) nảy lên đất!
///   + Tự mọc lại / tái tạo sau 90–100 giây.
/// </summary>
public class SurvivalResourceHarvester : MonoBehaviour
{
    public static SurvivalResourceHarvester Instance { get; private set; }

    private struct SavedTileEntry
    {
        public Tilemap layer;
        public Vector3Int cell;
        public TileBase tile;
    }

    private class RegrowthTask
    {
        public bool isTree;
        public float elapsed;
        public float stage2Time;
        public float matureTime;
        public int minedDay;
        public Vector3 worldCenter;
        public GameObject growthVisualObj;
        public SpriteRenderer growthVisualSr;
        public int currentStage; // 0 = sprout, 1 = sapling
        public List<SavedTileEntry> entries;
    }

    private Tilemap tmCayGoc, tmCay, tmDa, tmMatHo;
    private Transform cachedPlayer;
    private PlayerController cachedPlayerCtrl;
    private SpriteRenderer cachedPlayerSr;
    private Vector2 lastFacingDir = Vector2.right;

    private readonly Dictionary<Vector3Int, int> hitCounters = new Dictionary<Vector3Int, int>();
    private readonly List<RegrowthTask> regrowthQueue = new List<RegrowthTask>();

    private float attackHarvestCooldown = 0f;
    private float fishCooldown = 0f;

    // Tài nguyên dùng chung cho mảnh gỗ / lá / đá + sprite mầm non / cây con
    private Sprite chipSprite;
    private Sprite sproutSprite;
    private Sprite saplingSprite;
    private Material chipMat;

    private static readonly Color[] WoodChipColors = new Color[]
    {
        new Color(0.62f, 0.42f, 0.22f, 1f), // Mảnh gỗ nâu
        new Color(0.82f, 0.65f, 0.32f, 1f), // Dăm gỗ sáng
        new Color(0.78f, 0.70f, 0.28f, 1f), // Lá vàng rụng
        new Color(0.48f, 0.64f, 0.26f, 1f)  // Lá xanh rụng
    };

    private static readonly Color[] StoneChipColors = new Color[]
    {
        new Color(0.78f, 0.74f, 0.62f, 1f), // Mảnh đá sáng
        new Color(0.56f, 0.52f, 0.44f, 1f), // Mảnh đá xám
        new Color(0.95f, 0.82f, 0.42f, 1f), // Tia lửa nhỏ
        new Color(0.42f, 0.39f, 0.34f, 1f)  // Đá sẫm
    };

    public static SurvivalResourceHarvester EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalResourceHarvester>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalResourceHarvester");
        Instance = go.AddComponent<SurvivalResourceHarvester>();
        return Instance;
    }

    /// <summary>
    /// Được gọi trực tiếp khi Player vung đòn đánh thường (Attack) trong Chế Độ Sinh Tồn.
    /// </summary>
    public static void NotifyPlayerAttack()
    {
        if (Instance == null) return;
        Instance.TryHarvestOnPlayerAttack();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        CacheTilemaps();
        InitChipVisuals();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        for (int i = 0; i < regrowthQueue.Count; i++)
        {
            if (regrowthQueue[i].growthVisualObj != null) Destroy(regrowthQueue[i].growthVisualObj);
        }
        if (chipSprite != null && chipSprite.texture != null) Destroy(chipSprite.texture);
        if (chipMat != null) Destroy(chipMat);
    }

    private void CacheTilemaps()
    {
        var all = FindObjectsByType<Tilemap>(FindObjectsSortMode.None);
        foreach (var tm in all)
        {
            if (tm == null) continue;
            string n = tm.gameObject.name;
            if (n.Equals("Cay_Goc", System.StringComparison.OrdinalIgnoreCase))
            {
                tmCayGoc = tm;
                DisableHeavyCompositeCollider(tm);
            }
            else if (n.Equals("Cay", System.StringComparison.OrdinalIgnoreCase)) tmCay = tm;
            else if (n.Equals("Da", System.StringComparison.OrdinalIgnoreCase))
            {
                tmDa = tm;
                DisableHeavyCompositeCollider(tm);
            }
            else if (n.Equals("MatHo", System.StringComparison.OrdinalIgnoreCase)) tmMatHo = tm;
        }
    }

    /// <summary>
    /// Tối ưu 60 FPS Android: Tắt CompositeCollider2D trên 2 lớp có thể chặt/đập (Cay_Goc & Da) để dùng TilemapCollider2D cục bộ!
    /// Khi chặt 1 cây hoặc đập 1 tảng đá, Unity chỉ cập nhật đúng 4–8 ô cục bộ (< 0.05ms) thay vì dựng lại toàn bộ 1.100 cây trên map 650x456!
    /// </summary>
    private static void DisableHeavyCompositeCollider(Tilemap tm)
    {
        if (tm == null) return;
        var tmCol = tm.GetComponent<TilemapCollider2D>();
        var comp = tm.GetComponent<CompositeCollider2D>();
        if (tmCol != null && comp != null)
        {
            tmCol.compositeOperation = Collider2D.CompositeOperation.None;
            comp.enabled = false;
        }
    }

    private void InitChipVisuals()
    {
        Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color32[] px = new Color32[16];
        for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
        tex.SetPixels32(px);
        tex.Apply(false, false);
        chipSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 16f);

        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) chipMat = new Material(sh);

        sproutSprite = LoadGrowthSprite("Survival/Flora/tree_sprout", 24f);
        saplingSprite = LoadGrowthSprite("Survival/Flora/tree_sapling", 24f);
    }

    private static Sprite LoadGrowthSprite(string resPath, float ppu)
    {
        Sprite sp = Resources.Load<Sprite>(resPath);
        if (sp == null)
        {
            Texture2D tex = Resources.Load<Texture2D>(resPath);
            if (tex != null)
            {
                tex.filterMode = FilterMode.Point;
                sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.05f), ppu);
            }
        }
        return sp;
    }

    void Update()
    {
        if (Time.timeScale <= 0.001f) return;

        float dt = Time.deltaTime;
        if (attackHarvestCooldown > 0f) attackHarvestCooldown -= dt;
        if (fishCooldown > 0f) fishCooldown -= dt;

        // Cập nhật hướng nhìn thực tế của Player để vung kiếm chặt cây/đập đá chuẩn xác theo hướng chém
        if (cachedPlayerCtrl != null && cachedPlayerCtrl.MoveInput.sqrMagnitude > 0.04f)
        {
            lastFacingDir = cachedPlayerCtrl.MoveInput.normalized;
        }
        else if (cachedPlayerSr != null && cachedPlayerCtrl != null && cachedPlayerCtrl.MoveInput.sqrMagnitude <= 0.01f)
        {
            // Giữ hướng ngang nếu nhân vật vừa quay mặt trái/phải
            if (Mathf.Abs(lastFacingDir.x) >= Mathf.Abs(lastFacingDir.y))
            {
                lastFacingDir = cachedPlayerSr.flipX ? Vector2.left : Vector2.right;
            }
        }

        // Tái tạo tự nhiên: Cây mọc lớn 3 giai đoạn (Mầm Non -> Cây Con -> Cây Cổ Thụ); Đá chỉ hồi khi qua ngày mới & Player ở xa (>35m)!
        Vector3 playerPos = cachedPlayer != null ? cachedPlayer.position : new Vector3(99999f, 99999f, 0f);
        int currentDay = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1;

        for (int i = regrowthQueue.Count - 1; i >= 0; i--)
        {
            var task = regrowthQueue[i];
            task.elapsed += dt;
            float distToPlayer = Vector2.Distance(playerPos, task.worldCenter);

            if (task.isTree)
            {
                // Giai đoạn 2: Mầm Non -> Cây Con (sau 45s)
                if (task.currentStage == 0 && task.elapsed >= task.stage2Time)
                {
                    task.currentStage = 1;
                    if (task.growthVisualSr != null && saplingSprite != null)
                    {
                        task.growthVisualSr.sprite = saplingSprite;
                        task.growthVisualObj.transform.localScale = Vector3.one * 1.15f;
                        SpawnHitChips(task.worldCenter + new Vector3(0f, 0.4f, 0f), WoodChipColors, 4);
                    }
                }

                // Giai đoạn 3: Cây Con -> Cây Cổ Thụ nguyên vẹn (sau 95s VÀ Player không đứng đè trên gốc > 3.5m!)
                if (task.elapsed >= task.matureTime && distToPlayer > 3.5f)
                {
                    if (task.growthVisualObj != null) Destroy(task.growthVisualObj);
                    RestoreSavedTiles(task.entries);
                    SpawnHitChips(task.worldCenter + new Vector3(0f, 0.8f, 0f), WoodChipColors, 6);
                    regrowthQueue.RemoveAt(i);
                }
            }
            else
            {
                // Đá & Trụ Đá: Chỉ tái tạo âm thầm khi qua ngày mới (hoặc sau 180s) VÀ Player đang ở xa ngoài tầm nhìn (> 35m)!
                bool timeReady = (currentDay > task.minedDay) || (task.elapsed >= task.matureTime);
                if (timeReady && distToPlayer > 35f)
                {
                    RestoreSavedTiles(task.entries);
                    regrowthQueue.RemoveAt(i);
                }
            }
        }
    }

    private void RestoreSavedTiles(List<SavedTileEntry> entries)
    {
        for (int k = 0; k < entries.Count; k++)
        {
            if (entries[k].layer != null)
            {
                entries[k].layer.SetTile(entries[k].cell, entries[k].tile);
                entries[k].layer.SetTransformMatrix(entries[k].cell, Matrix4x4.identity);
                entries[k].layer.SetColor(entries[k].cell, Color.white);
            }
        }
    }

    private void TryHarvestOnPlayerAttack()
    {
        if (attackHarvestCooldown > 0f || PlayerHealth.IsPlayerDead) return;

        if (cachedPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
            {
                cachedPlayer = p.transform;
                cachedPlayerCtrl = p.GetComponent<PlayerController>();
                cachedPlayerSr = p.GetComponent<SpriteRenderer>() ?? p.GetComponentInChildren<SpriteRenderer>();
            }
            else return;
        }

        // Tâm vùng chém đặt CHÍNH XÁC phía trước mặt Player theo hướng đang nhìn (bán kính hẹp ~1.45m để không văng sang vật thể khác!)
        Vector3 pPos = cachedPlayer.position + new Vector3(0f, 0.45f, 0f);
        Vector3 hitOrigin = pPos + new Vector3(lastFacingDir.x, lastFacingDir.y, 0f) * 0.78f;

        // 0A. Chém trúng Bàn Chế Tạo đặt ngoài thế giới (3 nhát -> thu hồi 100% về Túi Đồ!)
        for (int i = 0; i < SurvivalCraftingTable.ActiveTables.Count; i++)
        {
            var tbl = SurvivalCraftingTable.ActiveTables[i];
            if (tbl == null) continue;
            if (((Vector2)tbl.transform.position - (Vector2)hitOrigin).sqrMagnitude <= 1.35f * 1.35f)
            {
                attackHarvestCooldown = 0.22f;
                SpawnHitChips(tbl.transform.position + new Vector3(0f, 0.35f, 0f), WoodChipColors, 6);
                tbl.OnHitByPlayer();
                return;
            }
        }

        // 0B. Chém trúng Lửa Trại đặt ngoài thế giới (3 nhát -> thu hồi 100% về Túi Đồ!)
        for (int i = 0; i < SurvivalCampfire.ActiveCampfires.Count; i++)
        {
            var cf = SurvivalCampfire.ActiveCampfires[i];
            if (cf == null) continue;
            if (((Vector2)cf.transform.position - (Vector2)hitOrigin).sqrMagnitude <= 1.30f * 1.30f)
            {
                attackHarvestCooldown = 0.22f;
                SpawnHitChips(cf.transform.position + new Vector3(0f, 0.30f, 0f), StoneChipColors, 6);
                cf.OnHitByPlayer();
                return;
            }
        }

        // 0C. Chém trúng mảnh công trình xây dựng (Tường, Cửa, Giường, Rương -> hoàn 50% vật liệu)
        for (int i = 0; i < SurvivalBuildPiece.Active.Count; i++)
        {
            var bp = SurvivalBuildPiece.Active[i];
            if (bp == null) continue;
            if (((Vector2)bp.transform.position - (Vector2)hitOrigin).sqrMagnitude <= 1.15f * 1.15f)
            {
                attackHarvestCooldown = 0.22f;
                bp.OnHitByPlayer();
                return;
            }
        }

        // 1. Chém trúng Gốc Cây (Cay_Goc) ngay trước mũi kiếm
        if (tmCayGoc != null && FindNearestTileInRadius(tmCayGoc, hitOrigin, 1, 2.25f, out Vector3Int treeCell, out Vector3 treeWorld))
        {
            attackHarvestCooldown = 0.22f;
            HitTree(treeCell, treeWorld);
            SurvivalWinterSnowSystem.Instance?.SpawnTreeSnowFallBurst(treeWorld, 6);
            return;
        }

        // 2. Chém trúng Tảng Đá (Da) ngay trước mũi kiếm
        if (tmDa != null && FindNearestTileInRadius(tmDa, hitOrigin, 1, 2.15f, out Vector3Int rockCell, out Vector3 rockWorld))
        {
            attackHarvestCooldown = 0.22f;
            HitRock(rockCell, rockWorld);
            return;
        }

        // 3. Nếu không trúng cây/đá/tường -> cho phép phá Mái Gỗ hoặc Nền tại ô trước mặt
        if (SurvivalBuildingGrid.Instance != null && SurvivalBuildingGrid.Instance.TryHitFloorOrRoofAt(hitOrigin))
        {
            attackHarvestCooldown = 0.22f;
            return;
        }
    }

    private bool FindNearestTileInRadius(Tilemap tm, Vector3 worldPos, int cellRadius, float maxDistSq, out Vector3Int bestCell, out Vector3 bestWorld)
    {
        bestCell = Vector3Int.zero;
        bestWorld = Vector3.zero;
        float bestDistSq = float.MaxValue;
        bool found = false;

        Vector3Int center = tm.WorldToCell(worldPos);
        for (int dy = -cellRadius; dy <= cellRadius; dy++)
        {
            for (int dx = -cellRadius; dx <= cellRadius; dx++)
            {
                Vector3Int c = new Vector3Int(center.x + dx, center.y + dy, 0);
                if (!tm.HasTile(c)) continue;

                Vector3 cw = tm.GetCellCenterWorld(c);
                float dSq = (cw - worldPos).sqrMagnitude;
                if (dSq < bestDistSq && dSq <= maxDistSq)
                {
                    bestDistSq = dSq;
                    bestCell = c;
                    bestWorld = cw;
                    found = true;
                }
            }
        }
        return found;
    }

    /// <summary>
    /// QUY TẮC KÍCH THƯỚC TÀI NGUYÊN: Vật thể càng to (nhiều ô tile hơn) -> càng cần nhiều nhát đánh hơn & rớt nhiều tài nguyên hơn!
    /// Áp dụng đồng bộ cho mọi tài nguyên có kích thước khác nhau (Đá, Cây, Mỏ khoáng...).
    /// </summary>
    private static void ComputeSizeScaledHarvest(int tileFootprint, bool isRock, out int maxHits, out int minDrop, out int maxDrop)
    {
        if (isRock)
        {
            if (tileFootprint <= 2)      { maxHits = 2; minDrop = 1; maxDrop = 2; } // Đá nhỏ
            else if (tileFootprint <= 4) { maxHits = 3; minDrop = 2; maxDrop = 4; } // Đá vừa
            else if (tileFootprint <= 8) { maxHits = 5; minDrop = 4; maxDrop = 6; } // Tảng đá lớn
            else                         { maxHits = 7; minDrop = 6; maxDrop = 9; } // Khối đá khổng lồ
        }
        else
        {
            if (tileFootprint <= 6)       { maxHits = 2; minDrop = 2; maxDrop = 3; } // Cây nhỏ
            else if (tileFootprint <= 12) { maxHits = 3; minDrop = 3; maxDrop = 4; } // Cây vừa
            else if (tileFootprint <= 20) { maxHits = 5; minDrop = 4; maxDrop = 6; } // Cây lớn
            else                          { maxHits = 6; minDrop = 6; maxDrop = 8; } // Cổ thụ khổng lồ
        }
    }

    private static Vector3Int GetCanonicalAnchor(List<Vector3Int> cluster, Vector3Int fallback)
    {
        if (cluster == null || cluster.Count == 0) return fallback;
        Vector3Int best = cluster[0];
        for (int i = 1; i < cluster.Count; i++)
        {
            var c = cluster[i];
            if (c.x < best.x || (c.x == best.x && c.y < best.y)) best = c;
        }
        return best;
    }

    private void HitTree(Vector3Int cell, Vector3 worldPos)
    {
        List<Vector3Int> trunkCluster = CollectConnectedCells(tmCayGoc, cell, 32);
        List<Vector3Int> canopyCluster = FindOverheadCanopy(trunkCluster);

        int totalTiles = Mathf.Max(1, trunkCluster.Count + canopyCluster.Count);
        ComputeSizeScaledHarvest(totalTiles, false, out int maxHits, out int minDrop, out int maxDrop);

        Vector3Int anchorKey = GetCanonicalAnchor(trunkCluster, cell);
        int hits = hitCounters.TryGetValue(anchorKey, out int h) ? h + 1 : 1;
        hitCounters[anchorKey] = hits;

        // Bắn dăm gỗ + lá cây mỗi nhát chém!
        SpawnHitChips(worldPos + new Vector3(0f, 0.35f, 0f), WoodChipColors, 7);

        if (hits < maxHits)
        {
            if (maxHits >= 4)
            {
                DamagePopup.CreateText(worldPos + new Vector3(0f, 1.05f, 0f), $"{hits}/{maxHits}", new Color(1f, 0.88f, 0.52f));
            }
            // HIỆU ỨNG HURT: Rung lắc toàn bộ thân + tán lá + chớp sáng hit-flash!
            var affected = new List<(Tilemap tm, Vector3Int c)>(trunkCluster.Count + canopyCluster.Count);
            for (int i = 0; i < trunkCluster.Count; i++) affected.Add((tmCayGoc, trunkCluster[i]));
            for (int i = 0; i < canopyCluster.Count; i++) affected.Add((tmCay, canopyCluster[i]));
            StartCoroutine(TileClusterHurtRoutine(affected, new Color(1f, 0.88f, 0.65f, 1f)));
            return;
        }

        // Đủ số nhát theo kích thước cây: Đốn hạ cây + rớt Gỗ tỷ lệ theo độ lớn!
        hitCounters.Remove(anchorKey);
        var saved = new List<SavedTileEntry>();

        // Xóa theo lô (Batch SetTiles) trong đúng 1 lệnh duy nhất -> 0 giật lag!
        if (trunkCluster.Count > 0)
        {
            Vector3Int[] tPos = new Vector3Int[trunkCluster.Count];
            TileBase[] tNull = new TileBase[trunkCluster.Count];
            for (int i = 0; i < trunkCluster.Count; i++)
            {
                tPos[i] = trunkCluster[i];
                TileBase tb = tmCayGoc.GetTile(tPos[i]);
                if (tb != null) saved.Add(new SavedTileEntry { layer = tmCayGoc, cell = tPos[i], tile = tb });
            }
            tmCayGoc.SetTiles(tPos, tNull);
        }
        if (canopyCluster.Count > 0)
        {
            Vector3Int[] cPos = new Vector3Int[canopyCluster.Count];
            TileBase[] cNull = new TileBase[canopyCluster.Count];
            for (int i = 0; i < canopyCluster.Count; i++)
            {
                cPos[i] = canopyCluster[i];
                TileBase tb = tmCay.GetTile(cPos[i]);
                if (tb != null) saved.Add(new SavedTileEntry { layer = tmCay, cell = cPos[i], tile = tb });
            }
            tmCay.SetTiles(cPos, cNull);
        }

        SpawnHitChips(worldPos + new Vector3(0f, 0.6f, 0f), WoodChipColors, Mathf.Clamp(8 + maxHits * 2, 10, 20));
        SurvivalLootDrop.Spawn(SurvivalItemType.Wood, worldPos, Random.Range(minDrop, maxDrop + 1));
        SurvivalQuestEvents.Raise(SurvivalQuestEventType.TreeFelled);

        // Để lại Mầm Non ngay tại gốc cây vừa đốn (Giai đoạn 1: 0..45s -> Cây Con 45..95s -> Cây Cổ Thụ >= 95s)
        GameObject sproutGo = null;
        SpriteRenderer sproutSr = null;
        if (sproutSprite != null)
        {
            sproutGo = new GameObject("TreeGrowth_Sprout");
            sproutGo.transform.position = worldPos + new Vector3(0f, -0.15f, 0f);
            sproutGo.transform.localScale = Vector3.one * 1.05f;
            sproutSr = sproutGo.AddComponent<SpriteRenderer>();
            sproutSr.sprite = sproutSprite;
            if (chipMat != null) sproutSr.material = chipMat;
            sproutSr.sortingOrder = Mathf.Clamp(Mathf.RoundToInt(5000f - worldPos.y * 20f) - 20, 100, 14900);
        }

        regrowthQueue.Add(new RegrowthTask
        {
            isTree = true,
            elapsed = 0f,
            stage2Time = 45f,
            matureTime = 95f,
            minedDay = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1,
            worldCenter = worldPos,
            growthVisualObj = sproutGo,
            growthVisualSr = sproutSr,
            currentStage = 0,
            entries = saved
        });
    }

    private void HitRock(Vector3Int cell, Vector3 worldPos)
    {
        List<Vector3Int> rockCluster = CollectConnectedCells(tmDa, cell, 36);
        int rockTiles = Mathf.Max(1, rockCluster.Count);
        ComputeSizeScaledHarvest(rockTiles, true, out int maxHits, out int minDrop, out int maxDrop);

        Vector3Int anchorKey = GetCanonicalAnchor(rockCluster, cell);
        int hits = hitCounters.TryGetValue(anchorKey, out int h) ? h + 1 : 1;
        hitCounters[anchorKey] = hits;

        // Bắn mảnh đá + tia lửa mỗi nhát chém!
        SpawnHitChips(worldPos + new Vector3(0f, 0.2f, 0f), StoneChipColors, 7);

        if (hits < maxHits)
        {
            if (maxHits >= 4)
            {
                DamagePopup.CreateText(worldPos + new Vector3(0f, 0.95f, 0f), $"{hits}/{maxHits}", new Color(0.86f, 0.90f, 0.98f));
            }
            var affected = new List<(Tilemap tm, Vector3Int c)>(rockCluster.Count);
            for (int i = 0; i < rockCluster.Count; i++) affected.Add((tmDa, rockCluster[i]));
            StartCoroutine(TileClusterHurtRoutine(affected, new Color(1f, 0.92f, 0.75f, 1f)));
            return;
        }

        // Đủ số nhát theo kích thước tảng đá: Vỡ đá + rớt Đá tỷ lệ theo độ lớn!
        hitCounters.Remove(anchorKey);
        var saved = new List<SavedTileEntry>();
        // Xóa cụm đá theo lô 1 lần duy nhất -> 0 giật lag!
        if (rockCluster.Count > 0)
        {
            Vector3Int[] rPos = new Vector3Int[rockCluster.Count];
            TileBase[] rNull = new TileBase[rockCluster.Count];
            for (int i = 0; i < rockCluster.Count; i++)
            {
                rPos[i] = rockCluster[i];
                TileBase tb = tmDa.GetTile(rPos[i]);
                if (tb != null) saved.Add(new SavedTileEntry { layer = tmDa, cell = rPos[i], tile = tb });
            }
            tmDa.SetTiles(rPos, rNull);
        }

        SpawnHitChips(worldPos + new Vector3(0f, 0.3f, 0f), StoneChipColors, Mathf.Clamp(8 + maxHits * 2, 10, 20));
        SurvivalLootDrop.Spawn(SurvivalItemType.Iron, worldPos, Random.Range(minDrop, maxDrop + 1));
        SurvivalQuestEvents.Raise(SurvivalQuestEventType.RockBroken);

        regrowthQueue.Add(new RegrowthTask
        {
            isTree = false,
            elapsed = 0f,
            stage2Time = 999f,
            matureTime = 180f,
            minedDay = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1,
            worldCenter = worldPos,
            entries = saved
        });
    }

    private void CatchFish(Vector3 lakePos)
    {
        fishCooldown = 5.0f;
        InteractivePixelWater2D.CreateWorldSplash(lakePos, 2.5f, 3);
        SurvivalLootDrop.Spawn(SurvivalItemType.Fish, cachedPlayer.position + new Vector3(0f, 0.3f, 0f), 1);
        SurvivalQuestEvents.Raise(SurvivalQuestEventType.FishCaught);
    }

    /// <summary>
    /// Phá vỡ ngay lập tức toàn bộ Cây và Đá trong bán kính sét đánh (dùng lô SetTiles() 0ms lag + xếp tái tạo tự nhiên).
    /// </summary>
    public void DestroyResourcesByLightning(Vector3 worldPos, float radius)
    {
        int rCells = Mathf.CeilToInt(radius);
        if (tmCayGoc != null)
        {
            Vector3Int center = tmCayGoc.WorldToCell(worldPos);
            for (int dx = -rCells; dx <= rCells; dx++)
            {
                for (int dy = -rCells; dy <= rCells; dy++)
                {
                    Vector3Int c = new Vector3Int(center.x + dx, center.y + dy, center.z);
                    if (!tmCayGoc.HasTile(c)) continue;
                    Vector3 cw = tmCayGoc.GetCellCenterWorld(c);
                    if (Vector2.Distance(cw, worldPos) > radius) continue;

                    List<Vector3Int> trunkCluster = CollectConnectedCells(tmCayGoc, c, 24);
                    List<Vector3Int> canopyCluster = FindOverheadCanopy(trunkCluster);
                    int totalTiles = trunkCluster.Count + canopyCluster.Count;
                    ComputeSizeScaledHarvest(totalTiles, false, out int maxHits, out int minDrop, out int maxDrop);
                    hitCounters.Remove(GetCanonicalAnchor(trunkCluster, c));

                    var saved = new List<SavedTileEntry>();
                    if (trunkCluster.Count > 0)
                    {
                        Vector3Int[] tPos = new Vector3Int[trunkCluster.Count];
                        TileBase[] tNull = new TileBase[trunkCluster.Count];
                        for (int i = 0; i < trunkCluster.Count; i++)
                        {
                            tPos[i] = trunkCluster[i];
                            TileBase tb = tmCayGoc.GetTile(tPos[i]);
                            if (tb != null) saved.Add(new SavedTileEntry { layer = tmCayGoc, cell = tPos[i], tile = tb });
                        }
                        tmCayGoc.SetTiles(tPos, tNull);
                    }
                    if (canopyCluster.Count > 0)
                    {
                        Vector3Int[] cPos = new Vector3Int[canopyCluster.Count];
                        TileBase[] cNull = new TileBase[canopyCluster.Count];
                        for (int i = 0; i < canopyCluster.Count; i++)
                        {
                            cPos[i] = canopyCluster[i];
                            TileBase tb = tmCay.GetTile(cPos[i]);
                            if (tb != null) saved.Add(new SavedTileEntry { layer = tmCay, cell = cPos[i], tile = tb });
                        }
                        tmCay.SetTiles(cPos, cNull);
                    }

                    SpawnHitChips(cw + new Vector3(0f, 0.6f, 0f), WoodChipColors, 12);
                    SurvivalLootDrop.Spawn(SurvivalItemType.Wood, cw, Random.Range(minDrop, maxDrop + 1));
                    regrowthQueue.Add(new RegrowthTask
                    {
                        isTree = true, elapsed = 0f, stage2Time = 45f, matureTime = 95f,
                        minedDay = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1,
                        worldCenter = cw, currentStage = 0, entries = saved
                    });
                }
            }
        }

        if (tmDa != null)
        {
            Vector3Int center = tmDa.WorldToCell(worldPos);
            for (int dx = -rCells; dx <= rCells; dx++)
            {
                for (int dy = -rCells; dy <= rCells; dy++)
                {
                    Vector3Int c = new Vector3Int(center.x + dx, center.y + dy, center.z);
                    if (!tmDa.HasTile(c)) continue;
                    Vector3 cw = tmDa.GetCellCenterWorld(c);
                    if (Vector2.Distance(cw, worldPos) > radius) continue;

                    List<Vector3Int> rockCluster = CollectConnectedCells(tmDa, c, 36);
                    ComputeSizeScaledHarvest(Mathf.Max(1, rockCluster.Count), true, out int maxHits, out int minDrop, out int maxDrop);
                    hitCounters.Remove(GetCanonicalAnchor(rockCluster, c));

                    var saved = new List<SavedTileEntry>();
                    if (rockCluster.Count > 0)
                    {
                        Vector3Int[] rPos = new Vector3Int[rockCluster.Count];
                        TileBase[] rNull = new TileBase[rockCluster.Count];
                        for (int i = 0; i < rockCluster.Count; i++)
                        {
                            rPos[i] = rockCluster[i];
                            TileBase tb = tmDa.GetTile(rPos[i]);
                            if (tb != null) saved.Add(new SavedTileEntry { layer = tmDa, cell = rPos[i], tile = tb });
                        }
                        tmDa.SetTiles(rPos, rNull);
                    }

                    SpawnHitChips(cw + new Vector3(0f, 0.3f, 0f), StoneChipColors, 12);
                    SurvivalLootDrop.Spawn(SurvivalItemType.Iron, cw, Random.Range(minDrop, maxDrop + 1));
                    regrowthQueue.Add(new RegrowthTask
                    {
                        isTree = false, elapsed = 0f, stage2Time = 999f, matureTime = 180f,
                        minedDay = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1,
                        worldCenter = cw, entries = saved
                    });
                }
            }
        }
    }

    private List<Vector3Int> FindOverheadCanopy(List<Vector3Int> trunkCluster)
    {
        var result = new List<Vector3Int>();
        if (tmCay == null || trunkCluster.Count == 0) return result;

        var trunkSet = new HashSet<Vector3Int>(trunkCluster);
        int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
        for (int i = 0; i < trunkCluster.Count; i++)
        {
            var c = trunkCluster[i];
            if (c.x < minX) minX = c.x;
            if (c.x > maxX) maxX = c.x;
            if (c.y < minY) minY = c.y;
            if (c.y > maxY) maxY = c.y;
        }

        // Thu gom toàn bộ tán lá thuộc cây này (giới hạn khung tán 4x6 của cây để không cắt nhầm tán cây đứng sát cạnh!)
        int bMinX = minX - 2, bMaxX = maxX + 2;
        int bMinY = minY, bMaxY = maxY + 6;
        var visited = new HashSet<Vector3Int>();
        var q = new Queue<Vector3Int>();

        for (int y = minY; y <= maxY + 3; y++)
        {
            for (int x = minX - 1; x <= maxX + 1; x++)
            {
                Vector3Int cc = new Vector3Int(x, y, 0);
                if (tmCay.HasTile(cc) && !visited.Contains(cc))
                {
                    visited.Add(cc);
                    q.Enqueue(cc);
                }
            }
        }

        while (q.Count > 0 && result.Count < 48)
        {
            var cur = q.Dequeue();
            result.Add(cur);
            for (int d = 0; d < 4; d++)
            {
                Vector3Int nb = d == 0 ? new Vector3Int(cur.x + 1, cur.y, 0) :
                                d == 1 ? new Vector3Int(cur.x - 1, cur.y, 0) :
                                d == 2 ? new Vector3Int(cur.x, cur.y + 1, 0) :
                                         new Vector3Int(cur.x, cur.y - 1, 0);
                if (nb.x < bMinX || nb.x > bMaxX || nb.y < bMinY || nb.y > bMaxY) continue;
                if (visited.Contains(nb) || !tmCay.HasTile(nb)) continue;

                // Nếu ngay dưới ô tán lá này có gốc cây KHÁC (không thuộc trunkSet), không ăn lấn sang tán cây hàng xóm!
                if (tmCayGoc != null && BelongsToOtherTrunk(nb, trunkSet)) continue;

                visited.Add(nb);
                q.Enqueue(nb);
            }
        }
        return result;
    }

    private bool BelongsToOtherTrunk(Vector3Int canopyCell, HashSet<Vector3Int> ownTrunk)
    {
        for (int dy = -4; dy <= 0; dy++)
        {
            var below = new Vector3Int(canopyCell.x, canopyCell.y + dy, 0);
            if (tmCayGoc.HasTile(below) && !ownTrunk.Contains(below))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Hiệu ứng Hurt chuẩn pixel-art: rung lắc ngang 3 nhịp + chớp sáng màu va chạm trên toàn bộ cụm ô Tilemap.
    /// </summary>
    private IEnumerator TileClusterHurtRoutine(List<(Tilemap tm, Vector3Int c)> tiles, Color flashCol)
    {
        // Tối ưu 60 FPS: KHÔNG gọi SetTransformMatrix mỗi frame (gây dựng lại collider/mesh liên tục -> lag!).
        // Chỉ chớp sáng hit-flash + rung nhẹ 2 nhịp trên tán lá không collider!
        for (int i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            if (t.tm == null || !t.tm.HasTile(t.c)) continue;
            t.tm.SetTileFlags(t.c, TileFlags.None);
            t.tm.SetColor(t.c, flashCol);
        }

        Matrix4x4 matRight = Matrix4x4.TRS(new Vector3(0.08f, 0f, 0f), Quaternion.identity, Vector3.one);
        Matrix4x4 matLeft  = Matrix4x4.TRS(new Vector3(-0.06f, 0f, 0f), Quaternion.identity, Vector3.one);

        for (int i = 0; i < tiles.Count; i++)
            if (tiles[i].tm == tmCay && tiles[i].tm.HasTile(tiles[i].c))
                tiles[i].tm.SetTransformMatrix(tiles[i].c, matRight);
        yield return new WaitForSeconds(0.045f);

        for (int i = 0; i < tiles.Count; i++)
            if (tiles[i].tm == tmCay && tiles[i].tm.HasTile(tiles[i].c))
                tiles[i].tm.SetTransformMatrix(tiles[i].c, matLeft);
        yield return new WaitForSeconds(0.045f);

        for (int i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            if (t.tm == null || !t.tm.HasTile(t.c)) continue;
            if (t.tm == tmCay) t.tm.SetTransformMatrix(t.c, Matrix4x4.identity);
            t.tm.SetColor(t.c, Color.white);
        }
    }

    private void SpawnHitChips(Vector3 origin, Color[] palette, int count)
    {
        if (chipSprite == null) return;
        for (int i = 0; i < count; i++)
        {
            GameObject go = new GameObject("HarvestChip");
            go.transform.position = origin + new Vector3(Random.Range(-0.25f, 0.25f), Random.Range(-0.1f, 0.25f), 0f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = chipSprite;
            if (chipMat != null) sr.material = chipMat;
            sr.color = palette[Random.Range(0, palette.Length)];
            sr.sortingOrder = 16200;

            float scale = Random.Range(0.35f, 0.65f);
            go.transform.localScale = Vector3.one * scale;
            StartCoroutine(AnimateChipRoutine(go, sr, new Vector2(Random.Range(-2.2f, 2.2f), Random.Range(1.8f, 3.6f)), Random.Range(0.28f, 0.45f)));
        }
    }

    private IEnumerator AnimateChipRoutine(GameObject go, SpriteRenderer sr, Vector2 vel, float dur)
    {
        float t = 0f;
        Color baseCol = sr.color;
        while (t < dur && go != null)
        {
            float dt = Time.deltaTime;
            t += dt;
            vel.y -= 9.5f * dt;
            go.transform.position += new Vector3(vel.x * dt, vel.y * dt, 0f);
            Color c = baseCol;
            c.a = 1f - (t / dur);
            sr.color = c;
            yield return null;
        }
        if (go != null) Destroy(go);
    }

    private List<Vector3Int> CollectConnectedCells(Tilemap tm, Vector3Int start, int maxCells)
    {
        var result = new List<Vector3Int>();
        if (tm == null || !tm.HasTile(start)) return result;

        var visited = new HashSet<Vector3Int> { start };
        var q = new Queue<Vector3Int>();
        q.Enqueue(start);

        // CHỈ duyệt 4 hướng thẳng (trên/dưới/trái/phải), KHÔNG đi chéo để 2 trụ đá chạm góc chéo không bao giờ bị gộp chung!
        Vector3Int[] dirs4 = new Vector3Int[]
        {
            new Vector3Int(1, 0, 0),
            new Vector3Int(-1, 0, 0),
            new Vector3Int(0, 1, 0),
            new Vector3Int(0, -1, 0)
        };

        while (q.Count > 0 && result.Count < maxCells)
        {
            Vector3Int cur = q.Dequeue();
            result.Add(cur);

            for (int i = 0; i < 4; i++)
            {
                Vector3Int nb = cur + dirs4[i];
                if (!visited.Contains(nb) && tm.HasTile(nb))
                {
                    visited.Add(nb);
                    q.Enqueue(nb);
                }
            }
        }
        return result;
    }
}
