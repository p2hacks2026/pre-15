using TMPro;
using UnityEngine;

/// <summary>
/// 納品数の表示（ビュー）。DeliveryCounter の値を読み、納品数が増えた知らせを受けて文字を更新するだけ。
/// </summary>
public class DeliveryCountView : MonoBehaviour
{
    [Tooltip("表示する納品数（空ならシーンから探す）")]
    [SerializeField] private DeliveryCounter _deliveryCounter;

    [Tooltip("納品数を出す文字")]
    [SerializeField] private TMP_Text _countText;

    [Tooltip("表示の形（{0} に納品数が入る）")]
    [SerializeField] private string _format = "納品 {0}";

    private void Start()
    {
        if (_deliveryCounter == null)
        {
            _deliveryCounter = FindAnyObjectByType<DeliveryCounter>();
        }

        if (_deliveryCounter == null)
        {
            Debug.LogWarning("[HUD] シーンに DeliveryCounter がありません。", this);
            return;
        }

        Show(_deliveryCounter.Count);
        _deliveryCounter.CountChanged += Show;
    }

    private void OnDestroy()
    {
        if (_deliveryCounter != null)
        {
            _deliveryCounter.CountChanged -= Show;
        }
    }

    /// <summary>
    /// 納品数を表示する。
    /// </summary>
    private void Show(int count)
    {
        if (_countText != null)
        {
            _countText.text = string.Format(_format, count);
        }
    }
}
