using System;
using UnityEngine;
using UnityEngine.UI;

namespace DiceNote
{
    public sealed class AugmentUI : MonoBehaviour
    {
        [Header("증강 선택")]
        [SerializeField] private GameObject draftPanel;
        [SerializeField] private Text draftStatus;
        [SerializeField] private AugmentSlotView[] cards;
        [SerializeField] private Button confirmDraft;

        [Header("보유 증강")]
        [SerializeField] private Text allyHeading, rivalHeading;
        [SerializeField] private AugmentSlotView[] allySlots, rivalSlots;

        [Header("상세 및 사용")]
        [SerializeField] private GameObject details;
        [SerializeField] private Text detailTitle, detailBody, activationLabel, copyLabel;
        [SerializeField] private Image detailIcon;
        [SerializeField] private Button activateButton;
        [SerializeField] private Button[] sourceButtons;

        private MatchState state;
        private RoomSession session;
        private int viewedSlot = -1;
        private bool rivalDetail, canAct;
        private int chosenCard = -1, source = -1, lastPlayer = -1, lastRound = -1, lastTurn = -1;
        private int lastRevision = -1;
        private bool needsRefresh;

        private void Awake()
        {
            draftPanel.SetActive(false);
            details.SetActive(false);
        }

        internal void Display(MatchState match, RoomSession room, int seconds, bool canInteract)
        {
            state = match;
            session = room;
            int player = room.Player;
            if (lastPlayer != player || lastRound != match.Round)
            {
                chosenCard = -1;
                CloseDetails();
            }
            if (lastTurn != match.TurnId && !rivalDetail)
                CloseDetails();
            if (match.Drafting && details.activeSelf)
                CloseDetails();
            needsRefresh |= lastRevision != room.Revision || lastPlayer != player || canAct != canInteract;
            lastRevision = room.Revision;
            lastPlayer = player;
            lastRound = match.Round;
            lastTurn = match.TurnId;
            canAct = canInteract;
            draftPanel.SetActive(match.Drafting);
            if (match.Drafting)
            {
                bool pending = !match.Ready(player);
                string waiting = match.Ready(1 - player) ? "상대 확정 완료" : "상대 선택 중";
                draftStatus.text = room.IsLocal
                    ? $"{GameUI.PlayerName(player)} 선택  ·  {seconds}초"
                    : $"{(pending ? "증강 하나를 선택하세요" : "내 선택 확정 완료")}  ·  {waiting}  ·  {seconds}초";
                confirmDraft.interactable = pending && chosenCard >= 0 && seconds > 0;
            }
            if (!needsRefresh)
                return;
            needsRefresh = false;
            if (match.Drafting)
                RefreshCards();
            allyHeading.text = room.IsLocal ? GameUI.PlayerName(player) + " 증강" : "내 증강";
            rivalHeading.text = room.IsLocal ? GameUI.PlayerName(1 - player) + " 증강" : "상대 증강";
            RefreshSlots(allySlots, player, true);
            RefreshSlots(rivalSlots, 1 - player, false);
            if (details.activeSelf)
                RefreshDetails();
        }

        private void RefreshCards()
        {
            for (int i = 0; i < cards.Length; i++)
            {
                AugmentData data = i < state.Candidates.Length ? state.Catalog[state.Candidates[i]] : null;
                string label = data == null ? "" : $"{AugmentData.FamilyName(data.Family)}  ·  {Usage(data, data.Uses)}";
                cards[i].Show(data, Icon(data), label, i == chosenCard, true);
            }
        }

        private void RefreshSlots(AugmentSlotView[] views, int player, bool owned)
        {
            for (int i = 0; i < views.Length; i++)
            {
                AugmentData data = state.Inventory(player, i);
                int left = state.UsesLeft(player, i);
                bool active = player == state.Actor && (state.DiceAugment == i || state.ActionAugment == i);
                bool available = (owned ? canAct : state.Actor == player) && AugmentRules.CanActivate(state, player, i);
                string text = data == null ? "" : Usage(data, left);
                if (data != null && !data.Passive && left > 0)
                    text += available ? " · 사용 가능" : " · 대기";
                if (active)
                    text = (state.DiceLocked && state.DiceAugment == i ? "적용됨" : "활성화") + "  ·  " + Usage(data, left);
                views[i].Show(data, Icon(data), text, active, available || data?.Passive == true);
            }
        }

        private static string Usage(AugmentData data, int left) => data.Passive ? "지속 효과" : $"남은 횟수 {left}회";
        private Sprite Icon(AugmentData data) => data == null ? null : session.AugmentIcon(data.Id);

        public void PickDraftCard(int card)
        {
            if (state?.Drafting != true || state.Ready(session.Player) || session.Now >= state.Deadline ||
                card < 0 || card >= state.Candidates.Length)
                return;
            chosenCard = card;
            needsRefresh = true;
        }

        public void ConfirmDraft()
        {
            if (state?.Drafting != true || state.Ready(session.Player) || chosenCard < 0 ||
                chosenCard >= state.Candidates.Length || session.Now >= state.Deadline)
                return;
            session.Send(Command.DraftPick, state.Candidates[chosenCard]);
            chosenCard = -1;
            needsRefresh = true;
            confirmDraft.interactable = false;
        }

        public void OpenAlly(int slot) => OpenDetails(slot, false);
        public void OpenRival(int slot) => OpenDetails(slot, true);

        private void OpenDetails(int slot, bool rival)
        {
            if (state == null || state.Drafting || state.End != MatchEnd.None ||
                state.Inventory(rival ? 1 - session.Player : session.Player, slot) == null)
                return;
            viewedSlot = slot;
            rivalDetail = rival;
            source = -1;
            details.SetActive(true);
            RefreshDetails();
        }

        private void RefreshDetails()
        {
            int player = rivalDetail ? 1 - session.Player : session.Player;
            AugmentData data = state.Inventory(player, viewedSlot);
            if (data == null)
            {
                CloseDetails();
                return;
            }
            detailTitle.text = data.Name;
            detailBody.text = $"{AugmentData.FamilyName(data.Family)}  ·  {Usage(data, state.UsesLeft(player, viewedSlot))}\n\n{data.Explain()}";
            detailIcon.sprite = Icon(data);
            detailIcon.enabled = detailIcon.sprite != null;
            bool active = data.Dice ? state.DiceAugment == viewedSlot : state.ActionAugment == viewedSlot;
            bool allow = !rivalDetail && canAct && !data.Passive && !(data.Dice && state.DiceLocked);
            bool copy = allow && !active && data.Effect == AugmentEffect.Copy &&
                AugmentRules.CanActivate(state, player, viewedSlot);
            copyLabel.gameObject.SetActive(copy);
            for (int i = 0; i < sourceButtons.Length; i++)
            {
                bool visible = copy && i != state.SelectedDie && state.HasDie(player, i);
                sourceButtons[i].gameObject.SetActive(visible);
                if (visible)
                    sourceButtons[i].GetComponentInChildren<Text>().text =
                        source == i ? $"[{i + 1}번] {state.Die(player, i)}" : $"{i + 1}번 · {state.Die(player, i)}";
            }
            activateButton.gameObject.SetActive(!rivalDetail && !data.Passive);
            activateButton.interactable = allow && (active || AugmentRules.CanActivate(state, player, viewedSlot, source)) &&
                (!copy || source >= 0);
            activationLabel.text = active ? (data.Dice && state.DiceLocked ? "적용 완료" : "활성화 취소") :
                (data.Effect == AugmentEffect.Reroll ? "지금 다시 굴리기" : "활성화");
        }

        public void ChooseSource(int slot)
        {
            source = slot;
            if (details.activeSelf)
                RefreshDetails();
        }

        public void ToggleActivation()
        {
            if (!activateButton.interactable || rivalDetail || state == null)
                return;
            AugmentData data = state.Inventory(session.Player, viewedSlot);
            if ((data.Dice ? state.DiceAugment : state.ActionAugment) == viewedSlot)
                session.Send(data.Dice ? Command.CancelDice : Command.CancelAction);
            else
                session.Send(Command.Activate, viewedSlot, source < 0 ? Array.Empty<int>() : new[] { source });
            CloseDetails();
        }

        public void CloseDetails()
        {
            details.SetActive(false);
            viewedSlot = -1;
            source = -1;
            rivalDetail = false;
        }
    }
}
