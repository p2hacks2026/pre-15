using UnityEditor;
using UnityEngine;

/// <summary>
/// #155 一時ツール。本番の Runner_Mvp.prefab に波紋(RippleEffect)とマテリアルを反映する。
/// 反映後・PR作成前に、このフォルダごと人が削除する。
/// </summary>
public static class LoudRippleApplyTool
{
    private const string PrefabPath = "Assets/_Project/Prefabs/Player/Runner_Mvp.prefab";
    private const string MaterialPath = "Assets/_Project/Art/Materials/M_Ripple.mat";

    [MenuItem("P2HACKS/#155 波紋を本番へ反映")]
    public static void Apply()
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            // 頂点カラーが効く単色のマテリアル(URPでも描画できる)。
            material = new Material(Shader.Find("Sprites/Default")) { name = "M_Ripple" };
            AssetDatabase.CreateAsset(material, MaterialPath);
        }

        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            RippleEffect ripple = root.GetComponent<RippleEffect>();
            if (ripple == null) ripple = root.AddComponent<RippleEffect>();
            var serialized = new SerializedObject(ripple);
            serialized.FindProperty("_material").objectReferenceValue = material;
            // 頭の高さ(カプセルの上寄り)。すでに付いている場合も合わせる。
            serialized.FindProperty("_centerOffset").vector3Value = new Vector3(0f, 1.8f, 0f);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
        Debug.Log("[#155] Runner_Mvp に RippleEffect を反映しました");
    }
}
