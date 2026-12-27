using System.Numerics;
using Content.Shared.Imperial.Medieval.Barrier;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Client.Graphics;

namespace Content.Client.Imperial.Medieval.Barrier;

public sealed class MagicBarrierBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private MagicBarrierWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new MagicBarrierWindow();
        _window.OnClose += Close;
        _window.OpenCentered();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is MagicBarrierUiState barrier)
            _window?.Update(barrier);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _window?.Close();
    }
}

public sealed class MagicBarrierWindow : DefaultWindow
{
    private readonly Label _status;
    private readonly Label _value;
    private readonly Label _drain;
    private readonly Label _time;
    private readonly Label _threats;
    private readonly ProgressBar _bar;

    public MagicBarrierWindow()
    {
        Title = Loc.GetString("medieval-barrier-ui-title");
        SetSize = new Vector2(460, 315);

        var root = new PanelContainer
        {
            HorizontalExpand = true,
            VerticalExpand = true,
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#101522") },
        };
        Contents.AddChild(root);

        var column = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 10,
            Margin = new Thickness(18),
            HorizontalExpand = true,
        };
        root.AddChild(column);

        column.AddChild(new Label
        {
            Text = Loc.GetString("medieval-barrier-ui-heading"),
            FontColorOverride = Color.FromHex("#d9c48e"),
        });

        _status = new Label { FontColorOverride = Color.FromHex("#7debd4") };
        column.AddChild(_status);

        _value = new Label { FontColorOverride = Color.White };
        column.AddChild(_value);

        _bar = new ProgressBar
        {
            MinHeight = 18,
            HorizontalExpand = true,
            MaxValue = 1,
            BackgroundStyleBoxOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#25313d") },
            ForegroundStyleBoxOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#7debd4") },
        };
        column.AddChild(_bar);

        column.AddChild(new PanelContainer
        {
            SetHeight = 1,
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#756b63") },
        });

        _drain = new Label { FontColorOverride = Color.FromHex("#a8c8d1") };
        _time = new Label { FontColorOverride = Color.FromHex("#d9c48e") };
        _threats = new Label { FontColorOverride = Color.FromHex("#ef9ba5") };
        column.AddChild(_drain);
        column.AddChild(_time);
        column.AddChild(_threats);
    }

    public void Update(MagicBarrierUiState state)
    {
        var max = Math.Max(1f, state.MaxStability);
        var stability = Math.Clamp(state.Stability, 0f, max);
        var ratio = stability / max;

        _bar.MaxValue = max;
        _bar.Value = stability;
        _bar.ForegroundStyleBoxOverride = new StyleBoxFlat
        {
            BackgroundColor = ratio <= 0.1f ? Color.FromHex("#ed647b")
                : ratio <= 0.25f ? Color.FromHex("#efbd72") : Color.FromHex("#7debd4"),
        };
        _value.Text = Loc.GetString("medieval-barrier-ui-stability",
            ("current", Math.Round(stability, 1)), ("max", Math.Round(max, 1)), ("percent", Math.Round(ratio * 100f)));

        var status = stability <= 0f ? "medieval-barrier-ui-fallen"
            : ratio <= 0.1f ? "medieval-barrier-ui-critical"
            : ratio <= 0.25f ? "medieval-barrier-ui-unstable"
            : "medieval-barrier-ui-stable";
        _status.Text = Loc.GetString(status);
        _status.FontColorOverride = ratio <= 0.1f ? Color.FromHex("#ed647b")
            : ratio <= 0.25f ? Color.FromHex("#efbd72") : Color.FromHex("#7debd4");

        _drain.Text = Loc.GetString("medieval-barrier-ui-drain", ("drain", Math.Round(state.Drain, 2)));
        _time.Visible = _drain.Visible = stability > 0f;
        _time.Text = state.Drain > 0.01f
            ? Loc.GetString("medieval-barrier-ui-time", ("minutes", Math.Ceiling(stability / state.Drain)))
            : Loc.GetString("medieval-barrier-ui-no-drain");
        _threats.Text = Loc.GetString("medieval-barrier-ui-threats", ("growths", state.Growths), ("rifts", state.Rifts));
    }
}
