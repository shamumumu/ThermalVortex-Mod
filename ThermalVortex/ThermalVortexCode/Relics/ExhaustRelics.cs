using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rooms;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;

namespace ThermalVortex.ThermalVortexCode.Relics;

public class RunickFountain : ThermalVortexRelic
{
    protected override string RelicIconFileName => "runick_fountain.png";
    protected override string RelicIconOutlineFileName => "runick_fountain_outline.png";
    public override RelicRarity Rarity => RelicRarity.Uncommon;

    public override Task AfterCardExhausted(PlayerChoiceContext ctx, CardModel card, bool causedByEthereal)
    {
        var player = NativeExhaustSettlementPatch.ExhaustingPlayer(card);
        if (player is null || !MonsterSummonEffects.IsActiveRelic(player, this)
            || CombatManager.Instance.IsOverOrEnding)
            return Task.CompletedTask;

        return MonsterFieldService.IsFieldMonster(card)
            ? MonsterSummonEffects.AfterEffect(ctx, player, this, () => DrawOne(ctx),
                () => MonsterSummonEffects.IsActiveRelic(player, this))
            : DrawOne(ctx);
    }

    private async Task DrawOne(PlayerChoiceContext ctx)
    {
        Flash();
        DuelRelicVisuals.Pulse(this);
        await CardPileCmd.Draw(ctx, 1, Owner, false);
    }
}

public class TheKingBearsIt : ThermalVortexRelic
{
    private Dictionary<CardModel, Contribution> _contributions = new(ReferenceEqualityComparer.Instance);

    private HashSet<CardModel> _transfers = new(ReferenceEqualityComparer.Instance);

    protected override string RelicIconFileName => "the_king_bears_it.png";
    protected override string RelicIconOutlineFileName => "the_king_bears_it_outline.png";
    public override RelicRarity Rarity => RelicRarity.Rare;

    public override Task BeforeCombatStart()
    {
        _contributions = new(ReferenceEqualityComparer.Instance);
        _transfers = new(ReferenceEqualityComparer.Instance);
        return Task.CompletedTask;
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        ClearContributions();
        return Task.CompletedTask;
    }

    internal void ClearContributions()
    {
        _transfers.Clear();
        _contributions.Clear();
    }

    // GiveToAnotherPlayer silently detaches the old pile. Defer deductions
    // until the service has either committed the move or restored that pile.
    internal bool BeginTransfer(CardModel card) => _transfers.Add(card);

    internal Task FinishTransfer(CardModel card, CardPile exhaust) =>
        _transfers.Remove(card) ? ReconcileDeparture(card, exhaust) : Task.CompletedTask;

    public override async Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel source)
    {
        if (card.Owner != Owner || Owner.Creature.IsDead || CombatManager.Instance.IsOverOrEnding
            || (oldPileType != PileType.Exhaust && card.Pile?.Type != PileType.Exhaust))
            return;

        var exhaust = PileType.Exhaust.GetPile(Owner);
        // Transform replaces an exhausted entity before delivering the pile-change hook.
        foreach (var exhaustedCard in _contributions.Keys.ToArray())
            await ReconcileDeparture(exhaustedCard, exhaust);

        if (Owner.Creature.IsDead || CombatManager.Instance.IsOverOrEnding
            || !MonsterFieldService.IsFieldMonster(card) || !ReferenceEquals(card.Owner, Owner)
            || !ReferenceEquals(card.Pile, exhaust) || _contributions.ContainsKey(card))
            return;

        PowerModel stat = Owner.RunState.Rng.CombatCardSelection.NextInt(3) switch
        {
            0 => ModelDb.Power<StrengthPower>(),
            1 => ModelDb.Power<DexterityPower>(),
            _ => ModelDb.Power<ThornsPower>()
        };
        var entry = new Contribution(stat);
        _contributions.Add(card, entry);
        Flash();
        DuelRelicVisuals.Pulse(this);
        await AdjustStat(stat, 1);
    }

    internal int CountContribution(PowerModel stat) =>
        _contributions.Values.Count(entry => entry.CanonicalStat.Id == stat.Id);

    internal async Task ReconcileDeparture(CardModel card, CardPile exhaust)
    {
        if (_transfers.Contains(card))
            return;
        if (Owner?.Creature?.IsAlive != true || CombatManager.Instance.IsOverOrEnding)
        {
            ClearContributions();
            return;
        }
        if ((!ReferenceEquals(card.Owner, Owner) || !ReferenceEquals(card.Pile, exhaust))
            && _contributions.Remove(card, out var contribution))
        {
            DuelRelicVisuals.Pulse(this);
            await AdjustStat(contribution.CanonicalStat, -1);
        }
    }

    private async Task AdjustStat(PowerModel canonical, int delta)
    {
        if (Owner?.Creature is not { } creature)
            return;

        var power = creature.Powers.FirstOrDefault(candidate => candidate.Id == canonical.Id);
        var next = (power?.Amount ?? 0) + delta;
        if (!canonical.AllowNegative)
            next = Math.Max(0, next);
        if (power is null)
        {
            // A native signed stat can disappear at zero after a separate
            // debuff offsets the contribution. Restore that signed state.
            if (next != 0)
                canonical.ToMutable(next).ApplyInternal(creature, next, true);
            return;
        }

        power.SetAmount(next, true);
        if (power.ShouldRemoveDueToAmount())
            await PowerCmd.Remove(power);
    }

    private sealed record Contribution(PowerModel CanonicalStat);
}
