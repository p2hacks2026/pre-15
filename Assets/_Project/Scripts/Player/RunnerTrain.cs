using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 列のロジック。距離・停止・並び順を管理する。ネットワーク時はホストだけが進行を確定する。
/// </summary>
public class RunnerTrain : MonoBehaviour
{
    [Header("設定")]
    [Tooltip("進む速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _speed = 4f;
    [Tooltip("先頭から並ぶ間隔（m）")]
    [SerializeField, Min(0.1f)] private float _spacing = 1.5f;
    [Tooltip("並び順が入れ替わるときの移動時間（秒）")]
    [SerializeField, Min(0f)] private float _swapSeconds = 0.3f;
    [Tooltip("通信管理から列と進行を受け取る。通常のオフライン検証では無効")]
    [SerializeField] private bool _isNetworkControlled;

    [Header("参照")]
    [Tooltip("列に並ぶプレイヤー（2〜4人、最初の並び順。このオブジェクトの子に置く）")]
    [SerializeField] private List<RunnerMember> _members = new List<RunnerMember>();

    private readonly List<RunnerMember> _order = new List<RunnerMember>();
    private readonly HashSet<UnityEngine.Object> _stopRequesters = new HashSet<UnityEngine.Object>();
    private GameFlow _gameFlow;
    private float _maxDistance = float.PositiveInfinity;
    private bool _hasNetworkAuthority;
    private bool _isRemoteStopped = true;

    /// <summary>止まる・進むが切り替わったときに呼ばれる（引数: 止まっているか）。</summary>
    public event Action<bool> StoppedChanged;

    /// <summary>並び順が変わったときに呼ばれる。</summary>
    public event Action OrderChanged;

    /// <summary>進んだ距離（m）。</summary>
    public float DistanceTravelled { get; private set; }

    public bool IsNetworkControlled => _isNetworkControlled;
    public bool HasLocalAuthority => !_isNetworkControlled || _hasNetworkAuthority;
    /// <summary>止まっているか。</summary>
    public bool IsStopped => !HasLocalAuthority ? _isRemoteStopped :
        _stopRequesters.Count > 0 || (_isNetworkControlled && IsAtEnd);

    /// <summary>進める距離の上限に着いたか。</summary>
    public bool IsAtEnd => DistanceTravelled >= _maxDistance;

    /// <summary>進む速さ（m/秒）。</summary>
    public float Speed => _speed;

    /// <summary>先頭から最後尾までの距離（m）。</summary>
    public float Length => Mathf.Max(0, _order.Count - 1) * _spacing;

    /// <summary>今の並び順（先頭が0番目）。</summary>
    public IReadOnlyList<RunnerMember> Order => _order;

    /// <summary>参加順。確認用に「誰を先頭にするか」を指すのに使う。</summary>
    public IReadOnlyList<RunnerMember> Members => _members;

    /// <summary>列の中心（ワールド座標）。並び順が変わっても動かない。</summary>
    public Vector3 CenterPosition
    {
        get
        {
            float centerX = -(Mathf.Max(1, _order.Count) - 1) * _spacing * 0.5f;
            return transform.TransformPoint(new Vector3(centerX, 0f, 0f));
        }
    }

    private void Start()
    {
        // オフライン時だけ従来の固定メンバーで開始する。
        if (!_isNetworkControlled)
        {
            foreach (RunnerMember member in _members)
            {
                if (member != null)
                {
                    _order.Add(member);
                    if (member.transform.parent != transform)
                    {
                        Debug.LogWarning("[列] RunnerMember はこのオブジェクトの子に置いてください: " + member.name, member);
                    }
                }
            }
            if (_order.Count < 2 || _order.Count > 4)
            {
                Debug.LogWarning("[列] プレイヤーは2〜4人にしてください。今は " + _order.Count + " 人です。", this);
            }
            ApplySlots(true);
        }

        _gameFlow = FindAnyObjectByType<GameFlow>();
        if (_gameFlow != null)
        {
            _gameFlow.Finished += HandleGameFinished;
        }
    }

    private void OnDestroy()
    {
        if (_gameFlow != null)
        {
            _gameFlow.Finished -= HandleGameFinished;
        }
    }

    private void Update()
    {
        if (!HasLocalAuthority || IsStopped || IsAtEnd)
        {
            return;
        }
        bool wasStopped = IsStopped;
        DistanceTravelled = Mathf.Min(DistanceTravelled + _speed * Time.deltaTime, _maxDistance);
        NotifyStoppedChanged(wasStopped);
    }

    /// <summary>停止要求を追加する。全要求が解除されるまで停止する。</summary>
    public void Stop(UnityEngine.Object requester)
    {
        if (!HasLocalAuthority || requester == null) return;
        bool wasStopped = IsStopped;
        if (_stopRequesters.Add(requester)) NotifyStoppedChanged(wasStopped);
    }

    /// <summary>停止要求を取り下げる。</summary>
    public void Resume(UnityEngine.Object requester)
    {
        if (!HasLocalAuthority || requester == null) return;
        bool wasStopped = IsStopped;
        if (_stopRequesters.Remove(requester)) NotifyStoppedChanged(wasStopped);
    }

    /// <summary>指定したプレイヤーを先頭へ移す。列にいない人・既に先頭の人なら何もしない。</summary>
    public void MoveToFront(RunnerMember member)
    {
        if (!HasLocalAuthority) return;
        int index = _order.IndexOf(member);
        if (index <= 0) return;
        _order.RemoveAt(index);
        _order.Insert(0, member);
        ApplySlots(false);
        OrderChanged?.Invoke();
    }

    /// <summary>進める距離の上限（m）を決める。ステージの長さに合わせて呼ぶ。</summary>
    public void SetMaxDistance(float maxDistance)
    {
        bool wasStopped = IsStopped;
        _maxDistance = Mathf.Max(0f, maxDistance);
        DistanceTravelled = Mathf.Min(DistanceTravelled, _maxDistance);
        NotifyStoppedChanged(wasStopped);
    }

    /// <summary>接続成立後、ホストの進行権限を有効化する。待機中は停止する。</summary>
    public void ConfigureNetworkHost(UnityEngine.Object waitingRequester)
    {
        if (!_isNetworkControlled || waitingRequester == null || _hasNetworkAuthority) return;
        bool wasStopped = IsStopped;
        _stopRequesters.Clear();
        _stopRequesters.Add(waitingRequester);
        _hasNetworkAuthority = true;
        NotifyStoppedChanged(wasStopped);
    }

    /// <summary>参加順と列順をまとめて置き換える。呼び出し側が対応する表示を管理する。</summary>
    public void ApplyNetworkRoster(IReadOnlyList<RunnerMember> members, IReadOnlyList<RunnerMember> order, bool immediate)
    {
        if (!_isNetworkControlled || members == null || order == null || members.Count != order.Count) return;
        var memberSet = new HashSet<RunnerMember>(members);
        var orderSet = new HashSet<RunnerMember>(order);
        if (memberSet.Contains(null) || memberSet.Count != members.Count ||
            orderSet.Count != order.Count || !memberSet.SetEquals(orderSet)) return;
        if (SameOrder(_members, members) && SameOrder(_order, order))
        {
            if (immediate) ApplySlots(true);
            return;
        }
        var oldMembers = new HashSet<RunnerMember>(_members);
        _members.Clear();
        _members.AddRange(members);
        _order.Clear();
        _order.AddRange(order);
        for (int i = 0; i < _order.Count; i++)
        {
            RunnerMember member = _order[i];
            bool isNew = !oldMembers.Contains(member);
            // 同じスロットの補間を毎回やり直さない。
            if (immediate || isNew || member.Slot != i)
                member.SetSlot(i, _spacing, _swapSeconds, immediate || isNew);
        }
        OrderChanged?.Invoke();
    }

    /// <summary>ゲスト側の表示距離・停止状態を更新する。ローカル進行は行わない。</summary>
    public void ApplyRemoteProgress(float distance, bool stopped)
    {
        if (!_isNetworkControlled || HasLocalAuthority || float.IsNaN(distance) || float.IsInfinity(distance)) return;
        bool wasStopped = IsStopped;
        DistanceTravelled = Mathf.Clamp(distance, 0f, _maxDistance);
        _isRemoteStopped = stopped;
        NotifyStoppedChanged(wasStopped);
    }

#if UNITY_EDITOR
    /// <summary>ソロ検証からのみ使用する。後退・範囲外への移動は許可しない。</summary>
    public bool TrySetDebugDistance(float distance)
    {
        if (!_isNetworkControlled || !HasLocalAuthority || float.IsNaN(distance) ||
            float.IsInfinity(distance) || distance < DistanceTravelled || distance > _maxDistance)
            return false;
        bool wasStopped = IsStopped;
        DistanceTravelled = distance;
        NotifyStoppedChanged(wasStopped);
        return true;
    }
#endif

    /// <summary>接続・参加者を保ったまま、距離と停止要求を初期化する。</summary>
    public void ResetRound()
    {
        if (!_isNetworkControlled) return;
        bool wasStopped = IsStopped;
        DistanceTravelled = 0f;
        _stopRequesters.Clear();
        _isRemoteStopped = true;
        ApplySlots(true);
        NotifyStoppedChanged(wasStopped);
    }

    /// <summary>通信ルーム終了時にのみ使用する。ステージの長さ設定は維持する。</summary>
    public void ResetNetworkState()
    {
        if (!_isNetworkControlled) return;
        bool wasStopped = IsStopped;
        bool hadOrder = _order.Count != 0 || _members.Count != 0;
        _hasNetworkAuthority = false;
        _isRemoteStopped = true;
        _stopRequesters.Clear();
        DistanceTravelled = 0f;
        _members.Clear();
        _order.Clear();
        NotifyStoppedChanged(wasStopped);
        if (hadOrder) OrderChanged?.Invoke();
    }

    private static bool SameOrder(IReadOnlyList<RunnerMember> a, IReadOnlyList<RunnerMember> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
        return true;
    }

    private void NotifyStoppedChanged(bool wasStopped)
    {
        if (wasStopped != IsStopped) StoppedChanged?.Invoke(IsStopped);
    }

    private void ApplySlots(bool immediate)
    {
        for (int i = 0; i < _order.Count; i++)
            _order[i].SetSlot(i, _spacing, _swapSeconds, immediate);
    }

    private void HandleGameFinished(GameState state)
    {
        Stop(this);
    }
}
