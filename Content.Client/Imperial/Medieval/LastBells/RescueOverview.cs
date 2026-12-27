using System.Numerics;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.LastBells;

public sealed class RescueOverview : Control
{
    private static readonly Color Ink = Color.FromHex("#201D1C");
    private static readonly Color Wood = Color.FromHex("#41362D");
    private static readonly Color Gold = Color.FromHex("#F7C476");
    private static readonly Color Red = Color.FromHex("#FF9070");
    private static readonly Color Ice = Color.FromHex("#ABD4E7");
    private static readonly Color Linen = Color.FromHex("#F9E6C6");
    private readonly Font _font = new VectorFont(IoCManager.Resolve<IResourceCache>()
        .GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf"), 10);
    private readonly Texture _helm, _leak, _planks, _oar;
    private readonly Texture[] _beacons, _gifts;
    private readonly Texture _altar, _post;
    private readonly string _center = Loc.GetString("rescue-map-center");
    private readonly string _west = Loc.GetString("rescue-sun-map-west");
    private readonly string _east = Loc.GetString("rescue-sun-map-east");
    private readonly string _ark = Loc.GetString("rescue-ark");
    private readonly string[] _labels = new string[3];
    private readonly string[] _titles = new string[3];
    private readonly Texture[] _icons = new Texture[3];
    private readonly Color[] _tones = new Color[3];
    private static readonly Color Green = Color.FromHex("#99D5AC");
    private int _station;
    public GateReport? Gate { get; private set; }
    public GroveReport? Grove { get; private set; }
    public SolarChart? Sun { get; private set; }
    public PierReport? Pier { get; private set; }

    public RescueOverview()
    {
        HorizontalExpand = true;
        var sprites = IoCManager.Resolve<IEntityManager>().System<SpriteSystem>();
        Texture Icon(string path, string state) => sprites.Frame0(new SpriteSpecifier.Rsi(
            new ResPath("/Textures/Imperial/Medieval/" + path + ".rsi"), state));
        _helm = Icon("Ships/SteeringWheel", "wheel");
        _oar = Icon("Ships/Oar", "icon");
        _planks = Icon("Decor/medieval_decor", "storage_pallet");
        _leak = Icon("Ships/Wave/wave", "default");
        _beacons =
        [
            Icon("Decor/medieval_decor", "ore_topaz"),
            Icon("Decor/medieval_decor", "booktable_water"),
            Icon("Decor/medieval_decor", "ore_serd"),
        ];
        _gifts =
        [
            Icon("Decor/medieval_decor", "ore_iron"),
            Icon("Decor/medieval_decor", "wheat2"),
            Icon("Decor/medieval_decor", "ore_astrolit"),
        ];
        _altar = Icon("Decor/medieval_decor", "booktable_fire");
        _post = Icon("Decor/medieval_decor", "kolka");
    }

    public void Display(RescueReport report)
    {
        Sun = report.Sun;
        Pier = report.Pier;
        Gate = report.Gate;
        Grove = report.Grove;
        MinHeight = Sun == null ? 98 : 178;
        if (Sun != null)
            return;
        _station = Pier?.Station ?? Gate?.Station ?? Grove?.Station ?? -1;
        for (var side = 0; side < 3; side++)
        {
            _titles[side] = side switch { 0 => _west, 2 => _east, _ => _center };
            _tones[side] = Linen;
            if (Pier is { } pier)
                ShowPier(pier, side);
            else if (Gate is { } gate)
                ShowGate(gate, side);
            else if (Grove is { } grove)
                ShowGrove(grove, side);
        }
    }

    private void ShowPier(PierReport pier, int side)
    {
        if (side == 1)
            _titles[side] = _ark;
        if (side == pier.Leak)
            _tones[side] = Red;
        _icons[side] = side == pier.Leak ? _leak : side == 1 ? _helm : side == pier.Davit ? _oar : _planks;
        _labels[side] = side == 1
            ? pier.Broken ? Loc.GetString("rescue-pier-grounded") : Seats(pier.Boarding, pier.Capacity, pier.Sailing)
            : side == pier.Leak ? Loc.GetString("rescue-pier-leak")
            : side != pier.Davit ? Loc.GetString("rescue-pier-intact")
            : !pier.Rigged ? Loc.GetString("rescue-pier-rig")
            : Seats(pier.BoatCrew, pier.BoatCapacity, pier.BoatSailing);
    }

    private static string Seats(int count, int max, int seconds = 0) =>
        Loc.GetString(seconds > 0 ? "rescue-pier-timer" : "rescue-pier-seats",
            ("count", count), ("total", max), ("seconds", seconds));

    private void ShowGate(GateReport gate, int side)
    {
        _icons[side] = _beacons[side];
        if (gate.Step < 3)
        {
            var order = side == gate.First ? 0 : side == gate.Second ? 1 : 2;
            _tones[side] = gate.Resting ? Linen : order < gate.Step ? Green : order == gate.Step ? Gold : Linen;
            _labels[side] = Loc.GetString(order < gate.Step ? "rescue-gate-done" :
                order == gate.Step && !gate.Resting ? "rescue-gate-now" : "rescue-gate-beam", ("n", order + 1));
            return;
        }
        var active = side == 1 ? gate.Seats > 0 : !gate.Sent && (side == gate.FreightSide) == gate.Grounded;
        _tones[side] = active ? Green : Linen;
        _labels[side] = side == 1 ? Loc.GetString("rescue-gate-seats", ("n", gate.Seats))
            : Loc.GetString(gate.Sent ? "rescue-gate-sent" :
                side == gate.FreightSide ? gate.Grounded ? "rescue-gate-load" : "rescue-gate-wait"
                : gate.Grounded ? "rescue-gate-safe" : "rescue-gate-discharge");
    }

    private void ShowGrove(GroveReport grove, int side)
    {
        if (side == 1)
        {
            _icons[side] = _altar;
            _labels[side] = grove.Live ? Seats(grove.Residents, grove.Capacity)
                : Loc.GetString("ent-MedievalRescueGrove1");
            _tones[side] = grove.Sheltered ? Green : Linen;
            return;
        }
        var gift = side == 0 ? grove.West : grove.East;
        var lit = side == 0 ? grove.WestLit : grove.EastLit;
        _tones[side] = lit ? Green : gift < 0 ? Linen : Gold;
        _icons[side] = gift < 0 ? _post : _gifts[gift];
        _labels[side] = Loc.GetString(gift < 0 ? "rescue-grove-empty" :
            lit ? "rescue-grove-lit" : "rescue-grove-pending");
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        handle.DrawRect(PixelSizeBox, Ink);
        if (Sun is { } sun)
        {
            DrawSun(handle, sun);
            return;
        }
        var width = PixelWidth / 3f;
        for (var side = 0; side < 3; side++)
        {
            var bounds = new UIBox2(side * width + 2, 2, (side + 1) * width - 2, PixelHeight - 2);
            var center = bounds.Center;
            var tone = _tones[side];
            handle.DrawRect(bounds, tone == Red ? Color.FromHex("#5D3832") :
                tone == Green ? Color.FromHex("#2B4134") : tone == Gold ? Color.FromHex("#624A2E") : Wood);
            if (side == _station)
                handle.DrawRect(bounds, Gold, false);
            Caption(handle, center - new Vector2(0, 31 * UIScale), _titles[side], Gold, bounds.Width);
            var extent = new Vector2(16 * UIScale);
            handle.DrawTextureRect(_icons[side], new UIBox2(center - extent, center + extent));
            Caption(handle, center + new Vector2(0, 30 * UIScale), _labels[side], tone, bounds.Width);
        }
    }

    private void Caption(DrawingHandleScreen handle, Vector2 center, string text, Color color, float width)
    {
        var scale = Math.Min(UIScale, (width - 10 * UIScale) / Math.Max(1, handle.GetDimensions(_font, text, 1).X));
        handle.DrawString(_font, center - handle.GetDimensions(_font, text, scale) / 2, text, scale, color);
    }

    private void DrawSun(DrawingHandleScreen handle, SolarChart sun)
    {
        // Keep the preview and the working beam on the same scale. The surface grid is north-up.
        var ray = sun.Branch == 0 ? Vector2.Zero : sun.Direction;
        var alternative = sun.Alternative ?? Vector2.Zero;
        var fading = sun.Fading ?? Vector2.Zero;
        var min = Vector2.Min(new Vector2(-9), Vector2.Min(ray, Vector2.Min(alternative, fading))) - new Vector2(3);
        var max = Vector2.Max(new Vector2(9), Vector2.Max(ray, Vector2.Max(alternative, fading))) + new Vector2(3);
        var unit = MathF.Min(PixelWidth / (max.X - min.X), PixelHeight / (max.Y - min.Y));
        var origin = ((Vector2) PixelSize - (min + max) * new Vector2(unit, -unit)) / 2;
        Vector2 Point(Vector2 tile) => origin + tile * new Vector2(unit, -unit);
        var start = Point(Vector2.Zero);
        for (var x = -40; x <= 40; x += 5)
        for (var y = -40; y <= 40; y += 5)
        {
            var point = Point(new Vector2(x, y));
            if (point.X >= 1 && point.Y >= 1 && point.X < PixelWidth - 1 && point.Y < PixelHeight - 1)
                handle.DrawCircle(point, UIScale, Wood);
        }
        if (sun.Branch != 1)
        {
            handle.DrawCircle(start, 8.5f * unit, sun.Dark ? Wood : Color.FromHex("#68512E"));
            handle.DrawCircle(start, 8.5f * unit, sun.Dark ? Red : Gold, false);
        }
        if (sun.Fading.HasValue)
            Road(fading, Color.FromHex("#3C566A"), Ice);
        if (sun.Branch != 0)
            Road(ray, sun.Dark ? Wood : Color.FromHex("#806138"), sun.Dark ? Red : Gold);
        if (sun.Alternative.HasValue)
        {
            var length = alternative.Length();
            for (var i = 3; i < length; i += 2)
                handle.DrawCircle(Point(alternative * (i / length)), 1.8f * UIScale, Linen);
            handle.DrawCircle(Point(alternative), 4 * UIScale, Linen, false);
        }

        handle.DrawCircle(start, unit * 2.5f, Gold);
        handle.DrawCircle(start, unit * 1.35f, Linen);
        for (var side = 0; side <= 2; side += 2)
        {
            var center = Point(new Vector2((side - 1) * 5, 0));
            var radius = new Vector2(4 * UIScale);
            var active = sun.Due && sun.Mirror == side;
            handle.DrawRect(new UIBox2(center - radius, center + radius), active ? Red : Linen);
            if (active)
                handle.DrawCircle(center, 7 * UIScale, Red, false);
        }
        Caption(handle, new Vector2(35 * UIScale, PixelHeight / 2f), _west, sun.Due && sun.Mirror == 0 ? Red : Linen, 70 * UIScale);
        Caption(handle, new Vector2(PixelWidth - 35 * UIScale, PixelHeight / 2f), _east, sun.Due && sun.Mirror == 2 ? Red : Linen, 70 * UIScale);

        void Road(Vector2 direction, Color fill, Color outline)
        {
            var distance = direction.Length();
            var step = Vector2.Normalize(direction);
            for (var i = 0; i <= distance; i++)
                handle.DrawCircle(Point(step * i), unit * 2.5f, fill);
            var edge = new Vector2(step.Y, -step.X) * 2.5f;
            handle.DrawLine(Point(edge), Point(direction + edge), outline);
            handle.DrawLine(Point(-edge), Point(direction - edge), outline);
            handle.DrawCircle(Point(direction), unit * 1.25f, outline);
        }
    }
}
