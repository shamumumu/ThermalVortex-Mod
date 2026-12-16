using BaseLib.Patches.Content;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using System.Runtime.CompilerServices;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.MonsterField;

internal static class MonsterFieldService
{
    public const int BaseCapacity = 3;

    private static readonly HashSet<CardModel> PendingFieldCards =
        new(new ReferenceComparer<CardModel>());
    private static readonly Dictionary<CardModel, PlacementReservation> ReservedPlacements =
        new(new ReferenceComparer<CardModel>());
    private static readonly Dictionary<CardModel, long> FieldOrderReservations = new(new ReferenceComparer<CardModel>());
    private static readonly Dictionary<Player, int> TemporaryCapacityBonuses = [];
    private static readonly Dictionary<Player, int> VisualMutationDepths = new(new ReferenceComparer<Player>());
    private static readonly Dictionary<Player, int> ManualRepositionUnlocks = [];
    private static readonly ConditionalWeakTable<CardPile, object> AttachedPiles = new();
    private static readonly HashSet<CardPile> NormalizingPiles = new(new ReferenceComparer<CardPile>());
    private static readonly HashSet<CardModel> TransferringFieldControl = new(new ReferenceComparer<CardModel>());
    private static readonly Dictionary<CardModel, Player> FieldTransferSources = new(new ReferenceComparer<CardModel>());
    private static long NextFieldOrder;

    internal static event Action<Player> VisualMutationCompleted;

    public static bool IsFieldMonster(CardModel card) =>
        card is MonsterCard or XyzMonsterCard;

    internal static void ResetAll()
    {
        MonsterFieldUpgradeLockService.ResetCombat();
        SharedMonsterField.Reset();
        MonsterSummonEffects.Reset();
        PendingFieldCards.Clear();
        ReservedPlacements.Clear();
        FieldOrderReservations.Clear();
        TemporaryCapacityBonuses.Clear();
        VisualMutationDepths.Clear();
        ManualRepositionUnlocks.Clear();
        AttachedPiles.Clear();
        NormalizingPiles.Clear();
        TransferringFieldControl.Clear();
        FieldTransferSources.Clear();
        NextFieldOrder = 0;
    }

    public static bool IsOnField(CardModel card) =>
        card?.Pile?.Type == MonsterFieldPile.FieldPileType;

    internal static Func<bool> CaptureMaterialUseValidity(Player player)
    {
        var creature = player?.Creature;
        var combatState = creature?.CombatState;
        var playerCombatState = player?.PlayerCombatState;
        var manager = CombatManager.Instance;
        return () => combatState is not null
            && playerCombatState is not null
            && ReferenceEquals(player?.Creature, creature)
            && ReferenceEquals(creature?.CombatState, combatState)
            && ReferenceEquals(player?.PlayerCombatState, playerCombatState)
            && ReferenceEquals(CombatManager.Instance, manager)
            && manager is { IsInProgress: true, IsOverOrEnding: false }
            && creature?.IsAlive == true;
    }

    public static bool CanBeAttackTarget(CardModel card) =>
        !CyberDevourState.PreventsEnemyAttackTarget(card)
        && (card is not IMonsterFieldAttackTargetRule rule || rule.CanBeAttackTarget);

    public static bool CanPlaceOnField(CardModel card) =>
        CanPlaceOnFieldAfterRemoving(card, Array.Empty<CardModel>());

    internal static bool CanNormalSummonOnField(CardModel card) =>
        CanPlaceOnField(card);

    internal static int GetRequiredFieldDeparturesForPlacement(CardModel card)
    {
        if (!IsFieldMonster(card) || IsOnField(card))
            return 0;

        var player = TryGetOwner(card);
        if (player?.PlayerCombatState is null)
            return 0;

        if (IsCapacityLimitIgnored(player))
            return 0;

        return Math.Max(0, CountOccupiedSlots(player, card) - GetCapacity(player) + 1);
    }

    internal static bool CanPlaceOnFieldAfterRemoving(
        CardModel card,
        IEnumerable<CardModel> removedCards)
    {
        if (!IsFieldMonster(card) || IsOnField(card))
            return true;

        var player = TryGetOwner(card);
        return player?.PlayerCombatState is null
            || CanPlaceOnFieldAfterRemoving(player, removedCards, card);
    }

    internal static bool CanPlaceOnFieldAfterRemoving(
        Player player,
        IEnumerable<CardModel> removedCards) =>
        player?.PlayerCombatState is null
        || CanPlaceOnFieldAfterRemoving(player, removedCards, null);

    private static bool CanPlaceOnFieldAfterRemoving(
        Player player,
        IEnumerable<CardModel> removedCards,
        CardModel except)
    {
        var fieldMonsters = SharedMonsterField.GetMonsters(player);
        var projectedRemovals = (removedCards ?? Array.Empty<CardModel>())
            .Where(card => card is not null && fieldMonsters.Any(field => ReferenceEquals(field, card)))
            .ToHashSet(new ReferenceComparer<CardModel>());

        if (IsCapacityLimitIgnored(player))
            return true;

        if (except is not null && ReservedPlacements.TryGetValue(except, out var placement)
            && placement.IsReplacingCurrentSource)
            projectedRemovals.Add(placement.Source);

        return CountOccupiedSlots(player, except) - projectedRemovals.Count < GetCapacity(player);
    }

    public static async Task<bool> SpecialSummon(
        PlayerChoiceContext ctx,
        CardModel card,
        AbstractModel source)
    {
        if (!IsFieldMonster(card) || card.HasBeenRemovedFromState || IsOnField(card)
            || !CaptureMaterialUseValidity(TryGetOwner(card))() || !CanPlaceOnField(card))
            return false;

        await using var stage = MonsterSummonEffects.BeginBoardChange(card.Owner?.Creature?.CombatState, ctx);
        using var resolution = MillenniumResolution.EnterSummon(ctx, card);
        var entered = false;
        void MarkEntered(MonsterFieldEnterEvent enterEvent)
        {
            if (ReferenceEquals(enterEvent.Card, card))
                entered = true;
        }
        MonsterFieldEventService.MonsterEnteredVisual += MarkEntered;
        MonsterFieldUpgradeLockService.BeginAwaitingFieldEntry(card);
        MarkPending(card);
        try
        {
            await CardPileCmd.Add(card, MonsterFieldPile.FieldPileType, CardPilePosition.Top, source, false);
            entered |= IsOnField(card);
            UnmarkPending(card, keepFieldOrderReservation: IsOnField(card));
            await resolution.Complete();
            return entered;
        }
        finally
        {
            MonsterFieldEventService.MonsterEnteredVisual -= MarkEntered;
            MonsterSummonEffects.ClearPreparation(card);
            if (!IsOnField(card))
                MonsterFieldUpgradeLockService.CancelAwaitingFieldEntry(card);
            UnmarkPending(card, keepFieldOrderReservation: IsOnField(card));
        }
    }

    public static async Task<bool> SpecialSummonFor(
        PlayerChoiceContext ctx,
        CardModel card,
        Player recipient,
        AbstractModel source,
        Creature summonDamageTarget = null)
    {
        var previousOwner = TryGetOwner(card);
        if (!CanTransferTo(previousOwner, recipient) || GetPile(recipient) is null || !IsFieldMonster(card) || IsOnField(card)
            || (ReferenceEquals(previousOwner, recipient) ? !CanPlaceOnField(card) : IsFull(recipient)))
            return false;

        MonsterSummonEffects.PrepareDirectSummon(card, recipient, summonDamageTarget);
        if (ReferenceEquals(card.Owner, recipient))
            return await SpecialSummon(ctx, card, source);

        await using var stage = MonsterSummonEffects.BeginBoardChange(recipient.Creature.CombatState, ctx);
        using var entryContext = MillenniumResolution.EnterTransferredSummon(ctx, card);
        using var visualMutation = BeginVisualMutation(SharedMonsterField.GetMembers(previousOwner)
            .Concat(SharedMonsterField.GetMembers(recipient)));
        MonsterFieldUpgradeLockService.BeginAwaitingFieldEntry(card);
        var entered = false;
        void MarkEntered(MonsterFieldEnterEvent entry) => entered |= ReferenceEquals(entry.Card, card);
        MonsterFieldEventService.MonsterEnteredVisual += MarkEntered;
        try
        {
            await GiveToField(card, previousOwner, recipient, source);
            return entered;
        }
        finally
        {
            MonsterFieldEventService.MonsterEnteredVisual -= MarkEntered;
            MonsterSummonEffects.ClearPreparation(card);
            if (!IsOnField(card))
                MonsterFieldUpgradeLockService.CancelAwaitingFieldEntry(card);
        }
    }

    public static async Task<bool> TransferFieldControl(
        PlayerChoiceContext ctx,
        CardModel card,
        Player recipient,
        AbstractModel source)
    {
        var previousOwner = TryGetOwner(card);
        if (!CanTransferTo(previousOwner, recipient) || GetPile(recipient) is null || !IsOnField(card)
            || !ReferenceEquals(card.Pile, GetPile(previousOwner)) || ReferenceEquals(previousOwner, recipient))
            return false;

        var alreadyShared = SharedMonsterField.Contains(previousOwner, recipient);
        if (!alreadyShared && IsFull(recipient))
            return false;

        var order = alreadyShared ? SharedMonsterField.GetMonsters(recipient).ToArray() : null;
        if (!TransferringFieldControl.Add(card))
            return false;

        await using var stage = MonsterSummonEffects.BeginBoardChange(recipient.Creature.CombatState, ctx);
        using var suppress = MonsterSummonEffects.SuppressSummonEffects(card);
        using var mutation = BeginVisualMutation(SharedMonsterField.GetMembers(previousOwner)
            .Concat(SharedMonsterField.GetMembers(recipient)));
        try
        {
            var moved = await GiveToField(card, previousOwner, recipient, source);
            if (ReferenceEquals(card.Owner, recipient) && IsOnField(card))
            {
                MonsterSummonEffects.RegisterPassiveReplay(card, recipient);
                if (card is ChaosPhantom phantom)
                    phantom.ReassignCopiedController(recipient);
                if (order is not null)
                    SharedMonsterField.TryApplyOrder(recipient, order);
                await MonsterFieldOngoingEffects.AfterControlTransfer(ctx, card, previousOwner, recipient);
                await MonsterFieldHealthService.ReconcileZeroHealthProtection(ctx, card);
            }
            return moved;
        }
        finally
        {
            TransferringFieldControl.Remove(card);
        }
    }

    internal static bool IsTransferringFieldControl(CardModel card) => TransferringFieldControl.Contains(card);

    private static bool CanTransferTo(Player previous, Player recipient) =>
        previous?.PlayerCombatState is not null && recipient?.PlayerCombatState is not null
        && recipient.Creature is { IsAlive: true, CombatState: { } combat }
        && ReferenceEquals(previous.Creature?.CombatState, combat)
        && CombatManager.Instance is { IsInProgress: true, IsOverOrEnding: false };

    private static async Task<bool> GiveToField(CardModel card, Player previous, Player recipient, AbstractModel source)
    {
        if (!FieldTransferSources.TryAdd(card, previous))
            return false;

        try
        {
            return await GiveToPile(card, previous, recipient, MonsterFieldPile.FieldPileType, source);
        }
        finally
        {
            FieldTransferSources.Remove(card);
            SharedMonsterField.RecordControlTransfer(previous, card);
        }
    }

    internal static Task<bool> TransferCombatCard(
        PlayerChoiceContext ctx, CardModel card, Player recipient, PileType destination, AbstractModel source)
    {
        var previous = TryGetOwner(card);
        return destination is PileType.Hand or PileType.Discard
            && card?.Pile?.IsCombatPile == true && !IsOnField(card)
            && !ReferenceEquals(previous, recipient) && CanTransferTo(previous, recipient)
            ? GiveToPile(card, previous, recipient, destination, source)
            : Task.FromResult(false);
    }

    private static async Task<bool> GiveToPile(
        CardModel card, Player previous, Player recipient, PileType destination, AbstractModel source)
    {
        var previousPile = card.Pile;
        var previousIndex = previousPile?.Cards.ToList().FindIndex(candidate => ReferenceEquals(candidate, card)) ?? -1;
        var requestedPile = destination.GetPile(recipient);
        var fallbackDiscard = destination == PileType.Hand ? PileType.Discard.GetPile(recipient) : null;
        var committed = false;
        void ObserveAdd(CardModel added) => committed |= ReferenceEquals(added, card);
        if (requestedPile is null)
            return false;

        var king = previousPile?.Type == PileType.Exhaust ? previous.GetRelic<TheKingBearsIt>() : null;
        var reconcile = king?.BeginTransfer(card) == true;
        requestedPile.CardAdded += ObserveAdd;
        if (fallbackDiscard is not null)
            fallbackDiscard.CardAdded += ObserveAdd;
        try
        {
            ThermalVortex.ThermalVortexCode.Patches.TransferredCardPlayPatch.Track(card);
            await CardPileCmd.GiveToAnotherPlayer(card, recipient, destination, CardPilePosition.Bottom, source);
            return committed || (ReferenceEquals(card.Owner, recipient)
                && (ReferenceEquals(card.Pile, requestedPile) || fallbackDiscard is not null && ReferenceEquals(card.Pile, fallbackDiscard)));
        }
        finally
        {
            requestedPile.CardAdded -= ObserveAdd;
            if (fallbackDiscard is not null)
                fallbackDiscard.CardAdded -= ObserveAdd;

            try
            {
                if (!committed && ReferenceEquals(card.Owner, recipient) && card.Pile is null && !card.HasBeenRemovedFromState
                    && previous.Creature?.CombatState is { } combat
                    && ReferenceEquals(recipient.Creature?.CombatState, combat)
                    && CombatManager.Instance is { IsInProgress: true, IsOverOrEnding: false })
                {
                    card.GiveToAnotherPlayer(previous);
                    if (previousIndex >= 0 && previousPile is not null)
                        previousPile.AddInternal(card, Math.Min(previousIndex, previousPile.Cards.Count), false);
                }
            }
            finally
            {
                if (reconcile)
                    await king.FinishTransfer(card, previousPile);
            }
        }
    }

    public static Task AfterExhaustSettlement(CardModel card, Func<Task> action) =>
        MonsterSummonEffects.AfterExhaustSettlement(card, action);

    public static void MarkPending(CardModel card)
    {
        if (!IsFieldMonster(card))
            return;

        PendingFieldCards.Add(card);
        EnsureExistingFieldOrders(card);
        EnsureFieldOrder(card);
        SharedMonsterField.RecordEntry(TryGetOwner(card), card);
        Vfx.DuelFieldMotionVfx.Reserve(card);
    }

    internal static bool IsPending(CardModel card) =>
        card is not null && PendingFieldCards.Contains(card);

    // Only native plays whose destination is already fixed can still land
    // without another capacity check. Ignore previews and replacement slots.
    internal static IEnumerable<CardModel> GetPendingFieldPlays(Player player) =>
        ReservedPlacements.Where(pair => pair.Key.Pile?.Type == PileType.Play
            && !pair.Value.IsReplacingCurrentSource
            && SharedMonsterField.Contains(player, TryGetOwner(pair.Key)))
            .Select(pair => pair.Key);

    // The native wrapper caches the result pile before BeforeCardPlayed, then
    // commits it after all plays and listeners. Protect that physical slot
    // without exposing a monster to effects until its own summon step.
    internal static IDisposable ReservePlacement(CardModel card, CardModel source = null)
    {
        if (!IsFieldMonster(card) || IsOnField(card) || ReservedPlacements.ContainsKey(card))
            return NoopDisposable.Instance;

        var placement = new PlacementReservation(card, source);
        ReservedPlacements.Add(card, placement);
        return placement;
    }

    private sealed class PlacementReservation(CardModel card, CardModel source) : IDisposable
    {
        private readonly Func<bool> _sameSource = source is null ? null : CaptureSharedFieldTarget(card.Owner, source);
        internal CardModel Source { get; } = source;
        internal bool IsReplacingCurrentSource => _sameSource?.Invoke() == true;

        public void Dispose()
        {
            if (ReservedPlacements.TryGetValue(card, out var current) && ReferenceEquals(current, this))
                ReservedPlacements.Remove(card);
        }
    }

    public static void UnmarkPending(CardModel card, bool keepFieldOrderReservation = false)
    {
        if (card is null)
            return;

        PendingFieldCards.Remove(card);
        if (!keepFieldOrderReservation)
        {
            ReservedPlacements.Remove(card);
            FieldOrderReservations.Remove(card);
            if (!IsOnField(card))
                SharedMonsterField.RecordDeparture(TryGetOwner(card), card);
        }
    }

    internal static IEnumerable<CardModel> GetPersonalSlots(Player player) =>
        GetMonsters(player).Concat(PendingFieldCards.Where(card => ReferenceEquals(TryGetOwner(card), player)))
            .Distinct(new ReferenceComparer<CardModel>()).OrderBy(GetFieldOrder);

    public static IReadOnlyList<CardModel> GetMonsters(Player player) =>
        GetPile(player)?.Cards.Where(IsFieldMonster).ToList() ?? [];

    /// <summary>
    /// Returns the committed monster sequence intended for presentation.  UI
    /// callers use this entry point so rule-only projections can remain an
    /// implementation detail of placement checks.
    /// </summary>
    public static IReadOnlyList<CardModel> GetDisplayMonsters(Player player) =>
        SharedMonsterField.GetMonsters(player);

    internal static bool HasFieldOrPendingMonsterForPreview<T>(Player player)
        where T : CardModel =>
        HasFieldOrPendingMonster<T>(player);

    public static bool HasFieldOrPendingMonster<T>(Player player)
        where T : CardModel
        => GetFieldOrPendingMonsters(player).Any(MatchesMonsterIdentity<T>);

    internal static int CountFieldOrPendingMonsters(Player player, CardModel except) =>
        CountFieldAndPending(player, except);

    internal static int CountFieldOrPendingMonstersForPreview(Player player, CardModel except) =>
        CountFieldAndPending(player, except);

    private static bool MatchesMonsterIdentity<T>(CardModel card) where T : CardModel
        => MonsterIdentity.Matches<T>(card);

    public static int Count(Player player) => GetMonsters(player).Count;

    public static bool IsFull(Player player) =>
        player?.PlayerCombatState is not null
        && !IsCapacityLimitIgnored(player)
        && CountOccupiedSlots(player, null) >= GetCapacity(player);

    public static bool IsCapacityLimitIgnored(Player player) =>
        player?.Creature?.HasPower<LimiterRemovalPower>() == true;

    public static int GetVisibleSlotCount(Player player) =>
        Math.Max(GetDisplayCapacity(player), GetDisplayMonsters(player).Count);

    public static int GetCapacity(Player player) =>
        GetGroupCapacity(player, includeTemporaryBonuses: true);

    /// <summary>
    /// Capacity represented by persistent combat state. Temporary bonuses are
    /// rule projections used to validate replacements before their source has
    /// left the field; exposing them would create phantom UI slots.
    /// </summary>
    public static int GetDisplayCapacity(Player player) =>
        GetGroupCapacity(player, includeTemporaryBonuses: false);

    private static int GetGroupCapacity(Player player, bool includeTemporaryBonuses) =>
        player is null ? BaseCapacity : Math.Max(0, SharedMonsterField.GetMembers(player)
            .Sum(member => CalculateCapacity(member, includeTemporaryBonuses)));

    private static int CalculateCapacity(Player player, bool includeTemporaryBonuses)
    {
        var capacity = BaseCapacity;

        var creature = player?.Creature;
        if (creature is not null)
        {
            capacity += creature.Powers
                .OfType<IMonsterFieldCapacityModifier>()
                .Sum(modifier => modifier.MonsterFieldCapacityBonus);
        }

        if (player?.Relics is not null)
        {
            capacity += player.Relics
                .OfType<IMonsterFieldCapacityModifier>()
                .Sum(modifier => modifier.MonsterFieldCapacityBonus);
        }

        if (includeTemporaryBonuses
            && player is not null
            && TemporaryCapacityBonuses.TryGetValue(player, out var temporaryBonus))
        {
            capacity += temporaryBonus;
        }

        return capacity;
    }

    public static int GetCapacity(Creature creature) => GetCapacity(creature?.Player);

    public static Task SendToDiscard(IEnumerable<CardModel> cards, AbstractModel source) =>
        SendToDiscard(null, cards, source, MonsterFieldLeaveReason.FusionMaterial);

    public static Task SendToDiscard(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> cards,
        AbstractModel source,
        MonsterFieldLeaveReason reason) =>
        SendToDiscardIf(ctx, cards, source, reason, null);

    // Damage queues must still refer to the same field incarnation after
    // earlier deaths and leaving callbacks have finished.
    internal static async Task SendToDiscardIf(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> cards,
        AbstractModel source,
        MonsterFieldLeaveReason reason,
        Func<CardModel, bool> canLeave,
        Action<CardModel> onDeparted = null)
    {
        var cardList = cards?.ToList() ?? [];
        var isMaterialUseValid = CaptureMaterialUseValidity(cardList, reason, source);
        await using var stage = MonsterSummonEffects.BeginBoardChange(FindCombat(cardList), ctx);
        using var visualMutation = BeginVisualMutation(cardList.Where(IsOnField));
        foreach (var card in cardList)
        {
            if (isMaterialUseValid?.Invoke() == false)
                return;

            if (canLeave?.Invoke(card) == false)
                continue;

            await using var settlement = MonsterSummonEffects.BeginExhaustSettlement(card);
            var wasOnField = IsOnField(card);
            if (!wasOnField)
            {
                if (IsFieldMonster(card) && isMaterialUseValid is not null)
                {
                    var offFieldExhaustInsteadOfDiscard = ShouldExhaustInsteadOfDiscard(card);
                    await ResolveOffFieldMaterialUse(
                        ctx,
                        card,
                        source,
                        reason,
                        isMaterialUseValid,
                        () => SendUsedCardToDiscardOrExhaust(
                            ctx, card, source, offFieldExhaustInsteadOfDiscard));
                }

                continue;
            }

            var isPhoenix = PhoenixRevivalPower.IsPhoenix(card);
            using var copyLeave = ChaosPhantom.BeginFieldLeave(card);
            MonsterFieldHealthService.RememberCopyMaxHp(card);
            // Capture the result before leave listeners run. A card that was
            // marked to exhaust when it was used must not fall back to discard
            // if a listener changes its transient state during resolution.
            var exhaustInsteadOfDiscard = reason != MonsterFieldLeaveReason.Transformation
                && ShouldExhaustInsteadOfDiscard(card);
            var health = MonsterFieldHealthService.PeekHealth(card);
            var leaveEvent = new MonsterFieldLeaveEvent(card, health, reason, source);
            await MonsterFieldEventService.NotifyMonsterLeavingField(
                ctx,
                leaveEvent,
                canLeave is null ? null : () => canLeave(card));
            if (isMaterialUseValid?.Invoke() == false)
                return;

            if (canLeave?.Invoke(card) == false)
                continue;

            UnmarkPending(card);
            var departingPile = card.Pile;
            var phoenixKilled = isPhoenix && (reason == MonsterFieldLeaveReason.BattleDestroyed
                || reason == MonsterFieldLeaveReason.FieldClear && health.CurrentHp <= 0);
            var departed = false;
            void RecordDeparture(CardModel removed)
            {
                if (!ReferenceEquals(removed, card))
                    return;

                departed = true;
                onDeparted?.Invoke(card);
            }
            if (onDeparted is not null || phoenixKilled)
                departingPile.CardRemoved += RecordDeparture;
            try
            {
                await SendUsedCardToDiscardOrExhaust(
                    ctx,
                    card,
                    source,
                    exhaustInsteadOfDiscard);
            }
            finally
            {
                if (onDeparted is not null || phoenixKilled)
                    departingPile.CardRemoved -= RecordDeparture;
            }
            if (isMaterialUseValid?.Invoke() == false)
                return;

            var leftField = !IsOnField(card);
            if (leftField)
                MonsterFieldHealthService.Clear(card);

            if (departed && phoenixKilled && TryGetOwner(card)?.Creature?.IsAlive == true)
                await PhoenixRevivalPower.GrantIntangible(ResolveContext(ctx), card);

            if (leftField || isMaterialUseValid is not null)
                await MonsterFieldEventService.NotifyMonsterLeftFieldResolved(ctx, leaveEvent);
        }
    }

    /// <summary>
    /// Routes a used card to its result pile without publishing material-use
    /// or field-leave events. Material payments use the explicit reason on
    /// SendToDiscard so their own effects resolve as well.
    /// </summary>
    internal static Task SendUsedCardToDiscardOrExhaust(
        PlayerChoiceContext ctx,
        CardModel card,
        AbstractModel source) =>
        SendUsedCardToDiscardOrExhaust(
            ctx,
            card,
            source,
            ShouldExhaustInsteadOfDiscard(card));

    public static Task SendToDraw(IEnumerable<CardModel> cards, AbstractModel source) =>
        SendToDraw(null, cards, source, MonsterFieldLeaveReason.FusionMaterial, CardPilePosition.Top);

    public static async Task SendToDraw(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> cards,
        AbstractModel source,
        MonsterFieldLeaveReason reason,
        CardPilePosition position = CardPilePosition.Top,
        Func<XyzMonsterCard, Task> returnExtraDeckMaterial = null)
    {
        var cardList = cards?.ToList() ?? [];
        var isMaterialUseValid = CaptureMaterialUseValidity(cardList, reason, source);
        await using var stage = MonsterSummonEffects.BeginBoardChange(FindCombat(cardList), ctx);
        using var visualMutation = BeginVisualMutation(cardList.Where(IsOnField));
        foreach (var card in cardList)
        {
            if (isMaterialUseValid?.Invoke() == false)
                return;

            if (!IsFieldMonster(card))
                continue;

            await using var settlement = MonsterSummonEffects.BeginExhaustSettlement(card);
            var wasOnField = IsOnField(card);
            if (wasOnField)
            {
                using var copyLeave = ChaosPhantom.BeginFieldLeave(card);
                MonsterFieldHealthService.RememberCopyMaxHp(card);
                var health = MonsterFieldHealthService.PeekHealth(card);
                var leaveEvent = new MonsterFieldLeaveEvent(card, health, reason, source);
                await MonsterFieldEventService.NotifyMonsterLeavingField(
                    ctx,
                    leaveEvent);
                if (isMaterialUseValid?.Invoke() == false)
                    return;

                UnmarkPending(card);

                if (card is XyzMonsterCard fieldExtraMonster)
                    await MoveExtraDeckMaterial(fieldExtraMonster);
                else
                    await MoveToCombatPile(ctx, card, PileType.Draw, position, source);

                if (isMaterialUseValid?.Invoke() == false)
                    return;

                var leftField = !IsOnField(card);
                if (leftField)
                    MonsterFieldHealthService.Clear(card);

                if (leftField || isMaterialUseValid is not null)
                    await MonsterFieldEventService.NotifyMonsterLeftFieldResolved(ctx, leaveEvent);

                continue;
            }

            if (isMaterialUseValid is not null)
            {
                await ResolveOffFieldMaterialUse(
                    ctx,
                    card,
                    source,
                    reason,
                    isMaterialUseValid,
                    () => card is XyzMonsterCard offFieldExtraMonster
                        ? MoveExtraDeckMaterial(offFieldExtraMonster)
                        : CardPileCmd.Add(card, PileType.Draw, position, source, false));
            }
            else if (card is XyzMonsterCard extraMonster)
                await MoveExtraDeckMaterial(extraMonster);
            else
                await CardPileCmd.Add(card, PileType.Draw, position, source, false);
        }

        // Cyberload stages its Extra Deck material here without exhausting it.
        // The caller finalizes the virtual return only after this method has
        // completed both field and off-field resolved material effects.
        Task MoveExtraDeckMaterial(XyzMonsterCard card) =>
            returnExtraDeckMaterial is not null
                ? returnExtraDeckMaterial(card)
                : ExhaustIfNeeded(ctx, card);
    }

    public static Task SendToExhaust(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> cards,
            AbstractModel source) =>
        SendToExhaust(ctx, cards, source, MonsterFieldLeaveReason.Exhaust);

    public static async Task SendToExhaust(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> cards,
        AbstractModel source,
        MonsterFieldLeaveReason reason)
    {
        var cardList = cards?.ToList() ?? [];
        var isMaterialUseValid = CaptureMaterialUseValidity(cardList, reason, source);
        await using var stage = MonsterSummonEffects.BeginBoardChange(FindCombat(cardList), ctx);
        using var visualMutation = BeginVisualMutation(cardList.Where(IsOnField));
        foreach (var card in cardList)
        {
            if (isMaterialUseValid?.Invoke() == false)
                return;

            if (!IsFieldMonster(card))
                continue;

            await using var settlement = MonsterSummonEffects.BeginExhaustSettlement(card);
            var wasOnField = IsOnField(card);
            if (wasOnField)
            {
                using var copyLeave = ChaosPhantom.BeginFieldLeave(card);
                MonsterFieldHealthService.RememberCopyMaxHp(card);
                var health = MonsterFieldHealthService.PeekHealth(card);
                var leaveEvent = new MonsterFieldLeaveEvent(card, health, reason, source);
                await MonsterFieldEventService.NotifyMonsterLeavingField(
                    ctx,
                    leaveEvent);
                if (isMaterialUseValid?.Invoke() == false)
                    return;

                UnmarkPending(card);

                await ExhaustIfNeeded(ctx, card);
                if (isMaterialUseValid?.Invoke() == false)
                    return;

                var leftField = !IsOnField(card);
                if (leftField)
                    MonsterFieldHealthService.Clear(card);

                if (leftField || isMaterialUseValid is not null)
                    await MonsterFieldEventService.NotifyMonsterLeftFieldResolved(ctx, leaveEvent);

                continue;
            }

            if (isMaterialUseValid is not null)
            {
                await ResolveOffFieldMaterialUse(
                    ctx,
                    card,
                    source,
                    reason,
                    isMaterialUseValid,
                    () => ExhaustIfNeeded(ctx, card));
            }
            else
                await ExhaustIfNeeded(ctx, card);
        }
    }

    private static Func<bool> CaptureMaterialUseValidity(
        IReadOnlyList<CardModel> cards,
        MonsterFieldLeaveReason reason,
        AbstractModel source) =>
        reason is MonsterFieldLeaveReason.FusionMaterial or MonsterFieldLeaveReason.Material
            ? CaptureMaterialUseValidity(source is CardModel sourceCard
                ? TryGetOwner(sourceCard)
                : source is RelicModel sourceRelic
                    ? sourceRelic.Owner
                    : TryGetOwner(cards.FirstOrDefault(IsFieldMonster)))
            : null;

    private static async Task ResolveOffFieldMaterialUse(
        PlayerChoiceContext ctx,
        CardModel card,
        AbstractModel source,
        MonsterFieldLeaveReason reason,
        Func<bool> isMaterialUseValid,
        Func<Task> moveCard)
    {
        if (!isMaterialUseValid())
            return;

        // The source was captured before any callbacks. An exhaust listener
        // may summon this card, but that must not turn this material payment
        // into a second field departure or suppress its resolved effects.
        var leaveEvent = CreateOffFieldMaterialEvent(card, source, reason);
        await MonsterFieldEventService.NotifyOffFieldMaterialUsed(ctx, leaveEvent);
        if (!isMaterialUseValid())
            return;

        await moveCard();
        if (!isMaterialUseValid())
            return;

        await MonsterFieldEventService.NotifyOffFieldMaterialUseResolved(ctx, leaveEvent);
    }

    public static Task UseMaterialsToDiscard(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> cards,
        AbstractModel source) =>
        SendToDiscard(ctx, cards, source, MonsterFieldLeaveReason.Material);

    internal static async Task<bool> TryUseFieldMaterialToDiscard(
        PlayerChoiceContext ctx,
        Player owner,
        CardModel material,
        AbstractModel source)
    {
        var isMaterialUseValid = CaptureMaterialUseValidity(source is CardModel sourceCard
            ? TryGetOwner(sourceCard) : source is RelicModel sourceRelic ? sourceRelic.Owner : owner);
        if (!isMaterialUseValid())
            return false;

        var controller = TryGetOwner(material);
        var fieldPile = GetPile(controller);
        bool IsCurrentMaterial() =>
            fieldPile is not null
            && IsFieldMonster(material)
            && SharedMonsterField.Contains(owner, controller)
            && ReferenceEquals(material.Owner, controller)
            && ReferenceEquals(GetPile(controller), fieldPile)
            && ReferenceEquals(material.Pile, fieldPile)
            && fieldPile.Cards.Any(card => ReferenceEquals(card, material));
        if (!IsCurrentMaterial())
            return false;

        var isCurrentIncarnation = MonsterFieldHealthService.CaptureFieldIncarnation(material);
        var destination = ShouldExhaustInsteadOfDiscard(material) ? PileType.Exhaust : PileType.Discard;
        var committed = await TryPayMaterial(ctx, material, destination, source, MonsterFieldLeaveReason.Material,
            () => isMaterialUseValid() && IsCurrentMaterial() && isCurrentIncarnation(), isMaterialUseValid);
        return committed && isMaterialUseValid();
    }

    internal static Func<bool> CaptureSharedFieldTarget(Player member, CardModel card)
    {
        var controller = TryGetOwner(card);
        var isCurrentIncarnation = MonsterFieldHealthService.CaptureFieldIncarnation(card);
        return () => controller is not null && ReferenceEquals(card.Owner, controller)
            && SharedMonsterField.Contains(member, controller) && isCurrentIncarnation();
    }

    internal static async Task<bool> TryPayMaterial(
        PlayerChoiceContext ctx, CardModel material, PileType destination, AbstractModel source,
        MonsterFieldLeaveReason reason, Func<bool> canPay, Func<bool> isOperationValid,
        Func<Task> afterPayment = null)
    {
        if (!canPay())
            return false;

        var field = IsOnField(material);
        await using var stage = MonsterSummonEffects.BeginBoardChange(material.Owner?.Creature?.CombatState, ctx);
        using var mutation = BeginVisualMutation(field ? [material] : Array.Empty<CardModel>());
        await using var settlement = MonsterSummonEffects.BeginExhaustSettlement(material);
        using var copyLeave = field ? ChaosPhantom.BeginFieldLeave(material) : null;

        if (field)
            MonsterFieldHealthService.RememberCopyMaxHp(material);
        var leaveEvent = field
            ? new MonsterFieldLeaveEvent(material, MonsterFieldHealthService.PeekHealth(material), reason, source)
            : CreateOffFieldMaterialEvent(material, source, reason);
        if (field)
            await MonsterFieldEventService.NotifyMonsterLeavingField(ctx, leaveEvent, canPay);
        else
            await MonsterFieldEventService.NotifyOffFieldMaterialUsed(ctx, leaveEvent);
        if (!canPay())
            return false;

        if (field)
            UnmarkPending(material);
        var position = destination == PileType.Exhaust ? CardPilePosition.Bottom : CardPilePosition.Top;
        if (!await MoveToCombatPile(ctx, material, destination, position, source))
            return false;

        if (field && !IsOnField(material))
            MonsterFieldHealthService.Clear(material);
        if (afterPayment is not null && isOperationValid())
            await afterPayment();
        if (field)
            await MonsterFieldEventService.NotifyMonsterLeftFieldResolved(ctx, leaveEvent, isOperationValid);
        else if (isOperationValid())
            await MonsterFieldEventService.NotifyOffFieldMaterialUseResolved(ctx, leaveEvent);
        return true;
    }

    public static Task UseMaterialsToExhaust(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> cards,
        AbstractModel source) =>
        SendToExhaust(ctx, cards, source, MonsterFieldLeaveReason.Material);

    public static Task ClearFieldToDiscard(
        PlayerChoiceContext ctx,
        Player player,
        AbstractModel source) =>
        SendToDiscard(ctx, GetMonsters(player), source, MonsterFieldLeaveReason.FieldClear);

    private static async Task ExhaustIfNeeded(PlayerChoiceContext ctx, CardModel card)
    {
        if (card?.Pile?.Type == PileType.Exhaust)
            return;

        await MoveToCombatPile(ctx, card, PileType.Exhaust, CardPilePosition.Bottom, null);
    }

    internal static bool ShouldExhaustInsteadOfDiscard(CardModel card) =>
        card is XyzMonsterCard
        || card?.ExhaustOnNextPlay == true
        || MonsterSummonEffects.ExhaustsOnDiscard(card)
        || card?.Keywords.Contains(CardKeyword.Exhaust) == true;

    private static async Task SendUsedCardToDiscardOrExhaust(
        PlayerChoiceContext ctx,
        CardModel card,
        AbstractModel source,
        bool exhaustInsteadOfDiscard)
    {
        if (card is null)
            return;

        if (exhaustInsteadOfDiscard)
            await ExhaustIfNeeded(ctx, card);
        else
            await MoveToCombatPile(ctx, card, PileType.Discard, CardPilePosition.Top, source);
    }

    private static async Task<bool> MoveToCombatPile(
        PlayerChoiceContext ctx, CardModel card, PileType destinationType, CardPilePosition position, AbstractModel source)
    {
        var owner = TryGetOwner(card);
        if (owner?.Creature?.IsDead != true)
        {
            if (destinationType == PileType.Exhaust)
            {
                var nativeExhaustion = await CardCmd.Exhaust(ResolveContext(ctx), card, false, false);
                return nativeExhaustion is { } exhaustResult && exhaustResult.success
                    && ReferenceEquals(exhaustResult.cardAdded, card);
            }

            var result = await CardPileCmd.Add(card, destinationType, position, source, false);
            return result.success && ReferenceEquals(result.cardAdded, card);
        }

        // Native commands reject cards owned by a dead player before touching
        // the pile. A retained shared-field monster still has that player as
        // controller, and must leave for that player's own combat pile.
        if (!IsOnField(card) || !ReferenceEquals(card.Pile, GetPile(owner))
            || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false }
            || SharedMonsterField.GetMembers(owner)
                .FirstOrDefault(member => member.Creature is { IsAlive: true, CombatState: not null })
                ?.Creature.CombatState is not { } combat
            || destinationType.GetPile(owner) is not { } destination)
            return false;

        var exhaustion = destinationType == PileType.Exhaust
            ? DimensionGatePower.CaptureExhaustion(card, fromField: true)
            : null;
        var control = RelinquishedControlPower.GetBinding(card);
        var index = position == CardPilePosition.Top ? 0 : destination.Cards.Count;
        card.RemoveFromCurrentPile(false);
        destination.AddInternal(card, index, false);
        // The manual move skips Hook.AfterCardChangedPiles. Settle only the
        // enemy's link here, without firing the dead controller's effects.
        if (control is not null)
            await control.AfterCardChangedPiles(card, MonsterFieldPile.FieldPileType, source);
        MacroCosmosPower.Reconcile(card);
        foreach (var member in SharedMonsterField.GetMembers(owner))
            if (member.Creature.IsAlive)
                CyberDragon.RefreshSpecialSummonCosts(member);

        // Record actual exhaustion for material receipts. The dead player
        // cannot run personal pile-change or exhaust effects.
        if (destinationType == PileType.Exhaust)
        {
            CombatManager.Instance.History.CardExhausted(combat, card);
            if (card is XyzMonsterCard { CurrentUpgradeLevel: > 0 } returning
                && returning is EvilExodia or ExodiaGuardian)
                await ThermalVortexCore.ReturnToExtraDeck(returning);
            if (exhaustion is not null)
                await exhaustion.Resolve(ResolveContext(ctx));
        }
        return true;
    }

    private static PlayerChoiceContext ResolveContext(PlayerChoiceContext ctx) =>
        ctx ?? new AutomaticPlayerChoiceContext();

    private static MonsterFieldLeaveEvent CreateOffFieldMaterialEvent(
        CardModel card,
        AbstractModel source,
        MonsterFieldLeaveReason reason)
    {
        var maxHp = Math.Max(1, MonsterFieldHealthService.GetInitialMaxHp(card));
        return new MonsterFieldLeaveEvent(
            card,
            new MonsterFieldHealth(maxHp, maxHp),
            reason,
            source);
    }

    public static bool IsManualRepositionUnlocked(Player player) =>
        player is not null
        && ManualRepositionUnlocks.TryGetValue(player, out var unlockCount)
        && unlockCount > 0;

    public static bool MoveMonster(Player player, int fromIndex, int toIndex) =>
        IsManualRepositionUnlocked(player) && MoveMonsterInternal(player, fromIndex, toIndex);

    public static bool SwapMonsters(Player player, int leftIndex, int rightIndex) =>
        IsManualRepositionUnlocked(player) && SwapMonstersInternal(player, leftIndex, rightIndex);

    public static bool MoveMonsterByCardEffect(Player player, int fromIndex, int toIndex) =>
        MoveMonsterInternal(player, fromIndex, toIndex);

    public static Task<bool> MoveMonsterByCardEffect(
        PlayerChoiceContext ctx, Player player, int fromIndex, int toIndex)
    {
        var order = MoveMonsterOrder(player, fromIndex, toIndex);
        return order is not null ? SharedMonsterField.Reorder(player, order, ctx) : Task.FromResult(false);
    }

    public static bool SwapMonstersByCardEffect(Player player, int leftIndex, int rightIndex) =>
        SwapMonstersInternal(player, leftIndex, rightIndex);

    public static bool MoveMonsterToLeftByCardEffect(CardModel card)
    {
        var player = TryGetOwner(card);
        if (player is null || !IsOnField(card))
            return false;

        var monsters = SharedMonsterField.GetMonsters(player).ToList();
        var index = monsters.FindIndex(monster => ReferenceEquals(monster, card));
        return index > 0 && MoveMonsterInternal(player, index, 0);
    }

    public static IDisposable PushManualRepositionUnlock(Player player)
    {
        if (player is null)
            return NoopDisposable.Instance;

        ManualRepositionUnlocks.TryGetValue(player, out var currentUnlocks);
        ManualRepositionUnlocks[player] = currentUnlocks + 1;
        return new ManualRepositionUnlockHandle(player);
    }

    private static bool MoveMonsterInternal(Player player, int fromIndex, int toIndex)
    {
        var order = MoveMonsterOrder(player, fromIndex, toIndex);
        return order is not null && SharedMonsterField.TryApplyOrder(player, order);
    }

    private static List<CardModel> MoveMonsterOrder(Player player, int fromIndex, int toIndex)
    {
        var monsters = SharedMonsterField.GetMonsters(player).ToList();
        if (fromIndex < 0
            || fromIndex >= monsters.Count
            || toIndex < 0
            || toIndex >= monsters.Count
            || fromIndex == toIndex)
        {
            return null;
        }

        var movingCard = monsters[fromIndex];
        monsters.RemoveAt(fromIndex);
        monsters.Insert(toIndex, movingCard);
        return monsters;
    }

    private static bool SwapMonstersInternal(Player player, int leftIndex, int rightIndex)
    {
        var monsters = SharedMonsterField.GetMonsters(player).ToList();
        if (leftIndex < 0
            || leftIndex >= monsters.Count
            || rightIndex < 0
            || rightIndex >= monsters.Count
            || leftIndex == rightIndex)
        {
            return false;
        }

        (monsters[leftIndex], monsters[rightIndex]) = (monsters[rightIndex], monsters[leftIndex]);
        return SharedMonsterField.TryApplyOrder(player, monsters);
    }

    internal static bool ReorderPersonalField(Player player, IReadOnlyList<CardModel> orderedMonsters)
    {
        var pile = GetPile(player);
        if (pile?.Cards is not IList<CardModel> pileCards)
            return false;

        var next = 0;
        for (var index = 0; index < pileCards.Count; index++)
            if (IsFieldMonster(pileCards[index]))
                pileCards[index] = orderedMonsters[next++];
        ReassignFieldOrdersInCurrentOrder(pileCards);
        pile.InvokeContentsChanged();
        return true;
    }

    internal static void NotifyFieldOrderChanged(Player player) => GetPile(player)?.InvokeContentsChanged();

    public static CardPile GetPile(Player player) =>
        player?.PlayerCombatState is { } combatState
            ? CustomPiles.GetCustomPile(combatState, MonsterFieldPile.FieldPileType)
            : null;

    internal static void AttachToCombat(Player player)
    {
        var pile = GetPile(player);
        if (pile is null || !AttachedPiles.TryAdd(pile, typeof(MonsterFieldService)))
            return;

        MonsterFieldUpgradeLockService.Attach(pile);
        CardPile.Get(PileType.Exhaust, player).CardRemoved += DimensionGatePower.Invalidate;
        // Health emits the synchronous field-entry event. Normalize first so
        // its visual snapshot points at the monster's final reserved slot.
        pile.CardAdded += card =>
        {
            ReservedPlacements.Remove(card);
            // GiveToAnotherPlayer removes silently. Discard the old board's
            // order only after the new pile commits, never during rollback.
            if (IsTransferringFieldControl(card) && FieldTransferSources.TryGetValue(card, out var previous)
                && !SharedMonsterField.Contains(previous, player))
                FieldOrderReservations.Remove(card);
            NormalizeMonsterOrderAfterAdd(pile, card);
        };
        pile.CardAdded += card =>
        {
            if (FieldTransferSources.Remove(card, out var previous) && !ReferenceEquals(previous, player))
            {
                SharedMonsterField.RecordControlTransfer(previous, card);
                if (card is XyzMonsterCard extraMonster)
                    ThermalVortexCore.MovePhysicalExtraDeckIdentity(extraMonster, previous, player);
                // The native pile-change callback refreshes only the receiving board.
                if (IsTransferringFieldControl(card) && !SharedMonsterField.Contains(previous, player))
                    foreach (var member in SharedMonsterField.GetMembers(previous))
                        CyberDragon.RefreshSpecialSummonCosts(member);
            }
            else
                SharedMonsterField.RecordEntry(player, card);
        };
        pile.CardAdded += card =>
        {
            if (IsFieldMonster(card))
            {
                DimensionGatePower.Invalidate(card);
                MonsterSummonEffects.BeginFieldEntry(card, player);
            }
        };
        pile.CardRemoved += card => UnmarkPending(card);
        pile.CardRemoved += card => SharedMonsterField.RecordDeparture(player, card);
        MonsterFieldHealthService.Attach(player, pile);
    }

    private static void NormalizeMonsterOrderAfterAdd(CardPile pile, CardModel card)
    {
        if (!IsFieldMonster(card)
            || pile?.Cards is not IList<CardModel> pileCards
            || !NormalizingPiles.Add(pile))
        {
            return;
        }

        try
        {
            if (pileCards.IndexOf(card) < 0)
                return;

            EnsureFieldOrdersInCurrentOrder(pileCards.Where(pileCard => !ReferenceEquals(pileCard, card)));
            EnsureFieldOrder(card);

            var orderedCards = pileCards
                .Select((pileCard, index) => new
                {
                    Card = pileCard,
                    Index = index,
                    Order = GetFieldOrder(pileCard)
                })
                .OrderBy(entry => entry.Order)
                .ThenBy(entry => entry.Index)
                .Select(entry => entry.Card)
                .ToList();

            if (IsSameOrder(pileCards, orderedCards))
                return;

            pileCards.Clear();
            foreach (var orderedCard in orderedCards)
                pileCards.Add(orderedCard);

            pile.InvokeContentsChanged();
        }
        finally
        {
            NormalizingPiles.Remove(pile);
        }
    }

    private static void EnsureExistingFieldOrders(CardModel pendingCard)
    {
        var player = TryGetOwner(pendingCard);
        if (player?.PlayerCombatState is null)
            return;

        var pile = GetPile(player);
        if (pile?.Cards is not null)
            EnsureFieldOrdersInCurrentOrder(pile.Cards);
    }

    private static void EnsureFieldOrdersInCurrentOrder(IEnumerable<CardModel> cards)
    {
        foreach (var card in cards)
            EnsureFieldOrder(card);
    }

    private static void EnsureFieldOrder(CardModel card)
    {
        if (!IsFieldMonster(card) || FieldOrderReservations.ContainsKey(card))
            return;

        FieldOrderReservations[card] = ++NextFieldOrder;
    }

    private static void ReassignFieldOrdersInCurrentOrder(IEnumerable<CardModel> cards)
    {
        var monsters = cards.Where(IsFieldMonster).ToArray();
        EnsureFieldOrdersInCurrentOrder(monsters);
        var slots = monsters.Select(GetFieldOrder).Order().ToArray();
        for (var i = 0; i < monsters.Length; i++)
            FieldOrderReservations[monsters[i]] = slots[i];
    }

    private static long GetFieldOrder(CardModel card) =>
        IsFieldMonster(card) && FieldOrderReservations.TryGetValue(card, out var order)
            ? order
            : long.MaxValue;

    private static bool IsSameOrder(IList<CardModel> currentCards, IReadOnlyList<CardModel> orderedCards)
    {
        if (currentCards.Count != orderedCards.Count)
            return false;

        for (var index = 0; index < currentCards.Count; index++)
        {
            if (!ReferenceEquals(currentCards[index], orderedCards[index]))
                return false;
        }

        return true;
    }

    internal static IDisposable PushTemporaryCapacityBonus(Player player, int bonus)
    {
        if (player is null || bonus == 0)
            return NoopDisposable.Instance;

        TemporaryCapacityBonuses.TryGetValue(player, out var currentBonus);
        TemporaryCapacityBonuses[player] = currentBonus + bonus;
        return new TemporaryCapacityBonusHandle(player, bonus);
    }

    /// <summary>
    /// Keeps room for a replacement that will be committed after exhaustion
    /// hooks finish. This prevents an immediate re-summon (for example Alice)
    /// from consuming the replacement's final field slot.
    /// </summary>
    internal static IDisposable ReserveCapacitySlots(Player player, int slots = 1) =>
        slots <= 0
            ? NoopDisposable.Instance
            : PushTemporaryCapacityBonus(player, -slots);

    internal static bool IsVisualMutationInProgress(Player player) =>
        player is not null
        && VisualMutationDepths.TryGetValue(player, out var depth)
        && depth > 0;

    private static IDisposable BeginVisualMutation(IEnumerable<CardModel> cards) =>
        BeginVisualMutation(cards.Select(TryGetOwner).Where(player => player is not null)
            .SelectMany(SharedMonsterField.GetMembers));

    private static ICombatState FindCombat(IEnumerable<CardModel> cards) =>
        cards.Select(card => TryGetOwner(card)?.Creature?.CombatState).FirstOrDefault(combat => combat is not null);

    private static IDisposable BeginVisualMutation(IEnumerable<Player> members)
    {
        var players = members
            .Distinct(new ReferenceComparer<Player>())
            .ToList();
        if (players.Count == 0)
            return NoopDisposable.Instance;

        foreach (var player in players)
        {
            VisualMutationDepths.TryGetValue(player, out var depth);
            VisualMutationDepths[player] = depth + 1;
        }

        return new VisualMutationHandle(players);
    }

    private static int CountFieldAndPending(Player player, CardModel except) =>
        GetFieldOrPendingMonsters(player).Count(card => !ReferenceEquals(card, except));

    // A replacement and its outgoing source share one slot. If a listener
    // revives the source, its new incarnation must occupy a separate slot.
    private static int CountOccupiedSlots(Player player, CardModel except)
    {
        if (ReservedPlacements.Count == 0)
            return CountFieldAndPending(player, except);

        var count = GetFieldOrPendingMonsters(player)
            .Count(card => !ReferenceEquals(card, except) && !ReservedPlacements.ContainsKey(card));
        foreach (var (card, placement) in ReservedPlacements)
            if (!ReferenceEquals(card, except) && SharedMonsterField.Contains(player, TryGetOwner(card))
                && !placement.IsReplacingCurrentSource)
                count++;
        return count;
    }

    private static IReadOnlyList<CardModel> GetFieldOrPendingMonsters(Player player)
    {
        // A nested play marks a monster after its own summon step, but the
        // native wrapper only commits it to the field pile while unwinding.
        // Build a reference-identity union because one entity can briefly be
        // present in both sources, and separate copies can share the same ID.
        return SharedMonsterField.GetMonsters(player)
            .Concat(PendingFieldCards.Where(card => SharedMonsterField.Contains(player, TryGetOwner(card))))
            .Where(IsFieldMonster)
            .Distinct(new ReferenceComparer<CardModel>())
            .ToList();
    }

    private static Player TryGetOwner(CardModel card)
    {
        try
        {
            return card?.Owner;
        }
        catch
        {
            return null;
        }
    }

    private sealed class TemporaryCapacityBonusHandle(Player player, int bonus) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (!TemporaryCapacityBonuses.TryGetValue(player, out var currentBonus))
                return;

            var updatedBonus = currentBonus - bonus;
            if (updatedBonus == 0)
                TemporaryCapacityBonuses.Remove(player);
            else
                TemporaryCapacityBonuses[player] = updatedBonus;
        }
    }

    private sealed class VisualMutationHandle(IReadOnlyList<Player> players) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            var completed = new List<Player>();
            foreach (var player in players)
            {
                if (!VisualMutationDepths.TryGetValue(player, out var depth))
                    continue;

                if (depth <= 1)
                {
                    VisualMutationDepths.Remove(player);
                    completed.Add(player);
                }
                else
                {
                    VisualMutationDepths[player] = depth - 1;
                }
            }

            foreach (var player in completed)
            {
                try
                {
                    VisualMutationCompleted?.Invoke(player);
                }
                catch (Exception ex)
                {
                    MainFile.Logger.Info($"Monster field visual refresh failed after mutation error={ex}");
                }
            }
        }
    }

    private sealed class ManualRepositionUnlockHandle(Player player) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (!ManualRepositionUnlocks.TryGetValue(player, out var currentUnlocks))
                return;

            var updatedUnlocks = currentUnlocks - 1;
            if (updatedUnlocks <= 0)
                ManualRepositionUnlocks.Remove(player);
            else
                ManualRepositionUnlocks[player] = updatedUnlocks;
        }
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();

        private NoopDisposable()
        {
        }

        public void Dispose()
        {
        }
    }
}
