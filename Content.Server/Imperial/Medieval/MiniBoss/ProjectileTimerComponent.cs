using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype;

namespace Content.Server.Projectiles.Components;

/// <summary>
/// Периодически стреляет снарядами во все стороны по таймеру.
/// </summary>
[RegisterComponent]
public sealed partial class ProjectileTimerComponent : Component
{
    /// <summary>
    /// Прототип снаряда, которым будет стрелять сущность.
    /// </summary>
    [DataField("projectilePrototype", required: true, customTypeSerializer: typeof(PrototypeIdSerializer<EntityPrototype>)), ViewVariables(VVAccess.ReadWrite)]
    public string ProjectilePrototype = default!;

    /// <summary>
    /// Скорость полета снаряда. Должна быть > 0.
    /// </summary>
    [DataField("projectileSpeed"), ViewVariables(VVAccess.ReadWrite)]
    public float ProjectileSpeed = 30f;

    /// <summary>
    /// Минимальное количество снарядов за один залп.
    /// </summary>
    [DataField("minProjectiles"), ViewVariables(VVAccess.ReadWrite)]
    public int MinProjectiles = 2;

    /// <summary>
    /// Максимальное количество снарядов за один залп.
    /// </summary>
    [DataField("maxProjectiles"), ViewVariables(VVAccess.ReadWrite)]
    public int MaxProjectiles = 9;

    /// <summary>
    /// Интервал между залпами в секундах. Должен быть > 0.
    /// </summary>
    [DataField("fireInterval"), ViewVariables(VVAccess.ReadWrite)]
    public float FireInterval = 2f;

    /// <summary>
    /// Задержка перед первым залпом в секундах.
    /// Если не задана (0), используется <see cref="FireInterval"/>.
    /// </summary>
    [DataField("initialDelay"), ViewVariables(VVAccess.ReadWrite)]
    public float InitialDelay;

    /// <summary>
    /// Время следующего залпа (CurTime). Выставляется автоматически.
    /// </summary>
    [ViewVariables]
    public TimeSpan NextFireTime;
}