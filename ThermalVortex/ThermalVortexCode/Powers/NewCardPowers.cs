using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Relics;
using ThermalVortex.ThermalVortexCode.Commands;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class FusionPreparationPower : ThermalVortexPower
{
    private readonly record struct PendingPreparation(int DueTurn, int EnergyGain);

    private List<PendingPreparation> _pending = [];

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    internal int PendingMonsterCount => Math.Max(1, _pending.Count);
    internal int PendingEnergy => _pending.Count > 0
        ? _pending.Sum(preparation => preparation.EnergyGain)
        : Math.Max(0, Amount);

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _pending = [.. _pending];
    }

    internal void Bind(int energyAmount)
    {
        if (Owner?.Player?.PlayerCombatState is { } combatState)
            _pending.Add(new PendingPreparation(combatState.TurnNumber + 1, Math.Max(0, energyAmount)));
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner || player?.PlayerCombatState is not { } combatState)
            return;

        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(player);
        if (!isCombatValid())
            return;

        var turnNumber = combatState.TurnNumber;
        var due = _pending.Count > 0
            ? _pending.Where(preparation => preparation.DueTurn <= turnNumber).ToList()
            : [new PendingPreparation(turnNumber, Math.Max(0, Amount))];
        if (due.Count == 0)
            return;

        _pending.RemoveAll(preparation => preparation.DueTurn <= turnNumber);
        foreach (var _ in due)
        {
            if (combatState.Hand.Cards.Count >= CardPile.MaxCardsInHand)
                break;

            var monsters = CardSelectionHelper.DrawPileMonsters(player);
            if (monsters.Count == 0)
                break;

            var chosen = await CardSelectionHelper.ChooseOne(
                ctx, player, monsters, "THERMALVORTEX-FUSION_PREPARATION.selectionPrompt", cancelable: false);
            if (!isCombatValid())
                return;
            if (combatState.Hand.Cards.Count < CardPile.MaxCardsInHand
                && CardSelectionHelper.IsCurrentPileCard(player, chosen, PileType.Draw))
            {
                await CardPileCmd.Add(chosen, PileType.Hand, CardPilePosition.Top, this, false);
                if (!isCombatValid())
                    return;
            }
        }

        var energyGain = due.Sum(preparation => preparation.EnergyGain);
        await PlayerCmd.GainEnergy(energyGain, player);
        if (!ReferenceEquals(Owner?.GetPower<FusionPreparationPower>(), this))
            return;

        if (_pending.Count == 0)
            await PowerCmd.Remove(this);
        else
            await ThermalVortexCommandCompat.ModifyPowerAmount(ctx, this, -energyGain, Owner, null, true);
    }
}

public class MillenniumContractBookPower : ThermalVortexPower, IMillenniumPower, IMonsterFieldLeaveResolvedListener
{
    private List<ContractSource> _sources = [];

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _sources = [.. _sources];
    }

    internal int SetSourceContribution(CardModel source, int count, int energyGain, int totalDrawReduction)
    {
        if (source is null)
            return 0;

        count = Math.Max(0, count);
        var previous = _sources.FirstOrDefault(entry => ReferenceEquals(entry.Source, source));
        _sources.RemoveAll(entry => ReferenceEquals(entry.Source, source));
        if (count > 0)
            _sources.Add(new ContractSource(source, count, energyGain, totalDrawReduction));

        return count - (previous?.Count ?? 0);
    }

    internal static int GetNaturalDrawReduction(Player player)
    {
        var power = player?.Creature?.GetPower<MillenniumContractBookPower>();
        return power?.DrawReduction ?? 0;
    }

    internal int EnergyGain =>
        _sources
            .Where(IsActiveSource)
            .Sum(entry => entry.EnergyGain);

    internal int DrawReduction =>
        _sources
            .Where(IsActiveSource)
            .Sum(entry => entry.DrawReduction);

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner)
            return;

        var removed = RemoveInactiveSources();
        if (_sources.Count == 0)
        {
            await PowerCmd.Remove(this);
            return;
        }

        if (removed > 0)
            await ThermalVortexCommandCompat.ModifyPowerAmount(ctx, this, -removed, Applier, null, false);

        Flash();
        await PlayerCmd.GainEnergy(EnergyGain, player);
    }

    public async Task AfterMonsterLeftFieldResolved(PlayerChoiceContext ctx, MonsterFieldLeaveEvent leaveEvent)
    {
        if (IsActiveSource(leaveEvent.Card))
            return;

        var removed = -SetSourceContribution(leaveEvent.Card, 0, 0, 0);
        if (removed <= 0)
            return;

        if (Amount <= removed)
            await PowerCmd.Remove(this);
        else
            await ThermalVortexCommandCompat.ModifyPowerAmount(ctx, this, -removed, Applier, null, false);
    }

    private int RemoveInactiveSources()
    {
        var removed = _sources
            .Where(entry => !IsActiveSource(entry))
            .Sum(entry => entry.Count);
        _sources.RemoveAll(entry => !IsActiveSource(entry));
        return removed;
    }

    private bool IsActiveSource(ContractSource entry) => IsActiveSource(entry.Source);

    private bool IsActiveSource(CardModel source) => MonsterFieldService.IsOnField(source)
        && SharedMonsterField.Contains(Owner?.Player, source.Owner);

    private sealed record ContractSource(CardModel Source, int Count, int EnergyGain, int DrawReduction);
}

public class SinkingLandPower : ThermalVortexPower, IMonsterFieldCapacityModifier
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public int MonsterFieldCapacityBonus => -Math.Max(0, Amount);
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() =>
        SharedMonsterField.GetMembers(Owner?.Player).Count <= 1;
}

public class DimensionalExpansionPower : ThermalVortexPower, IMonsterFieldCapacityModifier
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public int MonsterFieldCapacityBonus => Math.Max(0, Amount);
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() =>
        SharedMonsterField.GetMembers(Owner?.Player).Count <= 1;
}

public class OverloadedSummonSlotPower : ThermalVortexPower, IMonsterFieldCapacityModifier
{
    internal const int SlotsToDestroyAtTurnEnd = 3;
    private List<int> _slotGrants = [];
    private int _resolvedGrants;
    private int _destroyedLegalSlots;
    private int _transferredSlotLoss;
    private bool _isResolving;
    private bool _isTransferringLoss;
    private int _transferBaseline;
    private int _transferLimit;

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public int MonsterFieldCapacityBonus =>
        UntransferredCapacityBonus + ObservedTransfer;
    internal int PendingResolutionCount => Math.Max(0, _slotGrants.Count - _resolvedGrants);

    protected override IEnumerable<MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar> CanonicalVars
    {
        get
        {
            foreach (var variable in base.CanonicalVars)
                yield return variable;

            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar("PendingResolutions", 0);
        }
    }

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _slotGrants = [.. _slotGrants];
        _transferredSlotLoss += ObservedTransfer;
        _isTransferringLoss = false;
        _isResolving = false;
    }

    internal void RegisterGrant(int slots)
    {
        if (slots <= 0)
            return;

        _slotGrants.Add(slots);
        RefreshPendingResolutions();
    }

    private int UntransferredCapacityBonus =>
        Math.Max(0, Amount) - _destroyedLegalSlots + _transferredSlotLoss;

    // While the persistent power is being applied, native callbacks can read
    // capacity. Offset only the loss already present there, so they never see
    // both this pending reduction and its persistent replacement at once.
    private int ObservedTransfer => _isTransferringLoss
        ? Math.Clamp(
            (Owner?.GetPower<SinkingLandPower>()?.Amount ?? 0) - _transferBaseline,
            0,
            _transferLimit)
        : 0;

    private bool IsStillApplied =>
        ReferenceEquals(Owner?.GetPower<OverloadedSummonSlotPower>(), this);

    private void RefreshPendingResolutions()
    {
        var pending = DynamicVars["PendingResolutions"];
        pending.BaseValue = PendingResolutionCount;
        pending.ResetToBase();
        InvokeDisplayAmountChanged();
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext ctx, CombatSide combatSide, IEnumerable<Creature> creatures)
    {
        if (Owner?.Player is not { } player
            || combatSide != Owner.Side
            || !creatures.Contains(Owner)
            || _isResolving
            || !IsStillApplied)
            return;

        await using var stage = MonsterSummonEffects.BeginBoardChange(player.Creature.CombatState, ctx);
        _isResolving = true;
        try
        {
            while (IsStillApplied)
            {
                while (_resolvedGrants < _slotGrants.Count)
                {
                    var capacity = MonsterFieldService.GetDisplayCapacity(player);
                    var monsters = SharedMonsterField.GetMonsters(player);
                    var visibleSlots = Math.Max(capacity, monsters.Count);
                    var firstDestroyedSlot = Math.Max(0, visibleSlots - SlotsToDestroyAtTurnEnd);
                    // Empty slots occupy the right edge too. Capture the cards
                    // before changing capacity or running any leave callbacks.
                    var targets = monsters.Skip(firstDestroyedSlot).Reverse().ToList();

                    _resolvedGrants++;
                    _destroyedLegalSlots += Math.Min(SlotsToDestroyAtTurnEnd, capacity);
                    RefreshPendingResolutions();
                    Flash();
                    await MonsterFieldHealthService.DestroyMonsters(ctx, targets, this);
                    if (!IsStillApplied)
                        return;
                }

                var lossToTransfer = Math.Max(0, -UntransferredCapacityBonus);
                if (lossToTransfer > 0)
                {
                    _transferBaseline = Owner.GetPower<SinkingLandPower>()?.Amount ?? 0;
                    _transferLimit = lossToTransfer;
                    _isTransferringLoss = true;
                    try
                    {
                        await ThermalVortexCommandCompat.ApplyPower<SinkingLandPower>(
                            ctx, Owner, lossToTransfer, Owner, null, false);
                    }
                    finally
                    {
                        _transferredSlotLoss += ObservedTransfer;
                        _isTransferringLoss = false;
                    }

                    if (!IsStillApplied)
                        return;

                    // A prevented or partial application must not restore
                    // destroyed slots when this temporary power is removed.
                    if (UntransferredCapacityBonus < 0)
                        return;
                }

                // Leave/power callbacks may have played another copy. Its
                // registration belongs to the same turn-end resolution.
                if (_resolvedGrants < _slotGrants.Count)
                    continue;

                await PowerCmd.Remove(this);
                return;
            }
        }
        finally
        {
            _isResolving = false;
        }
    }
}

public class SharedFatePower : ThermalVortexPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

public class DarkDuelPower : ThermalVortexPower
{
    private Dictionary<CardModel, int> _expirationTurns = new(new ReferenceComparer<CardModel>());
    private HashSet<CardModel> _expiringMonsters = new(new ReferenceComparer<CardModel>());

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _expirationTurns = new(_expirationTurns, new ReferenceComparer<CardModel>());
        _expiringMonsters = new(new ReferenceComparer<CardModel>());
    }

    internal bool ProtectsCurrentBoard(CardModel monster) =>
        Owner is { IsAlive: true, Player: { } player }
        && ReferenceEquals(Owner.GetPower<DarkDuelPower>(), this)
        && SharedMonsterField.Contains(player, monster.Owner);

    internal bool TryProtectMonster(CardModel monster)
    {
        // Resolving an expired death must not grant the same monster a new
        // grace period through shared-health or native revival callbacks.
        if (_expiringMonsters.Contains(monster) || !ProtectsCurrentBoard(monster)
            || Owner.Player.PlayerCombatState is not { } combatState)
            return false;

        _expirationTurns.TryAdd(monster, combatState.TurnNumber + 1);
        return true;
    }

    internal void ForgetMonster(CardModel monster) => _expirationTurns.Remove(monster);

    internal Task ExpireAllProtection(PlayerChoiceContext ctx) => Expire(ctx, _expirationTurns.Keys.ToArray());

    public override Task AfterRemoved(Creature oldOwner) => ExpireAllProtection(new AutomaticPlayerChoiceContext());

    public override Task AfterSideTurnEnd(PlayerChoiceContext ctx, CombatSide combatSide, IEnumerable<Creature> creatures)
    {
        if (Owner?.Player?.PlayerCombatState is not { } combatState || combatSide != Owner.Side
            || !creatures.Contains(Owner))
            return Task.CompletedTask;

        var expired = _expirationTurns
            .Where(entry => entry.Value <= combatState.TurnNumber)
            .Select(entry => entry.Key)
            .ToArray();
        if (expired.Length > 0)
            Flash();
        return Expire(ctx, expired);
    }

    private async Task Expire(PlayerChoiceContext ctx, IReadOnlyList<CardModel> expired)
    {
        if (expired.Count == 0)
            return;

        _expiringMonsters.UnionWith(expired);
        foreach (var monster in expired)
            _expirationTurns.Remove(monster);
        try
        {
            await MonsterFieldHealthService.ExpireZeroHealthProtection(ctx, expired, this);
        }
        finally
        {
            _expiringMonsters.ExceptWith(expired);
        }
    }
}

internal enum RaTransitionTarget
{
    Phoenix,
    Ra
}

public class RaTransitionPower : ThermalVortexPower, IMonsterFieldLeaveResolvedListener
{
    private List<RaTransitionEntry> _entries = [];

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    internal bool HasPhoenixTransition => HasPendingTransition(RaTransitionTarget.Phoenix);
    internal bool HasRaTransition => HasPendingTransition(RaTransitionTarget.Ra);

    internal IReadOnlyList<int> SpherePreviewUpgradeLevels =>
        _entries
            .Where(entry => entry.Target == RaTransitionTarget.Phoenix
                && MonsterFieldService.IsOnField(entry.Source))
            .Select(entry => MonsterIdentity.GetEffectiveCard(entry.Source))
            .OfType<WingedDragonOfRaSphereMode>()
            .Select(sphere => sphere.CurrentUpgradeLevel)
            .Distinct()
            .OrderBy(level => level)
            .ToArray();

    private bool HasPendingTransition(RaTransitionTarget target) =>
        _entries.Any(entry => entry.Target == target && MonsterFieldService.IsOnField(entry.Source));

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _entries = [.. _entries];
    }

    internal void Bind(CardModel source, RaTransitionTarget target)
    {
        if (source?.Owner?.PlayerCombatState is not { } state || !ReferenceEquals(source.Owner.Creature, Owner)
            || !MonsterFieldService.IsOnField(source) || MonsterSummonEffects.IsStageReplay(source))
            return;

        _entries.RemoveAll(entry => ReferenceEquals(entry.Source, source));
        _entries.Add(new RaTransitionEntry(source, target, state.TurnNumber + 1));
    }

    internal async Task TransferPendingSource(PlayerChoiceContext ctx, CardModel source, Player recipient)
    {
        if (_entries.FirstOrDefault(entry => ReferenceEquals(entry.Source, source)) is not { } pending)
            return;

        var target = recipient.Creature.GetPower<RaTransitionPower>()
            ?? await ThermalVortexCommandCompat.ApplyPower<RaTransitionPower>(
                ctx, recipient.Creature, 1, recipient.Creature, source, false);
        if (target is null || recipient.PlayerCombatState is not { } recipientState
            || !ReferenceEquals(source.Owner, recipient) || !MonsterFieldService.IsOnField(source))
            return;

        if (_entries.RemoveAll(item => ReferenceEquals(item, pending)) == 0)
            return;
        target._entries.RemoveAll(entry => ReferenceEquals(entry.Source, source));
        target._entries.Add(pending with { DueTurn = recipientState.TurnNumber + 1 });
        if (_entries.Count == 0 && ReferenceEquals(Owner.GetPower<RaTransitionPower>(), this))
            await PowerCmd.Remove(this);
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner)
            return;

        _entries.RemoveAll(entry => !MonsterFieldService.IsOnField(entry.Source)
            || !ReferenceEquals(entry.Source.Owner, player)
            || !(entry.Target == RaTransitionTarget.Phoenix
                ? MonsterIdentity.Matches<WingedDragonOfRaSphereMode>(entry.Source)
                : MonsterIdentity.Matches<WingedDragonOfRaPhoenix>(entry.Source)));
        var turn = player.PlayerCombatState.TurnNumber;
        var isOperationValid = MonsterFieldService.CaptureMaterialUseValidity(player);
        foreach (var entry in _entries.Where(entry => entry.DueTurn <= turn).ToArray())
        {
            var sameEntry = MonsterFieldService.CaptureSharedFieldTarget(player, entry.Source);
            bool CanTransform() => isOperationValid() && sameEntry() && ReferenceEquals(entry.Source.Owner, player)
                && _entries.Any(pending => ReferenceEquals(pending, entry));
            if (!CanTransform())
                continue;

            Flash();
            var transformed = await Transform(ctx, player, entry, CanTransform, isOperationValid);
            if (transformed || !sameEntry())
                _entries.RemoveAll(pending => ReferenceEquals(pending, entry));
        }

        if (_entries.Count == 0 && ReferenceEquals(Owner.GetPower<RaTransitionPower>(), this))
            await PowerCmd.Remove(this);
    }

    public async Task AfterMonsterLeftFieldResolved(PlayerChoiceContext ctx, MonsterFieldLeaveEvent leaveEvent)
    {
        if (!MonsterFieldService.IsOnField(leaveEvent.Card)
            && _entries.RemoveAll(entry => ReferenceEquals(entry.Source, leaveEvent.Card)) > 0
            && _entries.Count == 0 && ReferenceEquals(Owner.GetPower<RaTransitionPower>(), this))
            await PowerCmd.Remove(this);
    }

    private static async Task<bool> Transform(PlayerChoiceContext ctx, Player player, RaTransitionEntry entry,
        Func<bool> canTransform, Func<bool> isOperationValid)
    {
        await using var stage = MonsterSummonEffects.BeginBoardChange(player.Creature.CombatState, ctx);
        var previousIndex = -1;
        var exhausted = false;

        CardModel next = entry.Target switch
        {
            RaTransitionTarget.Phoenix => ThermalVortexGeneratedCards.CreateGeneratedCard<WingedDragonOfRaPhoenix>(player),
            RaTransitionTarget.Ra => ThermalVortexGeneratedCards.CreateGeneratedCard<WingedDragonOfRa>(player),
            _ => null
        };
        if (next is null)
            return false;

        var played = false;
        CyberDevourState.CombatGrowthTransfer growthTransfer = null;
        try
        {
            played = await EffectTargeting.PlayImmediately(
                ctx,
                player,
                next,
                replacementSource: entry.Source,
                prepare: async () =>
                {
                    previousIndex = SharedMonsterField.GetMonsters(player)
                        .ToList().FindIndex(card => ReferenceEquals(card, entry.Source));
                    growthTransfer = CyberDevourState.BeginCombatGrowthTransfer(entry.Source, next);
                    exhausted = await MonsterFieldService.TryPayMaterial(
                        ctx, entry.Source, PileType.Exhaust, entry.Source, MonsterFieldLeaveReason.Exhaust,
                        canTransform, isOperationValid);
                    if (!exhausted || !isOperationValid() || !growthTransfer.SourceDeparted)
                        return;
                    next.SetToFreeThisTurn();
                    await ThermalVortexCommandCompat.AddGeneratedCardToCombat(
                        next,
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
            growthTransfer?.Dispose();
            if (growthTransfer?.Committed != true && MonsterFieldService.IsOnField(entry.Source))
                await CyberDevourState.SynchronizePersistentEffects(ctx, entry.Source);
            if (!played && growthTransfer?.Committed != true)
                await EffectTargeting.RemoveUncommittedTransientCard(next);
        }

        if (growthTransfer?.Committed != true)
            return false;

        if (!MonsterFieldService.IsOnField(next))
            return true;

        if (previousIndex >= 0)
        {
            var monsters = SharedMonsterField.GetMonsters(player).ToList();
            var currentIndex = monsters.FindIndex(card => ReferenceEquals(card, next));
            if (currentIndex >= 0 && currentIndex != previousIndex)
                await MonsterFieldService.MoveMonsterByCardEffect(ctx, player, currentIndex, previousIndex);
        }

        return true;
    }

    private sealed record RaTransitionEntry(CardModel Source, RaTransitionTarget Target, int DueTurn);
}
