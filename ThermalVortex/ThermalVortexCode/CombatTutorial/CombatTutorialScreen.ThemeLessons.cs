using Godot;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.CombatTutorial;

internal sealed partial class CombatTutorialScreen
{
    private void BuildMillenniumLesson()
    {
        var intro = AddLessonIntro(_chapterDetail,
            "千年体系从五种封印部件开始", "Millennium starts with five sealed pieces");
        AddThemeText(intro,
            "部件留在手里时，可以给之后的千年卡带来额外收益。五种不同部件同时在手，可以直接赢得战斗。",
            "Pieces in hand can reward later Millennium plays. Hold all five different pieces at once to win the battle.");

        var pieces = AddLessonSection(_chapterDetail, "每种部件留在手里有什么用？", "What does each piece do in hand?");
        var hand = new HBoxContainer();
        hand.AddThemeConstantOverride("separation", 10);
        pieces.AddChild(hand);
        AddThemeCardTile(hand, ModelDb.Card<ExodiaLeftArm>(), TutorialText.Choose("左手", "Left Arm"), TutorialStyle.Accent,
            TutorialText.Choose("控牌", "Filter draws"));
        AddThemeCardTile(hand, ModelDb.Card<ExodiaRightArm>(), TutorialText.Choose("右手", "Right Arm"), TutorialStyle.Accent,
            TutorialText.Choose("抽牌", "Draw cards"));
        AddThemeCardTile(hand, ModelDb.Card<ExodiaTorso>(), TutorialText.Choose("躯干", "Torso"), TutorialStyle.Accent,
            TutorialText.Choose("保留部件", "Retain pieces"));
        AddThemeCardTile(hand, ModelDb.Card<ExodiaLeftLeg>(), TutorialText.Choose("左腿", "Left Leg"), TutorialStyle.Accent,
            TutorialText.Choose("获得能量", "Gain Energy"));
        AddThemeCardTile(hand, ModelDb.Card<ExodiaRightLeg>(), TutorialText.Choose("右腿", "Right Leg"), TutorialStyle.Accent,
            TutorialText.Choose("可以融合", "Fusion Summon"));
        AddThemeText(pieces,
            "把躯干留在手里，可以让包括它在内的部件跨回合保留。",
            "Keep the Torso in hand to Retain your pieces between turns, including the Torso itself.", TutorialStyle.Muted);

        var choice = AddLessonSection(_chapterDetail, "留在手里，还是现在打出？", "Keep the piece or play it now?");
        AddThemeText(choice,
            "接下来还有千年卡可打，或正在凑五种部件，就把它留在手里。",
            "Keep it if you have more Millennium cards to play or want to collect all five in hand.");
        AddThemeText(choice,
            "现在就需要它的召唤效果时，可以打出这块部件。部件上场后就离开手牌。",
            "Play it if you need its summon effect now. A summoned piece leaves your hand.");
        var keywords = AddLessonFlow(_chapterDetail);
        AddLessonKeyword(keywords, "THERMALVORTEX-SEALED_MILLENNIUM_PIECE", "被封印千年部件", "Millennium-Sealed Piece");
        AddLessonKeyword(keywords, "THERMALVORTEX-MILLENNIUM_UNIQUE_HAND", "唯一手牌持有", "Unique in Hand");
        AddLessonKeyword(keywords, "THERMALVORTEX-MILLENNIUM_COUNT", "千年计数", "Millennium Count");
    }

    private static void AddThemeCardTile(Container parent, CardModel card, string caption, Color accent,
        string description = null)
    {
        var frame = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        frame.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(
            TutorialStyle.Window, TutorialStyle.Border.Lerp(accent, 0.45f), 8, 10));
        parent.AddChild(frame);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 6);
        frame.AddChild(content);
        content.AddChild(CreateLessonPortrait(card, new Vector2(0, 144)));
        content.AddChild(GuideText(caption, 19, accent, centered: true));
        if (description is not null)
            content.AddChild(GuideText(description, 17, TutorialStyle.Text, centered: true));
    }

    private static void AddThemeText(Container parent, string chinese, string english, Color? color = null) =>
        parent.AddChild(GuideText(TutorialText.Choose(chinese, english), 19, color));
}
