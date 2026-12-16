using BaseLib.Utils;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.Relics;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class PotOfExtravagance : MainDeckCard
{
    private const int RequiredExtraDeckCards = 3;
    private const int CardsToDraw = 6;

    public override string CustomPortraitPath => "pot_of_extravagance.png".BigCardImagePath();
    public override string PortraitPath => "pot_of_extravagance.png".CardImagePath();
    public override string BetaPortraitPath => "pot_of_extravagance.png".CardImagePath();

    public PotOfExtravagance() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self)
    {
        WithCards(CardsToDraw, 0);
        WithCostUpgradeBy(-1);
        WithExplanations(
            ExtraDeckExplanation(),
            NativeKeywordExplanation(CardKeyword.Exhaust));
    }

    protected override bool IsPlayable =>
        base.IsPlayable && TryGetCore()?.RemainingExtraDeckCardCount >= RequiredExtraDeckCards;

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var core = TryGetCore();
        if (core is null)
            return;

        var owner = Owner;
        var isValid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        var consumed = await core.ConsumeRandomExtraDeckCards(ctx, RequiredExtraDeckCards);
        if (isValid() && consumed == RequiredExtraDeckCards)
            await CardPileCmd.Draw(ctx, CardsToDraw, owner, false);
    }

    private ThermalVortexCore TryGetCore()
    {
        try
        {
            return ThermalVortexCore.GetFusionCore(Owner);
        }
        catch
        {
            return null;
        }
    }
}
