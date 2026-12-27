using System.Linq;
using System.Numerics;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Client.Utility;
using Robust.Shared.Maths;

namespace Content.Client.Imperial.Medieval.LastBells;

public sealed class RescueBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private RescueWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new RescueWindow(command => SendMessage(command));
        _window.OnClose += Close;
        _window.OpenCentered();
        SendMessage(new RescueCommand(RescueAction.Read, 0));
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        if (message is RescueReport report)
            _window?.Display(report);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _window?.Dispose();
        base.Dispose(disposing);
    }
}

public sealed class RescueWindow : DefaultWindow
{
    private static readonly Color Brass = Color.FromHex("#EAC180");
    private readonly Label _phase = new() { FontColorOverride = Brass, ClipText = true };
    private readonly ProgressBar _progress = new() { MaxValue = 4, MinHeight = 8, HorizontalExpand = true };
    private readonly RichTextLabel _task = new() { HorizontalExpand = true };
    private readonly BoxContainer _details = Column();
    private readonly BoxContainer _city = Column();
    private readonly BoxContainer _overview = Column();
    private RescueOverview? _diagram;
    private readonly RichTextLabel _legend = new() { HorizontalExpand = true };
    private UndercityMap? _plan;
    private readonly RichTextLabel _seat = new() { HorizontalExpand = true };
    private readonly BoxContainer _actions = Column();
    private readonly Action<RescueCommand> _send;
    private RescueReport? _last;

    public RescueWindow(Action<RescueCommand> send)
    {
        _send = send;
        Title = Loc.GetString("rescue-title");
        SetSize = new Vector2(575, 570);
        MinSize = new Vector2(475, 360);
        var body = Column();
        body.Margin = new Thickness(12);
        Contents.AddChild(body);
        body.AddChild(_phase);
        body.AddChild(_progress);
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        var content = Column();
        scroll.AddChild(content);
        body.AddChild(scroll);
        content.AddChild(Surface(_task, "#302A25"));
        content.AddChild(_actions);
        _overview.Visible = false;
        content.AddChild(_overview);
        _city.Visible = false;
        content.AddChild(_city);
        content.AddChild(Surface(_details, "#1D2129"));
    }

    private static BoxContainer Column() => new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        HorizontalExpand = true,
        SeparationOverride = 7,
    };

    private static PanelContainer Surface(Control child, string color)
    {
        child.Margin = new Thickness(11);
        return new PanelContainer
        {
            PanelOverride = new StyleBoxFlat(Color.FromHex(color)),
            HorizontalExpand = true,
            Children = { child },
        };
    }

    public void Display(RescueReport report)
    {
        Title = report.Title;
        _phase.Text = report.Phase;
        _progress.Value = report.Progress;
        if (_last?.Instruction != report.Instruction)
            _task.SetMessage(report.Instruction, defaultColor: Brass);
        _overview.Visible = report.Sun != null || report.Pier != null || report.Gate != null || report.Grove != null;
        if (_overview.Visible && (_diagram == null || _last?.Sun != report.Sun || _last?.Pier != report.Pier ||
            _last?.Gate != report.Gate || _last?.Grove != report.Grove))
        {
            if (_diagram == null)
            {
                _diagram = new RescueOverview();
                _overview.AddChild(_diagram);
                _overview.AddChild(_legend);
            }
            _diagram.Display(report);
            _legend.Visible = report.Sun != null || report.Grove is { Live: true } || report.Gate != null;
            if (report.Grove is { Live: true } grove)
                _legend.SetMessage(Loc.GetString(grove.Sheltered ? "rescue-grove-counted" : "rescue-grove-uncovered"),
                    defaultColor: grove.Sheltered ? Color.FromHex("#A2D9B3") : Color.FromHex("#FFAA8A"));
            if (report.Gate is { } gate)
                _legend.SetMessage(Loc.GetString(gate.Step == 3 ? "rescue-gate-map-open" : "rescue-gate-map",
                    ("side", Loc.GetString(gate.FreightSide == 0 ? "rescue-sun-map-west" : "rescue-sun-map-east"))));
            if (report.Sun is { } chart)
                _legend.SetMessage(Loc.GetString(chart.Branch < 0 ? "rescue-sun-preview-caption" :
                    chart.Due ? "rescue-sun-map-caption" : "rescue-sun-map-rest"));
        }
        _city.Visible = report.City != null;
        if (report.City is { } city && city != _last?.City)
        {
            if (_plan == null)
            {
                _plan = new UndercityMap();
                _city.AddChild(_seat);
                _city.AddChild(_plan);
            }
            _plan.ShowStatus(city);
            _seat.SetMessage(Loc.GetString(city.Sheltered ? "rescue-city-counted" : "rescue-city-no-place"),
                defaultColor: city.Sheltered ? Color.FromHex("#A2D9B3") : Color.FromHex("#FFAA8A"));
        }
        if (_last == null || !_last.Details.SequenceEqual(report.Details))
        {
            _details.DisposeAllChildren();
            foreach (var line in report.Details)
            {
                var text = new RichTextLabel { HorizontalExpand = true };
                text.SetMessage(line);
                _details.AddChild(text);
            }
        }

        if (_last == null || _last.Revision != report.Revision || !_last.Options.SequenceEqual(report.Options))
        {
            _actions.DisposeAllChildren();
            _actions.Orientation = report.Options.Length == 3 && report.Options[0].Action == RescueAction.ReflectStar
                ? BoxContainer.LayoutOrientation.Horizontal
                : BoxContainer.LayoutOrientation.Vertical;
            foreach (var option in report.Options)
            {
                var button = new Button { Text = option.Text, MinHeight = 35, HorizontalExpand = true };
                button.OnPressed += _ => _send(new RescueCommand(option.Action, report.Revision, option.Subject));
                _actions.AddChild(button);
            }
        }
        _last = report;
    }
}
