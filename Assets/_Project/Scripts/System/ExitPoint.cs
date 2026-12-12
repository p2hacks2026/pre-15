using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 脱出地点（ロジック）。出口までの距離（m）を持ち、列が最後尾まで届いたら1回だけ知らせる。
/// 見せかけの移動のため座標や Trigger は使わず、列の「進んだ距離」と比べるだけ。
/// 成功の判定と終了は GameFlow が行う。結果画面には依存せず、ゲーム進行中のみ到達を判定する。
/// </summary>
public class ExitPoint : MonoBehaviour
{
    [Tooltip("出口までの距離（m）。列の先頭が出発地点から進んで出口に着くまでの距離")]
    [SerializeField, Min(0f)] private float _distance = 100f;

    [Tooltip("届いたかを見る列（空ならシーンから探す）")]
    [SerializeField] private RunnerTrain _train;

    public const string GoalWord = "らすと";
    public enum DoorPhase : byte { Closed, WaitingVoice, Opening, Open }

    [Header("ゴール扉")]
    [SerializeField] private GoalDoorView _goalDoor;
    [SerializeField, Min(0f)] private float _goalStopDistance = 2f;
    [Tooltip("走行再開を許可する最小の開放進捗。扉への到達時間も考慮する")]
    [SerializeField, Range(0f, 1f)] private float _openingResumeProgress = 0.3f;
    [Tooltip("先頭が扉に触れる前に開き切るための距離の余裕（m）")]
    [SerializeField, Min(0f)] private float _openingPassageMargin = 0.5f;

    private readonly Dictionary<ulong, GimmickContext> _goalSpeakers = new();
    private float _openingElapsed;
    private bool _hasOpeningResumed;
    public DoorPhase GoalDoorState { get; private set; }
    public int GoalVoiceCount => GoalDoorState == DoorPhase.WaitingVoice ? _goalSpeakers.Count : 0;
    public int GoalVoiceMask => GoalDoorState == DoorPhase.WaitingVoice && _goalDoor != null ? _goalDoor.SpokenMask : 0;
    public bool HasGoalDoor => _goalDoor != null;
    public GoalDoorView GoalDoor => _goalDoor;

    private float? _originalDistance;
    private GameFlow _gameFlow;

    public void SetDistance(float distance)
    {
        if (!_originalDistance.HasValue) _originalDistance = _distance;
        _distance = distance;
        HasReached = false;
        ResetDoorState();
    }

    public void ResetDistance()
    {
        if (!_originalDistance.HasValue) return;
        _distance = _originalDistance.Value;
        _originalDistance = null;
        HasReached = false;
        ResetDoorState();
    }
    private bool _isNetworkControlled;
    private bool _hasHostSimulation;

    public void SetNetworkControlled(bool enabled)
    {
        _isNetworkControlled = enabled;
        _hasHostSimulation = false;
    }

    public void SetHostSimulation(bool enabled)
    {
        _hasHostSimulation = _isNetworkControlled && enabled;
    }

    public void ResetRound()
    {
        if (_isNetworkControlled) HasReached = false;
        ResetDoorState();
    }

    /// <summary>列の最後尾まで出口に届いた瞬間に1回だけ呼ばれる。</summary>
    public event Action Reached;

    /// <summary>出口までの距離（m。列の先頭が進んで出口に着く距離）。</summary>
    public float Distance => _distance;

    /// <summary>届いて知らせたか。</summary>
    public bool HasReached { get; private set; }

    private void Start()
    {
        _gameFlow = FindAnyObjectByType<GameFlow>();
        if (_train == null)
        {
            _train = FindAnyObjectByType<RunnerTrain>();
        }

        if (_train == null)
        {
            Debug.LogWarning("[脱出] シーンに RunnerTrain がないため、成功の判定ができません。", this);
        }
    }

    /// <summary>ステージ原点からの道上位置に扉を合わせる。</summary>
    public void PlaceGoalDoor(float leaderStart)
    {
        if (_goalDoor != null) _goalDoor.SetTrackPosition(leaderStart + _distance);
    }

    /// <summary>退出した話者を除外し、残っている話者の受理済み発話を共通条件に戻す。</summary>
    public void RefreshGoalParticipants(IReadOnlyCollection<ulong> participants)
    {
        if (!HasGoalDoor || GoalDoorState != DoorPhase.WaitingVoice ||
            !_isNetworkControlled || !_hasHostSimulation || participants == null) return;

        List<ulong> departed = null;
        foreach (ulong id in _goalSpeakers.Keys)
        {
            if (ContainsParticipant(participants, id)) continue;
            if (departed == null) departed = new List<ulong>();
            departed.Add(id);
        }
        // 未発話の参加者が退出して残り全員が発話済みになった場合も、共通条件で再判定する。
        if (departed == null && (participants.Count == 0 || _goalSpeakers.Count != participants.Count)) return;
        if (departed != null)
            foreach (ulong id in departed) _goalSpeakers.Remove(id);
        _goalDoor.ResetCondition();
        if (!_goalDoor.BeginWaiting()) return;
        foreach (GimmickContext accepted in _goalSpeakers.Values)
        {
            if (_goalDoor.TryResolve(accepted, out _, out _))
            {
                BeginOpening();
                return;
            }
        }
        RefreshDoorView(participants.Count);
    }

    private static bool ContainsParticipant(IReadOnlyCollection<ulong> participants, ulong id)
    {
        foreach (ulong participant in participants)
            if (participant == id) return true;
        return false;
    }

    /// <summary>認証済み話者を既存の発話条件へ渡し、全員の成立時だけ開放を開始する。</summary>
    public RunnerVoiceFeedback.Kind TryAcceptGoalWord(ulong clientId, GimmickContext context,
        IReadOnlyCollection<ulong> participants)
    {
        if (!HasGoalDoor || !_hasHostSimulation || GoalDoorState != DoorPhase.WaitingVoice ||
            _gameFlow == null || _gameFlow.CurrentState != GameState.Playing ||
            participants == null || !ContainsParticipant(participants, clientId))
            return RunnerVoiceFeedback.Kind.NoTarget;

        RefreshGoalParticipants(participants);
        if (GoalDoorState != DoorPhase.WaitingVoice) return RunnerVoiceFeedback.Kind.NoTarget;
        // 共通の条件で言葉・声量を判定したうえで、同じ話者の再受理を防ぐ。
        if (_goalSpeakers.ContainsKey(clientId))
        {
            if (!_goalDoor.Matches(context, out string duplicateReason))
                return RunnerVoiceFeedback.ClassifyFailure(duplicateReason,
                    context.Passion * 100f >= context.LoudThresholdPercent);
            return RunnerVoiceFeedback.Kind.AlreadySpoken;
        }
        bool resolved = _goalDoor.TryResolve(context, out bool accepted, out string reason);
        if (!accepted)
            return RunnerVoiceFeedback.ClassifyFailure(reason,
                context.Passion * 100f >= context.LoudThresholdPercent);

        _goalSpeakers.Add(clientId, context);
        if (resolved) BeginOpening();
        else RefreshDoorView(participants.Count);
        return resolved ? RunnerVoiceFeedback.Kind.Completed : RunnerVoiceFeedback.Kind.Accepted;
    }

    private void BeginOpening()
    {
        _openingElapsed = 0f;
        _hasOpeningResumed = false;
        GoalDoorState = DoorPhase.Opening;
        RefreshDoorView();
    }

    public void ApplyRemoteDoorState(byte state, int spoken, int participants, int spokenMask)
    {
        if (!HasGoalDoor || !_isNetworkControlled || _hasHostSimulation || state > (byte)DoorPhase.Open) return;
        GoalDoorState = (DoorPhase)state;
        _goalDoor.ApplyRemoteState(state, spoken, participants, spokenMask);
    }

    public void ResetDoorState()
    {
        GoalDoorState = DoorPhase.Closed;
        _goalSpeakers.Clear();
        _openingElapsed = 0f;
        _hasOpeningResumed = false;
        if (_train != null) _train.Resume(this);
        if (_goalDoor != null) _goalDoor.ResetView();
    }

    private void RefreshDoorView(int participants = 0)
    {
        if (_goalDoor != null) _goalDoor.ApplyState((byte)GoalDoorState, GoalVoiceCount, participants);
    }

    private void UpdateOpening(float deltaTime)
    {
        float duration = _goalDoor.OpenDuration;
        _openingElapsed = Mathf.Min(duration, _openingElapsed + Mathf.Max(0f, deltaTime));
        if (!_hasOpeningResumed)
        {
            // 開放中に出発しても、先頭が扉に届く前には開き切るようにする。
            // 実際の停止位置・列の速度から、早過ぎる再開を防ぐ。
            float distanceToDoor = Mathf.Max(0f, _distance - _train.DistanceTravelled -
                Mathf.Max(0f, _openingPassageMargin));
            float travelSeconds = _train.Speed > 0.001f ? distanceToDoor / _train.Speed : 0f;
            float resumeAt = Mathf.Max(duration * Mathf.Clamp01(_openingResumeProgress),
                duration - travelSeconds);
            if (_openingElapsed >= resumeAt)
            {
                _hasOpeningResumed = true;
                _train.Resume(this);
            }
        }
        if (_openingElapsed < duration) return;
        GoalDoorState = DoorPhase.Open;
        RefreshDoorView();
        if (!_hasOpeningResumed)
        {
            _hasOpeningResumed = true;
            _train.Resume(this);
        }
    }

    private void Update()
    {
        if (HasReached || _train == null || (_isNetworkControlled && !_hasHostSimulation) ||
            (_gameFlow != null && _gameFlow.CurrentState != GameState.Playing))
        {
            return;
        }

        if (HasGoalDoor)
        {
            if (GoalDoorState == DoorPhase.Closed &&
                _train.DistanceTravelled >= Mathf.Max(0f, _distance - _goalStopDistance))
            {
                // 共通ギミックとは別の停止要求を維持し、安全に通過できる開放進捗で解除する。
                _train.Stop(this);
                if (!_goalDoor.BeginWaiting())
                {
                    Debug.LogError("[脱出] ゴール扉のギミック設定を確認してください。", this);
                    enabled = false;
                    return;
                }
                GoalDoorState = DoorPhase.WaitingVoice;
                RefreshDoorView();
            }
            if (GoalDoorState == DoorPhase.Opening)
                UpdateOpening(Time.deltaTime);
            if (GoalDoorState != DoorPhase.Open) return;
        }

        // 先頭が出口に着いてからさらに列の長さぶん進むと、最後尾まで届く
        if (_train.DistanceTravelled >= _distance + _train.Length)
        {
            HasReached = true;
            Debug.Log($"[脱出] 出口に届きました: {_train.DistanceTravelled:F1}m（出口 {_distance:F1}m）", this);
            Reached?.Invoke();
        }
    }
}
