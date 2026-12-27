using System.Linq;
using System.Numerics;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Stacks;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private readonly Dictionary<Project, HashSet<StoryEffect>> _storyGifts = new();
    private int _earlyWarning;
    private int _decoys;
    private int _scouts;

    internal static readonly Dictionary<StoryEffect, string> StoryGear = new()
    {
        [StoryEffect.Seeds] = "WheatSeeds",
        [StoryEffect.Torches] = "MedievalTorch",
        [StoryEffect.Rope] = "MedievalRope",
        [StoryEffect.Pick] = "MedievalPickaxe",
        [StoryEffect.Hammer] = "MedievalIronHammer",
        [StoryEffect.Shield] = "MedievalWoodenShield",
        [StoryEffect.Blade] = "MedievalShortSword",
        [StoryEffect.Steel] = "MedievalSteelIngot",
        [StoryEffect.Honey] = "MedievalBeeHoneyPiece",
    };

    private void ResetStoryEffects()
    {
        _storyGifts.Clear();
        _earlyWarning = _decoys = _scouts = 0;
    }

    private bool StoryProtected(EntityUid user, Disaster kind)
    {
        if (_storyGifts.Count == 0)
            return false;
        var ward = kind switch
        {
            Disaster.Ash => StoryEffect.Ash,
            Disaster.Flood => StoryEffect.Flood,
            Disaster.Storm => StoryEffect.Storm,
            Disaster.Quake => StoryEffect.Quake,
            _ => (StoryEffect?) null,
        };
        return ward.HasValue && _storyGifts.Any(pair => pair.Value.Contains(ward.Value) &&
            Available(pair.Key) && Near(pair.Key, user, 32));
    }

    private TavernLedger? StoryInn(Project project) => Taverns.Where(t => Present(t.Book))
        .OrderBy(t => _transform.GetMapCoordinates(t.Book).MapId != Transform(project.Center.EntityId).MapID)
        .ThenBy(t => Vector2.DistanceSquared(_transform.GetMapCoordinates(t.Book).Position,
            project.Center.ToMap(EntityManager, _transform).Position)).FirstOrDefault();

    private bool Storable(StoryEffect effect) => effect is StoryEffect.Berth or StoryEffect.Shelter
        or StoryEffect.Brace or StoryEffect.Lamp or StoryEffect.Ash or StoryEffect.Flood
        or StoryEffect.Storm or StoryEffect.Quake;

    private StoryEffect EffectiveStoryGift(Project p, StoryEffect effect)
    {
        if (Storable(effect) && _storyGifts.TryGetValue(p, out var given) && given.Contains(effect))
            return StoryEffect.Medicine;
        return effect switch
        {
            StoryEffect.Brace when p.Reinforced || p.Kind == RescueKind.Grove => StoryEffect.Steel,
            StoryEffect.Stock when p.Needs != null && !p.Needs.SelectMany(row => row).Any(n => n.Remaining > 0) =>
                StoryEffect.Hammer,
            StoryEffect.Rumours when StoryInn(p) is not { Points: < 12 } => StoryEffect.Provisions,
            StoryEffect.Supper when StoryInn(p) == null => StoryEffect.Provisions,
            StoryEffect.Lookout when _earlyWarning >= 25 || _fallen && ActiveCount == 0 => StoryEffect.Torches,
            StoryEffect.Decoy when _decoys >= 3 || _fallen && !_fronts.Any(f =>
                !f.Done && DisasterPlan.Combat(f.Kind) && f.Waves < DisasterPlan.Waves(f.Kind)) => StoryEffect.Shield,
            StoryEffect.Road when _scouts >= 2 || _usedRoads.Count >= 10 &&
                !OpenRoads.Any(CanScout) => StoryEffect.Provisions,
            _ => effect,
        };
    }

    private bool CanScout(Blockade b) => !b.Scouted && (b.Wake == default || b.Wake > Now);
    private void ScoutRoad(Blockade b)
    {
        b.Scouted = true;
        if (b.Wake > Now)
            b.Wake += Seconds(12);
        b.Revision++;
    }

    private string ApplyStoryEffect(Project p, string district, EntityUid user, StoryEffect requested, int post)
    {
        var effect = EffectiveStoryGift(p, requested);
        var at = p.At(post);
        var text = Loc.GetString("story-gift-" + effect);
        if (Storable(effect))
        {
            if (!_storyGifts.TryGetValue(p, out var gifts))
                _storyGifts[p] = gifts = new();
            gifts.Add(effect);
            p.Gifts.Add(text);
        }
        if (StoryGear.TryGetValue(effect, out var proto))
        {
            for (var i = 0; i < (effect == StoryEffect.Torches ? 2 : 1); i++)
            {
                var item = Spawn(proto, at);
                if (TryComp<StackComponent>(item, out var stack) && stack.Count > 1)
                    _stacks.SetCount(item, 1, stack);
                _hands.PickupOrDrop(user, item);
            }
            return text;
        }

        switch (effect)
        {
            case StoryEffect.Berth:
                p.ExtraSeats++;
                if (p.Transport && p.Live && p.Step == 3 && p.Deadline > Now)
                    p.FreeSeats++;
                break;
            case StoryEffect.Shelter:
                p.Reserve++;
                break;
            case StoryEffect.Stock:
                p.Supplies++;
                SpendCampaignStores(p);
                break;
            case StoryEffect.Brace:
                p.Reinforced = true;
                break;
            case StoryEffect.Lookout:
                _earlyWarning = Math.Min(25, _earlyWarning + 10);
                break;
            case StoryEffect.Decoy:
                _decoys++;
                break;
            case StoryEffect.Road:
                var road = OpenRoads.Where(CanScout).OrderByDescending(b => b.Kind.ID == district).FirstOrDefault();
                if (road != null)
                    ScoutRoad(road);
                else
                    _scouts++;
                break;
            case StoryEffect.Supper:
            case StoryEffect.Rumours:
                var inn = StoryInn(p)!;
                inn.Add(effect == StoryEffect.Supper ? 1 : 2);
                inn.Write(text);
                if (effect == StoryEffect.Supper)
                    for (var i = 0; i < 2; i++)
                        Spawn("MedievalFoodSoupGarlic", Transform(inn.Book).Coordinates);
                break;
            case StoryEffect.Lamp:
                Spawn("MedievalGateDoorLight", at);
                Spawn("MedievalGateDoorLight", p.Center);
                break;
            case StoryEffect.Medicine:
                SingleDressing(at);
                SingleDressing(p.Center);
                break;
            case StoryEffect.Provisions:
                Spawn("MedievalFoodBreadRye", at);
                Spawn("MedievalFoodCheeseGoatPiece", p.Center);
                break;
        }
        p.Revision++;
        return text;
    }
}
