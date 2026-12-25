using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.RewardPools;

namespace ThermalVortex.ThermalVortexCode.CombatTutorial;

internal sealed partial class CombatTutorialPanel : Control
{
    private const double HintDurationSeconds = 9;
    private const ulong FusionCheckIntervalMs = 400;
    private static readonly ConditionalWeakTable<NCombatUi, CombatTutorialPanel> Panels = new();

    private NCombatUi _combatUi;
    private Button _entry;
    private Button _hint;
    private HBoxContainer _buttons;
    private HBoxContainer _hintRow;
    private CombatTutorialScreen _screen;
    private TutorialChapter _hintChapter;
    private double _hintRemaining;
    private bool _fusionOpportunityFound;
    private ulong _nextFusionCheck;
    private bool _restoreFocus;

    internal static CombatTutorialPanel Create(NCombatUi ui)
    {
        var panel = new CombatTutorialPanel
        {
            Name = "ThermalVortexCombatTutorial",
            MouseFilter = MouseFilterEnum.Ignore,
            FocusMode = FocusModeEnum.None,
            _combatUi = ui
        };
        panel.Hide();
        Panels.Remove(ui);
        Panels.Add(ui, panel);
        return panel;
    }

    internal bool IsOpen => GodotObject.IsInstanceValid(_screen) && !_screen.IsQueuedForDeletion();

    internal static bool IsOpenFor(NCombatUi ui) =>
        ui is not null && Panels.TryGetValue(ui, out var panel)
        && GodotObject.IsInstanceValid(panel) && panel.IsOpen;

    public override void _Ready()
    {
        _buttons = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _buttons.AddThemeConstantOverride("separation", 8);
        AddChild(_buttons);
        _entry = TutorialStyle.Button(TutorialText.Choose("教程", "Guide"));
        _entry.Pressed += () => Open(TutorialChapter.Monsters);
        _buttons.AddChild(_entry);

        _hintRow = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _hintRow.AddThemeConstantOverride("separation", 2);
        _hintRow.Hide();
        _buttons.AddChild(_hintRow);

        _hint = TutorialStyle.Button(string.Empty);
        _hint.Pressed += () => Open(
            _hintChapter == TutorialChapter.Fusion ? TutorialChapter.Fusion : TutorialChapter.Monsters,
            showDamageExample: _hintChapter == TutorialChapter.Monsters);
        _hintRow.AddChild(_hint);
        var dismiss = TutorialStyle.Button("×");
        dismiss.TooltipText = TutorialText.Choose("关闭提示", "Dismiss hint");
        dismiss.Pressed += ClearHint;
        _hintRow.AddChild(dismiss);
        SetProcess(false);
    }

    internal void FitToWidth(float available)
    {
        var width = available > 0f && _hintRow.Visible ? _buttons.GetCombinedMinimumSize().X : 0f;
        Scale = Vector2.One * (width > 0f && width > available ? available / width : 1f);
    }

    internal void UpdateCombat(
        IReadOnlyList<CardModel> hand, bool hasOwnedMonster, bool combatHudVisible,
        bool canInteract, Vector2 buttonPosition)
    {
        if (_entry is null)
            return;

        Position = buttonPosition;
        Visible = combatHudVisible && !IsOpen;
        if (_restoreFocus && Visible)
        {
            _restoreFocus = false;
            _entry.GrabFocus();
        }

        _hintRow.Visible = Visible && canInteract && _hintRemaining > 0;
        if (!Visible || !canInteract)
            return;

        FindFusionOpportunity(hand);

        if (_hintRemaining > 0)
            return;

        var unseen = ~RewardPoolConfig.CombatTutorialSeen;
        if ((unseen & Flag(TutorialChapter.Cards)) != 0 && hand.Any(MonsterFieldService.IsFieldMonster))
            ShowHint(TutorialChapter.Cards);
        else if ((unseen & Flag(TutorialChapter.Monsters)) != 0 && hasOwnedMonster)
            ShowHint(TutorialChapter.Monsters);
        else if ((unseen & Flag(TutorialChapter.Fusion)) != 0 && _fusionOpportunityFound)
            ShowHint(TutorialChapter.Fusion);
    }

    private void FindFusionOpportunity(IReadOnlyList<CardModel> hand)
    {
        var fusionFlag = Flag(TutorialChapter.Fusion);
        if (_fusionOpportunityFound || (RewardPoolConfig.CombatTutorialSeen & fusionFlag) != 0)
            return;

        var now = Time.GetTicksMsec();
        if (now < _nextFusionCheck)
            return;
        _nextFusionCheck = now + FusionCheckIntervalMs;
        foreach (var card in hand)
        {
            if (card is not (XyzSummon or CyberloadFusion or MiracleFusion or FutureFusion)
                || !card.CanPlay())
                continue;

            _fusionOpportunityFound = true;
            return;
        }
    }

    private void ShowHint(TutorialChapter chapter)
    {
        _hintChapter = chapter;
        _hintRemaining = HintDurationSeconds;
        _hint.Text = TutorialText.Hint(chapter);
        _hintRow.Show();
        SetProcess(true);
        RewardPoolConfig.CombatTutorialSeen |= Flag(chapter);
        RewardPoolConfig.SaveTutorialProgress();
    }

    private static int Flag(TutorialChapter chapter) => 1 << (int)chapter;

    public override void _Process(double delta)
    {
        if (!_hintRow.IsVisibleInTree())
            return;
        _hintRemaining -= delta;
        if (_hintRemaining <= 0)
            ClearHint();
    }

    private void ClearHint()
    {
        _hintRemaining = 0;
        _hintRow.Hide();
        SetProcess(false);
    }

    private void Open(TutorialChapter chapter, bool showDamageExample = false)
    {
        if (!IsVisibleInTree() || IsOpen || NModalContainer.Instance is not { } modal
            || modal.OpenModal is not null)
            return;

        var screen = CombatTutorialScreen.Create(chapter, () => Close(restoreFocus: true), showDamageExample);
        _screen = screen;
        screen.TreeExiting += () =>
        {
            if (ReferenceEquals(_screen, screen))
                _screen = null;
        };
        modal.Add(screen);
        if (!ReferenceEquals(modal.OpenModal, screen))
        {
            _screen = null;
            screen.QueueFree();
            return;
        }

        ClearHint();
        Hide();
    }

    internal void Close() => Close(restoreFocus: false);

    private void Close(bool restoreFocus)
    {
        var screen = _screen;
        _screen = null;
        _restoreFocus = restoreFocus;
        if (!GodotObject.IsInstanceValid(screen) || screen.IsQueuedForDeletion())
            return;

        if (NModalContainer.Instance is { } modal && ReferenceEquals(modal.OpenModal, screen))
            modal.ClearIfOpen(screen);
        else
            screen.QueueFree();
    }

    public override void _ExitTree()
    {
        Close();
        if (Panels.TryGetValue(_combatUi, out var current) && ReferenceEquals(current, this))
            Panels.Remove(_combatUi);
    }
}
