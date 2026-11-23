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
        /// Story 026: the number of waves of a set without building it: the map's Free Play rows (the config's <see cref="GameConfig.Waves"/> when the map has none). No allocation.
        /// </summary>
        /// <param name="config">The game config.</param>
        /// <param name="map">The chosen map.</param>
        public static int WaveCount(GameConfig config, MapDefinition map)
        {
            if (map != null && map.FreePlayWaves != null && map.FreePlayWaves.Length > 0) return map.FreePlayWaves.Length;
            return config.Waves.Length;
        }

        /// <summary>
        /// Story 026: the waves and bosses a match runs, with the difficulty applied. Free Play
        /// uses the map's <see cref="MapDefinition.FreePlayWaves"/> and <see cref="MapDefinition.FreePlayBosses"/>, or the
        /// config's <see cref="GameConfig.Waves"/> and <see cref="GameConfig.Bosses"/> when the map has no rows of its own.
        /// Counts, health, speed and spawn intervals are multiplied (counts and health rounded, never below 1); bosses
        /// get the health and speed multipliers. All multipliers 1 (Medium) returns the rows' values unchanged. Allocates new
        /// rows (the config is never modified): call once per run, not per frame.
        /// </summary>
        /// <param name="config">The game config.</param>
        /// <param name="map">The chosen map.</param>
        /// <param name="difficulty">The chosen difficulty.</param>
        /// <param name="bosses">The bosses of the set, scaled.</param>
        public static WaveDefinition[] BuildWaves(GameConfig config, MapDefinition map,
            DifficultyDefinition difficulty, out BossDefinition[] bosses)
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
                    Count = Mathf.Max(1, Mathf.RoundToInt(w.Count * difficulty.CountMultiplier)),
                    Speed = w.Speed * difficulty.SpeedMultiplier,
                    Health = Mathf.Max(1, Mathf.RoundToInt(w.Health * difficulty.HealthMultiplier)),
                    Edges = w.Edges,
                    SpawnInterval = w.SpawnInterval * difficulty.SpawnIntervalMultiplier,
                    Specials = ScaleSpecials(w.Specials, difficulty.CountMultiplier),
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
                    Health = Mathf.Max(1, Mathf.RoundToInt(b.Health * difficulty.HealthMultiplier)),
                    Speed = b.Speed * difficulty.SpeedMultiplier,
                    PlayerDamage = b.PlayerDamage, BaseDamage = b.BaseDamage, Edge = b.Edge,
                };
            }
            return waves;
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
    /// Runs the enemy waves of the chosen match in the Game scene (story 026: the chosen
    /// map's Free Play set, with the difficulty applied; built by <see cref="WavePlanner.BuildWaves"/> from
    /// <see cref="MatchSetup"/> each time the runner starts, so Restart replays the same match). Scene object, not a NetworkObject: the server (host)
    /// spawns every enemy and decides when waves start and end; clients never spawn. The current wave
    /// number reaches every machine through a Netcode named message (sent on every change, and on request
    /// when a client's scene finishes loading, so a late joiner is caught up).
    /// Wave 1 starts after <see cref="GameConfig.FirstWaveDelaySeconds"/>; waves are separated by
    /// <see cref="GameConfig.WaveRestSeconds"/>. All numbers come from <see cref="GameConfig"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// var waves = FindFirstObjectByType&lt;WaveManager&gt;();
    /// waves.OnAllWavesCleared += () => Debug.Log("win");   // server only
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

        /// <summary>Test aid (story 034, <c>--start-wave</c>): the 1-based wave the runner starts at; 0 or 1 is a normal start.</summary>
        public static int DebugStartWave;

        /// <summary>Test aid (story 031, <c>--spawn kind[:count]</c>): a special kind that makes the first wave of the run consist of only that kind. Normal = off.</summary>
        public static EnemyKind DebugSpawnKind;

        /// <summary>Test aid (story 031): how many of <see cref="DebugSpawnKind"/> the first wave has.</summary>
        public static int DebugSpawnCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DebugSwarmCount = 0; // domain reload is off in the editor
            DebugStartWave = 0;
            DebugSpawnKind = EnemyKind.Normal;
            DebugSpawnCount = 0;
        }

        private readonly List<Enemy> _alive = new List<Enemy>();
        private GameConfig _config;
        private NetworkManager _network;
        private int _wave;   // 0 until wave 1 starts; on every machine
        private int _total;
        private bool _allCleared;
        private WaveDefinition[] _waves;     // server: the current run's waves (difficulty applied)
        private BossDefinition[] _bosses;    // server: the current run's bosses

        /// <summary>Server only: a wave began (1-based wave number).</summary>
        public event Action<int> OnWaveStarted;

        /// <summary>Server only: every enemy of a wave is dead (1-based wave number).</summary>
        public event Action<int> OnWaveCleared;

        /// <summary>
        /// Server only: the team has won. Raised when the game-ending boss (<see cref="EnemyKind.Boss"/>) is dead
        /// (its escorts are despawned first, and <see cref="OnWaveCleared"/> fires for that wave), or, when the
        /// config has no such boss, when the last wave's enemies are all dead. Every machine learns it through
        /// the state message ("All waves cleared"), but the EVENT itself is raised on the server only (story 007:
        /// <c>GameOutcome</c> listens here and tells the clients).
        /// </summary>
        public event Action OnAllWavesCleared;

        /// <summary>Current wave, 1-based; 0 before wave 1. Same value on every machine (clients: via message).</summary>
        public int CurrentWave => _wave;

        /// <summary>Story 026: number of waves of the chosen map's Free Play set (10 for the default). Same on every machine once the state message arrived.</summary>
        public int TotalWaves => _total;

        private void Start()
        {
            _config = GameConfig.Instance;
            _total = WavePlanner.WaveCount(_config, MatchSetup.CurrentMap(_config));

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
                StartCoroutine(RunWaves());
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

        // Server: the chosen match's waves and bosses, read from MatchSetup when a run starts (start and Restart).
        private void BuildPlan()
        {
            var map = MatchSetup.CurrentMap(_config);
            _waves = WavePlanner.BuildWaves(_config, map, MatchSetup.CurrentDifficulty(_config), out _bosses);
            _total = _waves.Length;
            Debug.Log($"WaveManager: {map.DisplayName}, " +
                      $"difficulty {MatchSetup.CurrentDifficulty(_config).DisplayName}: {_total} waves.");
        }

        private IEnumerator RunWaves()
        {
            BuildPlan();
            BroadcastState(); // the total may differ from what clients guessed
            yield return new WaitForSeconds(_config.FirstWaveDelaySeconds);

            for (int wave = Mathf.Clamp(DebugStartWave, 1, _total); wave <= _total; wave++)
            {
                _wave = wave;
                BroadcastState();
                OnWaveStarted?.Invoke(wave);

                var definition = WavePlanner.GetWave(_waves, wave);
                if (DebugSwarmCount > 0)
                {
                    definition = new WaveDefinition { Count = DebugSwarmCount, Speed = definition.Speed, Health = definition.Health,
                        Edges = definition.Edges, SpawnInterval = 0.1f, Specials = definition.Specials };
                }
                // Test aid (--spawn): the first wave of this run is only the chosen special kind.
                if (DebugSpawnKind.IsSpecial() && wave == Mathf.Clamp(DebugStartWave, 1, _total))
                {
                    definition = new WaveDefinition { Count = 0, Speed = definition.Speed, Health = definition.Health,
                        Edges = definition.Edges, SpawnInterval = 0.5f,
                        Specials = new[] { new SpecialSpawn { Kind = DebugSpawnKind, Count = Mathf.Max(1, DebugSpawnCount) } } };
                }
                var order = BuildSpawnOrder(definition);

                // Story 006: the wave's boss (if any) comes first, then the table's enemies follow as its escorts.
                var boss = WavePlanner.FindBoss(_bosses, wave);
                bool bossEndsGame = boss != null && boss.Kind == EnemyKind.Boss;
                Enemy bossEnemy = boss != null ? SpawnBoss(boss) : null;

                for (int i = 0; i < order.Count; i++)
                {
                    if (bossEndsGame && IsGone(bossEnemy)) break; // boss already dead: no more escorts
                    SpawnEnemy(definition, i, order[i]);
                    if (i < order.Count - 1) yield return new WaitForSeconds(definition.SpawnInterval);
                }

                // Dead or despawned (destroyed objects compare equal to null).
                _alive.RemoveAll(IsGone);
                while (!WavePlanner.IsWaveOver(true, _alive.Count, bossEndsGame && bossEnemy != null, bossEnemy != null && !IsGone(bossEnemy)))
                {
                    yield return null;
                    _alive.RemoveAll(IsGone);
                }

                if (bossEndsGame) DespawnEscorts(); // the boss is dead: the team has won, nothing keeps attacking
                if (bossEndsGame || wave == _total)
                {
                    // Story 026: the win is raised BEFORE the last OnWaveCleared, so GameOutcome.IsOver is already true when
                    // the rest listeners (full heal, respawn, upgrade cards) hear it and they skip the rest. They must not
                    // detect the last wave from GameConfig.Waves.Length: a map's Free Play set can have another length.
                    _allCleared = true;
                    BroadcastState();
                    OnAllWavesCleared?.Invoke();
                    OnWaveCleared?.Invoke(wave);
                    yield break;
                }
                OnWaveCleared?.Invoke(wave);
                yield return new WaitForSeconds(_config.WaveRestSeconds);
            }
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
        }

        /// <summary>
        /// Server only (story 007): a new game. Stops and clears everything, goes back to before wave 1 on every
        /// machine and starts the runner again (so wave 1 comes after the first-wave delay). Ignored on a client.
        /// </summary>
        public void ServerReset()
        {
            if (_network == null || !_network.IsListening || !_network.IsServer) return;
            ServerStopAndClear();
            _wave = 0;
            _allCleared = false;
            BroadcastState();
            StartCoroutine(RunWaves());
        }

        private static bool IsGone(Enemy enemy) => enemy == null || !enemy.IsSpawned;

        // Story 031: the kind of every enemy of a wave in spawn order: the normal ones, with each special inserted at a random
        // place so they come mixed in. A special the chosen map has no row for is left out.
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

        private void SpawnEnemy(WaveDefinition definition, int index, EnemyKind kind)
        {
            var edge = WavePlanner.EdgeForSpawn(definition.Edges, index);
            float along = UnityEngine.Random.Range(-1f, 1f);
            if (!kind.IsSpecial())
            {
                SpawnAt(edge, along, definition.Speed, definition.Health);
                return;
            }
            // A special: its own speed, health and damage from the map row, with the difficulty's health and speed multipliers.
            var row = _config.GetSpecial(kind);
            var difficulty = MatchSetup.CurrentDifficulty(_config);
            SpawnAt(edge, along, row.Speed * difficulty.SpeedMultiplier,
                Mathf.Max(1, Mathf.RoundToInt(row.Health * difficulty.HealthMultiplier)), kind, 1f, row.PlayerDamage, row.BaseDamage);
        }

        // Same enemy prefab as every wave enemy; only the numbers differ.
        private Enemy SpawnBoss(BossDefinition boss)
        {
            var edge = WavePlanner.EdgeForSpawn(boss.Edge, 0);
            return SpawnAt(edge, 0f, boss.Speed, boss.Health, boss.Kind, boss.Size, boss.PlayerDamage, boss.BaseDamage);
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
            var writer = new FastBufferWriter(sizeof(int) * 3, Allocator.Temp);
            writer.WriteValueSafe(_wave);
            writer.WriteValueSafe(_total);
            writer.WriteValueSafe(_allCleared ? 1 : 0);
            return writer;
        }

        private void HandleState(ulong senderClientId, FastBufferReader payload)
        {
            payload.ReadValueSafe(out _wave);
            payload.ReadValueSafe(out _total);
            payload.ReadValueSafe(out int cleared);
            _allCleared = cleared != 0;
        }

        private void OnGUI()
        {
            if (_config == null || Event.current.type != EventType.Repaint) return;
            if (_network == null || !_network.IsListening) return;

            // Story 017: the label sits on the wave plate at the top centre; sizes are reference pixels.
            // "Get ready" covers the first-wave delay; the wave number stays up through the rest periods.
            string text = _allCleared ? "All waves cleared"
                : _wave == 0 ? "Get ready..."
                : $"Wave {_wave} / {_total}";
            float scale = UiSkin.Scale;
            var plateSize = _config.HudWavePlateSize * scale;
            var plate = new Rect((Screen.width - plateSize.x) * 0.5f, _config.HudWavePlateTop * scale, plateSize.x, plateSize.y);
            UiSkin.Frame(plate, _config.HudWavePlateTexture, _config.HudWavePlateBorder);
            var textRect = new Rect(plate.x, plate.y - _config.HudWaveTextLift * scale, plate.width, plate.height);
            UiSkin.Label(textRect, text, _config.WaveLabelFontSize, TextAnchor.MiddleCenter, _config.UiTextColor, FontStyle.Bold);

            DrawBossBars(plate.yMax + _config.HudBossBarSpacing * scale);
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
