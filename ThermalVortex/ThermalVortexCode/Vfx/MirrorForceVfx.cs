using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// A child of the actual protected creature. All motion is cosmetic and never
// suspends the move, waits for a collision, or initiates a second attack.
internal partial class MirrorForceVfx : Node2D
{
    private const string NodeName = "ThermalVortexMirrorForce";
    private const float RayLifetime = .36f;
    private readonly record struct Ray(Vector2 End, float Start);
    private readonly List<Ray> _rays = [];
    private readonly GradientTexture2D _glow = new()
    {
        Width = 128, Height = 128, Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f),
        Gradient = new Gradient
        {
            Colors = [Colors.White, new Color(1, 1, 1, .38f), new Color(1, 1, 1, 0)],
            Offsets = [0f, .45f, 1f]
        }
    };
    private MirrorForcePower _power;
    private Creature _actor;
    private Control _bounds;
    private Sprite2D _sprite;
    private float _time;
    private float _lastHit = -1;
    private float _speed;
    private bool _armed = true;

    private static bool Live(Node node) =>
        GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    internal static void Arm(Creature owner, MirrorForcePower power) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(MirrorForceVfx), () => Attach(owner, power));

    private static MirrorForceVfx Attach(Creature owner, MirrorForcePower power)
    {
        var actor = owner?.GetCreatureNode();
        if (!Live(actor) || !Live(actor.Hitbox) || !owner.IsAlive)
            return null;

        var mirror = actor.GetNodeOrNull<MirrorForceVfx>(NodeName);
        if (!Live(mirror))
        {
            mirror = new MirrorForceVfx
            {
                Name = NodeName, ZIndex = 1, _actor = owner, _bounds = actor.Hitbox,
                _sprite = actor.Visuals?.FindChild("YugiSprite", true, false) as Sprite2D
            };
            actor.AddChild(mirror);
        }
        mirror._power = power;
        mirror._armed = true;
        mirror._speed = SaveManager.Instance?.PrefsSave?.FastMode switch
        {
            FastModeType.Instant => 0f,
            FastModeType.Fast => 1.75f,
            _ => 1f
        };
        if (mirror._speed == 0)
        {
            mirror._rays.Clear();
            mirror._lastHit = -1;
        }
        return mirror;
    }

    internal static void Reflect(MirrorForcePower power, Creature enemy, bool returnDamage)
    {
        ThermalVortexCombatVfx.PlaySafe(nameof(MirrorForceVfx), () =>
        {
            var mirror = Attach(power.Owner, power);
            if (mirror is null || mirror._speed == 0)
                return;
            mirror._lastHit = mirror._time;
            mirror.QueueRedraw();
            // The native move has been cancelled. Snapshot its source before
            // reflected damage can kill it and remove the creature node.
            if (!returnDamage || enemy?.IsAlive != true)
                return;
            var hitbox = enemy.GetCreatureNode()?.Hitbox;
            if (!Live(hitbox) || hitbox.Size.X <= 0 || hitbox.Size.Y <= 0)
                return;
            var point = mirror.GetGlobalTransformWithCanvas().AffineInverse()
                * (hitbox.GetGlobalTransformWithCanvas() * (hitbox.Size * .5f));
            if (point.IsFinite())
                mirror._rays.Add(new Ray(point, mirror._time));
        });
    }

    private void Finish()
    {
        Hide();
        QueueFree();
    }

    public override void _Process(double delta)
    {
        try
        {
            if (!Live(_bounds) || !_actor.IsAlive || _actor.CombatState is null
                || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } manager)
            {
                Finish();
                return;
            }
            _armed = ReferenceEquals(_actor.GetPower<MirrorForcePower>(), _power);
            if (!manager.IsPaused)
                _time += (float)delta * _speed;
            for (var i = _rays.Count - 1; i >= 0; --i)
                if (_time - _rays[i].Start >= RayLifetime)
                    _rays.RemoveAt(i);
            // An end-of-side removal may occur in the same frame as the final
            // attack. Fade any committed impact before releasing its node.
            if (!_armed && _rays.Count == 0)
                Finish();
            else if (!manager.IsPaused)
                QueueRedraw();
        }
        catch (Exception ex)
        {
            Finish();
            MainFile.Logger.Info($"Mirror Force VFX stopped: {ex.Message}");
        }
    }

    public override void _Draw()
    {
        try
        {
            if (!Live(_bounds) || _bounds.Size.Y <= 0)
                return;
            var inverse = GetGlobalTransformWithCanvas().AffineInverse();
            var bounds = inverse * _bounds.GetGlobalTransformWithCanvas();
            var scale = Mathf.Clamp(bounds.Y.Length() * _bounds.Size.Y / 330f, .45f, 1.35f);
            var facing = Live(_sprite) && ((inverse * _sprite.GetGlobalTransformWithCanvas()).X.X < 0 ^ _sprite.FlipH)
                ? -1f : 1f;
            var origin = bounds * (_bounds.Size * .5f) + new Vector2(190 * facing, -3) * scale;
            var axes = new Vector2(facing * scale, scale);
            DrawSetTransform(origin, 0, axes);
            var age = _time - _lastHit;
            var closed = Mathf.SmoothStep(0, .075f, age) * (1 - Mathf.SmoothStep(.14f, .65f, age));
            var visible = _speed == 0 ? 1f : Mathf.SmoothStep(0, .30f, _time);
            if (!_armed)
                visible *= 1 - Mathf.SmoothStep(.1f, RayLifetime, age);
            Shards(closed, visible);
            if (age < .42f)
                Spark(Vector2.Zero, 85 * (1 - Mathf.SmoothStep(.04f, .42f, age)));
            foreach (var ray in _rays)
                Beam((ray.End - origin) / axes, _time - ray.Start);
        }
        catch (Exception ex)
        {
            Finish();
            MainFile.Logger.Info($"Mirror Force drawing stopped: {ex.Message}");
        }
    }

    private static Vector2 Rim(float angle, float radius)
    {
        var y = Mathf.Sin(angle) * 177 * radius;
        return new Vector2(Mathf.Cos(angle) * 55 * radius - .14f * y, y);
    }

    private void Shards(float closed, float opacity)
    {
        const float step = Mathf.Tau / 12;
        var open = 1 - closed;
        var halo = new Vector2(98 + 72 * closed, 220);
        DrawTextureRect(_glow, new Rect2(-halo, halo * 2), false,
            new Color(.29f, .61f, 1, (.24f + .53f * closed) * opacity));
        if (closed > 0)
        {
            Span<Vector2> oval = stackalloc Vector2[49];
            for (var i = 0; i < oval.Length; i++)
                oval[i] = Rim(step * i / 4, 1.025f);
            DrawColoredPolygon(oval[..48], new Color(.39f, .83f, 1, .48f * closed), default, null);
            DrawPolyline(oval, new Color(.84f, 1, 1, closed), 4, true);
        }
        Span<Vector2> pane = stackalloc Vector2[5];
        Span<Color> colors = stackalloc Color[4];
        for (var i = 0; i < 12; i++)
        {
            var a = step * (i - 3);
            var b = a + step - .03f;
            var drift = (12 + 9 * Mathf.Sin(_time * 2 + i * 9)) * open + 34 * (1 - opacity);
            var offset = new Vector2(Mathf.Cos(a) * drift * .7f + Mathf.Sin(_time + i) * 9 * open,
                Mathf.Sin(a) * drift * 1.3f);
            var outer = 1.04f + .04f * Mathf.Cos(i * 7) + .1f * open * Mathf.Sin(_time + i);
            var inner = .19f + open * (.46f + .07f * Mathf.Sin(i * 5));
            pane[0] = pane[4] = offset + Rim(a, outer);
            pane[1] = offset + Rim(b, outer);
            pane[2] = offset + Rim(b - .08f, inner);
            pane[3] = offset + Rim(a + .09f, inner * .76f);
            var pink = i % 3 == 0;
            colors[0] = new Color(.71f, .97f, 1, opacity * .75f);
            colors[1] = new Color(.34f, .67f, 1, opacity * .22f);
            colors[2] = new Color(.65f, .46f, 1, opacity * .52f);
            colors[3] = new Color(.69f, .95f, 1, opacity * .31f);
            DrawPolygon(pane[..4], colors, default, null);
            DrawPolyline(pane, new Color(pink ? 1 : .73f, pink ? .83f : .94f, 1, opacity * .87f), 1.5f, true);
            DrawLine(pane[0], pane[1], new Color(.85f, 1, 1, opacity), 3, true);
            if (pink)
                Spark(pane[0], opacity * (6 + 4 * Mathf.Cos(i + _time * 5)));
        }
    }

    private void Spark(Vector2 center, float size)
    {
        if (size < .5f)
            return;
        var radius = Vector2.One * size * 1.55f;
        DrawTextureRect(_glow, new Rect2(center - radius, radius * 2), false, new Color(.47f, .93f, 1, .76f));
        var blue = new Color(.63f, .95f, 1, .5f);
        for (var i = 0; i < 2; i++)
        {
            var axis = i == 0 ? Vector2.Right : Vector2.Up;
            DrawLine(center - axis * size, center + axis * size, blue, size * .13f, true);
            DrawLine(center - axis * size, center + axis * size, Colors.White, size * .043f, true);
        }
    }

    private void Beam(Vector2 end, float age)
    {
        var alpha = 1 - Mathf.SmoothStep(.08f, RayLifetime, age);
        var width = .27f + .73f * alpha;
        for (var i = -2; i <= 2; ++i)
        {
            var source = new Vector2(-8, 55) * i;
            DrawLine(source, end, new Color(.56f, .44f, 1, .18f * alpha), 11 * width, true);
            DrawLine(source, end, new Color(.76f, .81f, 1, .74f * alpha), 2 * width, true);
        }
        DrawLine(Vector2.Zero, end, new Color(.24f, .63f, 1, .15f * alpha), 68 * width, true);
        DrawLine(Vector2.Zero, end, new Color(.34f, .85f, 1, .40f * alpha), 31 * width, true);
        DrawLine(Vector2.Zero, end, new Color(.92f, 1, 1, alpha), 8 * width, true);
        Spark(end, alpha * 54);
        for (var i = 0; i < 17; i++)
        {
            var axis = Vector2.FromAngle(i * 2.4f);
            var tip = end + axis * (9 + (117 + 34 * Mathf.Sin(i * 13)) * (1 - alpha));
            DrawLine(tip - axis * (16 * alpha), tip, new Color(.64f, .93f, 1, alpha), 2.4f, true);
        }
    }
}
