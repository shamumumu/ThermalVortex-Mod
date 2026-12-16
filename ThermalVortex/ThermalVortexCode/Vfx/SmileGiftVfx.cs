using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Extensions;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// The index is the ordering of the eight drawings in the original animation.
internal enum SmilePrize { Draw, Energy, Wink, Heal, Strength, Dexterity, Colorless, Dragon }

internal partial class SmileGiftVfx : Node2D
{
    private SmilePrize _prize;
    private CardModel _reward;
    private Texture2D _coin;
    private Vector2 _origin;
    private float _speed;
    private float _time;

    internal static void Play(CardModel source, SmilePrize prize, CardModel reward = null)
    {
        SmileGiftVfx effect = null;
        try
        {
            var mode = SaveManager.Instance?.PrefsSave?.FastMode;
            var ui = NCombatRoom.Instance?.Ui;
            if (mode == FastModeType.Instant || !Live(ui))
                return;
            var owner = source.Owner;
            var actor = NCombatRoom.Instance.GetCreatureNode(owner.Creature);
            if (!Live(actor) || ResourceLoader.Load<Texture2D>("vfx/smile_gift.png".ImagePath()) is not { } coin)
                return;

            var local = LocalContext.IsMe(owner);
            effect = new SmileGiftVfx
            {
                Name = "SmileGift", ZIndex = 31, _coin = coin, _prize = prize,
                _reward = local && prize is SmilePrize.Draw or SmilePrize.Colorless ? reward : null,
                _speed = mode == FastModeType.Fast ? 1.75f : 1f
            };
            ui.AddChild(effect);
            effect.Position = ui.GetGlobalTransformWithCanvas().AffineInverse()
                * (actor.GetCanvasTransform() * actor.VfxSpawnPosition) + Vector2.Up * 100;
            // Snapshot the played card once, before its exhaust animation returns it to the pool.
            if (local && FormlessHandVfx.Locate(effect, NCard.FindOnTable(source, null), source, 0.28f,
                out var origin, out _, out _))
                effect._origin = origin;
        }
        catch (Exception ex)
        {
            if (Live(effect))
                effect.QueueFree();
            MainFile.Logger.Info($"Smile gift VFX failed: {ex.Message}");
        }
    }

    private static bool Live(Node node) =>
        GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    public override void _Process(double delta)
    {
        _time += (float)delta * _speed;
        if (_time >= 0.97f)
            QueueFree();
        else
            QueueRedraw();
    }

    public override void _Draw()
    {
        try
        {
            var t = _time;
            float Phase(float start, float duration) => Mathf.SmoothStep(0, 1, (t - start) / duration);
            var open = Phase(0.29f, 0.14f);
            var size = Phase(0, 0.13f) * (1 - Phase(0.32f, 0.18f));
            for (var side = -1; side <= 1; side += 2)
            {
                var palm = new Vector2(side * (61 + open * 67), 8 + 10 * open);
                FormlessHandArt.Hand(this, palm, size * 0.85f, -0.18f * side, 1 - open, side > 0, side > 0);
            }

            var gather = Phase(0, 0.23f);
            var rise = _origin * (1 - gather) + Vector2.Up * (38 * Mathf.Sin(gather * Mathf.Pi));
            FormlessHandArt.Coin(this, _coin, rise, (32 + 24 * gather) * (1 - open),
                -0.12f, Mathf.Cos(Mathf.Tau * Phase(0.04f, 0.25f)), Mathf.Sin(Mathf.Pi * Phase(0.19f, 0.15f)));
            if (t < 0.32f)
                return;

            var burst = Phase(0.32f, 0.37f);
            var hue = SmilePrizeArt.Hue((int)_prize);
            for (var i = 0; i < 8; i++)
            {
                var ray = Vector2.Right.Rotated(i * Mathf.Tau / 8 + 0.24f);
                FormlessHandArt.Spark(this, ray * (42 + 65 * burst),
                    (i % 2 == 0 ? 13 : 8) * Mathf.Sin(Mathf.Pi * burst), hue);
            }

            var pop = Phase(0.32f, 0.16f);
            var fade = Phase(0.73f, 0.23f);
            var scale = (pop + 0.19f * Mathf.Sin(Mathf.Pi * pop)) * (1 - fade);
            if (scale < 0.01f)
                return;
            var center = Vector2.Up * (18 * fade);
            // Fly the emblem onto the actual draw/generation result, even after a re-fan.
            if (_reward is not null && NPlayerHand.Instance is { } hand && Live(hand)
                && FormlessHandVfx.Locate(this, hand.GetCard(_reward), _reward, 0.28f, out var target, out _, out _))
                center = target * Phase(0.56f, 0.35f);

            var angle = -0.22f * (1 - pop);
            SmilePrizeArt.Paint(this, (int)_prize, center, scale, angle);
            if (_prize == SmilePrize.Wink)
                FormlessHandArt.Coin(this, _coin, center, 56 * scale, -0.12f, 1,
                    Mathf.Sin(Mathf.Pi * Phase(0.53f, 0.22f)));
        }
        catch (Exception ex)
        {
            QueueFree();
            MainFile.Logger.Info($"Smile reveal drawing failed: {ex.Message}");
        }
    }
}
