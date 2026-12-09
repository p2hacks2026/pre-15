using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>#65 一時ツール。本番の参照を保護して旧検証環境を撤去する。</summary>
public static class SandboxResetMenu
{
    private const string MenuRoot = "Tools/Project/Sandbox Reset/";
    private const string Project = "Assets/_Project/";
    private const string Sandbox = "Assets/_Sandbox";
    private const string ScenePath = Project + "Scenes/EscapeStage.unity";
    private const string SampleScene = Project + "Scenes/SampleScene.unity";
    private const string Hud = Project + "Prefabs/UI/HUD.prefab";
    private const string Title = Project + "Prefabs/UI/TitleScreen.prefab";
    private const string Result = Project + "Prefabs/UI/ResultScreen.prefab";
    private const string AbilityViewPath = Project + "Scripts/UI/AbilityView.cs";
    private const string HealthViewPath = Project + "Scripts/UI/HealthView.cs";
    private const string RunnerPrefab = Project + "Prefabs/Player/RunnerPlayer.prefab";
    private const string RunnerMaterialSource = Sandbox + "/RunnerTest/M_RunnerTest_Member1.mat";
    private const string RunnerMaterialTarget = Project + "Art/Materials/M_Runner_Member1.mat";
    private const string RunnerMaterialGuid = "6b56adf83f3e60240a8555145e587865";
    private const string NetworkList = "Assets/DefaultNetworkPrefabs.asset";
    private const string RelayProfile = "Assets/Settings/Build Profiles/RelayValidation.asset";
    private const string VoskSource = Sandbox + "/SpeechRecognitionTest/Plugins";
    private const string VoskFolder = "Assets/_ThirdParty/Vosk";
    private const string VoskTarget = VoskFolder + "/Plugins";
    private const string ToolPath = Project + "Editor/SandboxResetMenu.cs";

    private static readonly string[] Scenarios =
    {
        "Assets/Settings/PlayMode/LocalNetworkTest.asset",
        "Assets/Settings/PlayMode/RelayOnlineTest.asset"
    };

    private static readonly string[] VoskFiles =
    {
        "libvosk.dll", "libgcc_s_seh-1.dll", "libstdc++-6.dll",
        "libwinpthread-1.dll", "libvosk.lib", "vosk_api.h"
    };

    // 旧能力の6クラスとデータは VoiceAbilityInput の変更後に撤去する。
    private static readonly string[] DeferredAbilities =
    {
        Project + "Scripts/System/AbilityActivator.cs",
        Project + "Scripts/System/AbilityActivation.cs",
        Project + "Scripts/System/AbilityEntry.cs",
        Project + "Scripts/System/AbilityTable.cs",
        Project + "Scripts/System/AbilityType.cs",
        Project + "Scripts/System/AbilityFailReason.cs",
        Project + "Data/AbilityTable.asset"
    };

    private static readonly string[] LegacyPaths =
    {
        Project + "Scripts/Player/PlayerMovement.cs",
        Project + "Scripts/Player/PlayerLook.cs",
        Project + "Scripts/Player/PlayerHealth.cs",
        Project + "Scripts/Player/SpeedUpAbility.cs",
        Project + "Scripts/Player/AbilityKeyboardInput.cs",
        Project + "Scripts/Enemy/EnemyAI.cs",
        Project + "Scripts/Common/IDamageable.cs",
        HealthViewPath,
        AbilityViewPath,
        Project + "Prefabs/Player/Player.prefab",
        Project + "Prefabs/Enemy/Enemy.prefab",
        RelayProfile
    };

    private static readonly string[] OptionalMaterials =
    {
        Project + "Art/Materials/M_Temp_Player.mat",
        Project + "Art/Materials/M_Temp_Enemy.mat"
    };

    private sealed class ResetPlan
    {
        public readonly List<string> DeletePaths = new();
        public readonly List<string> Blockers = new();
        public readonly List<string> Keep = new();
    }

    [MenuItem(MenuRoot + "Preview Reset")]
    public static void PreviewReset()
    {
        try
        {
            AssetDatabase.Refresh();
            ResetPlan plan = BuildPlan();
            CheckReferences(plan, true);
            LogPlan(plan);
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
            ResetPlan plan = BuildPlan();
            CheckReferences(plan, true);
            LogPlan(plan);
            if (plan.Blockers.Count != 0) return;

            if (!EditorUtility.DisplayDialog("#65 Sandbox Reset",
                "Voskと本番で必要なマテリアルを保護し、本番の参照と設定を整理してから、Consoleに表示した旧資産を削除します。" +
                "\nSandboxの未コミット資産も対象です。必要なものがないことを確認してください。" +
                "\n旧能力の6クラスと設定データは次の工程まで残します。",
                "実行", "中止")) return;

            MoveVosk();
            MoveRunnerMaterial();
            RepairNetworkList();
            RepairScenarios();
            RepairBuildScenes();

            Scene scene = SceneManager.GetActiveScene();
            RemovePrefabParts(scene, Hud, "AbilityView", null);
            RemovePrefabParts(scene, Hud, "HealthView", null);
            RemovePrefabParts(scene, Title, null, "StartButton");
            RemovePrefabParts(scene, Result, null, "HintText");
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("本番シーンを保存できません。");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // 予定していた修正も含め、削除前に残存参照を再検査する。
            plan = BuildPlan();
            CheckReferences(plan, false);
            LogPlan(plan);
            if (plan.Blockers.Count != 0)
            {
                Debug.LogError("[#65] 削除は中断しました。先行した移設・設定変更を確認してください。");
                return;
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string p in plan.DeletePaths)
                {
                    if (!Exists(p)) continue;
                    if (!AssetDatabase.DeleteAsset(p))
                        throw new InvalidOperationException("削除できません: " + p);
                    Debug.Log("[#65] 削除: " + p);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[#65] 第1段階の削除処理が終了しました。再コンパイル後に Validate Reset を実行してください。");
        }
        catch (Exception ex)
        {
            Debug.LogError("[#65] リセットを中断しました。部分的な変更が残る場合があります。Git差分を確認してください。\n" + ex);
        }
    }

    [MenuItem(MenuRoot + "Validate Reset")]
    public static void ValidateReset()
    {
        try
        {
            RequireReady();
            ResetPlan plan = BuildPlan();
            CheckReferences(plan, false);
            if (plan.DeletePaths.Count != 0)
                plan.Blockers.Add("未削除: " + string.Join(", ", plan.DeletePaths));
            if (Exists(VoskSource) || !VoskFilesPresent(VoskTarget))
                plan.Blockers.Add("Voskの移設を確認できません。");
            if (Exists(RunnerMaterialSource) || !IsRunnerMaterial(RunnerMaterialTarget))
                plan.Blockers.Add("RunnerPlayerのマテリアル移設を確認できません。");

            EditorBuildSettingsScene[] scenes = EditorBuildSettings.globalScenes;
            if (!scenes.Any(s => s.path == ScenePath && s.enabled) ||
                scenes.Any(s => s.path == SampleScene || IsSandbox(s.path)))
                plan.Blockers.Add("Global Scene List を確認してください。");

            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                CheckMissing(root, ScenePath, plan.Blockers);

            foreach (string p in RetainedAssets(plan).Where(p => p.EndsWith(".prefab", StringComparison.Ordinal)))
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (prefab != null) CheckMissing(prefab, p, plan.Blockers);
            }

            foreach (string p in RetainedAssets(plan))
                foreach (string dep in AssetDatabase.GetDependencies(p, false))
                    if (IsSandbox(dep)) plan.Blockers.Add(p + " -> " + dep);

            if (plan.Blockers.Count != 0)
            {
                LogPlan(plan);
                return;
            }

            Debug.Log("[#65] 第1段階の静的検査に合格しました。Sandbox、旧プレハブ・旧スクリプト、Vosk配置を確認しました。" +
                "\n旧能力の6クラスと設定データは次の工程まで残します。Unityで実際の動作確認を行ってください。");
        }
        catch (Exception ex)
        {
            Debug.LogError("[#65] 確認を中断: " + ex);
        }
    }

    private static ResetPlan BuildPlan()
    {
        var plan = new ResetPlan();
        if (!AssetDatabase.IsValidFolder(Sandbox))
            plan.Blockers.Add("Sandboxルートがありません: " + Sandbox);

        if (Directory.Exists(Sandbox))
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(Sandbox))
            {
                string p = entry.Replace('\\', '/');
                if (p.EndsWith(".meta", StringComparison.Ordinal))
                {
                    if (!Exists(p.Substring(0, p.Length - 5)))
                        plan.Blockers.Add("孤立したmeta: " + p);
                    continue;
                }
                if (p == Sandbox + "/.gitkeep") continue;
                if (!AssetDatabase.IsValidFolder(p) && string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(p)))
                {
                    plan.Blockers.Add("Unityで管理されていないSandbox項目: " + p);
                    continue;
                }
                plan.DeletePaths.Add(p);
            }
        }

        plan.DeletePaths.AddRange(LegacyPaths.Where(Exists));
        foreach (string p in OptionalMaterials.Where(Exists))
            plan.DeletePaths.Add(p);

        // 新仕様・他の素材から参照されている仮マテリアルは残す。
        foreach (string material in OptionalMaterials)
        {
            if (!plan.DeletePaths.Contains(material)) continue;
            if (RetainedAssets(plan).Any(p => AssetDatabase.GetDependencies(p, false).Contains(material)))
            {
                plan.DeletePaths.Remove(material);
                plan.Keep.Add("参照のある仮素材: " + material);
            }
        }

        plan.DeletePaths.Sort(StringComparer.Ordinal);
        plan.Keep.AddRange(DeferredAbilities.Where(Exists));
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            plan.Blockers.Add("本番シーンがありません: " + ScenePath);
        if (Exists(VoskSource) == Exists(VoskTarget))
            plan.Blockers.Add("Voskの移設元・移設先のどちらか一方だけが存在する必要があります。");
        else if (!VoskFilesPresent(Exists(VoskSource) ? VoskSource : VoskTarget))
            plan.Blockers.Add("Voskの必要ファイルが不足しています。");
        if (Exists(RunnerMaterialSource) == Exists(RunnerMaterialTarget))
            plan.Blockers.Add("RunnerPlayerのマテリアルの移設元・移設先のどちらか一方だけが存在する必要があります。");
        else if (!IsRunnerMaterial(Exists(RunnerMaterialSource) ? RunnerMaterialSource : RunnerMaterialTarget))
            plan.Blockers.Add("RunnerPlayerのマテリアルの種類またはGUIDが一致しません。");
        else if (Exists(RunnerMaterialSource))
            plan.Keep.Add("GUIDを維持して移設: " + RunnerMaterialSource + " -> " + RunnerMaterialTarget);
        if (AssetDatabase.GetAssetPath(BuildProfile.GetActiveBuildProfile()) == RelayProfile)
            plan.Blockers.Add("RelayValidationが有効です。Build Profilesで通常のプラットフォームに切り替えてください。");
        return plan;
    }

    private static void CheckReferences(ResetPlan plan, bool allowRepairs)
    {
        string[] typeNames = LegacyPaths.Where(p => p.EndsWith(".cs", StringComparison.Ordinal) &&
            plan.DeletePaths.Contains(p)).Select(Path.GetFileNameWithoutExtension).ToArray();
        foreach (string p in RetainedAssets(plan))
        {
            foreach (string dep in AssetDatabase.GetDependencies(p, false))
            {
                if (!WillDelete(dep, plan) || IsUnder(dep, VoskSource)) continue;
                if (allowRepairs && IsPlannedRepair(p, dep)) continue;
                plan.Blockers.Add("参照: " + p + " -> " + dep);
            }

            if (p == ToolPath || !p.EndsWith(".cs", StringComparison.Ordinal) || !File.Exists(p))
                continue;
            string code = File.ReadAllText(p);
            foreach (string type in typeNames)
                if (Regex.IsMatch(code, @"\b" + Regex.Escape(type) + @"\b"))
                    plan.Blockers.Add("コード参照: " + p + " -> " + type);
        }
    }

    private static bool IsPlannedRepair(string path, string dependency)
    {
        if ((path == Hud || path == ScenePath) &&
            (dependency == AbilityViewPath || dependency == HealthViewPath)) return true;
        if (path == RunnerPrefab && dependency == RunnerMaterialSource) return true;
        if (path == NetworkList && IsSandbox(dependency) &&
            dependency.EndsWith(".prefab", StringComparison.Ordinal)) return true;
        return Scenarios.Contains(path) && IsSandbox(dependency) &&
            dependency.EndsWith(".unity", StringComparison.Ordinal);
    }

    private static IEnumerable<string> RetainedAssets(ResetPlan plan)
    {
        return AssetDatabase.GetAllAssetPaths().Where(p =>
            p.StartsWith("Assets/", StringComparison.Ordinal) &&
            !AssetDatabase.IsValidFolder(p) && !WillDelete(p, plan));
    }

    private static bool WillDelete(string path, ResetPlan plan) =>
        plan.DeletePaths.Any(root => IsUnder(path, root));

    private static bool IsUnder(string path, string root) =>
        path == root || (path != null && path.StartsWith(root + "/", StringComparison.Ordinal));

    private static bool IsSandbox(string path) => IsUnder(path, Sandbox);
    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static bool VoskFilesPresent(string root) =>
        VoskFiles.All(name => File.Exists(root + "/x86_64/" + name));

    private static void RequireReady()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
            EditorApplication.isUpdating || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Play・コンパイル・インポート・Prefab編集を終了してください。");
        Scene scene = SceneManager.GetActiveScene();
        if (SceneManager.sceneCount != 1 || scene.path != ScenePath || scene.isDirty)
            throw new InvalidOperationException("保存済みの EscapeStage.unity だけを開いてください。");
    }

    private static void MoveVosk()
    {
        if (!Exists(VoskSource)) return;
        if (!AssetDatabase.IsValidFolder(VoskFolder))
        {
            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder("Assets/_ThirdParty", "Vosk")))
                throw new InvalidOperationException("Voskフォルダを作成できません。");
        }
        string validation = AssetDatabase.ValidateMoveAsset(VoskSource, VoskTarget);
        if (!string.IsNullOrEmpty(validation)) throw new InvalidOperationException(validation);
        string error = AssetDatabase.MoveAsset(VoskSource, VoskTarget);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        if (!VoskFilesPresent(VoskTarget)) throw new InvalidOperationException("Vosk移設の確認に失敗しました。");
        Debug.Log("[#65] Vosk移設: " + VoskTarget);
    }

    private static bool IsRunnerMaterial(string path) =>
        Exists(path) && AssetDatabase.AssetPathToGUID(path) == RunnerMaterialGuid &&
        AssetDatabase.LoadAssetAtPath<Material>(path) != null;

    private static void MoveRunnerMaterial()
    {
        if (!Exists(RunnerMaterialSource))
        {
            if (!IsRunnerMaterial(RunnerMaterialTarget))
                throw new InvalidOperationException("RunnerPlayerのマテリアルが見つかりません。");
            return;
        }
        if (!IsRunnerMaterial(RunnerMaterialSource) || Exists(RunnerMaterialTarget))
            throw new InvalidOperationException("RunnerPlayerのマテリアルの移設条件が不正です。");
        string validation = AssetDatabase.ValidateMoveAsset(RunnerMaterialSource, RunnerMaterialTarget);
        if (!string.IsNullOrEmpty(validation)) throw new InvalidOperationException(validation);
        string error = AssetDatabase.MoveAsset(RunnerMaterialSource, RunnerMaterialTarget);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        if (!IsRunnerMaterial(RunnerMaterialTarget))
            throw new InvalidOperationException("RunnerPlayerのマテリアルのGUID維持を確認できません。");
        Debug.Log("[#65] マテリアル移設: " + RunnerMaterialTarget);
    }

    private static void RepairNetworkList()
    {
        Object asset = AssetDatabase.LoadMainAssetAtPath(NetworkList);
        if (asset == null) throw new InvalidOperationException("NetworkPrefabsList がありません。");
        var serialized = new SerializedObject(asset);
        SerializedProperty list = serialized.FindProperty("List");
        if (list == null || !list.isArray)
            throw new InvalidOperationException("NetworkPrefabsList の構造を確認できません。");
        for (int i = list.arraySize - 1; i >= 0; i--)
        {
            SerializedProperty element = list.GetArrayElementAtIndex(i);
            bool remove = false;
            foreach (string field in new[] { "Prefab", "SourcePrefabToOverride", "OverridingTargetPrefab" })
            {
                SerializedProperty value = element.FindPropertyRelative(field);
                if (value == null || value.propertyType != SerializedPropertyType.ObjectReference)
                    throw new InvalidOperationException("NetworkPrefabsList の項目を確認できません: " + field);
                if (value.objectReferenceValue != null && IsSandbox(AssetDatabase.GetAssetPath(value.objectReferenceValue)))
                    remove = true;
            }
            if (remove) list.DeleteArrayElementAtIndex(i);
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(asset);
    }

    private static void RepairScenarios()
    {
        SceneAsset scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
        foreach (string p in Scenarios)
        {
            Object asset = AssetDatabase.LoadMainAssetAtPath(p);
            if (asset == null) throw new InvalidOperationException("Play Mode設定がありません: " + p);
            var serialized = new SerializedObject(asset);
            SerializedProperty main = serialized.FindProperty("m_MainEditorInstance");
            SerializedProperty initial = main?.FindPropertyRelative("m_InitialScene");
            SerializedProperty clients = serialized.FindProperty("m_EditorInstances");
            if (initial == null || initial.propertyType != SerializedPropertyType.ObjectReference ||
                clients == null || !clients.isArray)
                throw new InvalidOperationException("Play Mode設定の構造を確認できません: " + p);
            initial.objectReferenceValue = scene;
            for (int i = 0; i < clients.arraySize; i++)
            {
                SerializedProperty value = clients.GetArrayElementAtIndex(i).FindPropertyRelative("m_InitialScene");
                if (value == null || value.propertyType != SerializedPropertyType.ObjectReference)
                    throw new InvalidOperationException("Play Mode参加者設定の構造を確認できません: " + p);
                if (value.objectReferenceValue != null && IsSandbox(AssetDatabase.GetAssetPath(value.objectReferenceValue)))
                    value.objectReferenceValue = scene;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }
    }

    private static void RepairBuildScenes()
    {
        var scenes = EditorBuildSettings.globalScenes.Where(s => s.path != SampleScene &&
            s.path != ScenePath && !IsSandbox(s.path)).ToList();
        scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.globalScenes = scenes.ToArray();
    }

    // 旧コンポーネントや旧UIへの本番インスタンスのOverrideを除いてからPrefabを保存する。
    private static void RemovePrefabParts(Scene scene, string path, string componentName, string childName)
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) throw new InvalidOperationException("Prefabがありません: " + path);
        var targets = new HashSet<Object>();
        if (componentName != null)
            foreach (MonoBehaviour component in asset.GetComponentsInChildren<MonoBehaviour>(true))
                if (component != null && component.GetType().Name == componentName) targets.Add(component);
        if (childName != null)
        {
            Transform[] children = asset.GetComponentsInChildren<Transform>(true).Where(t => t.name == childName).ToArray();
            if (children.Length > 1 || children.Any(t => t.gameObject == asset))
                throw new InvalidOperationException("旧UIの対象が一意ではありません: " + path);
            foreach (Transform child in children)
                foreach (Transform descendant in child.GetComponentsInChildren<Transform>(true))
                {
                    targets.Add(descendant.gameObject);
                    foreach (Component c in descendant.GetComponents<Component>())
                        if (c != null) targets.Add(c);
                }
        }
        if (targets.Count == 0) return;

        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                GameObject instance = t.gameObject;
                if (PrefabUtility.GetOutermostPrefabInstanceRoot(instance) != instance ||
                    PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance) != path) continue;
                PropertyModification[] mods = PrefabUtility.GetPropertyModifications(instance);
                if (mods == null) continue;
                PropertyModification[] kept = mods.Where(m => !targets.Contains(m.target)).ToArray();
                if (kept.Length != mods.Length) PrefabUtility.SetPropertyModifications(instance, kept);
            }

        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            if (componentName != null)
                foreach (MonoBehaviour c in contents.GetComponentsInChildren<MonoBehaviour>(true))
                    if (c != null && c.GetType().Name == componentName) Object.DestroyImmediate(c);
            if (childName != null)
            {
                Transform child = contents.GetComponentsInChildren<Transform>(true).Single(t => t.name == childName);
                Object.DestroyImmediate(child.gameObject);
            }
            if (PrefabUtility.SaveAsPrefabAsset(contents, path) == null)
                throw new InvalidOperationException("Prefabを保存できません: " + path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
        Debug.Log("[#65] 旧表示を撤去: " + path);
    }

    private static void CheckMissing(GameObject root, string path, List<string> blockers)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) != 0)
                blockers.Add("Missing Script: " + path + " / " + t.name);
    }

    private static void LogPlan(ResetPlan plan)
    {
        Debug.Log("[#65] 削除予定 (" + plan.DeletePaths.Count + "):\n" +
            string.Join("\n", plan.DeletePaths) + "\n維持・保留:\n" + string.Join("\n", plan.Keep) +
            "\nVoskとRunnerPlayerのマテリアルを保護し、HUD・旧UI・Netcode登録・Play Mode設定・Global Scene Listを整理します。");
        if (plan.Blockers.Count != 0)
            Debug.LogError("[#65] 中断条件:\n" + string.Join("\n", plan.Blockers.Distinct()));
    }
}
