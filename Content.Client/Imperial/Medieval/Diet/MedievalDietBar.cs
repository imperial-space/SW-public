using System.Numerics;
using Content.Client.Imperial.Medieval.UserInterface.Elements;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client.Imperial.Medieval.Diet;

// pixel bar drawn on a grid of two screen pixels per art pixel
public sealed class MedievalDietBar : Control
{
    private const int ArtHeight = 8;
    private const int ArtScale = 2;
    private const float UncountedDim = 0.5f;

    public float Fill;
    public bool Counted;
    public Color Light = Color.White;
    public Color Main = Color.Gray;
    public Color Dark = Color.Black;

    public MedievalDietBar()
    {
        MinSize = new Vector2(0, ArtHeight * ArtScale);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var px = Math.Max(1, (int) MathF.Round(ArtScale * UIScale));
        var width = PixelSize.X / px;
        if (width < 6)
            return;

        DrawFrame(handle, px, width);
        DrawFill(handle, px, width);
    }

    private static void DrawFrame(DrawingHandleScreen handle, int px, int width)
    {
        // rim without the four corner pixels
        Rect(handle, px, 1, 0, width - 2, 1, MedievalUiStyle.DietBarRim);
        Rect(handle, px, 0, 1, 1, ArtHeight - 2, MedievalUiStyle.DietBarRim);
        Rect(handle, px, 1, ArtHeight - 1, width - 2, 1, MedievalUiStyle.DietBarRimShadow);
        Rect(handle, px, width - 1, 1, 1, ArtHeight - 2, MedievalUiStyle.DietBarRimShadow);

        Rect(handle, px, 1, 1, width - 2, ArtHeight - 2, MedievalUiStyle.DietBarWell);
        Rect(handle, px, 1, 1, width - 2, 1, MedievalUiStyle.DietBarWellShadow);
        Rect(handle, px, 1, 1, 1, ArtHeight - 2, MedievalUiStyle.DietBarWellShadow);
    }

    private void DrawFill(DrawingHandleScreen handle, int px, int width)
    {
        var inner = width - 3;
        var filled = (int) MathF.Round(inner * Math.Clamp(Fill, 0f, 1f));
        if (filled <= 0)
            return;

        // a group below the threshold does not count yet
        var main = Counted ? Main : Dim(Main);
        var light = Counted ? Light : Dim(Light);
        var dark = Counted ? Dark : Dim(Dark);

        Rect(handle, px, 2, 2, filled, ArtHeight - 3, main);
        Rect(handle, px, 2, 2, filled, 1, light);
        Rect(handle, px, 2, ArtHeight - 2, filled, 1, dark);
        if (filled > 2)
            Rect(handle, px, 1 + filled, 2, 1, ArtHeight - 3, dark);
    }

    private static Color Dim(Color color)
    {
        return Color.InterpolateBetween(color, MedievalUiStyle.DietBarWell, UncountedDim);
    }

    private static void Rect(DrawingHandleScreen handle, int px, int x, int y, int w, int h, Color color)
    {
        handle.DrawRect(new UIBox2(x * px, y * px, (x + w) * px, (y + h) * px), color);
    }
}
