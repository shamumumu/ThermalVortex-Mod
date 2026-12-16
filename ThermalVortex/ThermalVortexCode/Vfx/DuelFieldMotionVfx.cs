using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// Board-local drawing only. Faces keep their normal tweens, hit boxes, card
// models and draw order. The board owns the lifetime of all references here.
internal sealed partial class DuelFieldMotionVfx : Node2D
{
    private const string NodeName = "DuelFieldMotion";
    private static readonly Color Ice = new("80efff");
    private static readonly Color Gold = new("ffcb63");
    private static readonly Color White = new("fffce6");
    private static readonly Color Azure = new("398fff");
    private static readonly Color Rose = new("ff947c");

    private enum Effect { Entry, Link, Swap, Shift, Slide }
    private sealed class Motion(Effect effect, CardModel card, float duration)
    {
        internal readonly Effect Kind = effect;
        internal readonly CardModel Card = card;
        internal readonly float Duration = duration;
        internal CardModel Source;
        internal Vector2 Offset;
        internal float Age;
        internal bool Started;
    }

    private readonly record struct Slot(int Index, Rect2 Rect, Control Face)
    {
        internal Vector2 Anchor => Rect.Position + Face.Position + Rect.Size * new Vector2(.5f, .28f);
        internal float Scale => Rect.Size.Y / 100f;
        internal bool Live => GodotObject.IsInstanceValid(Face) && Face.IsInsideTree() && !Face.IsQueuedForDeletion();
    }

    private readonly Dictionary<CardModel, Slot> _slots = new(ReferenceEqualityComparer.Instance);
    private readonly List<Motion> _motions = [];
    private readonly List<(CardModel Card, Texture2D Art)> _reservations = [];
    private readonly List<Rect2> _empty = [];
    internal Player Viewer { get; set; }
    private float _time;
    private readonly Vector2[] _line = new Vector2[15];

    public DuelFieldMotionVfx()
    {
        Name = NodeName;
        ZIndex = 4;
    }

    public override void _Ready() => SetProcess(false);

    public override void _ExitTree()
    {
        _motions.Clear();
        _reservations.Clear();
        _empty.Clear();
        _slots.Clear();
    }

    // This is a visual placeholder only. Never put a reservation in the
    // interactive slot list, health system, stage or relic counter.
    internal static void Reserve(CardModel card)
    {
        if (card is not PoleMonsterCard)
            return;
        ThermalVortexCombatVfx.PlaySafe(NodeName, () =>
        {
            var board = NCombatRoom.Instance?.Ui?.GetNodeOrNull<DuelFieldMotionVfx>(
                $"{MonsterFieldUi.NodeName}/{NodeName}");
            if (!IsInstanceValid(board) || !board.IsInsideTree() || board.IsQueuedForDeletion()
                || !SharedMonsterField.Contains(board.Viewer, card.Owner)
                || board._reservations.Any(r => ReferenceEquals(r.Card, card))
                || SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant
                || card.Portrait is not { } portrait)
                return;
            board._reservations.Add((card, portrait));
            board.SetProcess(true);
        });
    }

    // The inner play commits before its caller. Associate the two real entities
    // here, but wait for both to be displayed before showing current between them.
    internal static void Linked(CardModel source, CardModel summoned) =>
        ThermalVortexCombatVfx.PlaySafe(NodeName, () =>
        {
            var host = ChaosPhantomCopyService.ResolveEffectHost(source);
            if (host is null || ReferenceEquals(host, summoned) || !MonsterFieldService.IsOnField(summoned))
                return;
            var view = NCombatRoom.Instance?.Ui?.GetNodeOrNull<DuelFieldMotionVfx>(
                $"{MonsterFieldUi.NodeName}/{NodeName}");
            if (GodotObject.IsInstanceValid(view) && view.IsInsideTree() && !view.IsQueuedForDeletion())
                view.Add(new Motion(Effect.Link, summoned, .63f) { Source = host });
        });

    internal void Entered(CardModel card) => Add(new Motion(Effect.Entry, card, .49f));

    private void Add(Motion motion)
    {
        if (SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant)
            return;
        if (motion.Kind is Effect.Entry or Effect.Link)
        {
            // Give simultaneous arrivals separate glints without delaying play.
            var delay = 0f;
            foreach (var active in _motions)
                if (active.Kind == motion.Kind)
                    delay = Math.Max(delay, .085f - active.Age);
            motion.Age = -Math.Min(.24f, delay);
        }
        _motions.Add(motion);
        SetProcess(true);
    }

    internal void Bind(IReadOnlyList<CardModel> cards, IReadOnlyList<Control> faces, Func<int, Rect2> rect)
    {
        if (_slots.Count > 0)
        {
            var reorder = _slots.Count == cards.Count && cards.All(_slots.ContainsKey);
            for (var i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                if (!_slots.TryGetValue(card, out var old) || old.Index == i)
                    continue;
                // MoveFrom has already preserved the in-flight position. A new
                // action supersedes this card's previous trail, never its effect.
                _motions.RemoveAll(m => ReferenceEquals(m.Card, card)
                    && m.Kind is Effect.Swap or Effect.Shift or Effect.Slide);
                var delta = faces[i].Position;
                if (delta.IsZeroApprox())
                    continue;
                var kind = !reorder ? Effect.Slide :
                    _slots[cards[old.Index]].Index == i ? Effect.Swap : Effect.Shift;
                Add(new Motion(kind, card, .61f) { Offset = delta });
            }
        }
        _slots.Clear();
        for (var i = 0; i < cards.Count; i++)
            _slots[cards[i]] = new Slot(i, rect(i), faces[i]);
        _empty.Clear();
        for (var i = cards.Count; i < faces.Count; i++)
            _empty.Add(rect(i));
    }

    private bool Find(CardModel card, out Slot slot) =>
        _slots.TryGetValue(card, out slot) && slot.Live;

    // A paid material may disappear before the next frame. Retain only the
    // visual position, never a reference to a paid card or its retired slot.
    internal static DuelThreadOrigin? Capture(CardModel card)
    {
        try
        {
            var art = NCombatRoom.Instance?.Ui?.GetNodeOrNull<DuelFieldMotionVfx>(
                $"{MonsterFieldUi.NodeName}/{NodeName}");
            if (IsInstanceValid(art) && art.IsInsideTree() && !art.IsQueuedForDeletion()
                && art.Find(card, out var slot))
                return new DuelThreadOrigin(art, slot.Anchor - Vector2.Down * (20 * slot.Scale), slot.Scale);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info("Field anchor unavailable: " + ex.Message);
        }
        return null;
    }

    public override void _Process(double delta)
    {
        try
        {
            var mode = SaveManager.Instance?.PrefsSave?.FastMode;
            if (mode == FastModeType.Instant ||
                CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false })
            {
                _motions.Clear();
                _reservations.Clear();
            }
            var elapsed = (float)delta * (mode == FastModeType.Fast ? 2 : 1);
            _time += elapsed;
            _reservations.RemoveAll(r => !MonsterFieldService.IsPending(r.Card)
                || MonsterFieldService.IsOnField(r.Card) || !SharedMonsterField.Contains(Viewer, r.Card.Owner));
            var visible = IsVisibleInTree();
            for (var i = _motions.Count - 1; i >= 0; i--)
            {
                var m = _motions[i];
                if (!visible || !Find(m.Card, out _) || (m.Source is not null && !Find(m.Source, out _)))
                {
                    // A source can still be waiting for the native play wrapper
                    // to put it in its reserved slot. Never invent a destination.
                    if (!m.Started && m.Source is not null && MonsterFieldService.IsPending(m.Source)
                        && MonsterFieldService.IsOnField(m.Card))
                        continue;
                    if (!m.Started && MonsterFieldService.IsOnField(m.Card)
                        && (m.Source is null || MonsterFieldService.IsOnField(m.Source))
                        && (m.Age += elapsed) < .25f)
                        continue;
                    _motions.RemoveAt(i);
                    continue;
                }
                m.Started = true;
                m.Age += elapsed;
                if (m.Age >= m.Duration)
                    _motions.RemoveAt(i);
            }
            SetProcess(_motions.Count != 0 || _reservations.Count != 0);
            QueueRedraw();
        }
        catch (Exception ex)
        {
            _motions.Clear();
            _reservations.Clear();
            SetProcess(false);
            QueueRedraw();
            MainFile.Logger.Info($"Field motion stopped: {ex.Message}");
        }
    }

    public override void _Draw()
    {
        for (var i = 0; i < Math.Min(_empty.Count, _reservations.Count); i++)
        {
            var texture = _reservations[i].Art;
            var rect = _empty[i];
            var dim = rect.Size * new Vector2(.85f, .73f);
            var bounds = new Rect2(rect.Position + rect.Size * new Vector2(.075f,.055f), dim);
            var full = texture.GetSize();
            if (dim.X <= 0 || dim.Y <= 0 || full.X <= 0 || full.Y <= 0)
                continue;
            var region = dim / Math.Max(dim.X / full.X, dim.Y / full.Y);
            var alpha = .45f + .09f * Mathf.Cos(_time * 6);
            DrawTextureRectRegion(texture, bounds, new Rect2((full - region) * .5f, region),
                new Color(Colors.White, alpha));
            DrawLine(bounds.Position, bounds.Position + Vector2.Right * dim.X, Tint(Ice, alpha), 2, true);
        }
        foreach (var m in _motions)
        {
            if (!m.Started || m.Age <= 0 || !Find(m.Card, out var slot))
                continue;
            var p = m.Age / m.Duration;
            if (m.Kind == Effect.Entry)
                Arrival(slot, p);
            else if (m.Kind == Effect.Link)
            {
                if (Find(m.Source, out var source))
                    Current(source, slot, p);
            }
            else
                Trail(slot, m, p);
        }
    }

    private static float Ease(float p) => Mathf.SmoothStep(0, 1, Mathf.Clamp(p, 0, 1));
    private static Color Tint(Color color, float strength) => new(color, Mathf.Clamp(strength, 0, 1));

    private void Spark(Vector2 at, float size, Color color, float alpha)
    {
        if (size < .2f || alpha <= .01f)
            return;
        DrawCircle(at, size * .72f, Tint(color, .18f * alpha));
        var up = Vector2.Up * size;
        var side = Vector2.Right * size;
        DrawLine(at - up, at + up, Tint(color, alpha), 2.3f, true);
        DrawLine(at - side, at + side, Tint(White, alpha), 1.5f, true);
        DrawCircle(at, size * .23f, Tint(White, alpha));
    }

    private void Arrival(Slot slot, float p)
    {
        var scale = slot.Scale;
        var top = slot.Anchor - new Vector2(0, 26 * scale);
        var energy = 1 - Ease((p - .21f) / .79f);
        for (var sign = -1; sign <= 1; sign += 2)
        {
            var edge = top + new Vector2(sign * 33f, 0) * scale;
            var at = top.Lerp(edge, Ease(p * 2)) + new Vector2(0, 50 * Ease((p - .5f) * 2)) * scale;
            DrawLine(top.Lerp(edge, Ease(p * 2)), at, Tint(Gold, .72f * energy), 2.5f * scale, true);
            Spark(at, scale * (4 + 8 * energy), Gold, energy);
        }
    }

    private void Current(Slot source, Slot target, float p)
    {
        var a = source.Anchor;
        var b = target.Anchor;
        var scale = target.Scale;
        if (a.DistanceSquaredTo(b) < 4)
            return;
        var side = (b - a).Normalized().Orthogonal();
        var head = Ease(p / .37f);
        var energy = Ease(p * 11) * (1 - Ease((p - .54f) / .46f));
        var beat = Mathf.Floor(p * 17);
        for (var strand = 0; strand < 3; strand++)
        {
            for (var i = 0; i < _line.Length; i++)
            {
                var u = i / (float)(_line.Length - 1);
                var zig = Mathf.Sin(i * 73.16f + beat * 9.41f + strand * 67.43f);
                var bow = (strand - 1) * 9 + zig * (i % 2 == 0 ? 5 : 10);
                _line[i] = a.Lerp(b, head * u) + side * (Mathf.Sin(u * Mathf.Pi) * scale * bow);
            }
            DrawPolyline(_line, Tint(Azure, energy * .23f), 7 * scale, true);
            DrawPolyline(_line, Tint(strand == 1 ? White : strand == 2 ? Gold : Ice, energy),
                strand == 1 ? 2.3f : 1.3f, true);
        }
        Spark(a, 10 * scale, Ice, energy);
        Spark(a.Lerp(b, head), (10 + 9 * Mathf.Sin(head * Mathf.Pi)) * scale, Ice, energy);
        if (head >= .99f)
            DrawArc(b, (7 + 22 * Ease((p - .36f) / .64f)) * scale, 0, Mathf.Tau, 28,
                Tint(Ice, energy * (1 - p)), 1.8f, true);
    }

    private void Trail(Slot slot, Motion motion, float p)
    {
        var scale = slot.Scale;
        var slide = motion.Kind == Effect.Slide;
        var right = motion.Offset.X < 0;
        var hue = slide ? Ice : right ? Gold : motion.Kind == Effect.Swap ? Ice : Rose;
        var strength = (slide ? .44f : 1) * Ease(p / .14f) * (1 - Ease((p - .64f) / .36f));
        var edge = slot.Anchor + new Vector2(0, right ? -25 : 43) * scale;
        var dest = edge - slot.Face.Position;
        var from = dest + motion.Offset;
        var bend = new Vector2(0, (right ? -1 : 1) * scale * (slide ? 6 : 19));
        var origin = from.Lerp(edge, Ease((p - .33f) / .59f));
        if (edge.DistanceSquaredTo(origin) > 1)
        {
            for (var i = 0; i < _line.Length; i++)
            {
                var u = i / (float)(_line.Length - 1);
                _line[i] = origin.Lerp(edge, u) + bend * (Mathf.Sin(Mathf.Pi * u) * strength);
            }
            DrawPolyline(_line, Tint(hue, .19f * strength), scale * 9, true);
            DrawPolyline(_line, Tint(hue, .95f * strength), scale * 3.3f, true);
            DrawPolyline(_line.AsSpan(7), Tint(White, strength), 1.2f, true);
            Spark(edge, scale * 10, hue, strength);
        }
        if (!slide && p > .63f)
        {
            var flash = Mathf.Sin((p - .63f) / .37f * Mathf.Pi);
            Spark(dest, (4 + 11 * flash) * scale, hue, flash);
        }
    }
}
