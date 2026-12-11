using UnityEditor;
using UnityEngine;

/// <summary>#159 一時ツール。HUD.prefab に ChaserCrisisView を付ける。PR前に削除する。</summary>
public static class CrisisApplyTool
{
    private const string HudPath = "Assets/_Project/Prefabs/UI/HUD.prefab";

    [MenuItem("P2HACKS/#159 危機演出を本番へ反映")]
    private static void Apply()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(HudPath);
        try
        {
            if (root.GetComponentInChildren<ChaserCrisisView>(true) != null)
            {
                Debug.Log("[#159] すでに反映済みです。");
                return;
            }

            var go = new GameObject("ChaserCrisis", typeof(RectTransform));
            go.transform.SetParent(root.transform, false);
            go.transform.SetAsFirstSibling();  // 最背面
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            go.AddComponent<ChaserCrisisView>();

            PrefabUtility.SaveAsPrefabAsset(root, HudPath);
            Debug.Log("[#159] HUD.prefab に ChaserCrisis を追加しました。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
