using System.Linq;
using Content.Shared.Chat;

namespace Content.Client.UserInterface.Systems.Chat;

public sealed partial class ChatUIController
{
    public string GetChatMessage()
    {
        if (_chats.FirstOrDefault()?.ChatInput.ChannelSelector.SelectedChannel != ChatSelectChannel.Local)
            return string.Empty;

        return _chats.FirstOrDefault()?.ChatInput.Input.Text ?? string.Empty;
    }
}
