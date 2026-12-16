using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class CyberDragonInfinityPower : ThermalVortexPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner)
            return;

        var devourers = GetFieldDevourers(player);
        if (devourers.Count == 0)
        {
            await PowerCmd.Remove(this);
            return;
        }

        foreach (var infinity in devourers)
        {
            if (!MonsterFieldService.IsOnField(infinity) || !ReferenceEquals(infinity.Owner, player))
                continue;
            Flash();
            var damage = CyberDevourState.GetInheritedAttackContribution(infinity);
            if (damage <= 0)
                continue;

            var target = SelectRandomEnemy();
            if (target is not null)
            {
                CyberFieldVfx.Strike(infinity, target);
                await ThermalVortexCombatVfx.EffectDamageAsync(
                    ctx,
                    target,
                    damage,
                    ValueProp.Unpowered,
                    Owner,
                    infinity);
            }
        }
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext ctx, CombatSide combatSide, IEnumerable<Creature> creatures)
    {
        if (combatSide != Owner.Side || Owner?.Player is null || !creatures.Contains(Owner))
            return;

        var player = Owner.Player;
        var valid = MonsterFieldService.CaptureMaterialUseValidity(player);
        var sources = GetFieldDevourers(player).Select(card => (Card: card,
            IsCurrent: MonsterFieldService.CaptureSharedFieldTarget(player, card))).ToArray();
        foreach (var (infinity, isCurrent) in sources)
        {
            if (!valid())
                return;
            if (!isCurrent() || !IsDevourer(infinity))
                continue;

            Flash();
            var targets = SharedMonsterField.GetMonsters(Owner.Player)
                .Where(card => !ReferenceEquals(card, infinity))
                .ToList();
            if (targets.Count == 0)
            {
                var copiedInfinityUpgraded = infinity is ChaosPhantom copiedInfinity
                    ? copiedInfinity.CopiedMonsterWasUpgraded
                    : infinity.CurrentUpgradeLevel > 0;
                if (!copiedInfinityUpgraded)
                    await MonsterFieldService.SendToExhaust(ctx, [infinity], this, MonsterFieldLeaveReason.Exhaust);

                continue;
            }

            var victim = player.RunState.Rng.CombatCardSelection.NextItem(targets);
            var currentVictim = MonsterFieldService.CaptureSharedFieldTarget(player, victim);
            bool CanPay() => valid() && isCurrent() && currentVictim() && IsDevourer(infinity);
            var contribution = CyberDevourState.CaptureDevourContribution(victim);
            var offering = CyberFieldVfx.Capture(victim);
            // Apply growth after actual departure, before the gate can reuse the
            // physical victim. Never absorb a replacement or a failed payment.
            await MonsterFieldService.TryPayMaterial(ctx, victim, PileType.Exhaust, this,
                MonsterFieldLeaveReason.Exhaust, CanPay, valid, async () =>
                {
                    if (!valid() || !isCurrent())
                        return;
                    CyberDevourState.Absorb(infinity, contribution);
                    CyberFieldVfx.Absorb(offering, infinity, isCurrent);
                    await CyberDevourState.SynchronizePersistentEffects(ctx, infinity);
                });
        }

        if (GetFieldDevourers(Owner.Player).Count == 0
            && ReferenceEquals(Owner.GetPower<CyberDragonInfinityPower>(), this))
            await PowerCmd.Remove(this);
    }

    private IReadOnlyList<CardModel> GetFieldDevourers(Player player) =>
        MonsterFieldService.GetMonsters(player)
            .Where(IsDevourer)
            .ToList();

    internal static bool IsDevourer(CardModel card) => card is CyberDragonInfinity
        || CyberDevourState.HasInheritedInfinityAbility(card)
        || card is ChaosPhantom phantom && phantom.HasCompleteCopyEffect<CyberInfinityDevourEffect>();

    private Creature SelectRandomEnemy()
    {
        var enemies = Owner?.CombatState?.HittableEnemies.Where(enemy => enemy.IsAlive).ToList();
        if (enemies is null || enemies.Count == 0)
            return null;

        return Owner.Player.RunState.Rng.CombatTargets.NextItem(enemies);
    }
}
