using System;
using LastWave.Config;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Network
{
    /// <summary>Story 026, story 050: the match state: the difficulty the host chose and the map the run is on now. Indices into <see cref="GameConfig"/>.</summary>
    public struct MatchChoice : INetworkSerializable, IEquatable<MatchChoice>
    {
        /// <summary>Index into <see cref="GameConfig.Maps"/>: the map the run is on now (story 050: changes during the run, server-written).</summary>
        public int Map;

        /// <summary>Index into <see cref="GameConfig.Difficulties"/>; below 0 means <see cref="GameConfig.DefaultDifficultyIndex"/>.</summary>
        public int Difficulty;

        /// <summary>Story 045: the mode, <see cref="MatchSetup.ModeRun"/> (0, the normal run) or <see cref="MatchSetup.ModeEndless"/> (1).</summary>
        public int Mode;

        /// <summary>Map 0, the default difficulty and the normal run: the start of a run.</summary>
        public static MatchChoice Default => new MatchChoice { Map = 0, Difficulty = -1, Mode = MatchSetup.ModeRun };

        /// <inheritdoc />
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Map);
            serializer.SerializeValue(ref Difficulty);
            serializer.SerializeValue(ref Mode);
        }

        /// <inheritdoc />
        public bool Equals(MatchChoice other) => Map == other.Map && Difficulty == other.Difficulty && Mode == other.Mode;
    }

    /// <summary>
    /// Story 026, story 050 (<c>design/game-brief.md</c> Features 26-28, 50): the difficulty of the session and the map the
    /// run is on now, server-authoritative. It sits on the same session NetworkObject as <see cref="CharacterSelection"/> (one prefab,
    /// spawned by <see cref="RoomService"/> when the server starts), so it exists in the lobby, survives the Game scene load
    /// (dynamically spawned objects move to DontDestroyOnLoad) and survives Restart. The server writes; everyone reads.
    /// <para>
    /// The host chooses the difficulty in the lobby flow, before <see cref="RoomService.StartGame"/> loads the Game scene. The map is
    /// driven by the run: <c>WaveManager</c> sets it at the start of a run (map 1, or the map of <c>--start-level</c>) and at each
    /// map change (<see cref="ServerSetMap"/>). A client normally has the value before its Game scene starts, but the network
    /// variable and the scene load travel separately, so every reader (map, walls, wall, enemy art) also listens to
    /// <see cref="Changed"/> and re-applies the map; that is also how the map switches on every machine mid-run.
    /// </para>
    /// <para>
    /// Debug/test: the host can choose the difficulty from the command line, <c>--difficulty easy|medium|hard</c>
    /// (parsed by <c>ScreenshotOnArg</c> into <see cref="CommandLineDifficulty"/>, applied on the server at spawn).
    /// </para>
    /// </summary>
    /// <example>
    /// <code>
    /// MatchSetup.Instance.ServerChooseDifficulty(2);              // host, before the game starts
    /// var map = MatchSetup.CurrentMap(GameConfig.Instance);       // anyone, any time
    /// </code>
    /// </example>
    public sealed class MatchSetup : NetworkBehaviour
    {
        /// <summary>Story 045: <see cref="MatchChoice.Mode"/> of the normal run (<see cref="GameConfig.TotalLevels"/> levels, won by the last boss).</summary>
        public const int ModeRun = 0;

        /// <summary>Story 045: <see cref="MatchChoice.Mode"/> of Endless (no last level, no win).</summary>
        public const int ModeEndless = 1;

        private readonly NetworkVariable<MatchChoice> _choice = new NetworkVariable<MatchChoice>(MatchChoice.Default);

        /// <summary>The live setup of the current session; null when none is spawned (not in a session).</summary>
        public static MatchSetup Instance { get; private set; }

        /// <summary>
        /// Raised on every machine when the choice changes, and once when the setup spawns. Static, so scene objects can
        /// subscribe before <see cref="Instance"/> exists.
        /// </summary>
        public static event Action Changed;

        /// <summary>
        /// A difficulty index given on the command line (set by <c>ScreenshotOnArg</c> at boot); below 0 when not given.
        /// Applied by the server when the setup spawns; clients ignore it.
        /// </summary>
        public static int CommandLineDifficulty { get; set; } = -1;

        /// <summary>Story 045: <c>--endless</c> was given on the command line (set by <c>ScreenshotOnArg</c>); the host starts in Endless. Clients ignore it.</summary>
        public static bool CommandLineEndless { get; set; }

        // Domain reload is off in the editor: statics survive Stop/Play, so clear them at the start of every run.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            Changed = null;
            CommandLineDifficulty = -1;
            CommandLineEndless = false;
        }

        /// <summary>The raw choice as synced (not clamped). Prefer the static resolvers, which also work with no session.</summary>
        public MatchChoice Choice => _choice.Value;

        /// <inheritdoc />
        public override void OnNetworkSpawn()
        {
            Instance = this;
            _choice.OnValueChanged += HandleChoiceChanged;
            if (IsServer && CommandLineDifficulty >= 0) ServerChooseDifficulty(CommandLineDifficulty);
            if (IsServer && CommandLineEndless) ServerChooseMode(ModeEndless);
            Changed?.Invoke();
        }

        /// <inheritdoc />
        public override void OnNetworkDespawn()
        {
            _choice.OnValueChanged -= HandleChoiceChanged;
            if (Instance == this) Instance = null;
            Changed?.Invoke(); // readers fall back to the default (map 1)
        }

        private static void HandleChoiceChanged(MatchChoice previous, MatchChoice current) => Changed?.Invoke();

        /// <summary>
        /// Server only: sets the difficulty (the map stays). Returns false (and changes nothing) on a client or when the index is
        /// out of range. Call it before <see cref="RoomService.StartGame"/>; the waves of a run are built from it when the run starts.
        /// </summary>
        /// <param name="difficulty">Index into <see cref="GameConfig.Difficulties"/>, or below 0 for the default.</param>
        public bool ServerChooseDifficulty(int difficulty)
        {
            if (!IsServer) return false;
            var config = GameConfig.Instance;
            if (config.Difficulties != null && difficulty >= config.Difficulties.Length)
            {
                Debug.LogWarning($"MatchSetup: difficulty index {difficulty} is out of range; choice ignored.");
                return false;
            }
            var choice = _choice.Value;
            choice.Difficulty = difficulty;
            choice.Map = 0; // a new game from the same lobby starts on map 1, not on the map the last run ended
            _choice.Value = choice;
            Debug.Log($"MatchSetup: difficulty {DifficultyIndex(config)}.");
            return true;
        }

        /// <summary>
        /// Server only (story 045): sets the mode (<see cref="ModeRun"/> or <see cref="ModeEndless"/>); the map and difficulty stay. Call it before
        /// <see cref="RoomService.StartGame"/>; the run reads it when it starts (and again on Restart). Returns false on a client or an unknown mode.
        /// </summary>
        /// <param name="mode"><see cref="ModeRun"/> or <see cref="ModeEndless"/>.</param>
        public bool ServerChooseMode(int mode)
        {
            if (!IsServer) return false;
            if (mode != ModeRun && mode != ModeEndless)
            {
                Debug.LogWarning($"MatchSetup: mode {mode} is unknown; choice ignored.");
                return false;
            }
            var choice = _choice.Value;
            choice.Mode = mode;
            _choice.Value = choice;
            Debug.Log($"MatchSetup: mode {(mode == ModeEndless ? "endless" : "run")}.");
            return true;
        }

        /// <summary>Story 045: the current match is Endless (false with no session). Same value on every machine.</summary>
        /// <param name="config">The game config (unused today; keeps the resolver signature uniform).</param>
        public static bool IsEndless(GameConfig config) => Resolve(config).Mode == ModeEndless;

        /// <summary>
        /// Server only (story 050): sets the map the run is on; every machine re-applies it through <see cref="Changed"/>.
        /// Returns false (and changes nothing) on a client or when the index is out of range.
        /// </summary>
        /// <param name="map">Index into <see cref="GameConfig.Maps"/>.</param>
        public bool ServerSetMap(int map)
        {
            if (!IsServer) return false;
            var config = GameConfig.Instance;
            if (config.Maps == null || map < 0 || map >= config.Maps.Length)
            {
                Debug.LogWarning($"MatchSetup: map index {map} is out of range; ignored.");
                return false;
            }
            var choice = _choice.Value;
            choice.Map = map;
            _choice.Value = choice;
            Debug.Log($"MatchSetup: map {map + 1}.");
            return true;
        }

        /// <summary>The current choice with every index made valid against <paramref name="config"/>; the default when there is no session.</summary>
        /// <param name="config">The game config.</param>
        public static MatchChoice Resolve(GameConfig config)
        {
            var choice = Instance != null && Instance.IsSpawned ? Instance._choice.Value : MatchChoice.Default;
            int maps = config.Maps != null ? config.Maps.Length : 0;
            choice.Map = maps > 0 ? Mathf.Clamp(choice.Map, 0, maps - 1) : 0;
            choice.Difficulty = DifficultyIndexFor(config, choice.Difficulty);
            choice.Mode = choice.Mode == ModeEndless ? ModeEndless : ModeRun;
            return choice;
        }

        /// <summary>The map the run is on now (map 1 when there is no session). Never null while <see cref="GameConfig.Maps"/> has an entry; a bare default otherwise.</summary>
        /// <param name="config">The game config.</param>
        public static MapDefinition CurrentMap(GameConfig config)
        {
            if (config.Maps == null || config.Maps.Length == 0 || config.Maps[0] == null) return FallbackMap;
            return config.Maps[Resolve(config).Map] ?? config.Maps[0];
        }

        /// <summary>The difficulty of the current match; a neutral one (all 1) when the list is empty.</summary>
        /// <param name="config">The game config.</param>
        public static DifficultyDefinition CurrentDifficulty(GameConfig config)
        {
            if (config.Difficulties == null || config.Difficulties.Length == 0) return NeutralDifficulty;
            return config.Difficulties[Resolve(config).Difficulty] ?? NeutralDifficulty;
        }

        /// <summary>The difficulty index in use (resolved against the config).</summary>
        /// <param name="config">The game config.</param>
        public static int DifficultyIndex(GameConfig config) => Resolve(config).Difficulty;

        private static int DifficultyIndexFor(GameConfig config, int index)
        {
            int count = config.Difficulties != null ? config.Difficulties.Length : 0;
            if (count == 0) return 0;
            if (index < 0 || index >= count) index = config.DefaultDifficultyIndex;
            return Mathf.Clamp(index, 0, count - 1);
        }

        private static readonly MapDefinition FallbackMap = new MapDefinition();
        private static readonly DifficultyDefinition NeutralDifficulty = new DifficultyDefinition();
    }
}
