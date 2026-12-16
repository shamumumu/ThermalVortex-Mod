using Godot;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// Local brush shapes from the smile demo. Only the articulated fingers change per frame.
internal static class FormlessHandArt
{
    private static readonly Color Ink = new("160f22");
    private static readonly Color Rim = new("7fdadc");
    private static readonly Color Finger = new("633372");
    private static readonly Color Thumb = new("773f86");
    private static readonly Color CoinEdge = new("94420e");
    private static readonly Color Eyelid = new("e99d28");
    private static readonly Color Wink = new("381912");

    private readonly struct Stroke
    {
        private readonly Color _color;
        private readonly Vector2[] _points;

        public Stroke(string color, params int[] xy)
        {
            _color = new Color(color);
            _points = new Vector2[xy.Length / 2];
            for (var i = 0; i < _points.Length; i++)
                _points[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
        }

        public void Paint(Node2D canvas) => canvas.DrawColoredPolygon(_points, _color);
    }

    private static readonly Stroke[] Sleeve =
    [
        new("251129", -296,-56, -205,-76, -176,-69, -192,-64, -151,-68, -86,-60, -50,-42,
            -42,-19, -107,-27, -144,-17, -132,-23, -176,-19, -212,-29, -185,-26, -213,-42, -236,-47, -218,-47),
        new("502855", -223,-56, -157,-61, -96,-53, -53,-41, -59,-27, -115,-38, -143,-32, -134,-40, -186,-38, -174,-47),
        new("9e64bb", -232,-64, -176,-72, -121,-65, -152,-64),
        new("361738", -142,-22, -115,-27, -159,-9, -206,-11, -165,-14),
        new("5e306c", -113,-48, -66,-65, -25,-59, 3,-43, -4,-17, -29,-6, -49,-13, -86,-20, -132,-18, -105,-33, -141,-32),
        new("704081", -105,-48, -62,-62, -19,-55, 3,-41, -38,-45, -58,-51, -83,-39, -76,-47),
        new("7fdadc", -83,-55, -67,-65, -30,-60, -62,-61)
    ];

    private static readonly Stroke[] Palm =
    [
        new("6d3578", -70,-45, -43,-52, -24,-40, -6,-25, -14,-12, -35,-14,
            -50,-20, -65,-18, -91,-27, -77,-27, -97,-33),
        new("9652a3", -40,-49, -21,-52, -36,-46, -22,-37, -30,-34, -55,-44),
        new("301534", -54,-18, -30,-11, -21,-6, -47,-11, -74,-21)
    ];

    internal static void Hand(Node2D canvas, Vector2 contact, float scale, float angle,
        float grip, bool fromRight, bool palmUp = false)
    {
        if (scale < 0.015f)
            return;

        grip = Mathf.Clamp(grip, 0f, 1f);
        var size = new Vector2(fromRight ? -scale : scale, palmUp ? -scale : scale);
        // Keep the fingertip span centered on the card's top edge as the knuckles close.
        var pivot = new Vector2(34.5f - 4.5f * grip, 3f);
        canvas.DrawSetTransform(contact - (pivot * size).Rotated(angle), angle, size);
        foreach (var stroke in Sleeve)
            stroke.Paint(canvas);

        for (var i = 3; i >= 0; i--)
        {
            var root = new Vector2(-38 + 11 * i, -32 - 6 * i);
            var first = new Vector2(-14 + 15 * i, -27 - 3 * i - 14 * grip);
            var second = new Vector2(8 + 17 * i - 5 * grip, -9 - 3 * i - 7 * grip);
            var tip = new Vector2(23 + 19 * i - 20 * grip, 6 - 2 * i + (i == 0 ? 1 : 11) * grip);
            Digit(canvas, root, first, second, tip, 10.3f - i * 0.87f, Finger.Lightened(0.03f * i));
        }
        Digit(canvas, new(-49, -22), new(-39, 2), new(-28, 7),
            new(-11 + 11 * grip, 6 + 11 * grip), 11.3f, Thumb);

        foreach (var stroke in Palm)
            stroke.Paint(canvas);
        canvas.DrawSetTransform(Vector2.Zero);
    }

    private static void Digit(Node2D canvas, Vector2 root, Vector2 a, Vector2 b, Vector2 tip,
        float width, Color tone)
    {
        // Bisect adjacent bone normals so the tapered outline stays continuous at both joints.
        var n0 = root.DirectionTo(a).Orthogonal();
        var middle = a.DirectionTo(b).Orthogonal();
        var n1 = (n0 + middle).Normalized() * width;
        var n2 = (middle + b.DirectionTo(tip).Orthogonal()).Normalized() * width;
        n0 *= width;
        ReadOnlySpan<Vector2> contour = stackalloc Vector2[]
        {
            root - n0, a - n1 * 0.8f, b - n2 * 0.58f, tip,
            b + n2 * 0.56f, a + n1 * 0.78f, root + n0, root - n0
        };
        canvas.DrawColoredPolygon(contour[..7], tone, default, null);
        canvas.DrawPolyline(contour, Ink, 2f, true);
        ReadOnlySpan<Vector2> light = stackalloc Vector2[]
        {
            contour[6], contour[5], contour[4], tip, b + n2 * 0.21f, a + n1 * 0.24f
        };
        canvas.DrawColoredPolygon(light, tone.Lightened(0.21f), default, null);
        canvas.DrawPolyline(light[1..4], Rim, 1.2f, true);
    }

    internal static void Coin(Node2D canvas, Texture2D texture, Vector2 center, float radius,
        float angle, float turn, float wink)
    {
        if (radius < 0.5f || texture is null)
            return;

        // The opaque disc in smile_gift.png has a radius of 95.5 and center (126, 127).
        var face = Mathf.Clamp(Mathf.Abs(turn), 0f, 1f);
        var size = radius / 95.5f;
        canvas.DrawSetTransform(center, angle, new Vector2(Mathf.Max(0.058f, face) * size, size));
        var origin = new Vector2(-126, -127);
        var depth = 9.5f * (1f - face) / Mathf.Max(0.09f, face);
        canvas.DrawTexture(texture, origin + new Vector2(depth, 3f), CoinEdge);
        canvas.DrawTexture(texture, origin);
        if (wink > 0.02f)
        {
            canvas.DrawCircle(new Vector2(21, 0), 12f, Eyelid);
            ReadOnlySpan<Vector2> eye = stackalloc Vector2[] { new(13, 3), new(20, -3 * wink), new(30, 2) };
            canvas.DrawPolyline(eye, Wink, 5f, true);
        }
        canvas.DrawSetTransform(Vector2.Zero);
    }

    internal static void Spark(Node2D canvas, Vector2 center, float radius, Color color)
    {
        if (radius < 0.5f)
            return;

        var x = radius * 0.76f;
        var y = radius * 1.14f;
        var w = x * 0.15f;
        var h = y * 0.15f;
        ReadOnlySpan<Vector2> points = stackalloc Vector2[]
        {
            center + new Vector2(x, 0), center + new Vector2(w, h),
            center + new Vector2(0, y), center + new Vector2(-w, h),
            center + new Vector2(-x, 0), center + new Vector2(-w, -h),
            center + new Vector2(0, -y), center + new Vector2(w, -h)
        };
        canvas.DrawColoredPolygon(points, color, default, null);
    }
}
