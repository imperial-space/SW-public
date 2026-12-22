using System;
using System.Collections.Generic;
using System.Linq;
using Content.Client.UserInterface.Systems.Chat;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Shared.Imperial.Medieval.Telepathy;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.Client.Imperial.Medieval.Telepathy;

public sealed class MedievalTelepathyClientSystem : EntitySystem
{
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;

    private readonly Dictionary<ChatBox, ChatBoxHandlers> _chatBoxHandlers = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var chatController = _ui.GetUIController<ChatUIController>();
        foreach (var chatBox in chatController.Chats)
        {
            if (!_chatBoxHandlers.ContainsKey(chatBox))
                RegisterChatBox(chatBox);

            UpdateSelectedChannel(chatBox);
        }

        foreach (var chatBox in _chatBoxHandlers.Keys
                     .Where(chatBox => !chatController.Chats.Contains(chatBox))
                     .ToList())
        {
            UnregisterChatBox(chatBox);
        }
    }

    public override void Shutdown()
    {
        foreach (var chatBox in _chatBoxHandlers.Keys.ToList())
        {
            UnregisterChatBox(chatBox);
        }

        base.Shutdown();
    }

    private void RegisterChatBox(ChatBox chatBox)
    {
        Action<GUIBoundKeyEventArgs> submit = args => OnChatKeyBindDown(chatBox, args);
        Action<LineEdit.LineEditEventArgs> textChanged = _ => UpdateSelectedChannel(chatBox);
        _chatBoxHandlers.Add(chatBox, new ChatBoxHandlers(submit, textChanged));
        chatBox.ChatInput.Input.OnKeyBindDown += submit;
        chatBox.ChatInput.Input.OnTextChanged += textChanged;
    }

    private void UnregisterChatBox(ChatBox chatBox)
    {
        if (!_chatBoxHandlers.Remove(chatBox, out var handlers))
            return;

        chatBox.ChatInput.Input.OnKeyBindDown -= handlers.Submit;
        chatBox.ChatInput.Input.OnTextChanged -= handlers.TextChanged;
    }

    private void OnChatKeyBindDown(ChatBox chatBox, GUIBoundKeyEventArgs args)
    {
        var input = chatBox.ChatInput.Input.Text;
        if (args.Function != EngineKeyFunctions.TextSubmit ||
            !TryMatchChannel(input, out var channel, out var message))
        {
            return;
        }

        chatBox.ChatInput.Input.Clear();
        chatBox.ChatInput.Input.ReleaseKeyboardFocus();
        args.Handle();

        if (string.IsNullOrWhiteSpace(message))
            return;

        var chatController = _ui.GetUIController<ChatUIController>();
        input = input.Trim();
        if (input.Length > chatController.MaxMessageLength)
        {
            var warning = Loc.GetString(
                "chat-manager-max-message-length",
                ("maxMessageLength", chatController.MaxMessageLength));
            chatBox.AddLine(warning, Color.Orange);
            return;
        }

        RaiseNetworkEvent(new MedievalTelepathyChatMessageEvent(channel.ID, input));
    }

    private void UpdateSelectedChannel(ChatBox chatBox)
    {
        if (!TryMatchChannel(chatBox.ChatInput.Input.Text, out var channel, out _))
            return;

        chatBox.ChatInput.ChannelSelector.Text = Loc.GetString(channel.ChannelName);
        chatBox.ChatInput.ChannelSelector.Modulate = channel.ChatColor;
    }

    private bool TryMatchChannel(
        string text,
        out MedievalTelepathyChannelPrototype matchedChannel,
        out string message)
    {
        matchedChannel = default!;
        message = string.Empty;

        if (_player.LocalEntity is not { Valid: true } entity ||
            !TryComp<MedievalTelepathyComponent>(entity, out var telepathy) ||
            telepathy.Channels.Count == 0)
        {
            return false;
        }

        var trimmed = text.TrimStart();
        string? bestPrefix = null;
        MedievalTelepathyChannelPrototype? bestChannel = null;

        foreach (var channelId in telepathy.Channels)
        {
            if (!_prototype.TryIndex(channelId, out var proto))
                continue;

            foreach (var prefix in proto.Prefixes)
            {
                if (string.IsNullOrEmpty(prefix) ||
                    !trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (bestPrefix == null || prefix.Length > bestPrefix.Length)
                {
                    bestPrefix = prefix;
                    bestChannel = proto;
                }
            }
        }

        if (bestPrefix == null || bestChannel == null)
            return false;

        matchedChannel = bestChannel;
        message = trimmed[bestPrefix.Length..].TrimStart();
        return true;
    }

    private sealed record ChatBoxHandlers(
        Action<GUIBoundKeyEventArgs> Submit,
        Action<LineEdit.LineEditEventArgs> TextChanged);
}
