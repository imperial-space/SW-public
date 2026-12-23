using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.GameTicking.Rules;

[RegisterComponent]
public sealed partial class MedievalPlagueRuleComponent : Component
{
    [DataField]
    public EntProtoId GhostRolePrototype = "MedievalMobPlagueGhostRole";

    [DataField]
    public int TargetGhostCount;

    [ViewVariables(VVAccess.ReadWrite)]
    public bool SentGhosts = false;
}
