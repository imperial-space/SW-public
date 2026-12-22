using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.IfritGuardian;

/// <summary>
/// Defines how long the burning effect left behind by a dying possessed body lasts before it explodes.
/// </summary>
[RegisterComponent]
public sealed partial class IfritPossessionBurnEffectComponent : Component
{
    /// <summary>
    /// Delay before the explosion, in seconds.
    /// </summary>
    [DataField]
    public float ExplosionDelay = 3f;

    [ViewVariables]
    public TimeSpan ExplodeAt;
}
