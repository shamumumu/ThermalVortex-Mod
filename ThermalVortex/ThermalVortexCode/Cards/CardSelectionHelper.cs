using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Cards;

internal sealed class AutomaticPlayerChoiceContext : BlockingPlayerChoiceContext;

internal enum CardSelectionOutcome
{
    Confirmed,
    Back,
    Invalidated
}

internal readonly record struct CardSelectionResult<T>(
    CardSelectionOutcome Outcome,
    IReadOnlyList<T> Selection,
    bool WasPresented)
    where T : CardModel
{
    internal bool Confirmed => Outcome == CardSelectionOutcome.Confirmed;
    internal bool WentBack => Outcome == CardSelectionOutcome.Back;
    internal T FirstOrDefault => Selection is { Count: > 0 } ? Selection[0] : null;
}

internal static class CardSelectionHelper
{
    private const int BackChoice = 0;
    private const int InvalidatedChoice = -1;

    private static readonly ConditionalWeakTable<NSimpleCardSelectScreen, Func<CardModel, bool>> SelectionFilters = new();

    internal static bool CanSelectDisplayedCard(NSimpleCardSelectScreen screen, CardModel card) =>
        !SelectionFilters.TryGetValue(screen, out var filter) || filter(card);

    private const string BackButtonScenePath = "res://scenes/ui/back_button.tscn";
    private static readonly System.Reflection.MethodInfo CompleteSimpleSelectionMethod =
        AccessTools.Method(typeof(NSimpleCardSelectScreen), "CompleteSelection");

    internal static async Task<CardModel> ChooseOne(
        PlayerChoiceContext ctx,
        Player owner,
        IReadOnlyList<CardModel> choices,
        string promptKey,
        bool cancelable = true,
        bool requireManualConfirmation = true,
        CardModel sourceCard = null,
        CardEffectSelectionPreview preview = null)
    {
        var selected = await ChooseMany(
            ctx,
            owner,
            choices,
            promptKey,
            1,
            1,
            cancelable,
            requireManualConfirmation: requireManualConfirmation,
            sourceCard: sourceCard,
            preview: preview);
        return selected.FirstOrDefault();
    }

    internal static async Task<CardModel> ChooseOptionalOne(
        PlayerChoiceContext ctx,
        Player owner,
        IReadOnlyList<CardModel> choices,
        string promptKey,
        CardModel sourceCard = null,
        CardEffectSelectionPreview preview = null)
    {
        var selected = await ChooseMany(
            ctx,
            owner,
            choices,
            promptKey,
            0,
            1,
            cancelable: true,
            automatedSelectionCount: 1,
            sourceCard: sourceCard,
            preview: preview);
        return selected.FirstOrDefault();
    }

    internal static async Task<IReadOnlyList<CardModel>> ChooseMany(
        PlayerChoiceContext ctx,
        Player owner,
        IReadOnlyList<CardModel> choices,
        string promptKey,
        int min,
        int max,
        bool cancelable = true,
        int? automatedSelectionCount = null,
        bool requireManualConfirmation = true,
        CardModel sourceCard = null,
        CardEffectSelectionPreview preview = null)
    {
        if (!IsValidChoiceRequest(ctx, owner, choices, min, max)
            || !TryPrepareChoiceOwners(owner, choices, promptKey))
            return [];

        var snapshot = new ChoiceSnapshot<CardModel>(owner, choices);
        if (!snapshot.IsActive())
            return [];

        if (IsAutomatedChoiceContext(ctx))
        {
            var selectionCount = Math.Clamp(automatedSelectionCount ?? min, min, Math.Min(max, snapshot.Cards.Count));
            return snapshot.Cards.Take(selectionCount).ToList();
        }

        var run = RunManager.Instance;
        if (run?.NetService?.Type is NetGameType.Host or NetGameType.Client or NetGameType.Replay
            && run.CardSelectorStack?.GetSelector(owner) is null)
        {
            // Mirror FromSimpleGrid's choice-id and action lifecycle. A fixed
            // selection still pauses and resumes, but has no recorded answer.
            UndoEndTurnForChoice(owner);
            var cards = snapshot.Cards;
            var fixedChoice = cards.Count == 0 || !requireManualConfirmation && cards.Count <= min
                ? PlayerChoiceResult.FromIndexes(Enumerable.Range(0, cards.Count).ToList())
                : null;
            var choice = await SynchronizedPlayerChoice.Request(
                owner, ctx,
                async cancellation => PlayerChoiceResult.FromIndexes(await SelectLocalIndexes(
                    owner, cards, new LocString("cards", promptKey), min, max, false, requireManualConfirmation,
                    sourceCard, preview, null, snapshot.IsActive, null, cancellation, cancelable)),
                PlayerChoiceResult.FromIndexes([]), promptKey, fixedChoice);

            // Native SimpleGrid replays use zero-based positions, including 0
            // for the first card. The Back-enabled screens have a separate codec.
            List<int> indexes;
            try
            {
                indexes = choice?.AsIndexes();
            }
            catch (InvalidOperationException)
            {
                return [];
            }

            if (indexes is null || indexes.Count < min || indexes.Count > max
                || indexes.Any(index => index < 0 || index >= cards.Count)
                || indexes.Distinct().Count() != indexes.Count)
                return [];

            var result = indexes.Select(index => cards[index]).ToArray();
            return snapshot.IsCurrent(result) ? result : [];
        }

        var prefs = new CardSelectorPrefs(new LocString("cards", promptKey), min, max)
        {
            Cancelable = cancelable,
            RequireManualConfirmation = requireManualConfirmation,
            PretendCardsCanBePlayed = true
        };
        using var previewRequest = CardEffectPreviewUi.ForSelection(sourceCard, preview);
        var selected = await CardSelectCmd.FromSimpleGrid(ctx, snapshot.Cards, owner, prefs);
        var resolved = ResolveSelectedCards(selected, snapshot.Cards);
        return snapshot.IsCurrent(resolved) ? resolved : [];
    }

    internal static Task<CardSelectionResult<T>> ChooseOneWithBack<T>(
        PlayerChoiceContext ctx,
        Player owner,
        IReadOnlyList<T> choices,
        string promptKey,
        bool allowBack,
        bool requireManualConfirmation = false,
        CardModel sourceCard = null,
        CardEffectSelectionPreview preview = null)
        where T : CardModel =>
        ChooseManyWithBack(
            ctx,
            owner,
            choices,
            promptKey,
            1,
            1,
            allowBack,
            requireManualConfirmation: requireManualConfirmation,
            sourceCard: sourceCard,
            preview: preview);

    internal static Task<CardSelectionResult<T>> ChooseManyWithBack<T>(
        PlayerChoiceContext ctx,
        Player owner,
        IReadOnlyList<T> choices,
        string promptKey,
        int min,
        int max,
        bool allowBack,
        int? automatedSelectionCount = null,
        bool requireManualConfirmation = true,
        CardModel sourceCard = null,
        CardEffectSelectionPreview preview = null,
        Func<CardModel, bool> canSelect = null,
        (CardModel Card, string PromptKey)? fixedPayment = null)
        where T : CardModel =>
        ChooseManyWithBack(ctx, owner, choices, new LocString("cards", promptKey), min, max,
            allowBack, automatedSelectionCount, requireManualConfirmation, sourceCard, preview, canSelect,
            allowBackForFixedChoice: false, fixedPayment: fixedPayment);

    internal static Task<CardSelectionResult<T>> ChooseManyWithBack<T>(
        PlayerChoiceContext ctx,
        Player owner,
        IReadOnlyList<T> choices,
        LocString prompt,
        int min,
        int max,
        bool allowBack,
        int? automatedSelectionCount = null,
        bool requireManualConfirmation = true,
        CardModel sourceCard = null,
        CardEffectSelectionPreview preview = null,
        Func<CardModel, bool> canSelect = null)
        where T : CardModel =>
        ChooseManyWithBack(ctx, owner, choices, prompt, min, max,
            allowBack, automatedSelectionCount, requireManualConfirmation, sourceCard, preview, canSelect,
            allowBackForFixedChoice: true);

    private static async Task<CardSelectionResult<T>> ChooseManyWithBack<T>(
        PlayerChoiceContext ctx,
        Player owner,
        IReadOnlyList<T> choices,
        LocString prompt,
        int min,
        int max,
        bool allowBack,
        int? automatedSelectionCount,
        bool requireManualConfirmation,
        CardModel sourceCard,
        CardEffectSelectionPreview preview,
        Func<CardModel, bool> canSelect,
        bool allowBackForFixedChoice,
        (CardModel Card, string PromptKey)? fixedPayment = null)
        where T : CardModel
    {
        if (!IsValidChoiceRequest(ctx, owner, choices, min, max)
            || !TryPrepareChoiceOwners(owner, choices, prompt.LocEntryKey))
            return Invalidated<T>();

        var snapshot = new ChoiceSnapshot<T>(owner, choices);
        if (!snapshot.IsActive())
            return Invalidated<T>();
        choices = snapshot.Cards;

        if (min == 0 && (choices.Count == 0 || canSelect is null && max == 0))
            return Confirmed<T>([], wasPresented: false);

        // Existing card choices recorded in replays skip fixed steps. A potion
        // may still need a Back button on its last remaining choice.
        if (canSelect is null && !(allowBack && allowBackForFixedChoice) && choices.Count == min
            && (min == 1 && max == 1 || !requireManualConfirmation))
            return Confirmed(choices.ToList(), wasPresented: false);

        var eligible = canSelect is null ? choices : choices.Where(card => canSelect(card)).ToList();
        if (eligible.Count < min)
            return Invalidated<T>();

        if (IsAutomatedChoiceContext(ctx))
        {
            var upperBound = Math.Min(max, eligible.Count);
            var selectionCount = Math.Clamp(automatedSelectionCount ?? min, min, upperBound);
            return Confirmed(eligible.Take(selectionCount).ToList(), wasPresented: false);
        }

        var runManager = RunManager.Instance;
        if (runManager?.CardSelectorStack?.GetSelector(owner) is { } selector)
        {
            var selected = max == 0 ? [] : await selector.GetSelectedCards(eligible, min, max);
            return TryResolveSelection(selected, eligible, min, max, out var resolved)
                && snapshot.IsCurrent(resolved, canSelect)
                ? Confirmed(resolved, wasPresented: false)
                : Invalidated<T>();
        }

        UndoEndTurnForChoice(owner);
        var operands = new ChoiceOperands<T>(owner, choices);

        // A one-of-one payment has never had its own choice ID. Confirm it
        // locally and synchronize only the final optional card (or skip).
        async Task<PlayerChoiceResult> SelectLocally(CancellationToken cancellation)
        {
            var automated = runManager?.CardSelectorStack?.LocalSelector is not null;
            while (!cancellation.IsCancellationRequested)
            {
                var indexes = await SelectLocalIndexes(
                    owner, choices, prompt, min, max, allowBack, requireManualConfirmation,
                    sourceCard, preview, canSelect, snapshot.IsActive, operands, cancellation);
                if (automated || fixedPayment is not { } cost || indexes.Count != 2)
                    return PlayerChoiceResult.FromIndexes(indexes);

                var selected = operands.Resolve(indexes[0], indexes[1]);
                bool StillAvailable() => !cancellation.IsCancellationRequested
                    && selected is not null && snapshot.IsCurrent([selected], canSelect);

                // Native selection completes before its overlay is removed.
                await Task.Yield();
                if (!StillAvailable())
                    break;

                CardModel[] payment = [cost.Card];
                var confirmation = await SelectLocalIndexes(
                    owner, payment, new LocString("cards", cost.PromptKey), 0, 1,
                    allowBack: true, requireManualConfirmation: true, sourceCard: null,
                    preview: null, canSelect: null, isChoiceActive: StillAvailable,
                    operands: new ChoiceOperands<CardModel>(owner, payment), cancellation: cancellation);
                if (confirmation is [BackChoice])
                {
                    await Task.Yield();
                    continue;
                }

                if (confirmation.Count == 0)
                    return PlayerChoiceResult.FromIndexes([]);
                if (confirmation.Count == 2 && StillAvailable())
                    return PlayerChoiceResult.FromIndexes(indexes);
                break;
            }

            return PlayerChoiceResult.FromIndexes([InvalidatedChoice]);
        }

        var choice = await SynchronizedPlayerChoice.Request(
            owner,
            ctx,
            SelectLocally,
            PlayerChoiceResult.FromIndexes([InvalidatedChoice]),
            prompt.LocEntryKey);

        List<int> taggedIndexes;
        try
        {
            taggedIndexes = choice?.AsIndexes();
        }
        catch (InvalidOperationException)
        {
            return Invalidated<T>(wasPresented: true);
        }

        var legacyReplayChoices = runManager?.NetService?.Type == NetGameType.Replay ? choices : null;
        var result = DecodeTaggedIndexes(taggedIndexes, operands, min, max, allowBack, legacyReplayChoices);
        return snapshot.IsCurrent(result.Selection, canSelect) ? result : Invalidated<T>(wasPresented: true);
    }

    internal static IReadOnlyList<CardModel> DrawPileCards(Player owner) =>
        PileCards(owner, PileType.Draw);

    internal static IReadOnlyList<CardModel> ExhaustPileCards(Player owner) =>
        PileCards(owner, PileType.Exhaust);

    internal static IReadOnlyList<CardModel> DiscardPileCards(Player owner) =>
        PileCards(owner, PileType.Discard);

    internal static async Task<bool> ReturnToDeck(
        CardModel card,
        CardPilePosition position,
        AbstractModel source)
    {
        if (card is null
            || card.HasBeenRemovedFromState
            || card.Pile?.IsCombatPile != true
            || MonsterFieldService.IsPending(card)
            || MonsterFieldService.IsOnField(card))
        {
            return false;
        }

        // A resolved Extra Deck monster has no pending-summon rollback ticket.
        // Transfer its existing identity and combat state directly, without
        // briefly inserting an undrawable monster into the ordinary draw pile.
        if (card is XyzMonsterCard extraMonster)
            return await ThermalVortexCore.ReturnToExtraDeck(extraMonster);

        var result = await CardPileCmd.Add(card, PileType.Draw, position, source, false);
        return result.success && ReferenceEquals(result.cardAdded, card);
    }

    internal static bool HasCardsAvailableForDraw(Player owner, int requiredCount)
    {
        if (requiredCount <= 0)
            return true;

        try
        {
            return DrawPileCards(owner).Count
                + DiscardPileCards(owner).Count(card => card is not XyzMonsterCard) >= requiredCount;
        }
        catch
        {
            return false;
        }
    }

    internal static async Task RefillDrawPileFromDiscardIfNeeded(
        PlayerChoiceContext ctx,
        Player owner,
        int requiredCount,
        AbstractModel source,
        Func<bool> isValid = null)
    {
        bool IsValid() => isValid?.Invoke() != false;
        if (requiredCount <= 0
            || !IsValid()
            || DrawPileCards(owner).Count >= requiredCount)
        {
            return;
        }

        // Extra Deck monsters return to their own deck before shuffling the
        // ordinary discard cards, and cannot pay an upcoming draw-pile cost.
        foreach (var extraMonster in DiscardPileCards(owner).OfType<XyzMonsterCard>().ToList())
        {
            if (!IsValid())
                return;
            if (IsCurrentPileCard(owner, extraMonster, PileType.Discard))
                await ReturnToDeck(extraMonster, CardPilePosition.Bottom, source);
        }
        if (!IsValid())
            return;

        var refill = DiscardPileCards(owner).Where(card => card is not XyzMonsterCard).ToList();
        var rng = owner?.RunState?.Rng?.Shuffle;
        if (refill.Count == 0 || rng is null)
            return;

        // Keep the existing draw-pile prefix in place. Only the discard pile
        // is shuffled, then appended so the original top cards stay on top.
        refill.StableShuffle(rng);
        Hook.ModifyShuffleOrder(owner.Creature.CombatState, owner, refill, false);
        var movedAny = false;
        foreach (var card in refill)
        {
            if (!IsValid())
                return;
            if (!IsCurrentPileCard(owner, card, PileType.Discard))
                continue;

            movedAny |= await ReturnToDeck(card, CardPilePosition.Bottom, source);
        }

        if (movedAny && IsValid())
            await Hook.AfterShuffle(owner.Creature.CombatState, ctx, owner);
    }

    internal static IReadOnlyList<CardModel> PileCards(Player owner, PileType pileType)
    {
        if (owner?.PlayerCombatState is null)
            return [];

        var pile = CardPile.Get(pileType, owner);
        return pile.Cards
            .Where(card =>
                ReferenceEquals(card?.Owner, owner)
                && ReferenceEquals(card.Pile, pile)
                && !MonsterFieldService.IsPending(card))
            .Distinct(new ReferenceComparer<CardModel>())
            .ToList();
    }

    internal static bool IsCurrentPileCard(Player owner, CardModel card, PileType pileType)
    {
        if (owner?.PlayerCombatState is null
            || card is null
            || !ReferenceEquals(card.Owner, owner)
            || MonsterFieldService.IsPending(card))
        {
            return false;
        }

        var pile = CardPile.Get(pileType, owner);
        return ReferenceEquals(card.Pile, pile)
            && pile.Cards.Any(candidate => ReferenceEquals(candidate, card));
    }

    internal static IReadOnlyList<CardModel> DrawPileMonsters(Player owner) =>
        DrawPileCards(owner).Where(MonsterFieldService.IsFieldMonster).ToList();

    internal static IReadOnlyList<CardModel> ExhaustPileMonsters(Player owner) =>
        ExhaustPileCards(owner).Where(MonsterFieldService.IsFieldMonster).ToList();

    internal static IReadOnlyList<CardModel> DiscardPileMonsters(Player owner) =>
        DiscardPileCards(owner).Where(MonsterFieldService.IsFieldMonster).ToList();

    internal static IReadOnlyList<CardModel> ExhaustPileCyberMonsters(Player owner) =>
        ExhaustPileCards(owner).Where(CyberSeries.IsCyberMonster).ToList();

    internal static IReadOnlyList<CardModel> DiscardPileCyberMonsters(Player owner) =>
        DiscardPileCards(owner).Where(CyberSeries.IsCyberMonster).ToList();

    private static IReadOnlyList<CardModel> ResolveSelectedCards(
        IEnumerable<CardModel> selected,
        IReadOnlyList<CardModel> choices)
    {
        if (selected is null)
            return [];

        var remaining = choices.ToList();
        var resolved = new List<CardModel>();
        foreach (var selectedCard in selected)
        {
            var index = remaining.FindIndex(candidate => ReferenceEquals(candidate, selectedCard));
            if (index < 0)
                return [];

            resolved.Add(remaining[index]);
            remaining.RemoveAt(index);
        }

        return resolved;
    }

    private static async Task<List<int>> SelectLocalIndexes<T>(
        Player owner,
        IReadOnlyList<T> choices,
        LocString prompt,
        int min,
        int max,
        bool allowBack,
        bool requireManualConfirmation,
        CardModel sourceCard,
        CardEffectSelectionPreview preview,
        Func<CardModel, bool> canSelect,
        Func<bool> isChoiceActive,
        ChoiceOperands<T> operands,
        CancellationToken cancellation,
        bool cancelable = false)
        where T : CardModel
    {
        var prefs = new CardSelectorPrefs(prompt, min, max)
        {
            Cancelable = cancelable,
            RequireManualConfirmation = requireManualConfirmation,
            PretendCardsCanBePlayed = true
        };
        NSimpleCardSelectScreen screen = null;
        NOverlayStack overlays = null;
        Task<IEnumerable<CardModel>> selection = null;
        var backRequested = false;
        var interrupted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var creature = owner.Creature;
        void OwnerDied(Creature _) => interrupted.TrySetResult();

        creature.Died += OwnerDied;
        try
        {
            if (!isChoiceActive())
                return [InvalidatedChoice];

            var localSelector = RunManager.Instance?.CardSelectorStack?.LocalSelector;
            IEnumerable<CardModel> selected;
            if (localSelector is not null)
            {
                var eligible = canSelect is null ? choices : choices.Where(card => canSelect(card)).ToList();
                selected = await localSelector.GetSelectedCards(eligible, min, max).WaitAsync(cancellation);
            }
            else
            {
                using var previewRequest = CardEffectPreviewUi.ForSelection(sourceCard, preview);
                overlays = NOverlayStack.Instance;
                if (!GodotObject.IsInstanceValid(overlays) || !overlays.IsInsideTree())
                    return [InvalidatedChoice];
                screen = NSimpleCardSelectScreen.Create(choices.Cast<CardModel>().ToList(), prefs);
                if (canSelect is not null)
                    SelectionFilters.Add(screen, canSelect);

                if (allowBack)
                {
                    AttachBackButton(screen, () =>
                    {
                        if (backRequested)
                            return;

                        backRequested = true;
                        try
                        {
                            CompleteSimpleSelectionMethod.Invoke(screen, null);
                        }
                        catch (Exception exception)
                        {
                            MainFile.Logger.Info($"Card selection Back failed prompt={prompt.LocEntryKey}: {exception.Message}");
                            interrupted.TrySetResult();
                        }
                    });
                }

                NPlayerHand.Instance?.CancelAllCardPlay();
                overlays.Push(screen);
                selection = screen.CardsSelected();
                if (await Task.WhenAny(selection, interrupted.Task).WaitAsync(cancellation) != selection)
                    return backRequested ? [BackChoice] : [InvalidatedChoice];
                selected = await selection;
            }

            if (backRequested)
                return [BackChoice];
            if (!TryResolveSelection(selected, choices, min, max, out var resolved))
                return [InvalidatedChoice];
            return operands is null
                ? resolved.Select(card => FindReferenceIndex(choices, card)).ToList()
                : operands.Encode(resolved);
        }
        catch (OperationCanceledException)
        {
            return backRequested ? [BackChoice] : [InvalidatedChoice];
        }
        catch (Exception exception)
        {
            MainFile.Logger.Info($"Card selection unavailable prompt={prompt.LocEntryKey}: {exception.Message}");
            return [InvalidatedChoice];
        }
        finally
        {
            creature.Died -= OwnerDied;
            try
            {
                // Native completion removes its overlay after completing the task.
                if (selection?.IsCompleted != true && GodotObject.IsInstanceValid(screen) && !screen.IsQueuedForDeletion())
                {
                    if (GodotObject.IsInstanceValid(overlays) && ReferenceEquals(screen.GetParent(), overlays))
                        overlays.Remove(screen);
                    else if (screen.GetParent() is null)
                        screen.QueueFree();
                }
            }
            catch (Exception exception)
            {
                MainFile.Logger.Info($"Card selection cleanup failed prompt={prompt.LocEntryKey}: {exception.Message}");
            }
        }
    }

    private static NBackButton AttachBackButton(
        NSimpleCardSelectScreen screen,
        Action onBack)
    {
        if (CompleteSimpleSelectionMethod is null)
            throw new MissingMethodException(typeof(NSimpleCardSelectScreen).FullName, "CompleteSelection");

        var backButton = PreloadManager.Cache
            .GetScene(BackButtonScenePath)
            .Instantiate<NBackButton>();
        backButton.Name = "ThermalVortexChoiceBackButton";
        backButton.Released += _ => onBack();
        backButton.Ready += backButton.Enable;
        screen.AddChild(backButton);
        return backButton;
    }

    private static CardSelectionResult<T> DecodeTaggedIndexes<T>(
        IReadOnlyList<int> taggedIndexes,
        ChoiceOperands<T> operands,
        int min,
        int max,
        bool allowBack,
        IReadOnlyList<T> legacyReplayChoices)
        where T : CardModel
    {
        if (taggedIndexes is null)
            return Invalidated<T>(wasPresented: true);

        if (taggedIndexes.Count == 0)
        {
            return min == 0
                ? Confirmed<T>([], wasPresented: true)
                : Invalidated<T>(wasPresented: true);
        }

        if (taggedIndexes.Count == 1 && taggedIndexes[0] == BackChoice)
        {
            return allowBack
                ? Back<T>()
                : Invalidated<T>(wasPresented: true);
        }

        // Pre-1.3 replays recorded positive, one-based candidate positions.
        if (legacyReplayChoices is not null && taggedIndexes.All(index => index > 0))
        {
            if (taggedIndexes.Any(index => index > legacyReplayChoices.Count))
                return Invalidated<T>(wasPresented: true);
            var legacySelection = taggedIndexes.Select(index => legacyReplayChoices[index - 1]);
            return TryResolveSelection(legacySelection, legacyReplayChoices, min, max, out var resolved)
                ? Confirmed(resolved, wasPresented: true)
                : Invalidated<T>(wasPresented: true);
        }

        var selectionCount = taggedIndexes.Count / 2;
        if (taggedIndexes.Count % 2 != 0 || selectionCount < min || selectionCount > max)
            return Invalidated<T>(wasPresented: true);

        var selected = new List<T>(selectionCount);
        var seen = new HashSet<T>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < taggedIndexes.Count; index += 2)
        {
            var card = operands.Resolve(taggedIndexes[index], taggedIndexes[index + 1]);
            if (card is null || !seen.Add(card))
                return Invalidated<T>(wasPresented: true);

            selected.Add(card);
        }

        return Confirmed(selected, wasPresented: true);
    }

    private static bool TryResolveSelection<T>(
        IEnumerable<CardModel> selected,
        IReadOnlyList<T> choices,
        int min,
        int max,
        out List<T> resolved)
        where T : CardModel
    {
        resolved = [];
        if (selected is null)
            return false;

        var remaining = choices.ToList();
        foreach (var selectedCard in selected)
        {
            var index = remaining.FindIndex(candidate => ReferenceEquals(candidate, selectedCard));
            if (index < 0)
                return false;

            resolved.Add(remaining[index]);
            remaining.RemoveAt(index);
        }

        return resolved.Count >= min && resolved.Count <= max;
    }

    private static int FindReferenceIndex<T>(IReadOnlyList<T> choices, T selected)
        where T : CardModel
    {
        for (var index = 0; index < choices.Count; index++)
        {
            if (ReferenceEquals(choices[index], selected))
                return index;
        }

        return -1;
    }

    private static bool IsValidChoiceRequest<T>(
        PlayerChoiceContext ctx,
        Player owner,
        IReadOnlyList<T> choices,
        int min,
        int max)
        where T : CardModel =>
        ctx is not null
        && owner?.Creature is { IsAlive: true }
        && choices is not null
        && min >= 0
        && max >= min
        && choices.Count >= min;

    private static bool TryPrepareChoiceOwners<T>(
        Player owner,
        IReadOnlyList<T> choices,
        string promptKey)
        where T : CardModel
    {
        // Owner itself asserts mutability. Reject invalid entries before reading
        // it or changing any candidate, while the choice UI has not been opened.
        if (choices.Any(card => card is null || !card.IsMutable))
        {
            MainFile.Logger.Info(
                $"Card selection rejected prompt={promptKey}: choices must be non-null mutable cards.");
            return false;
        }

        // In combat, NSimpleCardSelectScreen initializes its pile controls from
        // the first card's Owner. An ownerless display option interrupts _Ready
        // and leaves the selection unusable (e.g. Grand Thief's gold offers).
        // Bind the same instances: native synchronization uses list indexes and
        // callers rely on reference identity and option-specific fields. These
        // display cards need no combat registration or pile insertion.
        foreach (var card in choices)
        {
            if (card.Owner is null)
                card.Owner = owner;
        }

        return true;
    }

    internal static void UndoEndTurnForChoice(Player owner)
    {
        var manager = CombatManager.Instance;
        if (owner.Creature.CombatState?.CurrentSide == CombatSide.Player
            && manager?.IsPlayerReadyToEndTurn(owner) == true)
        {
            manager.TryUndoReadyToEndTurn(owner);
        }
    }

    private static CardSelectionResult<T> Confirmed<T>(
        IReadOnlyList<T> selection,
        bool wasPresented)
        where T : CardModel =>
        new(CardSelectionOutcome.Confirmed, selection, wasPresented);

    private static CardSelectionResult<T> Back<T>()
        where T : CardModel =>
        new(CardSelectionOutcome.Back, [], true);

    private static CardSelectionResult<T> Invalidated<T>(bool wasPresented = false)
        where T : CardModel =>
        new(CardSelectionOutcome.Invalidated, [], wasPresented);

    internal static bool IsAutomatedChoiceContext(PlayerChoiceContext ctx) =>
        ctx is AutomaticPlayerChoiceContext;

    private sealed class ChoiceOperands<T> where T : CardModel
    {
        private const int CombatCard = -2;
        private const int DisplayCard = -3;
        private readonly Dictionary<T, (int Kind, int Value)> _encoded = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<int, T> _combatCards = [];
        private readonly List<T> _displayCards = [];

        internal ChoiceOperands(Player owner, IReadOnlyList<T> choices)
        {
            foreach (var choice in choices)
            {
                if (_encoded.ContainsKey(choice))
                    continue;

                if (owner.Creature.CombatState is not null && NetCombatCardDb.Instance.TryGetCardId(choice, out var id))
                {
                    var value = unchecked((int)id);
                    _combatCards.Add(value, choice);
                    _encoded.Add(choice, (CombatCard, value));
                }
                else
                {
                    // Display proxies have no native identity. Their ordinal is local to the display-only list.
                    _encoded.Add(choice, (DisplayCard, _displayCards.Count));
                    _displayCards.Add(choice);
                }
            }
        }

        internal List<int> Encode(IReadOnlyList<T> selected)
        {
            var result = new List<int>(selected.Count * 2);
            foreach (var card in selected)
            {
                var (kind, value) = _encoded[card];
                result.Add(kind);
                result.Add(value);
            }
            return result;
        }

        internal T Resolve(int kind, int value) => kind switch
        {
            CombatCard => _combatCards.GetValueOrDefault(value),
            DisplayCard when value >= 0 && value < _displayCards.Count => _displayCards[value],
            _ => null
        };
    }

    private sealed class ChoiceSnapshot<T>(Player owner, IReadOnlyList<T> choices) where T : CardModel
    {
        private readonly ICombatState _combat = owner.Creature.CombatState;
        private readonly PlayerCombatState _playerCombat = owner.PlayerCombatState;
        private readonly Player[] _owners = choices.Select(card => card.Owner).ToArray();
        private readonly CardPile[] _piles = choices.Select(card => card.Pile).ToArray();
        private readonly Func<bool>[] _fieldIncarnations = choices.Select(card => MonsterFieldService.IsOnField(card)
            ? MonsterFieldHealthService.CaptureFieldIncarnation(card) : null).ToArray();

        internal IReadOnlyList<T> Cards { get; } = choices.ToArray();

        internal bool IsActive() => owner.Creature.IsAlive
            && ReferenceEquals(owner.Creature.CombatState, _combat)
            && ReferenceEquals(owner.PlayerCombatState, _playerCombat)
            && (_combat is null || CombatManager.Instance?.IsOverOrEnding != true);

        internal bool IsCurrent(IReadOnlyList<T> selected, Func<CardModel, bool> canSelect = null)
        {
            if (!IsActive())
                return false;

            foreach (var card in selected)
            {
                var index = FindReferenceIndex(Cards, card);
                if (index < 0 || card.HasBeenRemovedFromState || !ReferenceEquals(card.Owner, _owners[index])
                    || !ReferenceEquals(card.Pile, _piles[index])
                    || _fieldIncarnations[index]?.Invoke() == false
                    || (canSelect is not null && !canSelect(card)))
                    return false;
            }

            return true;
        }
    }
}
