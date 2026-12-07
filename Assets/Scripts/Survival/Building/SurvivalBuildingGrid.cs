using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

[Serializable]
public class SurvivalBuildPieceSave
{
    public int type;
    public int cellX;
    public int cellY;
    public int hp;
    public int[] chestItems; // chỉ dùng cho Rương (Chest)
}

/// <summary>
/// Quản lý lưới xây dựng 1m cho Chế Độ Sinh Tồn (Map4_CrimsonLair.unity):
/// - Nền Gỗ/Đá vẽ lên Tilemap riêng XayDung_Nen (sortingOrder = -440).
/// - Tường, Cửa, Giường, Rương quản lý trong Dictionary<Vector2Int, SurvivalBuildPiece>.
/// - Mái Gỗ (tốn 1 Gỗ/ô) hiển thị ở sortingOrder = 15500, tự mờ alpha về 0 trong 0.25s khi Player bước vào trong.
/// - Dò phòng kín (flood-fill 4 hướng tối đa 196 ô = 14x14) chỉ chạy khi có đặt/phá -> 0ms/frame trên Android.
/// - Phòng kín + lợp kín mái = Shelter (chống mưa/tuyết/sét, ổn định thân nhiệt, hồi Lý Trí, cho phép đặt điểm hồi sinh).
/// </summary>
public class SurvivalBuildingGrid : MonoBehaviour
{
    public static SurvivalBuildingGrid Instance { get; private set; }
    public static bool IsPlayerInShelter { get; private set; }

    [SerializeField] private Tilemap floorTilemap;
    [SerializeField] private Transform piecesContainer;
    [SerializeField] private Transform roofsContainer;

    private readonly Dictionary<Vector2Int, SurvivalBuildPieceType> floorCells = new Dictionary<Vector2Int, SurvivalBuildPieceType>(128);
    private readonly Dictionary<Vector2Int, SurvivalBuildPiece> structurePieces = new Dictionary<Vector2Int, SurvivalBuildPiece>(128);
    private readonly Dictionary<Vector2Int, SpriteRenderer> roofRenderers = new Dictionary<Vector2Int, SpriteRenderer>(128);
    private readonly HashSet<Vector2Int> blueprintRoofedCells = new HashSet<Vector2Int>();
    private readonly Dictionary<Vector2Int, int> floorOrRoofHitCounts = new Dictionary<Vector2Int, int>(16);

    // Dữ liệu phòng kín
    private class EnclosedRoom
    {
        public int id;
        public readonly HashSet<Vector2Int> cells = new HashSet<Vector2Int>();
        public bool hasFullRoof;
    }

    private readonly List<EnclosedRoom> rooms = new List<EnclosedRoom>(8);
    private readonly Dictionary<Vector2Int, int> cellToRoomId = new Dictionary<Vector2Int, int>(128);
    private readonly HashSet<Vector2Int> shelteredCells = new HashSet<Vector2Int>();
    private readonly HashSet<Vector2Int> activeFadedRoofCells = new HashSet<Vector2Int>();

    // Điểm hồi sinh tại Giường
    public bool HasBedSpawn { get; private set; }
    public Vector2Int BedSpawnCell { get; private set; }

    // Cache Tilemap cấm đặt
    private Grid worldGrid;
    private Tilemap tmTuong, tmDa, tmCayGoc, tmBacThem, tmBacThemThanh, tmDatCao1, tmDatCao2;
    private bool forbiddenCached = false;

    // Cache Tile cho nền
    private Tile tileFloorWood;
    private Tile tileFloorStone;
    private static Material sharedUnlitMat;

    // Kiểm tra Shelter & làm mờ mái ở tần số nhẹ
    private Transform cachedPlayerTf;
    private float shelterCheckTimer = 0f;
    private float currentRoofAlpha = 1f;
    private readonly Dictionary<Vector2Int, float> roofAlphas = new Dictionary<Vector2Int, float>(128);
    private readonly List<Vector2Int> tempRoofKeys = new List<Vector2Int>(128);

    private static readonly Vector2Int[] Dir4 =
    {
        new Vector2Int(1, 0),
        new Vector2Int(-1, 0),
        new Vector2Int(0, 1),
        new Vector2Int(0, -1)
    };

    private const int MAX_ROOM_CELLS = 196; // 14x14

    public int TotalPieceCount => floorCells.Count + structurePieces.Count + roofRenderers.Count;
    public bool HasAnyStructure => structurePieces.Count > 0 || floorCells.Count > 0;

    public static SurvivalBuildingGrid EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalBuildingGrid>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalBuildingGrid");
        Instance = go.AddComponent<SurvivalBuildingGrid>();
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
        IsPlayerInShelter = false;
        EnsureContainersAndTiles();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            IsPlayerInShelter = false;
        }
    }

    private void EnsureContainersAndTiles()
    {
        if (sharedUnlitMat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (sh != null) sharedUnlitMat = new Material(sh);
        }

        if (piecesContainer == null)
        {
            Transform t = transform.Find("BuildPieces");
            if (t == null)
            {
                GameObject go = new GameObject("BuildPieces");
                go.transform.SetParent(transform, false);
                t = go.transform;
            }
            piecesContainer = t;
        }

        if (roofsContainer == null)
        {
            Transform t = transform.Find("BuildRoofs");
            if (t == null)
            {
                GameObject go = new GameObject("BuildRoofs");
                go.transform.SetParent(transform, false);
                t = go.transform;
            }
            roofsContainer = t;
        }

        if (floorTilemap == null)
        {
            worldGrid = FindAnyObjectByType<Grid>();
            if (worldGrid != null)
            {
                Transform existingTm = worldGrid.transform.Find("XayDung_Nen");
                if (existingTm != null)
                {
                    floorTilemap = existingTm.GetComponent<Tilemap>();
                }
                else
                {
                    GameObject tmObj = new GameObject("XayDung_Nen");
                    tmObj.transform.SetParent(worldGrid.transform, false);
                    floorTilemap = tmObj.AddComponent<Tilemap>();
                    var rend = tmObj.AddComponent<TilemapRenderer>();
                    rend.sortingOrder = -440; // Trên Co (-450), dưới mọi công trình & tường
                    if (sharedUnlitMat != null) rend.sharedMaterial = sharedUnlitMat;
                }
            }
        }

        if (tileFloorWood == null)
        {
            tileFloorWood = ScriptableObject.CreateInstance<Tile>();
            tileFloorWood.sprite = SurvivalBuildPieceDatabase.GetPrimarySprite(SurvivalBuildPieceType.FloorWood);
            tileFloorWood.colliderType = Tile.ColliderType.None;
        }
        if (tileFloorStone == null)
        {
            tileFloorStone = ScriptableObject.CreateInstance<Tile>();
            tileFloorStone.sprite = SurvivalBuildPieceDatabase.GetPrimarySprite(SurvivalBuildPieceType.FloorStone);
            tileFloorStone.colliderType = Tile.ColliderType.None;
        }
    }

    private void CacheForbiddenTilemaps()
    {
        if (forbiddenCached && worldGrid != null) return;
        worldGrid = FindAnyObjectByType<Grid>();
        if (worldGrid == null) return;

        Tilemap FindTm(string n)
        {
            Transform t = worldGrid.transform.Find(n);
            return t != null ? t.GetComponent<Tilemap>() : null;
        }

        tmTuong        = FindTm("Tuong");
        tmDa           = FindTm("Da");
        tmCayGoc       = FindTm("Cay_Goc");
        tmBacThem      = FindTm("BacThem");
        tmBacThemThanh = FindTm("BacThem_Thanh");
        tmDatCao1      = FindTm("DatCao_Tang1");
        tmDatCao2      = FindTm("DatCao_Tang2");
        forbiddenCached = true;
    }

    public Vector2Int WorldToCell(Vector3 worldPos)
    {
        return new Vector2Int(Mathf.FloorToInt(worldPos.x), Mathf.FloorToInt(worldPos.y));
    }

    public Vector3 CellToWorldCenter(Vector2Int cell)
    {
        return new Vector3(cell.x + 0.5f, cell.y + 0.5f, 0f);
    }

    public bool IsCellBlockedForPlayer(Vector2Int cell)
    {
        if (!structurePieces.TryGetValue(cell, out var piece) || piece == null) return false;
        if (piece.PieceType == SurvivalBuildPieceType.DoorWood && piece.IsDoorOpen) return false;
        return SurvivalBuildPieceDatabase.GetDef(piece.PieceType).blocksMovement;
    }

    public bool IsPointBlockedForPlayer(Vector3 worldPos)
    {
        return IsCellBlockedForPlayer(WorldToCell(worldPos));
    }

    public bool IsCellUnderRoof(Vector2Int cell)
    {
        return roofRenderers.ContainsKey(cell) || blueprintRoofedCells.Contains(cell);
    }

    /// <summary>Đánh dấu các ô thuộc căn nhà dựng sẵn là đã có Mái che (dùng mặt tiền 3/4 thay vì ô mái phẳng).</summary>
    public void RegisterBlueprintRoofCells(Vector2Int origin, List<Vector2Int> localCells)
    {
        if (localCells == null) return;
        for (int i = 0; i < localCells.Count; i++)
        {
            Vector2Int c = origin + localCells[i];
            blueprintRoofedCells.Add(c);
            // Xóa ô mái phẳng cũ (nếu có từ save cũ) để hiển thị mặt tiền 3/4 sạch đẹp
            if (roofRenderers.TryGetValue(c, out var oldSr))
            {
                if (oldSr != null) Destroy(oldSr.gameObject);
                roofRenderers.Remove(c);
                roofAlphas.Remove(c);
            }
        }
        RecomputeRooms();
    }

    /// <summary>Gỡ toàn bộ vùng mái & sàn của một căn nhà khi nhà bị phá sập hoàn toàn.</summary>
    public void UnregisterBlueprintRoofAndFloorCells(Vector2Int origin, List<Vector2Int> localCells)
    {
        if (localCells == null) return;
        for (int i = 0; i < localCells.Count; i++)
        {
            Vector2Int c = origin + localCells[i];
            blueprintRoofedCells.Remove(c);
            if (floorCells.ContainsKey(c))
            {
                floorCells.Remove(c);
                if (floorTilemap != null)
                    floorTilemap.SetTile(new Vector3Int(c.x, c.y, 0), null);
            }
        }
        RecomputeRooms();
    }

    public bool IsCellInEnclosedRoom(Vector2Int cell)
    {
        return cellToRoomId.ContainsKey(cell);
    }

    public bool IsCellSheltered(Vector2Int cell)
    {
        return shelteredCells.Contains(cell) || SurvivalIndoorDoorPortal.IsPlayerInHouseInterior;
    }

    public bool HasStructureAt(Vector2Int cell) => structurePieces.ContainsKey(cell);
    public SurvivalBuildPiece GetStructureAt(Vector2Int cell) => structurePieces.TryGetValue(cell, out var p) ? p : null;
    public bool HasFloorAt(Vector2Int cell) => floorCells.ContainsKey(cell);
    public void RemoveFloorAt(Vector2Int cell, bool refund = false)
    {
        if (!floorCells.TryGetValue(cell, out var type)) return;
        floorCells.Remove(cell);
        if (floorTilemap != null) floorTilemap.SetTile(new Vector3Int(cell.x, cell.y, 0), null);
        if (refund) SurvivalBuildPieceDatabase.SpawnRefundLoot(type, CellToWorldCenter(cell));
    }

    public void RemoveAllPiecesAtCell(Vector2Int cell)
    {
        RemoveFloorAt(cell, false);
        if (structurePieces.TryGetValue(cell, out var sp))
        {
            structurePieces.Remove(cell);
            if (sp != null) Destroy(sp.gameObject);
        }
        if (roofRenderers.TryGetValue(cell, out var rr))
        {
            roofRenderers.Remove(cell);
            if (rr != null) Destroy(rr.gameObject);
        }
        if (HasBedSpawn && BedSpawnCell == cell) HasBedSpawn = false;
    }
    public bool HasRoofAt(Vector2Int cell) => roofRenderers.ContainsKey(cell);

    public bool HasAnyPieceNear(Vector2 worldPos, float radius)
    {
        float rSq = radius * radius;
        foreach (var kv in structurePieces)
        {
            if (kv.Value == null) continue;
            if (((Vector2)CellToWorldCenter(kv.Key) - worldPos).sqrMagnitude <= rSq)
                return true;
        }
        foreach (var kv in floorCells)
        {
            if (((Vector2)CellToWorldCenter(kv.Key) - worldPos).sqrMagnitude <= rSq)
                return true;
        }
        return false;
    }

    public bool TryGetNearestHouseCenter(Vector2 refPos, out Vector3 center)
    {
        center = Vector3.zero;
        if (TryGetBedSpawn(out Vector3 bedPos))
        {
            center = bedPos;
            return true;
        }
        float bestSq = float.MaxValue;
        bool found = false;
        foreach (var kv in structurePieces)
        {
            if (kv.Value == null) continue;
            Vector3 p = CellToWorldCenter(kv.Key);
            float sq = ((Vector2)p - refPos).sqrMagnitude;
            if (sq < bestSq)
            {
                bestSq = sq;
                center = p;
                found = true;
            }
        }
        return found;
    }

    public bool CanPlace(SurvivalBuildPieceType type, Vector2Int cell)
    {
        if (TotalPieceCount >= SurvivalBuildPieceDatabase.MAX_TOTAL_PIECES) return false;
        if (SurvivalIndoorDoorPortal.IsPlayerIndoors) return false;

        var def = SurvivalBuildPieceDatabase.GetDef(type);
        Vector3 worldCenter = CellToWorldCenter(cell);

        // 1. Mái Gỗ: đặt được trên ô đã có Nền hoặc Tường/Cửa và chưa có mái
        if (def.isRoof)
        {
            if (roofRenderers.ContainsKey(cell)) return false;
            bool hasSupport = floorCells.ContainsKey(cell) || structurePieces.ContainsKey(cell);
            return hasSupport;
        }

        // 2. Cấm đặt dưới nước
        if (InteractivePixelWater2D.IsAnyPointInWater(worldCenter, 0.04f)) return false;

        // 3. Cấm đặt trên các Tilemap địa hình cấm
        CacheForbiddenTilemaps();
        Vector3Int c3 = new Vector3Int(cell.x, cell.y, 0);
        if (HasTileAt(tmTuong, c3) || HasTileAt(tmDa, c3) || HasTileAt(tmCayGoc, c3) ||
            HasTileAt(tmBacThem, c3) || HasTileAt(tmBacThemThanh, c3) ||
            HasTileAt(tmDatCao1, c3) || HasTileAt(tmDatCao2, c3))
        {
            return false;
        }

        // 4. Kiểm tra trùng lặp theo loại
        if (def.isFloor)
        {
            if (floorCells.ContainsKey(cell)) return false;
            // Không đặt nền đè lên Bàn Chế Tạo / Lửa Trại
            if (IsBlockedByExistingStations(worldCenter)) return false;
            return true;
        }

        // Các công trình nổi (Tường, Cửa, Giường, Rương)
        if (structurePieces.ContainsKey(cell)) return false;
        if (IsBlockedByExistingStations(worldCenter)) return false;

        // Giường nên đặt trên nền (hoặc đất trống, nhưng để hồi sinh cần phòng kín có mái)
        // Không chặn Player khi đặt vật cản ngay ô chân Player đang đứng
        if (def.blocksMovement)
        {
            EnsurePlayerCached();
            if (cachedPlayerTf != null)
            {
                Vector2Int playerCell = WorldToCell(cachedPlayerTf.position);
                if (playerCell == cell) return false;
            }
        }

        // Kiểm tra collider vật lý khác (trừ Player & Trigger)
        Collider2D[] hits = Physics2D.OverlapBoxAll(worldCenter, new Vector2(0.80f, 0.80f), 0f);
        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i];
            if (col == null || col.isTrigger) continue;
            if (cachedPlayerTf != null && (col.transform == cachedPlayerTf || col.transform.IsChildOf(cachedPlayerTf)))
                continue;
            return false;
        }

        return true;
    }

    private bool HasTileAt(Tilemap tm, Vector3Int c)
    {
        return tm != null && tm.HasTile(c);
    }

    private bool IsBlockedByExistingStations(Vector2 worldPos)
    {
        for (int i = 0; i < SurvivalCraftingTable.ActiveTables.Count; i++)
        {
            var t = SurvivalCraftingTable.ActiveTables[i];
            if (t != null && ((Vector2)t.transform.position - worldPos).sqrMagnitude < 0.82f * 0.82f)
                return true;
        }
        for (int i = 0; i < SurvivalCampfire.ActiveCampfires.Count; i++)
        {
            var c = SurvivalCampfire.ActiveCampfires[i];
            if (c != null && ((Vector2)c.transform.position - worldPos).sqrMagnitude < 0.82f * 0.82f)
                return true;
        }
        return false;
    }

    public bool PlacePiece(SurvivalBuildPieceType type, Vector2Int cell, bool consumeMaterials = true, bool saveNow = true, int savedHp = -1)
    {
        EnsureContainersAndTiles();
        if (consumeMaterials)
        {
            if (!CanPlace(type, cell)) return false;
            if (!SurvivalBuildPieceDatabase.ConsumeMaterials(type, 1)) return false;
        }

        var def = SurvivalBuildPieceDatabase.GetDef(type);
        Vector3 worldCenter = CellToWorldCenter(cell);

        if (def.isFloor)
        {
            floorCells[cell] = type;
            if (floorTilemap != null)
            {
                Tile t = (type == SurvivalBuildPieceType.FloorStone) ? tileFloorStone : tileFloorWood;
                floorTilemap.SetTile(new Vector3Int(cell.x, cell.y, 0), t);
            }
        }
        else if (def.isRoof)
        {
            SpawnRoofVisual(cell, worldCenter);
        }
        else
        {
            if (structurePieces.ContainsKey(cell)) return false;
            var piece = SurvivalBuildPiece.Create(type, cell, worldCenter, piecesContainer, savedHp);
            structurePieces[cell] = piece;
            RefreshWallVisualAndNeighbors(cell);
        }

        int prevShelteredCount = shelteredCells.Count;
        RecomputeRooms();

        if (consumeMaterials)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
            SurvivalQuestEvents.Raise(SurvivalQuestEventType.BuildPiecePlaced, 1, (int)type);
            if (shelteredCells.Count > prevShelteredCount && shelteredCells.Count > 0)
            {
                SurvivalQuestEvents.Raise(SurvivalQuestEventType.RoomEnclosed, 1);
                SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                    "ĐÃ HOÀN THÀNH PHÒNG TRÚ ẨN! (Chống mưa, sét & hồi Lý Trí)",
                    "SHELTER ROOM COMPLETE! (Blocks rain, lightning & restores Sanity)"));
            }
        }

        if (saveNow)
        {
            SurvivalWorldSaveManager.Instance?.SaveWorldState();
        }
        return true;
    }

    /// <summary>
    /// Tìm phòng kín gần vị trí hiện tại còn thiếu Mái Gỗ để hiện nút "Lợp Cả Phòng (X Gỗ)".
    /// </summary>
    public bool TryGetUnroofedEnclosedRoomNear(Vector2 worldPos, out List<Vector2Int> missingRoofCells)
    {
        missingRoofCells = null;
        Vector2Int centerCell = WorldToCell(worldPos);

        int targetRoomId = -1;
        if (cellToRoomId.TryGetValue(centerCell, out int directId))
        {
            targetRoomId = directId;
        }
        else
        {
            // Kiểm tra 4 ô kề quanh Player
            for (int i = 0; i < Dir4.Length; i++)
            {
                if (cellToRoomId.TryGetValue(centerCell + Dir4[i], out int adjId))
                {
                    targetRoomId = adjId;
                    break;
                }
            }
        }

        if (targetRoomId < 0 || targetRoomId >= rooms.Count) return false;
        var room = rooms[targetRoomId];
        if (room.hasFullRoof) return false;

        missingRoofCells = new List<Vector2Int>(room.cells.Count);
        foreach (var c in room.cells)
        {
            if (!roofRenderers.ContainsKey(c))
                missingRoofCells.Add(c);
        }
        return missingRoofCells.Count > 0;
    }

    /// <summary>
    /// Lợp kín toàn bộ Mái Gỗ còn thiếu cho phòng kín gần Player (tốn đúng 1 Gỗ/ô).
    /// </summary>
    public bool FillRoomRoofNear(Vector2 worldPos)
    {
        if (!TryGetUnroofedEnclosedRoomNear(worldPos, out var missing) || missing.Count == 0)
            return false;

        if (TotalPieceCount + missing.Count > SurvivalBuildPieceDatabase.MAX_TOTAL_PIECES)
            return false;

        if (!SurvivalBuildPieceDatabase.ConsumeMaterials(SurvivalBuildPieceType.RoofWood, missing.Count))
            return false;

        int prevSheltered = shelteredCells.Count;
        for (int i = 0; i < missing.Count; i++)
        {
            Vector2Int c = missing[i];
            if (!roofRenderers.ContainsKey(c))
                SpawnRoofVisual(c, CellToWorldCenter(c));
        }

        RecomputeRooms();
        if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
        SurvivalQuestEvents.Raise(SurvivalQuestEventType.BuildPiecePlaced, missing.Count, (int)SurvivalBuildPieceType.RoofWood);

        if (shelteredCells.Count > prevSheltered)
        {
            SurvivalQuestEvents.Raise(SurvivalQuestEventType.RoomEnclosed, 1);
            SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                $"ĐÃ LỢP MÁI KÍN PHÒNG (-{missing.Count} Gỗ)! Tránh mưa, sét & hồi Lý Trí!",
                $"ROOM ROOFED (-{missing.Count} Wood)! Blocks rain, lightning & restores Sanity!"));
        }

        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        return true;
    }

    private void SpawnRoofVisual(Vector2Int cell, Vector3 worldCenter)
    {
        if (roofRenderers.ContainsKey(cell)) return;
        GameObject roofObj = new GameObject($"Roof_{cell.x}_{cell.y}");
        roofObj.transform.SetParent(roofsContainer, false);
        roofObj.transform.position = worldCenter;

        var sr = roofObj.AddComponent<SpriteRenderer>();
        sr.sprite = SurvivalBuildPieceDatabase.GetPrimarySprite(SurvivalBuildPieceType.RoofWood);
        if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
        sr.sortingOrder = 15500; // Trên mọi công trình & Player, dưới tán lá cây (16000)

        if (sr.sprite != null && sr.sprite.bounds.size.x > 0.01f)
        {
            float s = 1.02f / Mathf.Min(sr.sprite.bounds.size.x, sr.sprite.bounds.size.y);
            roofObj.transform.localScale = new Vector3(s, s, 1f);
        }

        roofRenderers[cell] = sr;
        roofAlphas[cell] = 1f;
    }

    public void NotifyPieceBroken(Vector2Int cell, SurvivalBuildPiece piece)
    {
        if (structurePieces.TryGetValue(cell, out var existing) && existing == piece)
        {
            structurePieces.Remove(cell);
        }
        if (piece != null) Destroy(piece.gameObject);

        RefreshWallVisualAndNeighbors(cell);
        RecomputeRooms();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    /// <summary>
    /// Khi Player vung Attack vào ô không có tường/đồ đạc: cho phép phá Mái Gỗ hoặc Nền tại ô đó.
    /// </summary>
    public bool TryHitFloorOrRoofAt(Vector3 hitOrigin)
    {
        Vector2Int cell = WorldToCell(hitOrigin);
        if (structurePieces.ContainsKey(cell)) return false;

        // Ưu tiên phá Mái Gỗ trước, sau đó mới phá Nền
        bool hasRoof = roofRenderers.ContainsKey(cell);
        bool hasFloor = floorCells.ContainsKey(cell);
        if (!hasRoof && !hasFloor) return false;

        SurvivalBuildPieceType targetType = hasRoof ? SurvivalBuildPieceType.RoofWood : floorCells[cell];
        var def = SurvivalBuildPieceDatabase.GetDef(targetType);

        floorOrRoofHitCounts.TryGetValue(cell, out int hits);
        hits++;
        if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();

        if (hits >= def.playerHitsToBreak)
        {
            floorOrRoofHitCounts.Remove(cell);
            if (hasRoof)
            {
                if (roofRenderers.TryGetValue(cell, out var rSr) && rSr != null)
                    Destroy(rSr.gameObject);
                roofRenderers.Remove(cell);
                roofAlphas.Remove(cell);
            }
            else
            {
                floorCells.Remove(cell);
                if (floorTilemap != null)
                    floorTilemap.SetTile(new Vector3Int(cell.x, cell.y, 0), null);
            }
            SurvivalBuildPieceDatabase.SpawnRefundLoot(targetType, CellToWorldCenter(cell));
            RecomputeRooms();
            SurvivalWorldSaveManager.Instance?.SaveWorldState();
        }
        else
        {
            floorOrRoofHitCounts[cell] = hits;
        }
        return true;
    }

    private void RefreshWallVisualAndNeighbors(Vector2Int cell)
    {
        UpdateSingleWallVisual(cell);
        UpdateSingleWallVisual(cell + Vector2Int.up);
        UpdateSingleWallVisual(cell + Vector2Int.down);
    }

    private void UpdateSingleWallVisual(Vector2Int cell)
    {
        if (!structurePieces.TryGetValue(cell, out var p) || p == null) return;
        if (p.PieceType != SurvivalBuildPieceType.WallWood && p.PieceType != SurvivalBuildPieceType.WallStone)
            return;

        bool hasWallBelow = false;
        if (structurePieces.TryGetValue(cell + Vector2Int.down, out var below) && below != null)
        {
            var bDef = SurvivalBuildPieceDatabase.GetDef(below.PieceType);
            hasWallBelow = bDef.isWall || bDef.isDoor;
        }
        p.UpdateWallVisual(hasWallBelow);
    }

    /// <summary>
    /// Flood-fill 4 hướng dò phòng kín (tối đa 196 ô = 14x14).
    /// Phòng kín = mọi ô bên trong có Nền và được bao kín bởi Tường/Cửa.
    /// Phòng Shelter = phòng kín + mọi ô bên trong đã lợp Mái Gỗ.
    /// </summary>
    public void RecomputeRooms()
    {
        rooms.Clear();
        cellToRoomId.Clear();
        shelteredCells.Clear();

        if (floorCells.Count == 0) return;

        var visited = new HashSet<Vector2Int>();
        var queue = new Queue<Vector2Int>(64);
        var region = new List<Vector2Int>(64);

        foreach (var startCell in floorCells.Keys)
        {
            if (visited.Contains(startCell)) continue;
            if (IsWallOrDoor(startCell)) continue;

            visited.Add(startCell);
            queue.Clear();
            region.Clear();
            queue.Enqueue(startCell);
            bool enclosed = true;

            while (queue.Count > 0)
            {
                Vector2Int cur = queue.Dequeue();
                region.Add(cur);

                if (region.Count > MAX_ROOM_CELLS)
                {
                    enclosed = false;
                }

                for (int i = 0; i < Dir4.Length; i++)
                {
                    Vector2Int next = cur + Dir4[i];
                    if (IsWallOrDoor(next)) continue; // Gặp tường/cửa -> chặn biên kín

                    if (!floorCells.ContainsKey(next))
                    {
                        // Loang ra ô không có nền -> phòng bị hở
                        enclosed = false;
                        continue;
                    }

                    if (!visited.Contains(next))
                    {
                        visited.Add(next);
                        queue.Enqueue(next);
                    }
                }
            }

            if (enclosed && region.Count > 0 && region.Count <= MAX_ROOM_CELLS)
            {
                var room = new EnclosedRoom { id = rooms.Count, hasFullRoof = true };
                for (int i = 0; i < region.Count; i++)
                {
                    Vector2Int c = region[i];
                    room.cells.Add(c);
                    cellToRoomId[c] = room.id;
                    if (!roofRenderers.ContainsKey(c) && !blueprintRoofedCells.Contains(c))
                        room.hasFullRoof = false;
                }
                rooms.Add(room);

                if (room.hasFullRoof)
                {
                    foreach (var c in room.cells)
                        shelteredCells.Add(c);
                }
            }
        }
    }

    private bool IsWallOrDoor(Vector2Int cell)
    {
        if (!structurePieces.TryGetValue(cell, out var p) || p == null) return false;
        var def = SurvivalBuildPieceDatabase.GetDef(p.PieceType);
        return def.isWall || def.isDoor;
    }

    // ─── ĐIỂM HỒI SINH TẠI GIƯỜNG ───────────────────────────────────────────

    public bool SetBedSpawn(Vector2Int bedCell)
    {
        if (!shelteredCells.Contains(bedCell) && !SurvivalIndoorDoorPortal.IsPlayerInHouseInterior)
            return false;

        HasBedSpawn = true;
        BedSpawnCell = bedCell;
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        return true;
    }

    public bool TryGetBedSpawn(out Vector3 worldPos)
    {
        if (HasBedSpawn && structurePieces.TryGetValue(BedSpawnCell, out var p) && p != null && p.PieceType == SurvivalBuildPieceType.Bed)
        {
            worldPos = CellToWorldCenter(BedSpawnCell);
            return true;
        }
        worldPos = Vector3.zero;
        return false;
    }

    public void OnBedDestroyedAt(Vector2Int cell)
    {
        if (HasBedSpawn && BedSpawnCell == cell)
        {
            HasBedSpawn = false;
            SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                "Giường đã bị phá! Điểm hồi sinh trở về điểm xuất phát.",
                "Bed destroyed! Respawn point reset to world origin."));
        }
    }

    // ─── VÒNG LẶP 5 HZ KIỂM TRA SHELTER + MỜ MÁI NHÀ MƯỢT ──────────────────

    private void Update()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;

        float dt = Time.deltaTime;
        shelterCheckTimer -= dt;
        if (shelterCheckTimer <= 0f)
        {
            shelterCheckTimer = 0.20f; // 5 Hz siêu nhẹ trên Android
            UpdatePlayerShelterAndFadeSet();
        }

        if (roofRenderers.Count > 0)
        {
            UpdateRoofFadeVisuals(dt);
        }
    }

    private void EnsurePlayerCached()
    {
        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayerTf = p.transform;
        }
    }

    private void UpdatePlayerShelterAndFadeSet()
    {
        EnsurePlayerCached();
        if (cachedPlayerTf == null || SurvivalIndoorDoorPortal.IsPlayerIndoors)
        {
            IsPlayerInShelter = false;
            activeFadedRoofCells.Clear();
            return;
        }

        Vector2Int pCell = WorldToCell(cachedPlayerTf.position);
        IsPlayerInShelter = shelteredCells.Contains(pCell);

        activeFadedRoofCells.Clear();
        if (cellToRoomId.TryGetValue(pCell, out int rId) && rId >= 0 && rId < rooms.Count)
        {
            // Làm mờ toàn bộ mái của phòng hiện tại + mái viền tường bao quanh phòng
            foreach (var c in rooms[rId].cells)
            {
                if (roofRenderers.ContainsKey(c)) activeFadedRoofCells.Add(c);
                for (int i = 0; i < Dir4.Length; i++)
                {
                    Vector2Int nb = c + Dir4[i];
                    if (IsWallOrDoor(nb) && roofRenderers.ContainsKey(nb))
                        activeFadedRoofCells.Add(nb);
                }
            }
        }
        else if (roofRenderers.ContainsKey(pCell))
        {
            // Player đứng dưới mái đơn lẻ -> làm mờ cụm mái liên thông gần đó
            var q = new Queue<Vector2Int>();
            q.Enqueue(pCell);
            activeFadedRoofCells.Add(pCell);
            while (q.Count > 0 && activeFadedRoofCells.Count < MAX_ROOM_CELLS)
            {
                var cur = q.Dequeue();
                for (int i = 0; i < Dir4.Length; i++)
                {
                    var nb = cur + Dir4[i];
                    if (roofRenderers.ContainsKey(nb) && activeFadedRoofCells.Add(nb))
                        q.Enqueue(nb);
                }
            }
        }
    }

    private void UpdateRoofFadeVisuals(float dt)
    {
        float fadeSpeed = dt / 0.25f;
        tempRoofKeys.Clear();
        foreach (var k in roofRenderers.Keys) tempRoofKeys.Add(k);

        for (int i = 0; i < tempRoofKeys.Count; i++)
        {
            Vector2Int cell = tempRoofKeys[i];
            if (!roofRenderers.TryGetValue(cell, out var sr) || sr == null) continue;

            float target = activeFadedRoofCells.Contains(cell) ? 0f : 1f;
            roofAlphas.TryGetValue(cell, out float cur);
            if (Mathf.Abs(cur - target) > 0.005f)
            {
                cur = Mathf.MoveTowards(cur, target, fadeSpeed);
                roofAlphas[cell] = cur;
                Color c = sr.color;
                c.a = cur;
                sr.color = c;
            }
        }
    }

    // ─── SAVE / LOAD ─────────────────────────────────────────────────────────

    public List<SurvivalBuildPieceSave> ExportState()
    {
        var list = new List<SurvivalBuildPieceSave>(TotalPieceCount);

        foreach (var kv in floorCells)
        {
            list.Add(new SurvivalBuildPieceSave
            {
                type = (int)kv.Value,
                cellX = kv.Key.x,
                cellY = kv.Key.y,
                hp = 0
            });
        }

        foreach (var kv in structurePieces)
        {
            if (kv.Value == null) continue;
            var save = new SurvivalBuildPieceSave
            {
                type = (int)kv.Value.PieceType,
                cellX = kv.Key.x,
                cellY = kv.Key.y,
                hp = kv.Value.CurrentMonsterHp
            };
            if (kv.Value.PieceType == SurvivalBuildPieceType.Chest)
            {
                var chest = kv.Value.GetComponent<SurvivalStorageChest>();
                if (chest != null) save.chestItems = chest.ExportItems();
            }
            list.Add(save);
        }

        foreach (var kv in roofRenderers)
        {
            list.Add(new SurvivalBuildPieceSave
            {
                type = (int)SurvivalBuildPieceType.RoofWood,
                cellX = kv.Key.x,
                cellY = kv.Key.y,
                hp = 0
            });
        }

        return list;
    }

    public void ImportState(List<SurvivalBuildPieceSave> savedPieces, bool hasBed, int bedX, int bedY)
    {
        EnsureContainersAndTiles();
        ClearAllBuiltPieces();

        if (savedPieces != null)
        {
            // Nạp Nền trước -> Công trình nổi -> Mái sau
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 0; i < savedPieces.Count; i++)
                {
                    var s = savedPieces[i];
                    if (s == null) continue;
                    var type = (SurvivalBuildPieceType)s.type;
                    var def = SurvivalBuildPieceDatabase.GetDef(type);

                    if (pass == 0 && !def.isFloor) continue;
                    if (pass == 1 && (def.isFloor || def.isRoof)) continue;
                    if (pass == 2 && !def.isRoof) continue;

                    Vector2Int cell = new Vector2Int(s.cellX, s.cellY);
                    PlacePiece(type, cell, consumeMaterials: false, saveNow: false, savedHp: s.hp);

                    if (type == SurvivalBuildPieceType.Chest && s.chestItems != null &&
                        structurePieces.TryGetValue(cell, out var p) && p != null)
                    {
                        var chest = p.GetComponent<SurvivalStorageChest>();
                        if (chest != null) chest.ImportItems(s.chestItems);
                    }
                }
            }
        }

        HasBedSpawn = hasBed;
        BedSpawnCell = new Vector2Int(bedX, bedY);
        RecomputeRooms();
    }

    private void ClearAllBuiltPieces()
    {
        if (floorTilemap != null)
        {
            foreach (var c in floorCells.Keys)
                floorTilemap.SetTile(new Vector3Int(c.x, c.y, 0), null);
        }
        floorCells.Clear();

        foreach (var p in structurePieces.Values)
        {
            if (p != null) Destroy(p.gameObject);
        }
        structurePieces.Clear();

        foreach (var r in roofRenderers.Values)
        {
            if (r != null) Destroy(r.gameObject);
        }
        roofRenderers.Clear();
        roofAlphas.Clear();
        rooms.Clear();
        cellToRoomId.Clear();
        shelteredCells.Clear();
    }
}
