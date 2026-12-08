using Content.Server.Popups;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Destructible;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Server.Imperial.Medieval.Cooking;

public sealed class MedievalMillstonesSystem : EntitySystem
{
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly MedievalSoundFadeSystem _fade = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalMillstonesComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<MedievalMillstonesComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<MedievalMillstonesComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<MedievalMillstonesComponent, MedievalMillGrindDoAfterEvent>(OnGrindDoAfter);
        SubscribeLocalEvent<MedievalMillstonesComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<MedievalMillstonesComponent, DestructionEventArgs>(OnDestroyed);
        SubscribeLocalEvent<MedievalMillstonesComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
    }

    private void OnInit(EntityUid uid, MedievalMillstonesComponent mill, ComponentInit args)
    {
        mill.Grain = _container.EnsureContainer<Container>(uid, mill.ContainerId);
    }

    private void OnInteractUsing(EntityUid uid, MedievalMillstonesComponent mill, InteractUsingEvent args)
    {
        if (args.Handled || FindByInput(mill, MetaData(args.Used).EntityPrototype?.ID) is not { } recipe)
            return;

        args.Handled = true;

        ResetIfStuck(uid, mill);
        var loaded = mill.Grain.ContainedEntities;
        if (mill.Grinding)
        {
            _popup.PopupEntity(Loc.GetString("medieval-mill-busy"), uid, args.User);
            return;
        }

        if (loaded.Count > 0 && LoadedRecipe(mill) != recipe)
        {
            _popup.PopupEntity(Loc.GetString("medieval-mill-other-grain"), uid, args.User);
            return;
        }

        if (loaded.Count >= recipe.Count)
        {
            _popup.PopupEntity(Loc.GetString("medieval-mill-full"), uid, args.User);
            return;
        }

        if (!_hands.TryDropIntoContainer(args.User, args.Used, mill.Grain))
            return;

        _audio.PlayPvs(mill.LoadSound, uid);
        _popup.PopupEntity(Loc.GetString("medieval-mill-load",
            ("count", loaded.Count), ("max", recipe.Count)), uid, args.User);
        UpdateVisuals(uid, mill);
    }

    private void OnInteractHand(EntityUid uid, MedievalMillstonesComponent mill, InteractHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        ResetIfStuck(uid, mill);
        if (mill.Grinding)
        {
            _popup.PopupEntity(Loc.GetString("medieval-mill-busy"), uid, args.User);
            return;
        }

        if (LoadedRecipe(mill) is not { } recipe)
        {
            _popup.PopupEntity(Loc.GetString("medieval-mill-empty"), uid, args.User);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, args.User, GetGrindTime(mill), new MedievalMillGrindDoAfterEvent(), uid, target: uid)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
        };

        if (!_doAfter.TryStartDoAfter(doAfter, out var id))
            return;

        mill.Grinding = true;
        mill.GrindDoAfter = id;
        if (mill.GrindSound != null)
            mill.GrindStream = _audio.PlayPvs(mill.GrindSound, uid, mill.GrindSound.Params.WithLoop(true))?.Entity;

        UpdateVisuals(uid, mill);
    }

    private void OnGrindDoAfter(EntityUid uid, MedievalMillstonesComponent mill, MedievalMillGrindDoAfterEvent args)
    {
        mill.Grinding = false;
        mill.GrindDoAfter = null;
        mill.GrindStream = _fade.FadeOut(mill.GrindStream, mill.SoundFadeTime);

        if (args.Cancelled || args.Handled || LoadedRecipe(mill) is not { } recipe)
        {
            UpdateVisuals(uid, mill);
            return;
        }

        args.Handled = true;

        var share = Math.Min(1f, (float) mill.Grain.ContainedEntities.Count / recipe.Count);
        foreach (var grain in _container.EmptyContainer(mill.Grain))
        {
            Del(grain);
        }

        var flour = Spawn(recipe.Result, Transform(uid).Coordinates);
        ScaleOutput(flour, share);
        _hands.PickupOrDrop(args.User, flour, dropNear: true);
        _popup.PopupEntity(Loc.GetString("medieval-mill-done", ("item", MetaData(flour).EntityName)), uid, args.User);
        UpdateVisuals(uid, mill);
    }

    private void OnExamined(EntityUid uid, MedievalMillstonesComponent mill, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || LoadedRecipe(mill) is not { } recipe)
            return;

        args.PushMarkup(Loc.GetString("medieval-mill-examine",
            ("count", mill.Grain.ContainedEntities.Count), ("max", recipe.Count)));
    }

    private void OnGetVerbs(EntityUid uid, MedievalMillstonesComponent mill, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || mill.Grinding || mill.Grain.ContainedEntities.Count == 0)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("medieval-mill-verb-take"),
            Act = () => TakeGrain(uid, mill, user)
        });
    }

    private void TakeGrain(EntityUid uid, MedievalMillstonesComponent mill, EntityUid user)
    {
        ResetIfStuck(uid, mill);
        if (mill.Grinding || mill.Grain.ContainedEntities.Count == 0)
            return;

        var grain = mill.Grain.ContainedEntities[^1];
        _container.Remove(grain, mill.Grain);
        _hands.PickupOrDrop(user, grain, dropNear: true);
        UpdateVisuals(uid, mill);
    }

    private void OnDestroyed(EntityUid uid, MedievalMillstonesComponent mill, DestructionEventArgs args)
    {
        _container.EmptyContainer(mill.Grain);
    }

    // the grinder may be deleted without a cancel event
    private void ResetIfStuck(EntityUid uid, MedievalMillstonesComponent mill)
    {
        if (!mill.Grinding || _doAfter.IsRunning(mill.GrindDoAfter))
            return;

        mill.Grinding = false;
        mill.GrindDoAfter = null;
        mill.GrindStream = _fade.FadeOut(mill.GrindStream, mill.SoundFadeTime);
        UpdateVisuals(uid, mill);
    }

    private float GetGrindTime(MedievalMillstonesComponent mill)
    {
        var times = mill.GrindTimes;
        if (times.Count == 0)
            return 0f;

        return times[Math.Clamp(mill.Grain.ContainedEntities.Count, 1, times.Count) - 1];
    }

    // a partial load gives a partly filled result
    private void ScaleOutput(EntityUid item, float share)
    {
        if (share >= 1f)
            return;

        foreach (var (_, soln) in _solution.EnumerateSolutions(item))
        {
            _solution.SplitSolution(soln, soln.Comp.Solution.Volume * (1f - share));
        }
    }

    private MedievalMillRecipe? FindByInput(MedievalMillstonesComponent mill, string? id)
    {
        foreach (var recipe in mill.Recipes)
        {
            if (recipe.Input.Id == id)
                return recipe;
        }

        return null;
    }

    // all loaded grain is one kind, the first one decides
    private MedievalMillRecipe? LoadedRecipe(MedievalMillstonesComponent mill)
    {
        if (mill.Grain.ContainedEntities.Count == 0)
            return null;

        return FindByInput(mill, MetaData(mill.Grain.ContainedEntities[0]).EntityPrototype?.ID);
    }

    private void UpdateVisuals(EntityUid uid, MedievalMillstonesComponent mill)
    {
        _appearance.SetData(uid, MedievalMillVisuals.Grain, mill.Grinding ? 0 : mill.Grain.ContainedEntities.Count);
        _appearance.SetData(uid, MedievalMillVisuals.Working, mill.Grinding);
    }
}
