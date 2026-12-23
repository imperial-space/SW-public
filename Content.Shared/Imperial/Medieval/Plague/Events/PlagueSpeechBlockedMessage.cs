using Content.Shared.Chat;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Plague;

[Serializable, NetSerializable]
public sealed class PlagueSpeechBlockedMessage : EntityEventArgs
{
    public Guid MessageId;
    public NetEntity Source;
    public string Text;
    public ChatSelectChannel Channel;

    public PlagueSpeechBlockedMessage(Guid messageId, NetEntity source, string text, ChatSelectChannel channel)
    {
        MessageId = messageId;
        Source = source;
        Text = text;
        Channel = channel;
    }
}
