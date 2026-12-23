using Content.Shared.Imperial.Medieval.Factions.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.BoneCradle;

[RegisterComponent]
public sealed partial class BoneCradleComponent : Component
{
    [DataField]
    public ProtoId<MedievalFactionPrototype> FollowerFaction = "BoneCradleMorbius";

    [DataField]
    public ProtoId<MedievalFactionPrototype> OpponentFaction = "BoneCradleOpponents";
}
