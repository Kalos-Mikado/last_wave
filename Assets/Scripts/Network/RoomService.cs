using System;
using System.Threading;
using System.Threading.Tasks;
using LastWave.Config;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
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

    /// <summary>
    /// Owns the Multiplayer Services session (Relay + join code) for the local player.
    /// Lives on the NetworkManager prefab, so it survives scene loads with it.
    /// For online rooms the SDK's default Netcode handler starts and stops the NetworkManager; only the offline solo
    /// game (story 025, <see cref="StartSolo"/>) calls <c>NetworkManager.StartHost</c> and <c>Shutdown</c> itself.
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
        private bool _solo; // story 025: a local loopback host, no Unity Services, no Relay

        /// <summary>True while an offline solo game (story 025) is the current room.</summary>
        public bool IsSolo => _solo;

        /// <summary>Current step of the room flow.</summary>
        public RoomState State { get; private set; } = RoomState.Menu;

        /// <summary>Last status or error text to show the player; empty when none.</summary>
        public string Message { get; private set; } = string.Empty;

        /// <summary>True when the local player created the current room.</summary>
        public bool IsHost => _solo || (_session != null && _session.IsHost);

        /// <summary>The code friends type to join; null when not in a room or in a solo game.</summary>
        public string JoinCode => _solo ? null : _session?.Code;

        /// <summary>Players currently in the room, host included; 0 when not in a room.</summary>
        public int PlayerCount => _solo ? _networkManager.ConnectedClientsList.Count : _session?.PlayerCount ?? 0;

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
        public async void CreateRoom()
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
                    IsPrivate = true, // join by code only, never listed (no matchmaking)
                }.WithRelayNetwork();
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
        public async void JoinRoom(string code)
        {
            code = code?.Trim();
            if (string.IsNullOrEmpty(code))
            {
                SetState(RoomState.Menu, "Enter the room code first.");
                return;
            }
            if (RefuseWhileLateOnline()) return;
            if (!await SignInAsync()) return;
            var config = GameConfig.Instance;
            var cancel = new CancellationTokenSource();
            bool timedOut = false;
            try
            {
                // null options = the SDK's default join (what the one-argument overload passes).
                var join = MultiplayerService.Instance.JoinSessionByCodeAsync(code, null, cancel.Token);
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
                SetState(RoomState.Menu, "No room with that code.");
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

        /// <summary>
        /// Story 025: starts an offline solo game. This machine becomes a host on a loopback port (127.0.0.1, direct
        /// UnityTransport, no Relay) and never touches Unity Services, so it works with the network unplugged.
        /// On success <see cref="State"/> is <see cref="RoomState.InRoom"/> (the lobby with character select), with
        /// <see cref="IsHost"/> true and <see cref="JoinCode"/> null; on failure it is <see cref="RoomState.Menu"/> with a message.
        /// The port is random in a configured range and the next one is tried when binding fails, so two copies on one PC can both run solo.
        /// </summary>
        /// <example><code>room.StartSolo(); // then, in the lobby: room.StartGame(); ... room.LeaveRoom();</code></example>
        public async void StartSolo()
        {
            if (State != RoomState.Menu || _solo || _session != null || _leaving) return;
            if (RefuseWhileLateOnline()) return;
            var config = GameConfig.Instance;
            SetState(RoomState.Busy, config.SoloStartingText);

            var transport = _networkManager.NetworkConfig.NetworkTransport as UnityTransport;
            if (transport == null || !await WaitForShutdown(config.SoloShutdownWaitSeconds) || _networkManager.IsListening)
            {
                SetState(RoomState.Menu, config.SoloStartFailedText);
                return;
            }

            int min = Mathf.Clamp(config.SoloPortMin, 1024, 65535);
            int max = Mathf.Clamp(config.SoloPortMax, min, 65535);
            for (int attempt = 0; attempt < Mathf.Max(1, config.SoloPortAttempts); attempt++)
            {
                ushort port = (ushort)UnityEngine.Random.Range(min, max + 1);
                // SetConnectionData also switches the transport's protocol back to direct UnityTransport (a previous
                // online session leaves it on Relay) and makes the server listen on loopback only.
                transport.SetConnectionData(true, "127.0.0.1", port, "127.0.0.1"); // true: -port/-ip command-line args do not pin every retry
                if (_networkManager.StartHost())
                {
                    _solo = true;
                    Debug.Log($"[Solo] offline host started on 127.0.0.1:{port}");
                    SetState(RoomState.InRoom, string.Empty);
                    return;
                }
                if (!await WaitForShutdown(config.SoloShutdownWaitSeconds)) break; // port taken: the failed start shuts down, then try the next one
            }
            SetState(RoomState.Menu, config.SoloStartFailedText);
        }

        // Waits (next frames) until a Shutdown in progress has finished; false when it did not within the time.
        private async Task<bool> WaitForShutdown(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (_networkManager.ShutdownInProgress)
            {
                if (Time.realtimeSinceStartup > end) return false;
                await Task.Yield();
            }
            return true;
        }

        // Story 025: true when the task finished within the time. A task still running is left alone.
        private static async Task<bool> CompletesInTime(Task task, float seconds)
        {
            var delay = Task.Delay(TimeSpan.FromSeconds(Mathf.Max(1f, seconds)));
            return await Task.WhenAny(task, delay) == task;
        }

        // Story 025: a create/join that answered after its time limit (already cancelled). The SDK starts the network
        // inside the call, so a late success is a live Relay host or client: it is left again at once. Until that
        // cleanup has finished, _lateOnline > 0 and no new room or solo game may start (RefuseWhileLateOnline).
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
            _networkManager.SceneManager.LoadScene(GameConfig.Instance.GameSceneName, LoadSceneMode.Single);
        }

        /// <summary>
        /// Leaves the room and returns to the menu scene. When the host leaves, the room is
        /// deleted and every client is sent back to the menu with a message.
        /// </summary>
        public async void LeaveRoom()
        {
            if (_leaving) return; // already leaving (a double click on a button)
            if (_solo)
            {
                // Story 025: no session to close; stop the local host, wait for the shutdown to finish, then the menu.
                _leaving = true;
                SetState(RoomState.Busy, "Leaving...");
                _networkManager.Shutdown();
                await WaitForShutdown(GameConfig.Instance.SoloShutdownWaitSeconds);
                _solo = false;
                _leaving = false;
                ReturnToMenu(string.Empty);
                return;
            }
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
            if (_solo)
            {
                // Story 025: the local host stopped without LeaveRoom (not expected); fall back to the menu.
                _solo = false;
                ReturnToMenu(string.Empty);
                return;
            }
            if (_session == null) return; // also a failed solo start attempt: _solo is set only after StartHost succeeded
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
