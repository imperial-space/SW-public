using System.Linq;
using Content.Server.Destructible;
using Content.Server.Players.RateLimiting;
using Content.Server.Popups;
using Content.Server.Stack;
using Content.Shared.ActionBlocker;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Destructible;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.CCVar;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Interaction;
using Content.Shared.Players.RateLimiting;
using Content.Shared.Stacks;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Cooking;

public sealed class MedievalCookingPotSystem : EntitySystem
{
    private const float TickInterval = 1f;
    private const string MessKey = "mess";
    private const string TakeRateLimitKey = "MedievalPotTake";

    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly PlayerRateLimitManager _rateLimit = default!;
    [Dependency] private readonly ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private readonly MedievalHearthSystem _hearth = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly StackSystem _stack = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TagSystem _tag = default!;
    [Dependency] private readonly MedievalPotDishSystem _dishes = default!;

    private readonly List<EntityUid> _free = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalCookingPotComponent, ComponentInit>(OnInit);
        // fuel goes to the fire first
        SubscribeLocalEvent<MedievalCookingPotComponent, InteractUsingEvent>(OnInteractUsing, after: new[] { typeof(MedievalHearthSystem) });
        SubscribeLocalEvent<MedievalCookingPotComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<MedievalCookingPotComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<MedievalCookingPotComponent, DestructionEventArgs>(OnDestroyed);
        SubscribeLocalEvent<MedievalCookingPotComponent, SolutionContainerChangedEvent>(OnSolutionChanged);
        SubscribeLocalEvent<MedievalCookingPotComponent, MedievalPotEmptyDoAfterEvent>(OnEmptyDoAfter);
        SubscribeNetworkEvent<MedievalPotTakeRequestEvent>(OnTakeRequest);

        _rateLimit.Register(TakeRateLimitKey,
            new RateLimitRegistration(MedievalCCVars.PotTakeRateLimitPeriod, MedievalCCVars.PotTakeRateLimitCount, null));
    }

    private void OnInit(EntityUid uid, MedievalCookingPotComponent pot, ComponentInit args)
    {
        pot.Ingredients = _container.EnsureContainer<Container>(uid, pot.ContainerId);
    }

    private void OnSolutionChanged(EntityUid uid, MedievalCookingPotComponent pot, ref SolutionContainerChangedEvent args)
    {
        ContentsChanged(uid, pot, false);
    }

    private void OnDestroyed(EntityUid uid, MedievalCookingPotComponent pot, DestructionEventArgs args)
    {
        _container.EmptyContainer(pot.Ingredients, force: true, destination: _transform.GetMoverCoordinates(uid));
    }

    private void OnInteractUsing(EntityUid uid, MedievalCookingPotComponent pot, InteractUsingEvent args)
    {
        if (args.Handled || !MedievalStoveZones.Contains(_transform, Transform(uid).Coordinates, pot.Zone, args.ClickLocation))
            return;

        if (_whitelist.IsWhitelistPass(pot.BowlWhitelist, args.Used))
        {
            // filled bowls are for pouring, handled elsewhere
            var done = pot.State is MedievalPotState.Ready or MedievalPotState.Burnt;
            if (!done && !IsBowlEmpty(args.Used, pot))
                return;

            args.Handled = true;
            Serve(uid, pot, args.User, args.Used);
            return;
        }

        if (_whitelist.IsWhitelistPass(pot.IngredientWhitelist, args.Used)
            && !_whitelist.IsBlacklistPass(pot.IngredientBlacklist, args.Used))
        {
            args.Handled = true;
            AddIngredient(uid, pot, args.User, args.Used);
        }
    }

    private void OnGetVerbs(EntityUid uid, MedievalCookingPotComponent pot, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || (pot.State == MedievalPotState.Empty && !HasContents(uid, pot)))
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("medieval-pot-verb-empty"),
            Act = () => StartEmptying(uid, pot, user)
        });
    }

    private void StartEmptying(EntityUid uid, MedievalCookingPotComponent pot, EntityUid user)
    {
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, pot.EmptyDelay, new MedievalPotEmptyDoAfterEvent(), uid, target: uid)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
        });
    }

    private void OnEmptyDoAfter(EntityUid uid, MedievalCookingPotComponent pot, MedievalPotEmptyDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        Reset(uid, pot);
        _popup.PopupEntity(Loc.GetString("medieval-pot-emptied"), uid, args.User);
    }

    private void OnExamined(EntityUid uid, MedievalCookingPotComponent pot, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(pot.State switch
        {
            MedievalPotState.Cooking => "medieval-pot-examine-cooking",
            MedievalPotState.Ready => "medieval-pot-examine-ready",
            MedievalPotState.Burnt => "medieval-pot-examine-burnt",
            _ => "medieval-pot-examine-idle"
        }));

        if (pot.State is MedievalPotState.Ready or MedievalPotState.Burnt)
        {
            args.PushMarkup(Loc.GetString("medieval-pot-examine-portions", ("count", pot.Portions)));
            return;
        }

        args.PushMarkup(Loc.GetString("medieval-pot-examine-water",
            ("count", GetWaterMeasures(uid, pot)), ("max", GetMaxWaterMeasures(uid, pot))));

        if (pot.Ingredients.ContainedEntities.Count == 0)
            return;

        var names = pot.Ingredients.ContainedEntities.Select(item => MetaData(item).EntityName);
        args.PushMarkup(Loc.GetString("medieval-pot-examine-contents", ("items", string.Join(", ", names))));
    }

    private void AddIngredient(EntityUid uid, MedievalCookingPotComponent pot, EntityUid user, EntityUid item)
    {
        if (pot.State is MedievalPotState.Ready or MedievalPotState.Burnt)
        {
            _popup.PopupEntity(Loc.GetString("medieval-pot-has-dish"), uid, user);
            return;
        }

        if (pot.Ingredients.ContainedEntities.Count >= pot.MaxIngredients)
        {
            _popup.PopupEntity(Loc.GetString("medieval-pot-full"), uid, user);
            return;
        }

        if (CountOfProduct(pot, item) >= pot.MaxPerProduct)
        {
            _popup.PopupEntity(Loc.GetString("medieval-pot-too-many", ("item", MetaData(item).EntityName)), uid, user);
            return;
        }

        // one unit from a stack at a time
        if (TryComp<StackComponent>(item, out var stack) && stack.Count > 1)
        {
            if (_stack.Split(item, 1, Transform(user).Coordinates, stack) is not { } unit)
                return;

            if (!_container.Insert(unit, pot.Ingredients))
            {
                _stack.TryAdd(unit, item);
                return;
            }
        }
        else if (!_hands.TryDropIntoContainer(user, item, pot.Ingredients))
        {
            return;
        }

        _popup.PopupEntity(Loc.GetString("medieval-pot-added", ("item", MetaData(item).EntityName)), uid, user);
        _audio.PlayPvs(pot.AddSound, uid);
        ContentsChanged(uid, pot, true);
    }

    private int CountOfProduct(MedievalCookingPotComponent pot, EntityUid item)
    {
        var prototype = MetaData(item).EntityPrototype?.ID;
        var count = 0;
        foreach (var held in pot.Ingredients.ContainedEntities)
        {
            if (MetaData(held).EntityPrototype?.ID == prototype)
                count++;
        }

        return count;
    }

    private void OnTakeRequest(MedievalPotTakeRequestEvent msg, EntitySessionEventArgs args)
    {
        // pot and item come from the client
        if (args.SenderSession.AttachedEntity is not { } user)
            return;

        if (_rateLimit.CountAction(args.SenderSession, TakeRateLimitKey) != RateLimitStatus.Allowed)
            return;

        if (!TryGetEntity(msg.Pot, out var potUid) || !TryGetEntity(msg.Item, out var itemUid))
            return;

        var uid = potUid.Value;
        var item = itemUid.Value;
        if (!TryComp<MedievalCookingPotComponent>(uid, out var pot) || TerminatingOrDeleted(item) || !pot.Ingredients.Contains(item))
            return;

        if (!_actionBlocker.CanInteract(user, uid) || !_interaction.InRangeUnobstructed(user, uid))
            return;

        if (pot.State is MedievalPotState.Ready or MedievalPotState.Burnt)
            return;

        if (!_hands.TryGetEmptyHand(user, out _) || !_container.Remove(item, pot.Ingredients))
            return;

        _hands.PickupOrDrop(user, item);
        ContentsChanged(uid, pot, true);
    }

    private void UpdateVisuals(EntityUid uid, MedievalCookingPotComponent pot)
    {
        if (TerminatingOrDeleted(uid))
            return;

        _appearance.SetData(uid, MedievalPotVisuals.Result, pot.Result?.Id ?? string.Empty);
        _appearance.SetData(uid, MedievalPotVisuals.Portions, pot.Portions);
        _appearance.SetData(uid, MedievalPotVisuals.Water, GetWaterMeasures(uid, pot));
        _appearance.SetData(uid, MedievalPotVisuals.MaxWater, GetMaxWaterMeasures(uid, pot));
        _appearance.SetData(uid, MedievalPotVisuals.OtherLiquid, GetOtherLiquidMeasures(uid, pot));
        _appearance.SetData(uid, MedievalPotVisuals.Tint, GetTint(pot));
    }

    private Color GetTint(MedievalCookingPotComponent pot)
    {
        if (pot.State == MedievalPotState.Burnt)
            return pot.BurntColor;

        if (pot.State == MedievalPotState.Ready && pot.Recipe != null
            && _prototypes.TryIndex<MedievalCookRecipePrototype>(pot.Recipe, out var recipe)
            && recipe.Color is { } color)
        {
            return color;
        }

        return pot.WaterColor;
    }

    private void Serve(EntityUid uid, MedievalCookingPotComponent pot, EntityUid user, EntityUid bowl)
    {
        if (pot.State is not (MedievalPotState.Ready or MedievalPotState.Burnt) || pot.Result is not { } result)
        {
            var key = pot.State == MedievalPotState.Cooking ? "medieval-pot-busy" : "medieval-pot-nothing-to-serve";
            _popup.PopupEntity(Loc.GetString(key), uid, user);
            return;
        }

        if (!IsBowlEmpty(bowl, pot))
        {
            _popup.PopupEntity(Loc.GetString("medieval-pot-bowl-full"), uid, user);
            return;
        }

        var bowlId = MetaData(bowl).EntityPrototype?.ID;
        var sturdy = TryComp<DestructibleComponent>(bowl, out var destructible) && destructible.Thresholds.Count == 0;
        Del(bowl);
        var portion = Spawn(result, Transform(user).Coordinates);
        if (pot.State == MedievalPotState.Ready)
            EntityManager.System<LastBells.LastBellsSystem>().MarkDish(uid, portion);
        if (bowlId != null)
            _dishes.SetBowl(portion, bowlId);
        // unbreakable bowls stay unbreakable
        if (sturdy)
            RemComp<DestructibleComponent>(portion);
        ThinPortion(portion, pot);
        _hands.PickupOrDrop(user, portion);
        var serveSound = GetServeSound(pot);
        if (serveSound != null)
            _audio.PlayPvs(serveSound, uid);

        pot.Portions--;
        if (pot.Portions <= 0)
            ClearDish(uid, pot);
        else
            UpdateVisuals(uid, pot);
    }

    // thin only the food so the bowl still looks full
    private void ThinPortion(EntityUid portion, MedievalCookingPotComponent pot)
    {
        var share = pot.PortionNutrition;
        if (share >= 1f || !_solutions.TryGetSolution(portion, pot.BowlSolution, out var soln, out var contents))
            return;

        foreach (var entry in contents.Contents.ToArray())
        {
            if (entry.Reagent.Prototype == pot.WaterReagent.Id)
                continue;

            _solutions.RemoveReagent(soln.Value, entry.Reagent, entry.Quantity * (1f - share));
        }
    }

    private bool IsBowlEmpty(EntityUid bowl, MedievalCookingPotComponent pot)
    {
        return !_solutions.TryGetSolution(bowl, pot.BowlSolution, out _, out var contents)
            || contents.Volume <= FixedPoint2.Zero;
    }

    private SoundSpecifier? GetServeSound(MedievalCookingPotComponent pot)
    {
        if (pot.State is MedievalPotState.Ready or MedievalPotState.Burnt && pot.Recipe != null
            && _prototypes.TryIndex<MedievalCookRecipePrototype>(pot.Recipe, out var recipe))
            return recipe.SilentServe ? null : recipe.ServeSound ?? pot.ServeSound;

        return pot.ServeSound;
    }

    private void Reset(EntityUid uid, MedievalCookingPotComponent pot)
    {
        _container.CleanContainer(pot.Ingredients);

        if (_solutions.TryGetSolution(uid, pot.SolutionId, out var solution, out _))
            _solutions.RemoveAllSolution(solution.Value);

        ClearDish(uid, pot);
    }

    private void ClearDish(EntityUid uid, MedievalCookingPotComponent pot)
    {
        pot.Portions = 0;
        pot.Result = null;
        pot.Recipe = null;
        pot.Progress = 0f;
        pot.ReadyTimer = 0f;
        pot.Warned = false;
        SetState(uid, pot, MedievalPotState.Empty);
        ContentsChanged(uid, pot, true);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<MedievalCookingPotComponent>();
        while (query.MoveNext(out var uid, out var pot))
        {
            // idle until the contents change
            if (pot.State == MedievalPotState.Burnt || (pot.State != MedievalPotState.Ready && pot.Recipe == null))
                continue;

            pot.TickTimer += frameTime;
            if (pot.TickTimer < TickInterval)
                continue;

            var elapsed = pot.TickTimer;
            pot.TickTimer = 0f;

            if (pot.State == MedievalPotState.Ready)
                TickReady(uid, pot, elapsed);
            else
                TickCooking(uid, pot, elapsed);
        }
    }

    private void TickCooking(EntityUid uid, MedievalCookingPotComponent pot, float elapsed)
    {
        if (pot.Recipe == null)
        {
            SetState(uid, pot, HasContents(uid, pot) ? MedievalPotState.Idle : MedievalPotState.Empty);
            return;
        }

        if (!IsHeated(uid))
        {
            SetState(uid, pot, MedievalPotState.Idle);
            return;
        }

        SetState(uid, pot, MedievalPotState.Cooking);
        pot.Progress += elapsed * pot.CookSpeed;

        _prototypes.TryIndex<MedievalCookRecipePrototype>(pot.Recipe, out var recipe);
        if (pot.Progress >= (recipe?.CookTime ?? pot.MessCookTime))
            Finish(uid, pot, recipe);
    }

    private void TickReady(EntityUid uid, MedievalCookingPotComponent pot, float elapsed)
    {
        if (!IsHeated(uid))
            return;

        pot.ReadyTimer += elapsed;

        if (!pot.Warned && pot.ReadyTimer >= pot.ReadyWindow - pot.WarnBefore)
        {
            pot.Warned = true;
            _popup.PopupEntity(Loc.GetString("medieval-pot-smell"), uid);
            _audio.PlayPvs(pot.WarnSound, uid);
        }

        if (pot.ReadyTimer < pot.ReadyWindow)
            return;

        pot.Result = pot.BurntResult;
        SetState(uid, pot, MedievalPotState.Burnt);
        _popup.PopupEntity(Loc.GetString("medieval-pot-burnt"), uid);
    }

    private void Finish(EntityUid uid, MedievalCookingPotComponent pot, MedievalCookRecipePrototype? recipe)
    {
        pot.Portions = recipe?.Portions ?? pot.MessPortions;
        pot.PortionNutrition = 1f;
        if (recipe != null && TryMatch(recipe, pot.Ingredients.ContainedEntities, out var extras, out var dressings, out var coreShare))
        {
            var basePortions = Math.Max(1, (int) MathF.Round(recipe.Portions * coreShare, MidpointRounding.AwayFromZero));
            var added = Math.Clamp(extras, 0, Math.Max(0, recipe.MaxPortions - basePortions));
            pot.Portions = basePortions + added;
            var satiety = 1f - recipe.ExtraSatietyLoss * added + recipe.DressingSatiety * dressings;
            pot.PortionNutrition = Math.Clamp(satiety, pot.MinPortionNutrition, 1f);
        }

        _container.CleanContainer(pot.Ingredients);

        pot.Result = recipe?.Result ?? pot.MessResult;
        pot.Recipe = recipe?.ID;
        pot.Progress = 0f;
        pot.ReadyTimer = 0f;
        pot.Warned = false;

        SetState(uid, pot, MedievalPotState.Ready);
        // drain after SetState or the solution event looks for a recipe
        if (_solutions.TryGetSolution(uid, pot.SolutionId, out var solution, out _))
            _solutions.RemoveAllSolution(solution.Value);

        _popup.PopupEntity(Loc.GetString("medieval-pot-ready"), uid);
        _audio.PlayPvs(pot.ReadySound, uid);
    }

    // adding or taking an item restarts cooking
    private void ContentsChanged(EntityUid uid, MedievalCookingPotComponent pot, bool restart)
    {
        if (pot.State is MedievalPotState.Ready or MedievalPotState.Burnt)
        {
            UpdateVisuals(uid, pot);
            return;
        }

        var key = FindRecipe(uid, pot)?.ID ?? (IsMess(uid, pot) && !FitsAnyRecipe(uid, pot) ? MessKey : null);
        if (restart || key != pot.Recipe)
        {
            pot.Recipe = key;
            pot.Progress = 0f;
        }

        UpdateVisuals(uid, pot);
        TickCooking(uid, pot, 0f);
    }

    private bool IsHeated(EntityUid uid)
    {
        return TryComp<MedievalHearthComponent>(uid, out var hearth) && _hearth.IsLit(hearth);
    }

    private bool HasContents(EntityUid uid, MedievalCookingPotComponent pot)
    {
        // any liquid, so a pot of beer can be poured out
        return pot.Ingredients.ContainedEntities.Count > 0
            || _solutions.TryGetSolution(uid, pot.SolutionId, out _, out var solution) && solution.Volume > FixedPoint2.Zero;
    }

    private int GetWaterMeasures(EntityUid uid, MedievalCookingPotComponent pot)
    {
        return (int) (GetWater(uid, pot) / Math.Max(1, pot.WaterMeasure));
    }

    private int GetOtherLiquidMeasures(EntityUid uid, MedievalCookingPotComponent pot)
    {
        var total = FixedPoint2.Zero;
        foreach (var liquid in pot.ExtraLiquids)
        {
            total += _solutions.GetTotalPrototypeQuantity(uid, liquid.Id);
        }

        return (int) (total / Math.Max(1, pot.WaterMeasure));
    }

    private int GetMaxWaterMeasures(EntityUid uid, MedievalCookingPotComponent pot)
    {
        if (!_solutions.TryGetSolution(uid, pot.SolutionId, out _, out var solution))
            return 0;

        return (int) (solution.MaxVolume / Math.Max(1, pot.WaterMeasure));
    }

    private FixedPoint2 GetWater(EntityUid uid, MedievalCookingPotComponent pot)
    {
        var total = _solutions.GetTotalPrototypeQuantity(uid, pot.WaterReagent.Id);
        foreach (var liquid in pot.ExtraLiquids)
        {
            total += _solutions.GetTotalPrototypeQuantity(uid, liquid.Id);
        }

        return total;
    }

    // the liquid there is most of, water wins a tie
    private string GetMainLiquid(EntityUid uid, MedievalCookingPotComponent pot)
    {
        var main = pot.WaterReagent.Id;
        var most = _solutions.GetTotalPrototypeQuantity(uid, main);
        foreach (var liquid in pot.ExtraLiquids)
        {
            var amount = _solutions.GetTotalPrototypeQuantity(uid, liquid.Id);
            if (amount <= most)
                continue;

            main = liquid.Id;
            most = amount;
        }

        return main;
    }

    private static bool CooksIn(MedievalCookRecipePrototype recipe, MedievalCookingPotComponent pot, string liquid)
    {
        if (recipe.Liquids.Count == 0)
            return liquid == pot.WaterReagent.Id;

        foreach (var allowed in recipe.Liquids)
        {
            if (allowed.Id == liquid)
                return true;
        }

        return false;
    }

    private FixedPoint2 GetRecipeLiquid(EntityUid uid, MedievalCookingPotComponent pot, MedievalCookRecipePrototype recipe)
    {
        if (recipe.Liquids.Count == 0)
            return _solutions.GetTotalPrototypeQuantity(uid, pot.WaterReagent.Id);

        var total = FixedPoint2.Zero;
        foreach (var liquid in recipe.Liquids)
        {
            total += _solutions.GetTotalPrototypeQuantity(uid, liquid.Id);
        }

        return total;
    }

    private bool IsMess(EntityUid uid, MedievalCookingPotComponent pot)
    {
        return pot.Ingredients.ContainedEntities.Count >= pot.MessMinIngredients && GetWater(uid, pot) >= pot.MessWater;
    }

    // a recipe in the wrong liquid does not count
    private bool FitsAnyRecipe(EntityUid uid, MedievalCookingPotComponent pot)
    {
        var main = GetMainLiquid(uid, pot);
        foreach (var recipe in _prototypes.EnumeratePrototypes<MedievalCookRecipePrototype>())
        {
            if (CooksIn(recipe, pot, main) && TryMatch(recipe, pot.Ingredients.ContainedEntities, out _, out _, out _))
                return true;
        }

        return false;
    }

    private MedievalCookRecipePrototype? FindRecipe(EntityUid uid, MedievalCookingPotComponent pot)
    {
        var items = pot.Ingredients.ContainedEntities;
        if (items.Count == 0)
            return null;

        var main = GetMainLiquid(uid, pot);
        foreach (var recipe in _prototypes.EnumeratePrototypes<MedievalCookRecipePrototype>())
        {
            if (!CooksIn(recipe, pot, main) || GetRecipeLiquid(uid, pot, recipe) < recipe.Water)
                continue;

            if (TryMatch(recipe, items, out _, out _, out _))
                return recipe;
        }

        return null;
    }

    // every core line needs at least one item, Count is the full amount
    private bool TryMatch(MedievalCookRecipePrototype recipe, IReadOnlyList<EntityUid> items,
        out int extras, out int dressings, out float coreShare)
    {
        extras = 0;
        dressings = 0;
        coreShare = 0f;
        _free.Clear();
        _free.AddRange(items);

        var taken = 0;
        var full = 0;

        // narrowest lines first so wide ones don't take their items
        foreach (var line in recipe.Ingredients)
        {
            if (line.Id != null && !TakeMatching(line, _free, ref taken))
                return false;
        }

        foreach (var line in recipe.Ingredients)
        {
            if (line.Id == null && line.Ids.Count > 0 && !TakeMatching(line, _free, ref taken))
                return false;
        }

        foreach (var line in recipe.Ingredients)
        {
            if (line.Id == null && line.Ids.Count == 0 && !TakeMatching(line, _free, ref taken))
                return false;
        }

        foreach (var item in _free)
        {
            var prototype = MetaData(item).EntityPrototype?.ID;
            if (prototype != null && recipe.Extras.Contains(prototype))
                extras++;
            else if (prototype != null && recipe.Dressings.Contains(prototype))
                dressings++;
            else
                return false;
        }

        foreach (var line in recipe.Ingredients)
        {
            full += line.Count;
        }

        coreShare = full > 0 ? (float) taken / full : 1f;
        return true;
    }

    private bool TakeMatching(MedievalCookIngredient line, List<EntityUid> items, ref int taken)
    {
        var got = 0;
        while (got < line.Count)
        {
            var index = items.FindIndex(item => IsIngredient(line, item));
            if (index < 0)
                break;

            items.RemoveAt(index);
            got++;
        }

        taken += got;
        return got > 0;
    }

    private bool IsIngredient(MedievalCookIngredient line, EntityUid item)
    {
        if (line.Id is { } id)
            return MetaData(item).EntityPrototype?.ID == id.Id;

        if (line.Ids.Count > 0)
            return MetaData(item).EntityPrototype?.ID is { } prototype && line.Ids.Contains(prototype);

        return line.Tag is { } tag && _tag.HasTag(item, tag) && !_tag.HasAnyTag(item, line.ExcludeTags);
    }

    private void SetState(EntityUid uid, MedievalCookingPotComponent pot, MedievalPotState state)
    {
        if (pot.State == state)
            return;

        pot.State = state;
        _appearance.SetData(uid, MedievalPotVisuals.State, state);
        UpdateSimmer(uid, pot);
        UpdateVisuals(uid, pot);
    }

    private void UpdateSimmer(EntityUid uid, MedievalCookingPotComponent pot)
    {
        if (pot.State != MedievalPotState.Cooking)
        {
            pot.SimmerStream = _audio.Stop(pot.SimmerStream);
            return;
        }

        if (pot.SimmerStream == null && pot.SimmerSound != null)
            pot.SimmerStream = _audio.PlayPvs(pot.SimmerSound, uid, pot.SimmerSound.Params.WithLoop(true))?.Entity;
    }
}
