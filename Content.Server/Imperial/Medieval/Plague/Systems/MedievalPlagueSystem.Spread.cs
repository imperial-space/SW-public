using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.IdentityManagement;
using Content.Shared.Imperial.Medieval.Plague;
using Content.Shared.Interaction;
using Content.Shared.Medical;
using Content.Shared.Medical.Healing;
using Content.Shared.Movement.Components;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Physics.Events;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem
{
    private void InitializeSpread()
    {
        SubscribeLocalEvent<MedievalPlagueInfectedComponent, StartCollideEvent>(OnInfectedCollide);
        SubscribeLocalEvent<MedievalPlagueInfectOnHitComponent, ComponentInit>(OnSpreaderInit);
        SubscribeLocalEvent<MedievalPlagueInfectOnHitComponent, MeleeHitEvent>(OnSpreaderHit);
        SubscribeLocalEvent<MedievalPlagueSpreadBlockingComponent, MedievalPlagueInfectionAttemptEvent>(OnBlockerInfectionAttempt);

        SubscribeLocalEvent<MedievalPlagueInfectedComponent, HealingDoAfterEvent>(OnHealingItemUsed,
            after: new[] { typeof(HealingSystem) });
        SubscribeLocalEvent<BloodlettingToolComponent, ExaminedEvent>(OnBloodlettingExamine);
        SubscribeLocalEvent<BloodlettingToolComponent, AfterInteractEvent>(OnBloodlettingUse);
        SubscribeLocalEvent<BloodlettingToolComponent, BloodlettingDoAfterEvent>(OnBloodlettingDoAfter);

        SubscribeLocalEvent<SetContactSpreadModifierEvent>(OnSetContactSpreadMod);
        SubscribeLocalEvent<SetSpreaderChanceEvent>(OnSetSpreaderChance);
        SubscribeLocalEvent<SetPlagueBlockerModifierEvent>(OnSetBlockerMod);
        SubscribeLocalEvent<SetStrapHealResistanceEvent>(OnSetStrapResistance);
        SubscribeLocalEvent<SetPlagueMinSmellLevelEvent>(OnSetBadSmellResistance);
        SubscribeLocalEvent<SetPlagueCureEvent>(OnSetCure);
    }

    private void OnInfectedCollide(EntityUid uid, MedievalPlagueInfectedComponent comp, ref StartCollideEvent args)
    {
        if (!TryComp<MobCollisionComponent>(uid, out var collision) || args.OurFixtureId != collision.FixtureId)
            return;

        if (comp.NextCollideSpread > _timing.CurTime)
            return;

        comp.NextCollideSpread = _timing.CurTime + TimeSpan.FromSeconds(1);
        TryInfect(args.OtherEntity, GetState().ContactSpreadChance);
    }

    private void OnSpreaderInit(EntityUid uid, MedievalPlagueInfectOnHitComponent comp, ComponentInit args)
    {
        if (GetState().Spreaders.ContainsKey(comp.Id))
            comp.Active = true;
    }

    private void OnSpreaderHit(EntityUid uid, MedievalPlagueInfectOnHitComponent comp, MeleeHitEvent args)
    {
        if (!comp.Active)
            return;

        var chance = comp.Chance * GetState().Spreaders.GetValueOrDefault(comp.Id, 1f);

        foreach (var item in args.HitEntities)
            TryInfect(item, chance);
    }

    private void OnBlockerInfectionAttempt(EntityUid uid, MedievalPlagueSpreadBlockingComponent comp, ref MedievalPlagueInfectionAttemptEvent args)
    {
        var mod = Math.Clamp(1f - (1f - comp.Modifier) * GetState().BlockersEfficiency, 0f, 1f);

        args.Probability *= mod;
    }

    private void OnHealingItemUsed(EntityUid uid, MedievalPlagueInfectedComponent comp, ref HealingDoAfterEvent args)
    {
        if (args.Cancelled || !args.Handled ||
            !TryComp<HealingComponent>(args.Used, out var healing) || healing.PlagueProgressionDecayPerUse <= 0)
            return;

        var patient = EnsureComp<MedievalPlaguePatientComponent>(uid);
        var state = GetState();
        if (_mobState.IsDead(uid) || patient.Elapsed < patient.NextItemTreatment) return;
        var amount = Math.Min(healing.PlagueProgressionDecayPerUse, state.MaximumItemDecay) * state.HealItemModifier;
        TryProgressInfection(uid, -amount, comp);
        patient.NextItemTreatment = patient.Elapsed + state.ItemTreatmentCooldown;
    }

    private void OnBloodlettingExamine(EntityUid uid, BloodlettingToolComponent comp, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || comp.Result == BloodlettingResult.None)
            return;

        args.PushMarkup(Loc.GetString($"plague-bloodletting-tool-examine-{comp.Result.ToString().ToLower()}"), -1);
    }

    private void OnBloodlettingUse(EntityUid uid, BloodlettingToolComponent comp, AfterInteractEvent args)
    {
        if (!HasComp<MedievalPlagueInfectedComponent>(args.Target) &&
            !HasComp<MedievalCanBeInfectedComponent>(args.Target))
            return;

        if (comp.Result != BloodlettingResult.None || comp.DoAfter.HasValue)
            return;

        var ev = new DoAfterArgs(EntityManager, args.User, comp.Duration, new BloodlettingDoAfterEvent(), uid, args.Target, uid)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            BreakOnDropItem = true,
            BreakOnHandChange = true
        };

        _doAfter.TryStartDoAfter(ev, out comp.DoAfter);
    }

    private void OnBloodlettingDoAfter(EntityUid uid, BloodlettingToolComponent comp, BloodlettingDoAfterEvent args)
    {
        comp.DoAfter = null;

        if (args.Cancelled || args.Target == null)
            return;

        if (!HasComp<MedievalPlagueInfectedComponent>(args.Target) &&
            !HasComp<MedievalCanBeInfectedComponent>(args.Target))
            return;

        if (comp.Result != BloodlettingResult.None)
            return;

        var result = BloodlettingResult.Healthy;
        if (TryComp<MedievalPlagueInfectedComponent>(args.Target, out var infected))
            result = infected.Incubation ? BloodlettingResult.InfectedIncub : BloodlettingResult.Infected;

        _popup.PopupEntity(
            Loc.GetString($"plague-bloodletting-result-{result.ToString().ToLower()}",
                ("target", Identity.Name(args.Target.Value, EntityManager, args.User))),
            args.User, args.User, Shared.Popups.PopupType.Medium);
        _damageable.TryChangeDamage(args.Target, comp.Damage, true);

        comp.Result = result;
        _appearance.SetData(uid, BloodlettingVisuals.Data, (int)result);
    }

    private void OnSetContactSpreadMod(SetContactSpreadModifierEvent args)
        => GetState().ContactSpreadChance = args.Modifier;

    private void OnSetSpreaderChance(SetSpreaderChanceEvent args)
    {
        GetState().Spreaders[args.Id] = args.Modifier;

        foreach (var item in EntityManager.AllEntities<MedievalPlagueInfectOnHitComponent>())
        {
            if (item.Comp.Id != args.Id)
                continue;

            item.Comp.Active = true;
        }
    }

    private void OnSetBlockerMod(SetPlagueBlockerModifierEvent args)
        => GetState().BlockersEfficiency = args.Modifier;

    private void OnSetStrapResistance(SetStrapHealResistanceEvent args)
    {
        var state = GetState();
        state.RestEfficiency = args.RestEfficiency;
        state.HealItemModifier = args.HealMod;
    }

    private void OnSetBadSmellResistance(SetPlagueMinSmellLevelEvent args)
    {
        GetState().CleanlinessEfficiency = args.Efficiency;
    }

    private void OnSetCure(SetPlagueCureEvent args)
    {
        var state = GetState();
        state.CureResistance = args.Resistance;
        state.CureEfficiency = args.Efficiency;
    }
}
