using UnityEngine;

/// <summary>
/// 列のプレイヤー1人分の担当色・色の呼び方・名前（データ）と、担当色の表示（ビュー）。
/// 色と呼び方は LeaderSwitch または通信管理が割り当てる。
/// </summary>
public class RunnerIdentity : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    [Tooltip("プレイヤーの名前（これを呼んでも先頭になる）")]
    [SerializeField] private string _playerName = "プレイヤー";

    [Tooltip("担当色で塗る見た目。空なら子のレンダラーすべて")]
    [SerializeField] private Renderer[] _renderers;

    /// <summary>プレイヤーの名前。</summary>
    public string PlayerName => _playerName;
    /// <summary>担当色。</summary>
    public Color Color { get; private set; } = Color.white;
    /// <summary>色の呼び方。</summary>
    public string CallWord { get; private set; } = "";

    public void SetPlayerName(string playerName)
    {
        _playerName = playerName ?? "";
    }

    /// <summary>担当色と呼び方を割り当て、見た目に反映する。</summary>
    public void Assign(Color color, string callWord)
    {
        Color = color;
        CallWord = callWord ?? "";

        Renderer[] targets = _renderers != null && _renderers.Length > 0
            ? _renderers
            : GetComponentsInChildren<Renderer>();

        var block = new MaterialPropertyBlock();
        foreach (Renderer target in targets)
        {
            if (target == null)
            {
                continue;
            }

            target.GetPropertyBlock(block);
            block.SetColor(BaseColorId, color);
            block.SetColor(ColorId, color);
            target.SetPropertyBlock(block);
        }
    }
}
