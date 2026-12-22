using Content.Shared.Imperial.Medieval.Parry;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Blocking;

public sealed partial class MedievalBlockingSystem
{
    private readonly Dictionary<EntityUid, List<StanceTransition>> _stanceHistory = new();
    private readonly List<EntityUid> _expiredStanceHistory = new();

    private readonly record struct StanceTransition(EntityUid Shield, bool Raised, TimeSpan Time,
        TimeSpan ReceivedAt, long Order);

    /// <summary>Action requests already include their original simulation tick.</summary>
    public bool SetStanceFromAction(EntityUid user, EntityUid shield, bool raised, GameTick inputTick)
    {
        var inputTime = _timing.CurTime;
        if (_net.IsServer && inputTick != GameTick.Zero)
        {
            if (!TryComp<ActorComponent>(user, out var actor))
                return false;

            if (!_defenseInput.TryGetInputTime(user, actor.PlayerSession, inputTick, out inputTime,
                    acceptStale: !raised))
                return false;
        }

        return SetStance(user, shield, raised, inputTime);
    }

    private void RecordStanceTransition(EntityUid user, EntityUid shield, bool raised, TimeSpan inputTime)
    {
        if (!_net.IsServer)
            return;

        if (!_stanceHistory.TryGetValue(user, out var transitions))
            _stanceHistory[user] = transitions = new();

        // An automatic interruption can occur after the next action was sent.
        // It must not be undone retroactively by a later delivered toggle.
        if (transitions.Count > 0 && inputTime < transitions[^1].Time)
            inputTime = transitions[^1].Time;

        transitions.Add(new StanceTransition(shield, raised, inputTime, _timing.CurTime, ++BlockInputOrder));
    }

    private MedievalBlock? ResolveStanceAtImpact(EntityUid defender, MedievalBlockContact contact,
        TimeSpan impact, TimeSpan deadline, long inputOrder)
    {
        if (!_stanceHistory.TryGetValue(defender, out var transitions) || contact.StanceCandidates == null)
            return null;

        for (var i = transitions.Count - 1; i >= 0; i--)
        {
            var transition = transitions[i];
            if (transition.ReceivedAt > deadline)
                continue;

            if (!MeleeDefenseInputSystem.IsAtOrBeforeImpact(transition.Time, transition.Order, impact, inputOrder))
                continue;

            // The most recent eligible toggle owns the state, including lowering.
            // Stance has no pre-activation grace.
            if (!transition.Raised)
                return null;

            foreach (var block in contact.StanceCandidates)
            {
                if (block.Shield == transition.Shield)
                    return FilterConfirmedBlock(defender, block, impact);
            }
            return null;
        }
        return null;
    }

    private void PruneStanceHistory(TimeSpan earliest)
    {
        _expiredStanceHistory.Clear();
        foreach (var (user, transitions) in _stanceHistory)
        {
            if (TerminatingOrDeleted(user))
            {
                _expiredStanceHistory.Add(user);
                continue;
            }

            // Keep the predecessor of the oldest potentially pending contact.
            while (transitions.Count > 1 && transitions[1].Time < earliest &&
                transitions[1].ReceivedAt < earliest)
                transitions.RemoveAt(0);

            if (transitions.Count == 1 && !transitions[0].Raised && transitions[0].ReceivedAt < earliest)
                _expiredStanceHistory.Add(user);
        }
        foreach (var user in _expiredStanceHistory)
            _stanceHistory.Remove(user);
    }
}
