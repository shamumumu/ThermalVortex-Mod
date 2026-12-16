using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.MonsterField;

namespace ThermalVortex.ThermalVortexCode.Vfx;

internal sealed partial class HerzEvolutionVfx : Node2D
{
    private CardModel _dragon;
    private Func<bool> _sameEntry;
    private Texture2D _shell;
    private float _age;

    internal static void Play(CyberFieldVfx.Offering? shell, CardModel dragon) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(HerzEvolutionVfx), () =>
        {
            if (shell is not { } old || !IsInstanceValid(old.Portrait)
                || SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant)
                return;
            var board = old.Slot.Board;
            if (!IsInstanceValid(board) || !board.IsInsideTree() || board.IsQueuedForDeletion()
                || !board.IsVisibleInTree())
                return;
            board.AddChild(new HerzEvolutionVfx
            {
                // Motion is +4. Draw at face depth (+1), under badges, rails and stage.
                ZIndex = -3, _shell = old.Portrait, _dragon = dragon,
                _sameEntry = MonsterFieldService.CaptureSharedFieldTarget(board.Viewer, dragon)
            });
        });

    public override void _Process(double delta)
    {
        try
        {
            var mode = SaveManager.Instance?.PrefsSave?.FastMode;
            if (mode == FastModeType.Instant || GetParent() is not DuelFieldMotionVfx board
                || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } combat
                || !_sameEntry())
            {
                QueueFree();
                return;
            }
            if (combat.IsPaused)
                return;
            if (!IsVisibleInTree())
            {
                QueueFree();
                return;
            }
            if (_age == 0 && MonsterFieldService.IsVisualMutationInProgress(board.Viewer))
                return;
            _age += (float)delta * (mode == FastModeType.Fast ? 2 : 1);
            if (_age >= HerzInk.Duration)
                QueueFree();
            else
                QueueRedraw();
        }
        catch (Exception error)
        {
            QueueFree();
            MainFile.Logger.Info("Herz reveal skipped: " + error.Message);
        }
    }

    public override void _Draw()
    {
        // Re-read the face after native tweens, including any move back
        // to Herz's old position. Never infer the dragon from a slot index.
        if (_age <= 0 || IsQueuedForDeletion() || !IsInstanceValid(_shell)
            || DuelFieldMotionVfx.Capture(_dragon) is not { } slot
            || !ReferenceEquals(slot.Board, GetParent()) || slot.Scale <= 0)
            return;
        DrawSetTransform(slot.Point - new Vector2(36, 8) * slot.Scale, 0, Vector2.One * slot.Scale);
        HerzInk.Evolve(this, _shell, _age);
    }
}
