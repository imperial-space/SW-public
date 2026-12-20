using Content.Server.Fluids.EntitySystems;
using Content.Server.Popups;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Interaction;
using Robust.Shared.Audio.Systems;

namespace Content.Server.Imperial.Medieval.Cooking;

public sealed class MedievalChurnSystem : SharedMedievalChurnSystem
{
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly PuddleSystem _puddle = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly MedievalSoundFadeSystem _fade = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalChurnComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<MedievalChurnComponent, MedievalChurnDoAfterEvent>(OnChurnDoAfter);
        SubscribeLocalEvent<MedievalChurnComponent, ExaminedEvent>(OnExamined);
    }

    private void OnInteractHand(EntityUid uid, MedievalChurnComponent churn, InteractHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        ResetIfStuck(uid, churn);
        if (churn.Churning)
        {
            _popup.PopupEntity(Loc.GetString("medieval-churn-busy"), uid, args.User);
            return;
        }

        if (SpillForeign(uid, churn))
        {
            _popup.PopupEntity(Loc.GetString("medieval-churn-spilled"), uid, args.User);
            return;
        }

        var portions = GetPortions(uid, churn);
        if (portions == 0)
        {
            _popup.PopupEntity(Loc.GetString("medieval-churn-need-milk", ("amount", churn.PerResult)), uid, args.User);
            return;
        }

        var time = GetChurnTime(churn, portions);
        var doAfter = new DoAfterArgs(EntityManager, args.User, time, new MedievalChurnDoAfterEvent(), uid, target: uid)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
        };

        if (!_doAfter.TryStartDoAfter(doAfter, out var id))
            return;

        churn.Churning = true;
        churn.ChurnDoAfter = id;
        churn.Portions = portions;
        if (churn.ChurnSound != null)
            churn.ChurnStream = _audio.PlayPvs(churn.ChurnSound, uid, churn.ChurnSound.Params.WithLoop(true))?.Entity;

        _appearance.SetData(uid, MedievalChurnVisuals.Working, true);
    }

    private void OnChurnDoAfter(EntityUid uid, MedievalChurnComponent churn, MedievalChurnDoAfterEvent args)
    {
        StopChurning(uid, churn);

        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;

        // milk added after the start does not count
        var portions = Math.Min(churn.Portions, GetPortions(uid, churn));
        if (portions == 0 || !SolutionContainer.TryGetSolution(uid, churn.Solution, out var soln))
            return;

        SolutionContainer.RemoveReagent(soln.Value, churn.Reagent.Id, churn.PerResult * portions);

        for (var i = 0; i < portions; i++)
        {
            var result = Spawn(churn.Result, Transform(uid).Coordinates);
            _hands.PickupOrDrop(args.User, result, dropNear: true);
        }

        _popup.PopupEntity(Loc.GetString("medieval-churn-done", ("count", portions)), uid, args.User);
    }

    private void OnExamined(EntityUid uid, MedievalChurnComponent churn, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !SolutionContainer.TryGetSolution(uid, churn.Solution, out _, out var solution))
            return;

        args.PushMarkup(Loc.GetString("medieval-churn-examine",
            ("amount", solution.GetTotalPrototypeQuantity(churn.Reagent.Id)), ("max", solution.MaxVolume)));
    }

    private void StopChurning(EntityUid uid, MedievalChurnComponent churn)
    {
        churn.Churning = false;
        churn.ChurnDoAfter = null;
        churn.ChurnStream = _fade.FadeOut(churn.ChurnStream, churn.SoundFadeTime);
        _appearance.SetData(uid, MedievalChurnVisuals.Working, false);
    }

    // the churner may be deleted without a cancel event
    private void ResetIfStuck(EntityUid uid, MedievalChurnComponent churn)
    {
        if (churn.Churning && !_doAfter.IsRunning(churn.ChurnDoAfter))
            StopChurning(uid, churn);
    }

    // anything else that got in, for example by spiking, is poured out
    private bool SpillForeign(EntityUid uid, MedievalChurnComponent churn)
    {
        if (!SolutionContainer.TryGetSolution(uid, churn.Solution, out var soln, out var solution))
            return false;

        foreach (var reagent in solution.Contents)
        {
            if (reagent.Reagent.Prototype == churn.Reagent.Id)
                continue;

            var spilled = SolutionContainer.SplitSolution(soln.Value, solution.Volume);
            _puddle.TrySpillAt(uid, spilled, out _);
            return true;
        }

        return false;
    }

    private int GetPortions(EntityUid uid, MedievalChurnComponent churn)
    {
        if (churn.PerResult <= 0 || !SolutionContainer.TryGetSolution(uid, churn.Solution, out _, out var solution))
            return 0;

        var amount = solution.GetTotalPrototypeQuantity(churn.Reagent.Id);
        return (int) MathF.Floor(amount.Float() / churn.PerResult.Float());
    }

    private static float GetChurnTime(MedievalChurnComponent churn, int portions)
    {
        var times = churn.ChurnTimes;
        if (times.Count == 0)
            return 0f;

        return times[Math.Clamp(portions, 1, times.Count) - 1];
    }
}
