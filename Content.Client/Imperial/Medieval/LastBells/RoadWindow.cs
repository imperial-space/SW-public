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

public sealed class RoadContractSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    private RoadWindow? _window;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<RoadReport>(OnReport);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => _window?.Close());
    }

    private void OnReport(RoadReport report)
    {
        if (_player.LocalEntity is not { } user || GetNetEntity(user) != report.User)
            return;
        if (_window == null)
        {
            if (!report.Open)
                return;
            _window = new RoadWindow(cmd => RaiseNetworkEvent(cmd));
            _window.OnClose += () =>
            {
                _window = null;
                if (_player.LocalEntity == user)
                    RaiseNetworkEvent(new RoadCommand(0, 0, RoadAction.Close));
            };
            _window.OpenCentered();
        }
        _window.Display(report);
    }

    public override void Shutdown()
    {
        _window?.Dispose();
        _window = null;
        base.Shutdown();
    }
}

public sealed class RoadWindow : DefaultWindow
{
    private static readonly Color Gold = Color.FromHex("#F0CD90");
    private readonly BoxContainer _cards = Column();
    private readonly Button _claim = new() { MinHeight = 34, HorizontalExpand = true };
    private readonly RichTextLabel _log = TextLine();
    private readonly RichTextLabel _empty = TextLine();
    private readonly Action<RoadCommand> _send;
    private readonly List<Card> _views = new();
    private string? _history;

    public RoadWindow(Action<RoadCommand> send)
    {
        _send = send;
        Title = Loc.GetString("road-title");
        SetSize = new Vector2(620, 560);
        MinSize = new Vector2(480, 370);
        var body = Column();
        body.Margin = new Thickness(12);
        Contents.AddChild(body);
        var intro = TextLine();
        intro.SetMessage(Loc.GetString("road-intro"), defaultColor: Gold);
        body.AddChild(intro);
        _claim.OnPressed += _ => send(new RoadCommand(0, 0, RoadAction.Claim));
        body.AddChild(_claim);
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        var inner = Column();
        scroll.AddChild(inner);
        body.AddChild(scroll);
        _empty.SetMessage(Loc.GetString("road-quiet"));
        inner.AddChild(_empty);
        inner.AddChild(_cards);
        inner.AddChild(_log);
    }

    private static BoxContainer Column() => new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        HorizontalExpand = true,
        SeparationOverride = 7,
    };

    private static RichTextLabel TextLine() => new() { HorizontalExpand = true };

    public void Display(RoadReport report)
    {
        _claim.Visible = report.Balance > 0;
        _claim.Text = Loc.GetString("road-claim", ("amount", report.Balance));
        _empty.Visible = report.Cards.Count == 0;
        if (_history != report.History)
        {
            _history = report.History;
            _log.SetMessage(_history);
        }

        if (!_views.Select(v => v.Id).SequenceEqual(report.Cards.Select(c => c.Id)))
        {
            _cards.DisposeAllChildren();
            _views.Clear();
            foreach (var card in report.Cards)
            {
                var view = new Card(card.Id, _send);
                _views.Add(view);
                _cards.AddChild(view);
            }
        }
        for (var i = 0; i < _views.Count; i++)
            _views[i].Display(report.Cards[i]);
    }

    private sealed class Card : PanelContainer
    {
        public readonly int Id;
        private readonly Action<RoadCommand> _send;
        private readonly BoxContainer _buttons = Column();
        private readonly RichTextLabel _title = TextLine(), _brief = TextLine(), _terms = TextLine(),
            _hint = TextLine(), _ledger = TextLine();
        private RoadCard? _last;
        private Button? _pending;
        private string? _original;

        public Card(int id, Action<RoadCommand> send)
        {
            Id = id;
            _send = send;
            HorizontalExpand = true;
            PanelOverride = new StyleBoxFlat(Color.FromHex("#25242A"));
            var body = Column();
            body.Margin = new Thickness(12);
            AddChild(body);
            body.AddChild(_title);
            body.AddChild(_brief);
            body.AddChild(_hint);
            body.AddChild(_terms);
            body.AddChild(_ledger);
            body.AddChild(_buttons);
        }

        public void Display(RoadCard card)
        {
            if (_last == null)
                _title.SetMessage(Loc.GetString("road-heading", ("title", card.Title), ("goods", card.Goods)), defaultColor: Gold);
            if (_last?.Brief != card.Brief)
                _brief.SetMessage(card.Brief);
            if (_last?.Hint != card.Hint)
                _hint.SetMessage(card.Hint, defaultColor: Color.FromHex("#B9D2BC"));
            if (_last?.Contract != card.Contract)
                _terms.SetMessage(card.Contract, defaultColor: Gold);
            if (_last?.Ledger != card.Ledger)
                _ledger.SetMessage(card.Ledger);
            if (_last?.Revision != card.Revision || !_last.Actions.SequenceEqual(card.Actions))
            {
                _buttons.DisposeAllChildren();
                _pending = null;
                foreach (var (action, label) in card.Actions)
                {
                    var button = new Button { Text = label, MinHeight = 32, HorizontalExpand = true };
                    button.OnPressed += _ =>
                    {
                        if (_pending != null && _pending != button)
                            _pending.Text = _original;
                        if (action is not (RoadAction.Guide or RoadAction.Join) && _pending != button)
                        {
                            _pending = button;
                            _original = label;
                            button.Text = Loc.GetString("road-confirm", ("action", label));
                            return;
                        }
                        button.Text = label;
                        _pending = null;
                        _send(new RoadCommand(card.Id, card.Revision, action));
                    };
                    _buttons.AddChild(button);
                }
            }
            _last = card;
        }
    }
}
