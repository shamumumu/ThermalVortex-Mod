using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using ThermalVortex.ThermalVortexCode.CardInspection;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.CombatTutorial;

internal enum GlossaryCategory
{
    All,
    Field,
    ExtraDeck,
    Millennium,
    CyberDragon,
    Other,
    Native
}

internal sealed record GlossaryEntry(
    string Id, string Title, string Description, GlossaryCategory Category, string Example = null);

internal static partial class CombatGlossary
{
    internal static GlossaryEntry[] Read()
    {
        var modTerms = CardExplanationText.GetModKeywordKeys().Select(ReadModTerm);
        return modTerms.Concat(ReadNativeTerms()).Concat(ReadGuideNotes())
            .OrderBy(entry => entry.Title, LocManager.Instance.StringComparer)
            .ThenBy(entry => entry.Id, StringComparer.Ordinal)
            .ToArray();
    }

    internal static string CategoryTitle(GlossaryCategory category) => category switch
    {
        GlossaryCategory.All => TutorialText.Choose("全部", "All"),
        GlossaryCategory.Field => TutorialText.Choose("场地与素材", "Field and materials"),
        GlossaryCategory.ExtraDeck => TutorialText.Choose("额外牌组", "Extra Deck"),
        GlossaryCategory.Millennium => TutorialText.Choose("千年", "Millennium"),
        GlossaryCategory.CyberDragon => TutorialText.Choose("电子", "Cyber"),
        GlossaryCategory.Native => TutorialText.Choose("原版", "Base game"),
        _ => TutorialText.Choose("其他", "Other")
    };

    private static GlossaryEntry ReadModTerm(string key)
    {
        var title = new LocString("card_keywords", $"{key}.title");
        var description = new LocString("card_keywords", $"{key}.description");
        if (key == "THERMALVORTEX-MILLENNIUM_COUNT")
        {
            description.Add("HasCurrentMillenniumCount", false);
            description.Add("CurrentMillenniumCount", 0);
        }

        return new GlossaryEntry(key, title.GetFormattedText(), PlainText(description.GetFormattedText()),
            ModCategory(key), ModExample(key));
    }

    private static GlossaryCategory ModCategory(string key) => key switch
    {
        "THERMALVORTEX-MONSTER" or "THERMALVORTEX-MATERIAL" or "THERMALVORTEX-CONSUME_TRIGGER" =>
            GlossaryCategory.Field,
        "THERMALVORTEX-EXTRA_DECK" or "THERMALVORTEX-FUSION_MONSTER" or "THERMALVORTEX-FUSION_CARD"
            or "THERMALVORTEX-XYZ" or "THERMALVORTEX-FUSION_MATERIAL" => GlossaryCategory.ExtraDeck,
        "THERMALVORTEX-CYBER_MONSTER" or "THERMALVORTEX-DEVOUR" =>
            GlossaryCategory.CyberDragon,
        "THERMALVORTEX-SEALED_MILLENNIUM_PIECE" => GlossaryCategory.Millennium,
        _ when key.StartsWith("THERMALVORTEX-MILLENNIUM_", StringComparison.Ordinal) => GlossaryCategory.Millennium,
        _ => GlossaryCategory.Other
    };

    private static string ModExample(string key) => key switch
    {
        "THERMALVORTEX-MONSTER" => TutorialText.Choose(
            $"条件允许时，{ModelDb.Card<MonsterSwap>().Title}能交换两只怪兽的位置，改变哪只先承伤。",
            $"{ModelDb.Card<MonsterSwap>().Title} swaps two monsters on the field, which can change which monster takes damage first."),
        "THERMALVORTEX-MATERIAL" => TutorialText.Choose(
            $"{ModelDb.Card<ElderEntityNtss>().Title}作为素材使用时，可以对一名敌人造成伤害。",
            $"Using {ModelDb.Card<ElderEntityNtss>().Title} as material lets you deal damage to an enemy."),
        "THERMALVORTEX-FUSION_MATERIAL" => TutorialText.Choose(
            $"{ModelDb.Card<XyzSummon>().Title}从场上取素材，{ModelDb.Card<Detonation>().Title}要求两只怪兽。",
            $"{ModelDb.Card<XyzSummon>().Title} uses materials on the field. {ModelDb.Card<Detonation>().Title} requires two monsters."),
        "THERMALVORTEX-CONSUME_TRIGGER" => TutorialText.Choose(
            $"{ModelDb.Card<CircuitTalismanBeast>().Title}在被消耗时获得格挡。",
            $"You gain Block when {ModelDb.Card<CircuitTalismanBeast>().Title} is Exhausted."),
        "THERMALVORTEX-NEGATE" => TutorialText.Choose(
            $"{ModelDb.Card<InfiniteImpermanence>().Title}会无效指定的敌人行动。其他无效牌的触发时机看各自卡面。",
            $"{ModelDb.Card<InfiniteImpermanence>().Title} negates the enemy action named on its card. Check other cards for their own timing."),
        "THERMALVORTEX-REFLECT" => TutorialText.Choose(
            $"{ModelDb.Card<MirrorForce>().Title}会反弹本回合所有敌人的攻击。",
            $"{ModelDb.Card<MirrorForce>().Title} reflects enemy attacks this turn."),
        "THERMALVORTEX-CONTROL" => TutorialText.Choose(
            $"{ModelDb.Card<Relinquished>().Title}可以控制一只敌方仆从。",
            $"{ModelDb.Card<Relinquished>().Title} can take control of an enemy minion."),
        _ => null
    };

    private static IEnumerable<GlossaryEntry> ReadGuideNotes()
    {
        yield return new("guide-monster-access", TutorialText.Choose("从弃牌堆取回怪兽", "Recovering a monster"),
            TutorialText.Choose(
                $"{ModelDb.Card<MonsterReborn>().Title}把弃牌堆的一张怪兽加入手牌，使它本回合费用为 0。通常还要打出这张怪兽，才能再次上场。",
                $"{ModelDb.Card<MonsterReborn>().Title} brings a monster from the discard pile into your hand, where it costs 0 this turn. Play that monster to put it back on the field."),
            GlossaryCategory.Field);
        yield return new("guide-copy", TutorialText.Choose("完整复制", "Full copy"),
            TutorialText.Choose(
                $"{ModelDb.Card<ChaosPhantom>().Title}选择弃牌堆里的一只怪兽，复制它的形态和效果上场。被选的原牌留在弃牌堆。",
                $"{ModelDb.Card<ChaosPhantom>().Title} enters the field with the form and effects of a monster you choose in your discard pile. The original card stays in the discard pile."),
            GlossaryCategory.Other);
        yield return new("guide-ra", TutorialText.Choose("翼神龙形态", "Ra forms"),
            TutorialText.Choose(
                "怪兽位填满时，可以用场上全部怪兽融合召唤球形体。球形体和不死鸟如果留到下个己方回合开始，会依次变为不死鸟、拉之翼神龙。",
                "With a full field, you can use all your monsters there to summon Sphere Mode. If Sphere Mode or Phoenix is still on the field at the start of your next turn, it changes into Phoenix or Ra, respectively."),
            GlossaryCategory.Other);
    }

    private static IEnumerable<GlossaryEntry> ReadNativeTerms()
    {
        CardKeyword[] keywords = [CardKeyword.Exhaust, CardKeyword.Retain, CardKeyword.Ethereal, CardKeyword.Innate];
        foreach (var keyword in keywords)
            yield return FromTip((HoverTip)HoverTipFactory.FromKeyword(keyword));

        yield return FromLoc("static_hover_tips", "BLOCK");
        yield return FromLoc("static_hover_tips", "ENERGY");
        yield return FromTip((HoverTip)HoverTipFactory.FromPower<StrengthPower>(null));
        yield return FromTip((HoverTip)HoverTipFactory.FromPower<VulnerablePower>(null));
        yield return FromTip((HoverTip)HoverTipFactory.FromPower<IntangiblePower>(null));
    }

    private static GlossaryEntry FromLoc(string table, string key) => new(
        key, new LocString(table, $"{key}.title").GetFormattedText(),
        PlainText(new LocString(table, $"{key}.description").GetFormattedText()), GlossaryCategory.Native);

    private static GlossaryEntry FromTip(HoverTip tip) =>
        new(tip.Id, PlainText(tip.Title), PlainText(tip.Description), GlossaryCategory.Native);

    private static string PlainText(string value) => FormattingTags().Replace(value, string.Empty);

    [GeneratedRegex(@"\[/?[a-zA-Z]+(?:=[^\]\r\n]*)?\]")]
    private static partial Regex FormattingTags();
}
