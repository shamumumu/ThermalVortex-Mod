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
    private static readonly AsyncLocal<AttackRevivalContext> CurrentAttackRevival = new();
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
        CurrentAttackRevival.Value?.Dispose();
        PhoenixRevivalSnapshot.ResetAll();
        CurrentAttackRevival.Value = null;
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
        var previousAttackRevival = CurrentAttackRevival.Value;
        CurrentAttack.Value = monster;
        CurrentAttackRevival.Value = new AttackRevivalContext();
        return new RestoreAttackContext(previousAttack, previousAttackRevival);
    }

    internal static IDisposable PushDiagnosticAttack(MonsterModel monster, bool useIntentDamage = false)
    {
        var previousAttack = CurrentAttack.Value;
        var previousAttackRevival = CurrentAttackRevival.Value;
        CurrentAttack.Value = monster;
        CurrentAttackRevival.Value = new AttackRevivalContext();
        return new RestoreAttackContext(previousAttack, previousAttackRevival);
    }

    internal static bool CanGuardAttack(Creature source) =>
        SuppressionDepth.Value == 0
        && CurrentAttack.Value?.Creature is { IsEnemy: true } attacker
        && (source is null || ReferenceEquals(source, attacker));

    internal static bool HasFieldGuard(Creature target) =>
        target?.IsPlayer == true
        && (MonsterFieldService.Count(target.Player) > 0 || GetAttackRevival(target.Player) is not null);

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
        // GuardNativeDamageAsync suppresses recursive routing, but its final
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

    internal static void RecordDestroyedPhoenix(
        Player player, PhoenixRevivalSnapshot phoenix, int fullAttackDamage, object segmentToken)
    {
        if (phoenix is null)
            return;
        if (CurrentAttackRevival.Value?.Record(player, phoenix, fullAttackDamage, segmentToken) == true)
        {
            MainFile.Logger.Info(
                $"RaRevival phoenix recorded damage={fullAttackDamage} pile={phoenix.Card.Pile?.Type.ToString() ?? "null"} playerHp={player?.Creature?.CurrentHp ?? 0}");
        }
        else
            phoenix.Dispose();
    }

    internal static AttackRevivalEntry GetAttackRevival(Player player) =>
        CurrentAttackRevival.Value?.Find(player);

    internal static void RecordIncomingPlayerAttackDamage(Creature target, Creature dealer, decimal damage)
    {
        if (target?.IsPlayer != true
            || CurrentAttack.Value?.Creature is not { IsEnemy: true } attacker
            || dealer is not null && !ReferenceEquals(dealer, attacker)
            || (CurrentNativeGuard.Value is not null
                ? NativeDamageCallDepth.Value != 1
                : SuppressionDepth.Value > 0))
        {
            return;
        }

        var amount = Math.Max(0, (int)Math.Ceiling(damage));
        if (amount <= 0)
            return;

        try
        {
            target.Player?.GetRelic<ThermalVortexCore>()?.RecordDamageReceivedThisCombat(
                CurrentAttack.Value?.Creature,
                amount);
        }
        catch
        {
            // Damage can be resolved while combat ownership is being torn down.
        }
    }

    internal static async Task<IEnumerable<DamageResult>> GuardNativeDamageAsync(
        PlayerChoiceContext ctx,
        IReadOnlyList<DamageTargetData> targets,
        Func<Task<IEnumerable<DamageResult>>> applyNativeDamage)
    {
        var previousGuard = CurrentNativeGuard.Value;
        var previousDepth = NativeDamageCallDepth.Value;
        var token = new object();
        var context = new NativeDamageGuardContext();
        var attackRevival = CurrentAttackRevival.Value;
        foreach (var data in targets)
        {
            var target = data.target;
            if (!HasFieldGuard(target))
                continue;

            context.States[target] = new NativeDamageGuardState(ctx, target, CurrentAttack.Value, token);
            attackRevival?.BeginSegment(target.Player, token);
        }
        CurrentNativeGuard.Value = context;
        NativeDamageCallDepth.Value = 0;
        using var revival = RaRevivalService.EnterAttackResolution(
            new AttackRevivalEntry(player => attackRevival?.Find(player, token)));
        using var _ = Suppress();
        try
        {
            // The native damage loop applies HP loss and emits the damage events.
            return await applyNativeDamage();
        }
        finally
        {
            foreach (var player in context.States.Keys.Select(target => target.Player).Distinct())
                attackRevival?.EndSegment(player, token);
            CurrentNativeGuard.Value = previousGuard;
            NativeDamageCallDepth.Value = previousDepth;
        }
    }

    private static async Task<MonsterFieldAttackDamageResult> GuardDamage(
        PlayerChoiceContext ctx,
        Creature target,
        decimal damage,
        decimal fullAttackDamage,
        ValueProp props,
        MonsterModel source,
        object attackSegmentToken)
    {
        // Capture draw obligations before this hit can destroy the source
        // monster and remove its power. Later hits re-check the live sources,
        // so only attack segments that occurred while the ability was active
        // are retained.
        EnemyActionDrawResolution.CaptureAttackSegment(target?.Player, attackSegmentToken);

        var remainingDamage = ToDamageInt(damage);
        if (remainingDamage <= 0)
            return default;

        // Prevent nested leave/block effects from being routed as this attack.
        using var nestedRoutingSuppression = Suppress();

        var canBlock = (props & ValueProp.Unblockable) != ValueProp.Unblockable;
        if (canBlock)
            remainingDamage = await AbsorbBlock(ctx, target, source.Creature, remainingDamage, "before_monsters");

        var result = await MonsterFieldHealthService.AbsorbAttackDamageDetailed(
            ctx,
            target.Player,
            remainingDamage,
            source);
        // Keep the complete hit, before block and field absorption, with this
        // segment's Phoenix. Residual player damage is not the revival amount.
        RecordDestroyedPhoenix(target.Player, result.DestroyedPhoenix, ToDamageInt(fullAttackDamage), attackSegmentToken);

        // Exhaust hooks resolve while battle-destroyed monsters leave the field.
        // Re-read block here so Circuit Talisman Beast's consume trigger can
        // protect against the same hit that destroyed it.
        if (!canBlock || result.RemainingDamage <= 0)
            return result;

        var remainingAfterTriggeredBlock = await AbsorbBlock(
            ctx,
            target,
            source.Creature,
            result.RemainingDamage,
            "after_monster_triggers");
        return new MonsterFieldAttackDamageResult(
            remainingAfterTriggeredBlock,
            result.DestroyedPhoenix);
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
        decimal fullAttackDamage,
        ValueProp props)
    {
        state.PreBlockDamage = preBlockDamage;
        state.Props = props;
        state.Preparing = true;
        try
        {
            var result = await GuardDamage(
                state.Context, state.Target, preBlockDamage, fullAttackDamage, props, state.Source,
                state.AttackSegmentToken);
            state.Absorbed = ToDamageInt(preBlockDamage) - result.RemainingDamage;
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
        MonsterModel source,
        object attackSegmentToken)
    {
        internal PlayerChoiceContext Context { get; } = context;
        internal Creature Target { get; } = target;
        internal MonsterModel Source { get; } = source;
        internal object AttackSegmentToken { get; } = attackSegmentToken;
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

    private sealed class AttackRevivalContext : IDisposable
    {
        private readonly Dictionary<Player, AttackRevivalEntry> _destroyedPhoenixByPlayer = [];
        private readonly object _sync = new();

        internal AttackRevivalEntry BeginSegment(Player player, object token)
        {
            if (player is null)
                return null;

            lock (_sync)
            {
                if (_destroyedPhoenixByPlayer.TryGetValue(player, out var previous))
                {
                    if (ReferenceEquals(previous.SegmentToken, token))
                        return previous;
                    previous.Dispose();
                }
                var entry = new AttackRevivalEntry(player, token);
                _destroyedPhoenixByPlayer[player] = entry;
                return entry;
            }
        }

        internal bool Record(Player player, PhoenixRevivalSnapshot phoenix, int fullAttackDamage, object token)
        {
            if (player is null || phoenix is null || fullAttackDamage <= 0)
                return false;

            lock (_sync)
            {
                return _destroyedPhoenixByPlayer.TryGetValue(player, out var entry)
                    && ReferenceEquals(entry.SegmentToken, token)
                    && entry.TryRecordPhoenix(phoenix, fullAttackDamage);
            }
        }

        internal AttackRevivalEntry Find(Player player, object token = null)
        {
            if (player is null)
                return null;

            lock (_sync)
            {
                return _destroyedPhoenixByPlayer.TryGetValue(player, out var entry)
                    && (token is null || ReferenceEquals(entry.SegmentToken, token))
                    && entry.CanConsume(player)
                    ? entry
                    : null;
            }
        }

        internal void EndSegment(Player player, object token)
        {
            if (player is null)
                return;
            lock (_sync)
            {
                if (_destroyedPhoenixByPlayer.TryGetValue(player, out var entry)
                    && ReferenceEquals(entry.SegmentToken, token))
                {
                    _destroyedPhoenixByPlayer.Remove(player);
                    entry.Dispose();
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                foreach (var entry in _destroyedPhoenixByPlayer.Values)
                    entry.Dispose();
                _destroyedPhoenixByPlayer.Clear();
            }
        }
    }

    internal sealed class AttackRevivalEntry : IDisposable
    {
        private int _consumed;
        private PhoenixRevivalSnapshot _phoenix;
        private readonly Func<Player, AttackRevivalEntry> _resolvePlayer;

        internal Player Player { get; }
        internal object SegmentToken { get; }
        internal int FullAttackDamage { get; private set; }

        internal AttackRevivalEntry(Player player, object segmentToken)
        {
            Player = player;
            SegmentToken = segmentToken;
        }

        internal AttackRevivalEntry(Func<Player, AttackRevivalEntry> resolvePlayer) =>
            _resolvePlayer = resolvePlayer;

        internal bool TryRecordPhoenix(PhoenixRevivalSnapshot phoenix, int fullAttackDamage)
        {
            if (_phoenix is not null || phoenix?.CanRevive != true || fullAttackDamage <= 0
                || !ReferenceEquals(phoenix.Player, Player) || Volatile.Read(ref _consumed) != 0)
                return false;
            _phoenix = phoenix;
            FullAttackDamage = fullAttackDamage;
            return true;
        }

        internal bool CanConsume(Player player) =>
            _resolvePlayer is not null
                ? _resolvePlayer(player)?.CanConsume(player) == true
                : player is not null
            && ReferenceEquals(Player, player)
            && _phoenix?.CanRevive == true
            && FullAttackDamage > 0
            && Volatile.Read(ref _consumed) == 0;

        internal bool TryConsume(Player player, out PhoenixRevivalSnapshot phoenix, out int fullAttackDamage)
        {
            phoenix = null;
            fullAttackDamage = 0;
            if (_resolvePlayer is not null)
                return _resolvePlayer(player)?.TryConsume(player, out phoenix, out fullAttackDamage) == true;

            if (!CanConsume(player)
                || Interlocked.CompareExchange(ref _consumed, 1, 0) != 0)
            {
                return false;
            }

            phoenix = Interlocked.Exchange(ref _phoenix, null);
            if (phoenix is null)
                return false;
            fullAttackDamage = FullAttackDamage;
            return true;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _consumed, 1);
            Interlocked.Exchange(ref _phoenix, null)?.Dispose();
        }
    }

    private sealed class RestoreAttackContext(
        MonsterModel previousAttack,
        AttackRevivalContext previousAttackRevival) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            CurrentAttack.Value = previousAttack;
            CurrentAttackRevival.Value = previousAttackRevival;
        }
    }
}
