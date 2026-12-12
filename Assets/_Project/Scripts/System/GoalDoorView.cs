using TMPro;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>ゴール扉の見た目を同期された状態に従って表示する。</summary>
public sealed class GoalDoorView : MonoBehaviour
{
    [SerializeField] private Animator _animator;
    [SerializeField] private AnimationClip _openClip;
    // 旧Prefabからの移行用。ワールド上の文字は表示しない。
    [SerializeField] private TMP_Text _label;
    [SerializeField] private Gimmick _gimmick;
    [SerializeField] private RunnerTrain _train;
    [SerializeField] private LeaderSwitch _leaderSwitch;
    [SerializeField] private StageGenerator _stage;

    [Header("脱出口の表示")]
    [Tooltip("閉鎖時の扉のカメラ側の端。扉のローカル座標")]
    [SerializeField] private Vector3 _cameraBoundaryLocal;
    [SerializeField] private GameObject _exitGlow;
    [SerializeField] private Light _exitLight;
    [SerializeField, Min(0f)] private float _exitLightIntensity = 2f;

    private RunnerNetworkSync _network;
    private RunnerVoiceSync _voiceSync;
    private GimmickPanelView _panel;
    private bool _isCompletionPending;
    private int _remoteSpoken;
    public int SpokenMask
    {
        get
        {
            if (_gimmick == null) return 0;
            var progress = _gimmick.GetNodeProgress();
            return progress.Count > 0 ? progress[0].SpokenMask : 0;
        }
    }

    private PlayableGraph _graph;
    private AnimationClipPlayable _playable;
    private ExitPoint.DoorPhase _state;
    private float _elapsed;
    private bool _isInitialized;
    private bool _isClosingPresentation;
    private float _closingProgress;
    private int _lastAudioSpoken;
    public float OpenDuration => _openClip != null ? Mathf.Max(0.01f, _openClip.length) : 0.5f;

    private void Awake()
    {
        if (_gimmick == null) _gimmick = GetComponent<Gimmick>();
        EnsureGraph();
        ResetView();
    }

    private void EnsureGraph()
    {
        if (_graph.IsValid() || _animator == null || _openClip == null) return;
        _animator.applyRootMotion = false;
        _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        _graph = PlayableGraph.Create("GoalDoor");
        _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        _playable = AnimationClipPlayable.Create(_graph, _openClip);
        _playable.SetSpeed(0);
        var output = AnimationPlayableOutput.Create(_graph, "Door_Open", _animator);
        output.SetSourcePlayable(_playable);
        _graph.Play();
    }

    private void Sample(float seconds)
    {
        EnsureGraph();
        if (!_graph.IsValid()) return;
        _playable.SetTime(Mathf.Clamp(seconds, 0f, Mathf.Max(0f, OpenDuration - 0.001f)));
        _graph.Evaluate(0f);
    }

    public void SetTrackPosition(float trackPosition)
    {
        Vector3 position = transform.localPosition;
        position.x = trackPosition;
        transform.localPosition = position;
        if (_gimmick != null && _train != null && _leaderSwitch != null &&
            !Mathf.Approximately(_gimmick.TrackPosition, trackPosition))
            _gimmick.Setup(_train, _leaderSwitch, null, _gimmick.GimmickId, trackPosition);
    }

    /// <summary>カメラ用の固定境界。ステージのLateUpdate順に依存せず最新の道上位置から求める。</summary>
    public bool TryGetCameraBoundary(out Vector3 boundary)
    {
        boundary = default;
        if (_stage == null || _train == null || _exitGlow == null || !isActiveAndEnabled) return false;
        boundary = transform.TransformPoint(_cameraBoundaryLocal);
        boundary.x += _stage.TrackToWorldX(transform.localPosition.x) - transform.position.x;
        return true;
    }

    private void RefreshExitGlow()
    {
        bool opening = _state == ExitPoint.DoorPhase.Opening;
        bool visible = _isClosingPresentation ? _closingProgress < 1f :
            opening || _state == ExitPoint.DoorPhase.Open;
        if (_exitGlow != null && _exitGlow.activeSelf != visible) _exitGlow.SetActive(visible);
        if (_exitLight != null)
        {
            _exitLight.enabled = visible;
            float progress = _isClosingPresentation ? 1f - _closingProgress :
                opening ? Mathf.Clamp01(_elapsed / OpenDuration) : visible ? 1f : 0f;
            _exitLight.intensity = _exitLightIntensity * Mathf.SmoothStep(0f, 1f, progress);
        }
    }

    public bool BeginWaiting() => _gimmick != null && (_gimmick.IsWaiting ||
        _gimmick.TryWaitAtTrackPosition(_gimmick.TrackPosition - _gimmick.StopDistance));

    public bool Matches(GimmickContext context, out string reason)
    {
        reason = null;
        return _gimmick != null && _gimmick.ConditionRoot is GimmickSpeechCondition speech &&
            speech.Matches(context, _gimmick.EvaluationContext, out reason);
    }

    public bool TryResolve(GimmickContext context, out bool accepted, out string reason)
    {
        accepted = false;
        reason = null;
        return _gimmick != null && _gimmick.TryResolve(context, out accepted, out reason);
    }

    public void ResetCondition()
    {
        if (_gimmick != null) _gimmick.ResetNetworkState();
    }

    public void ApplyState(byte state, int spoken, int participants)
    {
        if (state > (byte)ExitPoint.DoorPhase.Open) return;
        var next = (ExitPoint.DoorPhase)state;
        if (!_isInitialized || _state != next)
        {
            var previous = _state;
            _isInitialized = true;
            _state = next;
            _elapsed = next == ExitPoint.DoorPhase.Open ? OpenDuration : 0f;
            // 閉鎖中の見た目を同期された開放状態で上書きしない。
            Sample(_isClosingPresentation ? OpenDuration * (1f - _closingProgress) : _elapsed);
            if (next == ExitPoint.DoorPhase.Opening ||
                (next == ExitPoint.DoorPhase.Open && previous == ExitPoint.DoorPhase.WaitingVoice))
            {
                _isCompletionPending = true;
                GameAudioDirector.Current?.PlayCue(GameAudioDirector.AudioCue.DoorOpen);
            }
        }
        if (next == ExitPoint.DoorPhase.WaitingVoice && spoken > _lastAudioSpoken)
            GameAudioDirector.Current?.PlayCue(GameAudioDirector.AudioCue.GimmickCondition);
        _lastAudioSpoken = next == ExitPoint.DoorPhase.WaitingVoice ? spoken : 0;
        if (_label != null) _label.gameObject.SetActive(false);
        RefreshExitGlow();
    }

    /// <summary>ゲスト側は共通ギミックの進捗表示にホストの人数・担当色を反映する。</summary>
    public void ApplyRemoteState(byte state, int spoken, int participants, int spokenMask)
    {
        if (_gimmick == null || state > (byte)ExitPoint.DoorPhase.Open) return;
        var next = (ExitPoint.DoorPhase)state;
        if (next == ExitPoint.DoorPhase.WaitingVoice)
        {
            _gimmick.ApplyRemoteProgress(new[] { new GimmickNodeProgress(0, spoken > 0 ? 1 : 0,
                spoken > 0, false, 0f, spoken, spokenMask) });
            if (spoken > _remoteSpoken)
                _gimmick.ApplyRemotePresentation(GimmickPresentationPhase.ProgressChanged);
            _remoteSpoken = spoken;
        }
        else if ((byte)next >= (byte)ExitPoint.DoorPhase.Opening && !_gimmick.IsResolved)
        {
            int allMask = 0;
            if (_train != null)
                foreach (RunnerMember member in _train.Members)
                {
                    int index = _gimmick.GetColorIndex(member);
                    if (index >= 0) allMask |= 1 << index;
                }
            _gimmick.ApplyRemoteProgress(new[] { new GimmickNodeProgress(0, 1, false, true, 0f, participants, allMask) });
            _gimmick.ApplyRemotePresentation(GimmickPresentationPhase.ConditionCompleted, 0);
            _gimmick.ApplyRemoteResolved();
        }
        ApplyState(state, spoken, participants);
    }

    /// <summary>勝敗確定後の見た目だけを閉じる。同期済みの開放状態は変更しない。</summary>
    public void BeginClosing()
    {
        if (_isClosingPresentation) return;
        _isClosingPresentation = true;
        GameAudioDirector.Current?.PlayCue(GameAudioDirector.AudioCue.DoorClose);
        SetClosingProgress(0f);
    }

    public void SetClosingProgress(float progress)
    {
        if (!_isClosingPresentation) return;
        _closingProgress = Mathf.Clamp01(progress);
        Sample(OpenDuration * (1f - _closingProgress));
        RefreshExitGlow();
    }

    public void ResetClosingPresentation()
    {
        if (!_isClosingPresentation) return;
        _isClosingPresentation = false;
        _closingProgress = 0f;
        Sample(_state == ExitPoint.DoorPhase.Open ? OpenDuration : _elapsed);
        RefreshExitGlow();
    }

    public void ResetView()
    {
        _isClosingPresentation = false;
        _closingProgress = 0f;
        if (_panel != null && _gimmick != null) _panel.Hide(_gimmick);
        ResetCondition();
        _isInitialized = false;
        _isCompletionPending = false;
        _remoteSpoken = 0;
        ApplyState((byte)ExitPoint.DoorPhase.Closed, 0, 0);
    }

    private void LateUpdate()
    {
        if (_isClosingPresentation)
        {
            // 繰り返し受信する開放スナップショットより終了演出を優先する。
            Sample(OpenDuration * (1f - _closingProgress));
        }
        else if (_state == ExitPoint.DoorPhase.Opening && _elapsed < OpenDuration)
        {
            _elapsed = Mathf.Min(OpenDuration, _elapsed + Time.deltaTime);
            Sample(_elapsed);
        }
        RefreshExitGlow();
        UpdatePanel();
    }

    private void UpdatePanel()
    {
        if (_gimmick == null || _stage == null) return;
        if (_network == null) _network = FindAnyObjectByType<RunnerNetworkSync>();
        if (_network == null) return;
        if (_voiceSync == null) _voiceSync = _network.GetComponent<RunnerVoiceSync>();
        if (_panel == null) _panel = FindAnyObjectByType<GimmickPanelView>();
        if (_panel == null || _panel.gameObject.scene != gameObject.scene) return;
        if (!_network.IsPlaying || _network.IsEnding)
        {
            _isCompletionPending = false;
            _panel.Hide(_gimmick);
            return;
        }
        if (_isCompletionPending)
        {
            _isCompletionPending = false;
            _panel.ShowCompleted(_gimmick);
        }
        if ((byte)_state >= (byte)ExitPoint.DoorPhase.Opening)
        {
            _panel.Hide(_gimmick);
            return;
        }
        bool waiting = _state == ExitPoint.DoorPhase.WaitingVoice;
        if (waiting || IsNearestVisibleDoor())
            _panel.Show(_gimmick, ExitPoint.GoalWord + "！", waiting);
        else _panel.Hide(_gimmick);
    }

    private bool IsNearestVisibleDoor()
    {
        float distance = _gimmick.TrackPosition - _stage.LeaderTrackPosition;
        if (distance < -0.05f) return false;
        if (distance > Mathf.Max(12f, _gimmick.StopDistance + 4f))
        {
            Camera camera = Camera.main;
            if (camera == null) return false;
            Vector3 viewport = camera.WorldToViewportPoint(transform.position);
            if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f ||
                viewport.y < 0f || viewport.y > 1f) return false;
        }
        // ゴールより手前に未突破の通常ギミックがあれば、そちらの表示を優先する。
        if (_voiceSync != null)
            foreach (Gimmick other in _voiceSync.Gimmicks)
                if (other != null && !other.IsResolved && other.TrackPosition < _gimmick.TrackPosition &&
                    other.TrackPosition >= _stage.LeaderTrackPosition - 0.05f) return false;
        return true;
    }

    private void OnDisable()
    {
        if (_panel != null && _gimmick != null) _panel.Hide(_gimmick);
    }

    private void OnDestroy()
    {
        if (_graph.IsValid()) _graph.Destroy();
    }
}
