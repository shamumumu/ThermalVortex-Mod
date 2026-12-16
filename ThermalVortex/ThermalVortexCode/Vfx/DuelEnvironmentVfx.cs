using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// Uses the same 288-unit resting pose and layer order as SealedGuardianVfx.
// Only the small pendant glint belongs in front of the original action sheets.
internal sealed partial class DuelEnvironmentVfx : Node2D
{
    private const string Folder = MainFile.ResPath + "/images/vfx/duel_aura/";
    private static readonly Color Gold = new("ffb638");
    private static readonly Color Lilac = new("cb9aff");
    private static readonly Color Blue = new("6adcff");
    private static readonly Color Copper = new("f79441");
    private readonly Vector2[] _path = new Vector2[39];
    private Player _owner;
    private YugiNativeActionController _actor;
    private CanvasItem _guardian;
    private Sprite2D _pendant;
    private Texture2D _vortex;
    private float _clock, _gate, _shadow, _magnet, _gateAge = 1, _puzzleAge = 1;
    private float _magneticPulse, _presence = 1;
    private float _weld, _spent, _discharge;
    private int _stacks;
    private bool _instant;
    private GradientTexture2D _light;
    private GradientTexture2D Light => _light ??= new GradientTexture2D
    {
        Width = 96, Height = 96, Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f),
        Gradient = new Gradient
        {
            Colors = [Colors.White, new Color(1,1,1,.45f), new Color(1,1,1,0)],
            Offsets = [0f, .32f, 1f]
        }
    };

    internal static void Attach(Sprite2D sprite, Player player)
    {
        if (sprite.HasNode(nameof(DuelEnvironmentVfx)) ||
            sprite.GetNodeOrNull<YugiNativeActionController>("YugiNativeActions") is not { } actor)
            return;
        sprite.AddChild(new DuelEnvironmentVfx
        {
            Name = nameof(DuelEnvironmentVfx), _actor = actor, _owner = player,
            ShowBehindParent = true, Visible = false, TextureFilter = TextureFilterEnum.Linear
        });
    }

    private static void Notify(Creature owner, Action<DuelEnvironmentVfx> pulse) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(DuelEnvironmentVfx), () =>
        {
            if (owner?.GetCreatureNode()?.Visuals?.FindChild("YugiSprite", true, false)?
                    .GetNodeOrNull<DuelEnvironmentVfx>(nameof(DuelEnvironmentVfx)) is { } art
                && ReferenceEquals(art._owner, owner.Player))
                pulse(art);
        });

    internal static void OnGate(Creature owner) => Notify(owner, art => art._gateAge = 0);
    internal static void OnWeldReleased(Creature owner) => Notify(owner, art => art._discharge = 1);
    internal static void OnPuzzle(Creature owner) => Notify(owner, art => art._puzzleAge = 0);

    private static Texture2D ReadArt(string name)
    {
        var path = Folder + name + ".png";
        if (ResourceLoader.Exists(path) && ResourceLoader.Load<Texture2D>(path) is { } texture)
            return texture;
        if (Godot.FileAccess.FileExists(path))
        {
            using var image = new Image();
            if (image.LoadPngFromBuffer(Godot.FileAccess.GetFileAsBytes(path)) == Error.Ok)
            {
                image.GenerateMipmaps();
                return ImageTexture.CreateFromImage(image);
            }
        }
        MainFile.Logger.Info("Duel environment art unavailable: " + name);
        return null;
    }

    private void Clear()
    {
        Visible = false;
        if (IsInstanceValid(_pendant))
            _pendant.Visible = false;
        _stacks = 0;
        _weld = _spent = _discharge = 0;
        _gate = _magnet = _shadow = _magneticPulse = 0;
        _gateAge = _puzzleAge = 1;
    }

    public override void _Process(double delta)
    {
        try
        {
            if (CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } manager
                || !_actor.TryGetSealAnchor(out var foot, out var unit, out var casting)
                || !LocalContext.IsMe(_owner) || _owner.PlayerCombatState is null || ExodiaTorso.IsVictoryResolving(_owner))
            {
                Clear();
                return;
            }
            if (manager.IsPaused)
                return;
            var hero = _owner.Creature;
            var gate = hero.HasPower<FusionGatePower>();
            var dark = hero.HasPower<DarkDuelPower>();
            int stacks = Math.Max(0, hero.GetPower<DormantMagneticFieldPower>()?.Amount ?? 0);
            var welding = hero.GetPower<CyberWeldingPower>();
            if (!gate && !dark && stacks == 0 && !Visible && _puzzleAge >= 1
                && welding is null && _discharge <= 0)
                return;

            var mode = SaveManager.Instance?.PrefsSave?.FastMode;
            _instant = mode == FastModeType.Instant;
            var dt = Math.Min(.1f, (float)delta);
            float step = _instant ? 2 : dt * (mode == FastModeType.Fast ? 1.8f : 1);
            if (!_instant)
                _clock += dt;
            Position = foot;
            Scale = unit;
            _guardian ??= GetParent().GetNodeOrNull<CanvasItem>("SealedGuardian");
            var dim = _guardian is { Visible: true } ? .55f : 1f;
            _presence = Mathf.MoveToward(_presence, dim * (casting ? .42f : 1), 3.6f * step);
            if (gate && _gate == 0)
                _vortex ??= ReadArt("gate");
            _gate = Fade(_gate, gate, step);
            _shadow = Fade(_shadow, dark, step);
            _magnet = Fade(_magnet, stacks > 0, step);
            if (stacks != _stacks)
                _magneticPulse = 1;
            _stacks = stacks;
            _magneticPulse = Math.Max(0, _magneticPulse - step * 2.2f);
            _gateAge = Math.Min(1, _gateAge + step * 1.3f);
            _puzzleAge = Math.Min(1, _puzzleAge + step * 1.4f);
            // A fresh weld and the previous penalty may overlap. A preview
            // never starts a pulse and a multihit only consumes one charge.
            _weld = Mathf.MoveToward(_weld, welding?.HasPendingOutput == true ? 1 : 0, 7 * step);
            _spent = Mathf.MoveToward(_spent, welding?.CurrentReductionPercent > 0 ? 1 : 0, 6 * step);
            _discharge = welding is null ? 0 : Math.Max(0, _discharge - 3.8f * step);
            Pendant(casting);
            Visible = _gate + _shadow + _magnet + _weld + _spent + _discharge > 0;
            if (Visible)
                QueueRedraw();
        }
        catch (Exception e)
        {
            Clear();
            SetProcess(false);
            MainFile.Logger.Info("Duel environment disabled: " + e.Message);
        }
    }

    private static float Fade(float value, bool active, float step) =>
        Mathf.MoveToward(value, active ? 1 : 0, step * (active ? 1.8f : 4.5f));

    private void Pendant(bool casting)
    {
        if (_puzzleAge >= 1)
        {
            if (IsInstanceValid(_pendant))
                _pendant.Visible = false;
            return;
        }
        if (_pendant is null)
        {
            _pendant = new Sprite2D { Name = "PuzzleResonance", Texture = Light };
            GetParent().AddChild(_pendant);
        }
        var pulse = MathF.Sin(_puzzleAge * Mathf.Pi);
        _pendant.Position = Position + Scale * new Vector2(13, -155);
        _pendant.Scale = Scale * (.45f + .53f * pulse);
        _pendant.Modulate = new Color(Gold, .85f * pulse);
        _pendant.Visible = !casting;
    }

    private void Glow(Vector2 center, Vector2 radius, Color color, float strength) =>
        DrawTextureRect(Light, new Rect2(center - radius, radius * 2), false, new Color(color, strength));

    public override void _Draw()
    {
        if (!Visible)
            return;
        if (_gate > 0 && _vortex != null)
            Portal();
        if (_shadow > 0)
            Shadow();
        if (_magnet > 0)
            Field();
        if (_weld + _spent + _discharge > 0 && _actor.HoldingCardFan)
            CyberInk.Weld(this, Light, _weld, _spent, _discharge, _clock, Math.Max(_presence, _discharge));
    }

    private void Portal()
    {
        float pulse = _instant ? 0 : MathF.Sin(Mathf.Pi * _gateAge);
        float r = (136 - 21 * pulse) * (.76f + .24f * _gate);
        var center = new Vector2(244, -286 + 4 * MathF.Sin(_clock));
        float a = _presence * _gate * (.65f + .28f * pulse);
        Glow(center, new Vector2(r, r) * 1.18f, new Color("6c2f9e"), a * .66f);
        DrawSetTransform(center, -.1f * _clock - .28f * pulse);
        DrawTextureRect(_vortex, new Rect2(-r, -r, r * 2, r * 2), false, new Color(1, 1, 1, a));
        DrawSetTransform(Vector2.Zero);
        // Foreshortened green inlay and six independently orbiting mineral facets.
        var focus = center + new Vector2(0, r * .48f);
        var line = new Color("c1e756");
        for (int k = -3; k <= 3; k++)
            DrawLine(focus + new Vector2(k * 3, 0), focus + new Vector2(k * .27f, .46f) * r,
                new Color(line, a * .5f), 1.2f, true);
        for (int k = 1; k <= 4; k++)
        {
            float v = .46f * k * k / 16;
            DrawLine(focus + new Vector2(-v * 1.8f, v) * r, focus + new Vector2(v * 1.8f, v) * r,
                new Color(line, a * .56f), 1, true);
        }
        for (int i = 0; i < 6; i++)
        {
            var angle = i * Mathf.Tau / 6 + .14f * _clock + .3f * pulse;
            var pos = center + Vector2.Right.Rotated(angle) * r * (.78f + .08f * MathF.Sin(i * 14 + _clock));
            var up = Vector2.Up.Rotated(angle + .41f) * (8 + (i % 3) * 4);
            var side = up.Orthogonal() * .36f;
            DrawColoredPolygon([pos - up, pos - side, pos + up, pos + side], new Color(new Color("27132c"), a));
            DrawColoredPolygon([pos - side, pos + up, pos + side * .6f], new Color(Lilac, a));
            DrawLine(pos - side, pos - up, new Color(Lilac, a * .65f), 1.4f, true);
        }
    }

    private void Shadow()
    {
        var a = _presence * _shadow;
        var violet = new Color("7228b9");
        Glow(new Vector2(0, -12), new Vector2(177, 33), new Color("10051e"), .94f * a);
        for (var i = 0; i < 11; i++)
        {
            float t = (_clock * .27f + i * .619f) % 1;
            float x = 25 * (i - 5) + 13 * MathF.Sin(i * 8 + 4 * t);
            var pos = new Vector2(x, -9 - t * (38 + (i % 4) * 18));
            float strength = a * MathF.Sin(t * Mathf.Pi);
            Glow(pos, new Vector2(42, 54), new Color("230f31"), .72f * strength);
            Glow(pos + Vector2.Down * 6, new Vector2(23, 32), violet, .55f * strength);
            if (i % 3 == 0)
            {
                var v = new Vector2(1.4f, -6);
                var w = new Vector2(3, 1);
                DrawPolyline([pos - v, pos + w, pos + v, pos - w, pos - v],
                    new Color(Lilac, .62f * strength), 1.35f, true);
            }
        }
    }

    private void Field()
    {
        var a = _magnet * _presence;
        var bands = Math.Clamp(_stacks, 1, 5);
        for (int i = 0; i < bands; i++)
        {
            float tilt = i % 2 == 0 ? -.23f : .24f;
            var center = new Vector2(0, -83 - 17 * i);
            var tint = i % 2 == 0 ? Blue : Lilac;
            for (var k = 0; k < _path.Length; k++)
            {
                float theta = Mathf.Tau * k / (_path.Length - 1);
                var at = new Vector2((127 + 7 * i) * MathF.Cos(theta), (26 + 3 * i) * MathF.Sin(theta));
                _path[k] = center + at.Rotated(tilt);
            }
            DrawPolyline(_path, new Color(tint, a * .13f), 7, true);
            DrawPolyline(_path, new Color(tint, a * (.54f + .35f * _magneticPulse)), 1.6f, true);
            for (int side = -1; side <= 1; side += 2)
            {
                var pos = center + (Vector2.Right * side).Rotated(tilt) * (127 + i * 7);
                var pole = side < 0 ? Copper : Blue;
                Glow(pos, new Vector2(21, 19), pole, a * .86f);
                DrawCircle(pos, 6, new Color(new Color("281931"), a));
                DrawCircle(pos, 4.7f, new Color(pole, a), false, 1.7f, true);
                DrawLine(pos - Vector2.Right * 2, pos + Vector2.Right * 2, new Color(pole, a), 1.25f);
                if (side < 0)
                    DrawLine(pos - Vector2.Up * 2, pos + Vector2.Up * 2, new Color(pole, a), 1.25f);
            }
            var theta2 = _clock * (i % 2 == 0 ? 1.3f : -1.2f) + i * 2f;
            var spark = center + new Vector2((127 + 7 * i) * MathF.Cos(theta2),
                (26 + 3 * i) * MathF.Sin(theta2)).Rotated(tilt);
            Glow(spark, new Vector2(15, 9), tint, .84f * a);
            DrawCircle(spark, 2.6f, new Color(Colors.White, a));
        }
    }
}
