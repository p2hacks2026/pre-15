using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Serialization;

/// <summary>
/// 化け物の捕獲までの猶予の表示（ビュー）。到達時間に応じて横長のバー上で化け物のアイコンを動かす。
/// 数字は出さない。点滅しない。追いつきなどの判定はしない。
/// </summary>
public class ChaserDistanceView : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("到達時間を読む化け物（空ならシーンから探す）")]
    [SerializeField] private ChaserMonster _monster;
    [Tooltip("バーの枠（アイコンの動く幅の基準）")]
    [SerializeField] private RectTransform _track;
    [Tooltip("化け物のアイコン（アンカーは左端中央）")]
    [SerializeField] private RectTransform _monsterIcon;
    [Tooltip("バーの色を変える Image")]
    [SerializeField] private Image _barImage;

    [Header("設定")]
    [Tooltip("捕獲までの猶予がこの秒数以下でバーの色を変える")]
    [FormerlySerializedAs("_nearDistance")]
    [SerializeField, Min(0f)] private float _nearArrivalTime = 10f;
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

        Show(_monster.RemainingArrivalTime, _monster.MaxArrivalTime);
    }

    /// <summary>猶予が長いほど左、短いほど右。</summary>
    private void Show(float remaining, float maximum)
    {
        float t = 1f - Mathf.Clamp01(remaining / Mathf.Max(0.01f, maximum));

        if (_track != null && _monsterIcon != null)
        {
            Vector2 pos = _monsterIcon.anchoredPosition;
            pos.x = _track.rect.width * t;
            _monsterIcon.anchoredPosition = pos;
        }

        if (_barImage != null)
        {
            _barImage.color = remaining <= _nearArrivalTime ? _nearColor : _normalColor;
        }
    }
}
