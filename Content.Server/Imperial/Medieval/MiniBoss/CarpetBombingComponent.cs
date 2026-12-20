using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype;

namespace Content.Server.Imperial.Medieval.MiniBoss;

[RegisterComponent, Access(typeof(CarpetBombingSystem))]
public sealed partial class CarpetBombingComponent : Component
{
    [DataField(required: true, customTypeSerializer: typeof(PrototypeIdSerializer<EntityPrototype>))]
    public string ProjectilePrototype = string.Empty;

    /// <summary>
    /// Общая ширина волны (в тайлах).
    /// </summary>
    [DataField]
    public float WaveWidth = 25f;

    /// <summary>
    /// Дефолтная ширина коридора (используется как fallback, если Min/Max не заданы).
    /// </summary>
    [DataField]
    public float GapWidth = 4f;

    /// <summary>
    /// Насколько далеко от центра босса (по вертикали) спавнить линию.
    /// </summary>
    [DataField]
    public float SpawnDistance = 15f;

    [DataField]
    public float WaveInterval = 0.4f;

    [DataField]
    public float ProjectileSpeed = 10f;

    /// <summary>
    /// Максимальный сдвиг коридора за один залп (в тайлах).
    /// Раньше был GapShiftPerWave, теперь это рандомный шаг.
    /// </summary>
    [DataField]
    public float RandomGapShift = 2.5f;

    /// <summary>
    /// Смещение всей зоны бомбардировки по оси X (чтобы сдвинуть её на арену).
    /// </summary>
    [DataField]
    public float CenterOffsetX = 0f;

    [DataField]
    public bool RequireAlive = true;

    /// <summary>
    /// Минимальная ширина коридора (в тайлах).
    /// </summary>
    [DataField]
    public float MinGapWidth = 2f;

    /// <summary>
    /// Максимальная ширина коридора (в тайлах).
    /// </summary>
    [DataField]
    public float MaxGapWidth = 6f;

    /// <summary>
    /// Шанс (0..1) пропустить снаряд в волне, чтобы сделать рваный край.
    /// </summary>
    [DataField]
    public float SkipProjectileChance = 0.1f;

    [ViewVariables] public TimeSpan NextWaveTime;
    [ViewVariables] public float CurrentGapOffset;
    [ViewVariables] public float CurrentGapWidth;
}