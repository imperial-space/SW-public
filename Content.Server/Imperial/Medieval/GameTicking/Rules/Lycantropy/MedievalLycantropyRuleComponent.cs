using System;
using Content.Shared.DayTime;
using Content.Shared.Imperial.DayTime;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype;

namespace Content.Server.Imperial.Medieval.GameTicking.Rules;

[RegisterComponent]
public sealed partial class MedievalLycantropyRuleComponent : Component
{
    [DataField]
    public int CurseBlockedNightsDefault = 2;

    [DataField]
    public float BloodMoonMinInfectionThreshold = 0.30f;

    [DataField]
    public float BloodMoonImmediateInfectionThreshold = 0.70f;

    [DataField]
    public int BloodMoonBaseDay = 7;

    [DataField]
    public int BloodMoonEarliestScheduledDay = 2;

    [DataField]
    public float BloodMoonPointsMultiplier = 2f;

    [DataField]
    public float BarrierBreachInfectionThreshold = 0.90f;

    [DataField(customTypeSerializer: typeof(PrototypeIdSerializer<DayTimePrototype>))]
    public string BloodMoonPresetId = "bloody";

    [DataField]
    public string CalendarModeTag = "werewolves";

    [DataField]
    public string SpawnConditionId = "werewolves";

    [DataField]
    public TimeSpan NoLycanGracePeriod = TimeSpan.FromSeconds(30);

    public int RemainingBlockedNights;
    public bool BlockNightStartsThisCycle;
    public bool BarrierBreachAnnounced;
    public bool HasSeenLivingLycanthrope;
    public bool CalendarEventsDisabled;
}
