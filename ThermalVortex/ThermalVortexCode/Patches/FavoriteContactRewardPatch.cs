using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch]
internal static class FavoriteContactRewardPatch
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return GetAsyncBody(typeof(CardReward), "OnSelect");
        yield return GetAsyncBody(typeof(MerchantCardEntry), "OnTryPurchaseInternal");
    }

    private static MethodBase GetAsyncBody(Type owner, string methodName)
    {
        var state = AccessTools.Method(owner, methodName)
            ?.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType;
        return AccessTools.Method(state, nameof(IAsyncStateMachine.MoveNext))
            ?? throw new InvalidOperationException($"Cannot locate {owner.Name}.{methodName}.");
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> GrantToExtraDeck(IEnumerable<CodeInstruction> instructions)
    {
        var add = AccessTools.Method(typeof(CardPileCmd), nameof(CardPileCmd.Add),
            [typeof(CardModel), typeof(PileType), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool)]);
        var code = instructions.ToList();
        var insertions = code.Where(instruction => instruction.Calls(add)).ToList();
        if (insertions.Count != 1)
            throw new InvalidOperationException("Cannot locate the native reward card insertion.");

        insertions[0].operand = AccessTools.Method(typeof(FavoriteContactRewardPatch), nameof(AddCard));
        return code;
    }

    private static Task<CardPileAddResult> AddCard(
        CardModel card, PileType pile, CardPilePosition position, AbstractModel source, bool skipVisuals)
    {
        if (card is not FavoriteContact || pile != PileType.Deck)
            return CardPileCmd.Add(card, pile, position, source, skipVisuals);

        var owner = card.Owner;
        if (!ThermalVortexRewardFilters.IsNativeFavoriteContactReward(card, owner)
            || owner.GetRelic<ThermalVortexCore>() is not { } core)
            return Task.FromResult(new CardPileAddResult { success = false });

        var modified = Hook.ModifyCardBeingAddedToDeck(owner.RunState, card, out var modifyingModels);
        var granted = modified is FavoriteContact && core.TryGrantOwnedExtraDeckCard(modified);
        return Task.FromResult(new CardPileAddResult
        {
            success = granted,
            cardAdded = granted ? modified : null,
            modifyingModels = modifyingModels
        });
    }
}
