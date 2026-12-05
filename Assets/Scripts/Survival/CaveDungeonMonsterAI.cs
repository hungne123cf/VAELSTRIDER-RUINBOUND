using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Quái Hầm Ngục Hang Cổ (4 Loài theo 4 Đợt)
/// - Wave 1: FlyingEye (Mắt Bay — Cận chiến, đứng yên khi đánh)
/// - Wave 2: Goblin (Yêu Tinh Xạ Thủ — Đứng yên ném Bom vòng cung Bomb_sprite.png nổ AoE!)
/// - Wave 3: Mushroom (Nấm Độc — Cận chiến, đứng yên khi đánh)
/// - Wave 4: Skeleton (Chiến Binh Xương — Cận chiến, đứng yên khi đánh)
/// - Có hoạt ảnh ngã gục + tan biến khi chết; không trượt băng; thanh máu đặt cao thoáng trên đầu.
/// </summary>
public class CaveDungeonMonsterAI : MonoBehaviour, IDamageable, IEnemyHealth
{
    public enum MonsterType { FlyingEye = 0, Goblin = 1, Mushroom = 2, Skeleton = 3 }

    public int MaxHealth { get; private set; } = 150;
    public int CurrentHealth { get; private set; } = 150;
    public bool IsBoss => false;

    public void MultiplyHealth(float mult)
    {
        if (mult <= 0f) return;
        MaxHealth = Mathf.Max(20, Mathf.RoundToInt(MaxHealth * mult));
        CurrentHealth = Mathf.Clamp(Mathf.RoundToInt(CurrentHealth * mult), 1, MaxHealth);
    }

    private MonsterType monsterType;
    private bool isRangedBomber => monsterType == MonsterType.Goblin;
    private Rect arenaBounds;
    private Action<CaveDungeonMonsterAI> onDiedCallback;

    private Sprite[] animFrames;
    private Sprite[] bombFrames;
    private Transform visualTf;
    private SpriteRenderer sr;
    private Rigidbody2D rb;
    private Collider2D bodyCol;
    private Transform playerTf;

    private Transform hpBarFillTf;
    private GameObject hpBarRoot;

    private float moveSpeed = 3.2f;
    private float attackRange = 1.65f;
    private float meleeHitRadius = 2.15f;
    private float attackCooldown = 1.35f;
    private float attackTimer = 0.5f;
    private int attackDamage = 24;

    private bool isAttacking = false;
    private bool hasTriggeredHit = false;
    private float animTimer = 0f;
    private int animIdx = 0;
    private float stridePhase = 0f;
    private float flashTimer = 0f;
    private bool isDead = false;

    private static readonly Dictionary<string, Sprite[]> spriteCache = new Dictionary<string, Sprite[]>();
    private static Sprite solidPixel;

    public void Initialize(MonsterType type, Rect roomBounds, Action<CaveDungeonMonsterAI> onDied)
    {
        monsterType = type;
        arenaBounds = roomBounds;
        onDiedCallback = onDied;
        stridePhase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);

        gameObject.tag = "Enemy";
        int enemyLayer = LayerMask.NameToLayer("Enemy");
        if (enemyLayer >= 0) gameObject.layer = enemyLayer;

        ConfigureStatsByType();
        LoadSprites();

        GameObject visGo = new GameObject("Visual");
        visGo.transform.SetParent(transform, false);
        visualTf = visGo.transform;

        sr = visGo.AddComponent<SpriteRenderer>();
        if (animFrames != null && animFrames.Length > 0) sr.sprite = animFrames[0];
        visGo.AddComponent<AutoDepthSort>();

        rb = gameObject.AddComponent<Rigidbody2D>();
        rb.gravityScale = 0f;
        rb.constraints = RigidbodyConstraints2D.FreezeRotation;
        rb.linearDamping = 12f;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

        var col = gameObject.AddComponent<CircleCollider2D>();
        col.radius = 0.46f;
        bodyCol = col;

        BuildMiniHpBar();
        attackTimer = UnityEngine.Random.Range(0.35f, 0.9f);
    }

    private void ConfigureStatsByType()
    {
        switch (monsterType)
        {
            case MonsterType.FlyingEye:
                MaxHealth = 150; CurrentHealth = 150;
                moveSpeed = 3.9f; attackRange = 1.60f; meleeHitRadius = 2.10f;
                attackCooldown = 1.25f; attackDamage = 24;
                break;
            case MonsterType.Goblin:
                // Xạ thủ đứng yên ném bom vòng cung!
                MaxHealth = 190; CurrentHealth = 190;
                moveSpeed = 3.0f; attackRange = 10.5f; meleeHitRadius = 1.55f;
                attackCooldown = 2.15f; attackDamage = 34;
                break;
            case MonsterType.Mushroom:
                MaxHealth = 260; CurrentHealth = 260;
                moveSpeed = 2.7f; attackRange = 1.65f; meleeHitRadius = 2.20f;
                attackCooldown = 1.35f; attackDamage = 36;
                break;
            case MonsterType.Skeleton:
                MaxHealth = 320; CurrentHealth = 320;
                moveSpeed = 3.3f; attackRange = 1.75f; meleeHitRadius = 2.30f;
                attackCooldown = 1.15f; attackDamage = 42;
                break;
        }
    }

    private void LoadSprites()
    {
        string baseDir = "Enemies/Survival/CaveDungeon/";
        switch (monsterType)
        {
            case MonsterType.FlyingEye: animFrames = LoadCached(baseDir + "eye_sheet"); break;
            case MonsterType.Goblin:
                animFrames = LoadCached(baseDir + "goblin_sheet");
                bombFrames = LoadCached(baseDir + "goblin_proj");
                break;
            case MonsterType.Mushroom:  animFrames = LoadCached(baseDir + "mushroom_sheet"); break;
            case MonsterType.Skeleton:  animFrames = LoadCached(baseDir + "skeleton_sheet"); break;
        }
    }

    private static Sprite[] LoadCached(string path)
    {
        if (spriteCache.TryGetValue(path, out Sprite[] arr)) return arr;
        arr = Resources.LoadAll<Sprite>(path);
        spriteCache[path] = arr;
        return arr;
    }

    private void BuildMiniHpBar()
    {
        if (solidPixel == null)
        {
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            tex.Apply();
            solidPixel = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2f);
        }

        hpBarRoot = new GameObject("HPBar");
        hpBarRoot.transform.SetParent(transform, false);
        hpBarRoot.transform.localPosition = new Vector3(0f, 1.38f, 0f); // Cao thoáng hẳn trên đầu quái

        var bg = new GameObject("Bg");
        bg.transform.SetParent(hpBarRoot.transform, false);
        bg.transform.localScale = new Vector3(1.1f, 0.14f, 1f);
        var bgSr = bg.AddComponent<SpriteRenderer>();
        bgSr.sprite = solidPixel;
        bgSr.color = new Color(0.08f, 0.06f, 0.10f, 0.85f);
        bgSr.sortingOrder = 15200;

        var fill = new GameObject("Fill");
        fill.transform.SetParent(hpBarRoot.transform, false);
        fill.transform.localScale = new Vector3(1.04f, 0.09f, 1f);
        var fSr = fill.AddComponent<SpriteRenderer>();
        fSr.sprite = solidPixel;
        fSr.color = new Color(0.90f, 0.24f, 0.24f, 1f);
        fSr.sortingOrder = 15201;
        hpBarFillTf = fill.transform;
    }

    private void Update()
    {
        if (isDead || Time.timeScale <= 0.001f) return;

        if (flashTimer > 0f)
        {
            flashTimer -= Time.deltaTime;
            sr.color = flashTimer > 0f ? new Color(1f, 0.45f, 0.45f, 1f) : Color.white;
        }

        if (playerTf == null)
        {
            var p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) playerTf = p.transform;
            else return;
        }

        if (PlayerHealth.IsPlayerDead)
        {
            rb.linearVelocity = Vector2.zero;
            ResetVisualPose();
            return;
        }

        Vector2 toPlayer = (Vector2)(playerTf.position - transform.position);
        float dist = toPlayer.magnitude;
        sr.flipX = toPlayer.x < -0.05f;

        if (!isAttacking)
        {
            attackTimer -= Time.deltaTime;

            if (dist > attackRange)
            {
                // Mở khóa di chuyển để tiến lại gần tầm đánh
                rb.constraints = RigidbodyConstraints2D.FreezeRotation;
                rb.linearVelocity = toPlayer.normalized * moveSpeed;

                stridePhase += Time.deltaTime * (moveSpeed * 3.4f);
                float hop = Mathf.Abs(Mathf.Sin(stridePhase)) * (monsterType == MonsterType.FlyingEye ? 0.24f : 0.16f);
                float tilt = Mathf.Sin(stridePhase) * 6.5f;
                float stretch = 1f + Mathf.Abs(Mathf.Sin(stridePhase)) * 0.06f;

                visualTf.localPosition = new Vector3(0f, hop, 0f);
                visualTf.localRotation = Quaternion.Euler(0f, 0f, tilt);
                visualTf.localScale = new Vector3(1f / stretch, stretch, 1f);

                if (animFrames != null && animFrames.Length > 0)
                {
                    int runCycle = Mathf.Min(3, animFrames.Length);
                    sr.sprite = animFrames[((int)(stridePhase * 0.85f)) % runCycle];
                }
            }
            else
            {
                // Đã vào tầm đánh (cả cận chiến lẫn Goblin xạ thủ) -> ĐỨNG YÊN 1 CHỖ, không xê dịch!
                rb.linearVelocity = Vector2.zero;
                rb.constraints = RigidbodyConstraints2D.FreezeAll;
                ResetVisualPose();

                if (attackTimer <= 0f)
                {
                    isAttacking = true;
                    hasTriggeredHit = false;
                    animIdx = 0;
                    animTimer = 0f;
                }
            }

            Vector3 p = transform.position;
            p.x = Mathf.Clamp(p.x, arenaBounds.xMin, arenaBounds.xMax);
            p.y = Mathf.Clamp(p.y, arenaBounds.yMin, arenaBounds.yMax);
            transform.position = p;
        }
        else
        {
            // Khóa cứng vị trí 100% khi đang tung đòn đánh / ném bom
            rb.linearVelocity = Vector2.zero;
            rb.constraints = RigidbodyConstraints2D.FreezeAll;
            ResetVisualPose();

            if (animFrames == null || animFrames.Length == 0)
            {
                TriggerAttackImpact();
                EndAttack();
                return;
            }

            animTimer += Time.deltaTime * (isRangedBomber ? 11f : 13f);
            int nextIdx = (int)animTimer;
            int hitFrame = Mathf.Max(1, (animFrames.Length * 2) / 3);

            if (!hasTriggeredHit && nextIdx >= hitFrame)
            {
                hasTriggeredHit = true;
                TriggerAttackImpact();
            }

            if (nextIdx >= animFrames.Length)
            {
                EndAttack();
            }
            else if (nextIdx != animIdx)
            {
                animIdx = nextIdx;
                sr.sprite = animFrames[animIdx];
            }
        }
    }

    private void ResetVisualPose()
    {
        if (visualTf == null) return;
        visualTf.localPosition = Vector3.zero;
        visualTf.localRotation = Quaternion.identity;
        visualTf.localScale = Vector3.one;
    }

    private void EndAttack()
    {
        isAttacking = false;
        attackTimer = attackCooldown + UnityEngine.Random.Range(-0.15f, 0.25f);
        animIdx = 0;
        animTimer = 0f;
        ResetVisualPose();
    }

    private void TriggerAttackImpact()
    {
        if (playerTf == null || PlayerHealth.IsPlayerDead) return;

        if (isRangedBomber)
        {
            // Goblin ném Bom vòng cung từ asset Bomb_sprite.png (goblin_proj)
            GameObject bombGo = new GameObject("GoblinLobbedBomb");
            bombGo.transform.position = transform.position + new Vector3(sr.flipX ? -0.45f : 0.45f, 0.45f, 0f);
            var bomb = bombGo.AddComponent<GoblinLobbedBomb>();
            bomb.Launch(playerTf.position, attackDamage, meleeHitRadius, bombFrames);
        }
        else
        {
            // Đòn cận chiến trực diện
            float dist = Vector2.Distance(transform.position, playerTf.position);
            if (dist > meleeHitRadius) return;

            var pc = playerTf.GetComponent<PlayerController>();
            if (pc != null && pc.IsDashing()) return;

            var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
            if (ph != null && !ph.IsDead && !ph.isInvulnerable)
            {
                ph.TakeDamage(attackDamage);
                if (SoundManager.Instance != null) SoundManager.Instance.PlayPlayerHurt();
            }
        }
    }

    public void TakeDamage(int damage)
    {
        if (isDead || damage <= 0) return;

        CurrentHealth = Mathf.Max(0, CurrentHealth - damage);
        flashTimer = 0.14f;

        DamagePopup.CreateText(transform.position + new Vector3(UnityEngine.Random.Range(-0.3f, 0.3f), 1.25f, 0f),
            $"-{damage}", new Color(1f, 0.88f, 0.52f));

        if (hpBarFillTf != null)
        {
            float ratio = Mathf.Clamp01((float)CurrentHealth / Mathf.Max(1, MaxHealth));
            hpBarFillTf.localScale = new Vector3(1.04f * ratio, 0.09f, 1f);
            hpBarFillTf.localPosition = new Vector3(-0.52f * (1f - ratio), 0f, 0f);
        }

        if (CurrentHealth <= 0)
        {
            StartCoroutine(DeathAnimationRoutine());
        }
    }

    private IEnumerator DeathAnimationRoutine()
    {
        isDead = true;
        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.constraints = RigidbodyConstraints2D.FreezeAll;
        }
        if (bodyCol != null) bodyCol.enabled = false;
        if (hpBarRoot != null) hpBarRoot.SetActive(false);

        onDiedCallback?.Invoke(this);

        float knockDir = sr.flipX ? 1f : -1f;
        float t = 0f;
        const float dur = 0.45f;
        Vector3 startPos = visualTf.localPosition;
        while (t < dur)
        {
            t += Time.deltaTime;
            float u = Mathf.Clamp01(t / dur);
            visualTf.localPosition = startPos + new Vector3(knockDir * u * 0.45f, -u * 0.22f, 0f);
            visualTf.localRotation = Quaternion.Euler(0f, 0f, -knockDir * u * 82f);
            visualTf.localScale = new Vector3(1f + u * 0.15f, 1f - u * 0.35f, 1f);
            sr.color = new Color(1f, 0.45f, 0.45f, 1f - u);
            yield return null;
        }

        Destroy(gameObject);
    }
}

/// <summary>
/// Bom ném vòng cung riêng cho Goblin (dùng đúng 19 frame Bomb_sprite.png: bay vòng cung -> phát nổ AoE!).
/// </summary>
public class GoblinLobbedBomb : MonoBehaviour
{
    private Vector3 startPos;
    private Vector3 targetPos;
    private int damage;
    private float explodeRadius;
    private Sprite[] frames;
    private SpriteRenderer sr;
    private float flightTime = 0.65f;

    public void Launch(Vector3 target, int dmg, float radius, Sprite[] bombSprites)
    {
        startPos = transform.position;
        targetPos = target;
        damage = dmg;
        explodeRadius = radius;
        frames = bombSprites;

        sr = gameObject.AddComponent<SpriteRenderer>();
        if (frames != null && frames.Length > 0) sr.sprite = frames[0];
        sr.sortingOrder = 15320;

        StartCoroutine(FlyAndExplodeRoutine());
    }

    private IEnumerator FlyAndExplodeRoutine()
    {
        // Giai đoạn bay vòng cung (frames 0..8)
        float t = 0f;
        while (t < flightTime)
        {
            t += Time.deltaTime;
            float u = Mathf.Clamp01(t / flightTime);
            float arc = Mathf.Sin(u * Mathf.PI) * 1.85f;
            transform.position = Vector3.Lerp(startPos, targetPos, u) + new Vector3(0f, arc, 0f);

            if (frames != null && frames.Length >= 9)
                sr.sprite = frames[Mathf.Clamp((int)(u * 9f), 0, 8)];
            yield return null;
        }

        // Giai đoạn nổ AoE (frames 9..18)
        transform.position = targetPos;
        var p = GameObject.FindGameObjectWithTag("Player");
        if (p != null && !PlayerHealth.IsPlayerDead && Vector2.Distance(targetPos, p.transform.position) <= explodeRadius)
        {
            var pc = p.GetComponent<PlayerController>();
            if (pc == null || !pc.IsDashing())
            {
                var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
                if (ph != null && !ph.IsDead && !ph.isInvulnerable)
                {
                    ph.TakeDamage(damage);
                    if (SoundManager.Instance != null) SoundManager.Instance.PlayPlayerHurt();
                }
            }
        }

        if (frames != null && frames.Length > 9)
        {
            for (int f = 9; f < frames.Length; f++)
            {
                sr.sprite = frames[f];
                yield return new WaitForSeconds(0.045f);
            }
        }

        Destroy(gameObject);
    }
}

/// <summary>
/// Đạn hoạt ảnh nhẹ 60 FPS dùng cho Tay Tên Lửa của Boss Mecha-Stone Golem.
/// </summary>
public class CaveSimpleProjectile : MonoBehaviour
{
    private Vector2 velocity;
    private int damage;
    private Sprite[] frames;
    private float hitRadius;
    private float lifeTime;
    private float animTimer;
    private SpriteRenderer sr;
    private Transform playerTf;

    public void Launch(Vector2 dir, float speed, int dmg, Sprite[] animFrames, float radius, float maxLife, bool rotateTowardDir)
    {
        velocity = dir.normalized * speed;
        damage = dmg;
        frames = animFrames;
        hitRadius = radius;
        lifeTime = maxLife;

        sr = gameObject.AddComponent<SpriteRenderer>();
        if (frames != null && frames.Length > 0) sr.sprite = frames[0];
        sr.sortingOrder = 15300;

        if (rotateTowardDir)
        {
            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Euler(0f, 0f, angle);
        }

        var p = GameObject.FindGameObjectWithTag("Player");
        if (p != null) playerTf = p.transform;
    }

    private void Update()
    {
        if (Time.timeScale <= 0.001f) return;

        lifeTime -= Time.deltaTime;
        if (lifeTime <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        transform.position += (Vector3)(velocity * Time.deltaTime);

        if (frames != null && frames.Length > 1)
        {
            animTimer += Time.deltaTime * 14f;
            sr.sprite = frames[((int)animTimer) % frames.Length];
        }

        if (playerTf != null && !PlayerHealth.IsPlayerDead)
        {
            float dist = Vector2.Distance(transform.position, playerTf.position);
            if (dist <= hitRadius)
            {
                var pc = playerTf.GetComponent<PlayerController>();
                if (pc == null || !pc.IsDashing())
                {
                    var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
                    if (ph != null && !ph.IsDead && !ph.isInvulnerable)
                    {
                        ph.TakeDamage(damage);
                        if (SoundManager.Instance != null) SoundManager.Instance.PlayPlayerHurt();
                    }
                    Destroy(gameObject);
                }
            }
        }
    }
}
