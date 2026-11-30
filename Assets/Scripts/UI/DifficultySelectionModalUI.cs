using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Difficulty Selection Modal UI
/// Giao diện Popup Chọn Cấp Độ Chinh Phạt (Bình Thường / Khó / Cực Khó) khi bấm XUẤT TRẬN:
/// - 3 Thẻ Lựa Chọn chuẩn phong cách Gothic / Soulslike
/// - Hiển thị chi tiết tất cả Bất Lợi (Afflictions), Cường hóa Quái & Boss
/// - Hiển thị mức thưởng Linh Hồn tương ứng (1.0x / 1.6x / 3.0x)
/// - Hỗ trợ chạm bấm mượt mà trên Mobile & phím tắt PC
/// </summary>
public class DifficultySelectionModalUI : MonoBehaviour
{
    public static DifficultySelectionModalUI Instance { get; private set; }

    private System.Action onConfirmedCallback;
    private GameDifficulty selectedDifficulty = GameDifficulty.Normal;

    private Outline cardOutlineNormal;
    private Outline cardOutlineHard;
    private Outline cardOutlineNightmare;
    private TextMeshProUGUI confirmBtnText;

    public static void Open(System.Action onConfirmed)
    {
        if (Instance != null)
        {
            Destroy(Instance.gameObject);
        }

        Canvas canvas = GameAutoBootstrap.GetMainGameplayCanvas();
        if (canvas == null) canvas = Object.FindAnyObjectByType<Canvas>();

        if (canvas == null)
        {
            GameObject cObj = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = cObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = cObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
        }

        GameObject modalObj = new GameObject("DifficultySelectionModalUI", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        modalObj.layer = 5;
        modalObj.transform.SetParent(canvas.transform, false);
        modalObj.transform.SetAsLastSibling();

        RectTransform rt = modalObj.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        Image bg = modalObj.GetComponent<Image>();
        bg.color = new Color(0.02f, 0.03f, 0.06f, 0.96f);
        bg.raycastTarget = true;

        Instance = modalObj.AddComponent<DifficultySelectionModalUI>();
        Instance.onConfirmedCallback = onConfirmed;
        Instance.selectedDifficulty = GameDifficultyManager.CurrentDifficulty;
        Instance.BuildUI();

        if (SoundManager.Instance != null) SoundManager.Instance.PlayMenuOpen();
    }

    private void BuildUI()
    {
        // 1. Container Cửa Sổ Trung Tâm
        GameObject win = new GameObject("DifficultyWindow", typeof(RectTransform));
        win.transform.SetParent(transform, false);
        RectTransform winRt = win.GetComponent<RectTransform>();
        winRt.anchorMin = new Vector2(0.5f, 0.5f);
        winRt.anchorMax = new Vector2(0.5f, 0.5f);
        winRt.pivot = new Vector2(0.5f, 0.5f);
        winRt.anchoredPosition = Vector2.zero;
        winRt.sizeDelta = new Vector2(1780f, 980f);

        // 2. Tiêu Đề Chính (Header)
        GameObject titleObj = new GameObject("TitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
        titleObj.transform.SetParent(win.transform, false);
        RectTransform trt = titleObj.GetComponent<RectTransform>();
        trt.anchorMin = new Vector2(0.5f, 1f);
        trt.anchorMax = new Vector2(0.5f, 1f);
        trt.pivot = new Vector2(0.5f, 1f);
        trt.anchoredPosition = new Vector2(0f, -16f);
        trt.sizeDelta = new Vector2(1300f, 55f);

        TextMeshProUGUI titleTxt = titleObj.GetComponent<TextMeshProUGUI>();
        titleTxt.text = LocalizationManager.T("CHỌN CẤP ĐỘ THỬ THÁCH", "SELECT EXPEDITION DIFFICULTY");
        titleTxt.fontSize = 38f;
        titleTxt.fontStyle = FontStyles.Bold;
        titleTxt.alignment = TextAlignmentOptions.Center;
        titleTxt.color = new Color(1f, 0.88f, 0.45f, 1f);
        SoulslikeHUDStyler.SetSafeOutline(titleTxt, 0.35f, Color.black);

        // Subtitle
        GameObject subObj = new GameObject("SubTitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
        subObj.transform.SetParent(win.transform, false);
        RectTransform srt = subObj.GetComponent<RectTransform>();
        srt.anchorMin = new Vector2(0.5f, 1f);
        srt.anchorMax = new Vector2(0.5f, 1f);
        srt.pivot = new Vector2(0.5f, 1f);
        srt.anchoredPosition = new Vector2(0f, -70f);
        srt.sizeDelta = new Vector2(1500f, 35f);

        TextMeshProUGUI subTxt = subObj.GetComponent<TextMeshProUGUI>();
        subTxt.text = LocalizationManager.T("Càng nguy hiểm, Quái vật và Boss càng tàn bạo • Phần thưởng Linh Hồn nhân gấp bội!", "Higher danger brings ruthless fiends & bosses • Massive Soul Shards multiplier!");
        subTxt.fontSize = 21f;
        subTxt.alignment = TextAlignmentOptions.Center;
        subTxt.color = new Color(0.75f, 0.85f, 0.95f, 0.85f);
        SoulslikeHUDStyler.SetSafeOutline(subTxt, 0.2f, Color.black);

        // Nút Đóng [X] góc trên bên phải
        GameObject closeObj = new GameObject("CloseBtn", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        closeObj.transform.SetParent(win.transform, false);
        RectTransform crt = closeObj.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(1f, 1f);
        crt.anchorMax = new Vector2(1f, 1f);
        crt.pivot = new Vector2(1f, 1f);
        crt.anchoredPosition = new Vector2(-20f, -20f);
        crt.sizeDelta = new Vector2(56f, 56f);

        Image cImg = closeObj.GetComponent<Image>();
        cImg.color = new Color(0.6f, 0.15f, 0.15f, 0.95f);
        var cOutl = closeObj.AddComponent<Outline>();
        cOutl.effectColor = new Color(1f, 0.3f, 0.3f, 0.8f);
        closeObj.GetComponent<Button>().onClick.AddListener(Close);

        GameObject cTxtObj = new GameObject("Txt", typeof(RectTransform), typeof(TextMeshProUGUI));
        cTxtObj.transform.SetParent(closeObj.transform, false);
        RectTransform ctxRt = cTxtObj.GetComponent<RectTransform>();
        ctxRt.anchorMin = Vector2.zero;
        ctxRt.anchorMax = Vector2.one;
        ctxRt.offsetMin = Vector2.zero;
        ctxRt.offsetMax = Vector2.zero;
        TextMeshProUGUI cTxt = cTxtObj.GetComponent<TextMeshProUGUI>();
        cTxt.text = "X";
        cTxt.fontSize = 28f;
        cTxt.fontStyle = FontStyles.Bold;
        cTxt.alignment = TextAlignmentOptions.Center;
        cTxt.color = Color.white;

        // 3. Ba Thẻ Cấp Độ (Cards Container)
        float cardWidth = 540f;
        float cardHeight = 670f;
        float cardY = 32f;

        // Thẻ 1: BÌNH THƯỜNG
        cardOutlineNormal = CreateDifficultyCard(win.transform, new Vector2(-570f, cardY), new Vector2(cardWidth, cardHeight),
            GameDifficulty.Normal,
            LocalizationManager.T("BÌNH THƯỜNG", "RECKONING"),
            LocalizationManager.T("AN TOÀN", "STANDARD"),
            new Color(0.20f, 0.65f, 0.95f, 1f),
            LocalizationManager.T("CÕI NGUYÊN BẢN", "THE ORIGINAL RUN"),
            LocalizationManager.T(
                "• Máu & Sát thương Quái: 100% (Tiêu chuẩn)\n" +
                "• Số lượng Quái: Tiêu chuẩn (3 - 8 quái / đợt)\n" +
                "• Quái Tinh Anh: Không xuất hiện\n" +
                "• Kỹ năng Boss: Bình thường (3 Phase)\n" +
                "• Bất lợi áp dụng: Không có bất lợi nào\n\n" +
                "Phù hợp cho tân thủ và làm quen lối chơi.",

                "• Enemy Health & Damage: 100% (Standard)\n" +
                "• Enemy Spawns: Standard (3 - 8 fiends / wave)\n" +
                "• Elite Affixes: None\n" +
                "• Boss Mechanics: Standard (3 Phases)\n" +
                "• Player Afflictions: None\n\n" +
                "Ideal for beginners and learning combat."
            ),
            LocalizationManager.T("THƯỞNG: 100% LINH HỒN (x1.0)", "REWARD: 100% SOULS (x1.0)")
        );

        // Thẻ 2: KHÓ (THỬ THÁCH)
        cardOutlineHard = CreateDifficultyCard(win.transform, new Vector2(0f, cardY), new Vector2(cardWidth, cardHeight),
            GameDifficulty.Hard,
            LocalizationManager.T("THỬ THÁCH (KHÓ)", "RUIN TRIAL (HARD)"),
            LocalizationManager.T("NGUY HIỂM", "CHALLENGING"),
            new Color(1.0f, 0.55f, 0.15f, 1f),
            LocalizationManager.T("CHIẾN ĐỊA RỰC LỬA", "MOLTEN CRUCIBLE"),
            LocalizationManager.T(
                "• Số lượng Quái: +35% Bao vây dồn dập\n" +
                "• Máu Quái: +65% | Sát thương: +40%\n" +
                "• GIÁP ẢO: Quái nhận +25%, Boss nhận +35% Giáp Ảo bảo hộ\n" +
                "• Giáp Quái & Boss: +50% Kháng Vật Lý & Phép\n" +
                "• Quái Tinh Anh: 35% có Khiên Giảm Sát Thương 35%\n\n" +
                "Dành cho dũng sĩ đã nắm vững đao pháp.",

                "• Enemy Swarm: +35% More fiends per wave\n" +
                "• Enemy Stats: +65% HP | +40% Attack Damage\n" +
                "• VIRTUAL SHIELD: Fiends gain +25%, Boss gains +35% Shield\n" +
                "• Enemy & Boss Armor: +50% Physical & Magic Defense\n" +
                "• Elite Affixes: 35% fiends wield Armor Plating (35% DMG Red.)\n\n" +
                "Recommended for warriors who mastered combat."
            ),
            LocalizationManager.T("THƯỞNG: +60% LINH HỒN (x1.6)", "REWARD: +60% SOULS (x1.6)")
        );

        // Thẻ 3: CỰC KHÓ (ÁC MỘNG)
        cardOutlineNightmare = CreateDifficultyCard(win.transform, new Vector2(570f, cardY), new Vector2(cardWidth, cardHeight),
            GameDifficulty.Nightmare,
            LocalizationManager.T("ÁC MỘNG (CỰC KHÓ)", "HELLBOUND (EXTREME)"),
            LocalizationManager.T("DIỆT VONG", "NIGHTMARE"),
            new Color(0.95f, 0.18f, 0.35f, 1f),
            LocalizationManager.T("ĐỊA NGỤC HƯ KHÔNG", "ABYSSAL CATACOLYSM"),
            LocalizationManager.T(
                "• Số lượng Quái: +75% Tràn ngập chiến trường\n" +
                "• Máu Quái: +180% | Sát thương: +120% (Gấp ~3 lần)\n" +
                "• SIÊU GIÁP ẢO: Quái nhận +50%, Boss nhận +65% Giáp Ảo\n" +
                "• NỔ XÁC CẢM TỬ: Xác quái phát nổ LÀM CHOÁNG người chơi!\n" +
                "• BẤT TỬ 3S: Quái hấp hối BẤT TỬ 3s và cắn trả\n" +
                "• BOSS TỐI THƯỢNG: Máu Gấp 3 lần & Cuồng Nộ Phase 4!\n\n" +
                "Địa ngục diệt vong dành cho bậc thầy ngọc thiên phú.",

                "• Enemy Swarm: +75% Overwhelming monster density\n" +
                "• Enemy Stats: +180% HP | +120% Attack Damage (3x Power)\n" +
                "• SUPER VIRTUAL SHIELD: +50% Fiend Shield, +65% Boss Shield\n" +
                "• STUNNING CORPSE EXPLOSION: Enemy explosion STUNS player!\n" +
                "• DEATH DEFIANCE: Fiends gain 3.0s IMMORTALITY upon dying!\n" +
                "• NIGHTMARE BOSS: 3.0x Health Pool & Phase 4 Super Enrage!\n\n" +
                "True hell for master warriors with high runes."
            ),
            LocalizationManager.T("THƯỞNG: GẤP 3 LẦN LINH HỒN (x3.0)", "REWARD: 300% SOULS (x3.0)")
        );

        // 4. Nút Xác Nhận Xuất Trận ở đáy
        GameObject confirmBtnObj = new GameObject("Btn_ConfirmDifficulty", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(Outline));
        confirmBtnObj.transform.SetParent(win.transform, false);
        RectTransform cfRt = confirmBtnObj.GetComponent<RectTransform>();
        cfRt.anchorMin = new Vector2(0.5f, 0f);
        cfRt.anchorMax = new Vector2(0.5f, 0f);
        cfRt.pivot = new Vector2(0.5f, 0f);
        cfRt.anchoredPosition = new Vector2(0f, 26f);
        cfRt.sizeDelta = new Vector2(640f, 82f);

        Image cfImg = confirmBtnObj.GetComponent<Image>();
        cfImg.sprite = SoulslikeHUDStyler.GetStoneButtonSprite();
        cfImg.type = Image.Type.Sliced;
        cfImg.color = new Color(0.12f, 0.18f, 0.28f, 0.98f);

        var cfOutl = confirmBtnObj.GetComponent<Outline>();
        cfOutl.effectColor = new Color(1f, 0.85f, 0.35f, 0.95f);
        cfOutl.effectDistance = new Vector2(2.5f, -2.5f);

        Button cfBtn = confirmBtnObj.GetComponent<Button>();
        cfBtn.onClick.AddListener(OnConfirmClicked);

        GameObject cfbTxtObj = new GameObject("Txt", typeof(RectTransform), typeof(TextMeshProUGUI));
        cfbTxtObj.transform.SetParent(confirmBtnObj.transform, false);
        RectTransform cfbRt = cfbTxtObj.GetComponent<RectTransform>();
        cfbRt.anchorMin = Vector2.zero;
        cfbRt.anchorMax = Vector2.one;
        cfbRt.offsetMin = Vector2.zero;
        cfbRt.offsetMax = Vector2.zero;

        confirmBtnText = cfbTxtObj.GetComponent<TextMeshProUGUI>();
        confirmBtnText.fontSize = 30f;
        confirmBtnText.fontStyle = FontStyles.Bold;
        confirmBtnText.alignment = TextAlignmentOptions.Center;
        confirmBtnText.color = new Color(1f, 0.92f, 0.65f, 1f);
        SoulslikeHUDStyler.SetSafeOutline(confirmBtnText, 0.40f, Color.black);

        RefreshCardHighlights();
        GameFontManager.ApplyFontsGlobally(gameObject);
    }

    private Outline CreateDifficultyCard(Transform parent, Vector2 pos, Vector2 size, GameDifficulty diff, string title, string badge, Color themeColor, string subtitle, string details, string reward)
    {
        GameObject card = new GameObject($"Card_{diff}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(Outline));
        card.transform.SetParent(parent, false);
        RectTransform crt = card.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0.5f, 0.5f);
        crt.anchorMax = new Vector2(0.5f, 0.5f);
        crt.pivot = new Vector2(0.5f, 0.5f);
        crt.anchoredPosition = pos;
        crt.sizeDelta = size;

        Image bg = card.GetComponent<Image>();
        bg.sprite = SoulslikeHUDStyler.GetStoneButtonSprite();
        bg.type = Image.Type.Sliced;
        bg.color = new Color(0.04f, 0.06f, 0.09f, 0.96f);

        Outline outl = card.GetComponent<Outline>();
        outl.effectColor = new Color(themeColor.r, themeColor.g, themeColor.b, 0.40f);
        outl.effectDistance = new Vector2(2f, -2f);

        Button btn = card.GetComponent<Button>();
        btn.onClick.AddListener(() =>
        {
            selectedDifficulty = diff;
            RefreshCardHighlights();
            if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
        });

        // Badge góc trên
        GameObject badgeObj = new GameObject("Badge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        badgeObj.transform.SetParent(card.transform, false);
        RectTransform brt = badgeObj.GetComponent<RectTransform>();
        brt.anchorMin = new Vector2(0.5f, 1f);
        brt.anchorMax = new Vector2(0.5f, 1f);
        brt.pivot = new Vector2(0.5f, 1f);
        brt.anchoredPosition = new Vector2(0f, -14f);
        brt.sizeDelta = new Vector2(250f, 36f);

        Image bImg = badgeObj.GetComponent<Image>();
        bImg.color = new Color(themeColor.r * 0.25f, themeColor.g * 0.25f, themeColor.b * 0.25f, 0.95f);
        var bOutl = badgeObj.AddComponent<Outline>();
        bOutl.effectColor = themeColor;
        bOutl.effectDistance = new Vector2(1.5f, -1.5f);

        GameObject bTxtObj = new GameObject("Txt", typeof(RectTransform), typeof(TextMeshProUGUI));
        bTxtObj.transform.SetParent(badgeObj.transform, false);
        RectTransform btr = bTxtObj.GetComponent<RectTransform>();
        btr.anchorMin = Vector2.zero;
        btr.anchorMax = Vector2.one;
        btr.offsetMin = Vector2.zero;
        btr.offsetMax = Vector2.zero;
        TextMeshProUGUI bTxt = bTxtObj.GetComponent<TextMeshProUGUI>();
        bTxt.text = $"• {badge.ToUpper()} •";
        bTxt.fontSize = 18f;
        bTxt.fontStyle = FontStyles.Bold;
        bTxt.alignment = TextAlignmentOptions.Center;
        bTxt.color = themeColor;

        // Card Title
        GameObject ctObj = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
        ctObj.transform.SetParent(card.transform, false);
        RectTransform ctrt = ctObj.GetComponent<RectTransform>();
        ctrt.anchorMin = new Vector2(0.5f, 1f);
        ctrt.anchorMax = new Vector2(0.5f, 1f);
        ctrt.pivot = new Vector2(0.5f, 1f);
        ctrt.anchoredPosition = new Vector2(0f, -58f);
        ctrt.sizeDelta = new Vector2(size.x - 30f, 44f);
        TextMeshProUGUI ctTxt = ctObj.GetComponent<TextMeshProUGUI>();
        ctTxt.text = title.ToUpper();
        ctTxt.fontSize = 32f;
        ctTxt.fontStyle = FontStyles.Bold;
        ctTxt.alignment = TextAlignmentOptions.Center;
        ctTxt.color = themeColor;
        SoulslikeHUDStyler.SetSafeOutline(ctTxt, 0.35f, Color.black);

        // Subtitle
        GameObject subObj = new GameObject("Subtitle", typeof(RectTransform), typeof(TextMeshProUGUI));
        subObj.transform.SetParent(card.transform, false);
        RectTransform stRt = subObj.GetComponent<RectTransform>();
        stRt.anchorMin = new Vector2(0.5f, 1f);
        stRt.anchorMax = new Vector2(0.5f, 1f);
        stRt.pivot = new Vector2(0.5f, 1f);
        stRt.anchoredPosition = new Vector2(0f, -104f);
        stRt.sizeDelta = new Vector2(size.x - 30f, 30f);
        TextMeshProUGUI stTxt = subObj.GetComponent<TextMeshProUGUI>();
        stTxt.text = subtitle;
        stTxt.fontSize = 20f;
        stTxt.fontStyle = FontStyles.Bold;
        stTxt.alignment = TextAlignmentOptions.Center;
        stTxt.color = new Color(0.88f, 0.92f, 0.98f, 0.85f);
        SoulslikeHUDStyler.SetSafeOutline(stTxt, 0.25f, Color.black);

        // Divider
        GameObject div = new GameObject("Div", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        div.transform.SetParent(card.transform, false);
        RectTransform divRt = div.GetComponent<RectTransform>();
        divRt.anchorMin = new Vector2(0.5f, 1f);
        divRt.anchorMax = new Vector2(0.5f, 1f);
        divRt.pivot = new Vector2(0.5f, 1f);
        divRt.anchoredPosition = new Vector2(0f, -138f);
        divRt.sizeDelta = new Vector2(size.x - 40f, 2f);
        div.GetComponent<Image>().color = new Color(themeColor.r, themeColor.g, themeColor.b, 0.40f);

        // Details Body Text (Liệt kê rõ các bất lợi và thông số)
        GameObject detObj = new GameObject("Details", typeof(RectTransform), typeof(TextMeshProUGUI));
        detObj.transform.SetParent(card.transform, false);
        RectTransform dRt = detObj.GetComponent<RectTransform>();
        dRt.anchorMin = new Vector2(0f, 1f);
        dRt.anchorMax = new Vector2(1f, 1f);
        dRt.pivot = new Vector2(0.5f, 1f);
        dRt.anchoredPosition = new Vector2(0f, -148f);
        dRt.sizeDelta = new Vector2(-36f, 440f);
        TextMeshProUGUI dTxt = detObj.GetComponent<TextMeshProUGUI>();
        dTxt.text = details;
        dTxt.fontSize = 23.5f;
        dTxt.lineSpacing = 10f;
        dTxt.enableWordWrapping = true;
        dTxt.alignment = TextAlignmentOptions.TopLeft;
        dTxt.color = new Color(0.95f, 0.97f, 1f, 0.98f);
        SoulslikeHUDStyler.SetSafeOutline(dTxt, 0.35f, Color.black);

        // Reward Banner ở chân thẻ
        GameObject rewObj = new GameObject("RewardBanner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        rewObj.transform.SetParent(card.transform, false);
        RectTransform rrt = rewObj.GetComponent<RectTransform>();
        rrt.anchorMin = new Vector2(0.5f, 0f);
        rrt.anchorMax = new Vector2(0.5f, 0f);
        rrt.pivot = new Vector2(0.5f, 0f);
        rrt.anchoredPosition = new Vector2(0f, 18f);
        rrt.sizeDelta = new Vector2(size.x - 36f, 60f);

        Image rewImg = rewObj.GetComponent<Image>();
        rewImg.color = new Color(0.06f, 0.10f, 0.15f, 0.95f);
        var rewOutl = rewObj.AddComponent<Outline>();
        rewOutl.effectColor = themeColor;
        rewOutl.effectDistance = new Vector2(1.5f, -1.5f);

        GameObject rTxtObj = new GameObject("Txt", typeof(RectTransform), typeof(TextMeshProUGUI));
        rTxtObj.transform.SetParent(rewObj.transform, false);
        RectTransform rtr = rTxtObj.GetComponent<RectTransform>();
        rtr.anchorMin = Vector2.zero;
        rtr.anchorMax = Vector2.one;
        rtr.offsetMin = Vector2.zero;
        rtr.offsetMax = Vector2.zero;
        TextMeshProUGUI rTxt = rTxtObj.GetComponent<TextMeshProUGUI>();
        rTxt.text = reward;
        rTxt.fontSize = 24f;
        rTxt.fontStyle = FontStyles.Bold;
        rTxt.alignment = TextAlignmentOptions.Center;
        rTxt.color = themeColor;
        SoulslikeHUDStyler.SetSafeOutline(rTxt, 0.35f, Color.black);

        return outl;
    }

    private void RefreshCardHighlights()
    {
        // Thẻ Normal
        if (cardOutlineNormal != null)
        {
            bool isSel = (selectedDifficulty == GameDifficulty.Normal);
            cardOutlineNormal.effectDistance = isSel ? new Vector2(4.5f, -4.5f) : new Vector2(1.5f, -1.5f);
            cardOutlineNormal.effectColor = isSel ? new Color(0.35f, 0.85f, 1f, 1f) : new Color(0.2f, 0.4f, 0.6f, 0.35f);
        }

        // Thẻ Hard
        if (cardOutlineHard != null)
        {
            bool isSel = (selectedDifficulty == GameDifficulty.Hard);
            cardOutlineHard.effectDistance = isSel ? new Vector2(4.5f, -4.5f) : new Vector2(1.5f, -1.5f);
            cardOutlineHard.effectColor = isSel ? new Color(1f, 0.60f, 0.15f, 1f) : new Color(0.6f, 0.3f, 0.1f, 0.35f);
        }

        // Thẻ Nightmare
        if (cardOutlineNightmare != null)
        {
            bool isSel = (selectedDifficulty == GameDifficulty.Nightmare);
            cardOutlineNightmare.effectDistance = isSel ? new Vector2(4.5f, -4.5f) : new Vector2(1.5f, -1.5f);
            cardOutlineNightmare.effectColor = isSel ? new Color(1f, 0.15f, 0.35f, 1f) : new Color(0.5f, 0.1f, 0.2f, 0.35f);
        }

        // Nút Confirm Button Text
        if (confirmBtnText != null)
        {
            string diffName = GameDifficultyManager.GetDifficultyNameVN(selectedDifficulty);
            confirmBtnText.text = LocalizationManager.T($"BẮT ĐẦU CHINH PHẠT: {diffName.ToUpper()}", $"START EXPEDITION: {diffName.ToUpper()}");
            confirmBtnText.color = GameDifficultyManager.GetDifficultyColor(selectedDifficulty);
        }
    }

    private void OnConfirmClicked()
    {
        GameDifficultyManager.CurrentDifficulty = selectedDifficulty;

        if (SoundManager.Instance != null) SoundManager.Instance.PlayBossWarning();
        Close();

        onConfirmedCallback?.Invoke();
    }

    public void Close()
    {
        if (Instance == this) Instance = null;
        Destroy(gameObject);
    }
}
