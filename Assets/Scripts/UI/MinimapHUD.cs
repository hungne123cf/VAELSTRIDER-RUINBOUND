using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

/// <summary>
/// Hệ thống Minimap Radar (Bản đồ thu nhỏ) & La Bàn Dẫn Đường (Objective Compass).
/// Thiết kế chuẩn Dark Fantasy Action RPG: Radar hình tròn chống răng cưa, các điểm chấm (Blip) bo tròn phát sáng,
/// hoàn toàn không bị đè lên các nút góc trên màn hình.
/// </summary>
public class MinimapHUD : MonoBehaviour
{
    public static MinimapHUD Instance { get; private set; }

    /// <summary>
    /// Cho phép bật/tắt toàn bộ hệ thống Minimap Radar trên màn hình.
    /// Đặt true để hiển thị chuẩn Dark Fantasy Action RPG.
    /// </summary>
    public static bool EnableMinimapHUD = true;

    // --- DỮ LIỆU ĐỊA HÌNH CHIA SẺ VỚI FULLSCREEN MAP ---
    public static Sprite SharedTerrainSprite { get; private set; }
    public static Vector2 SharedTerrainOriginWorld { get; private set; }
    public static Vector2 SharedTerrainSizeWorld { get; private set; }

    [Header("Minimap Settings")]
    [SerializeField] private float radarRadius = 35f; // Bán kính quét thực tế trong game (35m)
    [SerializeField] private float mapUiRadius = 50f;  // Bán kính hiển thị trên Minimap UI rõ nét (pixel)

    [Header("UI References")]
    private RectTransform radarPanelRt;
    private Image playerIconImg;
    private RectTransform playerIconRt;
    private RectTransform compassNeedleRt;
    private Image compassNeedleImg;
    private TextMeshProUGUI compassDistanceText;
    private TextMeshProUGUI realmTitleText;
    private RectTransform blipContainer;
    private RectTransform terrainMapRt;
    private Image terrainMapImg;
    private Vector2 terrainOriginWorld;
    private float terrainPixelsPerUnit = 1.6f;

    [Header("Target Tracking")]
    private Transform playerTransform;

    // Procedural Sprites
    private static Sprite circleDiscSprite;
    private static Sprite roundDotSprite;
    private static Sprite arrowSprite;
    private static Sprite diamondSprite;

    // Blip pool for performance
    private List<Image> activeBlips = new List<Image>();
    private Queue<Image> blipPool = new Queue<Image>();

    // Teammate markers on Minimap
    private class TeammateBlipItem
    {
        public GameObject root;
        public RectTransform rt;
        public Image iconImg;
        public Outline outline;
        public TextMeshProUGUI nameTmp;
    }
    private readonly List<TeammateBlipItem> _activeTeammateBlips = new List<TeammateBlipItem>();
    private readonly Queue<TeammateBlipItem> _teammateBlipPool = new Queue<TeammateBlipItem>();

    private float updateTimer = 0f;
    private float compassSearchTimer = 0f;
    private Transform cachedPriorityTarget = null;
    private string cachedTargetLabel = "";

    void Awake()
    {
        if (!EnableMinimapHUD)
        {
            gameObject.SetActive(false);
            return;
        }

        Instance = this;
        var cg = GetComponent<CanvasGroup>();
        if (cg == null) gameObject.AddComponent<CanvasGroup>();

        EnsureProceduralSprites();
        ApplyCompactLayout();
    }

    public void ApplyCompactLayout()
    {
        var rootRt = GetComponent<RectTransform>();
        if (rootRt != null)
        {
            rootRt.anchorMin = new Vector2(1f, 1f);
            rootRt.anchorMax = new Vector2(1f, 1f);
            rootRt.pivot = new Vector2(1f, 1f);
            rootRt.sizeDelta = new Vector2(116f, 116f);
            // Đặt Minimap ngay dưới nút Cài Đặt Bánh Răng (Nút Gear ở y = -20..-112), cách mép phải 16px, không bị khuất
            rootRt.anchoredPosition = new Vector2(-16f, -126f);
        }

        var oldRealm = transform.Find("RealmTitleBadge");
        if (oldRealm != null) Destroy(oldRealm.gameObject);

        var oldDist = transform.Find("DistanceBadge");
        if (oldDist != null) Destroy(oldDist.gameObject);

        if (radarPanelRt != null)
        {
            radarPanelRt.anchoredPosition = Vector2.zero;
            radarPanelRt.sizeDelta = new Vector2(116f, 116f);
        }

        if (terrainMapRt != null)
        {
            terrainMapRt.sizeDelta = new Vector2(116f, 116f);
        }

        if (playerIconRt != null)
        {
            playerIconRt.sizeDelta = new Vector2(22f, 22f);
        }

        var ring = transform.Find("CompassRingOverlay");
        if (ring != null)
        {
            var ringRt = ring.GetComponent<RectTransform>();
            if (ringRt != null)
            {
                ringRt.anchoredPosition = Vector2.zero;
                ringRt.sizeDelta = new Vector2(116f, 116f);
            }
        }

        if (compassNeedleRt != null)
        {
            compassNeedleRt.sizeDelta = new Vector2(20f, 20f);
        }

        mapUiRadius = 50f;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        FindPlayer();
        UpdateRealmTitle();
        BuildTerrainMap();
    }

    private void UpdateRealmTitle()
    {
        if (realmTitleText == null) return;
        string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (sceneName == "Map1_Thestart")
        {
            realmTitleText.text = LocalizationManager.T("<color=#FFD700>VỰC THẲM KHỞI ĐẦU</color>", "<color=#FFD700>ABYSSAL SANCTUARY</color>");
        }
        else if (sceneName == "Map2_ValleyRuin")
        {
            realmTitleText.text = LocalizationManager.T("<color=#FFD700>THUNG LŨNG TÀN TÍCH</color>", "<color=#FFD700>VALLEY OF RUINS</color>");
        }
        else if (sceneName.Contains("Map3") || sceneName.Contains("Ancient"))
        {
            realmTitleText.text = LocalizationManager.T("<color=#FFD700>VÙNG ĐẤT LÃNG QUÊN</color>", "<color=#FFD700>FORGOTTEN REALM</color>");
        }
        else if (sceneName.Contains("Map4") || sceneName.Contains("Crimson") || sceneName.Contains("Survival"))
        {
            realmTitleText.text = LocalizationManager.T("<color=#6EE7B7>SINH TỒN KHÁM PHÁ</color>", "<color=#6EE7B7>EXPLORATION SURVIVAL</color>");
        }
        else
        {
            realmTitleText.text = LocalizationManager.T("<color=#FFD700>TÀN TÍCH RUINBOUND</color>", "<color=#FFD700>RUIN REALM</color>");
        }
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.M) || Input.GetKeyDown(KeyCode.Tab))
        {
            FullscreenMapUI.EnsureUIExists()?.ToggleMap();
        }

        if (playerTransform == null)
        {
            FindPlayer();
            if (playerTransform == null) return;
        }

        // Cập nhật hướng xoay của icon Player trên Minimap
        float playerFacing = playerTransform.localScale.x > 0 ? 1f : -1f;
        if (playerIconRt != null)
        {
            // Lật mặt avatar theo hướng di chuyển của nhân vật (trái / phải)
            playerIconRt.localScale = new Vector3(playerFacing, 1f, 1f);
        }

        // Cập nhật vị trí địa hình di chuyển mượt mà dưới tâm la bàn
        if (terrainMapRt != null)
        {
            Vector2 p = (Vector2)playerTransform.position;
            Vector2 offsetFromOrigin = p - terrainOriginWorld;
            terrainMapRt.anchoredPosition = -offsetFromOrigin * terrainPixelsPerUnit;
        }

        // Cập nhật La Bàn Dẫn Đường (Compass Needle)
        UpdateObjectiveCompass();

        // Cập nhật các chấm Blip trên Radar định kỳ mỗi 0.08s (~12 FPS) cực kỳ mượt mà không hao CPU
        updateTimer += Time.deltaTime;
        if (updateTimer >= 0.08f)
        {
            updateTimer = 0f;
            UpdateRadarBlips();
        }
    }

    public void BuildTerrainMap()
    {
        string activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (activeScene.Contains("Map4") || activeScene.Contains("Crimson") || activeScene.Contains("Survival"))
        {
            if (BuildSurvivalOpenWorldTerrainMap()) return;
        }

        int minX = int.MaxValue, maxX = int.MinValue;
        int minY = int.MaxValue, maxY = int.MinValue;

        HashSet<Vector2Int> groundCells = new HashSet<Vector2Int>();
        HashSet<Vector2Int> wallCells = new HashSet<Vector2Int>();

        // 1. Quét dữ liệu từ toàn bộ Tilemaps trong Scene
        var tilemaps = Object.FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(FindObjectsSortMode.None);
        if (tilemaps != null && tilemaps.Length > 0)
        {
            foreach (var tm in tilemaps)
            {
                if (tm == null) continue;
                string n = tm.gameObject.name.ToLower();
                bool isGround = n.Contains("ground") || n.Contains("floor") || n.Contains("grass");
                bool isWall = n.Contains("wall") || n.Contains("border") || n.Contains("cliff") || n.Contains("rock");
                if (!isGround && !isWall) continue;

                BoundsInt b = tm.cellBounds;
                Vector3 cellSize = tm.layoutGrid != null ? tm.layoutGrid.cellSize : Vector3.one;

                for (int x = b.xMin; x < b.xMax; x++)
                {
                    for (int y = b.yMin; y < b.yMax; y++)
                    {
                        Vector3Int cellPos = new Vector3Int(x, y, 0);
                        if (tm.HasTile(cellPos))
                        {
                            Vector3 worldPos = tm.CellToWorld(cellPos);
                            int wx = Mathf.FloorToInt(worldPos.x);
                            int wy = Mathf.FloorToInt(worldPos.y);

                            if (wx < minX) minX = wx;
                            if (wx > maxX) maxX = wx;
                            if (wy < minY) minY = wy;
                            if (wy > maxY) maxY = wy;

                            Vector2Int c = new Vector2Int(wx, wy);
                            if (isWall) wallCells.Add(c);
                            else groundCells.Add(c);
                        }
                    }
                }
            }
        }

        // 2. Quét dữ liệu từ SpriteRenderer sàn đấu (Đặc biệt cho Map 3 hoặc sàn ArenaFloor)
        var floorRenderers = Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None);
        if (floorRenderers != null && floorRenderers.Length > 0)
        {
            foreach (var sr in floorRenderers)
            {
                if (sr == null || !sr.gameObject.activeInHierarchy) continue;
                string sn = sr.gameObject.name.ToLower();
                bool isFloor = sn.Contains("arenafloor") || sn.Contains("floor_moss") || sn.Contains("ground_floor") || sn.Contains("bridge_") || sn.Contains("island_");
                bool isWall = sn.Contains("arenawall") || sn.Contains("wall_") || sn.Contains("rock_border");

                if (isFloor || isWall)
                {
                    Bounds sb = sr.bounds;
                    int sbMinX = Mathf.FloorToInt(sb.min.x);
                    int sbMaxX = Mathf.CeilToInt(sb.max.x);
                    int sbMinY = Mathf.FloorToInt(sb.min.y);
                    int sbMaxY = Mathf.CeilToInt(sb.max.y);

                    if (sbMinX < minX) minX = sbMinX;
                    if (sbMaxX > maxX) maxX = sbMaxX;
                    if (sbMinY < minY) minY = sbMinY;
                    if (sbMaxY > maxY) maxY = sbMaxY;

                    for (int fx = sbMinX; fx <= sbMaxX; fx++)
                    {
                        for (int fy = sbMinY; fy <= sbMaxY; fy++)
                        {
                            Vector2Int c = new Vector2Int(fx, fy);
                            if (isWall) wallCells.Add(c);
                            else groundCells.Add(c);
                        }
                    }
                }
            }
        }

        if (groundCells.Count == 0 && wallCells.Count == 0) return;

        int pad = 4;
        minX -= pad; maxX += pad;
        minY -= pad; maxY += pad;
        int widthCells = Mathf.Max(1, maxX - minX + 1);
        int heightCells = Mathf.Max(1, maxY - minY + 1);

        // Tính tỷ lệ điểm ảnh động (Dynamic PPU) để giữ tỷ lệ 1:1 chuẩn xác 1000%, không bao giờ bị méo hình
        int maxDim = Mathf.Max(widthCells, heightCells);
        int ppu = maxDim > 220 ? 1 : (maxDim > 110 ? 2 : 4);
        int texW = widthCells * ppu;
        int texH = heightCells * ppu;

        Texture2D tex = new Texture2D(texW, texH, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Point;

        Color waterColor = new Color(0.04f, 0.08f, 0.15f, 0.85f);
        Color groundColor = new Color(0.18f, 0.25f, 0.35f, 0.95f);
        Color seamColor = new Color(0.24f, 0.32f, 0.44f, 0.95f);
        Color wallColor = new Color(0.42f, 0.32f, 0.18f, 1f);

        for (int py = 0; py < texH; py++)
        {
            int cy = minY + (py / ppu);
            for (int px = 0; px < texW; px++)
            {
                int cx = minX + (px / ppu);
                Vector2Int cell = new Vector2Int(cx, cy);

                if (wallCells.Contains(cell))
                {
                    tex.SetPixel(px, py, wallColor);
                }
                else if (groundCells.Contains(cell))
                {
                    bool isSeam = (px % ppu == 0 || py % ppu == 0);
                    tex.SetPixel(px, py, isSeam ? seamColor : groundColor);
                }
                else
                {
                    tex.SetPixel(px, py, waterColor);
                }
            }
        }
        tex.Apply();

        terrainOriginWorld = new Vector2(minX, minY);
        terrainPixelsPerUnit = (mapUiRadius / radarRadius);

        Sprite terrSprite = Sprite.Create(tex, new Rect(0, 0, texW, texH), Vector2.zero);

        // Lưu dữ liệu chia sẻ với FullscreenMapUI
        SharedTerrainSprite = terrSprite;
        SharedTerrainOriginWorld = terrainOriginWorld;
        SharedTerrainSizeWorld = new Vector2(widthCells, heightCells);

        if (terrainMapImg != null)
        {
            terrainMapImg.sprite = terrSprite;
            terrainMapImg.color = Color.white;
        }
        if (terrainMapRt != null)
        {
            // PIVOT PHẢI LÀ GỐC (0, 0) ĐỂ KHỚP 1000% VỚI CÔNG THỨC TRƯỢT ĐỊA HÌNH
            terrainMapRt.pivot = Vector2.zero;
            terrainMapRt.sizeDelta = new Vector2(widthCells, heightCells) * terrainPixelsPerUnit;
        }
    }

    /// <summary>Gọi sau khi xây nhà mới, load nhà hoặc nhà bị phá sập để cập nhật ngay dấu nhà trên Minimap & Bản Đồ Toàn Cảnh.</summary>
    public static void RefreshSurvivalMinimap()
    {
        if (Instance != null && SurvivalWorldSaveManager.IsSurvivalScene())
        {
            Instance.BuildSurvivalOpenWorldTerrainMap();
        }
    }

    /// <summary>
    /// Dựng bản đồ địa hình siêu tốc (<5ms, 0 lag Android) cho thế giới mở Sinh Tồn (MatDat, MatHo, DatCao, BacThem, Cay, Da, Tuong).
    /// </summary>
    private bool BuildSurvivalOpenWorldTerrainMap()
    {
        var allTms = Object.FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(FindObjectsSortMode.None);
        UnityEngine.Tilemaps.Tilemap tmMatDat = null, tmMatHo = null, tmTuong = null;
        UnityEngine.Tilemaps.Tilemap tmDatCao1 = null, tmDatCao2 = null, tmBacThem = null;
        UnityEngine.Tilemaps.Tilemap tmCayGoc = null, tmDa = null;

        foreach (var tm in allTms)
        {
            if (tm == null) continue;
            string n = tm.gameObject.name;
            if (n.Equals("MatDat", System.StringComparison.OrdinalIgnoreCase)) tmMatDat = tm;
            else if (n.Equals("MatHo", System.StringComparison.OrdinalIgnoreCase)) tmMatHo = tm;
            else if (n.Equals("Tuong", System.StringComparison.OrdinalIgnoreCase)) tmTuong = tm;
            else if (n.Equals("DatCao_Tang1", System.StringComparison.OrdinalIgnoreCase)) tmDatCao1 = tm;
            else if (n.Equals("DatCao_Tang2", System.StringComparison.OrdinalIgnoreCase)) tmDatCao2 = tm;
            else if (n.Equals("BacThem", System.StringComparison.OrdinalIgnoreCase)) tmBacThem = tm;
            else if (n.Equals("Cay_Goc", System.StringComparison.OrdinalIgnoreCase)) tmCayGoc = tm;
            else if (n.Equals("Da", System.StringComparison.OrdinalIgnoreCase)) tmDa = tm;
        }

        if (tmMatDat == null) return false;
        tmMatDat.CompressBounds();
        BoundsInt b = tmMatDat.cellBounds;
        if (b.size.x <= 0 || b.size.y <= 0) return false;

        Vector3 wMin = tmMatDat.CellToWorld(new Vector3Int(b.xMin, b.yMin, 0));
        Vector3 wMax = tmMatDat.CellToWorld(new Vector3Int(b.xMax, b.yMax, 0));
        float worldW = Mathf.Max(1f, wMax.x - wMin.x);
        float worldH = Mathf.Max(1f, wMax.y - wMin.y);

        // Giới hạn kích thước texture tối đa 320px để vẽ cực nhanh trên Android
        int maxTexDim = 320;
        float scale = Mathf.Min(1f, maxTexDim / Mathf.Max(worldW, worldH));
        int texW = Mathf.Clamp(Mathf.RoundToInt(worldW * scale), 32, maxTexDim);
        int texH = Mathf.Clamp(Mathf.RoundToInt(worldH * scale), 32, maxTexDim);

        Color32 bgCol      = new Color32(18, 28, 36, 230);
        Color32 grassCol   = new Color32(94, 128, 54, 255);
        Color32 highCol    = new Color32(142, 178, 75, 255);
        Color32 stairCol   = new Color32(204, 184, 114, 255);
        Color32 lakeCol    = new Color32(46, 168, 186, 255);
        Color32 treeCol    = new Color32(52, 86, 34, 255);
        Color32 rockCol    = new Color32(158, 144, 114, 255);
        Color32 wallCol    = new Color32(74, 88, 106, 255);

        Color32[] pixels = new Color32[texW * texH];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = bgCol;

        // 1. Nền đất MatDat
        var groundTiles = tmMatDat.GetTilesBlock(b);
        int bw = b.size.x, bh = b.size.y;
        for (int py = 0; py < texH; py++)
        {
            int cy = Mathf.Clamp(Mathf.FloorToInt((py / (float)texH) * bh), 0, bh - 1);
            int rowT = cy * bw;
            int rowP = py * texW;
            for (int px = 0; px < texW; px++)
            {
                int cx = Mathf.Clamp(Mathf.FloorToInt((px / (float)texW) * bw), 0, bw - 1);
                if (groundTiles[rowT + cx] != null) pixels[rowP + px] = grassCol;
            }
        }

        // Helper sơn nhanh một lớp Tilemap lên buffer minimap
        System.Action<UnityEngine.Tilemaps.Tilemap, Color32, int> paintLayer = (tm, col, expandPx) =>
        {
            if (tm == null) return;
            tm.CompressBounds();
            BoundsInt lb = tm.cellBounds;
            if (lb.size.x <= 0 || lb.size.y <= 0) return;
            var tiles = tm.GetTilesBlock(lb);
            int lw = lb.size.x, lh = lb.size.y;
            for (int y = 0; y < lh; y++)
            {
                int row = y * lw;
                for (int x = 0; x < lw; x++)
                {
                    if (tiles[row + x] == null) continue;
                    Vector3 wp = tm.GetCellCenterWorld(new Vector3Int(lb.xMin + x, lb.yMin + y, 0));
                    int px = Mathf.FloorToInt(((wp.x - wMin.x) / worldW) * texW);
                    int py = Mathf.FloorToInt(((wp.y - wMin.y) / worldH) * texH);
                    for (int dy = -expandPx; dy <= expandPx; dy++)
                    {
                        int ny = py + dy;
                        if (ny < 0 || ny >= texH) continue;
                        for (int dx = -expandPx; dx <= expandPx; dx++)
                        {
                            int nx = px + dx;
                            if (nx < 0 || nx >= texW) continue;
                            pixels[ny * texW + nx] = col;
                        }
                    }
                }
            }
        };

        // 2. Sơn Mặt Hồ MatHo theo kích thước Sprite.bounds thật
        if (tmMatHo != null)
        {
            tmMatHo.CompressBounds();
            BoundsInt hb = tmMatHo.cellBounds;
            for (int cy = hb.yMin; cy < hb.yMax; cy++)
            {
                for (int cx = hb.xMin; cx < hb.xMax; cx++)
                {
                    Vector3Int cell = new Vector3Int(cx, cy, 0);
                    if (!tmMatHo.HasTile(cell)) continue;
                    Vector3 center = tmMatHo.GetCellCenterWorld(cell);
                    Sprite sp = tmMatHo.GetSprite(cell);
                    float rw = sp != null ? Mathf.Max(1f, sp.bounds.size.x) : 1f;
                    float rh = sp != null ? Mathf.Max(1f, sp.bounds.size.y) : 1f;

                    int px0 = Mathf.Clamp(Mathf.FloorToInt(((center.x - rw * 0.5f - wMin.x) / worldW) * texW), 0, texW - 1);
                    int px1 = Mathf.Clamp(Mathf.CeilToInt(((center.x + rw * 0.5f - wMin.x) / worldW) * texW), 0, texW - 1);
                    int py0 = Mathf.Clamp(Mathf.FloorToInt(((center.y - rh * 0.5f - wMin.y) / worldH) * texH), 0, texH - 1);
                    int py1 = Mathf.Clamp(Mathf.CeilToInt(((center.y + rh * 0.5f - wMin.y) / worldH) * texH), 0, texH - 1);
                    for (int py = py0; py <= py1; py++)
                        for (int px = px0; px <= px1; px++)
                            pixels[py * texW + px] = lakeCol;
                }
            }
        }

        // 3. Sơn Đồi Cao, Bậc Thềm, Cây, Đá, Tường
        paintLayer(tmDatCao1, highCol, 0);
        paintLayer(tmDatCao2, highCol, 0);
        paintLayer(tmBacThem, stairCol, 0);
        paintLayer(tmCayGoc, treeCol, 1);
        paintLayer(tmDa, rockCol, 0);
        paintLayer(tmTuong, wallCol, 0);

        // 4. Sơn tất cả các ngôi nhà đã xây (SurvivalHouseBuilder) lên Minimap & Bản Đồ Toàn Cảnh!
        if (SurvivalHouseBuilder.Instance != null)
        {
            var houses = SurvivalHouseBuilder.Instance.BuiltHouses;
            Color32 woodHouseCol  = new Color32(204, 124, 58, 255);
            Color32 stoneHouseCol = new Color32(138, 174, 214, 255);
            Color32 houseBorder   = new Color32(42, 26, 16, 255);

            for (int i = 0; i < houses.Count; i++)
            {
                var h = houses[i];
                if (h == null || !h.completed) continue;
                var hDef = SurvivalHouseBlueprints.Get((SurvivalHouseBlueprintId)h.blueprintId);
                Color32 fillCol = hDef.isStone ? stoneHouseCol : woodHouseCol;

                int px0 = Mathf.Clamp(Mathf.FloorToInt(((h.originX - wMin.x) / worldW) * texW), 0, texW - 1);
                int px1 = Mathf.Clamp(Mathf.CeilToInt(((h.originX + hDef.width - wMin.x) / worldW) * texW), 0, texW - 1);
                int py0 = Mathf.Clamp(Mathf.FloorToInt(((h.originY - wMin.y) / worldH) * texH), 0, texH - 1);
                int py1 = Mathf.Clamp(Mathf.CeilToInt(((h.originY + hDef.height - wMin.y) / worldH) * texH), 0, texH - 1);

                if (px1 - px0 < 3) { px0 = Mathf.Max(0, px0 - 1); px1 = Mathf.Min(texW - 1, px1 + 1); }
                if (py1 - py0 < 3) { py0 = Mathf.Max(0, py0 - 1); py1 = Mathf.Min(texH - 1, py1 + 1); }

                for (int py = py0; py <= py1; py++)
                {
                    for (int px = px0; px <= px1; px++)
                    {
                        bool isBorder = (px == px0 || px == px1 || py == py0 || py == py1);
                        pixels[py * texW + px] = isBorder ? houseBorder : fillCol;
                    }
                }
            }
        }

        Texture2D tex = new Texture2D(texW, texH, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Point;
        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        terrainOriginWorld = new Vector2(wMin.x, wMin.y);
        terrainPixelsPerUnit = (mapUiRadius / radarRadius);

        Sprite terrSprite = Sprite.Create(tex, new Rect(0, 0, texW, texH), Vector2.zero);
        SharedTerrainSprite = terrSprite;
        SharedTerrainOriginWorld = terrainOriginWorld;
        SharedTerrainSizeWorld = new Vector2(worldW, worldH);

        if (terrainMapImg != null)
        {
            terrainMapImg.sprite = terrSprite;
            terrainMapImg.color = Color.white;
        }
        if (terrainMapRt != null)
        {
            terrainMapRt.pivot = Vector2.zero;
            terrainMapRt.sizeDelta = new Vector2(worldW, worldH) * terrainPixelsPerUnit;
        }
        return true;
    }

    public void RebuildTerrainMap()
    {
        BuildTerrainMap();
    }

    public static Sprite GetOrBuildTerrainSprite(out Vector2 origin, out Vector2 size)
    {
        if (SharedTerrainSprite != null)
        {
            origin = SharedTerrainOriginWorld;
            size = SharedTerrainSizeWorld;
            return SharedTerrainSprite;
        }

        if (Instance != null)
        {
            Instance.BuildTerrainMap();
            origin = SharedTerrainOriginWorld;
            size = SharedTerrainSizeWorld;
            return SharedTerrainSprite;
        }

        // Quét độc lập nếu Instance chưa có
        origin = Vector2.zero;
        size = Vector2.zero;
        return null;
    }

    public static Sprite GetAvatarSpriteForHero(string heroId)
    {
        if (string.IsNullOrEmpty(heroId)) heroId = "vael";
        heroId = heroId.ToLower();

        // 1. Thử load avatar từ UI/Avatars
        Sprite av = Resources.Load<Sprite>($"UI/Avatars/Avatar_{heroId}");
        if (av == null) av = Resources.Load<Sprite>($"UI/Avatars/avatar_{heroId}");
        if (av == null)
        {
            if (heroId.Contains("titan")) av = Resources.Load<Sprite>("UI/Avatars/Avatar_TitanBerserker") ?? Resources.Load<Sprite>("UI/Avatars/avatar_titan");
            else if (heroId.Contains("azure")) av = Resources.Load<Sprite>("UI/Avatars/Avatar_AzureBlade") ?? Resources.Load<Sprite>("UI/Avatars/avatar_azure");
            else if (heroId.Contains("ronin")) av = Resources.Load<Sprite>("UI/Avatars/Avatar_GaleRonin") ?? Resources.Load<Sprite>("UI/Avatars/avatar_ronin");
            else if (heroId.Contains("dune")) av = Resources.Load<Sprite>("UI/Avatars/Avatar_DuneAssassin") ?? Resources.Load<Sprite>("UI/Avatars/avatar_dune");
            else if (heroId.Contains("mage")) av = Resources.Load<Sprite>("UI/Avatars/Avatar_CelestialMage") ?? Resources.Load<Sprite>("UI/Avatars/avatar_mage");
            else if (heroId.Contains("mech")) av = Resources.Load<Sprite>("UI/Avatars/Avatar_AbyssalMech") ?? Resources.Load<Sprite>("UI/Avatars/avatar_mech");
            else av = Resources.Load<Sprite>("UI/Avatars/Avatar_Vaelstrider") ?? Resources.Load<Sprite>("UI/Avatars/avatar_vael");
        }
        return av;
    }

    public static Sprite GetPlayerAvatarSprite()
    {
        string heroId = PlayerPrefs.GetString("SelectedHero", "vael");
        Sprite av = GetAvatarSpriteForHero(heroId);
        if (av != null) return av;

        // 2. Fallback: Lấy SpriteRenderer từ Player trong scene
        var pc = Object.FindAnyObjectByType<PlayerController>();
        if (pc != null)
        {
            var sr = pc.GetComponentInChildren<SpriteRenderer>();
            if (sr != null && sr.sprite != null) return sr.sprite;
        }

        return roundDotSprite;
    }

    private void FindPlayer()
    {
        var pc = Object.FindAnyObjectByType<PlayerController>();
        if (pc != null) playerTransform = pc.transform;
    }

    public static List<GameObject> GetAllEnemies()
    {
        HashSet<GameObject> set = new HashSet<GameObject>();
        try
        {
            var tagged = GameObject.FindGameObjectsWithTag("Enemy");
            foreach (var go in tagged)
            {
                if (go != null && go.activeInHierarchy) set.Add(go);
            }
        }
        catch { }

        // Quét toàn bộ AI components để không bao giờ bị sót quái
        var wheels = Object.FindObjectsByType<BotWheelAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var w in wheels) if (w != null && w.gameObject.activeInHierarchy) set.Add(w.gameObject);

        var golems = Object.FindObjectsByType<ValleyGolemBossAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var g in golems) if (g != null && g.gameObject.activeInHierarchy) set.Add(g.gameObject);

        var kings = Object.FindObjectsByType<SkeletonKingBossAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var k in kings) if (k != null && k.gameObject.activeInHierarchy) set.Add(k.gameObject);

        var bloods = Object.FindObjectsByType<BloodMonsterAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var b in bloods) if (b != null && b.gameObject.activeInHierarchy) set.Add(b.gameObject);

        var slimes = Object.FindObjectsByType<SlimeAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var s in slimes) if (s != null && s.gameObject.activeInHierarchy) set.Add(s.gameObject);

        var skeletons = Object.FindObjectsByType<SkeletonAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var sk in skeletons) if (sk != null && sk.gameObject.activeInHierarchy) set.Add(sk.gameObject);

        var goblins = Object.FindObjectsByType<GoblinAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var gb in goblins) if (gb != null && gb.gameObject.activeInHierarchy) set.Add(gb.gameObject);

        var beasts = Object.FindObjectsByType<ValleyBeastAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var vb in beasts) if (vb != null && vb.gameObject.activeInHierarchy) set.Add(vb.gameObject);

        var spitters = Object.FindObjectsByType<ValleySpitterAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var vs in spitters) if (vs != null && vs.gameObject.activeInHierarchy) set.Add(vs.gameObject);

        var cocoons = Object.FindObjectsByType<BoneEggCocoon>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var c in cocoons) if (c != null && c.gameObject.activeInHierarchy) set.Add(c.gameObject);

        var eggs = Object.FindObjectsByType<BoneEggObstacle>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var e in eggs) if (e != null && e.gameObject.activeInHierarchy) set.Add(e.gameObject);

        return new List<GameObject>(set);
    }

    private void UpdateObjectiveCompass()
    {
        // Throttle việc tìm mục tiêu trong Scene mỗi 0.25s để tối ưu FPS hoàn hảo trên Mobile
        compassSearchTimer += Time.deltaTime;
        if (compassSearchTimer >= 0.25f || (cachedPriorityTarget == null && compassSearchTimer >= 0.1f))
        {
            compassSearchTimer = 0f;
            RefreshPriorityTarget();
        }

        // Cập nhật hướng mũi kim La Bàn và cự ly theo cachedPriorityTarget
        if (cachedPriorityTarget != null && cachedPriorityTarget.gameObject.activeInHierarchy)
        {
            Vector2 dir = (cachedPriorityTarget.position - playerTransform.position);
            float dist = dir.magnitude;
            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

            if (compassNeedleRt != null)
            {
                compassNeedleRt.gameObject.SetActive(true);
                compassNeedleRt.localRotation = Quaternion.Euler(0f, 0f, angle - 90f);
                compassNeedleRt.anchoredPosition = dir.normalized * (mapUiRadius + 2f);
            }

            if (compassDistanceText != null)
            {
                compassDistanceText.gameObject.SetActive(true);
                compassDistanceText.text = $"<color=#FFD700>{cachedTargetLabel}</color> <b>{(int)dist}m</b>";
            }
        }
        else
        {
            cachedPriorityTarget = null;
            if (compassNeedleRt != null) compassNeedleRt.gameObject.SetActive(false);
            if (compassDistanceText != null)
            {
                compassDistanceText.text = $"<color=#2ED573>{LocalizationManager.T("AN TOÀN", "SECURE")}</color>";
            }
        }
    }

    private void RefreshPriorityTarget()
    {
        Transform priorityTarget = null;
        string targetLabel = "";

        // Ưu tiên 1: Boss đang còn sống
        var bossKing = Object.FindAnyObjectByType<SkeletonKingBossAI>();
        if (bossKing != null && bossKing.gameObject.activeInHierarchy)
        {
            priorityTarget = bossKing.transform;
            targetLabel = LocalizationManager.T("CHÚA TỂ NHỆN", "SPIDER LORD");
        }
        if (priorityTarget == null)
        {
            var doppel = GameObject.Find("ShadowDoppelgangerBoss");
            if (doppel != null && doppel.activeInHierarchy)
            {
                priorityTarget = doppel.transform;
                targetLabel = LocalizationManager.T("BÓNG MA BẢN NGÃ", "SHADOW DOPPELGANGER");
            }
        }
        if (priorityTarget == null)
        {
            var cocoon = Object.FindAnyObjectByType<BoneEggCocoon>();
            if (cocoon != null && cocoon.gameObject.activeInHierarchy)
            {
                priorityTarget = cocoon.transform;
                targetLabel = LocalizationManager.T("TRỨNG KÉN PHONG ẤN", "BONE COCOON");
            }
        }
        if (priorityTarget == null)
        {
            var bossGolem = Object.FindAnyObjectByType<ValleyGolemBossAI>();
            if (bossGolem != null && bossGolem.gameObject.activeInHierarchy)
            {
                priorityTarget = bossGolem.transform;
                targetLabel = LocalizationManager.T("CỰ THẠCH HỘ VỆ", "VALLEY GOLEM");
            }
        }
        if (priorityTarget == null)
        {
            var bossBlood = Object.FindAnyObjectByType<BloodMonsterAI>();
            if (bossBlood != null && bossBlood.gameObject.activeInHierarchy && bossBlood.isBoss)
            {
                priorityTarget = bossBlood.transform;
                targetLabel = LocalizationManager.T("HUYẾT QUÁI CỔ", "BLOOD FIEND");
            }
        }
        if (priorityTarget == null)
        {
            var bossWheel = Object.FindAnyObjectByType<BotWheelAI>();
            if (bossWheel != null && bossWheel.gameObject.activeInHierarchy && (bossWheel.name.Contains("Boss") || bossWheel.name.Contains("Titan")))
            {
                priorityTarget = bossWheel.transform;
                targetLabel = LocalizationManager.T("CỰ BÁNH XE TITAN", "TITAN WHEEL");
            }
        }

        // Ưu tiên 1b: Kẻ thù trong phòng chiến đấu chưa dọn sạch
        if (priorityTarget == null)
        {
            var enemies = GetAllEnemies();
            float nearestDist = float.MaxValue;
            foreach (var e in enemies)
            {
                if (e == null || !e.activeInHierarchy) continue;
                float d = Vector2.Distance(playerTransform.position, e.transform.position);
                if (d < nearestDist)
                {
                    nearestDist = d;
                    priorityTarget = e.transform;
                    targetLabel = LocalizationManager.T("KẺ THÙ", "ENEMY");
                }
            }
        }

        // Ưu tiên 2: Cổng Dịch Chuyển (Portal)
        if (priorityTarget == null)
        {
            var portal = Object.FindAnyObjectByType<RuinPortal>();
            if (portal != null && portal.gameObject.activeInHierarchy)
            {
                priorityTarget = portal.transform;
                targetLabel = LocalizationManager.T("CỔNG TÀN TÍCH", "RUIN PORTAL");
            }
        }

        // Ưu tiên 3: Trụ Nâng Cấp (Ancient Shrine)
        if (priorityTarget == null)
        {
            var shrine = Object.FindAnyObjectByType<AncientShrine>();
            if (shrine != null && shrine.gameObject.activeInHierarchy)
            {
                priorityTarget = shrine.transform;
                targetLabel = LocalizationManager.T("ĐÀI THẦN BÍ", "SHRINE");
            }
        }

        // Ưu tiên 4: Rương Kho Báu chưa mở
        if (priorityTarget == null)
        {
            var chests = Object.FindObjectsByType<TreasureChest>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            float nearestChestDist = float.MaxValue;
            foreach (var ch in chests)
            {
                if (ch == null || !ch.gameObject.activeInHierarchy || ch.IsOpened) continue;
                float cd = Vector2.Distance(playerTransform.position, ch.transform.position);
                if (cd < nearestChestDist)
                {
                    nearestChestDist = cd;
                    priorityTarget = ch.transform;
                    targetLabel = LocalizationManager.T("RƯƠNG BÁU", "CHEST");
                }
            }
        }

        cachedPriorityTarget = priorityTarget;
        cachedTargetLabel = targetLabel;
    }

    private void UpdateRadarBlips()
    {
        for (int i = 0; i < activeBlips.Count; i++)
        {
            activeBlips[i].gameObject.SetActive(false);
            blipPool.Enqueue(activeBlips[i]);
        }
        activeBlips.Clear();

        for (int i = 0; i < _activeTeammateBlips.Count; i++)
        {
            _activeTeammateBlips[i].root.SetActive(false);
            _teammateBlipPool.Enqueue(_activeTeammateBlips[i]);
        }
        _activeTeammateBlips.Clear();

        Vector3 playerPos = playerTransform.position;

        // 0. Quét Đồng Đội Co-op (Avatar Chân Dung, Viền Ngọc Bích, Hướng Quay Mặt & Tên Đồng Minh)
        bool isCoopMatch = PvPMatchManager.IsCoopModeActive || (PvPNetworkManager.Instance != null && PvPNetworkManager.Instance.IsRunning && !PvPMatchManager.IsPvPModeActive);
        if (isCoopMatch)
        {
            var teammates = Object.FindObjectsByType<PvPRemoteOpponent>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var tm in teammates)
            {
                if (tm == null || !tm.gameObject.activeInHierarchy) continue;
                Vector2 offset = (Vector2)(tm.transform.position - playerPos);
                float dist = offset.magnitude;
                Vector2 uiPos = (offset / radarRadius) * mapUiRadius;
                if (dist > radarRadius)
                {
                    uiPos = offset.normalized * mapUiRadius;
                }

                float facing = tm.transform.localScale.x >= 0 ? 1f : -1f;
                Sprite tmSpr = GetAvatarSpriteForHero(tm.OpponentHeroId) ?? GetPlayerAvatarSprite();
                SpawnTeammateBlip(uiPos, tmSpr, facing, tm.OpponentName);
            }
        }

        // 0b. Quét NPC Nông Dân Sinh Tồn (Avatar Chân Dung, Viền Ngọc Bích, Hướng Quay Mặt giống hệt Player!)
        if (SurvivalFarmerNPC.Instance != null && SurvivalFarmerNPC.Instance.IsNpcActiveInWorld)
        {
            Vector2 offset = (Vector2)(SurvivalFarmerNPC.Instance.NpcWorldPos - playerPos);
            float dist = offset.magnitude;
            Vector2 uiPos = (offset / radarRadius) * mapUiRadius;
            if (dist > radarRadius)
            {
                uiPos = offset.normalized * mapUiRadius;
            }
            Sprite npcSpr = SurvivalFarmerNPC.GetFarmerAvatarSprite();
            if (npcSpr != null)
            {
                SpawnTeammateBlip(uiPos, npcSpr, SurvivalFarmerNPC.Instance.NpcFacingSign, LocalizationManager.T("LINA", "LINA"));
            }
        }

        // 1. Quét Kẻ Thù Toàn Diện (Red Circle / Diamond Blips)
        var enemyObjects = GetAllEnemies();
        foreach (var enemy in enemyObjects)
        {
            if (enemy == null || !enemy.activeInHierarchy) continue;
            Vector2 offset = (enemy.transform.position - playerPos);
            float dist = offset.magnitude;
            if (dist > radarRadius) continue;

            bool isBoss = enemy.name.Contains("Boss") || enemy.name.Contains("King") || enemy.name.Contains("Golem") || enemy.name.Contains("Cocoon") || enemy.name.Contains("Titan");
            Color blipColor = isBoss ? new Color(1f, 0.15f, 0.25f, 1f) : new Color(1f, 0.30f, 0.30f, 0.95f);
            Vector2 blipSize = isBoss ? new Vector2(15f, 15f) : new Vector2(9f, 9f);
            Sprite blipSprite = isBoss ? diamondSprite : roundDotSprite;

            Vector2 uiPos = (offset / radarRadius) * mapUiRadius;
            SpawnBlip(uiPos, blipColor, blipSize, blipSprite);
        }

        // 2. Quét Cổng Dịch Chuyển (Cyan Diamond Blip)
        var portals = Object.FindObjectsByType<RuinPortal>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var p in portals)
        {
            if (p == null) continue;
            Vector2 offset = (p.transform.position - playerPos);
            if (offset.magnitude > radarRadius) continue;

            Vector2 uiPos = (offset / radarRadius) * mapUiRadius;
            SpawnBlip(uiPos, new Color(0.1f, 0.9f, 1f, 1f), new Vector2(12f, 12f), diamondSprite);
        }

        // 3. Quét Trụ Nâng Cấp (Golden Star/Diamond Blip)
        var shrines = Object.FindObjectsByType<AncientShrine>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var s in shrines)
        {
            if (s == null) continue;
            Vector2 offset = (s.transform.position - playerPos);
            if (offset.magnitude > radarRadius) continue;

            Vector2 uiPos = (offset / radarRadius) * mapUiRadius;
            SpawnBlip(uiPos, new Color(1f, 0.85f, 0.2f, 1f), new Vector2(12f, 12f), diamondSprite);
        }

        // 4. Quét Hòm Báu (Yellow Rounded Dot Blip)
        var chests = Object.FindObjectsByType<TreasureChest>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var ch in chests)
        {
            if (ch == null) continue;
            Vector2 offset = (ch.transform.position - playerPos);
            if (offset.magnitude > radarRadius) continue;

            Vector2 uiPos = (offset / radarRadius) * mapUiRadius;
            SpawnBlip(uiPos, new Color(1f, 0.7f, 0.1f, 1f), new Vector2(10f, 10f), roundDotSprite);
        }
    }

    private void SpawnBlip(Vector2 localPos, Color color, Vector2 size, Sprite spr)
    {
        // Giới hạn các blip nằm trong hình tròn radar
        if (localPos.magnitude > mapUiRadius)
        {
            localPos = localPos.normalized * mapUiRadius;
        }

        Image blipImg;
        if (blipPool.Count > 0)
        {
            blipImg = blipPool.Dequeue();
            blipImg.gameObject.SetActive(true);
        }
        else
        {
            GameObject bObj = new GameObject("Blip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            bObj.layer = 5;
            bObj.transform.SetParent(blipContainer, false);
            blipImg = bObj.GetComponent<Image>();
        }

        RectTransform rt = blipImg.GetComponent<RectTransform>();
        rt.anchoredPosition = localPos;
        rt.sizeDelta = size;
        blipImg.sprite = spr;
        blipImg.color = color;

        activeBlips.Add(blipImg);
    }

    private void SpawnTeammateBlip(Vector2 localPos, Sprite spr, float facingX, string tmName)
    {
        TeammateBlipItem item;
        if (_teammateBlipPool.Count > 0)
        {
            item = _teammateBlipPool.Dequeue();
            item.root.SetActive(true);
        }
        else
        {
            GameObject go = new GameObject("TeammateBlip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.layer = 5;
            go.transform.SetParent(blipContainer, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(24f, 24f);

            var img = go.GetComponent<Image>();
            img.preserveAspect = true;
            img.raycastTarget = false;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0.20f, 0.95f, 1f, 0.95f); // Viền ngọc bích phát sáng
            outline.effectDistance = new Vector2(1.5f, 1.5f);

            GameObject txtObj = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            txtObj.layer = 5;
            txtObj.transform.SetParent(go.transform, false);
            var tRt = txtObj.GetComponent<RectTransform>();
            tRt.anchoredPosition = new Vector2(0f, 16f);
            tRt.sizeDelta = new Vector2(80f, 14f);

            var tmp = txtObj.GetComponent<TextMeshProUGUI>();
            tmp.fontSize = 9f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(0.40f, 0.95f, 1f, 1f);
            tmp.raycastTarget = false;
            SoulslikeHUDStyler.SetSafeOutline(tmp, 0.25f, Color.black);

            item = new TeammateBlipItem
            {
                root = go,
                rt = rt,
                iconImg = img,
                outline = outline,
                nameTmp = tmp
            };
        }

        item.rt.anchoredPosition = localPos;
        item.rt.localScale = new Vector3(facingX, 1f, 1f);
        if (item.nameTmp != null)
        {
            item.nameTmp.transform.localScale = new Vector3(facingX, 1f, 1f); // Giữ chữ không bị lật
            item.nameTmp.text = !string.IsNullOrEmpty(tmName) ? tmName : "ĐỒNG ĐỘI";
        }
        item.iconImg.sprite = spr;
        item.iconImg.color = Color.white;

        _activeTeammateBlips.Add(item);
    }

    private static void EnsureProceduralSprites()
    {
        if (circleDiscSprite != null) return;

        // 1. Tối giản hóa Radar Disc: BỎ HOÀN TOÀN KHUNG VIỀN VÀNG DÀY (Border/Frame) theo yêu cầu.
        // Tạo mặt kính tròn đen mờ tối giản, viền chống răng cưa siêu mượt (Clean Borderless Dark Glass)
        int size = 256;
        Texture2D texDisc = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texDisc.wrapMode = TextureWrapMode.Clamp;
        texDisc.filterMode = FilterMode.Bilinear;

        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float rOuter = 125f;
        Color obsidianGlass = new Color(0.03f, 0.05f, 0.08f, 0.78f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), center);
                if (dist > rOuter)
                {
                    texDisc.SetPixel(x, y, Color.clear);
                    continue;
                }

                // Viền ngoài bo tròn chống răng cưa mượt mà (không còn khung viền kim loại vàng)
                float edgeAlpha = Mathf.Clamp01((rOuter - dist) * 2.0f);
                Color c = new Color(obsidianGlass.r, obsidianGlass.g, obsidianGlass.b, obsidianGlass.a * edgeAlpha);

                // Đường chỉ tâm mờ nhẹ
                if ((Mathf.Abs(x - center.x) < 0.6f || Mathf.Abs(y - center.y) < 0.6f) && dist > 8f && dist < rOuter - 6f)
                {
                    c = Color.Lerp(c, new Color(0.28f, 0.42f, 0.60f, 0.30f), 0.35f);
                }

                texDisc.SetPixel(x, y, c);
            }
        }
        texDisc.Apply();
        circleDiscSprite = Sprite.Create(texDisc, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));

        // 2. Round Dot Sprite (32x32)
        Texture2D texDot = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        Vector2 cDot = new Vector2(15.5f, 15.5f);
        float rDot = 14f;
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), cDot);
                if (d > rDot)
                {
                    texDot.SetPixel(x, y, Color.clear);
                }
                else
                {
                    float a = Mathf.Clamp01((rDot - d) * 2.5f);
                    texDot.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
        }
        texDot.Apply();
        roundDotSprite = Sprite.Create(texDot, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));

        // 3. Arrow Sprite (32x32) - KIM LA BÀN DARK FANTASY CHỈ THẲNG LÊN TRÊN (+Y) CHUẨN XÁC 1000%
        int arrowSize = 32;
        Texture2D texArrow = new Texture2D(arrowSize, arrowSize, TextureFormat.RGBA32, false);
        texArrow.wrapMode = TextureWrapMode.Clamp;
        texArrow.filterMode = FilterMode.Bilinear;

        for (int y = 0; y < arrowSize; y++)
        {
            for (int x = 0; x < arrowSize; x++)
            {
                texArrow.SetPixel(x, y, Color.clear);
            }
        }

        float tipX = 15.5f;
        float tipY = 29.5f;   // Đỉnh nhọn trên cùng (+Y)
        float leftX = 4.5f;
        float rightX = 26.5f;
        float baseY = 5.5f;   // Hai cánh đáy
        float notchY = 12.0f; // Điểm lõm đáy hình chữ V

        Color arrowGoldLight = new Color(1.0f, 0.94f, 0.55f, 1f);
        Color arrowGoldDark  = new Color(0.85f, 0.65f, 0.15f, 1f);
        Color arrowOutline   = new Color(0.12f, 0.08f, 0.02f, 1f);
        Color arrowSpine     = new Color(1.0f, 1.0f, 0.95f, 1f);

        for (int y = 5; y <= 30; y++)
        {
            float fy = y + 0.5f;
            float tHeight = Mathf.Clamp01((tipY - fy) / (tipY - baseY));
            float halfWidthOuter = tHeight * (rightX - tipX);

            float halfWidthInner = 0f;
            if (fy < notchY)
            {
                float tNotch = (notchY - fy) / (notchY - baseY);
                halfWidthInner = tNotch * (rightX - tipX);
            }

            for (int x = 0; x < arrowSize; x++)
            {
                float fx = x + 0.5f;
                float distFromCenter = Mathf.Abs(fx - tipX);

                if (distFromCenter <= halfWidthOuter && distFromCenter >= halfWidthInner)
                {
                    bool isEdge = (halfWidthOuter - distFromCenter < 1.1f) || 
                                  (fy < notchY && distFromCenter - halfWidthInner < 1.1f) ||
                                  (y <= 6);
                    if (isEdge)
                    {
                        texArrow.SetPixel(x, y, arrowOutline);
                    }
                    else if (distFromCenter < 0.9f)
                    {
                        texArrow.SetPixel(x, y, arrowSpine);
                    }
                    else if (fx < tipX)
                    {
                        texArrow.SetPixel(x, y, arrowGoldLight);
                    }
                    else
                    {
                        texArrow.SetPixel(x, y, arrowGoldDark);
                    }
                }
            }
        }
        texArrow.Apply();
        arrowSprite = Sprite.Create(texArrow, new Rect(0, 0, arrowSize, arrowSize), new Vector2(0.5f, 0.5f));

        // 4. Diamond Sprite (32x32)
        Texture2D texDia = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                float dx = Mathf.Abs(x - 15.5f) / 14f;
                float dy = Mathf.Abs(y - 15.5f) / 14f;
                if (dx + dy <= 1f)
                {
                    texDia.SetPixel(x, y, Color.white);
                }
                else
                {
                    texDia.SetPixel(x, y, Color.clear);
                }
            }
        }
        texDia.Apply();
        diamondSprite = Sprite.Create(texDia, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));
    }

    public static MinimapHUD EnsureUIExists()
    {
        if (!EnableMinimapHUD)
        {
            if (Instance != null && Instance.gameObject != null)
            {
                Instance.gameObject.SetActive(false);
            }
            var allMinimaps = Object.FindObjectsByType<MinimapHUD>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var m in allMinimaps)
            {
                if (m != null && m.gameObject != null) m.gameObject.SetActive(false);
            }
            var allCanvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var c in allCanvases)
            {
                if (c == null) continue;
                Transform ex = c.transform.Find("Minimap_Compass_HUD");
                if (ex != null) ex.gameObject.SetActive(false);
            }
            return null;
        }

        EnsureProceduralSprites();

        if (Instance != null)
        {
            Instance.gameObject.SetActive(true);
            Instance.ApplyCompactLayout();
            return Instance;
        }

        Canvas canvas = GameAutoBootstrap.GetMainGameplayCanvas();
        if (canvas == null) canvas = Object.FindAnyObjectByType<Canvas>();
        if (canvas == null) return null;

        Transform existing = canvas.transform.Find("Minimap_Compass_HUD");
        if (existing != null)
        {
            var oldRealm = existing.Find("RealmTitleBadge");
            if (oldRealm != null) Object.Destroy(oldRealm.gameObject);

            var oldDist = existing.Find("DistanceBadge");
            if (oldDist != null) Object.Destroy(oldDist.gameObject);

            Instance = existing.GetComponent<MinimapHUD>();
            if (Instance != null)
            {
                Instance.gameObject.SetActive(true);
                Instance.ApplyCompactLayout();
                return Instance;
            }
        }

        // 1. Root Container (Nằm ngay dưới nút Cài Đặt Settings Gear tại góc trên bên phải)
        GameObject rootObj = new GameObject("Minimap_Compass_HUD", typeof(RectTransform), typeof(CanvasRenderer));
        rootObj.layer = 5;
        rootObj.transform.SetParent(canvas.transform, false);

        RectTransform rootRt = rootObj.GetComponent<RectTransform>();
        rootRt.anchorMin = new Vector2(1f, 1f);
        rootRt.anchorMax = new Vector2(1f, 1f);
        rootRt.pivot = new Vector2(1f, 1f);
        rootRt.anchoredPosition = new Vector2(-16f, -126f); // Dưới nút Gear bánh răng (y = -20..-112), cách mép phải 16px, tuyệt đối không bị khuất
        rootRt.sizeDelta = new Vector2(116f, 116f);

        // BỎ 1.1 Badge Tên Vùng Đất ("VỰC THẲM KHỞI ĐẦU") theo yêu cầu người dùng

        // 2. Radar Background Disc (Kích thước rõ nét 116x116 px, BỎ KHUNG VIỀN VÀNG theo yêu cầu người dùng)
        GameObject radarBg = new GameObject("RadarDisc", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Mask), typeof(Button));
        radarBg.layer = 5;
        radarBg.transform.SetParent(rootObj.transform, false);

        RectTransform rRt = radarBg.GetComponent<RectTransform>();
        rRt.anchoredPosition = Vector2.zero;
        rRt.sizeDelta = new Vector2(116f, 116f);

        Image rImg = radarBg.GetComponent<Image>();
        rImg.sprite = circleDiscSprite;
        rImg.color = Color.white;

        Mask rMask = radarBg.GetComponent<Mask>();
        rMask.showMaskGraphic = true;

        Button rBtn = radarBg.GetComponent<Button>();
        rBtn.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = rBtn.colors;
        colors.highlightedColor = new Color(1.2f, 1.2f, 1.2f, 1f);
        colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        rBtn.colors = colors;
        rBtn.onClick.AddListener(() =>
        {
            FullscreenMapUI.EnsureUIExists()?.ToggleMap();
        });

        // 2.1 Layer Chiếu Địa Hình Thực Tế (Terrain Map Projection Layer)
        GameObject terrObj = new GameObject("TerrainMapProjection", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        terrObj.layer = 5;
        terrObj.transform.SetParent(radarBg.transform, false);
        terrObj.transform.SetAsFirstSibling();
        RectTransform tRt = terrObj.GetComponent<RectTransform>();
        tRt.anchorMin = new Vector2(0.5f, 0.5f);
        tRt.anchorMax = new Vector2(0.5f, 0.5f);
        tRt.pivot = Vector2.zero; // Pivot gốc (0, 0) để trượt địa hình chuẩn xác 1000%
        tRt.anchoredPosition = Vector2.zero;
        tRt.sizeDelta = new Vector2(116f, 116f);
        Image tImg = terrObj.GetComponent<Image>();
        tImg.raycastTarget = false;

        // 2.2 Container các chấm Blip
        GameObject bContainer = new GameObject("BlipContainer", typeof(RectTransform));
        bContainer.layer = 5;
        bContainer.transform.SetParent(radarBg.transform, false);
        RectTransform bRt = bContainer.GetComponent<RectTransform>();
        bRt.anchorMin = Vector2.zero;
        bRt.anchorMax = Vector2.one;
        bRt.sizeDelta = Vector2.zero;

        // 2.3 Player Center Icon: AVATAR CHÂN DUNG PLAYER (22x22 px rõ ràng)
        GameObject pIconObj = new GameObject("PlayerIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        pIconObj.layer = 5;
        pIconObj.transform.SetParent(radarBg.transform, false);
        RectTransform pRt = pIconObj.GetComponent<RectTransform>();
        pRt.sizeDelta = new Vector2(22f, 22f);
        pRt.anchoredPosition = Vector2.zero;

        var pImg = pIconObj.GetComponent<Image>();
        pImg.sprite = GetPlayerAvatarSprite();
        pImg.color = Color.white;
        pImg.preserveAspect = true;
        pImg.raycastTarget = false;

        // Viền vàng kim hào quang bao quanh Avatar Player
        var pOutline = pIconObj.AddComponent<Outline>();
        pOutline.effectColor = new Color(1f, 0.85f, 0.35f, 0.95f);
        pOutline.effectDistance = new Vector2(1f, 1f);

        // 2.4 Compass Ring Overlay (Nằm ngoài Mask của radarBg để kim la bàn không bao giờ bị cắt xén)
        GameObject compassRingObj = new GameObject("CompassRingOverlay", typeof(RectTransform));
        compassRingObj.layer = 5;
        compassRingObj.transform.SetParent(rootObj.transform, false);
        RectTransform crRt = compassRingObj.GetComponent<RectTransform>();
        crRt.anchoredPosition = Vector2.zero;
        crRt.sizeDelta = new Vector2(116f, 116f);

        // La Bàn Dẫn Đường: Needle Pointer chạy quanh viền hình tròn
        GameObject needleObj = new GameObject("CompassNeedle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        needleObj.layer = 5;
        needleObj.transform.SetParent(compassRingObj.transform, false);
        RectTransform nRt = needleObj.GetComponent<RectTransform>();
        nRt.sizeDelta = new Vector2(20f, 20f);
        nRt.anchoredPosition = Vector2.zero;

        var nImg = needleObj.GetComponent<Image>();
        nImg.sprite = arrowSprite;
        nImg.color = Color.white;
        nImg.raycastTarget = false;

        // BỎ 3. Label Khoảng Cách Mục Tiêu Dưới Radar ("CỔNG TÀN TÍCH 9M") theo yêu cầu người dùng

        // Khởi tạo Component
        var comp = rootObj.AddComponent<MinimapHUD>();
        comp.radarPanelRt = rRt;
        comp.playerIconRt = pRt;
        comp.playerIconImg = pImg;
        comp.compassNeedleRt = nRt;
        comp.compassNeedleImg = nImg;
        comp.compassDistanceText = null;
        comp.realmTitleText = null;
        comp.blipContainer = bRt;
        comp.terrainMapRt = tRt;
        comp.terrainMapImg = tImg;

        Instance = comp;
        return comp;
    }
}
