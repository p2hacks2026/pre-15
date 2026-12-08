using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 音再生の確認用（検証用）。起動時に試験音を生成し、キーで SoundPlayer を操作する。
/// 1=2D SE、2=3D SE（左右交互）、3=ループSEの開始/停止、4=BGM A、5=BGM B、6=BGM停止、7=SEを30回同時に鳴らす。
/// </summary>
public class AudioTestDriver : MonoBehaviour
{
    [Tooltip("3D SEを鳴らす位置の、聞き手（AudioListener）からの横の距離（m）")]
    [SerializeField, Min(1f)] private float _sideDistance = 5f;

    private const int SampleRate = 44100;

    private AudioClip _seHigh;
    private AudioClip _seLow;
    private AudioClip _loopSe;
    private AudioClip _bgmA;
    private AudioClip _bgmB;
    private SoundHandle _loopHandle;
    private bool _nextIsLeft = true;

    private void Awake()
    {
        _seHigh = CreateTone("SeHigh", 880f, 0.4f, true);
        _seLow = CreateTone("SeLow", 330f, 0.8f, true);
        _loopSe = CreateTone("LoopSe", 220f, 1f, false);
        _bgmA = CreateTone("BgmA", 110f, 2f, false);
        _bgmB = CreateTone("BgmB", 165f, 2f, false);
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            return;
        }

        SoundPlayer player = SoundPlayer.Instance;

        if (keyboard[Key.Digit1].wasPressedThisFrame)
        {
            player.PlaySe(_seHigh, 0.6f);
        }

        if (keyboard[Key.Digit2].wasPressedThisFrame)
        {
            player.PlaySeAt(_seLow, GetSidePosition(_nextIsLeft), 1f);
            _nextIsLeft = !_nextIsLeft;
        }

        if (keyboard[Key.Digit3].wasPressedThisFrame)
        {
            if (_loopHandle != null && _loopHandle.IsPlaying)
            {
                _loopHandle.Stop();
            }
            else
            {
                _loopHandle = player.PlayLoopSe(_loopSe, GetSidePosition(true), 0.6f);
            }
        }

        if (keyboard[Key.Digit4].wasPressedThisFrame)
        {
            player.PlayBgm(_bgmA, 0.4f);
        }

        if (keyboard[Key.Digit5].wasPressedThisFrame)
        {
            player.PlayBgm(_bgmB, 0.4f);
        }

        if (keyboard[Key.Digit6].wasPressedThisFrame)
        {
            player.StopBgm();
        }

        if (keyboard[Key.Digit7].wasPressedThisFrame)
        {
            for (int i = 0; i < 30; i++)
            {
                player.PlaySe(_seHigh, 0.2f);
            }
        }
    }

    /// <summary>AudioListener の左右どちらかの位置を返す（なければ原点基準）。</summary>
    private Vector3 GetSidePosition(bool isLeft)
    {
        AudioListener listener = FindFirstObjectByType<AudioListener>();
        Vector3 origin = listener != null ? listener.transform.position : Vector3.zero;
        Vector3 right = listener != null ? listener.transform.right : Vector3.right;
        float sign = isLeft ? -1f : 1f;
        return origin + right * (_sideDistance * sign);
    }

    /// <summary>正弦波の試験音を作る。decay が true なら音が減衰する。</summary>
    private static AudioClip CreateTone(string clipName, float frequency, float seconds, bool decay)
    {
        int length = Mathf.RoundToInt(SampleRate * seconds);
        var samples = new float[length];
        for (int i = 0; i < length; i++)
        {
            float t = (float)i / SampleRate;
            float envelope = decay ? 1f - (float)i / length : 1f;
            samples[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * 0.5f * envelope;
        }

        AudioClip clip = AudioClip.Create(clipName, length, 1, SampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
