using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared.Imperial.Medieval.CameraShake;

[Prototype("cameraShake")]
public sealed partial class CameraShakePrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField] public float Duration = 0.25f;
    [DataField] public float AttackTime = 0.02f;
    [DataField] public float Amplitude = 0.20f;
    [DataField] public float ReferenceDamage = 60f;
    [DataField] public float Rotation;
    [DataField] public float Frequency = 6f;
    [DataField] public float Damping = 7f;
    [DataField] public bool Sway;
    [DataField] public bool Bounce;
}
