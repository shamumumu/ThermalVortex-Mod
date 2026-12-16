using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace ThermalVortex.ThermalVortexCode.MonsterField;

/// <summary>The combat board is shared; card ownership and native piles remain individual.</summary>
internal static class SharedMonsterField
{
    private static readonly Dictionary<Player, Group> Groups = new(new ReferenceComparer<Player>());

    private sealed class Group(List<Player> members, List<CardModel> monsters)
    {
        internal readonly List<Player> Members = members;
        internal readonly List<CardModel> Monsters = monsters;
    }

    internal static void Reset() => Groups.Clear();

    internal static void LeavePreviousCombat(Player player)
    {
        if (!Groups.TryGetValue(player, out var group))
            return;
        foreach (var member in group.Members)
            Groups.Remove(member);
    }

    internal static bool Contains(Player player, Player member) =>
        ReferenceEquals(player, member) || player is not null && member is not null
        && Groups.TryGetValue(player, out var group) && Groups.TryGetValue(member, out var other)
        && ReferenceEquals(group, other);

    internal static IReadOnlyList<Player> GetMembers(Player player) =>
        player is null ? [] : Groups.TryGetValue(player, out var group) ? group.Members : [player];

    internal static IReadOnlyList<CardModel> GetMonsters(Player player) =>
        player is not null && Groups.TryGetValue(player, out var group)
            ? group.Monsters.Where(card => card.Owner is { } controller
                    && Contains(player, controller)
                    && ReferenceEquals(card.Pile, MonsterFieldService.GetPile(controller)))
                .Distinct(new ReferenceComparer<CardModel>()).ToArray()
            : MonsterFieldService.GetMonsters(player);

    // Hidden reservations occupy their place in the sequence, but GetMonsters
    // exposes only committed entities. Nested plays can land in reverse order.
    private static IEnumerable<CardModel> OrderedSlots(Player player) =>
        Groups.TryGetValue(player, out var group)
            ? group.Monsters
            : MonsterFieldService.GetPersonalSlots(player);

    internal static bool Merge(Player caster, Player ally)
    {
        if (caster?.PlayerCombatState is null || ally?.PlayerCombatState is null
            || caster.Creature?.CombatState is not { } combat
            || !ReferenceEquals(ally.Creature?.CombatState, combat)
            || caster.Creature?.IsDead != false || ally.Creature?.IsDead != false || Contains(caster, ally))
            return false;

        var group = new Group([.. GetMembers(caster), .. GetMembers(ally)],
            [.. OrderedSlots(caster), .. OrderedSlots(ally)]);
        foreach (var member in group.Members)
            Groups[member] = group;
        NotifyMembers(group);
        return true;
    }

    internal static void RecordEntry(Player player, CardModel card)
    {
        if (player is not null && MonsterFieldService.IsFieldMonster(card)
            && Groups.TryGetValue(player, out var group) && !group.Monsters.Contains(card))
            group.Monsters.Add(card);
    }

    internal static void RecordDeparture(Player player, CardModel card)
    {
        if (player is not null && Groups.TryGetValue(player, out var group))
            group.Monsters.Remove(card);
    }

    internal static void RecordControlTransfer(Player previous, CardModel card)
    {
        var isOnField = MonsterFieldService.IsOnField(card);
        if (!isOnField || !Contains(previous, card.Owner))
            RecordDeparture(previous, card);
        if (isOnField)
            RecordEntry(card.Owner, card);
    }

    internal static async Task<bool> Reorder(Player player, IReadOnlyList<CardModel> order, PlayerChoiceContext ctx)
    {
        await using var stage = MonsterSummonEffects.BeginBoardChange(player?.Creature?.CombatState, ctx);
        if (!TryApplyOrder(player, order))
            return false;
        await MonsterFieldOngoingEffects.SynchronizeBoardPowers(ctx, player);
        return true;
    }

    internal static bool TryApplyOrder(Player player, IReadOnlyList<CardModel> order)
    {
        if (player?.PlayerCombatState is null || order is null)
            return false;
        var current = GetMonsters(player);
        if (current.Count != order.Count || current.SequenceEqual(order, new ReferenceComparer<CardModel>())
            || !new HashSet<CardModel>(current, new ReferenceComparer<CardModel>()).SetEquals(order))
            return false;

        if (Groups.TryGetValue(player, out var group))
        {
            var committed = current.ToHashSet(new ReferenceComparer<CardModel>());
            var next = 0;
            for (var i = 0; i < group.Monsters.Count; i++)
                if (committed.Contains(group.Monsters[i]))
                    group.Monsters[i] = order[next++];
            NotifyMembers(group);
            return true;
        }
        return MonsterFieldService.ReorderPersonalField(player, order);
    }

    internal static void RestoreReplacementOrder(
        Player player, IReadOnlyList<CardModel> originalOrder, CardModel original, CardModel replacement) =>
        TryApplyOrder(player, originalOrder.Select(card => ReferenceEquals(card, original) ? replacement : card).ToArray());

    private static void NotifyMembers(Group group)
    {
        foreach (var member in group.Members)
            MonsterFieldService.NotifyFieldOrderChanged(member);
    }
}
