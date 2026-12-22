using System.Numerics;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.MiniBoss;

[RegisterComponent, Access(typeof(ProjectileWiggleSystem))]
public sealed partial class ProjectileWiggleComponent : Component
{
    /// <summary>
    /// Максимальное отклонение от исходной линии (в тайлах).
    /// </summary>
    [DataField]
    public float MicroRadius = 0.3f;

    /// <summary>
    /// Сила бокового смещения за тик. Чем больше — тем резче виляет.
    /// </summary>
    [DataField]
    public float WiggleStrength = 2f;

    /// <summary>
    /// Как часто менять направление виляния (в секундах).
    /// </summary>
    [DataField]
    public float WiggleInterval = 0.15f;

    [ViewVariables]
    public Vector2 OriginPosition;

    [ViewVariables]
    public Vector2 BaseDirection;

    [ViewVariables]
    public Vector2 CurrentWiggleDir;

    [ViewVariables]
    public TimeSpan NextWiggleTime;
}