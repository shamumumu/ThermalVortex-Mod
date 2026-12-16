using Godot;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// Pick up the red thread that runs from the sleeve in Alice's portrait.
internal static class AliceInk
{
    private static readonly Color Cord = new("811630");
    private static readonly Color Silk = new("ef3853");
    private static readonly Color Ivory = new("ffe4b1");

    private static void Knot(CanvasItem pen, Texture2D light, Vector2 p, float fade)
    {
        if (fade <= .01f) return;
        var radius = Vector2.One * (22 + 11 * fade);
        pen.DrawTextureRect(light, new Rect2(p - radius, radius * 2), false, new Color(Silk, .8f * fade));
        var k = .56f + .44f * fade;
        Vector2 P(float x, float y) => p + new Vector2(x, y) * k;
        pen.DrawColoredPolygon([P(-12,-4),P(-10,-10),P(-4,-11),P(0,-6),P(6,-12),
            P(12,-8),P(11,0),P(-1,12)], new Color(Cord, fade));
        pen.DrawColoredPolygon([P(-10,-4),P(-7,-9),P(0,-4),P(6,-9),P(10,-6),
            P(8,0),P(-1,9)], new Color(Silk, fade));
        pen.DrawColoredPolygon([P(-9,-4),P(-7,-8),P(-3,-6),P(-6,-5),P(-6,-2)], new Color(Ivory, fade));
        pen.DrawColoredPolygon([P(0,3),P(13,-4),P(4,-2),P(-15,7)], new Color(Ivory, .91f * fade));
    }

    internal static void Cost(CanvasItem pen, Texture2D light, Vector2 origin, float age)
    {
        float fade = 1 - Mathf.SmoothStep(.10f, .40f, age);
        var point = origin + Vector2.Up * (11 * Mathf.SmoothStep(0,.4f,age));
        Knot(pen, light, point, fade);
    }

    internal static void Return(CanvasItem pen, Texture2D light, Vector2 origin, Vector2 slot,
        float scale, float age)
    {
        var head = Mathf.SmoothStep(0, .31f, age);
        var tail = Mathf.SmoothStep(.36f, .61f, age);
        var fade = 1 - Mathf.SmoothStep(.42f, .76f, age);
        if (head - tail > .003f)
        {
            var reach = Math.Min(184, slot.DistanceTo(origin) * .38f);
            var start = origin + new Vector2(-reach, -reach * .34f);
            var end = slot + new Vector2(-reach * .53f, reach * .81f);
            Vector2 Point(float t) => origin.BezierInterpolate(start, end, slot, t);
            // Taper the fibre at both ends. Do not route across HP digits.
            const int n = 26;
            Span<Vector2> ribbon = stackalloc Vector2[2*n];
            for (int i = 0; i < n; i++)
            {
                float f = i / (n - 1f);
                float t = Mathf.Lerp(tail, head, f);
                var at = Point(t);
                var side = (Point(t+.004f)-at).Normalized().Orthogonal();
                var w = (.14f + 2.8f * MathF.Sin(Mathf.Pi * f)) * scale;
                ribbon[i] = at + side * w;
                ribbon[2*n-1-i] = at - side * w * .7f;
            }
            pen.DrawColoredPolygon(ribbon, new Color(Cord, .96f), default, null);
            for (int i = 1; i < n; i++)
            {
                var a = ribbon[i-1].Lerp(ribbon[2*n-i], .39f);
                var b = ribbon[i].Lerp(ribbon[2*n-1-i], .39f);
                pen.DrawLine(a, b, i > 18 ? Ivory : Silk, 1.65f * scale, true);
            }
            if (head < 1)
            {
                var tip = Point(head);
                var dir = (tip - Point(head-.01f)).Normalized();
                var side = dir.Orthogonal();
                pen.DrawColoredPolygon([tip + dir * 10, tip + side * 2, tip - dir * 14,
                    tip - side * 2], Ivory);
                pen.DrawTextureRect(light, new Rect2(tip - Vector2.One * 17, Vector2.One * 34),
                    false, new Color(Silk,.82f));
            }
        }
        var seal = Mathf.SmoothStep(.26f, .36f, age) * fade;
        if (seal <= .01f) return;
        var center = slot + Vector2.Down * (scale * 3);
        for (int side = -1; side <= 1; side += 2)
        {
            Vector2 P(float x,float y) => center + new Vector2(side*x,y) * scale;
            var width = 32 * seal;
            pen.DrawColoredPolygon([P(0,-2),P(width,-6),P(width*.62f,-1),P(0,3)], new Color(Silk, seal));
            if (width > 20)
                pen.DrawLine(P(16,-5), P(20,1), new Color(Ivory,seal), 1.9f * scale, true);
        }
        Knot(pen, light, center, seal);
    }
}
