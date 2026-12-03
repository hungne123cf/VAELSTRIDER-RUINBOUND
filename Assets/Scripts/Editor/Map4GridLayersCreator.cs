#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

[InitializeOnLoad]
public static class Map4GridLayersCreator
{
    private const string TRIGGER_FILE = "Temp/add_da_collider_v6.trigger";
    private const string MAP4_PATH = "Assets/Scenes/Map4_CrimsonLair.unity";

    static Map4GridLayersCreator()
    {
        EditorApplication.update += CheckOnce;
    }

    private static void CheckOnce()
    {
        if (!File.Exists(TRIGGER_FILE)) return;
        try { File.Delete(TRIGGER_FILE); } catch { }
        CreateSixGridLayers();
    }

    [MenuItem("Vaelstrider/Sinh Tồn/Đồng Bộ Các Lớp Grid (Thêm BacThem)")]
    public static void CreateSixGridLayers()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.name.Contains("Map4"))
        {
            if (File.Exists(MAP4_PATH))
            {
                scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
            }
            else
            {
                Debug.LogWarning("[Map4GridLayersCreator] Không tìm thấy Map4_CrimsonLair.unity!");
                return;
            }
        }

        Grid grid = Object.FindAnyObjectByType<Grid>();
        if (grid == null)
        {
            GameObject gridGo = new GameObject("Grid");
            grid = gridGo.AddComponent<Grid>();
        }

        EnsureLayer(grid.transform, "MatDat",        -500,  withCollider: false);
        EnsureLayer(grid.transform, "MatHo",         -480,  withCollider: true);
        EnsureLayer(grid.transform, "Co",            -450,  withCollider: false);
        EnsureLayer(grid.transform, "Tuong",           10,  withCollider: true);
        EnsureLayer(grid.transform, "DatCao_Tang1",    15,  withCollider: false);
        EnsureLayer(grid.transform, "DatCao_Tang2",    16,  withCollider: false);
        EnsureLayer(grid.transform, "BacThem",         20,  withCollider: false);
        EnsureLayer(grid.transform, "BacThem_Thanh",   25,  withCollider: true);
        EnsureLayer(grid.transform, "Da",              30,  withCollider: true);
        EnsureLayer(grid.transform, "Cay_Goc",       1000,  withCollider: true);
        GameObject cayGo = EnsureLayer(grid.transform, "Cay", 16000, withCollider: false);
        if (cayGo != null && cayGo.GetComponent<TilemapCanopyOcclusionFader>() == null)
        {
            cayGo.AddComponent<TilemapCanopyOcclusionFader>();
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("<color=#22C55E>[SURVIVAL GRID]</color> Đã bật Collider cứng (`CompositeCollider2D`) & nâng Order=30 cho lớp Da!");
    }

    private static GameObject EnsureLayer(Transform parent, string layerName, int orderInLayer, bool withCollider)
    {
        Transform existing = parent.Find(layerName);
        GameObject go = existing != null ? existing.gameObject : new GameObject(layerName);
        if (existing == null) go.transform.SetParent(parent, false);

        if (go.GetComponent<Tilemap>() == null) go.AddComponent<Tilemap>();
        var tr = go.GetComponent<TilemapRenderer>();
        if (tr == null) tr = go.AddComponent<TilemapRenderer>();
        tr.sortingOrder = orderInLayer;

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
        return go;
    }
}
#endif
