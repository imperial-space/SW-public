using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Network;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed class EvasiveStepSystem : EntitySystem
{
    [Dependency] private readonly AdvancedAttackSystem _advanced = default!;
    [Dependency] private readonly SkillMovementSystem _movement = default!;
    [Dependency] private readonly CombatSkillSequenceSystem _sequences = default!;
    [Dependency] private readonly INetManager _net = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<EvasiveStepComponent, CombatSkillProviderEvent>(OnProvider);
        SubscribeLocalEvent<EvasiveStepComponent, CombatSkillSequenceOptionsEvent>(OnSequenceOptions);
        SubscribeLocalEvent<EvasiveStepComponent, CombatSkillUseEvent>(OnUse);
    }

    private void OnProvider(Entity<EvasiveStepComponent> ent, ref CombatSkillProviderEvent args)
    {
        if (!_net.IsServer)
            return;
        EnsureComp<EvasiveStepRuntimeComponent>(args.User);
    }

    private void OnSequenceOptions(Entity<EvasiveStepComponent> ent, ref CombatSkillSequenceOptionsEvent args)
    {
        if (MetaData(ent.Owner).EntityPrototype?.ID != args.SkillId.Id)
            return;

        var skill = ent.Comp;
        args.Options = skill.GetSequenceOptions();
        args.AttackTiming = new CombatSkillAttackTiming(
            skill.AttackWindup, skill.AttackWindupExtensionPerDash, skill.DashDuration);
    }

    private void OnUse(Entity<EvasiveStepComponent> ent, ref CombatSkillUseEvent args)
    {
        if (args.Handled || MetaData(ent.Owner).EntityPrototype?.ID != args.SkillId.Id)
            return;
        if (args.Target is not { } target)
            return;
        if (!TryComp<EvasiveStepRuntimeComponent>(args.User, out var state))
            return;

        // Mark this before Core prepares the activation so universal movement exclusivity applies.
        args.IsMovementSkill = true;
        var sequence = CompOrNull<CombatSkillSequenceStateComponent>(args.Action);
        args.ModifiesPendingAttack = sequence?.IsAttackBound == true;
        if (!_sequences.TryPrepare(args, out var activation))
            return;

        var use = args;
        var weapon = activation.Weapon;
        var skill = ent.Comp;
        var user = args.User;
        var starting = activation.Starting;
        var mode = state.Mode;
        var attackId = activation.PendingAttackId;
        if (starting)
        {
            mode = _advanced.TryGetExtendableSkillFeint(user, weapon, out attackId)
                ? EvasiveStepMode.PendingFeint
                : EvasiveStepMode.SkillAttack;
        }
        else if (attackId == 0)
        {
            return;
        }

        var distance = starting ? skill.MaxDistance : state.MaxDistance;
        var duration = starting ? skill.DashDuration : state.DashDuration;
        var extension = state.Extension;
        var bonus = state.DamageBonus;
        if (starting)
        {
            extension = mode == EvasiveStepMode.PendingFeint ? skill.FeintPauseExtension : skill.AttackWindupExtensionPerDash;
            bonus = mode == EvasiveStepMode.PendingFeint ? skill.FeintDamageBonusPerDash : skill.AttackDamageBonusPerDash;
        }
        var count = activation.Options.MaxActivations;
        var attackBound = activation.Options.UseAttackBoundSequence && mode == EvasiveStepMode.SkillAttack;
        if (!ValidSettings(distance, duration, extension, bonus, activation.Settings, count, attackBound))
            return;

        var flags = starting ? GetMovementFlags(skill, activation.Options) : state.MovementFlags;
        if (!_movement.TryPrepare(user, target, distance, duration, out var plan, flags, use.SkillId))
            return;

        // Advanced Combat validates its own effect first. Core then commits payment and the movement
        // before that effect is written, so an expired feint or strike cannot consume another dash.
        bool CommitActivation()
        {
            if (!_sequences.TryActivate(activation, use))
                return false;
            if (_movement.Start(user, weapon, plan, flags, use.SkillId))
                return true;

            Log.Error($"Combat skill movement start was rejected after activation for {ToPrettyString(user)}.");
            _sequences.Cancel(use.Action);
            return false;
        }

        if (mode == EvasiveStepMode.PendingFeint)
        {
            if (!_advanced.TryExtendSkillFeint(user, weapon, TimeSpan.FromSeconds(extension), bonus,
                    TimeSpan.FromSeconds(extension * count), bonus * count, attackId, CommitActivation))
                return;
        }
        else if (starting)
        {
            if (!TryComp<MeleeWeaponComponent>(weapon, out var melee))
                return;
            var attack = skill.GetAttackSettings();
            if (attackBound)
                attack.ModificationLeadSeconds = activation.Options.MinimumRemainingWindup;
            else if (count > 1 && attack.WindupSeconds <= activation.Settings.ActivationInterval)
                return;
            if (!_advanced.TryBeginSkillAttack(user, weapon, melee, target, attack, out attackId,
                    1f + bonus, CommitActivation))
                return;
        }
        else
        {
            var multiplier = 1f + (activation.Index + 1) * bonus;
            if (!_advanced.TryModifySkillAttack(user, weapon, attackId, extension, multiplier, CommitActivation))
                return;
        }

        if (!starting)
            return;

        state.Mode = mode;
        state.MaxDistance = distance;
        state.DashDuration = duration;
        state.Extension = extension;
        state.DamageBonus = bonus;
        state.MovementFlags = flags;
        Dirty(user, state);
        _sequences.BindPendingAttack(activation, attackId, mode == EvasiveStepMode.SkillAttack);
    }

    private static SkillMovementFlags GetMovementFlags(EvasiveStepComponent skill, CombatSkillSequenceOptions options)
    {
        var flags = SkillMovementFlags.None;
        if (options.RequireCombatMode)
            flags |= SkillMovementFlags.RequireCombatMode;
        if (skill.RequireHeldSource)
            flags |= SkillMovementFlags.RequireHeldSource;
        if (skill.CancelOnBlock)
            flags |= SkillMovementFlags.CancelOnBlock;
        if (skill.RequireGrounded)
            flags |= SkillMovementFlags.RequireGrounded;
        if (options.CancelOnPoiseBreak)
            flags |= SkillMovementFlags.CancelOnPoiseBreak;
        return flags;
    }

    private static bool ValidSettings(float distance, float duration, float extension, float bonus,
        CombatSkillSequenceSettings sequence, int maxActivations, bool attackBound)
    {
        if (!float.IsFinite(distance) || distance <= 0f)
            return false;

        if (!float.IsFinite(duration) || duration <= 0f)
            return false;

        if (maxActivations < 1)
            return false;

        if (!attackBound && maxActivations > 1)
        {
            if (sequence.ActivationInterval < duration)
                return false;
        }

        if (!float.IsFinite(extension) || extension < 0f)
            return false;

        if (!float.IsFinite(bonus) || bonus < 0f)
            return false;

        var totalExtension = extension * maxActivations;
        var totalBonus = bonus * maxActivations;

        if (!CombatSkillSequenceSettings.ValidSeconds(totalExtension))
            return false;
        return float.IsFinite(totalBonus);
    }
}
