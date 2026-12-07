using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Giường ngủ trong nhà (SurvivalBed):
/// - Chạm vào giường khi đứng gần (< 2.6m) mở bảng tùy chọn: ĐẶT ĐIỂM HỒI SINH / NGỦ ĐẾN SÁNG.
/// - Phải nằm trong phòng kín có mái mới đặt được điểm hồi sinh.
/// - Ngủ qua đêm: chỉ dùng vào Hoàng Hôn/Ban Đêm, không có quái trong 12m, fade đen 1.2s,
///   nhảy tới Bình Minh ngày mới, hồi +40% HP, tốn -20% Độ No, kích hoạt OnNewDay & SleptInBed.
/// </summary>
public class SurvivalBed : MonoBehaviour
{
    private SurvivalBuildPiece piece;
    private Transform cachedPlayerTf;
    private Camera cachedMainCam;

    public Vector2Int Cell => piece != null ? piece.Cell : Vector2Int.zero;

    public void Bind(SurvivalBuildPiece owner)
    {
        piece = owner;
    }

    private void Update()
    {
        if (piece == null || PlayerHealth.IsPlayerDead || Time.timeScale <= 0.001f) return;
        if (SurvivalBuildModeUI.Instance != null && SurvivalBuildModeUI.Instance.IsBuildModeActive) return;
        if (SurvivalBedUI.Instance != null && SurvivalBedUI.Instance.IsOpen) return;
        if (SurvivalStorageChestUI.Instance != null && SurvivalStorageChestUI.Instance.IsOpen) return;
        if (SurvivalInventorySystem.Instance != null && SurvivalInventorySystem.Instance.IsBagOpen) return;
        if (SurvivalCraftingSystem.Instance != null && SurvivalCraftingSystem.Instance.IsAnyModalOpen) return;
        if (SurvivalNpcDialogueUI.Instance != null && SurvivalNpcDialogueUI.Instance.IsOpen) return;

        bool tapped = false;
        Vector2 screenPos = Vector2.zero;
        int pointerId = -1;

        if (Input.touchCount == 1 && Input.GetTouch(0).phase == TouchPhase.Began)
        {
            var t = Input.GetTouch(0);
            tapped = true;
            screenPos = t.position;
            pointerId = t.fingerId;
        }
        else if (Input.GetMouseButtonDown(0))
        {
            tapped = true;
            screenPos = Input.mousePosition;
        }

        if (!tapped) return;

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
        var bedSr = GetComponent<SpriteRenderer>();
        if (!SurvivalChair.IsTapInsideSpriteBounds(wp, bedSr, transform.position, 0.88f, 0.32f)) return;

        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayerTf = p.transform;
            else return;
        }

        if (Vector2.Distance(cachedPlayerTf.position, transform.position) <= 2.9f)
        {
            // Nếu NPC Lina đang ở cạnh Giường -> CHỈ mở khung đối thoại buổi tối cùng NPC (KHÔNG chồng popup Giường!)
            if (SurvivalFarmerNPC.Instance != null && SurvivalFarmerNPC.Instance.IsNpcBesideBed(this))
            {
                SurvivalFarmerNPC.Instance.OpenBedsideNightDialogue(this);
            }
            else
            {
                SurvivalBedUI.EnsureInstance()?.OpenForBed(this);
            }
        }
        else
        {
            SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                "Hãy lại gần Giường hơn để tương tác!",
                "Move closer to the Bed to interact!"));
        }
    }
}

/// <summary>
/// Bảng tương tác Giường Ngủ + hiệu ứng ngủ chuyển màn hình đen 1.2s.
/// </summary>
public class SurvivalBedUI : MonoBehaviour
{
    public static SurvivalBedUI Instance { get; private set; }

    private Canvas modalCanvas;
    private GameObject panelObj;
    private TextMeshProUGUI titleText;
    private TextMeshProUGUI statusText;
    private Button setSpawnBtn;
    private TextMeshProUGUI setSpawnBtnText;
    private Button sleepBtn;
    private TextMeshProUGUI sleepBtnText;
    private Button closeBtn;
    private TextMeshProUGUI closeBtnText;
    private Image sleepFadeOverlay;
    private TextMeshProUGUI sleepCenterText;

    private SurvivalBed currentBed;
    private bool isSleeping = false;
    private static Sprite[] cachedSleepSeqFrames;
    private static Sprite[] cachedSleepLoopFrames;

    private static Sprite[] LoadSleepStrip(string resPath, int frameW, int frameH)
    {
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null || frameW <= 0 || frameH <= 0) return null;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        int count = Mathf.Max(1, tex.width / frameW);
        Sprite[] frames = new Sprite[count];
        for (int i = 0; i < count; i++)
        {
            frames[i] = Sprite.Create(tex, new Rect(i * frameW, 0, frameW, frameH), new Vector2(0.5f, 0.5f), 36f);
        }
        return frames;
    }

    private static void EnsureSleepAnimSpritesLoaded()
    {
        if (cachedSleepSeqFrames == null || cachedSleepSeqFrames.Length == 0 || cachedSleepSeqFrames[0] == null)
            cachedSleepSeqFrames = LoadSleepStrip("Survival/Building/player_sleep_seq", 64, 64);
        if (cachedSleepLoopFrames == null || cachedSleepLoopFrames.Length == 0 || cachedSleepLoopFrames[0] == null)
            cachedSleepLoopFrames = LoadSleepStrip("Survival/Building/player_sleep_loop", 64, 64);
    }

    public bool IsOpen => (panelObj != null && panelObj.activeSelf) || isSleeping;

    public static SurvivalBedUI EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalBedUI>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalBed_Canvas");
        Instance = go.AddComponent<SurvivalBedUI>();
        return Instance;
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
        BuildUI();
        LocalizationManager.OnLanguageChanged += RefreshTexts;
    }

    private void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= RefreshTexts;
        if (Instance == this) Instance = null;
    }

    private void BuildUI()
    {
        modalCanvas = gameObject.AddComponent<Canvas>();
        modalCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        modalCanvas.sortingOrder = 32;

        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        gameObject.AddComponent<GraphicRaycaster>();

        panelObj = new GameObject("BedPanel", typeof(RectTransform));
        panelObj.transform.SetParent(transform, false);
        var pRt = panelObj.GetComponent<RectTransform>();
        pRt.anchorMin = new Vector2(0.5f, 0.5f);
        pRt.anchorMax = new Vector2(0.5f, 0.5f);
        pRt.pivot = new Vector2(0.5f, 0.5f);
        pRt.sizeDelta = new Vector2(620f, 360f);

        var bg = panelObj.AddComponent<Image>();
        bg.color = new Color(0.13f, 0.10f, 0.08f, 0.96f);
        var ol = panelObj.AddComponent<Outline>();
        ol.effectColor = new Color(0.78f, 0.64f, 0.36f, 0.95f);
        ol.effectDistance = new Vector2(3f, -3f);

        titleText = CreateLabel(panelObj.transform, "Title", new Vector2(0f, 126f), new Vector2(560f, 44f), 30f, FontStyles.Bold, new Color(0.98f, 0.90f, 0.66f));
        statusText = CreateLabel(panelObj.transform, "Status", new Vector2(0f, 64f), new Vector2(560f, 68f), 21f, FontStyles.Normal, new Color(0.88f, 0.86f, 0.80f));

        setSpawnBtn = CreateButton(panelObj.transform, "Btn_SetSpawn", new Vector2(0f, -16f), new Vector2(460f, 58f), new Color(0.22f, 0.52f, 0.34f, 1f), out setSpawnBtnText);
        setSpawnBtn.onClick.AddListener(OnSetSpawnClicked);

        sleepBtn = CreateButton(panelObj.transform, "Btn_Sleep", new Vector2(0f, -86f), new Vector2(460f, 58f), new Color(0.24f, 0.36f, 0.64f, 1f), out sleepBtnText);
        sleepBtn.onClick.AddListener(OnSleepClicked);

        closeBtn = CreateButton(panelObj.transform, "Btn_Close", new Vector2(0f, -148f), new Vector2(200f, 46f), new Color(0.52f, 0.20f, 0.20f, 1f), out closeBtnText);
        closeBtn.onClick.AddListener(Close);

        // Lớp phủ đen mờ khi ngủ qua đêm
        GameObject fadeObj = new GameObject("SleepFadeOverlay", typeof(RectTransform));
        fadeObj.transform.SetParent(transform, false);
        var fRt = fadeObj.GetComponent<RectTransform>();
        fRt.anchorMin = Vector2.zero;
        fRt.anchorMax = Vector2.one;
        fRt.offsetMin = Vector2.zero;
        fRt.offsetMax = Vector2.zero;
        sleepFadeOverlay = fadeObj.AddComponent<Image>();
        sleepFadeOverlay.color = new Color(0f, 0f, 0f, 0f);
        sleepFadeOverlay.raycastTarget = false;
        sleepFadeOverlay.enabled = false;

        // Chữ hiển thị dịu giữa màn hình lúc đang ngủ (ĐANG NGỦ... -> BÌNH MINH NGÀY X)
        GameObject sleepTxtObj = new GameObject("SleepCenterText", typeof(RectTransform));
        sleepTxtObj.transform.SetParent(fadeObj.transform, false);
        var stRt = sleepTxtObj.GetComponent<RectTransform>();
        stRt.anchorMin = new Vector2(0.5f, 0.5f);
        stRt.anchorMax = new Vector2(0.5f, 0.5f);
        stRt.pivot = new Vector2(0.5f, 0.5f);
        stRt.sizeDelta = new Vector2(800f, 90f);
        sleepCenterText = sleepTxtObj.AddComponent<TextMeshProUGUI>();
        sleepCenterText.fontSize = 44f;
        sleepCenterText.fontStyle = FontStyles.Bold;
        sleepCenterText.color = new Color(0.98f, 0.94f, 0.78f, 0f);
        sleepCenterText.alignment = TextAlignmentOptions.Center;
        sleepCenterText.raycastTarget = false;
        sleepCenterText.enabled = false;

        panelObj.SetActive(false);
        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(gameObject);
    }

    public void OpenForBed(SurvivalBed bed)
    {
        if (bed == null || isSleeping) return;
        currentBed = bed;
        panelObj.SetActive(true);
        RefreshTexts();
    }

    public void TriggerSleepDirectly(SurvivalBed bed)
    {
        if (bed == null || isSleeping) return;
        currentBed = bed;
        if (panelObj != null) panelObj.SetActive(false);
        OnSleepClicked();
    }

    public void SetSpawnDirectly(SurvivalBed bed)
    {
        if (bed == null) return;
        currentBed = bed;
        OnSetSpawnClicked();
    }

    public void Close()
    {
        currentBed = null;
        if (panelObj != null) panelObj.SetActive(false);
    }

    private void RefreshTexts()
    {
        if (titleText == null) return;
        titleText.text = LocalizationManager.T("GIƯỜNG NGỦ", "BED");
        setSpawnBtnText.text = LocalizationManager.T("ĐẶT ĐIỂM HỒI SINH", "SET RESPAWN POINT");
        sleepBtnText.text = LocalizationManager.T("NGỦ", "SLEEP");
        closeBtnText.text = LocalizationManager.T("ĐÓNG", "CLOSE");

        bool sheltered = currentBed != null && SurvivalBuildingGrid.Instance != null &&
                         SurvivalBuildingGrid.Instance.IsCellSheltered(currentBed.Cell);
        bool isCurrentSpawn = currentBed != null && SurvivalBuildingGrid.Instance != null &&
                              SurvivalBuildingGrid.Instance.HasBedSpawn &&
                              SurvivalBuildingGrid.Instance.BedSpawnCell == currentBed.Cell;

        if (!sheltered)
        {
            statusText.text = LocalizationManager.T(
                "Giường cần đặt trong phòng kín có lợp Mái Gỗ mới thiết lập được điểm hồi sinh.",
                "Place this Bed inside a fully roofed enclosed room to set your respawn point.");
        }
        else if (isCurrentSpawn)
        {
            statusText.text = LocalizationManager.T(
                "Đây đang là Điểm Hồi Sinh hiện tại của bạn.",
                "This Bed is your active Respawn Point.");
        }
        else
        {
            statusText.text = LocalizationManager.T(
                "Phòng trú ẩn an toàn. Bạn có thể đặt Điểm Hồi Sinh hoặc ngủ qua đêm.",
                "Safe sheltered room. You can set your Respawn Point or sleep until dawn.");
        }
    }

    private void OnSetSpawnClicked()
    {
        if (currentBed == null || SurvivalBuildingGrid.Instance == null) return;
        if (SurvivalBuildingGrid.Instance.SetBedSpawn(currentBed.Cell))
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayChestOpen();
            SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                "ĐÃ ĐẶT ĐIỂM HỒI SINH TẠI GIƯỜNG!",
                "RESPAWN POINT SET TO THIS BED!"));
            RefreshTexts();
        }
        else
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
            SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                "Cần bao kín tường và lợp Mái Gỗ quanh giường!",
                "Enclose with walls and roof this room first!"));
        }
    }

    private void OnSleepClicked()
    {
        if (currentBed == null || isSleeping) return;

        // Chỉ ngủ được vào Hoàng Hôn hoặc Ban Đêm (timeOfDay >= 0.58f)
        var dn = SurvivalDayNightCycle.Instance;
        if (dn == null || dn.TimeOfDay < 0.58f)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
            SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                "Chỉ có thể ngủ vào Hoàng Hôn hoặc Ban Đêm!",
                "You can only sleep during Dusk or Night!"));
            return;
        }

        // Chặn ngủ nếu có quái vật đang ở gần trong vòng 12m (ngoài trời)
        if (!SurvivalIndoorDoorPortal.IsPlayerInHouseInterior)
        {
            Vector2 bedPos = currentBed.transform.position;
            var creatures = SurvivalCreatureAI.ActiveCreatures;
            for (int i = 0; i < creatures.Count; i++)
            {
                var c = creatures[i];
                if (c != null && c.gameObject.activeInHierarchy &&
                    ((Vector2)c.transform.position - bedPos).sqrMagnitude <= 12f * 12f)
                {
                    if (SoundManager.Instance != null) SoundManager.Instance.PlayError();
                    SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                        "Không thể ngủ! Có quái vật đang ở gần (trong 12m)!",
                        "Cannot sleep! Monsters are nearby (within 12m)!"));
                    return;
                }
            }
        }

        Vector3 bedWorldPos = currentBed.transform.position;
        Close();
        StartCoroutine(SleepTransitionRoutine(bedWorldPos));
    }

    private IEnumerator SleepTransitionRoutine(Vector3 bedWorldPos)
    {
        isSleeping = true;

        // 1. Nhân vật bước mượt tới giường rồi phát hoạt ảnh leo lên giường -> ngồi -> nằm ngủ thật (KHÔNG xoay ngang 90°!)
        EnsureSleepAnimSpritesLoaded();
        GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
        Vector3 savedPos = playerObj != null ? playerObj.transform.position : bedWorldPos;
        Quaternion savedRot = playerObj != null ? playerObj.transform.rotation : Quaternion.identity;
        Rigidbody2D pRb = playerObj != null ? playerObj.GetComponent<Rigidbody2D>() : null;
        PlayerController pCtrl = playerObj != null ? playerObj.GetComponent<PlayerController>() : null;
        SpriteRenderer pSr = playerObj != null ? (playerObj.GetComponent<SpriteRenderer>() ?? playerObj.GetComponentInChildren<SpriteRenderer>()) : null;

        if (pCtrl != null) pCtrl.enabled = false;
        if (pRb != null) pRb.linearVelocity = Vector2.zero;

        // 1A. Bước mượt tới mép giường (0.28s)
        Vector3 approachTarget = new Vector3(bedWorldPos.x, bedWorldPos.y - 0.12f, savedPos.z);
        if (playerObj != null)
        {
            float walkT = 0f;
            while (walkT < 0.28f)
            {
                walkT += Time.unscaledDeltaTime;
                playerObj.transform.position = Vector3.Lerp(savedPos, approachTarget, Mathf.Clamp01(walkT / 0.28f));
                yield return null;
            }
            playerObj.transform.position = approachTarget;
            playerObj.transform.rotation = Quaternion.identity;
        }

        // 1B. Phát chuỗi hoạt ảnh leo lên giường & nằm ngủ (18 frames từ player_sleep_seq + 6 frames thở nhẹ từ player_sleep_loop)
        GameObject sleepActor = null;
        bool hidPlayerSr = false;
        if (cachedSleepSeqFrames != null && cachedSleepSeqFrames.Length > 0)
        {
            if (pSr != null && pSr.enabled)
            {
                pSr.enabled = false;
                hidPlayerSr = true;
            }

            sleepActor = new GameObject("PlayerSleepAnimActor");
            sleepActor.transform.position = new Vector3(bedWorldPos.x, bedWorldPos.y + 0.08f, 0f);
            var sSr = sleepActor.AddComponent<SpriteRenderer>();
            Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (sh != null) sSr.material = new Material(sh);
            sSr.sortingOrder = AutoDepthSort.GetSortingOrderForY(bedWorldPos.y - 0.55f) + 12;

            // Phát 18 frame leo lên -> ngồi -> ngả lưng nằm ngủ (12 FPS = 1.5s)
            float frameDur = 1f / 12f;
            for (int f = 0; f < cachedSleepSeqFrames.Length; f++)
            {
                sSr.sprite = cachedSleepSeqFrames[f];
                yield return new WaitForSecondsRealtime(frameDur);
            }

            // Phát tiếp 6 frame đang ngủ thở nhẹ + thả chữ "z", "Z", "Z z" bay lên
            Sprite[] loopFrames = (cachedSleepLoopFrames != null && cachedSleepLoopFrames.Length > 0)
                ? cachedSleepLoopFrames
                : new[] { cachedSleepSeqFrames[cachedSleepSeqFrames.Length - 1] };

            for (int z = 0; z < 3; z++)
            {
                DamagePopup.CreateText(
                    bedWorldPos + new Vector3(0.18f * (z - 1), 0.58f + z * 0.14f, 0f),
                    z == 0 ? "z" : (z == 1 ? "Z" : "Z z"),
                    new Color(0.76f, 0.90f, 1f));

                for (int lf = 0; lf < 2; lf++)
                {
                    sSr.sprite = loopFrames[(z * 2 + lf) % loopFrames.Length];
                    yield return new WaitForSecondsRealtime(0.16f);
                }
            }
        }
        else
        {
            for (int z = 0; z < 3; z++)
            {
                DamagePopup.CreateText(
                    bedWorldPos + new Vector3(0.18f * (z - 1), 0.55f + z * 0.14f, 0f),
                    z == 0 ? "z" : (z == 1 ? "Z" : "Z z"),
                    new Color(0.76f, 0.90f, 1f));
                yield return new WaitForSecondsRealtime(0.28f);
            }
        }

        if (sleepFadeOverlay != null)
        {
            sleepFadeOverlay.enabled = true;
            sleepFadeOverlay.raycastTarget = true;
        }
        if (sleepCenterText != null)
        {
            sleepCenterText.enabled = true;
            sleepCenterText.text = LocalizationManager.T("ĐANG NGỦ...", "SLEEPING...");
        }

        // 2. Màn hình tối dần mượt (0.75s)
        float t = 0f;
        while (t < 0.75f)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / 0.75f);
            if (sleepFadeOverlay != null) sleepFadeOverlay.color = new Color(0f, 0f, 0f, u);
            if (sleepCenterText != null) sleepCenterText.color = new Color(0.98f, 0.94f, 0.78f, u);
            yield return null;
        }

        // 3. Chuyển sang Bình Minh ngày mới + hồi 40% HP + trừ 20% Độ No
        SurvivalDayNightCycle.Instance?.AdvanceToNextDawn();
        int newDay = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1;
        if (sleepCenterText != null)
            sleepCenterText.text = LocalizationManager.T($"BÌNH MINH NGÀY {newDay}", $"DAWN OF DAY {newDay}");

        int healedAmt = 0;
        var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
        if (ph != null && !ph.IsDead)
        {
            healedAmt = Mathf.Max(1, Mathf.RoundToInt(ph.MaxHealth * 0.40f));
            ph.HealDirect(healedAmt);
        }

        var inv = SurvivalInventorySystem.Instance;
        if (inv != null)
        {
            inv.currentHunger = Mathf.Max(0f, inv.currentHunger - inv.maxHunger * 0.20f);
        }

        SurvivalQuestEvents.Raise(SurvivalQuestEventType.SleptInBed, 1);
        SurvivalWorldSaveManager.Instance?.SaveWorldState();

        // Đứng dậy cạnh giường trước khi màn hình sáng lại
        if (sleepActor != null) Destroy(sleepActor);
        if (hidPlayerSr && pSr != null) pSr.enabled = true;
        if (playerObj != null)
        {
            playerObj.transform.rotation = savedRot;
            playerObj.transform.position = savedPos;
        }
        if (pCtrl != null) pCtrl.enabled = true;

        yield return new WaitForSecondsRealtime(0.55f);

        // 4. Sáng dần lại (0.60s) + popup hồi máu xanh
        t = 0f;
        while (t < 0.60f)
        {
            t += Time.unscaledDeltaTime;
            float u = 1f - Mathf.Clamp01(t / 0.60f);
            if (sleepFadeOverlay != null) sleepFadeOverlay.color = new Color(0f, 0f, 0f, u);
            if (sleepCenterText != null) sleepCenterText.color = new Color(0.98f, 0.94f, 0.78f, u);
            yield return null;
        }

        if (sleepFadeOverlay != null)
        {
            sleepFadeOverlay.color = new Color(0f, 0f, 0f, 0f);
            sleepFadeOverlay.raycastTarget = false;
            sleepFadeOverlay.enabled = false;
        }
        if (sleepCenterText != null) sleepCenterText.enabled = false;

        if (playerObj != null && healedAmt > 0)
        {
            DamagePopup.CreateText(playerObj.transform.position + new Vector3(0f, 1.1f, 0f),
                $"+{healedAmt} HP", new Color(0.36f, 1f, 0.52f));
        }

        isSleeping = false;
    }

    private static TextMeshProUGUI CreateLabel(Transform parent, string name, Vector2 pos, Vector2 size, float fontSize, FontStyles style, Color col)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.transform.SetParent(parent, false);
        var rt = obj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var tmp = obj.AddComponent<TextMeshProUGUI>();
        tmp.fontSize = fontSize;
        tmp.fontStyle = style;
        tmp.color = col;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 14f;
        tmp.fontSizeMax = fontSize;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static Button CreateButton(Transform parent, string name, Vector2 pos, Vector2 size, Color bgCol, out TextMeshProUGUI label)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.transform.SetParent(parent, false);
        var rt = obj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = obj.AddComponent<Image>();
        img.color = bgCol;
        var btn = obj.AddComponent<Button>();
        btn.targetGraphic = img;

        GameObject lObj = new GameObject("Label", typeof(RectTransform));
        lObj.transform.SetParent(obj.transform, false);
        var lRt = lObj.GetComponent<RectTransform>();
        lRt.anchorMin = Vector2.zero;
        lRt.anchorMax = Vector2.one;
        lRt.offsetMin = new Vector2(10f, 4f);
        lRt.offsetMax = new Vector2(-10f, -4f);
        label = lObj.AddComponent<TextMeshProUGUI>();
        label.fontSize = 22f;
        label.fontStyle = FontStyles.Bold;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true;
        label.fontSizeMin = 14f;
        label.fontSizeMax = 22f;
        label.raycastTarget = false;
        return btn;
    }
}
