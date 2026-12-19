using System;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.NPCCombat;

/// <summary>Initializes NPC health using the existing mob damage and state systems.</summary>
public sealed class NpcHealthSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<NpcHealthComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(EntityUid uid, NpcHealthComponent component, MapInitEvent args)
    {
        if (!HasComp<DamageableComponent>(uid) || !HasComp<MobStateComponent>(uid))
        {
            Log.Error($"NPC health on {ToPrettyString(uid)} requires Damageable and MobState components.");
            return;
        }

        var health = component.HealthOverride ?? _prototypes.Index(component.HealthPreset).Health;
        if (!TryQuantizeHealth(health, component.CriticalHealth, out var combatHealth, out var criticalHealth))
        {
            Log.Error($"Invalid NPC health or critical health on {ToPrettyString(uid)}. Existing thresholds were not changed.");
            return;
        }

        var thresholds = EnsureComp<MobThresholdsComponent>(uid);
        _thresholds.TrySetHealthThresholds(uid, combatHealth, criticalHealth, thresholds);
    }

    private static bool TryQuantizeHealth(float health, float critical, out FixedPoint2 combatHealth,
        out FixedPoint2 criticalHealth)
    {
        combatHealth = FixedPoint2.Zero;
        criticalHealth = FixedPoint2.Zero;
        if (!float.IsFinite(health) || !float.IsFinite(critical) || health <= 0f || critical < 0f)
            return false;

        // The engine stores health in hundredths. Do not silently truncate a positive critical margin to zero.
        var healthCents = Math.Round((double) health * 100d, MidpointRounding.AwayFromZero);
        var criticalCents = Math.Round((double) critical * 100d, MidpointRounding.AwayFromZero);
        if (healthCents < 1d || (critical > 0f && criticalCents < 1d) ||
            healthCents + criticalCents > FixedPoint2.MaxValue.Value)
            return false;

        combatHealth = FixedPoint2.FromHundredths((int) healthCents);
        criticalHealth = FixedPoint2.FromHundredths((int) criticalCents);
        return true;
    }
}
