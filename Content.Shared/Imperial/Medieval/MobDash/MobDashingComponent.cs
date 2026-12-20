using System.Numerics;
using Content.Shared.Damage;
using Robust.Shared.Audio;

namespace Content.Server.Imperial.Medieval.MobDash;

[RegisterComponent]
public sealed partial class MobDashingComponent : Component
{
    public Vector2 Direction;
    public float Speed;
    public TimeSpan EndTime;
    public float HitRadius;
    public DamageSpecifier Damage = new();
    public TimeSpan NextDamageTick;
    
    // Звук рывка
    public SoundSpecifier? DashSound;
    public bool SoundPlayed;
}