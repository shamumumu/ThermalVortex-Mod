using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;
using NativeDamageGuardState = ThermalVortex.ThermalVortexCode.Patches.MonsterFieldDamageGuard.NativeDamageGuardState;

namespace ThermalVortex.ThermalVortexCode.Patches;

// All damage overloads and native attacks reach this implementation. The depth
// follows its continuations and excludes damage started by its own listeners.
[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.Damage),
    [typeof(PlayerChoiceContext), typeof(IEnumerable<DamageTargetData>), typeof(decimal),
     typeof(ValueProp), typeof(Creature), typeof(CardModel), typeof(CardPlay), typeof(ModifyDamageHookType)])]
internal static class MonsterFieldNativeDamageCallPatch
{
    private static bool Prefix(
        PlayerChoiceContext __0,
        ref IEnumerable<DamageTargetData> __1,
        decimal __2,
        ValueProp __3,
        Creature __4,
        CardModel __5,
        CardPlay __6,
        ModifyDamageHookType __7,
        out int? __state,
        ref Task<IEnumerable<DamageResult>> __result)
    {
        __state = null;
        if (__1 is not null && MonsterFieldDamageGuard.CanGuardAttack(__4))
        {
            var targets = __1 as IReadOnlyList<DamageTargetData> ?? __1.ToList();
            __1 = targets;
            if (EnemyActionDrawResolution.HasAttackObservers
                || targets.Any(data => MonsterFieldDamageGuard.HasFieldGuard(data.target)))
            {
                __result = MonsterFieldDamageGuard.ResolveNativeAttackAsync(__0, targets, () =>
                    CreatureCmd.Damage(__0, targets, __2, __3, __4, __5, __6, __7));
                return false;
            }
        }

        __state = MonsterFieldDamageGuard.EnterNativeDamageCall();
        return true;
    }

    private static void Postfix(int? __state)
    {
        if (__state is { } previous)
            MonsterFieldDamageGuard.RestoreNativeDamageCall(previous);
    }

    private static Exception Finalizer(Exception __exception, int? __state)
    {
        if (__state is { } previous)
            MonsterFieldDamageGuard.RestoreNativeDamageCall(previous);
        return __exception;
    }
}

[HarmonyPatch]
internal static class MonsterFieldNativeDamageResolutionPatch
{
    private static readonly AsyncLocal<NativeDamageGuardState> PlanningGuard = new();
    private static readonly AsyncLocal<DamageResult> CommittingBlock = new();

    private static readonly Func<IRunState, ICombatState, Creature, decimal, ValueProp, Creature, CardModel, DamagePreviewTiming,
        DamageResults> GetDamageResults = AccessTools.Method(typeof(CreatureCmd), "GetDamageResults")
        .CreateDelegate<Func<IRunState, ICombatState, Creature, decimal, ValueProp, Creature, CardModel, DamagePreviewTiming,
            DamageResults>>();

    private static readonly Func<IRunState, ICombatState, DamageResults, Task> ApplyDamageResults =
        AccessTools.Method(typeof(CreatureCmd), "ApplyDamageResults")
            .CreateDelegate<Func<IRunState, ICombatState, DamageResults, Task>>();

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod()
    {
        var damage = AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Damage),
            [typeof(PlayerChoiceContext), typeof(IEnumerable<DamageTargetData>), typeof(decimal),
             typeof(ValueProp), typeof(Creature), typeof(CardModel), typeof(CardPlay), typeof(ModifyDamageHookType)]);
        var stateMachine = damage?.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType;
        return AccessTools.Method(stateMachine, nameof(IAsyncStateMachine.MoveNext))
            ?? throw new InvalidOperationException("Cannot locate the native damage loop.");
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var afterModifiers = FindCall(code, AccessTools.Method(typeof(Hook), nameof(Hook.AfterModifyingDamageAmount)));
        // Native damage plans the hit VFX, then recalculates after BeforeDamageReceived.
        // Both reads use the same guard payment. Only the second plan is applied.
        var getResults = Enumerable.Range(0, code.Count).Where(i => code[i].Calls(GetDamageResults.Method)).ToArray();
        var beforeDamage = FindCall(code, AccessTools.Method(typeof(Hook), nameof(Hook.BeforeDamageReceived)));
        var applyResults = FindCall(code, ApplyDamageResults.Method);
        var afterBreak = FindCall(code, AccessTools.Method(typeof(Hook), nameof(Hook.AfterBlockBroken)));
        if (getResults.Length != 2 || !(afterModifiers < getResults[0] && getResults[0] < beforeDamage
            && beforeDamage < getResults[1] && getResults[1] < applyResults))
            throw new InvalidOperationException("The native damage loop no longer separates planning and application.");

        var arguments = CopyGuardArguments(code, beforeDamage);
        var type = typeof(MonsterFieldNativeDamageResolutionPatch);
        code[afterModifiers].operand = AccessTools.Method(type, nameof(PrepareAfterDamageModifiers));
        code[getResults[0]].operand = code[getResults[1]].operand = AccessTools.Method(type, nameof(PlanDamage));
        code[beforeDamage].operand = AccessTools.Method(type, nameof(RunRemainingBeforeDamage));
        code[applyResults].operand = AccessTools.Method(type, nameof(ApplyPlannedDamage));
        code[afterBreak].operand = AccessTools.Method(type, nameof(NotifyRemainingBlockBreak));

        arguments[0].labels.AddRange(code[afterModifiers].labels);
        arguments[0].blocks.AddRange(code[afterModifiers].blocks);
        code[afterModifiers].labels.Clear();
        code[afterModifiers].blocks.Clear();
        code.InsertRange(afterModifiers, arguments);
        return code;
    }

    private static int FindCall(IReadOnlyList<CodeInstruction> code, MethodInfo method)
    {
        var matches = Enumerable.Range(0, code.Count).Where(i => code[i].Calls(method)).ToList();
        return matches.Count == 1
            ? matches[0]
            : throw new InvalidOperationException($"Cannot identify the native damage call to {method?.Name}.");
    }

    private static List<CodeInstruction> CopyGuardArguments(List<CodeInstruction> code, int beforeDamage)
    {
        // Reuse the native BeforeDamageReceived argument loads. Run state, combat
        // state and card source are already on the stack at the earlier await.
        const int argumentInstructions = 17;
        var start = beforeDamage - argumentInstructions;
        if (start < 0)
            throw new InvalidOperationException("Cannot read the native before-damage arguments.");

        var arguments = new List<CodeInstruction>();
        foreach (var (offset, type) in new (int, Type)[]
        {
            (0, typeof(PlayerChoiceContext)), (6, typeof(Creature)), (8, typeof(decimal)),
            (10, typeof(ValueProp)), (13, typeof(Creature))
        })
        {
            var load = code[start + offset];
            var fieldLoad = code[start + offset + 1];
            var valueLoad = offset == 10 ? code[start + offset + 2] : fieldLoad;
            if (load.opcode != OpCodes.Ldarg_0 || fieldLoad.opcode != OpCodes.Ldfld
                || valueLoad.opcode != OpCodes.Ldfld || valueLoad.operand is not FieldInfo field
                || field.FieldType != type)
            {
                throw new InvalidOperationException("The native before-damage arguments have changed.");
            }
            arguments.Add(new CodeInstruction(load.opcode));
            arguments.Add(new CodeInstruction(fieldLoad.opcode, fieldLoad.operand));
            if (offset == 10)
                arguments.Add(new CodeInstruction(valueLoad.opcode, valueLoad.operand));
        }
        return arguments;
    }

    private static async Task PrepareAfterDamageModifiers(
        IRunState runState, ICombatState combatState, CardModel cardSource, IEnumerable<AbstractModel> modifiers,
        PlayerChoiceContext context, Creature target, decimal damage, ValueProp props, Creature dealer)
    {
        await Hook.AfterModifyingDamageAmount(runState, combatState, cardSource, modifiers);
        var guard = MonsterFieldDamageGuard.GetNativeGuard(target);
        if (guard is null)
            return;

        // The native loop now calculates and displays its damage plan before
        // the regular BeforeDamageReceived await. Guarded hits need the hook
        // and both absorption phases before that calculation.
        await Hook.BeforeDamageReceived(context, runState, combatState, target, damage, props, dealer, cardSource);
        guard.BeforeDamageRan = true;
        if (!MonsterFieldDamageGuard.CanPrepareNativeGuard(guard))
            return;

        MonsterFieldDamageGuard.CaptureNativeAttackSegment(target);
        var preBlockDamage = PreviewPreBlockRedirect(runState, combatState, target, damage, props, dealer,
            cardSource, guard);
        await MonsterFieldDamageGuard.PrepareNativeGuard(guard, preBlockDamage, props);
    }

    private static decimal PreviewPreBlockRedirect(
        IRunState runState, ICombatState combatState, Creature target, decimal damage, ValueProp props,
        Creature dealer, CardModel cardSource, NativeDamageGuardState guard)
    {
        // Wuppy and other pre-block redirects absorb damage before the player's shield.
        var receiver = Hook.ModifyPreBlockDamageTarget(combatState, target, damage, props, dealer);
        if (receiver is null)
            return damage;

        var hpLoss = Hook.ModifyHpLost(runState, combatState, target, damage, props, dealer, cardSource,
            DamagePreviewTiming.None, HpLossHookPhase.BeforeWuppy, out var modifiers);
        var preview = receiver.LoseHpInternal(hpLoss, true);
        guard.PreBlockRedirect = new DamageResult(receiver, props)
        {
            OriginalTarget = target,
            IntendedHpLoss = (int)damage,
            UnblockedDamage = preview.hpLost,
            WasTargetKilled = preview.killed,
            OverkillDamage = preview.overkillAmount
        };
        guard.BeforeWuppyModifiers = modifiers.ToList();
        return preview.overkillAmount;
    }

    private static DamageResults PlanDamage(
        IRunState runState, ICombatState combatState, Creature target, decimal damage, ValueProp props,
        Creature dealer, CardModel cardSource, DamagePreviewTiming timing)
    {
        if (MonsterFieldDamageGuard.GetNativeGuard(target) is not { Prepared: true } guard)
            return GetDamageResults(runState, combatState, target, damage, props, dealer, cardSource, timing);

        var previous = PlanningGuard.Value;
        DamageResults results;
        PlanningGuard.Value = guard;
        try
        {
            results = GetDamageResults(runState, combatState, target, guard.PreBlockDamage, props, dealer,
                cardSource, timing);
        }
        finally
        {
            PlanningGuard.Value = previous;
        }
        if (guard.PreBlockRedirect is not null)
        {
            results.preBlockRedirect = guard.PreBlockRedirect;
            results.beforeWuppyHpLossModifiers = guard.BeforeWuppyModifiers;
        }

        var blockResult = results.blockRedirect ?? results.original;
        blockResult.BlockedDamage = guard.BlockAbsorbed;
        blockResult.WasBlockBroken = guard.BlockWasBroken;
        blockResult.WasFullyBlocked &= guard.Absorbed == guard.BlockAbsorbed;
        guard.PlannedBlockResult = blockResult;
        return results;
    }

    private static async Task RunRemainingBeforeDamage(
        PlayerChoiceContext context, IRunState runState, ICombatState combatState, Creature target,
        decimal damage, ValueProp props, Creature dealer, CardModel cardSource)
    {
        if (MonsterFieldDamageGuard.GetNativeGuard(target)?.BeforeDamageRan == true)
            return;

        await Hook.BeforeDamageReceived(context, runState, combatState, target, damage, props, dealer, cardSource);
        MonsterFieldDamageGuard.CaptureNativeAttackSegment(target);
    }

    private static async Task ApplyPlannedDamage(IRunState runState, ICombatState combatState, DamageResults results)
    {
        var block = results.blockRedirect ?? results.original;
        var guard = MonsterFieldDamageGuard.GetNativeGuard(block.Receiver);
        if (block.BlockedDamage <= 0 || !ReferenceEquals(guard?.PlannedBlockResult, block))
        {
            await ApplyDamageResults(runState, combatState, results);
            return;
        }

        var previous = CommittingBlock.Value;
        CommittingBlock.Value = block;
        try
        {
            await ApplyDamageResults(runState, combatState, results);
        }
        finally
        {
            CommittingBlock.Value = previous;
        }
    }

    private static Task NotifyRemainingBlockBreak(
        ICombatState combatState, PlayerChoiceContext context, Creature target, Creature dealer) =>
        MonsterFieldDamageGuard.GetNativeGuard(target)?.BlockWasBroken == true
            ? Task.CompletedTask
            : Hook.AfterBlockBroken(combatState, context, target, dealer);

    internal static bool IsPlanningGuard(Creature target) =>
        PlanningGuard.Value is { } guard && ReferenceEquals(guard.Target, target)
        && ReferenceEquals(MonsterFieldDamageGuard.GetNativeGuard(target), guard);

    internal static bool TryGetPlannedBlock(Creature target, decimal damage, ValueProp props, bool dryRun,
        out decimal absorbed)
    {
        absorbed = 0;
        if (dryRun && IsPlanningGuard(target) && PlanningGuard.Value is { } guard
            && damage == guard.PreBlockDamage && props == guard.Props)
        {
            PlanningGuard.Value = null;
            absorbed = guard.Absorbed;
            return true;
        }
        if (!dryRun && CommittingBlock.Value is { } block && ReferenceEquals(block.Receiver, target)
            && ReferenceEquals(MonsterFieldDamageGuard.GetNativeGuard(target)?.PlannedBlockResult, block)
            && damage == block.BlockedDamage && props == block.Props)
        {
            // The guard already paid this block through LoseBlock.
            CommittingBlock.Value = null;
            absorbed = block.BlockedDamage;
            return true;
        }
        return false;
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyPreBlockDamageTarget))]
internal static class MonsterFieldNativePreBlockRedirectPatch
{
    private static bool Prefix(Creature __1, ref Creature __result)
    {
        if (!MonsterFieldNativeDamageResolutionPatch.IsPlanningGuard(__1))
            return true;
        __result = null;
        return false;
    }
}

[HarmonyPatch(typeof(Creature), nameof(Creature.DamageBlockInternal),
    [typeof(decimal), typeof(ValueProp), typeof(bool)])]
internal static class MonsterFieldNativeBlockPatch
{
    private static bool Prefix(Creature __instance, decimal __0, ValueProp __1, bool __2, ref decimal __result)
    {
        if (!MonsterFieldNativeDamageResolutionPatch.TryGetPlannedBlock(__instance, __0, __1, __2, out var absorbed))
            return true;

        __result = absorbed;
        return false;
    }
}
