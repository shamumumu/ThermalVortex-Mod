using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Vfx;

internal sealed partial class AliceStitchVfx : Node2D
{
    private static GradientTexture2D _glow;
    private Vector2 _from, _to;
    private float _scale = 1, _age, _wait;
    private CardModel _revived;
    private Func<bool> _sameEntry;
    private bool _ready;

    // The icon belongs to the paying player. Exhaust can be empty (and its
    // button hidden) by the time the returned monster is actually on the field.
    internal static void Signal(AliceInWonderlandPower power, CardModel returned = null) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(AliceStitchVfx), () =>
        {
            var owner = power.Owner;
            var room = NCombatRoom.Instance;
            if (owner?.Player is not { } player || !LocalContext.IsMe(player)
                || SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant
                || room?.Ui is not { } ui || !IsInstanceValid(ui) || !ui.IsVisibleInTree()
                || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false }
                || room.GetCreatureNode(owner) is not { } actor)
                return;
            var plane = ui.GetGlobalTransformWithCanvas();
            if (Mathf.IsZeroApprox(plane.Determinant()))
                return;
            foreach (var child in actor.FindChildren("*", "", true, false))
            {
                if (child is not NPower icon || !ReferenceEquals(icon.Model, power)
                    || !icon.IsVisibleInTree() || icon.Size.Y <= 0)
                    continue;
                var origin = plane.AffineInverse() * (icon.GetGlobalTransformWithCanvas()
                    * (icon.Size * new Vector2(.5f, .12f)));
                if (!origin.IsFinite()) return;
                ui.AddChild(new AliceStitchVfx
                {
                    Name = returned == null ? "AliceCost" : "AliceReturn",
                    ZIndex = -5, ZAsRelative = false, _from = origin, _revived = returned,
                    _sameEntry = returned == null ? null : MonsterFieldService.CaptureSharedFieldTarget(player, returned),
                    _ready = returned == null
                });
                return;
            }
        });

    private bool TrackSlot()
    {
        if (DuelFieldMotionVfx.Capture(_revived) is not { } slot || !slot.Board.IsVisibleInTree())
            return false;
        var plane = GetGlobalTransformWithCanvas();
        if (Mathf.IsZeroApprox(plane.Determinant())) return false;
        var local = plane.AffineInverse() * slot.Board.GetGlobalTransformWithCanvas();
        _to = local * (slot.Point + Vector2.Down * (94 * slot.Scale));
        _scale = local.X.Length() * slot.Scale;
        return _to.IsFinite() && _scale > .01f;
    }

    public override void _Process(double delta)
    {
        try
        {
            var speed = SaveManager.Instance?.PrefsSave?.FastMode;
            if (speed == FastModeType.Instant || !IsVisibleInTree()
                || CombatManager.Instance is not { IsInProgress:true, IsOverOrEnding:false } combat
                || (_sameEntry != null && !_sameEntry()))
            {
                QueueFree();
                return;
            }
            if (combat.IsPaused) return;
            // Target choice or an outer exhaust settlement may hold the
            // board for much longer than a frame. Only start our clock once
            // the paid monster can actually be displayed.
            if (!_ready && _revived != null && MonsterFieldService.IsVisualMutationInProgress(_revived.Owner))
                return;
            if (_revived != null && !TrackSlot())
            {
                // Do not point at a replacement or continue drawing over a closed board.
                if (_ready || (_wait += (float)delta) > .55f) QueueFree();
                return;
            }
            _ready = true;
            _age += (float)delta * (speed == FastModeType.Fast ? 2 : 1);
            if (_age >= (_revived == null ? .40f : .76f))
                QueueFree();
            else
                QueueRedraw();
        }
        catch (Exception error)
        {
            QueueFree();
            MainFile.Logger.Info("Alice effect skipped: " + error.Message);
        }
    }

    public override void _Draw()
    {
        if (!_ready || IsQueuedForDeletion()) return;
        _glow ??= new GradientTexture2D
        {
            Width = 96, Height = 96, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(.5f,.5f), FillTo = new Vector2(1,.5f),
            Gradient = new Gradient
            {
                Colors = [Colors.White, new Color(1,1,1,.45f), new Color(1,1,1,0)],
                Offsets = [0f,.32f,1f]
            }
        };
        if (_revived == null)
            AliceInk.Cost(this, _glow, _from, _age);
        else
            AliceInk.Return(this, _glow, _from, _to, _scale, _age);
    }
}
