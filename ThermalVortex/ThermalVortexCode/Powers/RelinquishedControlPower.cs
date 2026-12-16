using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Commands;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class RelinquishedControlPower : ThermalVortexPower
{
    private static readonly Dictionary<CardModel, RelinquishedControlPower> Bindings =
        new(new ReferenceComparer<CardModel>());
    private CardModel _relinquished;
    private CardModel _departedHost;
    private Func<bool> _isCurrentHost;
    private Func<bool> _queuedFieldDeath;
    private Creature _subscribedOwner;
    private int _synchronizing;
    private bool _resolvingDeath;
    private bool _nativeDeathInProgress;
    private bool _deathConfirmed;

    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Single;

    internal bool IsControlActive => !_deathConfirmed && _isCurrentHost?.Invoke() == true;

    private bool HasSharedZeroHealthProtection => IsControlActive
        && MonsterFieldHealthService.IsZeroHealthProtected(_relinquished);

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _relinquished = null;
        _departedHost = null;
        _isCurrentHost = null;
        _queuedFieldDeath = null;
        _subscribedOwner = null;
        _synchronizing = 0;
        _resolvingDeath = false;
        _nativeDeathInProgress = false;
        _deathConfirmed = false;
    }

    internal static async Task<bool> TryBind(PlayerChoiceContext ctx, CardModel host, Creature target, int turns)
    {
        var isCurrentHost = MonsterFieldHealthService.CaptureFieldIncarnation(host);
        var applier = host?.Owner?.Creature;
        var combat = applier?.CombatState;
        bool IsValid() => isCurrentHost()
            && combat is not null
            && applier.IsAlive
            && ReferenceEquals(applier.CombatState, combat)
            && ReferenceEquals(target?.CombatState, combat)
            && target?.IsHittable == true
            && CombatManager.Instance?.IsOverOrEnding != true
            && Relinquished.IsMinion(target);
        if (turns <= 0 || !IsValid())
            return false;

        if (Bindings.TryGetValue(host, out var previous) && !ReferenceEquals(previous.Owner, target))
        {
            await ReleaseForCopyReset(host);
            if (!IsValid())
                return false;
        }

        var existing = target.GetPower<RelinquishedControlPower>();
        var previousHost = existing?._relinquished;
        var previousAmount = existing?.Amount ?? 0;
        var power = await ThermalVortexCommandCompat.ApplyPower<RelinquishedControlPower>(
            ctx, target, turns, applier, host, false);
        if (power is null || !ReferenceEquals(target.GetPower<RelinquishedControlPower>(), power)
            || !ReferenceEquals(power._relinquished, previousHost))
            return false;

        var duration = Math.Min(turns, power.Amount - previousAmount);
        if (duration <= 0)
            return false;
        if (!IsValid())
        {
            if (ReferenceEquals(power, existing))
                power.SetAmount(previousAmount, true);
            else
                await PowerCmd.Remove(power);
            return false;
        }

        // Native reapplication adds to the old amount. Only the new
        // application belongs to the new controller's duration.
        power.Bind(host, isCurrentHost, duration);
        return power.IsControlActive && ReferenceEquals(power._relinquished, host);
    }

    private void Bind(CardModel host, Func<bool> isCurrentHost, int duration)
    {
        Detach();
        _relinquished = host;
        _isCurrentHost = isCurrentHost;
        _deathConfirmed = false;
        _nativeDeathInProgress = false;
        Bindings[host] = this;
        _subscribedOwner = Owner;
        _subscribedOwner.CurrentHpChanged += OnEnemyHealthChanged;
        _subscribedOwner.MaxHpChanged += OnEnemyHealthChanged;
        _subscribedOwner.Died += OnEnemyDied;
        SetAmount(duration, true);
        SynchronizeFromEnemy();
    }

    internal static RelinquishedControlPower GetBinding(CardModel card) =>
        card is not null && Bindings.TryGetValue(card, out var power) ? power : null;

    internal static bool HasSharedHealth(CardModel card) => GetBinding(card)?.IsControlActive == true;

    internal static void ResetBindings()
    {
        foreach (var power in Bindings.Values.Distinct().ToList())
            power.Detach();
        Bindings.Clear();
    }

    internal static void DetachForCopyReset(CardModel card)
    {
        if (card is not null && Bindings.TryGetValue(card, out var power))
            power.Detach();
    }

    internal static void RecordFieldDeparture(CardModel card)
    {
        if (card is null || !Bindings.TryGetValue(card, out var power))
            return;

        power.Detach();
        power._departedHost = card;
    }

    internal static async Task ReleaseForCopyReset(CardModel card)
    {
        if (card is null || !Bindings.TryGetValue(card, out var power))
            return;

        // Release ownership before awaiting removal: even a removal-negating
        // effect must not let an old copy keep mutating the replacement body.
        power.Detach();
        await PowerCmd.Remove(power);
    }

    internal static bool SynchronizeBoundMonster(CardModel card)
    {
        if (card is null || !Bindings.TryGetValue(card, out var power) || !power.IsControlActive)
            return false;
        power.SynchronizeFromEnemy();
        return true;
    }

    internal static Creature SynchronizeFromMonster(CardModel card, int currentHp, int maxHp)
    {
        if (card is null || !Bindings.TryGetValue(card, out var power)
            || !power.IsControlActive || power._synchronizing > 0)
            return null;

        var enemy = power.Owner;
        var hpBefore = enemy.CurrentHp;
        power._synchronizing++;
        try
        {
            // This is the other display of one life pool, not another damage or
            // healing command. Native HP events refresh its UI without a second
            // block, damage modifier, or healing-trigger resolution.
            enemy.SetMaxHpInternal(Math.Max(0, maxHp));
            enemy.SetCurrentHpInternal(Math.Clamp(currentHp, 0, enemy.MaxHp));
        }
        finally
        {
            power._synchronizing--;
        }
        power.SynchronizeFromEnemy();
        return enemy.CurrentHp < hpBefore ? enemy : null;
    }

    internal static Task ResolveSharedDeath(CardModel card, bool fieldDeathIsQueued = false) =>
        card is not null && Bindings.TryGetValue(card, out var power)
            ? power.ResolveSharedDeath(fieldDeathIsQueued)
            : Task.CompletedTask;

    private async Task ResolveSharedDeath(bool fieldDeathIsQueued = false)
    {
        if (!IsControlActive || Owner?.CurrentHp > 0 || Owner?.CombatState is null
            || HasSharedZeroHealthProtection || _resolvingDeath || _nativeDeathInProgress)
            return;

        _resolvingDeath = true;
        if (fieldDeathIsQueued)
            _queuedFieldDeath = _isCurrentHost;
        try
        {
            await CreatureCmd.Kill(Owner, false);
        }
        finally
        {
            _queuedFieldDeath = null;
            _resolvingDeath = false;
            _nativeDeathInProgress = false;
        }
        if (IsControlActive)
            SynchronizeFromEnemy();
    }

    private void OnEnemyHealthChanged(int oldValue, int newValue)
    {
        if (_synchronizing > 0)
            return;
        // Native HP-loss callbacks precede BeforeDeath. A power removed by
        // another callback in that interval must not start a second Kill.
        _nativeDeathInProgress = Owner?.CurrentHp <= 0;
        SynchronizeFromEnemy();
    }

    private void OnEnemyDied(Creature creature)
    {
        if (ReferenceEquals(creature, Owner))
            _deathConfirmed = true;
    }

    private void SynchronizeFromEnemy()
    {
        if (!IsControlActive || Owner is null || _synchronizing > 0)
            return;

        _synchronizing++;
        try
        {
            MonsterFieldHealthService.SetSharedHealth(
                _relinquished, Math.Clamp(Owner.CurrentHp, 0, Owner.MaxHp), Owner.MaxHp, this);
        }
        finally
        {
            _synchronizing--;
        }
    }

    private void Detach()
    {
        if (_subscribedOwner is not null)
        {
            _subscribedOwner.CurrentHpChanged -= OnEnemyHealthChanged;
            _subscribedOwner.MaxHpChanged -= OnEnemyHealthChanged;
            _subscribedOwner.Died -= OnEnemyDied;
            _subscribedOwner = null;
        }
        if (_relinquished is not null && Bindings.TryGetValue(_relinquished, out var bound)
            && ReferenceEquals(bound, this))
            Bindings.Remove(_relinquished);
        _relinquished = null;
        _departedHost = null;
        _isCurrentHost = null;
    }

    public override Task BeforeDeath(Creature creature)
    {
        if (ReferenceEquals(creature, Owner))
            _nativeDeathInProgress = true;
        return Task.CompletedTask;
    }

    public override bool ShouldDie(Creature creature) =>
        !ReferenceEquals(creature, Owner) || !HasSharedZeroHealthProtection;

    public override bool ShouldStopCombatFromEnding() =>
        HasSharedZeroHealthProtection && Owner?.CurrentHp <= 0;

    public override async Task AfterRemoved(Creature oldOwner)
    {
        var shouldSettleDeath = !_deathConfirmed && !_nativeDeathInProgress && !_resolvingDeath
            && oldOwner?.CurrentHp <= 0 && oldOwner.CombatState?.ContainsCreature(oldOwner) == true;
        Detach();
        if (shouldSettleDeath)
            await CreatureCmd.Kill(oldOwner, false);
    }

    internal Task SkipControlledMove(MonsterModel monster)
    {
        Flash();
        InfiniteImpermanenceMonsterMovePatch.AdvanceSkippedMove(monster);

        return Task.CompletedTask;
    }

    public override async Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel source)
    {
        if (!ReferenceEquals(card, _departedHost) || oldPileType != MonsterFieldPile.FieldPileType)
            return;

        _departedHost = null;
        Flash();
        await PowerCmd.Remove(this);
    }

    public override async Task AfterDeath(
        PlayerChoiceContext ctx,
        Creature creature,
        CardModel cardSource,
        bool wasRemovalPrevented,
        float deathAnimLength)
    {
        if (!ReferenceEquals(creature, Owner))
            return;

        if (wasRemovalPrevented)
        {
            _nativeDeathInProgress = false;
            SynchronizeFromEnemy();
            return;
        }

        _deathConfirmed = true;
        var relinquished = _relinquished;
        var isCurrentHost = _isCurrentHost;
        var fieldDeathIsQueued = ReferenceEquals(isCurrentHost, _queuedFieldDeath);
        Detach();
        // When damage originated on the field, its caller owns the field
        // departure and its reason. The enemy's mirror death must not replace it.
        if (fieldDeathIsQueued || isCurrentHost?.Invoke() != true)
            return;

        Flash();
        await MonsterFieldHealthService.DestroyMonsters(
            ctx,
            [relinquished],
            this,
            MonsterFieldLeaveReason.BattleDestroyed);
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext ctx, CombatSide combatSide, IEnumerable<Creature> creatures)
    {
        if (!IsControlActive)
        {
            await PowerCmd.Remove(this);
            return;
        }

        if (Owner?.IsAlive != true && !HasSharedZeroHealthProtection)
        {
            // This turn hook is a completed-command boundary; a direct native
            // HP setter that did not call Kill must not leave a stale guard.
            _nativeDeathInProgress = false;
            await ResolveSharedDeath();
            if (!IsControlActive)
                return;
        }

        if (combatSide != Owner.Side)
            return;

        if (Amount <= 1)
        {
            var relinquished = _relinquished;
            if (relinquished is not null && MonsterFieldService.IsOnField(relinquished))
            {
                Flash();
                await MonsterFieldHealthService.DestroyMonsters(
                    ctx,
                    [relinquished],
                    this,
                    MonsterFieldLeaveReason.BattleDestroyed);
            }

            if (IsControlActive)
                await PowerCmd.Remove(this);
        }
        else
            await ThermalVortexCommandCompat.ModifyPowerAmount(ctx, this, -1, Applier, null, false);
    }
}
