using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// The native cast owns the release cue. None of the animation gates the
// move to hand, owns a card view, or needs another player's hand contents.
internal sealed partial class MonsterRebornVfx : Node2D
{
    private const float CastLead = .72f;
    private const float ShortLead = .22f;
    private Creature _owner;
    private object _combat;
    private Control _bounds;
    private Sprite2D _sprite;
    private bool _local;
    private bool _released;
    private bool _struck;
    private bool _finished;
    private float _lead = CastLead;
    private float _time = -CastLead;
    private CardModel _reward;
    private float _flightStart = -1;

    private static bool Live(Node node) =>
        IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    internal static MonsterRebornVfx Begin(CardModel source)
    {
        MonsterRebornVfx effect = null;
        try
        {
            var ui = NCombatRoom.Instance?.Ui;
            var owner = source.Owner;
            var actor = owner.Creature.GetCreatureNode();
            if (SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant
                || !Live(ui) || !Live(actor) || !Live(actor.Hitbox))
                return null;

            effect = new MonsterRebornVfx
            {
                Name = "MonsterReborn", ZIndex = 30,
                _owner = owner.Creature, _combat = owner.Creature.CombatState,
                _bounds = actor.Hitbox, _local = LocalContext.IsMe(owner),
                _sprite = actor.Visuals?.FindChild("YugiSprite", true, false) as Sprite2D
            };
            ui.AddChild(effect);
            return effect;
        }
        catch (Exception ex)
        {
            if (IsInstanceValid(effect))
                effect.QueueFree();
            MainFile.Logger.Info("Monster Reborn VFX skipped: " + ex.Message);
            return null;
        }
    }

    // On a skipped gesture, overlap the whole short lead with the pile move.
    internal void Release(bool playedNative)
    {
        _released = true;
        if (!playedNative)
            _lead = ShortLead;
        _time = playedNative ? 0 : -_lead;
    }

    internal void Follow(CardModel added)
    {
        if (_local)
            _reward = added;
    }

    internal void FinishSelection() => _finished = true;

    public override void _Process(double delta)
    {
        try
        {
            var mode = SaveManager.Instance?.PrefsSave?.FastMode;
            if (mode == FastModeType.Instant || (_finished && !_released)
                || !Live(_bounds) || !_owner.IsAlive || !ReferenceEquals(_owner.CombatState, _combat)
                || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } manager)
            {
                QueueFree();
                return;
            }
            if (manager.IsPaused)
                return;

            // Grand's 12th frame uses the native clock, even in fast mode.
            var speed = mode == FastModeType.Fast ? 1.75f : 1f;
            _time = _released
                ? _time + (float)delta * speed
                : Mathf.Min(-.008f, _time + (float)delta);
            if (_released && _time >= 0 && !_struck)
            {
                _struck = true;
                VfxAudioPlayback.TryStart(this, MainFile.ResPath + "/audio/vfx/monster_reborn.ogg", speed);
            }
            if (_finished && _time > Mathf.Max(.90f, _flightStart + .61f))
                QueueFree();
            else
                QueueRedraw();
        }
        catch (Exception ex)
        {
            StopDrawing(ex);
        }
    }

    public override void _Draw()
    {
        try
        {
            if (IsQueuedForDeletion() || !Live(_bounds) || _bounds.Size.Y <= 0)
                return;
            var inverse = GetGlobalTransformWithCanvas().AffineInverse();
            var bounds = inverse * _bounds.GetGlobalTransformWithCanvas();
            var scale = Mathf.Clamp(bounds.Y.Length() * _bounds.Size.Y / 330f, .45f, 1.35f);
            var facing = Live(_sprite) && ((inverse * _sprite.GetGlobalTransformWithCanvas()).X.X < 0 ^ _sprite.FlipH)
                ? -1f : 1f;
            var contact = bounds * (_bounds.Size * .5f) + new Vector2(286 * facing, -53) * scale;
            if (_time < .50f)
            {
                DrawSetTransform(contact, 0, new Vector2(facing * scale, scale));
                DrawReach(Mathf.Clamp(1 + _time / _lead, 0, 1), Mathf.Max(0, _time));
                DrawSetTransform(Vector2.Zero);
            }

            if (_time < .14f || _reward?.Pile?.Type != PileType.Hand
                || NPlayerHand.Instance is not { } hand || !Live(hand)
                || !FormlessHandVfx.Locate(this, hand.GetCard(_reward), _reward, .21f,
                    out var end, out var angle, out var width))
                return;

            // Re-read the actual card after any change to the fan.
            if (_flightStart < 0)
                _flightStart = _time;
            DrawReturn(contact, end, angle, width, scale, _time - _flightStart);
        }
        catch (Exception ex)
        {
            StopDrawing(ex);
        }
    }

    private void StopDrawing(Exception ex)
    {
        QueueFree();
        MainFile.Logger.Info("Monster Reborn VFX stopped: " + ex.Message);
    }

    // Local (0,0) is the fingertip touching the long lower ray of the star in G.
    private static readonly Color Ink = new("0b0b0b");
    private static readonly Color Paper = new("f8f8f8");

    private void DrawReach(float reach, float age)
    {
        var open = Mathf.SmoothStep(.04f, .59f, reach);
        var vanish = Mathf.SmoothStep(.11f, .42f, age);
        var light = Mathf.SmoothStep(0, .055f, age) * (1 - Mathf.SmoothStep(.06f, .22f, age));
        var strength = open * (1 - vanish);
        if (strength > .008f)
        {
            var spread = .45f + .55f * open + .13f * light;
            var black = new Color(Ink, strength * .95f);
            // The outer brush and rising white horizon have distinct centres.
            Wash(new Vector2(0, 6), new Vector2(148, 156) * spread, black);
            var rise = Mathf.SmoothStep(.14f, .95f, reach);
            var radius = new Vector2(138, 78) * (spread + light * .14f);
            Wash(new Vector2(0, 94 + (1 - rise) * 35), radius, new Color(Paper, strength));

            var curl = 1 - Mathf.SmoothStep(.23f, .90f, reach) + .38f * vanish;
            var shift = new Vector2(-10, 35) * (1 - rise) + new Vector2(-6, 18) * vanish;
            var indexCurl = 1 - Mathf.SmoothStep(.30f, 1, reach) + .43f * vanish;
            DrawHand(shift, curl, indexCurl, new Color(Ink, strength));
        }

        var ignite = Mathf.SmoothStep(.12f, .6f, reach) * (1 - Mathf.SmoothStep(.085f, .26f, age));
        if (ignite > .01f)
        {
            var center = Vector2.Up * (71 - 7 * light);
            var size = ignite * (1 + light * .7f);
            Star(center, 43 * size, 42 * size, 71 * ignite + 15 * light, new Color(Paper, ignite));
            DrawLine(center, Vector2.Up * (71 - 68 * ignite), new Color(Colors.White, ignite), 1.1f, true);
        }
        if (age <= 0)
            return;

        // A compressed white stroke snaps open, then peels off into flecks.
        var fling = 1 - Mathf.Pow(1 - Mathf.Min(1, age / .46f), 3);
        var fade = 1 - Mathf.SmoothStep(.095f, .46f, age);
        if (light > .01f)
        {
            DrawCircle(Vector2.Zero, 53 * light, new Color(Colors.White, .17f * light));
            Star(Vector2.Zero, 193 * light, 98 * light, 105 * light, new Color(Colors.White, light));
        }
        for (var i = 0; i < 17 && fade > .01f; i++)
        {
            var dir = Vector2.FromAngle(2.4f * i + .28f);
            var point = dir * (10 + fling * (131 + 56 * Mathf.Sin(7.7f * i)));
            point.Y -= 64 * age - 130 * age * age;
            var tint = (i % 3 == 0) ? Ink : Paper;
            DrawLine(point - dir * (26 * fade), point, new Color(tint, fade), (2 + i % 4) * fade, true);
        }
    }

    // Stable bristle marks follow the spreading wash, without frame noise.
    private void Wash(Vector2 center, Vector2 radius, Color tint)
    {
        const int count = 72;
        Span<Vector2> rim = stackalloc Vector2[count];
        for (var i = 0; i < count; i++)
        {
            var u = Vector2.FromAngle(i * Mathf.Tau / count);
            var noise = Mathf.Sin(i * 41.76f) + .52f * Mathf.Sin(i * 7.3f);
            var edge = center + radius * u;
            rim[i] = edge + u * (noise * 2.8f);
            if (i % 2 == 0)
                DrawLine(edge - u * 3, edge + u * (6 + noise * 4) + u.Orthogonal() * 10,
                    new Color(tint, tint.A * .58f), 1.5f, true);
        }
        DrawColoredPolygon(rim, tint, default, null);
    }

    private void DrawHand(Vector2 offset, float curl, float indexCurl, Color color)
    {
        // The wrist is planted at the lower edge while the palm rises.
        Span<Vector2> palm = stackalloc Vector2[]
        {
            new Vector2(-55, 177) + offset * .5f, new Vector2(-47, 135) + offset, new Vector2(-56, 104) + offset,
            new Vector2(-49, 93) + offset, new Vector2(-34, 87) + offset, new Vector2(-27, 70) + offset,
            new Vector2(-4, 71) + offset, new Vector2(17, 82) + offset, new Vector2(30, 100) + offset,
            new Vector2(28, 115) + offset, new Vector2(3, 138) + offset, new Vector2(-5, 177) + offset * .5f
        };
        DrawColoredPolygon(palm, color, default, null);

        // Joint vectors at full extension. Bend each phalanx around its parent
        // rather than scaling the silhouette; the index is the last to uncurl.
        Finger(new Vector2(-45, 110) + offset, new(-6,-17), new(-7,-16), new(-10,-7), 12, -.5f * curl, color);
        Finger(new Vector2(-19, 78) + offset, new(4,-34), new(8,-23), new(7,-14), 11, indexCurl, color, highlight: true);
        Finger(new Vector2(0, 82) + offset, new(14,-28), new(12,-15), new(11,-1), 10, .8f * curl, color);
        Finger(new Vector2(15, 95) + offset, new(12,-20), new(14,-11), new(8,4), 9, .7f * curl, color);
        Finger(new Vector2(23, 110) + offset, new(17,-14), new(11,-6), new(6,8), 8, .65f * curl, color);
    }

    private void Finger(Vector2 root, Vector2 first, Vector2 second, Vector2 third,
        float width, float curl, Color color, bool highlight = false)
    {
        var joint = root + first.Rotated(.29f * curl);
        var knuckle = joint + second.Rotated(.81f * curl);
        var tip = knuckle + third.Rotated(1.57f * curl);
        DrawLine(root, joint, color, width * 2, true);
        DrawLine(joint, knuckle, color, width * 1.72f, true);
        DrawLine(knuckle, tip, color, width * 1.38f, true);
        DrawCircle(joint, width, color, true, -1, true);
        DrawCircle(knuckle, width * .86f, color, true, -1, true);
        DrawCircle(tip, width * .64f, color, true, -1, true);
        if (highlight)
            DrawArc(tip, width * .64f, -3, -.3f, 13, new Color(Paper, color.A), 1.5f, true);
    }

    private void Star(Vector2 center, float halfWidth, float top, float bottom, Color tint)
    {
        var x = halfWidth * .18f;
        var y = top * .17f;
        Span<Vector2> shape = stackalloc Vector2[]
        {
            center + Vector2.Up * top, center + new Vector2(x, -y),
            center + Vector2.Right * halfWidth, center + new Vector2(x, y),
            center + Vector2.Down * bottom, center + new Vector2(-x, y),
            center + Vector2.Left * halfWidth, center + new Vector2(-x, -y)
        };
        DrawColoredPolygon(shape, tint, default, null);
    }

    private void DrawReturn(Vector2 from, Vector2 to, float angle, float width, float scale, float age)
    {
        if (age > .59f)
            return;
        var head = Mathf.SmoothStep(0, .36f, age);
        var tail = Mathf.SmoothStep(.105f, .48f, age);
        var sweep = Mathf.Sign(to.X - from.X) * scale;
        var a = from + new Vector2(156 * sweep, -66 * scale);
        var b = to + new Vector2(-43 * sweep, -154 * scale);
        var tip = from.BezierInterpolate(a, b, to, head);
        var fade = 1 - Mathf.SmoothStep(.38f, .59f, age);
        if (head > tail)
        {
            var previous = from.BezierInterpolate(a, b, to, tail);
            for (int i = 1; i <= 28; ++i)
            {
                var u = i / 28f;
                var point = from.BezierInterpolate(a, b, to, Mathf.Lerp(tail, head, u));
                var side = (point - previous).Normalized().Orthogonal() * scale;
                var weight = scale * (1 + 8 * Mathf.Sin(2.6f * u)) * fade;
                DrawLine(previous, point, new Color(Ink, .49f * fade), weight * 1.6f, true);
                DrawLine(previous, point, new Color(Paper, u * fade), weight, true);
                DrawLine(previous + side * 9, point + side * 9, new Color(Paper, .72f * u * fade), scale, true);
                previous = point;
            }
        }
        var landing = Mathf.SmoothStep(.27f, .37f, age);
        var radius = (15 * scale + width * .18f * landing) * fade;
        if (radius <= .1f)
            return;
        DrawSetTransform(tip, angle * landing, Vector2.One);
        Star(Vector2.Zero, radius, radius * .9f, radius * 1.26f, new Color(Colors.White, fade));
    }
}
