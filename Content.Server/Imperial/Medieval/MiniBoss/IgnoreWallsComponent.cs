using Robust.Shared.GameObjects;
using Content.Shared.Stunnable; // <--- ДОБАВЛЕНО (для KnockedDownComponent)

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Заставляет снаряд полностью игнорировать столкновения со всем, кроме мобов.
/// </summary>
[RegisterComponent, Access(typeof(IgnoreWallsSystem))]
public sealed partial class IgnoreWallsComponent : Component
{
    /// <summary>
    /// Слои, с которыми снаряд ДОЛЖЕН сталкиваться.
    /// </summary>
    [DataField]
    public int AllowedMask = (int) Content.Shared.Physics.CollisionGroup.MidImpassable;
}