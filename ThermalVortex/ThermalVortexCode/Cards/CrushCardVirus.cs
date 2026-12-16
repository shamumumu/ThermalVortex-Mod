using BaseLib.Utils;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Cards;

public class CrushCardVirus : MainDeckCard
{
    public override string CustomPortraitPath => "crush_card_virus.png".BigCardImagePath();
    public override string PortraitPath => "crush_card_virus.png".CardImagePath();
    public override string BetaPortraitPath => "crush_card_virus.png".CardImagePath();

    public CrushCardVirus() : base(1, CardType.Skill, CardRarity.Rare, TargetType.AllEnemies)
    {
        WithExplanations(KeywordExplanation("THERMALVORTEX-MONSTER"), NativeKeywordExplanation(CardKeyword.Exhaust));
    }

    protected override bool IsPlayable =>
        base.IsPlayable && (Owner is null || SharedMonsterField.GetMonsters(Owner).Count > 0);

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        var owner = Owner;
        var monsters = SharedMonsterField.GetMonsters(owner);
        if (monsters.Count == 0)
            return;

        var isValid = MonsterFieldService.CaptureMaterialUseValidity(owner);
        var choice = await CardSelectionHelper.ChooseManyWithBack(ctx, owner, monsters,
            "THERMALVORTEX-CRUSH_CARD_VIRUS.selectionPrompt", 1, CurrentUpgradeLevel > 0 ? monsters.Count : 1,
            allowBack: false, requireManualConfirmation: CurrentUpgradeLevel > 0, sourceCard: this);
        if (!choice.Confirmed || !isValid())
            return;

        var payments = choice.Selection.Select(card => (Card: card, Controller: card.Owner,
            IsCurrent: MonsterFieldHealthService.CaptureFieldIncarnation(card),
            Life: GetMaximumHealthTotal([card]))).ToArray();
        var enemies = owner.Creature.CombatState.HittableEnemies.ToList();
        var hpLoss = 0;
        foreach (var payment in payments)
        {
            bool CanPay() => isValid() && payment.IsCurrent() && ReferenceEquals(payment.Card.Owner, payment.Controller)
                && SharedMonsterField.Contains(owner, payment.Controller);
            if (await MonsterFieldService.TryPayMaterial(ctx, payment.Card, PileType.Exhaust, this,
                MonsterFieldLeaveReason.Exhaust, CanPay, isValid))
                hpLoss += payment.Life;
        }

        if (hpLoss > 0 && isValid())
            await ThermalVortexCombatVfx.LifeLossDamageAsync(ctx, this, play, enemies, hpLoss);
    }

    internal static int GetMaximumHealthTotal(IEnumerable<CardModel> monsters) =>
        monsters.Sum(card =>
        {
            var health = MonsterFieldHealthService.PeekHealth(card);
            return Math.Max(0, health.IsValid ? health.MaxHp : MonsterFieldHealthService.GetInitialMaxHp(card));
        });

    protected override void OnUpgrade() => ConstructedUpgrade();
}
