using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 能力の表示（ビュー）。AbilityActivator の発動の知らせを受けて、認識した言葉とパッションゲージを表示するだけ。
/// 不発は表示しない。
/// </summary>
public class AbilityView : MonoBehaviour
{
    [Tooltip("能力の仕組み（空ならシーンから探す）")]
    [SerializeField] private AbilityActivator _abilityActivator;

    [Header("認識した言葉")]
    [Tooltip("言葉を出す文字")]
    [SerializeField] private TMP_Text _keywordText;

    [Tooltip("言葉を出しておく秒数")]
    [SerializeField, Min(0.1f)] private float _keywordDisplaySeconds = 2f;

    [Header("パッションゲージ")]
    [Tooltip("ゲージの中身（Image Type は Filled・Horizontal）")]
    [SerializeField] private Image _passionFillImage;

    [Tooltip("「パッション 80%」を出す文字")]
    [SerializeField] private TMP_Text _passionText;

    // 言葉を隠すまでの残り秒
    private float _keywordRemainingSeconds;

    private void Start()
    {
        SetKeywordVisible(false);

        if (_abilityActivator == null)
        {
            _abilityActivator = FindAnyObjectByType<AbilityActivator>();
        }

        if (_abilityActivator == null)
        {
            ShowPassion(0f);
            Debug.LogWarning("[HUD] シーンに AbilityActivator がありません。", this);
            return;
        }

        ShowPassion(_abilityActivator.HasActivated ? _abilityActivator.LastActivation.Passion : 0f);
        _abilityActivator.Activated += OnActivated;
    }

    private void OnDestroy()
    {
        if (_abilityActivator != null)
        {
            _abilityActivator.Activated -= OnActivated;
        }
    }

    private void Update()
    {
        if (_keywordRemainingSeconds <= 0f)
        {
            return;
        }

        _keywordRemainingSeconds -= Time.deltaTime;
        if (_keywordRemainingSeconds <= 0f)
        {
            SetKeywordVisible(false);
        }
    }

    private void OnActivated(AbilityActivation activation)
    {
        ShowKeyword(activation.Keyword);
        ShowPassion(activation.Passion);
    }

    /// <summary>
    /// 言葉を表示し、出しておく秒数を数え直す。末尾に「！」がなければ付ける。
    /// </summary>
    private void ShowKeyword(string keyword)
    {
        if (_keywordText == null)
        {
            return;
        }

        string text = keyword ?? string.Empty;
        if (!text.EndsWith("！") && !text.EndsWith("!"))
        {
            text += "！";
        }

        _keywordText.text = text;
        SetKeywordVisible(true);
        _keywordRemainingSeconds = _keywordDisplaySeconds;
    }

    /// <summary>
    /// パッション（0〜1）をゲージの長さと%で表示する。
    /// </summary>
    private void ShowPassion(float passion)
    {
        float clampedPassion = Mathf.Clamp01(passion);

        if (_passionFillImage != null)
        {
            _passionFillImage.fillAmount = clampedPassion;
        }

        if (_passionText != null)
        {
            _passionText.text = $"パッション {Mathf.RoundToInt(clampedPassion * 100f)}%";
        }
    }

    private void SetKeywordVisible(bool isVisible)
    {
        if (_keywordText != null)
        {
            _keywordText.gameObject.SetActive(isVisible);
        }
    }
}
