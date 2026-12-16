using BaseLib.Utils;
using ThermalVortex.ThermalVortexCode.MonsterField;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.Commands;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class ForbiddenDroplet : MainDeckCard
{
    public override string CustomPortraitPath => "forbidden_droplet.png".BigCardImagePath();
    public override string PortraitPath => "forbidden_droplet.png".CardImagePath();
    public override string BetaPortraitPath => "forbidden_droplet.png".CardImagePath();

    public ForbiddenDroplet() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self)
    {
        // BaseLib's WithPower helper still calls the removed parameterless
        // HoverTipFactory.FromPower overload in the current game build.
        // This card only needs the dynamic value; applying Strength remains
        // handled explicitly in OnPlay below.
        WithVar("StrengthLoss", 2, 1);
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(PowerExplanation<StrengthPower>());
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var owner = Owner;
        var runState = owner.RunState;
        var combatState = owner.Creature.CombatState;
        var rng = runState?.Rng?.CombatTargets;
        var valid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        bool IsCurrentCombat() => valid() && ReferenceEquals(Owner, owner)
            && ReferenceEquals(owner.RunState, runState);
        if (!IsCurrentCombat() || rng is null)
            return;

        var candidates = CardSelectionHelper.PileCards(owner, PileType.Hand)
            .Where(card => !ReferenceEquals(card, this))
            .ToList();
        if (candidates.Count == 0)
            return;

        var selected = await ChooseCardsToExhaust(ctx, candidates);
        var strengthLoss = CurrentUpgradeLevel > 0 ? 3 : 2;
        foreach (var card in selected)
        {
            if (!IsCurrentCombat())
                return;

            if (!await ExhaustPayment.TryExhaust(ctx, owner, card, PileType.Hand))
                continue;

            if (!IsCurrentCombat())
                return;

            var enemies = combatState.HittableEnemies.Where(enemy => enemy.IsAlive).ToList();
            if (enemies.Count > 0)
                await ThermalVortexCommandCompat.ApplyPower<StrengthPower>(
                    ctx, rng.NextItem(enemies), -strengthLoss, owner.Creature, this, false);
        }
    }

    private Task<IReadOnlyList<CardModel>> ChooseCardsToExhaust(
        PlayerChoiceContext ctx,
        IReadOnlyList<CardModel> candidates) =>
        CardSelectionHelper.ChooseMany(
            ctx,
            Owner,
            candidates,
            "THERMALVORTEX-FORBIDDEN_DROPLET.selectionPrompt",
            0,
            candidates.Count,
            cancelable: true,
            automatedSelectionCount: 1,
            sourceCard: this);

    protected override void OnUpgrade() => ConstructedUpgrade();
}
