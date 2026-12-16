using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using System.Runtime.CompilerServices;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.MonsterField;

internal static class MonsterFieldHealthService
{
    private static readonly Dictionary<CardModel, MutableHealth> Health = new(new ReferenceComparer<CardModel>());
    // Copying a discarded monster can read its last field maximum without
    // changing the life with which the original monster normally returns.
    private static readonly Dictionary<CardModel, int> CopyMaxHpAdjustment = new(new ReferenceComparer<CardModel>());
    private static readonly Dictionary<CardModel, CopyMaxHpTransfer> PendingCopyMaxHpTransfers = new(new ReferenceComparer<CardModel>());
    private static readonly Dictionary<CardModel, HashSet<DarkDuelPower>> ZeroHealthProtection =
        new(new ReferenceComparer<CardModel>());

    internal static event Action Changed;

    internal static void ResetAll()
    {
        RelinquishedControlPower.ResetBindings();
        var changed = Health.Count > 0 || ZeroHealthProtection.Count > 0;
        foreach (var card in ZeroHealthProtection.Keys.ToArray())
            ForgetZeroHealthProtection(card);
        Health.Clear();
        CopyMaxHpAdjustment.Clear();
        PendingCopyMaxHpTransfers.Clear();
        if (changed)
            Changed?.Invoke();
    }

    internal static void Attach(Player player, CardPile pile)
    {
        pile.CardAdded += card =>
        {
            if (!MonsterFieldService.IsFieldMonster(card) || MonsterFieldService.IsTransferringFieldControl(card))
                return;

            ForgetCopyMaxHp(card);
            Initialize(card, true);
            MonsterFieldEventService.NotifyMonsterEnteredField(
                new MonsterFieldEnterEvent(card, PeekHealth(card)));
        };
        pile.CardRemoved += Clear;
        pile.ContentsChanged += () => Sync(player, pile.Cards.Where(MonsterFieldService.IsFieldMonster).ToList());

        Sync(player, pile.Cards.Where(MonsterFieldService.IsFieldMonster).ToList());
    }

    private static void Sync(Player player, IReadOnlyList<CardModel> fieldCards)
    {
        if (player is null)
            return;

        var fieldSet = fieldCards.ToHashSet(new ReferenceComparer<CardModel>());
        foreach (var card in fieldCards)
            Initialize(card, false);

        foreach (var card in Health.Keys.ToList())
        {
            if (TryGetOwner(card) == player && (!fieldSet.Contains(card) || !MonsterFieldService.IsOnField(card)))
            {
                RelinquishedControlPower.RecordFieldDeparture(card);
                Health.Remove(card);
                ForgetZeroHealthProtection(card);
            }
        }
    }

    internal static MonsterFieldHealth PeekHealth(CardModel card) =>
        card is not null && Health.TryGetValue(card, out var health)
            ? new MonsterFieldHealth(health.CurrentHp, health.MaxHp)
            : default;

    internal static bool HasHealth(CardModel card) => card is not null && Health.ContainsKey(card);

    internal static int GetEffectiveMaxHpForCopy(CardModel card)
    {
        if (card is null)
            return 0;
        if (MonsterFieldService.IsOnField(card) && Health.TryGetValue(card, out var health))
            return health.MaxHp;
        // Keep live card growth/upgrade values authoritative; only the field
        // portion (for example Sleeping Tablet health) needs a departure record.
        CopyMaxHpAdjustment.TryGetValue(card, out var adjustment);
        return Math.Max(1, GetInitialMaxHp(card) + adjustment);
    }

    internal static void RememberCopyMaxHp(CardModel card)
    {
        if (card is not null && MonsterFieldService.IsOnField(card))
        {
            var health = PeekHealth(card);
            var transferredGrowth = PendingCopyMaxHpTransfers.TryGetValue(card, out var transfer)
                && Health.TryGetValue(card, out var currentHealth)
                && ReferenceEquals(transfer.Health, currentHealth)
                    ? transfer.MaxHpBonus : 0;
            // The original entry still physically includes the growth while a
            // transformation has already moved its ledger to the successor.
            // Do not mistake that moved growth for an unrelated field bonus.
            CopyMaxHpAdjustment[card] = health.MaxHp - GetInitialMaxHp(card) - transferredGrowth;
        }
    }

    internal static IDisposable TrackTransferredGrowthForCopy(CardModel card, int maxHpBonus)
    {
        if (card is null || maxHpBonus <= 0 || RelinquishedControlPower.HasSharedHealth(card)
            || !Health.TryGetValue(card, out var health))
            return new CopyMaxHpTransfer(null, null, 0, null);

        PendingCopyMaxHpTransfers.TryGetValue(card, out var previous);
        var transfer = new CopyMaxHpTransfer(card, health, maxHpBonus, previous);
        PendingCopyMaxHpTransfers[card] = transfer;
        return transfer;
    }

    private sealed class CopyMaxHpTransfer(
        CardModel card, MutableHealth health, int maxHpBonus, CopyMaxHpTransfer previous) : IDisposable
    {
        internal MutableHealth Health { get; } = health;
        internal int MaxHpBonus { get; } = maxHpBonus;

        public void Dispose()
        {
            if (card is null || !PendingCopyMaxHpTransfers.TryGetValue(card, out var current)
                || !ReferenceEquals(current, this))
                return;
            if (previous is null)
                PendingCopyMaxHpTransfers.Remove(card);
            else
                PendingCopyMaxHpTransfers[card] = previous;
        }
    }

    internal static void ForgetCopyMaxHp(CardModel card)
    {
        if (card is not null)
            CopyMaxHpAdjustment.Remove(card);
    }

    internal static int GetInitialMaxHp(CardModel card)
    {
        var baseMaxHp = card switch
        {
            XyzMonsterCard xyzMonster => Math.Max(1, xyzMonster.MonsterMaxHp),
            MonsterCard monster => Math.Max(1, monster.MonsterMaxHp),
            _ => 0
        };

        return baseMaxHp <= 0 ? 0 : baseMaxHp + CyberDevourState.GetMaxHpBonus(card);
    }

    internal static void Clear(CardModel card)
    {
        if (card is null)
            return;

        RelinquishedControlPower.RecordFieldDeparture(card);
        var changed = Health.Remove(card);
        changed |= ForgetZeroHealthProtection(card);
        if (changed)
            Changed?.Invoke();
    }

    internal static void Clear(IEnumerable<CardModel> cards)
    {
        var changed = false;
        foreach (var card in cards.ToList())
        {
            RelinquishedControlPower.RecordFieldDeparture(card);
            changed |= Health.Remove(card);
            changed |= ForgetZeroHealthProtection(card);
        }

        if (changed)
            Changed?.Invoke();
    }

    private static bool ForgetZeroHealthProtection(CardModel card)
    {
        if (card is null || !ZeroHealthProtection.Remove(card, out var providers))
            return false;

        foreach (var provider in providers)
            provider.ForgetMonster(card);
        return true;
    }

    private static void UpdateZeroHealthProtection(CardModel card, int previousHp, int currentHp)
    {
        if (currentHp > 0 || !MonsterFieldService.IsOnField(card))
        {
            ForgetZeroHealthProtection(card);
            return;
        }

        if (previousHp <= 0)
            return;

        var providers = SharedMonsterField.GetMembers(TryGetOwner(card))
            .Where(member => member.Creature?.IsAlive == true)
            .Select(member => member.Creature.GetPower<DarkDuelPower>())
            .Where(power => power?.TryProtectMonster(card) == true)
            .ToHashSet(new ReferenceComparer<DarkDuelPower>());
        if (providers.Count > 0)
            ZeroHealthProtection[card] = providers;
    }

    internal static bool IsZeroHealthProtected(CardModel card) =>
        card is not null && ZeroHealthProtection.ContainsKey(card);

    internal static Task ExpireZeroHealthProtection(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> protectedCards,
        DarkDuelPower source)
    {
        var expired = protectedCards.Where(card => RemoveProtectionProvider(card, source)).ToArray();
        return ResolveExpiredProtection(ctx, expired, source);
    }

    // A transfer can leave an existing protection in the same shared group.
    // It cannot grant a fresh expiry to a monster that was already at zero.
    internal static Task ReconcileZeroHealthProtection(PlayerChoiceContext ctx, CardModel card)
    {
        if (!ZeroHealthProtection.TryGetValue(card, out var providers))
            return Task.CompletedTask;

        foreach (var source in providers.Where(power => !power.ProtectsCurrentBoard(card)).ToArray())
            if (RemoveProtectionProvider(card, source))
                return ResolveExpiredProtection(ctx, [card], source);
        return Task.CompletedTask;
    }

    internal static async Task ExpireDeadPlayerProtections(PlayerChoiceContext ctx, Player player)
    {
        var providers = ZeroHealthProtection.Values.SelectMany(sources => sources)
            .Where(source => ReferenceEquals(source.Owner, player.Creature))
            .Distinct(new ReferenceComparer<DarkDuelPower>()).ToArray();
        foreach (var provider in providers)
            await provider.ExpireAllProtection(ctx);
    }

    private static bool RemoveProtectionProvider(CardModel card, DarkDuelPower source)
    {
        if (!ZeroHealthProtection.TryGetValue(card, out var providers) || !providers.Remove(source))
            return false;

        source.ForgetMonster(card);
        return providers.Count == 0 && ZeroHealthProtection.Remove(card);
    }

    private static async Task ResolveExpiredProtection(
        PlayerChoiceContext ctx,
        IReadOnlyList<CardModel> cards,
        DarkDuelPower source)
    {
        if (cards.Count == 0 || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false })
            return;

        var expired = CaptureFieldHealth(cards).Where(IsDestroyedFieldHealth).ToList();
        foreach (var target in expired)
        {
            if (IsDestroyedFieldHealth(target))
                await RelinquishedControlPower.ResolveSharedDeath(target.Card, fieldDeathIsQueued: true);
        }

        await SendDestroyedToDiscard(ctx, expired, source, MonsterFieldLeaveReason.BattleDestroyed);
        Changed?.Invoke();
    }

    internal static void Heal(CardModel card, int amount)
    {
        if (card is null || amount <= 0 || !MonsterFieldService.IsOnField(card))
            return;

        Initialize(card, false);
        if (!Health.TryGetValue(card, out var health))
            return;

        SetHealth(card, Math.Clamp(health.CurrentHp + amount, 0, health.MaxHp), health.MaxHp);
    }

    internal static void IncreaseHealth(CardModel card, int amount)
    {
        if (card is null || amount <= 0 || !MonsterFieldService.IsOnField(card))
            return;

        Initialize(card, false);
        if (!Health.TryGetValue(card, out var health))
            return;

        var currentHp = health.CurrentHp + amount;
        var maxHp = health.MaxHp + amount;
        SetHealth(card, currentHp, maxHp);
    }

    internal static async Task SetCurrentHp(CardModel card, int currentHp)
    {
        if (card is null)
            return;

        Initialize(card, false);
        if (!Health.TryGetValue(card, out var health))
            return;

        SetHealth(card, Math.Clamp(currentHp, 0, health.MaxHp), health.MaxHp);
        await RelinquishedControlPower.ResolveSharedDeath(card);
    }

    internal static async Task DestroyRightmost(
        PlayerChoiceContext ctx,
        Player player,
        int count,
        AbstractModel source,
        MonsterFieldLeaveReason reason = MonsterFieldLeaveReason.BattleDestroyed)
    {
        if (player is null || count <= 0)
            return;

        var targets = MonsterFieldService.GetMonsters(player)
            .Reverse()
            .Take(count)
            .ToList();
        await DestroyMonsters(ctx, targets, source, reason);
    }

    internal static async Task DestroyMonsters(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> cards,
        AbstractModel source,
        MonsterFieldLeaveReason reason = MonsterFieldLeaveReason.BattleDestroyed)
    {
        var targets = CaptureFieldHealth(cards ?? []);
        if (targets.Count == 0)
            return;

        await using var boardChange = MonsterSummonEffects.BeginBoardChange(targets[0].Card.Owner?.Creature.CombatState, ctx);
        foreach (var target in targets)
            ForgetZeroHealthProtection(target.Card);

        // Forced destruction also belongs to a particular field incarnation.
        // A previous target's callbacks may recover and resummon a later card.
        var byCard = targets.ToDictionary(target => target.Card, new ReferenceComparer<CardModel>());
        await MonsterFieldService.SendToDiscardIf(ctx, byCard.Keys, source, reason,
            card => byCard.TryGetValue(card, out var target) && IsCurrentFieldHealth(target));
    }

    internal static Task EnforceCapacity(
        PlayerChoiceContext ctx,
        Player player,
        AbstractModel source,
        MonsterFieldLeaveReason reason = MonsterFieldLeaveReason.BattleDestroyed)
    {
        if (player is null)
            return Task.CompletedTask;

        // A nested capacity loss (e.g. Electrode playing Sinking Land) can
        // precede the native result-pile move of its summoner.
        MonsterSummonEffects.TrackCapacityChange(player, source, reason);
        return EnforceCommittedCapacity(ctx, player, source, reason);
    }

    internal static async Task EnforceCommittedCapacity(
        PlayerChoiceContext ctx, Player player, AbstractModel source, MonsterFieldLeaveReason reason)
    {
        var monsters = SharedMonsterField.GetMonsters(player);
        var overflow = monsters.Count - MonsterFieldService.GetDisplayCapacity(player);
        if (overflow > 0)
            await DestroyMonsters(ctx, monsters.Reverse().Take(overflow), source, reason);
    }

    internal static async Task<int> AbsorbAttackDamage(
        PlayerChoiceContext ctx,
        Player player,
        decimal incomingDamage,
        AbstractModel source)
    {
        var remaining = Math.Max(0, (int)Math.Ceiling(incomingDamage));
        if (remaining <= 0 || player is null)
            return default;

        var originalDamage = remaining;
        var totalAbsorbed = 0;
        var destroyed = new List<FieldHealthTarget>();
        var monsters = CaptureFieldHealth(SharedMonsterField.GetMonsters(player)
            .Reverse()
            .Where(MonsterFieldService.CanBeAttackTarget));
        await using var boardChange = MonsterSummonEffects.BeginHit(player.Creature.CombatState, ctx);
        var preserveAtOne = SharedMonsterField.GetMembers(player).Any(member =>
            member.Creature is { IsAlive: true } creature && creature.HasPower<SharedFatePower>());
        DuelThreadOrigin? previousHit = null;
        for (var index = 0; index < monsters.Count; index++)
        {
            if (remaining <= 0)
                break;

            var target = monsters[index];
            var health = target.Health;
            if (!IsCurrentFieldHealth(target) || health.CurrentHp <= 0)
                continue;

            var hasFallback = preserveAtOne && monsters
                .Skip(index + 1)
                .Any(candidate => IsCurrentFieldHealth(candidate) && candidate.Health.CurrentHp > 0);
            var availableHp = hasFallback ? Math.Max(0, health.CurrentHp - 1) : health.CurrentHp;
            if (availableHp <= 0)
                continue;

            var hit = preserveAtOne ? DuelFieldMotionVfx.Capture(target.Card) : null;
            var absorbed = await ApplyHealthLoss(target, Math.Min(remaining, availableHp), source);
            if (absorbed > 0 && totalAbsorbed == 0 && source is MonsterModel)
                DuelCombatRayVfx.Redirect(player.Creature, target.Card);
            if (absorbed > 0 && hit is { } actual)
            {
                if (previousHit is { } previous)
                    DuelFieldThreads.SharedLife(previous, actual);
                previousHit = actual;
            }
            remaining -= absorbed;
            totalAbsorbed += absorbed;

            if (IsDestroyedFieldHealth(target))
                destroyed.Add(target);
        }

        await SendDestroyedToDiscard(ctx, destroyed, source, MonsterFieldLeaveReason.BattleDestroyed);

        if (totalAbsorbed > 0)
            MainFile.Logger.Info($"MonsterFieldGuard absorbed={totalAbsorbed} incoming={originalDamage} remaining={remaining} destroyed={destroyed.Count}");

        Changed?.Invoke();
        return remaining;
    }

    private static async Task<int> ApplyHealthLoss(
        FieldHealthTarget target,
        int amount,
        AbstractModel source)
    {
        if (amount <= 0 || !IsCurrentFieldHealth(target))
            return 0;

        var (card, health) = target;
        var hpBefore = health.CurrentHp;
        health.CurrentHp = Math.Max(0, health.CurrentHp - amount);
        var actualAmount = hpBefore - health.CurrentHp;
        if (actualAmount <= 0)
            return 0;

        UpdateZeroHealthProtection(card, hpBefore, health.CurrentHp);
        var mirroredEnemy = RelinquishedControlPower.SynchronizeFromMonster(card, health.CurrentHp, health.MaxHp);

        MonsterFieldEventService.NotifyMonsterImpacted(
            new MonsterFieldImpactEvent(
                card,
                actualAmount,
                hpBefore,
                health.CurrentHp,
                health.CurrentHp <= 0 && !IsZeroHealthProtected(card),
                source));

        if (mirroredEnemy is not null)
            await ThermalVortexCombatVfx.PlaySharedHealthImpactAsync(mirroredEnemy);
        if (IsCurrentFieldHealth(target))
            await RelinquishedControlPower.ResolveSharedDeath(card, fieldDeathIsQueued: true);
        return actualAmount;
    }

    internal static async Task DamageMonsters(
        PlayerChoiceContext ctx,
        IEnumerable<CardModel> cards,
        int damage,
        AbstractModel source,
        MonsterFieldLeaveReason reason)
    {
        if (damage <= 0 || cards is null)
            return;

        var targets = CaptureFieldHealth(cards);
        if (targets.Count == 0)
            return;
        await using var boardChange = MonsterSummonEffects.BeginBoardChange(targets[0].Card.Owner?.Creature.CombatState, ctx);
        var destroyed = new List<FieldHealthTarget>();
        foreach (var target in targets)
        {
            if (await ApplyHealthLoss(target, damage, source) > 0 && IsDestroyedFieldHealth(target))
                destroyed.Add(target);
        }

        await SendDestroyedToDiscard(ctx, destroyed, source, reason);

        Changed?.Invoke();
    }

    private static List<FieldHealthTarget> CaptureFieldHealth(IEnumerable<CardModel> cards)
    {
        var result = new List<FieldHealthTarget>();
        foreach (var card in cards.Distinct(new ReferenceComparer<CardModel>()))
        {
            if (!MonsterFieldService.IsOnField(card))
                continue;
            Initialize(card, false);
            if (Health.TryGetValue(card, out var health))
                result.Add(new FieldHealthTarget(card, health));
        }
        return result;
    }

    private static bool IsCurrentFieldHealth(FieldHealthTarget target) =>
        MonsterFieldService.IsOnField(target.Card)
        && Health.TryGetValue(target.Card, out var current)
        && ReferenceEquals(current, target.Health);

    internal static Func<bool> CaptureFieldIncarnation(CardModel card)
    {
        if (!MonsterFieldService.IsOnField(card) || !Health.TryGetValue(card, out var health))
            return static () => false;

        var target = new FieldHealthTarget(card, health);
        return () => IsCurrentFieldHealth(target);
    }

    private static bool IsDestroyedFieldHealth(FieldHealthTarget target) =>
        IsCurrentFieldHealth(target)
        && target.Health.CurrentHp <= 0
        && !IsZeroHealthProtected(target.Card);

    private static Task SendDestroyedToDiscard(
        PlayerChoiceContext ctx,
        IReadOnlyList<FieldHealthTarget> targets,
        AbstractModel source,
        MonsterFieldLeaveReason reason,
        Action<CardModel> onDeparted = null)
    {
        var byCard = targets.ToDictionary(target => target.Card, new ReferenceComparer<CardModel>());
        return MonsterFieldService.SendToDiscardIf(ctx, byCard.Keys, source, reason,
            card => byCard.TryGetValue(card, out var target) && IsDestroyedFieldHealth(target),
            onDeparted);
    }

    private sealed record FieldHealthTarget(CardModel Card, MutableHealth Health);

    internal static void SetHealth(CardModel card, int currentHp, int maxHp)
    {
        if (card is null)
            return;

        var maximum = Math.Max(RelinquishedControlPower.HasSharedHealth(card) ? 0 : 1, maxHp);
        CommitHealth(card, Math.Clamp(currentHp, 0, maximum), maximum);
        RelinquishedControlPower.SynchronizeFromMonster(card, Math.Clamp(currentHp, 0, maximum), maximum);
    }

    internal static async Task SetHealthAsync(CardModel card, int currentHp, int maxHp)
    {
        SetHealth(card, currentHp, maxHp);
        await RelinquishedControlPower.ResolveSharedDeath(card);
    }

    // Enemy HP events already represent the original change. Write only the
    // shared monster display here; never feed it back as another damage action.
    internal static void SetSharedHealth(CardModel card, int currentHp, int maxHp, AbstractModel source)
    {
        if (card is null)
            return;
        var maximum = Math.Max(0, maxHp);
        var current = Math.Clamp(currentHp, 0, maximum);
        var hpBefore = Health.TryGetValue(card, out var previous) ? previous.CurrentHp : current;
        CommitHealth(card, current, maximum);
        if (current < hpBefore)
            MonsterFieldEventService.NotifyMonsterImpacted(new MonsterFieldImpactEvent(
                card, hpBefore - current, hpBefore, current,
                current <= 0 && !IsZeroHealthProtected(card), source));
    }

    private static void CommitHealth(CardModel card, int currentHp, int maxHp)
    {
        var previousHp = Health.TryGetValue(card, out var previous) ? previous.CurrentHp : currentHp;
        // Keep the instance stable across awaited death-prevention callbacks;
        // the damage loop must observe a native revival of the shared pool.
        if (Health.TryGetValue(card, out var health))
        {
            if (health.CurrentHp == currentHp && health.MaxHp == maxHp)
                return;
            health.CurrentHp = currentHp;
            health.MaxHp = maxHp;
        }
        else
            Health[card] = new MutableHealth(currentHp, maxHp);
        UpdateZeroHealthProtection(card, previousHp, currentHp);
        Changed?.Invoke();
    }

    private static void Initialize(CardModel card, bool reset)
    {
        if (!MonsterFieldService.IsFieldMonster(card))
            return;

        if (!reset && Health.ContainsKey(card))
            return;

        if (RelinquishedControlPower.SynchronizeBoundMonster(card))
            return;

        var maxHp = GetInitialMaxHp(card);
        if (maxHp <= 0)
            return;

        Health[card] = new MutableHealth(maxHp, maxHp);
        Changed?.Invoke();
    }

    private static Player TryGetOwner(CardModel card)
    {
        try
        {
            return card?.Owner;
        }
        catch
        {
            return null;
        }
    }

    private sealed class MutableHealth(int currentHp, int maxHp)
    {
        internal int CurrentHp { get; set; } = currentHp;
        internal int MaxHp { get; set; } = maxHp;
    }

}


public readonly record struct MonsterFieldHealth(int CurrentHp, int MaxHp)
{
    public bool IsValid => MaxHp > 0;
}

internal sealed class ReferenceComparer<T> : IEqualityComparer<T>
    where T : class
{
    public bool Equals(T x, T y) => ReferenceEquals(x, y);

    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
}
