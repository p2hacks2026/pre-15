using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#164の一時ツール。ロビー設定の参照だけをPrefabに反映する。</summary>
public static class RandomModeRulePrefabApplyTool
{
    private const string ScenePath = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string PrefabPath = "Assets/_Project/Prefabs/UI/RoomWaitingScreen.prefab";

    private static readonly string[] RuleFields =
    {
        "_rulePanel", "_openRulesButton", "_closeRulesButton", "_modeButton",
        "_difficultyButton", "_callModeButton", "_sectionSlider", "_sectionText", "_ruleStatus"
    };

    [MenuItem("P2HACKS/#164 ルール設定UIの参照をPrefabへ反映")]
    private static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            Debug.LogError("[#164] EscapeStage.unityを開いてから実行してください。");
            return;
        }

        var screens = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RoomWaitingScreen>(true)).ToArray();
        if (screens.Length != 1 ||
            PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(screens[0].gameObject) != PrefabPath)
        {
            Debug.LogError("[#164] 対象のRoomWaitingScreenを一意に特定できません。");
            return;
        }

        var screen = screens[0];
        var source = PrefabUtility.GetCorrespondingObjectFromSourceAtPath(screen, PrefabPath);
        if (source == null)
        {
            Debug.LogError("[#164] 対象Prefabのコンポーネントが見つかりません。");
            return;
        }

        // 全項目を先に検証し、シーンだけに存在するオブジェクトへの参照を適用しない。
        var instance = new SerializedObject(screen);
        var prefab = new SerializedObject(source);
        foreach (string field in RuleFields)
        {
            var property = instance.FindProperty(field);
            var target = prefab.FindProperty(field);
            if (property == null || target == null ||
                property.propertyType != SerializedPropertyType.ObjectReference ||
                target.propertyType != SerializedPropertyType.ObjectReference ||
                property.objectReferenceValue == null ||
                PrefabUtility.GetCorrespondingObjectFromSourceAtPath(property.objectReferenceValue, PrefabPath) == null)
            {
                Debug.LogError("[#164] " + field +
                    " の参照をPrefabに対応付けられません。OpenGameRulesとGameRulePanelのApplyを確認してください。");
                return;
            }
        }

        if (!EditorUtility.DisplayDialog("#164", "ルール設定の9項目だけをPrefabに反映し、本番シーンを保存します。", "反映", "中止")) return;

        int applied = 0;
        foreach (string field in RuleFields)
        {
            // Apply後にオブジェクトが再シリアライズされるため、毎回取得し直す。
            var current = new SerializedObject(screen).FindProperty(field);
            if (!current.prefabOverride) continue;
            PrefabUtility.ApplyPropertyOverride(current, PrefabPath, InteractionMode.UserAction);
            applied++;
        }

        // 実際にPrefab側へ正しい参照が設定されたことを確認する。
        instance = new SerializedObject(screen);
        source = PrefabUtility.GetCorrespondingObjectFromSourceAtPath(screen, PrefabPath);
        prefab = new SerializedObject(source);
        foreach (string field in RuleFields)
        {
            var property = instance.FindProperty(field);
            var expected = PrefabUtility.GetCorrespondingObjectFromSourceAtPath(property.objectReferenceValue, PrefabPath);
            if (expected == null || prefab.FindProperty(field).objectReferenceValue != expected)
            {
                Debug.LogError("[#164] " + field + " の反映確認に失敗しました。Prefabの差分を確認してください。");
                return;
            }
        }

        if (!EditorSceneManager.SaveScene(scene))
        {
            Debug.LogError("[#164] 本番シーンを保存できませんでした。手動で保存してください。");
            return;
        }

        Debug.Log($"[#164] ルール設定UIの参照9項目を確認しました。新規Apply: {applied}項目。");
    }
}
