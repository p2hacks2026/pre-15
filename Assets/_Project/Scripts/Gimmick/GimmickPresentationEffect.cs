using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>状態ごとの演出をInspectorで設定する。条件判定や突破処理を行わない。</summary>
public sealed class GimmickPresentationEffect : GimmickEffect
{
    [Serializable]
    private sealed class Cue
    {
        [SerializeField] private Animator _animator;
        [SerializeField] private string _trigger;
        [SerializeField] private GameObject _effectPrefab;
        [SerializeField] private Transform _effectTarget;
        [SerializeField] private AudioClip _soundClip;
        [SerializeField, Range(0f, 1f)] private float _volume = 1f;
        [SerializeField] private bool _isSpatial;
        [SerializeField] private bool _isLoopSound;

        public Animator Animator => _animator;
        public string Trigger => _trigger;
        public GameObject EffectPrefab => _effectPrefab;
        public Transform EffectTarget => _effectTarget;
        public AudioClip SoundClip => _soundClip;
        public float Volume => _volume;
        public bool IsSpatial => _isSpatial;
        public bool IsLoopSound => _isLoopSound;
    }

    [Header("状態別の演出（空欄は再生しない）")]
    [SerializeField] private Cue _onWaiting = new Cue();
    [SerializeField] private Cue _onProgressChanged = new Cue();
    [SerializeField] private Cue _onConditionCompleted = new Cue();
    [Tooltip("成立演出の条件番号。-1はすべての条件を対象とする")]
    [SerializeField, Min(-1)] private int _conditionNodeId = -1;
    [SerializeField] private Cue _onResolved = new Cue();
    [SerializeField] private Cue _onReset = new Cue();

    private readonly List<GameObject> _instances = new();
    private readonly List<SoundHandle> _sounds = new();
    private SoundHandle _loop;
    private bool _hasPlayed;
    private bool _isResolved;

    public override void OnWaiting()
    {
        if (!_isResolved) PlayCue(_onWaiting);
    }

    public override void OnProgressChanged()
    {
        if (!_isResolved) PlayCue(_onProgressChanged);
    }

    public override void OnConditionCompleted(int nodeId)
    {
        if (!_isResolved && (_conditionNodeId < 0 || _conditionNodeId == nodeId))
        {
            PlayCue(_onConditionCompleted);
            if (_onConditionCompleted?.SoundClip == null && GetComponentInParent<GoalDoorView>() == null)
                GameAudioDirector.Current?.PlayCue(GameAudioDirector.AudioCue.GimmickCondition);
        }
    }

    public override void Play()
    {
        if (_isResolved) return;
        _isResolved = true;
        // 待機音だけを止め、直前の成立音・粒子は自然に完了させる。
        _loop?.Stop();
        _loop = null;
        PlayCue(_onResolved);
        if (_onResolved?.SoundClip == null && GetComponentInParent<GoalDoorView>() == null)
            GameAudioDirector.Current?.PlayCue(GameAudioDirector.AudioCue.GimmickComplete);
    }

    public override void ResetEffect()
    {
        bool hadActivity = _hasPlayed || _isResolved;
        StopActiveEffects();
        _isResolved = false;
        _hasPlayed = false;

        // 本コンポーネントが参照するAnimatorだけを初期状態にする。
        var animators = new HashSet<Animator>();
        foreach (Cue cue in new[] { _onWaiting, _onProgressChanged, _onConditionCompleted, _onResolved, _onReset })
        {
            if (cue?.Animator != null && animators.Add(cue.Animator) && cue.Animator.isActiveAndEnabled)
            {
                cue.Animator.Rebind();
                cue.Animator.Update(0f);
            }
        }
        // 接続直後など未使用のギミックでは初期化の音や粒子を鳴らさない。
        if (hadActivity) PlayCue(_onReset, false);
    }

    private void PlayCue(Cue cue, bool allowLoop = true)
    {
        if (cue == null || !isActiveAndEnabled) return;
        _instances.RemoveAll(instance => instance == null);
        _sounds.RemoveAll(sound => sound == null || !sound.IsPlaying);
        if (cue.Animator != null && !string.IsNullOrEmpty(cue.Trigger))
        {
            // 設定違いでもゲーム進行を止めない。
            foreach (AnimatorControllerParameter parameter in cue.Animator.parameters)
            {
                if (parameter.type != AnimatorControllerParameterType.Trigger || parameter.name != cue.Trigger) continue;
                EffectPlayer.PlayAnimation(cue.Animator, cue.Trigger);
                break;
            }
        }

        Transform target = cue.EffectTarget != null ? cue.EffectTarget : transform;
        if (cue.EffectPrefab != null)
        {
            GameObject instance = EffectPlayer.Play(cue.EffectPrefab, target);
            if (instance != null) _instances.Add(instance);
        }
        if (cue.SoundClip != null)
        {
            Vector3? position = cue.IsSpatial ? target.position : (Vector3?)null;
            if (cue.IsLoopSound && allowLoop)
            {
                _loop?.Stop();
                _loop = SoundPlayer.Instance.PlayLoopSe(cue.SoundClip, position, cue.Volume);
            }
            else
            {
                _sounds.Add(SoundPlayer.Instance.PlayTrackedSe(cue.SoundClip, position, cue.Volume));
            }
        }
        _hasPlayed = true;
    }

    private void StopActiveEffects()
    {
        _loop?.Stop();
        _loop = null;
        foreach (SoundHandle sound in _sounds) sound?.Stop();
        _sounds.Clear();
        foreach (GameObject instance in _instances)
        {
            if (instance == null) continue;
            instance.SetActive(false);
            Destroy(instance);
        }
        _instances.Clear();
    }

    private void OnDisable() => StopActiveEffects();
}
