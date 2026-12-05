using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Boss Sinh Tồn: VỆ THẦN ĐÁ TINH THỂ XANH (Azure Crystal Sentinel)
/// - Đóng quân tại Đấu Trường Cổ Ngữ Đông Bắc (176, 288) với vòng cổ ngữ xanh lam phát sáng & tự dọn sạch cây/đá trong bán kính 12.5m.
/// - Ngủ đông 0% CPU khi Player cách > 32m. Khi Player bước vào đấu trường (<= 13m): tỉnh giấc, bật Thanh Máu Boss Soulslike & nhạc chiến đấu!
/// - Bộ 3 kỹ năng có vùng cảnh báo (telegraph) rõ ràng + Phase 2 Nổi Giận (< 50% HP):
///   1. Trọng Quyền Nghiền Đá (Heavy Slam): cảnh báo vòng đỏ -> đấm sầm vệt trắng (Phase 2 tỏa thêm sóng xung kích 360°).
///   2. Địa Chấn Tinh Thể (Crystal Wave): cảnh báo dải thẳng -> phóng 3 (Phase 2: 5) tia gai tinh thể xanh lam.
///   3. Mưa Đá Cổ Ngữ (Falling Crystals): gọi 4-6 vòng cảnh báo rơi mảnh tinh thể từ trên cao quanh Player.
/// - Hạ gục: chạy đủ 13 frame Golem_1_die vỡ vụn -> rớt 16-20 Đá + 3-5 Tinh Thể Sao (StarCrystal) + 120 EXP + hồi sinh sau 2 ngày Sinh Tồn!
/// - 100% Resources.Load, 60 FPS Android, 100% song ngữ VI <-> EN, không đụng Story Mode.
/// </summary>
public class SurvivalBossGolem : MonoBehaviour, IDamageable, IEnemyHealth
{
    public static SurvivalBossGolem Instance { get; private set; }
    public static readonly Vector2 ARENA_CENTER = new Vector2(176f, 288f);
    public const float ARENA_RADIUS = 12.5f;
    public const float LEASH_RADIUS = 22.0f;

    public static bool IsBossEngaged => Instance != null && Instance.isEngaged && !Instance.isDead;
    public static bool IsPlayerStunned { get; private set; } = false;
    public static void SetExternalPlayerStun(bool stunned) => IsPlayerStunned = stunned;

    // IEnemyHealth (Raid Boss Sinh Tồn: 100,000 HP!)
    public int MaxHealth { get; private set; } = 100000;
    public int CurrentHealth { get; private set; } = 100000;
    public bool IsBoss => true;

    public void MultiplyHealth(float mult)
    {
        if (mult <= 0f) return;
        MaxHealth = Mathf.Max(100, Mathf.RoundToInt(MaxHealth * mult));
        CurrentHealth = Mathf.Clamp(Mathf.RoundToInt(CurrentHealth * mult), 1, MaxHealth);
        UpdateBossHudBar();
    }

    // Sprites (90x64 px/frame, PPU=24 -> ~3.75m tall boss!)
    private static Sprite[] idleFrames;
    private static Sprite[] walkFrames;
    private static Sprite[] attackFrames;
    private static Sprite[] hurtFrames;
    private static Sprite[] dieFrames;
    private static Sprite softCircleSprite;
    private static Sprite pixelSquareSprite;
    private static Material sharedUnlitMat;

    // 9 bộ VFX pixel-art thật từ pvfx-foundry (nạp 1 lần từ Resources/Survival/VFX/)
    private static Sprite[] vfxShardFlight;
    private static Sprite[] vfxShardImpact;
    private static Sprite[] vfxGroundSlam;
    private static Sprite[] vfxFrostNova;
    private static Sprite[] vfxAoeWarnCyan;
    private static Sprite[] vfxIceSpike;
    private static Sprite[] vfxWaterGeyser;
    private static Sprite[] vfxIceWall;
    private static Sprite[] vfxFrostExplosion;
    private static Sprite[] vfxBossRoar;
    private static Sprite[] vfxTeleportIn;
    private static Sprite[] vfxStunStars;
    private static Sprite arenaRockWallSprite;
    private Coroutine playerStunRoutine;
    private Coroutine barrierAnimRoutine;
    private EdgeCollider2D arenaBarrierCollider;
    private readonly List<Transform> barrierPillarTfs = new List<Transform>();
    private readonly List<Vector3> barrierPillarBasePos = new List<Vector3>();
    private readonly List<BoxCollider2D> barrierPillarColliders = new List<BoxCollider2D>();
    private GameObject activeStunVfxObj;

    private enum BossState { Dormant, Chasing, SkillSlam, SkillWave, SkillRain, Hurt, Dead }
    private BossState state = BossState.Dormant;

    private SpriteRenderer sr;
    private BoxCollider2D bodyCol;
    private Rigidbody2D bodyRb;
    private Transform playerTf;
    private SpriteRenderer auraSr;
    private GameObject arenaRoot;
    private GameObject arenaBarrierRoot;
    private readonly List<SpriteRenderer> barrierWallRenderers = new List<SpriteRenderer>();

    private bool isEngaged = false;
    private bool isPhase2 = false;
    private bool isDead = false;
    private bool isChasingMove = false;
    private Vector3 lockedCastPos;
    private float animTimer = 0f;
    private int animFrame = 0;
    private float skillCooldown = 1.6f;
    private float hurtRecoverTimer = 0f;
    private float flashTimer = 0f;
    private int nextSkillCycle = 0;
    private int diedOnDay = -1;
    private float deadElapsed = 0f;

    // Boss HP Bar HUD (Soulslike style)
    private Canvas bossHudCanvas;
    private GameObject bossHudBarRoot;
    private RectTransform bossHpFillRt;
    private Image bossHpFillImg;
    private TextMeshProUGUI bossNameText;
    private TextMeshProUGUI bossHpValueText;
    private TextMeshProUGUI bossPhaseTagText;

    public static SurvivalBossGolem EnsureSpawned()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;

        var existing = FindAnyObjectByType<SurvivalBossGolem>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }

        GameObject go = new GameObject("SurvivalBoss_AzureGolem");
        go.transform.position = new Vector3(ARENA_CENTER.x, ARENA_CENTER.y, 0f);
        go.tag = "Enemy";
        int enemyLayer = LayerMask.NameToLayer("Enemy");
        if (enemyLayer >= 0) go.layer = enemyLayer;

        Instance = go.AddComponent<SurvivalBossGolem>();
        return Instance;
    }

    void Awake()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene())
        {
            Destroy(gameObject);
            return;
        }
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        EnsureSpritesLoaded();
        ClearArenaObstacles();
        BuildArenaVisuals();
        BuildBossBody();
        BuildBossHud();
        LocalizationManager.OnLanguageChanged += RefreshLocalizedTexts;
    }

    void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= RefreshLocalizedTexts;
        ClearPlayerStunImmediate();
        if (Instance == this) Instance = null;
        if (arenaRoot != null) Destroy(arenaRoot);
        if (bossHudCanvas != null) Destroy(bossHudCanvas.gameObject);
    }

    private static void EnsureSpritesLoaded()
    {
        if (sharedUnlitMat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (sh != null) sharedUnlitMat = new Material(sh);
        }
        if (softCircleSprite == null) softCircleSprite = ProceduralSpriteUtility.GetSoftCircleSprite();
        if (pixelSquareSprite == null)
        {
            Texture2D t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            t.filterMode = FilterMode.Point;
            Color32[] px = new Color32[16];
            for (int i = 0; i < 16; i++) px[i] = Color.white;
            t.SetPixels32(px);
            t.Apply(false, false);
            pixelSquareSprite = Sprite.Create(t, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
        }

        if (idleFrames == null)   idleFrames   = SliceStrip("Enemies/Survival/GolemBoss/Golem_1_idle", 90);
        if (walkFrames == null)   walkFrames   = SliceStrip("Enemies/Survival/GolemBoss/Golem_1_walk", 90);
        if (attackFrames == null) attackFrames = SliceStrip("Enemies/Survival/GolemBoss/Golem_1_attack", 90);
        if (hurtFrames == null)   hurtFrames   = SliceStrip("Enemies/Survival/GolemBoss/Golem_1_hurt", 90);
        if (dieFrames == null)    dieFrames    = SliceStrip("Enemies/Survival/GolemBoss/Golem_1_die", 90);

        // Nạp bộ VFX pixel-art thật (1-row strips đã phẳng hóa chính xác từng frame)
        if (vfxShardFlight == null)    vfxShardFlight    = SliceVfxStrip("Survival/VFX/vfx_ice_shard_flight", 68, 26f, new Vector2(0.55f, 0.5f));
        if (vfxShardImpact == null)    vfxShardImpact    = SliceVfxStrip("Survival/VFX/vfx_ice_shard_impact", 70, 26f, new Vector2(0.5f, 0.5f));
        if (vfxGroundSlam == null)     vfxGroundSlam     = SliceVfxStrip("Survival/VFX/vfx_ground_slam", 128, 22f, new Vector2(0.5f, 0.35f));
        if (vfxFrostNova == null)      vfxFrostNova      = SliceVfxStrip("Survival/VFX/vfx_frost_nova", 120, 14f, new Vector2(0.5f, 0.5f));
        if (vfxAoeWarnCyan == null)    vfxAoeWarnCyan    = SliceVfxStrip("Survival/VFX/vfx_aoe_warn_cyan", 96, 24f, new Vector2(0.5f, 0.5f));
        if (vfxIceSpike == null)       vfxIceSpike       = SliceVfxStrip("Survival/VFX/vfx_ice_spike", 96, 22f, new Vector2(0.5f, 0.12f));
        if (vfxWaterGeyser == null)    vfxWaterGeyser    = SliceVfxStrip("Survival/VFX/vfx_water_geyser", 48, 22f, new Vector2(0.5f, 0.10f));
        if (vfxIceWall == null)        vfxIceWall        = SliceVfxStrip("Survival/VFX/vfx_ice_wall", 80, 22f, new Vector2(0.5f, 0.12f));
        if (vfxFrostExplosion == null) vfxFrostExplosion = SliceVfxStrip("Survival/VFX/vfx_frost_explosion", 136, 26f, new Vector2(0.5f, 0.45f));
        if (vfxBossRoar == null)       vfxBossRoar       = SliceVfxStrip("Survival/VFX/vfx_boss_roar", 128, 16f, new Vector2(0.5f, 0.5f));
        if (vfxTeleportIn == null)     vfxTeleportIn     = SliceVfxStrip("Survival/VFX/vfx_teleport_in", 40, 20f, new Vector2(0.5f, 0.12f));
        if (vfxStunStars == null)      vfxStunStars      = SliceVfxStrip("Survival/VFX/vfx_stun_stars", 48, 28f, new Vector2(0.5f, 0.5f));
        if (arenaRockWallSprite == null)
        {
            Texture2D wTex = Resources.Load<Texture2D>("Survival/VFX/boss_arena_rock_wall");
            if (wTex != null)
            {
                wTex.filterMode = FilterMode.Point;
                wTex.wrapMode = TextureWrapMode.Clamp;
                arenaRockWallSprite = Sprite.Create(wTex, new Rect(0, 0, wTex.width, wTex.height), new Vector2(0.5f, 0.0f), 18f);
            }
        }
    }

    private static Sprite[] SliceVfxStrip(string resPath, int frameW, float ppu, Vector2 pivot)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return null;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        int count = Mathf.Max(1, tex.width / frameW);
        Sprite[] frames = new Sprite[count];
        for (int i = 0; i < count; i++)
        {
            frames[i] = Sprite.Create(tex, new Rect(i * frameW, 0, frameW, tex.height), pivot, ppu);
        }
        return frames;
    }

    /// <summary>
    /// Hiệu ứng Dịch Chuyển xanh băng thật (dùng chung cho FullscreenMapUI Teleport!).
    /// </summary>
    public static void SpawnTeleportInVfx(Vector3 worldPos)
    {
        EnsureSpritesLoaded();
        if (vfxTeleportIn == null || vfxTeleportIn.Length == 0) return;
        SpawnStandaloneOneShotVfx(vfxTeleportIn, worldPos, 22f, 1.35f, 15600);
    }

    private static void SpawnStandaloneOneShotVfx(Sprite[] frames, Vector3 pos, float fps, float scale, int sortingOrder)
    {
        if (frames == null || frames.Length == 0) return;
        GameObject go = new GameObject("SurvivalPixelVFX");
        go.transform.position = pos;
        go.transform.localScale = Vector3.one * scale;
        var r = go.AddComponent<SpriteRenderer>();
        r.sprite = frames[0];
        if (sharedUnlitMat != null) r.material = sharedUnlitMat;
        r.sortingOrder = sortingOrder;
        var player = go.AddComponent<SurvivalOneShotVfxPlayer>();
        player.Init(frames, fps);
    }

    private static Sprite[] SliceStrip(string resPath, int frameW)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return null;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        int count = Mathf.Max(1, tex.width / frameW);
        Sprite[] frames = new Sprite[count];
        for (int i = 0; i < count; i++)
        {
            frames[i] = Sprite.Create(tex, new Rect(i * frameW, 0, frameW, tex.height), new Vector2(0.5f, 0.05f), 20f);
        }
        return frames;
    }

    private void ClearArenaObstacles()
    {
        // Dọn sạch NGUYÊN CỤM cây (Cay_Goc + Cay liền khối) & đá (Da liền khối) chạm vùng Đấu Trường + tường đá (R + 2.5m)
        // TUYỆT ĐỐI không xóa từng ô rời rạc để không bao giờ cắt cụt nửa tán lá hay nửa tảng đá!
        var allTms = FindObjectsByType<Tilemap>(FindObjectsSortMode.None);
        Tilemap tmCayGoc = null, tmCay = null, tmDa = null;
        for (int i = 0; i < allTms.Length; i++)
        {
            var tm = allTms[i];
            if (tm == null) continue;
            string n = tm.gameObject.name;
            if (n.Equals("Cay_Goc", System.StringComparison.OrdinalIgnoreCase)) tmCayGoc = tm;
            else if (n.Equals("Cay", System.StringComparison.OrdinalIgnoreCase)) tmCay = tm;
            else if (n.Equals("Da", System.StringComparison.OrdinalIgnoreCase)) tmDa = tm;
        }

        float clearR = ARENA_RADIUS + 2.5f;
        int r = Mathf.CeilToInt(clearR);
        float rSq = clearR * clearR;
        int cx = Mathf.RoundToInt(ARENA_CENTER.x);
        int cy = Mathf.RoundToInt(ARENA_CENTER.y);

        // 1. Xóa NGUYÊN CÂY (BFS gộp cả Cay_Goc + Cay để không bao giờ cắt ngang ngọn cây!)
        if (tmCayGoc != null || tmCay != null)
        {
            var visitedTree = new HashSet<Vector3Int>();
            var gocToClear = new List<Vector3Int>();
            var cayToClear = new List<Vector3Int>();
            var q = new Queue<Vector3Int>();

            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy > rSq) continue;
                    var seed = new Vector3Int(cx + dx, cy + dy, 0);
                    if (visitedTree.Contains(seed)) continue;
                    bool hasGoc = tmCayGoc != null && tmCayGoc.HasTile(seed);
                    bool hasCay = tmCay != null && tmCay.HasTile(seed);
                    if (!hasGoc && !hasCay) continue;

                    // Loang BFS 4 hướng gom trọn 100% gốc + tán của cây (hoặc cặp cây dính nhau)
                    visitedTree.Add(seed);
                    q.Enqueue(seed);
                    int safety = 0;
                    while (q.Count > 0 && safety < 256)
                    {
                        safety++;
                        var cur = q.Dequeue();
                        if (tmCayGoc != null && tmCayGoc.HasTile(cur)) gocToClear.Add(cur);
                        if (tmCay != null && tmCay.HasTile(cur)) cayToClear.Add(cur);

                        for (int d = 0; d < 4; d++)
                        {
                            Vector3Int nb = d == 0 ? new Vector3Int(cur.x + 1, cur.y, 0) :
                                            d == 1 ? new Vector3Int(cur.x - 1, cur.y, 0) :
                                            d == 2 ? new Vector3Int(cur.x, cur.y + 1, 0) :
                                                     new Vector3Int(cur.x, cur.y - 1, 0);
                            if (visitedTree.Contains(nb)) continue;
                            if ((tmCayGoc != null && tmCayGoc.HasTile(nb)) || (tmCay != null && tmCay.HasTile(nb)))
                            {
                                visitedTree.Add(nb);
                                q.Enqueue(nb);
                            }
                        }
                    }
                }
            }

            if (tmCayGoc != null && gocToClear.Count > 0)
                tmCayGoc.SetTiles(gocToClear.ToArray(), new TileBase[gocToClear.Count]);
            if (tmCay != null && cayToClear.Count > 0)
                tmCay.SetTiles(cayToClear.ToArray(), new TileBase[cayToClear.Count]);
        }

        // 2. Xóa NGUYÊN TẢNG ĐÁ (BFS gom trọn cụm Da liền khối)
        if (tmDa != null)
        {
            var visitedRock = new HashSet<Vector3Int>();
            var daToClear = new List<Vector3Int>();
            var q = new Queue<Vector3Int>();

            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy > rSq) continue;
                    var seed = new Vector3Int(cx + dx, cy + dy, 0);
                    if (visitedRock.Contains(seed) || !tmDa.HasTile(seed)) continue;

                    visitedRock.Add(seed);
                    q.Enqueue(seed);
                    int safety = 0;
                    while (q.Count > 0 && safety < 64)
                    {
                        safety++;
                        var cur = q.Dequeue();
                        daToClear.Add(cur);
                        for (int d = 0; d < 4; d++)
                        {
                            Vector3Int nb = d == 0 ? new Vector3Int(cur.x + 1, cur.y, 0) :
                                            d == 1 ? new Vector3Int(cur.x - 1, cur.y, 0) :
                                            d == 2 ? new Vector3Int(cur.x, cur.y + 1, 0) :
                                                     new Vector3Int(cur.x, cur.y - 1, 0);
                            if (!visitedRock.Contains(nb) && tmDa.HasTile(nb))
                            {
                                visitedRock.Add(nb);
                                q.Enqueue(nb);
                            }
                        }
                    }
                }
            }

            if (daToClear.Count > 0)
                tmDa.SetTiles(daToClear.ToArray(), new TileBase[daToClear.Count]);
        }
    }

    private void BuildArenaVisuals()
    {
        arenaRoot = new GameObject("AzureSentinel_BossArena");
        arenaRoot.transform.position = new Vector3(ARENA_CENTER.x, ARENA_CENTER.y, 0f);

        // Tường đá phong ấn Đấu Trường (tự dựng lên khi vào đánh Boss -> hạ xuống khi hạ gục Boss hoặc Player chết!)
        BuildArenaBarrierWall();
    }

    private void BuildArenaBarrierWall()
    {
        arenaBarrierRoot = new GameObject("BossArena_RockWallBarrier");
        arenaBarrierRoot.transform.SetParent(arenaRoot.transform, false);
        arenaBarrierRoot.transform.localPosition = Vector3.zero;

        // 1. EdgeCollider2D khép kín 36 cạnh bao quanh Đấu Trường (chặn cứng Player & Boss không vượt rào!)
        const int colSegs = 36;
        float rx = ARENA_RADIUS - 0.35f;
        float ry = (ARENA_RADIUS - 0.35f) * 0.85f;
        Vector2[] pts = new Vector2[colSegs + 1];
        for (int i = 0; i <= colSegs; i++)
        {
            float ang = i * Mathf.PI * 2f / colSegs;
            pts[i] = new Vector2(Mathf.Cos(ang) * rx, Mathf.Sin(ang) * ry);
        }
        arenaBarrierCollider = arenaBarrierRoot.AddComponent<EdgeCollider2D>();
        arenaBarrierCollider.points = pts;
        arenaBarrierCollider.edgeRadius = 0.32f;

        // 2. 30 khối tường đá nguyên khối (RockCliff 48x64, PPU=18 -> 2.67m x 3.56m) xếp khít quanh chu vi
        //    Gắn BoxCollider2D phủ TOÀN BỘ thân khối đá để Player TUYỆT ĐỐI không thể bước/leo lên đá!
        const int pillarCount = 30;
        barrierWallRenderers.Clear();
        barrierPillarTfs.Clear();
        barrierPillarBasePos.Clear();
        barrierPillarColliders.Clear();

        for (int i = 0; i < pillarCount; i++)
        {
            float ang = i * Mathf.PI * 2f / pillarCount;
            Vector3 localPos = new Vector3(Mathf.Cos(ang) * (rx + 0.15f), Mathf.Sin(ang) * (ry + 0.15f) - 0.35f, 0f);

            GameObject wObj = new GameObject("RockWallPillar_" + i);
            wObj.transform.SetParent(arenaBarrierRoot.transform, false);
            wObj.transform.localPosition = localPos;
            wObj.transform.localScale = new Vector3(1.05f, 0.01f, 1f);

            var wSr = wObj.AddComponent<SpriteRenderer>();
            wSr.sprite = arenaRockWallSprite != null ? arenaRockWallSprite : pixelSquareSprite;
            if (sharedUnlitMat != null) wSr.material = sharedUnlitMat;
            wSr.color = Color.white;
            // Sắp xếp chiều sâu 2.5D chuẩn AutoDepthSort theo đúng chân khối đá!
            wSr.sortingOrder = AutoDepthSort.GetSortingOrderForY(ARENA_CENTER.y + localPos.y);

            // BoxCollider2D phủ kín toàn bộ asset đá 48x64 (pivot đáy giữa 0.5, 0 -> localY từ 0..3.56m, localX -1.33..+1.33m)
            var pCol = wObj.AddComponent<BoxCollider2D>();
            pCol.offset = new Vector2(0f, 1.76f);
            pCol.size = new Vector2(2.60f, 3.50f);
            pCol.enabled = false;

            barrierWallRenderers.Add(wSr);
            barrierPillarTfs.Add(wObj.transform);
            barrierPillarBasePos.Add(localPos);
            barrierPillarColliders.Add(pCol);
        }

        arenaBarrierRoot.SetActive(false);
    }

    private void SetArenaBarrierActive(bool active)
    {
        if (arenaBarrierRoot == null) return;
        if (barrierAnimRoutine != null) { StopCoroutine(barrierAnimRoutine); barrierAnimRoutine = null; }

        if (active)
        {
            arenaBarrierRoot.SetActive(true);
            if (arenaBarrierCollider != null) arenaBarrierCollider.enabled = true;
            for (int i = 0; i < barrierPillarColliders.Count; i++)
                if (barrierPillarColliders[i] != null) barrierPillarColliders[i].enabled = true;
            if (SoundManager.Instance != null) SoundManager.Instance.PlayBossWarning();
            barrierAnimRoutine = StartCoroutine(AnimateStoneWallBarrierRoutine(true));
        }
        else if (arenaBarrierRoot.activeSelf)
        {
            if (arenaBarrierCollider != null) arenaBarrierCollider.enabled = false;
            for (int i = 0; i < barrierPillarColliders.Count; i++)
                if (barrierPillarColliders[i] != null) barrierPillarColliders[i].enabled = false;
            barrierAnimRoutine = StartCoroutine(AnimateStoneWallBarrierRoutine(false));
        }
    }

    /// <summary>
    /// Hiệu ứng dựng tường đá trồi từ dưới đất lên từng đợt theo vòng tròn (và sụp lún xuống đất khi hạ Boss!).
    /// </summary>
    private IEnumerator AnimateStoneWallBarrierRoutine(bool rise)
    {
        int n = barrierPillarTfs.Count;
        if (n == 0) yield break;

        if (rise)
        {
            // Đặt tất cả về sát mặt đất trước khi trồi lên
            for (int i = 0; i < n; i++)
            {
                if (barrierPillarTfs[i] != null)
                {
                    barrierPillarTfs[i].localScale = new Vector3(1.05f, 0.01f, 1f);
                    barrierPillarTfs[i].localPosition = barrierPillarBasePos[i];
                }
            }

            // Trồi lên theo 2 làn sóng đối xứng quanh chu vi đấu trường (mất ~0.55s tổng cộng, cực uy lực!)
            const float stagger = 0.016f;
            const float pillarRiseDur = 0.24f;
            float totalTime = n * stagger + pillarRiseDur;
            bool[] chipsSpawned = new bool[n];
            float elapsed = 0f;

            while (elapsed < totalTime)
            {
                elapsed += Time.deltaTime;
                for (int i = 0; i < n; i++)
                {
                    if (barrierPillarTfs[i] == null) continue;
                    float localT = (elapsed - i * stagger) / pillarRiseDur;
                    if (localT <= 0f) continue;

                    if (!chipsSpawned[i])
                    {
                        chipsSpawned[i] = true;
                        if (i % 3 == 0)
                        {
                            SpawnChips(arenaRoot.transform.position + barrierPillarBasePos[i] + new Vector3(0f, 0.3f, 0f), 4);
                            if (i % 9 == 0 && SoundManager.Instance != null) SoundManager.Instance.PlayBossSlam();
                        }
                    }

                    float u = Mathf.Clamp01(localT);
                    // Ease-out overshoot nhẹ tạo cảm giác khối đá nặng nề trồi sầm lên khỏi mặt đất!
                    float sy = u < 1f ? (1f - Mathf.Pow(1f - u, 3f)) * 1.04f : 1.0f;
                    float shakeX = u < 1f ? Mathf.Sin(u * 38f) * 0.06f * (1f - u) : 0f;
                    barrierPillarTfs[i].localScale = new Vector3(1.05f, Mathf.Max(0.01f, sy), 1f);
                    barrierPillarTfs[i].localPosition = barrierPillarBasePos[i] + new Vector3(shakeX, 0f, 0f);
                }
                yield return null;
            }

            for (int i = 0; i < n; i++)
            {
                if (barrierPillarTfs[i] != null)
                {
                    barrierPillarTfs[i].localScale = new Vector3(1.05f, 1.0f, 1f);
                    barrierPillarTfs[i].localPosition = barrierPillarBasePos[i];
                }
            }
        }
        else
        {
            // Sụp lún xuống mặt đất khi Boss bị hạ gục -> giải phóng Player!
            if (SoundManager.Instance != null) SoundManager.Instance.PlayBossSlam();
            const float sinkDur = 0.42f;
            float elapsed = 0f;
            for (int i = 0; i < n; i += 3)
            {
                SpawnChips(arenaRoot.transform.position + barrierPillarBasePos[i] + new Vector3(0f, 0.4f, 0f), 4);
            }

            while (elapsed < sinkDur)
            {
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / sinkDur);
                float sy = Mathf.Lerp(1.0f, 0.01f, u * u);
                for (int i = 0; i < n; i++)
                {
                    if (barrierPillarTfs[i] == null) continue;
                    float shakeX = Mathf.Sin((elapsed * 45f) + i) * 0.07f * (1f - u);
                    barrierPillarTfs[i].localScale = new Vector3(1.05f, sy, 1f);
                    barrierPillarTfs[i].localPosition = barrierPillarBasePos[i] + new Vector3(shakeX, 0f, 0f);
                }
                yield return null;
            }
            arenaBarrierRoot.SetActive(false);
        }

        barrierAnimRoutine = null;
    }

    private static Sprite CreateArenaRuneSprite(int sz)
    {
        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        float c = (sz - 1) * 0.5f;
        float rOuter = sz * 0.46f;
        float rInner = sz * 0.34f;
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                bool ring = (Mathf.Abs(d - rOuter) <= 1.3f) || (Mathf.Abs(d - rInner) <= 1.0f);
                bool cross = d < rOuter && d > rInner && (Mathf.Abs(x - c) < 1.2f || Mathf.Abs(y - c) < 1.2f);
                if (ring) tex.SetPixel(x, y, new Color(0.65f, 0.92f, 1f, 0.85f));
                else if (cross) tex.SetPixel(x, y, new Color(0.35f, 0.80f, 1f, 0.65f));
                else if (d < rInner) tex.SetPixel(x, y, new Color(0.10f, 0.28f, 0.48f, 0.14f));
                else tex.SetPixel(x, y, Color.clear);
            }
        }
        tex.Apply(false, false);
        return Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), sz);
    }

    private void BuildBossBody()
    {
        // Phóng to Boss 1.45x (tự động phóng to tương xứng cả Sprite lẫn BoxCollider2D theo đúng tỷ lệ thân hình khổng lồ!)
        transform.localScale = new Vector3(1.45f, 1.45f, 1f);

        sr = gameObject.AddComponent<SpriteRenderer>();
        if (idleFrames != null && idleFrames.Length > 0) sr.sprite = idleFrames[0];
        if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
        sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(transform.position.y);

        bodyCol = gameObject.AddComponent<BoxCollider2D>();
        bodyCol.offset = new Vector2(0f, 1.10f);
        bodyCol.size = new Vector2(1.90f, 2.00f);

        bodyRb = gameObject.AddComponent<Rigidbody2D>();
        bodyRb.bodyType = RigidbodyType2D.Kinematic;
        bodyRb.gravityScale = 0f;
        // Khóa hoàn toàn vật lý tuyến tính/xoay để MỌI chiêu hút/hất văng (Ulti, Parry, Crit) KHÔNG BAO GIỜ giật hay văng Boss xuyên tường!
        bodyRb.constraints = RigidbodyConstraints2D.FreezeAll;

        // Hào quang tinh thể xanh quanh chân Boss (sáng rực hơn ở Phase 2!)
        GameObject aObj = new GameObject("BossCrystalAura");
        aObj.transform.SetParent(transform, false);
        aObj.transform.localPosition = new Vector3(0f, 0.85f, 0f);
        aObj.transform.localScale = new Vector3(3.4f, 2.4f, 1f);
        auraSr = aObj.AddComponent<SpriteRenderer>();
        auraSr.sprite = softCircleSprite;
        if (sharedUnlitMat != null) auraSr.material = sharedUnlitMat;
        auraSr.color = new Color(0.18f, 0.62f, 1f, 0.22f);
        auraSr.sortingOrder = sr.sortingOrder - 1;
    }

    // ─── THANH MÁU BOSS SOULSLIKE ───────────────────────────────────────────

    private void BuildBossHud()
    {
        GameObject cObj = new GameObject("SurvivalBossHUD_Canvas");
        bossHudCanvas = cObj.AddComponent<Canvas>();
        bossHudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        bossHudCanvas.sortingOrder = 22;
        var sc = cObj.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920f, 1080f);
        sc.matchWidthOrHeight = 0.5f;

        bossHudBarRoot = new GameObject("BossBarRoot", typeof(RectTransform));
        bossHudBarRoot.transform.SetParent(cObj.transform, false);
        var rRt = bossHudBarRoot.GetComponent<RectTransform>();
        rRt.anchorMin = new Vector2(0.5f, 1f);
        rRt.anchorMax = new Vector2(0.5f, 1f);
        rRt.pivot = new Vector2(0.5f, 1f);
        rRt.anchoredPosition = new Vector2(0f, -138f);
        rRt.sizeDelta = new Vector2(720f, 68f);

        bossNameText = CreateHudText(bossHudBarRoot.transform, "BossName",
            LocalizationManager.T("VỆ THẦN ĐÁ TINH THỂ", "AZURE CRYSTAL SENTINEL"),
            22, new Color(0.75f, 0.92f, 1f), new Vector2(0f, 0f), new Vector2(720f, 28f), TextAlignmentOptions.Center);
        bossNameText.fontStyle = FontStyles.Bold;

        bossPhaseTagText = CreateHudText(bossHudBarRoot.transform, "PhaseTag", "", 13, new Color(0.45f, 0.88f, 1f),
            new Vector2(0f, -24f), new Vector2(720f, 18f), TextAlignmentOptions.Center);
        bossPhaseTagText.fontStyle = FontStyles.Bold;

        // Khung thanh máu tối viền đồng-vàng chuẩn Soulslike
        GameObject barBg = new GameObject("BarBg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        barBg.transform.SetParent(bossHudBarRoot.transform, false);
        var bgRt = barBg.GetComponent<RectTransform>();
        bgRt.anchorMin = new Vector2(0.5f, 0f); bgRt.anchorMax = new Vector2(0.5f, 0f); bgRt.pivot = new Vector2(0.5f, 0f);
        bgRt.anchoredPosition = Vector2.zero; bgRt.sizeDelta = new Vector2(680f, 22f);
        barBg.GetComponent<Image>().color = new Color(0.05f, 0.06f, 0.10f, 0.95f);
        var ol = barBg.AddComponent<Outline>();
        ol.effectColor = new Color(0.52f, 0.42f, 0.24f, 0.95f);
        ol.effectDistance = new Vector2(2f, -2f);

        GameObject fillObj = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        fillObj.transform.SetParent(barBg.transform, false);
        bossHpFillRt = fillObj.GetComponent<RectTransform>();
        bossHpFillRt.anchorMin = Vector2.zero; bossHpFillRt.anchorMax = Vector2.one;
        bossHpFillRt.offsetMin = new Vector2(2f, 2f); bossHpFillRt.offsetMax = new Vector2(-2f, -2f);
        bossHpFillImg = fillObj.GetComponent<Image>();
        bossHpFillImg.color = new Color(0.18f, 0.62f, 0.94f, 1f);

        bossHpValueText = CreateHudText(barBg.transform, "HpVal", $"{CurrentHealth} / {MaxHealth}",
            13, Color.white, Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
        bossHpValueText.rectTransform.anchorMin = Vector2.zero; bossHpValueText.rectTransform.anchorMax = Vector2.one;
        bossHpValueText.rectTransform.offsetMin = Vector2.zero; bossHpValueText.rectTransform.offsetMax = Vector2.zero;
        bossHpValueText.fontStyle = FontStyles.Bold;

        bossHudBarRoot.SetActive(false);
        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(cObj);
    }

    private static TextMeshProUGUI CreateHudText(Transform parent, string name, string txt, float sz, Color col, Vector2 pos, Vector2 size, TextAlignmentOptions align)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 1f); rt.anchorMax = new Vector2(0.5f, 1f); rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = txt; tmp.fontSize = sz; tmp.color = col; tmp.alignment = align;
        tmp.raycastTarget = false;
        return tmp;
    }

    private void RefreshLocalizedTexts()
    {
        if (bossNameText != null)
            bossNameText.text = LocalizationManager.T("VỆ THẦN ĐÁ TINH THỂ", "AZURE CRYSTAL SENTINEL");
        UpdateBossHudBar();
    }

    private void UpdateBossHudBar()
    {
        if (bossHudBarRoot == null) return;
        bool show = isEngaged && !isDead;
        if (bossHudBarRoot.activeSelf != show) bossHudBarRoot.SetActive(show);
        if (!show) return;

        float ratio = Mathf.Clamp01(CurrentHealth / (float)Mathf.Max(1, MaxHealth));
        if (bossHpFillRt != null)
        {
            bossHpFillRt.anchorMax = new Vector2(ratio, 1f);
            bossHpFillRt.offsetMin = new Vector2(2f, 2f);
            bossHpFillRt.offsetMax = new Vector2(-2f, -2f);
        }
        if (bossHpFillImg != null)
            bossHpFillImg.color = isPhase2 ? new Color(0.28f, 0.85f, 1f, 1f) : new Color(0.18f, 0.58f, 0.92f, 1f);
        if (bossHpValueText != null)
            bossHpValueText.text = $"{CurrentHealth:N0} / {MaxHealth:N0}";
        if (bossPhaseTagText != null)
            bossPhaseTagText.text = isPhase2 ? LocalizationManager.T("GIAI ĐOẠN II - NỔI GIẬN", "PHASE II - ENRAGED") : "";
    }

    // ─── NHẬN SÁT THƯƠNG & TỬ TRẬN ──────────────────────────────────────────

    public void TakeDamage(int damage)
    {
        if (isDead || damage <= 0) return;

        CurrentHealth = Mathf.Max(0, CurrentHealth - damage);
        flashTimer = 0.14f;
        if (!isEngaged) WakeUpBoss();

        DamagePopup.CreateText(transform.position + new Vector3(Random.Range(-0.4f, 0.4f), 2.3f, 0f),
            $"-{damage}", new Color(0.75f, 0.92f, 1f));
        SpawnChips(transform.position + new Vector3(0f, 1.2f, 0f), 5);

        // Chuyển Phase 2 Nổi Giận khi < 50% HP!
        if (!isPhase2 && CurrentHealth > 0 && CurrentHealth <= MaxHealth * 0.5f)
        {
            isPhase2 = true;
            DamagePopup.CreateText(transform.position + new Vector3(0f, 2.8f, 0f),
                LocalizationManager.T("VỆ THẦN ĐÁ NỔI GIẬN!", "AZURE SENTINEL ENRAGED!"),
                new Color(0.30f, 0.90f, 1f));
            if (SoundManager.Instance != null) SoundManager.Instance.PlayBossRoar();
            SpawnStandaloneOneShotVfx(vfxBossRoar, transform.position + new Vector3(0f, 1.1f, 0f), 18f, 1.15f, 15400);
            SpawnStandaloneOneShotVfx(vfxFrostNova, transform.position + new Vector3(0f, 0.5f, 0f), 20f, 1.0f, 15200);
        }

        UpdateBossHudBar();

        if (CurrentHealth <= 0)
        {
            StartCoroutine(DeathRoutine());
        }
        // Siêu Giáp (Super Armor / Poise): Vệ Thần Đá nặng nề KHÔNG bị giật lùi hay khựng khi dính đòn đánh thường!
    }

    private void WakeUpBoss()
    {
        isEngaged = true;
        state = BossState.Chasing;
        skillCooldown = 1.2f;

        // Nếu Player đang đứng sát mép tường đá (ví dụ vừa bắn xa đánh Boss), đẩy nhẹ vào sân trong để không bị kẹt trong khối đá đang trồi lên!
        if (playerTf != null)
        {
            Vector2 safeCenter = ARENA_CENTER + new Vector2(0f, 0.8f);
            Vector2 rel = (Vector2)playerTf.position - safeCenter;
            float nx = rel.x / 9.2f;
            float ny = rel.y / 6.8f;
            float ell = Mathf.Sqrt(nx * nx + ny * ny);
            if (ell > 1f && ell < 1.85f)
            {
                Vector2 clamped = safeCenter + new Vector2(rel.x / ell * 0.94f, rel.y / ell * 0.94f);
                playerTf.position = new Vector3(clamped.x, clamped.y, playerTf.position.z);
            }
        }

        SetArenaBarrierActive(true);
        UpdateBossHudBar();
        DamagePopup.CreateText(transform.position + new Vector3(0f, 3.2f, 0f),
            LocalizationManager.T("ĐẤU TRƯỜNG ĐÃ PHONG ẤN!", "ARENA SEALED!"),
            new Color(0.42f, 0.88f, 1f));
        if (SoundManager.Instance != null) SoundManager.Instance.PlayBossRoar();
        SpawnStandaloneOneShotVfx(vfxBossRoar, transform.position + new Vector3(0f, 1.0f, 0f), 18f, 1.05f, 15400);
    }

    private IEnumerator DeathRoutine()
    {
        isDead = true;
        isEngaged = false;
        state = BossState.Dead;
        ClearPlayerStunImmediate();
        SetArenaBarrierActive(false);
        if (bodyCol != null) bodyCol.enabled = false;
        if (auraSr != null) auraSr.enabled = false;
        UpdateBossHudBar();

        // Chạy đủ 13 frame Golem_1_die vỡ vụn đá!
        if (dieFrames != null && dieFrames.Length > 0)
        {
            for (int i = 0; i < dieFrames.Length; i++)
            {
                if (sr != null) sr.sprite = dieFrames[i];
                if (i == 4 || i == 9) SpawnChips(transform.position + new Vector3(0f, 1.0f, 0f), 10);
                yield return new WaitForSeconds(0.085f);
            }
        }

        // Rớt thưởng hậu hĩnh: 16-20 Đá + 3-5 Tinh Thể Sao (StarCrystal) + 120 EXP!
        Vector3 dropCenter = transform.position + new Vector3(0f, 0.6f, 0f);
        SurvivalLootDrop.Spawn(SurvivalItemType.Iron, dropCenter, Random.Range(16, 21), 0.55f);
        SurvivalLootDrop.Spawn(SurvivalItemType.StarCrystal, dropCenter, Random.Range(3, 6), 0.55f);
        PlayerLevelSystem.Instance?.AddExp(120);
        SurvivalQuestEvents.Raise(SurvivalQuestEventType.BossKilled);

        DamagePopup.CreateText(dropCenter + new Vector3(0f, 1.6f, 0f),
            LocalizationManager.T("ĐÃ HẠ VỆ THẦN ĐÁ! +120 EXP", "AZURE SENTINEL DEFEATED! +120 EXP"),
            new Color(0.45f, 1f, 0.72f));
        if (SoundManager.Instance != null) SoundManager.Instance.PlaySurvivalVictoryMusic();

        if (sr != null) sr.enabled = false;
        diedOnDay = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1;
        deadElapsed = 0f;
    }

    // ─── VÒNG LẶP AI & 3 KỸ NĂNG BOSS ───────────────────────────────────────

    void Update()
    {
        bool modalBlocking =
            (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) ||
            (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy) ||
            (MobileControlsLayoutEditor.Instance != null);
        if (bossHudCanvas != null && bossHudCanvas.enabled == modalBlocking)
            bossHudCanvas.enabled = !modalBlocking;

        if (Time.timeScale <= 0.001f) return;

        if (playerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) playerTf = p.transform;
            if (playerTf == null) return;
        }

        float dt = Time.deltaTime;
        float distFromArena = Vector2.Distance(playerTf.position, ARENA_CENTER);

        // Xử lý hồi sinh Boss sau 2 ngày Sinh Tồn (hoặc 600s) khi Player đang ở xa > 35m!
        if (isDead)
        {
            deadElapsed += dt;
            int curDay = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1;
            if ((curDay >= diedOnDay + 2 || deadElapsed >= 600f) && distFromArena > 35f)
            {
                RespawnBoss();
            }
            return;
        }

        // Ngủ đông 0% CPU khi Player cách Đấu Trường > 32m
        if (!isEngaged && distFromArena > 32f) return;

        // Hiệu ứng chớp trắng khi dính đòn + hào quang Phase 2
        if (flashTimer > 0f)
        {
            flashTimer -= dt;
            if (sr != null) sr.color = flashTimer > 0f ? new Color(1f, 0.78f, 0.72f, 1f) : (isPhase2 ? new Color(0.84f, 0.96f, 1f, 1f) : Color.white);
        }
        if (auraSr != null)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * (isPhase2 ? 7f : 3f));
            auraSr.color = isPhase2
                ? new Color(0.24f, 0.82f, 1f, Mathf.Lerp(0.28f, 0.52f, pulse))
                : new Color(0.18f, 0.60f, 1f, Mathf.Lerp(0.14f, 0.26f, pulse));
            auraSr.sortingOrder = sr != null ? sr.sortingOrder - 1 : 4999;
        }
        if (sr != null) sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(transform.position.y);

        // Nếu Player chết hoặc dịch chuyển ra khỏi đấu trường (> 22m) -> hạ tường đá & reset Boss về tâm
        if (isEngaged && (PlayerHealth.IsPlayerDead || distFromArena > LEASH_RADIUS))
        {
            ResetBossToDormant();
            return;
        }

        if (state == BossState.Dormant)
        {
            PlayLoopAnim(idleFrames, 6.5f, dt);
            // Đợi Player bước vào sâu bên trong lòng đấu trường (tránh hoàn toàn vòng tường đá 3.56m) mới dựng tường phong ấn!
            if (!PlayerHealth.IsPlayerDead)
            {
                Vector2 rel = (Vector2)playerTf.position - (ARENA_CENTER + new Vector2(0f, 0.8f));
                float ell = (rel.x * rel.x) / (9.0f * 9.0f) + (rel.y * rel.y) / (6.6f * 6.6f);
                if (ell <= 1.0f) WakeUpBoss();
            }
            return;
        }

        if (state == BossState.Hurt)
        {
            PlayLoopAnim(hurtFrames, 11f, dt);
            hurtRecoverTimer -= dt;
            if (hurtRecoverTimer <= 0f) state = BossState.Chasing;
            return;
        }

        if (state != BossState.Chasing)
        {
            // Khóa cứng vị trí Boss khi đang gồng/ra chiêu để không bị bất kỳ hiệu ứng kéo/đẩy nào làm giật lùi!
            transform.position = lockedCastPos;
            return;
        }

        // Di chuyển chậm rãi, nặng nề đúng chất Golem đá khổng lồ (có hysteresis 2.2..2.9m để không bao giờ giật tới lui!)
        Vector2 toPlayer = (Vector2)playerTf.position - (Vector2)transform.position;
        float dist = toPlayer.magnitude;
        if (sr != null && Mathf.Abs(toPlayer.x) > 0.65f) sr.flipX = toPlayer.x < 0f;

        if (!isChasingMove && dist > 2.95f) isChasingMove = true;
        else if (isChasingMove && dist < 2.25f) isChasingMove = false;

        float speed = isPhase2 ? 2.00f : 1.45f;
        if (isChasingMove)
        {
            Vector3 next = transform.position + (Vector3)(toPlayer.normalized * (speed * dt));
            transform.position = ClampBossInsideArena(next);
            PlayLoopAnim(walkFrames, isPhase2 ? 7.0f : 5.2f, dt);
        }
        else
        {
            PlayLoopAnim(idleFrames, 6.0f, dt);
        }

        skillCooldown -= dt * (isPhase2 ? 1.25f : 1.0f);
        if (skillCooldown <= 0f)
        {
            // Chọn chiêu luân phiên thông minh theo cự ly
            if (dist <= 3.6f && nextSkillCycle % 3 == 0)
                StartCoroutine(SkillHeavySlamRoutine());
            else if (nextSkillCycle % 3 == 1)
                StartCoroutine(SkillCrystalWaveRoutine());
            else if (nextSkillCycle % 3 == 2)
                StartCoroutine(SkillFallingCrystalsRoutine());
            else
                StartCoroutine(SkillHeavySlamRoutine());

            nextSkillCycle++;
        }
    }

    void FixedUpdate()
    {
        // Triệt tiêu 100% mọi lực đẩy/vận tốc vật lý từ bất kỳ kỹ năng nào (Ulti, Parry, Knockback)
        if (bodyRb != null)
        {
            if (bodyRb.linearVelocity.sqrMagnitude > 0.0001f) bodyRb.linearVelocity = Vector2.zero;
            if (Mathf.Abs(bodyRb.angularVelocity) > 0.0001f) bodyRb.angularVelocity = 0f;
        }
    }

    void LateUpdate()
    {
        if (isDead) return;
        if (bodyRb != null)
        {
            bodyRb.linearVelocity = Vector2.zero;
            bodyRb.angularVelocity = 0f;
        }
        if (isEngaged)
        {
            if (state != BossState.Chasing && state != BossState.Dormant)
                transform.position = ClampBossInsideArena(lockedCastPos);
            else
                transform.position = ClampBossInsideArena(transform.position);
        }
    }

    private static Vector3 ClampBossInsideArena(Vector3 pos)
    {
        // Giữ Boss luôn nằm gọn bên trong lòng tường đá (tránh tuyệt đối đâm xuyên hay văng khỏi tường!)
        Vector2 safeCenter = ARENA_CENTER + new Vector2(0f, 0.7f);
        const float maxRx = 9.0f;
        const float maxRy = 6.6f;
        Vector2 rel = (Vector2)pos - safeCenter;
        float nx = rel.x / maxRx;
        float ny = rel.y / maxRy;
        float ell = Mathf.Sqrt(nx * nx + ny * ny);
        if (ell > 1f)
        {
            Vector2 c = safeCenter + new Vector2(rel.x / ell, rel.y / ell);
            return new Vector3(c.x, c.y, pos.z);
        }
        return pos;
    }

    private void PlayLoopAnim(Sprite[] frames, float fps, float dt)
    {
        if (sr == null || frames == null || frames.Length == 0) return;
        animTimer += dt * fps;
        if (animTimer >= 1f)
        {
            animTimer -= 1f;
            animFrame = (animFrame + 1) % frames.Length;
        }
        sr.sprite = frames[animFrame % frames.Length];
    }

    private void ResetBossToDormant()
    {
        StopAllCoroutines();
        ClearPlayerStunImmediate();
        SetArenaBarrierActive(false);
        isEngaged = false;
        isPhase2 = false;
        isChasingMove = false;
        state = BossState.Dormant;
        CurrentHealth = MaxHealth;
        transform.position = new Vector3(ARENA_CENTER.x, ARENA_CENTER.y, 0f);
        if (sr != null) sr.color = Color.white;
        UpdateBossHudBar();
    }

    private void RespawnBoss()
    {
        isDead = false;
        isEngaged = false;
        isPhase2 = false;
        state = BossState.Dormant;
        CurrentHealth = MaxHealth;
        transform.position = new Vector3(ARENA_CENTER.x, ARENA_CENTER.y, 0f);
        if (sr != null) { sr.enabled = true; sr.color = Color.white; }
        if (bodyCol != null) bodyCol.enabled = true;
        if (auraSr != null) auraSr.enabled = true;
        UpdateBossHudBar();
    }

    // ─── CHIÊU 1: TRỌNG QUYỀN NGHIỀN ĐÁ (HEAVY SLAM) ────────────────────────

    private IEnumerator SkillHeavySlamRoutine()
    {
        state = BossState.SkillSlam;
        lockedCastPos = transform.position;
        Vector2 dir = playerTf != null ? ((Vector2)playerTf.position - (Vector2)transform.position).normalized : Vector2.down;
        if (sr != null && Mathf.Abs(dir.x) > 0.15f) sr.flipX = dir.x < 0f;

        Vector3 slamPos = transform.position + (Vector3)(dir * 2.1f) + new Vector3(0f, 0.35f, 0f);
        // Hitbox khớp 100% đúng kích thước cột phun hiển thị (né ra ngoài cột là KHÔNG dính sát thương hay choáng!)
        float slamRadius = isPhase2 ? 1.80f : 1.60f;

        // Vùng cảnh báo đỏ trước 0.54s
        GameObject warn = SpawnCircleTelegraph(slamPos, slamRadius, new Color(1f, 0.25f, 0.20f, 0.42f));
        float frameDur = isPhase2 ? 0.072f : 0.090f;

        int total = attackFrames != null ? attackFrames.Length : 11;
        for (int i = 0; i < total; i++)
        {
            if (isDead) { if (warn != null) Destroy(warn); yield break; }
            if (sr != null && attackFrames != null) sr.sprite = attackFrames[i];

            if (i == 6) // Khung đập sầm xuống đất!
            {
                if (warn != null) Destroy(warn);
                SpawnChips(slamPos, 8);
                SpawnStandaloneOneShotVfx(vfxWaterGeyser, slamPos, 22f, isPhase2 ? 1.35f : 1.15f, 15260);
                if (SoundManager.Instance != null) SoundManager.Instance.PlayBossSlam();
                if (DealAreaDamageToPlayer(slamPos, slamRadius, isPhase2 ? 115 : 85))
                {
                    ApplyStunToPlayer(1.15f);
                }

                // Phase 2: Tỏa thêm vòng sóng xung kích tinh thể 360° (Frost Nova thật, khớp đúng bán kính hình ảnh!)
                if (isPhase2)
                {
                    SpawnStandaloneOneShotVfx(vfxFrostNova, transform.position + new Vector3(0f, 0.55f, 0f), 20f, 1.35f, 15200);
                    SpawnExpandingShockwave(transform.position + new Vector3(0f, 0.5f, 0f), 4.6f, 0.45f, 70);
                }
            }
            yield return new WaitForSeconds(frameDur);
        }

        if (warn != null) Destroy(warn);
        skillCooldown = isPhase2 ? 2.15f : 2.85f;
        state = BossState.Chasing;
    }

    // ─── CHIÊU 2: ĐỊA CHẤN TINH THỂ (CRYSTAL WAVE) ──────────────────────────

    private IEnumerator SkillCrystalWaveRoutine()
    {
        state = BossState.SkillWave;
        lockedCastPos = transform.position;
        Vector2 baseDir = playerTf != null ? ((Vector2)playerTf.position - (Vector2)transform.position).normalized : Vector2.down;
        if (sr != null && Mathf.Abs(baseDir.x) > 0.05f) sr.flipX = baseDir.x < 0f;

        int waveCount = isPhase2 ? 5 : 3;
        float spreadDeg = isPhase2 ? 20f : 24f;
        float baseAngle = Mathf.Atan2(baseDir.y, baseDir.x) * Mathf.Rad2Deg;

        // Vẽ tia cảnh báo trước 0.50s
        var warns = new List<GameObject>();
        var dirs = new List<Vector2>();
        for (int i = 0; i < waveCount; i++)
        {
            float off = (i - (waveCount - 1) * 0.5f) * spreadDeg;
            float rad = (baseAngle + off) * Mathf.Deg2Rad;
            Vector2 d = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            dirs.Add(d);
            warns.Add(SpawnLineTelegraph(transform.position + new Vector3(0f, 0.5f, 0f), d, 11.5f));
        }

        int total = attackFrames != null ? attackFrames.Length : 11;
        for (int i = 0; i < total; i++)
        {
            if (isDead) { foreach (var w in warns) if (w != null) Destroy(w); yield break; }
            if (sr != null && attackFrames != null) sr.sprite = attackFrames[i];

            if (i == 6)
            {
                foreach (var w in warns) if (w != null) Destroy(w);
                warns.Clear();
                if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();
                for (int k = 0; k < dirs.Count; k++)
                {
                    StartCoroutine(CrystalBoltRoutine(transform.position + new Vector3(0f, 0.75f, 0f), dirs[k], isPhase2 ? 12.5f : 10.2f, isPhase2 ? 88 : 68));
                }
            }
            yield return new WaitForSeconds(0.068f);
        }

        foreach (var w in warns) if (w != null) Destroy(w);
        skillCooldown = isPhase2 ? 1.8f : 2.5f;
        state = BossState.Chasing;
    }

    private IEnumerator CrystalBoltRoutine(Vector3 origin, Vector2 dir, float speed, int dmg)
    {
        GameObject bolt = new GameObject("GolemCrystalBolt");
        bolt.transform.position = origin;
        bolt.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
        bolt.transform.localScale = Vector3.one * (vfxShardFlight != null ? 1.05f : 0.85f);
        var bSr = bolt.AddComponent<SpriteRenderer>();
        bSr.sprite = (vfxShardFlight != null && vfxShardFlight.Length > 0) ? vfxShardFlight[0] : pixelSquareSprite;
        if (sharedUnlitMat != null) bSr.material = sharedUnlitMat;
        bSr.color = vfxShardFlight != null ? Color.white : new Color(0.28f, 0.85f, 1f, 0.96f);
        bSr.sortingOrder = 15200;

        float traveled = 0f;
        float animT = 0f;
        int fIdx = 0;
        bool hitPlayer = false;
        while (traveled < 12.5f && bolt != null)
        {
            float dt = Time.deltaTime;
            float step = speed * dt;
            bolt.transform.position += (Vector3)(dir * step);
            traveled += step;

            if (vfxShardFlight != null && vfxShardFlight.Length > 1)
            {
                animT += dt * 16f;
                if (animT >= 1f)
                {
                    animT -= 1f;
                    fIdx = (fIdx + 1) % vfxShardFlight.Length;
                    bSr.sprite = vfxShardFlight[fIdx];
                }
            }

            if (!hitPlayer && playerTf != null && !PlayerHealth.IsPlayerDead)
            {
                Vector2 pCenter = (Vector2)playerTf.position + new Vector2(0f, 0.85f);
                if (Vector2.Distance(bolt.transform.position, pCenter) <= 0.62f)
                {
                    hitPlayer = true;
                    DealDirectDamageToPlayer(dmg);
                    break;
                }
            }
            yield return null;
        }
        if (bolt != null)
        {
            // Nổ vỡ tinh thể thật khi trúng Player hoặc hết tầm bay!
            SpawnStandaloneOneShotVfx(vfxShardImpact, bolt.transform.position, 22f, 1.05f, 15260);
            Destroy(bolt);
        }
    }

    // ─── CHIÊU 3: MƯA ĐÁ CỔ NGỮ (FALLING CRYSTALS) ──────────────────────────

    private IEnumerator SkillFallingCrystalsRoutine()
    {
        state = BossState.SkillRain;
        lockedCastPos = transform.position;
        int drops = isPhase2 ? 6 : 4;
        if (SoundManager.Instance != null) SoundManager.Instance.PlayBossRoar();

        for (int k = 0; k < drops; k++)
        {
            if (isDead) yield break;
            if (sr != null && idleFrames != null && idleFrames.Length > 0)
                sr.sprite = idleFrames[k % idleFrames.Length];

            Vector2 center = playerTf != null ? (Vector2)playerTf.position : ARENA_CENTER;
            Vector2 target = center + Random.insideUnitCircle * (k == 0 ? 0.6f : 3.8f);
            StartCoroutine(SingleFallingCrystalRoutine(target, isPhase2 ? 98 : 78));
            yield return new WaitForSeconds(isPhase2 ? 0.24f : 0.32f);
        }

        yield return new WaitForSeconds(0.45f);
        skillCooldown = isPhase2 ? 2.0f : 2.8f;
        state = BossState.Chasing;
    }

    private IEnumerator SingleFallingCrystalRoutine(Vector2 targetPos, int dmg)
    {
        // Bán kính sát thương khớp chuẩn 1:1 với cột nước phun vfx_water_geyser (né ra khỏi cột là KHÔNG trúng!)
        float radius = 1.12f;
        float telegraphTime = 0.82f;
        GameObject warn = null;
        if (vfxAoeWarnCyan != null && vfxAoeWarnCyan.Length > 0)
        {
            // Vòng cảnh báo xanh lam có animation thật từ pvfx-foundry!
            SpawnStandaloneOneShotVfx(vfxAoeWarnCyan, targetPos, vfxAoeWarnCyan.Length / telegraphTime, 1.05f, -395);
        }
        else
        {
            warn = SpawnCircleTelegraph(targetPos, radius, new Color(0.25f, 0.78f, 1f, 0.36f));
        }

        float t = 0f;
        while (t < telegraphTime)
        {
            t += Time.deltaTime;
            if (warn != null)
            {
                float s = Mathf.Lerp(0.4f, radius * 2f, t / telegraphTime);
                warn.transform.localScale = new Vector3(s, s * 0.82f, 1f);
            }
            yield return null;
        }

        if (warn != null) Destroy(warn);
        // Thuần 1 cột phun xanh trồi thẳng đứng từ tâm vòng tròn lên + gây CHOÁNG (Stun 1.15s) nếu trúng!
        SpawnStandaloneOneShotVfx(vfxWaterGeyser, targetPos, 24f, 1.20f, 15260);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();
        if (DealAreaDamageToPlayer(targetPos, radius, dmg))
        {
            ApplyStunToPlayer(1.15f);
        }
    }

    // ─── HELPERS VFX, DAMAGE & STUN ─────────────────────────────────────────

    private bool DealAreaDamageToPlayer(Vector2 center, float radius, int dmg)
    {
        if (playerTf == null || PlayerHealth.IsPlayerDead || dmg <= 0) return false;
        // Tôn trọng i-frame khi Player đang lướt Dash né đòn!
        var pc = playerTf.GetComponent<PlayerController>();
        if (pc != null && pc.IsDashing()) return false;

        // Đo từ đúng tâm đế giày thực tế của Player theo hình elip mặt đất (khớp 100% góc nhìn top-down!)
        Vector2 pFoot = (Vector2)playerTf.position + new Vector2(0f, 0.68f);
        float dx = (pFoot.x - center.x) / Mathf.Max(0.1f, radius);
        float dy = (pFoot.y - center.y) / Mathf.Max(0.1f, radius * 0.78f);
        if (dx * dx + dy * dy <= 1.0f)
        {
            return DealDirectDamageToPlayer(dmg);
        }
        return false;
    }

    private void ApplyStunToPlayer(float duration)
    {
        if (playerTf == null || PlayerHealth.IsPlayerDead) return;
        if (playerStunRoutine != null) StopCoroutine(playerStunRoutine);
        playerStunRoutine = StartCoroutine(PlayerStunRoutine(duration));
    }

    private IEnumerator PlayerStunRoutine(float duration)
    {
        IsPlayerStunned = true;
        var pc = playerTf != null ? playerTf.GetComponent<PlayerController>() : null;
        var rb = playerTf != null ? playerTf.GetComponent<Rigidbody2D>() : null;
        if (pc != null) pc.SetCanMove(false);
        if (rb != null) rb.linearVelocity = Vector2.zero;

        if (playerTf != null)
        {
            DamagePopup.CreateText(playerTf.position + new Vector3(0f, 2.05f, 0f),
                LocalizationManager.T("CHOÁNG!", "STUNNED!"),
                new Color(1f, 0.86f, 0.22f));
        }

        // Hiện vòng sao choáng (vfx_stun_stars 16f) xoay trên đầu Player!
        if (activeStunVfxObj != null) Destroy(activeStunVfxObj);
        SpriteRenderer stunSr = null;
        if (vfxStunStars != null && vfxStunStars.Length > 0 && playerTf != null)
        {
            activeStunVfxObj = new GameObject("PlayerStunStars_VFX");
            activeStunVfxObj.transform.localScale = Vector3.one * 0.95f;
            stunSr = activeStunVfxObj.AddComponent<SpriteRenderer>();
            stunSr.sprite = vfxStunStars[0];
            if (sharedUnlitMat != null) stunSr.material = sharedUnlitMat;
            stunSr.sortingOrder = 16300;
        }

        float elapsed = 0f;
        float animT = 0f;
        int fIdx = 0;
        while (elapsed < duration && !PlayerHealth.IsPlayerDead && playerTf != null)
        {
            float dt = Time.deltaTime;
            elapsed += dt;
            if (rb != null) rb.linearVelocity = Vector2.zero;
            if (activeStunVfxObj != null)
            {
                activeStunVfxObj.transform.position = playerTf.position + new Vector3(0f, 1.88f, 0f);
                if (stunSr != null && vfxStunStars != null && vfxStunStars.Length > 1)
                {
                    animT += dt * 16f;
                    if (animT >= 1f)
                    {
                        animT -= 1f;
                        fIdx = (fIdx + 1) % vfxStunStars.Length;
                        stunSr.sprite = vfxStunStars[fIdx];
                    }
                }
            }
            yield return null;
        }

        ClearPlayerStunImmediate();
    }

    private void ClearPlayerStunImmediate()
    {
        IsPlayerStunned = false;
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
        playerStunRoutine = null;
    }

    private bool DealDirectDamageToPlayer(int dmg)
    {
        var pc = playerTf != null ? playerTf.GetComponent<PlayerController>() : null;
        if (pc != null && pc.IsDashing()) return false;

        var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
        if (ph != null && !ph.IsDead && !ph.isInvulnerable)
        {
            ph.TakeDamage(dmg);
            if (SoundManager.Instance != null) SoundManager.Instance.PlayPlayerHurt();
            return true;
        }
        return false;
    }

    private GameObject SpawnCircleTelegraph(Vector3 pos, float radius, Color col)
    {
        GameObject g = new GameObject("BossTelegraphCircle");
        g.transform.position = pos;
        g.transform.localScale = new Vector3(radius * 2f, radius * 1.65f, 1f);
        var r = g.AddComponent<SpriteRenderer>();
        r.sprite = softCircleSprite;
        if (sharedUnlitMat != null) r.material = sharedUnlitMat;
        r.color = col;
        r.sortingOrder = -400;
        return g;
    }

    private GameObject SpawnLineTelegraph(Vector3 origin, Vector2 dir, float length)
    {
        GameObject g = new GameObject("BossTelegraphLine");
        g.transform.position = origin + (Vector3)(dir * (length * 0.5f));
        g.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
        g.transform.localScale = new Vector3(length, 0.45f, 1f);
        var r = g.AddComponent<SpriteRenderer>();
        r.sprite = pixelSquareSprite;
        if (sharedUnlitMat != null) r.material = sharedUnlitMat;
        r.color = new Color(0.28f, 0.82f, 1f, 0.34f);
        r.sortingOrder = -400;
        return g;
    }

    private void SpawnExpandingShockwave(Vector3 origin, float maxRadius, float duration, int ringDamage)
    {
        StartCoroutine(ShockwaveRoutine(origin, maxRadius, duration, ringDamage));
    }

    private IEnumerator ShockwaveRoutine(Vector3 origin, float maxRadius, float duration, int ringDamage)
    {
        GameObject g = new GameObject("BossShockwave");
        g.transform.position = origin;
        var r = g.AddComponent<SpriteRenderer>();
        r.sprite = softCircleSprite;
        if (sharedUnlitMat != null) r.material = sharedUnlitMat;
        r.color = new Color(0.32f, 0.86f, 1f, 0.55f);
        r.sortingOrder = 15100;

        bool hit = false;
        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            float u = Mathf.Clamp01(t / duration);
            float curR = Mathf.Lerp(0.8f, maxRadius, u);
            g.transform.localScale = new Vector3(curR * 2f, curR * 1.65f, 1f);
            r.color = new Color(0.32f, 0.86f, 1f, (1f - u) * 0.55f);

            if (!hit && ringDamage > 0 && playerTf != null && !PlayerHealth.IsPlayerDead)
            {
                Vector2 pCenter = (Vector2)playerTf.position + new Vector2(0f, 0.85f);
                float d = Vector2.Distance(origin, pCenter);
                if (Mathf.Abs(d - curR) <= 0.75f)
                {
                    hit = true;
                    DealDirectDamageToPlayer(ringDamage);
                }
            }
            yield return null;
        }
        Destroy(g);
    }

    private void SpawnChips(Vector3 origin, int count)
    {
        for (int i = 0; i < count; i++)
        {
            GameObject c = new GameObject("GolemChip");
            c.transform.position = origin;
            c.transform.localScale = Vector3.one * Random.Range(0.14f, 0.24f);
            var r = c.AddComponent<SpriteRenderer>();
            r.sprite = pixelSquareSprite;
            if (sharedUnlitMat != null) r.material = sharedUnlitMat;
            r.color = Random.value > 0.45f ? new Color(0.28f, 0.84f, 1f, 1f) : new Color(0.32f, 0.36f, 0.42f, 1f);
            r.sortingOrder = 15300;
            StartCoroutine(ChipFlyRoutine(c.transform, r));
        }
    }

    private IEnumerator ChipFlyRoutine(Transform tf, SpriteRenderer r)
    {
        Vector2 vel = new Vector2(Random.Range(-3.2f, 3.2f), Random.Range(1.5f, 4.2f));
        float t = 0f;
        while (t < 0.42f && tf != null)
        {
            t += Time.deltaTime;
            vel.y -= 11f * Time.deltaTime;
            tf.position += (Vector3)(vel * Time.deltaTime);
            if (r != null) { Color col = r.color; col.a = 1f - t / 0.42f; r.color = col; }
            yield return null;
        }
        if (tf != null) Destroy(tf.gameObject);
    }
}

/// <summary>
/// Trình phát animation VFX pixel-art 1 lần rồi tự hủy (nhẹ 0 GC, chuẩn 60 FPS Android).
/// </summary>
public class SurvivalOneShotVfxPlayer : MonoBehaviour
{
    private Sprite[] frames;
    private float fps = 20f;
    private float timer = 0f;
    private int idx = 0;
    private SpriteRenderer sr;

    public void Init(Sprite[] spriteFrames, float playFps)
    {
        frames = spriteFrames;
        fps = Mathf.Max(4f, playFps);
        sr = GetComponent<SpriteRenderer>();
        if (sr != null && frames != null && frames.Length > 0) sr.sprite = frames[0];
    }

    void Update()
    {
        if (frames == null || frames.Length == 0 || sr == null)
        {
            Destroy(gameObject);
            return;
        }
        timer += Time.deltaTime * fps;
        if (timer >= 1f)
        {
            timer -= 1f;
            idx++;
            if (idx >= frames.Length)
            {
                Destroy(gameObject);
                return;
            }
            sr.sprite = frames[idx];
        }
    }
}
