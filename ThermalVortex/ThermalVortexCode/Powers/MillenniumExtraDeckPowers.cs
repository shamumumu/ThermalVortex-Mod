using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class ExodiaSummonerPower : ThermalVortexPower, IMillenniumPower, IMonsterFieldLeaveResolvedListener
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    // Even the early AfterPlayerTurnStart phase runs after the normal draw.
    public override async Task BeforeHandDraw(Player player, PlayerChoiceContext ctx, ICombatState combatState)
    {
        if (player?.Creature is not { IsAlive: true } creature || creature != Owner
            || !ReferenceEquals(creature.CombatState, combatState))
            return;

        var summoners = SharedMonsterField.GetMonsters(player).Where(MonsterIdentity.Matches<ExodiaSummoner>).ToArray();
        if (summoners.Length == 0)
        {
            await PowerCmd.Remove(this);
            return;
        }

        var isValid = MonsterFieldService.CaptureMaterialUseValidity(player);
        foreach (var summoner in summoners)
        {
            if (!isValid())
                return;
            if (!MonsterFieldService.IsOnField(summoner) || !SharedMonsterField.Contains(player, summoner.Owner))
                continue;

            var card = MillenniumExtraDeckGeneration.CreateRandomMainRewardMillenniumMonster(player);
            if (card is null)
                continue;

            ThermalVortexGeneratedCards.ApplyUpgradeLevel(card, MonsterIdentity.GetUpgradeLevel(summoner));
            Flash();
            var result = await ThermalVortexCommandCompat.AddGeneratedCardToCombat(
                card, PileType.Draw, player, CardPilePosition.Random);
            if (result.success && result.cardAdded?.Pile is { Type: PileType.Draw } drawPile)
                drawPile.InvokeCardAddFinished();
        }
    }

    public async Task AfterMonsterLeftFieldResolved(PlayerChoiceContext ctx, MonsterFieldLeaveEvent leaveEvent)
    {
        if (!SharedMonsterField.GetMonsters(Owner.Player).Any(MonsterIdentity.Matches<ExodiaSummoner>)
            && ReferenceEquals(Owner.GetPower<ExodiaSummonerPower>(), this))
            await PowerCmd.Remove(this);
    }
}
