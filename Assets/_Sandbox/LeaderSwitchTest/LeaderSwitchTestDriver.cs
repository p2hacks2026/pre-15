using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 確認用。キー1〜4でその番号の色の呼び方を呼んだことにする。先頭が替わったか・無視されたかをConsoleに出す。
/// </summary>
public class LeaderSwitchTestDriver : MonoBehaviour
{
    [SerializeField] private LeaderSwitch _leaderSwitch;
    [SerializeField] private RunnerTrain _train;

    private static readonly Key[] NumberKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4 };

    private void OnEnable()
    {
        if (_leaderSwitch != null)
        {
            _leaderSwitch.LeaderChanged += HandleLeaderChanged;
        }
    }

    private void OnDisable()
    {
        if (_leaderSwitch != null)
        {
            _leaderSwitch.LeaderChanged -= HandleLeaderChanged;
        }
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || _leaderSwitch == null || _train == null)
        {
            return;
        }

        for (int i = 0; i < NumberKeys.Length; i++)
        {
            if (!keyboard[NumberKeys[i]].wasPressedThisFrame || i >= _train.Members.Count)
            {
                continue;
            }

            RunnerIdentity identity = _leaderSwitch.GetIdentity(_train.Members[i]);
            if (identity == null)
            {
                continue;
            }

            bool isSwitched = _leaderSwitch.TrySwitchTo(identity.CallWord);
            if (!isSwitched)
            {
                Debug.Log("[先頭交代] 「" + identity.CallWord + "」: 既に先頭のため何もしません");
            }
        }
    }

    private void HandleLeaderChanged(RunnerMember leader)
    {
        RunnerIdentity identity = _leaderSwitch.GetIdentity(leader);
        Debug.Log("[先頭交代] 先頭: " + identity.PlayerName + "(" + identity.CallWord + ")");
    }
}
