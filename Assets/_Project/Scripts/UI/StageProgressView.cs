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
    [SerializeField] private Sprite _teamPositionSprite;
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
    private bool _isMarkerLayoutReady;
    private Image _enemyArtwork;
    // 16:9の基準領域内で、マーカーとバーの間に共通の余白を取る。
    private const float MarkerGap = 8f;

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
        if (_teamPositionSprite != null && !_isMarkerLayoutReady) ConfigureMarkerLayout();
        SetPosition(_teamMarker, ratio);
        if (_teamPositionSprite != null)
            RefreshTeamPositionIcon();
        else if (_teamMembers != null)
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
            if (_isMarkerLayoutReady)
                RefreshEnemyMarker(ratio, enemyRatio);
            else if (_enemyIcon != null && _track != null)
            {
                // 未適用の旧検証環境では従来の表示を維持する。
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

    // 進行バーの位置は変更せず、上下の表示領域を分ける。
    private void ConfigureMarkerLayout()
    {
        if (_track == null || _teamMarker == null || _teamIcons == null ||
            _teamMembers == null || _teamMembers.Length == 0 || _teamMembers[0] == null)
            return;

        SetFixedRect(_teamMarker, new Vector2(0f, 1f), new Vector2(0.5f, 0f),
            new Vector2(144f, 96f), new Vector2(0f, MarkerGap));
        SetStretch(_teamIcons, Vector2.zero, Vector2.one);
        var pointer = _teamMarker.Find("Pointer") as RectTransform;
        if (pointer != null)
        {
            // ポインターの中央を進行率のX座標に一致させ、バーから浮かせる。
            SetFixedRect(pointer, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(28f, 18f), new Vector2(0f, 1f));
        }

        if (_goalText != null)
        {
            var goalMarker = _goalText.rectTransform.parent as RectTransform;
            if (goalMarker != null && goalMarker.parent == _track)
            {
                SetFixedRect(goalMarker, new Vector2(1f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(174f, 112f), new Vector2(96f, -42f));
                var goalIcon = goalMarker.Find("Icon") as RectTransform;
                if (goalIcon != null)
                    SetStretch(goalIcon, new Vector2(0.25f, 0.36f), new Vector2(0.75f, 0.98f));
                SetStretch(_goalText.rectTransform, Vector2.zero, new Vector2(1f, 0.32f));
            }
        }

        ConfigureEnemyArtwork();
        _isMarkerLayoutReady = true;
    }

    private void ConfigureEnemyArtwork()
    {
        if (_enemyIcon == null) return;
        // 元画像の透明余白を含めて収める。旧Prefabの拡大用Fit/Artwork設定を残すと、
        // 下向きから上向きへ回転した際に実際の描画範囲が距離表示へはみ出す。
        var fit = _enemyIcon.Find("Fit") as RectTransform;
        if (fit == null) return;
        var artwork = fit.Find("Artwork") as RectTransform;
        if (artwork == null) return;
        _enemyArtwork = artwork.GetComponent<Image>();
        if (_enemyArtwork == null) return;
        var fitter = fit.GetComponent<AspectRatioFitter>();
        if (fitter != null) fitter.enabled = false;
        SetStretch(fit, Vector2.zero, Vector2.one);
        fit.pivot = new Vector2(0.5f, 0.5f);
        fit.localRotation = Quaternion.identity;
        SetStretch(artwork, Vector2.zero, Vector2.one);
        artwork.pivot = new Vector2(0.5f, 0.5f);
        artwork.localRotation = Quaternion.identity;
        _enemyArtwork.preserveAspect = true;
    }

    private void RefreshTeamPositionIcon()
    {
        if (_teamMembers == null || _teamMembers.Length == 0) return;
        for (int i = 0; i < _teamMembers.Length; i++)
        {
            Image icon = _teamMembers[i];
            if (icon == null) continue;
            if (i != 0)
            {
                if (icon.gameObject.activeSelf) icon.gameObject.SetActive(false);
                continue;
            }
            if (!icon.gameObject.activeSelf) icon.gameObject.SetActive(true);
            icon.sprite = _teamPositionSprite;
            icon.preserveAspect = true;
            // HUDTeamMarkerの黄色と灰色をそのまま表示する。画像の左右に透明余白が
            // あるため、縦寸法を基準に元画像の縦横比で矩形を確保する。
            icon.color = Color.white;
            float aspect = _teamPositionSprite.rect.width /
                Mathf.Max(1f, _teamPositionSprite.rect.height);
            SetFixedRect(icon.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(72f * aspect, 72f), new Vector2(0f, 22f));
        }
    }

    private void RefreshEnemyMarker(float teamRatio, float enemyRatio)
    {
        if (_enemyMarker == null || _track == null) return;

        // 近接時は化け物だけを下段に移し、位置のX座標は進行率と一致させる。
        bool overlaps = Mathf.Abs(teamRatio - enemyRatio) * _track.rect.width < 86f;
        float iconHeight = overlaps ? 50f : 80f;
        SetFixedRect(_enemyMarker, new Vector2(enemyRatio, overlaps ? 0f : 1f),
            new Vector2(0.5f, overlaps ? 1f : 0f), new Vector2(156f, iconHeight),
            new Vector2(0f, overlaps ? -MarkerGap : MarkerGap));

        if (_enemyIcon != null)
        {
            float aspect = _enemyArtwork != null && _enemyArtwork.sprite != null
                ? _enemyArtwork.sprite.rect.width / Mathf.Max(1f, _enemyArtwork.sprite.rect.height)
                : 0.81f;
            // 中央を支点とする固定矩形で回転する。上下を反転しても矩形の外へ移動しない。
            _enemyIcon.localRotation = Quaternion.identity;
            SetFixedRect(_enemyIcon, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(iconHeight * aspect, iconHeight), Vector2.zero);
            _enemyIcon.localRotation = overlaps ? Quaternion.Euler(0f, 0f, 180f) : Quaternion.identity;
        }
        if (_enemyText == null) return;
        // ゴール付近では距離の文字だけを左へ寄せ、ゴール残距離との重なりを避ける。
        float offsetX = Mathf.Min(0f, (1f - enemyRatio) * _track.rect.width - 74f);
        // 上段・下段ともにバーやアイコンと文字を離して表示する。
        float offsetY = overlaps ? -4f : -_track.rect.height - MarkerGap - 7f;
        SetFixedRect(_enemyText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 1f),
            new Vector2(150f, 30f), new Vector2(offsetX, offsetY));
    }

    private static void SetFixedRect(RectTransform rect, Vector2 anchor, Vector2 pivot,
        Vector2 size, Vector2 position)
    {
        if (rect == null) return;
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
    }

    private static void SetStretch(RectTransform rect, Vector2 min, Vector2 max)
    {
        if (rect == null) return;
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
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
