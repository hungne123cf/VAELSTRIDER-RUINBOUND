using UnityEngine;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Animated Wild Flower (Siêu tối ưu: 0 Update(), 0 AutoDepthSort động!)
/// - Mọi cập nhật đều đi qua FloraBatchManager (chỉ tick các khóm hoa nằm trong khung nhìn Camera).
/// - Tự động lung lay nhẹ nhàng theo sóng gió tự nhiên (15 loại hoa x 6 frame từ Resources).
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class AnimatedWildFlower : MonoBehaviour
{
    public const int VARIANT_COUNT = 15;
    public const int FRAME_COUNT = 6;

    private static Sprite[,] s_FrameCache;

    [Header("Loại Hoa (0..14)")]
    [Range(0, 14)]
    [SerializeField] private int flowerVariant = 0;

    [Header("Nhịp Lung Lay Tự Nhiên")]
    [SerializeField] private float frameDuration = 0.14f;
    [SerializeField] private float minPauseBetweenSways = 0.6f;
    [SerializeField] private float maxPauseBetweenSways = 2.4f;

    private SpriteRenderer sr;
    private int seqIndex = 0;
    private float timer = 0f;
    private bool isPaused = false;

    private static readonly int[] SWAY_SEQ = new int[] { 0, 1, 2, 3, 2, 1, 0 };

    public void SetVariant(int variantIndex)
    {
        flowerVariant = Mathf.Clamp(variantIndex, 0, VARIANT_COUNT - 1);
        EnsureCacheLoaded();
        if (sr == null) sr = GetComponent<SpriteRenderer>();
        if (sr != null && s_FrameCache[flowerVariant, 0] != null)
        {
            sr.sprite = s_FrameCache[flowerVariant, 0];
        }
    }

    private static void EnsureCacheLoaded()
    {
        if (s_FrameCache != null) return;
        s_FrameCache = new Sprite[VARIANT_COUNT, FRAME_COUNT];

        // Nạp toàn bộ 15 loại hoa từ 1 Tấm Atlas duy nhất -> gộp chung 1 Draw Call với cỏ!
        Sprite[] atlasSprites = Resources.LoadAll<Sprite>("Environment/FlowerAndGrass_Atlas");
        if (atlasSprites != null && atlasSprites.Length > 0)
        {
            var lookup = new System.Collections.Generic.Dictionary<string, Sprite>(atlasSprites.Length);
            for (int i = 0; i < atlasSprites.Length; i++)
            {
                if (atlasSprites[i] != null) lookup[atlasSprites[i].name] = atlasSprites[i];
            }

            for (int v = 0; v < VARIANT_COUNT; v++)
            {
                for (int f = 0; f < FRAME_COUNT; f++)
                {
                    lookup.TryGetValue($"Flower_{v}_F{f}", out s_FrameCache[v, f]);
                }
            }
        }
    }

    void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
        EnsureCacheLoaded();
        flowerVariant = Mathf.Clamp(flowerVariant, 0, VARIANT_COUNT - 1);
        ApplyFrame(0);

        // Tính sortingOrder tĩnh đúng 1 lần duy nhất
        if (sr != null)
        {
            sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(transform.position.y);
        }

        // Tự dọn AutoDepthSort nếu prefab cũ còn sót
        var oldDepth = GetComponent<AutoDepthSort>();
        if (oldDepth != null) Destroy(oldDepth);

        float spatialDelay = Mathf.Repeat(transform.position.x * 0.22f + transform.position.y * 0.14f, 1.8f);
        isPaused = true;
        timer = spatialDelay + Random.Range(0.1f, 0.9f);
    }

    void OnEnable()
    {
        FloraBatchManager.RegisterFlower(this);
    }

    void OnDisable()
    {
        FloraBatchManager.UnregisterFlower(this);
    }

    /// <summary>
    /// Được gọi bởi FloraBatchManager CHỈ khi khóm hoa nằm trong khung nhìn Camera!
    /// </summary>
    public void TickVisible(float dt)
    {
        timer -= dt;
        if (timer > 0f) return;

        if (isPaused)
        {
            isPaused = false;
            seqIndex = 0;
            ApplyFrame(SWAY_SEQ[0]);
            timer = frameDuration + Random.Range(-0.02f, 0.03f);
            return;
        }

        seqIndex++;
        if (seqIndex >= SWAY_SEQ.Length)
        {
            isPaused = true;
            ApplyFrame(0);
            timer = Random.Range(minPauseBetweenSways, maxPauseBetweenSways);
            return;
        }

        ApplyFrame(SWAY_SEQ[seqIndex]);
        timer = frameDuration;
    }

    private void ApplyFrame(int frameIndex)
    {
        if (sr == null || s_FrameCache == null) return;
        int f = Mathf.Clamp(frameIndex, 0, FRAME_COUNT - 1);
        Sprite sp = s_FrameCache[flowerVariant, f];
        if (sp != null) sr.sprite = sp;
    }
}
