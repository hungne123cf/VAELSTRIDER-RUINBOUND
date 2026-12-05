#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tự động cấu hình chuẩn Pixel-Art (Point, Uncompressed, 9-Slice Border)
/// cho bộ UI Phiến Đá Cổ Ngữ trong Assets/Resources/Survival/RunePuzzle/.
/// </summary>
public class RunePuzzleAssetsSetup : AssetPostprocessor
{
    private void OnPreprocessTexture()
    {
        if (!assetPath.Replace('\\', '/').Contains("Resources/Survival/RunePuzzle/"))
            return;

        TextureImporter ti = assetImporter as TextureImporter;
        if (ti == null) return;

        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = 32f;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled = false;
        ti.alphaIsTransparency = true;
        ti.wrapMode = TextureWrapMode.Clamp;

        if (assetPath.EndsWith("stone_frame_9slice.png"))
            ti.spriteBorder = new Vector4(12, 12, 12, 12);
        else if (assetPath.EndsWith("parchment_card_9slice.png"))
            ti.spriteBorder = new Vector4(10, 10, 10, 10);
        else if (assetPath.EndsWith("btn_stone_9slice.png"))
            ti.spriteBorder = new Vector4(8, 8, 8, 8);
        else if (assetPath.EndsWith("rune_tile_empty.png") || assetPath.EndsWith("rune_tile_active.png"))
            ti.spriteBorder = new Vector4(6, 6, 6, 6);
    }
}
#endif
