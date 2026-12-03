using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Tilemap Canopy Circular Occlusion Fader
/// - Đẩy lớp tán lá (Cay) lên trên Player (sortingOrder = 16000 > max 15000 của AutoDepthSort).
/// - CHỈ kích hoạt xuyên thấu khi thân Player THỰC SỰ đang đứng sau tán lá (không bị mờ sớm khi đứng ngoài trời!).
/// - Mở một VÒNG TRÒN nhìn xuyên thấu mềm mượt (Shader CanopyCircularCutout) ngay quanh thân Player
///   thay vì cắt từng ô vuông gạch cứng. Siêu nhẹ 60 FPS trên Android OpenGLES3 (0% quét vòng lặp mỗi frame).
/// </summary>
[RequireComponent(typeof(Tilemap), typeof(TilemapRenderer))]
public class TilemapCanopyOcclusionFader : MonoBehaviour
{
    [Header("Cài đặt Vòng Tròn Xuyên Thấu Tán Lá")]
    [SerializeField] private int canopySortingOrder = 16000;

    [Tooltip("Bán kính vòng tròn nhìn xuyên thấu quanh thân Player (m)")]
    [SerializeField] private float cutoutRadius = 1.65f;

    [Tooltip("Độ mềm chuyển mượt ở viền vòng tròn (m)")]
    [SerializeField] private float cutoutSoftness = 0.60f;

    [Tooltip("Độ trong suốt tại tâm vòng tròn khi đứng sau lá (0.20 = nhìn rất rõ nhân vật)")]
    [Range(0.05f, 0.75f)]
    [SerializeField] private float minAlphaInsideCircle = 0.20f;

    [Tooltip("Tốc độ mở / đóng vòng tròn xuyên thấu")]
    [SerializeField] private float fadeSpeed = 10f;

    private Tilemap tilemap;
    private TilemapRenderer tilemapRenderer;
    private Material cutoutMat;
    private Transform playerTransform;
    private SpriteRenderer playerSr;

    private float currentStrength = 0f;

    private static readonly int PropCutoutCenter   = Shader.PropertyToID("_CutoutCenter");
    private static readonly int PropCutoutRadius   = Shader.PropertyToID("_CutoutRadius");
    private static readonly int PropCutoutSoftness = Shader.PropertyToID("_CutoutSoftness");
    private static readonly int PropCutoutStrength = Shader.PropertyToID("_CutoutStrength");
    private static readonly int PropMinAlpha       = Shader.PropertyToID("_MinAlpha");

    void Awake()
    {
        tilemap = GetComponent<Tilemap>();
        tilemapRenderer = GetComponent<TilemapRenderer>();
        if (tilemapRenderer != null && tilemapRenderer.sortingOrder < canopySortingOrder)
        {
            tilemapRenderer.sortingOrder = canopySortingOrder;
        }

        Shader sh = Resources.Load<Shader>("Shaders/CanopyCircularCutout") ?? Shader.Find("Vaelstrider/CanopyCircularCutout");
        if (sh != null && tilemapRenderer != null)
        {
            cutoutMat = new Material(sh);
            cutoutMat.SetFloat(PropCutoutRadius, cutoutRadius);
            cutoutMat.SetFloat(PropCutoutSoftness, cutoutSoftness);
            cutoutMat.SetFloat(PropMinAlpha, minAlphaInsideCircle);
            cutoutMat.SetFloat(PropCutoutStrength, 0f);
            tilemapRenderer.material = cutoutMat;
        }
    }

    void OnDestroy()
    {
        if (cutoutMat != null) Destroy(cutoutMat);
    }

    void Start()
    {
        FindPlayer();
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
            playerSr = p.GetComponent<SpriteRenderer>() ?? p.GetComponentInChildren<SpriteRenderer>();
        }
    }

    void LateUpdate()
    {
        if (tilemap == null || cutoutMat == null) return;
        if (playerTransform == null)
        {
            FindPlayer();
            if (playerTransform == null) return;
        }

        // Tâm thân thực tế của Player (chuẩn theo SpriteRenderer.bounds.center, không lệch!)
        Vector3 bodyCenter = playerSr != null
            ? new Vector3(playerSr.bounds.center.x, playerSr.bounds.center.y, 0f)
            : playerTransform.position + new Vector3(0f, 1.05f, 0f);

        // CHỈ kích hoạt khi ít nhất 1 điểm trên thân Player (chân / bụng / đầu) THỰC SỰ nằm sau ô tán lá Cay!
        bool isBehindCanopy =
            HasCanopyAtWorld(bodyCenter) ||
            HasCanopyAtWorld(bodyCenter + new Vector3(0f, 0.35f, 0f)) ||
            HasCanopyAtWorld(bodyCenter + new Vector3(0f, -0.30f, 0f)) ||
            HasCanopyAtWorld(bodyCenter + new Vector3(0.28f, 0f, 0f)) ||
            HasCanopyAtWorld(bodyCenter + new Vector3(-0.28f, 0f, 0f));

        float targetStrength = isBehindCanopy ? 1f : 0f;
        currentStrength = Mathf.MoveTowards(currentStrength, targetStrength, fadeSpeed * Time.deltaTime);

        cutoutMat.SetVector(PropCutoutCenter, new Vector4(bodyCenter.x, bodyCenter.y, 0f, 0f));
        cutoutMat.SetFloat(PropCutoutRadius, cutoutRadius);
        cutoutMat.SetFloat(PropCutoutSoftness, cutoutSoftness);
        cutoutMat.SetFloat(PropMinAlpha, minAlphaInsideCircle);
        cutoutMat.SetFloat(PropCutoutStrength, currentStrength);
    }

    private bool HasCanopyAtWorld(Vector3 worldPos)
    {
        Vector3Int cell = tilemap.WorldToCell(worldPos);
        return tilemap.HasTile(cell);
    }

    public static void EnsureAttachedToCanopyLayer()
    {
        var allTilemaps = FindObjectsByType<Tilemap>(FindObjectsSortMode.None);
        foreach (var tm in allTilemaps)
        {
            if (tm == null) continue;
            string n = tm.gameObject.name;
            if (n.Equals("Cay", System.StringComparison.OrdinalIgnoreCase) ||
                n.IndexOf("Canopy", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (tm.GetComponent<TilemapCanopyOcclusionFader>() == null)
                {
                    tm.gameObject.AddComponent<TilemapCanopyOcclusionFader>();
                }
            }
        }
    }
}
