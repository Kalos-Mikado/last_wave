using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LastWave.Config;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LastWave.Network
{
    /// <summary>Where the local player is in the room flow.</summary>
    public enum RoomState
    {
        /// <summary>Not in a room; create or join is possible.</summary>
        Menu,
        /// <summary>A service call is in flight; buttons are hidden.</summary>
        Busy,
        /// <summary>In a room (lobby or game scene).</summary>
        InRoom,
    }

    /// <summary>Story 046: one row of the public room list (what the host published; indexes are resolved against the local <see cref="GameConfig"/>).</summary>
    public sealed class PublicRoom
    {
        /// <summary>Session id used to join (never shown).</summary>
        public string Id;
        /// <summary>Host's in-game name.</summary>
        public string HostName;
        /// <summary>Index into <see cref="GameConfig.Maps"/> the match starts on.</summary>
        public int Map;
        /// <summary>Index into <see cref="GameConfig.Difficulties"/>.</summary>
        public int Difficulty;
        /// <summary>Mode, <see cref="MatchSetup.ModeRun"/> or <see cref="MatchSetup.ModeEndless"/>.</summary>
        public int Mode;
        /// <summary>Players in the room.</summary>
        public int Players;
        /// <summary>Room capacity.</summary>
        public int MaxPlayers;
    }

    /// <summary>Story 046: where the public room query is.</summary>
    public enum RoomListState
    {
        /// <summary>No query has run yet.</summary>
        Idle,
        /// <summary>A query is in flight (Refresh is refused).</summary>
        Loading,
        /// <summary>The last query finished; see <see cref="RoomService.PublicRooms"/>.</summary>
        Loaded,
        /// <summary>The last query failed; <see cref="RoomService.ListMessage"/> says why.</summary>
        Failed,
    }

    /// <summary>
    /// Owns the Multiplayer Services session (Relay + join code) for the local player.
    /// Lives on the NetworkManager prefab, so it survives scene loads with it.
    /// The SDK's default Netcode handler starts and stops the NetworkManager.
    /// Not thread-safe: call from the Unity main thread only.
    /// </summary>
    /// <example>
    /// <code>
    /// var room = NetworkManager.Singleton.GetComponent&lt;RoomService&gt;();
    /// room.CreateRoom();          // host: show room.JoinCode to friends
    /// room.JoinRoom("ABC123");    // friend
    /// if (room.IsHost) room.StartGame();
    /// room.LeaveRoom();
    /// </code>
    /// </example>
    [RequireComponent(typeof(NetworkManager))]
    public sealed class RoomService : MonoBehaviour
    {
        private const string LinkHint =
            "Likely cause: link the project to a Unity project in Project Settings > Services.";

        [SerializeField] private CharacterSelection _characterSelectionPrefab; // story 023: spawned by the server at start

        private NetworkManager _networkManager;
        private ISession _session;
        private bool _leaving;
        private int _lateOnline; // story 025: timed-out creates/joins whose late result is still being cleaned up
        private int _queryRun;      // story 046: id of the newest list query; an older one finishing late changes nothing
        private readonly List<PublicRoom> _publicRooms = new List<PublicRoom>();

        // Story 046: session property keys (the wire format of a public room; a session without HostKey is not ours and is not listed).
        private const string HostKey = "lw_host", MapKey = "lw_map", DifficultyKey = "lw_diff", ModeKey = "lw_mode", StartedKey = "lw_started";

        /// <summary>Story 046 test aid (<c>--fake-rooms</c>): the list is filled with local sample rooms and the service is never called.</summary>
        public static bool DebugFakeRooms { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DebugFakeRooms = false;
        }

        /// <summary>Story 046: where the public room query is.</summary>
        public RoomListState ListState { get; private set; } = RoomListState.Idle;

        /// <summary>Story 046: why the last query failed; empty otherwise.</summary>
        public string ListMessage { get; private set; } = string.Empty;

        /// <summary>Story 046: the rooms from the last query (open, not started, not full). Replaced as a whole; <see cref="ListVersion"/> changes with it.</summary>
        public IReadOnlyList<PublicRoom> PublicRooms => _publicRooms;

        /// <summary>Story 046: changes every time <see cref="PublicRooms"/> is replaced, so a view can cache what it built from it.</summary>
        public int ListVersion { get; private set; }

        /// <summary>Current step of the room flow.</summary>
        public RoomState State { get; private set; } = RoomState.Menu;

        /// <summary>Last status or error text to show the player; empty when none.</summary>
        public string Message { get; private set; } = string.Empty;

        /// <summary>True when the local player created the current room.</summary>
        public bool IsHost => _session != null && _session.IsHost;

        /// <summary>The code friends type to join; null when not in a room.</summary>
        public string JoinCode => _session?.Code;

        /// <summary>Players currently in the room, host included; 0 when not in a room.</summary>
        public int PlayerCount => _session?.PlayerCount ?? 0;

        private void Awake()
        {
            _networkManager = GetComponent<NetworkManager>();
            _networkManager.OnClientStopped += HandleClientStopped;
            _networkManager.OnServerStarted += HandleServerStarted;
        }

        private void OnDestroy()
        {
            _networkManager.OnClientStopped -= HandleClientStopped;
            _networkManager.OnServerStarted -= HandleServerStarted;
        }

        // Story 023: the character selection is spawned as soon as the server (host) starts, so it exists in the lobby.
        // Dynamically spawned objects move to DontDestroyOnLoad on the scene change, so it survives into the Game scene.
        private void HandleServerStarted()
        {
            if (_characterSelectionPrefab == null || CharacterSelection.Instance != null) return;
            var selection = Instantiate(_characterSelectionPrefab);
            selection.GetComponent<NetworkObject>().Spawn(false);
        }

        /// <summary>
        /// Creates a private Relay room and makes this machine the host (listen server).
        /// On success <see cref="State"/> becomes <see cref="RoomState.InRoom"/> and
        /// <see cref="JoinCode"/> is set; on failure <see cref="Message"/> explains why.
        /// </summary>
        public void CreateRoom() => CreateRoom(false, -1, MatchSetup.ModeRun);

        /// <summary>
        /// Story 046: creates the room. A public room (<paramref name="isPublic"/>) is listed on other players' join page with
        /// the host name, the first map, the difficulty and the mode; a private one is exactly as before (join by code only, never listed).
        /// </summary>
        /// <param name="isPublic">True to list the room.</param>
        /// <param name="difficulty">Index into <see cref="GameConfig.Difficulties"/> published with a public room.</param>
        /// <param name="mode"><see cref="MatchSetup.ModeRun"/> or <see cref="MatchSetup.ModeEndless"/>, published with a public room.</param>
        public async void CreateRoom(bool isPublic, int difficulty, int mode)
        {
            if (RefuseWhileLateOnline()) return;
            if (!await SignInAsync()) return;
            var config = GameConfig.Instance;
            var cancel = new CancellationTokenSource();
            bool timedOut = false;
            try
            {
                var options = new SessionOptions
                {
                    MaxPlayers = config.MaxPlayers,
                    IsPrivate = !isPublic, // private: join by code only, never listed. Public is only ever browsed, never auto-joined (no matchmaking)
                }.WithRelayNetwork();
                if (isPublic) options.SessionProperties = await PublicProperties(config, difficulty, mode);
                var create = MultiplayerService.Instance.CreateSessionAsync(options, cancel.Token);
                if (!await CompletesInTime(create, config.OnlineTimeoutSeconds))
                {
                    // Story 025: no answer in time. Cancel it; a late result only cleans itself up and never changes State.
                    // The source is not disposed here: the SDK may still hold its token.
                    timedOut = true;
                    cancel.Cancel();
                    AbandonLate(create);
                    SetState(RoomState.Menu, config.OnlineUnreachableText);
                    return;
                }
                _session = await create;
                SetState(RoomState.InRoom, string.Empty);
            }
            catch (Exception e)
            {
                SetState(RoomState.Menu, IsNetworkFailure(e) ? config.OnlineUnreachableText : $"Could not create the room: {e.Message}");
            }
            finally
            {
                if (!timedOut) cancel.Dispose();
            }
        }

        /// <summary>
        /// Joins the room with the given code as a client. A full room, a wrong code or a
        /// service failure leaves <see cref="State"/> at <see cref="RoomState.Menu"/> with
        /// the reason in <see cref="Message"/>.
        /// </summary>
        /// <param name="code">The join code shown on the host's screen.</param>
        public void JoinRoom(string code)
        {
            code = code?.Trim();
            if (string.IsNullOrEmpty(code))
            {
                SetState(RoomState.Menu, "Enter the room code first.");
                return;
            }
            // null options = the SDK's default join (what the one-argument overload passes).
            JoinAsync(token => MultiplayerService.Instance.JoinSessionByCodeAsync(code, null, token), "No room with that code.");
        }

        /// <summary>
        /// Story 046: joins a room picked from the public list, the same flow and error handling as <see cref="JoinRoom"/>.
        /// A room that is gone or full leaves <see cref="State"/> at <see cref="RoomState.Menu"/> with the reason in <see cref="Message"/>.
        /// </summary>
        /// <param name="sessionId">The <see cref="PublicRoom.Id"/> of the row.</param>
        public void JoinRoomById(string sessionId)
        {
            if (DebugFakeRooms) // test aid: a sample row never reaches the service
            {
                SetState(RoomState.Menu, GameConfig.Instance.PublicRoomGoneText);
                return;
            }
            if (string.IsNullOrEmpty(sessionId))
            {
                SetState(RoomState.Menu, GameConfig.Instance.PublicRoomGoneText);
                return;
            }
            JoinAsync(token => MultiplayerService.Instance.JoinSessionByIdAsync(sessionId, null, token), GameConfig.Instance.PublicRoomGoneText);
        }

        private async void JoinAsync(Func<CancellationToken, Task<ISession>> start, string notFoundText)
        {
            if (RefuseWhileLateOnline()) return;
            if (!await SignInAsync()) return;
            var config = GameConfig.Instance;
            var cancel = new CancellationTokenSource();
            bool timedOut = false;
            try
            {
                var join = start(cancel.Token);
                if (!await CompletesInTime(join, config.OnlineTimeoutSeconds))
                {
                    timedOut = true; // story 025: see CreateRoom
                    cancel.Cancel();
                    AbandonLate(join);
                    SetState(RoomState.Menu, config.OnlineUnreachableText);
                    return;
                }
                _session = await join;
                SetState(RoomState.InRoom, string.Empty);
            }
            catch (SessionException e) when (e.Error == SessionError.SessionNotFound)
            {
                SetState(RoomState.Menu, notFoundText);
            }
            // UNVERIFIED: the SDK maps Lobby's LobbyFull to SessionError.Unknown and keeps only the
            // message text (LobbyConverter.ToSessionException), so "full" in the message is the only signal.
            catch (Exception e) when (e.Message.IndexOf("full", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                SetState(RoomState.Menu, $"The room is full ({GameConfig.Instance.MaxPlayers} players max).");
            }
            catch (Exception e)
            {
                SetState(RoomState.Menu, IsNetworkFailure(e) ? config.OnlineUnreachableText : $"Could not join the room: {e.Message}");
            }
            finally
            {
                if (!timedOut) cancel.Dispose();
            }
        }

        // Story 046: the public properties of a new room. Host name = the Authentication player name (anonymous sign-in generates
        // one, e.g. "Name#1234"), or GameConfig.PublicHostFallbackName when it has none or cannot be fetched in time.
        private async Task<Dictionary<string, SessionProperty>> PublicProperties(GameConfig config, int difficulty, int mode)
        {
            string name = null;
            try
            {
                name = AuthenticationService.Instance.PlayerName;
                if (string.IsNullOrWhiteSpace(name))
                {
                    var fetch = AuthenticationService.Instance.GetPlayerNameAsync();
                    if (await CompletesInTime(fetch, config.OnlineTimeoutSeconds)) name = await fetch;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Could not read the player name, using the fallback: {e.Message}");
            }
            if (string.IsNullOrWhiteSpace(name)) name = config.PublicHostFallbackName;
            const VisibilityPropertyOptions visible = VisibilityPropertyOptions.Public;
            return new Dictionary<string, SessionProperty>
            {
                [HostKey] = new SessionProperty(name, visible),
                [MapKey] = new SessionProperty("0", visible), // the match always starts on the first map
                [DifficultyKey] = new SessionProperty(Mathf.Max(0, difficulty).ToString(), visible),
                [ModeKey] = new SessionProperty(mode == MatchSetup.ModeEndless ? "1" : "0", visible),
                [StartedKey] = new SessionProperty("0", visible),
            };
        }

        /// <summary>
        /// Story 046: asks the service for the public rooms that have not started and are not full. Called when the join page opens and
        /// on Refresh only (no polling). Ignored while a query is running. Sets <see cref="ListState"/>, <see cref="PublicRooms"/>
        /// and <see cref="ListMessage"/>; it never changes <see cref="State"/>. With <see cref="DebugFakeRooms"/> it fills three samples.
        /// </summary>
        public async void RefreshPublicRooms()
        {
            if (ListState == RoomListState.Loading) return;
            var config = GameConfig.Instance;
            if (DebugFakeRooms)
            {
                var samples = new List<PublicRoom>
                {
                    new PublicRoom { Id = "fake-1", HostName = "Olive#1234", Map = 0, Difficulty = 0, Mode = MatchSetup.ModeRun, Players = 1, MaxPlayers = config.MaxPlayers },
                    new PublicRoom { Id = "fake-2", HostName = "Desert#5678", Map = 0, Difficulty = 1, Mode = MatchSetup.ModeEndless, Players = 3, MaxPlayers = config.MaxPlayers },
                    new PublicRoom { Id = "fake-3", HostName = "Slate#9012", Map = 0, Difficulty = 2, Mode = MatchSetup.ModeRun, Players = 2, MaxPlayers = config.MaxPlayers },
                };
                SetRooms(samples);
                ListState = RoomListState.Loaded;
                ListMessage = string.Empty;
                return;
            }
            int run = ++_queryRun;
            ListState = RoomListState.Loading;
            ListMessage = string.Empty;
            var cancel = new CancellationTokenSource();
            bool timedOut = false;
            try
            {
                // Sign in without touching State: the Join page stays up while the list loads.
                if (Application.internetReachability == NetworkReachability.NotReachable) throw new TimeoutException("offline");
                if (!await CompletesInTime(SignInCoreAsync(), config.OnlineTimeoutSeconds)) throw new TimeoutException("sign-in");
                var options = new QuerySessionsOptions { Count = config.PublicListQueryCount };
                // Rooms with no free slot are dropped by the service; started rooms are dropped below (property and IsLocked).
                options.FilterOptions.Add(new FilterOption(FilterField.AvailableSlots, "0", FilterOperation.Greater));
                var query = MultiplayerService.Instance.QuerySessionsAsync(options, cancel.Token);
                if (!await CompletesInTime(query, config.OnlineTimeoutSeconds))
                {
                    timedOut = true;
                    cancel.Cancel();
                    throw new TimeoutException("query");
                }
                var result = await query;
                var rooms = new List<PublicRoom>();
                foreach (var info in result.Sessions)
                {
                    var room = ToPublicRoom(info);
                    if (room != null) rooms.Add(room);
                }
                if (run != _queryRun) return;
                SetRooms(rooms);
                ListState = RoomListState.Loaded;
            }
            catch (Exception e)
            {
                if (run != _queryRun) return;
                Debug.LogWarning($"Public room query failed: {e.Message}");
                SetRooms(new List<PublicRoom>());
                ListState = RoomListState.Failed;
                ListMessage = e is TimeoutException || IsNetworkFailure(e) ? config.OnlineUnreachableText : config.PublicListErrorText;
            }
            finally
            {
                if (!timedOut) cancel.Dispose();
            }
        }

        private void SetRooms(List<PublicRoom> rooms)
        {
            _publicRooms.Clear();
            _publicRooms.AddRange(rooms);
            ListVersion++;
        }

        // Story 046: a listable room from a query row, or null (not ours, locked, started, full, or malformed).
        private static PublicRoom ToPublicRoom(ISessionInfo info)
        {
            var p = info.Properties;
            if (p == null || !p.TryGetValue(HostKey, out var host)) return null; // not a Last Wave room
            if (info.IsLocked || info.AvailableSlots <= 0) return null;
            if (p.TryGetValue(StartedKey, out var started) && started.Value == "1") return null;
            return new PublicRoom
            {
                Id = info.Id,
                HostName = host.Value,
                Map = IntProperty(p, MapKey),
                Difficulty = IntProperty(p, DifficultyKey),
                Mode = IntProperty(p, ModeKey),
                Players = info.MaxPlayers - info.AvailableSlots,
                MaxPlayers = info.MaxPlayers,
            };
        }

        private static int IntProperty(IReadOnlyDictionary<string, SessionProperty> p, string key) =>
            p.TryGetValue(key, out var v) && int.TryParse(v.Value, out int n) ? Mathf.Max(0, n) : 0;

        // Story 025: true when the task finished within the time. A task still running is left alone.
        private static async Task<bool> CompletesInTime(Task task, float seconds)
        {
            var delay = Task.Delay(TimeSpan.FromSeconds(Mathf.Max(1f, seconds)));
            return await Task.WhenAny(task, delay) == task;
        }

        // Story 025: a create/join that answered after its time limit (already cancelled). The SDK starts the network
        // inside the call, so a late success is a live Relay host or client: it is left again at once. Until that
        // cleanup has finished, _lateOnline > 0 and no new room may start (RefuseWhileLateOnline).
        // Nothing here sets State or Message.
        private async void AbandonLate<T>(Task<T> late) where T : ISession
        {
            _lateOnline++;
            try
            {
                var session = await late;
                if (session.IsHost) await session.AsHost().DeleteAsync();
                else await session.LeaveAsync();
            }
            catch (Exception e)
            {
                // Cancelled or failed late (the usual case), or the cleanup itself failed.
                if (!(e is OperationCanceledException)) Debug.LogWarning($"Late online attempt ended with: {e.Message}");
            }
            finally
            {
                _lateOnline--;
            }
        }

        // Story 025: true (with the reason shown) while a timed-out online attempt is still being cleaned up.
        private bool RefuseWhileLateOnline()
        {
            if (_lateOnline <= 0) return false;
            SetState(RoomState.Menu, GameConfig.Instance.OnlineCleanupText);
            return true;
        }

        // A failure counts as "offline" when the service says so, or when the device has no network at all:
        // with the network off the services can fail with other errors (seen: "Player is not authorized").
        private static bool IsNetworkFailure(Exception e)
        {
            if (Application.internetReachability == NetworkReachability.NotReachable) return true;
            return e is RequestFailedException r
                && (r.ErrorCode == CommonErrorCodes.TransportError || r.ErrorCode == CommonErrorCodes.Timeout);
        }

        /// <summary>
        /// Host only: loads the game scene for everyone through the Netcode scene manager.
        /// Does nothing on a client.
        /// </summary>
        public void StartGame()
        {
            if (!IsHost) return;
            // Story 023: anyone who has not chosen (the gated Start should prevent it) gets the first free character.
            if (CharacterSelection.Instance != null) CharacterSelection.Instance.ServerAssignMissing();
            MarkStarted();
            _networkManager.SceneManager.LoadScene(GameConfig.Instance.GameSceneName, LoadSceneMode.Single);
        }

        // Story 046: a public room drops out of the list once the game starts. The room is NOT locked (a room code still works
        // as before); the "started" property is what the list filters on. Fire and forget: a failure only leaves the room listed.
        private async void MarkStarted()
        {
            try
            {
                if (!(_session is IHostSession host) || host.IsPrivate) return;
                host.SetProperty(StartedKey, new SessionProperty("1", VisibilityPropertyOptions.Public));
                await host.SavePropertiesAsync();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Could not mark the room as started: {e.Message}");
            }
        }

        /// <summary>
        /// Leaves the room and returns to the menu scene. When the host leaves, the room is
        /// deleted and every client is sent back to the menu with a message.
        /// </summary>
        public async void LeaveRoom()
        {
            if (_leaving) return; // already leaving (a double click on a button)
            if (_session == null) return; // not in a room
            var session = _session;
            _leaving = true;
            SetState(RoomState.Busy, "Leaving...");
            try
            {
                if (session.IsHost) await session.AsHost().DeleteAsync();
                else await session.LeaveAsync();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Leaving the room failed, returning to the menu anyway: {e.Message}");
            }
            _session = null;
            _leaving = false;
            ReturnToMenu(string.Empty);
        }

        private async Task<bool> SignInAsync()
        {
            var config = GameConfig.Instance;
            // No network at all: say so at once instead of calling the online services.
            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                SetState(RoomState.Menu, config.OnlineUnreachableText);
                return false;
            }
            SetState(RoomState.Busy, "Connecting...");
            try
            {
                // Story 025: with no internet the SDK can wait a long time; give up after the configured time.
                // A sign-in that finishes later changes nothing here (it only leaves the SDK signed in).
                if (!await CompletesInTime(SignInCoreAsync(), config.OnlineTimeoutSeconds))
                {
                    SetState(RoomState.Menu, config.OnlineUnreachableText);
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                SetState(RoomState.Menu, IsNetworkFailure(e)
                    ? config.OnlineUnreachableText
                    : $"Unity Services sign-in failed: {e.Message}\n{LinkHint}");
                return false;
            }
        }

        private static async Task SignInCoreAsync()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                // A fresh profile per launch gives each running copy its own anonymous player,
                // so two copies on one PC can join each other while testing.
                var profile = "p" + Guid.NewGuid().ToString("N").Substring(0, 16);
                await UnityServices.InitializeAsync(new InitializationOptions().SetProfile(profile));
            }
            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }
        }

        // The network stopped without LeaveRoom: on a client the host left (or the link dropped).
        // UNVERIFIED: that a host quitting fires OnClientStopped on every client through Relay,
        // and that LeaveAsync after it only throws (it is caught) rather than hanging.
        private async void HandleClientStopped(bool wasHost)
        {
            if (_leaving) return;
            if (_session == null) return;
            var session = _session;
            _session = null;
            ReturnToMenu(wasHost
                ? "The connection to the room was lost."
                : "The host left the room, so the game ended.");
            try
            {
                await session.LeaveAsync();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Session cleanup after the host left failed: {e.Message}");
            }
        }

        private void ReturnToMenu(string message)
        {
            SetState(RoomState.Menu, message);
            var menu = GameConfig.Instance.MenuSceneName;
            if (SceneManager.GetActiveScene().name != menu)
            {
                SceneManager.LoadScene(menu);
            }
        }

        private void SetState(RoomState state, string message)
        {
            State = state;
            Message = message;
        }
    }
}
