using BaseLib.Utils;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Commands;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class CyberDragonCore : MainDeckCard
{
    public override string CustomPortraitPath => "cyber_dragon_core.png".BigCardImagePath();
    public override string PortraitPath => "cyber_dragon_core.png".CardImagePath();
    public override string BetaPortraitPath => "cyber_dragon_core.png".CardImagePath();

    public CyberDragonCore() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self)
    {
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-MATERIAL"),
            CardPreviewExplanation<CyberDragon>(),
            CardPreviewExplanation<CyberLarva>(),
            KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override bool IsPlayable
    {
        get
        {
            var owner = TryGetOwner();
            return base.IsPlayable && (owner is null || GetValidMaterials(owner).Count > 0);
        }
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var owner = Owner;
        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        if (!isCombatValid())
            return;

        var validMaterials = GetValidMaterials(owner);
        var material = await CardSelectionHelper.ChooseOne(
            ctx,
            owner,
            validMaterials,
            "THERMALVORTEX-MATERIAL_MONSTER.selectionPrompt",
            false);
        if (!isCombatValid() || material is null
            || !GetValidMaterials(owner).Any(candidate => ReferenceEquals(candidate, material)))
            return;

        var dragon = CyberSeries.CreateGeneratedCard<CyberDragon>(owner, this);
        var played = false;
        if (dragon is not null)
        {
            var canUseMaterial = MonsterFieldService.CaptureSharedFieldTarget(owner, material);
            var paid = false;
            try
            {
                played = await EffectTargeting.PlayImmediately(
                    ctx,
                    owner,
                    dragon,
                    replacementSource: material,
                    canPrepare: canUseMaterial,
                    canExecute: () => paid,
                    isOperationValid: isCombatValid,
                    prepare: async () =>
                    {
                        if (!MonsterFieldService.CanPlaceOnField(dragon))
                            return;

                        paid = await MonsterFieldService.TryUseFieldMaterialToDiscard(ctx, owner, material, this);
                        if (!paid)
                            return;

                        dragon.SetToFreeThisTurn();
                        await ThermalVortexCommandCompat.AddGeneratedCardToCombat(
                            dragon,
                            PileType.Hand,
                            owner,
                            CardPilePosition.Top);
                        dragon.RefreshSpecialSummonCost();
                    });
            }
            finally
            {
                if (!played)
                    await EffectTargeting.RemoveUncommittedTransientCard(dragon);
            }
        }

        if (!played)
            return;

        await CyberSeries.GenerateCyberLarvaToDiscard(owner, this);
    }

    private IReadOnlyList<CardModel> GetValidMaterials(Player owner)
    {
        if (owner is null)
            return [];

        var dragon = ModelDb.Card<CyberDragon>()?.ToMutable() as CyberDragon;
        if (dragon is null)
            return [];

        dragon.Owner = owner;
        ThermalVortexGeneratedCards.MatchUpgrade(dragon, this);
        return SharedMonsterField.GetMonsters(owner)
            .Where(material => CanSummonAfterUsingMaterial(owner, dragon, material))
            .ToList();
    }

    private static bool CanSummonAfterUsingMaterial(
        Player owner,
        CardModel dragon,
        CardModel material)
    {
        if (!MonsterFieldService.CanPlaceOnFieldAfterRemoving(owner, [material]))
            return false;

        return EffectTargeting.CanPlayImmediately(owner, dragon, replacementSource: material);
    }

}
