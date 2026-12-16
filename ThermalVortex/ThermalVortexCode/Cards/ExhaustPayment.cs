using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace ThermalVortex.ThermalVortexCode.Cards;

internal static class ExhaustPayment
{
    internal static async Task<bool> TryExhaust(
        PlayerChoiceContext ctx, Player owner, CardModel card, PileType expectedPile)
    {
        if (CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } manager
            || owner?.Creature is not { IsAlive: true, CombatState: { } combat }
            || !ReferenceEquals(manager.DebugOnlyGetState(), combat)
            || card is null || card.HasBeenRemovedFromState || !combat.ContainsCard(card)
            || !CardSelectionHelper.IsCurrentPileCard(owner, card, expectedPile))
            return false;

        // The native command records an event even if the pile add failed.
        // A successful exhaust may also have moved again before it returns.
        var history = manager.History;
        var start = history.Entries.Count();
        var result = await CardCmd.Exhaust(ctx, card, false, false);
        return result is { } added && added.success && ReferenceEquals(added.cardAdded, card)
            && history.Entries.Skip(start).OfType<CardExhaustedEntry>()
                .Any(entry => ReferenceEquals(entry.Card, card));
    }
}
