using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 列（隊列）のロジック。「進んだ距離」を一定の速さで増やし、並び順と止まる・進むを管理する。
/// プレイヤーとカメラは動かさない。ステージを流す・見た目の並びは受け取る側（StageGenerator・RunnerMember）が行う。
/// 子に RunnerMember を置き、このオブジェクトの +X 方向が進行方向。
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

    [Header("参照")]
    [Tooltip("列に並ぶプレイヤー（2〜4人、最初の並び順。このオブジェクトの子に置く）")]
    [SerializeField] private List<RunnerMember> _members = new List<RunnerMember>();

    private readonly List<RunnerMember> _order = new List<RunnerMember>();
    private readonly HashSet<UnityEngine.Object> _stopRequesters = new HashSet<UnityEngine.Object>();
    private GameFlow _gameFlow;
    private float _maxDistance = float.PositiveInfinity;

    /// <summary>止まる・進むが切り替わったときに呼ばれる（引数: 止まっているか）。</summary>
    public event Action<bool> StoppedChanged;

    /// <summary>並び順が変わったときに呼ばれる。</summary>
    public event Action OrderChanged;

    /// <summary>進んだ距離（m）。</summary>
    public float DistanceTravelled { get; private set; }

    /// <summary>止まっているか。</summary>
    public bool IsStopped => _stopRequesters.Count > 0;

    /// <summary>進める距離の上限に着いたか。</summary>
    public bool IsAtEnd => DistanceTravelled >= _maxDistance;

    /// <summary>進む速さ（m/秒）。</summary>
    public float Speed => _speed;

    /// <summary>今の並び順（先頭が0番目）。</summary>
    public IReadOnlyList<RunnerMember> Order => _order;

    /// <summary>最初に登録された並び順。確認用に「誰を先頭にするか」を指すのに使う。</summary>
    public IReadOnlyList<RunnerMember> Members => _members;

    /// <summary>列の長さ（m）。先頭から最後尾までの間隔の合計。</summary>
    public float Length => Mathf.Max(0, _order.Count - 1) * _spacing;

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
        if (IsStopped || IsAtEnd)
        {
            return;
        }

        DistanceTravelled = Mathf.Min(DistanceTravelled + _speed * Time.deltaTime, _maxDistance);
    }

    /// <summary>
    /// 列を止めるよう頼む。頼んだ相手ごとに覚え、全員が解除するまで止まったままになる。
    /// </summary>
    public void Stop(UnityEngine.Object requester)
    {
        if (requester == null || !_stopRequesters.Add(requester))
        {
            return;
        }

        if (_stopRequesters.Count == 1)
        {
            StoppedChanged?.Invoke(true);
        }
    }

    /// <summary>止める頼みを取り下げる。誰も止めていなければ進み直す。</summary>
    public void Resume(UnityEngine.Object requester)
    {
        if (requester == null || !_stopRequesters.Remove(requester))
        {
            return;
        }

        if (_stopRequesters.Count == 0)
        {
            StoppedChanged?.Invoke(false);
        }
    }

    /// <summary>指定したプレイヤーを先頭へ移す。列にいない人・既に先頭の人なら何もしない。</summary>
    public void MoveToFront(RunnerMember member)
    {
        int index = _order.IndexOf(member);
        if (index <= 0)
        {
            return;
        }

        _order.RemoveAt(index);
        _order.Insert(0, member);
        ApplySlots(false);
        OrderChanged?.Invoke();
    }

    /// <summary>進める距離の上限（m）を決める。ステージの長さに合わせて呼ぶ。</summary>
    public void SetMaxDistance(float maxDistance)
    {
        _maxDistance = Mathf.Max(0f, maxDistance);
        DistanceTravelled = Mathf.Min(DistanceTravelled, _maxDistance);
    }

    private void ApplySlots(bool immediate)
    {
        for (int i = 0; i < _order.Count; i++)
        {
            _order[i].SetSlot(i, _spacing, _swapSeconds, immediate);
        }
    }

    private void HandleGameFinished(GameState state)
    {
        Stop(this);
    }
}
