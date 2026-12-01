using BaseLib.Utils;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class Relinquished : XyzMonsterCard, IMonsterFieldEnterResolvedListener
{
    public const int RequiredMaterials = 1;
    private int? _absorbedMaxHp;
    private Creature _pendingTarget;

    public override string CustomPortraitPath => "relinquished.png".BigCardImagePath();
    public override string PortraitPath => "relinquished.png".CardImagePath();
    public override string BetaPortraitPath => "relinquished.png".CardImagePath();
    public override int MinimumMaterials => RequiredMaterials;
    public override int MaximumMaterials => RequiredMaterials;
    public override int MonsterMaxHp => _absorbedMaxHp ?? 1;

    public Relinquished() : base(CardType.Skill, CardRarity.Rare, TargetType.AnyEnemy)
    {
        WithUpgradeVar("ControlTurns", 3, 5);
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-FUSION_MONSTER"),
            KeywordExplanation("THERMALVORTEX-CONTROL"),
            KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override bool IsPlayable =>
        base.IsPlayable && (Owner is null || FindMinionTarget() is not null);

    protected override Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        _pendingTarget = IsMinion(play.Target) ? play.Target : null;
        return Task.CompletedTask;
    }

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _pendingTarget = null;
    }

    public override Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel source)
    {
        if (ReferenceEquals(card, this) && !MonsterFieldService.IsOnField(card))
            _pendingTarget = null;
        return Task.CompletedTask;
    }

    public async Task AfterMonsterEnteredFieldResolved(PlayerChoiceContext ctx, MonsterFieldEnterEvent enterEvent)
    {
        var target = _pendingTarget;
        _pendingTarget = null;
        if (target is null)
            return;

        var host = enterEvent.Card;
        var bound = await RelinquishedControlPower.TryBind(ctx, host, target, UpgradeVarValue("ControlTurns"));
        if (!bound)
            return;

        _absorbedMaxHp = target.MaxHp;
        if (host is ChaosPhantom phantom)
            phantom.SetCompleteCopyMaxHp(target.MaxHp);
    }

    protected override void OnUpgrade() => ConstructedUpgrade();

    private Creature FindMinionTarget() =>
        Owner?.Creature?.CombatState?.HittableEnemies?.FirstOrDefault(IsValidMinionTarget);

    private static bool IsValidMinionTarget(Creature creature) =>
        IsMinion(creature);

    public static bool IsMinion(Creature creature) =>
        creature?.IsAlive == true
        && creature.IsEnemy
        && creature.HasPower<MinionPower>();
}
