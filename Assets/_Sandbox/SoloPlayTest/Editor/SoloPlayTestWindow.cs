using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>1つのEditorから疑似参加者の発話・進行を操作する。</summary>
public sealed class SoloPlayTestWindow : EditorWindow
{
    private int _playerCount = 3;
    private string _word = "";
    private int _gimmickId = -1;
    private string _message = "";
    private bool _operationRunning;
    private Vector2 _scroll;

    [MenuItem("Tools/Solo Play Test/Debug Window")]
    public static void Open() => GetWindow<SoloPlayTestWindow>("Solo Play Test");

    private void OnInspectorUpdate() => Repaint();

    private void OnGUI()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorGUILayout.HelpBox("Create or Update Scene でシーンを生成し、Playしてから操作してください。", MessageType.Info);
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        // 通信管理はDontDestroyOnLoadへ移動するため、アクティブシーンの直下だけでは見つからない。
        RunnerNetworkSync network = UnityEngine.Object.FindObjectsByType<RunnerNetworkSync>(FindObjectsSortMode.None)
            .FirstOrDefault(item => item.IsSoloScene(scene));
        if (network == null)
        {
            EditorGUILayout.HelpBox("ソロ検証用シーンを開いてください。本番シーンでは操作できません。", MessageType.Warning);
            return;
        }

        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        EditorGUILayout.LabelField("ソロ検証（通信なし）", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("状態", network.StatusMessage);
        EditorGUILayout.LabelField("距離", $"{network.Distance:F1} m");
        bool busy = network.IsStarting || _operationRunning;
        using (new EditorGUI.DisabledScope(busy || network.IsConnected))
            _playerCount = EditorGUILayout.IntSlider("プレイヤー人数", _playerCount, 2, 4);
        using (new EditorGUI.DisabledScope(busy))
        {
            bool mic = EditorGUILayout.Toggle("実際のマイクを使用", network.SoloMicrophoneEnabled);
            if (mic != network.SoloMicrophoneEnabled) network.SetSoloMicrophone(mic);
        }
        if (network.SoloMicrophoneEnabled)
            EditorGUILayout.LabelField("音声認識", network.SoloRecognizerReady ? "準備完了" :
                network.IsPlaying || network.IsStarting ? "準備中" : "停止中");

        using (new EditorGUI.DisabledScope(busy))
        {
            if (!network.IsConnected)
            {
                if (GUILayout.Button("ソロ開始")) StartSolo(network);
            }
            else if (!network.IsStarted)
            {
                if (GUILayout.Button("ゲーム開始")) StartSolo(network);
            }
            else
            {
                if (GUILayout.Button("リスタート")) RestartSolo(network);
                if (network.IsPlaying && GUILayout.Button(network.IsSoloPaused ? "再開" : "一時停止"))
                    network.SetSoloPaused(!network.IsSoloPaused);
            }
            if (network.IsConnected && GUILayout.Button("ソロ終了（人数変更）"))
                network.TryCloseSoloRoom();
        }

        if (network.IsConnected)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("発話者と入力", EditorStyles.boldLabel);
            var members = network.JoinedMembers;
            string[] labels = members.Select(m => $"{m.PlayerName} / {m.CallWord}").ToArray();
            int selected = Array.FindIndex(members.ToArray(), m => m.ClientId == network.LocalClientId);
            using (new EditorGUI.DisabledScope(busy || labels.Length == 0))
            {
                if (labels.Length > 0)
                {
                    int next = EditorGUILayout.Popup("発話者", Mathf.Max(0, selected), labels);
                    if (next != selected) network.TrySelectSoloSpeaker(members[next].ClientId);
                }
            }
            _word = EditorGUILayout.TextField("擬似発話", _word);
            using (new EditorGUI.DisabledScope(busy || !network.IsPlaying || string.IsNullOrWhiteSpace(_word)))
            {
                if (GUILayout.Button("発話"))
                {
                    bool changed = network.TrySubmitSoloUtterance(_word);
                    _message = changed ? "判定に成功しました。" : "状態変化なし。発話条件・Consoleを確認してください。";
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("ギミック移動", EditorStyles.boldLabel);
            var targets = network.SoloGimmicks.Where(g => !g.resolved).ToArray();
            using (new EditorGUI.DisabledScope(busy || !network.IsPlaying || targets.Length == 0))
            {
                if (targets.Length == 0) EditorGUILayout.LabelField("未突破のギミックがありません");
                else
                {
                    int index = Array.FindIndex(targets, g => g.id == _gimmickId);
                    index = EditorGUILayout.Popup("移動先", Mathf.Max(0, index),
                        targets.Select(g => $"ID {g.id} / {g.trackPosition:F1} m").ToArray());
                    _gimmickId = targets[index].id;
                    if (GUILayout.Button("指定ギミックへ移動"))
                        _message = network.TryJumpToGimmick(_gimmickId)
                            ? "移動しました。手前をスキップし、一時停止しています。"
                            : "移動できませんでした。後方のギミックはリスタートしてください。";
                }
            }
        }
        if (!string.IsNullOrEmpty(_message)) EditorGUILayout.HelpBox(_message, MessageType.Info);
        EditorGUILayout.EndScrollView();
    }

    private async void StartSolo(RunnerNetworkSync network)
    {
        _operationRunning = true;
        _message = "";
        try
        {
            if (!network.IsConnected && !network.TryCreateSoloRoom(_playerCount))
            {
                _message = "疑似参加者の生成に失敗しました。シーン設定・Consoleを確認してください。";
                return;
            }
            if (!await network.TryStartAsync() && network != null)
                _message = network.StatusMessage;
        }
        catch (Exception exception)
        {
            _message = exception.Message;
            Debug.LogException(exception);
        }
        finally
        {
            _operationRunning = false;
            if (this != null) Repaint();
        }
    }

    private async void RestartSolo(RunnerNetworkSync network)
    {
        _operationRunning = true;
        _message = "";
        try
        {
            if (!await network.TryRestartSoloAsync() && network != null)
                _message = network.StatusMessage;
        }
        catch (Exception exception)
        {
            _message = exception.Message;
            Debug.LogException(exception);
        }
        finally
        {
            _operationRunning = false;
            if (this != null) Repaint();
        }
    }
}
