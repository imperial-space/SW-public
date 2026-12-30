using System.Numerics;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Принудительно поддерживает заданную скорость у снаряда, игнорируя трение и столкновения.
/// </summary>
[RegisterComponent, Access(typeof(KeepProjectileSpeedSystem))]
public sealed partial class KeepProjectileSpeedComponent : Component
{
    [DataField]
    public Vector2 Velocity = Vector2.Zero;
}