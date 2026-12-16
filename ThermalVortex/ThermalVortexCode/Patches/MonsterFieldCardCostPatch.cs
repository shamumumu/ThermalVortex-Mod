using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Patches;

internal static class MonsterFieldCardCostPatch
{
    // Extra Deck cards have no energy cost. The zero in their constructor is
    // only for native play plumbing. Never change the cost used for payment.
    private static bool SkipFeral(CardModel card, PileType resultPile) =>
        card is ExtraDeckCard
        || (resultPile == MonsterFieldPile.FieldPileType && MonsterFieldService.IsFieldMonster(card));

    [HarmonyPatch(typeof(FeralPower), nameof(FeralPower.ModifyCardPlayResultLocation))]
    private static class FeralLocation
    {
        private static bool Prefix(CardModel __0, CardLocation __3, ref CardLocation __result)
        {
            if (!SkipFeral(__0, __3.pileType))
                return true;

            // Returning the incoming location means the hook won't count
            // Feral as a modifier and spend a return on this monster.
            __result = __3;
            return false;
        }
    }

    [HarmonyPatch]
    private static class FeralHistory
    {
        private static MethodBase TargetMethod() =>
            FirstPredicate(typeof(FeralPower), nameof(FeralPower.AfterApplied), typeof(CardPlayStartedEntry));

        private static bool Prefix(CardPlayStartedEntry __0, ref bool __result)
        {
            var play = __0.CardPlay;
            if (!SkipFeral(play.Card, play.ResultPile))
                return true;

            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(CorruptionPower), nameof(CorruptionPower.ModifyCardPlayResultLocation))]
    private static class CorruptionLocation
    {
        private static void Postfix(CardModel __0, CardLocation __3, ref CardLocation __result)
        {
            // Let the native power decide ownership and skill eligibility.
            if (__3.pileType != MonsterFieldPile.FieldPileType || __result.pileType != PileType.Exhaust
                || !MonsterFieldService.IsFieldMonster(__0))
                return;

            __result = __3;
            if (MillenniumResolution.IsResolvingMonster(__0))
                MonsterSummonEffects.DeferDiscardExhaustion(__0);
        }
    }

    [HarmonyPatch(typeof(OneForAllPower), nameof(OneForAllPower.ModifyDamageAdditive))]
    private static class OneForAllDamage
    {
        private static bool Prefix(ref CardModel __4, CardPlay __5, ref decimal __result)
        {
            // Direct monster attacks can have no CardPlay. A Phantom's private
            // effect snapshot still uses the cost of the physical host.
            if (__5 is null && __4 is not null)
                __4 = ChaosPhantomCopyService.ResolveEffectHost(__4);
            if ((__5?.Card ?? __4) is not ExtraDeckCard)
                return true;

            __result = 0m;
            return false;
        }
    }

    [HarmonyPatch]
    private static class SelectZeroCostCards
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(AllForOne), "Filter", [typeof(CardModel)]);
            yield return FirstPredicate(AccessTools.Inner(typeof(Jackpot), "<>c"), "OnPlay", typeof(CardModel));
            yield return FirstPredicate(AccessTools.Inner(typeof(PowerCell), "<>c"),
                nameof(PowerCell.BeforeSideTurnStart), typeof(CardModel));
        }

        private static bool Prefix(CardModel __0, ref bool __result)
        {
            if (__0 is not ExtraDeckCard)
                return true;

            __result = false;
            return false;
        }
    }

    [HarmonyPatch]
    private static class ScrapeDiscard
    {
        private static MethodBase TargetMethod() =>
            FirstPredicate(AccessTools.Inner(typeof(Scrape), "<>c"), "OnPlay", typeof(CardModel));

        private static bool Prefix(CardModel __0, ref bool __result)
        {
            if (__0 is not ExtraDeckCard)
                return true;

            // Scrape selects the nonzero cards to discard.
            __result = true;
            return false;
        }
    }

    // The compiler's method index can change between releases. Only the first
    // predicate tests cost. Power Cell's remaining predicates test keywords.
    private static MethodInfo FirstPredicate(Type type, string method, Type argument) =>
        AccessTools.GetDeclaredMethods(type).Single(candidate =>
            candidate.Name.StartsWith($"<{method}>b__", StringComparison.Ordinal)
            && candidate.Name.EndsWith("_0", StringComparison.Ordinal)
            && candidate.ReturnType == typeof(bool)
            && candidate.GetParameters() is [{ ParameterType: var parameter }] && parameter == argument);
}
