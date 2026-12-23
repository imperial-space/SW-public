using Content.Server.Cult.Components;
using Content.Server.GameTicking.Rules;
using Content.Server.Imperial.Medieval.SkeletonInvasion;
using Content.Shared.Imperial.Medieval.SkeletonInvasion;
using Content.Shared.Mobs.Systems;
using Content.Shared.Chat;
using Content.Shared.Imperial.Medieval.Calendar;
using Robust.Server.Spawners;
using Robust.Shared.Random;
using Robust.Shared.Spawners;

namespace Content.Server.Imperial.Medieval.BoneCradle;

public sealed class BoneCradleSystem : GameRuleSystem<BoneCradleRuleComponent>
{
    [Dependency] private readonly SkeletonProgressionSystem _progression = default!;

    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesBefore.Add(typeof(TimedDespawnSystem));

        SubscribeLocalEvent<CalendarEventAvailabilityEvent>(OnEventAvailability);
        SubscribeLocalEvent<CalendarEventStartedEvent>(OnCalendarEventStarted);
        SubscribeLocalEvent<BoneCradleComponent, ComponentStartup>(OnCradleStartup);
        SubscribeLocalEvent<MorbiusEventRewardComponent, MapInitEvent>(OnRewardInit, after: [typeof(BoneCradleTeleportSystem)]);
        SubscribeLocalEvent<MorbiusEventRewardComponent, TimedDespawnEvent>(OnCradleExpired);
    }

    private void OnEventAvailability(CalendarEventAvailabilityEvent args)
    {
        var query = QueryActiveRules();
        while (query.MoveNext(out _, out var component, out _))
        {
            if (args.Prototype.ID != component.CalendarEvent.Id)
                continue;

            args.Available &= GetSpawnMarkers().Count > 0;
            return;
        }
    }

    private void OnCalendarEventStarted(CalendarEventStartedEvent args)
    {
        var query = QueryActiveRules();
        while (query.MoveNext(out _, out var component, out _))
        {
            if (args.EventId != component.CalendarEvent)
                continue;

            if (FindCradle() is { } existing)
            {
                Log.Error($"Cannot spawn a bone cradle for calendar event {args.EventId}: {ToPrettyString(existing)} already exists.");
                return;
            }

            var markers = GetSpawnMarkers();
            if (markers.Count == 0)
            {
                Log.Error($"Cannot spawn a bone cradle for calendar event {args.EventId}: no available spawn markers found.");
                return;
            }

            var marker = RobustRandom.Pick(markers);
            var transform = Transform(marker);
            var message = Loc.GetString(component.SpawnAnnouncement,
                ("location", Loc.GetString(GetMarkerLocation(transform, component))));
            ChatManager.ChatMessageToAll(ChatChannel.Radio, message, message, EntityUid.Invalid, false, true,
                colorOverride: component.AnnouncementColor);
            Spawn(component.CradlePrototype, transform.Coordinates);
            return;
        }
    }

    private void OnCradleStartup(Entity<BoneCradleComponent> ent, ref ComponentStartup args)
    {
        if (FindCradle(ent.Owner) is { } existing)
        {
            Log.Error($"Cannot initialize a second bone cradle {ToPrettyString(ent.Owner)}: {ToPrettyString(existing)} already exists.");
            QueueDel(ent.Owner);
            return;
        }
    }

    private void OnRewardInit(Entity<MorbiusEventRewardComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.RewardInterval <= TimeSpan.Zero || ent.Comp.PointsPerReward <= 0 ||
            !TryComp<BoneCradleTeleportComponent>(ent, out var teleport) ||
            !TryComp<TimedDespawnComponent>(ent, out var despawn))
            return;

        ent.Comp.NextReward = teleport.GraceEndsAt + ent.Comp.RewardInterval;
        ent.Comp.RewardEnd = Timing.CurTime + TimeSpan.FromSeconds(despawn.Lifetime);
        ent.Comp.RewardsEnabled = true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<MorbiusEventRewardComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (!component.RewardsEnabled || TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;

            AwardPoints(uid, component, Timing.CurTime);
        }
    }

    private void OnCradleExpired(Entity<MorbiusEventRewardComponent> ent, ref TimedDespawnEvent args)
    {
        if (!ent.Comp.RewardsEnabled || EntityManager.IsQueuedForDeletion(ent.Owner))
            return;

        AwardPoints(ent.Owner, ent.Comp, ent.Comp.RewardEnd);
        ent.Comp.RewardsEnabled = false;
    }

    private void AwardPoints(EntityUid source, MorbiusEventRewardComponent component, TimeSpan through)
    {
        while (component.NextReward <= through && component.NextReward <= component.RewardEnd)
        {
            var center = _transform.GetMapCoordinates(source);
            var followers = EntityQueryEnumerator<SkeletonProgressionComponent>();
            while (followers.MoveNext(out var uid, out _))
            {
                if (_mobs.IsAlive(uid) && _progression.IsAntagonist(uid) &&
                    center.InRange(_transform.GetMapCoordinates(uid), component.Radius))
                    _progression.AddPoints(uid, component.PointsPerReward);
            }

            component.NextReward += component.RewardInterval;
        }
    }

    private EntityUid? FindCradle(EntityUid? ignored = null)
    {
        var query = EntityManager.AllEntityQueryEnumerator<BoneCradleComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (uid != ignored && component.Running && !TerminatingOrDeleted(uid))
                return uid;
        }

        return null;
    }

    private List<EntityUid> GetSpawnMarkers()
    {
        var markers = new List<EntityUid>();
        var query = EntityManager.AllEntityQueryEnumerator<BoneCradleSpawnMarkerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transform))
        {
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                transform.MapUid is not { } map || TerminatingOrDeleted(map) || EntityManager.IsQueuedForDeletion(map))
            {
                continue;
            }

            markers.Add(uid);
        }

        return markers;
    }

    private LocId GetMarkerLocation(TransformComponent transform, BoneCradleRuleComponent rule)
    {
        if (!TryComp<CultMapBlockerComponent>(transform.ParentUid, out var blocker) &&
            (transform.MapUid is not { } map || !TryComp(map, out blocker)))
            return rule.UnknownLocation;

        foreach (var (sector, location) in rule.SectorLocations)
        {
            if (!string.IsNullOrWhiteSpace(sector) &&
                string.Equals(blocker.Sector, sector, StringComparison.OrdinalIgnoreCase))
                return location;
        }

        return rule.UnknownLocation;
    }
}
