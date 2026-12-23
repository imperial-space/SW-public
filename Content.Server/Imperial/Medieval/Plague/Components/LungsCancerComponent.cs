using Content.Shared.Destructible.Thresholds;

namespace Content.Server.Imperial.Medieval.Plague;

[RegisterComponent]
public sealed partial class LungsCancerComponent : Component
{
    [DataField]
    public MinMax Delay = new(120, 180);
    [DataField]
    public MinMax Duration = new(5, 8);
    [DataField]
    public TimeSpan WarningDuration = TimeSpan.FromSeconds(5);
    public TimeSpan NextEffect;
    public TimeSpan? PendingAt;
}
