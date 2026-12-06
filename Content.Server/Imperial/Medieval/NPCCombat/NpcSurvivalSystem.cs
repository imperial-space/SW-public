using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Events;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Content.Shared.Imperial.Medieval.Poise;
using Robust.Shared.Prototypes;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.NPCCombat;

public sealed class NpcSurvivalSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<NpcSurvivalComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NpcSurvivalComponent, DamageModifyEvent>(OnDamage);
        SubscribeLocalEvent<NpcSurvivalComponent, GetExplosionResistanceEvent>(OnExplosion);
        SubscribeLocalEvent<NpcSurvivalComponent, BeforeStaminaDamageEvent>(OnStamina);
    }

    private void OnMapInit(EntityUid uid, NpcSurvivalComponent npc, MapInitEvent args)
    {
        var poise = EnsureComp<PoiseComponent>(uid);
        poise.Npc = true;
        poise.PoiseThreshold = Math.Max(0, npc.PoiseThresholdOverride ?? _prototypes.Index(npc.PoisePreset).Threshold);
        poise.PoiseBreakDuration = npc.StaggerDuration;
        poise.PoiseRecoveryDelay = npc.PoiseRecoveryDelay;
        poise.PoiseRecoveryInterval = npc.PoiseRecoveryInterval;
        poise.PoiseRecoveryPerTick = npc.PoiseRecoveryPerTick;
        Dirty(uid, poise);

        // The NPC profiles replace the legacy damage modifier set on opted-in entities.
        if (HasComp<DamageableComponent>(uid))
            _damage.SetDamageModifierSetId(uid, null);
        EnsureComp<StaminaComponent>(uid);
    }

    private void OnDamage(EntityUid uid, NpcSurvivalComponent npc, DamageModifyEvent args)
    {
        var physical = _prototypes.Index(npc.PhysicalResistance);
        var magical = _prototypes.Index(npc.MagicalResistance);
        var biological = _prototypes.Index(npc.BiologicalResistance);
        var physicalTier = _prototypes.Index(npc.PhysicalTier);
        var magicalTier = _prototypes.Index(npc.MagicalTier);
        var hasPoise = TryComp<PoiseComponent>(uid, out var poise) && poise.PoiseThreshold > 0;
        var broken = poise?.HasPoiseBreakPenalties == true;
        var physicalPoiseResistance = GetPoiseResistance(physicalTier);
        var magicalPoiseResistance = GetPoiseResistance(magicalTier);
        var damage = new DamageSpecifier(args.Damage);
        foreach (var (type, value) in args.Damage.DamageDict)
        {
            if (value <= FixedPoint2.Zero)
                continue;
            var factor = type switch
            {
                "Blunt" => Physical(physical.Blunt, NpcPhysicalResistanceStat.Blunt),
                "Slash" => Physical(physical.Slash, NpcPhysicalResistanceStat.Slash),
                "Piercing" => Physical(physical.Piercing, NpcPhysicalResistanceStat.Piercing),
                "Heat" => Magical(magical.Heat, NpcMagicalImmunityStat.Heat),
                "Cold" => Magical(magical.Cold, NpcMagicalImmunityStat.Cold),
                "Shock" => Magical(magical.Shock, NpcMagicalImmunityStat.Shock),
                "Caustic" => Magical(magical.Caustic, NpcMagicalImmunityStat.Caustic),
                "Radiation" => Magical(magical.Radiation, NpcMagicalImmunityStat.Radiation),
                "Poison" => 1f - biological.Poison,
                "Bloodloss" => 1f - biological.Bloodloss,
                "Asphyxiation" => 1f - biological.Asphyxiation,
                "Cellular" => 1f - biological.Cellular,
                _ => 1f,
            };
            if (factor != 1f)
                damage.DamageDict[type] = value * Math.Max(0f, factor);
        }
        args.Damage = damage;

        float GetPoiseResistance(NpcResistanceTierPrototype tier)
        {
            if (!hasPoise)
                return 0f;
            return broken ? tier.BrokenPoiseResistance : tier.IntactPoiseResistance;
        }

        float Physical(float resistance, NpcPhysicalResistanceStat stat)
        {
            if (stat == physical.StaticStat)
                resistance = npc.DisablePhysicalWeakStat ? 0f : resistance;
            else
                resistance *= resistance < 0f ? physicalTier.WeaknessMultiplier : physicalTier.PhysicalMultiplier;
            return 1f - (resistance + physicalPoiseResistance);
        }

        float Magical(float resistance, NpcMagicalImmunityStat stat)
        {
            if (npc.MagicalImmunity && (magical.ImmunityStat == stat || magical.ImmunityStat == NpcMagicalImmunityStat.All))
                return 0f;
            if (resistance > 0f)
                resistance *= magicalTier.MagicalMultiplier;
            else
                resistance = npc.EnableWeaknesses ? resistance * magicalTier.WeaknessMultiplier : 0f;
            return 1f - (resistance + magicalPoiseResistance);
        }
    }

    private void OnExplosion(EntityUid uid, NpcSurvivalComponent npc, ref GetExplosionResistanceEvent args)
    {
        var profile = _prototypes.Index(npc.ExplosionResistance);
        var broken = TryComp<PoiseComponent>(uid, out var poise) && poise.HasPoiseBreakPenalties;
        args.DamageCoefficient *= 1f - Math.Clamp(broken ? profile.BrokenResistance : profile.Resistance, 0f, 1f);
        if (_blocking.GetGuard(uid, _timing.CurTime) is { Active: false } stance)
            args.DamageCoefficient *= stance.ExplosionCoefficient;
    }

    private void OnStamina(EntityUid uid, NpcSurvivalComponent npc, ref BeforeStaminaDamageEvent args)
    {
        if (npc.StaminaDamageImmune && args.Value > 0f && !args.Expenditure && !HasComp<ActorComponent>(uid))
            args.Cancelled = true;
    }
}
