using System.Numerics;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.LastBells;

public sealed class UndercityMap : Control
{
    private static readonly Color Ink = Color.FromHex("#201D1C");
    private static readonly Color Stone = Color.FromHex("#50453B");
    private static readonly Color Passage = Color.FromHex("#736048");
    private static readonly Color Closed = Color.FromHex("#733B37");
    private static readonly Color Gold = Color.FromHex("#F7C476");
    private static readonly Color Alert = Color.FromHex("#FF9070");
    private readonly Font _font = new VectorFont(IoCManager.Resolve<IResourceCache>()
        .GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf"), 10);
    private readonly Texture _damper;
    private readonly Texture _lift;
    private readonly Texture _grain;
    private readonly Texture _field;
    private readonly string[] _labels = new string[3];
    public CityReport? Status { get; private set; }

    public UndercityMap()
    {
        MinHeight = 154;
        HorizontalExpand = true;
        var sprites = IoCManager.Resolve<IEntityManager>().System<SpriteSystem>();
        var path = new ResPath("/Textures/Imperial/Medieval/Decor/medieval_decor.rsi");
        Texture Icon(string state) => sprites.Frame0(new SpriteSpecifier.Rsi(path, state));
        _damper = Icon("booktable_water");
        _lift = Icon("ladder");
        _grain = Icon("bags3");
        _field = Icon("wheat1");
    }

    public void ShowStatus(CityReport status)
    {
        if (Status == status)
            return;
        Status = status;
        _labels[0] = Loc.GetString("rescue-city-map-west", ("n", status.West));
        _labels[1] = Loc.GetString("rescue-city-map-centre", ("n", status.Centre));
        _labels[2] = Loc.GetString("rescue-city-map-east", ("n", status.East));
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (Status is not { } state)
            return;
        handle.DrawRect(PixelSizeBox, Ink);
        var plan = UndercityPlan.Rows;
        var size = new Vector2(plan[0].Length, plan.Length);
        var unit = MathF.Min(PixelWidth / (size.X + 1), PixelHeight / (size.Y + 1));
        var origin = ((Vector2) PixelSize - size * unit) / 2;
        Vector2 At(float x, float y) => origin + new Vector2(x, y) * unit;

        for (var y = 0; y < plan.Length; y++)
        for (var x = 0; x < plan[y].Length; x++)
        {
            var cell = plan[y][x];
            if (cell == '-')
                continue;
            var colour = cell switch
            {
                '|' => state.Ventilated ? Gold : Alert,
                _ when !state.Ventilated && UndercityPlan.Zone(x) != 1 => Closed,
                '=' or 'S' => Passage,
                _ => Stone,
            };
            handle.DrawRect(UIBox2.FromDimensions(At(x, y), new Vector2(unit + 0.25f)), colour);
        }

        for (var y = 0; y < plan.Length; y++)
        for (var x = 0; x < plan[y].Length; x++)
        {
            var cell = plan[y][x];
            if (cell is < 'a' or > 'd')
                continue;
            var pos = At(x + 0.5f, y + 0.5f);
            var icon = cell switch
            {
                'b' => _lift,
                'd' => state.Sprouted ? _field : _grain,
                _ => _damper,
            };
            if (cell == (state.WestTurn ? 'a' : 'c'))
            {
                var radius = unit * (state.Due ? 1.65f : 1.45f);
                handle.DrawCircle(pos, radius, state.Ventilated ? Gold : Alert);
                handle.DrawCircle(pos, radius - (state.Due ? 3f : 1f) * UIScale, Ink);
            }
            var extent = new Vector2(unit * 1.22f);
            handle.DrawTextureRect(icon, new UIBox2(pos - extent, pos + extent));
        }

        for (var i = 0; i < _labels.Length; i++)
        {
            var pos = At(i switch { 0 => 3.5f, 1 => size.X / 2, _ => size.X - 3.5f }, i == 1 ? 5.65f : 3.35f);
            var caption = _labels[i];
            var scale = Math.Min(UIScale, unit * 7 / Math.Max(1, handle.GetDimensions(_font, caption, 1).X));
            var extent = handle.GetDimensions(_font, caption, scale) / 2;
            var pad = new Vector2(5, 1) * UIScale;
            handle.DrawRect(new UIBox2(pos - extent - pad, pos + extent + pad), Ink);
            handle.DrawString(_font, pos - extent, caption, scale, i == 1 || state.Ventilated ? Gold : Alert);
        }
    }
}
