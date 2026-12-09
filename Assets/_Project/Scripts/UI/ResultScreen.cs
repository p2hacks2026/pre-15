using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 結果画面（ビュー）。ゲームの流れの終了の知らせを受けて、結果を表示する。
/// ボタンは GameFlow に頼むだけで、判定・データの変更はしない。
/// </summary>
public class ResultScreen : MonoBehaviour
{
    [Tooltip("ゲームの流れ（空ならシーンから探す）")]
    [SerializeField] private GameFlow _gameFlow;

    [Tooltip("結果の表示一式（最初は非表示にする）")]
    [SerializeField] private GameObject _panel;

    [Tooltip("「成功」「失敗」を出す文字")]
    [SerializeField] private Text _resultText;

    [Tooltip("「リスタート」ボタン（タイトルを出さずに始め直す）")]
    [SerializeField] private Button _restartButton;

    [Tooltip("「タイトルへ」ボタン")]
    [SerializeField] private Button _titleButton;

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

        // ボタンは GameFlow に頼むだけで、判定はしない
        if (_restartButton != null)
        {
            _restartButton.onClick.AddListener(_gameFlow.Restart);
        }

        if (_titleButton != null)
        {
            _titleButton.onClick.AddListener(_gameFlow.ReturnToTitle);
        }
    }

    private void OnDestroy()
    {
        if (_gameFlow != null)
        {
            _gameFlow.Finished -= HandleFinished;

            if (_restartButton != null)
            {
                _restartButton.onClick.RemoveListener(_gameFlow.Restart);
            }

            if (_titleButton != null)
            {
                _titleButton.onClick.RemoveListener(_gameFlow.ReturnToTitle);
            }
        }
    }

    private void HandleFinished(GameState result)
    {
        if (_resultText != null)
        {
            _resultText.text = result == GameState.Cleared ? "成功" : "失敗";
        }

        if (_panel != null)
        {
            _panel.SetActive(true);
        }
    }
}
