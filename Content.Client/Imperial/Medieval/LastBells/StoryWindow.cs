using System.Linq;
using System.Numerics;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Client.Utility;
using Robust.Shared.Maths;
using Robust.Shared.Player;

namespace Content.Client.Imperial.Medieval.LastBells;

public sealed class StoryJournalSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    private StoryWindow? _window;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<StoryJournal>(OnJournal);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => _window?.Close());
    }

    private void OnJournal(StoryJournal journal)
    {
        if (_player.LocalEntity is not { } user || GetNetEntity(user) != journal.User)
            return;
        if (journal.Pages.Count == 0)
        {
            _window?.Close();
            return;
        }
        if (_window == null)
        {
            if (!journal.Open)
                return;
            _window = new StoryWindow(cmd => RaiseNetworkEvent(cmd));
            _window.OnClose += () =>
            {
                _window = null;
                if (_player.LocalEntity == user)
                    RaiseNetworkEvent(new StoryCommand(0, 0, StoryAction.Close));
            };
            _window.OpenCentered();
        }
        _window.Display(journal);
    }

    public override void Shutdown()
    {
        _window?.Dispose();
        _window = null;
        base.Shutdown();
    }
}

public sealed class StoryWindow : DefaultWindow
{
    private static readonly Color Gold = Color.FromHex("#F6D598");
    private static readonly Color Sage = Color.FromHex("#BBDEC7");
    private readonly RichTextLabel _heading = new() { HorizontalExpand = true };
    private readonly ScrollContainer _scroll = new() { VerticalExpand = true, HScrollEnabled = false };
    private readonly BoxContainer _chapters = Column();
    private readonly List<Chapter> _views = new();
    private readonly Action<StoryCommand> _send;
    private string? _previousHeading;
    private (Vector2 Position, Vector2 Size)? _beforeVisit;

    public StoryWindow(Action<StoryCommand> send)
    {
        Title = Loc.GetString("story-journal");
        SetSize = new Vector2(560, 584);
        MinSize = new Vector2(420, 334);
        _send = send;
        var body = Column();
        body.Margin = new Thickness(12);
        Contents.AddChild(body);
        body.AddChild(_heading);
        body.AddChild(_scroll);
        _scroll.AddChild(_chapters);
    }

    private static BoxContainer Column() => new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        HorizontalExpand = true,
        SeparationOverride = 6,
    };

    public void Display(StoryJournal journal)
    {
        if (journal.Visiting && _beforeVisit == null)
        {
            _beforeVisit = (Position, Size.X > 0 ? Size : new Vector2(560, 584));
            SetSize = new Vector2(420, 470);
            LayoutContainer.SetPosition(this, new Vector2(8, 24));
        }
        else if (!journal.Visiting && _beforeVisit is { } saved)
        {
            _beforeVisit = null;
            SetSize = saved.Size;
            LayoutContainer.SetPosition(this, saved.Position);
        }

        if (_previousHeading != journal.Heading)
        {
            _previousHeading = journal.Heading;
            _heading.SetMessage(journal.Heading, defaultColor: Gold);
        }
        if (!_views.Select(v => v.Id).SequenceEqual(journal.Pages.Select(c => c.Id)))
        {
            var firstChanged = _views.Count == 0 || _views[0].Id != journal.Pages[0].Id;
            _chapters.DisposeAllChildren();
            _views.Clear();
            foreach (var page in journal.Pages)
            {
                var view = new Chapter(page.Id, _send);
                _chapters.AddChild(view);
                _views.Add(view);
            }
            if (firstChanged)
                _scroll.SetScrollValue(Vector2.Zero);
        }
        for (var i = 0; i < _views.Count; i++)
            _views[i].Refresh(journal.Pages[i]);
    }

    private sealed class Chapter : PanelContainer
    {
        internal readonly int Id;
        private readonly Action<StoryCommand> _send;
        private readonly RichTextLabel _title = new() { HorizontalExpand = true };
        private readonly RichTextLabel _body = new() { HorizontalExpand = true };
        private readonly RichTextLabel _hint = new() { HorizontalExpand = true };
        private readonly BoxContainer _actions = Column();
        private StoryPage? _last;
        private Button? _pending;
        private string? _label;

        internal Chapter(int id, Action<StoryCommand> send)
        {
            Id = id;
            _send = send;
            HorizontalExpand = true;
            PanelOverride = new StyleBoxFlat(Color.FromHex(id > 0 ? "#302A29" : "#232E2C"));
            var col = Column();
            col.Margin = new Thickness(11);
            AddChild(col);
            col.AddChild(_title);
            col.AddChild(_body);
            col.AddChild(_hint);
            col.AddChild(_actions);
        }

        internal void Refresh(StoryPage page)
        {
            if (_last?.Title != page.Title)
                _title.SetMessage(page.Title, defaultColor: Gold);
            if (_last?.Body != page.Body)
            {
                _body.Visible = page.Body.Length > 0;
                _body.SetMessage(page.Body);
            }
            if (_last?.Hint != page.Hint)
            {
                _hint.Visible = page.Hint.Length > 0;
                _hint.SetMessage(page.Hint, defaultColor: Sage);
            }
            if (_last?.Revision != page.Revision || !_last.Actions.SequenceEqual(page.Actions))
            {
                _actions.DisposeAllChildren();
                _actions.Visible = page.Actions.Count > 0;
                _pending = null;
                var row = new BoxContainer { HorizontalExpand = true, SeparationOverride = 5 };
                foreach (var option in page.Actions)
                {
                    var button = new Button { HorizontalExpand = true, MinHeight = 32, Text = option.Label };
                    button.OnPressed += _ =>
                    {
                        if (_pending != null && _pending != button)
                            _pending.Text = _label;
                        if (_pending != button && option.Action is StoryAction.Redraw or StoryAction.Inherit or
                            StoryAction.DeliverWest or StoryAction.DeliverEast or StoryAction.Recover or
                            StoryAction.Awaken or StoryAction.Install or StoryAction.Invoke or StoryAction.Dismiss or
                            StoryAction.Relocate or StoryAction.TellInn or StoryAction.TakeDressing)
                        {
                            _pending = button;
                            _label = option.Label;
                            button.Text = Loc.GetString("story-confirm");
                            return;
                        }
                        _pending = null;
                        button.Text = option.Label;
                        _send(new StoryCommand(page.Id, page.Revision, option.Action));
                    };
                    if (option.Action is StoryAction.First or StoryAction.Second or StoryAction.Third)
                    {
                        if (row.Parent == null)
                            _actions.AddChild(row);
                        row.AddChild(button);
                    }
                    else
                        _actions.AddChild(button);
                }
                if (row.Parent == null)
                    row.Dispose();
            }
            _last = page;
        }
    }
}
