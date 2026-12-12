using System;
using System.Collections.Generic;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Telepathy;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MedievalTelepathyComponent : Component
{
    [DataField, AutoNetworkedField]
    public HashSet<ProtoId<MedievalTelepathyChannelPrototype>> Channels = new();

    [DataField, AutoNetworkedField]
    public bool TransferOnPolymorph = true;
}

[Serializable, NetSerializable]
public sealed class MedievalTelepathyChatMessageEvent : EntityEventArgs
{
    public ProtoId<MedievalTelepathyChannelPrototype> ChannelId;
    public string Message = string.Empty;

    public MedievalTelepathyChatMessageEvent(ProtoId<MedievalTelepathyChannelPrototype> channelId, string message)
    {
        ChannelId = channelId;
        Message = message;
    }

    public MedievalTelepathyChatMessageEvent()
    {
    }
}
