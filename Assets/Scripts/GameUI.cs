using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DiceNote
{
    public sealed class GameUI : MonoBehaviour
    {
        [Header("전장")]
        [SerializeField] private GridLayoutGroup boardGrid;
        [SerializeField] private BoardCellView cellPrefab;

        [Header("경기 화면")]
        [SerializeField] private Text myScore;
        [SerializeField] private Text opponentScore;
        [SerializeField] private Text roundLabel;
        [SerializeField] private Text turnLabel;
        [SerializeField] private Text timer;
        [SerializeField] private Color timerColor = Color.white;
        [SerializeField] private Color timerWarning = Color.red;
        [SerializeField] private Text opponentDice;
        [SerializeField] private Text rollCaption;
        [SerializeField] private Text reclaimLabel;
        [SerializeField] private Text selectionLabel;
        [SerializeField] private Text feedbackLabel;
        [SerializeField] private DieView[] dice;
        [SerializeField] private Button confirmButton;
        [SerializeField] private Button cancelButton;
        [SerializeField] private Button passButton;
        [SerializeField] private Button reclaimButton;
        [SerializeField] private Button surrenderButton;

        [Header("결과와 확인 창")]
        [SerializeField] private GameObject resultPanel;
        [SerializeField] private Text resultTitle;
        [SerializeField] private Text resultDetail;
        [SerializeField] private Text resultReturnLabel;
        [SerializeField] private GameObject surrenderPopup;

        private readonly List<int> selected = new List<int>();
        private readonly List<BoardCellView> cells = new List<BoardCellView>();
        private int localSlot = -1;
        private int shownTurn = -1;
        private int shownRevision = -1;
        private bool submitting;
        private bool reclaim;
        private bool dragging;
        private bool dirty = true;
        private string feedback = "";

        private RoomSession Session => RoomSession.Instance;
        private MatchState State
        {
            get
            {
                RoomState room = Session?.Room;
                return room?.Stage == RoomStage.Match ? room.Match : null;
            }
        }
        private int Player => Session.Player;
        private bool CurrentTurn => State != null && shownTurn == State.TurnId;
        private bool CanAct => CurrentTurn && !State.Rolling && State.End == MatchEnd.None && State.Actor == Player &&
            Session.Now < State.Deadline && !submitting && !Session.Busy && !surrenderPopup.activeSelf;

        private void Awake()
        {
            resultPanel.SetActive(false);
            surrenderPopup.SetActive(false);
            confirmButton.interactable = cancelButton.interactable = false;
            passButton.interactable = reclaimButton.interactable = surrenderButton.interactable = false;
        }

        private void Update()
        {
            MatchState state = State;
            if (state == null)
                return;

            if (cells.Count == 0)
                BuildBoard(state.Config.Side);
            if (shownTurn != state.TurnId)
            {
                if (Session.IsLocal && surrenderPopup.activeSelf)
                    CancelSurrender();
                shownTurn = state.TurnId;
                localSlot = state.SelectedDie;
                ClearPreview();
                submitting = false;
            }
            if (!Input.GetMouseButton(0))
                dragging = false;
            int seconds = Mathf.Max(0, Mathf.CeilToInt((float)(state.Deadline - Session.Now)));
            bool runTimer = state.End == MatchEnd.None && !state.Rolling;
            timer.text = runTimer ? seconds + "초" : "–";
            timer.color = runTimer && seconds <= 5 ? timerWarning : timerColor;
            if (dirty || shownRevision != Session.Revision || (runTimer && seconds == 0))
            {
                shownRevision = Session.Revision;
                dirty = false;
                Refresh(state);
            }
        }

        private void BuildBoard(int side)
        {
            boardGrid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            boardGrid.constraintCount = side;
            boardGrid.cellSize = ((RectTransform)cellPrefab.transform).sizeDelta;
            RectTransform area = (RectTransform)boardGrid.transform;
            float width = boardGrid.cellSize.x * side + boardGrid.spacing.x * (side - 1) + boardGrid.padding.horizontal;
            float height = boardGrid.cellSize.y * side + boardGrid.spacing.y * (side - 1) + boardGrid.padding.vertical;
            float fit = Mathf.Min(1f, area.rect.width / width, area.rect.height / height);
            if (fit < 1f)
                area.localScale *= fit;
            area.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(area.rect.width, width));
            area.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(area.rect.height, height));
            for (int i = 0; i < side * side; i++)
            {
                var cell = Instantiate(cellPrefab, boardGrid.transform);
                cell.Bind(this, i);
                cells.Add(cell);
            }
        }

        private void Refresh(MatchState state)
        {
            int player = Player;
            int rival = 1 - player;
            bool local = Session.IsLocal;
            bool acting = CanAct;
            bool hasDie = acting && state.HasDie(player, localSlot);
            bool reclaimAvailable = TerritoryRules.CanReclaim(state, player);
            int limit = hasDie ? (reclaim ? TerritoryRules.ReclaimCount(state) : state.Dice[localSlot]) : 0;
            bool connected = selected.Count > 0 && (reclaim
                ? TerritoryRules.IsReclaimSelection(state, selected)
                : TerritoryRules.IsConnected(state, player, selected));

            myScore.text = local ? $"플레이어 A\n{state.Scores[0]}점" : $"{PlayerName(player)}  (나)\n{state.Scores[player]}점";
            opponentScore.text = local ? $"플레이어 B\n{state.Scores[1]}점" : $"{PlayerName(rival)}  (상대)\n{state.Scores[rival]}점";
            roundLabel.text = $"라운드 {state.Round} / {state.Config.MaxRounds}";
            string turn = local ? PlayerName(state.Actor) + " 차례" : state.Actor == player ? "내 차례" : "상대 차례";
            turnLabel.text = state.End != MatchEnd.None ? "경기 종료" : state.Rolling ? "주사위를 굴리는 중"
                : $"{turn}   /   {state.Turn + 1}번째 턴";
            string rivalLabel = local ? PlayerName(rival) : "상대";
            opponentDice.text = $"{rivalLabel} 주사위   {OpposingDice(state, rival)}";
            rollCaption.text = state.Rolling ? "공용 주사위 굴리는 중…" : state.Dice[0] == 0
                ? "공용 주사위" : "공용 주사위   " + string.Join("  ·  ", state.Dice);
            reclaimLabel.text = $"재개척 남은 횟수   {state.Reclaims[player]}" +
                (reclaimAvailable && state.End == MatchEnd.None ? "  /  사용 가능" : "");
            selectionLabel.text = hasDie
                ? $"{(reclaim ? "재개척" : "선택한 칸")}   {selected.Count} / {limit}"
                : acting ? "사용할 주사위를 선택하세요." : "";
            feedbackLabel.text = selected.Count > 0 && !connected && !reclaim
                ? "선택한 칸을 모두 내 영역에 연결하세요." : feedback;

            for (int i = 0; i < dice.Length; i++)
            {
                bool visible = i < state.Dice.Length;
                dice[i].gameObject.SetActive(visible);
                if (visible)
                    dice[i].Show(state.Dice[i], !state.Rolling && !state.HasDie(player, i), hasDie && localSlot == i, acting);
            }

            for (int i = 0; i < cells.Count; i++)
            {
                bool preview = state.End == MatchEnd.None && selected.Contains(i);
                bool available = hasDie && selected.Count < limit && CanAdd(state, i);
                cells[i].Show(state.Board[i], local ? 0 : player, available, preview, player);
            }

            confirmButton.interactable = acting && hasDie && connected && selected.Count <= limit;
            cancelButton.interactable = acting && (selected.Count > 0 || reclaim);
            passButton.interactable = acting;
            reclaimButton.interactable = acting && reclaimAvailable;
            surrenderButton.interactable = state.End == MatchEnd.None && !submitting && !surrenderPopup.activeSelf;

            if (state.End != MatchEnd.None && !resultPanel.activeSelf)
                ShowResult(state);
        }

        private static string PlayerName(int player) => player == 0 ? "플레이어 A" : "플레이어 B";

        private static string OpposingDice(MatchState state, int rival)
        {
            var labels = new List<string>();
            for (int i = 0; i < state.Dice.Length; i++)
                labels.Add(state.HasDie(rival, i) ? state.Dice[i].ToString() : "–");
            return string.Join("    ", labels);
        }

        private bool CanAdd(MatchState state, int index)
        {
            if (!TerritoryRules.IsEmpty(state, index) || selected.Contains(index))
                return false;
            if (reclaim || TerritoryRules.BordersOwner(state, Player, index))
                return true;
            foreach (int cell in selected)
                if (TerritoryRules.IsAdjacent(state.Config.Side, cell, index))
                    return true;
            return false;
        }

        public void ChooseDie(int slot)
        {
            if (!CanAct || !State.HasDie(Player, slot))
                return;
            localSlot = slot == localSlot ? -1 : slot;
            ClearPreview();
            Session.Send(Command.SelectDie, localSlot);
        }

        internal void BeginCell(int index)
        {
            if (!CanAct)
                return;
            dragging = true;
            if (selected.Remove(index))
                dirty = true;
            else
                AddCell(index);
        }

        internal void DragCell(int index)
        {
            if (dragging && Input.GetMouseButton(0) && CanAct)
                AddCell(index);
        }

        private void AddCell(int index)
        {
            if (!State.HasDie(Player, localSlot))
                feedback = "먼저 주사위를 선택하세요.";
            else if (selected.Count < (reclaim ? TerritoryRules.ReclaimCount(State) : State.Dice[localSlot]) &&
                     CanAdd(State, index))
            {
                selected.Add(index);
                feedback = "";
            }
            dirty = true;
        }

        public void ToggleReclaim()
        {
            if (!CanAct || !TerritoryRules.CanReclaim(State, Player))
                return;
            bool enable = !reclaim;
            ClearPreview();
            reclaim = enable;
        }

        public void CancelSelection() => ClearPreview();

        private void ClearPreview()
        {
            selected.Clear();
            reclaim = false;
            dragging = false;
            feedback = "";
            dirty = true;
        }

        public void ConfirmClaim()
        {
            if (!CanAct || !confirmButton.interactable)
                return;
            submitting = true;
            dirty = true;
            Session.Send(reclaim ? Command.Reclaim : Command.Claim, localSlot, selected.ToArray());
        }

        public void Pass()
        {
            if (!CanAct)
                return;
            submitting = true;
            ClearPreview();
            Session.Send(Command.Pass);
        }

        public void AskSurrender()
        {
            if (State == null || State.End != MatchEnd.None || submitting)
                return;
            surrenderPopup.SetActive(true);
            dirty = true;
        }

        public void CancelSurrender()
        {
            surrenderPopup.SetActive(false);
            dirty = true;
        }

        public void Surrender()
        {
            CancelSurrender();
            if (State?.End == MatchEnd.None)
                Session.Send(Command.Surrender);
        }

        private void ShowResult(MatchState state)
        {
            CancelSurrender();
            resultPanel.SetActive(true);
            resultTitle.text = state.End == MatchEnd.Disconnected ? "연결 종료"
                : state.Winner < 0 ? "무승부" : Session.IsLocal ? PlayerName(state.Winner) + " 승리"
                : state.Winner == Player ? "승리" : "패배";
            resultReturnLabel.text = Session.IsLocal ? "메인 메뉴로" : "대기방으로";
            string reason = state.End switch
            {
                MatchEnd.Surrender => PlayerName(1 - state.Winner) + "가 항복했습니다.",
                MatchEnd.Disconnected => "상대의 연결이 끊겼습니다.",
                MatchEnd.NoMoves => "더 점령할 수 있는 영역이 없습니다.",
                _ => "마지막 라운드가 끝났습니다."
            };
            resultDetail.text = $"플레이어 A  {state.Scores[0]}점   /   플레이어 B  {state.Scores[1]}점\n{state.Round}라운드  /  {reason}";
        }

        public void ReturnToLobby() => Session?.Send(Command.Return);
    }
}
