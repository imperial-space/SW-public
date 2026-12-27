using System.Linq;
using Content.Server.Imperial.Medieval.Boss;
using Content.Server.Chat.Systems;
using Content.Server.Speech;
using Content.Shared.Speech;
using Robust.Shared.Audio;
using Content.Server.Popups;
using Content.Shared.Alert;
using Content.Shared.Buckle.Components;
using Content.Shared.Buckle;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.CollegiumGate;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.StepTrigger.Systems;
using Content.Shared.Verbs;
using Content.Shared.Examine;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.CollegiumGate;

public sealed partial class CollegiumGateSystem : EntitySystem
{
    private static readonly TimeSpan EntryDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RescueDuration = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CleanupDelay = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan UIInterval = TimeSpan.FromSeconds(1);
    private static readonly int[] Warnings = [120, 60, 30, 10];

    private static readonly ProtoId<AlertPrototype> ExpeditionAlert = "MedievalCollegiumGateCountdown";

    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedPointLightSystem _gateLight = default!;
    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly BossArenaTransportSystem _transport = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        SubscribeLocalEvent<CollegiumGateComponent, ActivateInWorldEvent>(OnGateActivate);
        SubscribeLocalEvent<CollegiumGateComponent, InteractUsingEvent>(OnGateKey);
        SubscribeLocalEvent<CollegiumGateComponent, GetVerbsEvent<AlternativeVerb>>(OnGateVerbs);
        SubscribeLocalEvent<CollegiumGateComponent, CollegiumGateMessage>(OnCommand);
        SubscribeLocalEvent<CollegiumGateComponent, EntityTerminatingEvent>(OnGateTerminating);
        SubscribeLocalEvent<CollegiumGateEndpointComponent, ActivateInWorldEvent>(OnEndpoint);
        SubscribeLocalEvent<CollegiumGateEndpointComponent, InteractUsingEvent>(OnExitKey);
        SubscribeLocalEvent<CollegiumGateEndpointComponent, ExaminedEvent>(OnEndpointExamined);
        SubscribeLocalEvent<CollegiumGateMechanismComponent, GateDeviceInput>((uid, device, input) => OnFieldInput(uid, device, input));
        SubscribeLocalEvent<CollegiumGateClueComponent, GateDeviceInput>((uid, clue, input) =>
        {
            if (TryComp<CollegiumGateMechanismComponent>(clue.Mechanism, out var device))
                OnFieldInput(uid, device, input);
        });
        SubscribeLocalEvent<CollegiumGateMechanismComponent, ActivateInWorldEvent>(OnDeviceUsed);
        SubscribeLocalEvent<CollegiumGateMechanismComponent, ExaminedEvent>(OnDeviceExamined);
        SubscribeLocalEvent<CollegiumGateMechanismComponent, StepTriggerAttemptEvent>(OnTrapAttempt);
        SubscribeLocalEvent<CollegiumGateMechanismComponent, StepTriggeredOnEvent>(OnTrapStep);
        SubscribeLocalEvent<CollegiumGateClueComponent, ExaminedEvent>(OnClueExamined);
        SubscribeLocalEvent<CollegiumGateClueComponent, ActivateInWorldEvent>(OnClueUsed);
    }

    private void GateSound(EntityUid source, string cue) =>
        _gateAudio.PlayPvs(new SoundPathSpecifier($"/Audio/Imperial/Medieval/{cue}.ogg"), source,
            AudioParams.Default.WithVolume(-5));

    // Extend only spoken IC language messages. Other calls to GetRecipients include LOOC and emotes.
    public Dictionary<EntityUid, EntityUid>? AddSpeechListeners(EntityUid speaker, string message,
        Dictionary<ICommonSession, ChatSystem.ICChatRecipientData> recipients)
    {
        if (message.Length == 0 || !Exists(speaker))
            return null;

        Dictionary<EntityUid, EntityUid>? links = null;

        var map = Transform(speaker).MapID;
        var gates = EntityQueryEnumerator<CollegiumGateComponent>();
        while (gates.MoveNext(out var uid, out var gate))
        {
            if (gate.Run is not { Phase: not CollegiumGatePhase.Closing } run ||
                gate.Operator is not { } current || (speaker != current && map != run.Map) ||
                !OperatorPresent(uid, current))
                continue;

            if (speaker == current)
            {
                foreach (var explorer in run.Inside)
                    if (IsInside(run, explorer) && !_mobs.IsDead(explorer))
                        Relay(explorer, uid);
            }
            else
                Relay(current, uid);
        }

        return links;

        void Relay(EntityUid listener, EntityUid console)
        {
            if (!_players.TryGetSessionByEntity(listener, out var session) || session.AttachedEntity != listener ||
                !recipients.TryAdd(session, new ChatSystem.ICChatRecipientData(0, false)))
                return;

            (links ??= new())[listener] = console;
            if (TryComp<SpeechComponent>(speaker, out var speech))
            {
                var sound = EntityManager.System<SpeechSoundSystem>().GetSpeechSound((speaker, speech), message);
                _gateAudio.PlayGlobal(sound, session);
            }
        }
    }

    public void ShowTransmission(EntityUid console, EntityUid listener, string speaker, string words)
    {
        var line = Loc.GetString("collegium-gate-speech", ("speaker", speaker), ("words", words));
        if (_ui.IsUiOpen(console, CollegiumGateUiKey.Key, listener))
        {
            _ui.ServerSendUiMessage(console, CollegiumGateUiKey.Key, new GateSpeechMessage(line), listener);
            return;
        }

        // A popup can end up underneath an open dial. Forward exactly what the listener heard.
        var delivered = false;
        foreach (var (uid, key) in _ui.GetActorUis(listener))
        {
            if (key is not CollegiumGateUiKey.Device)
                continue;
            _ui.ServerSendUiMessage(uid, key, new GateSpeechMessage(line), listener);
            delivered = true;
        }
        if (!delivered)
            _popup.PopupEntity(line, listener, listener, Content.Shared.Popups.PopupType.Medium);
    }

    private void OnGateActivate(Entity<CollegiumGateComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !CanReach(args.User, entity.Owner))
            return;

        args.Handled = ShowConsole(entity, args.User);
    }

    private void OnGateKey(Entity<CollegiumGateComponent> entity, ref InteractUsingEvent args)
    {
        if (args.Handled || !CanReach(args.User, entity.Owner))
            return;

        if (HasComp<CollegiumGateExitKeyComponent>(args.Used))
        {
            args.Handled = true;
            _popup.PopupEntity(Loc.GetString("collegium-gate-key-required"), entity.Owner, args.User);
            return;
        }

        if (!HasComp<CollegiumGateOpeningKeyComponent>(args.Used))
            return;

        args.Handled = true;
        if (!CheckOperatorAccess(entity, args.User) || !ShowConsole(entity, args.User))
            return;

        var hint = entity.Comp.Run == null ? "collegium-gate-key-ready" : "collegium-gate-already-active";
        _popup.PopupEntity(Loc.GetString(hint), entity.Owner, args.User);
    }

    private bool ShowConsole(Entity<CollegiumGateComponent> gate, EntityUid user)
    {
        if (gate.Comp.Offers.Length == 0)
            gate.Comp.Offers = RollOffers(gate.Comp.Level);

        var open = _ui.IsUiOpen(gate.Owner, CollegiumGateUiKey.Key, user) ||
                   _ui.TryOpenUi(gate.Owner, CollegiumGateUiKey.Key, user);
        if (open)
            GateSound(user, "Foliant/page_turn");
        Publish(gate);
        return open;
    }

    private void OnCommand(Entity<CollegiumGateComponent> gate, ref CollegiumGateMessage args)
    {
        if (args.Revision != gate.Comp.Revision || !CanReach(args.Actor, gate.Owner))
            return;

        if (args.Command == GateCommand.Enter)
        {
            TryEnter(gate, args.Actor);
            return;
        }

        if (!CheckOperatorAccess(gate, args.Actor))
            return;

        switch (args.Command)
        {
            case GateCommand.Open:
                TryOpen(gate, args.Actor, args.Index);
                break;
            case GateCommand.Claim:
                if (gate.Comp.Run != null && gate.Comp.Operator != args.Actor)
                {
                    gate.Comp.Operator = args.Actor;
                    GateSound(gate.Owner, "gates_use");
                }
                break;
            case GateCommand.Release:
                if (gate.Comp.Operator == args.Actor)
                {
                    gate.Comp.Operator = null;
                    GateSound(gate.Owner, "gates_use");
                }
                break;
            case GateCommand.OperateDevice:
                if (gate.Comp.Run is { Phase: CollegiumGatePhase.Entry or CollegiumGatePhase.Expedition } run &&
                    _timing.CurTime < run.Deadline && TryOperateMechanism(run, args.Index))
                    gate.Comp.Operator = args.Actor;
                break;
            case GateCommand.StartPuzzle:
                if (gate.Comp.Run is { } startRun && CanManagePuzzle(startRun) && BeginOperatorPuzzle(startRun, args.Index))
                {
                    gate.Comp.Operator = args.Actor;
                    GateSound(gate.Owner, "lockpick_open");
                }
                break;
            case GateCommand.SubmitPuzzle:
                if (gate.Comp.Operator == args.Actor && gate.Comp.Run is { } answerRun &&
                    CanManagePuzzle(answerRun))
                    SubmitOperatorPuzzle(answerRun, args.Index, args.Ticket, args.Choice, args.Actor);
                break;
            case GateCommand.Rescue:
                if (gate.Comp.Run is { Phase: CollegiumGatePhase.Rescue } rescue && _timing.CurTime < rescue.Deadline &&
                    TryGetEntity(args.Explorer, out var survivor) && survivor is { } uid &&
                    IsInside(rescue, uid) && !_mobs.IsDead(uid))
                {
                    gate.Comp.Operator = args.Actor;
                    ReturnExplorer(rescue, uid, rescued: true);
                    CloseRun(gate, rescue);
                }
                break;
            case GateCommand.Ping:
                if (gate.Comp.Run is { Phase: CollegiumGatePhase.Entry or CollegiumGatePhase.Expedition } marked &&
                    _timing.CurTime < marked.Deadline && MarkRoute(marked, args.Cell))
                {
                    gate.Comp.Operator = args.Actor;
                    GateSound(gate.Owner, "soft_bell_ding");
                    GateSound(marked.PingMarker!.Value, "Effects/rune-spawn");
                }
                break;
        }
        Publish(gate);
    }

    private void TryOpen(Entity<CollegiumGateComponent> gate, EntityUid operatorUid, int index)
    {
        if (gate.Comp.Run != null || index < 0 || index >= gate.Comp.Offers.Length)
            return;

        if (HasComp<CollegiumGateParticipantComponent>(operatorUid))
        {
            _popup.PopupEntity(Loc.GetString("collegium-gate-operator-in-expedition"), gate.Owner, operatorUid);
            return;
        }

        var key = _hands.EnumerateHeld(operatorUid).FirstOrDefault(candidate =>
            HasComp<CollegiumGateOpeningKeyComponent>(candidate) && !EntityManager.IsQueuedForDeletion(candidate));
        if (!key.Valid)
        {
            _popup.PopupEntity(Loc.GetString("collegium-gate-key-required"), gate.Owner, operatorUid);
            return;
        }

        var revision = gate.Comp.Revision + 1;
        var operatorGrid = Transform(operatorUid).GridUid;
        var gateTransform = Transform(gate.Owner);
        var returnParent = operatorGrid ?? gateTransform.GridUid ?? gateTransform.MapUid;
        if (returnParent is not { } parent || TerminatingOrDeleted(parent))
        {
            _popup.PopupEntity(Loc.GetString("collegium-gate-return-invalid"), gate.Owner, operatorUid);
            return;
        }

        var returnPoint = operatorGrid == null ? gate.Owner : operatorUid;
        var returns = _transform.ToCoordinates(parent, _transform.GetMapCoordinates(returnPoint));
        var run = BuildRun(gate.Owner, revision, gate.Comp.Offers[index], returns);
        gate.Comp.Operator = operatorUid;
        gate.Comp.Run = run;
        gate.Comp.Revision = revision;
        SetGateVisual(gate.Owner, true);
        GateSound(gate.Owner, "dungeon_open");
        QueueDel(key);
    }

    private bool CheckOperatorAccess(Entity<CollegiumGateComponent> gate, EntityUid user)
    {
        if (!IsCollegium(user))
        {
            _popup.PopupEntity(Loc.GetString("collegium-gate-operator-faction"), gate.Owner, user);
            return false;
        }

        if (CanOperate(gate, user))
            return true;

        _popup.PopupEntity(Loc.GetString("collegium-gate-operator-busy"), gate.Owner, user);
        return false;
    }

    private bool CanOperate(Entity<CollegiumGateComponent> gate, EntityUid user) =>
        gate.Comp.Operator == user || gate.Comp.Operator is not { } current || !OperatorPresent(gate.Owner, current);

    private bool OperatorPresent(EntityUid gate, EntityUid user) =>
        Exists(user) && IsCollegium(user) && CanReach(user, gate) &&
        _players.TryGetSessionByEntity(user, out var session) && session.AttachedEntity == user;

    private bool CanReach(EntityUid user, EntityUid target) =>
        Exists(user) && _mobs.IsAlive(user) && _interaction.InRangeUnobstructed(user, target,
            overlapCheck: !HasComp<CollegiumGateComponent>(target) && !HasComp<CollegiumGateEndpointComponent>(target));

    private bool IsCollegium(EntityUid user) =>
        TryComp<MedievalFactionMemberComponent>(user, out var faction) && faction.Faction == "Collegium";

    private void OnGateVerbs(Entity<CollegiumGateComponent> gate, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || gate.Comp.Run is not { Phase: CollegiumGatePhase.Entry })
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("collegium-gate-enter"),
            Act = () =>
            {
                if (CanReach(user, gate.Owner))
                    TryEnter(gate, user);
            },
        });
    }

    private void SetGateVisual(EntityUid gate, bool open)
    {
        _appearance.SetData(gate, CollegiumGateVisual.EntryOpen, open);
        _gateLight.SetEnabled(gate, open);
    }

    private void TryEnter(Entity<CollegiumGateComponent> gate, EntityUid user)
    {
        if (gate.Comp.Run is not { Phase: CollegiumGatePhase.Entry } run ||
            _timing.CurTime >= run.Deadline || HasComp<CollegiumGateParticipantComponent>(user))
            return;

        EnsureComp<CollegiumGateParticipantComponent>(user);
        run.Tracking[user] = run.Layout.Entrance;
        run.Inside.Add(user);
        if (gate.Comp.Operator == user)
            gate.Comp.Operator = null;
        GateSound(gate.Owner, "Teleport_app");
        TransportExplorer(user, Room(run, run.Layout.Entrance));
        GateSound(user, "Effects/teleport");
        ShowTimer(user, run, EntryDuration);
        run.Discovered.Add(run.Layout.Entrance);
        _popup.PopupEntity(Loc.GetString("collegium-gate-welcome", ("minutes", run.Offer.Seconds / 60)), user, user);
        Publish(gate);
    }

    private void OnEndpoint(Entity<CollegiumGateEndpointComponent> endpoint, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !CanReach(args.User, endpoint.Owner) ||
            !TryGetRun(endpoint.Comp.Gate, endpoint.Comp.Revision, out var gate, out var run))
            return;

        args.Handled = true;
        if (!CanExtract(run, args.User))
            return;
        if (!run.ExitUnlocked)
        {
            _popup.PopupEntity(Loc.GetString("collegium-gate-exit-locked"), endpoint.Owner, args.User);
            return;
        }
        ReturnExplorer(run, args.User, rescued: false);
        Publish(gate);
    }

    private void OnExitKey(Entity<CollegiumGateEndpointComponent> endpoint, ref InteractUsingEvent args)
    {
        if (args.Handled || !CanReach(args.User, endpoint.Owner) ||
            !TryGetRun(endpoint.Comp.Gate, endpoint.Comp.Revision, out var gate, out var run) ||
            run.ExitUnlocked || !CanExtract(run, args.User) || !_hands.IsHolding(args.User, args.Used) ||
            !TryComp<CollegiumGateExitKeyComponent>(args.Used, out var key) ||
            key.Gate != gate.Owner || key.Revision != gate.Comp.Revision || EntityManager.IsQueuedForDeletion(args.Used))
            return;

        args.Handled = true;
        run.ExitUnlocked = true;
        GateSound(endpoint.Owner, "gates_open");
        QueueDel(args.Used);
        TellInside(run, "collegium-gate-exit-open");
        Publish(gate);
    }

    private bool CanExtract(CollegiumGateRun run, EntityUid user) =>
        IsInside(run, user) && run.Phase is CollegiumGatePhase.Entry or CollegiumGatePhase.Expedition &&
        _timing.CurTime < run.Deadline;

    private bool TryGetRun(EntityUid uid, int revision, out Entity<CollegiumGateComponent> gate, out CollegiumGateRun run)
    {
        gate = default;
        run = default!;
        if (!TryComp<CollegiumGateComponent>(uid, out var component) ||
            component.Revision != revision || component.Run is not { } expedition || !Exists(expedition.MapEntity))
            return false;
        gate = (uid, component);
        run = expedition;
        return true;
    }

    private bool IsInside(CollegiumGateRun run, EntityUid uid) =>
        run.Inside.Contains(uid) && Exists(uid) && Transform(uid).MapID == run.Map;

    private void ReturnExplorer(CollegiumGateRun run, EntityUid uid, bool rescued)
    {
        run.Inside.Remove(uid);
        run.Tracking.Remove(uid);
        RemComp<CollegiumGateParticipantComponent>(uid);
        _alerts.ClearAlert(uid, ExpeditionAlert);
        if (!rescued)
            run.Returned++;
        GateSound(uid, "Teleport_app");
        TransportExplorer(uid, run.Return);
        GateSound(uid, "Effects/teleport");
        _popup.PopupEntity(Loc.GetString(rescued ? "collegium-gate-rescued" : "collegium-gate-escaped"), uid, uid);
    }

    private void CloseRun(Entity<CollegiumGateComponent> gate, CollegiumGateRun run)
    {
        foreach (var explorer in run.Inside)
        {
            if (!Exists(explorer))
                continue;
            RemComp<CollegiumGateParticipantComponent>(explorer);
            _alerts.ClearAlert(explorer, ExpeditionAlert);
            if (!_mobs.IsDead(explorer))
            {
                var lethal = new DamageSpecifier(_prototypes.Index<DamageTypePrototype>("Blunt"), 1000);
                _damage.TryChangeDamage(explorer, lethal, ignoreResistances: true);
                if (!_mobs.IsDead(explorer))
                    _mobs.ChangeMobState(explorer, MobState.Dead);
            }
        }
        run.Inside.Clear();
        ClearPoisonRooms(run);
        ClearPing(run);
        if (run.Returned > 0)
            gate.Comp.Level = Math.Min(5, gate.Comp.Level + 1);
        run.Phase = CollegiumGatePhase.Closing;
        run.Deadline = _timing.CurTime + CleanupDelay;
        SetGateVisual(gate.Owner, false);
        GateSound(gate.Owner, "gates_close");
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextUpdate)
            return;
        _nextUpdate = _timing.CurTime + UIInterval;

        var gates = EntityQueryEnumerator<CollegiumGateComponent>();
        while (gates.MoveNext(out var uid, out var component))
        {
            if (component.Run is not { } run)
                continue;
            Entity<CollegiumGateComponent> gate = (uid, component);
            if (!Exists(run.MapEntity))
            {
                EndInstance(gate, run);
                Publish(gate);
                continue;
            }

            if (component.Operator is { } current && !OperatorPresent(uid, current))
                component.Operator = null;
            var trackingTick = _timing.CurTime >= run.NextTracking;
            if (trackingTick)
                run.NextTracking = _timing.CurTime + TimeSpan.FromSeconds(Has(run, GateModifier.SignalLag) ? 5 : 1);
            foreach (var explorer in run.Inside.ToArray())
            {
                if (!Exists(explorer))
                    run.Inside.Remove(explorer);
                else if (IsInside(run, explorer))
                {
                    if (!_mobs.IsDead(explorer))
                    {
                        var room = CurrentRoom(run, explorer);
                        run.Discovered.Add(room);
                        if (trackingTick)
                            run.Tracking[explorer] = room;
                    }
                }
                else if (!_mobs.IsDead(explorer))
                    TransportExplorer(explorer, Room(run, run.Layout.Entrance));
            }

            if (run.Ping != null && _timing.CurTime >= run.PingExpires)
                ClearPing(run);

            switch (run.Phase)
            {
                case CollegiumGatePhase.Entry when _timing.CurTime >= run.Deadline:
                    SetGateVisual(uid, false);
                    run.Phase = CollegiumGatePhase.Expedition;
                    var duration = TimeSpan.FromSeconds(run.Offer.Seconds);
                    run.Deadline = _timing.CurTime + duration;
                    foreach (var explorer in run.Inside)
                        if (IsInside(run, explorer))
                            ShowTimer(explorer, run, duration);
                    TellInside(run, "collegium-gate-entry-closed", ("minutes", run.Offer.Seconds / 60));
                    break;
                case CollegiumGatePhase.Expedition when _timing.CurTime >= run.Deadline:
                    ClearPoisonRooms(run);
                    ClearPing(run);
                    run.Phase = CollegiumGatePhase.Rescue;
                    run.Deadline = _timing.CurTime + RescueDuration;
                    foreach (var explorer in run.Inside)
                        if (IsInside(run, explorer))
                            ShowTimer(explorer, run, RescueDuration);
                    TellInside(run, "collegium-gate-rescue-started");
                    break;
                case CollegiumGatePhase.Rescue when _timing.CurTime >= run.Deadline:
                    CloseRun(gate, run);
                    break;
                case CollegiumGatePhase.Closing when _timing.CurTime >= run.Deadline:
                    EndInstance(gate, run);
                    break;
            }
            if (run.Phase is CollegiumGatePhase.Entry or CollegiumGatePhase.Expedition)
                UpdateMechanisms(run);

            if (run.Phase == CollegiumGatePhase.Expedition)
            {
                if (!run.Inside.Any(explorer => Exists(explorer) && !_mobs.IsDead(explorer)))
                    CloseRun(gate, run);
                else
                {
                    var seconds = SecondsLeft(run);
                    foreach (var warning in Warnings)
                    {
                        if (seconds <= warning && run.SentWarnings.Add(warning))
                            TellInside(run, "collegium-gate-time-warning", ("seconds", warning));
                    }
                }
            }
            Publish(gate);
        }
    }

    private void EndInstance(Entity<CollegiumGateComponent> gate, CollegiumGateRun run)
    {
        CloseIfMapLost(run);
        if (Exists(run.MapEntity))
            QueueDel(run.MapEntity);
        SetGateVisual(gate.Owner, false);
        gate.Comp.Run = null;
        gate.Comp.Operator = null;
        gate.Comp.Offers = RollOffers(gate.Comp.Level);
        gate.Comp.Revision++;
    }

    private void CloseIfMapLost(CollegiumGateRun run)
    {
        ClearPing(run);
        foreach (var explorer in run.Inside)
        {
            if (Exists(explorer))
            {
                RemComp<CollegiumGateParticipantComponent>(explorer);
                _alerts.ClearAlert(explorer, ExpeditionAlert);
            }
        }

    }

    private void OnGateTerminating(Entity<CollegiumGateComponent> gate, ref EntityTerminatingEvent args)
    {
        if (gate.Comp.Run is not { } run)
            return;
        if (!TerminatingOrDeleted(run.Return.EntityId) &&
            Transform(run.Return.EntityId).MapUid is { } returnMap && !TerminatingOrDeleted(returnMap))
        {
            foreach (var explorer in run.Inside.ToArray())
                if (IsInside(run, explorer) && !TerminatingOrDeleted(explorer))
                    ReturnExplorer(run, explorer, rescued: true);
        }
        CloseIfMapLost(run);
        if (Exists(run.MapEntity) && !TerminatingOrDeleted(run.MapEntity))
            QueueDel(run.MapEntity);
    }

    private void TellInside(CollegiumGateRun run, string message, params (string, object)[] args)
    {
        var text = Loc.GetString(message, args);
        foreach (var explorer in run.Inside)
            if (IsInside(run, explorer) && !_mobs.IsDead(explorer))
                _popup.PopupEntity(text, explorer, explorer);
    }

    private void ShowTimer(EntityUid explorer, CollegiumGateRun run, TimeSpan duration) =>
        _alerts.ShowAlert(explorer, ExpeditionAlert, cooldown: (run.Deadline - duration, run.Deadline), autoRemove: true);

    private void TransportExplorer(EntityUid user, EntityCoordinates coordinates)
    {
        if (TryComp<BuckleComponent>(user, out var buckle) && buckle.Buckled)
            _buckle.Unbuckle((user, buckle), user);
        _transport.TransportUser(user, coordinates);
    }

    private int SecondsLeft(CollegiumGateRun run) => (int) Math.Max(0, Math.Ceiling((run.Deadline - _timing.CurTime).TotalSeconds));

    private Vector2i CurrentRoom(CollegiumGateRun run, EntityUid explorer)
    {
        var vector = _transform.ToCoordinates(run.Grid, _transform.GetMapCoordinates(explorer)).Position;
        return CollegiumLabyrinth.Cell(new Vector2i((int) MathF.Floor(vector.X), (int) MathF.Floor(vector.Y)));
    }

    private int? RemainingHealth(EntityUid uid)
    {
        if (!TryComp<DamageableComponent>(uid, out var damage) ||
            !_thresholds.TryGetIncapThreshold(uid, out var threshold) || threshold.Value <= 0)
            return null;

        return Math.Clamp(100 - (int) (100f * damage.TotalDamage.Float() / threshold.Value.Float()), 0, 100);
    }

    private void Publish(Entity<CollegiumGateComponent> gate)
    {
        var run = gate.Comp.Run;
        if (run != null)
        {
            foreach (var uid in run.Mechanisms.Values)
                if (TryComp<CollegiumGateMechanismComponent>(uid, out var field))
                    UpdateFieldWindow(run, field);
        }
        if (!_ui.IsUiOpen(gate.Owner, CollegiumGateUiKey.Key))
            return;

        var answers = new Dictionary<int, string>();
        var rooms = new List<GateRoom>();
        var mechanisms = new List<GateMechanismView>();
        var explorers = new List<GateExplorer>();
        if (run != null)
        {
            foreach (var cell in run.Discovered)
            {
                if (!run.Layout.Passages.TryGetValue(cell, out var corridors))
                    continue;
                var feature = cell == run.Layout.Entrance ? "entry" : cell == run.Layout.Exit ? "exit"
                    : run.Treasure.Contains(cell) ? "loot" : "";
                rooms.Add(new GateRoom(cell, corridors.Where(run.Discovered.Contains).ToList(), feature));
            }
            foreach (var (id, uid) in run.Mechanisms)
            {
                if (!TryComp<CollegiumGateMechanismComponent>(uid, out var device) || !IsMechanismDiscovered(run, device))
                    continue;

                var cell = device.Cell;
                var other = device.OtherSide;
                if (!run.Discovered.Contains(cell) && other is { } visible)
                    (cell, other) = (visible, cell);
                var direction = other is { } adjacent ? adjacent - cell : Vector2i.Zero;
                if (other is { } unseen && !run.Discovered.Contains(unseen))
                    other = null;
                var powered = (int) Math.Max(0, Math.Ceiling((device.PoweredUntil - _timing.CurTime).TotalSeconds));
                var hazardEnd = device.FiresAt > device.ActiveUntil ? device.FiresAt : device.ActiveUntil;
                var hazard = (int) Math.Max(0, Math.Ceiling((hazardEnd - _timing.CurTime).TotalSeconds));
                if (device.Enabled && device.Kind is GateMechanismKind.Cipher or GateMechanismKind.Seal)
                    answers[id] = device.Kind == GateMechanismKind.Cipher ? string.Join(" · ", device.Code) : device.Rune.ToString();

                mechanisms.Add(new GateMechanismView(id, cell, other, device.Kind, device.Enabled, powered,
                    hazard, device.CodeProgress, DescribeOperatorPuzzle(device.Puzzle),
                    device.Kind == GateMechanismKind.Vent && device.FiresAt == TimeSpan.Zero && device.ActiveUntil != TimeSpan.Zero,
                    direction, RemainingSeconds(device.PreparedUntil), RemainingSeconds(device.RequestUntil)));
            }
            foreach (var explorer in run.Inside)
            {
                if (IsInside(run, explorer))
                    explorers.Add(new GateExplorer(GetNetEntity(explorer), Name(explorer),
                        run.Tracking.TryGetValue(explorer, out var room) ? room : null, !_mobs.IsDead(explorer),
                        RemainingHealth(explorer), _mobs.IsCritical(explorer)));
            }
        }

        var operatorName = gate.Comp.Operator is { } current && Exists(current) ? Name(current) : "";
        _ui.SetUiState(gate.Owner, CollegiumGateUiKey.Key, new CollegiumGateState(gate.Comp.Level, gate.Comp.Revision,
            run?.Phase ?? CollegiumGatePhase.Idle, run == null ? 0 : SecondsLeft(run), operatorName, gate.Comp.Offers,
            run?.Offer, rooms, mechanisms, explorers, run?.Ping, run?.RemoteCharges ?? -1, GetNetEntity(gate.Comp.Operator)));
        if (gate.Comp.Operator is { } actor && _ui.IsUiOpen(gate.Owner, CollegiumGateUiKey.Key, actor))
            _ui.ServerSendUiMessage(gate.Owner, CollegiumGateUiKey.Key, new GateSolutions(gate.Comp.Revision, answers), actor);
    }
}

[RegisterComponent]
public sealed partial class CollegiumGateParticipantComponent : Component;
