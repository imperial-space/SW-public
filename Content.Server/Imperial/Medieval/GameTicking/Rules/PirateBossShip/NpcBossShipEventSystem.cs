using System;
using System.Globalization;
using System.Numerics;
using Content.Server.GameTicking.Rules;
using Content.Server.Imperial.Medieval.Ships.NpcShip;
using Content.Server.StationEvents.Events;
using Content.Shared.GameTicking.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.GameTicking.Rules;

/// <summary>
/// Game event that spawns a single large cursed pirate ship on open water of a sea map.
/// If player ships are present, it spawns 100 m away from a random one; otherwise it falls back
/// to open water on a random sea map. The ship remains until it sinks or is captured.
/// </summary>
public sealed class NpcBossShipEventSystem : StationEventSystem<NpcBossShipEventComponent>
{
    private const float SpawnOriginRadius = 40f;
    private const float PlayerShipSpawnDistance = 100f;

    [Dependency] private readonly NpcShipSystem _npcShip = default!;
    [Dependency] private readonly MetaDataSystem _metaData = default!;

    protected override void Added(
        EntityUid uid,
        NpcBossShipEventComponent component,
        GameRuleComponent gameRule,
        GameRuleAddedEvent args)
    {
        if (_npcShip.HasActiveNpcShip() || HasOtherPendingBossEvent(uid) || !_npcShip.TryGetRandomSeaMap(out _))
        {
            Log.Info("Pirate boss ship event skipped: no sea map available or a boss ship already exists.");
            ForceEndSelf(uid, gameRule);
            return;
        }

        base.Added(uid, component, gameRule, args);
    }

    protected override void Started(
        EntityUid uid,
        NpcBossShipEventComponent component,
        GameRuleComponent gameRule,
        GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        if (_npcShip.HasActiveNpcShip())
        {
            ForceEndSelf(uid, gameRule);
            return;
        }

        MapId mapId;
        Vector2 spawnPos;
        Angle rotation;

        if (!_npcShip.TryFindSpawnNearPlayerShip(
                out mapId,
                out spawnPos,
                out rotation,
                PlayerShipSpawnDistance))
        {
            if (!_npcShip.TryGetRandomSeaMap(out mapId))
            {
                ForceEndSelf(uid, gameRule);
                return;
            }

            var maxDistance = MathF.Max(SpawnOriginRadius, component.SpawnDistance);
            if (!_npcShip.TryFindOpenWater(
                    mapId,
                    Vector2.Zero,
                    SpawnOriginRadius,
                    maxDistance,
                    out spawnPos,
                    out rotation,
                    NpcShipSystem.BossShipClearance))
            {
                Log.Warning("Pirate boss ship event failed: could not find open water for the ship.");
                ForceEndSelf(uid, gameRule);
                return;
            }
        }

        if (!_npcShip.TrySpawnNpcShip(mapId, spawnPos, rotation, out var ship))
        {
            Log.Warning("Pirate boss ship event failed to spawn the ship.");
            ForceEndSelf(uid, gameRule);
            return;
        }

        var npc = EnsureComp<NpcShipComponent>(ship);
        npc.CrewCount = Math.Max(1, component.CrewCount);
        npc.ArmoredCrewCount = Math.Clamp(component.ArmoredCrewCount, 0, npc.CrewCount);
        npc.AggroRange = component.AggroRange;
        npc.LeashRange = component.LeashRange;
        npc.PreferredDistance = component.PreferredDistance;
        npc.FireRange = component.FireRange;
        npc.FireConeDegrees = component.FireConeDegrees;
        npc.FireCooldown = component.FireCooldown;
        npc.LeadingAccuracy = component.LeadingAccuracy;

        _metaData.SetEntityName(ship, Loc.GetString("medieval-pirate-boss-ship-name"));

        var players = Filter.Empty().AddWhere(GameTicker.UserHasJoinedGame);
        var coordinates = Loc.GetString(
            "medieval-pirate-boss-ship-announcement",
            ("x", spawnPos.X.ToString("0", CultureInfo.InvariantCulture)),
            ("y", spawnPos.Y.ToString("0", CultureInfo.InvariantCulture)));
        ChatSystem.DispatchFilteredAnnouncement(
            players,
            coordinates,
            sender: Loc.GetString("medieval-pirate-boss-ship-announcement-sender"),
            playSound: component.AnnouncementSound != null,
            announcementSound: component.AnnouncementSound,
            colorOverride: Color.FromHex("#c0392b"));

        ForceEndSelf(uid, gameRule);
    }

    private bool HasOtherPendingBossEvent(EntityUid self)
    {
        var query = EntityQueryEnumerator<NpcBossShipEventComponent>();
        while (query.MoveNext(out var rule, out _))
        {
            if (rule != self && !HasComp<EndedGameRuleComponent>(rule))
                return true;
        }

        return false;
    }
}
