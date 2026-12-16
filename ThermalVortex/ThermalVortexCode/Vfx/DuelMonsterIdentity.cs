using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// Slot furniture has a fixed 72 x 100 coordinate system. Only the portrait
// receives the spectral material; the HP strip and count remain fully opaque.
internal partial class DuelMonsterIdentity : Node2D
{
    private static readonly Color Iron = new("191b2e");
    private static readonly Color Nickel = new("8892ad");
    private static readonly Color Spark = new("e5fcff");
    private static readonly Color Mist = new("a7e7fc");
    private static readonly Color Amethyst = new("d3a2ff");
    private static Shader _ghostShader;
    private ShaderMaterial _veil;
    private CardModel _card;
    private int _devoured;
    private bool _infinity;
    private bool _pendingHerz;
    private string _seat;
    private bool _local;
    private bool _ghost;
    private float _time;
    private float _chargeAge = 1;
    private float _speed;

    private const string VeilCode = """
        shader_type canvas_item;
        uniform float phase;
        void fragment() {
            vec4 ink = COLOR;
            float light = dot(ink.rgb, vec3(0.25, 0.65, 0.10));
            float wave = sin(phase * 2.3 + UV.y * 14.0 + UV.x * 4.0);
            float sheen = smoothstep(0.76, 1.0, wave);
            vec3 shade = mix(vec3(0.09, 0.045, 0.22), vec3(0.82, 0.72, 1.0), light);
            shade += vec3(0.16, 0.09, 0.31) * sheen;
            shade += vec3(0.14, 0.025, 0.24) * smoothstep(0.55, 1.0, UV.y);
            COLOR = vec4(shade, ink.a * (0.81 + 0.08 * wave));
        }
        """;

    internal void Bind(CardModel card, Player viewer, TextureRect portrait)
    {
        if (card is null)
        {
            Clear(portrait);
            return;
        }
        var count = CyberDevourState.GetDevouredMonsterCount(card);
        // Slot reuse, load and control transfers must not invent a new devour.
        if (!ReferenceEquals(card, _card))
            _chargeAge = 1;
        else if (count > _devoured)
            _chargeAge = 0;
        _card = card;
        _devoured = count;
        _infinity = count > 0 && CyberDragonInfinityPower.IsDevourer(card);
        _ghost = MonsterFieldHealthService.IsZeroHealthProtected(card)
            && MonsterFieldHealthService.PeekHealth(card) is { IsValid: true, CurrentHp: 0 };
        SetVeil(portrait, _ghost);
        _local = ReferenceEquals(card.Owner, viewer);
        _seat = ControllerSeat(viewer, card.Owner);
        _speed = SaveManager.Instance?.PrefsSave?.FastMode switch
        {
            FastModeType.Instant => 0,
            FastModeType.Fast => 1.75f,
            _ => 1
        };
        if (_speed == 0)
            _chargeAge = 1;
        // Reservation comes after the first visual bind and can transfer
        // between players without the monster leaving this seat.
        var watchHerz = card is CyberDragonHerz or ChaosPhantom;
        _pendingHerz = watchHerz && HasReservation(card);
        Visible = _ghost || count > 0 || _seat is not null || watchHerz;
        SetProcess(watchHerz || (_speed > 0 && (_ghost || (count > 0 && !_infinity))));
        QueueRedraw();
    }

    private static bool HasReservation(CardModel card) =>
        card.Owner?.Creature?.GetPower<CyberDragonHerzPower>()?.IsPending(card) == true;

    internal void Clear(TextureRect portrait)
    {
        SetVeil(portrait, false);
        _card = null;
        _pendingHerz = false;
        _ghost = false;
        _devoured = 0;
        _seat = null;
        Hide();
        SetProcess(false);
    }

    private static string ControllerSeat(Player viewer, Player owner)
    {
        // The shared field order starts with the caster and is mutable. Seat
        // numbers instead follow the run's stable player list on both clients.
        if (owner is null || SharedMonsterField.GetMembers(viewer).Count < 2
            || !SharedMonsterField.Contains(viewer, owner))
            return null;
        var index = 0;
        foreach (var player in viewer.RunState.Players)
        {
            index++;
            if (ReferenceEquals(player, owner))
                return $"P{index}";
        }
        return null;
    }

    private void SetVeil(TextureRect portrait, bool enabled)
    {
        if (!GodotObject.IsInstanceValid(portrait))
            return;
        if (!enabled)
        {
            if (_veil is not null && ReferenceEquals(portrait.Material, _veil))
                portrait.Material = null;
            return;
        }
        if (portrait.Material is null)
        {
            _ghostShader ??= new Shader { Code = VeilCode };
            _veil ??= new ShaderMaterial { Shader = _ghostShader };
            _veil.SetShaderParameter("phase", 0f);
            portrait.Material = _veil;
        }
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
            return;
        if (_card is CyberDragonHerz or ChaosPhantom)
        {
            var pending = HasReservation(_card);
            var changed = pending != _pendingHerz;
            _pendingHerz = pending;
            if (_speed == 0 || (!pending && !_ghost && (_devoured == 0 || _infinity)))
            {
                if (changed)
                    QueueRedraw();
                return;
            }
        }
        _time += (float)delta;
        _chargeAge = Math.Min(1, _chargeAge + (float)delta * _speed);
        if (_ghost)
            _veil?.SetShaderParameter("phase", _time);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_ghost)
            DrawSpirit();
        if (_pendingHerz)
            HerzInk.Pending(this, _speed == 0 ? 0 : _time);
        if (_devoured > 0 && _infinity)
            CyberInk.Scales(this, _devoured);
        else if (_devoured > 0)
            DrawMachinery();
        if (_seat is not null)
            DrawSeat();
    }

    private void DrawMachinery()
    {
        // Add paired teeth from the bottom up. Once both rails are full
        // the existing numeric badge remains authoritative for higher totals.
        var rows = Math.Min(6, _devoured);
        var surge = 1 - Mathf.SmoothStep(.07f, .51f, _chargeAge);
        var tint = Amethyst.Lerp(Mist, Math.Min(1f, _devoured / 9f));
        Span<Vector2> tooth = stackalloc Vector2[6];
        for (var side = -1; side <= 1; side += 2)
        {
            var anchor = new Vector2(36 + side * 32, 68);
            var inward = Vector2.Left * side;
            var top = anchor + Vector2.Up * (8 * rows + 1);
            DrawLine(anchor, top, Iron, 5, true);
            DrawLine(anchor, top, new Color(tint, .72f), 1.5f, true);
            for (var j = 0; j < rows; j++)
            {
                var p = anchor + Vector2.Up * (j * 8 + 1);
                var height = Vector2.Up * 6;
                var width = 6 + (j == rows - 1 ? 3 * surge : 0);
                tooth[0] = tooth[5] = p - inward * 1.5f;
                tooth[1] = p + inward * (width - 2);
                tooth[2] = p + inward * width + height * .52f;
                tooth[3] = p + inward * (width - 1) + height;
                tooth[4] = p - inward * 1.5f + height;
                DrawColoredPolygon(tooth[..5], Nickel, default, null);
                DrawPolyline(tooth, Iron, 1.2f, true);
                var power = .66f + .2f * Mathf.Cos(4 * _time - j * .8f) + .14f * surge;
                DrawLine(p + height * .55f, tooth[2] - inward, tint.Lerp(Spark, power), 2.5f, true);
            }
        }
        // The lit rail stays above the HP panel, below the monster artwork.
        var reach = 5 + 24 * (1 - 1f / (1 + .55f * _devoured));
        DrawLine(new(7, 69), new(65, 69), Iron, 3.8f, true);
        DrawLine(new(36 - reach, 69), new(36 + reach, 69), tint.Lerp(Spark, surge), 2, true);
    }

    private void DrawSpirit()
    {
        // Keep the spectral light along the two inner rails, above the HP band.
        Span<Vector2> wisp = stackalloc Vector2[6];
        for (var side = -1; side <= 1; side += 2)
        {
            var rail = 36 + side * 30;
            DrawLine(new(rail, 13), new(rail, 64), new Color(.39f,.14f,.85f,.56f), 4, true);
            DrawLine(new(rail, 13), new(rail, 64), new Color(Amethyst,.94f), 1.3f, true);
            for (var i = 0; i < 3; i++)
            {
                var t = (_time * .6f + i / 3f + (side > 0 ? 1/6f : 0)) % 1;
                var alpha = Mathf.Sin(Mathf.Pi * t);
                var p = new Vector2(36 + side * (19 + 5 * i), 63 - 70 * t);
                var bend = 5 * Mathf.Sin(_time * 3.77f + i * 3 + side);
                wisp[0] = p + new Vector2(0, 8);
                wisp[1] = p + new Vector2(-5, 1);
                wisp[2] = p + new Vector2(-3 + bend, -7);
                wisp[3] = p + new Vector2(bend, -17);
                wisp[4] = p + new Vector2(4 + bend, -6);
                wisp[5] = p + new Vector2(5, 1);
                DrawColoredPolygon(wisp, new Color(.55f,.22f,1,.59f * alpha), default, null);
                DrawCircle(p, 4, new Color(Amethyst, .4f * alpha));
                DrawCircle(p, 1.6f, new Color(Spark, alpha));
            }
        }
        var center = new Vector2(36, 60 + 1.7f * Mathf.Sin(_time * 2));
        DrawCircle(center, 7.5f, new Color(.18f, .09f, .33f, .82f));
        Span<Vector2> flame = stackalloc Vector2[]
        {
            center + new Vector2(2, -7), center + new Vector2(1, -2), center + new Vector2(4, -1),
            center + new Vector2(3, 4), center + new Vector2(0, 6), center + new Vector2(-4, 3),
            center + new Vector2(-4, -1)
        };
        DrawColoredPolygon(flame, Mist, default, null);
        DrawCircle(center + new Vector2(0, 2), 2, Spark);
    }

    private void DrawSeat()
    {
        var color = _local ? new Color("ffdb85") : Mist;
        Span<Vector2> tab = stackalloc Vector2[]
        {
            new(1, 18), new(20, 18), new(20, 31), new(10.5f, 35), new(1, 31), new(1, 18)
        };
        DrawColoredPolygon(tab[..5], Iron, default, null);
        DrawPolyline(tab, color, 1.3f, true);
        DrawString(ThemeDB.FallbackFont, new(1, 29.5f), _seat, HorizontalAlignment.Center, 19, 11, color);
    }
}
