using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 体力の表示（ビュー）。PlayerHealth の値を読み、体力が変わった知らせを受けてバーと数値を更新するだけ。
/// </summary>
public class HealthView : MonoBehaviour
{
    [Tooltip("表示するプレイヤーの体力（空ならシーンから探す）")]
    [SerializeField] private PlayerHealth _playerHealth;

    [Tooltip("体力バーの中身（Image Type は Filled・Horizontal）")]
    [SerializeField] private Image _fillImage;

    [Tooltip("「80 / 100」を出す文字")]
    [SerializeField] private TMP_Text _valueText;

    private void Start()
    {
        if (_playerHealth == null)
        {
            _playerHealth = FindAnyObjectByType<PlayerHealth>();
        }

        if (_playerHealth == null)
        {
            Debug.LogWarning("[HUD] シーンに PlayerHealth がありません。", this);
            return;
        }

        // 体力は開始時に知らせを出さないので、今の値をここで表示する
        Show(_playerHealth.CurrentHp, _playerHealth.MaxHp);
        _playerHealth.HpChanged += Show;
    }

    private void OnDestroy()
    {
        if (_playerHealth != null)
        {
            _playerHealth.HpChanged -= Show;
        }
    }

    /// <summary>
    /// 体力をバーと数値で表示する。
    /// </summary>
    private void Show(int currentHp, int maxHp)
    {
        if (_fillImage != null)
        {
            _fillImage.fillAmount = maxHp > 0 ? (float)currentHp / maxHp : 0f;
        }

        if (_valueText != null)
        {
            _valueText.text = $"{currentHp} / {maxHp}";
        }
    }
}
