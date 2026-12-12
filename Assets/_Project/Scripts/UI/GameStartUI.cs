using TMPro;
using UnityEngine;

/// <summary>ゲーム画面上に開始用の言葉と発話済み人数だけを表示する。</summary>
public sealed class GameStartUI : MonoBehaviour
{
    [SerializeField] private RunnerNetworkSync _network;
    [SerializeField] private TMP_Text _prompt;
    [SerializeField] private TMP_Text _progress;

    private void Update()
    {
        if (_network == null) _network = FindAnyObjectByType<RunnerNetworkSync>();
        bool visible = _network != null && _network.IsConnected && _network.IsAwaitingStartVoice;
        SetVisible(_prompt, visible);
        SetVisible(_progress, visible);
        if (!visible) return;

        if (_prompt != null) _prompt.text = GameStartCondition.Word + "！";
        if (_progress != null) _progress.text = $"{_network.StartVoiceCount} / {_network.PlayerCount}";
    }

    private static void SetVisible(TMP_Text label, bool visible)
    {
        if (label != null && label.gameObject.activeSelf != visible)
            label.gameObject.SetActive(visible);
    }
}
