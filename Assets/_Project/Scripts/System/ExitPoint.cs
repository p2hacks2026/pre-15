using System;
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

    private float? _originalDistance;
    private GameFlow _gameFlow;

    public void SetDistance(float distance)
    {
        if (!_originalDistance.HasValue) _originalDistance = _distance;
        _distance = distance;
        HasReached = false;
    }

    public void ResetDistance()
    {
        if (!_originalDistance.HasValue) return;
        _distance = _originalDistance.Value;
        _originalDistance = null;
        HasReached = false;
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

    private void Update()
    {
        if (HasReached || _train == null || (_isNetworkControlled && !_hasHostSimulation) ||
            (_gameFlow != null && _gameFlow.CurrentState != GameState.Playing))
        {
            return;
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
