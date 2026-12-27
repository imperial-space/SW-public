using System.Linq;
using System.Numerics;
using Content.Shared.Imperial.Medieval.Mine;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.Client.Imperial.Medieval.Mine;

public sealed class DeepMineBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private MineWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new MineWindow(command => SendMessage(command));
        _window.OnClose += Close;
        _window.OpenCentered();
        SendMessage(new MineCommand(MineAction.Ready, 0));
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        if (message is MineReport report)
            _window?.Display(report);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _window?.Close();
    }
}

public sealed class MineWindow : DefaultWindow
{
    private static readonly Color Brass = Color.FromHex("#EAC180");
    private static readonly Color Ivory = Color.FromHex("#E6DFCD");
    private readonly Label _title = new() { FontColorOverride = Brass };
    private readonly Label[] _wings = [new(), new()];
    private readonly Button[] _tabs = new Button[6];
    private readonly BoxContainer _commands = Column();
    private readonly BoxContainer _info = Column();
    private readonly MineChart _plan = new() { MinSize = new Vector2(510, 176), HorizontalExpand = true };
    private readonly Label _legend = new() { Text = Loc.GetString("deep-mine-legend"), FontColorOverride = Brass };
    private readonly Action<MineCommand> _send;
    private MineButton[][] _last = [];
    private string[] _lines = [];

    public MineWindow(Action<MineCommand> send)
    {
        _send = send;
        Title = Loc.GetString("deep-mine-title");
        SetSize = new Vector2(795, 670);
        MinSize = new Vector2(700, 460);
        var body = Column();
        body.Margin = new Thickness(12);
        Contents.AddChild(body);
        var tabs = Row();
        body.AddChild(tabs);
        string[] tabKeys =
        [
            "deep-mine-tab-surface", "deep-mine-tab-drifts", "deep-mine-tab-seams",
            "deep-mine-tab-river", "deep-mine-tab-vault", "deep-mine-tab-chasm",
        ];
        for (var i = 0; i < tabKeys.Length; i++)
        {
            var index = i;
            var button = _tabs[i] = new Button { Text = Loc.GetString(tabKeys[i]), HorizontalExpand = true };
            button.OnPressed += _ => _send(new MineCommand(MineAction.Select, index));
            tabs.AddChild(button);
        }
        body.AddChild(_title);
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        body.AddChild(scroll);
        var content = Column();
        content.HorizontalExpand = true;
        scroll.AddChild(content);
        var columns = Row();
        foreach (var panel in _wings)
        {
            panel.FontColorOverride = Ivory;
            panel.HorizontalExpand = true;
            columns.AddChild(panel);
        }
        content.AddChild(columns);
        content.AddChild(_plan);
        content.AddChild(_legend);
        content.AddChild(_info);
        content.AddChild(_commands);
    }

    private static BoxContainer Row() => new() { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
    private static BoxContainer Column() => new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };

    public void Display(MineReport report)
    {
        _title.Text = report.Title;
        for (var i = 0; i < _tabs.Length; i++)
            _tabs[i].Disabled = report.Selected == i;
        for (var i = 0; i < _wings.Length; i++)
        {
            _wings[i].Visible = i < report.Wings.Length;
            if (_wings[i].Visible)
                _wings[i].Text = report.Wings[i];
        }
        _plan.Visible = _legend.Visible = report.Chart.Length != 0;
        _plan.Rows = report.Chart;
        if (!_lines.SequenceEqual(report.Info))
        {
            _lines = report.Info;
            _info.DisposeAllChildren();
            foreach (var line in report.Info)
            {
                var text = new RichTextLabel { HorizontalExpand = true };
                text.SetMessage(line);
                _info.AddChild(text);
            }
        }
        if (_last.Length == report.Controls.Length && _last.Select((r, i) => r.SequenceEqual(report.Controls[i])).All(b => b))
            return;
        _last = report.Controls;
        _commands.DisposeAllChildren();
        foreach (var group in _last)
        {
            var row = Row();
            foreach (var action in group)
            {
                var button = new Button { Text = action.Title, HorizontalExpand = true };
                button.OnPressed += _ => _send(new MineCommand(action.Action, action.Value));
                row.AddChild(button);
            }
            _commands.AddChild(row);
        }
    }

    private sealed class MineChart : Control
    {
        public string[] Rows = [];
        protected override void Draw(DrawingHandleScreen handle)
        {
            if (Rows.Length == 0)
                return;
            handle.DrawRect(PixelSizeBox, Color.FromHex("#121518"));
            var size = Math.Min(PixelWidth / Rows[0].Length, PixelHeight / Rows.Length);
            var offset = new Vector2((PixelWidth - size * Rows[0].Length) / 2f, (PixelHeight - size * Rows.Length) / 2f);
            for (var y = 0; y < Rows.Length; y++)
            for (var x = 0; x < Rows[y].Length; x++)
            {
                var c = Rows[y][x];
                if (c == ' ')
                    continue;
                var color = c switch
                {
                    'o' => Brass, '!' => Color.OrangeRed, 'x' => Color.IndianRed, '^' => Color.White,
                    '+' => Color.Turquoise, '#' => Color.SlateGray, '=' => Color.BurlyWood, _ => Color.DarkSlateGray,
                };
                var extra = c is '!' or '^' or 'o' ? 2 : 0;
                var p = offset + new Vector2(x, y) * size;
                handle.DrawRect(UIBox2.FromDimensions(p - new Vector2(extra), new Vector2(size + extra * 2)), color);
            }
        }
    }
}
