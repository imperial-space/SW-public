using System.Linq;
using System.Numerics;
using Content.Server.Administration.Systems;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Ghost;
using Content.Server.Guardian;
using Content.Server.Mind;
using Content.Server.Popups;
using Content.Server.Roles;
using Content.Server.Temperature.Components;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Damage;
using Content.Shared.Explosion;
using Content.Shared.Ghost;
using Content.Shared.IdentityManagement;
using Content.Shared.Imperial.Medieval.IfritGuardian;
using Content.Shared.Imperial.Medieval.Magic;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Content.Shared.Imperial.Medieval.Skills;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Players;
using Content.Shared.Popups;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.IfritGuardian;

/// <summary>
/// Runs periodic possession minigames where a bound MobFireIfritGuardian tries to break free and take over
/// its host's body. The host and the ifrit both dodge flying spikes with their cursors; the first one to
/// lose all lives loses the contest. If the ifrit wins, the host is ghosted and the ifrit takes the body.
/// </summary>
public sealed class IfritGuardianSystem : EntitySystem
{
    private sealed class IfritPossessionSpike
    {
        public Vector2 Position;
        public Vector2 Velocity;
    }

    private enum IfritSpikePattern
    {
        Volley,
        Wave,
        Aimed,
    }

    private sealed class IfritPendingSpike
    {
        public TimeSpan SpawnTime;
        public bool TargetHost;
        public float DifficultyRamp;
    }

    private sealed class IfritPossessionSession
    {
        public EntityUid Guardian;
        public EntityUid Host;
        public bool IsReclaim;
        public NetUserId? HostUser;
        public NetUserId? IfritUser;
        public Vector2 HostPos;
        public Vector2 IfritPos;
        public Vector2 HostTarget;
        public Vector2 IfritTarget;
        public int HostLives;
        public int IfritLives;
        public int HostMaxLives;
        public int IfritMaxLives;
        public int Advantage;
        public int Outcome;
        public TimeSpan StartTime;
        public TimeSpan CountdownEndTime;
        public TimeSpan EndTime;
        public TimeSpan NextSpikeTime;
        public TimeSpan NextStateTime;
        public TimeSpan HostInvulnerableUntil;
        public TimeSpan IfritInvulnerableUntil;
        public TimeSpan OutcomeDisplayUntil;
        public float SpikeSpeedMin;
        public float SpikeSpeedMax;
        public float SpikeIntervalStart;
        public float SpikeIntervalEnd;
        public float CursorMoveSpeed;
        public TimeSpan LastLifeLostTime;
        public float DifficultyRampDelay;
        public float DifficultyRampDuration;
        public float DifficultyMaxSpeedMultiplier;
        public float DifficultyMinIntervalMultiplier;
        public int NextPatternIndex;
        public bool InitialSpikesSpawned;
        public readonly List<IfritPossessionSpike> Spikes = new();
        public readonly List<IfritPendingSpike> PendingSpikes = new();
    }

    private const float OutcomeDisplayTime = 2.5f;
    private const float HitInvulnerabilityTime = 1.25f;
    private const float HitSpikePauseTime = 3f;
    private const float HitGracePingFraction = 0.5f;
    private const float MaxHitGraceMilliseconds = 120f;
    private const int MaxSpikes = 60;
    private const float PossessedMaxMana = 10000f;
    private const float PossessedManaRegen = 100f;
    private const string PossessedDamageModifierSet = "MedievalFireIfritResist";
    private static readonly EntProtoId AshProto = "Ash";
    private static readonly EntProtoId BurnEffectProto = "IfritPossessionBurnEffect";
    private static readonly EntProtoId ReclaimActionProto = "ActionIfritReclaimBody";

    private static readonly EntProtoId[] PossessedFireSpells =
    {
        "MedievalActionFireballSenior",
        "MedievalActionFireWallSenior",
        "MedievalActionCriticalMassSenior",
        "MedievalActionConcentratedDisplacementSenior",
        "MedievalActionDiffusionSenior",
        "MedievalActionBoostSenior",
        "MedievalActionMagicArrowCursorFolloverSenior",
        "MedievalActionMagicArrowPlayerFolloverSenior",
        "MedievalActionMagicArrowKunaiSenior",
        "MedievalActionFireFistsMiddle",
        "MedievalActionFireFetter",
    };

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly GhostSystem _ghosts = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly ManaSystem _mana = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ExplosionSystem _explosion = default!;
    [Dependency] private readonly RejuvenateSystem _rejuvenate = default!;
    [Dependency] private readonly RoleSystem _roles = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    private readonly Dictionary<EntityUid, IfritPossessionSession> _sessions = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<IfritPossessionInputEvent>(OnInput);
        SubscribeLocalEvent<ActionComponent, MedievalBeforeCastSpellEvent>(OnGuardianBeforeSpellCast);
        SubscribeLocalEvent<IfritGuardianComponent, IfritGuardianPossessionActionEvent>(OnPossessionAction);
        SubscribeLocalEvent<IfritGuardianReclaimBodyEvent>(OnReclaimBodyAction);

        SubscribeLocalEvent<IfritPossessedComponent, BeforeDamageChangedEvent>(OnPossessedBeforeDamage);
        SubscribeLocalEvent<IfritPossessedComponent, GetExplosionResistanceEvent>(OnPossessedExplosionResistance);
        SubscribeLocalEvent<IfritPossessedComponent, MobStateChangedEvent>(OnPossessedMobStateChanged);
        SubscribeLocalEvent<IfritPossessionBurnEffectComponent, ComponentStartup>(OnBurnEffectStartup);
    }

    private void OnGuardianBeforeSpellCast(Entity<ActionComponent> ent, ref MedievalBeforeCastSpellEvent args)
    {
        if (args.Cancelled)
            return;

        var performer = args.Performer;
        if (!HasComp<IfritGuardianComponent>(performer))
            return;

        // The guardian may only cast while it is manifested outside of its host.
        if (TryComp<GuardianComponent>(performer, out var guardian) && guardian.GuardianLoose)
            return;

        args.Cancelled = true;

        if (_playerManager.TryGetSessionByEntity(performer, out var session) && session != null)
        {
            _popup.PopupEntity(Loc.GetString("ifrit-guardian-spells-blocked-inside-host"),
                performer, session, PopupType.MediumCaution);
        }
    }

    private void OnPossessionAction(EntityUid uid, IfritGuardianComponent component,
        IfritGuardianPossessionActionEvent args)
    {
        if (args.Handled || _sessions.ContainsKey(uid))
            return;

        var now = _timing.CurTime;
        if (!TryGetParticipants(uid, out var host, out _, out var ifritSession) || ifritSession == null)
            return;

        if (!TryStartMinigame(uid, host, component, now))
            return;

        // The action's own UseDelay is the single source of truth for the 15 minute cooldown.
        args.Handled = true;
    }

    private void OnReclaimBodyAction(IfritGuardianReclaimBodyEvent args)
    {
        if (args.Handled)
            return;

        var performer = args.Performer;
        if (!HasComp<GhostComponent>(performer))
            return;

        if (!_playerManager.TryGetSessionByEntity(performer, out var ghostSession) || ghostSession == null)
            return;

        EntityUid? bodyUid = null;
        IfritPossessedComponent? possessed = null;
        var query = EntityQueryEnumerator<IfritPossessedComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.OriginalHostUser != ghostSession.UserId)
                continue;

            bodyUid = uid;
            possessed = comp;
            break;
        }

        if (bodyUid is not { } body || possessed == null)
            return;

        if (!Exists(body) || Terminating(body) || !_mobState.IsAlive(body) || HasComp<GhostComponent>(body))
            return;

        if (_sessions.ContainsKey(body))
            return;

        _playerManager.TryGetSessionByEntity(body, out var ifritSession);
        if (ifritSession != null && ifritSession.UserId == ghostSession.UserId)
            return;

        var now = _timing.CurTime;
        if (!StartReclaimMinigame(body, performer, ghostSession, ifritSession, now))
            return;

        // The action's own UseDelay is the single source of truth for the 5 minute cooldown.
        args.Handled = true;
    }

    private bool StartReclaimMinigame(EntityUid body, EntityUid ghost, ICommonSession ghostSession,
        ICommonSession? ifritSession, TimeSpan now)
    {
        // Reclaim attempts always favor the ifrit: 3 base lives + 2 bonus against the host's 3.
        const float duration = 60f;
        const float countdown = 3f;
        const float speedMin = 0.35f;
        const float speedMax = 0.7f;
        const float intervalStart = 0.9f;
        const float intervalEnd = 0.45f;
        const float cursorSpeed = 6f;
        const float rampDelay = 6f;
        const float rampDuration = 18f;
        const float maxSpeedMultiplier = 1.9f;
        const float minIntervalMultiplier = 0.5f;
        const int hostLives = 3;
        const int ifritLives = 5;

        var startPositionsDelay = TimeSpan.FromSeconds(countdown);
        var session = new IfritPossessionSession
        {
            Guardian = body,
            Host = ghost,
            IsReclaim = true,
            HostUser = ghostSession.UserId,
            IfritUser = ifritSession?.UserId,
            HostPos = new Vector2(0.22f, 0.5f),
            IfritPos = new Vector2(0.78f, 0.5f),
            HostTarget = new Vector2(0.22f, 0.5f),
            IfritTarget = new Vector2(0.78f, 0.5f),
            HostLives = hostLives,
            IfritLives = ifritLives,
            HostMaxLives = hostLives,
            IfritMaxLives = ifritLives,
            Advantage = IfritPossessionAdvantage.Ifrit,
            Outcome = IfritPossessionOutcome.Ongoing,
            StartTime = now,
            CountdownEndTime = now + startPositionsDelay,
            EndTime = now + startPositionsDelay + TimeSpan.FromSeconds(MathF.Max(5f, duration)),
            NextSpikeTime = now + startPositionsDelay,
            NextStateTime = now,
            SpikeSpeedMin = MathF.Max(0.05f, speedMin),
            SpikeSpeedMax = MathF.Max(MathF.Max(0.05f, speedMin), speedMax),
            SpikeIntervalStart = MathF.Max(0.1f, intervalStart),
            SpikeIntervalEnd = MathF.Max(0.1f, intervalEnd),
            CursorMoveSpeed = MathF.Max(0.1f, cursorSpeed),
            LastLifeLostTime = now + startPositionsDelay,
            DifficultyRampDelay = rampDelay,
            DifficultyRampDuration = rampDuration,
            DifficultyMaxSpeedMultiplier = maxSpeedMultiplier,
            DifficultyMinIntervalMultiplier = minIntervalMultiplier,
            NextPatternIndex = _random.Next(3),
        };

        _sessions[body] = session;

        PopupToUser(session.HostUser, ghost, "ifrit-possession-reclaim-start-host", PopupType.LargeCaution);
        PopupToUser(session.IfritUser, body, "ifrit-possession-reclaim-start-ifrit", PopupType.LargeCaution);
        SendStateToBoth(session);
        return true;
    }

    private void OnInput(IfritPossessionInputEvent args, EntitySessionEventArgs netArgs)
    {
        var userId = netArgs.SenderSession.UserId;
        var position = new Vector2(Math.Clamp(args.X, 0f, 1f), Math.Clamp(args.Y, 0f, 1f));

        foreach (var session in _sessions.Values)
        {
            if (session.Outcome != IfritPossessionOutcome.Ongoing)
                continue;

            if (session.HostUser is { } hostUser && hostUser == userId)
            {
                session.HostTarget = position;
                break;
            }

            if (session.IfritUser is { } ifritUser && ifritUser == userId)
            {
                session.IfritTarget = position;
                break;
            }
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        var burnQuery = EntityQueryEnumerator<IfritPossessionBurnEffectComponent>();
        while (burnQuery.MoveNext(out var burnUid, out var burn))
        {
            if (now < burn.ExplodeAt)
                continue;

            var center = _transform.GetMapCoordinates(burnUid);
            _explosion.QueueExplosion(center, ExplosionSystem.DefaultExplosionPrototypeId, 85f, 10f, 0f, null, 0f, 0, false);
            QueueDel(burnUid);
        }

        var guardianQuery = EntityQueryEnumerator<IfritGuardianComponent>();
        while (guardianQuery.MoveNext(out var guardianUid, out var component))
        {
            if (_sessions.ContainsKey(guardianUid))
                continue;

            if (!TryGetParticipants(guardianUid, out var host, out var hostSession, out var ifritSession))
            {
                component.NextAutoAttemptTime = null;
                continue;
            }

            // With a player on the ifrit, only their manual action starts an attempt.
            // Without one, the host automatically gets an attempt every AutoAttemptInterval.
            if (ifritSession != null || hostSession == null)
            {
                component.NextAutoAttemptTime = null;
                continue;
            }

            if (component.NextAutoAttemptTime is not { } nextAuto)
            {
                component.NextAutoAttemptTime = now +
                                                TimeSpan.FromSeconds(MathF.Max(1f, component.AutoAttemptInterval));
                continue;
            }

            if (now < nextAuto)
                continue;

            if (TryStartMinigame(guardianUid, host, component, now))
                component.NextAutoAttemptTime = null;
            else
                component.NextAutoAttemptTime = now + TimeSpan.FromSeconds(5f);
        }

        var sessions = _sessions.Values.ToList();
        foreach (var session in sessions)
            UpdateSession(session, frameTime, now);
    }

    private bool TryGetParticipants(EntityUid guardian, out EntityUid host, out ICommonSession? hostSession,
        out ICommonSession? ifritSession)
    {
        host = default;
        hostSession = null;
        ifritSession = null;

        if (!TryComp<GuardianComponent>(guardian, out var guardianComponent) ||
            guardianComponent.Host is not { } hostUid ||
            !Exists(hostUid) ||
            Terminating(hostUid) ||
            !_mobState.IsAlive(hostUid) ||
            HasComp<GhostComponent>(hostUid))
        {
            return false;
        }

        if (HasComp<GhostComponent>(guardian))
            return false;

        if (_playerManager.TryGetSessionByEntity(hostUid, out var hostSessionValue))
            hostSession = hostSessionValue;

        if (_playerManager.TryGetSessionByEntity(guardian, out var ifritSessionValue))
            ifritSession = ifritSessionValue;

        // Nobody is controlling either side, so there is no point showing a minigame.
        if (hostSession == null && ifritSession == null)
            return false;

        if (hostSession != null && ifritSession != null && hostSession.UserId == ifritSession.UserId)
            return false;

        host = hostUid;
        return true;
    }

    private bool TryStartMinigame(EntityUid guardian, EntityUid host, IfritGuardianComponent component, TimeSpan now)
    {
        if (!TryGetParticipants(guardian, out _, out var hostSession, out var ifritSession))
            return false;

        var advantage = ComputeAdvantage(host, component);
        var bonusLives = Math.Max(1, component.AdvantageBonusLives);
        var hostLives = Math.Max(1, component.BaseLives) + (advantage == IfritPossessionAdvantage.Host ? bonusLives : 0);
        var ifritLives = Math.Max(1, component.BaseLives) + (advantage == IfritPossessionAdvantage.Ifrit ? bonusLives : 0);

        var duration = MathF.Max(5f, component.MinigameDuration);
        var countdown = MathF.Max(0f, component.CountdownDuration);
        var startPositionsDelay = TimeSpan.FromSeconds(countdown);
        var session = new IfritPossessionSession
        {
            Guardian = guardian,
            Host = host,
            HostUser = hostSession?.UserId,
            IfritUser = ifritSession?.UserId,
            HostPos = new Vector2(0.22f, 0.5f),
            IfritPos = new Vector2(0.78f, 0.5f),
            HostTarget = new Vector2(0.22f, 0.5f),
            IfritTarget = new Vector2(0.78f, 0.5f),
            HostLives = hostLives,
            IfritLives = ifritLives,
            HostMaxLives = hostLives,
            IfritMaxLives = ifritLives,
            Advantage = advantage,
            Outcome = IfritPossessionOutcome.Ongoing,
            StartTime = now,
            CountdownEndTime = now + startPositionsDelay,
            EndTime = now + startPositionsDelay + TimeSpan.FromSeconds(duration),
            NextSpikeTime = now + startPositionsDelay,
            NextStateTime = now,
            SpikeSpeedMin = MathF.Max(0.05f, component.SpikeSpeedMin),
            SpikeSpeedMax = MathF.Max(MathF.Max(0.05f, component.SpikeSpeedMin), component.SpikeSpeedMax),
            SpikeIntervalStart = MathF.Max(0.1f, component.SpikeSpawnIntervalStart),
            SpikeIntervalEnd = MathF.Max(0.1f, component.SpikeSpawnIntervalEnd),
            CursorMoveSpeed = MathF.Max(0.1f, component.CursorMoveSpeed),
            LastLifeLostTime = now + startPositionsDelay,
            DifficultyRampDelay = MathF.Max(0f, component.DifficultyRampDelay),
            DifficultyRampDuration = MathF.Max(0.1f, component.DifficultyRampDuration),
            DifficultyMaxSpeedMultiplier = MathF.Max(1f, component.DifficultyMaxSpeedMultiplier),
            DifficultyMinIntervalMultiplier = Math.Clamp(component.DifficultyMinIntervalMultiplier, 0.1f, 1f),
            NextPatternIndex = _random.Next(3),
        };

        _sessions[guardian] = session;

        PopupToUser(session.HostUser, session.Host, "ifrit-possession-start-host", PopupType.LargeCaution);
        PopupToUser(session.IfritUser, session.Guardian, "ifrit-possession-start-ifrit", PopupType.LargeCaution);
        SendStateToBoth(session);
        return true;
    }

    private int ComputeAdvantage(EntityUid host, IfritGuardianComponent component)
    {
        var intelligence = 10;
        if (TryComp<SkillsComponent>(host, out var skills))
            intelligence = skills.Levels.GetValueOrDefault(SharedSkillsSystem.IntelligenceId, 10);

        var damage = 0f;
        if (TryComp<DamageableComponent>(host, out var damageable))
            damage = damageable.TotalDamage.Float();

        var hostAdvantage = intelligence >= component.HighIntelligenceThreshold &&
                            damage <= component.UnwoundedMaxDamage;
        if (hostAdvantage)
            return IfritPossessionAdvantage.Host;

        var ifritAdvantage = intelligence <= component.LowIntelligenceThreshold ||
                             damage >= component.WoundedDamageThreshold;
        return ifritAdvantage ? IfritPossessionAdvantage.Ifrit : IfritPossessionAdvantage.None;
    }

    private void UpdateSession(IfritPossessionSession session, float frameTime, TimeSpan now)
    {
        if (session.Outcome != IfritPossessionOutcome.Ongoing)
        {
            if (now < session.OutcomeDisplayUntil)
                return;

            SendInactive(session);
            _sessions.Remove(session.Guardian);
            return;
        }

        if (!IsParticipantValid(session))
        {
            FinishSession(session, IfritPossessionOutcome.Cancelled, now);
            return;
        }

        var dt = MathF.Min(MathF.Max(0f, frameTime), 0.1f);
        var difficultyRamp = GetDifficultyRamp(session, now);

        var prevHostPos = session.HostPos;
        var prevIfritPos = session.IfritPos;

        // Cursor movement toward the mouse target and pushing between players.
        var moveDelta = session.CursorMoveSpeed * dt;
        session.HostPos = MoveToward(session.HostPos, session.HostTarget, moveDelta);
        session.IfritPos = MoveToward(session.IfritPos, session.IfritTarget, moveDelta);
        ResolveCursorPush(session);

        var hostPos = session.HostPos;
        var ifritPos = session.IfritPos;

        if (now >= session.CountdownEndTime)
        {
            if (!session.InitialSpikesSpawned)
            {
                session.InitialSpikesSpawned = true;
                for (var i = 0; i < 3; i++)
                    SpawnSpike(session, 0f);

                SendSoundCueToBoth(session, IfritPossessionSoundCue.SpikeSpawn);
                session.NextSpikeTime = now + TimeSpan.FromSeconds(1.2f);
            }
            else if (now >= session.NextSpikeTime && now < session.EndTime)
            {
                TriggerSpikePattern(session, difficultyRamp, now);
                SendSoundCueToBoth(session, IfritPossessionSoundCue.SpikeSpawn);

                var total = MathF.Max(0.1f, (float)(session.EndTime - session.CountdownEndTime).TotalSeconds);
                var elapsed = (float)(now - session.CountdownEndTime).TotalSeconds;
                var progress = Math.Clamp(elapsed / total, 0f, 1f);
                var interval = Lerp(session.SpikeIntervalStart, session.SpikeIntervalEnd, progress);
                interval *= Lerp(1f, session.DifficultyMinIntervalMultiplier, difficultyRamp) * 2.2f;
                session.NextSpikeTime = now + TimeSpan.FromSeconds(MathF.Max(0.1f, interval));
            }
        }

        for (var i = session.PendingSpikes.Count - 1; i >= 0; i--)
        {
            var pending = session.PendingSpikes[i];
            if (now < pending.SpawnTime)
                continue;

            session.PendingSpikes.RemoveAt(i);
            if (now < session.EndTime && session.Spikes.Count < MaxSpikes)
                SpawnAimedSpike(session, pending.TargetHost, pending.DifficultyRamp);
        }

        var collisionRadius = IfritPossessionMinigame.PlayerRadius + IfritPossessionMinigame.SpikeRadius;
        var hitHost = false;
        var hitIfrit = false;
        var hostCanTakeHit = session.HostLives > 0 && now >= session.HostInvulnerableUntil;
        var ifritCanTakeHit = session.IfritLives > 0 && now >= session.IfritInvulnerableUntil;

        // Give each player a small latency allowance for dodges they already made on their own client.
        var hostGrace = GetHitGraceSeconds(session.HostUser);
        var ifritGrace = GetHitGraceSeconds(session.IfritUser);
        var hostHitPos = hostGrace > 0f
            ? MoveToward(hostPos, session.HostTarget, session.CursorMoveSpeed * hostGrace)
            : hostPos;
        var ifritHitPos = ifritGrace > 0f
            ? MoveToward(ifritPos, session.IfritTarget, session.CursorMoveSpeed * ifritGrace)
            : ifritPos;

        for (var i = session.Spikes.Count - 1; i >= 0; i--)
        {
            var spike = session.Spikes[i];
            var from = spike.Position;
            spike.Position += spike.Velocity * dt;
            var to = spike.Position;

            if (to.X < -0.2f || to.X > 1.2f || to.Y < -0.2f || to.Y > 1.2f)
            {
                session.Spikes.RemoveAt(i);
                continue;
            }

            var hostTouching = !hitHost && session.HostLives > 0 &&
                               SweptCircleOverlap(from, to, prevHostPos, hostHitPos, collisionRadius);
            var ifritTouching = !hitIfrit && session.IfritLives > 0 &&
                                SweptCircleOverlap(from, to, prevIfritPos, ifritHitPos, collisionRadius);

            if (hostTouching && hostCanTakeHit)
            {
                hitHost = true;
                session.Spikes.RemoveAt(i);
                continue;
            }

            if (ifritTouching && ifritCanTakeHit)
            {
                hitIfrit = true;
                session.Spikes.RemoveAt(i);
                continue;
            }

            // Invulnerable players still consume spikes on contact so they never visibly pass through.
            if (hostTouching || ifritTouching)
                session.Spikes.RemoveAt(i);
        }

        if (hitHost)
        {
            session.HostLives--;
            session.HostInvulnerableUntil = now + TimeSpan.FromSeconds(HitInvulnerabilityTime);
            session.LastLifeLostTime = now;
            session.NextStateTime = now;

            if (session.HostLives <= 0)
            {
                FinishSession(session, IfritPossessionOutcome.IfritWon, now);
                return;
            }
        }

        if (hitIfrit)
        {
            session.IfritLives--;
            session.IfritInvulnerableUntil = now + TimeSpan.FromSeconds(HitInvulnerabilityTime);
            session.LastLifeLostTime = now;
            session.NextStateTime = now;

            if (session.IfritLives <= 0)
            {
                FinishSession(session, IfritPossessionOutcome.HostWon, now);
                return;
            }
        }

        if (hitHost || hitIfrit)
        {
            // A successful hit clears the arena and gives both sides a short breather before the next pattern.
            session.Spikes.Clear();
            session.PendingSpikes.Clear();
            session.NextSpikeTime = now + TimeSpan.FromSeconds(HitSpikePauseTime);
        }

        if (now >= session.EndTime)
        {
            FinishSession(session, IfritPossessionOutcome.HostWon, now);
            return;
        }

        SendStateToBoth(session);
        session.NextStateTime = now;
    }

    private bool IsParticipantValid(IfritPossessionSession session)
    {
        if (!Exists(session.Host) || Terminating(session.Host) ||
            !Exists(session.Guardian) || Terminating(session.Guardian))
        {
            return false;
        }

        if (session.IsReclaim)
        {
            if (!HasComp<GhostComponent>(session.Host) ||
                !_mobState.IsAlive(session.Guardian) ||
                HasComp<GhostComponent>(session.Guardian))
            {
                return false;
            }

            if (session.HostUser is { } reclaimHostUser)
            {
                if (!_playerManager.TryGetSessionByEntity(session.Host, out var reclaimHostSession) ||
                    reclaimHostSession == null ||
                    reclaimHostSession.UserId != reclaimHostUser)
                {
                    return false;
                }
            }

            if (session.IfritUser is { } reclaimIfritUser)
            {
                if (!_playerManager.TryGetSessionByEntity(session.Guardian, out var reclaimIfritSession) ||
                    reclaimIfritSession == null ||
                    reclaimIfritSession.UserId != reclaimIfritUser)
                {
                    return false;
                }
            }

            return true;
        }

        if (!_mobState.IsAlive(session.Host) ||
            HasComp<GhostComponent>(session.Host) ||
            HasComp<GhostComponent>(session.Guardian))
        {
            return false;
        }

        if (session.HostUser is { } hostUser)
        {
            if (!_playerManager.TryGetSessionByEntity(session.Host, out var hostSession) ||
                hostSession == null ||
                hostSession.UserId != hostUser)
            {
                return false;
            }
        }

        if (session.IfritUser is { } ifritUser)
        {
            if (!_playerManager.TryGetSessionByEntity(session.Guardian, out var ifritSession) ||
                ifritSession == null ||
                ifritSession.UserId != ifritUser)
            {
                return false;
            }
        }

        return true;
    }

    private void TriggerSpikePattern(IfritPossessionSession session, float difficultyRamp, TimeSpan now)
    {
        var pattern = (IfritSpikePattern)(session.NextPatternIndex++ % 3);
        switch (pattern)
        {
            case IfritSpikePattern.Volley:
                SpawnVolley(session, difficultyRamp);
                break;
            case IfritSpikePattern.Wave:
                SpawnWave(session, difficultyRamp);
                break;
            case IfritSpikePattern.Aimed:
                QueueAimedSequence(session, difficultyRamp, now);
                break;
        }
    }

    private void SpawnVolley(IfritPossessionSession session, float difficultyRamp)
    {
        var count = 4 + (int)MathF.Round(difficultyRamp * 2f);
        var side = _random.Next(4);

        for (var i = 0; i < count && session.Spikes.Count < MaxSpikes; i++)
        {
            var along = Math.Clamp((i + _random.NextFloat(0.25f, 0.75f)) / count, 0.05f, 0.95f);
            var spawn = PointOnArenaSide(side, along);

            var target = new Vector2(_random.NextFloat(0.15f, 0.85f), _random.NextFloat(0.15f, 0.85f));
            if (_random.NextFloat() < 0.5f)
            {
                var playerPos = _random.Next(2) == 0 ? session.HostPos : session.IfritPos;
                target = playerPos + new Vector2(
                    _random.NextFloat(-0.22f, 0.22f),
                    _random.NextFloat(-0.22f, 0.22f));
            }

            target = Vector2.Clamp(target, new Vector2(0.05f, 0.05f), new Vector2(0.95f, 0.95f));
            AddSpikeTowards(session, spawn, target, difficultyRamp);
        }
    }

    private void SpawnWave(IfritPossessionSession session, float difficultyRamp)
    {
        var count = 4 + (difficultyRamp >= 0.5f ? 1 : 0);
        var side = _random.Next(4);
        var gapIndex = _random.Next(count);
        var direction = side switch
        {
            0 => new Vector2(0f, 1f),
            1 => new Vector2(-1f, 0f),
            2 => new Vector2(0f, -1f),
            _ => new Vector2(1f, 0f),
        };
        var baseSpeed = MathF.Max(session.SpikeSpeedMin, session.SpikeSpeedMax * 0.8f);
        var speed = baseSpeed * Lerp(1f, session.DifficultyMaxSpeedMultiplier, difficultyRamp);

        for (var i = 0; i < count && session.Spikes.Count < MaxSpikes; i++)
        {
            if (i == gapIndex)
                continue;

            var along = Math.Clamp((i + 0.5f) / count + _random.NextFloat(-0.015f, 0.015f), 0.05f, 0.95f);
            var spawn = PointOnArenaSide(side, along);
            session.Spikes.Add(new IfritPossessionSpike
            {
                Position = spawn,
                Velocity = direction * speed,
            });
        }
    }

    private void QueueAimedSequence(IfritPossessionSession session, float difficultyRamp, TimeSpan now)
    {
        var count = 3 + (int)MathF.Round(difficultyRamp * 2f);
        var spacing = Lerp(0.34f, 0.22f, difficultyRamp);
        var startWithHost = _random.Next(2) == 0;

        for (var i = 0; i < count; i++)
        {
            session.PendingSpikes.Add(new IfritPendingSpike
            {
                SpawnTime = now + TimeSpan.FromSeconds(i * spacing),
                TargetHost = (i % 2 == 0) == startWithHost,
                DifficultyRamp = difficultyRamp,
            });
        }
    }

    private void SpawnAimedSpike(IfritPossessionSession session, bool targetHost, float difficultyRamp)
    {
        if (session.Spikes.Count >= MaxSpikes)
            return;

        var side = _random.Next(4);
        var spawn = PointOnArenaSide(side, _random.NextFloat(0.05f, 0.95f));
        var playerPos = targetHost ? session.HostPos : session.IfritPos;
        var target = playerPos + new Vector2(
            _random.NextFloat(-0.035f, 0.035f),
            _random.NextFloat(-0.035f, 0.035f));
        target = Vector2.Clamp(target, new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.98f));
        AddSpikeTowards(session, spawn, target, difficultyRamp);
    }

    private void SpawnSpike(IfritPossessionSession session, float difficultyRamp)
    {
        var side = _random.Next(4);
        var spawn = PointOnArenaSide(side, _random.NextFloat(5f, 95f) / 100f);

        var target = new Vector2(_random.NextFloat(0.1f, 0.9f), _random.NextFloat(0.1f, 0.9f));

        if (_random.NextFloat() < 0.55f)
        {
            var playerPos = _random.Next(2) == 0 ? session.HostPos : session.IfritPos;
            target = playerPos + new Vector2(
                _random.NextFloat(-0.12f, 0.12f),
                _random.NextFloat(-0.12f, 0.12f));
            target = Vector2.Clamp(target, new Vector2(0.05f, 0.05f), new Vector2(0.95f, 0.95f));
        }

        AddSpikeTowards(session, spawn, target, difficultyRamp);
    }

    private static Vector2 PointOnArenaSide(int side, float along)
    {
        return side switch
        {
            0 => new Vector2(along, -0.05f),
            1 => new Vector2(1.05f, along),
            2 => new Vector2(along, 1.05f),
            _ => new Vector2(-0.05f, along),
        };
    }

    private void AddSpikeTowards(IfritPossessionSession session, Vector2 spawn, Vector2 target, float difficultyRamp)
    {
        var direction = target - spawn;
        if (direction.LengthSquared() < 0.000001f)
            direction = new Vector2(1f, 0f);

        direction = Vector2.Normalize(direction);
        var speed = _random.NextFloat(session.SpikeSpeedMin, session.SpikeSpeedMax);
        speed *= Lerp(1f, session.DifficultyMaxSpeedMultiplier, difficultyRamp);

        session.Spikes.Add(new IfritPossessionSpike
        {
            Position = spawn,
            Velocity = direction * speed,
        });
    }

    private void FinishSession(IfritPossessionSession session, int outcome, TimeSpan now)
    {
        if (session.Outcome != IfritPossessionOutcome.Ongoing)
            return;

        session.Outcome = outcome;
        session.Spikes.Clear();
        session.OutcomeDisplayUntil = now + TimeSpan.FromSeconds(OutcomeDisplayTime);
        SendStateToBoth(session);

        switch (outcome)
        {
            case IfritPossessionOutcome.IfritWon:
                if (session.IsReclaim)
                {
                    PopupToUser(session.HostUser, session.Host, "ifrit-possession-reclaim-ifrit-won-host",
                        PopupType.LargeCaution);
                    PopupToUser(session.IfritUser, session.Guardian, "ifrit-possession-reclaim-ifrit-won-ifrit",
                        PopupType.Medium);
                }
                else
                {
                    TakeOverHost(session);
                }
                break;

            case IfritPossessionOutcome.HostWon:
                if (session.IsReclaim)
                {
                    RestoreHostBody(session);
                }
                else
                {
                    PopupToUser(session.HostUser, session.Host, "ifrit-possession-host-won-host", PopupType.Medium);
                    PopupToUser(session.IfritUser, session.Guardian, "ifrit-possession-ifrit-retreat", PopupType.Medium);
                }
                break;

            case IfritPossessionOutcome.Cancelled when session.IsReclaim:
                PopupToUser(session.HostUser, session.Host, "ifrit-possession-reclaim-cancelled", PopupType.Medium);
                PopupToUser(session.IfritUser, session.Guardian, "ifrit-possession-reclaim-cancelled", PopupType.Medium);
                break;
        }
    }

    private void TakeOverHost(IfritPossessionSession session)
    {
        if (!Exists(session.Host) || Terminating(session.Host) ||
            !Exists(session.Guardian) || Terminating(session.Guardian))
        {
            return;
        }

        var hostUid = session.Host;
        var guardianUid = session.Guardian;

        ICommonSession? hostSession = null;
        if (session.HostUser is { } hostUser)
            _playerManager.TryGetSessionById(hostUser, out hostSession);

        ICommonSession? ifritSession = null;
        if (session.IfritUser is { } ifritUser)
            _playerManager.TryGetSessionById(ifritUser, out ifritSession);

        // Find the host's mind either through its player session or directly on the body.
        EntityUid? hostMindUid = null;
        MindComponent? hostMind = null;
        if (session.HostUser is { } hostUserId)
        {
            if (_mind.TryGetMind(hostUserId, out var mindId, out var mind))
            {
                hostMindUid = mindId;
                hostMind = mind;
            }
        }
        else if (_mind.TryGetMind(hostUid, out var bodyMindId, out var bodyMind))
        {
            hostMindUid = bodyMindId;
            hostMind = bodyMind;
        }

        // Find the ifrit's mind if it has a player; otherwise the body is simply left for the ifrit.
        EntityUid? ifritMindUid = null;
        MindComponent? ifritMind = null;
        if (session.IfritUser is { } ifritUserId)
        {
            if (!_mind.TryGetMind(ifritUserId, out var mindId, out var mind))
            {
                if (_mind.TryGetMind(guardianUid, out var guardianMindId, out var guardianMind))
                {
                    ifritMindUid = guardianMindId;
                    ifritMind = guardianMind;
                }
            }
            else
            {
                ifritMindUid = mindId;
                ifritMind = mind;
            }
        }
        else if (_mind.TryGetMind(guardianUid, out var guardianMindId, out var guardianMind))
        {
            ifritMindUid = guardianMindId;
            ifritMind = guardianMind;
        }

        DetachGuardianLink(hostUid, guardianUid);

        if (hostMindUid is { } hostMindEntity && hostMind != null)
        {
            var ghosted = _ghosts.OnGhostAttempt(hostMindEntity, false, forced: true, mind: hostMind);
            if (!ghosted)
                _ghosts.SpawnGhost((hostMindEntity, hostMind), hostUid, canReturn: false);
        }

        if (ifritMindUid is { } ifritMindEntity && ifritMind != null)
        {
            _mind.TransferTo(ifritMindEntity, hostUid, mind: ifritMind);
            MakeIfritAntagonist(ifritMindEntity, ifritMind);
        }

        // Seizing the body fully restores it: wounds, blood loss, stamina and status effects are cleared.
        _rejuvenate.PerformRejuvenate(hostUid);

        var originalHostUser = session.HostUser ?? hostMind?.UserId;
        ApplyPossession(hostUid, originalHostUser);
        QueueDel(guardianUid);

        var takeoverSound = new SoundPathSpecifier("/Audio/Imperial/Medieval/Effects/boss-stage-2.ogg");
        PlaySoundToUser(session.HostUser, takeoverSound);
        PlaySoundToUser(session.IfritUser, takeoverSound);

        if (hostSession != null)
        {
            var hostAnchor = hostSession.AttachedEntity ?? hostUid;
            if (Exists(hostAnchor) && !Terminating(hostAnchor))
            {
                _popup.PopupEntity(Loc.GetString("ifrit-possession-host-lost-ghost"), hostAnchor, hostSession,
                    PopupType.LargeCaution);
            }

            // Grant the reclaim action to the actual ghost entity. The session can briefly still point at
            // the stolen body, so prefer the ghost owned by the host's mind.
            EntityUid? ghostAnchor = null;
            if (hostMind?.OwnedEntity is { } ownedGhost &&
                Exists(ownedGhost) &&
                !Terminating(ownedGhost) &&
                HasComp<GhostComponent>(ownedGhost))
            {
                ghostAnchor = ownedGhost;
            }
            else if (hostAnchor is { } attachedGhost &&
                     Exists(attachedGhost) &&
                     !Terminating(attachedGhost) &&
                     HasComp<GhostComponent>(attachedGhost))
            {
                ghostAnchor = attachedGhost;
            }

            if (ghostAnchor is { } ghost && !HasActionPrototype(ghost, ReclaimActionProto))
            {
                EntityUid? reclaimAction = null;
                if (_actions.AddAction(ghost, ref reclaimAction, out var reclaimActionComp, ReclaimActionProto) &&
                    reclaimAction is { } reclaimActionUid)
                {
                    // Show the ejected host's current appearance as the reclaim action icon.
                    _actions.SetEntityIcon((reclaimActionUid, reclaimActionComp), hostUid);
                }
            }
        }

        if (ifritSession != null && Exists(hostUid) && !Terminating(hostUid))
            _popup.PopupEntity(Loc.GetString("ifrit-possession-ifrit-took-body"), hostUid, ifritSession,
                PopupType.Large);
    }

    private bool HasActionPrototype(EntityUid performer, EntProtoId actionPrototype)
    {
        if (!TryComp<ActionsComponent>(performer, out var actions))
            return false;

        foreach (var action in actions.Actions)
        {
            if (MetaData(action).EntityPrototype is { } prototype &&
                prototype.ID == actionPrototype.Id)
            {
                return true;
            }
        }

        return false;
    }

    private void MakeIfritAntagonist(EntityUid mindId, MindComponent mind)
    {
        _roles.MindAddRole(mindId, "MindRoleIfrit", mind: mind);
        _mind.TryAddObjective(mindId, mind, "IfritDestroySpellwardObjective");
    }

    private void RestoreHostBody(IfritPossessionSession session)
    {
        var body = session.Guardian;
        var ghost = session.Host;
        if (!Exists(body) || Terminating(body))
            return;

        EntityUid? hostMindUid = null;
        MindComponent? hostMind = null;
        if (session.HostUser is { } hostUser)
        {
            if (_mind.TryGetMind(hostUser, out var mindId, out var mind))
            {
                hostMindUid = mindId;
                hostMind = mind;
            }
        }
        else if (_mind.TryGetMind(ghost, out var ghostMindId, out var ghostMind))
        {
            hostMindUid = ghostMindId;
            hostMind = ghostMind;
        }

        EntityUid? ifritMindUid = null;
        MindComponent? ifritMind = null;
        if (session.IfritUser is { } ifritUser)
        {
            if (_mind.TryGetMind(ifritUser, out var mindId, out var mind))
            {
                ifritMindUid = mindId;
                ifritMind = mind;
            }
        }
        else if (_mind.TryGetMind(body, out var bodyMindId, out var bodyMind))
        {
            ifritMindUid = bodyMindId;
            ifritMind = bodyMind;
        }

        if (ifritMindUid is { } ifritMindEntity && ifritMind != null)
        {
            var ghosted = _ghosts.OnGhostAttempt(ifritMindEntity, false, forced: true, mind: ifritMind);
            if (!ghosted)
                _ghosts.SpawnGhost((ifritMindEntity, ifritMind), body, canReturn: false);
        }

        RevertPossession(body);

        if (hostMindUid is { } hostMindEntity && hostMind != null)
            _mind.TransferTo(hostMindEntity, body, mind: hostMind);

        PopupToUser(session.HostUser, body, "ifrit-possession-reclaim-host-won-host", PopupType.Large);
        PopupToUser(session.IfritUser, body, "ifrit-possession-reclaim-host-won-ifrit", PopupType.LargeCaution);
    }

    private void RevertPossession(EntityUid body)
    {
        if (!TryComp<IfritPossessedComponent>(body, out var possessed))
            return;

        foreach (var action in possessed.GrantedSpellActions)
        {
            if (!Exists(action) || Terminating(action))
                continue;

            _actions.RemoveAction(body, action);
            if (Exists(action) && !Terminating(action))
                QueueDel(action);
        }
        possessed.GrantedSpellActions.Clear();

        if (TryComp<DamageableComponent>(body, out var damageable))
            _damageable.SetDamageModifierSetId(body, possessed.OriginalDamageModifierSetId, damageable);

        if (TryComp<TemperatureComponent>(body, out var temperature) && possessed.HadOriginalTemperature)
            temperature.HeatDamageThreshold = possessed.OriginalHeatDamageThreshold;

        if (possessed.HadOriginalMana)
        {
            if (TryComp<ManaComponent>(body, out var mana))
            {
                mana.MaxMana = possessed.OriginalMaxMana;
                mana.Regen = possessed.OriginalManaRegen;
                mana.ModifiersApplied = true;
                _mana.TryChangeMana(body, possessed.OriginalMana, mana);
                Dirty(body, mana);
            }
        }
        else
        {
            RemComp<ManaComponent>(body);
        }

        RemComp<IfritPossessedComponent>(body);
    }

    private void OnPossessedBeforeDamage(EntityUid uid, IfritPossessedComponent component, ref BeforeDamageChangedEvent args)
    {
        var heatTypes = new List<string>();
        foreach (var type in args.Damage.DamageDict.Keys)
        {
            if (type == "Heat")
                heatTypes.Add(type);
        }

        foreach (var type in heatTypes)
            args.Damage.DamageDict[type] = 0;
    }

    private void OnPossessedExplosionResistance(EntityUid uid, IfritPossessedComponent component,
        ref GetExplosionResistanceEvent args)
    {
        args.DamageCoefficient = 0f;
    }

    private void OnBurnEffectStartup(EntityUid uid, IfritPossessionBurnEffectComponent component, ComponentStartup args)
    {
        component.ExplodeAt = _timing.CurTime + TimeSpan.FromSeconds(MathF.Max(0.1f, component.ExplosionDelay));
    }

    private void OnPossessedMobStateChanged(EntityUid uid, IfritPossessedComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        var coordinates = Transform(uid).Coordinates;

        foreach (var item in _inventory.GetHandOrInventoryEntities(uid))
            _transform.DropNextTo(item, uid);

        for (var i = 0; i < 3; i++)
        {
            var offset = new Vector2(_random.NextFloat(-0.35f, 0.35f), _random.NextFloat(-0.35f, 0.35f));
            Spawn(AshProto, coordinates.Offset(offset));
        }

        Spawn(BurnEffectProto, coordinates);

        var bodyIdentity = Identity.Entity(uid, EntityManager);
        _popup.PopupCoordinates(Loc.GetString("bodyburn-text-others", ("name", bodyIdentity)),
            coordinates, PopupType.LargeCaution);

        QueueDel(uid);
    }

    private void ApplyPossession(EntityUid hostUid, NetUserId? originalHostUser)
    {
        var possessed = EnsureComp<IfritPossessedComponent>(hostUid);
        possessed.Radius = 1.35f;
        possessed.Count = 20;
        possessed.Speed = 1f;
        possessed.Size = 1f;
        possessed.OriginalHostUser = originalHostUser;
        possessed.GrantedSpellActions.Clear();
        Dirty(hostUid, possessed);

        EnsureComp<MedievalSpellCasterComponent>(hostUid);

        var existingSpells = new HashSet<string>();
        if (TryComp<ActionsComponent>(hostUid, out var actionsComponent))
        {
            foreach (var action in actionsComponent.Actions)
            {
                if (MetaData(action).EntityPrototype is { } actionProto)
                    existingSpells.Add(actionProto.ID);
            }
        }

        foreach (var spellId in PossessedFireSpells)
        {
            if (existingSpells.Contains(spellId.Id))
                continue;

            var grantedAction = _actions.AddAction(hostUid, spellId);
            if (grantedAction is { } actionUid)
                possessed.GrantedSpellActions.Add(actionUid);
        }

        if (TryComp<DamageableComponent>(hostUid, out var damageable))
        {
            var originalSet = damageable.DamageModifierSetId;
            possessed.OriginalDamageModifierSetId = originalSet?.Id;
            _damageable.SetDamageModifierSetId(hostUid, PossessedDamageModifierSet, damageable);
        }

        var hadTemperature = TryComp<TemperatureComponent>(hostUid, out var originalTemperature);
        possessed.HadOriginalTemperature = hadTemperature;
        var temperature = EnsureComp<TemperatureComponent>(hostUid);
        possessed.OriginalHeatDamageThreshold = hadTemperature
            ? originalTemperature!.HeatDamageThreshold
            : temperature.HeatDamageThreshold;
        temperature.HeatDamageThreshold = 10000f;

        var hadMana = TryComp<ManaComponent>(hostUid, out var originalMana);
        possessed.HadOriginalMana = hadMana;
        if (hadMana && originalMana != null)
        {
            possessed.OriginalMaxMana = originalMana.MaxMana;
            possessed.OriginalMana = originalMana.Mana;
            possessed.OriginalManaRegen = originalMana.Regen;
        }

        var mana = EnsureComp<ManaComponent>(hostUid);
        mana.MaxMana = PossessedMaxMana;
        mana.Regen = MathF.Max(mana.Regen, PossessedManaRegen);
        mana.ModifiersApplied = true;
        _mana.TryChangeMana(hostUid, mana.MaxMana, mana);
        Dirty(hostUid, mana);
    }

    private void DetachGuardianLink(EntityUid host, EntityUid guardian)
    {
        if (TryComp<GuardianHostComponent>(host, out var hostComponent))
        {
            var actionEntity = hostComponent.ActionEntity;
            hostComponent.ActionEntity = null;
            hostComponent.HostedGuardian = null;

            if (actionEntity is { } action && Exists(action) && !Terminating(action))
            {
                _actions.RemoveAction(host, action);
                if (Exists(action) && !Terminating(action))
                    QueueDel(action);
            }

            RemComp<GuardianHostComponent>(host);
        }

        if (TryComp<GuardianComponent>(guardian, out var guardianComponent))
        {
            guardianComponent.Host = null;
            guardianComponent.GuardianLoose = false;
        }
    }

    private void SendStateToBoth(IfritPossessionSession session)
    {
        SendStateToUser(session, session.HostUser, true);
        SendStateToUser(session, session.IfritUser, false);
    }

    private void SendStateToUser(IfritPossessionSession session, NetUserId? userId, bool localIsHost)
    {
        if (userId is not { } user ||
            !_playerManager.TryGetSessionById(user, out var playerSession) ||
            playerSession == null)
        {
            return;
        }

        var spikes = new float[session.Spikes.Count * 4];
        for (var i = 0; i < session.Spikes.Count; i++)
        {
            var spike = session.Spikes[i];
            var offset = i * 4;
            spikes[offset] = spike.Position.X;
            spikes[offset + 1] = spike.Position.Y;
            spikes[offset + 2] = spike.Velocity.X;
            spikes[offset + 3] = spike.Velocity.Y;
        }

        var localPos = localIsHost ? session.HostPos : session.IfritPos;
        var opponentPos = localIsHost ? session.IfritPos : session.HostPos;

        var ev = new IfritPossessionStateEvent
        {
            Active = true,
            LocalIsHost = localIsHost,
            LocalX = localPos.X,
            LocalY = localPos.Y,
            OpponentX = opponentPos.X,
            OpponentY = opponentPos.Y,
            LocalLives = localIsHost ? session.HostLives : session.IfritLives,
            OpponentLives = localIsHost ? session.IfritLives : session.HostLives,
            LocalMaxLives = localIsHost ? session.HostMaxLives : session.IfritMaxLives,
            OpponentMaxLives = localIsHost ? session.IfritMaxLives : session.HostMaxLives,
            Spikes = spikes,
            TimeLeft = MathF.Max(0f, (float)(session.EndTime - _timing.CurTime).TotalSeconds),
            Countdown = MathF.Max(0f, (float)(session.CountdownEndTime - _timing.CurTime).TotalSeconds),
            Difficulty = GetDifficultyRamp(session, _timing.CurTime),
            CursorMoveSpeed = session.CursorMoveSpeed,
            Outcome = session.Outcome,
            Advantage = session.Advantage,
        };

        RaiseNetworkEvent(ev, playerSession);
    }

    private float GetHitGraceSeconds(NetUserId? userId)
    {
        if (userId is not { } user ||
            !_playerManager.TryGetSessionById(user, out var playerSession) ||
            playerSession == null)
        {
            return 0f;
        }

        var pingMs = Math.Max(0, (int)playerSession.Ping);
        var graceMs = Math.Min(pingMs * HitGracePingFraction, MaxHitGraceMilliseconds);
        return graceMs / 1000f;
    }

    private void SendInactive(IfritPossessionSession session)
    {
        var ev = new IfritPossessionStateEvent { Active = false };
        SendInactiveToUser(session.HostUser, ev);
        SendInactiveToUser(session.IfritUser, ev);
    }

    private void SendSoundCueToBoth(IfritPossessionSession session, byte cue)
    {
        var ev = new IfritPossessionSoundEvent { Cue = cue };
        SendSoundCueToUser(session.HostUser, ev);
        SendSoundCueToUser(session.IfritUser, ev);
    }

    private void SendSoundCueToUser(NetUserId? userId, IfritPossessionSoundEvent ev)
    {
        if (userId is not { } user)
            return;

        if (_playerManager.TryGetSessionById(user, out var playerSession) && playerSession != null)
            RaiseNetworkEvent(ev, playerSession);
    }

    private void SendInactiveToUser(NetUserId? userId, IfritPossessionStateEvent ev)
    {
        if (userId is not { } user)
            return;

        if (_playerManager.TryGetSessionById(user, out var playerSession) && playerSession != null)
            RaiseNetworkEvent(ev, playerSession);
    }

    private void PlaySoundToUser(NetUserId? userId, SoundSpecifier sound)
    {
        if (userId is not { } user ||
            !_playerManager.TryGetSessionById(user, out var playerSession) ||
            playerSession == null)
        {
            return;
        }

        _audio.PlayGlobal(sound, playerSession);
    }

    private void PopupToUser(NetUserId? userId, EntityUid fallbackAnchor, string locKey, PopupType type)
    {
        if (userId is not { } user ||
            !_playerManager.TryGetSessionById(user, out var playerSession) ||
            playerSession == null)
        {
            return;
        }

        var anchor = playerSession.AttachedEntity ?? fallbackAnchor;
        if (!Exists(anchor) || Terminating(anchor))
            return;

        _popup.PopupEntity(Loc.GetString(locKey), anchor, playerSession, type);
    }

    private static float GetDifficultyRamp(IfritPossessionSession session, TimeSpan now)
    {
        var sinceLastHit = (float)(now - session.LastLifeLostTime).TotalSeconds;
        var rampTime = sinceLastHit - session.DifficultyRampDelay;
        if (rampTime <= 0f)
            return 0f;

        return Math.Clamp(rampTime / MathF.Max(0.1f, session.DifficultyRampDuration), 0f, 1f);
    }

    /// <summary>
    /// Checks whether two circles moving linearly over the same time step ever overlap.
    /// </summary>
    private static bool SweptCircleOverlap(Vector2 fromA, Vector2 toA, Vector2 fromB, Vector2 toB, float radius)
    {
        var relativeStart = fromA - fromB;
        var relativeDelta = (toA - toB) - relativeStart;
        var lengthSquared = relativeDelta.LengthSquared();
        var t = lengthSquared > 0.0000001f
            ? Math.Clamp(-Vector2.Dot(relativeStart, relativeDelta) / lengthSquared, 0f, 1f)
            : 0f;
        var closest = relativeStart + relativeDelta * t;
        return closest.LengthSquared() <= radius * radius;
    }

    private static Vector2 MoveToward(Vector2 current, Vector2 target, float maxDelta)
    {
        var delta = target - current;
        var distance = delta.Length();
        if (distance <= maxDelta || distance <= 0.000001f)
            return Vector2.Clamp(target, Vector2.Zero, Vector2.One);

        return Vector2.Clamp(current + delta / distance * maxDelta, Vector2.Zero, Vector2.One);
    }

    private static void ResolveCursorPush(IfritPossessionSession session)
    {
        var delta = session.IfritPos - session.HostPos;
        var distance = delta.Length();
        var minimumDistance = IfritPossessionMinigame.PlayerRadius * 2f;
        if (distance >= minimumDistance)
            return;

        var normal = distance > 0.000001f ? delta / distance : new Vector2(1f, 0f);
        var overlap = minimumDistance - distance;

        // A cursor that is steering past the opponent pushes them; the opponent being displaced
        // (and pulling back toward its own mouse position) does not count as pushing.
        var hostPushing = Vector2.Dot(session.HostTarget - session.IfritPos, normal) > 0f;
        var ifritPushing = Vector2.Dot(session.IfritTarget - session.HostPos, -normal) > 0f;

        if (hostPushing && !ifritPushing)
        {
            session.IfritPos = Vector2.Clamp(session.IfritPos + normal * overlap, Vector2.Zero, Vector2.One);
        }
        else if (ifritPushing && !hostPushing)
        {
            session.HostPos = Vector2.Clamp(session.HostPos - normal * overlap, Vector2.Zero, Vector2.One);
        }
        else
        {
            session.HostPos = Vector2.Clamp(session.HostPos - normal * (overlap * 0.5f), Vector2.Zero, Vector2.One);
            session.IfritPos = Vector2.Clamp(session.IfritPos + normal * (overlap * 0.5f), Vector2.Zero, Vector2.One);
        }
    }

    private static float Lerp(float a, float b, float t)
    {
        return a + (b - a) * t;
    }
}
