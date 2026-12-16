using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class DimensionGatePower : ThermalVortexPower
{
    internal Player Recipient { get; set; }
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    // The card can leave and return to Exhaust while native listeners run.
    // A previous event must never claim that newer exhaustion.
    private static readonly ConditionalWeakTable<CardModel, Exhaustion> Pending = new();

    internal static void Invalidate(CardModel card) => Pending.Remove(card);

    internal static Action CaptureRollback(CardModel card)
    {
        Pending.TryGetValue(card, out var gate);
        return () =>
        {
            if (gate is not null)
                Pending.GetValue(card, _ => gate);
        };
    }

    internal static Exhaustion CaptureExhaustion(CardModel card, bool fromField)
    {
        if (card is null)
            return null;
        Invalidate(card);
        if (!MonsterFieldService.IsFieldMonster(card) || card.Owner is not { } controller
            || MillenniumResolution.IsTransferredSummonInProgress(card))
            return null;

        IEnumerable<Player> players = [controller];
        if (fromField)
            players = players.Concat(SharedMonsterField.GetMembers(controller).Where(player => player != controller));
        var gates = players.Where(player => player.Creature?.IsAlive == true)
            .Select(player => player.Creature.GetPower<DimensionGatePower>())
            .Where(gate => gate?.Recipient is not null)
            .Select(gate => new GateCandidate(gate, gate.Recipient)).ToArray();
        if (gates.Length == 0)
            return null;
        var exhaustion = new Exhaustion(card, controller, fromField, gates);
        Pending.Add(card, exhaustion);
        return exhaustion;
    }

    internal sealed class Exhaustion(CardModel card, Player controller, bool fromField, GateCandidate[] gates)
    {
        internal Task Resolve(PlayerChoiceContext ctx) => MonsterFieldService.AfterExhaustSettlement(card, async () =>
        {
            foreach (var (gate, recipient) in gates)
            {
                if (CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false }
                    || !Pending.TryGetValue(card, out var current) || !ReferenceEquals(current, this)
                    || card.HasBeenRemovedFromState || controller.PlayerCombatState is null
                    || !ReferenceEquals(card.Owner, controller)
                    || !ReferenceEquals(card.Pile, CardPile.Get(PileType.Exhaust, controller))
                    || MillenniumResolution.IsTransferredSummonInProgress(card))
                    return;

                var sender = gate.Owner?.Player;
                if (sender?.Creature is not { IsAlive: true } creature
                    || !ReferenceEquals(creature.GetPower<DimensionGatePower>(), gate)
                    || !ReferenceEquals(gate.Recipient, recipient)
                    || (fromField && !SharedMonsterField.Contains(sender, controller))
                    || MultiplayerCardRules.GetLivingAlly(sender, recipient.Creature) is null
                    || MonsterFieldService.IsFull(recipient))
                    continue;

                // The recipient may already control a shared monster. Keep this
                // guard through its entire entry, immediate exhaust and rewards.
                using var transfer = MillenniumResolution.EnterTransferredSummon(ctx, card);
                using var boundary = Patches.AshBlossomActionNegation.EnterSource(gate);
                if (await MonsterFieldService.SpecialSummonFor(ctx, card, recipient, gate))
                    return;
            }
        });
    }

    internal sealed record GateCandidate(DimensionGatePower Gate, Player Recipient);
}
