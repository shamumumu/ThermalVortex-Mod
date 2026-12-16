using System.Collections;
using System.Runtime.CompilerServices;
using BaseLib.Abstracts;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Actions;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Runs;

namespace ThermalVortex.ThermalVortexCode.Cards;

[HarmonyPatch]
internal static class SynchronizedPlayerChoice
{
    private static readonly ConditionalWeakTable<PlayerChoiceSynchronizer, ChoiceSession> Sessions = new();
    private static readonly System.Reflection.FieldInfo OriginalChoiceContext =
        AccessTools.Field(typeof(BranchingPlayerChoiceContext), "_originalContext");
    private static readonly System.Reflection.FieldInfo CreatedChoiceContext =
        AccessTools.Field(typeof(BranchingPlayerChoiceContext), "_createdContext");
    private static readonly System.Reflection.FieldInfo NativeReceivedChoices =
        AccessTools.Field(typeof(PlayerChoiceSynchronizer), "_receivedChoices");
    private static readonly Type NativeReceivedChoice = AccessTools.Inner(typeof(PlayerChoiceSynchronizer), "ReceivedChoice");
    private static readonly System.Reflection.FieldInfo NativeChoiceOwner = AccessTools.Field(NativeReceivedChoice, "senderId");
    private static readonly System.Reflection.FieldInfo NativeChoiceId = AccessTools.Field(NativeReceivedChoice, "choiceId");
    private static readonly System.Reflection.FieldInfo NativeChoiceCompletion = AccessTools.Field(NativeReceivedChoice, "completionSource");
    private static readonly System.Reflection.FieldInfo NativeActionResumption =
        AccessTools.Field(typeof(GameAction), "_executeAfterResumptionTaskSource");
    private static readonly System.Reflection.FieldInfo NativeHookStart =
        AccessTools.Field(typeof(GenericHookGameAction), "_executionStartedSource");

    [HarmonyPrefix]
    [HarmonyPatch(typeof(PlayerChoiceSynchronizer), nameof(PlayerChoiceSynchronizer.Dispose))]
    private static void CancelPendingChoices(PlayerChoiceSynchronizer __instance)
    {
        if (Sessions.TryGetValue(__instance, out var session))
            session.Dispose();
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(RunManager), "InitializeRunLobby")]
    private static void AttachMultiplayerSession(RunManager __instance)
    {
        if (__instance.PlayerChoiceSynchronizer is { } synchronizer && __instance.NetService is { } net)
            GetSession(__instance, synchronizer, net);
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(PlayerChoiceSynchronizer), "OnPlayerChoiceMessageReceived")]
    private static bool AcceptNativeChoice(PlayerChoiceSynchronizer __instance, PlayerChoiceMessage __0, ulong __1) =>
        !Sessions.TryGetValue(__instance, out var session) || !session.WasCancelled(__1, __0.choiceId);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ActionQueueSynchronizer), "HandleRequestResumeActionAfterPlayerChoiceMessage")]
    private static bool AcceptResumeRequest(ActionQueueSynchronizer __instance, RequestResumeActionAfterPlayerChoiceMessage __0,
        ulong __1)
    {
        var run = RunManager.Instance;
        return !ReferenceEquals(run?.ActionQueueSynchronizer, __instance)
            || run.PlayerChoiceSynchronizer is not { } synchronizer
            || !Sessions.TryGetValue(synchronizer, out var session)
            || !session.WasActionCancelled(__1, __0.actionId);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GenericHookGameAction), nameof(GenericHookGameAction.SetChoiceContext))]
    private static void AdvanceDisconnectedHook(GenericHookGameAction __instance)
    {
        if (RunManager.Instance?.PlayerChoiceSynchronizer is { } synchronizer
            && Sessions.TryGetValue(synchronizer, out var session))
            session.OnHookAssigned(__instance);
    }

    private static ChoiceSession GetSession(RunManager run, PlayerChoiceSynchronizer synchronizer, INetGameService net) =>
        Sessions.GetValue(synchronizer, _ => new ChoiceSession(run, synchronizer, net));

    private static GameAction GetChoiceAction(PlayerChoiceContext context) => context switch
    {
        GameActionPlayerChoiceContext game => game.Action,
        HookPlayerChoiceContext hook => hook.GameAction,
        BranchingPlayerChoiceContext branch => GetChoiceAction((PlayerChoiceContext)(CreatedChoiceContext?.GetValue(branch)
            ?? OriginalChoiceContext?.GetValue(branch))),
        _ => null
    };

    internal static void ReceiveCancellation(SynchronizedChoiceCancellationMessage message, ulong sender)
    {
        var run = RunManager.Instance;
        if (run?.NetService is INetClientGameService client && client.NetClient.HostNetId == sender
            && run.PlayerChoiceSynchronizer is { } synchronizer && Sessions.TryGetValue(synchronizer, out var session))
        {
            session.ApplyCancellation(new ChoiceKey(message.OwnerId, message.ChoiceId));
        }
    }

    internal static async Task<PlayerChoiceResult> Request(
        Player chooser,
        PlayerChoiceContext context,
        Func<CancellationToken, Task<PlayerChoiceResult>> selectLocally,
        PlayerChoiceResult cancelledChoice,
        string description,
        PlayerChoiceResult fixedChoice = null)
    {
        var run = RunManager.Instance;
        if (run?.PlayerChoiceSynchronizer is not { } synchronizer || run.NetService is not { } net)
            return null;

        var session = GetSession(run, synchronizer, net);
        bool IsRunCurrent() => !session.Lifetime.IsCancellationRequested
            && ReferenceEquals(run.PlayerChoiceSynchronizer, synchronizer)
            && ReferenceEquals(run.NetService, net)
            && net.IsConnected;

        if (!IsRunCurrent())
            return null;

        var choiceId = synchronizer.ReserveChoiceId(chooser);
        // SimpleGrid reserves a choice id and suspends its action even for fixed
        // results. Those steps have no network or replay packet to wait for.
        await using var pending = session.Begin(chooser, choiceId, context, fixedChoice is null ? cancelledChoice : null);
        var lifetime = pending.Lifetime;
        bool IsCurrent() => IsRunCurrent() && !lifetime.IsCancellationRequested
            && pending.Action?.State != GameActionState.Canceled;

        var choiceBegun = false;
        PlayerChoiceResult result;
        try
        {
            if (!IsCurrent())
                return null;

            if (context is not null)
            {
                // The queued action belongs to the initiator. Its pause and resume
                // must use that same player even when a teammate supplies the answer.
                // Native branching contexts and not-yet-created hooks use the actual
                // chooser to create their own action, including in existing replays.
                var initiator = context is not BranchingPlayerChoiceContext
                    && pending.Action is { } action && action.OwnerId != chooser.NetId
                    ? chooser.RunState.Players.FirstOrDefault(player => player.NetId == action.OwnerId) ?? chooser
                    : chooser;
                var begin = context.SignalPlayerChoiceBegun(initiator, PlayerChoiceOptions.None);
                // The native call can create a new hook action before suspending.
                pending.RefreshAction();
                await begin.WaitAsync(lifetime);
                pending.RefreshAction();
                choiceBegun = true;
            }

            if (!IsCurrent())
                return null;

            if (fixedChoice is not null)
            {
                result = fixedChoice;
            }
            else if (net.Type == NetGameType.Replay || !LocalContext.IsMe(chooser))
            {
                result = await synchronizer.WaitForRemoteChoice(chooser, choiceId).WaitAsync(lifetime);
            }
            else
            {
                result = cancelledChoice;
                try
                {
                    result = await selectLocally(lifetime) ?? cancelledChoice;
                }
                catch (OperationCanceledException)
                {
                    // Godot cancels unfinished selection tasks when their overlay leaves the tree.
                }
                catch (Exception exception)
                {
                    MainFile.Logger.Info($"{description} selection unavailable: {exception.Message}");
                }

                if (!IsCurrent())
                    return null;

                synchronizer.SyncLocalChoice(chooser, choiceId, result);
            }
        }
        catch (OperationCanceledException) when (!IsCurrent())
        {
            return null;
        }
        finally
        {
            if (choiceBegun && IsCurrent())
            {
                pending.OutcomeSettled = true;
                session.TryResumeDisconnectedAction(pending);
                try
                {
                    if (IsCurrent())
                        await context.SignalPlayerChoiceEnded().WaitAsync(lifetime);
                }
                catch (OperationCanceledException) when (!IsCurrent())
                {
                }
            }
        }

        return IsCurrent() ? result : null;
    }

    private readonly record struct ChoiceKey(ulong OwnerId, uint ChoiceId);

    private sealed class ChoiceSession
    {
        private readonly RunManager _run;
        private readonly PlayerChoiceSynchronizer _synchronizer;
        private readonly INetGameService _net;
        private readonly RunLobby _lobby;
        private readonly CancellationTokenSource _lifetime = new();
        private readonly Dictionary<ChoiceKey, PendingChoice> _pending = [];
        private readonly HashSet<ChoiceKey> _received = [];
        private readonly HashSet<ChoiceKey> _cancelled = [];
        private readonly HashSet<ChoiceKey> _aborted = [];
        private readonly HashSet<(ulong OwnerId, uint ActionId)> _cancelledActions = [];

        internal ChoiceSession(RunManager run, PlayerChoiceSynchronizer synchronizer, INetGameService net)
        {
            _run = run;
            _synchronizer = synchronizer;
            _net = net;
            _lobby = run.RunLobby;
            if (net.Type is NetGameType.Host or NetGameType.Client)
                synchronizer.PlayerChoiceReceived += OnChoiceReceived;
            if (net.Type == NetGameType.Host && _lobby is not null)
                _lobby.RemotePlayerDisconnected += OnPeerDisconnected;
        }

        internal CancellationToken Lifetime => _lifetime.Token;

        internal PendingChoice Begin(Player owner, uint id, PlayerChoiceContext context, PlayerChoiceResult fallback)
        {
            var key = new ChoiceKey(owner.NetId, id);
            var pending = new PendingChoice(this, key, owner, context, fallback);
            _pending.Add(key, pending);
            pending.RefreshAction();
            if (!pending.Lifetime.IsCancellationRequested)
            {
                if (_cancelled.Contains(key))
                    PublishFallback(pending);
                else if (IsDisconnected(owner.NetId))
                    CancelAsHost(pending);
            }
            return pending;
        }

        internal bool WasCancelled(ulong owner, uint id)
        {
            var key = new ChoiceKey(owner, id);
            return _cancelled.Contains(key) || _aborted.Contains(key);
        }

        internal bool WasActionCancelled(ulong owner, uint id) => _cancelledActions.Contains((owner, id));

        internal void MarkAborted(ChoiceKey key, GameAction action, uint? initialActionId)
        {
            _aborted.Add(key);
            if (initialActionId is { } initial)
                _cancelledActions.Add((action.OwnerId, initial));
            if (action.Id is { } current)
                _cancelledActions.Add((action.OwnerId, current));
        }

        internal void Dispose()
        {
            if (_lifetime.IsCancellationRequested)
                return;

            _synchronizer.PlayerChoiceReceived -= OnChoiceReceived;
            if (_lobby is not null)
                _lobby.RemotePlayerDisconnected -= OnPeerDisconnected;
            _lifetime.Cancel();
        }

        private bool IsDisconnected(ulong id) => _net.Type == NetGameType.Host && _net.IsConnected
            && id != _net.NetId && _lobby is not null && !_lobby.PlayerIds.Contains(id);

        private void OnChoiceReceived(Player owner, uint choiceId, NetPlayerChoiceResult result) =>
            _received.Add(new ChoiceKey(owner.NetId, choiceId));

        private void OnPeerDisconnected(ulong id)
        {
            foreach (var pending in _pending.Values.ToArray())
            {
                if (pending.Owner.NetId == id)
                    CancelAsHost(pending);
                if (pending.Action is GenericHookGameAction hook)
                    OnHookAssigned(hook);
                TryResumeDisconnectedAction(pending);
            }
        }

        private void CancelAsHost(PendingChoice pending)
        {
            if (pending.Fallback is null || _received.Contains(pending.Key)
                || WasCancelled(pending.Key.OwnerId, pending.Key.ChoiceId))
                return;

            var message = new SynchronizedChoiceCancellationMessage
            {
                OwnerId = pending.Key.OwnerId,
                ChoiceId = pending.Key.ChoiceId,
                Location = pending.Owner.RunState.RunLocation
            };
            CustomTargetedMessageWrapper.Send(message, _net);
            ApplyCancellation(pending.Key);
        }

        internal void ApplyCancellation(ChoiceKey key)
        {
            if (_lifetime.IsCancellationRequested || _aborted.Contains(key) || _received.Contains(key) || !_cancelled.Add(key))
                return;
            if (_pending.GetValueOrDefault(key) is { } pending)
                PublishFallback(pending);
        }

        private void PublishFallback(PendingChoice pending)
        {
            if (pending.Fallback is { } fallback)
                _synchronizer.ReceiveReplayChoice(pending.Owner, pending.Key.ChoiceId, fallback.ToNetData());
        }

        internal void OnHookAssigned(GenericHookGameAction hook)
        {
            var pending = _pending.Values.Where(choice => ReferenceEquals(choice.Action, hook)).ToArray();
            foreach (var choice in pending)
                choice.RefreshAction();

            if (hook.State == GameActionState.None && hook.ChoiceContext is not null && IsDisconnected(hook.OwnerId)
                && pending.Any(choice => !choice.Lifetime.IsCancellationRequested))
                _run.ActionQueueSynchronizer.RequestEnqueueHookAction(hook);
        }

        internal void TryResumeDisconnectedAction(PendingChoice pending)
        {
            if (!pending.Lifetime.IsCancellationRequested && pending.OutcomeSettled && !pending.ResumeRequested
                && pending.Action is { State: GameActionState.GatheringPlayerChoice } action
                && IsDisconnected(action.OwnerId))
            {
                pending.ResumeRequested = true;
                _run.ActionQueueSynchronizer.RequestResumeActionAfterPlayerChoice(action);
            }
        }

        internal void Remove(ChoiceKey key, bool abandonNativeChoice)
        {
            _pending.Remove(key);
            if (!abandonNativeChoice || NativeReceivedChoices?.GetValue(_synchronizer) is not IList choices)
                return;

            // WaitAsync ends our wait. The original synchronizer also retains a
            // completion source, which must be removed without recording a replay choice.
            for (var index = 0; index < choices.Count; index++)
            {
                var choice = choices[index];
                if (NativeChoiceOwner?.GetValue(choice) is not ulong owner || owner != key.OwnerId
                    || NativeChoiceId?.GetValue(choice) is not uint id || id != key.ChoiceId)
                    continue;

                choices.RemoveAt(index);
                (NativeChoiceCompletion?.GetValue(choice) as TaskCompletionSource<NetPlayerChoiceResult>)?.TrySetCanceled();
                break;
            }
        }
    }

    private sealed class PendingChoice : IAsyncDisposable
    {
        private readonly ChoiceSession _session;
        private readonly PlayerChoiceContext _context;
        private readonly CancellationTokenSource _lifetime;
        private GameAction _observedAction;
        private uint? _initialActionId;
        private Task _cancellation;

        internal PendingChoice(ChoiceSession session, ChoiceKey key, Player owner,
            PlayerChoiceContext context, PlayerChoiceResult fallback)
        {
            _session = session;
            Key = key;
            Owner = owner;
            _context = context;
            Fallback = fallback;
            _lifetime = CancellationTokenSource.CreateLinkedTokenSource(session.Lifetime);
            Lifetime = _lifetime.Token;
        }

        internal ChoiceKey Key { get; }
        internal Player Owner { get; }
        internal PlayerChoiceResult Fallback { get; }
        internal bool OutcomeSettled { get; set; }
        internal bool ResumeRequested { get; set; }
        internal GameAction Action => GetChoiceAction(_context);
        internal CancellationToken Lifetime { get; }

        internal void RefreshAction()
        {
            var action = Action;
            if (!ReferenceEquals(action, _observedAction))
            {
                if (_observedAction is not null)
                    _observedAction.BeforeCancelled -= OnActionCancelled;
                _observedAction = action;
                _initialActionId = action?.Id;
                if (action is not null)
                    action.BeforeCancelled += OnActionCancelled;
            }

            _initialActionId ??= action?.Id;
            if (action?.State == GameActionState.Canceled)
                OnActionCancelled(action);
        }

        private void OnActionCancelled(GameAction action)
        {
            _session.MarkAborted(Key, action, _initialActionId);
            // The queue is still inside Cancel/RemoveAt here. Let that finish
            // before an awaiting choice can return into the action executor.
            _cancellation ??= _lifetime.CancelAsync();
        }

        public async ValueTask DisposeAsync()
        {
            if (_observedAction is not null)
                _observedAction.BeforeCancelled -= OnActionCancelled;
            if (_cancellation is not null)
                await _cancellation;

            _session.Remove(Key, _lifetime.IsCancellationRequested);
            if (_observedAction is { State: GameActionState.Canceled } action)
            {
                (NativeActionResumption?.GetValue(action) as TaskCompletionSource)?.TrySetCanceled();
                if (action is GenericHookGameAction hook)
                    (NativeHookStart?.GetValue(hook) as TaskCompletionSource)?.TrySetCanceled();
            }
            _lifetime.Dispose();
        }
    }
}

public sealed class SynchronizedChoiceCancellationMessage : ICustomTargetedMessage
{
    public RunLocation Location { get; set; }
    public ulong OwnerId { get; set; }
    public uint ChoiceId { get; set; }
    public bool IsRewardMessage => false;
    public bool ShouldBroadcast => false;
    public bool ShouldBuffer => false;
    public NetTransferMode Mode => NetTransferMode.Reliable;
    public LogLevel LogLevel => LogLevel.Debug;

    public void Serialize(PacketWriter writer)
    {
        Location.Serialize(writer);
        writer.WriteULong(OwnerId, 64);
        writer.WriteUInt(ChoiceId, 32);
    }

    public void Deserialize(PacketReader reader)
    {
        var location = new RunLocation();
        location.Deserialize(reader);
        Location = location;
        OwnerId = reader.ReadULong(64);
        ChoiceId = reader.ReadUInt(32);
    }

    public void HandleMessage(ulong senderId) => SynchronizedPlayerChoice.ReceiveCancellation(this, senderId);
}
