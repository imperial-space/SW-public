using System.Linq;
using Content.Shared.DoAfter;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class VotiveDistractionComponent : Component;

public sealed partial class LastBellsSystem
{
    private readonly Dictionary<EntityUid, TimeSpan> _lures = new();
    private readonly Dictionary<EntityUid, TimeSpan> _trails = new();

    private bool PatientValid(Consignment order) =>
        order.PatientId is { } id && Living(order.Patient) && Account(order.Patient) == id &&
        !_evacuated.Contains(id) && !_rescuedPatients.Contains(id);

    private bool AtRisk(EntityUid patient)
    {
        var here = _transform.GetMapCoordinates(patient);
        return _fronts.Any(f => !f.Done && f.Until > Now && Present(f.Site.Position.EntityId) &&
                   f.Kind != Disaster.Blight && here.InRange(f.Site.Position.ToMap(EntityManager, _transform),
                       f.Kind == Disaster.Flood && !f.Deep ? 4 : 7)) ||
               _lookup.GetEntitiesInRange(here, 10).Any(uid => LegendFoe(uid) && LivingThreat(uid) &&
                   _interaction.InRangeUnobstructed(patient, uid, 10, overlapCheck: false));
    }

    private bool CanEscort(Pilgrim p, out EntityUid patient)
    {
        patient = default;
        if (p is not { God: Patron.Soma, Stage: 2, Carrying: false } ||
            !TryComp<PullerComponent>(p.User, out var puller) || puller.Pulling is not { } target ||
            target == p.Witness || target == p.DeliveredPatient || !Living(target) || !_mobs.IsCritical(target) ||
            Account(target) is not { } id || id == p.Vow.Account || _rescuedPatients.Contains(id) ||
            _evacuated.Contains(id) || !Reach(p.User, target) || !AtRisk(target) ||
            !HasDestination(_transform.GetMapCoordinates(target)))
            return false;
        patient = target;
        return true;
    }

    internal bool BeginEscort(Pilgrim p, EntityUid patient)
    {
        if (CurrentVow(p.User) != p || !CanEscort(p, out var actual) || actual != patient)
            return false;
        StartLoad(p, patient);
        p.Load = new Consignment(_transform.GetMapCoordinates(patient))
        {
            Patient = patient,
            PatientId = Account(patient),
        };
        ResetOathPrompt(p);
        Notice(p, StepText(p));
        GuidedShrine(p.User);
        return true;
    }

    private void InitializeDecoys()
    {
        SubscribeLocalEvent<VotiveLoadComponent, GetVerbsEvent<AlternativeVerb>>(OfferLure);
        SubscribeLocalEvent<VotiveDistractionComponent, RefreshMovementSpeedModifiersEvent>((uid, _, ev) =>
        {
            if (_lures.GetValueOrDefault(uid) > Now && LegendFoe(uid))
                ev.ModifySpeed(0.5f);
        });
    }

    private void OfferLure(Entity<VotiveLoadComponent> target, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || target.Comp.Devotee != args.User ||
            CurrentVow(args.User) is not { God: Patron.Zaigo, Load: { Lured: false, Working: false } load } p ||
            load.Item != target.Owner)
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("nine-decoy-lay"),
            Act = () => LayLure(p, load, target.Owner),
        });
    }

    private bool CanLay(Pilgrim p, Consignment order, EntityUid cart) =>
        CurrentVow(p.User) == p && p.Load == order && !order.Lured && order.Item == cart &&
        Reach(p.User, cart) && Transform(cart).GridUid != null && Beyond(order.From, cart, 6) &&
        !Actors<NineShrineComponent>().Any(s => InReach(cart, s.Uid, 4));

    private async void LayLure(Pilgrim p, Consignment order, EntityUid cart)
    {
        if (order.Working || CurrentVow(p.User) != p || p.Load != order)
            return;
        if (!CanLay(p, order, cart))
        {
            Notice(p, Loc.GetString("nine-decoy-far"));
            return;
        }
        var at = _transform.GetMapCoordinates(cart);
        var work = new DoAfterArgs(EntityManager, p.User, 4, new AwaitedDoAfterEvent(), null, cart)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
        };
        order.Working = true;
        try
        {
            if (await _doAfter.WaitDoAfter(work) != DoAfterStatus.Finished || !CanLay(p, order, cart) ||
                !_transform.GetMapCoordinates(cart).InRange(at, 1))
                return;
            order.Lured = true;
            var until = Now + Seconds(20);
            var position = _transform.ToCoordinates(Transform(cart).GridUid!.Value, at);
            _trails[Spawn("MedievalVotiveTrail", position)] = until;
            var count = 0;
            foreach (var foe in _lookup.GetEntitiesInRange(at, 12).Where(LegendFoe).ToArray())
            {
                if (!LivingThreat(foe) || _lures.ContainsKey(foe) ||
                    !_interaction.InRangeUnobstructed(cart, foe, 12, overlapCheck: false))
                    continue;
                _lures.Add(foe, until);
                EnsureComp<VotiveDistractionComponent>(foe);
                _movement.RefreshMovementSpeedModifiers(foe);
                count++;
            }
            _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", cart);
            ResetOathPrompt(p);
            Notice(p, Loc.GetString("nine-decoy-laid", ("count", count)));
            GuidedShrine(p.User);
        }
        finally
        {
            order.Working = false;
        }
    }

    private void TickDecoys()
    {
        if (_trails.Count == 0 && _lures.Count == 0)
            return;
        foreach (var (uid, until) in _trails.ToArray())
        {
            if (until > Now)
                continue;
            if (Present(uid))
                QueueDel(uid);
            _trails.Remove(uid);
        }
        foreach (var (uid, until) in _lures.ToArray())
        {
            if (until > Now && LegendFoe(uid))
                continue;
            _lures.Remove(uid);
            if (!Present(uid))
                continue;
            RemComp<VotiveDistractionComponent>(uid);
            _movement.RefreshMovementSpeedModifiers(uid);
        }
    }
}
