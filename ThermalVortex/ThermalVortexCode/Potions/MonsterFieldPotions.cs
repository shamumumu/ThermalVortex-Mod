using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Actions;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.TestSupport;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;

namespace ThermalVortex.ThermalVortexCode.Potions;

public class MilitaryOrderPotion : ThermalVortexPotion
{
    protected override string PotionIconStem => "military_order_potion";
    private PreparedOrder _preparedOrder;

    public override PotionRarity Rarity => PotionRarity.Common;
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.Self;

    public override bool PassesCustomUsabilityCheck => IsMutable && Owner?.PlayerCombatState is not null
        && SharedMonsterField.GetMonsters(Owner).Count >= 2;

    internal bool IsCommitting(PlayerChoiceContext ctx) =>
        _preparedOrder is { } order && ReferenceEquals(order.Context, ctx);

    internal async Task ChooseOrderAndUse(PlayerChoiceContext ctx, Creature target)
    {
        if (ctx is not GameActionPlayerChoiceContext { Action: UsePotionAction action })
        {
            AfterUsageCanceled();
            return;
        }

        bool IsCurrentPotion() => action.State != GameActionState.Canceled
            && ReferenceEquals(action.Player, Owner)
            && action.PotionIndex < (uint)action.Player.PotionSlots.Count
            && ReferenceEquals(action.Player.PotionSlots[(int)action.PotionIndex], this);

        void CancelUse()
        {
            if (action.State == GameActionState.Canceled)
                return;

            // The action is already executing. Match UsePotionAction.CancelAction's
            // local UI / queue cleanup without canceling GameAction.Execute itself.
            try
            {
                if (IsCurrentPotion() && TestMode.IsOff && LocalContext.IsMe(Owner))
                    NRun.Instance?.GlobalUi?.TopBar?.PotionContainer?.OnPotionUseOrDiscardCanceled(this);
            }
            finally
            {
                AfterUsageCanceled();
            }
        }

        PreparedOrder order;
        ctx.PushModel(this);
        try
        {
            order = IsCurrentPotion() ? await ChooseOrder(ctx, IsCurrentPotion) : null;
        }
        catch
        {
            CancelUse();
            throw;
        }
        finally
        {
            ctx.PopModel(this);
        }

        if (order is null || !IsCurrentPotion() || !order.IsCurrentBoard())
        {
            CancelUse();
            return;
        }

        _preparedOrder = order;
        try
        {
            await OnUseWrapper(ctx, target);
        }
        finally
        {
            _preparedOrder = null;
        }
    }

    private async Task<PreparedOrder> ChooseOrder(PlayerChoiceContext ctx, Func<bool> isCurrentPotion)
    {
        var owner = Owner;
        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        if (!isCombatValid())
            return null;

        var turn = owner.PlayerCombatState.TurnNumber;
        var members = SharedMonsterField.GetMembers(owner).ToArray();
        var original = SharedMonsterField.GetMonsters(owner).ToArray();
        var targets = original.Select(card => (
            IsCurrent: MonsterFieldService.CaptureSharedFieldTarget(owner, card),
            Form: MonsterIdentity.GetEffectiveCard(card))).ToArray();

        // Revalidate earlier picks and the implicit last slot, not just the card
        // just selected. Control or a copied form can change without a reorder.
        bool IsCurrentBoard() => isCombatValid() && owner.PlayerCombatState.TurnNumber == turn
            && SharedMonsterField.GetMembers(owner).SequenceEqual(members, ReferenceEqualityComparer.Instance)
            && SharedMonsterField.GetMonsters(owner).SequenceEqual(original, ReferenceEqualityComparer.Instance)
            && targets.All(target => target.IsCurrent())
            && original.Select(MonsterIdentity.GetEffectiveCard)
                .SequenceEqual(targets.Select(target => target.Form), ReferenceEqualityComparer.Instance);

        if (original.Length < 2 || !IsCurrentBoard())
            return null;

        var remaining = original.ToList();
        var ordered = new List<CardModel>(original.Length);
        while (remaining.Count > 1)
        {
            // Each pick defines the next slot. Confirm the complete order once.
            var prompt = new LocString("potions", "THERMALVORTEX-MILITARY_ORDER_POTION.selectionPrompt");
            prompt.Add("Slot", ordered.Count + 1);
            var choice = await CardSelectionHelper.ChooseManyWithBack(ctx, Owner, remaining, prompt, 1, 1,
                allowBack: true, requireManualConfirmation: remaining.Count == 2);
            if (!choice.Confirmed || !isCurrentPotion() || !IsCurrentBoard())
                return null;

            var index = remaining.FindIndex(card => ReferenceEquals(card, choice.FirstOrDefault));
            if (index < 0)
                return null;

            ordered.Add(remaining[index]);
            remaining.RemoveAt(index);
        }

        ordered.Add(remaining[0]);
        return original.SequenceEqual(ordered, ReferenceEqualityComparer.Instance)
            ? null
            : new PreparedOrder(ctx, ordered, IsCurrentBoard);
    }

    protected override async Task OnUse(PlayerChoiceContext ctx, Creature target)
    {
        if (_preparedOrder is { } order && order.IsCurrentBoard())
            await SharedMonsterField.Reorder(Owner, order.Ordered, ctx);
    }

    private sealed record PreparedOrder(PlayerChoiceContext Context,
        IReadOnlyList<CardModel> Ordered, Func<bool> IsCurrentBoard);
}

public class CyberFinalityPotion : ThermalVortexPotion
{
    protected override string PotionIconStem => "cyber_finality_potion";
    public override PotionRarity Rarity => PotionRarity.Uncommon;
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.Self;

    protected override async Task OnUse(PlayerChoiceContext ctx, Creature target)
    {
        var owner = Owner;
        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        if (!isCombatValid() || owner.Creature.CombatState is not { } combat)
            return;

        await using var stage = MonsterSummonEffects.BeginBoardChange(combat, ctx);
        PileType[] piles = [PileType.Hand, PileType.Draw, PileType.Discard, PileType.Exhaust];
        var larvae = piles.SelectMany(pile => CardPile.GetCards(owner, pile))
            .OfType<CyberLarva>()
            .Distinct(new ReferenceComparer<CyberLarva>())
            .ToArray();
        var field = SharedMonsterField.GetMonsters(owner)
            .Where(MonsterIdentity.Matches<CyberLarva>)
            .Select(card => (Card: card, Form: MonsterIdentity.GetEffectiveCard(card),
                IsCurrent: MonsterFieldService.CaptureSharedFieldTarget(owner, card)))
            .ToArray();

        foreach (var larva in larvae)
        {
            if (!isCombatValid())
                return;
            if (!larva.HasBeenRemovedFromState && ReferenceEquals(larva.Owner, owner)
                && larva.Pile is { } pile && piles.Contains(pile.Type))
                await ReplaceLarva(ctx, larva, isCombatValid);
        }

        foreach (var entry in field)
        {
            if (!isCombatValid())
                return;
            bool CanReplace() => isCombatValid() && entry.IsCurrent()
                && ReferenceEquals(entry.Form, MonsterIdentity.GetEffectiveCard(entry.Card));
            if (!CanReplace())
                continue;

            if (entry.Card is ChaosPhantom phantom)
            {
                if (!phantom.TransformCopiedLarva())
                    continue;

                var controller = phantom.Owner;
                MonsterSummonEffects.RegisterPassiveReplay(phantom, controller);
                MonsterFieldService.NotifyFieldOrderChanged(controller);
                await MonsterFieldOngoingEffects.SynchronizeBoard(ctx, controller);
            }
            else if (entry.Card is CyberLarva larva)
            {
                var leave = new MonsterFieldLeaveEvent(larva, MonsterFieldHealthService.PeekHealth(larva),
                    MonsterFieldLeaveReason.Transformation, this);
                await MonsterFieldEventService.NotifyMonsterLeavingField(ctx, leave, CanReplace);
                if (CanReplace())
                    await ReplaceLarva(ctx, larva, isCombatValid, leave);
            }
        }
    }

    private static async Task ReplaceLarva(PlayerChoiceContext ctx, CyberLarva larva, Func<bool> isCombatValid,
        MonsterFieldLeaveEvent? leave = null)
    {
        var controller = larva.Owner;
        var pile = larva.Pile;
        var index = pile?.Cards.ToList().FindIndex(card => ReferenceEquals(card, larva)) ?? -1;
        if (index < 0 || !larva.IsTransformable)
            return;

        var originalOrder = leave.HasValue ? SharedMonsterField.GetMonsters(controller).ToArray() : null;
        var health = leave.HasValue ? MonsterFieldHealthService.PeekHealth(larva) : default;
        var dragon = ThermalVortexGeneratedCards.CreateGeneratedCard<CyberDragon>(larva);
        if (dragon is null)
            return;

        var growth = CyberDevourState.BeginPileReplacement(larva, dragon);
        try
        {
            if (leave.HasValue)
                MonsterFieldUpgradeLockService.CopyForReplay(larva, dragon);
            MonsterFieldDampenCompatibilityPatch.CopyRestoreLevelForReplay(larva, dragon);
            using var suppress = leave.HasValue ? MonsterSummonEffects.SuppressSummonEffects(dragon) : null;
            await CardCmd.Transform(larva, dragon, CardPreviewStyle.None);
        }
        finally
        {
            growth.Dispose();
            if (!growth.Committed)
            {
                if (!dragon.HasBeenRemovedFromState && dragon.Pile is null)
                    await EffectTargeting.RemoveUncommittedTransientCard(dragon);

                // If the native command failed between removal and insertion,
                // put the source back only while its original combat still exists.
                if (isCombatValid() && !larva.HasBeenRemovedFromState && larva.Pile is null
                    && ReferenceEquals(larva.Owner, controller) && ReferenceEquals(pile, CardPile.Get(pile.Type, controller)))
                {
                    using var suppress = leave.HasValue ? MonsterSummonEffects.SuppressSummonEffects(larva) : null;
                    pile.AddInternal(larva, Math.Min(index, pile.Cards.Count), false);
                    if (leave.HasValue)
                    {
                        MonsterFieldHealthService.SetHealth(larva, health.CurrentHp, health.MaxHp);
                        SharedMonsterField.TryApplyOrder(controller, originalOrder);
                    }
                }
                if (leave.HasValue && isCombatValid() && MonsterFieldService.IsOnField(larva))
                    await MonsterFieldOngoingEffects.SynchronizeBoard(ctx, larva.Owner);
            }
            else
            {
                MonsterFieldDampenCompatibilityPatch.RemoveRestoreLevel(larva);
                if (leave is { } departure && isCombatValid())
                {
                    if (MonsterFieldService.IsOnField(dragon) && ReferenceEquals(dragon.Owner, controller))
                    {
                        MonsterSummonEffects.RegisterPassiveReplay(dragon, controller);
                        SharedMonsterField.RestoreReplacementOrder(controller, originalOrder, larva, dragon);
                        await CyberDevourState.SynchronizePersistentEffects(ctx, dragon);
                    }
                    await MonsterFieldEventService.NotifyMonsterLeftFieldResolved(ctx, departure, isCombatValid);
                }
            }
        }
    }
}

public class MillenniumSealedTreasure : ThermalVortexPotion
{
    protected override string PotionIconStem => "millennium_sealed_treasure";
    public override PotionRarity Rarity => PotionRarity.Rare;
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.AnyPlayer;

    protected override async Task OnUse(PlayerChoiceContext ctx, Creature target)
    {
        AssertValidForTargetedPotion(target);
        if (target.Player is { } recipient)
            await MillenniumSeries.AddRandomSealedPieceToHand(recipient, this);
    }
}
