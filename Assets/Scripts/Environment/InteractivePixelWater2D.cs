using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// VAELSTRIDER: RUINBOUND - 2D Pixel-Art Interactive Water Physics (Chuẩn TikTok Shallow Water Physics)
/// - Tự động đọc đúng hình dáng mặt hồ bạn vẽ trên Tilemap "MatHo" (tự tắt Collider cản bước để Player lội xuống nước!).
/// - Tính độ sâu pixel theo khoảng cách tới bờ: bờ nông trong suốt thấy đáy -> xanh ngọc -> xanh thẫm ở lòng hồ.
/// - Chạy mô phỏng phương trình sóng nước 2D (2D Wave Equation) thời gian thực trên lưới pixel Point sắc nét:
///   + Player đi bộ / chạy / Dash / vung kiếm trong nước tạo ra các vòng sóng pixel trắng lan tỏa,
///     giao thoa nhau và dội ngược khi chạm bờ hồ!
/// - Siêu nhẹ 60 FPS trên Android APK (OpenGLES3 safe, 0 ComputeShader, 0 AssetDatabase).
/// </summary>
public class InteractivePixelWater2D : MonoBehaviour
{
    private static readonly List<InteractivePixelWater2D> activeLakes = new List<InteractivePixelWater2D>();
    public static InteractivePixelWater2D Instance => activeLakes.Count > 0 ? activeLakes[0] : null;

    [Header("Độ Phân Giải Pixel Sóng Nước")]
    [Tooltip("Số pixel mô phỏng trên mỗi 1 đơn vị Unity (8 = nét pixel art & giảm 4x tải CPU/GPU)")]
    [SerializeField] private int pixelsPerUnit = 8;
    [SerializeField] private int maxGridDimension = 128;

    [Header("Thông Số Vật Lý Sóng")]
    [Range(0.90f, 0.99f)]
    [SerializeField] private float waveDamping = 0.962f;
    [SerializeField] private float simTickRate = 24f; // 24Hz tối ưu 60 FPS Android (nhẹ gấp 8 lần so với 256px@45Hz)
    [SerializeField] private float walkRippleStrength = 1.65f;
    [SerializeField] private float dashRippleStrength = 2.80f;

    [Header("Bảng Màu Nước Cạn Trong Vắt (Chuẩn Pixel Art)")]
    [SerializeField] private Color shallowColor = new Color(0.32f, 0.76f, 0.74f, 0.30f);
    [SerializeField] private Color midColor     = new Color(0.18f, 0.60f, 0.65f, 0.46f);
    [SerializeField] private Color deepColor    = new Color(0.12f, 0.48f, 0.56f, 0.60f);
    [SerializeField] private Color foamColor    = new Color(0.92f, 0.99f, 0.98f, 0.92f);

    private Tilemap waterTilemap;
    private int gridW, gridH;
    private Vector2 worldMin;
    private Vector2 worldSize;

    private bool[] waterMask;
    private float[] depthMap;
    private Color32[] baseDepthColors;
    private float[] wavePrev;
    private float[] waveCur;
    private float[] waveNext;

    private Texture2D waterTex;
    private Texture2D sandTex;
    private GameObject sandLayerObj;
    private Color32[] pixelBuffer;
    private SpriteRenderer waterSr;

    private Transform cachedPlayer;
    private PlayerController cachedPlayerCtrl;
    private SpriteRenderer cachedPlayerSr;
    private Collider2D cachedPlayerCol;
    private Vector2 lastPlayerPos;
    private bool hasLastPlayerPos = false;
    private float simAccumulator = 0f;
    private float ambientDropTimer = 0f;
    private float stepSplashAccum = 0f;

    // Hiệu ứng chân ngập nước thật kiểu Stardew/Zelda: Shader cắt GPU (_ClipWorldY) ẩn 100% phần chìm dưới nước + vòng bọt sóng trắng!
    private GameObject ankleWaterRoot;
    private SpriteRenderer ankleRingSr;
    private bool isPlayerInWater = false;
    private bool isClippingPlayer = false;
    private static Material sharedPlayerClipMat;
    private static Material savedPlayerOrigMat;
    private static readonly int PropClipWorldY = Shader.PropertyToID("_ClipWorldY");

    // Hệ thống Độ Sâu 3 Tầng & Bơi + Thanh Hơi Thở (Kiểu A - dùng chung an toàn cho tất cả các hồ!)
    private static InteractivePixelWater2D activePlayerLake;
    private static InteractivePixelWater2D activeFrozenIceLake;
    public static float CurrentPlayerWaterDepth { get; private set; } = 0f;
    public static float CurrentPlayerSpeedMultiplier { get; private set; } = 1f;
    public static bool IsPlayerDeepSwimming => CurrentPlayerWaterDepth > 0.65f;
    public static float PlayerBreath { get; private set; } = 100f;
    public static float LakeFreezeProgress => SurvivalWorldSaveManager.IsSurvivalScene()
        ? Mathf.Clamp01((SurvivalWinterSnowSystem.SnowCoverage - 0.16f) / 0.68f)
        : 0f;
    public static bool IsLakeFrozen => LakeFreezeProgress >= 0.995f;
    public static bool IsPlayerOnFrozenIce { get; private set; } = false;
    private bool renderedAsFrozenIce = false;
    private float lastRenderedFreezeProgress = -1f;
    private static float drownTickTimer = 0.35f;
    private static int lastBreathFrame = -1;
    private static GameObject breathBarRoot;
    private static Transform breathFillTf;
    private static SpriteRenderer breathFillSr;
    private static float swimRippleTimer = 0f;

    // Animation Bơi 4 hướng (8 frame x 96x80, PPU=32, pivot BottomCenter khớp 100% idle_down!)
    private static Sprite[] swimDownFrames;
    private static Sprite[] swimUpFrames;
    private static Sprite[] swimLeftFrames;
    private static Sprite[] swimRightFrames;
    private static bool swimSpritesLoaded = false;
    private static Vector2 swimFacingDir = Vector2.down;
    private static float swimAnimTimer = 0f;
    private static int swimFrameIdx = 0;

    public static void EnsureInitializedForLake()
    {
        if (activeLakes.Count > 0) return;

        Tilemap lakeTm = FindLakeTilemap();
        if (lakeTm == null) return;
        lakeTm.CompressBounds();
        if (lakeTm.GetUsedTilesCount() <= 0) return;

        // 1. Tắt Collider & Renderer tĩnh trên MatHo để Player lội xuống tất cả các hồ trên bản đồ
        var tmCol = lakeTm.GetComponent<TilemapCollider2D>();
        if (tmCol != null) tmCol.enabled = false;
        var compCol = lakeTm.GetComponent<CompositeCollider2D>();
        if (compCol != null) compCol.enabled = false;

        var tmRen = lakeTm.GetComponent<TilemapRenderer>();
        int baseSortOrder = tmRen != null ? tmRen.sortingOrder : -480;
        if (tmRen != null) tmRen.enabled = false;

        // 2. Đọc Sprite.bounds thực tế của tất cả ô gạch trên MatHo
        BoundsInt cellBounds = lakeTm.cellBounds;
        var allRects = new List<Rect>();
        Vector3 cellSize = lakeTm.layoutGrid != null ? lakeTm.layoutGrid.cellSize : Vector3.one;
        Vector3 lossyScale = lakeTm.transform.lossyScale;

        for (int cx = cellBounds.xMin; cx < cellBounds.xMax; cx++)
        {
            for (int cy = cellBounds.yMin; cy < cellBounds.yMax; cy++)
            {
                Vector3Int cell = new Vector3Int(cx, cy, 0);
                if (!lakeTm.HasTile(cell)) continue;

                Vector3 center = lakeTm.GetCellCenterWorld(cell);
                Sprite tileSp = lakeTm.GetSprite(cell);

                float rw, rh;
                if (tileSp != null && tileSp.bounds.size.x > 0.01f && tileSp.bounds.size.y > 0.01f)
                {
                    rw = Mathf.Max(cellSize.x, tileSp.bounds.size.x) * Mathf.Abs(lossyScale.x);
                    rh = Mathf.Max(cellSize.y, tileSp.bounds.size.y) * Mathf.Abs(lossyScale.y);
                }
                else
                {
                    rw = cellSize.x * Mathf.Abs(lossyScale.x);
                    rh = cellSize.y * Mathf.Abs(lossyScale.y);
                }

                allRects.Add(new Rect(center.x - rw * 0.5f, center.y - rh * 0.5f, rw, rh));
            }
        }

        if (allRects.Count == 0) return;

        // 3. Gom nhóm các ô nước liền kề thành từng Hồ độc lập (hỗ trợ nhiều hồ lớn khắp thế giới mở mà mỗi hồ vẫn nét căng!)
        bool[] visited = new bool[allRects.Count];
        int lakeIdx = 0;
        for (int i = 0; i < allRects.Count; i++)
        {
            if (visited[i]) continue;

            var cluster = new List<Rect>();
            var queue = new Queue<int>();
            visited[i] = true;
            queue.Enqueue(i);

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                Rect rCur = allRects[cur];
                cluster.Add(rCur);

                Rect expanded = new Rect(rCur.xMin - 4f, rCur.yMin - 4f, rCur.width + 8f, rCur.height + 8f);
                for (int j = 0; j < allRects.Count; j++)
                {
                    if (visited[j]) continue;
                    if (expanded.Overlaps(allRects[j]))
                    {
                        visited[j] = true;
                        queue.Enqueue(j);
                    }
                }
            }

            GameObject go = new GameObject($"InteractivePixelWater2D_Lake_{lakeIdx}");
            var sim = go.AddComponent<InteractivePixelWater2D>();
            sim.InitializeFromRects(lakeTm, cluster, baseSortOrder);
            lakeIdx++;
        }

        Debug.Log($"<color=#38BDF8>[PIXEL WATER 2D]</color> Đã khởi tạo {lakeIdx} hồ nước tương tác độc lập (có ngủ đông xa Camera, 60 FPS Android)!");
    }

    private static Tilemap FindLakeTilemap()
    {
        var all = FindObjectsByType<Tilemap>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == null) continue;
            string n = all[i].gameObject.name.ToLower();
            if (n == "matho" || n == "water" || n.Contains("lake"))
            {
                return all[i];
            }
        }
        return null;
    }

    void Awake()
    {
        if (!activeLakes.Contains(this)) activeLakes.Add(this);
    }

    void OnDestroy()
    {
        if (isClippingPlayer && cachedPlayerSr != null && savedPlayerOrigMat != null)
        {
            cachedPlayerSr.sharedMaterial = savedPlayerOrigMat;
        }
        if (activePlayerLake == this)
        {
            activePlayerLake = null;
            CurrentPlayerWaterDepth = 0f;
            CurrentPlayerSpeedMultiplier = 1f;
            PlayerBreath = 100f;
        }
        activeLakes.Remove(this);
        if (activeLakes.Count == 0)
        {
            if (breathBarRoot != null)
            {
                Destroy(breathBarRoot);
                breathBarRoot = null;
                breathFillTf = null;
                breathFillSr = null;
            }
            if (sharedPlayerClipMat != null)
            {
                Destroy(sharedPlayerClipMat);
                sharedPlayerClipMat = null;
            }
            savedPlayerOrigMat = null;
        }
        if (activeFrozenIceLake == this)
        {
            activeFrozenIceLake = null;
            IsPlayerOnFrozenIce = false;
        }
        if (waterTex != null) Destroy(waterTex);
        if (sandTex != null) Destroy(sandTex);
        if (sandLayerObj != null) Destroy(sandLayerObj);
        if (ankleWaterRoot != null) Destroy(ankleWaterRoot);
    }

    public void InitializeFromRects(Tilemap lakeTm, List<Rect> tileWorldRects, int baseSortOrder)
    {
        waterTilemap = lakeTm;
        if (tileWorldRects == null || tileWorldRects.Count == 0) return;

        Bounds totalWorldBounds = new Bounds();
        bool hasAnyRect = false;
        for (int i = 0; i < tileWorldRects.Count; i++)
        {
            Rect r = tileWorldRects[i];
            Bounds b = new Bounds(new Vector3(r.center.x, r.center.y, 0f), new Vector3(r.width, r.height, 1f));
            if (!hasAnyRect)
            {
                totalWorldBounds = b;
                hasAnyRect = true;
            }
            else
            {
                totalWorldBounds.Encapsulate(b);
            }
        }

        if (!hasAnyRect) return;

        worldMin = new Vector2(totalWorldBounds.min.x, totalWorldBounds.min.y);
        worldSize = new Vector2(Mathf.Max(1f, totalWorldBounds.size.x), Mathf.Max(1f, totalWorldBounds.size.y));

        // 3. Tính kích thước lưới pixel (Android tự giảm độ phân giải lưới nước 72px @ 14Hz -> giảm ~12x tải CPU/GPU!)
        int effMaxGrid = Application.isMobilePlatform ? Mathf.Min(maxGridDimension, 72) : maxGridDimension;
        int effPpu = Application.isMobilePlatform ? Mathf.Min(pixelsPerUnit, 5) : pixelsPerUnit;
        float aspect = worldSize.x / worldSize.y;
        int targetW = Mathf.Clamp(Mathf.RoundToInt(worldSize.x * effPpu), 24, effMaxGrid);
        int targetH = Mathf.Clamp(Mathf.RoundToInt(worldSize.y * effPpu), 24, effMaxGrid);
        if (targetW == effMaxGrid && aspect > 1f)
            targetH = Mathf.Clamp(Mathf.RoundToInt(effMaxGrid / aspect), 20, effMaxGrid);
        else if (targetH == effMaxGrid && aspect < 1f)
            targetW = Mathf.Clamp(Mathf.RoundToInt(effMaxGrid * aspect), 20, effMaxGrid);

        gridW = targetW;
        gridH = targetH;
        int total = gridW * gridH;

        waterMask = new bool[total];
        depthMap = new float[total];
        baseDepthColors = new Color32[total];
        wavePrev = new float[total];
        waveCur = new float[total];
        waveNext = new float[total];
        pixelBuffer = new Color32[total];

        // 4. Đánh dấu toàn bộ các pixel nằm trong hình chữ nhật hiển thị thực tế của các ô gạch trên MatHo
        for (int i = 0; i < tileWorldRects.Count; i++)
        {
            Rect r = tileWorldRects[i];
            int px0 = Mathf.Clamp(Mathf.FloorToInt((r.xMin - worldMin.x) / worldSize.x * gridW), 0, gridW - 1);
            int px1 = Mathf.Clamp(Mathf.CeilToInt((r.xMax - worldMin.x) / worldSize.x * gridW) - 1, 0, gridW - 1);
            int py0 = Mathf.Clamp(Mathf.FloorToInt((r.yMin - worldMin.y) / worldSize.y * gridH), 0, gridH - 1);
            int py1 = Mathf.Clamp(Mathf.CeilToInt((r.yMax - worldMin.y) / worldSize.y * gridH) - 1, 0, gridH - 1);

            for (int y = py0; y <= py1; y++)
            {
                int row = y * gridW;
                for (int x = px0; x <= px1; x++)
                {
                    waterMask[row + x] = true;
                }
            }
        }

        // 5. Tính độ sâu (khoảng cách tới bờ) bằng 2-pass Distance Transform cực nhanh
        ComputeShoreDepthMap();

        // 6. Tạo Texture2D Point sắc nét + SpriteRenderer phủ đúng vùng mặt hồ
        waterTex = new Texture2D(gridW, gridH, TextureFormat.RGBA32, false);
        waterTex.filterMode = FilterMode.Point;
        waterTex.wrapMode = TextureWrapMode.Clamp;

        Sprite spr = Sprite.Create(waterTex, new Rect(0, 0, gridW, gridH), new Vector2(0.5f, 0.5f), 1f);
        waterSr = gameObject.AddComponent<SpriteRenderer>();
        waterSr.sprite = spr;
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) waterSr.material = new Material(sh);
        waterSr.sortingOrder = Mathf.Max(baseSortOrder, -465);

        transform.position = new Vector3(worldMin.x + worldSize.x * 0.5f, worldMin.y + worldSize.y * 0.5f, 0f);
        transform.localScale = new Vector3(worldSize.x / gridW, worldSize.y / gridH, 1f);

        // 7. Tạo lớp Cát Đáy Hồ & Bãi Cát Ven Bờ Pixel-Art nằm ngay dưới mặt nước trong suốt!
        BuildSandyLakebed(waterSr.sortingOrder - 2, sh);

        // 8. Thả đàn thủy sản 11-frame bơi lội tự nhiên dưới làn nước trong suốt (nằm trên cát đáy, dưới mặt nước!)
        SurvivalLakeEcosystem.AttachToLake(this, worldMin, worldSize, waterSr.sortingOrder - 1);

        RenderWaterTexture();
        Debug.Log($"<color=#38BDF8>[PIXEL WATER 2D]</color> Đã kích hoạt Vật Lý Mặt Hồ Cạn + Cát Đáy Hồ ({gridW}x{gridH} px) trên vùng {worldSize.x:F1}x{worldSize.y:F1}m!");
    }

    private void BuildSandyLakebed(int sandSortingOrder, Shader unlitShader)
    {
        // Mở rộng lưới cát thêm 10px mỗi cạnh để tạo bãi cát ven bờ tự nhiên xung quanh hồ
        int pad = 10;
        int sw = gridW + pad * 2;
        int sh = gridH + pad * 2;

        // Tính khoảng cách từ mỗi pixel ngoài bờ vào mép nước gần nhất
        float[] distOut = new float[sw * sh];
        float inf = 999f;
        for (int y = 0; y < sh; y++)
        {
            for (int x = 0; x < sw; x++)
            {
                int wx = x - pad;
                int wy = y - pad;
                bool isWater = (wx >= 0 && wx < gridW && wy >= 0 && wy < gridH) && waterMask[wy * gridW + wx];
                distOut[y * sw + x] = isWater ? 0f : inf;
            }
        }

        // 2-pass Distance Transform ra ngoài bờ
        for (int y = 1; y < sh - 1; y++)
        {
            int row = y * sw;
            for (int x = 1; x < sw - 1; x++)
            {
                int idx = row + x;
                float d = distOut[idx];
                float dL = distOut[idx - 1] + 1f;
                float dD = distOut[idx - sw] + 1f;
                if (dL < d) d = dL;
                if (dD < d) d = dD;
                distOut[idx] = d;
            }
        }
        for (int y = sh - 2; y >= 1; y--)
        {
            int row = y * sw;
            for (int x = sw - 2; x >= 1; x--)
            {
                int idx = row + x;
                float d = distOut[idx];
                float dR = distOut[idx + 1] + 1f;
                float dU = distOut[idx + sw] + 1f;
                if (dR < d) d = dR;
                if (dU < d) d = dU;
                distOut[idx] = d;
            }
        }

        // 3 tông cát pixel-art chuẩn phong cách TikTok (Cát khô sáng -> Cát vàng ấm -> Cát ướt sẫm dưới đáy)
        Color drySandLight = new Color(0.84f, 0.70f, 0.50f, 1f);
        Color drySandMid   = new Color(0.73f, 0.57f, 0.39f, 1f);
        Color wetSandDark  = new Color(0.55f, 0.43f, 0.30f, 1f);
        Color pebbleCol    = new Color(0.45f, 0.37f, 0.28f, 1f);

        Color32[] sandPixels = new Color32[sw * sh];
        for (int y = 0; y < sh; y++)
        {
            int row = y * sw;
            for (int x = 0; x < sw; x++)
            {
                int idx = row + x;
                float dOut = distOut[idx];

                // Nhiễu hạt cát pixel sắc nét + viền rìa bãi cát lưa thưa tự nhiên
                float grainHash = Mathf.PerlinNoise(x * 0.75f + 13.7f, y * 0.75f + 29.3f);
                float edgeNoise = Mathf.PerlinNoise(x * 0.22f + 51.1f, y * 0.22f + 77.4f);
                float maxShorePx = 5.5f + edgeNoise * 4.5f;

                if (dOut > maxShorePx)
                {
                    sandPixels[idx] = new Color32(0, 0, 0, 0);
                    continue;
                }

                Color c;
                if (dOut <= 0.01f)
                {
                    // Cát ướt dưới đáy hồ (hơi sẫm hơn cát khô, có hạt sỏi/cát lấm tấm xuyên qua làn nước trong!)
                    int wx = x - pad;
                    int wy = y - pad;
                    float depth = depthMap[wy * gridW + wx];
                    c = Color.Lerp(drySandMid, wetSandDark, Mathf.Clamp01(depth * 1.1f + 0.25f));
                    if (grainHash > 0.68f) c = Color.Lerp(c, drySandLight, 0.28f);
                    else if (grainHash < 0.24f) c = Color.Lerp(c, pebbleCol, 0.40f);
                }
                else
                {
                    // Bãi cát ven bờ (chuyển từ cát ướt sát mép nước -> cát vàng khô -> rìa pixel lưa thưa hòa vào đất)
                    float shoreT = Mathf.Clamp01(dOut / maxShorePx);
                    c = Color.Lerp(wetSandDark, drySandLight, Mathf.Clamp01(shoreT * 1.4f));
                    if (grainHash > 0.65f) c = Color.Lerp(c, drySandLight, 0.35f);
                    else if (grainHash < 0.30f) c = Color.Lerp(c, drySandMid, 0.45f);

                    // Rìa ngoài cùng tạo hiệu ứng dither pixel lưa thưa cho ăn khớp tự nhiên vào nền đất MatDat
                    if (shoreT > 0.72f)
                    {
                        float ditherThreshold = (shoreT - 0.72f) / 0.28f;
                        if (grainHash < ditherThreshold)
                        {
                            sandPixels[idx] = new Color32(0, 0, 0, 0);
                            continue;
                        }
                    }
                }

                sandPixels[idx] = (Color32)c;
            }
        }

        sandTex = new Texture2D(sw, sh, TextureFormat.RGBA32, false);
        sandTex.filterMode = FilterMode.Point;
        sandTex.wrapMode = TextureWrapMode.Clamp;
        sandTex.SetPixels32(sandPixels);
        sandTex.Apply(false, false);

        sandLayerObj = new GameObject("LakebedSand_Layer");
        sandLayerObj.transform.position = transform.position;
        float pxWorldW = worldSize.x / gridW;
        float pxWorldH = worldSize.y / gridH;
        sandLayerObj.transform.localScale = new Vector3(pxWorldW, pxWorldH, 1f);

        var sandSr = sandLayerObj.AddComponent<SpriteRenderer>();
        sandSr.sprite = Sprite.Create(sandTex, new Rect(0, 0, sw, sh), new Vector2(0.5f, 0.5f), 1f);
        if (unlitShader != null) sandSr.material = new Material(unlitShader);
        sandSr.sortingOrder = sandSortingOrder;
    }

    private void ComputeShoreDepthMap()
    {
        float inf = 999f;
        for (int i = 0; i < waterMask.Length; i++)
        {
            depthMap[i] = waterMask[i] ? inf : 0f;
        }

        // Biên ngoài lưới cũng tính là bờ
        for (int x = 0; x < gridW; x++)
        {
            depthMap[x] = 0f;
            depthMap[(gridH - 1) * gridW + x] = 0f;
        }
        for (int y = 0; y < gridH; y++)
        {
            depthMap[y * gridW] = 0f;
            depthMap[y * gridW + (gridW - 1)] = 0f;
        }

        // Forward pass
        for (int y = 1; y < gridH - 1; y++)
        {
            int row = y * gridW;
            for (int x = 1; x < gridW - 1; x++)
            {
                int idx = row + x;
                if (!waterMask[idx]) continue;
                float d = depthMap[idx];
                float dL = depthMap[idx - 1] + 1f;
                float dD = depthMap[idx - gridW] + 1f;
                if (dL < d) d = dL;
                if (dD < d) d = dD;
                depthMap[idx] = d;
            }
        }

        // Backward pass
        float maxDepth = 1f;
        for (int y = gridH - 2; y >= 1; y--)
        {
            int row = y * gridW;
            for (int x = gridW - 2; x >= 1; x--)
            {
                int idx = row + x;
                if (!waterMask[idx]) continue;
                float d = depthMap[idx];
                float dR = depthMap[idx + 1] + 1f;
                float dU = depthMap[idx + gridW] + 1f;
                if (dR < d) d = dR;
                if (dU < d) d = dU;
                depthMap[idx] = d;
                if (d > maxDepth && d < 500f) maxDepth = d;
            }
        }

        // Chuẩn hóa độ sâu về [0..1] (0 = sát bờ nông, 1 = giữa lòng hồ sâu)
        float normScale = Mathf.Min(maxDepth, 14f);
        for (int i = 0; i < depthMap.Length; i++)
        {
            depthMap[i] = waterMask[i] ? Mathf.Clamp01(depthMap[i] / normScale) : 0f;
        }
    }

    void Update()
    {
        if (waterMask == null) return;

        // Tối ưu 60 FPS Android: Hồ nằm xa Camera/Player sẽ tạm ngủ 0% CPU!
        if (cachedPlayer != null)
        {
            Vector2 pPos = cachedPlayer.position;
            float dx = Mathf.Max(0f, Mathf.Max(worldMin.x - pPos.x, pPos.x - (worldMin.x + worldSize.x)));
            float dy = Mathf.Max(0f, Mathf.Max(worldMin.y - pPos.y, pPos.y - (worldMin.y + worldSize.y)));
            float sleepDist = Application.isMobilePlatform ? 22f : 28f;
            if (dx * dx + dy * dy > sleepDist * sleepDist)
            {
                if (ankleWaterRoot != null && ankleWaterRoot.activeSelf) ankleWaterRoot.SetActive(false);
                return;
            }
        }

        TrackPlayerInteraction();

        float freezeProg = LakeFreezeProgress;

        // Đóng băng hoàn toàn (100%): render mặt băng 1 LẦN DUY NHẤT và tắt hoàn toàn mô phỏng sóng CPU -> 0% LAG!
        if (freezeProg >= 0.995f)
        {
            if (!renderedAsFrozenIce)
            {
                renderedAsFrozenIce = true;
                lastRenderedFreezeProgress = 1f;
                RenderFrozenIceTexture();
            }
            return;
        }
        else if (renderedAsFrozenIce)
        {
            renderedAsFrozenIce = false;
            baseColorsBaked = false;
            lastRenderedFreezeProgress = freezeProg;
            RenderWaterTexture();
        }

        TrackCreaturesInteraction();

        // Chế độ Máy Yếu (Low): chỉ vẽ lại khi mặt băng lan thêm >= 4% -> 0% lag mà vẫn thấy băng đóng dần từ bờ vào giữa!
        if (!SurvivalPerformanceProfile.EnableWaterWaveSim)
        {
            if (!baseColorsBaked || Mathf.Abs(freezeProg - lastRenderedFreezeProgress) >= 0.04f)
            {
                lastRenderedFreezeProgress = freezeProg;
                RenderWaterTexture();
            }
            return;
        }

        // Chạy mô phỏng sóng ở nhịp cố định (Android 14Hz, PC 24Hz)
        float effTickRate = Application.isMobilePlatform ? Mathf.Min(simTickRate, 14f) : simTickRate;
        float step = 1f / effTickRate;
        simAccumulator += Mathf.Min(Time.deltaTime, 0.06f);
        bool didStep = false;

        int maxSubSteps = Application.isMobilePlatform ? 1 : 2;
        int steps = 0;
        while (simAccumulator >= step && steps < maxSubSteps)
        {
            simAccumulator -= step;
            StepWaveSimulation();
            didStep = true;
            steps++;
        }

        // Gợn sóng nhẹ ngẫu nhiên trên mặt hồ cho sinh động
        ambientDropTimer -= Time.deltaTime;
        if (ambientDropTimer <= 0f)
        {
            ambientDropTimer = Random.Range(0.55f, 1.35f);
            int rx = Random.Range(2, gridW - 2);
            int ry = Random.Range(2, gridH - 2);
            if (waterMask[ry * gridW + rx])
            {
                InjectRippleGrid(rx, ry, 1, 0.35f);
            }
        }

        if (didStep)
        {
            RenderWaterTexture();
        }
    }

    private void TrackPlayerInteraction()
    {
        if (cachedPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) p = pc.gameObject;
            }
            if (p != null)
            {
                cachedPlayer = p.transform;
                cachedPlayerCtrl = p.GetComponent<PlayerController>();
                cachedPlayerSr = p.GetComponent<SpriteRenderer>() ?? p.GetComponentInChildren<SpriteRenderer>();
                cachedPlayerCol = null;
                var cols = p.GetComponents<Collider2D>();
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] == null || cols[i].isTrigger) continue;
                    if (cols[i] is BoxCollider2D || cols[i] is CapsuleCollider2D)
                    {
                        cachedPlayerCol = cols[i];
                        break;
                    }
                }
                EnsureAnkleWaterFX();
            }
            if (cachedPlayer == null) return;
        }

        // Tọa độ ĐẾ GIÀY THỰC TẾ đo chuẩn 100% từ sprite idle_down.png (96x80, PPU=32, alignment=7 BottomCenter, bbox B=58 -> (80-58)/80 = 27.5% chiều cao sprite = pos.y + 0.6875m!)
        Vector2 footPos = (cachedPlayerSr != null && cachedPlayerSr.bounds.size.y > 0.1f)
            ? new Vector2(cachedPlayerSr.bounds.center.x, cachedPlayerSr.bounds.min.y + cachedPlayerSr.bounds.size.y * 0.275f)
            : new Vector2(cachedPlayer.position.x, cachedPlayer.position.y + 0.6875f);

        if (!hasLastPlayerPos)
        {
            lastPlayerPos = footPos;
            hasLastPlayerPos = true;
            return;
        }

        float movedDist = Vector2.Distance(footPos, lastPlayerPos);
        bool isDashing = cachedPlayerCtrl != null && cachedPlayerCtrl.IsDashing();
        bool nowInWater = WorldToGrid(footPos, out int gx, out int gy) && waterMask[gy * gridW + gx];
        float freezeProg = LakeFreezeProgress;
        bool onFrozenCell = nowInWater && IsCellFrozenAt(gx, gy, freezeProg);

        // Nếu đúng ô dưới chân Player đã đóng băng (lan dần từ bờ vào giữa): đi & trượt băng thoải mái!
        // Nếu đi vượt qua mép băng ra vùng giữa hồ chưa kịp đóng băng -> vẫn rơi xuống nước bơi như thật!
        if (onFrozenCell)
        {
            isPlayerInWater = false;
            UpdateAnkleWaterFX(footPos, false, 0f, movedDist, isDashing);
            activeFrozenIceLake = this;
            IsPlayerOnFrozenIce = true;
            lastPlayerPos = footPos;
            return;
        }
        else if (activeFrozenIceLake == this)
        {
            activeFrozenIceLake = null;
            IsPlayerOnFrozenIce = false;
        }

        float waterDepth = nowInWater ? depthMap[gy * gridW + gx] : 0f;
        isPlayerInWater = nowInWater;

        UpdateAnkleWaterFX(footPos, nowInWater, waterDepth, movedDist, isDashing);

        if (nowInWater)
        {
            // Khi Player di chuyển trong nước: tạo vệt sóng + vòng sóng lan tỏa liên tục
            stepSplashAccum += movedDist;
            if (isDashing && movedDist > 0.02f)
            {
                InjectRippleGrid(gx, gy, 3, dashRippleStrength);
                stepSplashAccum = 0f;
            }
            else if (stepSplashAccum >= 0.18f)
            {
                stepSplashAccum = 0f;
                InjectRippleGrid(gx, gy, 2, walkRippleStrength);
            }
            else if (movedDist < 0.01f && Random.value < 0.05f)
            {
                // Đứng yên trong nước vẫn có vòng gợn nhẹ quanh chân
                InjectRippleGrid(gx, gy, 1, 0.35f);
            }
        }

        lastPlayerPos = footPos;
    }

    private float creatureRippleTimer = 0f;

    private void TrackCreaturesInteraction()
    {
        var creatures = SurvivalCreatureAI.ActiveCreatures;
        if (creatures.Count == 0) return;

        creatureRippleTimer -= Time.deltaTime;
        if (creatureRippleTimer > 0f) return;
        creatureRippleTimer = 0.14f;

        for (int i = 0; i < creatures.Count; i++)
        {
            var c = creatures[i];
            if (c == null || !c.gameObject.activeInHierarchy || !c.IsMovingNow) continue;
            Vector2 fPos = c.FootPosition;
            if (WorldToGrid(fPos, out int gx, out int gy) && waterMask[gy * gridW + gx])
            {
                InjectRippleGrid(gx, gy, Mathf.RoundToInt(c.CreatureRippleRadius), walkRippleStrength * 0.85f);
            }
        }
    }

    private void EnsureAnkleWaterFX()
    {
        if (ankleWaterRoot != null) return;

        Shader unlit = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        Material mat = unlit != null ? new Material(unlit) : null;

        ankleWaterRoot = new GameObject("Player_ShallowWaterAnkleFX");

        // Đường sóng bọt trắng mảnh sắc nét ôm sát ngay ranh giới cắt mặt nước!
        GameObject ringObj = new GameObject("AnkleRippleLine");
        ringObj.transform.SetParent(ankleWaterRoot.transform, false);
        ringObj.transform.localPosition = Vector3.zero;
        ankleRingSr = ringObj.AddComponent<SpriteRenderer>();
        ankleRingSr.sprite = CreateSubtleAnkleRippleSprite(24, 8);
        if (mat != null) ankleRingSr.material = mat;
        ankleRingSr.color = new Color(0.92f, 0.99f, 0.98f, 0.80f);

        ankleWaterRoot.SetActive(false);
    }

    private static Material GetOrCreatePlayerClipMaterial()
    {
        if (sharedPlayerClipMat != null) return sharedPlayerClipMat;
        Shader clipSh = Resources.Load<Shader>("Shaders/SpriteWaterClip2D") ?? Shader.Find("Vaelstrider/SpriteWaterClip2D");
        if (clipSh != null)
        {
            sharedPlayerClipMat = new Material(clipSh);
        }
        return sharedPlayerClipMat;
    }

    private void UpdateAnkleWaterFX(Vector2 footPos, bool inWater, float waterDepth, float movedDist, bool isDashing)
    {
        if (ankleWaterRoot == null) return;

        if (!inWater)
        {
            if (ankleWaterRoot.activeSelf) ankleWaterRoot.SetActive(false);
            if (isClippingPlayer)
            {
                isClippingPlayer = false;
                if (cachedPlayerSr != null && savedPlayerOrigMat != null)
                    cachedPlayerSr.sharedMaterial = savedPlayerOrigMat;
            }
            if (activePlayerLake == this)
            {
                activePlayerLake = null;
                CurrentPlayerWaterDepth = 0f;
                CurrentPlayerSpeedMultiplier = 1f;
            }
            UpdateSharedBreathAndSwimming(footPos, false, movedDist);
            return;
        }

        if (!ankleWaterRoot.activeSelf) ankleWaterRoot.SetActive(true);

        activePlayerLake = this;
        CurrentPlayerWaterDepth = waterDepth;

        int playerOrder = cachedPlayerSr != null ? cachedPlayerSr.sortingOrder : 5000;

        // 3 Tầng Độ Sâu Thực Tế:
        // - Tầng 1 Nông (0.00..0.30): Ngập mắt cá (0.14..0.22m), chạy 90% tốc độ
        // - Tầng 2 Trung bình (0.30..0.65): Ngập đầu gối -> ngang hông (0.22..0.44m), lội chậm 68%
        // - Tầng 3 Sâu / Bơi (> 0.65): Ngập tới ngực/vai (0.46..0.64m), bơi chậm 46% + tốn Thanh Hơi Thở!
        float submergeH;
        if (waterDepth <= 0.30f)
        {
            float t = Mathf.Clamp01(waterDepth / 0.30f);
            submergeH = Mathf.Lerp(0.14f, 0.22f, t);
            CurrentPlayerSpeedMultiplier = 0.90f;
        }
        else if (waterDepth <= 0.65f)
        {
            float t = Mathf.Clamp01((waterDepth - 0.30f) / 0.35f);
            submergeH = Mathf.Lerp(0.22f, 0.44f, t);
            CurrentPlayerSpeedMultiplier = 0.68f;
        }
        else
        {
            float t = Mathf.Clamp01((waterDepth - 0.65f) / 0.35f);
            submergeH = Mathf.Lerp(0.46f, 0.64f, t);
            CurrentPlayerSpeedMultiplier = 0.46f;
        }

        bool isDeepSwim = waterDepth > 0.65f;
        float bob = Mathf.Sin(Time.time * (isDeepSwim ? 5.6f : 4.2f)) * (isDeepSwim ? 0.022f : 0.012f);
        float waterlineY = footPos.y + submergeH + bob;

        // Neo gốc ngay tại mực nước cắt ngang chân/đầu gối/ngực
        ankleWaterRoot.transform.position = new Vector3(footPos.x, waterlineY, 0f);

        // Cắt ẩn 100% phần cơ thể dưới waterlineY trực tiếp trên GPU (không phụ thuộc SpriteMask/Stencil của URP!)
        if (cachedPlayerSr != null)
        {
            Material clipMat = GetOrCreatePlayerClipMaterial();
            if (clipMat != null)
            {
                if (!isClippingPlayer)
                {
                    if (cachedPlayerSr.sharedMaterial != clipMat)
                        savedPlayerOrigMat = cachedPlayerSr.sharedMaterial;
                    cachedPlayerSr.sharedMaterial = clipMat;
                    isClippingPlayer = true;
                }
                clipMat.SetFloat(PropClipWorldY, waterlineY);
            }
        }

        if (ankleRingSr != null)
        {
            ankleRingSr.sortingOrder = playerOrder + 2;
            ankleRingSr.transform.localPosition = new Vector3(0f, -0.02f, 0f);
            float pulse = 1.0f + Mathf.Sin(Time.time * (movedDist > 0.01f ? 10f : 3.2f)) * (isDeepSwim ? 0.14f : (isDashing ? 0.18f : 0.06f));
            float widthBoost = isDeepSwim ? 0.96f : Mathf.Lerp(0.66f, 0.84f, Mathf.Clamp01(waterDepth / 0.65f));
            ankleRingSr.transform.localScale = new Vector3(pulse * widthBoost, pulse * (isDeepSwim ? 0.88f : 0.72f), 1f);
            Color rc = ankleRingSr.color;
            rc.a = isDeepSwim ? 0.88f : (isDashing ? 0.90f : (movedDist > 0.01f ? 0.78f : 0.58f));
            ankleRingSr.color = rc;
        }

        // Nhịp quạt tay tạo sóng nước mạnh hơn khi đang bơi vùng nước sâu!
        if (isDeepSwim)
        {
            if (cachedPlayerCtrl != null && cachedPlayerCtrl.MoveInput.sqrMagnitude > 0.02f)
            {
                swimFacingDir = cachedPlayerCtrl.MoveInput.normalized;
            }
            if (movedDist > 0.005f)
            {
                swimRippleTimer -= Time.deltaTime;
                if (swimRippleTimer <= 0f)
                {
                    swimRippleTimer = 0.24f;
                    if (WorldToGrid(footPos, out int sgx, out int sgy))
                        InjectRippleGrid(sgx, sgy, 3, walkRippleStrength * 1.35f);
                }
            }
        }

        UpdateSharedBreathAndSwimming(footPos, isDeepSwim, movedDist);
    }

    private static void EnsureSwimSpritesLoaded()
    {
        if (swimSpritesLoaded) return;
        swimSpritesLoaded = true;
        swimDownFrames  = LoadSwimStrip("Survival/Swimming/swim_down");
        swimUpFrames    = LoadSwimStrip("Survival/Swimming/swim_up");
        swimLeftFrames  = LoadSwimStrip("Survival/Swimming/swim_left");
        swimRightFrames = LoadSwimStrip("Survival/Swimming/swim_right");
    }

    private static Sprite[] LoadSwimStrip(string resPath)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return null;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        int fw = 96;
        int fh = tex.height;
        int count = Mathf.Max(1, tex.width / fw);
        Sprite[] frames = new Sprite[count];
        for (int i = 0; i < count; i++)
        {
            frames[i] = Sprite.Create(tex, new Rect(i * fw, 0, fw, fh), new Vector2(0.5f, 0f), 32f);
        }
        return frames;
    }

    void LateUpdate()
    {
        // Chỉ hồ đang chứa Player ở vùng nước sâu mới chạy animation quạt tay bơi 4 hướng (sau Animator để không bị đè frame!)
        if (activePlayerLake != this || !IsPlayerDeepSwimming || PlayerHealth.IsPlayerDead) return;
        if (cachedPlayerSr == null || Time.timeScale <= 0.001f) return;

        EnsureSwimSpritesLoaded();

        Sprite[] activeStrip;
        if (Mathf.Abs(swimFacingDir.x) > Mathf.Abs(swimFacingDir.y))
            activeStrip = swimFacingDir.x >= 0f ? swimRightFrames : swimLeftFrames;
        else
            activeStrip = swimFacingDir.y >= 0f ? swimUpFrames : swimDownFrames;

        if (activeStrip == null || activeStrip.Length == 0) return;

        bool isMoving = cachedPlayerCtrl != null && cachedPlayerCtrl.MoveInput.sqrMagnitude > 0.02f;
        float fps = isMoving ? 8.5f : 3.5f;
        swimAnimTimer += Time.deltaTime * fps;
        if (swimAnimTimer >= 1f)
        {
            swimAnimTimer -= 1f;
            swimFrameIdx = (swimFrameIdx + 1) % activeStrip.Length;
        }

        cachedPlayerSr.sprite = activeStrip[swimFrameIdx % activeStrip.Length];
        cachedPlayerSr.flipX = false;
    }

    /// <summary>
    /// Quản lý Thanh Hơi Thở / Thể Lực Bơi nổi gọn ngay trên đầu Player (chỉ chạy đúng 1 lần mỗi frame dù có nhiều hồ!).
    /// </summary>
    private void UpdateSharedBreathAndSwimming(Vector2 footPos, bool inDeepWater, float movedDist)
    {
        if (lastBreathFrame == Time.frameCount) return;
        lastBreathFrame = Time.frameCount;

        float dt = Time.deltaTime;
        if (PlayerHealth.IsPlayerDead)
        {
            PlayerBreath = 100f;
            if (breathBarRoot != null && breathBarRoot.activeSelf) breathBarRoot.SetActive(false);
            return;
        }

        bool isDeepNow = activePlayerLake != null && CurrentPlayerWaterDepth > 0.65f;
        if (isDeepNow)
        {
            float drain = movedDist > 0.005f ? 10.5f : 5.5f;
            PlayerBreath = Mathf.Max(0f, PlayerBreath - drain * dt);

            if (PlayerBreath <= 0.01f)
            {
                drownTickTimer -= dt;
                if (drownTickTimer <= 0f)
                {
                    drownTickTimer = 1.0f;
                    var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
                    if (ph != null && !ph.IsDead)
                    {
                        ph.TakeDamage(8);
                        if (cachedPlayer != null)
                        {
                            DamagePopup.CreateText(cachedPlayer.position + new Vector3(0f, 1.95f, 0f),
                                LocalizationManager.T("KIỆT SỨC! -8", "EXHAUSTED! -8"),
                                new Color(1f, 0.45f, 0.20f));
                        }
                        if (SoundManager.Instance != null) SoundManager.Instance.PlayPlayerHurt();
                    }
                }
            }
            else
            {
                drownTickTimer = 0.35f;
            }
        }
        else
        {
            PlayerBreath = Mathf.Min(100f, PlayerBreath + 28f * dt);
            drownTickTimer = 0.35f;
        }

        bool showBar = isDeepNow || PlayerBreath < 99.5f;
        if (!showBar)
        {
            if (breathBarRoot != null && breathBarRoot.activeSelf) breathBarRoot.SetActive(false);
            return;
        }

        EnsureBreathBarVisual();
        if (breathBarRoot != null && cachedPlayer != null)
        {
            if (!breathBarRoot.activeSelf) breathBarRoot.SetActive(true);
            float headY = (cachedPlayerSr != null && cachedPlayerSr.bounds.size.y > 0.1f)
                ? (cachedPlayerSr.bounds.min.y + cachedPlayerSr.bounds.size.y * 0.76f)
                : (cachedPlayer.position.y + 1.90f);
            breathBarRoot.transform.position = new Vector3(cachedPlayer.position.x, headY, 0f);

            float ratio = Mathf.Clamp01(PlayerBreath / 100f);
            if (breathFillTf != null)
            {
                breathFillTf.localScale = new Vector3(ratio, 1f, 1f);
            }
            if (breathFillSr != null)
            {
                if (ratio < 0.25f)
                {
                    float blink = 0.5f + 0.5f * Mathf.Sin(Time.time * 16f);
                    breathFillSr.color = Color.Lerp(new Color(0.95f, 0.28f, 0.22f, 1f), new Color(1f, 0.75f, 0.35f, 1f), blink);
                }
                else if (ratio < 0.48f)
                {
                    breathFillSr.color = new Color(0.98f, 0.80f, 0.18f, 1f); // Vàng sắp mỏi
                }
                else
                {
                    breathFillSr.color = new Color(0.30f, 0.88f, 0.44f, 1f); // Xanh lá Thể Lực kiểu Zelda!
                }
            }
        }
    }

    private static void EnsureBreathBarVisual()
    {
        if (breathBarRoot != null) return;
        Shader unlit = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        Material mat = unlit != null ? new Material(unlit) : null;

        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.SetPixels32(new Color32[] { Color.white, Color.white, Color.white, Color.white });
        tex.Apply(false, false);
        Sprite sqCenter = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2f);
        Sprite sqLeft = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0f, 0.5f), 2f);

        breathBarRoot = new GameObject("Player_SwimBreathBar");

        // Viền nền tối sắc nét
        GameObject bg = new GameObject("Bg");
        bg.transform.SetParent(breathBarRoot.transform, false);
        bg.transform.localScale = new Vector3(0.96f, 0.13f, 1f);
        var bgSr = bg.AddComponent<SpriteRenderer>();
        bgSr.sprite = sqCenter;
        if (mat != null) bgSr.material = mat;
        bgSr.color = new Color(0.06f, 0.10f, 0.16f, 0.90f);
        bgSr.sortingOrder = 16400;

        // Thanh fill xanh nước biển (neo cạnh trái để co dãn mượt)
        GameObject fill = new GameObject("Fill");
        fill.transform.SetParent(breathBarRoot.transform, false);
        fill.transform.localPosition = new Vector3(-0.44f, 0f, 0f);
        fill.transform.localScale = new Vector3(0.88f, 0.08f, 1f);
        GameObject fillInner = new GameObject("Inner");
        fillInner.transform.SetParent(fill.transform, false);
        fillInner.transform.localPosition = Vector3.zero;
        fillInner.transform.localScale = Vector3.one;
        breathFillTf = fillInner.transform;
        breathFillSr = fillInner.AddComponent<SpriteRenderer>();
        breathFillSr.sprite = sqLeft;
        if (mat != null) breathFillSr.material = mat;
        breathFillSr.color = new Color(0.22f, 0.78f, 0.98f, 1f);
        breathFillSr.sortingOrder = 16401;
    }

    /// <summary>
    /// Tạo tấm nước pixel-art chuyển sắc mềm (đặc hơn ở đáy giày -> trong dần lên mặt nước) tạo cảm giác chân thật sự lún dưới nước!
    /// </summary>
    private static Sprite CreateSubmergeVeilSprite(int w, int h)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        float cx = (w - 1) * 0.5f;
        for (int y = 0; y < h; y++)
        {
            float ny = y / (float)(h - 1); // 0 = đáy giày, 1 = mặt nước
            for (int x = 0; x < w; x++)
            {
                float nx = Mathf.Abs(x - cx) / (w * 0.48f);
                // Cắt nhẹ 2 góc dưới tạo dáng bo tròn tự nhiên quanh đôi giày
                float edgeMask = (ny < 0.25f) ? (nx * nx + (1f - ny * 4f) * 0.35f) : (nx * nx);
                if (edgeMask <= 1.0f)
                {
                    // Đáy đặc hơn, sát mặt nước có vệt sáng nhẹ của khúc xạ ánh sáng
                    float a = Mathf.Lerp(0.95f, 0.72f, ny);
                    float brighten = (y == h - 1) ? 1.25f : 1.0f;
                    tex.SetPixel(x, y, new Color(brighten, brighten, brighten, a));
                }
                else
                {
                    tex.SetPixel(x, y, Color.clear);
                }
            }
        }
        tex.Apply();
        // Pivot đáy giữa (0.5, 0) để co dãn chiều cao ngập từ đế giày đi lên!
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0f), 28f);
    }

    private static Sprite CreateSubtleAnkleRippleSprite(int w, int h)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        float cx = (w - 1) * 0.5f;
        float cy = (h - 1) * 0.5f;
        float rx = w * 0.45f;
        float ry = h * 0.40f;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float nx = (x - cx) / rx;
                float ny = (y - cy) / ry;
                float d = Mathf.Sqrt(nx * nx + ny * ny);

                // Chỉ vẽ đường cung sóng mảnh 1 pixel ở nửa dưới & 2 bên ôm sát cổ chân (rất tự nhiên)
                if (d >= 0.82f && d <= 1.05f && y <= h / 2 + 1)
                {
                    tex.SetPixel(x, y, Color.white);
                }
                else
                {
                    tex.SetPixel(x, y, Color.clear);
                }
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 28f);
    }

    /// <summary>
    /// API mở: Cho phép kỹ năng / chém kiếm / Boss đập đất tạo sóng mạnh trên mặt hồ!
    /// </summary>
    public static void CreateWorldSplash(Vector2 worldPos, float strength = 2.0f, int radiusPx = 3)
    {
        for (int i = 0; i < activeLakes.Count; i++)
        {
            var lake = activeLakes[i];
            if (lake != null && lake.WorldToGrid(worldPos, out int gx, out int gy))
            {
                lake.InjectRippleGrid(gx, gy, radiusPx, strength);
                break;
            }
        }
    }

    public bool IsPointInDeepWater(Vector2 worldPos)
    {
        if (waterMask == null) return false;
        if (!WorldToGrid(worldPos, out int gx, out int gy)) return false;
        // Chừa mép bờ 2 pixel để cá không bơi cạn sát bờ
        if (gx < 2 || gx >= gridW - 2 || gy < 2 || gy >= gridH - 2) return false;
        return waterMask[gy * gridW + gx] && depthMap[gy * gridW + gx] > 0.12f;
    }

    public static bool IsAnyPointInWater(Vector2 worldPos, float minDepth = 0.06f)
    {
        for (int i = 0; i < activeLakes.Count; i++)
        {
            var lake = activeLakes[i];
            if (lake == null || lake.waterMask == null) continue;
            if (worldPos.x < lake.worldMin.x || worldPos.x > lake.worldMin.x + lake.worldSize.x ||
                worldPos.y < lake.worldMin.y || worldPos.y > lake.worldMin.y + lake.worldSize.y)
                continue;
            if (lake.WorldToGrid(worldPos, out int gx, out int gy))
            {
                int idx = gy * lake.gridW + gx;
                if (lake.waterMask[idx] && lake.depthMap[idx] >= minDepth) return true;
            }
        }
        return false;
    }

    /// <summary>Kiểm tra nhanh một điểm thế giới có đang nằm trên phần mặt hồ đã đóng băng hay không (0 GC alloc).</summary>
    public static bool IsPointOnFrozenIce(Vector2 worldPos)
    {
        float freezeProg = LakeFreezeProgress;
        if (freezeProg <= 0.005f || activeLakes.Count == 0) return false;
        for (int i = 0; i < activeLakes.Count; i++)
        {
            var lake = activeLakes[i];
            if (lake == null || lake.waterMask == null) continue;
            if (lake.WorldToGrid(worldPos, out int gx, out int gy) && lake.waterMask[gy * lake.gridW + gx])
            {
                if (lake.IsCellFrozenAt(gx, gy, freezeProg)) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Kiểm tra xem Player có đang đứng gần hồ nước để thả cần câu không.
    /// Ưu tiên hướng Player đang nhìn, sau đó quét 8 hướng xung quanh để luôn tìm được điểm mặt hồ gần nhất.
    /// </summary>
    public static bool TryFindFishingTarget(Vector2 playerPos, Vector2 facingDir, out Vector2 waterPoint, out Vector2 cardinalDir)
    {
        waterPoint = Vector2.zero;
        cardinalDir = Vector2.down;
        if (activeLakes.Count == 0 || IsLakeFrozen) return false;

        Vector2 dir = facingDir.sqrMagnitude > 0.01f ? facingDir.normalized : Vector2.down;
        float[] probeDists = new float[] { 2.4f, 3.3f, 4.2f, 1.8f, 5.0f };

        // 1. Ưu tiên kiểm tra thẳng theo hướng Player đang quay mặt (bỏ qua các điểm đã đóng băng!)
        for (int d = 0; d < probeDists.Length; d++)
        {
            Vector2 p = playerPos + dir * probeDists[d];
            if (IsAnyPointInWater(p, 0.08f) && !IsPointOnFrozenIce(p))
            {
                waterPoint = p;
                cardinalDir = SnapToCardinal(dir);
                return true;
            }
        }

        // 2. Nếu Player quay lưng ra hồ nhưng vẫn đứng sát bờ -> quét 8 hướng tìm mặt nước lỏng chưa đóng băng gần nhất
        Vector2[] dirs8 = new Vector2[]
        {
            Vector2.down, Vector2.up, Vector2.left, Vector2.right,
            new Vector2(1, 1).normalized, new Vector2(-1, 1).normalized,
            new Vector2(1, -1).normalized, new Vector2(-1, -1).normalized
        };

        float bestDistSq = float.MaxValue;
        bool found = false;
        for (int i = 0; i < dirs8.Length; i++)
        {
            for (int d = 0; d < probeDists.Length; d++)
            {
                Vector2 p = playerPos + dirs8[i] * probeDists[d];
                if (IsAnyPointInWater(p, 0.08f) && !IsPointOnFrozenIce(p))
                {
                    float sq = (p - playerPos).sqrMagnitude;
                    if (sq < bestDistSq)
                    {
                        bestDistSq = sq;
                        waterPoint = p;
                        cardinalDir = SnapToCardinal(dirs8[i]);
                        found = true;
                    }
                    break;
                }
            }
        }
        return found;
    }

    private static Vector2 SnapToCardinal(Vector2 v)
    {
        if (Mathf.Abs(v.x) >= Mathf.Abs(v.y))
            return v.x >= 0f ? Vector2.right : Vector2.left;
        return v.y >= 0f ? Vector2.up : Vector2.down;
    }

    private bool WorldToGrid(Vector2 worldPos, out int gx, out int gy)
    {
        float nx = (worldPos.x - worldMin.x) / worldSize.x;
        float ny = (worldPos.y - worldMin.y) / worldSize.y;
        gx = Mathf.FloorToInt(nx * gridW);
        gy = Mathf.FloorToInt(ny * gridH);
        return gx >= 1 && gx < gridW - 1 && gy >= 1 && gy < gridH - 1;
    }

    private void InjectRippleGrid(int cx, int cy, int radius, float strength)
    {
        int r2 = radius * radius;
        for (int dy = -radius; dy <= radius; dy++)
        {
            int py = cy + dy;
            if (py <= 0 || py >= gridH - 1) continue;
            int row = py * gridW;
            for (int dx = -radius; dx <= radius; dx++)
            {
                int px = cx + dx;
                if (px <= 0 || px >= gridW - 1) continue;
                int dist2 = dx * dx + dy * dy;
                if (dist2 > r2) continue;
                int idx = row + px;
                if (!waterMask[idx]) continue;

                float falloff = 1f - Mathf.Sqrt(dist2) / (radius + 0.5f);
                waveCur[idx] = Mathf.Clamp(waveCur[idx] + strength * falloff, -3f, 3f);
            }
        }
    }

    private void StepWaveSimulation()
    {
        // Phương trình sóng 2D chuẩn: sóng lan tỏa theo vòng tròn & tự phản xạ lại từ bờ hồ!
        for (int y = 1; y < gridH - 1; y++)
        {
            int row = y * gridW;
            for (int x = 1; x < gridW - 1; x++)
            {
                int idx = row + x;
                if (!waterMask[idx])
                {
                    waveNext[idx] = 0f;
                    continue;
                }

                float center = waveCur[idx];
                float left   = waterMask[idx - 1]     ? waveCur[idx - 1]     : center;
                float right  = waterMask[idx + 1]     ? waveCur[idx + 1]     : center;
                float down   = waterMask[idx - gridW] ? waveCur[idx - gridW] : center;
                float up     = waterMask[idx + gridW] ? waveCur[idx + gridW] : center;

                float val = ((left + right + down + up) * 0.5f - wavePrev[idx]) * waveDamping;
                waveNext[idx] = Mathf.Clamp(val, -2.5f, 2.5f);
            }
        }

        // Hoán đổi buffer không cấp phát bộ nhớ mới (0 GC Allocation!)
        var temp = wavePrev;
        wavePrev = waveCur;
        waveCur = waveNext;
        waveNext = temp;
    }

    private bool baseColorsBaked = false;

    private void BakeBaseDepthColors()
    {
        if (baseColorsBaked || baseDepthColors == null) return;
        baseColorsBaked = true;
        int total = gridW * gridH;
        for (int idx = 0; idx < total; idx++)
        {
            if (!waterMask[idx])
            {
                baseDepthColors[idx] = new Color32(0, 0, 0, 0);
                continue;
            }
            float depth = depthMap[idx];
            Color baseCol = depth < 0.45f
                ? Color.Lerp(shallowColor, midColor, depth / 0.45f)
                : Color.Lerp(midColor, deepColor, (depth - 0.45f) / 0.55f);
            baseDepthColors[idx] = (Color32)baseCol;
        }
    }

    private bool IsCellFrozenAt(int gx, int gy, float freezeProg)
    {
        if (freezeProg <= 0.005f) return false;
        if (freezeProg >= 0.995f) return true;
        int idx = gy * gridW + gx;
        float jitter = (((gx * 37 ^ gy * 91) & 15) * 0.005f) - 0.0375f;
        return (depthMap[idx] + jitter) <= freezeProg;
    }

    private static Color32 ComputeIcePixel(int x, int y, float d, bool isEdgeRim)
    {
        if (isEdgeRim)
            return new Color32(236, 249, 255, 224);

        byte r = (byte)Mathf.Lerp(228f, 162f, d);
        byte g = (byte)Mathf.Lerp(244f, 218f, d);
        byte b = (byte)Mathf.Lerp(255f, 245f, d);

        int diag = (x + y * 2) % 23;
        if (diag == 0 || diag == 1)
        {
            r = (byte)Mathf.Min(255, r + 32);
            g = (byte)Mathf.Min(255, g + 26);
            b = (byte)Mathf.Min(255, b + 14);
        }
        else if (((x * 13 ^ y * 29) & 63) == 7 && d > 0.2f)
        {
            r = (byte)Mathf.Max(120, r - 22);
            g = (byte)Mathf.Max(175, g - 16);
            b = (byte)Mathf.Min(255, b + 5);
        }

        return new Color32(r, g, b, 242);
    }

    private void RenderFrozenIceTexture()
    {
        if (waterMask == null || pixelBuffer == null || waterTex == null) return;
        Color32 clear32 = new Color32(0, 0, 0, 0);
        for (int y = 0; y < gridH; y++)
        {
            int row = y * gridW;
            for (int x = 0; x < gridW; x++)
            {
                int idx = row + x;
                if (!waterMask[idx])
                {
                    pixelBuffer[idx] = clear32;
                    continue;
                }
                pixelBuffer[idx] = ComputeIcePixel(x, y, depthMap[idx], isEdgeRim: false);
            }
        }
        waterTex.SetPixels32(pixelBuffer);
        waterTex.Apply(false, false);
    }

    private void RenderWaterTexture()
    {
        if (!baseColorsBaked) BakeBaseDepthColors();

        float time = Time.time;
        int timeBucket = (int)(time * 3.5f);
        float freezeProg = LakeFreezeProgress;
        bool partialFreeze = freezeProg > 0.005f;
        lastRenderedFreezeProgress = freezeProg;
        Color32 foam32 = (Color32)foamColor;
        Color32 clear32 = new Color32(0, 0, 0, 0);

        for (int y = 0; y < gridH; y++)
        {
            int row = y * gridW;
            for (int x = 0; x < gridW; x++)
            {
                int idx = row + x;
                if (!waterMask[idx])
                {
                    pixelBuffer[idx] = clear32;
                    continue;
                }

                float depth = depthMap[idx];
                if (partialFreeze)
                {
                    float jitter = (((x * 37 ^ y * 91) & 15) * 0.005f) - 0.0375f;
                    float effDepth = depth + jitter;
                    if (effDepth <= freezeProg)
                    {
                        bool isRim = (freezeProg - effDepth) < 0.055f;
                        pixelBuffer[idx] = ComputeIcePixel(x, y, depth, isRim);
                        continue;
                    }
                }

                Color32 c = baseDepthColors[idx];
                float h = waveCur[idx];
                float foam = 0f;

                if (h > 0.08f)
                {
                    foam = (h - 0.08f) * 2.6f;
                    if (foam > 1f) foam = 1f;
                }
                else if (h < -0.18f)
                {
                    float dark = (-h - 0.18f) * 0.7f;
                    if (dark > 1f) dark = 1f;
                    float mulRG = 1f - dark * 0.35f;
                    float mulB = 1f - dark * 0.25f;
                    c.r = (byte)(c.r * mulRG);
                    c.g = (byte)(c.g * mulRG);
                    c.b = (byte)(c.b * mulB);
                }

                // Bọt sóng nhẹ sát mép bờ (không dùng PerlinNoise đắt đỏ trên Android!)
                if (depth < 0.12f)
                {
                    if (h > 0.10f || h < -0.10f || (((x * 3 + y * 5 + timeBucket) & 15) > 12))
                    {
                        if (foam < 0.55f) foam = 0.55f;
                    }
                }
                else if (depth > 0.18f)
                {
                    // Hash bit nguyên siêu nhanh thay cho Mathf.PerlinNoise (~20x nhanh hơn trên chip ARM Android!)
                    int hash = ((x * 73856093) ^ (y * 19349663) ^ (timeBucket * 83492791)) & 255;
                    if (hash > 246 && foam < 0.28f) foam = 0.28f;
                }

                if (foam > 0.01f)
                {
                    int t256 = (int)(foam * 256f);
                    int inv = 256 - t256;
                    c.r = (byte)((c.r * inv + foam32.r * t256) >> 8);
                    c.g = (byte)((c.g * inv + foam32.g * t256) >> 8);
                    c.b = (byte)((c.b * inv + foam32.b * t256) >> 8);
                    c.a = (byte)((c.a * inv + foam32.a * t256) >> 8);
                }

                pixelBuffer[idx] = c;
            }
        }

        waterTex.SetPixels32(pixelBuffer);
        waterTex.Apply(false, false);
    }
}
