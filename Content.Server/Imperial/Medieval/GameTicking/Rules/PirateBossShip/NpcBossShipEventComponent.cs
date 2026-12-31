using Content.Server.GameTicking.Rules;
using Content.Shared.GameTicking.Components;
using Robust.Shared.Audio;

namespace Content.Server.Imperial.Medieval.GameTicking.Rules;

[RegisterComponent, Access(typeof(NpcBossShipEventSystem))]
public sealed partial class NpcBossShipEventComponent : Component
{
    /// <summary>
    /// Crew members spawned on the boss ship.
    /// </summary>
    [DataField]
    public int CrewCount = 10;

    [DataField]
    public int ArmoredCrewCount = 10;

    [DataField]
    public float AggroRange = 200f;

    [DataField]
    public float LeashRange = 320f;

    [DataField]
    public float PreferredDistance = 14f;

    [DataField]
    public float FireRange = 90f;

    [DataField]
    public float FireConeDegrees = 16f;

    [DataField]
    public float FireCooldown = 12f;

    [DataField]
    public float LeadingAccuracy = 0.8f;

    /// <summary>
    /// Distance from the target player ship at which the boss ship spawns.
    /// </summary>
    [DataField]
    public float SpawnDistance = 80f;

    /// <summary>
    /// Horn played together with the spawn announcement and ship appearance.
    /// </summary>
    [DataField]
    public SoundSpecifier? AnnouncementSound = new SoundPathSpecifier("/Audio/Imperial/Medieval/horn.ogg");
}
