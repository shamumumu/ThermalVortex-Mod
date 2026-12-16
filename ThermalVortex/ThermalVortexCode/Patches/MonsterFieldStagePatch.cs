using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Relics;
using BoardChange = ThermalVortex.ThermalVortexCode.MonsterField.MonsterSummonEffects.BoardChange;

namespace ThermalVortex.ThermalVortexCode.Patches;

internal static class MonsterFieldStagePatch
{
    private static BoardChange Begin(CardModel card, PlayerChoiceContext ctx = null) =>
        card?.IsMutable == true ? MonsterSummonEffects.BeginBoardChange(card.Owner?.Creature.CombatState, ctx) : null;

    private static void Finish(BoardChange state, ref Task task)
    {
        if (state is null)
            return;
        state.DetachCaller();
        if (task is not null)
            task = state.Finish(task);
    }

    private static void Finish<T>(BoardChange state, ref Task<T> task)
    {
        if (state is null)
            return;
        state.DetachCaller();
        if (task is not null)
            task = state.Finish(task);
    }

    [HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Add),
        [typeof(IEnumerable<CardModel>), typeof(CardPile), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool), typeof(bool)])]
    private static class PileAdd
    {
        private static void Prefix(ref IEnumerable<CardModel> __0, CardPile __1, out BoardChange __state)
        {
            __state = null;
            if (__0 is null || __1?.IsCombatPile != true)
                return;
            __0 = __0 as IReadOnlyList<CardModel> ?? __0.ToList();
            __state = Begin(__0.FirstOrDefault(card => MonsterFieldService.IsFieldMonster(card)
                && (__1.Type == MonsterFieldPile.FieldPileType || MonsterFieldService.IsOnField(card))));
        }

        private static void Postfix(BoardChange __state, ref Task<IReadOnlyList<CardPileAddResult>> __result) =>
            Finish(__state, ref __result);

        private static void Finalizer(BoardChange __state) => __state?.DetachCaller();
    }

    [HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.RemoveFromCombat), [typeof(IEnumerable<CardModel>), typeof(bool)])]
    private static class CombatRemoval
    {
        private static void Prefix(ref IEnumerable<CardModel> __0, out BoardChange __state)
        {
            __state = null;
            if (__0 is null)
                return;
            __0 = __0 as IReadOnlyList<CardModel> ?? __0.ToList();
            __state = Begin(__0.FirstOrDefault(MonsterFieldService.IsOnField));
        }

        private static void Postfix(BoardChange __state, ref Task __result) => Finish(__state, ref __result);
        private static void Finalizer(BoardChange __state) => __state?.DetachCaller();
    }

    [HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.Kill),
        [typeof(IReadOnlyCollection<Creature>), typeof(CardModel), typeof(bool)])]
    private static class PlayerDeath
    {
        private static void Prefix(IReadOnlyCollection<Creature> __0, out DeathState __state)
        {
            __state = null;
            var players = __0?.Where(creature => creature.Player is not null)
                .Select(creature => new FieldBeforeDeath(creature.Player,
                    MonsterFieldService.GetDisplayCapacity(creature.Player),
                    MonsterFieldService.IsCapacityLimitIgnored(creature.Player)))
                .ToArray();
            if (players is not { Length: > 0 } || players[0].Player.Creature.CombatState is not { } combat)
                return;

            __state = new DeathState(combat, players, MonsterSummonEffects.BeginBoardChange(combat));
        }

        private static void Postfix(CardModel __1, DeathState __state, ref Task __result)
        {
            if (__state is null)
                return;

            // Reconcile before detaching the board change so destruction and
            // its callbacks join the same Stage resolution as the native death.
            __result = ReconcileAfterDeath(__result, __state, __1);
            Finish(__state.Stage, ref __result);
        }

        private static void Finalizer(DeathState __state) => __state?.Stage?.DetachCaller();

        private static async Task ReconcileAfterDeath(Task nativeDeath, DeathState state, CardModel source)
        {
            await nativeDeath;
            foreach (var snapshot in state.Players)
                if (snapshot.Player.Creature.IsDead)
                    snapshot.Player.GetRelic<TheKingBearsIt>()?.ClearContributions();
            if (CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false })
                return;

            var dead = state.Players.Where(snapshot => snapshot.Player.Creature is { IsDead: true } creature
                && ReferenceEquals(creature.CombatState, state.Combat)).ToArray();
            var ctx = new AutomaticPlayerChoiceContext();
            foreach (var snapshot in dead)
                await MonsterFieldHealthService.ExpireDeadPlayerProtections(ctx, snapshot.Player);

            var reconciled = new HashSet<Player>(ReferenceEqualityComparer.Instance);
            foreach (var snapshot in dead)
            {
                if (CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false })
                    return;
                if (reconciled.Contains(snapshot.Player))
                    continue;

                var members = SharedMonsterField.GetMembers(snapshot.Player);
                reconciled.UnionWith(members);
                var survivors = members.Where(member => member.Creature is { IsAlive: true } creature
                    && ReferenceEquals(creature.CombatState, state.Combat)).ToArray();
                if (survivors.Length == 0 || survivors.Any(MonsterFieldService.IsCapacityLimitIgnored))
                    continue;

                var survivor = survivors[0];
                var capacity = MonsterFieldService.GetDisplayCapacity(survivor);
                if (dead.Any(before => members.Contains(before.Player)
                    && (capacity < before.Capacity || before.IgnoredLimit)))
                {
                    await MonsterFieldHealthService.EnforceCapacity(ctx, survivor, source);
                }
            }
        }

        private sealed record DeathState(ICombatState Combat, FieldBeforeDeath[] Players, BoardChange Stage);
        private sealed record FieldBeforeDeath(Player Player, int Capacity, bool IgnoredLimit);
    }

    [HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.Apply),
        [typeof(PlayerChoiceContext), typeof(PowerModel), typeof(Creature), typeof(decimal), typeof(Creature), typeof(CardModel), typeof(bool)])]
    private static class CapacityApplication
    {
        private static void Prefix(PlayerChoiceContext __0, PowerModel __1, Creature __2, out BoardChange __state) =>
            __state = __1 is IMonsterFieldCapacityModifier ? MonsterSummonEffects.BeginBoardChange(__2?.CombatState, __0) : null;

        private static void Postfix(BoardChange __state, ref Task __result) => Finish(__state, ref __result);
        private static void Finalizer(BoardChange __state) => __state?.DetachCaller();
    }

    [HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.ModifyAmount),
        [typeof(PlayerChoiceContext), typeof(PowerModel), typeof(decimal), typeof(Creature), typeof(CardModel), typeof(bool)])]
    private static class CapacityModification
    {
        private static void Prefix(PlayerChoiceContext __0, PowerModel __1, out BoardChange __state) =>
            __state = __1 is IMonsterFieldCapacityModifier ? MonsterSummonEffects.BeginBoardChange(__1.Owner?.CombatState, __0) : null;

        private static void Postfix(BoardChange __state, ref Task<int> __result) => Finish(__state, ref __result);
        private static void Finalizer(BoardChange __state) => __state?.DetachCaller();
    }

    [HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.Remove), [typeof(PowerModel)])]
    private static class CapacityRemoval
    {
        private static void Prefix(PowerModel __0, out BoardChange __state) =>
            __state = __0 is IMonsterFieldCapacityModifier ? MonsterSummonEffects.BeginBoardChange(__0.Owner?.CombatState) : null;

        private static void Postfix(BoardChange __state, ref Task __result) => Finish(__state, ref __result);
        private static void Finalizer(BoardChange __state) => __state?.DetachCaller();
    }
}
