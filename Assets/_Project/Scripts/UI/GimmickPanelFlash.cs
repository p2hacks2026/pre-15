using UnityEngine;

/// <summary>既存の演出Prefabから現在のギミックUIへ背面フラッシュを渡す。</summary>
[DisallowMultipleComponent]
public sealed class GimmickPanelFlash : MonoBehaviour
{
    [SerializeField] private Texture2D _texture;
    [SerializeField] private Color _color = new Color(0.03f / 2.7f, 1f, 0.46f / 2.7f);
    [SerializeField] private Vector2 _coverage = new Vector2(1.8f, 1.8f);
    [SerializeField, Min(0.01f)] private float _duration = 0.5f;
    [SerializeField, Range(0f, 1f)] private float _opacity = 0.25f;

    private void Start()
    {
        // EffectPlayerがギミックの子として生成する。演出元が不明なら誤表示しない。
        Gimmick source = GetComponentInParent<Gimmick>();
        if (source == null) return;
        foreach (GimmickPanelView view in FindObjectsByType<GimmickPanelView>(FindObjectsSortMode.None))
        {
            if (view.gameObject.scene != source.gameObject.scene) continue;
            if (view.TryPlayFlash(source, _texture, _color, _coverage, _duration, _opacity)) break;
        }
    }
}
