#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Chuyển các ô thân trên & chạc cành cây (không thuộc chân rễ tiếp đất) từ Tilemap Cay_Goc (Order 1000)
/// sang Tilemap Cay (Order 16000) để khi Player vòng ra sau cây sẽ đi khuất tự nhiên sau cả thân lẫn tán lá,
/// không bị hiện tượng đứng đè lên cành cây.
/// </summary>
public static class SurvivalTreeDepthFixer
{
    private static readonly HashSet<string> UpperTrunkTileNames = new HashSet<string>
    {
        "Atlas-Props_43", "Atlas-Props_44", "Atlas-Props_45",
        "Plants_c11_r10", "Plants_c12_r10", "Plants_c13_r10",
        "Plants_c17_r10", "Plants_c18_r10", "Plants_c19_r10", "Plants_c20_r10",
        "Plants_c17_r16", "Plants_c18_r16", "Plants_c19_r16", "Plants_c20_r16",
        "Plants_c17_r22", "Plants_c18_r22", "Plants_c19_r22", "Plants_c20_r22",
        "Plants_c11_r23", "Plants_c13_r23",
        "Plants_c11_r29", "Plants_c12_r29", "Plants_c13_r29", "Plants_c14_r29"
    };

    [MenuItem("Tools/Vaelstrider/Survival/Fix Tree Trunk Depth (Cay_Goc -> Cay)")]
    public static void FixTreeTrunkDepthInActiveScene()
    {
        Tilemap tmCayGoc = null;
        Tilemap tmCay = null;

        foreach (var tm in Object.FindObjectsByType<Tilemap>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (tm.name == "Cay_Goc") tmCayGoc = tm;
            else if (tm.name == "Cay") tmCay = tm;
        }

        if (tmCayGoc == null || tmCay == null)
        {
            EditorUtility.DisplayDialog(
                "Fix Tree Trunk Depth",
                "Không tìm thấy Tilemap 'Cay_Goc' và 'Cay' trong Scene hiện tại.\nHãy mở Map4_CrimsonLair.unity rồi chạy lại!",
                "OK");
            return;
        }

        Undo.RegisterCompleteObjectUndo(new Object[] { tmCayGoc, tmCay }, "Move Upper Tree Trunks to Cay");

        BoundsInt bounds = tmCayGoc.cellBounds;
        int moved = 0;
        int skippedOverlap = 0;

        foreach (Vector3Int cell in bounds.allPositionsWithin)
        {
            TileBase tb = tmCayGoc.GetTile(cell);
            if (tb == null) continue;
            if (!UpperTrunkTileNames.Contains(tb.name)) continue;

            if (tmCay.HasTile(cell))
            {
                skippedOverlap++;
                continue;
            }

            Matrix4x4 mat = tmCayGoc.GetTransformMatrix(cell);
            Color col = tmCayGoc.GetColor(cell);
            TileFlags flags = tmCayGoc.GetTileFlags(cell);

            tmCay.SetTile(cell, tb);
            tmCay.SetTileFlags(cell, TileFlags.None);
            tmCay.SetTransformMatrix(cell, mat);
            tmCay.SetColor(cell, col);
            tmCay.SetTileFlags(cell, flags);

            tmCayGoc.SetTile(cell, null);
            moved++;
        }

        tmCayGoc.CompressBounds();
        tmCay.CompressBounds();

        var tmCol = tmCayGoc.GetComponent<TilemapCollider2D>();
        if (tmCol != null) tmCol.ProcessTilemapChanges();

        var compCol = tmCayGoc.GetComponent<CompositeCollider2D>();
        if (compCol != null) compCol.GenerateGeometry();

        EditorUtility.SetDirty(tmCayGoc);
        EditorUtility.SetDirty(tmCay);
        EditorSceneManager.MarkSceneDirty(tmCayGoc.gameObject.scene);
        EditorSceneManager.SaveOpenScenes();

        Debug.Log($"[SurvivalTreeDepthFixer] Đã chuyển {moved} ô thân trên từ Cay_Goc sang Cay (bỏ qua trùng: {skippedOverlap}) và lưu Scene!");
        EditorUtility.DisplayDialog(
            "Hoàn tất!",
            $"Đã chuyển {moved} ô thân cây phía trên từ 'Cay_Goc' sang 'Cay' và lưu Scene.\nGiờ Player đi sau cây sẽ khuất tự nhiên sau cả thân lẫn tán lá!",
            "OK");
    }
}
#endif
