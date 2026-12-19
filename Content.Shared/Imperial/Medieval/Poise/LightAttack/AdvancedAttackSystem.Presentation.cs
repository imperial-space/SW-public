using System;
using System.Numerics;
using Content.Shared.Imperial.Medieval.ChargedAttack;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    private void UpdateScheduledPresentation(EntityUid weapon, AdvancedLightAttackComponent component)
    {
        if (component.PresentationState != AdvancedMeleeVisualState.Scheduled)
            return;
        component.PresentationStrike = component.Strikes;
        if (component.PendingAttack is { } attack && component.Attacker is { } user &&
            TryComp<MeleeWeaponComponent>(weapon, out var melee))
            CaptureScheduledPresentation(user, melee, component, GetNetCoordinates(_aim.GetStrikeCoordinates(user,
                component.NpcHeavyStrike?.Range ?? GetAttackRange(component, melee), attack.Coordinates)));
    }

    private void CaptureScheduledPresentation(EntityUid user, MeleeWeaponComponent melee,
        AdvancedLightAttackComponent component, NetCoordinates aim)
    {
        if (!TryGetEntity(aim.NetEntity, out var coordinateEntity))
            return;
        var coordinates = new EntityCoordinates(coordinateEntity.Value, aim.Position);
        if (!coordinates.IsValid(EntityManager))
            return;
        var target = _transform.ToMapCoordinates(coordinates);
        if (target.MapId != Transform(user).MapID)
            return;
        var offset = target.Position - _transform.GetWorldPosition(user);
        var contactDirection = offset;
        var skillAttack = component.SkillAttackSettings;
        var attackRange = component.NpcHeavyStrike?.Range ?? GetAttackRange(component, melee);
        var contactRange = component.NpcHeavyStrike?.Range ??
            (component.IsCharged ? MathF.Min(attackRange, offset.Length()) : attackRange);
        // Match DoLungeAnimation's existing visual reach buffer.
        var length = MathF.Max(0f, attackRange - 0.2f);
        if (offset.LengthSquared() > length * length)
            offset = Vector2.Normalize(offset) * length;
        var angle = component.NpcHeavyArc is { } heavyArc
            ? Angle.FromDegrees(heavyArc)
            : skillAttack != null ? Angle.FromDegrees(skillAttack.AnimationAngleDegrees)
            : component.IsCharged ? GetChargedAttackArc(component, melee) : melee.Angle;
        var useWideAnimation = component.IsCharged;
        if (component.NpcHeavyArc != null)
            useWideAnimation = true;

        var fallbackAnimation = useWideAnimation ? melee.WideAnimation.Id : melee.Animation.Id;
        var animation = skillAttack?.Animation ?? fallbackAnimation;
        var visual = Snapshot(melee, offset, angle, animation, confirmed: false, skillAttack: skillAttack);
        visual.ContactDirection = contactDirection;
        visual.ContactRange = contactRange;
        visual.ContactArc = component.NpcHeavyArc is { } arc ? Angle.FromDegrees(arc) :
            Angle.FromDegrees(GetAttackArc(component, melee, component.IsCharged));
        var strength = (float)(component.NpcHeavyStrike?.Damage ?? skillAttack?.Damage ?? melee.Damage).GetTotal();
        if (component.IsCharged && component.PendingAttack is { } pending &&
            TryGetEntity(pending.Weapon, out var weapon) && TryComp<ChargedAttackComponent>(weapon, out var charge))
        {
            var fractions = GetChargeFractions(component, component.ChargeEnds, component.MinimumChargeEnd, component.MaximumChargeEnd);
            strength *= GetChargeDamageMultiplier(component, charge, fractions.Damage);
            visual.ContactTarget = charge.LockedPlayerTarget;
        }
        else if (component.NpcHeavyArc == null)
        {
            visual.ContactTarget = component.PendingAttack?.Target;
            if (skillAttack != null)
                strength *= skillAttack.ClickDamageModifier * component.SkillAttackDamageMultiplier;
            else if (!component.IsCharged)
                strength *= (float)melee.ClickDamageModifier;
        }
        visual.ImpactStrength = float.IsFinite(strength) ? Math.Clamp(strength, 0f, 120f) : 0f;
        component.Presentation = visual;
    }

    private static AdvancedMeleeVisualData Snapshot(MeleeWeaponComponent melee, Vector2 worldOffset,
        Angle angle, string? animation, bool confirmed, AdvancedSkillAttackSettings? skillAttack = null)
        => new()
        {
            WorldOffset = worldOffset,
            Angle = angle,
            Animation = animation,
            SwingLeft = skillAttack?.SwingLeft ?? (!confirmed && melee.CPSwingBeverage ? !melee.SwingLeft : melee.SwingLeft),
            SpriteRotation = skillAttack == null ? melee.WideAnimationRotation :
                Angle.FromDegrees(skillAttack.AnimationRotationDegrees),
            Length = skillAttack?.AnimationLength ?? melee.CPAnimationLength,
            Offset = skillAttack?.AnimationOffset ?? melee.CPAnimationOffset,
        };

    /// <summary>
    /// Routes a confirmed lunge after the normal attack checks. The owner uses
    /// the server cue for counters and swings that overlap their parry.
    /// </summary>
    public bool TryPresentAdvancedSwing(EntityUid user, EntityUid weapon, Angle angle, Vector2 localOffset, string? animation)
    {
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var component) ||
            component.Attacker != user || component.Phase != AdvancedLightAttackPhase.Recovery ||
            component.PresentationState != AdvancedMeleeVisualState.Scheduled ||
            !TryComp<MeleeWeaponComponent>(weapon, out var melee))
            return false;
        if (_net.IsClient)
        {
            if (UsesServerSwingCue(user, component))
                return true;
            if (component.SkillAttackSettings?.SwingLeft is not { } left)
                return false;

            // The local lunge builder already applies the weapon's swing direction.
            _melee.DoLunge(user, weapon, left == melee.SwingLeft ? angle : -angle, localOffset, animation);
            return true;
        }

        var parent = Transform(user).ParentUid;
        var worldOffset = parent.IsValid() ? _transform.GetWorldRotation(parent).RotateVec(localOffset) : localOffset;
        var contact = component.Presentation;
        var confirmedPresentation = Snapshot(melee, worldOffset, angle, animation, confirmed: true,
            skillAttack: component.SkillAttackSettings);
        if (contact != null)
        {
            confirmedPresentation.ContactRange = contact.ContactRange;
            confirmedPresentation.ContactArc = contact.ContactArc;
            confirmedPresentation.ContactDirection = contact.ContactDirection;
            confirmedPresentation.ImpactStrength = contact.ImpactStrength;
            confirmedPresentation.ContactTarget = contact.ContactTarget;
        }
        component.Presentation = confirmedPresentation;
        component.PresentationStrike = _timing.CurTime;
        component.PresentationState = AdvancedMeleeVisualState.Confirmed;
        Publish(weapon, component);
        return true;
    }

    /// <summary>Consumed commitments that never produced a lunge must cancel their visual prediction.</summary>
    public void FinishPresentation(EntityUid user, EntityUid weapon, uint attackId)
    {
        if (!_net.IsServer || !TryComp<AdvancedLightAttackComponent>(weapon, out var component) ||
            component.Attacker != user || component.AttackId != attackId ||
            component.PresentationState != AdvancedMeleeVisualState.Scheduled)
            return;
        component.PresentationState = AdvancedMeleeVisualState.Cancelled;
        Publish(weapon, component);
    }
}
