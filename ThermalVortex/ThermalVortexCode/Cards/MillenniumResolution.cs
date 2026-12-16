using System.Runtime.CompilerServices;
using System.Threading;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Cards;

// CardModel's result-pile move happens after AfterCardPlayed. Keep the original
// choice context through that move, and settle hand effects only after the
// wrapper has finished. Direct summons participate through the same scope.
internal static class MillenniumResolution
{
    private static readonly AsyncLocal<Resolution> Current = new();
    private static readonly AsyncLocal<TransferredContext> Transferred = new();
    private static readonly ConditionalWeakTable<CardModel, PreparedCount> PreparedCounts = new();

    // Future Fusion pays on an earlier turn. A captured zero is a real count.
    internal static void PrepareSummonCount(CardModel card, int? reservedCount = null)
    {
        ClearPreparedCount(card);
        if (card?.Owner?.PlayerCombatState is { } combat)
            PreparedCounts.Add(card, new PreparedCount(combat, reservedCount ?? MillenniumSeries.CountTotal(card.Owner)));
    }

    internal static void ClearPreparedCount(CardModel card)
    {
        if (card is not null)
            PreparedCounts.Remove(card);
    }

    internal static int GetCount(CardModel card)
    {
        var host = ChaosPhantomCopyService.ResolveEffectHost(card);
        if (host?.IsMutable != true)
            return 0;
        if (MonsterSummonEffects.GetReplayCount(host) is { } locked)
            return locked;
        var resolution = Current.Value;
        if (resolution is { IsValid: true } && ReferenceEquals(resolution.Card, host))
            return resolution.Count;
        return GetPreparedCount(host) ?? MillenniumSeries.CountTotal(host?.Owner);
    }

    internal static decimal GetSummonAmount(CardModel card, int materialCount) =>
        (decimal)GetCount(card) * materialCount;

    private static int? GetPreparedCount(CardModel card) =>
        card is not null && PreparedCounts.TryGetValue(card, out var prepared)
            && ReferenceEquals(prepared.Combat, card.Owner?.PlayerCombatState)
                ? prepared.Count
                : null;

    private sealed record PreparedCount(PlayerCombatState Combat, int Count);

    // These five Extra Deck monsters trigger the Pieces on a successful summon,
    // independently of name-based Millennium count and fusion-material identity.
    private static bool IsHeldEffectExtraDeckSummon(CardModel card) =>
        card is MillenniumGrandThief or ExodiaSummoner or MillenniumMasterKey
            or EvilExodia or ExodiaGuardian;

    internal static ResolutionHandle EnterPlay(CardModel card, PlayerChoiceContext ctx)
    {
        var previous = Current.Value;
        var resolution = new Resolution(card, ctx ?? previous?.ChoiceContext, captureHand: true);
        Current.Value = resolution;
        return new ResolutionHandle(previous, resolution, ownsResolution: true);
    }

    internal static IDisposable EnterTransferredSummon(PlayerChoiceContext ctx, CardModel card) =>
        new TransferredContext(card, ctx);

    internal static bool IsTransferredSummonInProgress(CardModel card)
    {
        for (var transfer = Transferred.Value; transfer is not null; transfer = transfer.Previous)
            if (ReferenceEquals(transfer.Card, card))
                return true;
        return false;
    }

    private sealed class TransferredContext : IDisposable
    {
        internal TransferredContext Previous { get; } = Transferred.Value;
        internal CardModel Card { get; }
        internal PlayerChoiceContext Context { get; }

        internal TransferredContext(CardModel card, PlayerChoiceContext ctx)
        {
            Card = card;
            Context = ctx;
            Transferred.Value = this;
        }

        public void Dispose() => Transferred.Value = Previous;
    }

    internal static bool IsResolvingMonster(CardModel card) =>
        Current.Value is { Completing: false } resolution
        && ReferenceEquals(resolution.Card, card) && MonsterFieldService.IsFieldMonster(card);

    internal static ResolutionHandle EnterSummon(PlayerChoiceContext ctx, CardModel card, int? count = null)
    {
        var previous = Current.Value;
        // A full copy can commit the played host during its OnPlay. That entry
        // and this card's hand trigger are still a single fusion opportunity.
        if (previous?.CanCaptureEntry(card) == true)
            return new ResolutionHandle(previous, previous, ownsResolution: false);

        var resolution = new Resolution(card, ctx ?? previous?.ChoiceContext, captureHand: false, count);
        Current.Value = resolution;
        return new ResolutionHandle(previous, resolution, ownsResolution: true);
    }

    internal static async Task CompletePlay(Task original, ResolutionHandle handle)
    {
        var previous = Current.Value;
        Current.Value = handle.Resolution;
        try
        {
            await original;
            await handle.Complete();
        }
        finally
        {
            if (handle.Resolution.Card is { } card && MonsterFieldService.IsFieldMonster(card))
            {
                MonsterSummonEffects.ClearPreparation(card);
                MonsterFieldService.UnmarkPending(card, keepFieldOrderReservation: MonsterFieldService.IsOnField(card));
            }
            Current.Value = previous;
            handle.Dispose();
        }
    }

    internal static async Task ResolveFieldEntry(
        MonsterFieldEnterEvent enterEvent, AbstractModel source, PileType oldPileType,
        MonsterSummonEffects.SummonRecord receipt)
    {
        var card = enterEvent.Card;
        var summoner = receipt.Summoner;
        if (!MonsterSummonEffects.IsCurrentEntry(card, receipt))
        {
            // Native callbacks already moved this body. Reward its original
            // summoner without running entry effects on a later incarnation.
            var context = Transferred.Value?.Context ?? Current.Value?.ChoiceContext ?? new AutomaticPlayerChoiceContext();
            await MonsterSummonEffects.OnSuccessfulSummon(context, card, summoner, receipt);
            return;
        }
        // A raw pile move can bypass the summon helpers. Reconstruct its
        // pre-move contribution, and never borrow a different card's scope.
        var countBeforeMove = MillenniumSeries.CountTotal(card.Owner)
            - (MillenniumSeries.IsMillenniumMonster(card) ? 1 : 0)
            + (oldPileType == PileType.Hand && MillenniumSeries.IsMillenniumCard(card) ? 1 : 0);
        using var fallback = Current.Value?.CanCaptureEntry(card) != true
            ? EnterSummon(Transferred.Value is { } entry && ReferenceEquals(entry.Card, card) ? entry.Context : null,
                card, Math.Max(0, countBeforeMove))
            : null;
        var resolution = Current.Value;
        if (resolution is null || !resolution.IsValid || !MonsterFieldService.IsOnField(card))
            return;

        receipt.MillenniumCount = resolution.Count;
        var capacityCheck = receipt.CapacityCheck;
        receipt.CapacityCheck = null;
        var sameEntry = MonsterFieldService.CaptureSharedFieldTarget(summoner, card);
        bool CanResolve() => resolution.IsValid && sameEntry();
        resolution.CaptureEntry(card);
        var ctx = resolution.ChoiceContext;
        ctx.PushModel(card);
        try
        {
            await MonsterSummonEffects.InitializeDirectEffect(ctx, card, receipt);
            if (CanResolve())
                await MillenniumPieceEffects.ResolveNativeSummonReward(ctx, card);
            if (CanResolve())
                await MonsterFieldEventService.NotifyMonsterEnteredFieldResolved(ctx, enterEvent);
            if (CanResolve())
                await CyberDevourState.SynchronizePersistentEffects(ctx, card);
            if (CanResolve())
                await MonsterFieldOngoingEffects.SynchronizeBoardPowers(ctx, summoner);
            if (CanResolve())
                await CyberDevourState.TriggerSummonEffects(ctx, card, source ?? card);

            if (CanResolve() && MonsterIdentity.Matches<CyberLarva>(card)
                && MonsterIdentity.GetUpgradeLevel(card) <= 0)
                await MonsterFieldService.SendToExhaust(ctx, [card], card);

            // An immediate departure does not undo a successful entry.
            if (resolution.IsValid)
                await MonsterSummonEffects.OnSuccessfulSummon(ctx, card, summoner, receipt);

            // Resolve the real entry first, then settle the new right edge
            // before held effects or Radiant Stage inspect the board.
            if (capacityCheck is { } change && CanResolve()
                && !MonsterFieldService.IsCapacityLimitIgnored(summoner))
                await MonsterFieldHealthService.EnforceCommittedCapacity(ctx, summoner, change.Source, change.Reason);
        }
        finally
        {
            ctx.PopModel(card);
        }

        if (fallback is not null)
            await fallback.Complete();
    }

    internal sealed class ResolutionHandle(
        Resolution previous,
        Resolution resolution,
        bool ownsResolution) : IDisposable
    {
        private bool _disposed;
        internal Resolution Resolution { get; } = resolution;

        internal void DetachCaller()
        {
            if (ownsResolution && ReferenceEquals(Current.Value, Resolution))
                Current.Value = previous;
        }

        internal async Task Complete()
        {
            if (!ownsResolution)
                return;

            // OnPlayWrapper has already popped its model when its Task ends.
            // Choice commands still need a source while resolving these effects.
            Resolution.ChoiceContext.PushModel(Resolution.Card);
            try
            {
                await Resolution.Complete();
            }
            finally
            {
                Resolution.ChoiceContext.PopModel(Resolution.Card);
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (ownsResolution)
                Resolution.Dispose();
            DetachCaller();
        }
    }

    internal sealed class Resolution : IDisposable
    {
        private readonly Player _owner;
        private readonly PlayerCombatState _combat;
        private readonly bool _captureHand;
        private readonly bool _heldEffectsRequireSummon;
        private readonly bool _control;
        private readonly bool _draw;
        private readonly bool _energy;
        private readonly bool _handFusion;
        private bool _ownEntrySeen;
        private bool _played;
        private bool _completed;

        internal Resolution(CardModel card, PlayerChoiceContext ctx, bool captureHand, int? count = null)
        {
            Card = card;
            ChoiceContext = ctx ?? new AutomaticPlayerChoiceContext();
            _owner = card?.Owner;
            _combat = _owner?.PlayerCombatState;
            Count = GetPreparedCount(card) ?? count ?? MillenniumSeries.CountTotal(_owner);
            ClearPreparedCount(card);
            _captureHand = captureHand;
            _heldEffectsRequireSummon = IsHeldEffectExtraDeckSummon(card);
            if (captureHand && card is not null)
                card.Played += MarkPlayed;

            if (_combat is null
                || (!_heldEffectsRequireSummon
                    && (!captureHand || !MillenniumSeries.IsMillenniumCard(card))))
                return;

            // Exclude the played entity, not its type: another copy left in
            // hand still supplies the unique effect. Newly drawn pieces do not.
            // Extra Deck play begins after material payment; direct summons
            // capture here too, before their committed-entry rewards resolve.
            var held = CardPile.GetCards(_owner, PileType.Hand)
                .Where(candidate => !ReferenceEquals(candidate, card)).ToList();
            _control = held.Any(MonsterIdentity.Matches<ExodiaLeftArm>);
            _draw = held.Any(MonsterIdentity.Matches<ExodiaRightArm>);
            _energy = held.Any(MonsterIdentity.Matches<ExodiaLeftLeg>);
            _handFusion = held.Any(MonsterIdentity.Matches<ExodiaRightLeg>);
        }

        internal CardModel Card { get; }
        internal int Count { get; }
        internal PlayerChoiceContext ChoiceContext { get; }
        internal bool Completing { get; private set; }
        internal bool IsValid => _combat is not null
            && ReferenceEquals(_owner?.PlayerCombatState, _combat)
            && _owner.Creature is { IsAlive: true }
            && CombatManager.Instance?.IsOverOrEnding != true
            && !ExodiaTorso.IsVictoryResolving(_owner);

        private void MarkPlayed() => _played = true;

        internal bool CanCaptureEntry(CardModel card) => !Completing && !_ownEntrySeen
            && ReferenceEquals(card, Card) && ReferenceEquals(card?.Owner, _owner);

        internal void CaptureEntry(CardModel card)
        {
            if (!Completing && ReferenceEquals(card, Card))
                _ownEntrySeen = true;
        }

        internal async Task Complete()
        {
            if (_completed)
                return;
            _completed = true;
            Completing = true;
            if (!IsValid)
                return;

            var resolveHeldEffects = _heldEffectsRequireSummon
                ? _ownEntrySeen
                : _captureHand && _played;
            if (!resolveHeldEffects)
                return;

            // Keep the pre-play hand snapshot. Never re-enumerate a hand that
            // may already have changed due to an earlier link in this chain.
            Task React(Func<Task> action) =>
                MonsterSummonEffects.AfterEffect(ChoiceContext, _owner, Card, action, () => IsValid);
            if (_control)
                await React(() => MillenniumPieceEffects.ControlTopCards(
                    ChoiceContext, _owner, MillenniumPieceEffects.HeldControlCount, Card));
            if (_draw)
                await React(() => CardPileCmd.Draw(ChoiceContext, MillenniumPieceEffects.HeldDrawCount, _owner, false));
            if (_energy)
                await React(() => PlayerCmd.GainEnergy(MillenniumPieceEffects.HeldEnergy, _owner));
            if (_handFusion)
                await React(OfferFusion);
        }

        private async Task OfferFusion()
        {
            if (!IsValid)
                return;
            var core = ThermalVortexCore.GetFusionCore(_owner);
            if (core?.CanUpgradedXyzSummon == true)
                await core.MillenniumFusionSummon(ChoiceContext);
        }

        public void Dispose()
        {
            if (_captureHand && Card is not null)
                Card.Played -= MarkPlayed;
        }
    }
}
