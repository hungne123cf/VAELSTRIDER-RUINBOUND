using UnityEngine;
using System;
using System.Collections;

/// <summary>
/// Hệ thống cấp độ nhân vật trong trận.
/// - Mỗi quái chết tặng EXP (boss cho nhiều hơn)
/// - Khi đủ EXP sẽ lên cấp và hiện UI chọn 3 augment
/// - Reset về cấp 1 khi bắt đầu trận mới
/// </summary>
public class PlayerLevelSystem : MonoBehaviour
{
    private static PlayerLevelSystem instance;
    public static PlayerLevelSystem Instance
    {
        get => instance != null ? instance : null;
        private set => instance = value;
    }

    public static PlayerLevelSystem EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<PlayerLevelSystem>();
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }
        var go = new GameObject("PlayerLevelSystem");
        Instance = go.AddComponent<PlayerLevelSystem>();
        return Instance;
    }

    // ─── Events ────────────────────────────────────────────────────────────────
    public static event Action<int> OnLevelUp;
    public static event Action<int, int> OnExpChanged; // (current, required)

    // ─── Config ────────────────────────────────────────────────────────────────
    [Header("EXP Config")]
    [SerializeField] private int baseExpRequired = 4;
    [SerializeField] private float expGrowthFactor = 1.35f;

    [Header("EXP per Kill")]
    [SerializeField] private int expNormalEnemy = 1;
    [SerializeField] private int expBossEnemy   = 100;

    /// <summary>
    /// Hệ số nhân kinh nghiệm theo Map & Cấp độ Ác Mộng (Nightmare):
    /// - Map 1 (Đầu): Lính 1 EXP, Boss 100 EXP
    /// - Map 2: Lính 2 EXP, Boss 200 EXP
    /// - Map 3: Lính 3 EXP, Boss 300 EXP
    /// </summary>
    public static int GetCurrentExpMultiplier()
    {
        int multiplier = 1;
        string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (sceneName.Contains("Map4") || sceneName.Contains("Crimson") || sceneName.Contains("Survival"))
        {
            // Chế độ Sinh Tồn Khám Phá: tăng tiến EXP chuẩn từ đầu
            multiplier = 1;
        }
        else if (sceneName.Contains("Map3") || sceneName.Contains("Forgotten") || sceneName.Contains("Ancient"))
        {
            multiplier = 3;
        }
        else if (sceneName.Contains("Map2") || sceneName.Contains("Valley"))
        {
            multiplier = 2;
        }

        if (GameDifficultyManager.CurrentDifficulty == GameDifficulty.Nightmare)
        {
            multiplier = Mathf.Max(multiplier, 2);
        }

        return Mathf.Max(1, multiplier);
    }

    public int GetNormalEnemyExp() => expNormalEnemy * GetCurrentExpMultiplier();
    public int GetBossEnemyExp() => expBossEnemy * GetCurrentExpMultiplier();

    // ─── State ─────────────────────────────────────────────────────────────────
    private int currentLevel = 1;
    private int currentExp   = 0;
    private int expRequired  = 4;

    public int CurrentLevel => currentLevel;
    public int CurrentExp   => currentExp;
    public int ExpRequired  => expRequired;

    // Cached delegates để có thể unsubscribe chính xác
    private Action<GoblinAI>                _onGoblinDied;
    private Action<SkeletonAI>              _onSkeletonDied;
    private Action<SlimeAI>                 _onSlimeDied;
    private Action<BloodMonsterAI>          _onBloodDied;
    private Action<BotWheelAI>              _onBotDied;
    private Action<ValleyBeastAI>           _onBeastDied;
    private Action<ValleySpitterAI>         _onSpitterDied;
    private Action<ValleyGolemBossAI>       _onGolemDied;
    private Action<SkeletonKingBossAI>      _onSkeletonKingDied;
    private Action<ShadowDoppelgangerBoss>  _onDoppelgangerDied;
    private Action<MiniSpiderMinion>        _onSpiderDied;

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
        DontDestroyOnLoad(gameObject);
        baseExpRequired = 4;
    }

    void OnEnable()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDisable()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        string s = scene.name.ToLower();
        bool isMenuOrLobby = s.Contains("mainmenu") || s.Contains("login") || s.Contains("lobby") || s.Contains("ending");

        if (isMenuOrLobby)
        {
            ResetForNewBattle();
        }
        else
        {
            // Transitioning between dungeon maps (e.g. Map1 -> Map2 -> Map3)
            // Preserve accumulated level & EXP! Re-subscribe to enemy death events in new scene.
            UnsubscribeFromEnemyDeaths();
            SubscribeToEnemyDeaths();

            // Broadcast current stats to newly spawned HUDs in the new scene
            StartCoroutine(DelayedBroadcastStats());
        }

        LevelUpChoiceUI.ResetUI();
    }

    private IEnumerator DelayedBroadcastStats()
    {
        yield return null;
        yield return null;
        OnLevelUp?.Invoke(currentLevel);
        OnExpChanged?.Invoke(currentExp, expRequired);
    }

    void Start()
    {
        if (currentLevel <= 1 && currentExp == 0)
        {
            ResetForNewBattle();
        }
        UnsubscribeFromEnemyDeaths();
        SubscribeToEnemyDeaths();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        UnsubscribeFromEnemyDeaths();
    }

    private void SubscribeToEnemyDeaths()
    {
        _onGoblinDied          = _ => AddExp(GetNormalEnemyExp());
        _onSkeletonDied        = _ => AddExp(GetNormalEnemyExp());
        _onSlimeDied           = _ => AddExp(GetNormalEnemyExp());
        _onBloodDied           = e => AddExp(e != null && e.isBoss ? GetBossEnemyExp() : GetNormalEnemyExp());
        _onBotDied             = e => AddExp(e != null && e.isBoss && !e.isClone ? GetBossEnemyExp() : GetNormalEnemyExp());
        _onBeastDied           = _ => AddExp(GetNormalEnemyExp());
        _onSpitterDied         = _ => AddExp(GetNormalEnemyExp());
        _onGolemDied           = _ => AddExp(GetBossEnemyExp());
        _onSkeletonKingDied    = _ => AddExp(GetBossEnemyExp());
        _onDoppelgangerDied    = _ => AddExp(GetBossEnemyExp());
        _onSpiderDied          = _ => AddExp(GetNormalEnemyExp());

        GoblinAI.OnEnemyDied                  += _onGoblinDied;
        SkeletonAI.OnEnemyDied                += _onSkeletonDied;
        SlimeAI.OnEnemyDied                   += _onSlimeDied;
        BloodMonsterAI.OnEnemyDied            += _onBloodDied;
        BotWheelAI.OnEnemyDied               += _onBotDied;
        ValleyBeastAI.OnEnemyDied             += _onBeastDied;
        ValleySpitterAI.OnEnemyDied           += _onSpitterDied;
        ValleyGolemBossAI.OnEnemyDied         += _onGolemDied;
        SkeletonKingBossAI.OnBossDied         += _onSkeletonKingDied;
        ShadowDoppelgangerBoss.OnBossDied     += _onDoppelgangerDied;
        MiniSpiderMinion.OnEnemyDied          += _onSpiderDied;
    }

    private void UnsubscribeFromEnemyDeaths()
    {
        GoblinAI.OnEnemyDied                  -= _onGoblinDied;
        SkeletonAI.OnEnemyDied                -= _onSkeletonDied;
        SlimeAI.OnEnemyDied                   -= _onSlimeDied;
        BloodMonsterAI.OnEnemyDied            -= _onBloodDied;
        BotWheelAI.OnEnemyDied               -= _onBotDied;
        ValleyBeastAI.OnEnemyDied             -= _onBeastDied;
        ValleySpitterAI.OnEnemyDied           -= _onSpitterDied;
        ValleyGolemBossAI.OnEnemyDied         -= _onGolemDied;
        SkeletonKingBossAI.OnBossDied         -= _onSkeletonKingDied;
        ShadowDoppelgangerBoss.OnBossDied     -= _onDoppelgangerDied;
        MiniSpiderMinion.OnEnemyDied          -= _onSpiderDied;
    }

    // ─── Core Logic ────────────────────────────────────────────────────────────
    public void ResetForNewBattle()
    {
        currentLevel = 1;
        currentExp   = 0;
        expRequired  = baseExpRequired;
        OnExpChanged?.Invoke(currentExp, expRequired);
        OnLevelUp?.Invoke(currentLevel);
    }

    public void AddExp(int amount)
    {
        if (amount <= 0) return;
        if (PlayerHealth.IsPlayerDead) return;

        currentExp += amount;
        OnExpChanged?.Invoke(currentExp, expRequired);

        while (currentExp >= expRequired)
        {
            currentExp -= expRequired;
            LevelUp();
        }
    }

    private void LevelUp()
    {
        currentLevel++;
        expRequired = Mathf.RoundToInt(baseExpRequired * Mathf.Pow(expGrowthFactor, currentLevel - 1));
        OnLevelUp?.Invoke(currentLevel);
        OnExpChanged?.Invoke(currentExp, expRequired);

        // Chế độ Sinh Tồn Khám Phá: KHÔNG mở bảng chọn 3 Lõi & KHÔNG chạy hiệu ứng cột sáng lên cấp — tự cộng chỉ số cơ bản & lưu ngay!
        if (SurvivalWorldSaveManager.IsSurvivalScene())
        {
            ApplySurvivalLevelStatBonuses(healDelta: true);
            SurvivalInventorySystem.Instance?.ShowToast($"LÊN CẤP {currentLevel}! +18 HP  +4 ATK  +3% TỐC CHẠY");
            SurvivalWorldSaveManager.Instance?.SaveWorldState();
            return;
        }

        PlayerLevelUpFX.EnsureExists()?.TriggerLevelUpFX(currentLevel);
        StartCoroutine(ShowAugmentUIDelayed(0.55f));
    }

    /// <summary>
    /// Áp dụng chỉ số cộng thẳng theo cấp độ riêng của Chế Độ Sinh Tồn (không ảnh hưởng chế độ Story).
    /// </summary>
    public void ApplySurvivalLevelStatBonuses(bool healDelta = false)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        int levelsGained = Mathf.Max(0, currentLevel - 1);

        var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
        if (ph != null)
        {
            ph.ApplyAugmentBonus(levelsGained * 18);
            if (healDelta && levelsGained > 0) ph.Heal(18);
        }

        var pc = FindAnyObjectByType<PlayerController>();
        if (pc != null)
        {
            pc.ApplyAugmentBonus(levelsGained * 0.03f);
        }

        var combat = FindAnyObjectByType<PlayerCombat>();
        if (combat != null)
        {
            int forgeLvl = SurvivalInventorySystem.Instance != null ? SurvivalInventorySystem.Instance.WeaponForgeLevel : 0;
            int totalBonusAtk = levelsGained * 4 + forgeLvl * 6;
            combat.ApplyAugmentBonus(totalBonusAtk, 0f, 0f, 0f, 0f, 0f, 0, 0f, 0, 0f, levelsGained * 0.04f, levelsGained * 4);
        }
    }

    public void RestoreSurvivalLevel(int savedLevel, int savedExp)
    {
        currentLevel = Mathf.Max(1, savedLevel);
        expRequired = Mathf.RoundToInt(baseExpRequired * Mathf.Pow(expGrowthFactor, currentLevel - 1));
        currentExp = Mathf.Clamp(savedExp, 0, Mathf.Max(0, expRequired - 1));
        OnLevelUp?.Invoke(currentLevel);
        OnExpChanged?.Invoke(currentExp, expRequired);
        ApplySurvivalLevelStatBonuses(healDelta: false);
    }

    public void ResetSurvivalLevelToOne()
    {
        currentLevel = 1;
        currentExp = 0;
        expRequired = baseExpRequired;
        OnLevelUp?.Invoke(currentLevel);
        OnExpChanged?.Invoke(currentExp, expRequired);
        ApplySurvivalLevelStatBonuses(healDelta: false);
    }

    private System.Collections.IEnumerator ShowAugmentUIDelayed(float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        LevelUpChoiceUI.Show(currentLevel);
    }

    public float GetExpProgress() => expRequired > 0 ? (float)currentExp / expRequired : 0f;
}
