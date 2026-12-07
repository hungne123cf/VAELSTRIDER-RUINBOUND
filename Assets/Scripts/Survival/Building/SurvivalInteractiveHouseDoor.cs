using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Cửa nhà tương tác đóng/mở thủ công (KHÔNG hiện chữ hay popup):
/// - Chạm/bấm trực tiếp vào cánh cửa (khi đứng gần <= 2.8m) để MỞ hoặc ĐÓNG cửa.
/// - Có hiệu ứng cánh cửa xoay bản lề mượt 0.18s (mở lộ lối đi tối bên trong / đóng khít lại) + âm thanh cửa gỗ.
/// - Chỉ khi cửa đang MỞ mới cho phép đi qua cổng SurvivalIndoorDoorPortal (đang ĐÓNG sẽ chặn hoàn toàn).
/// </summary>
public class SurvivalInteractiveHouseDoor : MonoBehaviour
{
    public bool IsOpen { get; private set; } = false;

    private Transform doorLeafTf;
    private SpriteRenderer doorLeafSr;
    private SpriteRenderer lightBeamSr;
    private Collider2D portalTriggerCol;
    private Collider2D solidClosedCol;
    private SurvivalInteractiveHouseDoor pairedDoor;

    private Vector3 closedLeafScale = Vector3.one;
    private float animProgress = 0f; // 0 = đóng, 1 = mở
    private float doorBoxW = 1.0f;
    private float doorBoxH = 1.2f;
    private float tapRadius = 1.15f;
    private bool isIndoorExitDoor = false;

    private Transform cachedPlayerTf;
    private Camera cachedMainCam;
    private static Sprite cachedSolidSquareSprite;

    private static Sprite GetSolidSquareSprite()
    {
        if (cachedSolidSquareSprite != null) return cachedSolidSquareSprite;
        Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color[] px = new Color[16];
        for (int i = 0; i < 16; i++) px[i] = Color.white;
        tex.SetPixels(px);
        tex.Apply(false, false);
        cachedSolidSquareSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
        return cachedSolidSquareSprite;
    }

    public static SurvivalInteractiveHouseDoor AttachToDoor(
        Transform parent,
        Vector3 doorCenterPos,
        Sprite doorLeafSprite,
        float doorW,
        float doorH,
        int sortingOrder,
        Collider2D portalTrigger,
        bool addDarkBackplate = true,
        bool indoorExitSunlight = false)
    {
        GameObject root = new GameObject("InteractiveHouseDoor");
        root.transform.SetParent(parent, false);
        root.transform.position = doorCenterPos;

        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        Material mat = sh != null ? new Material(sh) : null;

        SpriteRenderer beamSr = null;
        if (indoorExitSunlight)
        {
            // Khi mở cửa ra ngoài trời từ trong phòng: hắt luồng ánh sáng ngoài trời (nắng vàng ban ngày / ánh trăng ban đêm)
            // tràn nhẹ lên sàn gỗ (KHÔNG dùng hố đen trông như đi xuống hầm!)
            GameObject beam = new GameObject("OutdoorLightSpill");
            beam.transform.SetParent(root.transform, false);
            beam.transform.localPosition = new Vector3(0f, doorH * 0.55f, 0f);
            beamSr = beam.AddComponent<SpriteRenderer>();
            beamSr.sprite = GetLightBeamSprite();
            if (mat != null) beamSr.material = mat;
            beamSr.color = new Color(1f, 0.94f, 0.68f, 0f);
            beamSr.sortingOrder = -425; // Nằm ngay trên sàn gỗ & dưới chân nhân vật
            beam.transform.localScale = new Vector3(doorW * 1.45f, doorH * 1.35f, 1f);
        }
        else if (addDarkBackplate)
        {
            // Cửa ngoài nhà nhìn vào trong: che kín hoàn toàn hình cánh cửa vẽ sẵn trên facade -> khi mở chỉ thấy lối vào tối (KHÔNG còn 2 lớp cửa!)
            GameObject back = new GameObject("DoorwayDarkOpening");
            back.transform.SetParent(root.transform, false);
            back.transform.localPosition = Vector3.zero;
            var bSr = back.AddComponent<SpriteRenderer>();
            bSr.sprite = GetSolidSquareSprite();
            if (mat != null) bSr.material = mat;
            bSr.color = new Color(0.05f, 0.04f, 0.04f, 1f);
            bSr.sortingOrder = sortingOrder - 1;
            back.transform.localScale = new Vector3(doorW * 0.96f, doorH * 0.96f, 1f);
        }

        // Trục bản lề đặt ở mép trái cánh cửa để xoay mở sang trái tự nhiên
        GameObject hinge = new GameObject("DoorHingePivot");
        hinge.transform.SetParent(root.transform, false);
        hinge.transform.localPosition = new Vector3(-doorW * 0.42f, 0f, 0f);

        GameObject leaf = new GameObject("DoorLeaf");
        leaf.transform.SetParent(hinge.transform, false);
        leaf.transform.localPosition = new Vector3(doorW * 0.42f, 0f, 0f);
        var lSr = leaf.AddComponent<SpriteRenderer>();
        lSr.sprite = doorLeafSprite;
        if (mat != null) lSr.material = mat;
        lSr.sortingOrder = sortingOrder;

        if (doorLeafSprite != null && doorLeafSprite.bounds.size.x > 0.01f && doorLeafSprite.bounds.size.y > 0.01f)
        {
            leaf.transform.localScale = new Vector3(
                doorW / doorLeafSprite.bounds.size.x,
                doorH / doorLeafSprite.bounds.size.y,
                1f);
        }

        // Collider cứng chặn đi qua khi cửa đang ĐÓNG
        var solidCol = root.AddComponent<BoxCollider2D>();
        solidCol.isTrigger = false;
        solidCol.size = new Vector2(doorW * 0.92f, doorH * 0.45f);
        solidCol.offset = new Vector2(0f, -doorH * 0.12f);

        var door = root.AddComponent<SurvivalInteractiveHouseDoor>();
        door.doorLeafTf = hinge.transform;
        door.doorLeafSr = lSr;
        door.lightBeamSr = beamSr;
        door.isIndoorExitDoor = indoorExitSunlight;
        door.closedLeafScale = Vector3.one;
        door.portalTriggerCol = portalTrigger;
        door.solidClosedCol = solidCol;
        door.doorBoxW = doorW;
        door.doorBoxH = doorH;
        door.tapRadius = Mathf.Max(1.05f, Mathf.Max(doorW, doorH) * 0.85f);
        door.ApplyStateImmediate(open: false);
        return door;
    }

    /// <summary>Đồng bộ 2 chiều giữa Cửa Ngoài Nhà và Cửa Trong Phòng để mở/đóng bên nào bên kia cũng giữ đúng trạng thái!</summary>
    public void LinkPairedDoor(SurvivalInteractiveHouseDoor other)
    {
        if (other == null || other == this) return;
        pairedDoor = other;
        other.pairedDoor = this;
    }

    public void ApplyStateImmediate(bool open)
    {
        IsOpen = open;
        animProgress = open ? 1f : 0f;
        UpdateVisualAndColliders();
    }

    public void ToggleDoor()
    {
        SetOpenState(!IsOpen, playSound: true, syncPair: true);
    }

    public void SetOpenState(bool open, bool playSound, bool syncPair)
    {
        IsOpen = open;
        if (playSound && SoundManager.Instance != null)
        {
            if (IsOpen) SoundManager.Instance.PlayChestOpen();
            else SoundManager.Instance.PlayHitImpact();
        }
        UpdateVisualAndColliders();
        if (syncPair && pairedDoor != null && pairedDoor.IsOpen != open)
        {
            pairedDoor.ApplyStateImmediate(open);
        }
    }

    private void UpdateVisualAndColliders()
    {
        if (portalTriggerCol != null) portalTriggerCol.enabled = IsOpen;
        if (solidClosedCol != null) solidClosedCol.enabled = !IsOpen;

        if (doorLeafTf != null)
        {
            float sx = Mathf.Lerp(1f, 0.14f, animProgress);
            doorLeafTf.localScale = new Vector3(closedLeafScale.x * sx, closedLeafScale.y, 1f);
        }
        if (doorLeafSr != null)
        {
            float shade = Mathf.Lerp(1f, 0.72f, animProgress);
            doorLeafSr.color = new Color(shade, shade, shade, 1f);
        }
        if (lightBeamSr != null)
        {
            bool night = SurvivalDayNightCycle.IsNightTime;
            Color beamCol = night
                ? new Color(0.55f, 0.74f, 1f, 0.24f * animProgress)
                : new Color(1f, 0.94f, 0.68f, 0.42f * animProgress);
            lightBeamSr.color = beamCol;
        }
    }

    private static Sprite cachedLightBeamSprite;
    private static Sprite GetLightBeamSprite()
    {
        if (cachedLightBeamSprite != null) return cachedLightBeamSprite;
        const int w = 32, h = 32;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        Color[] px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float vy = y / (float)(h - 1); // 0 = sát mép cửa dưới (sáng nhất), 1 = sâu trong phòng (mờ dần)
            float halfWidth = Mathf.Lerp(0.32f, 0.49f, vy); // Hình thang loe ánh sáng nắng tự nhiên
            for (int x = 0; x < w; x++)
            {
                float nx = Mathf.Abs((x / (float)(w - 1)) - 0.5f);
                float edgeSoft = Mathf.Clamp01((halfWidth - nx) / 0.08f);
                float fade = (1f - vy) * (1f - vy * 0.45f) * edgeSoft;
                px[y * w + x] = new Color(1f, 1f, 1f, fade);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, false);
        cachedLightBeamSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 32f);
        return cachedLightBeamSprite;
    }

    private void Update()
    {
        // 1. Chuyển động bản lề đóng/mở mượt 0.18s
        float target = IsOpen ? 1f : 0f;
        if (Mathf.Abs(animProgress - target) > 0.002f)
        {
            animProgress = Mathf.MoveTowards(animProgress, target, Time.deltaTime / 0.18f);
            UpdateVisualAndColliders();
        }

        if (PlayerHealth.IsPlayerDead || Time.timeScale <= 0.001f) return;
        if (SurvivalBuildModeUI.Instance != null && SurvivalBuildModeUI.Instance.IsBuildModeActive) return;
        if (SurvivalStorageChestUI.Instance != null && SurvivalStorageChestUI.Instance.IsOpen) return;
        if (SurvivalBedUI.Instance != null && SurvivalBedUI.Instance.IsOpen) return;
        if (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) return;
        if (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen) return;

        // 2. Bắt chạm trực tiếp vào cửa (KHÔNG hiện chữ hay popup!)
        if (!TryGetTapScreenPos(out Vector2 screenPos, out int pointerId)) return;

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
        // Kiểm tra chạm trên TOÀN BỘ khung cửa (kể cả khi cửa đang MỞ và cánh thu hẹp lại -> đóng cửa siêu dễ!)
        float pad = Application.isMobilePlatform ? 0.42f : 0.30f;
        bool inDoorFrame = Mathf.Abs(wp.x - transform.position.x) <= (doorBoxW * 0.5f + pad)
                        && Mathf.Abs(wp.y - transform.position.y) <= (doorBoxH * 0.5f + pad);
        if (!inDoorFrame && !SurvivalChair.IsTapInsideSpriteBounds(wp, doorLeafSr, transform.position, tapRadius, 0.38f)) return;

        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayerTf = p.transform;
            else return;
        }

        // Tầm với thoải mái 4.2m để đứng hơi xa một chút vẫn đóng/mở cửa dễ dàng!
        if (Vector2.Distance(cachedPlayerTf.position, transform.position) <= 4.2f)
        {
            ToggleDoor();
        }
    }

    private static bool TryGetTapScreenPos(out Vector2 screenPos, out int pointerId)
    {
        screenPos = Vector2.zero;
        pointerId = -1;
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.touchCount == 1 && Input.GetTouch(0).phase == TouchPhase.Began)
        {
            var t = Input.GetTouch(0);
            screenPos = t.position;
            pointerId = t.fingerId;
            return true;
        }
        if (Input.GetMouseButtonDown(0))
        {
            screenPos = Input.mousePosition;
            return true;
        }
#elif ENABLE_INPUT_SYSTEM
        if (UnityEngine.InputSystem.Touchscreen.current != null &&
            UnityEngine.InputSystem.Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
        {
            screenPos = UnityEngine.InputSystem.Touchscreen.current.primaryTouch.position.ReadValue();
            pointerId = UnityEngine.InputSystem.Touchscreen.current.primaryTouch.touchId.ReadValue();
            return true;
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
