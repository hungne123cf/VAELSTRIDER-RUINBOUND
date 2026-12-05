#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Công cụ Editor cho Hệ Thống Nhiệm Vụ Chế Độ Sinh Tồn:
/// 1. Bake sẵn SurvivalQuestManager & SurvivalQuest_Canvas vào Map4_CrimsonLair.unity (chuẩn unity-hierarchy-authoring).
/// 2. Các lệnh Debug nhanh trong Play Mode để kiểm thử Hành Trình & Reset Ngày Mới.
/// </summary>
public static class SurvivalQuestSceneBaker
{
    private const string MAP4_PATH = "Assets/Scenes/Map4_CrimsonLair.unity";

    [MenuItem("Tools/Vaelstrider/Survival/Bake Quest System Into Map4")]
    public static void BakeIntoMap4()
    {
        if (Application.isPlaying)
        {
            EditorUtility.DisplayDialog("Survival Quest Baker", "Hãy thoát Play Mode trước khi bake vào scene.", "OK");
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.path.Equals(MAP4_PATH, System.StringComparison.OrdinalIgnoreCase))
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(MAP4_PATH, OpenSceneMode.Single);
        }

        // 1. Đảm bảo có SurvivalQuestManager trong Hierarchy
        var mgr = Object.FindAnyObjectByType<SurvivalQuestManager>();
        if (mgr == null)
        {
            GameObject mgrObj = new GameObject("SurvivalQuestManager");
            mgr = mgrObj.AddComponent<SurvivalQuestManager>();
            SceneManager.MoveGameObjectToScene(mgrObj, scene);
        }
        EditorUtility.SetDirty(mgr.gameObject);

        // 2. Dựng lại SurvivalQuest_Canvas sạch sẽ với đầy đủ SerializeField đã gán sẵn
        var oldHud = Object.FindAnyObjectByType<SurvivalQuestTrackerHUD>();
        if (oldHud != null)
        {
            Object.DestroyImmediate(oldHud.gameObject);
        }

        GameObject canvasObj = SurvivalQuestTrackerHUD.BuildHierarchy(null, out var hud);
        SceneManager.MoveGameObjectToScene(canvasObj, scene);
        EditorUtility.SetDirty(canvasObj);
        EditorUtility.SetDirty(hud);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();

        Selection.activeGameObject = canvasObj;
        Debug.Log("<color=#34D399>[SURVIVAL QUEST BAKER]</color> Đã bake SurvivalQuestManager & SurvivalQuest_Canvas vào Map4_CrimsonLair.unity!");
    }

    // ─── DEBUG MENU (CHỈ HOẠT ĐỘNG TRONG PLAY MODE) ─────────────────────────

    [MenuItem("Tools/Vaelstrider/Survival/Quests Debug/Complete Current Journey Step", true)]
    [MenuItem("Tools/Vaelstrider/Survival/Quests Debug/Force New Day", true)]
    [MenuItem("Tools/Vaelstrider/Survival/Quests Debug/Reset Quest Progress", true)]
    private static bool ValidatePlayModeDebug()
    {
        return Application.isPlaying && SurvivalQuestManager.Instance != null;
    }

    [MenuItem("Tools/Vaelstrider/Survival/Quests Debug/Complete Current Journey Step")]
    private static void DebugCompleteJourneyStep()
    {
        SurvivalQuestManager.Instance.DebugCompleteCurrentJourneyStep();
        Debug.Log("[SURVIVAL QUEST DEBUG] Đã hoàn thành bước Hành Trình hiện tại (sẵn sàng bấm NHẬN).");
    }

    [MenuItem("Tools/Vaelstrider/Survival/Quests Debug/Force New Day")]
    private static void DebugForceNewDay()
    {
        SurvivalQuestManager.Instance.DebugForceNewDay();
        Debug.Log($"[SURVIVAL QUEST DEBUG] Đã chuyển sang Bình Minh Ngày {SurvivalQuestManager.Instance.DailyDay} và bốc 3 nhiệm vụ hằng ngày mới.");
    }

    [MenuItem("Tools/Vaelstrider/Survival/Quests Debug/Reset Quest Progress")]
    private static void DebugResetQuests()
    {
        SurvivalQuestManager.Instance.DebugResetAllQuests();
        Debug.Log("[SURVIVAL QUEST DEBUG] Đã đặt lại toàn bộ tiến độ Nhiệm Vụ Sinh Tồn.");
    }
}
#endif
