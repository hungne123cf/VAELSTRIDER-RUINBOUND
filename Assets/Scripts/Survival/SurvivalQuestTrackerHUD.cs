using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Dòng Thông Báo Hoàn Thành Nhiệm Vụ Sinh Tồn (SurvivalQuestTrackerHUD)
/// - KHÔNG hiện thanh nhiệm vụ thường trực trên màn hình (giữ HUD gọn sạch chuẩn Mobile-First).
/// - Người chơi xem & nhận thưởng trong Sổ Tay Sinh Tồn (thẻ thứ 4 NHIỆM VỤ / QUESTS).
/// - Khi hoàn thành nhiệm vụ (hoặc sang Bình Minh có nhiệm vụ mới): tự hiện 1 dòng thông báo song ngữ
///   linh hoạt VI/EN rồi tự mờ dần ẩn đi (chạm vào khi đang hiện sẽ mở thẳng Sổ Tay).
/// - 0 AssetDatabase, 0 GC alloc mỗi frame, tự tắt Canvas khi Settings / FullscreenMap mở.
/// </summary>
public class SurvivalQuestTrackerHUD : MonoBehaviour
{
    public static SurvivalQuestTrackerHUD Instance { get; private set; }

    private struct NotifyEntry
    {
        public string viMain;
        public string enMain;
        public string viSub;
        public string enSub;
        public Color accent;
    }

    [Header("Hierarchy References (Baked in Edit Mode)")]
    [SerializeField] private Canvas notifyCanvas;
    [SerializeField] private GameObject bannerRoot;
    [SerializeField] private CanvasGroup bannerCanvasGroup;
    [SerializeField] private Button bannerButton;
    [SerializeField] private Outline borderOutline;
    [SerializeField] private TextMeshProUGUI mainText;
    [SerializeField] private TextMeshProUGUI subText;

    private readonly Queue<NotifyEntry> queue = new Queue<NotifyEntry>(4);
    private bool showing = false;
    private NotifyEntry currentEntry;
    private float elapsed = 0f;

    private const float FADE_IN_DUR = 0.22f;
    private const float HOLD_DUR = 3.20f;
    private const float FADE_OUT_DUR = 0.45f;
    private const float TOTAL_DUR = FADE_IN_DUR + HOLD_DUR + FADE_OUT_DUR;

    public static SurvivalQuestTrackerHUD EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalQuestTrackerHUD>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }

        BuildHierarchy(null, out var hud);
        Instance = hud;
        return Instance;
    }

    /// <summary>
    /// Dựng cây Hierarchy cho SurvivalQuest_Canvas (dùng chung cho Editor Baker và runtime fallback).
    /// Banner mặc định ẨN hoàn toàn cho tới khi có thông báo hoàn thành nhiệm vụ.
    /// </summary>
    public static GameObject BuildHierarchy(Transform parent, out SurvivalQuestTrackerHUD hud)
    {
        GameObject canvasObj = new GameObject("SurvivalQuest_Canvas");
        if (parent != null) canvasObj.transform.SetParent(parent, false);

        var canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 21; // Giữa SurvivalDayNight_Canvas (20) và SurvivalPaperUI_Canvas (25)

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        canvasObj.AddComponent<GraphicRaycaster>();

        // Dòng thông báo gọn đẹp ngay dưới đồng hồ (mặc định ẨN)
        GameObject root = SurvivalQuestUI.Panel(canvasObj.transform, "QuestNotifyBanner",
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -114f), new Vector2(520f, 58f), new Color(0.14f, 0.11f, 0.08f, 0.90f));
        root.GetComponent<Image>().raycastTarget = true;
        var cg = root.AddComponent<CanvasGroup>();
        cg.alpha = 0f;
        var outline = SurvivalQuestUI.AddOutline(root, SurvivalQuestUI.BronzeGold, 2f);
        var btn = root.AddComponent<Button>();

        var mTxt = SurvivalQuestUI.Text(root.transform, "MainText", "", 19,
            new Color(0.98f, 0.88f, 0.48f, 1f), new Vector2(16f, -5f), new Vector2(488f, 26f), TextAlignmentOptions.Center);
        mTxt.fontStyle = FontStyles.Bold;
        mTxt.enableAutoSizing = true; mTxt.fontSizeMin = 13f; mTxt.fontSizeMax = 19f;

        var sTxt = SurvivalQuestUI.Text(root.transform, "SubText", "", 14,
            new Color(0.88f, 0.85f, 0.78f, 1f), new Vector2(16f, -32f), new Vector2(488f, 20f), TextAlignmentOptions.Center);
        sTxt.enableAutoSizing = true; sTxt.fontSizeMin = 11f; sTxt.fontSizeMax = 14f;

        root.SetActive(false);

        hud = canvasObj.AddComponent<SurvivalQuestTrackerHUD>();
        hud.notifyCanvas = canvas;
        hud.bannerRoot = root;
        hud.bannerCanvasGroup = cg;
        hud.borderOutline = outline;
        hud.bannerButton = btn;
        hud.mainText = mTxt;
        hud.subText = sTxt;

        if (Application.isPlaying)
        {
            hud.BindButtonAndFonts();
        }

        return canvasObj;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (!SurvivalWorldSaveManager.IsSurvivalScene())
        {
            if (notifyCanvas != null) notifyCanvas.enabled = false;
            return;
        }

        if (bannerRoot != null) bannerRoot.SetActive(false);
        BindButtonAndFonts();
        LocalizationManager.OnLanguageChanged += OnLanguageChanged;
    }

    void Start()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        BindButtonAndFonts();
        // Đảm bảo nếu scene cũ còn sót widget tracker tên cũ thì ẩn luôn
        Transform oldWidget = transform.Find("QuestTrackerWidget");
        if (oldWidget != null) oldWidget.gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        LocalizationManager.OnLanguageChanged -= OnLanguageChanged;
        if (Instance == this) Instance = null;
    }

    private void BindButtonAndFonts()
    {
        if (bannerButton != null)
        {
            bannerButton.onClick.RemoveListener(OnBannerClicked);
            bannerButton.onClick.AddListener(OnBannerClicked);
        }
        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(gameObject);
    }

    private void OnLanguageChanged()
    {
        if (showing) ApplyCurrentTexts();
    }

    /// <summary>Hiện dòng thông báo hoàn thành nhiệm vụ (tự cập nhật VI/EN tức thì khi đổi ngôn ngữ).</summary>
    public void ShowQuestCompleted(SurvivalQuestDef def, int target)
    {
        if (def == null || !SurvivalWorldSaveManager.IsSurvivalScene()) return;
        string titleVi = string.Format(def.titleVi, target);
        string titleEn = string.Format(def.titleEn, target);

        Enqueue(
            "HOÀN THÀNH NHIỆM VỤ: " + titleVi,
            "QUEST COMPLETE: " + titleEn,
            "Mở Sổ Tay (thẻ Nhiệm Vụ) để nhận thưởng",
            "Open Field Guide (Quests tab) to claim reward",
            new Color(0.45f, 0.92f, 0.55f, 1f));
    }

    /// <summary>Hiện dòng thông báo có bộ nhiệm vụ hằng ngày mới vào mỗi Bình Minh.</summary>
    public void ShowNewDailyQuests(int dayNumber)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        Enqueue(
            $"NHIỆM VỤ HẰNG NGÀY MỚI - NGÀY {dayNumber}",
            $"NEW DAILY QUESTS - DAY {dayNumber}",
            "Xem chi tiết trong Sổ Tay Sinh Tồn",
            "Check details in the Survival Field Guide",
            new Color(0.50f, 0.84f, 1f, 1f));
    }

    private void Enqueue(string viMain, string enMain, string viSub, string enSub, Color accent)
    {
        queue.Enqueue(new NotifyEntry
        {
            viMain = viMain,
            enMain = enMain,
            viSub = viSub,
            enSub = enSub,
            accent = accent
        });

        if (!showing) StartNext();
    }

    private void StartNext()
    {
        if (queue.Count == 0 || bannerRoot == null)
        {
            showing = false;
            if (bannerRoot != null) bannerRoot.SetActive(false);
            return;
        }

        currentEntry = queue.Dequeue();
        showing = true;
        elapsed = 0f;
        ApplyCurrentTexts();
        if (borderOutline != null) borderOutline.effectColor = currentEntry.accent;
        if (bannerCanvasGroup != null) bannerCanvasGroup.alpha = 0f;
        bannerRoot.SetActive(true);
    }

    private void ApplyCurrentTexts()
    {
        if (mainText != null)
            mainText.text = LocalizationManager.T(currentEntry.viMain, currentEntry.enMain);
        if (subText != null)
            subText.text = LocalizationManager.T(currentEntry.viSub, currentEntry.enSub);
    }

    void Update()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;

        bool modalBlocking =
            (SettingsUI.Instance != null && SettingsUI.Instance.IsOpen()) ||
            (FullscreenMapUI.Instance != null && FullscreenMapUI.Instance.gameObject.activeInHierarchy) ||
            (MobileControlsLayoutEditor.Instance != null);

        if (notifyCanvas != null && notifyCanvas.enabled == modalBlocking)
        {
            notifyCanvas.enabled = !modalBlocking;
        }

        if (!showing) return;

        elapsed += Time.unscaledDeltaTime;
        if (elapsed >= TOTAL_DUR)
        {
            StartNext();
            return;
        }

        if (bannerCanvasGroup != null)
        {
            if (elapsed < FADE_IN_DUR)
                bannerCanvasGroup.alpha = elapsed / FADE_IN_DUR;
            else if (elapsed <= FADE_IN_DUR + HOLD_DUR)
                bannerCanvasGroup.alpha = 1f;
            else
                bannerCanvasGroup.alpha = 1f - (elapsed - FADE_IN_DUR - HOLD_DUR) / FADE_OUT_DUR;
        }
    }

    private void OnBannerClicked()
    {
        if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        showing = false;
        queue.Clear();
        if (bannerRoot != null) bannerRoot.SetActive(false);
        SurvivalCraftingSystem.EnsureInstance()?.OpenEncyclopediaAtSpread(3);
    }
}
