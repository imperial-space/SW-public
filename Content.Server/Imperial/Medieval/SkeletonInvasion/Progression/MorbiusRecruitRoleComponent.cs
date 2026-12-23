using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.SkeletonInvasion;

[RegisterComponent]
public sealed partial class MorbiusRecruitRoleComponent : Component
{
    [DataField]
    public EntProtoId SkeletonPrototype = "MedievalMobSkeletonNecroFighter";

    [ViewVariables]
    public bool Claimed;
}
