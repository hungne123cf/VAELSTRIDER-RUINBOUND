using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;
using UnityEngine;

public static class AccountDatabase
{
    private static readonly string DB_PATH = Path.Combine(Application.persistentDataPath, "vaelstrider_accounts.json");
    private const string PREF_REMEMBER_FLAG = "Save_RememberMe";
    private const string PREF_REMEMBER_USER = "Save_RememberedUser";
    private const string PREF_REMEMBER_PASS = "Save_RememberedPass";
    public const string PREF_CURRENT_USER = "Player_Active_Username";

    [Serializable]
    public class AccountData
    {
        public string username;
        public string passwordHash;
        public string displayName;
        public long aethelShards = 0;
        public int healthPotions = 0;
        public int selectedHeroIndex = 0;
        public string selectedHero = "vael";
        public List<string> unlockedHeroes = new List<string> { "vael" };
        public int equippedArmorId = 0;
        public int equippedHelmetId = 0;
        public int equippedPantsId = 0;
        public int equippedGlovesId = 0;
        public int equippedBootsId = 0;
        public int equippedCloakId = 0;
        public int equippedBagId = 0;
        public string equippedArmor = "Iron Armor";
        public string equippedWeapon = "Steel Blade";
        public int upgradeAttack = 0;
        public int upgradeHealth = 0;
        public int upgradeAgility = 0;
        public int upgradeUltimate = 0;
        public bool map1Completed = false;
        public bool map2Completed = false;
        public bool map3Completed = false;
        public bool unlockedMaid = false;
        public List<int> ownedArmorIds = new List<int>();
        public List<string> unlockedCostumes = new List<string>();
        public List<string> heroMasteryData = new List<string>(); // Danh sách cấp độ và EXP từng tướng ("heroId:level:exp")
        public List<InventoryItemEntry> inventoryItems = new List<InventoryItemEntry>();
        public int pvpRating = 1000;
        public int pvpWins = 0;
        public int pvpLosses = 0;
        public string createdDate;
        public string lastLoginDate;
    }

    [Serializable]
    public class InventoryItemEntry
    {
        public string itemId;
        public string itemType = "Material"; // "Equipment", "Material", "Consumable", "GachaArtifact"
        public int quantity = 1;
        public string acquiredFrom = "Gameplay"; // "Map1", "Map2", "Map3", "Gacha", "Shop", "Chest"
        public string acquiredDate;
    }

    [Serializable]
    private class DatabaseContainer
    {
        public List<AccountData> accounts = new List<AccountData>();
    }

    private static DatabaseContainer dbCache = null;

    public static string GetDatabaseFilePath() => DB_PATH;

    public static void ClearAllAccounts()
    {
        dbCache = new DatabaseContainer();
        SaveDatabase();
        PlayerPrefs.DeleteAll();
        PlayerPrefs.Save();
        Debug.Log("<color=red>[AccountDB]</color> Toàn bộ tài khoản và PlayerPrefs đã được xóa sạch!");
    }

    private static void EnsureDatabaseLoaded()
    {
        if (dbCache != null) return;

        try
        {
            if (File.Exists(DB_PATH))
            {
                string json = File.ReadAllText(DB_PATH);
                dbCache = JsonUtility.FromJson<DatabaseContainer>(json);
            }
        }
        catch (Exception ex)
        {
            Debug.LogError($"[AccountDB] Lỗi đọc database: {ex.Message}");
        }

        if (dbCache == null)
        {
            dbCache = new DatabaseContainer();
        }
    }

    /// <summary>
    /// Đặt lại toàn bộ tiến trình chơi (Shards, Potions, Nâng cấp, Trang bị, Map) của tài khoản hiện tại về 0 nhưng KHÔNG xóa tài khoản!
    /// </summary>
    public static void ResetActiveUserProgress()
    {
        EnsureDatabaseLoaded();
        string activeUser = PlayerPrefs.GetString(PREF_CURRENT_USER, "");
        if (string.IsNullOrEmpty(activeUser))
        {
            activeUser = PlayerPrefs.GetString("Player_Name", "");
        }

        if (!string.IsNullOrEmpty(activeUser) && dbCache != null && dbCache.accounts != null)
        {
            foreach (var acc in dbCache.accounts)
            {
                if (string.Equals(acc.username, activeUser, StringComparison.OrdinalIgnoreCase))
                {
                    acc.aethelShards = 0;
                    acc.healthPotions = 0;
                    acc.upgradeAttack = 0;
                    acc.upgradeHealth = 0;
                    acc.upgradeAgility = 0;
                    acc.upgradeUltimate = 0;
                    acc.map1Completed = false;
                    acc.map2Completed = false;
                    acc.map3Completed = false;
                    acc.equippedArmor = "Iron Armor";
                    acc.equippedWeapon = "Steel Blade";
                    acc.equippedArmorId = 0;
                    acc.equippedHelmetId = 0;
                    acc.equippedPantsId = 0;
                    acc.equippedGlovesId = 0;
                    acc.equippedBootsId = 0;
                    acc.equippedCloakId = 0;
                    acc.equippedBagId = 0;
                    acc.ownedArmorIds = new List<int>();
                    acc.unlockedCostumes = new List<string>();
                    acc.inventoryItems = new List<InventoryItemEntry>();
                    SaveDatabase();

                    ApplyAccountToGameSession(acc, false);
                    break;
                }
            }
        }

        // Luôn xóa sạch toàn bộ PlayerPrefs tiến trình gameplay & trang phục
        ClearTransientGameplayPlayerPrefs();
        HeroCostumeManager.ResetAllCostumes();
        SetAethelShards(0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_VAELSTRIDER, 1);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_GALE_RONIN, 0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_AZURE_BLADE, 0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_TITAN_BERSERKER, 0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_DUNE_ASSASSIN, 0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_CELESTIAL_MAGE, 0);
        PlayerPrefs.SetInt("Save_HealthPotions", 0);
        PlayerPrefs.SetInt("Saved_HealthPotions", 0);
        PlayerPrefs.SetInt("Player_Health_Potions", 0);

        // Xóa triệt để nâng cấp của tất cả các tướng (bao gồm Vael, Ronin, Azure, Titan, Dune, Mage và các key alias)
        string[] allHeroes = new string[]
        {
            CharacterManager.CHAR_VAELSTRIDER, CharacterManager.CHAR_GALE_RONIN,
            CharacterManager.CHAR_AZURE_BLADE, CharacterManager.CHAR_TITAN_BERSERKER,
            CharacterManager.CHAR_DUNE_ASSASSIN, CharacterManager.CHAR_CELESTIAL_MAGE,
            "vael", "ronin", "azure", "titan", "dune", "mage", "Maid",
            "Vaelstrider", "GaleRonin", "AzureBlade", "TitanBerserker", "DuneAssassin", "CelestialMage",
            "Player1", "Player2", "Player3", "Player4", "Player5", "Player6",
            "player1", "player2", "player3", "player4", "player5", "player6"
        };
        string[] upTypes = new string[] { "Attack", "Health", "Agility", "Ultimate" };
        foreach (var h in allHeroes)
        {
            foreach (var t in upTypes)
            {
                PlayerPrefs.DeleteKey($"Upgrade_{h}_{t}_Level");
            }
            for (int i = 0; i < 6; i++)
            {
                PlayerPrefs.DeleteKey($"Hero_{h}_GearSlot_{i}");
            }
            for (int k = 0; k < 3; k++)
            {
                for (int s = 0; s < 3; s++)
                {
                    PlayerPrefs.DeleteKey($"Hero_{h}_SkillSocket_Skill_{k}_Sub_{s}");
                }
            }
        }
        foreach (var t in upTypes)
        {
            PlayerPrefs.DeleteKey($"Upgrade_{t}_Level");
        }

        PlayerPrefs.Save();

        // Cập nhật lại logic bộ nhớ runtime nếu đang ở trong scene
        if (PlayerUpgradeManager.Instance != null)
        {
            PlayerUpgradeManager.Instance.ApplyAllUpgrades();
        }
        var ph = UnityEngine.Object.FindAnyObjectByType<PlayerHealth>();
        if (ph != null) ph.RefreshSocketHealthBonus();
        var pc = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
        if (pc != null) pc.RefreshEquipmentBonuses();

        PlayerLevelSystem.Instance?.ResetForNewBattle();
        AugmentManager.Instance?.ResetForNewBattle();

        Debug.Log($"<color=yellow>[AccountDB]</color> Đã đặt lại tiến trình của tài khoản '{activeUser}' về con số 0 toàn diện.");
    }

    public static void SaveDatabase()
    {
        try
        {
            if (dbCache == null) dbCache = new DatabaseContainer();
            string json = JsonUtility.ToJson(dbCache, true);
            File.WriteAllText(DB_PATH, json);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[AccountDB] Lỗi lưu database: {ex.Message}");
        }
    }

    public static string HashPassword(string password)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(password + "_vaelstrider_salt"));
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2"));
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Đăng ký tài khoản mới vào Database (Đồng bộ cả Local và Cloud)
    /// </summary>
    public static bool Register(string username, string password, out string errorMessage)
    {
        errorMessage = "";
        EnsureDatabaseLoaded();

        if (string.IsNullOrWhiteSpace(username) || username.Length < 2)
        {
            errorMessage = "Tên đăng nhập phải có ít nhất 2 ký tự!";
            return false;
        }

        if (string.IsNullOrWhiteSpace(password) || password.Length < 2)
        {
            errorMessage = "Mật khẩu phải có ít nhất 2 ký tự!";
            return false;
        }

        string cleanUser = username.Trim();

        foreach (var acc in dbCache.accounts)
        {
            if (string.Equals(acc.username, cleanUser, StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = $"Tài khoản '{cleanUser}' đã tồn tại. Vui lòng đăng nhập hoặc chọn tên khác!";
                return false;
            }
        }

        var newAcc = new AccountData
        {
            username = cleanUser,
            passwordHash = HashPassword(password),
            displayName = cleanUser,
            aethelShards = 0, // Bắt đầu từ con số 0
            healthPotions = 0, // Không có bình máu ban đầu
            selectedHeroIndex = 0,
            selectedHero = "vael",
            unlockedHeroes = new List<string> { "vael" },
            equippedArmor = "Iron Armor",
            equippedWeapon = "Steel Blade",
            equippedArmorId = 0,
            equippedHelmetId = 0,
            equippedPantsId = 0,
            equippedGlovesId = 0,
            equippedBootsId = 0,
            equippedCloakId = 0,
            equippedBagId = 0,
            upgradeAttack = 0,
            upgradeHealth = 0,
            upgradeAgility = 0,
            upgradeUltimate = 0,
            map1Completed = false,
            map2Completed = false,
            map3Completed = false,
            unlockedMaid = false,
            ownedArmorIds = new List<int>(),
            unlockedCostumes = new List<string>(),
            createdDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            lastLoginDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        };

        dbCache.accounts.Add(newAcc);
        SaveDatabase();

        // Đồng bộ lên Cloud Server
        if (CloudAccountService.Instance != null)
        {
            CloudAccountService.Instance.RegisterAccountCloud(newAcc, (success, msg) => { });
        }

        Debug.Log($"<color=green>[AccountDB]</color> Đã tạo mới tài khoản '{newAcc.username}' (Đồng bộ Local & Cloud)");
        return true;
    }

    /// <summary>
    /// Đảm bảo dữ liệu của session offline hiện tại được nạp đầy đủ từ Database khi chuyển scene
    /// </summary>
    public static void EnsureActiveSessionLoaded()
    {
        EnsureOfflineSession();
    }

    /// <summary>
    /// Đảm bảo luôn có một session lưu trữ offline hợp lệ để người chơi vào thẳng game không cần đăng nhập/đăng ký.
    /// Tuyệt đối bảo toàn tên người chơi và dữ liệu tài khoản hiện có, không can thiệp hay xóa bỏ dữ liệu của người dùng.
    /// </summary>
    public static void EnsureOfflineSession()
    {
        EnsureDatabaseLoaded();
        string activeUser = PlayerPrefs.GetString(PREF_CURRENT_USER, "");

        if (string.IsNullOrEmpty(activeUser))
        {
            if (dbCache != null && dbCache.accounts != null && dbCache.accounts.Count > 0)
            {
                activeUser = dbCache.accounts[0].username;
            }
            else
            {
                activeUser = "Player";
            }
            PlayerPrefs.SetString(PREF_CURRENT_USER, activeUser);
            PlayerPrefs.Save();
        }

        if (!string.IsNullOrEmpty(activeUser) && dbCache != null && dbCache.accounts != null)
        {
            foreach (var acc in dbCache.accounts)
            {
                if (string.Equals(acc.username, activeUser, StringComparison.OrdinalIgnoreCase))
                {
                    // Bảo toàn số shards và potions lớn nhất giữa PlayerPrefs và Database
                    long prefsShards = GetAethelShards();
                    if (prefsShards > acc.aethelShards)
                    {
                        acc.aethelShards = prefsShards;
                        SaveDatabase();
                    }
                    int prefsPotions = PlayerPrefs.GetInt("Save_HealthPotions", PlayerPrefs.GetInt("Saved_HealthPotions", 0));
                    if (prefsPotions > acc.healthPotions)
                    {
                        acc.healthPotions = prefsPotions;
                        SaveDatabase();
                    }

                    ApplyAccountToGameSession(acc, false);
                    return;
                }
            }
        }

        // Nếu chưa có active user hoặc active user không tìm thấy, lấy tài khoản đầu tiên nếu có
        if (dbCache != null && dbCache.accounts != null && dbCache.accounts.Count > 0)
        {
            ApplyAccountToGameSession(dbCache.accounts[0], false);
            return;
        }

        // Tự động tạo hồ sơ offline mặc định "Player"
        Register("Player", "offline", out _);
        if (dbCache != null && dbCache.accounts != null && dbCache.accounts.Count > 0)
        {
            ApplyAccountToGameSession(dbCache.accounts[0], false);
        }
    }

    /// <summary>
    /// Đồng bộ và nạp chính xác toàn bộ dữ liệu của tài khoản vào Game Session (PlayerPrefs)
    /// Xóa hoàn toàn rác và tiến trình của tài khoản trước đó để phân tách 100%!
    /// </summary>
    public static void ApplyAccountToGameSession(AccountData acc, bool savePrevious = true)
    {
        if (acc == null) return;

        string previousUser = PlayerPrefs.GetString(PREF_CURRENT_USER, "");
        bool isDifferentUser = !string.IsNullOrEmpty(previousUser) && !string.Equals(previousUser, acc.username, StringComparison.OrdinalIgnoreCase);

        // 1. Lưu lại tài khoản trước đó nếu là đổi tài khoản khác
        if (savePrevious && isDifferentUser)
        {
            SaveActiveSessionToDatabase();
        }

        // 2. Chỉ xóa sạch các key gameplay cũ trong PlayerPrefs NẾU THỰC SỰ ĐỔI SANG USER KHÁC HOẶC NẠP TỪ CLOUD
        if (isDifferentUser || !savePrevious)
        {
            ClearTransientGameplayPlayerPrefs();
        }
        else
        {
            // Cùng một user và không phải nạp từ Cloud: Bảo toàn số Shards và Potions lớn nhất giữa PlayerPrefs và Database
            long currentInPrefs = GetAethelShards();
            if (currentInPrefs > acc.aethelShards)
            {
                acc.aethelShards = currentInPrefs;
            }
            int currentPotionsInPrefs = PlayerPrefs.GetInt("Save_HealthPotions", PlayerPrefs.GetInt("Saved_HealthPotions", 0));
            if (currentPotionsInPrefs > acc.healthPotions)
            {
                acc.healthPotions = currentPotionsInPrefs;
            }
            SaveDatabase();
        }

        // 3. Nạp dữ liệu mới của tài khoản này
        string existingCustomName = PlayerPrefs.GetString("Player_Name", "");
        if (!string.IsNullOrEmpty(existingCustomName) && existingCustomName != "Player" && existingCustomName != "Wanderer" && existingCustomName != "Chiến Binh")
        {
            if (string.IsNullOrEmpty(acc.displayName) || acc.displayName == "Player" || acc.displayName == "Wanderer" || acc.displayName == "Chiến Binh")
            {
                acc.displayName = existingCustomName;
            }
        }

        PlayerPrefs.SetString(PREF_CURRENT_USER, acc.username);
        PlayerPrefs.SetString("Player_Name", acc.displayName);

        // Tiền & Bình máu
        SetAethelShards(acc.aethelShards);

        PlayerPrefs.SetInt("Save_HealthPotions", acc.healthPotions);
        PlayerPrefs.SetInt("Saved_HealthPotions", acc.healthPotions);
        PlayerPrefs.SetInt("Player_Health_Potions", acc.healthPotions);

        // Cấp nâng cấp Đền Thờ
        PlayerPrefs.SetInt("Upgrade_Attack_Level", acc.upgradeAttack);
        PlayerPrefs.SetInt("Upgrade_Health_Level", acc.upgradeHealth);
        PlayerPrefs.SetInt("Upgrade_Agility_Level", acc.upgradeAgility);
        PlayerPrefs.SetInt("Upgrade_Ultimate_Level", acc.upgradeUltimate);

        // Bản đồ đã hoàn thành
        PlayerPrefs.SetInt("Map1_Completed", acc.map1Completed ? 1 : 0);
        PlayerPrefs.SetInt("Map2_Completed", acc.map2Completed ? 1 : 0);
        PlayerPrefs.SetInt("Map3_Completed", acc.map3Completed ? 1 : 0);

        // Nhân vật đã chọn & Tướng đã mở khóa: Chỉ mở Vaelstrider cho tân thủ, các tướng khác chỉ mở khi đã mua
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_VAELSTRIDER, 1);

        var cmInst = CharacterManager.EnsureInstance();
        bool hasRonin = (acc.unlockedHeroes != null && (acc.unlockedHeroes.Contains("ronin") || acc.unlockedHeroes.Contains(CharacterManager.CHAR_GALE_RONIN))) || (cmInst != null && cmInst.IsCharacterPurchased(CharacterManager.CHAR_GALE_RONIN));
        bool hasAzure = (acc.unlockedHeroes != null && (acc.unlockedHeroes.Contains("azure") || acc.unlockedHeroes.Contains(CharacterManager.CHAR_AZURE_BLADE))) || (cmInst != null && cmInst.IsCharacterPurchased(CharacterManager.CHAR_AZURE_BLADE));
        bool hasTitan = (acc.unlockedHeroes != null && (acc.unlockedHeroes.Contains("titan") || acc.unlockedHeroes.Contains(CharacterManager.CHAR_TITAN_BERSERKER))) || (cmInst != null && cmInst.IsCharacterPurchased(CharacterManager.CHAR_TITAN_BERSERKER));
        bool hasDune  = (acc.unlockedHeroes != null && (acc.unlockedHeroes.Contains("dune")  || acc.unlockedHeroes.Contains(CharacterManager.CHAR_DUNE_ASSASSIN))) || (cmInst != null && cmInst.IsCharacterPurchased(CharacterManager.CHAR_DUNE_ASSASSIN));
        bool hasMage  = (acc.unlockedHeroes != null && (acc.unlockedHeroes.Contains("mage")  || acc.unlockedHeroes.Contains(CharacterManager.CHAR_CELESTIAL_MAGE))) || (cmInst != null && cmInst.IsCharacterPurchased(CharacterManager.CHAR_CELESTIAL_MAGE));
        bool hasMech  = (acc.unlockedHeroes != null && (acc.unlockedHeroes.Contains("mech")  || acc.unlockedHeroes.Contains(CharacterManager.CHAR_ABYSSAL_MECH))) || (cmInst != null && cmInst.IsCharacterPurchased(CharacterManager.CHAR_ABYSSAL_MECH));

        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_GALE_RONIN, hasRonin ? 1 : 0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_AZURE_BLADE, hasAzure ? 1 : 0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_TITAN_BERSERKER, hasTitan ? 1 : 0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_DUNE_ASSASSIN, hasDune ? 1 : 0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_CELESTIAL_MAGE, hasMage ? 1 : 0);
        PlayerPrefs.SetInt("Char_Unlocked_" + CharacterManager.CHAR_ABYSSAL_MECH, hasMech ? 1 : 0);

        if (acc.unlockedHeroes == null) acc.unlockedHeroes = new List<string>();
        if (!acc.unlockedHeroes.Contains("vael")) acc.unlockedHeroes.Add("vael");
        if (hasRonin && !acc.unlockedHeroes.Contains("ronin")) acc.unlockedHeroes.Add("ronin");
        if (hasAzure && !acc.unlockedHeroes.Contains("azure")) acc.unlockedHeroes.Add("azure");
        if (hasTitan && !acc.unlockedHeroes.Contains("titan")) acc.unlockedHeroes.Add("titan");
        if (hasDune && !acc.unlockedHeroes.Contains("dune")) acc.unlockedHeroes.Add("dune");
        if (hasMage && !acc.unlockedHeroes.Contains("mage")) acc.unlockedHeroes.Add("mage");
        if (hasMech && !acc.unlockedHeroes.Contains("mech")) acc.unlockedHeroes.Add("mech");

        // Tuyệt đối bảo tồn nhân vật người chơi đã chọn nếu tướng đó đã được sở hữu hợp lệ
        string existingSelection = PlayerPrefs.GetString("Selected_Character_ID", "");
        if (string.IsNullOrEmpty(existingSelection)) existingSelection = PlayerPrefs.GetString("SelectedHero", "");
        if (string.IsNullOrEmpty(existingSelection)) existingSelection = acc.selectedHero;

        string charId = CharacterManager.CHAR_VAELSTRIDER;
        if (!string.IsNullOrEmpty(existingSelection))
        {
            string candidateNorm = CharacterManager.NormalizeHeroId(existingSelection);
            bool isOwned = (candidateNorm == CharacterManager.CHAR_VAELSTRIDER) ||
                           (acc.unlockedHeroes != null && (acc.unlockedHeroes.Contains(candidateNorm) || acc.unlockedHeroes.Contains(CharacterManager.GetHeroAliasStatic(candidateNorm)))) ||
                           (PlayerPrefs.GetInt("Char_Unlocked_" + candidateNorm, 0) == 1);
            if (isOwned)
            {
                charId = candidateNorm;
            }
        }
        else if (!string.IsNullOrEmpty(acc.selectedHero))
        {
            string candidateNorm = CharacterManager.NormalizeHeroId(acc.selectedHero);
            bool isOwned = (candidateNorm == CharacterManager.CHAR_VAELSTRIDER) ||
                           (acc.unlockedHeroes != null && (acc.unlockedHeroes.Contains(candidateNorm) || acc.unlockedHeroes.Contains(CharacterManager.GetHeroAliasStatic(candidateNorm)))) ||
                           (PlayerPrefs.GetInt("Char_Unlocked_" + candidateNorm, 0) == 1);
            if (isOwned)
            {
                charId = candidateNorm;
            }
        }

        string heroAlias = CharacterManager.GetHeroAliasStatic(charId);
        PlayerPrefs.SetString("SelectedHero", heroAlias);
        PlayerPrefs.SetString("Selected_Character_ID", charId);
        acc.selectedHero = heroAlias;

        if (acc.unlockedHeroes == null) acc.unlockedHeroes = new List<string>();
        if (!acc.unlockedHeroes.Contains(heroAlias)) acc.unlockedHeroes.Add(heroAlias);
        if (!acc.unlockedHeroes.Contains(charId)) acc.unlockedHeroes.Add(charId);

        acc.selectedHeroIndex = (charId == CharacterManager.CHAR_TITAN_BERSERKER) ? 3 
            : ((charId == CharacterManager.CHAR_AZURE_BLADE) ? 2 
            : ((charId == CharacterManager.CHAR_GALE_RONIN || charId == CharacterManager.CHAR_MAID) ? 1 
            : (charId == CharacterManager.CHAR_DUNE_ASSASSIN ? 4 
            : (charId == CharacterManager.CHAR_CELESTIAL_MAGE ? 5 
            : (charId == CharacterManager.CHAR_ABYSSAL_MECH ? 6 : 0)))));

        PlayerPrefs.SetInt("Save_SelectedHeroIndex", acc.selectedHeroIndex);

        // Trang bị giáp & phụ kiện
        PlayerPrefs.SetInt("EquippedArmorId", acc.equippedArmorId);
        PlayerPrefs.SetInt("Equipped_Slot_Helmet", acc.equippedHelmetId);
        PlayerPrefs.SetInt("Equipped_Slot_Armor", acc.equippedArmorId);
        PlayerPrefs.SetInt("Equipped_Slot_Pants", acc.equippedPantsId);
        PlayerPrefs.SetInt("Equipped_Slot_Gloves", acc.equippedGlovesId);
        PlayerPrefs.SetInt("Equipped_Slot_Boots", acc.equippedBootsId);
        PlayerPrefs.SetInt("Equipped_Slot_Cloak", acc.equippedCloakId);
        PlayerPrefs.SetInt("Equipped_Slot_Bag", acc.equippedBagId);

        PlayerPrefs.SetString("Save_EquippedArmor", acc.equippedArmor);
        PlayerPrefs.SetString("Save_EquippedWeapon", acc.equippedWeapon);
        PlayerPrefs.SetString("Player_Account_Type", "Cloud_DB");

        if (acc.ownedArmorIds != null)
        {
            foreach (var armorId in acc.ownedArmorIds)
            {
                PlayerPrefs.SetInt("Owned_Armor_" + armorId, 1);
            }
        }

        // Nạp trang phục đã mua của tài khoản này
        if (acc.unlockedCostumes != null)
        {
            foreach (var costumeId in acc.unlockedCostumes)
            {
                PlayerPrefs.SetInt("Costume_Unlocked_" + costumeId, 1);
            }
        }

        // Khởi tạo cấp độ và EXP sạch sẽ cho tất cả các tướng (Mặc định Cấp 1, EXP 0)
        string[] allHeroIds = new string[] {
            CharacterManager.CHAR_VAELSTRIDER,
            CharacterManager.CHAR_GALE_RONIN,
            CharacterManager.CHAR_AZURE_BLADE,
            CharacterManager.CHAR_TITAN_BERSERKER,
            CharacterManager.CHAR_DUNE_ASSASSIN,
            CharacterManager.CHAR_CELESTIAL_MAGE,
            CharacterManager.CHAR_ABYSSAL_MECH
        };
        string[] allAliases = new string[] { "vael", "ronin", "azure", "titan", "dune", "mage", "mech" };

        foreach (var h in allHeroIds)
        {
            PlayerPrefs.SetInt("HeroLevel_" + h, 1);
            PlayerPrefs.SetInt("HeroExp_" + h, 0);
        }
        foreach (var a in allAliases)
        {
            PlayerPrefs.SetInt("HeroLevel_" + a, 1);
            PlayerPrefs.SetInt("HeroExp_" + a, 0);
        }

        // Nạp cấp độ và EXP thật của từng tướng từ tài khoản này
        if (acc.heroMasteryData != null && acc.heroMasteryData.Count > 0)
        {
            foreach (var entry in acc.heroMasteryData)
            {
                if (string.IsNullOrEmpty(entry)) continue;
                string[] parts = entry.Split(':');
                if (parts.Length >= 3)
                {
                    string hId = parts[0];
                    string normH = CharacterManager.NormalizeHeroId(hId);
                    string aliasH = CharacterManager.GetHeroAliasStatic(normH);
                    if (int.TryParse(parts[1], out int lv))
                    {
                        int cleanLv = Mathf.Max(1, lv);
                        PlayerPrefs.SetInt("HeroLevel_" + hId, cleanLv);
                        PlayerPrefs.SetInt("HeroLevel_" + normH, cleanLv);
                        PlayerPrefs.SetInt("HeroLevel_" + aliasH, cleanLv);
                    }
                    if (int.TryParse(parts[2], out int exp))
                    {
                        int cleanExp = Mathf.Max(0, exp);
                        PlayerPrefs.SetInt("HeroExp_" + hId, cleanExp);
                        PlayerPrefs.SetInt("HeroExp_" + normH, cleanExp);
                        PlayerPrefs.SetInt("HeroExp_" + aliasH, cleanExp);
                    }
                }
            }
        }

        PlayerPrefs.Save();
        FriendManager.Instance?.ReloadForCurrentAccount();
        Debug.Log($"<color=green>[SaveSystem]</color> Đã nạp thành công dữ liệu Offline (Shards={acc.aethelShards}, Potions={acc.healthPotions}, AtkLv={acc.upgradeAttack}, Map1={acc.map1Completed})");
    }

    /// <summary>
    /// Xóa toàn bộ PlayerPrefs về trạng thái trống (trừ âm thanh và thông tin ghi nhớ)
    /// </summary>
    private static void ClearTransientGameplayPlayerPrefs()
    {
        // Reset toàn bộ trang phục về mặc định ban đầu
        HeroCostumeManager.ResetAllCostumes();

        // Xóa các khóa sở hữu giáp shop
        for (int i = 0; i <= 50; i++)
        {
            PlayerPrefs.DeleteKey("Owned_Armor_" + i);
        }

        // Shards & Potions
        PlayerPrefs.DeleteKey("Save_AethelShards_Long");
        PlayerPrefs.DeleteKey("Save_AethelShards");
        PlayerPrefs.DeleteKey("Saved_AethelShards");
        PlayerPrefs.DeleteKey("AethelShards");
        PlayerPrefs.DeleteKey("Save_HealthPotions");
        PlayerPrefs.DeleteKey("Saved_HealthPotions");
        PlayerPrefs.DeleteKey("Player_Health_Potions");
        PlayerPrefs.DeleteKey("Saved_CurrentHealth");

        // Upgrades
        PlayerPrefs.DeleteKey("Upgrade_Attack_Level");
        PlayerPrefs.DeleteKey("Upgrade_Health_Level");
        PlayerPrefs.DeleteKey("Upgrade_Agility_Level");
        PlayerPrefs.DeleteKey("Upgrade_Ultimate_Level");

        // Maps
        PlayerPrefs.DeleteKey("Map1_Completed");
        PlayerPrefs.DeleteKey("Map2_Completed");
        PlayerPrefs.DeleteKey("Map3_Completed");

        // Heroes & Mastery: Xóa toàn bộ khóa mở khóa và cấp độ/exp tướng để không rò rỉ sang tài khoản khác
        string[] allHeroesToClean = new string[] {
            CharacterManager.CHAR_VAELSTRIDER,
            CharacterManager.CHAR_GALE_RONIN,
            CharacterManager.CHAR_AZURE_BLADE,
            CharacterManager.CHAR_TITAN_BERSERKER,
            CharacterManager.CHAR_DUNE_ASSASSIN,
            CharacterManager.CHAR_CELESTIAL_MAGE,
            CharacterManager.CHAR_ABYSSAL_MECH,
            "Maid", "vael", "ronin", "azure", "titan", "dune", "mage", "mech",
            "player1", "player2", "player3", "player4", "player5", "player6", "player7"
        };
        foreach (var h in allHeroesToClean)
        {
            PlayerPrefs.DeleteKey("Char_Unlocked_" + h);
            PlayerPrefs.DeleteKey("HeroLevel_" + h);
            PlayerPrefs.DeleteKey("HeroExp_" + h);
        }

        PlayerPrefs.DeleteKey("SelectedHero");
        PlayerPrefs.DeleteKey("Selected_Character_ID");
        PlayerPrefs.DeleteKey("Save_SelectedHeroIndex");

        // Equipment
        PlayerPrefs.DeleteKey("EquippedArmorId");
        PlayerPrefs.DeleteKey("Equipped_Slot_Helmet");
        PlayerPrefs.DeleteKey("Equipped_Slot_Armor");
        PlayerPrefs.DeleteKey("Equipped_Slot_Pants");
        PlayerPrefs.DeleteKey("Equipped_Slot_Gloves");
        PlayerPrefs.DeleteKey("Equipped_Slot_Boots");
        PlayerPrefs.DeleteKey("Equipped_Slot_Cloak");
        PlayerPrefs.DeleteKey("Equipped_Slot_Bag");
        PlayerPrefs.DeleteKey("Save_EquippedArmor");
        PlayerPrefs.DeleteKey("Save_EquippedWeapon");

        // Dark Souls Lost Shards
        PlayerPrefs.DeleteKey("Has_Lost_Shards");
        PlayerPrefs.DeleteKey("Lost_Shards_Amount");
        PlayerPrefs.DeleteKey("Lost_Shards_X");
        PlayerPrefs.DeleteKey("Lost_Shards_Y");
        PlayerPrefs.DeleteKey("Lost_Shards_Scene");
        PlayerPrefs.DeleteKey("Save_LostShards");
        PlayerPrefs.DeleteKey("Save_DeathPosX");
        PlayerPrefs.DeleteKey("Save_DeathPosY");
        PlayerPrefs.DeleteKey("Save_DeathPosZ");
        PlayerPrefs.DeleteKey("Save_DeathScene");
    }

    public static long GetAethelShards()
    {
        string longStr = PlayerPrefs.GetString("Save_AethelShards_Long", "");
        if (!string.IsNullOrEmpty(longStr) && long.TryParse(longStr, out long val))
        {
            return val;
        }

        // Kiem tra truc tiep tu active account trong dbCache neu chua co key PlayerPrefs
        EnsureDatabaseLoaded();
        if (dbCache != null && dbCache.accounts != null)
        {
            string activeUser = PlayerPrefs.GetString(PREF_CURRENT_USER, "");
            foreach (var acc in dbCache.accounts)
            {
                if (string.Equals(acc.username, activeUser, StringComparison.OrdinalIgnoreCase))
                {
                    if (acc.aethelShards > 0)
                    {
                        PlayerPrefs.SetString("Save_AethelShards_Long", acc.aethelShards.ToString());
                        PlayerPrefs.Save();
                        return acc.aethelShards;
                    }
                }
            }
        }

        long fallback = (long)PlayerPrefs.GetInt("Save_AethelShards", PlayerPrefs.GetInt("Saved_AethelShards", PlayerPrefs.GetInt("AethelShards", 0)));
        return fallback;
    }

    public static void SetAethelShards(long amount)
    {
        if (amount < 0) amount = 0;
        PlayerPrefs.SetString("Save_AethelShards_Long", amount.ToString());
        int clamped = (amount > int.MaxValue) ? int.MaxValue : (int)amount;
        PlayerPrefs.SetInt("Save_AethelShards", clamped);
        PlayerPrefs.SetInt("Saved_AethelShards", clamped);
        PlayerPrefs.SetInt("AethelShards", clamped);
        PlayerPrefs.Save();

        // Đồng bộ tức thời vào Database cache & file JSON trên đĩa để đảm bảo không mất dữ liệu kể cả khi tắt game đột ngột
        try
        {
            EnsureDatabaseLoaded();
            if (dbCache != null && dbCache.accounts != null && dbCache.accounts.Count > 0)
            {
                string activeUser = PlayerPrefs.GetString(PREF_CURRENT_USER, "");
                if (string.IsNullOrEmpty(activeUser)) activeUser = PlayerPrefs.GetString("Player_Name", "");
                
                AccountData targetAcc = null;
                if (!string.IsNullOrEmpty(activeUser))
                {
                    targetAcc = dbCache.accounts.Find(a => string.Equals(a.username, activeUser, StringComparison.OrdinalIgnoreCase));
                }
                if (targetAcc == null && dbCache.accounts.Count > 0)
                {
                    targetAcc = dbCache.accounts[0];
                }

                if (targetAcc != null)
                {
                    targetAcc.aethelShards = amount;
                    SaveDatabase();
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[AccountDB] SetAethelShards sync warning: {ex.Message}");
        }
    }

    public static void AddAethelShards(long delta)
    {
        if (delta <= 0) return;
        long current = GetAethelShards();
        SetAethelShards(current + delta);
        SaveActiveSessionToDatabase();
    }

    public static bool SpendAethelShards(long cost)
    {
        if (cost < 0) cost = 0;
        long current = GetAethelShards();
        if (current >= cost)
        {
            SetAethelShards(current - cost);
            SaveActiveSessionToDatabase();
            return true;
        }
        return false;
    }

    public static AccountData GetActiveAccount()
    {
        EnsureDatabaseLoaded();
        string activeUser = PlayerPrefs.GetString(PREF_CURRENT_USER, "");
        if (dbCache == null || dbCache.accounts == null || dbCache.accounts.Count == 0) return null;

        if (!string.IsNullOrEmpty(activeUser))
        {
            var acc = dbCache.accounts.Find(a => string.Equals(a.username, activeUser, StringComparison.OrdinalIgnoreCase));
            if (acc != null) return acc;
        }

        string pName = PlayerPrefs.GetString("Player_Name", "");
        if (!string.IsNullOrEmpty(pName) && pName != "Player" && pName != "Wanderer" && pName != "Chiến Binh")
        {
            var acc = dbCache.accounts.Find(a => string.Equals(a.displayName, pName, StringComparison.OrdinalIgnoreCase));
            if (acc != null)
            {
                PlayerPrefs.SetString(PREF_CURRENT_USER, acc.username);
                return acc;
            }
        }

        if (dbCache.accounts.Count > 0)
        {
            return dbCache.accounts[0];
        }

        return null;
    }

    public static AccountData FindAccountByName(string name)
    {
        EnsureDatabaseLoaded();
        if (dbCache == null || dbCache.accounts == null || string.IsNullOrEmpty(name)) return null;
        return dbCache.accounts.Find(a =>
            string.Equals(a.username, name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a.displayName, name, StringComparison.OrdinalIgnoreCase));
    }

    public static void Logout()
    {
        SaveActiveSessionToDatabase();
        PlayerPrefs.DeleteKey(PREF_CURRENT_USER);
        PlayerPrefs.Save();
        FriendManager.Instance?.ReloadForCurrentAccount();
        Debug.Log("<color=yellow>[AccountDB]</color> Đã lưu tiến trình và đăng xuất session người chơi.");
    }

    public static void SyncHeroUnlock(string normHeroId)
    {
        var acc = GetActiveAccount();
        if (acc != null)
        {
            if (acc.unlockedHeroes == null) acc.unlockedHeroes = new List<string>();
            string alias = CharacterManager.GetHeroAliasStatic(normHeroId);
            if (!acc.unlockedHeroes.Contains(alias))
            {
                acc.unlockedHeroes.Add(alias);
            }
            if (!acc.unlockedHeroes.Contains(normHeroId))
            {
                acc.unlockedHeroes.Add(normHeroId);
            }
            SaveDatabase();
        }
    }

    /// <summary>
    /// Kiểm tra vị tướng đã từng được mở khóa trong bất kỳ hồ sơ tài khoản local nào hay chưa (bảo vệ chống mất dữ liệu đa tầng)
    /// </summary>
    public static bool IsHeroUnlockedInAnyAccount(string normHeroId, string alias)
    {
        EnsureDatabaseLoaded();
        if (dbCache != null && dbCache.accounts != null)
        {
            for (int i = 0; i < dbCache.accounts.Count; i++)
            {
                var a = dbCache.accounts[i];
                if (a != null && a.unlockedHeroes != null)
                {
                    if (a.unlockedHeroes.Contains(alias) || a.unlockedHeroes.Contains(normHeroId))
                        return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Lưu tiến trình hiện tại từ game session (PlayerPrefs) vào Database file & Cloud
    /// </summary>
    public static void SaveActiveSession() => SaveActiveSessionToDatabase();

    public static void SaveActiveSessionToDatabase()
    {
        EnsureDatabaseLoaded();
        if (dbCache == null || dbCache.accounts == null || dbCache.accounts.Count == 0) return;

        string activeUser = PlayerPrefs.GetString(PREF_CURRENT_USER, "");
        if (string.IsNullOrEmpty(activeUser))
        {
            activeUser = PlayerPrefs.GetString("Player_Name", "");
        }

        AccountData targetAcc = null;
        if (!string.IsNullOrEmpty(activeUser))
        {
            targetAcc = dbCache.accounts.Find(a => string.Equals(a.username, activeUser, StringComparison.OrdinalIgnoreCase));
        }
        if (targetAcc == null && dbCache.accounts.Count > 0)
        {
            targetAcc = dbCache.accounts[0];
        }

        if (targetAcc != null)
        {
            string savedDispName = PlayerPrefs.GetString("Player_Name", "");
            if (!string.IsNullOrEmpty(savedDispName) && savedDispName != "Player" && savedDispName != "Wanderer" && savedDispName != "Chiến Binh")
            {
                targetAcc.displayName = savedDispName;
            }

            targetAcc.aethelShards = GetAethelShards();
            targetAcc.healthPotions = PlayerPrefs.GetInt("Save_HealthPotions", PlayerPrefs.GetInt("Saved_HealthPotions", targetAcc.healthPotions));
            targetAcc.upgradeAttack = PlayerPrefs.GetInt("Upgrade_Attack_Level", targetAcc.upgradeAttack);
            targetAcc.upgradeHealth = PlayerPrefs.GetInt("Upgrade_Health_Level", targetAcc.upgradeHealth);
            targetAcc.upgradeAgility = PlayerPrefs.GetInt("Upgrade_Agility_Level", targetAcc.upgradeAgility);
            targetAcc.upgradeUltimate = PlayerPrefs.GetInt("Upgrade_Ultimate_Level", targetAcc.upgradeUltimate);
            targetAcc.map1Completed = PlayerPrefs.GetInt("Map1_Completed", targetAcc.map1Completed ? 1 : 0) == 1;
            targetAcc.map2Completed = PlayerPrefs.GetInt("Map2_Completed", targetAcc.map2Completed ? 1 : 0) == 1;
            targetAcc.map3Completed = PlayerPrefs.GetInt("Map3_Completed", targetAcc.map3Completed ? 1 : 0) == 1;
            targetAcc.unlockedMaid = PlayerPrefs.GetInt("Char_Unlocked_Maid", targetAcc.unlockedMaid ? 1 : 0) == 1;

            var cm = CharacterManager.EnsureInstance();
            string activeChar = cm != null ? cm.GetSelectedCharacterId() : "";
            if (!string.IsNullOrEmpty(activeChar))
            {
                targetAcc.selectedHero = (activeChar == CharacterManager.CHAR_TITAN_BERSERKER) ? "titan" 
                    : ((activeChar == CharacterManager.CHAR_AZURE_BLADE) ? "azure" 
                    : ((activeChar == CharacterManager.CHAR_GALE_RONIN || activeChar == CharacterManager.CHAR_MAID) ? "ronin" 
                    : (activeChar == CharacterManager.CHAR_DUNE_ASSASSIN ? "dune" 
                    : (activeChar == CharacterManager.CHAR_CELESTIAL_MAGE ? "mage" 
                    : (activeChar == CharacterManager.CHAR_ABYSSAL_MECH ? "mech" : "vael")))));

                targetAcc.selectedHeroIndex = (activeChar == CharacterManager.CHAR_TITAN_BERSERKER) ? 3 
                    : ((activeChar == CharacterManager.CHAR_AZURE_BLADE) ? 2 
                    : ((activeChar == CharacterManager.CHAR_GALE_RONIN || activeChar == CharacterManager.CHAR_MAID) ? 1 
                    : (activeChar == CharacterManager.CHAR_DUNE_ASSASSIN ? 4 
                    : (activeChar == CharacterManager.CHAR_CELESTIAL_MAGE ? 5 
                    : (activeChar == CharacterManager.CHAR_ABYSSAL_MECH ? 6 : 0)))));
            }

            targetAcc.equippedArmorId = PlayerPrefs.GetInt("EquippedArmorId", targetAcc.equippedArmorId);
            targetAcc.equippedHelmetId = PlayerPrefs.GetInt("Equipped_Slot_Helmet", targetAcc.equippedHelmetId);
            targetAcc.equippedPantsId = PlayerPrefs.GetInt("Equipped_Slot_Pants", targetAcc.equippedPantsId);
            targetAcc.equippedGlovesId = PlayerPrefs.GetInt("Equipped_Slot_Gloves", targetAcc.equippedGlovesId);
            targetAcc.equippedBootsId = PlayerPrefs.GetInt("Equipped_Slot_Boots", targetAcc.equippedBootsId);
            targetAcc.equippedCloakId = PlayerPrefs.GetInt("Equipped_Slot_Cloak", targetAcc.equippedCloakId);
            targetAcc.equippedBagId = PlayerPrefs.GetInt("Equipped_Slot_Bag", targetAcc.equippedBagId);
            targetAcc.unlockedCostumes = HeroCostumeManager.GetUnlockedCostumeIds();

            // Lưu danh sách tướng đã mở khóa (BẢO TOÀN TUYỆT ĐỐI TIẾN TRÌNH - KHÔNG BAO GIỜ CLEAR XÓA BỎ)
            if (targetAcc.unlockedHeroes == null) targetAcc.unlockedHeroes = new List<string>();
            if (!targetAcc.unlockedHeroes.Contains("vael")) targetAcc.unlockedHeroes.Add("vael");

            if (cm != null)
            {
                if (cm.IsCharacterPurchased(CharacterManager.CHAR_GALE_RONIN) && !targetAcc.unlockedHeroes.Contains("ronin")) targetAcc.unlockedHeroes.Add("ronin");
                if (cm.IsCharacterPurchased(CharacterManager.CHAR_AZURE_BLADE) && !targetAcc.unlockedHeroes.Contains("azure")) targetAcc.unlockedHeroes.Add("azure");
                if (cm.IsCharacterPurchased(CharacterManager.CHAR_TITAN_BERSERKER) && !targetAcc.unlockedHeroes.Contains("titan")) targetAcc.unlockedHeroes.Add("titan");
                if (cm.IsCharacterPurchased(CharacterManager.CHAR_DUNE_ASSASSIN) && !targetAcc.unlockedHeroes.Contains("dune")) targetAcc.unlockedHeroes.Add("dune");
                if (cm.IsCharacterPurchased(CharacterManager.CHAR_CELESTIAL_MAGE) && !targetAcc.unlockedHeroes.Contains("mage")) targetAcc.unlockedHeroes.Add("mage");
                if (cm.IsCharacterPurchased(CharacterManager.CHAR_ABYSSAL_MECH) && !targetAcc.unlockedHeroes.Contains("mech")) targetAcc.unlockedHeroes.Add("mech");
            }

            // Lưu trữ cấp độ và điểm EXP thật sự của tất cả 7 vị tướng
            if (targetAcc.heroMasteryData == null) targetAcc.heroMasteryData = new List<string>();
            targetAcc.heroMasteryData.Clear();
            string[] allHeroesForMastery = new string[]
            {
                CharacterManager.CHAR_VAELSTRIDER,
                CharacterManager.CHAR_GALE_RONIN,
                CharacterManager.CHAR_AZURE_BLADE,
                CharacterManager.CHAR_TITAN_BERSERKER,
                CharacterManager.CHAR_DUNE_ASSASSIN,
                CharacterManager.CHAR_CELESTIAL_MAGE,
                CharacterManager.CHAR_ABYSSAL_MECH
            };
            foreach (var hId in allHeroesForMastery)
            {
                int hLv = Mathf.Max(1, PlayerPrefs.GetInt("HeroLevel_" + hId, 1));
                int hExp = Mathf.Max(0, PlayerPrefs.GetInt("HeroExp_" + hId, 0));
                targetAcc.heroMasteryData.Add($"{hId}:{hLv}:{hExp}");
            }

            targetAcc.lastLoginDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            SaveDatabase();

            // Đồng bộ lên Cloud Server (PlayFab + CloudAccountService)
            if (PlayFabClientService.Instance != null && PlayFabClientService.Instance.IsLoggedIn)
            {
                PlayFabClientService.Instance.UploadAccountDataToPlayFab(targetAcc);
            }
            if (CloudAccountService.Instance != null)
            {
                CloudAccountService.Instance.SyncProgressToCloud(targetAcc.username, targetAcc.aethelShards, targetAcc.healthPotions, targetAcc.equippedArmor, targetAcc.equippedWeapon);
            }
        }
    }

    /// <summary>
    /// Ghi nhận và lưu chính xác nhân vật người chơi đã chọn vào phiên đăng nhập và Database
    /// Đảm bảo không bị ghi đè hay mất tướng khi chuyển scene hoặc vào trận Co-op / Đấu trường!
    /// </summary>
    public static void SetSelectedHero(string heroId)
    {
        string norm = CharacterManager.NormalizeHeroId(heroId);
        string alias = CharacterManager.GetHeroAliasStatic(norm);

        PlayerPrefs.SetString("Selected_Character_ID", norm);
        PlayerPrefs.SetString("SelectedHero", alias);
        PlayerPrefs.Save();

        var acc = GetOrCreateActiveAccount();
        if (acc != null)
        {
            acc.selectedHero = alias;
            acc.selectedHeroIndex = (norm == CharacterManager.CHAR_TITAN_BERSERKER) ? 3 
                : ((norm == CharacterManager.CHAR_AZURE_BLADE) ? 2 
                : ((norm == CharacterManager.CHAR_GALE_RONIN || norm == CharacterManager.CHAR_MAID) ? 1 
                : (norm == CharacterManager.CHAR_DUNE_ASSASSIN ? 4 
                : (norm == CharacterManager.CHAR_CELESTIAL_MAGE ? 5 
                : (norm == CharacterManager.CHAR_ABYSSAL_MECH ? 6 : 0)))));
            if (acc.unlockedHeroes == null) acc.unlockedHeroes = new List<string>();
            if (!acc.unlockedHeroes.Contains(alias)) acc.unlockedHeroes.Add(alias);
            if (!acc.unlockedHeroes.Contains(norm)) acc.unlockedHeroes.Add(norm);
            SaveDatabase();
        }
    }

    /// <summary>
    /// Lưu hoặc cập nhật tài khoản tải về từ Cloud vào Local Database
    /// </summary>
    public static void SaveOrUpdateCloudAccount(AccountData cloudAcc)
    {
        EnsureDatabaseLoaded();
        bool found = false;
        for (int i = 0; i < dbCache.accounts.Count; i++)
        {
            if (string.Equals(dbCache.accounts[i].username, cloudAcc.username, StringComparison.OrdinalIgnoreCase))
            {
                dbCache.accounts[i] = cloudAcc;
                found = true;
                break;
            }
        }
        if (!found)
        {
            dbCache.accounts.Add(cloudAcc);
        }
        SaveDatabase();

        ApplyAccountToGameSession(cloudAcc, savePrevious: false);
    }

    /// <summary>
    /// Đăng nhập tài khoản từ Local Database
    /// </summary>
    public static bool Login(string username, string password, out AccountData account, out string errorMessage)
    {
        account = null;
        errorMessage = "";
        EnsureDatabaseLoaded();

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            errorMessage = "Vui lòng nhập đầy đủ Tên đăng nhập và Mật khẩu!";
            return false;
        }

        string cleanUser = username.Trim();
        string inputHash = HashPassword(password);

        foreach (var acc in dbCache.accounts)
        {
            if (string.Equals(acc.username, cleanUser, StringComparison.OrdinalIgnoreCase))
            {
                if (acc.passwordHash == inputHash)
                {
                    acc.lastLoginDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    SaveDatabase();

                    ApplyAccountToGameSession(acc);

                    account = acc;
                    Debug.Log($"<color=green>[AccountDB]</color> Đăng nhập '{acc.username}' thành công! Linh hồn = {acc.aethelShards}, Bình máu = {acc.healthPotions}");
                    return true;
                }
                else
                {
                    errorMessage = "Mật khẩu không chính xác. Vui lòng thử lại!";
                    return false;
                }
            }
        }

        errorMessage = $"Tài khoản '{cleanUser}' chưa tồn tại trên máy!";
        return false;
    }

    /// <summary>
    /// Cập nhật dữ liệu Linh hồn & Bình máu của tài khoản hiện tại vào Database và Cloud
    /// </summary>
    public static void UpdateCurrentAccountShardsAndPotions(long shards, int potions)
    {
        SetAethelShards(shards);
        SaveActiveSessionToDatabase();
    }

    public static void UpdateCurrentAccountShardsAndPotions(int shards, int potions)
    {
        UpdateCurrentAccountShardsAndPotions((long)shards, potions);
    }

    public static void SetRememberMe(string username, string password, bool remember)
    {
        PlayerPrefs.SetInt(PREF_REMEMBER_FLAG, remember ? 1 : 0);
        if (remember)
        {
            PlayerPrefs.SetString(PREF_REMEMBER_USER, username);
            PlayerPrefs.SetString(PREF_REMEMBER_PASS, password);
        }
        else
        {
            PlayerPrefs.DeleteKey(PREF_REMEMBER_USER);
            PlayerPrefs.DeleteKey(PREF_REMEMBER_PASS);
        }
        PlayerPrefs.Save();
    }

    public static bool GetRememberedCredentials(out string username, out string password)
    {
        username = "";
        password = "";
        if (PlayerPrefs.GetInt(PREF_REMEMBER_FLAG, 0) == 1)
        {
            username = PlayerPrefs.GetString(PREF_REMEMBER_USER, "");
            password = PlayerPrefs.GetString(PREF_REMEMBER_PASS, "");
            return !string.IsNullOrEmpty(username);
        }
        return false;
    }

    // ==========================================
    // INVENTORY MANAGEMENT API
    // ==========================================

    public static AccountData GetOrCreateActiveAccount()
    {
        EnsureDatabaseLoaded();
        string activeUser = PlayerPrefs.GetString(PREF_CURRENT_USER, "");
        if (string.IsNullOrEmpty(activeUser))
        {
            activeUser = PlayerPrefs.GetString("Player_Name", "WANDERER");
            PlayerPrefs.SetString(PREF_CURRENT_USER, activeUser);
            PlayerPrefs.Save();
        }

        foreach (var acc in dbCache.accounts)
        {
            if (string.Equals(acc.username, activeUser, StringComparison.OrdinalIgnoreCase))
            {
                if (acc.inventoryItems == null) acc.inventoryItems = new List<InventoryItemEntry>();
                if (acc.unlockedCostumes == null) acc.unlockedCostumes = new List<string>();
                return acc;
            }
        }

        // Tạo tài khoản mặc định nếu chưa có trong DB để đảm bảo vật phẩm luôn được lưu 100%
        AccountData newAcc = new AccountData
        {
            username = activeUser,
            displayName = activeUser,
            passwordHash = "",
            aethelShards = GetAethelShards(),
            healthPotions = PlayerPrefs.GetInt("Save_HealthPotions", 0),
            createdDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            lastLoginDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            inventoryItems = new List<InventoryItemEntry>(),
            unlockedCostumes = new List<string>()
        };
        dbCache.accounts.Add(newAcc);
        SaveDatabase();
        return newAcc;
    }

    public static List<InventoryItemEntry> GetActiveUserInventory()
    {
        var acc = GetOrCreateActiveAccount();
        if (acc != null)
        {
            if (acc.inventoryItems == null) acc.inventoryItems = new List<InventoryItemEntry>();
            
            // Clean up any legacy consumable potions so bag only contains dismantlable / socketable items
            int removed = acc.inventoryItems.RemoveAll(i => i.itemId != null && i.itemId.StartsWith("potion_"));
            if (removed > 0)
            {
                SaveDatabase();
            }

            return acc.inventoryItems;
        }
        return new List<InventoryItemEntry>();
    }

    public static void AddItemToActiveUser(string itemId, int quantity = 1, string itemType = "Material", string acquiredFrom = "Gameplay")
    {
        if (string.IsNullOrEmpty(itemId) || quantity <= 0) return;
        var acc = GetOrCreateActiveAccount();
        if (acc == null) return;

        if (acc.inventoryItems == null) acc.inventoryItems = new List<InventoryItemEntry>();

        var existing = acc.inventoryItems.Find(i => i.itemId == itemId);
        if (existing != null)
        {
            existing.quantity += quantity;
        }
        else
        {
            acc.inventoryItems.Add(new InventoryItemEntry
            {
                itemId = itemId,
                itemType = itemType,
                quantity = quantity,
                acquiredFrom = acquiredFrom,
                acquiredDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            });
        }

        SaveDatabase();
        Debug.Log($"<color=green>[InventoryDB]</color> Đã thêm +{quantity} '{itemId}' ({acquiredFrom}) vào túi đồ tài khoản '{acc.username}'!");
    }

    public static bool RemoveItemFromActiveUser(string itemId, int quantity = 1)
    {
        if (string.IsNullOrEmpty(itemId) || quantity <= 0) return false;
        var acc = GetOrCreateActiveAccount();
        if (acc == null || acc.inventoryItems == null) return false;

        var existing = acc.inventoryItems.Find(i => i.itemId == itemId);
        if (existing != null && existing.quantity >= quantity)
        {
            existing.quantity -= quantity;
            if (existing.quantity <= 0)
            {
                acc.inventoryItems.Remove(existing);
            }
            SaveDatabase();
            Debug.Log($"<color=yellow>[InventoryDB]</color> Đã sử dụng/trừ -{quantity} '{itemId}' khỏi túi đồ tài khoản '{acc.username}'!");
            return true;
        }
        return false;
    }

    public static int GetActiveUserItemCount(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return 0;
        var acc = GetOrCreateActiveAccount();
        if (acc == null || acc.inventoryItems == null) return 0;

        var existing = acc.inventoryItems.Find(i => i.itemId == itemId);
        return existing != null ? existing.quantity : 0;
    }

    // =========================================================================
    // HỆ THỐNG CẤP ĐỘ VÀ EXP TÍCH LŨY CỦA TỪNG VỊ TƯỚNG (HERO MASTERY SYSTEM)
    // =========================================================================
    public static int GetHeroLevel(string heroId)
    {
        string normId = CharacterManager.NormalizeHeroId(heroId);
        return Mathf.Max(1, PlayerPrefs.GetInt("HeroLevel_" + normId, 1));
    }

    public static int GetHeroExp(string heroId)
    {
        string normId = CharacterManager.NormalizeHeroId(heroId);
        return Mathf.Max(0, PlayerPrefs.GetInt("HeroExp_" + normId, 0));
    }

    public static int GetExpRequiredForNextLevel(int currentLevel)
    {
        if (currentLevel < 1) currentLevel = 1;
        // Mỗi cấp yêu cầu cấp độ hiện tại * 800 EXP (Lv 1: 800 EXP, Lv 2: 1,600 EXP, Lv 3: 2,400 EXP...)
        return currentLevel * 800;
    }

    public static void AddHeroExp(string heroId, int expGained, out int newLevel, out bool leveledUp)
    {
        string normId = CharacterManager.NormalizeHeroId(heroId);
        int curLv = GetHeroLevel(normId);
        int curExp = GetHeroExp(normId);
        leveledUp = false;

        if (expGained > 0)
        {
            curExp += expGained;
            while (curLv < 50 && curExp >= GetExpRequiredForNextLevel(curLv))
            {
                curExp -= GetExpRequiredForNextLevel(curLv);
                curLv++;
                leveledUp = true;
            }
        }

        newLevel = curLv;
        PlayerPrefs.SetInt("HeroLevel_" + normId, curLv);
        PlayerPrefs.SetInt("HeroExp_" + normId, curExp);
        PlayerPrefs.Save();
        SaveActiveSessionToDatabase();
        Debug.Log($"<color=cyan>[HERO MASTERY]</color> Tướng {normId} nhận +{expGained} EXP! Cấp hiện tại: Lv. {newLevel} ({curExp}/{GetExpRequiredForNextLevel(newLevel)} EXP)");
    }

    // =========================================================================
    // KIỂM TRA TRÙNG TÊN HIỂN THỊ (UNIQUE DISPLAY NAME)
    // =========================================================================
    public static bool IsDisplayNameTaken(string newDisplayName, string currentUsername)
    {
        if (string.IsNullOrWhiteSpace(newDisplayName)) return false;
        EnsureDatabaseLoaded();
        string clean = newDisplayName.Trim();
        foreach (var acc in dbCache.accounts)
        {
            if (acc == null) continue;
            // Bỏ qua tài khoản hiện tại của chính người chơi
            if (!string.IsNullOrEmpty(currentUsername) && acc.username != null && acc.username.Equals(currentUsername, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrEmpty(acc.displayName) && acc.displayName.Equals(clean, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>
/// Component chạy ngầm tự động bảo toàn 100% dữ liệu tài khoản khi chuyển app, bấm Home, hoặc tắt game trên Android
/// </summary>
public class AccountLifecycleSaver : MonoBehaviour
{
    private static AccountLifecycleSaver _instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void AutoInit()
    {
        if (_instance != null) return;
        var go = new GameObject("[AccountLifecycleSaver]");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<AccountLifecycleSaver>();
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (pauseStatus)
        {
            AccountDatabase.SaveActiveSessionToDatabase();
            PlayerPrefs.Save();
            Debug.Log("<color=green>[SaveSystem]</color> Đã tự động lưu session khi tạm dừng game (OnApplicationPause).");
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            AccountDatabase.SaveActiveSessionToDatabase();
            PlayerPrefs.Save();
        }
    }

    private void OnApplicationQuit()
    {
        AccountDatabase.SaveActiveSessionToDatabase();
        PlayerPrefs.Save();
        Debug.Log("<color=green>[SaveSystem]</color> Đã tự động lưu session khi đóng game (OnApplicationQuit).");
    }
}
