using System.Linq;
using Content.Shared.ActionBlocker;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Movement.Pulling.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal sealed record MemoryVisit(NetUserId Owner, PersonalStory Story, MemoryRoom Room,
        EntityCoordinates Return, TimeSpan Until)
    {
        internal bool Warned;
    }

    private readonly Dictionary<EntityUid, MemoryVisit> _memoryVisits = new();
    private readonly HashSet<EntityUid> _enteringMemory = new();
    private readonly Dictionary<NetUserId, TimeSpan> _memoryCooldown = new();
    internal IReadOnlyDictionary<EntityUid, MemoryVisit> MemoryVisits => _memoryVisits;

    private void ResetMemories()
    {
        _memoryVisits.Clear();
        _enteringMemory.Clear();
        _memoryCooldown.Clear();
        _memoryRooms.Clear();
    }

    private EntityUid? MemorySource(PersonalStory s, EntityUid user)
    {
        if (s.Scene != null)
            foreach (var target in s.Scene)
                if (target.IsValid() && Reach(user, target))
                    return target;
        return Reach(user, s.Project.Boards[1]) ? s.Project.Boards[1] : null;
    }

    private bool ReadyForMemory(PersonalStory s, EntityUid user, NetUserId id) =>
        !_fallen && s.Promise == null && !s.Paused && !s.Dormant && Available(s.Project) &&
        !_memoryVisits.ContainsKey(user) && _memoryCooldown.GetValueOrDefault(id) <= Now &&
        (s.Ending || s.Challenge.Until == default || s.Trial is not (StoryTrial.Rush or StoryTrial.Heat)) &&
        _prototypes.HasIndex<StoryMemoryPrototype>(s.Kind.District.Id);

    private bool CanTravelToMemory(PersonalStory s, EntityUid user, NetUserId id, EntityUid source) =>
        CanActInStory(s, user, id) && ReadyForMemory(s, user, id) && MemorySource(s, user) == source &&
        HasComp<PhysicsComponent>(user) && Transform(user).GridUid == s.Project.Center.EntityId &&
        !Transform(user).Anchored && !EntityManager.System<SharedContainerSystem>().IsEntityInContainer(user) &&
        !_buckle.IsBuckled(user) &&
        !(TryComp<PullableComponent>(user, out var pull) && pull.BeingPulled) &&
        EntityManager.System<ActionBlockerSystem>().CanInteract(user, source);

    private async void EnterMemory(PersonalStory s, EntityUid user, ICommonSession session)
    {
        var id = session.UserId;
        if (MemorySource(s, user) is not { } source || !CanTravelToMemory(s, user, id, source) ||
            !_enteringMemory.Add(user))
        {
            _popup.PopupEntity(Loc.GetString("memory-busy"), user, user);
            return;
        }
        try
        {
            var stage = s.Stage;
            var channel = new DoAfterArgs(EntityManager, user, 4, new AwaitedDoAfterEvent(), null, source)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                NeedHand = true,
            };
            if (await _doAfter.WaitDoAfter(channel) != DoAfterStatus.Finished || s.Stage != stage ||
                !CanTravelToMemory(s, user, id, source))
                return;
            BeginMemory(s, user, session, source);
        }
        finally
        {
            _enteringMemory.Remove(user);
        }
    }

    private void BeginMemory(PersonalStory s, EntityUid user, ICommonSession session, EntityUid source)
    {
        var district = _prototypes.Index<StoryMemoryPrototype>(s.Kind.District.Id);
        var room = GetMemoryRoom(district);
        var origin = _transform.ToCoordinates(s.Project.Center.EntityId, _transform.GetMapCoordinates(user));
        if (!Open(origin))
            origin = Transform(source).Coordinates;
        _memoryVisits.Add(user, new MemoryVisit(session.UserId, s, room, origin, Now + Seconds(120)));
        StopRoute(user);
        if (_reading.Remove(user, out var board) && Present(board))
            _rescueUi.CloseUi(board, RescueKey, user);
        _transport.TransportUser(user, room.Arrival);
        _audio.PlayPvs("/Audio/Imperial/Medieval/scroll_use.ogg", user);
        ReadStories(user);
        PointAtWitness(user, session, room);
    }

    private void PointAtWitness(EntityUid user, ICommonSession session, MemoryRoom room)
    {
        var dest = room.At(room.Locations[MemoryWitness]).ToMap(EntityManager, _transform);
        RaiseNetworkEvent(new FactionWaypointEvent(GetNetEntity(user), dest), session);
    }

    private EntityCoordinates? ReturnPoint(MemoryVisit visit)
    {
        if (Present(visit.Return.EntityId))
        {
            if (Open(visit.Return))
                return visit.Return;
            for (var n = 1; n <= 3; n++)
            foreach (var dir in Directions)
            {
                var adjacent = visit.Return.Offset(dir * n);
                if (Open(adjacent))
                    return adjacent;
            }
        }
        foreach (var p in _projects.Where(Available).OrderByDescending(p => p == visit.Story.Project))
            for (var i = 0; i < 3; i++)
                if (Open(p.At(i)))
                    return p.At(i);
        return Present(visit.Return.EntityId) ? visit.Return : null;
    }

    private void LeaveMemory(EntityUid user, MemoryVisit visit)
    {
        if (!_memoryVisits.TryGetValue(user, out var current) || current != visit)
            return;
        if (!Present(user) || Transform(user).MapID != visit.Room.Map)
        {
            // Another system already moved the body. Never recall it from a different map.
            _memoryVisits.Remove(user);
            return;
        }

        if (ReturnPoint(visit) is not { } point)
            return;
        _memoryVisits.Remove(user);
        _memoryCooldown[visit.Owner] = Now + Seconds(30);
        if (TryComp<BuckleComponent>(user, out var buckle) && buckle.Buckled)
            _buckle.Unbuckle((user, buckle), user);
        _transport.TransportUser(user, point);
        _audio.PlayPvs("/Audio/Imperial/Medieval/scroll_use.ogg", user);
        if (!_players.TryGetSessionByEntity(user, out var session) || session.UserId != visit.Owner)
            return;
        RaiseNetworkEvent(new FactionWaypointEvent(GetNetEntity(user), null), session);
        if (!CanReadStory(user))
            return;
        if (_fallen || Now >= visit.Until)
            _popup.PopupEntity(Loc.GetString(_fallen ? "memory-fall" : "memory-timeout"), user, user);
        var s = visit.Story;
        if (_stories.GetValueOrDefault(visit.Owner)?.Active == s && !s.Paused && Available(s.Project))
            GuideStory(user, session, s, MemberStation(s, visit.Owner));
        if (_storyWindows.GetValueOrDefault(user) == visit.Owner)
            SendStories(user, session);
    }

    private void UpdateMemories()
    {
        foreach (var (user, visit) in _memoryVisits.ToArray())
        {
            if (_fallen || Now >= visit.Until || !Present(user) || Transform(user).MapID != visit.Room.Map ||
                !CanActInStory(visit.Story, user, visit.Owner) || !_mobs.IsAlive(user))
            {
                LeaveMemory(user, visit);
                continue;
            }
            if (!visit.Warned && Now + Seconds(20) >= visit.Until)
            {
                visit.Warned = true;
                _popup.PopupEntity(Loc.GetString("memory-warning", ("seconds", Left(visit.Until))), user, user);
                _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
            }
            if (visit.Room.Objects.Any(uid => !Present(uid)))
                RestoreFixtures(visit.Room);
        }
    }
}
