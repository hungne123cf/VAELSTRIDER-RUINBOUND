#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// Tự động cấu hình import chuẩn Zero-Seam (FilterMode.Point, không mipmap, Clamp, Uncompressed)
/// cho mọi ảnh PNG trong Assets/Resources/Survival/Building/ ngay khi Unity import — người dùng KHÔNG cần bấm menu thủ công!
/// </summary>
public class SurvivalBuildingSpriteAutoImporter : AssetPostprocessor
{
    private const string BUILDING_FOLDER = "Assets/Resources/Survival/Building/";

    private void OnPreprocessTexture()
    {
        if (string.IsNullOrEmpty(assetPath) || !assetPath.Replace('\\', '/').StartsWith(BUILDING_FOLDER, System.StringComparison.OrdinalIgnoreCase))
            return;

        var importer = assetImporter as TextureImporter;
        if (importer == null) return;

        bool isIcon = assetPath.EndsWith("icon_build.png", System.StringComparison.OrdinalIgnoreCase);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = isIcon ? 64f : 32f;
        importer.filterMode = FilterMode.Point;
        importer.mipmapEnabled = false;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency = true;
    }
}

/// <summary>
/// Công cụ Editor cho Hệ Thống Xây Nhà Sinh Tồn (tự động hóa, người dùng không cần chạy tay).
/// </summary>
public static class SurvivalBuildingSceneBaker
{
    private const string MAP4_PATH = "Assets/Scenes/Map4_CrimsonLair.unity";
    private const string BUILDING_ART_FOLDER = "Assets/Resources/Survival/Building";

    [MenuItem("Tools/Vaelstrider/Survival/Bake Building System Into Map4")]
    public static void BakeIntoMap4()
    {
        if (Application.isPlaying)
        {
            EditorUtility.DisplayDialog("Survival Building Baker", "Hãy thoát Play Mode trước khi bake vào scene.", "OK");
            return;
        }

        ConfigureBuildingSpriteImports();

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.path.Equals(MAP4_PATH, System.StringComparison.OrdinalIgnoreCase))
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
        }

        // 1. Đảm bảo có Tilemap XayDung_Nen dưới Grid (sortingOrder = -440)
        Tilemap floorTm = null;
        Grid grid = Object.FindAnyObjectByType<Grid>();
        if (grid != null)
        {
            Transform existing = grid.transform.Find("XayDung_Nen");
            if (existing != null)
            {
                floorTm = existing.GetComponent<Tilemap>();
            }
            else
            {
                GameObject tmObj = new GameObject("XayDung_Nen");
                tmObj.transform.SetParent(grid.transform, false);
                floorTm = tmObj.AddComponent<Tilemap>();
                var rend = tmObj.AddComponent<TilemapRenderer>();
                rend.sortingOrder = -440;
                EditorUtility.SetDirty(tmObj);
            }
        }

        // 2. Đảm bảo có SurvivalBuildingGrid trong Hierarchy & gán sẵn SerializeField
        var buildGrid = Object.FindAnyObjectByType<SurvivalBuildingGrid>();
        if (buildGrid == null)
        {
            GameObject go = new GameObject("SurvivalBuildingGrid");
            buildGrid = go.AddComponent<SurvivalBuildingGrid>();
            SceneManager.MoveGameObjectToScene(go, scene);
        }
        Transform piecesChild = buildGrid.transform.Find("BuildPieces");
        if (piecesChild == null)
        {
            var pObj = new GameObject("BuildPieces");
            pObj.transform.SetParent(buildGrid.transform, false);
            piecesChild = pObj.transform;
        }
        Transform roofsChild = buildGrid.transform.Find("BuildRoofs");
        if (roofsChild == null)
        {
            var rObj = new GameObject("BuildRoofs");
            rObj.transform.SetParent(buildGrid.transform, false);
            roofsChild = rObj.transform;
        }

        var soGrid = new SerializedObject(buildGrid);
        soGrid.FindProperty("floorTilemap").objectReferenceValue = floorTm;
        soGrid.FindProperty("piecesContainer").objectReferenceValue = piecesChild;
        soGrid.FindProperty("roofsContainer").objectReferenceValue = roofsChild;
        soGrid.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(buildGrid.gameObject);

        // 3. Đảm bảo có SurvivalHouseBuilder & SurvivalBloodMoonRaid
        var houseBuilder = Object.FindAnyObjectByType<SurvivalHouseBuilder>();
        if (houseBuilder == null)
        {
            GameObject hbGo = new GameObject("SurvivalHouseBuilder");
            houseBuilder = hbGo.AddComponent<SurvivalHouseBuilder>();
            SceneManager.MoveGameObjectToScene(hbGo, scene);
        }
        EditorUtility.SetDirty(houseBuilder.gameObject);

        var raid = Object.FindAnyObjectByType<SurvivalBloodMoonRaid>();
        if (raid == null)
        {
            GameObject rGo = new GameObject("SurvivalBloodMoonRaid");
            raid = rGo.AddComponent<SurvivalBloodMoonRaid>();
            SceneManager.MoveGameObjectToScene(rGo, scene);
        }
        EditorUtility.SetDirty(raid.gameObject);

        // 4. Dựng lại SurvivalBuildMode_Canvas sạch sẽ (gắn sẵn Btn_SurvivalBuild + 8 slot)
        var oldBuildUi = Object.FindAnyObjectByType<SurvivalBuildModeUI>();
        if (oldBuildUi != null) Object.DestroyImmediate(oldBuildUi.gameObject);
        GameObject buildCanvasObj = SurvivalBuildModeUI.BuildHierarchy(null, out var buildUi);
        SceneManager.MoveGameObjectToScene(buildCanvasObj, scene);
        EditorUtility.SetDirty(buildCanvasObj);
        EditorUtility.SetDirty(buildUi);

        // 5. Dựng lại SurvivalChest_Canvas sạch sẽ (lưới 20 ô Túi Đồ + 20 ô Rương)
        var oldChestUi = Object.FindAnyObjectByType<SurvivalStorageChestUI>();
        if (oldChestUi != null) Object.DestroyImmediate(oldChestUi.gameObject);
        GameObject chestCanvasObj = SurvivalStorageChestUI.BuildHierarchy(null, out var chestUi);
        SceneManager.MoveGameObjectToScene(chestCanvasObj, scene);
        EditorUtility.SetDirty(chestCanvasObj);
        EditorUtility.SetDirty(chestUi);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();

        Selection.activeGameObject = buildGrid.gameObject;
        Debug.Log("<color=#34D399>[SURVIVAL BUILDING BAKER]</color> Đã bake toàn bộ Hệ Thống Xây Nhà vào Map4_CrimsonLair.unity!");
    }

    private static void ConfigureBuildingSpriteImports()
    {
        if (!AssetDatabase.IsValidFolder(BUILDING_ART_FOLDER)) return;
        // 1. Đảm bảo import chuẩn cho cả thư mục Building & Building/Houses
        string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { BUILDING_ART_FOLDER });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;

            bool isIcon = path.EndsWith("icon_build.png", System.StringComparison.OrdinalIgnoreCase);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = isIcon ? 64f : 32f;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();
        }
    }
}
#endif
