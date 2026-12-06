using System.Collections.Generic;
using UnityEngine;

public enum SurvivalBuildPieceType
{
    FloorWood = 0,
    FloorStone = 1,
    WallWood = 2,
    WallStone = 3,
    DoorWood = 4,
    RoofWood = 5,
    Bed = 6,
    Chest = 7
}

public struct BuildPieceCost
{
    public SurvivalItemType item;
    public int amount;

    public BuildPieceCost(SurvivalItemType item, int amount)
    {
        this.item = item;
        this.amount = amount;
    }
}

public struct BuildPieceDef
{
    public SurvivalBuildPieceType type;
    public BuildPieceCost[] cost;
    public int playerHitsToBreak;
    public int monsterHp;
    public bool isFloor;
    public bool isRoof;
    public bool isWall;
    public bool isDoor;
    public bool blocksMovement;
    public bool requiresEnclosedRoom;
    public string spritePath;
    public string altSpritePath;
    public string nameVi;
    public string nameEn;
    public string descVi;
    public string descEn;
}

/// <summary>
/// Bảng định nghĩa tĩnh cho toàn bộ mảnh xây dựng trong Chế Độ Sinh Tồn.
/// 100% Resources.Load (0 AssetDatabase), có cơ chế SafeLoadSprite + Procedural Fallback chuẩn Android Zero-Bug.
/// </summary>
public static class SurvivalBuildPieceDatabase
{
    public const int MAX_TOTAL_PIECES = 600;
    public const float WORKBENCH_BUILD_RADIUS = 12f;
    public const float TAP_BUILD_MAX_RANGE = 6f;

    public static readonly BuildPieceDef[] AllPieces = new BuildPieceDef[]
    {
        new BuildPieceDef
        {
            type = SurvivalBuildPieceType.FloorWood,
            cost = new[] { new BuildPieceCost(SurvivalItemType.Wood, 1) },
            playerHitsToBreak = 2,
            monsterHp = 0,
            isFloor = true,
            isRoof = false,
            isWall = false,
            isDoor = false,
            blocksMovement = false,
            requiresEnclosedRoom = false,
            spritePath = "Survival/Building/floor_wood",
            altSpritePath = "",
            nameVi = "Nền Gỗ",
            nameEn = "Wood Floor",
            descVi = "Sàn gỗ ghép chắc chắn. Cần lát kín sàn để tạo phòng trú ẩn.",
            descEn = "Sturdy wooden plank floor. Cover the room floor to form a shelter."
        },
        new BuildPieceDef
        {
            type = SurvivalBuildPieceType.FloorStone,
            cost = new[] { new BuildPieceCost(SurvivalItemType.Iron, 1) },
            playerHitsToBreak = 3,
            monsterHp = 0,
            isFloor = true,
            isRoof = false,
            isWall = false,
            isDoor = false,
            blocksMovement = false,
            requiresEnclosedRoom = false,
            spritePath = "Survival/Building/floor_stone",
            altSpritePath = "",
            nameVi = "Nền Đá",
            nameEn = "Stone Floor",
            descVi = "Sàn đá bền chắc, chịu lực tốt và sạch sẽ.",
            descEn = "Durable cobblestone floor for solid bases."
        },
        new BuildPieceDef
        {
            type = SurvivalBuildPieceType.WallWood,
            cost = new[] { new BuildPieceCost(SurvivalItemType.Wood, 2) },
            playerHitsToBreak = 3,
            monsterHp = 60,
            isFloor = false,
            isRoof = false,
            isWall = true,
            isDoor = false,
            blocksMovement = true,
            requiresEnclosedRoom = false,
            spritePath = "Survival/Building/wall_wood_front",
            altSpritePath = "Survival/Building/wall_wood_top",
            nameVi = "Tường Gỗ",
            nameEn = "Wood Wall",
            descVi = "Chặn quái vật và bao kín phòng. Độ bền 60 HP vào đêm Trăng Máu.",
            descEn = "Blocks monsters and encloses rooms. 60 HP during Blood Moon raids."
        },
        new BuildPieceDef
        {
            type = SurvivalBuildPieceType.WallStone,
            cost = new[] { new BuildPieceCost(SurvivalItemType.Iron, 3) },
            playerHitsToBreak = 5,
            monsterHp = 150,
            isFloor = false,
            isRoof = false,
            isWall = true,
            isDoor = false,
            blocksMovement = true,
            requiresEnclosedRoom = false,
            spritePath = "Survival/Building/wall_stone_front",
            altSpritePath = "Survival/Building/wall_stone_top",
            nameVi = "Tường Đá",
            nameEn = "Stone Wall",
            descVi = "Tường đá kiên cố chịu đòn tốt. Độ bền 150 HP vào đêm Trăng Máu.",
            descEn = "Fortified stone wall with 150 HP against Blood Moon raids."
        },
        new BuildPieceDef
        {
            type = SurvivalBuildPieceType.DoorWood,
            cost = new[] { new BuildPieceCost(SurvivalItemType.Wood, 3) },
            playerHitsToBreak = 3,
            monsterHp = 80,
            isFloor = false,
            isRoof = false,
            isWall = false,
            isDoor = true,
            blocksMovement = true,
            requiresEnclosedRoom = false,
            spritePath = "Survival/Building/door_wood_closed",
            altSpritePath = "Survival/Building/door_wood_open",
            nameVi = "Cửa Gỗ",
            nameEn = "Wood Door",
            descVi = "Tự mở khi bạn đến gần, chặn kín quái vật. Độ bền 80 HP.",
            descEn = "Opens automatically for you while blocking monsters. 80 HP."
        },
        new BuildPieceDef
        {
            type = SurvivalBuildPieceType.RoofWood,
            cost = new[] { new BuildPieceCost(SurvivalItemType.Wood, 1) },
            playerHitsToBreak = 2,
            monsterHp = 0,
            isFloor = false,
            isRoof = true,
            isWall = false,
            isDoor = false,
            blocksMovement = false,
            requiresEnclosedRoom = false,
            spritePath = "Survival/Building/roof_wood_tile",
            altSpritePath = "",
            nameVi = "Mái Gỗ",
            nameEn = "Wood Roof",
            descVi = "Lợp lên phòng kín (1 Gỗ/ô) để che mưa, tuyết, sét và hồi Lý Trí. Tự ẩn khi vào trong.",
            descEn = "Place over enclosed rooms (1 Wood/tile) to block rain, snow, lightning and restore Sanity. Auto-fades inside."
        },
        new BuildPieceDef
        {
            type = SurvivalBuildPieceType.Bed,
            cost = new[]
            {
                new BuildPieceCost(SurvivalItemType.Wood, 8),
                new BuildPieceCost(SurvivalItemType.Iron, 2)
            },
            playerHitsToBreak = 3,
            monsterHp = 60,
            isFloor = false,
            isRoof = false,
            isWall = false,
            isDoor = false,
            blocksMovement = true,
            requiresEnclosedRoom = true,
            spritePath = "Survival/Building/bed",
            altSpritePath = "",
            nameVi = "Giường Ngủ",
            nameEn = "Bed",
            descVi = "Đặt điểm hồi sinh trong phòng kín có mái. Ngủ Hoàng Hôn/Đêm tới Bình Minh (+40% HP, -20% No).",
            descEn = "Sets respawn point inside a roofed room. Sleep Dusk/Night to Dawn (+40% HP, -20% Hunger)."
        },
        new BuildPieceDef
        {
            type = SurvivalBuildPieceType.Chest,
            cost = new[]
            {
                new BuildPieceCost(SurvivalItemType.Wood, 6),
                new BuildPieceCost(SurvivalItemType.Iron, 1)
            },
            playerHitsToBreak = 3,
            monsterHp = 80,
            isFloor = false,
            isRoof = false,
            isWall = false,
            isDoor = false,
            blocksMovement = true,
            requiresEnclosedRoom = false,
            spritePath = "Survival/Building/chest_closed",
            altSpritePath = "Survival/Building/chest_open",
            nameVi = "Rương Đồ",
            nameEn = "Storage Chest",
            descVi = "Chứa tối đa 20 loại vật phẩm không tính cân nặng, không rơi khi chết.",
            descEn = "Stores up to 20 item types weight-free, safe on death."
        }
    };

    private static readonly Dictionary<string, Sprite> spriteCache = new Dictionary<string, Sprite>();
    private static readonly Dictionary<SurvivalBuildPieceType, Sprite> fallbackCache = new Dictionary<SurvivalBuildPieceType, Sprite>();

    public static BuildPieceDef GetDef(SurvivalBuildPieceType type)
    {
        int idx = (int)type;
        if (idx >= 0 && idx < AllPieces.Length && AllPieces[idx].type == type)
            return AllPieces[idx];
        for (int i = 0; i < AllPieces.Length; i++)
        {
            if (AllPieces[i].type == type) return AllPieces[i];
        }
        return AllPieces[0];
    }

    public static string GetName(SurvivalBuildPieceType type)
    {
        var d = GetDef(type);
        return LocalizationManager.T(d.nameVi, d.nameEn);
    }

    public static string GetDescription(SurvivalBuildPieceType type)
    {
        var d = GetDef(type);
        return LocalizationManager.T(d.descVi, d.descEn);
    }

    public static string GetCostSummary(SurvivalBuildPieceType type)
    {
        var d = GetDef(type);
        if (d.cost == null || d.cost.Length == 0) return "";
        string res = "";
        for (int i = 0; i < d.cost.Length; i++)
        {
            if (i > 0) res += " + ";
            res += $"{d.cost[i].amount} {SurvivalInventorySystem.GetItemNameVN(d.cost[i].item)}";
        }
        return res;
    }

    public static bool HasEnoughMaterials(SurvivalBuildPieceType type, int multiplier = 1)
    {
        var inv = SurvivalInventorySystem.Instance;
        if (inv == null) return false;
        var d = GetDef(type);
        if (d.cost == null) return true;
        for (int i = 0; i < d.cost.Length; i++)
        {
            if (inv.GetCount(d.cost[i].item) < d.cost[i].amount * multiplier)
                return false;
        }
        return true;
    }

    public static bool ConsumeMaterials(SurvivalBuildPieceType type, int multiplier = 1)
    {
        if (!HasEnoughMaterials(type, multiplier)) return false;
        var inv = SurvivalInventorySystem.Instance;
        var d = GetDef(type);
        if (d.cost != null)
        {
            for (int i = 0; i < d.cost.Length; i++)
            {
                inv.ConsumeItem(d.cost[i].item, d.cost[i].amount * multiplier);
            }
        }
        return true;
    }

    public static void SpawnRefundLoot(SurvivalBuildPieceType type, Vector3 worldPos)
    {
        var d = GetDef(type);
        if (d.cost == null) return;
        for (int i = 0; i < d.cost.Length; i++)
        {
            int refund = d.cost[i].amount / 2; // 50% làm tròn xuống
            if (refund > 0)
            {
                Vector3 offset = new Vector3(Random.Range(-0.28f, 0.28f), Random.Range(-0.18f, 0.24f), 0f);
                SurvivalLootDrop.Spawn(d.cost[i].item, worldPos + offset, refund, 0.55f);
            }
        }
    }

    public static Sprite GetPrimarySprite(SurvivalBuildPieceType type)
    {
        var d = GetDef(type);
        Sprite sp = SafeLoadSprite(d.spritePath, 32f);
        return sp != null ? sp : GetProceduralFallback(type);
    }

    public static Sprite GetAltSprite(SurvivalBuildPieceType type)
    {
        var d = GetDef(type);
        if (string.IsNullOrEmpty(d.altSpritePath)) return GetPrimarySprite(type);
        Sprite sp = SafeLoadSprite(d.altSpritePath, 32f);
        return sp != null ? sp : GetPrimarySprite(type);
    }

    public static Sprite GetBuildButtonIcon()
    {
        Sprite sp = SafeLoadSprite("Survival/Building/icon_build", 64f);
        return sp != null ? sp : GetPrimarySprite(SurvivalBuildPieceType.WallWood);
    }

    /// <summary>
    /// Nạp Sprite 3 lớp an toàn cho Android (Single -> Multiple Sliced -> Texture2D fallback).
    /// </summary>
    public static Sprite SafeLoadSprite(string resourcePath, float ppu = 32f)
    {
        if (string.IsNullOrEmpty(resourcePath)) return null;
        if (spriteCache.TryGetValue(resourcePath, out Sprite cached) && cached != null)
            return cached;

        Sprite sp = Resources.Load<Sprite>(resourcePath);
        if (sp == null)
        {
            Sprite[] all = Resources.LoadAll<Sprite>(resourcePath);
            if (all != null && all.Length > 0) sp = all[0];
        }
        if (sp == null)
        {
            Texture2D tex = Resources.Load<Texture2D>(resourcePath);
            if (tex != null)
            {
                tex.filterMode = FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Clamp;
                sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), ppu);
            }
        }
        else if (sp.texture != null)
        {
            sp.texture.filterMode = FilterMode.Point;
        }

        if (sp != null) spriteCache[resourcePath] = sp;
        return sp;
    }

    private static Sprite GetProceduralFallback(SurvivalBuildPieceType type)
    {
        if (fallbackCache.TryGetValue(type, out Sprite existing) && existing != null)
            return existing;

        Color fill;
        switch (type)
        {
            case SurvivalBuildPieceType.FloorWood:  fill = new Color(0.54f, 0.36f, 0.21f, 1f); break;
            case SurvivalBuildPieceType.FloorStone: fill = new Color(0.48f, 0.50f, 0.54f, 1f); break;
            case SurvivalBuildPieceType.WallWood:   fill = new Color(0.42f, 0.26f, 0.14f, 1f); break;
            case SurvivalBuildPieceType.WallStone:  fill = new Color(0.38f, 0.40f, 0.44f, 1f); break;
            case SurvivalBuildPieceType.DoorWood:   fill = new Color(0.62f, 0.40f, 0.20f, 1f); break;
            case SurvivalBuildPieceType.RoofWood:   fill = new Color(0.64f, 0.28f, 0.20f, 1f); break;
            case SurvivalBuildPieceType.Bed:        fill = new Color(0.76f, 0.24f, 0.26f, 1f); break;
            default:                                fill = new Color(0.68f, 0.50f, 0.24f, 1f); break;
        }

        Texture2D tex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        Color border = fill * 0.55f;
        border.a = 1f;
        Color[] px = new Color[32 * 32];
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                bool isEdge = x < 2 || x >= 30 || y < 2 || y >= 30;
                px[y * 32 + x] = isEdge ? border : fill;
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, false);
        Sprite sp = Sprite.Create(tex, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f), 32f);
        fallbackCache[type] = sp;
        return sp;
    }
}
