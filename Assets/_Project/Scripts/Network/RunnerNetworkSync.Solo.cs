#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>Editor内で疑似参加者を扱う。Relay・NGOの接続自体は開始しない。</summary>
public sealed partial class RunnerNetworkSync
{
    [Header("ソロ検証（Editorのみ）")]
    [SerializeField] private bool _soloMode;

    private ulong _soloSpeakerId;
    private bool _soloMicrophone;
    private bool _soloPaused;
    private float _soloPreviousTimeScale = 1f;

    // NGOのNetworkManagerは起動時にDontDestroyOnLoadへ移る。
    // 元のゲームシーンに残る列を基準に、ソロモードの有効範囲を判定する。
    public bool IsSoloMode => _soloMode && _train != null &&
        _train.gameObject.scene.path.StartsWith("Assets/_Sandbox/", StringComparison.Ordinal);

    /// <summary>指定シーンの列を管理するソロ検証用インスタンスか。</summary>
    public bool IsSoloScene(Scene scene) => IsSoloMode && _train.gameObject.scene == scene;
    public bool SoloMicrophoneEnabled => _soloMicrophone;
    public bool SoloRecognizerReady => _voiceSync != null && _voiceSync.IsRecognizerReady;
    public bool IsSoloPaused => _soloPaused;
    public IReadOnlyList<(int id, float trackPosition, bool resolved)> SoloGimmicks =>
        IsSoloMode && _voiceSync != null ? _voiceSync.GetDebugGimmicks() :
        Array.Empty<(int, float, bool)>();

    /// <summary>疑似参加者を生成し、本番と同じ色・名前・列の設定を使う。</summary>
    public bool TryCreateSoloRoom(int playerCount)
    {
        if (!Application.isPlaying || !IsSoloMode || !_isConfigured ||
            _voiceSync == null || _gameSync == null || _hasConnection || _isStarting ||
            _networkManager.IsListening || _networkManager.ShutdownInProgress ||
            playerCount < MinPlayers || playerCount > _session.MaxPlayers) return false;

        _soloSpeakerId = NetworkManager.ServerClientId;
        _hasConnection = true;
        _train.ConfigureNetworkHost(this);
        for (int i = 0; i < playerCount; i++)
        {
            ulong id = NetworkManager.ServerClientId + (ulong)i;
            CreateMember(id);
            if (!_members.ContainsKey(id))
            {
                ResetState();
                StatusMessage = "疑似参加者を生成できませんでした。";
                return false;
            }
            _readyClients.Add(id);
        }
        ApplyHostRoster();
        _hasPendingSnapshot = true;
        StatusMessage = "ソロ待機中";
        UpdateSoloSnapshot();
        return true;
    }

    public bool TryCloseSoloRoom()
    {
        if (!IsSoloMode || !_hasConnection || _isStarting) return false;
        ResetState();
        StatusMessage = "ソロ未開始";
        return true;
    }

    /// <summary>本番ホストと同じ判定を動かし、スナップショットはローカルにだけ保持する。</summary>
    private void TickSolo()
    {
        if (!_isConfigured || !_hasConnection || _isEnding) return;
        CheckSoloPauseKey();
        if (IsPlaying)
        {
            _voiceSync.TickHost(_voiceSync.LeaderTrackPosition);
            _gameSync.TickHost();
        }
        if (_hasPendingSnapshot || Time.unscaledTime >= _nextSendTime) UpdateSoloSnapshot();
        _voiceSync.UpdateListening(IsPlaying && _soloMicrophone);
    }

    private void UpdateSoloSnapshot()
    {
        _lastSnapshot = BuildSnapshot();
        _hasPendingSnapshot = false;
        _nextSendTime = Time.unscaledTime + SendInterval;
    }

    /// <summary>抽選結果はすでに用意されているため、実マイクを使うときだけ準備を待つ。</summary>
    private async Task<(bool ok, string error)> PrepareSoloPlacementAsync(int generation)
    {
        if (_soloMicrophone && _voiceSync.WaitsForRecognizer)
        {
            _voiceSync.WarmUpRecognizer();
            float deadline = Time.unscaledTime + PlacementTimeout;
            while (!_voiceSync.IsRecognizerReady)
            {
                if (this == null || generation != _roomGeneration || !IsHost || _isEnding)
                    return (false, "中断しました");
                if (Time.unscaledTime > deadline)
                {
                    FailPlacement();
                    return (false, "音声認識の準備が完了しませんでした。擬似発話のみでも検証できます。");
                }
                await Task.Yield();
            }
        }
        _awaitingPlacementRound = 0;
        return (true, null);
    }

    private async Task<bool> TryStartSoloAsync()
    {
        int generation = _roomGeneration;
        _isStarting = true;
        StatusMessage = "ソロ開始準備中…";
        try
        {
            if (HasPlacement)
            {
                (bool ok, string error) = await PreparePlacementAsync(RoundId, generation);
                if (this == null || generation != _roomGeneration || !IsHost) return false;
                if (!ok)
                {
                    FailPlacement();
                    StatusMessage = error;
                    return false;
                }
                _voiceSync.ApplyPlan(_pendingPlan);
                _pendingPlan = null;
            }
            BeginHostRound();
            return true;
        }
        finally
        {
            if (this != null && generation == _roomGeneration) _isStarting = false;
        }
    }

    /// <summary>選んだ疑似参加者を発話元にし、頭上の自分マークも切り替える。</summary>
    public bool TrySelectSoloSpeaker(ulong clientId)
    {
        if (!IsSoloMode || !_hasConnection || _isStarting ||
            !TryGetMember(clientId, out RunnerMember selected)) return false;
        foreach (var pair in _localMembers)
        {
            if (pair.Value == null) continue;
            LocalPlayerMarker marker = pair.Value.GetComponentInChildren<LocalPlayerMarker>(true);
            if (marker != null) marker.gameObject.SetActive(pair.Key == clientId);
        }
        LocalPlayerMarker.Attach(selected).gameObject.SetActive(true);
        _soloSpeakerId = clientId;
        return true;
    }

    /// <summary>検証用の先頭交代。発話者は変えず、通常と同じ列の交代処理を使う。</summary>
    public bool TrySetSoloLeader(ulong clientId)
    {
        if (!IsSoloMode || !IsHost || !IsPlaying || _isStarting ||
            !_members.TryGetValue(clientId, out RunnerSyncSnapshot.Member member))
            return false;
        return _leaderSwitch.TrySwitchTo(member.CallWord.ToString());
    }

    public bool IsSoloLeader(ulong clientId) =>
        IsSoloMode && TryGetMember(clientId, out RunnerMember member) &&
        _leaderSwitch != null && _leaderSwitch.Leader == member;

    /// <summary>実マイクと同じ発話番号・ホスト判定の入口を使う。</summary>
    public bool TrySubmitSoloUtterance(string word, float passion = 1f) =>
        IsSoloMode && _hasConnection && IsPlaying && !_isStarting &&
        _voiceSync.SubmitLocalUtterance(word, passion);

    public void SetSoloMicrophone(bool enabled)
    {
        if (!IsSoloMode || _isStarting) return;
        _soloMicrophone = enabled;
        if (_voiceSync == null) return;
        if (!enabled) _voiceSync.CancelWarmUp();
        _voiceSync.UpdateListening(IsPlaying && enabled);
    }

    /// <summary>一時停止と再開を切り替える。開始準備中・終了後は操作しない。</summary>
    public bool TryToggleSoloPause()
    {
        if (!IsSoloMode || !IsHost || !IsPlaying || _isStarting) return false;
        SetSoloPaused(!_soloPaused);
        return true;
    }

    // GameビューではInput System、操作ウィンドウにフォーカスがある場合はそちらのGUIイベントで扱う。
    // 同じキー入力で二重に切り替えない。Time.timeScaleが0でもLateUpdateは動く。
    private void CheckSoloPauseKey()
    {
        var focusedWindow = UnityEditor.EditorWindow.focusedWindow;
        if (focusedWindow != null && focusedWindow.GetType().Name == "SoloPlayTestWindow") return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.f8Key.wasPressedThisFrame &&
            !keyboard.shiftKey.isPressed && !keyboard.ctrlKey.isPressed &&
            !keyboard.altKey.isPressed && !keyboard.leftMetaKey.isPressed && !keyboard.rightMetaKey.isPressed)
            TryToggleSoloPause();
    }

    /// <summary>列・敵・時間依存の演出を止める。Editorの操作と擬似発話は受け付ける。</summary>
    public void SetSoloPaused(bool paused)
    {
        if (!IsSoloMode) return;
        if (!paused)
        {
            RestoreSoloTimeScale();
            return;
        }
        if (!IsPlaying || _soloPaused) return;
        _soloPreviousTimeScale = Time.timeScale;
        _soloPaused = true;
        Time.timeScale = 0f;
    }

    private void RestoreSoloTimeScale()
    {
        if (!_soloPaused) return;
        Time.timeScale = _soloPreviousTimeScale;
        _soloPaused = false;
    }

    /// <summary>プレイ途中・結果画面のどちらからも本番のラウンド初期化を使う。</summary>
    public async Task<bool> TryRestartSoloAsync()
    {
        if (!IsSoloMode || !IsHost || !_isStarted || _isStarting || _isEnding ||
            _gameSync == null || RoundId == ulong.MaxValue || !CanStartCore()) return false;

        int generation = _roomGeneration;
        bool wasPaused = _soloPaused;
        bool succeeded = false;
        SetSoloPaused(true);
        _isStarting = true;
        StatusMessage = "ソロ再開始準備中…";
        try
        {
            if (HasPlacement)
            {
                (bool ok, string error) = await PreparePlacementAsync(RoundId + 1, generation);
                if (this == null || generation != _roomGeneration || !IsHost || _isEnding) return false;
                if (!ok)
                {
                    FailPlacement();
                    StatusMessage = error;
                    return false;
                }
            }
            ResetHostRound(true);
            succeeded = true;
            return true;
        }
        finally
        {
            if (this != null && generation == _roomGeneration)
            {
                _isStarting = false;
                if (succeeded || !wasPaused) RestoreSoloTimeScale();
            }
        }
    }

    /// <summary>未突破の指定ギミックの停止位置に移動し、一時停止して観察できるようにする。</summary>
    public bool TryJumpToGimmick(int gimmickId)
    {
        if (!IsSoloMode || !IsPlaying || _isStarting ||
            !_voiceSync.TrySkipToGimmick(gimmickId, out float distance)) return false;
        SetSoloPaused(true);
        _hasPendingSnapshot = true;
        StatusMessage = $"ギミック {gimmickId} へ移動: {distance:F1}m";
        return true;
    }

    private void ClearSoloState()
    {
        RestoreSoloTimeScale();
        _soloSpeakerId = NetworkManager.ServerClientId;
    }
}
#endif
