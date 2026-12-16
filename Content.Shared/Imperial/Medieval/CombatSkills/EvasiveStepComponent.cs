using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class EvasiveStepComponent : Component
{
    [DataField, AutoNetworkedField] public float[] StaminaCosts = [8f, 12f, 16f];
    [DataField, AutoNetworkedField] public float MaxDistance = 2f;
    [DataField, AutoNetworkedField] public float DashDuration = 0.2f;
    [DataField, AutoNetworkedField] public float ActivationInterval = 0.3f;
    [DataField, AutoNetworkedField] public float ActivationWindow = 4f;
    [DataField, AutoNetworkedField] public float Cooldown = 8f;
    [DataField, AutoNetworkedField] public float FeintPauseExtension = 1f;
    [DataField, AutoNetworkedField] public float DamageBonusPerDash = 0.25f;

    [AutoNetworkedField] public EntityUid? SequenceOwner;
    [AutoNetworkedField] public int Used;
    [AutoNetworkedField, AutoPausedField] public TimeSpan WindowEnd;
    [AutoNetworkedField, AutoPausedField] public TimeSpan NextUse;
}

/// <summary>Predicted actor motion, independent of the item's activation and cooldown state.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class EvasiveDashMotionComponent : Component
{
    [AutoNetworkedField] public bool Active;
    [AutoNetworkedField] public EntityUid Weapon;
    [AutoNetworkedField] public EntityUid Parent;
    [AutoNetworkedField] public Vector2 Start;
    [AutoNetworkedField] public Vector2 Direction;
    [AutoNetworkedField] public float Distance;
    [AutoNetworkedField] public float Speed;
    [AutoNetworkedField] public float RemainingSeconds;
    [AutoNetworkedField] public Vector2 LastPosition;
    [AutoNetworkedField] public float ExpectedTravel;
}
