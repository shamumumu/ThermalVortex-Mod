using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// One moving breaker per play. Snapshot the combat and field coordinates
// before lethal damage removes creatures or compacts the shared board.
internal sealed partial class TorrentialTributeVfx : Node2D
{
    private const float Crash = .36f;
    private static readonly Color Deep = new("083537");
    private static readonly Color Jade = new("14675e");
    private static readonly Color Mint = new("77d8a3");
    private static readonly Color Foam = new("fff1c1");
    private readonly List<Vector2> _hits = [];
    private float _first, _last, _crashSpan, _waterline;
    private float _time, _speed;
    private bool _slot;
    private VfxAudioPlayback _sound;

    private static bool Live(CanvasItem item) =>
        IsInstanceValid(item) && item.IsInsideTree() && !item.IsQueuedForDeletion();

    internal static void Launch(Player owner) => ThermalVortexCombatVfx.PlaySafe(nameof(TorrentialTributeVfx), () =>
    {
        var room = NCombatRoom.Instance;
        var ui = room?.Ui;
        var duration = DuelFieldSlot.DurationScale();
        var combat = owner?.Creature?.CombatState;
        if (duration <= 0 || combat is null || !Live(ui) || !ui.IsVisibleInTree() || ui.Size.Y <= 0)
            return;

        var canvas = ui.GetGlobalTransformWithCanvas();
        if (Mathf.IsZeroApprox(canvas.Determinant()))
            return;
        var local = canvas.AffineInverse();
        var board = ui.GetNodeOrNull<Control>(MonsterFieldUi.NodeName);
        var hasField = Live(board) && board.IsVisibleInTree() && board.Size.Y > 0
            && SharedMonsterField.GetMembers(owner).Any(member => LocalContext.IsMe(member));
        var source = hasField ? board : owner.Creature.GetCreatureNode()?.Hitbox;
        if (!Live(source))
            return;
        var start = local * source.GetGlobalTransformWithCanvas()
            * (source.Size * new Vector2(.5f, hasField ? 1f : .86f));
        var unit = ui.Size.Y / 1080f;
        if (!start.IsFinite() || !float.IsFinite(unit))
            return;
        start.Y = Math.Min(start.Y + 18 * unit, ui.Size.Y * .66f);

        var targets = new List<Vector2>();
        foreach (var enemy in combat.HittableEnemies)
        {
            var bounds = enemy.GetCreatureNode()?.Hitbox;
            if (!Live(bounds) || bounds.Size.Y <= 0)
                continue;
            var point = local * bounds.GetGlobalTransformWithCanvas() * (bounds.Size * new Vector2(.5f, .6f));
            if (point.IsFinite())
                targets.Add(point);
        }
        if (targets.Count == 0)
            return;

        var sign = targets.Average(p => p.X) >= start.X ? 1 : -1;
        var axes = new Vector2(unit * sign, unit);
        var wave = new TorrentialTributeVfx
        {
            Name = "TorrentialTribute", Position = start, Scale = axes, ZAsRelative = false,
            ZIndex = Math.Min(-9, room.CombatVfxContainer?.ZIndex ?? -9),
            _speed = 1f / (float)duration,
            _waterline = Math.Clamp(targets.Average(p => p.Y) / unit + 118, 470, 735) - start.Y / unit
        };
        foreach (var point in targets)
            wave._hits.Add((point - start) / axes);
        wave._first = wave._hits.Min(p => p.X);
        wave._last = wave._hits.Max(p => p.X);
        wave._crashSpan = Math.Min(.2f, (wave._last - wave._first) / 3000f);
        ui.AddChild(wave);
        wave._sound = VfxAudioPlayback.TryStart(wave, MainFile.ResPath + "/audio/vfx/torrential_tribute.ogg", wave._speed);
    });

    // Fired by the actual HP-loss event, independently of the cast animation.
    internal static void SplashSlot(Control overlay, Rect2 rect) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(SplashSlot), () =>
        {
            var duration = DuelFieldSlot.DurationScale();
            if (duration <= 0 || !Live(overlay) || rect.Size.X <= 0)
                return;
            overlay.AddChild(new TorrentialTributeVfx
            {
                Name = "TorrentialTributeSpray", _slot = true, _speed = 1f / (float)duration,
                Position = rect.Position + rect.Size * new Vector2(.5f, .85f),
                Scale = Vector2.One * (rect.Size.X / 310)
            });
        });

    public override void _ExitTree() => _sound?.Dispose();

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree() || SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant
            || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } combat)
        {
            QueueFree();
            return;
        }
        if (combat.IsPaused)
            return;
        _time += (float)delta * _speed;
        if (_time >= (_slot ? .52f : 1.03f))
            QueueFree();
        else
            QueueRedraw();
    }

    public override void _Draw()
    {
        try
        {
            if (_slot)
            {
                Spray(Vector2.Zero, _time, 0, true);
                return;
            }

            // The midpoint of the enemy line is the accent in the surf sound.
            // Let the lip sweep over the individual targets in travel order.
            var arrival = Crash - _crashSpan * .5f;
            var pass = _time - arrival;
            var x = pass < 0 ? _first * MathF.Pow(_time / arrival, 1.25f)
                : pass < _crashSpan ? Mathf.Lerp(_first, _last, pass / _crashSpan)
                : _last + 260 * (1 - MathF.Exp(-6 * (pass - _crashSpan)));
            var y = _waterline * Step(.015f, arrival, _time);
            if (_time < .76f)
                Breaker(new Vector2(x, y));

            DrawSetTransform(Vector2.Zero);
            for (var i = 0; i < _hits.Count; i++)
            {
                var hit = _hits[i];
                var age = pass - (hit.X - _first) * _crashSpan / Math.Max(.01f, _last - _first);
                if (age is >= 0 and < .52f)
                    Spray(hit, age, i, false);
            }
        }
        catch (Exception ex)
        {
            QueueFree();
            MainFile.Logger.Info("Torrential Tribute drawing stopped: " + ex.Message);
        }
    }

    private static float Step(float a, float b, float t) => Mathf.SmoothStep(0, 1, (t - a) / (b - a));

    // Sweep paired cubic contours from the trailing sheet through the crest
    // and around the hollow barrel. The lip curls forward as the sheet rises.
    private static (Vector2 Top, Vector2 Bottom) Profile(float t)
    {
        var crown = new Vector2(0, -1);
        var hollow = new Vector2(-.23f, -.48f);
        if (t < .6f)
        {
            var p = t / .6f;
            return (new Vector2(-1.95f, -.04f).BezierInterpolate(new(-.82f, -.1f), new(-.91f, -1), crown, p),
                new Vector2(-1.95f, .09f).BezierInterpolate(new(-.95f, .12f), new(-.55f, .02f), hollow, p));
        }
        var u = (t - .6f) / .4f;
        return (crown.BezierInterpolate(new(.46f, -1), new(.59f, -.72f), new(.45f, -.3f), u),
            hollow.BezierInterpolate(new(0, -.78f), new(.31f, -.71f), new(.35f, -.3f), u));
    }

    private void Breaker(Vector2 front)
    {
        var rise = Step(0, .235f, _time);
        var fall = Step(.39f, .71f, _time);
        var curl = .62f + .38f * Step(.08f, .42f, _time);
        var scale = new Vector2(65 + 318 * rise + 135 * fall, (50 + 345 * rise) * (1 - .95f * fall));
        var lip = Profile(curl).Top;
        var power = Step(0, .065f, _time) * (1 - Step(.46f, .76f, _time));
        DrawSetTransform(front - Vector2.Right * (lip.X * scale.X), 0, scale);

        // Pigment travels through the curve. The dense dark back, translucent
        // jade face and irregular cream rim peel away at different rates.
        const int samples = 40;
        Span<Vector2> edge = stackalloc Vector2[5];
        Span<Vector2> prev = stackalloc Vector2[5];
        Span<Color> paint = stackalloc Color[5];
        Span<Color> previousPaint = stackalloc Color[5];
        for (var i = 0; i <= samples; i++)
        {
            var t = curl * i / samples;
            var (top, bottom) = Profile(t);
            var grain = .5f + .33f * Mathf.Sin(58 * t - 19 * _time) + .17f * Mathf.Cos(149 * t - 28 * _time);
            var a = power * Step(0, .3f, t);
            edge[0] = top.Lerp(bottom, -.018f - .048f * grain);
            edge[1] = top.Lerp(bottom, .04f + .09f * grain + .35f * Step(.76f, 1, t));
            edge[2] = top.Lerp(bottom, .26f + .1f * grain + .29f * Step(.76f, 1, t));
            edge[3] = top.Lerp(bottom, .70f + .09f * grain);
            edge[4] = bottom;
            paint[0] = new Color(Foam, a * .97f);
            paint[1] = new Color(Foam, a * .94f);
            paint[2] = new Color(Deep, a * .86f);
            paint[3] = new Color(Jade, a * .72f);
            paint[4] = new Color(Mint, a * .47f);
            if (i > 0)
                Band(prev, edge, previousPaint, paint);
            edge.CopyTo(prev);
            paint.CopyTo(previousPaint);
        }

        // Dry-brush flecks and broken lines of current race into the curl.
        for (var i = 0; i < 58; i++)
        {
            var phase = (i * .618f + .88f * _time) % 1;
            var t = .1f + phase * (curl - .1f);
            var z = i % 3 == 0 ? -.105f * (.5f + .5f * Mathf.Sin(18 * phase + i)) : .19f + i * .319f % .78f;
            var (a, b) = Profile(t);
            var (c, d) = Profile(t + .013f);
            var dir = c.Lerp(d, z) - a.Lerp(b, z);
            var alpha = power * Step(.1f, .4f, t) * (1 - Step(.88f, 1, phase));
            Flick(a.Lerp(b, z), dir * (1.2f + i % 4), .005f + i % 4 * .003f,
                new Color(z < 0 ? Foam : i % 2 == 0 ? Mint : Deep, alpha * (z < 0 ? .98f : .57f)));
        }
    }

    private void Band(ReadOnlySpan<Vector2> prev, ReadOnlySpan<Vector2> edge,
        ReadOnlySpan<Color> before, ReadOnlySpan<Color> after)
    {
        Span<Vector2> quad = stackalloc Vector2[4];
        Span<Color> colors = stackalloc Color[4];
        for (var j = 1; j < edge.Length; j++)
        {
            quad[0] = prev[j - 1]; quad[1] = edge[j - 1]; quad[2] = edge[j]; quad[3] = prev[j];
            colors[0] = before[j - 1]; colors[1] = after[j - 1]; colors[2] = after[j]; colors[3] = before[j];
            DrawPolygon(quad, colors, default, null);
        }
    }

    private void Spray(Vector2 origin, float age, int seed, bool slot)
    {
        // Ballistic jets break into separate falling drops. Leave the middle
        // of a slot clear for the portrait, health bar and damage numbers.
        var count = slot ? 16 : 29;
        for (var i = 0; i < count; i++)
        {
            var t = age - (i % 5) * .014f;
            if (t <= 0)
                continue;
            var sign = i % 2 == 0 ? -1 : 1;
            var n = (i * .61803f + seed * .37f) % 1;
            var velocity = new Vector2(sign * (145 + n * 585), -820 + 555 * n + 125 * Mathf.Sin(i * 31 + seed));
            var point = origin + Vector2.Right * sign * (slot ? 107 : 6)
                + velocity * t + Vector2.Down * (1750 * t * t);
            var alpha = (1 - Step(.19f + .09f * n, .45f, t)) * (1 - Step(42, 131, point.Y - origin.Y));
            if (alpha <= 0)
                continue;
            var tail = -(velocity + Vector2.Down * (3500 * t)) * Math.Min(t, .114f - .09f * Step(.06f, .23f, t));
            var width = (7 + i % 5 * 3) * (1 - .7f * Step(.06f, .26f, t));
            Flick(point, tail, width, new Color(i % 3 == 0 ? Jade : Mint, alpha * .83f));
            Flick(point - tail * .12f, tail * .8f, width * .57f, new Color(Foam, alpha));
        }
    }

    private void Flick(Vector2 tip, Vector2 tail, float width, Color color)
    {
        var side = tail.Orthogonal().Normalized() * width;
        var waist = tip + tail * .29f;
        Span<Vector2> streak = stackalloc Vector2[] { tip, waist + side, tip + tail, waist - side };
        DrawColoredPolygon(streak, color, default, null);
    }
}
