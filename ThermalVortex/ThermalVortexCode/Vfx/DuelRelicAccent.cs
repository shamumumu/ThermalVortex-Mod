using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// All ten packed icons are 94 x 94. Work in those coordinates under the
// native TextureRect, so hover, inventory wrapping and UI zoom move as one.
internal partial class DuelRelicAccent : Node2D
{
    // Normalized, visual-only timeline shared by the icon and its outgoing light.
    internal const float PulseDuration = .34f;
    internal static float PulseIntensity(float progress) =>
        Mathf.SmoothStep(0, .11f, progress) * (1 - Mathf.SmoothStep(.36f, 1, progress));

    private static readonly Color Gold = new("ffd272");
    private static readonly Color Ice = new("97efff");
    private static readonly Color Pearl = new("fff8dc");
    private static readonly Color MoonRim = new("60332a"), MoonAmber = new("ffb128"), MoonLight = new("ffe990");
    private static readonly Vector2[] MoonHoles = [new(50, 21.5f), new(58, 23), new(65, 26.5f)];
    private static readonly Vector2[] Charms = [new(21, 67), new(45, 67), new(72, 68)];
    private static readonly Color[] CharmColors = [new("ff8766"), new("a9e5ff"), new("d4ed71")];
    private readonly int[] _grants = new int[3];
    private readonly GradientTexture2D _light = new()
    {
        Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f),
        Gradient = new Gradient
        {
            Colors = [Colors.White, new Color(1, 1, 1, .35f), new Color(1, 1, 1, 0)],
            Offsets = [0f, .46f, 1f]
        }
    };

    internal NRelic View { get; init; }
    private RelicModel _model;
    private float _clock;
    private float _progress = 1;
    private int _changed;
    private bool _instant;

    private void ReadCharms(TheKingBearsIt king)
    {
        // Only this relic's ledger counts. Native player powers may include
        // other buffs and debuffs, or even have been cancelled to zero.
        _changed = 0;
        for (var i = 0; i < 3; i++)
        {
            PowerModel stat = i switch
            {
                0 => ModelDb.Power<StrengthPower>(),
                1 => ModelDb.Power<DexterityPower>(),
                _ => ModelDb.Power<ThornsPower>()
            };
            var count = king.CountContribution(stat);
            if (_grants[i] != count)
                _changed |= 1 << i;
            _grants[i] = count;
        }
    }

    internal void Pulse()
    {
        _model = View.Model;
        if (_model is TheKingBearsIt king)
            ReadCharms(king);
        _progress = 0;
    }

    public override void _Process(double delta)
    {
        try
        {
            if (CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } manager
                || View.Model is not ThermalVortexRelic relic || relic.Owner?.Creature?.IsAlive != true)
            {
                if (Visible) Hide();
                _model = null;
                _progress = 1;
                return;
            }
            if (manager.IsPaused)
                return;
            if (!ReferenceEquals(_model, relic))
            {
                _model = relic;
                _progress = 1;
                if (relic is TheKingBearsIt king)
                    ReadCharms(king);
            }
            var mode = SaveManager.Instance?.PrefsSave?.FastMode;
            _instant = mode == FastModeType.Instant;
            var step = (float)delta * (mode == FastModeType.Fast ? 1.75f : 1);
            _clock = _instant ? 0 : _clock + step;
            _progress = _instant ? 1 : Math.Min(1, _progress + step / PulseDuration);
            var paint = _progress < 1 || relic is ThermalVortexCore or RisingMoonGift or LayeredCoil or TheKingBearsIt;
            if (Visible != paint)
                Visible = paint;
            if (paint)
                QueueRedraw();
        }
        catch (Exception ex) { Disable(ex); }
    }

    private void Disable(Exception ex)
    {
        Hide();
        QueueFree();
        MainFile.Logger.Info("Relic art stopped: " + ex.Message);
    }

    public override void _Draw()
    {
        try
        {
            var size = View.Icon.Size;
            var scale = Math.Min(size.X, size.Y) / 94f;
            if (scale <= 0 || !ReferenceEquals(_model, View.Model))
                return;
            DrawSetTransform(size * .5f - Vector2.One * (47 * scale), 0, Vector2.One * scale);
            var flash = PulseIntensity(_progress);
            var breath = .68f + .21f * Mathf.Sin(_clock * Mathf.Pi * 1.2f);
            switch (_model)
            {
                case AncientThermalVortexCore:
                    Jewel(new(42, 48), Gold, 4 + 2 * breath, .85f);
                    if (flash > 0)
                    {
                        var close = Mathf.SmoothStep(0, .51f, _progress);
                        ReadOnlySpan<int> corners = [15, 77];
                        foreach (var x in corners)
                        {
                            var corner = new Vector2(x, 29);
                            Stroke(new(46, 88), new Vector2(46, 88).Lerp(corner, close), Gold, flash, 3);
                            Stroke(corner, corner.Lerp(new Vector2(46, 27), close), Pearl, flash, 2);
                        }
                        Star(new(42, 48), 21, Gold, flash);
                    }
                    break;
                case ThermalVortexCore:
                    Glow(new(26, 61), 13, Gold, breath);
                    Glow(new(61, 62), 13, Gold, breath);
                    Stroke(new(24, 57), new(26, 64), Gold, breath, 1.8f);
                    Stroke(new(60, 65), new(63, 59), Gold, breath, 1.8f);
                    if (flash > 0)
                    {
                        Star(new(42, 49), 19, Gold, flash);
                        Ring(new(42, 49), 9 + _progress * 34, Gold, flash);
                    }
                    break;
                case RadiantStage:
                    Fan(new(47, 18), new(26, 63), new(66, 63), Gold, flash);
                    Stroke(new(30, 65), new(62, 65), Pearl, flash, 3);
                    Star(new(47, 37), 16, Pearl, flash);
                    break;
                case LayeredCoil coil:
                    if (coil.IsCharged || flash > 0)
                    {
                        var power = coil.IsCharged ? breath : flash;
                        var offset = 3 * Mathf.Sin(_clock * 11);
                        Glow(new(44, 45), 31, Ice, power * .55f);
                        Stroke(new(23, 56), new(44, 42 + offset), Ice, power, 3);
                        Stroke(new(44, 42 + offset), new(40, 51), Pearl, power, 2);
                        Stroke(new(40, 51), new(65, 33), Ice, power, 3);
                        if (flash > 0)
                        {
                            Ring(new(44, 46), 12 + _progress * 35, Ice, flash);
                            Star(new(44, 42 + offset), 12, Ice, flash);
                        }
                    }
                    break;
                case GoddessSkirt:
                    var hem = 19 + 53 * Mathf.SmoothStep(0, .77f, _progress);
                    DrawArc(new(22, 17), hem, .45f, 1.54f, 19, new Color(Gold, flash * .52f), 10, true);
                    DrawArc(new(22, 17), hem, .45f, 1.54f, 19, new Color(Pearl, flash), 3, true);
                    Star(new Vector2(22, 17) + Vector2.FromAngle(.84f) * hem, 13, Gold, flash);
                    break;
                case RunickFountain:
                    Stroke(new(53, 34), new(43, 68), Ice, flash, 4);
                    Star(new(56, 29), 11, Ice, flash);
                    for (var i = 0; i < 2; i++)
                    {
                        var a = _progress - i * .21f;
                        if (a >= 0) Ripple(new(39, 72), 6 + 30 * a, flash);
                    }
                    break;
                case TheKingBearsIt:
                    for (var i = 0; i < 3; i++)
                    {
                        if (_grants[i] > 0)
                            Jewel(Charms[i], CharmColors[i], 3.5f + Math.Min(_grants[i], 3), .96f);
                        if (flash > 0 && (_changed & (1 << i)) != 0)
                            Ring(Charms[i], 5 + _progress * 16, CharmColors[i], flash);
                    }
                    break;
                case TrueLight:
                    Fan(new(45, 48), new(71, 7), new(90, 24), Pearl, flash);
                    Star(new(45, 48), 21, Gold, flash);
                    break;
                case EternalSoul:
                    Ring(new(46, 48), 9 + 31 * _progress, Ice, flash);
                    Star(new(46, 48), 18, Gold, flash);
                    break;
                case RisingMoonGift moon:
                    var full = moon.DisplayAmount == 0 && flash > 0;
                    for (var i = 0; i < 3; i++)
                    {
                        var lit = i < moon.DisplayAmount;
                        if (!lit && !full) continue;
                        var alpha = lit ? 1 : flash;
                        var hole = MoonHoles[i];
                        DrawArc(hole, 3.2f - .3f * i, 0, Mathf.Tau, 16, new Color(MoonRim, alpha), 1.35f, true);
                        DrawCircle(hole, 2.6f - .26f * i, new Color(MoonAmber, alpha));
                        Jewel(hole, MoonLight, 1.68f - .15f * i, alpha);
                    }
                    if (full)
                    {
                        DrawArc(new(45, 44), 33, 1.35f, 4.93f, 34, new Color(Pearl, flash), 3.2f, true);
                        Star(new(63, 47), 12, Pearl, flash);
                    }
                    break;
            }
        }
        catch (Exception ex) { Disable(ex); }
    }

    private void Glow(Vector2 p, float r, Color color, float opacity) =>
        DrawTextureRect(_light, new Rect2(p - Vector2.One * r, Vector2.One * (2 * r)), false, new Color(color, opacity));

    private void Jewel(Vector2 p, Color color, float size, float alpha)
    {
        Glow(p, 3.2f * size, color, alpha);
        DrawCircle(p, size, new Color(color, alpha));
        DrawCircle(p, size * .53f, new Color(Pearl, alpha));
    }

    private void Stroke(Vector2 from, Vector2 to, Color color, float alpha, float width) =>
        DrawLine(from, to, new Color(color, alpha), width, true);

    private void Ring(Vector2 p, float r, Color color, float alpha) =>
        DrawArc(p, r, 0, Mathf.Tau, 38, new Color(color, alpha), 2.4f, true);

    private void Star(Vector2 p, float size, Color color, float alpha)
    {
        if (alpha <= 0) return;
        Glow(p, size * 1.63f, color, alpha * .55f);
        Span<Vector2> star = stackalloc Vector2[]
        {
            new(-1,0), new(-.14f,-.12f), new(0,-1.13f), new(.14f,-.12f),
            new(1,0), new(.14f,.12f), new(0,1.13f), new(-.14f,.12f)
        };
        for (var i = 0; i < star.Length; ++i)
            star[i] = p + star[i] * size;
        DrawColoredPolygon(star, new Color(color, alpha), default, null);
        DrawCircle(p, size * .105f, new Color(Pearl, alpha));
    }

    private void Ripple(Vector2 p, float r, float alpha)
    {
        Span<Vector2> ring = stackalloc Vector2[29];
        for (var j = 0; j < ring.Length; j++)
            ring[j] = p + Vector2.FromAngle(Mathf.Tau * j / 28) * new Vector2(r, r * .35f);
        DrawPolyline(ring, new Color(Ice, alpha), 2.2f, true);
    }

    private void Fan(Vector2 apex, Vector2 left, Vector2 right, Color color, float alpha)
    {
        Span<Vector2> points = stackalloc Vector2[] { apex, left, right };
        Span<Color> colors = stackalloc Color[]
        {
            new(color, alpha * .92f), new(color, alpha * .14f), new(color, alpha * .27f)
        };
        DrawPolygon(points, colors, default, null);
    }
}
