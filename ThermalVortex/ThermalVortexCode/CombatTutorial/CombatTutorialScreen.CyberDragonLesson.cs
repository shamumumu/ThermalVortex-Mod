using Godot;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.CombatTutorial;

internal sealed partial class CombatTutorialScreen
{
    private static readonly Color CyberLessonAccent = new("83d4e1");

    private void BuildCyberDragonLesson()
    {
        var overview = AddComparison(_chapterDetail, 840, 28);
        var intro = AddLessonIntro(overview, "龙和虫怎么用？", "How do you use Dragons and Larvae?");
        intro.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        AddThemeText(intro,
            "很多电子卡会一起补充电子龙和电子虫。先看它们进了哪个牌堆，再决定用来融合，还是留给吞噬。",
            "Many Cyber cards generate Dragons and Larvae together. Check which piles they go to, then decide whether to use them for Fusion or save them for Devour.");

        var resources = new HBoxContainer { CustomMinimumSize = new Vector2(400, 0) };
        resources.AddThemeConstantOverride("separation", 12);
        overview.AddChild(resources);
        AddThemeCardTile(resources, ModelDb.Card<CyberDragon>(), TutorialText.Choose(
            "电子龙", "Cyber Dragon"), CyberLessonAccent);
        AddThemeCardTile(resources, ModelDb.Card<CyberLarva>(), TutorialText.Choose(
            "电子虫", "Cyber Larva"), CyberLessonAccent);

        var choices = AddComparison(_chapterDetail, 780);
        var fusion = AddLessonSection(AddCallout(choices), "用更多素材融合", "Fuse with more materials");
        AddThemeText(fusion,
            "有些融合怪兽会随素材数量提高生命和伤害。先看融合牌允许从哪里取素材，再看目标要求哪些怪兽。",
            "Some Fusion Monsters gain more HP and deal more damage with additional materials. Check where the Fusion card can take materials from and which monsters the target requires.");
        fusion.AddSpacer(false);
        AddLessonKeyword(fusion, "THERMALVORTEX-CYBER_MONSTER", "查阅「电子怪兽」", "Look up Cyber Monster");

        var growth = AddLessonSection(AddCallout(choices), "用吞噬养成一只怪兽", "Grow one monster with Devour");
        AddThemeText(growth,
            "给吞噬者留一只符合条件的怪兽。吞噬会消耗目标，把它的当前生命、最大生命、攻击力和可继承效果加给吞噬者。",
            "Save an eligible monster for Devour. Devouring Exhausts the target and gives the survivor its current HP, max HP, Attack, and supported effects.");
        growth.AddSpacer(false);
        AddLessonKeyword(growth, "THERMALVORTEX-DEVOUR", "查阅「吞噬」", "Look up Devour");
    }
}
