using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.ViewVariables;

namespace Content.Server.Imperial.Medieval.Movement;

/// <summary>
/// Server-only offset bookkeeping. Never networked and never prototype data.
/// The offset is expressed relative to Parent, in local coordinates.
/// </summary>
[RegisterComponent]
public sealed partial class ServerMovementLeadComponent : Component
{
    [ViewVariables] public EntityUid Parent = EntityUid.Invalid;
    [ViewVariables] public Vector2 Offset;
    [ViewVariables] public Vector2 LastPosition;
    [ViewVariables] public uint LastTick;
    [ViewVariables] public bool Sampled;
}
