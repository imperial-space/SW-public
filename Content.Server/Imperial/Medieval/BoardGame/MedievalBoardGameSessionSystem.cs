using Content.Shared.IdentityManagement;
using Content.Shared.Imperial.Medieval.BoardGame;
using Content.Shared.Popups;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.BoardGame;

/// <summary>
/// Keeps the match on the board entity: seats, turns and the rules payload survive closing the window.
/// </summary>
public sealed class MedievalBoardGameSessionSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);
        Subs.BuiEvents<MedievalBoardGameComponent>(MedievalBoardGameUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<MedievalBoardGameSitMessage>(OnSit);
            subs.Event<MedievalBoardGameActionMessage>(OnAction);
            subs.Event<MedievalBoardGameControlMessage>(OnControl);
        });
    }

    private void OnOpened(EntityUid uid, MedievalBoardGameComponent comp, BoundUIOpenedEvent args)
    {
        EnsureSession((uid, comp));
        UpdateUi((uid, comp));
    }

    private void OnSit(EntityUid uid, MedievalBoardGameComponent comp, MedievalBoardGameSitMessage args)
    {
        var ent = (uid, comp);
        EnsureSession(ent);
        if (args.Seat < 0 || args.Seat >= comp.Seats.Length)
            return;

        PruneSeats(comp);
        var occupied = SeatOf(comp, args.Actor);
        if (occupied == args.Seat)
        {
            comp.Seats[args.Seat] = null;
            UpdateUi(ent);
            return;
        }

        if (occupied != null)
        {
            _popup.PopupEntity(Loc.GetString("medieval-board-game-already-seated"), uid, args.Actor);
            return;
        }

        if (comp.Seats[args.Seat] != null)
        {
            _popup.PopupEntity(Loc.GetString("medieval-board-game-occupied"), uid, args.Actor);
            return;
        }

        comp.Seats[args.Seat] = args.Actor;
        UpdateUi(ent);
    }

    private void OnAction(EntityUid uid, MedievalBoardGameComponent comp, MedievalBoardGameActionMessage args)
    {
        var ent = (uid, comp);
        EnsureSession(ent);
        if (comp.Outcome != MedievalBoardGameOutcome.Playing)
            return;

        if (!MedievalBoardGameRulesRegistry.TryGet(comp.Game, out var rules))
            return;

        PruneSeats(comp);
        var seat = SeatOf(comp, args.Actor);
        if (seat == null)
        {
            _popup.PopupEntity(Loc.GetString("medieval-board-game-not-seated"), uid, args.Actor);
            return;
        }

        if (rules.RequiresTurn && seat != comp.TurnSeat)
        {
            _popup.PopupEntity(Loc.GetString("medieval-board-game-not-your-turn"), uid, args.Actor);
            return;
        }

        var snapshot = Snapshot(comp);
        if (!rules.TryApply(snapshot, seat.Value, args.Action))
        {
            _popup.PopupEntity(Loc.GetString("medieval-board-game-illegal"), uid, args.Actor);
            return;
        }

        ApplySnapshot(comp, snapshot);
        comp.Moves.Add(args.Action);
        UpdateUi(ent);
    }

    private void OnControl(EntityUid uid, MedievalBoardGameComponent comp, MedievalBoardGameControlMessage args)
    {
        var ent = (uid, comp);
        EnsureSession(ent);
        PruneSeats(comp);
        if (ControlRequiresPlayer(comp, args.ControlId) && SeatOf(comp, args.Actor) == null)
        {
            _popup.PopupEntity(Loc.GetString("medieval-board-game-players-only"), uid, args.Actor);
            return;
        }

        if (args.ControlId == MedievalBoardGameControls.Restart)
        {
            Restart(ent);
            return;
        }

        if (!MedievalBoardGameRulesRegistry.TryGet(comp.Game, out var rules))
            return;

        var snapshot = Snapshot(comp);
        if (!rules.TryControl(snapshot, SeatOf(comp, args.Actor), args.ControlId))
            return;

        ApplySnapshot(comp, snapshot);
        UpdateUi(ent);
    }

    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        var query = EntityQueryEnumerator<MedievalBoardGameComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            var changed = false;
            for (var i = 0; i < comp.Seats.Length; i++)
            {
                if (comp.Seats[i] != args.Entity)
                    continue;

                comp.Seats[i] = null;
                changed = true;
            }

            if (changed)
                UpdateUi((uid, comp));
        }
    }

    private void Restart(Entity<MedievalBoardGameComponent> ent)
    {
        if (!MedievalBoardGameRulesRegistry.TryGet(ent.Comp.Game, out var rules))
            return;

        ent.Comp.Data = rules.Restarted(ent.Comp.Data);
        ent.Comp.TurnSeat = rules.InitialTurnSeat;
        ent.Comp.Outcome = MedievalBoardGameOutcome.Playing;
        ent.Comp.WinnerSeat = -1;
        ent.Comp.Moves.Clear();
        UpdateUi(ent);
    }

    private bool ControlRequiresPlayer(MedievalBoardGameComponent comp, string controlId)
    {
        if (!_prototypes.TryIndex(comp.Game, out var prototype))
            return false;

        foreach (var control in prototype.Controls)
        {
            if (control.Id == controlId)
                return control.PlayersOnly;
        }

        return false;
    }

    private void EnsureSession(Entity<MedievalBoardGameComponent> ent)
    {
        var comp = ent.Comp;
        if (!_prototypes.TryIndex(comp.Game, out var proto))
        {
            Log.Error($"Board game {ToPrettyString(ent)} uses unknown game {comp.Game}.");
            return;
        }

        if (comp.Seats.Length != proto.Seats.Count)
        {
            var seats = new EntityUid?[proto.Seats.Count];
            Array.Copy(comp.Seats, seats, Math.Min(comp.Seats.Length, seats.Length));
            comp.Seats = seats;
        }

        if (comp.Data.Length != 0)
            return;

        if (!MedievalBoardGameRulesRegistry.TryGet(comp.Game, out var rules))
        {
            Log.Error($"Board game {comp.Game} has no registered rules.");
            return;
        }

        comp.Data = rules.CreateInitial();
        comp.TurnSeat = rules.InitialTurnSeat;
        comp.Outcome = MedievalBoardGameOutcome.Playing;
        comp.WinnerSeat = -1;
    }

    private void UpdateUi(Entity<MedievalBoardGameComponent> ent)
    {
        var comp = ent.Comp;
        PruneSeats(comp);

        var seats = new NetEntity[comp.Seats.Length];
        var names = new string[comp.Seats.Length];
        var moves = new MedievalBoardGameAction[comp.Moves.Count];
        for (var i = 0; i < moves.Length; i++)
            moves[i] = comp.Moves[i];
        for (var i = 0; i < comp.Seats.Length; i++)
        {
            if (comp.Seats[i] is not { } player)
                continue;

            seats[i] = GetNetEntity(player);
            names[i] = Identity.Name(player, EntityManager);
        }

        _ui.SetUiState(ent.Owner, MedievalBoardGameUiKey.Key, new MedievalBoardGameUiState
        {
            GameId = comp.Game,
            Data = comp.Data,
            TurnSeat = comp.TurnSeat,
            Outcome = comp.Outcome,
            WinnerSeat = comp.WinnerSeat,
            Seats = seats,
            SeatNames = names,
            Moves = moves,
        });
    }

    private void PruneSeats(MedievalBoardGameComponent comp)
    {
        for (var i = 0; i < comp.Seats.Length; i++)
        {
            if (comp.Seats[i] is { } player && TerminatingOrDeleted(player))
                comp.Seats[i] = null;
        }
    }

    private static int? SeatOf(MedievalBoardGameComponent comp, EntityUid actor)
    {
        for (var i = 0; i < comp.Seats.Length; i++)
        {
            if (comp.Seats[i] == actor)
                return i;
        }

        return null;
    }

    private static MedievalBoardGameSnapshot Snapshot(MedievalBoardGameComponent comp)
    {
        return new MedievalBoardGameSnapshot
        {
            Data = comp.Data,
            TurnSeat = comp.TurnSeat,
            Outcome = comp.Outcome,
            WinnerSeat = comp.WinnerSeat,
        };
    }

    private static void ApplySnapshot(MedievalBoardGameComponent comp, MedievalBoardGameSnapshot snapshot)
    {
        comp.Data = snapshot.Data;
        comp.TurnSeat = snapshot.TurnSeat;
        comp.Outcome = snapshot.Outcome;
        comp.WinnerSeat = snapshot.WinnerSeat;
    }
}
