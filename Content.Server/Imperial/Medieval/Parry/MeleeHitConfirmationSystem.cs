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
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MeleeLockOnSystem _lockOn = default!;

    private readonly List<PendingHit> _pending = new();
    private readonly Dictionary<EntityUid, GameTick> _inputs = new();
    private readonly Dictionary<ICommonSession, GameTick> _acknowledged = new();

    private readonly record struct Candidate(EntityUid Target, EntityUid? DefendingWeapon, MedievalBlockContact Block,
        Angle ImpactHeading, bool AttackingAtImpact);
    private sealed record PendingHit(EntityUid User, EntityUid Weapon, TimeSpan Impact,
        TimeSpan Due, long ParryInputOrder, bool ParryAble, bool NpcAttacker, int PoiseDamage, List<Candidate> Targets,
        MedievalMeleeRaycastContacts? Contacts, Action<List<EntityUid>, int?> Resolve, uint RecoverySequence,
        TimeSpan Recovery, StaminaCostPaidEvent Stamina)
    {
        public readonly Dictionary<EntityUid, MedievalBlockActivation> LateBlocks = new();
        public readonly Dictionary<EntityUid, TimeSpan> PendingBlockContacts = new();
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
        if (session.AttachedEntity == null || tick == GameTick.Zero || tick > _timing.CurTick ||
            (_acknowledged.TryGetValue(session, out var previous) && tick <= previous))
            return;

        _acknowledged[session] = tick;
    }

    private void OnDefenseInputTime(EntityUid actor, ActorComponent component, ref MeleeDefenseInputTimeEvent args)
    {
        var tick = args.InputTick;
        var current = _timing.CurTick;
        if (args.Session != component.PlayerSession || tick == GameTick.Zero || tick > current ||
            _inputs.TryGetValue(actor, out var previous) && tick < previous)
            return;

        // Keep the rewind bounded by the simulation clock and what this session
        // has already acknowledged through the engine's game-state stream.
        var age = TimeSpan.FromTicks((current.Value - (long)tick.Value) * _timing.TickPeriod.Ticks);
        if (age > _parry.ConfirmationBuffer ||
            !_acknowledged.TryGetValue(args.Session, out var snapshot) || tick <= snapshot)
            return;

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
        var canConfirm = parryAble && contacts?.ParryWeapons.Values.Any(item => item != null) == true ||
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
        var hit = new PendingHit(user, weapon, now, due, _parry.ParryInputOrder,
            parryAble, _lockOn.UsesNpcMeleeTargeting(user), _poise.GetMeleePoiseDamage(weapon), candidates, contacts, resolve,
            melee?.RecoverySequence ?? 0, melee == null ? TimeSpan.Zero : melee.NextAttack - now, melee?.LastSwingStamina ?? default);

        if (hit.Due <= now)
            Confirm(hit);
        else
            AddPendingHit(hit);

        return true;
    }

    private void AddPendingHit(PendingHit hit)
    {
        foreach (var candidate in hit.Targets)
        {
            if (candidate.Block.AtImpact is { Active: true } && candidate.Block.ActiveStart is { } start)
                TrackBlockContact(hit, candidate.Target, start);
        }

        var index = _pending.Count;

        while (index > 0 && _pending[index - 1].Due <= hit.Due)
            index--;

        _pending.Insert(index, hit);
    }

    private Angle GetImpactHeading(EntityUid attacker, EntityUid defender, MapCoordinates origin)
    {
        var target = _transform.GetMapCoordinates(defender);
        var delta = origin.Position - target.Position;
        // The confirmation can run after either actor has moved or turned.
        return target.MapId == origin.MapId && delta.LengthSquared() > 0.000001f
            ? delta.ToWorldAngle()
            : _transform.GetWorldRotation(attacker) + Angle.FromDegrees(180);
    }

    private void OnBlockInput(EntityUid defender, MedievalBlockPressedEvent input, MedievalBlockActivation? activation)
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
            if (!_blocking.AcceptsMeleeActivation(contact, attempt, hit.Impact) ||
                !hit.LateBlocks.TryAdd(defender, attempt))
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
            if (_timing.CurTime < hit.Due)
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

        var rayStops = new HashSet<EntityUid>();
        if (hit.ParryAble && hit.Contacts?.ParryWeapons is { Count: > 0 } rayParryWeapons)
        {
            foreach (var (target, defendingWeapon) in rayParryWeapons)
            {
                if (defendingWeapon is { } defending && !TerminatingOrDeleted(target) && !Paused(target) &&
                    _parry.WouldConfirmMeleeParry(target, defending, hit.Impact, hit.Due, hit.ParryInputOrder))
                    rayStops.Add(target);
            }
        }

        if (hit.Contacts is { } contacts)
        {
            foreach (var (target, contact) in contacts.Blocks)
            {
                var late = hit.LateBlocks.TryGetValue(target, out var activation) ? (MedievalBlockActivation?) activation : null;
                if (ResolveBlockAtImpact(target, contact, late, hit.Impact) != null &&
                    !TerminatingOrDeleted(target) && !Paused(target))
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
            if (TerminatingOrDeleted(candidate.Target) || Paused(candidate.Target) ||
                hit.NpcAttacker && !_lockOn.CanNpcHit(hit.User, candidate.Target) ||
                rayStops.Count > 0 && hit.Contacts?.CanReach(candidate.Target, rayStops) == false)
                continue;

            if (reached++ == SharedMeleeWeaponSystem.MaxTargets)
                break;

            var parry = candidate.DefendingWeapon is { } defending
                ? _parry.ConfirmMeleeParry(candidate.Target, hit.User, hit.Weapon,
                    defending, hit.Impact, hit.Due, hit.ParryInputOrder, candidate.ImpactHeading, candidate.AttackingAtImpact)
                : default;
            var late = hit.LateBlocks.TryGetValue(candidate.Target, out var activation) ? (MedievalBlockActivation?) activation : null;
            var block = ResolveBlockAtImpact(candidate.Target, candidate.Block, late, hit.Impact);
            var blockStart = candidate.Block.ActiveStart ?? late?.Start;
            if (parry.Result != MeleeParryResult.None)
                continue;

            if (block is { Active: true } active && blockStart is { } started)
            {
                _blocking.LingerAfterActiveHit(candidate.Target, active, started);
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

        using (_blocking.BeginConfirmedHit(hit.User, blocks, blockHeadings, hit.Impact))
            hit.Resolve(confirmed, hit.PoiseDamage);
    }

    private MedievalBlock? ResolveBlockAtImpact(EntityUid defender, MedievalBlockContact contact, MedievalBlockActivation? late, TimeSpan impact)
    {
        var block = contact.Resolve(late);
        return block is { Active: false } && _blocking.IsOffBalanceAt(defender, impact) ? null : block;
    }
}
