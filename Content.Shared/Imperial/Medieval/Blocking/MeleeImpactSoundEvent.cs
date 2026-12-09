namespace Content.Shared.Imperial.Medieval.Blocking;

/// <summary>
/// Raised once per resolved melee target before damage is applied, while the
/// hit's defensive result is still in scope. Subscribers may supply a custom
/// impact sound and suppress the ordinary damage-driven melee impact sound.
/// Does not cancel damage, visual effects or provisional client impact audio.
/// </summary>
[ByRefEvent]
public record struct MeleeImpactSoundEvent(EntityUid Target, EntityUid Attacker)
{
    public bool SuppressNormalImpact { get; set; }
}
