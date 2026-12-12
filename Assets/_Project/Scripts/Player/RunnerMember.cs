using UnityEngine;

/// <summary>
/// 列の中のプレイヤー1人分（ビュー）。割り当てられた並び位置へ、列の親から見たX方向でなめらかに移る。
/// 列の先頭が x=0、後ろへ向かって -X に並ぶ。進行方向のTransform移動は行わない。
/// </summary>
public class RunnerMember : MonoBehaviour
{
    // 移動の開始・終了位置（親から見たX）と経過時間
    private float _fromX;
    private float _toX;
    private float _elapsed;
    private float _duration;
    private float _presentationOffset;

    /// <summary>今割り当てられている並び位置（0が先頭）。</summary>
    public int Slot { get; private set; }

    /// <summary>
    /// 並び位置を割り当てる。immediate が true か所要時間が0なら、すぐにその位置へ置く。
    /// </summary>
    public void SetSlot(int slot, float spacing, float swapSeconds, bool immediate)
    {
        Slot = slot;
        // 並び替え・ラウンド初期化では演出分を除いた位置を扱う。
        _fromX = transform.localPosition.x - _presentationOffset;
        _toX = -slot * spacing;
        _elapsed = 0f;
        _duration = immediate ? 0f : Mathf.Max(0f, swapSeconds);

        if (_duration <= 0f)
        {
            SetLocalX(_toX);
        }
    }

    private void Update()
    {
        if (_elapsed >= _duration)
        {
            return;
        }

        _elapsed += Time.deltaTime;
        float t = Mathf.Clamp01(_elapsed / _duration);
        SetLocalX(Mathf.Lerp(_fromX, _toX, Mathf.SmoothStep(0f, 1f, t)));
    }

    /// <summary>勝敗確定後の見た目だけを進める。スロットや列の走行距離は変えない。</summary>
    public void SetPresentationOffset(float offset)
    {
        Vector3 position = transform.localPosition;
        float baseX = position.x - _presentationOffset;
        _presentationOffset = offset;
        position.x = baseX + _presentationOffset;
        transform.localPosition = position;
    }

    public void ClearPresentationOffset()
    {
        if (_presentationOffset != 0f) SetPresentationOffset(0f);
    }

    private void SetLocalX(float x)
    {
        Vector3 position = transform.localPosition;
        position.x = x + _presentationOffset;
        transform.localPosition = position;
    }

    private void OnDisable()
    {
        ClearPresentationOffset();
    }
}
