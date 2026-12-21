using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Periodically spawns hazard effects at random points of the ifrit arena during the third boss phase.
/// </summary>
[RegisterComponent, Access(typeof(IfritPhase3HazardSystem))]
public sealed partial class IfritPhase3HazardComponent : Component
{
    [DataField]
    public EntProtoId EffectPrototype = "MedievalEffectCriticalMassSenior";

    [DataField]
    public float InitialDelay = 0.5f;

    [DataField]
    public float Interval = 0.35f;

    /// <summary>
    /// Random +/- variation added to <see cref="Interval"/> between explosion spawns.
    /// </summary>
    [DataField]
    public float IntervalVariance = 0.25f;

    [DataField]
    public float MinInterval = 0.15f;

    [DataField]
    public float Radius = 9.5f;

    [ViewVariables]
    public TimeSpan? NextSpawnTime;
}
