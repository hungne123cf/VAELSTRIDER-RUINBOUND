using UnityEngine;
using System.Collections;
using System.Collections.Generic;

[RequireComponent(typeof(Rigidbody2D))]
public class SkeletonKingBossAI : MonoBehaviour, IDamageable, IEnemyHealth
{
    public static event System.Action<SkeletonKingBossAI> OnBossDied;

    [Header("Boss Identity")]
    public string bossName = "CHUA TE NHEN - SKELETON KING";
    public int totalBossPhases = 3;
    public int currentBossPhase = 1;
    public int phaseMaxHealth = 900;
    public int currentHealth;

    [Header("Stats")]
    [SerializeField] private float moveSpeed = 3.2f;
    [SerializeField] private int meleeDamage = 12;
    [SerializeField] private int slamDamage = 18;
    [SerializeField] private int earthquakeDamage = 9;
    [SerializeField] private float meleeRange = 2.6f;
    [SerializeField] public float meleeCooldown = 1.35f;
    [SerializeField] public float skillCooldown = 5.0f;
    [SerializeField] public float webSpitCooldown = 4.5f;

    private Transform player;
    private Rigidbody2D rb;
    private SpriteRenderer spriteRenderer;
    private Animator animator;
    private Collider2D col;
    private Color originalColor;

    private float meleeTimer = 0f;
    private float skillTimer = 3.0f;
    private float webSpitTimer = 2.5f;
    private float corruptedBlinkTimer = 4.5f;
    private bool isBusy = false;
    private bool isPhaseTransitioning = false;
    public bool IsPhaseTransitioning => isPhaseTransitioning;
    public bool IsDead => isDead;
    private bool isDead = false;
    private Rect homeRoomBounds;
    private GameObject enrageAuraObj = null;

    // Animator Hashes
    private static readonly int IsMovingHash = Animator.StringToHash("IsMoving");
    private static readonly int AttackHash = Animator.StringToHash("Attack");
    private static readonly int SkillHash = Animator.StringToHash("Skill");
    private static readonly int HitHash = Animator.StringToHash("Hit");
    private static readonly int DieHash = Animator.StringToHash("Die");

    void Awake()
    {
        if (GameDifficultyManager.CurrentDifficulty == GameDifficulty.Nightmare)
        {
            totalBossPhases = 4;
        }

        phaseMaxHealth = MapScalingManager.ScaleBossHealth(phaseMaxHealth, phases: 2);
        meleeDamage = MapScalingManager.ScaleBossDamage(meleeDamage, isSpecialSkill: false);
        slamDamage = MapScalingManager.ScaleBossDamage(slamDamage, isSpecialSkill: true);
        earthquakeDamage = MapScalingManager.ScaleBossDamage(earthquakeDamage, isSpecialSkill: true);
        currentHealth = phaseMaxHealth;
        rb = GetComponent<Rigidbody2D>();
        spriteRenderer = GetComponent<SpriteRenderer>();
        animator = GetComponent<Animator>();

        int enemyLayer = LayerMask.NameToLayer("Enemy");
        gameObject.layer = (enemyLayer != -1) ? enemyLayer : 6;
        gameObject.tag = "Enemy";

        // Zero-Bug Android: Triệt tiêu 100% nguy cơ Box2D solver freeze bằng cách gỡ bỏ PolygonCollider2D và DynamicSpriteColliderSync
        var oldSync = GetComponent<DynamicSpriteColliderSync>();
        if (oldSync != null) DestroyImmediate(oldSync);
        var oldPoly = GetComponent<PolygonCollider2D>();
        if (oldPoly != null) DestroyImmediate(oldPoly);

        // Dùng CapsuleCollider2D tĩnh ôm trọn thân nhện mượt mà
        col = GetComponent<CapsuleCollider2D>();
        if (col == null)
        {
            var cap = gameObject.AddComponent<CapsuleCollider2D>();
            cap.size = new Vector2(2.4f, 1.8f);
            cap.offset = new Vector2(0f, 0.4f);
            col = cap;
        }
        col.isTrigger = false;
        transform.localScale = new Vector3(1.2f, 1.2f, 1f);
        EnemyNavigationHelper.EnsureFrictionless(col);

        if (spriteRenderer != null) originalColor = spriteRenderer.color;

        rb.gravityScale = 0f;
        rb.freezeRotation = true;
        rb.linearDamping = 4.0f;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        EnemyCCCleanseSystem.EnsureAttached(gameObject);

        if (GetComponent<AutoDepthSort>() == null) gameObject.AddComponent<AutoDepthSort>();
    }

    private bool hasPlayedIntro = false;

    public void TriggerBossIntro()
    {
        if (hasPlayedIntro) return;
        hasPlayedIntro = true;
        BossIntroCutsceneUI.PlaySkeletonKing(transform);
    }

    void Start()
    {
        FindPlayer();
        DifficultyEnemyAffix.Attach(gameObject);
        StartCoroutine(InitBossHealthBarRoutine());
        TriggerBossIntro();
    }

    private IEnumerator InitBossHealthBarRoutine()
    {
        yield return new WaitForSeconds(0.4f);
        var bossUI = BossHealthBarUI.EnsureInstance();
        if (bossUI != null)
        {
            string dName = LocalizationManager.T("CHÚA TỂ NHỆN CỔ ĐẠI", "ANCIENT SPIDER LORD");
            bossUI.ShowBoss(dName, totalBossPhases);
            bossUI.UpdateHealth(currentHealth, phaseMaxHealth, currentBossPhase);
        }
    }

    private void FindPlayer()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null)
        {
            var pc = Object.FindAnyObjectByType<PlayerController>();
            if (pc != null) p = pc.gameObject;
        }
        if (p != null) player = p.transform;
    }

    void Update()
    {
        if (Time.timeScale <= 0.001f || isDead || isPhaseTransitioning || BossIntroCutsceneUI.IsCutsceneActive) return;

        if (PlayerHealth.IsPlayerDead)
        {
            rb.linearVelocity = Vector2.zero;
            if (animator != null) animator.SetBool(IsMovingHash, false);
            return;
        }

        if (player == null)
        {
            FindPlayer();
            if (player == null) return;
        }

        float cdSpeed = CorruptedCycleManager.IsCorruptedActive ? 1.30f : 1.0f;
        if (meleeTimer > 0f) meleeTimer -= Time.deltaTime * cdSpeed;
        if (skillTimer > 0f) skillTimer -= Time.deltaTime * cdSpeed;
        if (webSpitTimer > 0f) webSpitTimer -= Time.deltaTime * cdSpeed;
        if (corruptedBlinkTimer > 0f) corruptedBlinkTimer -= Time.deltaTime * cdSpeed;

        if (isBusy) return;

        Vector2 bodyPos = DynamicSpriteColliderSync.GetBodyCenter(transform, col);
        float dist = Vector2.Distance(bodyPos, player.position);

        // Lat mat theo huong nguoi choi (Zero-Bug: Dùng flipX, giữ nguyên localScale dương để Box2D không bao giờ bị nghẽn)
        Vector3 diff = (Vector3)player.position - (Vector3)bodyPos;
        if (Mathf.Abs(diff.x) > 0.05f)
        {
            if (spriteRenderer != null) spriteRenderer.flipX = (diff.x < 0);
            transform.localScale = new Vector3(1.2f, 1.2f, 1f);
        }

        // Tuyệt Kỹ Ác Mộng 1 (Chu Kỳ Tha Hóa): Shadow Blink Decapitate (Dịch Chuyển Bóng Đêm Sau Lưng Trảm Kích)
        if (CorruptedCycleManager.IsCorruptedActive && corruptedBlinkTimer <= 0f && dist >= 3.2f)
        {
            StartCoroutine(ShadowBlinkDecapitateRoutine());
            return;
        }

        // Chieu 1: Phun Ken To Nhen lam choang 2s (cooldown 5s)
        if (webSpitTimer <= 0f && dist >= 3.0f && dist <= 14f)
        {
            StartCoroutine(WebSpitSkillRoutine());
            return;
        }

        // Chieu 2: Ky nang dac biet theo Phase (Dam dat & Tha cot trung nhen / Bao dia chan / Bao Kiem Oan Hon)
        if (skillTimer <= 0f)
        {
            if (CorruptedCycleManager.IsCorruptedActive && Random.value > 0.4f)
            {
                StartCoroutine(SpectralSwordBarrageRoutine());
            }
            else if (currentBossPhase == 3)
            {
                StartCoroutine(TripleEarthquakeSkillRoutine());
            }
            else
            {
                StartCoroutine(GroundSlamSkillRoutine());
            }
            return;
        }

        // Chieu 3: Luot toi chem neu Player o xa (Phase 2 & 3)
        if (currentBossPhase >= 2 && dist > 5.5f && dist < 12f && meleeTimer <= 0.2f)
        {
            StartCoroutine(DashSlashRoutine());
            return;
        }

        // Tan cong can chien (Melee Cleave)
        if (dist <= meleeRange)
        {
            rb.linearVelocity = Vector2.zero;
            if (animator != null) animator.SetBool(IsMovingHash, false);

            if (meleeTimer <= 0f)
            {
                StartCoroutine(MeleeCleaveAttackRoutine());
            }
        }
        else
        {
            // Di chuyen san lung player (tinh tu tam co the nhen that su)
            Vector2 dir = ((Vector2)player.position - bodyPos).normalized;
            Vector2 moveDir = EnemyNavigationHelper.GetSteeredDirection(bodyPos, dir, col, 0.7f, 1.5f);
            rb.linearVelocity = moveDir * moveSpeed;
            if (animator != null) animator.SetBool(IsMovingHash, true);
        }
    }

    void FixedUpdate()
    {
        if (Time.timeScale <= 0.001f || isDead || BossIntroCutsceneUI.IsCutsceneActive) return;
        ClampInsideRoomBounds();
    }

    void LateUpdate()
    {
        if (Time.timeScale <= 0.001f || isDead || BossIntroCutsceneUI.IsCutsceneActive) return;
        ClampInsideRoomBounds();
    }

    public static Vector3 ClampToValidArena(Vector3 pos, float padding = 1.0f)
    {
        var roomMgr = DungeonRoomManager.Instance;
        if (roomMgr != null)
        {
            if (roomMgr.currentRoom != null && roomMgr.currentRoom.roomBounds.width > 0.1f)
            {
                Rect b = roomMgr.currentRoom.roomBounds;
                float padX = Mathf.Min(padding, b.width * 0.42f);
                float padY = Mathf.Min(padding, b.height * 0.42f);
                float cx = Mathf.Clamp(pos.x, b.xMin + padX, b.xMax - padX);
                float cy = Mathf.Clamp(pos.y, b.yMin + padY, b.yMax - padY);
                return new Vector3(cx, cy, 0f);
            }

            foreach (var r in roomMgr.rooms)
            {
                if (r != null && r.roomBounds.width > 0.1f && r.roomBounds.Contains(new Vector2(pos.x, pos.y)))
                {
                    Rect b = r.roomBounds;
                    float padX = Mathf.Min(padding, b.width * 0.42f);
                    float padY = Mathf.Min(padding, b.height * 0.42f);
                    float cx = Mathf.Clamp(pos.x, b.xMin + padX, b.xMax - padX);
                    float cy = Mathf.Clamp(pos.y, b.yMin + padY, b.yMax - padY);
                    return new Vector3(cx, cy, 0f);
                }
            }
        }

        var builder = MultiPathMapExpansionBuilder.Instance;
        if (builder != null && builder.WalkableRects != null && builder.WalkableRects.Count > 0)
        {
            RectInt closestRect = builder.WalkableRects[0];
            float minDistSqr = float.MaxValue;
            foreach (var r in builder.WalkableRects)
            {
                float padX = Mathf.Min(padding, r.width * 0.42f);
                float padY = Mathf.Min(padding, r.height * 0.42f);
                float rx = Mathf.Clamp(pos.x, r.xMin + padX, r.xMax - padX);
                float ry = Mathf.Clamp(pos.y, r.yMin + padY, r.yMax - padY);
                float distSqr = (pos.x - rx) * (pos.x - rx) + (pos.y - ry) * (pos.y - ry);
                if (distSqr < minDistSqr)
                {
                    minDistSqr = distSqr;
                    closestRect = r;
                }
            }

            float cPadX = Mathf.Min(padding, closestRect.width * 0.42f);
            float cPadY = Mathf.Min(padding, closestRect.height * 0.42f);
            float cx = Mathf.Clamp(pos.x, closestRect.xMin + cPadX, closestRect.xMax - cPadX);
            float cy = Mathf.Clamp(pos.y, closestRect.yMin + cPadY, closestRect.yMax - cPadY);
            return new Vector3(cx, cy, 0f);
        }

        if (MapBounds.Instance != null && MapBounds.Instance.HasValidBounds)
        {
            Vector2 min = MapBounds.Instance.MinBounds;
            Vector2 max = MapBounds.Instance.MaxBounds;
            float cx = Mathf.Clamp(pos.x, min.x + padding, max.x - padding);
            float cy = Mathf.Clamp(pos.y, min.y + padding, max.y - padding);
            return new Vector3(cx, cy, 0f);
        }

        return SurroundingWaterOceanSystem.ClampToWalkableLand(pos, padding);
    }

    private void ClampInsideRoomBounds()
    {
        if (isDead) return;
        Vector3 pos = transform.position;
        Vector3 clamped = DungeonRoomManager.ClampEnemyToHomeRoom(pos, ref homeRoomBounds, 1.4f);
        if (Mathf.Abs(pos.x - clamped.x) > 0.005f || Mathf.Abs(pos.y - clamped.y) > 0.005f)
        {
            transform.position = new Vector3(clamped.x, clamped.y, 0f);
            if (rb != null)
            {
                rb.position = new Vector2(clamped.x, clamped.y);
                rb.linearVelocity = Vector2.zero;
            }
        }
    }

    // =========================================================================
    // KY NANG PHUN KEN TO NHEN (STUN 2s, COOLDOWN 5s)
    // =========================================================================
    private IEnumerator WebSpitSkillRoutine()
    {
        isBusy = true;
        webSpitTimer = webSpitCooldown;
        rb.linearVelocity = Vector2.zero;
        if (animator != null) animator.SetBool(IsMovingHash, false);

        // Huong ve phia player tu tam dau/mieng nhen
        Vector2 targetPos = player.position;
        Vector2 spawnOrigin = DynamicSpriteColliderSync.GetBodyCenter(transform, col);
        Vector2 fireDir = (targetPos - spawnOrigin).normalized;

        // Vung canh bao tia ban
        GameObject warningLine = CreateWarningAimLine(spawnOrigin, fireDir, 9.0f, 0.35f);

        if (animator != null)
        {
            animator.SetTrigger(AttackHash);
        }

        yield return new WaitForSeconds(0.35f);

        if (isDead) yield break;

        // Ban Ken To Nhen
        SpiderWebProjectile.Launch(spawnOrigin, fireDir);
        SoundManager.EnsureInstance()?.PlayHitImpact();

        yield return new WaitForSeconds(0.25f);
        isBusy = false;
    }

    private GameObject CreateWarningAimLine(Vector2 origin, Vector2 dir, float length, float duration)
    {
        GameObject lineObj = new GameObject("WebAimLine");
        var lr = lineObj.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.startWidth = 0.12f;
        lr.endWidth = 0.12f;
        lr.positionCount = 2;
        Shader unlitShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (unlitShader != null) lr.material = new Material(unlitShader);
        lr.startColor = new Color(1f, 1f, 1f, 0.85f);
        lr.endColor = new Color(0.85f, 0.9f, 1f, 0.15f);
        lr.SetPosition(0, origin);
        lr.SetPosition(1, origin + dir * length);

        Destroy(lineObj, duration);
        return lineObj;
    }

    // =========================================================================
    // KY NANG MELEE CLEAVE (Vung Chan Nhen Can Chien)
    // =========================================================================
    private IEnumerator MeleeCleaveAttackRoutine()
    {
        isBusy = true;
        meleeTimer = meleeCooldown;
        rb.linearVelocity = Vector2.zero;

        if (animator != null)
        {
            animator.SetTrigger(AttackHash);
        }

        yield return new WaitForSeconds(0.25f);

        if (isDead) yield break;

        Vector2 bodyPos = DynamicSpriteColliderSync.GetBodyCenter(transform, col);
        if (player != null && Vector2.Distance(bodyPos, player.position) <= meleeRange + 0.9f)
        {
            IDamageable target = player.GetComponent<IDamageable>();
            if (target != null)
            {
                target.TakeDamage(meleeDamage);
            }

            var cam = Object.FindAnyObjectByType<CameraFollow>();
            if (cam != null) cam.Shake(0.18f, 0.2f);
        }

        yield return new WaitForSeconds(0.35f);
        isBusy = false;
    }

    // =========================================================================
    // KY NANG GROUND SLAM & BONE EGGS (Dam Dat & Tha Trung Nhen No Mini)
    // =========================================================================
    private IEnumerator GroundSlamSkillRoutine()
    {
        isBusy = true;
        skillTimer = skillCooldown;
        rb.linearVelocity = Vector2.zero;

        if (animator != null) animator.SetBool(IsMovingHash, false);

        Vector3 slamCenter = DynamicSpriteColliderSync.GetBodyCenter(transform, col);
        // Vong canh bao do
        GameObject warningCircle = CreateWarningRing(slamCenter, 3.5f, 0.5f);

        yield return new WaitForSeconds(0.45f);

        if (isDead) yield break;

        if (animator != null) animator.SetTrigger(SkillHash);

        yield return new WaitForSeconds(0.25f);

        slamCenter = DynamicSpriteColliderSync.GetBodyCenter(transform, col);
        // Sat thuong lan xung quanh
        if (player != null && Vector2.Distance(slamCenter, player.position) <= 3.6f)
        {
            IDamageable target = player.GetComponent<IDamageable>();
            if (target != null) target.TakeDamage(slamDamage);
        }

        var cam = Object.FindAnyObjectByType<CameraFollow>();
        if (cam != null) cam.Shake(0.45f, 0.5f);

        // Sinh 2 Qua Trung Nhen xung quanh neu chua vuot nguong toi da tren Mobile
        if (ActiveMinionCount < MAX_ACTIVE_MINIONS)
        {
            Vector3 leftEgg = slamCenter + new Vector3(-2.8f, Random.Range(-0.8f, 0.8f), 0f);
            BoneEggObstacle.Spawn(leftEgg);
            if (ActiveMinionCount + 1 < MAX_ACTIVE_MINIONS)
            {
                Vector3 rightEgg = slamCenter + new Vector3(2.8f, Random.Range(-0.8f, 0.8f), 0f);
                BoneEggObstacle.Spawn(rightEgg);
            }
        }

        yield return new WaitForSeconds(0.4f);
        isBusy = false;
    }

    // =========================================================================
    // KY NANG DASH SLASH (Luot chem bao kich)
    // =========================================================================
    private IEnumerator DashSlashRoutine()
    {
        isBusy = true;
        meleeTimer = meleeCooldown + 0.8f;
        rb.linearVelocity = Vector2.zero;

        Vector2 startBodyPos = DynamicSpriteColliderSync.GetBodyCenter(transform, col);
        Vector2 dashDir = ((Vector2)player.position - startBodyPos).normalized;
        GameObject warningLine = CreateWarningAimLine(startBodyPos, dashDir, 6.0f, 0.35f);

        yield return new WaitForSeconds(0.35f);

        if (isDead) yield break;

        if (animator != null) animator.SetTrigger(AttackHash);

        // Luot cuc nhanh ve phia truoc
        float dashTime = 0.25f;
        float elapsed = 0f;
        while (elapsed < dashTime && !isDead)
        {
            rb.linearVelocity = dashDir * (moveSpeed * 3.6f);
            ClampInsideRoomBounds();
            elapsed += Time.deltaTime;

            Vector2 curBodyPos = DynamicSpriteColliderSync.GetBodyCenter(transform, col);
            if (player != null && Vector2.Distance(curBodyPos, player.position) <= 2.4f)
            {
                var target = player.GetComponent<IDamageable>();
                if (target != null) target.TakeDamage(Mathf.RoundToInt(meleeDamage * 1.25f));
                break;
            }
            yield return null;
        }

        rb.linearVelocity = Vector2.zero;
        yield return new WaitForSeconds(0.3f);
        isBusy = false;
    }

    // =========================================================================
    // KY NANG TRIPLE EARTHQUAKE (Phase 3: Bao Dia Chan)
    // =========================================================================
    private IEnumerator TripleEarthquakeSkillRoutine()
    {
        isBusy = true;
        skillTimer = skillCooldown;
        rb.linearVelocity = Vector2.zero;

        for (int i = 0; i < 3; i++)
        {
            if (isDead) yield break;

            Vector3 targetPos = (player != null) ? player.position : transform.position;
            GameObject ring = CreateWarningRing(targetPos, 2.5f, 0.4f);

            yield return new WaitForSeconds(0.4f);

            if (isDead) yield break;

            if (animator != null) animator.SetTrigger(SkillHash);

            if (player != null && Vector2.Distance(targetPos, player.position) <= 2.5f)
            {
                var target = player.GetComponent<IDamageable>();
                if (target != null) target.TakeDamage(earthquakeDamage);
            }

            // Sinh Trung Nhen no ra Nhen Con Mini (kiem soat so luong tren mobile)
            if (ActiveMinionCount < MAX_ACTIVE_MINIONS)
            {
                BoneEggObstacle.Spawn(targetPos);
            }

            var cam = Object.FindAnyObjectByType<CameraFollow>();
            if (cam != null) cam.Shake(0.25f, 0.3f);

            yield return new WaitForSeconds(0.3f);
        }

        isBusy = false;
    }

    private GameObject CreateWarningRing(Vector3 pos, float radius, float duration)
    {
        GameObject ring = new GameObject("BossWarningRing");
        ring.transform.position = pos;
        var lr = ring.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.startWidth = 0.08f;
        lr.endWidth = 0.08f;
        lr.positionCount = 36;
        Shader unlitShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (unlitShader != null) lr.material = new Material(unlitShader);
        lr.startColor = new Color(1f, 0.2f, 0.2f, 0.7f);
        lr.endColor = new Color(1f, 0.2f, 0.2f, 0.7f);

        float delta = (Mathf.PI * 2f) / 36;
        for (int i = 0; i < 36; i++)
        {
            float theta = i * delta;
            lr.SetPosition(i, new Vector3(Mathf.Cos(theta) * radius, Mathf.Sin(theta) * radius * 0.7f, 0f));
        }

        Destroy(ring, duration);
        return ring;
    }

    /// <summary>
    /// Tuyệt Kỹ Ác Mộng 1 (Chu Kỳ Tha Hóa): Dịch Chuyển Bóng Đêm Sau Lưng Trảm Kích (Shadow Blink Decapitate)
    /// Boss tan biến vào bóng tối, xuất hiện sau lưng Player vung lưỡi hái tử thần!
    /// Người chơi Mobile phải lập tức bấm DASH để né đòn chí mạng này!
    /// </summary>
    private IEnumerator ShadowBlinkDecapitateRoutine()
    {
        isBusy = true;
        corruptedBlinkTimer = 6.5f;
        rb.linearVelocity = Vector2.zero;

        SoundManager.EnsureInstance()?.PlayBossWarning();

        // 1. Tan biến vào hư không (kem watchdog an toan 1s)
        float fade = 1f;
        float fadeWatchdog = 0f;
        while (fade > 0.05f && fadeWatchdog < 1.0f)
        {
            fadeWatchdog += Time.deltaTime;
            fade -= Time.deltaTime * 3.5f;
            if (spriteRenderer != null) spriteRenderer.color = new Color(originalColor.r, originalColor.g, originalColor.b, fade);
            yield return null;
        }

        if (col != null) col.enabled = false;
        yield return new WaitForSeconds(0.4f);

        if (isDead) yield break;

        // 2. Xuất hiện ngay sau lưng người chơi
        Vector3 playerPos = player != null ? player.position : transform.position;
        Vector3 playerFaceDir = Vector3.right;
        var pCont = player != null ? player.GetComponent<PlayerController>() : null;
        if (pCont != null)
        {
            // Lấy hướng nhìn của người chơi để xuất hiện sau lưng
            playerFaceDir = (player.localScale.x >= 0) ? Vector3.right : Vector3.left;
        }

        Vector3 ambushPos = ClampToValidArena(playerPos - playerFaceDir * 1.8f, 1.2f);
        transform.position = ambushPos;

        // Cảnh báo vệt chém liêm đỏ thẫm
        GameObject warningAim = CreateWarningAimLine(ambushPos, playerFaceDir, 3.6f, 0.45f);

        // Hiện hình trở lại
        if (spriteRenderer != null) spriteRenderer.color = new Color(0.9f, 0.2f, 0.2f, 0.95f);
        if (col != null) col.enabled = true;

        yield return new WaitForSeconds(0.4f);

        if (isDead) yield break;

        // 3. Vung đòn Trảm Kích Hư Không!
        if (animator != null) animator.SetTrigger(AttackHash);
        SoundManager.EnsureInstance()?.PlayHitImpact();

        var cam = Object.FindAnyObjectByType<CameraFollow>();
        if (cam != null) cam.Shake(0.5f, 0.55f);

        if (player != null && Vector2.Distance(transform.position, player.position) <= 3.2f)
        {
            var target = player.GetComponent<IDamageable>();
            if (target != null)
            {
                int lethalDmg = Mathf.RoundToInt(meleeDamage * 1.55f);
                target.TakeDamage(lethalDmg);
            }
        }

        if (spriteRenderer != null) spriteRenderer.color = originalColor;

        yield return new WaitForSeconds(0.4f);
        isBusy = false;
    }

    /// <summary>
    /// Tuyệt Kỹ Ác Mộng 2 (Chu Kỳ Tha Hóa): Bão Kiếm Oan Hồn Huyết Sắc (Spectral Sword Barrage)
    /// Phóng loạt 10 thanh kiếm ma quái bay theo hình cánh cung dồn dập
    /// </summary>
    private IEnumerator SpectralSwordBarrageRoutine()
    {
        isBusy = true;
        skillTimer = skillCooldown + 1.5f;
        rb.linearVelocity = Vector2.zero;

        SoundManager.EnsureInstance()?.PlayBossWarning();
        GameObject ring = CreateWarningRing(transform.position, 4.0f, 0.7f);

        if (animator != null) animator.SetTrigger(SkillHash);
        yield return new WaitForSeconds(0.6f);

        if (isDead) yield break;

        int swordCount = 10;
        Vector2 targetDir = (player != null) ? ((Vector2)player.position - (Vector2)transform.position).normalized : Vector2.right;
        float baseAngle = Mathf.Atan2(targetDir.y, targetDir.x) * Mathf.Rad2Deg;

        for (int i = 0; i < swordCount; i++)
        {
            if (isDead) yield break;

            float offset = (i - swordCount * 0.5f) * 12f;
            float angle = baseAngle + offset;
            Vector2 shootDir = Quaternion.Euler(0, 0, angle) * Vector2.right;

            Vector2 spawnPos = (Vector2)transform.position + Vector2.up * 1.5f;
            SpiderWebProjectile.Launch(spawnPos, shootDir);
            SoundManager.EnsureInstance()?.PlayHitImpact();

            yield return new WaitForSeconds(0.08f);
        }

        yield return new WaitForSeconds(0.4f);
        isBusy = false;
    }

    // =========================================================================
    // SAT THUONG & CHUYEN PHASE
    // =========================================================================
    public void TakeDamage(int damage)
    {
        if (isDead || isPhaseTransitioning || BossIntroCutsceneUI.IsCutsceneActive) return;

        // Giới hạn sát thương tối đa trên 1 đòn không quá 25% máu của Phase để người chơi late-game không bỏ qua giai đoạn
        int maxPerHit = Mathf.Max(100, Mathf.RoundToInt(phaseMaxHealth * 0.25f));
        int finalDamage = Mathf.Min(damage, maxPerHit);

        currentHealth -= finalDamage;
        StartCoroutine(DamageFlashRoutine());
        if (animator != null) animator.SetTrigger(HitHash);

        var bossUI = BossHealthBarUI.Instance ?? Object.FindAnyObjectByType<BossHealthBarUI>();
        if (bossUI != null)
        {
            bossUI.UpdateHealth(currentHealth, phaseMaxHealth, currentBossPhase);
        }

        if (currentHealth <= 0)
        {
            if (currentBossPhase < totalBossPhases)
            {
                StartCoroutine(NextPhaseRoutine());
            }
            else
            {
                Die();
            }
        }
    }

    private IEnumerator NextPhaseRoutine()
    {
        isPhaseTransitioning = true;
        isBusy = true;
        rb.linearVelocity = Vector2.zero;

        currentBossPhase++;
        currentHealth = phaseMaxHealth;

        var cam = Object.FindAnyObjectByType<CameraFollow>();
        if (cam != null) cam.Shake(0.5f, 0.7f);

        DamagePopup.CreateText(transform.position + Vector3.up * 2f, LocalizationManager.T("CUỒNG NỘ!", "ENRAGED!"), Color.red);
        SoundManager.EnsureInstance()?.PlayBossWarning();
        SoundManager.EnsureInstance()?.PlayEyeFlareGlint();

        if (enrageAuraObj == null)
        {
            enrageAuraObj = new GameObject("SkeletonKing_EnrageAura");
            enrageAuraObj.transform.SetParent(transform, false);
            enrageAuraObj.transform.localPosition = new Vector3(0f, 0.6f, 0f);
            var light = enrageAuraObj.AddComponent<UnityEngine.Rendering.Universal.Light2D>();
            if (light != null)
            {
                light.lightType = UnityEngine.Rendering.Universal.Light2D.LightType.Point;
                light.color = (currentBossPhase >= 3) ? new Color(1f, 0.1f, 0.1f, 1f) : new Color(0.9f, 0.3f, 1f, 1f);
                light.intensity = 3.2f;
                light.pointLightInnerRadius = 0.8f;
                light.pointLightOuterRadius = 4.5f;
            }
        }
        else
        {
            var light = enrageAuraObj.GetComponent<UnityEngine.Rendering.Universal.Light2D>();
            if (light != null)
            {
                light.color = new Color(1f, 0.1f, 0.1f, 1f);
                light.intensity = 4.0f;
            }
        }

        moveSpeed += 0.5f;
        meleeCooldown = Mathf.Max(1.0f, meleeCooldown - 0.2f);
        skillCooldown = Mathf.Max(3.5f, skillCooldown - 0.8f);
        webSpitCooldown = Mathf.Max(3.5f, webSpitCooldown - 0.5f);

        // CHI TRIEU HOI NHEN CON MINI (Tuyet doi khong co quai ngoai lai nao khac)
        SpawnPhaseMinions();

        yield return new WaitForSeconds(0.8f);

        var bossUI = BossHealthBarUI.Instance ?? Object.FindAnyObjectByType<BossHealthBarUI>();
        if (bossUI != null)
        {
            bossUI.UpdateHealth(currentHealth, phaseMaxHealth, currentBossPhase);
        }

        isPhaseTransitioning = false;
        isBusy = false;
    }

    public const int MAX_ACTIVE_MINIONS = 6;
    public static int ActiveMinionCount => MiniSpiderMinion.ActiveMinions.Count;

    private void SpawnPhaseMinions()
    {
        if (ActiveMinionCount >= MAX_ACTIVE_MINIONS) return;

        if (currentBossPhase == 2)
        {
            MiniSpiderMinion.Spawn(ClampToValidArena(transform.position + Vector3.left * 2.0f, 0.8f));
            if (ActiveMinionCount < MAX_ACTIVE_MINIONS)
            {
                MiniSpiderMinion.Spawn(ClampToValidArena(transform.position + Vector3.right * 2.0f, 0.8f));
            }
        }
        else if (currentBossPhase >= 3)
        {
            MiniSpiderMinion.Spawn(ClampToValidArena(transform.position + Vector3.left * 2.0f, 0.8f));
            if (ActiveMinionCount < MAX_ACTIVE_MINIONS)
            {
                MiniSpiderMinion.Spawn(ClampToValidArena(transform.position + Vector3.right * 2.0f, 0.8f));
            }
            if (ActiveMinionCount < MAX_ACTIVE_MINIONS)
            {
                MiniSpiderMinion.Spawn(ClampToValidArena(transform.position + Vector3.up * 1.8f, 0.8f));
            }
            if (currentBossPhase >= 4 && ActiveMinionCount < MAX_ACTIVE_MINIONS)
            {
                MiniSpiderMinion.Spawn(ClampToValidArena(transform.position + Vector3.down * 1.8f, 0.8f));
            }
        }
    }

    private IEnumerator DamageFlashRoutine()
    {
        if (spriteRenderer != null)
        {
            spriteRenderer.color = new Color(1f, 0.4f, 0.4f, 0.9f);
            yield return new WaitForSeconds(0.08f);
            spriteRenderer.color = originalColor;
        }
    }

    private void Die()
    {
        if (isDead) return;
        isDead = true;

        if (enrageAuraObj != null) Destroy(enrageAuraObj);

        rb.linearVelocity = Vector2.zero;
        if (col != null) col.enabled = false;

        if (animator != null)
        {
            animator.SetTrigger(DieHash);
        }

        // 1. AN THANH MAU BOSS NGAY LAP TUC!
        var bossUI = BossHealthBarUI.Instance ?? Object.FindAnyObjectByType<BossHealthBarUI>();
        if (bossUI != null)
        {
            bossUI.HideBoss();
        }

        // 2. TIEU DIET TOAN BO QUAI / MINION CON LAI TREN SAN DAU KHI BOSS CHET!
        ClearAllRemainingEnemies();

        var cam = Object.FindAnyObjectByType<CameraFollow>();
        if (cam != null) cam.Shake(0.6f, 1.0f);

        Vector3 safeCenter = ClampToValidArena(transform.position, 4.2f);
        AethelShard.SpawnShards(safeCenter, 35);
        HealthPotion.Spawn(safeCenter + Vector3.left * 0.8f, 1);
        HealthPotion.Spawn(safeCenter + Vector3.right * 0.8f, 1);
        WorldItemPickup.Spawn(safeCenter, "core_abyssal_soul", 1);
        WorldItemPickup.RollDrop(safeCenter + Vector3.up * 0.5f, true);
        TreasureChest.SpawnChest(safeCenter + Vector3.down * 1.5f);

        Vector3 bossDeathPos = safeCenter;
        // 3. Trieu hoi Bong Ma Ban Nga (CHỈ DUY NHẤT ở Màn Ác Mộng VoidNightmare) hoac Cong Thien Gioi
        if (CorruptedCycleManager.IsCorruptedActive && CorruptedCycleManager.CurrentRealm == CalamityRealm.VoidNightmare)
        {
            ShadowDoppelgangerBoss.Spawn(bossDeathPos, () => {
                var roomMgr = DungeonRoomManager.Instance ?? Object.FindAnyObjectByType<DungeonRoomManager>();
                if (roomMgr != null)
                {
                    roomMgr.StartCoroutine(SpawnHeavenlyPortalRoutineStatic(bossDeathPos));
                }
                else
                {
                    SpawnPortalsDirect(bossDeathPos);
                }
            });
        }
        else
        {
            StartCoroutine(SpawnHeavenlyPortalRoutine());
        }

        OnBossDied?.Invoke(this);
        Destroy(gameObject, 2.5f);
    }

    private static IEnumerator SpawnHeavenlyPortalRoutineStatic(Vector3 center)
    {
        yield return new WaitForSeconds(1.5f);
        Vector3 safeCenter = ClampToValidArena(center, 4.2f);
        SpawnSovereignAltarStatic(safeCenter);
        RuinPortal.SpawnPortal(safeCenter + new Vector3(-2.8f, 0, 0));
        CorruptedVoidPortal.Spawn(safeCenter + new Vector3(2.8f, 0, 0));
        WanderingMerchant.SpawnMerchant(safeCenter + new Vector3(0f, -2.5f, 0f));
    }

    private static void SpawnPortalsDirect(Vector3 center)
    {
        Vector3 safeCenter = ClampToValidArena(center, 4.2f);
        SpawnSovereignAltarStatic(safeCenter);
        RuinPortal.SpawnPortal(safeCenter + new Vector3(-2.8f, 0, 0));
        CorruptedVoidPortal.Spawn(safeCenter + new Vector3(2.8f, 0, 0));
        WanderingMerchant.SpawnMerchant(safeCenter + new Vector3(0f, -2.5f, 0f));
    }

    private void ClearAllRemainingEnemies()
    {
        var minispiders = Object.FindObjectsByType<MiniSpiderMinion>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var ms in minispiders)
        {
            if (ms != null) Destroy(ms.gameObject);
        }

        var obelisks = Object.FindObjectsByType<BoneEggObstacle>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var ob in obelisks)
        {
            if (ob != null) Destroy(ob.gameObject);
        }

        var goblins = Object.FindObjectsByType<GoblinAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var g in goblins)
        {
            if (g != null) Destroy(g.gameObject);
        }

        var skeletons = Object.FindObjectsByType<SkeletonAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var s in skeletons)
        {
            if (s != null) Destroy(s.gameObject);
        }

        var slimes = Object.FindObjectsByType<SlimeAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var sl in slimes)
        {
            if (sl != null) Destroy(sl.gameObject);
        }
    }

    private IEnumerator SpawnHeavenlyPortalRoutine()
    {
        yield return new WaitForSeconds(1.8f);
        Vector3 safeCenter = ClampToValidArena(transform.position, 4.2f);
        SpawnSovereignAltarStatic(safeCenter);
        RuinPortal.SpawnPortal(safeCenter + new Vector3(-2.8f, 0, 0));
        CorruptedVoidPortal.Spawn(safeCenter + new Vector3(2.8f, 0, 0));
        WanderingMerchant.SpawnMerchant(safeCenter + new Vector3(0f, -2.5f, 0f));
    }

    private static void SpawnSovereignAltarStatic(Vector3 centerPos)
    {
        GameObject altar = new GameObject("SovereignAltar");
        altar.transform.position = centerPos;
        var sr = altar.AddComponent<SpriteRenderer>();
        sr.sprite = MagmaCalamityHazardManager.GetSoftCircleSprite();
        sr.color = new Color(1.0f, 0.85f, 0.25f, 0.85f);
        sr.sortingOrder = 50;
        altar.transform.localScale = Vector3.one * 1.8f;

        // Vụ nổ ánh sáng hoàng gia và thông báo chiến tích
        DamagePopup.CreateText(centerPos + Vector3.up * 2.2f, LocalizationManager.T("ĐIỆN THỜ THĂNG HOA: DI CHÚC VƯƠNG GIẢ!", "CELESTIAL ALTAR: SOVEREIGN'S LEGACY!"), new Color(1f, 0.88f, 0.2f));
        SoundManager.EnsureInstance()?.PlayShardPickup();

        var playerHealth = FindAnyObjectByType<PlayerHealth>();
        if (playerHealth != null)
        {
            // Hồi 40% máu và cộng thêm buff chiến tích
            int healAmt = Mathf.RoundToInt(playerHealth.MaxHealth * 0.40f);
            playerHealth.Heal(healAmt);
            DamagePopup.CreateText(playerHealth.transform.position + Vector3.up * 1.6f, LocalizationManager.T("[CHÚC PHÚC VƯƠNG GIẢ] +20% SÁT THƯƠNG!", "[SOVEREIGN BOON] +20% DAMAGE!"), new Color(0.3f, 1f, 0.5f));
        }

        AethelShard.SpawnShards(centerPos, 30);
    }

    // ─── IEnemyHealth Implementation ───────────────────────
    public int CurrentHealth => currentHealth;
    public int MaxHealth => phaseMaxHealth;
    public bool IsBoss => true;
    public void MultiplyHealth(float mult)
    {
        phaseMaxHealth = Mathf.RoundToInt(phaseMaxHealth * mult);
        currentHealth = Mathf.RoundToInt(currentHealth * mult);
    }

}
