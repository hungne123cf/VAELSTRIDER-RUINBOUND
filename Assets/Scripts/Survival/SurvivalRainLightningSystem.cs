using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Thống Sấm Sét Trong Mưa Sinh Tồn (SurvivalRainLightningSystem)
/// - CHỈ hoạt động ngoài trời khi trời đang mưa (TUYỆT ĐỐI không mưa / không sét khi ở trong hang!).
/// - Cảnh báo ~1.05s bằng vòng tròn tụ điện nhấp nháy trước khi sét giáng xuống.
/// - Sát thương chuẩn (True Damage) bỏ qua MỌI loại giáp, khiên ảo & bảo hộ cho cả Player lẫn Quái!
/// - Phá vỡ ngay lập tức Cây, Đá, Bàn Chế Tạo, Lửa Trại trong vùng sét đánh và để lại vết cháy đen trên mặt đất.
/// - 100% Resources.Load<Texture2D> + cắt lưới runtime (0 AssetDatabase, 60 FPS Android).
/// </summary>
public class SurvivalRainLightningSystem : MonoBehaviour
{
    public static SurvivalRainLightningSystem Instance { get; private set; }

    private static Sprite[] strikeFrames;
    private static Sprite[] clapFrames;
    private static Sprite warnRingSprite;
    private static Sprite scorchSprite;
    private static Material sharedUnlitMat;
    private static bool assetsLoaded = false;

    private float nextStrikeTimer = 7.5f;
    private Transform cachedPlayer;
    private Canvas flashCanvas;
    private Image flashImage;
    private readonly List<GameObject> activeScorchMarks = new List<GameObject>(16);
    private readonly List<Coroutine> activeStrikes = new List<Coroutine>(4);

    private const float WARN_DURATION = 1.05f;
    private const float DAMAGE_RADIUS = 2.05f;
    private const float DESTROY_RADIUS = 2.25f;
    private const int MAX_SCORCH_MARKS = 12;

    public static SurvivalRainLightningSystem EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalRainLightningSystem>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalRainLightningSystem");
        Instance = go.AddComponent<SurvivalRainLightningSystem>();
        return Instance;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        EnsureAssetsLoaded();
        BuildFlashOverlay();
    }

    void OnDestroy()
    {
        if (flashCanvas != null) Destroy(flashCanvas.gameObject);
        if (Instance == this) Instance = null;
    }

    private void BuildFlashOverlay()
    {
        GameObject cObj = new GameObject("SurvivalLightningFlash_Canvas");
        flashCanvas = cObj.AddComponent<Canvas>();
        flashCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        flashCanvas.sortingOrder = 27; // Chớp nhẹ trên màn tối ban đêm, dưới các bảng Modal/Settings

        GameObject imgObj = new GameObject("FlashOverlay");
        imgObj.transform.SetParent(cObj.transform, false);
        var rt = imgObj.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        flashImage = imgObj.AddComponent<Image>();
        flashImage.color = new Color(0.82f, 0.94f, 1f, 0f);
        flashImage.raycastTarget = false;
        flashImage.enabled = false;
    }

    private static void EnsureAssetsLoaded()
    {
        bool stillValid = assetsLoaded
            && sharedUnlitMat != null
            && warnRingSprite != null
            && scorchSprite != null
            && strikeFrames != null && strikeFrames.Length > 0 && strikeFrames[0] != null;
        if (stillValid) return;
        assetsLoaded = true;

        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) sharedUnlitMat = new Material(sh);

        // 1. Cắt lưới vfx_lightning_strike (96x128, 16 frames, pivot chân sét)
        Texture2D strikeTex = Resources.Load<Texture2D>("Survival/VFX/vfx_lightning_strike");
        strikeFrames = SliceGridTexture(strikeTex, 96, 128, 16, new Vector2(0.42f, 0.08f), 28f);

        // 2. Cắt lưới vfx_thunderclap (128x112, 10 frames, pivot giữa chân)
        Texture2D clapTex = Resources.Load<Texture2D>("Survival/VFX/vfx_thunderclap");
        clapFrames = SliceGridTexture(clapTex, 128, 112, 10, new Vector2(0.50f, 0.36f), 32f);

        // 3. Tạo sprite vòng cảnh báo & vết cháy đen pixel-art (cache 1 lần duy nhất)
        warnRingSprite = CreateWarnRingSprite(64);
        scorchSprite = CreateScorchMarkSprite(48);
    }

    private static Sprite[] SliceGridTexture(Texture2D tex, int cellW, int cellH, int maxFrames, Vector2 pivot, float ppu)
    {
        if (tex == null || cellW <= 0 || cellH <= 0) return System.Array.Empty<Sprite>();
        tex.filterMode = FilterMode.Point;
        int cols = Mathf.Max(1, tex.width / cellW);
        int rows = Mathf.Max(1, tex.height / cellH);
        var list = new List<Sprite>(maxFrames);

        // Đọc từ hàng trên cùng xuống dưới, trái sang phải
        for (int r = 0; r < rows && list.Count < maxFrames; r++)
        {
            int py = tex.height - (r + 1) * cellH;
            if (py < 0) break;
            for (int c = 0; c < cols && list.Count < maxFrames; c++)
            {
                int px = c * cellW;
                if (px + cellW > tex.width) break;
                list.Add(Sprite.Create(tex, new Rect(px, py, cellW, cellH), pivot, ppu));
            }
        }
        return list.ToArray();
    }

    private static Sprite CreateWarnRingSprite(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color32[] px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d >= 0.80f && d <= 0.98f)
                    px[y * size + x] = new Color32(115, 235, 255, 235);
                else if (d < 0.80f)
                    px[y * size + x] = new Color32(80, 195, 255, (byte)(52 * (1f - d * 0.5f)));
                else
                    px[y * size + x] = new Color32(0, 0, 0, 0);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size * 0.25f);
    }

    private static Sprite CreateScorchMarkSprite(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color32[] px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half * 1.15f; // hơi bầu dục theo góc nhìn top-down
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                // Răng cưa tự nhiên kiểu vết cháy nổ
                float jag = (((x * 37 ^ y * 91) & 15) / 15f) * 0.18f;
                float eff = d + jag;
                if (eff < 0.52f)
                    px[y * size + x] = new Color32(14, 12, 14, 215);
                else if (eff < 0.78f)
                    px[y * size + x] = new Color32(24, 20, 18, 145);
                else if (eff < 0.98f)
                    px[y * size + x] = new Color32(36, 30, 24, 65);
                else
                    px[y * size + x] = new Color32(0, 0, 0, 0);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size * 0.24f);
    }

    /// <summary>Gọi từ SurvivalDayNightCycle mỗi frame khi trời đang mưa ngoài trời.</summary>
    public void TickStorm(float dt, bool isRainingOutdoors)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;

        // Trong hang hoặc hết mưa -> tuyệt đối không giáng sét!
        if (!isRainingOutdoors || SurvivalIndoorDoorPortal.IsPlayerIndoors)
        {
            if (activeStrikes.Count > 0)
            {
                StopAllCoroutines();
                activeStrikes.Clear();
                if (flashImage != null) flashImage.enabled = false;
            }
            return;
        }

        if (cachedPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayer = p.transform;
            if (cachedPlayer == null) return;
        }

        nextStrikeTimer -= dt;
        if (nextStrikeTimer <= 0f)
        {
            nextStrikeTimer = Random.Range(6.5f, 13.5f);
            Vector3 strikePos = PickStrikePosition(cachedPlayer.position);
            var co = StartCoroutine(LightningStrikeSequence(strikePos));
            activeStrikes.Add(co);
        }
    }

    private Vector3 PickStrikePosition(Vector3 playerPos)
    {
        // Khi Player ở trong phòng kín có mái (Shelter) -> không nhắm sát Player, chỉ đánh xa ngoài trời
        bool nearPlayer = !SurvivalBuildingGrid.IsPlayerInShelter && Random.value < 0.45f;
        float dist = nearPlayer ? Random.Range(1.2f, 4.5f) : Random.Range(5.5f, 11.5f);
        float ang = Random.Range(0f, Mathf.PI * 2f);
        return new Vector3(playerPos.x + Mathf.Cos(ang) * dist, playerPos.y + Mathf.Sin(ang) * dist, 0f);
    }

    private IEnumerator LightningStrikeSequence(Vector3 targetPos)
    {
        EnsureAssetsLoaded();

        // 1. PHA CẢNH BÁO (~1.05s): Vòng cảnh báo nhấp nháy + thu hẹp vòng tâm trước khi sét giáng xuống!
        GameObject warnObj = new GameObject("LightningWarn");
        warnObj.transform.position = targetPos;
        var wSr = warnObj.AddComponent<SpriteRenderer>();
        wSr.sprite = warnRingSprite;
        if (sharedUnlitMat != null) wSr.material = sharedUnlitMat;
        wSr.sortingOrder = 16200;

        GameObject innerObj = new GameObject("LightningWarnInner");
        innerObj.transform.SetParent(warnObj.transform, false);
        var iSr = innerObj.AddComponent<SpriteRenderer>();
        iSr.sprite = warnRingSprite;
        if (sharedUnlitMat != null) iSr.material = sharedUnlitMat;
        iSr.sortingOrder = 16201;

        float baseScale = DAMAGE_RADIUS * 0.50f;
        float t = 0f;
        while (t < WARN_DURATION)
        {
            if (SurvivalIndoorDoorPortal.IsPlayerIndoors)
            {
                Destroy(warnObj);
                yield break;
            }
            t += Time.deltaTime;
            float u = Mathf.Clamp01(t / WARN_DURATION);
            float pulse = 0.65f + 0.35f * Mathf.Sin(t * 28f);
            warnObj.transform.localScale = new Vector3(baseScale, baseScale * 0.85f, 1f);
            wSr.color = Color.Lerp(new Color(0.40f, 0.88f, 1f, 0.72f * pulse), new Color(1f, 0.35f, 0.30f, 0.95f * pulse), u);
            float innerS = Mathf.Lerp(0.15f, 1.0f, u);
            innerObj.transform.localScale = new Vector3(innerS, innerS, 1f);
            iSr.color = new Color(1f, 0.96f, 0.75f, 0.55f + 0.40f * u);
            yield return null;
        }
        Destroy(warnObj);

        if (SurvivalIndoorDoorPortal.IsPlayerIndoors) yield break;

        // 2. PHA SÉT GIÁNG XUỐNG: Chớp sáng bầu trời + âm thanh + VFX + Sát thương chuẩn + Phá hủy + Vết cháy đen!
        StartCoroutine(SkyFlashRoutine());
        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.PlayChainLightning();
            SoundManager.Instance.PlayTitanSlam();
        }

        // Spawn VFX tia sét & sóng điện dưới chân
        if (strikeFrames != null && strikeFrames.Length > 0)
            StartCoroutine(PlayFramesRoutine(strikeFrames, targetPos, 1.35f, 20f, 16350));
        if (clapFrames != null && clapFrames.Length > 0)
            StartCoroutine(PlayFramesRoutine(clapFrames, targetPos, 1.15f, 18f, 16300));

        // Để lại vết cháy đen trên mặt đất
        SpawnScorchMark(targetPos);

        // Áp dụng sát thương chuẩn (bỏ qua mọi loại giáp & bảo hộ) và phá vỡ cây/đá/công trình
        ApplyLightningImpact(targetPos);
    }

    private void ApplyLightningImpact(Vector3 pos)
    {
        // A. Đánh trúng Player -> Sát thương chuẩn bỏ qua 100% giáp, khiên ảo & miễn thương! (Không trúng khi ở trong phòng kín có mái)
        if (cachedPlayer != null && !PlayerHealth.IsPlayerDead && !SurvivalBuildingGrid.IsPlayerInShelter)
        {
            if (Vector2.Distance(cachedPlayer.position, pos) <= DAMAGE_RADIUS)
            {
                var ph = PlayerHealth.Instance ?? cachedPlayer.GetComponent<PlayerHealth>();
                if (ph != null)
                {
                    int dmg = Mathf.Max(45, Mathf.RoundToInt(ph.MaxHealth * 0.28f));
                    if (SurvivalStatusSystem.Instance != null && SurvivalStatusSystem.Instance.IsWet)
                        dmg = Mathf.RoundToInt(dmg * 1.25f); // Đang ướt chịu thêm +25% sát thương sét!
                    ph.TakeTrueDamageIgnoreAll(dmg);
                }
            }
        }

        // B. Đánh trúng Quái Sinh Tồn (bỏ qua mọi giáp EnemyArmor)
        var creatures = SurvivalCreatureAI.ActiveCreatures;
        for (int i = creatures.Count - 1; i >= 0; i--)
        {
            var c = creatures[i];
            if (c == null || !c.gameObject.activeInHierarchy) continue;
            if (Vector2.Distance(c.transform.position, pos) <= DAMAGE_RADIUS + 0.35f)
            {
                var armor = c.GetComponent<EnemyArmor>();
                if (armor != null) Destroy(armor); // Bỏ qua hoàn toàn giáp quái
                c.TakeDamage(250);
                DamagePopup.CreateText(c.transform.position + new Vector3(0f, 1.1f, 0f),
                    LocalizationManager.T("SÉT -250!", "ZAP -250!"),
                    new Color(0.50f, 0.95f, 1f));
            }
        }

        // C. Đánh trúng Boss Đá Tinh Thể
        var boss = SurvivalBossGolem.Instance;
        if (boss != null && boss.gameObject.activeInHierarchy && Vector2.Distance(boss.transform.position, pos) <= DAMAGE_RADIUS + 1.2f)
        {
            boss.TakeDamage(1200);
            DamagePopup.CreateText(boss.transform.position + new Vector3(0f, 2.2f, 0f),
                LocalizationManager.T("SÉT -1200!", "ZAP -1200!"),
                new Color(0.50f, 0.95f, 1f));
        }

        // D. Phá vỡ Cây cối & Đá ngay lập tức
        SurvivalResourceHarvester.Instance?.DestroyResourcesByLightning(pos, DESTROY_RADIUS);

        // E. Phá vỡ Công trình (Bàn Chế Tạo & Lửa Trại)
        var tables = SurvivalCraftingTable.ActiveTables;
        for (int i = tables.Count - 1; i >= 0; i--)
        {
            var tb = tables[i];
            if (tb != null && Vector2.Distance(tb.transform.position, pos) <= DESTROY_RADIUS)
                tb.DestroyByLightning();
        }
        var campfires = SurvivalCampfire.ActiveCampfires;
        for (int i = campfires.Count - 1; i >= 0; i--)
        {
            var cf = campfires[i];
            if (cf != null && Vector2.Distance(cf.transform.position, pos) <= DESTROY_RADIUS)
                cf.DestroyByLightning();
        }
        // F. Phá công trình xây dựng ngoài trời (mảnh nằm dưới Mái Gỗ được bảo vệ)
        var buildPieces = SurvivalBuildPiece.Active;
        for (int i = buildPieces.Count - 1; i >= 0; i--)
        {
            var bp = buildPieces[i];
            if (bp != null && Vector2.Distance(bp.transform.position, pos) <= DESTROY_RADIUS)
                bp.DestroyByLightning();
        }
    }

    private void SpawnScorchMark(Vector3 pos)
    {
        if (scorchSprite == null) return;

        // Giới hạn số vết cháy tối đa để giữ 60 FPS Android
        while (activeScorchMarks.Count >= MAX_SCORCH_MARKS)
        {
            if (activeScorchMarks[0] != null) Destroy(activeScorchMarks[0]);
            activeScorchMarks.RemoveAt(0);
        }

        GameObject go = new GameObject("LightningScorchMark");
        go.transform.position = pos;
        go.transform.localScale = new Vector3(1.15f, 1.05f, 1f);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = scorchSprite;
        if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
        sr.sortingOrder = -440; // Ngay trên MatDat (-500) & Co (-450), dưới nhân vật/cây/công trình
        activeScorchMarks.Add(go);

        StartCoroutine(FadeOutScorchRoutine(go, sr));
    }

    private IEnumerator FadeOutScorchRoutine(GameObject go, SpriteRenderer sr)
    {
        yield return new WaitForSeconds(22f);
        float t = 0f;
        const float fadeDur = 3.0f;
        while (t < fadeDur && go != null && sr != null)
        {
            t += Time.deltaTime;
            sr.color = new Color(1f, 1f, 1f, 1f - Mathf.Clamp01(t / fadeDur));
            yield return null;
        }
        activeScorchMarks.Remove(go);
        if (go != null) Destroy(go);
    }

    private IEnumerator PlayFramesRoutine(Sprite[] frames, Vector3 pos, float scale, float fps, int sortingOrder)
    {
        GameObject go = new GameObject("LightningVfx");
        go.transform.position = pos;
        go.transform.localScale = Vector3.one * scale;
        var sr = go.AddComponent<SpriteRenderer>();
        if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
        sr.sortingOrder = sortingOrder;

        float frameDur = 1f / Mathf.Max(1f, fps);
        for (int i = 0; i < frames.Length; i++)
        {
            sr.sprite = frames[i];
            yield return new WaitForSeconds(frameDur);
        }
        Destroy(go);
    }

    private IEnumerator SkyFlashRoutine()
    {
        if (flashImage == null) yield break;
        flashImage.enabled = true;
        // Nhịp 1: chớp sáng mạnh
        flashImage.color = new Color(0.84f, 0.95f, 1f, 0.42f);
        yield return new WaitForSecondsRealtime(0.055f);
        flashImage.color = new Color(0.84f, 0.95f, 1f, 0.08f);
        yield return new WaitForSecondsRealtime(0.045f);
        // Nhịp 2: chớp phụ giống sét thật
        flashImage.color = new Color(0.84f, 0.95f, 1f, 0.28f);
        yield return new WaitForSecondsRealtime(0.05f);
        float t = 0f;
        while (t < 0.14f)
        {
            t += Time.unscaledDeltaTime;
            flashImage.color = new Color(0.84f, 0.95f, 1f, 0.28f * (1f - t / 0.14f));
            yield return null;
        }
        flashImage.enabled = false;
    }
}
