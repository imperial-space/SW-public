using System.Numerics;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.MeleeParry;
using Content.Shared.Weapons.Melee;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Blocking;

public sealed class MedievalMeleeRaycastSystem : EntitySystem
{
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly MeleeParrySystem _parry = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly INetManager _net = default!;

    public bool AllowsPenetration(EntityUid weapon, bool charged)
    {
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var advanced))
            return false;
        if (charged && advanced.Phase == AdvancedLightAttackPhase.Recovery && advanced.NpcHeavyStrike is { } npcHeavy)
            return npcHeavy.Penetrates;

        var preset = _prototypes.Index(advanced.Preset);
        return charged
            ? advanced.ChargedPenetrates ?? preset.ChargedPenetrates
            : advanced.LightPenetrates ?? preset.LightPenetrates;
    }

    /// <summary>Collect ray geometry and keep ordered paths through provisional defenses.</summary>
    public void AddContacts(List<RayCastResults> hits, MedievalMeleeRaycastContacts contacts,
        Dictionary<EntityUid, bool> rayStops, bool penetrates, MapCoordinates origin, bool parryAble,
        Vector2 rayDirection, Func<EntityUid, bool> validate, Func<EntityUid, Vector2?>? contactPosition = null)
    {
        List<EntityUid>? precedingDefenses = null;
        for (var i = 0; i < hits.Count;)
        {
            var distance = hits[i].Distance;
            var stop = !penetrates;
            var blockers = precedingDefenses?.ToArray();
            do
            {
                var hit = hits[i++];
                var target = hit.HitEntity;
                var position = contactPosition?.Invoke(target);
                var stopsRay = false;
                if (penetrates && !rayStops.TryGetValue(target, out stopsRay))
                {
                    stopsRay = StopsPenetratingRay(target, origin, parryAble);
                    rayStops.Add(target, stopsRay);
                }

                stop |= stopsRay;
                if (!validate(target))
                    continue;

                contacts.Add(target, blockers);
                var point = origin.Position + rayDirection * hit.Distance;
                contacts.AddRaySample(target, position, point);
                if (!penetrates)
                    continue;

                if (_net.IsServer && parryAble && !contacts.ParryWeapons.ContainsKey(target))
                    contacts.ParryWeapons[target] = _parry.GetPotentialParryWeapon(target, origin);

                // An uncovered first ray can become blocked by a later ray. Retain paths
                // through every validated penetrable target until the entire cast is known.
                if (!stopsRay)
                {
                    precedingDefenses ??= [];
                    if (!precedingDefenses.Contains(target))
                        precedingDefenses.Add(target);
                }
            }
            while (i < hits.Count && hits[i].Distance.Equals(distance));

            if (stop)
                return;
        }
    }

    private bool StopsPenetratingRay(EntityUid target, MapCoordinates origin, bool parryAble)
    {
        if (!HasComp<MobStateComponent>(target) || _blocking.HasPassiveRayStop(target))
            return true;

        if (!_net.IsClient || !parryAble)
            return false;

        return _parry.CoversNpcParry(target, origin) &&
            _parry.CheckParryable(target, out _, out _, out _, out _);
    }

    // Freeze one contact per target after all samples have contributed, before
    // damage or server confirmation. A first uncovered ray cannot hide a later covered ray.
    public void FinishContacts(MedievalMeleeRaycastContacts contacts, MapCoordinates origin, bool blockable)
    {
        foreach (var (target, samples) in contacts.RaySamples)
            contacts.Blocks.Add(target, _blocking.CaptureMeleeContact(target, origin, blockable,
                samples.Center, samples.Points));
        contacts.RaySamples.Clear();

        if (!_net.IsClient)
            return;

        var stops = new HashSet<EntityUid>();
        foreach (var (target, block) in contacts.Blocks)
        {
            if (block.AtImpact != null)
                stops.Add(target);
        }
        if (stops.Count > 0)
            contacts.Targets.RemoveWhere(target => !contacts.CanReach(target, stops));
    }

    public IDisposable? BeginPredictedHit(EntityUid attacker, MedievalMeleeRaycastContacts? contacts)
    {
        if (!_net.IsClient || contacts == null)
            return null;

        var blocks = new Dictionary<EntityUid, MedievalBlock?>();
        foreach (var (target, block) in contacts.Blocks)
            blocks[target] = block.AtImpact;
        return _blocking.BeginConfirmedHit(attacker, blocks);
    }

    public bool IsParryable(EntityUid attacker, EntityUid weapon) =>
        (!TryComp<MeleeWeaponComponent>(weapon, out var melee) || melee.ParryAble) && !IsCounterattackStrike(attacker, weapon);

    public bool IsCounterattackStrike(EntityUid attacker, EntityUid weapon) =>
        TryComp<AdvancedLightAttackComponent>(weapon, out var attack) && attack.Attacker == attacker &&
        attack.ParryCounterattack && attack.Phase == AdvancedLightAttackPhase.Recovery &&
        attack.PresentationState == AdvancedMeleeVisualState.Scheduled;

    public bool IsActiveBlockable(EntityUid weapon)
    {
        return !TryComp<MeleeWeaponComponent>(weapon, out var melee) || melee.Blockable;
    }
}
