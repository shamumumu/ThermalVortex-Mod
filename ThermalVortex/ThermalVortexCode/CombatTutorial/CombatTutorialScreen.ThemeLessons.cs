using Godot;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.CombatTutorial;

internal sealed partial class CombatTutorialScreen
{
    private void BuildMillenniumLesson()
    {
        _chapterDetail.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "千年体系从五种封印部件开始", "Millennium starts with five sealed pieces"), 28, TutorialStyle.Bright));
        AddThemeText(_chapterDetail,
            "部件留在手里时，可以给之后的千年卡带来额外收益。五种不同部件同时在手，可以直接赢得战斗。",
            "Pieces in hand can reward later Millennium plays. Hold all five different pieces at once to win the battle.");

        var choice = AddLessonSection(_chapterDetail, "留在手里，还是现在打出？", "Keep the piece or play it now?");
        AddThemeText(choice,
            "接下来还有千年卡可打，或正在凑五种部件，就把它留在手里。",
            "Keep it if you have more Millennium cards to play or want to collect all five in hand.", TutorialStyle.Accent);
        AddThemeText(choice,
            "现在就需要它的召唤效果时，可以打出这块部件。部件上场后就离开手牌。",
            "Play it if you need its summon effect now. A summoned piece leaves your hand.");

        var pieces = AddLessonSection(_chapterDetail, "每种部件留在手里有什么用？", "What does each piece do in hand?");
        var hand = AddLessonFlow(pieces);
        hand.Alignment = FlowContainer.AlignmentMode.Center;
        const float pieceWidth = 140;
        AddThemeCardTile(hand, ModelDb.Card<ExodiaLeftArm>(), TutorialText.Choose("左手", "Left Arm"), TutorialStyle.Accent,
            TutorialText.Choose("控牌", "Filter draws"), pieceWidth);
        AddThemeCardTile(hand, ModelDb.Card<ExodiaRightArm>(), TutorialText.Choose("右手", "Right Arm"), TutorialStyle.Accent,
            TutorialText.Choose("抽牌", "Draw cards"), pieceWidth);
        AddThemeCardTile(hand, ModelDb.Card<ExodiaTorso>(), TutorialText.Choose("躯干", "Torso"), TutorialStyle.Accent,
            TutorialText.Choose("保留部件", "Retain pieces"), pieceWidth);
        AddThemeCardTile(hand, ModelDb.Card<ExodiaLeftLeg>(), TutorialText.Choose("左腿", "Left Leg"), TutorialStyle.Accent,
            TutorialText.Choose("获得能量", "Gain Energy"), pieceWidth);
        AddThemeCardTile(hand, ModelDb.Card<ExodiaRightLeg>(), TutorialText.Choose("右腿", "Right Leg"), TutorialStyle.Accent,
            TutorialText.Choose("可以融合", "Fusion Summon"), pieceWidth);
        AddThemeText(pieces,
            "把躯干留在手里，可以让包括它在内的部件跨回合保留。",
            "Keep the Torso in hand to Retain your pieces between turns, including the Torso itself.");
        var keywords = AddLessonFlow(_chapterDetail);
        AddLessonKeyword(keywords, "THERMALVORTEX-SEALED_MILLENNIUM_PIECE", "被封印千年部件", "Millennium-Sealed Piece");
        AddLessonKeyword(keywords, "THERMALVORTEX-MILLENNIUM_UNIQUE_HAND", "唯一手牌持有", "Unique in Hand");
        AddLessonKeyword(keywords, "THERMALVORTEX-MILLENNIUM_COUNT", "千年计数", "Millennium Count");
    }

    private static void AddThemeCardTile(HFlowContainer parent, CardModel card, string caption, Color accent,
        string description = null, float portraitWidth = 216)
    {
        var frame = new PanelContainer
        {
            CustomMinimumSize = new Vector2(portraitWidth + 20, 0),
            SizeFlagsHorizontal = portraitWidth < 160 ? SizeFlags.ShrinkCenter : SizeFlags.ExpandFill
        };
        frame.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(
            TutorialStyle.Window, TutorialStyle.Border.Lerp(accent, 0.45f), 8, 10));
        parent.AddChild(frame);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 6);
        frame.AddChild(content);
        var portrait = CreateLessonPortrait(card, new Vector2(portraitWidth, Mathf.Ceil(portraitWidth * 0.76f)));
        portrait.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        content.AddChild(portrait);
        var label = TutorialStyle.Label(caption, 16, accent);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        content.AddChild(label);
        if (description is not null)
        {
            var details = TutorialStyle.Label(description, 17);
            if (portraitWidth < 160)
                details.HorizontalAlignment = HorizontalAlignment.Center;
            content.AddChild(details);
        }
    }

    private static void AddThemeText(Container parent, string chinese, string english, Color? color = null) =>
        parent.AddChild(TutorialStyle.Label(TutorialText.Choose(chinese, english), 19, color));
}
