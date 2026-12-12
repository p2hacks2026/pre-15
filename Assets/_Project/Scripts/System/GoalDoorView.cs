using TMPro;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>ゴール扉の見た目を同期された状態に従って表示する。</summary>
public sealed class GoalDoorView : MonoBehaviour
{
    [SerializeField] private Animator _animator;
    [SerializeField] private AnimationClip _openClip;
    [SerializeField] private TMP_Text _label;

    private PlayableGraph _graph;
    private AnimationClipPlayable _playable;
    private ExitPoint.DoorPhase _state;
    private float _elapsed;
    private bool _isInitialized;
    public float OpenDuration => _openClip != null ? Mathf.Max(0.01f, _openClip.length) : 0.5f;

    private void Awake()
    {
        EnsureGraph();
        ResetView();
    }

    private void EnsureGraph()
    {
        if (_graph.IsValid() || _animator == null || _openClip == null) return;
        _animator.applyRootMotion = false;
        _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        _graph = PlayableGraph.Create("GoalDoor");
        _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        _playable = AnimationClipPlayable.Create(_graph, _openClip);
        _playable.SetSpeed(0);
        var output = AnimationPlayableOutput.Create(_graph, "Door_Open", _animator);
        output.SetSourcePlayable(_playable);
        _graph.Play();
    }

    private void Sample(float seconds)
    {
        EnsureGraph();
        if (!_graph.IsValid()) return;
        _playable.SetTime(Mathf.Clamp(seconds, 0f, Mathf.Max(0f, OpenDuration - 0.001f)));
        _graph.Evaluate(0f);
    }

    public void SetTrackPosition(float trackPosition)
    {
        Vector3 position = transform.localPosition;
        position.x = trackPosition;
        transform.localPosition = position;
    }

    public void ApplyState(byte state, int spoken, int participants)
    {
        if (state > (byte)ExitPoint.DoorPhase.Open) return;
        var next = (ExitPoint.DoorPhase)state;
        if (!_isInitialized || _state != next)
        {
            _isInitialized = true;
            _state = next;
            _elapsed = next == ExitPoint.DoorPhase.Open ? OpenDuration : 0f;
            Sample(_elapsed);
        }
        if (_label != null)
        {
            bool waiting = next == ExitPoint.DoorPhase.WaitingVoice;
            _label.gameObject.SetActive(waiting);
            if (waiting)
                _label.text = "全員で大声！\n" + ExitPoint.GoalWord + "！" +
                    (participants > 0 ? "\n" + spoken + " / " + participants : "");
        }
    }

    public void SetKeyword(string word)
    {
        if (_label != null) _label.text = word;
    }

    public void ResetView()
    {
        _isInitialized = false;
        ApplyState((byte)ExitPoint.DoorPhase.Closed, 0, 0);
    }

    private void LateUpdate()
    {
        if (_state == ExitPoint.DoorPhase.Opening && _elapsed < OpenDuration)
        {
            _elapsed = Mathf.Min(OpenDuration, _elapsed + Time.deltaTime);
            Sample(_elapsed);
        }
        if (_label != null && _label.gameObject.activeSelf && Camera.main != null)
            _label.transform.rotation = Camera.main.transform.rotation;
    }

    private void OnDestroy()
    {
        if (_graph.IsValid()) _graph.Destroy();
    }
}
