using BaseLib.Utils;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models.Powers;
using System.Runtime.CompilerServices;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class BrilliantRebootKnight : XyzMonsterCard
{
    public const int RequiredMaterials = 3;
    public const int BaseMaxHp = 1;
    private const int UpgradedRequiredMaterials = 2;
    public override string CustomPortraitPath => "brilliant_reboot_knight.png".BigCardImagePath();
    public override string PortraitPath => "brilliant_reboot_knight.png".CardImagePath();
    public override string BetaPortraitPath => "brilliant_reboot_knight.png".CardImagePath();
    public override int MinimumMaterials => CurrentUpgradeLevel > 0 ? UpgradedRequiredMaterials : RequiredMaterials;
    public override int MaximumMaterials => MinimumMaterials;
    public override int MonsterMaxHp => BaseMaxHp;

    // Native card previews cache the cost before applying the upgrade.
    protected override int CanonicalEnergyCost => RequiredMaterials;

    public BrilliantRebootKnight() : base(CardType.Attack, CardRarity.Basic, TargetType.AllEnemies)
    {
        WithCostUpgradeBy(UpgradedRequiredMaterials - RequiredMaterials);
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-FUSION_MONSTER"),
            KeywordExplanation("THERMALVORTEX-MONSTER"),
            BlockExplanation());
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var owner = Owner.Creature;
        var enemies = owner.CombatState.Enemies.Where(enemy => enemy?.IsAlive == true).ToList();
        var damage = 0m;
        foreach (var creature in enemies.Prepend(owner))
        {
            var block = creature.Block;
            if (block <= 0)
                continue;

            await CreatureCmd.LoseBlock(ctx, creature, block, remover: null);
            damage += Math.Max(0, block - creature.Block);
        }

        if (damage > 0)
            await ThermalVortexCombatVfx.CardAttackAllEnemies(this, damage, 1).Execute(ctx);

        // No Block stacks by duration and decrements only at enemy turn end.
        // Reprising the attack must not extend this or another source's timer.
        if (owner.IsDead || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } manager
            || !manager.IsPartOfPlayerTurn(Owner) || BrilliantRebootBlockLock.IsActive(owner))
            return;

        var applied = owner.HasPower<NoBlockPower>()
            ? null
            : await ThermalVortexCommandCompat.ApplyPower<NoBlockPower>(ctx, owner, 1, owner, this, false);

        // The stronger lock is independent of whether the native debuff landed.
        BrilliantRebootBlockLock.Register(owner, applied);
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterTakingExtraTurn))]
internal static class BrilliantRebootBlockLock
{
    private static readonly ConditionalWeakTable<Creature, LockState> Locks = new();

    internal static void Register(Creature owner, NoBlockPower applied)
    {
        var playerCombatState = owner?.Player?.PlayerCombatState;
        var combatState = owner?.CombatState;
        if (playerCombatState is null || combatState is null)
            return;

        Locks.Remove(owner);
        Locks.Add(owner, new LockState(combatState, playerCombatState, playerCombatState.TurnNumber, applied));
    }

    internal static bool IsActive(Creature target)
    {
        if (target?.Player is not { } player
            || !Locks.TryGetValue(target, out var state)
            || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } manager)
        {
            return false;
        }

        return ReferenceEquals(target.CombatState, state.CombatState)
            && ReferenceEquals(player.PlayerCombatState, state.PlayerCombatState)
            && player.PlayerCombatState?.TurnNumber == state.TurnNumber
            && manager.IsPartOfPlayerTurn(player);
    }

    // SwitchSides has advanced this player's turn number without running
    // the enemy turn that normally decrements No Block. Retire only our
    // contribution, leaving pre-existing and replacement powers untouched.
    private static void Postfix(Player __1, ref Task __result)
    {
        if (__1?.Creature is { } owner && Locks.TryGetValue(owner, out var state)
            && state.Applied is not null)
            __result = ExpireForExtraTurn(__result, owner, state);
    }

    private static async Task ExpireForExtraTurn(Task original, Creature owner, LockState state)
    {
        await original;
        if (!ReferenceEquals(owner.CombatState, state.CombatState)
            || !ReferenceEquals(owner.Player?.PlayerCombatState, state.PlayerCombatState)
            || state.PlayerCombatState.TurnNumber != state.TurnNumber + 1
            || !Locks.TryGetValue(owner, out var current) || !ReferenceEquals(current, state))
            return;

        Locks.Remove(owner);
        if (ReferenceEquals(owner.GetPower<NoBlockPower>(), state.Applied) && state.Applied.Amount > 0)
            await PowerCmd.Decrement(state.Applied);
    }

    private sealed record LockState(
        ICombatState CombatState,
        PlayerCombatState PlayerCombatState,
        int TurnNumber,
        NoBlockPower Applied);
}
