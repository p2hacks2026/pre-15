using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>確定済みの画面・進行・演出に音を付ける。ゲーム判定や通信は変更しない。</summary>
[DisallowMultipleComponent]
public sealed class GameAudioDirector : MonoBehaviour
{
    public enum AudioPhase { Title, Lobby, AwaitingVoice, Playing, Ending, Cleared, Failed }
    public enum AudioCue { UiClick, Start, VoiceSuccess, LeaderSwitch, GimmickCondition, GimmickComplete, Passion, DoorOpen, DoorClose, MonsterAttack, Clear, Fail }

    [System.Serializable]
    private sealed class Cue
    {
        [SerializeField] private AudioClip _clip;
        [SerializeField, Range(0f, 1f)] private float _volume;
        public AudioClip Clip => _clip;
        public float Volume => _volume;
        public Cue(float volume) { _volume = volume; }
    }

    [Header("参照")]
    [SerializeField] private RunnerNetworkSync _network;
    [SerializeField] private RunnerTrain _train;
    [SerializeField] private ChaserMonster _chaser;

    [Header("BGM")]
    [SerializeField] private Cue _title = new Cue(.35f);
    [SerializeField] private Cue _lobby = new Cue(.25f);
    [SerializeField] private Cue _escape = new Cue(.25f);
    [SerializeField] private Cue _result = new Cue(.2f);

    [Header("操作・開始・発話")]
    [SerializeField] private Cue _uiClick = new Cue(.25f);
    [SerializeField] private Cue _start = new Cue(.5f);
    [SerializeField] private Cue _voiceSuccess = new Cue(.35f);
    [SerializeField] private Cue _leaderSwitch = new Cue(.4f);
    [SerializeField] private Cue _gimmickCondition = new Cue(.4f);
    [SerializeField] private Cue _gimmickComplete = new Cue(.45f);
    [SerializeField] private Cue _passion = new Cue(.35f);

    [Header("走行・環境")]
    [SerializeField] private Cue _footstep = new Cue(.12f);
    [SerializeField] private Cue _monsterFootstep = new Cue(.18f);
    [SerializeField] private Cue _ambience = new Cue(.1f);
    [SerializeField, Min(.1f)] private float _footstepInterval = .38f;
    [SerializeField, Min(.1f)] private float _monsterFootstepInterval = .7f;
    [SerializeField, Min(.1f)] private float _passionInterval = 1.5f;

    [Header("終了演出")]
    [SerializeField] private Cue _doorOpen = new Cue(.5f);
    [SerializeField] private Cue _doorClose = new Cue(.5f);
    [SerializeField] private Cue _monsterAttack = new Cue(.5f);
    [SerializeField] private Cue _clear = new Cue(.5f);
    [SerializeField] private Cue _fail = new Cue(.5f);

    public static GameAudioDirector Current { get; private set; }
    private SoundPlayer _player;
    private RunnerVoiceSync _voice;
    private readonly List<Button> _buttons = new();
    private readonly List<SoundHandle> _sounds = new();
    private SoundHandle _ambienceHandle;
    private SoundHandle _resultHandle;
    private SoundHandle _feedbackHandle;
    private SoundHandle _footstepHandle;
    private SoundHandle _monsterFootstepHandle;
    private AudioPhase _phase;
    private bool _hasPhase;
    private bool _hasResultCuePlayed;
    private ulong _round;
    private RunnerMember _leader;
    private int _memberCount;
    private int _startCount;
    private int _loudCount;
    private float _nextFootstep;
    private float _nextMonsterFootstep;
    private float _nextPassion;
    private float _nextUiClick;
    private float _nextAmbienceAttempt;
    private AudioCue? _pendingFeedback;
    private float _feedbackAt;
    private float _lastFeedbackAt = -10f;
    private int _lastFeedbackPriority;

    private void OnEnable()
    {
        if (Current != null && Current != this)
        {
            Debug.LogWarning("[音響] GameAudioDirector が重複しています。", this);
            enabled = false;
            return;
        }
        Current = this;
        _player = SoundPlayer.Instance;
        if (_network == null) _network = FindAnyObjectByType<RunnerNetworkSync>();
        if (_train == null) _train = FindAnyObjectByType<RunnerTrain>();
        if (_chaser == null) _chaser = FindAnyObjectByType<ChaserMonster>();
        _voice = _network != null ? _network.GetComponent<RunnerVoiceSync>() : null;
        if (_voice != null) _voice.FeedbackReceived += OnVoiceFeedback;
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            foreach (Button button in root.GetComponentsInChildren<Button>(true))
            {
                button.onClick.AddListener(OnButtonClicked);
                _buttons.Add(button);
            }
    }

    public void SetRound(ulong roundId)
    {
        if (_round == roundId) return;
        ResetRoundAudio();
        _round = roundId;
        _hasPhase = false;
    }

    /// <summary>画面表示と同じ確定状態を使い、同じ状態では演出を再発行しない。</summary>
    public void SetPhase(AudioPhase phase)
    {
        if (_hasPhase && _phase == phase) return;
        bool hadPhase = _hasPhase;
        AudioPhase previous = _phase;
        bool keepEndingSounds = hadPhase && previous == AudioPhase.Ending &&
            (phase == AudioPhase.Cleared || phase == AudioPhase.Failed);
        if (!keepEndingSounds) ResetRoundAudio();
        _phase = phase;
        _hasPhase = true;
        if (phase == AudioPhase.Playing && hadPhase && previous == AudioPhase.AwaitingVoice)
            PlayCue(AudioCue.Start);
        if (phase == AudioPhase.Cleared || phase == AudioPhase.Failed)
        {
            // 攻撃・閉鎖の音がまだ鳴っている場合は結果音と重ねない。
            _resultHandle = null;
            _hasResultCuePlayed = false;
        }
        SetAmbienceActive(phase == AudioPhase.Playing);
        RefreshMusic();
    }

    private void Update()
    {
        if (!_hasPhase) return;
        _sounds.RemoveAll(sound => sound == null || !sound.IsPlaying);
        if (_phase == AudioPhase.AwaitingVoice && _network != null)
        {
            int count = _network.StartVoiceCount;
            if (count > _startCount) PlayCue(AudioCue.GimmickCondition);
            _startCount = count;
        }
        if (_phase == AudioPhase.Playing && _network != null && _network.IsPlaying)
        {
            TickLeader();
            TickPassion();
            TickFootsteps();
            SetAmbienceActive(true);
        }
        if ((_phase == AudioPhase.Cleared || _phase == AudioPhase.Failed) &&
            !_hasResultCuePlayed && _sounds.Count == 0)
        {
            _hasResultCuePlayed = true;
            _resultHandle = PlaySound(_phase == AudioPhase.Cleared ? _clear : _fail);
        }
        // ミュート解除後も既存SoundPlayerでBGMを再開する。同一クリップは再起動しない。
        RefreshMusic();
    }

    private void LateUpdate()
    {
        if (!_pendingFeedback.HasValue || Time.unscaledTime < _feedbackAt) return;
        AudioCue cue = _pendingFeedback.Value;
        _pendingFeedback = null;
        if (_phase != AudioPhase.Playing && _phase != AudioPhase.AwaitingVoice) return;
        int priority = FeedbackPriority(cue);
        float now = Time.unscaledTime;
        if (now - _lastFeedbackAt < .18f)
        {
            if (priority <= _lastFeedbackPriority) return;
            _feedbackHandle?.Stop();
        }
        _feedbackHandle = PlaySound(FindCue(cue));
        _lastFeedbackAt = now;
        _lastFeedbackPriority = priority;
    }

    private void RefreshMusic()
    {
        if (_player == null || !_hasPhase) return;
        Cue cue = _phase switch
        {
            AudioPhase.Title => _title,
            AudioPhase.Lobby => _lobby,
            AudioPhase.Playing => _escape,
            AudioPhase.Cleared or AudioPhase.Failed => _hasResultCuePlayed &&
                (_resultHandle == null || !_resultHandle.IsPlaying) ?
                (_result.Clip != null ? _result : _lobby) : null,
            _ => null
        };
        if (cue == null || cue.Clip == null || cue.Volume <= 0f) _player.StopBgm();
        else if (_player.Settings.MasterVolume > 0f && _player.Settings.BgmVolume > 0f)
            _player.PlayBgm(cue.Clip, cue.Volume);
    }

    public void PlayCue(AudioCue cue)
    {
        if (!_hasPhase || _player == null) return;
        bool playing = _phase == AudioPhase.Playing;
        bool awaiting = _phase == AudioPhase.AwaitingVoice;
        bool ending = _phase == AudioPhase.Ending;
        if (cue != AudioCue.UiClick && !playing && !awaiting && !ending) return;
        if (cue == AudioCue.MonsterAttack || cue == AudioCue.DoorClose)
        {
            if (!ending && !playing) return;
        }
        Cue settings = FindCue(cue);
        if (settings == null || settings.Clip == null || settings.Volume <= 0f) return;
        if (cue == AudioCue.DoorOpen)
        {
            // 最終条件の成功音より扉そのものの音を優先する。
            _pendingFeedback = null;
            _feedbackHandle?.Stop();
        }
        int priority = FeedbackPriority(cue);
        if (priority > 0)
        {
            if (!_pendingFeedback.HasValue)
            {
                _pendingFeedback = cue;
                _feedbackAt = Time.unscaledTime + .08f;
            }
            else if (priority > FeedbackPriority(_pendingFeedback.Value)) _pendingFeedback = cue;
            return;
        }
        PlaySound(settings);
    }

    private static int FeedbackPriority(AudioCue cue) => cue switch
    {
        AudioCue.VoiceSuccess => 1,
        AudioCue.GimmickCondition => 2,
        AudioCue.LeaderSwitch => 3,
        AudioCue.GimmickComplete => 4,
        _ => 0
    };

    private Cue FindCue(AudioCue cue) => cue switch
    {
        AudioCue.UiClick => _uiClick,
        AudioCue.Start => _start,
        AudioCue.VoiceSuccess => _voiceSuccess,
        AudioCue.LeaderSwitch => _leaderSwitch,
        AudioCue.GimmickCondition => _gimmickCondition,
        AudioCue.GimmickComplete => _gimmickComplete,
        AudioCue.Passion => _passion,
        AudioCue.DoorOpen => _doorOpen,
        AudioCue.DoorClose => _doorClose,
        AudioCue.MonsterAttack => _monsterAttack,
        AudioCue.Clear => _clear,
        AudioCue.Fail => _fail,
        _ => null
    };

    private SoundHandle PlaySound(Cue cue)
    {
        if (_player == null || cue == null || cue.Clip == null || cue.Volume <= 0f) return null;
        SoundHandle handle = _player.PlayTrackedSe(cue.Clip, null, cue.Volume);
        if (handle.IsPlaying) _sounds.Add(handle);
        return handle;
    }

    private void OnButtonClicked()
    {
        if (Time.unscaledTime < _nextUiClick) return;
        _nextUiClick = Time.unscaledTime + .08f;
        PlayCue(AudioCue.UiClick);
    }

    private void OnVoiceFeedback(RunnerVoiceFeedback feedback)
    {
        // 成立音は共通ギミック演出に任せ、途中の有効発話だけ本人に返す。
        if (_phase == AudioPhase.Playing && feedback.RoundId == _round &&
            feedback.Result == RunnerVoiceFeedback.Kind.Accepted && feedback.GimmickId >= 0)
            PlayCue(AudioCue.VoiceSuccess);
    }

    private void TickLeader()
    {
        if (_train == null) return;
        int count = _train.Order.Count;
        RunnerMember leader = count > 0 ? _train.Order[0] : null;
        if (count == _memberCount && _leader != null && leader != null && leader != _leader)
            PlayCue(AudioCue.LeaderSwitch);
        _leader = leader;
        _memberCount = count;
    }

    private void TickPassion()
    {
        int count = _network.LoudPlayerCount;
        if (count > _loudCount && Time.unscaledTime >= _nextPassion)
        {
            PlayCue(AudioCue.Passion);
            _nextPassion = Time.unscaledTime + Mathf.Max(.1f, _passionInterval);
        }
        _loudCount = count;
    }

    private void TickFootsteps()
    {
        float now = Time.unscaledTime;
        // 隊列全体で一つの足音を共有して、4人分の過剰な重複を防ぐ。
        if (_train != null && _train.Order.Count > 0 && !_train.IsStopped &&
            !_train.IsAtEnd && _train.Speed > 0f && now >= _nextFootstep &&
            (_footstepHandle == null || !_footstepHandle.IsPlaying))
        {
            _footstepHandle = PlaySound(_footstep);
            _nextFootstep = now + Mathf.Max(.1f, _footstepInterval);
        }
        if (_chaser != null && !_chaser.HasCaught && !_chaser.IsOutsideScreen &&
            _chaser.CurrentSpeed > .01f && now >= _nextMonsterFootstep &&
            (_monsterFootstepHandle == null || !_monsterFootstepHandle.IsPlaying))
        {
            _monsterFootstepHandle = PlaySound(_monsterFootstep);
            _nextMonsterFootstep = now + Mathf.Max(.1f, _monsterFootstepInterval);
        }
    }

    public void SetAmbienceActive(bool active)
    {
        if (!active)
        {
            _ambienceHandle?.Stop();
            _ambienceHandle = null;
            return;
        }
        if (_player == null || _ambience.Clip == null || _ambience.Volume <= 0f ||
            (_ambienceHandle != null && _ambienceHandle.IsPlaying) ||
            Time.unscaledTime < _nextAmbienceAttempt) return;
        _nextAmbienceAttempt = Time.unscaledTime + .5f;
        _ambienceHandle = _player.PlayLoopSe(_ambience.Clip, null, _ambience.Volume);
    }

    public void ResetRoundAudio()
    {
        SetAmbienceActive(false);
        foreach (SoundHandle sound in _sounds) sound?.Stop();
        _sounds.Clear();
        _pendingFeedback = null;
        _feedbackHandle = _resultHandle = _footstepHandle = _monsterFootstepHandle = null;
        _hasResultCuePlayed = false;
        _lastFeedbackAt = -10f;
        _lastFeedbackPriority = 0;
        _leader = null;
        _memberCount = _startCount = _loudCount = 0;
        _nextFootstep = _nextMonsterFootstep = _nextPassion = _nextAmbienceAttempt = 0f;
    }

    private void OnDisable()
    {
        if (Current != this) return;
        foreach (Button button in _buttons)
            if (button != null) button.onClick.RemoveListener(OnButtonClicked);
        _buttons.Clear();
        if (_voice != null) _voice.FeedbackReceived -= OnVoiceFeedback;
        ResetRoundAudio();
        if (_player != null) _player.StopBgm();
        _hasPhase = false;
        Current = null;
    }
}
