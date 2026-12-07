using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public struct NpcDialogueChoice
{
    public string label;
    public string badgeText; // Ký hiệu ngắn gọn (dùng ký tự hỗ trợ 100% font, không Tofu)
    public Color badgeColor;
    public Sprite responsePortrait; // Dáng cử động & biểu cảm mới của NPC khi chọn câu này!
    public Action onSelected;
}

/// <summary>
/// VAELSTRIDER: RUINBOUND - Giao Diện Đối Thoại NPC Phong Cách Visual Novel / Genshin Impact
/// - Chân dung bán thân NPC cỡ lớn bên trái (tràn nhẹ xuống khung thoại).
/// - Khung thoại giấy ngà viền vàng đồng bên dưới + thẻ tên xanh than gắn sao vàng góc trên trái.
/// - Các nút lựa chọn dạng viên thuốc xanh than xếp dọc bên phải phía trên khung thoại.
/// - Nút đóng tròn (X) góc trên phải, hiệu ứng gõ chữ mượt mà (chạm khung thoại để hiện hết ngay).
/// - 100% Resources.Load, 60 FPS Android Mobile-First.
/// </summary>
public class SurvivalNpcDialogueUI : MonoBehaviour
{
    public static SurvivalNpcDialogueUI Instance { get; private set; }

    public bool IsOpen => rootPanel != null && rootPanel.activeSelf;

    private Canvas dialogueCanvas;
    private GameObject rootPanel;
    private Image portraitImg;
    private Image portraitPrevImg;
    private RectTransform portraitRt;
    private TextMeshProUGUI speakerNameText;
    private TextMeshProUGUI bodyText;
    private RectTransform diamondRt;
    private Transform choicesContainer;
    private readonly List<GameObject> spawnedChoices = new List<GameObject>(6);

    private string fullMessage = "";
    private float typeProgress = 0f;
    private float portraitAnimT = 0f;
    private float poseCrossfadeT = 1f;
    private Action pendingContinueAction;
    private const float CHARS_PER_SEC = 48f;

    public static SurvivalNpcDialogueUI EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalNpcDialogueUI>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalNpcDialogueUI");
        Instance = go.AddComponent<SurvivalNpcDialogueUI>();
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
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (dialogueCanvas != null) Destroy(dialogueCanvas.gameObject);
    }

    private void BuildUI()
    {
        GameObject canvasObj = new GameObject("SurvivalNpcDialogue_Canvas");
        dialogueCanvas = canvasObj.AddComponent<Canvas>();
        dialogueCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        dialogueCanvas.sortingOrder = 140;

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasObj.AddComponent<GraphicRaycaster>();

        // 1. Vùng gốc nhẹ trong suốt (KHÔNG che kín hay làm tối cảnh game!)
        rootPanel = CreatePanel(canvasObj.transform, "DialogueRoot",
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(0.02f, 0.04f, 0.08f, 0.18f));
        SetStretchZero(rootPanel);

        // 2. Nút Đóng Tròn (X) góc trên phải giống phong cách Genshin
        GameObject closeObj = CreatePanel(rootPanel.transform, "Btn_CloseDialogue",
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-36f, -32f), new Vector2(68f, 68f), new Color(0.96f, 0.94f, 0.90f, 0.96f));
        var closeImg = closeObj.GetComponent<Image>();
        closeImg.sprite = CreateCircleSprite(64);
        AddOutline(closeObj, new Color(0.20f, 0.24f, 0.34f, 0.85f), 2.5f);
        var closeBtn = closeObj.AddComponent<Button>();
        closeBtn.onClick.AddListener(Close);

        var closeTxt = CreateText(closeObj.transform, "X", "X", 30, new Color(0.18f, 0.22f, 0.32f, 1f),
            Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
        SetStretchZero(closeTxt.gameObject);
        closeTxt.fontStyle = FontStyles.Bold;

        // 3. Chân Dung Bán Thân NPC cỡ lớn bên trái (2 lớp Image cross-fade chuyển dáng cử động mượt, KHÔNG rung!)
        GameObject portRoot = new GameObject("NpcPortraitRoot", typeof(RectTransform));
        portRoot.transform.SetParent(rootPanel.transform, false);
        portraitRt = portRoot.GetComponent<RectTransform>();
        portraitRt.anchorMin = new Vector2(0.01f, 0.02f);
        portraitRt.anchorMax = new Vector2(0.42f, 0.90f);
        portraitRt.offsetMin = Vector2.zero;
        portraitRt.offsetMax = Vector2.zero;

        GameObject prevObj = new GameObject("PortraitPrev", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        prevObj.transform.SetParent(portRoot.transform, false);
        SetStretchZero(prevObj);
        portraitPrevImg = prevObj.GetComponent<Image>();
        portraitPrevImg.preserveAspect = true;
        portraitPrevImg.raycastTarget = false;
        portraitPrevImg.enabled = false;

        GameObject portObj = new GameObject("NpcPortrait", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        portObj.transform.SetParent(portRoot.transform, false);
        SetStretchZero(portObj);
        portraitImg = portObj.GetComponent<Image>();
        portraitImg.preserveAspect = true;
        portraitImg.raycastTarget = false;

        // 4. Khung Thoại Popup Giấy Ngà Viền Vàng Đồng nằm gọn ở mép dưới màn hình (24% chiều cao!)
        Color parchmentBg = new Color(0.95f, 0.93f, 0.87f, 0.96f);
        Color goldBorder  = new Color(0.76f, 0.64f, 0.38f, 1f);
        Color navyBanner  = new Color(0.15f, 0.20f, 0.31f, 0.97f);
        Color inkDark     = new Color(0.15f, 0.17f, 0.23f, 1f);

        GameObject boxOuter = CreatePanel(rootPanel.transform, "DialogueBoxOuter",
            new Vector2(0.05f, 0.035f), new Vector2(0.95f, 0.28f), new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, parchmentBg);
        var boxRt = boxOuter.GetComponent<RectTransform>();
        boxRt.offsetMin = Vector2.zero;
        boxRt.offsetMax = Vector2.zero;
        AddOutline(boxOuter, goldBorder, 4.5f);

        // Chạm vào khung thoại để hiện hết chữ ngay nếu đang chạy typewriter
        var boxTapBtn = boxOuter.AddComponent<Button>();
        boxTapBtn.transition = Selectable.Transition.None;
        boxTapBtn.onClick.AddListener(CompleteTypewriterImmediate);

        // Viền mảnh sang trọng bên trong khung thoại
        GameObject boxTrim = CreatePanel(boxOuter.transform, "InnerTrim",
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero, new Color(1f, 1f, 1f, 0f));
        var trimRt = boxTrim.GetComponent<RectTransform>();
        trimRt.offsetMin = new Vector2(10f, 10f);
        trimRt.offsetMax = new Vector2(-10f, -10f);
        AddOutline(boxTrim, new Color(0.84f, 0.75f, 0.54f, 0.65f), 2f);
        boxTrim.GetComponent<Image>().raycastTarget = false;

        // 5. Thẻ Tên NPC Xanh Than + Huy Hiệu Vàng đặt nổi trên mép trái khung thoại (luôn rõ 100%, không bị khuất!)
        GameObject nameBanner = CreatePanel(boxOuter.transform, "NameplateBanner",
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
            new Vector2(64f, 4f), new Vector2(390f, 52f), navyBanner);
        AddOutline(nameBanner, goldBorder, 3f);

        var starTxt = CreateText(nameBanner.transform, "StarEmblem", "*", 30, new Color(1f, 0.86f, 0.44f, 1f),
            new Vector2(14f, 0f), new Vector2(36f, 52f), TextAlignmentOptions.Center);
        starTxt.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        starTxt.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        starTxt.rectTransform.pivot = new Vector2(0f, 0.5f);
        starTxt.fontStyle = FontStyles.Bold;

        speakerNameText = CreateText(nameBanner.transform, "SpeakerName", "Lina", 25, new Color(0.98f, 0.94f, 0.80f, 1f),
            Vector2.zero, Vector2.zero, TextAlignmentOptions.MidlineLeft);
        speakerNameText.rectTransform.anchorMin = Vector2.zero;
        speakerNameText.rectTransform.anchorMax = Vector2.one;
        speakerNameText.rectTransform.offsetMin = new Vector2(54f, 2f);
        speakerNameText.rectTransform.offsetMax = new Vector2(-16f, -2f);
        speakerNameText.fontStyle = FontStyles.Bold;
        speakerNameText.enableAutoSizing = true;
        speakerNameText.fontSizeMin = 18f;
        speakerNameText.fontSizeMax = 25f;

        // 6. Nội dung lời thoại (tự co chữ vừa khung, KHÔNG BAO GIỜ bị cắt hay khuất chữ!)
        bodyText = CreateText(boxOuter.transform, "DialogueBody", "", 28, inkDark,
            Vector2.zero, Vector2.zero, TextAlignmentOptions.TopLeft);
        bodyText.rectTransform.anchorMin = Vector2.zero;
        bodyText.rectTransform.anchorMax = Vector2.one;
        bodyText.rectTransform.offsetMin = new Vector2(58f, 28f);
        bodyText.rectTransform.offsetMax = new Vector2(-58f, -40f);
        bodyText.fontStyle = FontStyles.Bold;
        bodyText.enableAutoSizing = true;
        bodyText.fontSizeMin = 18f;
        bodyText.fontSizeMax = 28f;
        bodyText.raycastTarget = false;

        // 7. Mũi tên vàng nhấp nhô nhẹ ở mép dưới khung thoại
        var diamondTxt = CreateText(boxOuter.transform, "NextDiamond", "v", 20, new Color(0.84f, 0.68f, 0.28f, 1f),
            new Vector2(0f, 8f), new Vector2(36f, 26f), TextAlignmentOptions.Center);
        diamondRt = diamondTxt.rectTransform;
        diamondRt.anchorMin = new Vector2(0.5f, 0f);
        diamondRt.anchorMax = new Vector2(0.5f, 0f);
        diamondRt.pivot = new Vector2(0.5f, 0f);
        diamondTxt.raycastTarget = false;

        // 8. Vùng Các Nút Lựa Chọn Xếp Dọc Bên Phải Phía Trên Khung Thoại
        GameObject chObj = new GameObject("ChoicesContainer", typeof(RectTransform));
        chObj.transform.SetParent(rootPanel.transform, false);
        var chRt = chObj.GetComponent<RectTransform>();
        chRt.anchorMin = new Vector2(0.58f, 0.305f);
        chRt.anchorMax = new Vector2(0.945f, 0.72f);
        chRt.offsetMin = Vector2.zero;
        chRt.offsetMax = Vector2.zero;
        choicesContainer = chObj.transform;

        rootPanel.SetActive(false);

        GameFontManager.EnsureInitialized();
        GameFontManager.ApplyFontsGlobally(canvasObj);
    }

    public void Open(string speakerName, Sprite portrait, string message, List<NpcDialogueChoice> choices)
    {
        if (rootPanel == null) return;

        if (speakerNameText != null) speakerNameText.text = speakerName;
        pendingContinueAction = null;
        if (portraitImg != null)
        {
            portraitImg.sprite = portrait;
            portraitImg.enabled = portrait != null;
            portraitImg.color = Color.white;
        }
        if (portraitPrevImg != null) portraitPrevImg.enabled = false;
        poseCrossfadeT = 1f;

        SetMessage(message);
        RebuildChoices(choices);

        if (!rootPanel.activeSelf)
        {
            portraitAnimT = 0f;
            rootPanel.SetActive(true);
            SoundManager.Instance?.PlayButtonClick();
        }
    }

    public void SetPortraitPose(Sprite newPose)
    {
        if (newPose == null || portraitImg == null || portraitImg.sprite == newPose) return;
        if (portraitPrevImg != null && portraitImg.sprite != null)
        {
            portraitPrevImg.sprite = portraitImg.sprite;
            portraitPrevImg.color = Color.white;
            portraitPrevImg.enabled = true;
        }
        portraitImg.sprite = newPose;
        portraitImg.enabled = true;
        portraitImg.color = new Color(1f, 1f, 1f, 0f);
        poseCrossfadeT = 0f;
    }

    public void UpdateDialogue(string message, List<NpcDialogueChoice> choices)
    {
        pendingContinueAction = null;
        SetMessage(message);
        RebuildChoices(choices);
    }

    /// <summary>
    /// Chuyển tiếp 1 lượt thoại giữa 2 nhân vật (VD: Bạn nói -> chạm khung thoại để chuyển sang Lina đáp lại!).
    /// </summary>
    public void ShowTurn(string speakerName, Sprite portraitPose, string message, List<NpcDialogueChoice> choices, Action onContinueTap = null)
    {
        if (speakerNameText != null && !string.IsNullOrEmpty(speakerName))
            speakerNameText.text = speakerName;
        if (portraitPose != null)
            SetPortraitPose(portraitPose);
        pendingContinueAction = onContinueTap;
        SetMessage(message);
        RebuildChoices(choices);
    }

    public void Close()
    {
        pendingContinueAction = null;
        if (rootPanel != null && rootPanel.activeSelf)
        {
            rootPanel.SetActive(false);
            SoundManager.Instance?.PlayButtonClick();
        }
    }

    private void SetMessage(string message)
    {
        fullMessage = message ?? "";
        typeProgress = 0f;
        if (bodyText != null) bodyText.text = "";
    }

    private void CompleteTypewriterImmediate()
    {
        if (bodyText != null && typeProgress < fullMessage.Length)
        {
            typeProgress = fullMessage.Length;
            bodyText.text = fullMessage;
            return;
        }
        if (pendingContinueAction != null)
        {
            Action next = pendingContinueAction;
            pendingContinueAction = null;
            SoundManager.Instance?.PlayButtonClick();
            next.Invoke();
        }
    }

    private void RebuildChoices(List<NpcDialogueChoice> choices)
    {
        for (int i = 0; i < spawnedChoices.Count; i++)
        {
            if (spawnedChoices[i] != null) Destroy(spawnedChoices[i]);
        }
        spawnedChoices.Clear();

        if (choices == null || choices.Count == 0 || choicesContainer == null) return;

        Color pillBg     = new Color(0.14f, 0.19f, 0.29f, 0.94f);
        Color pillBorder = new Color(0.84f, 0.74f, 0.50f, 0.90f);

        const float btnH = 70f;
        const float gap  = 14f;
        int count = choices.Count;

        // Xếp từ dưới lên trên sát mép trên khung thoại giống hệt Genshin Impact!
        for (int i = 0; i < count; i++)
        {
            var ch = choices[i];
            int reverseIdx = (count - 1) - i;
            float yPos = reverseIdx * (btnH + gap);

            GameObject pill = CreatePanel(choicesContainer, "Choice_" + i,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, yPos), new Vector2(0f, btnH), pillBg);
            var pRt = pill.GetComponent<RectTransform>();
            pRt.offsetMin = new Vector2(0f, yPos);
            pRt.offsetMax = new Vector2(0f, yPos + btnH);
            AddOutline(pill, pillBorder, 2.5f);

            var btn = pill.AddComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.08f, 0.96f, 1f);
            colors.pressedColor = new Color(0.86f, 0.80f, 0.68f, 1f);
            btn.colors = colors;
            Action captured = ch.onSelected;
            Sprite capturedPose = ch.responsePortrait;
            btn.onClick.AddListener(() =>
            {
                SoundManager.Instance?.PlayButtonClick();
                if (capturedPose != null)
                    SetPortraitPose(capturedPose);
                captured?.Invoke();
            });

            // Huy hiệu tròn màu bên trái nút lựa chọn
            GameObject badgeObj = CreatePanel(pill.transform, "Badge",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(16f, 0f), new Vector2(42f, 42f), ch.badgeColor.a > 0.01f ? ch.badgeColor : new Color(0.95f, 0.84f, 0.48f, 1f));
            var bImg = badgeObj.GetComponent<Image>();
            bImg.sprite = CreateCircleSprite(32);
            bImg.raycastTarget = false;

            var bTxt = CreateText(badgeObj.transform, "Sym", string.IsNullOrEmpty(ch.badgeText) ? "•" : ch.badgeText,
                22, new Color(0.14f, 0.18f, 0.28f, 1f), Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
            SetStretchZero(bTxt.gameObject);
            bTxt.fontStyle = FontStyles.Bold;
            bTxt.raycastTarget = false;

            // Nội dung lựa chọn trắng sáng rõ nét
            var lbl = CreateText(pill.transform, "Label", ch.label, 24, Color.white,
                Vector2.zero, Vector2.zero, TextAlignmentOptions.MidlineLeft);
            lbl.rectTransform.anchorMin = Vector2.zero;
            lbl.rectTransform.anchorMax = Vector2.one;
            lbl.rectTransform.offsetMin = new Vector2(74f, 4f);
            lbl.rectTransform.offsetMax = new Vector2(-22f, -4f);
            lbl.fontStyle = FontStyles.Bold;
            lbl.enableAutoSizing = true;
            lbl.fontSizeMin = 17f;
            lbl.fontSizeMax = 24f;
            lbl.raycastTarget = false;

            spawnedChoices.Add(pill);
        }

        GameFontManager.ApplyFontsGlobally(choicesContainer.gameObject);
    }

    private void Update()
    {
        if (!IsOpen) return;

        float dt = Time.unscaledDeltaTime;

        // Hiệu ứng gõ chữ mượt mà
        if (bodyText != null && typeProgress < fullMessage.Length)
        {
            typeProgress = Mathf.Min(fullMessage.Length, typeProgress + dt * CHARS_PER_SEC);
            int chars = Mathf.FloorToInt(typeProgress);
            if (bodyText.text.Length != chars)
                bodyText.text = fullMessage.Substring(0, chars);
        }

        // Hiệu ứng chân dung NPC lướt vào nhẹ lúc mở + chuyển mượt giữa các dáng cử động thật (KHÔNG rung lắc!)
        if (portraitRt != null)
        {
            if (portraitAnimT < 1f)
            {
                portraitAnimT = Mathf.Min(1f, portraitAnimT + dt * 4.5f);
                float ease = 1f - Mathf.Pow(1f - portraitAnimT, 3f);
                portraitRt.anchoredPosition = new Vector2(Mathf.Lerp(-70f, 0f, ease), 0f);
                if (portraitImg != null && poseCrossfadeT >= 1f)
                    portraitImg.color = new Color(1f, 1f, 1f, ease);
            }
            else
            {
                portraitRt.anchoredPosition = Vector2.zero;
            }
        }

        if (poseCrossfadeT < 1f)
        {
            poseCrossfadeT = Mathf.Min(1f, poseCrossfadeT + dt * 6.5f);
            float ease = 1f - Mathf.Pow(1f - poseCrossfadeT, 2f);
            if (portraitImg != null)
                portraitImg.color = new Color(1f, 1f, 1f, ease);
            if (portraitPrevImg != null)
            {
                portraitPrevImg.color = new Color(1f, 1f, 1f, 1f - ease);
                if (poseCrossfadeT >= 1f) portraitPrevImg.enabled = false;
            }
        }

        // Kim cương vàng nhấp nhô nhẹ
        if (diamondRt != null)
        {
            float bob = Mathf.Sin(Time.unscaledTime * 4.2f) * 4f;
            diamondRt.anchoredPosition = new Vector2(0f, 12f + bob);
        }

        if (Input.GetKeyDown(KeyCode.Escape))
            Close();
    }

    // ─── UI HELPERS ────────────────────────────────────────────────────────

    private static void SetStretchZero(GameObject go)
    {
        var rt = go.GetComponent<RectTransform>();
        if (rt == null) return;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private static GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size, Color bg)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        go.GetComponent<Image>().color = bg;
        return go;
    }

    private static void AddOutline(GameObject go, Color col, float thickness)
    {
        var ol = go.AddComponent<Outline>();
        ol.effectColor = col;
        ol.effectDistance = new Vector2(thickness, -thickness);
    }

    private static TextMeshProUGUI CreateText(Transform parent, string name, string txt, float size, Color col, Vector2 pos, Vector2 box, TextAlignmentOptions align)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = pos; rt.sizeDelta = box;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = txt; tmp.fontSize = size; tmp.color = col; tmp.alignment = align;
        return tmp;
    }

    private static Sprite cachedCircleSprite;
    private static Sprite CreateCircleSprite(int size)
    {
        if (cachedCircleSprite != null) return cachedCircleSprite;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        float r = (size - 2) * 0.5f;
        float c = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c));
                float a = Mathf.Clamp01((r - d) * 1.5f + 0.5f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }
        tex.Apply();
        cachedCircleSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        return cachedCircleSprite;
    }
}
