using UnityEngine;

/// <summary>実際の発話と同じ送信経路を使う、通信検証専用の操作・表示。</summary>
[RequireComponent(typeof(RunnerVoiceSync), typeof(RunnerNetworkSync))]
public sealed class VoiceSyncTestDriver : MonoBehaviour
{
    private RunnerVoiceSync _voice;
    private RunnerNetworkSync _network;
    private Font _font;
    private GUIStyle _label;
    private GUIStyle _button;

    private void Awake()
    {
        _voice = GetComponent<RunnerVoiceSync>();
        _network = GetComponent<RunnerNetworkSync>();
        _font = Font.CreateDynamicFontFromOSFont(new[] { "Meiryo", "Yu Gothic UI" }, 14);
    }

    private void OnGUI()
    {
        if (_label == null)
        {
            _label = new GUIStyle(GUI.skin.label) { wordWrap = true };
            _button = new GUIStyle(GUI.skin.button);
            if (_font != null) { _label.font = _font; _button.font = _font; }
        }

        const float width = 330f;
        GUILayout.BeginArea(new Rect(Mathf.Max(0f, Screen.width - width - 12f), 12f, width, Screen.height - 24f), GUI.skin.box);
        GUILayout.Label("VoiceSync 検証", _label);
        GUILayout.Label("音声認識: " + (_voice.IsRecognizerReady ? "準備完了" : "待機・準備中"), _label);
        GUILayout.Label("最後の発話 #" + _voice.LastLocalSequence + ": " + _voice.LastLocalWord, _label);
        GUILayout.Label("名前・色ボタンは自分の発話として送信", _label);
        bool previousEnabled = GUI.enabled;
        GUI.enabled = _network.IsConnected && _network.IsStarted && !_network.IsEnding;
        foreach (var member in _network.JoinedMembers)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(member.PlayerName.ToString(), _button)) _voice.SubmitLocalUtterance(member.PlayerName.ToString());
            if (GUILayout.Button(member.CallWord.ToString(), _button)) _voice.SubmitLocalUtterance(member.CallWord.ToString());
            GUILayout.EndHorizontal();
        }

        foreach (WordObstacle obstacle in _voice.Obstacles)
        {
            if (obstacle == null) continue;
            string state = obstacle.IsOpen ? "開放済み" : "未開放";
            if (GUILayout.Button("#" + obstacle.ObstacleId + " " + obstacle.Word + " (" + state + ")", _button))
                _voice.SubmitLocalUtterance(obstacle.Word);
        }
        if (GUILayout.Button("無効な言葉を送信", _button)) _voice.SubmitLocalUtterance("むこう");
        GUI.enabled = GUI.enabled && _voice.LastLocalSequence != 0;
        if (GUILayout.Button("直前の発話を同じ番号で再送", _button)) _voice.ResendLastUtterance();
        GUI.enabled = previousEnabled;
        GUILayout.EndArea();
    }

    private void OnDestroy()
    {
        if (_font != null) Destroy(_font);
    }
}
