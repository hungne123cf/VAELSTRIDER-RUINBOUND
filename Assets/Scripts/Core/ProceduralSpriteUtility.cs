using UnityEngine;

/// <summary>
/// Tiện ích khởi tạo Sprite hình khối mềm bằng mã (Procedural Sprite) dùng chung toàn dự án
/// (đảm bảo 100% không lệ thuộc AssetDatabase khi đóng gói Android APK).
/// </summary>
public static class ProceduralSpriteUtility
{
    private static Sprite softCircleSpriteCache;

    public static Sprite GetSoftCircleSprite()
    {
        if (softCircleSpriteCache != null) return softCircleSpriteCache;

        const int res = 64;
        Texture2D tex = new Texture2D(res, res, TextureFormat.RGBA32, false);
        Vector2 center = new Vector2(res * 0.5f, res * 0.5f);
        float radius = res * 0.48f;

        for (int y = 0; y < res; y++)
        {
            for (int x = 0; x < res; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), center);
                if (dist <= radius)
                {
                    float alpha = Mathf.SmoothStep(1f, 0f, dist / radius);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
                else
                {
                    tex.SetPixel(x, y, Color.clear);
                }
            }
        }
        tex.Apply();
        softCircleSpriteCache = Sprite.Create(tex, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f));
        return softCircleSpriteCache;
    }
}
