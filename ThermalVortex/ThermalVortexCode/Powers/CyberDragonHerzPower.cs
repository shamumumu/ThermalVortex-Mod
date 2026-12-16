using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class CyberDragonHerzPower : ThermalVortexPower, IMonsterFieldLeaveResolvedListener
{
    private List<PendingHerz> _pendingHerz = [];

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    internal IReadOnlyList<bool> GeneratedDragonUpgradeStates =>
        _pendingHerz
            .Where(entry => MonsterFieldService.IsOnField(entry.Source))
            .Select(entry => entry.CopiedUpgraded ?? entry.Source.CurrentUpgradeLevel > 0)
            .Distinct()
            .OrderBy(upgraded => upgraded)
            .ToArray();

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _pendingHerz = [.. _pendingHerz];
    }

    internal void Bind(CardModel herz) => BindSource(herz, null);

    internal void BindCompleteCopy(CardModel host, bool copiedUpgraded) => BindSource(host, copiedUpgraded);

    internal bool IsPending(CardModel card)
    {
        foreach (var pending in _pendingHerz)
            if (ReferenceEquals(pending.Source, card))
                return MonsterFieldService.IsOnField(card);
        return false;
    }

    private void BindSource(CardModel host, bool? copiedUpgraded)
    {
        if (host?.Owner?.PlayerCombatState is not { } state || !ReferenceEquals(host.Owner.Creature, Owner)
            || !MonsterFieldService.IsOnField(host) || MonsterSummonEffects.IsStageReplay(host))
            return;

        _pendingHerz.RemoveAll(entry => ReferenceEquals(entry.Source, host));
        _pendingHerz.Add(new PendingHerz(host, state.TurnNumber + 1, copiedUpgraded));
    }

    public async Task AfterMonsterLeftFieldResolved(PlayerChoiceContext ctx, MonsterFieldLeaveEvent leaveEvent)
    {
        if (!MonsterFieldService.IsOnField(leaveEvent.Card)
            && _pendingHerz.RemoveAll(entry => ReferenceEquals(entry.Source, leaveEvent.Card)) > 0
            && _pendingHerz.Count == 0 && ReferenceEquals(Owner.GetPower<CyberDragonHerzPower>(), this))
            await PowerCmd.Remove(this);
    }

    internal async Task TransferPendingSource(PlayerChoiceContext ctx, CardModel source, Player recipient)
    {
        if (_pendingHerz.FirstOrDefault(entry => ReferenceEquals(entry.Source, source)) is not { } pending)
            return;

        var target = recipient.Creature.GetPower<CyberDragonHerzPower>()
            ?? await ThermalVortexCommandCompat.ApplyPower<CyberDragonHerzPower>(
                ctx, recipient.Creature, 1, recipient.Creature, source, false);
        if (target is null || recipient.PlayerCombatState is not { } recipientState
            || !ReferenceEquals(source.Owner, recipient) || !MonsterFieldService.IsOnField(source))
            return;

        if (_pendingHerz.RemoveAll(item => ReferenceEquals(item, pending)) == 0)
            return;
        target._pendingHerz.RemoveAll(entry => ReferenceEquals(entry.Source, source));
        target._pendingHerz.Add(pending with { DueTurn = recipientState.TurnNumber + 1 });
        if (_pendingHerz.Count == 0 && ReferenceEquals(Owner.GetPower<CyberDragonHerzPower>(), this))
            await PowerCmd.Remove(this);
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner)
            return;

        _pendingHerz.RemoveAll(entry => !MonsterFieldService.IsOnField(entry.Source)
            || !ReferenceEquals(entry.Source.Owner, player) || !MonsterIdentity.Matches<CyberDragonHerz>(entry.Source));
        var turn = player.PlayerCombatState.TurnNumber;
        var isOperationValid = MonsterFieldService.CaptureMaterialUseValidity(player);
        foreach (var entry in _pendingHerz.Where(entry => entry.DueTurn <= turn).ToArray())
        {
            // Keep the reservation transferable while target selection is suspended.
            var sameEntry = MonsterFieldService.CaptureSharedFieldTarget(player, entry.Source);
            bool CanTransform() => isOperationValid() && sameEntry() && ReferenceEquals(entry.Source.Owner, player)
                && _pendingHerz.Any(pending => ReferenceEquals(pending, entry));
            if (!CanTransform())
                continue;

            Flash();
            var transformed = await TransformIntoCyberDragon(
                ctx, player, entry.Source, entry.CopiedUpgraded, CanTransform, isOperationValid);
            if (transformed || !sameEntry())
                _pendingHerz.RemoveAll(pending => ReferenceEquals(pending, entry));
        }

        if (_pendingHerz.Count == 0 && ReferenceEquals(Owner.GetPower<CyberDragonHerzPower>(), this))
            await PowerCmd.Remove(this);
    }

    private static async Task<bool> TransformIntoCyberDragon(
        PlayerChoiceContext ctx,
        Player player,
        CardModel herz,
        bool? copiedUpgraded,
        Func<bool> canTransform,
        Func<bool> isOperationValid)
    {
        await using var boardChange = MonsterSummonEffects.BeginBoardChange(player.Creature.CombatState, ctx);
        var previousIndex = -1;
        var exhausted = false;

        var dragon = CyberSeries.CreateGeneratedCard<CyberDragon>(
            player,
            copiedUpgraded.HasValue ? null : herz);
        if (dragon is null)
            return false;

        if (copiedUpgraded == true)
            ThermalVortexGeneratedCards.ApplyUpgradeLevel(dragon, 1);

        var played = false;
        CyberDevourState.CombatGrowthTransfer growthTransfer = null;
        CyberFieldVfx.Offering? shell = null;
        void RevealDragon(MonsterFieldEnterEvent entry)
        {
            if (!ReferenceEquals(entry.Card, dragon) || growthTransfer?.Committed != true)
                return;
            MonsterFieldEventService.MonsterEnteredVisual -= RevealDragon;
            HerzEvolutionVfx.Play(shell, dragon);
        }
        try
        {
            // Resolve the mandatory target before committing the transformation.
            // The replacement then uses a normal CardPlay, so summon damage and
            // every other OnPlay hook execute exactly once.
            played = await EffectTargeting.PlayImmediately(
                ctx,
                player,
                dragon,
                replacementSource: herz,
                prepare: async () =>
                {
                    previousIndex = SharedMonsterField.GetMonsters(player)
                        .ToList().FindIndex(card => ReferenceEquals(card, herz));
                    growthTransfer = CyberDevourState.BeginCombatGrowthTransfer(herz, dragon);
                    // The growth transfer observes the actual field entry first.
                    // Intervening summons and the free card in hand do not count.
                    shell = CyberFieldVfx.Capture(herz);
                    if (shell.HasValue)
                        MonsterFieldEventService.MonsterEnteredVisual += RevealDragon;
                    exhausted = await MonsterFieldService.TryPayMaterial(
                        ctx, herz, PileType.Exhaust, dragon, MonsterFieldLeaveReason.Exhaust,
                        canTransform, isOperationValid);
                    if (!exhausted || !isOperationValid() || !growthTransfer.SourceDeparted)
                        return;
                    dragon.SetToFreeThisTurn();
                    await ThermalVortexCommandCompat.AddGeneratedCardToCombat(
                        dragon,
                        PileType.Hand,
                        player,
                        CardPilePosition.Top);
                },
                canPrepare: canTransform,
                excludeFromCardPlayCount: true,
                canExecute: () => exhausted && growthTransfer?.SourceDeparted == true,
                isOperationValid: isOperationValid);
        }
        finally
        {
            MonsterFieldEventService.MonsterEnteredVisual -= RevealDragon;
            growthTransfer?.Dispose();
            if (growthTransfer?.Committed != true && MonsterFieldService.IsOnField(herz))
                await CyberDevourState.SynchronizePersistentEffects(ctx, herz);
            if (!played && growthTransfer?.Committed != true)
            {
                await EffectTargeting.RemoveUncommittedTransientCard(dragon);
            }
        }

        if (growthTransfer?.Committed != true)
            return false;

        // Entering and then leaving during summon callbacks still completes
        // the transformation. Its growth now belongs to the successor.
        if (!MonsterFieldService.IsOnField(dragon))
            return true;

        if (previousIndex >= 0)
        {
            var monsters = SharedMonsterField.GetMonsters(player).ToList();
            var currentIndex = monsters.FindIndex(card => ReferenceEquals(card, dragon));
            if (currentIndex >= 0 && currentIndex != previousIndex)
                await MonsterFieldService.MoveMonsterByCardEffect(ctx, player, currentIndex, previousIndex);
        }

        return true;
    }

    private sealed record PendingHerz(CardModel Source, int DueTurn, bool? CopiedUpgraded);
}
