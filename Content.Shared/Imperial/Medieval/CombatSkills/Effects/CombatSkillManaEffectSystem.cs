using Content.Shared.Imperial.Medieval.Magic.Mana;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using static Content.Shared.Imperial.Medieval.CombatSkills.CombatSkillManaTrigger;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed class CombatSkillManaEffectSystem : EntitySystem
{
    [Dependency] private readonly ManaSystem _mana = default!;
    [Dependency] private readonly CombatSkillSequenceSystem _sequences = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CombatSkillManaEffectComponent, CombatSkillBeforeActivationEvent>(BeforeActivation);
        if (!_net.IsServer)
            return;

        SubscribeLocalEvent<CombatSkillManaEffectComponent, CombatSkillProviderChangedEvent>(ProviderChanged);
        SubscribeLocalEvent<CombatSkillManaEffectComponent, CombatSkillActivatedEvent>(Activated);
        SubscribeLocalEvent<CombatSkillManaEffectComponent, ManaUpkeepFailedEvent>(UpkeepFailed);
        SubscribeLocalEvent<CombatSkillManaEffectComponent, ComponentShutdown>(ShutdownEffects);
        SubscribeLocalEvent<CombatSkillUserComponent, CombatSkillSequenceEndedEvent>(SequenceEnded);
        SubscribeLocalEvent<CombatSkillUserComponent, ComponentShutdown>(ShutdownUser);
        SubscribeLocalEvent<CombatSkillManaTimerComponent, EntityUnpausedEvent>(Unpaused);
    }

    private static ManaSource Source(EntityUid action, int index) => new(action, $"combat-skill-{index}");

    private void BeforeActivation(Entity<CombatSkillManaEffectComponent> ent, ref CombatSkillBeforeActivationEvent args)
    {
        var needsUpkeep = false;
        foreach (var effect in ent.Comp.Effects)
        {
            if (effect.Activation == WhileHeld)
                continue;

            if (!effect.IsValid())
            {
                args.Cancelled = true;
                return;
            }

            needsUpkeep |= effect.SelfMaintained && effect.Consumption > 0f;
        }

        if (!needsUpkeep)
            return;

        // A payment reaching zero would immediately invalidate the new upkeep.
        if (!TryComp<ManaComponent>(args.User, out var mana) || mana.IsManaCritical)
            args.Cancelled = true;
        else if (!TryComp<ManaStatsComponent>(args.User, out var stats) || stats.MaxMana <= 0f)
            args.Cancelled = true;
        else if (mana.Mana <= args.Cost.Mana)
            args.Cancelled = true;
    }

    private void ProviderChanged(Entity<CombatSkillManaEffectComponent> ent, ref CombatSkillProviderChangedEvent args)
    {
        // An equivalent replacement keeps the existing sources and capacity intact.
        if (args.Current != null)
        {
            if (args.Previous == null)
                Apply(ent, args.User, WhileHeld);
            return;
        }

        for (var i = 0; i < ent.Comp.Effects.Length; i++)
        {
            var effect = ent.Comp.Effects[i];
            var cancelTimer = effect.Activation == AfterActivation && effect.CancelOnUnequip;
            if (effect.Activation == WhileHeld || cancelTimer)
                Remove(ent.Owner, args.User, i);
        }
    }

    private void Activated(Entity<CombatSkillManaEffectComponent> ent, ref CombatSkillActivatedEvent args)
    {
        if (args.Starting)
            Apply(ent, args.User, WhileActive);
        Apply(ent, args.User, AfterActivation);
    }

    private void Apply(Entity<CombatSkillManaEffectComponent> ent, EntityUid user, CombatSkillManaTrigger trigger)
    {
        for (var i = 0; i < ent.Comp.Effects.Length; i++)
        {
            var effect = ent.Comp.Effects[i];
            if (effect.Activation != trigger)
                continue;

            // Activation effects have already been validated before payment.
            if (trigger == WhileHeld && !effect.IsValid())
                continue;

            var source = Source(ent.Owner, i);
            if (effect.Consumption > 0f &&
                !_mana.SetManaConsumption(user, source, effect.Consumption, effect.SelfMaintained))
                continue;

            if (effect.Modifiers != ManaModifiers.Neutral)
                _mana.SetManaModifier(user, source, effect.Modifiers);

            if (trigger != AfterActivation)
                continue;

            var timer = EnsureComp<CombatSkillManaTimerComponent>(ent.Owner);
            timer.User = user;
            timer.Deadlines[i] = _timing.CurTime + TimeSpan.FromSeconds(effect.Duration);
        }
    }

    private void Remove(EntityUid action, EntityUid user, int index)
    {
        if (TryComp<CombatSkillManaTimerComponent>(action, out var timer))
            timer.Deadlines.Remove(index);

        var source = Source(action, index);
        _mana.RemoveManaConsumption(user, source);
        _mana.RemoveManaModifier(user, source);
    }

    private void SequenceEnded(Entity<CombatSkillUserComponent> ent, ref CombatSkillSequenceEndedEvent args)
    {
        if (!TryComp<CombatSkillManaEffectComponent>(args.Action, out var effects))
            return;

        for (var i = 0; i < effects.Effects.Length; i++)
        {
            if (effects.Effects[i].Activation == WhileActive)
                Remove(args.Action, ent.Owner, i);
        }
    }

    private void UpkeepFailed(Entity<CombatSkillManaEffectComponent> ent, ref ManaUpkeepFailedEvent args)
    {
        for (var i = 0; i < ent.Comp.Effects.Length; i++)
        {
            if (Source(ent.Owner, i).EffectId != args.EffectId)
                continue;

            Remove(ent.Owner, args.Target, i);
            if (ent.Comp.Effects[i].Activation == WhileActive)
                _sequences.Cancel(ent.Owner);
            return;
        }
    }

    private void ShutdownEffects(Entity<CombatSkillManaEffectComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<CombatSkillSequenceStateComponent>(ent.Owner, out var state))
            RemoveAll(ent.Owner, state.User, ent.Comp);
    }

    private void ShutdownUser(Entity<CombatSkillUserComponent> ent, ref ComponentShutdown args)
    {
        foreach (var action in ent.Comp.KnownActions.Values)
        {
            if (TryComp<CombatSkillManaEffectComponent>(action, out var effects))
                RemoveAll(action, ent.Owner, effects);
        }
    }

    private void RemoveAll(EntityUid action, EntityUid user, CombatSkillManaEffectComponent effects)
    {
        for (var i = 0; i < effects.Effects.Length; i++)
            Remove(action, user, i);
    }

    private void Unpaused(Entity<CombatSkillManaTimerComponent> ent, ref EntityUnpausedEvent args)
    {
        foreach (var index in ent.Comp.Deadlines.Keys)
            ent.Comp.Deadlines[index] += args.PausedTime;
    }

    public override void Update(float frameTime)
    {
        if (!_net.IsServer)
            return;

        var query = EntityQueryEnumerator<CombatSkillManaTimerComponent>();
        while (query.MoveNext(out var action, out var timer))
        {
            foreach (var (index, deadline) in timer.Deadlines)
            {
                if (_timing.CurTime >= deadline)
                    Remove(action, timer.User, index);
            }

            if (timer.Deadlines.Count == 0)
                RemCompDeferred<CombatSkillManaTimerComponent>(action);
        }
    }
}
