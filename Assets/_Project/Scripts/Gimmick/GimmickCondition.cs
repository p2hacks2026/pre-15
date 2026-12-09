using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ギミックの突破条件の基底。ギミックのGameObjectに付けた条件をすべて満たすと突破できる（何も付けなければ指定なし）。
/// 新しい条件は、このクラスを継承して追加する。
/// </summary>
public abstract class GimmickCondition : MonoBehaviour
{
    /// <summary>発話が条件を満たすか。満たさない理由は reason に入れる。</summary>
    public abstract bool IsSatisfied(in GimmickContext context, out string reason);

    /// <summary>音声認識に登録が必要な言葉を追加する。</summary>
    public virtual void CollectRecognitionWords(List<string> words)
    {
    }

    /// <summary>設定が使えるか確認する。colors は参加者の担当色の表。</summary>
    public virtual bool Validate(IReadOnlyList<Color> colors, out string error)
    {
        error = null;
        return true;
    }
}
