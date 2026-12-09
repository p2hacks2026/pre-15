using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 化け物との距離の表示（ビュー）。ChaserMonster の「最後尾との差（m）」を読み、横長のバー上で化け物のアイコンを動かすだけ。
/// 数字は出さない。点滅しない。追いつきなどの判定はしない。
/// </summary>
public class ChaserDistanceView : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("距離を読む化け物（空ならシーンから探す）")]
    [SerializeField] private ChaserMonster _monster;
    [Tooltip("バーの枠（アイコンの動く幅の基準）")]
    [SerializeField] private RectTransform _track;
    [Tooltip("化け物のアイコン（アンカーは左端中央）")]
    [SerializeField] private RectTransform _monsterIcon;
    [Tooltip("バーの色を変える Image")]
    [SerializeField] private Image _barImage;

    [Header("設定")]
    [Tooltip("この差（m）以上は左端に止める。化け物の差の上限に合わせる")]
    [SerializeField, Min(0.1f)] private float _farDistance = 20f;
    [Tooltip("この差（m）以下でバーの色を変える")]
    [SerializeField, Min(0f)] private float _nearDistance = 10f;
    [SerializeField] private Color _normalColor = new Color(0.35f, 0.8f, 0.85f, 1f);
    [SerializeField] private Color _nearColor = new Color(1f, 0.55f, 0.1f, 1f);

    private bool _warned;

    private void Update()
    {
        if (_monster == null)
        {
            _monster = FindAnyObjectByType<ChaserMonster>();
            if (_monster == null)
            {
                if (!_warned)
                {
                    _warned = true;
                    Debug.LogWarning("[HUD] シーンに ChaserMonster がありません。", this);
                }

                return;
            }
        }

        Show(_monster.Gap);
    }

    /// <summary>差（m）に合わせてアイコンの位置とバーの色を更新する。遠いほど左、近いほど右。</summary>
    private void Show(float gap)
    {
        float t = 1f - Mathf.Clamp01(gap / _farDistance);

        if (_track != null && _monsterIcon != null)
        {
            Vector2 pos = _monsterIcon.anchoredPosition;
            pos.x = _track.rect.width * t;
            _monsterIcon.anchoredPosition = pos;
        }

        if (_barImage != null)
        {
            _barImage.color = gap <= _nearDistance ? _nearColor : _normalColor;
        }
    }
}
