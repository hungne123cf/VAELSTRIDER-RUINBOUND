#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Survival Monster Setup (Gobu & Goru)
/// - Tự động cắt sprite sheet gobu_walk (6x3), gobu_hurt (6x1), goru_walk (6x3) chuẩn Pixel-Art Point.
/// - Dựng sẵn các Vùng Quái Sống (SurvivalMonsterZone) lưu trực tiếp trong Hierarchy của Map4_CrimsonLair.unity
///   để người dùng thấy ngay vòng lãnh địa trong Scene View và tự do kéo/nhân bản thêm.
/// </summary>
[InitializeOnLoad]
public static class SurvivalMonsterSetup
{
    private const string TRIGGER_FILE = "Temp/setup_survival_gobu_goru_v1.trigger";
    private const string MAP4_PATH = "Assets/Scenes/Map4_CrimsonLair.unity";

    static SurvivalMonsterSetup()
    {
        EditorApplication.update += CheckTrigger;
    }

    private static void CheckTrigger()
    {
        if (!File.Exists(TRIGGER_FILE)) return;
        try { File.Delete(TRIGGER_FILE); } catch { }
        SetupSpritesAndZones();
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Cắt Sprite Gobu & Goru + Rải Vùng Quái Sống")]
    public static void SetupSpritesAndZones()
    {
        // 1. Cắt chuẩn 3 sprite sheet trong Assets/Resources/Enemies/Survival/
        SliceGridSheet("Assets/Resources/Enemies/Survival/gobu_walk.png", "gobu_walk", 32, 32, 6, 3, 20f);
        SliceGridSheet("Assets/Resources/Enemies/Survival/gobu_hurt.png", "gobu_hurt", 32, 32, 6, 1, 20f);
        SliceGridSheet("Assets/Resources/Enemies/Survival/goru_walk.png", "goru_walk", 64, 64, 6, 3, 28f);
        AssetDatabase.Refresh();

        // 2. Mở scene Map4_CrimsonLair nếu chưa mở
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.name.Contains("Map4"))
        {
            if (File.Exists(MAP4_PATH))
                scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
            else
            {
                Debug.LogError("[SurvivalMonsterSetup] Không tìm thấy Map4_CrimsonLair.unity!");
                return;
            }
        }

        // Xóa root cũ nếu chạy lại để tránh trùng lặp
        GameObject oldRoot = GameObject.Find("SurvivalMonsterZones");
        if (oldRoot != null) Object.DestroyImmediate(oldRoot);

        GameObject zonesRoot = new GameObject("SurvivalMonsterZones");

        Grid grid = Object.FindAnyObjectByType<Grid>();
        Tilemap tmMatDat = grid != null && grid.transform.Find("MatDat") != null ? grid.transform.Find("MatDat").GetComponent<Tilemap>() : null;
        Tilemap tmMatHo  = grid != null && grid.transform.Find("MatHo")  != null ? grid.transform.Find("MatHo").GetComponent<Tilemap>()  : null;
        Tilemap tmTuong  = grid != null && grid.transform.Find("Tuong")  != null ? grid.transform.Find("Tuong").GetComponent<Tilemap>()  : null;

        // 3. Đặt 2 vùng mẫu ngay gần khu khởi đầu để test ngay sau khi bấm Play!
        CreateZone(zonesRoot.transform, "Zone_Gobu_TestStart", new Vector3(-20f, 18f, 0f), SurvivalCreatureAI.CreatureSpecies.Gobu, 4, 7.5f, 30f);
        CreateZone(zonesRoot.transform, "Zone_Goru_TestStart", new Vector3(26f, 12f, 0f),  SurvivalCreatureAI.CreatureSpecies.Goru, 2, 7.0f, 40f);

        int gobuZones = 1;
        int goruZones = 1;

        if (tmMatDat != null)
        {
            tmMatDat.CompressBounds();
            BoundsInt b = tmMatDat.cellBounds;
            Vector3 minW = tmMatDat.CellToWorld(new Vector3Int(b.xMin + 24, b.yMin + 24, 0));
            Vector3 maxW = tmMatDat.CellToWorld(new Vector3Int(b.xMax - 24, b.yMax - 24, 0));

            List<Vector2> placedCenters = new List<Vector2>
            {
                new Vector2(0f, 0f),     // Tránh điểm spawn Player
                new Vector2(-20f, 18f),
                new Vector2(26f, 12f)
            };

            System.Random rng = new System.Random(55126);

            // Rải 26 vùng Gobu khắp rừng & thảo nguyên
            int attempts = 0;
            while (gobuZones < 27 && attempts < 1200)
            {
                attempts++;
                float wx = Mathf.Lerp(minW.x, maxW.x, (float)rng.NextDouble());
                float wy = Mathf.Lerp(minW.y, maxW.y, (float)rng.NextDouble());
                Vector2 pos = new Vector2(wx, wy);

                if (!IsValidZonePos(pos, placedCenters, 48f, tmMatDat, tmMatHo, tmTuong)) continue;

                int cnt = rng.Next(3, 6);
                CreateZone(zonesRoot.transform, $"Zone_Gobu_{gobuZones:00}", new Vector3(wx, wy, 0f), SurvivalCreatureAI.CreatureSpecies.Gobu, cnt, 8.5f, 35f);
                placedCenters.Add(pos);
                gobuZones++;
            }

            // Rải 18 vùng Goru khắp các khu đá & ven hồ
            attempts = 0;
            while (goruZones < 19 && attempts < 1200)
            {
                attempts++;
                float wx = Mathf.Lerp(minW.x, maxW.x, (float)rng.NextDouble());
                float wy = Mathf.Lerp(minW.y, maxW.y, (float)rng.NextDouble());
                Vector2 pos = new Vector2(wx, wy);

                if (!IsValidZonePos(pos, placedCenters, 48f, tmMatDat, tmMatHo, tmTuong)) continue;

                int cnt = rng.Next(2, 4);
                CreateZone(zonesRoot.transform, $"Zone_Goru_{goruZones:00}", new Vector3(wx, wy, 0f), SurvivalCreatureAI.CreatureSpecies.Goru, cnt, 8.0f, 45f);
                placedCenters.Add(pos);
                goruZones++;
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log($"<color=#22C55E>[SURVIVAL MONSTERS]</color> Đã cắt sprite Gobu & Goru và rải {gobuZones} vùng Gobu + {goruZones} vùng Goru (lưu trực tiếp trong SurvivalMonsterZones) thành công!");
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Tạo Thêm 1 Vùng Quái Sống Mới")]
    public static void CreateSingleZoneAtSceneView()
    {
        GameObject zonesRoot = GameObject.Find("SurvivalMonsterZones") ?? new GameObject("SurvivalMonsterZones");
        Vector3 pos = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        pos.z = 0f;

        GameObject go = CreateZone(zonesRoot.transform, "Zone_Custom_New", pos, SurvivalCreatureAI.CreatureSpecies.Gobu, 4, 8f, 35f);
        Selection.activeGameObject = go;
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
    }

    private static GameObject CreateZone(Transform parent, string name, Vector3 pos, SurvivalCreatureAI.CreatureSpecies species, int count, float radius, float respawn)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;

        var zone = go.AddComponent<SurvivalMonsterZone>();
        zone.species = species;
        zone.maxCount = count;
        zone.territoryRadius = radius;
        zone.respawnDelay = respawn;
        return go;
    }

    private static bool IsValidZonePos(Vector2 pos, List<Vector2> existing, float minSpacing, Tilemap matDat, Tilemap matHo, Tilemap tuong)
    {
        for (int i = 0; i < existing.Count; i++)
        {
            if ((existing[i] - pos).sqrMagnitude < minSpacing * minSpacing) return false;
        }

        Vector3Int centerCell = matDat.WorldToCell(new Vector3(pos.x, pos.y, 0f));
        if (!matDat.HasTile(centerCell)) return false;

        // Kiểm tra không nằm giữa mặt hồ hay tường cứng
        for (int dy = -3; dy <= 3; dy += 3)
        {
            for (int dx = -3; dx <= 3; dx += 3)
            {
                Vector3Int c = new Vector3Int(centerCell.x + dx, centerCell.y + dy, 0);
                if (matHo != null && matHo.HasTile(c)) return false;
                if (tuong != null && tuong.HasTile(c)) return false;
            }
        }
        return true;
    }

    private static void SliceGridSheet(string assetPath, string prefix, int cellW, int cellH, int cols, int rows, float ppu)
    {
        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null)
        {
            Debug.LogWarning($"[SurvivalMonsterSetup] Không tìm thấy TextureImporter tại: {assetPath}");
            return;
        }

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Multiple;
        importer.spritePixelsPerUnit = ppu;
        importer.filterMode = FilterMode.Point;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency = true;
        importer.SaveAndReimport();

        var factory = new SpriteDataProviderFactories();
        factory.Init();
        var dataProvider = factory.GetSpriteEditorDataProviderFromObject(importer);
        dataProvider.InitSpriteEditorDataProvider();

        var rects = new List<SpriteRect>(cols * rows);
        int idx = 0;
        // Hàng trên cùng (row = rows - 1) trước -> hàng dưới cùng (row = 0) để index 0..5 là Down, 6..11 là Side, 12..17 là Up
        for (int r = rows - 1; r >= 0; r--)
        {
            for (int c = 0; c < cols; c++)
            {
                rects.Add(new SpriteRect
                {
                    name = $"{prefix}_{idx}",
                    rect = new Rect(c * cellW, r * cellH, cellW, cellH),
                    alignment = SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f),
                    spriteID = GUID.Generate()
                });
                idx++;
            }
        }

        dataProvider.SetSpriteRects(rects.ToArray());
        dataProvider.Apply();
        importer.SaveAndReimport();
    }
}
#endif
