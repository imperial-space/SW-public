using Content.Shared.Damage.Prototypes;
using Content.Shared.Explosion;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;

[Prototype("npcRangedTimingPreset")]
public sealed partial class NpcRangedTimingPresetPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public float FireDelay;
    [DataField] public float ReleaseCueTime = 0.4f;
    [DataField(required: true)] public float Recovery;
}

[Prototype("npcRangedDamageProfile")]
public sealed partial class NpcRangedDamageProfilePrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public Dictionary<ProtoId<DamageTypePrototype>, float> HealthDamageShares = new();
    [DataField] public Dictionary<ProtoId<DamageTypePrototype>, float> ArmorPiercingDamageShares = new();
    [DataField(required: true)] public float PoiseShare;
}

/// <summary>Ammo providing the travelling artwork and collision shape.</summary>
[Prototype("npcProjectileSprite")]
public sealed partial class NpcProjectileSpritePrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public EntProtoId Ammo;
}

[Prototype("npcRangedExplosionType")]
public sealed partial class NpcRangedExplosionTypePrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public ProtoId<ExplosionPrototype> Explosion;
}

[Prototype("npcRangedExplosionRadius")]
public sealed partial class NpcRangedExplosionRadiusPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public float Radius;
}
