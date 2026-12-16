using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;

namespace ThermalVortex.ThermalVortexCode.Relics;

public class LayeredCoil : ThermalVortexRelic, IMonsterSummonRelic
{
    private PlayerCombatState _lastCombat;
    private int _lastTurn;
    internal bool IsCharged => _lastCombat is null || !ReferenceEquals(_lastCombat, Owner?.PlayerCombatState)
        || _lastTurn != _lastCombat.TurnNumber;

    protected override string RelicIconFileName => "layered_coil.png";
    protected override string RelicIconOutlineFileName => "layered_coil_outline.png";
    public override RelicRarity Rarity => RelicRarity.Uncommon;

    public override Task AfterCombatEnd(CombatRoom room)
    {
        _lastCombat = null;
        return Task.CompletedTask;
    }

    async Task IMonsterSummonRelic.AfterMonsterSummoned(PlayerChoiceContext ctx, CardModel card)
    {
        if (!IsCharged || Owner.PlayerCombatState is not { } combat)
            return;
        _lastCombat = combat;
        _lastTurn = combat.TurnNumber;
        Flash();
        DuelRelicVisuals.Pulse(this);
        await CardPileCmd.Draw(ctx, 1, Owner, false);
    }
}
