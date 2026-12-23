namespace Content.Server.Imperial.Medieval.Plague;

[RegisterComponent]
public sealed partial class PlagueBlockSpeechComponent : Component
{
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(2);
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(60);
    public TimeSpan NextEffect;
    public TimeSpan BlockUntil;
}
