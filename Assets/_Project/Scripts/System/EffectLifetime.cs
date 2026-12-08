using UnityEngine;

/// <summary>
/// 演出プレハブに付ける部品。再生の開始(Animatorのトリガー)と終わり(自動で消える)を受け持つ。
/// </summary>
public class EffectLifetime : MonoBehaviour
{
    [Tooltip("消えるまでの秒数。0以下ならパーティクルがすべて終わるまで待つ")]
    [SerializeField] private float _lifetime = 0f;

    [Tooltip("生成時に子のAnimatorへ引くトリガー名。空なら引かない")]
    [SerializeField] private string _startTrigger = "";

    [Tooltip("パーティクルの終了待ちのとき、終わらなくても消える上限の秒数(パーティクルがない場合もこの秒数で消える)")]
    [SerializeField] private float _maxLifetime = 5f;

    private ParticleSystem[] _particles;
    private float _elapsed;

    private void Start()
    {
        _particles = GetComponentsInChildren<ParticleSystem>();

        if (!string.IsNullOrEmpty(_startTrigger))
        {
            Animator animator = GetComponentInChildren<Animator>();
            if (animator != null)
            {
                animator.SetTrigger(_startTrigger);
            }
            else
            {
                Debug.LogWarning($"[演出] Animator が見つからないためトリガー「{_startTrigger}」を引けません", this);
            }
        }
    }

    private void Update()
    {
        _elapsed += Time.deltaTime;

        // 固定の秒数が決まっているとき
        if (_lifetime > 0f)
        {
            if (_elapsed >= _lifetime)
            {
                Destroy(gameObject);
            }
            return;
        }

        // 上限に達したら必ず消す
        if (_elapsed >= _maxLifetime)
        {
            Destroy(gameObject);
            return;
        }

        // パーティクルがあるときは、すべて終わったら消す
        if (_particles.Length == 0)
        {
            return;
        }

        foreach (ParticleSystem particle in _particles)
        {
            if (particle != null && particle.IsAlive(true))
            {
                return;
            }
        }
        Destroy(gameObject);
    }
}
