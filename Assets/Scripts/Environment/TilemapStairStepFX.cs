using UnityEngine;
using UnityEngine.Tilemaps;
using System.Collections.Generic;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Tilemap Stair Step FX (Hiệu ứng bụi bước chân & Camera Zoom độ cao trên bậc thềm)
/// - Tự động gắn lên lớp Tilemap "BacThem".
/// - Hỗ trợ cả trường hợp vẽ từng ô nhỏ 1x1 lẫn vẽ nguyên sprite bậc thang lớn (đọc trực tiếp Sprite.bounds thực tế và tự gộp ô liền kề).
/// - Khi Player bước trên bậc thềm:
///   + Bắn hạt bụi đá & mảnh rêu pixel-art ngay phía SAU đế giày theo đúng hướng ngược chiều di chuyển (lên/xuống/trái/phải/chéo).
///   + Camera tự động zoom gần nhẹ khi leo lên vùng đất cao và zoom rộng lại khi đi xuống.
///   + Pooled 100% Unlit, 0 GC rác, không âm thanh, 60 FPS Android.
/// </summary>
[RequireComponent(typeof(Tilemap))]
public class TilemapStairStepFX : MonoBehaviour
{
    [Header("Cài đặt Hiệu Ứng Bậc Thềm")]
    [Tooltip("Quãng đường di chuyển trên bậc thang để kích hoạt 1 nhịp bụi (m)")]
    [SerializeField] private float stepDistanceThreshold = 0.34f;

    [Tooltip("Chỉnh tinh vị trí Y của đế giày so với đỉnh BoxCollider bàn chân")]
    [SerializeField] private float shoeSoleYOffset = 0.02f;

    [Header("Camera Zoom Khi Lên Vùng Đất Cao")]
    [Tooltip("Bật hiệu ứng zoom nhẹ Camera khi bước lên bậc thềm / đứng ở vùng đất cao")]
    [SerializeField] private bool enableElevationZoom = true;

    [Tooltip("Mức zoom gần lại cho mỗi tầng độ cao (tỷ lệ % của orthographicSize, ví dụ 0.085 = gần hơn 8.5%)")]
    [Range(0.02f, 0.20f)]
    [SerializeField] private float zoomInPercentPerLevel = 0.085f;

    [Tooltip("Tốc độ mượt khi Camera zoom lên/xuống bậc")]
    [SerializeField] private float zoomSmoothSpeed = 5.5f;

    [Tooltip("Số tầng cao tối đa hỗ trợ cộng dồn zoom")]
    [SerializeField] private int maxElevationLevel = 3;

    private Tilemap tilemap;
    private Tilemap highGroundTier1;
    private Tilemap highGroundTier2;
    private bool hasHighGroundLayers;
    private Transform playerTransform;
    private PlayerController playerController;
    private Collider2D playerCollider;
    private SpriteRenderer playerSr;
    private Camera mainCam;
    private AdaptiveCameraAspect adaptiveCam;
    private float fallbackBaseOrthoSize = 6.5f;

    // Theo dõi độ cao liên tục (0 = đất thấp, 1 = vùng đất cao tầng 1, ...)
    private int currentElevationLevel = 0;
    private float smoothedElevation = 0f;
    private bool enteredStairsFromBottom = true;
    private int entryElevationLevel = 0;
    private int activeStairIndex = -1;

    private readonly List<Bounds> stairWorldBounds = new List<Bounds>(32);
    private Vector2 lastFootPos;
    private bool wasOnStairs;
    private float accumulatedStepDist;

    // Pooled pixel particles (Zero Instantiate/Destroy trong lúc chơi)
    private struct DustParticle
    {
        public GameObject go;
        public SpriteRenderer sr;
        public Vector2 vel;
        public float life;
        public float maxLife;
        public float startScale;
        public Color baseColor;
        public bool active;
    }

    private const int POOL_SIZE = 32;
    private DustParticle[] dustPool;
    private Sprite pixelSquareSprite;
    private Material sharedUnlitMat;
    private Transform fxRoot;

    // Bảng màu đất cát ấm tự nhiên (Cát sáng -> Cát vàng ấm -> Đất cát sẫm -> Bụi cát mịn)
    private static readonly Color[] StepColors = new Color[]
    {
        new Color(0.85f, 0.72f, 0.51f, 0.92f), // Cát vàng sáng (#D9B882)
        new Color(0.76f, 0.61f, 0.39f, 0.88f), // Cát đất ấm (#C29C63)
        new Color(0.65f, 0.49f, 0.29f, 0.86f), // Đất cát sẫm (#A67D4A)
        new Color(0.91f, 0.81f, 0.64f, 0.84f)  // Bụi cát mịn sáng (#E8CFA3)
    };

    public static void EnsureAttachedToStairLayer()
    {
        var allTilemaps = FindObjectsByType<Tilemap>(FindObjectsSortMode.None);
        foreach (var tm in allTilemaps)
        {
            if (tm == null) continue;
            string n = tm.gameObject.name;
            if (n.Equals("BacThem", System.StringComparison.OrdinalIgnoreCase) ||
                n.IndexOf("Stair", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (tm.GetComponent<TilemapStairStepFX>() == null)
                {
                    tm.gameObject.AddComponent<TilemapStairStepFX>();
                }
            }
        }
    }

    void Awake()
    {
        tilemap = GetComponent<Tilemap>();
        FindHighGroundTilemaps();
        BuildStairBoundsCache();
        InitSharedResources();
    }

    private void FindHighGroundTilemaps()
    {
        var all = FindObjectsByType<Tilemap>(FindObjectsSortMode.None);
        foreach (var tm in all)
        {
            if (tm == null) continue;
            string n = tm.gameObject.name;
            if (n.Equals("DatCao_Tang1", System.StringComparison.OrdinalIgnoreCase) ||
                n.Equals("DatCao", System.StringComparison.OrdinalIgnoreCase))
            {
                highGroundTier1 = tm;
            }
            else if (n.Equals("DatCao_Tang2", System.StringComparison.OrdinalIgnoreCase))
            {
                highGroundTier2 = tm;
            }
        }
        hasHighGroundLayers =
            (highGroundTier1 != null && highGroundTier1.GetUsedTilesCount() > 0) ||
            (highGroundTier2 != null && highGroundTier2.GetUsedTilesCount() > 0);
    }

    private int GetDirectGroundElevation(Vector2 footPos)
    {
        if (highGroundTier2 != null)
        {
            Vector3Int c2 = highGroundTier2.WorldToCell(new Vector3(footPos.x, footPos.y, 0f));
            if (highGroundTier2.HasTile(c2)) return 2;
        }
        if (highGroundTier1 != null)
        {
            Vector3Int c1 = highGroundTier1.WorldToCell(new Vector3(footPos.x, footPos.y, 0f));
            if (highGroundTier1.HasTile(c1)) return 1;
        }
        return 0;
    }

    void Start()
    {
        FindPlayer();
        CacheCamera();
    }

    private void CacheCamera()
    {
        mainCam = Camera.main;
        if (mainCam == null) mainCam = FindAnyObjectByType<Camera>();
        if (mainCam != null)
        {
            adaptiveCam = mainCam.GetComponent<AdaptiveCameraAspect>();
            fallbackBaseOrthoSize = mainCam.orthographicSize;
        }
    }

    void OnDestroy()
    {
        if (fxRoot != null) Destroy(fxRoot.gameObject);
        if (pixelSquareSprite != null && pixelSquareSprite.texture != null) Destroy(pixelSquareSprite.texture);
        if (sharedUnlitMat != null) Destroy(sharedUnlitMat);
    }

    private void BuildStairBoundsCache()
    {
        stairWorldBounds.Clear();
        if (tilemap == null) return;

        tilemap.CompressBounds();
        BoundsInt cellBounds = tilemap.cellBounds;
        Vector3 cellSize = tilemap.layoutGrid != null ? tilemap.layoutGrid.cellSize : Vector3.one;

        for (int y = cellBounds.yMin; y < cellBounds.yMax; y++)
        {
            for (int x = cellBounds.xMin; x < cellBounds.xMax; x++)
            {
                Vector3Int cell = new Vector3Int(x, y, 0);
                if (!tilemap.HasTile(cell)) continue;

                Sprite sp = tilemap.GetSprite(cell);
                Vector3 center = tilemap.GetCellCenterWorld(cell);
                Bounds b;

                if (sp != null)
                {
                    Vector3 minLocal = tilemap.CellToLocal(cell) + tilemap.tileAnchor + sp.bounds.min;
                    Vector3 maxLocal = tilemap.CellToLocal(cell) + tilemap.tileAnchor + sp.bounds.max;
                    Vector3 wMin = tilemap.transform.TransformPoint(minLocal);
                    Vector3 wMax = tilemap.transform.TransformPoint(maxLocal);
                    Vector3 size = new Vector3(
                        Mathf.Max(0.2f, Mathf.Abs(wMax.x - wMin.x) - 0.12f),
                        Mathf.Max(0.2f, Mathf.Abs(wMax.y - wMin.y) - 0.12f),
                        2f);
                    b = new Bounds((wMin + wMax) * 0.5f, size);
                }
                else
                {
                    b = new Bounds(center, new Vector3(cellSize.x, cellSize.y, 2f));
                }

                stairWorldBounds.Add(b);
            }
        }

        // Gộp các ô bậc thang liền kề thành 1 khối cầu thang thống nhất (hỗ trợ cả vẽ 1 sprite lớn lẫn vẽ nhiều ô 1x1)
        bool merged = true;
        while (merged)
        {
            merged = false;
            for (int i = 0; i < stairWorldBounds.Count && !merged; i++)
            {
                Bounds bi = stairWorldBounds[i];
                bi.Expand(0.25f);
                for (int j = i + 1; j < stairWorldBounds.Count; j++)
                {
                    if (bi.Intersects(stairWorldBounds[j]))
                    {
                        Bounds combined = stairWorldBounds[i];
                        combined.Encapsulate(stairWorldBounds[j]);
                        stairWorldBounds[i] = combined;
                        stairWorldBounds.RemoveAt(j);
                        merged = true;
                        break;
                    }
                }
            }
        }
    }

    private void InitSharedResources()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) sharedUnlitMat = new Material(sh);

        // Pixel square sprite (4x4 sắc nét)
        Texture2D sqTex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        sqTex.filterMode = FilterMode.Point;
        Color32[] sqCols = new Color32[16];
        for (int i = 0; i < 16; i++) sqCols[i] = new Color32(255, 255, 255, 255);
        sqTex.SetPixels32(sqCols);
        sqTex.Apply(false, false);
        pixelSquareSprite = Sprite.Create(sqTex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 16f);

        // Tạo pool particle
        fxRoot = new GameObject("StairStepFX_Pool").transform;
        dustPool = new DustParticle[POOL_SIZE];
        for (int i = 0; i < POOL_SIZE; i++)
        {
            GameObject go = new GameObject("StepDust_" + i);
            go.transform.SetParent(fxRoot, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = pixelSquareSprite;
            if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
            sr.sortingOrder = 4990;
            go.SetActive(false);

            dustPool[i] = new DustParticle
            {
                go = go,
                sr = sr,
                active = false
            };
        }
    }

    private void FindPlayer()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null)
        {
            var pc = FindAnyObjectByType<PlayerController>();
            if (pc != null) p = pc.gameObject;
        }
        if (p != null)
        {
            playerTransform = p.transform;
            playerController = p.GetComponent<PlayerController>();
            playerSr = p.GetComponent<SpriteRenderer>() ?? p.GetComponentInChildren<SpriteRenderer>();

            // CHỈ lấy Collider cứng ở bàn chân (Box/Capsule không phải Trigger), bỏ qua CircleCollider2D vùng đánh
            playerCollider = null;
            var cols = p.GetComponents<Collider2D>();
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] == null || cols[i].isTrigger) continue;
                if (cols[i] is BoxCollider2D || cols[i] is CapsuleCollider2D)
                {
                    playerCollider = cols[i];
                    break;
                }
            }
            lastFootPos = GetPlayerFootPosition();
        }
    }

    private Vector2 GetPlayerFootPosition()
    {
        // Đế giày hiển thị thực tế của Sprite nằm tại đỉnh trên của BoxCollider bàn chân (y ~ pos.y + 0.62)
        if (playerCollider != null && playerCollider.enabled)
        {
            Bounds b = playerCollider.bounds;
            return new Vector2(b.center.x, b.max.y + shoeSoleYOffset);
        }
        return (Vector2)playerTransform.position + new Vector2(0f, 0.62f + shoeSoleYOffset);
    }

    private int FindStairIndexAtFoot(Vector2 footPos)
    {
        for (int i = 0; i < stairWorldBounds.Count; i++)
        {
            Bounds b = stairWorldBounds[i];
            if (footPos.x >= b.min.x && footPos.x <= b.max.x &&
                footPos.y >= b.min.y && footPos.y <= b.max.y)
            {
                return i;
            }
        }
        return -1;
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        UpdateParticles(dt);

        if (stairWorldBounds.Count == 0) return;

        if (playerTransform == null)
        {
            FindPlayer();
            if (playerTransform == null) return;
        }

        Vector2 footPos = GetPlayerFootPosition();
        Vector2 frameDelta = footPos - lastFootPos;
        if (frameDelta.sqrMagnitude > 9f) frameDelta = Vector2.zero;

        int stairIdx = FindStairIndexAtFoot(footPos);
        bool onStairs = stairIdx >= 0;

        float targetElevation = currentElevationLevel;

        if (onStairs)
        {
            Bounds b = stairWorldBounds[stairIdx];
            float t = Mathf.Clamp01(Mathf.InverseLerp(b.min.y, b.max.y, footPos.y));
            float dist = frameDelta.magnitude;

            // Hướng di chuyển chuẩn để bụi luôn văng về phía SAU lưng nhân vật
            Vector2 moveDir = (playerController != null && playerController.MoveInput.sqrMagnitude > 0.01f)
                ? playerController.MoveInput.normalized
                : (dist > 0.001f ? frameDelta.normalized : Vector2.up);

            if (!wasOnStairs)
            {
                activeStairIndex = stairIdx;
                entryElevationLevel = currentElevationLevel;
                enteredStairsFromBottom = (footPos.y <= b.center.y);
                TriggerStairStepDust(footPos, moveDir);
                accumulatedStepDist = 0f;
            }
            else if (dist > 0.002f && dist < 3f)
            {
                accumulatedStepDist += dist;
                if (accumulatedStepDist >= stepDistanceThreshold)
                {
                    accumulatedStepDist = 0f;
                    TriggerStairStepDust(footPos, moveDir);
                }
            }

            // Nội suy độ cao mượt theo từng bước chân trên cầu thang
            if (enteredStairsFromBottom)
            {
                targetElevation = Mathf.Clamp(entryElevationLevel + t, 0f, maxElevationLevel);
            }
            else
            {
                targetElevation = Mathf.Clamp(entryElevationLevel - (1f - t), 0f, maxElevationLevel);
            }
        }
        else
        {
            if (hasHighGroundLayers)
            {
                // Đọc trực tiếp độ cao từ lớp DatCao_Tang1 / DatCao_Tang2 -> tuyệt đối không bao giờ lệch tầng!
                currentElevationLevel = GetDirectGroundElevation(footPos);
                activeStairIndex = -1;
            }
            else if (wasOnStairs && activeStairIndex >= 0 && activeStairIndex < stairWorldBounds.Count)
            {
                // Fallback khi chưa vẽ lớp DatCao: chốt tầng theo mép thoát cầu thang
                Bounds prevB = stairWorldBounds[activeStairIndex];
                bool exitedAtTop = (footPos.y >= prevB.center.y);

                if (enteredStairsFromBottom && exitedAtTop)
                {
                    currentElevationLevel = Mathf.Min(maxElevationLevel, entryElevationLevel + 1);
                }
                else if (!enteredStairsFromBottom && !exitedAtTop)
                {
                    currentElevationLevel = Mathf.Max(0, entryElevationLevel - 1);
                }
                else
                {
                    currentElevationLevel = entryElevationLevel;
                }
                activeStairIndex = -1;
            }

            targetElevation = currentElevationLevel;
            accumulatedStepDist = 0f;
        }

        UpdateElevationCameraZoom(targetElevation, dt);
        UpdateCreatureStairDust(dt);

        wasOnStairs = onStairs;
        lastFootPos = footPos;
    }

    private float creatureDustTimer = 0f;

    private void UpdateCreatureStairDust(float dt)
    {
        var creatures = SurvivalCreatureAI.ActiveCreatures;
        if (creatures.Count == 0) return;

        creatureDustTimer -= dt;
        if (creatureDustTimer > 0f) return;
        creatureDustTimer = 0.18f;

        for (int i = 0; i < creatures.Count; i++)
        {
            var c = creatures[i];
            if (c == null || !c.gameObject.activeInHierarchy || !c.IsMovingNow) continue;
            Vector2 fPos = c.FootPosition;
            if (FindStairIndexAtFoot(fPos) >= 0)
            {
                TriggerStairStepDust(fPos, c.LastMoveDir);
            }
        }
    }

    private void UpdateElevationCameraZoom(float targetElevation, float dt)
    {
        if (!enableElevationZoom) return;
        if (mainCam == null)
        {
            CacheCamera();
            if (mainCam == null || !mainCam.orthographic) return;
        }

        smoothedElevation = Mathf.Lerp(smoothedElevation, targetElevation, 1f - Mathf.Exp(-zoomSmoothSpeed * dt));

        float baseSize = (adaptiveCam != null && adaptiveCam.CurrentAdaptiveBaseSize > 0.1f)
            ? adaptiveCam.CurrentAdaptiveBaseSize
            : fallbackBaseOrthoSize;

        float zoomFactor = Mathf.Clamp(1f - smoothedElevation * zoomInPercentPerLevel, 0.65f, 1.0f);
        float desiredSize = baseSize * zoomFactor;

        if (Mathf.Abs(mainCam.orthographicSize - desiredSize) > 0.0005f)
        {
            mainCam.orthographicSize = desiredSize;
        }
    }

    private void TriggerStairStepDust(Vector2 footPos, Vector2 moveDir)
    {
        // Vector ngược chiều di chuyển (phía SAU gót chân) và vector vuông góc hai bên bàn chân
        Vector2 backDir = -moveDir.normalized;
        Vector2 perpDir = new Vector2(-moveDir.y, moveDir.x);

        // Luôn vẽ bụi nằm SAU lưng/chân Player (nhưng vẫn đè trên mặt bậc thang BacThem = 20)
        int playerOrder = playerSr != null
            ? playerSr.sortingOrder
            : Mathf.Clamp(Mathf.RoundToInt(5000f - footPos.y * 20f), 100, 14950);
        int dustSortOrder = Mathf.Max(30, playerOrder - 5);

        // 4 hạt bụi đá & mảnh rêu pixel văng ra phía SAU gót giày theo đúng hướng ngược chiều chạy
        int count = 4;
        for (int i = 0; i < count; i++)
        {
            float spread = (i % 2 == 0 ? 1f : -1f) * Random.Range(0.03f, 0.11f);
            Vector2 spawnPos = footPos + backDir * Random.Range(0.08f, 0.18f) + perpDir * spread;

            // Vận tốc trôi thuần về phía SAU nhân vật (tuyệt đối không có trọng lực kéo xuống trục Y)
            Vector2 vel = backDir * Random.Range(0.55f, 1.05f) + perpDir * Random.Range(-0.28f, 0.28f);

            Color col = StepColors[Random.Range(0, StepColors.Length)];
            float scale = Random.Range(0.24f, 0.42f);
            float life = Random.Range(0.20f, 0.32f);

            SpawnParticle(spawnPos, vel, life, scale, col, dustSortOrder);
        }
    }

    private void SpawnParticle(Vector2 pos, Vector2 vel, float maxLife, float scale, Color col, int sortOrder)
    {
        for (int i = 0; i < POOL_SIZE; i++)
        {
            if (dustPool[i].active) continue;

            dustPool[i].active = true;
            dustPool[i].life = 0f;
            dustPool[i].maxLife = maxLife;
            dustPool[i].vel = vel;
            dustPool[i].startScale = scale;
            dustPool[i].baseColor = col;

            dustPool[i].sr.color = col;
            dustPool[i].sr.sortingOrder = sortOrder;

            dustPool[i].go.transform.position = new Vector3(pos.x, pos.y, 0f);
            dustPool[i].go.transform.localScale = Vector3.one * scale;
            dustPool[i].go.SetActive(true);
            return;
        }
    }

    private void UpdateParticles(float dt)
    {
        if (dustPool == null) return;
        float drag = Mathf.Exp(-5.5f * dt);

        for (int i = 0; i < POOL_SIZE; i++)
        {
            if (!dustPool[i].active) continue;

            dustPool[i].life += dt;
            if (dustPool[i].life >= dustPool[i].maxLife)
            {
                dustPool[i].active = false;
                dustPool[i].go.SetActive(false);
                continue;
            }

            float t = dustPool[i].life / dustPool[i].maxLife;

            // Bụi trôi lùi phía sau gót chân rồi chậm dần và tan biến tự nhiên theo mặt phẳng Top-Down
            dustPool[i].vel *= drag;
            Vector3 pos = dustPool[i].go.transform.position;
            pos.x += dustPool[i].vel.x * dt;
            pos.y += dustPool[i].vel.y * dt;
            dustPool[i].go.transform.position = pos;

            float s = dustPool[i].startScale * (1f - t * 0.50f);
            dustPool[i].go.transform.localScale = new Vector3(s, s, 1f);

            Color c = dustPool[i].baseColor;
            c.a *= (1f - t);
            dustPool[i].sr.color = c;
        }
    }
}
