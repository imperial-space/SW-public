using Content.Shared.Alert;
using Robust.Shared.GameStates;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Dash;

/// <summary>
/// Allows an entity to perform a directional dash movement using <see cref="MedievalDashSystem"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MedievalDashComponent : Component
{
    /// <summary>
    /// Base force of the dash impulse.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Force = 770.0f;

    /// <summary>
    /// Base stamina cost consumed when dashing.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float StaminaDamage = 15f;

    /// <summary>
    /// Base cooldown between dashes.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float DashReloadTime = 2f;

    /// <summary>
    /// Body statuses required to initiate a dash.
    /// </summary>
    [DataField]
    public HashSet<BodyStatus> RequiredBodyStatus = new() { BodyStatus.OnGround };

    [ViewVariables, AutoNetworkedField]
    public bool IsDashing;

    [ViewVariables, AutoNetworkedField]
    public TimeSpan NextDash = TimeSpan.Zero;

    [ViewVariables, AutoNetworkedField]
    public TimeSpan DashEndTime = TimeSpan.Zero;

    [ViewVariables, AutoNetworkedField]
    public GameTick DashButtonPressedTick;

    /// <summary>
    /// Transient flag set during pre-solve physics clamping and consumed post-solve.
    /// </summary>
    [ViewVariables]
    public bool StoppedByObstacle;

    [DataField, AutoNetworkedField]
    public ProtoId<AlertPrototype> DashAlert = "MedievalAlertDash";
}
