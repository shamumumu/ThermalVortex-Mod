using HarmonyLib;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(CardModel), nameof(CardModel.OnPlayWrapper))]
internal static class MillenniumResolutionPatch
{
    [HarmonyPrefix]
    private static void Capture(
        CardModel __instance,
        PlayerChoiceContext __0,
        out PlayResolution __state)
    {
        var stage = MonsterSummonEffects.BeginBoardChange(__instance.Owner?.Creature.CombatState, __0);
        try
        {
            __state = new PlayResolution(MillenniumResolution.EnterPlay(__instance, __0), stage);
        }
        catch
        {
            stage?.DetachCaller();
            throw;
        }
    }

    [HarmonyPostfix]
    private static void Complete(ref Task __result, PlayResolution __state)
    {
        if (__state is null)
            return;
        __state.Millennium.DetachCaller();
        if (__result is null)
        {
            __state.Millennium.Dispose();
            __state.Stage?.DetachCaller();
            return;
        }
        __result = MillenniumResolution.CompletePlay(__result, __state.Millennium);
        if (__state.Stage is { } stage)
        {
            stage.DetachCaller();
            __result = stage.Finish(__result);
        }
    }

    [HarmonyFinalizer]
    private static void OnSynchronousFailure(Exception __exception, PlayResolution __state)
    {
        if (__exception is not null)
        {
            __state?.Millennium.Dispose();
            __state?.Stage?.DetachCaller();
        }
    }

    private sealed record PlayResolution(MillenniumResolution.ResolutionHandle Millennium,
        MonsterSummonEffects.BoardChange Stage);
}
