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

    [Header("区間生成")]
    [SerializeField] private bool _useSectionLayout;
    [SerializeField] private ExitPoint _exitPoint;
    private StageLayout _layout;
    private bool _isInitialized;
    public bool UsesSectionLayout => _useSectionLayout;
    public float PanelLength => _panelLength;
    public float LeaderStart => _leaderStart;
    private int PanelCount => _layout != null ? _layout.PanelCount : _sequence.Count;

    private readonly Dictionary<int, GameObject> _panels = new Dictionary<int, GameObject>();
    private float _originX;
    // 列の先頭が、ステージの親の原点から見て何m先に立っているか（開始時のX差）
    private float _leaderStart;

    /// <summary>パネルとギミックの親。空なら自分のTransform。</summary>
    public Transform StageRoot => _stageRoot != null ? _stageRoot : transform;

    /// <summary>道の全長（m）。</summary>
    public float TotalLength => PanelCount * _panelLength;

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

        if (_exitPoint == null) _exitPoint = FindAnyObjectByType<ExitPoint>();
        _originX = _stageRoot.position.x;
        _leaderStart = _train.transform.position.x - _originX;
        _isInitialized = true;
        _train.SetMaxDistance(Mathf.Max(0f, TotalLength - _leaderStart));
        Refresh();
    }

    /// <summary>計画を現在のシーンで安全に使えるか確認する。</summary>
    public bool ValidateLayout(StageLayout layout, out string error)
    {
        error = "区間生成に必要な通路・出口・列の設定が不足しています";
        if (!_useSectionLayout || !_isInitialized || layout == null || _exitPoint == null ||
            _train == null || _sequence.Count == 0 || layout.PanelLength != _panelLength) return false;
        foreach (GameObject panel in _sequence) if (panel == null) return false;
        if (layout.ExitTrackPosition <= _leaderStart ||
            layout.ExitTrackPosition + _train.Length > layout.TotalLength)
        {
            error = "最後尾まで出口に到達できません。終了余白を増やしてください";
            return false;
        }
        error = null;
        return true;
    }

    public void ApplyLayout(StageLayout layout)
    {
        ClearPanels();
        _layout = layout;
        _exitPoint.SetDistance(layout.ExitTrackPosition - _leaderStart);
        _train.SetMaxDistance(Mathf.Max(0f, TotalLength - _leaderStart));
        Refresh();
        Debug.Log($"[区間生成] {layout.SectionCount}区間 / パネル{layout.PanelCount}枚 / 全長{TotalLength:F1}m / 出口{_exitPoint.Distance:F1}m", this);
    }

    public void ResetLayout()
    {
        if (_layout == null) return;
        ClearPanels();
        _layout = null;
        if (_exitPoint != null) _exitPoint.ResetDistance();
        if (_train != null) _train.SetMaxDistance(Mathf.Max(0f, TotalLength - _leaderStart));
    }

    private void ClearPanels()
    {
        foreach (GameObject panel in _panels.Values)
        {
            if (panel == null) continue;
            panel.SetActive(false);
            Destroy(panel);
        }
        _panels.Clear();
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
        if (_exitPoint != null) _exitPoint.PlaceGoalDoor(_leaderStart);

        // 負の番号は開始地点より後方の背景専用。通常パネルの番号・全長は変えない。
        int rearCount = _sequence.Count > 0 ? Mathf.Max(0, _rearVisualPanelCount) : 0;
        for (int i = -rearCount; i < PanelCount; i++)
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
        GameObject prefab = _sequence[Mathf.Max(0, index) % _sequence.Count];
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
