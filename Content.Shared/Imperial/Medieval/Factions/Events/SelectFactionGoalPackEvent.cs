using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Factions;

[Serializable, NetSerializable]
public sealed class SelectFactionGoalPackEvent : EntityEventArgs
{
    public ProtoId<FactionGoalsPackPrototype> Pack;

    public SelectFactionGoalPackEvent(ProtoId<FactionGoalsPackPrototype> pack)
    {
        Pack = pack;
    }
}
