using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Cards;
using ThermalVortex.ThermalVortexCode.Patches;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// The five transparent plates share the same silhouette and boot origin. Never
// infer hand contents from a deck preview, the field, or another player's cards.
internal partial class SealedGuardianVfx : Node2D
{
    private const string Folder = MainFile.ResPath + "/images/vfx/duel_seal/";
    private const string LayerName = "SealedGuardian";
    private sealed class Plate(Type kind, string file, Vector2 spark)
    {
        internal readonly Type Kind = kind;
        internal readonly string File = file;
        internal readonly Vector2 Spark = spark;
        internal Texture2D Texture;
        internal CardModel Source;
        internal float Alpha;
        internal float Age = 2;
        internal bool Selected;
    }

    private readonly Plate[] _plates =
    [
        new(typeof(ExodiaRightArm), "exodia_right_arm", new(107, 871)),
        new(typeof(ExodiaLeftArm), "exodia_left_arm", new(962, 662)),
        new(typeof(ExodiaTorso), "exodia_torso", new(795, 303)),
        new(typeof(ExodiaRightLeg), "exodia_right_leg", new(361, 1010)),
        new(typeof(ExodiaLeftLeg), "exodia_left_leg", new(831, 1061))
    ];

    private Player _owner;
    private YugiNativeActionController _actor;
    private CardPile _hand;
    private bool _dirty;
    private int _count;
    private float _seconds;
    private float _presence = 1;
    private bool _instant;
    private CardModel _hovered;
    private Plate _focus;

    internal static void Attach(Sprite2D sprite, Player owner)
    {
        var actor = sprite.GetNodeOrNull<YugiNativeActionController>("YugiNativeActions");
        if (actor == null || sprite.HasNode(LayerName))
            return;
        sprite.AddChild(new SealedGuardianVfx
        {
            Name = LayerName, _owner = owner, _actor = actor, ShowBehindParent = true,
            TextureFilter = TextureFilterEnum.Linear
        });
    }

    private void OnHandChange(CardModel _) => _dirty = true;

    private void Bind(CardPile hand)
    {
        if (ReferenceEquals(hand, _hand))
            return;
        if (_hand != null)
        {
            _hand.CardAdded -= OnHandChange;
            _hand.CardRemoved -= OnHandChange;
        }
        _hand = hand;
        if (_hand != null)
        {
            _hand.CardAdded += OnHandChange;
            _hand.CardRemoved += OnHandChange;
        }
        _count = 0;
        _dirty = true;
        _hovered = null;
        _focus = null;
        foreach (var plate in _plates)
        {
            plate.Source = null;
            plate.Alpha = 0;
            plate.Age = 2;
        }
    }

    private void Refresh()
    {
        _dirty = false;
        _count = 0;
        foreach (var plate in _plates)
        {
            CardModel source = null;
            foreach (var card in _hand.Cards)
                if (MillenniumSeries.IsCardType(card, plate.Kind))
                {
                    source = card;
                    break;
                }
            if (source != null)
            {
                _count++;
                if (plate.Source == null)
                {
                    plate.Age = 0;
                    plate.Texture ??= LoadPlate(plate.File);
                }
            }
            plate.Source = source;
        }
    }

    private static Texture2D LoadPlate(string file)
    {
        var path = Folder + file + ".png";
        if (ResourceLoader.Exists(path) && ResourceLoader.Load<Texture2D>(path) is { } texture)
            return texture;
        using var image = new Image();
        if (Godot.FileAccess.FileExists(path) &&
            image.LoadPngFromBuffer(Godot.FileAccess.GetFileAsBytes(path)) == Error.Ok)
            return ImageTexture.CreateFromImage(image);
        throw new InvalidOperationException("Missing seal plate " + file);
    }

    public override void _Process(double delta)
    {
        try
        {
            if (!_actor.TryGetSealAnchor(out var foot, out var unit, out var casting) ||
                CombatManager.Instance.IsOverOrEnding || !LocalContext.IsMe(_owner) ||
                ExodiaTorso.IsVictoryResolving(_owner) || _owner.PlayerCombatState?.Hand is not { } hand)
            {
                Visible = false;
                Bind(null);
                return;
            }
            Bind(hand);
            if (_dirty)
                Refresh();
            if (_count == 0 && !Visible)
                return;

            Position = foot;
            Scale = unit;
            var mode = SaveManager.Instance?.PrefsSave?.FastMode;
            _instant = mode == FastModeType.Instant;
            float dt = Math.Min((float)delta, .12f);
            if (!_instant)
                _seconds += dt;
            var step = _instant ? 2f : dt * (mode == FastModeType.Fast ? 1.75f : 1f);
            _presence = Mathf.MoveToward(_presence, casting ? .4f : 1f, step * 3);
            var hovered = _count > 0 ? SealedHandAdornmentPatch.GetHoveredPiece() : null;
            if (!ReferenceEquals(hovered, _hovered))
            {
                _hovered = hovered;
                _focus = hovered == null ? null : Array.Find(_plates,
                    p => MillenniumSeries.IsCardType(hovered, p.Kind));
            }
            bool lit = false;
            foreach (var plate in _plates)
            {
                plate.Age += step;
                plate.Selected = plate == _focus;
                float target = plate.Source == null ? 0f : _focus == null
                    ? .49f + .055f * _count : plate.Selected ? .96f : .31f;
                plate.Alpha = Mathf.MoveToward(plate.Alpha, target, step * (target > 0 ? 2.3f : 1.84f));
                lit |= plate.Alpha > 0;
            }
            Visible = lit;
            if (lit)
                QueueRedraw();
        }
        catch (Exception ex)
        {
            Visible = false;
            Bind(null);
            SetProcess(false);
            MainFile.Logger.Info("Sealed guardian unavailable: " + ex.Message);
        }
    }

    public override void _ExitTree() => Bind(null);

    public override void _Draw()
    {
        if (!Visible)
            return;
        var origin = new Vector2(-321, -583 + 3 * MathF.Sin(_seconds * 1.42f));
        var bounds = new Rect2(origin, new Vector2(609, 609));
        foreach (var p in _plates)
        {
            if (p.Alpha <= 0 || p.Texture == null)
                continue;
            var alpha = p.Alpha * _presence;
            float pulse = p.Source == null || p.Age > .86f ? 0 :
                Mathf.SmoothStep(.1f, .32f, p.Age) * (1 - Mathf.SmoothStep(.4f, .86f, p.Age));
            float light = 1.07f + pulse * .69f + (p.Selected ? .32f : 0);
            DrawTextureRect(p.Texture, bounds, false, new Color(light, light, light, alpha));
            var cuff = origin + p.Spark * (609f / 1254f);
            if (p == _plates[2])
                foreach (var eye in Eyes)
                {
                    var center = origin + eye * (609f / 1254f);
                    for (int j = 4; j > 0; --j)
                        DrawCircle(center, j * 3.6f, new Color(.45f, 1, 1, alpha * .14f / j));
                    DrawLine(center - Vector2.Right * 5, center + Vector2.Right * 4,
                        new Color(.69f, 1, 1, alpha), 2, true);
                }
            if (_instant)
                continue;
            if (pulse > 0 || p.Selected)
                Star(cuff, 9 + pulse * 15, alpha);
            if (p.Source != null && p.Age < .38f)
                DrawThread(p, cuff);
            for (var j = 0; j < 8; j++)
            {
                float q = (_seconds * (.24f + .032f * j) + .618f * j) % 1;
                var pos = cuff + new Vector2(38 * MathF.Sin(14 * j + _seconds * .6f), 9 - q * (35 + j * 6));
                float a = alpha * MathF.Sin(q * Mathf.Pi);
                if (j == 2)
                    Star(pos, 5, a);
                else
                    DrawLine(pos, pos + new Vector2(1, 2.6f), new Color(1, .8f, .52f, a), 1.5f, true);
            }
        }
    }

    private static readonly Vector2[] Eyes = [new(756, 288), new(810, 295)];

    private void DrawThread(Plate p, Vector2 cuff)
    {
        if (NPlayerHand.Instance?.GetCard(p.Source)?.Body is not { } body ||
            !IsInstanceValid(body) || !body.IsVisibleInTree())
            return;
        var start = GetGlobalTransformWithCanvas().AffineInverse() * body.GetGlobalTransformWithCanvas().Origin;
        var mid = cuff + new Vector2(235, -92);
        Vector2 Point(float u) => start.Lerp(mid, u).Lerp(mid.Lerp(cuff, u), u);
        float head = Mathf.SmoothStep(0, .32f, p.Age);
        float fade = 1 - Mathf.SmoothStep(.24f, .38f, p.Age);
        var pos = Point(head);
        Star(pos, 10, fade);
        for (int i = 1; i <= 18; ++i)
        {
            var next = Point(Math.Max(0, head - i * .018f));
            DrawLine(pos, next, new Color(1, .80f, .43f, fade * (1 - i / 18f)), 1.6f, true);
            pos = next;
        }
    }

    private void Star(Vector2 pos, float size, float opacity)
    {
        var tint = new Color(1, .9f, .66f, opacity);
        DrawLine(pos - Vector2.Up * size, pos + Vector2.Up * size, tint, 1.5f, true);
        DrawLine(pos - Vector2.Right * size * .76f, pos + Vector2.Right * size * .76f, tint, 1.4f, true);
        DrawCircle(pos, size * .21f, tint);
    }
}
