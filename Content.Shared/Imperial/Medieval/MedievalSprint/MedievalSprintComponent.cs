using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Sprint;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MedievalSprintComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan StaminaGainPeriod = TimeSpan.FromSeconds(0.1);

    [DataField, AutoNetworkedField]
    public float StaminaDamage = 0.75f;

    [DataField, AutoNetworkedField]
    public float ExhaustionThreshold = 20f;

    [DataField, AutoNetworkedField]
    public float ExhaustionRecoveryThreshold = 25f;

    [DataField, AutoNetworkedField]
    public TimeSpan SprintAccelerationTime = TimeSpan.FromSeconds(0.15);

    [DataField, AutoNetworkedField]
    public TimeSpan SprintDecelerationTime = TimeSpan.FromSeconds(0.1);

    // Paid movement time, not a wall-clock deadline. Preserve unused time on
    // release so short bursts cannot evade payment or be charged twice.
    [ViewVariables, AutoNetworkedField]
    public double SprintCreditSeconds;

    [ViewVariables, AutoNetworkedField]
    public bool Exhausted;

    // 0 = normal movement speed, 1 = full sprint speed.
    [ViewVariables, AutoNetworkedField]
    public double SprintProgress;

    // A continuous sprint session. Brief loss of velocity does not end it.
    [ViewVariables, AutoNetworkedField]
    public bool Sprinting;
}
