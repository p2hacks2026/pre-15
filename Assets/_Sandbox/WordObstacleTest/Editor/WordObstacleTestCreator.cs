using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 確認用のプレハブとシーンを作る検証用のエディタ拡張。WordObstacle.prefab を作り、
/// LeaderSwitchTest.unity を元に WordObstacleTest.unity を作って障害物2つを置く。確認後はこの Editor フォルダごと削除する。
/// </summary>
public static class WordObstacleTestCreator
{
    private const string PrefabPath = "Assets/_Project/Prefabs/Stage/WordObstacle.prefab";
    private const string SourceScenePath = "Assets/_Sandbox/LeaderSwitchTest/LeaderSwitchTest.unity";
    private const string ScenePath = "Assets/_Sandbox/WordObstacleTest/WordObstacleTest.unity";
    private const string FontPath = "Assets/_ThirdParty/Fonts/NotoSansJP/NotoSansJP-Regular SDF.asset";

    [MenuItem("Tools/Create Word Obstacle Test")]
    public static void Create()
    {
        GameObject prefab = CreatePrefab();
        if (prefab == null)
        {
            return;
        }

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null &&
            !AssetDatabase.CopyAsset(SourceScenePath, ScenePath))
        {
            Debug.LogError("[障害物] 元のシーンを複製できません: " + SourceScenePath);
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        RunnerTrain train = Object.FindAnyObjectByType<RunnerTrain>();
        LeaderSwitch leaderSwitch = Object.FindAnyObjectByType<LeaderSwitch>();
        StageGenerator stage = Object.FindAnyObjectByType<StageGenerator>();
        VoiceAbilityInput voice = Object.FindAnyObjectByType<VoiceAbilityInput>();
        if (train == null || leaderSwitch == null || stage == null)
        {
            Debug.LogError("[障害物] シーンに RunnerTrain・LeaderSwitch・StageGenerator のいずれかがありません");
            return;
        }

        Transform stageRoot = new SerializedObject(stage).FindProperty("_stageRoot").objectReferenceValue as Transform;
        if (stageRoot == null)
        {
            stageRoot = stage.transform;
        }

        // 道のうえの位置（ステージの親から測ったX）、言葉、担当色（LeaderSwitch の色表: 赤・青）
        WordObstacle first = PlaceObstacle(prefab, stageRoot, "WordObstacle_01", 30f, "ひらけ", new Color(0.9f, 0.2f, 0.2f), train, leaderSwitch, voice);
        WordObstacle second = PlaceObstacle(prefab, stageRoot, "WordObstacle_02", 50f, "とおせ", new Color(0.2f, 0.4f, 0.9f), train, leaderSwitch, voice);

        var driverObject = new GameObject("WordObstacleTestDriver");
        var driver = driverObject.AddComponent<WordObstacleTestDriver>();
        SetReference(driver, "_train", train);
        SetReference(driver, "_leaderSwitch", leaderSwitch);
        var serialized = new SerializedObject(driver);
        SerializedProperty list = serialized.FindProperty("_obstacles");
        list.arraySize = 2;
        list.GetArrayElementAtIndex(0).objectReferenceValue = first;
        list.GetArrayElementAtIndex(1).objectReferenceValue = second;
        serialized.ApplyModifiedProperties();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[障害物] WordObstacleTest.unity を作りました");
    }

    private static GameObject CreatePrefab()
    {
        var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
        root.name = "WordObstacle";
        root.transform.localScale = new Vector3(0.5f, 3f, 4f);
        root.transform.position = new Vector3(0f, 1.5f, 0f);

        // 文字は扉の拡大に影響されないよう、親の外ではなく扉の子に置いて逆スケールで補正する
        var labelObject = new GameObject("Label");
        labelObject.transform.SetParent(root.transform, false);
        labelObject.transform.localScale = new Vector3(1f / 0.5f, 1f / 3f, 1f / 4f);
        labelObject.transform.localPosition = new Vector3(0f, 0.1f, -0.6f);
        var label = labelObject.AddComponent<TextMeshPro>();
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 6f;
        label.rectTransform.sizeDelta = new Vector2(4f, 1.5f);
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font != null)
        {
            label.font = font;
        }
        else
        {
            Debug.LogWarning("[障害物] 日本語フォントが見つかりません: " + FontPath);
        }

        root.AddComponent<WordObstacle>();
        var view = root.AddComponent<WordObstacleView>();
        SetReference(view, "_label", label);

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        return saved;
    }

    private static WordObstacle PlaceObstacle(GameObject prefab, Transform stageRoot, string objectName, float trackX,
        string word, Color color, RunnerTrain train, LeaderSwitch leaderSwitch, VoiceAbilityInput voice)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, SceneManager.GetActiveScene());
        instance.name = objectName;
        instance.transform.SetParent(stageRoot, false);
        instance.transform.localPosition = new Vector3(trackX, 1.5f, 0f);

        var obstacle = instance.GetComponent<WordObstacle>();
        var serialized = new SerializedObject(obstacle);
        serialized.FindProperty("_word").stringValue = word;
        serialized.FindProperty("_requiredColor").colorValue = color;
        serialized.FindProperty("_train").objectReferenceValue = train;
        serialized.FindProperty("_leaderSwitch").objectReferenceValue = leaderSwitch;
        serialized.FindProperty("_voiceInput").objectReferenceValue = voice;
        serialized.ApplyModifiedProperties();
        return obstacle;
    }

    private static void SetReference(Object target, string fieldName, Object value)
    {
        var serialized = new SerializedObject(target);
        serialized.FindProperty(fieldName).objectReferenceValue = value;
        serialized.ApplyModifiedProperties();
    }
}
