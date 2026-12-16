using Godot;

namespace ThermalVortex.ThermalVortexCode.Vfx;

// Draw in the existing face (72 x 100) or character (288 high) coordinate system.
// The three accents share the edge colours of the Infinity portrait.
internal static class CyberInk
{
    private static readonly Color Ink = new("211823");
    private static readonly Color Steel = new("595363");
    private static readonly Color Bone = new("d9c9b6");
    private static readonly Color Red = new("bc3929");
    private static readonly Color Fire = new("ff7a35");
    private static readonly Color Hot = new("fff1b0");
    private static readonly Color Arc = new("65edff");
    private static readonly Color White = new("f6ffff");

    // Taper the bevel towards the centre. The physical badge still gives the
    // exact count. All metal stays clear of the stage, seat and HP labels.
    internal static void Scales(CanvasItem pen, int count)
    {
        var tiers = Math.Min(3, count);
        for (var side = -1; side <= 1; side += 2)
        {
            for (var i = tiers - 1; i >= 0; i--)
            {
                var x = 36 + side * 32;
                var y = 69 - i * 11;
                Vector2 P(float u, float v) => new(x - side * u, y + v);
                // The outermost edge is dark iron, like the trailing edge of
                // the wings in the card illustration.
                pen.DrawColoredPolygon([P(-2, 0), P(-2, -22), P(5, -13), P(10, -5), P(15, 0)], Ink);
                pen.DrawColoredPolygon([P(-1, -2), P(-1, -17), P(4, -12), P(8, -5), P(12, -2)], Steel);
                pen.DrawColoredPolygon([P(-1, -17), P(4, -12), P(8, -5), P(3, -8)], Bone);
                pen.DrawColoredPolygon([P(0, -12), P(3, -5), P(9, -2), P(2, -3)], Fire);
                pen.DrawLine(P(-1, -17), P(4, -12), Hot, 1, true);
            }
        }
    }

    private static void Halo(CanvasItem pen, Texture2D light, Vector2 at, float size, Color c, float opacity)
    {
        if (opacity <= .005f)
            return;
        var r = Vector2.One * size;
        pen.DrawTextureRect(light, new Rect2(at - r, 2 * r), false, new Color(c, opacity));
    }

    // Pinch the existing painting into a sliver. The departing art belongs to
    // the paid card even if the next monster is already sliding into its slot.
    internal static void Consume(CanvasItem pen, Texture2D light, Texture2D art,
        Vector2 origin, Vector2 destination, float age)
    {
        var pull = Mathf.SmoothStep(.025f, .30f, age);
        var fade = 1 - Mathf.SmoothStep(.25f, .44f, age);
        var gap = destination - origin;
        var flow = gap.X < 0 ? -1f : 1f;
        var middle = origin.Lerp(destination, pull) + Vector2.Up * (17 * Mathf.Sin(Mathf.Pi * pull));
        var tail = origin.Lerp(destination, Mathf.SmoothStep(.10f, .32f, age));
        var head = origin.Lerp(destination, Mathf.SmoothStep(0, .20f, age));
        if (tail.DistanceSquaredTo(head) > 9)
        {
            var bulge = Vector2.Up * Math.Min(21, tail.DistanceTo(head) * .27f);
            var a = tail + 2 * bulge * .28f;
            var b = head + bulge * .24f;
            var c = a.Lerp(b, .54f) + bulge;
            pen.DrawColoredPolygon([a, c + Vector2.Up * 6, b, c + Vector2.Down * 7], new Color(Red, fade));
            pen.DrawColoredPolygon([a, c + Vector2.Up * 4, b, c + Vector2.Down * 2], new Color(Hot, fade));
        }
        if (art != null && pull < .97f)
        {
            var shrink = 1 - pull;
            var w = 29 * shrink;
            var h = 31 * shrink;
            var lean = 10 * flow * Mathf.Sin(Mathf.Pi * pull);
            var tl = middle + new Vector2(-w + lean, -h);
            var tr = middle + new Vector2(w + lean, -h);
            var bl = middle + new Vector2(-w, h);
            var br = middle + new Vector2(w, h);
            var u = Math.Min(.5f, .47f * art.GetHeight() / art.GetWidth());
            // Only the face comes along. No frame, health, duplicate label or plus sign.
            pen.DrawPolygon([tl, tr, br, bl], [new Color(Colors.White, .94f - .36f * pull)],
                [new(.5f-u, 0), new(.5f+u, 0), new(.5f+u, 1), new(.5f-u, 1)], art);
            var edge = flow > 0 ? br : bl;
            var back = flow > 0 ? bl : br;
            var top = flow > 0 ? tr : tl;
            var end = edge.Lerp(top, .58f);
            pen.DrawColoredPolygon([back, edge, end, edge.Lerp(middle, .26f)], new Color(Red, .95f));
            pen.DrawColoredPolygon([back, edge, end, edge.Lerp(middle, .11f)], new Color(Hot, .98f));
            Halo(pen, light, edge, 19, Fire, .76f);
        }
        var bind = Mathf.SmoothStep(.14f, .27f, age) * fade;
        Halo(pen, light, destination, 39, Fire, .84f * bind);
        if (bind > .01f)
        {
            var radius = 25 * fade + 2;
            var p = destination;
            var tip = new Vector2(radius, -radius * .48f);
            var w = new Vector2(1, 3) * bind;
            pen.DrawColoredPolygon([p-tip, p-w, p+tip, p+w], new Color(Hot, bind));
        }
    }

    // One brushstroke in perspective, broad as it leaves the frame and
    // pointed at the hit. Damage already starts this frame, so the tip must
    // be at the real enemy from the first draw. Only the tail is animated.
    internal static void Strike(CanvasItem pen, Texture2D light, Vector2 start, Vector2 target, float age)
    {
        var delta = target - start;
        var length = delta.Length();
        if (length < 12)
            return;
        var opacity = 1 - Mathf.SmoothStep(.055f, .275f, age);
        var trim = Mathf.SmoothStep(.064f, .275f, age);
        var normal = delta.Normalized().Orthogonal();
        if (normal.Y > 0)
            normal = -normal;
        var size = Math.Min(1, length / 475f);
        var lift = Math.Min(205, length * .16f);
        // Project onto the chord to keep the silhouette simple even with
        // unusual viewport sizes and vertical or very short shots.
        Vector2 Line(float t, float offset)
        {
            var v = 1 - t;
            return start + delta * t + normal * (6.9f * lift * t * v * v * v + offset * size);
        }
        void Brush(float a, float b, float width, float offset, Color pigment, float alpha)
        {
            if (trim >= b - .01f || opacity < .005f)
                return;
            a = Math.Max(trim, a);
            // The discontinuities in the shoulder are intentional. Use a
            // thin stem and let the stroke open just before impact.
            ReadOnlySpan<float> shape = [0, 2, 3, 3, 2, 3, 2, 1, 2, 2, 3, 4, 5, 7, 9, 10, 6, 12, 14, 15, 14, 10, 5, 9, 6, 3, 1, 0];
            int n = shape.Length;
            Span<Vector2> outline = stackalloc Vector2[2*n-2];
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)(n - 1);
                var along = Mathf.Lerp(a, b, t);
                var y = offset * Mathf.Sin(Mathf.Pi * t);
                outline[i] = Line(along, y + width * shape[i]);
                if (i > 0 && i < n-1)
                    outline[2*n-2-i] = Line(along, y - width * (.5f * shape[i] + 1));
            }
            pen.DrawColoredPolygon(outline, new Color(pigment, opacity * alpha), default, null);
        }
        Brush(0, 1, 1.65f, 0, Red, .22f);
        Brush(0, 1, 1.07f, 0, Red, .98f);
        Brush(.01f, 1, .74f, -1, Fire, 1);
        Brush(.045f, 1, .34f, 0, Hot, 1);
        Brush(.40f, .86f, .23f, 25, Fire, .86f);
        Brush(.53f, .96f, .15f, -16, Hot, .94f);
        Halo(pen, light, start, 45, Fire, .86f * (1-trim));
        if (trim < .95f)
        {
            var direction = (Line(.04f, 0) - start).Normalized();
            var tip = direction * (24 * (1-trim));
            var w = direction.Orthogonal() * (3 * (1-trim));
            pen.DrawColoredPolygon([start-tip, start-w, start+tip*1.7f, start+w], new Color(Hot, 1-trim));
        }
        Halo(pen, light, target, 57, Fire, opacity * .65f);
    }

    // Behind the fan of cards in the idle drawing. A single fork of weld
    // light changes to a short, smouldering edge after the empowered output.
    internal static void Weld(CanvasItem pen, Texture2D light, float ready, float spent,
        float discharge, float time, float presence)
    {
        var breath = .5f + .5f * Mathf.Sin(time * 3.2f);
        var power = Math.Max(ready, discharge) * presence;
        var ember = spent * presence;
        // The join is just outside the upper left corner of the cards.
        var join = new Vector2(-50, -236);
        if (ember > .01f)
        {
            Vector2 E(float x, float y) => join + new Vector2(x, y);
            Halo(pen, light, E(4, 3), 29, Red, ember * .69f);
            pen.DrawColoredPolygon([E(15, 12), E(1, 9), E(-9, 0), E(-6, 0), E(-16, -10),
                E(-3, -4), E(2, -4), E(10, -7), E(22, 0)], new Color(Red, ember * .91f));
            pen.DrawColoredPolygon([E(9, 8), E(-5, 0), E(0, 2), E(-9, -6), E(-2, -3), E(4, -3),
                E(11, -6), E(13, -4), E(11, 0)], new Color(Fire, ember));
            pen.DrawColoredPolygon([E(-12, -6), E(-16, -8), E(-18, -13), E(-14, -10)], new Color(Fire, .72f * ember));
        }
        if (power < .01f)
            return;
        var k = .91f + .09f * breath + .54f * discharge;
        Vector2 P(float x, float y) => join + new Vector2(x, y) * k;
        Halo(pen, light, P(7, 2), 42*k, new Color("209cb6"), (.72f + .23f * discharge) * power);
        // A broken edge and one white-hot seam. Keep air between the
        // sparks, letting the real silhouette of the hand cut off the base.
        var flare = -2.7f * breath;
        pen.DrawColoredPolygon([P(23, 13), P(4, 16), P(-11, 2), P(-7, 3), P(-23, -12),
            P(-8, -6), P(-13, -16), P(1, -6), P(8, -5), P(15, -13), P(14, -8), P(24, -8), P(28, 0)],
            new Color(new Color("157e99"), .88f * power));
        pen.DrawColoredPolygon([P(18, 9), P(4, 13), P(-8, 4), P(-3, 4), P(-18, -9), P(-6, -4),
            P(-8, -9), P(4, -4), P(11, -6), P(17, -8), P(25, -6), P(25, 2)], new Color(Arc, .98f * power));
        pen.DrawColoredPolygon([P(7, 10), P(0, 6), P(-4, 4), P(0, 4), P(-13, -6), P(-2, -1), P(4, -3),
            P(11, -5), P(20, -6), P(23, -1)], new Color(White, power));
        pen.DrawColoredPolygon([P(4, -2), P(1, -10), P(-3, -10), P(-7, -24+flare),
            P(-1, -13), P(3, -14), P(5, -8)], new Color(Arc, power));
        pen.DrawColoredPolygon([P(-19, -4), P(-30, -8+flare), P(-25, -8), P(-20, -6)], new Color(Arc, .82f*power));
        Halo(pen, light, join, 18*k, Arc, .77f * power);
        pen.DrawColoredPolygon([P(-18, 6), P(-2, -1), P(-6, -12), P(1, -2), P(16, -6), P(2, 1),
            P(8, 11), P(-1, 2)], new Color(White, power));
    }
}
