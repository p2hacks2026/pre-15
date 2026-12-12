using Pre15.Vfx;
using TMPro;
using UnityEngine;

/// <summary>
/// 扉の突破演出と見た目。言葉を担当色で表示し、突破したら扉を上へ動かして当たり判定を切る。
/// 言葉は WordCondition、色は ColorCondition があれば取得する（なければ空・白）。
/// VolumeCondition があれば声量の条件も文字に出し、判定のたびに「いま○%」を色つきで出す。
/// 回数条件などの進捗付き条件があれば、「現在 n/必要回数」を全端末で出す。
/// </summary>
public class DoorGimmickEffect : GimmickEffect
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    [Header("設定")]
    [Tooltip("開いたとき、扉が上がる高さ（m）")]
    [SerializeField, Min(0f)] private float _openHeight = 3f;
    [Tooltip("開く動きの時間（秒）")]
    [SerializeField, Min(0f)] private float _openSeconds = 0.5f;

    [Header("参照")]
    [Tooltip("言葉を出す文字（3D）")]
    [SerializeField] private TMP_Text _label;
    [Tooltip("扉の見た目。空なら自分のレンダラー")]
    [SerializeField] private Renderer _doorRenderer;
    [Tooltip("上へ動かす扉。空なら自分のTransform")]
    [SerializeField] private Transform _door;
    [Tooltip("設定すると扉の移動の代わりにレーザーを切り替える")]
    [SerializeField] private SciFiLaserEffect _laser;

    private float _elapsed;
    private float _startY;
    private Collider[] _colliders;
    private bool[] _initialColliderStates;
    private VolumeCondition _volume;
    private string _baseText = "";
    private string _volumeText = "";
    private Color _volumeColor = Color.white;
    private Color _baseColor = Color.white;
    private GimmickProgressCondition _progress;
    private Gimmick _gimmick;
    private bool _isOpened;
    private bool _usesScreenLabel;

    private void Awake()
    {
        if (_door == null) _door = transform;
        if (_doorRenderer == null) _doorRenderer = GetComponent<Renderer>();

        _startY = _door.localPosition.y;
        _colliders = GetComponentsInChildren<Collider>(true);
        _initialColliderStates = new bool[_colliders.Length];
        for (int i = 0; i < _colliders.Length; i++) _initialColliderStates[i] = _colliders[i].enabled;
        if (_laser != null) _laser.SetDanger();
        _gimmick = GetComponent<Gimmick>();
        // 生成先のステージを優先し、別の検証シーンの設定に依存しない。
        var stage = GetComponentInParent<StageGenerator>();
        if (stage == null) stage = FindAnyObjectByType<StageGenerator>();
        var network = FindAnyObjectByType<RunnerNetworkSync>();
        var sequence = GetComponent<GimmickSequenceView>();
        if (stage != null && stage.UsesSectionLayout &&
            stage.gameObject.scene == gameObject.scene &&
            (_label != null || sequence != null))
        {
            if (sequence == null) sequence = gameObject.AddComponent<GimmickSequenceView>();
            _usesScreenLabel = sequence.ConfigureScreenLabel(_label, stage, network);
        }
        if (_gimmick != null && _gimmick.HasConditionTree &&
            (GimmickSequenceView.ContainsRole(_gimmick.GetConditionNodes()) ||
             GimmickSequenceView.ContainsDecay(_gimmick.GetConditionNodes()) ||
             GimmickSequenceView.ContainsTiming(_gimmick.GetConditionNodes()) ||
             GimmickSequenceView.ContainsParallel(_gimmick.GetConditionNodes()) ||
             GimmickSequenceView.ContainsSimultaneous(_gimmick.GetConditionNodes())))
            GimmickSequenceView.ConfigureRoleLabel(_label);
        ApplyLook();
        if (_gimmick != null && _gimmick.HasConditionTree)
        {
            _gimmick.ProgressChanged += RefreshLabel;
            _gimmick.SpeechEvaluated += OnTreeSpeechEvaluated;
            enabled = false;
            return;
        }
        _volume = GetComponent<VolumeCondition>();
        if (_volume != null) _volume.Judged += OnVolumeJudged;
        _progress = GetComponent<GimmickProgressCondition>();
        if (_progress != null)
        {
            _progress.ProgressChanged += RefreshLabel;
            RefreshLabel();
        }

        enabled = false;
    }

    private void OnDestroy()
    {
        if (_gimmick != null)
        {
            _gimmick.ProgressChanged -= RefreshLabel;
            _gimmick.SpeechEvaluated -= OnTreeSpeechEvaluated;
        }
        if (_volume != null) _volume.Judged -= OnVolumeJudged;
        if (_progress != null) _progress.ProgressChanged -= RefreshLabel;
    }

    // 言葉・条件・進捗・声量の判定結果を並べて文字に出す。
    private void RefreshLabel()
    {
        if (_label == null) return;
        string text = _gimmick != null && _gimmick.HasConditionTree ? DescribeTree() : _baseText;
        if (_progress != null)
        {
            int current = _isOpened ? _progress.Required : _progress.Current;
            string count = (_usesScreenLabel ? "" : "現在 ") + current + "/" + _progress.Required;
            text = text.Length > 0 ? text + "\n" + count : count;
        }

        if (_volumeText.Length > 0) text += "\n" + _volumeText;
        _label.text = text;
        _label.color = _volumeText.Length > 0 ? _volumeColor : _baseColor;
    }

    // 声量条件の判定結果を、扉の文字に出す(判定する端末だけ)。
    private void OnVolumeJudged(float percent, VolumeJudge judge)
    {
        if (_usesScreenLabel) return;
        _volumeText = "いま " + percent.ToString("F0") + "%(境目 " +
            (_volume.LastThresholdPercent ?? 0f).ToString("F0") + "%)";
        _volumeColor = judge == VolumeJudge.Ok ? new Color(0.3f, 0.9f, 0.4f)
            : judge == VolumeJudge.TooLoud ? new Color(1f, 0.35f, 0.3f)
            : new Color(1f, 0.8f, 0.2f);
        RefreshLabel();
    }

    private void OnTreeSpeechEvaluated(GimmickContext context, bool accepted)
    {
        if (_usesScreenLabel) return;
        var speech = _gimmick.LastEvaluatedVolumeCondition;
        if (speech == null) return;
        bool isTooLoud = speech.Volume == VolumeRequirement.Normal &&
            context.Passion * 100f >= context.LoudThresholdPercent;
        _volumeText = "いま " + (context.Passion * 100f).ToString("F0") + "%(境目 " +
            context.LoudThresholdPercent.ToString("F0") + "%)";
        _volumeColor = accepted ? new Color(0.3f, 0.9f, 0.4f)
            : isTooLoud ? new Color(1f, 0.35f, 0.3f) : new Color(1f, 0.8f, 0.2f);
        RefreshLabel();
    }

    private string DescribeTree()
    {
        var nodes = _gimmick.GetConditionNodes();
        if (GimmickSequenceView.ContainsOr(nodes) || GimmickSequenceView.ContainsRole(nodes) ||
            GimmickSequenceView.ContainsDecay(nodes) || GimmickSequenceView.ContainsTiming(nodes) ||
            GimmickSequenceView.ContainsParallel(nodes) || GimmickSequenceView.ContainsSimultaneous(nodes)) return GimmickSequenceView.DescribeOrTree(_gimmick);
        var progress = _gimmick.GetNodeProgress();
        var lines = new System.Collections.Generic.List<string>();
        for (int i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is GimmickSpeechCondition speech)
            {
                string text = speech.Word.Length > 0 ? speech.Word : "";
                if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.CallWord)
                    text += " " + speech.SpeakerKey;
                else if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Role ||
                    speech.Speaker == GimmickSpeechCondition.SpeakerMode.ExceptRole)
                    text += " " + speech.SpeakerKey + (speech.Speaker == GimmickSpeechCondition.SpeakerMode.ExceptRole ? "以外" : "");
                if (speech.Position != GimmickSpeechCondition.PositionMode.Any)
                    text += speech.Position == GimmickSpeechCondition.PositionMode.Leader ? " 先頭" : " 先頭以外";
                if (speech.Volume != VolumeRequirement.Any)
                    text += (text.Length > 0 ? (nodes.Count == 1 ? "\n" : " ") : "") + DescribeVolume(speech.Volume);
                if (text.Length == 0) text = "発話";
                if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color && nodes.Count > 1)
                    text = "<color=#" + ColorUtility.ToHtmlStringRGB(speech.RequiredColor) + ">" + text + "</color>";
                if (node.RequiredCount == 0 || node.RequiredCount > 1 || nodes.Count > 1)
                {
                    int current = i < progress.Count ? progress[i].Current : 0;
                    if (_isOpened && node.RequiredCount > 0) current = node.RequiredCount;
                    text += (nodes.Count == 1 ? (_usesScreenLabel ? "\n" : "\n現在 ") : " ") + current + "/" +
                        (node.RequiredCount == 0 ? "∞" : node.RequiredCount.ToString());
                }
                if (node.HasPeopleCondition)
                    text += (nodes.Count == 1 ? "\n" : " ") + DescribePeople(node, i < progress.Count ? progress[i] : default);
                lines.Add(text);
            }
            else if (node.RequiredCount != 1 || node.HasPeopleCondition)
            {
                string group = "グループ";
                if (node.RequiredCount != 1)
                {
                    int current = i < progress.Count ? progress[i].Current : 0;
                    if (_isOpened && node.RequiredCount > 0) current = node.RequiredCount;
                    group += " " + current + "/" + (node.RequiredCount == 0 ? "∞" : node.RequiredCount.ToString());
                }
                if (node.HasPeopleCondition)
                    group += " " + DescribePeople(node, i < progress.Count ? progress[i] : default);
                lines.Add(group);
            }
        }
        return string.Join("\n", lines);
    }

    // 発話済みの人数/必要人数。全員のときは判定時の参加人数が必要人数になる。
    private string DescribePeople(GimmickConditionNode node, GimmickNodeProgress progress)
    {
        int required = node.RequiredPeople(_gimmick.ParticipantCount);
        int spoken = _isOpened ? required : Mathf.Min(progress.SpeakerCount, required);
        return (node.PeopleMode == PeopleRequirement.All ? "全員 " : "") +
            (_usesScreenLabel ? "" : "発話済み ") + spoken + "/" + required + "人";
    }

    private static string DescribeVolume(VolumeCondition volume) => DescribeVolume(volume.Requirement);

    private static string DescribeVolume(VolumeRequirement requirement)
    {
        switch (requirement)
        {
            case VolumeRequirement.Loud: return "大声のみ";
            case VolumeRequirement.Normal: return "普通の声のみ";
            default: return "声量 問わず";
        }
    }

    private void Update()
    {
        _elapsed += Time.deltaTime;
        float t = _openSeconds <= 0f ? 1f : Mathf.Clamp01(_elapsed / _openSeconds);
        Vector3 position = _door.localPosition;
        position.y = _startY + _openHeight * Mathf.SmoothStep(0f, 1f, t);
        _door.localPosition = position;

        if (t >= 1f)
        {
            enabled = false;
        }
    }

    public override void Play()
    {
        foreach (Collider collider in _colliders)
        {
            if (collider != null) collider.enabled = false;
        }

        _elapsed = 0f;
        _isOpened = true;
        RefreshLabel();
        // ホスト・ゲスト共通の突破通知から切り替える。レーザー装置は動かさない。
        if (_laser != null)
        {
            _laser.SetSafe();
            enabled = false;
        }
        else enabled = true;
    }

    public override void ResetEffect()
    {
        if (_door == null || _colliders == null) return;
        if (_laser == null)
        {
            Vector3 position = _door.localPosition;
            position.y = _startY;
            _door.localPosition = position;
        }
        for (int i = 0; i < _colliders.Length; i++)
        {
            if (_colliders[i] != null) _colliders[i].enabled = _initialColliderStates[i];
        }

        _elapsed = 0f;
        enabled = false;
        _isOpened = false;
        _volumeText = "";
        if (_laser != null) _laser.SetDanger();
        ApplyLook();
    }

    private void ApplyLook()
    {
        if (_gimmick != null && _gimmick.HasConditionTree)
        {
            _baseColor = Color.white;
            var nodes = _gimmick.GetConditionNodes();
            if (nodes.Count == 1 && nodes[0] is GimmickSpeechCondition speech &&
                speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color)
                _baseColor = speech.RequiredColor;
            RefreshLabel();
            ApplyDoorColor(_baseColor);
            return;
        }
        WordCondition wordCondition = GetComponent<WordCondition>();
        ColorCondition colorCondition = GetComponent<ColorCondition>();
        VolumeCondition volumeCondition = GetComponent<VolumeCondition>();
        _baseText = wordCondition != null ? wordCondition.Word : "";
        if (volumeCondition != null)
        {
            string volumeText = DescribeVolume(volumeCondition);
            _baseText = _baseText.Length > 0 ? _baseText + "\n" + volumeText : volumeText;
        }

        Color color = colorCondition != null ? colorCondition.RequiredColor : Color.white;

        _baseColor = color;
        RefreshLabel();

        ApplyDoorColor(color);
    }

    private void ApplyDoorColor(Color color)
    {
        if (_laser == null && _doorRenderer != null)
        {
            var block = new MaterialPropertyBlock();
            _doorRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, color);
            block.SetColor(ColorId, color);
            _doorRenderer.SetPropertyBlock(block);
        }
    }
}
