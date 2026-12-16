using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Exhaust))]
internal static class NativeFieldExhaustOriginPatch
{
    private static readonly AsyncLocal<Origin> Current = new();

    private static void Prefix(CardModel __1, out Origin __state) =>
        __state = __1?.IsMutable == true ? new Origin(__1) : null;

    private static void Finalizer(Origin __state) => __state?.Restore();

    // CardCmd.Exhaust awaits this exact Add, then publishes the hook even when
    // the result was unsuccessful. Observe the task without replacing it or
    // suppressing any native or third-party listeners.
    [HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Add),
        [typeof(CardModel), typeof(PileType), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool)])]
    private static class ObserveExhaustAdd
    {
        private static void Prefix(CardModel __0, PileType __1, out Origin __state)
        {
            __state = null;
            if (__1 != PileType.Exhaust || Current.Value is not { Started: false } origin
                || !ReferenceEquals(__0, origin.Card))
                return;
            origin.Started = true;
            __state = origin;
        }

        private static void Postfix(Origin __state, Task<CardPileAddResult> __result)
        {
            if (__state is not null)
                __state.Add = __result;
        }
    }

    internal static (Player Player, bool FromField, bool Superseded) Claim(CardModel card)
    {
        var origin = Current.Value;
        if (origin is not { Delivered: false, Add.IsCompletedSuccessfully: true }
            || !ReferenceEquals(origin.Card, card))
        {
            // A direct Hook.AfterCardExhausted call has no command receipt.
            return (card?.Pile?.Type == PileType.Exhaust ? card.Owner : null, false, false);
        }

        origin.Delivered = true;
        var result = origin.Add.Result;
        if (!result.success || !ReferenceEquals(result.cardAdded, card)
            || !ReferenceEquals(origin.Player?.PlayerCombatState, origin.PlayerCombat))
            return default;

        // Pile-change effects can exhaust the very same entity again before
        // the first Add returns. Only the latest stay in Exhaust may be claimed.
        for (var outer = origin.Previous; outer is not null; outer = outer.Previous)
            if (ReferenceEquals(outer.Card, card))
                outer.Superseded = true;
        return (origin.Player, origin.FromField, origin.Superseded);
    }

    private sealed class Origin
    {
        internal CardModel Card { get; }
        internal Player Player { get; }
        internal PlayerCombatState PlayerCombat { get; }
        internal Origin Previous { get; }
        internal bool FromField { get; }
        internal bool Started;
        internal bool Delivered;
        internal bool Superseded;
        internal Task<CardPileAddResult> Add;

        internal Origin(CardModel card)
        {
            Card = card;
            Player = card.Owner;
            PlayerCombat = Player?.PlayerCombatState;
            Previous = Current.Value;
            FromField = MonsterFieldService.IsOnField(card);
            Current.Value = this;
        }

        internal void Restore() => Current.Value = Previous;
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardExhausted))]
internal static class NativeExhaustSettlementPatch
{
    private static readonly AsyncLocal<Receipt> Current = new();

    // A nested revival and gate transfer can change card.Owner before the
    // outer hook reaches the first player's relics.
    internal static Player ExhaustingPlayer(CardModel card) =>
        Current.Value is { } receipt && ReferenceEquals(receipt.Card, card)
            ? receipt.CurrentPlayer
            : card?.Pile?.Type == PileType.Exhaust ? card.Owner : null;

    internal static bool CanClaimCard(CardModel card, Player player) =>
        player is not null && ReferenceEquals(ExhaustingPlayer(card), player)
        && !card.HasBeenRemovedFromState && ReferenceEquals(card.Owner, player)
        && card.Pile?.Type == PileType.Exhaust
        && !(Current.Value is { Superseded: true } receipt && ReferenceEquals(receipt.Card, card));

    private static void Prefix(ICombatState __0, PlayerChoiceContext __1, CardModel __2, out Receipt __state)
    {
        var (player, fromField, superseded) = NativeFieldExhaustOriginPatch.Claim(__2);
        if (!ReferenceEquals(player?.Creature?.CombatState, __0))
            player = null;
        __state = new Receipt(__2, player, __0, Current.Value) { Superseded = superseded };
        Current.Value = __state;
        if (player is null)
            return;
        for (var outer = __state.Previous; outer is not null; outer = outer.Previous)
            if (ReferenceEquals(outer.Card, __2))
                outer.Superseded = true;
        if (CanClaimCard(__2, player))
        {
            MonsterSummonEffects.InvalidateStay(__2);
            __state.Exhaustion = DimensionGatePower.CaptureExhaustion(__2, fromField);
        }
        if (MonsterFieldService.IsFieldMonster(__2))
            __state.Chain = MonsterSummonEffects.BeginBoardChange(__0, __1);
    }

    private static void Finalizer(Receipt __state)
    {
        __state?.Chain?.DetachCaller();
        if (__state is not null)
            Current.Value = __state.Previous;
    }

    private static void Postfix(
        PlayerChoiceContext __1, CardModel __2, bool __3, Receipt __state, ref Task __result)
    {
        if (__state?.Player is not null && (__state.Exhaustion is not null || __2 is XyzMonsterCard))
            __result = ResolveAfterNativeListeners(__result, __1, __2, __3, __state);
        if (__state?.Chain is { } chain)
        {
            chain.DetachCaller();
            Current.Value = __state.Previous;
            __result = chain.Finish(__result);
        }
    }

    private static async Task ResolveAfterNativeListeners(
        Task original, PlayerChoiceContext ctx, CardModel card, bool causedByEthereal, Receipt receipt)
    {
        await original;
        await ThermalVortexCore.SettleGiftExtraDeckExhaustion(ctx, card, causedByEthereal);
        if (receipt.Exhaustion is not null && CanClaimCard(card, receipt.Player))
            await receipt.Exhaustion.Resolve(ctx);
    }

    private sealed record Receipt(CardModel Card, Player Player, ICombatState Combat, Receipt Previous)
    {
        private readonly PlayerCombatState _playerCombat = Player?.PlayerCombatState;
        internal Player CurrentPlayer => ReferenceEquals(Player?.Creature?.CombatState, Combat)
            && ReferenceEquals(Player?.PlayerCombatState, _playerCombat) ? Player : null;
        internal bool Superseded;
        internal DimensionGatePower.Exhaustion Exhaustion;
        internal MonsterSummonEffects.BoardChange Chain;
    }
}

// Native Dark Embrace draws inside the exhaust hook. During a fusion this
// can take the next already selected material out of the draw pile. Preserve
// one draw command per real exhaust, including its original amount. Ethereal
// cards use the game's separate end-of-side counter and stay native.
[HarmonyPatch(typeof(DarkEmbracePower), nameof(DarkEmbracePower.AfterCardExhausted))]
internal static class MonsterExhaustDrawPatch
{
    private static bool Prefix(DarkEmbracePower __instance, PlayerChoiceContext __0, CardModel __1,
        bool __2, ref Task __result)
    {
        if (__2 || !MonsterFieldService.IsFieldMonster(__1))
            return true;

        var player = NativeExhaustSettlementPatch.ExhaustingPlayer(__1);
        var amount = __instance.Amount;
        __result = player is not null && ReferenceEquals(player.Creature, __instance.Owner)
            ? MonsterSummonEffects.AfterEffect(__0, player, __instance,
                () => CardPileCmd.Draw(__0, amount, player, false))
            : Task.CompletedTask;
        return false;
    }
}

[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.GiveToAnotherPlayer))]
internal static class ExhaustTransferReconciliationPatch
{
    private static void Prefix(CardModel __0, out (TheKingBearsIt Relic, CardPile Exhaust) __state)
    {
        __state = __0.Pile is { Type: PileType.Exhaust } exhaust
            ? (__0.Owner?.GetRelic<TheKingBearsIt>(), exhaust)
            : default;
    }

    private static void Postfix(
        CardModel __0, (TheKingBearsIt Relic, CardPile Exhaust) __state, ref Task __result)
    {
        if (__state.Relic is not null)
            __result = ReconcileAfterTransfer(__result, __0, __state.Relic, __state.Exhaust);
    }

    private static async Task ReconcileAfterTransfer(Task original, CardModel card, TheKingBearsIt relic, CardPile exhaust)
    {
        try
        {
            await original;
        }
        finally
        {
            // Native transfer silently removes the card from its previous owner's pile.
            await relic.ReconcileDeparture(card, exhaust);
        }
    }
}
