using Godot;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// In the same 72 x 100 face coordinates as DuelMonsterIdentity. The seam
// passes through the turquoise crystal in the centre of the Herz portrait.
internal static class HerzInk
{
    internal const float Duration = .48f;
    private static readonly Color Shadow = new("102c39");
    private static readonly Color Ice = new("37e8e1");
    private static readonly Color Light = new("edfffa");
    private static readonly Vector2[] Seam =
    [
        new(53, 5.4f), new(46, 26), new(37, 39),
        new(41, 42), new(29, 51), new(30, 55), new(18, 69)
    ];

    internal static void Pending(CanvasItem pen, float seconds)
    {
        var pulse = .5f + .5f * Mathf.Sin(seconds * (Mathf.Tau / 2.4f));
        for (int i = 1; i < Seam.Length - 2; i++)
        {
            var a = Seam[i];
            var b = Seam[i + 1];
            if (i == 1)
                a = a.Lerp(b, .43f);
            pen.DrawLine(a, b, new Color(Shadow, .76f), 2.3f, true);
            pen.DrawLine(a, b, new Color(Ice, .56f + .42f * pulse), 1.45f, true);
            pen.DrawLine(a, b, new Color(Light, .12f + .8f * pulse), .8f, true);
        }
    }

    // The real dragon is already in its slot. Fold the old portrait away
    // along the same seam, leaving the native HP strip and badges intact.
    internal static void Evolve(CanvasItem pen, Texture2D art, float seconds)
    {
        if (art is null || seconds >= Duration || art.GetWidth() <= 0)
            return;
        var open = Mathf.SmoothStep(.055f, .405f, seconds);
        var opacity = 1 - Mathf.SmoothStep(.18f, .405f, seconds);
        var rim = 1 - Mathf.SmoothStep(.20f, Duration, seconds);
        // KeepAspectCovered in a 61.2 x 73 portrait, inset by 5.4.
        var scale = art.GetHeight() / (73f * art.GetWidth());
        Vector2 UV(Vector2 point) => new(.5f + (point.X - 36) * scale, (point.Y - 5.4f) / 73);
        for (var side = -1; side <= 1; side += 2)
        {
            var edge = 36 + side * 30.6f;
            for (int i = 1; i < Seam.Length; i++)
            {
                var a = Seam[i-1];
                var b = Seam[i];
                var top = new Vector2(edge, a.Y);
                var bottom = new Vector2(edge, b.Y);
                var lipA = a.Lerp(top, open);
                var lipB = b.Lerp(bottom, open);
                if (opacity > .01f && open < .99f)
                    pen.DrawPolygon([top, lipA, lipB, bottom], [new Color(Colors.White, opacity)],
                        [UV(top), UV(a), UV(b), UV(bottom)], art);
                var strength = (i == 1 || i == Seam.Length - 1 ? .38f : 1) * rim;
                pen.DrawLine(lipA, lipB, new Color(Ice, .71f * strength), 3.4f, true);
                pen.DrawLine(lipA, lipB, new Color(Light, strength), 1.5f, true);
            }
        }
    }
}
