using BaseLib.Utils;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class CyberNextDragon : MonsterCard, ICyberMonster, ICyberDevourStats
{
    public const int BaseMaxHp = 5;
    private const int DamagePerMaterial = 7;
    private const int UpgradedDamagePerMaterial = 10;
    private int? _damageMaterialCountSnapshot;
    private int _resolvedMaterialCount;

    public override string CustomPortraitPath => "cyber_next_dragon.png".BigCardImagePath();
    public override string PortraitPath => "cyber_next_dragon.png".CardImagePath();
    public override string BetaPortraitPath => "cyber_next_dragon.png".CardImagePath();
    public override int MonsterMaxHp => BaseMaxHp;
    public int CyberAttackContribution => FormulaDamageUnit * Math.Max(1, _resolvedMaterialCount);

    public CyberNextDragon() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
    {
        WithFormulaDamage(
            DamagePerMaterial,
            UpgradedDamagePerMaterial,
            (card, _) => ((CyberNextDragon)card).GetDamageMaterialCount());
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-MONSTER"),
            KeywordExplanation("THERMALVORTEX-MATERIAL"),
            NativeKeywordExplanation(CardKeyword.Exhaust),
            CardPreviewExplanation<CyberLarva>(matchSourceUpgrade: false));
    }

    protected override bool IsPlayable =>
        base.IsPlayable && (TryGetOwner() is null || CanSummonUsingHandMaterials());

    internal bool CanSummonUsingHandMaterials() =>
        MonsterFieldService.CanPlaceOnField(ChaosPhantomCopyService.ResolveEffectHost(this))
        && HandMaterials().Any();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var host = ChaosPhantomCopyService.ResolveEffectHost(this);
        var owner = TryGetOwner();
        if (owner is null || !MonsterFieldService.CanPlaceOnField(host)
            || !play.IsFirstInSeries && MonsterFieldService.IsFull(owner))
            return;

        var materials = HandMaterials().ToList();
        if (materials.Count == 0)
            return;

        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        var used = 0;
        // Only a replay needs a second body. The first play (including a
        // Phantom's copy) already owns a physical slot during material hooks.
        using (play.IsFirstInSeries ? null : MonsterFieldService.ReserveCapacitySlots(owner))
        {
            foreach (var material in materials)
            {
                if (!isCombatValid())
                    return;
                bool CanPay() => isCombatValid() && !material.HasBeenRemovedFromState
                    && CardSelectionHelper.IsCurrentPileCard(owner, material, PileType.Hand);
                if (await MonsterFieldService.TryPayMaterial(ctx, material, PileType.Exhaust, this,
                    MonsterFieldLeaveReason.Material, CanPay, isCombatValid))
                    used++;
            }
        }

        if (!isCombatValid() || used == 0)
            return;

        _damageMaterialCountSnapshot = used;
        _resolvedMaterialCount = used;
        try
        {
            await ResolveMonsterSummon(play);
            await ReplayMonsterSummonEffect(ctx, play);
        }
        finally
        {
            _damageMaterialCountSnapshot = null;
        }
    }

    internal override async Task ReplayMonsterSummonEffect(PlayerChoiceContext ctx, CardPlay play)
    {
        if (play.Target is null || _resolvedMaterialCount <= 0)
            return;

        var inheritedAttack = CyberDevourState.GetInheritedAttackContribution(this);
        if (inheritedAttack <= 0)
        {
            await ThermalVortexCombatVfx.CardAttack(this, play.Target, FormulaDamageUnit, _resolvedMaterialCount)
                .Execute(ctx);
            return;
        }

        var firstAttack = ThermalVortexCombatVfx.CardAttack(this, play.Target, FormulaDamageUnit + inheritedAttack, 1);
        var remainingAttack = _resolvedMaterialCount > 1
            ? ThermalVortexCombatVfx.CardAttack(this, play.Target, FormulaDamageUnit, _resolvedMaterialCount - 1)
            : null;
        using var mainOutput = remainingAttack is not null
            ? CyberWeldingPower.BeginMainAttackOutput(this, firstAttack, remainingAttack)
            : null;
        await firstAttack.Execute(ctx);
        if (remainingAttack is not null)
            await remainingAttack.Execute(ctx);
    }

    protected override void OnUpgrade() => ConstructedUpgrade();

    private IEnumerable<CardModel> HandMaterials() =>
        CardSelectionHelper.PileCards(TryGetOwner(), PileType.Hand)
            .Where(card => card is CyberLarva);

    internal int GetDamageMaterialCount() =>
        _damageMaterialCountSnapshot ?? HandMaterials().Count();
}
