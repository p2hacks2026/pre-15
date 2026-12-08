using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 確認用シーンを作る検証用のエディタ拡張。RunnerPlayer.prefab に RunnerIdentity を付け、
/// RunnerTest.unity を元に LeaderSwitchTest.unity を作る。確認後はこの Editor フォルダごと削除する。
/// </summary>
public static class LeaderSwitchTestCreator
{
    private const string PrefabPath = "Assets/_Project/Prefabs/Player/RunnerPlayer.prefab";
    private const string SourceScenePath = "Assets/_Sandbox/RunnerTest/RunnerTest.unity";
    private const string ScenePath = "Assets/_Sandbox/LeaderSwitchTest/LeaderSwitchTest.unity";
    private const string VoiceSettingsPath = "Assets/_Project/Data/VoiceSettings.asset";
    private const string AbilityTablePath = "Assets/_Project/Data/AbilityTable.asset";

    [MenuItem("Tools/Create Leader Switch Test")]
    public static void Create()
    {
        AddIdentityToPrefab();

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null &&
            !AssetDatabase.CopyAsset(SourceScenePath, ScenePath))
        {
            Debug.LogError("[先頭交代] 元のシーンを複製できません: " + SourceScenePath);
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        // 元シーンのキー1〜4の入れ替えと衝突しないよう、確認用ドライバーを外す
        foreach (RunnerTestDriver driver in Object.FindObjectsByType<RunnerTestDriver>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Object.DestroyImmediate(driver.gameObject);
        }

        RunnerTrain train = Object.FindAnyObjectByType<RunnerTrain>();
        if (train == null)
        {
            Debug.LogError("[先頭交代] シーンに RunnerTrain がありません");
            return;
        }

        NameMembers(train);

        VoiceAbilityInput voice = CreateVoice();

        var root = new GameObject("LeaderSwitch");
        var leaderSwitch = root.AddComponent<LeaderSwitch>();
        SetReference(leaderSwitch, "_train", train);
        SetReference(leaderSwitch, "_voiceInput", voice);

        var driverObject = new GameObject("LeaderSwitchTestDriver");
        var testDriver = driverObject.AddComponent<LeaderSwitchTestDriver>();
        SetReference(testDriver, "_leaderSwitch", leaderSwitch);
        SetReference(testDriver, "_train", train);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[先頭交代] LeaderSwitchTest.unity を作りました");
    }

    private static void AddIdentityToPrefab()
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (contents.GetComponent<RunnerIdentity>() == null)
        {
            contents.AddComponent<RunnerIdentity>();
        }

        PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath);
        PrefabUtility.UnloadPrefabContents(contents);
    }

    private static void NameMembers(RunnerTrain train)
    {
        for (int i = 0; i < train.Members.Count; i++)
        {
            RunnerIdentity identity = train.Members[i].GetComponent<RunnerIdentity>();
            if (identity == null)
            {
                continue;
            }

            var serialized = new SerializedObject(identity);
            serialized.FindProperty("_playerName").stringValue = "プレイヤー" + (i + 1);
            serialized.ApplyModifiedProperties();
        }
    }

    private static VoiceAbilityInput CreateVoice()
    {
        var settings = AssetDatabase.LoadAssetAtPath<VoiceSettings>(VoiceSettingsPath);
        var table = AssetDatabase.LoadAssetAtPath<AbilityTable>(AbilityTablePath);
        if (settings == null || table == null)
        {
            Debug.LogWarning("[先頭交代] VoiceSettings か AbilityTable が見つからないため、音声は置かずキー確認だけにします");
            return null;
        }

        var voiceObject = new GameObject("Voice");
        voiceObject.AddComponent<MicrophoneSource>();
        var activator = voiceObject.AddComponent<AbilityActivator>();
        SetReference(activator, "_abilityTable", table);
        var input = voiceObject.AddComponent<VoiceAbilityInput>();
        SetReference(input, "_settings", settings);
        SetReference(input, "_abilityTable", table);
        SetReference(input, "_abilityActivator", activator);
        return input;
    }

    private static void SetReference(Object target, string fieldName, Object value)
    {
        var serialized = new SerializedObject(target);
        serialized.FindProperty(fieldName).objectReferenceValue = value;
        serialized.ApplyModifiedProperties();
    }
}
