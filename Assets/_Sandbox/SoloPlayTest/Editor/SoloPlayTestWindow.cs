using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>1つのEditorから疑似参加者の発話・進行を操作する。</summary>
public sealed class SoloPlayTestWindow : EditorWindow
{
    private const int PresetCount = 8;
    private const string PresetKeyPrefix = "p2hacks2026.pre-15.SoloPlayTest.Preset.";
    private static readonly string[] DefaultPresets =
        { "ひらけ！", "あけろ！", "こわれろ！", "とべ！", "はしれ！", "俺に任せろ！", "", "" };

    private string[] _presets;
    private string[] _presetDraft;
    private bool _editingPresets;
    private bool _pauseKeyHeld;
    private string _presetMessage = "";
    private int _playerCount = 3;
    private string _word = "";
    private int _gimmickId = -1;
    private string _message = "";
    private bool _operationRunning;
    private Vector2 _scroll;

    [MenuItem("Tools/Solo Play Test/Debug Window")]
    public static void Open() => GetWindow<SoloPlayTestWindow>("Solo Play Test");

    private void OnEnable()
    {
        LoadPresets();
        _editingPresets = false;
        _pauseKeyHeld = false;
    }

    private void OnLostFocus() => _pauseKeyHeld = false;
    private void OnInspectorUpdate() => Repaint();

    private void OnGUI()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorGUILayout.HelpBox("Create or Update Scene でシーンを生成し、Playしてから操作してください。発話の事前登録もできます。", MessageType.Info);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            DrawPresets(null, false);
            EditorGUILayout.EndScrollView();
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

        HandlePauseKey(network);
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
                if (network.IsPlaying && GUILayout.Button(network.IsSoloPaused ? "再開 (F8)" : "一時停止 (F8)"))
                    network.TryToggleSoloPause();
            }
            if (network.IsConnected && GUILayout.Button("ソロ終了（人数変更）"))
                network.TryCloseSoloRoom();
        }

        if (network.IsConnected)
        {
            EditorGUILayout.Space();
            var members = network.JoinedMembers;
            DrawMemberButtons(network, members, false, busy);
            DrawMemberButtons(network, members, true, busy || !network.IsPlaying);
        }

        EditorGUILayout.Space();
        DrawPresets(network, !busy && network.IsPlaying);
        if (network.IsConnected)
        {
            _word = EditorGUILayout.TextField("自由入力", _word);
            using (new EditorGUI.DisabledScope(busy || !network.IsPlaying || !RunnerVoiceRequest.IsValid(1, _word)))
                if (GUILayout.Button("発話")) SubmitWord(network, _word);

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

    // 操作ウィンドウにフォーカスがあるときもF8で切り替える。押しっぱなしによる連続切替を防ぐ。
    private void HandlePauseKey(RunnerNetworkSync network)
    {
        Event evt = Event.current;
        if (focusedWindow != this || evt == null || evt.keyCode != KeyCode.F8) return;
        if (evt.type == EventType.KeyUp)
        {
            _pauseKeyHeld = false;
            evt.Use();
        }
        else if (evt.type == EventType.KeyDown && !evt.shift && !evt.control && !evt.alt && !evt.command)
        {
            if (!_pauseKeyHeld && !_operationRunning)
                network.TryToggleSoloPause();
            _pauseKeyHeld = true;
            evt.Use();
            Repaint();
        }
    }

    private void DrawMemberButtons(RunnerNetworkSync network, IReadOnlyList<RunnerSyncSnapshot.Member> members,
        bool selectLeader, bool disabled)
    {
        EditorGUILayout.LabelField(selectLeader ? "先頭交代（直接操作）" : "発話者の切り替え", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        foreach (RunnerSyncSnapshot.Member member in members)
        {
            bool selected = selectLeader ? network.IsSoloLeader(member.ClientId) :
                network.LocalClientId == member.ClientId;
            string label = (selected ? "● " : "") + member.CallWord.ToString();
            Color previous = GUI.backgroundColor;
            GUI.backgroundColor = Color.Lerp(previous, member.Color, 0.65f);
            using (new EditorGUI.DisabledScope(disabled || selected))
            {
                if (GUILayout.Button(new GUIContent(label, member.PlayerName.ToString()), GUILayout.MinWidth(0),
                    GUILayout.ExpandWidth(true), GUILayout.Height(28)))
                {
                    if (selectLeader)
                        _message = network.TrySetSoloLeader(member.ClientId) ? "先頭を交代しました。" : "先頭交代できませんでした。";
                    else
                        _message = network.TrySelectSoloSpeaker(member.ClientId) ? "発話者を変更しました。" : "発話者を変更できませんでした。";
                }
            }
            GUI.backgroundColor = previous;
        }
        EditorGUILayout.EndHorizontal();
    }

    private void LoadPresets()
    {
        _presets = new string[PresetCount];
        for (int i = 0; i < PresetCount; i++)
            _presets[i] = EditorPrefs.GetString(PresetKeyPrefix + i, DefaultPresets[i]);
    }

    private void DrawPresets(RunnerNetworkSync network, bool canSpeak)
    {
        if (_presets == null || _presets.Length != PresetCount) LoadPresets();
        EditorGUILayout.LabelField("定型発話（8枠）", EditorStyles.boldLabel);
        for (int row = 0; row < PresetCount / 2; row++)
        {
            EditorGUILayout.BeginHorizontal();
            for (int col = 0; col < 2; col++)
            {
                int index = row * 2 + col;
                string word = _presets[index];
                bool valid = RunnerVoiceRequest.IsValid(1, word);
                string label = $"{index + 1}. " + (string.IsNullOrWhiteSpace(word) ? "未登録" : word);
                using (new EditorGUI.DisabledScope(!canSpeak || !valid || network == null))
                {
                    if (GUILayout.Button(new GUIContent(label, word), GUILayout.MinWidth(0),
                        GUILayout.ExpandWidth(true), GUILayout.Height(29)))
                        SubmitWord(network, word);
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        if (!_editingPresets)
        {
            if (GUILayout.Button("定型発話を編集"))
            {
                _presetDraft = (string[])_presets.Clone();
                _presetMessage = "";
                _editingPresets = true;
            }
        }
        else
        {
            if (_presetDraft == null || _presetDraft.Length != PresetCount)
                _presetDraft = (string[])_presets.Clone();
            for (int i = 0; i < PresetCount; i++)
                _presetDraft[i] = EditorGUILayout.TextField($"発話 {i + 1}", _presetDraft[i]);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("保存して反映")) SavePresets();
            if (GUILayout.Button("キャンセル"))
            {
                _editingPresets = false;
                _presetDraft = null;
                _presetMessage = "";
            }
            EditorGUILayout.EndHorizontal();
        }

        if (!string.IsNullOrEmpty(_presetMessage))
            EditorGUILayout.HelpBox(_presetMessage, MessageType.Info);
    }

    private void SavePresets()
    {
        var next = new string[PresetCount];
        for (int i = 0; i < PresetCount; i++)
        {
            next[i] = (_presetDraft[i] ?? "").Trim();
            if (next[i].Length != 0 && !RunnerVoiceRequest.IsValid(1, next[i]))
            {
                _presetMessage = $"発話 {i + 1} が長すぎるか無効です。短い言葉を登録してください。";
                return;
            }
        }
        for (int i = 0; i < PresetCount; i++)
            EditorPrefs.SetString(PresetKeyPrefix + i, next[i]);

        _presets = next;
        _presetDraft = null;
        _editingPresets = false;
        _presetMessage = "定型発話を保存しました。";
    }

    private void SubmitWord(RunnerNetworkSync network, string word)
    {
        if (network == null || !network.IsPlaying || network.IsStarting) return;
        bool changed = network.TrySubmitSoloUtterance(word);
        _message = changed ? $"「{word}」: 判定に成功しました。" :
            $"「{word}」: 状態変化なし。発話条件・Consoleを確認してください。";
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
