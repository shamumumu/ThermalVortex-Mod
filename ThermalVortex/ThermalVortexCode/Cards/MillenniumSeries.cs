using BaseLib.Utils;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Commands;
using ThermalVortex.ThermalVortexCode.RewardPools;

namespace ThermalVortex.ThermalVortexCode.Cards;

// Series membership follows canonical Chinese names containing "千年",
// independent of the current display language.
public interface IMillenniumCard;

public interface IMillenniumMonster;

public interface IMillenniumPower;

public abstract class SealedMillenniumPieceCard(int cost, CardType type, CardRarity rarity, TargetType target) :
    MonsterCard(cost, type, rarity, target),
    IMillenniumCard,
    IMillenniumMonster,
    ICyberCopyableEffectProvider
{
    public override int MaxUpgradeLevel => 0;
    public abstract MillenniumPieceSummonEffectKind SummonEffectKind { get; }

    public IEnumerable<ICyberCopyableEffect> CreateCyberCopyableEffects()
    {
        yield return new MillenniumPieceInheritedEffect(SummonEffectKind);
    }

    // Legacy upgraded pieces use the new single version, including Exhaust.
    protected override void AfterDeserialized()
    {
        base.AfterDeserialized();
        if (CurrentUpgradeLevel > 0)
            CardCmd.Downgrade(this);
        AddKeyword(CardKeyword.Exhaust);
    }

    public override Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel source) =>
        ExodiaTorso.TryResolveVictoryForCurrentPile(card);
}

internal static class MillenniumSeries
{
    private static readonly Type[] SealedPieceTypes =
    [
        typeof(ExodiaLeftArm),
        typeof(ExodiaRightArm),
        typeof(ExodiaLeftLeg),
        typeof(ExodiaRightLeg),
        typeof(ExodiaTorso)
    ];

    internal static int CountTotal(Player player) =>
        CountMillenniumCardsInHand(player)
        + CountMillenniumMonstersOnField(player)
        + CountMillenniumPowerInstances(player?.Creature);

    // Deck and smithing previews have an owner, but no combat hand pile.
    internal static int CountMillenniumCardsInHand(Player player) =>
        player?.PlayerCombatState is null
            ? 0
            : CardPile.GetCards(player, PileType.Hand).Count(IsMillenniumCard);

    internal static int CountMillenniumMonstersOnField(Player player) =>
        SharedMonsterField.GetMonsters(player).Count(IsMillenniumMonster);

    // Each active Power instance counts once; its Amount does not multiply it.
    internal static int CountMillenniumPowerInstances(MegaCrit.Sts2.Core.Entities.Creatures.Creature owner) =>
        owner?.Powers?.Count(power => power is IMillenniumPower) ?? 0;

    internal static bool IsMillenniumCard(CardModel card) =>
        MonsterIdentity.Matches<IMillenniumCard>(card)
        || IsSealedPieceId(card);

    internal static bool IsMillenniumMonster(CardModel card) =>
        MonsterIdentity.Matches<IMillenniumMonster>(card);

    internal static bool IsMillenniumFusionMaterial(Player summoner, CardModel card) =>
        IsMillenniumMonster(card)
        || (MonsterFieldService.IsFieldMonster(card)
            && summoner?.Creature?.GetPower<ExodiaRightLegPower>()?.Amount > 0);

    internal static async Task<CardModel> AddRandomSealedPieceToHand(Player player, AbstractModel source)
    {
        var card = CreateRandomSealedPiece(player);
        if (card is null)
            return null;

        // The newly created card belongs to the recipient. Generation hooks
        // credit the potion user. Native overflow goes to the recipient's discard.
        var creator = source is PotionModel potion ? potion.Owner : player;
        var added = await ThermalVortexCommandCompat.AddGeneratedCardToCombat(
            card, PileType.Hand, creator, CardPilePosition.Top);
        // SealedMillenniumPieceCard.AfterCardChangedPiles checks victory only on actual hand entry.
        return added.success ? added.cardAdded : null;
    }

    internal static CardModel CreateRandomSealedPiece(Player player)
    {
        if (player is null)
            return null;

        var model = GetSealedPieceModel(SelectRandom(player, SealedPieceTypes));
        return model is null ? null : player.Creature.CombatState.CreateCard(model, player);
    }

    internal static async Task<CardModel> AddChosenSealedPieceToHand(
        PlayerChoiceContext ctx,
        Player player,
        AbstractModel source)
    {
        var isValid = MonsterFieldService.CaptureMaterialUseValidity(player);
        if (!isValid())
            return null;

        // The selection helper binds owners to display models. Only the final
        // choice should register a card in the combat's collection.
        var models = SealedPieceTypes.Select(GetSealedPieceModel).ToArray();
        var choices = models.Select(model => model.ToMutable()).ToArray();

        var chosen = await CardSelectionHelper.ChooseOne(
            ctx, player, choices,
            "THERMALVORTEX-MILLENNIUM_PIECE_CHOICE.selectionPrompt",
            cancelable: false,
            sourceCard: source as CardModel);
        var index = Array.FindIndex(choices, candidate => ReferenceEquals(candidate, chosen));
        if (!isValid() || index < 0)
            return null;

        var card = player.Creature.CombatState.CreateCard(models[index], player);
        var added = await ThermalVortexCommandCompat.AddGeneratedCardToCombat(
            card, PileType.Hand, player, CardPilePosition.Top);
        return added.success ? added.cardAdded : null;
    }

    internal static IEnumerable<MonsterCard> MainRewardMonsters(Player player) =>
        RewardPoolCatalog.GetMainRewardCandidates(RewardPoolCardOrigin.ThermalVortex,
                player.RunState.CardMultiplayerConstraint == CardMultiplayerConstraint.MultiplayerOnly)
            .OfType<MonsterCard>()
            .Where(card => card.IsAllowedInRun(player.RunState));

    internal static CardModel CreateRandomMainDeckMonster(Player player)
    {
        if (player is null)
            return null;

        var rng = player.RunState?.Rng?.CombatCardGeneration;
        if (rng is null)
            return null;

        var candidates = MainRewardMonsters(player).ToArray();
        if (candidates.Length == 0)
            return null;

        return player.Creature.CombatState.CreateCard(rng.NextItem(candidates), player);
    }

    private static Type SelectRandom(Player player, IReadOnlyList<Type> types)
    {
        var rng = player?.RunState?.Rng?.CombatCardGeneration;
        if (rng is null || types.Count == 0)
            return null;

        return rng.NextItem(types);
    }

    internal static bool IsSealedPiece(CardModel card) =>
        SealedPieceTypes.Any(type => IsCardType(card, type));

    internal static bool IsCardType(CardModel card, Type type)
    {
        if (card is null || type is null)
            return false;

        if (MonsterIdentity.Matches(card, type))
            return true;

        var expected = GetSealedPieceModel(type);
        return expected is not null && card.Id.Entry == expected.Id.Entry;
    }

    private static CardModel GetSealedPieceModel(Type type) =>
        type == typeof(ExodiaLeftArm) ? ModelDb.Card<ExodiaLeftArm>()
        : type == typeof(ExodiaRightArm) ? ModelDb.Card<ExodiaRightArm>()
        : type == typeof(ExodiaLeftLeg) ? ModelDb.Card<ExodiaLeftLeg>()
        : type == typeof(ExodiaRightLeg) ? ModelDb.Card<ExodiaRightLeg>()
        : type == typeof(ExodiaTorso) ? ModelDb.Card<ExodiaTorso>()
        : null;

    private static bool IsSealedPieceId(CardModel card)
    {
        return IsSealedPiece(card);
    }
}
