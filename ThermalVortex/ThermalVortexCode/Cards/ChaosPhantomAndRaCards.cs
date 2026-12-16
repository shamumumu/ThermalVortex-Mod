using BaseLib.Utils;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using System.Reflection;
using System.Runtime.ExceptionServices;
using ThermalVortex.ThermalVortexCode.Character;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Relics;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.Vfx;
using ThermalVortex.ThermalVortexCode.Patches;

namespace ThermalVortex.ThermalVortexCode.Cards;

public partial class ChaosPhantom : MonsterCard,
    IMonsterFieldEnterResolvedListener,
    IMonsterFieldLeaveListener,
    IMonsterFieldLeaveResolvedListener,
    IMonsterFieldAttackTargetRule
{
    public override string CustomPortraitPath => "chaos_phantom.png".BigCardImagePath();
    public override string PortraitPath => "chaos_phantom.png".CardImagePath();
    public override string BetaPortraitPath => "chaos_phantom.png".CardImagePath();

    private int? _copiedMaxHp;
    private CardType? _copiedType;
    private TargetType? _copiedTargetType;
    private string _copiedTitle;
    private ChaosPhantomCopyState _copiedState;
    private HashSet<CardKeyword> _keywordsBeforeCopy;
    private long _copyGeneration;
    private bool _copyEnteredField;
    private bool _copyHadPlayTarget;
    private bool _inspectionShowsCopy;
    private MonsterFieldHealth? _inspectionHealth;
    private CopyLeaveScope _leavingCopy;

    public override int MonsterMaxHp => Math.Max(1, _copiedMaxHp ?? 1);
    public override string Title => _copiedTitle ?? base.Title;
    public override CardType Type => _copiedType ?? base.Type;
    public override TargetType TargetType => _copiedTargetType ?? TargetType.Self;
    public bool CanBeAttackTarget => _copiedState?.CanBeAttackTarget(this) ?? true;
    internal CardModel CopiedMonsterForIdentity => _copiedState?.EffectSource;

    public ChaosPhantom() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self)
    {
        WithCostUpgradeBy(-1);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
        WithTips(card => ((ChaosPhantom)card).CreateCopiedMonsterTips());
    }

    protected override bool IsPlayable =>
        base.IsPlayable && (TryGetOwner() is null || CanCopyFromDiscard());

    internal bool CanCopyFromDiscard() => GetCopyCandidates().Any();

    private IReadOnlyList<CardModel> GetCopyCandidates(HashSet<CardModel> visited = null)
    {
        var candidates = CardSelectionHelper.DiscardPileMonsters(TryGetOwner())
            .Where(card => !ReferenceEquals(card, this) && visited?.Contains(card) != true)
            .ToList();
        // An unformed Phantom can lead to another choice, but only if a
        // concrete source remains after following that chain.
        return candidates.Any(HasCopySource) ? candidates : [];
    }

    private static bool HasCopySource(CardModel card) =>
        card is not ChaosPhantom phantom || phantom._copiedState?.EffectSource is not null;

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(Owner);
        if (!isCombatValid() || play.ResultPile != MonsterFieldPile.FieldPileType)
            return;

        var hasRoom = play.IsFirstInSeries
            ? MonsterFieldService.CanPlaceOnField(this)
            : !MonsterFieldService.IsFull(Owner);
        var selected = hasRoom ? await ChooseCopySource(ctx) : null;
        if (selected is null || !isCombatValid())
        {
            if (play.IsFirstInSeries && isCombatValid())
                await ResolveFailedCopy(ctx);
            return;
        }

        // The native wrapper uses this same card for all replay indices, then
        // moves the original to its result pile. A replay needs its own form
        // before executing source effects that reference the physical host.
        var host = play.IsFirstInSeries ? this : CloneMonsterForReplay() as ChaosPhantom;
        if (host is null)
            return;

        var keepCopy = false;
        var entered = false;
        void MarkEntered(MonsterFieldEnterEvent enterEvent)
        {
            if (ReferenceEquals(enterEvent.Card, host))
                entered = true;
        }

        if (!play.IsFirstInSeries)
            MonsterFieldEventService.MonsterEnteredVisual += MarkEntered;
        try
        {
            bool CanStartCopy() => isCombatValid()
                && CardSelectionHelper.IsCurrentPileCard(Owner, selected, PileType.Discard);

            if (!CanStartCopy() || !MonsterFieldService.CanPlaceOnField(host))
                return;

            // Own the slot before the copied effect can use materials, find
            // linked monsters or attempt a summon on the snapshot.
            MonsterFieldService.MarkPending(host);
            await RelinquishedControlPower.ReleaseForCopyReset(host);
            host.CopyAttributes(selected);
            await PhoenixRevivalPower.Synchronize(ctx, Owner);
            if (host._copiedState?.EffectSource is not { } effectSource || !CanStartCopy())
                return;

            // Give a replay clone its own receipt before its copied effect
            // can queue a link. SpecialSummon must consume this same receipt.
            if (!play.IsFirstInSeries)
                MonsterSummonEffects.CapturePlayFor(host, play);
            if (!await ChaosPhantomCopyService.Resolve(ctx, host, effectSource, play, CanStartCopy)
                || !isCombatValid() || !MonsterFieldService.CanPlaceOnField(host))
                return;

            if (play.IsFirstInSeries)
                keepCopy = MonsterFieldService.IsPending(host) && host.Pile?.Type == PileType.Play;
            else
                keepCopy = await MonsterFieldService.SpecialSummon(ctx, host, this);
        }
        finally
        {
            if (!play.IsFirstInSeries)
                MonsterFieldEventService.MonsterEnteredVisual -= MarkEntered;

            if (!keepCopy && !entered && !MonsterFieldService.IsOnField(host))
            {
                await RelinquishedControlPower.ReleaseForCopyReset(host);
                host.ClearCopiedState(host._copyGeneration);
                await PhoenixRevivalPower.Synchronize(ctx, Owner);
                if (!play.IsFirstInSeries)
                {
                    MonsterSummonEffects.ClearPreparation(host);
                    await EffectTargeting.RemoveUncommittedTransientCard(host);
                }
                else if (isCombatValid())
                    await host.ResolveFailedCopy(ctx);
            }
        }
    }

    internal override async Task ReplayMonsterSummonEffect(PlayerChoiceContext ctx, CardPlay play)
    {
        var owner = Owner;
        var valid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        var sameEntry = MonsterFieldService.CaptureSharedFieldTarget(owner, this);
        bool IsCurrent() => valid() && sameEntry();
        if (MonsterSummonEffects.IsStageReplay(this))
        {
            if (_copiedState is { EffectSource: { } source } state && IsActiveCompleteCopy(state))
                await ChaosPhantomCopyService.Resolve(ctx, this, source, play,
                    () => IsCurrent() && IsActiveCompleteCopy(state), replay: true);
            return;
        }

        // A gate places the physical Phantom directly. Its former disguise
        // expired on departure. Pick from the new controller's discard pile.
        var selected = await ChooseCopySource(ctx);
        if (!IsCurrent() || !CardSelectionHelper.IsCurrentPileCard(owner, selected, PileType.Discard))
            return;
        CopyAttributes(selected);
        if (_copiedState is { EffectSource: { } effect } copy)
            await ChaosPhantomCopyService.Resolve(ctx, this, effect, play,
                () => IsCurrent() && IsActiveCompleteCopy(copy)
                    && CardSelectionHelper.IsCurrentPileCard(owner, selected, PileType.Discard));
    }

    // Reprise only the borrowed entry effects. The actual entry flag and the
    // physical monster's own inherited effects belong to their usual dispatchers.
    internal Task ReplayCopiedEntry(PlayerChoiceContext ctx) =>
        _copyEnteredField && _copiedState is { } state && IsActiveCompleteCopy(state)
            ? state.AfterSummoned(ctx, this, _copyHadPlayTarget, replay: true)
            : Task.CompletedTask;

    internal void ReassignCopiedController(Player recipient)
    {
        if (recipient is not null && ReferenceEquals(Owner, recipient)
            && _copiedState?.EffectSource is { } source && !ReferenceEquals(source.Owner, recipient))
            source.GiveToAnotherPlayer(recipient);
    }

    private async Task<CardModel> ChooseCopySource(PlayerChoiceContext ctx)
    {
        var owner = Owner;
        var visited = new HashSet<CardModel>(new ReferenceComparer<CardModel>()) { this };
        CardModel selected;
        while (true)
        {
            var candidates = GetCopyCandidates(visited);
            selected = await CardSelectionHelper.ChooseOne(
                ctx, owner, candidates, "THERMALVORTEX-CHAOS_PHANTOM.selectionPrompt", false);
            if (selected is null
                || !visited.Add(selected)
                || !CardSelectionHelper.IsCurrentPileCard(owner, selected, PileType.Discard))
                return null;

            if (HasCopySource(selected))
                break;
        }

        return visited.Any(card => !ReferenceEquals(card, this)
            && !CardSelectionHelper.IsCurrentPileCard(owner, card, PileType.Discard)) ? null : selected;
    }

    private async Task ResolveFailedCopy(PlayerChoiceContext ctx)
    {
        if (MonsterFieldService.IsOnField(this))
            return;

        MonsterFieldService.UnmarkPending(this);
        MonsterFieldUpgradeLockService.CancelAwaitingFieldEntry(this);
        // The native wrapper cached the result pile before OnPlay. Moving the
        // failed card out of Play prevents that cached field result from firing.
        if (Pile?.Type == PileType.Play)
            await MonsterFieldService.SendUsedCardToDiscardOrExhaust(ctx, this, this);
    }

    protected override void AddExtraArgsToDescription(LocString locString)
    {
        base.AddExtraArgsToDescription(locString);
        locString.Add("HasCopiedMonster", _copiedState is not null);
        locString.Add("ShowCopiedMonster", ShouldShowCopy);
        locString.Add("CopiedMonster", _copiedTitle ?? string.Empty);
        var health = MonsterFieldService.IsOnField(this)
            ? MonsterFieldHealthService.PeekHealth(this)
            : _inspectionHealth.GetValueOrDefault();
        if (health.IsValid)
        {
            locString.Add("HasPreviewMonsterHp", true);
            locString.Add("PreviewMonsterHp", health.MaxHp);
        }
    }

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _copiedState = _copiedState?.Clone();
        _keywordsBeforeCopy = _keywordsBeforeCopy is null ? null : [.. _keywordsBeforeCopy];
        _leavingCopy = null;
        _copyEnteredField = false;
    }

    internal void AttachInspectionSource(ChaosPhantom source)
    {
        _inspectionShowsCopy = source?._copiedState is not null
            && (MonsterFieldService.IsOnField(source) || source._inspectionShowsCopy);
        _inspectionHealth = _inspectionShowsCopy
            ? source._inspectionHealth ?? MonsterFieldHealthService.PeekHealth(source)
            : null;
    }

    private bool ShouldShowCopy => _copiedState is not null
        && (MonsterFieldService.IsOnField(this) || _inspectionShowsCopy);

    public override async Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel source)
    {
        if (ReferenceEquals(card, this)
            && oldPileType == MonsterFieldPile.FieldPileType
            && card.Pile?.Type != MonsterFieldPile.FieldPileType
            && _leavingCopy is not null)
        {
            _leavingCopy.Departed = true;
        }

        if (ReferenceEquals(card, this)
            && _copiedState is not null
            && !IsCopyLeaving(_copiedState)
            && card.Pile?.Type is PileType.Hand or PileType.Draw or PileType.Discard or PileType.Exhaust)
        {
            await RelinquishedControlPower.ReleaseForCopyReset(this);
            ClearCopiedState(_copyGeneration);
            await PhoenixRevivalPower.Synchronize(null, Owner);
        }
    }

    public async Task AfterMonsterEnteredFieldResolved(
        PlayerChoiceContext ctx,
        MonsterFieldEnterEvent enterEvent)
    {
        if (!ReferenceEquals(enterEvent.Card, this)
            || _copiedState is null
            || _copyEnteredField
            || IsCopyLeaving(_copiedState))
            return;

        _copyEnteredField = true;
        await _copiedState.AfterSummoned(ctx, this, _copyHadPlayTarget);
        await PhoenixRevivalPower.Synchronize(ctx, Owner);
    }

    public Task AfterMonsterLeftField(
        PlayerChoiceContext ctx,
        MonsterFieldLeaveEvent leaveEvent) =>
        ResolveCopiedLeaving(ctx, leaveEvent, resolved: false);

    public Task AfterMonsterLeftFieldResolved(
        PlayerChoiceContext ctx,
        MonsterFieldLeaveEvent leaveEvent) =>
        ResolveCopiedLeaving(ctx, leaveEvent, resolved: true);

    private Task ResolveCopiedLeaving(
        PlayerChoiceContext ctx, MonsterFieldLeaveEvent leaveEvent, bool resolved)
    {
        if (!ReferenceEquals(leaveEvent.Card, this))
            return Task.CompletedTask;

        var leaving = _leavingCopy;
        var state = leaving?.State ?? _copiedState;
        if (state is null)
            return Task.CompletedTask;

        if (leaving is not null)
        {
            if (resolved ? leaving.ResolvedInvoked : leaving.LeavingInvoked)
                return Task.CompletedTask;

            if (resolved)
                leaving.ResolvedInvoked = true;
            else
                leaving.LeavingInvoked = true;
        }

        return resolved
            ? state.AfterLeftField(ctx, this, leaveEvent)
            : state.BeforeLeftField(ctx, this, leaveEvent);
    }

    internal Task TriggerCopiedUpkeep(PlayerChoiceContext ctx, Player recipient) =>
        _copiedState?.OnUpkeep(ctx, this, recipient) ?? Task.CompletedTask;

    internal bool IsCompleteCopyOf<T>() =>
        IsCompleteCopyOf(typeof(T));

    internal bool IsCompleteCopyOf(Type type) =>
        type is not null && type.IsInstanceOfType(_copiedState?.EffectSource);

    internal bool HasCompleteCopyEffect<TEffect>() where TEffect : ICyberCopyableEffect =>
        _copiedState?.HasEffect<TEffect>() == true;

    internal bool HasCompleteCopyEffect<TEffect>(Func<TEffect, bool> predicate)
        where TEffect : ICyberCopyableEffect =>
        _copiedState?.HasEffect(predicate) == true;

    internal int CompleteCopyInheritedAttack => _copiedState?.InheritedAttack ?? 0;
    internal int CompleteCopyAttackContribution => _copiedState?.TotalAttackContribution ?? 0;
    internal bool CopiedMonsterWasUpgraded => _copiedState?.SourceWasUpgraded == true;

    internal Task SynchronizeCompleteCopyPersistentEffects(PlayerChoiceContext ctx) =>
        _copiedState?.SynchronizePersistentEffects(ctx, this) ?? Task.CompletedTask;

    internal bool HasActiveCompleteCopy => _copiedState is not null && IsActiveCompleteCopy(_copiedState);

    internal IEnumerable<ICyberCopyableEffect> CreateCompleteCopyDevourEffects() =>
        _copiedState?.CreateDevourEffects() ?? Array.Empty<ICyberCopyableEffect>();

    internal void SetCompleteCopyMaxHp(int maxHp) =>
        _copiedMaxHp = Math.Max(1, maxHp);

    internal void SetCopiedPlayTarget(bool hasTarget) => _copyHadPlayTarget = hasTarget;

    internal ChaosPhantomCopyState CloneCompleteCopyState() => _copiedState?.Clone();

    internal bool IsActiveCompleteCopy(ChaosPhantomCopyState state) =>
        ReferenceEquals(_copiedState, state)
        && !IsCopyLeaving(state)
        && MonsterFieldService.IsOnField(this);

    private void CopyAttributes(CardModel selected)
    {
        RelinquishedControlPower.DetachForCopyReset(this);
        var previous = _copiedState;
        var captured = ChaosPhantomCopyState.Capture(selected);
        _keywordsBeforeCopy ??= Keywords.ToHashSet();
        _copiedState = captured;
        if (previous is not null && !IsCopyLeaving(previous))
            previous.Release();

        _copyGeneration++;
        _copyEnteredField = false;
        _copyHadPlayTarget = false;
        _inspectionShowsCopy = false;
        _inspectionHealth = null;
        var copied = _copiedState?.EffectSource ?? selected;
        _copiedMaxHp = Math.Max(1, MonsterFieldHealthService.GetEffectiveMaxHpForCopy(selected));
        _copiedType = copied.Type;
        _copiedTargetType = copied.TargetType;
        _copiedTitle = copied.Title;

        foreach (var keyword in Keywords.ToList())
            RemoveKeyword(keyword);

        foreach (var keyword in copied.Keywords)
            AddKeyword(keyword);

        var effectiveMaxHp = MonsterFieldHealthService.GetInitialMaxHp(this);
        MonsterFieldHealthService.SetHealth(this, effectiveMaxHp, effectiveMaxHp);
    }

    private void ClearCopiedState(long generation)
    {
        if (_copyGeneration != generation)
            return;

        RelinquishedControlPower.DetachForCopyReset(this);
        var state = _copiedState;
        _copiedState = null;
        _copiedMaxHp = null;
        _copiedType = null;
        _copiedTargetType = null;
        _copiedTitle = null;
        _copyEnteredField = false;
        _copyHadPlayTarget = false;
        _inspectionShowsCopy = false;
        _inspectionHealth = null;
        _copyGeneration++;
        if (_keywordsBeforeCopy is not null)
        {
            foreach (var keyword in Keywords.ToList())
                RemoveKeyword(keyword);
            foreach (var keyword in _keywordsBeforeCopy)
                AddKeyword(keyword);
            _keywordsBeforeCopy = null;
        }

        MonsterFieldService.UnmarkPending(this);
        MonsterFieldHealthService.ForgetCopyMaxHp(this);
        if (MonsterFieldService.IsOnField(this))
        {
            var maxHp = MonsterFieldHealthService.GetInitialMaxHp(this);
            MonsterFieldHealthService.SetHealth(this, maxHp, maxHp);
        }
        else
        {
            MonsterFieldHealthService.Clear(this);
        }

        if (state is not null && !IsCopyLeaving(state))
            state.Release();
    }

    internal static IDisposable BeginFieldLeave(CardModel card)
    {
        if (card is not ChaosPhantom phantom || phantom._copiedState is null)
            return EmptyCopyLeaveScope.Instance;

        var current = phantom._leavingCopy;
        if (current is not null && current.Generation == phantom._copyGeneration)
        {
            current.Depth++;
            return new CopyLeaveHandle(phantom, current);
        }

        var scope = new CopyLeaveScope(phantom._copiedState, phantom._copyGeneration, current);
        phantom._leavingCopy = scope;
        return new CopyLeaveHandle(phantom, scope);
    }

    private bool IsCopyLeaving(ChaosPhantomCopyState state)
    {
        for (var scope = _leavingCopy; scope is not null; scope = scope.Previous)
            if (ReferenceEquals(scope.State, state))
                return true;
        return false;
    }

    private void FinishFieldLeave(CopyLeaveScope scope)
    {
        if (--scope.Depth > 0)
            return;

        var abortedBeforeDeparture = !scope.Departed && MonsterFieldService.IsOnField(this);
        if (ReferenceEquals(_copiedState, scope.State))
        {
            if (!abortedBeforeDeparture)
                ClearCopiedState(scope.Generation);
        }
        if (!ReferenceEquals(_copiedState, scope.State))
            scope.State.Release();
        if (ReferenceEquals(_leavingCopy, scope))
            _leavingCopy = scope.Previous;
    }

    private IEnumerable<IHoverTip> CreateCopiedMonsterTips()
    {
        var preview = ShouldShowCopy ? _copiedState?.CreatePreview(this) : null;
        if (preview is not null)
            yield return new CardHoverTip(preview);
    }

    private sealed class CopyLeaveScope(ChaosPhantomCopyState state, long generation, CopyLeaveScope previous)
    {
        internal ChaosPhantomCopyState State { get; } = state;
        internal long Generation { get; } = generation;
        internal CopyLeaveScope Previous { get; } = previous;
        internal int Depth { get; set; } = 1;
        internal bool LeavingInvoked { get; set; }
        internal bool ResolvedInvoked { get; set; }
        internal bool Departed { get; set; }
    }

    private sealed class CopyLeaveHandle(ChaosPhantom host, CopyLeaveScope scope) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            host.FinishFieldLeave(scope);
        }
    }

    private sealed class EmptyCopyLeaveScope : IDisposable
    {
        internal static readonly EmptyCopyLeaveScope Instance = new();
        public void Dispose() { }
    }
}

internal static class ChaosPhantomCopyService
{
    private static readonly MethodInfo CardOnPlay = typeof(CardModel).GetMethod(
        "OnPlay",
        BindingFlags.Instance | BindingFlags.NonPublic,
        null,
        [typeof(PlayerChoiceContext), typeof(CardPlay)],
        null);
    private static readonly AsyncLocal<CopyExecutionScope> CurrentExecution = new();

    internal static async Task<bool> Resolve(
        PlayerChoiceContext ctx,
        ChaosPhantom host,
        CardModel selected,
        CardPlay play,
        Func<bool> isOperationValid,
        bool replay = false)
    {
        // Lava Golem targets an ally only to pay its own summoning cost. Its
        // unregistered copy must never enter a pile or charge a teammate.
        if (selected is LavaGolem golem)
        {
            if (!isOperationValid())
                return false;
            await golem.ResolveSummonAttack(ctx, host);
            return true;
        }

        var target = await EffectTargeting.ResolveForAutoPlay(
            ctx, host.Owner, selected, play.Target, isOperationValid);
        if (!isOperationValid())
            return false;

        // The host already owns its slot. A source with no legal target has
        // no targeted play effect, but still supplies its form and field rules.
        host.SetCopiedPlayTarget(target is not null);
        if (target is null)
            return true;

        var copiedPlay = new CardPlay
        {
            Card = host,
            Player = play.Player,
            Target = target,
            ResultPile = play.ResultPile,
            Resources = play.Resources,
            IsAutoPlay = play.IsAutoPlay,
            PlayIndex = 0,
            PlayCount = 1
        };
        var execution = new CopyExecutionScope(host, selected, CurrentExecution.Value);
        CurrentExecution.Value = execution;
        try
        {
            var invocation = replay && selected is ThermalVortexCard replaySource
                ? replaySource.ReplayMonsterSummonEffect(ctx, copiedPlay)
                : CardOnPlay?.Invoke(selected, [ctx, copiedPlay]) as Task;
            if (invocation is not null)
                await invocation;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
        }
        finally
        {
            CurrentExecution.Value = execution.Previous;
        }

        return true;
    }

    internal static bool IsResolvingCopiedSource(CardModel card) =>
        CurrentExecution.Value is { } execution && ReferenceEquals(execution.Card, card);

    internal static CardModel ResolveEffectHost(CardModel card)
    {
        var execution = CurrentExecution.Value;
        return execution is not null && ReferenceEquals(execution.Card, card)
            ? execution.Host
            : card;
    }

    private sealed class CopyExecutionScope(
        ChaosPhantom host,
        CardModel card,
        CopyExecutionScope previous)
    {
        internal ChaosPhantom Host { get; } = host;
        internal CardModel Card { get; } = card;
        internal CopyExecutionScope Previous { get; } = previous;
    }
}

public interface IChaosPhantomCopyableEffectProvider
{
    IEnumerable<ICyberCopyableEffect> CreateChaosPhantomCopyableEffects();
}

internal sealed class ChaosPhantomCopyState
{
    private CardModel _effectSource;
    private List<ICyberCopyableEffect> _effects;
    private bool _delegateNativeLifecycle;
    private int _inheritedAttack;
    private bool _sourceWasUpgraded;

    private ChaosPhantomCopyState(
        CardModel effectSource,
        IEnumerable<ICyberCopyableEffect> effects,
        bool delegateNativeLifecycle,
        int inheritedAttack,
        bool sourceWasUpgraded)
    {
        _effectSource = effectSource;
        _effects = effects?.Where(effect => effect is not null).ToList() ?? [];
        _delegateNativeLifecycle = delegateNativeLifecycle;
        _inheritedAttack = Math.Max(0, inheritedAttack);
        _sourceWasUpgraded = sourceWasUpgraded;
    }

    internal CardModel EffectSource => _effectSource;
    internal int InheritedAttack => _inheritedAttack;
    internal int TotalAttackContribution
    {
        get
        {
            if (_effectSource is null)
                return _inheritedAttack;

            var snapshotInherited = CyberDevourState.GetStoredInheritedAttackContribution(_effectSource);
            return Math.Max(
                0,
                CyberDevourState.GetTotalAttackContribution(_effectSource)
                    + _inheritedAttack
                    - snapshotInherited);
        }
    }
    internal bool SourceWasUpgraded => _sourceWasUpgraded;

    internal static ChaosPhantomCopyState Capture(CardModel source)
    {
        if (source is ChaosPhantom phantom)
        {
            var copied = phantom.CloneCompleteCopyState();
            // A complete copy borrows the source body's own combat growth as
            // part of its temporary form. A replay clone does not use Capture:
            // it clones this form and the physical body's growth separately.
            copied?.AddBorrowedGrowth(CyberDevourState.CaptureCombatSnapshot(source));
            copied?.PrepareForCopyPlay();
            return copied;
        }

        if (source?.MutableClone() is not CardModel snapshot)
            return null;

        CyberDevourState.CopyDynamicStateForCompleteCopy(source, snapshot);
        var effects = CyberDevourState.CreateEffectsForCompleteCopy(source).ToList();
        if (source is IChaosPhantomCopyableEffectProvider completeProvider)
        {
            effects.AddRange(completeProvider.CreateChaosPhantomCopyableEffects()
                .Select(effect => effect?.Clone())
                .Where(effect => effect is not null));
        }

        var state = new ChaosPhantomCopyState(
            snapshot,
            effects,
            source is not ICyberCopyableEffectProvider
                && source is not IChaosPhantomCopyableEffectProvider,
            CyberDevourState.GetStoredInheritedAttackContribution(source),
            source.CurrentUpgradeLevel > 0);
        state.PrepareForCopyPlay();
        return state;
    }

    private void PrepareForCopyPlay()
    {
        CyberDevourState.SetCompleteCopyInheritedAttack(_effectSource, _inheritedAttack);
        if (_effectSource is PhantomSummoningGodExodia god)
            god.ResetExecutionForCompleteCopy();
    }

    internal void Release()
    {
        CyberDevourState.ReleaseCompleteCopySnapshot(_effectSource);
        _effectSource = null;
        _effects.Clear();
        _inheritedAttack = 0;
    }

    internal ChaosPhantomCopyState Clone()
    {
        if (_effectSource?.MutableClone() is not CardModel clonedSource)
            return null;

        CyberDevourState.CopyDynamicStateForCompleteCopy(_effectSource, clonedSource);
        return new ChaosPhantomCopyState(
            clonedSource,
            _effects.Select(effect => effect?.Clone()),
            _delegateNativeLifecycle,
            _inheritedAttack,
            _sourceWasUpgraded);
    }

    internal CardModel CreatePreview(ChaosPhantom host)
    {
        if (_effectSource is null)
            return null;
        var preview = CyberDevourState.CreateInspectionSnapshot(_effectSource);
        var borrowed = CyberDevourState.CaptureDisplaySnapshot(_effectSource);
        var own = CyberDevourState.CaptureDisplaySnapshot(host);
        var combined = new CyberDevourCombatSnapshot(
            (borrowed?.MaxHpBonus ?? 0) + (own?.MaxHpBonus ?? 0),
            (borrowed?.CurrentHpBonus ?? 0) + (own?.CurrentHpBonus ?? 0),
            (borrowed?.AttackContribution ?? 0) + (own?.AttackContribution ?? 0),
            (borrowed?.Effects ?? []).Concat(own?.Effects ?? []),
            (borrowed?.Records ?? []).Concat(own?.Records ?? []));
        CyberDevourState.AttachCombatPreviewSnapshot(preview, combined);
        return preview;
    }

    internal bool CanBeAttackTarget(CardModel host) =>
        !_effects.Any(effect => effect.PreventsEnemyAttackTarget(host))
        && (_effectSource is not IMonsterFieldAttackTargetRule rule || rule.CanBeAttackTarget);

    internal bool HasEffect<TEffect>() where TEffect : ICyberCopyableEffect =>
        _effects.Any(effect => effect is TEffect);

    internal bool HasEffect<TEffect>(Func<TEffect, bool> predicate)
        where TEffect : ICyberCopyableEffect =>
        _effects.OfType<TEffect>().Any(predicate);

    internal IEnumerable<ICyberCopyableEffect> CreateDevourEffects() =>
        _effects
            // These transitions belong to complete copying, and are not
            // devourable effects of the original Herz or Ra monsters either.
            .Where(effect => effect is not ChaosPhantomHerzTransitionEffect
                && effect is not ChaosPhantomRaTransitionEffect
                && effect is not ChaosPhantomSleepingTabletTransitionEffect)
            .Select(effect => effect.Clone());

    private void AddBorrowedGrowth(CyberDevourCombatSnapshot growth)
    {
        if (growth is null)
            return;
        _inheritedAttack += growth.AttackContribution;
        _effects.AddRange(growth.Effects.Select(effect => effect.Clone()));
        CyberDevourState.AddSnapshotGrowth(_effectSource, growth);
    }

    internal Task SynchronizePersistentEffects(PlayerChoiceContext ctx, ChaosPhantom host) =>
        CyberDevourState.SynchronizePersistentEffects(
            ctx, host, _effects.Concat(CyberDevourState.GetOwnInheritedEffects(host)),
            () => host.IsActiveCompleteCopy(this));

    internal async Task AfterSummoned(PlayerChoiceContext ctx, ChaosPhantom host, bool hadPlayTarget,
        bool replay = false)
    {
        var controller = host.Owner;
        var valid = MonsterFieldService.CaptureMaterialUseValidity(controller);
        bool IsCurrent() => valid() && ReferenceEquals(host.Owner, controller) && host.IsActiveCompleteCopy(this);
        if (!IsCurrent())
            return;
        using var effectSource = AshBlossomActionNegation.EnterSource(host);
        await SynchronizePersistentEffects(ctx, host);
        foreach (var effect in _effects.ToList())
        {
            if (!IsCurrent())
                return;
            if (replay && effect is (ChaosPhantomHerzTransitionEffect or ChaosPhantomRaTransitionEffect
                or ChaosPhantomSleepingTabletTransitionEffect))
                continue;
            await effect.OnCyberSummoned(ctx, host, host);
        }

        if (IsCurrent()
            && _delegateNativeLifecycle
            && (hadPlayTarget || !_effectSource.TargetType.IsSingleTarget())
            && _effectSource is IMonsterFieldEnterResolvedListener listener)
        {
            await listener.AfterMonsterEnteredFieldResolved(
                ctx,
                new MonsterFieldEnterEvent(host, MonsterFieldHealthService.PeekHealth(host)));
        }
    }

    internal async Task OnUpkeep(PlayerChoiceContext ctx, ChaosPhantom host, Player recipient)
    {
        if (!host.IsActiveCompleteCopy(this))
            return;
        using var effectSource = AshBlossomActionNegation.EnterSource(host);
        if (ReferenceEquals(host.Owner, recipient))
            await SynchronizePersistentEffects(ctx, host);
        foreach (var effect in _effects.ToList())
        {
            if (!host.IsActiveCompleteCopy(this))
                return;
            await CyberDevourState.ResolveUpkeepEffect(ctx, host, host, effect, recipient);
        }
    }

    internal async Task BeforeLeftField(
        PlayerChoiceContext ctx,
        ChaosPhantom host,
        MonsterFieldLeaveEvent leaveEvent)
    {
        using var effectSource = AshBlossomActionNegation.EnterSource(host);
        var isMaterialUseValid = leaveEvent.WasUsedAsMaterial
            ? MonsterFieldService.CaptureMaterialUseValidity(host.Owner)
            : null;
        foreach (var effect in _effects.ToList())
        {
            if (isMaterialUseValid?.Invoke() == false)
                return;
            await effect.OnCyberLeavingField(ctx, host, leaveEvent);
            if (isMaterialUseValid?.Invoke() == false)
                return;
        }

        if (isMaterialUseValid?.Invoke() == false)
            return;
        if (_delegateNativeLifecycle && _effectSource is IMonsterFieldLeaveListener listener)
            await listener.AfterMonsterLeftField(ctx, leaveEvent);
    }

    internal async Task AfterLeftField(
        PlayerChoiceContext ctx,
        ChaosPhantom host,
        MonsterFieldLeaveEvent leaveEvent)
    {
        using var effectSource = AshBlossomActionNegation.EnterSource(host);
        var isMaterialUseValid = leaveEvent.WasUsedAsMaterial
            ? MonsterFieldService.CaptureMaterialUseValidity(host.Owner)
            : null;
        foreach (var effect in _effects.ToList())
        {
            if (isMaterialUseValid?.Invoke() == false)
                return;
            await effect.OnCyberLeftFieldResolved(ctx, host, leaveEvent);
            if (isMaterialUseValid?.Invoke() == false)
                return;
        }

        if (isMaterialUseValid?.Invoke() == false)
            return;
        if (_delegateNativeLifecycle && _effectSource is IMonsterFieldLeaveResolvedListener listener)
            await listener.AfterMonsterLeftFieldResolved(ctx, leaveEvent);
    }
}

internal sealed class ChaosPhantomSleepingTabletTransitionEffect : ICyberCopyableEffect
{
    public ICyberCopyableEffect Clone() => new ChaosPhantomSleepingTabletTransitionEffect();

    // This transition belongs to complete copying, never to devour inheritance.
    public string GetDevourDisplayText() => string.Empty;

    public async Task OnCyberSummoned(PlayerChoiceContext ctx, CardModel host, AbstractModel source)
    {
        var owner = host?.Owner?.Creature;
        if (owner is null || !MonsterFieldService.IsOnField(host))
            return;

        if (owner.GetPower<MillenniumSleepingTabletPower>() is null)
            await ThermalVortexCommandCompat.ApplyPower<MillenniumSleepingTabletPower>(ctx, owner, 1, owner, host, false);

        owner.GetPower<MillenniumSleepingTabletPower>()?.Bind(host);
    }

    public Task OnCyberUpkeep(PlayerChoiceContext ctx, CardModel host, AbstractModel source) =>
        Task.CompletedTask;
}

internal sealed class ChaosPhantomHerzTransitionEffect(bool copiedUpgraded) : ICyberCopyableEffect
{
    private readonly bool _copiedUpgraded = copiedUpgraded;

    public ICyberCopyableEffect Clone() =>
        new ChaosPhantomHerzTransitionEffect(_copiedUpgraded);

    public string GetDevourDisplayText() => string.Empty;

    public async Task OnCyberSummoned(
        PlayerChoiceContext ctx,
        CardModel host,
        AbstractModel source)
    {
        var owner = host?.Owner?.Creature;
        if (owner is null)
            return;

        if (!owner.HasPower<CyberDragonHerzPower>())
            await ThermalVortexCommandCompat.ApplyPower<CyberDragonHerzPower>(ctx, owner, 1, owner, host, false);

        owner.GetPower<CyberDragonHerzPower>()?.BindCompleteCopy(host, _copiedUpgraded);
    }

    public Task OnCyberUpkeep(
        PlayerChoiceContext ctx,
        CardModel host,
        AbstractModel source) => Task.CompletedTask;
}

internal sealed class ChaosPhantomRaTransitionEffect(RaTransitionTarget target) : ICyberCopyableEffect
{
    private readonly RaTransitionTarget _target = target;

    public ICyberCopyableEffect Clone() => new ChaosPhantomRaTransitionEffect(_target);

    public string GetDevourDisplayText() => string.Empty;

    public async Task OnCyberSummoned(
        PlayerChoiceContext ctx,
        CardModel host,
        AbstractModel source)
    {
        var owner = host?.Owner?.Creature;
        if (owner is null)
            return;

        if (!owner.HasPower<RaTransitionPower>())
            await ThermalVortexCommandCompat.ApplyPower<RaTransitionPower>(ctx, owner, 1, owner, host, false);

        owner.GetPower<RaTransitionPower>()?.Bind(host, _target);
    }

    public Task OnCyberUpkeep(
        PlayerChoiceContext ctx,
        CardModel host,
        AbstractModel source) => Task.CompletedTask;
}

public class WingedDragonOfRaSphereMode : XyzMonsterCard,
    IMonsterFieldEnterResolvedListener,
    IChaosPhantomCopyableEffectProvider
{
    public const int BaseMaxHp = 1;
    private int _summonedMaxHp = BaseMaxHp;

    public override string CustomPortraitPath => "winged_dragon_of_ra_sphere_mode.png".BigCardImagePath();
    public override string PortraitPath => "winged_dragon_of_ra_sphere_mode.png".CardImagePath();
    public override string BetaPortraitPath => "winged_dragon_of_ra_sphere_mode.png".CardImagePath();
    public override int MinimumMaterials => 1;
    public override int MaximumMaterials => int.MaxValue;
    public override int MonsterMaxHp => CurrentUpgradeLevel > 0
        ? Math.Max(BaseMaxHp, _summonedMaxHp)
        : BaseMaxHp;

    public WingedDragonOfRaSphereMode() : base(CardType.Skill, CardRarity.Rare, TargetType.Self)
    {
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-FUSION_MONSTER"),
            CardPreviewExplanation<XyzSummon>(),
            CardPreviewExplanation<WingedDragonOfRaPhoenix>(matchSourceUpgrade: false),
            KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    internal void CaptureMaterialHealth(IEnumerable<CardModel> materials)
    {
        if (CurrentUpgradeLevel <= 0)
            return;

        _summonedMaxHp = Math.Max(
            BaseMaxHp,
            materials?.Sum(card => MonsterFieldHealthService.PeekHealth(card).CurrentHp) ?? 0);
    }

    protected override Task OnPlay(PlayerChoiceContext ctx, CardPlay play) =>
        Task.CompletedTask;

    public async Task AfterMonsterEnteredFieldResolved(
        PlayerChoiceContext ctx,
        MonsterFieldEnterEvent enterEvent)
    {
        if (MonsterSummonEffects.IsStageReplay(enterEvent.Card))
            return;
        await ThermalVortexCommandCompat.ApplyPower<RaTransitionPower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
        Owner.Creature.GetPower<RaTransitionPower>()?.Bind(this, RaTransitionTarget.Phoenix);
    }

    public IEnumerable<ICyberCopyableEffect> CreateChaosPhantomCopyableEffects()
    {
        yield return new ChaosPhantomRaTransitionEffect(RaTransitionTarget.Phoenix);
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public abstract class GeneratedColorlessMonsterCard(int cost, CardType type, CardRarity rarity, TargetType target) :
    MonsterCard(cost, type, rarity, target)
{
    public override int MaxUpgradeLevel => 0;
}

public class WingedDragonOfRaPhoenix : GeneratedColorlessMonsterCard,
    IMonsterFieldEnterResolvedListener,
    IChaosPhantomCopyableEffectProvider
{
    public const int BaseMaxHp = 1;
    public override string CustomPortraitPath => "winged_dragon_of_ra_phoenix.png".BigCardImagePath();
    public override string PortraitPath => "winged_dragon_of_ra_phoenix.png".CardImagePath();
    public override string BetaPortraitPath => "winged_dragon_of_ra_phoenix.png".CardImagePath();
    public override int MonsterMaxHp => BaseMaxHp;

    public WingedDragonOfRaPhoenix() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self)
    {
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-MONSTER"),
            CardPreviewExplanation<WingedDragonOfRa>(matchSourceUpgrade: false),
            PowerExplanation<IntangiblePower>());
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        TcgMonsterCutinVfx.StartPreload(this);
        await ResolveMonsterSummon(play);
        await TcgMonsterCutinVfx.PlaySummonAsync(this, play);
    }

    public async Task AfterMonsterEnteredFieldResolved(
        PlayerChoiceContext ctx,
        MonsterFieldEnterEvent enterEvent)
    {
        if (!MonsterSummonEffects.IsStageReplay(enterEvent.Card))
        {
            await ThermalVortexCommandCompat.ApplyPower<RaTransitionPower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
            Owner.Creature.GetPower<RaTransitionPower>()?.Bind(this, RaTransitionTarget.Ra);
        }
        await PhoenixRevivalPower.Synchronize(ctx, Owner);
    }

    public IEnumerable<ICyberCopyableEffect> CreateChaosPhantomCopyableEffects()
    {
        yield return new ChaosPhantomRaTransitionEffect(RaTransitionTarget.Ra);
    }
}

public class WingedDragonOfRa : GeneratedColorlessMonsterCard
{
    public const int BaseMaxHp = 1;
    public override string CustomPortraitPath => "winged_dragon_of_ra.png".BigCardImagePath();
    public override string PortraitPath => "winged_dragon_of_ra.png".CardImagePath();
    public override string BetaPortraitPath => "winged_dragon_of_ra.png".CardImagePath();
    public override int MonsterMaxHp => BaseMaxHp;

    public WingedDragonOfRa() : base(0, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy)
    {
        WithFormulaDamage(
            1,
            1,
            (card, target) => ((WingedDragonOfRa)card).GetRecordedDamage(target),
            ValueProp.Unpowered);
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        TcgMonsterCutinVfx.StartPreload(this);
        await ResolveMonsterSummon(play);
        await TcgMonsterCutinVfx.PlaySummonAsync(this, play);
        await DealRecordedEnemyDamage(ctx, Owner, this, play.Target);
    }

    internal static async Task DealRecordedEnemyDamage(
        PlayerChoiceContext ctx,
        MegaCrit.Sts2.Core.Entities.Players.Player owner,
        CardModel source,
        Creature target)
    {
        if (target is not { IsEnemy: true, IsAlive: true }
            || !ReferenceEquals(target.CombatState, owner?.Creature?.CombatState))
            return;

        var damage = RaAttackDamageHistoryPatch.GetRecordedDamage(target);
        if (damage <= 0)
            return;

        await ThermalVortexCombatVfx.CardAttack(source, target, damage, 1).Unpowered().Execute(ctx);
    }

    internal int GetRecordedDamage(Creature target) =>
        RaAttackDamageHistoryPatch.GetRecordedDamage(target);
}
