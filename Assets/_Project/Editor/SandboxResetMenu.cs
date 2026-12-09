using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#65 一時ツール。第1段階の確認後、残りの旧能力資産と不要なシリアライズ情報を撤去する。</summary>
public static class SandboxResetMenu
{
    private const string MenuRoot = "Tools/Project/Sandbox Reset/";
    private const string Project = "Assets/_Project/";
    private const string Sandbox = "Assets/_Sandbox";
    private const string ScenePath = Project + "Scenes/EscapeStage.unity";
    private const string ToolPath = Project + "Editor/SandboxResetMenu.cs";
    private const string TitlePath = Project + "Prefabs/UI/TitleScreen.prefab";
    private const string ResultPath = Project + "Prefabs/UI/ResultScreen.prefab";
    private const string VoskPath = "Assets/_ThirdParty/Vosk/Plugins/x86_64/";
    private const string RunnerMaterial = Project + "Art/Materials/M_Runner_Member1.mat";
    private static readonly string[] LegacyPaths =
    {
        Project + "Scripts/Common/IDamageable.cs",
        Project + "Scripts/Enemy/EnemyAI.cs",
        Project + "Scripts/Player/AbilityKeyboardInput.cs",
        Project + "Scripts/Player/PlayerHealth.cs",
        Project + "Scripts/Player/PlayerLook.cs",
        Project + "Scripts/Player/PlayerMovement.cs",
        Project + "Scripts/Player/SpeedUpAbility.cs",
        Project + "Scripts/UI/AbilityView.cs",
        Project + "Scripts/UI/HealthView.cs",
        Project + "Prefabs/Player/Player.prefab",
        Project + "Prefabs/Enemy/Enemy.prefab",
        "Assets/Settings/Build Profiles/RelayValidation.asset"
    };

    private static readonly string[] AbilityPaths =
    {
        Project + "Scripts/System/AbilityActivation.cs",
        Project + "Scripts/System/AbilityActivator.cs",
        Project + "Scripts/System/AbilityEntry.cs",
        Project + "Scripts/System/AbilityFailReason.cs",
        Project + "Scripts/System/AbilityTable.cs",
        Project + "Scripts/System/AbilityType.cs",
        Project + "Data/AbilityTable.asset"
    };

    private static readonly string[] VoskFiles =
    {
        "libvosk.dll", "libgcc_s_seh-1.dll", "libstdc++-6.dll",
        "libwinpthread-1.dll", "libvosk.lib", "vosk_api.h"
    };

    [MenuItem(MenuRoot + "Preview Reset")]
    public static void PreviewReset()
    {
        try
        {
            AssetDatabase.Refresh();
            LogPlan(CheckReferences());
        }
        catch (Exception ex)
        {
            Debug.LogError("[#65] 事前検査を中断: " + ex);
        }
    }

    [MenuItem(MenuRoot + "Execute Reset")]
    public static void ExecuteReset()
    {
        try
        {
            RequireReady();
            AssetDatabase.Refresh();
            List<string> blockers = CheckReferences();
            LogPlan(blockers);
            if (blockers.Count != 0) return;

            if (!EditorUtility.DisplayDialog("#65 Sandbox Reset",
                "旧能力の6クラスと設定データを削除し、不要なPrefab Overrideを整理します。",
                "実行", "中止")) return;

            CleanSerializedData();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            blockers = CheckReferences();
            if (blockers.Count != 0)
            {
                LogPlan(blockers);
                return;
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in AbilityPaths.Where(Exists))
                {
                    if (!AssetDatabase.DeleteAsset(path))
                        throw new InvalidOperationException("削除できません: " + path);
                    Debug.Log("[#65] 削除: " + path);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[#65] 第2段階の削除処理が終了しました。再コンパイル後に Validate Reset を実行してください。");
        }
        catch (Exception ex)
        {
            Debug.LogError("[#65] リセットを中断しました。Git差分を確認してください。\n" + ex);
        }
    }

    [MenuItem(MenuRoot + "Validate Reset")]
    public static void ValidateReset()
    {
        try
        {
            RequireReady();
            List<string> blockers = CheckReferences();
            foreach (string path in AbilityPaths.Where(Exists))
                blockers.Add("未削除: " + path);

            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                CheckMissing(root, ScenePath, blockers);

            foreach (string path in RetainedAssets().Where(p => p.EndsWith(".prefab", StringComparison.Ordinal)))
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab != null) CheckMissing(prefab, path, blockers);
            }

            if (blockers.Count != 0)
            {
                LogPlan(blockers);
                return;
            }

            Debug.Log("[#65] 第2段階の静的検査に合格しました。Unityで本番環境の基本動作を確認してください。");
        }
        catch (Exception ex)
        {
            Debug.LogError("[#65] 確認を中断: " + ex);
        }
    }

    private static List<string> CheckReferences()
    {
        var blockers = new List<string>();
        if (!AssetDatabase.IsValidFolder(Sandbox))
            blockers.Add("Sandboxルートがありません。");
        else
            foreach (string entry in Directory.EnumerateFileSystemEntries(Sandbox))
                if (Path.GetFileName(entry) != ".gitkeep")
                    blockers.Add("第1段階の未削除項目: " + entry);

        foreach (string path in LegacyPaths.Where(Exists))
            blockers.Add("第1段階の未削除項目: " + path);
        foreach (string file in VoskFiles)
            if (!File.Exists(VoskPath + file)) blockers.Add("Voskの不足: " + file);
        if (AssetDatabase.AssetPathToGUID(RunnerMaterial) != "6b56adf83f3e60240a8555145e587865")
            blockers.Add("RunnerPlayerのマテリアルのGUIDが一致しません。");

        EditorBuildSettingsScene[] scenes = EditorBuildSettings.globalScenes;
        if (!scenes.Any(s => s.path == ScenePath && s.enabled) ||
            scenes.Any(s => s.path == Project + "Scenes/SampleScene.unity" || IsSandbox(s.path)))
            blockers.Add("Global Scene List を確認してください。");

        var deleting = new HashSet<string>(AbilityPaths);
        string[] names = AbilityPaths.Where(p => p.EndsWith(".cs", StringComparison.Ordinal))
            .Select(Path.GetFileNameWithoutExtension).ToArray();

        foreach (string path in RetainedAssets())
        {
            foreach (string dep in AssetDatabase.GetDependencies(path, false))
                if (deleting.Contains(dep) || IsSandbox(dep))
                    blockers.Add("参照: " + path + " -> " + dep);

            if (path == ToolPath || !path.EndsWith(".cs", StringComparison.Ordinal) || !File.Exists(path))
                continue;
            string code = File.ReadAllText(path);
            foreach (string name in names)
                if (Regex.IsMatch(code, @"\b" + Regex.Escape(name) + @"\b"))
                    blockers.Add("コード参照: " + path + " -> " + name);
        }

        return blockers.Distinct().ToList();
    }

    private static IEnumerable<string> RetainedAssets()
    {
        return AssetDatabase.GetAllAssetPaths().Where(p =>
            p.StartsWith("Assets/", StringComparison.Ordinal) &&
            !AssetDatabase.IsValidFolder(p) && !AbilityPaths.Contains(p) && !IsSandbox(p));
    }

    private static bool IsSandbox(string path) =>
        path == Sandbox || (path != null && path.StartsWith(Sandbox + "/", StringComparison.Ordinal));

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static void RequireReady()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
            EditorApplication.isUpdating || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Play・コンパイル・インポート・Prefab編集を終了してください。");
        Scene scene = SceneManager.GetActiveScene();
        if (SceneManager.sceneCount != 1 || scene.path != ScenePath || scene.isDirty)
            throw new InvalidOperationException("保存済みの EscapeStage.unity だけを開いてください。");
    }

    private static void CleanSerializedData()
    {
        Scene scene = SceneManager.GetActiveScene();

        // 削除されたフィールドに対するOverrideだけを除去する。
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                GameObject instance = t.gameObject;
                if (PrefabUtility.GetOutermostPrefabInstanceRoot(instance) != instance) continue;
                string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance);
                if (path != TitlePath && path != ResultPath) continue;
                PropertyModification[] mods = PrefabUtility.GetPropertyModifications(instance);
                if (mods == null) continue;
                PropertyModification[] kept = mods.Where(m => !IsObsoleteOverride(path, m)).ToArray();
                if (kept.Length != mods.Length) PrefabUtility.SetPropertyModifications(instance, kept);
            }

        // Unityによる再シリアライズで削除済みフィールドを除去する。
        AssetDatabase.ForceReserializeAssets(new[] { TitlePath, ResultPath },
            ForceReserializeAssetsOptions.ReserializeAssets);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("本番シーンを保存できません。");
    }

    private static bool IsObsoleteOverride(string path, PropertyModification mod)
    {
        if (path == TitlePath && mod.target is TitleScreen)
            return mod.propertyPath == "_gameFlow" || mod.propertyPath == "_startButton" ||
                mod.propertyPath == "_settingsScreen";
        if (path == ResultPath && mod.target is ResultScreen)
            return mod.propertyPath == "_gameFlow" || mod.propertyPath == "_offlineHint";
        return false;
    }

    private static void CheckMissing(GameObject root, string path, List<string> blockers)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) != 0)
                blockers.Add("Missing Script: " + path + " / " + t.name);
    }

    private static void LogPlan(List<string> blockers)
    {
        Debug.Log("[#65] 第2段階の削除予定:\n" + string.Join("\n", AbilityPaths.Where(Exists)));
        if (blockers.Count != 0)
            Debug.LogError("[#65] 中断条件:\n" + string.Join("\n", blockers));
    }
}
