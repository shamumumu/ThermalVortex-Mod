using Godot;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// Local combat UI units. The paintings open to the left of the discard pile,
// below End Turn. Only the small resting jaws sit above the original icon.
internal static class WorldInk
{
    internal const float DevourDuration = 1.20f;
    internal const float ExhaustDuration = .74f;
    private static readonly Color Dark = new("161526");
    private static readonly Color Steel = new("665b76");
    private static readonly Color Rim = new("b4a8bb");
    private static readonly Color Cherry = new("d34359");
    private static readonly Color Amber = new("ffb658");
    private static readonly Color Hot = new("fff2d9");

    internal static void Draw(CanvasItem pen, Texture2D light, Texture2D victim,
        Texture2D devourer, Vector2 discard, float age)
    {
        var mouth = discard + Vector2.Up * 38;
        var single = devourer is null;
        var playing = victim is not null && age >= 0 && age < (single ? ExhaustDuration : DevourDuration);
        var close = playing && !single
            ? Mathf.SmoothStep(.49f, .60f, age) * (1 - Mathf.SmoothStep(.61f, .79f, age))
            : 0;
        Jaws(pen, light, mouth, close);
        if (!playing)
            return;

        var open = Mathf.SmoothStep(0, .17f, age);
        if (open < .01f)
            return;
        if (single)
        {
            // A lone card burns away on the spot. No bite, winner or gold flash.
            var ash = Mathf.SmoothStep(.31f, ExhaustDuration, age);
            var here = mouth.Lerp(discard + new Vector2(-103, -30), open);
            Face(pen, victim, here, open * (1 - .65f * ash), open * (1 - ash), false);
            if (ash > .01f && ash < .99f)
            {
                var fade = Mathf.Sin(ash * Mathf.Pi);
                for (int i = 0; i < 9; i++)
                {
                    var p = here + new Vector2((i - 4) * (5 + 4 * ash), 11 - (26 + i % 4 * 8) * ash);
                    var u = new Vector2(3, 1) * fade;
                    var v = new Vector2(-2, 6 + i % 3) * fade;
                    pen.DrawColoredPolygon([p - u, p - v, p + u, p + v * .4f],
                        new Color(i % 2 == 0 ? Rim : Steel, fade));
                }
            }
            return;
        }

        var pull = Mathf.SmoothStep(.36f, .62f, age);
        var back = Mathf.SmoothStep(.96f, DevourDuration, age);
        var lift = open * (1 - back);
        var winner = mouth.Lerp(discard + new Vector2(-92 - 35 * pull, -30), lift);
        var scale = lift * (1 + .14f * pull + .085f * close);
        var victimAt = mouth.Lerp(discard + new Vector2(-205, -30), open);
        var edge = winner + Vector2.Left * (34 * scale);

        if (pull < .99f)
        {
            var prey = victimAt.Lerp(edge + Vector2.Right * 6, pull);
            Face(pen, victim, prey, open * .93f * (1 - pull), open * (1 - pull * .45f), false);
        }
        if (lift < .01f)
            return;

        Halo(pen, light, winner, 48 * scale, Cherry, lift * (.42f + .35f * close));
        Face(pen, devourer, winner, scale, lift, true);

        // The hinge belongs to the receiver. The victim disappears between
        // its teeth, and the same painting remains visible as it travels back.
        for (int side = -1; side <= 1; side += 2)
        {
            Vector2 Tooth(float x, float y) =>
                edge + new Vector2(x, side * y) * scale;
            var y = 16 - 15 * close;
            var x = -14 - 6 * close;
            pen.DrawColoredPolygon([Tooth(13, 26), Tooth(5, 31), Tooth(-6, 30),
                Tooth(x - 2, y + 6), Tooth(x, y), Tooth(-6, y + 5), Tooth(-4, y + 1),
                Tooth(1, 20)], new Color(Dark, lift));
            pen.DrawColoredPolygon([Tooth(8, 28), Tooth(-5, 28), Tooth(x, y + 6),
                Tooth(-4, y + 8)], new Color(Steel, lift));
            pen.DrawLine(Tooth(5, 30), Tooth(-6, 29), new Color(Rim, lift), 1.4f, true);
            pen.DrawLine(Tooth(-6, 29), Tooth(x - 1, y + 6), new Color(Rim, lift), 1.3f, true);
            pen.DrawLine(Tooth(x, y), Tooth(-5, y + 6), new Color(Cherry, lift), 2, true);
            pen.DrawLine(Tooth(-5, y + 6), Tooth(-4, y + 1), new Color(Amber, lift), 1.2f, true);
        }
        if (close > .01f)
        {
            var p = edge + Vector2.Left * 17;
            Halo(pen, light, p, 28, Amber, close * .95f);
            var u = new Vector2(25, -7) * close;
            var v = new Vector2(1, 4) * close;
            pen.DrawColoredPolygon([p - u, p - v, p + u, p + v], new Color(Hot, close));
            pen.DrawLine(p - v * 3, p + v * 3, new Color(Hot, close), 1.7f, true);
        }
    }

    private static void Face(CanvasItem pen, Texture2D art, Vector2 center,
        float scale, float alpha, bool winner)
    {
        if (scale < .02f || alpha < .02f)
            return;
        Vector2 P(float x, float y) => center + new Vector2(x, y) * scale;
        pen.DrawColoredPolygon([P(-38,-21), P(-31,-29), P(31,-29), P(38,-21),
            P(38,21), P(31,29), P(-31,29), P(-38,21)], new Color(Dark, alpha));
        var crop = Math.Min(.5f, .66f * art.GetHeight() / Math.Max(1, art.GetWidth()));
        pen.DrawPolygon([P(-33,-25), P(33,-25), P(33,25), P(-33,25)], [new Color(Colors.White, alpha)],
            [new(.5f - crop, 0), new(.5f + crop, 0), new(.5f + crop, 1), new(.5f - crop, 1)], art);
        var accent = new Color(winner ? Amber : Rim, alpha);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            var s = sign;
            pen.DrawLine(P(-30, s * 27), P(30, s * 27), accent, 1.4f * scale, true);
            pen.DrawLine(P(s * 35, -20), P(s * 35, 20), accent, 1.3f * scale, true);
            for (int corner = -1; corner <= 1; corner += 2)
            {
                pen.DrawColoredPolygon([P(27 * corner, 27 * s), P(35 * corner, 18 * s),
                    P(35 * corner, 22 * s), P(31 * corner, 27 * s)], accent);
            }
        }
    }

    private static void Halo(CanvasItem pen, Texture2D light, Vector2 center, float r, Color color, float alpha)
    {
        var radius = Vector2.One * r;
        pen.DrawTextureRect(light, new Rect2(center - radius, radius * 2), false, new Color(color, alpha));
    }

    private static void Jaws(CanvasItem pen, Texture2D light, Vector2 p, float close)
    {
        Halo(pen, light, p, 33, Cherry, .46f + .4f * close);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Vector2 Tip(float x, float y) => p + new Vector2(sign * (x - 7 * close), y);
            ReadOnlySpan<Vector2> jaw = [Tip(23,25), Tip(31,9), Tip(30,-6), Tip(21,-15), Tip(6,-19),
                Tip(17,-7), Tip(18,5), Tip(12,3), Tip(16,18)];
            pen.DrawColoredPolygon(jaw, Dark, default, null);
            for (int i = 1; i < jaw.Length; i++)
                pen.DrawLine(jaw[i - 1], jaw[i], i <= 4 ? Rim : Cherry, 2.4f, true);
            // Octagonal pin in the old pivot position.
            var pivot = Tip(24, 1);
            for (int i = 0; i < 8; i++)
            {
                var a = Vector2.FromAngle(i * Mathf.Pi / 4);
                var b = Vector2.FromAngle((i + 1) * Mathf.Pi / 4);
                pen.DrawLine(pivot + 4 * a, pivot + 4 * b, Amber, 1.3f, true);
            }
            pen.DrawColoredPolygon([pivot + Vector2.Up * 2, pivot + Vector2.Right * 2,
                pivot + Vector2.Down * 2, pivot + Vector2.Left * 2], Hot);
        }
    }
}
