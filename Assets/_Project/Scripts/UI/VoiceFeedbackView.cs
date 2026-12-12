using TMPro;
using UnityEngine;

/// <summary>本人の入力・認識・ホスト判定を左下のHUDに表示する。</summary>
[DisallowMultipleComponent]
public sealed class VoiceFeedbackView : MonoBehaviour
{
    [SerializeField] private GameObject _feedbackRoot;
    [SerializeField] private TMP_Text _word;
    [SerializeField] private TMP_Text _message;
    [SerializeField] private GimmickPanelView _gimmickPanel;
    [SerializeField] private Texture2D _flashTexture;
    [SerializeField, Min(.1f)] private float _displaySeconds = 1.5f;

    private RunnerNetworkSync _network;
    private RunnerVoiceSync _sync;
    private VoiceAbilityInput _input;
    private RunnerVoiceFeedback _lastFlash;
    private ulong _flashClient;
    private float _lastVoiceAt = -10f;
    private float _voiceStartedAt = -10f;
    private static readonly Color InputColor = new Color(.35f, .86f, .94f);
    private static readonly Color SuccessColor = new Color(.25f, 1f, .54f);
    private static readonly Color FailureColor = new Color(1f, .39f, .39f);
    private static readonly Color NeutralColor = new Color(.75f, .80f, .83f);

    private void Update()
    {
        if (_network == null) _network = FindAnyObjectByType<RunnerNetworkSync>();
        if (_network == null || !_network.IsPlaying || _network.IsEnding)
        {
            ClearFeedback();
            return;
        }
        if (_sync == null || _sync.gameObject != _network.gameObject) _sync = _network.GetComponent<RunnerVoiceSync>();
        if (_input == null) _input = FindAnyObjectByType<VoiceAbilityInput>();
        if (_sync == null || _input == null) { ClearFeedback(); return; }

        float now = Time.unscaledTime;
        if (_input.IsListening && _input.LiveDbfs >= _input.VoiceThresholdDbfs)
        {
            if (now - _lastVoiceAt >= .2f) _voiceStartedAt = now;
            _lastVoiceAt = now;
        }
        RunnerVoiceFeedback feedback = _sync.LocalFeedback;
        bool current = feedback.Sequence != 0 && feedback.RoundId == _network.RoundId &&
            _sync.LocalFeedbackClientId == _network.LocalClientId;
        if (current && feedback.IsClearFailure &&
            (_lastFlash.RoundId != feedback.RoundId || _lastFlash.Sequence != feedback.Sequence || _flashClient != _network.LocalClientId))
        {
            _lastFlash = feedback;
            _flashClient = _network.LocalClientId;
            if (now - _sync.LocalFeedbackAt < .4f && _gimmickPanel != null && _flashTexture != null)
                _gimmickPanel.TryPlayFailureFlash(feedback.GimmickId, _flashTexture);
        }

        // 新しい発話が始まったら聞き取り中を優先する。
        if (now - _lastVoiceAt < .2f && (!current || _voiceStartedAt > _sync.LocalFeedbackAt))
        {
            Show("VOICE INPUT", "聞き取り中…", InputColor);
            return;
        }
        if (current && now - _sync.LocalFeedbackAt < _displaySeconds)
        {
            string word = "「" + _sync.LocalFeedbackWord + "」";
            switch (feedback.Result)
            {
                case RunnerVoiceFeedback.Kind.Recognized: Show(word, "認識済み・判定待ち", InputColor); break;
                case RunnerVoiceFeedback.Kind.NoTarget: Show(word, "認識済み", InputColor); break;
                case RunnerVoiceFeedback.Kind.Accepted: Show(word, "発話成功！", SuccessColor); break;
                case RunnerVoiceFeedback.Kind.Completed: Show(word, "条件達成！", SuccessColor); break;
                case RunnerVoiceFeedback.Kind.TooQuiet: Show(word, "もっと大きな声で！", FailureColor); break;
                case RunnerVoiceFeedback.Kind.TooLoud: Show(word, "普通の声で！", FailureColor); break;
                case RunnerVoiceFeedback.Kind.WrongSpeaker: Show(word, "担当が違います", FailureColor); break;
                case RunnerVoiceFeedback.Kind.WrongPosition: Show(word, "列の位置が違います", FailureColor); break;
                case RunnerVoiceFeedback.Kind.WrongTiming: Show(word, "タイミングが違います", FailureColor); break;
                case RunnerVoiceFeedback.Kind.WrongOrder: Show(word, "発話の順番が違います", FailureColor); break;
                case RunnerVoiceFeedback.Kind.WrongWord: Show(word, "言葉が違います", FailureColor); break;
                case RunnerVoiceFeedback.Kind.AlreadySpoken: Show(word, "発話済みです", FailureColor); break;
                default: Show(word, "条件未達成", NeutralColor); break;
            }
            return;
        }
        if (now - _lastVoiceAt < .2f) Show("VOICE INPUT", "聞き取り中…", InputColor);
        else Hide();
    }

    private void Show(string word, string message, Color color)
    {
        if (_feedbackRoot != null && !_feedbackRoot.activeSelf) _feedbackRoot.SetActive(true);
        if (_word != null) _word.text = word;
        if (_message != null)
        {
            _message.text = message;
            _message.color = color;
        }
    }

    private void Hide()
    {
        if (_feedbackRoot != null && _feedbackRoot.activeSelf) _feedbackRoot.SetActive(false);
    }

    private void ClearFeedback()
    {
        Hide();
        _lastVoiceAt = -10f;
        _voiceStartedAt = -10f;
        _lastFlash = default;
        _flashClient = 0;
    }

    private void OnDisable() => ClearFeedback();
}
