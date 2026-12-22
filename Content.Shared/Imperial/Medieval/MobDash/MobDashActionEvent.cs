using Content.Shared.Actions;
using Content.Shared.Damage;
using Robust.Shared.Audio;

namespace Content.Shared.Imperial.Medieval.MobDash;

[DataDefinition]
public sealed partial class MobDashActionEvent : WorldTargetActionEvent
{
    [DataField]
    public float Overshoot = 2f;

    [DataField]
    public float DashSpeed = 15f;

    [DataField]
    public DamageSpecifier DashDamage = new();

    [DataField]
    public float HitRadius = 1.2f;

    [DataField]
    public float DashDuration = 0.5f;

    // Звук рывка
    [DataField]
    public SoundSpecifier? DashSound;
}