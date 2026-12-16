using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.Patches;

// Combat ids survive GiveToAnotherPlayer. The old player's queued action can
// therefore resolve to a real card in the new player's hand.
[HarmonyPatch(typeof(PlayCardAction), "ExecuteAction")]
internal static class TransferredCardPlayPatch
{
    private static readonly ConditionalWeakTable<CardModel, object> Transferred = new();

    internal static void Track(CardModel card) => Transferred.GetValue(card, static _ => new object());

    internal static bool IsCurrent(PlayCardAction action, CardModel card) =>
        card is null || !Transferred.TryGetValue(card, out _)
        || !card.HasBeenRemovedFromState
            && ReferenceEquals(action.NetCombatCard.ToCardModelOrNull(), card)
            && CardSelectionHelper.IsCurrentPileCard(action.Player, card, PileType.Hand);

    private static bool Prefix(PlayCardAction __instance, ref Task __result)
    {
        if (IsCurrent(__instance, __instance.NetCombatCard.ToCardModelOrNull()))
            return true;

        // The executor has already entered Executing. Use the native missing-hand
        // cleanup so the action finishes normally, without switching to Canceled.
        NCardPlayQueue.Instance?.RemoveCardFromQueueForCancellation(__instance);
        __result = Task.CompletedTask;
        return false;
    }
}

[HarmonyPatch]
internal static class TransferredCardPaymentPatch
{
    private static MethodBase TargetMethod() =>
        MultiplayerAllyTargeting.GetAsyncBody(typeof(PlayCardAction), "ExecuteAction");

    private static CardPile CheckBeforePayment(CardPile pile, PlayCardAction action, CardModel card) =>
        TransferredCardPlayPatch.IsCurrent(action, card) ? pile : null;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        // After asynchronous target resolution the native hand check runs
        // synchronously through CanPlay and IsValidTarget to SpendResources.
        // A stale transfer follows its existing missing-hand branch.
        var code = instructions.ToList();
        var check = AccessTools.PropertyGetter(typeof(CardModel), nameof(CardModel.Pile));
        var index = code.FindIndex(instruction => instruction.Calls(check));
        var action = AccessTools.Field(__originalMethod.DeclaringType, "<>4__this");
        var card = AccessTools.Field(typeof(PlayCardAction), "_card");
        if (index < 0 || action is null || card is null
            || !code.Skip(index + 1).Any(instruction => instruction.operand is MethodInfo method
                && method.DeclaringType == typeof(CardModel) && method.Name == "SpendResources"))
            throw new InvalidOperationException("Cannot locate the queued card validation before payment.");

        code.InsertRange(index + 1,
        [
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldfld, action),
            new CodeInstruction(OpCodes.Dup),
            new CodeInstruction(OpCodes.Ldfld, card),
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TransferredCardPaymentPatch), nameof(CheckBeforePayment)))
        ]);
        return code;
    }
}
