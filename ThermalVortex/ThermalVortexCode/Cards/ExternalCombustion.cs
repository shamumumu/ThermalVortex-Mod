using BaseLib.Utils;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Relics;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class ExternalCombustion : FirePoleCard
{
    public const int BaseMaxHp = 2;
    private bool _paidForLinkedSummon;

    public override string CustomPortraitPath => "external_combustion.png".BigCardImagePath();
    public override string PortraitPath => "external_combustion.png".CardImagePath();
    public override string BetaPortraitPath => "external_combustion.png".CardImagePath();
    public override int MonsterMaxHp => CurrentUpgradeLevel > 0 ? 5 : BaseMaxHp;

    public ExternalCombustion() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
    {
        WithDamage(2, 3);
        WithMonsterHpUpgrade(BaseMaxHp, 5);
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-MONSTER"),
            ExtraDeckExplanation(),
            NativeKeywordExplanation(CardKeyword.Exhaust));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        await ThermalVortexCombatVfx.CardAttack(this, play, 1).Execute(ctx);
        if (await ResolveMonsterSummonAndGetEffectSource(play) is not ExternalCombustion source)
            return;

        // A native duplicate and the original monster make independent choices.
        source._paidForLinkedSummon = false;
        await MonsterSummonEffects.ResolvePoleLink(ctx, play, source,
            () => source.ResolvePaidLink(ctx));
    }

    private async Task ResolvePaidLink(PlayerChoiceContext ctx)
    {
        var core = ThermalVortexCore.GetFusionCore(Owner);
        if (core?.HasExtraDeckCard != true)
            return;

        while (true)
        {
            var owner = Owner;
            var inCombat = MonsterFieldService.CaptureMaterialUseValidity(owner);
            if (!inCombat() || !ReferenceEquals(ThermalVortexCore.GetFusionCore(owner), core))
                return;
            var linkedCandidates = GetLinkedSummonCandidates();
            if (linkedCandidates.Count == 0)
                return;

            const string costPrompt = "THERMALVORTEX-EXTRA_DECK_CONSUME.selectionPrompt";
            var costs = core.GetExtraDeckConsumeChoices();
            if (costs.Count == 0)
                return;

            // Pin the virtual entry via its preview and each real M-Coil via
            // its current pile stay, before the first choice can suspend.
            var fixedCost = costs.Count == 1 ? costs[0] : null;
            var stays = linkedCandidates.ToDictionary(card => card, MonsterSummonEffects.CaptureStay,
                new ReferenceComparer<PoleMonsterCard>());
            bool CanLink(PoleMonsterCard card) =>
                inCombat() && ReferenceEquals(Owner, owner)
                && stays.TryGetValue(card, out var stayed) && stayed()
                && (CardSelectionHelper.IsCurrentPileCard(owner, card, PileType.Hand)
                    || CardSelectionHelper.IsCurrentPileCard(owner, card, PileType.Draw))
                && CanSummonLinkedCandidate(card)
                && MonsterFieldService.CanPlaceOnField(card)
                && EffectTargeting.CanPlayImmediately(owner, card);
            bool CanPay(XyzMonsterCard cost) =>
                ReferenceEquals(ThermalVortexCore.GetFusionCore(owner), core)
                && core.IsCurrentConsumeChoice(cost);

            var linkedChoice = await CardSelectionHelper.ChooseManyWithBack(
                ctx,
                owner,
                linkedCandidates,
                "THERMALVORTEX-LINKED_SUMMON.selectionPrompt",
                0,
                1,
                allowBack: false,
                automatedSelectionCount: 1,
                canSelect: card => card is PoleMonsterCard candidate && CanLink(candidate)
                    && (fixedCost is null || CanPay(fixedCost)),
                fixedPayment: fixedCost is null ? null : (fixedCost, costPrompt));
            var linkedMonster = linkedChoice.FirstOrDefault;
            if (!linkedChoice.Confirmed || linkedMonster is null || !CanLink(linkedMonster))
                return;

            var extraDeckMonster = fixedCost;
            if (extraDeckMonster is null)
            {
                var extraDeckChoice = await CardSelectionHelper.ChooseOneWithBack(
                    ctx, owner, costs, costPrompt, allowBack: linkedChoice.WasPresented);
                if (extraDeckChoice.WentBack)
                {
                    await Task.Yield();
                    continue;
                }

                extraDeckMonster = extraDeckChoice.FirstOrDefault;
                if (!extraDeckChoice.Confirmed || extraDeckMonster is null)
                    return;
            }

            // An Electromagnetic Circle requires its own target. Keep that
            // exact target valid through the Core's asynchronous staging step.
            bool CanChooseTarget() => CanLink(linkedMonster) && CanPay(extraDeckMonster);
            var target = await EffectTargeting.ResolveForAutoPlay(
                ctx, owner, linkedMonster, isOperationValid: CanChooseTarget);
            if (target is null)
                return;

            bool CanExecute() => CanLink(linkedMonster)
                && EffectTargeting.IsResolvedAutoPlayTargetValid(owner.Creature.CombatState, linkedMonster, target);
            bool CanCommit() => CanExecute() && CanPay(extraDeckMonster);
            var paid = false;
            IDisposable placement = null;
            try
            {
                if (await EffectTargeting.PlayImmediately(
                    ctx, owner, linkedMonster, preferredTarget: target,
                    isOperationValid: CanExecute, canPrepare: CanCommit, canExecute: () => paid,
                    prepare: async () =>
                    {
                        placement = MonsterFieldService.ReservePlacement(linkedMonster);
                        paid = await core.ConsumeSelectedExtraDeckCard(ctx, extraDeckMonster, CanCommit);
                        if (paid)
                            _paidForLinkedSummon = true;
                    }))
                {
                    DuelFieldMotionVfx.Linked(this, linkedMonster);
                }
            }
            finally
            {
                placement?.Dispose();
            }
            return;
        }
    }

    internal override async Task ReplayMonsterSummonEffect(PlayerChoiceContext ctx, CardPlay play)
    {
        var host = ChaosPhantomCopyService.ResolveEffectHost(this);
        if (!MonsterSummonEffects.IsStageReplay(host))
        {
            // A new direct summon offers its own normal payment choice.
            await OnPlay(ctx, play);
            return;
        }

        var controller = Owner;
        var isCurrent = MonsterFieldHealthService.CaptureFieldIncarnation(host);
        var valid = MonsterFieldService.CaptureMaterialUseValidity(controller);
        bool CanLink() => _paidForLinkedSummon && valid() && isCurrent()
            && ReferenceEquals(host.Owner, controller) && ReferenceEquals(MonsterIdentity.GetEffectiveCard(host), this);

        await ThermalVortexCombatVfx.CardAttack(this, play, 1).Execute(ctx);
        if (!CanLink())
            return;

        // Reuse the paid option without withdrawing another Extra Deck entry.
        var linked = await ChooseLinkedSummonCandidate(ctx);
        if (linked is not null && CanLink()
            && (CardSelectionHelper.IsCurrentPileCard(controller, linked, PileType.Hand)
                || CardSelectionHelper.IsCurrentPileCard(controller, linked, PileType.Draw)))
            await ExecuteLinkedSummonCandidate(ctx, linked);
    }

    private IReadOnlyList<PoleMonsterCard> GetLinkedSummonCandidates()
    {
        return CardPile.GetCards(Owner, PileType.Hand, PileType.Draw)
            .OfType<PoleMonsterCard>()
            .Where(card => card != this)
            .Where(CanSummonLinkedCandidate)
            .Where(MonsterFieldService.CanPlaceOnField)
            .Where(card => EffectTargeting.CanPlayImmediately(Owner, card))
            .OrderByDescending(card => card is ExternalCombustion or Electrode)
            .ThenBy(card => card.Pile?.Type == PileType.Hand ? 0 : 1)
            .ToList();
    }
}
