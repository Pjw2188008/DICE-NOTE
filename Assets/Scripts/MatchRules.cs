using System;
using System.Collections.Generic;
using System.Linq;

namespace DiceNote
{
    internal enum MatchEnd { None, RoundLimit, NoMoves, Surrender, Disconnected }
    internal enum Move { SelectDie, Claim, Reclaim, Pass, Surrender, DraftPick, Activate, CancelDice, CancelAction }

    [Serializable]
    internal sealed class MatchState
    {
        internal const int InventorySlots = 4;
        public RuleValues Config;
        public AugmentData[] Catalog;
        public int[] Board, History, Protection;
        public int[] Dice;
        public int[] Used = new int[2];
        public int[] Reclaims, Scores, Territory, BasicScores, BonusScores;
        public int[] Owned = Enumerable.Repeat(-1, 2 * InventorySlots).ToArray();
        public int[] Uses = new int[2 * InventorySlots];
        public int[] Carry = new int[2];
        public int[] Candidates;
        public int ReadyMask;
        public int EmptyCount;
        public int Round = 1;
        public int Turn, First, InitialFirst;
        public int SelectedDie = -1;
        public int DiceAugment = -1;
        public int ActionAugment = -1;
        public int CopySource = -1;
        public bool DiceLocked;
        public bool Rolling, Drafting;
        public int RerollSlot = -1;
        public double Deadline;
        public MatchEnd End;
        public int Winner = -1;

        public int Actor => First ^ (Turn % 2);
        public int TurnId => (Round - 1) * Config.TurnsPerRound + Turn;
        internal int FlatSlot(int player, int slot) => player * Config.DicePerRound + slot;
        internal int Die(int player, int slot) => Dice[FlatSlot(player, slot)];
        internal bool HasDie(int player, int slot) => !Rolling && !Drafting &&
            slot >= 0 && slot < Config.DicePerRound && Die(player, slot) > 0 && (Used[player] & (1 << slot)) == 0;
        internal int UsesLeft(int player, int slot) => Uses[player * InventorySlots + slot];
        internal AugmentData Inventory(int player, int slot)
        {
            if (slot < 0 || slot >= InventorySlots)
                return null;
            int index = Owned[player * InventorySlots + slot];
            return index < 0 ? null : Catalog[index];
        }
        internal AugmentData ActiveDice => DiceLocked ? null : Inventory(Actor, DiceAugment);
        internal AugmentData ActiveAction => Inventory(Actor, ActionAugment);
        internal bool Ready(int player) => (ReadyMask & (1 << player)) != 0;
        internal bool IsProtected(int cell) => Protection[cell] >= Round;
        internal bool IsProtected(int cell, int duration) => Protection[cell] >= (duration == 0 ? int.MaxValue : Round + duration);
    }

    internal static class TerritoryRules
    {
        internal static bool InBounds(MatchState state, int cell) => cell >= 0 && cell < state.Board.Length;
        internal static bool IsEmpty(MatchState state, int cell) => InBounds(state, cell) && state.Board[cell] == 0;
        internal static bool IsAdjacent(int side, int first, int second) =>
            Math.Abs(first % side - second % side) + Math.Abs(first / side - second / side) == 1;

        internal static IEnumerable<int> Neighbours(MatchState state, int cell)
        {
            int side = state.Config.Side;
            int x = cell % side, y = cell / side;
            if (x > 0) yield return cell - 1;
            if (x < side - 1) yield return cell + 1;
            if (y > 0) yield return cell - side;
            if (y < side - 1) yield return cell + side;
        }

        internal static bool BordersOwner(MatchState state, int player, int cell)
        {
            int side = state.Config.Side;
            int x = cell % side, y = cell / side, owner = player + 1;
            return (x > 0 && state.Board[cell - 1] == owner) ||
                (x < side - 1 && state.Board[cell + 1] == owner) ||
                (y > 0 && state.Board[cell - side] == owner) ||
                (y < side - 1 && state.Board[cell + side] == owner);
        }

        internal static bool DiagonalOwner(MatchState state, int player, int cell)
        {
            int side = state.Config.Side;
            int x = cell % side, y = cell / side, owner = player + 1;
            for (int dx = -1; dx <= 1; dx += 2)
                for (int dy = -1; dy <= 1; dy += 2)
                    if (x + dx >= 0 && x + dx < side && y + dy >= 0 && y + dy < side &&
                        state.Board[(y + dy) * side + x + dx] == owner)
                        return true;
            return false;
        }

        internal static bool CanExpand(MatchState state, int player)
        {
            for (int cell = 0; cell < state.Board.Length; cell++)
                if (state.Board[cell] == 0 && BordersOwner(state, player, cell))
                    return true;
            return false;
        }

        internal static bool IsConnected(MatchState state, int player, IReadOnlyList<int> cells,
            bool diagonal = false, int root = -1, int bridge = -1)
        {
            if (cells.Count == 0 || cells.Count > RuleValues.MaxTargets)
                return false;
            int reached = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                int cell = cells[i];
                if (!IsEmpty(state, cell))
                    return false;
                for (int j = 0; j < i; j++)
                    if (cells[j] == cell)
                        return false;
                if (root >= 0 ? cell == root : BordersOwner(state, player, cell) ||
                    (i == 0 && diagonal && DiagonalOwner(state, player, cell)) ||
                    (bridge >= 0 && IsAdjacent(state.Config.Side, bridge, cell)))
                    reached |= 1 << i;
            }

            int previous;
            do
            {
                previous = reached;
                for (int i = 0; i < cells.Count; i++)
                    if ((reached & (1 << i)) != 0)
                        for (int j = 0; j < cells.Count; j++)
                            if (IsAdjacent(state.Config.Side, cells[i], cells[j]))
                                reached |= 1 << j;
            } while (previous != reached);
            return reached == (1 << cells.Count) - 1;
        }
    }

    internal sealed class MatchRules
    {
        private const int DraftSeconds = 20;
        private readonly Random random;
        private readonly int[] privatePicks = { -1, -1 };
        private double rerollTime;
        internal MatchState State { get; }

        internal MatchRules(RuleValues config, Random random, AugmentData[] catalog)
        {
            this.random = random;
            int startCells = config.StartSize * config.StartSize;
            int startScore = startCells * config.PointsPerCell;
            State = new MatchState
            {
                Config = config, Catalog = catalog,
                Board = new int[config.CellCount], History = new int[config.CellCount], Protection = new int[config.CellCount],
                Dice = new int[config.DicePerRound * 2],
                Reclaims = new[] { config.ReclaimUses, config.ReclaimUses },
                Scores = new[] { startScore, startScore }, BasicScores = new[] { startScore, startScore },
                Territory = new[] { startCells, startCells }, BonusScores = new int[2],
                EmptyCount = config.CellCount - startCells * 2
            };
            for (int y = config.StartY; y < config.StartY + config.StartSize; y++)
                for (int x = config.StartX; x < config.StartX + config.StartSize; x++)
                {
                    int cell = y * config.Side + x;
                    int mirrored = config.CellCount - 1 - cell;
                    State.Board[cell] = State.History[cell] = 1;
                    State.Board[mirrored] = State.History[mirrored] = 2;
                }
            State.First = State.InitialFirst = random.Next(2);
            EnterRoll();
        }

        internal void AcceptRoll(int[] dice, double now)
        {
            if (!State.Rolling || State.End != MatchEnd.None || dice.Any(value => value < 1 || value > 6))
                return;
            if (State.RerollSlot >= 0 && dice.Length == 1)
            {
                State.Dice[State.FlatSlot(State.Actor, State.RerollSlot)] = dice[0];
                State.RerollSlot = -1;
                State.Deadline = now + rerollTime;
            }
            else if (State.RerollSlot < 0 && dice.Length == State.Dice.Length)
            {
                Array.Copy(dice, State.Dice, dice.Length);
                State.Deadline = now + State.Config.TurnSeconds;
            }
            else
                return;
            State.Rolling = false;
            if (!CanChangeLater())
                Finish(MatchEnd.NoMoves);
            else if (!CanActNow(State.Actor))
                Advance(now);
        }

        internal bool Request(int player, int turnId, Move move, int slot, int[] cells, int[] extra, double now)
        {
            if (State.End != MatchEnd.None || player < 0 || player > 1)
                return false;
            if (move == Move.Surrender)
            {
                Finish(MatchEnd.Surrender, 1 - player);
                return true;
            }
            if (turnId != State.TurnId)
                return false;
            if (move == Move.DraftPick)
                return ConfirmDraft(player, slot, now);
            if (State.Drafting || State.Rolling || State.Actor != player || now >= State.Deadline)
                return false;

            switch (move)
            {
                case Move.SelectDie:
                    if ((State.DiceLocked && slot != State.SelectedDie) || (slot != -1 && !State.HasDie(player, slot)))
                        return false;
                    if (State.SelectedDie != slot)
                    {
                        State.SelectedDie = slot;
                        State.ActionAugment = State.DiceAugment = State.CopySource = -1;
                    }
                    return true;
                case Move.Activate:
                    return Activate(player, slot, cells.Length == 1 ? cells[0] : -1, now);
                case Move.CancelDice:
                    if (State.DiceLocked)
                        return false;
                    State.DiceAugment = State.CopySource = -1;
                    return true;
                case Move.CancelAction:
                    State.ActionAugment = -1;
                    return true;
                case Move.Pass:
                    CompleteTurn(now);
                    return true;
                case Move.Claim:
                case Move.Reclaim:
                    return Play(player, slot, cells, extra, move == Move.Reclaim, now);
                default:
                    return false;
            }
        }

        private bool Activate(int player, int slot, int source, double now)
        {
            if (!AugmentRules.CanActivate(State, player, slot, source))
                return false;
            AugmentData data = State.Inventory(player, slot);
            if (!data.Dice)
            {
                State.ActionAugment = slot;
                return true;
            }
            if (data.Effect == AugmentEffect.Copy && source < 0)
                return false;
            State.DiceAugment = slot;
            State.CopySource = source;
            if (data.Effect == AugmentEffect.Reroll)
            {
                Spend(player, slot);
                State.DiceLocked = true;
                State.RerollSlot = State.SelectedDie;
                rerollTime = Math.Max(0, State.Deadline - now);
                State.Rolling = true;
                State.Deadline = 0;
            }
            return true;
        }

        private bool Play(int player, int slot, int[] cells, int[] extra, bool reclaim, double now)
        {
            if (State.SelectedDie != slot || !State.HasDie(player, slot))
                return false;
            AugmentData dice = State.ActiveDice, action = State.ActiveAction;
            int face = AugmentRules.EffectiveFace(State, player, slot, dice);
            if (reclaim && action != null && AugmentRules.Mode(action, false) != TargetMode.Reclaim)
                return false;
            if (!AugmentRules.Legal(State, player, face, action, reclaim, cells, extra))
                return false;
            TargetMode mode = AugmentRules.Mode(action, reclaim);
            int carry = 0;
            if (dice?.Effect == AugmentEffect.Carry)
            {
                if (mode != TargetMode.Expand)
                    return false;
                carry = Math.Min(dice.Bonus, AugmentRules.Limit(State, player, face, action, false) - cells.Length);
                if (carry <= 0)
                    return false;
            }

            if (dice != null)
            {
                State.Dice[State.FlatSlot(player, slot)] = face;
                Spend(player, State.DiceAugment);
            }
            if (action != null)
                Spend(player, State.ActionAugment);

            if (mode == TargetMode.Reclaim && action?.Effect != AugmentEffect.LastReclaim)
                State.Reclaims[player]--;
            if (mode != TargetMode.Defend)
                foreach (int cell in cells)
                    Transfer(cell, action?.Effect == AugmentEffect.Eraser ? 0 : player + 1);
            if (action?.Effect == AugmentEffect.Patch)
                foreach (int cell in extra)
                    Transfer(cell, player + 1);
            if (action?.Effect == AugmentEffect.SafeZone || action?.Effect == AugmentEffect.Bastion)
                Protect(cells, action.Duration);
            if (action?.Effect == AugmentEffect.DefenseLine)
                Protect(extra, action.Duration);

            CompleteTurn(now, carry);
            return true;
        }

        private void Transfer(int cell, int owner)
        {
            int old = State.Board[cell];
            if (old == 0) State.EmptyCount--; else State.Territory[old - 1]--;
            if (owner == 0)
                State.EmptyCount++;
            else
            {
                State.Territory[owner - 1]++;
                State.History[cell] |= 1 << (owner - 1);
            }
            State.Protection[cell] = 0;
            State.Board[cell] = owner;
            UpdateScores();
        }

        private void UpdateScores()
        {
            for (int player = 0; player <= 1; player++)
                State.Scores[player] = State.BasicScores[player] = State.Territory[player] * State.Config.PointsPerCell;
        }

        private void Protect(int[] cells, int duration)
        {
            int end = duration == 0 ? int.MaxValue : State.Round + duration;
            foreach (int cell in cells)
                State.Protection[cell] = Math.Max(end, State.Protection[cell]);
        }

        private void Spend(int player, int slot) => State.Uses[player * MatchState.InventorySlots + slot]--;

        internal bool Tick(double now)
        {
            if (State.End != MatchEnd.None || State.Rolling || now < State.Deadline)
                return false;
            if (State.Drafting)
            {
                for (int p = 0; p <= 1; p++)
                    if (!State.Ready(p))
                        privatePicks[p] = State.Candidates[random.Next(State.Candidates.Length)];
                RevealDraft();
            }
            else
                CompleteTurn(now);
            return true;
        }

        internal void Disconnect()
        {
            if (State.End == MatchEnd.None)
                Finish(MatchEnd.Disconnected);
        }

        private bool ConfirmDraft(int player, int candidate, double now)
        {
            if (!State.Drafting || now >= State.Deadline || State.Ready(player) ||
                Array.IndexOf(State.Candidates, candidate) < 0)
                return false;
            privatePicks[player] = candidate;
            State.ReadyMask |= 1 << player;
            if (State.ReadyMask == 3)
                RevealDraft();
            return true;
        }

        private void RevealDraft()
        {
            for (int player = 0; player <= 1; player++)
                for (int slot = 0; slot < MatchState.InventorySlots; slot++)
                {
                    int owned = player * MatchState.InventorySlots + slot;
                    if (State.Owned[owned] >= 0)
                        continue;
                    int choice = privatePicks[player];
                    State.Owned[owned] = choice;
                    State.Uses[owned] = State.Catalog[choice].Passive ? -1 : State.Catalog[choice].Uses;
                    privatePicks[player] = -1;
                    break;
                }
            EnterRoll();
        }

        private void CompleteTurn(double now, int carry = 0)
        {
            SpendDie(State.Actor);
            State.Carry[State.Actor] = carry;
            if (!CanChangeLater())
                Finish(MatchEnd.NoMoves);
            else
                Advance(now);
        }

        private void SpendDie(int actor)
        {
            int slot = State.SelectedDie;
            if (!State.HasDie(actor, slot))
            {
                slot = -1;
                for (int i = 0; i < State.Config.DicePerRound; i++)
                    if (State.HasDie(actor, i) && (slot == -1 || State.Die(actor, i) < State.Die(actor, slot)))
                        slot = i;
            }
            if (slot >= 0)
                State.Used[actor] |= 1 << slot;
            State.SelectedDie = State.DiceAugment = State.ActionAugment = State.CopySource = -1;
            State.DiceLocked = false;
        }

        private void Advance(double now)
        {
            while (true)
            {
                if (State.Turn == State.Config.TurnsPerRound - 1)
                {
                    if (State.Round == State.Config.MaxRounds)
                    {
                        Finish(MatchEnd.RoundLimit);
                        return;
                    }
                    State.Round++;
                    State.Turn = 0;
                    State.First = 1 - State.First;
                    for (int i = 0; i < State.Protection.Length; i++)
                        if (State.Protection[i] < State.Round)
                            State.Protection[i] = 0;
                    Array.Clear(State.Carry, 0, State.Carry.Length);
                    Array.Clear(State.Dice, 0, State.Dice.Length);
                    Array.Clear(State.Used, 0, State.Used.Length);
                    if (Array.IndexOf(AugmentRules.DraftRounds, State.Round) >= 0)
                    {
                        int[] candidates = AugmentRules.Candidates(State, random);
                        if (candidates.Length > 0)
                        {
                            State.Candidates = candidates;
                            State.ReadyMask = 0;
                            State.Drafting = true;
                            State.Deadline = now + DraftSeconds;
                            return;
                        }
                    }
                    EnterRoll();
                    return;
                }

                State.Turn++;
                State.Deadline = now + State.Config.TurnSeconds;
                if (CanActNow(State.Actor))
                    return;
                SpendDie(State.Actor);
                State.Carry[State.Actor] = 0;
            }
        }

        private bool CanChangeLater()
        {
            if (State.Catalog.Any(data => data.Appears) && AugmentRules.DraftRounds.Any(round =>
                round > State.Round && round <= State.Config.MaxRounds))
                return true;
            for (int player = 0; player <= 1; player++)
            {
                if (TerritoryRules.CanExpand(State, player) || AugmentRules.CanReclaim(State, player, null))
                    return true;
                for (int slot = 0; slot < MatchState.InventorySlots; slot++)
                {
                    AugmentData data = State.Inventory(player, slot);
                    if (data == null || State.UsesLeft(player, slot) <= 0)
                        continue;
                    if (data.Offensive && State.Territory[player] > 0 && State.Territory[1 - player] > 0)
                    {
                        for (int cell = 0; cell < State.Board.Length; cell++)
                            if (State.Board[cell] == 2 - player && State.Protection[cell] < State.Config.MaxRounds &&
                                TerritoryRules.BordersOwner(State, player, cell) &&
                                (data.Effect != AugmentEffect.Retake || (State.History[cell] & (1 << player)) != 0))
                                return true;
                    }
                    else if ((data.Effect == AugmentEffect.Outpost || data.Effect == AugmentEffect.Diagonal ||
                              data.Effect == AugmentEffect.ReinforcedReclaim || data.Effect == AugmentEffect.LastReclaim) &&
                             AugmentRules.CanStartAction(State, player, data.Max, data))
                        return true;
                }
            }
            return false;
        }

        private bool CanActNow(int player)
        {
            if (!Enumerable.Range(0, State.Config.DicePerRound).Any(slot => State.HasDie(player, slot)))
                return false;
            if (TerritoryRules.CanExpand(State, player) || AugmentRules.CanReclaim(State, player, null))
                return true;
            for (int inventory = 0; inventory < MatchState.InventorySlots; inventory++)
            {
                AugmentData action = State.Inventory(player, inventory);
                if (action == null || action.Dice || action.Passive || State.UsesLeft(player, inventory) <= 0)
                    continue;
                for (int slot = 0; slot < State.Config.DicePerRound; slot++)
                {
                    if (!State.HasDie(player, slot))
                        continue;
                    int face = State.Die(player, slot);
                    if (AugmentRules.Within(action, face) && AugmentRules.CanStartAction(State, player, face, action))
                        return true;
                    if (State.Carry[player] != 0 || State.DiceLocked)
                        continue;
                    for (int d = 0; d < MatchState.InventorySlots; d++)
                    {
                        AugmentData bonus = State.Inventory(player, d);
                        if (bonus == null || !bonus.Dice || bonus.Effect == AugmentEffect.Carry ||
                            State.UsesLeft(player, d) <= 0 || !AugmentRules.Within(bonus, face))
                            continue;
                        // Copy can only use a face already checked in this hand.
                        int possible = bonus.Effect == AugmentEffect.Reroll ? action.Max :
                            AugmentRules.EffectiveFace(State, player, slot, bonus);
                        if (AugmentRules.Within(action, possible) && AugmentRules.CanStartAction(State, player, possible, action))
                            return true;
                    }
                }
            }
            return false;
        }

        private void EnterRoll()
        {
            State.Drafting = false;
            State.Candidates = Array.Empty<int>();
            State.ReadyMask = 0;
            State.Rolling = true;
            State.Deadline = 0;
        }

        private void Finish(MatchEnd end, int winner = -1)
        {
            State.End = end;
            for (int player = 0; player <= 1; player++)
            {
                State.BonusScores[player] = AugmentRules.BonusScore(State, player);
                State.Scores[player] = State.BasicScores[player] + State.BonusScores[player];
            }
            int difference = State.Scores[0].CompareTo(State.Scores[1]);
            State.Winner = end == MatchEnd.Disconnected ? -1 : end == MatchEnd.Surrender ? winner :
                difference > 0 ? 0 : difference < 0 ? 1 : -1;
            State.SelectedDie = State.DiceAugment = State.ActionAugment = State.CopySource = State.RerollSlot = -1;
            State.Rolling = State.Drafting = false;
        }
    }
}
