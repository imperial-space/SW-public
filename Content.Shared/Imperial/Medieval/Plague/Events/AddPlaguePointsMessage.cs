using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Plague;

[Serializable, NetSerializable]
public sealed partial class AddPlaguePointsMessage : EntityEventArgs
{
    public readonly ProtoId<MedievalPlagueSymptomPrototype> Proto;
    public readonly int Points;
    public AddPlaguePointsMessage(ProtoId<MedievalPlagueSymptomPrototype> proto, int points)
    {
        Proto = proto;
        Points = points;
    }
}
