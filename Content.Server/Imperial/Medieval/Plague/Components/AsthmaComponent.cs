namespace Content.Server.Imperial.Medieval.Plague;

[RegisterComponent]
public sealed partial class AsthmaComponent : Component
{
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(3);
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(20);
    [DataField]
    public TimeSpan WarningDuration = TimeSpan.FromSeconds(1);
    public TimeSpan NextEffect;
    public TimeSpan? PendingAt;
}
