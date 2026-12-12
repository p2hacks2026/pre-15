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

/// <summary>本番の命名整理を独立した検証環境で試してから適用する一時ツール。</summary>
public sealed class ProjectRefactoringSetup : EditorWindow
{
    private const string ProjectRoot = "Assets/_Project";
    private const string SandboxRoot = "Assets/_Sandbox/RefactoringTest";
    private const string CopyRoot = SandboxRoot + "/Copies";
    private const string SourceScene = ProjectRoot + "/Scenes/EscapeStage.unity";
    private const string TestScene = SandboxRoot + "/RefactoringTest.unity";
    private const string SettingsRelative = "/Data/GimmickPlacementSettings.asset";
    private const string ValidatedKey = "Pre15.RefactoringTest.Validated";
    private static readonly Regex LaserPrefix =
        new Regex(@"^Gimmick_Laser_224_(?:[0-9]{2}|K[0-9]{2})_");
    private static readonly Regex LobbyMember = new Regex(@"^UI206Member([0-3])$");
    private static readonly Dictionary<string, string> ExactNames = new Dictionary<string, string>
    {
        { "Runner_Mvp", "RunnerCharacter" },
        { "Panel_Mvp_0", "StageSection" },
        { "StageLighting_210", "StageLighting" },
        { "M_Mvp_Ground", "M_Ground" },
        { "M_Mvp_Stripe", "M_Stripe" },
        { "M_Mvp_Wall", "M_Wall" },
        { "M_Mvp_Member1", "M_RunnerDefault" },
        { "UI206ResultText", "StyledResultText" }
    };

    [MenuItem("Tools/Refactoring/Setup")]
    public static void Open() => GetWindow<ProjectRefactoringSetup>("Refactoring");

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "Preview → Create Sandbox → Apply to Sandbox → Validate の順に操作してください。\n" +
            "Sandboxのプレイ確認後にのみ本番へ適用します。元の本番シーンと共有アセットを直接上書きしません。",
            MessageType.Info);

        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode ||
            EditorApplication.isCompiling))
        {
            if (GUILayout.Button("Preview")) Run(Preview);
            if (GUILayout.Button("Create Sandbox")) Run(CreateSandbox);
            if (GUILayout.Button("Apply to Sandbox")) Run(ApplyToSandbox);
            if (GUILayout.Button("Validate")) Run(Validate);
            EditorGUILayout.Space();
            if (GUILayout.Button("Apply to Production")) Run(ApplyToProduction);
        }

        EditorGUILayout.LabelField("Sandbox", AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) != null
            ? "生成済み" : "未生成");
        EditorGUILayout.LabelField("Sandbox検査", SessionState.GetBool(ValidatedKey, false)
            ? "実施済み（プレイ確認は別途必要）" : "未実施");
    }

    private static void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            SessionState.SetBool(ValidatedKey, false);
            Debug.LogError("[リファクタリング] 処理を中止しました。\n" + exception);
            EditorUtility.DisplayDialog("処理中止",
                "Consoleで原因を確認してください。途中まで適用された変更がある場合はGitの差分を確認してください。",
                "閉じる");
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    private static string NewName(string name)
    {
        if (ExactNames.TryGetValue(name, out string mapped)) return mapped;
        if (LaserPrefix.IsMatch(name)) return LaserPrefix.Replace(name, "Gimmick_Laser_");
        if (LobbyMember.IsMatch(name)) return LobbyMember.Replace(name, "MemberCard$1");
        if (name.StartsWith("UI206", StringComparison.Ordinal) && name.Length > 5)
            return name.Substring(5);
        return name;
    }

    private static string[] AssetPaths(string root, string extension)
    {
        return AssetDatabase.GetAllAssetPaths()
            .Where(path => path.StartsWith(root + "/", StringComparison.Ordinal) &&
                path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] PrefabPaths(string root) => AssetPaths(root, ".prefab");

    private static string[] ScenePaths(string root) => AssetPaths(root, ".unity");

    private static GameObject PrefabRoot(string path)
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (root == null) throw new InvalidOperationException("Prefabを読み込めません: " + path);
        return root;
    }

    private static IEnumerable<GameObject> Objects(GameObject root)
    {
        return root.GetComponentsInChildren<Transform>(true).Select(transform => transform.gameObject);
    }

    private static IEnumerable<GameObject> Objects(Scene scene)
    {
        return scene.GetRootGameObjects().SelectMany(Objects);
    }

    private static Dictionary<string, string> AssetRenames(string root)
    {
        var paths = PrefabPaths(root).Concat(AssetPaths(root, ".mat"));
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            string name = NewName(stem);
            if (stem == name) continue;
            string destination = path.Substring(0, path.LastIndexOf('/') + 1) +
                name + Path.GetExtension(path);
            if (!destinations.Add(destination) ||
                AssetDatabase.LoadMainAssetAtPath(destination) != null)
                throw new InvalidOperationException("改名先が重複しています: " + destination);
            result.Add(path, name);
        }
        return result;
    }

    private static void CheckSiblingNames(IEnumerable<GameObject> objects, string path)
    {
        // 同名の装飾が既に存在する場合は維持する。異なる名前を同一にする変更だけを止める。
        foreach (var siblings in objects.GroupBy(item => item.transform.parent))
        {
            foreach (var group in siblings.GroupBy(item => NewName(item.name), StringComparer.Ordinal))
            {
                if (group.Select(item => item.name).Distinct(StringComparer.Ordinal).Count() > 1)
                    throw new InvalidOperationException("改名による兄弟名の衝突: " + path + " / " + group.Key);
            }
        }
    }

    private static List<string> NameChanges(IEnumerable<GameObject> objects, string path)
    {
        var list = objects.ToList();
        CheckSiblingNames(list, path);
        return list.Where(item => NewName(item.name) != item.name)
            .Select(item => path + " / " + item.name + " → " + NewName(item.name)).ToList();
    }

    private static GimmickPlacementSettings LoadSettings(string root)
    {
        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(root + SettingsRelative);
        if (settings == null) throw new InvalidOperationException("ギミック配置設定が見つかりません: " + root);
        return settings;
    }

    private static int CountEntryRenames(GimmickPlacementSettings settings)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        int count = 0;
        foreach (var entry in settings.Entries)
        {
            if (entry == null) throw new InvalidOperationException("空のギミック候補があります。");
            string name = NewName(entry.Name ?? "");
            if (!names.Add(name))
                throw new InvalidOperationException("候補名が重複しています: " + name);
            if (entry.Name != name) count++;
        }
        return count;
    }

    private static void WithScene(string path, Func<Scene, bool> action, bool save)
    {
        Scene scene = SceneManager.GetSceneByPath(path);
        bool opened = !scene.IsValid() || !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        try
        {
            bool changed = action(scene);
            if (save && changed)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException("シーンの保存に失敗しました: " + path);
            }
        }
        finally
        {
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static void Preview()
    {
        var renames = AssetRenames(ProjectRoot);
        var changes = new List<string>();
        foreach (var pair in renames) changes.Add(pair.Key + " → " + pair.Value);
        foreach (string path in PrefabPaths(ProjectRoot))
            changes.AddRange(NameChanges(Objects(PrefabRoot(path)), path));
        foreach (string path in ScenePaths(ProjectRoot))
            WithScene(path, scene =>
            {
                changes.AddRange(NameChanges(Objects(scene), path));
                return false;
            }, false);

        int entries = CountEntryRenames(LoadSettings(ProjectRoot));
        Debug.Log("[リファクタリング] アセット改名 " + renames.Count + " 件、候補名 " + entries +
            " 件、Hierarchyを含む変更候補 " + changes.Count + " 件\n" + string.Join("\n", changes));
    }

    private static HashSet<string> GetCopySources()
    {
        var sources = new HashSet<string>(AssetRenames(ProjectRoot).Keys, StringComparer.Ordinal);
        var prefabs = PrefabPaths(ProjectRoot);
        foreach (string path in prefabs)
        {
            if (Objects(PrefabRoot(path)).Any(item => item.name != NewName(item.name)))
                sources.Add(path);
        }
        sources.Add(ProjectRoot + SettingsRelative);

        // 改名対象を直接参照するPrefab・設定も複製し、本番側にはApplyしない。
        var candidates = prefabs.Concat(AssetPaths(ProjectRoot, ".asset")).ToArray();
        bool added;
        do
        {
            added = false;
            foreach (string path in candidates)
            {
                if (sources.Contains(path)) continue;
                if (AssetDatabase.GetDependencies(path, false).Any(sources.Contains))
                    added |= sources.Add(path);
            }
        } while (added);
        return sources;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int separator = path.LastIndexOf('/');
        string parent = path.Substring(0, separator);
        EnsureFolder(parent);
        if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, path.Substring(separator + 1))))
            throw new InvalidOperationException("フォルダを作成できません: " + path);
    }

    private static void CopyAsset(string source, string destination)
    {
        EnsureFolder(destination.Substring(0, destination.LastIndexOf('/')));
        if (AssetDatabase.LoadMainAssetAtPath(destination) != null ||
            !AssetDatabase.CopyAsset(source, destination))
            throw new InvalidOperationException("複製できません: " + source + " → " + destination);
    }

    private static bool ConfirmSavedScenes()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            if (SceneManager.GetSceneAt(i).isDirty)
                throw new InvalidOperationException("未保存のシーンがあります。保存してから実行してください。");
        }
        return true;
    }

    private static void CreateSandbox()
    {
        if (AssetDatabase.IsValidFolder(CopyRoot) ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) != null)
            throw new InvalidOperationException("検証環境が既にあります。必要ならUnityで整理してから実行してください。");
        if (!ConfirmSavedScenes()) return;
        SessionState.SetBool(ValidatedKey, false);

        var sources = GetCopySources().OrderBy(path => path, StringComparer.Ordinal).ToArray();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < sources.Length; i++)
        {
            string source = sources[i];
            string destination = CopyRoot + source.Substring(ProjectRoot.Length);
            EditorUtility.DisplayProgressBar("検証用アセットの複製", source, (float)i / sources.Length);
            CopyAsset(source, destination);
            map.Add(source, destination);
        }
        CopyAsset(SourceScene, TestScene);
        AssetDatabase.Refresh();

        // 同じローカルIDのオブジェクトへ参照を差し替える。解決不能な場合は保存しない。
        foreach (var pair in map)
        {
            string destination = pair.Value;
            if (!AssetDatabase.GetDependencies(destination, false).Any(map.ContainsKey)) continue;
            if (destination.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                RemapPrefab(destination, map);
            else
                RemapAsset(destination, map);
        }

        WithScene(TestScene, scene =>
        {
            // 同名の子を持つPrefabを別GUIDのPrefabへ置換すると参照が失われる場合がある。
            // 検証シーンのみ展開して既存オブジェクトを維持し、動的生成用Prefabは複製先を参照する。
            UnpackMappedInstances(scene, map);
            foreach (var item in Objects(scene)) RemapComponents(item, map);
            var networks = Objects(scene).SelectMany(item => item.GetComponents<RunnerNetworkSync>()).ToArray();
            if (networks.Length != 1 || networks[0].GetComponent<RunnerVoiceSync>() == null ||
                networks[0].GetComponent<RunnerGameSync>() == null)
                throw new InvalidOperationException("検証シーンの通信管理を一意に特定できません。");
            using (var serialized = new SerializedObject(networks[0]))
            {
                var solo = serialized.FindProperty("_soloMode");
                if (solo == null) throw new InvalidOperationException("ソロモードの設定がありません。");
                solo.boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            if (PrefabUtility.IsPartOfPrefabInstance(networks[0]))
                PrefabUtility.RecordPrefabInstancePropertyModifications(networks[0]);
            return true;
        }, true);

        foreach (string path in map.Values.Append(TestScene))
        {
            var remaining = AssetDatabase.GetDependencies(path, false)
                .Where(map.ContainsKey).ToArray();
            if (remaining.Length > 0)
                throw new InvalidOperationException("複製前の変更対象への参照が残っています: " + path +
                    "\n" + string.Join("\n", remaining));
        }
        CheckSignatures();
        EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
        Debug.Log("[リファクタリング] Sandbox生成完了: " + sources.Length + " アセット。次に Apply to Sandbox を実行してください。");
    }

    private static void UnpackMappedInstances(Scene scene, Dictionary<string, string> map)
    {
        while (true)
        {
            var instance = Objects(scene).FirstOrDefault(item =>
                PrefabUtility.IsOutermostPrefabInstanceRoot(item) &&
                map.ContainsKey(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(item) ?? ""));
            if (instance == null) return;
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.OutermostRoot,
                InteractionMode.AutomatedAction);
            if (PrefabUtility.IsOutermostPrefabInstanceRoot(instance) &&
                map.ContainsKey(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance) ?? ""))
                throw new InvalidOperationException("検証用Prefabの展開に失敗しました: " + instance.name);
        }
    }

    private static void RemapPrefab(string path, Dictionary<string, string> map)
    {
        string[] before = PrefabIdentities(path);
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            // 現在の対象Prefabの子モデルは共有のまま変更しない。未知の入れ子は安全のため中止する。
            foreach (var item in Objects(root))
            {
                if (PrefabUtility.IsAnyPrefabInstanceRoot(item) &&
                    map.ContainsKey(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(item) ?? ""))
                    throw new InvalidOperationException("複製対象の入れ子Prefabを手動確認してください: " + path);
            }
            bool changed = false;
            foreach (var item in Objects(root)) changed |= RemapComponents(item, map);
            if (changed) SavePrefab(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        VerifyIdentities(path, before);
    }

    private static void RemapAsset(string path, Dictionary<string, string> map)
    {
        foreach (Object item in AssetDatabase.LoadAllAssetsAtPath(path))
        {
            if ((item is ScriptableObject || item is Material) && RemapReferences(item, map))
            {
                EditorUtility.SetDirty(item);
                AssetDatabase.SaveAssetIfDirty(item);
            }
        }
    }

    private static bool RemapComponents(GameObject item, Dictionary<string, string> map)
    {
        bool changed = false;
        foreach (Component component in item.GetComponents<Component>())
        {
            if (component == null) throw new InvalidOperationException("Missing Script: " + item.name);
            if (!RemapReferences(component, map)) continue;
            changed = true;
            if (PrefabUtility.IsPartOfPrefabInstance(component))
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);
        }
        return changed;
    }

    private static bool IsInternalReference(string propertyPath) =>
        propertyPath == "m_Script" || propertyPath == "m_GameObject" ||
        propertyPath == "m_CorrespondingSourceObject" || propertyPath == "m_PrefabInstance" ||
        propertyPath == "m_PrefabAsset" || propertyPath == "m_Father" ||
        propertyPath.StartsWith("m_Children.", StringComparison.Ordinal);

    private static bool RemapReferences(Object target, Dictionary<string, string> map)
    {
        using (var serialized = new SerializedObject(target))
        {
            var property = serialized.GetIterator();
            bool changed = false;
            while (property.Next(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference ||
                    IsInternalReference(property.propertyPath)) continue;
                Object original = property.objectReferenceValue;
                if (original == null || !EditorUtility.IsPersistent(original) ||
                    !map.TryGetValue(AssetDatabase.GetAssetPath(original), out string destination)) continue;
                Object replacement = CorrespondingCopy(original, destination);
                if (replacement == null)
                    throw new InvalidOperationException("複製先の参照を特定できません: " +
                        target.name + " / " + property.propertyPath + " / " + destination);
                property.objectReferenceValue = replacement;
                changed = true;
            }
            if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
            return changed;
        }
    }

    private static Object CorrespondingCopy(Object original, string destination)
    {
        if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(original, out string _, out long id))
            return null;
        var candidates = AssetDatabase.LoadAllAssetsAtPath(destination).AsEnumerable();
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(destination);
        if (root != null)
            candidates = candidates.Concat(Objects(root).SelectMany(item =>
                new Object[] { item }.Concat(item.GetComponents<Component>().Cast<Object>())));
        return candidates.FirstOrDefault(item => item != null && item.GetType() == original.GetType() &&
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(item, out string _, out long localId) &&
            localId == id);
    }

    private static void SavePrefab(GameObject root, string path)
    {
        PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
        if (!success) throw new InvalidOperationException("Prefabの保存に失敗しました: " + path);
    }

    private static string[] PrefabIdentities(string path)
    {
        var keys = new List<string>();
        foreach (var item in Objects(PrefabRoot(path)))
        {
            var objects = new Object[] { item }.Concat(item.GetComponents<Component>().Cast<Object>());
            foreach (Object value in objects)
            {
                if (value == null)
                    throw new InvalidOperationException("Missing Script: " + path + " / " + item.name);
                if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out string guid, out long id))
                    throw new InvalidOperationException("Prefabの参照IDを取得できません: " + path);
                keys.Add(guid + ":" + id + ":" + value.GetType().FullName);
            }
        }
        keys.Sort(StringComparer.Ordinal);
        return keys.ToArray();
    }

    private static void VerifyIdentities(string path, string[] before)
    {
        if (!before.SequenceEqual(PrefabIdentities(path)))
            throw new InvalidOperationException("Prefabの参照IDが変化しました。Gitの差分を確認してください: " + path);
    }

    private static void RenameAssets(string root)
    {
        var plan = AssetRenames(root);
        foreach (var pair in plan)
        {
            string original = pair.Key;
            bool prefab = original.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
            string[] identities = prefab ? PrefabIdentities(original) : null;
            string guid = AssetDatabase.AssetPathToGUID(original);
            string error = AssetDatabase.RenameAsset(original, pair.Value);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(original + ": " + error);
            string destination = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(destination) || Path.GetFileNameWithoutExtension(destination) != pair.Value)
                throw new InvalidOperationException("改名後のGUIDを確認できません: " + original);
            if (prefab) VerifyIdentities(destination, identities);
            else if (AssetDatabase.LoadAssetAtPath<Material>(destination) is Material material &&
                material.name != NewName(material.name))
            {
                material.name = NewName(material.name);
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }
        }
    }

    private static bool RenameHierarchy(IEnumerable<GameObject> objects, string path)
    {
        var list = objects.ToList();
        CheckSiblingNames(list, path);
        bool changed = false;
        foreach (var item in list)
        {
            string name = NewName(item.name);
            if (name == item.name) continue;
            item.name = name;
            if (PrefabUtility.IsPartOfPrefabInstance(item))
                PrefabUtility.RecordPrefabInstancePropertyModifications(item);
            changed = true;
        }
        return changed;
    }

    private static void RenamePrefabHierarchy(string path)
    {
        if (!Objects(PrefabRoot(path)).Any(item => item.name != NewName(item.name))) return;
        string[] before = PrefabIdentities(path);
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            if (RenameHierarchy(Objects(root), path)) SavePrefab(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        VerifyIdentities(path, before);
    }

    private static void RenameEntries(string root)
    {
        var settings = LoadSettings(root);
        int count = CountEntryRenames(settings);
        if (count == 0) return;
        int signature = settings.Signature();
        using (var serialized = new SerializedObject(settings))
        {
            var entries = serialized.FindProperty("_entries");
            if (entries == null || entries.arraySize != settings.Entries.Count)
                throw new InvalidOperationException("配置候補の設定が見つかりません。");
            for (int i = 0; i < entries.arraySize; i++)
            {
                var name = entries.GetArrayElementAtIndex(i).FindPropertyRelative("_name");
                if (name == null) throw new InvalidOperationException("候補名が見つかりません。");
                name.stringValue = NewName(name.stringValue);
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        if (settings.Signature() != signature)
            throw new InvalidOperationException("改名前後で配置設定の署名が異なります。");
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssetIfDirty(settings);
    }

    private static void ApplyNames(string root, string[] scenes)
    {
        // 変更前に衝突を確認し、名前の変更以外は行わない。
        AssetRenames(root);
        CountEntryRenames(LoadSettings(root));
        foreach (string path in PrefabPaths(root))
            CheckSiblingNames(Objects(PrefabRoot(path)), path);
        foreach (string path in scenes)
            WithScene(path, scene =>
            {
                CheckSiblingNames(Objects(scene), path);
                return false;
            }, false);

        RenameAssets(root);
        var prefabs = PrefabPaths(root);
        for (int i = 0; i < prefabs.Length; i++)
        {
            EditorUtility.DisplayProgressBar("Prefabの命名整理", prefabs[i], (float)i / prefabs.Length);
            RenamePrefabHierarchy(prefabs[i]);
        }
        RenameEntries(root);
        foreach (string path in scenes)
            WithScene(path, scene => RenameHierarchy(Objects(scene), path), true);
        AssetDatabase.Refresh();
    }

    private static void CheckSignatures()
    {
        var source = LoadSettings(ProjectRoot);
        var copy = LoadSettings(CopyRoot);
        if (source.Entries.Count != copy.Entries.Count || source.Signature() != copy.Signature())
            throw new InvalidOperationException("本番とSandboxの配置候補数・署名が一致しません。");
    }

    private static void ApplyToSandbox()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) == null)
            throw new InvalidOperationException("Create Sandbox を先に実行してください。");
        if (!ConfirmSavedScenes()) return;
        SessionState.SetBool(ValidatedKey, false);
        CheckSignatures();
        ApplyNames(CopyRoot, new[] { TestScene });
        CheckSignatures();
        EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
        Debug.Log("[リファクタリング] Sandboxへの命名整理が完了しました。Validate とプレイ確認を行ってください。");
    }

    private static void CheckReferences(Object target, string path, List<string> errors)
    {
        using (var serialized = new SerializedObject(target))
        {
            var property = serialized.GetIterator();
            while (property.Next(true))
            {
                if (property.propertyType == SerializedPropertyType.ObjectReference &&
                    !IsInternalReference(property.propertyPath) && property.objectReferenceValue == null &&
                    property.objectReferenceInstanceIDValue != 0)
                    errors.Add(path + " / " + target.name + " / " + property.propertyPath);
            }
        }
    }

    private static void CheckObjects(IEnumerable<GameObject> objects, string path, bool clean, List<string> errors)
    {
        foreach (var item in objects)
        {
            if (clean && NewName(item.name) != item.name)
                errors.Add("未整理の名前: " + path + " / " + item.name);
            foreach (Component component in item.GetComponents<Component>())
            {
                if (component == null) errors.Add("Missing Script: " + path + " / " + item.name);
                else CheckReferences(component, path, errors);
            }
        }
    }

    private static void ValidateScope(string root, string[] scenes, bool clean, bool production)
    {
        var errors = new List<string>();
        var settings = LoadSettings(root);
        if (!settings.Validate(out string settingsError)) errors.Add(settingsError);
        if (clean && CountEntryRenames(settings) > 0) errors.Add("未整理の配置候補名があります。");
        foreach (string path in AssetPaths(root, ".asset"))
        {
            foreach (Object item in AssetDatabase.LoadAllAssetsAtPath(path))
                if (item is ScriptableObject) CheckReferences(item, path, errors);
        }
        foreach (string path in AssetPaths(root, ".mat"))
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null && clean && NewName(material.name) != material.name)
                errors.Add("未整理のマテリアル名: " + path);
        }
        if (clean && AssetRenames(root).Count > 0) errors.Add("未整理のアセット名があります。");
        var prefabs = PrefabPaths(root);
        for (int i = 0; i < prefabs.Length; i++)
        {
            string path = prefabs[i];
            EditorUtility.DisplayProgressBar("参照の確認", path, (float)i / prefabs.Length);
            CheckObjects(Objects(PrefabRoot(path)), path, clean, errors);
        }
        foreach (string path in scenes)
            WithScene(path, scene =>
            {
                CheckObjects(Objects(scene), path, clean, errors);
                return false;
            }, false);

        if (production)
        {
            foreach (string path in prefabs.Concat(scenes).Concat(AssetPaths(root, ".asset")))
            {
                if (AssetDatabase.GetDependencies(path, true).Any(dependency =>
                    dependency.StartsWith("Assets/_Sandbox/", StringComparison.Ordinal)))
                    errors.Add("本番からSandboxへの参照: " + path);
            }
        }
        if (errors.Count > 0)
            throw new InvalidOperationException("参照・命名の検査に失敗しました (" + errors.Count + "件)\n" +
                string.Join("\n", errors.Take(100)));
    }

    private static void Validate()
    {
        SessionState.SetBool(ValidatedKey, false);
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) != null)
        {
            CheckSignatures();
            ValidateScope(CopyRoot, new[] { TestScene }, true, false);
            SessionState.SetBool(ValidatedKey, true);
            Debug.Log("[リファクタリング] Sandboxの静的参照・命名・配置署名の検査が完了しました。プレイ確認は未実施です。");
        }
        else
        {
            ValidateScope(ProjectRoot, ScenePaths(ProjectRoot), true, true);
            Debug.Log("[リファクタリング] 本番の静的参照・命名の検査が完了しました。");
        }
    }

    private static void ApplyToProduction()
    {
        if (!SessionState.GetBool(ValidatedKey, false) ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) == null)
            throw new InvalidOperationException("先にSandboxのValidateとプレイ確認を行ってください。");
        if (!EditorUtility.DisplayDialog("本番への適用",
            "Sandboxでコンパイル・参照・プレイ動作を確認しましたか？\n" +
            "本番アセットのGUIDを維持して改名し、Hierarchyと候補名を整理します。" +
            "他の担当者が本番アセットを編集していないことも確認してください。",
            "本番に適用", "キャンセル")) return;
        if (!ConfirmSavedScenes()) return;

        CheckSignatures();
        ValidateScope(CopyRoot, new[] { TestScene }, true, false);
        int before = LoadSettings(ProjectRoot).Signature();
        ApplyNames(ProjectRoot, ScenePaths(ProjectRoot));
        if (LoadSettings(ProjectRoot).Signature() != before)
            throw new InvalidOperationException("本番の配置設定の署名が変化しました。");
        CheckSignatures();
        ValidateScope(ProjectRoot, ScenePaths(ProjectRoot), true, true);
        EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
        Debug.Log("[リファクタリング] 本番への適用・静的参照検査が完了しました。本番動作を確認してください。");
    }
}
