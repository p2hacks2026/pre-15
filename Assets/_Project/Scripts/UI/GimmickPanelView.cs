using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>次のギミックの条件・同期済み進捗を、共通の画面パネルに表示する。</summary>
public sealed class GimmickPanelView : MonoBehaviour
{
    [SerializeField] private RectTransform _panel;
    [SerializeField] private TMP_Text _conditionText;
    [SerializeField] private TMP_Text _stateText;
    [SerializeField] private GameObject _volumeRoot;
    [SerializeField] private Image _volumeFill;
    [SerializeField] private RectTransform _volumeTrack;
    [SerializeField] private RectTransform _threshold;
    [SerializeField] private TMP_Text _volumeText;
    [SerializeField] private Image[] _people;
    [SerializeField] private Image[] _segments;
    [SerializeField] private Image _exclamation;
    [SerializeField] private Image _check;
    [SerializeField] private Vector2 _approachMin = new Vector2(0.58f, 0.51f);
    [SerializeField] private Vector2 _approachMax = new Vector2(0.93f, 0.77f);
    [SerializeField] private Vector2 _waitingMin = new Vector2(0.34f, 0.53f);
    [SerializeField] private Vector2 _waitingMax = new Vector2(0.79f, 0.82f);
    [SerializeField, Min(0f)] private float _completedSeconds = 0.65f;
    private Gimmick _current;
    private float _completeUntil;
    private bool _isComplete;
    private bool _hasVolume;
    private RunnerNetworkSync _network;
    private VoiceAbilityInput _voice;
    private ulong _round;

    private void Awake()
    {
        if (_panel != null) _panel.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (_network == null) _network = FindAnyObjectByType<RunnerNetworkSync>();
        if (_network == null || !_network.IsPlaying || _round != _network.RoundId)
        {
            if (_network != null) _round = _network.RoundId;
            Clear();
            return;
        }
        if (_isComplete && Time.unscaledTime >= _completeUntil) Clear();
        if (!_isComplete && _current == null) Clear();
        if (_hasVolume && !_isComplete) RefreshVolume();
    }

    public void Show(Gimmick gimmick, string conditionText, bool isWaiting)
    {
        if (gimmick == null || _panel == null || gimmick.IsResolved) return;
        if (_network == null) _network = FindAnyObjectByType<RunnerNetworkSync>();
        if (_network == null || !_network.IsPlaying) return;
        if (_round != _network.RoundId) { Clear(); _round = _network.RoundId; }
        if (_isComplete && Time.unscaledTime < _completeUntil) return;
        _isComplete = false;
        _current = gimmick;
        Place(isWaiting);
        _panel.gameObject.SetActive(true);
        if (_stateText != null) _stateText.text = isWaiting ? "発話して突破" : "次の条件";
        if (_conditionText != null)
        {
            var rect = _conditionText.rectTransform;
            rect.anchorMin = new Vector2(0.24f, 0.24f);
            rect.anchorMax = new Vector2(0.89f, 0.72f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _conditionText.text = conditionText;
            var speech = gimmick.ConditionRoot as GimmickSpeechCondition;
            var color = speech != null && speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color
                ? speech.RequiredColor : Color.white;
            _conditionText.color = color;
        }
        if (_check != null) _check.gameObject.SetActive(false);
        RefreshCondition(gimmick);
    }

    public void ShowCompleted(Gimmick gimmick)
    {
        if (_current != gimmick || gimmick == null || _panel == null || _isComplete) return;
        if (_network == null || !_network.IsPlaying) return;
        _isComplete = true;
        _completeUntil = Time.unscaledTime + _completedSeconds;
        if (_stateText != null) _stateText.text = "突破成功";
        if (_conditionText != null)
        {
            int required = gimmick.ConditionRoot is GimmickSpeechCondition speech ? speech.RequiredCount :
                gimmick.Progress != null ? gimmick.Progress.Required : 0;
            var rect = _conditionText.rectTransform;
            rect.anchorMin = new Vector2(0.24f, 0.13f);
            rect.anchorMax = new Vector2(0.76f, 0.28f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _conditionText.text = required > 1 ? required + "/" + required : "CLEAR";
            _conditionText.color = Color.white;
        }
        if (_check != null) _check.gameObject.SetActive(true);
        if (_exclamation != null) _exclamation.gameObject.SetActive(false);
        _hasVolume = false;
        if (_volumeRoot != null) _volumeRoot.SetActive(false);
        SetIndicators(_people, 0, 0);
        SetIndicators(_segments, 0, 0);
    }

    public void Hide(Gimmick gimmick)
    {
        if (_current == gimmick && !_isComplete) Clear();
    }

    private void Clear()
    {
        _current = null;
        _isComplete = false;
        _hasVolume = false;
        if (_panel != null && _panel.gameObject.activeSelf) _panel.gameObject.SetActive(false);
    }

    private void Place(bool waiting)
    {
        _panel.anchorMin = waiting ? _waitingMin : _approachMin;
        _panel.anchorMax = waiting ? _waitingMax : _approachMax;
        _panel.offsetMin = _panel.offsetMax = Vector2.zero;
    }

    private void RefreshCondition(Gimmick gimmick)
    {
        int required = 0, current = 0, people = 0, spoken = 0;
        VolumeRequirement volume = VolumeRequirement.Any;
        // 複合条件は既存のテキスト表現を保持し、曖昧な単一ゲージに集約しない。
        if (gimmick.ConditionRoot is GimmickSpeechCondition speech && gimmick.GetConditionNodes().Count == 1)
        {
            var progress = gimmick.GetNodeProgress();
            var state = progress.Count > 0 ? progress[0] : default;
            required = speech.RequiredCount;
            current = state.Current;
            people = speech.HasPeopleCondition ? speech.RequiredPeople(gimmick.ParticipantCount) : 0;
            spoken = state.SpeakerCount;
            volume = speech.Volume;
        }
        else if (!gimmick.HasConditionTree)
        {
            var progress = gimmick.Progress;
            if (progress != null) { required = progress.Required; current = progress.Current; }
            var condition = gimmick.GetComponent<VolumeCondition>();
            if (condition != null) volume = condition.Requirement;
        }
        SetIndicators(_people, people, spoken);
        SetIndicators(_segments, required > 1 ? required : 0, current);
        _hasVolume = volume != VolumeRequirement.Any;
        if (_volumeRoot != null) _volumeRoot.SetActive(_hasVolume);
        if (_exclamation != null) _exclamation.gameObject.SetActive(volume == VolumeRequirement.Loud);
        if (_hasVolume) RefreshVolume();
    }

    private void RefreshVolume()
    {
        if (_voice == null) _voice = FindAnyObjectByType<VoiceAbilityInput>();
        float level = _voice != null && _voice.IsListening ? Mathf.Clamp01(_voice.LivePassion) : 0f;
        if (_volumeFill != null) _volumeFill.fillAmount = level;
        if (_voice != null && _threshold != null && _volumeTrack != null)
        {
            var anchor = _threshold.anchorMin;
            anchor.y = Mathf.Clamp01(_voice.LoudThresholdPercent / 100f);
            _threshold.anchorMin = _threshold.anchorMax = anchor;
            _threshold.anchoredPosition = Vector2.zero;
        }
        if (_volumeText != null) _volumeText.text = Mathf.RoundToInt(level * 100f) + "%";
    }

    private static void SetIndicators(Image[] icons, int required, int current)
    {
        if (icons == null) return;
        int visible = Mathf.Min(Mathf.Max(0, required), icons.Length);
        for (int i = 0; i < icons.Length; i++)
        {
            var icon = icons[i];
            if (icon == null) continue;
            icon.gameObject.SetActive(i < visible);
            bool filled = required <= visible ? i < current : (i + 1f) / visible <= (float)current / required;
            icon.color = filled ? new Color(0.42f, 1f, 0.75f) : new Color(1f, 1f, 1f, 0.32f);
        }
    }
}
