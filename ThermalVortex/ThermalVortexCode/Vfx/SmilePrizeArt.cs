using Godot;

namespace ThermalVortex.ThermalVortexCode.Vfx;

internal static class SmilePrizeArt
{
    private const string Light = "fff4c6";
    private static readonly Color Ink = new("24172d");
    private static readonly Color Buckle = new("ffc442");
    private static readonly Color[] Hues =
    [
        new("65e4db"), new("ffb434"), new("ffca56"), new("ff6683"),
        new("ff754a"), new("a6e87d"), new("ece6ff"), new("89f4ff")
    ];

    // Close the stroke once. The fill excludes the repeated vertex.
    private readonly struct Shape
    {
        private readonly Vector2[] _points;
        private readonly Color _fill;
        private readonly float _edge;

        public Shape(string fill, float edge, params int[] xy)
        {
            _fill = new Color(fill);
            _edge = edge;
            _points = new Vector2[xy.Length / 2 + 1];
            for (var i = 0; i < xy.Length / 2; i++)
                _points[i] = new Vector2(xy[2 * i], xy[2 * i + 1]);
            _points[^1] = _points[0];
        }

        public void Paint(Node2D canvas)
        {
            canvas.DrawColoredPolygon(_points.AsSpan(0, _points.Length - 1), _fill, default, null);
            if (_edge > 0)
                canvas.DrawPolyline(_points, Ink, _edge, true);
        }
    }

    private static Shape[] Card(bool white)
    {
        var rim = white ? "fbf5ed" : "9af6db";
        var face = white ? "aaa2c7" : "278e9a";
        var shade = white ? "5b487d" : "194056";
        return
        [
            new(shade, 6, -31,-62, 48,-43, 51,-38, 25,65, -54,46, -57,40),
            new(rim, 4, -29,-64, 51,-44, 25,58, -55,38),
            new(face, 3, -24,-53, 41,-37, 19,46, -45,30),
            new(shade, 0, -44,29, -23,-49, -13,-26, 18,2, 30,2, 19,46),
            new(Light, 0, -29,-64, 18,-52, -24,-53, -55,38),
            white
                ? new("ffffff", 3, 5,-39, 9,-11, 30,-5, 9,1, -9,29, -13,3, -32,-8, -11,-14)
                : new(Light, 3.5f, -28,-7, 2,-36, 22,4, 4,-4, -4,25, -19,21, -12,-8),
            white
                ? new(Light, 0, 3,-20, 4,-6, 15,-4, 2,-1, -6,11, -6,-2, -15,-7, -4,-8)
                : new(rim, 0, -19,21, -12,-8, -28,-7, 2,-36, -8,-13, -5,-13, -13,21)
        ];
    }

    private static readonly Shape[] Energy =
    [
        new("e66826", 7, -1,-58, 49,-66, 15,-15, 52,-18, -39,68, -15,11, -53,18),
        new("ffbd33", 0, -2,-57, 45,-65, 2,-7, 44,-14, -36,63, -12,1, -50,12),
        new(Light, 0, -2,-57, 45,-65, 4,-49, -31,-1, -50,12),
        new("fff098", 0, -12,1, 24,-7, -35,62, 5,3),
        new("b84124", 0, -50,12, -29,4, -12,1, -16,11, -52,17)
    ];

    private static readonly Shape[] Laugh =
    [
        new("ffd35a", 3, 62,-28, 84,-58, 94,-47),
        new(Light, 3, 73,-12, 108,-21, 107,-8),
        new("ffa43e", 3, 70,7, 96,13, 89,23)
    ];

    private static readonly Shape[] Heart =
    [
        new("b02c51", 7, 0,-29, 17,-46, 39,-50, 55,-39, 62,-22, 58,0, 43,21, 1,57, -44,22,
            -59,2, -63,-18, -57,-37, -43,-47, -23,-47),
        new("f25267", 0, 0,-26, 17,-44, 39,-47, 53,-37, 55,-22, 43,-1, 21,23, 5,35, -23,24,
            -46,8, -59,-15, -54,-35, -43,-43, -24,-44),
        new("ffc9ae", 0, -49,-25, -40,-38, -25,-39, -16,-32, -36,-26, -49,-11),
        new(Light, 0, -8,-24, 8,-24, 8,-9, 23,-9, 23,6, 8,6, 8,22, -8,22, -8,6,
            -23,6, -23,-9, -8,-9)
    ];

    private static readonly Shape[] Fist =
    [
        new("ae3c39", 6, -26,60, -27,30, -51,8, -58,-28, -46,-47, -26,-48, -20,-55, 0,-59, 12,-51,
            27,-55, 39,-45, 52,-43, 59,-34, 56,-8, 46,14, 32,29, 34,55),
        new("ec6542", 0, -23,44, -24,27, -45,8, -38,-14, 37,-19, 37,6, 19,25, 16,46),
        new("ffb659", 0, -23,27, -32,18, -15,8, 10,9, -8,18),
        new("ff9042", 4, -29,-46, -19,-55, 0,-57, 11,-50, 12,-17, 1,-7, -14,-6, -22,-14),
        new("f97a3b", 4, 11,-49, 26,-53, 37,-44, 37,-16, 28,-7, 14,-8, 10,-15),
        new("ee643a", 4, 37,-43, 51,-41, 57,-33, 54,-12, 44,-5, 35,-10),
        new("ff8a3e", 4, -54,-29, -46,-45, -29,-46, -22,-16, -39,-3, -51,-6),
        new("ffac54", 5, -53,-17, -39,-29, -8,-28, 7,-16, 3,-4, -20,-4, -13,9, -33,22, -47,8),
        new(Light, 0, -42,-24, -10,-25, -1,-17, -37,-16, -48,-9),
        new(Light, 0, -22,-49, -2,-53, 6,-46, -18,-39),
        new("ffda81", 0, 15,-46, 26,-49, 33,-42, 17,-37),
        new("722e3c", 5, -28,38, 34,31, 37,55, -29,62),
        new("e06842", 0, -25,41, 27,35, -19,49)
    ];

    private static readonly Shape[] Boot =
    [
        new("397454", 6, -36,-54, 25,-47, 8,-1, 23,12, 46,13, 61,28, 63,44, 10,50, -17,41,
            -22,48, -53,44, -51,22, -39,4),
        new("82be52", 0, -31,-47, 18,-41, 2,-5, 14,13, 44,17, 55,27, 11,34, -18,21, -28,2),
        new("c1e879", 5, -43,-59, 34,-51, 21,-28, -36,-35),
        new(Light, 0, -37,-55, 26,-48, -34,-46),
        new("ccf47c", 0, 5,27, 23,16, 45,18, 52,26),
        new("263646", 4, -51,29, -20,28, 8,37, 61,31, 64,44, 10,51, -17,41, -22,49, -53,45),
        new(Light, 4, -14,-12, -65,-33, -53,-11, -66,-14, -52,1, -61,2, -46,15, -20,11),
        new("e7bd56", 0, -46,-12, -20,-5, -20,4, -42,4, -24,0)
    ];

    private static readonly Shape[] Wings =
    [
        new("3985aa", 5, 8,-2, 28,-29, 65,-42, 94,-65, 86,-32, 71,-17, 84,-20, 69,2, 49,13,
            63,11, 50,26, 18,33),
        new("8de7f3", 0, 12,-2, 29,-26, 67,-40, 90,-58, 75,-29, 45,-11, 69,-17, 47,0, 29,7,
            49,6, 31,18, 16,20),
        new("ffffff", 0, 12,-2, 29,-26, 67,-40, 89,-56, 66,-32, 35,-18)
    ];

    private static readonly Shape[] Star =
    [
        new("e6fffa", 5, 0,-56, 13,-9, 41,2, 13,14, 0,60, -13,14, -41,2, -13,-9),
        new("65c8ea", 0, 0,-27, 7,-2, 21,2, 7,7, 0,34, -7,7, -21,2, -7,-2)
    ];

    private static readonly Shape[][] Icons = [Card(false), Energy, Laugh, Heart, Fist, Boot, Card(true), Wings];

    internal static Color Hue(int prize) => (uint)prize < Hues.Length ? Hues[prize] : Colors.White;

    internal static void Paint(Node2D canvas, int prize, Vector2 center, float scale, float angle)
    {
        if ((uint)prize >= Icons.Length || scale < 0.005f)
            return;

        var shapes = Icons[prize];
        if (prize is 2 or 7)
        {
            canvas.DrawSetTransform(center, angle, new Vector2(-scale, scale));
            foreach (var shape in shapes)
                shape.Paint(canvas);
        }

        canvas.DrawSetTransform(center, angle, Vector2.One * scale);
        foreach (var shape in shapes)
            shape.Paint(canvas);

        if (prize == 5)
        {
            canvas.DrawCircle(new Vector2(-15, 2), 13, Ink);
            canvas.DrawCircle(new Vector2(-15, 2), 9, Buckle);
        }
        else if (prize == 7)
        {
            foreach (var shape in Star)
                shape.Paint(canvas);
        }
        canvas.DrawSetTransform(Vector2.Zero);
    }
}
