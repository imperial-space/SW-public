using Content.Shared.Destructible.Thresholds;

namespace Content.Server.Imperial.Medieval.Plague;

[RegisterComponent]
public sealed partial class MedievalPlagueClumsinessComponent : Component
{
    [DataField]
    public MinMax Delay = new(60, 90);
    [DataField]
    public float SlowdownDuration = 1f;
    [DataField]
    public float SpeedModifier = 0.9f;
    public TimeSpan NextEffect;
}
