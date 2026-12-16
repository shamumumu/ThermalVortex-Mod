using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardChangedPiles))]
internal static class MonsterFieldEntryPatch
{
    // Native pile-change listeners can move, then re-summon this very entity.
    // Bind the callback to the committed entry before any of them can yield.
    private static void Prefix(CardModel __2, out MonsterSummonEffects.SummonRecord __state) =>
        __state = MonsterSummonEffects.ClaimEntry(__2);

    private static void Postfix(CardModel __2, PileType __3, AbstractModel __4,
        MonsterSummonEffects.SummonRecord __state, ref Task __result)
    {
        __result = ResolveAfterNativeHooks(__result, __2, __3, __4, __state);
    }

    private static async Task ResolveAfterNativeHooks(Task original, CardModel card, PileType oldPile,
        AbstractModel source, MonsterSummonEffects.SummonRecord receipt)
    {
        await original;
        if (card?.IsMutable != true)
            return;
        MonsterFieldUpgradeLockService.CompleteAwaitingPileChange(card, oldPile);
        MacroCosmosPower.Reconcile(card);
        if (card.Owner?.PlayerCombatState is not null)
        {
            card.InvokeEnergyCostChanged();
            foreach (var member in SharedMonsterField.GetMembers(card.Owner))
                CyberDragon.RefreshSpecialSummonCosts(member);
        }

        await ExodiaTorso.TryResolveVictoryForCurrentPile(card);
        if (receipt is not null)
        {
            await MillenniumResolution.ResolveFieldEntry(
                new MonsterFieldEnterEvent(card, MonsterFieldHealthService.PeekHealth(card)), source, oldPile, receipt);
        }

        await ThermalVortexCore.SettleGiftExtraDeckPileChange(card, oldPile, source);
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCardPlayed))]
internal static class MonsterFieldPlayPatch
{
    private static void Prefix(CardPlay __1)
    {
        if (__1?.ResultPile == MonsterFieldPile.FieldPileType)
        {
            MonsterFieldUpgradeLockService.BeginAwaitingFieldEntry(__1.Card);
            if (__1.IsFirstInSeries)
            {
                MonsterFieldService.ReservePlacement(__1.Card);
                MonsterSummonEffects.CapturePlay(__1);
            }
        }

        if (__1?.Card is CyberDragon cyberDragon)
            cyberDragon.RefreshSpecialSummonCost();
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardGeneratedForCombat))]
internal static class MonsterFieldGeneratedPatch
{
    private static void Prefix(CardModel __1) => CyberSeries.RecordGenerated(__1, __1?.Owner);
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldPlay))]
internal static class MonsterFieldShouldPlayPatch
{
    private static void Postfix(CardModel __1, ref AbstractModel __2, AutoPlayType __3, ref bool __result)
    {
        if (__result && (__1 is InfiniteImpermanence trap
            ? !trap.MeetsPlayCondition()
            : !SummonRulesPower.CanPlayMonster(__1, __3)))
        {
            __2 = __1;
            __result = false;
        }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
internal static class MonsterFieldUpkeepPatch
{
    private static void Postfix(PlayerChoiceContext __1, Player __2, ref Task __result)
    {
        if (__2?.Creature is { IsAlive: true })
            __result = ResolveAfterNativeHooks(__result, __1, __2);
    }

    private static async Task ResolveAfterNativeHooks(Task original, PlayerChoiceContext ctx, Player player)
    {
        await original;
        if (player.Creature is { IsAlive: true })
        {
            CyberDragon.RefreshSpecialSummonCosts(player);
            await SummonRulesPower.ResolveFieldUpkeep(ctx, player);
        }
    }
}
