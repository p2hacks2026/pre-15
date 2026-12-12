using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

/// <summary>順序条件の仮表示。判定には関与せず、確定した進捗だけを参照する。</summary>
[RequireComponent(typeof(Gimmick))]
public sealed class GimmickSequenceView : MonoBehaviour
{
    [SerializeField] private TMP_Text _label;
    private Gimmick _gimmick;
    // 区間ステージでは扉の拡縮・カメラ位置に依存しない画面表示を使う。
    private static readonly HashSet<GimmickSequenceView> ScreenViews = new();
    private TMP_Text _screenSource;
    private bool _sourceWasEnabled;
    private bool _sourceWasActive;
    private bool _screenLabelActive;
    private bool _sourceIsChild;
    private Renderer _sourceRenderer;
    private bool _sourceWasForceRenderingOff;
    private StageGenerator _screenStage;
    private RunnerNetworkSync _screenNetwork;
    private GameObject _screenRoot;
    private TextMeshProUGUI _screenText;
    private GimmickPanelView _panelView;

    internal bool ConfigureScreenLabel(TMP_Text source, StageGenerator stage, RunnerNetworkSync network)
    {
        _screenSource = source != null ? source : _label;
        if (_screenSource == null || stage == null) return false;
        _gimmick = GetComponent<Gimmick>();
        _screenStage = stage;
        _screenNetwork = network;
        _sourceWasEnabled = _screenSource.enabled;
        _sourceWasActive = _screenSource.gameObject.activeSelf;
        _sourceIsChild = _screenSource.gameObject != gameObject &&
            _screenSource.transform.IsChildOf(transform);
        _sourceRenderer = _screenSource.GetComponent<Renderer>();
        if (_sourceRenderer != null) _sourceWasForceRenderingOff = _sourceRenderer.forceRenderingOff;
        // 扉のAwakeから呼ばれるため、子ラベルの初期化後に表示を切り替える。
        return true;
    }

    private void ActivateScreenLabel()
    {
        if (_screenSource == null || _screenLabelActive) return;
        // TMPのコンポーネントだけを無効にしても、3Dメッシュが残る場合を防ぐ。
        if (_sourceIsChild) _screenSource.gameObject.SetActive(false);
        else _screenSource.enabled = false;
        if (_sourceRenderer != null) _sourceRenderer.forceRenderingOff = true;
        _screenLabelActive = true;
        ScreenViews.Add(this);
    }

    private void LateUpdate()
    {
        if (_screenSource == null || _screenStage == null) return;
        // Awake時点でネットワーク管理が見つからない場合も、生成後に接続する。
        if (_screenNetwork == null) _screenNetwork = FindAnyObjectByType<RunnerNetworkSync>();
        if (_screenNetwork == null) return;
        ActivateScreenLabel();
        if (_panelView == null) _panelView = FindAnyObjectByType<GimmickPanelView>();
        bool show = _screenNetwork.IsPlaying && IsNearestVisibleDoor();
        if (_panelView != null && _panelView.gameObject.scene == gameObject.scene)
        {
            if (_screenRoot != null) _screenRoot.SetActive(false);
            if (!show) { _panelView.Hide(_gimmick); return; }
            // ゲストでは停止状態と道上の位置から表示段階だけを判断する。
            bool waiting = _gimmick.IsWaiting || (_screenNetwork.IsStopped &&
                _gimmick.TrackPosition - _screenStage.LeaderTrackPosition <= _gimmick.StopDistance + 0.1f);
            _panelView.Show(_gimmick, _screenSource.text, waiting);
            return;
        }
        if (!show)
        {
            if (_screenRoot != null) _screenRoot.SetActive(false);
            return;
        }
        if (_screenRoot == null) CreateScreenLabel();
        _screenRoot.SetActive(true);
        if (_screenText.text != _screenSource.text) _screenText.text = _screenSource.text;
        if (_screenText.color != _screenSource.color) _screenText.color = _screenSource.color;
    }

    private bool IsNearestVisibleDoor()
    {
        if (_gimmick == null || _gimmick.IsResolved) return false;
        float distance = _gimmick.TrackPosition - _screenStage.LeaderTrackPosition;
        if (distance < -0.05f) return false;
        foreach (var view in ScreenViews)
        {
            if (view == null || view == this || view._screenStage != _screenStage ||
                view._gimmick == null || view._gimmick.IsResolved) continue;
            float other = view._gimmick.TrackPosition - _screenStage.LeaderTrackPosition;
            if (other < -0.05f) continue;
            if (other < distance || (other == distance && view._gimmick.GimmickId < _gimmick.GimmickId))
                return false;
        }
        // 到達直前は、カメラの画角に関係なく条件を確認できるようにする。
        if (distance <= Mathf.Max(12f, _gimmick.StopDistance + 4f)) return true;
        Camera camera = Camera.main;
        if (camera == null) return false;
        Vector3 viewport = camera.WorldToViewportPoint(transform.position);
        return viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f &&
            viewport.y >= 0f && viewport.y <= 1f;
    }

    private void CreateScreenLabel()
    {
        _screenRoot = new GameObject("GimmickConditionHUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        SceneManager.MoveGameObjectToScene(_screenRoot, gameObject.scene);
        var canvas = _screenRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 20;
        var scaler = _screenRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var panel = new GameObject("ConditionPanel", typeof(RectTransform), typeof(Image));
        var rect = panel.GetComponent<RectTransform>();
        rect.SetParent(_screenRoot.transform, false);
        rect.anchorMin = new Vector2(0.43f, 0.53f);
        rect.anchorMax = new Vector2(0.85f, 0.82f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var background = panel.GetComponent<Image>();
        background.color = new Color(0.06f, 0.06f, 0.09f, 0.88f);
        background.raycastTarget = false;

        var label = new GameObject("ConditionText", typeof(RectTransform), typeof(TextMeshProUGUI));
        var labelRect = label.GetComponent<RectTransform>();
        labelRect.SetParent(rect, false);
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(20f, 12f);
        labelRect.offsetMax = new Vector2(-20f, -12f);
        _screenText = label.GetComponent<TextMeshProUGUI>();
        if (_screenSource.font != null) _screenText.font = _screenSource.font;
        _screenText.richText = true;
        _screenText.alignment = TextAlignmentOptions.Center;
        _screenText.enableAutoSizing = true;
        _screenText.fontSizeMin = 18f;
        _screenText.fontSizeMax = 64f;
        _screenText.overflowMode = TextOverflowModes.Overflow;
        _screenText.raycastTarget = false;
    }

    private void OnEnable()
    {
        _gimmick = GetComponent<Gimmick>();
        _gimmick.ProgressChanged += Refresh;
        _gimmick.ViewReset += Refresh;
        _gimmick.Resolved += OnResolved;
        Refresh();
    }

    private void OnDisable()
    {
        ScreenViews.Remove(this);
        if (_panelView != null) _panelView.Hide(_gimmick);
        if (_screenLabelActive && _screenSource != null)
        {
            if (_sourceRenderer != null) _sourceRenderer.forceRenderingOff = _sourceWasForceRenderingOff;
            _screenSource.enabled = _sourceWasEnabled;
            if (_sourceIsChild) _screenSource.gameObject.SetActive(_sourceWasActive);
        }
        _screenLabelActive = false;
        if (_screenRoot != null)
        {
            _screenRoot.SetActive(false);
            Destroy(_screenRoot);
            _screenRoot = null;
            _screenText = null;
        }
        if (_gimmick == null) return;
        _gimmick.ProgressChanged -= Refresh;
        _gimmick.ViewReset -= Refresh;
        _gimmick.Resolved -= OnResolved;
    }

    private void OnResolved(Gimmick gimmick)
    {
        Refresh();
        if (_panelView != null) _panelView.ShowCompleted(gimmick);
    }

    public void Refresh()
    {
        if (_label == null || _gimmick == null) return;
        var nodes = _gimmick.GetConditionNodes();
        if (!(_gimmick.ConditionRoot is GimmickSequenceCondition) &&
            !GimmickConditionDescription.Contains<GimmickParallelCondition>(nodes) &&
            !GimmickConditionDescription.Contains<GimmickSimultaneousCondition>(nodes)) return;
        if (GimmickConditionDescription.UsesTreeDescription(nodes))
        {
            if (GimmickConditionDescription.UsesCompactLabel(nodes)) ConfigureRoleLabel(_label);
            _label.richText = true;
            _label.color = Color.white;
            _label.text = GimmickConditionDescription.DescribeTree(_gimmick);
            return;
        }
        var progress = _gimmick.GetNodeProgress();
        var text = new StringBuilder();
        bool isNext = true;
        int step = 0;
        for (int i = 1; i < nodes.Count; i++)
        {
            if (!(nodes[i] is GimmickSpeechCondition speech)) continue;
            bool isDone = _gimmick.IsResolved || (i < progress.Count && progress[i].IsComplete);
            bool isCurrent = !isDone && isNext;
            if (!isDone) isNext = false;
            Color color = speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color
                ? speech.RequiredColor : Color.white;
            color.a = isDone ? 0.35f : isCurrent ? 1f : 0.7f;
            if (step > 0) text.AppendLine();
            step++;
            text.Append("<color=#").Append(ColorUtility.ToHtmlStringRGBA(color)).Append(">");
            if (isCurrent) text.Append("<b>▶ ");
            else if (isDone) text.Append("✓ ");
            text.Append(step).Append(". ").Append(speech.Word.Length > 0 ? speech.Word : "発話");
            if (speech.Position == GimmickSpeechCondition.PositionMode.Leader) text.Append(" (先頭)");
            if (isCurrent) text.Append("</b>");
            text.Append("</color>");
        }
        _label.richText = true;
        _label.color = Color.white;
        _label.text = text.ToString();
    }

    // 役割表示だけに適用する。繰り返し呼ばれても領域は拡大し続けない。
    internal static void ConfigureRoleLabel(TMP_Text label)
    {
        if (label == null) return;
        var rect = label.rectTransform;
        rect.sizeDelta = new Vector2(Mathf.Max(rect.sizeDelta.x, 6f),
            Mathf.Max(rect.sizeDelta.y, 4.5f));
        label.richText = true;
        label.enableAutoSizing = true;
        label.fontSizeMin = 2f;
        label.fontSizeMax = 6f;
        label.overflowMode = TextOverflowModes.Overflow;
    }
}
