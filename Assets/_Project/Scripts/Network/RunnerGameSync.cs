using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>既存のゲームロジックと列の通信を接続する。勝敗はホストのGameFlowだけが決める。</summary>
[RequireComponent(typeof(RunnerNetworkSync))]
public sealed class RunnerGameSync : MonoBehaviour
{
    public enum Phase : byte
    {
        Waiting,
        Playing,
        Cleared,
        Failed,
        AwaitingVoice
    }

    [SerializeField] private GameFlow _gameFlow;
    [SerializeField] private ChaserMonster _chaser;
    [SerializeField] private ExitPoint _exitPoint;
    private RunnerNetworkSync _network;
    private RunnerTrain _train;
    private bool _isConfigured;

    public ulong RoundId { get; private set; } = 1;
    public Phase State { get; private set; } = Phase.Waiting;
    public bool IsFinished => State == Phase.Cleared || State == Phase.Failed;
    public float MonsterGap => _chaser != null ? _chaser.Gap : 0f;
    public float MonsterElapsed => _chaser != null ? _chaser.ElapsedTime : 0f;
    public float MonsterSpeed => _chaser != null ? _chaser.CurrentSpeed : 0f;
    public float MonsterArrivalTime => _chaser != null ? _chaser.RemainingArrivalTime : 0f;
    public bool HasCaught => _chaser != null && _chaser.HasCaught;
    public byte GoalDoorState => _exitPoint != null ? (byte)_exitPoint.GoalDoorState : (byte)0;
    public byte GoalVoiceCount => _exitPoint != null ? (byte)_exitPoint.GoalVoiceCount : (byte)0;
    public byte GoalVoiceMask => _exitPoint != null ? (byte)_exitPoint.GoalVoiceMask : (byte)0;

    internal bool TryProcessGoalWord(ulong clientId, GimmickContext context,
        IReadOnlyCollection<ulong> participants, out RunnerVoiceFeedback.Kind result)
    {
        result = RunnerVoiceFeedback.Kind.NoTarget;
        if (!_isConfigured || !_network.IsHost || State != Phase.Playing || _exitPoint == null ||
            !_exitPoint.HasGoalDoor || _exitPoint.GoalDoorState != ExitPoint.DoorPhase.WaitingVoice) return false;
        result = _exitPoint.TryAcceptGoalWord(clientId, context, participants);
        return true;
    }
    public string StateLabel => State == Phase.Cleared ? "成功" : State == Phase.Failed ? "失敗" :
        State == Phase.Playing ? "プレイ中" : State == Phase.AwaitingVoice ? "発話待機中" : "開始前";

    public bool Configure(RunnerNetworkSync network, RunnerTrain train)
    {
        if (_isConfigured || network == null || train == null || !train.IsNetworkControlled ||
            _gameFlow == null || _chaser == null || _exitPoint == null ||
            // AwakeではOnEnableが未実行の場合があるため、シーン上の有効設定を確認する。
            !_gameFlow.enabled || !_gameFlow.gameObject.activeInHierarchy ||
            !_chaser.enabled || !_chaser.gameObject.activeInHierarchy ||
            !_exitPoint.enabled || !_exitPoint.gameObject.activeInHierarchy)
            return false;
        _network = network;
        _train = train;
        _gameFlow.SetNetworkAuthority(false);
        _chaser.SetNetworkControlled(true);
        _exitPoint.SetNetworkControlled(true);
        _gameFlow.Finished += HandleFinished;
        _isConfigured = true;
        ResetSession();
        return true;
    }

    /// <summary>ロビーを閉じるが、発話条件の成立まで進行を止めておく。</summary>
    public void BeginVoiceWait()
    {
        if (!_isConfigured || !_network.IsHost || State != Phase.Waiting) return;
        State = Phase.AwaitingVoice;
    }

    public void BeginHostRound()
    {
        if (!_isConfigured || !_network.IsHost || State != Phase.AwaitingVoice) return;
        State = Phase.Playing;
        _gameFlow.SetNetworkAuthority(true);
        _gameFlow.SetNetworkPlaying(true);
        _chaser.SetHostSimulation(true);
        _exitPoint.SetHostSimulation(true);
    }

    public void TickHost()
    {
        // 判定自体はChaserMonsterとExitPointのUpdateで行われる。
        if (!_isConfigured || !_network.IsHost || State != Phase.Playing) return;
        if (_gameFlow.IsFinished) HandleFinished(_gameFlow.CurrentState);
        else _exitPoint.RefreshGoalParticipants(_network.GoalParticipants);
    }

    public void ResetHostRound(bool playing)
    {
        if (!_isConfigured || !_network.IsHost || !IsFinished || RoundId == ulong.MaxValue) return;
        RoundId++;
        ResetComponents();
        if (playing) BeginVoiceWait();
    }

    /// <summary>ホストが一人になった場合などに、結果を問わず次の開始前の状態へ戻す。</summary>
    public void ResetHostToWaiting()
    {
        if (!_isConfigured || !_network.IsHost || State == Phase.Waiting || RoundId == ulong.MaxValue) return;
        RoundId++;
        ResetComponents();
    }

    public void PrepareRemoteRound(ulong roundId)
    {
        if (!_isConfigured || _network.IsHost || roundId == 0) return;
        RoundId = roundId;
        ResetComponents();
    }

    public void ApplySnapshot(RunnerSyncSnapshot snapshot)
    {
        if (!_isConfigured || _network.IsHost || snapshot.RoundId != RoundId) return;
        State = snapshot.GamePhase;
        _exitPoint.ApplyRemoteDoorState(snapshot.GoalDoorState, snapshot.GoalVoiceCount, snapshot.Members.Count, snapshot.GoalVoiceMask);
        _chaser.ApplyRemoteState(snapshot.MonsterGap, snapshot.MonsterElapsed, snapshot.MonsterSpeed, snapshot.HasCaught, snapshot.MonsterArrivalTime);
        _gameFlow.SetNetworkPlaying(State == Phase.Playing);
        if (IsFinished)
            _gameFlow.ApplyNetworkResult(State == Phase.Cleared ? GameState.Cleared : GameState.Failed);
    }

    public bool TryRestart() => _isConfigured && _network.TryRestartRound();

    public Task<bool> TryReturnToTitleAsync() =>
        _isConfigured ? _network.TryReturnToTitleAsync() : Task.FromResult(false);

    public void StopSimulation()
    {
        if (!_isConfigured) return;
        if (_gameFlow != null) _gameFlow.SetNetworkPlaying(false);
        if (_chaser != null) _chaser.SetHostSimulation(false);
        if (_exitPoint != null) _exitPoint.SetHostSimulation(false);
    }

    private void HandleFinished(GameState result)
    {
        if (!_isConfigured || !_network.IsHost || State != Phase.Playing) return;
        if (result != GameState.Cleared && result != GameState.Failed) return;
        State = result == GameState.Cleared ? Phase.Cleared : Phase.Failed;
        StopSimulation();
        _network.NotifyGameFinished();
    }

    private void ResetComponents()
    {
        State = Phase.Waiting;
        StopSimulation();
        if (_gameFlow != null)
        {
            _gameFlow.SetNetworkAuthority(false);
            _gameFlow.ResetNetworkRound();
        }
        if (_chaser != null) _chaser.ResetRound();
        if (_exitPoint != null) _exitPoint.ResetRound();
    }

    public void ResetSession()
    {
        if (!_isConfigured) return;
        RoundId = 1;
        ResetComponents();
    }

    private void OnDestroy()
    {
        if (_gameFlow != null) _gameFlow.Finished -= HandleFinished;
    }
}
