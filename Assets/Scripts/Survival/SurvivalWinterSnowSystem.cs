using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Tuyết Mùa Đông Toàn Diện (SurvivalWinterSnowSystem)
/// 1. Tự vẽ hạt bông tuyết Pixel-Art 12x12 (FilterMode.Point) cho ParticleSystem mùa Đông.
/// 2. Tích tụ lớp tuyết phủ dần trên mặt đất (0% -> 100%) khi mùa Đông / tuyết rơi và tan dần khi sang mùa Xuân.
///    - Lớp phủ nằm dưới mặt hồ nước (-475 < -465) nên TUYỆT ĐỐI không che mất hồ nước.
///    - Tự tạo vòng tan tuyết ấm xung quanh các Lửa Trại đang cháy.
/// 3. Dấu chân in hằn trên tuyết (Object Pool 56 dấu, 0 GC alloc) cho Player & Quái vật gần Player,
///    tự mờ dần như bị tuyết mới phủ lấp.
/// 4. Cô lập 100% trong Chế Độ Sinh Tồn (Map4_CrimsonLair), chuẩn 60 FPS Android.
/// </summary>
public class SurvivalWinterSnowSystem : MonoBehaviour
{
    public static SurvivalWinterSnowSystem Instance { get; private set; }

    /// <summary>Độ dày tuyết phủ hiện tại trên mặt đất (0 = không có tuyết, 1 = tuyết phủ dày trắng xóa).</summary>
    public static float SnowCoverage { get; private set; } = 0f;

    /// <summary>Hệ số tốc độ khi lội tuyết dày (1.0 bình thường -> 0.90 khi tuyết dày >= 70%, không áp dụng trên mặt băng hoặc trong nhà).</summary>
    public static float DeepSnowSpeedMultiplier
    {
        get
        {
            if (!SurvivalWorldSaveManager.IsSurvivalScene()) return 1f;
            if (SurvivalIndoorDoorPortal.IsPlayerIndoors || SurvivalBuildingGrid.IsPlayerInShelter) return 1f;
            if (InteractivePixelWater2D.IsPlayerOnFrozenIce) return 1f;
            if (SnowCoverage < 0.60f) return 1f;
            return Mathf.Lerp(1f, 0.90f, Mathf.Clamp01((SnowCoverage - 0.60f) / 0.35f));
        }
    }

    private static Texture2D cachedSnowflakeTex;
    private static Sprite cachedFootprintSprite;
    private static Sprite cachedMeltRingSprite;
    private static Sprite cachedWindStreakSprite;
    private static Sprite cachedSnowPuffSprite;
    private static Material sharedUnlitMat;
    private static readonly int PropSnowBlend = Shader.PropertyToID("_SnowBlend");

    // Toàn bộ Tilemap & Sprite ngoài trời (đất, cỏ, thềm cao DatCao_Tang1/2, cầu thang, tường, đền cổ, cây, đá)
    private readonly List<Tilemap> outdoorTilemaps = new List<Tilemap>(16);
    private readonly List<Renderer> groundSnowRenderers = new List<Renderer>(12);
    private readonly List<Renderer> propSnowRenderers = new List<Renderer>(24);
    private readonly Dictionary<Renderer, Material> originalMaterials = new Dictionary<Renderer, Material>(32);
    private Material groundSnowMat;
    private Material propSnowMat;
    private Tilemap tmHoa;
    private Tilemap tmCayCanopy;
    private Tilemap tmCayGoc;
    private bool tilemapsCached = false;

    private Camera cachedMainCam;
    private Transform cachedPlayerTf;
    private SpriteRenderer cachedPlayerSr;

    // Vòng tan tuyết quanh Lửa Trại (Object Pool nhẹ)
    private readonly List<SpriteRenderer> meltRings = new List<SpriteRenderer>(8);

    // Object Pool rãnh tuyết sâu liên tục (kiểu thirteenautumns - 0 GC alloc)
    private const int MAX_FOOTPRINTS = 128;
    private struct FootprintSlot
    {
        public GameObject go;
        public SpriteRenderer sr;
        public float age;
        public float maxAge;
        public bool active;
    }
    private FootprintSlot[] footprintPool;
    private int nextFootprintIdx = 0;

    // Object Pool vệt gió tuyết thổi ngang màn hình (kiểu thirteenautumns - 10 vệt, 0 GC alloc)
    private const int MAX_WIND_STREAKS = 10;
    private struct WindStreakSlot
    {
        public GameObject go;
        public SpriteRenderer sr;
        public Vector2 offsetFromCam;
        public float speedX;
        public float speedY;
        public float alpha;
    }
    private WindStreakSlot[] windStreaks;

    // Object Pool bụi tuyết tung nhẹ dưới chân khi lội tuyết dày (16 hạt, 0 GC alloc)
    private const int MAX_SNOW_PUFFS = 16;
    private struct SnowPuffSlot
    {
        public GameObject go;
        public SpriteRenderer sr;
        public Vector2 vel;
        public float age;
        public float maxAge;
        public bool active;
    }
    private SnowPuffSlot[] snowPuffs;
    private int nextSnowPuffIdx = 0;
    private float puffCooldown = 0f;

    // Theo dõi bước chân Player
    private Vector2 lastPlayerStepPos;
    private bool hasLastPlayerPos = false;

    // Theo dõi bước chân Quái gần Player (tránh GC dùng Dictionary nhỏ)
    private readonly Dictionary<int, Vector2> creatureLastStep = new Dictionary<int, Vector2>(24);
    private float creatureStepScanTimer = 0f;

    public static SurvivalWinterSnowSystem EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalWinterSnowSystem>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalWinterSnowSystem");
        Instance = go.AddComponent<SurvivalWinterSnowSystem>();
        return Instance;
    }

    public static Texture2D GetSnowflakeTexture()
    {
        if (cachedSnowflakeTex != null) return cachedSnowflakeTex;
        const int sz = 12;
        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        // Vẽ bông tuyết 6 cánh Pixel-Art sắc nét (12x12)
        string[] pattern =
        {
            ".....11.....",
            "....1221....",
            ".1...11...1.",
            "..1.1221.1..",
            "...122221...",
            "111222222111",
            "111222222111",
            "...122221...",
            "..1.1221.1..",
            ".1...11...1.",
            "....1221....",
            ".....11....."
        };

        Color32[] px = new Color32[sz * sz];
        Color32 cCore = new Color32(255, 255, 255, 255);
        Color32 cEdge = new Color32(210, 238, 255, 210);
        Color32 cNone = new Color32(0, 0, 0, 0);

        for (int y = 0; y < sz; y++)
        {
            string row = pattern[sz - 1 - y];
            for (int x = 0; x < sz; x++)
            {
                char ch = row[x];
                px[y * sz + x] = ch == '2' ? cCore : (ch == '1' ? cEdge : cNone);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        cachedSnowflakeTex = tex;
        return cachedSnowflakeTex;
    }

    /// <summary>Để lại dấu chân rãnh tuyết & bụi tuyết cho NPC thân thiện (như Lina) khi đi ngoài trời mùa Đông!</summary>
    public void StampNpcSnowStep(Vector2 footPos, Vector2 moveDir)
    {
        if (SnowCoverage < 0.25f || SurvivalIndoorDoorPortal.IsPlayerIndoors) return;
        if (InteractivePixelWater2D.IsAnyPointInWater(footPos, 0.05f)) return;
        if (moveDir.sqrMagnitude < 0.0001f) return;
        Vector2 dir = moveDir.normalized;
        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
        float trenchScale = Mathf.Lerp(0.68f, 0.94f, SnowCoverage);
        StampFootprint(footPos, angle, trenchScale, 20f);
        if (SnowCoverage >= 0.55f && puffCooldown <= 0f)
        {
            puffCooldown = 0.16f;
            SpawnSnowKickPuff(footPos, -dir);
        }
    }

    private static Material GetUnlitMaterial()
    {
        if (sharedUnlitMat != null) return sharedUnlitMat;
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) sharedUnlitMat = new Material(sh);
        return sharedUnlitMat;
    }

    private static Shader GetSnowTintShader()
    {
        return Resources.Load<Shader>("Shaders/SurvivalSnowTint2D")
            ?? Shader.Find("Vaelstrider/SurvivalSnowTint2D");
    }

    private static Sprite GetFootprintSprite()
    {
        if (cachedFootprintSprite != null) return cachedFootprintSprite;
        // Rãnh tuyết sâu kiểu thirteenautumns (14x10):
        // - Mép ngoài 2 bên: gờ tuyết đùn trắng sáng (#F6FBFF)
        // - Lòng rãnh ở giữa: bóng lõm xanh xám đậm (#4E6680) có chấm đất tối (#3B4652)
        const int w = 14, h = 10;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color32[] px = new Color32[w * h];
        Color32 cRidge = new Color32(246, 251, 255, 238); // Gờ tuyết đùn sáng 2 bên mép
        Color32 cSlope = new Color32(168, 194, 218, 215); // Mép dốc tuyết
        Color32 cDeep  = new Color32(82, 106, 132, 228);  // Đáy rãnh lõm sâu
        Color32 cEarth = new Color32(58, 72, 86, 232);    // Chấm đất sẫm lộ nhẹ trong rãnh
        Color32 cNone  = new Color32(0, 0, 0, 0);

        string[] pat =
        {
            "..RRSSDDSSRR..",
            ".RRSDDDDDDSRR.",
            ".RSDDEEDDDDSR.",
            "RRSDDDDDEDDSRR",
            "RRSDDEDDDDDSRR",
            "RRSDDDDEEDDSRR",
            "RRSDDEDDDDDSRR",
            ".RSDDDDDEDDSR.",
            ".RRSDDDDDDSRR.",
            "..RRSSDDSSRR.."
        };

        for (int y = 0; y < h; y++)
        {
            string row = pat[h - 1 - y];
            for (int x = 0; x < w; x++)
            {
                char ch = row[x];
                px[y * w + x] = ch == 'R' ? cRidge
                              : (ch == 'S' ? cSlope
                              : (ch == 'D' ? cDeep
                              : (ch == 'E' ? cEarth : cNone)));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        cachedFootprintSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 22f);
        return cachedFootprintSprite;
    }

    private static Sprite GetWindStreakSprite()
    {
        if (cachedWindStreakSprite != null) return cachedWindStreakSprite;
        const int w = 16, h = 2;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color32[] px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float edge = 1f - Mathf.Abs((x / (float)(w - 1)) - 0.5f) * 2f;
                byte a = (byte)(Mathf.Clamp01(edge * 1.4f) * (y == 0 ? 195f : 115f));
                px[y * w + x] = new Color32(236, 246, 255, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        cachedWindStreakSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 16f);
        return cachedWindStreakSprite;
    }

    private static Sprite GetSnowPuffSprite()
    {
        if (cachedSnowPuffSprite != null) return cachedSnowPuffSprite;
        const int sz = 4;
        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color32[] px = new Color32[sz * sz];
        Color32 c = new Color32(246, 251, 255, 240);
        Color32 e = new Color32(205, 228, 248, 175);
        for (int y = 0; y < sz; y++)
            for (int x = 0; x < sz; x++)
                px[y * sz + x] = (x > 0 && x < sz - 1 && y > 0 && y < sz - 1) ? c : e;
        tex.SetPixels32(px);
        tex.Apply(false, false);
        cachedSnowPuffSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 24f);
        return cachedSnowPuffSprite;
    }

    private static Sprite GetMeltRingSprite()
    {
        if (cachedMeltRingSprite != null) return cachedMeltRingSprite;
        const int sz = 48;
        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        Color32[] px = new Color32[sz * sz];
        float half = (sz - 1) * 0.5f;
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - Mathf.InverseLerp(0.45f, 1f, d));
                px[y * sz + x] = new Color32(78, 92, 54, (byte)(a * a * 185f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        cachedMeltRingSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 12f);
        return cachedMeltRingSprite;
    }

    private void Awake()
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
        SnowCoverage = 0f;
        CacheTilemaps();
        BuildFootprintPool();
        BuildWindStreaksAndPuffs();
    }

    private void OnDestroy()
    {
        RestoreTilemapColors();
        if (groundSnowMat != null) Destroy(groundSnowMat);
        if (propSnowMat != null) Destroy(propSnowMat);
        if (Instance == this)
        {
            Instance = null;
            SnowCoverage = 0f;
        }
    }

    private void CacheTilemaps()
    {
        if (tilemapsCached && outdoorTilemaps.Count > 0) return;
        Grid g = FindAnyObjectByType<Grid>();
        if (g == null) return;

        Shader snowSh = GetSnowTintShader();
        if (snowSh != null)
        {
            if (groundSnowMat == null) groundSnowMat = new Material(snowSh);
            if (propSnowMat == null) propSnowMat = new Material(snowSh);
        }

        outdoorTilemaps.Clear();
        groundSnowRenderers.Clear();
        propSnowRenderers.Clear();
        tmHoa = null;

        var all = g.GetComponentsInChildren<Tilemap>(true);
        for (int i = 0; i < all.Length; i++)
        {
            var tm = all[i];
            if (tm == null) continue;
            string n = tm.gameObject.name;
            // Bỏ qua mặt hồ, sàn nhà xây dựng & toàn bộ phòng nội thất trong hang/nhà
            if (n.IndexOf("MatHo", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (n.IndexOf("Interior", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (n.IndexOf("XayDung_Nen", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;

            if (string.Equals(n, "Hoa", System.StringComparison.OrdinalIgnoreCase))
            {
                tmHoa = tm;
                continue;
            }
            outdoorTilemaps.Add(tm);

            var ren = tm.GetComponent<Renderer>();
            if (ren != null && snowSh != null)
            {
                // Lớp tán cây "Cay" giữ nguyên Shader CanopyCircularCutout (vừa nhìn xuyên tán 100%, vừa nhận cùng tham số _SnowBlend!)
                bool isTreeCanopy = string.Equals(n, "Cay", System.StringComparison.OrdinalIgnoreCase) ||
                                    n.IndexOf("Canopy", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (isTreeCanopy)
                {
                    tmCayCanopy = tm;
                    continue;
                }

                if (!originalMaterials.ContainsKey(ren))
                    originalMaterials[ren] = ren.sharedMaterial;

                // Chỉ phủ tuyết đậm (groundSnowMat) cho đúng lớp nền đất/thềm/cầu thang (KHÔNG phủ đậm lên "Co" vì "Co" chứa chân trụ cổng đá -> tránh cắt đôi màu trụ cổng!)
                bool isGroundSurface =
                    n.IndexOf("MatDat", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("DatCao", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    string.Equals(n, "BacThem", System.StringComparison.OrdinalIgnoreCase);

                if (isGroundSurface)
                {
                    ren.sharedMaterial = groundSnowMat;
                    groundSnowRenderers.Add(ren);
                }
                else
                {
                    ren.sharedMaterial = propSnowMat;
                    propSnowRenderers.Add(ren);
                }
            }
        }

        // Phủ tuyết nhẹ cho cả Đền Cổ / Tàn Tích / Cổng Đá ngoài trời (SpriteRenderer có tên Ruin/Temple/Shrine/Gate/Monument)
        if (snowSh != null)
        {
            var srs = FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < srs.Length; i++)
            {
                var sr = srs[i];
                if (sr == null) continue;
                string n = sr.gameObject.name;
                string rootN = sr.transform.root != null ? sr.transform.root.name : "";
                if (n.IndexOf("Interior", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rootN.IndexOf("Interior", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;

                bool isOutdoorLandmark =
                    n.IndexOf("Ruin", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rootN.IndexOf("RuinTerrace", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Temple", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Shrine", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Monument", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Statue", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isOutdoorLandmark) continue;
                if (!originalMaterials.ContainsKey(sr))
                    originalMaterials[sr] = sr.sharedMaterial;
                sr.sharedMaterial = propSnowMat;
                propSnowRenderers.Add(sr);

                // Trụ/Tháp Đền Cổ cao ngoài trời (bounds.size.y >= 2.2m, vd RuinTerrace_Northwest):
                // 1. Căn sortingOrder theo chân đế thật để khi Player đi vòng ra sau tháp sẽ NẤP SAU NÓC THÁP (không đè lên đỉnh tháp!).
                // 2. Thêm Collider rắn phủ kín thân & nóc trụ nếu chưa có để Player không đi xuyên qua đỉnh tháp gây hiểu lầm là leo lên tháp!
                if (sr.bounds.size.y >= 2.2f && n.IndexOf("Floor", System.StringComparison.OrdinalIgnoreCase) < 0)
                {
                    int baseOrder = AutoDepthSort.GetSortingOrderForY(sr.bounds.min.y + 0.55f);
                    if (sr.sortingOrder < baseOrder) sr.sortingOrder = baseOrder;

                    if (sr.GetComponent<Collider2D>() == null)
                    {
                        var towerCol = sr.gameObject.AddComponent<BoxCollider2D>();
                        float invX = Mathf.Abs(sr.transform.lossyScale.x) > 0.01f ? 1f / Mathf.Abs(sr.transform.lossyScale.x) : 1f;
                        float invY = Mathf.Abs(sr.transform.lossyScale.y) > 0.01f ? 1f / Mathf.Abs(sr.transform.lossyScale.y) : 1f;
                        // Chặn từ thân lên nóc trụ (chừa phần cửa vào ở đáy để Player vẫn bước vào cổng Hang Ngầm bình thường!)
                        towerCol.size = new Vector2(sr.bounds.size.x * 0.88f * invX, sr.bounds.size.y * 0.62f * invY);
                        towerCol.offset = new Vector2(0f, sr.bounds.size.y * 0.18f * invY);
                    }
                }
            }
        }

        tilemapsCached = outdoorTilemaps.Count > 0;
    }

    /// <summary>Khôi phục chính xác độ dày tuyết khi load Save trong mùa Đông (KHÔNG bị reset về mặt đất mùa hè!).</summary>
    public void RestoreSnowCoverage(float savedCoverage, int dayNumber, float timeOfDay)
    {
        int seasonIdx = ((Mathf.Max(1, dayNumber) - 1) / SurvivalStatusSystem.DAYS_PER_SEASON) % 4;
        bool isWinter = (SurvivalSeason)seasonIdx == SurvivalSeason.Winter;

        if (savedCoverage >= 0f)
        {
            SnowCoverage = Mathf.Clamp01(savedCoverage);
        }
        else if (isWinter)
        {
            // Save cũ chưa có trường snowCoverage: nếu đang ở ngày 2/3 mùa Đông -> phủ tuyết dày sẵn 100%; ngày 1 -> phủ sẵn theo giờ trong ngày
            int dayInSeason = (Mathf.Max(1, dayNumber) - 1) % SurvivalStatusSystem.DAYS_PER_SEASON;
            SnowCoverage = dayInSeason >= 1 ? 1.0f : Mathf.Clamp01(0.45f + timeOfDay * 0.85f);
        }
        else
        {
            SnowCoverage = 0f;
        }

        UpdateGroundSnowVisuals(SurvivalIndoorDoorPortal.IsPlayerIndoors);
    }

    private void BuildFootprintPool()
    {
        footprintPool = new FootprintSlot[MAX_FOOTPRINTS];
        Sprite fpSp = GetFootprintSprite();
        Material mat = GetUnlitMaterial();
        Transform poolParent = new GameObject("SnowFootprintPool").transform;
        poolParent.SetParent(transform, false);

        for (int i = 0; i < MAX_FOOTPRINTS; i++)
        {
            GameObject go = new GameObject($"SnowTrench_{i}");
            go.transform.SetParent(poolParent, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = fpSp;
            if (mat != null) sr.material = mat;
            sr.sortingOrder = 22; // Nằm trên MatDat (-500), Co (-450), DatCao_Tang1/2 (15/16) VÀ cả Cầu Thang BacThem (20), dưới BacThem_Thanh (25), Đá (30) & Nhân vật!
            go.SetActive(false);
            footprintPool[i] = new FootprintSlot { go = go, sr = sr, active = false };
        }
    }

    private void BuildWindStreaksAndPuffs()
    {
        Material mat = GetUnlitMaterial();

        // 1. Vệt gió tuyết thổi ngang (kiểu thirteenautumns)
        windStreaks = new WindStreakSlot[MAX_WIND_STREAKS];
        Sprite wsSp = GetWindStreakSprite();
        Transform wsParent = new GameObject("WinterWindStreakPool").transform;
        wsParent.SetParent(transform, false);
        for (int i = 0; i < MAX_WIND_STREAKS; i++)
        {
            GameObject go = new GameObject($"WindStreak_{i}");
            go.transform.SetParent(wsParent, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = wsSp;
            if (mat != null) sr.material = mat;
            sr.sortingOrder = 16460; // Cùng lớp tuyết rơi trên tán lá, dưới UI
            float sx = Random.Range(0.75f, 1.55f);
            go.transform.localScale = new Vector3(sx, 0.65f, 1f);
            go.SetActive(false);
            windStreaks[i] = new WindStreakSlot
            {
                go = go,
                sr = sr,
                offsetFromCam = new Vector2(Random.Range(-14f, 14f), Random.Range(-7.5f, 7.5f)),
                speedX = Random.Range(9.5f, 16.5f),
                speedY = Random.Range(-1.4f, -0.5f),
                alpha = Random.Range(0.26f, 0.52f)
            };
        }

        // 2. Bụi tuyết tung nhẹ dưới chân khi lội tuyết dày
        snowPuffs = new SnowPuffSlot[MAX_SNOW_PUFFS];
        Sprite pfSp = GetSnowPuffSprite();
        Transform pfParent = new GameObject("SnowKickPuffPool").transform;
        pfParent.SetParent(transform, false);
        for (int i = 0; i < MAX_SNOW_PUFFS; i++)
        {
            GameObject go = new GameObject($"SnowPuff_{i}");
            go.transform.SetParent(pfParent, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = pfSp;
            if (mat != null) sr.material = mat;
            sr.sortingOrder = 15200;
            go.SetActive(false);
            snowPuffs[i] = new SnowPuffSlot { go = go, sr = sr, active = false };
        }
    }

    private void Update()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        var st = SurvivalStatusSystem.Instance;
        bool isWinter = st != null && st.CurrentSeason == SurvivalSeason.Winter;
        bool isSnowing = isWinter && SurvivalDayNightCycle.Instance != null && SurvivalDayNightCycle.Instance.IsRaining;
        bool indoors = SurvivalIndoorDoorPortal.IsPlayerIndoors;

        // 1. Tích tụ tuyết liên tục suốt mùa Đông từ 0% -> 100% (tuyết rơi dày tích nhanh hơn, ngày Đông lạnh vẫn đóng băng dần tới hết hồ; sang Xuân tan dần về 0)
        float targetCoverage = isWinter ? 1.0f : 0f;
        float rate = isWinter ? (isSnowing ? 0.065f : 0.032f) : 0.055f;
        SnowCoverage = Mathf.MoveTowards(SnowCoverage, targetCoverage, dt * rate);

        // 2. Cập nhật màu mặt đất & lớp phủ tuyết ngoài trời
        UpdateGroundSnowVisuals(indoors);

        // 3. Vòng tan tuyết ấm quanh Lửa Trại đang cháy
        UpdateCampfireMeltRings(indoors);

        // 4. Rãnh tuyết sâu liên tục cho Player & Quái vật
        UpdateFootprints(dt, indoors, isSnowing);

        // 5. Vệt gió tuyết thổi ngang & bụi tuyết tung dưới chân (kiểu thirteenautumns)
        UpdateWindStreaksAndPuffs(dt, indoors, isWinter, isSnowing);
    }

    private void UpdateGroundSnowVisuals(bool indoors)
    {
        if (!tilemapsCached) CacheTilemaps();

        float effective = indoors ? 0f : SnowCoverage;

        // Phủ tuyết trắng mịn đồng đều trên GPU:
        // - Nền đất/thềm/cầu thang (groundSnowMat): 68% tuyết trắng
        // - Toàn bộ Cổng Đá, Tường, Cây (Cay & Cay_Goc), Đá & Đền Cổ: ĐỒNG NHẤT 42% tuyết trắng (giữ nguyên nhìn xuyên tán cây 100%!)
        float propSnow = effective * 0.42f;
        if (groundSnowMat != null) groundSnowMat.SetFloat(PropSnowBlend, effective * 0.68f);
        if (propSnowMat != null)   propSnowMat.SetFloat(PropSnowBlend, propSnow);

        if (tmCayCanopy != null)
        {
            var cRen = tmCayCanopy.GetComponent<Renderer>();
            if (cRen != null && cRen.sharedMaterial != null && cRen.sharedMaterial.HasProperty(PropSnowBlend))
                cRen.sharedMaterial.SetFloat(PropSnowBlend, propSnow);
            tmCayCanopy.color = Color.white;
        }
        float flowerAlpha = effective >= 0.45f ? Mathf.Lerp(1f, 0.28f, (effective - 0.45f) / 0.55f) : 1f;
        if (tmHoa != null) tmHoa.color = new Color(0.92f, 0.96f, 1f, flowerAlpha);
        for (int i = 0; i < outdoorTilemaps.Count; i++)
        {
            var tm = outdoorTilemaps[i];
            if (tm != null && tm != tmHoa && tm != tmCayCanopy) tm.color = Color.white;
        }
    }

    private void RestoreTilemapColors()
    {
        if (groundSnowMat != null) groundSnowMat.SetFloat(PropSnowBlend, 0f);
        if (propSnowMat != null)   propSnowMat.SetFloat(PropSnowBlend, 0f);
        if (tmCayCanopy != null)
        {
            var cRen = tmCayCanopy.GetComponent<Renderer>();
            if (cRen != null && cRen.sharedMaterial != null && cRen.sharedMaterial.HasProperty(PropSnowBlend))
                cRen.sharedMaterial.SetFloat(PropSnowBlend, 0f);
            tmCayCanopy.color = Color.white;
        }
        foreach (var kv in originalMaterials)
        {
            if (kv.Key != null && kv.Value != null)
                kv.Key.sharedMaterial = kv.Value;
        }
        originalMaterials.Clear();
        if (tmHoa != null) tmHoa.color = Color.white;
        if (tmCayGoc != null) tmCayGoc.color = Color.white;
    }

    /// <summary>Gọi khi chặt cây trong mùa Đông: làm rơi bụi tuyết trắng rào rào từ trên tán cây xuống (0 GC alloc).</summary>
    public void SpawnTreeSnowFallBurst(Vector3 treeWorldPos, int count = 6)
    {
        if (snowPuffs == null || SnowCoverage < 0.22f || SurvivalIndoorDoorPortal.IsPlayerIndoors) return;
        int n = SurvivalPerformanceProfile.IsLowQuality ? Mathf.Min(count, 3) : count;
        for (int k = 0; k < n; k++)
        {
            ref var slot = ref snowPuffs[nextSnowPuffIdx];
            nextSnowPuffIdx = (nextSnowPuffIdx + 1) % MAX_SNOW_PUFFS;

            slot.active = true;
            slot.age = 0f;
            slot.maxAge = Random.Range(0.45f, 0.72f);
            slot.vel = new Vector2(Random.Range(-1.3f, 1.3f), Random.Range(0.6f, 1.9f));
            slot.go.transform.position = new Vector3(
                treeWorldPos.x + Random.Range(-0.85f, 0.85f),
                treeWorldPos.y + Random.Range(0.95f, 1.85f),
                0f);
            float sz = Random.Range(0.95f, 1.55f);
            slot.go.transform.localScale = new Vector3(sz, sz, 1f);
            slot.sr.color = new Color(1f, 1f, 1f, 0.96f);
            slot.go.SetActive(true);
        }
    }

    private void UpdateCampfireMeltRings(bool indoors)
    {
        var campfires = SurvivalCampfire.ActiveCampfires;
        int needed = (!indoors && SnowCoverage > 0.15f && campfires != null) ? campfires.Count : 0;

        while (meltRings.Count < needed)
        {
            GameObject go = new GameObject("CampfireSnowMeltRing");
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetMeltRingSprite();
            var mat = GetUnlitMaterial();
            if (mat != null) sr.material = mat;
            sr.sortingOrder = 17; // Vòng tan tuyết quanh Lửa Trại nổi trên cả đất thường lẫn thềm cao DatCao_Tang1/2!
            go.SetActive(false);
            meltRings.Add(sr);
        }

        for (int i = 0; i < meltRings.Count; i++)
        {
            var sr = meltRings[i];
            if (sr == null) continue;
            if (i < needed && campfires[i] != null && campfires[i].gameObject.activeInHierarchy)
            {
                sr.gameObject.SetActive(true);
                sr.transform.position = campfires[i].transform.position;
                float r = Mathf.Lerp(0.85f, 1.35f, SnowCoverage);
                sr.transform.localScale = new Vector3(r, r * 0.85f, 1f);
                sr.color = new Color(1f, 0.96f, 0.88f, Mathf.Clamp01(SnowCoverage * 0.9f));
            }
            else if (sr.gameObject.activeSelf)
            {
                sr.gameObject.SetActive(false);
            }
        }
    }

    private void UpdateFootprints(float dt, bool indoors, bool isSnowing)
    {
        // 1. Làm mờ dần các dấu chân đang có (tuyết rơi mạnh sẽ phủ lấp dấu chân nhanh hơn)
        float ageSpeed = isSnowing ? 1.45f : 1.0f;
        for (int i = 0; i < MAX_FOOTPRINTS; i++)
        {
            if (!footprintPool[i].active) continue;
            if (indoors || SnowCoverage < 0.08f)
            {
                footprintPool[i].active = false;
                footprintPool[i].go.SetActive(false);
                continue;
            }

            footprintPool[i].age += dt * ageSpeed;
            if (footprintPool[i].age >= footprintPool[i].maxAge)
            {
                footprintPool[i].active = false;
                footprintPool[i].go.SetActive(false);
            }
            else
            {
                float remain = 1f - (footprintPool[i].age / footprintPool[i].maxAge);
                float a = Mathf.Clamp01(remain * 1.4f) * Mathf.Clamp01(SnowCoverage * 1.25f) * 0.92f;
                footprintPool[i].sr.color = new Color(1f, 1f, 1f, a);
            }
        }

        if (indoors || SnowCoverage < 0.22f) return;

        // 2. Rãnh tuyết sâu liên tục dưới chân Player (cứ bước 0.24m rẽ 1 đoạn rãnh nối liền nhau có gờ tuyết trắng 2 bên!)
        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
            {
                cachedPlayerTf = p.transform;
                cachedPlayerSr = p.GetComponentInChildren<SpriteRenderer>();
            }
        }
        else if (cachedPlayerSr == null)
        {
            cachedPlayerSr = cachedPlayerTf.GetComponentInChildren<SpriteRenderer>();
        }
        if (cachedPlayerTf != null && !PlayerHealth.IsPlayerDead)
        {
            // Bám chính xác ĐẾ GIÀY THỰC TẾ của Player (giống InteractivePixelWater2D -> +27.5% chiều cao sprite!)
            Vector2 pFoot = (cachedPlayerSr != null && cachedPlayerSr.bounds.size.y > 0.1f)
                ? new Vector2(cachedPlayerSr.bounds.center.x, cachedPlayerSr.bounds.min.y + cachedPlayerSr.bounds.size.y * 0.275f)
                : new Vector2(cachedPlayerTf.position.x, cachedPlayerTf.position.y + 0.6875f);
            if (!hasLastPlayerPos)
            {
                lastPlayerStepPos = pFoot;
                hasLastPlayerPos = true;
            }
            else
            {
                Vector2 delta = pFoot - lastPlayerStepPos;
                float dist = delta.magnitude;
                if (dist >= 0.24f && dist <= 3.5f)
                {
                    if (!InteractivePixelWater2D.IsAnyPointInWater(pFoot, 0.05f) &&
                        !SurvivalBuildingGrid.IsPlayerInShelter)
                    {
                        Vector2 dir = delta / dist;
                        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
                        float trenchScale = Mathf.Lerp(0.72f, 1.05f, SnowCoverage);
                        StampFootprint(pFoot, angle, trenchScale, 20f);

                        // Khi lội tuyết dày (>= 55%): tung nhẹ 2 hạt bụi tuyết pixel dưới đế giày!
                        if (SnowCoverage >= 0.55f && puffCooldown <= 0f)
                        {
                            puffCooldown = 0.16f;
                            SpawnSnowKickPuff(pFoot, -dir);
                        }
                    }
                    lastPlayerStepPos = pFoot;
                }
                else if (dist > 3.5f)
                {
                    lastPlayerStepPos = pFoot;
                }
            }
        }

        // 3. Rãnh tuyết sâu liên tục + tung bụi tuyết cho Quái vật gần Player (bán kính 14m, kiểm tra mỗi 0.08s, 0 GC alloc)
        creatureStepScanTimer -= dt;
        if (creatureStepScanTimer <= 0f && cachedPlayerTf != null)
        {
            creatureStepScanTimer = 0.08f;
            var creatures = SurvivalCreatureAI.ActiveCreatures;
            Vector2 pPos = cachedPlayerTf.position;
            for (int i = 0; i < creatures.Count; i++)
            {
                var c = creatures[i];
                if (c == null || !c.gameObject.activeInHierarchy) continue;
                Vector2 cFoot = c.FootPosition;
                if ((cFoot - pPos).sqrMagnitude > 14f * 14f) continue;

                int id = c.GetInstanceID();
                if (!creatureLastStep.TryGetValue(id, out Vector2 prev))
                {
                    creatureLastStep[id] = cFoot;
                    continue;
                }
                Vector2 d = cFoot - prev;
                float dist = d.magnitude;
                if (dist >= 0.34f && dist <= 4f)
                {
                    if (!InteractivePixelWater2D.IsAnyPointInWater(cFoot, 0.05f))
                    {
                        Vector2 dir = d / dist;
                        float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
                        float trenchScale = Mathf.Lerp(0.64f, 0.92f, SnowCoverage);
                        StampFootprint(cFoot, ang, trenchScale, 15f);
                        if (SnowCoverage >= 0.55f && Random.value < 0.45f)
                            SpawnSnowKickPuff(cFoot, -dir);
                    }
                    creatureLastStep[id] = cFoot;
                }
                else if (dist > 4f)
                {
                    creatureLastStep[id] = cFoot;
                }
            }
        }
    }

    private void StampFootprint(Vector2 worldPos, float rotZ, float scale, float duration)
    {
        ref var slot = ref footprintPool[nextFootprintIdx];
        nextFootprintIdx = (nextFootprintIdx + 1) % MAX_FOOTPRINTS;

        slot.active = true;
        slot.age = 0f;
        slot.maxAge = duration;
        slot.go.transform.position = new Vector3(worldPos.x, worldPos.y, 0f);
        slot.go.transform.rotation = Quaternion.Euler(0f, 0f, rotZ);
        slot.go.transform.localScale = new Vector3(scale, scale, 1f);
        slot.sr.color = new Color(1f, 1f, 1f, 0.92f);
        slot.go.SetActive(true);
    }

    private void SpawnSnowKickPuff(Vector2 footPos, Vector2 backDir)
    {
        if (snowPuffs == null) return;
        int count = SurvivalPerformanceProfile.IsLowQuality ? 1 : 2;
        for (int k = 0; k < count; k++)
        {
            ref var slot = ref snowPuffs[nextSnowPuffIdx];
            nextSnowPuffIdx = (nextSnowPuffIdx + 1) % MAX_SNOW_PUFFS;

            slot.active = true;
            slot.age = 0f;
            slot.maxAge = Random.Range(0.28f, 0.44f);
            slot.vel = new Vector2(
                backDir.x * Random.Range(0.5f, 1.3f) + Random.Range(-0.6f, 0.6f),
                Random.Range(0.9f, 1.8f));
            slot.go.transform.position = new Vector3(footPos.x + Random.Range(-0.12f, 0.12f), footPos.y + 0.04f, 0f);
            float sz = Random.Range(0.75f, 1.25f);
            slot.go.transform.localScale = new Vector3(sz, sz, 1f);
            slot.sr.color = new Color(1f, 1f, 1f, 0.92f);
            slot.go.SetActive(true);
        }
    }

    private void UpdateWindStreaksAndPuffs(float dt, bool indoors, bool isWinter, bool isSnowing)
    {
        if (puffCooldown > 0f) puffCooldown -= dt;

        // 1. Cập nhật các hạt bụi tuyết tung dưới chân
        if (snowPuffs != null)
        {
            for (int i = 0; i < MAX_SNOW_PUFFS; i++)
            {
                if (!snowPuffs[i].active) continue;
                snowPuffs[i].age += dt;
                if (snowPuffs[i].age >= snowPuffs[i].maxAge || indoors)
                {
                    snowPuffs[i].active = false;
                    snowPuffs[i].go.SetActive(false);
                    continue;
                }
                snowPuffs[i].vel.y -= 4.2f * dt;
                Vector3 pos = snowPuffs[i].go.transform.position;
                pos.x += snowPuffs[i].vel.x * dt;
                pos.y += snowPuffs[i].vel.y * dt;
                snowPuffs[i].go.transform.position = pos;
                float a = 1f - (snowPuffs[i].age / snowPuffs[i].maxAge);
                snowPuffs[i].sr.color = new Color(1f, 1f, 1f, a * 0.90f);
            }
        }

        // 2. Cập nhật vệt gió tuyết lướt ngang qua màn hình (kiểu thirteenautumns)
        if (windStreaks == null) return;
        bool showWind = isWinter && !indoors && !SurvivalBuildingGrid.IsPlayerInShelter;
        int activeLimit = SurvivalPerformanceProfile.IsLowQuality ? 5 : MAX_WIND_STREAKS;

        if (!showWind)
        {
            for (int i = 0; i < MAX_WIND_STREAKS; i++)
            {
                if (windStreaks[i].go != null && windStreaks[i].go.activeSelf)
                    windStreaks[i].go.SetActive(false);
            }
            return;
        }

        if (cachedMainCam == null) cachedMainCam = Camera.main ?? FindAnyObjectByType<Camera>();
        if (cachedMainCam == null) return;
        Vector3 cp = cachedMainCam.transform.position;
        float speedMul = isSnowing ? 1.35f : 0.85f;
        float alphaMul = isSnowing ? 1.15f : 0.72f;

        for (int i = 0; i < MAX_WIND_STREAKS; i++)
        {
            ref var w = ref windStreaks[i];
            if (i >= activeLimit)
            {
                if (w.go.activeSelf) w.go.SetActive(false);
                continue;
            }
            if (!w.go.activeSelf) w.go.SetActive(true);

            w.offsetFromCam.x -= w.speedX * speedMul * dt;
            w.offsetFromCam.y += w.speedY * dt;
            if (w.offsetFromCam.x < -15f)
            {
                w.offsetFromCam.x = Random.Range(13f, 18f);
                w.offsetFromCam.y = Random.Range(-7.5f, 7.5f);
            }
            w.go.transform.position = new Vector3(cp.x + w.offsetFromCam.x, cp.y + w.offsetFromCam.y, 0f);
            w.sr.color = new Color(0.92f, 0.97f, 1f, Mathf.Clamp01(w.alpha * alphaMul));
        }
    }
}
