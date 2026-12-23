using System.Linq;
using Content.Client.UserInterface.Systems.Chat;
using Content.Shared.Imperial.Medieval.Plague;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Player;

namespace Content.Client.Imperial.Medieval.Plague;

public sealed class PlagueModifierSystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    private PlagueVisionOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlay = new PlagueVisionOverlay();
        _overlays.AddOverlay(_overlay);
        SubscribeNetworkEvent<PlagueSpeechBlockedMessage>(OnSpeechBlocked);
        SubscribeLocalEvent<PlagueSpeechDraftsComponent, LocalPlayerDetachedEvent>(OnDetached);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_player.LocalEntity is not { } uid || !TryComp<PlagueSpeechDraftsComponent>(uid, out var drafts))
            return;

        while (drafts.Rejected.TryPeek(out var draft))
        {
            if (GetNetEntity(uid) != draft.Source)
            {
                drafts.Rejected.Dequeue();
                continue;
            }

            var chats = _ui.GetUIController<ChatUIController>().Chats;
            var chat = chats.FirstOrDefault(c => c.VisibleInTree && c.ChatInput.Input.HasKeyboardFocus())
                ?? chats.FirstOrDefault(c => c.VisibleInTree);
            if (chat == null || !string.IsNullOrEmpty(chat.ChatInput.Input.Text))
                return;

            chat.SafelySelectChannel(draft.Channel);
            chat.ChatInput.Input.SetText(draft.Text);
            chat.ChatInput.Input.CursorPosition = draft.Text.Length;
            drafts.Rejected.Dequeue();
            return;
        }
    }

    private void OnSpeechBlocked(PlagueSpeechBlockedMessage args)
    {
        if (string.IsNullOrEmpty(args.Text) || _player.LocalEntity is not { } uid || GetNetEntity(uid) != args.Source)
            return;

        var drafts = EnsureComp<PlagueSpeechDraftsComponent>(uid);
        if (drafts.MaximumPendingDrafts <= 0 || drafts.Rejected.Any(draft => draft.MessageId == args.MessageId))
            return;

        while (drafts.Rejected.Count >= drafts.MaximumPendingDrafts)
            drafts.Rejected.Dequeue();
        drafts.Rejected.Enqueue(args);
    }

    private void OnDetached(EntityUid uid, PlagueSpeechDraftsComponent comp, LocalPlayerDetachedEvent args)
        => comp.Rejected.Clear();

    public override void Shutdown()
    {
        _overlays.RemoveOverlay(_overlay);
        base.Shutdown();
    }
}
