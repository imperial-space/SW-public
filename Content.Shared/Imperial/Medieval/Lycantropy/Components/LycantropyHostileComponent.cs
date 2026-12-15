using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Lycantropy;

[RegisterComponent, NetworkedComponent]
public sealed partial class LycantropyHostileComponent : Component
{
    [DataField]
    public TimeSpan ExpiresAt = TimeSpan.Zero;
}
