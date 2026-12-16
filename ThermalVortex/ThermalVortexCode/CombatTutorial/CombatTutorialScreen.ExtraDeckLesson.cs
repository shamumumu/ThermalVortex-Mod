using Godot;
using MegaCrit.Sts2.Core.Models;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Extensions;

namespace ThermalVortex.ThermalVortexCode.CombatTutorial;

internal sealed partial class CombatTutorialScreen
{
    private void BuildExtraDeckLesson()
    {
        var magnet = ModelDb.Card<SectionPole>();
        var electrode = ModelDb.Card<InternalCombustion>();
        var fusion = ModelDb.Card<XyzSummon>();
        var detonation = ModelDb.Card<Detonation>();

        var summon = AddLessonSection(_chapterDetail, "导爆从哪里来？", "Where does Detonation come from?");
        summon.AddChild(TutorialStyle.Label(TutorialText.Choose(
            $"开局时，「{fusion.Title}」在主牌组里，{detonation.Title}在额外牌组里。点顶部的额外牌组，就能看到你拥有的融合怪兽。",
            $"You start with {fusion.Title} in your main deck and {detonation.Title} in your Extra Deck. Open the Extra Deck at the top of the screen to see which Fusion Monsters you own."), 19));

        var steps = AddLessonFlow(summon);
        var materials = AddExtraDeckStep(steps, TutorialText.Choose("场上的两只怪兽", "Two monsters on the field"),
            minimumWidth: 282);
        var portraits = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        portraits.AddThemeConstantOverride("separation", 8);
        materials.AddChild(portraits);
        var materialPortraitSize = new Vector2(126, 96);
        portraits.AddChild(CreateLessonPortrait(magnet, materialPortraitSize));
        portraits.AddChild(CreateLessonPortrait(electrode, materialPortraitSize));
        var materialNames = TutorialStyle.Label($"{magnet.Title} + {electrode.Title}", 17);
        materialNames.HorizontalAlignment = HorizontalAlignment.Center;
        materials.AddChild(materialNames);

        var command = AddExtraDeckStep(steps, TutorialText.Choose("打出「融合」", "Play Fusion"));
        AddSampleCard(command, fusion, new Vector2(152, 210));
        command.AddChild(TutorialStyle.Label(TutorialText.Choose("花 1 点能量 · 取场上的素材",
            "Spend 1 Energy · Use materials on the field"), 17));

        var result = AddExtraDeckStep(steps, TutorialText.Choose("导爆入场", "Detonation enters"));
        AddSampleCard(result, detonation, new Vector2(152, 210));
        result.AddChild(TutorialStyle.Label(TutorialText.Choose(
            $"左上角 {Detonation.RequiredMaterials} 表示素材数 · {Detonation.BaseMaxHp} 生命",
            $"{Detonation.RequiredMaterials} in the top left is the material count · {Detonation.BaseMaxHp} HP"), 17));
        summon.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "打出「融合」后，按提示选择导爆和素材。接着用导爆的效果攻击敌人，导爆留在场上也能替你承伤。",
            "Play Fusion, then choose Detonation and its materials when prompted. Detonation attacks an enemy and stays on the field to take hits for you."), 18));

        var materialsHelp = AddLessonSection(_chapterDetail, "为什么这次不能融合？", "Why can't I Fusion Summon?");
        materialsHelp.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "先看融合牌能从哪里取素材。「融合」从场上取，升级后也能从手牌取。再看目标怪兽的素材要求，它决定要几只、需要什么怪兽。",
            "First check where your Fusion card can take materials. Fusion uses your field. The upgraded card can also use your hand. Then check the Fusion Monster for how many materials it needs and which monsters qualify."), 19));
        materialsHelp.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "满场也可以融合，只要用掉的场上素材能腾出位置。手牌有空位且没有「融合」时，初始遗物会在抽牌前先找抽牌堆，再找弃牌堆。",
            "You can still Fusion Summon on a full field if the monsters you use free up a slot. If your hand has room and contains no Fusion, your starting relic looks for one in your draw pile, then your discard pile, before you draw."), 18));
        AddLessonKeyword(materialsHelp, "THERMALVORTEX-FUSION_MATERIAL", "查阅「融合素材」", "Look up Fusion Materials");

        var owned = AddLessonSection(_chapterDetail, "这场用过了，下场还能用吗？", "Can I use it again in the next fight?");
        var counter = new HBoxContainer();
        counter.AddThemeConstantOverride("separation", 12);
        owned.AddChild(counter);
        counter.AddChild(CreateExtraDeckArt(LoadExtraDeckArt("extra_deck_top_bar.png"), new Vector2(38, 38)));
        counter.AddChild(TutorialStyle.Label("0/1", 27, TutorialStyle.Accent));
        var counterExplanation = TutorialStyle.Label(TutorialText.Choose(
            "本场还剩 0 张 · 本局拥有 1 张", "0 available this fight · 1 owned this run"), 18);
        counterExplanation.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        counterExplanation.VerticalAlignment = VerticalAlignment.Center;
        counter.AddChild(counterExplanation);
        owned.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "下一场战斗会从你拥有的额外牌重新准备。卡组管理器里的「奖励池」决定以后可能出现什么奖励，选进奖励池的牌要等实际取得后才会拥有。",
            "Each fight starts with the Extra Deck cards you own. The Reward Pool in the deck manager determines what can show up as a reward. You own a card once you actually obtain it."), 18));
        AddLessonKeyword(owned, "THERMALVORTEX-EXTRA_DECK", "查阅「额外牌组」", "Look up Extra Deck");

        var rewards = AddLessonSection(_chapterDetail, "怎么获得更多额外牌？", "How do I get more Extra Deck cards?");
        rewards.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "打开额外卡包，查看 3 张不同的候选。你可以选 1 张加入额外牌组，也可以跳过。先看自己能不能凑齐它的素材。",
            "An Extra Deck pack offers three different cards. Take one into your Extra Deck or skip the pack. Check whether your cards can provide its materials."), 19));
        AddExtraDeckRewardSource(rewards, "extra_deck_pack.png", "战斗奖励", "Combat rewards",
            "普通战胜利后有 20% 概率出现 1 包。击败精英或首领必出 1 包。",
            "Normal victories have a 20% chance to drop a pack. Elite and boss victories always drop one.");
        AddExtraDeckRewardSource(rewards, "merchant_yugi_unfinished.png", "普通商店", "Shops",
            "每店可买 1 包。打开后取消选择，不扣金币。",
            "Buy one pack per regular shop. Cancel the selection to keep your gold.");
        AddExtraDeckRewardSource(rewards, "rest_site_pray.png", "火堆「祈祷」", "Pray at a Rest Site",
            "使用本次火堆行动，依次打开 2 包。每包分别选牌或跳过。",
            "Spend your Rest Site action to open two packs in order. Choose or skip each pack separately.");
    }

    private static VBoxContainer AddExtraDeckStep(Container parent, string title, float minimumWidth = 180)
    {
        var frame = new PanelContainer
        {
            CustomMinimumSize = new Vector2(minimumWidth, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        frame.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(
            TutorialStyle.Inset, TutorialStyle.Border, 8, 10));
        parent.AddChild(frame);

        var step = new VBoxContainer();
        step.AddThemeConstantOverride("separation", 6);
        frame.AddChild(step);
        var heading = TutorialStyle.Label(title, 19, TutorialStyle.Accent);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        step.AddChild(heading);
        return step;
    }

    private static void AddExtraDeckRewardSource(
        Container parent, string asset, string title, string titleEn, string description, string descriptionEn)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        parent.AddChild(row);
        row.AddChild(CreateExtraDeckArt(LoadExtraDeckArt(asset), new Vector2(46, 46)));

        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(text);
        text.AddChild(TutorialStyle.Label(TutorialText.Choose(title, titleEn), 18, TutorialStyle.Bright));
        text.AddChild(TutorialStyle.Label(TutorialText.Choose(description, descriptionEn), 17));
    }

    private static Texture2D LoadExtraDeckArt(string asset)
    {
        var path = $"charui/{asset}".ImagePath();
        return ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
    }

    private static TextureRect CreateExtraDeckArt(Texture2D texture, Vector2 size) => new()
    {
        Texture = texture,
        CustomMinimumSize = size,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = MouseFilterEnum.Ignore
    };
}
