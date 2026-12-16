using BaseLib.Utils;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class PotOfDesires : MainDeckCard
{
    private const int RequiredDrawPileCards = 10;
    private const int CardsToDraw = 3;

    public override string CustomPortraitPath => "pot_of_desires.png".BigCardImagePath();
    public override string PortraitPath => "pot_of_desires.png".CardImagePath();
    public override string BetaPortraitPath => "pot_of_desires.png".CardImagePath();

    public PotOfDesires() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self)
    {
        WithCards(CardsToDraw, 0);
        WithCostUpgradeBy(-1);
        WithExplanations(NativeKeywordExplanation(CardKeyword.Exhaust));
    }

    protected override bool IsPlayable =>
        base.IsPlayable && CardSelectionHelper.HasCardsAvailableForDraw(Owner, RequiredDrawPileCards);

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var owner = Owner;
        var valid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        bool IsCurrent() => valid() && ReferenceEquals(Owner, owner);
        if (!IsCurrent())
            return;

        await CardSelectionHelper.RefillDrawPileFromDiscardIfNeeded(
            ctx,
            owner,
            RequiredDrawPileCards,
            this,
            IsCurrent);
        if (!IsCurrent())
            return;

        var topCards = CardSelectionHelper.DrawPileCards(owner)
            .Take(RequiredDrawPileCards)
            .ToList();
        if (topCards.Count < RequiredDrawPileCards)
            return;

        var history = CombatManager.Instance.History;
        var start = history.Entries.Count();
        foreach (var card in topCards)
        {
            if (!IsCurrent())
                return;

            // Runick Fountain can draw a later card in the locked ten. Only
            // that same draw is eligible in Hand, never a replacement card.
            var events = history.Entries.Skip(start);
            if (events.Any(entry => entry is CardPlayStartedEntry played && ReferenceEquals(played.CardPlay.Card, card)
                || entry is CardExhaustedEntry exhausted && ReferenceEquals(exhausted.Card, card)))
                return;
            var expected = card.Pile?.Type == PileType.Hand
                && events.OfType<CardDrawnEntry>().Any(entry => ReferenceEquals(entry.Card, card))
                    ? PileType.Hand
                    : PileType.Draw;
            if (!await ExhaustPayment.TryExhaust(ctx, owner, card, expected))
                return;
        }

        if (IsCurrent())
            await CardPileCmd.Draw(ctx, CardsToDraw, owner, false);
    }
}
