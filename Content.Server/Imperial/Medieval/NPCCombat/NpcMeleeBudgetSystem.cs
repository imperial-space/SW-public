using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.CombatStamina;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.MeleeParry;
using Content.Shared.MeleeParry.Components;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.NPCCombat;

/// <summary>Initialize an intrinsic melee weapon from the NPC's base offensive configuration.</summary>
public sealed class NpcMeleeBudgetSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly AdvancedAttackSystem _advanced = default!;
    [Dependency] private readonly CombatStaminaSystem _combatStamina = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly MeleeParrySystem _parry = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<NpcMeleeAttackComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NpcMeleeAttackComponent, PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<NpcMeleeAttackComponent, PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<NpcMeleeAttackComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<NpcRangedAttackComponent, PlayerAttachedEvent>(OnRangedPlayerAttached);
        SubscribeLocalEvent<NpcRangedAttackComponent, PlayerDetachedEvent>(OnRangedPlayerDetached);
    }

    private void OnMapInit(EntityUid uid, NpcMeleeAttackComponent npc, MapInitEvent args)
    {
        if (!TryComp<MeleeWeaponComponent>(uid, out var melee) ||
            !TryComp<AdvancedLightAttackComponent>(uid, out var advanced) ||
            !TryComp<PoiseDamageComponent>(uid, out var poise))
        {
            Log.Error($"NPC melee attack on {ToPrettyString(uid)} requires intrinsic MeleeWeapon, AdvancedLightAttack and PoiseDamage components.");
            return;
        }

        var profile = _prototypes.Index(npc.DamageProfile);
        var speed = _prototypes.Index(npc.AttackSpeed);
        var range = npc.AttackRangeOverride ?? _prototypes.Index(npc.AttackRange).Range;
        var arc = npc.AttackArcOverride ?? _prototypes.Index(npc.AttackArc).ArcDegrees;
        if (!NpcMeleeBudget.TryResolve(_prototypes, npc, out var budget) ||
            !AdvancedAttackSystem.HasValidNpcMeleeGeometry(range, arc) ||
            !NpcMeleeBudget.TryCalculate(budget, profile, npc, out var result))
        {
            Log.Error($"Invalid NPC melee budget, damage shares, or geometry on {ToPrettyString(uid)}.");
            return;
        }

        melee.Damage = result.Damage;
        npc.ArmorPiercingDamage = result.ArmorPiercingDamage;
        melee.AttackRate = 1f / speed.Recovery;
        melee.ClickDamageModifier = FixedPoint2.New(1);
        melee.Range = range;
        melee.Angle = Angle.FromDegrees(arc);
        advanced.Windup = speed.Windup;
        advanced.RaycastArc = arc;
        if (!TryComp<NpcSurvivalComponent>(uid, out var survival) || !survival.UsesAttackStamina)
            advanced.StaminaCost = 0f;
        poise.PoiseDamage = result.PoiseDamage;
        Dirty(uid, melee);
        Dirty(uid, advanced);
        Dirty(uid, poise);

        if (HasComp<ActorComponent>(uid))
            StartPlayerCombat(uid, npc, melee, advanced, budget);
    }

    private void OnPlayerAttached(EntityUid uid, NpcMeleeAttackComponent npc, PlayerAttachedEvent args)
    {
        if (MetaData(uid).EntityLifeStage < EntityLifeStage.MapInitialized)
            return;
        if (!TryComp<MeleeWeaponComponent>(uid, out var melee) ||
            !TryComp<AdvancedLightAttackComponent>(uid, out var advanced) ||
            !NpcMeleeBudget.TryResolve(_prototypes, npc, out var budget))
            return;

        StartPlayerCombat(uid, npc, melee, advanced, budget);
    }

    private void StartPlayerCombat(EntityUid uid, NpcMeleeAttackComponent npc, MeleeWeaponComponent melee,
        AdvancedLightAttackComponent advanced, double budget)
    {
        var controlled = EnsurePlayerStamina(uid);
        if (controlled.MeleeConfigured)
            return;

        controlled.MeleeConfigured = true;
        ResetInputs(uid);
        var weaponProfile = _prototypes.Index(npc.DamageProfile).WeaponProfile;
        var defense = CompOrNull<NpcDefenseComponent>(uid);
        controlled.AttackStaminaCost = NpcMeleeBudget.GetPlayerStaminaCost(_prototypes, npc, budget);
        if (TryComp<NpcHeavyAttackComponent>(uid, out var heavy))
            controlled.HeavyStrike = _advanced.GetNpcHeavyStrike(melee, npc, heavy);

        if (defense?.BlockProfile == null)
        {
            controlled.FallbackBlockProfile = advanced.BlockProfile;
            if (controlled.FallbackBlockProfile == null && weaponProfile && defense?.StanceProfile == null)
            {
                controlled.FallbackBlockProfile = budget switch
                {
                    < 20d => new ProtoId<MedievalBlockProfilePrototype>("WeaponBlockLight"),
                    < 50d => new ProtoId<MedievalBlockProfilePrototype>("WeaponBlockMedium"),
                    _ => new ProtoId<MedievalBlockProfilePrototype>("WeaponBlockHeavy"),
                };
            }
        }

        var configuredParry = defense?.ParryChance != null;
        controlled.CanParryIntrinsically = weaponProfile || configuredParry || HasComp<MeleeParryComponent>(uid);
        if (controlled.CanParryIntrinsically)
        {
            controlled.GrantedParry = !EnsureComp<MeleeParryComponent>(uid, out _) && !configuredParry;
            controlled.GrantedParryAbility = !EnsureComp<MeleeParryAbleComponent>(uid, out _) && !configuredParry;
            controlled.GrantedParryStorage = !EnsureComp<MeleeParryStorageComponent>(uid, out _) && !configuredParry;
        }

        Dirty(uid, controlled);
    }

    private NpcPlayerCombatComponent EnsurePlayerStamina(EntityUid uid)
    {
        var controlled = EnsureComp<NpcPlayerCombatComponent>(uid);
        if (!EnsureComp<StaminaComponent>(uid, out _) && !HasComp<NpcSurvivalComponent>(uid))
            controlled.GrantedStamina = true;
        if (!EnsureComp<CombatStaminaComponent>(uid, out _))
            controlled.GrantedCombatStamina = true;
        return controlled;
    }

    internal void InitializeRangedPossession(EntityUid npc)
    {
        if (HasComp<ActorComponent>(npc))
            EnsurePlayerStamina(npc);
    }

    private void OnRangedPlayerAttached(Entity<NpcRangedAttackComponent> npc, ref PlayerAttachedEvent args)
    {
        _advanced.CancelRangedWindup(npc);
        if (MetaData(npc).EntityLifeStage >= EntityLifeStage.MapInitialized)
            EnsurePlayerStamina(npc);
    }

    private void OnRangedPlayerDetached(Entity<NpcRangedAttackComponent> npc, ref PlayerDetachedEvent args)
    {
        _advanced.CancelRangedWindup(npc);
        StopPlayerCombat(npc);
    }

    internal void RemoveRangedPossession(EntityUid npc)
    {
        if (!TerminatingOrDeleted(npc))
            _advanced.CancelRangedWindup(npc);
        if (!HasComp<NpcMeleeAttackComponent>(npc))
            StopPlayerCombat(npc);
    }

    private void OnPlayerDetached(EntityUid uid, NpcMeleeAttackComponent npc, PlayerDetachedEvent args) =>
        StopPlayerCombat(uid);

    private void OnShutdown(EntityUid uid, NpcMeleeAttackComponent npc, ComponentShutdown args)
    {
        if (HasComp<NpcRangedAttackComponent>(uid) && TryComp<NpcPlayerCombatComponent>(uid, out var controlled) &&
            !TerminatingOrDeleted(uid))
        {
            ResetInputs(uid);
            ClearMeleePlayerCombat(uid, controlled);
            Dirty(uid, controlled);
            return;
        }

        StopPlayerCombat(uid);
    }

    private void StopPlayerCombat(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid) || !TryComp<NpcPlayerCombatComponent>(uid, out var controlled))
            return;

        ResetInputs(uid);
        _combatStamina.Clear(uid);
        ClearMeleePlayerCombat(uid, controlled);
        if (controlled.GrantedCombatStamina)
            RemComp<CombatStaminaComponent>(uid);
        if (controlled.GrantedStamina)
            RemComp<StaminaComponent>(uid);
        RemComp(uid, controlled);
    }

    private void ClearMeleePlayerCombat(EntityUid uid, NpcPlayerCombatComponent controlled)
    {
        if (controlled.GrantedParry)
            RemComp<MeleeParryComponent>(uid);
        if (controlled.GrantedParryAbility)
            RemComp<MeleeParryAbleComponent>(uid);
        if (controlled.GrantedParryStorage)
            RemComp<MeleeParryStorageComponent>(uid);

        controlled.MeleeConfigured = false;
        controlled.AttackStaminaCost = 0;
        controlled.FallbackBlockProfile = null;
        controlled.CanParryIntrinsically = false;
        controlled.HeavyStrike = null;
        controlled.GrantedParry = false;
        controlled.GrantedParryAbility = false;
        controlled.GrantedParryStorage = false;
    }

    private void ResetInputs(EntityUid uid)
    {
        _advanced.ResetNpcAttackInput(uid);
        _blocking.ResetNpcGuard(uid);
        _parry.ResetNpcParry(uid);
    }
}
