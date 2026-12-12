using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 列のプレイヤー1人分の担当色・色の呼び方・名前（データ）と、担当色の表示（ビュー）。
/// 色と呼び方は LeaderSwitch または通信管理が割り当てる。
/// </summary>
public class RunnerIdentity : MonoBehaviour
{
    private const string ToonLitShaderName = "P2Hacks/ToonLit";
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    [Tooltip("プレイヤーの名前（これを呼んでも先頭になる）")]
    [SerializeField] private string _playerName = "プレイヤー";

    [Tooltip("担当色で塗る見た目。空なら子のレンダラーすべて")]
    [SerializeField] private Renderer[] _renderers;

    [Tooltip("担当色で塗るマテリアル。指定時は一致するマテリアルスロットだけを変更する。空なら従来のRenderer単位で着色する。")]
    [SerializeField] private Material[] _colorMaterials;

    // 元マテリアルごとに、このプレイヤー専用のインスタンスを再利用する。
    private readonly Dictionary<Material, Material> _colorMaterialInstances = new Dictionary<Material, Material>();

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

        bool hasColorMaterials = _colorMaterials != null && _colorMaterials.Length > 0;
        var block = new MaterialPropertyBlock();
        foreach (Renderer target in targets)
        {
            if (target == null)
            {
                continue;
            }

            Material[] materials = target.sharedMaterials;
            bool materialsChanged = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null || material.shader == null || material.shader.name != ToonLitShaderName)
                    continue;
                if (hasColorMaterials && System.Array.IndexOf(_colorMaterials, material) < 0 &&
                    !_colorMaterialInstances.ContainsValue(material))
                    continue;

                // ToonLitは担当色を専用マテリアルへ直接設定し、共通の赤色に戻らないようにする。
                Material instance = GetOrCreateColorMaterial(material);
                if (instance.HasProperty(BaseColorId)) instance.SetColor(BaseColorId, color);
                if (instance.HasProperty(ColorId)) instance.SetColor(ColorId, color);
                if (materials[i] != instance)
                {
                    materials[i] = instance;
                    materialsChanged = true;
                }
            }
            if (materialsChanged) target.sharedMaterials = materials;

            if (hasColorMaterials)
            {
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    if (material == null) continue;
                    bool isColorMaterialInstance = _colorMaterialInstances.ContainsValue(material);
                    if (!isColorMaterialInstance && System.Array.IndexOf(_colorMaterials, material) < 0)
                        continue;

                    // 同じメッシュの白色部分など、別のスロットには色を適用しない。
                    block.Clear();
                    target.GetPropertyBlock(block, i);
                    // 専用マテリアルでは新しいブロックは不要。既存の上書きがあれば担当色と同期する。
                    if (isColorMaterialInstance && block.isEmpty)
                    {
                        target.GetPropertyBlock(block);
                        if (block.isEmpty) continue;
                    }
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

    private Material GetOrCreateColorMaterial(Material source)
    {
        // 再割り当て時に、既に差し替えたインスタンスをさらに複製しない。
        if (_colorMaterialInstances.ContainsValue(source)) return source;
        if (_colorMaterialInstances.TryGetValue(source, out Material instance) && instance != null)
            return instance;

        instance = new Material(source);
        _colorMaterialInstances[source] = instance;
        return instance;
    }

    private void OnDestroy()
    {
        foreach (Material material in _colorMaterialInstances.Values)
        {
            if (material != null) Destroy(material);
        }
        _colorMaterialInstances.Clear();
    }
}
