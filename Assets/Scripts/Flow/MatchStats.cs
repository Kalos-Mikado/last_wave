using System;
using System.Collections.Generic;
using LastWave.Config;
using LastWave.Enemies;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Flow
{
    /// <summary>One player's numbers for the match summary (story 041). Keyed by the player's network client id.</summary>
    public struct PlayerMatchStats
    {
        /// <summary>Network client id of the player.</summary>
        public ulong ClientId;
        /// <summary>Enemies this player's bullets killed (the killing blow).</summary>
        public int Kills;
        /// <summary>Health points this player's bullets removed from enemies (overkill is not counted).</summary>
        public int Damage;
        /// <summary>Whole health points this player restored to the city wall.</summary>
        public int Repaired;
        /// <summary>Revives completed that this player helped with.</summary>
        public int Revives;
        /// <summary>Times this player was downed.</summary>
        public int Downs;
    }

    /// <summary>
    /// Match summary numbers (story 041, brief MVP feature 41). Scene object in the Game scene (no NetworkObject, same pattern as
    /// <see cref="GameOutcome"/>). The SERVER counts per player (kills, damage, wall repaired, revives, downs) from small hooks in the
    /// gameplay scripts (<c>ServerAdd*</c> methods, all ignored on a client, with no instance, and once the game is over). Turret, mine and blast
    /// damage and kills are credited to nobody. When the result leaves None the server sends the whole table to every machine
    /// through a Netcode named message (sent from the same event, so before the result message); a client that joins late asks for it.
    /// A result back at None (restart) clears the table on every machine. Awards are worked out from the table on each machine
    /// (<see cref="BuildAwardLines"/>), so the same table gives the same awards everywhere.
    /// </summary>
    public sealed class MatchStats : MonoBehaviour
    {
        private const string StatsMessage = "LastWave.MatchStats";
        private const string StatsRequestMessage = "LastWave.MatchStatsRequest";
        private const int BytesPerRow = sizeof(ulong) + 5 * sizeof(int);

        /// <summary>Command-line argument (debug): fill the table with sample numbers, to capture the summary alone.</summary>
        public const string FakeStatsArgument = "--fake-stats";

        /// <summary>DEBUG (set by <c>ScreenshotOnArg</c> from <see cref="FakeStatsArgument"/>): the host (or an offline preview) starts with sample numbers for 4 players.</summary>
        public static bool DebugFakeStats;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null; // domain reload is off in the editor
            DebugFakeStats = false;
        }

        private readonly List<PlayerMatchStats> _rows = new List<PlayerMatchStats>();
        // Server: per downed player, which friends held revive and in which frame (everyone recent is credited when it completes).
        private readonly Dictionary<ulong, Dictionary<ulong, int>> _reviveNotes = new Dictionary<ulong, Dictionary<ulong, int>>();
        private NetworkManager _network;
        private GameOutcome _outcome;
        private bool _online;

        /// <summary>The stats object of the Game scene on this machine; null in other scenes.</summary>
        public static MatchStats Current { get; private set; }

        /// <summary>The table on this machine: live on the server, the received copy on a client (empty until the game ends).</summary>
        public IReadOnlyList<PlayerMatchStats> Rows => _rows;

        private bool Counting => (!_online || _network.IsServer) && !GameOutcome.IsOver;

        private void Start()
        {
            Current = this;
            _network = NetworkManager.Singleton;
            _online = _network != null && _network.IsListening;
            _outcome = FindFirstObjectByType<GameOutcome>();
            if (_outcome != null) _outcome.OnOutcomeChanged += HandleOutcomeChanged;

            if (_online)
            {
                _network.CustomMessagingManager.RegisterNamedMessageHandler(StatsMessage, HandleStatsMessage);
                if (_network.IsServer)
                {
                    _network.CustomMessagingManager.RegisterNamedMessageHandler(StatsRequestMessage, HandleStatsRequest);
                    Enemy.ServerEnemyKilled += HandleEnemyKilled;
                }
                else
                {
                    using var writer = new FastBufferWriter(sizeof(int), Allocator.Temp);
                    writer.WriteValueSafe(0);
                    _network.CustomMessagingManager.SendNamedMessage(StatsRequestMessage, NetworkManager.ServerClientId, writer);
                }
            }

            if (DebugFakeStats && (!_online || _network.IsServer)) FillFake();
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            if (_outcome != null) _outcome.OnOutcomeChanged -= HandleOutcomeChanged;
            Enemy.ServerEnemyKilled -= HandleEnemyKilled;
            var messaging = _network != null ? _network.CustomMessagingManager : null;
            if (messaging == null) return; // shutting down
            messaging.UnregisterNamedMessageHandler(StatsMessage);
            if (_network.IsServer) messaging.UnregisterNamedMessageHandler(StatsRequestMessage);
        }

        // ---- Server hooks (static, null-safe, ignored on a client and after the game ended) ----

        /// <summary>Server: <paramref name="clientId"/>'s bullet removed <paramref name="amount"/> health from an enemy. <see cref="Enemy.NoShooter"/> is ignored.</summary>
        public static void ServerAddDamage(ulong clientId, int amount)
        {
            if (Current == null || !Current.Counting || clientId == Enemy.NoShooter || amount <= 0) return;
            Current.Edit(clientId, (ref PlayerMatchStats r) => r.Damage += amount);
        }

        /// <summary>Server: <paramref name="clientId"/> restored <paramref name="points"/> whole health points to the wall (0 or less ignored).</summary>
        public static void ServerAddRepaired(ulong clientId, int points)
        {
            if (Current == null || !Current.Counting || points <= 0) return;
            Current.Edit(clientId, (ref PlayerMatchStats r) => r.Repaired += points);
        }

        /// <summary>Server: <paramref name="clientId"/> was downed.</summary>
        public static void ServerAddDown(ulong clientId)
        {
            if (Current == null || !Current.Counting) return;
            Current.Edit(clientId, (ref PlayerMatchStats r) => r.Downs++);
        }

        /// <summary>Server: <paramref name="reviverId"/> is holding revive on downed player <paramref name="downedId"/> this frame.</summary>
        public static void ServerNoteReviver(ulong downedId, ulong reviverId)
        {
            if (Current == null || !Current.Counting) return;
            if (!Current._reviveNotes.TryGetValue(downedId, out var notes))
            {
                notes = new Dictionary<ulong, int>();
                Current._reviveNotes[downedId] = notes;
            }
            notes[reviverId] = Time.frameCount;
        }

        /// <summary>
        /// Server: downed player <paramref name="downedId"/> stood up. Every friend who held revive on them this frame or the one before
        /// (so a group reviving together all count) gets one revive.
        /// </summary>
        public static void ServerRevived(ulong downedId)
        {
            if (Current == null || !Current.Counting) return;
            if (!Current._reviveNotes.TryGetValue(downedId, out var notes)) return;
            foreach (var pair in notes)
            {
                if (pair.Value < Time.frameCount - 1) continue;
                Current.Edit(pair.Key, (ref PlayerMatchStats r) => r.Revives++);
            }
            Current._reviveNotes.Remove(downedId);
        }

        private void HandleEnemyKilled(Enemy enemy)
        {
            if (!Counting || enemy == null || enemy.LastShooterClientId == Enemy.NoShooter) return;
            Edit(enemy.LastShooterClientId, (ref PlayerMatchStats r) => r.Kills++);
        }

        private delegate void RowEdit(ref PlayerMatchStats row);

        private void Edit(ulong clientId, RowEdit edit)
        {
            int index = IndexOf(clientId);
            if (index < 0)
            {
                _rows.Add(new PlayerMatchStats { ClientId = clientId });
                index = _rows.Count - 1;
            }
            var row = _rows[index];
            edit(ref row);
            _rows[index] = row;
        }

        private int IndexOf(ulong clientId)
        {
            for (int i = 0; i < _rows.Count; i++) if (_rows[i].ClientId == clientId) return i;
            return -1;
        }

        // ---- Sync ----

        // Every machine: the game ended (server: send the table) or restarted (everyone: clear).
        private void HandleOutcomeChanged(GameResult result)
        {
            if (result == GameResult.None)
            {
                _rows.Clear();
                _reviveNotes.Clear();
                return;
            }
            if (!_online || !_network.IsServer) return;
            foreach (var id in _network.ConnectedClientsIds) // a player with no numbers still gets a row
            {
                if (IndexOf(id) < 0) _rows.Add(new PlayerMatchStats { ClientId = id });
            }
            SendTable(null);
        }

        private void HandleStatsRequest(ulong senderClientId, FastBufferReader payload)
        {
            if (GameOutcome.IsOver) SendTable(senderClientId);
        }

        // target null = everyone.
        private void SendTable(ulong? target)
        {
            using var writer = new FastBufferWriter(sizeof(int) + _rows.Count * BytesPerRow + 16, Allocator.Temp);
            writer.WriteValueSafe(_rows.Count);
            foreach (var r in _rows)
            {
                writer.WriteValueSafe(r.ClientId);
                writer.WriteValueSafe(r.Kills);
                writer.WriteValueSafe(r.Damage);
                writer.WriteValueSafe(r.Repaired);
                writer.WriteValueSafe(r.Revives);
                writer.WriteValueSafe(r.Downs);
            }
            var messaging = _network.CustomMessagingManager;
            if (target.HasValue) messaging.SendNamedMessage(StatsMessage, target.Value, writer);
            else messaging.SendNamedMessageToAll(StatsMessage, writer);
        }

        // Clients: replace the table. The host's own broadcast loops back here and is ignored (its table is already the live one).
        private void HandleStatsMessage(ulong senderClientId, FastBufferReader payload)
        {
            if (_network.IsServer) return;
            payload.ReadValueSafe(out int count);
            _rows.Clear();
            for (int i = 0; i < count; i++)
            {
                var r = new PlayerMatchStats();
                payload.ReadValueSafe(out r.ClientId);
                payload.ReadValueSafe(out r.Kills);
                payload.ReadValueSafe(out r.Damage);
                payload.ReadValueSafe(out r.Repaired);
                payload.ReadValueSafe(out r.Revives);
                payload.ReadValueSafe(out r.Downs);
                _rows.Add(r);
            }
        }

        // ---- Display helpers ----

        /// <summary>Text for a player's table row: <see cref="GameConfig.PlayerNameFormat"/> with the slot, plus the character name when the config has one.</summary>
        /// <param name="config">The config.</param>
        /// <param name="clientId">The player's client id.</param>
        public static string PlayerName(GameConfig config, ulong clientId)
        {
            int number = config.PlayerSlot(clientId) + 1;
            var character = config.CharacterForClient(clientId);
            return character != null && !string.IsNullOrEmpty(character.DisplayName)
                ? string.Format(config.PlayerNameWithCharacterFormat, number, character.DisplayName)
                : string.Format(config.PlayerNameFormat, number);
        }

        /// <summary>
        /// The award lines for a table: Lifesaver (most revives), Mechanic (most wall repaired), Hunter (most kills), each as
        /// <see cref="GameConfig.AwardLineFormat"/> with the leader(s)' names. A category is skipped when its best value is below
        /// <see cref="GameConfig.AwardMinimumValue"/>; on a tie every leader is listed.
        /// </summary>
        /// <param name="rows">The table.</param>
        /// <param name="config">The config (texts, minimum).</param>
        public static List<string> BuildAwardLines(IReadOnlyList<PlayerMatchStats> rows, GameConfig config)
        {
            var lines = new List<string>();
            AddAward(lines, rows, config, config.AwardLifesaverText, r => r.Revives);
            AddAward(lines, rows, config, config.AwardMechanicText, r => r.Repaired);
            AddAward(lines, rows, config, config.AwardHunterText, r => r.Kills);
            return lines;
        }

        private static void AddAward(List<string> lines, IReadOnlyList<PlayerMatchStats> rows, GameConfig config, string title, Func<PlayerMatchStats, int> value)
        {
            int best = 0;
            foreach (var r in rows) best = Mathf.Max(best, value(r));
            if (best <= 0 || best < config.AwardMinimumValue) return;
            var names = new List<string>();
            foreach (var r in rows) if (value(r) == best) names.Add(PlayerName(config, r.ClientId));
            lines.Add(string.Format(config.AwardLineFormat, title, string.Join(", ", names)));
        }

        // DEBUG: sample numbers (two ties on purpose, to show the tie rule).
        private void FillFake()
        {
            int[,] sample =
            {
                { 42, 3150, 120, 1, 2 },
                { 31, 2480, 340, 3, 1 },
                { 42, 3010, 60, 0, 4 },
                { 12, 900, 80, 3, 0 },
            };
            _rows.Clear();
            for (int i = 0; i < sample.GetLength(0); i++)
            {
                _rows.Add(new PlayerMatchStats
                {
                    ClientId = (ulong)i, Kills = sample[i, 0], Damage = sample[i, 1], Repaired = sample[i, 2], Revives = sample[i, 3], Downs = sample[i, 4],
                });
            }
        }
    }
}
