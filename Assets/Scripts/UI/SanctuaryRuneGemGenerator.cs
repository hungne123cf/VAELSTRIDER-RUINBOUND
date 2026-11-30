using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// SanctuaryRuneGemGenerator: Bộ tạo Sprite Ngọc & Phù Hiệu Đồ Họa Riêng Biệt 100% cho Bảng Ngọc
/// - Tuyệt đối không dùng chung với Icon Lõi Nâng Cấp (Augment Cores)
/// - Mỗi Tướng sở hữu Hình Dạng Khung Ngọc độc bản:
///   1. Vaelstrider: Bát Giác Thánh Thập Tự (Octagonal Holy Cross)
///   2. Dune Assassin: Hình Thoi Mũi Dao Nhọn (Sharp Kite Rhombus)
///   3. Gale Ronin: Cánh Cung Trảm Nguyệt (Crescent Slanted Gem)
///   4. Titan Berserker: Lục Giác Búa Chiến Nặng (Heavy Hexagonal Plate)
///   5. Azure Blade: Tinh Thể Băng Pha Lê 6 Đỉnh (Glacial Crystal Shard)
///   6. Celestial Mage: Vòng Tròn Ma Pháp Trận Tinh Tú (Mystic Astral Circle)
///   7. Abyssal Mech: Bánh Răng Mỏ Neo Thủy Triều (Heavy Riveted Gear Cog)
/// - Tự động vẽ mặt cắt đá quý (Faceted Gemstone), viền khảm kim loại (Metal Socket), và khắc Phù Ấn (Carved Sigil)
/// - Cache RAM 100%, tạo 1 lần dùng mãi mãi, không tốn tài nguyên, 100% Offline
/// </summary>
public static class SanctuaryRuneGemGenerator
{
    private static readonly Dictionary<string, Sprite> _cache = new Dictionary<string, Sprite>();

    public enum GemShape
    {
        OctagonCross,   // Vaelstrider
        SharpRhombus,   // Dune Assassin
        CrescentBlade,  // Gale Ronin
        HeavyHexagon,   // Titan Berserker
        IceCrystal,     // Azure Blade
        AstralCircle,   // Celestial Mage
        AbyssalGear     // Abyssal Mech
    }

    public static GemShape GetHeroGemShape(string rawHeroId)
    {
        string key = SanctuaryTalentManager.NormalizeHeroKey(rawHeroId);
        return key switch
        {
            CharacterManager.CHAR_VAELSTRIDER => GemShape.OctagonCross,
            CharacterManager.CHAR_DUNE_ASSASSIN => GemShape.SharpRhombus,
            CharacterManager.CHAR_GALE_RONIN => GemShape.CrescentBlade,
            CharacterManager.CHAR_TITAN_BERSERKER => GemShape.HeavyHexagon,
            CharacterManager.CHAR_AZURE_BLADE => GemShape.IceCrystal,
            CharacterManager.CHAR_CELESTIAL_MAGE => GemShape.AstralCircle,
            CharacterManager.CHAR_ABYSSAL_MECH => GemShape.AbyssalGear,
            _ => GemShape.SharpRhombus
        };
    }

    public static Sprite GetRuneSprite(string heroId, SanctuaryTalentManager.NodeTier tier, string runeCode)
    {
        string key = $"{heroId}_{tier}_{runeCode}";
        if (_cache.TryGetValue(key, out Sprite cached) && cached != null)
        {
            return cached;
        }

        GemShape shape = GetHeroGemShape(heroId);
        Color baseColor = GetHeroBaseColor(heroId, tier);
        Color accentColor = GetHeroAccentColor(heroId, tier);

        Texture2D tex = GenerateGemTexture(shape, tier, runeCode, baseColor, accentColor);
        Sprite spr = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        _cache[key] = spr;
        return spr;
    }

    private static Color GetHeroBaseColor(string heroId, SanctuaryTalentManager.NodeTier tier)
    {
        string key = SanctuaryTalentManager.NormalizeHeroKey(heroId);
        return key switch
        {
            CharacterManager.CHAR_VAELSTRIDER => new Color(0.95f, 0.78f, 0.22f),      // Vàng Kim Thánh Quang
            CharacterManager.CHAR_DUNE_ASSASSIN => new Color(0.92f, 0.45f, 0.15f),    // Hổ Phách Sa Mạc
            CharacterManager.CHAR_GALE_RONIN => new Color(0.15f, 0.78f, 0.75f),       // Lam Ngọc Tật Phong
            CharacterManager.CHAR_TITAN_BERSERKER => new Color(0.85f, 0.18f, 0.18f),  // Huyết Ngọc Hỏa Ngục
            CharacterManager.CHAR_AZURE_BLADE => new Color(0.22f, 0.65f, 0.95f),      // Lam Băng Pha Lê
            CharacterManager.CHAR_CELESTIAL_MAGE => new Color(0.65f, 0.35f, 0.95f),   // Tử Tinh Tinh Tú
            CharacterManager.CHAR_ABYSSAL_MECH => new Color(0.08f, 0.55f, 0.82f),     // Thủy Triều Thâm Hải
            _ => new Color(0.85f, 0.65f, 0.20f)
        };
    }

    private static Color GetHeroAccentColor(string heroId, SanctuaryTalentManager.NodeTier tier)
    {
        string key = SanctuaryTalentManager.NormalizeHeroKey(heroId);
        return key switch
        {
            CharacterManager.CHAR_VAELSTRIDER => new Color(1f, 1f, 0.85f),
            CharacterManager.CHAR_DUNE_ASSASSIN => new Color(0.25f, 0.92f, 0.55f),
            CharacterManager.CHAR_GALE_RONIN => new Color(0.85f, 0.98f, 1f),
            CharacterManager.CHAR_TITAN_BERSERKER => new Color(1f, 0.55f, 0.2f),
            CharacterManager.CHAR_AZURE_BLADE => new Color(0.9f, 0.98f, 1f),
            CharacterManager.CHAR_CELESTIAL_MAGE => new Color(1f, 0.75f, 0.95f),
            CharacterManager.CHAR_ABYSSAL_MECH => new Color(0.35f, 0.95f, 0.85f),
            _ => Color.white
        };
    }

    private static Texture2D GenerateGemTexture(GemShape shape, SanctuaryTalentManager.NodeTier tier, string code, Color baseCol, Color accentCol)
    {
        const int size = 128;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] pixels = new Color[size * size];
        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        float radius = (size * 0.5f) - 6f;

        // Vẽ từng pixel tạo khối Ngọc Đá Quý Đa Giác & Khảm Kim Loại
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x, y) - center;
                float dist = p.magnitude;
                float dNorm = dist / radius;

                // Kiểm tra xem pixel có nằm trong hình dạng đặc trưng của Tướng không
                float shapeFactor = EvaluateGemShape(shape, p, radius);

                if (shapeFactor > 1.0f)
                {
                    // Ngoài viền ngọc -> Trong suốt hoàn toàn
                    pixels[y * size + x] = Color.clear;
                    continue;
                }

                // 1. Viền Khảm Kim Loại (Socket Rim)
                if (shapeFactor > 0.82f)
                {
                    float rimGlint = Mathf.Clamp01(1f - (shapeFactor - 0.82f) / 0.18f);
                    Color rimCol = Color.Lerp(new Color(0.12f, 0.15f, 0.20f, 1f), accentCol, rimGlint * 0.5f);
                    pixels[y * size + x] = rimCol;
                    continue;
                }

                // 2. Viền vát cạnh lấp lánh (Facet Bevel)
                if (shapeFactor > 0.70f)
                {
                    float bevel = (shapeFactor - 0.70f) / 0.12f;
                    Color fCol = Color.Lerp(baseCol * 1.35f, baseCol * 0.65f, bevel);
                    pixels[y * size + x] = fCol;
                    continue;
                }

                // 3. Mặt Đá Quý Đa Giác Trung Tâm (Faceted Core)
                float angle = Mathf.Atan2(p.y, p.x);
                float facetShade = Mathf.Sin(angle * 4f) * 0.12f;
                float depthFactor = 1f - (shapeFactor / 0.70f) * 0.45f;
                Color gemCol = Color.Lerp(baseCol * 0.45f, baseCol * 1.25f, depthFactor + facetShade);

                // 4. Khắc Ký Hiệu Phù Chú Cổ Đại ở Trung Tâm (Engraved Rune Sigil)
                if (IsRunePixel(shape, p, radius * 0.55f, code))
                {
                    gemCol = Color.Lerp(gemCol, accentCol, 0.95f);
                }

                // Điểm sáng phản chiếu Specular Highlight góc trên bên trái
                float specDist = Vector2.Distance(p, new Vector2(-radius * 0.35f, radius * 0.35f));
                if (specDist < radius * 0.35f)
                {
                    float spec = 1f - (specDist / (radius * 0.35f));
                    gemCol = Color.Lerp(gemCol, Color.white, spec * 0.65f);
                }

                gemCol.a = 1f;
                pixels[y * size + x] = gemCol;
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private static float EvaluateGemShape(GemShape shape, Vector2 p, float radius)
    {
        float x = Mathf.Abs(p.x);
        float y = Mathf.Abs(p.y);

        switch (shape)
        {
            case GemShape.OctagonCross: // Vaelstrider: Bát Giác Thập Tự
                float oct = Mathf.Max(x, y) + Mathf.Min(x, y) * 0.42f;
                return oct / radius;

            case GemShape.SharpRhombus: // Dune Assassin: Hình Thoi Nhọn Đoản Đao
                return (x * 1.25f + y * 0.85f) / radius;

            case GemShape.CrescentBlade: // Gale Ronin: Cánh Cung Trảm Nguyệt / Vát Gió
                float slant = Mathf.Abs(p.x * 0.9f + p.y * 0.45f) + Mathf.Abs(p.y * 0.9f - p.x * 0.25f);
                return slant / radius;

            case GemShape.HeavyHexagon: // Titan Berserker: Lục Giác Nặng Búa Chiến
                float hex = Mathf.Max(y, x * 0.866f + y * 0.5f);
                return hex / radius;

            case GemShape.IceCrystal: // Azure Blade: Tinh Thể Băng Pha Lê 6 Đỉnh
                float crys = Mathf.Max(x * 0.65f + y * 1.15f, y * 0.65f + x * 1.15f);
                return crys / radius;

            case GemShape.AstralCircle: // Celestial Mage: Vòng Tròn Tinh Tú Ma Pháp
                return p.magnitude / radius;

            case GemShape.AbyssalGear: // Abyssal Mech: Bánh Răng Mỏ Neo 8 Ngạnh
                float angle = Mathf.Atan2(p.y, p.x);
                float gearTeeth = Mathf.Cos(angle * 8f) * 0.12f;
                return (p.magnitude / radius) - gearTeeth;

            default:
                return (x + y) / (radius * 1.1f);
        }
    }

    private static bool IsRunePixel(GemShape shape, Vector2 p, float runeRadius, string code)
    {
        float d = p.magnitude;
        if (d > runeRadius) return false;

        float ax = Mathf.Abs(p.x);
        float ay = Mathf.Abs(p.y);
        float t = runeRadius * 0.18f;

        // Các mẫu Rune độc bản khắc sâu vào đá quý
        string c = string.IsNullOrEmpty(code) ? "CORE" : code.ToUpper();

        if (c.Contains("CORE") || c.Contains("NEXUS"))
        {
            // Vòng tròn tâm & Thập tự cổ
            return (Mathf.Abs(d - runeRadius * 0.6f) < t * 0.6f) || (ax < t * 0.5f && ay < runeRadius * 0.7f) || (ay < t * 0.5f && ax < runeRadius * 0.7f);
        }
        else if (c.Contains("ATK") || c.Contains("BLADE") || c.Contains("SLASH"))
        {
            // Lưỡi kiếm chém chéo
            return Mathf.Abs(p.x - p.y) < t * 0.8f && (ax + ay) < runeRadius * 1.2f;
        }
        else if (c.Contains("DEF") || c.Contains("SHIELD") || c.Contains("WALL"))
        {
            // Khung khiên hộ mệnh
            return (ay < runeRadius * 0.7f && ax < runeRadius * 0.6f && (ax + ay) > runeRadius * 0.45f);
        }
        else if (c.Contains("CRIT") || c.Contains("EYE") || c.Contains("SHARP"))
        {
            // Mắt ưng / Hồng tâm chí mạng
            return (Mathf.Abs(d - runeRadius * 0.45f) < t * 0.7f) || (d < t * 0.7f);
        }
        else if (c.Contains("SPD") || c.Contains("DASH") || c.Contains("WIND"))
        {
            // Tia chớp / Cánh gió lướt
            return Mathf.Abs(p.x * 1.5f + p.y) < t * 0.8f || (Mathf.Abs(p.y) < t * 0.6f && p.x > -t && p.x < runeRadius * 0.8f);
        }
        else if (c.Contains("HP") || c.Contains("LIFE") || c.Contains("BLOOD"))
        {
            // Giọt sinh mệnh / Huyết mạch
            float heartY = p.y + runeRadius * 0.2f;
            return (ax < runeRadius * 0.5f && Mathf.Abs(heartY) < runeRadius * 0.6f && (ax + Mathf.Abs(heartY)) < runeRadius * 0.8f);
        }
        else if (c.Contains("KEY") || c.Contains("ULT") || c.Contains("TITAN") || c.Contains("NOVA"))
        {
            // Ngôi sao 4 cánh hoàng gia tối thượng
            return (ax < t * 0.8f && ay < runeRadius * 0.9f) || (ay < t * 0.8f && ax < runeRadius * 0.9f) || (Mathf.Abs(ax - ay) < t * 0.5f && (ax + ay) < runeRadius * 0.8f);
        }

        // Mặc định: Phù hiệu chữ X hoặc Kim cương khắc sâu
        return Mathf.Abs(ax + ay - runeRadius * 0.5f) < t * 0.7f;
    }
}
