using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class SummonRulesPower : ThermalVortexPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    protected override IEnumerable<DynamicVar> CanonicalVars
    {
        get
        {
            foreach (var dynamicVar in base.CanonicalVars)
                yield return dynamicVar;

            yield return new MonsterFieldCapacityVar();
        }
    }

    public override LocString Description
    {
        get
        {
            var description = base.Description;
            description.Add("MonsterFieldCapacity", MonsterFieldService.GetCapacity(Owner));
            return description;
        }
    }

    public bool CanSummon(CardModel card) => MonsterFieldService.CanPlaceOnField(card);

    internal static Task ResolveFieldUpkeep(PlayerChoiceContext ctx, Player player) =>
        MonsterFieldOngoingEffects.ResolveUpkeep(ctx, player);

    public override Task BeforeCardPlayed(CardPlay cardPlay) =>
        YugiCardActionVfx.BeforeCardPlayed(Owner, cardPlay);

    internal static bool CanPlayMonster(CardModel card, AutoPlayType autoPlayType)
    {
        if (card is MillenniumCross cross)
            return cross.CanSummonExodia();

        if (!MonsterFieldService.IsFieldMonster(card))
            return true;

        if (card is XyzMonsterCard { IsExtraDeckSummonPlayAuthorized: false })
            return false;

        if (card is CyberNextDragon cyberNextDragon)
            return cyberNextDragon.CanSummonUsingHandMaterials();

        if (card is ChaosPhantom phantom && !phantom.CanCopyFromDiscard())
            return false;

        if (card is LavaGolem lavaGolem)
            return lavaGolem.CanSummonFromPlay;

        return card is MonsterCard && autoPlayType == AutoPlayType.None
            ? MonsterFieldService.CanNormalSummonOnField(card)
            : MonsterFieldService.CanPlaceOnField(card);
    }

    private sealed class MonsterFieldCapacityVar() :
        DynamicVar("MonsterFieldCapacity", MonsterFieldService.BaseCapacity)
    {
        private SummonRulesPower _rulesOwner;

        public override void SetOwner(AbstractModel owner)
        {
            base.SetOwner(owner);
            _rulesOwner = owner as SummonRulesPower;
        }

        public override string ToString() =>
            MonsterFieldService.GetCapacity(_rulesOwner?.Owner).ToString();
    }
}
