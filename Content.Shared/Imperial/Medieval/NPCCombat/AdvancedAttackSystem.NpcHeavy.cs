using System.Diagnostics.CodeAnalysis;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.NPC;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    public bool TrySelectNpcHeavyAttack(Entity<NpcHeavyAttackComponent> attacker, float roll,
        [NotNullWhen(true)] out NpcMeleeAttackComponent? baseAttack)
    {
        baseAttack = null;
        if (!HasComp<ActiveNPCComponent>(attacker) || !TryComp(attacker, out baseAttack))
            return false;

        var chance = _prototypes.Index(attacker.Comp.HeavyAttackProbability);
        return chance.GuaranteedOn is > 0 && attacker.Comp.ConsecutiveNormals >= chance.GuaranteedOn.Value - 1 ||
            roll < chance.BaseChance;
    }

    public static bool HasValidNpcMeleeGeometry(float range, float arc) =>
        float.IsFinite(range) && range > 0f && arc is > 0f and <= 360f;

    public bool TryBeginNpcHeavyAttack(
        Entity<MeleeWeaponComponent, NpcMeleeAttackComponent, NpcHeavyAttackComponent> attacker, EntityUid target)
    {
        if (!_net.IsServer || !TryComp<TransformComponent>(target, out var targetTransform))
            return false;

        var (user, melee, baseAttack, npc) = attacker;
        if (GetNpcHeavyStrike(melee, baseAttack, npc) is not { } strike)
            return false;

        var attack = new LightAttackEvent(GetNetEntity(target), GetNetEntity(user),
            GetNetCoordinates(targetTransform.Coordinates));
        return TryBegin(user, user, melee, attack, charged: false, npcHeavy: strike);
    }

    public NpcHeavyStrike? GetNpcHeavyStrike(MeleeWeaponComponent melee, NpcMeleeAttackComponent baseAttack,
        NpcHeavyAttackComponent npc)
    {
        var normalSpeed = _prototypes.Index(baseAttack.AttackSpeed);
        var heavySpeed = _prototypes.Index(npc.HeavyAttackSpeed ?? normalSpeed.NextHeavySpeed);
        var range = npc.HeavyAttackRange ?? melee.Range;
        var arc = npc.HeavyAttackArcOverride ?? _prototypes.Index(npc.HeavyAttackArc).ArcDegrees;
        if (!HasValidNpcMeleeGeometry(range, arc) || !NpcMeleeBudget.TryResolve(_prototypes, baseAttack, out var budget, npc))
            return null;

        var profile = _prototypes.Index(npc.HeavyDamageProfile ?? baseAttack.DamageProfile);
        if (!NpcMeleeBudget.TryCalculate(budget, profile, baseAttack, out var result, npc.HeavyPoiseDamageMultiplier))
            return null;

        return new NpcHeavyStrike(heavySpeed.Windup * 1.5f,
            TimeSpan.FromSeconds(normalSpeed.Recovery * 1.25), range, arc, result.Damage, result.PoiseDamage,
            result.ArmorPiercingDamage, npc.HeavyAttackPenetrates);
    }

    public void ResetNpcAttackInput(EntityUid user)
    {
        if (!TryComp<AdvancedLightAttackComponent>(user, out var attack))
            return;

        Cancel(user, attack);
        attack.PrimaryHeld = false;
        attack.UsesPrimaryLatch = false;
        attack.SecondaryHeld = false;
        Dirty(user, attack);
    }

    private void RecordNpcSwing(EntityUid user, bool heavy)
    {
        if (!_net.IsServer || !HasComp<ActiveNPCComponent>(user) ||
            !TryComp<NpcHeavyAttackComponent>(user, out var npc))
            return;

        if (heavy)
            npc.ConsecutiveNormals = 0;
        else if (npc.ConsecutiveNormals < int.MaxValue)
            npc.ConsecutiveNormals++;
    }
}
