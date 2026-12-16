using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class DarkCyberWorldPower : ThermalVortexPower
{
    private bool _hasSanity;

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    internal void EnableSanity() => _hasSanity = true;

    public override async Task AfterSideTurnEnd(PlayerChoiceContext ctx, CombatSide combatSide, IEnumerable<Creature> creatures)
    {
        if (combatSide != Owner.Side || Owner?.Player is null || !creatures.Contains(Owner))
            return;

        var player = Owner.Player;
        var valid = MonsterFieldService.CaptureMaterialUseValidity(player);
        if (!valid())
            return;
        var cyberMonsters = CardSelectionHelper.DiscardPileCyberMonsters(player);
        if (cyberMonsters.Count == 0)
            return;

        if (cyberMonsters.Count == 1)
        {
            if (_hasSanity)
                return;

            var victim = cyberMonsters[0];
            if (CardSelectionHelper.IsCurrentPileCard(player, victim, PileType.Discard))
            {
                var single = Patches.DuelPileVisuals.CaptureWorld(player, victim);
                if (await ExhaustPayment.TryExhaust(ctx ?? new BlockingPlayerChoiceContext(), player, victim, PileType.Discard)
                    && valid() && ReferenceEquals(Owner, player.Creature))
                {
                    Flash();
                    Patches.DuelPileVisuals.WorldResult(player, single);
                }
            }
            return;
        }

        var devourer = Owner.Player.RunState.Rng.CombatCardSelection.NextItem(cyberMonsters);
        var targets = cyberMonsters.Where(card => !ReferenceEquals(card, devourer)).ToList();
        var target = Owner.Player.RunState.Rng.CombatCardSelection.NextItem(targets);
        if (!CardSelectionHelper.IsCurrentPileCard(Owner.Player, devourer, PileType.Discard)
            || !CardSelectionHelper.IsCurrentPileCard(Owner.Player, target, PileType.Discard))
        {
            return;
        }

        var contribution = CyberDevourState.CaptureDevourContribution(target);
        var pair = Patches.DuelPileVisuals.CaptureWorld(player, target, devourer);
        if (await ExhaustPayment.TryExhaust(ctx ?? new BlockingPlayerChoiceContext(), player, target, PileType.Discard)
            && valid() && !devourer.HasBeenRemovedFromState && ReferenceEquals(devourer.Owner, player))
        {
            CyberDevourState.Absorb(devourer, contribution);
            if (ReferenceEquals(Owner, player.Creature))
            {
                Flash();
                Patches.DuelPileVisuals.WorldResult(player, pair);
            }
            if (MonsterFieldService.IsOnField(devourer))
                await CyberDevourState.SynchronizePersistentEffects(ctx, devourer);
        }
    }
}
