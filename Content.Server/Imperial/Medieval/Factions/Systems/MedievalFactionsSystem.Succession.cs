using System.Linq;
using Content.Server.GameTicking;
using Content.Shared.GameTicking;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.Factions.Prototypes;
using Content.Shared.Mobs.Systems;
using Content.Shared.SSDIndicator;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Factions;

public sealed partial class MedievalFactionsSystem
{
    [Dependency] private readonly GameTicker _successionTicker = default!;
    [Dependency] private readonly MobStateSystem _successionMobState = default!;
    private sealed class SuccessionElection(EntityUid[] candidates, TimeSpan deadline)
    {
        public readonly EntityUid[] Candidates = candidates;
        public readonly TimeSpan Deadline = deadline;
        public readonly Dictionary<EntityUid, EntityUid> Ballots = new();
    }

    private readonly Dictionary<ProtoId<MedievalFactionPrototype>, SuccessionElection> _elections = new();
    private TimeSpan _nextSuccession;

    private void ResetSuccession()
    {
        _elections.Clear();
        _nextSuccession = TimeSpan.Zero;
    }

    public bool TryGetActiveFactionMember(EntityUid uid) =>
        !TerminatingOrDeleted(uid) && _successionMobState.IsAlive(uid) &&
        _sharedPlayerManager.TryGetSessionByEntity(uid, out var session) &&
        session.AttachedEntity == uid &&
        (!TryComp<SSDIndicatorComponent>(uid, out var ssd) || !ssd.IsSSD);

    public IEnumerable<Entity<MedievalFactionMemberComponent>> GetActiveFactionMembers(ProtoId<MedievalFactionPrototype> faction)
    {
        if (!TryGetFactionDataContainer(out var data) || !data.Value.Comp.CachedMembers.TryGetValue(faction, out var roster))
            yield break;

        foreach (var id in roster.Keys)
        {
            if (GetFactionMemberById(id, out var uid) && uid is { } memberUid &&
                TryComp<MedievalFactionMemberComponent>(memberUid, out var member) &&
                member.Faction == faction && TryGetActiveFactionMember(memberUid))
                yield return (memberUid, member);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_successionTicker.RunLevel != GameRunLevel.InRound || _nextSuccession > _timing.CurTime)
            return;
        _nextSuccession = _timing.CurTime + TimeSpan.FromSeconds(1);

        var members = EntityManager.EntityQuery<MedievalFactionMemberComponent, MetaDataComponent>()
            .Select(pair => new Entity<MedievalFactionMemberComponent>(pair.Item2.Owner, pair.Item1))
            .Where(member => member.Comp.MemberID != 0 && member.Comp.Faction != "Voluntary")
            .GroupBy(member => member.Comp.Faction);

        foreach (var faction in members)
        {
            var active = faction.Where(member => TryGetActiveFactionMember(member.Owner)).ToArray();
            if (active.Any(member => member.Comp.MenuAccess == FactionMenuAccess.Full) || active.Length == 0)
            {
                _elections.Remove(faction.Key);
                SetActingHead(faction, null);
                continue;
            }

            var rank = active.Max(member => member.Comp.Priority);
            var candidates = active.Where(member => member.Comp.Priority == rank).OrderBy(member => member.Comp.MemberID).ToArray();
            var incumbent = candidates.FirstOrDefault(member => member.Comp.ActingHead);
            if (incumbent.Owner.Valid || candidates.Length == 1)
            {
                _elections.Remove(faction.Key);
                SetActingHead(faction, incumbent.Owner.Valid ? incumbent.Owner : candidates[0].Owner);
                continue;
            }

            SetActingHead(faction, null);
            var factionId = faction.Key;
            var candidateIds = candidates.Select(candidate => candidate.Owner).ToArray();
            if (!_elections.TryGetValue(factionId, out var election) || !election.Candidates.SequenceEqual(candidateIds))
            {
                StartSuccessionElection(factionId, active, candidateIds);
                continue;
            }

            if (_timing.CurTime < election.Deadline)
                continue;

            _elections.Remove(factionId);
            var activeIds = active.Select(member => member.Owner).ToHashSet();
            var tally = election.Ballots.Where(ballot => activeIds.Contains(ballot.Key)).Select(ballot => ballot.Value).ToLookup(id => id);
            var winner = candidateIds.OrderByDescending(candidate => tally[candidate].Count()).First();
            SetActingHead(faction, winner);
        }
    }

    private void StartSuccessionElection(ProtoId<MedievalFactionPrototype> faction,
        Entity<MedievalFactionMemberComponent>[] voters, EntityUid[] candidates)
    {
        var election = new SuccessionElection(candidates, _timing.CurTime + TimeSpan.FromSeconds(40));
        _elections[faction] = election;
        var choices = string.Join("\n", candidates.Select((candidate, index) => $"{index + 1}. {Name(candidate)}"));
        foreach (var voter in voters)
        {
            if (!_sharedPlayerManager.TryGetSessionByEntity(voter.Owner, out var session))
                continue;

            var voterUid = voter.Owner;
            _quickDialog.OpenDialog(session, Loc.GetString("medieval-faction-election"),
                Loc.GetString("medieval-faction-election-prompt", ("candidates", choices)), (int choice) =>
                {
                    if (!_elections.TryGetValue(faction, out var current) || !ReferenceEquals(current, election) ||
                        _timing.CurTime >= election.Deadline || session.AttachedEntity != voterUid ||
                        !TryGetActiveFactionMember(voterUid) ||
                        !TryComp<MedievalFactionMemberComponent>(voterUid, out var member) || member.Faction != faction ||
                        choice < 1 || choice > candidates.Length)
                        return;

                    election.Ballots[voterUid] = candidates[choice - 1];
                });
        }
    }

    private void SetActingHead(IEnumerable<Entity<MedievalFactionMemberComponent>> members, EntityUid? head)
    {
        ProtoId<MedievalFactionPrototype>? changed = null;
        foreach (var member in members)
        {
            var acting = member.Owner == head;
            if (acting == member.Comp.ActingHead)
                continue;
            member.Comp.ActingHead = acting;
            if (acting)
                _action.AddAction(member.Owner, ref member.Comp.ActingHeadAction, "FactionRadialPointsMenu");
            else
            {
                _action.RemoveAction(member.Owner, member.Comp.ActingHeadAction);
                member.Comp.ActingHeadAction = null;
            }
            Dirty(member.Owner, member.Comp);
            changed = member.Comp.Faction;
        }

        if (changed is { } faction)
            RefreshFactionMenu(faction);
    }
}
