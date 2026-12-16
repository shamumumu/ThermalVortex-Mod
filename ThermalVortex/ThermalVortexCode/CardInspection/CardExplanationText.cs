using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;

namespace ThermalVortex.ThermalVortexCode.CardInspection;

internal sealed partial class CardExplanationText
{
    private const string KeywordTable = "card_keywords";
    private const string ModPrefix = "THERMALVORTEX-";
    private const string TitleSuffix = ".title";

    private static readonly IReadOnlyDictionary<string, string[]> Aliases =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Monster"] = ["Monsters"],
            ["Material"] = ["Materials"],
            ["Fusion Card"] = ["Fusion Cards"],
            ["Fusion Material"] = ["Fusion Materials"],
            ["Negate"] = ["Negated"],
            ["Control"] = ["Controlled"],
            ["Devour"] = ["Devours"],
            ["Cyber Monster"] = ["Cyber Monsters"],
            ["Millennium Card"] = ["Millennium Cards"],
            ["Millennium Monster"] = ["Millennium Monsters"],
            ["Millennium-Sealed Piece"] = ["Millennium-Sealed Pieces"],
            ["Exhaust"] = ["Exhausted", "Exhausting"],
            ["Cyber Dragon"] = ["Cyber Dragons"],
            ["Cyber Larva"] = ["Cyber Larvae"],
            ["The Winged Dragon of Ra - Phoenix"] = ["Immortal Phoenix", "The Winged Dragon of Ra - Immortal Phoenix"],
            ["拉之翼神龙-不死鸟"] = ["不死鸟"]
        };

    private readonly HashSet<string> _goldTerms;
    private readonly string _description;

    internal CardExplanationText(string description)
    {
        _description = description ?? string.Empty;
        _goldTerms = GoldTag().Matches(_description)
            .Select(match => OtherTag().Replace(match.Groups[1].Value, string.Empty).Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal static IEnumerable<string> GetModKeywordKeys()
    {
        var table = LocManager.Instance?.GetTable(KeywordTable);
        if (table is null)
            yield break;

        foreach (var entry in table.Keys)
        {
            if (!entry.StartsWith(ModPrefix, StringComparison.Ordinal)
                || !entry.EndsWith(TitleSuffix, StringComparison.Ordinal))
                continue;

            var key = entry[..^TitleSuffix.Length];
            if (key != "THERMALVORTEX-SANITY" && table.HasEntry($"{key}.description"))
                yield return key;
        }
    }

    internal bool Mentions(IHoverTip tip) => tip switch
    {
        CardHoverTip card => MentionsCard(card),
        HoverTip text => Mentions(text.Title)
            || text.Id.Contains("static_hover_tips.ENERGY.title", StringComparison.Ordinal)
            && MentionsEnergy,
        _ => false
    };

    internal bool Mentions(string title) =>
        !string.IsNullOrEmpty(title) && (_goldTerms.Contains(title)
            || Aliases.TryGetValue(title, out var spellings) && spellings.Any(_goldTerms.Contains));

    internal bool MentionsEnergy => Mentions(new LocString("static_hover_tips", "ENERGY.title").GetFormattedText())
        || EnergyIcon().IsMatch(_description);

    internal bool MentionsCopiedCard(CardHoverTip tip)
    {
        var title = tip.Card.Title;
        // Chaos Phantom's existing "Copied:" line prints the actual name as
        // plain text. Match the full value instead of searching inside names.
        return Mentions(title) || _description.Split('\n').Any(line =>
            line.TrimEnd().EndsWith($": {title}", StringComparison.Ordinal)
            || line.TrimEnd().EndsWith($"：{title}", StringComparison.Ordinal));
    }

    private bool MentionsCard(CardHoverTip tip)
    {
        var title = tip.Card.Title;
        if (Mentions(title))
            return true;

        var baseTitle = tip.Card.TitleLocString.GetFormattedText();
        // An unqualified card name can describe an identity while its related
        // preview still follows the source's existing upgrade rule.
        if (Mentions(baseTitle))
            return true;

        if (!Aliases.TryGetValue(baseTitle, out var spellings) || !title.StartsWith(baseTitle, StringComparison.Ordinal))
            return false;

        var upgradeSuffix = title[baseTitle.Length..];
        return spellings.Any(spelling => _goldTerms.Contains(spelling + upgradeSuffix));
    }

    [GeneratedRegex(@"\[gold\](.*?)\[/gold\]", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex GoldTag();

    [GeneratedRegex(@"\[[^\]]+\]")]
    private static partial Regex OtherTag();

    [GeneratedRegex(@"\[img[^\]]*\][^\[]*energy", RegexOptions.IgnoreCase)]
    private static partial Regex EnergyIcon();
}
