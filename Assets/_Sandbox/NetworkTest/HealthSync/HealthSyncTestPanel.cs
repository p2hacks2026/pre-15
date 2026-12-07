using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class HealthSyncTestPanel : MonoBehaviour
{
    private const int DamageAmount = 25;
    private const int HealAmount = 10;

    [SerializeField] private UnityEngine.UI.Text _display;

    private readonly List<NetworkPlayerHealth> _players = new List<NetworkPlayerHealth>();
    private readonly StringBuilder _text = new StringBuilder();
    private NetworkPlayerHealth _selected;
    private int _changeCount;
    private string _result = string.Empty;
    private bool _isDisplayDirty = true;

    private void Awake()
    {
        if (_display == null)
        {
            Debug.LogError("HealthSyncTestPanel の Display に表示用 Text を割り当ててください。", this);
            enabled = false;
        }
    }

    private void Update()
    {
        UpdatePlayerList();
        var keyboard = Keyboard.current;
        if (_selected != null && Application.isFocused && keyboard != null)
        {
            if (keyboard.f6Key.wasPressedThisFrame)
            {
                SelectNextPlayer();
            }
            if (keyboard.f7Key.wasPressedThisFrame)
            {
                ShowResult("ダメージ", _selected.TryApplyDamage(DamageAmount));
            }
            if (keyboard.f8Key.wasPressedThisFrame)
            {
                ShowResult("回復", _selected.TryHeal(HealAmount));
            }
        }
        if (_isDisplayDirty)
        {
            RefreshDisplay();
        }
    }

    private void UpdatePlayerList()
    {
        var manager = NetworkManager.Singleton;
        var inSession = manager != null && manager.IsListening && !manager.ShutdownInProgress &&
            manager.SpawnManager != null;
        for (int i = _players.Count - 1; i >= 0; i--)
        {
            var player = _players[i];
            if (inSession && player != null && player.IsSpawned)
            {
                continue;
            }
            player.StateChanged -= OnPlayerStateChanged;
            _players.RemoveAt(i);
            _isDisplayDirty = true;
        }

        if (!inSession)
        {
            _selected = null;
            _changeCount = 0;
            _result = string.Empty;
            return;
        }

        foreach (var obj in manager.SpawnManager.SpawnedObjectsList)
        {
            if (obj.IsPlayerObject && obj.IsSpawned && obj.TryGetComponent<NetworkPlayerHealth>(out var player) &&
                !_players.Contains(player))
            {
                player.StateChanged += OnPlayerStateChanged;
                _players.Add(player);
                _players.Sort((left, right) => left.NetworkObjectId.CompareTo(right.NetworkObjectId));
                _isDisplayDirty = true;
            }
        }
        if (_selected == null || !_players.Contains(_selected))
        {
            _selected = _players.Count > 0 ? _players[0] : null;
        }
    }

    private void OnPlayerStateChanged(PlayerHealthSnapshot state)
    {
        _changeCount++;
        _isDisplayDirty = true;
    }

    private void SelectNextPlayer()
    {
        int next = (_players.IndexOf(_selected) + 1) % _players.Count;
        _selected = _players[next];
        _isDisplayDirty = true;
    }

    private void ShowResult(string operation, bool changed)
    {
        var outcome = changed ? "適用" : "変化なし";
        if (!_selected.IsServer)
        {
            outcome = "拒否（ホスト専用）";
        }
        _result = $"個体 {_selected.NetworkObjectId} の{operation}：{outcome}";
        _isDisplayDirty = true;
    }

    private void RefreshDisplay()
    {
        _text.Clear();
        _text.AppendLine($"F6 対象切替　F7 ダメージ {DamageAmount}　F8 回復 {HealAmount}");
        _text.AppendLine($"変更通知 {_changeCount} 回　{_result}");
        foreach (var player in _players)
        {
            var state = player.State;
            var marker = player == _selected ? "▶" : "　";
            var condition = state.IsDead ? "死亡" : "生存";
            _text.AppendLine($"{marker} 個体 {player.NetworkObjectId}　所有者 {player.OwnerClientId}　HP {state.CurrentHp}/{state.MaxHp}　{condition}");
        }
        _display.text = _text.ToString();
        _isDisplayDirty = false;
    }

    private void OnDisable()
    {
        foreach (var player in _players)
        {
            player.StateChanged -= OnPlayerStateChanged;
        }
        _players.Clear();
        _selected = null;
        _changeCount = 0;
        _result = string.Empty;
        _isDisplayDirty = true;
    }
}
