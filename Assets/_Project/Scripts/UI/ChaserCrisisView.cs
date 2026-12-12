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
    [Tooltip("最低の色（アルファ含む）。左の縁は常にこの色。全縁も警戒の入りはこの色")]
    [SerializeField] private Color _minColor = new Color(0.75f, 0.12f, 0.12f, 0.35f);
    [Tooltip("最大の色（アルファ含む）。全縁は危険に向けてこの色へ変わり、拍動はこの色で行う")]
    [SerializeField] private Color _maxColor = new Color(0.85f, 0.08f, 0.08f, 0.8f);
    [Tooltip("危険時の拍動の回数（回/秒）。点滅を避けるため上限あり")]
    [SerializeField, Range(0.2f, MaxPulseRate)] private float _pulseRate = 1.2f;
    [Tooltip("強まる・解除されるときの追従の速さ")]
    [SerializeField, Min(0.1f)] private float _fadeSpeed = 3f;

    [Header("音（空なら鳴らさない）")]
    [Tooltip("注意段階で鳴らす化け物の気配")]
    [SerializeField] private AudioClip _noticeClip;
    [SerializeField, Range(0f, 1f)] private float _noticeVolume = .18f;
    [Tooltip("警戒以上で鳴らすループの接近音")]
    [SerializeField] private AudioClip _approachClip;
    [UnityEngine.Serialization.FormerlySerializedAs("_volume")]
    [SerializeField, Range(0f, 1f)] private float _approachVolume = .35f;
    [Tooltip("捕獲までの猶予が設定秒数以下になった時点で鳴らす心拍音")]
    [SerializeField] private AudioClip _heartbeatClip;
    [SerializeField, Min(0f)] private float _heartbeatStartTime = 10f;
    [SerializeField, Range(0f, 1f)] private float _heartbeatVolume = .65f;

    private Image _leftEdge;
    private Image _fullEdge;
    private float _level;           // 0〜3 のなめらかな段階
    private float _pulsePhase;
    private float _heartbeatPhase;
    private int _lastBeat = -1;
    private SoundHandle _approachHandle;
    private SoundHandle _heartbeatHandle;
    private AudioClip _playingApproach;
    private bool _isApproachActive;
    private bool _warned;

    private void Awake()
    {
        _leftEdge = CreateEdge("LeftEdge", true);
        _fullEdge = CreateEdge("FullEdge", false);
        Clear();
    }

    private void OnDisable()
    {
        Clear();
    }

    private void Update()
    {
        if (!FindReferences())
        {
            Clear();
            return;
        }

        bool isActive = IsActive();
        float remaining = _monster.RemainingArrivalTime;
        float target = isActive ? TargetLevel(remaining) : 0f;
        // 終了・捕獲・開始前は即解除。それ以外はなめらかに追従する。
        _level = isActive
            ? Mathf.MoveTowards(_level, target, _fadeSpeed * Time.deltaTime)
            : 0f;

        float left = Mathf.Clamp01(_level);          // 注意以上（左の縁の出方）
        float full = Mathf.Clamp01(_level - 1f);     // 警戒以上（全縁の出方）
        float danger = Mathf.Clamp01(_level - 2f);   // 危険（最低色→最大色、拍動の強さ）

        float pulse = 1f;
        if (danger > 0f)
        {
            _pulsePhase += Time.deltaTime * Mathf.Min(_pulseRate, MaxPulseRate);
            pulse = Mathf.Lerp(1f, PulseShape(_pulsePhase % 1f), danger);
        }

        // 画面の拍動とは独立して、警戒段階から心拍音を開始する。
        UpdateHeartbeat(isActive, remaining);

        // 左は最低色で固定。全縁は最低色から最大色へ変わり、危険では最大色で拍動する。
        ApplyColor(_leftEdge, _minColor, left);
        ApplyColor(_fullEdge, Color.Lerp(_minColor, _maxColor, danger), full * pulse);
        UpdateApproachSound(isActive, remaining);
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

    private void UpdateHeartbeat(bool isActive, float remaining)
    {
        if (!isActive || _heartbeatClip == null || _heartbeatVolume <= 0f ||
            remaining > _heartbeatStartTime)
        {
            StopHeartbeat();
            return;
        }

        // 最初から聞き取れる強さを確保し、危険になるほど大きくする。
        float strength = Mathf.Lerp(.65f, 1f, Mathf.InverseLerp(
            _heartbeatStartTime, Mathf.Min(_dangerTime, _heartbeatStartTime), remaining));
        int beat = Mathf.FloorToInt(_heartbeatPhase);
        _heartbeatPhase += Time.deltaTime * Mathf.Min(_pulseRate, MaxPulseRate);
        PlayHeartbeat(beat, strength);
    }

    private void PlayHeartbeat(int beat, float strength)
    {
        if (beat == _lastBeat) return;
        _lastBeat = beat;
        if (_heartbeatHandle == null || !_heartbeatHandle.IsPlaying)
            _heartbeatHandle = SoundPlayer.Instance.PlayTrackedSe(_heartbeatClip, null, _heartbeatVolume * strength);
    }

    private void StopHeartbeat()
    {
        _heartbeatPhase = 0f;
        _lastBeat = -1;
        _heartbeatHandle?.Stop();
        _heartbeatHandle = null;
    }

    private void UpdateApproachSound(bool isActive, float remaining)
    {
        // 警戒に入った後は注意段階より安全になるまで接近音を維持する。
        // 境界付近で音源を切り替え続けず、同じAudioSourceのループを継続する。
        if (!isActive || remaining > Mathf.Max(_alertTime, _noticeTime))
            _isApproachActive = false;
        else if (remaining <= _alertTime)
            _isApproachActive = true;

        bool useApproach = _isApproachActive && _approachClip != null;
        AudioClip desired = !isActive ? null : useApproach ? _approachClip :
            remaining <= _noticeTime ? _noticeClip : null;
        if (desired != _playingApproach || desired == null)
        {
            _approachHandle?.Stop();
            _approachHandle = null;
            _playingApproach = desired;
        }
        if (desired != null && (_approachHandle == null || !_approachHandle.IsPlaying))
            _approachHandle = SoundPlayer.Instance.PlayLoopSe(desired, null,
                useApproach ? _approachVolume : _noticeVolume);
    }

    private void Clear()
    {
        _level = 0f;
        _pulsePhase = 0f;
        StopHeartbeat();
        _isApproachActive = false;
        _playingApproach = null;
        if (_approachHandle != null)
        {
            _approachHandle.Stop();
            _approachHandle = null;
        }

        if (_leftEdge != null && _fullEdge != null)
        {
            ApplyColor(_leftEdge, _minColor, 0f);
            ApplyColor(_fullEdge, _minColor, 0f);
        }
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

    /// <summary>色のアルファに出方（0〜1）を掛けて反映する。</summary>
    private static void ApplyColor(Image image, Color color, float amount)
    {
        color.a = Mathf.Clamp01(color.a * amount);
        image.color = color;
        image.enabled = color.a > 0.001f;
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
