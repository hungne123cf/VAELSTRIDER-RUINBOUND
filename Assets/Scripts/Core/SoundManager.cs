// ========================================================
// VAELSTRIDER: RUINBOUND - Sound Manager (Dark Fantasy Overhaul)
// ========================================================
using UnityEngine;
using UnityEngine.SceneManagement;

public class SoundManager : MonoBehaviour
{
    public static SoundManager Instance { get; private set; }

    public const string PREF_BGM_VOL = "Game_BGM_Volume";
    public const string PREF_SFX_VOL = "Game_SFX_Volume";

    private float cachedMusicVolume = -1f;
    private float cachedSfxVolume = -1f;

    public float MusicVolume
    {
        get
        {
            if (cachedMusicVolume < 0f) cachedMusicVolume = PlayerPrefs.GetFloat(PREF_BGM_VOL, 0.75f);
            return cachedMusicVolume;
        }
        set
        {
            cachedMusicVolume = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(PREF_BGM_VOL, cachedMusicVolume);
            PlayerPrefs.Save();
            if (musicSource != null) musicSource.volume = Mathf.Clamp01(cachedMusicVolume * currentMusicScale);
        }
    }

    public float SFXVolume
    {
        get
        {
            if (cachedSfxVolume < 0f) cachedSfxVolume = PlayerPrefs.GetFloat(PREF_SFX_VOL, 0.85f);
            return cachedSfxVolume;
        }
        set
        {
            cachedSfxVolume = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(PREF_SFX_VOL, cachedSfxVolume);
            PlayerPrefs.Save();
            ApplyVolumes();
        }
    }

    public void SetBGMVolume(float val) => MusicVolume = val;
    public float GetBGMVolume() => MusicVolume;
    public void SetSFXVolume(float val) => SFXVolume = val;
    public float GetSFXVolume() => SFXVolume;
    public void SetMusicVolume(float val) => MusicVolume = val;
    public float GetMusicVolume() => MusicVolume;

    [Header("Audio Clips - Combat")]
    [SerializeField] private AudioClip swordSlashClip;
    [SerializeField] private AudioClip swordSlashHeavyClip;
    [SerializeField] private AudioClip katanaSheatheClip;
    [SerializeField] private AudioClip hitImpactClip;
    [SerializeField] private AudioClip hitCritClip;
    [SerializeField] private AudioClip titanSlamClip;
    [SerializeField] private AudioClip dashWindClip;
    [SerializeField] private AudioClip thunderStrikeClip;

    [Header("Audio Clips - Environment & SFX")]
    [SerializeField] private AudioClip enemyShootClip;
    [SerializeField] private AudioClip shardPickupClip;
    [SerializeField] private AudioClip potionDrinkClip;
    [SerializeField] private AudioClip chestOpenClip;
    [SerializeField] private AudioClip portalSpawnClip;
    [SerializeField] private AudioClip playerHurtClip;
    [SerializeField] private AudioClip bossDeathClip;
    [SerializeField] private AudioClip bossWarningClip;
    [SerializeField] private AudioClip dungeonAmbienceClip;
    [SerializeField] private AudioClip coastalAmbienceClip;
    [SerializeField] private AudioClip ominousAscensionClip;
    [SerializeField] private AudioClip survivalAmbientClip;
    [SerializeField] private AudioClip survivalActionClip;
    [SerializeField] private AudioClip survivalCaveActionClip;
    [SerializeField] private AudioClip survivalVictoryClip;
    [SerializeField] private AudioClip survivalDeathClip;
    [SerializeField] private AudioClip survivalBagClip;
    [SerializeField] private AudioClip runePillarHumClip;
    [SerializeField] private AudioClip uiStoneClickClip;

    [Header("Voice Lines")]
    [SerializeField] private AudioClip ultiVoiceClip;
    [SerializeField] private AudioClip eyeGlintClip;
    [SerializeField] private AudioClip heavenlyAscensionClip;

    // Multi-voice SFX Pool (10 Channels) preventing audio clipping and cutoffs
    private const int SFX_POOL_SIZE = 10;
    private AudioSource[] sfxPool;
    private int sfxPoolIndex = 0;

    private AudioSource voiceSource;
    private AudioSource musicSource;
    private AudioSource uiSource;
    private float currentMusicScale = 0.45f;

    private float lastShardTime = 0f;
    private int consecutiveShards = 0;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (Application.isPlaying)
        {
            DontDestroyOnLoad(gameObject);
        }

        try
        {
            // Tan dung AudioSource co san tren GameObject neu co de tranh khoi tao du thua
            var existingSources = GetComponents<AudioSource>();
            int existingCount = existingSources != null ? existingSources.Length : 0;
            int srcIdx = 0;

            sfxPool = new AudioSource[SFX_POOL_SIZE];
            for (int i = 0; i < SFX_POOL_SIZE; i++)
            {
                AudioSource src = null;
                if (srcIdx < existingCount)
                {
                    src = existingSources[srcIdx++];
                }
                else
                {
                    try { src = gameObject.AddComponent<AudioSource>(); } catch { }
                }
                if (src != null) src.playOnAwake = false;
                sfxPool[i] = src;
            }

            if (voiceSource == null)
            {
                if (srcIdx < existingCount)
                    voiceSource = existingSources[srcIdx++];
                else
                    try { voiceSource = gameObject.AddComponent<AudioSource>(); } catch { }
                if (voiceSource != null) voiceSource.playOnAwake = false;
            }

            if (musicSource == null)
            {
                if (srcIdx < existingCount)
                    musicSource = existingSources[srcIdx++];
                else
                    try { musicSource = gameObject.AddComponent<AudioSource>(); } catch { }
                if (musicSource != null)
                {
                    musicSource.loop = true;
                    musicSource.playOnAwake = false;
                }
            }

            if (uiSource == null)
            {
                if (srcIdx < existingCount)
                    uiSource = existingSources[srcIdx++];
                else
                    try { uiSource = gameObject.AddComponent<AudioSource>(); } catch { }
                if (uiSource != null)
                {
                    uiSource.playOnAwake = false;
                    uiSource.ignoreListenerPause = true; // Cho phép phát tiếng click menu ngay cả khi game pause
                }
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[SoundManager] Warning khoi tao Audio Device (FMOD): {ex.Message}");
        }

        AutoLoadClips();
        ApplyVolumes();
    }

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
    }

    private void OnAudioConfigurationChanged(bool deviceWasChanged)
    {
        if (deviceWasChanged)
        {
            try
            {
                Debug.Log("<color=cyan>[AUDIO]</color> Phat hien thiet bi am thanh thay doi / tai khoi tao FMOD...");
                AudioConfiguration config = AudioSettings.GetConfiguration();
                AudioSettings.Reset(config);
                ApplyVolumes();
                PlaySceneAmbience(SceneManager.GetActiveScene().name);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[SoundManager] Warning khi reset AudioConfiguration: {ex.Message}");
            }
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        PlaySceneAmbience(scene.name);
    }

    void Start()
    {
        PlaySceneAmbience(SceneManager.GetActiveScene().name);
    }

    public void ApplyVolumes()
    {
        if (musicSource != null) musicSource.volume = Mathf.Clamp01(MusicVolume * currentMusicScale);
        if (voiceSource != null) voiceSource.volume = SFXVolume * 1.35f;
        if (sfxPool != null)
        {
            for (int i = 0; i < sfxPool.Length; i++)
            {
                if (sfxPool[i] != null) sfxPool[i].volume = SFXVolume;
            }
        }
    }

    private Coroutine survivalMusicFadeCoroutine;
    private bool isSurvivalCombatBgmActive = false;
    private bool isSurvivalCaveCombatBgmActive = false;
    private bool isSurvivalBagBgmActive = false;
    private float survivalStingerHoldUntil = 0f;

    /// <summary>
    /// Bật/tắt nhạc chiến đấu riêng trong Hang Ngầm Sinh Tồn (Action 5 Loop), ưu tiên cao hơn nhạc ngoài trời.
    /// </summary>
    public void SetSurvivalCaveCombatMusic(bool inCaveCombat)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        isSurvivalCaveCombatBgmActive = inCaveCombat;
        if (isSurvivalBagBgmActive || Time.unscaledTime < survivalStingerHoldUntil) return;

        AutoLoadClips();
        if (musicSource == null) return;

        AudioClip target = inCaveCombat
            ? (survivalCaveActionClip ?? survivalActionClip)
            : (isSurvivalCombatBgmActive ? survivalActionClip : survivalAmbientClip);
        if (target == null) return;
        if (musicSource.clip == target && musicSource.isPlaying) return;

        currentMusicScale = (inCaveCombat || isSurvivalCombatBgmActive) ? 0.85f : 1.0f;
        StartSurvivalCrossfade(target, true, Mathf.Clamp01(MusicVolume * currentMusicScale));
    }

    /// <summary>
    /// Chuyển mượt giữa nhạc khám phá (Light Ambient 1) và nhạc chiến đấu (Action 1) chỉ riêng cho Chế Độ Sinh Tồn.
    /// </summary>
    public void SetSurvivalCombatMusic(bool inCombat)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        isSurvivalCombatBgmActive = inCombat;
        if (isSurvivalCaveCombatBgmActive || isSurvivalBagBgmActive || Time.unscaledTime < survivalStingerHoldUntil) return;

        AutoLoadClips();
        if (musicSource == null) return;

        AudioClip target = inCombat ? survivalActionClip : survivalAmbientClip;
        if (target == null) return;
        if (musicSource.clip == target && musicSource.isPlaying) return;

        currentMusicScale = inCombat ? 0.80f : 1.0f;
        StartSurvivalCrossfade(target, true, Mathf.Clamp01(MusicVolume * currentMusicScale));
    }

    /// <summary>
    /// Khi mở Túi Đồ Sinh Tồn: chuyển mượt sang nhạc Strange.mp3; khi đóng túi trả lại nhạc chiến đấu/khám phá.
    /// </summary>
    public void SetSurvivalBagMusic(bool bagOpen)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        AutoLoadClips();
        if (musicSource == null) return;

        isSurvivalBagBgmActive = bagOpen;
        if (bagOpen && survivalBagClip != null)
        {
            currentMusicScale = 0.85f;
            StartSurvivalCrossfade(survivalBagClip, true, Mathf.Clamp01(MusicVolume * currentMusicScale));
        }
        else
        {
            AudioClip resumeClip = isSurvivalCaveCombatBgmActive
                ? (survivalCaveActionClip ?? survivalActionClip)
                : (isSurvivalCombatBgmActive ? survivalActionClip : survivalAmbientClip);
            currentMusicScale = (isSurvivalCaveCombatBgmActive || isSurvivalCombatBgmActive) ? 0.85f : 1.0f;
            if (resumeClip != null) StartSurvivalCrossfade(resumeClip, true, Mathf.Clamp01(MusicVolume * currentMusicScale));
        }
    }

    /// <summary>
    /// Phát nhạc Victory.mp3 khi vừa hạ gục xong quái trong Chế Độ Sinh Tồn, sau đó dịu lại về Light Ambient 1.
    /// </summary>
    public void PlaySurvivalVictoryMusic()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        AutoLoadClips();
        if (musicSource == null || survivalVictoryClip == null) return;

        isSurvivalCombatBgmActive = false;
        isSurvivalCaveCombatBgmActive = false;
        float holdSec = Mathf.Min(survivalVictoryClip.length, 6.0f);
        survivalStingerHoldUntil = Time.unscaledTime + holdSec;
        currentMusicScale = 0.85f;
        StartSurvivalStinger(survivalVictoryClip, Mathf.Clamp01(MusicVolume * currentMusicScale), holdSec);
    }

    /// <summary>
    /// Phát nhạc Victory.mp3 khi hoàn thành Nhiệm Vụ Sinh Tồn (giữ nguyên trạng thái nhạc chiến đấu nếu đang trong hang/trận).
    /// </summary>
    public void PlaySurvivalQuestVictoryMusic()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        AutoLoadClips();
        if (musicSource == null || survivalVictoryClip == null) return;

        float holdSec = Mathf.Min(survivalVictoryClip.length, 6.0f);
        survivalStingerHoldUntil = Time.unscaledTime + holdSec;
        currentMusicScale = 0.88f;
        StartSurvivalStinger(survivalVictoryClip, Mathf.Clamp01(MusicVolume * currentMusicScale), holdSec);
    }

    /// <summary>
    /// Phát nhạc Death.mp3 khi Player tử trận trong Chế Độ Sinh Tồn, sau đó dịu lại về Light Ambient 1.
    /// </summary>
    public void PlaySurvivalDeathMusic()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        AutoLoadClips();
        if (musicSource == null || survivalDeathClip == null) return;

        isSurvivalCombatBgmActive = false;
        isSurvivalCaveCombatBgmActive = false;
        isSurvivalBagBgmActive = false;
        float holdSec = Mathf.Min(survivalDeathClip.length, 6.5f);
        survivalStingerHoldUntil = Time.unscaledTime + holdSec;
        currentMusicScale = 0.85f;
        StartSurvivalStinger(survivalDeathClip, Mathf.Clamp01(MusicVolume * currentMusicScale), holdSec);
    }

    private void StartSurvivalCrossfade(AudioClip nextClip, bool loop, float targetVol)
    {
        if (survivalMusicFadeCoroutine != null) StopCoroutine(survivalMusicFadeCoroutine);
        survivalMusicFadeCoroutine = StartCoroutine(CrossfadeSurvivalMusicRoutine(nextClip, loop, targetVol));
    }

    private void StartSurvivalStinger(AudioClip stingerClip, float targetVol, float holdSeconds)
    {
        if (survivalMusicFadeCoroutine != null) StopCoroutine(survivalMusicFadeCoroutine);
        survivalMusicFadeCoroutine = StartCoroutine(PlaySurvivalStingerRoutine(stingerClip, targetVol, holdSeconds));
    }

    private System.Collections.IEnumerator PlaySurvivalStingerRoutine(AudioClip stingerClip, float targetVol, float holdSeconds)
    {
        yield return CrossfadeSurvivalMusicRoutine(stingerClip, false, targetVol);
        yield return new WaitForSecondsRealtime(Mathf.Max(1.0f, holdSeconds - 0.8f));

        if (!SurvivalWorldSaveManager.IsSurvivalScene()) yield break;
        if (isSurvivalBagBgmActive && survivalBagClip != null)
        {
            currentMusicScale = 0.85f;
            yield return CrossfadeSurvivalMusicRoutine(survivalBagClip, true, Mathf.Clamp01(MusicVolume * currentMusicScale));
        }
        else
        {
            AudioClip next = isSurvivalCaveCombatBgmActive
                ? (survivalCaveActionClip ?? survivalActionClip)
                : (isSurvivalCombatBgmActive ? survivalActionClip : survivalAmbientClip);
            currentMusicScale = (isSurvivalCaveCombatBgmActive || isSurvivalCombatBgmActive) ? 0.85f : 1.0f;
            if (next != null) yield return CrossfadeSurvivalMusicRoutine(next, true, Mathf.Clamp01(MusicVolume * currentMusicScale));
        }
        survivalMusicFadeCoroutine = null;
    }

    private System.Collections.IEnumerator CrossfadeSurvivalMusicRoutine(AudioClip nextClip, bool loop, float targetVol)
    {
        if (musicSource == null) yield break;

        float startVol = musicSource.volume;
        float fadeOut = 0.28f;
        for (float t = 0f; t < fadeOut; t += Time.unscaledDeltaTime)
        {
            if (musicSource == null) yield break;
            musicSource.volume = Mathf.Lerp(startVol, 0f, t / fadeOut);
            yield return null;
        }

        musicSource.clip = nextClip;
        musicSource.loop = loop;
        musicSource.pitch = 1.0f;
        musicSource.Play();

        float fadeIn = 0.35f;
        for (float t = 0f; t < fadeIn; t += Time.unscaledDeltaTime)
        {
            if (musicSource == null) yield break;
            musicSource.volume = Mathf.Lerp(0f, targetVol, t / fadeIn);
            yield return null;
        }

        if (musicSource != null) musicSource.volume = targetVol;
    }

    public void PlaySceneAmbience(string sceneName)
    {
        AutoLoadClips();
        if (musicSource == null) return;

        AudioClip targetClip = null;
        float vol = MusicVolume * 0.45f;
        float pitch = 1.0f;

        // Chế độ Sinh Tồn Khám Phá (Exploration Survival): Ưu tiên bản nhạc Light Ambient 1 (Loop) dịu nhẹ
        bool isSurvivalMap = !string.IsNullOrEmpty(sceneName) &&
            (sceneName.Contains("Map4") || sceneName.Contains("Crimson") || sceneName.Contains("Survival"));

        if (isSurvivalMap && survivalAmbientClip != null)
        {
            targetClip = survivalAmbientClip;
            currentMusicScale = 1.0f; // Nhạc ambient nhẹ nhàng -> nâng lên 100% để nghe rõ ấm
            vol = Mathf.Clamp01(MusicVolume * currentMusicScale);
        }
        // Uu tien phat ban nhac Boss Dark Fantasy hoanh trang moi cho moi map gameplay va scene test
        else if (ominousAscensionClip != null)
        {
            targetClip = ominousAscensionClip;
            currentMusicScale = (sceneName == "MainMenuScene" || sceneName == "LoginScene") ? 0.45f : 0.55f;
            vol = MusicVolume * currentMusicScale;
        }
        else if (sceneName == "Map2_ValleyRuin")
        {
            targetClip = coastalAmbienceClip != null ? coastalAmbienceClip : dungeonAmbienceClip;
            currentMusicScale = 0.55f;
            vol = MusicVolume * currentMusicScale;
        }
        else
        {
            targetClip = dungeonAmbienceClip;
            currentMusicScale = 0.42f;
            vol = MusicVolume * currentMusicScale;
        }

        if (targetClip != null)
        {
            if (musicSource.clip != targetClip || !musicSource.isPlaying)
            {
                musicSource.clip = targetClip;
                musicSource.volume = vol;
                musicSource.pitch = pitch;
                musicSource.loop = true;
                musicSource.Play();
                Debug.Log($"<color=cyan>[AUDIO]</color> Đang phát nhạc nền môi trường: {targetClip.name} (Vol: {vol:F2}, Pitch: {pitch}) cho scene {sceneName}!");
            }
            else
            {
                musicSource.volume = vol;
            }
        }
    }

    private bool clipsLoaded = false;

    public void AutoLoadClips()
    {
        if (clipsLoaded && swordSlashClip != null) return;
        clipsLoaded = true;

        // 1. Tải từ Resources (chuẩn mọi platform cả Editor và Android Build)
        if (swordSlashClip == null) swordSlashClip = Resources.Load<AudioClip>("Audio/SFX/sword_slash");
        if (swordSlashHeavyClip == null) swordSlashHeavyClip = Resources.Load<AudioClip>("Audio/SFX/sword_slash_heavy");
        if (katanaSheatheClip == null) katanaSheatheClip = Resources.Load<AudioClip>("Audio/SFX/katana_sheathe");
        if (hitImpactClip == null) hitImpactClip = Resources.Load<AudioClip>("Audio/SFX/hit_impact");
        if (hitCritClip == null) hitCritClip = Resources.Load<AudioClip>("Audio/SFX/hit_crit");
        if (titanSlamClip == null) titanSlamClip = Resources.Load<AudioClip>("Audio/SFX/titan_slam");
        if (dashWindClip == null) dashWindClip = Resources.Load<AudioClip>("Audio/SFX/dash_wind");
        if (thunderStrikeClip == null) thunderStrikeClip = Resources.Load<AudioClip>("Audio/SFX/thunder_strike");
        if (uiStoneClickClip == null) uiStoneClickClip = Resources.Load<AudioClip>("Audio/SFX/ui_stone_click");
        if (heavenlyAscensionClip == null) heavenlyAscensionClip = Resources.Load<AudioClip>("Audio/SFX/heavenly_ascension");

        if (enemyShootClip == null) enemyShootClip = Resources.Load<AudioClip>("Audio/SFX/enemy_shoot");
        if (shardPickupClip == null) shardPickupClip = Resources.Load<AudioClip>("Audio/SFX/shard_pickup");
        if (potionDrinkClip == null) potionDrinkClip = Resources.Load<AudioClip>("Audio/SFX/potion_drink");
        if (chestOpenClip == null) chestOpenClip = Resources.Load<AudioClip>("Audio/SFX/chest_open");
        if (portalSpawnClip == null) portalSpawnClip = Resources.Load<AudioClip>("Audio/SFX/portal_spawn");
        if (eyeGlintClip == null) eyeGlintClip = Resources.Load<AudioClip>("Audio/SFX/eye_glint");
        if (playerHurtClip == null) playerHurtClip = Resources.Load<AudioClip>("Audio/SFX/player_hurt");
        if (bossDeathClip == null) bossDeathClip = Resources.Load<AudioClip>("Audio/SFX/boss_death");
        if (bossWarningClip == null) bossWarningClip = Resources.Load<AudioClip>("Audio/SFX/boss_warning");
        if (runePillarHumClip == null) runePillarHumClip = Resources.Load<AudioClip>("Audio/SFX/rune_pillar_hum");

        if (dungeonAmbienceClip == null) dungeonAmbienceClip = Resources.Load<AudioClip>("Audio/Music/dungeon_ambience");
        if (coastalAmbienceClip == null) coastalAmbienceClip = Resources.Load<AudioClip>("Audio/Music/coastal_forest_ambience");
        if (ominousAscensionClip == null) ominousAscensionClip = Resources.Load<AudioClip>("Audio/Music/bgm_boss_ominous_ascension");
        if (survivalAmbientClip == null) survivalAmbientClip = Resources.Load<AudioClip>("Audio/Music/bgm_survival_ambient");
        if (survivalActionClip == null) survivalActionClip = Resources.Load<AudioClip>("Audio/Music/bgm_survival_action");
        if (survivalCaveActionClip == null) survivalCaveActionClip = Resources.Load<AudioClip>("Audio/Music/bgm_survival_cave_action");
        if (survivalVictoryClip == null) survivalVictoryClip = Resources.Load<AudioClip>("Audio/Music/bgm_survival_victory");
        if (survivalDeathClip == null) survivalDeathClip = Resources.Load<AudioClip>("Audio/Music/bgm_survival_death");
        if (survivalBagClip == null) survivalBagClip = Resources.Load<AudioClip>("Audio/Music/bgm_survival_bag");

        if (ultiVoiceClip == null) ultiVoiceClip = Resources.Load<AudioClip>("Voice/ulti_voice");

#if UNITY_EDITOR
        string sfxPath = "Assets/Audio/SFX/";
        string musicPath = "Assets/Audio/Music/";
        string voicePath = "Assets/Audio/Voice/";

        if (swordSlashClip == null) swordSlashClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "sword_slash.wav");
        if (swordSlashHeavyClip == null) swordSlashHeavyClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "sword_slash_heavy.wav");
        if (katanaSheatheClip == null) katanaSheatheClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "katana_sheathe.wav");
        if (hitImpactClip == null) hitImpactClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "hit_impact.wav");
        if (hitCritClip == null) hitCritClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "hit_crit.wav");
        if (titanSlamClip == null) titanSlamClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "titan_slam.wav");
        if (dashWindClip == null) dashWindClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "dash_wind.wav");
        if (thunderStrikeClip == null) thunderStrikeClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "thunder_strike.wav");
        if (uiStoneClickClip == null) uiStoneClickClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "ui_stone_click.wav");

        if (enemyShootClip == null) enemyShootClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "enemy_shoot.wav");
        if (shardPickupClip == null) shardPickupClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "shard_pickup.wav");
        if (potionDrinkClip == null) potionDrinkClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "potion_drink.wav");
        if (chestOpenClip == null) chestOpenClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "chest_open.wav");
        if (portalSpawnClip == null) portalSpawnClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "portal_spawn.wav");
        if (eyeGlintClip == null) eyeGlintClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "eye_glint.wav");
        if (playerHurtClip == null) playerHurtClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "player_hurt.wav");
        if (bossDeathClip == null) bossDeathClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "boss_death.wav");
        if (bossWarningClip == null) bossWarningClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "boss_warning.wav");
        if (heavenlyAscensionClip == null) heavenlyAscensionClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "heavenly_ascension.wav");
        if (runePillarHumClip == null) runePillarHumClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(sfxPath + "rune_pillar_hum.wav");

        if (dungeonAmbienceClip == null) dungeonAmbienceClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(musicPath + "dungeon_ambience.wav");
        if (coastalAmbienceClip == null) coastalAmbienceClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(musicPath + "coastal_forest_ambience.wav");
        if (ominousAscensionClip == null) ominousAscensionClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(musicPath + "bgm_boss_ominous_ascension.wav");
        if (ominousAscensionClip == null) ominousAscensionClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(musicPath + "bgm_boss_ominous_ascension.mp3");

        if (ultiVoiceClip == null) ultiVoiceClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(voicePath + "ulti_voice.mp3");
        if (ultiVoiceClip == null) ultiVoiceClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(voicePath + "ulti_voice.wav");
        if (ultiVoiceClip == null) ultiVoiceClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(voicePath + "ulti_voice.ogg");
#endif

        // Buộc Unity load sẵn toàn bộ sóng âm vào RAM, triệt tiêu hoàn toàn độ trễ / khựng nhịp đầu tiên
        PreloadClipData(swordSlashClip);
        PreloadClipData(swordSlashHeavyClip);
        PreloadClipData(katanaSheatheClip);
        PreloadClipData(hitImpactClip);
        PreloadClipData(hitCritClip);
        PreloadClipData(titanSlamClip);
        PreloadClipData(dashWindClip);
        PreloadClipData(thunderStrikeClip);
        PreloadClipData(uiStoneClickClip);
        PreloadClipData(heavenlyAscensionClip);
        PreloadClipData(playerHurtClip);
        PreloadClipData(ominousAscensionClip);
    }

    private void PreloadClipData(AudioClip clip)
    {
        if (clip != null && clip.loadState != AudioDataLoadState.Loaded)
        {
            clip.LoadAudioData();
        }
    }

    public void PlayAmbience()
    {
        PlaySceneAmbience(SceneManager.GetActiveScene().name);
    }

    public void PlayBGM(AudioClip clip)
    {
        if (clip == null || musicSource == null) return;
        musicSource.clip = clip;
        musicSource.volume = MusicVolume * 0.45f;
        musicSource.Play();
    }

    public void StopBGM()
    {
        if (musicSource != null) musicSource.Stop();
    }

    /// <summary>
    /// Phát hiệu ứng âm thanh với Voice Pooling và Pitch Randomization chuẩn Action RPG
    /// </summary>
    public void PlaySFX(AudioClip clip, float volume = 1f, float pitchJitter = 0.08f)
    {
        if (clip == null || sfxPool == null || sfxPool.Length == 0) return;

        AudioSource src = sfxPool[sfxPoolIndex];
        sfxPoolIndex = (sfxPoolIndex + 1) % sfxPool.Length;

        if (src != null)
        {
            src.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
            src.PlayOneShot(clip, SFXVolume * volume);
        }
    }

    public void PlayVoice(AudioClip clip, float volume = 1.35f)
    {
        if (clip == null || voiceSource == null) return;
        voiceSource.pitch = 1f;
        voiceSource.PlayOneShot(clip, SFXVolume * volume);
    }

    public void PlayUltiVoice()
    {
        AutoLoadClips();
        if (ultiVoiceClip != null)
        {
            Debug.Log("<color=green>[VOICE]</color> Đang phát giọng lồng tiếng Tuyệt Kỹ của nhân vật!");
            PlayVoice(ultiVoiceClip, 1.4f);
        }
        else
        {
            PlayPortalSpawn();
        }
    }

    /// <summary>
    /// Âm thanh vung kiếm biến thiên theo nhịp Combo (Combo Step 0, 1: chém nhanh; 2+: chém nặng)
    /// </summary>
    public void PlaySwordSlash(int comboStep = 0)
    {
        AutoLoadClips();
        if (comboStep >= 2 && swordSlashHeavyClip != null)
        {
            PlaySFX(swordSlashHeavyClip, 1.05f, 0.06f);
        }
        else if (swordSlashClip != null)
        {
            float pitchOffset = (comboStep == 1) ? 0.08f : -0.04f;
            PlaySFX(swordSlashClip, 0.95f, 0.12f);
        }
        else
        {
            PlaySynthFallback(380f, 0.07f);
        }
        SurvivalResourceHarvester.NotifyPlayerAttack();
    }

    public void PlaySwordSlash() => PlaySwordSlash(0);
    public void PlaySwordWhoosh() => PlaySwordSlash(0);
    public void PlayAttackSwipe() => PlaySwordSlash(0);

    private float lastHitImpactTime = 0f;

    /// <summary>
    /// Âm thanh chém trúng đích: Chém trúng thịt bình thường hoặc đòn chém nặng.
    /// ĐÃ BỎ HOÀN TOÀN âm thanh chí mạng theo yêu cầu.
    /// </summary>
    public void PlayHitImpact(bool isCrit = false, bool isHeavy = false)
    {
        // Chống nghẽn Audio Thread khi chém quét trúng 10-20 quái cùng 1 frame
        if (!isHeavy && Time.unscaledTime - lastHitImpactTime < 0.04f) return;
        lastHitImpactTime = Time.unscaledTime;

        AutoLoadClips();
        if (isHeavy && titanSlamClip != null)
        {
            PlaySFX(titanSlamClip, 1.15f, 0.05f); // Đòn chém nặng / nện búa
        }
        else if (hitImpactClip != null)
        {
            PlaySFX(hitImpactClip, 1.05f, 0.10f); // Chém trúng bình thường
        }
        else
        {
            PlaySynthFallback(250f, 0.09f);
        }
    }

    public void PlayHitImpact() => PlayHitImpact(false, false);
    public void PlayCritImpact() => PlayHitImpact(false, false); // Đã bỏ âm thanh chí mạng hoàn toàn

    /// <summary>
    /// Tiếng tra kiếm Katana "Ching!" của Ronin
    /// </summary>
    public void PlayKatanaSheathe()
    {
        AutoLoadClips();
        if (katanaSheatheClip != null) PlaySFX(katanaSheatheClip, 1.15f, 0.02f);
    }

    /// <summary>
    /// Tiếng dậm đất / búa nện rung chuyển của Titan
    /// </summary>
    public void PlayTitanSlam()
    {
        AutoLoadClips();
        if (titanSlamClip != null) PlaySFX(titanSlamClip, 1.25f, 0.04f);
        else PlayHitImpact();
    }

    /// <summary>
    /// Tiếng lướt xé gió tốc độ cao
    /// </summary>
    public void PlayDash()
    {
        AutoLoadClips();
        if (dashWindClip != null) PlaySFX(dashWindClip, 0.95f, 0.12f);
        else PlaySwordSlash();
    }

    /// <summary>
    /// Tiếng giật sét lôi đình lan truyền
    /// </summary>
    public void PlayChainLightning()
    {
        AutoLoadClips();
        if (thunderStrikeClip != null) PlaySFX(thunderStrikeClip, 1.1f, 0.05f);
        else PlaySwordSlash();
    }

    public void PlayEnemyShoot()
    {
        AutoLoadClips();
        if (enemyShootClip != null) PlaySFX(enemyShootClip, 0.75f, 0.1f);
        else PlaySynthFallback(480f, 0.08f);
    }

    public void PlayShardPickup()
    {
        AutoLoadClips();
        if (shardPickupClip != null)
        {
            if (Time.time - lastShardTime < 0.25f)
            {
                consecutiveShards = Mathf.Min(consecutiveShards + 1, 8);
            }
            else
            {
                consecutiveShards = 0;
            }
            lastShardTime = Time.time;

            float pitchBonus = consecutiveShards * 0.05f;
            PlaySFX(shardPickupClip, 0.9f, 0.04f);
        }
        else
        {
            PlaySynthFallback(1350f, 0.12f);
        }
    }

    public void PlayPotionDrink()
    {
        AutoLoadClips();
        if (potionDrinkClip != null) PlaySFX(potionDrinkClip, 1.0f, 0.05f);
        else PlaySynthFallback(750f, 0.15f);
    }

    public void PlayChestOpen()
    {
        AutoLoadClips();
        if (chestOpenClip != null) PlaySFX(chestOpenClip, 1.0f, 0.04f);
        else PlaySynthFallback(700f, 0.12f);
    }

    public void PlayEyeFlareGlint()
    {
        AutoLoadClips();
        if (eyeGlintClip != null) PlaySFX(eyeGlintClip, 1.35f, 0.02f);
        else PlayPortalSpawn();
    }

    public void PlayHeavenlyAscension()
    {
        AutoLoadClips();
        if (heavenlyAscensionClip != null) PlaySFX(heavenlyAscensionClip, 1.15f, 0.0f);
        else PlaySynthFallback(1200f, 0.5f);
    }

    public void PlayPortalSpawn()
    {
        AutoLoadClips();
        if (portalSpawnClip != null) PlaySFX(portalSpawnClip, 1.1f, 0.02f);
        else PlaySynthFallback(500f, 0.3f);
    }

    public void PlayPlayerHurt()
    {
        AutoLoadClips();
        if (playerHurtClip != null) PlaySFX(playerHurtClip, 1.0f, 0.08f);
        else PlaySynthFallback(200f, 0.12f);
    }

    public void PlayBossDeath()
    {
        AutoLoadClips();
        if (bossDeathClip != null) PlaySFX(bossDeathClip, 1.25f, 0.05f);
        else PlaySynthFallback(140f, 0.45f);
    }

    public void PlayBossWarning()
    {
        // ĐÃ BỎ HOÀN TOÀN âm thanh vùng cảnh báo của boss khỏi dự án theo yêu cầu
    }

    public void PlayMenuHover()
    {
        AutoLoadClips();
        AudioClip clip = (uiStoneClickClip != null) ? uiStoneClickClip : shardPickupClip;
        if (clip != null)
        {
            if (uiSource != null)
            {
                uiSource.pitch = 1f + Random.Range(-0.05f, 0.05f);
                uiSource.PlayOneShot(clip, SFXVolume * 0.45f);
            }
            else PlaySFX(clip, 0.45f, 0.05f);
        }
    }

    public void PlayButtonClick()
    {
        AutoLoadClips();
        AudioClip clip = (uiStoneClickClip != null) ? uiStoneClickClip : shardPickupClip;
        if (clip != null)
        {
            if (uiSource != null)
            {
                uiSource.pitch = 1f + Random.Range(-0.06f, 0.06f);
                uiSource.PlayOneShot(clip, SFXVolume * 0.85f);
            }
            else PlaySFX(clip, 0.85f, 0.06f);
        }
    }

    public void PlayMenuOpen()
    {
        AutoLoadClips();
        if (chestOpenClip != null)
        {
            if (uiSource != null)
            {
                uiSource.pitch = 1f + Random.Range(-0.05f, 0.05f);
                uiSource.PlayOneShot(chestOpenClip, SFXVolume * 0.8f);
            }
            else PlaySFX(chestOpenClip, 0.8f, 0.05f);
        }
    }

    public void PlayMenuClose()
    {
        AutoLoadClips();
        if (chestOpenClip != null)
        {
            if (uiSource != null)
            {
                uiSource.pitch = 1f - 0.1f;
                uiSource.PlayOneShot(chestOpenClip, SFXVolume * 0.6f);
            }
            else PlaySFX(chestOpenClip, 0.6f, -0.1f);
        }
    }

    public void PlayItemPickup() => PlayShardPickup();
    public void PlayGemSocket() => PlayShardPickup();
    public void PlayCoin() => PlayShardPickup();
    public void PlayButtonBack() => PlayMenuClose();
    public void PlayUpgradeSuccess() => PlayHeavenlyAscension();
    public void PlayUpgradeFail() => PlayPlayerHurt();
    public void PlayError() => PlayUpgradeFail();
    public void PlayChestBreak() => PlayChestOpen();
    public void PlayShrineInteract() => PlayHeavenlyAscension();
    public void PlayPortalEnter() => PlayPortalSpawn();
    public void PlayBarrierBreak() => PlayChestOpen();
    public void PlayVictory() => PlayHeavenlyAscension();
    public void PlayGameOver() => PlayBossDeath();
    public void PlayAttack() => PlaySwordSlash();
    public void PlayUltiSFX() => PlayHeavenlyAscension();
    public void PlayBossRoar() { }
    public void PlayBossSlam() => PlayHitImpact(false, true);
    public void PlayBossSkill() { }
    public void PlayParrySuccess() => PlayHitImpact(false, true);
    public void PlayShieldDeflect() => PlayHitImpact(false, true);
    public void PlayBattleHorn() => PlayBossWarning();

    private void PlaySynthFallback(float frequency, float duration)
    {
        if (sfxPool == null || sfxPool.Length == 0) return;
        AudioSource src = sfxPool[sfxPoolIndex];
        if (src == null || !src.enabled) return;

        int sampleRate = 44100;
        int sampleCount = Mathf.CeilToInt(sampleRate * duration);
        float[] samples = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            float envelope = Mathf.Clamp01(1.0f - (t / duration));
            samples[i] = Mathf.Sin(2 * Mathf.PI * frequency * t) * envelope * 0.25f;
        }

        AudioClip clip = AudioClip.Create("SynthBeep", sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        src.PlayOneShot(clip, SFXVolume);
    }

    public static SoundManager EnsureInstance()
    {
        if (Instance == null)
        {
            var existing = Object.FindAnyObjectByType<SoundManager>();
            if (existing != null)
            {
                Instance = existing;
            }
            else
            {
                GameObject soundObj = new GameObject("SoundManager");
                Instance = soundObj.AddComponent<SoundManager>();
            }
        }
        return Instance;
    }
}
