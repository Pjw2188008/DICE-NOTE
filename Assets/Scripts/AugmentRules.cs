using System;
using System.Collections.Generic;
using System.Linq;

namespace DiceNote
{
    internal enum TargetMode { Expand, Reclaim, Attack, Defend, Outpost }

    internal static class AugmentRules
    {
        internal const int ExpansionCap = 8;
        internal static readonly int[] DraftRounds = { 3, 6, 9, 12 };

        internal static int[] Candidates(MatchState state, Random random)
        {
            var available = new List<int>();
            for (int i = 0; i < state.Catalog.Length; i++)
            {
                AugmentData data = state.Catalog[i];
                if (!data.Appears || Array.IndexOf(state.Owned, i) >= 0)
                    continue;
                if (state.Config.DicePerRound < 2 && (data.Effect == AugmentEffect.Copy || data.Effect == AugmentEffect.Carry))
                    continue;
                if (state.Config.ReclaimUses == 0 &&
                    (data.Effect == AugmentEffect.ReinforcedReclaim || data.Effect == AugmentEffect.LastReclaim))
                    continue;
                available.Add(i);
            }
            for (int i = available.Count - 1; i > 0; i--)
            {
                int other = random.Next(i + 1);
                (available[i], available[other]) = (available[other], available[i]);
            }
            bool attackOwned = state.Owned.Any(id => id >= 0 && state.Catalog[id].Offensive);
            for (int relaxation = 0; relaxation < 4; relaxation++)
                for (int a = 0; a < available.Count; a++)
                    for (int b = a + 1; b < available.Count; b++)
                        for (int c = b + 1; c < available.Count; c++)
                        {
                            AugmentData x = state.Catalog[available[a]], y = state.Catalog[available[b]], z = state.Catalog[available[c]];
                            if (relaxation == 0 && !attackOwned && (x.PureProtection || y.PureProtection || z.PureProtection) &&
                                !(x.Offensive || y.Offensive || z.Offensive))
                                continue;
                            if (relaxation < 2 && (x.Family == y.Family || y.Family == z.Family || x.Family == z.Family))
                                continue;
                            if (relaxation < 3 && !(Preferred(x) || Preferred(y) || Preferred(z)))
                                continue;
                            return new[] { available[a], available[b], available[c] };
                        }
            return available.ToArray();
        }

        private static bool Preferred(AugmentData data) => data.Family == AugmentFamily.Expansion || data.Family == AugmentFamily.Dice;

        internal static int EffectiveFace(MatchState state, int player, int slot, AugmentData modifier)
        {
            int face = state.Die(player, slot);
            if (modifier == null)
                return face;
            switch (modifier.Effect)
            {
                case AugmentEffect.Lucky:
                case AugmentEffect.Balance:
                    return Math.Min(6, face + modifier.Bonus);
                case AugmentEffect.Copy:
                    int source = state.CopySource;
                    if (source != slot && state.HasDie(player, source))
                        return state.Die(player, source);
                    break;
            }
            return face;
        }

        internal static bool Within(AugmentData data, int face) => data == null ||
            (face >= data.Min && face <= data.Max && (data.Effect != AugmentEffect.Breakthrough || face >= data.Bonus));

        internal static TargetMode Mode(AugmentData action, bool baseReclaim)
        {
            if (action == null)
                return baseReclaim ? TargetMode.Reclaim : TargetMode.Expand;
            if (action.Offensive)
                return TargetMode.Attack;
            switch (action.Effect)
            {
                case AugmentEffect.SafeZone: return TargetMode.Defend;
                case AugmentEffect.Outpost: return TargetMode.Outpost;
                case AugmentEffect.ReinforcedReclaim:
                case AugmentEffect.LastReclaim: return TargetMode.Reclaim;
                default: return TargetMode.Expand;
            }
        }

        internal static int Limit(MatchState state, int player, int face, AugmentData action, bool baseReclaim)
        {
            switch (Mode(action, baseReclaim))
            {
                case TargetMode.Attack:
                    return action.Effect == AugmentEffect.Breakthrough ? 1 + Math.Max(0, face - action.Bonus) : action.Attack;
                case TargetMode.Defend: return Math.Min(action.Protect, face);
                case TargetMode.Outpost: return 1;
                case TargetMode.Reclaim:
                    return action == null ? Math.Min(state.Config.ReclaimCells, state.EmptyCount) : Math.Max(1, action.Bonus);
                default:
                    int bonus = action != null && action.Effect <= AugmentEffect.Steady ? action.Bonus : 0;
                    return Math.Min(ExpansionCap, face + bonus + state.Carry[player]);
            }
        }

        internal static bool AddTarget(MatchState state, int player, int face, AugmentData action, bool baseReclaim,
            IReadOnlyList<int> selected, int cell)
        {
            if (!TerritoryRules.InBounds(state, cell) || selected.Contains(cell) ||
                selected.Count >= Limit(state, player, face, action, baseReclaim))
                return false;
            int owner = state.Board[cell];
            bool empty = owner == 0;
            switch (Mode(action, baseReclaim))
            {
                case TargetMode.Attack:
                    if (action.Effect == AugmentEffect.Breakthrough && selected.Count > 0)
                        return empty && (TerritoryRules.BordersOwner(state, player, cell) || AdjacentToAny(state, selected, cell));
                    return owner == 2 - player && !state.IsProtected(cell) &&
                        (action.Effect != AugmentEffect.Retake || (state.History[cell] & (1 << player)) != 0) &&
                        (selected.Count == 0 ? TerritoryRules.BordersOwner(state, player, cell) : AdjacentToAny(state, selected, cell));
                case TargetMode.Defend:
                    return owner == player + 1 && !state.IsProtected(cell, action.Duration);
                case TargetMode.Outpost:
                    return empty && !TerritoryRules.BordersOwner(state, player, cell) &&
                        !TerritoryRules.BordersOwner(state, 1 - player, cell);
                case TargetMode.Reclaim:
                    return empty && (selected.Count == 0 || action?.Effect != AugmentEffect.ReinforcedReclaim ||
                        AdjacentToAny(state, selected, cell));
                default:
                    return empty && (action?.Effect != AugmentEffect.Edge || OnEdge(state, cell)) &&
                        (TerritoryRules.BordersOwner(state, player, cell) || AdjacentToAny(state, selected, cell) ||
                        (selected.Count == 0 && action?.Effect == AugmentEffect.Diagonal &&
                         TerritoryRules.DiagonalOwner(state, player, cell)));
            }
        }

        internal static bool AddExtra(MatchState state, int player, int face, AugmentData action,
            IReadOnlyList<int> selected, IReadOnlyList<int> extra, int cell)
        {
            if (!TerritoryRules.InBounds(state, cell) || extra.Contains(cell) || selected.Count == 0)
                return false;
            if (action?.Effect == AugmentEffect.DefenseLine)
                return extra.Count < action.Protect && state.Board[cell] == player + 1 && !state.IsProtected(cell, action.Duration);
            if (action?.Effect != AugmentEffect.Patch || extra.Count >= action.Bonus || selected.Contains(cell) ||
                selected.Count + extra.Count >= ExpansionCap || !TerritoryRules.IsEmpty(state, cell))
                return false;
            int side = state.Config.Side;
            int x = cell % side, y = cell / side;
            return x > 0 && y > 0 && x < side - 1 && y < side - 1 &&
                ProspectiveOwner(state, player, selected, cell - 1) && ProspectiveOwner(state, player, selected, cell + 1) &&
                ProspectiveOwner(state, player, selected, cell - side) && ProspectiveOwner(state, player, selected, cell + side);
        }

        internal static bool Legal(MatchState state, int player, int face, AugmentData action, bool baseReclaim,
            IReadOnlyList<int> selected, IReadOnlyList<int> extra)
        {
            if (!Within(action, face) || selected.Count == 0 || selected.Count > Limit(state, player, face, action, baseReclaim))
                return false;
            TargetMode mode = Mode(action, baseReclaim);
            if (mode == TargetMode.Reclaim && (!CanReclaim(state, player, action) || selected.Count != Limit(state, player, face, action, baseReclaim)))
                return false;

            if (mode == TargetMode.Expand)
            {
                bool diagonal = action?.Effect == AugmentEffect.Diagonal;
                if (!TerritoryRules.IsConnected(state, player, selected, diagonal) || !MatchesShape(state, player, action, selected))
                    return false;
            }
            else if (mode == TargetMode.Reclaim && action?.Effect == AugmentEffect.ReinforcedReclaim)
            {
                if (!TerritoryRules.IsConnected(state, player, selected, false, selected[0]))
                    return false;
            }
            else if (action?.Effect == AugmentEffect.Breakthrough)
            {
                if (!AddTarget(state, player, face, action, false, Array.Empty<int>(), selected[0]) ||
                    (selected.Count > 1 && !TerritoryRules.IsConnected(state, player, selected.Skip(1).ToArray(), false,
                        bridge: selected[0])))
                    return false;
            }
            else
            {
                var built = new List<int>();
                foreach (int cell in selected)
                {
                    if (!AddTarget(state, player, face, action, baseReclaim, built, cell))
                        return false;
                    built.Add(cell);
                }
            }

            bool requiresExtra = action?.Effect == AugmentEffect.DefenseLine || action?.Effect == AugmentEffect.Patch;
            if (requiresExtra != (extra.Count > 0))
                return false;
            var extras = new List<int>();
            foreach (int cell in extra)
            {
                if (!AddExtra(state, player, face, action, selected, extras, cell))
                    return false;
                extras.Add(cell);
            }
            return true;
        }

        private static bool MatchesShape(MatchState state, int player, AugmentData action, IReadOnlyList<int> selected)
        {
            int side = state.Config.Side;
            switch (action?.Effect)
            {
                case AugmentEffect.Straight:
                    int start = selected.Min(), end = selected.Max();
                    bool row = selected.All(cell => cell / side == start / side) && end - start == selected.Count - 1;
                    bool column = selected.All(cell => cell % side == start % side) && end - start == (selected.Count - 1) * side;
                    return row || column;
                case AugmentEffect.Square:
                    return selected.Any(cell => cell % side < side - 1 && selected.Contains(cell + 1) &&
                        selected.Contains(cell + side) && selected.Contains(cell + side + 1));
                case AugmentEffect.Edge:
                    return selected.All(cell => OnEdge(state, cell));
                case AugmentEffect.Frontier:
                    return selected.Any(cell => TerritoryRules.BordersOwner(state, 1 - player, cell));
                default: return true;
            }
        }

        internal static bool CanReclaim(MatchState state, int player, AugmentData action) =>
            state.EmptyCount > 0 && !TerritoryRules.CanExpand(state, player) &&
            (action?.Effect == AugmentEffect.LastReclaim
                ? state.Config.ReclaimUses > 0 && state.Reclaims[player] == 0
                : state.Reclaims[player] > 0);

        internal static bool CanActivate(MatchState state, int player, int inventorySlot, int source = -1)
        {
            int die = state.SelectedDie;
            if (state.Drafting || state.Rolling || state.End != MatchEnd.None || state.Actor != player ||
                !state.HasDie(player, die) || inventorySlot < 0 || inventorySlot >= MatchState.InventorySlots ||
                state.UsesLeft(player, inventorySlot) == 0)
                return false;
            AugmentData data = state.Inventory(player, inventorySlot);
            if (data == null || data.Passive)
                return false;
            if (data.Dice)
            {
                if (state.DiceLocked || state.Carry[player] > 0 || !Within(data, state.Die(player, die)))
                    return false;
                if (data.Effect == AugmentEffect.Copy)
                    return source >= 0 ? source != die && state.HasDie(player, source)
                        : Enumerable.Range(0, state.Config.DicePerRound).Any(i => i != die && state.HasDie(player, i));
                if (data.Effect == AugmentEffect.Carry)
                    return state.Turn + 2 < state.Config.TurnsPerRound && TerritoryRules.CanExpand(state, player);
                return true;
            }
            int face = EffectiveFace(state, player, die, state.ActiveDice);
            return Within(data, face) && CanStartAction(state, player, face, data);
        }

        internal static bool CanStartAction(MatchState state, int player, int face, AugmentData data)
        {
            TargetMode mode = Mode(data, false);
            if (mode == TargetMode.Reclaim && !CanReclaim(state, player, data))
                return false;
            if (data?.Effect == AugmentEffect.DefenseLine && !Enumerable.Range(0, state.Board.Length).Any(
                cell => state.Board[cell] == player + 1 && !state.IsProtected(cell, data.Duration)))
                return false;
            for (int cell = 0; cell < state.Board.Length; cell++)
            {
                if (!AddTarget(state, player, face, data, false, Array.Empty<int>(), cell))
                    continue;
                if (data?.Effect == AugmentEffect.ReinforcedReclaim &&
                    !TerritoryRules.Neighbours(state, cell).Any(adjacent => TerritoryRules.IsEmpty(state, adjacent)))
                    continue;
                return true;
            }
            return false;
        }

        internal static int BonusScore(MatchState state, int player)
        {
            int score = 0;
            int side = state.Config.Side;
            int center = side / 2;
            for (int slot = 0; slot < MatchState.InventorySlots; slot++)
            {
                AugmentData data = state.Inventory(player, slot);
                if (data?.Passive != true)
                    continue;
                int count = 0;
                for (int cell = 0; cell < state.Board.Length; cell++)
                {
                    if (state.Board[cell] != player + 1)
                        continue;
                    if (data.Effect == AugmentEffect.Center && Math.Abs(cell / side - center) <= 1 && Math.Abs(cell % side - center) <= 1)
                        count++;
                    else if (data.Effect == AugmentEffect.Border && TerritoryRules.BordersOwner(state, 1 - player, cell))
                        count++;
                }
                if (data.Effect == AugmentEffect.Border)
                    count /= 3;
                score += Math.Min(data.Cap, count * data.Points);
            }
            return score;
        }

        private static bool ProspectiveOwner(MatchState state, int player, IReadOnlyList<int> selected, int cell) =>
            state.Board[cell] == player + 1 || selected.Contains(cell);

        private static bool OnEdge(MatchState state, int cell)
        {
            int side = state.Config.Side;
            return cell / side == 0 || cell / side == side - 1 || cell % side == 0 || cell % side == side - 1;
        }

        private static bool AdjacentToAny(MatchState state, IReadOnlyList<int> selected, int cell) =>
            selected.Any(other => TerritoryRules.IsAdjacent(state.Config.Side, other, cell));
    }
}
