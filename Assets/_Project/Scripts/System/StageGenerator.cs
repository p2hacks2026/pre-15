using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ステージの自動生成と流し（ビュー）。パネルを設定の順に並べ、進んだ距離ぶんステージの親を後ろ（-X）へ動かす。
/// 見える範囲のパネルだけを生成し、手前に過ぎたパネルは片づける。
/// パネルの原点は -X 端の床中央、長さは Panel Length（10m）にそろえる。
/// </summary>
public class StageGenerator : MonoBehaviour
{
    [Tooltip("進んだ距離を持つ列")]
    [SerializeField] private RunnerTrain _train;
    [Tooltip("パネルの親。距離ぶん動かす（空なら同じオブジェクト）")]
    [SerializeField] private Transform _stageRoot;
    [Tooltip("並べるパネルのプレハブ（この順に1枚ずつ並べる。数が道の長さになる）")]
    [SerializeField] private List<GameObject> _sequence = new List<GameObject>();
    [Tooltip("パネル1枚の長さ（m）")]
    [SerializeField, Min(1f)] private float _panelLength = 10f;
    [Tooltip("先頭の何m先まで生成するか")]
    [SerializeField, Min(0f)] private float _spawnAhead = 40f;
    [Tooltip("先頭の何m後ろまで残すか")]
    [SerializeField, Min(0f)] private float _keepBehind = 20f;

    [Tooltip("開始地点より後ろに追加する見た目専用のパネル数（ゲーム距離には含まない）")]
    [SerializeField, Min(0)] private int _rearVisualPanelCount;

    private readonly Dictionary<int, GameObject> _panels = new Dictionary<int, GameObject>();
    private float _originX;
    // 列の先頭が、ステージの親の原点から見て何m先に立っているか（開始時のX差）
    private float _leaderStart;

    /// <summary>パネルとギミックの親。空なら自分のTransform。</summary>
    public Transform StageRoot => _stageRoot != null ? _stageRoot : transform;

    /// <summary>道の全長（m）。</summary>
    public float TotalLength => _sequence.Count * _panelLength;

    /// <summary>ステージ原点から測った先頭の道上の位置（m）。</summary>
    public float LeaderTrackPosition => _train.DistanceTravelled + _leaderStart;

    private void Start()
    {
        if (_train == null)
        {
            Debug.LogError("[ステージ] RunnerTrain が設定されていません。", this);
            enabled = false;
            return;
        }

        if (_stageRoot == null)
        {
            _stageRoot = transform;
        }

        _originX = _stageRoot.position.x;
        _leaderStart = _train.transform.position.x - _originX;
        _train.SetMaxDistance(Mathf.Max(0f, TotalLength - _leaderStart));
        Refresh();
    }

    private void LateUpdate()
    {
        Refresh();
    }

    /// <summary>
    /// 道のうえの位置（m、ステージの親の原点から測る）から、今の見た目のワールドXを求める。
    /// 障害物・脱出地点・化け物などの配置に使う。
    /// </summary>
    public float TrackToWorldX(float trackPosition)
    {
        return _originX + trackPosition - _train.DistanceTravelled;
    }

    private void Refresh()
    {
        float distance = _train.DistanceTravelled;
        float leaderTrack = distance + _leaderStart;

        Vector3 rootPosition = _stageRoot.position;
        rootPosition.x = _originX - distance;
        _stageRoot.position = rootPosition;

        // 負の番号は開始地点より後方の背景専用。通常パネルの番号・全長は変えない。
        int rearCount = _sequence.Count > 0 ? Mathf.Max(0, _rearVisualPanelCount) : 0;
        for (int i = -rearCount; i < _sequence.Count; i++)
        {
            float start = i * _panelLength;
            float end = start + _panelLength;
            float keepBehind = i < 0 ? Mathf.Max(_keepBehind, rearCount * _panelLength) : _keepBehind;
            bool isVisible = start < leaderTrack + _spawnAhead && end > leaderTrack - keepBehind;
            bool exists = _panels.TryGetValue(i, out GameObject panel);

            if (isVisible && !exists)
            {
                Spawn(i, start);
            }
            else if (!isVisible && exists)
            {
                Destroy(panel);
                _panels.Remove(i);
            }
        }
    }

    private void Spawn(int index, float start)
    {
        GameObject prefab = _sequence[Mathf.Max(0, index)];
        if (prefab == null)
        {
            Debug.LogWarning("[ステージ] パネルのプレハブが空です: " + index + "番目", this);
            _panels[index] = null;
            return;
        }

        GameObject panel = Instantiate(prefab, _stageRoot);
        panel.transform.localPosition = new Vector3(start, 0f, 0f);
        panel.transform.localRotation = Quaternion.identity;
        if (index < 0)
        {
            panel.name = "RearVisualPanel_" + (-index);
            foreach (Collider collider in panel.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            foreach (Collider2D collider in panel.GetComponentsInChildren<Collider2D>(true))
                collider.enabled = false;
        }
        _panels[index] = panel;
    }
}
