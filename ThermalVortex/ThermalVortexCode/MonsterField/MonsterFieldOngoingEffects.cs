using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Patches;

namespace ThermalVortex.ThermalVortexCode.MonsterField;

internal static class MonsterFieldOngoingEffects
{
    internal static async Task SynchronizeBoard(PlayerChoiceContext ctx, Player member)
    {
        MacroCosmosPower.ReconcileCombat(member.Creature);
        foreach (var player in SharedMonsterField.GetMembers(member))
            CyberDragon.RefreshSpecialSummonCosts(player);

        foreach (var card in SharedMonsterField.GetMonsters(member).ToArray())
            await CyberDevourState.SynchronizePersistentEffects(ctx, card);

        await SynchronizeBoardPowers(ctx, member);
    }

    internal static async Task SynchronizeBoardPowers(PlayerChoiceContext ctx, Player member)
    {
        if (member?.Creature?.CombatState is null || CombatManager.Instance.IsOverOrEnding)
            return;

        // Recomputing field auras is bookkeeping, even when a monster just
        // died during an enemy move. Do not inherit that enemy as the source.
        using var effectSource = AshBlossomActionNegation.EnterSource(null);
        ctx ??= new AutomaticPlayerChoiceContext();
        foreach (var player in SharedMonsterField.GetMembers(member).ToArray())
        {
            if (!player.Creature.IsAlive || CombatManager.Instance.IsOverOrEnding)
                continue;

            var board = SharedMonsterField.GetMonsters(player);
            var owned = MonsterFieldService.GetMonsters(player);
            await SetPresence<FullArmorThunderLancePower>(ctx, player, board.OfType<FullArmorThunderLance>().FirstOrDefault());
            await SetPresence<ExodiaSummonerPower>(ctx, player, board.FirstOrDefault(MonsterIdentity.Matches<ExodiaSummoner>));
            await SetPresence<CyberDragonInfinityPower>(ctx, player, owned.FirstOrDefault(CyberDragonInfinityPower.IsDevourer));
            await SetPresence<MillenniumTreasureGolemPower>(ctx, player, owned.OfType<MillenniumTreasureGolem>().FirstOrDefault());
            await SetPresence<AwakenedMillenniumPrimitivePower>(ctx, player, owned.OfType<AwakenedMillenniumPrimitive>().FirstOrDefault());
            await PhoenixRevivalPower.Synchronize(ctx, player);
        }
    }

    private static async Task SetPresence<T>(PlayerChoiceContext ctx, Player player, CardModel source)
        where T : PowerModel
    {
        var creature = player.Creature;
        var power = creature.GetPower<T>();
        if (source is not null && MonsterFieldService.IsOnField(source))
        {
            if (power is null && creature.IsAlive && !CombatManager.Instance.IsOverOrEnding)
                await ThermalVortexCommandCompat.ApplyPower<T>(ctx, creature, 1, creature, source, false);
            else if (power is FullArmorThunderLancePower lance)
                lance.RefreshFieldSources();
        }
        else if (power is not null)
        {
            await PowerCmd.Remove(power);
        }
    }

    internal static async Task AfterControlTransfer(PlayerChoiceContext ctx, CardModel card, Player previous, Player recipient)
    {
        ctx ??= new AutomaticPlayerChoiceContext();
        if (previous.Creature.GetPower<CyberDragonHerzPower>() is { } herz)
            await herz.TransferPendingSource(ctx, card, recipient);
        if (previous.Creature.GetPower<MillenniumSleepingTabletPower>() is { } tablet)
            await tablet.TransferPendingSource(ctx, card, recipient);
        if (previous.Creature.GetPower<RaTransitionPower>() is { } ra)
            await ra.TransferPendingSource(ctx, card, recipient);

        await CyberDevourState.SynchronizePersistentEffects(ctx, card);
        await SynchronizeBoardPowers(ctx, previous);
        if (!SharedMonsterField.Contains(previous, recipient))
            await SynchronizeBoardPowers(ctx, recipient);
    }

    internal static async Task ResolveUpkeep(PlayerChoiceContext ctx, Player player)
    {
        foreach (var monster in SharedMonsterField.GetMonsters(player).ToArray())
        {
            if (player.Creature?.IsAlive != true || CombatManager.Instance.IsOverOrEnding)
                return;
            if (!MonsterFieldService.IsOnField(monster) || !SharedMonsterField.Contains(player, monster.Owner))
                continue;

            await CyberDevourState.TriggerUpkeepEffects(ctx, monster, monster, player);
            if (MonsterFieldService.IsOnField(monster) && monster is ChaosPhantom phantom)
                await phantom.TriggerCopiedUpkeep(ctx, player);
        }
    }
}
