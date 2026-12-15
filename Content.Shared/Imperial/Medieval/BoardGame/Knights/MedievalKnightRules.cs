using Content.Shared.Imperial.Medieval.BoardGame;
using Robust.Shared.Random;

namespace Content.Shared.Imperial.Medieval.BoardGame.Knights;

public enum MedievalKnightPhase : byte
{
    OpeningRoll = 0,
    Deploy = 1,
    RoundRoll = 2,
    ChooseAction = 3,
    ChooseKnight = 4,
    ChooseTarget = 5,
    ChooseReaction = 6,
    ChooseDodge = 7,
    GameOver = 8,
}

public enum MedievalKnightReaction : byte
{
    Block = 0,
    Dodge = 1,
    Parry = 2,
    Counter = 3,
}

public enum MedievalKnightWeapon : byte
{
    Sword = 0,
    Axe = 1,
    Spear = 2,
    Flail = 3,
    Crossbow = 4,
    Bow = 5,
}

public enum MedievalKnightArmor : byte
{
    Heavy = 0,
    Medium = 1,
    Light = 2,
}

public enum MedievalKnightSound : byte
{
    None = 0,
    Dice = 1,
    Place = 2,
    Select = 3,
    Pass = 4,
    Move = 5,
    Sword = 6,
    Axe = 7,
    Spear = 8,
    Flail = 9,
    Bow = 10,
    Crossbow = 11,
    Bash = 12,
    Hit = 13,
    Block = 14,
    Dodge = 15,
    Parry = 16,
    Counter = 17,
    Surrender = 18,
    Restart = 19,
}

public static class MedievalKnightAction
{
    public const byte Roll = 1;
    public const byte Place = 2;
    public const byte UseDie = 3;
    public const byte Downgrade = 4;
    public const byte Pass = 5;
    public const byte ChooseKnight = 6;
    public const byte Move = 7;
    public const byte Attack = 8;
    public const byte Reaction = 9;
    public const byte Dodge = 10;
}

public static class MedievalKnight
{
    public const int Board = 12;
    public const int PerSide = 6;
    public const int MaxHp = 3;
    public const int MaxMomentum = 3;
    public const int Sprint = 5;
    public const int Encircle = 3;
    public const int Shift = 1;
    public const int DodgeRange = 2;
    public const byte None = 255;

    public static int Cell(int col, int row) => row * Board + col;
    public static int Col(int cell) => cell % Board;
    public static int Row(int cell) => cell / Board;

    public static bool IsAttack(byte action) => action is 4 or 2 or 1;

    public static int MoveRange(byte action) => action switch
    {
        6 => Sprint,
        5 => Encircle,
        3 => Shift,
        _ => 0,
    };
}

public sealed class MedievalKnightState
{
    public MedievalKnightPhase Phase = MedievalKnightPhase.OpeningRoll;
    public byte Step = 6;
    public byte Turn;
    public byte Initiative = MedievalKnight.None;
    public byte PassStreak;
    public byte PendingAction;
    public byte SelectedKnight = MedievalKnight.None;
    public byte PendingAttacker = MedievalKnight.None;
    public byte PendingTarget = MedievalKnight.None;
    public byte PendingMomentum;
    public byte Placed;
    public byte Round = 1;
    public byte Winner = MedievalKnight.None;
    public byte LastKind;
    public byte LastA;
    public byte LastB;
    public byte LastC;
    public byte LastD;
    public byte SoundCue;
    public byte SoundSerial;
    public bool BlueRolled;
    public bool RedRolled;
    public readonly List<byte> BlueDice = new();
    public readonly List<byte> RedDice = new();
    public readonly List<byte> BlueShown = new();
    public readonly List<byte> RedShown = new();
    public readonly MedievalKnightPiece[] Knights = new MedievalKnightPiece[12];

    public MedievalKnightState()
    {
        for (var i = 0; i < Knights.Length; i++)
            Knights[i].Col = MedievalKnight.None;
    }

    public List<byte> Dice(int seat) => seat == 0 ? BlueDice : RedDice;

    public bool Rolled(int seat) => seat == 0 ? BlueRolled : RedRolled;

    public void SetRolled(int seat, bool value)
    {
        if (seat == 0)
            BlueRolled = value;
        else
            RedRolled = value;
    }

    public List<byte> Shown(int seat) => seat == 0 ? BlueShown : RedShown;
}

public struct MedievalKnightPiece
{
    public byte Col;
    public byte Row;
    public byte Wounds;
    public byte Momentum;
    public MedievalKnightWeapon Weapon;
    public MedievalKnightArmor Armor;

    public readonly bool Placed => Col != MedievalKnight.None;
    public readonly bool Alive => Placed && Wounds < MedievalKnight.MaxHp;
    public readonly int Hp => MedievalKnight.MaxHp - Wounds;
    public readonly int Cell => MedievalKnight.Cell(Col, Row);
}

public static class MedievalKnightCodec
{
    public const int Size = 128;

    public static byte[] Write(MedievalKnightState state)
    {
        var data = new byte[Size];
        var i = 0;
        void U8(int value) => data[i++] = (byte)value;

        U8((byte)state.Phase);
        U8(state.Step);
        U8(state.Turn);
        U8(state.Initiative);
        U8(state.PassStreak);
        U8(state.PendingAction);
        U8(state.SelectedKnight);
        U8(state.PendingAttacker);
        U8(state.PendingTarget);
        U8(state.PendingMomentum);
        U8(state.Placed);
        U8(state.Round);
        U8(state.Winner);
        U8(state.LastKind);
        U8(state.LastA);
        U8(state.LastB);
        U8(state.LastC);
        U8(state.LastD);
        U8(state.BlueRolled ? 1 : 0);
        U8(state.RedRolled ? 1 : 0);
        WriteDice(state.BlueDice, data, ref i);
        WriteDice(state.RedDice, data, ref i);
        WriteDice(state.BlueShown, data, ref i);
        WriteDice(state.RedShown, data, ref i);
        foreach (var knight in state.Knights)
        {
            U8(knight.Col);
            U8(knight.Row);
            U8(knight.Wounds);
            U8(knight.Momentum);
            U8((byte)knight.Weapon);
            U8((byte)knight.Armor);
        }

        U8(state.SoundCue);
        U8(state.SoundSerial);
        return data;
    }

    public static MedievalKnightState Read(byte[]? data)
    {
        var state = new MedievalKnightState();
        if (data == null || data.Length < Size)
            return state;

        var i = 0;
        byte U8() => data[i++];
        state.Phase = (MedievalKnightPhase)U8();
        state.Step = U8();
        state.Turn = U8();
        state.Initiative = U8();
        state.PassStreak = U8();
        state.PendingAction = U8();
        state.SelectedKnight = U8();
        state.PendingAttacker = U8();
        state.PendingTarget = U8();
        state.PendingMomentum = U8();
        state.Placed = U8();
        state.Round = U8();
        state.Winner = U8();
        state.LastKind = U8();
        state.LastA = U8();
        state.LastB = U8();
        state.LastC = U8();
        state.LastD = U8();
        state.BlueRolled = U8() != 0;
        state.RedRolled = U8() != 0;
        ReadDice(state.BlueDice, data, ref i);
        ReadDice(state.RedDice, data, ref i);
        ReadDice(state.BlueShown, data, ref i);
        ReadDice(state.RedShown, data, ref i);
        for (var knight = 0; knight < state.Knights.Length; knight++)
        {
            state.Knights[knight] = new MedievalKnightPiece
            {
                Col = U8(),
                Row = U8(),
                Wounds = U8(),
                Momentum = U8(),
                Weapon = (MedievalKnightWeapon)U8(),
                Armor = (MedievalKnightArmor)U8(),
            };
        }

        state.SoundCue = U8();
        state.SoundSerial = U8();
        return state;
    }

    private static void WriteDice(List<byte> dice, byte[] data, ref int i)
    {
        data[i++] = (byte)Math.Min(7, dice.Count);
        for (var n = 0; n < 7; n++)
            data[i++] = n < dice.Count ? dice[n] : (byte)0;
    }

    private static void ReadDice(List<byte> dice, byte[] data, ref int i)
    {
        var count = Math.Min(7, (int)data[i++]);
        for (var n = 0; n < 7; n++)
        {
            var value = data[i++];
            if (n < count && value > 0)
                dice.Add(value);
        }
    }
}

/// <summary>
/// Two teams of knights on a 12 by 12 field. A cell is half an inch.
/// Sprint 5, encircle 3, shift 1, dodge 2. A knight may activate more than once per round.
/// Downgrading a die replaces the activation for that step.
/// </summary>
public sealed class MedievalKnightRules : MedievalBoardGameRules
{
    public const string GameId = "KnightBattle";

    public static readonly MedievalKnightRules Instance = new();

    private static readonly (int Col, int Row)[] Neighbors =
    {
        (1, 0), (-1, 0), (0, 1), (0, -1),
        (1, 1), (1, -1), (-1, 1), (-1, -1),
    };

    public override string Id => GameId;

    public override byte[] CreateInitial()
    {
        return MedievalKnightCodec.Write(new MedievalKnightState());
    }

    public override byte[] Restarted(byte[]? previous)
    {
        var state = new MedievalKnightState();
        var serial = previous != null && previous.Length >= MedievalKnightCodec.Size
            ? MedievalKnightCodec.Read(previous).SoundSerial
            : (byte)0;
        state.SoundSerial = (byte)(serial + 1);
        state.SoundCue = (byte)MedievalKnightSound.Restart;
        return MedievalKnightCodec.Write(state);
    }

    public override bool TryApply(MedievalBoardGameSnapshot session, int seat, MedievalBoardGameAction action)
    {
        var state = MedievalKnightCodec.Read(session.Data);
        if (state.Phase == MedievalKnightPhase.GameOver || seat != state.Turn)
            return false;

        var ok = action.Kind switch
        {
            MedievalKnightAction.Roll => Roll(state),
            MedievalKnightAction.Place => Place(state, action.A, (MedievalKnightWeapon)action.B, (MedievalKnightArmor)action.C),
            MedievalKnightAction.UseDie => UseDie(state, action.A),
            MedievalKnightAction.Downgrade => Downgrade(state, action.A, action.B),
            MedievalKnightAction.Pass => Pass(state),
            MedievalKnightAction.ChooseKnight => ChooseKnight(state, action.A),
            MedievalKnightAction.Move => Move(state, action.A),
            MedievalKnightAction.Attack => Attack(state, action.A, action.B),
            MedievalKnightAction.Reaction => React(state, (MedievalKnightReaction)action.A),
            MedievalKnightAction.Dodge => Dodge(state, action.A),
            _ => false,
        };

        if (!ok)
            return false;

        Write(session, state);
        return true;
    }

    public override IEnumerable<MedievalBoardGameAction> Highlights(MedievalBoardGameSnapshot session, MedievalBoardGameAction selection)
    {
        yield break;
    }

    public override string StatusLoc(MedievalBoardGameSnapshot session)
    {
        var state = MedievalKnightCodec.Read(session.Data);
        return state.Phase switch
        {
            MedievalKnightPhase.OpeningRoll => "medieval-knight-status-opening",
            MedievalKnightPhase.Deploy => "medieval-knight-status-deploy",
            MedievalKnightPhase.RoundRoll => "medieval-knight-status-roll",
            MedievalKnightPhase.ChooseReaction or MedievalKnightPhase.ChooseDodge => "medieval-knight-status-defense",
            MedievalKnightPhase.GameOver when state.Winner == 0 => "medieval-knight-status-blue-win",
            MedievalKnightPhase.GameOver when state.Winner == 1 => "medieval-knight-status-red-win",
            MedievalKnightPhase.GameOver => "medieval-knight-status-draw",
            _ => "medieval-knight-status-activation",
        };
    }

    public override bool TryControl(MedievalBoardGameSnapshot session, int? seat, string controlId)
    {
        if (controlId != "surrender" || seat == null)
            return false;

        var state = MedievalKnightCodec.Read(session.Data);
        if (state.Phase == MedievalKnightPhase.GameOver)
            return false;

        state.Phase = MedievalKnightPhase.GameOver;
        state.Winner = (byte)(seat == 0 ? 1 : 0);
        state.LastKind = 8;
        state.LastA = state.Winner;
        Cue(state, MedievalKnightSound.Surrender);
        Write(session, state);
        return true;
    }

    public static int CompareDice(IReadOnlyList<byte> left, IReadOnlyList<byte> right)
    {
        for (var face = 6; face >= 1; face--)
        {
            var difference = CountFace(left, face) - CountFace(right, face);
            if (difference != 0)
                return difference;
        }

        return 0;
    }

    public static int ArmorWounds(int roll, bool heavy, bool bow = false, MedievalKnightArmor armor = MedievalKnightArmor.Heavy, bool block = false)
    {
        var score = roll + (heavy ? -1 : 0) + (block ? 1 : 0);
        if (score >= 6)
            return 0;

        var pierced = armor switch
        {
            MedievalKnightArmor.Light => 3,
            MedievalKnightArmor.Medium => 2,
            _ => 1,
        };
        if (score <= pierced)
            return bow ? 1 : 2;
        return 1;
    }

    public static int TravelRange(MedievalKnightState state, int knightId, byte action)
    {
        var range = MedievalKnight.MoveRange(action);
        if (range <= 0)
            return 0;
        if (state.Knights[knightId].Armor == MedievalKnightArmor.Light)
            range++;
        else if (action == 6 && state.Knights[knightId].Armor == MedievalKnightArmor.Heavy)
            range--;
        return range;
    }

    public static int DodgeDistance(MedievalKnightState state, int knightId)
    {
        var range = MedievalKnight.DodgeRange;
        if (state.Knights[knightId].Armor == MedievalKnightArmor.Light)
            range++;
        return range;
    }

    public static bool IsRangedShot(MedievalKnightWeapon weapon, byte action)
    {
        return weapon == MedievalKnightWeapon.Crossbow && action == 1
            || weapon == MedievalKnightWeapon.Bow && action == 2;
    }

    public static List<int> Reachable(MedievalKnightState state, int knightId, int range)
    {
        var found = new List<int>();
        if (range <= 0 || !state.Knights[knightId].Alive)
            return found;

        var size = MedievalKnight.Board * MedievalKnight.Board;
        var best = new int[size, 2];
        for (var i = 0; i < size; i++)
        {
            best[i, 0] = int.MaxValue;
            best[i, 1] = int.MaxValue;
        }

        var start = state.Knights[knightId].Cell;
        best[start, 0] = 0;
        var reached = new bool[size];
        var queue = new Queue<(int Cell, int Cost, int Parity)>();
        queue.Enqueue((start, 0, 0));
        while (queue.Count > 0)
        {
            var (cell, cost, parity) = queue.Dequeue();
            if (cost != best[cell, parity])
                continue;

            var col = MedievalKnight.Col(cell);
            var row = MedievalKnight.Row(cell);
            foreach (var (colDelta, rowDelta) in Neighbors)
            {
                var nextCol = col + colDelta;
                var nextRow = row + rowDelta;
                if (nextCol is < 0 or >= MedievalKnight.Board || nextRow is < 0 or >= MedievalKnight.Board)
                    continue;

                var next = MedievalKnight.Cell(nextCol, nextRow);
                if (KnightAt(state, next) >= 0)
                    continue;

                var diagonal = colDelta != 0 && rowDelta != 0;
                var nextParity = parity;
                var step = 1;
                if (diagonal)
                {
                    nextParity = 1 - parity;
                    if (nextParity == 0)
                        step = 2;
                }

                var nextCost = cost + step;
                if (nextCost > range || nextCost >= best[next, nextParity])
                    continue;

                best[next, nextParity] = nextCost;
                if (!reached[next])
                {
                    reached[next] = true;
                    found.Add(next);
                }

                queue.Enqueue((next, nextCost, nextParity));
            }
        }

        return found;
    }

    public static List<int> AttackCells(MedievalKnightState state, int knightId, byte action)
    {
        var found = new List<int>();
        if (!state.Knights[knightId].Alive || !MedievalKnight.IsAttack(action))
            return found;

        var weapon = state.Knights[knightId].Weapon;
        if (weapon == MedievalKnightWeapon.Bow)
            return action == 2 ? RangedCells(state, knightId) : found;
        if (weapon == MedievalKnightWeapon.Crossbow)
            return action == 1 ? RangedCells(state, knightId) : found;

        AddAdjacentEnemies(state, knightId, found);
        if (weapon == MedievalKnightWeapon.Spear)
            AddSpearReach(state, knightId, found);
        return found;
    }

    public static bool ReactionAllowed(MedievalKnightState state, MedievalKnightReaction reaction)
    {
        if (state.PendingAttacker == MedievalKnight.None || state.PendingTarget == MedievalKnight.None)
            return false;

        var attacker = state.Knights[state.PendingAttacker];
        var defender = state.Knights[state.PendingTarget];
        var ranged = IsRangedShot(attacker.Weapon, state.PendingAction);
        var archer = defender.Weapon is MedievalKnightWeapon.Bow or MedievalKnightWeapon.Crossbow;
        if (archer && reaction is MedievalKnightReaction.Parry or MedievalKnightReaction.Counter)
            return false;
        if (ranged)
        {
            if (reaction == MedievalKnightReaction.Dodge)
                return true;
            return reaction == MedievalKnightReaction.Block && (defender.Weapon == MedievalKnightWeapon.Sword || archer);
        }

        if (reaction == MedievalKnightReaction.Parry && defender.Weapon is MedievalKnightWeapon.Spear or MedievalKnightWeapon.Flail)
            return false;
        if (reaction == MedievalKnightReaction.Counter && (defender.Weapon == MedievalKnightWeapon.Flail || attacker.Weapon == MedievalKnightWeapon.Flail))
            return false;
        return true;
    }

    public static void Verify()
    {
        Expect(CompareDice(new byte[] { 6, 6, 1 }, new byte[] { 6, 5, 5 }) > 0, "more sixes win initiative");
        Expect(CompareDice(new byte[] { 6, 4 }, new byte[] { 6, 5 }) < 0, "fives break a tie of sixes");
        Expect(CompareDice(new byte[] { 3, 3 }, new byte[] { 3, 3 }) == 0, "identical pools tie");
        Expect(ArmorWounds(6, false) == 0, "a six shrugs the blow");
        Expect(ArmorWounds(6, true) == 1, "a heavy blow turns a six into a hit");
        Expect(ArmorWounds(2, true) == 2, "a heavy blow pierces a two");
        Expect(ArmorWounds(1, false) == 2, "a one pierces armor");
        Expect(ArmorWounds(1, false, true) == 1, "a bow hit does not double the wound");
        Expect(ArmorWounds(1, false) == 2, "a crossbow hit still doubles the wound");
        Expect(ArmorWounds(2, false, false, MedievalKnightArmor.Medium) == 2, "medium armor is pierced on a two");
        Expect(ArmorWounds(3, false, false, MedievalKnightArmor.Medium) == 1, "medium armor holds on a three");
        Expect(ArmorWounds(3, false, false, MedievalKnightArmor.Light) == 2, "light armor is pierced on a three");
        Expect(ArmorWounds(4, false, false, MedievalKnightArmor.Light) == 1, "light armor holds on a four");
        Expect(ArmorWounds(1, false, false, MedievalKnightArmor.Heavy, true) == 1, "a block turns a one into a single wound");
        Expect(ArmorWounds(5, false, false, MedievalKnightArmor.Heavy, true) == 0, "a block turns a five into a shrug");

        var state = new MedievalKnightState();
        state.Knights[0].Col = 0;
        state.Knights[0].Row = 0;
        Expect(Reachable(state, 0, MedievalKnight.Sprint).Contains(MedievalKnight.Cell(5, 0)), "sprint covers five cells");
        Expect(!Reachable(state, 0, MedievalKnight.Sprint).Contains(MedievalKnight.Cell(6, 0)), "sprint stops at five cells");
        Expect(Reachable(state, 0, 1).Contains(MedievalKnight.Cell(1, 1)), "the first diagonal step costs one cell");
        Expect(!Reachable(state, 0, 2).Contains(MedievalKnight.Cell(2, 2)), "the second diagonal step costs two cells");
        Expect(Reachable(state, 0, 3).Contains(MedievalKnight.Cell(2, 2)), "two diagonal steps cost three cells");
        Expect(TravelRange(state, 0, 6) == 4, "heavy armor shortens a sprint by one cell");
        state.Knights[0].Armor = MedievalKnightArmor.Medium;
        Expect(TravelRange(state, 0, 6) == 5, "medium armor keeps the sprint");
        state.Knights[0].Armor = MedievalKnightArmor.Light;
        Expect(TravelRange(state, 0, 6) == 6, "light armor lengthens a sprint");

        var shot = new MedievalKnightState();
        shot.Knights[6].Col = 11;
        shot.Knights[6].Row = 5;
        shot.Knights[6].Weapon = MedievalKnightWeapon.Crossbow;
        shot.Knights[7].Col = 11;
        shot.Knights[7].Row = 4;
        shot.Knights[7].Weapon = MedievalKnightWeapon.Crossbow;
        shot.Knights[8].Col = 11;
        shot.Knights[8].Row = 6;
        shot.Knights[8].Weapon = MedievalKnightWeapon.Crossbow;
        shot.Knights[0].Col = 9;
        shot.Knights[0].Row = 5;
        Expect(AttackCells(shot, 6, 1).Contains(MedievalKnight.Cell(9, 5)), "a crossbow shoots across one empty cell");
        shot.Knights[0].Col = 10;
        Expect(!AttackCells(shot, 6, 1).Contains(MedievalKnight.Cell(10, 5)), "a crossbow cannot shoot a knight in base contact");
        shot.Knights[0].Col = 10;
        shot.Knights[0].Row = 4;
        Expect(!AttackCells(shot, 6, 1).Contains(MedievalKnight.Cell(10, 4)), "a crossbow cannot shoot a diagonally adjacent knight");
        shot.Knights[0].Row = 5;
        shot.Knights[0].Col = 8;
        shot.Knights[0].Row = 7;
        Expect(AttackCells(shot, 6, 1).Contains(MedievalKnight.Cell(8, 7)), "a crossbow shoots off the orthogonal and diagonal lines");
        shot.Knights[9].Col = 10;
        shot.Knights[9].Row = 5;
        shot.Knights[0].Col = 9;
        shot.Knights[0].Row = 5;
        Expect(!AttackCells(shot, 6, 1).Contains(MedievalKnight.Cell(9, 5)), "a knight standing on the line blocks the shot");
    }

    private static bool Roll(MedievalKnightState state)
    {
        if (state.Phase is not (MedievalKnightPhase.OpeningRoll or MedievalKnightPhase.RoundRoll) || state.Rolled(state.Turn))
            return false;

        var dice = state.Phase == MedievalKnightPhase.RoundRoll ? state.Dice(state.Turn) : state.Shown(state.Turn);
        dice.Clear();
        var count = state.Phase == MedievalKnightPhase.OpeningRoll
            ? MedievalKnight.PerSide + 1
            : Alive(state, state.Turn) + 1;
        for (var i = 0; i < count; i++)
            dice.Add((byte)IoCManager.Resolve<IRobustRandom>().Next(1, 7));
        SortDice(dice);

        if (state.Phase == MedievalKnightPhase.RoundRoll)
        {
            state.Shown(state.Turn).Clear();
            state.Shown(state.Turn).AddRange(dice);
        }

        state.SetRolled(state.Turn, true);
        state.LastKind = 1;
        state.LastA = state.Turn;
        Cue(state, MedievalKnightSound.Dice);
        if (!state.BlueRolled || !state.RedRolled)
        {
            state.Turn = (byte)(state.Turn == 0 ? 1 : 0);
            return true;
        }

        var comparison = CompareDice(state.BlueShown, state.RedShown);
        if (comparison == 0)
        {
            ClearRolls(state);
            state.Turn = 0;
            state.LastKind = 2;
            return true;
        }

        var winner = (byte)(comparison > 0 ? 0 : 1);
        state.Initiative = winner;
        state.Turn = winner;
        state.PassStreak = 0;
        state.LastKind = 3;
        state.LastA = winner;
        if (state.Phase == MedievalKnightPhase.OpeningRoll)
        {
            state.Phase = MedievalKnightPhase.Deploy;
            state.BlueDice.Clear();
            state.RedDice.Clear();
            return true;
        }

        state.Phase = MedievalKnightPhase.ChooseAction;
        state.Step = 6;
        SkipEmptySteps(state);
        return true;
    }

    private static bool Place(MedievalKnightState state, int cell, MedievalKnightWeapon actionWeapon, MedievalKnightArmor actionArmor)
    {
        if (state.Phase != MedievalKnightPhase.Deploy || cell < 0 || cell >= MedievalKnight.Board * MedievalKnight.Board)
            return false;

        var col = MedievalKnight.Col(cell);
        if (state.Turn == 0 && col != 0 || state.Turn == 1 && col != MedievalKnight.Board - 1)
            return false;
        if (KnightAt(state, cell) >= 0)
            return false;

        var id = NextUnplaced(state, state.Turn);
        if (id < 0)
            return false;

        if (actionWeapon > MedievalKnightWeapon.Bow || actionArmor > MedievalKnightArmor.Light)
            return false;
        if (actionArmor == MedievalKnightArmor.Heavy && actionWeapon is MedievalKnightWeapon.Bow or MedievalKnightWeapon.Crossbow)
            return false;

        state.Knights[id].Col = (byte)col;
        state.Knights[id].Row = (byte)MedievalKnight.Row(cell);
        state.Knights[id].Weapon = actionWeapon;
        state.Knights[id].Armor = actionArmor;
        state.Placed++;
        Cue(state, MedievalKnightSound.Place);
        state.Turn ^= 1;
        if (state.Placed < MedievalKnight.PerSide * 2)
            return true;

        ClearRolls(state);
        state.Phase = MedievalKnightPhase.RoundRoll;
        state.Turn = 0;
        state.Round = 1;
        return true;
    }

    private static bool UseDie(MedievalKnightState state, int index)
    {
        if (state.Phase != MedievalKnightPhase.ChooseAction)
            return false;

        var dice = state.Dice(state.Turn);
        if (index < 0 || index >= dice.Count || dice[index] != state.Step)
            return false;
        if (!AnyKnightCanAct(state, state.Turn, dice[index]))
            return false;

        state.PendingAction = dice[index];
        dice.RemoveAt(index);
        state.Phase = MedievalKnightPhase.ChooseKnight;
        state.PassStreak = 0;
        Cue(state, MedievalKnightSound.Select);
        return true;
    }

    private static bool Downgrade(MedievalKnightState state, int index, int value)
    {
        if (state.Phase != MedievalKnightPhase.ChooseAction)
            return false;

        var dice = state.Dice(state.Turn);
        if (index < 0 || index >= dice.Count || value < 1 || value >= dice[index])
            return false;

        dice[index] = (byte)value;
        SortDice(dice);
        state.PassStreak = 0;
        state.Turn ^= 1;
        state.LastKind = 4;
        state.LastA = (byte)value;
        Cue(state, MedievalKnightSound.Dice);
        SkipEmptySteps(state);
        return true;
    }

    private static bool Pass(MedievalKnightState state)
    {
        if (state.Phase != MedievalKnightPhase.ChooseAction)
            return false;

        state.PassStreak++;
        Cue(state, MedievalKnightSound.Pass);
        if (state.PassStreak >= 2)
        {
            AdvanceStep(state);
            SkipEmptySteps(state);
            return true;
        }

        state.Turn ^= 1;
        SkipEmptySteps(state);
        return true;
    }

    private static bool ChooseKnight(MedievalKnightState state, int knightId)
    {
        if (state.Phase != MedievalKnightPhase.ChooseKnight || !Owns(state.Turn, knightId) || !state.Knights[knightId].Alive)
            return false;
        if (!KnightCanAct(state, knightId, state.PendingAction))
            return false;

        state.SelectedKnight = (byte)knightId;
        state.Phase = MedievalKnightPhase.ChooseTarget;
        Cue(state, MedievalKnightSound.Select);
        return true;
    }

    private static bool Move(MedievalKnightState state, int cell)
    {
        if (state.Phase != MedievalKnightPhase.ChooseTarget || MedievalKnight.IsAttack(state.PendingAction))
            return false;

        var knightId = state.SelectedKnight;
        if (knightId == MedievalKnight.None || !Reachable(state, knightId, TravelRange(state, knightId, state.PendingAction)).Contains(cell))
            return false;

        var knight = state.Knights[knightId];
        knight.Col = (byte)MedievalKnight.Col(cell);
        knight.Row = (byte)MedievalKnight.Row(cell);
        if (state.PendingAction == 6)
            Gain(ref knight, 2);
        else if (state.PendingAction == 5)
            Gain(ref knight, 1);
        state.Knights[knightId] = knight;
        Cue(state, MedievalKnightSound.Move);
        FinishAction(state);
        return true;
    }

    private static bool Attack(MedievalKnightState state, int cell, int momentum)
    {
        if (state.Phase != MedievalKnightPhase.ChooseTarget || !MedievalKnight.IsAttack(state.PendingAction))
            return false;

        var attacker = state.SelectedKnight;
        if (attacker == MedievalKnight.None || !AttackCells(state, attacker, state.PendingAction).Contains(cell))
            return false;

        var knight = state.Knights[attacker];
        var ranged = IsRangedShot(knight.Weapon, state.PendingAction);
        if (ranged)
            momentum = 0;
        else if (momentum < 0 || momentum > knight.Momentum)
            return false;

        if (!ranged)
        {
            knight.Momentum -= (byte)momentum;
            state.Knights[attacker] = knight;
        }

        state.PendingAttacker = attacker;
        state.PendingTarget = (byte)KnightAt(state, cell);
        state.PendingMomentum = (byte)momentum;
        state.Phase = MedievalKnightPhase.ChooseReaction;
        state.Turn = (byte)(state.Turn == 0 ? 1 : 0);
        if (state.PendingTarget == MedievalKnight.None)
            return false;

        Cue(state, WeaponSound(state.Knights[attacker].Weapon));
        return true;
    }

    private static bool React(MedievalKnightState state, MedievalKnightReaction reaction)
    {
        if (state.Phase != MedievalKnightPhase.ChooseReaction || !ReactionAllowed(state, reaction))
            return false;

        var attackerWeapon = state.Knights[state.PendingAttacker].Weapon;
        var ranged = IsRangedShot(attackerWeapon, state.PendingAction);
        var bonus = attackerWeapon == MedievalKnightWeapon.Axe && state.PendingAction == 1 ? 1
            : attackerWeapon == MedievalKnightWeapon.Flail && state.PendingAction == 2 ? 1
            : 0;
        var rng = IoCManager.Resolve<IRobustRandom>();
        var attack = rng.Next(1, 7) + state.PendingMomentum + bonus;
        var attacker = state.Knights[state.PendingAttacker];
        var defenderId = state.PendingTarget;
        var defender = state.Knights[defenderId];
        var defense = rng.Next(1, 7);
        if (reaction == MedievalKnightReaction.Block)
            defense++;
        else if (reaction == MedievalKnightReaction.Dodge && defender.Armor is MedievalKnightArmor.Medium or MedievalKnightArmor.Light)
            defense++;
        var heavy = state.PendingAction == 1 && !ranged;
        state.LastA = (byte)Math.Min(255, attack);
        state.LastB = (byte)defense;
        state.LastC = 0;
        state.LastD = 0;

        if (attack >= defense)
        {
            if (!ranged)
            {
                Gain(ref attacker, 1);
                state.Knights[state.PendingAttacker] = attacker;
            }
            if (state.PendingAction == 4)
            {
                state.LastKind = 5;
                Cue(state, MedievalKnightSound.Bash);
                Push(state, state.PendingAttacker, defenderId);
            }
            else
            {
                var armor = rng.Next(1, 7);
                var wounds = ArmorWounds(armor, heavy, attackerWeapon == MedievalKnightWeapon.Bow, defender.Armor, reaction == MedievalKnightReaction.Block);
                state.LastKind = 6;
                state.LastC = (byte)armor;
                state.LastD = (byte)wounds;
                Cue(state, MedievalKnightSound.Hit);
                Hurt(state, defenderId, wounds);
            }
        }
        else
        {
            if (!ranged)
                Gain(ref defender, 1);
            state.LastKind = 7;
            state.LastC = (byte)reaction;
            Cue(state, reaction switch
            {
                MedievalKnightReaction.Block => MedievalKnightSound.Block,
                MedievalKnightReaction.Dodge => MedievalKnightSound.Dodge,
                MedievalKnightReaction.Parry => MedievalKnightSound.Parry,
                _ => MedievalKnightSound.Counter,
            });
            if (!ranged && reaction == MedievalKnightReaction.Parry)
                Gain(ref defender, 1);
            state.Knights[defenderId] = defender;
            if (reaction == MedievalKnightReaction.Counter)
            {
                var armor = rng.Next(1, 7);
                var wounds = ArmorWounds(armor, false, false, attacker.Armor);
                state.LastD = (byte)wounds;
                Hurt(state, state.PendingAttacker, wounds);
            }
            else if (reaction == MedievalKnightReaction.Dodge && state.Knights[defenderId].Alive &&
                     Reachable(state, defenderId, DodgeDistance(state, defenderId)).Count > 0)
            {
                state.Phase = MedievalKnightPhase.ChooseDodge;
                state.Turn = (byte)(defenderId < MedievalKnight.PerSide ? 0 : 1);
                CheckVictory(state);
                return true;
            }
        }

        CheckVictory(state);
        if (state.Phase != MedievalKnightPhase.GameOver)
            FinishAction(state);
        return true;
    }

    private static bool Dodge(MedievalKnightState state, int cell)
    {
        if (state.Phase != MedievalKnightPhase.ChooseDodge)
            return false;

        var defender = state.PendingTarget;
        if (!Reachable(state, defender, DodgeDistance(state, defender)).Contains(cell))
            return false;

        var knight = state.Knights[defender];
        knight.Col = (byte)MedievalKnight.Col(cell);
        knight.Row = (byte)MedievalKnight.Row(cell);
        state.Knights[defender] = knight;
        Cue(state, MedievalKnightSound.Move);
        FinishAction(state);
        return true;
    }

    private static void FinishAction(MedievalKnightState state)
    {
        var next = (byte)(Owner(state.PendingAttacker == MedievalKnight.None ? state.SelectedKnight : state.PendingAttacker) == 0 ? 1 : 0);
        if (state.PendingAttacker != MedievalKnight.None)
            next = (byte)(Owner(state.PendingAttacker) == 0 ? 1 : 0);
        else if (state.SelectedKnight != MedievalKnight.None)
            next = (byte)(Owner(state.SelectedKnight) == 0 ? 1 : 0);

        state.SelectedKnight = MedievalKnight.None;
        state.PendingAction = 0;
        state.PendingAttacker = MedievalKnight.None;
        state.PendingTarget = MedievalKnight.None;
        state.PendingMomentum = 0;
        state.PassStreak = 0;
        state.Phase = MedievalKnightPhase.ChooseAction;
        state.Turn = next;
        SkipEmptySteps(state);
    }

    private static bool AdvanceStep(MedievalKnightState state)
    {
        if (state.Step <= 1)
        {
            ClearRolls(state);
            state.Phase = MedievalKnightPhase.RoundRoll;
            state.Turn = 0;
            state.Round++;
            state.PassStreak = 0;
            if (Alive(state, 0) == 0 || Alive(state, 1) == 0)
                CheckVictory(state);
            return true;
        }

        state.Step--;
        state.PassStreak = 0;
        state.Turn = state.Initiative;
        return true;
    }

    private static void SkipEmptySteps(MedievalKnightState state)
    {
        while (state.Phase == MedievalKnightPhase.ChooseAction && !EitherHasFace(state, state.Step))
            AdvanceStep(state);
    }

    private static bool EitherHasFace(MedievalKnightState state, byte face)
    {
        return state.BlueDice.Contains(face) || state.RedDice.Contains(face);
    }

    private static void Push(MedievalKnightState state, int attackerId, int defenderId)
    {
        var attacker = state.Knights[attackerId];
        var defender = state.Knights[defenderId];
        var colDelta = Math.Sign(defender.Col - attacker.Col);
        var rowDelta = Math.Sign(defender.Row - attacker.Row);
        var col = defender.Col + colDelta;
        var row = defender.Row + rowDelta;
        if (col < 0 || row < 0 || col >= MedievalKnight.Board || row >= MedievalKnight.Board)
        {
            Hurt(state, defenderId, MedievalKnight.MaxHp);
            return;
        }

        if (KnightAt(state, MedievalKnight.Cell(col, row)) >= 0)
            return;

        defender.Col = (byte)col;
        defender.Row = (byte)row;
        state.Knights[defenderId] = defender;
    }

    private static void Hurt(MedievalKnightState state, int knightId, int wounds)
    {
        if (wounds <= 0 || !state.Knights[knightId].Alive)
            return;

        var knight = state.Knights[knightId];
        knight.Wounds = (byte)Math.Min(MedievalKnight.MaxHp, knight.Wounds + wounds);
        state.Knights[knightId] = knight;
    }

    private static void CheckVictory(MedievalKnightState state)
    {
        var blue = Alive(state, 0);
        var red = Alive(state, 1);
        if (blue > 0 && red > 0)
            return;

        state.Phase = MedievalKnightPhase.GameOver;
        state.Winner = blue == red ? MedievalKnight.None : blue > 0 ? (byte)0 : (byte)1;
    }

    private static void Gain(ref MedievalKnightPiece knight, int amount)
    {
        knight.Momentum = (byte)Math.Min(MedievalKnight.MaxMomentum, knight.Momentum + amount);
    }

    private static bool AnyKnightCanAct(MedievalKnightState state, int seat, byte action)
    {
        var start = seat * MedievalKnight.PerSide;
        for (var i = start; i < start + MedievalKnight.PerSide; i++)
        {
            if (KnightCanAct(state, i, action))
                return true;
        }

        return false;
    }

    private static bool KnightCanAct(MedievalKnightState state, int knightId, byte action)
    {
        if (!state.Knights[knightId].Alive)
            return false;

        return MedievalKnight.IsAttack(action)
            ? AttackCells(state, knightId, action).Count > 0
            : Reachable(state, knightId, TravelRange(state, knightId, action)).Count > 0;
    }

    private static int Alive(MedievalKnightState state, int seat)
    {
        var count = 0;
        var start = seat * MedievalKnight.PerSide;
        for (var i = start; i < start + MedievalKnight.PerSide; i++)
        {
            if (state.Knights[i].Alive)
                count++;
        }

        return count;
    }

    private static int NextUnplaced(MedievalKnightState state, int seat)
    {
        var start = seat * MedievalKnight.PerSide;
        for (var i = start; i < start + MedievalKnight.PerSide; i++)
        {
            if (!state.Knights[i].Placed)
                return i;
        }

        return -1;
    }

    public static int KnightAt(MedievalKnightState state, int cell)
    {
        for (var i = 0; i < state.Knights.Length; i++)
        {
            if (state.Knights[i].Alive && state.Knights[i].Cell == cell)
                return i;
        }

        return -1;
    }

    private static void AddAdjacentEnemies(MedievalKnightState state, int knightId, List<int> found)
    {
        var owner = Owner(knightId);
        foreach (var cell in NeighborCells(state.Knights[knightId].Cell))
        {
            var other = KnightAt(state, cell);
            if (other >= 0 && Owner(other) != owner && !found.Contains(cell))
                found.Add(cell);
        }
    }

    private static void AddSpearReach(MedievalKnightState state, int knightId, List<int> found)
    {
        var owner = Owner(knightId);
        var col = state.Knights[knightId].Col;
        var row = state.Knights[knightId].Row;
        foreach (var (colDelta, rowDelta) in Neighbors)
        {
            var midCol = col + colDelta;
            var midRow = row + rowDelta;
            var farCol = col + colDelta * 2;
            var farRow = row + rowDelta * 2;
            if (farCol is < 0 or >= MedievalKnight.Board || farRow is < 0 or >= MedievalKnight.Board)
                continue;

            var far = MedievalKnight.Cell(farCol, farRow);
            var target = KnightAt(state, far);
            if (target < 0 || Owner(target) == owner || found.Contains(far))
                continue;

            var between = KnightAt(state, MedievalKnight.Cell(midCol, midRow));
            if (between < 0 || Owner(between) == owner)
                found.Add(far);
        }
    }

    private static List<int> RangedCells(MedievalKnightState state, int knightId)
    {
        var found = new List<int>();
        var origin = state.Knights[knightId].Cell;
        for (var cell = 0; cell < MedievalKnight.Board * MedievalKnight.Board; cell++)
        {
            var target = KnightAt(state, cell);
            if (target < 0 || Owner(target) == Owner(knightId) || InContact(origin, cell) || !ClearBetween(state, origin, cell))
                continue;
            found.Add(cell);
        }

        return found;
    }

    private static bool InContact(int from, int to)
    {
        var col = Math.Abs(MedievalKnight.Col(to) - MedievalKnight.Col(from));
        var row = Math.Abs(MedievalKnight.Row(to) - MedievalKnight.Row(from));
        return col <= 1 && row <= 1;
    }

    private static bool ClearBetween(MedievalKnightState state, int from, int to)
    {
        var x = MedievalKnight.Col(from);
        var y = MedievalKnight.Row(from);
        var x1 = MedievalKnight.Col(to);
        var y1 = MedievalKnight.Row(to);
        var dx = Math.Abs(x1 - x);
        var dy = Math.Abs(y1 - y);
        var sx = x < x1 ? 1 : -1;
        var sy = y < y1 ? 1 : -1;
        var err = dx - dy;
        var guard = dx + dy + 1;
        while ((x != x1 || y != y1) && guard-- > 0)
        {
            var doubled = err * 2;
            if (doubled > -dy)
            {
                err -= dy;
                x += sx;
            }
            else
            {
                err += dx;
                y += sy;
            }

            if (x == x1 && y == y1)
                return true;
            if (KnightAt(state, MedievalKnight.Cell(x, y)) >= 0)
                return false;
        }

        return x == x1 && y == y1;
    }

    private static IEnumerable<int> NeighborCells(int cell)
    {
        var col = MedievalKnight.Col(cell);
        var row = MedievalKnight.Row(cell);
        foreach (var (colDelta, rowDelta) in Neighbors)
        {
            var nextCol = col + colDelta;
            var nextRow = row + rowDelta;
            if (nextCol is >= 0 and < MedievalKnight.Board && nextRow is >= 0 and < MedievalKnight.Board)
                yield return MedievalKnight.Cell(nextCol, nextRow);
        }
    }

    private static bool Owns(int seat, int knightId)
    {
        return knightId >= 0 && knightId < 12 && Owner(knightId) == seat;
    }

    private static int Owner(int knightId) => knightId < MedievalKnight.PerSide ? 0 : 1;

    private static void SortDice(List<byte> dice)
    {
        dice.Sort(static (left, right) => right.CompareTo(left));
    }

    private static int CountFace(IReadOnlyList<byte> dice, int face)
    {
        var count = 0;
        foreach (var die in dice)
        {
            if (die == face)
                count++;
        }

        return count;
    }

    private static void ClearRolls(MedievalKnightState state)
    {
        state.BlueRolled = false;
        state.RedRolled = false;
        state.BlueDice.Clear();
        state.RedDice.Clear();
        state.BlueShown.Clear();
        state.RedShown.Clear();
    }

    private static void Write(MedievalBoardGameSnapshot session, MedievalKnightState state)
    {
        session.Data = MedievalKnightCodec.Write(state);
        session.TurnSeat = state.Turn;
        session.WinnerSeat = state.Winner == MedievalKnight.None ? -1 : state.Winner;
        session.Outcome = state.Phase != MedievalKnightPhase.GameOver
            ? MedievalBoardGameOutcome.Playing
            : state.Winner == MedievalKnight.None ? MedievalBoardGameOutcome.Draw : MedievalBoardGameOutcome.Win;
    }

    private static void Cue(MedievalKnightState state, MedievalKnightSound sound)
    {
        state.SoundCue = (byte)sound;
        state.SoundSerial++;
    }

    private static MedievalKnightSound WeaponSound(MedievalKnightWeapon weapon)
    {
        return weapon switch
        {
            MedievalKnightWeapon.Axe => MedievalKnightSound.Axe,
            MedievalKnightWeapon.Spear => MedievalKnightSound.Spear,
            MedievalKnightWeapon.Flail => MedievalKnightSound.Flail,
            MedievalKnightWeapon.Bow => MedievalKnightSound.Bow,
            MedievalKnightWeapon.Crossbow => MedievalKnightSound.Crossbow,
            _ => MedievalKnightSound.Sword,
        };
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Knight battle: " + message);
    }
}

public sealed class MedievalKnightGameSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        MedievalBoardGameRulesRegistry.Register(MedievalKnightRules.Instance);
        MedievalKnightRules.Verify();
    }
}
