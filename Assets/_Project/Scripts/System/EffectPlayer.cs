using UnityEngine;

/// <summary>
/// アニメ・エフェクトの再生の窓口。呼ぶ側は演出の種類を知らずに Play を呼ぶだけでよい。
/// シーンへの設置は不要。再生はこの端末のゲーム内だけで行い、通信はしない。
/// </summary>
public static class EffectPlayer
{
    /// <summary>位置を指定して演出を出す。出した物を返す（失敗時は null）。</summary>
    public static GameObject Play(GameObject effectPrefab, Vector3 position)
    {
        if (effectPrefab == null)
        {
            Debug.LogWarning("[演出] 演出のプレハブが指定されていません");
            return null;
        }

        GameObject instance = Object.Instantiate(effectPrefab, position, Quaternion.identity);
        EnsureLifetime(instance);
        return instance;
    }

    /// <summary>付ける先(Transform)を指定し、その子として追従する演出を出す。出した物を返す（失敗時は null）。</summary>
    public static GameObject Play(GameObject effectPrefab, Transform target)
    {
        if (effectPrefab == null)
        {
            Debug.LogWarning("[演出] 演出のプレハブが指定されていません");
            return null;
        }
        if (target == null)
        {
            Debug.LogWarning("[演出] 付ける先(Transform)が指定されていません");
            return null;
        }

        GameObject instance = Object.Instantiate(effectPrefab, target);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        EnsureLifetime(instance);
        return instance;
    }

    /// <summary>既にある Animator のトリガーを引いて再生する。引けたら true。</summary>
    public static bool PlayAnimation(Animator animator, string triggerName)
    {
        if (animator == null)
        {
            Debug.LogWarning("[演出] Animator が指定されていません");
            return false;
        }
        if (string.IsNullOrEmpty(triggerName))
        {
            Debug.LogWarning("[演出] トリガー名が指定されていません", animator);
            return false;
        }

        animator.SetTrigger(triggerName);
        return true;
    }

    // 寿命の部品がないプレハブでも、消し忘れで増えないよう自動で付ける
    private static void EnsureLifetime(GameObject instance)
    {
        if (instance.GetComponent<EffectLifetime>() != null)
        {
            return;
        }

        Debug.LogWarning($"[演出] 「{instance.name}」に EffectLifetime がないため自動で付けました。プレハブに付けてください", instance);
        instance.AddComponent<EffectLifetime>();
    }
}
