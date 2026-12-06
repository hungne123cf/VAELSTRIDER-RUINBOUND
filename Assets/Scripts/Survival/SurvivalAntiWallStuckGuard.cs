using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Chống Kẹt Tường Tuyệt Đối (Anti-Wall-Stuck Guard)
/// - Chạy siêu nhẹ trong Chế Độ Sinh Tồn (quét 12.5 lần/giây = ~0.001ms CPU trên Android).
/// - Bất kể người chơi cố ý hay vô tình bị kẹt vào tường/cột/đá/gốc cây (do Dash, Tele, đẩy lùi hay tải Save):
///   lập tức đẩy Player ra điểm trống gần nhất (hoặc vị trí an toàn gần nhất trước đó)!
/// </summary>
public class SurvivalAntiWallStuckGuard : MonoBehaviour
{
    public static SurvivalAntiWallStuckGuard Instance { get; private set; }

    private Tilemap tmMatDat, tmTuong, tmThanh, tmDa, tmCayGoc;
    private Tilemap tmIntFloor, tmIntWall;
    private BoundsInt outdoorBounds;
    private bool tilemapsReady = false;

    private Transform playerTf;
    private Rigidbody2D playerRb;
    private Collider2D playerCol;
    private Vector3 lastSafePos = Vector3.zero;
    private bool hasSafePos = false;
    private float checkTimer = 0f;
    private bool isEjecting = false;
    private Vector3 ejectStartPos;
    private Vector3 ejectTargetPos;
    private float ejectElapsed = 0f;
    private const float EJECT_DURATION = 0.14f;

    public static SurvivalAntiWallStuckGuard EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;

        var existing = FindAnyObjectByType<SurvivalAntiWallStuckGuard>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalAntiWallStuckGuard");
        Instance = go.AddComponent<SurvivalAntiWallStuckGuard>();
        return Instance;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void CacheTilemaps()
    {
        if (tilemapsReady && tmMatDat != null) return;
        Grid g = FindAnyObjectByType<Grid>();
        if (g == null) return;

        Tilemap FindTm(string n)
        {
            Transform t = g.transform.Find(n);
            return t != null ? t.GetComponent<Tilemap>() : null;
        }

        tmMatDat   = FindTm("MatDat");
        tmTuong    = FindTm("Tuong");
        tmThanh    = FindTm("BacThem_Thanh");
        tmDa       = FindTm("Da");
        tmCayGoc   = FindTm("Cay_Goc");
        tmIntFloor = FindTm("RuinNW_InteriorFloor");
        tmIntWall  = FindTm("RuinNW_InteriorWall");

        if (tmMatDat != null)
        {
            tmMatDat.CompressBounds();
            outdoorBounds = tmMatDat.cellBounds;
            tilemapsReady = true;
        }
    }

    private void Update()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene() || PlayerHealth.IsPlayerDead || Time.timeScale <= 0.001f)
            return;
        if (SurvivalIndoorDoorPortal.IsPlayerInHouseInterior)
            return;

        // Nếu đang trượt đẩy êm ra khỏi tường (0.14s, 1 lần duy nhất -> 0 giật!)
        if (isEjecting && playerTf != null)
        {
            ejectElapsed += Time.deltaTime;
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(ejectElapsed / EJECT_DURATION));
            Vector3 nextPos = Vector3.Lerp(ejectStartPos, ejectTargetPos, u);
            nextPos.z = playerTf.position.z;
            playerTf.position = nextPos;
            if (playerRb != null) playerRb.linearVelocity = Vector2.zero;

            if (ejectElapsed >= EJECT_DURATION)
            {
                isEjecting = false;
            }
            return;
        }

        checkTimer -= Time.deltaTime;
        if (checkTimer > 0f) return;
        checkTimer = 0.12f;

        CacheTilemaps();
        if (!tilemapsReady) return;

        if (playerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
            {
                playerTf = p.transform;
                playerRb = p.GetComponent<Rigidbody2D>();
                playerCol = p.GetComponent<Collider2D>();
            }
            else return;
        }

        Vector3 curPos = playerTf.position;
        // BẮT BUỘC đo theo TÂM COLLIDER CHÂN (playerCol.bounds.center), KHÔNG đo theo transform.position (ngang ngực)!
        // Vì góc nhìn 2D Top-Down khi đi sát phía dưới tường thì ngực/đầu đè lên tường là hoàn toàn bình thường, chỉ chân mới chạm tường.
        Vector3 footCheckPos = (playerCol != null && playerCol.enabled) ? playerCol.bounds.center : curPos;
        Vector3 footOffset = footCheckPos - curPos;
        bool isIndoors = SurvivalIndoorDoorPortal.IsPlayerIndoors;

        if (IsTrulyEmbeddedInWall(footCheckPos, isIndoors))
        {
            ejectStartPos = curPos;
            Vector3 safeFootPos = FindNearestClearExit(footCheckPos, isIndoors);
            ejectTargetPos = safeFootPos - footOffset;
            ejectTargetPos.z = curPos.z;
            ejectElapsed = 0f;
            isEjecting = true;
            if (playerRb != null) playerRb.linearVelocity = Vector2.zero;
        }
        else if (!IsPointInSolidTile(footCheckPos, isIndoors))
        {
            lastSafePos = curPos;
            hasSafePos = true;
        }
    }

    /// <summary>
    /// Chỉ tính là KẸT THẬT SỰ khi:
    /// 1) Player bị lọt ra ngoài dải tường bao viền map, HOẶC
    /// 2) Ô chân hiện tại VÀ cả 4 ô kề xung quanh (Trên/Dưới/Trái/Phải) đều là ô tường cứng (bị bao vây hoàn toàn trong lõi tường/tháp)!
    /// -> Đi sát mép tường, bậc thang góc Tháp Đá Cam, cây hay đá sẽ TUYỆT ĐỐI KHÔNG BAO GIỜ bị đẩy nhầm!
    /// </summary>
    private bool IsTrulyEmbeddedInWall(Vector3 footPos, bool isIndoors)
    {
        if (isIndoors)
        {
            if (tmIntWall == null) return false;
            Vector3Int c = tmIntWall.WorldToCell(footPos);
            return tmIntWall.HasTile(c)
                && tmIntWall.HasTile(c + Vector3Int.up)
                && tmIntWall.HasTile(c + Vector3Int.down)
                && tmIntWall.HasTile(c + Vector3Int.left)
                && tmIntWall.HasTile(c + Vector3Int.right);
        }
        else
        {
            if (tmMatDat == null) return false;
            Vector3Int c = tmMatDat.WorldToCell(footPos);

            // 1. Nằm trong dải tường bao ngoài cùng của bản đồ -> chắc chắn đang kẹt biên!
            if (c.x <= outdoorBounds.xMin || c.x >= outdoorBounds.xMax - 1 ||
                c.y <= outdoorBounds.yMin || c.y >= outdoorBounds.yMax - 4)
                return true;

            // 2. Bị bao vây cả 4 hướng bên trong lõi tường/tháp (không bao giờ dính mép/bậc thang góc!)
            return HasWallAtCell(c)
                && HasWallAtCell(c + Vector3Int.up)
                && HasWallAtCell(c + Vector3Int.down)
                && HasWallAtCell(c + Vector3Int.left)
                && HasWallAtCell(c + Vector3Int.right);
        }
    }

    private bool HasWallAtCell(Vector3Int c)
    {
        if (tmTuong != null && tmTuong.HasTile(c)) return true;
        if (tmThanh != null && tmThanh.HasTile(c)) return true;
        return false;
    }

    private bool IsPointInSolidTile(Vector3 worldPos, bool isIndoors)
    {
        if (isIndoors)
        {
            if (tmIntWall == null) return false;
            Vector3Int c = tmIntWall.WorldToCell(worldPos);
            return tmIntWall.HasTile(c);
        }
        else
        {
            if (tmMatDat == null) return false;
            Vector3Int c = tmMatDat.WorldToCell(worldPos);

            // Rơi ra ngoài mép tường bao ngoài trời
            if (c.x <= outdoorBounds.xMin || c.x >= outdoorBounds.xMax - 1 ||
                c.y <= outdoorBounds.yMin || c.y >= outdoorBounds.yMax - 4)
                return true;

            if (tmTuong  != null && tmTuong.HasTile(c))  return true;
            if (tmThanh  != null && tmThanh.HasTile(c))  return true;
            if (tmDa     != null && tmDa.HasTile(c))     return true;
            if (tmCayGoc != null && tmCayGoc.HasTile(c)) return true;
            if (SurvivalBuildingGrid.Instance != null && SurvivalBuildingGrid.Instance.IsPointBlockedForPlayer(worldPos)) return true;
            return false;
        }
    }

    private bool IsSpotCompletelyFree(Vector3 worldPos, bool isIndoors)
    {
        if (IsPointInSolidTile(worldPos, isIndoors)) return false;

        // Kiểm tra thêm bán kính hẹp xung quanh để đẩy ra hẳn ngoài mép tường
        Vector3[] offsets = { new Vector3(0.45f, 0, 0), new Vector3(-0.45f, 0, 0), new Vector3(0, 0.45f, 0), new Vector3(0, -0.45f, 0) };
        for (int i = 0; i < offsets.Length; i++)
        {
            if (IsPointInSolidTile(worldPos + offsets[i], isIndoors)) return false;
        }

        if (!isIndoors && InteractivePixelWater2D.IsAnyPointInWater(worldPos, 0.25f))
            return false;

        return true;
    }

    private Vector3 FindNearestClearExit(Vector3 stuckPos, bool isIndoors)
    {
        for (float r = 0.6f; r <= 7.2f; r += 0.6f)
        {
            for (int deg = 0; deg < 360; deg += 30)
            {
                float rad = deg * Mathf.Deg2Rad;
                Vector3 cand = stuckPos + new Vector3(Mathf.Cos(rad) * r, Mathf.Sin(rad) * r, 0f);
                if (IsSpotCompletelyFree(cand, isIndoors)) return cand;
            }
        }

        if (hasSafePos && !IsPointInSolidTile(lastSafePos, isIndoors))
            return lastSafePos;

        return isIndoors ? stuckPos : Vector3.zero;
    }
}
