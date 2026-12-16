using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Vfx;

internal readonly record struct DuelThreadOrigin(DuelFieldMotionVfx Board, Vector2 Point, float Scale);

// Committed materials and successive hits can disappear in one resolution.
// Keep their positions on the board, independent of the next slot rebuild.
internal sealed partial class DuelFieldThreads : Node2D
{
    private static readonly Color Amethyst = new("a466f3");
    private static readonly Color Rose = new("ff305e");
    private static readonly Color Blush = new("ffd7b9");
    private static readonly Color Light = new("fff4c9");
    private readonly Vector2[] _path = new Vector2[25];
    private DuelThreadOrigin[] _points;
    private Vector2 _destination;
    private float _age;
    private bool _life;

    internal static DuelThreadOrigin[] Materials(IEnumerable<CardModel> cards)
    {
        try
        {
            if (SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant)
                return [];
            var points = new List<DuelThreadOrigin>();
            foreach (var card in cards)
                if (MonsterFieldService.IsOnField(card) && DuelFieldMotionVfx.Capture(card) is { } origin)
                    points.Add(origin);
            return points.ToArray();
        }
        catch (Exception error)
        {
            MainFile.Logger.Info("Material anchors unavailable: " + error.Message);
            return [];
        }
    }

    internal static void Fuse(DuelThreadOrigin[] points)
    {
        if (points.Length == 0)
            return;
        var center = Vector2.Zero;
        foreach (var p in points)
            center += p.Point;
        Play(points, center / points.Length + Vector2.Up * (28 * points[0].Scale), false);
    }

    internal static void SharedLife(DuelThreadOrigin from, DuelThreadOrigin to)
    {
        if (ReferenceEquals(from.Board, to.Board))
            Play([from], to.Point, true);
    }

    private static void Play(DuelThreadOrigin[] points, Vector2 target, bool life) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(DuelFieldThreads), () =>
        {
            var board = points[0].Board;
            if (!IsInstanceValid(board) || !board.IsInsideTree() || board.IsQueuedForDeletion()
                || SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant)
                return;
            board.AddChild(new DuelFieldThreads
            {
                Name = life ? "SharedFateLink" : "MaterialConvergence",
                _life = life, _destination = target, _points = points
            });
        });

    public override void _Process(double delta)
    {
        var mode = SaveManager.Instance?.PrefsSave?.FastMode;
        if (mode == FastModeType.Instant || CombatManager.Instance is not { IsInProgress:true, IsOverOrEnding:false } manager)
        {
            QueueFree();
            return;
        }
        if (manager.IsPaused) return;
        _age += (float)delta * (mode == FastModeType.Fast ? 2 : 1) / (_life ? .59f : .48f);
        if (_age >= 1)
            QueueFree();
        else
            QueueRedraw();
    }

    private void DrawSharedLife(float intensity)
    {
        var origin = _points[0];
        var scale = origin.Scale;
        // Capture() targets the upper border for fusion. The life link runs
        // through the lower portrait, with its two ends clear of the HP text.
        var offset = Vector2.Down * (49 * scale);
        var start = origin.Point + offset;
        var end = _destination + offset;
        var travel = Mathf.SmoothStep(0, .82f, _age);
        for (var sign = -1; sign <= 1; sign += 2)
        {
            for (var i = 0; i < _path.Length; ++i)
            {
                var u = (float)i / (_path.Length - 1);
                var twist = 7 * sign * Mathf.Sin(Mathf.Tau * u - 3 * Mathf.Pi * _age);
                _path[i] = start.Lerp(end, u) + Vector2.Up * (scale * Mathf.Sin(Mathf.Pi * u) * (17 + twist));
            }
            DrawPolyline(_path, new Color(Rose, intensity * .3f), 7 * scale, true);
            DrawPolyline(_path, new Color(Rose, intensity), 3 * scale, true);
            DrawPolyline(_path, new Color(Blush, intensity), 1.2f * scale, true);
            var index = (int)MathF.Round((sign > 0 ? travel : 1 - travel) * (_path.Length - 1));
            var point = _path[index];
            DrawCircle(point, 6 * scale, new Color(Rose, intensity * .42f));
            DrawCircle(point, 2.5f * scale, new Color(Light, intensity));
            var anchor = sign > 0 ? start : end;
            DrawCircle(anchor, 8 * scale, new Color(Rose, intensity * .37f));
            var ray = Vector2.Up * (5 * scale);
            DrawLine(anchor - ray, anchor + ray, new Color(Blush, intensity), 1.8f * scale, true);
            DrawLine(anchor - ray.Orthogonal(), anchor + ray.Orthogonal(), new Color(Light, intensity), 1.8f * scale, true);
        }
    }

    public override void _Draw()
    {
        var intensity = Mathf.SmoothStep(0, .12f, _age) * (1 - Mathf.SmoothStep(.6f, 1, _age));
        if (_life)
        {
            DrawSharedLife(intensity);
            return;
        }
        var head = Mathf.SmoothStep(0, .62f, _age);
        var tail = Mathf.SmoothStep(.39f, 1, _age);
        var tint = Amethyst;
        var glow = Light;
        foreach (var origin in _points)
        {
            var s = origin.Scale;
            var start = origin.Point;
            var v = _destination - start;
            var side = v.Normalized().Orthogonal();
            for (int j = -1; j <= 1; j += 2)
            {
                for (int i = 0; i < _path.Length; ++i)
                {
                    var u = Mathf.Lerp(tail, head, (float)i / (_path.Length - 1));
                    var bend = Mathf.Sin(u * Mathf.Pi);
                    var twist = Mathf.Sin(3 * Mathf.Tau * u - 7 * _age) * (j * 4.3f);
                    _path[i] = start + u * v + (side * twist + Vector2.Up * 14) * (bend * s);
                }
                DrawPolyline(_path, new Color(tint, intensity * .30f), 8 * s, true);
                DrawPolyline(_path, new Color(j == 1 ? glow : tint, intensity), 2.1f * s, true);
            }
            var spark = _path[^1];
            DrawCircle(spark, 8 * s, new Color(glow, intensity * .36f));
            DrawCircle(spark, 3 * s, new Color(Light, intensity));
            DrawArc(start, (6 + 16 * head) * s, 0, Mathf.Tau, 28, new Color(tint, intensity), 2 * s, true);
        }
        if (_age > .43f)
        {
            float r = (4 + 12 * Mathf.SmoothStep(.43f, 1, _age)) * _points[0].Scale;
            DrawArc(_destination, r, 0, Mathf.Tau, 24, new Color(glow, intensity), 1.8f, true);
            DrawLine(_destination - Vector2.Up * r, _destination + Vector2.Up * r, new Color(Light, intensity), 2, true);
            DrawLine(_destination - Vector2.Right * r, _destination + Vector2.Right * r, new Color(Light, intensity), 2, true);
        }
    }
}
