using UnityEngine;

/// <summary>
/// Phòng Nội Thất Riêng Rộng Đẹp (kiểu Stardew Valley / Pixel Crawler) cho 3 mẫu Nhà Lớn:
/// - Nhà Gỗ Lớn (10x8), Pháo Đài Đá (11x9), Biệt Thự Đá (14x10).
/// - Dựng ở vùng nội thất tách biệt ngoài bản đồ (-650 - idx*40, -650), nối 2 chiều bằng SurvivalIndoorDoorPortal.
/// - Trang trí hoàn chỉnh bằng tài nguyên thật từ Pixel Crawler: sàn gỗ/đá, tường khung, lò sưởi, bàn ăn, thảm xanh,
///   tủ gỗ, cửa sổ, cây cảnh, ghế băng, Giường hồi sinh (ngủ đến sáng), và 2-3 Rương đồ thật!
/// </summary>
public class SurvivalHouseInteriorRoom : MonoBehaviour
{
    public static readonly System.Collections.Generic.List<SurvivalHouseInteriorRoom> ActiveRooms =
        new System.Collections.Generic.List<SurvivalHouseInteriorRoom>(16);

    public Transform EntranceSpawnPoint { get; private set; }
    public Vector2 BoundsMin { get; private set; }
    public Vector2 BoundsMax { get; private set; }
    public Rect InnerFloorRect { get; private set; }

    private static Material sharedUnlitMat;

    private void OnEnable()
    {
        if (!ActiveRooms.Contains(this)) ActiveRooms.Add(this);
    }

    private void OnDisable()
    {
        ActiveRooms.Remove(this);
    }

    public static bool IsPointInsideAnyInteriorFloor(Vector2 worldPos)
    {
        for (int i = 0; i < ActiveRooms.Count; i++)
        {
            var r = ActiveRooms[i];
            if (r != null && r.InnerFloorRect.Contains(worldPos))
                return true;
        }
        return false;
    }

    public static bool TryFindRoomContaining(Vector2 worldPos, out SurvivalHouseInteriorRoom room)
    {
        for (int i = 0; i < ActiveRooms.Count; i++)
        {
            var r = ActiveRooms[i];
            if (r != null &&
                worldPos.x >= r.BoundsMin.x && worldPos.x <= r.BoundsMax.x &&
                worldPos.y >= r.BoundsMin.y && worldPos.y <= r.BoundsMax.y)
            {
                room = r;
                return true;
            }
        }
        room = null;
        return false;
    }

    public static SurvivalHouseInteriorRoom Create(
        int houseSlotIndex,
        HouseBlueprintDef def,
        Vector3 outdoorDoorWorldPos,
        Transform parent)
    {
        if (sharedUnlitMat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (sh != null) sharedUnlitMat = new Material(sh);
        }

        // Mỗi nhà lớn có 1 không gian nội thất riêng cách nhau 40m -> không bao giờ dính nhau hay lộ ngoài map!
        Vector3 roomOrigin = new Vector3(-660f - houseSlotIndex * 40f, -660f, 0f);
        GameObject root = new GameObject($"HouseInteriorRoom_{def.id}_{houseSlotIndex}");
        root.transform.SetParent(parent, false);
        root.transform.position = roomOrigin;

        var room = root.AddComponent<SurvivalHouseInteriorRoom>();
        room.BuildRoom(def, roomOrigin, outdoorDoorWorldPos);
        return room;
    }

    private void BuildRoom(HouseBlueprintDef def, Vector3 origin, Vector3 outdoorDoorPos)
    {
        int w = Mathf.Max(6, def.interiorWidth);
        int h = Mathf.Max(6, def.interiorHeight);
        BoundsMin = new Vector2(origin.x - 1f, origin.y - 1f);
        BoundsMax = new Vector2(origin.x + w + 1f, origin.y + h + 1f);
        // Vùng sàn hợp lệ bên trong 4 bức tường (khóa không cho đặt Rương/Giường/Bàn ra khoảng đen ngoài tường!)
        InnerFloorRect = new Rect(origin.x + 1.05f, origin.y + 1.10f, Mathf.Max(1f, w - 2.10f), Mathf.Max(1f, h - 2.35f));

        Sprite floorSp = SurvivalBuildPieceDatabase.GetPrimarySprite(
            def.isStone ? SurvivalBuildPieceType.FloorStone : SurvivalBuildPieceType.FloorWood);
        Sprite northWallSp = SurvivalBuildPieceDatabase.GetPrimarySprite(
            def.isStone ? SurvivalBuildPieceType.WallStone : SurvivalBuildPieceType.WallWood);
        Sprite trimWallSp = SurvivalBuildPieceDatabase.GetAltSprite(
            def.isStone ? SurvivalBuildPieceType.WallStone : SurvivalBuildPieceType.WallWood);

        // 1. Nền phòng nội thất (phủ kín 100% bên trong, không khe hở)
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                SpawnTileSprite("Floor", floorSp, origin + new Vector3(x + 0.5f, y + 0.5f, 0f), 1.02f, 1.02f, -440);
            }
        }

        // 2. Tường bao 4 phía chuẩn góc nhìn 2D Top-Down:
        //    - Tường Bắc (trên cùng): hiện mặt đứng tường (northWallSp)
        //    - Tường Trái / Phải: xoay dọc 90° bằng dầm biên (trimWallSp) mảnh gọn, không còn lặp gạch ngang xấu!
        //    - Tường Nam (đáy): dầm biên ngang kín khít + khóa cứng collider đáy chống lọt ra ngoài vùng đen!
        int doorX = w / 2;
        for (int x = 0; x < w; x++)
        {
            // Tường Bắc (mặt đứng chuẩn)
            SpawnWallBlock(northWallSp, origin + new Vector3(x + 0.5f, h - 0.5f, 0f), 1.02f, 1.02f, 0f);

            // Tường Nam (dầm biên ngang khít hoàn toàn, chỉ mở đúng 1 ô cửa giữa doorX)
            if (x != doorX)
                SpawnWallBlock(trimWallSp, origin + new Vector3(x + 0.5f, 0.35f, 0f), 1.02f, 0.70f, 0f);
        }
        for (int y = 0; y < h; y++)
        {
            // Tường Trái & Phải xoay dọc 90° chuẩn viên gạch/dầm tường đứng!
            SpawnWallBlock(trimWallSp, origin + new Vector3(0.32f, y + 0.5f, 0f), 1.02f, 0.64f, 90f);
            SpawnWallBlock(trimWallSp, origin + new Vector3(w - 0.32f, y + 0.5f, 0f), 1.02f, 0.64f, 90f);
        }

        // Tường an toàn vô hình dọc đáy y = -0.15 -> TUYỆT ĐỐI KHÔNG BAO GIỜ lọt qua cửa ra khoảng đen!
        GameObject safetyWall = new GameObject("BottomSafetyWall");
        safetyWall.transform.SetParent(transform, false);
        safetyWall.transform.position = origin + new Vector3(w * 0.5f, -0.15f, 0f);
        var safetyCol = safetyWall.AddComponent<BoxCollider2D>();
        safetyCol.size = new Vector2(w + 2f, 0.5f);

        // 3. Trang trí nội thất Pixel Crawler thật (Thảm, Lò Sưởi, Bàn Ăn, Tủ, Cửa Sổ, Cây Cảnh, Ghế)
        Sprite rugSp   = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/Interior/int_rug_green", 32f);
        Sprite fireSp  = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/Interior/int_fireplace", 32f);
        Sprite tableSp = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/Interior/int_table", 32f);
        Sprite cabSp   = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/Interior/int_cabinet", 32f);
        Sprite plantSp = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/Interior/int_plant", 32f);
        Sprite benchSp = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/Interior/int_bench", 32f);
        Sprite winSp   = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/Interior/int_window", 32f);
        Sprite doorSp  = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/Interior/int_door", 32f);

        // Thảm xanh ở chính giữa phòng
        SpawnTileSprite("Rug", rugSp, origin + new Vector3(w * 0.5f, h * 0.45f, 0f), Mathf.Min(2.8f, w - 3.2f), Mathf.Min(2.2f, h - 3.2f), -430);

        // Lò sưởi ấm áp ở giữa tường Bắc (chỉ đặt ở nhà đủ rộng >= 8 ô)
        if (w >= 8)
            SpawnProp("Fireplace", fireSp, origin + new Vector3(w * 0.5f, h - 1.15f, 0f), 1.8f, 2.4f, solid: true);

        // Cửa sổ sáng trên tường Bắc
        if (w >= 8)
        {
            SpawnTileSprite("WindowL", winSp, origin + new Vector3(2.5f, h - 0.55f, 0f), 1.4f, 1.0f, 15000);
            SpawnTileSprite("WindowR", winSp, origin + new Vector3(w - 2.5f, h - 0.55f, 0f), 1.4f, 1.0f, 15000);
        }
        else
        {
            SpawnTileSprite("WindowC", winSp, origin + new Vector3(w * 0.5f, h - 0.55f, 0f), 1.4f, 1.0f, 15000);
        }

        // Bàn ăn, tủ & cây cảnh (chỉ bố trí thêm ở nhà vừa & lớn để phòng nhỏ luôn rộng thoáng)
        if (w >= 9)
        {
            SpawnProp("DiningTable", tableSp, origin + new Vector3(w - 2.6f, h * 0.45f, 0f), 1.4f, 1.9f, solid: true);
            SpawnProp("Bench", benchSp, origin + new Vector3(w * 0.5f, h - 2.65f, 0f), 1.6f, 0.85f, solid: true);
            SpawnProp("Cabinet", cabSp, origin + new Vector3(2.2f, h - 1.45f, 0f), 1.5f, 1.4f, solid: true);
        }
        SpawnProp("PlantL", plantSp, origin + new Vector3(1.5f, 1.8f, 0f), 0.7f, 1.2f, solid: false);
        SpawnProp("PlantR", plantSp, origin + new Vector3(w - 1.5f, 1.8f, 0f), 0.7f, 1.2f, solid: false);

        // 4. Giường ngủ thật (đặt điểm hồi sinh + ngủ qua đêm; riêng Nhà Kho không có giường)
        var grid = SurvivalBuildingGrid.EnsureInstance();
        if (def.id != SurvivalHouseBlueprintId.WoodBarn)
        {
            Vector2Int bedCell = new Vector2Int(Mathf.FloorToInt(origin.x + 1.5f), Mathf.FloorToInt(origin.y + h - 2.4f));
            if (grid != null)
            {
                grid.PlacePiece(SurvivalBuildPieceType.Bed, bedCell, consumeMaterials: false, saveNow: false);
            }
        }

        // 5. Các Rương Đồ thật (1-3 rương tùy mẫu nhà) dọc tường phải trên
        int chestCount = Mathf.Clamp(def.interiorChestCount, 1, 3);
        for (int c = 0; c < chestCount; c++)
        {
            Vector2Int chestCell = new Vector2Int(Mathf.FloorToInt(origin.x + w - 2.1f - c), Mathf.FloorToInt(origin.y + h - 2.0f));
            if (grid != null)
            {
                grid.PlacePiece(SurvivalBuildPieceType.Chest, chestCell, consumeMaterials: false, saveNow: false);
            }
        }

        // 6. Điểm xuất hiện khi vừa bước vào + Cửa Ra Ngoài Trời khớp chính xác 100% ở giữa tường Nam
        GameObject spawnObj = new GameObject("IndoorSpawnPoint");
        spawnObj.transform.SetParent(transform, false);
        spawnObj.transform.position = origin + new Vector3(doorX + 0.5f, 2.15f, 0f);
        EntranceSpawnPoint = spawnObj.transform;

        // Cửa ra đặt sát khít ngay mép tường Nam (y = 0.40f, KHÔNG nổi lên giữa sàn) + luồng ánh sáng ngoài trời khi mở!
        Vector3 exitDoorPos = origin + new Vector3(doorX + 0.5f, 0.40f, 0f);

        GameObject outDestObj = new GameObject("OutdoorReturnPoint");
        outDestObj.transform.SetParent(transform, false);
        outDestObj.transform.position = outdoorDoorPos + new Vector3(0f, -1.25f, 0f);

        GameObject exitTrigger = new GameObject("ExitDoorPortal");
        exitTrigger.transform.SetParent(transform, false);
        exitTrigger.transform.position = origin + new Vector3(doorX + 0.5f, 0.58f, 0f);
        var exitCol = exitTrigger.AddComponent<BoxCollider2D>();
        exitCol.isTrigger = true;
        exitCol.size = new Vector2(1.25f, 0.85f);
        var exitPortal = exitTrigger.AddComponent<SurvivalIndoorDoorPortal>();
        exitPortal.ConfigureForPlayerHouse(
            outDestObj.transform,
            isIndoor: false,
            LocalizationManager.T("NGOÀI TRỜI", "OUTDOORS"),
            "OUTDOORS",
            BoundsMin,
            BoundsMax);

        int exitDoorOrder = AutoDepthSort.GetSortingOrderForY(exitDoorPos.y) + 4;
        Sprite doorLeafSp = SurvivalBuildPieceDatabase.SafeLoadSprite("Survival/Building/door_leaf_match", 22f) ?? doorSp;
        SurvivalInteractiveHouseDoor.AttachToDoor(
            transform,
            exitDoorPos,
            doorLeafSp,
            1.02f,
            0.76f,
            exitDoorOrder + 1,
            exitCol,
            addDarkBackplate: false,
            indoorExitSunlight: true);
    }

    private void SpawnTileSprite(string name, Sprite sp, Vector3 pos, float w, float h, int order)
    {
        if (sp == null) return;
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.position = pos;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
        sr.sortingOrder = order;
        if (sp.bounds.size.x > 0.01f && sp.bounds.size.y > 0.01f)
            go.transform.localScale = new Vector3(w / sp.bounds.size.x, h / sp.bounds.size.y, 1f);
    }

    private void SpawnWallBlock(Sprite sp, Vector3 pos, float w, float h, float rotZ)
    {
        GameObject go = new GameObject("InteriorWall");
        go.transform.SetParent(transform, false);
        go.transform.position = pos;
        go.transform.rotation = Quaternion.Euler(0f, 0f, rotZ);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
        sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(pos.y - 0.45f);
        if (sp != null && sp.bounds.size.x > 0.01f && sp.bounds.size.y > 0.01f)
            go.transform.localScale = new Vector3(w / sp.bounds.size.x, h / sp.bounds.size.y, 1f);
        var col = go.AddComponent<BoxCollider2D>();
        float sx = go.transform.localScale.x > 0.01f ? 1f / go.transform.localScale.x : 1f;
        float sy = go.transform.localScale.y > 0.01f ? 1f / go.transform.localScale.y : 1f;
        col.size = new Vector2(w * sx, h * sy);
    }

    private void SpawnProp(string name, Sprite sp, Vector3 pos, float w, float h, bool solid)
    {
        if (sp == null) return;
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.position = pos;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
        sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(pos.y - h * 0.38f);
        if (sp.bounds.size.x > 0.01f && sp.bounds.size.y > 0.01f)
            go.transform.localScale = new Vector3(w / sp.bounds.size.x, h / sp.bounds.size.y, 1f);
        if (solid)
        {
            var col = go.AddComponent<BoxCollider2D>();
            float sx = go.transform.localScale.x > 0.01f ? 1f / go.transform.localScale.x : 1f;
            float sy = go.transform.localScale.y > 0.01f ? 1f / go.transform.localScale.y : 1f;
            col.size = new Vector2(w * 0.78f * sx, h * 0.55f * sy);
            col.offset = new Vector2(0f, -h * 0.16f * sy);
        }
    }
}
