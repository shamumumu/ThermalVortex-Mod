using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Powers;

public class FusionGatePower : ThermalVortexPower
{
    private int _lifeLoss = 3;
    internal int LifeLoss => _lifeLoss;

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    internal void SetLifeLoss(int amount)
    {
        _lifeLoss = Math.Max(0, amount);
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature != Owner)
            return;

        Flash();
        Vfx.DuelEnvironmentVfx.OnGate(Owner);
        await LoseHp(_lifeLoss);
        if (Owner.CurrentHp <= 0)
            return;

        var core = TryGetCore(player);
        if (core?.CanFusionGateSummon == true)
            await core.FusionGateSummon(ctx);
    }

    private async Task LoseHp(int amount)
    {
        await CreatureCmd.SetCurrentHp(Owner, Math.Max(0, Owner.CurrentHp - amount));
    }

    private static ThermalVortexCore TryGetCore(Player player)
    {
        try
        {
            return ThermalVortexCore.GetFusionCore(player);
        }
        catch
        {
            return null;
        }
    }
}
