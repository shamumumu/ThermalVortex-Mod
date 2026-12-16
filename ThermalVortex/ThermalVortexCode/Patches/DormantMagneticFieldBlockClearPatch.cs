using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Patches;

// Only the first preventer receives the native callback. If Barricade or
// another effect wins, keep its block result and still count this clear.
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPreventingBlockClear))]
internal static class DormantMagneticFieldBlockClearPatch
{
    private static void Prefix(AbstractModel __1, Creature __2, out DormantMagneticFieldPower __state) =>
        __state = __1 is DormantMagneticFieldPower ? null : __2?.GetPower<DormantMagneticFieldPower>();

    private static void Postfix(ICombatState __0, Creature __2, DormantMagneticFieldPower __state,
        bool __runOriginal, ref Task __result)
    {
        if (__runOriginal && __state is not null && __result is not null)
            __result = FinishClear(__result, __0, __2, __state);
    }

    private static async Task FinishClear(Task original, ICombatState combat, Creature creature,
        DormantMagneticFieldPower field)
    {
        await original;
        if (creature.IsAlive && ReferenceEquals(creature.CombatState, combat))
            await field.ConsumeLayer(creature);
    }
}
