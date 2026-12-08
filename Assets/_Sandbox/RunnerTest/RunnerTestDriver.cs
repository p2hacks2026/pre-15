using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 確認用。Spaceで止める/進む、1〜4でその番号のプレイヤーを先頭にする。距離と知らせをConsoleに出す。
/// </summary>
public class RunnerTestDriver : MonoBehaviour
{
    [SerializeField] private RunnerTrain _train;
    [Tooltip("距離をConsoleに出す間隔（秒）")]
    [SerializeField, Min(0.1f)] private float _logInterval = 1f;

    private bool _isStoppedByDriver;
    private float _nextLogTime;

    private static readonly Key[] NumberKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4 };

    private void OnEnable()
    {
        if (_train == null)
        {
            return;
        }

        _train.StoppedChanged += HandleStoppedChanged;
        _train.OrderChanged += HandleOrderChanged;
    }

    private void OnDisable()
    {
        if (_train == null)
        {
            return;
        }

        _train.StoppedChanged -= HandleStoppedChanged;
        _train.OrderChanged -= HandleOrderChanged;
    }

    private void Update()
    {
        if (_train == null)
        {
            return;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.spaceKey.wasPressedThisFrame)
            {
                ToggleStop();
            }

            for (int i = 0; i < NumberKeys.Length; i++)
            {
                if (keyboard[NumberKeys[i]].wasPressedThisFrame && i < _train.Members.Count)
                {
                    _train.MoveToFront(_train.Members[i]);
                }
            }
        }

        if (Time.time >= _nextLogTime)
        {
            _nextLogTime = Time.time + _logInterval;
            Debug.Log("[列] 進んだ距離 " + _train.DistanceTravelled.ToString("F1") + "m / 止まっている: " + _train.IsStopped);
        }
    }

    private void ToggleStop()
    {
        _isStoppedByDriver = !_isStoppedByDriver;

        if (_isStoppedByDriver)
        {
            _train.Stop(this);
        }
        else
        {
            _train.Resume(this);
        }
    }

    private void HandleStoppedChanged(bool isStopped)
    {
        Debug.Log("[列] " + (isStopped ? "止まりました" : "進み直しました"));
    }

    private void HandleOrderChanged()
    {
        string names = "";
        foreach (RunnerMember member in _train.Order)
        {
            names += member.name + " ";
        }

        Debug.Log("[列] 並び順（先頭から）: " + names);
    }
}
