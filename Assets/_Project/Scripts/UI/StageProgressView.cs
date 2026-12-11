using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>同期済みの列・出口・化け物の状態を進行バーに表示する。判定は行わない。</summary>
public sealed class StageProgressView : MonoBehaviour
{
    [SerializeField] private GameObject _content;
    [SerializeField] private RectTransform _track;
    [SerializeField] private Image[] _segments;
    [SerializeField] private RectTransform _teamMarker;
    [SerializeField] private Image[] _teamMembers;
    [SerializeField] private RectTransform _enemyMarker;
    [SerializeField] private TMP_Text _enemyText;
    [SerializeField] private RectTransform _enemyIcon;
    [SerializeField] private RectTransform _teamIcons;
    [SerializeField] private TMP_Text _goalText;
    [SerializeField] private Image _warning;
    [SerializeField] private Color _completed = new Color(0.38f, 0.87f, 0.95f);
    [SerializeField] private Color _remaining = new Color(0.46f, 0.53f, 0.61f, 1f);
    [SerializeField, Min(0f)] private float _warningSeconds = 10f;
    private RunnerNetworkSync _network;
    private RunnerTrain _train;
    private ExitPoint _exit;
    private ChaserMonster _monster;

    private void Update()
    {
        if (_network == null) _network = FindAnyObjectByType<RunnerNetworkSync>();
        if (_train == null) _train = FindAnyObjectByType<RunnerTrain>();
        if (_exit == null) _exit = FindAnyObjectByType<ExitPoint>();
        if (_monster == null) _monster = FindAnyObjectByType<ChaserMonster>();
        bool visible = _network != null && _network.IsPlaying && _train != null && _exit != null;
        if (_content != null && _content.activeSelf != visible) _content.SetActive(visible);
        if (visible) RefreshProgress();
    }

    private void RefreshProgress()
    {
        float goal = Mathf.Max(0.01f, _exit.Distance);
        float distance = Mathf.Max(0f, _train.DistanceTravelled);
        float ratio = Mathf.Clamp01(distance / goal);
        if (_segments != null)
            for (int i = 0; i < _segments.Length; i++)
                if (_segments[i] != null)
                    _segments[i].color = ratio >= (i + 0.5f) / _segments.Length ? _completed : _remaining;
        SetPosition(_teamMarker, ratio);
        if (_teamMembers != null)
        {
            int count = Mathf.Clamp(_train.Order.Count, 1, _teamMembers.Length);
            if (_teamIcons != null) _teamIcons.sizeDelta = new Vector2(44f * count, _teamIcons.sizeDelta.y);
            for (int i = 0; i < _teamMembers.Length; i++)
            {
                var icon = _teamMembers[i];
                if (icon == null) continue;
                bool occupied = i < count && i < _train.Order.Count && _train.Order[count - 1 - i] != null;
                icon.gameObject.SetActive(occupied);
                if (!occupied) continue;
                var rect = icon.rectTransform;
                rect.anchorMin = new Vector2((float)i / count, 0f);
                rect.anchorMax = new Vector2((float)(i + 1) / count, 1f);
                rect.offsetMin = new Vector2(2f, 0f);
                rect.offsetMax = new Vector2(-2f, 0f);
                // 実際の横視点と同じように、最後尾から先頭へ左から並べる。
                var member = _train.Order[count - 1 - i];
                var identity = member != null ? member.GetComponent<RunnerIdentity>() : null;
                icon.color = identity != null ? identity.Color : Color.white;
            }
        }
        bool hasMonster = _monster != null;
        if (_enemyMarker != null) _enemyMarker.gameObject.SetActive(hasMonster);
        if (hasMonster)
        {
            float gap = Mathf.Max(0f, _monster.Gap);
            // Gap は最後尾との差。ステージ進行率上では先頭との差に換算する。
            float enemyRatio = Mathf.Clamp01((distance - _train.Length - gap) / goal);
            SetPosition(_enemyMarker, enemyRatio);
            if (_enemyIcon != null && _track != null)
            {
                // 座標は変えず、接近時のみ化け物アイコンをバーの下段に移す。
                bool overlaps = Mathf.Abs(ratio - enemyRatio) * _track.rect.width < 130f;
                _enemyIcon.sizeDelta = overlaps ? new Vector2(44f, 38f) : new Vector2(62f, 64f);
                _enemyIcon.anchoredPosition = new Vector2(0f, overlaps ? -36f : 10f);
                if (_enemyText != null)
                {
                    var rect = _enemyText.rectTransform;
                    rect.anchorMin = new Vector2(0f, overlaps ? 0f : 0.35f);
                    rect.anchorMax = new Vector2(1f, overlaps ? 0.40f : 0.95f);
                    rect.offsetMin = rect.offsetMax = Vector2.zero;
                }
            }
            if (_enemyText != null) _enemyText.text = $"あと{Mathf.CeilToInt(gap)}m";
        }
        if (_goalText != null) _goalText.text = $"あと{Mathf.CeilToInt(Mathf.Max(0f, goal - distance))}m";
        if (_warning != null)
            _warning.gameObject.SetActive(hasMonster && _monster.RemainingArrivalTime <= _warningSeconds);
    }

    private void SetPosition(RectTransform marker, float ratio)
    {
        if (_track == null || marker == null) return;
        Vector2 anchor = marker.anchorMin;
        anchor.x = Mathf.Clamp01(ratio);
        marker.anchorMin = marker.anchorMax = anchor;
        Vector2 position = marker.anchoredPosition;
        position.x = 0f;
        marker.anchoredPosition = position;
    }
}
