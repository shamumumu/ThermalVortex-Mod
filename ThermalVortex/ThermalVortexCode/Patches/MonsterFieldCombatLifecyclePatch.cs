using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(Player), nameof(Player.ResetCombatState))]
internal static class MonsterFieldCombatSetupPatch
{
    private static void Postfix(Player __instance)
    {
        SharedMonsterField.LeavePreviousCombat(__instance);
        // Gifts and potions can generate Cyber cards for players without the core.
        CyberSeries.ResetCombat(__instance);
        MonsterFieldService.AttachToCombat(__instance);
    }
}

[HarmonyPatch]
internal static class MonsterFieldDeadPlayerCleanupPatch
{
    private static readonly ConditionalWeakTable<PlayerCombatState, object> ForcedCleanup = new();

    internal static IDisposable ForceFieldCleanup(Player player)
    {
        var state = player?.PlayerCombatState;
        if (state is not null)
            ForcedCleanup.GetValue(state, static _ => new object());
        return new CleanupScope(player, state);
    }

    internal static bool HasForcedCleanup(PlayerCombatState state) => ForcedCleanup.TryGetValue(state, out _);

    internal static void CompleteEffect(PlayerCombatState state) => ForcedCleanup.Remove(state);

    private static MethodBase TargetMethod()
    {
        var cleanup = AccessTools.Method(typeof(CombatManager), "RemoveDeadPlayerCardsFromCombat",
            [typeof(CombatId?), typeof(Player)]);
        var stateMachine = cleanup?.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType
            ?? throw new InvalidOperationException("Native dead-player cleanup is not an async state machine.");
        return AccessTools.Method(stateMachine, nameof(IAsyncStateMachine.MoveNext));
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        var toArray = AccessTools.Method(typeof(List<CardModel>), nameof(List<CardModel>.ToArray), Type.EmptyTypes);
        var indexes = Enumerable.Range(0, code.Count).Where(index => code[index].Calls(toArray)).ToArray();
        var player = AccessTools.Field(__originalMethod.DeclaringType, "player");
        if (indexes.Length != 1 || player?.FieldType != typeof(Player))
            throw new InvalidOperationException("Native dead-player card collection has changed.");

        // Extend the original list after its combat and party-defeat checks.
        var materialize = code[indexes[0]];
        var loadPlayer = new CodeInstruction(OpCodes.Ldarg_0);
        loadPlayer.labels.AddRange(materialize.labels);
        loadPlayer.blocks.AddRange(materialize.blocks);
        materialize.labels.Clear();
        materialize.blocks.Clear();
        code.InsertRange(indexes[0],
        [
            loadPlayer,
            new CodeInstruction(OpCodes.Ldfld, player),
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(MonsterFieldDeadPlayerCleanupPatch), nameof(IncludeFieldCards)))
        ]);
        return code;
    }

    private static List<CardModel> IncludeFieldCards(List<CardModel> cards, Player player)
    {
        var force = player?.PlayerCombatState is { } state && ForcedCleanup.Remove(state);
        if ((force || SharedMonsterField.GetMembers(player).Count == 1) && MonsterFieldService.GetPile(player) is { } field)
            cards.AddRange(field.Cards);
        return cards;
    }

    private sealed class CleanupScope(Player player, PlayerCombatState combat) : IDisposable
    {
        public void Dispose()
        {
            // Death during the player's own card may defer pile removal until
            // the outermost native card or potion effect completes.
            if (combat is not null && (player.Creature?.IsDead != true
                || !CombatManager.Instance.IsExecutingCardOrPotionEffect(player)))
                ForcedCleanup.Remove(combat);
        }
    }
}

[HarmonyPatch(typeof(CombatManager), nameof(CombatManager.EndCardOrPotionEffect))]
internal static class MonsterFieldEndCardOrPotionEffectPatch
{
    private static void Postfix(CombatManager __instance, Player __1, ref Task __result)
    {
        if (__1?.PlayerCombatState is { } state && MonsterFieldDeadPlayerCleanupPatch.HasForcedCleanup(state)
            && !__instance.IsExecutingCardOrPotionEffect(__1))
            __result = Complete(__result, state);
    }

    private static async Task Complete(Task original, PlayerCombatState state)
    {
        try
        {
            await original;
        }
        finally
        {
            MonsterFieldDeadPlayerCleanupPatch.CompleteEffect(state);
        }
    }
}
