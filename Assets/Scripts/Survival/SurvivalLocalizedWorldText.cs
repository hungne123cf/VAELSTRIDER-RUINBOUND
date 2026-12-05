using UnityEngine;
using TMPro;

/// <summary>
/// Tự động cập nhật chữ song ngữ VI / EN cho nhãn TextMeshPro trong thế giới 2D
/// (ví dụ nhãn "LỐI RA" / "EXIT" ngay khung cửa hang) khi người chơi đổi ngôn ngữ trong Settings.
/// </summary>
[RequireComponent(typeof(TMP_Text))]
public class SurvivalLocalizedWorldText : MonoBehaviour
{
    [SerializeField] private string textVi = "LỐI RA";
    [SerializeField] private string textEn = "EXIT";

    private TMP_Text label;

    private void Awake()
    {
        label = GetComponent<TMP_Text>();
    }

    private void OnEnable()
    {
        LocalizationManager.OnLanguageChanged += RefreshText;
        RefreshText();
    }

    private void OnDisable()
    {
        LocalizationManager.OnLanguageChanged -= RefreshText;
    }

    public void RefreshText()
    {
        if (label == null) label = GetComponent<TMP_Text>();
        if (label != null)
        {
            label.text = LocalizationManager.T(textVi, textEn);
        }
    }
}
