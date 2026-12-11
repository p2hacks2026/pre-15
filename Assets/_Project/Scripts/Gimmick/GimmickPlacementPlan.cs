using System;
using System.Collections.Generic;

/// <summary>1プレイぶんの配置計画。位置の小さい順に並ぶ。ホストが抽選し、全端末へそのまま共有する。</summary>
public sealed class GimmickPlacementPlan
{
    /// <summary>この計画を使うプレイの番号。</summary>
    public ulong RoundId { get; }

    /// <summary>抽選に使った乱数シード。</summary>
    public int Seed { get; }

    /// <summary>設定の署名。端末間で設定が違わないか確認する。</summary>
    public int Signature { get; }

    public IReadOnlyList<GimmickPlacement> Items { get; }
    public StageLayout Layout { get; }

    public GimmickPlacementPlan(ulong roundId, int seed, int signature, GimmickPlacement[] items)
        : this(roundId, seed, signature, items, null) { }

    public GimmickPlacementPlan(ulong roundId, int seed, int signature, GimmickPlacement[] items, StageLayout layout)
    {
        Layout = layout;
        RoundId = roundId;
        Seed = seed;
        Signature = signature;
        Items = Array.AsReadOnly(items);
    }

    /// <summary>round だけ差し替えた計画を返す。</summary>
    public GimmickPlacementPlan WithRound(ulong roundId)
    {
        var copy = new GimmickPlacement[Items.Count];
        for (int i = 0; i < copy.Length; i++) copy[i] = Items[i];
        return new GimmickPlacementPlan(roundId, Seed, Signature, copy, Layout);
    }
}
