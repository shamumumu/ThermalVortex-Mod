using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Relics;
using ThermalVortex.ThermalVortexCode.RewardPools;
using ThermalVortexCharacter = ThermalVortex.ThermalVortexCode.Character.ThermalVortex;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(
    typeof(CardFactory),
    "CreateForReward",
    [typeof(Player), typeof(IEnumerable<CardModel>), typeof(CardCreationOptions)])]
internal static class CardFactoryEventCompatibilityPatch
{
    private static readonly HashSet<CardRarity> EncounterRewardRarities =
    [
        CardRarity.Common,
        CardRarity.Uncommon,
        CardRarity.Rare
    ];

    [HarmonyPrefix]
    private static void AllowRepeatedEventOptionsWhenPoolIsExhausted(
        Player player,
        ref IEnumerable<CardModel> blacklist,
        CardCreationOptions options)
    {
        if (player.Character is not ThermalVortexCharacter)
            return;

        if (RewardGrantPolicies.IsPassthrough(
                RewardGrantPolicies.ForCreationOptions(player, options)))
        {
            return;
        }

        var thermalVortexBlacklist = AddThermalVortexBlacklist(player, blacklist, options).ToList();
        blacklist = thermalVortexBlacklist;

        if (options.Source == CardCreationSource.Encounter)
        {
            if (!HasExhaustedEncounterRarity(player, thermalVortexBlacklist, options))
                return;

            blacklist = AddThermalVortexBlacklist(player, [], options).ToList();
            return;
        }

        if (options.Source == CardCreationSource.Shop)
            return;

        var blacklistedIds = thermalVortexBlacklist.Select(card => card.Id).ToHashSet();
        if (options.GetPossibleCards(player).Any(card =>
                IsNativeRewardRarity(card.Rarity)
                && !blacklistedIds.Contains(card.Id)))
            return;

        blacklist = AddThermalVortexBlacklist(player, [], options);
    }

    private static bool IsNativeRewardRarity(CardRarity rarity) =>
        rarity is CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare;

    private static bool HasExhaustedEncounterRarity(
        Player player,
        IReadOnlyCollection<CardModel> blacklist,
        CardCreationOptions options)
    {
        var blacklistedIds = blacklist.Select(card => card.Id).ToHashSet();
        return options.GetPossibleCards(player)
            .Where(card => IsMainDeckEncounterRewardCard(card, player))
            .GroupBy(card => card.Rarity)
            .Any(group => group.All(card => blacklistedIds.Contains(card.Id)));
    }

    private static bool IsMainDeckEncounterRewardCard(CardModel card, Player player) =>
        EncounterRewardRarities.Contains(card.Rarity)
        && card is not ExtraDeckCard
        && ThermalVortexRewardFilters.IsMainRewardCardForCurrentMode(card, player)
        && !ThermalVortexRewardFilters.IsAlwaysDirectRewardExcluded(card);

    private static IEnumerable<CardModel> AddThermalVortexBlacklist(
        Player player,
        IEnumerable<CardModel> blacklist,
        CardCreationOptions options)
    {
        foreach (var card in blacklist)
            yield return card;

        foreach (var requiredMain in RewardPoolCatalog.GetRequiredMainCards())
            yield return requiredMain;

        yield return ModelDb.Card<ElectromagneticCircle>();
        yield return ModelDb.Card<PrimalGodFara>();
        yield return ModelDb.Card<CyberDragon>();
        yield return ModelDb.Card<CyberLarva>();
        yield return ModelDb.Card<ExodiaLeftArm>();
        yield return ModelDb.Card<ExodiaRightArm>();
        yield return ModelDb.Card<ExodiaLeftLeg>();
        yield return ModelDb.Card<ExodiaRightLeg>();
        yield return ModelDb.Card<ExodiaTorso>();

        if (options.Source != CardCreationSource.Encounter)
            yield break;

        foreach (var card in GetPossibleExtraDeckCards(player, options))
            yield return card;
    }

    private static IEnumerable<CardModel> GetPossibleExtraDeckCards(Player player, CardCreationOptions options) =>
        options.GetPossibleCards(player).Where(card =>
            card is XyzMonsterCard && !ThermalVortexRewardFilters.IsNativeFavoriteContactReward(card, player));
}

[HarmonyPatch(
    typeof(CardFactory),
    nameof(CardFactory.CreateForReward),
    [typeof(Player), typeof(int), typeof(CardCreationOptions)])]
internal static class CardFactoryRewardCountCompatibilityPatch
{
    [HarmonyFinalizer]
    private static Exception FallbackWhenRewardPoolIsExhausted(
        Player player,
        int cardCount,
        CardCreationOptions options,
        ref IEnumerable<CardCreationResult> __result,
        Exception __exception)
    {
        if (__exception is null)
            return null;

        if (!RewardFallback.TryCreate(player, cardCount, options, __exception, out var fallbackResults))
            return __exception;

        __result = fallbackResults;
        return null;
    }
}

[HarmonyPatch(
    typeof(CardFactory),
    "CreateForReward",
    [typeof(Player), typeof(IEnumerable<CardModel>), typeof(CardCreationOptions)])]
internal static class CardFactoryPrivateRewardCompatibilityPatch
{
    [HarmonyFinalizer]
    private static Exception FallbackWhenPrivateRewardPoolIsExhausted(
        Player player,
        IEnumerable<CardModel> blacklist,
        CardCreationOptions options,
        ref CardModel __result,
        Exception __exception)
    {
        if (__exception is null)
            return null;

        if (!RewardFallback.TryCreate(player, 1, options, __exception, out var fallbackResults))
            return __exception;

        __result = fallbackResults.FirstOrDefault()?.Card;
        return __result is null ? __exception : null;
    }
}

internal static class RewardFallback
{
    internal static bool TryCreate(
        Player player,
        int cardCount,
        CardCreationOptions options,
        Exception exception,
        out IReadOnlyList<CardCreationResult> results)
    {
        results = [];

        if (!IsRewardGenerationFailure(exception)
            || player?.Character is not ThermalVortexCharacter
            || player.RunState is not RunState runState)
            return false;

        var candidates = GetCandidates(player, options).ToList();
        if (candidates.Count == 0)
            return false;

        var created = new List<CardCreationResult>();
        var rng = options?.RngOverride ?? player.PlayerRng.Rewards;
        for (var i = 0; i < Math.Max(1, cardCount); i++)
        {
            var selected = SelectFallback(rng, candidates);
            if (selected is null)
                break;

            created.Add(new CardCreationResult(runState.CreateCard(selected, player)));
            if (candidates.Count > 1)
                candidates.Remove(selected);
        }

        if (created.Count == 0)
            return false;

        results = created;
        return true;
    }

    private static IEnumerable<CardModel> GetCandidates(Player player, CardCreationOptions options)
    {
        var policy = RewardGrantPolicies.ForCreationOptions(player, options);
        if (RewardGrantPolicies.IsPassthrough(policy))
            yield break;

        var possibleCards = TryGetPossibleCards(player, options).ToList();
        IEnumerable<CardModel> sourceCards;
        if (RewardGrantPolicies.RequiresSelectedPool(policy))
        {
            sourceCards = RewardPoolCandidateResolver.ResolveCreationOptions(
                possibleCards,
                player,
                options,
                card => ThermalVortexRewardFilters.IsAllowedDirectReward(card, player, options)).Candidates;
        }
        else
        {
            // This is the exact legacy fallback used before constructed pools.
            sourceCards = possibleCards.Count > 0
                ? possibleCards
                : GetUnlockedCharacterCards(player);
        }

        var seenIds = new HashSet<string>();
        foreach (var card in sourceCards)
        {
            if (!seenIds.Add(card.Id?.ToString() ?? card.GetType().FullName ?? card.GetHashCode().ToString()))
                continue;

            if (IsValidRewardCandidate(card, player, options))
                yield return card;
        }
    }

    private static IEnumerable<CardModel> TryGetPossibleCards(Player player, CardCreationOptions options)
    {
        try
        {
            return options?.GetPossibleCards(player) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static IEnumerable<CardModel> GetUnlockedCharacterCards(Player player)
    {
        var cardPool = player.Character.CardPool;
        if (cardPool is null)
            return [];

        var multiplayerConstraint = player.RunState?.CardMultiplayerConstraint ?? CardMultiplayerConstraint.None;
        return cardPool.GetUnlockedCards(player.UnlockState, multiplayerConstraint);
    }

    private static bool IsValidRewardCandidate(CardModel card, Player player, CardCreationOptions options)
    {
        if (RewardGrantPolicies.RequiresSelectedPool(
                RewardGrantPolicies.ForCreationOptions(player, options)))
        {
            if (!RewardPoolCandidateResolver.IsCatalogMain(card, player)
                && !ThermalVortexRewardFilters.IsExtraDeckRewardCard(card)
                && !RewardPoolCandidateResolver.IsOrdinaryColorlessRewardCandidate(card))
            {
                return false;
            }
        }
        else if (card is not MainDeckCard
                 && !ThermalVortexRewardFilters.IsExtraDeckRewardCard(card))
        {
            return false;
        }

        if (!ThermalVortexRewardFilters.IsAllowedDirectReward(card, player, options))
            return false;

        if (card.Rarity is not CardRarity.Common and not CardRarity.Uncommon and not CardRarity.Rare)
            return false;

        return true;
    }

    private static bool IsRewardGenerationFailure(Exception exception) =>
        exception is InvalidOperationException
        && exception.Message.Contains("valid rarity", StringComparison.OrdinalIgnoreCase);

    private static CardModel SelectFallback(Rng rng, IReadOnlyList<CardModel> options)
    {
        if (options.Count == 0)
            return null;

        try
        {
            return rng?.NextItem(options) ?? options[0];
        }
        catch
        {
            return options[0];
        }
    }
}

[HarmonyPatch(
    typeof(CardFactory),
    nameof(CardFactory.CreateForMerchant),
    [typeof(Player), typeof(IEnumerable<CardModel>), typeof(IEnumerable<CardModel>), typeof(CardType)])]
internal static class CardFactoryMerchantTypeCompatibilityPatch
{
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> FilterStockAfterPoolModifiers(
        IEnumerable<CodeInstruction> instructions) =>
        MerchantCardStock.PatchPoolModifier(instructions, colorless: false);

    [HarmonyFinalizer]
    private static Exception FallbackWhenMerchantTypePoolIsExhausted(
        Player player,
        IEnumerable<CardModel> options,
        IEnumerable<CardModel> blacklist,
        CardType type,
        ref CardCreationResult __result,
        Exception __exception)
    {
        if (player?.Character is not ThermalVortexCharacter
            || __exception is not InvalidOperationException
            || !__exception.Message.StartsWith("Can't generate valid rarity for merchant card type ", StringComparison.Ordinal))
            return __exception;

        __result = MerchantCardStock.CreateFallback(
            player, options, blacklist, colorless: false, card => card.Type == type);
        return __result is null ? new MerchantCandidateUnavailableException() : null;
    }
}

[HarmonyPatch(
    typeof(CardFactory),
    nameof(CardFactory.CreateForMerchant),
    [typeof(Player), typeof(IEnumerable<CardModel>), typeof(IEnumerable<CardModel>), typeof(CardRarity)])]
internal static class CardFactoryMerchantRarityCompatibilityPatch
{
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> FilterStockAndCheckForEmptyRarityPool(
        IEnumerable<CodeInstruction> instructions)
    {
        var createCard = AccessTools.Method(typeof(ICardScope), nameof(ICardScope.CreateCard),
            [typeof(CardModel), typeof(Player)]);
        var code = MerchantCardStock.PatchPoolModifier(instructions, colorless: true);
        var calls = code.Where(instruction => instruction.Calls(createCard)).ToList();
        if (calls.Count != 1)
            throw new InvalidOperationException("Cannot identify the merchant rarity card creation call.");

        // The native rarity overload passes null to CreateCard when NextItem has no candidates.
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.Method(typeof(CardFactoryMerchantRarityCompatibilityPatch),
            nameof(CreateCardFromRarityPool));
        return code;
    }

    private static CardModel CreateCardFromRarityPool(ICardScope cardScope, CardModel card, Player player)
    {
        if (card is null && player?.Character is ThermalVortexCharacter)
            throw new MerchantCandidateUnavailableException();

        return cardScope.CreateCard(card, player);
    }

    [HarmonyFinalizer]
    private static Exception FallbackWhenMerchantRarityPoolIsExhausted(
        Player player,
        IEnumerable<CardModel> options,
        IEnumerable<CardModel> blacklist,
        CardRarity rarity,
        ref CardCreationResult __result,
        Exception __exception)
    {
        if (__exception is not MerchantCandidateUnavailableException)
            return __exception;

        __result = MerchantCardStock.CreateFallback(
            player, options, blacklist, colorless: true, card => card.Rarity == rarity);
        return __result is null ? __exception : null;
    }
}

internal sealed class MerchantCandidateUnavailableException()
    : InvalidOperationException("No eligible unstocked card remains in the merchant pool.");

[HarmonyPatch(typeof(MerchantCardEntry), nameof(MerchantCardEntry.Populate), [typeof(MerchantInventory)])]
internal static class MerchantCardEntryEmptyPoolPatch
{
    private static readonly Action<MerchantCardEntry> ClearStock =
        AccessTools.Method(typeof(MerchantCardEntry), "ClearAfterPurchase", Type.EmptyTypes)
            .CreateDelegate<Action<MerchantCardEntry>>();

    [HarmonyFinalizer]
    private static Exception LeaveSlotUnstocked(MerchantCardEntry __instance, Exception __exception)
    {
        if (__exception is not MerchantCandidateUnavailableException)
            return __exception;

        // The native UI already handles empty entries, including entries emptied by a purchase.
        ClearStock(__instance);
        return null;
    }
}

[HarmonyPatch(typeof(MerchantCardEntry), nameof(MerchantCardEntry.SetOnSale))]
internal static class MerchantCardEntryEmptySalePatch
{
    [HarmonyPrefix]
    private static bool SkipEmptyThermalVortexSlot(MerchantCardEntry __instance) =>
        __instance.IsStocked || __instance.Player?.Character is not ThermalVortexCharacter;
}

internal static class MerchantCardStock
{
    internal static List<CodeInstruction> PatchPoolModifier(
        IEnumerable<CodeInstruction> instructions,
        bool colorless)
    {
        var modifyPool = AccessTools.Method(typeof(Hook), nameof(Hook.ModifyMerchantCardPool),
            [typeof(IRunState), typeof(Player), typeof(IEnumerable<CardModel>)]);
        var code = instructions.ToList();
        var calls = code.Where(instruction => instruction.Calls(modifyPool)).ToList();
        if (calls.Count != 1)
            throw new InvalidOperationException("Cannot identify the merchant card pool modifier call.");

        calls[0].operand = AccessTools.Method(typeof(MerchantCardStock),
            colorless ? nameof(PrepareColorlessPool) : nameof(PrepareCharacterPool));
        return code;
    }

    private static IEnumerable<CardModel> PrepareCharacterPool(
        IRunState runState,
        Player player,
        IEnumerable<CardModel> options)
    {
        if (RewardGrantPolicies.IsConstructedMode(player))
            options = RewardPoolCandidateResolver.GetStableSelectedMainRewardCards(player);

        var favoriteContact = ModelDb.Card<FavoriteContact>();
        if (ThermalVortexRewardFilters.IsNativeFavoriteContactReward(favoriteContact, player)
            && !options.Any(card => card.Id == favoriteContact.Id))
            options = options.Append(favoriteContact);

        return PreparePool(runState, player, options, colorless: false);
    }

    private static IEnumerable<CardModel> PrepareColorlessPool(
        IRunState runState,
        Player player,
        IEnumerable<CardModel> options) =>
        PreparePool(runState, player, options, colorless: true);

    private static IEnumerable<CardModel> PreparePool(
        IRunState runState,
        Player player,
        IEnumerable<CardModel> options,
        bool colorless)
    {
        var modified = Hook.ModifyMerchantCardPool(runState, player, options);
        return player?.Character is ThermalVortexCharacter
            ? Filter(player, modified, colorless).ToList()
            : modified;
    }

    private static IEnumerable<CardModel> Filter(
        Player player,
        IEnumerable<CardModel> options,
        bool colorless)
    {
        var core = player.GetRelic<ThermalVortexCore>();
        var constraint = player.RunState.CardMultiplayerConstraint;
        return (options ?? [])
            .Where(card => card is { Rarity: CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare }
                && !ThermalVortexRewardFilters.IsAlwaysDirectRewardExcluded(card)
                && (!ThermalVortexRewardFilters.IsExtraDeckRewardCard(card)
                    || !colorless && ThermalVortexRewardFilters.IsNativeFavoriteContactReward(card, player))
                && RewardPoolCandidateResolver.MatchesMultiplayerConstraint(card, constraint)
                && (colorless
                    ? RewardPoolCandidateResolver.IsOrdinaryColorlessRewardCandidate(card)
                    : !RewardPoolCandidateResolver.IsOrdinaryColorlessRewardCandidate(card)
                        && (core?.IsConstructedRewardPoolEnabled != true
                            || (card is FavoriteContact
                                ? core.IsExtraDeckRewardAllowed(card)
                                : core.IsMainDeckRewardAllowed(card)))));
    }

    internal static CardCreationResult CreateFallback(
        Player player,
        IEnumerable<CardModel> options,
        IEnumerable<CardModel> blacklist,
        bool colorless,
        Func<CardModel, bool> preferredFilter)
    {
        var runState = player.RunState;
        var stockedIds = (blacklist ?? []).Select(card => card.Id).ToHashSet();
        var validOptions = Filter(player, options, colorless)
            .Where(card => card.IsAllowedInRun(runState) && !stockedIds.Contains(card.Id))
            .ToList();
        if (validOptions.Count == 0)
            return null;

        var preferredOptions = validOptions
            .Where(preferredFilter)
            .ToList();
        var selected = SelectFallback(player, preferredOptions.Count > 0 ? preferredOptions : validOptions);
        return new CardCreationResult(runState.CreateCard(selected, player));
    }

    private static CardModel SelectFallback(Player player, IReadOnlyList<CardModel> options)
    {
        if (options.Count == 0)
            return null;

        try
        {
            return player.PlayerRng.Shops.NextItem(options);
        }
        catch
        {
            return options[0];
        }
    }
}

[HarmonyPatch(
    typeof(CardFactory),
    nameof(CardFactory.GetDefaultTransformationOptions),
    [typeof(CardModel), typeof(bool)])]
internal static class ThermalVortexDefaultTransformPreviewPatch
{
    [HarmonyPrefix]
    private static bool ResolveOptions(CardModel __0, bool __1, ref IEnumerable<CardModel> __result)
    {
        if (!ThermalVortexTransformOptions.Handles(__0))
            return true;

        __result = ThermalVortexTransformOptions.Preview(__0, __1);
        return false;
    }
}

[HarmonyPatch(typeof(CardTransformation), MethodType.Constructor,
    [typeof(CardModel), typeof(IEnumerable<CardModel>)])]
internal static class ThermalVortexExplicitTransformPreviewPatch
{
    [HarmonyPrefix]
    private static void FilterOptions(CardModel __0, ref IEnumerable<CardModel> __1)
    {
        // NTransformPreview reads ReplacementOptions directly for this overload.
        if (__1 is not null && ThermalVortexTransformOptions.Handles(__0))
            __1 = ThermalVortexTransformOptions.Preview(__0, __0.CombatState is not null, __1);
    }
}

[HarmonyPatch(
    typeof(CardFactory),
    nameof(CardFactory.CreateRandomCardForTransform),
    [typeof(CardModel), typeof(bool), typeof(Rng)])]
internal static class CardFactoryThermalVortexDefaultTransformPatch
{
    [HarmonyPrefix]
    private static bool Create(CardModel __0, bool __1, Rng __2, ref CardModel __result)
    {
        if (!ThermalVortexTransformOptions.Handles(__0))
            return true;

        __result = ThermalVortexTransformOptions.Create(__0, __1, __2);
        return false;
    }
}

[HarmonyPatch(
    typeof(CardFactory),
    nameof(CardFactory.CreateRandomCardForTransform),
    [typeof(CardModel), typeof(IEnumerable<CardModel>), typeof(bool), typeof(Rng)])]
internal static class CardFactoryThermalVortexExplicitTransformPatch
{
    [HarmonyPrefix]
    private static bool Create(
        CardModel __0, IEnumerable<CardModel> __1, bool __2, Rng __3, ref CardModel __result)
    {
        if (__1 is null || !ThermalVortexTransformOptions.Handles(__0))
            return true;

        __result = ThermalVortexTransformOptions.Create(__0, __2, __3, __1);
        return false;
    }
}

internal static class ThermalVortexTransformOptions
{
    // Preserve the native pools for curses, statuses, quests, ancient, event,
    // token and colorless cards. Fixed replacements never enter these hooks.
    internal static bool Handles(CardModel source) =>
        source is { IsMutable: true } and not ExtraDeckCard
        && source.Owner?.Character is ThermalVortexCharacter
        && source.Rarity is (CardRarity.Basic or CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare)
        && source.Type is not (CardType.Quest or CardType.Curse or CardType.Status)
        && source.Pool is not null and not MegaCrit.Sts2.Core.Models.CardPools.ColorlessCardPool;

    internal static IEnumerable<CardModel> Preview(
        CardModel source, bool inCombat, IEnumerable<CardModel> explicitOptions = null)
    {
        var options = Resolve(source, inCombat, explicitOptions);
        // The preview cycles a non-empty list. Resolve excludes the source ID
        // again if this placeholder reaches the explicit factory overload.
        return options.Length > 0 ? options : [source];
    }

    internal static CardModel Create(
        CardModel source, bool inCombat, Rng rng, IEnumerable<CardModel> explicitOptions = null)
    {
        // Filter before drawing to avoid registering a discarded result or
        // advancing the transform RNG a second time.
        var options = Resolve(source, inCombat, explicitOptions);
        if (options.Length == 0)
        {
            RewardGrantDiagnostics.ObserveNoCandidateTransform(source);
            return source.CardScope.CloneCard(source);
        }

        return source.CardScope.CreateCard(rng.NextItem(options), source.Owner);
    }

    private static CardModel[] Resolve(
        CardModel source, bool inCombat, IEnumerable<CardModel> explicitOptions)
    {
        var player = source.Owner;
        var run = player.RunState;
        var manual = !inCombat && RewardGrantPolicies.IsManualMode(player);
        var options = explicitOptions ?? (manual
            ? RewardPoolCandidateResolver.GetStableSelectedMainRewardCards(player)
            : source.Pool.GetUnlockedCards(player.UnlockState, run.CardMultiplayerConstraint));
        var candidates = options.Where(card =>
            card is not null and not ExtraDeckCard
            && card.Id != source.Id
            && card.Rarity is (CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare)
            && card.IsTransformable
            && !ThermalVortexRewardFilters.IsAlwaysDirectRewardExcluded(card)
            && (!inCombat || card.CanBeGeneratedInCombat)
            && RewardPoolCandidateResolver.MatchesMultiplayerConstraint(card, run.CardMultiplayerConstraint)
            && card.IsAllowedInRun(run));

        if (!manual)
            return candidates.ToArray();

        if (explicitOptions is not null)
        {
            var core = player.GetRelic<ThermalVortexCore>();
            return candidates.Where(card => core.IsMainDeckRewardAllowed(card)
                || RewardPoolCandidateResolver.IsOrdinaryColorlessRewardCandidate(card)).ToArray();
        }

        var allSelected = candidates.ToArray();
        var samePool = allSelected.Where(card => card.Pool?.GetType() == source.Pool.GetType()).ToArray();
        return samePool.Length > 0 ? samePool : allSelected;
    }
}
