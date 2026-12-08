using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// #52 化け物のプレハブ(Chaser.prefab)と確認用シーン(MonsterTest.unity)を一括作成するエディタ拡張。
/// 確認用シーンは #64 の RunnerTest.unity を複製して、GameFlow・結果画面・化け物を足して参照を設定する。
/// 作成後に Unity 上でこのファイルを含む Editor フォルダを削除し、PR には含めない。
/// </summary>
public static class ChaserTestCreator
{
    const string Folder = "Assets/_Sandbox/MonsterTest";
    const string ScenePath = Folder + "/MonsterTest.unity";
    const string SourceScenePath = "Assets/_Sandbox/RunnerTest/RunnerTest.unity";
    const string ChaserPath = "Assets/_Project/Prefabs/Enemy/Chaser.prefab";
    const string ResultScreenPath = "Assets/_Project/Prefabs/UI/ResultScreen.prefab";

    [MenuItem("Tools/Create Chaser Test")]
    static void CreateAll()
    {
        // 既にどれかがあれば上書きせず中止する
        string[] targets = { ChaserPath, ScenePath };
        foreach (string path in targets)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                Debug.LogWarning($"[ChaserTestCreator] 既にあるため中止しました: {path}");
                return;
            }
        }

        // 使うアセットがそろっているか先に確かめる(#64 の確認用シーンがある分岐元か)
        if (AssetDatabase.LoadMainAssetAtPath(SourceScenePath) == null)
        {
            Debug.LogError($"[ChaserTestCreator] 元のシーンが見つからないため中止しました(#64 のブランチ上ですか): {SourceScenePath}");
            return;
        }

        if (AssetDatabase.LoadAssetAtPath<GameObject>(ResultScreenPath) == null)
        {
            Debug.LogError($"[ChaserTestCreator] プレハブが見つからないため中止しました: {ResultScreenPath}");
            return;
        }

        // 開いているシーンに未保存の変更があれば保存するか確認する(キャンセルなら中止)
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.Log("[ChaserTestCreator] キャンセルしました。");
            return;
        }

        if (!CreateChaserPrefab())
        {
            return;
        }

        CreateScene();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[ChaserTestCreator] 作成が終わりました。MonsterTest を開いて Play で確認してください。");
    }

    /// <summary>化け物のプレハブを作業用のプレビューシーンで組み立てて保存する。</summary>
    static bool CreateChaserPrefab()
    {
        Scene workScene = EditorSceneManager.NewPreviewScene();
        try
        {
            GameObject root = new GameObject("Chaser");
            SceneManager.MoveGameObjectToScene(root, workScene);
            root.AddComponent<ChaserMonster>();

            // 仮の見た目(カプセル)。当たり判定は不要なので Collider は外す
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 1f, 0f);
            Object.DestroyImmediate(body.GetComponent<Collider>());

            PrefabUtility.SaveAsPrefabAsset(root, ChaserPath, out bool success);
            if (!success)
            {
                Debug.LogError($"[ChaserTestCreator] プレハブの作成に失敗しました: {ChaserPath}");
                return false;
            }

            Debug.Log($"[ChaserTestCreator] 作成しました: {ChaserPath}");
            return true;
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(workScene);
        }
    }

    /// <summary>RunnerTest を複製した確認用シーンに、ゲームの流れ・結果画面・化け物を足して保存する。</summary>
    static void CreateScene()
    {
        if (!AssetDatabase.IsValidFolder(Folder))
        {
            AssetDatabase.CreateFolder("Assets/_Sandbox", "MonsterTest");
        }

        if (!AssetDatabase.CopyAsset(SourceScenePath, ScenePath))
        {
            Debug.LogError($"[ChaserTestCreator] シーンの複製に失敗しました: {ScenePath}");
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        RunnerTrain train = Object.FindAnyObjectByType<RunnerTrain>();
        if (train == null)
        {
            Debug.LogError("[ChaserTestCreator] 複製したシーンに RunnerTrain がありません。");
            return;
        }

        // ゲームの流れ(失敗の入口 Fail を化け物が呼ぶ)と結果画面
        GameObject system = new GameObject("GameSystem");
        system.AddComponent<GameFlow>();
        PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ResultScreenPath), scene);

        // 化け物。位置は実行時に最後尾の後ろへ置かれるので、ここでは列の少し後ろに置くだけ
        GameObject chaser = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ChaserPath), scene);
        chaser.transform.position = train.transform.position + Vector3.left * 10f;

        ChaserMonster monster = chaser.GetComponent<ChaserMonster>();
        SerializedObject so = new SerializedObject(monster);
        so.FindProperty("_train").objectReferenceValue = train;
        so.ApplyModifiedPropertiesWithoutUndo();

        if (EditorSceneManager.SaveScene(scene, ScenePath))
        {
            Debug.Log($"[ChaserTestCreator] 作成しました: {ScenePath}");
        }
        else
        {
            Debug.LogError($"[ChaserTestCreator] シーンの保存に失敗しました: {ScenePath}");
        }
    }
}
