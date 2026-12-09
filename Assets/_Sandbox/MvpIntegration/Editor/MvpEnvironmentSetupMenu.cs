using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>#87の本番化・参照確認・Sandbox複製を、人のメニュー操作で行う。</summary>
internal static class MvpEnvironmentSetupMenu
{
    private const string MenuRoot = "Tools/P2Hacks/MVP/";
    private const string SandboxRoot = "Assets/_Sandbox/";
    private const string SourcePath = SandboxRoot + "NetworkTest/OnlineRoomUI/OnlineRoomUI.unity";
    private const string ProductionPath = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string HudPath = "Assets/_Project/Prefabs/UI/HUD.prefab";
    private const string MaterialRoot = "Assets/_Project/Art/Materials/";

    [MenuItem(MenuRoot + "Create Production", true)]
    [MenuItem(MenuRoot + "Validate Production", true)]
    [MenuItem(MenuRoot + "Create Sandbox Copy", true)]
    private static bool CanRun() =>
        !EditorApplication.isPlayingOrWillChangePlaymode &&
        !EditorApplication.isCompiling && PrefabStageUtility.GetCurrentPrefabStage() == null;

    [MenuItem(MenuRoot + "Create Production")]
    private static void CreateProduction()
    {
        if (!CanRun()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ProductionPath) != null)
        {
            Debug.Log("[MVP] 本番シーンは作成済みです。上書きせず確認します。");
            ValidateProduction();
            return;
        }
        if (!PrepareScene(SourcePath)) return;

        bool isSaved = false;
        var created = new List<string>();
        try
        {
            RequireUnused(ProductionPath);
            Scene scene = SceneManager.GetActiveScene();
            StageGenerator stage = FindSingle<StageGenerator>(scene);
            RunnerNetworkSync network = FindSingle<RunnerNetworkSync>(scene);

            // 複製先からだけ取り外す。元シーン・スクリプト・HUDの設定は変更しない。
            foreach (MonoBehaviour component in FindAll<MonoBehaviour>(scene))
            {
                if (component == null) continue;
                string name = component.GetType().Name;
                if (name != "VoiceSyncTestDriver" && name != "GameSyncTestDriver") continue;
                if (component.enabled)
                    throw new InvalidOperationException("検証用コンポーネントが有効です: " + name);
                Object.DestroyImmediate(component);
            }

            var materials = new Dictionary<string, Material>();
            var panels = new Dictionary<GameObject, GameObject>();
            var stageProperties = new SerializedObject(stage);
            SerializedProperty sequence = RequireProperty(stageProperties, "_sequence");
            if (!sequence.isArray || sequence.arraySize == 0)
                throw new InvalidOperationException("ステージのパネルが未設定です。");
            for (int i = 0; i < sequence.arraySize; i++)
            {
                SerializedProperty entry = sequence.GetArrayElementAtIndex(i);
                var source = entry.objectReferenceValue as GameObject;
                if (source == null) throw new InvalidOperationException("パネルの参照がありません。");
                if (!panels.TryGetValue(source, out GameObject panel))
                {
                    string destination = "Assets/_Project/Prefabs/Stage/Panel_Mvp_" + panels.Count + ".prefab";
                    panel = PromotePrefab(source, destination, materials, created);
                    panels.Add(source, panel);
                }
                entry.objectReferenceValue = panel;
            }
            stageProperties.ApplyModifiedPropertiesWithoutUndo();

            var networkProperties = new SerializedObject(network);
            SerializedProperty runnerProperty = RequireProperty(networkProperties, "_runnerPrefab");
            var runner = runnerProperty.objectReferenceValue as RunnerMember;
            if (runner == null) throw new InvalidOperationException("プレイヤーの参照がありません。");
            GameObject runnerPrefab = PromotePrefab(runner.gameObject,
                "Assets/_Project/Prefabs/Player/Runner_Mvp.prefab", materials, created);
            RunnerMember copiedRunner = runnerPrefab.GetComponent<RunnerMember>();
            if (copiedRunner == null) throw new InvalidOperationException("RunnerMemberがありません。");
            runnerProperty.objectReferenceValue = copiedRunner;
            networkProperties.ApplyModifiedPropertiesWithoutUndo();

            CheckScene(scene);
            EnsureFolder("Assets/_Project/Scenes");
            RequireUnused(ProductionPath);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ProductionPath))
                throw new IOException("本番シーンを保存できませんでした。");
            isSaved = true;
            created.Add(ProductionPath);
            AssetDatabase.ImportAsset(ProductionPath, ImportAssetOptions.ForceSynchronousImport);
            CheckNoSandbox(AssetDatabase.GetDependencies(ProductionPath, true));
            Debug.Log("[MVP] 本番シーンを作成しました。動作確認は別途必要です: " + ProductionPath);
        }
        catch (Exception exception)
        {
            Debug.LogError("[MVP] 本番化は完了していません: " + exception.Message +
                "\n作成済みファイルは自動削除しません。Unityで内容を確認してください:\n" +
                string.Join("\n", created));
        }
        finally
        {
            // 失敗した未保存の加工を、元の検証シーンへ保存しない。
            if (!isSaved && SceneManager.GetActiveScene().path == SourcePath)
                EditorSceneManager.OpenScene(SourcePath, OpenSceneMode.Single);
        }
    }

    [MenuItem(MenuRoot + "Validate Production")]
    private static void ValidateProductionMenu() => ValidateProduction();

    private static bool ValidateProduction()
    {
        if (!CanRun() || !PrepareScene(ProductionPath)) return false;
        try
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty)
                throw new InvalidOperationException("本番シーンを保存してから確認してください。");
            CheckScene(scene);
            CheckNoSandbox(AssetDatabase.GetDependencies(ProductionPath, true));
            Debug.Log("[MVP] 構成・参照の確認に通りました。通信・音声・実行時の確認は含みません。");
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError("[MVP] 本番環境の確認に失敗しました: " + exception.Message);
            return false;
        }
    }

    [MenuItem(MenuRoot + "Create Sandbox Copy")]
    private static void CreateSandbox()
    {
        if (!ValidateProduction()) return;
        string path = EditorUtility.SaveFilePanelInProject("Sandboxのコピー先",
            "EscapeStage_Test", "unity", "Issue別の_Sandboxフォルダを選択してください。",
            SandboxRoot);
        if (string.IsNullOrEmpty(path)) return;
        path = path.Replace('\\', '/');
        string directory = Path.GetDirectoryName(path)?.Replace('\\', '/');
        if (!path.StartsWith(SandboxRoot, StringComparison.Ordinal) ||
            directory == SandboxRoot.TrimEnd('/') || path.Split('/').Contains("Editor") ||
            !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/../") || path.Contains("/./") || path.Contains("//") ||
            !Regex.IsMatch(Path.GetFileNameWithoutExtension(path), @"^[A-Za-z0-9_]+$"))
        {
            Debug.LogError("[MVP] Assets/_Sandbox/<作業名>/内に、英数字・アンダースコアの名前で保存してください。");
            return;
        }
        if (!EditorUtility.DisplayDialog("Sandboxの複製",
            "シーンを複製します。Prefab・設定データ・マテリアルはまだ本番と共有されます。" +
            "\n変更するアセットはUnityで別途複製し、コピー先の参照を差し替えてください。",
            "複製", "キャンセル")) return;
        try
        {
            CopyAsset(ProductionPath, path, new List<string>());
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            Debug.Log("[MVP] Sandboxシーンを作成しました。本番アセットへのApplyは行わないでください: " + path);
        }
        catch (Exception exception)
        {
            Debug.LogError("[MVP] Sandboxの複製に失敗しました: " + exception.Message);
        }
    }

    private static GameObject PromotePrefab(GameObject source, string destination,
        Dictionary<string, Material> materials, List<string> created)
    {
        string path = AssetDatabase.GetAssetPath(source);
        if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Prefabアセットではありません。");
        string[] sandboxDependencies = AssetDatabase.GetDependencies(path, true)
            .Where(IsSandbox).ToArray();
        if (sandboxDependencies.Length == 0) return source;
        if (PrefabUtility.GetPrefabAssetType(source) != PrefabAssetType.Regular)
            throw new InvalidOperationException("通常のPrefab以外は自動複製しません: " + path);
        RequireUnused(destination);

        // 既知の仮Prefabとマテリアルだけを採用する。未知のコードやモデルを黙って移さない。
        string[] materialPaths = sandboxDependencies.Where(dependency => dependency != path).ToArray();
        foreach (string dependency in materialPaths)
        {
            if (!dependency.EndsWith(".mat", StringComparison.OrdinalIgnoreCase) ||
                AssetDatabase.LoadAssetAtPath<Material>(dependency) == null)
                throw new InvalidOperationException("手動確認が必要な依存アセットです: " + dependency);
        }
        foreach (string materialPath in materialPaths)
        {
            if (materials.ContainsKey(materialPath)) continue;
            string name = Path.GetFileNameWithoutExtension(materialPath);
            name = name.Replace("M_RunnerTest_", "");
            if (name.StartsWith("M_", StringComparison.Ordinal)) name = name.Substring(2);
            string target = MaterialRoot + "M_Mvp_" + name + ".mat";
            CopyAsset(materialPath, target, created);
            Material material = AssetDatabase.LoadAssetAtPath<Material>(target);
            if (material == null) throw new InvalidOperationException("マテリアルを読み込めません: " + target);
            materials.Add(materialPath, material);
        }

        CopyAsset(path, destination, created);
        GameObject contents = PrefabUtility.LoadPrefabContents(destination);
        try
        {
            foreach (Renderer renderer in contents.GetComponentsInChildren<Renderer>(true))
            {
                Material[] shared = renderer.sharedMaterials;
                for (int i = 0; i < shared.Length; i++)
                {
                    string original = AssetDatabase.GetAssetPath(shared[i]);
                    if (materials.TryGetValue(original, out Material replacement)) shared[i] = replacement;
                }
                renderer.sharedMaterials = shared;
            }
            if (PrefabUtility.SaveAsPrefabAsset(contents, destination) == null)
                throw new IOException("Prefabを保存できません: " + destination);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
        CheckNoSandbox(AssetDatabase.GetDependencies(destination, true));
        return AssetDatabase.LoadAssetAtPath<GameObject>(destination);
    }

    private static void CheckScene(Scene scene)
    {
        RequireRefs(FindSingle<RunnerNetworkSync>(scene), "_train", "_leaderSwitch", "_runnerPrefab");
        RequireRefs(FindSingle<RunnerGameSync>(scene), "_gameFlow", "_chaser", "_exitPoint");
        RequireRefs(FindSingle<RunnerVoiceSync>(scene), "_voiceInput", "_stage");
        RequireRefs(FindSingle<OnlineRoomUI>(scene),
            "_session", "_network", "_game", "_title", "_waiting", "_result", "_settings");
        RequireRefs(FindSingle<VoiceAbilityInput>(scene), "_settings", "_microphone");
        RequireRefs(FindSingle<StageGenerator>(scene), "_train");
        RequireRefs(FindSingle<ExitPoint>(scene), "_train");
        RequireRefs(FindSingle<ChaserMonster>(scene), "_train");
        FindSingle<RelaySessionController>(scene);
        FindSingle<SideViewCamera>(scene);
        FindSingle<TitleScreen>(scene);
        FindSingle<RoomWaitingScreen>(scene);
        FindSingle<ResultScreen>(scene);
        FindSingle<SettingsScreen>(scene);

        RunnerTrain train = FindSingle<RunnerTrain>(scene);
        if (!train.IsNetworkControlled || train.Members.Count != 0 ||
            !RequireProperty(new SerializedObject(FindSingle<GameFlow>(scene)), "_requireStart").boolValue)
            throw new InvalidOperationException("列の初期状態または開始待ち設定が不正です。");
        RequireArray(FindSingle<StageGenerator>(scene), "_sequence");
        RequireArray(FindSingle<RunnerVoiceSync>(scene), "_obstacles");

        GameObject[] hudRoots = scene.GetRootGameObjects()
            .Where(root => PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root) == HudPath).ToArray();
        if (hudRoots.Length != 1) throw new InvalidOperationException("#88のHUD配置を確認してください。");
        bool hasMonsterReference = hudRoots[0].GetComponentsInChildren<MonoBehaviour>(true)
            .Where(component => component != null)
            .Any(component => new SerializedObject(component).FindProperty("_monster")?.objectReferenceValue
                == FindSingle<ChaserMonster>(scene));
        if (!hasMonsterReference) throw new InvalidOperationException("HUDの化け物参照がありません。");

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject) != 0)
                    throw new InvalidOperationException("Missing Scriptがあります: " + transform.name);
            }
        }
        foreach (MonoBehaviour component in FindAll<MonoBehaviour>(scene))
        {
            if (component == null) continue;
            string scriptPath = AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(component));
            if (IsSandbox(scriptPath))
                throw new InvalidOperationException("検証用スクリプトが残っています: " + scriptPath);
            var properties = new SerializedObject(component);
            SerializedProperty property = properties.GetIterator();
            while (property.Next(true))
            {
                if (property.propertyType == SerializedPropertyType.ObjectReference &&
                    property.objectReferenceValue == null && property.objectReferenceInstanceIDValue != 0)
                    throw new InvalidOperationException("参照切れです: " + component.GetType().Name +
                        "." + property.propertyPath);
            }
        }
    }

    private static bool PrepareScene(string path)
    {
        if (!CanRun()) return false;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
        {
            Debug.LogError("[MVP] シーンがありません: " + path);
            return false;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
        // 保存を断った変更を誤ってコピーしないよう、保存済みシーンを開き直す。
        EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        return true;
    }

    private static void CopyAsset(string source, string destination, List<string> created)
    {
        RequireUnused(destination);
        EnsureFolder(Path.GetDirectoryName(destination)?.Replace('\\', '/'));
        if (!AssetDatabase.CopyAsset(source, destination))
            throw new IOException("アセットを複製できません: " + source + " -> " + destination);
        created.Add(destination);
        AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
    }

    private static void RequireUnused(string path)
    {
        if (File.Exists(path) || File.Exists(path + ".meta") ||
            AssetDatabase.LoadMainAssetAtPath(path) != null)
            throw new IOException("既存ファイルは上書きしません: " + path);
    }

    private static void EnsureFolder(string path)
    {
        if (string.IsNullOrEmpty(path) || !(path == "Assets" || path.StartsWith("Assets/", StringComparison.Ordinal)))
            throw new InvalidOperationException("Assets内のフォルダを指定してください。");
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
        EnsureFolder(parent);
        if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, Path.GetFileName(path))))
            throw new IOException("フォルダを作成できません: " + path);
    }

    private static bool IsSandbox(string path) => path.StartsWith(SandboxRoot, StringComparison.Ordinal);

    private static void CheckNoSandbox(IEnumerable<string> paths)
    {
        string[] dependencies = paths.Where(IsSandbox).Distinct().ToArray();
        if (dependencies.Length != 0)
            throw new InvalidOperationException("本番から検証環境への参照があります:\n" +
                string.Join("\n", dependencies));
    }

    private static T[] FindAll<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

    private static T FindSingle<T>(Scene scene) where T : Component
    {
        T[] components = FindAll<T>(scene);
        if (components.Length != 1)
            throw new InvalidOperationException(typeof(T).Name + "が1個ではありません。");
        return components[0];
    }

    private static SerializedProperty RequireProperty(SerializedObject target, string name) =>
        target.FindProperty(name) ?? throw new InvalidOperationException("設定項目がありません: " + name);

    private static void RequireRefs(Object target, params string[] names)
    {
        var properties = new SerializedObject(target);
        foreach (string name in names)
            if (RequireProperty(properties, name).objectReferenceValue == null)
                throw new InvalidOperationException("必須参照がありません: " + target.GetType().Name + "." + name);
    }

    private static void RequireArray(Object target, string name)
    {
        SerializedProperty array = RequireProperty(new SerializedObject(target), name);
        if (!array.isArray || array.arraySize == 0)
            throw new InvalidOperationException("配列が空です: " + name);
        for (int i = 0; i < array.arraySize; i++)
            if (array.GetArrayElementAtIndex(i).objectReferenceValue == null)
                throw new InvalidOperationException("配列の参照がありません: " + name + "[" + i + "]");
    }
}
