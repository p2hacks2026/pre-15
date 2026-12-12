using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ギミック共通基盤の本体。列の先頭が近づくと列を止め、付けられた条件をすべて満たす発話で突破して列を再開する。
/// 条件は GimmickCondition、突破演出は GimmickEffect として同じGameObjectに付ける。
/// 位置は「列の先頭からギミックまでの距離」で測る。
/// </summary>
public class Gimmick : MonoBehaviour
{
    [Header("設定")]
    [Tooltip("列の先頭がこの距離（m）まで近づいたら列を止める")]
    [SerializeField, Min(0f)] private float _stopDistance = 2f;
    [Tooltip("通信時のギミック番号（0〜63、ステージ内で重複不可）")]
    [SerializeField, Range(0, 63)] private int _gimmickId;
    [Tooltip("通信時の位置（ステージ原点からのm）")]
    [SerializeField, Min(0f)] private float _trackPosition;

    [Header("条件ツリー（空なら移行前の条件を使用）")]
    [SerializeReference] private GimmickConditionNode _conditionRoot;

    [Header("参照")]
    [SerializeField] private RunnerTrain _train;
    [Tooltip("担当色と先頭の確認に使う")]
    [SerializeField] private LeaderSwitch _leaderSwitch;
    [Tooltip("声の入口。空ならキー確認だけ動く")]
    [SerializeField] private VoiceAbilityInput _voiceInput;
    [Tooltip("マイクの声を言ったことにする人。空なら今の先頭")]
    [SerializeField] private RunnerMember _localSpeaker;

    // 個体ごとの実行時の状態（設定とは分ける）
    private readonly GimmickState _state = new GimmickState();
    private GimmickCondition[] _conditions;
    private GimmickEffect[] _effects;
    private GimmickProgressCondition _progress;
    private GameFlow _gameFlow;
    private GimmickConditionEvaluator _evaluator;
    private float? _sharedMaxInterval;
    private readonly Dictionary<int, GimmickNodeProgress> _presentationProgress = new();

    /// <summary>判定側で確定した演出通知。ゲストでは発行しない。</summary>
    public event Action<Gimmick, GimmickPresentationPhase, int> PresentationOccurred;

    public GimmickConditionNode ConditionRoot => _conditionRoot;
    public bool HasConditionTree => _conditionRoot != null;
    public GimmickEvaluationContext EvaluationContext => HasConditionTree ? Evaluator.Shared : null;

    private GimmickConditionEvaluator Evaluator => _evaluator ??= new GimmickConditionEvaluator(
        _conditionRoot, _sharedMaxInterval ?? (_voiceInput != null
            ? _voiceInput.MaxGimmickIntervalSeconds : VoiceSettings.DefaultMaxGimmickIntervalSeconds), this);

    /// <summary>固定配置にもゲーム全体の声の設定を渡す。音声入口が未設定でも共通値を使う。</summary>
    public void SetSharedMaxInterval(float seconds)
    {
        _sharedMaxInterval = seconds;
        _evaluator?.SetMaxInterval(seconds);
    }

    /// <summary>移行用。設定の差し替えは生成前または編集時だけ行う。</summary>
    public void SetConditionRoot(GimmickConditionNode root)
    {
        _conditionRoot = root;
        _evaluator = null;
    }

    /// <summary>設定の番号は通信の進捗番号と共通。</summary>
    public IReadOnlyList<GimmickConditionNode> GetConditionNodes()
    {
        return HasConditionTree && GimmickConditionEvaluator.TryFlatten(_conditionRoot, out var nodes, out _)
            ? nodes : (IReadOnlyList<GimmickConditionNode>)Array.Empty<GimmickConditionNode>();
    }

    public IReadOnlyList<GimmickNodeProgress> GetNodeProgress()
    {
        if (HasConditionTree) return Evaluator.GetProgress();
        if (Progress == null) return Array.Empty<GimmickNodeProgress>();
        return new[] { new GimmickNodeProgress(0, Progress.Current, Progress.Current > 0 && !Progress.IsComplete,
            Progress.IsComplete, 0f, 0, countColors: Progress is CountCondition count ? count.CountColors : 0u) };
    }

    public void ApplyRemoteProgress(IReadOnlyList<GimmickNodeProgress> progress)
    {
        if (_state.IsResolved) return;
        if (HasConditionTree)
        {
            if (Evaluator.ApplyRemoteProgress(progress)) HandleProgressChanged();
        }
        else
        {
            int current = 0;
            uint countColors = 0;
            foreach (var item in progress)
                if (item.NodeId == 0) { current = item.Current; countColors = item.CountColors; break; }
            if (Progress is CountCondition count) count.ApplyRemote(current, countColors);
            else ApplyRemoteProgress(current);
        }
    }

    public int ConditionNodeCount => HasConditionTree ? GetConditionNodes().Count : (Progress != null ? 1 : 0);


    /// <summary>突破したときに呼ばれる。</summary>
    public event Action<Gimmick> Resolved;

    /// <summary>初期状態へ戻したときに呼ばれる。</summary>
    public event Action ViewReset;

    /// <summary>進捗付き条件の進捗が変わったときに呼ばれる。</summary>
    public event Action ProgressChanged;

    /// <summary>新構造で発話を評価したときの表示用通知（判定する端末だけ）。</summary>
    public event Action<GimmickContext, bool> SpeechEvaluated;

    internal GimmickSpeechCondition LastEvaluatedVolumeCondition =>
        HasConditionTree ? Evaluator.LastEvaluatedVolumeCondition : null;

    public int GimmickId => _gimmickId;
    public float TrackPosition => _trackPosition;
    public float StopDistance => _stopDistance;
    public bool IsNetworkControlled => _train != null && _train.IsNetworkControlled;
    public bool IsWaiting => _state.IsWaiting;
    public bool IsResolved => _state.IsResolved;

    /// <summary>進捗付き条件(回数条件など)。なければ null。</summary>
    public GimmickProgressCondition Progress => HasConditionTree ? null : (_progress ??= GetComponent<GimmickProgressCondition>());

    /// <summary>進捗付き条件のいまの進捗。なければ 0。</summary>
    public int ProgressCurrent => HasConditionTree ? (Evaluator.Root?.Current ?? 0) : (Progress != null ? Progress.Current : 0);

    /// <summary>進捗が変わるたびに増える番号。判定の前後で比べて、進捗が動いたかを知る。</summary>
    public int ProgressVersion { get; private set; }

    /// <summary>判定時の参加人数(列のメンバー数)。列がなければ 0。</summary>
    public int ParticipantCount => _train != null ? _train.Members.Count : 0;

    /// <summary>発話者の担当色の番号(0〜3)。見つからなければ -1。人の識別と、発話済みの表示に使う。</summary>
    public string DescribeRoleMembers(int mask)
    {
        var labels = new List<string>();
        for (int i = 0; i < GimmickConditionNode.MaxPeople; i++)
        {
            if ((mask & (1 << i)) == 0) continue;
            if (_leaderSwitch != null && _leaderSwitch.TryGetColorEntry(i, out Color color, out string callWord))
                labels.Add("<color=#" + ColorUtility.ToHtmlStringRGB(color) + ">" + callWord + "</color>");
            else labels.Add((i + 1) + "番");
        }
        return labels.Count == 0 ? "なし" : string.Join("・", labels);
    }

    public int GetColorIndex(RunnerMember member)
    {
        RunnerIdentity identity = member != null && _leaderSwitch != null ? _leaderSwitch.GetIdentity(member) : null;
        if (identity == null) return -1;
        for (int i = 0; i < GimmickConditionNode.MaxPeople; i++)
        {
            if (_leaderSwitch.TryGetColorEntry(i, out Color color, out _) &&
                GimmickSpeechCondition.SameColor(color, identity.Color)) return i;
        }

        return -1;
    }

    /// <summary>
    /// ランダム配置で生成した直後に、参照・番号・位置を入れる。Awakeより前（非アクティブな親の下）で呼ぶこと。
    /// </summary>
    public void Setup(RunnerTrain train, LeaderSwitch leaderSwitch, VoiceAbilityInput voiceInput, int gimmickId, float trackPosition)
    {
        _train = train;
        _leaderSwitch = leaderSwitch;
        _voiceInput = voiceInput;
        _gimmickId = Mathf.Clamp(gimmickId, 0, 63);
        _trackPosition = Mathf.Max(0f, trackPosition);
    }

    // Awakeから呼ばれるため、OnEnableの実行済み状態ではなくシーンの有効設定を確認する。
    public bool IsConfiguredFor(RunnerTrain train, LeaderSwitch leaderSwitch) =>
        _train == train && _leaderSwitch == leaderSwitch && IsNetworkControlled &&
        enabled && gameObject.activeInHierarchy;

    // 他のAwakeから先に呼ばれても使えるよう、初回利用時に取得する。
    private GimmickCondition[] Conditions => _conditions ??= GetComponents<GimmickCondition>();
    private GimmickEffect[] Effects => _effects ??= GetComponents<GimmickEffect>();

    /// <summary>付けられた条件の認識語を集める。</summary>
    public void CollectRecognitionWords(List<string> words)
    {
        if (HasConditionTree)
        {
            foreach (var node in GetConditionNodes()) node.CollectRecognitionWords(words);
            return;
        }

        foreach (GimmickCondition condition in Conditions)
        {
            if (condition != null) condition.CollectRecognitionWords(words);
        }
    }

    /// <summary>付けられた条件の設定が使えるか確認する。</summary>
    public bool ValidateConditions(IReadOnlyList<Color> colors, out string error)
    {
        if (HasConditionTree)
        {
            if (!GimmickConditionEvaluator.TryFlatten(_conditionRoot, out var nodes, out error)) return false;
            if (!GimmickRoleCondition.ValidateRoles(_conditionRoot, colors.Count, out string roleError))
                Debug.LogWarning("[ギミック] " + roleError, this);
            foreach (var node in nodes)
            {
                if (node.RequiredCount == 0)
                    Debug.LogWarning("[ギミック] 上限なしの条件は回数による完了判定では成立しません。継続条件として使用してください", this);
                if (node is GimmickSpeechCondition speech && speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color)
                {
                    bool found = false;
                    foreach (Color color in colors) found |= GimmickSpeechCondition.SameColor(color, speech.RequiredColor);
                    if (!found) Debug.LogWarning("[ギミック] 担当色の参加者がいません", this);
                }
                WarnPeople(node, colors.Count);
            }
            error = null;
            return true;
        }

        int progressCount = 0;
        foreach (GimmickCondition condition in Conditions)
        {
            if (condition is GimmickProgressCondition) progressCount++;
            if (condition != null && !condition.Validate(colors, out error)) return false;
        }

        if (progressCount > 1)
        {
            error = "進捗付き条件(回数条件など)は1つのギミックに1つまでです";
            return false;
        }

        error = null;
        return true;
    }

    // 人数条件が成立しえない設定を警告する(止めはしない)。
    private void WarnPeople(GimmickConditionNode node, int participants)
    {
        if (!node.HasPeopleCondition) return;
        int required = node.RequiredPeople(participants);
        if (required > participants)
        {
            Debug.LogWarning("[ギミック] 必要人数(" + required + "人)が参加できる人数(" + participants + "人)を超えています", this);
            return;
        }

        int max = MaxSpeakers(node, participants);
        if (max < required)
        {
            Debug.LogWarning("[ギミック] 担当が固定されているため、別の人が足りず人数条件を満たせません(必要 " +
                required + "人、発話できるのは最大 " + max + "人)", this);
        }
    }

    /// <summary>そのノード以下で発話できる人数の上限。ORでも途中の発話や複数周期の話者を合算するため、全選択肢の担当を数える。</summary>
    public static int MaxSpeakers(GimmickConditionNode node, int participants)
    {
        var keys = new HashSet<string>();
        return CollectFixedSpeakers(node, keys) ? Mathf.Min(keys.Count, participants) : participants;
    }

    // 以下の言葉がすべて担当固定なら true を返し、固定された担当の種類を keys に集める。
    private static bool CollectFixedSpeakers(GimmickConditionNode node, HashSet<string> keys)
    {
        if (node.Children.Count == 0)
        {
            if (!(node is GimmickSpeechCondition speech)) return false;
            switch (speech.Speaker)
            {
                case GimmickSpeechCondition.SpeakerMode.Color:
                    keys.Add("color:" + ColorUtility.ToHtmlStringRGB(speech.RequiredColor));
                    return true;
                case GimmickSpeechCondition.SpeakerMode.CallWord:
                    keys.Add("call:" + GimmickText.Normalize(speech.SpeakerKey));
                    return true;
                default:
                    return false;
            }
        }

        foreach (GimmickConditionNode child in node.Children)
        {
            if (!CollectFixedSpeakers(child, keys)) return false;
        }

        return true;
    }

    private void Awake()
    {
        if (HasConditionTree && !Evaluator.IsValid)
            Debug.LogWarning("[ギミック] 条件ツリーの設定を確認してください", this);
        if (Progress != null) Progress.ProgressChanged += HandleProgressChanged;
        _gameFlow = FindAnyObjectByType<GameFlow>();
        if (_train == null || _leaderSwitch == null)
        {
            Debug.LogWarning("[ギミック] RunnerTrain または LeaderSwitch が設定されていません", this);
            return;
        }

        if (IsNetworkControlled)
        {
            // 通信時はStage直下に置き、道上の位置から表示位置を決める。
            Vector3 position = transform.localPosition;
            position.x = _trackPosition;
            transform.localPosition = position;
        }
        else if (_voiceInput != null)
        {
            var words = new List<string>();
            CollectRecognitionWords(words);
            _voiceInput.AddExtraWords(words);
        }
    }

    private void Start()
    {
        // 通信時の担当色は接続後に確定する。
        if (_train == null || _leaderSwitch == null || IsNetworkControlled) return;

        var colors = new List<Color>();
        foreach (RunnerMember member in _train.Members)
        {
            RunnerIdentity identity = _leaderSwitch.GetIdentity(member);
            if (identity != null) colors.Add(identity.Color);
        }

        if (!ValidateConditions(colors, out string error))
        {
            Debug.LogWarning("[ギミック] 条件の設定を確認してください: " + error, this);
        }
    }

    private void OnEnable()
    {
        if (!IsNetworkControlled && _voiceInput != null)
        {
            _voiceInput.Heard += HandleHeard;
        }
    }

    private void OnDestroy()
    {
        if (_progress != null) _progress.ProgressChanged -= HandleProgressChanged;
    }

    private void OnDisable()
    {
        if (_voiceInput != null)
        {
            _voiceInput.Heard -= HandleHeard;
        }

        if (_state.IsWaiting && _train != null)
        {
            _train.Resume(this);
            _state.IsWaiting = false;
        }
    }

    private void Update()
    {
        // 通信なしでは、待っている間の時間切れをここで確認する。
        if (!IsNetworkControlled && _state.IsWaiting) TickProgress(Time.time);

        if (IsNetworkControlled || _state.IsResolved || _state.IsWaiting || _train == null ||
            (_gameFlow != null && _gameFlow.CurrentState != GameState.Playing))
        {
            return;
        }

        // 列の先頭からギミックまでの距離（進行方向が正）
        float gap = _train.transform.InverseTransformPoint(transform.position).x;
        if (gap > _stopDistance || gap < 0f)
        {
            return;
        }

        BeginWaiting();
    }

    /// <summary>通信時はホストが道上の位置だけで停止を判断する。</summary>
    public bool TryWaitAtTrackPosition(float leaderTrackPosition)
    {
        if (!IsNetworkControlled || !_train.HasLocalAuthority || _state.IsResolved || _state.IsWaiting ||
            (_gameFlow != null && _gameFlow.CurrentState != GameState.Playing) ||
            float.IsNaN(leaderTrackPosition) || float.IsInfinity(leaderTrackPosition) ||
            leaderTrackPosition < _trackPosition - _stopDistance) return false;
        BeginWaiting();
        return true;
    }

    private void BeginWaiting()
    {
        _state.IsWaiting = true;
        _train.Stop(this);
        if (HasConditionTree && Evaluator.BeginTiming(Time.time)) HandleProgressChanged();
        Debug.Log("[ギミック] 止まりました。条件を満たす発話を待っています", this);
        NotifyPresentation(GimmickPresentationPhase.Waiting);
    }

    /// <summary>ゲストでは確定済みの見た目だけを一度反映する。</summary>
    public void ApplyRemoteResolved()
    {
        if (!IsNetworkControlled || _train.HasLocalAuthority || _state.IsResolved) return;
        _state.IsResolved = true;
        _state.IsWaiting = false;
        PlayEffects();
        Resolved?.Invoke(this);
    }

    /// <summary>退出で条件が変わった時だけ進捗を初期化する。停止要求と突破状態は維持する。</summary>
    internal void ResetProgressForRosterChange()
    {
        if (_state.IsResolved) return;
        _presentationProgress.Clear();
        if (HasConditionTree)
        {
            Evaluator.Reset();
            if (_state.IsWaiting && _train != null && _train.HasLocalAuthority)
                Evaluator.BeginTiming(Time.time);
        }
        else if (Progress != null) Progress.ResetProgress();
        // 達成演出を再発行せず、条件表示と進捗だけを更新する。
        foreach (GimmickNodeProgress item in GetNodeProgress())
            _presentationProgress[item.NodeId] = item;
        ProgressVersion++;
        ProgressChanged?.Invoke();
    }

    /// <summary>通信ルーム終了時だけギミックを初期状態へ戻す。</summary>
    public void ResetNetworkState()
    {
        if (!IsNetworkControlled) return;
        if (_state.IsWaiting) _train.Resume(this);
        _state.Reset();
        _presentationProgress.Clear();
        if (HasConditionTree)
        {
            Evaluator.Reset();
            HandleProgressChanged();
        }
        else if (Progress != null) Progress.ResetProgress();
        foreach (GimmickEffect effect in Effects)
        {
            if (effect != null) effect.ResetEffect();
        }

        ViewReset?.Invoke();
    }

    /// <summary>
    /// 発話を受け取り、条件をすべて満たせば突破する。突破したら true。
    /// 止まっていないとき・突破後は何もしない。満たさない理由はConsoleに出す。
    /// </summary>
    public bool TryResolve(GimmickContext context) => TryResolve(context, out _, out _);

    /// <summary>従来の突破判定に加えて、この発話の受理と拒否理由を返す。</summary>
    public bool TryResolve(GimmickContext context, out bool accepted, out string reason)
    {
        accepted = false;
        reason = null;
        if (_train == null || !_train.HasLocalAuthority || !_state.IsWaiting || _state.IsResolved ||
            (_gameFlow != null && _gameFlow.CurrentState != GameState.Playing))
        {
            return false;
        }

        if (HasConditionTree)
        {
            float now = Time.time;
            bool changed = Evaluator.Tick(now);
            if (Evaluator.DidExpireDuringTick)
                Debug.Log("[ギミック] 時間切れのため条件を初期化しました", this);
            accepted = Evaluator.Advance(context, now, out reason);
            if (changed || accepted) HandleProgressChanged();
            SpeechEvaluated?.Invoke(context, accepted);
            if (!Evaluator.IsComplete)
            {
                if (!accepted) Debug.Log("[ギミック] 突破しません: " + reason, this);
                return false;
            }
            Resolve(context.Text);
            return true;
        }

        // 移行前の条件の互換処理。通常の条件を先に確認する。
        foreach (GimmickCondition condition in Conditions)
        {
            if (condition is GimmickProgressCondition) continue;
            if (condition != null && !condition.IsSatisfied(context, out reason))
            {
                Debug.Log("[ギミック] 突破しません: " + reason, this);
                return false;
            }
        }

        if (Progress != null && !Progress.TryAdvance(context, Time.time, out reason))
        {
            // 旧回数条件は、受理しても必要回数に達するまではfalseを返す。
            accepted = Progress is CountCondition;
            Debug.Log("[ギミック] 突破しません: " + reason, this);
            return false;
        }

        accepted = true;
        Resolve(context.Text);
        return true;
    }

    private void Resolve(string word)
    {
        // 移行前の単発条件は進捗ノードを持たない。
        if (!HasConditionTree && Progress == null)
            NotifyPresentation(GimmickPresentationPhase.ConditionCompleted);
        _state.IsResolved = true;
        _state.IsWaiting = false;
        _train.Resume(this);
        Debug.Log("[ギミック] 突破しました: 「" + word + "」", this);
        PlayEffects();
        Resolved?.Invoke(this);
    }

#if UNITY_EDITOR
    /// <summary>ソロ検証で手前のギミックをスキップする。通常の発話条件は変更しない。</summary>
    public void SkipForDebug()
    {
        if (!IsNetworkControlled || !_train.HasLocalAuthority || _state.IsResolved) return;
        _state.IsResolved = true;
        _state.IsWaiting = false;
        _train.Resume(this);
        PlayEffects();
        Resolved?.Invoke(this);
    }
#endif

    /// <summary>待っている間の時間切れを確認する。進捗を初期化したら true。判定する端末だけで呼ぶ。</summary>
    public bool TickProgress(float now)
    {
        if (!_state.IsWaiting || _state.IsResolved || _train == null || !_train.HasLocalAuthority) return false;
        if (!HasConditionTree) return Progress != null && Progress.Tick(now);
        bool changed = Evaluator.Tick(now);
        if (Evaluator.DidExpireDuringTick)
            Debug.Log("[ギミック] 時間切れのため条件を初期化しました", this);
        if (changed) HandleProgressChanged();
        if (Evaluator.IsComplete) Resolve("");
        return changed;
    }

    /// <summary>ゲストなどで、受け取った進捗を表示に反映する。</summary>
    public void ApplyRemoteProgress(int current)
    {
        if (Progress != null && !_state.IsResolved) Progress.ApplyRemote(current);
    }

    private void HandleProgressChanged()
    {
        ProgressVersion++;
        ProgressChanged?.Invoke();

        if (_train == null || !_train.HasLocalAuthority || !_state.IsWaiting || _state.IsResolved) return;
        bool changed = false;
        var completed = new List<int>();
        foreach (GimmickNodeProgress next in GetNodeProgress())
        {
            _presentationProgress.TryGetValue(next.NodeId, out GimmickNodeProgress previous);
            // 経過時間だけの変化は一度きりの演出の対象にしない。
            if (next.Current != previous.Current || next.IsActive != previous.IsActive ||
                next.IsComplete != previous.IsComplete || next.SpeakerCount != previous.SpeakerCount ||
                next.SpokenMask != previous.SpokenMask) changed = true;
            if (next.IsComplete && !previous.IsComplete) completed.Add(next.NodeId);
            _presentationProgress[next.NodeId] = next;
        }
        if (changed) NotifyPresentation(GimmickPresentationPhase.ProgressChanged);
        foreach (int nodeId in completed)
            NotifyPresentation(GimmickPresentationPhase.ConditionCompleted, nodeId);
    }

    private void NotifyPresentation(GimmickPresentationPhase phase, int nodeId = -1)
    {
        DispatchPresentation(phase, nodeId);
        PresentationOccurred?.Invoke(this, phase, nodeId);
    }

    /// <summary>ゲストでは演出だけを実行し、列や条件の状態は変更しない。</summary>
    public void ApplyRemotePresentation(GimmickPresentationPhase phase, int nodeId = -1)
    {
        if (!IsNetworkControlled || _train.HasLocalAuthority || _state.IsResolved) return;
        DispatchPresentation(phase, nodeId);
    }

    private void DispatchPresentation(GimmickPresentationPhase phase, int nodeId)
    {
        foreach (GimmickEffect effect in Effects)
        {
            if (effect == null || !effect.isActiveAndEnabled) continue;
            switch (phase)
            {
                case GimmickPresentationPhase.Waiting: effect.OnWaiting(); break;
                case GimmickPresentationPhase.ProgressChanged: effect.OnProgressChanged(); break;
                case GimmickPresentationPhase.ConditionCompleted: effect.OnConditionCompleted(nodeId); break;
            }
        }
    }

    /// <summary>マイクの声を言ったことにする人を決める。null なら今の先頭。</summary>
    public void SetLocalSpeaker(RunnerMember member)
    {
        _localSpeaker = member;
    }

    private void PlayEffects()
    {
        foreach (GimmickEffect effect in Effects)
        {
            if (effect != null) effect.Play();
        }
    }

    private void HandleHeard(VoiceHeard heard)
    {
        if (IsNetworkControlled || _leaderSwitch == null) return;
        RunnerMember speaker = _localSpeaker != null ? _localSpeaker : _leaderSwitch.Leader;
        TryResolve(new GimmickContext(heard.Text, speaker, _leaderSwitch, heard.Passion,
            _voiceInput != null ? _voiceInput.LoudThresholdPercent : 75f));
    }
}
