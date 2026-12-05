#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

/// <summary>
/// Tự động cắt & cấu hình chuẩn Pixel-Art (Point, Uncompressed) cho toàn bộ
/// 4 loài Quái Hang, Boss Mecha-Stone Golem, Đạn, Laser & VFX Dripping Runoff
/// trong Assets/Resources/Enemies/Survival/CaveDungeon/.
/// </summary>
public static class CaveDungeonAssetsSetup
{
    private const string DIR = "Assets/Resources/Enemies/Survival/CaveDungeon";

    [MenuItem("Vaelstrider/Sinh Tồn/Cắt Toàn Bộ Sprite Quái & Boss Hang Động")]
    public static void SliceAllCaveDungeonAssets()
    {
        SliceGrid($"{DIR}/eye_sheet.png",           "eye",      150, 150,  6,  1, 45f, false);
        SliceGrid($"{DIR}/eye_proj.png",            "eye_p",     48,  48,  8,  1, 36f, false);
        SliceGrid($"{DIR}/goblin_sheet.png",        "goblin",   150, 150, 12,  1, 45f, false);
        SliceGrid($"{DIR}/goblin_proj.png",         "goblin_p", 100, 100, 19,  1, 42f, false);
        SliceGrid($"{DIR}/mushroom_sheet.png",      "mush",     150, 150, 11,  1, 45f, false);
        SliceGrid($"{DIR}/mushroom_proj.png",       "mush_p",    50,  50,  8,  1, 36f, false);
        SliceGrid($"{DIR}/skeleton_sheet.png",      "skel",     150, 150,  6,  1, 45f, false);
        SliceGrid($"{DIR}/skeleton_proj.png",       "skel_p",    92, 102,  8,  1, 42f, false);

        // Boss Mecha-Stone Golem (10x10 ô 100x100, PPU=22 -> Boss cao ~4.5m uy nghi)
        SliceGrid($"{DIR}/mecha_golem_sheet.png",   "mecha",    100, 100, 10, 10, 22f, false);
        SliceGrid($"{DIR}/mecha_arm_proj.png",      "arm_p",    100, 100,  3,  3, 36f, false);
        SliceGrid($"{DIR}/mecha_laser_sheet.png",   "laser",    300, 100,  1, 15, 32f, true);
        SliceGrid($"{DIR}/vfx_dripping_runoff.png", "drip",      96,  96,  5,  4, 28f, false);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("<color=#22C55E>[CAVE DUNGEON ASSETS]</color> Đã cắt chuẩn toàn bộ 12 sprite sheet Quái + Boss Mecha-Stone Golem + VFX!");
    }

    private static void SliceGrid(string assetPath, string prefix, int cellW, int cellH, int cols, int rows, float ppu, bool leftCenterPivot)
    {
        var ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (ti == null)
        {
            Debug.LogWarning($"[CaveDungeonAssetsSetup] Không tìm thấy: {assetPath}");
            return;
        }

        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = ppu;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled = false;
        ti.alphaIsTransparency = true;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.maxTextureSize = 2048;
        ti.SaveAndReimport();

        var factory = new SpriteDataProviderFactories();
        factory.Init();
        var provider = factory.GetSpriteEditorDataProviderFromObject(ti);
        provider.InitSpriteEditorDataProvider();

        var rects = new List<SpriteRect>(cols * rows);
        int idx = 0;
        // Đọc từ hàng trên cùng (row = rows - 1) xuống hàng dưới cùng (row = 0) để index 0..N khớp thứ tự trái->phải, trên->dưới!
        for (int r = rows - 1; r >= 0; r--)
        {
            for (int c = 0; c < cols; c++)
            {
                rects.Add(new SpriteRect
                {
                    name = $"{prefix}_{idx:00}",
                    rect = new Rect(c * cellW, r * cellH, cellW, cellH),
                    alignment = leftCenterPivot ? SpriteAlignment.LeftCenter : SpriteAlignment.Center,
                    pivot = leftCenterPivot ? new Vector2(0.05f, 0.5f) : new Vector2(0.5f, 0.5f),
                    spriteID = GUID.Generate()
                });
                idx++;
            }
        }

        provider.SetSpriteRects(rects.ToArray());
        provider.Apply();
        ti.SaveAndReimport();
    }
}
#endif
