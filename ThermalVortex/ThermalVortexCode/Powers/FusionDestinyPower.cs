using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class FusionDestinyPower : ThermalVortexPower
{
    private static readonly PileType[] CombatPileTypes =
    [
        PileType.Hand,
        PileType.Draw,
        PileType.Discard,
        PileType.Play,
        PileType.Exhaust
    ];

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override Task AfterApplied(Creature target, CardModel source)
    {
        RefreshDiscounts();
        return Task.CompletedTask;
    }

    public override Task AfterPowerAmountChanged(
        PlayerChoiceContext ctx, PowerModel power, decimal amount, Creature applier, CardModel card)
    {
        if (ReferenceEquals(power, this))
            RefreshDiscounts();
        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        RefreshDiscounts(oldOwner);
        return Task.CompletedTask;
    }

    public override bool TryModifyEnergyCostInCombat(CardModel card, decimal cost, out decimal modifiedCost)
    {
        modifiedCost = cost > 0 && IsDiscountTarget(card) && ReferenceEquals(card.Owner?.Creature, Owner)
            ? Math.Max(0, cost - Math.Max(0, Amount)) : cost;
        return modifiedCost != cost;
    }

    internal void RefreshDiscounts() => RefreshDiscounts(Owner);

    private static void RefreshDiscounts(Creature creature)
    {
        if (creature?.Player is not { PlayerCombatState: not null } player)
            return;

        foreach (var card in CardPile.GetCards(player, CombatPileTypes))
        {
            if (IsDiscountTarget(card))
                card.InvokeEnergyCostChanged();
        }
    }

    private static bool IsDiscountTarget(CardModel card)
    {
        if (card is null)
            return false;

        if (card is ChaosPhantom { CopiedMonsterForIdentity: { } copied })
            card = copied;

        return card is XyzSummon
            || ContainsFusion(card.Id?.Entry)
            || ContainsFusion(card.GetType().Name);
    }

    private static bool ContainsFusion(string text) =>
        !string.IsNullOrEmpty(text)
        && (text.Contains("融合", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Fusion", StringComparison.OrdinalIgnoreCase));
}
