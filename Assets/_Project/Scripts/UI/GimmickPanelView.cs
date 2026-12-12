using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>既存のギミック条件と同期済み進捗を読み、発話・担当・達成数を分けて表示する。</summary>
public sealed class GimmickPanelView : MonoBehaviour
{
    [SerializeField] private RectTransform _panel;
    [SerializeField] private TMP_Text _conditionText;
    [SerializeField] private TMP_Text _stateText;
    [SerializeField] private TMP_Text _progressText;
    [SerializeField] private GameObject _volumeRoot;
    [SerializeField] private Image _volumeFill;
    [SerializeField] private RectTransform _volumeTrack;
    [SerializeField] private RectTransform _threshold;
    [SerializeField] private TMP_Text _volumeText;
    [SerializeField] private Image[] _people;
    [SerializeField] private Image[] _segments;
    [SerializeField] private Image _exclamation;
    [SerializeField] private Image _check;
    [SerializeField] private RectTransform _checkSlot;
    // 従来の待機位置を固定表示の基準として使用する。Prefabの設定名は維持する。
    [SerializeField] private Vector2 _waitingMin = new Vector2(0.32f, 0.58f);
    [SerializeField] private Vector2 _waitingMax = new Vector2(0.68f, 0.84f);
    [SerializeField, Min(0f)] private float _completedSeconds = 0.85f;
    [Header("条件達成リアクション")]
    [SerializeField, Min(1f)] private float _reactionScale = 1.6f;
    [SerializeField, Min(0f)] private float _reactionAngle = 30f;
    [SerializeField, Min(0f)] private float _reactionSeconds = 0.7f;
    [SerializeField, Min(1f)] private float _completeReactionScale = 1.9f;
    [SerializeField, Min(0f)] private float _completeReactionAngle = 35f;
    [SerializeField, Min(0f)] private float _completeReactionSeconds = 0.8f;
    private readonly UiIconReaction _reaction = new();
    private bool _hasIndicatorSnapshot;
    private GimmickSpeechCondition _indicatorLeaf;
    private int _previousCount;
    private int _previousPeople;
    private int _previousSpokenMask;
    private uint _previousCountColors;
    private readonly List<int> _peopleColorSlots = new();
    private Gimmick _current;
    private float _completeUntil;
    private bool _isComplete;
    private bool _hasVolume;
    private RunnerNetworkSync _network;
    private VoiceAbilityInput _voice;
    private LeaderSwitch _leader;
    private ulong _round;
    private Image[] _countMarks;
    private Transform _peopleFrame;
    private Transform _countFrame;
    private GimmickConditionExtras _extras;
    private RawImage _flash;
    private Color _flashColor;
    private float _flashStartedAt;
    private float _flashSeconds;
    private float _flashPeak;
    private bool _isFailureFlash;
    private static readonly Color Complete = Color.white;
    private static readonly Color Pending = new Color(0.28f, 0.30f, 0.33f);

    private void Awake()
    {
        if (_panel != null)
        {
            _peopleFrame = _panel.Find("LeftConditionFrame");
            _countFrame = _panel.Find("RightConditionFrame");
            _extras = GimmickConditionExtras.Create(_panel, _conditionText);
            Place();
            _panel.gameObject.SetActive(false);
        }
        // 既存の右上の！画像を回数表示として利用する。透明な親Imageは除外する。
        var marks = new List<Image>();
        if (_exclamation != null)
            foreach (Image image in _exclamation.GetComponentsInChildren<Image>(true))
                if (image != _exclamation && image.sprite != null) marks.Add(image);
        _countMarks = marks.ToArray();
        EnlargeIndicatorLayout();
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
        _reaction.Tick(Time.unscaledDeltaTime);
        TickFlash();
        if (_isComplete && Time.unscaledTime >= _completeUntil) Clear();
        if (!_isComplete && _current == null) Clear();
        if (_hasVolume && !_isComplete) RefreshVolume();
        // 順序・分岐の手順と残り時間は、毎フレーム同期済みの進捗から更新する。
        if (_extras != null && _current != null && !_isComplete)
        {
            _extras.ConfigureReaction(_reactionScale, _reactionAngle, _reactionSeconds);
            _extras.Tick(_current, DescribeColor);
        }
    }

    public void Show(Gimmick gimmick, string conditionText, bool isWaiting)
    {
        if (!isActiveAndEnabled || gimmick == null || _panel == null || gimmick.IsResolved) return;
        if (_network == null) _network = FindAnyObjectByType<RunnerNetworkSync>();
        if (_network == null || !_network.IsPlaying) return;
        if (_round != _network.RoundId) { Clear(); _round = _network.RoundId; }
        if (_isComplete && Time.unscaledTime < _completeUntil) return;
        _isComplete = false;
        if (_current != gimmick) ResetIndicatorHistory();
        _current = gimmick;
        // 接近・停止で位置やサイズを切り替えない。
        _panel.gameObject.SetActive(true);
        if (_check != null) _check.gameObject.SetActive(false);
        RefreshCondition(gimmick, conditionText, false);
    }

    public void ShowCompleted(Gimmick gimmick)
    {
        if (!isActiveAndEnabled || _current != gimmick || gimmick == null || _panel == null || _isComplete) return;
        if (_network == null || !_network.IsPlaying) return;
        _isComplete = true;
        if (_extras != null) _extras.Hide();
        _completeUntil = Time.unscaledTime + _completedSeconds;
        // 最後に計測した声量を残す。成功を理由に声量を100%へ書き換えない。
        RefreshCondition(gimmick, "", true);
        if (_conditionText != null) _conditionText.gameObject.SetActive(false);
        if (_stateText != null) _stateText.gameObject.SetActive(false);
        if (_check != null)
        {
            _check.gameObject.SetActive(true);
            _reaction.Play(_check.rectTransform, _completeReactionScale, _completeReactionAngle,
                Mathf.Min(_completeReactionSeconds, _completedSeconds));
        }
        if (_progressText != null && string.IsNullOrEmpty(_progressText.text))
        {
            _progressText.text = "突破成功";
            _progressText.gameObject.SetActive(true);
        }
    }

    public void Hide(Gimmick gimmick)
    {
        if (_current == gimmick && !_isComplete) Clear();
    }

    private void OnDisable() => Clear();

    private void ResetIndicatorHistory()
    {
        _reaction.ResetAll();
        ResetFlash();
        _hasIndicatorSnapshot = false;
        _indicatorLeaf = null;
        _previousCount = _previousPeople = _previousSpokenMask = 0;
        _previousCountColors = 0;
        _peopleColorSlots.Clear();
    }

    private void Clear()
    {
        ResetIndicatorHistory();
        _current = null;
        _isComplete = false;
        _hasVolume = false;
        if (_extras != null) _extras.Hide();
        if (_panel != null && _panel.gameObject.activeSelf) _panel.gameObject.SetActive(false);
    }

    private void Place()
    {
        // 画面上部中央に固定する。初回表示・停止・突破成功で同じアンカーを使う。
        Vector2 center = new Vector2(0.5f, (_waitingMin.y + _waitingMax.y) * 0.5f + 0.03f);
        Vector2 half = Vector2.Scale((_waitingMax - _waitingMin) * 0.5f, new Vector2(1.25f, 1.10f));
        center.y = Mathf.Clamp(center.y, half.y + 0.02f, 0.85f - half.y);
        _panel.anchorMin = center - half;
        _panel.anchorMax = center + half;
        _panel.offsetMin = _panel.offsetMax = Vector2.zero;
    }

    // 既存の確定済み演出から呼ばれる。現在表示しているギミックだけに反応する。
    internal bool TryPlayFlash(Gimmick source, Texture texture, Color color, Vector2 coverage,
        float duration, float opacity) => PlayFlash(source, texture, color, coverage, duration, opacity, false);

    internal bool TryPlayFailureFlash(int gimmickId, Texture texture)
    {
        if (_current == null || _current.GimmickId != gimmickId || !_current.IsWaiting || _current.IsResolved ||
            _isComplete) return false;
        return PlayFlash(_current, texture, new Color(1f, .04f, .04f), new Vector2(1.95f, 1.95f), .4f, .2f, true);
    }

    private bool PlayFlash(Gimmick source, Texture texture, Color color, Vector2 coverage,
        float duration, float opacity, bool isFailure)
    {
        if (!isActiveAndEnabled || source == null || source != _current || _panel == null ||
            !_panel.gameObject.activeInHierarchy || texture == null || duration <= 0f || opacity <= 0f ||
            _network == null || !_network.IsPlaying || _round != _network.RoundId) return false;

        // 進捗・個別成立・全成立が連続しても重ねず、強い方の演出を優先する。
        if (_flash != null && _flash.gameObject.activeSelf &&
            Time.unscaledTime - _flashStartedAt < _flashSeconds)
        {
            // 緑の進捗・成功は赤より優先し、発光を重ねない。
            if (isFailure && !_isFailureFlash) return true;
            if (isFailure == _isFailureFlash && _flashPeak > opacity) return true;
        }
        if (_flash == null)
        {
            var root = new GameObject("GimmickPanelBackFlash", typeof(RectTransform), typeof(RawImage));
            root.transform.SetParent(_panel, false);
            root.transform.SetAsFirstSibling();
            _flash = root.GetComponent<RawImage>();
            _flash.raycastTarget = false;
            _flash.maskable = false;
        }

        // パネル背景より先に描画する。枠の外側まで柔らかく発光させる。
        Vector2 half = new Vector2(Mathf.Max(1f, coverage.x), Mathf.Max(1f, coverage.y)) * 0.5f;
        RectTransform rect = _flash.rectTransform;
        rect.anchorMin = Vector2.one * 0.5f - half;
        rect.anchorMax = Vector2.one * 0.5f + half;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        _flash.texture = texture;
        _flashColor = color;
        _isFailureFlash = isFailure;
        _flashPeak = Mathf.Clamp01(opacity);
        _flashSeconds = duration;
        _flashStartedAt = Time.unscaledTime;
        _flash.color = new Color(color.r, color.g, color.b, _flashPeak);
        _flash.gameObject.SetActive(true);
        return true;
    }

    private void TickFlash()
    {
        if (_flash == null || !_flash.gameObject.activeSelf) return;
        float t = (Time.unscaledTime - _flashStartedAt) / Mathf.Max(0.001f, _flashSeconds);
        if (t >= 1f)
        {
            ResetFlash();
            return;
        }
        float alpha = _flashPeak * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t)));
        _flash.color = new Color(_flashColor.r, _flashColor.g, _flashColor.b, alpha);
    }

    private void ResetFlash()
    {
        _flashPeak = 0f;
        _isFailureFlash = false;
        if (_flash != null)
        {
            _flash.color = Color.clear;
            _flash.gameObject.SetActive(false);
        }
    }

    // 画像自体のアスペクト比とリアクション用のScaleは維持し、親の枠を広げる。
    private void EnlargeIndicatorLayout()
    {
        if (_panel == null) return;
        if (_peopleFrame is RectTransform peopleFrame)
            SetRect(peopleFrame, 0.035f, 0.875f, 0.43f, 0.945f);
        if (_countFrame is RectTransform countFrame)
            SetRect(countFrame, 0.60f, 0.875f, 0.97f, 0.945f);
        if (_people != null)
        {
            int count = Mathf.Min(_people.Length, GimmickConditionNode.MaxPeople);
            for (int i = 0; i < count; i++)
            {
                Image icon = _people[i];
                if (icon == null || !(icon.transform.parent is RectTransform slot) ||
                    slot.parent != _panel) continue;
                // 既存の揺動時も発話キーワードへ重なりにくいよう、上側に余白を確保する。
                float x = 0.095f + 0.09f * i;
                SetRect(slot, x - 0.0365f, 0.89f, x + 0.0365f, 1.103f);
            }
        }
        if (_exclamation != null && _exclamation.transform.parent == _panel)
            SetRect(_exclamation.rectTransform, 0.66f, 0.90f, 0.946f, 1.134f);
    }

    private void RefreshCondition(Gimmick gimmick, string fallback, bool completed)
    {
        int required = 0, current = 0, people = 0, spoken = 0, spokenMask = 0;
        uint countColors = 0;
        VolumeRequirement volume = VolumeRequirement.Any;
        var detail = new List<string>();
        string word = fallback ?? "";
        Color? speakerColor = null;
        bool simple = false;
        GimmickSpeechCondition leaf = null;
        // 複合条件では、いま必要な発話条件を大きく表示し、全体の手順は下の表示に任せる(#158)。
        if (GimmickConditionExtras.FindCurrentLeaf(gimmick, out var speech, out var state, out _))
        {
            simple = true;
            leaf = speech;
            required = speech.RequiredCount;
            current = state.Current;
            people = speech.HasPeopleCondition ? speech.RequiredPeople(gimmick.ParticipantCount) : 0;
            if (speech is GimmickRoleCondition role)
            {
                people = role.MaxMembers > 1 ? role.MaxMembers : 0;
                detail.Add(role.Role);
            }
            // 減少条件の達成度は、下の時間バーに「達成度」として出す。
            if (speech is GimmickDecayCondition) required = 1;
            spoken = state.SpeakerCount;
            spokenMask = state.SpokenMask;
            countColors = state.CountColors;
            volume = speech.Volume;
            word = speech.Word.Length > 0 ? speech.Word : "発話";
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color)
            {
                speakerColor = speech.RequiredColor;
                detail.Add(DescribeColor(speech.RequiredColor));
                if (_extras != null && _extras.LocalColor.HasValue &&
                    GimmickSpeechCondition.SameColor(speech.RequiredColor, _extras.LocalColor.Value))
                    detail.Add("あなた");
            }
            else if (speech.Speaker != GimmickSpeechCondition.SpeakerMode.Any)
                detail.Add(speech.SpeakerKey + (speech.Speaker == GimmickSpeechCondition.SpeakerMode.ExceptRole ? "以外" : ""));
            if (speech.Position == GimmickSpeechCondition.PositionMode.Leader) detail.Add("先頭");
            if (speech.Position == GimmickSpeechCondition.PositionMode.NonLeader) detail.Add("先頭以外");
            if (speech.PeopleMode == PeopleRequirement.All) detail.Add("全員");
            if (speech.RequiresContinuousInput) detail.Add("連続発話");
            if (speech.TimeLimitSeconds > 0f) detail.Add(speech.TimeLimitSeconds.ToString("0.##") + "秒以内");
        }
        else if (!gimmick.HasConditionTree)
        {
            var legacyWord = gimmick.GetComponent<WordCondition>();
            var color = gimmick.GetComponent<ColorCondition>();
            var condition = gimmick.GetComponent<VolumeCondition>();
            var leader = gimmick.GetComponent<LeaderCondition>();
            if (legacyWord != null || color != null || condition != null || leader != null)
            {
                simple = true;
                word = legacyWord != null ? legacyWord.Word : "";
                if (string.IsNullOrEmpty(word)) word = "発話";
                if (color != null) { speakerColor = color.RequiredColor; detail.Add(DescribeColor(color.RequiredColor)); }
                if (leader != null) detail.Add("先頭");
                var progress = gimmick.Progress;
                if (progress != null)
                {
                    required = progress.Required;
                    current = progress.Current;
                    var values = gimmick.GetNodeProgress();
                    if (values.Count > 0) countColors = values[0].CountColors;
                }
                if (condition != null) volume = condition.Requirement;
            }
        }

        if (volume == VolumeRequirement.Loud) detail.Add("大声のみ");
        if (volume == VolumeRequirement.Normal) detail.Add("普通の声のみ");
        _hasVolume = volume != VolumeRequirement.Any;
        if (_volumeRoot != null) _volumeRoot.SetActive(_hasVolume);
        // 人数は左上、回数は右上、大声条件は声量バーと閾値で表示する。
        bool hasPeople = simple && people > 0;
        bool hasCount = simple && (required > 1 || required == 0);
        bool showCountMarks = hasCount && required > 0 && _countMarks != null &&
                              required <= _countMarks.Length;
        if (_peopleFrame != null) _peopleFrame.gameObject.SetActive(hasPeople);
        if (_countFrame != null) _countFrame.gameObject.SetActive(showCountMarks);
        if (_exclamation != null) _exclamation.gameObject.SetActive(showCountMarks);
        // 初回表示・別条件への切り替えはスナップショットとして扱う。
        // 人数アイコンは既存の人数表示であり、プレイヤー固有の担当色とは区別する。
        bool sameLeaf = _hasIndicatorSnapshot && ReferenceEquals(_indicatorLeaf, leaf);
        if (!sameLeaf)
        {
            _reaction.ResetAll();
            _peopleColorSlots.Clear();
        }
        SetPeopleIndicators(hasPeople ? people : 0, spoken, spokenMask, sameLeaf);
        SetIndicators(_countMarks, showCountMarks ? required : 0, current, _previousCount,
            sameLeaf, countColors, _previousCountColors);
        _indicatorLeaf = leaf;
        _hasIndicatorSnapshot = true;
        _previousPeople = spoken;
        _previousSpokenMask = spokenMask;
        _previousCount = current;
        _previousCountColors = countColors;
        // 旧来の下側の回数バーは使用せず、右下の装飾はそのまま残す。
        SetIndicators(_segments, 0, 0, 0, false);
        float left = _hasVolume ? 0.25f : 0.12f;
        float right = 0.88f;
        if (_conditionText != null)
        {
            _conditionText.gameObject.SetActive(!completed);
            _conditionText.text = word;
            _conditionText.color = Color.white;
            _conditionText.fontStyle = simple ? FontStyles.Bold : FontStyles.Normal;
            _conditionText.fontSizeMin = simple ? 26f : 15f;
            _conditionText.fontSizeMax = simple ? 106f : 51f;
            _conditionText.overflowMode = simple ? TextOverflowModes.Ellipsis : TextOverflowModes.Overflow;
            SetRect(_conditionText.rectTransform, left, simple ? 0.39f : 0.17f, right, 0.76f);
        }
        if (_stateText != null)
        {
            _stateText.text = string.Join(" ・ ", detail);
            _stateText.color = speakerColor.HasValue ? Color.Lerp(speakerColor.Value, Color.white, 0.47f) : Color.white;
            _stateText.gameObject.SetActive(!completed && simple && detail.Count > 0);
            SetRect(_stateText.rectTransform, left, 0.25f, right, 0.40f);
        }
        if (_progressText != null)
        {
            var counts = new List<string>();
            // 既存の！の数を超える回数・無制限の条件は数値で正確に表示する。
            if (hasCount && !showCountMarks)
                counts.Add(Mathf.Max(0, current) + "/" + (required == 0 ? "∞" : required.ToString()) + " 回");
            if (hasPeople && (_people == null || people > _people.Length))
                counts.Add(Mathf.Min(Mathf.Max(0, spoken), people) + "/" + people + " 人");
            _progressText.text = string.Join("    ", counts);
            _progressText.gameObject.SetActive(counts.Count > 0);
            SetRect(_progressText.rectTransform, left, 0.12f, right, 0.27f);
        }
        if (_checkSlot != null)
            SetRect(_checkSlot, _hasVolume ? 0.35f : 0.31f, 0.30f,
                _hasVolume ? 0.79f : 0.69f, 0.76f);
        if (_hasVolume && !completed) RefreshVolume();
    }

    private string DescribeColor(Color color)
    {
        if (_leader == null) _leader = FindAnyObjectByType<LeaderSwitch>();
        if (_leader != null)
            for (int i = 0; i < 4; i++)
                if (_leader.TryGetColorEntry(i, out var candidate, out var word) &&
                    GimmickSpeechCondition.SameColor(candidate, color)) return word;
        return "担当色";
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

    private static void SetRect(RectTransform rect, float x0, float y0, float x1, float y1)
    {
        if (rect == null) return;
        rect.anchorMin = new Vector2(x0, y0);
        rect.anchorMax = new Vector2(x1, y1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private Color SpeakerColor(int index)
    {
        if (index < 0) return Complete;
        if (_leader == null) _leader = FindAnyObjectByType<LeaderSwitch>();
        return _leader != null && _leader.TryGetColorEntry(index, out Color color, out _)
            ? color : Complete;
    }

    private void SetPeopleIndicators(int required, int current, int mask, bool animate)
    {
        // 人数枠は発話済みの色を一度ずつ並べ、既存の枠をできるだけ動かさない。
        _peopleColorSlots.RemoveAll(index => (mask & (1 << index)) == 0);
        for (int index = 0; index < GimmickConditionNode.MaxPeople; index++)
            if ((mask & (1 << index)) != 0 && !_peopleColorSlots.Contains(index))
                _peopleColorSlots.Add(index);
        if (_people == null) return;
        int visible = Mathf.Min(Mathf.Max(0, required), _people.Length);
        for (int i = 0; i < _people.Length; i++)
        {
            Image icon = _people[i];
            if (icon == null) continue;
            bool wasVisible = icon.gameObject.activeSelf;
            bool isVisible = i < visible;
            bool isDone = i < current;
            int colorIndex = i < _peopleColorSlots.Count ? _peopleColorSlots[i] : -1;
            bool isNew = colorIndex >= 0 ? (_previousSpokenMask & (1 << colorIndex)) == 0 : i >= _previousPeople;
            if (!isVisible || !isDone) _reaction.Stop(icon.rectTransform);
            icon.gameObject.SetActive(isVisible);
            icon.color = isDone ? SpeakerColor(colorIndex) : Pending;
            if (animate && wasVisible && isVisible && isDone && isNew)
                _reaction.Play(icon.rectTransform, _reactionScale, _reactionAngle, _reactionSeconds);
        }
    }

    private void SetIndicators(Image[] icons, int required, int current, int previous, bool animate,
        uint colors = 0, uint previousColors = 0)
    {
        if (icons == null) return;
        int visible = Mathf.Min(Mathf.Max(0, required), icons.Length);
        for (int i = 0; i < icons.Length; i++)
        {
            var icon = icons[i];
            if (icon == null) continue;
            bool wasVisible = icon.gameObject.activeSelf;
            bool isVisible = i < visible;
            bool isDone = i < Mathf.Max(0, current);
            int index = GimmickNodeProgress.DecodeCountColor(colors, i);
            bool isNew = i >= Mathf.Max(0, previous) ||
                index != GimmickNodeProgress.DecodeCountColor(previousColors, i);
            if (!isVisible || !isDone) _reaction.Stop(icon.rectTransform);
            icon.gameObject.SetActive(isVisible);
            icon.color = isDone ? SpeakerColor(index) : Pending;
            if (animate && wasVisible && isVisible && isDone && isNew)
                _reaction.Play(icon.rectTransform, _reactionScale, _reactionAngle, _reactionSeconds);
        }
    }
}
