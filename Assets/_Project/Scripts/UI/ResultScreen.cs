using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 結果画面（ビュー）。ゲームの流れの終了の知らせを受けて、結果と納品数を表示するだけ。
/// 判定・入力・データの変更はしない。
/// </summary>
public class ResultScreen : MonoBehaviour
{
    [Tooltip("ゲームの流れ（空ならシーンから探す）")]
    [SerializeField] private GameFlow _gameFlow;

    [Tooltip("結果の表示一式（最初は非表示にする）")]
    [SerializeField] private GameObject _panel;

    [Tooltip("「成功」「失敗」を出す文字")]
    [SerializeField] private Text _resultText;

    [Tooltip("納品数を出す文字")]
    [SerializeField] private Text _countText;

    private void Start()
    {
        if (_panel != null)
        {
            _panel.SetActive(false);
        }

        if (_gameFlow == null)
        {
            _gameFlow = FindAnyObjectByType<GameFlow>();
        }

        if (_gameFlow == null)
        {
            Debug.LogWarning("[結果画面] シーンに GameFlow がありません。", this);
            return;
        }

        _gameFlow.Finished += HandleFinished;
    }

    private void OnDestroy()
    {
        if (_gameFlow != null)
        {
            _gameFlow.Finished -= HandleFinished;
        }
    }

    private void HandleFinished(GameState result)
    {
        if (_resultText != null)
        {
            _resultText.text = result == GameState.Cleared ? "成功" : "失敗";
        }

        if (_countText != null)
        {
            _countText.text = $"納品 {_gameFlow.DeliveredCount} / {_gameFlow.TargetDeliveryCount}";
        }

        if (_panel != null)
        {
            _panel.SetActive(true);
        }
    }
}
