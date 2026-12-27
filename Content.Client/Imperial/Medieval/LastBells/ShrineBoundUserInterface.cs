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
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.LastBells;

public sealed class ShrineBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private ShrineWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new ShrineWindow(message => SendMessage(message));
        _window.OnClose += Close;
        _window.OpenCentered();
        SendMessage(new ShrineRequest(ShrineAction.Read, 0, 0));
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        if (message is ShrineReport report)
            _window?.Display(report);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _window?.Dispose();
        base.Dispose(disposing);
    }
}

public sealed class ShrineWindow : DefaultWindow
{
    private readonly Action<ShrineRequest> _send;
    private readonly Button[] _gods = new Button[9];
    private readonly Label _heading = new() { FontColorOverride = Color.FromHex("#F7CC86"), ClipText = true };
    private readonly RichTextLabel _clock = new() { HorizontalExpand = true };
    private readonly RichTextLabel _task = new() { HorizontalExpand = true, Margin = new Thickness(10) };
    private readonly BoxContainer _details = Column();
    private readonly PanelContainer _delivery = new()
    {
        HorizontalExpand = true,
        PanelOverride = new StyleBoxFlat(Color.FromHex("#222C2A")),
        Visible = false,
    };
    private readonly TextureRect _freight = new() { MinSize = new Vector2(32), VerticalAlignment = VAlignment.Center };
    private readonly RichTextLabel _status = new() { HorizontalExpand = true };
    private readonly RichTextLabel _destination = new() { HorizontalExpand = true };
    public ShrineDelivery? Delivery => _last?.Delivery;
    private readonly BoxContainer _gatherings = Column();
    private readonly List<RichTextLabel> _invites = new();
    private readonly BoxContainer _actions = Column();
    private ShrineReport? _last;

    private static BoxContainer Column() => new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        HorizontalExpand = true,
        SeparationOverride = 7,
    };

    public ShrineWindow(Action<ShrineRequest> send)
    {
        _send = send;
        Title = Loc.GetString("nine-title");
        SetSize = new Vector2(575, 650);
        MinSize = new Vector2(458, 420);
        var body = Column();
        body.Margin = new Thickness(12);
        Contents.AddChild(body);
        body.AddChild(_clock);
        for (var y = 0; y < 3; y++)
        {
            var row = new BoxContainer { HorizontalExpand = true, SeparationOverride = 5 };
            body.AddChild(row);
            for (var x = 0; x < 3; x++)
            {
                var i = 3 * y + x;
                var tab = _gods[i] = new Button
                {
                    Text = Loc.GetString("nine-name-" + i),
                    MinHeight = 32,
                    HorizontalExpand = true,
                    Disabled = true,
                };
                tab.OnPressed += _ => Send(ShrineAction.Browse, i);
                row.AddChild(tab);
            }
        }

        body.AddChild(_heading);
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        body.AddChild(scroll);
        var content = Column();
        scroll.AddChild(content);
        content.AddChild(_gatherings);
        content.AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat(Color.FromHex("#342B26")),
            HorizontalExpand = true,
            Children = { _task },
        });
        var shipment = new BoxContainer { Margin = new Thickness(9), HorizontalExpand = true, SeparationOverride = 10 };
        var route = Column();
        route.SeparationOverride = 3;
        route.AddChild(_status);
        route.AddChild(_destination);
        shipment.AddChild(_freight);
        shipment.AddChild(route);
        _delivery.AddChild(shipment);
        content.AddChild(_delivery);
        content.AddChild(_actions);
        content.AddChild(_details);
    }

    private void Send(ShrineAction action, int page)
    {
        if (_last != null)
            _send(new ShrineRequest(action, page, _last.Version));
    }

    private void DisplayInvitations(ShrineReport report)
    {
        var entries = report.Invitations;
        _gatherings.Visible = entries.Length != 0;
        // The countdown updates every second. Keep focus and the button under a held click.
        if (_last == null || _last.Page != report.Page ||
            !_last.Invitations.Select(i => i.Option).SequenceEqual(entries.Select(i => i.Option)))
        {
            _gatherings.DisposeAllChildren();
            _invites.Clear();
            foreach (var invitation in entries)
            {
                var panel = Column();
                panel.Margin = new Thickness(9);
                var label = new RichTextLabel { HorizontalExpand = true };
                _invites.Add(label);
                panel.AddChild(label);
                if (invitation.Option is { } option)
                {
                    var button = new Button { Text = option.Label, HorizontalExpand = true, MinHeight = 34 };
                    button.OnPressed += _ => Send(option.Action, report.Page);
                    panel.AddChild(button);
                }
                _gatherings.AddChild(new PanelContainer
                {
                    PanelOverride = new StyleBoxFlat(Color.FromHex("#23343A")),
                    HorizontalExpand = true,
                    Children = { panel },
                });
            }
        }
        for (var i = 0; i < entries.Length; i++)
            _invites[i].SetMessage(entries[i].Message, defaultColor: Color.FromHex("#BFE1DD"));
    }

    public void Display(ShrineReport report)
    {
        for (var i = 0; i < _gods.Length; i++)
            _gods[i].Disabled = report.Page == i;
        _heading.Text = report.Heading;
        DisplayInvitations(report);
        if (_last?.Clock != report.Clock)
            _clock.SetMessage(report.Clock, defaultColor: Color.FromHex("#BCCDE6"));
        if (_last?.Task != report.Task)
            _task.SetMessage(report.Task, defaultColor: Color.FromHex("#FFDB9E"));
        _delivery.Visible = report.Delivery != null;
        if (report.Delivery is { } cargo && _last?.Delivery != cargo)
        {
            var state = report.Page switch { 0 => "bags3", 3 => "bed2", _ => "bags1" };
            _freight.Texture = IoCManager.Resolve<IEntityManager>().System<SpriteSystem>().Frame0(new SpriteSpecifier.Rsi(
                new ResPath("/Textures/Imperial/Medieval/Decor/medieval_decor.rsi"), state));
            _status.SetMessage(Loc.GetString("nine-load-status", ("cargo", cargo.Cargo), ("status", cargo.Status)),
                defaultColor: cargo.Nearby ? Color.FromHex("#C1E5BA") : Color.FromHex("#FFB692"));
            _destination.SetMessage(cargo.Destination, defaultColor:
                cargo.Ready ? Color.FromHex("#C1E5BA") : Color.FromHex("#F7CC86"));
        }
        if (_last == null || !_last.Paragraphs.SequenceEqual(report.Paragraphs))
        {
            _details.DisposeAllChildren();
            foreach (var paragraph in report.Paragraphs)
            {
                var label = new RichTextLabel { HorizontalExpand = true };
                label.SetMessage(paragraph);
                _details.AddChild(label);
            }
        }
        if (_last == null || _last.Page != report.Page || !_last.Options.SequenceEqual(report.Options))
        {
            _actions.DisposeAllChildren();
            foreach (var option in report.Options)
            {
                var button = new Button { Text = option.Label, HorizontalExpand = true, MinHeight = 34 };
                button.OnPressed += _ => Send(option.Action, report.Page);
                if (option.Note == null)
                {
                    _actions.AddChild(button);
                    continue;
                }

                var entry = new BoxContainer { Margin = new Thickness(5), SeparationOverride = 10, HorizontalExpand = true };
                button.HorizontalExpand = false;
                button.MinWidth = 115;
                entry.AddChild(button);
                var note = new RichTextLabel { HorizontalExpand = true, VerticalAlignment = VAlignment.Center };
                note.SetMessage(option.Note, defaultColor: Color.FromHex("#E8DABB"));
                entry.AddChild(note);
                _actions.AddChild(new PanelContainer
                {
                    PanelOverride = new StyleBoxFlat(Color.FromHex("#2E2823")),
                    Children = { entry },
                    HorizontalExpand = true,
                });
            }
        }
        _last = report;
    }
}
