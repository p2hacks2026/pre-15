/// <summary>ギミック1個ごとの実行時の状態（設定とは分けて持つ）。</summary>
public sealed class GimmickState
{
    /// <summary>列を止めて、突破を待っているか。</summary>
    public bool IsWaiting { get; set; }

    /// <summary>突破済みか。</summary>
    public bool IsResolved { get; set; }

    public void Reset()
    {
        IsWaiting = false;
        IsResolved = false;
    }
}
