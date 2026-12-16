using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// The demo's hand, shield and interception points are expressed relative to
// the character's feet at 288 px height. Only visual time is interpolated.
internal sealed partial class DuelCombatRayVfx : Node2D
{
    private const string ShieldName = "DuelBlockGlow";
    private static readonly Color White = new("f3ffff");
    private static GradientTexture2D _halo;
    private Vector2 _from, _to, _axes;
    private Color _color;
    private float _age;
    private bool _shield;

    private static bool Live(Node node) =>
        IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    internal static void Coil(CardModel card, Creature target) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(Coil), () =>
        {
            var host = ChaosPhantomCopyService.ResolveEffectHost(card);
            if (target is not { IsAlive: true } || !TryActor(host?.Owner?.Creature, out var actor))
                return;
            var bounds = target.GetCreatureNode()?.Hitbox;
            if (!Live(bounds) || bounds.Size.X <= 0 || bounds.Size.Y <= 0)
                return;

            var start = actor.Point(191, -209);
            var replay = MonsterFieldService.IsOnField(host);
            if (replay && !TrySlot(host, actor, 37, out start))
                return;
            var end = actor.Local * (bounds.GetGlobalTransformWithCanvas() * (bounds.Size * .5f));
            Launch(actor, replay ? "DuelCoilReplay" : "DuelCoilCast", start, end,
                new Color(replay ? "60ccfa" : "6acfff"), -.28f);
        });

    internal static void Redirect(Creature protectedPlayer, CardModel monster) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(Redirect), () =>
        {
            // This snapshot survives lethal absorption and the following slot
            // compaction. A later occupant must not become this hit's target.
            if (TryActor(protectedPlayer, out var actor) && TrySlot(monster, actor, 44, out var end))
                Launch(actor, "DuelGuardRedirect", actor.Point(100, -155), end, new Color("feca84"), -.23f);
        });

    internal static void Block(Creature player, bool absorbed) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(Block), () =>
        {
            if (!TryActor(player, out var actor))
                return;
            var point = actor.Point(87, -160);
            // Re-light one ward for a multihit instead of stacking bright panes.
            var shield = actor.Ui.GetNodeOrNull<DuelCombatRayVfx>(ShieldName);
            if (Live(shield))
            {
                shield._from = point;
                shield._axes = actor.Axes;
                shield._age = 0;
                shield.QueueRedraw();
                return;
            }
            Launch(actor, ShieldName, point, point, new Color("54cdff"), absorbed ? 0 : -.25f);
        });

    private readonly record struct Actor(NCombatUi Ui, Transform2D Local, Vector2 Foot, Vector2 Axes)
    {
        internal Vector2 Point(float x, float y) => Foot + Axes * new Vector2(x, y);
    }

    private static bool TryActor(Creature player, out Actor actor)
    {
        actor = default;
        var ui = NCombatRoom.Instance?.Ui;
        if (player?.IsPlayer != true || !Live(ui) || !ui.IsVisibleInTree()
            || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false }
            || SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant)
            return false;
        var node = player.GetCreatureNode();
        var sprite = node?.Visuals?.FindChild("YugiSprite", true, false) as Sprite2D;
        if (!Live(sprite))
            return false;
        var transform = ui.GetGlobalTransformWithCanvas();
        if (Mathf.IsZeroApprox(transform.Determinant()))
            return false;
        var local = transform.AffineInverse();
        var plane = local * sprite.GetGlobalTransformWithCanvas();
        var facing = (plane.X.X < 0 ^ sprite.FlipH) ? -1 : 1;
        var controller = sprite.GetNodeOrNull<YugiNativeActionController>("YugiNativeActions");
        if (Live(controller) && controller.TryGetSealAnchor(out var foot, out var unit, out _))
        {
            var scale = new Vector2(plane.X.Length(), plane.Y.Length()) * unit.Abs();
            actor = new Actor(ui, local, plane * foot, scale * new Vector2(facing, 1));
        }
        else
        {
            var bounds = node.Hitbox;
            if (!Live(bounds) || bounds.Size.Y <= 0)
                return false;
            var box = local * bounds.GetGlobalTransformWithCanvas();
            actor = new Actor(ui, local, box * (bounds.Size * new Vector2(.5f, 1)),
                new Vector2(facing, 1) * (box.Y.Length() * bounds.Size.Y / 330));
        }
        return actor.Foot.IsFinite() && actor.Axes.IsFinite() && actor.Axes.Y > .01f;
    }

    private static bool TrySlot(CardModel card, Actor actor, float offset, out Vector2 point)
    {
        point = default;
        if (DuelFieldMotionVfx.Capture(card) is not { } slot || !slot.Board.IsVisibleInTree())
            return false;
        var pin = slot.Point + Vector2.Down * (offset * slot.Scale);
        point = actor.Local * (slot.Board.GetGlobalTransformWithCanvas() * pin);
        return point.IsFinite();
    }

    private static void Launch(Actor actor, string name, Vector2 start, Vector2 end, Color color, float age)
    {
        if (!start.IsFinite() || !end.IsFinite())
            return;
        actor.Ui.AddChild(new DuelCombatRayVfx
        {
            Name = name, ZIndex = -7, ZAsRelative = false,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
            _shield = name == ShieldName, _from = start, _to = end, _axes = actor.Axes,
            _age = age, _color = color
        });
    }

    public override void _Process(double delta)
    {
        var mode = SaveManager.Instance?.PrefsSave?.FastMode;
        if (mode == FastModeType.Instant || !IsVisibleInTree()
            || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } combat)
        {
            QueueFree();
            return;
        }
        if (combat.IsPaused)
            return;
        _age += (float)delta * (mode == FastModeType.Fast ? 2 : 1);
        if (_age >= (_shield ? .54f : .66f))
            QueueFree();
        else
            QueueRedraw();
    }

    private static float Smooth(float x) => Mathf.SmoothStep(0, 1, Mathf.Clamp(x, 0, 1));
    private float Gate(float a, float b, float c, float d) =>
        Smooth((_age - a) / (b - a)) * (1 - Smooth((_age - c) / (d - c)));

    public override void _Draw()
    {
        if (_shield)
        {
            DrawSetTransform(_from, 0, _axes);
            Ward();
            Burst(new Vector2(18, -2), new Color("aeebff"), .54f, 85, 10);
            return;
        }
        var end = (_to - _from) / _axes.Y;
        DrawSetTransform(_from, 0, Vector2.One * _axes.Y);
        var head = end * Smooth(1 + _age / .28f);
        var tail = end * Smooth((_age + .04f) / .27f);
        var light = Gate(-.30f, -.22f, .014f, .24f);
        if (light > .01f && tail.DistanceSquaredTo(head) > 1)
        {
            var normal = (head - tail).Normalized().Orthogonal() * 7;
            Beam(tail, head, normal * 4, new Color(_color, .13f * light));
            Beam(tail, head, normal * 2, new Color(_color, .19f * light));
            Beam(tail, head, normal, new Color(_color, .46f * light));
            Beam(tail, head, normal * .33f, new Color(White, .85f * light));
        }
        Glow(head, new Vector2(58, 58), _color, .8f * Gate(-.28f, -.23f, .02f, .14f));
        Burst(end, _color, .66f, 121, 24);
    }

    private void Beam(Vector2 a, Vector2 b, Vector2 side, Color color)
    {
        var clear = new Color(color, 0);
        Span<Color> colors = stackalloc Color[] { clear, clear, color, color };
        Span<Vector2> points = stackalloc Vector2[] { a + side, b + side, b, a };
        DrawPolygon(points, colors, default, null);
        points[0] = a - side;
        points[1] = b - side;
        DrawPolygon(points, colors, default, null);
    }

    private static Vector2 Slant(float x, float y) => new(.42f * x - .11f * y, .12f * x + y);

    private void Ward()
    {
        var strength = Gate(-.25f, .01f, .12f, .53f);
        if (strength <= .01f)
            return;
        Glow(Vector2.Zero, new Vector2(106, 129), _color, .36f * strength);
        Span<Vector2> outline = stackalloc Vector2[23];
        Span<Color> colors = stackalloc Color[22];
        outline[0] = Slant(0, -108);
        colors[0] = new Color(.11f, .49f, .82f, .14f * strength);
        for (var i = 0; i <= 20; i++)
        {
            var t = i / 20f;
            var right = i <= 10;
            var u = right ? t * 2 : (1 - t) * 2;
            var a = 1 - u;
            var x = right ? 98 * a * a + 202 * a * u : -98 * a * a - 206 * a * u;
            var y = (right ? -65 : -64) * a * a + (right ? 108 : 94) * a * u + 113 * u * u;
            outline[i + 1] = Slant(x, y);
            var edge = right ? new Color("a6ebffad") : new Color("9efcff61");
            colors[i + 1] = colors[0].Lerp(new Color(edge, edge.A * strength), a);
        }
        outline[^1] = outline[0];
        DrawPolygon(outline[..22], colors, default, null);
        DrawPolyline(outline, new Color(.76f, .98f, 1, strength), 2.1f, true);
        Glint(Slant(84, -21), 25 * strength, White);
    }

    private void Glow(Vector2 center, Vector2 radius, Color color, float alpha)
    {
        if (alpha <= .01f)
            return;
        _halo ??= new GradientTexture2D
        {
            Width = 128, Height = 128, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f),
            Gradient = new Gradient
            {
                Colors = [Colors.White, new Color(1,1,1,.38f), new Color(1,1,1,0)],
                Offsets = [0f, .45f, 1f]
            }
        };
        DrawTextureRect(_halo, new Rect2(center - radius, radius * 2), false, new Color(color, alpha));
    }

    private void Glint(Vector2 center, float r, Color color)
    {
        if (r < .1f)
            return;
        Span<Vector2> star = stackalloc Vector2[8];
        for (var i = 0; i < 8; i++)
            star[i] = center + Vector2.Up.Rotated(i * Mathf.Pi / 4) * (i % 2 == 0 ? r : r * .12f);
        DrawColoredPolygon(star, color, default, null);
    }

    private void Burst(Vector2 center, Color color, float span, float radius, int count)
    {
        if (_age < 0 || _age >= span)
            return;
        var p = _age / span;
        var fade = 1 - p;
        Glow(center, Vector2.One * (radius * .9f), color, .72f * fade * fade);
        for (var i = 0; i < count; i++)
        {
            // Fixed scatter, independent of the combat RNG and frame rate.
            var direction = Vector2.Right.Rotated(i * 2.39996f);
            var distance = radius * (.22f + i * 17 % 29 / 29f) * (1 - fade * fade * fade);
            var point = center + direction * distance + Vector2.Down * (28 * p * p);
            DrawLine(point, point + direction * ((3 + i * 7 % 9) * fade),
                new Color(color, fade), 1 + i % 3, true);
        }
        Glint(center, 30 * fade, White);
    }
}
