using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Difficulty Enemy Affix System
/// Cơ chế áp dụng các Bất Lợi & Cường Hóa lên Quái vật và Boss theo Cấp độ:
/// - Chế độ KHÓ: 35% Quái sinh ra có Khiên Hộ Thể (giảm 35% sát thương nhận vào 5 đòn đầu).
/// - Chế độ CỰC KHÓ (Nightmare):
///   1. BẤT TỬ 3.0 GIÂY KHI HẤP HỐI (Death Defiance):
///      Khi máu quái tụt xuống dưới 20% hoặc dính đòn kết liễu, quái lập tức kích hoạt Khiên Bất Tử trong 3.0s,
///      miễn nhiễm 100% sát thương, phát sáng rực lửa và tăng tốc độ di chuyển để phản kích!
///   2. NỔ HUYẾT THIÊU (Corpse Explosion):
///      Khi quái chết, xác phát nổ sau 0.8s tạo vòng sát thương buộc người chơi phải Dash né tránh.
/// </summary>
[DisallowMultipleComponent]
public class DifficultyEnemyAffix : MonoBehaviour
{
    private static readonly Dictionary<int, DifficultyEnemyAffix> s_ActiveAffixes = new Dictionary<int, DifficultyEnemyAffix>();

    public static bool IsEnemyInvulnerable(GameObject enemy)
    {
        if (enemy == null) return false;
        int id = enemy.GetInstanceID();
        if (s_ActiveAffixes.TryGetValue(id, out var affix) && affix != null)
        {
            return affix.IsCurrentlyInvulnerable;
        }
        return false;
    }

    public static bool HasActiveVirtualShield(GameObject enemy)
    {
        if (enemy == null) return false;
        int id = enemy.GetInstanceID();
        if (s_ActiveAffixes.TryGetValue(id, out var affix) && affix != null)
        {
            return affix.IsShieldActive;
        }
        return false;
    }

    public static int ProcessDamage(GameObject enemy, int rawDamage)
    {
        if (enemy == null || rawDamage <= 0) return rawDamage;
        int id = enemy.GetInstanceID();
        if (s_ActiveAffixes.TryGetValue(id, out var affix) && affix != null)
        {
            return affix.ProcessIncomingDamage(rawDamage);
        }
        return rawDamage;
    }

    public static bool GetVirtualShield(GameObject enemy, out int curShield, out int maxShield)
    {
        curShield = 0;
        maxShield = 0;
        if (enemy == null) return false;
        int id = enemy.GetInstanceID();
        if (s_ActiveAffixes.TryGetValue(id, out var affix) && affix != null && affix.IsShieldActive)
        {
            curShield = affix.CurrentVirtualShield;
            maxShield = affix.MaxVirtualShield;
            return true;
        }
        return false;
    }

    public static DifficultyEnemyAffix Attach(GameObject enemy)
    {
        if (enemy == null) return null;
        if (GameDifficultyManager.CurrentDifficulty == GameDifficulty.Normal) return null;

        var existing = enemy.GetComponent<DifficultyEnemyAffix>();
        if (existing != null) return existing;

        return enemy.AddComponent<DifficultyEnemyAffix>();
    }

    // ─── GIÁP ẢO (VIRTUAL SHIELD) CHO QUÁI & BOSS Ở CHẾ ĐỘ KHÓ & SIÊU KHÓ ───
    private int maxVirtualShield = 0;
    private int currentVirtualShield = 0;
    public int CurrentVirtualShield => currentVirtualShield;
    public int MaxVirtualShield => maxVirtualShield;
    public bool IsShieldActive => currentVirtualShield > 0;

    private bool isElite = false;
    private int eliteShieldHits = 0;
    private bool hasTriggeredImmortality = false;
    private bool isCurrentlyInvulnerable = false;
    private float immortalityTimer = 0f;

    public bool IsCurrentlyInvulnerable => isCurrentlyInvulnerable;

    private GameObject shieldFXObj = null;
    private SpriteRenderer enemySr = null;
    private Color originalColor = Color.white;
    private bool isBoss = false;

    private IEnemyHealth cachedHealthComp = null;
    private BloodMonsterAI cachedBloodAi = null;
    private float checkHpTimer = 0f;

    void Awake()
    {
        s_ActiveAffixes[gameObject.GetInstanceID()] = this;
        enemySr = GetComponent<SpriteRenderer>() ?? GetComponentInChildren<SpriteRenderer>();
        if (enemySr != null) originalColor = enemySr.color;
        isBoss = EnemyHealthHelper.IsBossOrElite(gameObject);
        cachedHealthComp = GetComponent<IEnemyHealth>() ?? GetComponentInChildren<IEnemyHealth>();
        cachedBloodAi = GetComponent<BloodMonsterAI>() ?? GetComponentInChildren<BloodMonsterAI>();
    }

    void Start()
    {
        ConfigureDifficultyAffixes();
    }

    private void ConfigureDifficultyAffixes()
    {
        var diff = GameDifficultyManager.CurrentDifficulty;
        if (diff == GameDifficulty.Normal)
        {
            Destroy(this);
            return;
        }

        int maxHp = EnemyHealthHelper.GetMaxHealth(gameObject);
        if (maxHp <= 0) maxHp = 100;

        if (diff == GameDifficulty.Hard)
        {
            // CHẾ ĐỘ KHÓ: Quái có 25% Giáp Ảo, Boss có 35% Giáp Ảo
            float shieldRatio = isBoss ? 0.35f : 0.25f;
            maxVirtualShield = Mathf.Max(25, Mathf.RoundToInt(maxHp * shieldRatio));
            currentVirtualShield = maxVirtualShield;

            if (isBoss || Random.value < 0.35f)
            {
                isElite = true;
                eliteShieldHits = isBoss ? 8 : 4;
            }
        }
        else if (diff == GameDifficulty.Nightmare)
        {
            // CHẾ ĐỘ SIÊU KHÓ (NIGHTMARE): Quái có 50% Giáp Ảo, Boss có 65% Giáp Ảo
            float shieldRatio = isBoss ? 0.65f : 0.50f;
            maxVirtualShield = Mathf.Max(50, Mathf.RoundToInt(maxHp * shieldRatio));
            currentVirtualShield = maxVirtualShield;

            isElite = true;
            eliteShieldHits = isBoss ? 12 : 5;
        }
    }

    void Update()
    {
        if (Time.timeScale <= 0.001f) return;
        // ─── KỸ NĂNG PHÁ GIÁP ẢO CỦA BOSS Ở PHASE 2 CHẾ ĐỘ SIÊU KHÓ (NIGHTMARE) ───
        UpdateBossShieldBreaker();

        // Xử lý đếm ngược thời gian Bất Tử (3.0s)
        if (isCurrentlyInvulnerable)
        {
            immortalityTimer -= Time.deltaTime;

            // Hiệu ứng nhấp nháy phát sáng vàng/đỏ rực
            if (enemySr != null)
            {
                float t = Mathf.PingPong(Time.time * 6f, 1f);
                enemySr.color = Color.Lerp(Color.red, Color.yellow, t);
            }

            if (immortalityTimer <= 0f)
            {
                EndImmortality();
            }
            return;
        }

        // Kiểm tra máu quái để kích hoạt Bất Tử khi còn dưới 20% máu (Nightmare) - Throttled 0.2s tiết kiệm CPU
        if (GameDifficultyManager.HasImmortalityEffect && !hasTriggeredImmortality && !isBoss)
        {
            checkHpTimer -= Time.deltaTime;
            if (checkHpTimer <= 0f)
            {
                checkHpTimer = 0.20f;
                int curHp = 0;
                int maxHp = 100;
                if (cachedHealthComp != null)
                {
                    curHp = cachedHealthComp.CurrentHealth;
                    maxHp = cachedHealthComp.MaxHealth;
                }
                else if (cachedBloodAi != null)
                {
                    curHp = cachedBloodAi.currentHealth;
                    maxHp = cachedBloodAi.maxHealth;
                }
                else
                {
                    curHp = EnemyHealthHelper.GetCurrentHealth(gameObject);
                    maxHp = EnemyHealthHelper.GetMaxHealth(gameObject);
                }

                if (maxHp > 0 && ((float)curHp / maxHp) <= 0.22f)
                {
                    TriggerImmortality(3.0f);
                }
            }
        }
    }

    /// <summary>
    /// Kích hoạt trạng thái Bất Tử trong duration giây
    /// </summary>
    public void TriggerImmortality(float duration = 3.0f)
    {
        if (hasTriggeredImmortality) return;
        hasTriggeredImmortality = true;
        isCurrentlyInvulnerable = true;
        immortalityTimer = duration;

        // Tạo hiệu ứng Quả Cầu Năng Lượng Bất Tử bao quanh
        CreateShieldFX();

        // Tăng tốc độ quái để phản kích
        var rb = GetComponent<Rigidbody2D>();
        if (rb != null) rb.linearVelocity = rb.linearVelocity * 1.4f;

        if (SoundManager.Instance != null) SoundManager.Instance.PlayParrySuccess();
    }

    private void EndImmortality()
    {
        isCurrentlyInvulnerable = false;
        if (shieldFXObj != null) Destroy(shieldFXObj);
        if (enemySr != null) enemySr.color = originalColor;
    }

    /// <summary>
    /// Xử lý trừ sát thương qua Giáp Ảo (Virtual Shield), Khiên Giảm, hoặc Bất Tử
    /// </summary>
    public int ProcessIncomingDamage(int rawDamage)
    {
        if (isCurrentlyInvulnerable)
        {
            return 0;
        }

        // 1. HẤP THỤ BẰNG GIÁP ẢO (VIRTUAL SHIELD) Ở CHẾ ĐỘ KHÓ & SIÊU KHÓ
        if (currentVirtualShield > 0)
        {
            int absorbed = Mathf.Min(rawDamage, currentVirtualShield);
            currentVirtualShield -= absorbed;
            int remainingDamage = rawDamage - absorbed;

            // Hiển thị số sát thương trừ vào Giáp Ảo (dạng số gọn gàng màu xanh băng ánh kim, không kèm chữ)
            DamagePopup.CreateText(transform.position + Vector3.up * 0.9f, $"-{absorbed}", new Color(0.4f, 0.9f, 1f, 1f));
            if (SoundManager.Instance != null) SoundManager.Instance.PlayShieldDeflect();

            if (remainingDamage <= 0) return 0;
            rawDamage = remainingDamage;
        }

        // 2. Giảm trừ nếu có Khiên Hộ Thể (Elite Plating)
        if (eliteShieldHits > 0)
        {
            eliteShieldHits--;
            int mitigated = Mathf.RoundToInt(rawDamage * 0.65f); // Giảm 35% sát thương
            return Mathf.Max(1, mitigated);
        }

        return rawDamage;
    }

    private void CreateShieldFX()
    {
        if (shieldFXObj != null) return;
        shieldFXObj = new GameObject("ImmortalityShieldFX");
        shieldFXObj.transform.SetParent(transform, false);
        shieldFXObj.transform.localPosition = new Vector3(0f, 0.35f, 0f);
        shieldFXObj.transform.localScale = Vector3.one * 1.6f;

        var sr = shieldFXObj.AddComponent<SpriteRenderer>();
        sr.sprite = GetCircleSprite();
        sr.color = new Color(1f, 0.85f, 0.2f, 0.55f);
        sr.sortingOrder = (enemySr != null ? enemySr.sortingOrder + 2 : 25);
    }

    private void OnDestroy()
    {
        s_ActiveAffixes.Remove(gameObject.GetInstanceID());

        // CỰC KHÓ: Nổ Huyết Thiêu (Corpse Explosion) khi quái chết
        if (GameDifficultyManager.HasCorpseExplosion && gameObject.scene.isLoaded)
        {
            SpawnCorpseExplosion(transform.position);
        }
    }

    private void SpawnCorpseExplosion(Vector3 pos)
    {
        var expObj = new GameObject("CorpseExplosionHazard");
        expObj.transform.position = pos;
        var hazard = expObj.AddComponent<CorpseExplosionHazard>();
        hazard.Init(pos);
    }

    // ─── KỸ NĂNG PHÁ HẾT GIÁP ẢO CỦA BOSS Ở PHASE 2 CHẾ ĐỘ SIÊU KHÓ (NIGHTMARE) ───
    private float bossShieldBreakerTimer = 5.0f;

    private bool IsBossInPhase2()
    {
        var sk = GetComponent<SkeletonKingBossAI>() ?? GetComponentInParent<SkeletonKingBossAI>();
        if (sk != null) return sk.currentBossPhase == 2;

        var golem = GetComponent<ValleyGolemBossAI>() ?? GetComponentInParent<ValleyGolemBossAI>();
        if (golem != null) return golem.IsEnraged;

        var doppel = GetComponent<ShadowDoppelgangerBoss>() ?? GetComponentInParent<ShadowDoppelgangerBoss>();
        if (doppel != null) return doppel.CurrentPhase == 2 || (doppel.CurrentHealth > 0 && doppel.CurrentHealth <= doppel.MaxHealth * 0.5f);

        var blood = GetComponent<BloodMonsterAI>() ?? GetComponentInParent<BloodMonsterAI>();
        if (blood != null) return blood.isBoss && blood.currentBossPhase == 2;

        var bot = GetComponent<BotWheelAI>() ?? GetComponentInParent<BotWheelAI>();
        if (bot != null) return bot.isBoss && !bot.isClone && bot.CurrentBossPhase == 2;

        return false;
    }

    private void UpdateBossShieldBreaker()
    {
        if (!isBoss) return;
        if (GameDifficultyManager.CurrentDifficulty != GameDifficulty.Nightmare) return;

        // Chỉ ở Phase 2 thôi nhé
        if (!IsBossInPhase2()) return;

        bossShieldBreakerTimer -= Time.deltaTime;
        if (bossShieldBreakerTimer <= 0f)
        {
            bossShieldBreakerTimer = 5.0f; // Cooldown 5s

            var pHealth = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
            if (pHealth != null && !pHealth.IsDead)
            {
                // Dù player có bao nhiêu giáp ảo hay máu ảo đi nữa thì skill này của boss cũng trừ cái đó về 0
                if (pHealth.Player1WhiteShield > 0 || pHealth.CurrentVirtualHealth > 0)
                {
                    pHealth.WipeAllVirtualShields();

                    try { SoundManager.EnsureInstance()?.PlayBarrierBreak(); } catch { }
                    var cam = CameraFollow.Instance ?? FindAnyObjectByType<CameraFollow>();
                    if (cam != null) cam.Shake(0.28f, 0.40f);

                    SpawnShieldBreakerShockwave(pHealth.transform.position);
                }
            }
        }
    }

    private void SpawnShieldBreakerShockwave(Vector3 playerPos)
    {
        GameObject fxObj = new GameObject("BossShieldBreakerFX");
        fxObj.transform.position = playerPos;

        var sr = fxObj.AddComponent<SpriteRenderer>();
        sr.sprite = GetCircleSprite();
        sr.color = new Color(0.85f, 0.1f, 0.95f, 0.85f);
        sr.sortingOrder = 5500;
        fxObj.transform.localScale = Vector3.one * 0.4f;

        StartCoroutine(AnimateShieldBreakerFX(fxObj, sr));
    }

    private IEnumerator AnimateShieldBreakerFX(GameObject fxObj, SpriteRenderer sr)
    {
        float duration = 0.45f;
        float elapsed = 0f;
        Vector3 startScale = Vector3.one * 0.4f;
        Vector3 endScale = Vector3.one * 3.5f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            if (fxObj != null) fxObj.transform.localScale = Vector3.Lerp(startScale, endScale, t);
            if (sr != null) sr.color = Color.Lerp(new Color(0.85f, 0.1f, 0.95f, 0.85f), new Color(0.2f, 0f, 0.4f, 0f), t);
            yield return null;
        }

        if (fxObj != null) Destroy(fxObj);
    }

    private static Sprite _cachedCircleSprite;
    public static Sprite GetCircleSprite()
    {
        if (_cachedCircleSprite != null) return _cachedCircleSprite;
        int size = 64;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        float r = size * 0.45f;
        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), center);
                if (d <= r)
                {
                    float alpha = Mathf.SmoothStep(1f, 0f, (d - (r - 4f)) / 4f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
                else
                {
                    tex.SetPixel(x, y, Color.clear);
                }
            }
        }
        tex.Apply();
        _cachedCircleSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 32f);
        return _cachedCircleSprite;
    }
}

/// <summary>
/// Quả cầu cảnh báo nổ Huyết Thiêu trên mặt đất sau khi quái chết ở chế độ Cực Khó
/// </summary>
public class CorpseExplosionHazard : MonoBehaviour
{
    private Vector3 position;
    private float delayTimer = 0.80f;
    private SpriteRenderer sr;

    public void Init(Vector3 pos)
    {
        position = pos;
        transform.position = pos;
        sr = gameObject.AddComponent<SpriteRenderer>();
        sr.sprite = DifficultyEnemyAffix.GetCircleSprite();
        sr.color = new Color(0.95f, 0.15f, 0.25f, 0.40f);
        sr.sortingOrder = 5;
        transform.localScale = Vector3.one * 0.5f;
    }

    void Update()
    {
        if (Time.timeScale <= 0.001f) return;
        delayTimer -= Time.deltaTime;
        float progress = 1f - (delayTimer / 0.80f);
        transform.localScale = Vector3.Lerp(Vector3.one * 0.5f, Vector3.one * 2.2f, progress);

        if (sr != null)
        {
            sr.color = Color.Lerp(new Color(0.95f, 0.15f, 0.25f, 0.40f), new Color(1f, 0.9f, 0.2f, 0.95f), progress);
        }

        if (delayTimer <= 0f)
        {
            Explode();
        }
    }

    private void Explode()
    {
        // Gây sát thương lên người chơi và LÀM CHOÁNG nếu đứng trong vùng nổ ở chế độ Siêu Khó
        Collider2D[] hits = Physics2D.OverlapCircleAll(position, 2.0f);
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i] != null && hits[i].CompareTag("Player"))
            {
                var ph = hits[i].GetComponent<PlayerHealth>() ?? hits[i].GetComponentInParent<PlayerHealth>();
                if (ph != null)
                {
                    ph.TakeDamage(24);
                    DamagePopup.CreateText(hits[i].transform.position + Vector3.up * 1f, "-24", Color.red);
                }

                var pc = hits[i].GetComponent<PlayerController>() ?? hits[i].GetComponentInParent<PlayerController>();
                if (pc != null)
                {
                    pc.ApplyStun(1.0f); // Làm choáng player 1.0 giây theo yêu cầu!
                }
            }
        }

        if (SoundManager.Instance != null) SoundManager.Instance.PlayCritImpact();
        var cam = Object.FindAnyObjectByType<CameraFollow>();
        if (cam != null) cam.Shake(0.18f, 0.25f);

        Destroy(gameObject);
    }
}
