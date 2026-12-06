using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Survival Creature AI (Gobu & Goru)
/// Quái vật thế giới mở cho chế độ Sinh Tồn Khám Phá:
/// - Gobu (Tiểu Yêu Tinh Rừng): Nhanh nhẹn, sống theo bầy trong rừng/bãi cỏ, có animation đau >< (gobu_hurt).
/// - Goru (Cua Đá Cổ Đại): Trâu bò, sống ven hồ & vùng đá, có chiêu Lao Húc Đập Càng (Shell Charge).
/// - Hoạt động theo Lãnh Địa (đi tuần tra tự nhiên -> phát hiện xâm nhập -> quay về tổ nếu Player chạy xa).
/// - Hoạt ảnh 4 hướng Top-Down chạy trực tiếp bằng code (0 Animator overhead, 100% Resources.Load, 60 FPS Android).
/// </summary>
[RequireComponent(typeof(Rigidbody2D), typeof(SpriteRenderer))]
public class SurvivalCreatureAI : MonoBehaviour, IDamageable, IEnemyHealth
{
    public enum CreatureSpecies
    {
        Gobu, // Tiểu Yêu Tinh Rừng (gobu_walk + gobu_hurt)
        Goru  // Cua Đá Cổ Đại (goru_walk)
    }

    public static event Action<SurvivalCreatureAI> OnCreatureDied;
    public static readonly System.Collections.Generic.List<SurvivalCreatureAI> ActiveCreatures = new System.Collections.Generic.List<SurvivalCreatureAI>(64);

    public Vector2 FootPosition => (Vector2)transform.position + new Vector2(0f, species == CreatureSpecies.Goru ? -0.35f : -0.22f);
    public CreatureSpecies Species => species;
    public Vector2 LastMoveDir { get; private set; } = Vector2.down;
    public bool IsMovingNow => !isDead && rb != null && rb.linearVelocity.sqrMagnitude > 0.08f;
    public bool IsInCombatWithPlayer { get; private set; } = false;
    public bool IsBloodMoonRaider { get; set; } = false;
    public float CreatureRippleRadius => species == CreatureSpecies.Goru ? 2 : 1;

    [Header("Loài Quái & Chỉ Số")]
    [SerializeField] private CreatureSpecies species = CreatureSpecies.Gobu;
    [SerializeField] private int maxHealth = 70;
    [SerializeField] private int attackDamage = 6;
    [SerializeField] private float moveSpeed = 3.1f;
    [SerializeField] private float aggroRange = 8.5f;
    [SerializeField] private float meleeRange = 1.25f;
    [SerializeField] private float attackCooldown = 1.45f;
    [SerializeField] private int expReward = 2;

    [Header("Lãnh Địa Sinh Sống (Territory)")]
    [SerializeField] private Vector2 homePosition;
    [SerializeField] private float patrolRadius = 6.5f;
    [SerializeField] private float leashRadius = 15f;

    // Cache toàn cục sprites theo loài (tải 1 lần duy nhất cho cả trăm quái!)
    private static Sprite[] gobuDown, gobuSide, gobuUp, gobuHurt;
    private static Sprite[] goruDown, goruSide, goruUp;
    private static bool spritesLoaded = false;

    private Rigidbody2D rb;
    private SpriteRenderer sr;
    private Collider2D col;
    private Transform player;
    private Color originalColor = Color.white;
    private Vector3 baseScale = Vector3.one;

    private int currentHealth;
    private bool isDead;
    private bool isAttacking;
    private bool isHurt;
    private bool isKnockedBack;
    private bool isReturningHome;
    private float attackTimer;
    private float hurtTimer;

    // Tuần tra ngẫu nhiên trong lãnh địa
    private Vector2 patrolTarget;
    private float patrolWaitTimer;
    private bool hasPatrolTarget;

    // Animation 4 hướng (0 = Down, 1 = Side, 2 = Up)
    private int facingRow = 0;
    private bool facingFlipX = false;
    private float animTimer = 0f;
    private int animFrame = 0;

    // Callback báo về SurvivalMonsterZone khi chết
    public Action<SurvivalCreatureAI> OnDiedInZone;

    public static SurvivalCreatureAI Spawn(CreatureSpecies creatureSpecies, Vector3 position, Vector2 territoryCenter, float territoryRadius, Transform parent = null)
    {
        GameObject go = new GameObject(creatureSpecies == CreatureSpecies.Gobu ? "Survival_Gobu" : "Survival_Goru");
        go.transform.position = position;
        if (parent != null) go.transform.SetParent(parent, true);

        go.AddComponent<SpriteRenderer>();
        var rb = go.AddComponent<Rigidbody2D>();
        rb.gravityScale = 0f;
        rb.freezeRotation = true;

        var ai = go.AddComponent<SurvivalCreatureAI>();
        ai.Configure(creatureSpecies, territoryCenter, territoryRadius);
        return ai;
    }

    public void Configure(CreatureSpecies creatureSpecies, Vector2 territoryCenter, float territoryRadius)
    {
        species = creatureSpecies;
        homePosition = territoryCenter;
        patrolRadius = Mathf.Max(3f, territoryRadius);
        leashRadius = Mathf.Max(patrolRadius + 8f, 16f);

        if (species == CreatureSpecies.Gobu)
        {
            maxHealth = 65;
            attackDamage = 6;
            moveSpeed = 3.2f;
            aggroRange = 8.5f;
            meleeRange = 1.15f;
            attackCooldown = 1.35f;
            expReward = 2;
            baseScale = new Vector3(1.15f, 1.15f, 1f);
        }
        else // Goru - Cua Đá Cổ Đại
        {
            maxHealth = 155;
            attackDamage = 12;
            moveSpeed = 2.05f;
            aggroRange = 9.5f;
            meleeRange = 1.65f;
            attackCooldown = 1.85f;
            expReward = 5;
            baseScale = new Vector3(1.20f, 1.20f, 1f);
        }

        transform.localScale = baseScale;
        maxHealth = MapScalingManager.ScaleHealth(maxHealth);
        attackDamage = MapScalingManager.ScaleDamage(attackDamage);
        currentHealth = maxHealth;

        SetupColliderForSpecies();
        ApplyCurrentSprite();
    }

    void Awake()
    {
        EnsureSpritesLoaded();

        rb = GetComponent<Rigidbody2D>();
        sr = GetComponent<SpriteRenderer>();

        int enemyLayer = LayerMask.NameToLayer("Enemy");
        gameObject.layer = (enemyLayer != -1) ? enemyLayer : 6;
        gameObject.tag = "Enemy";

        rb.gravityScale = 0f;
        rb.freezeRotation = true;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null && sr != null) sr.material = new Material(sh);

        if (GetComponent<AutoDepthSort>() == null) gameObject.AddComponent<AutoDepthSort>();

        if (homePosition == Vector2.zero) homePosition = transform.position;
        if (currentHealth <= 0) currentHealth = maxHealth;
        if (sr != null) originalColor = sr.color;
    }

    void OnEnable()
    {
        if (!ActiveCreatures.Contains(this)) ActiveCreatures.Add(this);
    }

    void OnDisable()
    {
        ActiveCreatures.Remove(this);
    }

    void OnDestroy()
    {
        ActiveCreatures.Remove(this);
    }

    void Start()
    {
        SetupColliderForSpecies();
        FindPlayer();
        PickNewPatrolPoint();
        ApplyCurrentSprite();
    }

    private void SetupColliderForSpecies()
    {
        if (col == null) col = GetComponent<CircleCollider2D>();
        CircleCollider2D cc = col as CircleCollider2D;
        if (cc == null)
        {
            cc = gameObject.AddComponent<CircleCollider2D>();
            col = cc;
        }

        if (species == CreatureSpecies.Gobu)
        {
            cc.radius = 0.42f;
            cc.offset = new Vector2(0f, -0.05f);
        }
        else
        {
            cc.radius = 0.68f;
            cc.offset = new Vector2(0f, -0.08f);
        }

        EnemyNavigationHelper.EnsureFrictionless(cc);
    }

    private static void EnsureSpritesLoaded()
    {
        if (spritesLoaded) return;
        spritesLoaded = true;

        Sprite[] gobuWalkAll = Resources.LoadAll<Sprite>("Enemies/Survival/gobu_walk");
        gobuHurt = Resources.LoadAll<Sprite>("Enemies/Survival/gobu_hurt");
        Sprite[] goruWalkAll = Resources.LoadAll<Sprite>("Enemies/Survival/goru_walk");

        SplitThreeRowSheet(gobuWalkAll, out gobuDown, out gobuSide, out gobuUp);
        // Lưu ý: goru_walk.png có hàng trên cùng là mặt sau (Up), hàng dưới cùng có Mắt Đỏ nhìn thẳng (Down)!
        SplitThreeRowSheet(goruWalkAll, out goruUp, out goruSide, out goruDown);
    }

    private static void SplitThreeRowSheet(Sprite[] all, out Sprite[] down, out Sprite[] side, out Sprite[] up)
    {
        down = Array.Empty<Sprite>();
        side = Array.Empty<Sprite>();
        up = Array.Empty<Sprite>();

        if (all == null || all.Length == 0) return;

        // Sắp xếp theo tên _0, _1, ... hoặc theo tọa độ rect (hàng trên cùng y lớn nhất = Down, giữa = Side, dưới = Up)
        var list = new System.Collections.Generic.List<Sprite>(all);
        list.Sort((a, b) =>
        {
            int yCmp = b.rect.y.CompareTo(a.rect.y); // y lớn ở trên cùng trước (Down -> Side -> Up)
            if (Mathf.Abs(a.rect.y - b.rect.y) > 4f) return yCmp;
            return a.rect.x.CompareTo(b.rect.x);     // trái sang phải
        });

        int perRow = list.Count / 3;
        if (perRow <= 0)
        {
            down = side = up = list.ToArray();
            return;
        }

        down = list.GetRange(0, perRow).ToArray();
        side = list.GetRange(perRow, perRow).ToArray();
        up   = list.GetRange(perRow * 2, list.Count - perRow * 2).ToArray();
    }

    private void FindPlayer()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null)
        {
            var pc = FindAnyObjectByType<PlayerController>();
            if (pc != null) p = pc.gameObject;
        }
        if (p != null) player = p.transform;
    }

    void Update()
    {
        if (Time.timeScale <= 0.001f || isDead) return;

        float dt = Time.deltaTime;
        if (attackTimer > 0f) attackTimer -= dt;

        if (isHurt)
        {
            hurtTimer -= dt;
            if (hurtTimer <= 0f) isHurt = false;
            ApplyCurrentSprite();
            return;
        }

        if (isAttacking || isKnockedBack) return;

        if (PlayerHealth.IsPlayerDead)
        {
            DoPatrolBehavior(dt);
            return;
        }

        if (player == null) FindPlayer();

        Vector2 myPos = transform.position;
        float distFromHome = Vector2.Distance(myPos, homePosition);

        if (player != null)
        {
            Vector2 playerPos = player.position;
            float distToPlayer = Vector2.Distance(myPos, playerPos);
            float playerDistFromHome = Vector2.Distance(playerPos, homePosition);

            // Nếu đã chạy quá xa khỏi tổ -> quay về lãnh địa (không đuổi theo 500m!)
            float effLeash = IsBloodMoonRaider ? 42f : leashRadius;
            float effAggro = IsBloodMoonRaider ? 36f : aggroRange;
            if (!IsBloodMoonRaider && (distFromHome > effLeash || (isReturningHome && distFromHome > patrolRadius * 0.5f)))
            {
                isReturningHome = true;
                MoveTowards(homePosition, moveSpeed * 1.1f, dt);
                if (distFromHome <= patrolRadius * 0.55f) isReturningHome = false;
                return;
            }

            // Phát hiện Player trong tầm nhìn hoặc Player xâm phạm lãnh địa
            if (!isReturningHome && (distToPlayer <= effAggro || playerDistFromHome <= patrolRadius * 0.9f))
            {
                IsInCombatWithPlayer = true;

                // Đêm Trăng Máu: nếu đường đuổi tới Player bị tường/cửa nhà chặn -> đánh phá công trình!
                if (attackTimer <= 0f && IsBloodMoonWallBreakActive())
                {
                    SurvivalBuildPiece blockingPiece = FindBlockingBuildPiece(myPos, playerPos);
                    if (blockingPiece != null)
                    {
                        attackTimer = attackCooldown;
                        rb.linearVelocity = Vector2.zero;
                        blockingPiece.TakeMonsterDamage(attackDamage);
                        return;
                    }
                }

                if (distToPlayer <= meleeRange && attackTimer <= 0f)
                {
                    StartCoroutine(AttackRoutine());
                    return;
                }

                MoveTowards(playerPos, moveSpeed, dt);
                return;
            }
        }

        IsInCombatWithPlayer = false;
        DoPatrolBehavior(dt);
    }

    private bool IsBloodMoonWallBreakActive()
    {
        if (IsBloodMoonRaider) return true;
        return SurvivalDayNightCycle.IsNightTime &&
               SurvivalStatusSystem.Instance != null &&
               SurvivalStatusSystem.Instance.CurrentMoonPhase == SurvivalMoonPhase.BloodMoon;
    }

    private SurvivalBuildPiece FindBlockingBuildPiece(Vector2 myPos, Vector2 playerPos)
    {
        RaycastHit2D hit = Physics2D.Linecast(myPos, playerPos);
        if (hit.collider == null) return null;
        var piece = hit.collider.GetComponent<SurvivalBuildPiece>();
        if (piece == null) return null;
        if (hit.distance <= meleeRange + 0.95f) return piece;
        return null;
    }

    private void DoPatrolBehavior(float dt)
    {
        if (!hasPatrolTarget)
        {
            patrolWaitTimer -= dt;
            rb.linearVelocity = Vector2.zero;
            animFrame = 0;
            ApplyCurrentSprite();

            if (patrolWaitTimer <= 0f) PickNewPatrolPoint();
            return;
        }

        Vector2 myPos = transform.position;
        float d = Vector2.Distance(myPos, patrolTarget);
        if (d < 0.45f)
        {
            hasPatrolTarget = false;
            patrolWaitTimer = UnityEngine.Random.Range(1.2f, 3.0f);
            rb.linearVelocity = Vector2.zero;
            animFrame = 0;
            ApplyCurrentSprite();
            return;
        }

        MoveTowards(patrolTarget, moveSpeed * 0.52f, dt);
    }

    private void PickNewPatrolPoint()
    {
        float checkRadius = species == CreatureSpecies.Goru ? 0.95f : 0.65f;
        for (int i = 0; i < 10; i++)
        {
            Vector2 candidate = homePosition + UnityEngine.Random.insideUnitCircle * (patrolRadius * 0.85f);
            if (!SurvivalMonsterZone.IsBlockedBySolidObstacle(candidate, checkRadius))
            {
                patrolTarget = candidate;
                hasPatrolTarget = true;
                return;
            }
        }
        patrolTarget = homePosition;
        hasPatrolTarget = true;
    }

    private void MoveTowards(Vector2 target, float speed, float dt)
    {
        Vector2 dir = target - (Vector2)transform.position;
        if (dir.sqrMagnitude < 0.001f)
        {
            rb.linearVelocity = Vector2.zero;
            return;
        }

        dir.Normalize();
        LastMoveDir = dir;

        // Đồng bộ vật lý mùa Đông giống hệt Player: trượt quán tính trên mặt băng & lội chậm nhẹ -10% trong tuyết dày
        if (InteractivePixelWater2D.IsPointOnFrozenIce(FootPosition))
        {
            Vector2 targetVel = dir * (speed * 1.15f);
            rb.linearVelocity = Vector2.Lerp(rb.linearVelocity, targetVel, Mathf.Clamp01(2.2f * dt));
        }
        else
        {
            float snowCov = SurvivalWinterSnowSystem.SnowCoverage;
            float snowMul = snowCov >= 0.60f
                ? Mathf.Lerp(1f, 0.90f, Mathf.Clamp01((snowCov - 0.60f) / 0.35f))
                : 1f;
            rb.linearVelocity = dir * (speed * snowMul);
        }

        // Cập nhật hướng 4 chiều Top-Down
        if (Mathf.Abs(dir.x) > Mathf.Abs(dir.y) * 0.95f)
        {
            facingRow = 1; // Side
            // Sprite gốc hàng giữa của Gobu & Goru nhìn sang TRÁI -> khi đi sang PHẢI (dir.x > 0) mới lật flipX!
            facingFlipX = dir.x > 0f;
        }
        else
        {
            facingRow = dir.y > 0f ? 2 : 0; // 2 = Up, 0 = Down
            facingFlipX = false;
        }

        // Nhịp chạy hoạt ảnh bước chân
        float fps = species == CreatureSpecies.Gobu ? 10.5f : 8.5f;
        animTimer += dt * (speed / moveSpeed);
        if (animTimer >= 1f / fps)
        {
            animTimer = 0f;
            animFrame++;
        }

        ApplyCurrentSprite();
    }

    private void ApplyCurrentSprite()
    {
        if (sr == null) return;

        // Nếu Gobu đang bị đánh -> hiện biểu cảm >< từ gobu_hurt!
        if (isHurt && species == CreatureSpecies.Gobu && gobuHurt != null && gobuHurt.Length >= 6)
        {
            int hurtIdx = facingRow * 2;
            sr.sprite = gobuHurt[Mathf.Clamp(hurtIdx, 0, gobuHurt.Length - 1)];
            sr.flipX = facingFlipX;
            return;
        }

        Sprite[] rowSprites = null;
        if (species == CreatureSpecies.Gobu)
            rowSprites = facingRow == 0 ? gobuDown : (facingRow == 1 ? gobuSide : gobuUp);
        else
            rowSprites = facingRow == 0 ? goruDown : (facingRow == 1 ? goruSide : goruUp);

        if (rowSprites != null && rowSprites.Length > 0)
        {
            sr.sprite = rowSprites[animFrame % rowSprites.Length];
            sr.flipX = facingFlipX;
        }
    }

    private IEnumerator AttackRoutine()
    {
        isAttacking = true;
        attackTimer = attackCooldown;
        rb.linearVelocity = Vector2.zero;

        Vector2 attackDir = player != null
            ? ((Vector2)player.position - (Vector2)transform.position).normalized
            : Vector2.down;

        // 1. Lấy đà (Wind-up co người + báo hiệu nhẹ)
        float windup = species == CreatureSpecies.Gobu ? 0.16f : 0.30f;
        if (sr != null && species == CreatureSpecies.Goru) sr.color = new Color(1f, 0.85f, 0.55f, 1f);
        transform.localScale = new Vector3(baseScale.x * 1.15f, baseScale.y * 0.85f, 1f);
        yield return new WaitForSeconds(windup);

        if (isDead) yield break;

        // 2. Lao vồ / Húc mạnh về phía Player
        if (sr != null) sr.color = originalColor;
        transform.localScale = new Vector3(baseScale.x * 0.90f, baseScale.y * 1.15f, 1f);
        float lungeSpeed = species == CreatureSpecies.Gobu ? 6.5f : 7.8f;
        rb.linearVelocity = attackDir * lungeSpeed;

        yield return new WaitForSeconds(0.14f);
        rb.linearVelocity = Vector2.zero;
        transform.localScale = baseScale;

        // Gây sát thương nếu trúng tầm đánh
        if (!isDead && player != null && Vector2.Distance(transform.position, player.position) <= meleeRange + 0.65f)
        {
            IDamageable target = player.GetComponent<IDamageable>();
            if (target != null) target.TakeDamage(attackDamage);
        }

        yield return new WaitForSeconds(0.18f);
        isAttacking = false;
    }

    public void TakeDamage(int damage)
    {
        if (isDead) return;

        currentHealth -= damage;
        EnemyFloatingHealthBar.ReportHealth(gameObject, currentHealth, maxHealth);
        StartCoroutine(DamageFlashRoutine());

        isHurt = true;
        hurtTimer = 0.22f;
        ApplyCurrentSprite();

        if (player != null && !isKnockedBack)
        {
            Vector2 kbDir = ((Vector2)transform.position - (Vector2)player.position).normalized;
            float kbForce = species == CreatureSpecies.Gobu ? 5.2f : 2.8f;
            StartCoroutine(KnockbackRoutine(kbDir, kbForce, 0.13f));
        }

        if (currentHealth <= 0)
        {
            Die();
        }
    }

    private IEnumerator DamageFlashRoutine()
    {
        if (sr != null)
        {
            sr.color = new Color(1f, 0.42f, 0.42f, 0.95f);
            yield return new WaitForSeconds(0.09f);
            if (!isDead && sr != null) sr.color = originalColor;
        }
    }

    private IEnumerator KnockbackRoutine(Vector2 dir, float force, float duration)
    {
        isKnockedBack = true;
        rb.linearVelocity = dir * force;
        yield return new WaitForSeconds(duration);
        if (!isDead) rb.linearVelocity = Vector2.zero;
        isKnockedBack = false;
    }

    private void Die()
    {
        if (isDead) return;
        isDead = true;

        rb.linearVelocity = Vector2.zero;
        if (col != null) col.enabled = false;

        // Chế độ Sinh Tồn: Thưởng EXP + Nguyên Liệu Sinh Tồn (không rớt Mảnh Linh Hồn Story)
        if (PlayerLevelSystem.Instance != null)
        {
            PlayerLevelSystem.Instance.AddExp(expReward);
        }

        if (species == CreatureSpecies.Gobu)
        {
            SurvivalLootDrop.Spawn(SurvivalItemType.Meat, transform.position, UnityEngine.Random.Range(1, 3));
        }
        else // Goru - Cua Đá Cổ Đại
        {
            SurvivalLootDrop.Spawn(SurvivalItemType.Meat, transform.position, 2);
            SurvivalLootDrop.Spawn(SurvivalItemType.Iron, transform.position, UnityEngine.Random.Range(1, 3));
        }

        OnDiedInZone?.Invoke(this);
        OnCreatureDied?.Invoke(this);

        StartCoroutine(DeathPopRoutine());
    }

    private IEnumerator DeathPopRoutine()
    {
        float t = 0f;
        float dur = 0.28f;
        Vector3 startScale = transform.localScale;
        Color startCol = sr != null ? sr.color : Color.white;

        while (t < dur)
        {
            t += Time.deltaTime;
            float p = t / dur;
            transform.localScale = startScale * (1f - p * 0.75f);
            if (sr != null)
            {
                Color c = startCol;
                c.a = 1f - p;
                sr.color = c;
            }
            yield return null;
        }

        Destroy(gameObject);
    }

    // ─── IEnemyHealth Implementation ───────────────────────
    public int CurrentHealth => currentHealth;
    public int MaxHealth => maxHealth;
    public bool IsBoss => false;

    public void MultiplyHealth(float mult)
    {
        maxHealth = Mathf.RoundToInt(maxHealth * mult);
        currentHealth = Mathf.RoundToInt(currentHealth * mult);
    }
}
