using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class InfiniteImpermanencePower : ThermalVortexPower
{
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override Task AfterApplied(Creature target, CardModel source)
    {
        InfiniteImpermanenceVfx.Seal(target, this);
        return Task.CompletedTask;
    }

    public void TriggerNegation()
    {
        InfiniteImpermanenceVfx.Break(this);
        Flash();
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext ctx, CombatSide combatSide, IEnumerable<Creature> creatures)
    {
        if (combatSide == Owner.Side)
            await PowerCmd.Remove(this);
    }
}
