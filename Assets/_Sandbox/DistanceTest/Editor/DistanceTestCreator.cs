using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// #67 化け物との距離バーを HUD.prefab に足し、MonsterTest.unity に HUD を置くエディタ拡張。
/// 作成後に Unity 上でこのファイルを含む Editor フォルダを削除し、PR には含めない。
/// </summary>
public static class DistanceTestCreator
{
    const string HudPath = "Assets/_Project/Prefabs/UI/HUD.prefab";
    const string ScenePath = "Assets/_Sandbox/MonsterTest/MonsterTest.unity";
    const string BarName = "ChaserDistanceBar";

    [MenuItem("Tools/Create Distance Test")]
    static void CreateAll()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(HudPath) == null || AssetDatabase.LoadMainAssetAtPath(ScenePath) == null)
        {
            Debug.LogError("[DistanceTestCreator] HUD.prefab か MonsterTest.unity が見つからないため中止しました(#52 のブランチから分岐していますか)。");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.Log("[DistanceTestCreator] キャンセルしました。");
            return;
        }

        if (!AddBarToHud())
        {
            return;
        }

        PlaceHudInScene();
        AssetDatabase.SaveAssets();
        Debug.Log("[DistanceTestCreator] 作成が終わりました。MonsterTest を再生して確認してください。");
    }

    /// <summary>HUD.prefab の上部中央に距離バーを足す。</summary>
    static bool AddBarToHud()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(HudPath);
        try
        {
            if (root.transform.Find(BarName) != null)
            {
                Debug.LogWarning($"[DistanceTestCreator] 既に {BarName} があるため中止しました。");
                return false;
            }

            // バーの枠(上部中央)
            RectTransform track = NewRect(BarName, root.transform);
            track.anchorMin = track.anchorMax = new Vector2(0.5f, 1f);
            track.pivot = new Vector2(0.5f, 1f);
            track.anchoredPosition = new Vector2(0f, -40f);
            track.sizeDelta = new Vector2(1000f, 24f);

            Image bar = track.gameObject.AddComponent<Image>();
            bar.color = new Color(0.35f, 0.8f, 0.85f, 1f);
            bar.raycastTarget = false;

            // 右端の列のアイコン(仮: 四角)
            RectTransform train = NewIcon("TrainIcon", track, new Vector2(1f, 0.5f), Color.white);

            // 化け物のアイコン(仮: 四角)。左端から動く
            RectTransform monster = NewIcon("MonsterIcon", track, new Vector2(0f, 0.5f), new Color(0.15f, 0.15f, 0.15f, 1f));

            ChaserDistanceView view = track.gameObject.AddComponent<ChaserDistanceView>();
            SerializedObject so = new SerializedObject(view);
            so.FindProperty("_track").objectReferenceValue = track;
            so.FindProperty("_monsterIcon").objectReferenceValue = monster;
            so.FindProperty("_barImage").objectReferenceValue = bar;
            so.ApplyModifiedPropertiesWithoutUndo();

            _ = train;
            PrefabUtility.SaveAsPrefabAsset(root, HudPath);
            Debug.Log($"[DistanceTestCreator] {HudPath} に {BarName} を足しました。");
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>MonsterTest.unity に HUD がなければ置いて保存する。</summary>
    static void PlaceHudInScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        if (Object.FindAnyObjectByType<ChaserDistanceView>() == null)
        {
            GameObject hud = AssetDatabase.LoadAssetAtPath<GameObject>(HudPath);
            PrefabUtility.InstantiatePrefab(hud, scene);
        }

        EditorSceneManager.SaveScene(scene);
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    static RectTransform NewIcon(string name, Transform parent, Vector2 anchor, Color color)
    {
        RectTransform rt = NewRect(name, parent);
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(40f, 40f);
        Image img = rt.gameObject.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return rt;
    }
}
