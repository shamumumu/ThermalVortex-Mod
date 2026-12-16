using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Powers;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(NCombatUi), nameof(NCombatUi.Activate))]
internal static class DuelPileActivationPatch
{
    private static void Postfix(NCombatUi __instance, CombatState __0) =>
        DuelPileVisuals.Attach(__instance, __0);
}

[HarmonyPatch(typeof(NCombatUi), nameof(NCombatUi.Deactivate))]
internal static class DuelPileDeactivationPatch
{
    private static void Prefix(NCombatUi __instance) => DuelPileVisuals.Detach(__instance);
}

// A single non-interactive canvas in the combat UI. No changes to pile buttons,
// native counters, power icons or their tweens. All positions use canvas transforms.
internal sealed partial class DuelPileVisuals : Node2D
{
    private const string NodeName = "DuelPileVisuals";
    private static readonly System.Reflection.FieldInfo PileIcon =
        AccessTools.Field(typeof(NCombatCardPile), "_icon");
    private readonly List<NPower> _seals = [];
    private readonly GradientTexture2D _glow = new()
    {
        Width = 96, Height = 96, Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(.5f,.5f), FillTo = new Vector2(1f,.5f),
        Gradient = new Gradient
        {
            Colors = [Colors.White, new Color(1,1,1,.32f), new Color(1,1,1,0)],
            Offsets = [0f,.44f,1f]
        }
    };
    private NCombatUi _ui;
    private Player _player;
    private CardPile _exhaust;
    private Control _extra;
    private float _time, _check, _search;
    private float _beacon = -1, _pull = -1, _worldStart;
    private WorldFaces _world;
    private bool _instant;
    private bool _hasBeacon, _hasWorld, _hasCosmos;
    private int _future;

    internal static void Attach(NCombatUi ui, CombatState state)
    {
        try
        {
            Detach(ui);
            if (state is null || LocalContext.GetMe(state) is not { } player)
                return;
            ui.AddChild(new DuelPileVisuals { Name = NodeName, _ui = ui, _player = player, ZIndex = -1 });
        }
        catch (Exception e) { MainFile.Logger.Info("Pile art attach: " + e.Message); }
    }

    internal static void Detach(NCombatUi ui)
    {
        if (ui?.GetNodeOrNull<DuelPileVisuals>(NodeName) is not { } node)
            return;
        ui.RemoveChild(node);
        node.QueueFree();
    }

    internal static void Signal(Player owner, PowerModel source)
    {
        try
        {
            var node = NCombatRoom.Instance?.Ui?.GetNodeOrNull<DuelPileVisuals>(NodeName);
            if (node is null || !ReferenceEquals(node._player, owner) || node._instant)
                return;
            if (source is CyberBeaconPower) node._beacon = node._time;
        }
        catch (Exception e) { MainFile.Logger.Info("Pile art signal: " + e.Message); }
    }

    // An exhaust hook can remove, revive or change the chosen cards. Keep only
    // their paintings, with no animation until the actual outcome is known.
    internal readonly record struct WorldFaces(Texture2D Victim, Texture2D Devourer);

    internal static WorldFaces CaptureWorld(Player owner, CardModel victim, CardModel devourer = null)
    {
        try
        {
            var node = NCombatRoom.Instance?.Ui?.GetNodeOrNull<DuelPileVisuals>(NodeName);
            if (node is null || !ReferenceEquals(node._player, owner)
                || SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant)
                return default;
            var prey = victim?.Portrait;
            var receiver = devourer?.Portrait;
            // Missing art must never make an absorption look like a lone exhaust.
            if (prey is not null && (devourer is null || receiver is not null))
                return new WorldFaces(prey, receiver);
        }
        catch (Exception e) { MainFile.Logger.Info("World portrait capture: " + e.Message); }
        return default;
    }

    internal static void WorldResult(Player owner, WorldFaces faces)
    {
        if (faces.Victim is null) return;
        try
        {
            var node = NCombatRoom.Instance?.Ui?.GetNodeOrNull<DuelPileVisuals>(NodeName);
            if (node is null || !ReferenceEquals(node._player, owner)
                || SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant)
                return;
            node._world = faces;
            node._worldStart = node._time;
            node._check = 0;
        }
        catch (Exception e) { MainFile.Logger.Info("World result: " + e.Message); }
    }

    private void OnExhausted(CardModel card)
    {
        if (!_instant && _hasCosmos)
            _pull = _time;
    }

    public override void _ExitTree()
    {
        if (_exhaust is not null)
            _exhaust.CardAdded -= OnExhausted;
        _exhaust = null;
        _world = default;
        _extra = null;
        _seals.Clear();
    }

    private static bool Live(Node n) =>
        GodotObject.IsInstanceValid(n) && n.IsInsideTree() && !n.IsQueuedForDeletion();

    public override void _Process(double delta)
    {
        try
        {
            _check -= (float)delta;
            _search -= (float)delta;
            if (_check > 0) return;
            _check = .10f;
            var room = NCombatRoom.Instance;
            var state = _player.PlayerCombatState;
            var owner = _player.Creature;
            if (state is null || owner?.IsAlive != true || !Live(room)
                || !ReferenceEquals(room.Ui, _ui)
                || CombatManager.Instance is not { IsInProgress: true, IsOverOrEnding: false, IsPaused: false }
                || !ReferenceEquals(ActiveScreenContext.Instance?.GetCurrentScreen(), room))
            {
                _beacon = _pull = -1;
                _world = default;
                Hide();
                return;
            }
            if (!ReferenceEquals(_exhaust, state.ExhaustPile))
            {
                if (_exhaust is not null) _exhaust.CardAdded -= OnExhausted;
                _exhaust = state.ExhaustPile;
                _exhaust.CardAdded += OnExhausted;
            }
            _hasBeacon = owner.HasPower<CyberBeaconPower>();
            _hasWorld = owner.HasPower<DarkCyberWorldPower>();
            if (!_hasWorld) _world = default;
            _hasCosmos = owner.HasPower<MacroCosmosPower>();
            _future = owner.GetPower<FutureFusionPower>()?.PendingSummons ?? 0;
            // Every sealed card is a separate instance, even for two copies
            // with identical names. Never query the single-power accessor.
            var sealCount = owner.Powers.Count(power => power is GoldSarcophagusReturnPower);
            var hasSeals = sealCount != 0;
            if (!hasSeals) _seals.Clear();
            if (!_hasBeacon && !_hasWorld && !_hasCosmos && !hasSeals && _future == 0)
            {
                Hide();
                return;
            }

            if (_search <= 0)
            {
                _search = .24f;
                if (_future > 0 && !Live(_extra))
                    _extra = NRun.Instance?.GlobalUi?.TopBar?.FindChild(
                        ExtraDeckTopBarUi.ButtonNodeName, true, false)?.GetNodeOrNull<Control>("Control/Icon");
                if (hasSeals && (_seals.Count != sealCount || _seals.Any(icon => !Live(icon)
                    || !owner.Powers.Contains(icon.Model))) && room.GetCreatureNode(owner) is { } actor)
                {
                    _seals.Clear();
                    foreach (var child in actor.FindChildren("*", "", true, false))
                        if (child is NPower { Model: GoldSarcophagusReturnPower } icon
                            && owner.Powers.Contains(icon.Model))
                            _seals.Add(icon);
                }
            }
            var mode = SaveManager.Instance?.PrefsSave?.FastMode;
            _instant = mode == FastModeType.Instant;
            if (!_instant)
            {
                _check = 0;
                _time += (float)delta * (mode == FastModeType.Fast ? 1.75f : 1f);
            }
            if (_instant || _time - _worldStart >=
                    (_world.Devourer is null ? WorldInk.ExhaustDuration : WorldInk.DevourDuration))
                _world = default;
            Show();
            QueueRedraw();
        }
        catch (Exception e)
        {
            MainFile.Logger.Info("Pile art disabled: " + e.Message);
            _world = default;
            Hide();
            SetProcess(false);
        }
    }

    private bool Anchor(Control button, out Vector2 center)
    {
        center = default;
        if (!Live(button) || !button.IsVisibleInTree()) return false;
        var icon = button is NCombatCardPile && PileIcon?.GetValue(button) is Control picture && Live(picture)
            && picture.Size.X > 0 && picture.Size.Y > 0 ? picture : button;
        if (!icon.IsVisibleInTree()) return false;
        var point = icon.GetGlobalTransformWithCanvas() * (icon.Size * .5f);
        if (!point.IsFinite() || !GetViewportRect().HasPoint(point)) return false;
        center = GetGlobalTransformWithCanvas().AffineInverse() * point;
        return center.IsFinite();
    }

    public override void _Draw()
    {
        if (!Live(_ui) || !Visible) return;
        try
        {
            if (_hasBeacon && Anchor(_ui.DrawPile, out var draw)) Beacon(draw);
            if (_hasWorld && Anchor(_ui.DiscardPile, out var discard))
                WorldInk.Draw(this, _glow, _world.Victim, _world.Devourer, discard, _time - _worldStart);
            if (_hasCosmos && Anchor(_ui.ExhaustPile, out var exhaust)) Galaxy(exhaust);
            if (_future > 0 && Anchor(_extra, out var extra)) Fusion(extra);
            foreach (var icon in _seals)
            {
                if (Anchor(icon, out var origin)
                    && icon.Model is GoldSarcophagusReturnPower { TurnsRemaining: > 0 } seal
                    && ReferenceEquals(seal.SealedCard?.Pile, _exhaust))
                    Casket(origin, seal);
            }
        }
        catch (Exception e)
        {
            MainFile.Logger.Info("Pile art drawing disabled: " + e.Message);
            Hide();
            SetProcess(false);
        }
    }

    private static readonly Color Ice = new("94f9ff"), Blue = new("309bf9"),
        Dark = new("161526"), Amber = new("ffb658"), Cherry = new("d34359"),
        Violet = new("9866ff"), Gold = new("f0c479"), White = new("fff2d9");
    private static Color Fade(Color c,float a) => new(c.R,c.G,c.B,Mathf.Clamp(a,0,1));
    private float Pulse(float stamp) => _instant ? 0 : Mathf.Max(0,1-(_time-stamp)/.56f);
    private void Halo(Vector2 p, float radius, Color color) =>
        DrawTextureRect(_glow,new Rect2(p-Vector2.One*radius,Vector2.One*radius*2),false,color);
    private void Spark(Vector2 p, float r, Color color)
    {
        DrawLine(p-Vector2.Right*r,p+Vector2.Right*r,color,1.2f,true);
        DrawLine(p-Vector2.Down*r*1.4f,p+Vector2.Down*r*1.4f,color,1.2f,true);
        DrawCircle(p,1.25f,color);
    }
    private void Beacon(Vector2 center)
    {
        var p = center + new Vector2(-3,-37);
        var pulse = Pulse(_beacon);
        Halo(p,30+19*pulse,Fade(Blue,.62f+pulse));
        for (var i=0; i<3; ++i)
        {
            var phase = (_time*.48f+i/3f)%1;
            var radius = 8+phase*34;
            DrawArc(p,radius,-2.46f,-.68f,22,Fade(Blue,.35f*(1-phase)),5,true);
            DrawArc(p,radius,-2.46f,-.68f,22,Fade(Ice,.89f*(1-phase)+pulse*.45f),1.7f,true);
        }
        ReadOnlySpan<Vector2> tower = [p+new Vector2(-6,2),p+new Vector2(0,-13),p+new Vector2(6,2)];
        DrawColoredPolygon(tower,Blue,default,null);
        Spark(p+Vector2.Up*6,4+4*pulse,Ice);
    }
    private void Galaxy(Vector2 center)
    {
        var pulse=Pulse(_pull);
        var p=center+Vector2.Up*4;
        Halo(p,63,new Color("250d57ed"));
        Halo(p,49,Fade(Violet,.43f+pulse*.42f));
        for (var i=0;i<3;i++)
        {
            var angle = _time*.46f+i*Mathf.Tau/3;
            DrawArc(p,41+i*3,angle,angle+1.45f,23,Fade(Violet,.68f),1.4f,true);
            Spark(p+Vector2.FromAngle(angle)*(41+i*3),2.5f,Ice);
        }
        for (var i=0;i<26;i++)
        {
            var t=(_time*.36f+i*.618f+pulse*.18f)%1;
            var pos=p+Vector2.FromAngle(i*1.74f+t*1.4f)*(57-34*t);
            DrawCircle(pos,i%4==0?1.6f:.96f,Fade(i%2==0?Ice:White,Mathf.Sin(Mathf.Pi*t)));
        }
    }
    private void Fusion(Vector2 center)
    {
        var p=center+Vector2.Down*(51+Mathf.Sin(_time*1.6f)*2.5f);
        Halo(p,31,new Color("6a49dfb8"));
        for(var i=0;i<2;i++)
        {
            var angle=_time*1.2f+i*Mathf.Pi;
            var color=i==0?Amber:Violet;
            DrawArc(p,15,angle,angle+2.34f,20,Dark,5,true);
            DrawArc(p,15,angle,angle+2.34f,20,color,2.6f,true);
            DrawCircle(p+Vector2.FromAngle(angle)*15,2.7f,color);
            DrawArc(p,8,-angle,-angle+2.2f,16,Fade(color,.9f),2,true);
        }
        Spark(p,4,White);
        var spacing=Mathf.Min(5f,32f/_future);
        for (var i=0;i<_future;i++)
            DrawCircle(p+new Vector2((i-(_future-1)*.5f)*spacing,20),1.65f,Gold);
    }
    private void Casket(Vector2 center, GoldSarcophagusReturnPower power)
    {
        var p=center+Vector2.Down*29;
        Halo(p,21,Fade(Amber,.29f+.11f*Mathf.Sin(_time*2)));
        ReadOnlySpan<Vector2> lid = [p+new Vector2(-15,-6),p+new Vector2(-11,-11),
            p+new Vector2(11,-11),p+new Vector2(15,-6)];
        DrawColoredPolygon(lid,Gold,default,null);
        DrawPolyline(lid,White,1.3f,true);
        DrawRect(new Rect2(p-new Vector2(15,7),new Vector2(30,17)),new Color("281b20"));
        DrawRect(new Rect2(p-new Vector2(13,6),new Vector2(26,14)),Gold,false,2);
        if (power.SealedCard.Portrait is { } art)
            DrawTextureRect(art,new Rect2(p-new Vector2(10,5),new Vector2(20,12)),false);
        for(var side=-1;side<=1;side+=2)
            DrawLine(p+new Vector2(side*9,-8),p+new Vector2(side*9,8),Amber,2);
        DrawCircle(p+Vector2.Up*7,3,Dark);
        DrawCircle(p+Vector2.Up*7,2,Cherry);
        for(var i=0;i<Math.Min(2,power.TurnsRemaining);i++)
            DrawCircle(p+new Vector2(i*6-(power.TurnsRemaining-1)*3,8),2,White);
    }
}
