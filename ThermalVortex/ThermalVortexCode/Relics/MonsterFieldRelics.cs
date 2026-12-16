using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.ValueProps;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Relics;

public class RadiantStage : ThermalVortexRelic, IMonsterStageRelic
{
    protected override string RelicIconFileName => "radiant_stage.png";
    protected override string RelicIconOutlineFileName => "radiant_stage_outline.png";
    public override RelicRarity Rarity => RelicRarity.Uncommon;
}

public class GoddessSkirt : ThermalVortexRelic, IMonsterSummonRelic
{
    protected override string RelicIconFileName => "goddess_skirt.png";
    protected override string RelicIconOutlineFileName => "goddess_skirt_outline.png";
    public override RelicRarity Rarity => RelicRarity.Shop;

    internal static int EffectMaterials(XyzMonsterCard card) =>
        card.SummonedEffectMaterialCount
        ?? EffectMaterials(card, Math.Clamp(card.Materials, card.MinimumMaterials, card.MaximumMaterials));

    internal static int EffectMaterials(XyzMonsterCard card, int actualMaterials)
    {
        return actualMaterials < int.MaxValue && MonsterSummonEffects.HasActiveRelic<GoddessSkirt>(card.ExplanationOwner)
            ? actualMaterials + 1
            : actualMaterials;
    }

    Task IMonsterSummonRelic.AfterMonsterSummoned(PlayerChoiceContext ctx, CardModel card)
    {
        // Every fusion has a material snapshot, including fixed-effect monsters.
        // Only the six consumers of X use this bonus. Never animate a preview,
        // an old snapshot on re-entry or a replay at the centre of the field.
        if (card is XyzMonsterCard { IsResolvingAuthorizedExtraDeckSummon: true,
                SummonedEffectMaterialCount: int effective } summon
            && summon is (ChimeratechOverdragon or CyberEndDragon or DivineArsenalFurnaceGod
                or DormantMagneticFieldBeast or EvilExodia or ExodiaGuardian)
            && ReferenceEquals(Owner, summon.Owner) && effective - 1 == summon.Materials)
        {
            DuelBlessingVfx.Play(this, fusion: summon);
        }
        return Task.CompletedTask;
    }
}

public class TrueLight : ThermalVortexRelic, IMonsterSummonRelic
{
    protected override string RelicIconFileName => "true_light.png";
    protected override string RelicIconOutlineFileName => "true_light_outline.png";
    public override RelicRarity Rarity => RelicRarity.Common;

    public async Task AfterMonsterSummoned(PlayerChoiceContext ctx, CardModel card)
    {
        if (Owner.Creature is not { IsAlive: true, CombatState: { } combat })
            return;

        var enemies = combat.HittableEnemies.Where(enemy => enemy.IsAlive).ToArray();
        if (enemies.Length == 0)
            return;

        Flash();
        var target = Owner.RunState.Rng.CombatTargets.NextItem(enemies);
        DuelBlessingVfx.Play(this, target);
        await ThermalVortexCombatVfx.EffectDamageAsync(ctx, target, 3, ValueProp.Unpowered, Owner.Creature, null);
    }
}

public class EternalSoul : ThermalVortexRelic, IMonsterSummonRelic
{
    protected override string RelicIconFileName => "eternal_soul.png";
    protected override string RelicIconOutlineFileName => "eternal_soul_outline.png";
    public override RelicRarity Rarity => RelicRarity.Common;

    public async Task AfterMonsterSummoned(PlayerChoiceContext ctx, CardModel card)
    {
        if (CombatManager.Instance.IsOverOrEnding || Owner.Creature.IsDead)
            return;

        Flash();
        DuelBlessingVfx.Play(this, Owner.Creature);
        await ThermalVortexCommandCompat.GainBlock(Owner.Creature, 2, ValueProp.Unpowered, null, false);
    }
}

public class RisingMoonGift : ThermalVortexRelic, IMonsterSummonRelic
{
    private const int SummonsPerDraw = 3;
    private int _summons;

    protected override string RelicIconFileName => "rising_moon_gift.png";
    protected override string RelicIconOutlineFileName => "rising_moon_gift_outline.png";
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => true;
    public override int DisplayAmount => _summons;

    public override Task BeforeCombatStart()
    {
        SetSummons(0);
        return Task.CompletedTask;
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        SetSummons(0);
        return Task.CompletedTask;
    }

    public async Task AfterMonsterSummoned(PlayerChoiceContext ctx, CardModel card)
    {
        if (CombatManager.Instance.IsOverOrEnding || Owner.Creature.IsDead)
            return;

        SetSummons((_summons + 1) % SummonsPerDraw);
        DuelRelicVisuals.Pulse(this);
        if (_summons == 0)
        {
            Flash();
            await CardPileCmd.Draw(ctx, 1, Owner, false);
        }
    }

    private void SetSummons(int value)
    {
        _summons = value;
        InvokeDisplayAmountChanged();
    }
}
