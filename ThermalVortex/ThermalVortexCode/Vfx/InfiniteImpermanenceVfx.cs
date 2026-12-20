using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using ThermalVortex.ThermalVortexCode.Patches;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// The film follows the native intent. The impact belongs to the combat UI so
// the monster can advance its move and discard the power in the same frame.
internal sealed partial class InfiniteImpermanenceVfx : Node2D
{
    private const string Scene = MainFile.ResPath + "/vfx/infinite_impermanence/infinite_impermanence.tscn";
    private const string Audio = MainFile.ResPath + "/audio/vfx/infinite_impermanence_";
    private const float SealDuration = .10f;
    private const float BurstDuration = .30f;
    private static readonly NodePath Icon = new("%Intent");
    private InfiniteImpermanencePower _power;
    private Creature _target;
    private Control _ui;
    private Node2D _ink;
    private VfxAudioPlayback _sound;
    private bool _burst, _located;
    private float _time, _speed, _span;

    private static bool Live(Node node) =>
        IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    internal static void Seal(Creature target, InfiniteImpermanencePower power) =>
        ShowEffect(target, power, false);

    internal static void Break(InfiniteImpermanencePower power) =>
        ShowEffect(power.Owner, power, true);

    private static void ShowEffect(Creature target, InfiniteImpermanencePower power, bool burst) =>
        ThermalVortexCombatVfx.PlaySafe(nameof(InfiniteImpermanenceVfx), () =>
        {
            var ui = NCombatRoom.Instance?.Ui;
            var duration = DuelFieldSlot.DurationScale();
            if (duration <= 0 || target?.IsAlive != true || !Live(ui) || ui.Size.Y <= 0)
                return;

            // Match by power instance, including when several enemies are marked.
            var effect = ui.GetChildren().OfType<InfiniteImpermanenceVfx>()
                .FirstOrDefault(v => Live(v) && ReferenceEquals(v._power, power));
            if (effect is null)
            {
                var scene = ResourceLoader.Load<PackedScene>(Scene);
                if (scene is null)
                    return;
                var ink = scene.Instantiate<Node2D>();
                effect = new InfiniteImpermanenceVfx
                {
                    Name = "ImpermanenceSeal", ZIndex = 2, Visible = false,
                    _target = target, _power = power, _ui = ui, _ink = ink
                };
                effect.AddChild(ink);
                ui.AddChild(effect);
            }
            else if (!burst || effect._burst)
                return;

            try
            {
                effect._speed = 1f / (float)duration;
                effect._time = 0;
                effect.FollowIntent();
                effect._burst = burst;
                effect._ink.Call("seal", burst ? SealDuration : 0f, effect._span);
                if (burst)
                    effect._ink.Call("burst", 0f);
                effect._sound?.Dispose();
                effect._sound = VfxAudioPlayback.TryStart(effect,
                    Audio + (burst ? "break.ogg" : "seal.ogg"), effect._speed);
            }
            catch
            {
                effect.QueueFree();
                throw;
            }
        });

    private void FollowIntent()
    {
        var actor = _target.GetCreatureNode();
        if (!Live(actor))
            return;
        var canvas = _ui.GetGlobalTransformWithCanvas();
        var unit = _ui.Size.Y / 1080f;
        if (unit <= 0 || Mathf.IsZeroApprox(canvas.Determinant()))
            return;
        var local = canvas.AffineInverse();
        var container = actor.IntentContainer;
        var count = 0;
        var bounds = new Rect2();
        if (Live(container) && container.IsVisibleInTree() && container.Modulate.A > .05f)
        {
            for (var i = 0; i < container.GetChildCount(); ++i)
            {
                if (container.GetChild(i) is not NIntent intent || !Live(intent)
                    || !intent.IsVisibleInTree() || intent.Modulate.A <= .05f)
                    continue;
                var icon = intent.GetNodeOrNull<Sprite2D>(Icon);
                if (!Live(icon) || !icon.IsVisibleInTree() || icon.Texture is null || icon.Modulate.A <= .05f)
                    continue;
                var center = local * icon.GetGlobalTransformWithCanvas() * icon.GetRect().GetCenter();
                if (!center.IsFinite())
                    continue;
                bounds = count++ == 0 ? new Rect2(center, Vector2.Zero) : bounds.Expand(center);
            }
        }

        if (count > 0)
        {
            Position = bounds.GetCenter();
            _span = Mathf.Clamp(bounds.Size.X / unit, 0, 128);
        }
        else if (!_located)
        {
            // A hidden or not-yet-built intent has no readable sprite. Use the
            // monster's own anchor only until the first real icon is available.
            var anchor = actor.Visuals?.IntentPosition;
            if (!Live(anchor))
                return;
            Position = local * anchor.GetGlobalTransformWithCanvas().Origin;
        }
        else
            return;

        Scale = Vector2.One * unit;
        _located = true;
        Visible = true;
    }

    public override void _Process(double delta)
    {
        try
        {
            if (!Live(_ui) || DuelFieldSlot.DurationScale() <= 0
                || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false } combat
                || (!_burst && (!_target.IsAlive || _target.CombatState is null
                    || !ReferenceEquals(_target.GetPower<InfiniteImpermanencePower>(), _power))))
            {
                QueueFree();
                return;
            }
            if (combat.IsPaused)
                return;

            var previous = _time;
            _time += (float)delta * _speed;
            if (_burst)
            {
                if (_time >= BurstDuration)
                    QueueFree();
                else
                    _ink.Call("burst", _time);
                return;
            }

            // No animation or redraw while the power rests on a single icon.
            var oldSpan = _span;
            FollowIntent();
            if (previous < SealDuration || !Mathf.IsEqualApprox(oldSpan, _span))
                _ink.Call("seal", Mathf.Min(_time, SealDuration), _span);
        }
        catch (Exception ex)
        {
            QueueFree();
            MainFile.Logger.Info("Infinite Impermanence VFX stopped: " + ex.Message);
        }
    }

    public override void _ExitTree() => _sound?.Dispose();
}
