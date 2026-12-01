using System;
using System.Collections.Generic;

namespace DiceNote
{
    internal enum MatchEnd { None, RoundLimit, NoMoves, Surrender, Disconnected }
    internal enum Move { SelectDie, Claim, Reclaim, Pass, Surrender }

    [Serializable]
    internal sealed class MatchState
    {
        public RuleValues Config;
        public int[] Board;
        public int[] Dice;
        public int[] Used = new int[2];
        public int[] Reclaims;
        public int[] Scores;
        public int EmptyCount;
        public int Round = 1;
        public int Turn;
        public int First;
        public int InitialFirst;
        public int SelectedDie = -1;
        public bool Rolling;
        public double Deadline;
        public MatchEnd End;
        public int Winner = -1;

        public int Actor => First ^ (Turn % 2);
        public int TurnId => (Round - 1) * Config.TurnsPerRound + Turn;
        public bool HasDie(int player, int slot) =>
            !Rolling && slot >= 0 && slot < Dice.Length && Dice[slot] > 0 && (Used[player] & (1 << slot)) == 0;
    }

    internal static class TerritoryRules
    {
        internal static bool IsEmpty(MatchState state, int cell) =>
            cell >= 0 && cell < state.Board.Length && state.Board[cell] == 0;

        internal static bool IsAdjacent(int side, int first, int second) =>
            Math.Abs(first % side - second % side) + Math.Abs(first / side - second / side) == 1;

        internal static bool BordersOwner(MatchState state, int player, int cell)
        {
            int side = state.Config.Side;
            int x = cell % side;
            int y = cell / side;
            int owner = player + 1;
            return (x > 0 && state.Board[cell - 1] == owner) ||
                   (x < side - 1 && state.Board[cell + 1] == owner) ||
                   (y > 0 && state.Board[cell - side] == owner) ||
                   (y < side - 1 && state.Board[cell + side] == owner);
        }

        internal static bool CanExpand(MatchState state, int player)
        {
            for (int cell = 0; cell < state.Board.Length; cell++)
                if (IsEmpty(state, cell) && BordersOwner(state, player, cell))
                    return true;
            return false;
        }

        internal static bool CanReclaim(MatchState state, int player) =>
            state.Reclaims[player] > 0 && state.EmptyCount > 0 &&
            !CanExpand(state, player);

        internal static int ReclaimCount(MatchState state) => Math.Min(state.Config.ReclaimCells, state.EmptyCount);

        internal static bool IsReclaimSelection(MatchState state, IReadOnlyList<int> cells)
        {
            if (cells.Count != ReclaimCount(state))
                return false;
            for (int i = 0; i < cells.Count; i++)
            {
                if (!IsEmpty(state, cells[i]))
                    return false;
                for (int j = 0; j < i; j++)
                    if (cells[i] == cells[j])
                        return false;
            }
            return true;
        }

        internal static bool IsConnected(MatchState state, int player, IReadOnlyList<int> cells)
        {
            if (cells.Count == 0 || cells.Count > 6)
                return false;

            int reached = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                if (!IsEmpty(state, cells[i]))
                    return false;
                for (int j = 0; j < i; j++)
                    if (cells[i] == cells[j])
                        return false;
                if (BordersOwner(state, player, cells[i]))
                    reached |= 1 << i;
            }

            int previous;
            do
            {
                previous = reached;
                for (int i = 0; i < cells.Count; i++)
                {
                    if ((previous & (1 << i)) == 0)
                        continue;
                    for (int j = 0; j < cells.Count; j++)
                        if (IsAdjacent(state.Config.Side, cells[i], cells[j]))
                            reached |= 1 << j;
                }
            } while (previous != reached);

            return reached == (1 << cells.Count) - 1;
        }
    }

    internal sealed class MatchRules
    {
        internal MatchState State { get; }

        internal MatchRules(RuleValues config, Random random)
        {
            int startCells = config.StartSize * config.StartSize;
            int startScore = startCells * config.PointsPerCell;
            State = new MatchState
            {
                Config = config,
                Board = new int[config.CellCount],
                Dice = new int[config.DicePerRound],
                Reclaims = new[] { config.ReclaimUses, config.ReclaimUses },
                Scores = new[] { startScore, startScore },
                EmptyCount = config.CellCount - startCells * 2
            };
            for (int y = config.StartY; y < config.StartY + config.StartSize; y++)
                for (int x = config.StartX; x < config.StartX + config.StartSize; x++)
                {
                    int cell = y * config.Side + x;
                    State.Board[cell] = 1;
                    State.Board[config.CellCount - 1 - cell] = 2;
                }

            State.First = State.InitialFirst = random.Next(2);
            PrepareRoll();
        }

        internal void AcceptRoll(int[] dice, double now)
        {
            if (!State.Rolling || State.End != MatchEnd.None || dice.Length != State.Dice.Length)
                return;
            foreach (int value in dice)
                if (value < 1 || value > 6)
                    return;
            Array.Copy(dice, State.Dice, dice.Length);
            State.Rolling = false;
            State.Deadline = now + State.Config.TurnSeconds;
            if (!CanEverAct(State.Actor))
                ConsumeTurn(now);
        }

        internal bool Request(int player, int turnId, Move move, int slot, int[] cells, double now)
        {
            if (State.End != MatchEnd.None)
                return false;
            if (move == Move.Surrender)
            {
                Finish(MatchEnd.Surrender, 1 - player);
                return true;
            }
            if (State.Rolling || turnId != State.TurnId || State.Actor != player || now >= State.Deadline)
                return false;

            switch (move)
            {
                case Move.SelectDie:
                    if (slot != -1 && !State.HasDie(player, slot))
                        return false;
                    State.SelectedDie = slot;
                    return true;
                case Move.Pass:
                    ConsumeTurn(now);
                    return true;
                case Move.Claim:
                    if (!State.HasDie(player, slot) || slot != State.SelectedDie ||
                        cells.Length > State.Dice[slot] || !TerritoryRules.IsConnected(State, player, cells))
                        return false;
                    break;
                case Move.Reclaim:
                    if (!State.HasDie(player, slot) || slot != State.SelectedDie ||
                        !TerritoryRules.CanReclaim(State, player) || !TerritoryRules.IsReclaimSelection(State, cells))
                        return false;
                    State.Reclaims[player]--;
                    break;
                default:
                    return false;
            }

            foreach (int cell in cells)
                State.Board[cell] = player + 1;
            State.EmptyCount -= cells.Length;
            State.Scores[player] += cells.Length * State.Config.PointsPerCell;
            ConsumeTurn(now);
            return true;
        }

        internal bool Tick(double now)
        {
            if (State.End != MatchEnd.None || State.Rolling || now < State.Deadline)
                return false;
            ConsumeTurn(now);
            return true;
        }

        internal void Disconnect()
        {
            if (State.End == MatchEnd.None)
                Finish(MatchEnd.Disconnected, -1);
        }

        private void ConsumeTurn(double now)
        {
            ConsumeDie();
            if (!CanEverAct(0) && !CanEverAct(1))
            {
                FinishByScore(MatchEnd.NoMoves);
                return;
            }

            while (Advance(now))
            {
                if (CanEverAct(State.Actor))
                    return;
                ConsumeDie();
            }
        }

        private void ConsumeDie()
        {
            int actor = State.Actor;
            int slot = State.SelectedDie;
            if (!State.HasDie(actor, slot))
            {
                slot = -1;
                for (int i = 0; i < State.Dice.Length; i++)
                    if (State.HasDie(actor, i) && (slot == -1 || State.Dice[i] < State.Dice[slot]))
                        slot = i;
            }
            if (slot >= 0)
                State.Used[actor] |= 1 << slot;
            State.SelectedDie = -1;
        }

        private bool Advance(double now)
        {
            if (State.Turn == State.Config.TurnsPerRound - 1)
            {
                if (State.Round == State.Config.MaxRounds)
                {
                    FinishByScore(MatchEnd.RoundLimit);
                    return false;
                }
                State.Round++;
                State.Turn = 0;
                State.First = 1 - State.First;
                PrepareRoll();
                return false;
            }
            State.Turn++;
            State.Deadline = now + State.Config.TurnSeconds;
            return true;
        }

        private bool CanEverAct(int player) =>
            TerritoryRules.CanExpand(State, player) ||
            (State.Reclaims[player] > 0 && State.EmptyCount > 0);

        private void PrepareRoll()
        {
            State.Rolling = true;
            State.Deadline = 0;
            Array.Clear(State.Dice, 0, State.Dice.Length);
            Array.Clear(State.Used, 0, State.Used.Length);
        }

        private void FinishByScore(MatchEnd end)
        {
            int comparison = State.Scores[0].CompareTo(State.Scores[1]);
            Finish(end, comparison > 0 ? 0 : comparison < 0 ? 1 : -1);
        }

        private void Finish(MatchEnd end, int winner)
        {
            State.End = end;
            State.Winner = winner;
            State.SelectedDie = -1;
            State.Rolling = false;
        }
    }
}
