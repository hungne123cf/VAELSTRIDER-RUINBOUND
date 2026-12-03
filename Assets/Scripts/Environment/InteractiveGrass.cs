using UnityEngine;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Interactive Animated Grass (Siêu tối ưu: 0 Update(), 0 AutoDepthSort động!)
/// - Mọi cập nhật đều đi qua FloraBatchManager (Spatial Hash Grid 2x2m) -> 9.000 bụi cỏ vẫn đạt 60-120 FPS!
/// - Khi Player chạm / đứng trong bụi cỏ: ngã rạp (F1->F4) & DỪNG GIỮ NGUYÊN ở F4.
/// - Khi Player rời khỏi bụi cỏ: bật đàn hồi về tư thế tĩnh ban đầu (F5->F3->F1->F0).
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class InteractiveGrass : MonoBehaviour
{
    public const int VARIANT_COUNT = 5;
    public const int FRAME_COUNT = 6;

    private static Sprite[,] s_FrameCache;

    private enum GrassState
    {
        Idle,
        BendingDown,
        HeldBent,
        SpringingBack
    }

    [Header("Loại Cỏ (0-2: Cỏ Cao, 3-4: Cỏ Thấp)")]
    [Range(0, 4)]
    [SerializeField] private int grassVariant = 0;

    [Header("Tương Tác Khi Player Chạm")]
    [SerializeField] private float playerTriggerRadius = 0.62f;
    [SerializeField] private float bendDownFrameDuration = 0.05f;
    [SerializeField] private float springBackFrameDuration = 0.065f;

    private SpriteRenderer sr;
    private Vector2 cachedBasePos;
    private float cachedSqrRadius;

    private GrassState state = GrassState.Idle;
    private int[] currentSequence;
    private int seqIndex = 0;
    private float frameTimer = 0f;
    private float activeFrameDuration = 0.06f;

    private static readonly int[] BEND_DOWN_SEQ   = new int[] { 1, 2, 3, 4 };
    private static readonly int[] SPRING_BACK_SEQ = new int[] { 5, 3, 1, 0 };

    public void SetVariant(int variantIndex)
    {
        grassVariant = Mathf.Clamp(variantIndex, 0, VARIANT_COUNT - 1);
        EnsureCacheLoaded();
        if (sr == null) sr = GetComponent<SpriteRenderer>();
        if (sr != null && s_FrameCache[grassVariant, 0] != null)
        {
            sr.sprite = s_FrameCache[grassVariant, 0];
        }
    }

    private static void EnsureCacheLoaded()
    {
        if (s_FrameCache != null) return;
        s_FrameCache = new Sprite[VARIANT_COUNT, FRAME_COUNT];

        // Nạp toàn bộ từ 1 Tấm Atlas duy nhất (Resources/Environment/FlowerAndGrass_Atlas) -> 1 Draw Call!
        Sprite[] atlasSprites = Resources.LoadAll<Sprite>("Environment/FlowerAndGrass_Atlas");
        if (atlasSprites != null && atlasSprites.Length > 0)
        {
            var lookup = new System.Collections.Generic.Dictionary<string, Sprite>(atlasSprites.Length);
            for (int i = 0; i < atlasSprites.Length; i++)
            {
                if (atlasSprites[i] != null) lookup[atlasSprites[i].name] = atlasSprites[i];
            }

            for (int g = 0; g < VARIANT_COUNT; g++)
            {
                for (int f = 0; f < FRAME_COUNT; f++)
                {
                    lookup.TryGetValue($"Grass_{g}_F{f}", out s_FrameCache[g, f]);
                }
            }
        }
    }

    void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
        EnsureCacheLoaded();

        grassVariant = Mathf.Clamp(grassVariant, 0, VARIANT_COUNT - 1);
        ApplyFrame(0);
        state = GrassState.Idle;

        // Tính sortingOrder tĩnh đúng 1 lần duy nhất (không cần AutoDepthSort.LateUpdate()!)
        if (sr != null)
        {
            sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(transform.position.y);
        }

        // Tự dọn AutoDepthSort nếu prefab cũ còn sót
        var oldDepth = GetComponent<AutoDepthSort>();
        if (oldDepth != null) Destroy(oldDepth);

        cachedBasePos = new Vector2(transform.position.x, transform.position.y + 0.15f);
        cachedSqrRadius = playerTriggerRadius * playerTriggerRadius;
    }

    void OnEnable()
    {
        FloraBatchManager.RegisterGrass(this);
    }

    void OnDisable()
    {
        FloraBatchManager.UnregisterGrass(this);
    }

    public bool IsTouchingPlayer(Vector2 playerPos)
    {
        float dx = playerPos.x - cachedBasePos.x;
        float dy = playerPos.y - cachedBasePos.y;
        return (dx * dx + dy * dy) <= cachedSqrRadius;
    }

    /// <summary>
    /// Được gọi bởi FloraBatchManager CHỈ khi bụi cỏ đang tương tác/chuyển động.
    /// Trả về false khi đã trở về Idle để Manager ngừng gọi.
    /// </summary>
    public bool TickActive(float dt, Vector2 playerPos)
    {
        bool playerTouching = IsTouchingPlayer(playerPos);

        switch (state)
        {
            case GrassState.Idle:
                if (playerTouching)
                {
                    StartSequence(GrassState.BendingDown, BEND_DOWN_SEQ, bendDownFrameDuration);
                    return true;
                }
                return false;

            case GrassState.BendingDown:
                if (AdvanceSequence(dt))
                {
                    if (playerTouching)
                    {
                        state = GrassState.HeldBent;
                        ApplyFrame(4);
                    }
                    else
                    {
                        StartSequence(GrassState.SpringingBack, SPRING_BACK_SEQ, springBackFrameDuration);
                    }
                }
                return true;

            case GrassState.HeldBent:
                if (!playerTouching)
                {
                    StartSequence(GrassState.SpringingBack, SPRING_BACK_SEQ, springBackFrameDuration);
                }
                return true;

            case GrassState.SpringingBack:
                if (playerTouching)
                {
                    StartSequence(GrassState.BendingDown, BEND_DOWN_SEQ, bendDownFrameDuration);
                    return true;
                }
                if (AdvanceSequence(dt))
                {
                    state = GrassState.Idle;
                    ApplyFrame(0);
                    return false;
                }
                return true;
        }
        return false;
    }

    private void StartSequence(GrassState nextState, int[] seq, float frameDur)
    {
        state = nextState;
        currentSequence = seq;
        seqIndex = 0;
        activeFrameDuration = frameDur;
        frameTimer = frameDur;
        ApplyFrame(currentSequence[0]);
    }

    private bool AdvanceSequence(float dt)
    {
        frameTimer -= dt;
        if (frameTimer > 0f) return false;

        seqIndex++;
        if (seqIndex >= currentSequence.Length) return true;

        ApplyFrame(currentSequence[seqIndex]);
        frameTimer = activeFrameDuration;
        return false;
    }

    private void ApplyFrame(int frameIndex)
    {
        if (sr == null || s_FrameCache == null) return;
        int f = Mathf.Clamp(frameIndex, 0, FRAME_COUNT - 1);
        Sprite sp = s_FrameCache[grassVariant, f];
        if (sp != null) sr.sprite = sp;
    }
}
