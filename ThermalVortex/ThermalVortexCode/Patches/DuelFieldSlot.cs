using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Patches;

/// <summary>Fixed stage furniture and a movable, non-interactive monster face.</summary>
internal sealed class DuelFieldSlot
{
    private const string Root = MainFile.ResPath + "/images/vfx/duel_field/";
    private static readonly Dictionary<string, Texture2D> Textures = [];
    private readonly PanelContainer _slot;
    private readonly Control _face;
    private readonly Vector2 _size;
    private readonly Sprite2D _shield;
    private DuelMonsterIdentity _identity;
    private Node2D _stage;
    private Tween _move;
    private Tween _portraitTween;
    private Vector2 _rest;
    private CardModel _occupant;

    internal bool HasSocket { get; }

    internal DuelFieldSlot(PanelContainer slot, Control face, int index, Vector2 size)
    {
        _slot = slot;
        _face = face;
        _size = size;
        // Sprite2D children do not participate in container sizing or input.
        var socket = AddSprite(slot, "DuelSocket", $"socket_{index % 3}", size);
        HasSocket = socket is not null;
        if (HasSocket)
            slot.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        // Keep all faces above adjoining sockets while they exchange positions.
        face.ZIndex = 1;
        slot.AddChild(face);
        _shield = AddSprite(face, "PriorityGuard", "guard", size);
        if (_shield is not null)
        {
            _shield.ZIndex = 2;
            _shield.Visible = false;
        }
    }

    internal void RefreshIdentity(CardModel card, Player viewer, TextureRect portrait)
    {
        try
        {
            if (!ReferenceEquals(_occupant, card))
            {
                ResetPortrait(portrait);
                _occupant = card;
            }
            if (_identity is null && card is not null)
            {
                // Follow the monster face, not the stationary socket or stage.
                _identity = new DuelMonsterIdentity
                {
                    Name = nameof(DuelMonsterIdentity),
                    Scale = _size / new Vector2(72, 100),
                    ZIndex = 1
                };
                _face.AddChild(_identity);
            }
            _identity?.Bind(card, viewer, portrait);
        }
        catch (Exception error)
        {
            _identity?.Clear(portrait);
            MainFile.Logger.Info("Monster face details unavailable: " + error.Message);
        }
    }

    private void ResetPortrait(TextureRect icon)
    {
        if (_portraitTween is null)
            return;
        if (GodotObject.IsInstanceValid(_portraitTween))
            _portraitTween.Kill();
        _portraitTween = null;
        icon.Position = _rest;
        icon.SelfModulate = Colors.White;
    }

    // Animate only the painting. Keep the number, health bar and clickable
    // surface stationary, including when several hits reuse the same socket.
    internal void AnimatePortrait(TextureRect icon, bool hit)
    {
        ResetPortrait(icon);
        var speed = DurationScale();
        if (speed <= 0 || _occupant is null)
            return;
        _rest = icon.Position;
        _portraitTween = icon.CreateTween();
        _portraitTween.TweenMethod(Callable.From<float>(t =>
        {
            var left = 1 - Mathf.SmoothStep(0, 1, t);
            if (hit)
                icon.Position = _rest + Vector2.Right * (Mathf.Sin(18.7f * t) * (1 - t) * _size.X * .05f);
            else
            {
                icon.Position = _rest + Vector2.Up * (7 * left * _size.Y / 100);
                icon.SelfModulate = new Color(Colors.White, 1 - .8f * left);
            }
        }), 0f, 1f, speed * (hit ? .22d : .32d));
    }

    internal void Refresh(bool priority, bool center, bool wrapped)
    {
        if (_shield is not null)
            _shield.Visible = priority;
        if (center == (_stage is not null))
            return;
        if (!center)
        {
            _stage.Visible = false;
            _stage.QueueFree();
            _stage = null;
            return;
        }

        _stage = new Node2D { Name = "RadiantStage", ZIndex = 2 };
        _slot.AddChild(_stage);
        var arch = AddSprite(_stage, "Proscenium", "radiant_stage", _size);
        if (wrapped && arch is not null)
        {
            // Only one gap is available above a wrapped row.
            arch.Scale *= new Vector2(1f, .68f);
            arch.Position = new Vector2(arch.Position.X, -12f * _size.Y / 100f);
        }
        var lamp = AddSprite(_stage, "Spotlight", "spotlight", _size, 6, 6);
        if (lamp is not null && DurationScale() > 0)
            lamp.CreateTween().SetLoops().TweenProperty(lamp, "frame", 35, 4.54d).From(0);
    }

    internal void MoveFrom(Vector2 delta)
    {
        if (_move is not null && GodotObject.IsInstanceValid(_move))
            _move.Kill();
        _face.Position = Vector2.Zero;
        _move = null;
        if (delta.IsZeroApprox())
            return;
        var duration = DurationScale() * .45d;
        if (duration <= 0)
            return;
        var arc = Math.Sign(delta.X) * _size.Y * .14f;
        _face.Position = delta;
        _move = _face.CreateTween();
        _move.TweenMethod(Callable.From<float>(t =>
        {
            var eased = t*t*(3f-2f*t);
            _face.Position = delta * (1f-eased) + Vector2.Down * (arc * Mathf.Sin(eased*Mathf.Pi));
        }), 0f, 1f, duration);
    }

    internal static void Enter(Control parent, Rect2 rect) =>
        Burst(parent, rect, "DuelEntry", "enter", 4, .53d);

    internal static void Hit(Control parent, Vector2 size) =>
        Burst(parent, new Rect2(Vector2.Zero, size), "DuelImpact", "impact", 4, .62d);

    internal static void Replay(Control parent, Rect2 rect) =>
        Burst(parent, rect, "RadiantStageReplay", "replay", 5, .85d);

    private static void Burst(Control parent, Rect2 rect, string name, string file, int columns, double duration)
    {
        duration *= DurationScale();
        if (duration <= 0)
            return;
        var sprite = AddSprite(parent, name, file, rect.Size, columns, 4);
        if (sprite is null)
            return;
        sprite.Position += rect.Position;
        sprite.ZIndex = 2;
        var tween = sprite.CreateTween();
        tween.TweenProperty(sprite, "frame", columns * 4 - 1, duration);
        tween.Finished += () => sprite.QueueFree();
    }

    private static Sprite2D AddSprite(Node parent, string name, string file, Vector2 size,
        int columns = 1, int rows = 1)
    {
        var texture = GetTexture(file);
        if (texture is null)
            return null;
        // The demo's 72 × 100 frame has 14 px left and 32 px top overscan.
        var scale = size / new Vector2(72f,100f);
        var sprite = new Sprite2D
        {
            Name = name, Centered = false, Texture = texture, Hframes = columns, Vframes = rows,
            Position = new Vector2(-14f,-32f) * scale,
            Scale = scale / (columns > 1 ? 2f : 3f),
            TextureFilter = CanvasItem.TextureFilterEnum.Linear
        };
        parent.AddChild(sprite);
        return sprite;
    }

    private static Texture2D GetTexture(string file)
    {
        if (Textures.TryGetValue(file, out var cached))
            return cached;
        var path = Root + file + ".png";
        Texture2D texture = null;
        try
        {
            if (ResourceLoader.Exists(path))
                texture = ResourceLoader.Load<Texture2D>(path);
            if (texture is null && Godot.FileAccess.FileExists(path))
            {
                using var image = new Image();
                if (image.LoadPngFromBuffer(Godot.FileAccess.GetFileAsBytes(path)) == Error.Ok)
                    texture = ImageTexture.CreateFromImage(image);
            }
        }
        catch (Exception error)
        {
            MainFile.Logger.Info($"Duel field art unavailable: {file} {error.Message}");
        }
        Textures[file] = texture;
        return texture;
    }

    internal static double DurationScale() => SaveManager.Instance?.PrefsSave?.FastMode switch
    {
        FastModeType.Instant => 0d,
        FastModeType.Fast => .5d,
        _ => 1d
    };
}
