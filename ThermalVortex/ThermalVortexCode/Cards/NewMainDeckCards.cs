using BaseLib.Utils;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class OverheatedCoil : FirePoleCard
{
    public const int BaseMaxHp = 2;
    public override string CustomPortraitPath => "overheated_coil.png".BigCardImagePath();
    public override string PortraitPath => "overheated_coil.png".CardImagePath();
    public override string BetaPortraitPath => "overheated_coil.png".CardImagePath();
    public override int MonsterMaxHp => BaseMaxHp;
    internal int DamageAmount => DynamicVars.Damage.IntValue;

    public OverheatedCoil() : base(2, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
    {
        WithDamage(5, 3);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var repeats = MonsterFieldService.HasFieldOrPendingMonster<ThunderPoleCard>(Owner) ? 2 : 1;
        if (play.Target is not null)
            await ThermalVortexCombatVfx.CardAttack(this, play.Target, DamageAmount, repeats).Execute(ctx);

        await ResolveMonsterSummon(play);
    }
}

public class StabilizedMagneticCoil : ThunderPoleCard
{
    public const int BaseMaxHp = 2;
    public override string CustomPortraitPath => "stabilized_magnetic_coil.png".BigCardImagePath();
    public override string PortraitPath => "stabilized_magnetic_coil.png".CardImagePath();
    public override string BetaPortraitPath => "stabilized_magnetic_coil.png".CardImagePath();
    public override int MonsterMaxHp => BaseMaxHp;
    internal int BlockPerMonsterAmount => CurrentUpgradeLevel > 0 ? 7 : 5;

    public StabilizedMagneticCoil() : base(2, CardType.Skill, CardRarity.Common, TargetType.Self)
    {
        WithVar("BlockPerMonster", 5, 2);
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-MONSTER"),
            BlockExplanation());
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var effectHost = ChaosPhantomCopyService.ResolveEffectHost(this);
        // Native replays reuse this CardModel. The first body is already pending
        // and the next body is cloned only after its block has been calculated.
        var exclude = !play.IsFirstInSeries && ReferenceEquals(effectHost, this)
            && MonsterFieldService.IsPending(this) ? null : effectHost;
        var monsterCount = MonsterFieldService.CountFieldOrPendingMonsters(Owner, exclude);

        await ThermalVortexCommandCompat.GainBlockFromCardEffect(
            Owner.Creature,
            Math.Max(0, BlockPerMonsterAmount * monsterCount),
            ValueProp.Unpowered,
            play,
            false);

        await ResolveMonsterSummon(play);
    }
}

public class DarkDuel : MainDeckCard
{
    public override string CustomPortraitPath => "dark_duel.png".BigCardImagePath();
    public override string PortraitPath => "dark_duel.png".CardImagePath();
    public override string BetaPortraitPath => "dark_duel.png".CardImagePath();

    public DarkDuel() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self)
    {
        WithCostUpgradeBy(-1);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        await ThermalVortexCommandCompat.ApplyPower<DarkDuelPower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
    }
}

public class SpareArmor : MainDeckCard
{
    public override string CustomPortraitPath => "spare_armor.png".BigCardImagePath();
    public override string PortraitPath => "spare_armor.png".CardImagePath();
    public override string BetaPortraitPath => "spare_armor.png".CardImagePath();

    public SpareArmor() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
    {
        WithKeyword(CardKeyword.Retain, UpgradeType.Add);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var owner = Owner;
        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        if (!isCombatValid())
            return;

        var choices = SharedMonsterField.GetMonsters(owner)
            .Where(card => MonsterFieldHealthService.PeekHealth(card).IsValid)
            .ToList();
        var targets = choices.ToDictionary(card => card,
            MonsterFieldHealthService.CaptureFieldIncarnation, new ReferenceComparer<CardModel>());
        var target = await CardSelectionHelper.ChooseOne(
            ctx,
            owner,
            choices,
            "THERMALVORTEX-SPARE_ARMOR.selectionPrompt",
            false);
        if (target is not null && isCombatValid() && targets.TryGetValue(target, out var isCurrent)
            && isCurrent() && SharedMonsterField.Contains(owner, target.Owner))
        {
            var health = MonsterFieldHealthService.PeekHealth(target);
            if (health.IsValid && health.CurrentHp < health.MaxHp)
                MonsterFieldHealthService.Heal(target, health.MaxHp - health.CurrentHp);
        }
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public class HeroArrival : MainDeckCard
{
    public override string CustomPortraitPath => "hero_arrival.png".BigCardImagePath();
    public override string PortraitPath => "hero_arrival.png".CardImagePath();
    public override string BetaPortraitPath => "hero_arrival.png".CardImagePath();
    private int SearchCount => UpgradeVarValue("SearchCount");

    public HeroArrival() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
    {
        WithUpgradeVar("SearchCount", 3, 5);
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var owner = Owner;
        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        if (!isCombatValid())
            return;

        await CardSelectionHelper.RefillDrawPileFromDiscardIfNeeded(
            ctx,
            owner,
            SearchCount,
            this,
            isCombatValid);
        if (!isCombatValid())
            return;

        var revealed = CardSelectionHelper.DrawPileCards(owner).Take(SearchCount).ToList();
        bool CanSelect(CardModel card) =>
            isCombatValid()
            && CardSelectionHelper.IsCurrentPileCard(owner, card, PileType.Draw)
            && MonsterFieldService.IsFieldMonster(card)
            && EffectTargeting.CanPlayImmediately(owner, card);

        var hasCandidate = revealed.Any(CanSelect);
        var required = hasCandidate ? 1 : 0;
        var result = await CardSelectionHelper.ChooseManyWithBack(
            ctx,
            owner,
            revealed,
            hasCandidate
                ? "THERMALVORTEX-HERO_ARRIVAL.selectionPrompt"
                : "THERMALVORTEX-HERO_ARRIVAL.revealPrompt",
            required,
            required,
            allowBack: false,
            canSelect: CanSelect);
        var selected = result.FirstOrDefault;
        if (!result.Confirmed || selected is null || !CanSelect(selected))
            return;

        await EffectTargeting.PlayLinkedCard(
            ctx,
            owner,
            selected,
            prepare: () =>
            {
                selected.SetToFreeThisTurn();
                return Task.CompletedTask;
            },
            canPrepare: () => CanSelect(selected));
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public class FusionPreparation : MainDeckCard
{
    internal const int BaseEnergyGain = 2;
    private const int UpgradeEnergyGain = 1;

    public override string CustomPortraitPath => "fusion_preparation.png".BigCardImagePath();
    public override string PortraitPath => "fusion_preparation.png".CardImagePath();
    public override string BetaPortraitPath => "fusion_preparation.png".CardImagePath();
    private int EnergyAmount => BaseEnergyGain + (CurrentUpgradeLevel > 0 ? UpgradeEnergyGain : 0);

    public FusionPreparation() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self)
    {
        WithEnergy(BaseEnergyGain, UpgradeEnergyGain);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        await ThermalVortexCommandCompat.ApplyPower<FusionPreparationPower>(ctx, Owner.Creature, EnergyAmount, Owner.Creature, this, false);
        Owner.Creature.GetPower<FusionPreparationPower>()?.Bind(EnergyAmount);
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public class OverloadDraw : MainDeckCard
{
    public override string CustomPortraitPath => "overload_draw.png".BigCardImagePath();
    public override string PortraitPath => "overload_draw.png".CardImagePath();
    public override string BetaPortraitPath => "overload_draw.png".CardImagePath();
    private int DrawAmount => CurrentUpgradeLevel > 0 ? 3 : 2;

    public OverloadDraw() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
    {
        WithCards(2, 1);
        WithExplanations(CardPreviewExplanation<Slag>());
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        await CardPileCmd.Draw(ctx, DrawAmount, Owner, false);
        var slag = ThermalVortexGeneratedCards.CreateGeneratedCard<Slag>(this);
        if (slag is not null)
            await ThermalVortexCommandCompat.AddGeneratedCardToCombat(slag, PileType.Discard, Owner, CardPilePosition.Top);
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public class Slag : MainDeckCard
{
    public override string CustomPortraitPath => "slag.png".BigCardImagePath();
    public override string PortraitPath => "slag.png".CardImagePath();
    public override string BetaPortraitPath => "slag.png".CardImagePath();

    public Slag() : base(1, CardType.Status, CardRarity.Status, TargetType.Self)
    {
        WithKeyword(CardKeyword.Exhaust, UpgradeType.None);
    }

    protected override Task OnPlay(PlayerChoiceContext ctx, CardPlay play) =>
        Task.CompletedTask;

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public class MillenniumContractBook : MonsterCard, IMillenniumCard, IMillenniumMonster, ICyberCopyableEffectProvider, IMonsterFieldEnterResolvedListener
{
    public const int BaseMaxHp = 1;
    public override string CustomPortraitPath => "millennium_contract_book.png".BigCardImagePath();
    public override string PortraitPath => "millennium_contract_book.png".CardImagePath();
    public override string BetaPortraitPath => "millennium_contract_book.png".CardImagePath();
    public override int MonsterMaxHp => BaseMaxHp;
    private const int DrawReduction = 1;
    private int EnergyGain => DynamicVars.Energy.IntValue;

    public MillenniumContractBook() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
    {
        WithEnergy(2, 1);
        WithExplanations(
            KeywordExplanation("THERMALVORTEX-MONSTER"),
            EnergyExplanation());
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        await ResolveMonsterSummon(play);
    }

    public IEnumerable<ICyberCopyableEffect> CreateCyberCopyableEffects()
    {
        yield return new CyberContractBookEffect(EnergyGain, DrawReduction);
    }

    public Task AfterMonsterEnteredFieldResolved(
        PlayerChoiceContext ctx,
        MonsterFieldEnterEvent enterEvent) => CyberDevourState.SynchronizePersistentEffects(ctx, this);

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public class SinkingLand : MainDeckCard
{
    public override string CustomPortraitPath => "sinking_land.png".BigCardImagePath();
    public override string PortraitPath => "sinking_land.png".CardImagePath();
    public override string BetaPortraitPath => "sinking_land.png".CardImagePath();
    private int EnergyAmount => DynamicVars.Energy.IntValue;

    public SinkingLand() : base(0, CardType.Power, CardRarity.Uncommon, TargetType.Self)
    {
        WithCards(2, 0);
        WithEnergy(2, 1);
    }

    protected override bool IsPlayable =>
        base.IsPlayable && (Owner is null || HasRemovableSlot());

    private bool HasRemovableSlot() =>
        Owner?.PlayerCombatState is not null && MonsterFieldService.GetDisplayCapacity(Owner) > 0;

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        // Auto-play may bypass IsPlayable. Placement projections are not real
        // slots and cannot be spent for cards or energy.
        if (!HasRemovableSlot())
            return;

        var owner = Owner;
        var creature = owner.Creature;
        var isCombatValid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        if (!isCombatValid())
            return;

        var previousLoss = creature.GetPower<SinkingLandPower>()?.Amount ?? 0;
        await ThermalVortexCommandCompat.ApplyPower<SinkingLandPower>(ctx, creature, 1, creature, this, false);
        if (!isCombatValid() || (creature.GetPower<SinkingLandPower>()?.Amount ?? 0) <= previousLoss)
            return;

        await MonsterFieldHealthService.EnforceCapacity(ctx, owner, this);
        if (!isCombatValid())
            return;

        await CardPileCmd.Draw(ctx, 2, owner, false);
        if (isCombatValid())
            await PlayerCmd.GainEnergy(EnergyAmount, owner);
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public class DimensionalExpansion : MainDeckCard
{
    public override string CustomPortraitPath => "dimensional_expansion.png".BigCardImagePath();
    public override string PortraitPath => "dimensional_expansion.png".CardImagePath();
    public override string BetaPortraitPath => "dimensional_expansion.png".CardImagePath();

    public DimensionalExpansion() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self)
    {
        WithCostUpgradeBy(-1);
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        await ThermalVortexCommandCompat.ApplyPower<DimensionalExpansionPower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
    }
}

public class OverloadedSummonSlot : MainDeckCard
{
    public override string CustomPortraitPath => "overloaded_summon_slot.png".BigCardImagePath();
    public override string PortraitPath => "overloaded_summon_slot.png".CardImagePath();
    public override string BetaPortraitPath => "overloaded_summon_slot.png".CardImagePath();
    private int Slots => UpgradeVarValue("Slots");

    public OverloadedSummonSlot() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
    {
        WithUpgradeVar("Slots", 2, 2);
        WithKeyword(CardKeyword.Retain, UpgradeType.Add);
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var slots = Slots;
        var power = await ThermalVortexCommandCompat.ApplyPower<OverloadedSummonSlotPower>(
            ctx, Owner.Creature, slots, Owner.Creature, this, false);
        power?.RegisterGrant(slots);
    }

    protected override void AddExtraArgsToDescription(LocString locString)
    {
        base.AddExtraArgsToDescription(locString);
        locString.Add("DestroySlots", OverloadedSummonSlotPower.SlotsToDestroyAtTurnEnd);
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public class ProtectCore : MainDeckCard
{
    public override string CustomPortraitPath => "protect_core.png".BigCardImagePath();
    public override string PortraitPath => "protect_core.png".CardImagePath();
    public override string BetaPortraitPath => "protect_core.png".CardImagePath();

    public ProtectCore() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self)
    {
        WithKeyword(CardKeyword.Retain, UpgradeType.Add);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override bool IsPlayable =>
        base.IsPlayable && (Owner is null || SharedMonsterField.GetMonsters(Owner).Count > 0);

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var selected = await CardSelectionHelper.ChooseOne(
            ctx,
            Owner,
            SharedMonsterField.GetMonsters(Owner).ToList(),
            "THERMALVORTEX-PROTECT_CORE.selectionPrompt",
            false);
        if (selected is null)
            return;

        var order = SharedMonsterField.GetMonsters(Owner).ToList();
        if (order.Remove(selected))
        {
            order.Insert(0, selected);
            await SharedMonsterField.Reorder(Owner, order, ctx);
        }
    }

    protected override void OnUpgrade() => ConstructedUpgrade();
}

public class SharedFate : MainDeckCard
{
    public override string CustomPortraitPath => "shared_fate.png".BigCardImagePath();
    public override string PortraitPath => "shared_fate.png".CardImagePath();
    public override string BetaPortraitPath => "shared_fate.png".CardImagePath();

    public SharedFate() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self)
    {
        WithCostUpgradeBy(-1);
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"));
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        await ThermalVortexCommandCompat.ApplyPower<SharedFatePower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
    }
}
