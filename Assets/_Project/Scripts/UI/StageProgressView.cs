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
    [SerializeField] private TMP_Text _goalText;
    [SerializeField] private Image _warning;
    [SerializeField] private Color _completed = new Color(0.38f, 0.87f, 0.95f);
    [SerializeField] private Color _remaining = new Color(0.35f, 0.43f, 0.50f, 0.65f);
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
            for (int i = 0; i < _teamMembers.Length; i++)
            {
                var icon = _teamMembers[i];
                if (icon == null) continue;
                bool occupied = i < _train.Order.Count && _train.Order[i] != null;
                icon.gameObject.SetActive(occupied);
                if (!occupied) continue;
                var identity = _train.Order[i].GetComponent<RunnerIdentity>();
                icon.color = identity != null ? identity.Color : Color.white;
            }
        }
        bool hasMonster = _monster != null;
        if (_enemyMarker != null) _enemyMarker.gameObject.SetActive(hasMonster);
        if (hasMonster)
        {
            float gap = Mathf.Max(0f, _monster.Gap);
            // Gap は最後尾との差。ステージ進行率上では先頭との差に換算する。
            SetPosition(_enemyMarker, Mathf.Clamp01((distance - _train.Length - gap) / goal));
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
