using System;
using LastWave.Config;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Network
{
    /// <summary>Story 026: the match the host chose: a map, a stage of it (or Free Play) and a difficulty. Indices into <see cref="GameConfig"/>.</summary>
    public struct MatchChoice : INetworkSerializable, IEquatable<MatchChoice>
    {
        /// <summary>Index into <see cref="GameConfig.Maps"/>.</summary>
        public int Map;

        /// <summary>Index into the map's <see cref="MapDefinition.Stages"/>, or <see cref="MatchSetup.FreePlayStage"/> (-1) for Free Play.</summary>
        public int Stage;

        /// <summary>Index into <see cref="GameConfig.Difficulties"/>; below 0 means <see cref="GameConfig.DefaultDifficultyIndex"/>.</summary>
        public int Difficulty;

        /// <summary>Map 0, Free Play, the default difficulty: the game as it was before story 026.</summary>
        public static MatchChoice Default => new MatchChoice { Map = 0, Stage = MatchSetup.FreePlayStage, Difficulty = -1 };

        /// <inheritdoc />
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Map);
            serializer.SerializeValue(ref Stage);
            serializer.SerializeValue(ref Difficulty);
        }

        /// <inheritdoc />
        public bool Equals(MatchChoice other) => Map == other.Map && Stage == other.Stage && Difficulty == other.Difficulty;
    }

    /// <summary>
    /// Story 026 (<c>design/game-brief.md</c> Features 26-28): which map, stage and difficulty the current session plays,
    /// server-authoritative. It sits on the same session NetworkObject as <see cref="CharacterSelection"/> (one prefab, spawned
    /// by <see cref="RoomService"/> when the server starts), so it exists in the lobby, survives the Game scene load
    /// (dynamically spawned objects move to DontDestroyOnLoad) and survives Restart. The server writes; everyone reads.
    /// <para>
    /// Timing: the host chooses in the lobby, before <see cref="RoomService.StartGame"/> loads the Game scene. A client
    /// normally has the value before its Game scene starts, but the network variable and the scene load travel separately,
    /// so every reader (map, walls, base, enemy art) also listens to <see cref="Changed"/> and re-applies the map.
    /// </para>
    /// <para>
    /// Debug/test: the host can choose from the command line, <c>--map 1-3 --stage 1-5|free --difficulty easy|medium|hard</c>
    /// (parsed by <c>ScreenshotOnArg</c> into <see cref="CommandLineChoice"/>, applied on the server at spawn). Stories 027/028
    /// call <see cref="ServerChoose"/> from the real menus.
    /// </para>
    /// </summary>
    /// <example>
    /// <code>
    /// MatchSetup.Instance.ServerChoose(map: 1, stage: MatchSetup.FreePlayStage, difficulty: 2); // host, in the lobby
    /// var map = MatchSetup.CurrentMap(GameConfig.Instance);                                   // anyone, any time
    /// </code>
    /// </example>
    public sealed class MatchSetup : NetworkBehaviour
    {
        /// <summary>The stage index that means Free Play (the map's full wave set).</summary>
        public const int FreePlayStage = -1;

        private readonly NetworkVariable<MatchChoice> _choice = new NetworkVariable<MatchChoice>(MatchChoice.Default);

        /// <summary>The live setup of the current session; null when none is spawned (not in a session).</summary>
        public static MatchSetup Instance { get; private set; }

        /// <summary>
        /// Raised on every machine when the choice changes, and once when the setup spawns. Static, so scene objects can
        /// subscribe before <see cref="Instance"/> exists.
        /// </summary>
        public static event Action Changed;

        /// <summary>
        /// A choice given on the command line (set by <c>ScreenshotOnArg</c> at boot); null when none. Each field below 0 (or
        /// for Stage below <see cref="FreePlayStage"/>) is "not given". Applied by the server when the setup spawns; clients ignore it.
        /// </summary>
        public static MatchChoice? CommandLineChoice { get; set; }

        // Domain reload is off in the editor: statics survive Stop/Play, so clear them at the start of every run.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            Changed = null;
            CommandLineChoice = null;
        }

        /// <summary>The raw choice as synced (not clamped). Prefer the static resolvers, which also work with no session.</summary>
        public MatchChoice Choice => _choice.Value;

        /// <inheritdoc />
        public override void OnNetworkSpawn()
        {
            Instance = this;
            _choice.OnValueChanged += HandleChoiceChanged;
            if (IsServer && CommandLineChoice.HasValue)
            {
                var given = CommandLineChoice.Value;
                var current = MatchChoice.Default;
                ServerChoose(given.Map >= 0 ? given.Map : current.Map,
                    given.Stage >= FreePlayStage ? given.Stage : current.Stage,
                    given.Difficulty >= 0 ? given.Difficulty : current.Difficulty);
            }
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
        /// Server only: sets the match. Returns false (and changes nothing) on a client or when an index is out of range.
        /// Call it before <see cref="RoomService.StartGame"/>; a change during a game takes effect at the next Restart for the
        /// waves, but the map art would switch at once, so the menus (stories 027/028) only offer it in the lobby.
        /// </summary>
        /// <param name="map">Index into <see cref="GameConfig.Maps"/>.</param>
        /// <param name="stage">Index into that map's stages, or <see cref="FreePlayStage"/>.</param>
        /// <param name="difficulty">Index into <see cref="GameConfig.Difficulties"/>, or below 0 for the default.</param>
        public bool ServerChoose(int map, int stage, int difficulty)
        {
            if (!IsServer) return false;
            var config = GameConfig.Instance;
            if (config.Maps == null || map < 0 || map >= config.Maps.Length)
            {
                Debug.LogWarning($"MatchSetup: map index {map} is out of range; choice ignored.");
                return false;
            }
            var stages = config.Maps[map].Stages;
            if (stage < FreePlayStage || (stage >= 0 && (stages == null || stage >= stages.Length)))
            {
                Debug.LogWarning($"MatchSetup: stage index {stage} is out of range for map {map}; choice ignored.");
                return false;
            }
            if (config.Difficulties != null && difficulty >= config.Difficulties.Length)
            {
                Debug.LogWarning($"MatchSetup: difficulty index {difficulty} is out of range; choice ignored.");
                return false;
            }
            _choice.Value = new MatchChoice { Map = map, Stage = stage, Difficulty = difficulty };
            Debug.Log($"MatchSetup: map {map + 1}, {(stage < 0 ? "Free Play" : $"stage {stage + 1}")}, difficulty {DifficultyIndex(config)}.");
            return true;
        }

        /// <summary>The current choice with every index made valid against <paramref name="config"/>; the default when there is no session.</summary>
        /// <param name="config">The game config.</param>
        public static MatchChoice Resolve(GameConfig config)
        {
            var choice = Instance != null && Instance.IsSpawned ? Instance._choice.Value : MatchChoice.Default;
            int maps = config.Maps != null ? config.Maps.Length : 0;
            choice.Map = maps > 0 ? Mathf.Clamp(choice.Map, 0, maps - 1) : 0;
            var stages = maps > 0 ? config.Maps[choice.Map].Stages : null;
            if (choice.Stage < 0 || stages == null || choice.Stage >= stages.Length) choice.Stage = FreePlayStage;
            choice.Difficulty = DifficultyIndexFor(config, choice.Difficulty);
            return choice;
        }

        /// <summary>The map of the current match (map 1 when no match is chosen). Never null while <see cref="GameConfig.Maps"/> has an entry; a bare default otherwise.</summary>
        /// <param name="config">The game config.</param>
        public static MapDefinition CurrentMap(GameConfig config)
        {
            if (config.Maps == null || config.Maps.Length == 0 || config.Maps[0] == null) return FallbackMap;
            return config.Maps[Resolve(config).Map] ?? config.Maps[0];
        }

        /// <summary>The stage being played, or null in Free Play.</summary>
        /// <param name="config">The game config.</param>
        public static StageDefinition CurrentStage(GameConfig config)
        {
            var choice = Resolve(config);
            return choice.Stage < 0 ? null : CurrentMap(config).Stages[choice.Stage];
        }

        /// <summary>True when a stage (Campaign) is being played; false in Free Play.</summary>
        /// <param name="config">The game config.</param>
        public static bool IsStageMatch(GameConfig config) => Resolve(config).Stage >= 0;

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
