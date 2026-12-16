using MegaCrit.Sts2.Core.Models;

namespace ThermalVortex.ThermalVortexCode.Cards;

public partial class ChaosPhantom
{
    internal bool TransformCopiedLarva()
    {
        if (!HasActiveCompleteCopy || CopiedMonsterForIdentity is not CyberLarva larva
            || ModelDb.Card<CyberDragon>()?.ToMutable() is not CyberDragon form)
            return false;

        // Only replace the borrowed layer. CopyAttributes captures an independent
        // snapshot, preserving the physical host, its growth and pre-copy keywords.
        form.Owner = Owner;
        ThermalVortexGeneratedCards.MatchUpgrade(form, larva);
        try
        {
            CyberDevourState.CopyForCombatClone(larva, form);
            CopyAttributes(form);
            _copyEnteredField = true;
            return true;
        }
        finally
        {
            CyberDevourState.ReleaseCombatState(form);
        }
    }
}
