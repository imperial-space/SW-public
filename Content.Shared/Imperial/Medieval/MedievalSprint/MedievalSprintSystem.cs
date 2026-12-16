using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Imperial.Medieval.Farmer;
using Content.Shared.Imperial.Medieval.Poise.CombatStamina;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Sprint;

public sealed partial class MedievalSprintSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly CombatStaminaSystem _combatStamina = default!;
    [Dependency] private readonly SharedMoverController _mover = default!;

    private const float MinimumSprintVelocitySquared = 0.01f * 0.01f;
    private const double TimeEpsilon = 1e-9; // seconds; only absorbs arithmetic roundoff

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(SharedStaminaSystem));
        UpdatesAfter.Add(typeof(CombatStaminaSystem));
        // Movement is a physics pre-solve controller, not just a regular system update.
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.TickRate == 0)
            return;

        // Use the simulation tick duration rather than a rounded deadline.
        var elapsed = 1d / _timing.TickRate;
        var query = EntityQueryEnumerator<MedievalSprintComponent, InputMoverComponent, StaminaComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out var sprint, out var input, out var stamina, out var physics))
        {
            if (!_net.IsServer && _players.LocalEntity != uid)
                continue;

            var wasSprinting = sprint.Sprinting;
            var wasExhausted = sprint.Exhausted;
            var oldProgress = sprint.SprintProgress;
            var oldCredit = sprint.SprintCreditSeconds;
            UpdateSprint(uid, sprint, input, stamina, physics, elapsed);
            UpdateSprintProgress(sprint, elapsed);
            // Changes during replay must also be dirtied for rollback.
            if (wasSprinting != sprint.Sprinting || wasExhausted != sprint.Exhausted || oldProgress != sprint.SprintProgress || oldCredit != sprint.SprintCreditSeconds)
                Dirty(uid, sprint);
        }
    }

    private static void UpdateExhaustion(MedievalSprintComponent sprint, StaminaComponent stamina)
    {
        var remaining = stamina.CritThreshold - stamina.StaminaDamage;
        sprint.Exhausted = stamina.Critical || (sprint.Exhausted
            ? remaining < sprint.ExhaustionRecoveryThreshold
            : remaining <= sprint.ExhaustionThreshold);
    }

    private void UpdateSprint(EntityUid uid, MedievalSprintComponent sprint, InputMoverComponent input,
        StaminaComponent stamina, PhysicsComponent physics, double elapsed)
    {
        UpdateExhaustion(sprint, stamina);
        // Imperial uses the engine's Walk channel for fast movement.
        var buttons = SharedMoverController.GetNormalizedMovement(input.HeldMoveButtons);
        var requested = (buttons & MoveButtons.Walk) != 0 &&
            (buttons & MoveButtons.AnyDirection) != MoveButtons.None;
        var period = sprint.StaminaGainPeriod.TotalSeconds;
        if (!requested || stamina.Critical || (sprint.Exhausted && !sprint.Sprinting) || period <= TimeEpsilon)
        {
            sprint.Sprinting = false;
            return;
        }

        // A relay source moves a different entity. The remaining checks are
        // shared with the controller that actually applies mob movement.
        if (HasComp<RelayInputMoverComponent>(uid) || !_mover.CanApplyMobMovement(uid, input, physics, out _))
        {
            sprint.Sprinting = false;
            return;
        }

        var allowed = new CanSprintEvent();
        RaiseLocalEvent(uid, ref allowed);
        if (allowed.Cancelled)
        {
            sprint.Sprinting = false;
            return;
        }

        var moving = physics.LinearVelocity.LengthSquared() > MinimumSprintVelocitySquared;
        // Count the initiation tick even when starting from rest. Subsequent
        // stationary ticks do not spend credit or end the sprint session.
        var used = moving || !sprint.Sprinting ? elapsed : 0d;
        // Buy enough time before allowing this tick of sprint movement.
        var credit = Math.Clamp(sprint.SprintCreditSeconds, 0d, period);
        var missing = used - credit;
        var periods = missing > TimeEpsilon ? Math.Ceiling((missing - TimeEpsilon) / period) : 0d;

        if (periods > 0d)
        {
            var modifier = new GetSprintStaminaDamageModifiersEvent(1f);
            RaiseLocalEvent(uid, ref modifier);
            var cost = sprint.StaminaDamage * modifier.Modifier;
            if (HasComp<FarmerBoostComponent>(uid))
                cost *= 0.3f;

            if (!_combatStamina.TrySpendSprint(uid, stamina, (float)(cost * periods)))
            {
                // No partial transaction, and no new sprint below the lockout.
                sprint.Sprinting = false;
                return;
            }
            credit += periods * period;
        }

        sprint.Sprinting = true;
        sprint.SprintCreditSeconds = Math.Clamp(credit - used, 0d, period);
        UpdateExhaustion(sprint, stamina);
    }

    private static void UpdateSprintProgress(MedievalSprintComponent sprint, double elapsed)
    {
        var target = sprint.Sprinting ? 1d : 0d;
        if (sprint.SprintProgress == target)
            return;

        var duration = sprint.Sprinting
            ? sprint.SprintAccelerationTime.TotalSeconds
            : sprint.SprintDecelerationTime.TotalSeconds;
        if (duration <= TimeEpsilon)
        {
            sprint.SprintProgress = target;
            return;
        }

        var step = elapsed / duration;
        var progress = sprint.SprintProgress + (sprint.Sprinting ? step : -step);
        sprint.SprintProgress = Math.Abs(progress - target) <= TimeEpsilon
            ? target : Math.Clamp(progress, 0d, 1d);
    }
}
