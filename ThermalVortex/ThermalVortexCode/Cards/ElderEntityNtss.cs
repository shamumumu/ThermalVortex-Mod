using BaseLib.Utils;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class ElderEntityNtss : MonsterCard, ICyberCopyableEffectProvider, IMonsterFieldLeaveListener
{
    public const int BaseMaxHp = 4;
    private const int BaseTriggerDamage = 10;
    private const int UpgradedTriggerDamage = 15;
    public override string CustomPortraitPath => "elder_entity_ntss.png".BigCardImagePath();
    public override string PortraitPath => "elder_entity_ntss.png".CardImagePath();
    public override string BetaPortraitPath => "elder_entity_ntss.png".CardImagePath();
    public override int MonsterMaxHp => BaseMaxHp;

    public ElderEntityNtss() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
    {
        WithUpgradeVar("Damage", BaseTriggerDamage, UpgradedTriggerDamage);
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-MONSTER"),
            KeywordExplanation("THERMALVORTEX-MATERIAL"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        await ResolveMonsterSummon(play);
    }

    public IEnumerable<ICyberCopyableEffect> CreateCyberCopyableEffects()
    {
        yield return new CyberMaterialDamageEffect(UpgradeVarValue("Damage"));
    }

    public Task AfterMonsterLeftField(PlayerChoiceContext ctx, MonsterFieldLeaveEvent leaveEvent) =>
        ReferenceEquals(leaveEvent.Card, this) && leaveEvent.WasUsedAsMaterial
            ? new CyberMaterialDamageEffect(UpgradeVarValue("Damage")).OnCyberLeavingField(ctx, this, leaveEvent)
            : Task.CompletedTask;

    protected override void OnUpgrade() => ConstructedUpgrade();
}
