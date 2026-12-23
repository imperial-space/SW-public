using System.Numerics;
using Content.Shared.Imperial.Medieval.SkeletonInvasion;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.SkeletonInvasion.Progression;

public sealed class MorbiusGiftsClientSystem : EntitySystem
{
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly SpriteSystem _sprites = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private Label? _compass;
    private DefaultWindow? _dialog;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<MorbiusCompassEvent>(OnCompass);
        SubscribeNetworkEvent<MorbiusRecipientsEvent>(OnRecipients);
        SubscribeNetworkEvent<MorbiusOfferEvent>(OnOffer);
        SubscribeLocalEvent<SkeletonProgressionComponent, LocalPlayerDetachedEvent>(OnDetached);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (_player.LocalEntity is not { } viewer)
            return;

        var follower = HasComp<SkeletonProgressionComponent>(viewer);
        var query = EntityQueryEnumerator<MorbiusRuneComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var rune, out var sprite))
        {
            var highlight = follower && rune.HighlightUntil > _timing.CurTime;
            var visible = highlight || _transform.InRange(viewer, uid, rune.VisibilityRange);
            _sprites.LayerSetVisible((uid, sprite), 0, visible);
            _sprites.LayerSetColor((uid, sprite), 0, highlight ? Color.Gold : Color.White);
        }
    }

    private void OnCompass(MorbiusCompassEvent args)
    {
        if (_compass == null)
        {
            _compass = new Label
            {
                FontColorOverride = Color.PaleGreen,
                MouseFilter = Control.MouseFilterMode.Ignore,
            };
            _ui.StateRoot.AddChild(_compass);
            LayoutContainer.SetAnchorPreset(_compass, LayoutContainer.LayoutPreset.CenterTop);
            LayoutContainer.SetGrowHorizontal(_compass, LayoutContainer.GrowDirection.Both);
            LayoutContainer.SetMarginTop(_compass, 68);
        }

        _compass.Text = args.Text;
        _compass.Visible = args.Text.Length > 0;
    }

    private BoxContainer OpenDialog()
    {
        _dialog?.Close();
        _dialog = new DefaultWindow
        {
            Title = Loc.GetString("morbius-choose"),
            MinSize = new Vector2(310, 100),
        };
        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        var scroll = new ScrollContainer { MaxHeight = 400 };
        scroll.AddChild(list);
        _dialog.Contents.AddChild(scroll);
        _dialog.OpenCentered();
        return list;
    }

    private void OnRecipients(MorbiusRecipientsEvent args)
    {
        var list = OpenDialog();
        foreach (var (uid, name) in args.Recipients)
        {
            var button = new Button { Text = name };
            button.OnPressed += _ =>
            {
                RaiseNetworkEvent(new MorbiusChooseRecipientEvent(uid));
                _dialog?.Close();
            };
            list.AddChild(button);
        }
    }

    private void OnOffer(MorbiusOfferEvent args)
    {
        var list = OpenDialog();
        var button = new Button { Text = Loc.GetString("morbius-accept", ("name", args.Name)) };
        button.OnPressed += _ =>
        {
            RaiseNetworkEvent(new MorbiusAcceptEvent(args.Sender, args.Request));
            _dialog?.Close();
        };
        list.AddChild(button);
    }

    private void OnDetached(Entity<SkeletonProgressionComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        Clear();
    }

    private void Clear()
    {
        _compass?.Orphan();
        _compass = null;
        _dialog?.Close();
        _dialog = null;
    }

    public override void Shutdown()
    {
        Clear();
        base.Shutdown();
    }
}
