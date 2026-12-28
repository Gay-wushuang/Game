using Godot;

// Only the printed face is slanted. Native buttons still own text, focus, input and sizing.
public partial class AcademyButtonFace : StyleBox
{
    internal Color Fill, Accent;
    internal bool Focus, Pressed, Primary, Disabled, MenuIcon, Hud;

    public override void _Draw(Rid canvas, Rect2 rect)
    {
        float w = rect.Size.X, h = rect.Size.Y;
        if (w < 24 || h < 20) return;
        var ink = AcademyStyle.Ink;
        var edge = Hud ? 2 : Mathf.Clamp(Mathf.Round(h * .06f), 2, 4);
        var cut = Mathf.Min(Mathf.Round(h * .16f), w >= 190 && h <= 140 ? 14 : 6);
        var inset = rect.Position + new Vector2(0, Pressed ? 2 : 0);
        Vector2[] Trapezoid(float d) =>
        [
            inset + new Vector2(cut + d, d), inset + new Vector2(w - d, d),
            inset + new Vector2(w - cut - d, h - 3 - d), inset + new Vector2(d, h - 3 - d)
        ];
        if (Focus)
        {
            var outline = Trapezoid(2);
            RenderingServer.CanvasItemAddPolyline(canvas, [..outline, outline[0]], [ink], 4, true);
            RenderingServer.CanvasItemAddPolyline(canvas, [..outline, outline[0]], [AcademyStyle.Gold], 2, true);
            return;
        }
        if (!Pressed)
        {
            var shadow = Trapezoid(0);
            for (int i = 0; i < shadow.Length; i++) shadow[i].Y += 3;
            RenderingServer.CanvasItemAddPolygon(canvas, shadow, [new Color(ink, .72f)]);
        }
        RenderingServer.CanvasItemAddPolygon(canvas, Trapezoid(0), [ink]);
        var face = Trapezoid(edge);
        RenderingServer.CanvasItemAddPolygon(canvas, face, [Fill]);
        var stripe = Vector2.Right * (Hud ? 3 : h < 48 ? 4 : 6);
        RenderingServer.CanvasItemAddPolygon(canvas, [face[0], face[0]+stripe, face[3]+stripe, face[3]], [Accent]);
        if (MenuIcon)
        {
            // Hold the emblem in its own paper tab, keeping it clear of the caption.
            var tab = Vector2.Right * (AcademyStyle.MenuIcon + 27);
            var a = face[0] + tab;
            var b = face[3] + tab;
            RenderingServer.CanvasItemAddPolygon(canvas,
                [face[0]+stripe, a, b, face[3]+stripe], [AcademyStyle.Paper]);
            RenderingServer.CanvasItemAddPolygon(canvas,
                [a, a + Vector2.Right * 6, b + Vector2.Right * 6, b], [ink]);
        }
        if (Disabled) return;

        if (Hud)
        {
            // Keep the upper edge light and the lower facet clear of the icon and lettering.
            var a = face[0] + stripe;
            RenderingServer.CanvasItemAddLine(canvas, a, face[1], new Color(AcademyStyle.Paper, .25f), 1, false);
            var b = face[2];
            RenderingServer.CanvasItemAddPolygon(canvas, [face[3]+stripe, b+new Vector2(.8f,-5), b], [new Color(ink, .23f)]);
            return;
        }

        // A folded lower edge and two pen strokes follow the end-turn control.
        var fade = new Color(ink, Primary ? .17f : .26f);
        RenderingServer.CanvasItemAddPolygon(canvas,
            [face[3]+stripe, face[2] - new Vector2(-1, Mathf.Min(h * .17f, 10)), face[2]], [fade]);
        if (!Primary || ContentMarginRight < 36 || w < 150) return;
        for (var i = 0; i < 2; i++)
        {
            var center = inset + new Vector2(w - 27 + 7 * i, h * .5f - 1);
            RenderingServer.CanvasItemAddPolyline(canvas,
                [center + new Vector2(-4,-7), center, center + new Vector2(-6,7)], [ink], 3, true);
        }
    }
}
