using System.Linq;
using Content.Server.Botany.Components;
using Content.Server.Botany.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Stacks;
using Content.Shared.Verbs;
using Robust.Shared.Audio;

namespace Content.Server.Imperial.Medieval.LastBells;

internal sealed class DeliveredCommission(EntityUid letter, EntityUid recipient) : EntityEventArgs
{
    public readonly EntityUid Letter = letter;
    public readonly EntityUid Recipient = recipient;
}

public sealed partial class LastBellsSystem
{
    [Dependency] private readonly BotanySystem _botany = default!;
    [Dependency] private readonly PlantHolderSystem _plots = default!;
    private readonly HashSet<EntityUid> _nursed = new();

    private void InitializeDeeds()
    {
        SubscribeLocalEvent<VowBearerComponent, DeliveredCommission>((uid, _, ev) =>
        {
            if (CurrentVow(uid) is { God: Patron.Kreza, Stage: 0 } p && Account(ev.Recipient) is { } id &&
                p.Vow.Account != id && _offerings.Add(ev.Letter))
                CompleteDeed(p, ev.Recipient);
        });
        SubscribeLocalEvent<MobStateChangedEvent>(OnVowState);
        SubscribeLocalEvent<MobStateComponent, GetVerbsEvent<AlternativeVerb>>(IdentifyFallen);
        SubscribeLocalEvent<VotiveStoneComponent, GetVerbsEvent<AlternativeVerb>>(ReadMarker);
        InitializeCultivation();
    }

    private void OnVowState(MobStateChangedEvent ev)
    {
        var uid = ev.Target;
        if (ev.NewMobState == MobState.Dead)
            EndVow(uid);
        if (ev.OldMobState != MobState.Critical || ev.NewMobState != MobState.Alive ||
            ev.Origin is not { } medic || uid == medic || Account(uid) is not { } patient ||
            CurrentVow(medic) is not { God: Patron.Soma, Stage: 0 } p ||
            patient == p.Vow.Account || !_nursed.Add(uid))
            return;
        p.Witness = uid;
        CompleteDeed(p, uid);
    }

    private void ReadMarker(Entity<VotiveStoneComponent> ent, ref GetVerbsEvent<AlternativeVerb> args) =>
        OfferMemorial(ent.Owner, ref args);

    private void IdentifyFallen(Entity<MobStateComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (HasComp<HumanoidAppearanceComponent>(ent.Owner) && _mobs.IsDead(ent.Owner))
            OfferMemorial(ent.Owner, ref args);
    }

    private void OfferMemorial(EntityUid target, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract ||
            CurrentVow(args.User) is not { God: Patron.Morbius, Stage: 0 } p)
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("nine-remember"),
            Act = () => BeginInquiry(p, target),
        });
    }

    internal void GetPilgrimVerbs(Entity<WaystoneComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        FreeJourney(ent, ref args);
        if (!args.CanAccess || !args.CanInteract || CurrentVow(args.User) is not { God: Patron.Kreza, Stage: 1 } p)
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("nine-relight"),
            Act = () =>
            {
                if (CurrentVow(p.User) != p || p.Stage != 1 || !Reach(p.User, ent.Owner) ||
                    !ent.Comp.IsEnable || ent.Comp.CurrentEnergy >= ent.Comp.MaxEnergy ||
                    !Offer(p, Supply.Coal))
                    return;
                ent.Comp.CurrentEnergy = Math.Min(ent.Comp.MaxEnergy, ent.Comp.CurrentEnergy + ent.Comp.EnergyPrice);
                CompleteDeed(p, ent.Owner);
            },
        });
    }

    internal void TickDeeds()
    {
        foreach (var p in _pilgrims.Values.ToArray())
        {
            if (!Present(p.User))
            {
                EndVow(p.User);
                continue;
            }

            if (p is { Stage: 2, Crop: { } crop })
                TickCultivation(p, crop);
            if (p.Inquiry is { } inquiry)
                TickInquiry(p, inquiry);
            if (p.Load != null && (_evacuated.Contains(p.Vow.Account) ||
                p.Load.Escort && !PatientValid(p.Load)))
            {
                var escort = p.Load.Escort;
                DropLoad(p);
                ResetOathPrompt(p);
                if (escort)
                    Notice(p, Loc.GetString("nine-escort-ended"));
            }
            if (p.Watch is { } watch)
            {
                TickWatch(p, watch);
                continue;
            }
            if (p.Carrying && p.Load == null && !Present(p.Origin))
            {
                DropLoad(p);
                ResetOathPrompt(p);
                Notice(p, Loc.GetString("nine-origin-lost"));
            }
            if (p is { God: Patron.Pirks, Stage: 1 })
                TickWorkshop(p);
        }
    }

    private bool InReach(EntityUid a, EntityUid b, float radius) =>
        Present(a) && Present(b) && _transform.GetMapCoordinates(a).InRange(_transform.GetMapCoordinates(b), radius);

    private bool Road(Pilgrim p, EntityUid site) => p.Origin != site && Present(site) &&
        (p.Load != null ? Beyond(p.Load.From, site, 12) :
            Present(p.Origin) && Beyond(_transform.GetMapCoordinates(p.Origin), site, 12));

    private void StartLoad(Pilgrim p, EntityUid site)
    {
        p.Origin = site;
        p.Started = Now;
        p.Carrying = true;
    }

    private void DropLoad(Pilgrim p)
    {
        EndWatch(p);
        p.Table = null;
        RetireLoad(p.Load);
        p.Load = null;
        p.Carrying = false;
        p.Origin = default;
    }

    private void CompleteDeed(Pilgrim p, EntityUid site)
    {
        if (p.Vow.Passed)
            return;
        if (p is { God: Patron.Pirks, Stage: 1 })
            ClearRepair(p);
        var table = p.Stage == 0 && p.Table?.Account != null ? p.Table : null;
        DropLoad(p);
        p.Table = table;
        p.Previous = site;
        p.Stage++;
        RollSeal(p);
        if (p.Stage == 2)
        {
            p.Blessing = _blessed.Add(p.Vow.Account);
            if (p.Blessing)
                Notice(p, Loc.GetString("nine-blessed"));
        }
        else if (p.Stage == 3)
        {
            p.Vow.Merits.Add(Merit.Sacrifice);
            Notice(p, Loc.GetString(p.ReservePlace ? "nine-passed" : "nine-passed-away"));
            CheckElection();
        }
        if (_worshippers.TryGetValue(p.User, out var view))
        {
            view.Reset();
            if (AtShrine(p.User, view))
                ShowShrine(p.User, view);
        }
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Imperial/Medieval/soft_bell_ding.ogg"), p.User);
        Notice(p, StepText(p));
    }

    private bool Offer(Pilgrim p, Supply material, int count = 1) =>
        _hands.GetActiveItem(p.User) is { } item && Material(item) == material && ConsumeGift(item, count);

    private bool ConsumeGift(EntityUid item, int count = 1)
    {
        if (!Present(item) || _offerings.Contains(item) || CompOrNull<StackComponent>(item)?.Unlimited == true ||
            !Spend(item, count))
            return false;
        // A partial stack retains its remaining units. Single objects cannot be submitted twice in the deletion tick.
        if (!HasComp<StackComponent>(item))
            _offerings.Add(item);
        return true;
    }

    private void RollSeal(Pilgrim p)
    {
        p.Number = _random.Next(2, 8);
        p.Right = _random.Next(2, 8);
        p.Seal = _random.Next(3);
        p.Puzzle = _random.Next(1, 4);
    }

    private static bool Puzzle(Pilgrim p) => (p.God, p.Stage) is (Patron.Zaigo, 0) or (Patron.Nexar, 1);

    private static int SealNumber(Pilgrim p, int index) =>
        p.Number + p.Right + (p.God == Patron.Zaigo
            ? index == p.Seal ? p.Puzzle : 0
            : index == p.Seal ? 0 : (index < p.Seal ? -1 : 1) * (p.Puzzle + Math.Abs(index - p.Seal) - 1));

    internal bool ResolveSeal(Pilgrim p, EntityUid site, ShrineAction action)
    {
        if (p.God == Patron.Magnus)
            return ReadSign(p, site, action);

        var index = (int) action - (int) ShrineAction.SignA;
        if (!Puzzle(p) || index is < 0 or > 2 || p.Carrying && !Road(p, site) || CurrentVow(p.User) != p ||
            !Reach(p.User, site) || !HasComp<NineShrineComponent>(site))
            return false;
        var together = p.Table is { } table && SharedCount(table);
        if (together && p.Table!.Site != site)
            return false;
        if (index != p.Seal)
        {
            RollSeal(p);
            if (together)
                TellGuest(p.Table!.Guest, GuestClue(p.Table));
            Notice(p, Loc.GetString("nine-wrong"));
            return true;
        }
        if (together)
            TallySupper(p.Table!);
        CompleteDeed(p, site);
        return true;
    }

    private bool OnProject(EntityUid site, out Project? project)
    {
        project = _projects.FirstOrDefault(pr => pr.Shrine == site && Present(pr.Center.EntityId));
        return project != null;
    }

    internal bool DoDeed(Pilgrim p, EntityUid site, bool toProject = false)
    {
        if (p.Vow.Passed || CurrentVow(p.User) != p || !Reach(p.User, site) || !HasComp<NineShrineComponent>(site))
            return false;
        var item = _hands.GetActiveItem(p.User) ?? EntityUid.Invalid;
        var stack = CompOrNull<StackComponent>(item)?.StackTypeId;
        var proto = Present(item) ? MetaData(item).EntityPrototype?.ID : null;
        switch (p.God, p.Stage)
        {
            case (Patron.Kreza, 0) or (Patron.Soma, 2) or (Patron.Zaigo, 2):
                if (!p.Carrying)
                    return (p.God != Patron.Kreza || stack == "MedievalRevent") && DispatchLoad(p, site, item);
                if (!DeliverLoad(p, site))
                    return false;
                break;
            case (Patron.Kreza, 1):
                if (site == p.Previous || !Offer(p, Supply.Rope))
                    return false;
                break;
            case (Patron.Kreza, 2):
                if (stack != "MedievalRevent" || !ConsumeGift(item, 10))
                    return false;
                break;
            case (Patron.Terra, 0):
                if (!DonateSeeds(p, item))
                    return false;
                break;
            case (Patron.Terra, 1):
                return PlantNursery(p, site);
            case (Patron.Pirks, 0):
                return PublicOrder(p, site);
            case (Patron.Pirks, 1):
                return HeatBracket(p, site);
            case (Patron.Soma, 0):
                if (proto != "MedievalBeeHoneyBandage" || !ConsumeGift(item))
                    return false;
                break;
            case (Patron.Soma, 1):
                if (TryComp<PullerComponent>(p.User, out var puller) && puller.Pulling is { } patient &&
                    patient != p.Witness && Living(patient) && _mobs.IsCritical(patient) &&
                    InReach(patient, site, 4) && Account(patient) is { } patientId && patientId != p.Vow.Account &&
                    _interaction.InRangeUnobstructed(site, patient, 4, overlapCheck: false))
                {
                    p.DeliveredPatient = patient;
                    break;
                }
                if (site == p.Previous || !Offer(p, Supply.Planks, 2))
                    return false;
                break;
            case (Patron.Magnus, 1):
                return PublishChart(p, site);
            case (Patron.Zaigo, 1):
                if (site == p.Previous || !Offer(p, Supply.Rope))
                    return false;
                break;
            case (Patron.Valtor, 0):
                return StartWatch(p, site);
            case (Patron.Valtor, 1):
                if (site == p.Previous || !People().Any(u => u != p.User && InReach(u, site, 4)) &&
                    !Offer(p, Supply.Planks, 2))
                    return false;
                break;
            case (Patron.Valtor, 2):
                if (!p.Carrying)
                    return StartWatch(p, site);
                if (!FinishWatch(p, site))
                    return false;
                break;
            case (Patron.Nexar, 0):
                return SetTable(p, site);
            case (Patron.Nexar, 2):
                if (!GiveMeal(p, site, toProject))
                    return false;
                break;
            default:
                return false;
        }
        FinishDeed(p, site);
        return true;
    }

    private void FinishDeed(Pilgrim p, EntityUid site)
    {
        if (p.Stage == 2 && OnProject(site, out var project) && _trialPlaces.Add(p.Vow.Account))
        {
            p.ReservePlace = true;
            project!.Expansion++;
            Changed(project, p.User);
        }
        CompleteDeed(p, site);
    }
}
