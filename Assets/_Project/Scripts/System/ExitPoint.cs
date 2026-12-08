using System;
using UnityEngine;

/// <summary>
/// 脱出地点（ロジック）。道のうえの距離で出口の位置を持ち、列が最後尾まで届いたら1回だけ知らせる。
/// 見せかけの移動のため座標や Trigger は使わず、列の「進んだ距離」と比べるだけ。
/// 成功の判定と終了は GameFlow が行う。この脱出地点は結果画面や GameFlow を知らない。
/// </summary>
public class ExitPoint : MonoBehaviour
{
    [Tooltip("出口の位置（道のうえの距離 m。ステージ先頭から測る）")]
    [SerializeField, Min(0f)] private float _distance = 100f;

    [Tooltip("届いたかを見る列（空ならシーンから探す）")]
    [SerializeField] private RunnerTrain _train;

    /// <summary>列の最後尾まで出口に届いた瞬間に1回だけ呼ばれる。</summary>
    public event Action Reached;

    /// <summary>出口の位置（道のうえの距離 m）。</summary>
    public float Distance => _distance;

    /// <summary>届いて知らせたか。</summary>
    public bool HasReached { get; private set; }

    private void Start()
    {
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
        if (HasReached || _train == null)
        {
            return;
        }

        // 最後尾まで出口に届いたら成功。列の長さぶん余計に進む必要がある
        if (_train.DistanceTravelled >= _distance + _train.Length)
        {
            HasReached = true;
            Debug.Log($"[脱出] 出口に届きました: {_train.DistanceTravelled:F1}m（出口 {_distance:F1}m）", this);
            Reached?.Invoke();
        }
    }
}
