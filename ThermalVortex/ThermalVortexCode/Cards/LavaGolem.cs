using BaseLib.Utils;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class LavaGolem : MonsterCard
{
    private const int RequiredMonsters = 2;

    public override string CustomPortraitPath => "lava_golem.png".BigCardImagePath();
    public override string PortraitPath => "lava_golem.png".CardImagePath();
    public override string BetaPortraitPath => PortraitPath;
    public override int MonsterMaxHp => 1;
    public override CardMultiplayerConstraint MultiplayerConstraint => CardMultiplayerConstraint.MultiplayerOnly;
    protected override bool HasSummonCapacityForPlay =>
        TryGetOwner() is { Creature.CombatState: { } combat } owner
        && combat.Players.Any(player => CanTargetTeammate(player.Creature));

    internal bool CanTargetTeammate(Creature target) =>
        MultiplayerCardRules.GetLivingAlly(TryGetOwner(), target) is { } ally
        && (CanPayLife(ally) || CanPayMonsters(SharedMonsterField.GetMonsters(ally)));

    public LavaGolem() : base(0, CardType.Attack, CardRarity.Rare, TargetType.AnyAlly)
    {
        WithDamage(49, 15);
        WithUpgradeVar("LifeLoss", 7, 8);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    // This monster places itself only after the teammate has paid. Its native
    // result is the discard pile if the selection or payment was unsuccessful.
    protected override CardLocation GetResultLocationForCardPlay() =>
        new(Owner, PileType.Discard, CardPilePosition.Bottom);

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var caster = Owner;
        if (!CanTargetTeammate(play.Target)
            || MultiplayerCardRules.GetLivingAlly(caster, play.Target) is not { } ally)
            return;

        var summoned = play.IsFirstInSeries ? this : CloneMonsterForReplay() as LavaGolem;
        if (summoned is null)
            return;

        if (await summoned.TryPaySummonCost(ctx, ally)
            && await MonsterFieldService.SpecialSummonFor(ctx, summoned, caster, this))
            return;

        if (!ReferenceEquals(summoned, this) && summoned.Pile is null)
            await EffectTargeting.RemoveUncommittedTransientCard(summoned);
    }

    internal override Task ReplayMonsterSummonEffect(PlayerChoiceContext ctx, CardPlay play) =>
        ResolveSummonAttack(ctx, this);

    // A Phantom supplies the body. The copied card is only a source of damage values.
    internal async Task ResolveSummonAttack(PlayerChoiceContext ctx, CardModel host)
    {
        if (host.Owner?.Creature is not { IsAlive: true, CombatState: not null })
            return;

        var target = MultiplayerCardRules.RandomEnemy(host.Owner);
        if (target is not null)
            await ThermalVortexCombatVfx.CardAttack(host, target, DynamicVars.Damage.BaseValue, 1).Execute(ctx);
    }

    private async Task<bool> TryPaySummonCost(PlayerChoiceContext ctx, Player ally)
    {
        var candidates = SharedMonsterField.GetMonsters(ally);
        if (CanPayMonsters(candidates))
        {
            var allowLife = CanPayLife(ally);
            var choice = await CardSelectionHelper.ChooseManyWithBack(ctx, Owner, candidates,
                allowLife ? "THERMALVORTEX-LAVA_GOLEM.materialOrLifePrompt" : "THERMALVORTEX-LAVA_GOLEM.materialPrompt",
                RequiredMonsters, RequiredMonsters, allowBack: allowLife);
            if (choice.Confirmed)
            {
                if (MultiplayerCardRules.GetLivingAlly(Owner, ally.Creature) is null
                    || choice.Selection.Count != RequiredMonsters
                    || choice.Selection.Any(material => !MonsterFieldService.IsOnField(material)
                        || !SharedMonsterField.Contains(ally, material.Owner))
                    || !CanPayMonsters(choice.Selection))
                    return false;

                var payments = choice.Selection.Select(material => (Card: material,
                    IsCurrent: MonsterFieldService.CaptureSharedFieldTarget(ally, material))).ToArray();
                using (MonsterFieldService.ReserveCapacitySlots(Owner))
                    foreach (var (material, isCurrent) in payments)
                    {
                        if (!isCurrent() || !await MonsterFieldService.TryUseFieldMaterialToDiscard(ctx, ally, material, this))
                            return false;
                    }
                return true;
            }
            if (!choice.WentBack)
                return false;
        }

        if (!CanPayLife(ally) || MultiplayerCardRules.GetLivingAlly(Owner, ally.Creature) is null)
            return false;

        var life = ally.Creature.CurrentHp;
        var payment = UpgradeVarValue("LifeLoss");
        using (MonsterFieldService.ReserveCapacitySlots(Owner))
            await CreatureCmd.SetCurrentHp(ally.Creature, life - payment);
        return true;
    }

    private bool CanPayLife(Player ally) => ally.Creature.CurrentHp >= UpgradeVarValue("LifeLoss")
        && MonsterFieldService.CanPlaceOnField(this);

    private bool CanPayMonsters(IReadOnlyList<CardModel> materials) => materials.Count >= RequiredMonsters
        && MonsterFieldService.CanPlaceOnFieldAfterRemoving(this, materials.Take(RequiredMonsters));
}
