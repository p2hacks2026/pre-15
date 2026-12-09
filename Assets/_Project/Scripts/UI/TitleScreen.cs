using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// タイトル画面（ビュー）。開始前だけ表示し、「スタート」ボタンで GameFlow に開始を頼むだけ。
/// 判定・データの変更はしない。
/// </summary>
public class TitleScreen : MonoBehaviour
{
    [Tooltip("ゲームの流れ（空ならシーンから探す）")]
    [SerializeField] private GameFlow _gameFlow;

    [Tooltip("タイトルの表示一式")]
    [SerializeField] private GameObject _panel;

    [Tooltip("「スタート」ボタン")]
    [SerializeField] private Button _startButton;

    private void Start()
    {
        if (_gameFlow == null)
        {
            _gameFlow = FindAnyObjectByType<GameFlow>();
        }

        if (_gameFlow == null)
        {
            Debug.LogWarning("[タイトル画面] シーンに GameFlow がありません。", this);
            SetPanelActive(false);
            return;
        }

        SetPanelActive(_gameFlow.CurrentState == GameState.BeforeStart);
        _gameFlow.Started += HandleStarted;

        if (_startButton != null)
        {
            _startButton.onClick.AddListener(_gameFlow.StartGame);
        }
    }

    private void OnDestroy()
    {
        if (_gameFlow != null)
        {
            _gameFlow.Started -= HandleStarted;

            if (_startButton != null)
            {
                _startButton.onClick.RemoveListener(_gameFlow.StartGame);
            }
        }
    }

    private void HandleStarted()
    {
        SetPanelActive(false);
    }

    private void SetPanelActive(bool isActive)
    {
        if (_panel != null)
        {
            _panel.SetActive(isActive);
        }
    }
}
