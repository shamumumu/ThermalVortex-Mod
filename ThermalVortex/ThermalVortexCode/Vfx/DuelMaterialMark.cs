using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// Draw inside the native grid's clipping hierarchy. Base CardModel stays
// stable when the upgrade checkbox temporarily replaces the card preview.
internal sealed partial class DuelMaterialMark : Node2D
{
    private NGridCardHolder _holder;
    private NSimpleCardSelectScreen _screen;
    private CardModel _source;
    private Control _frame;
    private float _phase;
    private static readonly Color Iris = new("b077f4");
    private static readonly Color Gold = new("ffda88");

    internal static void RefreshSelection(NSimpleCardSelectScreen screen, IReadOnlyList<CardModel> selected)
    {
        try
        {
            if (!IsInstanceValid(screen) || screen.IsQueuedForDeletion() ||
                screen.GetNodeOrNull<Control>("%CardGrid") is not { } grid)
                return;
            foreach (var node in grid.FindChildren("*", "", true, false))
            {
                if (node is not NGridCardHolder holder || holder.CardNode?.Body is not { } body)
                    continue;
                var mark = body.GetNodeOrNull<DuelMaterialMark>(nameof(DuelMaterialMark));
                if (!selected.Any(c => ReferenceEquals(c, holder.CardModel)))
                {
                    mark?.Retire();
                    continue;
                }
                var frame = holder.CardNode.GetNodeOrNull<Control>("%Frame");
                if (frame is null)
                    continue;
                if (mark is null)
                {
                    mark = new DuelMaterialMark { Name = nameof(DuelMaterialMark), ZIndex = 1 };
                    body.AddChild(mark);
                }
                mark._screen = screen;
                mark._holder = holder;
                mark._source = holder.CardModel;
                mark._frame = frame;
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info("Fusion material selection art unavailable: " + ex.Message);
        }
    }

    private void Retire()
    {
        Hide();
        SetProcess(false);
        GetParent()?.RemoveChild(this);
        QueueFree();
    }

    public override void _ExitTree()
    {
        // Native selection grids pool their holders.
        if (!IsQueuedForDeletion())
            QueueFree();
    }

    public override void _Process(double delta)
    {
        if (!IsInstanceValid(_screen) || !IsInstanceValid(_holder) || !IsInstanceValid(_frame)
            || !ReferenceEquals(_holder.CardModel, _source) || !_screen.IsAncestorOf(_holder))
        {
            Retire();
            return;
        }
        var t = GetGlobalTransformWithCanvas();
        if (Mathf.IsZeroApprox(t.Determinant()))
            return;
        _phase = SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant
            ? 0 : (float)(Time.GetTicksMsec() % 1560) * (Mathf.Tau / 1560);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!IsInstanceValid(_frame) || _frame.Size.X <= 0 || _frame.Size.Y <= 0)
            return;
        var t = GetGlobalTransformWithCanvas();
        if (Mathf.IsZeroApprox(t.Determinant()))
            return;
        var tr = t.AffineInverse() * _frame.GetGlobalTransformWithCanvas();
        var size = _frame.Size;
        var a = .76f + .2f * Mathf.Cos(_phase);
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? .042f : .958f;
            var top = tr * (size * new Vector2(x, .24f));
            var bottom = tr * (size * new Vector2(x, .76f));
            var at = top.Lerp(bottom, .5f + .4f * Mathf.Sin(_phase));
            DrawLine(top, bottom, new Color(Iris, .38f * a), 13, true);
            DrawLine(top, bottom, new Color(Iris, a), 4, true);
            var w = Vector2.Right * 6;
            var h = Vector2.Up * 12;
            DrawColoredPolygon([at - w, at - h, at + w, at + h], new Color(Gold, a));
            DrawCircle(at, 3, Colors.White);
        }
    }
}
