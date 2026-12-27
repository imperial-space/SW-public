using System.Linq;
using Content.Server.Botany.Components;
using Content.Server.EntityEffects;
using Content.Shared.EntityEffects.EffectConditions;
using Content.Server.Imperial.Medieval.NeedSleep;
using Content.Shared.Body.Prototypes;
using Content.Shared.Alert;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.EntityEffects.Effects;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Imperial.Medieval.Diet;
using Content.Shared.Nutrition;
using Content.Shared.Nocturn.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Tag;
using Content.Shared.Stacks;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Diet;

public sealed class MedievalDietSystem : EntitySystem
{
    [Dependency] private readonly IngestionSystem _ingestion = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EntityEffectSystem _effects = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;
    [Dependency] private readonly SharedMedievalDietBonusSystem _bonuses = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    private static readonly ProtoId<MetabolismGroupPrototype> FoodMetabolism = new("Food");

    private readonly List<MedievalFoodGroupPrototype> _groups = new();
    private readonly Dictionary<string, MedievalCookRecipePrototype> _dishRecipes = new();
    private readonly Dictionary<string, HashSet<ProtoId<MedievalFoodGroupPrototype>>> _foodGroups = new();
    private readonly Dictionary<ProtoId<MedievalFoodGroupPrototype>, float> _gained = new();
    private readonly Dictionary<string, float> _satiety = new();
    private readonly List<EntProtoId> _fatigueKeys = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalDietComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<MedievalDietComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<MedievalDietComponent, IngestingEvent>(OnIngesting);
        SubscribeLocalEvent<MedievalDietPortionComponent, SolutionContainerChangedEvent>(OnPortionSolutionChanged);
        SubscribeLocalEvent<MedievalDietComponent, GetSleepLevelModifiersEvent>(OnSleepLevel);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);

        CacheGroups();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<MedievalFoodGroupPrototype>() ||
            args.WasModified<MedievalCookRecipePrototype>() ||
            args.WasModified<ReagentPrototype>() ||
            args.WasModified<EntityPrototype>())
            CacheGroups();
    }

    private void CacheGroups()
    {
        _groups.Clear();
        _groups.AddRange(_proto.EnumeratePrototypes<MedievalFoodGroupPrototype>().OrderBy(g => g.Order));

        _dishRecipes.Clear();
        foreach (var recipe in _proto.EnumeratePrototypes<MedievalCookRecipePrototype>())
        {
            _dishRecipes[recipe.Result] = recipe;
        }

        _foodGroups.Clear();

        _satiety.Clear();
        foreach (var reagent in _proto.EnumeratePrototypes<ReagentPrototype>())
        {
            if (reagent.Metabolisms == null || !reagent.Metabolisms.TryGetValue(FoodMetabolism, out var entry))
                continue;

            var factor = 0f;
            foreach (var effect in entry.Effects)
            {
                if (effect is SatiateHunger satiate)
                    factor += satiate.NutritionFactor;
            }

            if (factor > 0)
                _satiety[reagent.ID] = factor;
        }
    }

    private void OnMapInit(Entity<MedievalDietComponent> ent, ref MapInitEvent args)
    {
        if (TryComp<HungerComponent>(ent, out var hunger))
            ent.Comp.LastHunger = _hunger.GetHunger(hunger);

        ent.Comp.LastFatigueUpdate = _timing.CurTime;
        ent.Comp.NextUpdate = _timing.CurTime + ent.Comp.UpdateInterval;
        if (ent.Comp.BloodDiet || ent.Comp.LastHunger >= 0f)
            _alerts.ShowAlert(ent.Owner, ent.Comp.Alert, (short) ent.Comp.Level);
    }

    private void OnShutdown(Entity<MedievalDietComponent> ent, ref ComponentShutdown args)
    {
        _alerts.ClearAlert(ent.Owner, ent.Comp.Alert);
    }

    public void EnableBloodDiet(EntityUid uid)
    {
        var diet = EnsureComp<MedievalDietComponent>(uid);
        if (diet.BloodDiet)
            return;

        diet.BloodDiet = true;
        diet.Profile = null;
        diet.Fill.Clear();
        diet.Fatigue.Clear();
        ClearBloodDiet(uid, diet);
    }

    public void CaptureBloodDiet(EntityUid uid, EntityUid donor, NocturnComponent nocturn)
    {
        if (!TryComp<MedievalDietComponent>(uid, out var diet) || !diet.BloodDiet)
            return;

        // Copy active values, not the donor's bars or race profile.
        if (nocturn.BloodLevel < nocturn.MinimumBloodLevelForSpells ||
            !TryComp<MedievalDietComponent>(donor, out var source) ||
            source.BloodDiet || !HasComp<HungerComponent>(donor) ||
            _mobState.IsDead(donor) || !_bonuses.IsActive(donor, source))
        {
            ClearBloodDiet(uid, diet);
            return;
        }

        diet.BloodBonuses.Clear();
        foreach (var bonus in Enum.GetValues<MedievalDietBonus>())
            diet.BloodBonuses[bonus] = _bonuses.GetBonus(donor, bonus, source);

        diet.BloodHealthBonuses.Clear();
        foreach (var bonus in Enum.GetValues<MedievalDietHealthBonus>())
            diet.BloodHealthBonuses[bonus] = _bonuses.GetHealthBonus(donor, bonus, source);

        diet.BloodReserve = Math.Max(0f, Math.Min(diet.BloodReserveMax,
            nocturn.BloodLevel - nocturn.MinimumBloodLevelForSpells));
        diet.Level = diet.BloodReserve > 0f ? source.Level : 0;
        _alerts.ShowAlert(uid, diet.Alert, (short) diet.Level);
        Dirty(uid, diet);
    }

    public void SpendBlood(EntityUid uid, NocturnComponent nocturn, float amount)
    {
        var spent = Math.Clamp(amount, 0f, Math.Max(0f, nocturn.BloodLevel));
        nocturn.BloodLevel -= spent;

        if (!TryComp<MedievalDietComponent>(uid, out var diet) || !diet.BloodDiet || diet.Level <= 0)
            return;

        diet.BloodReserve = Math.Max(0f, Math.Min(diet.BloodReserve - spent,
            nocturn.BloodLevel - nocturn.MinimumBloodLevelForSpells));
        if (diet.BloodReserve <= 0f)
            ClearBloodDiet(uid, diet);
        else
            Dirty(uid, diet);
    }

    private void ClearBloodDiet(EntityUid uid, MedievalDietComponent diet)
    {
        diet.Level = 0;
        diet.BloodReserve = 0f;
        diet.BloodBonuses.Clear();
        diet.BloodHealthBonuses.Clear();
        _alerts.ShowAlert(uid, diet.Alert, 0);
        Dirty(uid, diet);
    }

    private void OnSleepLevel(Entity<MedievalDietComponent> ent, ref GetSleepLevelModifiersEvent args)
    {
        if (!args.Sleeping)
            args.Modifier *= 1f - _bonuses.GetHealthBonus(ent.Owner, MedievalDietHealthBonus.SleepinessReduction, ent.Comp);
    }

    private void OnIngesting(Entity<MedievalDietComponent> ent, ref IngestingEvent args)
    {
        if (ent.Comp.BloodDiet || args.Split.Volume <= 0 || !HasComp<HungerComponent>(ent))
            return;

        var diet = ent.Comp;
        var profile = _bonuses.GetProfile(diet);
        var food = MetaData(args.Food).EntityPrototype;
        var rawGroup = food == null ? null : GetRawGroup(food.ID, args.Stomach, diet);
        var satiety = GetSatiety(args.Split);
        if (rawGroup != null)
            satiety += args.Split.GetTotalPrototypeQuantity(diet.RawProtein).Float() * diet.RawProteinNutrition;
        if (satiety <= 0 && !HasDietReagent(args.Split, profile))
            return;

        var stacked = HasComp<StackComponent>(args.Food);
        var edibleType = _ingestion.GetEdibleType(args.Food);
        var sipCap = diet.MaxFillPerFood;
        var refillable = false;
        MedievalDietPortionProgress progress;
        if (stacked)
        {
            progress = new MedievalDietPortionProgress();
        }
        else
        {
            var portion = EnsureComp<MedievalDietPortionComponent>(args.Food);
            if (args.Source is { } source && edibleType == IngestionSystem.Drink &&
                (food == null || !_dishRecipes.ContainsKey(food.ID)))
            {
                refillable = true;
                if (source.MaxVolume > 0)
                    sipCap *= Math.Clamp(args.Split.Volume.Float() / source.MaxVolume.Float(), 0f, 1f);

                if (!ReferenceEquals(portion.RefillableSource, source))
                {
                    portion.Eaters.Clear();
                    portion.RefillableSource = source;
                }

                portion.WasEmpty = source.Volume <= 0;
            }

            if (!portion.Eaters.TryGetValue(ent.Owner, out var existing))
            {
                existing = new MedievalDietPortionProgress();
                portion.Eaters.Add(ent.Owner, existing);
            }

            progress = existing;
        }

        var foodGroups = food == null ? null : GetGroups(food.ID);
        var isFood = edibleType == IngestionSystem.Food || rawGroup != null || foodGroups is { Count: > 0 } ||
            HasComp<ProduceComponent>(args.Food) || HasDietReagent(args.Split, profile);
        if (satiety > 0 && isFood)
            progress.FatigueScale ??= NextFatigueScale(ent, args.Food);

        var scale = progress.FatigueScale ?? 1f;
        MedievalFavoriteDishComponent? favorite = null;
        if (food != null &&
            TryComp<MedievalFavoriteDishComponent>(ent, out var preferred) &&
            _dishRecipes.TryGetValue(food.ID, out var recipe) && recipe.ID == preferred.Recipe.Id)
            favorite = preferred;
        var produceFraction = 0f;
        if (satiety > 0 && food is { } produce &&
            _groups.Any(group => group.ProduceUnits.ContainsKey(produce.ID)))
        {
            produceFraction = ConsumeProduceFraction(args.Food, diet, satiety);
        }

        if (scale < 1f)
            ReduceSatiety(args.Split, Math.Max(scale, diet.MinSatiety), rawGroup == null ? (ProtoId<ReagentPrototype>?)null : diet.RawProtein);

        _gained.Clear();
        if (food != null && foodGroups != null)
        {
            var groups = foodGroups;
            var hasExtraRawGroup = rawGroup != null && !groups.Contains(rawGroup.ID);
            var share = satiety * scale / Math.Max(1, groups.Count + (hasExtraRawGroup ? 1 : 0));
            if (HasComp<ProduceComponent>(args.Food))
                share *= diet.ProduceScale;

            // a dish splits its satiety between its groups
            foreach (var group in groups)
            {
                var amount = share;
                if (_proto.TryIndex(group, out var groupProto) &&
                    groupProto.ProduceUnits.TryGetValue(food.ID, out var units))
                {
                    amount = units * produceFraction * scale;
                }

                _gained[group] = amount;
            }

            if (rawGroup != null)
                _gained[rawGroup.ID] = share;
        }

        foreach (var group in _groups)
        {
            if (_gained.ContainsKey(group.ID) || profile?.Allows(group.ID) == false)
                continue;

            var amount = 0f;
            foreach (var reagent in group.Reagents)
            {
                amount += args.Split.GetTotalPrototypeQuantity(reagent).Float();
            }

            if (profile != null && profile.ExtraReagents.TryGetValue(group.ID, out var extra))
            {
                foreach (var reagent in extra)
                    if (!group.Reagents.Contains(reagent))
                        amount += args.Split.GetTotalPrototypeQuantity(reagent).Float();
            }

            if (amount > 0)
                _gained[group.ID] = amount * diet.ReagentSatiety * scale;
        }

        foreach (var (group, amount) in _gained)
        {
            if (amount <= 0 || profile?.Allows(group) == false)
                continue;

            var fillScale = _proto.TryIndex(group, out var groupProto) ? groupProto.FillScale : 1f;
            if (profile != null && profile.NativeGroups.Contains(group) &&
                (profile.NativeFoods.Count == 0 || food != null && MatchesEntity(food.ID, profile.NativeFoods)))
                fillScale *= profile.NativeFillScale;

            if (favorite != null)
                fillScale *= favorite.FillScale;

            var given = progress.Given.GetValueOrDefault(group);
            var limit = refillable ? sipCap : Math.Max(0f, diet.MaxFillPerFood - given);
            var add = Math.Min(amount * fillScale / diet.UnitsPerBar, limit);
            if (add <= 0)
                continue;

            if (!refillable)
                progress.Given[group] = given + add;
            var previousFill = diet.Fill.GetValueOrDefault(group);
            diet.Fill[group] = Math.Min(1f, previousFill + add);
            if (favorite != null && !progress.FavoriteNotified)
                progress.FavoriteGain += diet.Fill[group] - previousFill;
        }

        if (favorite != null && !progress.FavoriteNotified && scale >= 1f &&
            progress.FavoriteGain >= favorite.NoticeFill)
        {
            progress.FavoriteNotified = true;
            _popup.PopupEntity(Loc.GetString("medieval-diet-favorite-popup"), ent, ent);
        }

        UpdateLevel(ent);
        Dirty(ent);
    }

    private void OnPortionSolutionChanged(Entity<MedievalDietPortionComponent> ent, ref SolutionContainerChangedEvent args)
    {
        if (!ReferenceEquals(ent.Comp.RefillableSource, args.Solution))
            return;

        if (args.Solution.Volume <= 0)
            ent.Comp.WasEmpty = true;
        else if (ent.Comp.WasEmpty)
        {
            ent.Comp.Eaters.Clear();
            ent.Comp.WasEmpty = false;
        }
    }

    private bool HasDietReagent(Solution split, MedievalDietProfilePrototype? profile)
    {
        foreach (var group in _groups)
        {
            if (profile?.Allows(group.ID) == false)
                continue;

            if (group.Reagents.Any(reagent => split.GetTotalPrototypeQuantity(reagent) > 0))
                return true;

            if (profile != null && profile.ExtraReagents.TryGetValue(group.ID, out var extra) &&
                extra.Any(reagent => split.GetTotalPrototypeQuantity(reagent) > 0))
                return true;
        }

        return false;
    }

    private MedievalFoodGroupPrototype? GetRawGroup(string food, EntityUid? stomach, MedievalDietComponent diet)
    {
        if (stomach is not { } uid)
            return null;

        foreach (var group in _groups)
        {
            if (!MatchesEntity(food, group.RawEntities) || MatchesEntity(food, group.ExcludeEntities) ||
                MatchesEntity(food, group.Entities))
                continue;

            var condition = new OrganType { Type = diet.RawMetabolizer.Id };
            return _effects.OrganCondition(condition, (uid, null)) ? group : null;
        }

        return null;
    }

    private float ConsumeProduceFraction(EntityUid food, MedievalDietComponent diet, float satiety)
    {
        if (!TryComp<MedievalProduceDietComponent>(food, out var produce))
        {
            if (!_solutions.TryGetSolution(food, diet.ProduceSolution, out _, out var remaining))
                return 0f;

            produce = AddComp<MedievalProduceDietComponent>(food);
            produce.InitialSatiety = satiety + GetSatiety(remaining);
        }

        // A shared or refilled fruit keeps the same budget.
        var fraction = Math.Min(produce.RemainingFraction, satiety / produce.InitialSatiety);
        produce.RemainingFraction -= fraction;
        return fraction;
    }

    private float GetSatiety(Solution solution)
    {
        var total = 0f;
        foreach (var quantity in solution.Contents)
        {
            if (_satiety.TryGetValue(quantity.Reagent.Prototype, out var factor))
                total += quantity.Quantity.Float() * factor;
        }

        return total;
    }

    private float NextFatigueScale(Entity<MedievalDietComponent> ent, EntityUid food)
    {
        var diet = ent.Comp;
        if (MetaData(food).EntityPrototype is not { } proto || diet.FatigueSteps.Count <= 1 || diet.FatigueDecayTime <= TimeSpan.Zero)
            return 1f;

        DecayFatigue(diet, _timing.CurTime);
        var remaining = diet.Fatigue.GetValueOrDefault(proto.ID);
        var maxStep = diet.FatigueSteps.Count - 1;
        var step = Math.Min((int) Math.Ceiling(remaining / diet.FatigueDecayTime), maxStep);
        var next = remaining + diet.FatigueDecayTime;
        var maximum = diet.FatigueDecayTime * maxStep;
        diet.Fatigue[proto.ID] = next < maximum ? next : maximum;

        if (step > 0)
            _popup.PopupEntity(Loc.GetString("medieval-diet-fatigue-popup", ("food", food)), ent, ent);

        return diet.FatigueSteps[step];
    }

    private void ReduceSatiety(Solution solution, float keep, ProtoId<ReagentPrototype>? rawProtein)
    {
        foreach (var quantity in solution.Contents.ToArray())
        {
            if (_satiety.ContainsKey(quantity.Reagent.Prototype) || rawProtein is { } raw && raw.Id == quantity.Reagent.Prototype)
                solution.RemoveReagent(quantity.Reagent, quantity.Quantity * (1f - keep));
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MedievalDietComponent>();
        while (query.MoveNext(out var uid, out var diet))
        {
            if (diet.BloodDiet || now < diet.NextUpdate)
                continue;

            diet.NextUpdate = now + diet.UpdateInterval;
            DecayFatigue(diet, now);
            if (!TryComp<HungerComponent>(uid, out var hunger))
            {
                if (diet.LastHunger >= 0f || diet.Level > 0)
                {
                    diet.LastHunger = -1f;
                    diet.Level = 0;
                    _alerts.ClearAlert(uid, diet.Alert);
                    Dirty(uid, diet);
                }

                continue;
            }

            var restored = diet.LastHunger < 0f;
            var drained = Drain(diet, hunger);
            var levelChanged = UpdateLevel((uid, diet), hunger);
            if (restored)
                _alerts.ShowAlert(uid, diet.Alert, (short) diet.Level);
            if (drained || levelChanged)
                Dirty(uid, diet);
        }
    }

    // bars go down only while hunger is spent
    private bool Drain(MedievalDietComponent diet, HungerComponent hunger)
    {
        var current = _hunger.GetHunger(hunger);
        if (diet.LastHunger < 0f)
        {
            diet.LastHunger = current;
            return false;
        }

        var spent = diet.LastHunger - current;
        diet.LastHunger = current;
        if (spent <= 0 || diet.Fill.Count == 0)
            return false;

        var profile = _bonuses.GetProfile(diet);
        var loss = spent / diet.UnitsPerBar * (profile?.DrainScale ?? 1f);
        foreach (var group in _groups)
        {
            if (!diet.Fill.TryGetValue(group.ID, out var fill))
                continue;

            var drainScale = profile?.GroupDrainScales.GetValueOrDefault(group.ID, 1f) ?? 1f;
            fill -= loss * group.DrainRate * drainScale;
            if (fill <= 0)
                diet.Fill.Remove(group.ID);
            else
                diet.Fill[group.ID] = fill;
        }

        return true;
    }

    private void DecayFatigue(MedievalDietComponent diet, TimeSpan now)
    {
        var elapsed = now - diet.LastFatigueUpdate;
        diet.LastFatigueUpdate = now;
        if (elapsed <= TimeSpan.Zero || diet.Fatigue.Count == 0)
            return;

        if (diet.FatigueDecayTime <= TimeSpan.Zero)
        {
            diet.Fatigue.Clear();
            return;
        }

        _fatigueKeys.Clear();
        _fatigueKeys.AddRange(diet.Fatigue.Keys);
        foreach (var food in _fatigueKeys)
        {
            var fatigue = diet.Fatigue[food] - elapsed;
            if (fatigue <= TimeSpan.Zero)
                diet.Fatigue.Remove(food);
            else
                diet.Fatigue[food] = fatigue;
        }
    }

    private bool UpdateLevel(Entity<MedievalDietComponent> ent, HungerComponent? hunger = null)
    {
        var diet = ent.Comp;
        var level = 0;
        if (Resolve(ent, ref hunger, false) && _hunger.GetHungerThreshold(hunger) > diet.HungryThreshold)
        {
            var profile = _bonuses.GetProfile(diet);
            if (profile != null && profile.AllowedGroups.Count > 0 && profile.LevelFillThresholds.Count > 0)
            {
                foreach (var threshold in profile.LevelFillThresholds)
                {
                    if (!profile.AllowedGroups.All(group => diet.Fill.GetValueOrDefault(group) >= threshold))
                        break;

                    level++;
                }
            }
            else
            {
                var points = diet.Fill.Count(pair => profile?.Allows(pair.Key) != false && pair.Value >= diet.MinFill);
                level = diet.LevelThresholds.Count(threshold => points >= threshold);
            }
        }

        if (level == diet.Level)
            return false;

        diet.Level = level;
        _alerts.ShowAlert(ent.Owner, diet.Alert, (short) level);
        return true;
    }

    public IReadOnlyCollection<ProtoId<MedievalFoodGroupPrototype>> GetGroups(string foodId)
    {
        if (_foodGroups.TryGetValue(foodId, out var cached))
            return cached;

        var result = new HashSet<ProtoId<MedievalFoodGroupPrototype>>();
        AddDirectGroups(foodId, result, true);

        // a cauldron dish counts the groups of its core
        if (_dishRecipes.TryGetValue(foodId, out var recipe))
        {
            foreach (var ingredient in recipe.Ingredients)
            {
                if (ingredient.Id is { } id)
                    AddDirectGroups(id, result, false);

                foreach (var option in ingredient.Ids)
                {
                    AddDirectGroups(option, result, false);
                }

                if (ingredient.Tag is not { } tag)
                    continue;

                foreach (var group in _groups)
                {
                    if (group.Tags.Contains(tag))
                        result.Add(group.ID);
                }
            }
        }

        foreach (var group in _groups)
        {
            if (MatchesEntity(foodId, group.ExcludeEntities))
                result.Remove(group.ID);
        }

        _foodGroups[foodId] = result;
        return result;
    }

    private void AddDirectGroups(string protoId, HashSet<ProtoId<MedievalFoodGroupPrototype>> result, bool useExcludes)
    {
        if (!_proto.TryIndex<EntityPrototype>(protoId, out var proto))
            return;

        IReadOnlySet<ProtoId<TagPrototype>>? tags = null;
        if (proto.TryGetComponent<TagComponent>(out var tagComp, EntityManager.ComponentFactory))
            tags = tagComp.Tags;

        foreach (var group in _groups)
        {
            if (MatchesEntity(protoId, group.ExcludeEntities))
                continue;

            // listed entities win over tags and excludes
            if (MatchesEntity(protoId, group.Entities))
            {
                result.Add(group.ID);
                continue;
            }

            if (useExcludes && (MatchesEntity(protoId, group.RawEntities) || tags != null && group.ExcludeTags.Any(tags.Contains)))
                continue;

            if (tags != null && group.Tags.Any(tags.Contains))
                result.Add(group.ID);
        }
    }

    private bool MatchesEntity(string protoId, List<EntProtoId> entities)
    {
        if (entities.Count == 0)
            return false;

        foreach (var (id, _) in _proto.EnumerateAllParents<EntityPrototype>(protoId, includeSelf: true))
        {
            if (entities.Contains(id))
                return true;
        }

        return false;
    }
}
