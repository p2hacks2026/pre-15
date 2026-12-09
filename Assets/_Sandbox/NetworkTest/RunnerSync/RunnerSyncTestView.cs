using System;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>RunnerSync検証専用の操作・表示。通信や列の状態は変更せず、管理クラスの入口だけを呼ぶ。</summary>
[RequireComponent(typeof(RunnerNetworkSync), typeof(RelaySessionController))]
public sealed class RunnerSyncTestView : MonoBehaviour
{
    private static readonly Key[] NumberKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4 };
    private RelaySessionController _session;
    private RunnerNetworkSync _sync;
    private GameObject _canvasRoot;
    private Font _font;
    private Font _runtimeFont;
    private InputField _codeInput;
    private Button _createButton;
    private Button _joinButton;
    private Button _leaveButton;
    private Button _startButton;
    private Button _copyButton;
    private Text _status;
    private Text _code;
    private Text _rows;
    private readonly StringBuilder _text = new StringBuilder();

    private void Awake()
    {
        _session = GetComponent<RelaySessionController>();
        _sync = GetComponent<RunnerNetworkSync>();
        _runtimeFont = Font.CreateDynamicFontFromOSFont(new[] { "Meiryo", "Yu Gothic UI" }, 18);
        _font = _runtimeFont != null ? _runtimeFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        _canvasRoot = new GameObject("RunnerSyncTestDisplay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        _canvasRoot.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = _canvasRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        RectTransform panel = CreateRect(_canvasRoot.transform, "Panel", new Rect(12f, 12f, 612f, 326f));
        var background = panel.gameObject.AddComponent<Image>();
        background.color = new Color(0.05f, 0.08f, 0.12f, 0.90f);
        background.raycastTarget = false;
        _status = CreateLabel(panel, "Status", new Rect(12f, 8f, 588f, 46f), 17);
        _codeInput = CreateCodeInput(panel, new Rect(12f, 58f, 150f, 32f));
        _createButton = CreateButton(panel, "Create", "作成", new Rect(170f, 58f, 78f, 32f));
        _joinButton = CreateButton(panel, "Join", "参加", new Rect(256f, 58f, 78f, 32f));
        _leaveButton = CreateButton(panel, "Leave", "退出", new Rect(342f, 58f, 78f, 32f));
        _startButton = CreateButton(panel, "Start", "開始", new Rect(428f, 58f, 78f, 32f));
        _copyButton = CreateButton(panel, "Copy", "コピー", new Rect(514f, 58f, 86f, 32f));
        _code = CreateLabel(panel, "Code", new Rect(12f, 96f, 588f, 24f), 17);
        _rows = CreateLabel(panel, "Rows", new Rect(12f, 124f, 588f, 194f), 17);
        _createButton.onClick.AddListener(() => _ = RunRoomOperationAsync(_session.CreateRoomAsync));
        _joinButton.onClick.AddListener(() => _ = RunRoomOperationAsync(() => _session.JoinRoomAsync(_codeInput.text)));
        _leaveButton.onClick.AddListener(() => _ = RunRoomOperationAsync(_session.LeaveRoomAsync));
        _startButton.onClick.AddListener(() => _ = RunRoomOperationAsync(() => _sync.TryStartAsync()));
        _copyButton.onClick.AddListener(() => GUIUtility.systemCopyBuffer = _session.JoinCode);
    }

    private void Update()
    {
        if (!_sync.IsHost || !_sync.IsStarted || _sync.IsEnding || _codeInput.isFocused) return;
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.spaceKey.wasPressedThisFrame) _sync.SetPaused(!_sync.IsStopped);
        var joined = _sync.JoinedMembers;
        for (int i = 0; i < NumberKeys.Length && i < joined.Count; i++)
            if (keyboard[NumberKeys[i]].wasPressedThisFrame) _sync.TrySwitchLeader(joined[i].ClientId);
    }

    private void LateUpdate()
    {
        bool canEnter = !_session.IsBusy && !_session.HasSession && !_sync.IsConnected;
        _codeInput.interactable = canEnter;
        _createButton.interactable = canEnter;
        _joinButton.interactable = canEnter;
        _leaveButton.interactable = !_session.IsBusy && _session.HasSession;
        _startButton.interactable = _sync.CanStart;
        string joinCode = _session.JoinCode;
        _copyButton.interactable = !_session.IsBusy && !string.IsNullOrEmpty(joinCode);
        string role = !_sync.IsConnected ? "" : _sync.IsHost ? "ホスト" : "ゲスト";
        _status.text = $"{_session.StatusMessage}\n{_sync.StatusMessage}   {role}";
        _code.text = $"参加コード {joinCode}   人数 {_sync.PlayerCount}/{_session.MaxPlayers}" +
            (_sync.IsHost ? $"   準備 {_sync.ReadyCount}/{_sync.PlayerCount}" : "");
        _text.Clear();
        string motion = _sync.IsStopped ? "停止" : "進行";
        string localId = _sync.IsConnected ? _sync.LocalClientId.ToString() : "-";
        _text.AppendLine($"距離 {_sync.Distance:F2} m   {motion}   自分 ID {localId}");
        _text.AppendLine("ホスト：開始後 Space 停止・再開 / 1〜4 先頭交代");
        var ordered = _sync.OrderedMembers;
        var joined = _sync.JoinedMembers;
        for (int i = 0; i < ordered.Count; i++)
        {
            var data = ordered[i];
            int key = 0;
            for (int j = 0; j < joined.Count; j++)
                if (joined[j].ClientId == data.ClientId) { key = j + 1; break; }
            _text.Append(i == 0 ? "先頭 " : $"{i + 1}番 ");
            _text.Append($"[{key}] {data.PlayerName} / {data.CallWord} / ID {data.ClientId}");
            if (_sync.IsConnected && data.ClientId == _sync.LocalClientId) _text.Append("（自分）");
            _text.AppendLine();
        }
        _rows.text = _text.ToString();
    }

    private void OnDestroy()
    {
        if (_canvasRoot != null) Destroy(_canvasRoot);
        if (_runtimeFont != null) Destroy(_runtimeFont);
    }

    private async Task RunRoomOperationAsync(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception exception)
        {
            if (this != null) Debug.LogException(exception, this);
        }
    }

    private InputField CreateCodeInput(Transform parent, Rect bounds)
    {
        RectTransform rect = CreateRect(parent, "CodeInput", bounds);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.18f, 0.23f, 0.32f);
        var input = rect.gameObject.AddComponent<InputField>();
        input.targetGraphic = image;
        input.textComponent = CreateLabel(rect, "Text", new Rect(6f, 0f, bounds.width - 12f, bounds.height), 17);
        input.textComponent.alignment = TextAnchor.MiddleLeft;
        Text placeholder = CreateLabel(rect, "Placeholder", new Rect(6f, 0f, bounds.width - 12f, bounds.height), 17);
        placeholder.text = "参加コード";
        placeholder.color = new Color(0.76f, 0.81f, 0.89f);
        placeholder.alignment = TextAnchor.MiddleLeft;
        input.placeholder = placeholder;
        return input;
    }

    private Button CreateButton(Transform parent, string name, string caption, Rect bounds)
    {
        RectTransform rect = CreateRect(parent, name, bounds);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.19f, 0.34f, 0.52f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        Text label = CreateLabel(rect, "Caption", new Rect(0f, 0f, bounds.width, bounds.height), 16);
        label.text = caption;
        label.alignment = TextAnchor.MiddleCenter;
        return button;
    }

    private Text CreateLabel(Transform parent, string name, Rect bounds, int fontSize)
    {
        var label = CreateRect(parent, name, bounds).gameObject.AddComponent<Text>();
        label.font = _font;
        label.fontSize = fontSize;
        label.color = Color.white;
        label.raycastTarget = false;
        label.supportRichText = false;
        return label;
    }

    private static RectTransform CreateRect(Transform parent, string name, Rect bounds)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        Vector2 topLeft = new Vector2(0f, 1f);
        rect.anchorMin = topLeft;
        rect.anchorMax = topLeft;
        rect.pivot = topLeft;
        rect.anchoredPosition = new Vector2(bounds.x, -bounds.y);
        rect.sizeDelta = bounds.size;
        return rect;
    }
}
