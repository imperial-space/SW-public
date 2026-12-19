using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Predicted actor motion, independent of the item's activation and cooldown state.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SkillMovementComponent : Component
{
    [AutoNetworkedField] public bool Active;
    [AutoNetworkedField] public EntityUid Source;
    [AutoNetworkedField] public EntProtoId? SkillId;
    [AutoNetworkedField] public SkillMovementFlags Flags;
    [AutoNetworkedField] public EntityUid Parent;
    [AutoNetworkedField] public Vector2 Start;
    [AutoNetworkedField] public Vector2 Direction;
    [AutoNetworkedField] public float Distance;
    [AutoNetworkedField] public float Speed;
    [AutoNetworkedField] public float RemainingSeconds;
    [AutoNetworkedField] public Vector2 LastPosition;
    [AutoNetworkedField] public float ExpectedTravel;
}
