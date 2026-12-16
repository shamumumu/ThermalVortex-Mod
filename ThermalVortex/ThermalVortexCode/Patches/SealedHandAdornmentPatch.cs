using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using ThermalVortex.ThermalVortexCode.CardInspection;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(NCombatUi), nameof(NCombatUi.Activate))]
internal static class SealedHandAdornmentPatch
{
    internal const string LayerName = "ThermalVortexSealedHand";

    private static void Postfix(NCombatUi __instance)
    {
        try
        {
            if (__instance.GetNodeOrNull<SealedHandLayer>(LayerName) is null)
                __instance.AddChild(new SealedHandLayer { Name = LayerName });
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info($"Could not attach sealed hand ornament: {ex.Message}");
        }
    }

    internal static bool Live(Node node) =>
        GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion() && node.IsInsideTree();

    // A display clone in an inspection panel can have the same model ID. Only
    // actual hand holders and the exact entity in their owner's hand qualify.
    internal static CardModel LivePiece(NHandCardHolder holder)
    {
        if (!Live(holder) || !holder.IsVisibleInTree())
            return null;
        var card = holder.CardModel;
        if (card?.Pile?.Type != PileType.Hand || card.Owner?.PlayerCombatState is not { } combat
            || !ReferenceEquals(combat.Hand, card.Pile)
            || !Live(holder.CardNode) || holder.CardNode.Visibility != ModelVisibility.Visible
            || !ReferenceEquals(holder.CardNode.Model, card))
            return null;
        return MillenniumSeries.IsSealedPiece(card) ? card : null;
    }

    internal static CardModel GetHoveredPiece()
    {
        if (CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false, IsPaused: false })
            return null;
        var room = NCombatRoom.Instance;
        var hand = Live(room) && Live(room.Ui) ? room.Ui.Hand : null;
        if (!Live(hand) || hand.IsInCardSelection || CardInspectionService.IsBusy
            || CardInspectionHoverTips.IsDraggingOrTargeting())
            return null;
        var holder = CardInspectionRegistry.Ancestor<NHandCardHolder>(hand.GetViewport().GuiGetHoveredControl())
            ?? hand.FocusedHolder;
        return holder is not null && hand.ActiveHolders.Contains(holder) ? LivePiece(holder) : null;
    }
}

[HarmonyPatch(typeof(NCombatUi), nameof(NCombatUi.Deactivate))]
internal static class SealedHandAdornmentCleanupPatch
{
    private static void Prefix(NCombatUi __instance)
    {
        var layer = __instance.GetNodeOrNull<SealedHandLayer>(SealedHandAdornmentPatch.LayerName);
        if (layer is null)
            return;
        __instance.RemoveChild(layer);
        layer.QueueFree();
    }
}

// Native hand cards move between holders and can be pooled without their
// children being freed. Track only the decorations belonging to this combat.
internal sealed partial class SealedHandLayer : Node
{
    private readonly List<SealedPieceChain> _chains = [];

    public override void _Process(double delta)
    {
        try
        {
            foreach (var chain in _chains)
                chain.InHand = false;
            var hand = (GetParent() as NCombatUi)?.Hand;
            if (SealedHandAdornmentPatch.Live(hand) &&
                CombatManager.Instance is { IsInProgress: true, IsOverOrEnding: false })
            {
                foreach (var holder in hand.ActiveHolders)
                {
                    var card = SealedHandAdornmentPatch.LivePiece(holder);
                    if (card is null)
                        continue;
                    var frame = holder.CardNode.GetNodeOrNull<Control>("%Frame");
                    if (!SealedHandAdornmentPatch.Live(frame) || frame.Size.X <= 0 || frame.Size.Y <= 0)
                        continue;

                    SealedPieceChain current = null;
                    foreach (var chain in _chains)
                        if (SealedHandAdornmentPatch.Live(chain) && chain.GetParent() == frame)
                        {
                            current = chain;
                            break;
                        }
                    if (current is null)
                    {
                        // Node2D has no GUI hitbox. Keep the original frame's
                        // canvas order, clipping, scale, hover and tint.
                        current = new SealedPieceChain { Name = "SealedPieceChain" };
                        frame.AddChild(current);
                        _chains.Add(current);
                    }
                    current.InHand = true;
                    current.Sync(frame.Size, card.ShouldRetainThisTurn);
                }
            }
            RemoveChains(onlyStale: true);
        }
        catch (Exception ex)
        {
            SetProcess(false);
            RemoveChains(onlyStale: false);
            MainFile.Logger.Info($"Sealed hand ornament unavailable: {ex.Message}");
        }
    }

    public override void _ExitTree() => RemoveChains(onlyStale: false);

    private void RemoveChains(bool onlyStale)
    {
        for (var i = _chains.Count - 1; i >= 0; i--)
        {
            var chain = _chains[i];
            if (onlyStale && chain.InHand)
                continue;
            _chains.RemoveAt(i);
            if (!GodotObject.IsInstanceValid(chain) || chain.IsQueuedForDeletion())
                continue;
            chain.Hide();
            chain.QueueFree();
        }
    }
}

internal sealed partial class SealedPieceChain : Node2D
{
    private static readonly Color Ink = new("2a1121");
    private static readonly Color Bronze = new("ad5b1e");
    private static readonly Color Gold = new("ffbd47");
    private static readonly Color Light = new("fff3b2");
    private static readonly Vector2[] OpenLink = Link(3.7f);
    private static readonly Vector2[] TurnedLink = Link(1.6f);
    private static readonly Vector2[] Plate = [new(-17, -10), new(0, -14), new(17, -10),
        new(15, 7), new(0, 19), new(-15, 7), new(-17, -10)];
    private static readonly Vector2[] Enamel = [new(-13, -7), new(0, -10), new(13, -7),
        new(11, 5), new(0, 14), new(-11, 5), new(-13, -7)];

    private bool _retained;
    internal bool InHand { get; set; }

    internal void Sync(Vector2 size, bool retained)
    {
        if (!Visible)
            Show();
        // Frame is 300 x 422 in the 340 x 450 card artwork, offset (20,15).
        var scale = size / new Vector2(300, 422);
        if (Scale != scale)
            Scale = scale;
        if (_retained == retained)
            return;
        _retained = retained;
        QueueRedraw();
    }

    public override void _ExitTree() => Hide();

    private static Vector2[] Link(float radius)
    {
        var points = new Vector2[17];
        for (var i = 0; i < 16; i++)
        {
            var angle = Mathf.Tau * i / 16f;
            points[i] = new Vector2(7f * Mathf.Cos(angle), radius * Mathf.Sin(angle));
        }
        points[^1] = points[0];
        return points;
    }

    public override void _Draw()
    {
        // Alternating broad and edge-on links follow the tangent of the sag.
        for (var i = -12; i <= 12; i++)
        {
            var t = i / 12f;
            var pos = new Vector2(150 + 10 * i, 78 - 20 * t * t);
            DrawSetTransform(pos, Mathf.Atan(-t / 3f), Vector2.One);
            var wide = i % 2 == 0;
            var link = wide ? OpenLink : TurnedLink;
            DrawPolyline(link, Ink, 5.7f, true);
            DrawPolyline(link, Bronze, 3.6f, true);
            DrawPolyline(link.AsSpan(7, 10), Gold, 2.8f, true);
            DrawPolyline(link.AsSpan(10, 4), Light, 1.3f, true);
            if (i is -12 or 12)
            {
                DrawCircle(Vector2.Zero, 6, Ink);
                DrawCircle(Vector2.Zero, 4.8f, Gold);
                DrawCircle(new Vector2(0, 1), 2.2f, Bronze);
                DrawLine(new Vector2(-2, -3), new Vector2(1, -3), Light, 1.5f, true);
            }
        }

        // Identity gives the chain. Only the native retain result closes it.
        if (!_retained)
            return;
        DrawSetTransform(new Vector2(150, 82), 0, Vector2.One);
        var hinge = new Vector2(0, -11);
        DrawArc(hinge, 9, Mathf.Pi, Mathf.Tau, 20, Ink, 8, true);
        DrawArc(hinge, 9, Mathf.Pi, Mathf.Tau, 20, Gold, 4.8f, true);
        DrawArc(hinge, 10, Mathf.Pi * 1.07f, Mathf.Pi * 1.55f, 10, Light, 1.8f, true);
        DrawColoredPolygon(Plate.AsSpan(0, 6), Gold, default, null);
        DrawPolyline(Plate, Ink, 2.4f, true);
        DrawPolyline(Plate.AsSpan(3, 3), Bronze, 2.8f, true);
        DrawColoredPolygon(Enamel.AsSpan(0, 6), new Color("431939"), default, null);
        DrawPolyline(Enamel, Light, 1.4f, true);
        DrawCircle(new Vector2(0, -2), 4.1f, Light);
        DrawColoredPolygon(new Vector2[] { new(-1.7f, 0), new(1.7f, 0), new(4, 7), new(-4, 7) }, Gold);
        DrawLine(new Vector2(-15, -16), new Vector2(-15, -5), Light, 1.7f, true);
        DrawLine(new Vector2(-20, -11), new Vector2(-8, -11), Light, 1.7f, true);
    }
}
