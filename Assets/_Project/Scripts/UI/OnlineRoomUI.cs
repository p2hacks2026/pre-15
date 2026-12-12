using System;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>既存の通信処理と各画面を接続する。勝敗・参加者・開始条件は通信側が決める。</summary>
[DisallowMultipleComponent]
public sealed class OnlineRoomUI : MonoBehaviour
{
    [SerializeField] private RelaySessionController _session;
    [SerializeField] private RunnerNetworkSync _network;
    [SerializeField] private RunnerGameSync _game;
    [SerializeField] private TitleScreen _title;
    [SerializeField] private RoomWaitingScreen _waiting;
    [SerializeField] private ResultScreen _result;
    [SerializeField] private SettingsScreen _settings;
    [SerializeField] private GameEndPresentation _endPresentation;

    private bool IsResultOperationAllowed => _endPresentation == null ||
        !_endPresentation.isActiveAndEnabled || _endPresentation.IsCompleted;

    private bool _isConfigured;
    private bool _isOperationRunning;
    private string _operationError = string.Empty;

    private bool IsBusy => _isOperationRunning || _session.IsBusy ||
        _network.IsStarting || _network.IsEnding;
    private bool HasSession =>
#if UNITY_EDITOR
        _network.IsSoloMode ? _network.IsConnected :
#endif
        _session.HasSession;
    private bool HasRoom => HasSession || _network.IsConnected;
    private bool HasLiveRoom => HasSession && _network.IsConnected && !_network.IsEnding;
    private bool CanEnter => _isConfigured &&
#if UNITY_EDITOR
        !_network.IsSoloMode &&
#endif
        !HasRoom && !IsBusy && !_settings.IsOpen;
    private bool CanLeave => _isConfigured && HasSession && !IsBusy;
    public bool CanLeaveDuringGame => CanLeave && HasLiveRoom && _network.CanAcceptVoiceInput;

    private void Awake()
    {
        _isConfigured = _session != null && _network != null && _game != null &&
            _title != null && _waiting != null && _result != null && _settings != null;
        if (!_isConfigured)
            Debug.LogError("[オンラインUI] 通信と画面の参照を設定してください。", this);
    }

    private void LateUpdate()
    {
        if (_isConfigured) RefreshScreens();
    }

    public Task CreateRoomAsync() =>
        CanEnter ? RunOperationAsync(_session.CreateRoomAsync) : Task.CompletedTask;

    public Task JoinRoomAsync(string joinCode) =>
        CanEnter ? RunOperationAsync(() => _session.JoinRoomAsync(joinCode)) : Task.CompletedTask;

    public Task LeaveRoomAsync()
    {
        if (!CanLeave) return Task.CompletedTask;
#if UNITY_EDITOR
        if (_network.IsSoloMode)
        {
            _network.TryCloseSoloRoom();
            return Task.CompletedTask;
        }
#endif
        return RunOperationAsync(_session.LeaveRoomAsync);
    }

    public Task RegisterPlayerNameAsync(string name) =>
        !_isConfigured || IsBusy || !HasLiveRoom ? Task.CompletedTask : _network.TryRegisterLocalNameAsync(name);

    public void RefreshPlayerName()
    {
        _waiting.RefreshPlayerName(_network.LocalClientId, _network.JoinedMembers,
            !IsBusy && _network.CanEditPlayerName, _network.PlayerNameError);
    }

    public bool TryUpdateRunMotion(int index) =>
        _isConfigured && !IsBusy && HasLiveRoom && _network.TrySetLocalRunMotion(index);

    public void RefreshRunMotion()
    {
        _waiting.RefreshRunMotion(_network.LocalRunMotion,
            HasLiveRoom && !IsBusy && _network.CanEditRunMotion);
    }

    public bool TryUpdateRuleSettings(GameRuleSettings settings) =>
        _isConfigured && !IsBusy && HasLiveRoom && _network.TryUpdateRuleSettings(settings);

    public void RefreshRuleSettings()
    {
        _waiting.RefreshRuleSettings(_network.RuleSettings,
            HasLiveRoom && !IsBusy && _network.CanEditRuleSettings);
    }

    public Task StartGameAsync()
    {
        if (!_isConfigured || IsBusy || !HasLiveRoom || !_network.CanStart)
            return Task.CompletedTask;
        return RunOperationAsync(async () =>
        {
            if (!await _network.TryStartAsync() && this != null)
                _operationError = "開始できませんでした。人数と同期状態を確認してください。";
        });
    }

    public void RestartGame()
    {
        if (!_isConfigured || IsBusy || !HasLiveRoom || !_network.CanRestart ||
            !IsResultOperationAllowed) return;
        _ = RunOperationAsync(() =>
        {
            if (!_game.TryRestart())
                _operationError = "リスタートできませんでした。";
            return Task.CompletedTask;
        });
    }

    public Task ReturnToTitleAsync()
    {
        if (!_isConfigured || IsBusy || !HasLiveRoom || !_network.CanRestart ||
            !IsResultOperationAllowed) return Task.CompletedTask;
        return RunOperationAsync(async () =>
        {
            if (!await _game.TryReturnToTitleAsync() && this != null)
                _operationError = "待機画面に戻れませんでした。もう一度お試しください。";
        });
    }

    public void OpenSettings()
    {
        if (!CanEnter) return;
        _settings.Open();
        RefreshScreens();
    }

    private async Task RunOperationAsync(Func<Task> operation)
    {
        if (!_isConfigured || IsBusy) return;
        _isOperationRunning = true;
        _operationError = string.Empty;
        try
        {
            RefreshScreens();
            await operation();
        }
        catch (Exception exception)
        {
            if (this != null)
            {
                _operationError = "操作に失敗しました。もう一度お試しください。";
                Debug.LogWarning("[オンラインUI] " + exception.Message, this);
            }
        }
        finally
        {
            if (this != null)
            {
                _isOperationRunning = false;
                RefreshScreens();
            }
        }
    }

    private void RefreshScreens()
    {
#if UNITY_EDITOR
        if (_network.IsSoloMode)
        {
            RefreshSoloScreens();
            return;
        }
#endif
        bool hasRoom = HasRoom;
        bool hasLiveRoom = HasLiveRoom;
        // 発話待機もゲーム画面として扱い、ロビーを閉じる。
        bool isPlaying = hasLiveRoom && (_game.State == RunnerGameSync.Phase.Playing ||
            _game.State == RunnerGameSync.Phase.AwaitingVoice);
        bool isFinished = hasLiveRoom && _game.IsFinished;
        bool isWaiting = hasRoom && !isPlaying && !isFinished;

        // 接続と設定を同時に操作させない。設定を閉じれば未接続タイトルに戻る。
        if (hasRoom && _settings.IsOpen) _settings.Close();

        string status = _session.StatusMessage;
        if (hasRoom) status += "\n" + _network.StatusMessage;
        if (!string.IsNullOrEmpty(_operationError)) status += "\n" + _operationError;

        _title.RefreshOnline(!hasRoom && !_settings.IsOpen, CanEnter, status);
        _waiting.SetVisible(isWaiting);
        if (isWaiting)
        {
            var members = hasLiveRoom
                ? _network.JoinedMembers
                : Array.Empty<RunnerSyncSnapshot.Member>();
            _waiting.Refresh(_session.RoomCode, _session.MaxPlayers, members,
                _network.LocalClientId, hasLiveRoom && _network.IsHost,
                !IsBusy && hasLiveRoom && _network.CanStart, CanLeave, status);
            RefreshPlayerName();
            RefreshRuleSettings();
            RefreshRunMotion();
        }

        RefreshEndResult(hasLiveRoom, isFinished, hasLiveRoom && _network.IsHost, status);
        RefreshAudio(hasRoom, hasLiveRoom);
    }
    private void RefreshEndResult(bool isActive, bool isFinished, bool isHost, string status)
    {
        bool hasPresentation = _endPresentation != null && _endPresentation.isActiveAndEnabled;
        if (hasPresentation) _endPresentation.Refresh(isActive, _game.RoundId, _game.State);
        bool showResult = isActive && isFinished &&
            (!hasPresentation || _endPresentation.IsResultVisible);
        bool canInteract = !hasPresentation || _endPresentation.IsCompleted;
        // 表示するフレームの前に透明度を設定し、リザルトの一瞬の表示を防ぐ。
        if (hasPresentation && showResult)
            _result.SetPresentation(_endPresentation.PanelAlpha, _endPresentation.PanelScale, canInteract);
        _result.RefreshOnline(showResult,
            _game.State == RunnerGameSync.Phase.Cleared ? GameState.Cleared : GameState.Failed,
            isHost, canInteract && !IsBusy && _network.CanRestart, canInteract && CanLeave, status);
    }

    private void RefreshAudio(bool hasRoom, bool hasLiveRoom)
    {
        GameAudioDirector audio = GameAudioDirector.Current;
        if (audio == null) return;
        audio.SetRound(hasLiveRoom ? _game.RoundId : 0UL);
        var phase = !hasRoom ? GameAudioDirector.AudioPhase.Title : GameAudioDirector.AudioPhase.Lobby;
        if (hasLiveRoom)
        {
            bool showResult = _endPresentation == null || !_endPresentation.isActiveAndEnabled || _endPresentation.IsResultVisible;
            phase = _game.State switch
            {
                RunnerGameSync.Phase.AwaitingVoice => GameAudioDirector.AudioPhase.AwaitingVoice,
                RunnerGameSync.Phase.Playing => GameAudioDirector.AudioPhase.Playing,
                RunnerGameSync.Phase.Cleared => showResult ? GameAudioDirector.AudioPhase.Cleared : GameAudioDirector.AudioPhase.Ending,
                RunnerGameSync.Phase.Failed => showResult ? GameAudioDirector.AudioPhase.Failed : GameAudioDirector.AudioPhase.Ending,
                _ => GameAudioDirector.AudioPhase.Lobby
            };
        }
        audio.SetPhase(phase);
    }

    private void OnDisable()
    {
        if (_endPresentation != null) _endPresentation.ResetPresentation();
    }

#if UNITY_EDITOR
    // ソロのロビーと結果表示にも既存の画面を使う。タイトルからRelayへ接続させない。
    private void RefreshSoloScreens()
    {
        bool isWaiting = _network.IsConnected && !_network.IsStarted;
        bool isFinished = _network.IsConnected && _game.IsFinished;
        string status = "ソロ検証（通信なし）\n" + _network.StatusMessage;
        if (!string.IsNullOrEmpty(_operationError)) status += "\n" + _operationError;
        if (_settings.IsOpen) _settings.Close();
        // ソロ退出後もタイトルへ戻す。オンライン接続はソロ設定中は無効のまま。
        _title.RefreshOnline(!_network.IsConnected, false, status);
        _waiting.SetVisible(isWaiting);
        if (isWaiting)
        {
            _waiting.Refresh("SOLO", _network.PlayerCount, _network.JoinedMembers,
                _network.LocalClientId, true, !IsBusy && _network.CanStart, CanLeave, status);
            RefreshPlayerName();
            RefreshRuleSettings();
            RefreshRunMotion();
        }
        RefreshEndResult(_network.IsConnected && !_network.IsEnding, isFinished, true, status);
        RefreshAudio(_network.IsConnected, _network.IsConnected && !_network.IsEnding);
    }
#endif
}
