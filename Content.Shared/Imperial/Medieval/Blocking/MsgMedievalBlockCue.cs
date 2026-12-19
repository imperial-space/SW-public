using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Blocking;

/// <summary>Server-accepted activation for clients whose combat presentation is still behind this tick.</summary>
public sealed class MsgMedievalBlockCue : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.EntityEvent;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableUnordered;

    public NetEntity Defender;
    public NetEntity Item;
    public TimeSpan Start;
    public TimeSpan End;
    public TimeSpan PublishedAt;
    public bool Hasty;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Defender = new NetEntity(buffer.ReadInt32());
        Item = new NetEntity(buffer.ReadInt32());
        Start = TimeSpan.FromTicks(buffer.ReadInt64());
        End = TimeSpan.FromTicks(buffer.ReadInt64());
        PublishedAt = TimeSpan.FromTicks(buffer.ReadInt64());
        Hasty = buffer.ReadBoolean();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Defender.Id);
        buffer.Write(Item.Id);
        buffer.Write(Start.Ticks);
        buffer.Write(End.Ticks);
        buffer.Write(PublishedAt.Ticks);
        buffer.Write(Hasty);
    }
}
