using System.Collections.Generic;
using UnityEngine;

public enum SurvivalHouseBlueprintId
{
    WoodHut = 0,       // Chòi Gỗ Cơ Bản (5x5)
    WatchTower = 1,    // Tháp Canh Đá (4x4)
    WoodBarn = 2,      // Nhà Kho Gỗ (7x5)
    WoodCabin = 3,     // Nhà Gỗ Rộng (7x6)
    StoneKeep = 4,     // Pháo Đài Đá (6x6)
    StoneManor = 5     // Biệt Thự Đá Cổ (8x7)
}

public struct BlueprintCellEntry
{
    public Vector2Int localCell;
    public SurvivalBuildPieceType pieceType;
}

public class HouseBlueprintDef
{
    public SurvivalHouseBlueprintId id;
    public string nameVi;
    public string nameEn;
    public string descVi;
    public string descEn;
    public int width;
    public int height;
    public float buildDurationSeconds;
    public int woodCost;
    public int stoneCost;
    public bool isStone;
    public bool usesDedicatedInterior;
    public int interiorWidth;
    public int interiorHeight;
    public int interiorChestCount;
    public string exteriorSpritePath;
    public string facadeSpritePath;
    public string roofSpritePath;
    public string[] layoutRows; // Từ trên xuống dưới (row 0 = phía Bắc / đỉnh nhà)

    public List<Vector2Int> GetAllLocalCells()
    {
        var cells = new List<Vector2Int>(width * height);
        for (int r = 0; r < height; r++)
        {
            string row = layoutRows[r];
            int y = (height - 1) - r;
            for (int x = 0; x < width && x < row.Length; x++)
            {
                if (row[x] != ' ') cells.Add(new Vector2Int(x, y));
            }
        }
        return cells;
    }

    public List<BlueprintCellEntry> BuildEntries()
    {
        var list = new List<BlueprintCellEntry>(width * height * 2);
        // Pass 1: Chỉ lát Nền cho các ô BÊN TRONG & ô cửa (không lát ra 4 góc ngoài để không thò sàn sau mái dốc 3/4!)
        for (int r = 0; r < height; r++)
        {
            string row = layoutRows[r];
            int y = (height - 1) - r; // Unity Y tăng lên trên
            for (int x = 0; x < width && x < row.Length; x++)
            {
                char ch = row[x];
                if (ch == ' ' || ch == 'W' || ch == 'S') continue;
                var floorType = isStone ? SurvivalBuildPieceType.FloorStone : SurvivalBuildPieceType.FloorWood;
                list.Add(new BlueprintCellEntry { localCell = new Vector2Int(x, y), pieceType = floorType });
            }
        }
        // Pass 2: Tường, Cửa, Giường, Rương (Mái + mặt tiền 3/4 hiển thị bằng Exterior House Sprite riêng!)
        for (int r = 0; r < height; r++)
        {
            string row = layoutRows[r];
            int y = (height - 1) - r;
            for (int x = 0; x < width && x < row.Length; x++)
            {
                char ch = row[x];
                Vector2Int lc = new Vector2Int(x, y);
                switch (ch)
                {
                    case 'W':
                        list.Add(new BlueprintCellEntry { localCell = lc, pieceType = SurvivalBuildPieceType.WallWood });
                        break;
                    case 'S':
                        list.Add(new BlueprintCellEntry { localCell = lc, pieceType = SurvivalBuildPieceType.WallStone });
                        break;
                    case 'D':
                        list.Add(new BlueprintCellEntry { localCell = lc, pieceType = SurvivalBuildPieceType.DoorWood });
                        break;
                    case 'B':
                        list.Add(new BlueprintCellEntry { localCell = lc, pieceType = SurvivalBuildPieceType.Bed });
                        break;
                    case 'C':
                        list.Add(new BlueprintCellEntry { localCell = lc, pieceType = SurvivalBuildPieceType.Chest });
                        break;
                }
            }
        }
        return list;
    }
}

/// <summary>
/// 6 mẫu nhà dựng sẵn cho Chế Độ Sinh Tồn:
/// Đủ nguyên liệu -> chọn mẫu -> đặt vị trí -> tự thi công trong 3.5s - 10s thành căn nhà hoàn chỉnh có sẵn Cửa, Mái tự ẩn, Giường, Rương!
/// </summary>
public static class SurvivalHouseBlueprints
{
    public static readonly HouseBlueprintDef[] All = new HouseBlueprintDef[]
    {
        new HouseBlueprintDef
        {
            id = SurvivalHouseBlueprintId.WoodHut,
            nameVi = "Chòi Gỗ",
            nameEn = "Wood Hut",
            descVi = "Nhà gỗ ấm cúng 5x5 có sẵn Giường hồi sinh & 1 Rương. Thi công nhanh 4s.",
            descEn = "Cozy 5x5 wooden hut with Bed & 1 Chest ready inside. Builds in 4s.",
            width = 5, height = 5,
            buildDurationSeconds = 4.0f,
            woodCost = 22, stoneCost = 2,
            isStone = false,
            usesDedicatedInterior = true,
            interiorWidth = 7, interiorHeight = 6, interiorChestCount = 1,
            exteriorSpritePath = "Survival/Building/Houses/house_wood_hut",
            facadeSpritePath = "Survival/Building/Layers/facade_wood_hut",
            roofSpritePath = "Survival/Building/Layers/roof_wood_hut",
            layoutRows = new[]
            {
                "WWWWW",
                "WB.CW",
                "W...W",
                "W...W",
                "WWDWW"
            }
        },
        new HouseBlueprintDef
        {
            id = SurvivalHouseBlueprintId.WatchTower,
            nameVi = "Tháp Đá",
            nameEn = "Stone Tower",
            descVi = "Chòi đá nhỏ gọn 4x4 tường đá 150 HP, dựng cấp tốc 3.5s trú bão & Trăng Máu.",
            descEn = "Compact 4x4 stone outpost (150 HP walls), builds in 3.5s for storm/raid shelter.",
            width = 4, height = 4,
            buildDurationSeconds = 3.5f,
            woodCost = 10, stoneCost = 18,
            isStone = true,
            usesDedicatedInterior = true,
            interiorWidth = 6, interiorHeight = 6, interiorChestCount = 1,
            exteriorSpritePath = "Survival/Building/Houses/house_watch_tower",
            facadeSpritePath = "Survival/Building/Layers/facade_watch_tower",
            roofSpritePath = "Survival/Building/Layers/roof_watch_tower",
            layoutRows = new[]
            {
                "SSSS",
                "SBCS",
                "S..S",
                "SSDS"
            }
        },
        new HouseBlueprintDef
        {
            id = SurvivalHouseBlueprintId.WoodBarn,
            nameVi = "Nhà Kho",
            nameEn = "Storage Barn",
            descVi = "Kho gỗ 7x5 có sẵn 3 Rương chứa đồ khổng lồ không cân nặng. Thi công 5s.",
            descEn = "7x5 wooden barn equipped with 3 weight-free Storage Chests. Builds in 5s.",
            width = 7, height = 5,
            buildDurationSeconds = 5.0f,
            woodCost = 30, stoneCost = 4,
            isStone = false,
            usesDedicatedInterior = true,
            interiorWidth = 10, interiorHeight = 7, interiorChestCount = 3,
            exteriorSpritePath = "Survival/Building/Houses/house_wood_barn",
            facadeSpritePath = "Survival/Building/Layers/facade_wood_barn",
            roofSpritePath = "Survival/Building/Layers/roof_wood_barn",
            layoutRows = new[]
            {
                "WWWWWWW",
                "WC.C.CW",
                "W.....W",
                "W.....W",
                "WWWDWWW"
            }
        },
        new HouseBlueprintDef
        {
            id = SurvivalHouseBlueprintId.WoodCabin,
            nameVi = "Nhà Gỗ Lớn",
            nameEn = "Timber Cabin",
            descVi = "Căn nhà gỗ rộng 7x6 có Giường & 2 Rương, thoải mái đặt thêm Lửa Trại bên trong. 6s.",
            descEn = "Spacious 7x6 cabin with Bed & 2 Chests, room for indoor stations. Builds in 6s.",
            width = 7, height = 6,
            buildDurationSeconds = 6.0f,
            woodCost = 38, stoneCost = 5,
            isStone = false,
            usesDedicatedInterior = true,
            interiorWidth = 10, interiorHeight = 8, interiorChestCount = 2,
            exteriorSpritePath = "Survival/Building/Houses/house_wood_cabin",
            facadeSpritePath = "Survival/Building/Layers/facade_wood_cabin",
            roofSpritePath = "Survival/Building/Layers/roof_wood_cabin",
            layoutRows = new[]
            {
                "WWWWWWW",
                "WB...CW",
                "W....CW",
                "W.....W",
                "W.....W",
                "WWWDWWW"
            }
        },
        new HouseBlueprintDef
        {
            id = SurvivalHouseBlueprintId.StoneKeep,
            nameVi = "Pháo Đài Đá",
            nameEn = "Stone Keep",
            descVi = "Căn cứ đá kiên cố 6x6 chống chịu cực tốt đêm Trăng Máu, có Giường & 2 Rương. 8s.",
            descEn = "Fortified 6x6 stone keep built to withstand Blood Moon raids, Bed & 2 Chests. 8s.",
            width = 6, height = 6,
            buildDurationSeconds = 8.0f,
            woodCost = 18, stoneCost = 36,
            isStone = true,
            usesDedicatedInterior = true,
            interiorWidth = 11, interiorHeight = 9, interiorChestCount = 2,
            exteriorSpritePath = "Survival/Building/Houses/house_stone_keep",
            facadeSpritePath = "Survival/Building/Layers/facade_stone_keep",
            roofSpritePath = "Survival/Building/Layers/roof_stone_keep",
            layoutRows = new[]
            {
                "SSSSSS",
                "SB..CS",
                "S...CS",
                "S....S",
                "S....S",
                "SSSDSS"
            }
        },
        new HouseBlueprintDef
        {
            id = SurvivalHouseBlueprintId.StoneManor,
            nameVi = "Biệt Thự Đá",
            nameEn = "Grand Manor",
            descVi = "Đại bản doanh đá cổ 8x7 siêu rộng với 2 cửa, Giường & 3 Rương. Thi công 10s.",
            descEn = "Grand 8x7 stone manor with 2 doors, Bed & 3 Storage Chests. Builds in 10s.",
            width = 8, height = 7,
            buildDurationSeconds = 10.0f,
            woodCost = 32, stoneCost = 56,
            isStone = true,
            usesDedicatedInterior = true,
            interiorWidth = 14, interiorHeight = 10, interiorChestCount = 3,
            exteriorSpritePath = "Survival/Building/Houses/house_stone_manor",
            facadeSpritePath = "Survival/Building/Layers/facade_stone_manor",
            roofSpritePath = "Survival/Building/Layers/roof_stone_manor",
            layoutRows = new[]
            {
                "SSSSSSSS",
                "SB.C.C.S",
                "S.....CS",
                "S......S",
                "S......S",
                "S......S",
                "SSDSSDSS"
            }
        }
    };

    private static readonly Dictionary<SurvivalHouseBlueprintId, Sprite> previewCache = new Dictionary<SurvivalHouseBlueprintId, Sprite>();

    public static HouseBlueprintDef Get(SurvivalHouseBlueprintId id)
    {
        int idx = (int)id;
        if (idx >= 0 && idx < All.Length && All[idx].id == id) return All[idx];
        return All[0];
    }

    public static bool HasEnoughMaterials(HouseBlueprintDef def)
    {
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null || def == null) return false;
        return inv.GetCount(SurvivalItemType.Wood) >= def.woodCost &&
               inv.GetCount(SurvivalItemType.Iron) >= def.stoneCost;
    }

    public static bool ConsumeMaterials(HouseBlueprintDef def)
    {
        if (!HasEnoughMaterials(def)) return false;
        var inv = SurvivalInventorySystem.Instance;
        if (def.woodCost > 0) inv.ConsumeItem(SurvivalItemType.Wood, def.woodCost);
        if (def.stoneCost > 0) inv.ConsumeItem(SurvivalItemType.Iron, def.stoneCost);
        return true;
    }

    public static string GetCostText(HouseBlueprintDef def)
    {
        if (def == null) return "";
        string w = LocalizationManager.T("Gỗ", "Wood");
        string s = LocalizationManager.T("Đá", "Stone");
        if (def.woodCost > 0 && def.stoneCost > 0) return $"{def.woodCost} {w} + {def.stoneCost} {s}";
        if (def.woodCost > 0) return $"{def.woodCost} {w}";
        return $"{def.stoneCost} {s}";
    }

    /// <summary>
    /// Vẽ icon ngôi nhà mini pixel-art 48x48 rõ ràng cho từng mẫu nhà (tạo 1 lần duy nhất, cache tĩnh).
    /// </summary>
    public static Sprite GetFacadeSprite(SurvivalHouseBlueprintId id)
    {
        var def = Get(id);
        return SurvivalBuildPieceDatabase.SafeLoadSprite(def.facadeSpritePath, 32f) ?? GetExteriorSprite(id);
    }

    public static Sprite GetRoofSprite(SurvivalHouseBlueprintId id)
    {
        var def = Get(id);
        return SurvivalBuildPieceDatabase.SafeLoadSprite(def.roofSpritePath, 32f);
    }

    public static Sprite GetExteriorSprite(SurvivalHouseBlueprintId id)
    {
        var def = Get(id);
        Sprite sp = SurvivalBuildPieceDatabase.SafeLoadSprite(def.exteriorSpritePath, 32f);
        return sp != null ? sp : GetPreviewIcon(id);
    }

    public static Sprite GetPreviewIcon(SurvivalHouseBlueprintId id)
    {
        var def = Get(id);
        Sprite ext = SurvivalBuildPieceDatabase.SafeLoadSprite(def.exteriorSpritePath, 32f);
        if (ext != null) return ext;
        if (previewCache.TryGetValue(id, out Sprite cached) && cached != null)
            return cached;

        const int sz = 48;
        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color clear = new Color(0f, 0f, 0f, 0f);
        Color ink = new Color32(26, 18, 14, 255);
        Color roofMain = def.isStone ? new Color32(52, 72, 92, 255) : new Color32(28, 96, 104, 255);
        Color roofHi   = def.isStone ? new Color32(82, 106, 128, 255) : new Color32(52, 134, 142, 255);
        Color roofSh   = def.isStone ? new Color32(32, 46, 60, 255) : new Color32(16, 60, 68, 255);
        Color wallMain = def.isStone ? new Color32(110, 120, 132, 255) : new Color32(224, 208, 178, 255);
        Color wallTrim = def.isStone ? new Color32(66, 74, 86, 255) : new Color32(114, 68, 36, 255);
        Color doorCol  = new Color32(46, 130, 136, 255);
        Color goldCol  = new Color32(246, 204, 78, 255);
        Color winCol   = new Color32(248, 218, 122, 255);

        Color[] px = new Color[sz * sz];
        for (int i = 0; i < px.Length; i++) px[i] = clear;

        void Rect(int x0, int y0, int w, int h, Color c)
        {
            for (int y = y0; y < y0 + h; y++)
            {
                if (y < 0 || y >= sz) continue;
                for (int x = x0; x < x0 + w; x++)
                {
                    if (x < 0 || x >= sz) continue;
                    px[y * sz + x] = c;
                }
            }
        }

        // Tỷ lệ chiều rộng/cao theo từng kiểu nhà để nhìn icon phân biệt ngay Chòi / Tháp / Kho / Pháo Đài / Biệt Thự!
        int bodyW = Mathf.Clamp(18 + def.width * 3, 24, 42);
        int bodyH = (id == SurvivalHouseBlueprintId.WatchTower) ? 20 : Mathf.Clamp(12 + def.height, 14, 20);
        int xL = (sz - bodyW) / 2;
        int yB = 4;

        // Thân nhà
        Rect(xL - 1, yB - 1, bodyW + 2, bodyH + 2, ink);
        Rect(xL, yB, bodyW, bodyH, wallMain);
        // Cột khung gỗ / đá
        Rect(xL, yB, 2, bodyH, wallTrim);
        Rect(xL + bodyW - 2, yB, 2, bodyH, wallTrim);
        Rect(xL, yB, bodyW, 2, wallTrim);

        // Cửa ra vào (2 cửa cho Biệt Thự, 1 cửa cho nhà thường)
        if (id == SurvivalHouseBlueprintId.StoneManor)
        {
            Rect(xL + 8, yB + 1, 7, 10, ink); Rect(xL + 9, yB + 2, 5, 8, doorCol); Rect(xL + 12, yB + 5, 1, 1, goldCol);
            Rect(xL + bodyW - 15, yB + 1, 7, 10, ink); Rect(xL + bodyW - 14, yB + 2, 5, 8, doorCol); Rect(xL + bodyW - 11, yB + 5, 1, 1, goldCol);
        }
        else
        {
            int dx = sz / 2 - 4;
            Rect(dx, yB + 1, 8, 10, ink);
            Rect(dx + 1, yB + 2, 6, 8, doorCol);
            Rect(dx + 5, yB + 5, 1, 1, goldCol);
        }

        // Cửa sổ sáng ấm hai bên (nếu nhà đủ rộng)
        if (bodyW >= 30)
        {
            Rect(xL + 4, yB + 6, 5, 5, ink); Rect(xL + 5, yB + 7, 3, 3, winCol);
            Rect(xL + bodyW - 9, yB + 6, 5, 5, ink); Rect(xL + bodyW - 8, yB + 7, 3, 3, winCol);
        }

        // Mái nhà xếp ngói (Unity Y=0 là đáy nên mái nằm trên yB + bodyH)
        int roofY0 = yB + bodyH;
        int roofH = Mathf.Clamp(sz - roofY0 - 4, 10, 18);
        for (int r = 0; r < roofH; r++)
        {
            int inset = (id == SurvivalHouseBlueprintId.StoneKeep || id == SurvivalHouseBlueprintId.WatchTower)
                ? (r > roofH - 4 ? (r - (roofH - 4)) : 0) // Mái pháo đài vuông chắc
                : (r * (bodyW / 3)) / Mathf.Max(1, roofH); // Mái dốc cổ điển
            int rx = xL - 2 + inset;
            int rw = (bodyW + 4) - inset * 2;
            if (rw < 4) break;
            Color rc = (r % 3 == 0) ? roofSh : ((r == roofH - 2) ? roofHi : roofMain);
            Rect(rx - 1, roofY0 + r, rw + 2, 1, ink);
            if (r > 0 && r < roofH - 1) Rect(rx, roofY0 + r, rw, 1, rc);
        }

        // Huy hiệu nhỏ phân biệt công năng (Rương vàng cho Nhà Kho, Gờ răng cưa cho Pháo Đài/Tháp)
        if (id == SurvivalHouseBlueprintId.WoodBarn)
        {
            Rect(xL + 4, yB + 2, 5, 4, ink); Rect(xL + 5, yB + 3, 3, 2, goldCol);
        }
        else if (def.isStone)
        {
            for (int mx = xL; mx < xL + bodyW - 2; mx += 6)
                Rect(mx, roofY0 + roofH - 1, 3, 3, wallTrim);
        }

        tex.SetPixels(px);
        tex.Apply(false, false);
        Sprite sp = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), sz);
        previewCache[id] = sp;
        return sp;
    }
}
