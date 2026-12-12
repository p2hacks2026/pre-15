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

    // 標準の暗いボタン背景への乗算に頼らず、色と文字のコントラストを明示する。
    private static readonly Color DefaultButtonColor = new Color(0.68f, 0.81f, 0.93f);
    private static readonly Color DisabledButtonColor = new Color(0.40f, 0.42f, 0.45f);
    private static readonly Color EnabledTextColor = new Color(0.08f, 0.11f, 0.15f);
    private static readonly Color DisabledTextColor = new Color(0.91f, 0.92f, 0.94f);
    private readonly Dictionary<Color32, GUIStyle> _buttonStyles = new Dictionary<Color32, GUIStyle>();
    private readonly List<Texture2D> _buttonTextures = new List<Texture2D>();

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
    private RunnerNetworkSync.SoloPlacementMode _placementMode;
    private HashSet<string> _placementKeys;
    private string _placementMessage = "";

    [MenuItem("Tools/Solo Play Test/Debug Window")]
    public static void Open() => GetWindow<SoloPlayTestWindow>("Solo Play Test");

    private void OnEnable()
    {
        LoadPresets();
        LoadPlacementSettings();
        _editingPresets = false;
        _pauseKeyHeld = false;
    }

    private void OnDisable()
    {
        _buttonStyles.Clear();
        foreach (Texture2D texture in _buttonTextures)
            if (texture != null) DestroyImmediate(texture);
        _buttonTextures.Clear();
    }

    private void OnLostFocus() => _pauseKeyHeld = false;
    private void OnInspectorUpdate() => Repaint();

    private void OnGUI()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorGUILayout.HelpBox("Create or Update Scene でシーンを生成し、Playしてから操作してください。発話の事前登録もできます。", MessageType.Info);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            Scene editScene = SceneManager.GetActiveScene();
            RunnerNetworkSync editNetwork = editScene.IsValid()
                ? editScene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<RunnerNetworkSync>(true))
                    .FirstOrDefault(item => item.IsSoloScene(editScene))
                : null;
            DrawPlacementSettings(editNetwork);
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
        using (new EditorGUI.DisabledScope(busy))
            DrawPlacementSettings(network);
        using (new EditorGUI.DisabledScope(busy || network.IsConnected))
            _playerCount = EditorGUILayout.IntSlider("プレイヤー人数", _playerCount, 2, 4);
        using (new EditorGUI.DisabledScope(busy))
        {
            bool mic = EditorGUILayout.Toggle("実際のマイクを使用", network.SoloMicrophoneEnabled);
            if (mic != network.SoloMicrophoneEnabled) network.SetSoloMicrophone(mic);
        }
        if (network.SoloMicrophoneEnabled)
            EditorGUILayout.LabelField("音声認識", network.SoloRecognizerReady ? "準備完了" :
                network.CanAcceptVoiceInput || network.IsStarting ? "準備中" : "停止中");

        using (new EditorGUI.DisabledScope(busy))
        {
            if (!network.IsConnected)
            {
                if (DrawButton("ソロ開始")) StartSolo(network);
            }
            else if (!network.IsStarted)
            {
                if (DrawButton("ゲーム開始")) StartSolo(network);
            }
            else
            {
                if (DrawButton("リスタート")) RestartSolo(network);
                if (network.IsPlaying && DrawButton(network.IsSoloPaused ? "再開 (F8)" : "一時停止 (F8)"))
                    network.TryToggleSoloPause();
            }
            if (network.IsConnected && DrawButton("ソロ終了（人数変更）"))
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
        if (network.IsAwaitingStartVoice)
        {
            EditorGUILayout.LabelField("開始条件", $"{network.StartVoiceCount} / {network.PlayerCount}");
            using (new EditorGUI.DisabledScope(busy))
                if (DrawButton(GameStartCondition.Word + "！")) SubmitWord(network, GameStartCondition.Word);
        }
        DrawPresets(network, !busy && network.CanAcceptVoiceInput);
        if (network.IsConnected)
        {
            _word = EditorGUILayout.TextField("自由入力", _word);
            using (new EditorGUI.DisabledScope(busy || !network.CanAcceptVoiceInput || !RunnerVoiceRequest.IsValid(1, _word)))
                if (DrawButton("発話")) SubmitWord(network, _word);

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
                    if (DrawButton("指定ギミックへ移動"))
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
            // 選択済みをグレーアウトせず、明るい色と●で示す。
            Color color = Color.Lerp(member.Color, Color.white, selected ? 0.52f : 0.34f);
            using (new EditorGUI.DisabledScope(disabled))
            {
                if (DrawButton(new GUIContent(label, member.PlayerName.ToString()), color, GUILayout.MinWidth(0),
                    GUILayout.ExpandWidth(true), GUILayout.Height(28)) && !selected)
                {
                    if (selectLeader)
                        _message = network.TrySetSoloLeader(member.ClientId) ? "先頭を交代しました。" : "先頭交代できませんでした。";
                    else
                        _message = network.TrySelectSoloSpeaker(member.ClientId) ? "発話者を変更しました。" : "発話者を変更できませんでした。";
                }
            }
        }
        EditorGUILayout.EndHorizontal();
    }

    private bool DrawButton(string label, params GUILayoutOption[] options) =>
        DrawButton(new GUIContent(label), DefaultButtonColor, options);

    private bool DrawButton(GUIContent content, Color color, params GUILayoutOption[] options)
    {
        bool enabled = GUI.enabled;
        Color32 key = enabled ? color : DisabledButtonColor;
        if (!_buttonStyles.TryGetValue(key, out GUIStyle style))
        {
            Color background = key;
            Color text = enabled ? EnabledTextColor : DisabledTextColor;
            // Editorの標準スキンとは別の背景にして、ダークテーマでも明るさを保つ。
            style = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Clip,
                padding = new RectOffset(6, 6, 5, 5),
                margin = new RectOffset(2, 2, 2, 2),
                fontStyle = FontStyle.Bold,
                stretchWidth = true
            };
            Texture2D normal = CreateButtonTexture(background);
            Texture2D hover = enabled ? CreateButtonTexture(Color.Lerp(background, Color.white, 0.14f)) : normal;
            Texture2D active = enabled ? CreateButtonTexture(Color.Lerp(background, Color.black, 0.12f)) : normal;
            SetButtonState(style.normal, normal, text);
            SetButtonState(style.hover, hover, text);
            SetButtonState(style.active, active, text);
            SetButtonState(style.focused, hover, text);
            SetButtonState(style.onNormal, normal, text);
            SetButtonState(style.onHover, hover, text);
            SetButtonState(style.onActive, active, text);
            SetButtonState(style.onFocused, hover, text);
            _buttonStyles.Add(key, style);
        }
        return GUILayout.Button(content, style, options);
    }

    private Texture2D CreateButtonTexture(Color color)
    {
        var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixel(0, 0, color);
        texture.Apply(false, true);
        _buttonTextures.Add(texture);
        return texture;
    }

    private static void SetButtonState(GUIStyleState state, Texture2D texture, Color text)
    {
        state.background = texture;
        state.textColor = text;
    }

    private void LoadPlacementSettings()
    {
        _placementMode = RunnerNetworkSync.LoadSoloPlacementMode();
        _placementKeys = new HashSet<string>(RunnerNetworkSync.LoadSoloPlacementKeys());
        _placementMessage = "";
    }

    private void SavePlacementSettings(RunnerNetworkSync network)
    {
        var indices = new List<int>();
        var entries = network.SoloPlacementEntries;
        for (int i = 0; i < entries.Count; i++)
            if (_placementKeys.Contains(RunnerNetworkSync.GetSoloPlacementKey(entries[i]))) indices.Add(i);
        if (!network.TrySetSoloPlacement(_placementMode, indices))
        {
            _placementMessage = "保存できませんでした。候補を1種類以上選択し、設定を確認してください。";
            return;
        }
        LoadPlacementSettings();
        _placementMessage = "保存しました。次回の開始・リスタートで反映します。";
    }

    private void DrawPlacementSettings(RunnerNetworkSync network)
    {
        if (_placementKeys == null) LoadPlacementSettings();
        EditorGUILayout.LabelField("ギミック配置", EditorStyles.boldLabel);
        if (network == null)
        {
            EditorGUILayout.HelpBox("ソロ検証用シーンを開くと配置設定を変更できます。", MessageType.Info);
            return;
        }

        var entries = network.SoloPlacementEntries;
        if (entries.Count == 0)
        {
            EditorGUILayout.HelpBox("配置候補が登録されていません。", MessageType.Warning);
            return;
        }

        int mode = EditorGUILayout.Popup("配置方式", (int)_placementMode,
            new[] { "ランダム配置", "全種類配置", "指定配置" });
        _placementMode = (RunnerNetworkSync.SoloPlacementMode)mode;
        if (_placementMode == RunnerNetworkSync.SoloPlacementMode.Selected)
        {
            EditorGUILayout.BeginHorizontal();
            if (DrawButton("全選択"))
                _placementKeys = new HashSet<string>(entries.Select(RunnerNetworkSync.GetSoloPlacementKey)
                    .Where(key => key.Length > 0));
            if (DrawButton("全解除")) _placementKeys.Clear();
            EditorGUILayout.EndHorizontal();
            for (int i = 0; i < entries.Count; i++)
            {
                GimmickSpawnEntry entry = entries[i];
                string key = RunnerNetworkSync.GetSoloPlacementKey(entry);
                using (new EditorGUI.DisabledScope(key.Length == 0))
                {
                    bool selected = EditorGUILayout.ToggleLeft(entry != null ? entry.Name : "未設定",
                        _placementKeys.Contains(key));
                    if (selected) _placementKeys.Add(key);
                    else _placementKeys.Remove(key);
                }
            }
            int count = entries.Count(entry => _placementKeys.Contains(RunnerNetworkSync.GetSoloPlacementKey(entry)));
            EditorGUILayout.LabelField("選択数", count.ToString());
            if (count != _placementKeys.Count)
                EditorGUILayout.HelpBox("保存された候補に変更があります。選択を確認して保存し直してください。", MessageType.Warning);
        }
        else if (_placementMode == RunnerNetworkSync.SoloPlacementMode.All)
            EditorGUILayout.LabelField("配置候補数", entries.Count.ToString());

        using (new EditorGUI.DisabledScope(_placementMode == RunnerNetworkSync.SoloPlacementMode.Selected &&
            !entries.Any(entry => _placementKeys.Contains(RunnerNetworkSync.GetSoloPlacementKey(entry)))))
        {
            if (DrawButton("配置設定を保存")) SavePlacementSettings(network);
        }
        if (!string.IsNullOrEmpty(_placementMessage)) EditorGUILayout.HelpBox(_placementMessage, MessageType.Info);
        EditorGUILayout.LabelField("保存済みの設定は次回の開始・リスタートに反映されます。", EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.Space();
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
                    if (DrawButton(new GUIContent(label, word), DefaultButtonColor, GUILayout.MinWidth(0),
                        GUILayout.ExpandWidth(true), GUILayout.Height(29)))
                        SubmitWord(network, word);
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        if (!_editingPresets)
        {
            if (DrawButton("定型発話を編集"))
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
            if (DrawButton("保存して反映")) SavePresets();
            if (DrawButton("キャンセル"))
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
        if (network == null || !network.CanAcceptVoiceInput || network.IsStarting) return;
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
