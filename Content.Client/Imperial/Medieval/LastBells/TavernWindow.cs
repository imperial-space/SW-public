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

public sealed class TavernJournalSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    private TavernWindow? _window;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<TavernJournal>(OnJournal);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => _window?.Close());
    }

    private void OnJournal(TavernJournal journal)
    {
        if (_player.LocalEntity is not { } user || GetNetEntity(user) != journal.User)
            return;
        if (journal.Cards.Count == 0)
        {
            _window?.Close();
            return;
        }
        if (_window == null)
        {
            if (!journal.Open)
                return;
            var window = _window = new TavernWindow(cmd => RaiseNetworkEvent(cmd));
            window.OnClose += () =>
            {
                _window = null;
                if (_player.LocalEntity == user)
                    RaiseNetworkEvent(new TavernCommand(window.Source, 0, 0, TavernAction.Close));
            };
            window.OpenCentered();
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

public sealed class TavernWindow : DefaultWindow
{
    private static readonly Color Gold = Color.FromHex("#F3CF91");
    private static readonly Color Sage = Color.FromHex("#B5DCBD");
    private readonly BoxContainer _entries = Column();
    private readonly RichTextLabel _heading = new() { HorizontalExpand = true };
    private readonly Action<TavernCommand> _send;
    private readonly List<Entry> _views = new();
    public NetEntity Source { get; private set; }

    public TavernWindow(Action<TavernCommand> send)
    {
        _send = send;
        Title = Loc.GetString("tavern-title");
        SetSize = new Vector2(586, 546);
        MinSize = new Vector2(450, 340);
        var body = Column();
        body.Margin = new Thickness(12);
        Contents.AddChild(body);
        body.AddChild(_heading);
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        scroll.AddChild(_entries);
        body.AddChild(scroll);
    }

    private static BoxContainer Column() => new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        HorizontalExpand = true,
        SeparationOverride = 7,
    };

    public void Display(TavernJournal journal)
    {
        _heading.SetMessage(journal.Heading, defaultColor: Gold);
        if (Source != journal.Source || !_views.Select(v => v.Id).SequenceEqual(journal.Cards.Select(c => c.Id)))
        {
            Source = journal.Source;
            _entries.DisposeAllChildren();
            _views.Clear();
            foreach (var card in journal.Cards)
            {
                var view = new Entry(card.Id, Source, _send);
                _entries.AddChild(view);
                _views.Add(view);
            }
        }
        for (var i = 0; i < _views.Count; i++)
            _views[i].Refresh(journal.Cards[i]);
    }

    private sealed class Entry : PanelContainer
    {
        public readonly int Id;
        private readonly NetEntity _source;
        private readonly Action<TavernCommand> _send;
        private readonly RichTextLabel _title = new() { HorizontalExpand = true };
        private readonly RichTextLabel _body = new() { HorizontalExpand = true };
        private readonly RichTextLabel _state = new() { HorizontalExpand = true };
        private readonly BoxContainer _actions = Column();
        private TavernCard? _last;

        public Entry(int id, NetEntity source, Action<TavernCommand> send)
        {
            Id = id;
            _source = source;
            _send = send;
            HorizontalExpand = true;
            PanelOverride = new StyleBoxFlat(Color.FromHex(id == 0 ? "#262F2A" : "#302B2A"));
            var body = Column();
            body.Margin = new Thickness(12);
            AddChild(body);
            body.AddChild(_title);
            body.AddChild(_body);
            body.AddChild(_state);
            body.AddChild(_actions);
        }

        public void Refresh(TavernCard card)
        {
            if (_last?.Title != card.Title)
                _title.SetMessage(card.Title, defaultColor: Gold);
            if (_last?.Body != card.Body)
                _body.SetMessage(card.Body);
            if (_last?.Status != card.Status)
            {
                _state.Visible = card.Status.Length > 0;
                _state.SetMessage(card.Status, defaultColor: Sage);
            }
            if (_last?.Revision != card.Revision || !_last.Options.SequenceEqual(card.Options))
            {
                _actions.DisposeAllChildren();
                _actions.Visible = card.Options.Count != 0;
                foreach (var option in card.Options)
                {
                    var button = new Button { Text = option.Label, MinHeight = 32, HorizontalExpand = true };
                    var pending = false;
                    button.OnPressed += _ =>
                    {
                        if (!pending && option.Action is TavernAction.Abandon or TavernAction.Cancel or
                            TavernAction.Stake or TavernAction.Equip or TavernAction.Table or TavernAction.Kitchen)
                        {
                            pending = true;
                            button.Text = Loc.GetString("tavern-confirm", ("action", option.Label));
                            return;
                        }
                        pending = false;
                        button.Text = option.Label;
                        _send(new TavernCommand(_source, card.Id, card.Revision, option.Action, option.Guest));
                    };
                    _actions.AddChild(button);
                }
            }
            _last = card;
        }
    }
}
