using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;

public class BossHealthBarUI : MonoBehaviour
{
    public static BossHealthBarUI Instance { get; private set; }

    [Header("UI References")]
    private CanvasGroup canvasGroup;
    private RectTransform panelRt;
    private TextMeshProUGUI bossNameText;
    private Slider healthSlider;
    private Image healthFillImage;
    private Slider ghostSlider;
    private TextMeshProUGUI phaseText;
    private TextMeshProUGUI hpPercentText;

    private Color[] phaseColors = new Color[]
    {
        new Color(0.95f, 0.22f, 0.22f, 1f), // Phase 1: Do ruc
        new Color(0.75f, 0.35f, 0.95f, 1f), // Phase 2: Tim ma thuat
        new Color(0.22f, 0.75f, 0.95f, 1f)  // Phase 3: Xanh ngoc
    };

    private BotWheelAI currentBoss;
    private Coroutine ghostRoutine;
    private bool isVisible = false;
    private int currentPhase = 3;

    public bool IsVisible => isVisible;

    void Awake()
    {
        Instance = this;
        if (canvasGroup == null) canvasGroup = GetComponent<CanvasGroup>();
        if (panelRt == null) panelRt = GetComponent<RectTransform>();
        if (panelRt != null) panelRt.anchoredPosition = new Vector2(0f, -44f);
        SoulslikeHUDStyler.StyleBossHealthBar(GetComponentInParent<Canvas>());
    }

    private void OnEnable()
    {
        LocalizationManager.OnLanguageChanged -= OnLanguageChanged;
        LocalizationManager.OnLanguageChanged += OnLanguageChanged;
    }

    private void OnDisable()
    {
        LocalizationManager.OnLanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged()
    {
        UpdatePhaseDisplay(currentPhase);
    }

    public static BossHealthBarUI EnsureInstance()
    {
        Canvas canvas = GameAutoBootstrap.GetMainGameplayCanvas();
        if (canvas == null || !canvas.gameObject.activeInHierarchy)
        {
            GameObject cObj = GameObject.Find("BossCanvas");
            if (cObj != null && cObj.GetComponent<Canvas>() != null && cObj.activeInHierarchy)
            {
                canvas = cObj.GetComponent<Canvas>();
            }
            else
            {
                if (cObj == null) cObj = new GameObject("BossCanvas");
                cObj.SetActive(true);
                canvas = cObj.GetComponent<Canvas>();
                if (canvas == null) canvas = cObj.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 9000;
                var scaler = cObj.GetComponent<CanvasScaler>();
                if (scaler == null) scaler = cObj.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                if (cObj.GetComponent<GraphicRaycaster>() == null) cObj.AddComponent<GraphicRaycaster>();
            }
        }

        if (Instance != null)
        {
            if (!Instance.gameObject.activeSelf) Instance.gameObject.SetActive(true);
            if (!Instance.gameObject.activeInHierarchy && canvas != null)
            {
                Instance.transform.SetParent(canvas.transform, false);
                Instance.gameObject.SetActive(true);
            }
            return Instance;
        }

        BossHealthBarUI existingUI = Object.FindAnyObjectByType<BossHealthBarUI>(FindObjectsInactive.Include);
        if (existingUI != null)
        {
            existingUI.gameObject.SetActive(true);
            if (!existingUI.gameObject.activeInHierarchy && canvas != null)
            {
                existingUI.transform.SetParent(canvas.transform, false);
                existingUI.gameObject.SetActive(true);
            }
            Instance = existingUI;
            return Instance;
        }

        Transform existing = canvas.transform.Find("BossHealthBarPanel");
        if (existing != null)
        {
            existing.gameObject.SetActive(true);
            var rt = existing.GetComponent<RectTransform>();
            if (rt != null) rt.anchoredPosition = new Vector2(0f, -44f);
            Instance = existing.GetComponent<BossHealthBarUI>();
            if (Instance != null) return Instance;
        }

        GameObject root = new GameObject("BossHealthBarPanel");
        root.transform.SetParent(canvas.transform, false);
        root.SetActive(true);

        RectTransform rootRt = root.AddComponent<RectTransform>();
        rootRt.anchorMin = new Vector2(0.5f, 1f);
        rootRt.anchorMax = new Vector2(0.5f, 1f);
        rootRt.pivot = new Vector2(0.5f, 1f);
        rootRt.anchoredPosition = new Vector2(0f, -44f);
        rootRt.sizeDelta = new Vector2(860f, 105f);

        CanvasGroup cg = root.AddComponent<CanvasGroup>();
        cg.alpha = 0f;

        var ui = root.AddComponent<BossHealthBarUI>();
        ui.canvasGroup = cg;
        ui.panelRt = rootRt;

        // 1. Health Bar Background Frame (Nằm TRÊN theo đúng yêu cầu người dùng)
        GameObject frameObj = new GameObject("FrameBg");
        frameObj.transform.SetParent(root.transform, false);
        RectTransform frameRt = frameObj.AddComponent<RectTransform>();
        frameRt.anchorMin = new Vector2(0.5f, 1f);
        frameRt.anchorMax = new Vector2(0.5f, 1f);
        frameRt.pivot = new Vector2(0.5f, 1f);
        frameRt.anchoredPosition = new Vector2(0f, -2f);
        frameRt.sizeDelta = new Vector2(880f, 36f);

        Image frameImg = frameObj.AddComponent<Image>();
        frameImg.color = new Color(0.06f, 0.07f, 0.10f, 0.95f);

        // 2. Boss Name Text (Nằm DƯỚI thanh HP Boss)
        GameObject nameObj = new GameObject("BossNameText");
        nameObj.transform.SetParent(root.transform, false);
        RectTransform nameRt = nameObj.AddComponent<RectTransform>();
        nameRt.anchorMin = new Vector2(0.5f, 1f);
        nameRt.anchorMax = new Vector2(0.5f, 1f);
        nameRt.pivot = new Vector2(0.5f, 1f);
        nameRt.anchoredPosition = new Vector2(0f, -44f);
        nameRt.sizeDelta = new Vector2(840f, 32f);

        var nameTmp = nameObj.AddComponent<TextMeshProUGUI>();
        nameTmp.font = GameFontManager.HeaderFont;
        nameTmp.text = LocalizationManager.T("PHÁO ĐÀI BÁNH XE CỔ ĐẠI", "THE ANCIENT TITAN WHEEL");
        nameTmp.fontSize = 24;
        nameTmp.fontStyle = FontStyles.Bold;
        nameTmp.color = new Color(1f, 0.88f, 0.45f);
        nameTmp.alignment = TextAlignmentOptions.Center;
        ui.bossNameText = nameTmp;

        // 3. Ghost Slider
        GameObject ghostObj = new GameObject("GhostSlider");
        ghostObj.transform.SetParent(frameObj.transform, false);
        RectTransform ghostRt = ghostObj.AddComponent<RectTransform>();
        ghostRt.anchorMin = Vector2.zero;
        ghostRt.anchorMax = Vector2.one;
        ghostRt.sizeDelta = Vector2.zero;

        Slider gSlider = ghostObj.AddComponent<Slider>();
        gSlider.minValue = 0f;
        gSlider.maxValue = 1f;
        gSlider.value = 1f;

        GameObject gFill = new GameObject("Fill");
        gFill.transform.SetParent(ghostObj.transform, false);
        RectTransform gfRt = gFill.AddComponent<RectTransform>();
        gfRt.anchorMin = Vector2.zero;
        gfRt.anchorMax = Vector2.one;
        gfRt.sizeDelta = Vector2.zero;
        Image gfImg = gFill.AddComponent<Image>();
        gfImg.color = new Color(1f, 0.85f, 0.35f, 0.75f);
        gSlider.fillRect = gfRt;
        ui.ghostSlider = gSlider;

        // 4. Main Health Slider
        GameObject hpObj = new GameObject("HealthSlider");
        hpObj.transform.SetParent(frameObj.transform, false);
        RectTransform hpRt = hpObj.AddComponent<RectTransform>();
        hpRt.anchorMin = Vector2.zero;
        hpRt.anchorMax = Vector2.one;
        hpRt.sizeDelta = Vector2.zero;

        Slider hpSlider = hpObj.AddComponent<Slider>();
        hpSlider.minValue = 0f;
        hpSlider.maxValue = 1f;
        hpSlider.value = 1f;

        GameObject hpFill = new GameObject("Fill");
        hpFill.transform.SetParent(hpObj.transform, false);
        RectTransform hpfRt = hpFill.AddComponent<RectTransform>();
        hpfRt.anchorMin = Vector2.zero;
        hpfRt.anchorMax = Vector2.one;
        hpfRt.sizeDelta = Vector2.zero;
        Image hpfImg = hpFill.AddComponent<Image>();
        hpfImg.color = ui.phaseColors[2];
        hpSlider.fillRect = hpfRt;
        ui.healthSlider = hpSlider;
        ui.healthFillImage = hpfImg;

        // 5. HP Percent Text
        GameObject hpTxtObj = new GameObject("HpPercent");
        hpTxtObj.transform.SetParent(frameObj.transform, false);
        RectTransform hpTxtRt = hpTxtObj.AddComponent<RectTransform>();
        hpTxtRt.anchorMin = Vector2.zero;
        hpTxtRt.anchorMax = Vector2.one;
        hpTxtRt.sizeDelta = Vector2.zero;
        var hpTmp = hpTxtObj.AddComponent<TextMeshProUGUI>();
        hpTmp.font = GameFontManager.BodyFont;
        hpTmp.text = "100%";
        hpTmp.fontSize = 26f;
        hpTmp.fontStyle = FontStyles.Bold;
        hpTmp.color = Color.white;
        hpTmp.alignment = TextAlignmentOptions.Center;
        SoulslikeHUDStyler.SetSafeOutline(hpTmp, 0.45f, Color.black);
        ui.hpPercentText = hpTmp;

        // 6. Phase Indicators (Dòng chữ dưới thanh boss - đã tắt theo yêu cầu)
        GameObject phaseObj = new GameObject("PhaseIndicator");
        phaseObj.transform.SetParent(root.transform, false);
        phaseObj.SetActive(false);

        Instance = ui;
        return ui;
    }

    private GameObject trackedBossObject = null;

    public void ShowBoss(string name, int totalPhases = 3)
    {
        ShowBoss((GameObject)null, name, totalPhases);
    }

    public void ShowBoss(GameObject bossObj, string name, int totalPhases = 3)
    {
        trackedBossObject = bossObj;
        ShowBoss((BotWheelAI)null, name);
        UpdatePhaseDisplay(totalPhases);
    }

    public void ShowBoss(BotWheelAI boss, string name)
    {
        if (!gameObject.activeSelf) gameObject.SetActive(true);
        if (!gameObject.activeInHierarchy)
        {
            Canvas canvas = GameAutoBootstrap.GetMainGameplayCanvas();
            if (canvas != null && canvas.gameObject.activeInHierarchy)
            {
                transform.SetParent(canvas.transform, false);
            }
            gameObject.SetActive(true);
        }

        currentBoss = boss;
        if (boss != null) trackedBossObject = boss.gameObject;
        if (bossNameText != null) bossNameText.text = name;

        if (healthSlider != null) healthSlider.value = 1f;
        if (ghostSlider != null) ghostSlider.value = 1f;
        UpdatePhaseDisplay(3);

        if (gameObject.activeInHierarchy)
        {
            StopAllCoroutines();
            StartCoroutine(FadeInRoutine());
        }
        else
        {
            isVisible = true;
            if (canvasGroup != null) canvasGroup.alpha = 1f;
        }
    }

    public void AnimateFillFromZero(float duration = 0.8f)
    {
        if (gameObject.activeInHierarchy)
        {
            StartCoroutine(AnimateFillRoutine(duration));
        }
        else
        {
            if (healthSlider != null) healthSlider.value = 1f;
            if (ghostSlider != null) ghostSlider.value = 1f;
            if (hpPercentText != null) hpPercentText.text = "100%";
        }
    }

    private IEnumerator AnimateFillRoutine(float duration)
    {
        if (healthSlider != null) healthSlider.value = 0f;
        if (ghostSlider != null) ghostSlider.value = 0f;
        if (hpPercentText != null) hpPercentText.text = "0%";

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = 1f - Mathf.Pow(1f - t, 3f);
            if (healthSlider != null) healthSlider.value = eased;
            if (ghostSlider != null) ghostSlider.value = eased;
            if (hpPercentText != null) hpPercentText.text = $"{Mathf.CeilToInt(eased * 100f)}%";
            yield return null;
        }

        if (healthSlider != null) healthSlider.value = 1f;
        if (ghostSlider != null) ghostSlider.value = 1f;
        if (hpPercentText != null) hpPercentText.text = "100%";
    }

    public void UpdateHealth(int currentHp, int maxHp, int phase)
    {
        if (maxHp <= 0) return;

        if (!gameObject.activeSelf) gameObject.SetActive(true);
        if (!gameObject.activeInHierarchy)
        {
            Canvas canvas = GameAutoBootstrap.GetMainGameplayCanvas();
            if (canvas != null && canvas.gameObject.activeInHierarchy)
            {
                transform.SetParent(canvas.transform, false);
            }
            gameObject.SetActive(true);
        }

        float norm = Mathf.Clamp01((float)currentHp / maxHp);

        if (healthSlider != null) healthSlider.value = norm;
        if (hpPercentText != null)
        {
            int pct = Mathf.CeilToInt(norm * 100f);
            GameObject bossGo = trackedBossObject;
            if (bossGo == null && currentBoss != null) bossGo = currentBoss.gameObject;
            if (bossGo != null && DifficultyEnemyAffix.GetVirtualShield(bossGo, out int curS, out _))
            {
                hpPercentText.text = $"{pct}% <color=#55FFFF>(+{curS})</color>";
            }
            else
            {
                hpPercentText.text = $"{pct}%";
            }
            hpPercentText.fontSize = 26f;
            hpPercentText.alignment = TextAlignmentOptions.Center;
        }

        UpdatePhaseDisplay(phase);

        if (gameObject.activeInHierarchy)
        {
            if (ghostRoutine != null) StopCoroutine(ghostRoutine);
            ghostRoutine = StartCoroutine(GhostFillRoutine(norm));
        }
        else
        {
            if (ghostSlider != null) ghostSlider.value = norm;
        }
    }

    public void UpdatePhaseDisplay(int phase)
    {
        currentPhase = phase;
        if (healthFillImage != null)
        {
            if (phase >= 4)
            {
                healthFillImage.sprite = SoulslikeHUDStyler.GetRubyFillSprite();
                healthFillImage.type = Image.Type.Sliced;
                healthFillImage.color = new Color(1f, 0.12f, 0.25f, 1f); // Phase 4 Cuồng Nộ Tối Thượng
            }
            else if (phase == 3)
            {
                healthFillImage.sprite = SoulslikeHUDStyler.GetRubyFillSprite();
                healthFillImage.type = Image.Type.Sliced;
                healthFillImage.color = Color.white;
            }
            else if (phase == 2)
            {
                healthFillImage.sprite = SoulslikeHUDStyler.GetAmethystFillSprite();
                healthFillImage.type = Image.Type.Sliced;
                healthFillImage.color = Color.white;
            }
            else
            {
                healthFillImage.sprite = SoulslikeHUDStyler.GetRubyFillSprite();
                healthFillImage.type = Image.Type.Sliced;
                healthFillImage.color = new Color(1f, 0.35f, 0.35f, 1f);
            }
        }

        if (phaseText != null)
        {
            phaseText.text = "";
            phaseText.gameObject.SetActive(false);
        }
    }

    public void HideBoss()
    {
        if (gameObject.activeInHierarchy)
        {
            StopAllCoroutines();
            StartCoroutine(FadeOutRoutine());
        }
        else
        {
            isVisible = false;
            if (canvasGroup != null) canvasGroup.alpha = 0f;
            gameObject.SetActive(false);
        }
    }

    private IEnumerator FadeInRoutine()
    {
        isVisible = true;
        float t = 0f;
        while (t < 0.35f)
        {
            t += Time.unscaledDeltaTime;
            if (canvasGroup != null) canvasGroup.alpha = Mathf.Lerp(0f, 1f, t / 0.35f);
            yield return null;
        }
        if (canvasGroup != null) canvasGroup.alpha = 1f;
    }

    private IEnumerator FadeOutRoutine()
    {
        isVisible = false;
        float t = 0f;
        while (t < 0.45f)
        {
            t += Time.unscaledDeltaTime;
            if (canvasGroup != null) canvasGroup.alpha = Mathf.Lerp(1f, 0f, t / 0.45f);
            yield return null;
        }
        if (canvasGroup != null) canvasGroup.alpha = 0f;
        gameObject.SetActive(false);
    }

    private IEnumerator GhostFillRoutine(float targetVal)
    {
        yield return new WaitForSecondsRealtime(0.2f);
        if (ghostSlider == null) yield break;

        float startVal = ghostSlider.value;
        float t = 0f;
        while (t < 0.35f)
        {
            t += Time.unscaledDeltaTime;
            ghostSlider.value = Mathf.Lerp(startVal, targetVal, t / 0.35f);
            yield return null;
        }
        ghostSlider.value = targetVal;
    }
}