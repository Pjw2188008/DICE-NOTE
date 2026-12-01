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
        [SerializeField] private AugmentUI augmentUI;

        [Header("결과와 확인 창")]
        [SerializeField] private GameObject resultPanel;
        [SerializeField] private Text resultTitle;
        [SerializeField] private Text resultDetail;
        [SerializeField] private Text resultReturnLabel;
        [SerializeField] private GameObject surrenderPopup;

        private readonly List<int> selected = new List<int>();
        private readonly List<int> extra = new List<int>();
        private readonly List<BoardCellView> cells = new List<BoardCellView>();
        private int localSlot = -1;
        private int shownTurn = -1;
        private int shownRevision = -1;
        private int shownAction = -1, shownModifier = -1;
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
        private bool CanAct => CurrentTurn && !State.Rolling && !State.Drafting && State.End == MatchEnd.None && State.Actor == Player &&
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
                ClearPreview();
                submitting = false;
            }
            if (shownRevision != Session.Revision)
            {
                submitting = false;
                if (localSlot != state.SelectedDie || shownAction != state.ActionAugment || shownModifier != state.DiceAugment)
                {
                    localSlot = state.SelectedDie;
                    shownAction = state.ActionAugment;
                    shownModifier = state.DiceAugment;
                    ClearPreview();
                }
            }
            if (!Input.GetMouseButton(0))
                dragging = false;
            int seconds = Mathf.Max(0, Mathf.CeilToInt((float)(state.Deadline - Session.Now)));
            bool runTimer = state.End == MatchEnd.None && !state.Rolling && !state.Drafting;
            timer.text = runTimer ? seconds + "초" : "–";
            timer.color = runTimer && seconds <= 5 ? timerWarning : timerColor;
            augmentUI?.Display(state, Session, seconds, CanAct);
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
            bool reclaimAvailable = AugmentRules.CanReclaim(state, player, null);
            AugmentData action = state.ActiveAction;
            int face = hasDie ? AugmentRules.EffectiveFace(state, player, localSlot, state.ActiveDice) : 0;
            int limit = hasDie ? AugmentRules.Limit(state, player, face, action, reclaim) : 0;
            TargetMode mode = AugmentRules.Mode(action, reclaim);
            bool connected = hasDie && CanConfirm(state, player, face, action);

            myScore.text = local ? $"플레이어 A\n{state.Scores[0]}점" : $"{PlayerName(player)}  (나)\n{state.Scores[player]}점";
            opponentScore.text = local ? $"플레이어 B\n{state.Scores[1]}점" : $"{PlayerName(rival)}  (상대)\n{state.Scores[rival]}점";
            roundLabel.text = $"라운드 {state.Round} / {state.Config.MaxRounds}";
            string turn = local ? PlayerName(state.Actor) + " 차례" : state.Actor == player ? "내 차례" : "상대 차례";
            turnLabel.text = state.End != MatchEnd.None ? "경기 종료" : state.Drafting ? "증강 선택"
                : state.Rolling ? (state.RerollSlot >= 0 ? "주사위를 다시 굴리는 중" : "개별 주사위를 굴리는 중")
                : $"{turn}   /   {state.Turn + 1}번째 턴";
            string rivalLabel = local ? PlayerName(rival) : "상대";
            opponentDice.text = $"{rivalLabel} 주사위   {OpposingDice(state, rival)}";
            rollCaption.text = state.Rolling ? "개별 주사위 굴리는 중…" :
                $"{PlayerName(player)} 주사위   {OpposingDice(state, player)}";
            reclaimLabel.text = $"재개척 남은 횟수   {state.Reclaims[player]}" +
                (reclaimAvailable && state.End == MatchEnd.None ? "  /  사용 가능" : "");
            selectionLabel.text = hasDie
                ? $"{ModeName(mode)}   {selected.Count} / {limit}" + (extra.Count > 0 ? $"   + {extra.Count}" : "")
                : acting ? "사용할 주사위를 선택하세요." : "";
            feedbackLabel.text = selected.Count > 0 && !connected && !reclaim
                ? (action == null ? "선택한 칸을 모두 내 영역에 연결하세요." : "증강 조건과 선택한 대상을 확인하세요.") : feedback;

            for (int i = 0; i < dice.Length; i++)
            {
                bool visible = i < state.Config.DicePerRound;
                dice[i].gameObject.SetActive(visible);
                if (visible)
                    dice[i].Show(i == localSlot && hasDie ? face : state.Die(player, i),
                        (state.Used[player] & (1 << i)) != 0, hasDie && localSlot == i,
                        acting && (!state.DiceLocked || i == localSlot));
            }

            for (int i = 0; i < cells.Count; i++)
            {
                bool primary = state.End == MatchEnd.None && selected.Contains(i);
                bool secondary = state.End == MatchEnd.None && extra.Contains(i);
                bool available = hasDie && AugmentRules.AddTarget(state, player, face, action, reclaim, selected, i);
                bool extraAvailable = hasDie && AugmentRules.AddExtra(state, player, face, action, selected, extra, i);
                bool hostile = mode == TargetMode.Attack && state.Board[i] == 2 - player;
                bool special = secondary || extraAvailable || (action != null && !hostile && (primary || available));
                cells[i].Show(state.Board[i], local ? 0 : player, available || extraAvailable,
                    primary || secondary, player, state.IsProtected(i), hostile, special);
            }

            confirmButton.interactable = acting && connected;
            cancelButton.interactable = acting && (selected.Count > 0 || extra.Count > 0 || reclaim);
            passButton.interactable = acting;
            reclaimButton.interactable = acting && reclaimAvailable && action == null;
            surrenderButton.interactable = state.End == MatchEnd.None && !submitting && !surrenderPopup.activeSelf;

            if (state.End != MatchEnd.None && !resultPanel.activeSelf)
                ShowResult(state);
        }

        internal static string PlayerName(int player) => player == 0 ? "플레이어 A" : "플레이어 B";

        private static string ModeName(TargetMode mode) => mode switch
        {
            TargetMode.Attack => "공격 및 확장",
            TargetMode.Defend => "보호",
            TargetMode.Outpost => "전초기지",
            TargetMode.Reclaim => "재개척",
            _ => "선택한 칸"
        };

        private static string OpposingDice(MatchState state, int rival)
        {
            var labels = new List<string>();
            for (int i = 0; i < state.Config.DicePerRound; i++)
            {
                int value = state.Die(rival, i);
                labels.Add(value == 0 ? "–" : (state.Used[rival] & (1 << i)) != 0 ? $"{value}(사용)" : value.ToString());
            }
            return string.Join("    ", labels);
        }

        private bool CanConfirm(MatchState state, int player, int face, AugmentData action)
        {
            if (!AugmentRules.Legal(state, player, face, action, reclaim, selected, extra))
                return false;
            return state.ActiveDice?.Effect != AugmentEffect.Carry ||
                (AugmentRules.Mode(action, reclaim) == TargetMode.Expand &&
                 selected.Count < AugmentRules.Limit(state, player, face, action, reclaim));
        }

        public void ChooseDie(int slot)
        {
            if (!CanAct || !State.HasDie(Player, slot))
                return;
            if (State.DiceLocked)
                return;
            ClearPreview();
            Session.Send(Command.SelectDie, slot == localSlot ? -1 : slot);
        }

        internal void BeginCell(int index)
        {
            if (!CanAct)
                return;
            dragging = true;
            if (extra.Remove(index))
                dirty = true;
            else if (selected.Remove(index))
            {
                extra.Clear();
                dirty = true;
            }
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
            else
            {
                MatchState state = State;
                AugmentData action = state.ActiveAction;
                int face = AugmentRules.EffectiveFace(state, Player, localSlot, state.ActiveDice);
                if (AugmentRules.AddExtra(state, Player, face, action, selected, extra, index))
                    extra.Add(index);
                else if (!extra.Contains(index) && AugmentRules.AddTarget(state, Player, face, action, reclaim, selected, index))
                    selected.Add(index);
                feedback = "";
            }
            dirty = true;
        }

        public void ToggleReclaim()
        {
            if (!CanAct || State.ActiveAction != null || !AugmentRules.CanReclaim(State, Player, null))
                return;
            bool enable = !reclaim;
            ClearPreview();
            reclaim = enable;
        }

        public void CancelSelection() => ClearPreview();

        private void ClearPreview()
        {
            selected.Clear();
            extra.Clear();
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
            Session.Send(reclaim ? Command.Reclaim : Command.Claim, localSlot, selected.ToArray(), extra.ToArray());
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
            resultDetail.text = $"{ResultLine(state, 0)}\n{ResultLine(state, 1)}\n{state.Round}라운드  /  {reason}";
        }

        private static string ResultLine(MatchState state, int player) =>
            $"{PlayerName(player)}  {state.Territory[player]}칸  ·  기본 {state.BasicScores[player]}점  +  증강 {state.BonusScores[player]}점  =  {state.Scores[player]}점";

        public void ReturnToLobby() => Session?.Send(Command.Return);
    }
}
