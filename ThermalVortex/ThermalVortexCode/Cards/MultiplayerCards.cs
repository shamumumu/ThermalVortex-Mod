using BaseLib.Extensions;
using BaseLib.Utils;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Powers;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class HundredArmedFormlessHand : MainDeckCard
{
    public override string CustomPortraitPath => "hundred_armed_formless_hand.png".BigCardImagePath();
    public override string PortraitPath => "hundred_armed_formless_hand.png".CardImagePath();
    public override string BetaPortraitPath => PortraitPath;
    public override CardMultiplayerConstraint MultiplayerConstraint => CardMultiplayerConstraint.MultiplayerOnly;

    public HundredArmedFormlessHand() : base(2, CardType.Skill, CardRarity.Uncommon, TargetType.AnyAlly)
    {
        WithCostUpgradeBy(-1);
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(CardPreviewExplanation<Smile>(matchSourceUpgrade: false));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var giver = Owner;
        if (MultiplayerCardRules.GetLivingAlly(giver, play.Target) is not { } ally)
            return;

        var giverValid = MonsterFieldService.CaptureMaterialUseValidity(giver);
        var allyValid = MonsterFieldService.CaptureMaterialUseValidity(ally);
        bool CanContinue() => giverValid() && allyValid();
        if (!CanContinue())
            return;

        var hand = ally.PlayerCombatState.Hand;
        var candidates = hand.Cards.ToArray();
        if (candidates.Length == 0)
            return;

        var hands = FormlessHandVfx.Begin(giver, ally);
        try
        {
            var choice = await CardSelectionHelper.ChooseManyWithBack(ctx, giver, candidates,
                "THERMALVORTEX-HUNDRED_ARMED_FORMLESS_HAND.selectionPrompt", 0, candidates.Length,
                allowBack: true, sourceCard: this);
            if (!choice.Confirmed)
                return;

            // A transfer can complete Exodia in the taker's hand. Finish the
            // matching gifts before the hand-entry hook is allowed to end combat.
            using (ExodiaTorso.DeferVictory(giver))
            {
                foreach (var card in choice.Selection)
                {
                    if (!CanContinue())
                        break;
                    if (card.HasBeenRemovedFromState || !ReferenceEquals(card.Pile, hand)
                        || !ReferenceEquals(card.Owner, ally))
                        continue;

                    var original = hands?.BeforeTransfer(card);
                    if (!await MonsterFieldService.TransferCombatCard(ctx, card, giver,
                        MultiplayerCardRules.GetGiftPile(giver), this))
                        continue;
                    if (!CanContinue())
                        break;

                    hands?.Grab(card, original);
                    var smile = ally.Creature.CombatState.CreateCard<Smile>(ally);
                    var gifts = await CardPileCmd.AddGeneratedCardsToCombat([smile], PileType.Hand, giver, CardPilePosition.Bottom);
                    if (!CanContinue())
                        break;
                    if (gifts.Count > 0 && gifts[0].success && gifts[0].cardAdded is Smile added)
                        hands?.Toss(added);
                }
            }
            if (giverValid())
                await ExodiaTorso.TryResolveVictory(giver);
        }
        finally
        {
            hands?.Finish();
        }
    }
}

public class Smile : MainDeckCard
{
    public override string CustomPortraitPath => "smile.png".BigCardImagePath();
    public override string PortraitPath => "smile.png".CardImagePath();
    public override string BetaPortraitPath => PortraitPath;
    public override CardMultiplayerConstraint MultiplayerConstraint => CardMultiplayerConstraint.MultiplayerOnly;
    public override bool CanBeGeneratedInCombat => false;

    public Smile() : base(0, CardType.Skill, CardRarity.Token, TargetType.Self)
    {
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(KeywordExplanation("THERMALVORTEX-SMILE_GIFT"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var rng = Owner.RunState.Rng.CombatCardSelection;
        var combat = Owner.Creature.CombatState;
        switch (rng.NextInt(100))
        {
            case < 24:
                var drawn = await CardPileCmd.Draw(ctx, 1, Owner, false);
                var reward = drawn?.FirstOrDefault();
                SmileGiftVfx.Play(this, reward is null ? SmilePrize.Wink : SmilePrize.Draw, reward);
                break;
            case < 49:
                SmileGiftVfx.Play(this, SmilePrize.Energy);
                await PlayerCmd.GainEnergy(1, Owner);
                break;
            case < 68:
                SmileGiftVfx.Play(this, SmilePrize.Wink);
                break;
            case < 80:
                SmileGiftVfx.Play(this, SmilePrize.Heal);
                await CreatureCmd.Heal(Owner.Creature, 3, false);
                break;
            case < 85:
                SmileGiftVfx.Play(this, SmilePrize.Strength);
                await PowerCmd.Apply<StrengthPower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
                break;
            case < 90:
                SmileGiftVfx.Play(this, SmilePrize.Dexterity);
                await PowerCmd.Apply<DexterityPower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
                break;
            case < 95:
                var colorless = ModelDb.CardPool<ColorlessCardPool>()
                    .GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint)
                    .Where(card => card.CanBeGeneratedInCombat && card.Rarity != CardRarity.Token
                        && card.IsAllowedInRun(Owner.RunState))
                    .ToArray();
                if (colorless.Length == 0)
                {
                    SmileGiftVfx.Play(this, SmilePrize.Wink);
                    break;
                }
                var added = await CardPileCmd.AddGeneratedCardToCombat(combat.CreateCard(rng.NextItem(colorless), Owner),
                    PileType.Hand, Owner, CardPilePosition.Bottom);
                SmileGiftVfx.Play(this, added.success ? SmilePrize.Colorless : SmilePrize.Wink, added.cardAdded);
                break;
            default:
                if (MonsterFieldService.IsFull(Owner))
                {
                    SmileGiftVfx.Play(this, SmilePrize.Wink);
                    break;
                }

                var dragon = combat.CreateCard<BlueEyesWhiteDragon>(Owner);
                if (!await MonsterFieldService.SpecialSummonFor(ctx, dragon, Owner, this))
                {
                    await EffectTargeting.RemoveUncommittedTransientCard(dragon);
                    SmileGiftVfx.Play(this, SmilePrize.Wink);
                }
                else
                    SmileGiftVfx.Play(this, SmilePrize.Dragon);
                break;
        }
    }

}

public class AceChalice : MainDeckCard
{
    public override string CustomPortraitPath => "ace_chalice.png".BigCardImagePath();
    public override string PortraitPath => "ace_chalice.png".CardImagePath();
    public override string BetaPortraitPath => PortraitPath;
    public override CardMultiplayerConstraint MultiplayerConstraint => CardMultiplayerConstraint.MultiplayerOnly;

    public AceChalice() : base(0, CardType.Skill, CardRarity.Rare, TargetType.AnyAlly)
    {
        WithVar(new EnergyVar("EnergyLoss", 1));
        WithVar(new EnergyVar("EnergyGain", 3).WithUpgrade(1));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        if (MultiplayerCardRules.GetLivingAlly(Owner, play.Target) is not { } ally)
            return;

        var ownerLoses = Owner.RunState.Rng.CombatCardSelection.NextInt(2) == 0;
        var payer = ownerLoses ? Owner : ally;
        var recipient = ownerLoses ? ally : Owner;
        var energy = payer.PlayerCombatState.Energy;
        if (energy < UpgradeVarValue("EnergyLoss"))
            return;

        await PlayerCmd.LoseEnergy(UpgradeVarValue("EnergyLoss"), payer);
        if (payer.PlayerCombatState.Energy < energy)
            await PlayerCmd.GainEnergy(UpgradeVarValue("EnergyGain"), recipient);
    }
}

public class TagDuelMode : MainDeckCard
{
    public override string CustomPortraitPath => "tag_duel_mode.png".BigCardImagePath();
    public override string PortraitPath => "tag_duel_mode.png".CardImagePath();
    public override string BetaPortraitPath => PortraitPath;
    public override CardMultiplayerConstraint MultiplayerConstraint => CardMultiplayerConstraint.MultiplayerOnly;

    public TagDuelMode() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.AnyAlly)
    {
        WithCostUpgradeBy(-1);
    }

    internal Player GetMergeTarget(Creature target) =>
        MultiplayerCardRules.GetLivingAlly(TryGetOwner(), target) is { } ally
        && !SharedMonsterField.Contains(Owner, ally) ? ally : null;

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        if (GetMergeTarget(play.Target) is { } ally && SharedMonsterField.Merge(Owner, ally))
            await MonsterFieldOngoingEffects.SynchronizeBoard(ctx, Owner);
    }
}

public class DimensionGate : MainDeckCard
{
    public override string CustomPortraitPath => "dimension_gate.png".BigCardImagePath();
    public override string PortraitPath => "dimension_gate.png".CardImagePath();
    public override string BetaPortraitPath => PortraitPath;
    public override CardMultiplayerConstraint MultiplayerConstraint => CardMultiplayerConstraint.MultiplayerOnly;

    public DimensionGate() : base(2, CardType.Power, CardRarity.Rare, TargetType.AnyAlly)
    {
        WithCostUpgradeBy(-1);
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        if (MultiplayerCardRules.GetLivingAlly(Owner, play.Target) is not { } ally)
            return;

        var power = await PowerCmd.Apply<DimensionGatePower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
        if (power is not null)
            power.Recipient = ally;
    }
}

internal static class MultiplayerCardRules
{
    internal static PileType GetGiftPile(Player recipient) =>
        recipient.PlayerCombatState.Hand.Cards.Count >= CardPile.MaxCardsInHand ? PileType.Discard : PileType.Hand;

    internal static Player GetLivingAlly(Player owner, Creature target) =>
        target?.Player is { PlayerCombatState: not null } ally
        && !ReferenceEquals(owner, ally) && target.CurrentHp > 0
        && owner?.Creature?.CombatState is { } combat && ReferenceEquals(target.CombatState, combat)
            ? ally : null;

    internal static Creature RandomEnemy(Player owner)
    {
        var enemies = owner.Creature.CombatState.HittableEnemies.Where(enemy => enemy.IsAlive).ToList();
        return enemies.Count == 0 ? null : owner.RunState.Rng.CombatTargets.NextItem(enemies);
    }
}
