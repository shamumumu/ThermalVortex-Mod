using Godot;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Rewards;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.CombatTutorial;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.RewardPools;

internal enum ExtraDeckPackSource
{
    Combat,
    Merchant,
    Pray
}

internal static class ExtraDeckPacks
{
    private const int ExtraDeckRewardOptionCount = 3;
    private const int NormalCombatRewardPercent = 20;
    private const int CombatDropRollSalt = 3;

    internal static bool ShouldOfferCombatPack(Player player, CombatRoom room) => room.RoomType switch
    {
        RoomType.Elite or RoomType.Boss => true,
        RoomType.Monster => CreateRng(player, ExtraDeckPackSource.Combat, CombatDropRollSalt).NextInt(100) < NormalCombatRewardPercent,
        _ => false
    };

    internal static IReadOnlyList<CardModel> Create(
        Player player, AbstractRoom room, ExtraDeckPackSource source, int packIndex = 0)
    {
        if (room is null || player?.RunState is not RunState runState
            || player.GetRelic<ThermalVortexCore>() is not { } core)
        {
            return [];
        }

        var candidates = RewardPoolCatalog.GetExtraCandidates(multiplayer: runState.Players.Count > 1)
            .Where(card => card.IsAllowedInRun(runState) && core.IsExtraDeckRewardAllowed(card))
            .ToList();
        if (candidates.Count < ExtraDeckRewardOptionCount)
            return [];

        var rng = CreateRng(player, source, packIndex);
        var cards = new CardModel[ExtraDeckRewardOptionCount];
        for (var i = 0; i < cards.Length; i++)
        {
            var index = rng.NextInt(candidates.Count);
            cards[i] = runState.CreateCard(candidates[index], player);
            candidates.RemoveAt(index);
        }

        return cards;
    }

    private static Rng CreateRng(Player player, ExtraDeckPackSource source, int packIndex)
    {
        var runState = player.RunState;
        var roomOrdinal = runState.CurrentMapPointHistoryEntry?.Rooms.Count ?? runState.CurrentRoomCount;
        // The native player RNG adds the slot index (0–3) to the salt. Keep those
        // bits free in multiplayer without changing an existing solo run's offers.
        var packSalt = runState.Players.Count > 1 ? (uint)packIndex << 2 : (uint)packIndex;
        // Room IDs are reassigned when a save resumes. The map history preserves the room's ordinal.
        var salt = ((ulong)(uint)runState.TotalFloor << 32)
            | ((ulong)(uint)roomOrdinal << 8)
            | ((ulong)source << 4)
            | packSalt;
        return new Rng(player, ModelDb.Relic<ThermalVortexCore>().Id, salt);
    }

    internal static async Task<(CardModel Card, Func<Task> Sacrifice)> ChooseOption(
        Player player, IReadOnlyList<CardModel> cards, CardReward reward)
    {
        if (cards.Count != ExtraDeckRewardOptionCount)
            return default;

        var results = cards.Select(card => new CardCreationResult(card)).ToArray();
        List<CardRewardAlternative> alternatives =
        [
            new("Skip", PostAlternateCardRewardAction.EndSelectionAndDoNotCompleteReward)
        ];
        player.GetRelic<PaelsWing>()?.TryModifyCardRewardAlternatives(player, reward, alternatives);

        var choice = await SynchronizedPlayerChoice.Request(
            player,
            null,
            async cancellation => PlayerChoiceResult.FromIndex(await SelectLocalPackOption(
                player, results, alternatives, cancellation)),
            PlayerChoiceResult.FromIndex(null),
            "Extra Deck pack");
        int? index;
        try
        {
            index = choice?.AsIndexOrNull();
        }
        catch (InvalidOperationException exception)
        {
            MainFile.Logger.Info($"Extra Deck pack choice could not be decoded: {exception.Message}");
            return default;
        }

        if (index is not int selected || selected < 0)
            return default;
        if (selected < cards.Count)
            return (cards[selected], null);

        var alternativeIndex = selected - cards.Count;
        if (alternativeIndex >= alternatives.Count)
            return default;

        var selectedAlternative = alternatives[alternativeIndex];
        return selectedAlternative.AfterSelected == PostAlternateCardRewardAction.EndSelectionAndCompleteReward
            ? (null, selectedAlternative.OnSelect)
            : default;
    }

    private static async Task<int?> SelectLocalPackOption(
        Player player,
        CardCreationResult[] results,
        List<CardRewardAlternative> alternatives,
        CancellationToken cancellation)
    {
        if (RunManager.Instance?.CardSelectorStack?.GetSelector(player) is { } selector)
        {
            var selection = selector.GetSelectedCardReward(results, alternatives);
            if (selection.alternative is { } alternative)
            {
                var alternativeIndex = alternatives.FindIndex(option => ReferenceEquals(option, alternative));
                return alternativeIndex < 0 ? null : results.Length + alternativeIndex;
            }

            var cardIndex = Array.FindIndex(results, result => ReferenceEquals(result.Card, selection.card));
            return cardIndex < 0 ? null : cardIndex;
        }

        var overlays = NOverlayStack.Instance;
        if (!GodotObject.IsInstanceValid(overlays) || !overlays.IsInsideTree())
            return null;

        var screen = NCardRewardSelectionScreen.ShowScreen(results, alternatives);
        try
        {
            ShowFirstPackHint(screen);
            return await screen.OptionSelected().WaitAsync(cancellation);
        }
        finally
        {
            if (GodotObject.IsInstanceValid(overlays) && GodotObject.IsInstanceValid(screen)
                && !screen.IsQueuedForDeletion() && ReferenceEquals(screen.GetParent(), overlays))
            {
                overlays.Remove(screen);
            }
        }
    }

    private static void ShowFirstPackHint(NCardRewardSelectionScreen screen)
    {
        if (RewardPoolConfig.ExtraDeckPackTutorialSeen || !GodotObject.IsInstanceValid(screen))
            return;

        try
        {
            if (screen.GetNodeOrNull<Control>("UI/Banner") is not { } banner)
                return;

            var hint = TutorialStyle.Label(TutorialText.Choose(
                "选中的怪兽会加入额外牌组。先看看你的牌能不能凑齐它的素材。",
                "Your choice joins the Extra Deck. Check whether your cards can supply its Fusion Materials."),
                18, TutorialStyle.Bright);
            hint.Name = "ThermalVortexExtraDeckPackTutorialHint";
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.MouseFilter = Control.MouseFilterEnum.Ignore;
            banner.AddChild(hint);
            hint.AnchorTop = 1f;
            hint.AnchorRight = 1f;
            hint.AnchorBottom = 1f;
            hint.OffsetLeft = 40f;
            hint.OffsetTop = -73f;
            hint.OffsetRight = -40f;
            hint.OffsetBottom = -17f;

            if (hint.IsVisibleInTree())
            {
                RewardPoolConfig.ExtraDeckPackTutorialSeen = true;
                RewardPoolConfig.SaveTutorialProgress();
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info($"Could not show the extra deck pack tutorial hint: {ex.Message}");
        }
    }
}

internal sealed class ExtraDeckCombatPackReward(
    Player player, AbstractRoom room, IReadOnlyList<CardModel> cards)
    : CardReward(cards, CardCreationSource.Encounter, player, CardCreationOptions.ForRoom(player, room.RoomType))
{
    protected override async Task<bool> OnSelect()
    {
        var (card, sacrifice) = await ExtraDeckPacks.ChooseOption(Player, cards, this);
        if (sacrifice is not null)
        {
            await sacrifice();
            RecordChoice(null);
            return true;
        }

        if (card is null || Player.GetRelic<ThermalVortexCore>()?.TryGrantOwnedExtraDeckCard(card) != true)
            return false;

        RecordChoice(card);
        return true;
    }

    public override void OnSkipped() => RecordChoice(null);

    private void RecordChoice(CardModel picked)
    {
        var history = Player.RunState.CurrentMapPointHistoryEntry?.GetEntry(Player.NetId)?.CardChoices;
        if (history is null)
            return;

        foreach (var card in cards)
            history.Add(new CardChoiceHistoryEntry(card, ReferenceEquals(card, picked)));
    }
}
