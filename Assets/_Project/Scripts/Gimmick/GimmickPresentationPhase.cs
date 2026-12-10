/// <summary>ホストが確定したギミック演出の通知種別。突破・リセットは既存同期を利用する。</summary>
public enum GimmickPresentationPhase : byte
{
    Waiting = 0,
    ProgressChanged = 1,
    ConditionCompleted = 2
}
