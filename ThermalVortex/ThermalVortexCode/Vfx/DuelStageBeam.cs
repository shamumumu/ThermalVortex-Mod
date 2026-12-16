using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// The stage itself stays at the center while monster faces slide between slots.
// The beam shares the field's transient layer with the existing replay sprite.
internal sealed partial class DuelStageBeam : Node2D
{
    private static readonly Vector2[] Glint = MakeGlint();
    private static readonly Color Ivory = new("fffce5");
    private static GradientTexture2D _halo;
    private Control _grid;
    private int _slot;
    private Vector2 _source;
    private float _progress;
    private float _speed;

    private static bool Live(Node node) =>
        GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    internal static void Play(RadiantStage stage, CardModel card, TextureRect icon)
    {
        var mode = SaveManager.Instance?.PrefsSave?.FastMode;
        var ui = NCombatRoom.Instance?.Ui;
        if (mode == FastModeType.Instant || !Live(ui) || !Live(icon)
            || !DuelRelicVisuals.TryGetCenter(stage, out var center))
            return;
        var effects = ui.GetNodeOrNull<Control>("ThermalVortexMonsterFieldEffects");
        var grid = ui.GetNodeOrNull<Control>($"{MonsterFieldUi.NodeName}/Slots");
        if (!Live(grid) || !Live(effects) || !grid.IsVisibleInTree() || !effects.IsVisibleInTree())
            return;

        var cards = MonsterFieldService.GetDisplayMonsters(stage.Owner);
        var total = Math.Max(MonsterFieldService.GetDisplayCapacity(stage.Owner), cards.Count);
        var index = (total - 1) / 2;
        if (index >= cards.Count || !ReferenceEquals(cards[index], card))
            index = total / 2;
        if (index >= cards.Count || !ReferenceEquals(cards[index], card))
            return;

        // The demo's (113,138) is the foot of the miniature stage, just below
        // the center of its icon. Include native relic hover scaling and rotation.
        var basis = icon.GetGlobalTransformWithCanvas();
        var source = center + basis.X * (icon.Size.X / 65f) + basis.Y * (icon.Size.Y * 20f / 65f);
        var overlay = effects.GetGlobalTransformWithCanvas();
        if (!source.IsFinite() || Mathf.IsZeroApprox(overlay.Determinant()))
            return;

        effects.AddChild(new DuelStageBeam
        {
            Name = nameof(DuelStageBeam), ZIndex = 3,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
            _grid = grid, _slot = index + 1, _source = overlay.AffineInverse() * source,
            _speed = mode == FastModeType.Fast ? 1.75f : 1f
        });
    }

    public override void _Process(double delta)
    {
        if (!Live(_grid) || !_grid.IsVisibleInTree() || !IsVisibleInTree()
            || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } manager)
        {
            QueueFree();
            return;
        }
        if (manager.IsPaused)
            return;
        _progress += (float)delta * _speed / DuelRelicAccent.PulseDuration;
        if (_progress >= 1)
            QueueFree();
        else
            QueueRedraw();
    }

    public override void _Draw()
    {
        try
        {
            // On replay, listeners may rebuild and sort the grid later in the
            // same frame. Resolve the physical stage after layout, at draw time.
            if (_progress <= 0 || !Live(_grid))
                return;
            var slot = _grid.GetNodeOrNull<Control>($"Slot{_slot}");
            if (!Live(slot) || slot.Size.X <= 0 || slot.Size.Y <= 0)
                return;
            var stage = slot.GetNodeOrNull<Node2D>("RadiantStage");
            if (!Live(stage) || !stage.IsVisibleInTree())
                return;
            var inverse = GetGlobalTransformWithCanvas().AffineInverse();
            var frame = inverse * slot.GetGlobalTransformWithCanvas();
            var basePoint = frame * (slot.Size * new Vector2(.5f, .27f));
            var half = frame.X * (slot.Size.X * 26f / 72f);
            if (Mathf.IsZeroApprox(half.Cross(basePoint - _source)))
                return;

            var strength = DuelRelicAccent.PulseIntensity(_progress);
            var left = basePoint - half;
            var right = basePoint + half;
            var midLeft = _source.Lerp(left, .5f);
            var midRight = _source.Lerp(right, .5f);
            var middle = new Color(1, 188/255f, 61/255f, strength * 16/255f);
            var end = new Color(1, 254/255f, 215/255f, strength * 75/255f);
            Span<Vector2> cone = stackalloc Vector2[] { _source, midLeft, midRight };
            Span<Color> upper = stackalloc Color[] { new(1, 177/255f, 50/255f, strength * 80/255f), middle, middle };
            DrawPolygon(cone, upper, default, null);
            Span<Vector2> lower = stackalloc Vector2[] { midLeft, left, right, midRight };
            Span<Color> pool = stackalloc Color[] { middle, end, end, middle };
            DrawPolygon(lower, pool, default, null);

            // The crown is at (150,63) in the 300px-wide overscanned sprite.
            // Its actual transform accounts for the shortened arch on wrapped rows.
            var arch = stage.GetNodeOrNull<Sprite2D>("Proscenium");
            var tip = Live(arch) && arch.Texture is { } texture
                ? (inverse * arch.GetGlobalTransformWithCanvas()) * (new Vector2(.5f, .21f) * texture.GetWidth())
                : frame * (slot.Size * new Vector2(.5f, -.11f));
            DrawSetTransform(_source, 0, Vector2.One * (half.Length() / 26f * .43f));
            DrawColoredPolygon(Glint, new Color(Ivory, strength));
            DrawSetTransform(tip, 0, Vector2.One * (half.Length() / 26f * .86f));
            _halo ??= new GradientTexture2D
            {
                Width = 128, Height = 128, Fill = GradientTexture2D.FillEnum.Radial,
                FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f),
                Gradient = new Gradient { Colors = [Colors.White, new Color(1, 1, 1, 0)] }
            };
            DrawTextureRect(_halo, new Rect2(-60, -60, 120, 120), false,
                new Color(1, 180/255f, 80/255f, .32f * strength));
            DrawColoredPolygon(Glint, new Color(Ivory, strength));
        }
        catch (Exception ex)
        {
            QueueFree();
            MainFile.Logger.Info("Stage beam stopped: " + ex.Message);
        }
    }

    private static Vector2[] MakeGlint()
    {
        Vector2[] tips = [Vector2.Up, new(.93f, 0), Vector2.Down, new(-.93f, 0)];
        Vector2[] bends = [new(.082f, -.06f), new(.07f, .06f), new(-.08f, .06f), new(-.08f, -.06f)];
        var shape = new Vector2[24];
        for (var i = 0; i < shape.Length; i++)
        {
            var k = i / 6;
            var t = i % 6 / 6f;
            shape[i] = 21 * tips[k].Lerp(bends[k], t).Lerp(bends[k].Lerp(tips[(k + 1) % 4], t), t);
        }
        return shape;
    }
}
