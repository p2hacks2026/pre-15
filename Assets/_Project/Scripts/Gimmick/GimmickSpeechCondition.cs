using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>1回の発話を言葉・担当者・声量・列の位置で絞り込む。</summary>
[Serializable]
public class GimmickSpeechCondition : GimmickConditionNode
{
    public enum SpeakerMode { Any, Color, CallWord, Role, ExceptRole }
    public enum PositionMode { Any, Leader, NonLeader }

    [SerializeField] private string _word = "";
    [SerializeField] private SpeakerMode _speakerMode;
    [SerializeField] private Color _requiredColor = new Color(0.9f, 0.2f, 0.2f);
    [Tooltip("呼びかけ語・プレイヤーの仮名、または役割のキー")]
    [SerializeField] private string _speakerKey = "";
    [SerializeField] private VolumeRequirement _volume;
    [SerializeField] private PositionMode _position;

    public string Word => _word ?? "";
    public SpeakerMode Speaker => _speakerMode;
    public Color RequiredColor => _requiredColor;
    public string SpeakerKey => _speakerKey ?? "";
    public VolumeRequirement Volume => _volume;
    public PositionMode Position => _position;

    public void ConfigureSpeech(string word, SpeakerMode speaker, Color color, string speakerKey,
        VolumeRequirement volume, PositionMode position)
    {
        _word = word ?? "";
        _speakerMode = speaker;
        _requiredColor = color;
        _speakerKey = speakerKey ?? "";
        _volume = volume;
        _position = position;
    }

    public void SetWord(string word) => _word = word ?? "";
    public void SetRequiredColor(Color color) => _requiredColor = color;

    public static bool SameColor(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.01f && Mathf.Abs(a.g - b.g) < 0.01f && Mathf.Abs(a.b - b.b) < 0.01f;

    internal const string VolumeMismatchReason = "声量が条件を満たしません";

    internal bool MatchesSpeakerAndWord(in GimmickContext context, GimmickEvaluationContext shared, out string reason)
    {
        reason = null;
        if (context.Speaker == null)
        {
            reason = "話者が不明です";
            return false;
        }
        if (GimmickText.Normalize(Word).Length > 0 &&
            GimmickText.Normalize(context.Text) != GimmickText.Normalize(Word))
        {
            reason = "言葉が違います";
            return false;
        }

        RunnerIdentity identity = context.LeaderSwitch != null ? context.LeaderSwitch.GetIdentity(context.Speaker) : null;
        if (_speakerMode == SpeakerMode.Color && (identity == null || !SameColor(identity.Color, _requiredColor)))
        {
            reason = "担当色が違います";
            return false;
        }
        if (_speakerMode == SpeakerMode.CallWord && (identity == null ||
            (GimmickText.Normalize(identity.CallWord) != GimmickText.Normalize(SpeakerKey) &&
             GimmickText.Normalize(identity.PlayerName) != GimmickText.Normalize(SpeakerKey))))
        {
            reason = "担当者が違います";
            return false;
        }
        if (_speakerMode == SpeakerMode.Role || _speakerMode == SpeakerMode.ExceptRole)
        {
            if (shared == null || !shared.IsRoleReady(SpeakerKey) ||
                (_speakerMode == SpeakerMode.Role ? !shared.HasRole(SpeakerKey, context.Speaker) :
                    shared.HasRole(SpeakerKey, context.Speaker)))
            {
                reason = "担当する役割が違います";
                return false;
            }
        }

        RunnerMember leader = context.LeaderSwitch != null ? context.LeaderSwitch.Leader : null;
        if (_position != PositionMode.Any && (leader == null ||
            (_position == PositionMode.Leader ? leader != context.Speaker : leader == context.Speaker)))
        {
            reason = "列の位置が違います";
            return false;
        }

        return true;
    }

    public override bool Matches(in GimmickContext context, GimmickEvaluationContext shared, out string reason)
    {
        if (!MatchesSpeakerAndWord(context, shared, out reason)) return false;
        float percent = context.Passion * 100f;
        bool isLoud = percent >= context.LoudThresholdPercent;
        if ((_volume == VolumeRequirement.Loud && !isLoud) || (_volume == VolumeRequirement.Normal && isLoud))
        {
            reason = VolumeMismatchReason;
            return false;
        }
        return true;
    }

    public override void CollectRecognitionWords(List<string> words)
    {
        if (GimmickText.Normalize(Word).Length > 0) words.Add(Word);
    }

    public override bool Validate(out string error)
    {
        if (!base.Validate(out error)) return false;
        if (!Enum.IsDefined(typeof(SpeakerMode), _speakerMode) ||
            !Enum.IsDefined(typeof(PositionMode), _position) ||
            !Enum.IsDefined(typeof(VolumeRequirement), _volume))
        {
            error = "発話条件の種類が不正です";
            return false;
        }
        if ((_speakerMode == SpeakerMode.CallWord || _speakerMode == SpeakerMode.Role ||
             _speakerMode == SpeakerMode.ExceptRole) && string.IsNullOrWhiteSpace(SpeakerKey))
        {
            error = "担当者の指定が空です";
            return false;
        }
        return true;
    }
}
