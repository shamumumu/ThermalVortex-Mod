using BaseLib.Utils;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Extensions;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class CyberSymbiosis : MainDeckCard
{
    public override string CustomPortraitPath => "cyber_symbiosis.png".BigCardImagePath();
    public override string PortraitPath => "cyber_symbiosis.png".CardImagePath();
    public override string BetaPortraitPath => "cyber_symbiosis.png".CardImagePath();

    public CyberSymbiosis() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self)
    {
        WithKeyword(CardKeyword.Exhaust, UpgradeType.Remove);
        WithExplanations(
            CardPreviewExplanation<CyberDragon>(matchSourceUpgrade: false),
            CardPreviewExplanation<CyberLarva>());
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var larvae = CyberSeries.GetCyberLarvaeGeneratedThisCombat(Owner);
        var dragons = CyberSeries.GetCyberDragonsGeneratedThisCombat(Owner);
        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(Owner);

        for (var i = 0; i < larvae && isCombatValid(); i++)
            await CyberSeries.GenerateCyberDragon(Owner, PileType.Hand, this, matchSourceUpgrade: false);
        for (var i = 0; i < dragons && isCombatValid(); i++)
            await CyberSeries.GenerateCyberLarvaToDiscard(Owner, this);
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}
