using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

public class PlayerHealth : MonoBehaviour, IDamageable
{
    [Header("Player Stats")]
    [SerializeField] private int maxHealth = 100;
    private Sprite[] deathSprites;
    private int currentHealth;
    private int baseMaxHealth = 100;
    private int bonusMaxHealth = 0;

    public int CurrentHealth => currentHealth;
    public int MaxHealth => maxHealth;

    public void SetBaseMaxHealth(int newBase)
    {
        baseMaxHealth = newBase;
        RefreshSocketHealthBonus(suppressHealthReset: true);

        int preserved = RunPreservedCurrentHealth;
        if (preserved > 0)
        {
            currentHealth = Mathf.Clamp(preserved, 1, maxHealth);
        }
        else if (isSceneInitializing || currentHealth <= 0)
        {
            // Bắt đầu một run mới: Sinh lực khởi đầu 100% theo đúng máu của tướng đã chọn!
            currentHealth = maxHealth;
        }
        else
        {
            currentHealth = Mathf.Clamp(currentHealth, 1, maxHealth);
        }
        PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
    }

    public void ApplyUpgradeBonus(int bonusHp)
    {
        bonusMaxHealth = bonusHp;
        RefreshSocketHealthBonus(suppressHealthReset: true);
    }

    // ─── Augment HP bonus ────────────────────────────────────────────────────
    private int augmentBonusHp = 0;

    public void ApplyAugmentBonus(int bonusHp)
    {
        augmentBonusHp = bonusHp;
        RefreshSocketHealthBonus(suppressHealthReset: true);
        if (currentHealth > maxHealth)
        {
            currentHealth = maxHealth;
            RunPreservedCurrentHealth = currentHealth;
            PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// Hy sinh lượng máu cố định khi AugmentManager đã trừ trực tiếp vào augBonusHp.
    /// Giữ nguyên vết trừ máu và bảo lưu chính xác qua mọi cảnh (RunPreservedCurrentHealth).
    /// </summary>
    public void ApplySacrificeHealth(int sacrificeAmount, string augmentName)
    {
        if (isDead) return;

        // Trừ trực tiếp máu hiện tại (giữ lại tối thiểu 1 HP)
        currentHealth = Mathf.Clamp(currentHealth - sacrificeAmount, 1, maxHealth);
        RunPreservedCurrentHealth = currentHealth;
        PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
        PlayerPrefs.Save();

        // Hiển thị số trừ máu đỏ thẫm bay lên
        DamagePopup.CreateText(transform.position + Vector3.up * 1.2f, $"-{sacrificeAmount} HP [{augmentName.ToUpper()}]", new Color(1f, 0.15f, 0.15f));

        // Hiệu ứng chớp đỏ thân thể & Rung màn hình
        if (spriteRenderer != null)
        {
            StartCoroutine(FlashColorRoutine(new Color(1f, 0.1f, 0.1f, 0.95f)));
        }
        FindAnyObjectByType<CameraFollow>()?.Shake(0.35f, 0.25f);
        SoundManager.EnsureInstance()?.PlayPlayerHurt();

        Debug.Log($"<color=red>[HEALTH SACRIFICE]</color> Đã hy sinh -{sacrificeAmount} HP do {augmentName}! Sinh lực hiện tại: {currentHealth}/{maxHealth} HP (Đã lưu RunPreserved)");
    }

    /// <summary>
    /// Hy sinh máu thực sự khi chọn Lõi Nâng Cấp (Khế Ước Quỷ Dữ -15%, Bóng Ma Cuồng Nộ -25%).
    /// Áp dụng ngay lập tức cho cả Max HP và Current HP, bất kể ở đầu game hay giữa trận!
    /// Hiển thị popup số đỏ giật máu, chớp đỏ cơ thể, rung màn hình và cập nhật thanh máu.
    /// </summary>
    public void ApplySacrificeHealth(float percent, string augmentName)
    {
        if (isDead) return;

        // Tính lượng máu hy sinh dựa trên maxHealth trước khi trừ (tối thiểu 15 HP để đầu game 110 HP vẫn trừ rõ rệt)
        int sacrificeAmount = Mathf.Max(15, Mathf.RoundToInt(maxHealth * percent));

        // Trừ vào augmentBonusHp để giới hạn Max HP vĩnh viễn trong run
        augmentBonusHp -= sacrificeAmount;
        RefreshSocketHealthBonus(suppressHealthReset: true);

        // Trừ trực tiếp máu hiện tại (giữ lại tối thiểu 1 HP)
        currentHealth = Mathf.Clamp(currentHealth - sacrificeAmount, 1, maxHealth);
        RunPreservedCurrentHealth = currentHealth;
        PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
        PlayerPrefs.Save();

        // Hiển thị số trừ máu đỏ thẫm bay lên
        DamagePopup.CreateText(transform.position + Vector3.up * 1.2f, $"-{sacrificeAmount} HP [{augmentName.ToUpper()}]", new Color(1f, 0.15f, 0.15f));

        // Hiệu ứng chớp đỏ thân thể & Rung màn hình
        if (spriteRenderer != null)
        {
            StartCoroutine(FlashColorRoutine(new Color(1f, 0.1f, 0.1f, 0.95f)));
        }
        FindAnyObjectByType<CameraFollow>()?.Shake(0.35f, 0.25f);
        SoundManager.EnsureInstance()?.PlayPlayerHurt();

// HealthBarUI tự động cập nhật trong Update()

        Debug.Log($"<color=red>[HEALTH SACRIFICE]</color> Đã hy sinh -{sacrificeAmount} HP do {augmentName}! Sinh lực hiện tại: {currentHealth}/{maxHealth} HP");
    }

    /// <summary>Hồi HP trực tiếp (không vượt quá maxHealth). Dùng cho SoulHarvest / Regen.</summary>
    /// <summary>
    /// Rút máu nguyền rủa từ Lõi Hai Mặt Đánh Đổi (Blood Tithe Blade: 1% HP/s).
    /// Không bao giờ giết người chơi trực tiếp (giữ lại tối thiểu 1 HP).
    /// </summary>
    public void ApplyCurseDrain(int amount)
    {
        if (isDead || amount <= 0) return;

        int remainingDrain = amount;

        // 1. UU TIEN TRU VAO LOP MAU AO (VIRTUAL HEALTH) TRUOC!
        if (isVirtualHealthActive && currentVirtualHealth > 0)
        {
            int vLoss = Mathf.Min(remainingDrain, currentVirtualHealth);
            currentVirtualHealth -= vLoss;
            remainingDrain -= vLoss;
            if (currentVirtualHealth <= 0)
            {
                isVirtualHealthActive = false;
            }
            DamagePopup.CreateText(transform.position + Vector3.up * 0.6f, $"-{vLoss}", new Color(1f, 0.85f, 0.25f));
        }

        // 2. KHI HET MAU AO MOI TRU TIEP VAO MAU THAT (GOC) (toi thieu 1 HP)
        if (remainingDrain > 0 && currentHealth > 1)
        {
            int loss = Mathf.Min(remainingDrain, currentHealth - 1);
            currentHealth -= loss;
            PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
            DamagePopup.CreateText(transform.position + Vector3.up * 0.5f, $"-{loss}", new Color(0.95f, 0.20f, 0.20f));
            if (spriteRenderer != null)
            {
                StartCoroutine(FlashColorRoutine(new Color(0.9f, 0.2f, 0.2f, 0.8f)));
            }
        }
    }

    public void HealDirect(int amount)
    {
        if (isDead || amount <= 0) return;
        if (GrievousWoundsDebuff.HasDebuff(gameObject))
        {
            amount = Mathf.Max(1, Mathf.RoundToInt(amount * GrievousWoundsDebuff.GetHealingMultiplier(gameObject)));
        }
        currentHealth = Mathf.Min(currentHealth + amount, maxHealth);
        PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
    }

    /// <summary>
    /// Chỉ dùng cho Chế Độ Sinh Tồn (Boss Laser): phá hủy một tỷ lệ % (ví dụ 0.5f = 50%) toàn bộ Giáp Ảo của Player.
    /// </summary>
    public int ShatterVirtualShieldPercent(float percent)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene() || isDead || percent <= 0f) return 0;
        float ratio = Mathf.Clamp01(percent);
        int totalLost = 0;

        if (player1WhiteShield > 0)
        {
            int loss = Mathf.Max(1, Mathf.RoundToInt(player1WhiteShield * ratio));
            player1WhiteShield = Mathf.Max(0, player1WhiteShield - loss);
            PlayerPrefs.SetInt("Saved_CurrentShield", player1WhiteShield);
            totalLost += loss;
        }
        if (isVirtualHealthActive && currentVirtualHealth > 0)
        {
            int loss = Mathf.Max(1, Mathf.RoundToInt(currentVirtualHealth * ratio));
            currentVirtualHealth = Mathf.Max(0, currentVirtualHealth - loss);
            if (currentVirtualHealth <= 0) isVirtualHealthActive = false;
            totalLost += loss;
        }

        if (totalLost > 0 && spriteRenderer != null)
        {
            StartCoroutine(FlashColorRoutine(new Color(0.35f, 0.90f, 1f, 0.85f)));
        }
        return totalLost;
    }

    /// <summary>
    /// Chỉ dùng cho Chế Độ Sinh Tồn: Rơi xuống hố vực thẳm do Boss gỡ địa hình -> tử trận ngay lập tức bất kể còn bao nhiêu HP hay Giáp Ảo!
    /// </summary>
    public void KillInstantByAbyss()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene() || isDead) return;
        isInvulnerable = false;
        Die();
    }

    /// <summary>
    /// Chỉ dùng cho Chế Độ Sinh Tồn (Sét Đánh Trong Mưa): gây Sát Thương Chuẩn bỏ qua 100% mọi loại giáp, khiên ảo & miễn thương!
    /// </summary>
    public void TakeTrueDamageIgnoreAll(int damage)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene() || isDead || damage <= 0) return;

        currentHealth = Mathf.Max(0, currentHealth - damage);
        RunPreservedCurrentHealth = currentHealth;
        PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);

        if (spriteRenderer != null)
        {
            StartCoroutine(FlashColorRoutine(new Color(0.55f, 0.90f, 1f, 0.95f)));
        }

        DamagePopup.CreateText(transform.position + new Vector3(0f, 1.45f, 0f),
            LocalizationManager.T($"SÉT ĐÁNH -{damage}!", $"LIGHTNING -{damage}!"),
            new Color(0.50f, 0.95f, 1f));

        if (currentHealth <= 0)
        {
            isInvulnerable = false;
            Die();
        }
    }


    private SpriteRenderer spriteRenderer;
    private Color originalColor;
    private bool isDead = false;
    public bool IsDead => isDead || currentHealth <= 0;
    public bool isInvulnerable = false;

    public static PlayerHealth Instance { get; private set; }
    public static bool IsPlayerDead => Instance != null && Instance.IsDead;

    public static Vector3 LastDeathPosition { get; private set; }
    public static string LastDeathScene { get; private set; }

    private const string PREF_RUN_PRESERVED_HEALTH = "RUN_PRESERVED_CURRENT_HEALTH";

    /// <summary>
    /// Lưu giữ chính xác lượng máu khi chuyển qua Map mới (chuẩn phong cách Shape of Dream / Roguelike).
    /// Được lưu vào PlayerPrefs để chống mất mát qua Scene Load hoặc Domain Reload.
    /// </summary>
    public static int RunPreservedCurrentHealth
    {
        get => PlayerPrefs.GetInt(PREF_RUN_PRESERVED_HEALTH, -1);
        set
        {
            if (value <= 0)
            {
                PlayerPrefs.DeleteKey(PREF_RUN_PRESERVED_HEALTH);
            }
            else
            {
                PlayerPrefs.SetInt(PREF_RUN_PRESERVED_HEALTH, value);
            }
            PlayerPrefs.Save();
        }
    }

    public static void ResetRunPreservedHealth()
    {
        PlayerPrefs.DeleteKey(PREF_RUN_PRESERVED_HEALTH);
        PlayerPrefs.DeleteKey("Saved_P1_WhiteShield");
        PlayerPrefs.DeleteKey("Saved_VirtualHealth");
        PlayerPrefs.DeleteKey("Saved_VirtualHealthTimer");
        PlayerPrefs.DeleteKey("Saved_CurrentShield");
        PlayerPrefs.DeleteKey("Saved_ShieldTimer");
        PlayerPrefs.Save();
    }

    private bool isSceneInitializing = true;
    private float invulSafetyTimer = 0f;

    void OnEnable()
    {
        isInvulnerable = false;
        invulSafetyTimer = 0f;
    }

    void Awake()
    {
        Instance = this;
        isInvulnerable = false;
        invulSafetyTimer = 0f;

        // Tự động nạp máu khởi điểm chuẩn theo đúng Anh Hùng đã chọn (Titan: 200, Azure/Dune: 110, Ronin: 95, Vael: 100)
        var charMgr = CharacterManager.EnsureInstance();
        var charData = charMgr != null ? charMgr.GetSelectedCharacter() : null;
        if (charData != null && charData.baseHealth > 0)
        {
            baseMaxHealth = charData.baseHealth;
        }
        else
        {
            baseMaxHealth = maxHealth;
        }

        isSceneInitializing = true;

        RefreshSocketHealthBonus(suppressHealthReset: true);

        string activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

        // Nếu có lượng máu được bảo lưu từ map/vòng trước đó (RunPreservedCurrentHealth > 0)
        int preserved = RunPreservedCurrentHealth;
        if (preserved > 0)
        {
            currentHealth = Mathf.Clamp(preserved, 1, maxHealth);
            // Khôi phục Giáp Ảo Vĩnh Viễn của Player 1 từ map trước
            player1WhiteShield = PlayerPrefs.GetInt("Saved_P1_WhiteShield", 0);
            Debug.Log($"<color=cyan>[HP PRESERVED]</color> Sang map mới tại {activeScene}: Bảo lưu chính xác {currentHealth}/{maxHealth} HP, Giáp Ảo P1: +{player1WhiteShield}!");
        }
        else
        {
            // Bắt đầu một Run mới từ đầu (chưa qua màn nào): Hồi đầy 100% sinh lực chuẩn theo tướng đã chọn
            currentHealth = maxHealth;
            player1WhiteShield = 0;
            currentVirtualHealth = 0;
            isVirtualHealthActive = false;
            PlayerPrefs.DeleteKey("Saved_P1_WhiteShield");
            PlayerPrefs.DeleteKey("Saved_VirtualHealth");
            Debug.Log($"<color=green>[HP INIT]</color> Bắt đầu run mới tại {activeScene}: Sinh lực khởi đầu 100% ({maxHealth}/{maxHealth} HP cho {charData?.nameVN ?? "Hero"})!");
        }
        PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);

        spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer != null) originalColor = spriteRenderer.color;

        // Auto-load death sprites from Resources/Player/player_death if not set
        if (deathSprites == null || deathSprites.Length == 0)
        {
            deathSprites = Resources.LoadAll<Sprite>("Player/player_death");
        }
    }

    IEnumerator Start()
    {
        // Chờ các hệ thống khác (PlayerUpgradeManager, AugmentManager, CharacterManager) hoàn tất nạp chỉ số
        yield return null;
        yield return null;
        yield return new WaitForEndOfFrame();

        isInvulnerable = false;

        int preserved = RunPreservedCurrentHealth;
        if (preserved > 0)
        {
            currentHealth = Mathf.Clamp(preserved, 1, maxHealth);
            PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);

            // Khôi phục Giáp Ảo Vĩnh Viễn của Player 1 được bảo lưu từ map trước
            int savedP1Shield = PlayerPrefs.GetInt("Saved_P1_WhiteShield", 0);
            if (savedP1Shield > 0)
            {
                player1WhiteShield = savedP1Shield;
                Debug.Log($"<color=cyan>[SHIELD RESTORED]</color> Giữ nguyên thành công +{player1WhiteShield} Giáp Ảo Player 1 qua map mới!");
            }

            // Khôi phục Máu Ảo từ Lõi nếu còn thời hạn
            int savedVHealth = PlayerPrefs.GetInt("Saved_VirtualHealth", 0);
            float savedVTimer = PlayerPrefs.GetFloat("Saved_VirtualHealthTimer", 0f);
            if (savedVHealth > 0 && savedVTimer > 0f)
            {
                currentVirtualHealth = savedVHealth;
                virtualHealthTimer = savedVTimer;
                isVirtualHealthActive = true;
            }
            Debug.Log($"<color=cyan>[HP LOCKED]</color> Hoàn tất khởi tạo map: Máu giữ nguyên chuẩn xác {currentHealth}/{maxHealth} HP!");
        }
        else
        {
            // Bắt đầu một Run mới: Luôn đảm bảo nhân vật đầy 100% sinh lực theo đúng tướng đã chọn sau khi nạp đủ nâng cấp
            currentHealth = maxHealth;
            player1WhiteShield = 0;
            currentVirtualHealth = 0;
            isVirtualHealthActive = false;
            PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
            PlayerPrefs.DeleteKey("Saved_P1_WhiteShield");
            PlayerPrefs.DeleteKey("Saved_VirtualHealth");
            PlayerPrefs.DeleteKey("Saved_VirtualHealthTimer");
            Debug.Log($"<color=green>[HP FULL]</color> Khởi đầu trận mới: Sinh lực đầy bình 100% ({currentHealth}/{maxHealth} HP)!");
        }

        isSceneInitializing = false;
    }

    void OnDestroy()
    {
        // Khi scene unload, nếu nhân vật còn sống thì tự động bảo lưu lượng HP và Giáp Ảo hiện tại sang scene tiếp theo
        if (!isDead && currentHealth > 0)
        {
            RunPreservedCurrentHealth = currentHealth;
            if (player1WhiteShield > 0)
            {
                PlayerPrefs.SetInt("Saved_P1_WhiteShield", player1WhiteShield);
            }
            else
            {
                PlayerPrefs.DeleteKey("Saved_P1_WhiteShield");
            }

            if (isVirtualHealthActive && currentVirtualHealth > 0 && virtualHealthTimer > 0f)
            {
                PlayerPrefs.SetInt("Saved_VirtualHealth", currentVirtualHealth);
                PlayerPrefs.SetFloat("Saved_VirtualHealthTimer", virtualHealthTimer);
            }
            else
            {
                PlayerPrefs.DeleteKey("Saved_VirtualHealth");
                PlayerPrefs.DeleteKey("Saved_VirtualHealthTimer");
            }
            PlayerPrefs.Save();
        }
    }

    public void RefreshSocketHealthBonus(bool suppressHealthReset = false)
    {
        EquipmentSocketManager.GetActiveEquippedSocketBonus(out _, out int sockHp, out _, out _, out _, out _, out socketHpRegen);
        var upgradeMgr = PlayerUpgradeManager.EnsureInstance();
        string curHero = CharacterManager.EnsureInstance()?.GetSelectedCharacterId() ?? "";
        int upHp = upgradeMgr != null ? upgradeMgr.GetHealthBonus(curHero) : 0;
        ArmorShopUI.GetEquippedArmorBonus(out int armorHp, out float _, out float _);

        int weaponHp = 0;
        string equippedWpnId = PlayerPrefs.GetString("Equipped_Weapon_Id", "");
        if (!string.IsNullOrEmpty(equippedWpnId))
        {
            var def = InventoryItemDatabase.GetItem(equippedWpnId);
            if (def != null && def.hpBonus > 0)
            {
                weaponHp = def.hpBonus;
            }
        }

        HeroCostumeManager.GetEquippedCostumeBonus(CharacterManager.EnsureInstance()?.GetSelectedCharacterId() ?? "", out int costumeHp, out _, out _, out _);

        int oldMax = maxHealth;
        maxHealth = baseMaxHealth + upHp + armorHp + weaponHp + sockHp + costumeHp + augmentBonusHp + SanctuaryTalentManager.GetBonusHealth();

        // 1. Nếu đang trong giai đoạn khởi tạo map mới:
        if (isSceneInitializing)
        {
            if (RunPreservedCurrentHealth > 0)
            {
                currentHealth = Mathf.Clamp(RunPreservedCurrentHealth, 1, maxHealth);
            }
            else
            {
                // Bắt đầu trận mới: Đầy bình 100% sinh lực của tướng đã chọn
                currentHealth = maxHealth;
            }
            return;
        }

        // 2. Nếu không phải khởi tạo map:
        if (maxHealth > oldMax && oldMax > 0 && !isSceneInitializing)
        {
            int deltaHp = maxHealth - oldMax;
            currentHealth += deltaHp;
            Debug.Log($"<color=green>[MAX HP INCREASE]</color> Giới hạn máu tăng +{deltaHp} HP ({oldMax} -> {maxHealth}). Lập tức cộng ngay +{deltaHp} HP vào sinh lực hiện tại: {currentHealth}/{maxHealth}!");
        }

        if (!suppressHealthReset)
        {
            if (currentHealth > maxHealth || currentHealth <= 0)
            {
                currentHealth = maxHealth;
            }
        }
        else
        {
            if (currentHealth > maxHealth)
            {
                currentHealth = maxHealth;
            }
        }

        if (!isDead)
        {
            currentHealth = Mathf.Clamp(currentHealth, 1, maxHealth);
            PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
        }
    }

    private float socketHpRegen = 0f;
    private float regenTimer = 0f;

    [Header("Player 1 Exclusive White Shield (Giáp Ảo Vĩnh Viễn Không Giới Hạn)")]
    private int player1WhiteShield = 0;
    public int Player1WhiteShield => player1WhiteShield;
    public int CurrentShield => player1WhiteShield;
    public int GetShield() => player1WhiteShield;
    public bool IsShieldActive() => player1WhiteShield > 0;

    /// <summary>
    /// Giáp Ảo màu trắng (White Shield) ĐỘC QUYỀN RIÊNG CHO PLAYER 1 (Vaelstrider):
    /// Cứ mỗi 3 đòn đánh trúng kẻ địch tích lũy vĩnh viễn 200% sát thương gây ra thành Giáp Ảo.
    /// Không giới hạn trần (No Limit), tồn tại vĩnh viễn, bảo lưu qua các map mới.
    /// </summary>
    public void AddPlayer1WhiteShield(int amount)
    {
        if (amount <= 0 || isDead) return;

        player1WhiteShield += amount;
        PlayerPrefs.SetInt("Saved_P1_WhiteShield", player1WhiteShield);
        PlayerPrefs.Save();
    }

    /// <summary>
    /// Giữ tương thích ngược cho các lời gọi AddShield cũ (chỉ cộng vào Player 1 White Shield)
    /// </summary>
    public void AddShield(int amount, bool isPermanent = true, float duration = 0f)
    {
        AddPlayer1WhiteShield(amount);
    }

    /// <summary>
    /// Phá hủy toàn bộ Giáp Ảo (White Shield) và Máu Ảo (Virtual Health) của Player về 0.
    /// Kích hoạt bởi kỹ năng Trảm Phá Khiên của Boss ở Phase 2 chế độ Siêu Khó (Nightmare).
    /// </summary>
    public void WipeAllVirtualShields()
    {
        if (isDead) return;
        player1WhiteShield = 0;
        currentVirtualHealth = 0;
        isVirtualHealthActive = false;
        virtualHealthTimer = 0f;
        PlayerPrefs.SetInt("Saved_P1_WhiteShield", 0);
        PlayerPrefs.SetInt("Saved_VirtualHealth", 0);
        PlayerPrefs.Save();
    }

    [Header("Virtual Health / Máu Ảo Từ Lõi Nâng Cấp (Augments / Overheal)")]
    private int currentVirtualHealth = 0;
    private int maxVirtualHealth = 0;
    private float virtualHealthDuration = 15f;
    private float virtualHealthTimer = 0f;
    private bool isVirtualHealthActive = false;

    public int CurrentVirtualHealth => (isVirtualHealthActive && currentVirtualHealth > 0) ? currentVirtualHealth : 0;
    public int GetVirtualHealth() => (isVirtualHealthActive && currentVirtualHealth > 0) ? currentVirtualHealth : 0;
    public bool IsVirtualHealthActive() => isVirtualHealthActive && currentVirtualHealth > 0;

    /// <summary>
    /// Máu Ảo (Virtual Health): Cơ chế độc lập từ các Lõi Nâng Cấp (như Huyết Thần Tế Lễ BloodGodTribute).
    /// </summary>
    public void AddVirtualHealth(int amount, float duration = 25f, bool fillMissingBaseHpFirst = false)
    {
        if (amount <= 0 || isDead) return;

        // Chuẩn nguyên tắc Overheal: Máu gốc chưa đầy thì ưu tiên hồi phục lấp đầy bình máu gốc trước nếu fillMissingBaseHpFirst = true
        if (fillMissingBaseHpFirst && currentHealth < maxHealth)
        {
            int missing = maxHealth - currentHealth;
            int healToFill = Mathf.Min(missing, amount);
            Heal(healToFill);
            amount -= healToFill;
            if (amount <= 0) return; // Toàn bộ lượng máu đã được dùng để lấp đầy máu gốc
        }

        int maxCap = Mathf.RoundToInt(maxHealth * 1.5f);
        if (isVirtualHealthActive && currentVirtualHealth > 0)
        {
            currentVirtualHealth = Mathf.Min(maxCap, currentVirtualHealth + amount);
            maxVirtualHealth = Mathf.Max(maxVirtualHealth, currentVirtualHealth);
        }
        else
        {
            currentVirtualHealth = Mathf.Min(maxCap, amount);
            maxVirtualHealth = currentVirtualHealth;
        }
        virtualHealthDuration = duration;
        virtualHealthTimer = duration;
        isVirtualHealthActive = true;

        PlayerPrefs.SetInt("Saved_VirtualHealth", currentVirtualHealth);
        PlayerPrefs.SetFloat("Saved_VirtualHealthTimer", virtualHealthTimer);
        PlayerPrefs.Save();

        SoundManager.EnsureInstance()?.PlayHitImpact();
    }

    public int ConsumeHealthPercent(float percent)
    {
        if (isDead || percent <= 0f) return 0;
        int cost = Mathf.Max(1, Mathf.RoundToInt(maxHealth * percent));
        return ConsumeHealth(cost);
    }

    public int ConsumeHealth(int amount)
    {
        if (isDead || amount <= 0) return 0;

        int remainingCost = amount;
        int virtualDeducted = 0;

        // 1. ƯU TIÊN TRỪ VÀO LỚP MÁU ẢO (VIRTUAL HEALTH) TRƯỚC
        if (isVirtualHealthActive && currentVirtualHealth > 0)
        {
            if (currentVirtualHealth >= remainingCost)
            {
                currentVirtualHealth -= remainingCost;
                virtualDeducted = remainingCost;
                remainingCost = 0;
                if (currentVirtualHealth <= 0)
                {
                    isVirtualHealthActive = false;
                }
            }
            else
            {
                virtualDeducted = currentVirtualHealth;
                remainingCost -= currentVirtualHealth;
                currentVirtualHealth = 0;
                isVirtualHealthActive = false;
            }

            DamagePopup.CreateText(transform.position + Vector3.up * 0.6f, $"-{virtualDeducted}", new Color(1f, 0.80f, 0.25f));
        }

        // 2. NẾU MÁU ẢO KHÔNG ĐỦ THÌ MỚI TRỪ VÀO MÁU GỐC (GIỮ LẠI TỐI THIỂU 1 HP)
        int realHpDeducted = 0;
        if (remainingCost > 0)
        {
            int spendable = Mathf.Max(0, currentHealth - 1);
            realHpDeducted = Mathf.Min(remainingCost, spendable);
            if (realHpDeducted > 0)
            {
                currentHealth -= realHpDeducted;
                PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
                PlayerPrefs.Save();
                DamagePopup.CreateText(transform.position + Vector3.up * 0.75f, $"-{realHpDeducted}", new Color(1f, 0.25f, 0.25f));
                if (spriteRenderer != null)
                {
                    StartCoroutine(FlashColorRoutine(new Color(1f, 0.2f, 0.2f)));
                }
            }
        }

        return virtualDeducted + realHpDeducted;
    }

    public int GetMaxVirtualHealth() => maxVirtualHealth;
    public float GetVirtualHealthTimer() => virtualHealthTimer;
    public float GetVirtualHealthDuration() => virtualHealthDuration;
    public bool IsVirtualHealthExpiringSoon() => isVirtualHealthActive && !float.IsPositiveInfinity(virtualHealthTimer) && virtualHealthTimer <= 3.5f;

    public static bool IsAnyShopOrModalOpen()
    {
        if (LevelUpChoiceUI.IsShowing) return true;
        if (WanderingShopUI.Instance != null && WanderingShopUI.Instance.IsOpen()) return true;
        if (ArmorShopUI.Instance != null && ArmorShopUI.Instance.IsOpen()) return true;
        if (ShrineUpgradeUI.Instance != null && ShrineUpgradeUI.Instance.IsOpen()) return true;
        if (InGameInventoryUI.Instance != null && InGameInventoryUI.Instance.IsOpen()) return true;
        if (CharacterStatsUI.Instance != null && CharacterStatsUI.Instance.IsOpen()) return true;
        if (ChestLootPopupUI.Instance != null && ChestLootPopupUI.Instance.IsOpen) return true;
        if (PortalConfirmationPopupUI.Instance != null && PortalConfirmationPopupUI.Instance.IsOpen) return true;
        if (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) return true;
        return false;
    }

    void Update()
    {
        // 0. Invulnerable Safety Watchdog: Tránh kẹt trạng thái bất tử nếu coroutine bị ngắt hoặc load scene
        if (isInvulnerable && !BossIntroCutsceneUI.IsCutsceneActive && !LevelUpChoiceUI.IsShowing && !IsAnyShopOrModalOpen() && Time.timeScale > 0f)
        {
            invulSafetyTimer += Time.deltaTime;
            if (invulSafetyTimer >= 2.0f)
            {
                isInvulnerable = false;
                invulSafetyTimer = 0f;
            }
        }
        else
        {
            invulSafetyTimer = 0f;
        }

        // 1. Đếm thời gian duy trì Lớp Máu Ảo từ Lõi Nâng Cấp
        if (isVirtualHealthActive && !float.IsPositiveInfinity(virtualHealthTimer))
        {
            virtualHealthTimer -= Time.deltaTime;
            if (virtualHealthTimer <= 0f)
            {
                isVirtualHealthActive = false;
                currentVirtualHealth = 0;
                maxVirtualHealth = 0;
            }
        }

        // 2. Hồi phục HP theo ngọc khảm
        if (socketHpRegen > 0f && !isDead && currentHealth < maxHealth)
        {
            regenTimer += Time.deltaTime;
            if (regenTimer >= 1.0f)
            {
                regenTimer = 0f;
                Heal(Mathf.RoundToInt(socketHpRegen));
            }
        }
    }

    public void TakeDamage(int damage)
    {
        if (isDead || isInvulnerable || BossIntroCutsceneUI.IsCutsceneActive) return;

        // Tuyệt đối miễn nhiễm mọi sát thương khi đang chọn Lõi Nâng Cấp, mở Shop NPC hoặc khi trò chơi đang Tạm dừng
        if (LevelUpChoiceUI.IsShowing || Time.timeScale <= 0f || IsAnyShopOrModalOpen()) return;

        // Kiểm tra Né Hoàn Hảo (Universal Perfect Evade) khi đang Dash của tất cả các Tướng
        var pc = GetComponent<PlayerController>();
        if (pc != null && pc.IsDashing())
        {
            var pCombat = GetComponent<PlayerCombat>();
            if (pCombat != null && pCombat.IsRadiantRiposteDashing)
            {
                pCombat.OnRadiantRiposteTriggered();
            }
            CombatJuiceManager.EnsureInstance()?.TriggerPerfectEvade(transform.position, pc.GetFacingDirection());
            return; // Miễn nhiễm 100% sát thương, kích hoạt Bullet Time và cường hóa đòn đánh tiếp theo!
        }

        // Kiểm tra Thánh Thuẫn Phản Đòn khi Dash của Hiệp Sĩ Vaelstrider
        var playerCombat = GetComponent<PlayerCombat>();
        if (playerCombat != null && playerCombat.IsRadiantRiposteDashing)
        {
            playerCombat.OnRadiantRiposteTriggered();
            return; // Đỡ đòn hoàn hảo và miễn nhiễm sát thương!
        }

        // Kiểm tra Thế thủ Đỡ đòn (Parry Stance) của Hiệp sĩ Vaelstrider (Giảm 20% sát thương nhận vào)
        if (playerCombat != null && playerCombat.IsParrying)
        {
            playerCombat.OnParryIncomingHit();
            damage = Mathf.Max(1, Mathf.RoundToInt(damage * 0.80f)); // Chặn 20% sát thương nhận vào (nhận 80%)
        }

        // Kiểm tra Thế thủ Gồng Địa Chấn của Titan Berserker
        var titan = GetComponent<TitanBerserkerSkill>();
        if (titan != null && titan.IsChargingEarthshaker)
        {
            return; // Bất tử trong suốt thời gian gồng búa!
        }

        // Kiểm tra Khiên Hộ Thể Tinh Tú của Celestial Mage (Giảm 60% sát thương)
        var mage = GetComponent<CelestialMageSkill>();
        if (mage != null && mage.IsChargingBarrier)
        {
            damage = Mathf.Max(1, Mathf.RoundToInt(damage * (1f - mage.barrierDamageReduction)));
        }

        // Kiểm tra Giáp Lặn Thâm Hải & Khiên Bong Bóng Nước của Hải Thần Cơ Giáp (Abyssal Mech)
        var mech = GetComponent<AbyssalMechSkill>();
        if (mech != null && mech.enabled)
        {
            float red = mech.innateDamageReduction + (mech.HasBubbleShield ? 0.32f : 0f);
            if (mech.IsChargingVortex) red += 0.40f; // Giảm thêm 40% sát thương khi đang cắm neo gồng bọt nước
            damage = Mathf.Max(1, Mathf.RoundToInt(damage * (1f - Mathf.Clamp(red, 0f, 0.85f))));
            mech.PlayHurtVisual();
        }

        // Giảm sát thương theo Giáp căn bản của Tướng + Trang bị đang mặc + Khảm ngọc + Trang phục + Lõi Nâng Cấp (No limit, tính theo công thức giảm sát thương thực: Reduction = Def / (Def + 100))
        string curCharId = CharacterManager.EnsureInstance()?.GetSelectedCharacterId() ?? "";
        var cData = CharacterManager.EnsureInstance()?.GetCharacter(curCharId);
        int baseDef = cData != null ? cData.baseDefense : 20;
        ArmorShopUI.GetEquippedArmorBonus(out int _, out float armorDef, out float _);
        if (armorDef > 0f && armorDef <= 1f) armorDef *= 100f; // Chuẩn hóa nếu trả về dạng số thập phân (vd: 0.08 -> 8%)
        EquipmentSocketManager.GetActiveEquippedSocketBonus(out _, out _, out int sockDef, out _, out _, out _, out _);
        HeroCostumeManager.GetEquippedCostumeBonus(curCharId, out _, out _, out float costumeDef, out _);
        int augDef = AugmentManager.Instance != null ? AugmentManager.Instance.GetAugDef() : 0;
        float totalDef = Mathf.Max(0f, baseDef + armorDef + sockDef + costumeDef + augDef);
        if (totalDef > 0)
        {
            float reductionPercent = totalDef / (totalDef + 80f);
            // Đảm bảo giáp luôn có tác dụng giảm sát thương thực tế (không bị làm tròn về 0 ở cấp thấp)
            int mitigated = Mathf.Max(1, Mathf.RoundToInt(damage * reductionPercent));
            damage = Mathf.Max(1, damage - mitigated);
        }

        // Lõi Bản Thể Thủy Tinh (GlassCannonTitan): Nhận thêm +30% Sát thương từ kẻ địch
        if (AugmentManager.Instance != null && AugmentManager.Instance.HasAugment(AugmentDatabase.AugmentType.GlassCannonTitan))
        {
            damage = Mathf.RoundToInt(damage * 1.30f);
        }

        // Thiên Phú Thánh Điện - Ý Chí Kiên Định (Iron Will): Giảm thêm % sát thương nhận vào
        float talentDmgReduct = SanctuaryTalentManager.GetDamageReductionPercent();
        if (talentDmgReduct > 0f)
        {
            damage = Mathf.Max(1, Mathf.RoundToInt(damage * (1f - talentDmgReduct)));
        }

        // Kiểm tra Lõi Thánh Khiên Hộ Mệnh (Divine Aegis) & Bất Diệt Cuồng Vương (Undying Sovereign)
        var augMgr = AugmentManager.EnsureInstance();
        if (augMgr != null)
        {
            augMgr.CheckDivineAegis(this);
            if (augMgr.CheckUndyingSovereign(this, ref damage))
            {
                return;
            }
        }

        // 1. Kiểm tra và hấp thụ sát thương bằng Lớp Giáp Hộ Thân Nội Năng (Energy System Shield) TRƯỚC TIÊN theo yêu cầu
        var energySys = GetComponent<PlayerEnergySystem>() 
            ?? GetComponentInParent<PlayerEnergySystem>() 
            ?? GetComponentInChildren<PlayerEnergySystem>() 
            ?? PlayerEnergySystem.Instance;
        if (energySys != null && energySys.IsShieldActive())
        {
            int prevDmg = damage;
            damage = energySys.AbsorbDamage(damage);
            int shieldAbsorbed = prevDmg - Mathf.Max(0, damage);
            if (shieldAbsorbed > 0)
            {
                // Hiển thị số trừ khiên nội năng màu vàng hổ phách rực rỡ
                DamagePopup.CreateText(transform.position + Vector3.up * 0.9f, $"-{shieldAbsorbed}", new Color(1f, 0.85f, 0.2f));
                FindAnyObjectByType<CameraFollow>()?.Shake(0.08f, 0.1f);
            }

            if (damage <= 0)
            {
                // Giáp nội năng đã chặn toàn bộ đòn đánh!
                return;
            }
        }

        // 2. Kiểm tra và trừ vào Giáp Ảo Màu Trắng (Player 1 White Shield) kế tiếp nếu còn sát thương
        if (player1WhiteShield > 0)
        {
            int whiteAbsorbed = Mathf.Min(damage, player1WhiteShield);
            player1WhiteShield -= whiteAbsorbed;
            damage -= whiteAbsorbed;

            PlayerPrefs.SetInt("Saved_P1_WhiteShield", player1WhiteShield);
            PlayerPrefs.Save();

            if (whiteAbsorbed > 0)
            {
                // Hiển thị số trừ giáp ảo màu trắng bạc nổi bật chuẩn phong cách MOBA
                DamagePopup.CreateText(transform.position + Vector3.up * 0.75f, $"-{whiteAbsorbed}", Color.white);
                SoundManager.EnsureInstance()?.PlayHitImpact();
                FindAnyObjectByType<CameraFollow>()?.Shake(0.08f, 0.1f);
            }

            if (damage <= 0)
            {
                return; // Đã hấp thụ toàn bộ đòn đánh bằng Giáp Ảo!
            }
        }

        // 3. Kiểm tra và trừ vào Lớp Máu Ảo Từ Lõi Nâng Cấp (Virtual Health) nếu còn sát thương
        if (isVirtualHealthActive && currentVirtualHealth > 0)
        {
            int vAbsorbed = Mathf.Min(damage, currentVirtualHealth);
            currentVirtualHealth -= vAbsorbed;
            damage -= vAbsorbed;
            if (currentVirtualHealth <= 0)
            {
                isVirtualHealthActive = false;
            }

            PlayerPrefs.SetInt("Saved_VirtualHealth", currentVirtualHealth);
            PlayerPrefs.Save();

            if (vAbsorbed > 0)
            {
                DamagePopup.CreateText(transform.position + Vector3.up * 0.65f, $"-{vAbsorbed}", new Color(1f, 0.85f, 0.25f));
                SoundManager.EnsureInstance()?.PlayHitImpact();
            }

            if (damage <= 0)
            {
                return; // Đã hấp thụ toàn bộ đòn đánh bằng Máu Ảo!
            }
        }

        // 2b. Kiểm tra Thế Thủ Ảo Ảnh của Sa Mạc Thích Khách (Player 5)
        var duneSkill = GetComponent<DuneAssassinSkill>();
        if (duneSkill != null && duneSkill.IsDefending)
        {
            damage = Mathf.Max(1, Mathf.RoundToInt(damage * (1f - duneSkill.defendDamageReduction)));
            duneSkill.OnDefendHitTrigger(damage);
        }

        // KHÔNG CỘNG NỘI NĂNG KHI BỊ ĐÁNH (Người chơi phải tự đánh trúng quái mới tăng nội năng)

        currentHealth = Mathf.Max(0, currentHealth - damage);
        PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
        PlayerPrefs.Save();
        SoundManager.EnsureInstance()?.PlayPlayerHurt();

        // Hiển thị số sát thương màu đỏ nảy lên trên đầu Player khi dính đòn
        DamagePopup.Create(transform.position + Vector3.up * 0.6f, damage, isCritical: false, isPlayer: true);
        Debug.Log($"<color=orange>[PLAYER HURT]</color> Bạn bị quái đánh trúng! Mất {damage} HP. Còn lại: {currentHealth}/{maxHealth}");

        // Hiệu ứng phản kích từ các Lõi Nguyên Tố khi bị quái / boss đánh trúng
        if (currentHealth > 0)
        {
            ApplyElementalAugmentHitEffects(damage);
        }

        var cam = FindAnyObjectByType<CameraFollow>();
        if (cam != null) cam.Shake(0.12f, 0.15f);

        // Kích hoạt Hurt animation trên Animator (Có Super Armor khi đang Xoay búa hoặc Tuyệt kỹ)
        var anim = GetComponent<Animator>();
        if (anim != null && anim.runtimeAnimatorController != null)
        {
            var titanComp = GetComponent<TitanBerserkerSkill>();
            var pCombat = GetComponent<PlayerCombat>();
            bool isSuperArmor = (titanComp != null && (titanComp.IsSpinning || titanComp.IsExecutingCataclysm)) || (pCombat != null && pCombat.IsParrying);
            if (!isSuperArmor)
            {
                anim.SetTrigger("HurtTrigger");
                anim.Play("Hurt", 0, 0f);
            }
        }

        var mageSkill = GetComponent<CelestialMageSkill>();
        if (mageSkill != null && mageSkill.enabled)
        {
            mageSkill.OnTakeDamageHurt();
        }

        if (spriteRenderer != null && currentHealth > 0)
        {
            StopAllCoroutines();
            StartCoroutine(FlashRedRoutine());
        }

        if (currentHealth <= 0)
        {
            Die();
        }
    }

    public bool Heal(int amount)
    {
        if (isDead || currentHealth >= maxHealth) return false;

        if (GrievousWoundsDebuff.HasDebuff(gameObject))
        {
            amount = Mathf.Max(1, Mathf.RoundToInt(amount * GrievousWoundsDebuff.GetHealingMultiplier(gameObject)));
        }

        currentHealth = Mathf.Min(currentHealth + amount, maxHealth);
        PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
        PlayerPrefs.Save();
        Debug.Log($"<color=green>[PLAYER HEAL]</color> Hoi {amount} HP! Mau hien tai: {currentHealth}/{maxHealth}");

        if (spriteRenderer != null)
        {
            StartCoroutine(FlashColorRoutine(new Color(0.3f, 1f, 0.4f)));
        }

        DamagePopup.CreateText(transform.position, $"+{amount} HP", new Color(0.2f, 1f, 0.35f));
        return true;
    }

    public bool IsFullHealth() => currentHealth >= maxHealth;

    private void ApplyElementalAugmentHitEffects(int incomingDamage)
    {
        if (AugmentManager.Instance == null) return;

        if (AugmentManager.Instance.HasAugment(AugmentDatabase.AugmentType.FlameAdaptation))
        {
            // Lõi Thích Nghi Hỏa Ngục: Phản pháo Quả Cầu Dung Nham
            Collider2D[] foes = Physics2D.OverlapCircleAll(transform.position, 6.5f);
            foreach (var f in foes)
            {
                if (f.CompareTag("Enemy") || f.CompareTag("Boss"))
                {
                    var dmg = f.GetComponent<IDamageable>();
                    dmg?.TakeDamage(140);
                    DamagePopup.Create(f.transform.position + Vector3.up * 0.5f, 140, DamageType.TrueDamage, isCritical: true);
                    break;
                }
            }
            SoundManager.EnsureInstance()?.PlaySwordSlash();
        }

        if (AugmentManager.Instance.HasAugment(AugmentDatabase.AugmentType.AcidMembrane))
        {
            // Lõi Màng Lọc Kịch Độc: Hồi phục sinh lực và kích nổ bào tử gây sát thương kẻ địch xung quanh
            Heal(Mathf.RoundToInt(maxHealth * 0.06f));
            Collider2D[] foes = Physics2D.OverlapCircleAll(transform.position, 4.8f);
            foreach (var f in foes)
            {
                if (f.CompareTag("Enemy") || f.CompareTag("Boss"))
                {
                    f.GetComponent<IDamageable>()?.TakeDamage(80);
                    DamagePopup.Create(f.transform.position + Vector3.up * 0.4f, 80, DamageType.Magic, isCritical: false);
                }
            }
        }

        if (AugmentManager.Instance.HasAugment(AugmentDatabase.AugmentType.VoidTranscendence))
        {
            // Lõi Siêu Việt Hư Không: Chuyển 25% sát thương nhận vào thành Hút Máu hồi phục
            Heal(Mathf.Max(12, Mathf.RoundToInt(incomingDamage * 0.25f)));
        }
    }

    private IEnumerator FlashRedRoutine()
    {
        spriteRenderer.color = Color.red;
        yield return new WaitForSeconds(0.1f);
        if (!isDead && spriteRenderer != null) spriteRenderer.color = originalColor;
    }

    private IEnumerator FlashColorRoutine(Color color)
    {
        spriteRenderer.color = color;
        yield return new WaitForSeconds(0.18f);
        if (!isDead && spriteRenderer != null) spriteRenderer.color = originalColor;
    }

    private void Die()
    {
        if (isDead) return;
        isDead = true;
        isInvulnerable = false;
        currentHealth = 0;
        player1WhiteShield = 0;
        currentVirtualHealth = 0;
        isVirtualHealthActive = false;
        LastDeathPosition = transform.position;
        LastDeathScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        PlayerPrefs.SetInt("Saved_CurrentHealth", maxHealth);
        ResetRunPreservedHealth();
        PlayerPrefs.Save();
        Debug.Log("<color=red>[PLAYER DIED]</color> Nhan vat guc nga! Phat animation chet...");

        StopAllCoroutines();

        // 1. Vo hieu hoa dieu khien & tan cong
        var pc = GetComponent<PlayerController>();
        if (pc != null) pc.enabled = false;

        var combat = GetComponent<PlayerCombat>();
        if (combat != null)
        {
            combat.CancelParryStance();
            combat.enabled = false;
        }

        var titan = GetComponent<TitanBerserkerSkill>();
        if (titan != null)
        {
            titan.CancelEarthshakerCharge();
            titan.StopAllCoroutines();
        }

        var ronin = GetComponent<GaleRoninSkill>();
        if (ronin != null)
        {
            ronin.CancelIaidoCharge();
            ronin.StopAllCoroutines();
        }

        var azure = GetComponent<AzureBladeSkill>();
        if (azure != null)
        {
            azure.CancelAim();
            azure.StopAllCoroutines();
        }

        if (SkillAimIndicator.Instance != null) SkillAimIndicator.Instance.Hide();
        var rangedAim = GetComponent<RangedAimIndicator>();
        if (rangedAim != null) rangedAim.Hide();
        if (RangedAimIndicator.Instance != null) RangedAimIndicator.Instance.Hide();
        if (SkillCancelZoneUI.Instance != null) SkillCancelZoneUI.Instance.Hide();

        var rb = GetComponent<Rigidbody2D>();
        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.bodyType = RigidbodyType2D.Kinematic;
        }

        // Vo hieu hoa Collider de khong con va cham nua
        var col = GetComponent<Collider2D>();
        if (col != null) col.enabled = false;

        // 2. Rung manh camera
        var cam = FindAnyObjectByType<CameraFollow>();
        if (cam != null) cam.Shake(0.35f, 0.45f);

        // 3. Giu dung goc nhan vat (khong xoay 90 do) & phat animation chet
        transform.rotation = Quaternion.identity;
        if (spriteRenderer != null)
        {
            spriteRenderer.color = Color.white;
        }

        // Tat Animator de coroutine truc tiep dieu khien tung frame chet ma khong bi ghi de
        var anim = GetComponent<Animator>();
        if (anim != null)
        {
            anim.enabled = false;
        }

        StartCoroutine(PlayKneelingDeathRoutine());
    }

    private Sprite[] GetDeathSpritesForCurrentCharacter(out bool flipX)
    {
        flipX = false;
        string curHero = CharacterManager.EnsureInstance()?.GetSelectedCharacterId() ?? "";
        curHero = curHero.ToLowerInvariant();

        if (curHero.Contains("titan") || curHero.Contains("player4") || GetComponent<TitanBerserkerSkill>() != null)
        {
            var res = Resources.LoadAll<Sprite>("Player4/Sprites/Hammer_Death");
            if (res != null && res.Length > 0)
            {
                return res.OrderByDescending(s => s.rect.y).ThenBy(s => s.rect.x).ToArray();
            }
#if UNITY_EDITOR
            var sprites = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("Assets/ART/Player4/Hammer_Death.png");
            if (sprites != null)
            {
                var list = new System.Collections.Generic.List<Sprite>();
                foreach (var o in sprites) if (o is Sprite s) list.Add(s);
                if (list.Count > 0)
                {
                    return list.OrderByDescending(s => s.rect.y).ThenBy(s => s.rect.x).ToArray();
                }
            }
#endif
            var resFallback = MainMenuManager.LoadSpritesFromPath("Assets/ART/Player4/Hammer_Death.png", 64, 64);
            if (resFallback != null && resFallback.Length > 0) return resFallback;
        }
        else if (curHero.Contains("azure") || curHero.Contains("player3") || GetComponent<AzureBladeSkill>() != null)
        {
            var anim = GetComponent<Animator>();
            float moveX = anim != null ? anim.GetFloat("MoveX") : 0f;
            float moveY = anim != null ? anim.GetFloat("MoveY") : -1f;

            var res = Resources.LoadAll<Sprite>("Player3/Sprites/Sword_Death");
            if (res == null || res.Length == 0)
            {
                res = Resources.LoadAll<Sprite>("Player3/Sword_Death");
            }
            if (res != null && res.Length >= 28)
            {
                var ordered = res.OrderByDescending(s => s.rect.y).ThenBy(s => s.rect.x).ToList();
                if (moveY > 0.35f) return ordered.Skip(3 * 7).Take(7).ToArray();
                if (moveX > 0.25f) { flipX = true; return ordered.Skip(1 * 7).Take(7).ToArray(); }
                if (moveX < -0.25f) { flipX = false; return ordered.Skip(1 * 7).Take(7).ToArray(); }
                return ordered.Skip(0 * 7).Take(7).ToArray();
            }
            else if (res != null && res.Length > 0)
            {
                return res.OrderByDescending(s => s.rect.y).ThenBy(s => s.rect.x).Take(7).ToArray();
            }
#if UNITY_EDITOR
            var sprites = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("Assets/ART/Player3/Sword_Death.png");
            if (sprites != null)
            {
                var list = new System.Collections.Generic.List<Sprite>();
                foreach (var o in sprites) if (o is Sprite s) list.Add(s);
                if (list.Count >= 28)
                {
                    var ordered = list.OrderByDescending(s => s.rect.y).ThenBy(s => s.rect.x).ToList();
                    if (moveY > 0.35f) return ordered.Skip(3 * 7).Take(7).ToArray();
                    if (moveX > 0.25f) { flipX = true; return ordered.Skip(1 * 7).Take(7).ToArray(); }
                    if (moveX < -0.25f) { flipX = false; return ordered.Skip(1 * 7).Take(7).ToArray(); }
                    return ordered.Skip(0 * 7).Take(7).ToArray();
                }
                else if (list.Count > 0)
                {
                    return list.OrderByDescending(s => s.rect.y).ThenBy(s => s.rect.x).Take(7).ToArray();
                }
            }
#endif
        }
        else if (curHero.Contains("ronin") || curHero.Contains("gale") || GetComponent<GaleRoninSkill>() != null)
        {
            var res = Resources.LoadAll<Sprite>("Player2/Sprites/_pick up");
            if (res != null && res.Length > 0)
            {
                return res.OrderBy(s => s.rect.x).ToArray();
            }
#if UNITY_EDITOR
            var sprites = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("Assets/ART/Player2/_pick up.png");
            if (sprites != null)
            {
                var list = new System.Collections.Generic.List<Sprite>();
                foreach (var o in sprites) if (o is Sprite s) list.Add(s);
                if (list.Count > 0) return list.OrderBy(s => s.rect.x).ToArray();
            }
#endif
            var resFallback = MainMenuManager.LoadSpritesFromPath("Assets/ART/Player2/_pick up.png", 64, 64);
            if (resFallback != null && resFallback.Length > 0) return resFallback;
        }
        else if (curHero.Contains("dune") || curHero.Contains("player5") || GetComponent<DuneAssassinSkill>() != null)
        {
            var duneFrames = DuneAssassinSkill.GetDeathFrames();
            if (duneFrames != null && duneFrames.Length > 0) return duneFrames;

            var resAll = Resources.LoadAll<Sprite>("Player5/Sprites/death");
            if (resAll != null && resAll.Length > 0)
            {
                var list = new System.Collections.Generic.List<Sprite>();
                foreach (var s in resAll)
                {
                    if (s != null && (s.name.EndsWith("_0") || !s.name.Contains("_"))) list.Add(s);
                }
                if (list.Count == 0) list.AddRange(resAll);
                list.Sort((a, b) => {
                    int nA = 0, nB = 0;
                    var mA = System.Text.RegularExpressions.Regex.Match(a.name, @"\d+");
                    var mB = System.Text.RegularExpressions.Regex.Match(b.name, @"\d+");
                    if (mA.Success) int.TryParse(mA.Value, out nA);
                    if (mB.Success) int.TryParse(mB.Value, out nB);
                    return nA.CompareTo(nB);
                });
                return list.ToArray();
            }
#if UNITY_EDITOR
            var duneDeathDir = "Assets/ART/Player5/PNG/death";
            if (System.IO.Directory.Exists(duneDeathDir))
            {
                var frameFiles = System.IO.Directory.GetFiles(duneDeathDir, "death_*.png");
                System.Array.Sort(frameFiles, (a, b) => {
                    string fA = System.IO.Path.GetFileNameWithoutExtension(a);
                    string fB = System.IO.Path.GetFileNameWithoutExtension(b);
                    int nA = int.TryParse(fA.Replace("death_", ""), out int vA) ? vA : 0;
                    int nB = int.TryParse(fB.Replace("death_", ""), out int vB) ? vB : 0;
                    return nA.CompareTo(nB);
                });

                if (frameFiles.Length > 0)
                {
                    var frameList = new System.Collections.Generic.List<Sprite>();
                    foreach (var path in frameFiles)
                    {
                        var s = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(path.Replace("\\", "/"));
                        if (s != null) frameList.Add(s);
                    }
                    if (frameList.Count > 0) return frameList.ToArray();
                }
            }
#endif
        }
        else if (curHero.Contains("mage") || curHero.Contains("player6") || GetComponent<CelestialMageSkill>() != null)
        {
            var mageDeathFrames = CelestialMageSkill.GetDeathFrames();
            if (mageDeathFrames != null && mageDeathFrames.Length > 0) return mageDeathFrames;

            var resMage = Resources.LoadAll<Sprite>("Player6/Sprites/death");
            if (resMage != null && resMage.Length > 0) return resMage;
        }
        else if (curHero.Contains("mech") || curHero.Contains("abyss") || curHero.Contains("goldfish") || curHero.Contains("player7") || GetComponent<AbyssalMechSkill>() != null)
        {
            var mechDeathFrames = AbyssalMechSkill.GetDeathFrames();
            if (mechDeathFrames != null && mechDeathFrames.Length > 0) return mechDeathFrames;
        }

        // Default: Player 1 (Vaelstrider)
        var p1Res = Resources.LoadAll<Sprite>("Player/player_death");
        if (p1Res != null && p1Res.Length > 0)
        {
            return p1Res.OrderBy(s => s.rect.x).ToArray();
        }

#if UNITY_EDITOR
        var deathDir = "Assets/ART/Player/DEATH";
        if (System.IO.Directory.Exists(deathDir))
        {
            var frameFiles = System.IO.Directory.GetFiles(deathDir, "idle_down_*.png")
                .OrderBy(f => f)
                .ToArray();
            if (frameFiles.Length > 0)
            {
                var frameList = new System.Collections.Generic.List<Sprite>();
                foreach (var path in frameFiles)
                {
                    var s = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(path.Replace("\\", "/"));
                    if (s != null) frameList.Add(s);
                }
                if (frameList.Count > 0) return frameList.ToArray();
            }
        }

        var p1Sprites = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("Assets/ART/Player/DEATH/player_death.png");
        if (p1Sprites != null)
        {
            var list = new System.Collections.Generic.List<Sprite>();
            foreach (var o in p1Sprites) if (o is Sprite s) list.Add(s);
            if (list.Count > 0)
            {
                return list.OrderBy(s => s.rect.x).ToArray();
            }
        }
#endif

        return null;
    }

    private IEnumerator PlayKneelingDeathRoutine()
    {
        bool flipX = false;
        deathSprites = GetDeathSpritesForCurrentCharacter(out flipX);

        if (spriteRenderer != null)
        {
            spriteRenderer.flipX = flipX;
        }

        if (deathSprites != null && deathSprites.Length > 0)
        {
            // Tốc độ chuyển frame: 0.18s / frame để người chơi nhìn rõ từng giai đoạn gục ngã
            float frameTime = 0.18f;
            for (int i = 0; i < deathSprites.Length; i++)
            {
                if (spriteRenderer != null && deathSprites[i] != null)
                {
                    spriteRenderer.sprite = deathSprites[i];
                }
                yield return new WaitForSecondsRealtime(frameTime);
            }
        }
        else
        {
            if (spriteRenderer != null)
            {
                spriteRenderer.color = new Color(0.6f, 0.6f, 0.6f, 0.85f);
            }
        }

        // Giữ lại khung hình nằm gục hoàn toàn trên sàn 1 giây để người chơi cảm nhận trọn vẹn kết cục
        yield return new WaitForSecondsRealtime(1.0f);

        // 4. Hien thi man hinh YOU DIED sau khi da hoan tat toan bo animation
        if (PvPMatchManager.IsPvPModeActive)
        {
            yield break;
        }

        // Chế độ Sinh Tồn Khám Phá: Rớt Túi Đồ tại chỗ chết, reset Cấp về 1 và hồi sinh trong chính thế giới của bạn!
        if (SurvivalWorldSaveManager.IsSurvivalScene())
        {
            SurvivalWorldSaveManager.EnsureInstance().HandleSurvivalPlayerDeath(this);
            yield break;
        }

        Debug.Log("<color=red>[GAMEOVER]</color> Hoat anh chet hoan tat. Goi GameOverUI.Show()...");
        GameOverUI.Show();
    }

    public int GetCurrentHealth() => currentHealth;
    public int GetMaxHealth() => maxHealth;

    /// <summary>
    /// Hồi sinh ngay trong thế giới Sinh Tồn tại điểm xuất phát (chỉ dùng cho Chế Độ Sinh Tồn).
    /// </summary>
    public void RespawnInSurvivalWorld(Vector3 spawnPos)
    {
        transform.position = spawnPos;
        Revive(1.0f);
    }

    public void Revive(float healthPercent = 1.0f)
    {
        isDead = false;
        currentHealth = Mathf.Clamp(Mathf.RoundToInt(maxHealth * healthPercent), 1, maxHealth);
        ResetRunPreservedHealth();
        PlayerPrefs.SetInt("Saved_CurrentHealth", currentHealth);
        PlayerPrefs.Save();

        if (MatchTimerUI.Instance != null) MatchTimerUI.Instance.ResumeTimer();

        // 1. Bat lai dieu khien & tan cong
        var pc = GetComponent<PlayerController>();
        if (pc != null) pc.enabled = true;

        var combat = GetComponent<PlayerCombat>();
        if (combat != null) combat.enabled = true;

        var ronin = GetComponent<GaleRoninSkill>();
        if (ronin != null) ronin.enabled = true;

        var azure = GetComponent<AzureBladeSkill>();
        if (azure != null) azure.enabled = true;

        var titan = GetComponent<TitanBerserkerSkill>();
        if (titan != null) titan.enabled = true;

        var dune = GetComponent<DuneAssassinSkill>();
        if (dune != null) dune.enabled = true;

        GameAutoBootstrap.ApplySelectedCharacterToPlayer();

        var rb = GetComponent<Rigidbody2D>();
        if (rb != null)
        {
            rb.bodyType = RigidbodyType2D.Dynamic;
            rb.linearVelocity = Vector2.zero;
        }

        var col = GetComponent<Collider2D>();
        if (col != null) col.enabled = true;

        var anim = GetComponent<Animator>();
        if (anim != null) anim.enabled = true;

        transform.rotation = Quaternion.identity;
        if (spriteRenderer != null)
        {
            spriteRenderer.color = Color.white;
            spriteRenderer.flipX = false;
        }

        // 2. Tao song xung kich hat vang quai xung quanh ra xa de tranh bi hoi dong
        Collider2D[] hitColliders = Physics2D.OverlapCircleAll(transform.position, 3.5f);
        foreach (var hit in hitColliders)
        {
            if (hit.gameObject != gameObject && hit.attachedRigidbody != null)
            {
                Vector2 pushDir = (hit.transform.position - transform.position).normalized;
                if (pushDir == Vector2.zero) pushDir = Vector2.up;
                hit.attachedRigidbody.AddForce(pushDir * 12f, ForceMode2D.Impulse);
            }
        }

        // 3. Bat khien bat tu tam thoi trong 2.5 giay
        StopAllCoroutines();
        StartCoroutine(ReviveInvulnerabilityRoutine());

        // 4. Hieu ung am thanh & Khoi phuc HUD dieu khien
        GameAutoBootstrap.SetGameplayHUDVisible(true);
        var shardsUI = FindAnyObjectByType<ShardsUI>();
        if (shardsUI != null)
        {
            shardsUI.RefreshDisplay();
        }

        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.PlayShardPickup();
        }

        Debug.Log("<color=green>[PLAYER REVIVED]</color> Chien binh da duoc hoi sinh thanh cong voi 100% HP, toan bo HUD duoc khoi phuc va co khien bao ve tam thoi!");
    }

    private IEnumerator ReviveInvulnerabilityRoutine()
    {
        isInvulnerable = true;
        float duration = 2.5f;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (spriteRenderer != null)
            {
                spriteRenderer.color = new Color(1f, 1f, 1f, (Mathf.PingPong(elapsed * 8f, 1f) > 0.4f) ? 0.35f : 1f);
            }
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        if (spriteRenderer != null) spriteRenderer.color = Color.white;
        isInvulnerable = false;
    }
}
