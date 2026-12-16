using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Vfx;

internal sealed partial class CyberFieldVfx : Node2D
{
    private static GradientTexture2D _halo;
    private Vector2 _end;
    private CardModel _receiver;
    private Func<bool> _sameMonster;
    private Texture2D _portrait;
    private float _age;
    private bool _started;

    internal readonly record struct Offering(DuelThreadOrigin Slot, Texture2D Portrait);

    private static bool VisibleBoard(DuelFieldMotionVfx board) =>
        IsInstanceValid(board) && board.IsInsideTree() && !board.IsQueuedForDeletion()
        && board.IsVisibleInTree() && SaveManager.Instance?.PrefsSave?.FastMode != FastModeType.Instant;

    internal static Offering? Capture(CardModel victim)
    {
        Offering? result = null;
        ThermalVortexCombatVfx.PlaySafe(nameof(Capture), () =>
        {
            if (DuelFieldMotionVfx.Capture(victim) is { } slot && VisibleBoard(slot.Board))
                result = new Offering(slot, victim.Portrait);
        });
        return result;
    }

    internal static void Absorb(Offering? from, CardModel monster, Func<bool> sameMonster) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(Absorb), () =>
        {
            if (from is not { } source || !VisibleBoard(source.Slot.Board) || source.Slot.Scale <= 0)
                return;
            source.Slot.Board.AddChild(new CyberFieldVfx
            {
                Name = "InfinityAbsorb", Scale = Vector2.One * source.Slot.Scale,
                Position = source.Slot.Point + Vector2.Down * (33 * source.Slot.Scale),
                _receiver = monster, _sameMonster = sameMonster, _portrait = source.Portrait
            });
        });

    internal static void Strike(CardModel monster, Creature target) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(Strike), () =>
        {
            if (DuelFieldMotionVfx.Capture(monster) is not { } slot || slot.Scale <= 0
                || !VisibleBoard(slot.Board) || target is not { IsAlive: true })
                return;
            var hit = target.GetCreatureNode()?.Hitbox;
            if (!IsInstanceValid(hit) || !hit.IsInsideTree() || hit.Size.X <= 0 || hit.Size.Y <= 0)
                return;
            var plane = slot.Board.GetGlobalTransformWithCanvas();
            if (Mathf.IsZeroApprox(plane.Determinant()))
                return;
            var center = plane.AffineInverse() * (hit.GetGlobalTransformWithCanvas() * (hit.Size * .5f));
            if (!center.IsFinite())
                return;
            var source = slot.Point + new Vector2(14, 21) * slot.Scale;
            slot.Board.AddChild(new CyberFieldVfx
            {
                Name = "InfinityStrike", Position = source, Scale = Vector2.One * slot.Scale,
                ZAsRelative = false, ZIndex = -7, _end = (center - source) / slot.Scale,
                _started = true
            });
        });

    public override void _Process(double delta)
    {
        try
        {
            if (GetParent() is not DuelFieldMotionVfx board || !VisibleBoard(board)
                || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } combat)
            {
                QueueFree();
                return;
            }
            if (combat.IsPaused)
                return;
            if (_receiver != null)
            {
                // Paying the material temporarily freezes the field UI. Only
                // the drawing waits. Follow the actual face as the gap closes.
                if (!_started && MonsterFieldService.IsVisualMutationInProgress(board.Viewer))
                    return;
                if (!_sameMonster() || DuelFieldMotionVfx.Capture(_receiver) is not { } current
                    || !ReferenceEquals(current.Board, board) || !Mathf.IsEqualApprox(current.Scale, Scale.X))
                {
                    QueueFree();
                    return;
                }
                _end = (current.Point + Vector2.Down * (33 * current.Scale) - Position) / Scale.X;
                _started = true;
            }
            _age += (float)delta * (SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Fast ? 2 : 1);
            if (_age >= (_receiver == null ? .275f : .44f))
                QueueFree();
            else
                QueueRedraw();
        }
        catch (Exception error)
        {
            QueueFree();
            MainFile.Logger.Info("Infinity effect skipped: " + error.Message);
        }
    }

    public override void _Draw()
    {
        if (!_started)
            return;
        _halo ??= new GradientTexture2D
        {
            Width = 96, Height = 96, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f),
            Gradient = new Gradient
            {
                Colors = [Colors.White, new Color(1, 1, 1, .45f), new Color(1, 1, 1, 0)],
                Offsets = [0f, .32f, 1f]
            }
        };
        if (_receiver == null)
            CyberInk.Strike(this, _halo, Vector2.Zero, _end, _age);
        else
            CyberInk.Consume(this, _halo, _portrait, Vector2.Zero, _end, _age);
    }
}
