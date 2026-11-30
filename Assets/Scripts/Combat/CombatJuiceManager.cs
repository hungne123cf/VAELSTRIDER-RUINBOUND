using System.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// CombatJuiceManager: Quản lý các hiệu ứng thỏa mãn xúc giác chiến đấu (Combat Juice)
/// - Né Hoàn Hảo (Perfect Evade & Bullet-Time / Slow Motion)
/// - Cường hóa Phản kích (Riposte Critical Empower)
/// - Trọng lực đòn đánh (Hit-Stop / Micro-freeze khi chém trúng quái)
/// Chuẩn di động 60fps, Zero-Bug, 100% Offline.
/// </summary>
public class CombatJuiceManager : MonoBehaviour
{
    public static CombatJuiceManager Instance { get; private set; }

    [Header("Perfect Evade Settings")]
    [SerializeField] private float bulletTimeScale = 0.22f;
    [SerializeField] private float bulletTimeRealDuration = 0.55f;
    [SerializeField] private float riposteBuffDuration = 4.0f;
    [SerializeField] private float perfectEvadeCooldown = 0.5f;

    private float lastPerfectEvadeTime = -10f;
    private bool isRiposteEmpowered = false;
    private float riposteEmpoweredTimer = 0f;
    private Coroutine bulletTimeRoutine = null;
    private Coroutine hitStopRoutine = null;

    private static Sprite ringSpriteCache = null;

    public bool IsRiposteEmpowered => isRiposteEmpowered;

    public static CombatJuiceManager EnsureInstance()
    {
        if (Instance == null)
        {
            var existing = FindAnyObjectByType<CombatJuiceManager>();
            if (existing != null)
            {
                Instance = existing;
            }
            else
            {
                GameObject go = new GameObject("[CombatJuiceManager]");
                Instance = go.AddComponent<CombatJuiceManager>();
                if (Application.isPlaying)
                {
                    DontDestroyOnLoad(go);
                }
            }
        }
        return Instance;
    }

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
    }

    void Update()
    {
        if (isRiposteEmpowered)
        {
            riposteEmpoweredTimer -= Time.unscaledDeltaTime;
            if (riposteEmpoweredTimer <= 0f)
            {
                isRiposteEmpowered = false;
            }
        }
    }

    /// <summary>
    /// Kích hoạt Né Hoàn Hảo khi người chơi lướt qua đòn đánh của kẻ địch
    /// </summary>
    public void TriggerPerfectEvade(Vector3 playerPos, Vector2 facingDir)
    {
        if (Time.unscaledTime - lastPerfectEvadeTime < perfectEvadeCooldown) return;
        lastPerfectEvadeTime = Time.unscaledTime;

        // 1. Kích hoạt hiệu ứng cường hóa phản kích
        isRiposteEmpowered = true;
        riposteEmpoweredTimer = riposteBuffDuration;

        // 2. Hồi ngay 30% năng lượng / thể lực nếu có hệ thống Energy
        var energySys = PlayerEnergySystem.Instance ?? FindAnyObjectByType<PlayerEnergySystem>();
        if (energySys != null)
        {
            energySys.RestoreEnergy(35f);
        }

        // 3. Hiệu ứng âm thanh giòn giã
        var sm = SoundManager.EnsureInstance();
        if (sm != null)
        {
            sm.PlayParrySuccess();
            sm.PlayEyeFlareGlint();
        }

        // 4. Hiển thị chữ nổi bay lên cực đẹp
        string text = LocalizationManager.T("NÉ HOÀN HẢO!", "PERFECT EVADE!");
        DamagePopup.CreateText(playerPos + Vector3.up * 1.6f, text, new Color(0.15f, 1f, 0.95f, 1f));

        // Keystone: BÓNG MA CUỒNG PHONG (Phantom Gale Riposte)
        if (SanctuaryTalentManager.HasKeystone(SanctuaryTalentManager.KEYSTONE_GALE_PHANTOM))
        {
            if (energySys != null) energySys.RestoreEnergy(100f);
            TriggerPhantomTornadoBurst(playerPos);
        }

        // 5. Hiệu ứng vòng sóng xung kích mở rộng & vệt sáng
        SpawnEvadeShockwave(playerPos);

        // 6. Làm chậm thời gian Bullet Time (Slow-motion)
        TriggerBulletTime(bulletTimeScale, bulletTimeRealDuration);
    }

    /// <summary>
    /// Kích hoạt Bullet-Time (Làm chậm thế giới xung quanh)
    /// </summary>
    public void TriggerBulletTime(float targetScale, float realDuration)
    {
        if (bulletTimeRoutine != null)
        {
            StopCoroutine(bulletTimeRoutine);
        }
        bulletTimeRoutine = StartCoroutine(BulletTimeRoutine(targetScale, realDuration));
    }

    private IEnumerator BulletTimeRoutine(float targetScale, float realDuration)
    {
        // Tránh làm chậm nếu game đang trong menu pause hoặc cutscene
        if (Time.timeScale <= 0f) yield break;

        float originalScale = 1.0f;
        Time.timeScale = targetScale;
        Time.fixedDeltaTime = 0.02f * Time.timeScale;

        float elapsed = 0f;
        while (elapsed < realDuration)
        {
            if (Time.timeScale <= 0.001f) yield break; // Player mở pause menu
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        // Trả dần tốc độ về 1.0f mượt mà
        float restoreTime = 0.15f;
        float restoreElapsed = 0f;
        while (restoreElapsed < restoreTime)
        {
            if (Time.timeScale <= 0.001f) yield break;
            restoreElapsed += Time.unscaledDeltaTime;
            Time.timeScale = Mathf.Lerp(targetScale, originalScale, restoreElapsed / restoreTime);
            Time.fixedDeltaTime = 0.02f * Time.timeScale;
            yield return null;
        }

        Time.timeScale = originalScale;
        Time.fixedDeltaTime = 0.02f;
        bulletTimeRoutine = null;
    }

    /// <summary>
    /// Kích hoạt Hit-Stop (Khựng hình micro-freeze khi vũ khí chém trúng giáp quái)
    /// </summary>
    public void TriggerHitStop(bool isCritical, bool isHeavy)
    {
        // Chỉ kích hoạt khi game không bị dừng và không đang trong Bullet Time sâu
        if (Time.timeScale < 0.8f) return;

        float duration = isHeavy ? 0.06f : (isCritical ? 0.045f : 0.025f);
        if (hitStopRoutine != null) StopCoroutine(hitStopRoutine);
        hitStopRoutine = StartCoroutine(HitStopRoutine(duration));
    }

    private IEnumerator HitStopRoutine(float realDuration)
    {
        float prevScale = Time.timeScale;
        Time.timeScale = 0.03f;
        yield return new WaitForSecondsRealtime(realDuration);
        if (Time.timeScale > 0f) // Chỉ phục hồi nếu game không bị pause
        {
            Time.timeScale = prevScale;
        }
        hitStopRoutine = null;
    }

    /// <summary>
    /// Tiêu hao trạng thái Riposte Empowered cho đòn đánh kế tiếp (tăng 100% crit chance)
    /// </summary>
    public bool ConsumeRiposteEmpower()
    {
        if (isRiposteEmpowered)
        {
            isRiposteEmpowered = false;
            return true;
        }
        return false;
    }

    private void SpawnEvadeShockwave(Vector3 position)
    {
        GameObject waveObj = new GameObject("FX_EvadeShockwave");
        waveObj.transform.position = position + new Vector3(0f, 0.4f, 0f);

        var sr = waveObj.AddComponent<SpriteRenderer>();
        sr.sprite = GetOrCreateRingSprite();
        sr.color = new Color(0.2f, 1f, 0.95f, 0.9f);
        sr.sortingOrder = 3100;

        var light = waveObj.AddComponent<Light2D>();
        if (light != null)
        {
            light.lightType = Light2D.LightType.Point;
            light.color = new Color(0.2f, 1f, 0.95f);
            light.intensity = 2.2f;
            light.pointLightInnerRadius = 0.4f;
            light.pointLightOuterRadius = 3.5f;
        }

        StartCoroutine(ShockwaveExpandFade(waveObj, sr, light));
    }

    private IEnumerator ShockwaveExpandFade(GameObject go, SpriteRenderer sr, Light2D light)
    {
        float duration = 0.35f;
        float elapsed = 0f;
        Vector3 startScale = Vector3.one * 0.4f;
        Vector3 targetScale = Vector3.one * 2.8f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            if (go != null)
            {
                go.transform.localScale = Vector3.Lerp(startScale, targetScale, Mathf.Sin(t * Mathf.PI * 0.5f));
            }
            if (sr != null)
            {
                sr.color = new Color(0.2f, 1f, 0.95f, Mathf.Lerp(0.9f, 0f, t));
            }
            if (light != null)
            {
                light.intensity = Mathf.Lerp(2.2f, 0f, t);
            }
            yield return null;
        }

        if (go != null) Destroy(go);
    }

    private static Sprite GetOrCreateRingSprite()
    {
        if (ringSpriteCache != null) return ringSpriteCache;

        int size = 128;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        float radius = size * 0.44f;
        float thickness = size * 0.08f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), center);
                float diff = Mathf.Abs(dist - radius);
                if (diff < thickness)
                {
                    float alpha = Mathf.Clamp01(1f - (diff / thickness));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
                else
                {
                    tex.SetPixel(x, y, Color.clear);
                }
            }
        }
        tex.Apply();
        ringSpriteCache = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        return ringSpriteCache;
    }

    /// <summary>
    /// Keystone BÓNG MA CUỒNG PHONG: Nổ lốc xoáy sát thương diện rộng khi né hoàn hảo
    /// </summary>
    public void TriggerPhantomTornadoBurst(Vector3 center)
    {
        Collider2D[] colliders = Physics2D.OverlapCircleAll(center, 3.8f);
        int hitCount = 0;
        foreach (var col in colliders)
        {
            if (col == null || col.CompareTag("Player")) continue;
            var dmg = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
            if (dmg != null && !(dmg is PlayerHealth))
            {
                dmg.TakeDamage(180);
                hitCount++;
            }
        }

        DamagePopup.CreateText(center + Vector3.up * 2.2f, LocalizationManager.T("🌀 LỐC BÓNG MA (180 DMG)!", "🌀 PHANTOM VORTEX!"), new Color(0.2f, 0.95f, 0.55f));
        SoundManager.EnsureInstance()?.PlaySwordSlash(2);
    }

    /// <summary>
    /// Keystone SIÊU TÂN TINH: Triệu hồi sao băng tinh tú giáng xuống kẻ địch
    /// </summary>
    public void TriggerAstralMeteors(Vector3 center)
    {
        Collider2D[] colliders = Physics2D.OverlapCircleAll(center, 7.5f);
        int count = 0;
        foreach (var col in colliders)
        {
            if (count >= 3) break;
            if (col == null || col.CompareTag("Player")) continue;
            var dmg = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
            if (dmg != null && !(dmg is PlayerHealth))
            {
                dmg.TakeDamage(120);
                DamagePopup.Create(col.transform.position + Vector3.up * 0.8f, 120, DamageType.Magic, isCritical: true);
                count++;
            }
        }

        if (count > 0)
        {
            DamagePopup.CreateText(center + Vector3.up * 2.4f, LocalizationManager.T("🌠 SIÊU TÂN TINH!", "🌠 SUPERNOVA!"), new Color(0.3f, 0.85f, 1f));
            SoundManager.EnsureInstance()?.PlayChainLightning();
        }
    }
}
