using System.Linq;
using System.Numerics;
using Content.Server.Botany;
using Content.Server.Botany.Components;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.Farmer;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Mobs.Components;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class TerraOfferingComponent : Component;

public sealed partial class LastBellsSystem
{
    internal sealed class Cultivation(SeedData donation)
    {
        public readonly SeedData Donation = donation;
        public EntityUid Plot;
        public SeedData? Plant;
        public bool Working;
        public bool Ripe;
        public bool Lost;
        public TimeSpan Deadline;
        public readonly Dictionary<EntityUid, EntityUid> Harvest = new();
        public EntityUid Reserve;
        public MapCoordinates Origin;
        public TimeSpan LocalDelivery;
    }

    private readonly HashSet<NetUserId> _terraDonors = new();
    private int _seedFunds;
    private int _usedFunds;
    private int _sharedCrops;
    private int _reserveCrops;

    private void InitializeCultivation()
    {
        SubscribeLocalEvent<PlantHolderComponent, GetVerbsEvent<AlternativeVerb>>(TendEarth);
        SubscribeLocalEvent<MobStateComponent, UserAfterHarvestEvent>(OnTerraHarvest);
        SubscribeLocalEvent<TerraOfferingComponent, ExaminedEvent>((uid, _, ev) =>
        {
            if (CropKeeper(uid) is { } keeper)
                ev.PushText(Loc.GetString("nine-bed-owner", ("name", GuestName(keeper.User))));
            else if (FruitOwner(uid) is { } owner)
                ev.PushText(Loc.GetString("nine-fruit-owner", ("name", GuestName(owner.User))));
        });
    }

    private void ResetCultivation()
    {
        _terraDonors.Clear();
        _seedFunds = _usedFunds = _sharedCrops = _reserveCrops = 0;
    }

    private void CultivationSummary(RoundEndTextAppendEvent args)
    {
        if (_terraDonors.Count > 0)
            args.AddLine(Loc.GetString("nine-crop-results", ("funds", _seedFunds), ("used", _usedFunds),
                ("kitchens", _terraDonors.Count - _seedFunds), ("shared", _sharedCrops), ("reserve", _reserveCrops)));
    }

    private Pilgrim? CropKeeper(EntityUid plot) => _pilgrims.Values.FirstOrDefault(p =>
        p is { Stage: 2, Crop: { } c } && c.Plot == plot && LivingCrop(c));

    private Pilgrim? FruitOwner(EntityUid fruit) => _pilgrims.Values.FirstOrDefault(p =>
        p is { Stage: 2, Crop: { } c } && (c.Harvest.ContainsKey(fruit) || c.Reserve == fruit));

    private bool LivingCrop(Cultivation c) => Present(c.Plot) && TryComp<PlantHolderComponent>(c.Plot, out var soil)
        && !soil.Dead && soil.Seed != null && ReferenceEquals(soil.Seed, c.Plant);

    private bool DonateSeeds(Pilgrim p, EntityUid item)
    {
        if (!TryComp<SeedComponent>(item, out var packet) || !_botany.TryGetSeed(packet, out var seed) ||
            !seed.Viable || !ConsumeGift(item))
            return false;

        // A nursery produces local food, even when the offering was a rare herb or mushroom.
        if (seed.Immutable || seed.PacketPrototype is not ("MedievalRyeSeeds" or "MedievalBeetSeeds" or
            "MedievalSugarBeetSeeds" or "MedievalCucumberSeeds" or "MedievalSweetPepperSeeds"))
        {
            seed = _prototypes.Index<SeedPrototype>("MedievalRye");
            Notice(p, Loc.GetString("nine-rye-swap"));
        }
        p.Crop = new Cultivation(seed);
        return true;
    }

    private EntityCoordinates? NurserySite(EntityUid site)
    {
        if (Transform(site).GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return null;
        var start = _transform.ToCoordinates(grid, _transform.GetMapCoordinates(site));
        var queue = new Queue<(Vector2 Offset, int Steps)>();
        var seen = new HashSet<Vector2> { Vector2.Zero };
        queue.Enqueue((Vector2.Zero, 0));
        EntityCoordinates? nearby = null;
        while (queue.TryDequeue(out var current))
        {
            foreach (var direction in Directions)
            {
                var offset = current.Offset + direction;
                var point = start.Offset(offset);
                if (!seen.Add(offset) || !Open(point))
                    continue;
                if (current.Steps < 3)
                    queue.Enqueue((offset, current.Steps + 1));
                if (_mapSystem.GetAnchoredEntities((grid, map), point).Any() ||
                    _projects.Any(pr => pr.Center.EntityId == grid &&
                        Vector2.DistanceSquared(point.Position, pr.Center.Position) < 9))
                    continue;
                if (offset.LengthSquared() >= 4)
                    return point;
                nearby ??= point;
            }
        }
        return nearby;
    }

    private bool CanPlantAt(Pilgrim p, EntityUid site) =>
        p.Previous != site || !HasDestination(_transform.GetMapCoordinates(site));

    private bool PlantNursery(Pilgrim p, EntityUid site)
    {
        if (p.Crop is not { Working: false } c || !CanPlantAt(p, site))
            return false;
        if (NurserySite(site) is not { } at)
        {
            Notice(p, Loc.GetString("nine-bed-full"));
            return false;
        }
        if (!Offer(p, Supply.Planks, 2))
            return false;

        var plot = Spawn("MedievalTerraNursery", at);
        var soil = Comp<PlantHolderComponent>(plot);
        soil.Seed = c.Donation;
        _plots.EnsureUniqueSeed(plot, soil);
        // The shrine starts the seedlings while the keeper travels. Later plantings grow at normal speed.
        soil.Age = Math.Max(1, (int) c.Donation.Maturation - 2);
        soil.Health = c.Donation.Endurance;
        soil.LastCycle = Now;
        ClaimCrop(p, c, plot, soil);
        return true;
    }

    private static bool Stressed(PlantHolderComponent soil) =>
        soil is { Dead: false, Seed: { Immutable: false, Viable: true, ProductPrototypes.Count: > 0 } } &&
        (soil.NutritionLevel < 80 || soil.WaterLevel < 80 || soil.WeedLevel > 0 ||
            soil.Toxins > 0 || soil.PestLevel > 0);

    private void TendEarth(Entity<PlantHolderComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract ||
            CurrentVow(args.User) is not { God: Patron.Terra, Stage: 1, Crop: { } c } p)
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("nine-tend"),
            Act = () => RestoreBed(p, c, ent.Owner),
        });
    }

    private async void RestoreBed(Pilgrim p, Cultivation c, EntityUid plot)
    {
        if (c.Working || CurrentVow(p.User) != p || p.Stage != 1 || !Reach(p.User, plot) ||
            !TryComp<PlantHolderComponent>(plot, out var soil))
            return;
        if (!Stressed(soil) || CropKeeper(plot) != null)
        {
            Notice(p, Loc.GetString("nine-healthy"));
            return;
        }

        var plant = soil.Seed;
        c.Working = true;
        var work = new DoAfterArgs(EntityManager, p.User, 4, new AwaitedDoAfterEvent(), null, plot)
        {
            NeedHand = true,
            BreakOnMove = true,
            BreakOnDamage = true,
        };
        var status = await _doAfter.WaitDoAfter(work);
        c.Working = false;
        if (status != DoAfterStatus.Finished || CurrentVow(p.User) != p || p.Stage != 1 ||
            !Reach(p.User, plot) || !TryComp(plot, out soil) || !ReferenceEquals(plant, soil.Seed) ||
            !Stressed(soil) || CropKeeper(plot) != null)
            return;
        soil.NutritionLevel = Math.Max(soil.NutritionLevel, 90);
        soil.WaterLevel = Math.Max(soil.WaterLevel, 90);
        soil.Toxins = soil.WeedLevel = soil.PestLevel = 0;
        _plots.EnsureUniqueSeed(plot, soil);
        ClaimCrop(p, c, plot, soil);
    }

    private void ClaimCrop(Pilgrim p, Cultivation c, EntityUid plot, PlantHolderComponent soil)
    {
        EnsureComp<TerraOfferingComponent>(plot);
        c.Plot = plot;
        c.Plant = soil.Seed;
        c.Deadline = Now + Seconds(180);
        _plots.CheckLevelSanity(plot, soil);
        _plots.UpdateSprite(plot, soil);
        CompleteDeed(p, plot);
    }

    // Botany raises this once for each physical item before resetting the holder after harvest.
    // Matching the plot's private plant and the spawned entity excludes shop goods and adjacent beds.
    private void OnTerraHarvest(EntityUid user, MobStateComponent comp, ref UserAfterHarvestEvent ev)
    {
        if (_pilgrims.Count == 0 || !TryComp<ProduceComponent>(ev.Harvested, out var produce) ||
            !_botany.TryGetSeed(produce, out var seed))
            return;
        foreach (var p in _pilgrims.Values)
        {
            if (p is not { Stage: 2, Crop: { } c } || !ReferenceEquals(c.Plant, seed) ||
                !LivingCrop(c) || !Comp<PlantHolderComponent>(c.Plot).Harvest || !InReach(user, c.Plot, 3))
                continue;
            EnsureComp<TerraOfferingComponent>(ev.Harvested);
            c.Harvest[ev.Harvested] = user;
            if (c.Harvest.Count == 1)
            {
                Notice(p, Loc.GetString("nine-crop-picked", ("name", GuestName(user))));
                if (p.User != user)
                    TellGuest(user, Loc.GetString("nine-fruit-owner", ("name", GuestName(p.User))));
            }
            return;
        }
    }

    private void TickCultivation(Pilgrim p, Cultivation c)
    {
        if (!c.Lost && (!LivingCrop(c) || c.Harvest.Count > 0) && !c.Harvest.Keys.Any(Present))
        {
            c.Lost = true;
            Notice(p, Loc.GetString("nine-crop-lost"));
        }
        if (!c.Ripe && LivingCrop(c) && Comp<PlantHolderComponent>(c.Plot).Harvest)
        {
            c.Ripe = true;
            Notice(p, Loc.GetString("nine-crop-ripe"));
        }
    }

    private bool ReserveAllowed(Cultivation c) => c.Deadline <= Now || c.Lost ||
        _fronts.Any(f => !f.Done && f.Kind == Disaster.Blight && f.Site.Field == c.Plot) ||
        (!LivingCrop(c) || c.Harvest.Count > 0) && !c.Harvest.Keys.Any(Present);

    private bool CanMarkFruit(Cultivation c, EntityUid item) =>
        ReserveAllowed(c) && Present(item) && FruitOwner(item) == null &&
        MetaData(item).EntityPrototype?.ID is "FoodApple" or "MedievalFoodBeet" or
            "MedievalFoodCucumber" or "MedievalRyeBushel" or "MedievalFoodSugarBeet" or "MedievalFoodSweetPepper";

    private bool CanDeliver(Cultivation c, EntityUid site, EntityUid item)
    {
        if (c.Harvest.ContainsKey(item))
            return true;
        if (c.Reserve != item || !Present(item))
            return false;
        return Beyond(c.Origin, site, 12) || !HasDestination(c.Origin) && Now >= c.LocalDelivery &&
            _transform.GetMapCoordinates(site).MapId == c.Origin.MapId;
    }

    internal bool HarvestAction(Pilgrim p, EntityUid site, ShrineAction action)
    {
        if (p is not { God: Patron.Terra, Stage: 2, Crop: { } c } || p.Vow.Passed ||
            CurrentVow(p.User) != p || !Reach(p.User, site) || !HasComp<NineShrineComponent>(site) ||
            _hands.GetActiveItem(p.User) is not { } item || !Present(item))
            return false;

        if (action == ShrineAction.MarkFruit)
        {
            if (!CanMarkFruit(c, item))
                return false;
            EnsureComp<TerraOfferingComponent>(item);
            c.Reserve = item;
            c.Origin = _transform.GetMapCoordinates(site);
            c.LocalDelivery = Now + Seconds(30);
            Notice(p, CultivationText(p, c));
            return true;
        }

        if (action is not (ShrineAction.SeedFund or ShrineAction.FieldKitchen) ||
            !CanDeliver(c, site, item) || !ConsumeGift(item))
            return false;

        if (_terraDonors.Add(p.Vow.Account))
        {
            if (item == c.Reserve)
                _reserveCrops++;
            else if (c.Harvest[item] != p.User)
                _sharedCrops++;
            if (action == ShrineAction.SeedFund)
            {
                _seedFunds++;
                for (var i = 0; i < 2; i++)
                    Spawn(c.Donation.PacketPrototype, Transform(site).Coordinates);
                Notice(p, Loc.GetString("nine-fund-done"));
                foreach (var focus in _fronts)
                    ApplySeedFund(focus);
            }
            else
            {
                var need = FoodNeeded(site);
                if (need != null)
                {
                    need.Remaining--;
                    _suppliedMeals++;
                    if (_trialPlaces.Contains(p.Vow.Account) && OnProject(site, out var project))
                        Changed(project!, p.User);
                }
                for (var i = 0; i < (need != null ? 1 : 2); i++)
                    LeaveSupper(site, p.Vow.Account, Now + Seconds(600));
                Notice(p, Loc.GetString(need != null ? "nine-kitchen-stores" : "nine-kitchen-done"));
            }
        }
        else
            Notice(p, Loc.GetString("nine-crop-repeat"));
        p.Crop = null;
        FinishDeed(p, site);
        return true;
    }

    private void ApplySeedFund(Focus f)
    {
        if (f.Kind != Disaster.Blight || f.Done || f.SeedFundUsed || _usedFunds >= _seedFunds)
            return;
        f.SeedFundUsed = true;
        _usedFunds++;
        var side = f.Repaired.Contains(0) ? 2 : 0;
        Announce(Loc.GetString("nine-fund-help", ("side", Loc.GetString(StationNames[side]))));
        CompleteSide(f, side, null);
    }
}
