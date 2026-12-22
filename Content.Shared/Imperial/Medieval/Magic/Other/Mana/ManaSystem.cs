using System.Linq;
using Content.Shared.Inventory;
using Content.Shared.Imperial.Medieval.Magic.ManaRegen;
using Content.Shared.Popups;
using Content.Shared.Rejuvenate;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Magic.Mana;

public sealed partial class ManaSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly SharedPopupSystem _popupSystem = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;

    private static readonly TimeSpan RegenInterval = TimeSpan.FromSeconds(1);
    private bool CanSimulate(EntityUid uid) => _net.IsServer || _players.LocalEntity == uid;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ManaComponent, ComponentStartup>(OnApplyManaModifiers);
        SubscribeLocalEvent<ManaComponent, ComponentShutdown>(OnManaShutdown);
        SubscribeLocalEvent<ManaComponent, RejuvenateEvent>(OnRejuvenate);
        SubscribeLocalEvent<ManaDrainSpellComponent, MedievalBeforeCastSpellEvent>(OnBeforeCast);
        SubscribeLocalEvent<ManaDrainSpellComponent, MedievalAfterCastSpellEvent>(OnAfterCast);
        SubscribeLocalEvent<ManaDrainSpellComponent, MedievalFailCastSpellEvent>(OnFailedCast);
        SubscribeLocalEvent<ManaMaxModifierComponent, ComponentStartup>(OnMaxChanged);
        SubscribeLocalEvent<ManaMaxModifierComponent, ComponentShutdown>(OnMaxRemoved);
        SubscribeLocalEvent<ManaRegenModifierComponent, ComponentStartup>(OnRegenChanged);
        SubscribeLocalEvent<ManaRegenModifierComponent, ComponentShutdown>(OnRegenRemoved);
        SubscribeLocalEvent<ManaJobModifierComponent, ComponentStartup>(OnJobChanged);
        SubscribeLocalEvent<ManaSourceTrackerComponent, ComponentShutdown>(OnSourceShutdown);
    }

    public void OnApplyManaModifiers(EntityUid uid, ManaComponent component, ComponentStartup args)
    {
        if (!_net.IsServer)
            return;

        var data = EnsureComp<ManaModifierComponent>(uid);
        if (data.Initialized)
            return;

        data.Initialized = true;
        data.BaseMaxMana = component.MaxMana;
        data.BaseRegen = component.Regen;
        data.Race = ManaModifiers.Neutral with
        {
            Regen = component.RegenRaceModifier,
            Capacity = component.MaxManaRaceModifier,
            EquipmentRegen = component.EquipmentRegenRaceModifier,
            EquipmentCapacity = component.EquipmentCapacityRaceModifier,
            OverallRegen = component.OverallRegenRaceModifier
        };
        data.Permanent = ManaModifiers.Neutral with { OverallRegen = component.RegenMultiplier };
        if (TryComp<ManaJobModifierComponent>(uid, out var job) && !data.JobInitialized)
        {
            data.Job = ReadJob(job);
            data.JobInitialized = true;
        }
        if (TryComp<ManaMaxModifierComponent>(uid, out var cap))
            data.Global[new ManaSource(uid, "legacy-capacity")] = ManaModifiers.Neutral with { Capacity = cap.Modifier };
        if (TryComp<ManaRegenModifierComponent>(uid, out var regen))
            data.Global[new ManaSource(uid, "legacy-regeneration")] = ManaModifiers.Neutral with { Regen = regen.Modifier };

        EnsureComp<ManaStatsComponent>(uid);
        EnsureComp<ManaReservationComponent>(uid);

        var slots = _inventory.GetSlotEnumerator(uid);
        while (slots.NextItem(out var item))
        {
            if (!TryComp<ManaRegenComponent>(item, out var equipment))
                continue;
            equipment.Equipee = uid;
            data.Equipment[new ManaSource(item, "equipment")] = new(equipment.GetRegenMultiplier(), equipment.MaxManaMultiplier);
            Track(item, uid);
        }

        Recalculate(uid, data);
        component.Mana = Comp<ManaStatsComponent>(uid).MaxMana;
        component.IsManaCritical = false;
        component.EndTime = _timing.CurTime + RegenInterval;
        Dirty(uid, component);
    }

    private static ManaModifiers ReadJob(ManaJobModifierComponent job) =>
        ManaModifiers.Neutral with { Regen = job.RegenJobModifier, Capacity = job.MaxManaJobModifier,
            EquipmentRegen = job.EquipmentRegenModifier, EquipmentCapacity = job.EquipmentMaxManaModifier,
            OverallRegen = job.OverallRegenMultiplier };

    private void OnJobChanged(EntityUid uid, ManaJobModifierComponent job, ComponentStartup args)
    {
        if (_net.IsServer && TryComp<ManaModifierComponent>(uid, out var data) && !data.JobInitialized)
        {
            data.Job = ReadJob(job);
            data.JobInitialized = true;
            Recalculate(uid, data);
        }
    }

    private void OnMaxChanged(EntityUid uid, ManaMaxModifierComponent component, ComponentStartup args) =>
        SetManaModifier(uid, new ManaSource(uid, "legacy-capacity"), ManaModifiers.Neutral with { Capacity = component.Modifier });
    private void OnMaxRemoved(EntityUid uid, ManaMaxModifierComponent component, ComponentShutdown args) =>
        RemoveManaModifier(uid, new ManaSource(uid, "legacy-capacity"));
    private void OnRegenChanged(EntityUid uid, ManaRegenModifierComponent component, ComponentStartup args) =>
        SetManaModifier(uid, new ManaSource(uid, "legacy-regeneration"), ManaModifiers.Neutral with { Regen = component.Modifier });
    private void OnRegenRemoved(EntityUid uid, ManaRegenModifierComponent component, ComponentShutdown args) =>
        RemoveManaModifier(uid, new ManaSource(uid, "legacy-regeneration"));

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<ManaComponent, ManaStatsComponent, ManaReservationComponent>();
        while (query.MoveNext(out var uid, out var mana, out var stats, out var reservations))
        {
            if (!CanSimulate(uid) || stats.MaxMana <= 0f)
                continue;

            if (mana.EndTime == TimeSpan.Zero || _timing.CurTime < mana.EndTime)
                continue;

            do
            {
                mana.EndTime += RegenInterval;
                var result = CalculatePassiveTick(mana, stats, reservations);
                if (result.CancelBeforePayment)
                {
                    // Cancellation callbacks can change effective stats and reservations.
                    StopMaintained(uid, mana);
                    result = CalculatePassiveTick(mana, stats, reservations);
                }

                mana.Mana = result.Mana;
                mana.IsManaCritical = result.Critical;
                if (result.CancelMaintained)
                    StopMaintained(uid, mana);
            } while (_timing.CurTime >= mana.EndTime);

            Dirty(uid, mana);
        }
    }

    private static ManaMath.PassiveResult CalculatePassiveTick(ManaComponent mana, ManaStatsComponent stats,
        ManaReservationComponent reservations)
    {
        var upkeep = mana.PredictedUpkeepStopped ? 0f : stats.SelfManaConsumption;
        return ManaMath.Passive(mana.Mana, stats.MaxMana, Reserved(reservations),
            stats.EffectiveRegen, upkeep, stats.ExternalManaConsumption, mana.IsManaCritical);
    }

    private void OnRejuvenate(EntityUid uid, ManaComponent component, RejuvenateEvent args)
    {
        if (TryComp<ManaStatsComponent>(uid, out var stats))
            TryChangeMana(uid, stats.MaxMana, component);
    }

    private void OnBeforeCast(EntityUid uid, ManaDrainSpellComponent component, ref MedievalBeforeCastSpellEvent args)
    {
        if (args.Cancelled || !CanSimulate(args.Performer))
            return;

        if (!TryGetSpellManaBalance(args.Performer, out var balance) ||
            !TryComp<ManaReservationComponent>(args.Performer, out var reservations))
        {
            args.Cancelled = true;
            return;
        }

        if (args.IsContinuation)
        {
            args.HasResourceReservation = reservations.CastedSpells.ContainsKey(uid);
            args.Cancelled = !args.HasResourceReservation;
            return;
        }

        if (!TryAddSpellReservation(args.Performer, uid, component.ManaDrain, balance, reservations))
        {
            if (_timing.IsFirstTimePredicted && _net.IsServer)
                _popupSystem.PopupEntity(Loc.GetString(component.ManaLowMessage), args.Performer, args.Performer, PopupType.LargeCaution);
            args.Cancelled = true;
            return;
        }

        args.HasResourceReservation = true;
    }

    private void OnAfterCast(EntityUid uid, ManaDrainSpellComponent component, ref MedievalAfterCastSpellEvent args)
    {
        if (!CommitReservedMana(args.Performer, uid, out var cost))
            return;

        if (args.ShowManaPopup && _timing.IsFirstTimePredicted && _net.IsServer)
            _popupSystem.PopupEntity(Loc.GetString("medieval-mana-cast-spell", ("manaCost", cost)),
                args.Performer, args.Performer, PopupType.Large);
    }

    private void OnFailedCast(EntityUid uid, ManaDrainSpellComponent component, MedievalFailCastSpellEvent args) =>
        ReleaseReservedMana(args.Performer, uid);

    public static float Reserved(ManaReservationComponent reservations) => reservations.CastedSpells.Values.Sum();

    private bool TryGetSpellManaBalance(EntityUid uid, out float balance)
    {
        balance = 0f;
        if (!TryComp<ManaComponent>(uid, out var mana) || mana.IsManaCritical)
            return false;

        if (!TryComp<ManaStatsComponent>(uid, out var stats) || stats.MaxMana <= 0f)
            return false;

        balance = mana.Mana;
        return true;
    }

    public bool TryReserveMana(EntityUid uid, EntityUid spell, float cost)
    {
        if (!CanSimulate(uid))
            return false;

        if (!TryGetSpellManaBalance(uid, out var balance) || !TryComp<ManaReservationComponent>(uid, out var reservations))
            return false;

        return TryAddSpellReservation(uid, spell, cost, balance, reservations);
    }

    private bool TryAddSpellReservation(EntityUid uid, EntityUid spell, float cost, float balance,
        ManaReservationComponent reservations)
    {
        if (!ManaMath.IsNonNegative(cost))
            return false;

        if (ManaMath.Available(balance, Reserved(reservations)) < cost)
            return false;

        if (!reservations.CastedSpells.TryAdd(spell, cost))
            return false;

        if (_net.IsServer && EntityManager.EntityExists(spell))
            Track(spell, uid);
        Dirty(uid, reservations);
        return true;
    }

    public bool CommitReservedMana(EntityUid uid, EntityUid spell, out float cost)
    {
        cost = 0f;
        if (!CanSimulate(uid) || !TryComp<ManaComponent>(uid, out var mana))
            return false;

        if (!TryComp<ManaStatsComponent>(uid, out var stats) || stats.MaxMana <= 0f)
            return false;

        if (!TryComp<ManaReservationComponent>(uid, out var reservations))
            return false;

        if (!TryRemoveSpellReservation(uid, spell, reservations, out cost))
            return false;

        ApplyMana(uid, mana, stats,
            ManaMath.ClampTransaction(mana.Mana, stats.MaxMana, Reserved(reservations), -cost));
        return true;
    }

    public bool ReleaseReservedMana(EntityUid uid, EntityUid spell)
    {
        if (!CanSimulate(uid) || !TryComp<ManaReservationComponent>(uid, out var reservations))
            return false;

        return TryRemoveSpellReservation(uid, spell, reservations, out _);
    }

    private bool TryRemoveSpellReservation(EntityUid uid, EntityUid spell,
        ManaReservationComponent reservations, out float cost)
    {
        if (!reservations.CastedSpells.Remove(spell, out cost))
            return false;

        Dirty(uid, reservations);
        if (_net.IsServer && TryComp<ManaModifierComponent>(uid, out var data))
            UntrackIfUnused(spell, uid, data);
        return true;
    }

    public bool TryChangeMana(EntityUid uid, float mana, ManaComponent? component = null)
    {
        if (!Resolve(uid, ref component) || !float.IsFinite(mana))
            return false;
        return TryChargeMana(uid, mana - component.Mana, component);
    }

    public bool TryChargeMana(EntityUid uid, float change, ManaComponent? component = null)
    {
        if (!CanSimulate(uid) || !float.IsFinite(change))
            return false;

        if (!Resolve(uid, ref component) || !TryComp<ManaReservationComponent>(uid, out var reservations))
            return false;

        if (!TryComp<ManaStatsComponent>(uid, out var stats) || stats.MaxMana <= 0f)
            return false;

        ApplyMana(uid, component, stats,
            ManaMath.ClampTransaction(component.Mana, stats.MaxMana, Reserved(reservations), change));
        return true;
    }

    private void ApplyMana(EntityUid uid, ManaComponent mana, ManaStatsComponent stats, float next)
    {
        var changed = SetBalance(mana, stats, next);
        FinishBalanceChange(uid, mana, stats, changed);
    }

    private static bool SetBalance(ManaComponent mana, ManaStatsComponent stats, float next)
    {
        var critical = ManaMath.IsCritical(mana.IsManaCritical, next, stats.MaxMana);
        var changed = next != mana.Mana || critical != mana.IsManaCritical;
        mana.Mana = next;
        mana.IsManaCritical = critical;
        return changed;
    }

    private void FinishBalanceChange(EntityUid uid, ManaComponent mana, ManaStatsComponent stats, bool changed)
    {
        if (changed)
            Dirty(uid, mana);

        if (mana.IsManaCritical && stats.SelfManaConsumption > 0f)
            StopMaintained(uid, mana);
    }

    private void StopMaintained(EntityUid uid, ManaComponent mana)
    {
        if (!_net.IsServer)
        {
            // Networked predicted flag prevents repeated upkeep while awaiting authoritative removal.
            mana.PredictedUpkeepStopped = true;
            Dirty(uid, mana);
            return;
        }

        if (!TryComp<ManaModifierComponent>(uid, out var data))
            return;

        var stopped = data.Consumption.Where(pair => pair.Value.SelfMaintained).Select(pair => pair.Key).ToArray();
        foreach (var source in stopped)
            data.Consumption.Remove(source);
        Recalculate(uid, data);
        foreach (var source in stopped)
        {
            UntrackIfUnused(source.Entity, uid, data);
            if (EntityManager.EntityExists(source.Entity))
                RaiseLocalEvent(source.Entity, new ManaUpkeepFailedEvent(uid, source.EffectId));
        }
    }

    private void Recalculate(EntityUid uid, ManaModifierComponent data)
    {
        if (!_net.IsServer)
            return;

        if (!TryComp<ManaComponent>(uid, out var mana) || !TryComp<ManaStatsComponent>(uid, out var stats))
            return;

        var all = data.Race.Stack(data.Job).Stack(data.Permanent);
        foreach (var value in data.Global.Values)
            all = all.Stack(value);

        var naturalRegen = ManaMath.Natural(data.BaseRegen, all.Regen);
        var naturalMax = ManaMath.Natural(data.BaseMaxMana, all.Capacity);
        var regenScale = ManaMath.EquipmentContribution(naturalRegen, 1f, all.EquipmentRegen);
        var capacityScale = ManaMath.EquipmentContribution(naturalMax, 1f, all.EquipmentCapacity);
        var enabled = !data.Suppressed && data.BaseMaxMana > 0f && data.Race.Capacity > 0f;
        var capacity = enabled ? ManaMath.Capacity(naturalMax, capacityScale * data.Equipment.Values.Sum(x => x.Capacity - 1f)) : 0f;
        var regen = enabled ? ManaMath.Regen(naturalRegen, regenScale * data.Equipment.Values.Sum(x => x.Regen - 1f), all.OverallRegen) : 0f;
        var self = data.Consumption.Values.Where(x => x.SelfMaintained).Sum(x => x.PerSecond);
        var external = data.Consumption.Values.Where(x => !x.SelfMaintained).Sum(x => x.PerSecond);
        var examRegen = regenScale * Math.Max(0f, all.OverallRegen);
        // Disabled mana does not accrue deferred regeneration or upkeep ticks.
        if ((stats.MaxMana > 0f) != (capacity > 0f))
        {
            mana.EndTime = capacity > 0f ? _timing.CurTime + RegenInterval : TimeSpan.Zero;
            Dirty(uid, mana);
        }

        var baseChanged = stats.MaxMana != capacity || stats.EffectiveRegen != regen;
        var consumptionChanged = stats.SelfManaConsumption != self || stats.ExternalManaConsumption != external;
        var equipmentChanged = stats.EquipmentRegenScale != examRegen || stats.EquipmentCapacityScale != capacityScale;
        if (baseChanged || consumptionChanged || equipmentChanged)
        {
            stats.MaxMana = capacity;
            stats.EffectiveRegen = regen;
            stats.SelfManaConsumption = self;
            stats.ExternalManaConsumption = external;
            stats.EquipmentRegenScale = examRegen;
            stats.EquipmentCapacityScale = capacityScale;
            Dirty(uid, stats);
        }

        if (mana.PredictedUpkeepStopped)
        {
            mana.PredictedUpkeepStopped = false;
            Dirty(uid, mana);
        }

        if (TryComp<ManaReservationComponent>(uid, out var reservations) && Reserved(reservations) > capacity)
        {
            // Cancel all outstanding reservations rather than picking an arbitrary spell.
            foreach (var spell in reservations.CastedSpells.Keys.ToArray())
            {
                ReleaseReservedMana(uid, spell);
                if (EntityManager.EntityExists(spell))
                    RaiseLocalEvent(spell, new MedievalFailCastSpellEvent { Action = spell, Performer = uid });
            }
            Dirty(uid, reservations);
        }

        ApplyMana(uid, mana, stats, Math.Clamp(mana.Mana, 0f, capacity));
    }

    public bool SetManaModifier(EntityUid uid, ManaSource source, ManaModifiers value)
    {
        if (!_net.IsServer || !value.Valid)
            return false;

        if (!EntityManager.EntityExists(source.Entity))
            return false;

        if (!TryComp<ManaModifierComponent>(uid, out var data))
            return false;

        if (data.Global.TryGetValue(source, out var old) && old == value)
            return true;
        data.Global[source] = value;
        Track(source.Entity, uid);
        Recalculate(uid, data);
        return true;
    }

    public bool RemoveManaModifier(EntityUid uid, ManaSource source)
    {
        if (!_net.IsServer || !TryComp<ManaModifierComponent>(uid, out var data))
            return false;

        if (!data.Global.Remove(source))
            return false;
        UntrackIfUnused(source.Entity, uid, data);
        Recalculate(uid, data);
        return true;
    }

    public bool SetEquipmentModifier(EntityUid uid, ManaSource source, float regen, float capacity)
    {
        if (!_net.IsServer)
            return false;

        if (!ManaMath.IsNonNegative(regen) || !ManaMath.IsNonNegative(capacity))
            return false;

        if (!EntityManager.EntityExists(source.Entity))
            return false;

        if (!TryComp<ManaModifierComponent>(uid, out var data))
            return false;
        var value = new ManaEquipmentModifiers(regen, capacity);
        if (data.Equipment.TryGetValue(source, out var old) && old == value)
            return true;
        data.Equipment[source] = value;
        Track(source.Entity, uid);
        Recalculate(uid, data);
        return true;
    }

    public bool RemoveEquipmentModifier(EntityUid uid, ManaSource source)
    {
        if (!_net.IsServer || !TryComp<ManaModifierComponent>(uid, out var data))
            return false;

        if (!data.Equipment.Remove(source))
            return false;
        UntrackIfUnused(source.Entity, uid, data);
        Recalculate(uid, data);
        return true;
    }

    public bool SetManaConsumption(EntityUid uid, ManaSource source, float perSecond, bool selfMaintained)
    {
        if (!_net.IsServer || !ManaMath.IsNonNegative(perSecond))
            return false;

        if (!EntityManager.EntityExists(source.Entity))
            return false;

        if (!TryComp<ManaModifierComponent>(uid, out var data))
            return false;

        if (!TryComp<ManaComponent>(uid, out var mana))
            return false;

        if (!TryComp<ManaStatsComponent>(uid, out var stats) || stats.MaxMana <= 0f)
            return false;

        if (selfMaintained && mana.IsManaCritical)
            return false;

        if (perSecond == 0f)
        {
            RemoveManaConsumption(uid, source);
            return true;
        }
        var value = new ManaConsumption(perSecond, selfMaintained);
        if (data.Consumption.TryGetValue(source, out var old) && old == value)
            return true;
        data.Consumption[source] = value;
        Track(source.Entity, uid);
        Recalculate(uid, data);
        return true;
    }

    public bool RemoveManaConsumption(EntityUid uid, ManaSource source)
    {
        if (!_net.IsServer || !TryComp<ManaModifierComponent>(uid, out var data))
            return false;

        if (!data.Consumption.Remove(source))
            return false;
        UntrackIfUnused(source.Entity, uid, data);
        Recalculate(uid, data);
        return true;
    }

    /// <summary>Replace the permanent racial source on an actual species conversion.</summary>
    public bool SetRaceManaModifiers(EntityUid uid, float regen, float capacity)
    {
        if (!_net.IsServer)
            return false;

        if (!ManaMath.IsNonNegative(regen) || !ManaMath.IsNonNegative(capacity))
            return false;

        if (!TryComp<ManaModifierComponent>(uid, out var data) || !TryComp<ManaComponent>(uid, out var mana))
            return false;

        data.Race = data.Race with { Regen = regen, Capacity = capacity };
        mana.RegenRaceModifier = regen;
        mana.MaxManaRaceModifier = capacity;
        if (capacity == 0f)
            StopActiveUpkeep(uid, mana);
        Recalculate(uid, data);
        return true;
    }

    /// <summary>Disable mana without discarding round-level sources or base statistics.</summary>
    public bool SetManaSuppressed(EntityUid uid, bool suppressed)
    {
        if (!_net.IsServer)
            return false;

        if (!TryComp<ManaModifierComponent>(uid, out var data) || !TryComp<ManaComponent>(uid, out var mana))
            return false;

        if (data.Suppressed == suppressed)
            return true;

        data.Suppressed = suppressed;
        if (suppressed)
            StopActiveUpkeep(uid, mana);
        Recalculate(uid, data);
        return true;
    }

    private void StopActiveUpkeep(EntityUid uid, ManaComponent mana)
    {
        if (TryComp<ManaStatsComponent>(uid, out var stats) && stats.SelfManaConsumption > 0f)
            StopMaintained(uid, mana);
    }

    public bool AddPermanentRegenBonus(EntityUid uid, float multiplier)
    {
        if (!_net.IsServer || !ManaMath.IsNonNegative(multiplier))
            return false;

        if (!TryComp<ManaModifierComponent>(uid, out var data))
            return false;
        data.Permanent = data.Permanent.Stack(ManaModifiers.Neutral with { OverallRegen = multiplier });
        Recalculate(uid, data);
        return true;
    }

    private void Track(EntityUid source, EntityUid target)
    {
        if (source != target)
            EnsureComp<ManaSourceTrackerComponent>(source).Targets.Add(target);
    }

    private void UntrackIfUnused(EntityUid source, EntityUid target, ManaModifierComponent data)
    {
        if (data.Global.Keys.Any(x => x.Entity == source) || data.Equipment.Keys.Any(x => x.Entity == source))
            return;

        if (data.Consumption.Keys.Any(x => x.Entity == source))
            return;

        if (TryComp<ManaReservationComponent>(target, out var reservations) && reservations.CastedSpells.ContainsKey(source))
            return;

        if (TryComp<ManaSourceTrackerComponent>(source, out var tracker))
            tracker.Targets.Remove(target);
    }

    private void OnSourceShutdown(EntityUid uid, ManaSourceTrackerComponent component, ComponentShutdown args)
    {
        if (!_net.IsServer)
            return;
        foreach (var target in component.Targets.ToArray())
        {
            if (!TryComp<ManaModifierComponent>(target, out var data))
                continue;
            foreach (var source in data.Global.Keys.Where(x => x.Entity == uid).ToArray())
                data.Global.Remove(source);
            foreach (var source in data.Equipment.Keys.Where(x => x.Entity == uid).ToArray())
                data.Equipment.Remove(source);
            foreach (var source in data.Consumption.Keys.Where(x => x.Entity == uid).ToArray())
                data.Consumption.Remove(source);
            ReleaseReservedMana(target, uid);
            Recalculate(target, data);
        }
        component.Targets.Clear();
    }

    private void OnManaShutdown(EntityUid uid, ManaComponent component, ComponentShutdown args)
    {
        if (!_net.IsServer || !TryComp<ManaModifierComponent>(uid, out var data))
            return;

        foreach (var source in data.Global.Keys.Concat(data.Equipment.Keys).Concat(data.Consumption.Keys).Distinct())
        {
            if (TryComp<ManaSourceTrackerComponent>(source.Entity, out var tracker))
                tracker.Targets.Remove(uid);
        }
        if (TryComp<ManaReservationComponent>(uid, out var reservations))
        {
            foreach (var spell in reservations.CastedSpells.Keys)
                if (TryComp<ManaSourceTrackerComponent>(spell, out var tracker))
                    tracker.Targets.Remove(uid);
        }
        data.Global.Clear();
        data.Equipment.Clear();
        data.Consumption.Clear();
        data.Initialized = false;
        if (!TerminatingOrDeleted(uid))
        {
            RemComp<ManaModifierComponent>(uid);
            RemComp<ManaStatsComponent>(uid);
            RemComp<ManaReservationComponent>(uid);
        }
    }
}
