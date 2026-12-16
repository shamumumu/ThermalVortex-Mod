using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.MonsterField;

public interface IMonsterSummonRelic
{
    Task AfterMonsterSummoned(PlayerChoiceContext ctx, CardModel card);
}

public interface IMonsterStageRelic
{
}

internal static class MonsterSummonEffects
{
    internal sealed class SummonRecord
    {
        internal CardPlay Play;
        internal bool Direct;
        internal bool ByEffect;
        internal bool ExhaustOnDiscard;
        internal Player Summoner;
        internal int? MillenniumCount;
        internal (AbstractModel Source, MonsterFieldLeaveReason Reason)? CapacityCheck;
        internal bool Started;
        internal bool Awarded;
    }

    private sealed record CardScope(CardModel Card, CardScope Previous);
    private static readonly AsyncLocal<CardScope> Suppressed = new();
    private static readonly AsyncLocal<CardScope> AdditionalResolution = new();
    private static readonly AsyncLocal<CardScope> StageReplay = new();
    private static readonly ConditionalWeakTable<CardModel, SummonRecord> Prepared = new();
    private static readonly ConditionalWeakTable<CardModel, SummonRecord> Records = new();
    private static readonly AsyncLocal<ExhaustSettlement> ExhaustSettlements = new();
    private static readonly AsyncLocal<BoardChange> CurrentBoardChange = new();
    internal static event Action<CardModel> StageReplayVisual;

    // These effects are dispatched outside the native hook enumerator. Wax
    // relics remain in the player's collection after melting.
    private static bool IsAvailable(Player player, RelicModel relic) =>
        relic is { IsMutable: true, HasBeenRemovedFromState: false, IsMelted: false }
        && ReferenceEquals(relic.Owner, player);

    internal static bool HasActiveRelic<T>(Player player) where T : class =>
        player is { IsActiveForHooks: true, Creature.IsAlive: true }
        && player.Relics.Any(relic => relic is T && IsAvailable(player, relic));

    internal static bool IsActiveRelic(Player player, RelicModel relic) =>
        player is { IsActiveForHooks: true, Creature.IsAlive: true }
        && IsAvailable(player, relic) && player.Relics.Any(current => ReferenceEquals(current, relic));

    internal static bool HasActiveStage(Player player) =>
        SharedMonsterField.GetMembers(player).Any(HasActiveRelic<IMonsterStageRelic>);

    internal static void Reset()
    {
        Records.Clear();
        Prepared.Clear();
        Stays.Clear();
    }

    internal static bool IsStageReplay(CardModel card) => Matches(StageReplay.Value, card);
    internal static void ClearPreparation(CardModel card) => Prepared.Remove(card);

    internal static void DeferDiscardExhaustion(CardModel card) =>
        Prepared.GetValue(card, static _ => new SummonRecord()).ExhaustOnDiscard = true;

    internal static bool ExhaustsOnDiscard(CardModel card) =>
        MonsterFieldService.IsOnField(card)
            ? Records.TryGetValue(card, out var entry) && entry.ExhaustOnDiscard
            : card?.Pile?.Type == PileType.Play && Prepared.TryGetValue(card, out var pending)
                && pending.ExhaustOnDiscard;

    internal static IDisposable SuppressSummonEffects(CardModel card) => new Marker(Suppressed, card);
    internal static bool IsSuppressed(CardModel card) => Matches(Suppressed.Value, card);
    internal static bool IsAdditionalResolution(CardModel card) => Matches(AdditionalResolution.Value, card);

    private static bool Matches(CardScope scope, CardModel card)
    {
        for (var current = scope; current is not null; current = current.Previous)
            if (ReferenceEquals(current.Card, card))
                return true;
        return false;
    }

    internal static void CapturePlay(CardPlay play)
    {
        if (play?.Card is not { } card || !MonsterFieldService.IsFieldMonster(card)
            || play.ResultPile != MonsterFieldPile.FieldPileType)
            return;
        CapturePlayFor(card, play);
    }

    internal static void CapturePlayFor(CardModel card, CardPlay play)
    {
        // BeforeCardPlayed and the monster's own summon step can both capture
        // this play. Keep a capacity loss that occurred between them.
        Prepared.TryGetValue(card, out var previous);
        // Havoc sets the native one-play flag before autoplay. A monster
        // bypasses the ordinary result-pile code that would consume it.
        var exhaustOnDiscard = previous?.ExhaustOnDiscard == true || card.ExhaustOnNextPlay
            || (!ReferenceEquals(card, play.Card) && Prepared.TryGetValue(play.Card, out var original)
                && original.ExhaustOnDiscard);
        if (card.ExhaustOnNextPlay)
            card.ExhaustOnNextPlay = false;
        Prepared.Remove(card);
        Prepared.Add(card, new SummonRecord
        {
            CapacityCheck = previous?.CapacityCheck,
            ExhaustOnDiscard = exhaustOnDiscard,
            ByEffect = play.IsAutoPlay || card is XyzMonsterCard || !ReferenceEquals(card, play.Card),
            Play = new CardPlay { Card = card, Player = play.Player, Target = play.Target,
                ResultPile = play.ResultPile, IsAutoPlay = play.IsAutoPlay, PlayIndex = 0, PlayCount = 1,
                Resources = play.Resources }
        });
    }

    internal static void TrackCapacityChange(Player player, AbstractModel source, MonsterFieldLeaveReason reason)
    {
        foreach (var card in MonsterFieldService.GetPendingFieldPlays(player))
            if (Prepared.TryGetValue(card, out var pending))
                pending.CapacityCheck = (source, reason);
    }

    internal static void ReassignController(CardModel card, Player player)
    {
        if (!Records.TryGetValue(card, out var record))
            return;
        var previous = record.Play;
        record.Play = new CardPlay { Card = card, Player = player, Target = previous?.Target,
            ResultPile = MonsterFieldPile.FieldPileType, IsAutoPlay = true, PlayIndex = 0, PlayCount = 1,
            Resources = previous is null ? default : previous.Resources };
    }

    internal static void PrepareDirectSummon(CardModel card, Player player, Creature target)
    {
        Prepared.Remove(card);
        Prepared.Add(card, new SummonRecord
        {
            Play = new CardPlay { Card = card, Player = player, Target = target,
                ResultPile = MonsterFieldPile.FieldPileType, IsAutoPlay = true, PlayIndex = 0, PlayCount = 1,
                Resources = default },
            Direct = true,
            ByEffect = true
        });
    }

    internal static void RegisterPassiveReplay(CardModel card, Player player)
    {
        Records.GetValue(card, static _ => new SummonRecord { Started = true });
        ReassignController(card, player);
        CurrentBoardChange.Value?.MarkReplacement(card);
    }

    internal static void BeginFieldEntry(CardModel card, Player summoner)
    {
        if (IsSuppressed(card))
            return;
        // A monster can return through a gate while its first entry is still
        // resolving. Keep each receipt alive on its own caller's stack.
        if (!Prepared.TryGetValue(card, out var record))
            record = new SummonRecord { ByEffect = true }; // direct revival, e.g. Fara
        Prepared.Remove(card);
        Records.Remove(card);
        record.Summoner = summoner;
        Records.Add(card, record);
        if (!ReferenceEquals(record.Play?.Player, summoner))
            ReassignController(card, summoner);
    }

    internal static int? GetReplayCount(CardModel card) =>
        IsStageReplay(card) && Records.TryGetValue(card, out var record) ? record.MillenniumCount : null;

    internal static bool IsCurrentEntry(CardModel card, SummonRecord receipt) =>
        MonsterFieldService.IsOnField(card) && ReferenceEquals(card.Owner, receipt.Summoner)
        && Records.TryGetValue(card, out var current) && ReferenceEquals(current, receipt);

    // A summoned pole's own link is a new trigger. Its attack/block and
    // actual entry belong to the summoning effect, which must finish first.
    internal static Task ResolvePoleLink(PlayerChoiceContext ctx, CardPlay play, CardModel source, Func<Task> link)
    {
        var host = ChaosPhantomCopyService.ResolveEffectHost(source);
        if (!play.IsAutoPlay || IsStageReplay(host))
            return link();

        var controller = host.Owner;
        var current = MonsterFieldService.IsOnField(host)
            ? MonsterFieldHealthService.CaptureFieldIncarnation(host) : null;
        Prepared.TryGetValue(host, out var pending);
        bool SameEntry() => ReferenceEquals(host.Owner, controller)
            && ReferenceEquals(MonsterIdentity.GetEffectiveCard(host), source)
            && (current?.Invoke() ?? (pending is not null && IsCurrentEntry(host, pending)));
        return AfterEffect(ctx, controller, host, link, SameEntry);
    }

    internal static SummonRecord ClaimEntry(CardModel card)
    {
        if (!MonsterFieldService.IsFieldMonster(card) || !MonsterFieldService.IsOnField(card) || IsSuppressed(card)
            || !Records.TryGetValue(card, out var record) || record.Started)
            return null;
        record.Started = true;
        return record;
    }

    internal static Task InitializeDirectEffect(PlayerChoiceContext ctx, CardModel card, SummonRecord record) =>
        record.Direct ? InvokeAdditionalEffect(ctx, card, record.Play) : Task.CompletedTask;

    internal static async Task OnSuccessfulSummon(
        PlayerChoiceContext ctx, CardModel card, Player summoner, SummonRecord record)
    {
        if (card is null || summoner?.Creature?.IsAlive != true
            || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false })
            return;

        if (record.Awarded)
            return;
        record.Awarded = true;
        var combat = summoner.Creature.CombatState;
        foreach (var relic in summoner.Relics.Where(relic => relic is IMonsterSummonRelic && IsAvailable(summoner, relic)).ToArray())
        {
            if (!ReferenceEquals(summoner.Creature.CombatState, combat)
                || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false })
                return;
            if (!IsActiveRelic(summoner, relic) || relic is LayeredCoil && !record.ByEffect)
                continue;
            // The Skirt only presents the live, authorized X-material snapshot.
            // Other relics react to a real entry even if the body already left.
            if (relic is GoddessSkirt)
                await ((IMonsterSummonRelic)relic).AfterMonsterSummoned(ctx, card);
            else
                await AfterEffect(ctx, summoner, relic,
                    () => ((IMonsterSummonRelic)relic).AfterMonsterSummoned(ctx, card),
                    () => IsActiveRelic(summoner, relic));
        }
    }

    internal static BoardChange BeginBoardChange(ICombatState combat, PlayerChoiceContext ctx = null)
    {
        if (combat is null || CurrentBoardChange.Value is { IsActive: true } current && ReferenceEquals(current.Combat, combat)
            || CombatManager.Instance?.IsInProgress != true)
            return null;
        return new BoardChange(combat, ctx, CurrentBoardChange.Value);
    }

    // A callback never awaits the queue it just joined. The outer play (or a
    // standalone move, transformation, etc.) drains it before returning.
    internal static Task AfterEffect(PlayerChoiceContext ctx, Player player, AbstractModel source,
        Func<Task> action, Func<bool> eligible = null, bool allowDeadController = false)
    {
        if (CurrentBoardChange.Value is not { IsActive: true } change
            || !ReferenceEquals(change.Combat, player?.Creature?.CombatState))
            return eligible?.Invoke() != false ? action() : Task.CompletedTask;

        var valid = MonsterFieldService.CaptureMaterialUseValidity(player);
        var state = player.PlayerCombatState;
        var turn = state?.TurnNumber;
        change.Enqueue(async () =>
        {
            if ((!allowDeadController && !valid()) || !ReferenceEquals(player.PlayerCombatState, state)
                || !ReferenceEquals(player.Creature?.CombatState, change.Combat)
                || state?.TurnNumber != turn || eligible?.Invoke() == false)
                return;
            using var boundary = AshBlossomActionNegation.EnterSource(source);
            if (source is not null)
                ctx?.PushModel(source);
            try { await action(); }
            finally
            {
                if (source is not null)
                    ctx?.PopModel(source);
            }
        });
        return Task.CompletedTask;
    }

    // Identity alone is insufficient: the same body may leave a pile and
    // exhaust again before its first trigger is resolved. Watch each pile once.
    private static readonly ConditionalWeakTable<CardModel, object> Stays = new();
    private static readonly ConditionalWeakTable<CardPile, object> WatchedPiles = new();

    internal static Func<bool> CaptureStay(CardModel card)
    {
        if (card?.Pile is not { } pile)
            return static () => false;
        WatchedPiles.GetValue(pile, static current =>
        {
            current.CardRemoved += InvalidateStay;
            return new object();
        });
        var owner = card.Owner;
        var stay = Stays.GetValue(card, static _ => new object());
        return () => !card.HasBeenRemovedFromState && ReferenceEquals(card.Owner, owner)
            && ReferenceEquals(card.Pile, pile)
            && Stays.TryGetValue(card, out var current) && ReferenceEquals(current, stay);
    }

    internal static void InvalidateStay(CardModel card) => Stays.Remove(card);

    // Only Alice's failed, privately staged transfer can restore a stay.
    // A new real exhaust has its own stay and must never be overwritten.
    internal static Action CaptureStayRollback(CardModel card)
    {
        var owner = card.Owner;
        var origin = card.Pile;
        Stays.TryGetValue(card, out var stay);
        return () =>
        {
            if (stay is not null && !card.HasBeenRemovedFromState && ReferenceEquals(card.Owner, owner)
                && ReferenceEquals(card.Pile, origin))
                Stays.GetValue(card, _ => stay);
        };
    }

    internal static Task ReSummonMaterial(PlayerChoiceContext ctx, CardModel card, AbstractModel source) =>
        AfterEffect(ctx, card.Owner, card, () => MonsterFieldService.SpecialSummon(ctx, card, source),
            CaptureStay(card));

    // The native attack reads newly granted block a second time before
    // applying HP loss. Flush only this hit's departures and their reactions
    // at that boundary. The outer stage snapshot still spans the whole action.
    internal static BoardChange BeginHit(ICombatState combat, PlayerChoiceContext ctx) =>
        CurrentBoardChange.Value is { IsActive: true } outer && ReferenceEquals(outer.Combat, combat)
            ? new BoardChange(combat, ctx, outer, hit: true)
            : BeginBoardChange(combat, ctx);

    private static IReadOnlyList<CardModel> CenterCards(Player player)
    {
        var board = SharedMonsterField.GetMonsters(player);
        var slots = Math.Max(MonsterFieldService.GetDisplayCapacity(player), board.Count);
        if (slots <= 0)
            return [];
        var left = (slots - 1) / 2;
        var right = slots / 2;
        if (left >= board.Count)
            return [];
        return right != left && right < board.Count ? [board[left], board[right]] : [board[left]];
    }

    private sealed record BoardCenter(IReadOnlyList<Player> Members, IReadOnlyList<CardModel> Cards);

    private static List<BoardCenter> CaptureBoards(ICombatState combat)
    {
        var boards = new List<BoardCenter>();
        var visited = new HashSet<Player>(ReferenceEqualityComparer.Instance);
        foreach (var player in combat.Players)
        {
            if (visited.Contains(player))
                continue;
            var members = SharedMonsterField.GetMembers(player).ToArray();
            visited.UnionWith(members);
            boards.Add(new BoardCenter(members, CenterCards(player)));
        }
        return boards;
    }

    internal sealed class BoardChange : IAsyncDisposable
    {
        private readonly PlayerChoiceContext _context;
        private readonly BoardChange _previous;
        private readonly List<BoardCenter> _before;
        private readonly Queue<Func<Task>> _triggers = new();
        private readonly HashSet<CardModel> _replacements = new(ReferenceEqualityComparer.Instance);
        private bool _completed;

        internal BoardChange(ICombatState combat, PlayerChoiceContext context, BoardChange previous, bool hit = false)
        {
            Combat = combat;
            _context = context;
            _previous = previous;
            // Chain ordering applies even without Radiant Stage. Only its
            // holders pay for the center snapshot and replay scan.
            _before = !hit && combat.Players.Any(HasActiveRelic<IMonsterStageRelic>) ? CaptureBoards(combat) : null;
            CurrentBoardChange.Value = this;
        }

        internal ICombatState Combat { get; }
        internal bool IsActive { get; private set; } = true;

        internal void MarkReplacement(CardModel card)
        {
            if (_before is not null)
                _replacements.Add(card);
            else if (_previous?.IsActive == true && ReferenceEquals(_previous.Combat, Combat))
                _previous.MarkReplacement(card);
        }

        internal void Enqueue(Func<Task> trigger) => _triggers.Enqueue(trigger);

        internal void DetachCaller()
        {
            if (ReferenceEquals(CurrentBoardChange.Value, this))
                CurrentBoardChange.Value = _previous;
        }

        internal async Task Finish(Task task)
        {
            try
            {
                await task;
                await Drain();
            }
            finally
            {
                IsActive = false;
                _triggers.Clear();
            }
        }

        internal async Task<T> Finish<T>(Task<T> task)
        {
            await Finish((Task)task);
            return await task;
        }

        public ValueTask DisposeAsync()
        {
            DetachCaller();
            return new ValueTask(Drain());
        }

        private async Task Drain()
        {
            if (_completed)
                return;
            _completed = true;
            var previous = CurrentBoardChange.Value;
            CurrentBoardChange.Value = this;
            try
            {
                if (_triggers.Count == 0 && _before is null)
                    return;
                var context = _context ?? new AutomaticPlayerChoiceContext();
                var before = _before;
                var pending = new HashSet<CardModel>(ReferenceEqualityComparer.Instance);
                var replayed = new HashSet<CardModel>(ReferenceEqualityComparer.Instance);
                while (CombatManager.Instance is { IsInProgress: true, IsOverOrEnding: false } manager
                    && ReferenceEquals(manager.DebugOnlyGetState(), Combat))
                {
                    if (_triggers.TryDequeue(out var trigger))
                    {
                        await trigger();
                        continue;
                    }
                    if (before is null)
                        return;
                    var after = CaptureBoards(Combat);
                    foreach (var board in after)
                    {
                        var previousCenter = before.Where(old => old.Members.Any(board.Members.Contains))
                            .SelectMany(old => old.Cards).ToHashSet(ReferenceEqualityComparer.Instance);
                        pending.UnionWith(board.Cards.Where(card => !previousCenter.Contains(card)
                            && !_replacements.Contains(card)));
                    }
                    _replacements.Clear();

                    var current = after.SelectMany(board => board.Cards).ToArray();
                    pending.IntersectWith(current);
                    var next = current.FirstOrDefault(card => pending.Contains(card) && !replayed.Contains(card));
                    if (next is null)
                        return;

                    pending.Remove(next);
                    replayed.Add(next);
                    before = after;
                    if (MonsterFieldService.IsOnField(next) && ReferenceEquals(next.Owner.Creature.CombatState, Combat))
                        await Replay(context, next, next.Owner);
                }
            }
            finally
            {
                IsActive = false;
                _triggers.Clear();
                CurrentBoardChange.Value = previous;
            }
        }
    }

    private static async Task Replay(PlayerChoiceContext ctx, CardModel card, Player owner)
    {
        if (owner?.Creature?.IsAlive != true || CombatManager.Instance.IsOverOrEnding
            || !HasActiveStage(owner) || IsAdditionalResolution(card)
            || IsSuppressed(card))
            return;

        // Repainting the field or swapping the two center slots is not a replay.
        // Dispatch only after the existing per-entity resolution guards pass.
        try { StageReplayVisual?.Invoke(card); }
        catch (Exception error) { MainFile.Logger.Info("Stage replay VFX failed: " + error.Message); }

        ctx ??= new AutomaticPlayerChoiceContext();
        var sameEntry = MonsterFieldService.CaptureSharedFieldTarget(owner, card);
        bool IsCurrent() => sameEntry() && owner.Creature.IsAlive && !CombatManager.Instance.IsOverOrEnding;
        using var replay = new Marker(StageReplay, card);
        Records.TryGetValue(card, out var record);
        if (record?.Play is { } play && ReferenceEquals(play.Player, owner))
            await InvokeAdditionalEffect(ctx, card, play);
        if (!IsCurrent())
            return;

        using var scope = new Marker(AdditionalResolution, card);
        ctx.PushModel(card);
        try
        {
            await MillenniumPieceEffects.ResolveNativeSummonReward(ctx, card);
            if (!IsCurrent())
                return;
            if (card is ChaosPhantom phantom)
                await phantom.ReplayCopiedEntry(ctx);
            else if (card is IMonsterFieldEnterResolvedListener listener)
                await listener.AfterMonsterEnteredFieldResolved(ctx, new(card, MonsterFieldHealthService.PeekHealth(card)));
            if (IsCurrent())
                await CyberDevourState.TriggerSummonEffects(ctx, card, card);
        }
        finally
        {
            ctx.PopModel(card);
        }
    }

    private static async Task InvokeAdditionalEffect(PlayerChoiceContext ctx, CardModel card, CardPlay original)
    {
        if (card is not ThermalVortexCard model || original.Player?.Creature?.IsAlive != true)
            return;
        var target = card.TargetType == TargetType.Self ? original.Player.Creature : original.Target;
        if (card.TargetType == TargetType.AnyEnemy)
        {
            var possible = original.Player.Creature.CombatState?.HittableEnemies
                .Where(enemy => enemy.IsAlive && card.IsValidTarget(enemy)).ToList();
            if (possible is not { Count: > 0 })
                return;
            if (!possible.Any(enemy => ReferenceEquals(enemy, target)))
                target = original.Player.RunState.Rng.CombatTargets.NextItem(possible);
        }

        var play = new CardPlay { Card = card, Player = original.Player, Target = target,
            ResultPile = MonsterFieldPile.FieldPileType, IsAutoPlay = true, PlayIndex = 0, PlayCount = 1,
            Resources = original.Resources };
        using var scope = new Marker(AdditionalResolution, card);
        ctx.PushModel(card);
        try
        {
            await model.ReplayMonsterSummonEffect(ctx, play);
        }
        finally
        {
            ctx.PopModel(card);
        }
    }

    internal static ExhaustSettlement BeginExhaustSettlement(CardModel card) => new(card);

    // Capture damage while the old form and upgrade are available. Only
    // release it if that exact material payment reaches its resolved hook.
    internal static Task RegisterMaterialEffect(PlayerChoiceContext ctx, CardModel card, Func<Task> action)
    {
        var settlement = ExhaustSettlements.Value;
        if (settlement is null || !ReferenceEquals(settlement.Card, card))
            return Task.CompletedTask;
        settlement.PendingMaterialEffects.Add(() => AfterEffect(ctx, settlement.Controller, card, action));
        return Task.CompletedTask;
    }

    internal static async Task CommitMaterialEffects(CardModel card)
    {
        if (ExhaustSettlements.Value is not { } settlement || !ReferenceEquals(settlement.Card, card)
            || settlement.PendingMaterialEffects.Count == 0 || settlement.StillAtOrigin())
            return;
        var effects = settlement.PendingMaterialEffects.ToArray();
        settlement.PendingMaterialEffects.Clear();
        foreach (var effect in effects)
            await effect();
    }

    internal static Task AfterExhaustSettlement(CardModel card, Func<Task> action)
    {
        // A gate is the last claimant for this payment, after the material's
        // own departure listeners. Even a dead controller can have a live ally.
        Task Schedule()
        {
            if (CurrentBoardChange.Value is not { IsActive: true } change
                || !ReferenceEquals(change.Combat, card.Owner?.Creature?.CombatState))
                return action();
            change.Enqueue(action);
            return Task.CompletedTask;
        }
        for (var transaction = ExhaustSettlements.Value; transaction is not null; transaction = transaction.Previous)
        {
            if (!ReferenceEquals(transaction.Card, card))
                continue;
            transaction.Actions.Add(Schedule);
            return Task.CompletedTask;
        }
        return Schedule();
    }

    internal sealed class ExhaustSettlement : IAsyncDisposable
    {
        internal CardModel Card { get; }
        internal ExhaustSettlement Previous { get; }
        internal List<Func<Task>> Actions { get; } = [];
        internal List<Func<Task>> PendingMaterialEffects { get; } = [];
        internal Player Controller { get; }
        internal Func<bool> StillAtOrigin { get; }

        internal ExhaustSettlement(CardModel card)
        {
            Card = card;
            Controller = card.Owner;
            StillAtOrigin = CaptureStay(card);
            Previous = ExhaustSettlements.Value;
            ExhaustSettlements.Value = this;
        }

        public ValueTask DisposeAsync()
        {
            ExhaustSettlements.Value = Previous;
            return Actions.Count == 0 ? ValueTask.CompletedTask : Drain();
        }

        private async ValueTask Drain()
        {
            foreach (var action in Actions)
                await action();
        }
    }

    private sealed class Marker : IDisposable
    {
        private readonly AsyncLocal<CardScope> _scope;
        private readonly CardScope _previous;

        internal Marker(AsyncLocal<CardScope> scope, CardModel card)
        {
            _scope = scope;
            _previous = scope.Value;
            scope.Value = new CardScope(card, _previous);
        }

        public void Dispose() => _scope.Value = _previous;
    }
}
