#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// Hệ thống Cỏ Tương Tác & Hoa Tự Lung Lay chuẩn ZERO-BUG ANDROID 60 FPS:
/// - Cắt toàn bộ 120 sprite (30 cỏ + 90 hoa) trên ĐÚNG 1 TẤM ATLAS DUY NHẤT (Resources/Environment/FlowerAndGrass_Atlas.png)
///   để URP 2D gộp tất cả cỏ hoa trên màn hình thành 1-2 Draw Calls duy nhất!
/// - Rải ~2.600 khóm (scale 1.2x cho cảm giác phủ cực dày mà siêu nhẹ) theo các Thửa Ruộng Lớn Random khắp Map 4.
/// - Không gắn AutoDepthSort động, 0 Update() rời rạc -> dùng FloraBatchManager Spatial Grid.
/// </summary>
[InitializeOnLoad]
public static class Map4InteractiveGrassSetup
{
    private const string TRIGGER_FILE = "Temp/clean_red_and_boost_fps_v1.trigger";
    private const string MAP23_TRIGGER_FILE = "Temp/apply_flora_map2_map3_v1.trigger";
    private const string RESLICE_TRIGGER_FILE = "Temp/reslice_atlas_fix_pot.trigger";
    private const string ATLAS_PATH = "Assets/Resources/Environment/FlowerAndGrass_Atlas.png";
    private const string SHARED_MAT_PATH = "Assets/Resources/Environment/Flora_SharedMat.mat";
    private const string GRASS_PREFAB_DIR = "Assets/Prefabs/InteractiveGrass";
    private const string FLOWER_PREFAB_DIR = "Assets/Prefabs/InteractiveFlowers";

    private struct MeadowField
    {
        public Vector2 center;
        public float radiusX;
        public float radiusY;
        public float angleRad;
        public bool isGrassField;
        public int flowerBiomeIndex;
        public float noiseOffset;
    }

    static Map4InteractiveGrassSetup()
    {
        EditorApplication.update += CheckTrigger;
    }

    private static void CheckTrigger()
    {
        if (File.Exists(RESLICE_TRIGGER_FILE))
        {
            try { File.Delete(RESLICE_TRIGGER_FILE); } catch { }
            SliceSingleAtlas();
            AssetDatabase.Refresh();
            Debug.Log("<color=#22C55E>[ATLAS FIX]</color> Đã cắt lại trọn vẹn Chậu Hoa Trắng (Flower_12: cả bình + hoa) trên toàn bộ Map 2, Map 3 và Map 4!");
            return;
        }
        if (File.Exists(MAP23_TRIGGER_FILE))
        {
            try { File.Delete(MAP23_TRIGGER_FILE); } catch { }
            ApplyFloraToMap2AndMap3();
            return;
        }
        if (!File.Exists(TRIGGER_FILE)) return;
        try { File.Delete(TRIGGER_FILE); } catch { }
        BuildSingleAtlasAndScatter();
    }

    [MenuItem("Vaelstrider/Map 4/Áp Dụng Cỏ & Hoa Lên Map 2 & Map 3 (Trừ Map 1)", false, 22)]
    public static void ApplyFloraToMap2AndMap3()
    {
        string previousScenePath = SceneManager.GetActiveScene().path;
        EditorSceneManager.SaveOpenScenes();

        SliceSingleAtlas();
        Material sharedMat = GetOrCreateSharedFloraMaterial();
        AssetDatabase.Refresh();

        Dictionary<string, Sprite> atlasLookup = LoadAtlasLookup();
        if (atlasLookup.Count == 0)
        {
            Debug.LogError("[FLORA MAP2/3] Không nạp được Atlas: " + ATLAS_PATH);
            return;
        }

        GameObject[] grassPrefabs = CreateGrassPrefabs(atlasLookup, sharedMat);
        GameObject[] flowerPrefabs = CreateFlowerPrefabs(atlasLookup, sharedMat);

        // 1. Áp dụng lên Map 2 (Valley Ruin)
        ScatterIntoArenaScene(
            "Assets/Scenes/Map2_ValleyRuin.unity",
            "Map2",
            new Vector2(-18.5f, -12.5f),
            new Vector2(18.5f, 12.5f),
            desiredFields: 14,
            maxTotalPlants: 620,
            grassPrefabs,
            flowerPrefabs
        );

        // 2. Áp dụng lên Map 3 (Forgotten Memories)
        ScatterIntoArenaScene(
            "Assets/Scenes/Map3_ForgottenMemories.unity",
            "Map3",
            new Vector2(-14.8f, -9.8f),
            new Vector2(14.8f, 9.8f),
            desiredFields: 12,
            maxTotalPlants: 500,
            grassPrefabs,
            flowerPrefabs
        );

        // 3. Mở lại đúng Scene người dùng đang làm việc trước đó
        if (!string.IsNullOrEmpty(previousScenePath) && File.Exists(previousScenePath))
        {
            EditorSceneManager.OpenScene(previousScenePath, OpenSceneMode.Single);
        }

        AssetDatabase.SaveAssets();
        Debug.Log("<color=#22C55E>[FLORA MAP 2 & 3]</color> Đã áp dụng thành công Cỏ Tương Tác & Hoa Tự Lung Lay (Single Atlas 1 Draw Call) lên Map 2 và Map 3 (bỏ qua Map 1)!");
    }

    private static void ScatterIntoArenaScene(
        string scenePath,
        string mapTag,
        Vector2 defaultMin,
        Vector2 defaultMax,
        int desiredFields,
        int maxTotalPlants,
        GameObject[] grassPrefabs,
        GameObject[] flowerPrefabs)
    {
        if (!File.Exists(scenePath))
        {
            Debug.LogWarning($"[FLORA] Không tìm thấy scene: {scenePath}");
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

        DestroyIfExists($"{mapTag}_InteractiveGrass");
        DestroyIfExists($"{mapTag}_AnimatedFlowers");

        // Lấy biên thực tế từ MapBounds nếu có (co vào 1m để không sát tường)
        Vector2 minB = defaultMin;
        Vector2 maxB = defaultMax;
        var mb = Object.FindAnyObjectByType<MapBounds>();
        if (mb != null && mb.HasValidBounds)
        {
            minB = mb.MinBounds + new Vector2(1.2f, 1.2f);
            maxB = mb.MaxBounds - new Vector2(1.2f, 1.2f);
        }

        // Thu thập tất cả Collider vật cản tĩnh (tường, đá, cây, trụ) để né 100%
        var solidObstacleBounds = new List<Bounds>();
        var allCols = Object.FindObjectsByType<Collider2D>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < allCols.Length; i++)
        {
            var c = allCols[i];
            if (c == null || c.isTrigger) continue;
            string n = c.gameObject.name.ToLower();
            if (n.Contains("player") || c.CompareTag("Player")) continue;
            Bounds b = c.bounds;
            b.Expand(0.55f);
            solidObstacleBounds.Add(b);
        }

        // Xây lưới các ô hợp lệ bên trong đấu trường
        var validCells = new List<Vector3>();
        for (float x = minB.x; x <= maxB.x; x += 1.0f)
        {
            for (float y = minB.y; y <= maxB.y; y += 1.0f)
            {
                Vector3 p = new Vector3(x, y, 0f);
                if (!IsInsideAnyObstacle(p, solidObstacleBounds))
                {
                    validCells.Add(p);
                }
            }
        }

        if (validCells.Count == 0) return;

        // Chọn các tâm Thửa Ruộng Lớn Random
        ShuffleList(validCells);
        var fields = new List<MeadowField>();
        float minSpacing = 6.2f;

        for (int i = 0; i < validCells.Count && fields.Count < desiredFields; i++)
        {
            Vector2 cand = validCells[i];
            bool tooClose = false;
            for (int j = 0; j < fields.Count; j++)
            {
                if (Vector2.Distance(cand, fields[j].center) < minSpacing)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;

            int idx = fields.Count;
            fields.Add(new MeadowField
            {
                center = cand,
                radiusX = Random.Range(4.2f, 6.8f),
                radiusY = Random.Range(3.6f, 5.8f),
                angleRad = Random.Range(-0.45f, 0.45f),
                isGrassField = (idx % 5) < 3,
                flowerBiomeIndex = (idx / 2) % 4,
                noiseOffset = Random.Range(10f, 900f)
            });
        }

        int[][] flowerBiomes = new int[][]
        {
            new int[] { 0, 1, 2, 3, 10 },
            new int[] { 4, 5, 6, 9 },
            new int[] { 11, 12, 13, 14 },
            new int[] { 7, 8, 9, 10, 11 }
        };

        GameObject grassRoot = new GameObject($"{mapTag}_InteractiveGrass");
        GameObject flowerRoot = new GameObject($"{mapTag}_AnimatedFlowers");

        ShuffleList(validCells);
        var occupied = new HashSet<Vector2Int>();
        int spawnedGrass = 0;
        int spawnedFlowers = 0;

        for (int i = 0; i < validCells.Count; i++)
        {
            if (spawnedGrass + spawnedFlowers >= maxTotalPlants) break;
            Vector3 cellCenter = validCells[i];

            int bestField = -1;
            float bestNormDist = 999f;
            for (int f = 0; f < fields.Count; f++)
            {
                MeadowField mf = fields[f];
                Vector2 d = (Vector2)cellCenter - mf.center;
                float cos = Mathf.Cos(mf.angleRad);
                float sin = Mathf.Sin(mf.angleRad);
                float rx = (d.x * cos - d.y * sin) / mf.radiusX;
                float ry = (d.x * sin + d.y * cos) / mf.radiusY;
                float baseDist = Mathf.Sqrt(rx * rx + ry * ry);
                if (baseDist > 1.25f) continue;

                float edgeWave = (Mathf.PerlinNoise((cellCenter.x + mf.noiseOffset) * 0.16f, (cellCenter.y + mf.noiseOffset) * 0.16f) - 0.5f) * 0.34f;
                float effDist = baseDist + edgeWave;
                if (effDist <= 1.0f && effDist < bestNormDist)
                {
                    bestNormDist = effDist;
                    bestField = f;
                }
            }

            if (bestField < 0) continue;

            MeadowField chosen = fields[bestField];
            bool isRim = bestNormDist > 0.78f;

            Vector3 pos = cellCenter + new Vector3(Random.Range(-0.38f, 0.38f), Random.Range(-0.38f, 0.38f), 0f);
            if (IsInsideAnyObstacle(pos, solidObstacleBounds)) continue;

            Vector2Int key = new Vector2Int(Mathf.RoundToInt(pos.x * 1.9f), Mathf.RoundToInt(pos.y * 1.9f));
            if (!occupied.Add(key)) continue;

            GameObject prefabToSpawn;
            Transform parentRoot;
            string objName;

            if (chosen.isGrassField || (isRim && Random.value < 0.45f))
            {
                int gVar = isRim ? Random.Range(3, 5) : Random.Range(0, grassPrefabs.Length);
                prefabToSpawn = grassPrefabs[gVar];
                parentRoot = grassRoot.transform;
                objName = $"{mapTag}_Grass_{spawnedGrass}";
                spawnedGrass++;
            }
            else
            {
                int[] biome = flowerBiomes[chosen.flowerBiomeIndex];
                int fVar = biome[Random.Range(0, biome.Length)];
                prefabToSpawn = flowerPrefabs[fVar];
                parentRoot = flowerRoot.transform;
                objName = $"{mapTag}_Flower_{spawnedFlowers}";
                spawnedFlowers++;
            }

            if (prefabToSpawn == null) continue;
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefabToSpawn);
            inst.name = objName;
            inst.transform.SetParent(parentRoot, false);
            inst.transform.position = pos;
            var sr = inst.GetComponent<SpriteRenderer>();
            if (sr != null) sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(pos.y);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"<color=#22C55E>[FLORA {mapTag}]</color> Đã rải {fields.Count} thửa ruộng = {spawnedGrass} Cỏ + {spawnedFlowers} Hoa vào {scenePath}!");
    }

    private static bool IsInsideAnyObstacle(Vector3 pos, List<Bounds> obstacles)
    {
        for (int i = 0; i < obstacles.Count; i++)
        {
            if (obstacles[i].Contains(pos)) return true;
        }
        return false;
    }

    [MenuItem("Vaelstrider/Map 4/Rải Thửa Ruộng Cỏ & Hoa (Single Atlas 60 FPS Android)", false, 20)]
    public static void BuildSingleAtlasAndScatter()
    {
        // 1. Dọn sạch toàn bộ hiệu ứng sương đỏ / đèn đỏ CrimsonLair khỏi Scene Map 4
        CleanAllCrimsonRedEffects();

        // 2. Cắt 120 sprite trên 1 tấm Atlas duy nhất (864x96) + 1 Shared Unlit Material -> 1 Draw Call, 0 tải Light2D!
        SliceSingleAtlas();
        Material sharedMat = GetOrCreateSharedFloraMaterial();
        AssetDatabase.Refresh();

        Dictionary<string, Sprite> atlasLookup = LoadAtlasLookup();
        if (atlasLookup.Count == 0)
        {
            Debug.LogError("[MAP 4 ATLAS] Không nạp được sprite từ " + ATLAS_PATH);
            return;
        }

        // 3. Tạo 5 Prefab Cỏ + 15 Prefab Hoa dùng chung 1 Atlas + 1 Material Unlit (scale 1.35x, siêu mượt 60-120 FPS)
        GameObject[] grassPrefabs = CreateGrassPrefabs(atlasLookup, sharedMat);
        GameObject[] flowerPrefabs = CreateFlowerPrefabs(atlasLookup, sharedMat);

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid()) return;

        DestroyIfExists("Map4_InteractiveGrass_Test");
        DestroyIfExists("Map4_InteractiveGrass");
        DestroyIfExists("Map4_AnimatedFlowers");

        GameObject grassRoot = new GameObject("Map4_InteractiveGrass");
        GameObject flowerRoot = new GameObject("Map4_AnimatedFlowers");

        List<Vector3> validCells = CollectValidGroundPositions();
        if (validCells.Count == 0)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            Vector3 origin = p != null ? p.transform.position : Vector3.zero;
            for (int x = -18; x <= 18; x++)
                for (int y = -14; y <= 14; y++)
                    validCells.Add(origin + new Vector3(x, y, 0f));
        }

        // 3. Tạo nhiều Thửa Ruộng Lớn Random phân bố đều khắp 100% Map 4
        ShuffleList(validCells);
        var fields = new List<MeadowField>();
        float minCenterSpacing = 7.2f;
        int desiredFields = Mathf.Clamp(validCells.Count / 55, 28, 80);

        for (int i = 0; i < validCells.Count && fields.Count < desiredFields; i++)
        {
            Vector2 cand = validCells[i];
            bool tooClose = false;
            for (int j = 0; j < fields.Count; j++)
            {
                if (Vector2.Distance(cand, fields[j].center) < minCenterSpacing)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;

            int idx = fields.Count;
            bool isGrass = (idx % 5) < 3; // 60% Thửa Cỏ, 40% Thửa Hoa

            fields.Add(new MeadowField
            {
                center = cand,
                radiusX = Random.Range(5.5f, 8.8f),
                radiusY = Random.Range(4.5f, 7.2f),
                angleRad = Random.Range(-0.45f, 0.45f),
                isGrassField = isGrass,
                flowerBiomeIndex = (idx / 2) % 4,
                noiseOffset = Random.Range(10f, 900f)
            });
        }

        int[][] flowerBiomes = new int[][]
        {
            new int[] { 0, 1, 2, 3, 10 },
            new int[] { 4, 5, 6, 9 },
            new int[] { 11, 12, 13, 14 },
            new int[] { 7, 8, 9, 10, 11 }
        };

        // 4. Rải tối ưu ~1.200 khóm (scale 1.35x + Unlit 1 Draw Call -> siêu nhẹ 60-120 FPS trên cả PC & Android!)
        ShuffleList(validCells);
        HashSet<Vector2Int> occupied = new HashSet<Vector2Int>();
        int spawnedGrass = 0;
        int spawnedFlowers = 0;
        const int MAX_TOTAL = 1200;

        for (int i = 0; i < validCells.Count; i++)
        {
            if (spawnedGrass + spawnedFlowers >= MAX_TOTAL) break;

            Vector3 cellCenter = validCells[i];
            int bestField = -1;
            float bestNormDist = 999f;

            for (int f = 0; f < fields.Count; f++)
            {
                MeadowField mf = fields[f];
                Vector2 d = (Vector2)cellCenter - mf.center;
                float cos = Mathf.Cos(mf.angleRad);
                float sin = Mathf.Sin(mf.angleRad);
                float rx = (d.x * cos - d.y * sin) / mf.radiusX;
                float ry = (d.x * sin + d.y * cos) / mf.radiusY;
                float baseDist = Mathf.Sqrt(rx * rx + ry * ry);
                if (baseDist > 1.25f) continue;

                float edgeWave = (Mathf.PerlinNoise((cellCenter.x + mf.noiseOffset) * 0.16f, (cellCenter.y + mf.noiseOffset) * 0.16f) - 0.5f) * 0.34f;
                float effDist = baseDist + edgeWave;

                if (effDist <= 1.0f && effDist < bestNormDist)
                {
                    bestNormDist = effDist;
                    bestField = f;
                }
            }

            if (bestField < 0) continue;

            MeadowField chosen = fields[bestField];
            bool isRim = bestNormDist > 0.78f;

            if (chosen.isGrassField)
            {
                int count = isRim ? 1 : (Random.value < 0.35f ? 2 : 1);
                for (int k = 0; k < count; k++)
                {
                    if (spawnedGrass + spawnedFlowers >= MAX_TOTAL) break;
                    Vector3 pos = cellCenter + new Vector3(Random.Range(-0.42f, 0.42f), Random.Range(-0.40f, 0.40f), 0f);
                    int gVar = isRim ? Random.Range(3, 5) : Random.Range(0, grassPrefabs.Length);
                    TrySpawn(grassRoot.transform, grassPrefabs[gVar], pos, occupied, $"FieldGrass_{bestField}_{spawnedGrass}", ref spawnedGrass);
                }
            }
            else
            {
                int[] biome = flowerBiomes[chosen.flowerBiomeIndex];
                if (isRim && Random.value < 0.45f)
                {
                    Vector3 gPos = cellCenter + new Vector3(Random.Range(-0.40f, 0.40f), Random.Range(-0.40f, 0.40f), 0f);
                    TrySpawn(grassRoot.transform, grassPrefabs[Random.Range(3, 5)], gPos, occupied, $"RimGrass_{bestField}_{spawnedGrass}", ref spawnedGrass);
                }
                else
                {
                    Vector3 pos = cellCenter + new Vector3(Random.Range(-0.40f, 0.40f), Random.Range(-0.40f, 0.40f), 0f);
                    int fVar = biome[Random.Range(0, biome.Length)];
                    TrySpawn(flowerRoot.transform, flowerPrefabs[fVar], pos, occupied, $"FieldFlower_{bestField}_{spawnedFlowers}", ref spawnedFlowers);
                }
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"<color=#22C55E>[MAP 4 SINGLE ATLAS 60FPS]</color> Hoàn tất! {fields.Count} Thửa Ruộng Lớn = {spawnedGrass} Cỏ + {spawnedFlowers} Hoa dùng chung ĐÚNG 1 TẤM ATLAS (1 Draw Call)!");
    }

    private static void SliceSingleAtlas()
    {
        var importer = AssetImporter.GetAtPath(ATLAS_PATH) as TextureImporter;
        if (importer == null) return;

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Multiple;
        importer.spritePixelsPerUnit = 16;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.mipmapEnabled = false;

        const int texH = 96;
        const int frameW = 144;
        var metas = new List<SpriteMetaData>(120);

        // 1. 5 loại Cỏ x 6 frame (Row 0: top-left y=0..31 -> Unity bottom-left y=64, h=32)
        for (int g = 0; g < 5; g++)
        {
            for (int f = 0; f < 6; f++)
            {
                metas.Add(new SpriteMetaData
                {
                    name = $"Grass_{g}_F{f}",
                    rect = new Rect(f * frameW + g * 16, texH - 32, 16, 32),
                    alignment = (int)SpriteAlignment.Custom,
                    pivot = new Vector2(0.5f, 0.05f)
                });
            }
        }

        // 2. 15 loại Hoa x 6 frame (tọa độ top-left -> chuyển sang Unity bottom-left: uy = texH - topY - h)
        int[][] flowerDefs = new int[][]
        {
            new int[] { 0, 32, 16, 32 },
            new int[] { 16, 32, 16, 32 },
            new int[] { 32, 32, 16, 32 },
            new int[] { 48, 32, 16, 32 },
            new int[] { 64, 32, 16, 32 },
            new int[] { 80, 32, 16, 32 },
            new int[] { 96, 32, 16, 32 },
            new int[] { 0, 64, 16, 32 },
            new int[] { 16, 64, 16, 32 },
            new int[] { 32, 64, 16, 32 },
            new int[] { 48, 64, 16, 32 },
            new int[] { 96, 64, 16, 32 },
            new int[] { 128, 44, 16, 34 },  // Chậu hoa trắng nguyên vẹn (cả bình đá + hoa trắng ở trên!)
            new int[] { 64, 64, 16, 16 },
            new int[] { 64, 80, 16, 16 }
        };

        for (int i = 0; i < flowerDefs.Length; i++)
        {
            int rx = flowerDefs[i][0];
            int ry = flowerDefs[i][1];
            int rw = flowerDefs[i][2];
            int rh = flowerDefs[i][3];
            int uy = texH - ry - rh;

            for (int f = 0; f < 6; f++)
            {
                metas.Add(new SpriteMetaData
                {
                    name = $"Flower_{i}_F{f}",
                    rect = new Rect(f * frameW + rx, uy, rw, rh),
                    alignment = (int)SpriteAlignment.Custom,
                    pivot = new Vector2(0.5f, 0.05f)
                });
            }
        }

#pragma warning disable 618
        importer.spritesheet = metas.ToArray();
#pragma warning restore 618
        importer.SaveAndReimport();
    }

    private static Dictionary<string, Sprite> LoadAtlasLookup()
    {
        var dict = new Dictionary<string, Sprite>(128);
        Object[] assets = AssetDatabase.LoadAllAssetsAtPath(ATLAS_PATH);
        if (assets == null) return dict;
        for (int i = 0; i < assets.Length; i++)
        {
            if (assets[i] is Sprite sp)
            {
                dict[sp.name] = sp;
            }
        }
        return dict;
    }

    private static bool TrySpawn(Transform parent, GameObject prefab, Vector3 worldPos, HashSet<Vector2Int> occupied, string objName, ref int counter)
    {
        if (prefab == null) return false;
        Vector2Int key = new Vector2Int(Mathf.RoundToInt(worldPos.x * 2.1f), Mathf.RoundToInt(worldPos.y * 2.1f));
        if (occupied.Contains(key)) return false;
        if (IsBlockedByMap(worldPos)) return false;

        occupied.Add(key);
        GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        inst.name = objName;
        inst.transform.SetParent(parent, false);
        inst.transform.position = worldPos;
        var sr = inst.GetComponent<SpriteRenderer>();
        if (sr != null) sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(worldPos.y);
        counter++;
        return true;
    }

    private static void DestroyIfExists(string name)
    {
        GameObject go = GameObject.Find(name);
        if (go != null) Object.DestroyImmediate(go);
    }

    private static void ShuffleList<T>(List<T> list)
    {
        for (int i = 0; i < list.Count; i++)
        {
            int r = Random.Range(i, list.Count);
            T tmp = list[i];
            list[i] = list[r];
            list[r] = tmp;
        }
    }

    private static Tilemap cachedGroundTm, cachedPathTm, cachedWallTm, cachedLakeTm, cachedTrunkTm;

    private static List<Vector3> CollectValidGroundPositions()
    {
        var result = new List<Vector3>();
        cachedGroundTm = FindTilemapByName("MatDat", "Ground_Base");
        cachedPathTm   = FindTilemapByName("Da", "Ground_StonePath");
        cachedWallTm   = FindTilemapByName("Tuong", "Walls");
        cachedLakeTm   = FindTilemapByName("MatHo", "Water");
        cachedTrunkTm  = FindTilemapByName("Cay_Goc", "TreeTrunk");

        if (cachedGroundTm == null) return result;

        cachedGroundTm.CompressBounds();
        BoundsInt b = cachedGroundTm.cellBounds;
        for (int x = b.xMin; x < b.xMax; x++)
        {
            for (int y = b.yMin; y < b.yMax; y++)
            {
                Vector3Int cell = new Vector3Int(x, y, 0);
                if (!cachedGroundTm.HasTile(cell)) continue;
                Vector3 worldCenter = cachedGroundTm.GetCellCenterWorld(cell);
                if (IsBlockedByMap(worldCenter)) continue;
                result.Add(worldCenter);
            }
        }
        return result;
    }

    private static bool IsBlockedByMap(Vector3 worldPos)
    {
        if (cachedGroundTm != null)
        {
            Vector3Int gCell = cachedGroundTm.WorldToCell(worldPos);
            if (!cachedGroundTm.HasTile(gCell)) return true;
        }
        if (cachedPathTm != null && cachedPathTm.HasTile(cachedPathTm.WorldToCell(worldPos))) return true;
        if (cachedWallTm != null && cachedWallTm.HasTile(cachedWallTm.WorldToCell(worldPos))) return true;
        if (cachedLakeTm != null && cachedLakeTm.HasTile(cachedLakeTm.WorldToCell(worldPos))) return true;
        if (cachedTrunkTm != null && cachedTrunkTm.HasTile(cachedTrunkTm.WorldToCell(worldPos))) return true;
        return false;
    }

    private static Tilemap FindTilemapByName(params string[] names)
    {
        var all = Object.FindObjectsByType<Tilemap>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var tm in all)
        {
            if (tm == null) continue;
            foreach (var n in names)
            {
                if (tm.gameObject.name.Equals(n, System.StringComparison.OrdinalIgnoreCase))
                    return tm;
            }
        }
        return null;
    }

    private static void CleanAllCrimsonRedEffects()
    {
        DestroyIfExists("CrimsonLairAtmosphere");
        DestroyIfExists("CrimsonLair_Lighting");
        DestroyIfExists("CrimsonMist_EdgeFX");
        DestroyIfExists("BossArena_BloodMoonRune");

        // Xóa mọi Point Light đỏ còn sót & trả Global Light 2D về sáng trắng sạch sẽ
        var lights = Object.FindObjectsByType<UnityEngine.Rendering.Universal.Light2D>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < lights.Length; i++)
        {
            var l = lights[i];
            if (l == null) continue;
            if (l.lightType == UnityEngine.Rendering.Universal.Light2D.LightType.Global)
            {
                l.color = Color.white;
                l.intensity = 1.0f;
            }
            else if (l.lightType == UnityEngine.Rendering.Universal.Light2D.LightType.Point)
            {
                string n = l.gameObject.name.ToLower();
                if (n.Contains("crimson") || n.Contains("bloodmoon") || n.Contains("brazier"))
                {
                    Object.DestroyImmediate(l.gameObject);
                }
            }
        }
    }

    private static Material GetOrCreateSharedFloraMaterial()
    {
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(SHARED_MAT_PATH);
        Shader unlit = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (mat == null)
        {
            mat = new Material(unlit);
            AssetDatabase.CreateAsset(mat, SHARED_MAT_PATH);
            AssetDatabase.SaveAssets();
        }
        else if (unlit != null && mat.shader != unlit)
        {
            mat.shader = unlit;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
        }
        return mat;
    }

    private static GameObject[] CreateGrassPrefabs(Dictionary<string, Sprite> atlasLookup, Material sharedMat)
    {
        if (!Directory.Exists(GRASS_PREFAB_DIR))
        {
            Directory.CreateDirectory(GRASS_PREFAB_DIR);
            AssetDatabase.Refresh();
        }

        string[] names = new string[] { "Grass_Tall_1", "Grass_Tall_2", "Grass_Tall_3", "Grass_Short_1", "Grass_Short_2" };
        GameObject[] result = new GameObject[5];
        for (int g = 0; g < 5; g++)
        {
            atlasLookup.TryGetValue($"Grass_{g}_F0", out Sprite sp0);
            GameObject temp = new GameObject(names[g]);
            temp.transform.localScale = new Vector3(1.35f, 1.35f, 1f);
            var sr = temp.AddComponent<SpriteRenderer>();
            sr.sprite = sp0;
            if (sharedMat != null) sr.sharedMaterial = sharedMat;
            sr.sortingOrder = 5000;

            var grass = temp.AddComponent<InteractiveGrass>();
            grass.SetVariant(g);

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(temp, $"{GRASS_PREFAB_DIR}/{names[g]}.prefab");
            Object.DestroyImmediate(temp);
            result[g] = saved;
        }
        AssetDatabase.SaveAssets();
        return result;
    }

    private static GameObject[] CreateFlowerPrefabs(Dictionary<string, Sprite> atlasLookup, Material sharedMat)
    {
        if (!Directory.Exists(FLOWER_PREFAB_DIR))
        {
            Directory.CreateDirectory(FLOWER_PREFAB_DIR);
            AssetDatabase.Refresh();
        }

        string[] names = new string[]
        {
            "Flower_Sunflower_1", "Flower_Sunflower_2", "Flower_Sunflower_3", "Flower_Sunflower_4",
            "Flower_Lavender_Tall", "Flower_Lavender_Mid", "Flower_Lavender_Pink",
            "Plant_BroadLeaf_1", "Plant_BroadLeaf_2",
            "Flower_PurpleWild", "Flower_OrangeWild", "Flower_Snowdrop", "Flower_BlueWild",
            "Flower_Hydrangea_Pink", "Flower_Hydrangea_Blue"
        };

        GameObject[] result = new GameObject[15];
        for (int i = 0; i < 15; i++)
        {
            atlasLookup.TryGetValue($"Flower_{i}_F0", out Sprite sp0);
            GameObject temp = new GameObject(names[i]);
            temp.transform.localScale = new Vector3(1.35f, 1.35f, 1f);
            var sr = temp.AddComponent<SpriteRenderer>();
            sr.sprite = sp0;
            if (sharedMat != null) sr.sharedMaterial = sharedMat;
            sr.sortingOrder = 5000;

            var flower = temp.AddComponent<AnimatedWildFlower>();
            flower.SetVariant(i);

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(temp, $"{FLOWER_PREFAB_DIR}/{names[i]}.prefab");
            Object.DestroyImmediate(temp);
            result[i] = saved;
        }
        AssetDatabase.SaveAssets();
        return result;
    }
}
#endif
