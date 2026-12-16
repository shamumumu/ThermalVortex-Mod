using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using ThermalVortex.ThermalVortexCode.CardInspection;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.CombatTutorial;

internal sealed partial class CombatTutorialScreen : Control, IScreenContext
{
    private TutorialChapter _firstChapter;
    private TutorialChapter _activeChapter = TutorialChapter.Monsters;
    private bool _showDamageExample;
    private Action _onClose;
    private readonly Dictionary<TutorialChapter, Button> _chapterTabs = [];
    private Button _glossaryTab;
    private VBoxContainer _guide;
    private VBoxContainer _glossary;
    private VBoxContainer _chapterDetail;
    private ScrollContainer _chapterScroll;
    private Button _keywordSource;
    private Button _returnToLesson;
    private readonly Dictionary<GlossaryCategory, Button> _categoryTabs = [];
    private GlossaryCategory _glossaryCategory = GlossaryCategory.All;
    private LineEdit _search;
    private ItemList _termList;
    private ScrollContainer _termScroll;
    private Label _termTitle;
    private Label _termDescription;
    private Label _termExample;
    private GlossaryEntry[] _entries;
    private GlossaryEntry[] _filtered = [];
    private string _selectedTermId;

    internal static CombatTutorialScreen Create(
        TutorialChapter chapter, Action onClose, bool showDamageExample = false) => new()
    {
        Name = "ThermalVortexCombatTutorialScreen",
        MouseFilter = MouseFilterEnum.Stop,
        _firstChapter = chapter,
        _showDamageExample = showDamageExample,
        _onClose = onClose
    };

    public Control DefaultFocusedControl => _glossary?.Visible == true
        ? _search : _chapterTabs.GetValueOrDefault(_activeChapter);
    public Control FocusedControlFromTopBar => DefaultFocusedControl;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(TutorialStyle.Window, TutorialStyle.Border, 14, 0));
        AddChild(panel);
        panel.AnchorLeft = 0.14f;
        panel.AnchorRight = 0.86f;
        panel.AnchorTop = 0.11f;
        panel.AnchorBottom = 0.89f;

        var margin = TutorialStyle.Margin(26, 20);
        panel.AddChild(margin);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 16);
        margin.AddChild(content);
        BuildHeader(content);
        BuildNavigation(content);
        BuildGuide(content);
        BuildGlossary(content);
        ShowChapter(_firstChapter, _showDamageExample);
        DefaultFocusedControl?.GrabFocus();
    }

    private void BuildHeader(VBoxContainer content)
    {
        var header = new HBoxContainer();
        content.AddChild(header);
        var title = TutorialStyle.Label(TutorialText.Choose("千年积木手册", "Millennium Puzzle Guide"),
            30, TutorialStyle.Bright);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        var close = TutorialStyle.Button(TutorialText.Choose("返回战斗", "Back to combat"));
        close.Pressed += () => _onClose();
        header.AddChild(close);
    }

    private void BuildNavigation(VBoxContainer content)
    {
        var tabs = AddLessonFlow(content);
        var tabGroup = new ButtonGroup();
        TutorialChapter[] chapters =
            [TutorialChapter.Monsters, TutorialChapter.Fusion, TutorialChapter.Millennium, TutorialChapter.CyberDragon];
        foreach (var chapter in chapters)
        {
            var tab = TutorialStyle.Button(TutorialText.Title(chapter), tabGroup);
            tab.Pressed += () => ShowChapter(chapter);
            _chapterTabs.Add(chapter, tab);
            tabs.AddChild(tab);
        }

        _glossaryTab = TutorialStyle.Button(TutorialText.Choose("关键词", "Glossary"), tabGroup);
        _glossaryTab.Pressed += () => ShowGlossary();
        tabs.AddChild(_glossaryTab);
    }

    private void BuildGuide(VBoxContainer content)
    {
        _guide = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        _guide.AddThemeConstantOverride("separation", 12);
        content.AddChild(_guide);

        (_chapterScroll, _chapterDetail) = AddScrollableDetail(_guide);
        _chapterScroll.FollowFocus = true;
    }

    private void ShowChapter(TutorialChapter chapter, bool showDamageExample = false)
    {
        _activeChapter = chapter == TutorialChapter.Cards ? TutorialChapter.Monsters : chapter;
        _keywordSource = null;
        ShowGuide();
        foreach (var child in _chapterDetail.GetChildren())
        {
            _chapterDetail.RemoveChild(child);
            child.QueueFree();
        }
        _chapterScroll.ScrollVertical = 0;

        switch (_activeChapter)
        {
            case TutorialChapter.Fusion:
                BuildExtraDeckLesson();
                break;
            case TutorialChapter.Millennium:
                BuildMillenniumLesson();
                break;
            case TutorialChapter.CyberDragon:
                BuildCyberDragonLesson();
                break;
            default:
                var damageExample = BuildMonsterLesson();
                if (showDamageExample)
                    _ = ScrollToDamageExample(damageExample);
                break;
        }
    }

    private static VBoxContainer AddLessonSection(VBoxContainer parent, string chinese, string english)
    {
        var frame = new PanelContainer();
        frame.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(TutorialStyle.Window, TutorialStyle.Border, 8, 14));
        parent.AddChild(frame);
        var section = new VBoxContainer();
        section.AddThemeConstantOverride("separation", 10);
        frame.AddChild(section);
        section.AddChild(TutorialStyle.Label(TutorialText.Choose(chinese, english), 22, TutorialStyle.Bright));
        return section;
    }

    private static HFlowContainer AddLessonFlow(Container parent)
    {
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 10);
        flow.AddThemeConstantOverride("v_separation", 8);
        parent.AddChild(flow);
        return flow;
    }

    private void AddLessonKeyword(Container parent, string id, string chinese, string english)
    {
        var link = TutorialStyle.Button(TutorialText.Choose(chinese, english));
        link.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        link.Pressed += () => ShowGlossary(id, link);
        parent.AddChild(link);
    }

    private Control BuildMonsterLesson()
    {
        var magnet = ModelDb.Card<SectionPole>();
        var electrode = ModelDb.Card<InternalCombustion>();
        _chapterDetail.AddChild(TutorialStyle.Label(TutorialText.Choose("什么是怪兽？", "What is a monster?"),
            28, TutorialStyle.Bright));
        _chapterDetail.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "一张技能牌也可以是怪兽。看卡面上的「怪兽」和「生命」。召唤成功后，它会以自己的生命留在场上，占用一个怪兽位。你一开始有三个怪兽位。",
            "A Skill can also be a monster. Look for “Monster” and its HP on the card. When summoned, it stays on the field with its own HP and takes up a slot. You start with three monster slots."), 20));

        var summonExample = new HFlowContainer();
        summonExample.AddThemeConstantOverride("h_separation", 20);
        summonExample.AddThemeConstantOverride("v_separation", 14);
        _chapterDetail.AddChild(summonExample);

        var cardPreview = new VBoxContainer();
        summonExample.AddChild(cardPreview);
        AddSampleCard(cardPreview, magnet, new Vector2(168, 224));
        var cardLabels = TutorialStyle.Label(TutorialText.Choose(
            "技能 · 怪兽 · 生命 2", "Skill · Monster · 2 HP"), 17, TutorialStyle.Accent);
        cardLabels.HorizontalAlignment = HorizontalAlignment.Center;
        cardPreview.AddChild(cardLabels);

        var fieldExample = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(350, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        fieldExample.AddThemeConstantOverride("separation", 10);
        summonExample.AddChild(fieldExample);
        fieldExample.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "召唤时，按牌面结算效果", "Play a monster to get its card effect"), 22, TutorialStyle.Bright));
        fieldExample.AddChild(TutorialStyle.Label(TutorialText.Choose(
            $"打出{magnet.Title}，获得 3 点格挡。它还能从手牌或抽牌堆带出{electrode.Title}。电圈上场时会攻击你选中的敌人。",
            $"Play {magnet.Title} to gain 3 Block. It can bring out {electrode.Title} from your hand or draw pile. The Electrode attacks the enemy you choose."), 19));
        var slots = new HBoxContainer();
        slots.AddThemeConstantOverride("separation", 8);
        fieldExample.AddChild(slots);
        slots.AddChild(CreateMonsterSlot(magnet, TutorialText.Choose("生命 2/2", "2/2 HP")));
        slots.AddChild(CreateMonsterSlot(electrode, TutorialText.Choose("生命 2/2 · 先承伤", "2/2 HP · First hit"),
            highlighted: true));
        slots.AddChild(CreateMonsterSlot(null, TutorialText.Choose("空位", "Empty")));

        var damageExample = new VBoxContainer();
        damageExample.AddThemeConstantOverride("separation", 8);
        _chapterDetail.AddChild(damageExample);
        damageExample.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "留在场上，替你承受攻击", "Monsters can take hits for you"), 22, TutorialStyle.Bright));
        damageExample.AddChild(TutorialStyle.Label(TutorialText.Instructions(TutorialChapter.Monsters), 19));
        var flow = new PanelContainer();
        flow.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(TutorialStyle.Window, TutorialStyle.Border, 8, 12));
        damageExample.AddChild(flow);
        flow.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "敌人攻击 8 → 格挡吸收 3 → 右侧电圈承受 2 → 左侧磁圈承受 2 → 你失去 1 生命",
            "Enemy attacks for 8 → Block absorbs 3 → Right monster takes 2 → Left monster takes 2 → You lose 1 HP"),
            19, TutorialStyle.Accent));

        _chapterDetail.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "需要时，用场上的怪兽融合", "Use monsters on your field to Fusion Summon"), 22, TutorialStyle.Bright));
        _chapterDetail.AddChild(TutorialStyle.Label(TutorialText.Choose(
            "打出「融合」，就能用这两只怪兽召唤导爆。被用掉的怪兽叫作融合素材。素材离开场地，导爆上场，也能替你承伤。",
            "Play Fusion to use these two monsters to summon Detonation. The two monsters are its Fusion Materials. They leave the field, and Detonation enters and can take hits for you."), 19));
        var fusion = TutorialStyle.Button(TutorialText.Choose("看两只怪兽怎么融合", "See how to fuse two monsters"));
        fusion.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        fusion.Pressed += () =>
        {
            ShowChapter(TutorialChapter.Fusion);
            _chapterTabs[TutorialChapter.Fusion].GrabFocus();
        };
        _chapterDetail.AddChild(fusion);
        var readingCards = AddLessonSection(_chapterDetail, "查看卡牌", "Reading cards");
        readingCards.AddChild(TutorialStyle.Label(TutorialText.Instructions(TutorialChapter.Cards), 19));
        AddLessonKeyword(readingCards, "THERMALVORTEX-MONSTER", "查关键词 · 怪兽", "Glossary · Monster");
        return damageExample;
    }

    private async Task ScrollToDamageExample(Control section)
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (IsInstanceValid(this) && IsInstanceValid(section) && _guide.IsVisibleInTree()
            && section.GetParent() == _chapterDetail)
            _chapterScroll.ScrollVertical = Mathf.RoundToInt(section.Position.Y);
    }

    private static PanelContainer CreateMonsterSlot(CardModel card, string caption, bool highlighted = false)
    {
        var frame = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var style = TutorialStyle.Surface(TutorialStyle.Window,
            highlighted ? TutorialStyle.Accent : TutorialStyle.Border, 8, 8);
        if (highlighted)
            style.SetBorderWidthAll(2);
        frame.AddThemeStyleboxOverride("panel", style);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 5);
        frame.AddChild(content);
        if (card is not null)
        {
            content.AddChild(CreateLessonPortrait(card, new Vector2(0, 108)));
            var nameLabel = TutorialStyle.Label(card.Title, 16, TutorialStyle.Bright);
            nameLabel.HorizontalAlignment = HorizontalAlignment.Center;
            content.AddChild(nameLabel);
        }
        var captionLabel = TutorialStyle.Label(caption, 16, highlighted ? TutorialStyle.Accent : TutorialStyle.Text);
        captionLabel.HorizontalAlignment = HorizontalAlignment.Center;
        captionLabel.VerticalAlignment = VerticalAlignment.Center;
        captionLabel.SizeFlagsVertical = SizeFlags.ExpandFill;
        content.AddChild(captionLabel);
        return frame;
    }

    private static TextureRect CreateLessonPortrait(CardModel card, Vector2 minimumSize)
    {
        var path = FusionMaterialVisualSnapshot.CapturePortraitPath(card);
        return new TextureRect
        {
            Texture = path is null ? card.Portrait : ResourceLoader.Load<Texture2D>(path) ?? card.Portrait,
            CustomMinimumSize = minimumSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };
    }

    private static void AddSampleCard(Control parent, CardModel sample, Vector2? previewSize = null)
    {
        var size = previewSize ?? new Vector2(215, 300);
        var stage = new Control
        {
            CustomMinimumSize = size + new Vector2(30, 30),
            MouseFilter = MouseFilterEnum.Ignore
        };
        parent.AddChild(stage);
        NCard card = null;
        try
        {
            card = NCard.Create(sample.ToMutable(), ModelVisibility.Visible);
            if (card is null)
                return;

            card.SetMeta(CardInspectionRegistry.DisplayOnlyCardMeta, true);
            card.MouseFilter = MouseFilterEnum.Ignore;
            card.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
            card.FocusMode = FocusModeEnum.None;
            stage.AddChild(card);
            card.SetPretendCardCanBePlayed(true);
            card.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
            card.CardHighlight?.AnimHideInstantly();
            card.KillRarityGlow();

            var nativeSize = card.GetCurrentSize();
            var scale = Math.Min(size.X / Math.Max(1, nativeSize.X), size.Y / Math.Max(1, nativeSize.Y));
            card.Scale = Vector2.One * scale;
            stage.Resized += () => card.Position = stage.Size * 0.5f;
            card.Position = stage.Size * 0.5f;
        }
        catch (Exception exception)
        {
            if (GodotObject.IsInstanceValid(card) && card.GetParent() is null)
                card.QueueFree();
            stage.QueueFree();
            MainFile.Logger.Info($"Combat guide card sample unavailable: {exception.Message}");
        }
    }

    private void BuildGlossary(VBoxContainer content)
    {
        _glossary = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        _glossary.AddThemeConstantOverride("separation", 12);
        content.AddChild(_glossary);
        _search = new LineEdit
        {
            PlaceholderText = TutorialText.Choose("搜索术语或解释", "Search terms or definitions"),
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(0, 43)
        };
        _glossary.AddChild(_search);

        var categoryRow = AddLessonFlow(_glossary);
        var categoryGroup = new ButtonGroup();
        foreach (var category in Enum.GetValues<GlossaryCategory>())
        {
            var tab = TutorialStyle.Button(CombatGlossary.CategoryTitle(category), categoryGroup);
            tab.AddThemeFontSizeOverride("font_size", 16);
            tab.Pressed += () => SetGlossaryCategory(category);
            _categoryTabs.Add(category, tab);
            categoryRow.AddChild(tab);
        }
        _categoryTabs[GlossaryCategory.All].SetPressedNoSignal(true);

        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 14);
        _glossary.AddChild(columns);
        _termList = new ItemList
        {
            CustomMinimumSize = new Vector2(226, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _termList.AddThemeFontSizeOverride("font_size", 20);
        _termList.AddThemeConstantOverride("v_separation", 7);
        columns.AddChild(_termList);

        var termPane = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        columns.AddChild(termPane);
        (_termScroll, var termDetail) = AddScrollableDetail(termPane);
        _termTitle = TutorialStyle.Label(string.Empty, 28, TutorialStyle.Accent);
        _termDescription = TutorialStyle.Label(string.Empty, 21);
        _termExample = TutorialStyle.Label(string.Empty, 18);
        termDetail.AddChild(_termTitle);
        termDetail.AddChild(_termDescription);
        termDetail.AddChild(_termExample);

        _returnToLesson = TutorialStyle.Button(TutorialText.Choose("返回原页", "Back to lesson"));
        _returnToLesson.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _returnToLesson.Pressed += ReturnToLesson;
        _glossary.AddChild(_returnToLesson);

        _search.TextChanged += FilterTerms;
        _termList.ItemSelected += index => SelectTerm((int)index);
        _glossary.Hide();
    }

    private void SetGlossaryCategory(GlossaryCategory category)
    {
        _glossaryCategory = category;
        _categoryTabs[category].SetPressedNoSignal(true);
        FilterTerms(_search.Text);
    }

    private void FilterTerms(string query)
    {
        query = query.Trim();
        _filtered = _entries.Where(entry => (_glossaryCategory == GlossaryCategory.All
                || _glossaryCategory == entry.Category)
            && (entry.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || entry.Description.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || entry.Example?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true)).ToArray();

        _termList.Clear();
        foreach (var entry in _filtered)
            _termList.AddItem(entry.Title);

        var index = Array.FindIndex(_filtered, entry => entry.Id == _selectedTermId);
        SelectTerm(Math.Max(0, index));
    }

    private void SelectTerm(int index)
    {
        _termScroll.ScrollVertical = 0;
        if (index < 0 || index >= _filtered.Length)
        {
            _termTitle.Text = string.Empty;
            _termDescription.Text = TutorialText.Choose("找不到匹配的关键词。", "No matching terms.");
            _termExample.Hide();
            return;
        }

        var entry = _filtered[index];
        _selectedTermId = entry.Id;
        _termList.Select(index);
        _termList.EnsureCurrentIsVisible();
        _termTitle.Text = entry.Title;
        _termDescription.Text = entry.Description;
        _termExample.Text = entry.Example ?? string.Empty;
        _termExample.Visible = !string.IsNullOrEmpty(entry.Example);
    }

    private void ShowGuide()
    {
        _chapterTabs[_activeChapter].SetPressedNoSignal(true);
        _glossary.Hide();
        _guide.Show();
    }

    private void ShowGlossary(string selected = null, Button source = null)
    {
        _entries ??= CombatGlossary.Read();
        _keywordSource = source;
        _returnToLesson.Visible = source is not null;
        _glossaryTab.SetPressedNoSignal(true);
        _guide.Hide();
        _glossary.Show();
        if (selected is not null)
        {
            _selectedTermId = selected;
            _search.Text = string.Empty;
            SetGlossaryCategory(GlossaryCategory.All);
            _termList.GrabFocus();
            return;
        }

        FilterTerms(_search.Text);
        _search.GrabFocus();
    }

    private void ReturnToLesson()
    {
        var source = _keywordSource;
        _keywordSource = null;
        ShowGuide();
        if (IsInstanceValid(source) && source.IsVisibleInTree() && !source.IsQueuedForDeletion())
            source.GrabFocus();
        else
            _chapterTabs[_activeChapter].GrabFocus();
    }

    private static (ScrollContainer Scroll, VBoxContainer Content) AddScrollableDetail(VBoxContainer parent)
    {
        var frame = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        frame.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(TutorialStyle.Inset, TutorialStyle.Border, 10, 18));
        parent.AddChild(frame);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        frame.AddChild(scroll);
        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 13);
        scroll.AddChild(content);
        return (scroll, content);
    }

    public override void _Input(InputEvent input)
    {
        if (!ReferenceEquals(NModalContainer.Instance?.OpenModal, this))
            return;

        if (input is not InputEventKey { Keycode: Key.Escape }
            && !input.IsAction(MegaInput.cancel) && !input.IsAction("mega_pause_and_back"))
            return;

        GetViewport().SetInputAsHandled();
        if (!input.IsReleased())
            return;
        if (_glossary.Visible && _keywordSource is not null)
            ReturnToLesson();
        else
            _onClose();
    }
}
