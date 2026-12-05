using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Bộ dựng UI nhỏ gọn dùng chung cho Thanh Theo Dõi Nhiệm Vụ \u0026 trang NHIỆM VỤ trong Sổ Tay Sinh Tồn.
/// Chạy được cả Edit Mode (bake vào scene) lẫn runtime.
/// </summary>
public static class SurvivalQuestUI
{
    public static readonly Color PaperDark   = new Color(0.24f, 0.16f, 0.08f, 1f);
    public static readonly Color PaperInk    = new Color(0.36f, 0.25f, 0.14f, 1f);
    public static readonly Color PaperCard   = new Color(0.91f, 0.85f, 0.72f, 1f);
    public static readonly Color PaperFaded  = new Color(0.55f, 0.47f, 0.36f, 1f);
    public static readonly Color BronzeGold  = new Color(0.76f, 0.62f, 0.36f, 0.95f);
    public static readonly Color ClaimGreen  = new Color(0.24f, 0.58f, 0.30f, 1f);
    public static readonly Color DisabledBtn = new Color(0.55f, 0.50f, 0.42f, 1f);
    public static readonly Color QuestBlue   = new Color(0.23f, 0.37f, 0.62f, 1f);

    public static GameObject Panel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size, Color bg)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.color = bg;
        img.raycastTarget = false;
        return go;
    }

    public static Outline AddOutline(GameObject go, Color col, float thickness)
    {
        var ol = go.AddComponent<Outline>();
        ol.effectColor = col;
        ol.effectDistance = new Vector2(thickness, -thickness);
        return ol;
    }

    /// <summary>Text neo góc trên-trái của parent.</summary>
    public static TextMeshProUGUI Text(Transform parent, string name, string txt, float size, Color col, Vector2 pos, Vector2 box, TextAlignmentOptions align)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = pos; rt.sizeDelta = box;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = txt; tmp.fontSize = size; tmp.color = col; tmp.alignment = align;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Overflow;
        if (Application.isPlaying)
        {
            GameFontManager.EnsureInitialized();
            GameFontManager.ApplyFontToText(tmp);
        }
        return tmp;
    }

    public static void Stretch(RectTransform rt, Vector2 offMin, Vector2 offMax)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = offMin; rt.offsetMax = offMax;
    }

    public static GameObject Button(Transform parent, string name, string label, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size, Color bg, bool interactable, UnityEngine.Events.UnityAction onClick)
    {
        GameObject go = Panel(parent, name, aMin, aMax, pivot, pos, size, bg);
        go.GetComponent<Image>().raycastTarget = true;
        AddOutline(go, new Color(0.20f, 0.14f, 0.08f, 1f), 2f);
        var btn = go.AddComponent<Button>();
        btn.interactable = interactable;
        if (onClick != null) btn.onClick.AddListener(onClick);
        var t = Text(go.transform, "Lbl", label, 17, Color.white, Vector2.zero, size, TextAlignmentOptions.Center);
        Stretch(t.rectTransform, new Vector2(6f, 0f), new Vector2(-6f, 0f));
        t.fontStyle = FontStyles.Bold;
        t.enableAutoSizing = true;
        t.fontSizeMin = 12f;
        t.fontSizeMax = 18f;
        return go;
    }

    /// <summary>Thanh tiến độ ngang (nền tối + fill). Trả về RectTransform của fill (scale X = tiến độ).</summary>
    public static RectTransform ProgressBar(Transform parent, string name, Vector2 pos, Vector2 size, float progress01, Color fillCol)
    {
        GameObject bg = Panel(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), pos, size, new Color(0.30f, 0.22f, 0.13f, 0.85f));
        GameObject fill = Panel(bg.transform, "Fill", Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, Vector2.zero, fillCol);
        var fRt = fill.GetComponent<RectTransform>();
        fRt.anchorMin = new Vector2(0f, 0f);
        fRt.anchorMax = new Vector2(Mathf.Clamp01(progress01), 1f);
        fRt.offsetMin = new Vector2(2f, 2f);
        fRt.offsetMax = new Vector2(-2f, -2f);
        return fRt;
    }

    public static void SetProgress(RectTransform fillRt, float progress01)
    {
        if (fillRt == null) return;
        fillRt.anchorMax = new Vector2(Mathf.Clamp01(progress01), 1f);
    }
}
