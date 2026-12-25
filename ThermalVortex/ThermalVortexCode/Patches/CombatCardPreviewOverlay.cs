using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using ThermalVortex.ThermalVortexCode.CardInspection;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.CombatTutorial;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Patches;

internal sealed partial class CombatCardPreviewOverlay : Control
{
    private const float SideInset = 16f;
    private const float CardTop = 190f;
    private const float BottomHudClearance = 270f;
    private const float LayoutGap = 12f;
    private const float HealthLineHeight = 28f;
    private static readonly Vector2 TutorialPosition = new(SideInset, 138f);

    private NCombatUi _ui;
    private NCombatRoom _room;
    private Player _player;
    private MonsterFieldUiState _field;
    private CombatTutorialPanel _tutorial;
    private Label _health;
    private CardEffectPreviewPanel _preview;
    private CardModel _source;
    private bool _refreshSource;
    private bool _retriedPreview;
    private bool _released;

    internal static CombatCardPreviewOverlay Attach(NCombatUi ui, NCombatRoom room, Player player, MonsterFieldUiState field)
    {
        var overlay = new CombatCardPreviewOverlay
        {
            Name = "ThermalVortexCombatCardPreview",
            MouseFilter = MouseFilterEnum.Ignore,
            FocusMode = FocusModeEnum.None,
            _ui = ui,
            _room = room,
            _player = player,
            _field = field
        };
        ui.AddChild(overlay);
        return overlay;
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _health = new Label
        {
            Name = "CurrentMonsterLife",
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
            ZIndex = 151,
            Visible = false
        };
        _health.AddThemeFontSizeOverride("font_size", 18);
        _health.AddThemeColorOverride("font_color", new Color(0.78f, 1f, 0.88f));
        _health.AddThemeColorOverride("font_outline_color", new Color(0.04f, 0.07f, 0.06f));
        _health.AddThemeConstantOverride("outline_size", 5);
        AddChild(_health);

        _tutorial = CombatTutorialPanel.Create(_ui);
        if (_tutorial is not null)
            AddChild(_tutorial);
    }

    public override void _Process(double delta)
    {
        if (_released)
            return;

        var manager = CombatManager.Instance;
        var hand = _player.PlayerCombatState?.Hand.Cards;
        var canPreview = CanShowPreview(manager);
        var canInteract = canPreview && !manager.PlayerActionsDisabled
            && _player.Creature?.CombatState?.CurrentSide == CombatSide.Player
            && !manager.IsPlayerReadyToEndTurn(_player);
        var partyOrigin = _field.PartyHudOrigin;
        _tutorial?.UpdateCombat(hand ?? [], _field.HasLiveMonsters, canPreview, canInteract,
            partyOrigin ?? TutorialPosition);
        if (canPreview)
            _tutorial?.FitToWidth(partyOrigin is { } origin ? Size.X - origin.X - SideInset : 0f);

        SetSource(canPreview ? ResolveHover(hand) : null);
        RefreshPreview();
    }

    private CardModel ResolveHover(IReadOnlyList<CardModel> hand)
    {
        var viewport = GetViewport();
        var hovered = viewport.GuiGetHoveredControl();
        var monster = _field.GetHoveredMonster(hovered);
        if (_field.ContainsLiveMonster(monster))
            return monster;
        if (hand is null || hand.Count == 0)
            return null;

        var holder = CardInspectionRegistry.HoveredHandHolder(_ui.Hand, hovered, viewport.GetMousePosition());
        if (holder is null)
            return null;
        // A returning Fusion may be assigned to its card node before the
        // holder finishes rebinding. Only use the actual in-hand instance.
        var card = holder.CardNode?.Model;
        if (card is not null && hand.Contains(card, ReferenceEqualityComparer.Instance))
            return card;
        return hand.Contains(holder.CardModel, ReferenceEqualityComparer.Instance) ? holder.CardModel : null;
    }

    // Slot hover tips open synchronously. Use the same rendered card as the far-left preview
    // when possible, so both views choose the same dynamic description branch.
    internal NCard ShowHoveredMonster(CardModel card)
    {
        if (!CanShowPreview(CombatManager.Instance) || !_field.ContainsLiveMonster(card))
            return null;
        SetSource(card);
        RefreshPreview();
        return !_refreshSource && IsLive(_preview) && _preview.Visible ? _preview.RenderedCard : null;
    }

    internal bool CanShowPreview(CombatManager manager) =>
        !_released && manager is { IsInProgress: true, IsOverOrEnding: false, IsPaused: false }
        && IsLive(_ui) && _ui.IsVisibleInTree() && IsLive(_room)
        && IsLive(_ui.Hand)
        && ReferenceEquals(ActiveScreenContext.Instance?.GetCurrentScreen(), _room)
        && _tutorial?.IsOpen != true && !CardInspectionService.IsBusy
        && !_field.IsSlotDragging && !_ui.Hand.IsInCardSelection
        && !CardInspectionHoverTips.IsDraggingOrTargeting();

    internal Rect2 GetLeftRailBounds()
    {
        var top = Math.Max(CardTop, _field.PartyBottom + LayoutGap);
        return new Rect2(SideInset, top, Math.Max(0f, Math.Min(306f, Size.X * 0.24f)),
            Math.Max(0f, Size.Y - BottomHudClearance - top));
    }

    internal void InvalidateCard(CardModel card)
    {
        if (ReferenceEquals(card, _source))
            _refreshSource = true;
    }

    internal void Release()
    {
        if (_released)
            return;
        EndSession();
        Hide();
        QueueFree();
    }

    public override void _ExitTree() => EndSession();

    private void EndSession()
    {
        if (_released)
            return;
        _released = true;
        _tutorial?.Close();
        SetSource(null);
    }

    private static bool IsLive(Node node) =>
        GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion() && node.IsInsideTree();

    private void SetSource(CardModel card)
    {
        if (ReferenceEquals(_source, card))
            return;

        if (_source is not null)
            WatchSource(_source, false);
        _source = card;
        _retriedPreview = false;
        if (_source is not null)
            WatchSource(_source, true);
        _refreshSource = true;
        if (card is null)
        {
            ReleasePreview();
            if (IsLive(_health))
                _health.Hide();
        }
    }

    private void WatchSource(CardModel card, bool attach)
    {
        if (attach)
        {
            card.Upgraded += MarkSourceChanged;
            card.EnergyCostChanged += MarkSourceChanged;
            card.StarCostChanged += MarkSourceChanged;
            card.EnchantmentChanged += MarkSourceChanged;
            card.AfflictionChanged += MarkSourceChanged;
            card.KeywordsChanged += MarkSourceChanged;
            card.ReplayCountChanged += MarkSourceChanged;
            card.Forged += MarkSourceChanged;
        }
        else
        {
            card.Upgraded -= MarkSourceChanged;
            card.EnergyCostChanged -= MarkSourceChanged;
            card.StarCostChanged -= MarkSourceChanged;
            card.EnchantmentChanged -= MarkSourceChanged;
            card.AfflictionChanged -= MarkSourceChanged;
            card.KeywordsChanged -= MarkSourceChanged;
            card.ReplayCountChanged -= MarkSourceChanged;
            card.Forged -= MarkSourceChanged;
        }
    }

    private void MarkSourceChanged() => _refreshSource = true;

    private void RefreshPreview()
    {
        if (_source is null)
            return;

        var isOnField = _field.ContainsLiveMonster(_source);
        var bounds = GetCardBounds(isOnField);
        if (!bounds.HasArea())
        {
            SetPreviewVisible(false);
            return;
        }

        var display = GetDisplayContext(isOnField);
        if (_refreshSource)
        {
            ReleasePreview();
            _refreshSource = false;
            _preview = CardEffectPreviewPanel.Create(_source, new CardEffectSelectionPreview(), display, bounds);
            if (_preview is not null)
                AddChild(_preview);
        }
        if (!IsLive(_preview))
        {
            // Allow one more frame for native pooled nodes to settle.
            // A permanently unavailable preview must not rebuild every frame.
            _refreshSource = !_retriedPreview;
            _retriedPreview = true;
            SetPreviewVisible(false);
            return;
        }

        _preview.UpdateCombatHover(display, bounds);
        if (!IsLive(_preview.RenderedCard))
        {
            SetPreviewVisible(false);
            return;
        }

        SetPreviewVisible(true);
        if (isOnField)
            RenderHealth(_preview.HoverCardBounds);
        else
            _health.Hide();
    }

    private void ReleasePreview()
    {
        if (GodotObject.IsInstanceValid(_preview))
            _preview.Release();
        _preview = null;
    }

    private void SetPreviewVisible(bool visible)
    {
        if (IsLive(_preview))
            _preview.Visible = visible;
        if (!visible && IsLive(_health))
            _health.Hide();
    }

    private CardInspectionDisplayContext GetDisplayContext(bool isOnField)
    {
        if (isOnField)
            return new CardInspectionDisplayContext(MonsterFieldPile.FieldPileType, PretendPlayable: true);

        foreach (var holder in _ui.Hand.ActiveHolders)
        {
            if (IsLive(holder) && ReferenceEquals(holder.CardModel, _source) && IsLive(holder.CardNode))
                return CardInspectionRegistry.CaptureDisplay(holder.CardNode);
        }
        return new CardInspectionDisplayContext(PileType.Hand);
    }

    private Rect2 GetCardBounds(bool showHealth)
    {
        var rail = GetLeftRailBounds();
        var bottom = rail.End.Y;
        var width = rail.Size.X;
        var toOverlay = GetGlobalTransform().AffineInverse();
        var handToOverlay = toOverlay * _ui.Hand.CardHolderContainer.GetGlobalTransform();

        // The visible hand cards tween on focus. Reserve their destination
        // hit boxes so the preview can use its settled size from the first frame.
        foreach (var holder in _ui.Hand.ActiveHolders)
        {
            if (!IsLive(holder) || !holder.IsVisibleInTree())
                continue;
            var hitbox = holder.Hitbox;
            if (!IsLive(hitbox))
                continue;
            var handRect = handToOverlay * new Rect2(holder.TargetPosition + hitbox.Position, hitbox.Size);
            if (!rail.Intersects(handRect.Grow(LayoutGap)))
                continue;
            bottom = Math.Min(bottom, handRect.Position.Y - LayoutGap);
            width = Math.Min(width, handRect.Position.X - LayoutGap - rail.Position.X);
        }

        var fieldRect = toOverlay * _field.GetVisibleBounds();
        var aboveHand = FitAroundField(rail, fieldRect, bottom, showHealth);
        if (width <= 0 || width >= rail.Size.X)
            return aboveHand;

        // A lifted first card can clip just the lower right corner of the
        // rail. Fit alongside it if that leaves a larger, unobstructed card.
        var besideHand = FitAroundField(new Rect2(rail.Position, new Vector2(width, rail.Size.Y)),
            fieldRect, rail.End.Y, showHealth);
        var native = NCard.defaultSize;
        float ScaleFor(Rect2 area) => Math.Min(area.Size.X / native.X, area.Size.Y / native.Y);
        return ScaleFor(besideHand) > ScaleFor(aboveHand) ? besideHand : aboveHand;
    }

    private static Rect2 FitAroundField(Rect2 rail, Rect2 fieldRect, float bottom, bool showHealth)
    {
        var top = rail.Position.Y;
        if (fieldRect.HasArea() && rail.Intersects(fieldRect.Grow(LayoutGap)))
        {
            var endAbove = fieldRect.Position.Y - LayoutGap;
            var startBelow = fieldRect.End.Y + LayoutGap;
            if (bottom - startBelow >= endAbove - top)
                top = startBelow;
            else
                bottom = Math.Min(bottom, endAbove);
        }

        var availableHeight = Math.Max(0f, bottom - top - (showHealth ? HealthLineHeight : 0f));
        return new Rect2(rail.Position.X, top, rail.Size.X, availableHeight);
    }

    private void RenderHealth(Rect2 cardBounds)
    {
        var health = MonsterFieldHealthService.PeekHealth(_source);
        var label = LocManager.Instance?.Language == "zhs" ? "生命" : "HP";
        var text = $"{label} {health.CurrentHp}/{health.MaxHp}";
        if (_health.Text != text)
            _health.Text = text;
        _health.Position = new Vector2(cardBounds.Position.X, cardBounds.End.Y + 2f);
        _health.Size = new Vector2(cardBounds.Size.X, HealthLineHeight - 2f);
        _health.Show();
    }
}
