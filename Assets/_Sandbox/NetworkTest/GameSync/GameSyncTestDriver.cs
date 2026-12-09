using System;
using UnityEngine;

/// <summary>検証用のタイトル・結果表示。通信の操作はホストだけに許可する。</summary>
[RequireComponent(typeof(RunnerGameSync), typeof(RunnerNetworkSync))]
public sealed class GameSyncTestDriver : MonoBehaviour
{
    private RunnerGameSync _game;
    private RunnerNetworkSync _network;
    private Font _font;
    private GUIStyle _label;
    private GUIStyle _button;

    private void Awake()
    {
        _game = GetComponent<RunnerGameSync>();
        _network = GetComponent<RunnerNetworkSync>();
        _font = Font.CreateDynamicFontFromOSFont(new[] { "Meiryo", "Yu Gothic UI" }, 16);
    }

    private void OnGUI()
    {
        if (_label == null)
        {
            _label = new GUIStyle(GUI.skin.label) { wordWrap = true };
            _button = new GUIStyle(GUI.skin.button);
            if (_font != null) { _label.font = _font; _button.font = _font; }
        }
        const float width = 420f;
        GUILayout.BeginArea(new Rect(12f, Mathf.Max(0f, Screen.height - 156f),
            Mathf.Min(width, Screen.width - 24f), 144f), GUI.skin.box);
        GUILayout.Label("GameSync 検証 / " + (_network.IsConnected ? _game.StateLabel : "未接続"), _label);
        GUILayout.Label("プレイ #" + _game.RoundId + " / 化け物との差 " + _game.MonsterGap.ToString("F2") +
            "m / 速度 " + _game.MonsterSpeed.ToString("F2") + "m/s", _label);
        GUILayout.Label("開始前は既存の開始ボタンを使用。結果: " + (_game.IsFinished ? _game.StateLabel : "なし"), _label);
        bool previous = GUI.enabled;
        GUI.enabled = _network.CanRestart;
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("リスタート", _button)) _game.TryRestart();
        if (GUILayout.Button("タイトルへ", _button)) ReturnToTitle();
        GUILayout.EndHorizontal();
        GUI.enabled = previous;
        GUILayout.EndArea();
    }

    private async void ReturnToTitle()
    {
        try { await _game.TryReturnToTitleAsync(); }
        catch (Exception exception)
        {
            if (this != null) Debug.LogException(exception, this);
        }
    }

    private void OnDestroy()
    {
        if (_font != null) Destroy(_font);
    }
}
