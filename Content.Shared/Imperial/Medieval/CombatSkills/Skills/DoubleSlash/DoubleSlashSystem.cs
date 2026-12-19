using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Weapons.Melee;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed class DoubleSlashSystem : EntitySystem
{
    [Dependency] private readonly AdvancedAttackSystem _advanced = default!;
    [Dependency] private readonly CombatSkillSequenceSystem _sequences = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<DoubleSlashComponent, CombatSkillSequenceOptionsEvent>(OnOptions);
        SubscribeLocalEvent<DoubleSlashComponent, CombatSkillUseEvent>(OnUse);
        SubscribeLocalEvent<DoubleSlashComponent, CombatSkillFollowupEvent>(OnFollowup);
    }

    private void OnOptions(Entity<DoubleSlashComponent> ent, ref CombatSkillSequenceOptionsEvent args)
    {
        if (MetaData(ent.Owner).EntityPrototype?.ID == args.SkillId.Id)
            args.Options = ent.Comp.GetSequenceOptions();
    }

    private void OnUse(Entity<DoubleSlashComponent> ent, ref CombatSkillUseEvent args)
    {
        if (args.Handled || args.Action != ent.Owner)
            return;
        if (args.Target is not { } target || !_sequences.TryPrepare(args, out var activation))
            return;
        if (!TryComp<MeleeWeaponComponent>(activation.Weapon, out var melee))
            return;

        // Validate both profiles before committing the single resource payment.
        var skill = ent.Comp;
        if (skill.SecondWindup <= 0f || !skill.GetAttack(true).IsValid())
            return;
        var use = args;
        if (_advanced.TryBeginSkillAttack(args.User, activation.Weapon, melee, target,
                skill.GetAttack(false), out var id, commitActivation: () => _sequences.TryActivate(activation, use)))
            _sequences.BindPendingAttack(activation, id, ownsAttack: true);
    }

    private void OnFollowup(Entity<DoubleSlashComponent> ent, ref CombatSkillFollowupEvent args)
    {
        if (args.CompletedStage == 1)
            args.Next = ent.Comp.GetAttack(true);
    }
}
