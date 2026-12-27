using System.Linq;
using System.Numerics;
using Content.Shared.Imperial.Medieval.CollegiumGate;
using Robust.Client.Audio;
using Robust.Client.ResourceManagement;
using Robust.Shared.Audio;
using Robust.Shared.Player;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.CollegiumGate;

public sealed class CollegiumGateBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CollegiumGateWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new CollegiumGateWindow();
        _window.OnClose += Close;
        _window.Command += SendMessage;
        _window.OpenCentered();
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        if (message is GateSolutions solutions)
            _window?.SetSolutions(solutions);
        if (message is GateSpeechMessage speech)
            _window?.ShowTransmission(speech.Text);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is CollegiumGateState gate)
            _window?.Update(gate);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _window?.Close();
    }
}

public sealed class CollegiumGateWindow : DefaultWindow
{
    private static readonly ResPath BiomeIcons = new("/Textures/Imperial/Medieval/CollegiumGate/biomes.rsi");
    private static readonly Color Ink = Color.FromHex("#171720");
    private static readonly Color Panel = Color.FromHex("#262431");
    private static readonly Color Gold = Color.FromHex("#D9BA82");
    private static readonly Color Lilac = Color.FromHex("#C3ABEA");
    private static readonly Color Dim = Color.FromHex("#B3ADBC");

    private readonly ScrollContainer _radio = new() { HScrollEnabled = false, SetHeight = 62, Visible = false };
    private readonly RichTextLabel _speech = new() { HorizontalExpand = true };
    private readonly Queue<string> _lines = new();
    private readonly Label _clock;
    private readonly Label _heading;
    private readonly Label _operator;
    private readonly BoxContainer _body;
    private BoxContainer? _devices;
    private BoxContainer? _focus;
    public GateMap? Map { get; private set; }
    private CollegiumGateState? _state;
    private GateSolutions? _solutions;

    public void SetSolutions(GateSolutions solutions)
    {
        if (_solutions?.Revision == solutions.Revision && _solutions.Answers.Count == solutions.Answers.Count &&
            solutions.Answers.All(pair => _solutions.Answers.GetValueOrDefault(pair.Key) == pair.Value))
            return;
        _solutions = solutions;
        UpdateDevices();
    }
    private string? _selectedBiome;
    private NetEntity? _selectedRescue;

    public event Action<CollegiumGateMessage>? Command;

    public CollegiumGateWindow()
    {
        Title = Loc.GetString("collegium-gate-title");
        SetSize = new Vector2(875, 590);
        MinSize = new Vector2(720, 490);
        var background = Surface(Ink, Color.FromHex("#4E3D58"));
        background.VerticalExpand = true;
        Contents.AddChild(background);
        var root = Column(12);
        root.Margin = new Thickness(14);
        background.AddChild(root);

        var header = new BoxContainer { SeparationOverride = 14 };
        root.AddChild(header);
        var title = Column(3);
        title.HorizontalExpand = true;
        header.AddChild(title);
        _heading = Caption("", Gold);
        title.AddChild(_heading);
        _operator = Caption("", Dim);
        title.AddChild(_operator);
        _clock = Caption("", Lilac);
        _clock.VerticalAlignment = VAlignment.Center;
        header.AddChild(_clock);

        _radio.AddChild(_speech);
        root.AddChild(_radio);

        _body = Column(8);
        _body.VerticalExpand = true;
        root.AddChild(_body);
    }

    public void ShowTransmission(string line)
    {
        _lines.Enqueue(line);
        if (_lines.Count > 3)
            _lines.Dequeue();
        _radio.Visible = true;
        _speech.SetMessage(string.Join("\n", _lines.Reverse()), defaultColor: Gold);
    }

    private static bool IsOperator(CollegiumGateState state) =>
        state.Operator != null && state.Operator == IoCManager.Resolve<IEntityManager>()
            .GetNetEntity(IoCManager.Resolve<Robust.Client.Player.IPlayerManager>().LocalEntity);

    public void Update(CollegiumGateState state)
    {
        var previous = _state;
        _state = state;
        if (state.Phase == CollegiumGatePhase.Idle || !IsOperator(state))
            _solutions = null;
        if (Map != null)
        {
            var urgent = state.Mechanisms.OrderByDescending(m => m.Kind == GateMechanismKind.Vent).FirstOrDefault(device => device.Enabled &&
                (device.PreparedSeconds > 0 || device.RequestSeconds > 0 || device.Kind == GateMechanismKind.Vent) &&
                previous?.Mechanisms.Any(old => old.Id == device.Id && old.Enabled &&
                    (old.PreparedSeconds > 0 || old.RequestSeconds > 0 || old.Kind == GateMechanismKind.Vent)) != true);
            // Ordinary calls must not take focus from an active puzzle.
            if (urgent != null && (urgent.Kind == GateMechanismKind.Vent ||
                !state.Mechanisms.Any(m => m.Id == Map.Selected && m.Enabled && m.Puzzle != null)))
                Map.Selected = urgent.Id;
        }
        var phase = Loc.GetString("collegium-phase-" + state.Phase.ToString().ToLowerInvariant());
        _heading.Text = Loc.GetString("collegium-gate-level", ("level", state.Level), ("phase", phase));
        if (previous?.Operator != state.Operator || state.Phase == CollegiumGatePhase.Idle)
        {
            _lines.Clear();
            _radio.Visible = false;
        }
        _operator.Text = IsOperator(state) ? Loc.GetString("collegium-gate-own")
            : state.OperatorName.Length == 0 ? Loc.GetString("collegium-gate-no-operator")
            : Loc.GetString("collegium-gate-operator", ("name", state.OperatorName));
        _clock.Text = state.Phase == CollegiumGatePhase.Idle ? "" : Loc.GetString("collegium-gate-clock",
            ("minutes", (state.Seconds / 60).ToString("00")), ("seconds", (state.Seconds % 60).ToString("00")));
        if (previous == null || previous.Revision != state.Revision || previous.Phase != state.Phase || previous.Operator != state.Operator)
        {
            _selectedRescue = null;
            BuildBody();
        }
        else if (_devices != null && (previous.RemoteCharges != state.RemoteCharges || !previous.Mechanisms.SequenceEqual(state.Mechanisms) ||
            !previous.Explorers.SequenceEqual(state.Explorers)))
            UpdateDevices();

        if (Map != null)
            Map.State = state;
    }

    private void BuildBody()
    {
        _body.RemoveAllChildren();
        _devices = null;
        _focus = null;
        Map = null;
        if (_state is not { } state)
            return;

        if (state.Phase == CollegiumGatePhase.Idle)
        {
            BuildOffers(state);
            return;
        }

        if (state.Destination is { } destination)
            _body.AddChild(Caption(BiomeName(destination.Biome), Gold));

        var row = new BoxContainer { SeparationOverride = 12, VerticalExpand = true };
        _body.AddChild(row);
        var left = Column(5);
        left.HorizontalExpand = true;
        // Keep the map legend's intrinsic width out of the horizontal layout.
        var viewport = new ScrollContainer { HorizontalExpand = true, HScrollEnabled = false, VScrollEnabled = false };
        row.AddChild(viewport);
        viewport.AddChild(left);
        left.VerticalExpand = true;
        Map = new GateMap
        {
            State = state,
            MinHeight = 210,
            HorizontalExpand = true,
            VerticalExpand = true,
            MouseFilter = MouseFilterMode.Stop,
        };
        Map.SelectDevice += id =>
        {
            Map.Selected = id;
            PlayClick();
            UpdateDevices();
        };
        Map.Ping += cell => Send(GateCommand.Ping, cell: cell);
        left.AddChild(Map);
        left.AddChild(Paragraph(Loc.GetString("collegium-gate-map-hint")));

        var side = Column(7);
        var panel = Surface(Panel, Color.FromHex("#51465B"));
        panel.SetWidth = 326;
        row.AddChild(panel);
        side.Margin = new Thickness(12);
        panel.AddChild(side);
        if (IsOperator(state))
            side.AddChild(MakeButton("collegium-gate-release", () => Send(GateCommand.Release)));
        else if (state.Operator == null)
            side.AddChild(MakeButton("collegium-gate-claim", () => Send(GateCommand.Claim)));
        if (state.Phase == CollegiumGatePhase.Entry)
            side.AddChild(MakeButton("collegium-gate-enter", () => Send(GateCommand.Enter)));
        if (state.Phase == CollegiumGatePhase.Rescue)
            side.AddChild(Paragraph(Loc.GetString("collegium-gate-rescue-hint")));

        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true };
        side.AddChild(scroll);
        var details = Column(7);
        details.HorizontalExpand = true;
        scroll.AddChild(details);
        _focus = Column(5);
        details.AddChild(_focus);
        _devices = Column(5);
        details.AddChild(_devices);
        UpdateDevices();
    }

    private void BuildOffers(CollegiumGateState state)
    {
        _body.AddChild(Paragraph(Loc.GetString("collegium-gate-offer-hint")));
        if (state.Offers.Length == 0)
            return;
        if (!state.Offers.Any(offer => offer.Biome == _selectedBiome))
            _selectedBiome = state.Offers[0].Biome;

        var selectedIndex = Array.FindIndex(state.Offers, offer => offer.Biome == _selectedBiome);
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        var sprites = IoCManager.Resolve<IEntityManager>().System<SpriteSystem>();
        for (var i = 0; i < state.Offers.Length; i++)
        {
            var offer = state.Offers[i];
            var active = i == selectedIndex;
            var card = Surface(Panel, active ? Lilac : Color.FromHex("#51465B"));
            _body.AddChild(card);
            var content = new BoxContainer { SeparationOverride = 10, Margin = new Thickness(7, 4) };
            card.AddChild(content);

            content.AddChild(new TextureRect
            {
                Texture = sprites.Frame0(new SpriteSpecifier.Rsi(BiomeIcons, offer.Biome.ToLowerInvariant())),
                SetSize = new Vector2(42, 42),
                Stretch = TextureRect.StretchMode.KeepAspectCentered,
            });

            var summary = Column(2);
            summary.HorizontalExpand = true;
            summary.VerticalAlignment = VAlignment.Center;
            content.AddChild(summary);
            var name = Caption(Loc.GetString(prototypes.Index<CollegiumBiomePrototype>(offer.Biome).Name), active ? Lilac : Gold);
            name.ClipText = true;
            summary.AddChild(name);
            var stats = Caption(Loc.GetString("collegium-gate-offer-stats",
                ("danger", offer.Danger), ("rooms", offer.Size * offer.Size), ("minutes", offer.Seconds / 60)), Dim);
            stats.ClipText = true;
            summary.AddChild(stats);

            var select = MakeButton(active ? "collegium-gate-selected" : "collegium-gate-preview", () =>
            {
                _selectedBiome = offer.Biome;
                BuildBody();
            });
            select.Disabled = active;
            select.HorizontalExpand = false;
            select.VerticalAlignment = VAlignment.Center;
            select.MinWidth = 108;
            content.AddChild(select);
        }

        var selected = state.Offers[selectedIndex];
        var details = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true };
        _body.AddChild(details);
        var descriptions = Column(4);
        descriptions.HorizontalExpand = true;
        details.AddChild(descriptions);
        descriptions.AddChild(Paragraph(Loc.GetString(prototypes.Index<CollegiumBiomePrototype>(selected.Biome).Summary)));
        foreach (var modifier in selected.Modifiers)
            descriptions.AddChild(Paragraph(Loc.GetString("collegium-mod-" + modifier.ToString().ToLowerInvariant())));

        _body.AddChild(MakeButton("collegium-gate-confirm-open", () => Send(GateCommand.Open, selectedIndex)));
    }

    private void UpdateDevices()
    {
        if (_devices == null || _state is not { } state)
            return;

        _devices.RemoveAllChildren();
        _focus?.RemoveAllChildren();
        _devices.AddChild(Caption(Loc.GetString("collegium-gate-party"), Gold));
        foreach (var explorer in state.Explorers)
        {
            var text = explorer.Cell is { } room ? Loc.GetString("collegium-gate-explorer-position",
                ("name", explorer.Name), ("x", room.X + 1), ("y", room.Y + 1)) : explorer.Name;
            var name = Caption(text, explorer.Alive ? Color.White : Dim);
            name.ClipText = true;
            var member = new BoxContainer { SeparationOverride = 6 };
            name.HorizontalExpand = true;
            member.AddChild(name);
            var status = !explorer.Alive ? Loc.GetString("collegium-gate-dead")
                : explorer.Critical ? Loc.GetString("collegium-gate-crit")
                : explorer.Health is { } hp ? Loc.GetString("collegium-gate-health", ("value", hp))
                : Loc.GetString("collegium-gate-unknown");
            member.AddChild(Caption(status, !explorer.Alive ? Dim : explorer.Critical || explorer.Health <= 30
                ? Color.FromHex("#FF9187") : explorer.Health <= 60 ? Gold : Color.FromHex("#A2DFAD")));
            _devices.AddChild(member);
            if (state.Phase != CollegiumGatePhase.Rescue || !explorer.Alive)
                continue;
            if (_selectedRescue == explorer.Entity)
                _devices.AddChild(MakeButton("collegium-gate-rescue-confirm", () => Send(GateCommand.Rescue, explorer: explorer.Entity)));
            else
                _devices.AddChild(MakeButton("collegium-gate-rescue-one", () =>
                {
                    _selectedRescue = explorer.Entity;
                    UpdateDevices();
                }));
        }

        if (state.Phase is not (CollegiumGatePhase.Entry or CollegiumGatePhase.Expedition))
            return;
        if (_focus == null || Map == null)
            return;
        if (state.RemoteCharges >= 0)
            _focus.AddChild(Caption(Loc.GetString("collegium-gate-overrides", ("count", state.RemoteCharges)), Dim));

        if (state.Mechanisms.FirstOrDefault(device => device.Id == Map.Selected && device.Enabled) is not { } device)
        {
            Map.Selected = null;
            _focus.AddChild(Paragraph(Loc.GetString("collegium-gate-map-select")));
            return;
        }

        var frame = Surface(Ink, device.HazardSeconds > 0 ? Gold : Color.FromHex("#51465B"));
        _focus.AddChild(frame);
        var card = Column(5);
        card.Margin = new Thickness(8);
        frame.AddChild(card);
        var direction = device.Direction.X > 0 ? "east" : device.Direction.X < 0 ? "west"
            : device.Direction.Y > 0 ? "north" : device.Direction.Y < 0 ? "south" : "center";
        card.AddChild(Caption(GateMap.DeviceLabel(device), Gold));
        card.AddChild(Caption(Loc.GetString("collegium-gate-device-position",
            ("x", device.Cell.X + 1), ("y", device.Cell.Y + 1),
            ("direction", Loc.GetString("collegium-gate-side-" + direction))), Dim));
        if (device.RequestSeconds > 0)
            card.AddChild(Caption(Loc.GetString("collegium-gate-field-call"), Color.FromHex("#80DFFF")));
        var answer = IsOperator(state) && _solutions?.Revision == state.Revision
            ? _solutions.Answers.GetValueOrDefault(device.Id) : null;
        if (device.Kind == GateMechanismKind.Seal)
        {
            if (answer != null)
                card.AddChild(Caption(Loc.GetString("collegium-gate-field-answer", ("rune", answer)), Lilac));
            card.AddChild(Paragraph(Loc.GetString("collegium-gate-seal-help")));
        }

        if (device.Kind is GateMechanismKind.Trap or GateMechanismKind.Alarm or GateMechanismKind.Mine)
        {
            if (device.PreparedSeconds == 0 && device.HazardSeconds == 0)
            {
                card.AddChild(Paragraph(Loc.GetString("collegium-gate-prepare-help")));
                return;
            }
            if (device.PreparedSeconds > 0)
                card.AddChild(Caption(Loc.GetString("collegium-gate-ready-time", ("seconds", device.PreparedSeconds)), Gold));
            else
            {
                card.AddChild(Caption(Loc.GetString("collegium-gate-hazard-timer", ("seconds", device.HazardSeconds)), Gold));
                return;
            }
        }

        if (device.Kind == GateMechanismKind.Cipher)
        {
            if (answer != null)
            {
                card.AddChild(Caption(Loc.GetString("collegium-gate-cipher-code", ("code", answer),
                    ("count", device.CodeProgress)), Lilac));
                card.AddChild(Paragraph(Loc.GetString("collegium-gate-cipher-help")));
            }
            else
                card.AddChild(Paragraph(Loc.GetString("collegium-gate-field-operator")));
            return;
        }
        if (device.HazardSeconds > 0)
            card.AddChild(Caption(Loc.GetString(device.Poisoning ? "collegium-gate-vent-purging" : "collegium-gate-hazard-timer", ("seconds", device.HazardSeconds)),
                Color.FromHex("#F2A183")));

        if (device.PoweredSeconds > 0)
        {
            var status = device.Kind switch
            {
                GateMechanismKind.Seal => "collegium-gate-seal-time",
                GateMechanismKind.Shutter => "collegium-gate-shutter-time",
                GateMechanismKind.Arc => "collegium-gate-arc-time",
                _ => "collegium-gate-relay-powered",
            };
            card.AddChild(Caption(Loc.GetString(status, ("seconds", device.PoweredSeconds)), Lilac));
        }
        else if (device.Puzzle is { } puzzle)
            AddPuzzle(card, device.Id, puzzle);
        else
        {
            var action = device.Kind switch
            {
                GateMechanismKind.Seal => "collegium-gate-seal-charge",
                GateMechanismKind.Shutter => "collegium-gate-shutter-action",
                GateMechanismKind.Arc => "collegium-gate-arc-action",
                GateMechanismKind.Relay => "collegium-gate-relay-power",
                _ => "collegium-gate-disable",
            };
            var command = device.Kind is GateMechanismKind.Relay or GateMechanismKind.Shutter
                ? GateCommand.StartPuzzle : GateCommand.OperateDevice;
            var button = MakeButton(action, () => Send(command, device.Id));
            button.Disabled = state.RemoteCharges == 0 && device.Kind is GateMechanismKind.Trap or GateMechanismKind.Arc or GateMechanismKind.Alarm or GateMechanismKind.Mine;
            card.AddChild(button);
        }
    }

    private void AddPuzzle(BoxContainer container, int device, GatePuzzleView puzzle)
    {
        var prompt = puzzle.Kind switch
        {
            GatePuzzleKind.Sum => Loc.GetString("collegium-gate-puzzle-sum", ("first", puzzle.First), ("second", puzzle.Second)),
            GatePuzzleKind.Sequence when puzzle.PreviewSeconds > 0 => Loc.GetString("collegium-gate-puzzle-preview",
                ("sequence", string.Join("  ", puzzle.Preview.Select(symbol => PuzzleSymbol(symbol - '0'))))),
            GatePuzzleKind.Sequence => Loc.GetString("collegium-gate-puzzle-repeat", ("step", puzzle.Progress + 1)),
            _ => Loc.GetString("collegium-gate-puzzle-wire", ("symbol", PuzzleSymbol(puzzle.First)), ("step", puzzle.Progress + 1)),
        };
        container.AddChild(Paragraph(prompt));
        if (puzzle.PreviewSeconds > 0)
            return;

        var row = new BoxContainer { SeparationOverride = 4 };
        container.AddChild(row);
        int[] choices = [puzzle.A, puzzle.B, puzzle.C, puzzle.D];
        foreach (var choice in choices.Where(choice => choice > 0))
        {
            var label = puzzle.Kind == GatePuzzleKind.Sum ? choice.ToString() : PuzzleSymbol(choice);
            row.AddChild(TextButton(label, () => Send(GateCommand.SubmitPuzzle, device, ticket: puzzle.Ticket, choice: choice)));
        }
    }

    private static string PuzzleSymbol(int number) => number switch
    {
        1 => "I",
        2 => "II",
        3 => "III",
        _ => "IV",
    };

    private void Send(GateCommand command, int index = 0, NetEntity explorer = default, Vector2i cell = default,
        int ticket = 0, int choice = 0)
    {
        if (_state != null)
            Command?.Invoke(new CollegiumGateMessage(command, _state.Revision, index, explorer, cell, ticket, choice));
    }

    private static string BiomeName(string id) =>
        Loc.GetString(IoCManager.Resolve<IPrototypeManager>().Index<CollegiumBiomePrototype>(id).Name);

    private static BoxContainer Column(int gap) =>
        new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = gap };

    private static PanelContainer Surface(Color color, Color border) =>
        new() { PanelOverride = new StyleBoxFlat { BackgroundColor = color, BorderColor = border, BorderThickness = new Thickness(1) } };

    private static Label Caption(string text, Color color) => new() { Text = text, FontColorOverride = color };

    private static RichTextLabel Paragraph(string text)
    {
        var label = new RichTextLabel();
        label.SetMessage(text, defaultColor: Dim);
        return label;
    }

    private static void PlayClick() =>
        IoCManager.Resolve<IEntityManager>().System<AudioSystem>().PlayGlobal(
            new SoundPathSpecifier("/Audio/Imperial/Medieval/lockpick_next.ogg"), Filter.Local(), false,
            AudioParams.Default.WithVolume(-10));

    private static Button MakeButton(string key, Action pressed) => TextButton(Loc.GetString(key), pressed);

    private static Button TextButton(string text, Action pressed)
    {
        var button = new Button { Text = text, MinHeight = 32, HorizontalExpand = true, TextAlign = Label.AlignMode.Center };
        button.OnPressed += _ =>
        {
            PlayClick();
            pressed();
        };
        return button;
    }
}

public sealed class GateMap : Control
{
    private CollegiumGateState? _mapState;
    private readonly HashSet<Vector2i> _paired = new();
    public CollegiumGateState? State
    {
        get => _mapState;
        set
        {
            _mapState = value;
            _paired.Clear();
            if (value == null)
                return;
            var occupied = new HashSet<Vector2i>();
            foreach (var device in value.Mechanisms)
            {
                if (device.Enabled && !occupied.Add(Edge(device)))
                    _paired.Add(Edge(device));
            }
        }
    }
    public event Action<Vector2i>? Ping;
    public event Action<int>? SelectDevice;
    public int? Selected;

    private readonly Dictionary<GateMechanismKind, Texture> _icons = new();
    private readonly Font _font = new VectorFont(IoCManager.Resolve<IResourceCache>()
        .GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf"), 9);

    public GateMap()
    {
        var sprites = IoCManager.Resolve<IEntityManager>().System<SpriteSystem>();
        var path = new ResPath("/Textures/Imperial/Medieval/CollegiumGate/devices.rsi");
        foreach (var kind in Enum.GetValues<GateMechanismKind>())
        {
            var icon = kind switch
            {
                GateMechanismKind.Seal => "dial",
                GateMechanismKind.Vent => "hourglass",
                _ => kind.ToString().ToLowerInvariant(),
            };
            _icons.Add(kind, sprites.Frame0(new SpriteSpecifier.Rsi(path, icon)));
        }
    }

    internal static string DeviceLabel(GateMechanismView device) =>
        Loc.GetString("collegium-gate-device-label",
            ("name", Loc.GetString("collegium-gate-field-" + device.Kind.ToString().ToLowerInvariant())),
            ("number", device.Id + 1));

    private static Vector2i Edge(GateMechanismView device) => device.Cell * 2 + device.Direction;

    public Vector2 MarkerPosition(GateMechanismView device)
    {
        var (step, origin) = Layout(State!.Destination!.Size);
        var center = Point(Edge(device), step / 2, origin);
        if (device.Direction == Vector2i.Zero || !_paired.Contains(Edge(device)))
            return center;

        // A passage can have one door and one trap. Keep both on its axis, even when
        // the room discovered first changes which way the server describes the edge.
        var axis = device.Direction.X == 0 ? -Vector2.UnitY : Vector2.UnitX;
        var door = device.Kind is GateMechanismKind.Seal or GateMechanismKind.Shutter
            or GateMechanismKind.Cipher or GateMechanismKind.Relay;
        return center + axis * step * (door ? -1f / 6 : 1f / 6);
    }

    public UIBox2 MarkerBounds(GateMechanismView device)
    {
        var (step, _) = Layout(State!.Destination!.Size);
        var compact = device.Direction == Vector2i.Zero || _paired.Contains(Edge(device));
        return Rect(MarkerPosition(device), Math.Min(step * (compact ? 0.31f : 0.40f), 38f * UIScale));
    }

    private GateMechanismView? Hit(Vector2 mouse) => State?.Mechanisms.FirstOrDefault(device =>
        device.Enabled && MarkerBounds(device).Contains(mouse));

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        ToolTip = Hit(args.RelativePixelPosition) is { } device
            ? DeviceLabel(device)
            : null;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        handle.DrawRect(PixelSizeBox, Color.FromHex("#12151D"));
        if (State is not { Destination: { } offer } state)
            return;
        var (step, origin) = Layout(offer.Size);
        var rooms = state.Rooms.ToDictionary(room => room.Cell);
        var body = step * 0.63f;

        foreach (var room in rooms.Values)
        {
            var pos = Point(room.Cell, step, origin);
            foreach (var path in room.Passages)
            {
                var other = Point(path, step, origin);
                var halfCorridor = new Vector2(step * 0.10f, step * 0.10f);
                handle.DrawRect(new UIBox2(Vector2.Min(pos, other) - halfCorridor, Vector2.Max(pos, other) + halfCorridor),
                    Color.FromHex("#526274"));
            }
        }

        foreach (var room in rooms.Values)
        {
            var pos = Point(room.Cell, step, origin);
            var color = room.Feature switch
            {
                "entry" => Color.FromHex("#74639C"),
                "exit" => Color.FromHex("#AC8150"),
                "loot" => Color.FromHex("#4B776A"),
                _ => Color.FromHex("#3B4D60"),
            };
            handle.DrawRect(Rect(pos, body), color);
            var devices = state.Mechanisms.Where(device => device.Cell == room.Cell && device.Enabled);
            if (devices.Any())
            {
                var outline = devices.Any(device => device.HazardSeconds > 0) ? "#FF624E" : "#E19378";
                handle.DrawRect(Rect(pos, body * 0.88f), Color.FromHex(outline), false);
            }
            if (state.Ping == room.Cell)
                handle.DrawCircle(pos, body * 0.43f, Color.FromHex("#EAC56E"), false);
        }

        foreach (var group in state.Explorers.Where(explorer => explorer.Cell is { } cell && rooms.ContainsKey(cell)).GroupBy(explorer => explorer.Cell))
        {
            var pos = Point(group.Key!.Value, step, origin);
            var index = 0;
            foreach (var explorer in group)
            {
                var offset = new Vector2(index % 3 - 1, index / 3 - 1) * (step * 0.15f);
                handle.DrawCircle(pos + offset, step * 0.065f, explorer.Alive ? Color.FromHex("#DFF1DC") : Color.FromHex("#D77877"));
                index++;
            }
        }

        foreach (var device in state.Mechanisms)
        {
            if (!device.Enabled)
                continue;
            var bounds = MarkerBounds(device);
            var border = device.HazardSeconds > 0 ? "#FF5849" : device.RequestSeconds > 0 ? "#80DFFF" :
                device.PreparedSeconds > 0 || device.PoweredSeconds > 0 ? "#84E6A3" : "#D4AC64";
            handle.DrawRect(bounds, Color.FromHex("#19151D"));
            handle.DrawTextureRect(_icons[device.Kind], bounds);
            handle.DrawRect(bounds, Selected == device.Id ? Color.White : Color.FromHex(border), false);
            var number = (device.Id + 1).ToString();
            var scale = Math.Clamp(bounds.Width / 24f, 0.65f, Math.Max(0.65f, UIScale));
            var size = handle.GetDimensions(_font, number, scale);
            var corner = bounds.BottomRight - size - Vector2.One;
            handle.DrawRect(UIBox2.FromDimensions(corner, size), Color.FromHex("#19151D"));
            handle.DrawString(_font, corner, number, scale, Color.FromHex(border));
        }
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || State?.Destination is not { } offer)
            return;
        var (step, origin) = Layout(offer.Size);
        var mouse = args.PointerLocation.Position - GlobalPixelPosition;
        if (Hit(mouse) is { } device)
        {
            SelectDevice?.Invoke(device.Id);
            args.Handle();
            return;
        }
        var nearest = State.Rooms.FirstOrDefault(room => Vector2.Distance(mouse, Point(room.Cell, step, origin)) < step * 0.32f);
        if (nearest != null)
        {
            Ping?.Invoke(nearest.Cell);
            args.Handle();
        }
    }

    private (float Step, Vector2 Origin) Layout(int size)
    {
        var step = Math.Min(PixelSize.X / (size + 1.4f), PixelSize.Y / (size + 0.4f));
        return (step, (Vector2) PixelSize / 2f - new Vector2(size, 1 - size) * (step / 2f));
    }

    private static Vector2 Point(Vector2i cell, float step, Vector2 origin) =>
        origin + new Vector2(cell.X, -cell.Y) * step;

    private static UIBox2 Rect(Vector2 center, float size) =>
        UIBox2.FromDimensions(center - new Vector2(size / 2f), new Vector2(size));
}
