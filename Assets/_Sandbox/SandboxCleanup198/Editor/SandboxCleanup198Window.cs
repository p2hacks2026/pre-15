using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#198 のための一時的な検証環境整理ツール。</summary>
public sealed class SandboxCleanup198Window : EditorWindow
{
    private const string Root = "Assets/_Sandbox";
    private const string ToolFolder = Root + "/SandboxCleanup198";
    private const string IntegrationFolder = Root + "/IntegrationPlayTest";
    private const string IntegrationScene = IntegrationFolder + "/IntegrationPlayTest.unity";
    // 今回確認済みの候補だけを対象とする。新規フォルダは自動で保護する。
    private static readonly HashSet<string> CandidateNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "ChaserAnimationTest", "ChaserModelTest", "CountConditionTest", "DynamicRoleTest",
        "GameRuleSettingsTest", "GimmickConditionStructureTest", "GimmickDifficultyTest",
        "GimmickEffectsTest", "GimmickOrConditionTest", "GimmickParallelTest",
        "GimmickSimultaneousTest", "GimmickTest", "GimmickTimingTest", "IntegrationPlayTest",
        "MultiWordObstacleTest", "PeopleConditionTest", "ProgressDecayTest", "RandomPlacementTest",
        "SectionStageTest", "VolumeConditionTest"
    };
    private string[] _protected = Array.Empty<string>();
    private readonly HashSet<string> _selected = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _messages = new List<string>();
    private string[] _folders = Array.Empty<string>();
    private Vector2 _scroll;
    private Vector2 _reportScroll;
    private bool _teamConfirmed;

    [MenuItem("Tools/P2Hacks/198 Sandbox Cleanup")]
    private static void Open()
    {
        GetWindow<SandboxCleanup198Window>("Sandbox Cleanup #198");
    }

    private void OnEnable()
    {
        ReloadFolders();
    }

    private void ReloadFolders()
    {
        string[] children = AssetDatabase.IsValidFolder(Root)
            ? AssetDatabase.GetSubFolders(Root).OrderBy(p => p, StringComparer.Ordinal).ToArray()
            : Array.Empty<string>();
        _folders = children.Where(IsCandidate).ToArray();
        _protected = children.Where(p => !IsCandidate(p)).ToArray();
        _selected.IntersectWith(_folders);
    }

    private static bool IsCandidate(string path)
    {
        return !string.IsNullOrEmpty(path) && path.StartsWith(Root + "/", StringComparison.Ordinal)
            && CandidateNames.Contains(path.Substring(Root.Length + 1));
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("#198 検証環境の整理", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("SoloPlayTest、AssetsPreview、このツール、および新規フォルダは削除対象外です。ルートと .gitkeep も残します。", MessageType.Info);
        EditorGUILayout.LabelField("保護フォルダ", EditorStyles.boldLabel);
        foreach (string folder in _protected)
            EditorGUILayout.LabelField(Path.GetFileName(folder) + "（保護）");
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("すべて選択"))
            {
                _selected.UnionWith(_folders);
                _teamConfirmed = false;
                _messages.Clear();
            }
            if (GUILayout.Button("選択解除"))
            {
                _selected.Clear();
                _teamConfirmed = false;
                _messages.Clear();
            }
            if (GUILayout.Button("再読込"))
            {
                ReloadFolders();
                _teamConfirmed = false;
                _messages.Clear();
            }
        }
        EditorGUILayout.LabelField($"削除候補: {_selected.Count} / {_folders.Length}");
        _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.Height(240));
        foreach (string folder in _folders)
        {
            bool wasSelected = _selected.Contains(folder);
            bool selected = EditorGUILayout.ToggleLeft(Path.GetFileName(folder), wasSelected);
            if (selected == wasSelected) continue;
            if (selected) _selected.Add(folder);
            else _selected.Remove(folder);
            _messages.Clear();
            _teamConfirmed = false;
        }
        EditorGUILayout.EndScrollView();
        _teamConfirmed = EditorGUILayout.ToggleLeft("対象が他の作業で使用中でないことを確認した", _teamConfirmed);
        using (new EditorGUI.DisabledScope(_selected.Count == 0 || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating))
        {
            if (GUILayout.Button("参照チェック（削除なし）"))
                CheckSelection(_selected.OrderBy(p => p, StringComparer.Ordinal).ToArray());
            using (new EditorGUI.DisabledScope(!_teamConfirmed))
            {
                if (GUILayout.Button("再チェックして選択フォルダをゴミ箱へ移動"))
                    DeleteSelected();
            }
        }
        EditorGUILayout.LabelField("確認結果", EditorStyles.boldLabel);
        _reportScroll = EditorGUILayout.BeginScrollView(_reportScroll, GUILayout.MinHeight(120));
        foreach (string message in _messages)
            EditorGUILayout.SelectableLabel(message, EditorStyles.wordWrappedLabel,
                GUILayout.Height(Mathf.Max(22f, EditorStyles.wordWrappedLabel.CalcHeight(new GUIContent(message), Mathf.Max(100f, position.width - 36f)))));
        EditorGUILayout.EndScrollView();
    }

    private static bool IsInside(string path, string folder)
    {
        return !string.IsNullOrEmpty(path) && (path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal));
    }

    private static bool IsSelected(string path, string[] folders)
    {
        return folders.Any(folder => IsInside(path, folder));
    }

    private bool CheckSelection(string[] folders)
    {
        _messages.Clear();
        if (folders.Length == 0 || folders.Any(p => !p.StartsWith(Root + "/", StringComparison.Ordinal)
            || !IsCandidate(p) || !AssetDatabase.IsValidFolder(p) || !_folders.Contains(p)))
        {
            _messages.Add("中止: 削除対象が無効です。再読込してください。");
            return false;
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            _messages.Add("中止: Play Mode、コンパイル、インポートの終了後に実行してください。");
            return false;
        }
        var blockers = new HashSet<string>(StringComparer.Ordinal);
        var notices = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (scene.isDirty) blockers.Add("未保存のシーン: " + scene.name);
            if (IsSelected(scene.path, folders)) blockers.Add("開いている削除対象シーン: " + scene.path);
        }
        foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            if (IsSelected(scene.path, folders)) blockers.Add("Build Settings の登録シーン: " + scene.path);
        if (blockers.Count > 0)
        {
            ReportBlockers(blockers);
            return false;
        }

        // 残す側から削除対象へ向かう直接参照をすべて検査する。
        // 対象内の相互参照は同時削除のため問題としない。
        string[] paths = AssetDatabase.GetAllAssetPaths()
            .Where(p => (p.StartsWith("Assets/", StringComparison.Ordinal) || p.StartsWith("Packages/", StringComparison.Ordinal))
                && !IsSelected(p, folders) && !IsInside(p, ToolFolder) && !AssetDatabase.IsValidFolder(p))
            .ToArray();
        try
        {
            for (int i = 0; i < paths.Length; i++)
            {
                string path = paths[i];
                if (i % 32 == 0 && EditorUtility.DisplayCancelableProgressBar("Sandbox 参照チェック", path, (float)i / Mathf.Max(1, paths.Length)))
                {
                    _messages.Add("中止: チェックがキャンセルされました。削除は行いません。");
                    return false;
                }
                foreach (string dep in AssetDatabase.GetDependencies(path, false))
                    if (IsSelected(dep, folders)) blockers.Add(path + " → " + dep);

                // Editor ツールなどが文字列で指定する明示的なパスも検出する。
                if (path.StartsWith("Assets/", StringComparison.Ordinal) && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    string source = File.ReadAllText(path);
                    foreach (string folder in folders)
                    {
                        string scannedSource = source;
                        if (folder == IntegrationFolder && TryIgnoreKnownSceneGuard(path, source, out string withoutGuard))
                        {
                            scannedSource = withoutGuard;
                            notices.Add("削除を妨げないシーン判定: " + path + "（削除後にデバッグ処理を整理）");
                        }
                        if (scannedSource.IndexOf(folder + "/", StringComparison.Ordinal) >= 0 ||
                            scannedSource.IndexOf(folder + "\"", StringComparison.Ordinal) >= 0)
                            blockers.Add("スクリプト内のパス指定: " + path + " → " + folder);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _messages.Add("中止: 参照チェック失敗。" + ex.Message);
            Debug.LogException(ex);
            return false;
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        if (blockers.Count > 0)
        {
            ReportBlockers(blockers);
            return false;
        }
        _messages.Add($"参照チェック OK: {folders.Length} フォルダ / {paths.Length} アセットを検査。");
        _messages.AddRange(notices.OrderBy(p => p, StringComparer.Ordinal));
        _messages.Add("実行時に組み立てるパスやコードの型依存などは完全には検出できません。削除後のコンパイル・本番動作確認が必要です。");
        return true;
    }

    // 確認済みの2ファイルの完全一致するプロパティ宣言だけを除外する。
    // それ以外の文字列参照や AssetDatabase の依存関係は引き続き検査する。
    private static bool TryIgnoreKnownSceneGuard(string path, string source, out string withoutGuard)
    {
        withoutGuard = source;
        string owner;
        switch (path)
        {
            case "Assets/_Project/Scripts/Enemy/ChaserMonster.cs":
                owner = "_train";
                break;
            case "Assets/_Project/Scripts/Network/RunnerVoiceSync.cs":
                owner = "_stage";
                break;
            default:
                return false;
        }
        string expected = "    private bool IsIntegrationTest => " + owner + " != null &&\n" +
            "        " + owner + ".gameObject.scene.path == \"" + IntegrationScene + "\";";
        string normalized = source.Replace("\r\n", "\n");
        int index = normalized.IndexOf(expected, StringComparison.Ordinal);
        if (index < 0 || normalized.IndexOf(expected, index + expected.Length, StringComparison.Ordinal) >= 0)
            return false;
        withoutGuard = normalized.Remove(index, expected.Length);
        return true;
    }

    private void ReportBlockers(HashSet<string> blockers)
    {
        _messages.Add($"削除中止: {blockers.Count} 件の確認事項があります。");
        _messages.AddRange(blockers.OrderBy(p => p, StringComparer.Ordinal));
        Debug.LogWarning("[SandboxCleanup198] 削除を中止しました。\n" + string.Join("\n", _messages));
    }

    private void DeleteSelected()
    {
        string[] folders = _selected.OrderBy(p => p, StringComparer.Ordinal).ToArray();
        if (!_teamConfirmed || !CheckSelection(folders)) return;
        if (!EditorUtility.DisplayDialog("Sandbox 削除の最終確認",
            "以下のフォルダをゴミ箱へ移動します。\n\n" + string.Join("\n", folders) + "\n\n本当に実行しますか？", "ゴミ箱へ移動", "キャンセル")) return;

        int count = 0;
        try
        {
            // 途中で失敗した場合は残りを削除しない。成功分は Git 差分で確認する。
            foreach (string folder in folders)
            {
                if (!AssetDatabase.MoveAssetToTrash(folder))
                {
                    _messages.Add("移動失敗: " + folder + "。残りの削除を中止しました。");
                    break;
                }
                count++;
                _messages.Add("削除: " + folder);
            }
        }
        catch (Exception ex)
        {
            _messages.Add("削除中止: " + ex.Message);
            Debug.LogException(ex);
        }
        finally
        {
            _messages.Add($"削除結果: {count} / {folders.Length}。Console と Git 差分を確認してください。");
            Debug.Log("[SandboxCleanup198] " + string.Join("\n", _messages));
            _teamConfirmed = false;
            ReloadFolders();
            AssetDatabase.Refresh();
        }
    }
}
