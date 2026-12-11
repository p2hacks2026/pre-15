using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>結果を表示する。操作権限と再開は通信管理に任せる。</summary>
public class ResultScreen : MonoBehaviour
{
    [SerializeField] private GameObject _panel;
    [SerializeField] private Text _resultText;
    [SerializeField] private TMP_Text _styledResultText;
    [SerializeField] private Button _restartButton;
    [SerializeField] private Button _titleButton;

    [SerializeField] private GameObject _onlineControls;
    [SerializeField] private Button _leaveButton;
    [SerializeField] private TMP_Text _statusText;

    [SerializeField] private Image _resultAccent;
    [SerializeField] private Image _resultIcon;
    [SerializeField] private Sprite _successSprite;
    [SerializeField] private Sprite _failureSprite;
    private OnlineRoomUI _online;

    private void Start()
    {
        SetPanelActive(false);
        _online = FindAnyObjectByType<OnlineRoomUI>();
        if (_onlineControls != null) _onlineControls.SetActive(_online != null);
        if (_online == null)
        {
            Debug.LogWarning("[結果画面] シーンに OnlineRoomUI がありません。", this);
            return;
        }

        if (_restartButton != null) _restartButton.onClick.AddListener(HandleRestart);
        if (_titleButton != null) _titleButton.onClick.AddListener(HandleReturnToTitle);
        if (_leaveButton != null) _leaveButton.onClick.AddListener(HandleLeave);
    }

    private void OnDestroy()
    {
        if (_restartButton != null) _restartButton.onClick.RemoveListener(HandleRestart);
        if (_titleButton != null) _titleButton.onClick.RemoveListener(HandleReturnToTitle);
        if (_leaveButton != null) _leaveButton.onClick.RemoveListener(HandleLeave);
    }

    public void RefreshOnline(bool isVisible, GameState state, bool isHost,
        bool canRestart, bool canLeave, string status)
    {
        SetPanelActive(isVisible);
        if (!isVisible) return;

        SetResult(state);
        if (_restartButton != null)
        {
            _restartButton.gameObject.SetActive(isHost);
            _restartButton.interactable = canRestart;
        }
        if (_titleButton != null)
        {
            _titleButton.gameObject.SetActive(isHost);
            _titleButton.interactable = canRestart;
        }
        if (_leaveButton != null) _leaveButton.interactable = canLeave;
        if (_statusText != null)
        {
            var details = new System.Collections.Generic.List<string>();
            foreach (var line in (status ?? "").Split('\n'))
                if (line != "成功" && line != "失敗" && line != "ホストとして接続済み" &&
                    line != "待機中" && line != "開始済み" && line.Length > 0) details.Add(line);
            _statusText.text = (isHost ? "" : "ホストの操作を待っています。\n") + string.Join("\n", details);
        }
    }

    private void HandleRestart()
    {
        if (_online != null) _online.RestartGame();
    }

    private void HandleReturnToTitle()
    {
        if (_online != null) _ = _online.ReturnToTitleAsync();
    }

    private void HandleLeave()
    {
        if (_online != null) _ = _online.LeaveRoomAsync();
    }

    private void SetResult(GameState state)
    {
        bool cleared = state == GameState.Cleared;
        Color accent = cleared ? new Color(0.45f, 0.95f, 0.92f) : new Color(1f, 0.37f, 0.43f);
        if (_resultAccent != null) _resultAccent.color = new Color(accent.r, accent.g, accent.b, 0.88f);
        if (_resultIcon != null)
        {
            _resultIcon.sprite = cleared ? _successSprite : _failureSprite;
            _resultIcon.color = accent;
        }
        if (_resultText != null) _resultText.text = cleared ? "成功" : "失敗";
        if (_styledResultText != null)
        {
            _styledResultText.text = cleared ? "脱出成功" : "脱出失敗";
            _styledResultText.color = cleared ? new Color(0.45f, 0.95f, 0.92f) : new Color(1f, 0.37f, 0.43f);
        }
    }

    private void SetPanelActive(bool isActive)
    {
        if (_panel != null && _panel.activeSelf != isActive) _panel.SetActive(isActive);
    }
}
