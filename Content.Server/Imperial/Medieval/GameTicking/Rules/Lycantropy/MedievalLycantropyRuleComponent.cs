using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype;
using Content.Shared.DayTime;
using Robust.Shared.Prototypes;
using Content.Shared.Imperial.DayTime;

namespace Content.Server.Imperial.Medieval.GameTicking.Rules;

[RegisterComponent]
public sealed partial class MedievalLycantropyRuleComponent : Component
{
    [DataField]
    public int CurseBlockedNightsDefault = 2;

    [DataField]
    public float BloodMoonInfectionThreshold = 0.50f;

    [DataField]
    public float BarrierBreachInfectionThreshold = 0.90f;

    [DataField(customTypeSerializer: typeof(PrototypeIdSerializer<DayTimePrototype>))]
    public string BloodMoonPresetId = "bloody";

    [DataField]
    public float BloodMoonDurationMinutes = 10f;

    [DataField]
    public bool EndRoundAfterBloodMoon = true;

    public int RemainingBlockedNights;
    public bool BlockNightStartsThisCycle;
    public bool BloodMoonTriggeredByInfection;
    public bool BarrierBreachAnnounced;
}
