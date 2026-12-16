using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(CardModel), "get_ShouldRetainThisTurn")]
internal static class MillenniumPieceRetainPatch
{
    [HarmonyPostfix]
    private static void ApplyTorsoRetain(CardModel __instance, ref bool __result)
    {
        if (__result
            || __instance?.Pile?.Type != PileType.Hand
            || __instance.Owner?.PlayerCombatState is null)
        {
            return;
        }

        var owner = __instance.Owner;
        __result = (owner.Creature.GetPower<ExodiaTorsoPower>()?.Amount > 0
                && MillenniumSeries.IsMillenniumCard(__instance))
            || (MillenniumSeries.IsSealedPiece(__instance)
                && CardPile.GetCards(owner, PileType.Hand)
                    .Any(card => MillenniumSeries.IsCardType(card, typeof(ExodiaTorso))));
    }
}
