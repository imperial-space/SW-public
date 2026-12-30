namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Hidden fire heart of the ifrit labyrinth phase. Breaking it removes the labyrinth and advances the encounter.
/// </summary>
[RegisterComponent, Access(typeof(IfritLabyrinthPhaseSystem))]
public sealed partial class IfritLabyrinthHeartComponent : Component
{
    [ViewVariables]
    public EntityUid Controller;

    [DataField]
    public float DamageThreshold = 100f;
}
