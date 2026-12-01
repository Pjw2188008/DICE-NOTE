using UnityEngine;
using UnityEngine.UI;

namespace DiceNote
{
    public sealed class LobbyUI : MonoBehaviour
    {
        [Header("공용 상태 안내")]
        [SerializeField] private Text status;

        [Header("메인 메뉴")]
        [SerializeField] private InputField codeInput;
        [SerializeField] private Button createRoom;
        [SerializeField] private Button joinRoom;
        [SerializeField] private Button localMatch;

        [Header("대기방")]
        [SerializeField] private Text roomCode;
        [SerializeField] private Text hostInfo;
        [SerializeField] private Text guestInfo;
        [SerializeField] private Text readyCaption;
        [SerializeField] private Button readyButton;
        [SerializeField] private Button startButton;

        private string notice;
        private double noticeUntil;

        private void Update()
        {
            RoomSession session = RoomSession.Instance;
            if (session == null)
                return;
            status.text = Time.unscaledTimeAsDouble < noticeUntil ? notice : session.Status;
            if (codeInput != null)
            {
                bool available = !session.Busy && session.Room == null;
                codeInput.interactable = createRoom.interactable = joinRoom.interactable = localMatch.interactable = available;
                return;
            }

            RoomState room = session.Room;
            if (room == null)
                return;
            int player = session.Player;
            roomCode.text = session.Code;
            hostInfo.text = PlayerLabel("플레이어 A", "방장", player == 0, room.HostReady);
            guestInfo.text = room.GuestPresent
                ? PlayerLabel("플레이어 B", "참가자", player == 1, room.GuestReady)
                : "플레이어 B\n참가자 대기 중";
            bool ready = player == 0 ? room.HostReady : room.GuestReady;
            readyCaption.text = ready ? "준비 취소" : "준비";
            readyButton.interactable = room.Stage == RoomStage.Lobby && !session.Busy;
            startButton.gameObject.SetActive(player == 0);
            startButton.interactable = readyButton.interactable && room.GuestPresent && room.HostReady && room.GuestReady;
        }

        private static string PlayerLabel(string name, string role, bool local, bool ready) =>
            name + (local ? " (나)" : "") + "\n" + role + "   /   " + (ready ? "준비 완료" : "준비 중");

        public void StartLocalMatch() => RoomSession.Instance?.StartLocalMatch();

        public async void CreateRoom()
        {
            if (RoomSession.Instance != null)
                await RoomSession.Instance.Connect(true);
        }

        public async void JoinRoom()
        {
            if (RoomSession.Instance != null)
                await RoomSession.Instance.Connect(false, codeInput.text);
        }

        public void CopyCode()
        {
            if (RoomSession.Instance == null || string.IsNullOrEmpty(RoomSession.Instance.Code))
                return;
            GUIUtility.systemCopyBuffer = RoomSession.Instance.Code;
            notice = "방 코드를 복사했습니다.";
            noticeUntil = Time.unscaledTimeAsDouble + 2;
        }

        public void ToggleReady()
        {
            RoomSession session = RoomSession.Instance;
            if (session?.Room == null)
                return;
            bool ready = session.Player == 0 ? session.Room.HostReady : session.Room.GuestReady;
            session.Send(Command.Ready, ready ? 0 : 1);
        }

        public void StartMatch() => RoomSession.Instance?.StartMatch();
        public void LeaveRoom() => RoomSession.Instance?.Leave();
    }
}
