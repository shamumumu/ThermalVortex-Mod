using BaseLib.Utils;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class FavoriteContact : XyzMonsterCard, IMonsterFieldEnterResolvedListener
{
    private Player _recipient;
    private IReadOnlyList<CardModel> _ordinaryGifts = [];
    private IReadOnlyList<CardModel> _extraDeckGifts = [];
    private bool _giftResolved;

    public override string CustomPortraitPath => "favorite_contact.png".BigCardImagePath();
    public override string PortraitPath => "favorite_contact.png".CardImagePath();
    public override string BetaPortraitPath => PortraitPath;
    public override string Title => CurrentUpgradeLevel > 0
        ? TitleLocString.GetFormattedText() + $"+{CurrentUpgradeLevel}"
        : base.Title;
    public override int MinimumMaterials => 0;
    public override int MaximumMaterials => 0;
    public override int MonsterMaxHp => 1;
    public override CardMultiplayerConstraint MultiplayerConstraint => CardMultiplayerConstraint.MultiplayerOnly;

    public FavoriteContact() : base(CardType.Skill, CardRarity.Uncommon, TargetType.None)
    {
        WithExplanations(KeywordExplanation("THERMALVORTEX-FUSION_MONSTER"),
            KeywordExplanation("THERMALVORTEX-MONSTER"));
        WithTips(card => card.CurrentUpgradeLevel > 0
            ? [MegaCrit.Sts2.Core.HoverTips.HoverTipFactory.FromPower<IntangiblePower>(null)] : []);
    }

    internal async Task<bool> PrepareGift(PlayerChoiceContext ctx)
    {
        if (CardSelectionHelper.IsAutomatedChoiceContext(ctx))
            return false;
        var giver = Owner;
        _recipient = MultiplayerCardRules.GetLivingAlly(giver,
            await EffectTargeting.ChooseTeammate(ctx, giver, this));
        if (_recipient is null)
            return false;

        var ordinary = CardSelectionHelper.PileCards(giver, PileType.Hand)
            .Concat(CardSelectionHelper.PileCards(giver, PileType.Draw))
            .Concat(CardSelectionHelper.PileCards(giver, PileType.Discard))
            .Concat(CardSelectionHelper.PileCards(giver, PileType.Exhaust))
            .Where(card => card is not ExtraDeckCard).ToArray();
        if (ordinary.Length > 0)
        {
            var choice = await CardSelectionHelper.ChooseManyWithBack(ctx, giver, ordinary,
                "THERMALVORTEX-FAVORITE_CONTACT.ordinaryPrompt", 0, ordinary.Length,
                allowBack: true, automatedSelectionCount: ordinary.Length, sourceCard: this);
            if (!choice.Confirmed)
                return false;
            _ordinaryGifts = choice.Selection;
        }

        var extras = ThermalVortexCore.GetGiftableExtraDeckCards(giver, this);
        if (extras.Count > 0)
        {
            var choice = await CardSelectionHelper.ChooseManyWithBack(ctx, giver, extras,
                "THERMALVORTEX-FAVORITE_CONTACT.extraDeckPrompt", 0, extras.Count,
                allowBack: true, automatedSelectionCount: extras.Count, sourceCard: this);
            if (!choice.Confirmed)
                return false;
            _extraDeckGifts = choice.Selection;
        }

        return giver.Creature.IsAlive && MultiplayerCardRules.GetLivingAlly(giver, _recipient.Creature) is not null;
    }

    protected override Task OnPlay(PlayerChoiceContext ctx, CardPlay play) => Task.CompletedTask;

    // Runs after the card enters the field so the physical fusion monster can
    // itself be given to the teammate. A later reprise cannot donate twice.
    public async Task AfterMonsterEnteredFieldResolved(PlayerChoiceContext ctx, MonsterFieldEnterEvent enterEvent)
    {
        var giver = Owner;
        if (_giftResolved || MonsterSummonEffects.IsAdditionalResolution(this)
            || !ReferenceEquals(enterEvent.Card, this) || !giver.Creature.IsAlive
            || MultiplayerCardRules.GetLivingAlly(giver, _recipient?.Creature) is not { } recipient)
            return;

        _giftResolved = true;
        using (ExodiaTorso.DeferVictory(recipient))
            await ResolveGift(ctx, giver, recipient);
        await ExodiaTorso.TryResolveVictory(recipient);
    }

    private async Task ResolveGift(PlayerChoiceContext ctx, Player giver, Player recipient)
    {
        var giverCreature = giver.Creature;
        var recipientCreature = recipient.Creature;
        var giverValid = MonsterFieldService.CaptureMaterialUseValidity(giver);
        var recipientValid = MonsterFieldService.CaptureMaterialUseValidity(recipient);
        bool CanContinue() => giverValid() && recipientValid();
        var life = giverCreature.CurrentHp;
        await CreatureCmd.Heal(recipientCreature, life, false);

        foreach (var gift in _ordinaryGifts)
        {
            if (!CanContinue())
                return;
            if (!gift.HasBeenRemovedFromState && !MonsterFieldService.IsPending(gift)
                && ReferenceEquals(gift.Owner, giver) && gift.Pile?.Type is PileType.Hand or PileType.Draw
                or PileType.Discard or PileType.Exhaust)
                await MonsterFieldService.TransferCombatCard(ctx, gift, recipient,
                    MultiplayerCardRules.GetGiftPile(recipient), this);
        }
        if (!CanContinue())
            return;
        foreach (var gift in _extraDeckGifts)
            ThermalVortexCore.TryTransferGiftedExtraDeckCard(giver, recipient, gift);

        var energy = giver.PlayerCombatState.Energy;
        if (energy > 0)
        {
            await PlayerCmd.LoseEnergy(energy, giver);
            if (!CanContinue())
                return;
            var transferred = Math.Clamp(energy - giver.PlayerCombatState.Energy, 0, energy);
            if (transferred > 0)
                await PlayerCmd.GainEnergy(transferred, recipient);
        }

        var block = giverCreature.Block;
        if (block > 0)
        {
            await CreatureCmd.LoseBlock(ctx, giverCreature, block, remover: null);
            if (!CanContinue())
                return;
            await ThermalVortexCommandCompat.GainBlock(recipientCreature, Math.Clamp(block - giverCreature.Block, 0, block),
                ValueProp.Unpowered, null, false);
        }

        await TransferBuffs(ctx, giverCreature, recipientCreature);
        if (CurrentUpgradeLevel > 0)
            await PowerCmd.Apply<IntangiblePower>(ctx, recipientCreature, 1, giverCreature, this, false);

        var otherMonsters = SharedMonsterField.GetMonsters(giver)
            .Where(card => !ReferenceEquals(card, this) && ReferenceEquals(card.Owner, giver)).ToArray();
        foreach (var monster in otherMonsters.Prepend(this))
        {
            if (!CanContinue())
                return;
            if (!ReferenceEquals(monster.Owner, giver) || !MonsterFieldService.IsOnField(monster))
                continue;
            if (!SharedMonsterField.Contains(giver, recipient) && MonsterFieldService.IsFull(recipient))
                break;
            await MonsterFieldService.TransferFieldControl(ctx, monster, recipient, this);
        }

        if (!CanContinue())
            return;

        using var cleanup = MonsterFieldDeadPlayerCleanupPatch.ForceFieldCleanup(giver);
        await CreatureCmd.Kill(giverCreature, this, true);
    }

    private async Task TransferBuffs(PlayerChoiceContext ctx, Creature giver, Creature recipient)
    {
        // Self-contained blessings transfer by stack count. Character resources,
        // links to particular cards, and stateful powers stay with their owner.
        var buffs = giver.Powers.Where(IsTransferableBuff).ToArray();
        foreach (var buff in buffs)
        {
            var amount = buff.Amount;
            // The temporary versions apply the internal stat as part of their
            // own stack gain. Do not copy those points twice or make them permanent.
            amount -= buff switch
            {
                StrengthPower => buffs.OfType<TemporaryStrengthPower>().Sum(power => power.Amount),
                DexterityPower => buffs.OfType<TemporaryDexterityPower>().Sum(power => power.Amount),
                ThornsPower => buffs.OfType<TemporaryThornsPower>().Sum(power => power.Amount),
                _ => 0
            };
            amount -= giver.Player?.GetRelic<TheKingBearsIt>()?.CountContribution(buff) ?? 0;
            if (amount <= 0)
                continue;

            var canonical = ModelDb.GetById<PowerModel>(buff.Id);
            await PowerCmd.Apply(ctx, canonical.ToMutable(amount), recipient, amount, giver, this, false);
        }
    }

    private static bool IsTransferableBuff(PowerModel power) => power.Amount > 0
        && power.TypeForCurrentAmount == PowerType.Buff
        && power is StrengthPower or DexterityPower or ThornsPower or TemporaryStrengthPower
            or TemporaryDexterityPower or TemporaryThornsPower or IntangiblePower or ArtifactPower or BlurPower
            or BufferPower or PlatingPower or RegenPower or RitualPower or VigorPower or BarricadePower or RetainHandPower;
}
