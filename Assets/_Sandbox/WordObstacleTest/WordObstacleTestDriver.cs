using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 確認用。F1〜F4で「話した人」を切り替え、Spaceで止まっている障害物の言葉を言ったことにする。
/// 先頭の交代は LeaderSwitchTestDriver（キー1〜4）で行う。
/// </summary>
public class WordObstacleTestDriver : MonoBehaviour
{
    [SerializeField] private RunnerTrain _train;
    [Tooltip("F1〜F4を押すまでは、今の先頭が話したことにする")]
    [SerializeField] private LeaderSwitch _leaderSwitch;
    [SerializeField] private WordObstacle[] _obstacles;
    [Tooltip("Spaceで言う言葉を変えたいときだけ入れる。空なら止まっている障害物の言葉")]
    [SerializeField] private string _overrideWord = "";

    private static readonly Key[] FunctionKeys = { Key.F1, Key.F2, Key.F3, Key.F4 };

    private RunnerMember _speaker;

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || _train == null || _leaderSwitch == null)
        {
            return;
        }

        for (int i = 0; i < FunctionKeys.Length && i < _train.Members.Count; i++)
        {
            if (keyboard[FunctionKeys[i]].wasPressedThisFrame)
            {
                _speaker = _train.Members[i];
                foreach (WordObstacle obstacle in _obstacles)
                {
                    obstacle.SetLocalSpeaker(_speaker);
                }

                Debug.Log("[障害物確認] 話す人: " + _speaker.name);
            }
        }

        if (!keyboard[Key.Space].wasPressedThisFrame)
        {
            return;
        }

        foreach (WordObstacle obstacle in _obstacles)
        {
            if (!obstacle.IsWaiting)
            {
                continue;
            }

            string word = string.IsNullOrEmpty(_overrideWord) ? obstacle.Word : _overrideWord;
            RunnerMember speaker = _speaker != null ? _speaker : _leaderSwitch.Leader;
            obstacle.TryOpen(word, speaker);
        }
    }
}
