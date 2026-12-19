using System.Linq;
using System.Numerics;
using Robust.Server.GameStates;
using Content.Shared.GameTicking;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Content.Shared.Damage.Events;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.Parry;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Server.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Imperial.Medieval.Poise.MeleeLockOn;
using Content.Shared.MeleeParry;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Parry;

/// <summary>
/// Holds validated melee consequences for a short delivery allowance. Contact,
/// attacking weapon and charge/grip poise are captured before the wait.
/// </summary>
public sealed class MeleeHitConfirmationSystem : EntitySystem
{
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly MedievalMeleeRaycastSystem _raycast = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IServerGameStateManager _gameState = default!;
    [Dependency] private readonly MeleeParrySystem _parry = default!;
    [Dependency] private readonly AdvancedAttackSystem _attacks = default!;
    [Dependency] private readonly PoiseSystem _poise = default!;
    [Dependency] private readonly PoiseImpactSystem _impactPoise = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MeleeLockOnSystem _lockOn = default!;

    private readonly List<PendingHit> _pending = new();
    private readonly Dictionary<EntityUid, GameTick> _inputs = new();
    private readonly Dictionary<ICommonSession, GameTick> _acknowledged = new();

    private readonly record struct Candidate(EntityUid Target, EntityUid? DefendingWeapon, MedievalBlockContact Block,
        Angle ImpactHeading, bool AttackingAtImpact);
    private sealed record PendingHit(EntityUid User, EntityUid Weapon, TimeSpan Impact,
        TimeSpan Due, long ParryInputOrder, long BlockInputOrder, bool ParryAble, bool NpcAttacker,
        int PoiseDamage, List<Candidate> Targets, MedievalMeleeRaycastContacts? Contacts,
        Action<List<EntityUid>, int?> Resolve, uint RecoverySequence, TimeSpan Recovery,
        StaminaCostPaidEvent Stamina, uint AttackId, bool AllowPerfectParry, bool ApplyParryLockout,
        bool AllowParryCounterattack)
    {
        public readonly Dictionary<EntityUid, TimeSpan> PendingBlockContacts = new();
        public readonly HashSet<EntityUid> ContactEntities = CollectContactEntities(Targets, Contacts);

        private static HashSet<EntityUid> CollectContactEntities(List<Candidate> targets,
            MedievalMeleeRaycastContacts? contacts)
        {
            var entities = new HashSet<EntityUid>();
            foreach (var target in targets)
                entities.Add(target.Target);
            if (contacts != null)
            {
                entities.UnionWith(contacts.Targets);
                entities.UnionWith(contacts.Blocks.Keys);
                entities.UnionWith(contacts.ParryWeapons.Keys);
            }
            return entities;
        }
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<ActorComponent, MeleeDefenseInputTimeEvent>(OnDefenseInputTime);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<PendingParryCounterattackEvent>(OnPendingParryCounterattack);
        _blocking.BlockInputExecuted += OnBlockInput;
        _gameState.ClientAck += OnClientStateAck;
    }

    public override void Shutdown()
    {
        _blocking.BlockInputExecuted -= OnBlockInput;
        _gameState.ClientAck -= OnClientStateAck;
        _pending.Clear();
        _inputs.Clear();
        _acknowledged.Clear();
        base.Shutdown();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _pending.Clear();
        _inputs.Clear();
    }

    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        _inputs.Remove(args.Entity);
        _acknowledged.Remove(args.Player);
    }

    private void OnPendingParryCounterattack(ref PendingParryCounterattackEvent args)
    {
        // Keep a due swing available until a known parry of an incoming hit is confirmed.
        foreach (var hit in _pending)
        {
            foreach (var target in hit.Targets)
            {
                if (!hit.AllowParryCounterattack)
                    continue;

                if (target.Target != args.Defender || target.DefendingWeapon is not { } weapon ||
                    !_parry.WouldConfirmMeleeParry(args.Defender, weapon, hit.Impact, hit.Due, hit.ParryInputOrder))
                    continue;

                args.Waiting = true;
                return;
            }
        }
    }

    private void OnClientStateAck(ICommonSession session, GameTick tick)
    {
        if (session.AttachedEntity == null || tick == GameTick.Zero || tick > _timing.CurTick)
            return;

        if (_acknowledged.TryGetValue(session, out var previous) && tick <= previous)
            return;

        _acknowledged[session] = tick;
    }

    private void OnDefenseInputTime(EntityUid actor, ActorComponent component, ref MeleeDefenseInputTimeEvent args)
    {
        var tick = args.InputTick;
        var current = _timing.CurTick;
        if (args.Session != component.PlayerSession || tick == GameTick.Zero || tick > current)
            return;

        if (!args.HistoricalRelease && _inputs.TryGetValue(actor, out var previous) && tick < previous)
            return;

        // Keep the rewind bounded by the simulation clock and what this session
        // has already acknowledged through the engine's game-state stream.
        var age = TimeSpan.FromTicks((current.Value - (long)tick.Value) * _timing.TickPeriod.Ticks);
        if (age > _parry.ConfirmationBuffer)
            return;

        if (!_acknowledged.TryGetValue(args.Session, out var snapshot) || tick <= snapshot)
            return;

        if (!_inputs.TryGetValue(actor, out var latest) || tick > latest)
            _inputs[actor] = tick;
        args.Time -= age;
    }

    public bool TrySchedule(EntityUid user, EntityUid weapon, List<EntityUid> targets,
        MedievalMeleeRaycastContacts? contacts, Action<List<EntityUid>, int?> resolve)
    {
        TryComp<MeleeWeaponComponent>(weapon, out var melee);
        var parryAble = _raycast.IsParryable(user, weapon);
        var blockable = melee?.Blockable ?? true;
        if (targets.Count == 0)
            return false;

        var now = _timing.CurTime;
        var candidates = new List<Candidate>(targets.Count);
        var canConfirm = (parryAble && contacts?.ParryWeapons.Values.Any(item => item != null) == true) ||
            contacts?.Blocks.Values.Any(block => block.CanChange) == true;
        var origin = _transform.GetMapCoordinates(user);
        foreach (var target in targets)
        {
            var defendingWeapon = parryAble
                ? contacts?.ParryWeapons.TryGetValue(target, out var rayParry) == true
                    ? rayParry : _parry.GetPotentialParryWeapon(target, origin)
                : null;
            var block = contacts?.Blocks.TryGetValue(target, out var rayBlock) == true
                ? rayBlock : _blocking.CaptureMeleeContact(target, user, blockable);
            canConfirm |= defendingWeapon != null || block.CanChange || _blocking.IsAwaitingBlockOutcomeAt(target, now);
            var impactHeading = defendingWeapon != null || block.CanChange || block.AtImpact != null
                ? GetImpactHeading(user, target, origin)
                : Angle.Zero;
            var attackingAtImpact = defendingWeapon != null && _attacks.HasPendingMeleeAttack(target);
            candidates.Add(new Candidate(target, defendingWeapon, block, impactHeading, attackingAtImpact));
        }

        var due = canConfirm ? now + _parry.ConfirmationBuffer : now;
        var attackId = GetImpactAttackId(user, weapon, now);
        var skillAttack = _attacks.GetSkillAttackSettings(user, weapon);
        var poiseDamage = skillAttack?.PoiseDamage ?? _poise.GetMeleePoiseDamage(weapon);
        var recovery = skillAttack != null
            ? TimeSpan.FromSeconds(skillAttack.RecoverySeconds)
            : melee == null ? TimeSpan.Zero : melee.NextAttack - now;
        // Capture defense rules at contact: the skill profile can be cleared or
        // replaced before the deferred confirmation runs.1
        var hit = new PendingHit(user, weapon, now, due, _parry.ParryInputOrder, _blocking.BlockInputOrder,
            parryAble, _lockOn.UsesNpcMeleeTargeting(user), poiseDamage, candidates, contacts, resolve,
            melee?.RecoverySequence ?? 0, recovery, melee?.LastSwingStamina ?? default, attackId,
            skillAttack?.AllowPerfectParry ?? true, skillAttack?.ApplyParryLockout ?? true,
            skillAttack?.AllowParryCounterattack ?? true);

        if (hit.Due <= now && !_pending.Any(earlier => SharesContact(earlier, hit)))
            Confirm(hit);
        else
            AddPendingHit(hit);

        return true;
    }

    private uint GetImpactAttackId(EntityUid user, EntityUid weapon, TimeSpan now)
    {
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var advanced) || advanced.Attacker != user)
            return 0u;

        if (advanced.Phase != AdvancedLightAttackPhase.Recovery ||
            advanced.PresentationState is not (AdvancedMeleeVisualState.Scheduled or AdvancedMeleeVisualState.Confirmed))
            return 0u;

        return advanced.Strikes <= now && now - advanced.Strikes <= _timing.TickPeriod ? advanced.AttackId : 0u;
    }

    private void AddPendingHit(PendingHit hit)
    {
        foreach (var candidate in hit.Targets)
        {
            if (candidate.Block.AtImpact is { Active: true } && candidate.Block.ActiveStart is { } start)
                TrackBlockContact(hit, candidate.Target, start);
        }

        // Impacts are captured on the simulation thread in chronological order.
        // Append rather than sorting by receipt deadline (which reverses ties).
        _pending.Add(hit);
    }

    private static bool SharesContact(PendingHit earlier, PendingHit later) =>
        earlier.ContactEntities.Overlaps(later.ContactEntities);

    private Angle GetImpactHeading(EntityUid attacker, EntityUid defender, MapCoordinates origin)
    {
        var target = _transform.GetMapCoordinates(defender);
        var delta = origin.Position - target.Position;
        // The confirmation can run after either actor has moved or turned.
        return target.MapId == origin.MapId && delta.LengthSquared() > 0.000001f
            ? delta.ToWorldAngle()
            : _transform.GetWorldRotation(attacker) + Angle.FromDegrees(180);
    }

    private void OnBlockInput(EntityUid defender, MedievalBlockPressedEvent _, MedievalBlockActivation? activation)
    {
        if (activation is not { } attempt)
            return;

        var now = _timing.CurTime;
        foreach (var hit in _pending)
        {
            if (now > hit.Due)
                continue;

            var contact = hit.Contacts?.Blocks.TryGetValue(defender, out var rayBlock) == true
                ? rayBlock
                : hit.Targets.Find(candidate => candidate.Target == defender).Block;
            if (!_blocking.AcceptsMeleeActivation(contact, attempt, hit.Impact))
                continue;

            if (contact.ActiveStart == null && contact.Resolve(attempt) is { Active: true })
                TrackBlockContact(hit, defender, attempt.Start);
        }
    }

    private void TrackBlockContact(PendingHit hit, EntityUid defender, TimeSpan start)
    {
        if (!hit.PendingBlockContacts.ContainsKey(defender) && _blocking.TrackPendingBlockContact(defender, start))
            hit.PendingBlockContacts.Add(defender, start);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        for (var i = 0; i < _pending.Count;)
        {
            var hit = _pending[i];
            // A later hit may have a shorter (or zero) delivery allowance. It
            // must not mutate the same defense before an older pending impact.
            // Its own Due is unchanged and still bounds accepted input messages.
            if (_timing.CurTime < hit.Due || _pending.Take(i).Any(earlier => SharesContact(earlier, hit)))
            {
                i++;
                continue;
            }

            // Remove before callbacks: a secondary attack must not execute this hit twice.
            _pending.RemoveAt(i);
            try
            {
                Confirm(hit);
            }
            finally
            {
                foreach (var (defender, start) in hit.PendingBlockContacts)
                    _blocking.FinishPendingBlockContact(defender, start);
            }
        }
    }

    private void Confirm(PendingHit hit)
    {
        if (TerminatingOrDeleted(hit.User) || TerminatingOrDeleted(hit.Weapon) || Paused(hit.User) || Paused(hit.Weapon))
            return;

        // Already delivered direct hits have priority over historical melee.
        _impactPoise.FlushGuardPowerHits();
        var rayStops = new HashSet<EntityUid>();
        if (hit.ParryAble && hit.Contacts?.ParryWeapons is { Count: > 0 } rayParryWeapons)
        {
            foreach (var (target, defendingWeapon) in rayParryWeapons)
            {
                if (defendingWeapon is not { } defending || TerminatingOrDeleted(target) || Paused(target))
                    continue;

                if (_parry.WouldConfirmMeleeParry(target, defending, hit.Impact, hit.Due, hit.ParryInputOrder))
                    rayStops.Add(target);
            }
        }

        if (hit.Contacts is { } contacts)
        {
            foreach (var (target, contact) in contacts.Blocks)
            {
                if (_blocking.WouldConfirmMeleeBlock(target, contact, hit.Impact, hit.Due,
                        hit.BlockInputOrder) && !TerminatingOrDeleted(target) && !Paused(target))
                    rayStops.Add(target);
            }
        }

        var confirmed = new List<EntityUid>(hit.Targets.Count);
        var blocks = new Dictionary<EntityUid, MedievalBlock?>();
        Dictionary<EntityUid, Angle>? blockHeadings = null;
        var attackerPenalized = false;
        var reached = 0;
        foreach (var candidate in hit.Targets)
        {
            if (TerminatingOrDeleted(candidate.Target) || Paused(candidate.Target))
                continue;

            if (hit.NpcAttacker && !_lockOn.CanNpcHit(hit.User, candidate.Target))
                continue;

            if (rayStops.Count > 0 && hit.Contacts?.CanReach(candidate.Target, rayStops) == false)
                continue;

            if (reached++ == SharedMeleeWeaponSystem.MaxTargets)
                break;

            var parry = candidate.DefendingWeapon is { } defending
                ? _parry.ConfirmMeleeParry(candidate.Target, hit.User, hit.Weapon,
                    defending, hit.Impact, hit.Due, hit.ParryInputOrder, candidate.ImpactHeading,
                    candidate.AttackingAtImpact, hit.AttackId, allowPerfectParry: hit.AllowPerfectParry,
                    applyParryLockout: hit.ApplyParryLockout, allowParryCounterattack: hit.AllowParryCounterattack)
                : default;
            var block = _blocking.ResolveMeleeBlockAtImpact(candidate.Target, candidate.Block, hit.Impact,
                hit.Due, hit.BlockInputOrder, out var blockStart);
            if (parry.Result != MeleeParryResult.None)
                continue;

            if (block is { Active: true } active && blockStart is { } started)
            {
                _blocking.LingerAfterActiveHit(candidate.Target, active, started, hit.Impact);
                _blocking.RewardActiveBlock(candidate.Target, active, hit.Stamina);
                if (!attackerPenalized)
                {
                    _blocking.PenalizeBlockedAttack(hit.User, hit.Weapon, hit.RecoverySequence, hit.Recovery, active, hit.Stamina);
                    attackerPenalized = true;
                }
            }

            confirmed.Add(candidate.Target);
            blocks[candidate.Target] = block;
            if (block != null)
            {
                blockHeadings ??= new();
                blockHeadings[candidate.Target] = candidate.ImpactHeading;
            }
        }

        if (confirmed.Count == 0)
            return;

        using (_blocking.BeginConfirmedHit(hit.User, blocks, blockHeadings, hit.Impact, hit.Weapon, hit.AttackId))
            hit.Resolve(confirmed, hit.PoiseDamage);
    }

}
