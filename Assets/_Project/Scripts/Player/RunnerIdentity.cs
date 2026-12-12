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

    [Tooltip("担当色で塗るマテリアル。指定時は一致するマテリアルスロットだけを変更する。空なら従来のRenderer単位で着色する。")]
    [SerializeField] private Material[] _colorMaterials;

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

            if (_colorMaterials != null && _colorMaterials.Length > 0)
            {
                Material[] materials = target.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    if (material == null || System.Array.IndexOf(_colorMaterials, material) < 0)
                        continue;

                    // 同じメッシュの白色部分など、別のスロットには色を適用しない。
                    block.Clear();
                    target.GetPropertyBlock(block, i);
                    if (material.HasProperty(BaseColorId)) block.SetColor(BaseColorId, color);
                    if (material.HasProperty(ColorId)) block.SetColor(ColorId, color);
                    target.SetPropertyBlock(block, i);
                }
                continue;
            }

            // 従来のPrefabとの互換性を維持する。
            block.Clear();
            target.GetPropertyBlock(block);
            block.SetColor(BaseColorId, color);
            block.SetColor(ColorId, color);
            target.SetPropertyBlock(block);
        }
    }
}
