using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

/// <summary>
/// SanctuaryTalentUI: Giao diện Toàn Màn Hình (Fullscreen) Bảng Ngọc Chòm Sao Đại Vũ Trụ 200 Nút cho từng Tướng
/// Thiết kế chuẩn Path of Exile / Dimraeth & Tối ưu hóa trải nghiệm Mobile Phone:
/// - Bản đồ Thiên Hà (Constellation Galaxy) siêu rộng 4200 x 3600 chứa đủ 200 Nút Ngọc mở rộng
/// - Hỗ trợ Cuộn / Kéo (Pan & Drag) mượt mà bằng 1 ngón tay trên điện thoại hoặc chuột trên PC
/// - Hỗ trợ Thu Phóng (Pinch-to-Zoom & Mouse ScrollWheel) từ 0.35x (toàn cảnh) đến 1.35x (cận cảnh)
/// - Thanh công cụ điều khiển trên màn hình: Nút Căn Giữa [TÂM ĐIỂM], Nút Phóng To [+], Thu Nhỏ [-]
/// - Bộ đếm tiến độ: Hiển thị rõ số lượng ngọc đã mở khóa (Ví dụ: 24/200 NGỌC)
/// - Icon ngọc hoàn toàn RIÊNG BIỆT được vẽ tự động bởi SanctuaryRuneGemGenerator
/// - Khung và mặt cắt ngọc độc bản cho từng tướng
/// - Đường dây nối nằm 100% bên dưới các node (SetAsFirstSibling), nền node đục che dây hoàn toàn
/// - Bảng Inspector bên dưới với chữ to chuẩn Mobile (22-28pt), nút bấm lớn (300x72)
/// - Tiêu thụ đúng LINH HỒN qua AccountDatabase.SpendAethelShards
/// </summary>
public class SanctuaryTalentUI : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler, IPointerDownHandler
{
    public static SanctuaryTalentUI Instance { get; private set; }

    private string currentHeroId;
    private TextMeshProUGUI titleText;
    private TextMeshProUGUI subTitleText;
    private TextMeshProUGUI progressText;
    private TextMeshProUGUI shardsCountText;

    // Danh sách 7 vị tướng cho thanh chuyển đổi trực quan (Hero Switcher Bar)
    private static readonly string[] ALL_HERO_KEYS = new string[]
    {
        CharacterManager.CHAR_VAELSTRIDER,
        CharacterManager.CHAR_GALE_RONIN,
        CharacterManager.CHAR_AZURE_BLADE,
        CharacterManager.CHAR_TITAN_BERSERKER,
        CharacterManager.CHAR_DUNE_ASSASSIN,
        CharacterManager.CHAR_CELESTIAL_MAGE,
        CharacterManager.CHAR_ABYSSAL_MECH
    };

    private readonly List<Image> heroTabBgs = new List<Image>();
    private readonly List<Outline> heroTabOutlines = new List<Outline>();
    private readonly List<TextMeshProUGUI> heroTabTextList = new List<TextMeshProUGUI>();

    // Viewport & Pan/Zoom
    private RectTransform viewportRt;
    private RectTransform constellationRoot;
    private float currentZoom = 0.52f;
    private const float MIN_ZOOM = 0.22f;
    private const float MAX_ZOOM = 1.35f;
    private Vector2 panPosition = Vector2.zero;
    private Vector2 panVelocity = Vector2.zero;

    // Node Inspector Panel (Bảng xem chi tiết & Nâng cấp nút được chọn)
    private GameObject inspectorPanel;
    private TextMeshProUGUI inspectorTitleText;
    private TextMeshProUGUI inspectorTierText;
    private TextMeshProUGUI inspectorDescText;
    private TextMeshProUGUI inspectorCostText;
    private Button inspectorActionBtn;
    private TextMeshProUGUI inspectorActionBtnText;
    private Image inspectorActionBtnBg;

    private string selectedNodeId = null;

    private readonly List<GameObject> spawnedLines = new List<GameObject>();
    private readonly Dictionary<string, NodeView> nodeViews = new Dictionary<string, NodeView>();

    // Mobile Pinch-Zoom
    private float initialPinchDistance = -1f;
    private float initialPinchZoom = 0.70f;

    private class NodeView
    {
        public SanctuaryTalentManager.ConstellationNode node;
        public GameObject rootObj;
        public Image frameBg;
        public Outline frameOutline;
        public Image gemImg;
        public TextMeshProUGUI nameTxt;
        public Button btn;
    }

    public static void OpenSanctuary()
    {
        string selected = CharacterManager.EnsureInstance()?.GetSelectedCharacterId();
        OpenSanctuaryForHero(selected);
    }

    public static void OpenSanctuaryForHero(string heroId)
    {
        if (Instance != null)
        {
            Destroy(Instance.gameObject);
        }

        Canvas rootCanvas = GameAutoBootstrap.GetMainGameplayCanvas();
        if (rootCanvas == null) rootCanvas = Object.FindAnyObjectByType<Canvas>();

        if (rootCanvas == null)
        {
            GameObject canvasObj = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            rootCanvas = canvasObj.GetComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
        }

        GameObject modalObj = new GameObject("SanctuaryTalentUI", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        modalObj.layer = 5;
        modalObj.transform.SetParent(rootCanvas.transform, false);
        modalObj.transform.SetAsLastSibling();

        RectTransform rt = modalObj.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        Image bg = modalObj.GetComponent<Image>();
        bg.color = new Color(0.02f, 0.03f, 0.05f, 0.99f);
        bg.raycastTarget = true;

        Instance = modalObj.AddComponent<SanctuaryTalentUI>();
        Instance.currentHeroId = SanctuaryTalentManager.NormalizeHeroKey(heroId);
        Instance.BuildUI();
        SoundManager.EnsureInstance()?.PlayMenuOpen();
    }

    private void BuildUI()
    {
        nodeViews.Clear();
        spawnedLines.Clear();

        var charMgr = CharacterManager.EnsureInstance();
        var charData = charMgr != null ? charMgr.GetCharacter(currentHeroId) : null;
        string heroNameVN = charData != null ? charData.nameVN : currentHeroId;
        string heroNameEN = charData != null ? charData.nameEN : currentHeroId;
        string shapeName = SanctuaryTalentManager.GetConstellationShapeName(currentHeroId);

        // 1. Cửa sổ Khung TOÀN MÀN HÌNH (Fullscreen 100%)
        GameObject win = new GameObject("ConstellationFullscreen", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        win.transform.SetParent(transform, false);
        RectTransform winRt = win.GetComponent<RectTransform>();
        winRt.anchorMin = Vector2.zero;
        winRt.anchorMax = Vector2.one;
        winRt.offsetMin = Vector2.zero;
        winRt.offsetMax = Vector2.zero;

        Image winBg = win.GetComponent<Image>();
        winBg.color = new Color(0.03f, 0.04f, 0.07f, 0.99f);

        // 2. Viewport Mask chứa Bản đồ Thiên Hà (Pannable / Zoomable)
        GameObject viewGo = new GameObject("ConstellationViewport", typeof(RectTransform), typeof(RectMask2D));
        viewGo.transform.SetParent(win.transform, false);
        viewportRt = viewGo.GetComponent<RectTransform>();
        viewportRt.anchorMin = Vector2.zero;
        viewportRt.anchorMax = Vector2.one;
        viewportRt.offsetMin = new Vector2(0f, 190f); // Dành chỗ cho Inspector Panel bên dưới
        viewportRt.offsetMax = new Vector2(0f, -100f); // Dành chỗ cho thanh Tiêu đề bên trên

        // Tấm nền vô hình đón nhận Touch Drag / Swipe mượt mà trên toàn màn hình
        GameObject touchBg = new GameObject("TouchPanReceiver", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        touchBg.transform.SetParent(viewGo.transform, false);
        touchBg.transform.SetAsFirstSibling();
        RectTransform tbRt = touchBg.GetComponent<RectTransform>();
        tbRt.anchorMin = Vector2.zero;
        tbRt.anchorMax = Vector2.one;
        tbRt.offsetMin = Vector2.zero;
        tbRt.offsetMax = Vector2.zero;
        Image tbImg = touchBg.GetComponent<Image>();
        tbImg.color = new Color(0f, 0f, 0f, 0.002f); // Trong suốt nhưng raycastTarget = true để bắt cảm ứng 100%
        tbImg.raycastTarget = true;

        // 3. Bản đồ Chòm Sao Siêu Rộng (Constellation Root Canvas: 5800 x 5800)
        GameObject cRoot = new GameObject("ConstellationRoot", typeof(RectTransform));
        cRoot.transform.SetParent(viewportRt, false);
        constellationRoot = cRoot.GetComponent<RectTransform>();
        constellationRoot.anchorMin = new Vector2(0.5f, 0.5f);
        constellationRoot.anchorMax = new Vector2(0.5f, 0.5f);
        constellationRoot.pivot = new Vector2(0.5f, 0.5f);
        constellationRoot.sizeDelta = new Vector2(5800f, 5800f);
        panPosition = Vector2.zero;
        currentZoom = 0.52f;
        ApplyPanAndZoom();

        // 4. Tiêu đề Tướng & Chòm sao (Ghim sát mép trên)
        GameObject titleObj = new GameObject("TitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
        titleObj.transform.SetParent(win.transform, false);
        RectTransform titleRt = titleObj.GetComponent<RectTransform>();
        titleRt.anchorMin = new Vector2(0.5f, 1f);
        titleRt.anchorMax = new Vector2(0.5f, 1f);
        titleRt.pivot = new Vector2(0.5f, 1f);
        titleRt.anchoredPosition = new Vector2(0f, -18f);
        titleRt.sizeDelta = new Vector2(1000f, 44f);

        titleText = titleObj.GetComponent<TextMeshProUGUI>();
        titleText.text = LocalizationManager.T($"BẢNG THIÊN PHÚ: {heroNameVN.ToUpper()}", $"TALENTS: {heroNameEN.ToUpper()}");
        titleText.fontSize = 28f;
        titleText.fontStyle = FontStyles.Bold;
        titleText.alignment = TextAlignmentOptions.Center;
        titleText.color = new Color(1f, 0.88f, 0.45f, 1f);
        SoulslikeHUDStyler.SetSafeOutline(titleText, 0.35f, Color.black);

        // Subtitle: Tên Hình Dáng Chòm Sao & Mô tả lối chơi
        GameObject subObj = new GameObject("SubTitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
        subObj.transform.SetParent(win.transform, false);
        RectTransform subRt = subObj.GetComponent<RectTransform>();
        subRt.anchorMin = new Vector2(0.5f, 1f);
        subRt.anchorMax = new Vector2(0.5f, 1f);
        subRt.pivot = new Vector2(0.5f, 1f);
        subRt.anchoredPosition = new Vector2(0f, -60f);
        subRt.sizeDelta = new Vector2(1200f, 28f);

        subTitleText = subObj.GetComponent<TextMeshProUGUI>();
        subTitleText.text = $"• {shapeName} •   |   " + LocalizationManager.T("200 Nút Ngọc Vũ Trụ • Vuốt 1 ngón để kéo • Chụm 2 ngón để thu phóng (Zoom)", "200 Galaxy Runes • 1-Finger Pan • 2-Finger Pinch-to-Zoom");
        subTitleText.fontSize = 17f;
        subTitleText.alignment = TextAlignmentOptions.Center;
        subTitleText.color = new Color(0.7f, 0.85f, 0.98f, 0.90f);
        SoulslikeHUDStyler.SetSafeOutline(subTitleText, 0.2f, Color.black);

        // Đường kẻ ngăn cách thanh tiêu đề phía trên
        GameObject topDiv = new GameObject("TopBorderLine", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        topDiv.transform.SetParent(win.transform, false);
        RectTransform tdRt = topDiv.GetComponent<RectTransform>();
        tdRt.anchorMin = new Vector2(0.5f, 1f);
        tdRt.anchorMax = new Vector2(0.5f, 1f);
        tdRt.pivot = new Vector2(0.5f, 1f);
        tdRt.anchoredPosition = new Vector2(0f, -95f);
        tdRt.sizeDelta = new Vector2(1860f, 2f);
        topDiv.GetComponent<Image>().color = new Color(0.85f, 0.72f, 0.35f, 0.45f);

        // 5. Khung Currency (Linh Hồn / Aethel Shards)
        GameObject shardHud = new GameObject("ShardHUD", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        shardHud.transform.SetParent(win.transform, false);
        RectTransform hudRt = shardHud.GetComponent<RectTransform>();
        hudRt.anchorMin = new Vector2(1f, 1f);
        hudRt.anchorMax = new Vector2(1f, 1f);
        hudRt.pivot = new Vector2(1f, 1f);
        hudRt.anchoredPosition = new Vector2(-110f, -25f);
        hudRt.sizeDelta = new Vector2(280f, 48f);

        Image hudBg = shardHud.GetComponent<Image>();
        hudBg.color = new Color(0.04f, 0.06f, 0.09f, 0.94f);
        var hudOutline = shardHud.AddComponent<Outline>();
        hudOutline.effectColor = new Color(0.35f, 0.85f, 1f, 0.65f);
        hudOutline.effectDistance = new Vector2(2f, -2f);

        GameObject hudTxtObj = new GameObject("CountText", typeof(RectTransform), typeof(TextMeshProUGUI));
        hudTxtObj.transform.SetParent(shardHud.transform, false);
        RectTransform htr = hudTxtObj.GetComponent<RectTransform>();
        htr.anchorMin = Vector2.zero;
        htr.anchorMax = Vector2.one;
        htr.offsetMin = new Vector2(14f, 0f);
        htr.offsetMax = new Vector2(-14f, 0f);

        shardsCountText = hudTxtObj.GetComponent<TextMeshProUGUI>();
        shardsCountText.fontSize = 20f;
        shardsCountText.fontStyle = FontStyles.Bold;
        shardsCountText.alignment = TextAlignmentOptions.MidlineRight;
        shardsCountText.color = new Color(0.25f, 0.95f, 1f, 1f);
        SoulslikeHUDStyler.SetSafeOutline(shardsCountText, 0.25f, Color.black);

        // 6. Nút Đóng [X] góc trên bên phải
        GameObject closeBtnObj = new GameObject("CloseBtn", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        closeBtnObj.transform.SetParent(win.transform, false);
        RectTransform closeRt = closeBtnObj.GetComponent<RectTransform>();
        closeRt.anchorMin = new Vector2(1f, 1f);
        closeRt.anchorMax = new Vector2(1f, 1f);
        closeRt.pivot = new Vector2(1f, 1f);
        closeRt.anchoredPosition = new Vector2(-35f, -25f);
        closeRt.sizeDelta = new Vector2(55f, 48f);

        Image closeBg = closeBtnObj.GetComponent<Image>();
        closeBg.color = new Color(0.7f, 0.15f, 0.15f, 0.95f);
        var closeOutline = closeBtnObj.AddComponent<Outline>();
        closeOutline.effectColor = new Color(1f, 0.35f, 0.35f, 0.85f);
        closeOutline.effectDistance = new Vector2(1.5f, -1.5f);

        Button closeBtn = closeBtnObj.GetComponent<Button>();
        closeBtn.onClick.AddListener(Close);

        GameObject xTxtObj = new GameObject("XText", typeof(RectTransform), typeof(TextMeshProUGUI));
        xTxtObj.transform.SetParent(closeBtnObj.transform, false);
        RectTransform xRt = xTxtObj.GetComponent<RectTransform>();
        xRt.anchorMin = Vector2.zero;
        xRt.anchorMax = Vector2.one;
        xRt.offsetMin = Vector2.zero;
        xRt.offsetMax = Vector2.zero;

        TextMeshProUGUI xTxt = xTxtObj.GetComponent<TextMeshProUGUI>();
        xTxt.text = "X";
        xTxt.fontSize = 24f;
        xTxt.fontStyle = FontStyles.Bold;
        xTxt.alignment = TextAlignmentOptions.Center;
        xTxt.color = Color.white;

        // 7. Nút TẨY ĐIỂM (RESPEC) góc trên bên trái
        GameObject respecBtnObj = new GameObject("RespecBtn", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        respecBtnObj.transform.SetParent(win.transform, false);
        RectTransform respecRt = respecBtnObj.GetComponent<RectTransform>();
        respecRt.anchorMin = new Vector2(0f, 1f);
        respecRt.anchorMax = new Vector2(0f, 1f);
        respecRt.pivot = new Vector2(0f, 1f);
        respecRt.anchoredPosition = new Vector2(35f, -25f);
        respecRt.sizeDelta = new Vector2(280f, 48f);

        Image respecBg = respecBtnObj.GetComponent<Image>();
        respecBg.color = new Color(0.6f, 0.25f, 0.15f, 0.95f);
        var respecOutline = respecBtnObj.AddComponent<Outline>();
        respecOutline.effectColor = new Color(1f, 0.65f, 0.35f, 0.85f);
        respecOutline.effectDistance = new Vector2(1.5f, -1.5f);

        Button respecBtn = respecBtnObj.GetComponent<Button>();
        respecBtn.onClick.AddListener(OnRespecClicked);

        GameObject respecTxtObj = new GameObject("RespecTxt", typeof(RectTransform), typeof(TextMeshProUGUI));
        respecTxtObj.transform.SetParent(respecBtnObj.transform, false);
        RectTransform rtr = respecTxtObj.GetComponent<RectTransform>();
        rtr.anchorMin = Vector2.zero;
        rtr.anchorMax = Vector2.one;
        rtr.offsetMin = Vector2.zero;
        rtr.offsetMax = Vector2.zero;

        TextMeshProUGUI respecTxt = respecTxtObj.GetComponent<TextMeshProUGUI>();
        respecTxt.text = LocalizationManager.T("TẨY ĐIỂM (HOÀN LINH HỒN)", "RESPEC (REFUND 100%)");
        respecTxt.fontSize = 16f;
        respecTxt.fontStyle = FontStyles.Bold;
        respecTxt.alignment = TextAlignmentOptions.Center;
        respecTxt.color = new Color(1f, 0.92f, 0.75f, 1f);
        SoulslikeHUDStyler.SetSafeOutline(respecTxt, 0.25f, Color.black);

        // 7b. Thanh chuyển đổi 7 vị tướng (Cho phép xem trọn vẹn Cây Kỹ Năng / Bảng Ngọc của mọi tướng)
        BuildHeroTabs(win.transform);

        // 8. Thanh Công Cụ Điều Hướng Thiên Hà (Galaxy Navigation Toolbar)
        BuildGalaxyNavToolbar(win.transform);

        // 9. Xây dựng Inspector Panel (Bảng chi tiết nút bên dưới: Rộng 1860 x Cao 175)
        BuildInspectorPanel(win.transform);

        // 10. Vẽ mạng lưới đồ thị 200 nút của Hero hiện tại
        DrawConstellation();

        // Mặc định chọn nút Core ban đầu của Hero
        var nodes = SanctuaryTalentManager.GetNodesForHero(currentHeroId);
        if (nodes != null && nodes.Length > 0)
        {
            SelectNode(nodes[0].id);
        }
    }

    private void BuildHeroTabs(Transform parent)
    {
        heroTabBgs.Clear();
        heroTabOutlines.Clear();
        heroTabTextList.Clear();

        GameObject barObj = new GameObject("HeroTabBar", typeof(RectTransform));
        barObj.transform.SetParent(parent, false);
        RectTransform brt = barObj.GetComponent<RectTransform>();
        brt.anchorMin = new Vector2(0f, 1f);
        brt.anchorMax = new Vector2(0f, 1f);
        brt.pivot = new Vector2(0f, 1f);
        brt.anchoredPosition = new Vector2(35f, -108f);
        brt.sizeDelta = new Vector2(900f, 44f);

        string[] shortLabels = new string[] { "Vael", "Ronin", "Azure", "Titan", "Dune", "Mage", "Mech" };

        for (int i = 0; i < ALL_HERO_KEYS.Length; i++)
        {
            string hKey = ALL_HERO_KEYS[i];
            GameObject tabBtnObj = new GameObject($"Tab_{hKey}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            tabBtnObj.transform.SetParent(barObj.transform, false);
            RectTransform trt = tabBtnObj.GetComponent<RectTransform>();
            trt.anchorMin = new Vector2(0f, 0.5f);
            trt.anchorMax = new Vector2(0f, 0.5f);
            trt.pivot = new Vector2(0f, 0.5f);
            trt.anchoredPosition = new Vector2(i * 122f, 0f);
            trt.sizeDelta = new Vector2(116f, 38f);

            Image tabImg = tabBtnObj.GetComponent<Image>();
            tabImg.sprite = SoulslikeHUDStyler.GetStoneButtonSprite();
            tabImg.type = Image.Type.Sliced;
            tabImg.color = new Color(0.12f, 0.16f, 0.22f, 0.95f);
            heroTabBgs.Add(tabImg);

            var outline = tabBtnObj.AddComponent<Outline>();
            outline.effectColor = new Color(0.35f, 0.40f, 0.50f, 0.7f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);
            heroTabOutlines.Add(outline);

            Button btn = tabBtnObj.GetComponent<Button>();
            btn.onClick.AddListener(() => SwitchToHero(hKey));

            // Short Name Label
            GameObject txtObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtObj.transform.SetParent(tabBtnObj.transform, false);
            RectTransform txtRt = txtObj.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.sizeDelta = Vector2.zero;

            var txt = txtObj.GetComponent<TextMeshProUGUI>();
            txt.text = shortLabels[i];
            txt.fontSize = 17f;
            txt.fontStyle = FontStyles.Bold;
            txt.alignment = TextAlignmentOptions.Center;
            txt.color = Color.white;
            txt.raycastTarget = false;
            heroTabTextList.Add(txt);

            // Lock badge if hero is not unlocked
            var charMgr = CharacterManager.EnsureInstance();
            bool isOwned = charMgr == null || charMgr.IsCharacterUnlocked(hKey);
            if (!isOwned)
            {
                txt.text = $"🔒 {shortLabels[i]}";
                txt.color = new Color(0.75f, 0.75f, 0.75f, 0.85f);
            }
        }

        UpdateHeroTabHighlights();
    }

    public void SwitchToHero(string heroId)
    {
        string normKey = SanctuaryTalentManager.NormalizeHeroKey(heroId);
        if (currentHeroId == normKey) return;
        currentHeroId = normKey;

        var charMgr = CharacterManager.EnsureInstance();
        var charData = charMgr != null ? charMgr.GetCharacter(currentHeroId) : null;
        string heroNameVN = charData != null ? charData.nameVN : currentHeroId;
        string heroNameEN = charData != null ? charData.nameEN : currentHeroId;
        string shapeName = SanctuaryTalentManager.GetConstellationShapeName(currentHeroId);

        if (titleText != null)
        {
            titleText.text = LocalizationManager.T($"BẢNG THIÊN PHÚ: {heroNameVN.ToUpper()}", $"TALENTS: {heroNameEN.ToUpper()}");
        }
        if (subTitleText != null)
        {
            subTitleText.text = $"• {shapeName} •   |   " + LocalizationManager.T("200 Nút Ngọc Vũ Trụ • Vuốt 1 ngón để kéo • Chụm 2 ngón để thu phóng (Zoom)", "200 Galaxy Runes • 1-Finger Pan • 2-Finger Pinch-to-Zoom");
        }

        panPosition = Vector2.zero;
        currentZoom = 0.52f;
        ApplyPanAndZoom();

        DrawConstellation();
        UpdateHeroTabHighlights();

        var nodes = SanctuaryTalentManager.GetNodesForHero(currentHeroId);
        if (nodes != null && nodes.Length > 0)
        {
            SelectNode(nodes[0].id);
        }
        SoundManager.EnsureInstance()?.PlayButtonClick();
    }

    private void UpdateHeroTabHighlights()
    {
        for (int i = 0; i < ALL_HERO_KEYS.Length; i++)
        {
            if (i >= heroTabBgs.Count) break;
            bool isSelected = ALL_HERO_KEYS[i] == currentHeroId;
            if (heroTabOutlines[i] != null)
            {
                heroTabOutlines[i].effectColor = isSelected ? new Color(1f, 0.85f, 0.3f, 1f) : new Color(0.25f, 0.30f, 0.40f, 0.7f);
                heroTabOutlines[i].effectDistance = isSelected ? new Vector2(2.5f, -2.5f) : new Vector2(1.5f, -1.5f);
            }
            if (heroTabBgs[i] != null)
            {
                heroTabBgs[i].color = isSelected ? new Color(0.18f, 0.35f, 0.55f, 1f) : new Color(0.10f, 0.14f, 0.20f, 0.9f);
            }
            if (heroTabTextList[i] != null)
            {
                heroTabTextList[i].color = isSelected ? new Color(1f, 0.95f, 0.4f, 1f) : Color.white;
            }
        }
    }

    private void BuildGalaxyNavToolbar(Transform parent)
    {
        // Container Toolbar bên góc phải phía trên Viewport
        GameObject barObj = new GameObject("GalaxyNavToolbar", typeof(RectTransform));
        barObj.transform.SetParent(parent, false);
        RectTransform brt = barObj.GetComponent<RectTransform>();
        brt.anchorMin = new Vector2(1f, 1f);
        brt.anchorMax = new Vector2(1f, 1f);
        brt.pivot = new Vector2(1f, 1f);
        brt.anchoredPosition = new Vector2(-40f, -115f);
        brt.sizeDelta = new Vector2(480f, 44f);

        // 1. Tiến Độ Mở Ngọc (Text Counter: xx / 200 NGỌC)
        GameObject progObj = new GameObject("ProgressText", typeof(RectTransform), typeof(TextMeshProUGUI));
        progObj.transform.SetParent(barObj.transform, false);
        RectTransform prt = progObj.GetComponent<RectTransform>();
        prt.anchorMin = new Vector2(0f, 0.5f);
        prt.anchorMax = new Vector2(0f, 0.5f);
        prt.pivot = new Vector2(0f, 0.5f);
        prt.anchoredPosition = new Vector2(0f, 0f);
        prt.sizeDelta = new Vector2(230f, 32f);

        progressText = progObj.GetComponent<TextMeshProUGUI>();
        progressText.fontSize = 18f;
        progressText.fontStyle = FontStyles.Bold;
        progressText.color = new Color(1f, 0.92f, 0.65f, 1f);
        SoulslikeHUDStyler.SetSafeOutline(progressText, 0.25f, Color.black);

        // 2. Nút Căn Giữa [TÂM ĐIỂM] (Reset View to Core)
        CreateNavButton(barObj.transform, new Vector2(245f, 0f), new Vector2(115f, 40f), LocalizationManager.T("TÂM ĐIỂM", "CENTER"), ResetViewToCore);

        // 3. Nút Zoom In [+]
        CreateNavButton(barObj.transform, new Vector2(370f, 0f), new Vector2(45f, 40f), "+", () => AdjustZoom(0.15f));

        // 4. Nút Zoom Out [-]
        CreateNavButton(barObj.transform, new Vector2(425f, 0f), new Vector2(45f, 40f), "-", () => AdjustZoom(-0.15f));
    }

    private void CreateNavButton(Transform parent, Vector2 pos, Vector2 size, string text, UnityEngine.Events.UnityAction action)
    {
        GameObject btnObj = new GameObject($"Btn_{text}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(Outline));
        btnObj.transform.SetParent(parent, false);
        RectTransform rt = btnObj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        Image bg = btnObj.GetComponent<Image>();
        bg.color = new Color(0.10f, 0.14f, 0.20f, 0.95f);

        Outline outl = btnObj.GetComponent<Outline>();
        outl.effectColor = new Color(0.35f, 0.75f, 1f, 0.75f);
        outl.effectDistance = new Vector2(1.5f, -1.5f);

        Button btn = btnObj.GetComponent<Button>();
        btn.onClick.AddListener(action);

        GameObject txtObj = new GameObject("Txt", typeof(RectTransform), typeof(TextMeshProUGUI));
        txtObj.transform.SetParent(btnObj.transform, false);
        RectTransform trt = txtObj.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = Vector2.zero;

        TextMeshProUGUI txt = txtObj.GetComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = 18f;
        txt.fontStyle = FontStyles.Bold;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        SoulslikeHUDStyler.SetSafeOutline(txt, 0.2f, Color.black);
    }

    private float GetCanvasScaleFactor()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas != null && canvas.scaleFactor > 0.01f)
            return canvas.scaleFactor;
        return 1f;
    }

    private bool IsTouchInViewport(Vector2 screenPos)
    {
        if (viewportRt == null) return false;
        return RectTransformUtility.RectangleContainsScreenPoint(viewportRt, screenPos);
    }

    private void ResetViewToCore()
    {
        panPosition = Vector2.zero;
        currentZoom = 0.52f;
        ApplyPanAndZoom();
        SoundManager.EnsureInstance()?.PlayMenuHover();
    }

    private void AdjustZoom(float delta)
    {
        currentZoom = Mathf.Clamp(currentZoom + delta, MIN_ZOOM, MAX_ZOOM);
        ApplyPanAndZoom();
        SoundManager.EnsureInstance()?.PlayMenuHover();
    }

    private void ApplyPanAndZoom()
    {
        if (constellationRoot == null) return;
        constellationRoot.localScale = new Vector3(currentZoom, currentZoom, 1f);

        // Giới hạn biên độ di chuyển pan theo mức zoom
        float maxPanX = 2600f * currentZoom;
        float maxPanY = 2800f * currentZoom;
        panPosition.x = Mathf.Clamp(panPosition.x, -maxPanX, maxPanX);
        panPosition.y = Mathf.Clamp(panPosition.y, -maxPanY, maxPanY);

        constellationRoot.anchoredPosition = panPosition;
    }

    public void OnPointerDown(PointerEventData eventData) { }
    public void OnBeginDrag(PointerEventData eventData) { }
    public void OnEndDrag(PointerEventData eventData) { }

    public void OnDrag(PointerEventData eventData)
    {
        panPosition += eventData.delta / GetCanvasScaleFactor();
        ApplyPanAndZoom();
    }

    public void OnScroll(PointerEventData eventData)
    {
        float scroll = eventData.scrollDelta.y;
        if (Mathf.Abs(scroll) > 0.01f)
        {
            AdjustZoom(scroll * 0.06f);
        }
    }

    void Update()
    {
        // 1. Xử lý cảm ứng trên Mobile (1 ngón vuốt để kéo màn hình, 2 ngón chụm để zoom in/out)
        if (Input.touchSupported && Input.touchCount > 0)
        {
            float scale = GetCanvasScaleFactor();

            if (Input.touchCount == 1)
            {
                Touch t = Input.GetTouch(0);
                if (t.phase == TouchPhase.Moved && IsTouchInViewport(t.position))
                {
                    panPosition += t.deltaPosition / scale;
                    ApplyPanAndZoom();
                }
            }
            else if (Input.touchCount == 2)
            {
                Touch t0 = Input.GetTouch(0);
                Touch t1 = Input.GetTouch(1);

                Vector2 t0Prev = t0.position - t0.deltaPosition;
                Vector2 t1Prev = t1.position - t1.deltaPosition;

                float prevDist = Vector2.Distance(t0Prev, t1Prev);
                float currDist = Vector2.Distance(t0.position, t1.position);
                float deltaDist = currDist - prevDist;

                // Pinch-to-zoom mượt mà chuẩn điện thoại
                if (Mathf.Abs(deltaDist) > 0.25f)
                {
                    float zoomDelta = (Screen.dpi > 0) ? (deltaDist / Screen.dpi) * 0.40f : deltaDist * 0.0020f;
                    currentZoom = Mathf.Clamp(currentZoom + zoomDelta, MIN_ZOOM, MAX_ZOOM);
                }

                // Đồng thời cho phép 2 ngón tay vừa pinch vừa pan cùng lúc
                Vector2 prevMid = (t0Prev + t1Prev) * 0.5f;
                Vector2 currMid = (t0.position + t1.position) * 0.5f;
                Vector2 panDelta = (currMid - prevMid) / scale;
                panPosition += panDelta;

                ApplyPanAndZoom();
            }
        }
    }

    private void DrawConstellation()
    {
        foreach (var l in spawnedLines)
        {
            if (l != null) Destroy(l);
        }
        spawnedLines.Clear();

        var nodes = SanctuaryTalentManager.GetNodesForHero(currentHeroId);
        if (nodes == null) return;

        // 1. Vẽ các đường dây nối (Connecting Lines) trước để nằm dưới các Node
        foreach (var node in nodes)
        {
            if (node.prerequisiteIds == null) continue;
            foreach (var preId in node.prerequisiteIds)
            {
                var preNode = SanctuaryTalentManager.GetNodeForHero(currentHeroId, preId);
                if (preNode != null)
                {
                    DrawConnectionLine(preNode, node);
                }
            }
        }

        // 2. Vẽ 200 Nút Ngọc Đá Quý (Nodes)
        foreach (var node in nodes)
        {
            if (!nodeViews.ContainsKey(node.id))
            {
                CreateNodeObject(node);
            }
        }

        RefreshAllNodes();
    }

    private void DrawConnectionLine(SanctuaryTalentManager.ConstellationNode nodeA, SanctuaryTalentManager.ConstellationNode nodeB)
    {
        GameObject lineObj = new GameObject($"Line_{nodeA.id}_{nodeB.id}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        lineObj.transform.SetParent(constellationRoot, false);
        lineObj.transform.SetAsFirstSibling(); // Đảm bảo đường nối luôn luôn nằm dưới tất cả các node ngọc

        RectTransform rt = lineObj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);

        Vector2 pA = nodeA.canvasPos;
        Vector2 pB = nodeB.canvasPos;
        Vector2 mid = (pA + pB) * 0.5f;
        float dist = Vector2.Distance(pA, pB);
        float angle = Mathf.Atan2(pB.y - pA.y, pB.x - pA.x) * Mathf.Rad2Deg;

        bool bothUnlocked = SanctuaryTalentManager.IsNodeUnlocked(currentHeroId, nodeA.id) && SanctuaryTalentManager.IsNodeUnlocked(currentHeroId, nodeB.id);
        bool canUnlockB = SanctuaryTalentManager.CanUnlockNode(currentHeroId, nodeB.id) && SanctuaryTalentManager.IsNodeUnlocked(currentHeroId, nodeA.id);

        rt.anchoredPosition = mid;
        rt.sizeDelta = new Vector2(dist, bothUnlocked ? 5.5f : (canUnlockB ? 3.5f : 2.5f));
        rt.localRotation = Quaternion.Euler(0, 0, angle);

        Image img = lineObj.GetComponent<Image>();
        if (bothUnlocked)
        {
            Color glowColor = GetTierColor(nodeB.tier);
            img.color = new Color(glowColor.r, glowColor.g, glowColor.b, 0.95f);
        }
        else if (canUnlockB)
        {
            img.color = new Color(0.35f, 0.85f, 1f, 0.90f);
        }
        else
        {
            img.color = new Color(0.22f, 0.30f, 0.40f, 0.70f);
        }

        spawnedLines.Add(lineObj);
    }

    private void CreateNodeObject(SanctuaryTalentManager.ConstellationNode node)
    {
        float frameSize = 48f;
        float gemSize = 38f;

        if (node.tier == SanctuaryTalentManager.NodeTier.Keystone)
        {
            frameSize = 74f;
            gemSize = 60f;
        }
        else if (node.tier == SanctuaryTalentManager.NodeTier.Nexus)
        {
            frameSize = 80f;
            gemSize = 66f;
        }
        else if (node.tier == SanctuaryTalentManager.NodeTier.Notable)
        {
            frameSize = 58f;
            gemSize = 48f;
        }

        // 1. Root Container của Node
        GameObject nodeRoot = new GameObject($"Node_{node.id}", typeof(RectTransform));
        nodeRoot.transform.SetParent(constellationRoot, false);
        RectTransform nrt = nodeRoot.GetComponent<RectTransform>();
        nrt.anchorMin = new Vector2(0.5f, 0.5f);
        nrt.anchorMax = new Vector2(0.5f, 0.5f);
        nrt.pivot = new Vector2(0.5f, 0.5f);
        nrt.anchoredPosition = node.canvasPos;
        nrt.sizeDelta = new Vector2(frameSize, frameSize);

        // 2. Khung Socket Kim Loại Nền Đục (Bọc bảo vệ & Che hoàn toàn dây nối bên dưới)
        GameObject frameGo = new GameObject("GemFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Outline), typeof(Button));
        frameGo.transform.SetParent(nodeRoot.transform, false);
        RectTransform fRt = frameGo.GetComponent<RectTransform>();
        fRt.anchorMin = new Vector2(0.5f, 0.5f);
        fRt.anchorMax = new Vector2(0.5f, 0.5f);
        fRt.pivot = new Vector2(0.5f, 0.5f);
        fRt.anchoredPosition = Vector2.zero;
        fRt.sizeDelta = new Vector2(frameSize, frameSize);

        Image bg = frameGo.GetComponent<Image>();
        bg.color = new Color(0.06f, 0.08f, 0.12f, 1f); // Nền đen đục 100% che tuyệt đối mọi đường dây nối

        Outline outl = frameGo.GetComponent<Outline>();
        outl.effectDistance = (node.tier == SanctuaryTalentManager.NodeTier.Keystone) ? new Vector2(3.5f, -3.5f) : new Vector2(2f, -2f);

        Button btn = frameGo.GetComponent<Button>();
        string capturedId = node.id;
        btn.onClick.AddListener(() => SelectNode(capturedId));

        // 3. Mặt Đá Ngọc Quý Tự Vẽ Riêng Biệt (Custom Procedural Faceted Gemstone)
        GameObject gemGo = new GameObject("GemVisual", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        gemGo.transform.SetParent(frameGo.transform, false);
        RectTransform gemRt = gemGo.GetComponent<RectTransform>();
        gemRt.anchorMin = new Vector2(0.5f, 0.5f);
        gemRt.anchorMax = new Vector2(0.5f, 0.5f);
        gemRt.pivot = new Vector2(0.5f, 0.5f);
        gemRt.anchoredPosition = Vector2.zero;
        gemRt.sizeDelta = new Vector2(gemSize, gemSize);

        Image gemImg = gemGo.GetComponent<Image>();
        gemImg.sprite = SanctuaryRuneGemGenerator.GetRuneSprite(currentHeroId, node.tier, node.iconBadge);
        gemImg.preserveAspect = true;
        gemImg.raycastTarget = false;

        // 4. Nhãn Tên Nút (Hiển thị cho Keystones, Notables, và Core)
        TextMeshProUGUI nameTxt = null;
        if (node.tier == SanctuaryTalentManager.NodeTier.Keystone || node.tier == SanctuaryTalentManager.NodeTier.Nexus || node.tier == SanctuaryTalentManager.NodeTier.Notable)
        {
            GameObject nameGo = new GameObject("NodeName", typeof(RectTransform), typeof(TextMeshProUGUI));
            nameGo.transform.SetParent(nodeRoot.transform, false);
            RectTransform nameRt = nameGo.GetComponent<RectTransform>();
            nameRt.anchorMin = new Vector2(0.5f, 0f);
            nameRt.anchorMax = new Vector2(0.5f, 0f);
            nameRt.pivot = new Vector2(0.5f, 1f);
            nameRt.anchoredPosition = new Vector2(0f, -8f);
            nameRt.sizeDelta = new Vector2(170f, 26f);

            nameTxt = nameGo.GetComponent<TextMeshProUGUI>();
            nameTxt.text = LocalizationManager.T(node.nameVN, node.nameEN);
            nameTxt.fontSize = (node.tier == SanctuaryTalentManager.NodeTier.Keystone) ? 15f : 13f;
            nameTxt.fontStyle = FontStyles.Bold;
            nameTxt.alignment = TextAlignmentOptions.Center;
            nameTxt.raycastTarget = false;
            SoulslikeHUDStyler.SetSafeOutline(nameTxt, 0.25f, Color.black);
        }

        var view = new NodeView
        {
            node = node,
            rootObj = nodeRoot,
            frameBg = bg,
            frameOutline = outl,
            gemImg = gemImg,
            nameTxt = nameTxt,
            btn = btn
        };
        nodeViews[node.id] = view;
    }

    private void RefreshAllNodes()
    {
        long shards = AccountDatabase.GetAethelShards();
        if (shardsCountText != null)
        {
            string unit = LocalizationManager.T("LINH HỒN", "SHARDS");
            shardsCountText.text = $"{shards:N0} {unit}";
        }

        int unlockedCount = 0;
        foreach (var kvp in nodeViews)
        {
            var node = kvp.Value.node;
            var view = kvp.Value;
            bool isUnlocked = SanctuaryTalentManager.IsNodeUnlocked(currentHeroId, node.id);
            bool canUnlock = SanctuaryTalentManager.CanUnlockNode(currentHeroId, node.id);
            Color tierColor = GetTierColor(node.tier);

            if (isUnlocked)
            {
                unlockedCount++;
                view.frameBg.color = new Color(tierColor.r * 0.35f, tierColor.g * 0.35f, tierColor.b * 0.35f, 1f);
                view.frameOutline.effectColor = tierColor;
                view.gemImg.color = Color.white;
                if (view.nameTxt != null) view.nameTxt.color = new Color(1f, 0.95f, 0.85f, 1f);
            }
            else if (canUnlock)
            {
                view.frameBg.color = new Color(0.12f, 0.16f, 0.22f, 1f);
                view.frameOutline.effectColor = new Color(1f, 0.88f, 0.35f, 0.95f);
                view.gemImg.color = new Color(1f, 0.92f, 0.70f, 0.95f);
                if (view.nameTxt != null) view.nameTxt.color = new Color(1f, 0.88f, 0.35f, 1f);
            }
            else
            {
                view.frameBg.color = new Color(0.06f, 0.08f, 0.11f, 1f);
                view.frameOutline.effectColor = new Color(0.25f, 0.28f, 0.35f, 0.50f);
                view.gemImg.color = new Color(0.35f, 0.40f, 0.48f, 0.65f);
                if (view.nameTxt != null) view.nameTxt.color = new Color(0.55f, 0.60f, 0.70f, 0.70f);
            }

            if (node.id == selectedNodeId)
            {
                view.frameOutline.effectColor = new Color(0.25f, 1f, 0.95f, 1f);
                view.frameOutline.effectDistance = new Vector2(4.5f, -4.5f);
                if (view.nameTxt != null) view.nameTxt.color = new Color(0.35f, 1f, 0.95f, 1f);
            }
        }

        if (progressText != null)
        {
            progressText.text = LocalizationManager.T($"TIẾN ĐỘ: {unlockedCount}/200 NGỌC", $"PROGRESS: {unlockedCount}/200 RUNES");
        }

        RefreshInspector();
    }

    private void BuildInspectorPanel(Transform parent)
    {
        inspectorPanel = new GameObject("InspectorPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Outline));
        inspectorPanel.transform.SetParent(parent, false);
        RectTransform rt = inspectorPanel.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, 15f);
        rt.sizeDelta = new Vector2(1860f, 175f); // Chiều cao 175f cho màn hình điện thoại

        Image bg = inspectorPanel.GetComponent<Image>();
        bg.color = new Color(0.05f, 0.07f, 0.10f, 0.98f);

        Outline outl = inspectorPanel.GetComponent<Outline>();
        outl.effectColor = new Color(0.85f, 0.72f, 0.35f, 0.65f);
        outl.effectDistance = new Vector2(2f, -2f);

        // Tên Nút
        GameObject titleObj = new GameObject("InspectTitle", typeof(RectTransform), typeof(TextMeshProUGUI));
        titleObj.transform.SetParent(inspectorPanel.transform, false);
        RectTransform trt = titleObj.GetComponent<RectTransform>();
        trt.anchorMin = new Vector2(0f, 1f);
        trt.anchorMax = new Vector2(0f, 1f);
        trt.pivot = new Vector2(0f, 1f);
        trt.anchoredPosition = new Vector2(25f, -14f);
        trt.sizeDelta = new Vector2(900f, 38f);

        inspectorTitleText = titleObj.GetComponent<TextMeshProUGUI>();
        inspectorTitleText.fontSize = 28f;
        inspectorTitleText.fontStyle = FontStyles.Bold;
        inspectorTitleText.color = new Color(1f, 0.88f, 0.45f, 1f);
        SoulslikeHUDStyler.SetSafeOutline(inspectorTitleText, 0.3f, Color.black);

        // Loại Nút (Tier)
        GameObject tierObj = new GameObject("InspectTier", typeof(RectTransform), typeof(TextMeshProUGUI));
        tierObj.transform.SetParent(inspectorPanel.transform, false);
        RectTransform tierRt = tierObj.GetComponent<RectTransform>();
        tierRt.anchorMin = new Vector2(0f, 1f);
        tierRt.anchorMax = new Vector2(0f, 1f);
        tierRt.pivot = new Vector2(0f, 1f);
        tierRt.anchoredPosition = new Vector2(25f, -54f);
        tierRt.sizeDelta = new Vector2(900f, 26f);

        inspectorTierText = tierObj.GetComponent<TextMeshProUGUI>();
        inspectorTierText.fontSize = 20f;
        inspectorTierText.fontStyle = FontStyles.Bold;
        inspectorTierText.color = new Color(0.45f, 0.85f, 1f, 0.95f);
        SoulslikeHUDStyler.SetSafeOutline(inspectorTierText, 0.25f, Color.black);

        // Mô tả chi tiết (Effect Description) (Cỡ chữ to 22pt, bọc dòng cho điện thoại)
        GameObject descObj = new GameObject("InspectDesc", typeof(RectTransform), typeof(TextMeshProUGUI));
        descObj.transform.SetParent(inspectorPanel.transform, false);
        RectTransform drt = descObj.GetComponent<RectTransform>();
        drt.anchorMin = new Vector2(0f, 0f);
        drt.anchorMax = new Vector2(0f, 0f);
        drt.pivot = new Vector2(0f, 0f);
        drt.anchoredPosition = new Vector2(25f, 14f);
        drt.sizeDelta = new Vector2(1380f, 75f);

        inspectorDescText = descObj.GetComponent<TextMeshProUGUI>();
        inspectorDescText.fontSize = 22f;
        inspectorDescText.enableWordWrapping = true;
        inspectorDescText.color = Color.white;
        inspectorDescText.lineSpacing = 10f;
        SoulslikeHUDStyler.SetSafeOutline(inspectorDescText, 0.25f, Color.black);

        // Chi phí Linh Hồn
        GameObject costObj = new GameObject("InspectCost", typeof(RectTransform), typeof(TextMeshProUGUI));
        costObj.transform.SetParent(inspectorPanel.transform, false);
        RectTransform crt = costObj.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(1f, 1f);
        crt.anchorMax = new Vector2(1f, 1f);
        crt.pivot = new Vector2(1f, 1f);
        crt.anchoredPosition = new Vector2(-360f, -14f);
        crt.sizeDelta = new Vector2(320f, 36f);

        inspectorCostText = costObj.GetComponent<TextMeshProUGUI>();
        inspectorCostText.fontSize = 24f;
        inspectorCostText.fontStyle = FontStyles.Bold;
        inspectorCostText.alignment = TextAlignmentOptions.MidlineRight;
        inspectorCostText.color = new Color(0.25f, 0.95f, 1f, 1f);
        SoulslikeHUDStyler.SetSafeOutline(inspectorCostText, 0.25f, Color.black);

        // Nút Kích hoạt / Mở khóa (Nút to 300x72 chuẩn Touch Mobile)
        GameObject btnObj = new GameObject("ActionBtn", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        btnObj.transform.SetParent(inspectorPanel.transform, false);
        RectTransform brt = btnObj.GetComponent<RectTransform>();
        brt.anchorMin = new Vector2(1f, 0.5f);
        brt.anchorMax = new Vector2(1f, 0.5f);
        brt.pivot = new Vector2(1f, 0.5f);
        brt.anchoredPosition = new Vector2(-35f, 0f);
        brt.sizeDelta = new Vector2(300f, 72f);

        inspectorActionBtnBg = btnObj.GetComponent<Image>();
        inspectorActionBtn = btnObj.GetComponent<Button>();
        inspectorActionBtn.onClick.AddListener(OnUnlockClicked);

        var btnOutline = btnObj.AddComponent<Outline>();
        btnOutline.effectColor = new Color(0.85f, 0.72f, 0.35f, 0.85f);
        btnOutline.effectDistance = new Vector2(2f, -2f);

        GameObject btnTxtObj = new GameObject("BtnTxt", typeof(RectTransform), typeof(TextMeshProUGUI));
        btnTxtObj.transform.SetParent(btnObj.transform, false);
        RectTransform btrt = btnTxtObj.GetComponent<RectTransform>();
        btrt.anchorMin = Vector2.zero;
        btrt.anchorMax = Vector2.one;
        btrt.offsetMin = Vector2.zero;
        btrt.offsetMax = Vector2.zero;

        inspectorActionBtnText = btnTxtObj.GetComponent<TextMeshProUGUI>();
        inspectorActionBtnText.fontSize = 24f;
        inspectorActionBtnText.fontStyle = FontStyles.Bold;
        inspectorActionBtnText.alignment = TextAlignmentOptions.Center;
        inspectorActionBtnText.color = Color.white;
        SoulslikeHUDStyler.SetSafeOutline(inspectorActionBtnText, 0.3f, Color.black);
    }

    private void SelectNode(string id)
    {
        selectedNodeId = id;
        SoundManager.EnsureInstance()?.PlayMenuHover();
        RefreshAllNodes();
    }

    private void RefreshInspector()
    {
        if (selectedNodeId == null) return;
        var node = SanctuaryTalentManager.GetNodeForHero(currentHeroId, selectedNodeId);
        if (node == null) return;

        bool isUnlocked = SanctuaryTalentManager.IsNodeUnlocked(currentHeroId, node.id);
        bool canUnlock = SanctuaryTalentManager.CanUnlockNode(currentHeroId, node.id);
        string unit = LocalizationManager.T("LINH HỒN", "SHARDS");

        inspectorTitleText.text = LocalizationManager.T(node.nameVN, node.nameEN);
        inspectorTierText.text = GetTierLabel(node.tier);
        inspectorDescText.text = LocalizationManager.T(node.descVN, node.descEN);

        var charMgr = CharacterManager.EnsureInstance();
        bool isHeroPurchased = charMgr == null || charMgr.IsCharacterUnlocked(currentHeroId);

        if (!isHeroPurchased)
        {
            inspectorCostText.text = $"{node.cost:N0} {unit}";
            inspectorActionBtn.interactable = false;
            inspectorActionBtnBg.color = new Color(0.35f, 0.20f, 0.22f, 0.85f);
            inspectorActionBtnText.text = LocalizationManager.T("CHƯA SỞ HỮU TƯỚNG (CHỈ XEM)", "HERO LOCKED (PREVIEW ONLY)");
        }
        else if (node.tier == SanctuaryTalentManager.NodeTier.Nexus)
        {
            inspectorCostText.text = LocalizationManager.T("MIỄN PHÍ", "FREE");
            inspectorActionBtn.interactable = false;
            inspectorActionBtnBg.color = new Color(0.22f, 0.25f, 0.30f, 0.7f);
            inspectorActionBtnText.text = LocalizationManager.T("TÂM ĐIỂM GỐC", "ROOT NEXUS");
        }
        else if (isUnlocked)
        {
            inspectorCostText.text = LocalizationManager.T("ĐÃ THỨC TỈNH", "ACTIVATED");
            inspectorActionBtn.interactable = false;
            inspectorActionBtnBg.color = new Color(0.20f, 0.50f, 0.30f, 0.85f);
            inspectorActionBtnText.text = LocalizationManager.T("ĐÃ THỨC TỈNH", "ACTIVATED");
        }
        else
        {
            inspectorCostText.text = $"{node.cost:N0} {unit}";
            if (canUnlock)
            {
                inspectorActionBtn.interactable = true;
                inspectorActionBtnBg.color = new Color(0.78f, 0.52f, 0.16f, 1f);
                inspectorActionBtnText.text = LocalizationManager.T("THỨC TỈNH NÚT", "ACTIVATE NODE");
            }
            else
            {
                inspectorActionBtn.interactable = false;
                inspectorActionBtnBg.color = new Color(0.25f, 0.28f, 0.35f, 0.6f);

                long shards = AccountDatabase.GetAethelShards();
                if (shards < node.cost)
                {
                    inspectorActionBtnText.text = LocalizationManager.T("THIẾU LINH HỒN", "NOT ENOUGH SOULS");
                }
                else
                {
                    inspectorActionBtnText.text = LocalizationManager.T("CHƯA NỐI ĐƯỜNG", "LOCKED PATH");
                }
            }
        }
    }

    private void OnUnlockClicked()
    {
        if (selectedNodeId == null) return;
        if (SanctuaryTalentManager.TryUnlockNode(currentHeroId, selectedNodeId))
        {
            DrawConstellation();
        }
    }

    private void OnRespecClicked()
    {
        int refund = SanctuaryTalentManager.RespecHero(currentHeroId);
        if (refund > 0)
        {
            string unit = LocalizationManager.T("LINH HỒN", "SHARDS");
            DamagePopup.CreateText(transform.position + Vector3.up * 1.5f, LocalizationManager.T($"HOÀN TRẢ +{refund} {unit}!", $"REFUNDED +{refund} {unit}!"), new Color(0.2f, 1f, 0.95f));
            DrawConstellation();
        }
        else
        {
            SoundManager.EnsureInstance()?.PlayUpgradeFail();
        }
    }

    private Color GetTierColor(SanctuaryTalentManager.NodeTier tier)
    {
        return tier switch
        {
            SanctuaryTalentManager.NodeTier.Keystone => new Color(1.0f, 0.65f, 0.15f, 1f), // Cam Vàng Rực
            SanctuaryTalentManager.NodeTier.Notable => new Color(0.20f, 0.75f, 1.0f, 1f),   // Lam Tinh Tú
            SanctuaryTalentManager.NodeTier.Nexus => new Color(1f, 0.88f, 0.45f, 1f),     // Tâm Điểm Vàng Hoàng Kim
            _ => new Color(0.35f, 0.85f, 0.55f, 1f)                                       // Lục Ngọc
        };
    }

    private string GetTierLabel(SanctuaryTalentManager.NodeTier tier)
    {
        return tier switch
        {
            SanctuaryTalentManager.NodeTier.Keystone => LocalizationManager.T("LÕI TỐI THƯỢNG", "KEYSTONE CORE"),
            SanctuaryTalentManager.NodeTier.Notable => LocalizationManager.T("NÚT ĐIỂM NHẤN", "NOTABLE NODE"),
            SanctuaryTalentManager.NodeTier.Nexus => LocalizationManager.T("TÂM ĐIỂM GỐC", "ROOT NEXUS"),
            _ => LocalizationManager.T("NÚT CHỈ SỐ", "MINOR STAT")
        };
    }

    public void Close()
    {
        SoundManager.EnsureInstance()?.PlayMenuClose();
        Destroy(gameObject);
        Instance = null;
    }
}
