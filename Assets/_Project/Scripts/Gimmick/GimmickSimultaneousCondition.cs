using System;
using UnityEngine;

/// <summary>異なる話者の有効な発話が、最初の発話から指定時間内に揃う条件。</summary>
[Serializable]
public sealed class GimmickSimultaneousCondition : GimmickSpeechCondition
{
    [SerializeField, Min(0.01f)] private float _windowSeconds = 1f;

    public float WindowSeconds => _windowSeconds;
    public override int RequiredCount => 1;

    public void ConfigureSimultaneous(float windowSeconds) => _windowSeconds = windowSeconds;

    public override bool IsGoalComplete(GimmickConditionRuntime runtime) =>
        runtime.SpeakerCount >= RequiredPeople(runtime.ParticipantCount);

    public override bool Validate(out string error)
    {
        if (!base.Validate(out error)) return false;
        if (float.IsNaN(_windowSeconds) || float.IsInfinity(_windowSeconds) || _windowSeconds <= 0f)
        {
            error = "同時発話の許容時間差は正の有限値にしてください";
            return false;
        }
        return true;
    }
}
