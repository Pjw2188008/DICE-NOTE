using System;
using UnityEngine;

namespace DiceNote
{
    [CreateAssetMenu(menuName = "DICE NOTE/Game Rules", fileName = "GameRules")]
    public sealed class GameRulesAsset : ScriptableObject
    {
        [Header("전장")]
        [SerializeField, Range(5, 30)] private int boardSize = 15;
        [SerializeField, Range(1, 15)] private int startSize = 2;
        [SerializeField, Tooltip("플레이어 A 시작 영역 왼쪽 위 좌표(0부터 시작). B는 180도 회전 대칭 위치에 배치합니다.")]
        private Vector2Int startPosition = new Vector2Int(2, 2);
        [SerializeField, Range(1, 100)] private int pointsPerCell = 1;

        [Header("턴과 라운드")]
        [SerializeField, Range(1, 100)] private int maxRounds = 14;
        [SerializeField, Range(1, 120)] private int turnSeconds = 20;
        [SerializeField, Range(1, RuleValues.MaxDice)] private int dicePerRound = 2;

        [Header("재개척")]
        [SerializeField, Range(0, 10)] private int reclaimUses = 2;
        [SerializeField, Range(1, RuleValues.MaxTargets)] private int reclaimCells = 1;

        internal RuleValues GetValues()
        {
            int side = Mathf.Clamp(boardSize, 5, 30);
            int size = Mathf.Clamp(startSize, 1, side / 2);
            int x = Mathf.Clamp(startPosition.x, 0, side - size);
            int y = Mathf.Clamp(startPosition.y, 0, side - size);
            // Keep the squares disjoint even if the edited coordinates enter the center.
            if (Math.Abs(side - size - 2 * x) < size && Math.Abs(side - size - 2 * y) < size)
                x = x < side / 2f ? (side - 2 * size) / 2 : (side + 1) / 2;

            return new RuleValues
            {
                Side = side,
                StartSize = size,
                StartX = x,
                StartY = y,
                PointsPerCell = Mathf.Clamp(pointsPerCell, 1, 100),
                MaxRounds = Mathf.Clamp(maxRounds, 1, 100),
                TurnSeconds = Mathf.Clamp(turnSeconds, 1, 120),
                DicePerRound = Mathf.Clamp(dicePerRound, 1, RuleValues.MaxDice),
                ReclaimUses = Mathf.Clamp(reclaimUses, 0, 10),
                ReclaimCells = Mathf.Clamp(reclaimCells, 1, RuleValues.MaxTargets)
            };
        }

        private void OnValidate()
        {
            RuleValues values = GetValues();
            startSize = values.StartSize;
            startPosition = new Vector2Int(values.StartX, values.StartY);
        }
    }

    [Serializable]
    internal sealed class RuleValues
    {
        public const int MaxDice = 6;
        public const int MaxTargets = 12;
        public int Side;
        public int StartSize;
        public int StartX;
        public int StartY;
        public int PointsPerCell;
        public int MaxRounds;
        public int TurnSeconds;
        public int DicePerRound;
        public int ReclaimUses;
        public int ReclaimCells;
        public int TurnsPerRound => DicePerRound * 2;
        public int CellCount => Side * Side;
    }
}
