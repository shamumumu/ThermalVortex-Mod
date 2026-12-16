using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class MacroCosmosPower : ThermalVortexPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override Task AfterApplied(Creature target, CardModel source)
    {
        ReconcileCombat(target);
        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        ReconcileCombat(oldOwner);
        return Task.CompletedTask;
    }

    public override bool TryModifyKeywordsInCombat(CardModel card, ISet<CardKeyword> keywords)
    {
        if (card?.Pile?.IsCombatPile != true || card.Owner is not { } player || Owner?.Player is not { } powerOwner)
            return false;

        return (ReferenceEquals(player, powerOwner)
                || MonsterFieldService.IsOnField(card) && SharedMonsterField.Contains(powerOwner, player))
            && keywords.Add(CardKeyword.Exhaust);
    }

    internal static void ReconcileCombat(Creature creature)
    {
        if (creature?.Player is not { PlayerCombatState: { } state } player)
            return;

        foreach (var card in state.Hand.Cards)
            Reconcile(card);
        foreach (var monster in SharedMonsterField.GetMonsters(player))
            Reconcile(monster);
    }

    internal static void Reconcile(CardModel card) => card?.InvokeKeywordsChanged();
}
