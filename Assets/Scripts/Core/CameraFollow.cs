using UnityEngine;

public class CameraFollow : MonoBehaviour
{
    [Header("Mục tiêu bám theo")]
    [SerializeField] private Transform target;

    [Header("Độ mượt mà của Camera (Càng nhỏ càng bám nhanh)")]
    [Range(0.01f, 1f)]
    [SerializeField] private float smoothSpeed = 0.2f;

    [Header("Khoảng cách nhìn")]
    [SerializeField] private Vector3 offset = new Vector3(0, 0, -10f);

    [Header("Giới Hạn Biên Bản Đồ (Map Boundaries Clamp)")]
    [Tooltip("Khóa khung nhìn Camera không bao giờ lọt ra ngoài mép bản đồ tạo khoảng đen")]
    [SerializeField] private bool enableBoundsClamp = true;

    [Tooltip("Tự động dò tìm biên giới hạn của bản đồ hiện tại")]
    [SerializeField] private bool autoDetectBounds = true;

    [SerializeField] private Vector2 minBounds = new Vector2(-16f, -11f);
    [SerializeField] private Vector2 maxBounds = new Vector2(16f, 11f);

    // Kẹp biên theo từng dải hàng Y cho bản đồ Sinh Tồn hình chữ L (khuyết góc dưới trái -> không bao giờ hở nền xanh ngoài tường!)
    private bool useRowShapeClamp = false;
    private float rowOriginY = 0f;
    private float rowStepY = 1f;
    private float[] rowMinWorldX;
    private float[] rowMaxWorldX;

    public static CameraFollow Instance { get; private set; }

    private Camera cam;
    private float defaultOrthoSize = 5f;
    private float targetOrthoSize = 5f;
    private float zoomVelocity = 0f;
    private float currentZoomSmoothTime = 0.35f;

    private Vector3 defaultOffset;
    private Vector3 targetOffset;
    private Vector3 offsetVelocity = Vector3.zero;
    private Vector3 velocity = Vector3.zero;

    public bool EnableBoundsClamp
    {
        get => enableBoundsClamp;
        set => enableBoundsClamp = value;
    }

    public Vector2 MinBounds => minBounds;
    public Vector2 MaxBounds => maxBounds;

    void Awake()
    {
        Instance = this;
        cam = GetComponent<Camera>();
        if (cam != null)
        {
            defaultOrthoSize = cam.orthographicSize;
            // Đổi background color sang tone màu thiên nhiên/rừng tối thay vì đen ngòm
            cam.backgroundColor = new Color(0.12f, 0.16f, 0.11f, 1.0f);
        }
        targetOrthoSize = defaultOrthoSize;

        defaultOffset = offset;
        targetOffset = offset;

        if (target == null)
        {
            var player = GameObject.FindWithTag("Player");
            if (player != null) target = player.transform;
            else
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) target = pc.transform;
            }
        }

        if (autoDetectBounds)
        {
            AutoDetectMapBounds();
        }
    }

    void Start()
    {
        if (autoDetectBounds)
        {
            AutoDetectMapBounds();
        }
    }

    void LateUpdate()
    {
        // Smooth Zoom hỗ trợ cả Unscaled Time (khi ngưng đọng thời gian Ulti hoặc chuyển tầng)
        if (cam != null && Mathf.Abs(cam.orthographicSize - targetOrthoSize) > 0.005f)
        {
            cam.orthographicSize = Mathf.SmoothDamp(cam.orthographicSize, targetOrthoSize, ref zoomVelocity, currentZoomSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
        }

        // Smooth Offset khi lên đài cao
        offset = Vector3.SmoothDamp(offset, targetOffset, ref offsetVelocity, currentZoomSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime);

        if (target == null) return;

        Vector3 desiredPosition = target.position + offset;

        // 1. Kẹp điểm đích theo biên bản đồ để camera giảm tốc và dừng lại êm ái ở mép map
        if (enableBoundsClamp)
        {
            desiredPosition = ClampPositionToBounds(desiredPosition);
        }

        // 2. Nội suy vị trí máy quay
        transform.position = Vector3.SmoothDamp(transform.position, desiredPosition, ref velocity, smoothSpeed, Mathf.Infinity, Time.unscaledDeltaTime);

        // 3. Khóa cứng một lần nữa vị trí thực tế để triệt tiêu mọi sai số / overshoot
        if (enableBoundsClamp)
        {
            transform.position = ClampPositionToBounds(transform.position);
        }
    }

    /// <summary>
    /// Giới hạn tọa độ camera sao cho toàn bộ khung nhìn (Viewport) nằm trọn vẹn trong [minBounds, maxBounds].
    /// Không để lộ bất kỳ khoảng đen hư vô nào bên ngoài bản đồ.
    /// </summary>
    public Vector3 ClampPositionToBounds(Vector3 pos)
    {
        if (!enableBoundsClamp || cam == null) return pos;

        float vertExtent = cam.orthographicSize;
        float horzExtent = vertExtent * cam.aspect;

        float minY = minBounds.y + vertExtent;
        float maxY = maxBounds.y - vertExtent;
        float clampedY = (minY > maxY) ? (minBounds.y + maxBounds.y) * 0.5f : Mathf.Clamp(pos.y, minY, maxY);

        float effMinX = minBounds.x;
        float effMaxX = maxBounds.x;

        // Bản đồ hình chữ L / khuyết góc (Map4_CrimsonLair): đo chính xác mép trái/phải thực tế của MatDat ngay tại vùng Y Camera đang nhìn!
        if (useRowShapeClamp && rowMinWorldX != null && rowMinWorldX.Length > 0)
        {
            int rStart = Mathf.Clamp(Mathf.FloorToInt((clampedY - vertExtent - rowOriginY) / rowStepY), 0, rowMinWorldX.Length - 1);
            int rEnd   = Mathf.Clamp(Mathf.CeilToInt((clampedY + vertExtent - rowOriginY) / rowStepY), 0, rowMinWorldX.Length - 1);
            float tightMinX = effMinX;
            float tightMaxX = effMaxX;
            for (int r = rStart; r <= rEnd; r++)
            {
                if (rowMinWorldX[r] > tightMinX) tightMinX = rowMinWorldX[r];
                if (rowMaxWorldX[r] < tightMaxX) tightMaxX = rowMaxWorldX[r];
            }
            if (tightMaxX - tightMinX > horzExtent * 1.5f)
            {
                effMinX = tightMinX;
                effMaxX = tightMaxX;
            }
        }

        float minX = effMinX + horzExtent;
        float maxX = effMaxX - horzExtent;
        float clampedX = (minX > maxX) ? (effMinX + effMaxX) * 0.5f : Mathf.Clamp(pos.x, minX, maxX);

        return new Vector3(clampedX, clampedY, pos.z);
    }

    public void SetMapBounds(Vector2 min, Vector2 max)
    {
        minBounds = min;
        maxBounds = max;
        enableBoundsClamp = true;
        useRowShapeClamp = false;
    }

    /// <summary>
    /// Tự động phát hiện biên bản đồ cho Map 1, Map 2, Map 3 hoặc bất kỳ Map nào.
    /// </summary>
    [ContextMenu("Auto Detect Map Bounds")]
    public void AutoDetectMapBounds()
    {
        string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        bool isSurvivalTilemap = sceneName.Contains("Map4") || sceneName.Contains("Crimson") || sceneName.Contains("Survival");

        // 1. Nếu có component MapBounds trong scene (bỏ qua nếu đang ở bản đồ Sinh Tồn tự vẽ bằng Tilemap để tránh dính khung cũ)
        if (!isSurvivalTilemap)
        {
            var mb = FindAnyObjectByType<MapBounds>();
            if (mb != null && mb.HasValidBounds)
            {
                SetMapBounds(mb.MinBounds, mb.MaxBounds);
                return;
            }
        }

        // 2. Kiểm tra theo tên Scene
        if (isSurvivalTilemap)
        {
            // Bản đồ Sinh Tồn Khám Phá: ưu tiên đo chính xác biên của lớp nền chính "MatDat"
            // (tránh các ô lẻ/công trình ngoài rìa làm giãn biên khiến Camera quay ra vùng nền trống ngoài map!)
            var m4Tilemaps = FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(FindObjectsSortMode.None);
            UnityEngine.Tilemaps.Tilemap matDatTm = null;
            UnityEngine.Tilemaps.Tilemap tuongTm = null;
            for (int i = 0; i < m4Tilemaps.Length; i++)
            {
                if (m4Tilemaps[i] == null) continue;
                if (string.Equals(m4Tilemaps[i].name, "MatDat", System.StringComparison.OrdinalIgnoreCase))
                    matDatTm = m4Tilemaps[i];
                else if (string.Equals(m4Tilemaps[i].name, "Tuong", System.StringComparison.OrdinalIgnoreCase))
                    tuongTm = m4Tilemaps[i];
            }

            if (matDatTm != null)
            {
                matDatTm.CompressBounds();
                if (matDatTm.GetUsedTilesCount() > 0)
                {
                    Vector3 wMin = matDatTm.transform.TransformPoint(matDatTm.localBounds.min);
                    Vector3 wMax = matDatTm.transform.TransformPoint(matDatTm.localBounds.max);

                    // Nếu có lớp tường bao "Tuong": kẹp chặt theo giao của MatDat & Tuong để Camera DỪNG KHÍT TẠI BỨC TƯỜNG, KHÔNG BAO GIỜ hở nền xanh ngoài map!
                    if (tuongTm != null)
                    {
                        tuongTm.CompressBounds();
                        if (tuongTm.GetUsedTilesCount() > 0)
                        {
                            Vector3 tMin = tuongTm.transform.TransformPoint(tuongTm.localBounds.min);
                            Vector3 tMax = tuongTm.transform.TransformPoint(tuongTm.localBounds.max);
                            wMin.x = Mathf.Max(wMin.x, tMin.x);
                            wMin.y = Mathf.Max(wMin.y, tMin.y);
                            wMax.x = Mathf.Min(wMax.x, tMax.x);
                            wMax.y = Mathf.Min(wMax.y, tMax.y);
                        }
                    }

                    SetMapBounds(new Vector2(wMin.x + 0.5f, wMin.y + 0.5f), new Vector2(wMax.x - 0.5f, wMax.y - 0.5f));
                    BuildSurvivalRowShapeBounds(matDatTm);
                    return;
                }
            }

            Bounds m4Bounds = new Bounds();
            bool hasTiles = false;
            foreach (var tm in m4Tilemaps)
            {
                if (tm == null) continue;
                if (tm.name.Contains("Interior") || tm.name.Contains("XayDung")) continue;
                tm.CompressBounds();
                if (tm.GetUsedTilesCount() <= 0) continue;

                Vector3 wMin = tm.transform.TransformPoint(tm.localBounds.min);
                Vector3 wMax = tm.transform.TransformPoint(tm.localBounds.max);
                Bounds wb = new Bounds((wMin + wMax) * 0.5f, wMax - wMin);
                if (!hasTiles)
                {
                    m4Bounds = wb;
                    hasTiles = true;
                }
                else
                {
                    m4Bounds.Encapsulate(wb);
                }
            }

            if (hasTiles && m4Bounds.size.x > 1f && m4Bounds.size.y > 1f)
            {
                SetMapBounds(m4Bounds.min, m4Bounds.max);
            }
            else
            {
                enableBoundsClamp = false;
            }
            return;
        }
        else if (sceneName.Contains("Map3") || sceneName.Contains("ForgottenMemories"))
        {
            // Map 3: Sàn đấu 32m x 22m (từ -16 đến +16, -11 đến +11)
            SetMapBounds(new Vector2(-16f, -11f), new Vector2(16f, 11f));
            return;
        }
        else if (sceneName.Contains("Map2") || sceneName.Contains("ValleyRuin"))
        {
            // Map 2: Thung lũng từ -20 đến 20, -14 đến 14
            SetMapBounds(new Vector2(-20f, -14f), new Vector2(20f, 14f));
            return;
        }
        else if (sceneName.Contains("Map1") || sceneName.Contains("Thestart") || sceneName.Contains("SampleScene"))
        {
            // Map 1: Hầm ngục nhiều phòng từ -17 đến 72, -9 đến 50
            SetMapBounds(new Vector2(-17f, -9f), new Vector2(72f, 50f));
            return;
        }

        // 3. Dò tìm SpriteRenderer sàn đấu
        var renderers = FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None);
        Bounds totalBounds = new Bounds();
        bool found = false;

        foreach (var sr in renderers)
        {
            string n = sr.gameObject.name.ToLower();
            if (n.Contains("arenafloor") || n.Contains("floor_moss") || n.Contains("ground_floor"))
            {
                if (!found)
                {
                    totalBounds = sr.bounds;
                    found = true;
                }
                else
                {
                    totalBounds.Encapsulate(sr.bounds);
                }
            }
        }

        if (found)
        {
            SetMapBounds(totalBounds.min, totalBounds.max);
            return;
        }

        // 4. Dò tìm Tilemap
        var tilemaps = FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(FindObjectsSortMode.None);
        foreach (var tm in tilemaps)
        {
            string n = tm.gameObject.name.ToLower();
            if (n.Contains("ground") || n.Contains("floor"))
            {
                tm.CompressBounds();
                if (tm.localBounds.size.x > 3f && tm.localBounds.size.y > 3f)
                {
                    if (!found)
                    {
                        totalBounds = tm.localBounds;
                        found = true;
                    }
                    else
                    {
                        totalBounds.Encapsulate(tm.localBounds);
                    }
                }
            }
        }

        if (found)
        {
            SetMapBounds(totalBounds.min, totalBounds.max);
        }
    }

    private Transform originalTarget;

    public void FocusOn(Transform temporaryTarget, float zoomSize = 3.8f)
    {
        if (temporaryTarget == null) return;
        if (originalTarget == null) originalTarget = target;
        target = temporaryTarget;
        SetCinematicZoom(zoomSize);
    }

    public void RestoreFocus()
    {
        if (originalTarget != null) target = originalTarget;
        originalTarget = null;
        ResetZoom();
    }

    public void SetCinematicZoom(float orthoSize)
    {
        currentZoomSmoothTime = 0.12f;
        targetOrthoSize = orthoSize;
    }

    public void ResetZoom()
    {
        currentZoomSmoothTime = 0.25f;
        targetOrthoSize = defaultOrthoSize;
    }

    public void SetElevationView(float orthoSize, Vector2 extraOffset, float smoothTime = 0.5f)
    {
        currentZoomSmoothTime = smoothTime;
        targetOrthoSize = orthoSize;
        targetOffset = defaultOffset + new Vector3(extraOffset.x, extraOffset.y, 0f);
    }

    public void ResetElevationView(float smoothTime = 0.5f)
    {
        currentZoomSmoothTime = smoothTime;
        targetOrthoSize = defaultOrthoSize;
        targetOffset = defaultOffset;
    }

    /// <summary>
    /// Quét 1 lần duy nhất (<1ms) mép trái/phải thực tế của MatDat theo từng hàng Y cho map hình chữ L (khuyết góc dưới trái)
    /// để Camera luôn dừng sát tường rìa tại mọi vị trí, không bao giờ quay ra khoảng nền xanh trống!
    /// </summary>
    private void BuildSurvivalRowShapeBounds(UnityEngine.Tilemaps.Tilemap matDatTm)
    {
        if (matDatTm == null) return;
        BoundsInt cb = matDatTm.cellBounds;
        int w = cb.size.x;
        int h = cb.size.y;
        if (w <= 0 || h <= 0) return;

        var tiles = matDatTm.GetTilesBlock(cb);
        rowMinWorldX = new float[h];
        rowMaxWorldX = new float[h];

        Vector3 cellOriginW = matDatTm.CellToWorld(new Vector3Int(cb.xMin, cb.yMin, 0));
        Vector3 cellStepW   = matDatTm.CellToWorld(new Vector3Int(cb.xMin + 1, cb.yMin + 1, 0)) - cellOriginW;
        rowOriginY = cellOriginW.y;
        rowStepY = Mathf.Max(0.1f, Mathf.Abs(cellStepW.y));
        float stepX = Mathf.Max(0.1f, Mathf.Abs(cellStepW.x));

        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            int firstX = -1, lastX = -1;
            for (int x = 0; x < w; x++)
            {
                if (tiles[row + x] != null)
                {
                    if (firstX < 0) firstX = x;
                    lastX = x;
                }
            }
            if (firstX >= 0)
            {
                rowMinWorldX[y] = cellOriginW.x + firstX * stepX + 0.5f;
                rowMaxWorldX[y] = cellOriginW.x + (lastX + 1) * stepX - 0.5f;
            }
            else
            {
                rowMinWorldX[y] = minBounds.x;
                rowMaxWorldX[y] = maxBounds.x;
            }
        }
        useRowShapeClamp = true;
    }

    [Header("Screen Shake Settings")]
    [Tooltip("Tắt hoàn toàn rung lắc màn hình để camera mượt mà tuyệt đối")]
    [SerializeField] private bool enableScreenShake = false;
    public static bool GlobalEnableScreenShake = false;

    public void Shake(float duration = 0.15f, float magnitude = 0.2f)
    {
        // Bỏ hoàn toàn hiệu ứng rung màn hình để triệt tiêu mọi hiện tượng giật lag khung hình
        if (!enableScreenShake || !GlobalEnableScreenShake) return;
        StartCoroutine(ShakeRoutine(duration, magnitude));
    }

    private System.Collections.IEnumerator ShakeRoutine(float duration, float magnitude)
    {
        if (!enableScreenShake || !GlobalEnableScreenShake) yield break;

        Vector3 originalPos = transform.position;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (!enableScreenShake || !GlobalEnableScreenShake) yield break;

            float x = Random.Range(-1f, 1f) * magnitude;
            float y = Random.Range(-1f, 1f) * magnitude;

            Vector3 nextPos = new Vector3(transform.position.x + x, transform.position.y + y, originalPos.z);
            if (enableBoundsClamp)
            {
                nextPos = ClampPositionToBounds(nextPos);
            }
            transform.position = nextPos;

            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }
}
