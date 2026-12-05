#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Northwest Ruin Terrace Builder (Native Map4 Grid Architecture)
/// - Dựng Phế Tích 2 Tầng góc Tây Bắc TRỰC TIẾP lên các lớp Grid có sẵn của Map4_CrimsonLair:
///   + MatDat (-500), Co (-450), Tuong (10), DatCao_Tang1 (15), DatCao_Tang2 (16),
///     BacThem (20), BacThem_Thanh (25), Da (30 - đập lấy Đá), Cay_Goc (1000 - chặt lấy Gỗ),
///     Cay (16000 - tán cây & xà cổng đá có hiệu ứng nhìn xuyên thấu CanopyCircularCutout).
/// - Dựng Phòng Hang Đền Cổ 34×24 (Zero-Seam) + Cổng Dịch Chuyển (giải đố Khảm Cổ Ngữ) + Khóa Biên Camera sát tường.
/// </summary>
[InitializeOnLoad]
public static class Map4RuinTerraceBuilder
{
    private const string TRIGGER_FILE = "Temp/build_northwest_ruin_terrace_v11.trigger";
    private const string RESULT_FILE  = "Temp/build_northwest_ruin_terrace_v11.result";
    private const string MAP4_PATH    = "Assets/Scenes/Map4_CrimsonLair.unity";
    private const string ASSET_DIR    = "Assets/ART/Map5/Resurrected RPG 1.1";
    private const string TILES_DIR    = "Assets/ART/Map5/Tiles";

    private const float PPU = 32f;

    static Map4RuinTerraceBuilder()
    {
        EditorApplication.update += CheckTrigger;
    }

    private static void CheckTrigger()
    {
        if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!File.Exists(TRIGGER_FILE)) return;
        try { File.Delete(TRIGGER_FILE); } catch { }
        try
        {
            BuildNorthwestRuinTerrace();
            File.WriteAllText(RESULT_FILE, "OK");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            try { File.WriteAllText(RESULT_FILE, "ERROR: " + ex); } catch { }
        }
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Dựng Phế Tích 2 Tầng Góc Tây Bắc (Chuẩn Grid Map 4)")]
    public static void BuildNorthwestRuinTerrace()
    {
        // 1. Cấu hình Import Settings (Point, Uncompressed, PPU=32) & cắt lưới 32x32 cho toàn bộ 5 sheet
        //    (tự bỏ qua các ô 32x32 hoàn toàn trong suốt để không bao giờ tạo Collider rỗng!)
        SliceGridTextureNonEmpty($"{ASSET_DIR}/Grass.png",         "Grass",  32, 32);
        SliceGridTextureNonEmpty($"{ASSET_DIR}/Grass 2 layer.png", "Grass2", 32, 32);
        SliceGridTextureNonEmpty($"{ASSET_DIR}/Wall.png",          "Wall",   32, 32);
        SliceGridTextureNonEmpty($"{ASSET_DIR}/Plants.png",        "Plants", 32, 32);
        SliceGridTextureNonEmpty($"{ASSET_DIR}/Props.png",         "Props",  32, 32);

        // Cắt luôn toàn bộ 12 sprite sheet Quái 4 đợt + Boss Mecha-Stone Golem + VFX Dripping Runoff
        CaveDungeonAssetsSetup.SliceAllCaveDungeonAssets();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        var wallSprites   = LoadSpritesByName($"{ASSET_DIR}/Wall.png");
        var grassSprites  = LoadSpritesByName($"{ASSET_DIR}/Grass.png");
        var grass2Sprites = LoadSpritesByName($"{ASSET_DIR}/Grass 2 layer.png");
        var plantsSprites = LoadSpritesByName($"{ASSET_DIR}/Plants.png");
        var propsSprites  = LoadSpritesByName($"{ASSET_DIR}/Props.png");

        if (!Directory.Exists(TILES_DIR))
            Directory.CreateDirectory(TILES_DIR);

        var tileCache = new Dictionary<string, Tile>();
        Tile GetTile(Dictionary<string, Sprite> dict, string key)
        {
            if (tileCache.TryGetValue(key, out Tile cached)) return cached;
            if (!dict.TryGetValue(key, out Sprite sp) || sp == null) return null;

            string tilePath = $"{TILES_DIR}/{key}.asset";
            Tile tile = AssetDatabase.LoadAssetAtPath<Tile>(tilePath);
            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                tile.sprite = sp;
                tile.colliderType = Tile.ColliderType.Sprite;
                AssetDatabase.CreateAsset(tile, tilePath);
            }
            else if (tile.sprite != sp)
            {
                tile.sprite = sp;
                EditorUtility.SetDirty(tile);
            }
            tileCache[key] = tile;
            return tile;
        }

        // 2. Mở scene Map4_CrimsonLair.unity
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.name.Contains("Map4"))
        {
            if (File.Exists(MAP4_PATH))
                scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
            else
                throw new FileNotFoundException("Không tìm thấy scene: " + MAP4_PATH);
        }

        Grid grid = UnityEngine.Object.FindAnyObjectByType<Grid>();
        if (grid == null) throw new Exception("Không tìm thấy Grid trong Map4_CrimsonLair!");

        // Xóa sạch các lớp RuinNW_* ngoài trời dư thừa từ các bản cũ để dùng 100% lớp Grid chuẩn của Map 4!
        string[] obsoleteLayers =
        {
            "RuinNW_Ground", "RuinNW_Wall", "RuinNW_Stairs",
            "RuinNW_UpperGround", "RuinNW_UpperDetail",
            "RuinNW_Doorway", "RuinNW_UpperParapet", "RuinNW_Overhead"
        };
        foreach (string oldName in obsoleteLayers)
        {
            Transform oldT = grid.transform.Find(oldName);
            if (oldT != null) UnityEngine.Object.DestroyImmediate(oldT.gameObject);
        }

        // Lấy đúng 9 lớp Tilemap NATIVE có sẵn của Map4_CrimsonLair
        Tilemap tmMatDat      = FindTilemap(grid, "MatDat");
        Tilemap tmCo          = FindTilemap(grid, "Co");
        Tilemap tmTuong       = FindTilemap(grid, "Tuong");
        Tilemap tmDatCao1     = FindTilemap(grid, "DatCao_Tang1");
        Tilemap tmDatCao2     = FindTilemap(grid, "DatCao_Tang2");
        Tilemap tmBacThem     = FindTilemap(grid, "BacThem");
        Tilemap tmBacThemTh   = FindTilemap(grid, "BacThem_Thanh");
        Tilemap tmDa          = FindTilemap(grid, "Da");
        Tilemap tmCayGoc      = FindTilemap(grid, "Cay_Goc");
        Tilemap tmCay         = FindTilemap(grid, "Cay");

        if (tmMatDat == null || tmTuong == null || tmCayGoc == null || tmCay == null)
            throw new Exception("Thiếu các lớp Grid cơ bản trong Map4_CrimsonLair!");

        // Đảm bảo Cay luôn có TilemapCanopyOcclusionFader (xuyên thấu mềm khi đứng sau cây & cổng đá)
        if (tmCay.GetComponent<TilemapCanopyOcclusionFader>() == null)
            tmCay.gameObject.AddComponent<TilemapCanopyOcclusionFader>();

        // 3. Tìm chính xác góc Tây Bắc (trên-trái) ngay bên trong tường bao ngoài của bản đồ
        tmMatDat.CompressBounds();
        BoundsInt mapBounds = tmMatDat.cellBounds;

        int innerLeftX = mapBounds.xMin + 1;
        int innerTopY  = mapBounds.yMax - 5;

        int probeY = mapBounds.yMax - 12;
        bool sawLeftWall = false;
        for (int x = mapBounds.xMin; x < mapBounds.xMin + 10; x++)
        {
            bool hasWall = tmTuong.HasTile(new Vector3Int(x, probeY, 0));
            if (hasWall) sawLeftWall = true;
            else if (sawLeftWall) { innerLeftX = x; break; }
        }

        int probeX = innerLeftX + 8;
        bool sawTopWall = false;
        for (int y = mapBounds.yMax - 1; y > mapBounds.yMax - 16; y--)
        {
            bool hasWall = tmTuong.HasTile(new Vector3Int(probeX, y, 0));
            if (hasWall) sawTopWall = true;
            else if (sawTopWall) { innerTopY = y; break; }
        }

        // Đặt cụm công trình rộng 24 ô, cao 20 ô ngay sát góc trên-trái bên trong tường bao
        int originX = innerLeftX + 1;
        int originY = innerTopY - 20;

        // 4. Dọn sạch CHỈ trong vùng footprint (tuyệt đối không ClearAllTiles các lớp Map 4!)
        int clearMinX = originX - 1;
        int clearMaxX = originX + 25;
        int clearMinY = originY - 2;
        int clearMaxY = originY + 20;

        ClearRegion(tmCo,        clearMinX, clearMaxX, clearMinY, clearMaxY);
        ClearRegion(tmTuong,     clearMinX, clearMaxX, clearMinY, clearMaxY);
        ClearRegion(tmDatCao1,   clearMinX, clearMaxX, clearMinY, clearMaxY);
        ClearRegion(tmDatCao2,   clearMinX, clearMaxX, clearMinY, clearMaxY);
        ClearRegion(tmBacThem,   clearMinX, clearMaxX, clearMinY, clearMaxY);
        ClearRegion(tmBacThemTh, clearMinX, clearMaxX, clearMinY, clearMaxY);
        ClearRegion(tmDa,        clearMinX, clearMaxX, clearMinY, clearMaxY);
        ClearRegion(tmCayGoc,    clearMinX, clearMaxX, clearMinY, clearMaxY);
        ClearRegion(tmCay,       clearMinX, clearMaxX, clearMinY, clearMaxY);

        void SetLocal(Tilemap tm, int lx, int ly, Dictionary<string, Sprite> dict, string key)
        {
            if (tm == null) return;
            Tile t = GetTile(dict, key);
            if (t != null) tm.SetTile(new Vector3Int(originX + lx, originY + ly, 0), t);
        }

        // Helper đóng dấu 1 hình chữ nhật tile từ sheet lên 1 Tilemap (bỏ qua ô trống)
        void StampRect(Tilemap tm, int baseLx, int baseLy, Dictionary<string, Sprite> dict, string prefix,
                       int cMin, int cMax, int rMin, int rMax)
        {
            if (tm == null) return;
            int h = rMax - rMin + 1;
            for (int r = rMin; r <= rMax; r++)
            {
                int dy = (h - 1) - (r - rMin); // rMax (đáy hình) -> dy = 0; rMin (đỉnh hình) -> dy = h - 1
                for (int c = cMin; c <= cMax; c++)
                {
                    int dx = c - cMin;
                    SetLocal(tm, baseLx + dx, baseLy + dy, dict, $"{prefix}_c{c}_r{r}");
                }
            }
        }

        // Helper đóng dấu CÂY chuẩn Grid Map 4: 2 hàng đáy -> Cay_Goc (chặt được), các hàng trên -> Cay (xuyên thấu!)
        void StampTreeNative(int baseLx, int baseLy, int cMin, int cMax, int rMin, int rMax, int trunkRows = 2)
        {
            int h = rMax - rMin + 1;
            for (int r = rMin; r <= rMax; r++)
            {
                int dy = (h - 1) - (r - rMin);
                Tilemap targetLayer = (dy < trunkRows) ? tmCayGoc : tmCay;
                for (int c = cMin; c <= cMax; c++)
                {
                    int dx = c - cMin;
                    SetLocal(targetLayer, baseLx + dx, baseLy + dy, plantsSprites, $"Plants_c{c}_r{r}");
                }
            }
        }

        // =========================================================================
        // A. NỀN CỎ TẦNG DƯỚI (MatDat) & TẦNG TRÊN (DatCao_Tang1 -> tự zoom camera!)
        // =========================================================================
        for (int lx = 0; lx <= 23; lx++)
        {
            for (int ly = 0; ly <= 7; ly++)
            {
                string gKey = ((lx + ly) % 3 == 0) ? "Grass_c10_r1" : "Grass_c11_r1";
                SetLocal(tmMatDat, lx, ly, grassSprites, gKey);
            }
        }

        // Mặt sàn cỏ Tầng Trên trên DatCao_Tang1 (lx = 4..21, ly = 11..19)
        for (int lx = 4; lx <= 21; lx++)
        {
            for (int ly = 11; ly <= 19; ly++)
            {
                string gKey = ((lx * 3 + ly) % 4 == 0) ? "Grass_c10_r1" : "Grass_c11_r1";
                SetLocal(tmDatCao1, lx, ly, grassSprites, gKey);
            }
        }

        // =========================================================================
        // B. BỨC TƯỜNG CHẮN CHÍNH + CỔNG VÒM TỐI (Tuong) & GÓC VÁT 45° BÊN PHẢI
        // =========================================================================
        for (int lx = 7; lx <= 20; lx++)
        {
            int var3 = (lx - 7) % 3;
            SetLocal(tmTuong, lx, 10, wallSprites, $"Wall_c{2 + var3}_r5");
            SetLocal(tmTuong, lx,  9, wallSprites, $"Wall_c{2 + var3}_r6");
            SetLocal(tmTuong, lx,  8, wallSprites, $"Wall_c{15 + var3}_r13");
            SetLocal(tmTuong, lx,  7, wallSprites, $"Wall_c{15 + var3}_r14");
            SetLocal(tmTuong, lx,  6, wallSprites, $"Wall_c{15 + var3}_r15");
        }
        // Góc vát 45° bên phải tường (lx = 21)
        SetLocal(tmTuong, 21, 10, wallSprites, "Wall_c26_r14");
        SetLocal(tmTuong, 21,  9, wallSprites, "Wall_c26_r15");
        SetLocal(tmTuong, 21,  8, wallSprites, "Wall_c26_r16");
        SetLocal(tmTuong, 21,  7, wallSprites, "Wall_c26_r17");
        SetLocal(tmBacThemTh, 21, 11, wallSprites, "Wall_c47_r22");
        SetLocal(tmBacThemTh, 21, 12, wallSprites, "Wall_c47_r21");
        SetLocal(tmBacThemTh, 21, 13, wallSprites, "Wall_c47_r20");

        // Cổng vòm tối ở chính giữa tường gạch (lx = 12..13, ly = 6..7)
        // Mở trống collider ở 2 ô đáy (ly = 6) trên Tuong và vẽ khung cửa lên DatCao_Tang1 (không collider) để Player bước vào!
        tmTuong.SetTile(new Vector3Int(originX + 12, originY + 6, 0), null);
        tmTuong.SetTile(new Vector3Int(originX + 13, originY + 6, 0), null);
        SetLocal(tmDatCao1, 12, 7, wallSprites, "Wall_c14_r28");
        SetLocal(tmDatCao1, 13, 7, wallSprites, "Wall_c15_r28");
        SetLocal(tmDatCao1, 12, 6, wallSprites, "Wall_c14_r29");
        SetLocal(tmDatCao1, 13, 6, wallSprites, "Wall_c15_r29");

        // =========================================================================
        // C. CẦU THANG ĐÁ BÊN TRÁI (BacThem -> tự bụi chân + zoom!) & LAN CAN (BacThem_Thanh)
        // =========================================================================
        for (int ly = 4; ly <= 14; ly++)
        {
            int rowIdx = (ly == 4) ? 31 : (28 + ((14 - ly) % 3));
            SetLocal(tmBacThem, 4, ly, wallSprites, $"Wall_c35_r{rowIdx}");
            SetLocal(tmBacThem, 5, ly, wallSprites, $"Wall_c37_r{rowIdx}");
            SetLocal(tmBacThem, 6, ly, wallSprites, $"Wall_c39_r{rowIdx}");
        }

        // Lan can đá dọc mép trái cầu thang (lx = 3, ly = 3..16)
        for (int ly = 3; ly <= 16; ly++)
            SetLocal(tmBacThemTh, 3, ly, wallSprites, $"Wall_c42_r{18 + (ly % 4)}");
        // Mép phải đỉnh cầu thang (lx = 7, ly = 11..14)
        SetLocal(tmBacThemTh, 7, 11, wallSprites, "Wall_c40_r30");
        SetLocal(tmBacThemTh, 7, 12, wallSprites, "Wall_c40_r29");
        SetLocal(tmBacThemTh, 7, 13, wallSprites, "Wall_c40_r28");
        SetLocal(tmBacThemTh, 7, 14, wallSprites, "Wall_c40_r27");

        // Tường thấp & Cổng Đá Nhỏ chân cầu thang (lx = 3..10, ly = 2..5)
        SetLocal(tmBacThemTh, 3, 2, wallSprites, "Wall_c42_r24");
        SetLocal(tmBacThemTh, 4, 2, wallSprites, "Wall_c43_r24");

        // Cổng đá nhỏ: cột 2 bên trên BacThem_Thanh (chặn đi), XÀ NGANG TRÊN đặt lên Cay (16000 -> tự xuyên thấu như tán cây!)
        SetLocal(tmBacThemTh, 5, 3, wallSprites, "Wall_c28_r3");
        SetLocal(tmBacThemTh, 5, 2, wallSprites, "Wall_c28_r4");
        SetLocal(tmCay,       6, 3, wallSprites, "Wall_c29_r3");
        SetLocal(tmCay,       7, 3, wallSprites, "Wall_c30_r3");
        SetLocal(tmCo,        6, 2, wallSprites, "Wall_c29_r4");
        SetLocal(tmCo,        7, 2, wallSprites, "Wall_c30_r4");
        SetLocal(tmBacThemTh, 8, 3, wallSprites, "Wall_c31_r3");
        SetLocal(tmBacThemTh, 8, 2, wallSprites, "Wall_c31_r4");

        // Tường vát góc phải nối lên tường gạch
        SetLocal(tmBacThemTh,  9, 2, wallSprites, "Wall_c44_r24");
        SetLocal(tmBacThemTh, 10, 3, wallSprites, "Wall_c31_r14");
        SetLocal(tmBacThemTh, 10, 4, wallSprites, "Wall_c42_r21");
        SetLocal(tmBacThemTh, 10, 5, wallSprites, "Wall_c42_r20");

        // =========================================================================
        // D. ĐÁ LÁT ĐƯỜNG, HOA TÍM & VÒNG ĐÁ TRÒN (Co tầng dưới & DatCao_Tang2 tầng trên)
        // =========================================================================
        // Vòng đá tròn lớn trên tầng trên (Props_c10..15, r12..15) đặt trên DatCao_Tang2 (Order=16, đi qua được!)
        StampRect(tmDatCao2, 11, 12, propsSprites, "Props", 10, 15, 12, 15);

        // Hoa tím rải góc trên-trái tầng trên
        (int lx, int ly, int r)[] purpleFlowers =
        {
            (5, 18, 0), (6, 18, 2), (7, 18, 1), (8, 18, 4),
            (7, 16, 2), (8, 15, 0), (9, 16, 3), (9, 14, 1), (10, 15, 5), (8, 14, 6)
        };
        foreach (var f in purpleFlowers)
            SetLocal(tmDatCao2, f.lx, f.ly, grass2Sprites, $"Grass2_c2_r{f.r}");

        // Đá lát tầng trên
        (int lx, int ly, int c, int r)[] upperStones =
        {
            (5, 17, 10, 0), (6, 17, 12, 2), (7, 17, 11, 4), (8, 17, 13, 1),
            (6, 16, 14, 3), (8, 16, 10, 5), (9, 17, 12, 6)
        };
        foreach (var s in upperStones)
            SetLocal(tmDatCao2, s.lx, s.ly, grass2Sprites, $"Grass2_c{s.c}_r{s.r}");

        // Đá lát sân dưới (Co)
        (int lx, int ly, int c, int r)[] lowerStones =
        {
            (6, 1, 12, 1), (7, 1, 13, 5),
            (12, 5, 10, 4), (13, 5, 12, 2), (12, 4, 13, 1), (13, 4, 11, 5),
            (14, 4, 14, 2), (13, 3, 10, 6), (14, 3, 12, 4), (12, 2, 11, 0), (14, 2, 13, 3)
        };
        foreach (var s in lowerStones)
            SetLocal(tmCo, s.lx, s.ly, grass2Sprites, $"Grass2_c{s.c}_r{s.r}");

        // =========================================================================
        // E. ĐÁ ĐẬP ĐƯỢC (Da) & BỆ THỜ CỔ (Tuong) — 100% TƯƠNG TÁC NHƯ MAP 4 GỐC!
        // =========================================================================
        // Cặp Bệ Thờ Cổ (Shrines) hai bên vòng đá tầng trên (Tuong - không bị đập nhầm)
        StampRect(tmTuong,  8, 11, propsSprites, "Props", 6, 7, 6, 7);
        StampRect(tmTuong, 18, 11, propsSprites, "Props", 6, 7, 6, 7);

        // Đống đá đổ & Cột đá vỡ đặt trên lớp Da (ĐẬP BẰNG ATTACK RỚT ĐÁ + TÁI TẠO!)
        StampRect(tmDa,  9, 17, propsSprites, "Props", 2, 4, 1, 2); // Đá đổ góc trên-trái
        StampRect(tmDa, 16, 17, propsSprites, "Props", 4, 5, 1, 3); // Cột vỡ góc trên-phải
        StampRect(tmDa,  9,  0, propsSprites, "Props", 2, 4, 1, 2); // Đá đổ sân dưới

        // =========================================================================
        // F. CÂY CỔ THỤ ĐA SẮC TRÊN LỚP NATIVE (Cay_Goc + Cay)
        //    - Chặt được bằng Attack (rớt Gỗ + mọc mầm lại)!
        //    - Đứng sau tán lá tự mở vòng tròn xuyên thấu mềm!
        //    - Giãn cách rõ ràng, TUYỆT ĐỐI KHÔNG CHỒNG SAI THỨ TỰ!
        // =========================================================================
        // 1. Cây Cổ Thụ Mùa Thu (Đỏ-Tím) tâm điểm ngay giữa vòng đá tầng trên (cols 17..20, rows 20..23 -> 4x4)
        StampTreeNative(12, 14, 17, 20, 20, 23, trunkRows: 2);

        // 2. Dải cây dọc mép trái (giãn cách gọn gàng không đè thân nhau)
        StampTreeNative( 0, 14, 11, 13, 20, 24, trunkRows: 2); // Red_Med
        StampTreeNative( 0,  7, 11, 13,  8, 11, trunkRows: 2); // Yellow_Med
        StampTreeNative( 0,  0, 11, 14, 27, 30, trunkRows: 2); // Bright_Med

        // 3. Cụm cây góc trên-phải tầng trên (xanh đậm + vàng)
        StampTreeNative(19, 14, 17, 20, 13, 17, trunkRows: 2); // Dark_Wide

        // 4. Cụm rừng đa sắc góc dưới-phải (trước bức tường gạch, giãn cách sạch đẹp)
        StampTreeNative(15,  2, 17, 20, 20, 23, trunkRows: 2); // Red_Wide
        StampTreeNative(20,  2, 17, 20,  7, 11, trunkRows: 2); // Yellow_Wide

        // =========================================================================
        // G. ROOT CỔNG VÀO NGOÀI TRỜI (Gọn sạch: chỉ giữ Door_Enter & SpawnPoint_Outside)
        // =========================================================================
        GameObject oldRoot = GameObject.Find("RuinTerrace_Northwest");
        if (oldRoot != null) UnityEngine.Object.DestroyImmediate(oldRoot);

        GameObject root = new GameObject("RuinTerrace_Northwest");
        Vector3 outerOrigin = grid.CellToWorld(new Vector3Int(originX, originY, 0));
        root.transform.position = outerOrigin;

        Vector3 LocalToWorld(float lx, float ly) => outerOrigin + new Vector3(lx, ly, 0f);

        // =========================================================================
        // H. PHÒNG HANG ĐỀN CỔ 34×24 (ZERO-SEAM) + KHÓA BIÊN CAMERA + CỔNG DỊCH CHUYỂN
        // =========================================================================
        int intOriginX = originX - 95;
        int intOriginY = originY - 3;
        const int intW = 34;
        const int intH = 24;

        Tilemap tmIntFloor = EnsureRuinTilemap(grid.transform, "RuinNW_InteriorFloor", -440, withCollider: false);
        Tilemap tmIntWall  = EnsureRuinTilemap(grid.transform, "RuinNW_InteriorWall",    12, withCollider: true);
        Tilemap tmIntDecor = EnsureRuinTilemap(grid.transform, "RuinNW_InteriorDecor",   14, withCollider: false);
        tmIntFloor.ClearAllTiles();
        tmIntWall.ClearAllTiles();
        tmIntDecor.ClearAllTiles();

        void SetIntTile(Tilemap tm, int ix, int iy, Dictionary<string, Sprite> dict, string key)
        {
            Tile t = GetTile(dict, key);
            if (t != null) tm.SetTile(new Vector3Int(intOriginX + ix, intOriginY + iy, 0), t);
        }

        void StampIntRect(Tilemap tm, int baseIx, int baseIy, Dictionary<string, Sprite> dict, string prefix,
                          int cMin, int cMax, int rMin, int rMax)
        {
            int h = rMax - rMin + 1;
            for (int r = rMin; r <= rMax; r++)
            {
                int dy = (h - 1) - (r - rMin);
                for (int c = cMin; c <= cMax; c++)
                {
                    int dx = c - cMin;
                    SetIntTile(tm, baseIx + dx, baseIy + dy, dict, $"{prefix}_c{c}_r{r}");
                }
            }
        }

        // 1. Sàn đá 100% OPAQUE (Zero-Seam)
        string[] opaqueFloorKeys = { "Wall_c42_r26", "Wall_c43_r26", "Wall_c44_r26", "Wall_c45_r26" };
        string[] walkwayKeys     = { "Wall_c14_r10", "Wall_c15_r10", "Wall_c16_r10", "Wall_c17_r10" };
        for (int ix = 1; ix <= intW - 2; ix++)
        {
            for (int iy = 0; iy <= intH - 4; iy++)
            {
                bool isMainWalkway = (ix >= 15 && ix <= 18 && iy <= 18);
                string fk = isMainWalkway
                    ? walkwayKeys[(ix + iy * 3) % walkwayKeys.Length]
                    : opaqueFloorKeys[(ix * 7 + iy * 13) % opaqueFloorKeys.Length];
                SetIntTile(tmIntFloor, ix, iy, wallSprites, fk);
            }
        }

        // Bậc thang đá rộng giữa điện (ix = 14..19, iy = 13..14)
        for (int ix = 14; ix <= 19; ix++)
        {
            string colKey = (ix == 14) ? "Wall_c35" : (ix == 19 ? "Wall_c39" : "Wall_c37");
            SetIntTile(tmIntDecor, ix, 14, wallSprites, $"{colKey}_r28");
            SetIntTile(tmIntDecor, ix, 13, wallSprites, $"{colKey}_r29");
        }

        // 2. Tường phía Bắc (vòm đá + vách đá hang 100% opaque)
        for (int ix = 2; ix <= intW - 3; ix++)
        {
            int archCol = 7 + ((ix - 2) % 12);
            int rockCol = 36 + (ix % 6);
            SetIntTile(tmIntWall, ix, 23, wallSprites, $"Wall_c{rockCol}_r7");
            SetIntTile(tmIntWall, ix, 22, wallSprites, $"Wall_c{rockCol}_r8");
            SetIntTile(tmIntWall, ix, 21, wallSprites, $"Wall_c{archCol}_r20");
            SetIntTile(tmIntWall, ix, 20, wallSprites, $"Wall_c{archCol}_r21");
        }

        // 3. Tường bao Trái & Phải 100% opaque
        for (int iy = 0; iy <= intH - 1; iy++)
        {
            int rockColL = 36 + (iy % 6);
            int rockColR = 36 + ((iy + 3) % 6);
            int brickCol = 2 + (iy % 4);
            int brickRow = 14 + (iy % 2);
            SetIntTile(tmIntWall, 0,        iy, wallSprites, $"Wall_c{rockColL}_r{7 + (iy % 2)}");
            SetIntTile(tmIntWall, 1,        iy, wallSprites, $"Wall_c{brickCol}_r{brickRow}");
            SetIntTile(tmIntWall, intW - 2, iy, wallSprites, $"Wall_c{brickCol}_r{brickRow}");
            SetIntTile(tmIntWall, intW - 1, iy, wallSprites, $"Wall_c{rockColR}_r{7 + (iy % 2)}");
        }

        // 4. Tường phía Nam 100% đặc, chừa 4 ô cửa ra chính giữa (ix = 15..18)
        for (int ix = 2; ix <= intW - 3; ix++)
        {
            if (ix >= 15 && ix <= 18) continue;
            SetIntTile(tmIntWall, ix, 1, wallSprites, $"Wall_c{2 + (ix % 4)}_r14");
            SetIntTile(tmIntWall, ix, 0, wallSprites, $"Wall_c{36 + (ix % 6)}_r8");
        }

        // 5. Đóng dấu đạo cụ trong Đền trực tiếp lên Tilemap (sắc nét, đúng lưới, 0 lỗi chồng lớp!)
        StampIntRect(tmIntDecor, 15, 16, propsSprites, "Props",  7,  9, 8, 9); // Đĩa đá Bàn Thờ
        StampIntRect(tmIntDecor, 15,  8, propsSprites, "Props",  7,  9, 8, 9); // Đĩa đá Trung Tâm
        StampIntRect(tmIntWall,  10, 15, propsSprites, "Props",  6,  7, 0, 5); // Tượng Thiên Thần Trái
        StampIntRect(tmIntWall,  21, 15, propsSprites, "Props",  9, 11, 0, 5); // Tượng Thiên Thần Phải
        StampIntRect(tmIntWall,   5, 16, propsSprites, "Props",  0,  1, 0, 2); // Obelisk Tây Bắc
        StampIntRect(tmIntWall,  27, 16, propsSprites, "Props",  0,  1, 0, 2); // Obelisk Đông Bắc
        StampIntRect(tmIntWall,   5, 10, propsSprites, "Props", 12, 13, 2, 5); // Cột Cổ Ngữ Tây
        StampIntRect(tmIntWall,  27, 10, propsSprites, "Props", 12, 13, 2, 5); // Cột Cổ Ngữ Đông
        StampIntRect(tmIntWall,   5,  5, propsSprites, "Props",  6,  7, 6, 7); // Bệ Thờ Tây
        StampIntRect(tmIntWall,  27,  5, propsSprites, "Props",  6,  7, 6, 7); // Bệ Thờ Đông
        StampIntRect(tmIntWall,  13,  2, propsSprites, "Props",  6,  7, 6, 7); // Trụ đánh dấu Cửa Ra Trái
        StampIntRect(tmIntWall,  19,  2, propsSprites, "Props",  6,  7, 6, 7); // Trụ đánh dấu Cửa Ra Phải
        StampIntRect(tmIntWall,   3,  2, propsSprites, "Props",  2,  4, 1, 2); // Đá vỡ Tây Nam
        StampIntRect(tmIntWall,  29,  2, propsSprites, "Props",  4,  5, 1, 3); // Cột vỡ Đông Nam

        // 6. Hierarchy root cho Phòng Trong Hang
        GameObject oldIntRoot = GameObject.Find("RuinInterior_Northwest");
        if (oldIntRoot != null) UnityEngine.Object.DestroyImmediate(oldIntRoot);

        GameObject intRoot = new GameObject("RuinInterior_Northwest");
        Vector3 intWorldOrigin = grid.CellToWorld(new Vector3Int(intOriginX, intOriginY, 0));
        intRoot.transform.position = intWorldOrigin;

        Vector3 IntLocalToWorld(float ix, float iy) => intWorldOrigin + new Vector3(ix, iy, 0f);
        Sprite solidSp = GetOrCreateSolidSprite();

        // Nền tối ngoài hang + lớp lót màu đá dưới sàn chống sọc đen
        GameObject bgGo = new GameObject("Interior_DarkBackdrop");
        bgGo.transform.SetParent(intRoot.transform, false);
        bgGo.transform.position = IntLocalToWorld(intW * 0.5f, intH * 0.5f);
        var bgSr = bgGo.AddComponent<SpriteRenderer>();
        bgSr.sprite = solidSp;
        bgSr.color = new Color(0.05f, 0.05f, 0.07f, 1f);
        bgSr.sortingOrder = -495;
        bgGo.transform.localScale = new Vector3(64f, 48f, 1f);

        GameObject underFillGo = new GameObject("Interior_FloorUnderfill_ZeroSeam");
        underFillGo.transform.SetParent(intRoot.transform, false);
        underFillGo.transform.position = IntLocalToWorld(intW * 0.5f, (intH - 2) * 0.5f);
        var ufSr = underFillGo.AddComponent<SpriteRenderer>();
        ufSr.sprite = solidSp;
        ufSr.color = new Color(0.70f, 0.64f, 0.51f, 1f);
        ufSr.sortingOrder = -445;
        underFillGo.transform.localScale = new Vector3(intW - 2f, intH - 2f, 1f);

        // Quầng ánh sáng nắng hắt vào ngay Cửa Ra
        GameObject exitGlowGo = new GameObject("ExitDoor_LightSpill");
        exitGlowGo.transform.SetParent(intRoot.transform, false);
        exitGlowGo.transform.position = IntLocalToWorld(17.0f, 1.35f);
        var egSr = exitGlowGo.AddComponent<SpriteRenderer>();
        egSr.sprite = solidSp;
        egSr.color = new Color(1f, 0.92f, 0.65f, 0.34f);
        egSr.sortingOrder = -432;
        exitGlowGo.transform.localScale = new Vector3(3.8f, 2.5f, 1f);

        // Nhãn Cửa Ra song ngữ linh hoạt (LỐI RA / EXIT) — không còn chữ V
        GameObject exitSignGo = new GameObject("ExitDoor_Label");
        exitSignGo.transform.SetParent(intRoot.transform, false);
        exitSignGo.transform.position = IntLocalToWorld(17.0f, 1.85f);
        var exitTmp = exitSignGo.AddComponent<TextMeshPro>();
        exitTmp.text = "LỐI RA";
        exitTmp.fontSize = 4.2f;
        exitTmp.alignment = TextAlignmentOptions.Center;
        exitTmp.color = new Color(1f, 0.95f, 0.72f, 0.95f);
        exitTmp.sortingOrder = 50;
        var locExit = exitSignGo.AddComponent<SurvivalLocalizedWorldText>();
        SerializedObject locSo = new SerializedObject(locExit);
        locSo.FindProperty("textVi").stringValue = "LỐI RA";
        locSo.FindProperty("textEn").stringValue = "EXIT";
        locSo.ApplyModifiedPropertiesWithoutUndo();

        // 7. SpawnPoints & Cổng Dịch Chuyển Vào / Ra (khóa biên Camera sát tường cuối như Story!)
        GameObject spOutside = new GameObject("SpawnPoint_OutsideDoor");
        spOutside.transform.SetParent(root.transform, false);
        spOutside.transform.position = LocalToWorld(13.0f, 4.85f);

        GameObject spInside = new GameObject("SpawnPoint_InsideRoom");
        spInside.transform.SetParent(intRoot.transform, false);
        spInside.transform.position = IntLocalToWorld(17.0f, 3.6f);

        GameObject doorEnterGo = new GameObject("Door_RuinNW_Enter");
        doorEnterGo.transform.SetParent(root.transform, false);
        doorEnterGo.transform.position = LocalToWorld(13.0f, 6.45f);
        var enterCol = doorEnterGo.AddComponent<BoxCollider2D>();
        enterCol.isTrigger = true;
        enterCol.size = new Vector2(1.45f, 0.85f);
        var enterPortal = doorEnterGo.AddComponent<SurvivalIndoorDoorPortal>();

        Vector2 roomMin = new Vector2(intWorldOrigin.x, intWorldOrigin.y);
        Vector2 roomMax = new Vector2(intWorldOrigin.x + intW, intWorldOrigin.y + intH);
        WirePortal(enterPortal, spInside.transform, true, "ĐỀN CỔ PHẾ TÍCH", "ANCIENT RUIN SANCTUARY",
            requirePuzzle: true, doorId: "ruin_nw_enter", puzzlePreset: 0,
            useIndoorBounds: true, boundsMin: roomMin, boundsMax: roomMax);

        GameObject doorExitGo = new GameObject("Door_RuinNW_Exit");
        doorExitGo.transform.SetParent(intRoot.transform, false);
        doorExitGo.transform.position = IntLocalToWorld(17.0f, 0.75f);
        var exitCol = doorExitGo.AddComponent<BoxCollider2D>();
        exitCol.isTrigger = true;
        exitCol.size = new Vector2(3.8f, 1.3f);
        var exitPortal = doorExitGo.AddComponent<SurvivalIndoorDoorPortal>();
        WirePortal(exitPortal, spOutside.transform, false, "RỪNG SINH TỒN", "SURVIVAL WILDS",
            requirePuzzle: true, doorId: "ruin_nw_exit", puzzlePreset: 1);

        // Gắn Bộ Điều Khiển Hầm Ngục 4 Đợt Quái + Boss Cự Thạch Khổng Lồ (tâm hang, 55,000 HP) + 10 Phân Thân
        GameObject encGo = new GameObject("CaveDungeonEncounter");
        encGo.transform.SetParent(intRoot.transform, false);
        encGo.transform.position = IntLocalToWorld(17.0f, 11.5f);
        var encCtrl = encGo.AddComponent<CaveDungeonWaveController>();
        SerializedObject encSo = new SerializedObject(encCtrl);
        encSo.FindProperty("exitDoorPortal").objectReferenceValue = exitPortal;
        encSo.FindProperty("arenaMin").vector2Value = new Vector2(intWorldOrigin.x + 2.5f, intWorldOrigin.y + 2.5f);
        encSo.FindProperty("arenaMax").vector2Value = new Vector2(intWorldOrigin.x + intW - 2.5f, intWorldOrigin.y + intH - 4.5f);
        encSo.FindProperty("bossSpawnPos").vector2Value = new Vector2(intWorldOrigin.x + 17.0f, intWorldOrigin.y + 11.5f);
        encSo.FindProperty("monstersPerWave").intValue = 10;
        encSo.FindProperty("bossMaxHp").intValue = 55000;
        encSo.ApplyModifiedPropertiesWithoutUndo();

        // 8. Lưu Scene vĩnh viễn vào file .unity
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();

        Debug.Log($"<color=#22C55E>[RUIN TERRACE NW - NATIVE GRID]</color> Đã dựng xong Phế Tích 2 Tầng trên các lớp Grid gốc của Map 4 tại ({originX}, {originY})!");
    }

    // =========================================================================
    // HELPERS
    // =========================================================================
    private static Tilemap FindTilemap(Grid grid, string name)
    {
        Transform t = grid.transform.Find(name);
        return t != null ? t.GetComponent<Tilemap>() : null;
    }

    private static Tilemap EnsureRuinTilemap(Transform gridTransform, string name, int sortingOrder, bool withCollider)
    {
        Transform existing = gridTransform.Find(name);
        GameObject go = existing != null ? existing.gameObject : new GameObject(name);
        if (existing == null) go.transform.SetParent(gridTransform, false);

        var tm = go.GetComponent<Tilemap>();
        if (tm == null) tm = go.AddComponent<Tilemap>();
        var tr = go.GetComponent<TilemapRenderer>();
        if (tr == null) tr = go.AddComponent<TilemapRenderer>();
        tr.sortingOrder = sortingOrder;

        if (withCollider)
        {
            var tmCol = go.GetComponent<TilemapCollider2D>();
            if (tmCol == null) tmCol = go.AddComponent<TilemapCollider2D>();
            tmCol.compositeOperation = Collider2D.CompositeOperation.Merge;

            var rb = go.GetComponent<Rigidbody2D>();
            if (rb == null) rb = go.AddComponent<Rigidbody2D>();
            rb.bodyType = RigidbodyType2D.Static;

            var comp = go.GetComponent<CompositeCollider2D>();
            if (comp == null) comp = go.AddComponent<CompositeCollider2D>();
            comp.generationType = CompositeCollider2D.GenerationType.Synchronous;
        }
        return tm;
    }

    private static void ClearRegion(Tilemap tm, int minX, int maxX, int minY, int maxY)
    {
        if (tm == null) return;
        for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
                tm.SetTile(new Vector3Int(x, y, 0), null);
    }

    private static void WirePortal(SurvivalIndoorDoorPortal portal, Transform dest, bool isIndoor, string nameVi, string nameEn,
                                   bool requirePuzzle = false, string doorId = "", int puzzlePreset = 0,
                                   bool useIndoorBounds = false, Vector2 boundsMin = default, Vector2 boundsMax = default)
    {
        SerializedObject so = new SerializedObject(portal);
        so.FindProperty("destinationPoint").objectReferenceValue = dest;
        so.FindProperty("destinationIsIndoor").boolValue = isIndoor;
        so.FindProperty("areaNameVi").stringValue = nameVi;
        so.FindProperty("areaNameEn").stringValue = nameEn;
        so.FindProperty("requirePuzzleUnlock").boolValue = requirePuzzle;
        so.FindProperty("doorId").stringValue = doorId;
        so.FindProperty("puzzlePresetIndex").intValue = puzzlePreset;
        so.FindProperty("useIndoorCameraBounds").boolValue = useIndoorBounds;
        so.FindProperty("indoorBoundsMin").vector2Value = boundsMin;
        so.FindProperty("indoorBoundsMax").vector2Value = boundsMax;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static Sprite GetOrCreateSolidSprite()
    {
        string path = $"{TILES_DIR}/SolidWhite16.png";
        if (!File.Exists(path))
        {
            Texture2D tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[16 * 16];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.white;
            tex.SetPixels(pixels);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.spritePixelsPerUnit = 16f;
                ti.filterMode = FilterMode.Point;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.SaveAndReimport();
            }
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    private static Dictionary<string, Sprite> LoadSpritesByName(string assetPath)
    {
        var dict = new Dictionary<string, Sprite>();
        foreach (UnityEngine.Object obj in AssetDatabase.LoadAllAssetsAtPath(assetPath))
        {
            if (obj is Sprite sp) dict[sp.name] = sp;
        }
        return dict;
    }

    private static void ConfigurePixelArtImporter(TextureImporter ti)
    {
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = PPU;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled = false;
        ti.alphaIsTransparency = true;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.maxTextureSize = 2048;
    }

    private static void SliceGridTextureNonEmpty(string assetPath, string prefix, int cellW, int cellH)
    {
        TextureImporter ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (ti == null) throw new Exception("Không tìm thấy TextureImporter: " + assetPath);

        ConfigurePixelArtImporter(ti);
        ti.SaveAndReimport();

        // Đọc byte trực tiếp để kiểm tra ô 32x32 nào có pixel thực sự (bỏ qua 100% ô trống trong suốt!)
        Texture2D rawTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        rawTex.LoadImage(File.ReadAllBytes(assetPath));
        int w = rawTex.width;
        int h = rawTex.height;
        Color32[] allPixels = rawTex.GetPixels32();
        UnityEngine.Object.DestroyImmediate(rawTex);

        int cols = w / cellW;
        int rows = h / cellH;

        var factory = new SpriteDataProviderFactories();
        factory.Init();
        var provider = factory.GetSpriteEditorDataProviderFromObject(ti);
        provider.InitSpriteEditorDataProvider();

        var rects = new List<SpriteRect>(cols * rows);
        for (int r = 0; r < rows; r++)
        {
            int unityY = h - (r + 1) * cellH;
            for (int c = 0; c < cols; c++)
            {
                int startX = c * cellW;
                bool hasOpaque = false;
                for (int py = 0; py < cellH && !hasOpaque; py++)
                {
                    int rowOffset = (unityY + py) * w + startX;
                    for (int px = 0; px < cellW; px++)
                    {
                        if (allPixels[rowOffset + px].a > 10)
                        {
                            hasOpaque = true;
                            break;
                        }
                    }
                }
                if (!hasOpaque) continue;

                rects.Add(new SpriteRect
                {
                    name = $"{prefix}_c{c}_r{r}",
                    rect = new Rect(startX, unityY, cellW, cellH),
                    alignment = SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f),
                    spriteID = GUID.Generate()
                });
            }
        }

        provider.SetSpriteRects(rects.ToArray());
        provider.Apply();
        ti.SaveAndReimport();
    }
}
#endif
