using System.Numerics;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Explosion;
using Content.Shared.Weapons.Ranged;
using Robust.Shared.Audio;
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

[Prototype("npcProjectilePreset")]
public sealed partial class NpcProjectilePresetPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField] public EntProtoId? Ammo;
    [DataField] public ProtoId<HitscanPrototype>? Hitscan;
    [DataField] public SoundSpecifier? WindupSound;
    [DataField] public SoundSpecifier? ReleaseSound;
    [DataField] public SoundSpecifier? RechargeSound;
    [DataField] public EntProtoId? CastEffect;
    [DataField] public EntProtoId? ForwardEffect;
    [DataField] public float ForwardEffectOffset = 1f;
    [DataField] public NpcHitscanAnimationSettings HitscanAnimation = new();
    [DataField] public NpcSpawnedHitscanSettings? SpawnedHitscan;
    [DataField] public NpcSpawnedExplosionSettings? SpawnedExplosion;
}

[DataDefinition]
public sealed partial class NpcHitscanAnimationSettings
{
    [DataField] public NpcHitscanAnimation Type;
    [DataField] public EntProtoId? ImpactEffect;
    [DataField] public Color Color = Color.FromHex("#1A40F0");
    [DataField] public float Lifetime = 1f;
    [DataField] public float Speed;
    [DataField] public float Intensity = 2f;
    [DataField] public float Amplitude = 0.2f;
    [DataField] public float Frequency = 3f;
    [DataField] public float? Seed;
    [DataField] public Vector2 Offset;
}

public enum NpcHitscanAnimation : byte
{
    Beam,
    Lightning,
}

[DataDefinition]
public sealed partial class NpcSpawnedHitscanSettings
{
    [DataField(required: true)] public EntProtoId SpawnedEntity;
    [DataField] public float MinSpawnRadius = 1f;
    [DataField] public float MaxSpawnRadius = 2f;
    [DataField] public int SpawnCount = 1;
    [DataField] public float SpawnFireDelay = 1f;
    [DataField] public float SpawnLifetime = 2f;
    [DataField] public bool TrackTarget = true;
    [DataField] public SoundSpecifier? SpawnSound;
}

[DataDefinition]
public sealed partial class NpcSpawnedExplosionSettings
{
    [DataField(required: true)] public EntProtoId SpawnedEntity;
    [DataField] public float DetonationDelay = 1.2f;
    [DataField] public SoundSpecifier? SpawnSound;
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
