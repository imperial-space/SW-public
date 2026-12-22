using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.NPCCombat;

[RegisterComponent]
public sealed partial class NpcTacticsComponent : Component
{
    [DataField] public ProtoId<NpcEngagementPresetPrototype> Engagement = "Standard";
    [DataField] public ProtoId<NpcRetreatPresetPrototype> Retreat = "None";
    [DataField] public ProtoId<NpcRetreatDistancePresetPrototype> RetreatDistance = "Medium";
    [DataField] public float? RetreatDistanceOverride;
    [DataField] public ProtoId<NpcFlankingPresetPrototype> Flanking = "None";
    [DataField] public bool MaintainDistance;

    [DataField] public TimeSpan FlankingDuration = TimeSpan.FromSeconds(1);
    [DataField] public float FlankingMinimumAngle = 60f;
    [DataField] public float FlankingMaximumAngle = 120f;
    [DataField] public float ShieldFlankingChanceBonus = 0.15f;

    [DataField] public TimeSpan TargetReevaluationInterval = TimeSpan.FromSeconds(1);
    [DataField] public float TargetSwitchScoreMultiplier = 1.25f;

    [DataField] public bool PrioritizeHighPoise = true;
    [DataField] public int PoisePriorityThreshold = 50;
    [DataField] public float PoisePriorityPerPoint = 0.005f;
    [DataField] public float MaximumPoisePriorityMultiplier = 1.5f;

    internal TimeSpan NextTargetEvaluation;
    internal (EntityUid Weapon, uint Attack)? LastRecovery;
    internal EntityUid? MovementTarget;
    internal EntityCoordinates? ManeuverDestination;
    internal TimeSpan ManeuverEnds;
    internal (Vector2 TargetPosition, Vector2 Direction, float MaximumDistance)? RetreatStart;
    internal bool ConsideredFlank;
}
