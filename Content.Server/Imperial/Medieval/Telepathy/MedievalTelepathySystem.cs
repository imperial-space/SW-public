using System;
using System.Globalization;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Ghost;
using Content.Shared.Imperial.Medieval.Telepathy;
using Content.Shared.Players;
using Content.Shared.Players.RateLimiting;
using Content.Shared.Polymorph;
using Robust.Shared.Configuration;
using Robust.Shared.Localization;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.Telepathy;

public sealed class MedievalTelepathySystem : EntitySystem
{
    [Dependency] private readonly IAdminLogManager _adminLogger = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly ChatSystem _chatSystem = default!;
    [Dependency] private readonly IConfigurationManager _configuration = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalTelepathyComponent, PolymorphedEvent>(OnPolymorphed);
        SubscribeNetworkEvent<MedievalTelepathyChatMessageEvent>(OnTelepathyMessage);
    }

    public void AddChannel(EntityUid uid, ProtoId<MedievalTelepathyChannelPrototype> channelId)
    {
        if (TerminatingOrDeleted(uid))
            return;

        var comp = EnsureComp<MedievalTelepathyComponent>(uid);
        if (comp.Channels.Add(channelId))
            Dirty(uid, comp);
    }

    public void RemoveChannel(EntityUid uid, ProtoId<MedievalTelepathyChannelPrototype> channelId)
    {
        if (!TryComp<MedievalTelepathyComponent>(uid, out var comp))
            return;

        if (comp.Channels.Remove(channelId))
            Dirty(uid, comp);
    }

    public bool HasChannel(EntityUid uid, ProtoId<MedievalTelepathyChannelPrototype> channelId)
    {
        return TryComp<MedievalTelepathyComponent>(uid, out var comp) && comp.Channels.Contains(channelId);
    }

    private void OnPolymorphed(Entity<MedievalTelepathyComponent> ent, ref PolymorphedEvent args)
    {
        if (!ent.Comp.TransferOnPolymorph || ent.Comp.Channels.Count == 0 || TerminatingOrDeleted(args.NewEntity))
            return;

        var targetComp = EnsureComp<MedievalTelepathyComponent>(args.NewEntity);
        var changed = false;

        foreach (var channel in ent.Comp.Channels)
        {
            if (targetComp.Channels.Add(channel))
                changed = true;
        }

        if (changed)
            Dirty(args.NewEntity, targetComp);
    }

    private void OnTelepathyMessage(MedievalTelepathyChatMessageEvent args, EntitySessionEventArgs eventArgs)
    {
        var player = eventArgs.SenderSession;
        if (player.AttachedEntity is not { Valid: true } source ||
            player.ContentData()?.Mind == null ||
            !TryComp<MedievalTelepathyComponent>(source, out var telepathy) ||
            !telepathy.Channels.Contains(args.ChannelId) ||
            !_prototype.TryIndex(args.ChannelId, out var channelProto))
        {
            return;
        }

        if (_chat.HandleRateLimit(player) != RateLimitStatus.Allowed ||
            _chat.MessageCharacterLimit(player, args.Message))
        {
            return;
        }

        var raw = args.Message.TrimStart();
        string? matchedPrefix = null;
        foreach (var prefix in channelProto.Prefixes)
        {
            if (!string.IsNullOrEmpty(prefix) &&
                raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                (matchedPrefix == null || prefix.Length > matchedPrefix.Length))
            {
                matchedPrefix = prefix;
            }
        }

        if (matchedPrefix == null)
            return;

        raw = raw[matchedPrefix.Length..].TrimStart();
        if (string.IsNullOrWhiteSpace(raw))
            return;

        var culture = CultureInfo.CurrentCulture;
        var capitalizeTheWordI = (!culture.IsNeutralCulture && culture.Parent.Name == "en") ||
                                 (culture.IsNeutralCulture && culture.Name == "en");

        var message = _chatSystem.SanitizeInGameICMessage(
            source,
            raw,
            out _,
            punctuate: _configuration.GetCVar(CCVars.ChatPunctuation),
            capitalizeTheWordI: capitalizeTheWordI);

        if (string.IsNullOrWhiteSpace(message))
            return;

        var recipients = Filter.Empty();
        var addedPlayers = new HashSet<ICommonSession>();
        var query = EntityQueryEnumerator<MedievalTelepathyComponent, ActorComponent>();
        while (query.MoveNext(out var targetUid, out var targetComp, out var actor))
        {
            if (TerminatingOrDeleted(targetUid) || !targetComp.Channels.Contains(args.ChannelId))
                continue;

            if (addedPlayers.Add(actor.PlayerSession))
                recipients.AddPlayer(actor.PlayerSession);
        }

        var ghostQuery = EntityQueryEnumerator<GhostHearingComponent, ActorComponent>();
        while (ghostQuery.MoveNext(out var ghostUid, out _, out var actor))
        {
            if (TerminatingOrDeleted(ghostUid))
                continue;

            if (addedPlayers.Add(actor.PlayerSession))
                recipients.AddPlayer(actor.PlayerSession);
        }

        var escapedMessage = FormattedMessage.EscapeText(message);
        var channelName = Loc.GetString(channelProto.ChannelName);
        string wrappedMessage;

        if (channelProto.Anonymous)
        {
            wrappedMessage = Loc.GetString(
                channelProto.AnonymousWrapMessage,
                ("channel", $"\\[{channelName}\\]"),
                ("message", escapedMessage));
        }
        else
        {
            var escapedName = FormattedMessage.EscapeText(Name(source));
            wrappedMessage = Loc.GetString(
                channelProto.WrapMessage,
                ("channel", $"\\[{channelName}\\]"),
                ("name", escapedName),
                ("message", escapedMessage));
        }

        wrappedMessage = $"[color={channelProto.ChatColor.ToHex()}]{wrappedMessage}[/color]";

        _chat.ChatMessageToManyFiltered(
            recipients,
            ChatChannel.Radio,
            message,
            wrappedMessage,
            channelProto.Anonymous ? EntityUid.Invalid : source,
            false,
            true,
            channelProto.ChatColor);

        _adminLogger.Add(
            LogType.Chat,
            LogImpact.Low,
            $"Telepathy message from {ToPrettyString(source):user} on {channelName}: {message}");
    }
}
