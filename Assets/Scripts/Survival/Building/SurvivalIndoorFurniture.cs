using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public enum ChairFacing { Down = 0, Right = 1, Left = 2 }

/// <summary>
/// Ghế ngồi tương tác trong nhà (Ghế gỗ quanh bàn ăn / Ghế băng dài):
/// - Chạm trực tiếp vào ghế (khi đứng gần <= 2.6m) -> nhân vật ngồi gọn lên mặt ghế (mông chạm mặt ghế, 2 chân thò xuống mép ghế),
///   ghế quay ngang thì nhân vật cũng xoay ngang theo hướng ghế!
/// - Đẩy Joystick / bấm WASD / chạm lại vào ghế để đứng dậy ngay lập tức.
/// </summary>
public class SurvivalChair : MonoBehaviour
{
    public static SurvivalChair ActiveSeatedChair { get; private set; }
    public static bool IsPlayerSitting => ActiveSeatedChair != null;

    private Vector3 seatOffset = new Vector3(0f, 0.02f, 0f);
    private float tapRadius = 0.75f;
    private ChairFacing chairFacing = ChairFacing.Down;
    private int forcedMinSortingOrder = int.MinValue;

    private GameObject seatedPlayerObj;
    private PlayerController seatedCtrl;
    private Rigidbody2D seatedRb;
    private SpriteRenderer seatedPlayerSr;
    private Vector3 savedStandPos;
    private GameObject sitVisualActor;
    private float healTickTimer = 0f;

    private static Sprite cachedSitDownSprite;
    private static Sprite cachedSitSideSprite;
    private static Camera cachedMainCam;
    private SpriteRenderer cachedChairSr;

    /// <summary>
    /// Kiểm tra vùng chạm khớp 100% toàn bộ khung hình pixel (SpriteRenderer.bounds) của vật phẩm
    /// + nới biên thông minh cho ngón tay Mobile (+0.30m trên Android, +0.20m trên PC) để bấm cực nhạy!
    /// </summary>
    public static bool IsTapInsideSpriteBounds(Vector2 tapWorldPos, SpriteRenderer sr, Vector2 fallbackCenter, float minRadius = 0.78f, float mobilePad = 0.30f)
    {
        float pad = Application.isMobilePlatform ? mobilePad : (mobilePad * 0.65f);
        if (sr != null && sr.sprite != null && sr.bounds.size.x > 0.05f && sr.bounds.size.y > 0.05f)
        {
            Bounds b = sr.bounds;
            if (tapWorldPos.x >= b.min.x - pad && tapWorldPos.x <= b.max.x + pad &&
                tapWorldPos.y >= b.min.y - pad && tapWorldPos.y <= b.max.y + pad)
                return true;
        }
        return Vector2.Distance(tapWorldPos, fallbackCenter) <= (minRadius + pad * 0.5f);
    }

    public static SurvivalChair Attach(GameObject go, Vector3 seatLocalOffset, float radius = 0.72f, ChairFacing facing = ChairFacing.Down, int minSortingOrder = int.MinValue)
    {
        var chair = go.AddComponent<SurvivalChair>();
        chair.seatOffset = seatLocalOffset;
        chair.tapRadius = radius;
        chair.chairFacing = facing;
        chair.forcedMinSortingOrder = minSortingOrder;
        chair.cachedChairSr = go.GetComponent<SpriteRenderer>();
        return chair;
    }

    private static Sprite GetSitPoseSprite(ChairFacing facing)
    {
        if (facing == ChairFacing.Right || facing == ChairFacing.Left)
        {
            if (cachedSitSideSprite != null) return cachedSitSideSprite;
            Texture2D sideSit = Resources.Load<Texture2D>("Survival/Building/player_sit_side");
            if (sideSit != null)
            {
                sideSit.filterMode = FilterMode.Point;
                sideSit.wrapMode = TextureWrapMode.Clamp;
                int fw = Mathf.Min(sideSit.width, sideSit.height);
                cachedSitSideSprite = Sprite.Create(sideSit, new Rect(0, 0, fw, sideSit.height), new Vector2(0.5f, 0.5f), 32f);
                return cachedSitSideSprite;
            }
            // Dùng frame nhìn ngang từ bộ bơi/nhân vật (nếu có) hoặc fallback dáng ngồi
            Texture2D swimRight = Resources.Load<Texture2D>("Survival/Swimming/swim_right");
            if (swimRight != null && swimRight.width >= 96)
            {
                swimRight.filterMode = FilterMode.Point;
                swimRight.wrapMode = TextureWrapMode.Clamp;
                cachedSitSideSprite = Sprite.Create(swimRight, new Rect(0, 0, 96, swimRight.height), new Vector2(0.5f, 0.5f), 38f);
                return cachedSitSideSprite;
            }
        }

        if (cachedSitDownSprite != null) return cachedSitDownSprite;
        Texture2D customSit = Resources.Load<Texture2D>("Survival/Building/player_sit");
        if (customSit != null)
        {
            customSit.filterMode = FilterMode.Point;
            customSit.wrapMode = TextureWrapMode.Clamp;
            int fw = Mathf.Min(customSit.width, customSit.height);
            cachedSitDownSprite = Sprite.Create(customSit, new Rect(0, 0, fw, customSit.height), new Vector2(0.5f, 0.5f), 32f);
            return cachedSitDownSprite;
        }
        Texture2D sleepTex = Resources.Load<Texture2D>("Survival/Building/player_sleep_seq");
        if (sleepTex != null && sleepTex.width >= 64 * 4)
        {
            sleepTex.filterMode = FilterMode.Point;
            sleepTex.wrapMode = TextureWrapMode.Clamp;
            int frameIdx = Mathf.Min(3, (sleepTex.width / 64) - 1);
            cachedSitDownSprite = Sprite.Create(sleepTex, new Rect(frameIdx * 64, 0, 64, 64), new Vector2(0.5f, 0.5f), 36f);
        }
        return cachedSitDownSprite;
    }

    private void OnDisable()
    {
        if (ActiveSeatedChair == this) StandUp();
    }

    private void OnDestroy()
    {
        if (ActiveSeatedChair == this) StandUp();
    }

    public void SitDown(GameObject playerObj)
    {
        if (playerObj == null || PlayerHealth.IsPlayerDead) return;
        if (ActiveSeatedChair != null && ActiveSeatedChair != this)
            ActiveSeatedChair.StandUp();

        ActiveSeatedChair = this;
        seatedPlayerObj = playerObj;
        savedStandPos = playerObj.transform.position;
        seatedCtrl = playerObj.GetComponent<PlayerController>();
        seatedRb = playerObj.GetComponent<Rigidbody2D>();
        seatedPlayerSr = playerObj.GetComponent<SpriteRenderer>() ?? playerObj.GetComponentInChildren<SpriteRenderer>();

        if (seatedCtrl != null) seatedCtrl.enabled = false;
        if (seatedRb != null) seatedRb.linearVelocity = Vector2.zero;

        Vector3 seatWorld = transform.position + seatOffset;
        playerObj.transform.position = new Vector3(seatWorld.x, seatWorld.y, savedStandPos.z);

        Sprite sitSp = GetSitPoseSprite(chairFacing);
        if (sitSp != null && seatedPlayerSr != null)
        {
            seatedPlayerSr.enabled = false;
            sitVisualActor = new GameObject("PlayerSitPoseActor");
            // Đặt chuẩn giữa mặt đệm ghế để mông ngồi gọn trên mặt ghế & 2 chân gập thả xuống mép trước!
            sitVisualActor.transform.position = new Vector3(seatWorld.x, seatWorld.y + 0.14f, 0f);
            var sr = sitVisualActor.AddComponent<SpriteRenderer>();
            sr.sprite = sitSp;
            sr.flipX = (chairFacing == ChairFacing.Left);
            Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (sh != null) sr.material = new Material(sh);
            int chairOrder = cachedChairSr != null ? cachedChairSr.sortingOrder : AutoDepthSort.GetSortingOrderForY(transform.position.y - 0.35f) + 6;
            sr.sortingOrder = Mathf.Max(chairOrder + 1, forcedMinSortingOrder);
            sitVisualActor.transform.localScale = Vector3.one;
        }

        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
    }

    public void StandUp()
    {
        if (ActiveSeatedChair == this) ActiveSeatedChair = null;
        if (sitVisualActor != null)
        {
            Destroy(sitVisualActor);
            sitVisualActor = null;
        }
        if (seatedPlayerSr != null) seatedPlayerSr.enabled = true;
        if (seatedPlayerObj != null) seatedPlayerObj.transform.position = savedStandPos;
        if (seatedCtrl != null) seatedCtrl.enabled = true;

        seatedPlayerObj = null;
        seatedCtrl = null;
        seatedRb = null;
        seatedPlayerSr = null;
    }

    private void Update()
    {
        if (PlayerHealth.IsPlayerDead || Time.timeScale <= 0.001f)
        {
            if (ActiveSeatedChair == this) StandUp();
            return;
        }

        // 1. Khi đang ngồi: hồi nhẹ Lý Trí & HP; đẩy phím/joystick di chuyển sẽ đứng dậy ngay!
        if (ActiveSeatedChair == this)
        {
            if (IsMoveInputPressed())
            {
                StandUp();
                return;
            }

            if (SurvivalStatusSystem.Instance != null)
                SurvivalStatusSystem.Instance.AddSanity(1.6f * Time.deltaTime);

            healTickTimer += Time.deltaTime;
            if (healTickTimer >= 1.5f)
            {
                healTickTimer = 0f;
                var ph = PlayerHealth.Instance;
                if (ph != null && !ph.IsDead && ph.CurrentHealth < ph.MaxHealth)
                    ph.HealDirect(Mathf.Max(2, Mathf.RoundToInt(ph.MaxHealth * 0.01f)));
            }
        }

        // 2. Bắt chạm trực tiếp vào ghế (không popup, không chữ rườm rà)
        if (SurvivalBuildModeUI.Instance != null && SurvivalBuildModeUI.Instance.IsBuildModeActive) return;
        if (SurvivalStorageChestUI.Instance != null && SurvivalStorageChestUI.Instance.IsOpen) return;
        if (SurvivalBedUI.Instance != null && SurvivalBedUI.Instance.IsOpen) return;
        if (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) return;
        if (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen) return;

        if (!TryGetTap(out Vector2 screenPos, out int pointerId)) return;
        if (EventSystem.current != null)
        {
            bool overUI = pointerId >= 0
                ? EventSystem.current.IsPointerOverGameObject(pointerId)
                : EventSystem.current.IsPointerOverGameObject();
            if (overUI) return;
        }

        if (cachedMainCam == null) cachedMainCam = Camera.main;
        if (cachedMainCam == null) return;
        Vector3 wp = cachedMainCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -cachedMainCam.transform.position.z));
        wp.z = 0f;
        if (!IsTapInsideSpriteBounds(wp, cachedChairSr, transform.position, tapRadius, 0.32f)) return;

        if (ActiveSeatedChair == this)
        {
            StandUp();
            return;
        }

        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null && Vector2.Distance(p.transform.position, transform.position) <= 3.5f)
        {
            SitDown(p);
        }
    }

    private bool IsMoveInputPressed()
    {
        if (Mathf.Abs(Input.GetAxisRaw("Horizontal")) > 0.25f || Mathf.Abs(Input.GetAxisRaw("Vertical")) > 0.25f)
            return true;
        if (seatedCtrl != null && seatedCtrl.MoveInput.sqrMagnitude > 0.12f)
            return true;
        return false;
    }

    internal static bool TryGetTap(out Vector2 screenPos, out int pointerId)
    {
        screenPos = Vector2.zero;
        pointerId = -1;
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.touchCount > 0)
        {
            Touch t = Input.GetTouch(0);
            if (t.phase == TouchPhase.Began)
            {
                screenPos = t.position;
                pointerId = t.fingerId;
                return true;
            }
            return false;
        }
        if (Input.GetMouseButtonDown(0))
        {
            screenPos = Input.mousePosition;
            return true;
        }
#elif ENABLE_INPUT_SYSTEM
        if (UnityEngine.InputSystem.Touchscreen.current != null)
        {
            var pt = UnityEngine.InputSystem.Touchscreen.current.primaryTouch;
            if (pt.press.wasPressedThisFrame)
            {
                screenPos = pt.position.ReadValue();
                pointerId = pt.touchId.ReadValue();
                return true;
            }
        }
        if (UnityEngine.InputSystem.Mouse.current != null &&
            UnityEngine.InputSystem.Mouse.current.leftButton.wasPressedThisFrame)
        {
            screenPos = UnityEngine.InputSystem.Mouse.current.position.ReadValue();
            return true;
        }
#endif
        return false;
    }
}

/// <summary>
/// Lò Sưởi hoạt động thật trong Phòng Nội Thất:
/// - Mặc định đang cháy bập bùng với ngọn lửa & ánh cam ấm áp (chạm vào để Bật/Tắt lửa).
/// - Khi đang cháy: sưởi ấm phòng lên 25°C, hong khô cực nhanh, hồi Lý Trí +2.2/s!
/// </summary>
public class SurvivalIndoorFireplace : MonoBehaviour
{
    public static readonly List<SurvivalIndoorFireplace> ActiveFireplaces = new List<SurvivalIndoorFireplace>(16);

    public bool IsLit { get; private set; } = true;

    private SpriteRenderer flameSr;
    private SpriteRenderer glowSr;
    private SpriteRenderer cachedFireplaceSr;
    private float animTimer = 0f;
    private static Sprite cachedFlameSprite;
    private static Camera cachedMainCam;

    public static bool IsPlayerNearLitFireplace(Vector2 playerPos, float radius = 6.5f)
    {
        float rSq = radius * radius;
        for (int i = 0; i < ActiveFireplaces.Count; i++)
        {
            var fp = ActiveFireplaces[i];
            if (fp != null && fp.IsLit && fp.gameObject.activeInHierarchy)
            {
                if (((Vector2)fp.transform.position - playerPos).sqrMagnitude <= rSq)
                    return true;
            }
        }
        return false;
    }

    public static SurvivalIndoorFireplace Attach(GameObject fireplaceGo)
    {
        var fp = fireplaceGo.AddComponent<SurvivalIndoorFireplace>();
        fp.cachedFireplaceSr = fireplaceGo.GetComponent<SpriteRenderer>();
        fp.BuildFireVisuals();
        return fp;
    }

    private void OnEnable()
    {
        if (!ActiveFireplaces.Contains(this)) ActiveFireplaces.Add(this);
    }

    private void OnDisable()
    {
        ActiveFireplaces.Remove(this);
    }

    private void BuildFireVisuals()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        Material mat = sh != null ? new Material(sh) : null;

        int baseOrder = AutoDepthSort.GetSortingOrderForY(transform.position.y - 0.9f) + 3;

        // 1. Ánh sáng cam ấm dịu tỏa ra sàn trước lò sưởi (KHÔNG vẽ ngọn lửa tam giác thò ra ngoài!)
        GameObject glowObj = new GameObject("FireplaceWarmGlow");
        glowObj.transform.SetParent(transform, false);
        glowObj.transform.localPosition = new Vector3(0f, -0.66f, 0f);
        glowSr = glowObj.AddComponent<SpriteRenderer>();
        glowSr.sprite = ProceduralSpriteUtility.GetSoftCircleSprite();
        if (mat != null) glowSr.material = mat;
        glowSr.sortingOrder = -424;
        glowSr.color = new Color(1f, 0.56f, 0.16f, 0.34f);
        glowObj.transform.localScale = new Vector3(3.2f, 2.4f, 1f);
        flameSr = null;
    }

    private static Sprite GetFlameSprite()
    {
        if (cachedFlameSprite != null) return cachedFlameSprite;
        const int sz = 16;
        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color32[] px = new Color32[sz * sz];
        Color32 cOut = new Color32(235, 86, 20, 235);
        Color32 cMid = new Color32(255, 168, 36, 245);
        Color32 cIn  = new Color32(255, 244, 148, 255);
        Color32 cClr = new Color32(0, 0, 0, 0);

        for (int y = 0; y < sz; y++)
        {
            float ny = y / (float)(sz - 1);
            float maxR = Mathf.Lerp(0.45f, 0.05f, ny);
            for (int x = 0; x < sz; x++)
            {
                float nx = Mathf.Abs((x / (float)(sz - 1)) - 0.5f);
                if (nx <= maxR)
                {
                    if (nx < maxR * 0.42f && ny < 0.52f) px[y * sz + x] = cIn;
                    else if (nx < maxR * 0.74f && ny < 0.78f) px[y * sz + x] = cMid;
                    else px[y * sz + x] = cOut;
                }
                else px[y * sz + x] = cClr;
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        cachedFlameSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.1f), 16f);
        return cachedFlameSprite;
    }

    private void Update()
    {
        if (IsLit)
        {
            animTimer += Time.deltaTime;
            float flick = 0.90f + 0.14f * Mathf.Sin(animTimer * 13.5f) + 0.06f * Mathf.Cos(animTimer * 23f);
            if (flameSr != null)
            {
                flameSr.enabled = true;
                flameSr.transform.localScale = new Vector3(0.32f * flick, 0.32f * (2f - flick), 1f);
            }
            if (glowSr != null)
            {
                glowSr.enabled = true;
                glowSr.color = new Color(1f, 0.56f, 0.16f, 0.28f + 0.08f * flick);
            }
        }
        else
        {
            if (flameSr != null && flameSr.enabled) flameSr.enabled = false;
            if (glowSr != null && glowSr.enabled) glowSr.enabled = false;
        }

        if (PlayerHealth.IsPlayerDead || Time.timeScale <= 0.001f) return;
        if (SurvivalBuildModeUI.Instance != null && SurvivalBuildModeUI.Instance.IsBuildModeActive) return;
        if (SurvivalStorageChestUI.Instance != null && SurvivalStorageChestUI.Instance.IsOpen) return;
        if (SurvivalBedUI.Instance != null && SurvivalBedUI.Instance.IsOpen) return;
        if (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) return;
        if (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen) return;

        if (!SurvivalChair.TryGetTap(out Vector2 screenPos, out int pointerId)) return;
        if (EventSystem.current != null)
        {
            bool overUI = pointerId >= 0
                ? EventSystem.current.IsPointerOverGameObject(pointerId)
                : EventSystem.current.IsPointerOverGameObject();
            if (overUI) return;
        }

        if (cachedMainCam == null) cachedMainCam = Camera.main;
        if (cachedMainCam == null) return;
        Vector3 wp = cachedMainCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -cachedMainCam.transform.position.z));
        wp.z = 0f;
        if (!SurvivalChair.IsTapInsideSpriteBounds(wp, cachedFireplaceSr, transform.position, 1.15f, 0.30f)) return;

        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null && Vector2.Distance(p.transform.position, transform.position) <= 2.8f)
        {
            IsLit = !IsLit;
            if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        }
    }
}
