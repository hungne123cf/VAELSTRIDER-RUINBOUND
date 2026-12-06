using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Mặt Trời & Đổ Bóng Động Theo Hướng Nắng (SurvivalSunShadowSystem)
/// 1. Mặt Trời di chuyển theo cung vòm trên bầu trời từ Bình Minh (Đông -> phải) -> Trưa (giữa đỉnh) -> Hoàng Hôn (Tây -> trái).
///    - Tự ẩn khi Ban Đêm hoặc khi Player vào Trong Nhà / Hang Động; dịu mờ qua mây khi trời Mưa/Tuyết.
/// 2. Đổ bóng động thực tế dưới ánh nắng cho MỌI sự vật ngoài trời:
///    - Nhân vật chính (Player): Bóng tiếp xúc dưới chân + bóng đổ dài đổi hướng ngược chiều Mặt Trời.
///    - Quái vật Sinh Tồn, Boss Golem, Lửa Trại, Bàn Chế Tạo, Rương/Giường ngoài trời & Nhà cửa.
///    - Sáng/Chiều bóng đổ dài rõ nét; Giữa Trưa bóng thu ngắn dưới chân; Mưa/Đêm bóng dịu nhẹ tự nhiên.
/// 3. 100% Object Pool (0 GC alloc/frame), cô lập hoàn toàn trong Chế Độ Sinh Tồn, chuẩn 60 FPS Android.
/// </summary>
public class SurvivalSunShadowSystem : MonoBehaviour
{
    public static SurvivalSunShadowSystem Instance { get; private set; }

    /// <summary>Hướng lệch ngang của bóng đổ (-1 = nghiêng trái buổi sáng, 0 = giữa trưa, +1 = nghiêng phải buổi chiều).</summary>
    public static float CurrentShadowDirX { get; private set; } = 0f;
    /// <summary>Hệ số độ dài bóng đổ (1.55 sáng/chiều -> 0.78 giữa trưa).</summary>
    public static float CurrentShadowLength { get; private set; } = 1f;
    /// <summary>Độ đậm bóng đổ hiện tại (0.42 ngày nắng -> 0.16 mưa/đêm).</summary>
    public static float CurrentShadowAlpha { get; private set; } = 0.36f;

    private static Sprite cachedSunlightWashSprite;
    private static Sprite cachedShadowOvalSprite;
    private static Material sharedUnlitMat;

    // UI Ánh Nắng Mặt Trời dịu nhẹ (KHÔNG vẽ đĩa mặt trời tròn, chỉ là vầng ánh nắng chiếu xiên theo giờ!)
    private Canvas sunCanvas;
    private RectTransform sunGroupRt;
    private Image sunHaloImg;

    // Bóng riêng của Player (1 bóng tiếp xúc + 1 bóng đổ dài theo hướng nắng, bám sát đáy giày thật!)
    private Transform cachedPlayerTf;
    private SpriteRenderer cachedPlayerSr;
    private Transform playerContactShadowTf;
    private SpriteRenderer playerContactShadowSr;
    private Transform playerCastShadowTf;
    private SpriteRenderer playerCastShadowSr;

    // Cache SpriteRenderer theo InstanceID để không gọi GetComponent mỗi frame (0 GC alloc)
    private readonly Dictionary<int, SpriteRenderer> cachedEntityRenderers = new Dictionary<int, SpriteRenderer>(32);

    // Pool bóng đổ động cho Quái vật, Boss, Lửa Trại, Bàn Chế Tạo, Công trình ngoài trời (0 GC alloc)
    private const int MAX_WORLD_SHADOWS = 64;
    private SpriteRenderer[] shadowPool;
    private int activeShadowCount = 0;

    public static SurvivalSunShadowSystem EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalSunShadowSystem>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalSunShadowSystem");
        Instance = go.AddComponent<SurvivalSunShadowSystem>();
        return Instance;
    }

    private static Material GetUnlitMaterial()
    {
        if (sharedUnlitMat != null) return sharedUnlitMat;
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) sharedUnlitMat = new Material(sh);
        return sharedUnlitMat;
    }

    private static Sprite GetShadowOvalSprite()
    {
        if (cachedShadowOvalSprite != null) return cachedShadowOvalSprite;
        const int w = 32, h = 16;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        Color32[] px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float dx = (x - (w - 1) * 0.5f) / ((w - 1) * 0.5f);
                float dy = (y - (h - 1) * 0.5f) / ((h - 1) * 0.5f);
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a); // Smoothstep mềm mại
                px[y * w + x] = new Color32(10, 14, 22, (byte)(a * 255f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        cachedShadowOvalSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 16f);
        return cachedShadowOvalSprite;
    }

    private static Sprite GetSunlightWashSprite()
    {
        if (cachedSunlightWashSprite != null) return cachedSunlightWashSprite;
        const int sz = 64;
        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        Color32[] px = new Color32[sz * sz];
        float half = (sz - 1) * 0.5f;
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                float ang = Mathf.Atan2(dy, dx);
                float rays = 0.82f + 0.18f * Mathf.Cos(ang * 6f);
                float finalA = a * a * rays;
                px[y * sz + x] = new Color32(255, 240, 185, (byte)(Mathf.Clamp01(finalA) * 195f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        cachedSunlightWashSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 32f);
        return cachedSunlightWashSprite;
    }

    private void Awake()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene())
        {
            Destroy(gameObject);
            return;
        }
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        BuildSunOverlay();
        BuildPlayerShadows();
        BuildWorldShadowPool();
    }

    private void OnDestroy()
    {
        if (sunCanvas != null) Destroy(sunCanvas.gameObject);
        if (Instance == this) Instance = null;
    }

    private void BuildSunOverlay()
    {
        GameObject cObj = new GameObject("SurvivalSunSky_Canvas");
        sunCanvas = cObj.AddComponent<Canvas>();
        sunCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        sunCanvas.sortingOrder = 18; // Dưới đồng hồ (20) & toàn bộ nút HUD, không che UI

        var scaler = cObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject group = new GameObject("SunlightGlowGroup", typeof(RectTransform));
        group.transform.SetParent(cObj.transform, false);
        sunGroupRt = group.GetComponent<RectTransform>();
        sunGroupRt.anchorMin = new Vector2(0.5f, 0.5f);
        sunGroupRt.anchorMax = new Vector2(0.5f, 0.5f);
        sunGroupRt.sizeDelta = new Vector2(920f, 920f);

        GameObject haloObj = new GameObject("SunlightWash", typeof(RectTransform));
        haloObj.transform.SetParent(group.transform, false);
        var hRt = haloObj.GetComponent<RectTransform>();
        hRt.anchorMin = Vector2.zero;
        hRt.anchorMax = Vector2.one;
        hRt.offsetMin = Vector2.zero;
        hRt.offsetMax = Vector2.zero;
        sunHaloImg = haloObj.AddComponent<Image>();
        sunHaloImg.sprite = GetSunlightWashSprite();
        sunHaloImg.raycastTarget = false;
    }

    private void BuildPlayerShadows()
    {
        Sprite shSp = GetShadowOvalSprite();
        Material mat = GetUnlitMaterial();

        GameObject contact = new GameObject("PlayerContactShadow");
        contact.transform.SetParent(transform, false);
        playerContactShadowTf = contact.transform;
        playerContactShadowSr = contact.AddComponent<SpriteRenderer>();
        playerContactShadowSr.sprite = shSp;
        if (mat != null) playerContactShadowSr.material = mat;
        playerContactShadowSr.sortingOrder = -438;

        GameObject cast = new GameObject("PlayerSunCastShadow");
        cast.transform.SetParent(transform, false);
        playerCastShadowTf = cast.transform;
        playerCastShadowSr = cast.AddComponent<SpriteRenderer>();
        playerCastShadowSr.sprite = shSp;
        if (mat != null) playerCastShadowSr.material = mat;
        playerCastShadowSr.sortingOrder = -439;
    }

    private void BuildWorldShadowPool()
    {
        shadowPool = new SpriteRenderer[MAX_WORLD_SHADOWS];
        Sprite shSp = GetShadowOvalSprite();
        Material mat = GetUnlitMaterial();
        Transform poolRoot = new GameObject("WorldSunShadowPool").transform;
        poolRoot.SetParent(transform, false);

        for (int i = 0; i < MAX_WORLD_SHADOWS; i++)
        {
            GameObject go = new GameObject($"SunShadow_{i}");
            go.transform.SetParent(poolRoot, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = shSp;
            if (mat != null) sr.material = mat;
            sr.sortingOrder = -438;
            go.SetActive(false);
            shadowPool[i] = sr;
        }
    }

    private void LateUpdate()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;

        bool indoors = SurvivalIndoorDoorPortal.IsPlayerIndoors;
        var dn = SurvivalDayNightCycle.Instance;
        float tod = dn != null ? dn.TimeOfDay : 0.35f;
        bool raining = dn != null && dn.IsRaining;
        bool isDaytime = tod < 0.74f;

        // 1. Tính góc Mặt Trời & hướng đổ bóng
        //    tod 0.00 (Bình Minh - Mặt Trời ở Đông/Phải) -> bóng đổ dài sang Trái (-1.15)
        //    tod 0.37 (Giữa Trưa - Mặt Trời trên đỉnh)    -> bóng ngắn ngay dưới chân (0.0)
        //    tod 0.74 (Hoàng Hôn - Mặt Trời ở Tây/Trái)   -> bóng đổ dài sang Phải (+1.15)
        float sunArcT = Mathf.Clamp01(tod / 0.74f);
        float sunElev = Mathf.Sin(sunArcT * Mathf.PI); // 0 ở chân trời -> 1 ở giữa trưa

        if (!indoors && isDaytime)
        {
            CurrentShadowDirX = Mathf.Lerp(-1.10f, 1.10f, sunArcT);
            CurrentShadowLength = Mathf.Lerp(1.55f, 0.85f, sunElev);
            float baseAlpha = Mathf.Lerp(0.42f, 0.56f, sunElev);
            if (raining) baseAlpha *= 0.52f;
            CurrentShadowAlpha = baseAlpha;
        }
        else
        {
            CurrentShadowDirX = 0f;
            CurrentShadowLength = 0.78f;
            CurrentShadowAlpha = indoors ? 0.30f : 0.22f;
        }

        // 2. Cập nhật Mặt Trời trên bầu trời
        UpdateSunVisual(indoors, isDaytime, sunArcT, sunElev, raining);

        // 3. Cập nhật Bóng Đổ Player
        UpdatePlayerShadow(indoors, isDaytime, sunElev);

        // 4. Cập nhật Bóng Đổ của mọi sinh vật & công trình ngoài trời trong tầm nhìn
        UpdateWorldShadows(indoors, isDaytime, sunElev);
    }

    private void UpdateSunVisual(bool indoors, bool isDaytime, float sunArcT, float sunElev, bool raining)
    {
        if (sunCanvas == null || sunGroupRt == null) return;

        bool uiBlocking = Time.timeScale <= 0.001f
            || (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen())
            || (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy)
            || (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen)
            || (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen);

        bool showSun = !indoors && isDaytime && !uiBlocking;
        if (sunCanvas.gameObject.activeSelf != showSun)
            sunCanvas.gameObject.SetActive(showSun);
        if (!showSun) return;

        // Quầng ánh nắng chiếu mềm từ góc trên màn hình (KHÔNG có hình tròn mặt trời)
        float x = Mathf.Lerp(820f, -820f, sunArcT);
        float y = Mathf.Lerp(430f, 540f, sunElev);
        sunGroupRt.anchoredPosition = new Vector2(x, y);

        if (sunHaloImg != null)
            sunHaloImg.rectTransform.Rotate(0f, 0f, Time.deltaTime * 4f);

        Color dawnCol = new Color(1f, 0.76f, 0.42f, 1f);
        Color noonCol = new Color(1f, 0.96f, 0.80f, 1f);
        Color duskCol = new Color(1f, 0.56f, 0.32f, 1f);
        Color sunCol = sunArcT < 0.5f
            ? Color.Lerp(dawnCol, noonCol, sunArcT * 2f)
            : Color.Lerp(noonCol, duskCol, (sunArcT - 0.5f) * 2f);

        float horizonFade = Mathf.Clamp01(sunElev * 3.5f);
        float cloudFade = raining ? 0.10f : 0.28f;
        float finalAlpha = horizonFade * cloudFade;

        if (sunHaloImg != null)
            sunHaloImg.color = new Color(sunCol.r, sunCol.g, sunCol.b, finalAlpha);
    }

    private Vector3 GetSpriteFootPosition(Transform tf, SpriteRenderer sr, float fallbackOffsetY)
    {
        if (sr != null && sr.sprite != null && sr.bounds.size.y > 0.05f)
            return new Vector3(sr.bounds.center.x, sr.bounds.min.y + 0.04f, 0f);
        return new Vector3(tf.position.x, tf.position.y - fallbackOffsetY, 0f);
    }

    private SpriteRenderer GetCachedRenderer(Component comp)
    {
        if (comp == null) return null;
        int id = comp.GetInstanceID();
        if (cachedEntityRenderers.TryGetValue(id, out var sr) && sr != null)
            return sr;
        sr = comp.GetComponentInChildren<SpriteRenderer>();
        cachedEntityRenderers[id] = sr;
        return sr;
    }

    private void UpdatePlayerShadow(bool indoors, bool isDaytime, float sunElev)
    {
        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
            {
                cachedPlayerTf = p.transform;
                cachedPlayerSr = p.GetComponentInChildren<SpriteRenderer>();
            }
        }
        else if (cachedPlayerSr == null)
        {
            cachedPlayerSr = cachedPlayerTf.GetComponentInChildren<SpriteRenderer>();
        }

        bool valid = cachedPlayerTf != null && !PlayerHealth.IsPlayerDead;
        if (playerContactShadowSr != null) playerContactShadowSr.gameObject.SetActive(valid);
        if (playerCastShadowSr != null) playerCastShadowSr.gameObject.SetActive(valid && !indoors && isDaytime);
        if (!valid) return;

        // Bám chính xác ĐẾ GIÀY THỰC TẾ của Player (96x80, PPU=32, BottomCenter -> +27.5% chiều cao sprite = pos.y + 0.6875m!)
        Vector3 footPos = (cachedPlayerSr != null && cachedPlayerSr.bounds.size.y > 0.1f)
            ? new Vector3(cachedPlayerSr.bounds.center.x, cachedPlayerSr.bounds.min.y + cachedPlayerSr.bounds.size.y * 0.275f, 0f)
            : new Vector3(cachedPlayerTf.position.x, cachedPlayerTf.position.y + 0.6875f, 0f);
        bool inDeepWater = InteractivePixelWater2D.IsPlayerDeepSwimming;
        float waterMul = inDeepWater ? 0.35f : 1f;

        // Bóng tiếp xúc ôm sát chân nhân vật
        playerContactShadowTf.position = footPos;
        playerContactShadowTf.localScale = new Vector3(0.46f, 0.24f, 1f);
        playerContactShadowSr.color = new Color(0.03f, 0.05f, 0.10f, (indoors ? 0.34f : 0.44f) * waterMul);

        // Bóng đổ dài theo hướng ánh nắng khi đứng ngoài trời ban ngày
        if (!indoors && isDaytime)
        {
            float castLen = CurrentShadowLength;
            float offsetX = CurrentShadowDirX * 0.32f;
            float offsetY = Mathf.Lerp(0.06f, 0.02f, sunElev);
            playerCastShadowTf.position = footPos + new Vector3(offsetX, offsetY, 0f);
            float tiltAngle = Mathf.Clamp(-CurrentShadowDirX * 12f, -16f, 16f);
            playerCastShadowTf.rotation = Quaternion.Euler(0f, 0f, tiltAngle);
            playerCastShadowTf.localScale = new Vector3(0.50f * castLen, 0.26f + 0.06f * (1f - sunElev), 1f);
            playerCastShadowSr.color = new Color(0.03f, 0.05f, 0.10f, CurrentShadowAlpha * 0.90f * waterMul);
        }
    }

    private void UpdateWorldShadows(bool indoors, bool isDaytime, float sunElev)
    {
        int used = 0;

        if (!indoors && cachedPlayerTf != null)
        {
            Vector2 pPos = cachedPlayerTf.position;
            float maxRangeSq = 22f * 22f;

            // 1. Quái vật Sinh Tồn đang hoạt động (bám đúng đáy chân thật của sprite!)
            var creatures = SurvivalCreatureAI.ActiveCreatures;
            for (int i = 0; i < creatures.Count && used < MAX_WORLD_SHADOWS; i++)
            {
                var c = creatures[i];
                if (c == null || !c.gameObject.activeInHierarchy) continue;
                Vector2 pos = c.transform.position;
                if ((pos - pPos).sqrMagnitude > maxRangeSq) continue;
                Vector3 foot = GetSpriteFootPosition(c.transform, GetCachedRenderer(c), 0.15f);
                PlaceDirectionalShadow(ref used, foot, 0.56f, 0.28f, isDaytime, sunElev);
            }

            // 2. Boss Đá Tinh Thể
            var boss = SurvivalBossGolem.Instance;
            if (boss != null && boss.gameObject.activeInHierarchy && used < MAX_WORLD_SHADOWS)
            {
                Vector2 bPos = boss.transform.position;
                if ((bPos - pPos).sqrMagnitude <= 26f * 26f)
                {
                    Vector3 bFoot = GetSpriteFootPosition(boss.transform, GetCachedRenderer(boss), 0.65f);
                    PlaceDirectionalShadow(ref used, bFoot, 1.45f, 0.72f, isDaytime, sunElev);
                }
            }

            // 3. Lửa Trại & Bàn Chế Tạo ngoài trời
            var campfires = SurvivalCampfire.ActiveCampfires;
            for (int i = 0; i < campfires.Count && used < MAX_WORLD_SHADOWS; i++)
            {
                var cf = campfires[i];
                if (cf == null || !cf.gameObject.activeInHierarchy) continue;
                Vector2 pos = cf.transform.position;
                if ((pos - pPos).sqrMagnitude > maxRangeSq) continue;
                Vector3 foot = GetSpriteFootPosition(cf.transform, GetCachedRenderer(cf), 0.18f);
                PlaceDirectionalShadow(ref used, foot, 0.58f, 0.30f, isDaytime, sunElev);
            }

            var tables = SurvivalCraftingTable.ActiveTables;
            for (int i = 0; i < tables.Count && used < MAX_WORLD_SHADOWS; i++)
            {
                var tb = tables[i];
                if (tb == null || !tb.gameObject.activeInHierarchy) continue;
                Vector2 pos = tb.transform.position;
                if ((pos - pPos).sqrMagnitude > maxRangeSq) continue;
                Vector3 foot = GetSpriteFootPosition(tb.transform, GetCachedRenderer(tb), 0.20f);
                PlaceDirectionalShadow(ref used, foot, 0.72f, 0.34f, isDaytime, sunElev);
            }

            // 4. Các công trình đặt lẻ ngoài trời (Rương, Giường, Tường lẻ đang hiển thị)
            var pieces = SurvivalBuildPiece.Active;
            for (int i = 0; i < pieces.Count && used < MAX_WORLD_SHADOWS; i++)
            {
                var bp = pieces[i];
                if (bp == null || !bp.gameObject.activeInHierarchy) continue;
                var bpSr = GetCachedRenderer(bp);
                if (bpSr == null || bpSr.color.a < 0.25f) continue; // Bỏ qua mảnh ẩn trong nhà dựng sẵn (nhà đã có bóng riêng!)
                Vector2 pos = bp.transform.position;
                if ((pos - pPos).sqrMagnitude > 20f * 20f) continue;
                Vector3 foot = GetSpriteFootPosition(bp.transform, bpSr, 0.22f);
                PlaceDirectionalShadow(ref used, foot, 0.62f, 0.32f, isDaytime, sunElev);
            }
        }

        // Tắt các bóng dư không dùng trong frame này
        for (int i = used; i < activeShadowCount; i++)
        {
            if (shadowPool[i] != null && shadowPool[i].gameObject.activeSelf)
                shadowPool[i].gameObject.SetActive(false);
        }
        activeShadowCount = used;
    }

    private void PlaceDirectionalShadow(ref int slotIdx, Vector3 basePos, float baseW, float baseH, bool isDaytime, float sunElev)
    {
        var sr = shadowPool[slotIdx++];
        if (!sr.gameObject.activeSelf) sr.gameObject.SetActive(true);

        float len = isDaytime ? CurrentShadowLength : 0.80f;
        float offX = isDaytime ? CurrentShadowDirX * (baseW * 0.48f) : 0f;
        float offY = isDaytime ? Mathf.Lerp(0.08f, 0.02f, sunElev) : 0f;

        sr.transform.position = basePos + new Vector3(offX, offY, 0f);
        sr.transform.rotation = isDaytime
            ? Quaternion.Euler(0f, 0f, Mathf.Clamp(-CurrentShadowDirX * 10f, -14f, 14f))
            : Quaternion.identity;
        sr.transform.localScale = new Vector3(baseW * len, baseH, 1f);
        sr.color = new Color(0.04f, 0.07f, 0.14f, CurrentShadowAlpha);
    }
}
