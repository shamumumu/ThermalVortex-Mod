using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.AddResultsInternal))]
internal static class RaAttackDamageHistoryPatch
{
    private static readonly ConditionalWeakTable<Creature, DamageTotal> Totals = new();

    private static void Postfix(AttackCommand __instance)
    {
        var combat = __instance.Attacker?.CombatState;
        if (combat is null || __instance.Results.LastOrDefault() is not { } hit)
            return;

        foreach (var result in hit)
        {
            if (result.Receiver is not { IsEnemy: true } target)
                continue;

            // The native result records actual HP lost separately from overkill.
            var hpLost = result.UnblockedDamage;
            if (hpLost == 0)
                continue;

            var total = Totals.GetValue(target, static _ => new DamageTotal());
            if (!ReferenceEquals(total.Combat, combat))
            {
                total.Combat = combat;
                total.Amount = 0;
            }
            total.Amount += hpLost;
        }
    }

    internal static int GetRecordedDamage(Creature target) =>
        target?.CombatState is { } combat
        && Totals.TryGetValue(target, out var total)
        && ReferenceEquals(total.Combat, combat)
            ? total.Amount
            : 0;

    private sealed class DamageTotal
    {
        internal ICombatState Combat { get; set; }
        internal int Amount { get; set; }
    }
}
