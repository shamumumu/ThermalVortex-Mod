using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class CyberRevolutionSystemPower : ThermalVortexPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override Task AfterApplied(Creature target, CardModel source)
    {
        RefreshLarvaCosts(target);
        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        RefreshLarvaCosts(oldOwner);
        return Task.CompletedTask;
    }

    public override bool TryModifyEnergyCostInCombatLate(CardModel card, decimal cost, out decimal modifiedCost)
    {
        modifiedCost = card is CyberLarva && ReferenceEquals(card.Owner?.Creature, Owner) && cost > 0 ? 0 : cost;
        return modifiedCost != cost;
    }

    private static void RefreshLarvaCosts(Creature creature)
    {
        if (creature?.Player is not { PlayerCombatState: not null } player)
            return;

        foreach (var larva in CardPile.GetCards(player, PileType.Hand).OfType<CyberLarva>())
            larva.InvokeEnergyCostChanged();
    }
}
