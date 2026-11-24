using System;
using System.Collections;
using System.Collections.Generic;
using LastWave.Config;
using LastWave.Network;
using LastWave.Player;
using LastWave.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Enemies
{
    /// <summary>
    /// Plain wave-selection logic with no Unity scene or network dependency, so it can be unit tested later:
    /// which wave row applies, which edge the n-th enemy spawns on, and where on that edge.
    /// </summary>
    public static class WavePlanner
    {
        private const SpawnEdges AllEdges = SpawnEdges.Top | SpawnEdges.Bottom | SpawnEdges.Left | SpawnEdges.Right;

        /// <summary>Returns the table row for a wave.</summary>
        /// <param name="waves">The wave table (row 0 is wave 1).</param>
        /// <param name="waveNumber">1-based wave number.</param>
        /// <exception cref="ArgumentOutOfRangeException">The wave number is outside the table.</exception>
        public static WaveDefinition GetWave(IReadOnlyList<WaveDefinition> waves, int waveNumber)
        {
            if (waveNumber < 1 || waveNumber > waves.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(waveNumber), $"Wave {waveNumber} is not in a table of {waves.Count} waves.");
            }
            return waves[waveNumber - 1];
        }

        /// <summary>
        /// The boss entry for a wave: the first entry whose <see cref="BossDefinition.Wave"/> matches, or null
        /// when the wave has none (or the list is null). One boss per wave.
        /// </summary>
        public static BossDefinition FindBoss(IReadOnlyList<BossDefinition> bosses, int waveNumber)
        {
            if (bosses == null) return null;
            for (int i = 0; i < bosses.Count; i++)
            {
                if (bosses[i] != null && bosses[i].Wave == waveNumber) return bosses[i];
            }
            return null;
        }

        /// <summary>
        /// Whether a wave is over. A wave with a game-ending boss ends exactly when that boss is dead
        /// (its escorts do not matter); any other wave ends when every enemy has spawned and none is alive.
        /// </summary>
        /// <param name="allSpawned">Every enemy of the wave has been spawned.</param>
        /// <param name="aliveCount">Enemies of the wave still alive (the boss included).</param>
        /// <param name="hasFinalBoss">The wave has a boss whose death ends the game.</param>
        /// <param name="finalBossAlive">That boss is alive.</param>
        public static bool IsWaveOver(bool allSpawned, int aliveCount, bool hasFinalBoss, bool finalBossAlive)
        {
            if (hasFinalBoss) return !finalBossAlive;
            return allSpawned && aliveCount == 0;
        }

        /// <summary>
        /// Story 026, story 050: the waves and bosses of ONE map of the run, with the difficulty and the map's strength applied. The map
        /// uses its <see cref="MapDefinition.FreePlayWaves"/> and <see cref="MapDefinition.FreePlayBosses"/>, or the
        /// config's <see cref="GameConfig.Waves"/> and <see cref="GameConfig.Bosses"/> when the map has no rows of its own.
        /// Counts, health, speed and spawn intervals are multiplied (counts and health rounded, never below 1); bosses
        /// get the health and speed multipliers. Story 050: <paramref name="strength"/> also multiplies counts (specials too), health and boss health.
        /// All multipliers 1 (Medium, strength 1) returns the rows' values unchanged. Allocates new
        /// rows (the config is never modified): call once per run, not per frame.
        /// </summary>
        /// <param name="config">The game config.</param>
        /// <param name="map">The chosen map.</param>
        /// <param name="difficulty">The chosen difficulty.</param>
        /// <param name="strength">Extra multiplier on counts and health (<see cref="GameConfig.MapStrength"/> of the map).</param>
        /// <param name="bosses">The bosses of the set, scaled.</param>
        public static WaveDefinition[] BuildWaves(GameConfig config, MapDefinition map,
            DifficultyDefinition difficulty, float strength, out BossDefinition[] bosses)
        {
            WaveDefinition[] source;
            BossDefinition[] sourceBosses;
            if (map != null && map.FreePlayWaves != null && map.FreePlayWaves.Length > 0)
            {
                source = map.FreePlayWaves;
                sourceBosses = map.FreePlayBosses;
            }
            else
            {
                source = config.Waves;
                sourceBosses = config.Bosses;
            }

            var waves = new WaveDefinition[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                var w = source[i];
                waves[i] = new WaveDefinition
                {
                    Count = Mathf.Max(1, Mathf.RoundToInt(w.Count * difficulty.CountMultiplier * strength)),
                    Speed = w.Speed * difficulty.SpeedMultiplier,
                    Health = Mathf.Max(1, Mathf.RoundToInt(w.Health * difficulty.HealthMultiplier * strength)),
                    Edges = w.Edges,
                    SpawnInterval = w.SpawnInterval * difficulty.SpawnIntervalMultiplier,
                    Specials = ScaleSpecials(w.Specials, difficulty.CountMultiplier * strength),
                };
            }

            int bossCount = sourceBosses != null ? sourceBosses.Length : 0;
            bosses = new BossDefinition[bossCount];
            for (int i = 0; i < bossCount; i++)
            {
                var b = sourceBosses[i];
                if (b == null) continue;
                bosses[i] = new BossDefinition
                {
                    Wave = b.Wave, Kind = b.Kind, Size = b.Size,
                    Health = Mathf.Max(1, Mathf.RoundToInt(b.Health * difficulty.HealthMultiplier * strength)),
                    Speed = b.Speed * difficulty.SpeedMultiplier,
                    PlayerDamage = b.PlayerDamage, BaseDamage = b.BaseDamage, Edge = b.Edge,
                };
            }
            return waves;
        }

        /// <summary>
        /// Story 050: makes difficulty climb across maps. Returns a copy of <paramref name="levels"/> (row 0 is level 1) where every
        /// level after <paramref name="levelsPerMap"/> has its count, health and count of each special kind raised to at least the
        /// previous level's times (1 + <paramref name="growth"/>). Levels of the first map, and rows already higher, are kept as
        /// they are; an unchanged row is the same object. The growth is carried as a float, so small numbers still rise.
        /// </summary>
        /// <param name="levels">One row per level of the run, in order.</param>
        /// <param name="levelsPerMap">Levels on the first map (left as written).</param>
        /// <param name="growth">Minimum rise per level after the first map (0.03 = 3%).</param>
        public static WaveDefinition[] CarryAcrossMaps(IReadOnlyList<WaveDefinition> levels, int levelsPerMap, float growth)
        {
            var result = new WaveDefinition[levels.Count];
            float count = 0f, health = 0f;
            var specials = new Dictionary<EnemyKind, float>();
            float rise = 1f + Mathf.Max(0f, growth);
            for (int i = 0; i < levels.Count; i++)
            {
                var w = levels[i];
                if (i >= levelsPerMap)
                {
                    count *= rise;
                    health *= rise;
                    var kinds = new List<EnemyKind>(specials.Keys);
                    foreach (var kind in kinds) specials[kind] *= rise;

                    var merged = new List<SpecialSpawn>();
                    var seen = new HashSet<EnemyKind>();
                    bool raised = false;
                    if (w.Specials != null)
                    {
                        foreach (var s in w.Specials)
                        {
                            int floor = specials.TryGetValue(s.Kind, out var f) ? Mathf.RoundToInt(f) : 0;
                            if (floor > s.Count) raised = true;
                            merged.Add(new SpecialSpawn { Kind = s.Kind, Count = Mathf.Max(s.Count, floor) });
                            seen.Add(s.Kind);
                        }
                    }
                    foreach (var pair in specials)
                    {
                        int floor = Mathf.RoundToInt(pair.Value);
                        if (seen.Contains(pair.Key) || floor <= 0) continue;
                        merged.Add(new SpecialSpawn { Kind = pair.Key, Count = floor });
                        raised = true;
                    }
                    int c = Mathf.RoundToInt(count), h = Mathf.RoundToInt(health);
                    if (raised || c > w.Count || h > w.Health)
                    {
                        w = new WaveDefinition
                        {
                            Count = Mathf.Max(w.Count, c), Speed = w.Speed, Health = Mathf.Max(w.Health, h),
                            Edges = w.Edges, SpawnInterval = w.SpawnInterval, Specials = merged.ToArray(),
                        };
                    }
                }
                count = Mathf.Max(count, w.Count);
                health = Mathf.Max(health, w.Health);
                if (w.Specials != null)
                {
                    foreach (var s in w.Specials)
                    {
                        specials[s.Kind] = Mathf.Max(specials.TryGetValue(s.Kind, out var f) ? f : 0f, s.Count);
                    }
                }
                result[i] = w;
            }
            return result;
        }

        /// <summary>
        /// Story 045: how much stronger an Endless level is than level <paramref name="totalLevels"/>: 1 up to and including that
        /// level, then 1 + growth x (level - totalLevels). Never falls as the level rises (a negative growth counts as 0).
        /// </summary>
        /// <param name="level">1-based level.</param>
        /// <param name="totalLevels">Levels of one full run (<see cref="GameConfig.TotalLevels"/>).</param>
        /// <param name="growth">Rise per level past the run (<see cref="GameConfig.EndlessGrowthPerLevel"/>).</param>
        public static float EndlessFactor(int level, int totalLevels, float growth)
        {
            if (level <= totalLevels) return 1f;
            return 1f + Mathf.Max(0f, growth) * (level - totalLevels);
        }

        /// <summary>
        /// Story 045: the wave of an Endless level past the run. Shape (speed, edges, spawn interval, which special kinds) comes from
        /// the map's table <paramref name="row"/>; enemy count and health are those of <paramref name="baseLevel"/> (the carried
        /// last level of the run) times <paramref name="factor"/>, so a level is never easier than the one before. Each special kind
        /// of the row gets max(its row count, its count at the base level) times the factor. A new object; inputs are not changed.
        /// </summary>
        /// <param name="row">The map's row for this level (difficulty and map strength applied).</param>
        /// <param name="baseLevel">The last level of the run, climb across maps applied.</param>
        /// <param name="factor">From <see cref="EndlessFactor"/>.</param>
        public static WaveDefinition BuildEndlessLevel(WaveDefinition row, WaveDefinition baseLevel, float factor)
        {
            var specials = new List<SpecialSpawn>();
            if (row.Specials != null)
            {
                foreach (var s in row.Specials)
                {
                    if (s == null || s.Count <= 0) continue;
                    int baseCount = 0;
                    if (baseLevel.Specials != null)
                    {
                        foreach (var b in baseLevel.Specials) if (b != null && b.Kind == s.Kind) baseCount = Mathf.Max(baseCount, b.Count);
                    }
                    specials.Add(new SpecialSpawn { Kind = s.Kind, Count = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(s.Count, baseCount) * factor)) });
                }
            }
            return new WaveDefinition
            {
                Count = Mathf.Max(1, Mathf.RoundToInt(baseLevel.Count * factor)),
                Speed = row.Speed,
                Health = Mathf.Max(1, Mathf.RoundToInt(baseLevel.Health * factor)),
                Edges = row.Edges,
                SpawnInterval = row.SpawnInterval,
                Specials = specials.ToArray(),
            };
        }

        /// <summary>
        /// Story 036: a copy of <paramref name="source"/> for a room of more than one player: count and each special kind's count are
        /// multiplied by <paramref name="countMultiplier"/> and health by <paramref name="healthMultiplier"/> (rounded, never below 1 for
        /// an entry above 0). Speed, edges and spawn interval stay. The config is never modified.
        /// </summary>
        public static WaveDefinition ScaleForPlayers(WaveDefinition source, float countMultiplier, float healthMultiplier)
        {
            return new WaveDefinition
            {
                Count = Mathf.Max(1, Mathf.RoundToInt(source.Count * countMultiplier)),
                Speed = source.Speed,
                Health = Mathf.Max(1, Mathf.RoundToInt(source.Health * healthMultiplier)),
                Edges = source.Edges,
                SpawnInterval = source.SpawnInterval,
                Specials = ScaleSpecials(source.Specials, countMultiplier),
            };
        }

        // Story 031: the special entries with their counts multiplied like the normal count (rounded, an entry with a count
        // above 0 stays at least 1). A new array; the config is never modified.
        private static SpecialSpawn[] ScaleSpecials(SpecialSpawn[] source, float countMultiplier)
        {
            if (source == null) return new SpecialSpawn[0];
            var scaled = new SpecialSpawn[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                int count = source[i].Count <= 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(source[i].Count * countMultiplier));
                scaled[i] = new SpecialSpawn { Kind = source[i].Kind, Count = count };
            }
            return scaled;
        }

        /// <summary>
        /// The edge for the enemy at <paramref name="enemyIndex"/> (0-based): the set edges in order
        /// Top, Bottom, Left, Right, taken round-robin so every edge gets an equal share.
        /// An empty set counts as all four edges.
        /// </summary>
        public static SpawnEdges EdgeForSpawn(SpawnEdges edges, int enemyIndex)
        {
            if (edges == SpawnEdges.None) edges = AllEdges;
            var set = new List<SpawnEdges>(4);
            foreach (var edge in new[] { SpawnEdges.Top, SpawnEdges.Bottom, SpawnEdges.Left, SpawnEdges.Right })
            {
                if ((edges & edge) != 0) set.Add(edge);
            }
            return set[enemyIndex % set.Count];
        }

        /// <summary>
        /// A point on one edge of a rectangle (story 047: the wide map is not centred on the origin).
        /// </summary>
        /// <param name="edge">A single edge (not a combination).</param>
        /// <param name="centre">Centre of the rectangle.</param>
        /// <param name="halfExtents">Half width and half height of the rectangle.</param>
        /// <param name="along">-1 to 1: position along the edge, 0 is its middle.</param>
        public static Vector2 EdgePoint(SpawnEdges edge, Vector2 centre, Vector2 halfExtents, float along)
        {
            switch (edge)
            {
                case SpawnEdges.Top: return centre + new Vector2(along * halfExtents.x, halfExtents.y);
                case SpawnEdges.Bottom: return centre + new Vector2(along * halfExtents.x, -halfExtents.y);
                case SpawnEdges.Left: return centre + new Vector2(-halfExtents.x, along * halfExtents.y);
                case SpawnEdges.Right: return centre + new Vector2(halfExtents.x, along * halfExtents.y);
                default: throw new ArgumentException($"{edge} is not a single edge.", nameof(edge));
            }
        }
    }

    /// <summary>
    /// Runs the enemy levels of the run in the Game scene (story 050: one run of <see cref="GameConfig.TotalLevels"/> levels, one wave
    /// each; level L is on map (L - 1) / <see cref="GameConfig.LevelsPerMap"/> and uses that map's table row (L - 1) % LevelsPerMap, built by
    /// <see cref="WavePlanner.BuildWaves"/> per map from <see cref="MatchSetup"/>'s difficulty each time the runner starts, so Restart
    /// replays the run from level 1). After the boss of a map (except the last) there is the usual rest, then the map-change pause: the next map's
    /// name is shown on every machine, the map switches (<see cref="MatchSetup.ServerSetMap"/>), the wall heals, fallen players get up.
    /// Scene object, not a NetworkObject: the server (host)
    /// spawns every enemy and decides when levels start and end; clients never spawn. The current level
    /// number and the map-change message reach every machine through a Netcode named message (sent on every change, and on request
    /// when a client's scene finishes loading, so a late joiner is caught up).
    /// Level 1 starts after <see cref="GameConfig.FirstWaveDelaySeconds"/>; levels are separated by
    /// <see cref="GameConfig.WaveRestSeconds"/>. All numbers come from <see cref="GameConfig"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// var waves = FindFirstObjectByType&lt;WaveManager&gt;();
    /// waves.OnAllWavesCleared += () => Debug.Log("win");   // server only: the last level's boss died
    /// </code>
    /// </example>
    public sealed class WaveManager : MonoBehaviour
    {
        private const string StateMessage = "LastWave.WaveState";
        private const string StateRequestMessage = "LastWave.WaveStateRequest";

        [SerializeField] private Enemy _enemyPrefab;

        // Story 004 turns this marker into the base with health and repair. For now it is only the point
        // enemies walk to; its position in the scene is the base position.
        [SerializeField] private Transform _basePoint;
        [SerializeField] private SpriteRenderer _baseMarker;

        /// <summary>
        /// Test aid (story 034, set by ScreenshotOnArg from <c>--swarm</c>): when above 0, every wave spawns this many enemies
        /// (boss escorts included) one tenth of a second apart. 0 in a normal run.
        /// </summary>
        public static int DebugSwarmCount;

        /// <summary>Test aid (story 034, story 050, <c>--start-level</c>): the 1-based level the first run starts at (the map follows); 0 or 1 is a normal start. A Restart always starts at level 1.</summary>
        public static int DebugStartLevel;

        /// <summary>Test aid (story 031, <c>--spawn kind[:count]</c>): a special kind that makes the first wave of the run consist of only that kind. Normal = off.</summary>
        public static EnemyKind DebugSpawnKind;

        /// <summary>Test aid (story 031): how many of <see cref="DebugSpawnKind"/> the first wave has.</summary>
        public static int DebugSpawnCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DebugSwarmCount = 0; // domain reload is off in the editor
            DebugStartLevel = 0;
            DebugSpawnKind = EnemyKind.Normal;
            DebugSpawnCount = 0;
        }

        private readonly List<Enemy> _alive = new List<Enemy>();
        private GameConfig _config;
        private NetworkManager _network;
        private int _wave;   // the current level; 0 until level 1 starts; on every machine
        private int _total;
        private bool _allCleared;
        private int _announceMap = -1;       // every machine: the map whose name is on screen (map-change message); -1 = none
        private WaveDefinition[][] _mapWaves;   // server: per map, the current run's waves (difficulty and strength applied)
        private BossDefinition[][] _mapBosses;  // server: per map, the current run's bosses
        private float _playerHealthMultiplier = 1f; // server: story 036, health multiplier of the level being run (players counted at its start)
        private WaveDefinition[] _levelWaves;   // server: per level (row 0 = level 1), the map's row with the climb across maps applied
        private string _labelText, _labelFormat;   // the wave plate text, rebuilt only when it changes
        private int _labelWave = -1, _labelTotal = -1;
        private bool _labelEndless;
        private bool _endless;                  // every machine: story 045, the run is Endless (server: from MatchSetup at run start; clients: state message)
        private float _levelHealthLift = 1f;    // server: story 045, health multiplier for specials and bosses of an Endless level past the run (1 otherwise)
        private string _announceText, _announceFormat;
        private int _announceFor = -1;

        /// <summary>Server only (story 050): the map-change pause began (the next map's name is about to be shown); open upgrade offers close here.</summary>
        public event Action OnMapChangeStarted;

        /// <summary>Server only: a level began (1-based level number).</summary>
        public event Action<int> OnWaveStarted;

        /// <summary>Server only: every enemy of a level is dead (1-based level number).</summary>
        public event Action<int> OnWaveCleared;

        /// <summary>
        /// Server only: the team has won. Raised when the game-ending boss (<see cref="EnemyKind.Boss"/>) is dead
        /// (its escorts are despawned first, and <see cref="OnWaveCleared"/> fires for that level) on the LAST level of the run, or,
        /// when that level has no such boss, when its enemies are all dead. Every machine learns it through
        /// the state message ("All waves cleared"), but the EVENT itself is raised on the server only (story 007:
        /// <c>GameOutcome</c> listens here and tells the clients).
        /// </summary>
        public event Action OnAllWavesCleared;

        /// <summary>Current level, 1-based; 0 before level 1. Same value on every machine (clients: via message).</summary>
        public int CurrentWave => _wave;

        /// <summary>Story 050: levels in the run (<see cref="GameConfig.TotalLevels"/>, 30 by default).</summary>
        public int TotalWaves => _total;

        /// <summary>Story 045: the run is Endless (no total, no win). Same value on every machine (clients: via the state message).</summary>
        public bool IsEndless => _endless;

        private void Start()
        {
            _config = GameConfig.Instance;
            _total = _config.TotalLevels;

            if (_baseMarker != null)
            {
                // The editor script cannot reach the runtime square sprite, so the marker gets its look here.
                _baseMarker.sprite = PlayerMovement.SquareSprite;
                _baseMarker.color = _config.BaseColor;
            }

            _network = NetworkManager.Singleton;
            if (_network == null || !_network.IsListening)
            {
                Debug.LogWarning("WaveManager: no running NetworkManager (game scene opened without a room); no waves.");
                return;
            }

            if (_network.IsServer)
            {
                // The host receives its own broadcasts through loopback, so it registers the state handler too.
                _network.CustomMessagingManager.RegisterNamedMessageHandler(StateMessage, HandleState);
                _network.CustomMessagingManager.RegisterNamedMessageHandler(StateRequestMessage, HandleStateRequest);
                StartCoroutine(RunWaves(DebugStartLevel));
            }
            else
            {
                _network.CustomMessagingManager.RegisterNamedMessageHandler(StateMessage, HandleState);
                // Ask for the current state: this client may have joined after the last broadcast.
                using var writer = new FastBufferWriter(sizeof(int), Allocator.Temp);
                writer.WriteValueSafe(0);
                _network.CustomMessagingManager.SendNamedMessage(StateRequestMessage, NetworkManager.ServerClientId, writer);
            }
        }

        private void OnDestroy()
        {
            // During shutdown the messaging manager may already be gone.
            var messaging = _network != null ? _network.CustomMessagingManager : null;
            if (messaging == null) return;
            messaging.UnregisterNamedMessageHandler(StateMessage);
            if (_network.IsServer) messaging.UnregisterNamedMessageHandler(StateRequestMessage);
        }

        // Server: every map's waves and bosses with the session's difficulty, built when a run starts (start and Restart).
        private void BuildPlan()
        {
            var difficulty = MatchSetup.CurrentDifficulty(_config);
            int maps = Mathf.Max(1, _config.Maps != null ? _config.Maps.Length : 1);
            _mapWaves = new WaveDefinition[maps][];
            _mapBosses = new BossDefinition[maps][];
            for (int i = 0; i < maps; i++)
            {
                var map = _config.Maps != null && i < _config.Maps.Length ? _config.Maps[i] : null;
                _mapWaves[i] = WavePlanner.BuildWaves(_config, map, difficulty, _config.MapStrength(i), out _mapBosses[i]);
            }
            _total = _config.TotalLevels;
            var levels = new WaveDefinition[_total];
            for (int level = 1; level <= _total; level++)
            {
                var rows = _mapWaves[_config.MapIndexForLevel(level)];
                levels[level - 1] = rows[Mathf.Min((level - 1) % _config.LevelsPerMap, rows.Length - 1)];
            }
            _levelWaves = WavePlanner.CarryAcrossMaps(levels, _config.LevelsPerMap, _config.LevelCarryGrowth);
            Debug.Log($"WaveManager: difficulty {difficulty.DisplayName}: {_total} levels on {maps} maps.");
        }

        private IEnumerator RunWaves(int startLevel)
        {
            BuildPlan();
            _endless = MatchSetup.IsEndless(_config); // story 045: read when the run starts, so Restart keeps the mode
            startLevel = _endless ? Mathf.Max(1, startLevel) : Mathf.Clamp(startLevel, 1, _total);
            if (MatchSetup.Instance != null) MatchSetup.Instance.ServerSetMap(_config.MapIndexForLevel(startLevel, _endless));
            BroadcastState(); // the total and the mode may differ from what clients guessed
            yield return new WaitForSeconds(_config.FirstWaveDelaySeconds);

            // Story 045: an Endless run has no last level; the loop only ends when the game does (ServerStopAndClear stops this coroutine).
            for (int level = startLevel; _endless || level <= _total; level++)
            {
                _wave = level;
                BroadcastState();
                OnWaveStarted?.Invoke(level);

                int map = _config.MapIndexForLevel(level, _endless); // Endless: wraps back to map 1 after the last map
                var rows = _mapWaves[map];
                int row = Mathf.Min((level - 1) % _config.LevelsPerMap, rows.Length - 1); // 0-based row of the map's table
                WaveDefinition definition;
                _levelHealthLift = 1f;
                if (_endless && level > _total)
                {
                    // Story 045: past the run: the map's row shapes the level, the carried level-30 numbers times the growth set the strength.
                    float factor = WavePlanner.EndlessFactor(level, _total, _config.EndlessGrowthPerLevel);
                    definition = WavePlanner.BuildEndlessLevel(rows[row], _levelWaves[_total - 1], factor);
                    // Specials and bosses are scaled by their own map's strength; lift them to the last map's, then by the growth.
                    _levelHealthLift = _config.MapStrength(_config.MapIndexForLevel(_total)) / _config.MapStrength(map) * factor;
                }
                else
                {
                    definition = WavePlanner.GetWave(_levelWaves, level); // the map's row, raised so it never drops below the level before
                }

                // Story 036: players counted at the start of the level (someone who left counts from the next level on).
                int players = _network != null && _network.IsListening ? Mathf.Max(1, _network.ConnectedClientsIds.Count) : 1;
                _playerHealthMultiplier = _config.PlayerCountHealthMultiplier(players);
                definition = WavePlanner.ScaleForPlayers(definition, _config.PlayerCountCountMultiplier(players), _playerHealthMultiplier);
                Debug.Log($"WaveManager: level {level}, {players} player(s): {definition.Count} enemies at {definition.Health} health.");
                if (DebugSwarmCount > 0)
                {
                    definition = new WaveDefinition { Count = DebugSwarmCount, Speed = definition.Speed, Health = definition.Health,
                        Edges = definition.Edges, SpawnInterval = 0.1f, Specials = definition.Specials };
                }
                // Test aid (--spawn): the first level of this run is only the chosen special kind.
                if (DebugSpawnKind.IsSpecial() && level == startLevel)
                {
                    definition = new WaveDefinition { Count = 0, Speed = definition.Speed, Health = definition.Health,
                        Edges = definition.Edges, SpawnInterval = 0.5f,
                        Specials = new[] { new SpecialSpawn { Kind = DebugSpawnKind, Count = Mathf.Max(1, DebugSpawnCount) } } };
                }
                var order = BuildSpawnOrder(definition);

                // Story 006: the level's boss (if any, from its map's table) comes first, then the table's enemies follow as its escorts.
                var boss = WavePlanner.FindBoss(_mapBosses[map], row + 1);
                bool bossEndsLevel = boss != null && boss.Kind == EnemyKind.Boss;
                Enemy bossEnemy = boss != null ? SpawnBoss(boss) : null;

                for (int i = 0; i < order.Count; i++)
                {
                    if (bossEndsLevel && IsGone(bossEnemy)) break; // boss already dead: no more escorts
                    SpawnEnemy(definition, i, order[i], map);
                    if (i < order.Count - 1) yield return new WaitForSeconds(definition.SpawnInterval);
                }

                // Dead or despawned (destroyed objects compare equal to null).
                _alive.RemoveAll(IsGone);
                while (!WavePlanner.IsWaveOver(true, _alive.Count, bossEndsLevel && bossEnemy != null, bossEnemy != null && !IsGone(bossEnemy)))
                {
                    yield return null;
                    _alive.RemoveAll(IsGone);
                }

                if (bossEndsLevel) DespawnEscorts(); // the boss is dead: nothing keeps attacking
                if (!_endless && level == _total)
                {
                    // Story 026: the win is raised BEFORE the last OnWaveCleared, so GameOutcome.IsOver is already true when
                    // the rest listeners (full heal, respawn, upgrade cards) hear it and they skip the rest. They also compare
                    // against GameConfig.TotalLevels (story 050), never a wave table length.
                    _allCleared = true;
                    BroadcastState();
                    OnAllWavesCleared?.Invoke();
                    OnWaveCleared?.Invoke(level);
                    yield break;
                }
                OnWaveCleared?.Invoke(level); // story 045: the rest listeners skip the last level of a normal run only, never in Endless
                yield return new WaitForSeconds(_config.WaveRestSeconds);

                int nextMap = _config.MapIndexForLevel(level + 1, _endless);
                if (nextMap != map) yield return RunMapChange(nextMap);
            }
        }

        // Story 050, server: the map-change pause. The next map's name goes up on every machine, after MapChangeSeconds the map
        // switches (every machine refits through MatchSetup.Changed), the wall heals by WallHealOnMapChange, anyone dead or downed
        // gets up at full health; the name stays MapChangeHoldSeconds over the new map. Everything else carries over untouched.
        private IEnumerator RunMapChange(int nextMap)
        {
            OnMapChangeStarted?.Invoke();
            _announceMap = nextMap;
            BroadcastState();
            yield return new WaitForSeconds(_config.MapChangeSeconds);

            Acid.ServerDespawnAll(); // nothing of the old map may land after the switch
            if (MatchSetup.Instance != null) MatchSetup.Instance.ServerSetMap(nextMap);
            var wall = FindFirstObjectByType<LastWave.Base.BaseHealth>();
            if (wall != null) wall.ServerHeal(_config.WallHealOnMapChange);
            foreach (var life in PlayerLife.All) life.ServerReviveForMapChange();
            yield return new WaitForSeconds(_config.MapChangeHoldSeconds);

            _announceMap = -1;
            BroadcastState();
        }

        /// <summary>
        /// Server only (story 007): the game ended. Stops the wave runner (no more spawns, no more wave events)
        /// and despawns every enemy, bosses included, so nothing keeps attacking. Ignored on a client.
        /// </summary>
        public void ServerStopAndClear()
        {
            if (_network == null || !_network.IsListening || !_network.IsServer) return;
            StopAllCoroutines();
            DespawnEscorts(); // despawns everything in _alive: not only escorts, whatever is still alive
            Acid.ServerDespawnAll(); // story 031: acid still in flight goes too
            if (_announceMap >= 0)
            {
                _announceMap = -1; // the game ended during a map-change pause: the message goes
                BroadcastState();
            }
        }

        /// <summary>
        /// Server only (story 007, story 050): a new game. Stops and clears everything, goes back to before level 1 on every
        /// machine and starts the runner again from level 1, map 1 (so level 1 comes after the first-wave delay). Ignored on a client.
        /// </summary>
        public void ServerReset()
        {
            if (_network == null || !_network.IsListening || !_network.IsServer) return;
            ServerStopAndClear();
            _wave = 0;
            _allCleared = false;
            BroadcastState();
            StartCoroutine(RunWaves(1));
        }

        private static bool IsGone(Enemy enemy) => enemy == null || !enemy.IsSpawned;

        // Story 031: the kind of every enemy of a wave in spawn order: the normal ones, with each special inserted at a random
        // place so they come mixed in. A special the current map has no row for is left out.
        private List<EnemyKind> BuildSpawnOrder(WaveDefinition definition)
        {
            var order = new List<EnemyKind>(definition.Count);
            for (int i = 0; i < definition.Count; i++) order.Add(EnemyKind.Normal);
            if (definition.Specials == null) return order;
            foreach (var spawn in definition.Specials)
            {
                if (spawn == null || _config.GetSpecial(spawn.Kind) == null) continue;
                for (int i = 0; i < spawn.Count; i++) order.Insert(UnityEngine.Random.Range(0, order.Count + 1), spawn.Kind);
            }
            return order;
        }

        private void SpawnEnemy(WaveDefinition definition, int index, EnemyKind kind, int map)
        {
            var edge = WavePlanner.EdgeForSpawn(definition.Edges, index);
            float along = UnityEngine.Random.Range(-1f, 1f);
            if (!kind.IsSpecial())
            {
                SpawnAt(edge, along, definition.Speed, definition.Health);
                return;
            }
            // A special: its own speed, health and damage from the map row, with the difficulty's multipliers and the map's strength.
            var row = _config.GetSpecial(kind);
            var difficulty = MatchSetup.CurrentDifficulty(_config);
            float strength = _config.MapStrength(map); // the level's map, also without a session
            SpawnAt(edge, along, row.Speed * difficulty.SpeedMultiplier,
                Mathf.Max(1, Mathf.RoundToInt(row.Health * difficulty.HealthMultiplier * strength * _playerHealthMultiplier * _levelHealthLift)), kind, 1f, row.PlayerDamage, row.BaseDamage);
        }

        // Same enemy prefab as every wave enemy; only the numbers differ.
        private Enemy SpawnBoss(BossDefinition boss)
        {
            var edge = WavePlanner.EdgeForSpawn(boss.Edge, 0);
            return SpawnAt(edge, 0f, boss.Speed, Mathf.Max(1, Mathf.RoundToInt(boss.Health * _playerHealthMultiplier * _levelHealthLift)), boss.Kind, boss.Size, boss.PlayerDamage, boss.BaseDamage); // story 036: health only
        }

        private Enemy SpawnAt(SpawnEdges edge, float along, float speed, int health, EnemyKind kind = EnemyKind.Normal,
            float size = 1f, int playerDamage = -1, int baseDamage = -1)
        {
            // Story 047: the edges of the whole wide map (right edge = the map's far end), inset a little from its border.
            float mapWidth = _config.MapWidth(MatchSetup.CurrentMap(_config));
            var centre = new Vector2(_config.MapLeftEdgeX + mapWidth * 0.5f, 0f);
            var half = new Vector2(mapWidth * 0.5f - _config.MapSpawnInsetX, _config.MapHalfExtents.y);
            Vector2 position = WavePlanner.EdgePoint(edge, centre, half, along);
            var enemy = NetworkObject.InstantiateAndSpawn(_enemyPrefab.gameObject, _network,
                destroyWithScene: true, position: position, rotation: Quaternion.identity).GetComponent<Enemy>();
            enemy.Launch(_basePoint, speed, health, kind, size, playerDamage, baseDamage);
            _alive.Add(enemy);
            return enemy;
        }

        // Server: the boss died, so the escorts are removed (own call: they would otherwise keep hitting after the win).
        private void DespawnEscorts()
        {
            foreach (var enemy in _alive)
            {
                if (!IsGone(enemy)) enemy.NetworkObject.Despawn();
            }
            _alive.Clear();
        }

        // Server: tell every machine (the host included, through loopback) the current state.
        private void BroadcastState()
        {
            using var writer = CreateStateWriter();
            _network.CustomMessagingManager.SendNamedMessageToAll(StateMessage, writer);
        }

        private void HandleStateRequest(ulong senderClientId, FastBufferReader payload)
        {
            using var writer = CreateStateWriter();
            _network.CustomMessagingManager.SendNamedMessage(StateMessage, senderClientId, writer);
        }

        private FastBufferWriter CreateStateWriter()
        {
            var writer = new FastBufferWriter(sizeof(int) * 5, Allocator.Temp);
            writer.WriteValueSafe(_wave);
            writer.WriteValueSafe(_total);
            writer.WriteValueSafe(_allCleared ? 1 : 0);
            writer.WriteValueSafe(_announceMap);
            writer.WriteValueSafe(_endless ? 1 : 0); // story 045
            return writer;
        }

        private void HandleState(ulong senderClientId, FastBufferReader payload)
        {
            payload.ReadValueSafe(out _wave);
            payload.ReadValueSafe(out _total);
            payload.ReadValueSafe(out int cleared);
            _allCleared = cleared != 0;
            payload.ReadValueSafe(out _announceMap);
            payload.ReadValueSafe(out int endless);
            _endless = endless != 0;
        }

        private void OnGUI()
        {
            if (_config == null || Event.current.type != EventType.Repaint) return;
            if (_network == null || !_network.IsListening) return;

            // Story 017: the label sits on the wave plate at the top centre; sizes are reference pixels.
            // "Get ready" covers the first-wave delay; the level number stays up through the rest periods.
            string text = _allCleared ? "All levels cleared" : _wave == 0 ? "Get ready..." : LevelText();
            float scale = UiSkin.Scale;
            var plateSize = _config.HudWavePlateSize * scale;
            var plate = new Rect((Screen.width - plateSize.x) * 0.5f, _config.HudWavePlateTop * scale, plateSize.x, plateSize.y);
            UiSkin.Frame(plate, _config.HudWavePlateTexture, _config.HudWavePlateBorder);
            var textRect = new Rect(plate.x, plate.y - _config.HudWaveTextLift * scale, plate.width, plate.height);
            UiSkin.Label(textRect, text, _config.WaveLabelFontSize, TextAnchor.MiddleCenter, _config.UiTextColor, FontStyle.Bold);

            DrawBossBars(plate.yMax + _config.HudBossBarSpacing * scale);
            DrawMapChangeMessage();
        }

        // Story 050: "Level n / total", rebuilt only when the level, the total or the config text changes (not per frame).
        private string LevelText()
        {
            string format = _endless ? _config.EndlessLevelLabelFormat : _config.LevelLabelFormat; // story 045: Endless shows no total
            if (_labelText == null || _labelWave != _wave || _labelTotal != _total || _labelEndless != _endless || !ReferenceEquals(_labelFormat, format))
            {
                _labelWave = _wave;
                _labelTotal = _total;
                _labelEndless = _endless;
                _labelFormat = format;
                try { _labelText = string.Format(_labelFormat, _wave, _total); }
                catch (FormatException) { _labelText = _labelFormat; }
            }
            return _labelText;
        }

        // Story 050: the centred "Map 2: Frozen Pass" message while the server has a map-change pause running (every machine).
        private void DrawMapChangeMessage()
        {
            if (_announceMap < 0 || _config.Maps == null || _announceMap >= _config.Maps.Length) return;
            if (_announceText == null || _announceFor != _announceMap || !ReferenceEquals(_announceFormat, _config.MapChangeFormat))
            {
                _announceFor = _announceMap;
                _announceFormat = _config.MapChangeFormat;
                try { _announceText = string.Format(_announceFormat, _announceMap + 1, _config.Maps[_announceMap].DisplayName); }
                catch (FormatException) { _announceText = _announceFormat; }
            }
            float height = _config.MapChangeFontSize * 1.6f * UiSkin.Scale;
            UiSkin.Label(new Rect(0f, (Screen.height - height) * 0.5f, Screen.width, height), _announceText,
                _config.MapChangeFontSize, TextAnchor.MiddleCenter, _config.MapChangeColor, FontStyle.Bold);
        }

        // Story 006: one wide bar per living mini-boss or boss, centred under the wave label, on every machine.
        // Reads the NetworkVariable-backed numbers on Enemy, so the host and clients draw the same thing.
        // Story 017: the bar sits in the spiked boss frame; the name and health text stay above it.
        private void DrawBossBars(float y)
        {
            float scale = UiSkin.Scale;
            float textHeight = _config.BossBarFontSize * 1.5f * scale;
            var size = _config.BossBarSize * scale;
            float x = (Screen.width - size.x) * 0.5f;
            foreach (var boss in Enemy.Bosses)
            {
                if (boss == null || !boss.IsSpawned || boss.ShownMaxHealth <= 0) continue; // not synced yet, or gone

                string title = boss.Kind == EnemyKind.Boss ? _config.BossLabel : _config.MiniBossLabel;
                float fraction = Mathf.Clamp01((float)boss.ShownHealth / boss.ShownMaxHealth);
                UiSkin.Label(new Rect(x, y, size.x, textHeight), $"{title}  {boss.ShownHealth} / {boss.ShownMaxHealth}",
                    _config.BossBarFontSize, TextAnchor.LowerCenter, _config.UiTextColor, FontStyle.Bold);
                var back = new Rect(x, y + textHeight, size.x, size.y);
                UiSkin.Bar(back, _config.HudBossBarTexture, _config.HudBossBarBorder, _config.HudBossBarFillInset, fraction,
                    _config.BossBarFillColor, _config.BossBarBackColor);

                y = back.yMax + _config.HudBossBarSpacing * scale; // the next bar, if two are alive, sits below
            }
        }
    }
}
