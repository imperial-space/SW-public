using System.Numerics;
using Content.Shared.DoAfter;
using Content.Shared.Imperial.Medieval.SkeletonInvasion;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.SkeletonInvasion;

[RegisterComponent]
public sealed partial class MorbiusGiftsComponent : Component
{
    public Dictionary<ProtoId<SkeletonUpgradePrototype>, EntityUid> Actions = new();
    public HashSet<EntityUid> Gear = new();
    public EntityUid? Rune;
    public EntityUid? Seal;
    public EntityUid? Armor;
    public int Charges;
    public TimeSpan MarchEnd;
    public MapCoordinates? LastTrail;
    public TimeSpan SilentUntil;
    public bool HadFootsteps;
    public SoundSpecifier? Footsteps;
    public TimeSpan WaveAt;
    public TimeSpan NextCompass;
    public int Highlight;
    public TimeSpan HighlightUntil;
    public List<MorbiusSignal> Signals = new();
    public Dictionary<EntityUid, TimeSpan> IncenseCooldowns = new();
    public EntityUid? Recipient;
    public EntityUid? OfferedPart;
    public uint Request;
    public TimeSpan OfferExpires;
    public DoAfterId? Transfer;
    public EntityUid? SendingFrom;
    public TimeSpan NextOffer;
    public string LastCompass = string.Empty;

    [DataField] public TimeSpan GearLifetime = TimeSpan.FromMinutes(5);
    [DataField] public TimeSpan TrackingDuration = TimeSpan.FromMinutes(15);
    [DataField] public TimeSpan SealDuration = TimeSpan.FromMinutes(15);
    [DataField] public TimeSpan IncenseCooldown = TimeSpan.FromSeconds(20);
    [DataField] public float IncenseRange = 12f;
    [DataField] public TimeSpan IncenseDuration = TimeSpan.FromSeconds(3);
    [DataField] public TimeSpan CompassInterval = TimeSpan.FromSeconds(0.25);
    [DataField] public TimeSpan FlashDuration = TimeSpan.FromSeconds(1);
    [DataField] public TimeSpan OfferDuration = TimeSpan.FromSeconds(15);
    [DataField] public TimeSpan OfferInterval = TimeSpan.FromSeconds(2);
    [DataField] public TimeSpan TransferDuration = TimeSpan.FromSeconds(1);
    [DataField] public TimeSpan SilenceDuration = TimeSpan.FromSeconds(4);
    [DataField] public TimeSpan MarchDuration = TimeSpan.FromSeconds(10);
    [DataField] public float TrailSpacing = 0.45f;
    [DataField] public int ArmorCharges = 2;
    [DataField] public TimeSpan WaveDelay = TimeSpan.FromSeconds(3);
    [DataField] public float WaveRadius = 2f;
    [DataField] public float WaveDistance = 2f;
    [DataField] public float WaveSpeed = 12f;
    [DataField] public float WaveStamina = 50f;
    [DataField] public int WaveDamage = 5;
    [DataField] public SoundSpecifier Click = new SoundPathSpecifier("/Audio/Weapons/click.ogg");
}

public sealed record MorbiusSignal(string Label, MapCoordinates Position, TimeSpan Until, EntityUid? Target = null);

[RegisterComponent]
public sealed partial class MorbiusFieldComponent : Component
{
    [DataField] public string Gift = string.Empty;
    [DataField] public TimeSpan Duration;
    [DataField] public TimeSpan Delay;
    [DataField] public float Radius = 0.65f;
    [DataField] public TimeSpan Interval = TimeSpan.FromSeconds(0.1);
    [DataField] public TimeSpan Linger = TimeSpan.FromSeconds(3);
    [DataField] public TimeSpan RitualDuration = TimeSpan.FromSeconds(5);
    [DataField] public int Healing = 5;
    [DataField] public float DecoyStep = 0.5f;
    [DataField] public float DecoyRange = 8f;
    [DataField] public SoundSpecifier Bell = new SoundPathSpecifier("/Audio/Effects/church_bell1.ogg");
    [DataField] public SoundSpecifier Rattle = new SoundPathSpecifier("/Audio/Imperial/Medieval/coin_bag.ogg");
    public EntityUid? Victim;
    public TimeSpan Starts;
    public TimeSpan Ends;
    public TimeSpan Next;
    public Vector2 Direction;
    public float Travelled;
}

[RegisterComponent]
public sealed partial class MorbiusGearExpiryComponent : Component
{
    public TimeSpan DeleteAt;
}
