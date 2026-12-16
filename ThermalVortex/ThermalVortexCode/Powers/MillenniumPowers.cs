using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.Extensions;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class ExodiaTorsoPower : ThermalVortexPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override string CustomPackedIconPath => "exodia_torso.png".CardImagePath();
    public override string CustomBigIconPath => "exodia_torso.png".BigCardImagePath();
}

public class ExodiaRightLegPower : ThermalVortexPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override string CustomPackedIconPath => "exodia_right_leg.png".CardImagePath();
    public override string CustomBigIconPath => "exodia_right_leg.png".BigCardImagePath();
}

public class MillenniumTemplePower : ThermalVortexPower, IMillenniumPower
{
    public int BlockPerCount { get; set; } = MillenniumTemple.BaseBlockPerCount;
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override async Task AfterSideTurnEnd(PlayerChoiceContext ctx, CombatSide combatSide, IEnumerable<Creature> creatures)
    {
        if (combatSide != Owner.Side || Owner?.Player is null || !creatures.Contains(Owner))
            return;

        var count = MillenniumSeries.CountTotal(Owner.Player);
        var block = count * Math.Max(0, BlockPerCount);
        if (block <= 0)
            return;

        Flash();
        await ThermalVortexCommandCompat.GainBlock(
            Owner, block, ValueProp.Unpowered, null, false);
    }
}

public class MillenniumPartnerPower : ThermalVortexPower, IMillenniumPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner)
            return;

        var card = MillenniumSeries.CreateRandomMainDeckMonster(player);
        if (card is null)
            return;

        Flash();
        await ThermalVortexCommandCompat.AddGeneratedCardToCombat(card, PileType.Hand, player, CardPilePosition.Top);
    }
}

public class MillenniumTreasureGolemPower : ThermalVortexPower, IMillenniumPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner)
            return;

        var golems = MonsterFieldService.GetMonsters(player).OfType<MillenniumTreasureGolem>().ToList();
        if (golems.Count == 0)
        {
            await PowerCmd.Remove(this);
            return;
        }

        var layers = golems.Sum(golem => golem.CurrentWeak);
        var enemies = Owner.CombatState?.HittableEnemies.ToList() ?? [];
        if (layers <= 0 || enemies.Count == 0)
            return;

        Flash();
        await ThermalVortexCommandCompat.ApplyPower<WeakPower>(ctx, enemies, layers, Owner, null, false);
    }
}

public class AwakenedMillenniumPrimitivePower : ThermalVortexPower, IMillenniumPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner)
            return;

        var primitives = MonsterFieldService.GetMonsters(player).OfType<AwakenedMillenniumPrimitive>().ToList();
        if (primitives.Count == 0)
        {
            await PowerCmd.Remove(this);
            return;
        }

        var layers = primitives.Sum(primitive => primitive.CurrentVulnerable);
        var enemies = Owner.CombatState?.HittableEnemies.ToList() ?? [];
        if (layers <= 0 || enemies.Count == 0)
            return;

        Flash();
        await ThermalVortexCommandCompat.ApplyPower<VulnerablePower>(ctx, enemies, layers, Owner, null, false);
    }
}

public class MillenniumSleepingTabletPower : ThermalVortexPower, IMillenniumPower, IMonsterFieldLeaveResolvedListener
{
    private List<PendingTransformation> _pending = [];
    private bool _resolving;

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    internal int RandomPieceCount => _pending.Count(IsCurrentSource);

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _pending = [.. _pending];
        _resolving = false;
    }

    internal void Bind(CardModel source)
    {
        if (source?.Owner?.PlayerCombatState is not { } state
            || MonsterSummonEffects.IsStageReplay(source)
            || !ReferenceEquals(source.Owner.Creature, Owner)
            || !MonsterFieldService.IsOnField(source))
            return;

        // A fresh entry is a new delayed effect, including a replay of the same
        // physical card. An entry during turn-start waits for the next turn.
        _pending.RemoveAll(entry => ReferenceEquals(entry.Source, source));
        _pending.Add(new PendingTransformation(source, state.TurnNumber + 1));
    }

    internal async Task TransferPendingSource(PlayerChoiceContext ctx, CardModel source, Player recipient)
    {
        if (_pending.FirstOrDefault(entry => ReferenceEquals(entry.Source, source)) is not { } pending)
            return;

        var target = recipient.Creature.GetPower<MillenniumSleepingTabletPower>()
            ?? await ThermalVortexCommandCompat.ApplyPower<MillenniumSleepingTabletPower>(
                ctx, recipient.Creature, 1, recipient.Creature, source, false);
        if (target is null || recipient.PlayerCombatState is not { } recipientState
            || !ReferenceEquals(source.Owner, recipient) || !IsCurrentSource(pending))
            return;

        if (_pending.RemoveAll(item => ReferenceEquals(item, pending)) == 0)
            return;
        target._pending.RemoveAll(entry => ReferenceEquals(entry.Source, source));
        target._pending.Add(pending with { DueTurn = recipientState.TurnNumber + 1 });
        if (_pending.Count == 0 && !_resolving)
            await PowerCmd.Remove(this);
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner || _resolving)
            return;

        _pending.RemoveAll(entry => !IsCurrentSource(entry) || !ReferenceEquals(entry.Source.Owner, player));
        var turn = player.PlayerCombatState.TurnNumber;
        var due = _pending
            .Where(entry => entry.DueTurn <= turn)
            .ToList();
        var isOperationValid = MonsterFieldService.CaptureMaterialUseValidity(player);
        _resolving = true;
        try
        {
            foreach (var entry in due)
            {
                if (!isOperationValid())
                    return;
                var sameEntry = MonsterFieldService.CaptureSharedFieldTarget(player, entry.Source);
                bool CanTransform() => isOperationValid() && sameEntry() && IsCurrentSource(entry)
                    && ReferenceEquals(entry.Source.Owner, player)
                    && _pending.Any(pending => ReferenceEquals(pending, entry));
                if (!CanTransform())
                    continue;

                Flash();
                var paid = await MonsterFieldService.TryPayMaterial(
                    ctx, entry.Source, PileType.Discard, this, MonsterFieldLeaveReason.Transformation,
                    CanTransform, isOperationValid);
                if (!paid || !isOperationValid())
                    continue;

                _pending.RemoveAll(pending => ReferenceEquals(pending, entry));
                await MillenniumSeries.AddRandomSealedPieceToHand(player, this);
            }
        }
        finally
        {
            _resolving = false;
        }

        if (_pending.Count == 0 && ReferenceEquals(Owner.GetPower<MillenniumSleepingTabletPower>(), this))
            await PowerCmd.Remove(this);
    }

    public async Task AfterMonsterLeftFieldResolved(PlayerChoiceContext ctx, MonsterFieldLeaveEvent leaveEvent)
    {
        if (!MonsterFieldService.IsOnField(leaveEvent.Card))
            _pending.RemoveAll(entry => ReferenceEquals(entry.Source, leaveEvent.Card));

        if (!_resolving && _pending.Count == 0
            && ReferenceEquals(Owner.GetPower<MillenniumSleepingTabletPower>(), this))
            await PowerCmd.Remove(this);
    }

    private static bool IsCurrentSource(PendingTransformation entry) =>
        MonsterFieldService.IsOnField(entry.Source)
        && MonsterIdentity.Matches<MillenniumSleepingTablet>(entry.Source);

    private sealed record PendingTransformation(CardModel Source, int DueTurn);
}
