using System.Reflection;
using System.Reflection.Emit;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.CardInspection;

internal static class PrimaryCardHoverTips
{
    private static readonly FieldInfo DescriptionField = AccessTools.Field(typeof(NCard), "_descriptionLabel");

    internal static IEnumerable<IHoverTip> ForCard(CardModel card, PileType pile, NCard renderedCard = null)
    {
        var tips = card.HoverTips;
        return card is ThermalVortexCard source ? Filter(source, pile, renderedCard, tips) : tips;
    }

    internal static IEnumerable<IHoverTip> Filter(
        ThermalVortexCard source,
        PileType pile,
        NCard renderedCard,
        IEnumerable<IHoverTip> tips)
    {
        // Read the same rendered branch the player sees. GetDescriptionForPile
        // is the fallback for surfaces that do not own an NCard, such as slots.
        var label = renderedCard is not null ? DescriptionField?.GetValue(renderedCard) as RichTextLabel : null;
        var visibleText = label?.Text;
        if (string.IsNullOrEmpty(visibleText))
            visibleText = source.GetDescriptionForPile(pile, source.CurrentTarget);

        var text = new CardExplanationText(visibleText);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = tips;
        if (renderedCard is not null && CardInspectionRegistry.CaptureDisplay(renderedCard).Mode == CardPreviewMode.Upgrade
            && source.IsUpgradable)
        {
            var upgraded = ThermalVortexGeneratedCards.ApplyUpgradeLevel(
                (CardModel)source.MutableClone(), source.CurrentUpgradeLevel + 1);
            // When the native preview paints the next upgrade on a base model,
            // the upgraded candidates can provide its labels and card names.
            candidates = upgraded.HoverTips.Concat(tips);
        }

        foreach (var tip in candidates)
        {
            if (tip is CardHoverTip card)
            {
                if ((text.Mentions(card) || source is ChaosPhantom && text.MentionsCopiedCard(card))
                    && seenIds.Add(tip.Id))
                    yield return tip;
            }
            else if (tip is HoverTip description && IsRulesTip(description))
            {
                if (text.Mentions(description) && seenIds.Add(tip.Id) && seenTitles.Add(description.Title))
                    yield return tip;
            }
            else if (seenIds.Add(tip.Id))
            {
                // Enchantments, afflictions and live card state are separate
                // from the glossary and retain their own native presentations.
                yield return tip;
            }
        }

        // Previously some directly printed words got their text only through a
        // dependency (for example, Fusion Monster on Fusion). Look up the
        // visible word itself so no definition can introduce another one.
        foreach (var key in CardExplanationText.GetModKeywordKeys())
        {
            var title = new LocString("card_keywords", $"{key}.title").GetFormattedText();
            if (text.Mentions(title) && seenTitles.Add(title))
                yield return ThermalVortexCard.KeywordTip(key, source.ExplanationOwner);
        }
    }

    private static bool IsRulesTip(HoverTip tip) =>
        tip.Id.Contains("card_keywords.", StringComparison.Ordinal)
        || tip.Id.Contains("static_hover_tips.BLOCK.title", StringComparison.Ordinal)
        || tip.Id.Contains("static_hover_tips.ENERGY.title", StringComparison.Ordinal)
        || tip.CanonicalModel is PowerModel;
}

[HarmonyPatch(typeof(NHoverTipSet), "CreateAndRegister", typeof(Control), typeof(IEnumerable<IHoverTip>))]
internal static class PrimaryRenderedCardHoverTipsPatch
{
    private static readonly FieldInfo InspectedCardField =
        AccessTools.Field(typeof(NInspectCardScreen), "_card");
    private static readonly FieldInfo MerchantCardField =
        AccessTools.Field(typeof(NMerchantCard), "_cardNode");

    private static void Prefix(Control __0, ref IEnumerable<IHoverTip> __1)
    {
        var view = __0 switch
        {
            NCardHolder holder => holder.CardNode,
            NInspectCardScreen screen => InspectedCardField?.GetValue(screen) as NCard,
            NMerchantCard shop => MerchantCardField?.GetValue(shop) as NCard,
            NCard card => card,
            _ => null
        };
        if (view is not null && GodotObject.IsInstanceValid(view) && view.Visibility == ModelVisibility.Visible
            && view.Model is ThermalVortexCard model)
            __1 = PrimaryCardHoverTips.Filter(model, view.DisplayingPile, view, __1);
    }
}

[HarmonyPatch(typeof(NMultiplayerPlayerIntentHandler), "RefreshHoverTips")]
internal static class PrimaryRemoteCardHoverTipsPatch
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var cardTips = AccessTools.PropertyGetter(typeof(CardModel), nameof(CardModel.HoverTips));
        var replacement = AccessTools.Method(typeof(PrimaryRemoteCardHoverTipsPatch), nameof(GetCardTips));
        // There are separate native segments for the card in play and the card
        // being considered. Relic and potion segments use their own getters.
        if (code.Count(instruction => instruction.Calls(cardTips)) != 2)
            return code;

        foreach (var instruction in code.Where(instruction => instruction.Calls(cardTips)))
        {
            instruction.opcode = OpCodes.Call;
            instruction.operand = replacement;
        }

        return code;
    }

    private static IEnumerable<IHoverTip> GetCardTips(CardModel card) =>
        card is ThermalVortexCard ? PrimaryCardHoverTips.ForCard(card, card.Pile?.Type ?? PileType.None) : card.HoverTips;
}
