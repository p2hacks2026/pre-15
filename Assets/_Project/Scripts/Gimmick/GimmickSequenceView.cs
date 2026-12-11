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
            string conditionText = _screenSource.text;
            if (_screenSource.color != Color.white)
                conditionText = "<color=#" + ColorUtility.ToHtmlStringRGBA(_screenSource.color) + ">" + conditionText + "</color>";
            _panelView.Show(_gimmick, conditionText, waiting);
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
        if (!(_gimmick.ConditionRoot is GimmickSequenceCondition) && !ContainsParallel(nodes) && !ContainsSimultaneous(nodes)) return;
        if (ContainsOr(nodes) || ContainsRole(nodes) || ContainsDecay(nodes) || ContainsTiming(nodes) || ContainsParallel(nodes) || ContainsSimultaneous(nodes))
        {
            if (ContainsRole(nodes) || ContainsDecay(nodes) || ContainsTiming(nodes) || ContainsParallel(nodes) || ContainsSimultaneous(nodes)) ConfigureRoleLabel(_label);
            _label.richText = true;
            _label.color = Color.white;
            _label.text = DescribeOrTree(_gimmick);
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

    internal static bool ContainsRole(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickRoleCondition) return true;
        return false;
    }

    internal static bool ContainsOr(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickOrCondition) return true;
        return false;
    }

    internal static bool ContainsDecay(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickDecayCondition) return true;
        return false;
    }

    internal static bool ContainsTiming(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickTimingCondition) return true;
        return false;
    }

    internal static bool ContainsParallel(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickParallelCondition) return true;
        return false;
    }

    internal static bool ContainsSimultaneous(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickSimultaneousCondition) return true;
        return false;
    }

    // 扉と順序表示で共通の仮表示。同期済みの値だけから達成状況を描画する。
    internal static string DescribeOrTree(Gimmick gimmick)
    {
        var nodes = gimmick.GetConditionNodes();
        var progress = gimmick.GetNodeProgress();
        if (nodes.Count == 0) return "";
        var text = new StringBuilder();
        if (gimmick.IsResolved) text.AppendLine("突破済み");
        int index = 0;
        AppendNode(text, nodes[0], progress, gimmick, 0, ref index, true, ContainsRole(nodes));
        return text.ToString();
    }

    private static void AppendNode(StringBuilder text, GimmickConditionNode node,
        IReadOnlyList<GimmickNodeProgress> progress, Gimmick gimmick, int depth, ref int index, bool isAvailable, bool compactRole)
    {
        int participants = gimmick.ParticipantCount;
        int id = index++;
        var state = id < progress.Count ? progress[id] : default;
        // 単純な順序の見出しは役割表示では省き、発話に使える行数を確保する。
        bool hideHeading = compactRole && depth == 0 && node is GimmickSequenceCondition &&
            node.RequiredCount == 1 && !node.HasPeopleCondition;
        int indent = compactRole ? Mathf.Max(0, depth - 1) * 2 : depth * 2;
        if (!hideHeading)
        {
            if (text.Length > 0 && text[text.Length - 1] != '\n') text.AppendLine();
            text.Append(' ', indent);
            text.Append(state.IsComplete ? "✓ " : isAvailable ? (compactRole ? "▶ " : "・ ") : "－ ");
        }
        if (node is GimmickSpeechCondition speech)
        {
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color)
                text.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(speech.RequiredColor)).Append(">");
            text.Append(speech.Word.Length > 0 ? speech.Word : "発話");
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color) text.Append("</color>");
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.CallWord ||
                speech.Speaker == GimmickSpeechCondition.SpeakerMode.Role ||
                speech.Speaker == GimmickSpeechCondition.SpeakerMode.ExceptRole)
                text.Append(" ").Append(speech.SpeakerKey)
                    .Append(speech.Speaker == GimmickSpeechCondition.SpeakerMode.ExceptRole ? "以外" : "");
            if (speech.Position != GimmickSpeechCondition.PositionMode.Any)
                text.Append(speech.Position == GimmickSpeechCondition.PositionMode.Leader ? " 先頭" : " 先頭以外");
            if (speech.Volume != VolumeRequirement.Any)
                text.Append(speech.Volume == VolumeRequirement.Loud ? " 大声" : " 普通の声");
        }
        else if (!hideHeading) text.Append(node is GimmickOrCondition ? "OR（いずれか）" :
            node is GimmickSequenceCondition ? "順序" : node is GimmickParallelCondition ? "並行（同時成立）" : "AND（すべて）");
        if (node is GimmickRoleCondition role)
        {
            text.AppendLine().Append(' ', indent).Append(role.Role).Append(" ")
                .Append(state.SpeakerCount).Append("/").Append(role.MaxMembers).Append("人 ")
                .Append(state.IsComplete ? "確定" : isAvailable ? "募集中" : "待機")
                .AppendLine().Append(' ', indent).Append("担当：")
                .Append(gimmick.DescribeRoleMembers(state.SpokenMask));
        }
        else if (node is GimmickDecayCondition decay)
        {
            float ratio = decay.GetProgressRatio(state.Current);
            int filled = Mathf.Clamp(Mathf.FloorToInt(ratio * 10f), 0, 10);
            string color = state.IsComplete ? "70D69A" : "FFC05A";
            text.AppendLine().Append(' ', indent)
                .Append("<color=#").Append(color).Append(">[")
                .Append('#', filled).Append('-', 10 - filled).Append("]</color> ")
                .Append(Mathf.RoundToInt(ratio * 100f)).Append("% ")
                .Append(state.IsComplete ? (decay.RequiresMaintenance ? "維持中" : "成立") : "未成立");
        }
        else if (!(node is GimmickSimultaneousCondition) && (node.Children.Count == 0 || node.RequiredCount != 1) &&
            (!compactRole || node.RequiredCount != 1))
            text.Append(" ").Append(state.Current).Append("/").Append(node.RequiredCount == 0 ? "∞" : node.RequiredCount.ToString());
        if (node is GimmickParallelCondition parallel)
        {
            float elapsed = Mathf.Min(state.Elapsed, parallel.HoldSeconds);
            int filled = parallel.HoldSeconds > 0f
                ? Mathf.Clamp(Mathf.FloorToInt(elapsed / parallel.HoldSeconds * 10f), 0, 10)
                : (state.IsComplete ? 10 : 0);
            text.AppendLine().Append(' ', indent)
                .Append("同時成立 [").Append('#', filled).Append('-', 10 - filled).Append("] ")
                .Append(elapsed.ToString("0.0#")).Append("/").Append(parallel.HoldSeconds.ToString("0.0#"))
                .Append("秒");
        }
        if (node is GimmickTimingCondition timing)
        {
            text.AppendLine().Append(' ', indent);
            if (state.IsComplete || gimmick.IsResolved) text.Append("成立");
            else if (!isAvailable) text.Append("順番待ち");
            else if (!state.HasTiming) text.Append("到達待ち");
            else
            {
                float duration = state.IsInitialWait ? timing.InitialDelaySeconds :
                    state.IsAccepting ? timing.WindowSeconds : timing.PeriodSeconds - timing.WindowSeconds;
                float ratio = duration > 0f ? Mathf.Clamp01(state.TimingRemaining / duration) : 0f;
                int filled = Mathf.Clamp(Mathf.CeilToInt(ratio * 10f), 0, 10);
                string color = state.IsAccepting ? "70D69A" : "FFC05A";
                text.Append("<color=#").Append(color).Append(">")
                    .Append(state.IsAccepting ? "受付中 " : "受付待ち ")
                    .Append('[').Append('#', filled).Append('-', 10 - filled).Append("]</color> ")
                    .Append(state.TimingRemaining.ToString("F1")).Append("秒");
            }
        }
        if (node is GimmickSimultaneousCondition simultaneous)
        {
            text.AppendLine().Append(' ', indent).Append("同時発話 ")
                .Append(state.SpeakerCount).Append("/").Append(node.RequiredPeople(participants)).Append("人");
            text.AppendLine().Append(' ', indent).Append("発話済み：")
                .Append(gimmick.DescribeRoleMembers(state.SpokenMask));
            text.AppendLine().Append(' ', indent);
            if (state.IsComplete || gimmick.IsResolved) text.Append("成立");
            else if (!isAvailable) text.Append("順番待ち");
            else if (!state.IsAccepting) text.Append("発話待ち ").Append(simultaneous.WindowSeconds.ToString("0.0#")).Append("秒以内");
            else
            {
                int filled = Mathf.Clamp(Mathf.CeilToInt(state.TimingRemaining / simultaneous.WindowSeconds * 10f), 0, 10);
                text.Append("<color=#FFC05A>[").Append('#', filled).Append('-', 10 - filled)
                    .Append("]</color> 残り ").Append(state.TimingRemaining.ToString("F1")).Append("秒");
            }
        }
        else if (node.HasPeopleCondition)
            text.Append(" ").Append(state.SpeakerCount).Append("/").Append(node.RequiredPeople(participants)).Append("人");
        bool isNext = isAvailable && !state.IsComplete;
        foreach (var child in node.Children)
        {
            bool childComplete = index < progress.Count && progress[index].IsComplete;
            AppendNode(text, child, progress, gimmick, depth + 1, ref index, isNext, compactRole);
            if (node is GimmickSequenceCondition && !childComplete) isNext = false;
        }
    }
}
