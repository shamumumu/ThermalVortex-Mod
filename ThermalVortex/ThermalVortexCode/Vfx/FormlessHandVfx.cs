using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Pooling;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.CardInspection;
using ThermalVortex.ThermalVortexCode.Extensions;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// One canvas per play. No independent card models, hitboxes, input locks or combat timers.
internal partial class FormlessHandVfx : Node2D
{
    internal sealed record Original(NHandCardHolder Holder, NCard View);
    private sealed record Motion(CardModel Model, NCard View, float Start, bool Gift, int Lane);

    private readonly Dictionary<CardModel, Vector2> _origins = new(ReferenceEqualityComparer.Instance);
    private readonly List<Motion> _motions = [];
    private Player _taker;
    private Player _ally;
    private NCardGrid _grid;
    private Texture2D _coin;
    private float _time;
    private float _speed;
    private float _nextToss;
    private int _count;
    private bool _selecting;
    private bool _finished;

    private static bool Live(Node node) =>
        GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    internal static FormlessHandVfx Begin(Player taker, Player ally)
    {
        try
        {
            var ui = NCombatRoom.Instance?.Ui;
            if (!Live(ui) || !Live(ui.Hand))
                return null;

            var speed = SaveManager.Instance?.PrefsSave?.FastMode switch
            {
                FastModeType.Instant => 0f,
                FastModeType.Fast => 1.75f,
                _ => 1f
            };
            var canvas = new FormlessHandVfx
            {
                Name = "FormlessHands", ZIndex = 30, ProcessPriority = 100,
                _taker = taker, _ally = ally, _speed = speed,
                _selecting = speed > 0 && LocalContext.IsMe(taker)
            };
            ui.AddChild(canvas);
            return canvas;
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info($"Formless hand UI unavailable: {ex.Message}");
            return null;
        }
    }

    // The chooser's grid is gone by the time the multiplayer choice returns. Sample
    // only the last visible positions; grid nodes are pooled and must never be moved.
    private void RememberGrid()
    {
        if (NOverlayStack.Instance?.Peek() is not NSimpleCardSelectScreen screen || !screen.IsVisibleInTree())
            return;
        if (!Live(_grid) || !screen.IsAncestorOf(_grid))
            _grid = screen.GetNodeOrNull<NCardGrid>("%CardGrid");
        if (!Live(_grid))
            return;

        _origins.Clear();
        var inverse = GetGlobalTransformWithCanvas().AffineInverse();
        foreach (var holder in _grid.CurrentlyDisplayedCardHolders)
        {
            var view = holder.CardNode;
            if (!Live(view) || !view.IsVisibleInTree() || view.Model is not { } model
                || !ReferenceEquals(model.Pile, _ally.PlayerCombatState?.Hand))
                continue;
            var center = view.Body.GetGlobalTransformWithCanvas().Origin;
            if (GetViewportRect().HasPoint(center))
                _origins[model] = inverse * center;
        }
    }

    internal Original BeforeTransfer(CardModel card)
    {
        _selecting = false;
        _grid = null;
        if (!Live(this))
            return null;
        try
        {
            var hand = NPlayerHand.Instance;
            if (LocalContext.IsMe(_ally) && Live(hand) && hand.GetCardHolder(card) is NHandCardHolder holder)
                return new Original(holder, holder.CardNode);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info($"Formless hand source: {ex.Message}");
        }
        return null;
    }

    internal void Grab(CardModel card, Original original)
    {
        if (!Live(this))
            return;
        try
        {
            var hand = NPlayerHand.Instance;
            var view = original?.View;
            if (Live(hand) && original?.Holder is { } holder && Live(holder)
                && holder.GetParent() == hand.CardHolderContainer
                && (holder.CardNode is null || ReferenceEquals(holder.CardNode, view))
                && (!Live(view) || !holder.IsAncestorOf(view)))
            {
                // GiveToAnotherPlayer has already reparented the real card for its
                // native flight. Only collapse the vacated slot, never touch that flight.
                hand.RemoveCardHolder(holder);
            }
            if (Live(hand) && LocalContext.IsMe(_taker) && ReferenceEquals(card.Owner, _taker))
                view = Receive(hand, card);
            if (_speed > 0)
                _motions.Add(new Motion(card, view, _time, false, _count++));
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info($"Formless hand grab: {ex}");
        }
    }

    private NCard Receive(NPlayerHand hand, CardModel card)
    {
        // A remote hand normally has no NCard on this client. In that case the
        // game's ownership transfer skips its UI branch, even for a successful add.
        var pile = card.Pile?.Type;
        if (pile is not (PileType.Hand or PileType.Discard))
            return null;
        var existing = hand.GetCard(card) ?? NCard.FindOnTable(card, PileType.Hand);
        if (Live(existing))
            return existing;
        if (_speed == 0 && pile == PileType.Discard)
            return null;

        var ui = NCombatRoom.Instance.Ui;
        var start = _origins.TryGetValue(card, out var point) ? point : Anchor(_ally);
        var view = NCard.Create(card, ModelVisibility.Visible);
        if (view is null)
            return null;

        try
        {
            ui.AddChild(view);
            view.UpdateVisuals(pile.Value, CardPreviewMode.Normal);
            view.GlobalPosition = ToGlobal(start);
            if (pile == PileType.Hand)
            {
                // Add retains the starting global position on the holder and computes
                // the actual fan slot. Leave all interpolation and input to the game.
                return hand.Add(view, -1)?.CardNode;
            }
            var fly = NCardFlyVfx.Create(view, PileType.Discard, false, _taker.Character.TrailPath);
            if (fly is not null)
            {
                ui.AddChild(fly);
                return view;
            }
        }
        catch
        {
            if (GodotObject.IsInstanceValid(view) && !view.IsQueuedForDeletion()
                && (view.GetParent() is null || ReferenceEquals(view.GetParent(), ui)))
                FreeUnclaimed(view);
            throw;
        }
        FreeUnclaimed(view);
        return null;
    }

    private static void FreeUnclaimed(NCard view)
    {
        view.GetParent()?.RemoveChild(view);
        NodePool.Free(view);
    }

    internal void Toss(CardModel smile)
    {
        if (!Live(this) || _speed == 0)
            return;
        try
        {
            _coin ??= ResourceLoader.Load<Texture2D>("vfx/smile_gift.png".ImagePath());
            if (_coin is null)
                return;
            var start = Mathf.Max(_nextToss, _time + 0.09f);
            _nextToss = start + 0.095f;
            _motions.Add(new Motion(smile, null, start, true, _count - 1));
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info($"Formless hand return: {ex.Message}");
        }
    }

    internal void Finish()
    {
        if (!Live(this))
            return;
        _finished = true;
        _selecting = false;
        _grid = null;
        _origins.Clear();
        if (_motions.Count == 0)
            QueueFree();
    }

    public override void _Process(double delta)
    {
        if (_selecting)
        {
            try { RememberGrid(); }
            catch (Exception ex)
            {
                _selecting = false;
                MainFile.Logger.Info($"Formless hand grid: {ex.Message}");
            }
        }
        _time += (float)delta * _speed;
        for (int i = _motions.Count - 1; i >= 0; --i)
        {
            var motion = _motions[i];
            if (_time - motion.Start > (motion.Gift ? 0.76f : 0.46f))
                _motions.RemoveAt(i);
        }
        if (_finished && _motions.Count == 0)
            QueueFree();
        else if (_motions.Count > 0 || !_selecting && _count > 0)
            QueueRedraw();
    }

    private Vector2 Anchor(Player player)
    {
        var character = NCombatRoom.Instance?.GetCreatureNode(player.Creature);
        var point = Live(character)
            ? character.GetCanvasTransform() * character.VfxSpawnPosition
            : GetViewportRect().GetCenter();
        return GetGlobalTransformWithCanvas().AffineInverse() * point + Vector2.Up * 66f;
    }

    internal static bool Locate(CanvasItem canvas, NCard view, CardModel card, float height,
        out Vector2 point, out float angle, out float width)
    {
        point = default;
        angle = width = 0;
        if (!Live(view) || !ReferenceEquals(view.Model, card) || !view.IsVisibleInTree()
            || view.Modulate.A < 0.03f)
            return false;
        var face = CardInspectionRegistry.GetCardFace(view);
        if (!Live(face) || face.Size.X <= 0 || face.Size.Y <= 0)
            return false;
        var transform = canvas.GetGlobalTransformWithCanvas().AffineInverse() * face.GetGlobalTransformWithCanvas();
        point = transform * (face.Size * new Vector2(0.5f, height));
        angle = transform.X.Angle();
        width = transform.X.Length() * face.Size.X;
        return width > 2f;
    }

    private static float Step(float a, float b, float t) => Mathf.SmoothStep(0f, 1f, (t - a) / (b - a));

    public override void _Draw()
    {
        try
        {
            foreach (var motion in _motions)
            {
                var t = _time - motion.Start;
                if (t < 0)
                    continue;
                if (motion.Gift)
                    DrawToss(motion, t);
                else
                    DrawGrab(motion, t);
            }
        }
        catch (Exception ex)
        {
            _motions.Clear();
            MainFile.Logger.Info($"Formless hand drawing: {ex.Message}");
        }
    }

    private void DrawGrab(Motion motion, float t)
    {
        if (!Locate(this, motion.View, motion.Model, 0.035f, out var edge, out var angle, out var width))
        {
            // Other teammates see the exchange between avatars, never a revealed hand.
            if (motion.View is not null || LocalContext.IsMe(_taker) || LocalContext.IsMe(_ally))
                return;
            var p = Step(0.07f, 0.35f, t);
            edge = Anchor(_ally).Lerp(Anchor(_taker), p) + Vector2.Up * (50 * Mathf.Sin(Mathf.Pi * p));
            width = 135;
        }
        var mirror = (motion.Lane & 1) != 0;
        var reach = Step(0, 0.075f, t);
        var release = Step(0.265f, 0.45f, t);
        var grip = Step(0.045f, 0.125f, t) * (1 - release);
        var scale = Mathf.Min(1.7f, width / 125f);
        var retreat = new Vector2(mirror ? 115 : -115, -58).Rotated(angle) * scale;
        var contact = edge + retreat * (1 - reach + release);
        FormlessHandArt.Hand(this, contact, scale * (0.4f + 0.6f * reach) * (1 - release), angle, grip, mirror);
        var flash = Mathf.Sin(Mathf.Pi * Mathf.Clamp((t - 0.06f) / 0.14f, 0f, 1f));
        FormlessHandArt.Spark(this, edge + Vector2.Right.Rotated(angle) * width * 0.32f, 14 * flash * scale, new Color("a5fff1"));
    }

    private void DrawToss(Motion motion, float t)
    {
        var from = Anchor(_taker);
        var to = Anchor(_ally);
        var hand = NPlayerHand.Instance;
        if (LocalContext.IsMe(_ally) && Live(hand) && ReferenceEquals(motion.Model.Pile, _ally.PlayerCombatState?.Hand)
            && Locate(this, hand.GetCard(motion.Model), motion.Model, 0.28f, out var portrait, out _, out _))
            to = portrait;
        var flight = Mathf.Clamp((t - 0.13f) / 0.45f, 0, 1);
        var arc = Mathf.Sin(Mathf.Pi * flight);
        var lift = 95 + 28 * (motion.Lane % 3);
        var side = from.X > to.X;
        var launch = Step(0, 0.09f, t) * (1 - Step(0.15f, 0.31f, t));
        FormlessHandArt.Hand(this, from + Vector2.Down * (32 - launch * 10), launch * 1.15f,
            (side ? 0.32f : -0.32f) * launch, 1 - Step(0.05f, 0.16f, t), side, true);

        Vector2 Path(float f) => from.Lerp(to, f) + Vector2.Up * (lift * Mathf.Sin(Mathf.Pi * f));
        var center = Path(flight);
        var radius = (29 + 18 * arc) * Step(0, 0.1f, t) * (1 - Step(0.59f, 0.73f, t));
        for (int i = 1; i <= 6 && flight > 0 && flight < 1; i++)
        {
            var last = Path(Mathf.Max(0, flight - i * 0.03f));
            DrawLine(center, last, new Color(1, 0.68f, 0.22f, 0.64f - i * 0.09f), 9 - i, true);
            center = last;
        }
        FormlessHandArt.Coin(this, _coin, Path(flight), radius, -0.23f * arc,
            Mathf.Cos(Mathf.Tau * Step(0, 0.65f, flight)), Mathf.Sin(Mathf.Pi * Step(0.42f, 0.62f, t)));
        var burst = Mathf.Sin(Mathf.Pi * Step(0.54f, 0.75f, t));
        for (int i = 0; i < 5; i++)
            FormlessHandArt.Spark(this, to + Vector2.Up.Rotated(i * Mathf.Tau / 5f) * (20 + 33 * burst),
                (i % 2 == 0 ? 13 : 8) * burst, new Color("ffe996"));
    }
}
