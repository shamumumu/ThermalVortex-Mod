using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Commands;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class ToyBoxPower : ThermalVortexPower, IMonsterFieldLeaveListener
{
    private List<bool> _sourceUpgradeOrder = [];
    private List<bool> _availableUpgradeOrder = [];

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    // The bound sources recur every turn, including versions whose current
    // turn's opportunity has already been spent. Return a detached snapshot.
    internal IReadOnlyList<bool> GeneratedTokenUpgradeStates =>
        _sourceUpgradeOrder.Distinct().OrderBy(upgraded => upgraded).ToArray();

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _sourceUpgradeOrder = [.. _sourceUpgradeOrder];
        _availableUpgradeOrder = [.. _availableUpgradeOrder];
    }

    internal void BindUpgradedToken(bool upgraded)
    {
        _sourceUpgradeOrder.Add(upgraded);
        _availableUpgradeOrder.Add(upgraded);
    }

    public override Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature == Owner)
            _availableUpgradeOrder = [.. _sourceUpgradeOrder];

        return Task.CompletedTask;
    }

    public async Task AfterMonsterLeftField(PlayerChoiceContext ctx, MonsterFieldLeaveEvent leaveEvent)
    {
        var opportunities = _availableUpgradeOrder;
        if (opportunities.Count == 0
            || !leaveEvent.WasDestroyedByBattle
            || Owner?.Player is not { } player
            || leaveEvent.Card?.Owner is not { } controller
            || !SharedMonsterField.Contains(player, controller))
        {
            return;
        }

        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(player);
        if (!isCombatValid())
            return;

        // This listener runs before the move. A cancelled removal must not
        // create a token. The current hit keeps its original target snapshot.
        var stillHere = MonsterFieldHealthService.CaptureFieldIncarnation(leaveEvent.Card);
        await MonsterSummonEffects.AfterEffect(ctx, player, this,
            () => SummonReplacement(ctx, player, opportunities, isCombatValid),
            () => !stillHere() && ReferenceEquals(Owner.GetPower<ToyBoxPower>(), this)
                && ReferenceEquals(opportunities, _availableUpgradeOrder)
                && opportunities.Count > 0 && SharedMonsterField.Contains(player, controller));
    }

    private async Task SummonReplacement(PlayerChoiceContext ctx, Player player, List<bool> opportunities,
        Func<bool> isCombatValid)
    {
        // Claim in event order. A failed token does not spend the next opportunity.
        var generateUpgradedToken = opportunities[0];
        opportunities.RemoveAt(0);
        Flash();
        ToyBoxToken token = null;
        var played = false;
        try
        {
            token = Owner.CombatState.CreateCard<ToyBoxToken>(player);
            if (!MonsterFieldService.CanPlaceOnField(token))
                return;
            using var replacementSlot = MonsterFieldService.ReservePlacement(token);
            if (generateUpgradedToken)
                ThermalVortexGeneratedCards.ApplyUpgradeLevel(token, 1);
            await ThermalVortexCommandCompat.AddGeneratedCardToCombat(token, PileType.Hand, player, CardPilePosition.Top);
            played = await EffectTargeting.PlayImmediately(ctx, player, token, isOperationValid: isCombatValid);
        }
        finally
        {
            if (!played)
            {
                if (ReferenceEquals(opportunities, _availableUpgradeOrder))
                    opportunities.Insert(0, generateUpgradedToken);
                await EffectTargeting.RemoveUncommittedTransientCard(token);
            }
        }
    }
}
