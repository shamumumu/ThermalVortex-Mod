using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Potions;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(PotionModel), nameof(PotionModel.OnUseWrapper))]
internal static class MilitaryOrderPotionUsePatch
{
    private static bool Prefix(PotionModel __instance, PlayerChoiceContext __0, Creature __1, ref Task __result)
    {
        if (__instance is not MilitaryOrderPotion order || order.IsCommitting(__0))
            return true;

        // The native wrapper consumes the potion before calling OnUse.
        __result = order.ChooseOrderAndUse(__0, __1);
        return false;
    }
}
