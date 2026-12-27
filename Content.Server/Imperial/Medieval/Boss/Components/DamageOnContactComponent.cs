using Content.Shared.Damage;

namespace Content.Server.Imperial.Medieval.Boss;

[RegisterComponent, ComponentProtoName("MedievalDamageOnContact")]
public sealed partial class DamageOnContactComponent : Component
{
    [DataField(required: true)]
    public DamageSpecifier Damage;
}
