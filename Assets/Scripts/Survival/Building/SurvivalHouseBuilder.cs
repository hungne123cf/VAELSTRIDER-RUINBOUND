using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

[Serializable]
public class BuiltHouseSave
{
    public int blueprintId;
    public int originX;
    public int originY;
    public bool completed;
}

public struct HouseRepairInfo
{
    public BuiltHouseSave house;
    public HouseBlueprintDef def;
    public int missingCount;
    public int damagedCount;
    public int woodCost;
    public int stoneCost;
    public bool NeedsRepair => missingCount > 0 || damagedCount > 0;
}

/// <summary>
/// Hệ Thống Xây Nhà Kiến Trúc Kết Hợp (Hybrid Real Layered + Dedicated Interior):
/// - Thi công thật 4 giai đoạn (Móng/Sàn -> Dựng Tường Mặt Tiền -> Lắp Cửa & Nội Thất -> Lợp Mái Dốc rơi xuống kèm bụi).
/// - Tách lớp thật 2D: Bóng đất (-445) -> Sàn (-440) -> Tường Mặt Tiền (AutoDepthSort đúng chiều sâu Y) -> Mái riêng (15500).
/// - Nhà Nhỏ (Chòi Gỗ, Tháp Đá, Nhà Kho): đi thẳng qua cửa vào trong ngoài map (chỉ ẩn lớp Mái riêng, lộ Giường & Rương thật).
/// - Nhà Lớn (Nhà Gỗ Lớn, Pháo Đài Đá, Biệt Thự Đá): bước vào cửa chính chuyển cảnh mượt vào Phòng Nội Thất riêng rộng đẹp (Pixel Crawler).
/// - Sửa từng phần hư hại (SỬA NHÀ) sau đêm Trăng Máu hoặc sét đánh.
/// </summary>
public class SurvivalHouseBuilder : MonoBehaviour
{
    public static SurvivalHouseBuilder Instance { get; private set; }

    private class HouseVisualRig
    {
        public GameObject root;
        public SpriteRenderer shadowSr;
        public SpriteRenderer facadeSr;
        public SpriteRenderer roofSr;
        public SpriteRenderer roofSnowSr;
        public SpriteRenderer[] crackRenderers;
        public GameObject damageBarRoot;
        public Image damageBarFill;
        public TextMeshProUGUI damageBarLabel;
        public Vector3 baseCenter;
        public Vector3 fullFacadeScale;
        public Vector3 fullRoofScale;
        public float currentRoofAlpha = 1f;
        public float currentIntegrity = 1f;
        public Color damageTint = Color.white;
        public float shakeTimer = 0f;
        public float smokeTimer = 0f;
        public SurvivalHouseInteriorRoom interiorRoom;
        public GameObject entryPortalObj;
    }

    private readonly List<BuiltHouseSave> builtHouses = new List<BuiltHouseSave>(16);
    private readonly HashSet<BuiltHouseSave> constructingNow = new HashSet<BuiltHouseSave>();
    private readonly Dictionary<BuiltHouseSave, HouseVisualRig> visualRigs = new Dictionary<BuiltHouseSave, HouseVisualRig>(16);

    private Transform cachedPlayerTf;
    private Camera cachedMainCam;
    private static Material sharedUnlitMat;

    // Popup sửa nhà khi chạm trực tiếp vào ngôi nhà đang bị hư hại
    private Canvas repairPopupCanvas;
    private GameObject repairPopupPanel;
    private TextMeshProUGUI repairTitleText;
    private TextMeshProUGUI repairDetailText;
    private TextMeshProUGUI repairConfirmBtnText;
    private TextMeshProUGUI repairDemolishBtnText;
    private HouseRepairInfo activeRepairInfo;
    public bool IsRepairPopupOpen => repairPopupPanel != null && repairPopupPanel.activeSelf;
    private static Sprite cachedShadowSprite;
    private static Sprite[] cachedCrackSprites;
    private int nextInteriorSlotIndex = 0;

    public IReadOnlyList<BuiltHouseSave> BuiltHouses => builtHouses;
    public bool IsAnyHouseConstructing => constructingNow.Count > 0;

    public static SurvivalHouseBuilder EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalHouseBuilder>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalHouseBuilder");
        Instance = go.AddComponent<SurvivalHouseBuilder>();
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
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (repairPopupCanvas != null) Destroy(repairPopupCanvas.gameObject);
    }

    public Vector3 GetHouseWorldCenter(BuiltHouseSave house)
    {
        var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)house.blueprintId);
        return new Vector3(house.originX + def.width * 0.5f, house.originY + def.height * 0.5f, 0f);
    }

    public Vector3 GetHouseFrontDoorWorldPos(BuiltHouseSave house)
    {
        if (house == null) return Vector3.zero;
        var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)house.blueprintId);
        int doorOffset = def.width / 2;
        if (def.layoutRows != null && def.height > 0 && def.height <= def.layoutRows.Length)
        {
            string bottomRow = def.layoutRows[def.height - 1];
            if (!string.IsNullOrEmpty(bottomRow))
            {
                int idx = bottomRow.IndexOf('D');
                if (idx >= 0) doorOffset = idx;
            }
        }
        return new Vector3(house.originX + doorOffset + 0.5f, house.originY - 0.55f, 0f);
    }

    public SurvivalInteractiveHouseDoor FindFrontDoorForHouse(BuiltHouseSave house)
    {
        if (house == null) return null;
        if (visualRigs.TryGetValue(house, out var rig) && rig != null && rig.root != null)
        {
            var doors = rig.root.GetComponentsInChildren<SurvivalInteractiveHouseDoor>(true);
            if (doors != null && doors.Length > 0 && doors[0] != null)
                return doors[0];
        }
        Vector3 doorPos = GetHouseFrontDoorWorldPos(house);
        var allDoors = FindObjectsByType<SurvivalInteractiveHouseDoor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        SurvivalInteractiveHouseDoor best = null;
        float bestDist = 2.5f;
        for (int i = 0; i < allDoors.Length; i++)
        {
            if (allDoors[i] == null) continue;
            float d = Vector2.Distance(allDoors[i].transform.position, doorPos);
            if (d < bestDist)
            {
                bestDist = d;
                best = allDoors[i];
            }
        }
        return best;
    }

    public SurvivalHouseInteriorRoom GetInteriorRoomForHouse(BuiltHouseSave house)
    {
        if (house != null && visualRigs.TryGetValue(house, out var rig) && rig != null)
            return rig.interiorRoom;
        return null;
    }

    /// <summary>
    /// Tìm Rương Đồ đầu tiên thuộc ngôi nhà (quét theo tọa độ trong phòng nội thất riêng trước,
    /// sau đó tới Rương trong lòng nhà ngoài trời — đảm bảo tìm trúng 100% Rương trong nhà!).
    /// </summary>
    public SurvivalStorageChest FindChestForHouse(BuiltHouseSave house)
    {
        if (house == null) return null;
        var allChests = FindObjectsByType<SurvivalStorageChest>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        if (visualRigs.TryGetValue(house, out var rig) && rig != null && rig.interiorRoom != null)
        {
            Vector2 bMin = rig.interiorRoom.BoundsMin;
            Vector2 bMax = rig.interiorRoom.BoundsMax;
            for (int i = 0; i < allChests.Length; i++)
            {
                var c = allChests[i];
                if (c == null) continue;
                Vector3 p = c.transform.position;
                if (p.x >= bMin.x && p.x <= bMax.x && p.y >= bMin.y && p.y <= bMax.y)
                    return c;
            }
        }

        var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)house.blueprintId);
        for (int i = 0; i < allChests.Length; i++)
        {
            var c = allChests[i];
            if (c == null) continue;
            Vector3 p = c.transform.position;
            if (p.x >= house.originX - 0.5f && p.x <= house.originX + def.width + 0.5f &&
                p.y >= house.originY - 0.5f && p.y <= house.originY + def.height + 0.5f)
                return c;
        }
        return null;
    }

    /// <summary>
    /// Tìm Giường Ngủ bên trong ngôi nhà (phòng nội thất riêng hoặc trong lòng nhà ngoài trời).
    /// </summary>
    public SurvivalBed FindBedForHouse(BuiltHouseSave house)
    {
        if (house == null) return null;
        var allBeds = FindObjectsByType<SurvivalBed>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        if (visualRigs.TryGetValue(house, out var rig) && rig != null && rig.interiorRoom != null)
        {
            Vector2 bMin = rig.interiorRoom.BoundsMin;
            Vector2 bMax = rig.interiorRoom.BoundsMax;
            for (int i = 0; i < allBeds.Length; i++)
            {
                var b = allBeds[i];
                if (b == null) continue;
                Vector3 p = b.transform.position;
                if (p.x >= bMin.x && p.x <= bMax.x && p.y >= bMin.y && p.y <= bMax.y)
                    return b;
            }
        }

        var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)house.blueprintId);
        for (int i = 0; i < allBeds.Length; i++)
        {
            var b = allBeds[i];
            if (b == null) continue;
            Vector3 p = b.transform.position;
            if (p.x >= house.originX - 0.5f && p.x <= house.originX + def.width + 0.5f &&
                p.y >= house.originY - 0.5f && p.y <= house.originY + def.height + 0.5f)
                return b;
        }
        return null;
    }

    public bool CanPlaceBlueprint(HouseBlueprintDef def, Vector2Int originCell)
    {
        if (def == null) return false;
        var grid = SurvivalBuildingGrid.EnsureInstance();
        if (grid == null) return false;
        if (SurvivalIndoorDoorPortal.IsPlayerIndoors) return false;

        int estimatedPieces = def.width * def.height * 2 + (def.width + def.height) * 2;
        if (grid.TotalPieceCount + estimatedPieces > SurvivalBuildPieceDatabase.MAX_TOTAL_PIECES)
            return false;

        for (int y = 0; y < def.height; y++)
        {
            for (int x = 0; x < def.width; x++)
            {
                Vector2Int c = new Vector2Int(originCell.x + x, originCell.y + y);
                if (grid.HasFloorAt(c) || grid.HasStructureAt(c) || grid.HasRoofAt(c))
                    return false;
                if (!grid.CanPlace(SurvivalBuildPieceType.WallWood, c))
                    return false;
            }
        }
        return true;
    }

    public bool StartBuildingBlueprint(HouseBlueprintDef def, Vector2Int originCell)
    {
        if (!CanPlaceBlueprint(def, originCell)) return false;
        if (!SurvivalHouseBlueprints.ConsumeMaterials(def)) return false;

        var record = new BuiltHouseSave
        {
            blueprintId = (int)def.id,
            originX = originCell.x,
            originY = originCell.y,
            completed = false
        };
        builtHouses.Add(record);
        StartCoroutine(ConstructHouseRoutine(record, def));

        SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
            $"ĐANG THI CÔNG {def.nameVi.ToUpper()} ({def.buildDurationSeconds:0.#}s)...",
            $"CONSTRUCTING {def.nameEn.ToUpper()} ({def.buildDurationSeconds:0.#}s)..."));
        return true;
    }

    /// <summary>
    /// Thi công thật 4 giai đoạn tách lớp:
    /// 0-25%: Bóng đất + Lát móng & sàn
    /// 25-55%: Dựng tường mặt tiền trồi lên từ nền + bụi công trường
    /// 55-80%: Lắp cửa & nội thất (Giường, Rương)
    /// 80-100%: Hạ mái dốc + ống khói từ trên xuống kèm hiệu ứng bụi hoàn thiện!
    /// </summary>
    private IEnumerator ConstructHouseRoutine(BuiltHouseSave record, HouseBlueprintDef def)
    {
        constructingNow.Add(record);
        var grid = SurvivalBuildingGrid.EnsureInstance();
        var entries = def.BuildEntries();
        Vector2Int origin = new Vector2Int(record.originX, record.originY);
        Vector3 center = GetHouseWorldCenter(record);

        GameObject barObj = CreateWorldProgressBar(center + new Vector3(0f, def.height * 0.5f + 0.55f, 0f), out Image fillImg, out TextMeshProUGUI pctTxt);
        var rig = SpawnOrGetVisualRig(record, def, forConstruction: true);

        float duration = Mathf.Max(2.0f, def.buildDurationSeconds);
        float elapsed = 0f;
        int placedIdx = 0;
        float soundTimer = 0f;
        bool dustStage2 = false, dustStage4 = false;

        while (elapsed < duration || placedIdx < entries.Count)
        {
            elapsed += Time.deltaTime;
            float p = Mathf.Clamp01(elapsed / duration);

            // Đặt dần các mảnh tường/cửa (nhà có Phòng Nội Thất riêng KHÔNG đặt nền XayDung_Nen ngoài trời để không bị lòi gạch xám sau mái/dưới cửa!)
            int targetIdx = Mathf.Min(entries.Count, Mathf.FloorToInt(p * entries.Count));
            while (placedIdx < targetIdx)
            {
                var e = entries[placedIdx];
                bool skipOutdoorFurniture = def.usesDedicatedInterior &&
                    (e.pieceType == SurvivalBuildPieceType.Bed ||
                     e.pieceType == SurvivalBuildPieceType.Chest ||
                     e.pieceType == SurvivalBuildPieceType.FloorWood ||
                     e.pieceType == SurvivalBuildPieceType.FloorStone);
                if (!skipOutdoorFurniture && grid != null)
                {
                    Vector2Int wc = origin + e.localCell;
                    grid.PlacePiece(e.pieceType, wc, consumeMaterials: false, saveNow: false);
                    var piece = grid.GetStructureAt(wc);
                    if (piece != null) piece.SetVisualAlpha(0f);
                }
                placedIdx++;
            }

            // Giai đoạn 1 (0..0.25): Bóng nền hiện dần
            if (rig.shadowSr != null)
                rig.shadowSr.color = new Color(0f, 0f, 0f, Mathf.Lerp(0.05f, 0.34f, Mathf.Clamp01(p / 0.25f)));

            // Giai đoạn 2 (0.25..0.55): Tường mặt tiền trồi dần từ dưới lên
            if (rig.facadeSr != null)
            {
                float uWall = Mathf.Clamp01((p - 0.22f) / 0.35f);
                rig.facadeSr.gameObject.SetActive(uWall > 0.01f);
                if (uWall > 0.01f)
                {
                    float ease = 1f - (1f - uWall) * (1f - uWall);
                    rig.facadeSr.transform.localScale = new Vector3(
                        rig.fullFacadeScale.x,
                        rig.fullFacadeScale.y * Mathf.Lerp(0.15f, 1f, ease),
                        1f);
                    rig.facadeSr.color = new Color(1f, 1f, 1f, Mathf.Lerp(0.4f, 1f, ease));
                    if (!dustStage2 && uWall > 0.3f)
                    {
                        dustStage2 = true;
                        SpawnBuildDustBurst(center + new Vector3(0f, -def.height * 0.25f, 0f), 8);
                    }
                }
            }

            // Giai đoạn 4 (0.76..1.0): Mái dốc hạ từ trên xuống khớp vào tường
            if (rig.roofSr != null)
            {
                float uRoof = Mathf.Clamp01((p - 0.76f) / 0.24f);
                rig.roofSr.gameObject.SetActive(uRoof > 0.01f);
                if (uRoof > 0.01f)
                {
                    float ease = 1f - (1f - uRoof) * (1f - uRoof);
                    rig.roofSr.transform.position = rig.baseCenter + new Vector3(0f, Mathf.Lerp(0.85f, 0f, ease), 0f);
                    rig.roofSr.color = new Color(1f, 1f, 1f, Mathf.Lerp(0.35f, 1f, ease));
                    if (!dustStage4 && uRoof > 0.85f)
                    {
                        dustStage4 = true;
                        SpawnBuildDustBurst(center, 12);
                    }
                }
            }

            soundTimer -= Time.deltaTime;
            if (soundTimer <= 0f)
            {
                soundTimer = 0.42f;
                if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();
            }

            if (fillImg != null) fillImg.fillAmount = p;
            if (pctTxt != null)
            {
                string stageLabel = p < 0.25f
                    ? LocalizationManager.T("LÁT MÓNG", "FOUNDATION")
                    : (p < 0.60f
                        ? LocalizationManager.T("DỰNG TƯỜNG", "WALLS")
                        : (p < 0.80f ? LocalizationManager.T("NỘI THẤT", "INTERIOR") : LocalizationManager.T("LỢP MÁI", "ROOFING")));
                pctTxt.text = $"{stageLabel} {Mathf.RoundToInt(p * 100f)}%";
            }

            yield return null;
        }

        if (barObj != null) Destroy(barObj);

        // Khóa trạng thái hoàn chỉnh 100%
        FinalizeCompletedHouse(record, def, rig, grid);
        constructingNow.Remove(record);

        if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
        SurvivalQuestEvents.Raise(SurvivalQuestEventType.BuildPiecePlaced, entries.Count, (int)def.id);
        SurvivalQuestEvents.Raise(SurvivalQuestEventType.RoomEnclosed, 1);

        SurvivalInventorySystem.Instance?.ShowToast(def.usesDedicatedInterior
            ? LocalizationManager.T(
                $"ĐÃ XÂY XONG {def.nameVi.ToUpper()}! Bước vào cửa chính để vào Phòng Nội Thất!",
                $"{def.nameEn.ToUpper()} COMPLETE! Walk through the front door to enter the Interior!")
            : LocalizationManager.T(
                $"ĐÃ XÂY XONG {def.nameVi.ToUpper()}! Đi qua cửa để trú ẩn, ngủ & cất đồ!",
                $"{def.nameEn.ToUpper()} COMPLETE! Step inside for shelter, bed & storage!"));

        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    private void FinalizeCompletedHouse(BuiltHouseSave record, HouseBlueprintDef def, HouseVisualRig rig, SurvivalBuildingGrid grid)
    {
        record.completed = true;
        Vector2Int origin = new Vector2Int(record.originX, record.originY);

        if (rig.shadowSr != null) rig.shadowSr.color = new Color(0f, 0f, 0f, 0.34f);
        if (rig.facadeSr != null)
        {
            rig.facadeSr.gameObject.SetActive(true);
            rig.facadeSr.transform.localScale = rig.fullFacadeScale;
            rig.facadeSr.color = Color.white;
        }
        if (rig.roofSr != null)
        {
            rig.roofSr.gameObject.SetActive(true);
            rig.roofSr.transform.position = rig.baseCenter;
            rig.roofSr.color = Color.white;
            rig.currentRoofAlpha = 1f;
        }

        if (grid != null)
        {
            // Dọn sạch các ô nền XayDung_Nen cũ còn sót dưới nhà có Phòng Nội Thất (khắc phục 100% mảng gạch xám lòi sau mái/dưới cửa!)
            if (def.usesDedicatedInterior)
            {
                var allCells = def.GetAllLocalCells();
                for (int i = 0; i < allCells.Count; i++)
                {
                    Vector2Int wc = origin + allCells[i];
                    if (grid.HasFloorAt(wc))
                        grid.RemoveFloorAt(wc, refund: false);
                }
            }
            grid.RegisterBlueprintRoofCells(origin, def.GetAllLocalCells());
            grid.RecomputeRooms();
            SetHouseInteriorPiecesAlpha(record, def, grid, 0f);
        }

        // Gắn Phòng Nội Thất riêng + Cổng vào & Cánh Cửa Đóng/Mở thủ công (bấm vào cửa để mở/đóng, không popup!)
        if (def.usesDedicatedInterior && rig.interiorRoom == null)
        {
            // StoneManor (Biệt Thự Đá) có 2 cửa ở Trái (originX + 2.55) & Phải (originX + 5.45), ở giữa là cửa sổ!
            // Các nhà còn lại có 1 cửa chính giữa (originX + def.width * 0.5f).
            float[] doorOffsetsX = def.id == SurvivalHouseBlueprintId.StoneManor
                ? new[] { 2.55f, 5.45f }
                : new[] { def.width * 0.5f };

            Vector3 primaryDoorWorldPos = new Vector3(record.originX + doorOffsetsX[0], record.originY + 0.52f, 0f);
            rig.interiorRoom = SurvivalHouseInteriorRoom.Create(nextInteriorSlotIndex++, def, primaryDoorWorldPos, transform);

            Sprite doorLeafSp = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/door_leaf_match", 22f)
                                ?? SurvivalBuildPieceDatabase.GetPrimarySprite(SurvivalBuildPieceType.DoorWood);
            int doorOrder = AutoDepthSort.GetSortingOrderForY(record.originY + 0.35f) + 5;

            for (int d = 0; d < doorOffsetsX.Length; d++)
            {
                Vector3 doorWorldPos = new Vector3(record.originX + doorOffsetsX[d], record.originY + 0.52f, 0f);

                GameObject portalObj = new GameObject(d == 0 ? "HouseEntryDoorPortal" : $"HouseEntryDoorPortal_{d}");
                portalObj.transform.SetParent(rig.root.transform, false);
                portalObj.transform.position = doorWorldPos;
                var col = portalObj.AddComponent<BoxCollider2D>();
                col.isTrigger = true;
                col.size = new Vector2(1.25f, 0.95f);

                var portal = portalObj.AddComponent<SurvivalIndoorDoorPortal>();
                portal.ConfigureForPlayerHouse(
                    rig.interiorRoom.EntranceSpawnPoint,
                    isIndoor: true,
                    def.nameVi.ToUpper(),
                    def.nameEn.ToUpper(),
                    rig.interiorRoom.BoundsMin,
                    rig.interiorRoom.BoundsMax);
                if (d == 0) rig.entryPortalObj = portalObj;

                // Gắn cánh cửa đóng/mở đồng bộ + addDarkBackplate: true để che kín cánh cửa vẽ sẵn trên facade (KHÔNG còn hiện 2 lớp cửa!)
                Vector3 doorLeafCenter = new Vector3(record.originX + doorOffsetsX[d], record.originY + 1.16f, 0f);
                var outdoorDoor = SurvivalInteractiveHouseDoor.AttachToDoor(
                    rig.root.transform,
                    doorLeafCenter,
                    doorLeafSp,
                    0.90f,
                    1.32f,
                    doorOrder,
                    col,
                    addDarkBackplate: true);

                // Đồng bộ 2 chiều giữa Cửa Ngoài và Cửa Trong Phòng -> mở cửa bên trong đi ra ngoài thì cửa ngoài vẫn ĐANG MỞ, không tự đóng!
                if (d == 0 && rig.interiorRoom.ExitDoor != null)
                {
                    outdoorDoor.LinkPairedDoor(rig.interiorRoom.ExitDoor);
                }
            }

            // Gắn ghế ngồi tương tác lên chiếc ghế băng gỗ trước hiên Nhà Gỗ Lớn (WoodCabin) — ép sortingOrder cao hơn mặt tiền nhà để nhân vật KHÔNG bị ẩn sau tường!
            if (def.id == SurvivalHouseBlueprintId.WoodCabin)
            {
                GameObject porchBench = new GameObject("OutdoorPorchBenchSeat");
                porchBench.transform.SetParent(rig.root.transform, false);
                porchBench.transform.position = new Vector3(record.originX + 5.25f, record.originY + 0.62f, 0f);
                int frontOrder = (rig.facadeSr != null ? rig.facadeSr.sortingOrder : doorOrder) + 12;
                SurvivalChair.Attach(porchBench, Vector3.zero, 1.35f, ChairFacing.Down, frontOrder);
            }
        }

        MinimapHUD.RefreshSurvivalMinimap();
    }

    // ─── KIỂM TRA HƯ HẠI & SỬA TỪNG PHẦN ────────────────────────────────────

    public bool TryFindDamagedHouseNear(Vector2 playerPos, float maxDist, out HouseRepairInfo info)
    {
        info = default;
        var grid = SurvivalBuildingGrid.Instance;
        if (grid == null || builtHouses.Count == 0) return false;

        float bestDistSq = maxDist * maxDist;
        bool found = false;

        for (int i = 0; i < builtHouses.Count; i++)
        {
            var h = builtHouses[i];
            if (h == null || !h.completed || constructingNow.Contains(h)) continue;
            Vector2 center = GetHouseWorldCenter(h);
            float dSq = (center - playerPos).sqrMagnitude;
            if (dSq > bestDistSq) continue;

            var candidate = EvaluateHouseDamage(h, grid);
            if (candidate.NeedsRepair)
            {
                bestDistSq = dSq;
                info = candidate;
                found = true;
            }
        }
        return found;
    }

    private HouseRepairInfo EvaluateHouseDamage(BuiltHouseSave house, SurvivalBuildingGrid grid)
    {
        var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)house.blueprintId);
        var entries = def.BuildEntries();
        Vector2Int origin = new Vector2Int(house.originX, house.originY);

        int missing = 0;
        int damaged = 0;
        int woodNeed = 0;
        int stoneNeed = 0;

        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (def.usesDedicatedInterior &&
                (e.pieceType == SurvivalBuildPieceType.Bed ||
                 e.pieceType == SurvivalBuildPieceType.Chest ||
                 e.pieceType == SurvivalBuildPieceType.FloorWood ||
                 e.pieceType == SurvivalBuildPieceType.FloorStone))
                continue;

            Vector2Int cell = origin + e.localCell;
            var pDef = SurvivalBuildPieceDatabase.GetDef(e.pieceType);

            bool isMissing = false;
            bool isDamaged = false;

            if (pDef.isFloor)
            {
                if (!grid.HasFloorAt(cell)) isMissing = true;
            }
            else if (!pDef.isRoof)
            {
                var piece = grid.GetStructureAt(cell);
                if (piece == null || piece.PieceType != e.pieceType)
                    isMissing = true;
                else if (piece.IsDamaged)
                    isDamaged = true;
            }

            if (isMissing)
            {
                missing++;
                if (pDef.cost != null)
                {
                    for (int k = 0; k < pDef.cost.Length; k++)
                    {
                        int partCost = Mathf.Max(1, (pDef.cost[k].amount + 1) / 2);
                        if (pDef.cost[k].item == SurvivalItemType.Wood) woodNeed += partCost;
                        else if (pDef.cost[k].item == SurvivalItemType.Iron) stoneNeed += partCost;
                    }
                }
            }
            else if (isDamaged)
            {
                damaged++;
                if (e.pieceType == SurvivalBuildPieceType.WallStone) stoneNeed += 1;
                else woodNeed += 1;
            }
        }

        return new HouseRepairInfo
        {
            house = house,
            def = def,
            missingCount = missing,
            damagedCount = damaged,
            woodCost = woodNeed,
            stoneCost = stoneNeed
        };
    }

    public bool RepairHouse(HouseRepairInfo info)
    {
        if (!info.NeedsRepair || info.house == null) return false;
        var grid = SurvivalBuildingGrid.EnsureInstance();
        var inv = SurvivalInventorySystem.Instance;
        if (grid == null || inv == null) return false;

        if (inv.GetCount(SurvivalItemType.Wood) < info.woodCost ||
            inv.GetCount(SurvivalItemType.Iron) < info.stoneCost)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
            inv.ShowToast(LocalizationManager.T(
                $"Thiếu nguyên liệu sửa! Cần {info.woodCost} Gỗ, {info.stoneCost} Đá.",
                $"Not enough materials! Need {info.woodCost} Wood, {info.stoneCost} Stone."));
            return false;
        }

        if (info.woodCost > 0) inv.ConsumeItem(SurvivalItemType.Wood, info.woodCost);
        if (info.stoneCost > 0) inv.ConsumeItem(SurvivalItemType.Iron, info.stoneCost);

        var entries = info.def.BuildEntries();
        Vector2Int origin = new Vector2Int(info.house.originX, info.house.originY);

        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (info.def.usesDedicatedInterior &&
                (e.pieceType == SurvivalBuildPieceType.Bed ||
                 e.pieceType == SurvivalBuildPieceType.Chest ||
                 e.pieceType == SurvivalBuildPieceType.FloorWood ||
                 e.pieceType == SurvivalBuildPieceType.FloorStone))
                continue;

            Vector2Int cell = origin + e.localCell;
            var pDef = SurvivalBuildPieceDatabase.GetDef(e.pieceType);

            if (pDef.isFloor)
            {
                if (!grid.HasFloorAt(cell))
                    grid.PlacePiece(e.pieceType, cell, consumeMaterials: false, saveNow: false);
            }
            else if (!pDef.isRoof)
            {
                var piece = grid.GetStructureAt(cell);
                if (piece == null)
                {
                    grid.PlacePiece(e.pieceType, cell, consumeMaterials: false, saveNow: false);
                    var np = grid.GetStructureAt(cell);
                    if (np != null) np.SetVisualAlpha(0f);
                }
                else if (piece.PieceType == e.pieceType && piece.IsDamaged)
                {
                    piece.RepairFull();
                }
            }
        }

        grid.RegisterBlueprintRoofCells(origin, info.def.GetAllLocalCells());
        grid.RecomputeRooms();
        if (visualRigs.TryGetValue(info.house, out var repRig) && repRig != null)
            RefreshHouseDamageVisuals(info.house, info.def, repRig, grid);
        SpawnBuildDustBurst(GetHouseWorldCenter(info.house), 10);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
        inv.ShowToast(LocalizationManager.T(
            $"ĐÃ SỬA XONG {info.def.nameVi.ToUpper()} (100% nguyên vẹn)!",
            $"REPAIRED {info.def.nameEn.ToUpper()} TO 100%!"));
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        return true;
    }

    // ─── HIỂN THỊ HƯ HẠI NGOÀI NHÀ (RUNG LẮC, VẾT NỨT, KHÓI, THANH ĐỘ BỀN, SẬP NHÀ) ───

    /// <summary>
    /// Được gọi ngay khi một mảnh tường/cửa của nhà bị chặt, quái đánh, sét đánh hoặc vỡ.
    /// Cập nhật ngay rung lắc mặt tiền, vết nứt, màu cũ/cháy xém, khói, thanh độ bền và sập nhà nếu 0%.
    /// </summary>
    public void NotifyHouseCellChanged(Vector2Int cell, bool isHit, bool isBroken)
    {
        if (builtHouses.Count == 0) return;
        var grid = SurvivalBuildingGrid.Instance;
        if (grid == null) return;

        for (int i = builtHouses.Count - 1; i >= 0; i--)
        {
            var h = builtHouses[i];
            if (h == null || !h.completed || constructingNow.Contains(h)) continue;
            var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)h.blueprintId);
            if (cell.x < h.originX || cell.x >= h.originX + def.width ||
                cell.y < h.originY || cell.y >= h.originY + def.height)
                continue;

            if (!visualRigs.TryGetValue(h, out var rig) || rig == null) continue;

            if (isHit || isBroken)
                rig.shakeTimer = 0.22f;

            RefreshHouseDamageVisuals(h, def, rig, grid);
            break;
        }
    }

    private float ComputeHouseIntegrity(BuiltHouseSave house, HouseBlueprintDef def, SurvivalBuildingGrid grid)
    {
        var entries = def.BuildEntries();
        Vector2Int origin = new Vector2Int(house.originX, house.originY);
        float totalWeight = 0f;
        float intactWeight = 0f;

        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (def.usesDedicatedInterior &&
                (e.pieceType == SurvivalBuildPieceType.Bed ||
                 e.pieceType == SurvivalBuildPieceType.Chest ||
                 e.pieceType == SurvivalBuildPieceType.FloorWood ||
                 e.pieceType == SurvivalBuildPieceType.FloorStone))
                continue;

            var pDef = SurvivalBuildPieceDatabase.GetDef(e.pieceType);
            if (pDef.isFloor || pDef.isRoof) continue;

            totalWeight += 1f;
            var piece = grid.GetStructureAt(origin + e.localCell);
            if (piece != null && piece.PieceType == e.pieceType)
                intactWeight += piece.HealthRatio;
        }

        return totalWeight > 0.01f ? Mathf.Clamp01(intactWeight / totalWeight) : 1f;
    }

    private void RefreshHouseDamageVisuals(BuiltHouseSave house, HouseBlueprintDef def, HouseVisualRig rig, SurvivalBuildingGrid grid)
    {
        if (house == null || rig == null || grid == null) return;

        float integrity = ComputeHouseIntegrity(house, def, grid);
        rig.currentIntegrity = integrity;

        // Nếu đã phá hết toàn bộ tường/cửa (0%) -> nhà sập hoàn toàn!
        if (integrity <= 0.001f)
        {
            CollapseDestroyedHouse(house, def, rig, grid);
            return;
        }

        // 1. Màu xỉn / bám bụi / cháy xém theo mức độ hư hại
        if (integrity >= 0.995f)
            rig.damageTint = Color.white;
        else if (integrity >= 0.70f)
            rig.damageTint = new Color(0.90f, 0.86f, 0.82f, 1f);
        else if (integrity >= 0.35f)
            rig.damageTint = new Color(0.76f, 0.70f, 0.65f, 1f);
        else
            rig.damageTint = new Color(0.60f, 0.52f, 0.48f, 1f);

        ApplyRigTintAndAlpha(rig, flashAmount: 0f);

        // 2. Độ nghiêng nhẹ của mái khi hư hại nặng (< 35%)
        if (rig.roofSr != null)
        {
            float tiltZ = integrity < 0.35f ? -2.6f : (integrity < 0.65f ? -1.0f : 0f);
            rig.roofSr.transform.localRotation = Quaternion.Euler(0f, 0f, tiltZ);
        }

        // 3. Hiển thị 1 / 2 / 3 lớp vết nứt trên mặt tiền & mái
        if (rig.crackRenderers != null)
        {
            bool show1 = integrity < 0.995f;
            bool show2 = integrity < 0.70f;
            bool show3 = integrity < 0.38f;
            if (rig.crackRenderers.Length > 0 && rig.crackRenderers[0] != null) rig.crackRenderers[0].gameObject.SetActive(show1);
            if (rig.crackRenderers.Length > 1 && rig.crackRenderers[1] != null) rig.crackRenderers[1].gameObject.SetActive(show2);
            if (rig.crackRenderers.Length > 2 && rig.crackRenderers[2] != null) rig.crackRenderers[2].gameObject.SetActive(show3);
        }

        // 4. Thanh độ bền nhỏ phía trên mái (chỉ hiện khi nhà bị hư < 100%)
        if (rig.damageBarRoot != null)
        {
            bool showBar = integrity < 0.995f;
            rig.damageBarRoot.SetActive(showBar);
            if (showBar)
            {
                int pct = Mathf.Clamp(Mathf.RoundToInt(integrity * 100f), 1, 99);
                if (rig.damageBarFill != null)
                {
                    rig.damageBarFill.fillAmount = integrity;
                    rig.damageBarFill.color = integrity < 0.35f
                        ? new Color(0.92f, 0.24f, 0.20f)
                        : (integrity < 0.70f ? new Color(0.95f, 0.62f, 0.16f) : new Color(0.88f, 0.82f, 0.26f));
                }
                if (rig.damageBarLabel != null)
                {
                    rig.damageBarLabel.text = integrity < 0.35f
                        ? LocalizationManager.T($"NGUY CẤP {pct}%", $"CRITICAL {pct}%")
                        : LocalizationManager.T($"HƯ HẠI {pct}%", $"DAMAGED {pct}%");
                }
            }
        }
    }

    private void ApplyRigTintAndAlpha(HouseVisualRig rig, float flashAmount)
    {
        if (rig == null) return;
        Color baseTint = Color.Lerp(rig.damageTint, new Color(1f, 0.58f, 0.48f, 1f), Mathf.Clamp01(flashAmount));
        if (rig.facadeSr != null)
        {
            float fa = rig.facadeSr.color.a;
            rig.facadeSr.color = new Color(baseTint.r, baseTint.g, baseTint.b, fa);
        }
        if (rig.roofSr != null)
        {
            float ra = rig.roofSr.color.a;
            rig.roofSr.color = new Color(baseTint.r, baseTint.g, baseTint.b, ra);
        }
    }

    private void CollapseDestroyedHouse(BuiltHouseSave house, HouseBlueprintDef def, HouseVisualRig rig, SurvivalBuildingGrid grid)
    {
        Vector3 center = GetHouseWorldCenter(house);
        SpawnBuildDustBurst(center, 18);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();

        // Nếu bên trong phòng nội thất có rương chứa đồ -> rơi lại đồ tại nền nhà để không mất oan
        if (rig.interiorRoom != null)
        {
            var chests = rig.interiorRoom.GetComponentsInChildren<SurvivalStorageChest>(true);
            for (int i = 0; i < chests.Length; i++)
            {
                if (chests[i] != null)
                {
                    chests[i].transform.position = center;
                    chests[i].DropAllStoredItemsOnBreak();
                }
            }
            Destroy(rig.interiorRoom.gameObject);
        }

        if (rig.root != null) Destroy(rig.root);
        visualRigs.Remove(house);
        builtHouses.Remove(house);

        Vector2Int origin = new Vector2Int(house.originX, house.originY);
        grid.UnregisterBlueprintRoofAndFloorCells(origin, def.GetAllLocalCells());
        MinimapHUD.RefreshSurvivalMinimap();

        SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
            $"{def.nameVi.ToUpper()} ĐÃ BỊ PHÁ SẬP HOÀN TOÀN!",
            $"{def.nameEn.ToUpper()} COLLAPSED COMPLETELY!"));
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    // ─── SAVE / LOAD ─────────────────────────────────────────────────────────

    public List<BuiltHouseSave> ExportHouses()
    {
        var list = new List<BuiltHouseSave>(builtHouses.Count);
        for (int i = 0; i < builtHouses.Count; i++)
        {
            var h = builtHouses[i];
            if (h == null) continue;
            list.Add(new BuiltHouseSave
            {
                blueprintId = h.blueprintId,
                originX = h.originX,
                originY = h.originY,
                completed = true
            });
        }
        return list;
    }

    public void ImportHouses(List<BuiltHouseSave> saved)
    {
        foreach (var rig in visualRigs.Values)
        {
            if (rig != null)
            {
                if (rig.root != null) Destroy(rig.root);
                if (rig.interiorRoom != null) Destroy(rig.interiorRoom.gameObject);
            }
        }
        visualRigs.Clear();
        builtHouses.Clear();
        nextInteriorSlotIndex = 0;

        if (saved == null) return;
        var grid = SurvivalBuildingGrid.EnsureInstance();

        for (int i = 0; i < saved.Count; i++)
        {
            var h = saved[i];
            if (h == null) continue;
            builtHouses.Add(h);
            var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)h.blueprintId);
            var rig = SpawnOrGetVisualRig(h, def, forConstruction: false);
            FinalizeCompletedHouse(h, def, rig, grid);
            RefreshHouseDamageVisuals(h, def, rig, grid);
        }
    }

    private HouseVisualRig SpawnOrGetVisualRig(BuiltHouseSave record, HouseBlueprintDef def, bool forConstruction)
    {
        if (visualRigs.TryGetValue(record, out var existing) && existing != null && existing.root != null)
            return existing;

        if (sharedUnlitMat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (sh != null) sharedUnlitMat = new Material(sh);
        }

        Vector3 center = GetHouseWorldCenter(record);
        GameObject root = new GameObject($"HouseRig_{def.id}_{record.originX}_{record.originY}");
        root.transform.SetParent(transform, false);
        root.transform.position = center;

        var rig = new HouseVisualRig { root = root, baseCenter = center };

        // 1. Bóng đất nền (-445) giúp nhà đứng bám chắc xuống thảm cỏ
        GameObject shObj = new GameObject("GroundShadow");
        shObj.transform.SetParent(root.transform, false);
        shObj.transform.localPosition = new Vector3(0f, -def.height * 0.44f, 0f);
        rig.shadowSr = shObj.AddComponent<SpriteRenderer>();
        rig.shadowSr.sprite = GetGroundShadowSprite();
        if (sharedUnlitMat != null) rig.shadowSr.material = sharedUnlitMat;
        rig.shadowSr.sortingOrder = -445;
        rig.shadowSr.color = new Color(0f, 0f, 0f, forConstruction ? 0.08f : 0.34f);
        shObj.transform.localScale = new Vector3(def.width * 0.96f, 0.95f, 1f);

        // 2. Lớp Tường Mặt Tiền + Cửa Sổ (AutoDepthSort đúng chiều sâu Y — Player đi trước mặt nhà sẽ đứng TRƯỚC tường!)
        GameObject facObj = new GameObject("FrontFacadeLayer");
        facObj.transform.SetParent(root.transform, false);
        facObj.transform.position = center;
        rig.facadeSr = facObj.AddComponent<SpriteRenderer>();
        rig.facadeSr.sprite = SurvivalHouseBlueprints.GetFacadeSprite(def.id);
        if (sharedUnlitMat != null) rig.facadeSr.material = sharedUnlitMat;
        rig.facadeSr.sortingOrder = AutoDepthSort.GetSortingOrderForY(record.originY + 0.35f);
        rig.fullFacadeScale = ComputeFitScale(rig.facadeSr.sprite, def.width, def.height);
        facObj.transform.localScale = rig.fullFacadeScale;
        facObj.SetActive(!forConstruction);

        // 3. Lớp Mái Dốc + Ống Khói riêng biệt (sortingOrder = 15500 — tự ẩn riêng khi bước vào Nhà Nhỏ!)
        Sprite roofSp = SurvivalHouseBlueprints.GetRoofSprite(def.id);
        if (roofSp != null)
        {
            GameObject roofObj = new GameObject("PitchedRoofLayer");
            roofObj.transform.SetParent(root.transform, false);
            roofObj.transform.position = center;
            rig.roofSr = roofObj.AddComponent<SpriteRenderer>();
            rig.roofSr.sprite = roofSp;
            if (sharedUnlitMat != null) rig.roofSr.material = sharedUnlitMat;
            rig.roofSr.sortingOrder = 15500;
            rig.fullRoofScale = ComputeFitScale(roofSp, def.width, def.height);
            roofObj.transform.localScale = rig.fullRoofScale;
            roofObj.SetActive(!forConstruction);

            // Lớp tuyết phủ KHỚP CHÍNH XÁC 100% từng pixel của riêng phần Mái (KHÔNG bao giờ lem xuống tường/cửa sổ!)
            string snowRoofPath = !string.IsNullOrEmpty(def.roofSpritePath)
                ? def.roofSpritePath.Replace("/roof_", "/roof_snow_")
                : null;
            Sprite snowRoofSp = !string.IsNullOrEmpty(snowRoofPath)
                ? SurvivalBuildPieceDatabase.SafeLoadSprite(snowRoofPath, 32f)
                : null;
            if (snowRoofSp != null)
            {
                GameObject snowCapObj = new GameObject("WinterRoofSnowCap");
                snowCapObj.transform.SetParent(roofObj.transform, false);
                snowCapObj.transform.localPosition = Vector3.zero;
                float sx = snowRoofSp.bounds.size.x > 0.01f ? roofSp.bounds.size.x / snowRoofSp.bounds.size.x : 1f;
                float sy = snowRoofSp.bounds.size.y > 0.01f ? roofSp.bounds.size.y / snowRoofSp.bounds.size.y : 1f;
                snowCapObj.transform.localScale = new Vector3(sx, sy, 1f);
                rig.roofSnowSr = snowCapObj.AddComponent<SpriteRenderer>();
                rig.roofSnowSr.sprite = snowRoofSp;
                if (sharedUnlitMat != null) rig.roofSnowSr.material = sharedUnlitMat;
                rig.roofSnowSr.sortingOrder = 15505;
                rig.roofSnowSr.color = new Color(1f, 1f, 1f, 0f);
                snowCapObj.SetActive(false);
            }
        }

        // 4. 3 lớp vết nứt hư hại (chỉ bật dần khi nhà bị đập / quái Trăng Máu phá / sét đánh)
        rig.crackRenderers = new SpriteRenderer[3];
        Vector3[] crackOffsets =
        {
            new Vector3(-def.width * 0.22f, -def.height * 0.08f, 0f),
            new Vector3(def.width * 0.24f,  def.height * 0.06f, 0f),
            new Vector3(0.05f,              def.height * 0.22f, 0f)
        };
        int[] crackOrders = { 15510, 15511, 15512 };
        for (int c = 0; c < 3; c++)
        {
            GameObject crackObj = new GameObject($"DamageCrack_{c}");
            crackObj.transform.SetParent(root.transform, false);
            crackObj.transform.localPosition = crackOffsets[c];
            var csr = crackObj.AddComponent<SpriteRenderer>();
            csr.sprite = GetCrackSprite(c);
            if (sharedUnlitMat != null) csr.material = sharedUnlitMat;
            csr.sortingOrder = crackOrders[c];
            float sz = Mathf.Clamp(Mathf.Min(def.width, def.height) * 0.34f, 1.15f, 1.85f);
            crackObj.transform.localScale = new Vector3(sz, sz, 1f);
            crackObj.SetActive(false);
            rig.crackRenderers[c] = csr;
        }

        // 5. Thanh độ bền nhỏ phía trên mái (ẩn hoàn toàn khi nhà nguyên vẹn 100%)
        rig.damageBarRoot = CreateWorldProgressBar(
            center + new Vector3(0f, def.height * 0.5f + 0.42f, 0f),
            out rig.damageBarFill,
            out rig.damageBarLabel);
        rig.damageBarRoot.transform.SetParent(root.transform, true);
        rig.damageBarRoot.SetActive(false);

        visualRigs[record] = rig;
        return rig;
    }

    private static Vector3 ComputeFitScale(Sprite sp, float w, float h)
    {
        if (sp == null || sp.bounds.size.x <= 0.01f || sp.bounds.size.y <= 0.01f)
            return Vector3.one;
        return new Vector3(w / sp.bounds.size.x, h / sp.bounds.size.y, 1f);
    }

    private void Update()
    {
        if (builtHouses.Count == 0 || !SurvivalWorldSaveManager.IsSurvivalScene()) return;

        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayerTf = p.transform;
            else return;
        }

        Vector3 pPos = cachedPlayerTf.position;
        float fadeSpeed = Time.deltaTime / 0.24f;

        if (!SurvivalIndoorDoorPortal.IsPlayerIndoors)
            HandleDamagedHouseTap();

        for (int i = 0; i < builtHouses.Count; i++)
        {
            var h = builtHouses[i];
            if (h == null || !h.completed || constructingNow.Contains(h)) continue;
            if (!visualRigs.TryGetValue(h, out var rig) || rig == null) continue;

            var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)h.blueprintId);

            // 1. Hiệu ứng rung lắc + chớp đỏ khi nhà vừa bị đập / quái đánh
            if (rig.shakeTimer > 0f)
            {
                rig.shakeTimer = Mathf.Max(0f, rig.shakeTimer - Time.deltaTime);
                float u = rig.shakeTimer / 0.22f;
                float shakeX = Mathf.Sin(u * 42f) * 0.085f * u;
                if (rig.facadeSr != null) rig.facadeSr.transform.position = rig.baseCenter + new Vector3(shakeX, 0f, 0f);
                if (rig.roofSr != null) rig.roofSr.transform.position = rig.baseCenter + new Vector3(shakeX * 1.15f, 0f, 0f);
                ApplyRigTintAndAlpha(rig, flashAmount: u * 0.75f);
                if (rig.shakeTimer <= 0.001f)
                {
                    if (rig.facadeSr != null) rig.facadeSr.transform.position = rig.baseCenter;
                    if (rig.roofSr != null) rig.roofSr.transform.position = rig.baseCenter;
                    ApplyRigTintAndAlpha(rig, flashAmount: 0f);
                }
            }

            // 2. Bốc khói hư hại nhẹ khi độ bền < 70% (và khói đen dày hơn khi < 35%)
            if (rig.currentIntegrity < 0.70f && !SurvivalIndoorDoorPortal.IsPlayerIndoors)
            {
                rig.smokeTimer -= Time.deltaTime;
                if (rig.smokeTimer <= 0f)
                {
                    bool critical = rig.currentIntegrity < 0.35f;
                    rig.smokeTimer = critical ? 0.42f : 0.85f;
                    SpawnDamageSmokePuff(
                        rig.baseCenter + new Vector3(UnityEngine.Random.Range(-def.width * 0.28f, def.width * 0.28f), def.height * 0.18f, 0f),
                        critical);
                }
            }

            // 3. Đồng bộ bóng đổ ngôi nhà theo hướng Mặt Trời
            if (rig.shadowSr != null && SurvivalSunShadowSystem.Instance != null)
            {
                float sunOffX = SurvivalSunShadowSystem.CurrentShadowDirX * (def.width * 0.14f);
                rig.shadowSr.transform.localPosition = new Vector3(sunOffX, -def.height * 0.44f, 0f);
                float lenMul = Mathf.Lerp(0.96f, 1.16f, Mathf.Clamp01(SurvivalSunShadowSystem.CurrentShadowLength - 0.7f));
                rig.shadowSr.transform.localScale = new Vector3(def.width * lenMul, 1.05f, 1f);
                rig.shadowSr.color = new Color(0.04f, 0.07f, 0.14f, Mathf.Clamp(SurvivalSunShadowSystem.CurrentShadowAlpha * 0.92f, 0.16f, 0.42f));
            }

            // 4. Tuyết đọng trắng dần trên đúng phần mái nhà mùa Đông (tự tan khi sang Xuân)
            if (rig.roofSnowSr != null)
            {
                float snowCov = SurvivalIndoorDoorPortal.IsPlayerIndoors ? 0f : SurvivalWinterSnowSystem.SnowCoverage;
                bool showRoofSnow = snowCov > 0.08f && rig.currentRoofAlpha > 0.1f;
                if (rig.roofSnowSr.gameObject.activeSelf != showRoofSnow)
                    rig.roofSnowSr.gameObject.SetActive(showRoofSnow);
                if (showRoofSnow)
                    rig.roofSnowSr.color = new Color(1f, 1f, 1f, Mathf.Clamp01(snowCov * 0.92f) * rig.currentRoofAlpha);
            }

            if (rig.roofSr == null || def.usesDedicatedInterior) continue;

            // Nhà Nhỏ: khi Player bước qua cửa vào trong -> CHỈ làm mờ lớp Mái (tường mặt tiền dịu nhẹ) và hiện nội thất thật!
            bool playerInside =
                pPos.x >= h.originX + 0.20f && pPos.x <= h.originX + def.width - 0.20f &&
                pPos.y >= h.originY + 0.20f && pPos.y <= h.originY + def.height - 0.20f;

            float targetAlpha = playerInside ? 0f : 1f;
            if (Mathf.Abs(rig.currentRoofAlpha - targetAlpha) > 0.005f)
            {
                rig.currentRoofAlpha = Mathf.MoveTowards(rig.currentRoofAlpha, targetAlpha, fadeSpeed);
                Color t = rig.damageTint;
                rig.roofSr.color = new Color(t.r, t.g, t.b, rig.currentRoofAlpha);
                if (rig.facadeSr != null)
                    rig.facadeSr.color = new Color(t.r, t.g, t.b, Mathf.Lerp(0.22f, 1f, rig.currentRoofAlpha));
                if (SurvivalBuildingGrid.Instance != null)
                    SetHouseInteriorPiecesAlpha(h, def, SurvivalBuildingGrid.Instance, 1f - rig.currentRoofAlpha);
            }
        }
    }

    private void SpawnDamageSmokePuff(Vector3 pos, bool critical)
    {
        GameObject puff = new GameObject("HouseDamageSmoke");
        puff.transform.position = pos;
        var sr = puff.AddComponent<SpriteRenderer>();
        sr.sprite = ProceduralSpriteUtility.GetSoftCircleSprite();
        if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
        sr.color = critical
            ? new Color(0.16f, 0.14f, 0.14f, 0.62f)
            : new Color(0.45f, 0.43f, 0.40f, 0.45f);
        sr.sortingOrder = 15650;
        float sz = UnityEngine.Random.Range(0.32f, critical ? 0.68f : 0.50f);
        puff.transform.localScale = new Vector3(sz, sz, 1f);
        var rb = puff.AddComponent<Rigidbody2D>();
        rb.gravityScale = 0f;
        rb.linearVelocity = new Vector2(UnityEngine.Random.Range(-0.28f, 0.35f), UnityEngine.Random.Range(0.75f, 1.35f));
        Destroy(puff, 0.85f);
    }

    private static Sprite GetCrackSprite(int variant)
    {
        if (cachedCrackSprites == null)
        {
            cachedCrackSprites = new Sprite[3];
            for (int v = 0; v < 3; v++)
            {
                const int sz = 32;
                Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Point;
                Color[] px = new Color[sz * sz];
                for (int i = 0; i < px.Length; i++) px[i] = Color.clear;

                Color dark = new Color(0.08f, 0.05f, 0.04f, 0.92f);
                Color mid = new Color(0.24f, 0.17f, 0.14f, 0.72f);

                System.Action<int, int, int, int> drawLine = (x0, y0, x1, y1) =>
                {
                    int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
                    int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
                    int err = dx + dy;
                    while (true)
                    {
                        if (x0 >= 0 && x0 < sz && y0 >= 0 && y0 < sz)
                        {
                            px[y0 * sz + x0] = dark;
                            if (x0 + 1 < sz && px[y0 * sz + (x0 + 1)].a < 0.1f)
                                px[y0 * sz + (x0 + 1)] = mid;
                        }
                        if (x0 == x1 && y0 == y1) break;
                        int e2 = 2 * err;
                        if (e2 >= dy) { err += dy; x0 += sx; }
                        if (e2 <= dx) { err += dx; y0 += sy; }
                    }
                };

                if (v == 0)
                {
                    drawLine(6, 28, 13, 20);
                    drawLine(13, 20, 11, 13);
                    drawLine(11, 13, 21, 5);
                    drawLine(13, 20, 22, 18);
                }
                else if (v == 1)
                {
                    drawLine(25, 27, 17, 19);
                    drawLine(17, 19, 20, 11);
                    drawLine(20, 11, 10, 4);
                    drawLine(17, 19, 8, 16);
                }
                else
                {
                    drawLine(16, 29, 14, 21);
                    drawLine(14, 21, 22, 14);
                    drawLine(22, 14, 15, 6);
                    drawLine(14, 21, 6, 15);
                    drawLine(22, 14, 28, 10);
                }

                tex.SetPixels(px);
                tex.Apply(false, false);
                cachedCrackSprites[v] = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 32f);
            }
        }
        return cachedCrackSprites[Mathf.Clamp(variant, 0, 2)];
    }

    private static void SetHouseInteriorPiecesAlpha(BuiltHouseSave h, HouseBlueprintDef def, SurvivalBuildingGrid grid, float alpha)
    {
        for (int y = 0; y < def.height; y++)
        {
            for (int x = 0; x < def.width; x++)
            {
                var piece = grid.GetStructureAt(new Vector2Int(h.originX + x, h.originY + y));
                if (piece != null)
                {
                    // Giữ Giường & Rương hiện rõ bên trong khi mái mờ đi, tường mặt tiền giữ gọn
                    piece.SetVisualAlpha(alpha);
                }
            }
        }
    }

    private void SpawnBuildDustBurst(Vector3 center, int count)
    {
        for (int i = 0; i < count; i++)
        {
            GameObject puff = new GameObject("BuildDust");
            puff.transform.position = center + new Vector3(UnityEngine.Random.Range(-1.4f, 1.4f), UnityEngine.Random.Range(-0.8f, 0.8f), 0f);
            var sr = puff.AddComponent<SpriteRenderer>();
            sr.sprite = ProceduralSpriteUtility.GetSoftCircleSprite();
            if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
            sr.color = new Color(0.92f, 0.86f, 0.72f, 0.72f);
            sr.sortingOrder = 15800;
            float sz = UnityEngine.Random.Range(0.28f, 0.56f);
            puff.transform.localScale = new Vector3(sz, sz, 1f);
            var rb = puff.AddComponent<Rigidbody2D>();
            rb.gravityScale = 0f;
            rb.linearVelocity = new Vector2(UnityEngine.Random.Range(-1.2f, 1.2f), UnityEngine.Random.Range(0.4f, 1.6f));
            Destroy(puff, 0.45f);
        }
    }

    private static Sprite GetGroundShadowSprite()
    {
        if (cachedShadowSprite != null) return cachedShadowSprite;
        Texture2D tex = new Texture2D(32, 16, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        Color[] px = new Color[32 * 16];
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                float dx = (x - 15.5f) / 15.5f;
                float dy = (y - 7.5f) / 7.5f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                px[y * 32 + x] = new Color(1f, 1f, 1f, a * a);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, false);
        cachedShadowSprite = Sprite.Create(tex, new Rect(0, 0, 32, 16), new Vector2(0.5f, 0.5f), 16f);
        return cachedShadowSprite;
    }

    private GameObject CreateWorldProgressBar(Vector3 worldPos, out Image fillImg, out TextMeshProUGUI pctTxt)
    {
        GameObject root = new GameObject("HouseBuildProgress_WorldCanvas");
        root.transform.position = worldPos;
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 16300;
        var rt = root.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(260f, 54f);
        root.transform.localScale = new Vector3(0.012f, 0.012f, 1f);

        GameObject bgObj = new GameObject("Bg", typeof(RectTransform));
        bgObj.transform.SetParent(root.transform, false);
        var bgRt = bgObj.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;
        var bgImg = bgObj.AddComponent<Image>();
        bgImg.color = new Color(0.08f, 0.08f, 0.10f, 0.88f);

        GameObject fillObj = new GameObject("Fill", typeof(RectTransform));
        fillObj.transform.SetParent(bgObj.transform, false);
        var fRt = fillObj.GetComponent<RectTransform>();
        fRt.anchorMin = new Vector2(0f, 0f);
        fRt.anchorMax = new Vector2(1f, 0.40f);
        fRt.offsetMin = new Vector2(4f, 4f);
        fRt.offsetMax = new Vector2(-4f, 0f);
        fillImg = fillObj.AddComponent<Image>();
        fillImg.color = new Color(0.28f, 0.82f, 0.42f, 1f);
        fillImg.type = Image.Type.Filled;
        fillImg.fillMethod = Image.FillMethod.Horizontal;
        fillImg.fillAmount = 0f;

        GameObject tObj = new GameObject("Label", typeof(RectTransform));
        tObj.transform.SetParent(bgObj.transform, false);
        var tRt = tObj.GetComponent<RectTransform>();
        tRt.anchorMin = new Vector2(0f, 0.40f);
        tRt.anchorMax = new Vector2(1f, 1f);
        tRt.offsetMin = new Vector2(4f, 0f);
        tRt.offsetMax = new Vector2(-4f, -2f);
        pctTxt = tObj.AddComponent<TextMeshProUGUI>();
        pctTxt.fontSize = 19f;
        pctTxt.fontStyle = FontStyles.Bold;
        pctTxt.color = new Color(1f, 0.95f, 0.78f);
        pctTxt.alignment = TextAlignmentOptions.Center;

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(root);
        return root;
    }

    // ─── CHẠM TRỰC TIẾP VÀO NHÀ HƯ HẠI -> HIỆN POPUP SỬA & GIÁ SỬA ──────────

    private void HandleDamagedHouseTap()
    {
        if (PlayerHealth.IsPlayerDead || Time.timeScale <= 0.001f) return;
        if (IsRepairPopupOpen) return;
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

        for (int i = 0; i < builtHouses.Count; i++)
        {
            var h = builtHouses[i];
            if (h == null || !h.completed || constructingNow.Contains(h)) continue;
            if (!visualRigs.TryGetValue(h, out var rig) || rig == null) continue;
            if (rig.currentIntegrity >= 0.995f) continue; // Chỉ mở popup với ngôi nhà đang bị hư hại!

            Vector3 doorPos = GetHouseFrontDoorWorldPos(h);
            if (Vector2.Distance(wp, doorPos + new Vector3(0f, 0.7f, 0f)) <= 1.05f) continue;

            var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)h.blueprintId);
            bool hitHouse = wp.x >= h.originX - 0.3f && wp.x <= h.originX + def.width + 0.3f &&
                            wp.y >= h.originY - 0.2f && wp.y <= h.originY + def.height + 1.4f;
            if (!hitHouse) continue;

            if (TryFindDamagedHouseNear(GetHouseWorldCenter(h), 4.5f, out HouseRepairInfo info) && info.NeedsRepair)
            {
                OpenRepairPopup(info, Mathf.RoundToInt((1f - rig.currentIntegrity) * 100f));
                return;
            }
        }
    }

    private void EnsureRepairPopupBuilt()
    {
        if (repairPopupPanel != null) return;

        GameObject cObj = new GameObject("HouseRepairPopup_Canvas");
        repairPopupCanvas = cObj.AddComponent<Canvas>();
        repairPopupCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        repairPopupCanvas.sortingOrder = 135;

        var scaler = cObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        cObj.AddComponent<GraphicRaycaster>();

        repairPopupPanel = new GameObject("RepairBackdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        repairPopupPanel.transform.SetParent(cObj.transform, false);
        var bRt = repairPopupPanel.GetComponent<RectTransform>();
        bRt.anchorMin = Vector2.zero; bRt.anchorMax = Vector2.one;
        bRt.offsetMin = Vector2.zero; bRt.offsetMax = Vector2.zero;
        repairPopupPanel.GetComponent<Image>().color = new Color(0.04f, 0.03f, 0.02f, 0.62f);

        GameObject card = new GameObject("RepairCard", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        card.transform.SetParent(repairPopupPanel.transform, false);
        var cRt = card.GetComponent<RectTransform>();
        cRt.anchorMin = new Vector2(0.5f, 0.5f); cRt.anchorMax = new Vector2(0.5f, 0.5f); cRt.pivot = new Vector2(0.5f, 0.5f);
        cRt.sizeDelta = new Vector2(790f, 365f);
        card.GetComponent<Image>().color = new Color(0.94f, 0.89f, 0.78f, 0.98f);
        var ol = card.AddComponent<Outline>();
        ol.effectColor = new Color(0.28f, 0.18f, 0.10f, 1f);
        ol.effectDistance = new Vector2(4f, -4f);

        GameObject titleObj = new GameObject("Title", typeof(RectTransform), typeof(CanvasRenderer));
        titleObj.transform.SetParent(card.transform, false);
        var tRt = titleObj.GetComponent<RectTransform>();
        tRt.anchorMin = new Vector2(0.5f, 1f); tRt.anchorMax = new Vector2(0.5f, 1f); tRt.pivot = new Vector2(0.5f, 1f);
        tRt.anchoredPosition = new Vector2(0f, -24f); tRt.sizeDelta = new Vector2(720f, 46f);
        repairTitleText = titleObj.AddComponent<TextMeshProUGUI>();
        repairTitleText.fontSize = 30f;
        repairTitleText.fontStyle = FontStyles.Bold;
        repairTitleText.alignment = TextAlignmentOptions.Center;
        repairTitleText.color = new Color(0.24f, 0.14f, 0.08f, 1f);

        GameObject detObj = new GameObject("Details", typeof(RectTransform), typeof(CanvasRenderer));
        detObj.transform.SetParent(card.transform, false);
        var dRt = detObj.GetComponent<RectTransform>();
        dRt.anchorMin = new Vector2(0.5f, 0.5f); dRt.anchorMax = new Vector2(0.5f, 0.5f); dRt.pivot = new Vector2(0.5f, 0.5f);
        dRt.anchoredPosition = new Vector2(0f, 14f); dRt.sizeDelta = new Vector2(720f, 140f);
        repairDetailText = detObj.AddComponent<TextMeshProUGUI>();
        repairDetailText.fontSize = 24f;
        repairDetailText.fontStyle = FontStyles.Bold;
        repairDetailText.alignment = TextAlignmentOptions.Center;
        repairDetailText.color = new Color(0.32f, 0.22f, 0.12f, 1f);

        // 1. Nút SỬA NGAY (trái)
        GameObject okBtnObj = new GameObject("Btn_ConfirmRepair", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        okBtnObj.transform.SetParent(card.transform, false);
        var okRt = okBtnObj.GetComponent<RectTransform>();
        okRt.anchorMin = new Vector2(0.5f, 0f); okRt.anchorMax = new Vector2(0.5f, 0f); okRt.pivot = new Vector2(0.5f, 0f);
        okRt.anchoredPosition = new Vector2(-248f, 28f); okRt.sizeDelta = new Vector2(226f, 64f);
        okBtnObj.GetComponent<Image>().color = new Color(0.80f, 0.48f, 0.14f, 1f);
        okBtnObj.GetComponent<Button>().onClick.AddListener(() =>
        {
            if (RepairHouse(activeRepairInfo))
                CloseRepairPopup();
        });
        GameObject okTxtObj = new GameObject("Lbl", typeof(RectTransform), typeof(CanvasRenderer));
        okTxtObj.transform.SetParent(okBtnObj.transform, false);
        var oktRt = okTxtObj.GetComponent<RectTransform>();
        oktRt.anchorMin = Vector2.zero; oktRt.anchorMax = Vector2.one; oktRt.offsetMin = Vector2.zero; oktRt.offsetMax = Vector2.zero;
        repairConfirmBtnText = okTxtObj.AddComponent<TextMeshProUGUI>();
        repairConfirmBtnText.fontSize = 22f; repairConfirmBtnText.fontStyle = FontStyles.Bold;
        repairConfirmBtnText.alignment = TextAlignmentOptions.Center; repairConfirmBtnText.color = Color.white;

        // 2. Nút PHÁ VỠ (giữa — phá hủy nhà, rơi toàn bộ đồ trong rương ra đất + hoàn 50% gỗ/đá!)
        GameObject demBtnObj = new GameObject("Btn_DemolishHouse", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        demBtnObj.transform.SetParent(card.transform, false);
        var demRt = demBtnObj.GetComponent<RectTransform>();
        demRt.anchorMin = new Vector2(0.5f, 0f); demRt.anchorMax = new Vector2(0.5f, 0f); demRt.pivot = new Vector2(0.5f, 0f);
        demRt.anchoredPosition = new Vector2(0f, 28f); demRt.sizeDelta = new Vector2(226f, 64f);
        demBtnObj.GetComponent<Image>().color = new Color(0.72f, 0.18f, 0.16f, 1f);
        demBtnObj.GetComponent<Button>().onClick.AddListener(() =>
        {
            if (activeRepairInfo.house != null)
                DemolishHouse(activeRepairInfo.house);
            CloseRepairPopup();
        });
        GameObject demTxtObj = new GameObject("Lbl", typeof(RectTransform), typeof(CanvasRenderer));
        demTxtObj.transform.SetParent(demBtnObj.transform, false);
        var demtRt = demTxtObj.GetComponent<RectTransform>();
        demtRt.anchorMin = Vector2.zero; demtRt.anchorMax = Vector2.one; demtRt.offsetMin = Vector2.zero; demtRt.offsetMax = Vector2.zero;
        repairDemolishBtnText = demTxtObj.AddComponent<TextMeshProUGUI>();
        repairDemolishBtnText.fontSize = 22f; repairDemolishBtnText.fontStyle = FontStyles.Bold;
        repairDemolishBtnText.alignment = TextAlignmentOptions.Center; repairDemolishBtnText.color = Color.white;

        // 3. Nút ĐÓNG (phải)
        GameObject noBtnObj = new GameObject("Btn_CancelRepair", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        noBtnObj.transform.SetParent(card.transform, false);
        var noRt = noBtnObj.GetComponent<RectTransform>();
        noRt.anchorMin = new Vector2(0.5f, 0f); noRt.anchorMax = new Vector2(0.5f, 0f); noRt.pivot = new Vector2(0.5f, 0f);
        noRt.anchoredPosition = new Vector2(248f, 28f); noRt.sizeDelta = new Vector2(226f, 64f);
        noBtnObj.GetComponent<Image>().color = new Color(0.45f, 0.36f, 0.28f, 1f);
        noBtnObj.GetComponent<Button>().onClick.AddListener(CloseRepairPopup);
        GameObject noTxtObj = new GameObject("Lbl", typeof(RectTransform), typeof(CanvasRenderer));
        noTxtObj.transform.SetParent(noBtnObj.transform, false);
        var notRt = noTxtObj.GetComponent<RectTransform>();
        notRt.anchorMin = Vector2.zero; notRt.anchorMax = Vector2.one; notRt.offsetMin = Vector2.zero; notRt.offsetMax = Vector2.zero;
        var noTmp = noTxtObj.AddComponent<TextMeshProUGUI>();
        noTmp.text = LocalizationManager.T("ĐÓNG", "CLOSE");
        noTmp.fontSize = 22f; noTmp.fontStyle = FontStyles.Bold;
        noTmp.alignment = TextAlignmentOptions.Center; noTmp.color = Color.white;

        repairPopupPanel.SetActive(false);
        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(cObj);
    }

    private void OpenRepairPopup(HouseRepairInfo info, int damagePct)
    {
        EnsureRepairPopupBuilt();
        activeRepairInfo = info;
        var inv = SurvivalInventorySystem.Instance;
        int curWood = inv != null ? inv.GetCount(SurvivalItemType.Wood) : 0;
        int curStone = inv != null ? inv.GetCount(SurvivalItemType.Iron) : 0;

        string houseName = info.def != null ? LocalizationManager.T(info.def.nameVi, info.def.nameEn) : LocalizationManager.T("Ngôi Nhà", "House");
        if (repairTitleText != null)
            repairTitleText.text = LocalizationManager.T($"SỬA NHÀ: {houseName}", $"REPAIR: {houseName}");
        if (repairDetailText != null)
        {
            repairDetailText.text = LocalizationManager.T(
                $"Mức hư hại: {damagePct}% ({info.damagedCount + info.missingCount} phần)\nChi phí sửa: {info.woodCost} Gỗ (có {curWood})  -  {info.stoneCost} Đá (có {curStone})",
                $"Damage: {damagePct}% ({info.damagedCount + info.missingCount} parts)\nRepair Cost: {info.woodCost} Wood ({curWood})  -  {info.stoneCost} Stone ({curStone})");
        }
        if (repairConfirmBtnText != null)
            repairConfirmBtnText.text = LocalizationManager.T("SỬA NGAY", "REPAIR NOW");
        if (repairDemolishBtnText != null)
            repairDemolishBtnText.text = LocalizationManager.T("PHÁ VỠ", "DEMOLISH");

        repairPopupPanel.SetActive(true);
        SoundManager.Instance?.PlayButtonClick();
    }

    /// <summary>Phá dỡ hoàn toàn ngôi nhà, rơi lại đồ trong rương ra nền đất và hoàn 50% nguyên liệu.</summary>
    public void DemolishHouse(BuiltHouseSave house)
    {
        if (house == null) return;
        var grid = SurvivalBuildingGrid.EnsureInstance();
        var def = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)house.blueprintId);
        Vector3 center = GetHouseWorldCenter(house);

        // Rơi toàn bộ đồ trong mọi Rương thuộc nhà ra nền đất để không bị mất oan
        var allChests = FindObjectsByType<SurvivalStorageChest>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        SurvivalHouseInteriorRoom room = GetInteriorRoomForHouse(house);
        for (int i = 0; i < allChests.Length; i++)
        {
            var c = allChests[i];
            if (c == null) continue;
            Vector3 p = c.transform.position;
            bool inInterior = room != null && p.x >= room.BoundsMin.x && p.x <= room.BoundsMax.x && p.y >= room.BoundsMin.y && p.y <= room.BoundsMax.y;
            bool inOutdoor = p.x >= house.originX - 0.5f && p.x <= house.originX + def.width + 0.5f && p.y >= house.originY - 0.5f && p.y <= house.originY + def.height + 0.5f;
            if (inInterior || inOutdoor)
            {
                c.transform.position = center;
                c.DropAllStoredItemsOnBreak();
            }
        }

        // Xóa toàn bộ mảnh xây dựng thuộc nhà trên lưới
        if (grid != null)
        {
            var cells = def.GetAllLocalCells();
            Vector2Int origin = new Vector2Int(house.originX, house.originY);
            for (int i = 0; i < cells.Count; i++)
            {
                Vector2Int wc = origin + cells[i];
                grid.RemoveAllPiecesAtCell(wc);
            }
            if (room != null)
            {
                int minX = Mathf.FloorToInt(room.BoundsMin.x);
                int maxX = Mathf.CeilToInt(room.BoundsMax.x);
                int minY = Mathf.FloorToInt(room.BoundsMin.y);
                int maxY = Mathf.CeilToInt(room.BoundsMax.y);
                for (int x = minX; x <= maxX; x++)
                    for (int y = minY; y <= maxY; y++)
                        grid.RemoveAllPiecesAtCell(new Vector2Int(x, y));
            }
            grid.UnregisterBlueprintRoofAndFloorCells(origin, cells);
        }

        if (visualRigs.TryGetValue(house, out var rig) && rig != null)
        {
            if (rig.interiorRoom != null) Destroy(rig.interiorRoom.gameObject);
            if (rig.root != null) Destroy(rig.root);
            visualRigs.Remove(house);
        }
        builtHouses.Remove(house);

        // Hoàn lại 50% gỗ & đá xây nhà
        int refundWood = Mathf.Max(0, def.woodCost / 2);
        int refundStone = Mathf.Max(0, def.stoneCost / 2);
        if (refundWood > 0) SurvivalInventorySystem.Instance?.AddItemSilent(SurvivalItemType.Wood, refundWood);
        if (refundStone > 0) SurvivalInventorySystem.Instance?.AddItemSilent(SurvivalItemType.Iron, refundStone);

        SpawnBuildDustBurst(center, 18);
        SoundManager.Instance?.PlayHitImpact();
        MinimapHUD.RefreshSurvivalMinimap();
        SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
            $"ĐÃ PHÁ VỠ {def.nameVi.ToUpper()} (+{refundWood} Gỗ, +{refundStone} Đá)",
            $"DEMOLISHED {def.nameEn.ToUpper()} (+{refundWood} Wood, +{refundStone} Stone)"));
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    public void CloseRepairPopup()
    {
        if (repairPopupPanel != null && repairPopupPanel.activeSelf)
        {
            repairPopupPanel.SetActive(false);
            SoundManager.Instance?.PlayButtonClick();
        }
    }
}
