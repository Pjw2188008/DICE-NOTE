using System;
using System.Linq;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DiceNote
{
    internal enum RoomStage { Lobby, LoadingMatch, Match }
    internal enum Command { Ready, Loaded, Return, SelectDie, Claim, Reclaim, Pass, Surrender, Sync }

    [Serializable]
    internal sealed class RoomState
    {
        public int Generation;
        public RoomStage Stage;
        public bool GuestPresent;
        public bool HostReady;
        public bool GuestReady;
        public MatchState Match;
        public DicePose[] RollPoses;
    }

    [RequireComponent(typeof(NetworkManager), typeof(UnityTransport))]
    public sealed class RoomSession : MonoBehaviour
    {
        internal const string MainMenu = "MainMenu";
        internal const string RoomLobby = "RoomLobby";
        internal const string GameScene = "GameScene";
        private const string SnapshotMessage = "DiceNote.State.v2";
        private const string CommandMessage = "DiceNote.Command.v2";
        private const string RollMessage = "DiceNote.Roll.v2";
        private const string FullReason = "ROOM_FULL";
        private const string PlayingReason = "ROOM_PLAYING";
        private const double ConnectionSeconds = 20;
        private const int CommandHeaderSize = sizeof(int) * 5;

        [SerializeField] private GameRulesAsset gameRules;
        private NetworkManager network;
        private UnityTransport transport;
        private MatchRules rules;
        private DiceRoller diceRoller;
        private System.Random random = new System.Random();
        private ulong? guestId;
        private bool guestLoaded;
        private bool shuttingDown;
        private bool leaving;
        private bool sceneLoading;
        private double connectionDeadline;
        private double nextSnapshotRequest;
        private double sceneDeadline;
        private double nextRollFrame;
        private int rollingRound;
        private int loadedGeneration = -1;

        internal static RoomSession Instance { get; private set; }
        internal RoomState Room { get; private set; }
        internal int Revision { get; private set; }
        internal string Code { get; private set; } = "";
        internal string Status { get; private set; } = "";
        internal bool Busy { get; private set; }
        internal bool IsLocal { get; private set; }
        private bool IsAuthority => IsLocal || network.IsHost;
        internal int Player => IsLocal ? (Room?.Match?.Actor ?? 0) : network.IsHost ? 0 : 1;
        internal double Now => IsLocal ? Time.unscaledTimeAsDouble : network.ServerTime.Time;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true;
            transport = GetComponent<UnityTransport>();
            network = GetComponent<NetworkManager>();
            network.ConnectionApprovalCallback = Approve;
            network.OnClientConnectedCallback += Connected;
            network.OnClientDisconnectCallback += Disconnected;
            network.OnTransportFailure += TransportFailed;
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        internal void StartLocalMatch()
        {
            if (Busy || Room != null || network.IsListening)
                return;
            IsLocal = true;
            Status = "";
            Room = new RoomState { Generation = 1, Stage = RoomStage.LoadingMatch };
        }

        internal async Task Connect(bool host, string joinCode = "")
        {
            if (Busy || Room != null || network.IsListening)
                return;
            joinCode = joinCode.Trim().ToUpperInvariant();
            if (!host && (joinCode.Length != 6 || !joinCode.All(c =>
                    (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))))
            {
                Status = "영문 또는 숫자로 된 6자리 방 코드를 입력하세요.";
                return;
            }

            Busy = true;
            Status = host ? "방을 만드는 중…" : "방에 접속하는 중…";
            try
            {
                await SignIn(host);
                if (host)
                {
                    Allocation allocation = await RelayService.Instance.CreateAllocationAsync(1);
                    Code = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
                    transport.SetRelayServerData(AllocationUtils.ToRelayServerData(allocation, "dtls"));
                    Room = new RoomState();
                    if (!network.StartHost())
                        throw new InvalidOperationException("호스트 연결을 시작할 수 없습니다.");
                    network.CustomMessagingManager.RegisterNamedMessageHandler(CommandMessage, ReadCommand);
                    Busy = false;
                    Status = "";
                }
                else
                {
                    JoinAllocation allocation = await RelayService.Instance.JoinAllocationAsync(joinCode);
                    Code = joinCode;
                    transport.SetRelayServerData(AllocationUtils.ToRelayServerData(allocation, "dtls"));
                    if (!network.StartClient())
                        throw new InvalidOperationException("참가자 연결을 시작할 수 없습니다.");
                    network.CustomMessagingManager.RegisterNamedMessageHandler(SnapshotMessage, ReadSnapshot);
                    network.CustomMessagingManager.RegisterNamedMessageHandler(RollMessage, ReadRollFrame);
                    connectionDeadline = Time.realtimeSinceStartupAsDouble + ConnectionSeconds;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning(exception.ToString());
                Leave(DescribeConnectionError(exception));
            }
        }

        private static async Task SignIn(bool host)
        {
            // Separate profiles let an Editor and a standalone player share a PC.
            string profile = host ? "DiceNoteHost" : "DiceNoteGuest";
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
                await UnityServices.InitializeAsync(new InitializationOptions().SetProfile(profile));

            IAuthenticationService auth = AuthenticationService.Instance;
            if (auth.Profile != profile)
            {
                if (auth.IsSignedIn)
                    auth.SignOut();
                auth.SwitchProfile(profile);
            }
            if (!auth.IsSignedIn)
                await auth.SignInAnonymouslyAsync();
        }

        private static string DescribeConnectionError(Exception exception)
        {
            if (exception is RelayServiceException relay)
            {
                switch (relay.Reason)
                {
                    case RelayExceptionReason.JoinCodeNotFound:
                    case RelayExceptionReason.AllocationNotFound:
                    case RelayExceptionReason.EntityNotFound:
                    case RelayExceptionReason.Gone:
                        return "방 코드가 올바르지 않거나 방이 만료되었습니다.";
                    case RelayExceptionReason.Conflict:
                        return "방이 가득 찼거나 참가할 수 없는 상태입니다.";
                    case RelayExceptionReason.InactiveProject:
                        return "이 프로젝트에서 릴레이 서비스를 사용할 수 없습니다.";
                }
                if (relay.Message.IndexOf("full", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    relay.Message.IndexOf("capacity", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    relay.Message.IndexOf("maximum number of", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "방이 가득 찼습니다.";
            }
            return "접속에 실패했습니다. 네트워크와 Unity 서비스 설정을 확인하세요.";
        }

        private void Approve(NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = false;
            if (request.ClientNetworkId == NetworkManager.ServerClientId)
            {
                response.Approved = true;
                return;
            }
            response.Approved = !leaving && Room?.Stage == RoomStage.Lobby && !guestId.HasValue;
            if (response.Approved)
                guestId = request.ClientNetworkId;
            else
                response.Reason = guestId.HasValue ? FullReason : PlayingReason;
        }

        private void Connected(ulong id)
        {
            if (!network.IsHost || id == NetworkManager.ServerClientId || leaving)
                return;
            Room.GuestPresent = true;
            Status = "";
            SendSnapshot();
        }

        private void Disconnected(ulong id)
        {
            if (leaving)
                return;
            if (network.IsHost && id == guestId)
            {
                guestId = null;
                guestLoaded = false;
                Room.GuestPresent = Room.GuestReady = Room.HostReady = false;
                Status = "플레이어 B의 연결이 끊겼습니다.";
                if (Room.Stage != RoomStage.Lobby)
                {
                    rules ??= new MatchRules(gameRules.GetValues(), random);
                    rules.Disconnect();
                    Room.Match = rules.State;
                    Room.Stage = RoomStage.Match;
                }
                return;
            }
            if (network.IsHost)
                return;

            string reason = network.DisconnectReason ?? "";
            string message = reason == FullReason || reason.IndexOf("allocation is full", StringComparison.OrdinalIgnoreCase) >= 0
                ? "방이 가득 찼습니다."
                : reason == PlayingReason ? "이미 경기가 시작되었습니다."
                : Room != null ? "방장의 연결이 끊겨 메인 메뉴로 돌아왔습니다."
                : "방에 접속할 수 없습니다. 방이 가득 찼거나 이미 닫혔을 수 있습니다.";
            Leave(message);
        }

        private void TransportFailed() => Leave("네트워크 연결이 끊겨 메인 메뉴로 돌아왔습니다.");

        internal void Leave(string message = "")
        {
            Status = message;
            leaving = true;
            Busy = true;
        }

        private void Update()
        {
            if (leaving)
            {
                if (!shuttingDown)
                {
                    shuttingDown = true;
                    if (network.IsListening)
                        network.Shutdown();
                    return;
                }
                if (network.ShutdownInProgress || network.IsListening)
                    return;

                Room = null;
                rules = null;
                diceRoller = null;
                rollingRound = 0;
                IsLocal = false;
                Code = "";
                guestId = null;
                guestLoaded = false;
                loadedGeneration = -1;
                connectionDeadline = 0;
                leaving = shuttingDown = false;
                Busy = false;
            }

            double realtime = Time.realtimeSinceStartupAsDouble;
            if (Busy && connectionDeadline > 0 && realtime >= connectionDeadline)
            {
                Leave("접속 시간이 초과되었습니다. 방 상태와 네트워크를 확인하세요.");
                return;
            }
            if (Busy && Room == null && network.IsConnectedClient && realtime >= nextSnapshotRequest)
            {
                nextSnapshotRequest = realtime + 1;
                SendToHost(Command.Sync, 0, -1, 0, Array.Empty<int>());
            }

            UpdateScene();
            if (Room == null || !IsAuthority)
                return;
            if (Room.Stage == RoomStage.LoadingMatch)
            {
                if ((IsLocal || guestLoaded) && loadedGeneration == Room.Generation)
                {
                    rules = new MatchRules(gameRules.GetValues(), random);
                    Room.Match = rules.State;
                    Room.Stage = RoomStage.Match;
                    SendSnapshot();
                }
                else if (!IsLocal && realtime >= sceneDeadline)
                {
                    if (guestId.HasValue)
                        network.DisconnectClient(guestId.Value, "경기 화면을 불러오는 시간이 초과되었습니다.");
                    ReturnToRoom();
                    Status = "경기 화면을 불러오는 시간이 초과되었습니다.";
                }
            }
            else if (rules?.State.Rolling == true)
                UpdateRoll(realtime);
            else if (rules != null && rules.Tick(Now))
                SendSnapshot();
        }

        private void FindDiceRoller()
        {
            if (diceRoller == null)
                diceRoller = FindFirstObjectByType<DiceRoller>();
        }

        private void UpdateRoll(double realtime)
        {
            if (rollingRound != rules.State.Round)
            {
                FindDiceRoller();
                if (diceRoller == null || !diceRoller.Begin(rules.State.Dice.Length))
                {
                    Leave("주사위 설정을 불러올 수 없어 메인 메뉴로 돌아갑니다.");
                    return;
                }
                rollingRound = rules.State.Round;
                nextRollFrame = 0;
            }

            int[] dice = diceRoller.Step(Time.unscaledDeltaTime);
            if (dice != null)
            {
                Room.RollPoses = (DicePose[])diceRoller.Poses.Clone();
                rules.AcceptRoll(dice, Now);
                SendSnapshot();
            }
            else if (realtime >= nextRollFrame && guestId.HasValue && Room.GuestPresent)
            {
                nextRollFrame = realtime + 0.075;
                using var writer = new FastBufferWriter(192, Allocator.Temp);
                writer.WriteValueSafe(Room.Generation);
                writer.WriteValueSafe(rollingRound);
                foreach (DicePose pose in diceRoller.Poses)
                {
                    writer.WriteValueSafe(pose.Position);
                    writer.WriteValueSafe(pose.Rotation);
                }
                network.CustomMessagingManager.SendNamedMessage(RollMessage, guestId.Value, writer,
                    NetworkDelivery.UnreliableSequenced);
            }
        }

        private void ReadRollFrame(ulong sender, FastBufferReader reader)
        {
            if (IsAuthority || leaving || sender != NetworkManager.ServerClientId || Room?.Match?.Rolling != true ||
                reader.Length != sizeof(int) * 2 + sizeof(float) * 7 * Room.Match.Dice.Length)
                return;
            reader.ReadValueSafe(out int generation);
            reader.ReadValueSafe(out int round);
            if (generation != Room.Generation || round != Room.Match.Round)
                return;
            var poses = new DicePose[Room.Match.Dice.Length];
            for (int i = 0; i < poses.Length; i++)
            {
                reader.ReadValueSafe(out Vector3 position);
                reader.ReadValueSafe(out Quaternion rotation);
                poses[i] = new DicePose(position, rotation);
            }
            FindDiceRoller();
            diceRoller?.ShowRemote(poses, true);
        }

        private void UpdateScene()
        {
            if (sceneLoading)
                return;
            string target = Room == null ? MainMenu : Room.Stage == RoomStage.Lobby ? RoomLobby : GameScene;
            if (SceneManager.GetActiveScene().name != target)
            {
                sceneLoading = true;
                SceneManager.LoadSceneAsync(target, LoadSceneMode.Single).completed += _ => sceneLoading = false;
                return;
            }
            if (Room?.Stage == RoomStage.LoadingMatch && loadedGeneration != Room.Generation)
            {
                loadedGeneration = Room.Generation;
                if (!IsAuthority)
                    Send(Command.Loaded);
            }
        }

        internal void StartMatch()
        {
            if (!network.IsHost || Room?.Stage != RoomStage.Lobby || !Room.GuestPresent ||
                !Room.HostReady || !Room.GuestReady)
                return;
            Room.Generation++;
            Room.Stage = RoomStage.LoadingMatch;
            guestLoaded = false;
            sceneDeadline = Time.realtimeSinceStartupAsDouble + ConnectionSeconds;
            SendSnapshot();
        }

        internal void Send(Command command, int value = 0, int[] cells = null)
        {
            if (Room == null || leaving)
                return;
            cells ??= Array.Empty<int>();
            int turn = Room.Match?.TurnId ?? -1;
            if (IsAuthority)
            {
                HandleCommand(Player, Room.Generation, turn, command, value, cells);
                return;
            }
            if (network.IsConnectedClient)
                SendToHost(command, Room.Generation, turn, value, cells);
        }

        private void SendToHost(Command command, int generation, int turn, int value, int[] cells)
        {
            using var writer = new FastBufferWriter(CommandHeaderSize + sizeof(int) * cells.Length, Allocator.Temp);
            writer.WriteValueSafe((int)command);
            writer.WriteValueSafe(generation);
            writer.WriteValueSafe(turn);
            writer.WriteValueSafe(value);
            writer.WriteValueSafe(cells.Length);
            foreach (int cell in cells)
                writer.WriteValueSafe(cell);
            network.CustomMessagingManager.SendNamedMessage(CommandMessage, NetworkManager.ServerClientId, writer);
        }

        private void ReadCommand(ulong sender, FastBufferReader reader)
        {
            if (!network.IsHost || leaving || sender != guestId || !Room.GuestPresent ||
                !reader.TryBeginRead(CommandHeaderSize))
                return;
            reader.ReadValueSafe(out int command);
            reader.ReadValueSafe(out int generation);
            reader.ReadValueSafe(out int turn);
            reader.ReadValueSafe(out int value);
            reader.ReadValueSafe(out int count);
            if (count < 0 || count > RuleValues.MaxTargets || reader.Length - reader.Position != count * sizeof(int))
                return;
            var cells = new int[count];
            for (int i = 0; i < count; i++)
                reader.ReadValueSafe(out cells[i]);
            HandleCommand(1, generation, turn, (Command)command, value, cells);
        }

        private void HandleCommand(int player, int generation, int turn, Command command, int value, int[] cells)
        {
            if (command == Command.Sync && player == 1)
            {
                SendSnapshot();
                return;
            }
            if (generation != Room.Generation)
                return;
            if (command == Command.Ready && Room.Stage == RoomStage.Lobby)
            {
                if (player == 0)
                    Room.HostReady = value == 1;
                else
                    Room.GuestReady = value == 1;
                SendSnapshot();
                return;
            }
            if (command == Command.Loaded && player == 1 && Room.Stage == RoomStage.LoadingMatch)
            {
                guestLoaded = true;
                return;
            }
            if (Room.Stage != RoomStage.Match)
                return;
            if (command == Command.Return && Room.Match.End != MatchEnd.None)
            {
                if (IsLocal)
                    Leave();
                else
                    ReturnToRoom();
                return;
            }

            Move? move = command switch
            {
                Command.SelectDie => Move.SelectDie,
                Command.Claim => Move.Claim,
                Command.Reclaim => Move.Reclaim,
                Command.Pass => Move.Pass,
                Command.Surrender => Move.Surrender,
                _ => null
            };
            if (move.HasValue && rules.Request(player, turn, move.Value, value, cells, Now))
                SendSnapshot();
        }

        private void ReturnToRoom()
        {
            Room.Generation++;
            Room.Stage = RoomStage.Lobby;
            Room.Match = null;
            Room.RollPoses = null;
            Room.HostReady = Room.GuestReady = false;
            rules = null;
            diceRoller = null;
            rollingRound = 0;
            SendSnapshot();
        }

        private void SendSnapshot()
        {
            Revision++;
            if (!guestId.HasValue || !Room.GuestPresent)
                return;
            using var writer = new FastBufferWriter(4096, Allocator.Temp);
            writer.WriteValueSafe(JsonUtility.ToJson(Room), true);
            network.CustomMessagingManager.SendNamedMessage(SnapshotMessage, guestId.Value, writer,
                NetworkDelivery.ReliableFragmentedSequenced);
        }

        private void ReadSnapshot(ulong sender, FastBufferReader reader)
        {
            if (network.IsHost || leaving || sender != NetworkManager.ServerClientId)
                return;
            reader.ReadValueSafe(out string json, true);
            RoomState snapshot = JsonUtility.FromJson<RoomState>(json);
            if (snapshot == null)
                return;
            // JsonUtility can deserialize a null inline class as an object with default fields.
            if (snapshot.Stage != RoomStage.Match)
                snapshot.Match = null;
            Room = snapshot;
            if (Room.Match?.Rolling == false && Room.RollPoses?.Length > 0)
            {
                FindDiceRoller();
                diceRoller?.ShowRemote(Room.RollPoses, false);
            }
            Revision++;
            Busy = false;
            connectionDeadline = 0;
            Status = "";
        }
    }
}
