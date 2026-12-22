using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Periodically makes the third-phase ifrit boss stop firing for a rest period.
/// </summary>
[RegisterComponent, Access(typeof(IfritPhase3FiringRestSystem))]
public sealed partial class IfritPhase3FiringRestComponent : Component
{
    [DataField]
    public float FireDuration = 5f;

    [DataField]
    public float RestDuration = 5f;

    [ViewVariables]
    public bool Resting;

    [ViewVariables]
    public TimeSpan? NextToggleTime;
}
