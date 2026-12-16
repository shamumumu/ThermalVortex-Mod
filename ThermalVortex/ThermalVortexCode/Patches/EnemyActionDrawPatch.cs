using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using System.Reflection;
using System.Threading;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(MoveState), nameof(MoveState.PerformMove))]
internal static class EnemyActionDrawPatch
{
    [HarmonyPrefix]
    private static void CaptureBeforeEnemyAction(
        MoveState __instance,
        IEnumerable<Creature> __0,
        ref EnemyActionDrawResolution.ResolutionHandle __state)
    {
        var players = __0?.Select(creature => creature?.CombatState?.RunState)
            .FirstOrDefault(runState => runState is not null)?.Players ?? [];

        __state = EnemyActionDrawResolution.Enter(__instance, players);
    }

    [HarmonyPostfix]
    private static void DrawAfterEnemyAction(
        ref Task __result,
        EnemyActionDrawResolution.ResolutionHandle __state)
    {
        if (__state is null)
            return;

        __state.DetachCaller();
        if (__result is null)
        {
            __state.Dispose();
            return;
        }

        __result = EnemyActionDrawResolution.CompleteAsync(__result, __state);
    }
}

internal static class EnemyActionDrawResolution
{
    private static readonly AsyncLocal<ResolutionContext> Current = new();
    private static readonly AsyncLocal<EffectCaptureScope> CurrentEffect = new();

    internal static bool HasAttackObservers => Current.Value?.HasAttackObservers == true;

    internal static ResolutionHandle Enter(MoveState move, IReadOnlyList<Player> players) =>
        Enter(EnemyActionClassifier.Classify(move), players);

    internal static ResolutionHandle Enter(
        EnemyActionSummary action,
        IReadOnlyList<Player> players)
    {
        if (players is null || players.Count == 0)
            return null;

        var previous = Current.Value;
        var context = new ResolutionContext(action, players);
        Current.Value = context;
        return new ResolutionHandle(previous, context);
    }

    internal static void CaptureAttackSegment(Player player, object segmentToken) =>
        Current.Value?.CaptureAttackSegment(player, segmentToken);

    internal static void CaptureSummonSegment(Creature creature) =>
        Current.Value?.CaptureSummonSegment(creature);

    internal static void CaptureEnemyBenefitEffect(Creature creature) =>
        Current.Value?.CaptureEnemyBenefitEffect(creature);

    internal static void CapturePlayerNegativeEffect(Creature creature) =>
        Current.Value?.CapturePlayerNegativeEffect(creature);

    internal static void CapturePowerChange(
        EnemyActionDrawPower observer,
        PowerModel changedPower,
        decimal amount,
        Creature applier) =>
        Current.Value?.CapturePowerChange(observer, changedPower, amount, applier, CurrentEffect.Value);

    internal static void CaptureStatusCard(
        EnemyActionDrawPower observer,
        CardModel card,
        PileType oldPileType,
        AbstractModel source) =>
        Current.Value?.CaptureStatusCard(observer, card, oldPileType, source, CurrentEffect.Value);

    internal static IDisposable EnterEffectCapture()
    {
        if (Current.Value is null)
            return null;

        var scope = new EffectCaptureScope(CurrentEffect.Value);
        CurrentEffect.Value = scope;
        return scope;
    }

    internal static async Task CompleteAsync(Task original, ResolutionHandle handle)
    {
        try
        {
            await original;
            await handle.Context.Resolve(new BlockingPlayerChoiceContext());
        }
        finally
        {
            handle.Dispose();
        }
    }

    internal static void ResetForRunTransition()
    {
        Current.Value = null;
        CurrentEffect.Value = null;
    }

    internal sealed class EffectCaptureScope(EffectCaptureScope previous) : IDisposable
    {
        private bool _captured;

        internal bool TryCapture()
        {
            if (_captured)
                return false;

            _captured = true;
            return true;
        }

        public void Dispose()
        {
            if (ReferenceEquals(CurrentEffect.Value, this))
                CurrentEffect.Value = previous;
        }
    }

    internal sealed class ResolutionHandle(
        ResolutionContext previous,
        ResolutionContext context) : IDisposable
    {
        private bool _disposed;

        internal ResolutionContext Context { get; } = context;

        internal void DetachCaller()
        {
            if (ReferenceEquals(Current.Value, Context))
                Current.Value = previous;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            DetachCaller();
        }
    }

    internal sealed class ResolutionContext
    {
        private static readonly EnemyActionSummary OneGeneralSegment = new(EnemyActionKind.Any, 1, 0, 0, 0);
        private static readonly EnemyActionSummary OneTargetedAttack = new(EnemyActionKind.Attack, 0, 1, 0, 0);
        private static readonly EnemyActionSummary OneObservedPowerChange = new(EnemyActionKind.PowerChange, 0, 0, 1, 0);

        private static readonly EnemyActionSummary OneSummonSegment = new(
            EnemyActionKind.Any | EnemyActionKind.Summon,
            1,
            0,
            0,
            1);

        private static readonly EnemyActionSummary OnePowerChange = new(
            EnemyActionKind.Any | EnemyActionKind.PowerChange,
            1,
            0,
            1,
            0);

        private readonly IReadOnlyList<Player> _players;
        private readonly Dictionary<Player, int> _pendingDraws = [];
        private readonly HashSet<object> _capturedAttackSegments = new(new ReferenceComparer<object>());
        private readonly Dictionary<object, HashSet<Player>> _capturedAttackRecipients = new(ReferenceEqualityComparer.Instance);
        private readonly bool _hasAdvertisedAttack;
        private readonly bool _hasAdvertisedPowerChange;
        private readonly bool _hasAdvertisedSummon;
        private int _remainingFallbackOtherCount;

        internal ResolutionContext(EnemyActionSummary action, IReadOnlyList<Player> players)
        {
            _players = players;

            var measuredIntentCount = action.AttackCount
                + action.SummonCount
                + action.PowerChangeCount;
            // Unclassified intent entries are only a fallback. Common concrete
            // effects are captured at their successful command boundary; any
            // remainder is evaluated at action completion so a source already
            // removed by an earlier segment cannot trigger afterward.
            _hasAdvertisedAttack = action.AttackCount > 0;
            _hasAdvertisedPowerChange = action.PowerChangeCount > 0;
            _hasAdvertisedSummon = action.SummonCount > 0;
            _remainingFallbackOtherCount = Math.Max(0, action.AnyCount - measuredIntentCount);
        }

        internal bool HasAttackObservers => _players.Any(player => player.Creature is { IsAlive: true } creature
            && (creature.GetPower<MaxxCPower>() is not null || creature.GetPower<MulcharmyFuwalosPower>() is not null));

        internal void CaptureAttackSegment(Player player, object segmentToken)
        {
            if (_capturedAttackSegments.Add(segmentToken))
            {
                if (!_hasAdvertisedAttack)
                    ConsumeFallbackOtherIntent();
                Capture(OneGeneralSegment, _players);
            }

            if (player is null || !_players.Contains(player))
                return;

            if (!_capturedAttackRecipients.TryGetValue(segmentToken, out var recipients))
                _capturedAttackRecipients[segmentToken] = recipients = new HashSet<Player>(ReferenceEqualityComparer.Instance);
            Capture(OneTargetedAttack, SharedMonsterField.GetMembers(player).Where(recipients.Add));
        }

        internal void CaptureSummonSegment(Creature creature)
        {
            if (creature?.IsEnemy != true)
                return;

            if (!_hasAdvertisedSummon)
                ConsumeFallbackOtherIntent();

            Capture(OneSummonSegment, _players);
        }

        internal void CaptureEnemyBenefitEffect(Creature creature)
        {
            if (creature?.IsEnemy != true)
                return;

            if (!_hasAdvertisedPowerChange)
                ConsumeFallbackOtherIntent();

            Capture(OnePowerChange, _players);
        }

        internal void CapturePlayerNegativeEffect(Creature creature)
        {
            if (creature?.IsPlayer != true || creature.Player is not { } player || !_players.Contains(player))
                return;

            if (!_hasAdvertisedPowerChange)
                ConsumeFallbackOtherIntent();

            Capture(OneGeneralSegment, _players);
            Capture(OneObservedPowerChange, [player]);
        }

        internal void CapturePowerChange(
            EnemyActionDrawPower observer,
            PowerModel changedPower,
            decimal amount,
            Creature applier,
            EffectCaptureScope effect)
        {
            if (observer is null
                || changedPower?.Owner is null
                || amount == 0
                || applier is { IsEnemy: false }
                || AshBlossomActionNegation.ResolveObservedEffectSource(observer) is { IsEnemy: false })
            {
                return;
            }

            var isEnemyBuff = amount > 0 && changedPower.Type == PowerType.Buff && changedPower.Owner.IsEnemy;
            var isPlayerDebuff = changedPower.Owner.Player is { } player && _players.Contains(player)
                && EnemyActionClassifier.IsPlayerDebuff(changedPower, changedPower.Owner, amount, applier, observer);
            if (!isEnemyBuff && !isPlayerDebuff)
                return;

            // Every observer receives the same notification. Count its general
            // trigger once and keep the individual trigger on the affected player.
            if (effect?.TryCapture() == true)
            {
                if (!_hasAdvertisedPowerChange)
                    ConsumeFallbackOtherIntent();
                Capture(OneGeneralSegment, _players);
            }

            if (isEnemyBuff || ReferenceEquals(changedPower.Owner, observer.Owner))
                Capture(observer, OneObservedPowerChange);
        }

        internal void CaptureStatusCard(
            EnemyActionDrawPower observer,
            CardModel card,
            PileType oldPileType,
            AbstractModel source,
            EffectCaptureScope effect)
        {
            if (observer is null
                || card?.Owner is not { } player
                || !_players.Contains(player)
                || player.Creature?.IsPlayer != true
                || card.Type != CardType.Status
                || card.Pile?.Type is not (PileType.Draw or PileType.Hand or PileType.Discard)
                || oldPileType is PileType.Draw or PileType.Hand or PileType.Discard)
            {
                return;
            }

            // A player response nested in an enemy action remains the player's
            // effect. Skip this observer's callback scope when the event has no
            // explicit source, but keep every other source boundary intact.
            if (AshBlossomActionNegation.ResolveObservedEffectSource(observer, source)?.IsEnemy != true)
                return;

            // Negation listeners run later in the same pile-change event. A
            // read-only prediction keeps their cancelled status cards out of
            // the draw ledger without spending Ash's charge from an observer.
            if (AshBlossomActionNegation.WouldNegateStatusCard(card, oldPileType, source, observer)
                || SolemnStrikeActionNegation.WouldNegateStatusCard(
                    card, card.Pile?.Type, source, observer))
                return;

            if (effect?.TryCapture() == true)
            {
                if (!_hasAdvertisedPowerChange)
                    ConsumeFallbackOtherIntent();
                Capture(OneGeneralSegment, _players);
            }

            if (ReferenceEquals(player.Creature, observer.Owner))
                Capture(observer, OneObservedPowerChange);
        }

        internal async Task Resolve(PlayerChoiceContext ctx)
        {
            if (_remainingFallbackOtherCount > 0)
            {
                Capture(
                    new EnemyActionSummary(
                        EnemyActionKind.Any,
                        _remainingFallbackOtherCount,
                        0,
                        0,
                        0),
                    _players);
                _remainingFallbackOtherCount = 0;
            }

            var pending = _players.Select(player => (player, _pendingDraws.GetValueOrDefault(player))).ToList();
            _pendingDraws.Clear();

            foreach (var (player, amount) in pending)
            {
                if (player.Creature?.IsAlive != true || amount <= 0)
                    continue;

                await CardPileCmd.Draw(ctx, amount, player, false);
            }
        }

        private void Capture(EnemyActionSummary action, IEnumerable<Player> players)
        {
            // Mixed enemy actions can have no generic/attack count here while
            // still carrying a power-change or summon trigger.
            if (action.Kind == EnemyActionKind.None)
                return;

            foreach (var player in players)
            {
                if (player.Creature is not { IsAlive: true } creature)
                    continue;

                foreach (var power in creature.Powers.OfType<EnemyActionDrawPower>())
                    Capture(power, action);
            }
        }

        private void Capture(EnemyActionDrawPower power, EnemyActionSummary action)
        {
            if (power?.Owner is not { IsAlive: true, Player: { } player } || !_players.Contains(player))
                return;

            var amount = power.CaptureDrawAmount(action);
            if (amount <= 0)
                return;

            _pendingDraws.TryGetValue(player, out var current);
            _pendingDraws[player] = current + amount;
        }

        private void ConsumeFallbackOtherIntent()
        {
            if (_remainingFallbackOtherCount > 0)
                _remainingFallbackOtherCount--;
        }

    }
}

[HarmonyPatch]
internal static class EnemyActionDrawEffectScopePatch
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Hook), nameof(Hook.AfterPowerAmountChanged));
        yield return AccessTools.Method(typeof(Hook), nameof(Hook.AfterCardChangedPiles));
    }

    [HarmonyPrefix]
    private static void Prefix(out IDisposable __state) => __state = EnemyActionDrawResolution.EnterEffectCapture();

    [HarmonyPostfix]
    private static void Postfix(IDisposable __state) => __state?.Dispose();

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, IDisposable __state)
    {
        __state?.Dispose();
        return __exception;
    }
}

[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.Add), new Type[] { typeof(Creature) })]
internal static class EnemyActionDrawSummonPatch
{
    [HarmonyPostfix]
    private static void CaptureActualSummon(Creature creature, bool __runOriginal, ref Task __result)
    {
        if (!__runOriginal || creature?.IsEnemy != true || __result is null)
            return;

        __result = CaptureAfterAddAsync(__result, creature);
    }

    private static async Task CaptureAfterAddAsync(Task original, Creature creature)
    {
        await original;
        EnemyActionDrawResolution.CaptureSummonSegment(creature);
    }
}
