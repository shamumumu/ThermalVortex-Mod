using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.Patches;

/// <summary>
/// Marks a real CardPlay as exempt only from per-turn play-count limits. The
/// normal CardPlay pipeline, history, targets, upgrades, and play hooks remain
/// untouched.
/// </summary>
internal static class CardPlayCountExemption
{
    private static readonly object Sync = new();
    private static readonly ConditionalWeakTable<CardModel, ScopeDepth> ScopedCards = new();
    private static readonly ConditionalWeakTable<CardPlay, object> ExemptCardPlays = new();

    internal static IDisposable Enter(CardModel card, bool enabled)
    {
        if (!enabled || card is null)
            return EmptyScope.Instance;

        lock (Sync)
        {
            var state = ScopedCards.GetValue(card, static _ => new ScopeDepth());
            state.Depth++;
        }

        return new Scope(card);
    }

    internal static bool IsExempt(CardModel card)
    {
        if (card is XyzMonsterCard { DoesNotCountTowardCardPlayLimit: true })
            return true;

        if (card is null)
            return false;

        lock (Sync)
        {
            return ScopedCards.TryGetValue(card, out var state)
                && state.Depth > 0;
        }
    }

    // BeforeCardPlayed snapshots the exemption. A later play of the same
    // physical card must not change how earlier history entries are counted.
    internal static bool IsExempt(CardPlay cardPlay) =>
        cardPlay is not null && ExemptCardPlays.TryGetValue(cardPlay, out _);

    internal static void Remember(CardPlay cardPlay)
    {
        if (cardPlay is null || !IsExempt(cardPlay.Card))
            return;

        ExemptCardPlays.GetValue(cardPlay, static _ => new object());
    }

    private static void Exit(CardModel card)
    {
        lock (Sync)
        {
            if (!ScopedCards.TryGetValue(card, out var state))
                return;

            state.Depth--;
            if (state.Depth <= 0)
                ScopedCards.Remove(card);
        }
    }

    private sealed class ScopeDepth
    {
        internal int Depth { get; set; }
    }

    private sealed class Scope(CardModel card) : IDisposable
    {
        private CardModel _card = card;

        public void Dispose()
        {
            var cardToRelease = Interlocked.Exchange(ref _card, null);
            if (cardToRelease is not null)
                Exit(cardToRelease);
        }
    }

    private sealed class EmptyScope : IDisposable
    {
        internal static readonly EmptyScope Instance = new();

        public void Dispose()
        {
        }
    }
}

[HarmonyPatch]
internal static class CardPlayCountExemptionPatch
{
    [HarmonyPatch(
        typeof(Hook),
        nameof(Hook.BeforeCardPlayed),
        [typeof(ICombatState), typeof(CardPlay)])]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void RememberExemptCardPlay(CardPlay __1) =>
        CardPlayCountExemption.Remember(__1);

    [HarmonyPatch(
        typeof(SlothPower),
        nameof(SlothPower.ShouldPlay),
        [typeof(CardModel), typeof(AutoPlayType)])]
    [HarmonyPrefix]
    private static bool AllowExemptCardThroughSloth(CardModel __0, ref bool __result) =>
        AllowExemptCard(__0, ref __result);

    [HarmonyPatch(
        typeof(SlothPower),
        nameof(SlothPower.BeforeCardPlayed),
        [typeof(CardPlay)])]
    [HarmonyPrefix]
    private static bool SkipSlothCount(CardPlay __0, ref Task __result) =>
        SkipExemptCount(__0, ref __result);

    [HarmonyPatch(
        typeof(VelvetChoker),
        nameof(VelvetChoker.ShouldPlay),
        [typeof(CardModel), typeof(AutoPlayType)])]
    [HarmonyPrefix]
    private static bool AllowExemptCardThroughVelvetChoker(CardModel __0, ref bool __result) =>
        AllowExemptCard(__0, ref __result);

    // The relic computes both its display and its limit from combat history.
    // Keep its AfterCardPlayed notification intact so the UI still refreshes.
    [HarmonyPatch(typeof(VelvetChoker), "GetCardsPlayedThisTurn")]
    [HarmonyPostfix]
    private static void ExcludeRememberedPlaysFromChoker(VelvetChoker __instance, ref int __result) =>
        ExcludeRememberedPlays(__instance?.Owner, __instance?.Owner?.Creature?.CombatState, ref __result);

    [HarmonyPatch(
        typeof(Normality),
        nameof(Normality.ShouldPlay),
        [typeof(CardModel), typeof(AutoPlayType)])]
    [HarmonyPrefix]
    private static bool AllowExemptCardThroughNormality(CardModel __0, ref bool __result) =>
        AllowExemptCard(__0, ref __result);

    [HarmonyPatch(typeof(Normality), "get_CardsPlayedThisTurn")]
    [HarmonyPostfix]
    private static void ExcludeRememberedPlaysFromNormality(
        Normality __instance,
        ref int __result) =>
        ExcludeRememberedPlays(__instance?.Owner, __instance?.CombatState, ref __result);

    private static void ExcludeRememberedPlays(Player player, ICombatState combatState, ref int count)
    {
        if (count <= 0 || player is null || combatState is null
            || CombatManager.Instance?.History is not { } history)
        {
            return;
        }

        var exemptCount = history.CardPlaysStarted.Count(entry =>
            entry.HappenedThisTurn(combatState)
            && entry.CardPlay?.Player == player
            && CardPlayCountExemption.IsExempt(entry.CardPlay));
        count = Math.Max(0, count - exemptCount);
    }

    internal static bool AllowExemptCard(CardModel card, ref bool result)
    {
        if (!CardPlayCountExemption.IsExempt(card))
            return true;

        result = true;
        return false;
    }

    internal static bool SkipExemptCount(CardPlay cardPlay, ref Task result)
    {
        if (!CardPlayCountExemption.IsExempt(cardPlay))
            return true;

        result = Task.CompletedTask;
        return false;
    }
}

// Encore tracks both plays in progress and completed plays. Keep its hooks
// paired even when an exempt summon is nested inside the last permitted play.
[HarmonyPatch]
internal static class EncorePlayCountExemptionPatch
{
    private const string PowerName = "MegaCrit.Sts2.Core.Models.Powers.EncorePower";

    [HarmonyPrepare]
    private static bool Prepare() => typeof(PowerModel).Assembly.GetType(PowerName) is not null;

    [HarmonyPatch(PowerName, nameof(PowerModel.ShouldPlay), MethodType.Normal)]
    [HarmonyPrefix]
    private static bool AllowExemptPlay(CardModel __0, ref bool __result) =>
        CardPlayCountExemptionPatch.AllowExemptCard(__0, ref __result);

    [HarmonyPatch(PowerName, nameof(PowerModel.BeforeCardPlayed), MethodType.Normal)]
    [HarmonyPrefix]
    private static bool SkipPendingPlay(CardPlay __0, ref Task __result) =>
        CardPlayCountExemptionPatch.SkipExemptCount(__0, ref __result);

    [HarmonyPatch(PowerName, nameof(PowerModel.AfterCardPlayed), MethodType.Normal)]
    [HarmonyPrefix]
    private static bool SkipCompletedPlay(CardPlay __1, ref Task __result) =>
        CardPlayCountExemptionPatch.SkipExemptCount(__1, ref __result);
}
