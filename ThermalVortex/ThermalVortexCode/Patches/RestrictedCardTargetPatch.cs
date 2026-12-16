using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.Patches;

// CardModel.IsValidTarget is non-virtual. Apply the same card-specific rule to
// the native pointer UI, queued plays, and the shared automatic target picker.
[HarmonyPatch(typeof(CardModel), nameof(CardModel.IsValidTarget), [typeof(Creature)])]
internal static class RestrictedCardTargetPatch
{
    private static void Postfix(CardModel __instance, Creature __0, ref bool __result)
    {
        if (!__result)
            return;

        __result = __instance switch
        {
            Relinquished => Relinquished.IsMinion(__0),
            ChaosPhantom phantom when phantom.IsCompleteCopyOf<Relinquished>() => Relinquished.IsMinion(__0),
            DogmatikaPunishment punishment => punishment.HasLegalTargetAndCost(__0),
            _ when MultiplayerAllyTargeting.AppliesTo(__instance) =>
                MultiplayerAllyTargeting.IsLegalTarget(__instance, __0),
            _ => __result
        };
    }
}

internal static class MultiplayerAllyTargeting
{
    internal static bool AppliesTo(CardModel card) =>
        card is HundredArmedFormlessHand or AceChalice or TagDuelMode or DimensionGate or LavaGolem;

    internal static bool IsLegalTarget(CardModel card, Creature target) => card switch
    {
        LavaGolem golem => golem.CanTargetTeammate(target),
        TagDuelMode duel => duel.GetMergeTarget(target) is not null,
        _ => MultiplayerCardRules.GetLivingAlly(card.Owner, target) is not null
    };

    internal static IEnumerable<Creature> FilterTargets(IEnumerable<Creature> candidates, CardModel card) =>
        AppliesTo(card) ? candidates.Where(target => IsLegalTarget(card, target)) : candidates;

    internal static MethodBase GetAsyncBody(Type owner, string methodName)
    {
        var state = AccessTools.Method(owner, methodName)
            ?.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType;
        return AccessTools.Method(state, nameof(IAsyncStateMachine.MoveNext))
            ?? throw new InvalidOperationException($"Cannot locate {owner.Name}.{methodName}.");
    }

    internal static int FindAllyFilter(List<CodeInstruction> code, string creatureListGetter)
    {
        var getter = code.FindIndex(instruction => instruction.operand is MethodInfo method
            && method.Name == creatureListGetter);
        var where = getter < 0 ? -1 : code.FindIndex(getter + 1, instruction => instruction.operand is MethodInfo method
            && method.DeclaringType == typeof(Enumerable) && method.Name == nameof(Enumerable.Where));
        if (where < 0 || !code.Skip(getter + 1).Take(where - getter - 1).Any(instruction => instruction.opcode == OpCodes.Ldftn)
            || where - getter > 9)
            throw new InvalidOperationException("Cannot locate the native teammate filter.");
        return where;
    }
}

[HarmonyPatch]
internal static class MultiplayerAllyPlayablePatch
{
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(CardModel), nameof(CardModel.CanPlay),
        [typeof(UnplayableReason).MakeByRefType(), typeof(AbstractModel).MakeByRefType()]);

    private static void Postfix(CardModel __instance, ref UnplayableReason __0, ref bool __result)
    {
        if (!__result || !MultiplayerAllyTargeting.AppliesTo(__instance)
            || __instance.Owner?.Creature?.CombatState is not { } combat
            || combat.PlayerCreatures.Any(target => MultiplayerAllyTargeting.IsLegalTarget(__instance, target)))
            return;

        __0 |= UnplayableReason.BlockedByCardLogic;
        __result = false;
    }
}

[HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager.StartTargeting),
    [typeof(TargetType), typeof(Control), typeof(TargetMode), typeof(Func<bool>), typeof(Func<Node, bool>)])]
internal static class MultiplayerAllyPointerPatch
{
    private static void Prefix(Control __1, ref Func<Node, bool> __4)
    {
        if (__1 is not NCard { Model: { } card } || !MultiplayerAllyTargeting.AppliesTo(card))
            return;

        var original = __4;
        __4 = node =>
        {
            var target = node switch
            {
                NCreature creature => creature.Entity,
                NMultiplayerPlayerState player => player.Player.Creature,
                _ => null
            };
            return target is not null && MultiplayerAllyTargeting.IsLegalTarget(card, target)
                && original?.Invoke(node) != false;
        };
    }
}

[HarmonyPatch]
internal static class MultiplayerAllyControllerPatch
{
    private static MethodBase TargetMethod() =>
        MultiplayerAllyTargeting.GetAsyncBody(typeof(NControllerCardPlay), "SingleCreatureTargeting");

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        var filter = MultiplayerAllyTargeting.FindAllyFilter(code, "get_PlayerCreatures");
        var play = AccessTools.Field(__originalMethod.DeclaringType, "<>4__this");
        var card = AccessTools.PropertyGetter(typeof(NCardPlay), "Card");
        code.InsertRange(filter + 1,
        [
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldfld, play),
            new CodeInstruction(OpCodes.Call, card),
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(MultiplayerAllyTargeting), nameof(MultiplayerAllyTargeting.FilterTargets)))
        ]);
        return code;
    }
}

[HarmonyPatch]
internal static class MultiplayerAllyNativeAutoPlayPatch
{
    private static MethodBase TargetMethod() =>
        MultiplayerAllyTargeting.GetAsyncBody(typeof(CardCmd), nameof(CardCmd.AutoPlay));

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        var filter = MultiplayerAllyTargeting.FindAllyFilter(code, "get_Allies");
        var target = AccessTools.Field(__originalMethod.DeclaringType, "target");
        var closure = (FieldInfo)code[filter - 3].operand;
        var card = AccessTools.Field(closure.FieldType, "card");
        var assignment = code.FindIndex(filter + 1, instruction => instruction.opcode == OpCodes.Stfld
            && Equals(instruction.operand, target));
        if (card?.FieldType != typeof(CardModel) || assignment < 0 || assignment + 3 >= code.Count
            || code[assignment + 2].opcode != OpCodes.Ldfld || !Equals(code[assignment + 2].operand, target)
            || code[assignment + 3].opcode.FlowControl != FlowControl.Cond_Branch)
            throw new InvalidOperationException("Cannot locate native autoplay teammate validation.");

        CodeInstruction[] LoadCard() =>
        [
            new(OpCodes.Ldarg_0),
            new(OpCodes.Ldfld, closure),
            new(OpCodes.Ldfld, card)
        ];

        // Test the resolved target at the native no-target branch, after its
        // standard play gates and random selection have already run.
        code.InsertRange(assignment + 3, [.. LoadCard(),
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(MultiplayerAllyNativeAutoPlayPatch), nameof(ResolvedTargetIsLegal)))]);
        code.InsertRange(filter + 1, [.. LoadCard(),
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(MultiplayerAllyTargeting), nameof(MultiplayerAllyTargeting.FilterTargets)))]);
        return code;
    }

    private static bool ResolvedTargetIsLegal(Creature target, CardModel card) =>
        target is not null && (!MultiplayerAllyTargeting.AppliesTo(card) || MultiplayerAllyTargeting.IsLegalTarget(card, target));
}
