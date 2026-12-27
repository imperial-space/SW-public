using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared.Imperial.Medieval.Factions;

[Prototype]
public sealed class FactionGoalsPackPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public List<ProtoId<FactionGoalPrototype>> Goals = new();

    [DataField] public List<CampaignRoute> Routes = new();
    [DataField] public CampaignWard Ward;
    [DataField] public CampaignGift Gift;

    // A route changes objectives, never the order or quantity of the original rewards.
    // 1..N refer to the authored list. Zero is the extra rescue assignment.
    public List<CampaignStage> Resolve(int variant)
    {
        var route = variant >= 0 && variant < Routes.Count && Routes[variant].Valid(Goals.Count)
            ? Routes[variant] : null;
        var count = Goals.Count + (route == null ? 0 : 1);
        var stages = new List<CampaignStage>(count);
        var gap = route == null ? count : count / 2;
        for (var i = 0; i < count; i++)
        {
            var id = route == null ? Goals[i] : route.Order[i] == 0 ? route.Mission : Goals[route.Order[i] - 1];
            if (i == gap)
            {
                stages.Add(new(id, null, null));
                continue;
            }

            var milestone = Goals[i < gap ? i : i - 1];
            stages.Add(new(id, Bonuses.GetValueOrDefault(milestone), Rewards.GetValueOrDefault(milestone)));
        }
        return stages;
    }

    public string Benefit() => Loc.GetString("campaign-route-benefit",
        ("ward", Loc.GetString("campaign-ward-" + Ward.ToString().ToLowerInvariant())),
        ("gift", Loc.GetString("campaign-gift-" + Gift.ToString().ToLowerInvariant())));

    [DataField]
    public string Name = string.Empty;

    [DataField]
    public SpriteSpecifier? Icon;

    [DataField]
    public string Summary = string.Empty;

    [DataField]
    public Color Accent = Color.FromHex("#B99558");

    [DataField]
    public Dictionary<ProtoId<FactionGoalPrototype>, List<EntProtoId>> Rewards = new();

    [DataField]
    public Dictionary<ProtoId<FactionGoalPrototype>, FactionGoalBonus> Bonuses = new();
}

public enum CampaignWard : byte { Beacon, Hearth, Grounding, Rampart, Vigil, Tunnel }
public enum CampaignGift : byte { Berths, Brace, Refuge, Stores, Relief }

public readonly record struct CampaignStage(ProtoId<FactionGoalPrototype> Id, FactionGoalBonus? Bonus,
    List<EntProtoId>? Rewards);

[DataDefinition]
public sealed partial class CampaignRoute
{
    [DataField(required: true)] public ProtoId<FactionGoalPrototype> Mission;
    [DataField(required: true)] public List<int> Order = new();

    public bool Valid(int goals)
    {
        if (Order.Count != goals + 1)
            return false;
        for (var i = 0; i <= goals; i++)
            if (!Order.Contains(i))
                return false;
        return true;
    }
}

[DataDefinition]
public sealed partial class FactionGoalBonus
{
    [DataField]
    public float PhysicalDamageMultiplier = 1f;

    [DataField]
    public float ConstructionTimeMultiplier = 1f;

    [DataField] public float HeatDamageMultiplier = 1f;
    [DataField] public float StaminaDamageMultiplier = 1f;
    [DataField] public float PoisonDamageMultiplier = 1f;
    [DataField] public float RadiationDamageMultiplier = 1f;
    [DataField] public float ShockDamageMultiplier = 1f;
    [DataField] public float ManaRecoveryMultiplier = 1f;
    [DataField] public float FarmFoodDurationMultiplier = 1f;
    [DataField] public float ContractRewardMultiplier = 1f;
    [DataField] public float GuildPurchaseRebate;

    [DataField]
    public string Description = string.Empty;
}
