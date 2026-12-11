using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 化け物の接近に応じた危機演出（ビュー）。捕獲までの猶予を読み、画面端の赤みと音を段階的に変える。
/// 追跡や捕獲の判定はしない。点滅・画面揺れは使わない（拍動は濃淡のみ）。
/// </summary>
public class ChaserCrisisView : MonoBehaviour
{
    private const float MaxPulseRate = 2.5f;

    [Header("参照")]
    [Tooltip("猶予を読む化け物（空ならシーンから探す）")]
    [SerializeField] private ChaserMonster _monster;
    [Tooltip("ゲームの状態を読む（空ならシーンから探す）")]
    [SerializeField] private GameFlow _gameFlow;

    [Header("段階の閾値（捕獲までの猶予が、この秒数以下で入る）")]
    [SerializeField, Min(0f)] private float _noticeTime = 18f;
    [SerializeField, Min(0f)] private float _alertTime = 10f;
    [SerializeField, Min(0f)] private float _dangerTime = 5f;

    [Header("強度")]
    [Tooltip("赤の濃さの最大")]
    [SerializeField, Range(0f, 1f)] private float _edgeStrength = 0.7f;
    [Tooltip("危険時の拍動の回数（回/秒）。点滅を避けるため上限あり")]
    [SerializeField, Range(0.2f, MaxPulseRate)] private float _pulseRate = 1.2f;
    [Tooltip("強まる・解除されるときの追従の速さ")]
    [SerializeField, Min(0.1f)] private float _fadeSpeed = 3f;
    [SerializeField] private Color _edgeColor = new Color(0.75f, 0.12f, 0.12f, 1f);

    [Header("音（空なら鳴らさない）")]
    [Tooltip("警戒以上で鳴らすループの接近音")]
    [SerializeField] private AudioClip _approachClip;
    [Tooltip("危険で拍動に合わせて鳴らす心拍音")]
    [SerializeField] private AudioClip _heartbeatClip;
    [SerializeField, Range(0f, 1f)] private float _volume = 0.6f;

    private Image _leftEdge;
    private Image _fullEdge;
    private float _level;           // 0〜3 のなめらかな段階
    private float _pulsePhase;
    private int _lastBeat = -1;
    private SoundHandle _approachHandle;
    private bool _warned;

    private void Awake()
    {
        _leftEdge = CreateEdge("LeftEdge", true);
        _fullEdge = CreateEdge("FullEdge", false);
        ApplyAlpha(0f, 0f);
    }

    private void OnDisable()
    {
        Clear();
    }

    private void Update()
    {
        if (!FindReferences())
        {
            return;
        }

        float target = IsActive() ? TargetLevel(_monster.RemainingArrivalTime) : 0f;
        // 終了・捕獲・開始前は即解除。それ以外はなめらかに追従する。
        _level = IsActive()
            ? Mathf.MoveTowards(_level, target, _fadeSpeed * Time.deltaTime)
            : 0f;

        float left = Mathf.Clamp01(_level);          // 注意以上
        float full = Mathf.Clamp01(_level - 1f);     // 警戒以上
        float danger = Mathf.Clamp01(_level - 2f);   // 危険

        float pulse = 1f;
        if (danger > 0f)
        {
            _pulsePhase += Time.deltaTime * Mathf.Min(_pulseRate, MaxPulseRate);
            pulse = Mathf.Lerp(1f, PulseShape(_pulsePhase % 1f), danger);
            PlayHeartbeat(Mathf.FloorToInt(_pulsePhase), danger);
        }
        else
        {
            _lastBeat = -1;
        }

        ApplyAlpha(left * (1f - full * 0.6f), full * pulse);
        UpdateApproachSound(full);
    }

    /// <summary>猶予を 0〜3 の目標段階にする。</summary>
    private float TargetLevel(float remaining)
    {
        if (remaining <= _dangerTime) return 3f;
        if (remaining <= _alertTime) return 2f;
        if (remaining <= _noticeTime) return 1f;
        return 0f;
    }

    private bool IsActive()
    {
        if (_gameFlow == null || _monster == null) return false;
        return _gameFlow.CurrentState == GameState.Playing && !_monster.HasCaught;
    }

    /// <summary>拍動の濃淡（0.5〜1）。ドクンの後に小さく戻る。</summary>
    private static float PulseShape(float phase)
    {
        float a = Mathf.Exp(-phase * 9f);
        float b = Mathf.Exp(-Mathf.Abs(phase - 0.25f) * 9f) * 0.6f;
        return 0.5f + 0.5f * Mathf.Max(a, b);
    }

    private void PlayHeartbeat(int beat, float danger)
    {
        if (beat == _lastBeat) return;
        _lastBeat = beat;
        if (_heartbeatClip != null && SoundPlayer.Instance != null)
        {
            SoundPlayer.Instance.PlaySe(_heartbeatClip, _volume * danger);
        }
    }

    private void UpdateApproachSound(float full)
    {
        bool want = full > 0.05f && _approachClip != null && SoundPlayer.Instance != null;
        bool playing = _approachHandle != null && _approachHandle.IsPlaying;
        if (want && !playing)
        {
            _approachHandle = SoundPlayer.Instance.PlayLoopSe(_approachClip, null, _volume * full);
        }
        else if (!want && playing)
        {
            _approachHandle.Stop();
            _approachHandle = null;
        }
    }

    private void Clear()
    {
        _level = 0f;
        _pulsePhase = 0f;
        _lastBeat = -1;
        if (_approachHandle != null)
        {
            _approachHandle.Stop();
            _approachHandle = null;
        }

        if (_leftEdge != null && _fullEdge != null) ApplyAlpha(0f, 0f);
    }

    private bool FindReferences()
    {
        if (_monster == null) _monster = FindAnyObjectByType<ChaserMonster>();
        if (_gameFlow == null) _gameFlow = FindAnyObjectByType<GameFlow>();
        if (_monster != null && _gameFlow != null) return true;

        if (!_warned)
        {
            _warned = true;
            Debug.LogWarning("[危機演出] ChaserMonster または GameFlow がシーンにありません。", this);
        }

        return false;
    }

    private void ApplyAlpha(float left, float full)
    {
        SetAlpha(_leftEdge, left * _edgeStrength);
        SetAlpha(_fullEdge, full * _edgeStrength);
    }

    private void SetAlpha(Image image, float alpha)
    {
        Color c = _edgeColor;
        c.a = Mathf.Clamp01(alpha);
        image.color = c;
        image.enabled = c.a > 0.001f;
    }

    private Image CreateEdge(string objectName, bool leftOnly)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(transform, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = leftOnly ? new Vector2(0.3f, 1f) : Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var image = go.GetComponent<Image>();
        image.sprite = CreateGradientSprite(leftOnly);
        image.raycastTarget = false;
        return image;
    }

    /// <summary>白の濃淡だけのテクスチャ。色は Image.color で掛ける。</summary>
    private static Sprite CreateGradientSprite(bool leftOnly)
    {
        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size;
                float v = (y + 0.5f) / size;
                float a;
                if (leftOnly)
                {
                    a = 1f - u;  // 左ほど濃い
                }
                else
                {
                    float dx = (u - 0.5f) * 2f;
                    float dy = (v - 0.5f) * 2f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.414f;
                    a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, d));  // 縁ほど濃い
                }

                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }

        tex.Apply();
        var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
