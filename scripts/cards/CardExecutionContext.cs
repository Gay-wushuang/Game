using System;
using System.Collections.Generic;

public sealed class CardExecutionContext
{
    public required BattleState State { get; init; }
    public required CardInstance Card { get; init; }
    public required DeckState OwnerDeck { get; init; }
    public required DeckState OpponentDeck { get; init; }
    public UnitState? Source { get; init; }
    public UnitState? Target { get; init; }
    public CardSelectionTransaction? Selection { get; init; }
    public Func<int, bool>? DeployReserveHero { get; init; }
    public required Action<string> Log { get; init; }
    public bool Cancelled { get; set; }

    // 规则测试可以直接提交数值。对局提供对应事件窗口，先响应伏牌再提交。
    public Func<DamageRequest, int, DamageResult>? DamageHandler { get; init; }
    public Func<int, IReadOnlyList<CardInstance>>? DrawHandler { get; init; }
    public DamageResult ApplyDamage(DamageRequest request, int modifiedAmount) =>
        DamageHandler?.Invoke(request, modifiedAmount) ?? DamageResolution.Apply(request, modifiedAmount);
    public int DrawnCount { get; private set; }
    public IReadOnlyList<CardInstance> Draw(int count)
    {
        var cards = DrawHandler?.Invoke(count) ?? OwnerDeck.Draw(count);
        DrawnCount += cards.Count;
        return cards;
    }
}
