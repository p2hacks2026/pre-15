using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>#164の一時ツール。検証シーンに残る旧ルール設定UIだけを整理する。</summary>
public static class RandomModeRuleOverrideCleanupTool
{
    private const string PrefabPath = "Assets/_Project/Prefabs/UI/RoomWaitingScreen.prefab";
    private static readonly string[] ScenePaths =
    {
        "Assets/_Sandbox/SoloPlayTest/SoloPlayTest.unity",
        "Assets/_Sandbox/GameRuleSettingsTest/EscapeStageRuleSettingsTest.unity",
        "Assets/_Sandbox/SectionStageTest/EscapeStageSectionTest.unity",
        "Assets/_Sandbox/GimmickDifficultyTest/GimmickDifficultyTest.unity"
    };
    private static readonly string[] RuleFields =
    {
        "_rulePanel", "_openRulesButton", "_closeRulesButton", "_modeButton",
        "_difficultyButton", "_callModeButton", "_sectionSlider", "_sectionText", "_ruleStatus"
    };
    private static readonly string[] NameFields =
    {
        "_playerNameInput", "_registerNameButton", "_playerNameStatus"
    };

    [MenuItem("P2HACKS/#164 検証シーンの重複ルールUIを整理")]
    private static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            PrefabStageUtility.GetCurrentPrefabStage() != null) return;
        if (!EditorUtility.DisplayDialog("#164", "検証4シーンの旧ルールUIと参照Overrideだけを解除します。", "実行", "中止")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty || string.IsNullOrEmpty(SceneManager.GetSceneAt(i).path))
            {
                Debug.LogError("[#164] 開いているシーンをすべて保存してから実行してください。");
                return;
            }
        var setup = EditorSceneManager.GetSceneManagerSetup();
        int saved = 0;
        try
        {
            // 全シーンの構造を確認してから変更を始める。
            foreach (string path in ScenePaths)
                Process(EditorSceneManager.OpenScene(path, OpenSceneMode.Single), false);
            foreach (string path in ScenePaths)
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                if (Process(scene, true))
                {
                    if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("保存失敗: " + path);
                }
                saved++;
                Debug.Log("[#164] 整理・参照確認済み: " + path);
            }
            EditorSceneManager.RestoreSceneManagerSetup(setup);
            Debug.Log("[#164] 4シーンの重複ルールUI整理が完了しました。");
        }
        catch (Exception exception)
        {
            // 失敗したシーンの未保存変更は残して確認できるようにする。
            Debug.LogError($"[#164] 処理中断 ({saved}/4シーン完了)。未確認の変更を保存しないでください。\n{exception}");
        }
    }

    private static bool Process(Scene scene, bool apply)
    {
        var screens = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RoomWaitingScreen>(true)).ToArray();
        Require(screens.Length == 1, "RoomWaitingScreenを一意に特定できません。", scene);
        var screen = screens[0];
        var root = PrefabUtility.GetNearestPrefabInstanceRoot(screen.gameObject);
        Require(root != null && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root) == PrefabPath,
            "対象Prefabが一致しません。", scene);
        var source = PrefabUtility.GetCorrespondingObjectFromSourceAtPath(screen, PrefabPath);
        Require(source != null, "Prefabの元コンポーネントがありません。", scene);
        var added = PrefabUtility.GetAddedGameObjects(root).Select(item => item.instanceGameObject).ToArray();
        var old = added.Where(go => go != null && (go.name == "OpenGameRules" || go.name == "GameRulePanel")).ToArray();
        Require(old.Length == 0 || (old.Length == 2 && old.Count(go => go.name == "OpenGameRules") == 1 &&
            old.Count(go => go.name == "GameRulePanel") == 1), "旧UIの構成が想定と異なります。", scene);
        var otherAdded = added.Except(old).ToArray();
        var instance = new SerializedObject(screen);
        var prefab = new SerializedObject(source);
        var nameValues = NameFields.Select(field => instance.FindProperty(field).objectReferenceValue).ToArray();
        bool hasOverride = false;
        foreach (string field in RuleFields)
        {
            var property = instance.FindProperty(field);
            var original = prefab.FindProperty(field);
            Require(property != null && original != null && property.propertyType == SerializedPropertyType.ObjectReference &&
                original.propertyType == SerializedPropertyType.ObjectReference && original.objectReferenceValue != null,
                "Prefabの参照が不正: " + field, scene);
            Require(property.objectReferenceValue != null, "シーンの参照切れ: " + field, scene);
            if (property.prefabOverride)
            {
                hasOverride = true;
                var go = AsGameObject(property.objectReferenceValue);
                Require(go != null && old.Any(item => go == item || go.transform.IsChildOf(item.transform)),
                    "旧UI以外を参照するOverride: " + field, scene);
            }
            else
                Require(PrefabUtility.GetCorrespondingObjectFromSourceAtPath(property.objectReferenceValue, PrefabPath) == original.objectReferenceValue,
                    "継承参照が不正: " + field, scene);
        }
        if (!apply || (!hasOverride && old.Length == 0)) return false;

        // 先に参照をPrefabへ戻してから旧UIだけを取り除く。
        foreach (string field in RuleFields)
        {
            var property = new SerializedObject(screen).FindProperty(field);
            if (property.prefabOverride) PrefabUtility.RevertPropertyOverride(property, InteractionMode.UserAction);
        }
        VerifyReferences(screen, prefab, scene);
        foreach (var go in old)
            PrefabUtility.RevertAddedGameObject(go, InteractionMode.UserAction);
        VerifyReferences(screen, prefab, scene);

        instance = new SerializedObject(screen);
        for (int i = 0; i < NameFields.Length; i++)
            Require(instance.FindProperty(NameFields[i]).objectReferenceValue == nameValues[i],
                "名前登録の参照が変化しました。", scene);
        Require(otherAdded.All(go => go != null && PrefabUtility.IsAddedGameObjectOverride(go)),
            "対象外の追加オブジェクトが変化しました。", scene);
        var remaining = root.GetComponentsInChildren<Transform>(true);
        Require(remaining.Count(t => t.name == "OpenGameRules") == 1 && remaining.Count(t => t.name == "GameRulePanel") == 1,
            "ルールUIが重複しています。", scene);
        EditorSceneManager.MarkSceneDirty(scene);
        return true;
    }

    private static void VerifyReferences(RoomWaitingScreen screen, SerializedObject prefab, Scene scene)
    {
        var instance = new SerializedObject(screen);
        foreach (string field in RuleFields)
        {
            var p = instance.FindProperty(field);
            Require(!p.prefabOverride && p.objectReferenceValue != null &&
                PrefabUtility.GetCorrespondingObjectFromSourceAtPath(p.objectReferenceValue, PrefabPath) == prefab.FindProperty(field).objectReferenceValue,
                "Prefabの参照を継承できません: " + field, scene);
        }
    }

    private static GameObject AsGameObject(Object value) => value is GameObject go ? go : (value as Component)?.gameObject;
    private static void Require(bool valid, string message, Scene scene)
    {
        if (!valid) throw new InvalidOperationException(scene.path + ": " + message);
    }
}
