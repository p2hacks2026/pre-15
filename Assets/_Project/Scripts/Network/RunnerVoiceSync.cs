using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Unity.Profiling;
using Stopwatch = System.Diagnostics.Stopwatch;

/// <summary>各端末の認識結果を送信し、ホストだけで発話・障害物の判定を行う。</summary>
[RequireComponent(typeof(RunnerNetworkSync))]
public sealed class RunnerVoiceSync : MonoBehaviour
{
    private static readonly ProfilerMarker ActionJudge = new ProfilerMarker("VoiceLatency.ActionJudge");
    [SerializeField] private VoiceAbilityInput _voiceInput;
    [SerializeField] private StageGenerator _stage;
    [Tooltip("通信で共有するギミック。番号と道上の位置を全端末でそろえる")]
    [SerializeField] private Gimmick[] _gimmicks = Array.Empty<Gimmick>();
    [Tooltip("ランダム配置を使う場合に設定する。空なら固定配置だけ")]
    [SerializeField] private GimmickSpawner _spawner;
    [Tooltip("大声の判定。空なら声の入力と同じオブジェクトから探し、なければ追加する")]
    [SerializeField] private LoudVoiceDetector _loudDetector;
    private readonly SpeechVocabularyRegistry _vocabulary = new();

    // 道上のギミック1個ぶんの記録。生成・片付けでGimmickの実体が変わっても、番号と位置は残る。
    private sealed class Slot
    {
        public int Id;
        public float TrackPosition;
        public float StopDistance;
        public Gimmick Gimmick;
        public float StopPosition => TrackPosition - StopDistance;
    }

    private readonly Dictionary<ulong, ulong> _lastSequenceByClient = new();
    private RunnerSyncSnapshot.Member[] _roundRoster = Array.Empty<RunnerSyncSnapshot.Member>();
    private bool _hasRosterReduced;
    private readonly Dictionary<Gimmick, GimmickRosterAdjustment> _rosterAdjustments = new();
    private RunnerNetworkSync _network;
    private LeaderSwitch _leaderSwitch;
    private RunnerTrain _train;
    private readonly List<Gimmick> _registeredGimmicks = new();
    private readonly List<Slot> _fixedSlots = new();
    private List<Slot> _slots = new();
    private ulong _fixedGimmickMask;
    private int _capacity;
    private bool _isConfigured;
    private bool _isSeeded;
    private bool _isListening;
    private bool _isWarmedUp;
    private ulong _validGimmickMask;
    private ulong _resolvedGimmickMask;
    private ulong _lastLocalSequence;

    // 認識直後とホスト確定後を同じ発話番号で管理する。
    public RunnerVoiceFeedback LocalFeedback { get; private set; }
    public string LocalFeedbackWord { get; private set; }
    public float LocalFeedbackAt { get; private set; }
    public ulong LocalFeedbackClientId { get; private set; }
    public event Action<RunnerVoiceFeedback> FeedbackReceived;

    internal void ApplyVoiceFeedback(RunnerVoiceFeedback feedback)
    {
        if (_network == null || !_network.IsPlaying || _network.IsEnding ||
            feedback.RoundId != _network.RoundId || feedback.Sequence != _lastLocalSequence ||
            LocalFeedback.Sequence != feedback.Sequence || LocalFeedback.RoundId != feedback.RoundId ||
            LocalFeedbackClientId != _network.LocalClientId ||
            LocalFeedback.Result != RunnerVoiceFeedback.Kind.Recognized) return;
        LocalFeedback = feedback;
        LocalFeedbackAt = Time.unscaledTime;
        FeedbackReceived?.Invoke(feedback);
    }

    private void ClearVoiceFeedback()
    {
        LocalFeedback = default;
        LocalFeedbackWord = null;
        LocalFeedbackAt = 0f;
        LocalFeedbackClientId = 0;
    }
    private ulong _presentationSequence;
    private ulong _lastRemotePresentationSequence;
    private readonly Dictionary<int, List<RunnerGimmickPresentationEvent>> _pendingPresentation = new();
    // ゲストが受け取った進捗。ギミックが生成される前に届いた分も、生成時に反映する。
    private readonly Dictionary<int, List<GimmickNodeProgress>> _remoteProgress = new();
    // ORの最後の発話を含む進捗を、突破通知と同じスナップショットで送る。
    private readonly List<(int id, GimmickNodeProgress progress)> _finalProgress = new();

    /// <summary>自分の大声の強さを1バイトで返す(0は大声ではない)。プレイ中の聞き取り中だけ値が出る。</summary>
    public byte LocalLoudLevel => _loudDetector != null
        ? RunnerLoudMessage.Encode(_loudDetector.IsLoud, _loudDetector.Intensity) : (byte)0;

    /// <summary>白い波紋と大声を区別した演出専用の声量。発話判定には使わない。</summary>
    public byte LocalVoiceLevel
    {
        get
        {
            byte loud = LocalLoudLevel;
            if (loud != 0) return loud;
            return _loudDetector != null && _loudDetector.IsNormalVoice
                ? RunnerLoudMessage.EncodeNormal(_loudDetector.NormalIntensity) : (byte)0;
        }
    }

    public ulong OpenedObstacleMask => _resolvedGimmickMask;
    public float LeaderTrackPosition => _stage != null ? _stage.LeaderTrackPosition : 0f;
    public bool IsRecognizerReady => _voiceInput != null && _voiceInput.IsRecognizerReady;
    public bool HasSpawner => _spawner != null;
    public bool WaitsForRecognizer => _spawner != null && _spawner.WaitForRecognizer;
    public IReadOnlyList<Gimmick> Gimmicks => _slots.Where(slot => slot.Gimmick != null).Select(slot => slot.Gimmick).ToArray();

    private IReadOnlyList<(int id, float position)> FixedPositions =>
        _fixedSlots.Select(slot => (slot.Id, slot.TrackPosition)).ToArray();

    // RunnerNetworkSync.Awake から Configure が先に呼ばれることがあるため、Awake ではなく初回利用時に取り込む。
    private void SeedFromInspector()
    {
        if (_isSeeded) return;
        _isSeeded = true;
        foreach (Gimmick gimmick in _gimmicks)
        {
            if (gimmick != null && !_registeredGimmicks.Contains(gimmick)) _registeredGimmicks.Add(gimmick);
        }
    }

    /// <summary>ギミックを登録する。接続前の設定(Configure)までに限る。</summary>
    public bool RegisterGimmick(Gimmick gimmick)
    {
        if (gimmick == null || _isConfigured)
        {
            Debug.LogWarning("[発話同期] ギミックの登録は接続前だけ可能です", this);
            return false;
        }

        SeedFromInspector();

        if (!_registeredGimmicks.Contains(gimmick)) _registeredGimmicks.Add(gimmick);
        return true;
    }

    /// <summary>ギミックの登録を解除する。接続前の設定(Configure)までに限る。</summary>
    public bool UnregisterGimmick(Gimmick gimmick)
    {
        if (_isConfigured)
        {
            Debug.LogWarning("[発話同期] ギミックの登録解除は接続前だけ可能です", this);
            return false;
        }

        SeedFromInspector();
        return _registeredGimmicks.Remove(gimmick);
    }

    /// <summary>接続前に設定を検証し、認識語を登録する。</summary>
    public bool Configure(RunnerNetworkSync network, RunnerTrain train, LeaderSwitch leaderSwitch, int capacity)
    {
        _network = network;
        _train = train;
        _leaderSwitch = leaderSwitch;
        SeedFromInspector();
        if (_voiceInput == null || _stage == null || capacity < 2 || capacity > 4 ||
            (_registeredGimmicks.Count == 0 && _spawner == null) || _registeredGimmicks.Count > 64) return false;
        EnsureLoudDetector();

        var calls = new HashSet<string>();
        var words = new List<string>();
        var colors = new List<Color>();
        for (int i = 0; i < capacity; i++)
        {
            if (!leaderSwitch.TryGetColorEntry(i, out Color color, out string callWord) ||
                !AddCallWord(callWord, calls, words)) return false;
            colors.Add(color);
        }
        ulong mask = 0;
        foreach (Gimmick gimmick in _registeredGimmicks)
        {
            string error = null;
            if (gimmick == null || !gimmick.IsConfiguredFor(train, leaderSwitch) ||
                gimmick.GimmickId < 0 || gimmick.GimmickId > 63 ||
                !IsFinite(gimmick.TrackPosition) || !IsFinite(gimmick.StopDistance) ||
                gimmick.TrackPosition < gimmick.StopDistance || gimmick.StopDistance < 0f ||
                gimmick.TrackPosition > _stage.TotalLength ||
                !gimmick.ValidateConditions(colors, out error))
            {
                Debug.LogWarning("[発話同期] ギミックの設定が不正です: " + (gimmick != null ? gimmick.name : "null") + " " + error, this);
                return false;
            }

            gimmick.SetSharedMaxInterval(_voiceInput.MaxGimmickIntervalSeconds);
            ulong bit = 1UL << gimmick.GimmickId;
            if ((mask & bit) != 0) return false;
            mask |= bit;

            var gimmickWords = new List<string>();
            gimmick.CollectRecognitionWords(gimmickWords);
            foreach (string word in gimmickWords)
            {
                if (!RunnerVoiceRequest.IsValid(1, word) || Normalize(word).Length == 0 ||
                    calls.Contains(Normalize(word))) return false;
                words.Add(word);
            }
        }

        if (_spawner != null)
        {
            // 抽選で使われうる言葉を全て登録する（認識の開始後は足せないため）。
            if (!_spawner.IsConfiguredFor(train, leaderSwitch, out string spawnerError) ||
                !_spawner.ValidateSettings(out spawnerError))
            {
                Debug.LogWarning("[発話同期] ランダム配置の設定が不正です: " + spawnerError, this);
                return false;
            }

            var poolWords = new List<string>();
            _spawner.CollectRecognitionWords(poolWords);
            foreach (string word in poolWords)
            {
                if (!RunnerVoiceRequest.IsValid(1, word) || Normalize(word).Length == 0 ||
                    calls.Contains(Normalize(word)))
                {
                    Debug.LogWarning("[発話同期] ランダム配置の言葉が使えません: " + word, this);
                    return false;
                }

                words.Add(word);
            }
        }

        _validGimmickMask = mask;
        _fixedGimmickMask = mask;
        _capacity = capacity;
        _fixedSlots.Clear();
        foreach (Gimmick gimmick in _registeredGimmicks)
        {
            _fixedSlots.Add(new Slot
            {
                Id = gimmick.GimmickId, TrackPosition = gimmick.TrackPosition,
                StopDistance = gimmick.StopDistance, Gimmick = gimmick
            });
        }

        _slots = SortSlots(_fixedSlots);
        if (GetComponent<RunnerGameSync>() != null)
        {
            words.Add(GameStartCondition.Word);
            // ゴール専用語を名前・通常ギミックと競合させない。
            if (words.Any(word => Normalize(word) == ExitPoint.GoalWord)) return false;
            words.Add(ExitPoint.GoalWord);
        }
        foreach (string word in words)
            if (!_vocabulary.RegisterKeyword(word)) return false;
        _voiceInput.SetRecognitionWords(_vocabulary.GetRecognitionWords());
        _isConfigured = true;
        foreach (Slot slot in _fixedSlots) SubscribePresentation(slot.Gimmick);
        return true;
    }

    private void EnsureLoudDetector()
    {
        if (_loudDetector == null) _loudDetector = _voiceInput.GetComponent<LoudVoiceDetector>();
        if (_loudDetector == null) _loudDetector = _voiceInput.gameObject.AddComponent<LoudVoiceDetector>();
        _loudDetector.Bind(_voiceInput);
    }

    private static List<Slot> SortSlots(IEnumerable<Slot> slots) =>
        slots.OrderBy(slot => slot.StopPosition).ThenBy(slot => slot.Id).ToList();

    /// <summary>ホストが配置計画を抽選する。colorSlots は参加者がいる色の番号。</summary>
    public bool TryGeneratePlan(IReadOnlyList<int> colorSlots, ulong roundId, out GimmickPlacementPlan plan, out string error) =>
        TryGeneratePlan(colorSlots, GameRuleSettings.DefaultSectionCount, roundId, out plan, out error);

    public bool TryGeneratePlan(IReadOnlyList<int> colorSlots, int sectionCount, ulong roundId,
        out GimmickPlacementPlan plan, out string error) =>
        TryGeneratePlan(colorSlots, sectionCount, GameDifficulty.Normal, roundId, out plan, out error);

    public bool TryGeneratePlan(IReadOnlyList<int> colorSlots, int sectionCount, GameDifficulty difficulty, ulong roundId,
        out GimmickPlacementPlan plan, out string error)
    {
        plan = null;
        error = "ランダム配置が設定されていません";
        return _isConfigured && _spawner != null &&
            _spawner.TryGeneratePlan(colorSlots, FixedPositions, sectionCount, difficulty, roundId, out plan, out error);
    }

#if UNITY_EDITOR
    public IReadOnlyList<GimmickSpawnEntry> SoloPlacementEntries =>
        _spawner != null ? _spawner.SoloPlacementEntries : Array.Empty<GimmickSpawnEntry>();

    public bool TryGenerateSoloPlan(IReadOnlyList<int> colorSlots, IReadOnlyList<int> entryIndices,
        ulong roundId, out GimmickPlacementPlan plan, out string error)
    {
        plan = null;
        error = "ランダム配置が設定されていません";
        return _isConfigured && _spawner != null &&
            _spawner.TryGenerateSoloPlan(colorSlots, FixedPositions, entryIndices, roundId, out plan, out error);
    }
#endif

    /// <summary>受け取った計画が使えるか確認する。</summary>
    public bool ValidatePlan(GimmickPlacementPlan plan, out string error)
    {
        error = "ランダム配置が設定されていません";
        return _isConfigured && _spawner != null && _spawner.ValidatePlan(plan, _capacity, FixedPositions, out error);
    }

    /// <summary>計画を使い始める。突破状態は空に戻り、固定配置と計画のギミックが道上に並ぶ。</summary>
    public void ApplyPlan(GimmickPlacementPlan plan)
    {
        if (!_isConfigured || _spawner == null || plan == null) return;
        var slots = new List<Slot>(_fixedSlots);
        ulong mask = _fixedGimmickMask;
        foreach (GimmickPlacement item in plan.Items)
        {
            slots.Add(new Slot
            {
                Id = item.Id, TrackPosition = item.TrackPosition,
                StopDistance = _spawner.GetStopDistance(item.EntryIndex)
            });
            mask |= 1UL << item.Id;
        }

        _slots = SortSlots(slots);
        _validGimmickMask = mask;
        _resolvedGimmickMask = 0;
        _finalProgress.Clear();
        _remoteProgress.Clear();
        _spawner.SetPlan(plan);
    }

    /// <summary>確定した参加者一覧を使用して未突破条件を補正する。位置と配置計画は変更しない。</summary>
    internal void RefreshRoster(IReadOnlyList<RunnerSyncSnapshot.Member> members,
        IReadOnlyList<RunnerSyncSnapshot.Member> initialRoster = null)
    {
        if (members == null || members.Count < 2) return;
        var next = members.OrderBy(member => member.JoinNumber).ToArray();
        if (_roundRoster.Length == next.Length &&
            _roundRoster.Select(member => member.ClientId).SequenceEqual(next.Select(member => member.ClientId))) return;
        var ids = new HashSet<ulong>(next.Select(member => member.ClientId));
        var previous = _roundRoster.Length > 0 ? _roundRoster : initialRoster;
        if (previous != null && previous.Any(member => !ids.Contains(member.ClientId))) _hasRosterReduced = true;
        foreach (ulong id in _lastSequenceByClient.Keys.ToArray())
            if (!ids.Contains(id)) _lastSequenceByClient.Remove(id);
        _roundRoster = next;
        // 退出が発生する前は配置・条件を変更しない（選択肢の一部が使えないORも含む）。
        if (!_hasRosterReduced) return;
        foreach (Slot slot in _slots)
        {
            if (slot.Gimmick == null || (_resolvedGimmickMask & (1UL << slot.Id)) != 0) continue;
            PrepareGimmickForRoster(slot.Gimmick);
        }
    }

    // 生成時にも元のPrefab設定・配置上書きを基に同じ補正を行う。
    internal void PrepareGimmickForRoster(Gimmick gimmick)
    {
        if (!_hasRosterReduced || gimmick == null || gimmick.IsResolved || _roundRoster.Length < 2 ||
            (_resolvedGimmickMask & (1UL << gimmick.GimmickId)) != 0) return;
        if (!_rosterAdjustments.TryGetValue(gimmick, out var adjustment))
        {
            adjustment = new GimmickRosterAdjustment();
            _rosterAdjustments.Add(gimmick, adjustment);
        }
        if (adjustment.Apply(gimmick, _roundRoster) && gimmick.gameObject.activeInHierarchy)
            gimmick.ResetProgressForRosterChange();
    }

    /// <summary>スポナーが生成したギミックを登録する。突破済みなら見た目を反映する。</summary>
    public void AttachGimmick(int id, Gimmick gimmick)
    {
        Slot slot = _slots.Find(item => item.Id == id);
        if (slot == null) return;
        if (slot.Gimmick != null) slot.Gimmick.PresentationOccurred -= HandlePresentation;
        slot.Gimmick = gimmick;
        PrepareGimmickForRoster(gimmick);
        SubscribePresentation(gimmick);
        if (gimmick != null && _pendingPresentation.TryGetValue(id, out var pending))
        {
            foreach (var item in pending) DispatchRemotePresentation(gimmick, item);
            _pendingPresentation.Remove(id);
        }
        if (gimmick != null && _remoteProgress.TryGetValue(id, out var progress)) gimmick.ApplyRemoteProgress(progress);
        if (gimmick != null && (_resolvedGimmickMask & (1UL << id)) != 0)
        {
#if UNITY_EDITOR
            if (_network != null && _network.IsSoloMode)
            {
                gimmick.SkipForDebug();
                return;
            }
#endif
            gimmick.ApplyRemoteResolved();
        }
    }

    /// <summary>スポナーが片付けたギミックの参照を外す。番号・位置・突破状態は残る。</summary>
    public void DetachGimmick(int id)
    {
        Slot slot = _slots.Find(item => item.Id == id);
        if (slot != null && !_fixedSlots.Contains(slot))
        {
            if (slot.Gimmick != null)
            {
                slot.Gimmick.PresentationOccurred -= HandlePresentation;
                _rosterAdjustments.Remove(slot.Gimmick);
            }
            slot.Gimmick = null;
        }
    }

    private void SubscribePresentation(Gimmick gimmick)
    {
        if (gimmick == null) return;
        gimmick.PresentationOccurred -= HandlePresentation;
        gimmick.PresentationOccurred += HandlePresentation;
    }

    private void HandlePresentation(Gimmick gimmick, GimmickPresentationPhase phase, int nodeId)
    {
        if (_network == null || !_network.IsHost || !_network.IsPlaying ||
            _presentationSequence == ulong.MaxValue) return;
        _network.SendPresentationEvent(new RunnerGimmickPresentationEvent(
            _network.RoundId, ++_presentationSequence, gimmick.GimmickId, phase, nodeId));
    }

    /// <summary>確定済みの演出通知を順に反映する。生成前のギミックは生成時に反映する。</summary>
    public bool ApplyPresentationEvent(RunnerGimmickPresentationEvent presentationEvent)
    {
        if (!_isConfigured || _network == null || _network.IsHost ||
            presentationEvent.RoundId != _network.RoundId ||
            presentationEvent.Sequence <= _lastRemotePresentationSequence) return false;
        Slot slot = _slots.Find(item => item.Id == presentationEvent.GimmickId);
        if (slot == null) return false;
        _lastRemotePresentationSequence = presentationEvent.Sequence;
        if ((_resolvedGimmickMask & (1UL << slot.Id)) != 0) return false;
        if (slot.Gimmick != null) DispatchRemotePresentation(slot.Gimmick, presentationEvent);
        else
        {
            if (!_pendingPresentation.TryGetValue(slot.Id, out var pending))
                _pendingPresentation[slot.Id] = pending = new List<RunnerGimmickPresentationEvent>();
            pending.Add(presentationEvent);
        }
        return true;
    }

    private static void DispatchRemotePresentation(Gimmick gimmick, RunnerGimmickPresentationEvent item)
    {
        if (item.NodeId >= gimmick.ConditionNodeCount) return;
        gimmick.ApplyRemotePresentation(item.Phase, item.NodeId);
    }

    /// <summary>配置判定に使う、指定担当色の現在の登録名。</summary>
    public string GetPlayerName(int colorSlot)
    {
        if (_network == null || _leaderSwitch == null ||
            !_leaderSwitch.TryGetColorEntry(colorSlot, out _, out string callWord)) return string.Empty;
        foreach (var member in _network.JoinedMembers)
        {
            if (!string.Equals(Normalize(member.CallWord.ToString()), Normalize(callWord), StringComparison.Ordinal))
                continue;
            string name = member.PlayerName.ToString();
            return SpeechVocabularyRegistry.IsPlayerName(name) ? name : string.Empty;
        }
        return string.Empty;
    }

    public SpeechVocabularyRegistry Vocabulary => _vocabulary;

    public System.Threading.Tasks.Task<bool> CanRegisterWordAsync(string word) =>
        _voiceInput.CanRegisterWordAsync(word);

    /// <summary>ホスト確定済みの名簿から動的語彙を再構成する。</summary>
    public void SyncPlayerNames(IReadOnlyList<RunnerSyncSnapshot.Member> members)
    {
        _vocabulary.ClearPlayerNames();
        foreach (var member in members)
        {
            string name = member.PlayerName.ToString();
            if (SpeechVocabularyRegistry.IsPlayerName(name))
                _vocabulary.TrySetPlayerName(member.ClientId, name, out _);
        }
    }
    public bool IsValidMask(ulong mask) => (mask & ~_validGimmickMask) == 0;

    private static bool AddCallWord(string word, HashSet<string> calls, List<string> words)
    {
        if (!RunnerVoiceRequest.IsValid(1, word) || Encoding.UTF8.GetByteCount(word) > 61) return false;
        string normalized = Normalize(word);
        if (normalized.Length == 0 || !calls.Add(normalized)) return false;
        words.Add(word);
        return true;
    }

    private static string Normalize(string word) => new string((word ?? "").Where(c => !char.IsWhiteSpace(c) && c != '！' && c != '!').ToArray());
    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool SameColor(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.01f && Mathf.Abs(a.g - b.g) < 0.01f && Mathf.Abs(a.b - b.b) < 0.01f;

    /// <summary>開始済みのルームだけで認識結果を受け付ける。</summary>
    public void UpdateListening(bool listening)
    {
        if (!_isConfigured || _isListening == listening) return;
        _isListening = listening;
        if (_loudDetector != null) _loudDetector.SetActive(listening);
        if (listening)
        {
            if (!_isWarmedUp) _voiceInput.SetRecognitionWords(_vocabulary.GetRecognitionWords());
            _isWarmedUp = false;
            _voiceInput.Heard += HandleHeard;
            _voiceInput.SetNetworkListening(true);
        }
        else
        {
            _voiceInput.Heard -= HandleHeard;
            _voiceInput.SetNetworkListening(false);
        }
    }

    /// <summary>開始前に音声認識を先に準備する（発話はまだ受け付けない）。IsRecognizerReady で完了を見る。</summary>
    public void WarmUpRecognizer()
    {
        if (!_isConfigured || _isListening || _isWarmedUp) return;
        _voiceInput.SetRecognitionWords(_vocabulary.GetRecognitionWords());
        _isWarmedUp = true;
        _voiceInput.SetNetworkListening(true);
    }

    /// <summary>開始しなかった場合などに、先に準備した音声認識を止める。</summary>
    public void CancelWarmUp()
    {
        if (!_isWarmedUp) return;
        _isWarmedUp = false;
        if (!_isListening) _voiceInput.SetNetworkListening(false);
    }

    private void HandleHeard(VoiceHeard heard)
    {
        if (!VoskKeywordRecognizer.IsLatencyMeasurementEnabled)
        {
            SubmitLocalUtterance(heard.Text, heard.Passion);
            return;
        }
        long start = Stopwatch.GetTimestamp();
        bool submitted = SubmitLocalUtterance(heard.Text, heard.Passion);
        Debug.Log($"[音声遅延] 発話処理 word={heard.Text} submitted={submitted} " +
            $"localDispatch={VoskKeywordRecognizer.Milliseconds(Stopwatch.GetTimestamp() - start):F1}ms", this);
    }

    /// <summary>発話ごとに番号を増やし、認識した言葉だけを送る。</summary>
    public bool SubmitLocalUtterance(string word, float passion)
    {
        if (!_isConfigured || _network == null || !_network.IsConnected || !_network.CanAcceptVoiceInput ||
            _network.IsEnding || _lastLocalSequence == ulong.MaxValue ||
            !RunnerVoiceRequest.IsValid(_lastLocalSequence + 1, word, passion)) return false;
        _lastLocalSequence++;
        if (_network.IsPlaying)
        {
            LocalFeedback = new RunnerVoiceFeedback(_network.RoundId, _lastLocalSequence, -1, RunnerVoiceFeedback.Kind.Recognized);
            LocalFeedbackWord = word;
            LocalFeedbackAt = Time.unscaledTime;
            LocalFeedbackClientId = _network.LocalClientId;
        }
        Debug.Log("[発話同期] 発話 #" + _lastLocalSequence + ": " + word + " (" + (passion * 100f).ToString("F0") + "%)", this);
        return _network.SendVoiceRequest(_lastLocalSequence, word, passion);
    }

    /// <summary>送信元IDから特定された話者だけを受け取る。重複は判定前に除外する。</summary>
    public bool ProcessRequest(ulong clientId, ulong sequence, string word, float passion, RunnerMember speaker) =>
        ProcessRequest(clientId, sequence, word, passion, speaker, out _);

    internal bool ProcessRequest(ulong clientId, ulong sequence, string word, float passion, RunnerMember speaker,
        out RunnerVoiceFeedback feedback)
    {
        feedback = default;
        using var profile = VoskKeywordRecognizer.IsLatencyMeasurementEnabled ? ActionJudge.Auto() : default;
        if (!_isConfigured || _network == null || !_network.IsHost || !_network.CanAcceptVoiceInput || _network.IsEnding ||
            !_train.HasLocalAuthority || !_network.TryGetMember(clientId, out RunnerMember actualSpeaker) ||
            actualSpeaker != speaker || !RunnerVoiceRequest.IsValid(sequence, word, passion)) return false;
        if (_lastSequenceByClient.TryGetValue(clientId, out ulong last) && sequence <= last)
        {
            Debug.Log("[発話同期] 重複または古い発話を拒否: ID " + clientId + " #" + sequence, this);
            return false;
        }
        _lastSequenceByClient[clientId] = sequence;
        Debug.Log("[発話同期] 話者: " + speaker.name + " / #" + sequence + " / " + word + " (" + (passion * 100f).ToString("F0") + "%)", this);

        // 開始待機中の発話は開始条件だけに使い、交代・ギミックへ渡さない。
        if (_network.IsAwaitingStartVoice) return _network.TryAcceptStartWord(clientId, word);

        // 一つの発話を二つの操作に使わない。呼びかけを優先し、残りは停止中の障害物へ渡す。
        if (_leaderSwitch.IsCallWord(word))
        {
            if (_network.RuleSettings.CallMode == LeaderCallMode.NameOnly &&
                !_leaderSwitch.IsNameCallWord(word))
            {
                feedback = new RunnerVoiceFeedback(_network.RoundId, sequence, -1, RunnerVoiceFeedback.Kind.Rejected);
                return false;
            }

            bool switched = _leaderSwitch.TrySwitchTo(word, speaker);
            feedback = new RunnerVoiceFeedback(_network.RoundId, sequence, -1,
                switched ? RunnerVoiceFeedback.Kind.Accepted : RunnerVoiceFeedback.Kind.Rejected);
            return switched;
        }
        Gimmick gimmick = _slots.Select(slot => slot.Gimmick)
            .FirstOrDefault(item => item != null && item.IsWaiting && !item.IsResolved);
        float threshold = _voiceInput != null ? _voiceInput.LoudThresholdPercent : 75f;
        var context = new GimmickContext(word, speaker, _leaderSwitch,
            RunnerVoiceRequest.ClampPassion(passion), threshold);
        if (gimmick == null && _network.TryProcessGoalWord(clientId, context, out var goalResult))
        {
            feedback = new RunnerVoiceFeedback(_network.RoundId, sequence, -1, goalResult);
            return goalResult == RunnerVoiceFeedback.Kind.Accepted || goalResult == RunnerVoiceFeedback.Kind.Completed;
        }
        if (gimmick == null)
        {
            Debug.Log("[発話同期] 無効な呼びかけ、または判定待ちのギミックがありません: " + word, this);
            // 走行中の会話を失敗扱いしない。
            feedback = new RunnerVoiceFeedback(_network.RoundId, sequence, -1, RunnerVoiceFeedback.Kind.NoTarget);
            return false;
        }
        int progressVersion = gimmick.ProgressVersion;
        bool resolved = gimmick.TryResolve(context, out bool accepted, out string reason);
        var result = resolved ? RunnerVoiceFeedback.Kind.Completed : accepted ? RunnerVoiceFeedback.Kind.Accepted :
            RunnerVoiceFeedback.ClassifyFailure(reason, passion * 100f >= threshold);
        feedback = new RunnerVoiceFeedback(_network.RoundId, sequence, gimmick.GimmickId, result);
        if (!resolved)
        {
            // 回数条件などで進捗だけが動いたときも、状態を全端末へ送る。
            return gimmick.ProgressVersion != progressVersion;
        }
        MarkResolved(gimmick);
        return true;
    }

    /// <summary>最も手前にある未突破のギミックだけを停止判定する。</summary>
    public void TickHost(float leaderTrackPosition)
    {
        if (!_isConfigured || _network == null || !_network.IsHost || !_network.IsPlaying || _network.IsEnding) return;
        foreach (Slot slot in _slots)
        {
            if ((_resolvedGimmickMask & (1UL << slot.Id)) != 0) continue;
            // まだ生成されていない（遠い）ギミックは待つ。生成距離は停止距離より大きい。
            Gimmick gimmick = slot.Gimmick;
            if (gimmick != null && !gimmick.IsResolved && !gimmick.IsWaiting) gimmick.TryWaitAtTrackPosition(leaderTrackPosition);
            // 時間切れの初期化は、次に定期送信されるスナップショットで全端末へ届く。
            if (gimmick != null)
            {
                gimmick.TickProgress(Time.time);
                if (gimmick.IsResolved) MarkResolved(gimmick);
            }
            break;
        }
    }

    /// <summary>待機中の1ギミックの条件別進捗。最大32ノードなので従来の送信容量に収まる。</summary>
    private void MarkResolved(Gimmick gimmick)
    {
        _resolvedGimmickMask |= 1UL << gimmick.GimmickId;
        if (!gimmick.GetConditionNodes().Any(node => node is GimmickOrCondition || node is GimmickTimingCondition || node is GimmickParallelCondition)) return;
        _finalProgress.Clear();
        foreach (var item in gimmick.GetNodeProgress())
            if (item.HasProgress) _finalProgress.Add((gimmick.GimmickId, item));
    }

    public void ClearFinalProgress() => _finalProgress.Clear();

    public IReadOnlyList<(int id, GimmickNodeProgress progress)> GetProgress()
    {
        if (_finalProgress.Count > 0) return _finalProgress.ToArray();
        var list = new List<(int, GimmickNodeProgress)>();
        foreach (Slot slot in _slots)
        {
            if ((_resolvedGimmickMask & (1UL << slot.Id)) != 0) continue;
            if (slot.Gimmick != null && slot.Gimmick.IsWaiting)
                foreach (var item in slot.Gimmick.GetNodeProgress())
                    if (item.HasProgress) list.Add((slot.Id, item));
            break;
        }
        return list;
    }

    /// <summary>受け取った進捗が有効なギミック・条件番号に対応するか確認する。</summary>
    public bool IsValidProgress(IReadOnlyList<(int id, GimmickNodeProgress progress)> progress)
    {
        if (progress.Count > GimmickNodeProgress.MaxNodes) return false;
        var ids = new HashSet<(int, int)>();
        foreach ((int id, GimmickNodeProgress item) in progress)
        {
            if (id < 0 || id > 63 || (_validGimmickMask & (1UL << id)) == 0 ||
                item.NodeId < 0 || item.NodeId >= GimmickNodeProgress.MaxNodes ||
                item.Current < 0 || item.Current > GimmickNodeProgress.MaxCount ||
                !IsFinite(item.Elapsed) || item.Elapsed < 0f ||
                !IsFinite(item.TimingRemaining) || item.TimingRemaining < 0f ||
                (!item.HasTiming && (item.IsAccepting || item.IsInitialWait || item.TimingRemaining != 0f)) ||
                (item.IsAccepting && item.IsInitialWait) || item.SpeakerCount < 0 || item.SpeakerCount > _capacity ||
                (item.SpokenMask >> _capacity) != 0 || item.SpokenMask < 0 ||
                !GimmickNodeProgress.ValidateCountColors(item.CountColors, item.Current, _capacity) ||
                !ids.Add((id, item.NodeId)) || !item.HasProgress) return false;
            Slot slot = _slots.Find(s => s.Id == id);
            if (slot != null && slot.Gimmick != null)
            {
                if (item.NodeId >= slot.Gimmick.ConditionNodeCount) return false;
                if (item.HasTiming && (!slot.Gimmick.HasConditionTree ||
                    (!(slot.Gimmick.GetConditionNodes()[item.NodeId] is GimmickTimingCondition) &&
                     !(slot.Gimmick.GetConditionNodes()[item.NodeId] is GimmickSimultaneousCondition)))) return false;
            }
        }
        return true;
    }

    /// <summary>ゲストで条件ごとの表示を更新する。受信に含まれない条件は0に戻す。</summary>
    public void ApplyProgress(IReadOnlyList<(int id, GimmickNodeProgress progress)> progress)
    {
        if (!_isConfigured || _network == null || _network.IsHost || !IsValidProgress(progress)) return;
        // 突破済みの最終進捗は、まだ生成されていない場合にも後で反映できるよう保持する。
        foreach (int id in _remoteProgress.Keys.ToArray())
            if ((_resolvedGimmickMask & (1UL << id)) == 0) _remoteProgress.Remove(id);
        foreach ((int id, GimmickNodeProgress item) in progress)
        {
            if ((_resolvedGimmickMask & (1UL << id)) != 0) continue;
            if (!_remoteProgress.TryGetValue(id, out var list))
            {
                list = new List<GimmickNodeProgress>();
                _remoteProgress[id] = list;
            }
            list.Add(item);
        }
        foreach (Slot slot in _slots)
        {
            if (slot.Gimmick == null) continue;
            IReadOnlyList<GimmickNodeProgress> values = _remoteProgress.TryGetValue(slot.Id, out var list)
                ? list : (IReadOnlyList<GimmickNodeProgress>)Array.Empty<GimmickNodeProgress>();
            slot.Gimmick.ApplyRemoteProgress(values);
        }
    }

    /// <summary>ゲストでは状態を表示に反映するだけで、停止・突破を判定しない。</summary>
    public void ApplyOpenedObstacles(ulong mask)
    {
        if (!_isConfigured || _network == null || _network.IsHost || !IsValidMask(mask) ||
            (_resolvedGimmickMask & ~mask) != 0) return;
        _resolvedGimmickMask = mask;
        foreach (Slot slot in _slots)
            if (slot.Gimmick != null && (mask & (1UL << slot.Id)) != 0) slot.Gimmick.ApplyRemoteResolved();
    }

#if UNITY_EDITOR
    /// <summary>固定・抽選配置を含め、まだ画面外にあるギミックも一覧にする。</summary>
    public IReadOnlyList<(int id, float trackPosition, bool resolved)> GetDebugGimmicks()
    {
        if (_network == null || !_network.IsSoloMode)
            return Array.Empty<(int, float, bool)>();
        return _slots.Select(slot => (slot.Id, slot.TrackPosition,
            (_resolvedGimmickMask & (1UL << slot.Id)) != 0)).ToArray();
    }

    /// <summary>検証用に、対象より前のギミックだけを突破扱いにして停止位置まで進める。</summary>
    public bool TrySkipToGimmick(int gimmickId, out float distance)
    {
        distance = 0f;
        if (!_isConfigured || _network == null || !_network.IsSoloMode || !_network.IsPlaying ||
            !_network.IsHost || _network.IsStarting || _network.IsEnding || !_train.HasLocalAuthority)
            return false;

        Slot target = _slots.Find(slot => slot.Id == gimmickId);
        if (target == null || (_resolvedGimmickMask & (1UL << target.Id)) != 0) return false;
        float leader = _stage.LeaderTrackPosition;
        if (target.StopPosition < leader && (target.Gimmick == null || !target.Gimmick.IsWaiting))
            return false; // 後方へ戻る場合はリスタートから行う。

        float leaderStart = leader - _train.DistanceTravelled;
        distance = Mathf.Max(_train.DistanceTravelled, target.StopPosition - leaderStart);
        if (!_train.TrySetDebugDistance(distance)) return false;

        foreach (Slot slot in _slots)
        {
            if (slot == target) break;
            ulong bit = 1UL << slot.Id;
            if ((_resolvedGimmickMask & bit) != 0) continue;
            _resolvedGimmickMask |= bit;
            if (slot.Gimmick != null) slot.Gimmick.SkipForDebug();
        }

        return true;
    }
#endif

    public void ResetRound() => ResetSession();

    public void ResetSession()
    {
        UpdateListening(false);
        _lastSequenceByClient.Clear();
        foreach (var adjustment in _rosterAdjustments.Values) adjustment.Restore();
        _rosterAdjustments.Clear();
        _roundRoster = Array.Empty<RunnerSyncSnapshot.Member>();
        _hasRosterReduced = false;
        _lastLocalSequence = 0;
        ClearVoiceFeedback();
        _presentationSequence = 0;
        _lastRemotePresentationSequence = 0;
        _pendingPresentation.Clear();
        _resolvedGimmickMask = 0;
        _finalProgress.Clear();
        _remoteProgress.Clear();
        foreach (Slot slot in _slots)
            if (slot.Gimmick != null) slot.Gimmick.ResetNetworkState();
        // 計画のギミックは片付け、固定配置だけに戻す。次の計画は ApplyPlan で入れる。
        if (_spawner != null) _spawner.Clear();
        _slots = SortSlots(_fixedSlots);
        _validGimmickMask = _fixedGimmickMask;
    }

    private void OnDestroy()
    {
        foreach (Slot slot in _slots)
            if (slot.Gimmick != null) slot.Gimmick.PresentationOccurred -= HandlePresentation;
        if (_voiceInput != null)
        {
            _voiceInput.Heard -= HandleHeard;
            _voiceInput.SetNetworkListening(false);
        }
    }
}
