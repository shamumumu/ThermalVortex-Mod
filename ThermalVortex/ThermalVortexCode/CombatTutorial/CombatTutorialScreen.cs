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
using ThermalVortex.ThermalVortexCode.Extensions;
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
        var panel = new PanelContainer
        {
            GrowHorizontal = GrowDirection.Both,
            GrowVertical = GrowDirection.Both
        };
        var cover = TutorialStyle.Surface(TutorialStyle.Window, new Color("9d835c"), 14, 0);
        cover.ShadowColor = new Color(0, 0, 0, 0.48f);
        cover.ShadowSize = 18;
        cover.ShadowOffset = new Vector2(0, 8);
        panel.AddThemeStyleboxOverride("panel", cover);
        AddChild(panel);
        panel.SetAnchorsPreset(LayoutPreset.Center);
        void FitGuide()
        {
            var halfWidth = Mathf.Floor(Math.Min(640, Size.X * 0.46f));
            var halfHeight = Mathf.Floor(Math.Min(460, Size.Y * 0.46f));
            panel.OffsetLeft = -halfWidth;
            panel.OffsetRight = halfWidth;
            panel.OffsetTop = -halfHeight;
            panel.OffsetBottom = halfHeight;
        }
        Resized += FitGuide;
        FitGuide();

        var margin = TutorialStyle.Margin(22, 18);
        panel.AddChild(margin);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 12);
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
        header.AddThemeConstantOverride("separation", 12);
        content.AddChild(header);
        var puzzle = "relics/millennium_puzzle.png".ImagePath();
        if (ResourceLoader.Exists(puzzle))
            header.AddChild(CreateArt(ResourceLoader.Load<Texture2D>(puzzle), new Vector2(46, 46)));
        var title = GuideText(TutorialText.Choose("千年积木手册", "Millennium Puzzle Guide"),
            30, TutorialStyle.Bright);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(title);
        var close = TutorialStyle.Button(TutorialText.Choose("返回战斗", "Back to combat"));
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.Pressed += () => _onClose();
        header.AddChild(close);
    }

    private void BuildNavigation(VBoxContainer content)
    {
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 5);
        content.AddChild(tabs);
        var tabGroup = new ButtonGroup();
        Button AddTab(string title)
        {
            var button = TutorialStyle.Button(title, tabGroup);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            button.CustomMinimumSize = new Vector2(0, 46);
            TutorialStyle.UseGameFont(button, bold: true);
            tabs.AddChild(button);
            return button;
        }

        TutorialChapter[] chapters =
            [TutorialChapter.Monsters, TutorialChapter.Fusion, TutorialChapter.Millennium, TutorialChapter.CyberDragon];
        foreach (var chapter in chapters)
        {
            var tab = AddTab(TutorialText.Title(chapter));
            tab.Pressed += () => ShowChapter(chapter);
            _chapterTabs.Add(chapter, tab);
        }

        _glossaryTab = AddTab(TutorialText.Choose("关键词", "Glossary"));
        _glossaryTab.Pressed += () => ShowGlossary();
    }

    private void BuildGuide(VBoxContainer content)
    {
        _guide = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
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

    private static Label GuideText(string text, int size = 19, Color? color = null, bool centered = false)
    {
        var label = TutorialStyle.Label(text, size, color);
        TutorialStyle.UseGameFont(label, bold: size >= 22);
        label.AddThemeConstantOverride("line_spacing", size >= 22 ? 2 : 5);
        if (centered)
            label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }

    private static VBoxContainer AddLessonSection(Container parent, string chinese, string english)
    {
        var section = new VBoxContainer();
        section.AddThemeConstantOverride("separation", 10);
        parent.AddChild(section);
        var heading = new HBoxContainer();
        heading.AddThemeConstantOverride("separation", 10);
        section.AddChild(heading);
        heading.AddChild(new ColorRect
        {
            Color = TutorialStyle.Accent,
            CustomMinimumSize = new Vector2(3, 19),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore
        });
        var title = GuideText(TutorialText.Choose(chinese, english), 23, TutorialStyle.Bright);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        heading.AddChild(title);
        return section;
    }

    private static VBoxContainer AddLessonIntro(Container parent, string chinese, string english)
    {
        var intro = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        intro.AddThemeConstantOverride("separation", 8);
        parent.AddChild(intro);
        intro.AddChild(GuideText(TutorialText.Choose(chinese, english), 28, TutorialStyle.Accent));
        return intro;
    }

    // Keep each comparison on one row or stack it in reading order. A flow
    // would stretch its last item across a row on its own at intermediate widths.
    private static BoxContainer AddComparison(Container parent, float minimumRowWidth, int gap = 16)
    {
        var row = new BoxContainer { Vertical = true };
        row.AddThemeConstantOverride("separation", gap);
        row.Resized += () =>
        {
            var stack = row.Size.X < minimumRowWidth;
            if (row.Vertical != stack)
                row.Vertical = stack;
        };
        parent.AddChild(row);
        return row;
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
        var intro = AddLessonIntro(_chapterDetail, "什么是怪兽？", "What is a monster?");
        intro.AddChild(GuideText(TutorialText.Choose(
            "一张技能牌也可以是怪兽。看卡面上的「怪兽」和「生命」。召唤成功后，它会以自己的生命留在场上，占用一个怪兽位。你一开始有三个怪兽位。",
            "A Skill can also be a monster. Look for “Monster” and its HP on the card. When summoned, it stays on the field with its own HP and takes up a slot. You start with three monster slots."), 20));

        var summonExample = AddComparison(_chapterDetail, 750, 26);
        var cardPreview = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(212, 0),
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        summonExample.AddChild(cardPreview);
        AddSampleCard(cardPreview, magnet);
        cardPreview.AddChild(GuideText(TutorialText.Choose(
            "技能 · 怪兽 · 生命 2", "Skill · Monster · 2 HP"), 17, TutorialStyle.Accent, centered: true));

        var fieldExample = AddLessonSection(summonExample,
            "召唤时，按牌面结算效果", "Play a monster to get its card effect");
        fieldExample.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        fieldExample.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        fieldExample.AddChild(GuideText(TutorialText.Choose(
            $"打出{magnet.Title}，获得 3 点格挡。它还能从手牌或抽牌堆带出{electrode.Title}。电圈上场时会攻击你选中的敌人。",
            $"Play {magnet.Title} to gain 3 Block. It can bring out {electrode.Title} from your hand or draw pile. The Electrode attacks the enemy you choose."), 19));
        var slots = new HBoxContainer();
        slots.AddThemeConstantOverride("separation", 8);
        fieldExample.AddChild(slots);
        slots.AddChild(CreateMonsterSlot(magnet, TutorialText.Choose("生命 2/2", "2/2 HP")));
        slots.AddChild(CreateMonsterSlot(electrode, TutorialText.Choose("生命 2/2 · 先承伤", "2/2 HP · First hit"),
            highlighted: true));
        slots.AddChild(CreateMonsterSlot(null, TutorialText.Choose("空位", "Empty")));

        var damageExample = AddLessonSection(_chapterDetail,
            "留在场上，替你承受攻击", "Monsters can take hits for you");
        damageExample.AddChild(GuideText(TutorialText.Instructions(TutorialChapter.Monsters)));
        var flow = AddLessonFlow(AddCallout(damageExample));
        flow.Alignment = FlowContainer.AlignmentMode.Center;
        string[] hits =
        [
            TutorialText.Choose("敌人攻击 8", "Enemy attacks for 8"),
            TutorialText.Choose("格挡吸收 3", "Block absorbs 3"),
            TutorialText.Choose("右侧电圈承受 2", "Right monster takes 2"),
            TutorialText.Choose("左侧磁圈承受 2", "Left monster takes 2"),
            TutorialText.Choose("你失去 1 生命", "You lose 1 HP")
        ];
        for (var i = 0; i < hits.Length; ++i)
            flow.AddChild(TutorialStyle.Inline((i == 0 ? "" : "→  ") + hits[i], 18,
                i == hits.Length - 1 ? TutorialStyle.Accent : TutorialStyle.Text));

        var fusionExample = AddLessonSection(_chapterDetail,
            "需要时，用场上的怪兽融合", "Use monsters on your field to Fusion Summon");
        fusionExample.AddChild(GuideText(TutorialText.Choose(
            "打出「融合」，就能用这两只怪兽召唤导爆。被用掉的怪兽叫作融合素材。素材离开场地，导爆上场，也能替你承伤。",
            "Play Fusion to use these two monsters to summon Detonation. The two monsters are its Fusion Materials. They leave the field, and Detonation enters and can take hits for you."), 19));
        var fusion = TutorialStyle.Button(TutorialText.Choose("看两只怪兽怎么融合", "See how to fuse two monsters"));
        fusion.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        fusion.Pressed += () =>
        {
            ShowChapter(TutorialChapter.Fusion);
            _chapterTabs[TutorialChapter.Fusion].GrabFocus();
        };
        fusionExample.AddChild(fusion);
        var readingCards = AddLessonSection(_chapterDetail, "查看卡牌", "Reading cards");
        readingCards.AddChild(GuideText(TutorialText.Instructions(TutorialChapter.Cards)));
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
        var style = TutorialStyle.Surface(highlighted ? TutorialStyle.Highlight : TutorialStyle.Window,
            highlighted ? TutorialStyle.Accent : TutorialStyle.Border, 8, 8);
        if (highlighted)
            style.SetBorderWidthAll(2);
        frame.AddThemeStyleboxOverride("panel", style);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 5);
        frame.AddChild(content);
        if (card is not null)
        {
            content.AddChild(CreateLessonPortrait(card, new Vector2(0, 124)));
            content.AddChild(GuideText(card.Title, 18, TutorialStyle.Bright, centered: true));
        }
        var captionLabel = TutorialStyle.Inline(caption, 17,
            highlighted ? TutorialStyle.Accent : TutorialStyle.Muted);
        captionLabel.HorizontalAlignment = HorizontalAlignment.Center;
        captionLabel.SizeFlagsVertical = SizeFlags.ExpandFill;
        content.AddChild(captionLabel);
        return frame;
    }

    private static TextureRect CreateLessonPortrait(CardModel card, Vector2 minimumSize)
    {
        var path = FusionMaterialVisualSnapshot.CapturePortraitPath(card);
        return CreateArt(path is null ? card.Portrait : ResourceLoader.Load<Texture2D>(path) ?? card.Portrait,
            minimumSize);
    }

    private static TextureRect CreateArt(Texture2D texture, Vector2 size) => new()
    {
        Texture = texture,
        CustomMinimumSize = size,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = MouseFilterEnum.Ignore
    };

    private static PanelContainer AddCallout(Container parent)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(TutorialStyle.Window, TutorialStyle.Border, 8, 16));
        parent.AddChild(panel);
        return panel;
    }

    private static void AddSampleCard(Control parent, CardModel sample)
    {
        var size = new Vector2(184, 258);
        var stage = new Control
        {
            CustomMinimumSize = size + new Vector2(16, 16),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        parent.AddChild(stage);
        NCard card = null;
        try
        {
            card = NCard.Create(sample.ToMutable(), ModelVisibility.Visible);
            if (card is null)
            {
                stage.QueueFree();
                return;
            }

            card.SetMeta(CardInspectionRegistry.DisplayOnlyCardMeta, true);
            card.MouseFilter = MouseFilterEnum.Ignore;
            card.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
            card.FocusMode = FocusModeEnum.None;
            stage.AddChild(card);
            card.SetPretendCardCanBePlayed(true);
            card.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
            card.CardHighlight?.AnimHideInstantly();
            card.KillRarityGlow();

            // GetCurrentSize includes any scale retained by the pooled card.
            card.Scale = Vector2.One;
            var nativeSize = card.GetCurrentSize();
            if (nativeSize.X <= 1 || nativeSize.Y <= 1)
                nativeSize = NCard.defaultSize;
            var scale = Math.Min(size.X / nativeSize.X, size.Y / nativeSize.Y);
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
        var searchRow = new HBoxContainer();
        searchRow.AddThemeConstantOverride("separation", 12);
        _glossary.AddChild(searchRow);
        _returnToLesson = TutorialStyle.Button(TutorialText.Choose("返回原页", "Back to lesson"));
        _returnToLesson.Pressed += ReturnToLesson;
        searchRow.AddChild(_returnToLesson);
        _search = new LineEdit
        {
            PlaceholderText = TutorialText.Choose("搜索术语或解释", "Search terms or definitions"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 43)
        };
        TutorialStyle.UseGameFont(_search);
        _search.AddThemeFontSizeOverride("font_size", 19);
        _search.AddThemeColorOverride("font_color", TutorialStyle.Text);
        _search.AddThemeColorOverride("font_placeholder_color", TutorialStyle.Muted);
        _search.AddThemeStyleboxOverride("normal", TutorialStyle.Surface(TutorialStyle.Inset, TutorialStyle.Border, 7, 12));
        _search.AddThemeStyleboxOverride("focus", TutorialStyle.Surface(Colors.Transparent, TutorialStyle.Accent, 7, 0));
        searchRow.AddChild(_search);

        var categoryRow = AddLessonFlow(_glossary);
        var categoryGroup = new ButtonGroup();
        foreach (var category in Enum.GetValues<GlossaryCategory>())
        {
            var tab = TutorialStyle.Button(CombatGlossary.CategoryTitle(category), categoryGroup);
            tab.AddThemeFontSizeOverride("font_size", 17);
            TutorialStyle.UseGameFont(tab);
            tab.Pressed += () => SetGlossaryCategory(category);
            _categoryTabs.Add(category, tab);
            categoryRow.AddChild(tab);
        }
        _categoryTabs[GlossaryCategory.All].ButtonPressed = true;

        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 14);
        _glossary.AddChild(columns);
        _termList = new ItemList
        {
            CustomMinimumSize = new Vector2(216, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.30f,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        TutorialStyle.UseGameFont(_termList);
        _termList.AddThemeFontSizeOverride("font_size", 19);
        _termList.AddThemeConstantOverride("v_separation", 10);
        _termList.AddThemeColorOverride("font_color", TutorialStyle.Text);
        _termList.AddThemeColorOverride("font_selected_color", TutorialStyle.Accent);
        _termList.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(TutorialStyle.Inset, TutorialStyle.Border, 8, 14));
        _termList.AddThemeStyleboxOverride("focus", TutorialStyle.Surface(Colors.Transparent, TutorialStyle.Accent, 8, 0));
        var selection = TutorialStyle.Surface(TutorialStyle.Highlight, TutorialStyle.Border, 4, 0);
        _termList.AddThemeStyleboxOverride("selected", selection);
        _termList.AddThemeStyleboxOverride("selected_focus", selection);
        columns.AddChild(_termList);

        var termPane = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.70f
        };
        columns.AddChild(termPane);
        (_termScroll, var termDetail) = AddScrollableDetail(termPane);
        _termTitle = GuideText(string.Empty, 28, TutorialStyle.Accent);
        _termDescription = GuideText(string.Empty, 21);
        _termExample = GuideText(string.Empty, 18, TutorialStyle.Muted);
        var example = TutorialStyle.Surface(TutorialStyle.Window, TutorialStyle.Accent, 5, 16);
        example.SetBorderWidthAll(0);
        example.BorderWidthLeft = 3;
        _termExample.AddThemeStyleboxOverride("normal", example);
        termDetail.AddChild(_termTitle);
        termDetail.AddChild(_termDescription);
        termDetail.AddChild(_termExample);

        _search.TextChanged += FilterTerms;
        _termList.ItemSelected += index => SelectTerm((int)index);
        _glossary.Hide();
    }

    private void SetGlossaryCategory(GlossaryCategory category)
    {
        _glossaryCategory = category;
        _categoryTabs[category].ButtonPressed = true;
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
            _termTitle.Hide();
            _termDescription.Text = TutorialText.Choose("找不到匹配的关键词。", "No matching terms.");
            _termExample.Hide();
            return;
        }

        var entry = _filtered[index];
        _selectedTermId = entry.Id;
        _termList.Select(index);
        _termList.EnsureCurrentIsVisible();
        _termTitle.Show();
        _termTitle.Text = entry.Title;
        _termDescription.Text = entry.Description;
        _termExample.Text = entry.Example ?? string.Empty;
        _termExample.Visible = !string.IsNullOrEmpty(entry.Example);
    }

    private void ShowGuide()
    {
        _chapterTabs[_activeChapter].ButtonPressed = true;
        _glossary.Hide();
        _guide.Show();
    }

    private void ShowGlossary(string selected = null, Button source = null)
    {
        if (_glossary.Visible && selected is null)
        {
            _search.GrabFocus();
            return;
        }

        _entries ??= CombatGlossary.Read();
        _keywordSource = source;
        _returnToLesson.Visible = source is not null;
        _glossaryTab.ButtonPressed = true;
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
        frame.AddThemeStyleboxOverride("panel", TutorialStyle.Surface(TutorialStyle.Inset, TutorialStyle.Border, 10, 22));
        parent.AddChild(frame);
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Reserve
        };
        frame.AddChild(scroll);
        var padding = TutorialStyle.Margin(0, 6);
        padding.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        padding.AddThemeConstantOverride("margin_right", 12);
        scroll.AddChild(padding);
        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 22);
        padding.AddChild(content);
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
