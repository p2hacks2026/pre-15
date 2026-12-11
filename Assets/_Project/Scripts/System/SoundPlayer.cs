using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 音再生の管理（ロジック）。SE（2D/3D/ループ）とBGMを鳴らす。
/// 最初に <see cref="Instance"/> を使った時点で自動生成されるので、シーンへの設置は不要。
/// 音は各端末で鳴らす（通信しない）。
/// </summary>
public class SoundPlayer : MonoBehaviour
{
    [Tooltip("音量・同時再生数・フェード秒など。自動生成時は初期値で動く")]
    [SerializeField] private SoundSettings _settings = new SoundSettings();

    private static SoundPlayer _instance;

    /// <summary>SEの1音ぶんの状態。</summary>
    private class SeVoice
    {
        public AudioSource Source;
        public float BaseVolume;
        public bool IsHeld;     // ループSEとして手がかりが生きている間 true
        public int Generation;  // 使い回しのたびに増やし、古い手がかりを無効にする
    }

    private readonly List<SeVoice> _seVoices = new List<SeVoice>();
    private AudioSource[] _bgmSources;
    private int _bgmActive;
    private bool _bgmWanted;
    private float _bgmBaseVolume = 1f;

    /// <summary>音再生の入口。なければ自動で作る。</summary>
    public static SoundPlayer Instance
    {
        get
        {
            if (_instance != null)
            {
                return _instance;
            }

            _instance = FindFirstObjectByType<SoundPlayer>();
            if (_instance == null)
            {
                var obj = new GameObject("SoundPlayer");
                _instance = obj.AddComponent<SoundPlayer>();
            }

            return _instance;
        }
    }

    /// <summary>設定。実行中に音量を変えると鳴っている音にも反映される。</summary>
    public SoundSettings Settings => _settings;

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _instance = this;
        DontDestroyOnLoad(gameObject);

        _bgmSources = new AudioSource[2];
        for (int i = 0; i < _bgmSources.Length; i++)
        {
            _bgmSources[i] = CreateSource("Bgm_" + i);
            _bgmSources[i].loop = true;
            _bgmSources[i].spatialBlend = 0f;
        }
    }

    private void OnDestroy()
    {
        if (_instance == this)
        {
            _instance = null;
        }
    }

    /// <summary>SEを画面全体に（2Dで）鳴らす。</summary>
    public void PlaySe(AudioClip clip, float volume = 1f)
    {
        StartSe(clip, null, volume, false);
    }

    /// <summary>停止可能な単発SE。再利用済みの音を古い手がかりで止めない。</summary>
    public SoundHandle PlayTrackedSe(AudioClip clip, Vector3? position = null, float volume = 1f)
    {
        SeVoice voice = StartSe(clip, position, volume, false);
        if (voice == null) return new SoundHandle(null, null);
        int generation = voice.Generation;
        return new SoundHandle(
            () => voice.Generation == generation && voice.Source != null && voice.Source.isPlaying,
            () =>
            {
                if (voice.Generation == generation && voice.Source != null) StopVoice(voice);
            });
    }

    /// <summary>SEを指定位置から（3Dで）鳴らす。</summary>
    public void PlaySeAt(AudioClip clip, Vector3 position, float volume = 1f)
    {
        StartSe(clip, position, volume, false);
    }

    /// <summary>
    /// ループするSEを鳴らす。位置を渡すと3D、なければ2D。
    /// 返る手がかりで止める。上限や clip が null で鳴らせないときも、鳴っていない手がかりが返る。
    /// </summary>
    public SoundHandle PlayLoopSe(AudioClip clip, Vector3? position = null, float volume = 1f)
    {
        SeVoice voice = StartSe(clip, position, volume, true);
        if (voice == null)
        {
            return new SoundHandle(null, null);
        }

        int generation = voice.Generation;
        return new SoundHandle(
            () => voice.Generation == generation && voice.IsHeld && voice.Source.isPlaying,
            () =>
            {
                if (voice.Generation == generation)
                {
                    StopVoice(voice);
                }
            });
    }

    /// <summary>BGMを鳴らす。別の曲が鳴っていればフェードで切り替え、同じ曲ならそのまま。</summary>
    public void PlayBgm(AudioClip clip, float volume = 1f)
    {
        if (clip == null)
        {
            return;
        }

        _bgmBaseVolume = Mathf.Clamp01(volume);

        AudioSource active = _bgmSources[_bgmActive];
        if (_bgmWanted && active.isPlaying && active.clip == clip)
        {
            return;
        }

        _bgmActive = 1 - _bgmActive;
        AudioSource next = _bgmSources[_bgmActive];
        next.clip = clip;
        next.volume = 0f;
        next.Play();
        _bgmWanted = true;
    }

    /// <summary>BGMをフェードで止める。</summary>
    public void StopBgm()
    {
        _bgmWanted = false;
    }

    private void Update()
    {
        UpdateSeVolumes();
        UpdateBgm();
    }

    private void UpdateSeVolumes()
    {
        float scale = _settings.SeVolume * _settings.MasterVolume;
        foreach (SeVoice voice in _seVoices)
        {
            if (voice.Source.isPlaying)
            {
                voice.Source.volume = voice.BaseVolume * scale;
            }
            else if (voice.IsHeld)
            {
                // ループでないのに鳴り終わった場合など、手がかりを解放する
                voice.IsHeld = false;
            }
        }
    }

    private void UpdateBgm()
    {
        float fade = _settings.BgmFadeSeconds;
        float goalVolume = _bgmBaseVolume * _settings.BgmVolume * _settings.MasterVolume;

        for (int i = 0; i < _bgmSources.Length; i++)
        {
            AudioSource source = _bgmSources[i];
            if (!source.isPlaying)
            {
                continue;
            }

            float goal = (_bgmWanted && i == _bgmActive) ? goalVolume : 0f;
            source.volume = fade <= 0f
                ? goal
                : Mathf.MoveTowards(source.volume, goal, Time.unscaledDeltaTime / fade);

            if (goal <= 0f && source.volume <= 0f)
            {
                source.Stop();
            }
        }
    }

    private SeVoice StartSe(AudioClip clip, Vector3? position, float volume, bool isLoop)
    {
        if (clip == null)
        {
            return null;
        }

        SeVoice voice = AcquireVoice();
        if (voice == null)
        {
            return null;
        }

        AudioSource source = voice.Source;
        voice.Generation++;
        voice.IsHeld = isLoop;
        voice.BaseVolume = Mathf.Clamp01(volume);

        source.clip = clip;
        source.loop = isLoop;
        source.volume = voice.BaseVolume * _settings.SeVolume * _settings.MasterVolume;

        if (position.HasValue)
        {
            source.transform.position = position.Value;
            source.spatialBlend = 1f;
            source.maxDistance = _settings.MaxDistance;
        }
        else
        {
            source.spatialBlend = 0f;
        }

        source.Play();
        return voice;
    }

    /// <summary>空いている音を返す。なければ上限まで増やし、上限なら null。</summary>
    private SeVoice AcquireVoice()
    {
        foreach (SeVoice voice in _seVoices)
        {
            if (!voice.Source.isPlaying && !voice.IsHeld)
            {
                return voice;
            }
        }

        if (_seVoices.Count >= _settings.MaxSimultaneousSe)
        {
            return null;
        }

        var created = new SeVoice { Source = CreateSource("Se_" + _seVoices.Count) };
        created.Source.rolloffMode = AudioRolloffMode.Linear;
        created.Source.minDistance = 1f;
        _seVoices.Add(created);
        return created;
    }

    private static void StopVoice(SeVoice voice)
    {
        voice.Source.Stop();
        voice.IsHeld = false;
    }

    private AudioSource CreateSource(string objectName)
    {
        var obj = new GameObject(objectName);
        obj.transform.SetParent(transform, false);
        AudioSource source = obj.AddComponent<AudioSource>();
        source.playOnAwake = false;
        return source;
    }
}
