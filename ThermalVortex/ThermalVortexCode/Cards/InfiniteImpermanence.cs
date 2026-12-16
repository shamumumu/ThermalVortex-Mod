using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Commands;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class InfiniteImpermanence : MainDeckCard
{
    public override string CustomPortraitPath => "infinite_impermanence.png".BigCardImagePath();
    public override string PortraitPath => "infinite_impermanence.png".CardImagePath();
    public override string BetaPortraitPath => "infinite_impermanence.png".CardImagePath();

    public InfiniteImpermanence() : base(0, CardType.Skill, CardRarity.Rare, TargetType.AnyEnemy)
    {
        WithExplanations(KeywordExplanation("THERMALVORTEX-NEGATE"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        if (play.Target is not null)
            await ThermalVortexCommandCompat.ApplyPower<InfiniteImpermanencePower>(ctx, play.Target, 1, Owner.Creature, this, false);

        EnergyCost.AddThisCombat(1, false);
    }

    // Both manual and automatic plays pass through Hook.ShouldPlay. A parent
    // play (e.g. Havoc) is already in history before its OnPlay can start a child.
    internal bool MeetsPlayCondition()
    {
        if (!IsMutable || CurrentUpgradeLevel > 0 || Owner is not { } player)
            return true;

        if (player.Creature.CombatState is not { } combat || CombatManager.Instance?.History is not { } history)
            return (player.Creature.GetPower<TurnCardPlayTrackerPower>()?.CardsPlayedThisTurn ?? 0) == 0;

        return !history.CardPlaysStarted.Any(entry => entry.CardPlay.Player == player
            && !CardPlayCountExemption.IsExempt(entry.CardPlay) && entry.HappenedThisTurn(combat));
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}
