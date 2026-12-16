using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using System.Threading;
using ThermalVortex.ThermalVortexCode;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Relics;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Patches;

// Observe the native per-target result after block, field and HP-loss modifiers.
// Forwarding Damage overloads do not emit this hook again.
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDamageReceived))]
internal static class MonsterFieldPlayerHpImpactPatch
{
    private static void Prefix(DamageResult __4, ValueProp __5, Creature __6) =>
        MonsterFieldDamageGuard.PresentPlayerHpImpact(__4, __5, __6);
}

[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove))]
internal static class MonsterFieldAttackContextPatch
{
    private static void Prefix(MonsterModel __instance, ref IDisposable __state)
    {
        __state = MonsterFieldDamageGuard.EnterAttackContext(__instance);
    }

    private static void Postfix(IDisposable __state) => __state?.Dispose();

    private static Exception Finalizer(Exception __exception, IDisposable __state)
    {
        __state?.Dispose();
        return __exception;
    }
}

internal static class MonsterFieldDamageGuard
{
    private static readonly AsyncLocal<MonsterModel> CurrentAttack = new();
    private static readonly AsyncLocal<NativeDamageGuardContext> CurrentNativeGuard = new();
    private static readonly AsyncLocal<int> NativeDamageCallDepth = new();
    private static readonly AsyncLocal<int> AttackBlockLossDepth = new();
    private static readonly AsyncLocal<int> SuppressionDepth = new();

    internal static bool HasActiveAttackContext =>
        CurrentAttack.Value?.Creature?.IsEnemy == true;

    internal static bool IsConsumingAttackBlock => AttackBlockLossDepth.Value > 0;

    internal static void ResetForRunTransition()
    {
        CurrentAttack.Value = null;
        CurrentNativeGuard.Value = null;
        NativeDamageCallDepth.Value = 0;
        AttackBlockLossDepth.Value = 0;
        SuppressionDepth.Value = 0;
    }

    internal static bool ShouldTrack(MonsterModel monster)
    {
        if (monster?.Creature?.IsEnemy != true)
            return false;

        var action = EnemyActionClassifier.Classify(monster.NextMove);
        return (action.Kind & EnemyActionKind.Attack) != 0;
    }

    internal static IDisposable EnterAttackContext(MonsterModel monster)
    {
        if (!ShouldTrack(monster))
            return null;

        var previousAttack = CurrentAttack.Value;
        CurrentAttack.Value = monster;
        return new RestoreAttackContext(previousAttack);
    }

    internal static IDisposable PushDiagnosticAttack(MonsterModel monster, bool useIntentDamage = false)
    {
        var previousAttack = CurrentAttack.Value;
        CurrentAttack.Value = monster;
        return new RestoreAttackContext(previousAttack);
    }

    internal static bool CanGuardAttack(Creature source) =>
        SuppressionDepth.Value == 0
        && CurrentAttack.Value?.Creature is { IsEnemy: true } attacker
        && (source is null || ReferenceEquals(source, attacker));

    internal static bool HasFieldGuard(Creature target) =>
        target?.IsPlayer == true
        && SharedMonsterField.GetMonsters(target.Player).Count > 0;

    internal static void PresentPlayerHpImpact(DamageResult result, ValueProp props, Creature source)
    {
        // Native LoseHpInternal records the actual before/after HP difference
        // in UnblockedDamage, after both field absorption and HP-loss modifiers.
        // A lethal hit belongs to the death presentation, not an idle recovery.
        var target = result?.Receiver;
        if (result is null || result.UnblockedDamage <= 0 || result.WasTargetKilled
            || target?.IsAlive != true)
            return;

        if (!ShouldPresentPlayerImpact(target, props, source))
            return;

        ThermalVortexPlayerImpactVfx.PlayCharacterImpact(target);
    }

    private static bool ShouldPresentPlayerImpact(Creature target, ValueProp props, Creature source)
    {
        // ResolveNativeAttackAsync suppresses recursive routing, but its final
        // native HP-loss result still needs the same presentation as any hit.
        if (target?.IsPlayer != true
            || (props & ValueProp.SkipHurtAnim) == ValueProp.SkipHurtAnim)
        {
            return false;
        }

        if (source is not null)
            return source.IsEnemy;

        return CurrentAttack.Value?.Creature?.IsEnemy == true;
    }

    internal static async Task<IEnumerable<DamageResult>> ResolveNativeAttackAsync(
        PlayerChoiceContext ctx,
        IReadOnlyList<DamageTargetData> targets,
        Func<Task<IEnumerable<DamageResult>>> applyNativeDamage)
    {
        var combat = targets.Select(data => data.target?.CombatState).FirstOrDefault(state => state is not null);
        await using var boardChange = MonsterSummonEffects.BeginBoardChange(combat, ctx);
        var previousGuard = CurrentNativeGuard.Value;
        var previousDepth = NativeDamageCallDepth.Value;
        var context = new NativeDamageGuardContext();
        foreach (var data in targets)
        {
            var target = data.target;
            if (!HasFieldGuard(target))
                continue;

            context.States[target] = new NativeDamageGuardState(ctx, target, CurrentAttack.Value);
        }
        CurrentNativeGuard.Value = context;
        NativeDamageCallDepth.Value = 0;
        using var _ = Suppress();
        try
        {
            // The native damage loop applies HP loss and emits the damage events.
            return await applyNativeDamage();
        }
        finally
        {
            CurrentNativeGuard.Value = previousGuard;
            NativeDamageCallDepth.Value = previousDepth;
        }
    }

    internal static void CaptureNativeAttackSegment(Creature target)
    {
        if (NativeDamageCallDepth.Value != 1 || CurrentNativeGuard.Value is not { } attack
            || target is not { IsAlive: true, IsEnemy: false, CombatState: not null }
            || (!target.IsPlayer && !target.IsPet)
            || CombatManager.Instance?.IsOverOrEnding == true)
        {
            return;
        }

        // A native damage call represents one hit, including all targets of
        // an area attack. Use that scope for the general trigger so it counts once.
        EnemyActionDrawResolution.CaptureAttackSegment(target.IsPlayer ? target.Player : null, attack);
    }

    private static async Task<int> GuardDamage(
        PlayerChoiceContext ctx,
        Creature target,
        decimal damage,
        ValueProp props,
        MonsterModel source)
    {
        var remainingDamage = ToDamageInt(damage);
        if (remainingDamage <= 0)
            return default;

        // Prevent nested leave/block effects from being routed as this attack.
        using var nestedRoutingSuppression = Suppress();

        var canBlock = (props & ValueProp.Unblockable) != ValueProp.Unblockable;
        if (canBlock)
            remainingDamage = await AbsorbBlock(ctx, target, source.Creature, remainingDamage, "before_monsters");

        var afterMonsters = await MonsterFieldHealthService.AbsorbAttackDamage(
            ctx,
            target.Player,
            remainingDamage,
            source);
        // Exhaust hooks resolve while battle-destroyed monsters leave the field.
        // Re-read block here so Circuit Talisman Beast's consume trigger can
        // protect against the same hit that destroyed it.
        if (!canBlock || afterMonsters <= 0)
            return afterMonsters;

        return await AbsorbBlock(
            ctx,
            target,
            source.Creature,
            afterMonsters,
            "after_monster_triggers");
    }

    private static async Task<int> AbsorbBlock(
        PlayerChoiceContext ctx,
        Creature target,
        Creature source,
        int incomingDamage,
        string phase)
    {
        var remainingDamage = Math.Max(0, incomingDamage);
        var blockAbsorbed = Math.Min(Math.Max(0, target?.Block ?? 0), remainingDamage);
        if (blockAbsorbed <= 0)
            return remainingDamage;

        var guard = GetNativeGuard(target);
        if (guard is { Preparing: true } && ReferenceEquals(guard.Target, target))
        {
            guard.BlockAbsorbed += blockAbsorbed;
            guard.BlockWasBroken |= blockAbsorbed >= target.Block;
        }
        using (EnterAttackBlockLoss())
            await CreatureCmd.LoseBlock(ctx, target, blockAbsorbed, source);
        ThermalVortexPlayerImpactVfx.PlayBlockedImpact(target);
        remainingDamage -= blockAbsorbed;
        MainFile.Logger.Info(
            $"MonsterFieldGuard blockPhase={phase} blockAbsorbed={blockAbsorbed} remainingAfterBlock={remainingDamage}");
        return remainingDamage;
    }

    private static int ToDamageInt(decimal damage) =>
        Math.Max(0, (int)damage);

    private static IDisposable Suppress()
    {
        SuppressionDepth.Value++;
        return new SuppressionHandle();
    }

    private static IDisposable EnterAttackBlockLoss()
    {
        AttackBlockLossDepth.Value++;
        return new AttackBlockLossHandle();
    }

    private sealed class AttackBlockLossHandle : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            AttackBlockLossDepth.Value = Math.Max(0, AttackBlockLossDepth.Value - 1);
        }
    }

    private sealed class SuppressionHandle : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            SuppressionDepth.Value = Math.Max(0, SuppressionDepth.Value - 1);
        }
    }

    internal static bool CanPrepareNativeGuard(NativeDamageGuardState state) =>
        state.Target.IsAlive && state.Target.CombatState is not null
        && CombatManager.Instance?.IsOverOrEnding != true;

    internal static async Task PrepareNativeGuard(
        NativeDamageGuardState state,
        decimal preBlockDamage,
        ValueProp props)
    {
        state.PreBlockDamage = preBlockDamage;
        state.Props = props;
        state.Preparing = true;
        try
        {
            var result = await GuardDamage(state.Context, state.Target, preBlockDamage, props, state.Source);
            state.Absorbed = ToDamageInt(preBlockDamage) - result;
            state.Prepared = true;
        }
        finally
        {
            state.Preparing = false;
        }
    }

    internal static NativeDamageGuardState GetNativeGuard(Creature target)
    {
        return NativeDamageCallDepth.Value == 1
            && target is not null
            && CurrentNativeGuard.Value is { } context
            && context.States.TryGetValue(target, out var state)
                ? state : null;
    }

    internal static int EnterNativeDamageCall()
    {
        var previous = NativeDamageCallDepth.Value;
        if (CurrentNativeGuard.Value is not null)
            NativeDamageCallDepth.Value = previous + 1;
        return previous;
    }

    internal static void RestoreNativeDamageCall(int previous) =>
        NativeDamageCallDepth.Value = previous;

    private sealed class NativeDamageGuardContext
    {
        internal Dictionary<Creature, NativeDamageGuardState> States { get; } =
            new(new ReferenceComparer<Creature>());
    }

    internal sealed class NativeDamageGuardState(
        PlayerChoiceContext context,
        Creature target,
        MonsterModel source)
    {
        internal PlayerChoiceContext Context { get; } = context;
        internal Creature Target { get; } = target;
        internal MonsterModel Source { get; } = source;
        internal bool BeforeDamageRan { get; set; }
        internal bool Preparing { get; set; }
        internal bool Prepared { get; set; }
        internal decimal PreBlockDamage { get; set; }
        internal DamageResult PreBlockRedirect { get; set; }
        internal List<AbstractModel> BeforeWuppyModifiers { get; set; }
        internal ValueProp Props { get; set; }
        internal int Absorbed { get; set; }
        internal int BlockAbsorbed { get; set; }
        internal bool BlockWasBroken { get; set; }
        internal DamageResult PlannedBlockResult { get; set; }
    }

    private sealed class RestoreAttackContext(MonsterModel previousAttack) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            CurrentAttack.Value = previousAttack;
        }
    }
}
