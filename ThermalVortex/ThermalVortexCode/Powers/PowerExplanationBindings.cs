using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using ThermalVortex.ThermalVortexCode.CardInspection;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.Powers;

internal static class PowerExplanationBindings
{
    internal static IEnumerable<IHoverTip> Create(ThermalVortexPower power, string visibleDescription)
    {
        var text = new CardExplanationText(visibleDescription);
        foreach (var key in CardExplanationText.GetModKeywordKeys())
        {
            var title = new LocString("card_keywords", $"{key}.title").GetFormattedText();
            if (text.Mentions(title))
                yield return ThermalVortexCard.KeywordTip(key, power.IsMutable ? power.Owner?.Player : null);
        }

        foreach (var tip in NativeTips(power, text).Concat(CardPreviews(power).Where(text.Mentions)))
            yield return tip;
    }

    private static IEnumerable<IHoverTip> NativeTips(ThermalVortexPower power, CardExplanationText text)
    {
        if (text.Mentions(new LocString("card_keywords", "EXHAUST.title").GetFormattedText()))
            yield return HoverTipFactory.FromKeyword(CardKeyword.Exhaust);
        if (text.Mentions(new LocString("card_keywords", "RETAIN.title").GetFormattedText()))
            yield return HoverTipFactory.FromKeyword(CardKeyword.Retain);
        if (text.Mentions(new LocString("static_hover_tips", "BLOCK.title").GetFormattedText()))
            yield return HoverTipFactory.Static(StaticHoverTip.Block, []);
        if (text.Mentions(ModelDb.Power<StrengthPower>().Title.GetFormattedText()))
            yield return HoverTipFactory.FromPower<StrengthPower>(null);
        if (text.Mentions(ModelDb.Power<VulnerablePower>().Title.GetFormattedText()))
            yield return HoverTipFactory.FromPower<VulnerablePower>(null);
        if (text.Mentions(ModelDb.Power<IntangiblePower>().Title.GetFormattedText()))
            yield return HoverTipFactory.FromPower<IntangiblePower>(null);
        if (text.MentionsEnergy)
            yield return HoverTipFactory.ForEnergy(power);
    }

    private static IEnumerable<IHoverTip> CardPreviews(ThermalVortexPower power)
    {
        switch (power)
        {
            case GoldSarcophagusReturnPower { SealedCard: { } card }:
                // Preserve this cabinet's actual card state, but isolate the
                // dynamic-variable preview writes made by the native card UI.
                yield return new CardHoverTip((CardModel)card.MutableClone());
                break;
            case CyberBeaconPower beacon:
                yield return Preview<CyberDragon>(power.IsMutable && beacon.GenerateUpgradedDragon ? 1 : 0);
                break;
            case CyberScrapYardPower scrapYard:
                yield return Preview<CyberDragon>(power.IsMutable && scrapYard.GenerateUpgradedDragon ? 1 : 0);
                break;
            case CyberDragonHerzPower herz:
                foreach (var upgraded in PreviewStates(power, herz.GeneratedDragonUpgradeStates))
                    yield return Preview<CyberDragon>(upgraded ? 1 : 0);
                break;
            case ToyBoxPower toyBox:
                foreach (var upgraded in PreviewStates(power, toyBox.GeneratedTokenUpgradeStates))
                    yield return Preview<ToyBoxToken>(upgraded ? 1 : 0);
                break;
            case CyberRevolutionSystemPower:
                // This rule changes all Cyber Larvae; it does not generate a
                // card or restrict the affected cards to a particular upgrade.
                yield return Preview<CyberLarva>();
                break;
            case RaTransitionPower transition:
                var hasPhoenix = power.IsMutable && transition.HasPhoenixTransition;
                var hasRa = power.IsMutable && transition.HasRaTransition;
                // Match SelectDescriptionKey: canonical and unbound instances
                // use the default description containing both transitions.
                var showBoth = !hasPhoenix && !hasRa;
                if (hasPhoenix || showBoth)
                {
                    var levels = power.IsMutable ? transition.SpherePreviewUpgradeLevels : [];
                    foreach (var level in levels.DefaultIfEmpty(0).Distinct())
                        yield return Preview<WingedDragonOfRaSphereMode>(level);
                }
                yield return Preview<WingedDragonOfRaPhoenix>();
                if (hasRa || showBoth)
                    yield return Preview<WingedDragonOfRa>();
                break;
        }
    }

    private static IEnumerable<bool> PreviewStates(ThermalVortexPower power, IReadOnlyList<bool> states) =>
        power.IsMutable ? states.DefaultIfEmpty(false).Distinct() : [false];

    private static IHoverTip Preview<T>(int upgradeLevel = 0) where T : CardModel
    {
        // Upgrade a detached display card; never register it in combat or
        // invoke a generation/summon hook just to show an explanation.
        var preview = ThermalVortexGeneratedCards.ApplyUpgradeLevel(
            (T)ModelDb.Card<T>().ToMutable(), upgradeLevel);
        return new CardHoverTip(preview);
    }
}

[HarmonyPatch(typeof(PowerModel), nameof(PowerModel.HoverTips), MethodType.Getter)]
internal static class PrimaryPowerHoverTipsPatch
{
    private static void Postfix(PowerModel __instance, ref IEnumerable<IHoverTip> __result)
    {
        if (__instance is not ThermalVortexPower power || __result.FirstOrDefault() is not HoverTip primary)
            return;

        // The first native tip already contains the correct ordinary, smart,
        // or remote description, including all state-dependent arguments.
        __result = IHoverTip.RemoveDupes(__result.Concat(PowerExplanationBindings.Create(power, primary.Description)));
    }
}
