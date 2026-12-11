#if UNITY_EDITOR
using UnityEngine;

/// <summary>ホスト専用の統合検証操作パネル。</summary>
public sealed class IntegrationPlayTestPanel : MonoBehaviour
{
    [SerializeField] private IntegrationPlayTestSync _sync;
    [SerializeField] private RunnerNetworkSync _network;
    [SerializeField] private ChaserMonster _chaser;
    private bool _collapsed;
    private Vector2 _scroll;

    public void Configure(IntegrationPlayTestSync sync, RunnerNetworkSync network, ChaserMonster chaser)
    {
        _sync = sync;
        _network = network;
        _chaser = chaser;
    }

    private void OnGUI()
    {
        if (_sync == null || !_sync.IsHost || _network == null) return;
        float width = Mathf.Min(310f, Screen.width - 12f);
        float height = _collapsed ? 40f : Mathf.Min(400f, Screen.height - 12f);
        GUILayout.BeginArea(new Rect(6f, 6f, width, height), GUI.skin.box);
        if (GUILayout.Button(_collapsed ? "統合検証を開く" : "統合検証を閉じる"))
            _collapsed = !_collapsed;
        if (!_collapsed)
        {
            _scroll = GUILayout.BeginScrollView(_scroll);
            GUILayout.Label("HOST / 参加者 " + _network.PlayerCount + "人");
            bool previous = GUI.enabled;
            GUI.enabled = previous && _network.IsPlaying;
            foreach (var member in _network.JoinedMembers)
            {
                GUILayout.BeginHorizontal();
                Color oldColor = GUI.contentColor;
                GUI.contentColor = member.Color;
                GUILayout.Label(member.PlayerName.ToString());
                GUI.contentColor = oldColor;
                GUILayout.Label(_sync.DescribeStatus(member.ClientId));
                bool requested = _sync.IsRequested(member.ClientId);
                if (GUILayout.Button(requested ? "ON" : "OFF", GUILayout.Width(52f)))
                    _sync.SetRequested(member.ClientId, !requested);
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("全員 ON"))
                foreach (var member in _network.JoinedMembers) _sync.SetRequested(member.ClientId, true);
            if (GUILayout.Button("全員 OFF"))
                foreach (var member in _network.JoinedMembers) _sync.SetRequested(member.ClientId, false);
            GUILayout.EndHorizontal();
            if (_chaser != null && GUILayout.Button(_chaser.IsDebugChasePaused ? "敵の追跡を再開" : "敵の追跡を停止"))
                _chaser.SetDebugChasePaused(!_chaser.IsDebugChasePaused);
            GUI.enabled = previous;
            GUILayout.Label("実マイク / 固定配置");
            GUILayout.EndScrollView();
        }
        GUILayout.EndArea();
    }
}
#endif
