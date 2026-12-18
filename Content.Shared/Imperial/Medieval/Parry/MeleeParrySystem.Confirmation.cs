using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Imperial.Medieval.Parry;
using Content.Shared.Imperial.Medieval.Skills;
using Content.Shared.MeleeParry.Components;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared.MeleeParry;

public enum MeleeParryResult : byte
{
    None,
    Normal,
    Perfect,
}

public enum MeleeParryPhase : byte
{
    Active,
    Grace,
    Linger,
}

public readonly record struct MeleeParryConfirmation(MeleeParryResult Result, MeleeParryPhase Phase,
    TimeSpan Start, TimeSpan ReceivedAt);

[ByRefEvent]
public record struct PendingParryCounterattackEvent(EntityUid Defender, bool Waiting = false);

[Serializable, NetSerializable]
public sealed class MeleeParryImpactCueEvent(NetEntity defender, NetEntity weapon, Angle heading,
    TimeSpan parryStart, TimeSpan impact, NetEntity? attacker = null, NetEntity? attackWeapon = null, uint attackId = 0) : EntityEventArgs
{
    public readonly NetEntity Defender = defender;
    public readonly NetEntity Weapon = weapon;
    public readonly Angle Heading = heading;
    public readonly TimeSpan ParryStart = parryStart;
    public readonly TimeSpan Impact = impact;
    public readonly NetEntity? Attacker = attacker;
    public readonly NetEntity? AttackWeapon = attackWeapon;
    public readonly uint AttackId = attackId;
}

public sealed partial class MeleeParrySystem
{
    internal const float MaximumConfirmationSeconds = 0.1f;
    private const float ParryLingerSeconds = 0.300f;
    private const int MaxLingerRefreshes = 3;
    private float _confirmationSeconds;
    public long ParryInputOrder { get; private set; }
    private readonly Dictionary<EntityUid, List<ParryAttempt>> _confirmationAttempts = new();
    private readonly List<EntityUid> _confirmationRemove = new();

    private sealed class ParryAttempt
    {
        public readonly EntityUid Weapon;
        public readonly TimeSpan Starts;
        public readonly TimeSpan PerfectEnds;
        public readonly TimeSpan Ends;
        public readonly TimeSpan Grace;
        public ParryAttempt? SupersededBy;
        public readonly long Order;
        public readonly TimeSpan ReceivedAt;
        public readonly TimeSpan CooldownEnds;
        public readonly bool PlayerInput;
        public TimeSpan? CooldownClearedAt;

        public MeleeParryResult LingerResult { get; private set; }
        public TimeSpan LingerEnds { get; private set; }
        private TimeSpan _lingerStarts;
        private int _lingerRefreshes;

        public readonly HashSet<(EntityUid Attacker, EntityUid Weapon, TimeSpan Impact)> Hits = new();

        public ParryAttempt(EntityUid weapon, TimeSpan starts, TimeSpan perfectEnds, TimeSpan ends,
            TimeSpan grace, TimeSpan receivedAt, long order, TimeSpan cooldownEnds, bool playerInput)
        {
            Weapon = weapon;
            Starts = starts;
            PerfectEnds = perfectEnds;
            Ends = ends;
            Grace = grace;
            ReceivedAt = receivedAt;
            Order = order;
            CooldownEnds = cooldownEnds;
            PlayerInput = playerInput;
        }

        public bool IsLingeringAt(TimeSpan impact) =>
            LingerResult != MeleeParryResult.None && _lingerStarts <= impact && impact < LingerEnds;

        public void LingerAfterHit(TimeSpan impact, MeleeParryResult result, TimeSpan duration)
        {
            var ends = impact + duration;
            if (LingerResult == MeleeParryResult.None)
            {
                LingerResult = result;
                _lingerStarts = impact;
                LingerEnds = ends;
            }
            else if (_lingerRefreshes < MaxLingerRefreshes && IsLingeringAt(impact) && ends > LingerEnds)
            {
                LingerEnds = ends;
                _lingerRefreshes++;
            }
        }
    }

    /// <summary>Time to hold a parryable hit for defense input, rounded up to whole ticks.</summary>
    public TimeSpan ConfirmationBuffer => TimeSpan.FromTicks(ConfirmationTicks * _timing.TickPeriod.Ticks);

    internal bool WasParryingAt(EntityUid user, TimeSpan time) =>
        TryComp<MeleeParryStorageComponent>(user, out var parry) && parry.VisualWeapon != null &&
        parry.VisualStarts <= time && time < parry.VisualEnds;

    public TimeSpan GetNormalParryBeforeWindow(MeleeParryComponent parry) =>
        _timing.TickRate > 15 ? RoundParryDuration(parry.NormalParryBeforeWindow) : TimeSpan.Zero;

    private long ConfirmationTicks => (long)MathF.Ceiling(_confirmationSeconds * _timing.TickRate);

    private void InitializeConfirmation()
    {
        _cfg.OnValueChanged(CCVars.ParryConfirmationBuffer, value =>
            _confirmationSeconds = float.IsFinite(value) ? Math.Clamp(value, 0f, MaximumConfirmationSeconds) : 0f, true);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnConfirmationRoundRestart);
    }

    private void OnConfirmationRoundRestart(RoundRestartCleanupEvent args)
    {
        _confirmationAttempts.Clear();
    }

    public override void Shutdown()
    {
        _confirmationAttempts.Clear();
        base.Shutdown();
    }

    private void RecordConfirmationAttempt(EntityUid user, EntityUid weapon, MeleeParryComponent parry,
        TimeSpan starts, TimeSpan perfectEnds, TimeSpan ends, TimeSpan receivedAt, TimeSpan cooldownEnds, bool playerInput)
    {
        if (!_netMan.IsServer)
            return;

        if (!_confirmationAttempts.TryGetValue(user, out var attempts))
            _confirmationAttempts[user] = attempts = new();

        var grace = GetNormalParryBeforeWindow(parry);
        var attempt = new ParryAttempt(weapon, starts, perfectEnds, ends, grace, receivedAt, ++ParryInputOrder,
            cooldownEnds, playerInput);
        if (attempts.Count != 0)
            attempts[^1].SupersededBy = attempt;

        attempts.Add(attempt);
    }

    public EntityUid? GetPotentialParryWeapon(EntityUid user, MapCoordinates? incoming = null) =>
        GetPotentialParry(user, incoming)?.Item;

    private (EntityUid Item, MeleeParryStorageComponent Storage, MeleeParryComponent Parry)?
        GetPotentialParry(EntityUid user, MapCoordinates? incoming)
    {
        if (_blocking.PreventsParry(user) || !HasComp<MeleeParryAbleComponent>(user))
            return null;

        if (!TryComp<MeleeParryStorageComponent>(user, out var storage))
            return null;
        if (incoming is { } origin && !CoversNpcParry(user, origin))
            return null;
        return TryFindParryItem(user, out var item, out var parry) ? (item, storage, parry) : null;
    }

    private ParryAttempt? FindConfirmationAttempt(EntityUid defender, EntityUid weapon,
        TimeSpan impact, TimeSpan confirmationDeadline, long inputOrder, out MeleeParryConfirmation confirmation)
    {
        confirmation = default;
        if (!_confirmationAttempts.TryGetValue(defender, out var attempts))
            return null;

        ParryAttempt? graceAttempt = null;
        for (var i = attempts.Count - 1; i >= 0; i--)
        {
            var attempt = attempts[i];
            if (attempt.Weapon != weapon || attempt.ReceivedAt > confirmationDeadline || attempt.Ends <= attempt.Starts)
                continue;

            if (attempt.SupersededBy is { } next && next.ReceivedAt <= confirmationDeadline && StartedByImpact(next))
                continue;

            if (attempt.IsLingeringAt(impact))
            {
                confirmation = new(attempt.LingerResult, MeleeParryPhase.Linger, attempt.Starts, attempt.ReceivedAt);
                return attempt;
            }

            if (StartedByImpact(attempt))
            {
                if (impact >= attempt.Ends)
                    continue;

                var result = impact < attempt.PerfectEnds ? MeleeParryResult.Perfect : MeleeParryResult.Normal;
                confirmation = new(result, MeleeParryPhase.Active, attempt.Starts, attempt.ReceivedAt);
                return attempt;
            }

            // An already active parry takes precedence over a later input's grace period.
            if (attempt.Grace > TimeSpan.Zero && attempt.Starts - impact <= attempt.Grace)
                graceAttempt = attempt;
        }

        if (graceAttempt != null)
            confirmation = new(MeleeParryResult.Normal, MeleeParryPhase.Grace, graceAttempt.Starts, graceAttempt.ReceivedAt);

        return graceAttempt;

        // Inputs processed after contact in the same tick can only qualify through grace.
        bool StartedByImpact(ParryAttempt attempt) =>
            MeleeDefenseInputSystem.IsAtOrBeforeImpact(attempt.Starts, attempt.Order, impact, inputOrder);
    }

    public bool WouldConfirmMeleeParry(EntityUid defender, EntityUid weapon, TimeSpan impact,
        TimeSpan confirmationDeadline, long inputOrder) =>
        _netMan.IsServer && HasComp<MeleeParryComponent>(weapon) && HasComp<MeleeWeaponComponent>(weapon) &&
        HasComp<MeleeParryStorageComponent>(defender) &&
        FindConfirmationAttempt(defender, weapon, impact, confirmationDeadline, inputOrder, out _) != null;

    /// <summary>
    /// Resolve against a defense that covered contact with the defending weapon recorded at contact.
    /// </summary>
    public MeleeParryConfirmation ConfirmMeleeParry(EntityUid user, EntityUid attacker, EntityUid attackingWeapon,
        EntityUid defendingWeapon, TimeSpan impact, TimeSpan confirmationDeadline, long inputOrder, Angle incomingHeading,
        bool defenderAttackingAtImpact, uint attackId = 0, bool allowPerfectParry = true,
        bool applyParryLockout = true, bool allowParryCounterattack = true)
    {
        if (!_netMan.IsServer)
            return default;

        if (FindConfirmationAttempt(user, defendingWeapon, impact, confirmationDeadline, inputOrder,
                out var confirmation) is not { } attempt)
            return default;

        if (!TryComp<MeleeParryComponent>(defendingWeapon, out var parry) ||
            !TryComp<MeleeParryStorageComponent>(user, out var storage))
            return default;

        if (!TryComp<MeleeWeaponComponent>(defendingWeapon, out var defenderMelee) ||
            !TryComp<MeleeWeaponComponent>(attackingWeapon, out var attackerMelee))
            return default;

        // Downgrade before updating linger or granting perfect-parry rewards.
        // This applies to perfect linger as well as a fresh perfect window.
        if (attempt.PlayerInput && defenderAttackingAtImpact)
            allowPerfectParry = false;

        if (!allowPerfectParry && confirmation.Result == MeleeParryResult.Perfect)
            confirmation = confirmation with { Result = MeleeParryResult.Normal };

        if (!attempt.Hits.Add((attacker, attackingWeapon, impact)))
            return confirmation;

        // Resolve linger on the contact timeline, independently of the confirmation wait.
        attempt.LingerAfterHit(impact, confirmation.Result, RoundParryDuration(ParryLingerSeconds));
        var latestAttempt = attempt.SupersededBy == null;
        if (latestAttempt && confirmation.Result == MeleeParryResult.Perfect)
            attempt.CooldownClearedAt ??= _timing.CurTime;

        if (latestAttempt && attempt.LingerEnds > storage.VisualEnds && !_blocking.HasBlockCommitment(user, _timing.CurTime))
        {
            storage.VisualEnds = attempt.LingerEnds;
            Dirty(user, storage);
        }

        ApplySuccessfulParry(user, attacker, attackingWeapon, attackerMelee, defendingWeapon,
            parry, storage, defenderMelee, impact, confirmation.Result, latestAttempt, applyParryLockout);
        if (allowParryCounterattack)
            _advanced.ReplaceWithParryCounterattacks(user, attacker);
        RaiseNetworkEvent(new MeleeParryImpactCueEvent(GetNetEntity(user), GetNetEntity(defendingWeapon),
            incomingHeading, attempt.Starts, impact, GetNetEntity(attacker), GetNetEntity(attackingWeapon), attackId), Filter.Pvs(user, entityManager: EntityManager));
        return confirmation;
    }

    private void PruneConfirmationHistory()
    {
        if (!_netMan.IsServer)
            return;

        _confirmationRemove.Clear();
        var earliest = _timing.CurTime - ConfirmationBuffer;
        foreach (var (user, attempts) in _confirmationAttempts)
        {
            if (TerminatingOrDeleted(user))
            {
                _confirmationRemove.Add(user);
                continue;
            }

            // A superseded attempt only matters while an overlapping contact can still be pending.
            attempts.RemoveAll(attempt => attempt.SupersededBy is { } next && next.Starts < earliest);
            if (attempts.Count == 0)
                _confirmationRemove.Add(user);
        }

        foreach (var user in _confirmationRemove)
            _confirmationAttempts.Remove(user);
    }

}
