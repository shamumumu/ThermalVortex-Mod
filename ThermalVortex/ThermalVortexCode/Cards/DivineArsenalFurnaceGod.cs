using BaseLib.Utils;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using ThermalVortex.ThermalVortexCode.MonsterField;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.Relics;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class DivineArsenalFurnaceGod : XyzMonsterCard
{
    public const int RequiredMaterials = 1;
    public const int BaseMaxHp = 6;
    private const int DamagePerCardPerMaterial = 5;
    private const int UpgradedDamagePerCardPerMaterial = 7;
    private int? _damageHandCountSnapshot;
    public override string CustomPortraitPath => "divine_arsenal_furnace_god.png".BigCardImagePath();
    public override string PortraitPath => "divine_arsenal_furnace_god.png".CardImagePath();
    public override string BetaPortraitPath => "divine_arsenal_furnace_god.png".CardImagePath();
    public override int MinimumMaterials => RequiredMaterials;
    public override int MonsterMaxHp => BaseMaxHp;
    protected override bool UsesVariableMaterialCostDisplay => true;

    public DivineArsenalFurnaceGod() : base(CardType.Attack, CardRarity.Basic, TargetType.AllEnemies)
    {
        WithFormulaDamage(
            DamagePerCardPerMaterial,
            UpgradedDamagePerCardPerMaterial,
            (card, _) => ((DivineArsenalFurnaceGod)card).GetDamageMultiplier());
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(KeywordExplanation("THERMALVORTEX-FUSION_MONSTER"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var materials = Math.Max(MinimumMaterials, Materials);
        if (materials <= 0)
            return;

        var owner = Owner;
        var valid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        var turn = owner.PlayerCombatState?.TurnNumber;
        bool IsCurrent() => valid() && ReferenceEquals(Owner, owner)
            && owner.PlayerCombatState.TurnNumber == turn;
        if (!IsCurrent())
            return;

        // The formula uses the original hand size. Draws during exhaustion
        // neither increase the damage nor become part of this same payment.
        var handCards = CardSelectionHelper.PileCards(owner, PileType.Hand)
            .Where(card => !ReferenceEquals(card, this))
            .ToList();
        var previousSnapshot = _damageHandCountSnapshot;
        _damageHandCountSnapshot = handCards.Count;
        try
        {
            if (IsResolvingAuthorizedExtraDeckSummon)
                await TcgMonsterCutinVfx.PlaySummonAsync(this, play);

            foreach (var card in handCards)
            {
                if (!IsCurrent())
                    return;
                await ExhaustPayment.TryExhaust(ctx, owner, card, PileType.Hand);
            }

            if (IsCurrent() && FormulaDamage.Calculate(null) > 0
                && owner.Creature.CombatState.HittableEnemies.Count > 0)
                await ThermalVortexCombatVfx.CardAttackAllEnemies(this, FormulaDamage, 1).Execute(ctx);
        }
        finally
        {
            _damageHandCountSnapshot = previousSnapshot;
        }

        if (IsCurrent())
            EndTurn();
    }

    protected override void OnUpgrade() => ConstructedUpgrade();

    private void EndTurn()
    {
        var manager = CombatManager.Instance;
        if (manager.IsOverOrEnding || !manager.IsPartOfPlayerTurn(Owner))
            return;

        PlayerCmd.EndTurn(Owner, false, null);
    }

    private int GetDamageMultiplier()
    {
        var owner = TryGetOwner();
        if (owner is null)
            return 0;

        return GetDamageHandCount() * GoddessSkirt.EffectMaterials(this);
    }

    internal int GetDamageHandCount() =>
        _damageHandCountSnapshot
        ?? (TryGetOwner() is { PlayerCombatState: not null } owner
            ? CardPile.GetCards(owner, PileType.Hand).Count(card => card != this)
            : 0);
}
