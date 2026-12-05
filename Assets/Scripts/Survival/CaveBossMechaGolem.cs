using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Boss Hầm Ngục Hang Cổ: CỰ THẠCH CƠ GIỚI (Mecha-Stone Golem)
/// - Đứng uy nghi tại CHÍNH GIỮA TÂM HANG (kích thước 1.55x, 55,000 HP, Collider tương xứng).
/// - 4 Kỹ năng hỏa lực & phá địa hình xuyên suốt 3 Phase máu:
///   1. Loạt Tay Tên Lửa (Arm Projectile Volley)
///   2. Mưa Dòng Chảy Cổ Ngữ (Dripping Runoff AoE) -> GÂY CHOÁNG (STUN 1.15s)!
///   3. 4 Tia Laser Vuông Góc 90° (tâm chính xác tại Boss, hitbox chuẩn pixel) -> PHÁ 50% GIÁP ẢO!
///   4. Gỡ Địa Hình Ném Vào Player (Rip & Throw Terrain 2x2) -> tạo Hố Vực Thẳm rơi xuống chết ngay lập tức!
///      (Vị trí trung tâm Boss đứng vĩnh viễn KHÔNG bao giờ bị gỡ!)
/// </summary>
public class CaveBossMechaGolem : MonoBehaviour, IDamageable, IEnemyHealth
{
    public int MaxHealth { get; private set; } = 55000;
    public int CurrentHealth { get; private set; } = 55000;
    public bool IsBoss => true;

    public void MultiplyHealth(float mult)
    {
        if (mult <= 0f) return;
        MaxHealth = Mathf.Max(500, Mathf.RoundToInt(MaxHealth * mult));
        CurrentHealth = Mathf.Clamp(Mathf.RoundToInt(CurrentHealth * mult), 1, MaxHealth);
        UpdateBossHud();
    }

    private Rect arenaBounds;
    private Action onBossDefeated;

    private static Sprite[] cachedBossSheet;
    private static Sprite[] cachedArmProj;
    private static Sprite[] cachedLaserFrames;
    private static Sprite[] cachedDripFrames;
    private static Sprite[] cachedStunStars;
    private static Sprite cachedSoftCircle;
    private static Sprite cachedPixelSquare;

    private SpriteRenderer sr;
    private Transform playerTf;
    private Vector3 lockedAnchorPos;

    private int currentPhase = 1;
    private bool isDead = false;
    private bool isCasting = false;
    private float flashTimer = 0f;
    private int skillCycle = 0;
    private bool laserDiagonalToggle = false;

    private Coroutine combatLoopRoutine;
    private Coroutine stunRoutine;
    private GameObject activeStunVfxObj;

    private Canvas hudCanvas;
    private RectTransform hpFillRt;
    private Image hpFillImg;
    private TextMeshProUGUI nameText;
    private TextMeshProUGUI hpValText;
    private TextMeshProUGUI phaseText;

    private readonly List<GameObject> activeVfx = new List<GameObject>();

    public static void EnsureSharedSpritesLoaded()
    {
        const string dir = "Enemies/Survival/CaveDungeon/";
        if (cachedBossSheet == null || cachedBossSheet.Length == 0)
            cachedBossSheet = Resources.LoadAll<Sprite>(dir + "mecha_golem_sheet");

        if (cachedArmProj == null || cachedArmProj.Length == 0)
        {
            var rawArm = Resources.LoadAll<Sprite>(dir + "mecha_arm_proj");
            if (rawArm != null && rawArm.Length >= 6)
            {
                cachedArmProj = new Sprite[6];
                Array.Copy(rawArm, cachedArmProj, 6);
            }
            else cachedArmProj = rawArm;
        }

        if (cachedLaserFrames == null || cachedLaserFrames.Length == 0)
            cachedLaserFrames = Resources.LoadAll<Sprite>(dir + "mecha_laser_sheet");

        if (cachedDripFrames == null || cachedDripFrames.Length == 0)
            cachedDripFrames = Resources.LoadAll<Sprite>(dir + "vfx_dripping_runoff");

        if (cachedStunStars == null || cachedStunStars.Length == 0)
            cachedStunStars = Resources.LoadAll<Sprite>("Survival/VFX/vfx_stun_stars");

        if (cachedSoftCircle == null)
        {
            int sz = 64;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            float c = (sz - 1) * 0.5f;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c)) / c;
                    float a = d > 1f ? 0f : (d > 0.82f ? 0.9f : 0.28f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            cachedSoftCircle = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), sz);
        }

        if (cachedPixelSquare == null)
        {
            Texture2D sq = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            Color[] cols = new Color[16];
            for (int i = 0; i < 16; i++) cols[i] = Color.white;
            sq.SetPixels(cols);
            sq.Apply();
            cachedPixelSquare = Sprite.Create(sq, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
        }
    }

    public static Sprite[] BossSheet => cachedBossSheet;
    public static Sprite[] LaserFrames => cachedLaserFrames;
    public static Sprite PixelSquare => cachedPixelSquare;

    public void Initialize(Rect roomBounds, int maxHp, Action onDefeated)
    {
        arenaBounds = roomBounds;
        MaxHealth = maxHp;
        CurrentHealth = maxHp;
        onBossDefeated = onDefeated;
        lockedAnchorPos = transform.position;

        gameObject.tag = "Enemy";
        int enemyLayer = LayerMask.NameToLayer("Enemy");
        if (enemyLayer >= 0) gameObject.layer = enemyLayer;

        EnsureSharedSpritesLoaded();

        // Tăng kích thước Boss to uy nghi (1.55x) + Collider tương xứng
        transform.localScale = new Vector3(1.55f, 1.55f, 1f);

        sr = gameObject.AddComponent<SpriteRenderer>();
        if (cachedBossSheet != null && cachedBossSheet.Length > 0) sr.sprite = cachedBossSheet[0];
        sr.sortingOrder = 15100;

        var rb = gameObject.AddComponent<Rigidbody2D>();
        rb.bodyType = RigidbodyType2D.Kinematic;

        var col = gameObject.AddComponent<BoxCollider2D>();
        col.size = new Vector2(2.35f, 2.55f); // Nhân 1.55x -> ~3.6m x 4.0m khớp đúng thân Boss khổng lồ!
        col.offset = new Vector2(0f, 0.08f);

        BuildBossHud();
        UpdateBossHud();

        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.PlayBossRoar();
            SoundManager.Instance.PlayBossWarning();
        }

        combatLoopRoutine = StartCoroutine(BossCombatLoop());
    }

    private void OnEnable()
    {
        LocalizationManager.OnLanguageChanged += UpdateBossHud;
    }

    private void OnDisable()
    {
        LocalizationManager.OnLanguageChanged -= UpdateBossHud;
    }

    private void OnDestroy()
    {
        ClearStunImmediate();
        CleanupActiveVfx();
        if (hudCanvas != null) Destroy(hudCanvas.gameObject);
    }

    private void CleanupActiveVfx()
    {
        for (int i = 0; i < activeVfx.Count; i++)
        {
            if (activeVfx[i] != null) Destroy(activeVfx[i]);
        }
        activeVfx.Clear();
    }

    private void Update()
    {
        if (isDead || Time.timeScale <= 0.001f) return;

        if (playerTf == null)
        {
            var p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) playerTf = p.transform;
        }

        if (playerTf != null && !isCasting)
        {
            sr.flipX = (playerTf.position.x < transform.position.x);
        }

        if (flashTimer > 0f)
        {
            flashTimer -= Time.deltaTime;
            sr.color = flashTimer > 0f
                ? new Color(1f, 0.5f, 0.5f, 1f)
                : (currentPhase == 3 ? new Color(1f, 0.78f, 0.78f, 1f) : Color.white);
        }
    }

    private void LateUpdate()
    {
        // Khóa cứng tuyệt đối tâm Boss tại vị trí giữa hang -> Ulti hay kỹ năng đẩy lùi của Player KHÔNG THỂ xê dịch Boss!
        if (!isDead) transform.position = lockedAnchorPos;
    }

    // =========================================================================
    // VÒNG LẶP CHIẾN ĐẤU 3 PHASE (4 KỸ NĂNG: TAY TÊN LỬA / MƯA CHOÁNG / 4 LASER 90° / GỠ ĐỊA HÌNH)
    // =========================================================================
    private IEnumerator BossCombatLoop()
    {
        yield return PlayRowAnim(10, 17, 10f);

        while (!isDead)
        {
            if (PlayerHealth.IsPlayerDead || playerTf == null)
            {
                yield return PlayRowAnim(0, 3, 6f);
                continue;
            }

            float wait = (currentPhase == 1) ? 1.65f : (currentPhase == 2 ? 1.15f : 0.75f);
            float t = 0f;
            while (t < wait && !isDead)
            {
                t += Time.deltaTime;
                SetBossFrame(((int)(t * 6f)) % 4);
                yield return null;
            }
            if (isDead) break;

            isCasting = true;
            int pick = skillCycle++;

            if (currentPhase == 1)
            {
                int mod = pick % 3;
                if (mod == 0)      yield return CastArmVolley(4, 9.5f, 45);
                else if (mod == 1) yield return CastDrippingRunoff(5, 55);
                else               yield return CastRipAndThrowTerrain(70);
            }
            else if (currentPhase == 2)
            {
                int mod = pick % 4;
                if (mod == 0)      yield return CastFourWayCrossLaser(70);
                else if (mod == 1) yield return CastRipAndThrowTerrain(78);
                else if (mod == 2) yield return CastDrippingRunoff(6, 65);
                else               yield return CastArmVolley(6, 10.6f, 55);
            }
            else
            {
                int mod = pick % 4;
                if (mod == 0)      yield return CastFourWayCrossLaser(85);
                else if (mod == 1) yield return CastRipAndThrowTerrain(88);
                else if (mod == 2) yield return CastDrippingRunoff(8, 75);
                else               yield return CastArmVolley(8, 11.8f, 65);
            }

            isCasting = false;
        }
    }

    // SKILL 1: Loạt Tay Tên Lửa
    private IEnumerator CastArmVolley(int count, float speed, int dmg)
    {
        if (playerTf != null) sr.flipX = (playerTf.position.x < transform.position.x);
        yield return PlayRowAnim(20, 24, 12f);
        if (isDead) yield break;

        Vector2 baseDir = playerTf != null
            ? ((Vector2)(playerTf.position - transform.position)).normalized
            : Vector2.down;
        float baseAngle = Mathf.Atan2(baseDir.y, baseDir.x) * Mathf.Rad2Deg;
        float spreadStep = (count <= 4) ? 16f : (count <= 6 ? 14f : 12f);
        float startAngle = baseAngle - spreadStep * (count - 1) * 0.5f;

        for (int i = 0; i < count; i++)
        {
            float rad = (startAngle + i * spreadStep) * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            GameObject pGo = new GameObject("MechaArmProjectile");
            pGo.transform.position = transform.position + (Vector3)(dir * 1.6f);
            var proj = pGo.AddComponent<CaveSimpleProjectile>();
            proj.Launch(dir, speed, dmg, cachedArmProj, 0.52f, 3.8f, rotateTowardDir: true);
        }

        yield return PlayRowAnim(25, 28, 12f);
    }

    // SKILL 2: Mưa Dòng Chảy Cổ Ngữ (Gây Choáng 1.15s)
    private IEnumerator CastDrippingRunoff(int strikeCount, int dmg)
    {
        yield return PlayRowAnim(60, 65, 11f);
        if (isDead) yield break;

        var targets = new List<Vector3>(strikeCount);
        var warnings = new List<GameObject>(strikeCount);

        for (int i = 0; i < strikeCount; i++)
        {
            Vector3 pos;
            if (i == 0 && playerTf != null) pos = playerTf.position;
            else if (i < 3 && playerTf != null)
            {
                Vector2 rnd = UnityEngine.Random.insideUnitCircle * 4.5f;
                pos = playerTf.position + new Vector3(rnd.x, rnd.y, 0f);
            }
            else
            {
                pos = new Vector3(
                    UnityEngine.Random.Range(arenaBounds.xMin + 1.5f, arenaBounds.xMax - 1.5f),
                    UnityEngine.Random.Range(arenaBounds.yMin + 1.5f, arenaBounds.yMax - 2.0f),
                    0f
                );
            }
            pos.x = Mathf.Clamp(pos.x, arenaBounds.xMin + 1f, arenaBounds.xMax - 1f);
            pos.y = Mathf.Clamp(pos.y, arenaBounds.yMin + 1f, arenaBounds.yMax - 1.5f);
            targets.Add(pos);

            GameObject warn = new GameObject("DrippingWarn");
            warn.transform.position = pos;
            warn.transform.localScale = new Vector3(2.8f, 2.2f, 1f);
            var wsr = warn.AddComponent<SpriteRenderer>();
            wsr.sprite = cachedSoftCircle;
            wsr.color = new Color(0.25f, 0.92f, 1f, 0.72f);
            wsr.sortingOrder = 14900;
            warnings.Add(warn);
            activeVfx.Add(warn);
        }

        float wt = 0f;
        while (wt < 0.78f && !isDead)
        {
            wt += Time.deltaTime;
            float pulse = 0.55f + 0.35f * Mathf.Sin(wt * 18f);
            for (int i = 0; i < warnings.Count; i++)
                if (warnings[i] != null)
                    warnings[i].GetComponent<SpriteRenderer>().color = new Color(0.25f, 0.92f, 1f, pulse);
            yield return null;
        }

        for (int i = 0; i < warnings.Count; i++)
            if (warnings[i] != null) Destroy(warnings[i]);

        if (isDead) yield break;

        for (int i = 0; i < targets.Count; i++)
            StartCoroutine(PlayDripStrikeAt(targets[i], dmg));

        yield return PlayRowAnim(66, 69, 10f);
    }

    private IEnumerator PlayDripStrikeAt(Vector3 pos, int dmg)
    {
        GameObject fx = new GameObject("DrippingRunoffStrike");
        fx.transform.position = pos + new Vector3(0f, 1.15f, 0f);
        fx.transform.localScale = new Vector3(1.15f, 1.15f, 1f);
        var fsr = fx.AddComponent<SpriteRenderer>();
        fsr.sortingOrder = 15400;
        activeVfx.Add(fx);

        bool dealtHit = false;
        int totalFrames = (cachedDripFrames != null && cachedDripFrames.Length > 0) ? Mathf.Min(15, cachedDripFrames.Length) : 1;

        for (int f = 0; f < totalFrames; f++)
        {
            if (isDead || fx == null || fsr == null) yield break;
            if (cachedDripFrames != null && f < cachedDripFrames.Length) fsr.sprite = cachedDripFrames[f];

            if (!dealtHit && f >= 5 && f <= 9 && playerTf != null && !PlayerHealth.IsPlayerDead)
            {
                if (Vector2.Distance(pos, playerTf.position) <= 1.35f)
                {
                    if (DamagePlayer(dmg, shatterHalfShield: false))
                    {
                        dealtHit = true;
                        ApplyStunToPlayer(1.15f);
                    }
                }
            }
            yield return new WaitForSeconds(0.055f);
        }

        if (fx != null) Destroy(fx);
    }

    // SKILL 3: 4 TIA LASER VUÔNG GÓC 90° TỎA TỪ CHÍNH TÂM BOSS (Hitbox chuẩn xác theo tia hiển thị!)
    private IEnumerator CastFourWayCrossLaser(int dmg)
    {
        Vector3 origin = transform.position; // Tâm chính xác của Boss!
        float baseDeg = laserDiagonalToggle ? 45f : 0f; // Luân phiên chữ thập + (0°) và chữ X (45°)
        laserDiagonalToggle = !laserDiagonalToggle;

        float[] angles = { baseDeg, baseDeg + 90f, baseDeg + 180f, baseDeg + 270f };
        const float beamLen = 14.5f;

        // 1. Hiện 4 đường tia cảnh báo đỏ mảnh (0.55s) để người chơi nhìn rõ hướng né
        var warnLines = new List<GameObject>(4);
        for (int i = 0; i < 4; i++)
        {
            float rad = angles[i] * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            GameObject wl = new GameObject($"LaserWarn_{i}");
            wl.transform.position = origin + (Vector3)(dir * (beamLen * 0.5f));
            wl.transform.rotation = Quaternion.Euler(0f, 0f, angles[i]);
            wl.transform.localScale = new Vector3(beamLen, 0.22f, 1f);
            var wsr = wl.AddComponent<SpriteRenderer>();
            wsr.sprite = cachedPixelSquare;
            wsr.color = new Color(1f, 0.25f, 0.25f, 0.55f);
            wsr.sortingOrder = 14920;
            warnLines.Add(wl);
            activeVfx.Add(wl);
        }

        // Boss nạp mắt laser song song với đường cảnh báo
        yield return PlayRowAnim(50, 56, 12f);

        for (int i = 0; i < warnLines.Count; i++)
            if (warnLines[i] != null) Destroy(warnLines[i]);

        if (isDead) yield break;

        // 2. Bắn đồng loạt 4 tia Laser vuông góc 90° từ chính tâm Boss
        var beams = new List<GameObject>(4);
        var beamSrs = new List<SpriteRenderer>(4);
        var dirs = new Vector2[4];

        for (int i = 0; i < 4; i++)
        {
            float rad = angles[i] * Mathf.Deg2Rad;
            dirs[i] = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));

            GameObject bGo = new GameObject($"BossCrossLaser_{i}");
            bGo.transform.position = origin;
            bGo.transform.rotation = Quaternion.Euler(0f, 0f, angles[i]);
            bGo.transform.localScale = new Vector3(1.55f, 0.92f, 1f);

            var bsr = bGo.AddComponent<SpriteRenderer>();
            bsr.sortingOrder = 15450;
            beams.Add(bGo);
            beamSrs.Add(bsr);
            activeVfx.Add(bGo);
        }

        bool dealtHit = false;
        int total = (cachedLaserFrames != null && cachedLaserFrames.Length > 0) ? cachedLaserFrames.Length : 1;

        for (int f = 0; f < total; f++)
        {
            if (isDead) break;
            for (int i = 0; i < 4; i++)
            {
                if (beams[i] == null || beamSrs[i] == null) continue;
                if (cachedLaserFrames != null && f < cachedLaserFrames.Length)
                    beamSrs[i].sprite = cachedLaserFrames[f];
            }

            // Hitbox CHẶT & CHUẨN XÁC theo lõi sáng của tia (perp <= 0.44m, chỉ tính ở frame tia rực nhất 9..12!)
            if (!dealtHit && f >= 9 && f <= 12 && playerTf != null && !PlayerHealth.IsPlayerDead)
            {
                Vector2 toP = (Vector2)(playerTf.position - origin);
                for (int i = 0; i < 4; i++)
                {
                    float proj = Vector2.Dot(toP, dirs[i]);
                    float perp = Mathf.Abs(toP.x * dirs[i].y - toP.y * dirs[i].x);
                    if (proj >= 1.2f && proj <= beamLen && perp <= 0.44f)
                    {
                        if (DamagePlayer(dmg, shatterHalfShield: true))
                        {
                            dealtHit = true;
                            break;
                        }
                    }
                }
            }
            yield return new WaitForSeconds(0.055f);
        }

        for (int i = 0; i < beams.Count; i++)
            if (beams[i] != null) Destroy(beams[i]);
    }

    // SKILL 4: GỠ 1 KHỐI ĐỊA HÌNH 2×2 CỦA HANG NÉM VÀO PLAYER -> ĐỂ LẠI HỐ VỰC THẲM RƠI CHẾT NGAY!
    private IEnumerator CastRipAndThrowTerrain(int dmg)
    {
        var waveCtrl = CaveDungeonWaveController.Instance;
        if (waveCtrl == null || !waveCtrl.TrySelectTerrainChunkToRip(transform.position, out Vector3 chunkCenter, out List<Vector3Int> cells, out Sprite rockSprite))
        {
            // Nếu đã gỡ gần hết sàn an toàn -> chuyển sang bắn Tay Tên Lửa
            yield return CastArmVolley(5, 10.5f, 55);
            yield break;
        }

        // Boss vươn tay bẩy địa hình (Row 6) + cảnh báo vùng sàn sắp bị gỡ (0.65s)
        GameObject ripWarn = new GameObject("TerrainRipWarn");
        ripWarn.transform.position = chunkCenter;
        ripWarn.transform.localScale = new Vector3(2.05f, 2.05f, 1f);
        var rsr = ripWarn.AddComponent<SpriteRenderer>();
        rsr.sprite = cachedPixelSquare;
        rsr.color = new Color(1f, 0.45f, 0.15f, 0.58f);
        rsr.sortingOrder = 14850;
        activeVfx.Add(ripWarn);

        DamagePopup.CreateText(transform.position + new Vector3(0f, 3.2f, 0f),
            LocalizationManager.T("GỠ ĐỊA HÌNH!", "TERRAIN RIP!"),
            new Color(1f, 0.65f, 0.25f));

        yield return PlayRowAnim(60, 65, 10f);
        if (ripWarn != null) Destroy(ripWarn);
        if (isDead) yield break;

        // XÓA 4 Ô SÀN & TẠO HỐ VỰC THẲM (Rơi xuống là chết ngay lập tức!)
        waveCtrl.CommitRipTerrainChunk(cells, chunkCenter);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayBossSlam();

        // Ném khối đá 2×2 vừa gỡ bay vòng cung thẳng tới vị trí Player!
        Vector3 targetPos = playerTf != null ? playerTf.position : (transform.position + Vector3.down * 5f);
        targetPos.x = Mathf.Clamp(targetPos.x, arenaBounds.xMin + 1f, arenaBounds.xMax - 1f);
        targetPos.y = Mathf.Clamp(targetPos.y, arenaBounds.yMin + 1f, arenaBounds.yMax - 1f);

        // Vòng cảnh báo điểm rơi của khối đá
        GameObject landWarn = new GameObject("BoulderLandWarn");
        landWarn.transform.position = targetPos;
        landWarn.transform.localScale = new Vector3(3.2f, 2.5f, 1f);
        var lsr = landWarn.AddComponent<SpriteRenderer>();
        lsr.sprite = cachedSoftCircle;
        lsr.color = new Color(1f, 0.25f, 0.20f, 0.72f);
        lsr.sortingOrder = 14910;
        activeVfx.Add(landWarn);

        GameObject boulder = new GameObject("RippedTerrainBoulder");
        boulder.transform.position = chunkCenter;
        boulder.transform.localScale = new Vector3(1.85f, 1.85f, 1f);
        var bSr = boulder.AddComponent<SpriteRenderer>();
        bSr.sprite = rockSprite != null ? rockSprite : cachedPixelSquare;
        bSr.color = new Color(0.86f, 0.78f, 0.64f, 1f);
        bSr.sortingOrder = 15460;
        activeVfx.Add(boulder);

        float t = 0f;
        const float flyDur = 0.78f;
        while (t < flyDur && !isDead && boulder != null)
        {
            t += Time.deltaTime;
            float u = Mathf.Clamp01(t / flyDur);
            float arc = Mathf.Sin(u * Mathf.PI) * 3.4f;
            boulder.transform.position = Vector3.Lerp(chunkCenter, targetPos, u) + new Vector3(0f, arc, 0f);
            boulder.transform.Rotate(0f, 0f, 260f * Time.deltaTime);
            yield return null;
        }

        if (landWarn != null) Destroy(landWarn);
        if (boulder != null) Destroy(boulder);
        if (isDead) yield break;

        if (SoundManager.Instance != null) SoundManager.Instance.PlayBossSlam();
        if (playerTf != null && !PlayerHealth.IsPlayerDead && Vector2.Distance(targetPos, playerTf.position) <= 1.65f)
        {
            DamagePlayer(dmg, shatterHalfShield: false);
        }

        yield return PlayRowAnim(66, 69, 10f);
    }

    public static bool DamagePlayerStatic(Transform playerTf, int dmg, bool shatterHalfShield)
    {
        var pc = playerTf != null ? playerTf.GetComponent<PlayerController>() : null;
        if (pc != null && pc.IsDashing()) return false;

        var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
        if (ph != null && !ph.IsDead && !ph.isInvulnerable)
        {
            if (shatterHalfShield)
            {
                int lostShield = ph.ShatterVirtualShieldPercent(0.50f);
                if (lostShield > 0 && playerTf != null)
                {
                    DamagePopup.CreateText(playerTf.position + new Vector3(0f, 2.35f, 0f),
                        LocalizationManager.T($"VỠ 50% GIÁP ẢO (-{lostShield:N0})!", $"50% SHIELD SHATTERED (-{lostShield:N0})!"),
                        new Color(0.32f, 0.94f, 1f));
                }
            }
            ph.TakeDamage(dmg);
            if (SoundManager.Instance != null) SoundManager.Instance.PlayPlayerHurt();
            return true;
        }
        return false;
    }

    private bool DamagePlayer(int dmg, bool shatterHalfShield)
    {
        return DamagePlayerStatic(playerTf, dmg, shatterHalfShield);
    }

    // =========================================================================
    // CHOÁNG (STUN)
    // =========================================================================
    private void ApplyStunToPlayer(float duration)
    {
        if (playerTf == null || PlayerHealth.IsPlayerDead) return;
        if (stunRoutine != null) StopCoroutine(stunRoutine);
        stunRoutine = StartCoroutine(PlayerStunRoutine(duration));
    }

    private IEnumerator PlayerStunRoutine(float duration)
    {
        SurvivalBossGolem.SetExternalPlayerStun(true);
        var pc = playerTf != null ? playerTf.GetComponent<PlayerController>() : null;
        var rb = playerTf != null ? playerTf.GetComponent<Rigidbody2D>() : null;
        if (pc != null) pc.SetCanMove(false);
        if (rb != null) rb.linearVelocity = Vector2.zero;

        if (playerTf != null)
        {
            DamagePopup.CreateText(playerTf.position + new Vector3(0f, 2.0f, 0f),
                LocalizationManager.T("CHOÁNG!", "STUNNED!"),
                new Color(1f, 0.86f, 0.22f));
        }

        if (activeStunVfxObj != null) Destroy(activeStunVfxObj);
        SpriteRenderer stunSr = null;
        if (cachedStunStars != null && cachedStunStars.Length > 0 && playerTf != null)
        {
            activeStunVfxObj = new GameObject("CavePlayerStunStars");
            activeStunVfxObj.transform.localScale = Vector3.one * 0.95f;
            stunSr = activeStunVfxObj.AddComponent<SpriteRenderer>();
            stunSr.sprite = cachedStunStars[0];
            stunSr.sortingOrder = 16300;
        }

        float elapsed = 0f;
        float animT = 0f;
        while (elapsed < duration && !PlayerHealth.IsPlayerDead && playerTf != null)
        {
            elapsed += Time.deltaTime;
            if (rb != null) rb.linearVelocity = Vector2.zero;
            if (activeStunVfxObj != null)
            {
                activeStunVfxObj.transform.position = playerTf.position + new Vector3(0f, 1.85f, 0f);
                if (stunSr != null && cachedStunStars != null && cachedStunStars.Length > 1)
                {
                    animT += Time.deltaTime * 16f;
                    stunSr.sprite = cachedStunStars[((int)animT) % cachedStunStars.Length];
                }
            }
            yield return null;
        }

        ClearStunImmediate();
    }

    private void ClearStunImmediate()
    {
        SurvivalBossGolem.SetExternalPlayerStun(false);
        if (activeStunVfxObj != null)
        {
            Destroy(activeStunVfxObj);
            activeStunVfxObj = null;
        }
        if (playerTf != null)
        {
            var pc = playerTf.GetComponent<PlayerController>();
            if (pc != null) pc.SetCanMove(true);
        }
        stunRoutine = null;
    }

    private void SetBossFrame(int idx)
    {
        if (cachedBossSheet != null && idx >= 0 && idx < cachedBossSheet.Length)
            sr.sprite = cachedBossSheet[idx];
    }

    private IEnumerator PlayRowAnim(int startIdx, int endIdx, float fps)
    {
        float dt = 1f / Mathf.Max(1f, fps);
        for (int i = startIdx; i <= endIdx; i++)
        {
            if (isDead) yield break;
            SetBossFrame(i);
            yield return new WaitForSeconds(dt);
        }
    }

    // =========================================================================
    // NHẬN SÁT THƯƠNG, CHUYỂN PHASE & CHẾT
    // =========================================================================
    public void TakeDamage(int damage)
    {
        if (isDead || damage <= 0) return;

        CurrentHealth = Mathf.Max(0, CurrentHealth - damage);
        flashTimer = 0.12f;

        DamagePopup.CreateText(transform.position + new Vector3(UnityEngine.Random.Range(-0.6f, 0.6f), 2.8f, 0f),
            $"-{damage}", new Color(0.68f, 0.94f, 1f));

        float ratio = (float)CurrentHealth / Mathf.Max(1, MaxHealth);

        if (currentPhase == 1 && ratio <= 0.66f && CurrentHealth > 0)
        {
            currentPhase = 2;
            DamagePopup.CreateText(transform.position + new Vector3(0f, 3.5f, 0f),
                LocalizationManager.T("PHASE 2: 4 TIA LASER 90°!", "PHASE 2: 4-WAY LASER!"),
                new Color(0.32f, 0.92f, 1f));
            if (SoundManager.Instance != null) SoundManager.Instance.PlayBossRoar();
        }
        else if (currentPhase == 2 && ratio <= 0.33f && CurrentHealth > 0)
        {
            currentPhase = 3;
            DamagePopup.CreateText(transform.position + new Vector3(0f, 3.5f, 0f),
                LocalizationManager.T("PHASE 3: QUÁ TẢI HỎA LỰC!", "PHASE 3: OVERDRIVE!"),
                new Color(1f, 0.40f, 0.38f));
            if (SoundManager.Instance != null) SoundManager.Instance.PlayBossRoar();
        }

        UpdateBossHud();

        if (CurrentHealth <= 0)
        {
            isDead = true;
            if (combatLoopRoutine != null) StopCoroutine(combatLoopRoutine);
            StartCoroutine(DeathRoutine());
        }
    }

    private IEnumerator DeathRoutine()
    {
        ClearStunImmediate();
        CleanupActiveVfx();

        var col = GetComponent<Collider2D>();
        if (col != null) col.enabled = false;

        if (hudCanvas != null) Destroy(hudCanvas.gameObject);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayBossRoar();

        for (int i = 70; i <= 83; i++)
        {
            SetBossFrame(i);
            yield return new WaitForSeconds(0.075f);
        }

        onBossDefeated?.Invoke();
        Destroy(gameObject);
    }

    // =========================================================================
    // THANH MÁU BOSS SOULSLIKE 3 PHASE
    // =========================================================================
    private void BuildBossHud()
    {
        GameObject cGo = new GameObject("CaveBossHUD_Canvas");
        hudCanvas = cGo.AddComponent<Canvas>();
        hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        hudCanvas.sortingOrder = 60;

        var scaler = cGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        GameObject barRoot = new GameObject("BossBarRoot");
        barRoot.transform.SetParent(cGo.transform, false);
        var rootRt = barRoot.AddComponent<RectTransform>();
        rootRt.anchorMin = new Vector2(0.5f, 0.89f);
        rootRt.anchorMax = new Vector2(0.5f, 0.89f);
        rootRt.sizeDelta = new Vector2(780f, 74f);

        nameText  = CreateHudText(barRoot.transform, "BossName", new Vector2(-110f, 22f), new Vector2(540f, 34f), 26, new Color(0.98f, 0.88f, 0.58f, 1f), TextAlignmentOptions.Left);
        nameText.fontStyle = FontStyles.Bold;

        phaseText = CreateHudText(barRoot.transform, "PhaseTag", new Vector2(260f, 22f), new Vector2(240f, 34f), 22, new Color(0.45f, 0.92f, 1f, 1f), TextAlignmentOptions.Right);
        phaseText.fontStyle = FontStyles.Bold;

        GameObject bg = new GameObject("BarFrame");
        bg.transform.SetParent(barRoot.transform, false);
        var bgRt = bg.AddComponent<RectTransform>();
        bgRt.anchoredPosition = new Vector2(0f, -14f);
        bgRt.sizeDelta = new Vector2(780f, 28f);
        bg.AddComponent<Image>().color = new Color(0.68f, 0.54f, 0.28f, 1f);

        GameObject inner = new GameObject("BarBg");
        inner.transform.SetParent(bg.transform, false);
        var innerRt = inner.AddComponent<RectTransform>();
        innerRt.anchorMin = Vector2.zero;
        innerRt.anchorMax = Vector2.one;
        innerRt.offsetMin = new Vector2(3f, 3f);
        innerRt.offsetMax = new Vector2(-3f, -3f);
        inner.AddComponent<Image>().color = new Color(0.10f, 0.08f, 0.12f, 0.96f);

        GameObject fill = new GameObject("BarFill");
        fill.transform.SetParent(inner.transform, false);
        hpFillRt = fill.AddComponent<RectTransform>();
        hpFillRt.anchorMin = Vector2.zero;
        hpFillRt.anchorMax = Vector2.one;
        hpFillRt.offsetMin = Vector2.zero;
        hpFillRt.offsetMax = Vector2.zero;
        hpFillImg = fill.AddComponent<Image>();
        hpFillImg.color = new Color(0.24f, 0.72f, 0.86f, 1f);

        AddPhaseTick(inner.transform, 0.333f);
        AddPhaseTick(inner.transform, 0.666f);

        hpValText = CreateHudText(inner.transform, "HpVal", Vector2.zero, new Vector2(760f, 24f), 18, Color.white, TextAlignmentOptions.Center);
        hpValText.fontStyle = FontStyles.Bold;
    }

    private static void AddPhaseTick(Transform parent, float normX)
    {
        GameObject t = new GameObject("PhaseTick");
        t.transform.SetParent(parent, false);
        var rt = t.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(normX, 0f);
        rt.anchorMax = new Vector2(normX, 1f);
        rt.sizeDelta = new Vector2(3f, 0f);
        t.AddComponent<Image>().color = new Color(0.98f, 0.90f, 0.62f, 0.85f);
    }

    private void UpdateBossHud()
    {
        if (hpFillRt == null || nameText == null) return;
        float ratio = Mathf.Clamp01((float)CurrentHealth / Mathf.Max(1, MaxHealth));
        hpFillRt.anchorMax = new Vector2(ratio, 1f);

        hpFillImg.color = currentPhase == 1
            ? new Color(0.24f, 0.72f, 0.86f, 1f)
            : (currentPhase == 2 ? new Color(0.86f, 0.56f, 0.20f, 1f) : new Color(0.88f, 0.24f, 0.26f, 1f));

        nameText.text  = LocalizationManager.T("CỰ THẠCH CƠ GIỚI", "MECHA-STONE GOLEM");
        phaseText.text = $"PHASE {currentPhase} / 3";
        hpValText.text = $"{CurrentHealth:N0} / {MaxHealth:N0}";
    }

    private static TextMeshProUGUI CreateHudText(Transform parent, string name, Vector2 pos, Vector2 size, float fs, Color col, TextAlignmentOptions align)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.fontSize = fs;
        tmp.color = col;
        tmp.alignment = align;
        return tmp;
    }
}

/// <summary>
/// Phân Thân Cự Thạch Tí Hon (10 phiên bản nhỏ tạo thành vòng tròn 360° sau khi Boss chính vỡ vụn).
/// </summary>
public class CaveMiniMechaGolem : MonoBehaviour, IDamageable, IEnemyHealth
{
    public int MaxHealth { get; private set; } = 1200;
    public int CurrentHealth { get; private set; } = 1200;
    public bool IsBoss => false;

    public void MultiplyHealth(float mult)
    {
        if (mult <= 0f) return;
        MaxHealth = Mathf.Max(100, Mathf.RoundToInt(MaxHealth * mult));
        CurrentHealth = Mathf.Clamp(Mathf.RoundToInt(CurrentHealth * mult), 1, MaxHealth);
    }

    private SpriteRenderer sr;
    private Transform playerTf;
    private Vector3 lockedAnchorPos;
    private Transform hpFillTf;
    private GameObject hpBarRoot;
    private GameObject activeBeam;
    private Coroutine laserLoopRoutine;
    private Action<CaveMiniMechaGolem> onDiedCallback;

    private bool isDead = false;
    private float flashTimer = 0f;
    private float initialDelay = 1.2f;
    private float fireInterval = 3.6f;

    private static Sprite solidPixel;

    public void Initialize(int maxHp, float startDelay, Action<CaveMiniMechaGolem> onDied)
    {
        MaxHealth = maxHp;
        CurrentHealth = maxHp;
        initialDelay = startDelay;
        onDiedCallback = onDied;
        lockedAnchorPos = transform.position;

        gameObject.tag = "Enemy";
        int enemyLayer = LayerMask.NameToLayer("Enemy");
        if (enemyLayer >= 0) gameObject.layer = enemyLayer;

        CaveBossMechaGolem.EnsureSharedSpritesLoaded();

        transform.localScale = new Vector3(0.48f, 0.48f, 1f);

        sr = gameObject.AddComponent<SpriteRenderer>();
        var sheet = CaveBossMechaGolem.BossSheet;
        if (sheet != null && sheet.Length > 0) sr.sprite = sheet[0];
        gameObject.AddComponent<AutoDepthSort>();

        var rb = gameObject.AddComponent<Rigidbody2D>();
        rb.bodyType = RigidbodyType2D.Kinematic;

        var col = gameObject.AddComponent<BoxCollider2D>();
        col.size = new Vector2(1.9f, 2.1f);

        BuildMiniHpBar();
        laserLoopRoutine = StartCoroutine(MiniLaserLoop());
    }

    private void OnDestroy()
    {
        if (activeBeam != null) Destroy(activeBeam);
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

        hpBarRoot = new GameObject("MiniHPBar");
        hpBarRoot.transform.SetParent(transform, false);
        hpBarRoot.transform.localPosition = new Vector3(0f, 1.95f, 0f);

        var bg = new GameObject("Bg");
        bg.transform.SetParent(hpBarRoot.transform, false);
        bg.transform.localScale = new Vector3(1.8f, 0.22f, 1f);
        var bsr = bg.AddComponent<SpriteRenderer>();
        bsr.sprite = solidPixel;
        bsr.color = new Color(0.08f, 0.06f, 0.10f, 0.9f);
        bsr.sortingOrder = 15250;

        var fill = new GameObject("Fill");
        fill.transform.SetParent(hpBarRoot.transform, false);
        fill.transform.localScale = new Vector3(1.70f, 0.14f, 1f);
        var fsr = fill.AddComponent<SpriteRenderer>();
        fsr.sprite = solidPixel;
        fsr.color = new Color(0.30f, 0.88f, 1f, 1f);
        fsr.sortingOrder = 15251;
        hpFillTf = fill.transform;
    }

    private void Update()
    {
        if (isDead || Time.timeScale <= 0.001f) return;

        if (playerTf == null)
        {
            var p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) playerTf = p.transform;
        }

        if (flashTimer > 0f)
        {
            flashTimer -= Time.deltaTime;
            sr.color = flashTimer > 0f ? new Color(1f, 0.5f, 0.5f, 1f) : new Color(0.86f, 0.96f, 1f, 1f);
        }
    }

    private void LateUpdate()
    {
        if (!isDead) transform.position = lockedAnchorPos;
    }

    private IEnumerator MiniLaserLoop()
    {
        var sheet = CaveBossMechaGolem.BossSheet;
        var laserFrames = CaveBossMechaGolem.LaserFrames;

        for (int i = 10; i <= 17; i++)
        {
            if (isDead) yield break;
            if (sheet != null && i < sheet.Length) sr.sprite = sheet[i];
            yield return new WaitForSeconds(0.07f);
        }

        float wait = initialDelay;
        while (!isDead)
        {
            float t = 0f;
            while (t < wait && !isDead)
            {
                t += Time.deltaTime;
                if (sheet != null && sheet.Length >= 4) sr.sprite = sheet[((int)(t * 6f)) % 4];
                if (playerTf != null) sr.flipX = (playerTf.position.x < transform.position.x);
                yield return null;
            }
            if (isDead) break;
            wait = fireInterval + UnityEngine.Random.Range(-0.4f, 0.6f);

            if (playerTf == null || PlayerHealth.IsPlayerDead) continue;

            Vector2 aimDir = ((Vector2)(playerTf.position - transform.position)).normalized;
            sr.flipX = (aimDir.x < 0f);

            for (int i = 50; i <= 56; i++)
            {
                if (isDead) yield break;
                if (sheet != null && i < sheet.Length) sr.sprite = sheet[i];
                yield return new WaitForSeconds(0.08f);
            }
            if (isDead) break;

            activeBeam = new GameObject("MiniGolemLaser");
            activeBeam.transform.position = transform.position;
            float angle = Mathf.Atan2(aimDir.y, aimDir.x) * Mathf.Rad2Deg;
            activeBeam.transform.rotation = Quaternion.Euler(0f, 0f, angle);
            activeBeam.transform.localScale = new Vector3(1.1f, 0.62f, 1f);
            var bsr = activeBeam.AddComponent<SpriteRenderer>();
            bsr.sortingOrder = 15420;

            bool hit = false;
            int total = (laserFrames != null && laserFrames.Length > 0) ? laserFrames.Length : 1;
            for (int f = 0; f < total; f++)
            {
                if (isDead || activeBeam == null || bsr == null) yield break;
                if (laserFrames != null && f < laserFrames.Length) bsr.sprite = laserFrames[f];

                // Hitbox chuẩn lõi tia (perp <= 0.34m, chỉ ở frame 9..12)
                if (!hit && f >= 9 && f <= 12 && playerTf != null && !PlayerHealth.IsPlayerDead)
                {
                    Vector2 toP = (Vector2)(playerTf.position - activeBeam.transform.position);
                    float proj = Vector2.Dot(toP, aimDir);
                    float perp = Mathf.Abs(toP.x * aimDir.y - toP.y * aimDir.x);
                    if (proj >= 0.5f && proj <= 10.2f && perp <= 0.34f)
                    {
                        if (CaveBossMechaGolem.DamagePlayerStatic(playerTf, 32, shatterHalfShield: true))
                            hit = true;
                    }
                }
                yield return new WaitForSeconds(0.055f);
            }

            if (activeBeam != null)
            {
                Destroy(activeBeam);
                activeBeam = null;
            }
        }
    }

    public void TakeDamage(int damage)
    {
        if (isDead || damage <= 0) return;

        CurrentHealth = Mathf.Max(0, CurrentHealth - damage);
        flashTimer = 0.12f;

        DamagePopup.CreateText(transform.position + new Vector3(0f, 1.1f, 0f),
            $"-{damage}", new Color(0.55f, 0.94f, 1f));

        if (hpFillTf != null)
        {
            float ratio = Mathf.Clamp01((float)CurrentHealth / Mathf.Max(1, MaxHealth));
            hpFillTf.localScale = new Vector3(1.70f * ratio, 0.14f, 1f);
            hpFillTf.localPosition = new Vector3(-0.85f * (1f - ratio), 0f, 0f);
        }

        if (CurrentHealth <= 0)
        {
            isDead = true;
            if (laserLoopRoutine != null) StopCoroutine(laserLoopRoutine);
            StartCoroutine(MiniDeathRoutine());
        }
    }

    private IEnumerator MiniDeathRoutine()
    {
        if (activeBeam != null) { Destroy(activeBeam); activeBeam = null; }
        var col = GetComponent<Collider2D>();
        if (col != null) col.enabled = false;
        if (hpBarRoot != null) hpBarRoot.SetActive(false);

        onDiedCallback?.Invoke(this);

        var sheet = CaveBossMechaGolem.BossSheet;
        for (int i = 70; i <= 83; i++)
        {
            if (sheet != null && i < sheet.Length) sr.sprite = sheet[i];
            yield return new WaitForSeconds(0.055f);
        }

        Destroy(gameObject);
    }
}
