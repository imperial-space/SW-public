using System.Linq;
// using Content.Shared.Alert;
using Content.Shared.Popups;
using Content.Shared.Rejuvenate;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Magic.Mana;


public sealed partial class ManaSystem : EntitySystem
{
    // [Dependency] private readonly AlertsSystem _alertsSystem = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedPopupSystem _popupSystem = default!;
    private static readonly TimeSpan RegenInterval = TimeSpan.FromSeconds(1);


    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ManaComponent, ComponentStartup>(OnApplyManaModifiers);
        SubscribeLocalEvent<ManaComponent, RejuvenateEvent>(OnRejuvenate);

        SubscribeLocalEvent<ManaDrainSpellComponent, MedievalBeforeCastSpellEvent>(OnBeforeCast);
        SubscribeLocalEvent<ManaDrainSpellComponent, MedievalAfterCastSpellEvent>(OnAfterCast);
        SubscribeLocalEvent<ManaDrainSpellComponent, MedievalFailCastSpellEvent>(OnFailedCast);
        SubscribeLocalEvent<ManaMaxModifierComponent, ComponentStartup>(MaxManaModify);
        SubscribeLocalEvent<ManaRegenModifierComponent, ComponentStartup>(RegenModify);
    }
    private void MaxManaModify(EntityUid uid, ManaMaxModifierComponent component, ComponentStartup args)
    {
        if (!TryComp<ManaComponent>(uid, out var mana) || mana.ModifiersApplied == false)
            return;

        mana.MaxMana *= component.Modifier;
    }
    private void RegenModify(EntityUid uid, ManaRegenModifierComponent component, ComponentStartup args)
    {
        if (!TryComp<ManaComponent>(uid, out var mana) || mana.ModifiersApplied == false)
            return;

        mana.Regen *= component.Modifier;
        RecalculatePassiveManaChange(uid, mana); // immediately reflect the new modifier.
    }

    public override void Update(float frameTime)
    {
        var enumerator = EntityQueryEnumerator<ManaComponent>();

        while (enumerator.MoveNext(out var uid, out var component))
        {
            if (component.MaxMana == 0f)
                continue;
            if (_timing.CurTime < component.EndTime)
                continue;

            RecalculatePassiveManaChange(uid, component);
            do
            {
                component.EndTime += RegenInterval;
                TryChargeMana(uid, component.CurrentPassiveManaChange, component);
            } while (_timing.CurTime >= component.EndTime);

            Dirty(uid, component);

            // if (_net.IsServer)
            //     _alertsSystem.ShowAlert(uid, component.ManaAlert, (short)Math.Clamp(Math.Round(component.Mana / component.MaxMana * 5.05f), 0, 5));
        }
    }

    public void OnApplyManaModifiers(EntityUid uid, ManaComponent component, ComponentStartup args)
    {
        component.MaxMana *= component.MaxManaRaceModifier;
        component.Regen *= component.RegenRaceModifier;

        if (TryComp<ManaRegenModifierComponent>(uid, out var regenMod))
        {
            component.Regen *= regenMod.Modifier;
        }
        if (TryComp<ManaMaxModifierComponent>(uid, out var maxMod))
        {
            component.MaxMana *= maxMod.Modifier;
        }

        if (TryComp<ManaJobModifierComponent>(uid, out var job))
        {
            component.MaxMana *= job.MaxManaJobModifier;
            component.Regen *= job.RegenJobModifier;
        }
        component.ModifiersApplied = true;
        RecalculatePassiveManaChange(uid, component); //current passive effect is initialized immediately.
        component.Mana = component.MaxMana;
        component.EndTime = _timing.CurTime + RegenInterval;
        Dirty(uid, component);
    }

    private void OnRejuvenate(EntityUid uid, ManaComponent component, RejuvenateEvent args)
    {
        // _alertsSystem.ShowAlert(uid, component.ManaAlert, (short)Math.Clamp(Math.Round(component.Mana / component.MaxMana * 5.05f), 0, 5));
        TryChangeMana(uid, component.MaxMana);
    }

    private void OnBeforeCast(EntityUid uid, ManaDrainSpellComponent component, ref MedievalBeforeCastSpellEvent args)
    {
        if (args.Cancelled) return;

        if (!TryComp<ManaComponent>(args.Performer, out var manaComponent))
        {
            if (_timing.IsFirstTimePredicted && _net.IsServer) _popupSystem.PopupEntity(Loc.GetString("medieval-mana-cant-cast-spells"), args.Performer, args.Performer, PopupType.LargeCaution);
            args.Cancelled = true;

            return;
        }

        if (manaComponent.IsManaCritical)
        {
            args.Cancelled = true;
            return;
        }

        if (args.IsContinuation)
        {
            args.HasResourceReservation = manaComponent.CastedSpells.ContainsKey(uid);
            args.Cancelled = !args.HasResourceReservation;
            return;
        }

        if (manaComponent.CastedSpells.ContainsKey(uid))
        {
            args.Cancelled = true;
            return;
        }

        if (!float.IsFinite(component.ManaDrain) || component.ManaDrain < 0f ||
            ManaMath.Available(manaComponent.Mana, GetAllSpellsManaDrain(manaComponent.CastedSpells)) < component.ManaDrain)
        {
            if (_timing.IsFirstTimePredicted && _net.IsServer)
                _popupSystem.PopupEntity(Loc.GetString(component.ManaLowMessage), args.Performer, args.Performer, PopupType.LargeCaution);

            args.Cancelled = true;
            return;
        }
        manaComponent.CastedSpells.Add(uid, component.ManaDrain);
        args.HasResourceReservation = true;
    }

    private void OnAfterCast(EntityUid uid, ManaDrainSpellComponent component, ref MedievalAfterCastSpellEvent args)
    {
        if (!TryComp<ManaComponent>(args.Performer, out var manaComponent) ||
            !manaComponent.CastedSpells.Remove(uid, out var manaDrain))
            return;

        TryChangeMana(args.Performer, manaComponent.Mana - manaDrain, manaComponent);

        if (args.ShowManaPopup && _timing.IsFirstTimePredicted && _net.IsServer)
        {
            _popupSystem.PopupEntity(
                Loc.GetString("medieval-mana-cast-spell", ("manaCost", manaDrain)),
                args.Performer,
                args.Performer,
                PopupType.Large);
        }
    }

    private void OnFailedCast(EntityUid uid, ManaDrainSpellComponent component, MedievalFailCastSpellEvent args)
    {
        if (TryComp<ManaComponent>(args.Performer, out var manaComponent))
            manaComponent.CastedSpells.Remove(uid);
    }

    #region Helpers

    // combine all passive mana effects into a single value.
    private void RecalculatePassiveManaChange(EntityUid uid, ManaComponent component)
    {
        var passiveChanges = component.PassiveManaChanges.Values.Sum();

        // Legacy race timing and flat equipment fields remain until prototype migration.
        var next = (component.Regen + passiveChanges) * component.RegenMultiplier * component.RaceTimeCompensator;
        if (next == component.CurrentPassiveManaChange)
            return;

        component.CurrentPassiveManaChange = next;
        Dirty(uid, component);
    }

    private static float GetAllSpellsManaDrain(Dictionary<EntityUid, float> spells) => spells.Aggregate(0.0f, (sum, next) => sum + next.Value);

    #endregion

    #region Public API

    public bool SetPassiveManaChange(
    EntityUid uid,
    EntityUid source,
    float change,
    ManaComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return false;

        component.PassiveManaChanges[source] = change;

        RecalculatePassiveManaChange(uid, component);

        return true;
    }

    public bool RemovePassiveManaChange(
    EntityUid uid,
    EntityUid source,
    ManaComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return false;

        if (!component.PassiveManaChanges.Remove(source))
            return false;

        RecalculatePassiveManaChange(uid, component);

        return true;
    }

    public bool TryChangeMana(EntityUid uid, float mana, ManaComponent? component = null)
    {
        if (!Resolve(uid, ref component) || !float.IsFinite(mana))
            return false;

        return TryChargeMana(uid, mana - component.Mana, component);
    }

    public bool TryChargeMana(EntityUid uid, float mana, ManaComponent? component = null)
    {
        if (!Resolve(uid, ref component) || !float.IsFinite(mana))
            return false;

        var next = ManaMath.ClampTransaction(component.Mana, component.MaxMana,
            GetAllSpellsManaDrain(component.CastedSpells), mana);
        var critical = ManaMath.IsCritical(component.IsManaCritical, next, component.MaxMana);
        if (next != component.Mana || critical != component.IsManaCritical)
        {
            component.Mana = next;
            component.IsManaCritical = critical;
            Dirty(uid, component);
        }

        return true;
    }

    #endregion
}
