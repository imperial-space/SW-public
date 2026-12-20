using System;

namespace Content.Server.Imperial.Medieval.Lycantropy;

[RegisterComponent]
public sealed partial class LycantropyInfectedComponent : Component
{
    public TimeSpan NextUpdate = TimeSpan.Zero;
}
