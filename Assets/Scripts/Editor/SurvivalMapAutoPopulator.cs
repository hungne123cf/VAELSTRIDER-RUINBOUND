#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using UnityEngine.U2D;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Survival Map Auto-Populator
/// Tự động quét các mẫu kiến trúc & thiên nhiên người chơi đã dựng sẵn trong khu vực khởi đầu
/// (Đồi đất cao + Bậc thềm, Cây cổ thụ, Tháp đá cổ đại, Bụi cỏ) và nhân bản hài hòa ra khắp bản đồ Sinh Tồn.
/// - Bảo toàn 100% khu vực gốc người chơi đã vẽ & giữ nguyên mặt hồ MatHo sắc nét.
/// - Giãn cách hợp lý, phân vùng rừng/đồi tự nhiên bằng Perlin Noise, luôn chừa lối đi mượt cho Player.
/// </summary>
[InitializeOnLoad]
public static class SurvivalMapAutoPopulator
{
    private const string TRIGGER_FILE = "Temp/populate_survival_map_v1.trigger";
    private const string LAKES_TRIGGER_FILE = "Temp/populate_lakes_v2.trigger";
    private const string GRASS_GROUND_TRIGGER_FILE = "Temp/repaint_matdat_grass_v3.trigger";
    private const string ROCKS_TRIGGER_FILE = "Temp/populate_da_rocks_v4.trigger";
    private const string FIX_SEAMS_TRIGGER_FILE = "Temp/fix_tilemap_seams_v5.trigger";
    private const string FIX_TOWERS_TREES_TRIGGER_FILE = "Temp/fix_towers_lakes_trees_v6.trigger";
    private const string REPAIR_TREES_TRIGGER_FILE = "Temp/repair_all_trees_v7.trigger";
    private const string MAP4_PATH = "Assets/Scenes/Map4_CrimsonLair.unity";

    private struct LayerTile
    {
        public Tilemap layer;
        public Vector3Int offset; // relative to stamp min corner
        public TileBase tile;
    }

    private class MultiLayerStamp
    {
        public string name;
        public int width;
        public int height;
        public Vector3Int origin;
        public List<LayerTile> tiles = new List<LayerTile>();
    }

    static SurvivalMapAutoPopulator()
    {
        EditorApplication.update += CheckTrigger;
    }

    private static void CheckTrigger()
    {
        if (File.Exists(TRIGGER_FILE))
        {
            try { File.Delete(TRIGGER_FILE); } catch { }
            PopulateAcrossMap();
        }
        if (File.Exists(LAKES_TRIGGER_FILE))
        {
            try { File.Delete(LAKES_TRIGGER_FILE); } catch { }
            PopulateLakesAcrossMap();
        }
        if (File.Exists(GRASS_GROUND_TRIGGER_FILE))
        {
            try { File.Delete(GRASS_GROUND_TRIGGER_FILE); } catch { }
            RepaintMatDatWithLushGrass();
        }
        if (File.Exists(ROCKS_TRIGGER_FILE))
        {
            try { File.Delete(ROCKS_TRIGGER_FILE); } catch { }
            PopulateRocksAndPillarsOnDa();
        }
        if (File.Exists(FIX_SEAMS_TRIGGER_FILE))
        {
            try { File.Delete(FIX_SEAMS_TRIGGER_FILE); } catch { }
            FixTilemapBlackSeams();
        }
        if (File.Exists(FIX_TOWERS_TREES_TRIGGER_FILE))
        {
            try { File.Delete(FIX_TOWERS_TREES_TRIGGER_FILE); } catch { }
            FixTowersCleanLakesAndAddTrees();
        }
        if (File.Exists(REPAIR_TREES_TRIGGER_FILE))
        {
            try { File.Delete(REPAIR_TREES_TRIGGER_FILE); } catch { }
            RepairAllTreesOnMap();
        }
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Sửa Toàn Bộ Cây Bị Khuyết Thành 100% Nguyên Vẹn")]
    public static void RepairAllTreesOnMap()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.name.Contains("Map4"))
        {
            if (File.Exists(MAP4_PATH))
                scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
            else return;
        }

        Grid grid = Object.FindAnyObjectByType<Grid>();
        if (grid == null) return;

        Tilemap tmMatHo  = FindTilemap(grid, "MatHo");
        Tilemap tmCayGoc = FindTilemap(grid, "Cay_Goc");
        Tilemap tmCay    = FindTilemap(grid, "Cay");
        if (tmCayGoc == null || tmCay == null) return;

        // 1. Đo vùng hồ nước để xóa nguyên cây nào bị lấn hồ (không bao giờ cắt nửa cây!)
        List<Rect> lakeWorldRects = new List<Rect>();
        if (tmMatHo != null)
        {
            tmMatHo.CompressBounds();
            BoundsInt hb = tmMatHo.cellBounds;
            Vector3 cellSize = tmMatHo.layoutGrid != null ? tmMatHo.layoutGrid.cellSize : Vector3.one;
            for (int y = hb.yMin; y < hb.yMax; y++)
            {
                for (int x = hb.xMin; x < hb.xMax; x++)
                {
                    Vector3Int c = new Vector3Int(x, y, 0);
                    if (!tmMatHo.HasTile(c)) continue;
                    Vector3 center = tmMatHo.GetCellCenterWorld(c);
                    Sprite sp = tmMatHo.GetSprite(c);
                    float rw = sp != null ? Mathf.Max(cellSize.x, sp.bounds.size.x) : cellSize.x;
                    float rh = sp != null ? Mathf.Max(cellSize.y, sp.bounds.size.y) : cellSize.y;
                    lakeWorldRects.Add(new Rect(center.x - rw * 0.5f - 1.5f, center.y - rh * 0.5f - 1.5f, rw + 3.0f, rh + 3.0f));
                }
            }
        }

        // 2. Quét toàn bộ cụm gốc cây trên Cay_Goc và xác định vị trí gốc + loài cây (Tree 1 hay Tree 2 trong Atlas-Props)
        tmCayGoc.CompressBounds();
        BoundsInt gb = tmCayGoc.cellBounds;
        var visited = new HashSet<Vector2Int>();
        var treeAnchors = new List<(Vector3Int anchor, bool isTree1)>();

        for (int y = gb.yMin; y < gb.yMax; y++)
        {
            for (int x = gb.xMin; x < gb.xMax; x++)
            {
                Vector2Int start = new Vector2Int(x, y);
                if (visited.Contains(start)) continue;
                Vector3Int sc = new Vector3Int(x, y, 0);
                if (!tmCayGoc.HasTile(sc)) continue;

                // BFS gom cụm gốc cây
                var q = new Queue<Vector2Int>();
                q.Enqueue(start);
                visited.Add(start);
                int minX = x, minY = y;
                bool isTree1 = false;

                while (q.Count > 0)
                {
                    Vector2Int cur = q.Dequeue();
                    if (cur.x < minX) minX = cur.x;
                    if (cur.y < minY) minY = cur.y;

                    TileBase tb = tmCayGoc.GetTile(new Vector3Int(cur.x, cur.y, 0));
                    if (tb != null && (tb.name == "Atlas-Props_52" || tb.name == "Atlas-Props_53" || tb.name == "Atlas-Props_54" ||
                                       tb.name == "Atlas-Props_40" || tb.name == "Atlas-Props_41" || tb.name == "Atlas-Props_42"))
                    {
                        isTree1 = true;
                    }

                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            Vector2Int nb = new Vector2Int(cur.x + dx, cur.y + dy);
                            if (!visited.Contains(nb) && tmCayGoc.HasTile(new Vector3Int(nb.x, nb.y, 0)))
                            {
                                visited.Add(nb);
                                q.Enqueue(nb);
                            }
                        }
                    }
                }

                treeAnchors.Add((new Vector3Int(minX, minY, 0), isTree1));
            }
        }

        // 3. Xóa sạch Cay_Goc & Cay cũ (tránh lá lẻ / cây bị cắt nửa), rồi đặt lại 100% cây NGUYÊN VẸN ĐỦ 4 CỘT x 6 HÀNG!
        tmCayGoc.ClearAllTiles();
        tmCay.ClearAllTiles();

        // Định nghĩa mẫu 20 ô đầy đủ cho Cây 1 (vàng tươi) & Cây 2 (vàng rêu) trong Atlas-Props
        (int dx, int dy, string tile, bool isTrunk)[] tree1Template = new (int, int, string, bool)[]
        {
            (0,0,"Atlas-Props_52",true),  (1,0,"Atlas-Props_53",true),  (2,0,"Atlas-Props_54",true),
            (0,1,"Atlas-Props_40",true),  (1,1,"Atlas-Props_41",true),  (2,1,"Atlas-Props_42",true),
            (0,2,"Atlas-Props_30",false), (1,2,"Atlas-Props_31",false), (2,2,"Atlas-Props_32",false), (3,2,"Atlas-Props_33",false),
            (0,3,"Atlas-Props_18",false), (1,3,"Atlas-Props_19",false), (2,3,"Atlas-Props_20",false), (3,3,"Atlas-Props_21",false),
            (0,4,"Atlas-Props_7",false),  (1,4,"Atlas-Props_8",false),  (2,4,"Atlas-Props_9",false),  (3,4,"Atlas-Props_10",false),
            (1,5,"Atlas-Props_0",false),  (2,5,"Atlas-Props_1",false)
        };

        (int dx, int dy, string tile, bool isTrunk)[] tree2Template = new (int, int, string, bool)[]
        {
            (0,0,"Atlas-Props_55",true),  (1,0,"Atlas-Props_56",true),  (2,0,"Atlas-Props_57",true),
            (0,1,"Atlas-Props_43",true),  (1,1,"Atlas-Props_44",true),  (2,1,"Atlas-Props_45",true),
            (0,2,"Atlas-Props_34",false), (1,2,"Atlas-Props_35",false), (2,2,"Atlas-Props_36",false), (3,2,"Atlas-Props_37",false),
            (0,3,"Atlas-Props_22",false), (1,3,"Atlas-Props_23",false), (2,3,"Atlas-Props_24",false), (3,3,"Atlas-Props_25",false),
            (0,4,"Atlas-Props_11",false), (1,4,"Atlas-Props_12",false), (2,4,"Atlas-Props_13",false), (3,4,"Atlas-Props_14",false),
            (1,5,"Atlas-Props_2",false),  (2,5,"Atlas-Props_3",false)
        };

        int repairedCount = 0;
        int removedNearLake = 0;

        foreach (var entry in treeAnchors)
        {
            Vector3Int a = entry.anchor;
            // Kiểm tra 4 góc của cây 4x6 có dính hồ nước không -> nếu dính thì bỏ nguyên cây (không cắt nửa!)
            Vector3 p00 = tmCayGoc.GetCellCenterWorld(a);
            Vector3 p30 = tmCayGoc.GetCellCenterWorld(a + new Vector3Int(3, 0, 0));
            Vector3 p05 = tmCayGoc.GetCellCenterWorld(a + new Vector3Int(0, 5, 0));
            Vector3 p35 = tmCayGoc.GetCellCenterWorld(a + new Vector3Int(3, 5, 0));
            if (IsInsideAnyLake(p00, lakeWorldRects) || IsInsideAnyLake(p30, lakeWorldRects) ||
                IsInsideAnyLake(p05, lakeWorldRects) || IsInsideAnyLake(p35, lakeWorldRects))
            {
                removedNearLake++;
                continue;
            }

            var tpl = entry.isTree1 ? tree1Template : tree2Template;
            for (int i = 0; i < tpl.Length; i++)
            {
                TileBase tb = LoadExtractedTile(tpl[i].tile);
                if (tb == null) continue;
                Tilemap dest = tpl[i].isTrunk ? tmCayGoc : tmCay;
                dest.SetTile(a + new Vector3Int(tpl[i].dx, tpl[i].dy, 0), tb);
            }
            repairedCount++;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log($"<color=#22C55E>[TREE REPAIR]</color> Đã phục hồi 100% nguyên vẹn (đủ 4x6 ô, không khuyết mép phải) cho {repairedCount} cây trên toàn bản đồ! (Loại bỏ sạch {removedNearLake} cây lấn sát hồ nước).");
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Chuyển Tháp Đá Sang Tuong + Dọn Hồ + Thêm 700 Cây")]
    public static void FixTowersCleanLakesAndAddTrees()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.name.Contains("Map4"))
        {
            if (File.Exists(MAP4_PATH))
                scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
            else return;
        }

        Grid grid = Object.FindAnyObjectByType<Grid>();
        if (grid == null) return;

        Tilemap tmMatDat       = FindTilemap(grid, "MatDat");
        Tilemap tmMatHo        = FindTilemap(grid, "MatHo");
        Tilemap tmCo           = FindTilemap(grid, "Co");
        Tilemap tmDa           = FindTilemap(grid, "Da");
        Tilemap tmTuong        = FindTilemap(grid, "Tuong");
        Tilemap tmDatCao1      = FindTilemap(grid, "DatCao_Tang1");
        Tilemap tmDatCao2      = FindTilemap(grid, "DatCao_Tang2");
        Tilemap tmBacThem      = FindTilemap(grid, "BacThem");
        Tilemap tmBacThemThanh = FindTilemap(grid, "BacThem_Thanh");
        Tilemap tmCayGoc       = FindTilemap(grid, "Cay_Goc");
        Tilemap tmCay          = FindTilemap(grid, "Cay");

        // 1. CHUYỂN TOÀN BỘ THÁP ĐÁ CAM (Atlas-Props 71..75, 86..90, 101..105, 111..115, 123..127, 133..137) TỪ Cay & Cay_Goc SANG Tuong
        HashSet<string> towerTileNames = new HashSet<string>
        {
            "Atlas-Props_71", "Atlas-Props_72", "Atlas-Props_73", "Atlas-Props_74", "Atlas-Props_75",
            "Atlas-Props_86", "Atlas-Props_87", "Atlas-Props_88", "Atlas-Props_89", "Atlas-Props_90",
            "Atlas-Props_101", "Atlas-Props_102", "Atlas-Props_103", "Atlas-Props_104", "Atlas-Props_105",
            "Atlas-Props_111", "Atlas-Props_112", "Atlas-Props_113", "Atlas-Props_114", "Atlas-Props_115",
            "Atlas-Props_123", "Atlas-Props_124", "Atlas-Props_125", "Atlas-Props_126", "Atlas-Props_127",
            "Atlas-Props_133", "Atlas-Props_134", "Atlas-Props_135", "Atlas-Props_136", "Atlas-Props_137"
        };

        int movedTowerTiles = 0;
        Tilemap[] treeLayers = new Tilemap[] { tmCayGoc, tmCay };
        if (tmTuong != null)
        {
            foreach (var srcTm in treeLayers)
            {
                if (srcTm == null) continue;
                srcTm.CompressBounds();
                BoundsInt sb = srcTm.cellBounds;
                for (int y = sb.yMin; y < sb.yMax; y++)
                {
                    for (int x = sb.xMin; x < sb.xMax; x++)
                    {
                        Vector3Int c = new Vector3Int(x, y, 0);
                        TileBase tb = srcTm.GetTile(c);
                        if (tb == null) continue;
                        if (towerTileNames.Contains(tb.name))
                        {
                            tmTuong.SetTile(c, tb);
                            srcTm.SetTile(c, null);
                            movedTowerTiles++;
                        }
                    }
                }
            }
        }

        // 2. ĐO TẤT CẢ CÁC VÙNG HỒ NƯỚC THỰC TẾ (theo Sprite.bounds + đệm bờ 2.5m) VÀ DỌN SẠCH CÂY / CỎ / HOA / ĐÁ TRÊN MẶT HỒ
        List<Rect> lakeWorldRects = new List<Rect>();
        if (tmMatHo != null)
        {
            tmMatHo.CompressBounds();
            BoundsInt hb = tmMatHo.cellBounds;
            Vector3 cellSize = tmMatHo.layoutGrid != null ? tmMatHo.layoutGrid.cellSize : Vector3.one;
            for (int y = hb.yMin; y < hb.yMax; y++)
            {
                for (int x = hb.xMin; x < hb.xMax; x++)
                {
                    Vector3Int c = new Vector3Int(x, y, 0);
                    if (!tmMatHo.HasTile(c)) continue;
                    Vector3 center = tmMatHo.GetCellCenterWorld(c);
                    Sprite sp = tmMatHo.GetSprite(c);
                    float rw = sp != null ? Mathf.Max(cellSize.x, sp.bounds.size.x) : cellSize.x;
                    float rh = sp != null ? Mathf.Max(cellSize.y, sp.bounds.size.y) : cellSize.y;
                    // Mở rộng đệm 2.5m quanh mặt nước để cỏ/hoa/cây không lấn xuống mép nước
                    lakeWorldRects.Add(new Rect(center.x - rw * 0.5f - 2.5f, center.y - rh * 0.5f - 2.5f, rw + 5.0f, rh + 5.0f));
                }
            }
        }

        // Dọn sạch Tilemap Cay_Goc, Cay, Co, Da nằm đè lên mặt hồ
        int clearedLakeTiles = 0;
        Tilemap[] cleanFromLakes = new Tilemap[] { tmCayGoc, tmCay, tmCo, tmDa };
        foreach (var tm in cleanFromLakes)
        {
            if (tm == null) continue;
            tm.CompressBounds();
            BoundsInt tb = tm.cellBounds;
            for (int y = tb.yMin; y < tb.yMax; y++)
            {
                for (int x = tb.xMin; x < tb.xMax; x++)
                {
                    Vector3Int c = new Vector3Int(x, y, 0);
                    if (!tm.HasTile(c)) continue;
                    Vector3 wp = tm.GetCellCenterWorld(c);
                    if (IsInsideAnyLake(wp, lakeWorldRects))
                    {
                        tm.SetTile(c, null);
                        clearedLakeTiles++;
                    }
                }
            }
        }

        // Dọn sạch GameObject Cỏ Tương Tác & Hoa (Map4_InteractiveGrass, Map4_AnimatedFlowers) nằm trên mặt hồ
        int clearedFloraObjs = 0;
        string[] floraRoots = new string[] { "Map4_InteractiveGrass", "Map4_AnimatedFlowers" };
        foreach (string rootName in floraRoots)
        {
            GameObject root = GameObject.Find(rootName);
            if (root == null) continue;
            for (int i = root.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = root.transform.GetChild(i);
                if (IsInsideAnyLake(child.position, lakeWorldRects))
                {
                    Object.DestroyImmediate(child.gameObject);
                    clearedFloraObjs++;
                }
            }
        }

        // 3. NHÂN BẢN THÊM +700 CÂY CỔ THỤ KHẮP BẢN ĐỒ (chỉ trên đất khô, né sạch hồ nước, tường, đồi, đá)
        int addedTrees = 0;
        if (tmMatDat != null && tmCayGoc != null && tmCay != null)
        {
            BoundsInt sampleZone = new BoundsInt(-30, -15, 0, 40, 40, 1);
            var treeStamps = ExtractConnectedStamps(new List<Tilemap> { tmCayGoc, tmCay }, sampleZone, "TreeOnly", clusterGap: 1);
            MultiLayerStamp treeStamp = GetLargestStamp(treeStamps);

            if (treeStamp != null)
            {
                tmMatDat.CompressBounds();
                BoundsInt mapBounds = tmMatDat.cellBounds;
                int minX = mapBounds.xMin + 16;
                int maxX = mapBounds.xMax - 16 - treeStamp.width;
                int minY = mapBounds.yMin + 16;
                int maxY = mapBounds.yMax - 16 - treeStamp.height;

                RectInt startSafeZone = new RectInt(-22, -14, 48, 44);
                Tilemap[] blockers = new Tilemap[] { tmMatHo, tmTuong, tmDatCao1, tmDatCao2, tmBacThem, tmBacThemThanh, tmDa, tmCayGoc, tmCay };

                System.Random rng = new System.Random(314159);
                int targetNewTrees = 700;
                int attempts = 0;

                while (addedTrees < targetNewTrees && attempts < 22000)
                {
                    attempts++;
                    int cx = rng.Next(minX, maxX);
                    int cy = rng.Next(minY, maxY);
                    if (startSafeZone.Contains(new Vector2Int(cx, cy))) continue;

                    // Kiểm tra toàn bộ footprint cây + đệm 1 ô đều sạch & không dính hồ nước
                    Vector3 centerW = tmMatDat.GetCellCenterWorld(new Vector3Int(cx + treeStamp.width / 2, cy + treeStamp.height / 2, 0));
                    if (IsInsideAnyLake(centerW, lakeWorldRects)) continue;
                    Vector3 botW = tmMatDat.GetCellCenterWorld(new Vector3Int(cx, cy, 0));
                    if (IsInsideAnyLake(botW, lakeWorldRects)) continue;
                    Vector3 topW = tmMatDat.GetCellCenterWorld(new Vector3Int(cx + treeStamp.width, cy + treeStamp.height, 0));
                    if (IsInsideAnyLake(topW, lakeWorldRects)) continue;

                    if (!IsFootprintClear(tmMatDat, blockers, cx - 1, cy - 1, treeStamp.width + 2, treeStamp.height + 2)) continue;

                    StampToTilemaps(treeStamp, new Vector3Int(cx, cy, 0));
                    addedTrees++;
                }
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log($"<color=#22C55E>[SURVIVAL MAP CLEANUP]</color> HOÀN TẤT!\n" +
                  $"• Đã chuyển {movedTowerTiles} ô Tháp Đá Cam từ Cay/Cay_Goc sang lớp Tuong (không chặt được nữa!)\n" +
                  $"• Đã dọn sạch {clearedLakeTiles} ô gạch & {clearedFloraObjs} bụi cỏ/hoa bị nằm trên mặt hồ\n" +
                  $"• Đã trồng thêm +{addedTrees} Cây Cổ Thụ khắp bản đồ (né sạch toàn bộ hồ nước)!");
    }

    private static bool IsInsideAnyLake(Vector3 worldPos, List<Rect> lakeRects)
    {
        Vector2 p = new Vector2(worldPos.x, worldPos.y);
        for (int i = 0; i < lakeRects.Count; i++)
        {
            if (lakeRects[i].Contains(p)) return true;
        }
        return false;
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Xóa Sạch Đường Kẽ Đen Tilemap (Zero-Seam)")]
    public static void FixTilemapBlackSeams()
    {
        // 1. Ép FilterMode.Point + tắt MipMap + tắt nén cho Tileset-Terrain2 & Atlas-Props
        string[] texPaths = new string[]
        {
            "Assets/ART/EPIC RPG World Pack - [FREE Demo]Ancient Ruins - Copia/Tilesets/Tileset-Terrain2.png",
            "Assets/ART/EPIC RPG World Pack - [FREE Demo]Ancient Ruins - Copia/Props/Atlas-Props.png"
        };

        List<Object> atlasPackables = new List<Object>();
        foreach (string path in texPaths)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp != null)
            {
                bool changed = false;
                if (imp.filterMode != FilterMode.Point) { imp.filterMode = FilterMode.Point; changed = true; }
                if (imp.mipmapEnabled) { imp.mipmapEnabled = false; changed = true; }
                if (imp.wrapMode != TextureWrapMode.Clamp) { imp.wrapMode = TextureWrapMode.Clamp; changed = true; }
                if (imp.textureCompression != TextureImporterCompression.Uncompressed)
                {
                    imp.textureCompression = TextureImporterCompression.Uncompressed;
                    changed = true;
                }
                if (changed) imp.SaveAndReimport();
            }

            Object texObj = AssetDatabase.LoadAssetAtPath<Object>(path);
            if (texObj != null) atlasPackables.Add(texObj);
        }

        // 2. Tạo SpriteAtlas có padding 4px (Unity tự nhân biên pixel chống rò UV giữa các ô gạch 100%)
        string atlasPath = "Assets/ART/Map3_Extracted/SurvivalTerrain_ZeroSeam.spriteatlas";
        SpriteAtlas atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(atlasPath);
        if (atlas == null)
        {
            atlas = new SpriteAtlas();
            AssetDatabase.CreateAsset(atlas, atlasPath);
        }

        var packSettings = new SpriteAtlasPackingSettings
        {
            blockOffset = 1,
            enableRotation = false,
            enableTightPacking = false,
            padding = 4
        };
        atlas.SetPackingSettings(packSettings);

        var texSettings = new SpriteAtlasTextureSettings
        {
            readable = false,
            generateMipMaps = false,
            sRGB = true,
            filterMode = FilterMode.Point
        };
        atlas.SetTextureSettings(texSettings);

        if (atlasPackables.Count > 0)
        {
            atlas.Remove(atlas.GetPackables());
            atlas.Add(atlasPackables.ToArray());
        }
        EditorUtility.SetDirty(atlas);
        AssetDatabase.SaveAssets();
        SpriteAtlasUtility.PackAtlases(new SpriteAtlas[] { atlas }, EditorUserBuildSettings.activeBuildTarget);

        // 3. Tắt MSAA & đổi màu nền Camera khớp màu cỏ xanh để triệt tiêu 100% khe đen sub-pixel trên mọi GPU
        Scene scene = SceneManager.GetActiveScene();
        if (scene.IsValid() && scene.name.Contains("Map4"))
        {
            Camera cam = Camera.main ?? Object.FindAnyObjectByType<Camera>();
            if (cam != null)
            {
                cam.allowMSAA = false;
                cam.backgroundColor = new Color(0.47f, 0.58f, 0.27f, 1f);
                EditorUtility.SetDirty(cam);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        Debug.Log("<color=#22C55E>[ZERO-SEAM FIX]</color> Đã tắt Bilinear/MipMap/MSAA, đóng gói SpriteAtlas Padding=4px và đồng bộ màu nền Camera! Hết sạch đường kẽ đen Tilemap!");
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Nhân Bản Đá & Trụ Đá Lên Lớp Da")]
    public static void PopulateRocksAndPillarsOnDa()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.name.Contains("Map4"))
        {
            if (File.Exists(MAP4_PATH))
                scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
            else return;
        }

        Grid grid = Object.FindAnyObjectByType<Grid>();
        if (grid == null) return;

        Tilemap tmMatDat       = FindTilemap(grid, "MatDat");
        Tilemap tmMatHo        = FindTilemap(grid, "MatHo");
        Tilemap tmTuong        = FindTilemap(grid, "Tuong");
        Tilemap tmDa           = FindTilemap(grid, "Da");
        Tilemap tmBacThem      = FindTilemap(grid, "BacThem");
        Tilemap tmBacThemThanh = FindTilemap(grid, "BacThem_Thanh");
        Tilemap tmCayGoc       = FindTilemap(grid, "Cay_Goc");
        Tilemap tmCay          = FindTilemap(grid, "Cay");

        if (tmMatDat == null || tmDa == null)
        {
            Debug.LogWarning("[SurvivalMapAutoPopulator] Thiếu lớp MatDat hoặc Da!");
            return;
        }

        // Load đúng 9 hòn đá nhỏ (1x1), 3 tảng đá lớn (2x1) và 1 trụ đá cổ đại (2x3) từ Atlas-Props
        string[] smallRockNames = new string[]
        {
            "Atlas-Props_64", "Atlas-Props_65", "Atlas-Props_66",
            "Atlas-Props_76", "Atlas-Props_77", "Atlas-Props_78",
            "Atlas-Props_91", "Atlas-Props_92", "Atlas-Props_93"
        };
        List<TileBase> smallRocks = LoadExtractedTiles(smallRockNames);

        TileBase[][] bigBoulders = new TileBase[][]
        {
            new TileBase[] { LoadExtractedTile("Atlas-Props_67"), LoadExtractedTile("Atlas-Props_68") },
            new TileBase[] { LoadExtractedTile("Atlas-Props_79"), LoadExtractedTile("Atlas-Props_80") },
            new TileBase[] { LoadExtractedTile("Atlas-Props_94"), LoadExtractedTile("Atlas-Props_95") }
        };

        // Trụ đá cổ đại 2x3 (hàng dưới -> hàng giữa -> hàng trên)
        TileBase[] pillarBot = new TileBase[] { LoadExtractedTile("Atlas-Props_96"), LoadExtractedTile("Atlas-Props_97") };
        TileBase[] pillarMid = new TileBase[] { LoadExtractedTile("Atlas-Props_81"), LoadExtractedTile("Atlas-Props_82") };
        TileBase[] pillarTop = new TileBase[] { LoadExtractedTile("Atlas-Props_69"), LoadExtractedTile("Atlas-Props_70") };
        bool hasPillar = pillarBot[0] != null && pillarMid[0] != null && pillarTop[0] != null;

        tmMatDat.CompressBounds();
        BoundsInt mapBounds = tmMatDat.cellBounds;
        int minX = mapBounds.xMin + 18;
        int maxX = mapBounds.xMax - 18;
        int minY = mapBounds.yMin + 18;
        int maxY = mapBounds.yMax - 18;

        // Tránh vùng khởi đầu gốc của người chơi
        RectInt startSafeZone = new RectInt(-25, -15, 55, 50);
        Tilemap[] blockers = new Tilemap[] { tmMatHo, tmTuong, tmBacThem, tmBacThemThanh, tmCayGoc, tmCay, tmDa };

        System.Random rng = new System.Random(90926);
        int placedPillars = 0;
        int placedBoulders = 0;
        int placedSmall = 0;

        // 1. Nhân bản 95 Trụ Đá Cổ Đại (2x3)
        if (hasPillar)
        {
            int attempts = 0;
            while (placedPillars < 95 && attempts < 4000)
            {
                attempts++;
                int x = rng.Next(minX, maxX - 3);
                int y = rng.Next(minY, maxY - 4);
                if (startSafeZone.Contains(new Vector2Int(x, y))) continue;
                if (!IsFootprintClear(tmMatDat, blockers, x - 1, y - 1, 4, 5)) continue;

                tmDa.SetTile(new Vector3Int(x,     y,     0), pillarBot[0]);
                tmDa.SetTile(new Vector3Int(x + 1, y,     0), pillarBot[1]);
                tmDa.SetTile(new Vector3Int(x,     y + 1, 0), pillarMid[0]);
                tmDa.SetTile(new Vector3Int(x + 1, y + 1, 0), pillarMid[1]);
                tmDa.SetTile(new Vector3Int(x,     y + 2, 0), pillarTop[0]);
                tmDa.SetTile(new Vector3Int(x + 1, y + 2, 0), pillarTop[1]);
                placedPillars++;
            }
        }

        // 2. Nhân bản 190 Tảng Đá Lớn (2x1)
        {
            int attempts = 0;
            while (placedBoulders < 190 && attempts < 6000)
            {
                attempts++;
                int x = rng.Next(minX, maxX - 3);
                int y = rng.Next(minY, maxY - 2);
                if (startSafeZone.Contains(new Vector2Int(x, y))) continue;
                if (!IsFootprintClear(tmMatDat, blockers, x - 1, y - 1, 4, 3)) continue;

                var pair = bigBoulders[rng.Next(bigBoulders.Length)];
                if (pair[0] == null || pair[1] == null) continue;

                tmDa.SetTile(new Vector3Int(x,     y, 0), pair[0]);
                tmDa.SetTile(new Vector3Int(x + 1, y, 0), pair[1]);
                placedBoulders++;
            }
        }

        // 3. Nhân bản 340 Hòn Đá Nhỏ (1x1)
        if (smallRocks.Count > 0)
        {
            int attempts = 0;
            while (placedSmall < 340 && attempts < 8000)
            {
                attempts++;
                int x = rng.Next(minX, maxX - 2);
                int y = rng.Next(minY, maxY - 2);
                if (startSafeZone.Contains(new Vector2Int(x, y))) continue;
                if (!IsFootprintClear(tmMatDat, blockers, x - 1, y - 1, 3, 3)) continue;

                tmDa.SetTile(new Vector3Int(x, y, 0), smallRocks[rng.Next(smallRocks.Count)]);
                placedSmall++;
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log($"<color=#F59E0B>[SURVIVAL POPULATOR]</color> Đã nhân bản đá lên lớp Da (có Collider cứng):\n" +
                  $"• Trụ Đá Cổ Đại (2x3): +{placedPillars}\n" +
                  $"• Tảng Đá Lớn (2x1): +{placedBoulders}\n" +
                  $"• Hòn Đá Nhỏ (1x1): +{placedSmall}\n" +
                  $"Đã lưu Scene Map4_CrimsonLair.unity thành công!");
    }

    private static bool IsFootprintClear(Tilemap matDat, Tilemap[] blockers, int xMin, int yMin, int w, int h)
    {
        for (int y = yMin; y < yMin + h; y++)
        {
            for (int x = xMin; x < xMin + w; x++)
            {
                Vector3Int c = new Vector3Int(x, y, 0);
                if (!matDat.HasTile(c)) return false;
                for (int k = 0; k < blockers.Length; k++)
                {
                    if (blockers[k] != null && blockers[k].HasTile(c)) return false;
                }
            }
        }
        return true;
    }

    private static TileBase LoadExtractedTile(string name)
    {
        return AssetDatabase.LoadAssetAtPath<TileBase>($"Assets/ART/Map3_Extracted/{name}.asset");
    }

    private static List<TileBase> LoadExtractedTiles(string[] names)
    {
        var list = new List<TileBase>();
        for (int i = 0; i < names.Length; i++)
        {
            TileBase tb = LoadExtractedTile(names[i]);
            if (tb != null) list.Add(tb);
        }
        return list;
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Đổi Nền MatDat Sang Cỏ Xanh (Tileset-Terrain2)")]
    public static void RepaintMatDatWithLushGrass()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.name.Contains("Map4"))
        {
            if (File.Exists(MAP4_PATH))
                scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
            else return;
        }

        Grid grid = Object.FindAnyObjectByType<Grid>();
        if (grid == null) return;

        Tilemap tmMatDat = FindTilemap(grid, "MatDat");
        if (tmMatDat == null)
        {
            Debug.LogWarning("[SurvivalMapAutoPopulator] Không tìm thấy lớp MatDat!");
            return;
        }

        // Nhóm cỏ nền mượt (78% diện tích để mắt dễ nhìn khi đánh nhau)
        string[] baseGrassNames = new string[]
        {
            "Tileset-Terrain2_47",
            "Tileset-Terrain2_79",
            "Tileset-Terrain2_83",
            "Tileset-Terrain2_96",
            "Tileset-Terrain2_97",
            "Tileset-Terrain2_98",
            "Tileset-Terrain2_99",
            "Tileset-Terrain2_100",
            "Tileset-Terrain2_111",
            "Tileset-Terrain2_112",
            "Tileset-Terrain2_113",
            "Tileset-Terrain2_114",
            "Tileset-Terrain2_115"
        };

        // Nhóm cỏ bụi điểm xuyết tự nhiên (22% diện tích tạo chiều sâu sinh động)
        string[] accentGrassNames = new string[]
        {
            "Tileset-Terrain2_25",
            "Tileset-Terrain2_46",
            "Tileset-Terrain2_48",
            "Tileset-Terrain2_64",
            "Tileset-Terrain2_120",
            "Tileset-Terrain2_121",
            "Tileset-Terrain2_122",
            "Tileset-Terrain2_123",
            "Tileset-Terrain2_124"
        };

        List<TileBase> baseTiles = LoadTerrain2Tiles(baseGrassNames);
        List<TileBase> accentTiles = LoadTerrain2Tiles(accentGrassNames);

        if (baseTiles.Count == 0)
        {
            Debug.LogError("[SurvivalMapAutoPopulator] Không load được các tile cỏ từ Assets/ART/Map3_Extracted/Tileset-Terrain2_*.asset!");
            return;
        }

        tmMatDat.CompressBounds();
        BoundsInt b = tmMatDat.cellBounds;
        TileBase[] existing = tmMatDat.GetTilesBlock(b);
        TileBase[] updated = new TileBase[existing.Length];

        int w = b.size.x;
        int h = b.size.y;
        int replacedCount = 0;

        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            int wy = b.yMin + y;
            for (int x = 0; x < w; x++)
            {
                int idx = row + x;
                if (existing[idx] == null)
                {
                    updated[idx] = null;
                    continue;
                }

                int wx = b.xMin + x;
                // Hash xác định (deterministic) cho từng ô để không lặp kiểu bàn cờ
                uint hash = (uint)(wx * 73856093 ^ wy * 19349663 ^ 83492791);
                hash ^= hash >> 13;
                hash *= 1274126177u;
                hash ^= hash >> 16;

                float patchNoise = Mathf.PerlinNoise((wx + 1000f) * 0.06f, (wy + 1000f) * 0.06f);
                bool useAccent = accentTiles.Count > 0 && ((hash % 100u) < (patchNoise > 0.58f ? 35u : 12u));

                updated[idx] = useAccent
                    ? accentTiles[(int)(hash % (uint)accentTiles.Count)]
                    : baseTiles[(int)(hash % (uint)baseTiles.Count)];
                replacedCount++;
            }
        }

        tmMatDat.SetTilesBlock(b, updated);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log($"<color=#22C55E>[SURVIVAL POPULATOR]</color> Đã phủ nền cỏ xanh tự nhiên ({baseTiles.Count} mẫu nền + {accentTiles.Count} mẫu điểm xuyết) lên {replacedCount:N0} ô MatDat và lưu Scene thành công!");
    }

    private static List<TileBase> LoadTerrain2Tiles(string[] names)
    {
        var list = new List<TileBase>();
        for (int i = 0; i < names.Length; i++)
        {
            string path = $"Assets/ART/Map3_Extracted/{names[i]}.asset";
            TileBase tb = AssetDatabase.LoadAssetAtPath<TileBase>(path);
            if (tb != null) list.Add(tb);
        }
        return list;
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Nhân Bản Hồ Nước Ra Khắp Map")]
    public static void PopulateLakesAcrossMap()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.name.Contains("Map4"))
        {
            if (File.Exists(MAP4_PATH))
                scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
            else return;
        }

        Grid grid = Object.FindAnyObjectByType<Grid>();
        if (grid == null) return;

        Tilemap tmMatDat       = FindTilemap(grid, "MatDat");
        Tilemap tmMatHo        = FindTilemap(grid, "MatHo");
        Tilemap tmTuong        = FindTilemap(grid, "Tuong");
        Tilemap tmCo           = FindTilemap(grid, "Co");
        Tilemap tmDa           = FindTilemap(grid, "Da");
        Tilemap tmDatCao1      = FindTilemap(grid, "DatCao_Tang1");
        Tilemap tmDatCao2      = FindTilemap(grid, "DatCao_Tang2");
        Tilemap tmBacThem      = FindTilemap(grid, "BacThem");
        Tilemap tmBacThemThanh = FindTilemap(grid, "BacThem_Thanh");
        Tilemap tmCayGoc       = FindTilemap(grid, "Cay_Goc");
        Tilemap tmCay          = FindTilemap(grid, "Cay");

        if (tmMatDat == null || tmMatHo == null)
        {
            Debug.LogWarning("[SurvivalMapAutoPopulator] Thiếu MatDat hoặc MatHo!");
            return;
        }

        // 1. Trích xuất mẫu Hồ Nước gốc (MatHo + viền đá xanh Tuong ôm quanh hồ gốc trong vùng X[-8..26], Y[-2..40])
        BoundsInt lakeSampleZone = new BoundsInt(-8, -2, 0, 34, 42, 1);
        List<Tilemap> lakeOnly = new List<Tilemap> { tmMatHo };
        var lakeStamps = ExtractConnectedStamps(lakeOnly, lakeSampleZone, "Lake", clusterGap: 4);
        MultiLayerStamp baseLake = GetLargestStamp(lakeStamps);
        if (baseLake == null)
        {
            Debug.LogWarning("[SurvivalMapAutoPopulator] Không tìm thấy mẫu hồ nước trên lớp MatHo!");
            return;
        }

        // Kèm luôn các ô tường đá xanh (Tuong) bao quanh mép hồ gốc (mở rộng +5 ô quanh baseLake)
        if (tmTuong != null)
        {
            int wxMin = baseLake.origin.x - 5;
            int wxMax = baseLake.origin.x + baseLake.width + 5;
            int wyMin = baseLake.origin.y - 3;
            int wyMax = baseLake.origin.y + baseLake.height + 6;
            for (int y = wyMin; y <= wyMax; y++)
            {
                for (int x = wxMin; x <= wxMax; x++)
                {
                    // Tránh tường biên đáy map (y <= -4)
                    if (y <= -4) continue;
                    Vector3Int c = new Vector3Int(x, y, 0);
                    TileBase tb = tmTuong.GetTile(c);
                    if (tb != null)
                    {
                        baseLake.tiles.Add(new LayerTile
                        {
                            layer = tmTuong,
                            offset = new Vector3Int(x - baseLake.origin.x, y - baseLake.origin.y, 0),
                            tile = tb
                        });
                    }
                }
            }
        }

        tmMatDat.CompressBounds();
        BoundsInt mapBounds = tmMatDat.cellBounds;
        int minX = mapBounds.xMin + 24;
        int maxX = mapBounds.xMax - 24 - baseLake.width;
        int minY = mapBounds.yMin + 24;
        int maxY = mapBounds.yMax - 24 - baseLake.height;

        // Vùng tránh chồng lên hồ gốc & khu vực khởi đầu
        List<RectInt> lakeZones = new List<RectInt>();
        lakeZones.Add(new RectInt(-35, -20, 80, 75));

        Tilemap[] clearableLayers = new Tilemap[] { tmCo, tmDa, tmDatCao1, tmDatCao2, tmBacThem, tmBacThemThanh, tmCayGoc, tmCay };

        System.Random rng = new System.Random(77889);
        int targetLakes = 7;
        int placedLakes = 0;
        int attempts = 0;

        while (placedLakes < targetLakes && attempts < 800)
        {
            attempts++;
            int lx = rng.Next(minX, maxX);
            int ly = rng.Next(minY, maxY);

            // Các hồ cách nhau rộng rãi (>= 55 ô) để phân bố đẹp đều khắp thế giới mở
            RectInt spacingRect = new RectInt(lx - 45, ly - 45, baseLake.width + 90, baseLake.height + 90);
            if (OverlapsAny(spacingRect, lakeZones)) continue;

            // Dọn sạch cây / đồi nằm trong lòng hồ mới trước khi đặt hồ
            for (int cy = ly - 5; cy <= ly + baseLake.height + 7; cy++)
            {
                for (int cx = lx - 6; cx <= lx + baseLake.width + 6; cx++)
                {
                    Vector3Int cell = new Vector3Int(cx, cy, 0);
                    for (int k = 0; k < clearableLayers.Length; k++)
                    {
                        if (clearableLayers[k] != null && clearableLayers[k].HasTile(cell))
                            clearableLayers[k].SetTile(cell, null);
                    }
                }
            }

            StampToTilemaps(baseLake, new Vector3Int(lx, ly, 0));
            lakeZones.Add(new RectInt(lx - 20, ly - 20, baseLake.width + 40, baseLake.height + 40));
            placedLakes++;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"<color=#38BDF8>[SURVIVAL POPULATOR]</color> Đã nhân bản thêm {placedLakes} Hồ Nước + Bờ Đá ra khắp bản đồ và lưu Scene thành công!");
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Nhân Bản Mẫu Đã Vẽ Ra Khắp Map")]
    public static void PopulateAcrossMap()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.name.Contains("Map4"))
        {
            if (File.Exists(MAP4_PATH))
                scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
            else
            {
                Debug.LogError("[SurvivalMapAutoPopulator] Không tìm thấy scene Map4_CrimsonLair.unity!");
                return;
            }
        }

        Grid grid = Object.FindAnyObjectByType<Grid>();
        if (grid == null)
        {
            Debug.LogError("[SurvivalMapAutoPopulator] Không tìm thấy Grid trong Scene!");
            return;
        }

        Tilemap tmMatDat       = FindTilemap(grid, "MatDat");
        Tilemap tmMatHo        = FindTilemap(grid, "MatHo");
        Tilemap tmCo           = FindTilemap(grid, "Co");
        Tilemap tmDa           = FindTilemap(grid, "Da");
        Tilemap tmTuong        = FindTilemap(grid, "Tuong");
        Tilemap tmDatCao1      = FindTilemap(grid, "DatCao_Tang1");
        Tilemap tmDatCao2      = FindTilemap(grid, "DatCao_Tang2");
        Tilemap tmBacThem      = FindTilemap(grid, "BacThem");
        Tilemap tmBacThemThanh = FindTilemap(grid, "BacThem_Thanh");
        Tilemap tmCayGoc       = FindTilemap(grid, "Cay_Goc");
        Tilemap tmCay          = FindTilemap(grid, "Cay");

        if (tmMatDat == null)
        {
            Debug.LogError("[SurvivalMapAutoPopulator] Thiếu lớp MatDat!");
            return;
        }

        tmMatDat.CompressBounds();
        BoundsInt mapBounds = tmMatDat.cellBounds;
        Debug.Log($"<color=#38BDF8>[SURVIVAL POPULATOR]</color> Phạm vi bản đồ MatDat: X[{mapBounds.xMin}..{mapBounds.xMax}], Y[{mapBounds.yMin}..{mapBounds.yMax}] ({mapBounds.size.x}x{mapBounds.size.y} ô)");

        // 1. Trích xuất các mẫu đã vẽ sẵn trong khu vực gốc (X: -40..40, Y: -20..45)
        BoundsInt sampleZone = new BoundsInt(-40, -20, 0, 80, 65, 1);

        // 1A. Mẫu Đồi Đất Cao + Bậc Thềm (gộp DatCao_Tang1, DatCao_Tang2, BacThem, BacThem_Thanh)
        List<Tilemap> plateauLayers = new List<Tilemap>();
        if (tmDatCao1 != null) plateauLayers.Add(tmDatCao1);
        if (tmDatCao2 != null) plateauLayers.Add(tmDatCao2);
        if (tmBacThem != null) plateauLayers.Add(tmBacThem);
        if (tmBacThemThanh != null) plateauLayers.Add(tmBacThemThanh);

        List<MultiLayerStamp> plateauStamps = ExtractConnectedStamps(plateauLayers, sampleZone, "Plateau", clusterGap: 2);
        MultiLayerStamp mainPlateau = GetLargestStamp(plateauStamps);

        // 1B. Mẫu Cây Cổ Thụ & Tháp Đá Cổ Đại (gộp Cay_Goc + Cay, tách cụm bằng BFS)
        List<Tilemap> propLayers = new List<Tilemap>();
        if (tmCayGoc != null) propLayers.Add(tmCayGoc);
        if (tmCay != null) propLayers.Add(tmCay);
        if (tmDa != null) propLayers.Add(tmDa);

        List<MultiLayerStamp> propStamps = ExtractConnectedStamps(propLayers, sampleZone, "Prop", clusterGap: 1);

        // Phân loại Tree vs Tower: trong khu vực gốc, cây nằm phía trái (origin.x < 0), tháp đá nằm bên phải (origin.x >= 0)
        MultiLayerStamp treeStamp = null;
        MultiLayerStamp towerStamp = null;
        foreach (var st in propStamps)
        {
            if (st.origin.x < 0)
            {
                if (treeStamp == null || st.tiles.Count > treeStamp.tiles.Count) treeStamp = st;
            }
            else
            {
                if (towerStamp == null || st.tiles.Count > towerStamp.tiles.Count) towerStamp = st;
            }
        }
        // Fallback nếu cả 2 nằm cùng phía
        if (treeStamp == null && propStamps.Count > 0) treeStamp = propStamps[0];
        if (towerStamp == null && propStamps.Count > 1) towerStamp = propStamps[1];

        // 1C. Mẫu bụi cỏ trên lớp Co (nếu có)
        List<TileBase> grassTiles = new List<TileBase>();
        if (tmCo != null)
        {
            tmCo.CompressBounds();
            foreach (var pos in tmCo.cellBounds.allPositionsWithin)
            {
                TileBase tb = tmCo.GetTile(pos);
                if (tb != null && !grassTiles.Contains(tb)) grassTiles.Add(tb);
            }
        }

        Debug.Log($"<color=#38BDF8>[SURVIVAL POPULATOR]</color> Mẫu tìm thấy: " +
                  $"ĐồiBậcThềm={(mainPlateau != null ? $"{mainPlateau.width}x{mainPlateau.height} ({mainPlateau.tiles.Count} tiles)" : "Không")}, " +
                  $"Cây={(treeStamp != null ? $"{treeStamp.width}x{treeStamp.height} ({treeStamp.tiles.Count} tiles)" : "Không")}, " +
                  $"ThápĐá={(towerStamp != null ? $"{towerStamp.width}x{towerStamp.height} ({towerStamp.tiles.Count} tiles)" : "Không")}, " +
                  $"Cỏ={grassTiles.Count} loại.");

        // 2. Tạo vùng cấm đặt (bảo toàn 100% khu vực gốc của người chơi, mặt hồ MatHo và tường ngoài)
        List<RectInt> reservedRects = new List<RectInt>();
        // Vùng khởi đầu gốc của người chơi
        reservedRects.Add(new RectInt(-30, -15, 65, 60));

        // Vùng hồ nước MatHo + đệm 8 ô
        if (tmMatHo != null)
        {
            tmMatHo.CompressBounds();
            if (tmMatHo.GetUsedTilesCount() > 0)
            {
                BoundsInt hb = tmMatHo.cellBounds;
                reservedRects.Add(new RectInt(hb.xMin - 8, hb.yMin - 8, hb.size.x + 16, hb.size.y + 16));
            }
        }

        // Biên chơi an toàn bên trong tường bao ngoài (chừa lề 16 ô từ mép MatDat)
        int minX = mapBounds.xMin + 16;
        int maxX = mapBounds.xMax - 16;
        int minY = mapBounds.yMin + 16;
        int maxY = mapBounds.yMax - 16;

        if (maxX <= minX + 20 || maxY <= minY + 20)
        {
            Debug.LogWarning("[SurvivalMapAutoPopulator] Bản đồ quá nhỏ để nhân bản!");
            return;
        }

        System.Random rng = new System.Random(42026);
        int placedPlateaus = 0;
        int placedTowers = 0;
        int placedTrees = 0;
        int placedGrass = 0;

        // 3. Nhân bản Đồi Đất Cao + Bậc Thềm (34 cụm rải đều khắp vùng đất sinh tồn)
        List<RectInt> plateauRects = new List<RectInt>();
        if (mainPlateau != null)
        {
            int targetPlateaus = 34;
            int attempts = 0;
            while (placedPlateaus < targetPlateaus && attempts < 1800)
            {
                attempts++;
                int px = rng.Next(minX, maxX - mainPlateau.width);
                int py = rng.Next(minY, maxY - mainPlateau.height);

                RectInt candidate = new RectInt(px - 6, py - 6, mainPlateau.width + 12, mainPlateau.height + 12);
                if (OverlapsAny(candidate, reservedRects)) continue;
                if (!IsOnSolidGround(tmMatDat, tmTuong, px, py, mainPlateau.width, mainPlateau.height)) continue;

                StampToTilemaps(mainPlateau, new Vector3Int(px, py, 0));
                reservedRects.Add(new RectInt(px - 8, py - 8, mainPlateau.width + 16, mainPlateau.height + 16));
                plateauRects.Add(new RectInt(px, py, mainPlateau.width, mainPlateau.height));
                placedPlateaus++;
            }
        }

        // 4. Nhân bản Tháp Đá Cổ Đại / Di Tích (24 điểm mốc khám phá khắp bản đồ)
        if (towerStamp != null)
        {
            int targetTowers = 24;
            int attempts = 0;
            while (placedTowers < targetTowers && attempts < 1400)
            {
                attempts++;
                int tx = rng.Next(minX, maxX - towerStamp.width);
                int ty = rng.Next(minY, maxY - towerStamp.height);

                RectInt candidate = new RectInt(tx - 10, ty - 10, towerStamp.width + 20, towerStamp.height + 20);
                if (OverlapsAny(candidate, reservedRects)) continue;
                if (!IsOnSolidGround(tmMatDat, tmTuong, tx, ty, towerStamp.width, towerStamp.height)) continue;

                StampToTilemaps(towerStamp, new Vector3Int(tx, ty, 0));
                reservedRects.Add(new RectInt(tx - 6, ty - 6, towerStamp.width + 12, towerStamp.height + 12));
                placedTowers++;
            }
        }

        // 5. Nhân bản Cây Cổ Thụ (420 cây phân bổ theo cụm rừng tự nhiên bằng Perlin Noise, luôn chừa lối đi)
        if (treeStamp != null)
        {
            int targetTrees = 420;
            int attempts = 0;
            List<Vector2Int> treePositions = new List<Vector2Int>(targetTrees);

            while (placedTrees < targetTrees && attempts < 12000)
            {
                attempts++;
                int cx = rng.Next(minX, maxX - treeStamp.width);
                int cy = rng.Next(minY, maxY - treeStamp.height);

                // Perlin Noise tạo các khu rừng rậm xen kẽ thảo nguyên thoáng đãng
                float forestNoise = Mathf.PerlinNoise((cx + 500f) * 0.015f, (cy + 500f) * 0.015f);
                if (forestNoise < 0.36f && rng.NextDouble() > 0.12) continue;

                RectInt candidate = new RectInt(cx - 2, cy - 2, treeStamp.width + 4, treeStamp.height + 4);
                if (OverlapsAny(candidate, reservedRects)) continue;
                if (!IsOnSolidGround(tmMatDat, tmTuong, cx, cy, treeStamp.width, treeStamp.height)) continue;

                // Giữ khoảng cách tối thiểu giữa các gốc cây để Player không bị kẹt
                bool tooClose = false;
                float minDistSq = forestNoise > 0.62f ? 52f : 90f; // Rừng rậm cách ~7.2 ô, ngoài đồng cách ~9.5 ô
                for (int i = 0; i < treePositions.Count; i++)
                {
                    float dx = treePositions[i].x - cx;
                    float dy = treePositions[i].y - cy;
                    if (dx * dx + dy * dy < minDistSq)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose) continue;

                StampToTilemaps(treeStamp, new Vector3Int(cx, cy, 0));
                treePositions.Add(new Vector2Int(cx, cy));
                placedTrees++;
            }
        }

        // 6. Nhân bản Bụi Cỏ trên lớp Co nếu có
        if (tmCo != null && grassTiles.Count > 0)
        {
            int targetGrass = 500;
            int attempts = 0;
            while (placedGrass < targetGrass && attempts < 4000)
            {
                attempts++;
                int gx = rng.Next(minX, maxX);
                int gy = rng.Next(minY, maxY);
                Vector3Int gp = new Vector3Int(gx, gy, 0);
                if (!tmMatDat.HasTile(gp)) continue;
                if (tmTuong != null && tmTuong.HasTile(gp)) continue;
                if (tmMatHo != null && tmMatHo.HasTile(gp)) continue;
                if (tmCo.HasTile(gp)) continue;

                tmCo.SetTile(gp, grassTiles[rng.Next(grassTiles.Count)]);
                placedGrass++;
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log($"<color=#22C55E>[SURVIVAL POPULATOR]</color> HOÀN TẤT NHÂN BẢN RA KHẮP MAP!\n" +
                  $"• Đồi Đất Cao + Bậc Thềm: +{placedPlateaus} cụm\n" +
                  $"• Tháp Đá Cổ Đại (Di tích): +{placedTowers} công trình\n" +
                  $"• Cây Cổ Thụ (Cay_Goc + Cay): +{placedTrees} cây\n" +
                  $"• Bụi Cỏ (Co): +{placedGrass} bụi\n" +
                  $"Đã lưu Scene Map4_CrimsonLair.unity thành công!");
    }

    private static Tilemap FindTilemap(Grid grid, string name)
    {
        Transform t = grid.transform.Find(name);
        return t != null ? t.GetComponent<Tilemap>() : null;
    }

    private static List<MultiLayerStamp> ExtractConnectedStamps(List<Tilemap> layers, BoundsInt searchBounds, string prefix, int clusterGap)
    {
        HashSet<Vector2Int> occupied = new HashSet<Vector2Int>();
        foreach (var tm in layers)
        {
            if (tm == null) continue;
            for (int y = searchBounds.yMin; y < searchBounds.yMax; y++)
            {
                for (int x = searchBounds.xMin; x < searchBounds.xMax; x++)
                {
                    if (tm.HasTile(new Vector3Int(x, y, 0)))
                        occupied.Add(new Vector2Int(x, y));
                }
            }
        }

        List<MultiLayerStamp> results = new List<MultiLayerStamp>();
        HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
        Queue<Vector2Int> q = new Queue<Vector2Int>();

        foreach (var start in occupied)
        {
            if (visited.Contains(start)) continue;

            List<Vector2Int> cluster = new List<Vector2Int>();
            visited.Add(start);
            q.Enqueue(start);

            int minX = start.x, maxX = start.x, minY = start.y, maxY = start.y;

            while (q.Count > 0)
            {
                Vector2Int cur = q.Dequeue();
                cluster.Add(cur);
                if (cur.x < minX) minX = cur.x;
                if (cur.x > maxX) maxX = cur.x;
                if (cur.y < minY) minY = cur.y;
                if (cur.y > maxY) maxY = cur.y;

                for (int dy = -clusterGap; dy <= clusterGap; dy++)
                {
                    for (int dx = -clusterGap; dx <= clusterGap; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        Vector2Int nb = new Vector2Int(cur.x + dx, cur.y + dy);
                        if (occupied.Contains(nb) && !visited.Contains(nb))
                        {
                            visited.Add(nb);
                            q.Enqueue(nb);
                        }
                    }
                }
            }

            MultiLayerStamp stamp = new MultiLayerStamp
            {
                name = $"{prefix}_{results.Count}",
                origin = new Vector3Int(minX, minY, 0),
                width = maxX - minX + 1,
                height = maxY - minY + 1
            };

            foreach (var tm in layers)
            {
                if (tm == null) continue;
                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        Vector3Int cell = new Vector3Int(x, y, 0);
                        TileBase tb = tm.GetTile(cell);
                        if (tb != null)
                        {
                            stamp.tiles.Add(new LayerTile
                            {
                                layer = tm,
                                offset = new Vector3Int(x - minX, y - minY, 0),
                                tile = tb
                            });
                        }
                    }
                }
            }

            if (stamp.tiles.Count > 0) results.Add(stamp);
        }

        return results;
    }

    private static MultiLayerStamp GetLargestStamp(List<MultiLayerStamp> list)
    {
        MultiLayerStamp best = null;
        foreach (var s in list)
        {
            if (best == null || s.tiles.Count > best.tiles.Count) best = s;
        }
        return best;
    }

    private static bool OverlapsAny(RectInt rect, List<RectInt> list)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (rect.Overlaps(list[i])) return true;
        }
        return false;
    }

    private static bool IsOnSolidGround(Tilemap matDat, Tilemap tuong, int x, int y, int w, int h)
    {
        // Kiểm tra 4 góc + tâm đều nằm trên MatDat và không đụng Tuong
        Vector3Int[] checks = new Vector3Int[]
        {
            new Vector3Int(x, y, 0),
            new Vector3Int(x + w, y, 0),
            new Vector3Int(x, y + h, 0),
            new Vector3Int(x + w, y + h, 0),
            new Vector3Int(x + w / 2, y + h / 2, 0)
        };

        for (int i = 0; i < checks.Length; i++)
        {
            if (!matDat.HasTile(checks[i])) return false;
            if (tuong != null && tuong.HasTile(checks[i])) return false;
        }
        return true;
    }

    private static void StampToTilemaps(MultiLayerStamp stamp, Vector3Int baseCell)
    {
        for (int i = 0; i < stamp.tiles.Count; i++)
        {
            var lt = stamp.tiles[i];
            lt.layer.SetTile(baseCell + lt.offset, lt.tile);
        }
    }
}
#endif
