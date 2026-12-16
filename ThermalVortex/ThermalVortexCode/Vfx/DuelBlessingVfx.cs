using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Relics;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// Snapshot the actual anchors before combat commands can remove their targets.
// No playback task is awaited and nothing here makes another target selection.
internal sealed partial class DuelBlessingVfx : Node2D
{
    private enum Blessing { TrueLight, EternalSoul, GoddessSkirt }
    private Blessing _kind;
    private Vector2 _start;
    private Vector2 _end;
    private float _time;
    private float _speed;
    private readonly Vector2[] _curve = new Vector2[22];
    private static readonly Color Amber = new("ffad42");
    private static readonly Color Gold = new("ffe480");
    private static readonly Color Ivory = new("ffffe7");
    private static readonly Color Blue = new("4187ff");
    private static readonly Color Ice = new("74ebff");

    private static bool Live(Node node) =>
        GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    internal static void Play(RelicModel relic, Creature target = null, XyzMonsterCard fusion = null) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(DuelBlessingVfx), () =>
        {
            var mode = SaveManager.Instance?.PrefsSave?.FastMode;
            var ui = NCombatRoom.Instance?.Ui;
            if (mode == FastModeType.Instant || !Live(ui) || !ui.IsVisibleInTree()
                || !LocalContext.IsMe(relic.Owner)
                || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false })
                return;

            DuelRelicVisuals.Pulse(relic);
            if (!DuelRelicVisuals.TryGetCenter(relic, out var start))
                return;
            var kind = relic switch
            {
                TrueLight => Blessing.TrueLight,
                EternalSoul => Blessing.EternalSoul,
                _ => Blessing.GoddessSkirt
            };
            Vector2 end;
            if (kind == Blessing.GoddessSkirt)
            {
                if (!TrySlot(ui, fusion, out end))
                    return;
            }
            else
            {
                var bounds = target?.GetCreatureNode()?.Hitbox;
                if (!Live(bounds) || bounds.Size.X <= 0 || bounds.Size.Y <= 0)
                    return;
                var anchor = kind == Blessing.TrueLight ? new Vector2(.5f, .48f) : new Vector2(.81f, .61f);
                end = bounds.GetGlobalTransformWithCanvas() * (bounds.Size * anchor);
            }
            var transform = ui.GetGlobalTransformWithCanvas();
            if (!start.IsFinite() || !end.IsFinite() || Mathf.IsZeroApprox(transform.Determinant()))
                return;
            var local = transform.AffineInverse();
            ui.AddChild(new DuelBlessingVfx
            {
                Name = $"DuelBlessing{kind}", ZAsRelative = false, ZIndex = -9,
                _kind = kind, _start = local * start, _end = local * end,
                _speed = mode == FastModeType.Fast ? 1.75f : 1f
            });
        });

    private static bool TrySlot(NCombatUi ui, XyzMonsterCard card, out Vector2 point)
    {
        point = default;
        if (card is null)
            return false;
        var cards = MonsterFieldService.GetDisplayMonsters(card.Owner);
        for (var i = 0; i < cards.Count; i++)
        {
            if (!ReferenceEquals(cards[i], card))
                continue;
            var slot = ui.GetNodeOrNull<Control>($"{MonsterFieldUi.NodeName}/Slots/Slot{i + 1}");
            if (!Live(slot) || !slot.IsVisibleInTree() || slot.Size.X <= 0 || slot.Size.Y <= 0)
                return false;
            // Sweep the top edge, leaving the card art and HP label readable.
            point = slot.GetGlobalTransformWithCanvas() * (slot.Size * new Vector2(.5f, .09f));
            return true;
        }
        return false;
    }

    public override void _Process(double delta)
    {
        if (CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } manager
            || !Live(GetParent()) || !IsVisibleInTree())
        {
            QueueFree();
            return;
        }
        if (manager.IsPaused)
            return;
        _time += (float)delta * _speed / DuelRelicAccent.PulseDuration;
        if (_time >= 1)
            QueueFree();
        else
            QueueRedraw();
    }

    public override void _Draw()
    {
        if (_time <= 0 && _kind != Blessing.TrueLight)
            return;
        switch (_kind)
        {
            case Blessing.TrueLight: Beam(); break;
            case Blessing.EternalSoul: Soul(); break;
            case Blessing.GoddessSkirt: Veil(); break;
        }
    }

    private float Ramp(float begin, float end) =>
        Mathf.SmoothStep(0, 1, Mathf.Clamp((_time - begin) / (end - begin), 0, 1));

    private static Color Fade(Color color, float strength) => new(color, Mathf.Clamp(strength, 0, 1));

    private void Star(Vector2 point, float radius, Color tint, float alpha, float tilt = 0)
    {
        if (alpha <= .01f || radius <= .1f)
            return;
        DrawCircle(point, radius * .48f, Fade(tint, .10f * alpha));
        DrawCircle(point, radius * .27f, Fade(tint, .24f * alpha));
        for (var j = 0; j < 4; j++)
        {
            var ray = Vector2.Right.Rotated(tilt + j * Mathf.Pi / 2);
            var side = ray.Orthogonal() * radius * .095f;
            DrawColoredPolygon(new Vector2[] { point - side, point + ray * radius, point + side },
                Fade(j % 2 == 0 ? tint : Ivory, alpha));
        }
        DrawCircle(point, radius * .15f, Fade(Ivory, alpha));
    }

    private void Beam()
    {
        // The native damage impact already plays immediately. The shaft meets
        // that impact at once, then retracts from its source into the sparks.
        var fade = 1 - Ramp(.12f, .78f);
        var axis = (_end - _start).Normalized();
        var side = axis.Orthogonal();
        var tail = _start.Lerp(_end, Ramp(.08f, .69f));
        if (fade > .01f)
        {
            DrawLine(tail, _end, Fade(Amber, .09f * fade), 23, true);
            DrawLine(tail, _end, Fade(Amber, .30f * fade), 11, true);
            DrawLine(tail, _end, Fade(Gold, .86f * fade), 5, true);
            DrawLine(tail, _end, Fade(Ivory, fade), 2.3f, true);
            DrawLine(tail + side * 10, _end, Fade(Gold, .66f * fade), 1.2f, true);
            DrawLine(tail - side * 6, _end, Fade(Ivory, .58f * fade), 1.2f, true);
        }
        var pulse = 1 - Ramp(.12f, 1);
        Star(_end, 49 * pulse, Gold, pulse, -.35f);
        for (var i = 0; i < 9; i++)
        {
            var direction = Vector2.Right.Rotated(i * 2.4f);
            var p = _end + direction * (9 + (39 + i % 3 * 12) * Ramp(0, 1));
            DrawLine(p - direction * (12 * pulse), p, Fade(i % 2 == 0 ? Gold : Ivory, pulse), 2, true);
        }
    }

    private void Soul()
    {
        var head = Ramp(0, .42f);
        var tail = Ramp(.13f, .72f);
        var arc = (_start + _end) * .5f + new Vector2(-72, 73);
        var power = 1 - Ramp(.33f, .69f);
        if (power > .01f)
        {
            for (var i = 0; i < _curve.Length; i++)
            {
                var u = Mathf.Lerp(tail, head, i / (float)(_curve.Length - 1));
                _curve[i] = _start.Lerp(arc, u).Lerp(arc.Lerp(_end, u), u);
            }
            DrawPolyline(_curve, Fade(Blue, .19f * power), 20, true);
            DrawPolyline(_curve, Fade(Blue, .63f * power), 8, true);
            DrawPolyline(_curve, Fade(Ice, power), 2, true);
            Star(_curve[^1], 22, Ice, power, -.48f);
        }

        var flare = Ramp(.18f, .43f) * (1 - Ramp(.58f, 1));
        if (flare <= .01f)
            return;
        // A bowed ward with three curling tongues of pale fire.
        var shield = new Vector2[] { new(0,-45), new(34,-29), new(28,10), new(17,28), new(0,43),
            new(-17,28), new(-28,10), new(-34,-29), new(0,-45) };
        for (var i = 0; i < shield.Length; i++)
            shield[i] = _end + shield[i] * (.72f + Ramp(.25f, .63f) * .34f);
        DrawColoredPolygon(shield.AsSpan(0, 8), Fade(Blue, .29f * flare), default, null);
        DrawPolyline(shield, Fade(Blue, .4f * flare), 8, true);
        DrawPolyline(shield, Fade(Ice, flare), 2.3f, true);
        for (var i = -1; i <= 1; i++)
        {
            var p = _end + new Vector2(i * 15, 7 + Math.Abs(i) * 5 - _time * 12);
            var bend = Mathf.Sin(14 * _time + i) * 6;
            var tip = p + new Vector2(bend, i == 0 ? -45 : -32);
            DrawColoredPolygon(new Vector2[] { p + new Vector2(-8,0), p + new Vector2(-6,-12),
                tip, p + new Vector2(8,-8), p + new Vector2(6,4), p + new Vector2(-2,9) }, Fade(Ice, .72f * flare));
            DrawCircle(p, 5, Fade(Ivory, flare));
        }
        Star(shield[4], 19, Ice, flare);
    }

    private void Veil()
    {
        var head = Ramp(0, .53f);
        var tail = Ramp(.23f, .90f);
        var side = (_end - _start).Normalized().Orthogonal();
        var shine = 1 - Ramp(.52f, .90f);
        for (var strand = -1; strand <= 1 && shine > .01f; strand++)
        {
            for (var i = 0; i < _curve.Length; i++)
            {
                var u = Mathf.Lerp(tail, head, i / (float)(_curve.Length - 1));
                var wave = Mathf.Sin(Mathf.Tau * u - 5 * _time + strand * .7f);
                _curve[i] = _start.Lerp(_end, u) + side * (Mathf.Sin(Mathf.Pi * u) * (wave * 16 + strand * 12));
            }
            DrawPolyline(_curve, Fade(Gold, .14f * shine), 12, true);
            DrawPolyline(_curve, Fade(strand == 0 ? Ivory : Gold, .91f * shine), strand == 0 ? 3 : 1.4f, true);
        }
        var fold = Ramp(.32f, .54f) * (1 - Ramp(.6f, 1));
        Star(_end, 18 * fold, Gold, fold, .22f);
        for (var i = -1; i <= 1; i += 2)
            Star(_end + new Vector2(i * 32 * Ramp(.43f, .9f), 5), 9 * fold, Ivory, fold);
    }
}
