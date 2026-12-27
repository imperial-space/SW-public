using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Prototypes;
using Content.Shared.Tag;
using Content.Shared.Stacks;
using System.Linq;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Factions;

public enum FactionFieldTask : byte
{
    Hunt,
    Defense,
    Recon,
    Research,
    Delivery,
    Diplomacy,
    Channel,
    Supply,
    Patrol,
}

public sealed partial class FactionFieldGoal : FactionGoalCompleter
{
    [DataField(required: true)] public ProtoId<MedievalFactionPrototype> Faction;
    [DataField(required: true)] public FactionFieldTask Task;
    [DataField] public List<EntProtoId> Enemies = new();
    [DataField] public float Distance = 35f;
    [DataField] public EntProtoId? KitPrototype;
    [DataField] public List<EntProtoId> AcceptedSamples = new();
    [DataField] public int RequiredSamples = 1;
    [DataField] public EntProtoId DeliveryReward = "MedievalBeeHoneyBandage";
    [DataField] public float ManaCost = 20f;

    [DataField] public int ChannelSites = 1;
    [DataField] public int ReturnSeconds;
    [DataField] public ProtoId<TagPrototype> SampleTag = "MonsterLoot";
    [DataField] public bool ShuffleSamples;
    [DataField] public Dictionary<ProtoId<StackPrototype>, int> Materials = new();
    [DataField] public int PatrolSites = 3;

    public readonly List<MapCoordinates> PatrolPoints = new();

    public readonly List<MapCoordinates> ChargedSites = new();
    public TimeSpan? ReturnDeadline;
    public EntityUid? Kit;
    public MapCoordinates? Origin;
    public EntityCoordinates? DefensePoint;
    public EntityUid? DefenseSign;
    public TimeSpan? HeldSince;
    public Dictionary<EntityUid, bool> Targets = new();
    public bool Done;
    public int SamplesSubmitted;
    public (EntityUid User, EntityUid Item, int Outstanding, TimeSpan Until)? TopazConfirmation;
    public bool Channeling;
    public TimeSpan NextReplacement;
    public TimeSpan? PartnerMissingSince;
    public TimeSpan? DetourAvailableAt;

    public override void Activate(IEntityManager entMan)
    {
        if (ShuffleSamples)
            IoCManager.Resolve<IRobustRandom>().Shuffle(AcceptedSamples);
    }

    public override FactionGoalCompleter CreateInstance() => new FactionFieldGoal
    {
        Faction = Faction,
        Task = Task,
        Enemies = Enemies,
        Distance = Distance,
        KitPrototype = KitPrototype,
        AcceptedSamples = new(AcceptedSamples),
        SampleTag = SampleTag,
        ShuffleSamples = ShuffleSamples,
        RequiredSamples = Task == FactionFieldTask.Supply ? Materials.Values.Sum() :
            ShuffleSamples ? AcceptedSamples.Count : RequiredSamples,
        Materials = new(Materials),
        PatrolSites = PatrolSites,
        ChannelSites = ChannelSites,
        ReturnSeconds = ReturnSeconds,
        DeliveryReward = DeliveryReward,
        ManaCost = ManaCost,
    };

    public override float GetCompletion(IEntityManager entMan) =>
        entMan.System<FactionFieldSystem>().UpdateTask(this);

    public override string GetDesc(string descriptionString)
    {
        var description = Loc.GetString(descriptionString);
        return Task is FactionFieldTask.Delivery or FactionFieldTask.Diplomacy
            ? description + "\n" + Loc.GetString("campaign-field-detour")
            : description;
    }
}

[RegisterComponent]
public sealed partial class FactionFieldKitComponent : Component
{
    public FactionFieldGoal? Goal;
}

[RegisterComponent]
public sealed partial class FactionFieldTargetComponent : Component
{
    public FactionFieldGoal? Goal;
}
