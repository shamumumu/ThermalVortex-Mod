using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Patches;

internal static class MonsterFieldSummonModifierPatch
{
    private static bool UsesMonsterStats(CardModel card, CardPlay play) =>
        MonsterFieldService.IsFieldMonster(card)
        && (MonsterSummonEffects.IsAdditionalResolution(card)
            || MillenniumResolution.IsResolvingMonster(card)
            || play?.ResultPile == MonsterFieldPile.FieldPileType
            || (play is null && !MonsterFieldService.IsOnField(card)));

    // Skip only the named caster-side powers. Target vulnerability and native
    // defensive modifiers still use their ordinary game hooks.
    [HarmonyPatch]
    private static class AttackAdditive
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(StrengthPower), nameof(StrengthPower.ModifyDamageAdditive));
            yield return AccessTools.DeclaredMethod(typeof(VigorPower), nameof(VigorPower.ModifyDamageAdditive));
        }

        private static bool Prefix(CardModel __4, CardPlay __5, ref decimal __result)
        {
            if (!UsesMonsterStats(__4, __5))
                return true;
            __result = 0m;
            return false;
        }
    }

    [HarmonyPatch(typeof(WeakPower), nameof(WeakPower.ModifyDamageMultiplicative))]
    private static class AttackMultiplier
    {
        private static bool Prefix(CardModel __4, CardPlay __5, ref decimal __result)
        {
            if (!UsesMonsterStats(__4, __5))
                return true;
            __result = 1m;
            return false;
        }
    }

    [HarmonyPatch(typeof(DexterityPower), nameof(DexterityPower.ModifyBlockAdditive))]
    private static class BlockAdditive
    {
        private static bool Prefix(CardModel __3, CardPlay __4, ref decimal __result)
        {
            if (!UsesMonsterStats(__3, __4))
                return true;
            __result = 0m;
            return false;
        }
    }

    [HarmonyPatch(typeof(FrailPower), nameof(FrailPower.ModifyBlockMultiplicative))]
    private static class BlockMultiplier
    {
        private static bool Prefix(CardModel __3, CardPlay __4, ref decimal __result)
        {
            if (!UsesMonsterStats(__3, __4))
                return true;
            __result = 1m;
            return false;
        }
    }

    [HarmonyPatch(typeof(VigorPower), nameof(VigorPower.BeforeAttack))]
    private static class VigorSetup
    {
        private static bool Prefix(AttackCommand __0, ref Task __result) => SkipVigor(__0, ref __result);
    }

    [HarmonyPatch(typeof(VigorPower), nameof(VigorPower.AfterAttack))]
    private static class VigorConsumption
    {
        private static bool Prefix(AttackCommand __1, ref Task __result) => SkipVigor(__1, ref __result);
    }

    private static bool SkipVigor(AttackCommand attack, ref Task result)
    {
        if (!UsesMonsterStats(attack?.CardPlay?.Card ?? attack?.ModelSource as CardModel, attack?.CardPlay))
            return true;
        result = Task.CompletedTask;
        return false;
    }
}
