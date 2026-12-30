using Content.Shared.Physics;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype;

namespace Content.Server.Imperial.Medieval.TeleportToOpenArea;

[RegisterComponent, Access(typeof(TeleportToOpenAreaSystem))]
public sealed partial class TeleportToOpenAreaComponent : Component
{
    [DataField]
    public float SearchRadius = 20f;

    [DataField]
    public int MinClearance = 0;

    [DataField]
    public CollisionGroup CollisionMask = CollisionGroup.MobMask;

    [DataField]
    public bool RequireGrid = true;

    [DataField]
    public bool FallbackToSpawn = true;

    [DataField]
    public bool WarnIfNoTile = true;

    /// <summary>
    /// Прототип сущностей, вокруг которых нужно найти центр (например, квадрат из огня).
    /// Если задан — система ищет все такие сущности, вычисляет их среднюю точку и телепортирует туда.
    /// </summary>
    [DataField]
    public EntProtoId? TargetProto;

    /// <summary>
    /// Прототип снаряда/эффекта, который полетит к точке телепорта.
    /// Если null — телепорт мгновенный.
    /// </summary>
    [DataField]
    public EntProtoId? TeleportEffectProto;

    [DataField]
    public float EffectSpeed = 15f;

    [DataField]
    public float MinEffectDuration = 0.3f;

    [DataField]
    public float MaxEffectDuration = 2.0f;

    /// <summary>
    /// Прототип, который заспавнится в точке телепортации после её завершения.
    /// </summary>
    [DataField]
    public EntProtoId? SpawnAfterTeleportProto;
}