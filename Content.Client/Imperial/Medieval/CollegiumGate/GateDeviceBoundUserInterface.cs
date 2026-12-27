using System.Numerics;
using Content.Shared.Imperial.Medieval.CollegiumGate;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.CollegiumGate;

public sealed class GateDeviceBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private GateDeviceWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new GateDeviceWindow();
        _window.OnClose += Close;
        _window.Input += SendMessage;
        _window.OpenCentered();
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        if (message is GateSpeechMessage speech)
            _window?.ShowTransmission(speech.Text);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is GateDeviceState cipher)
            _window?.Display(cipher);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _window?.Close();
    }
}

public sealed class GateDeviceWindow : DefaultWindow
{
    private static readonly Color Gold = Color.FromHex("#E8C587");
    private static readonly Color Dim = Color.FromHex("#BAB3CC");
    private static readonly Color Accepted = Color.FromHex("#9CE2B1");
    private readonly Label _heading = new() { FontColorOverride = Gold, VerticalAlignment = VAlignment.Center };
    private readonly RichTextLabel _speech = new() { HorizontalExpand = true };
    private readonly ScrollContainer _radio = new() { HScrollEnabled = false, SetHeight = 50, Visible = false };
    private readonly RichTextLabel _hint = new() { MinHeight = 46 };
    private readonly Label[] _slots = new Label[3];
    private readonly StyleBoxFlat[] _frames = new StyleBoxFlat[3];
    private readonly Button[] _buttons = new Button[6];
    private readonly TextureRect _icon = new() { SetSize = new Vector2(36, 36), Stretch = TextureRect.StretchMode.KeepAspectCentered };
    private readonly PanelContainer[] _boxes = new PanelContainer[3];
    private readonly BoxContainer _keys = new() { SeparationOverride = 6 };
    private readonly Button _action = new() { HorizontalExpand = true, MinHeight = 38, TextAlign = Label.AlignMode.Center };
    private readonly Button _request = new() { HorizontalExpand = true, MinHeight = 38, TextAlign = Label.AlignMode.Center };
    private int _step;
    public event Action<GateDeviceInput>? Input;

    public GateDeviceWindow()
    {
        SetSize = new Vector2(444, 410);
        MinSize = SetSize;
        var panel = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#171720") },
        };
        Contents.AddChild(panel);
        var column = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 10,
            Margin = new Thickness(14),
        };
        panel.AddChild(column);
        var header = new BoxContainer { SeparationOverride = 10 };
        column.AddChild(header);
        header.AddChild(_icon);
        header.AddChild(_heading);

        var slots = new BoxContainer { SeparationOverride = 8 };
        column.AddChild(slots);
        for (var i = 0; i < _slots.Length; i++)
        {
            var frame = _frames[i] = new StyleBoxFlat
            {
                BackgroundColor = Color.FromHex("#262431"),
                BorderThickness = new Thickness(2),
            };
            var box = _boxes[i] = new PanelContainer { PanelOverride = frame, HorizontalExpand = true, MinHeight = 52 };
            slots.AddChild(box);
            _slots[i] = new Label { HorizontalAlignment = HAlignment.Center, VerticalAlignment = VAlignment.Center };
            box.AddChild(_slots[i]);
        }

        column.AddChild(_hint);
        column.AddChild(_keys);
        for (var i = 0; i < _buttons.Length; i++)
        {
            var rune = i + 1;
            var button = _buttons[i] = new Button
            {
                Text = rune.ToString(),
                TextAlign = Label.AlignMode.Center,
                HorizontalExpand = true,
                MinHeight = 46,
                Disabled = true,
            };
            button.OnPressed += _ => Input?.Invoke(new GateDeviceInput(GateDeviceAction.Rune, _step, rune));
            _keys.AddChild(button);
        }
        var actions = new BoxContainer { SeparationOverride = 8 };
        column.AddChild(actions);
        _action.OnPressed += _ => Input?.Invoke(new GateDeviceInput(_actionKind, _step));
        _request.OnPressed += _ => Input?.Invoke(new GateDeviceInput(GateDeviceAction.Request));
        actions.AddChild(_action);
        actions.AddChild(_request);
        _radio.AddChild(_speech);
        column.AddChild(_radio);
    }

    public void ShowTransmission(string line)
    {
        _speech.SetMessage(line, defaultColor: Gold);
        _radio.Visible = true;
    }

    private GateDeviceAction _actionKind;

    public void Display(GateDeviceState state)
    {
        var kind = state.Kind;
        var cipher = kind == GateMechanismKind.Cipher;
        var seal = kind == GateMechanismKind.Seal;
        var plate = kind is GateMechanismKind.Trap or GateMechanismKind.Mine or GateMechanismKind.Alarm;
        var powered = state.Powered > 0;
        var blocked = state.Cooldown > 0 && (seal || cipher);
        _step = state.Entered.Length;
        var icon = kind switch
        {
            GateMechanismKind.Seal => "dial",
            GateMechanismKind.Relay => "tablet",
            _ => kind.ToString().ToLowerInvariant(),
        };
        _icon.Texture = IoCManager.Resolve<IEntityManager>().System<SpriteSystem>().Frame0(new SpriteSpecifier.Rsi(
            new ResPath("/Textures/Imperial/Medieval/CollegiumGate/devices.rsi"), icon));
        Title = Loc.GetString("collegium-gate-field-id", ("number", state.Number));
        _heading.Text = Loc.GetString("collegium-gate-field-" + kind.ToString().ToLowerInvariant());
        var warning = Color.FromHex("#FF9985");
        for (var i = 0; i < _slots.Length; i++)
        {
            _boxes[i].Visible = cipher || i == 0;
            var color = blocked || state.Hazard > 0 ? warning : cipher ? (i == _step ? Gold : Dim)
                : powered || state.Prepared > 0 ? Accepted : Dim;
            _frames[i].BorderColor = color;
            _slots[i].FontColorOverride = color;
            _slots[i].Text = cipher ? (i < _step ? state.Entered[i].ToString() : Loc.GetString("collegium-gate-unknown"))
                : Loc.GetString(state.Hazard > 0 ? "collegium-gate-field-danger"
                    : powered ? "collegium-gate-field-powered"
                    : state.Prepared > 0 ? "collegium-gate-field-ready"
                    : "collegium-gate-field-wait", ("seconds", Math.Max(state.Prepared, state.Powered)));
        }

        var hint = blocked ? Loc.GetString("collegium-gate-cipher-wrong", ("seconds", state.Cooldown))
            : seal ? Loc.GetString(powered ? "collegium-gate-field-pick" : "collegium-gate-clue")
            : Loc.GetString("collegium-gate-" + kind.ToString().ToLowerInvariant() + "-examine");
        _hint.SetMessage(hint, defaultColor: blocked ? warning : Dim);
        _keys.Visible = cipher || seal;
        for (var i = 0; i < _buttons.Length; i++)
        {
            _buttons[i].Visible = i < state.Limit;
            _buttons[i].Disabled = blocked || (seal && !powered);
        }

        _actionKind = cipher ? GateDeviceAction.Clear : GateDeviceAction.Activate;
        _action.Visible = cipher || plate || kind == GateMechanismKind.Relay;
        _action.Text = Loc.GetString(cipher ? "collegium-gate-field-clear" :
            plate ? "collegium-gate-field-prepare" : "collegium-gate-field-open");
        _action.Disabled = cipher ? _step == 0 : plate ? state.Prepared > 0 || state.Hazard > 0 : !powered;
        _request.Visible = !plate && !powered;
        _request.Disabled = state.Request > 0;
        _request.Text = Loc.GetString(state.Request > 0 ? "collegium-gate-field-requested" :
            "collegium-gate-field-request", ("seconds", state.Request));
    }
}
