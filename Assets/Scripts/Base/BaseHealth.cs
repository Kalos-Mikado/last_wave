using System;
using LastWave.Config;
using LastWave.Network;
using LastWave.UI;
using LastWave.Player;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Base
{
    /// <summary>
    /// Plain base arithmetic with no Unity scene or network dependency, so it can be unit tested later.
    /// </summary>
    public static class BaseRules
    {
        /// <summary>Health after taking damage, clamped at 0. Damage of 0 or less changes nothing.</summary>
        public static float ApplyDamage(float current, int damage)
        {
            return damage <= 0 ? current : Mathf.Max(0f, current - damage);
        }

        /// <summary>Health after repairing for <paramref name="deltaSeconds"/>, clamped to <paramref name="max"/>. A dead wall (0) stays dead.</summary>
        public static float ApplyRepair(float current, float max, float perSecond, float deltaSeconds)
        {
            if (current <= 0f || perSecond <= 0f || deltaSeconds <= 0f) return current;
            return Mathf.Min(max, current + perSecond * deltaSeconds);
        }

        /// <summary>True when the two points are at most <paramref name="range"/> apart.</summary>
        public static bool IsInRange(Vector2 a, Vector2 b, float range)
        {
            return (a - b).sqrMagnitude <= range * range;
        }

        /// <summary>The whole-point health shown and synchronised: rounded up, so only exactly 0 reads as 0.</summary>
        public static int DisplayHealth(float health)
        {
            return Mathf.CeilToInt(health);
        }

        /// <summary>
        /// Story 048: which wall look to show: 0 normal when the health fraction is above <paramref name="damagedThreshold"/>,
        /// 1 damaged from that fraction down to just above <paramref name="destroyedThreshold"/>, 2 destroyed at or below it
        /// (and always at 0).
        /// </summary>
        public static int LookIndexFor(int shown, int max, float damagedThreshold, float destroyedThreshold)
        {
            if (shown <= 0) return 2;
            float fraction = max > 0 ? (float)shown / max : 0f;
            return fraction > damagedThreshold ? 0 : fraction > destroyedThreshold ? 1 : 2;
        }
    }

    /// <summary>
    /// Story 048: the CITY WALL in the Game scene (the component keeps its old name BaseHealth): its one shared health pool, damage from enemies, repair, health bar and look.
    /// Scene object, not a NetworkObject (same pattern as WaveManager): the server (host) holds the real
    /// health and is the only one that changes it; every machine learns the whole-point value through a
    /// Netcode named message (sent when the value changes, and on request when a client's scene finishes
    /// loading, so a late joiner is caught up). The host receives its own message through loopback.
    /// Brief MVP feature 4; values come from <see cref="GameConfig"/>.
    /// Story 048: the pictures, segment stack and box collider are <see cref="CityWall"/>'s; this class tells it which look to show.
    /// </summary>
    /// <example>
    /// <code>
    /// var baseHealth = FindFirstObjectByType&lt;BaseHealth&gt;();
    /// baseHealth.OnBaseDestroyed += () => Debug.Log("lose");   // story 007 listens here
    /// </code>
    /// </example>
    public sealed class BaseHealth : MonoBehaviour
    {
        private const string StateMessage = "LastWave.BaseState";
        private const string StateRequestMessage = "LastWave.BaseStateRequest";

        /// <summary>Test aid (<c>--wall-health</c>): the host starts with this fraction of the wall's health (0 to 1). -1 = off.</summary>
        public static float DebugStartFraction = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DebugStartFraction = -1f; // domain reload is off in the editor
        }

        private CityWall _city;
        private Collider2D _collider;
        private int _shownLook = -1;
        private GameConfig _config;
        private NetworkManager _network;
        private float _health;      // server only: exact value
        private int _shown;         // every machine: whole points, same everywhere
        private bool _destroyed;    // every machine
        private int _max;           // every machine: the wall's current maximum health (story 042: the team shop can raise it)
        private int _sentMax;       // server: the maximum the last state message carried

        /// <summary>Whole-point health, 0 up to <see cref="MaxHealth"/>. Same value on every machine (clients: via message).</summary>
        public int Health => _shown;

        /// <summary>Highest health: <see cref="GameConfig.BaseMaxHealth"/> plus what the team shop added (story 042). Same value on every machine.</summary>
        public int MaxHealth => _config != null ? _max : GameConfig.Instance.BaseMaxHealth;

        /// <summary>True once health reached 0; turns back only through <see cref="ServerReset"/> (a restart).</summary>
        public bool IsDestroyed => _destroyed;

        /// <summary>True while the base is alive and below full health, so repairing does something.</summary>
        public bool NeedsRepair => !_destroyed && _shown < MaxHealth;

        /// <summary>World position of the wall's centre on its front face (set by <see cref="CityWall"/> from the playfield).</summary>
        public Vector2 Position => transform.position;

        /// <summary>The wall's solid box (full playfield height, ending at the front face), or null when the scene has none.</summary>
        public Collider2D Collider => _collider != null ? _collider : GetComponent<Collider2D>();

        /// <summary>Distance from a world point to the nearest point of the wall's box (0 inside it). Repair range is measured with this, so any y along the wall counts.</summary>
        /// <param name="point">World point.</param>
        public float DistanceTo(Vector2 point)
        {
            var box = Collider;
            return box == null ? (point - Position).magnitude : (box.ClosestPoint(point) - point).magnitude;
        }

        /// <summary>Raised on every machine when <see cref="Health"/> changes (previous, current).</summary>
        public event Action<int, int> OnHealthChanged;

        /// <summary>
        /// Raised once when the base is destroyed: on the server at the moment health reaches 0, on a client
        /// when the message arrives. Raised again in a later game after <see cref="ServerReset"/>.
        /// <c>GameOutcome</c> (story 007, server) turns it into the lose screen.
        /// </summary>
        public event Action OnBaseDestroyed;

        private void Start()
        {
            _config = GameConfig.Instance;
            _max = _config.BaseMaxHealth;
            _sentMax = _max;
            _health = _max;
            _shown = _max;
            _collider = GetComponent<Collider2D>();
            _city = GetComponent<CityWall>();

            _network = NetworkManager.Singleton;
            if (_network == null || !_network.IsListening)
            {
                Debug.LogWarning("BaseHealth: no running NetworkManager (game scene opened without a room); wall health is local only.");
                return;
            }

            // The host receives its own broadcasts through loopback, so it registers the state handler too.
            _network.CustomMessagingManager.RegisterNamedMessageHandler(StateMessage, HandleState);
            if (_network.IsServer)
            {
                if (DebugStartFraction >= 0f) // test aid: see the damaged and destroyed looks at once
                {
                    _health = _max * Mathf.Clamp(DebugStartFraction, 0.01f, 1f);
                    _shown = BaseRules.DisplayHealth(_health);
                    ApplyLook();
                }
                _network.CustomMessagingManager.RegisterNamedMessageHandler(StateRequestMessage, HandleStateRequest);
            }
            else
            {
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

        /// <summary>
        /// Server only: an enemy hit. Removes health, clamped at 0; at 0 the base is destroyed.
        /// Ignored (with a warning) on a client, for amounts of 0 or less, and once the base is destroyed.
        /// </summary>
        /// <param name="amount">Points of damage, positive.</param>
        public void TakeDamage(int amount)
        {
            if (!IsServerRunning("BaseHealth.TakeDamage")) return;
            if (amount <= 0 || _health <= 0f) return;
            SetServerHealth(BaseRules.ApplyDamage(_health, amount));
        }

        /// <summary>
        /// Server only: restores health, clamped to <see cref="MaxHealth"/>. Ignored (with a warning) on a client,
        /// for amounts of 0 or less, and once the base is destroyed. The caller (PlayerRepair) checks the range.
        /// </summary>
        /// <param name="perSecond">Points restored per second.</param>
        /// <param name="deltaSeconds">Time this repair covers, in seconds (frame time).</param>
        public void Repair(float perSecond, float deltaSeconds)
        {
            if (!IsServerRunning("BaseHealth.Repair")) return;
            if (_health <= 0f || Flow.GameOutcome.IsOver) return; // story 007: no repairing after the game ended
            SetServerHealth(BaseRules.ApplyRepair(_health, _max, perSecond, deltaSeconds));
        }

        /// <summary>
        /// Server only (story 050): restores a fraction of the wall's maximum health (at a map change), clamped to <see cref="MaxHealth"/>.
        /// A destroyed wall stays destroyed. Ignored (with a warning) on a client and while the game is over.
        /// </summary>
        /// <param name="fraction">0 to 1 of the maximum health.</param>
        public void ServerHeal(float fraction)
        {
            if (!IsServerRunning("BaseHealth.ServerHeal")) return;
            if (_health <= 0f || fraction <= 0f || Flow.GameOutcome.IsOver) return;
            SetServerHealth(Mathf.Min(_max, _health + _max * fraction));
        }

        /// <summary>
        /// Server only (story 007): a new game. Health back to full and the destroyed flag cleared on every machine
        /// (through the usual state message). Ignored (with a warning) on a client.
        /// </summary>
        public void ServerReset()
        {
            if (!IsServerRunning("BaseHealth.ServerReset")) return;
            _max = _config.BaseMaxHealth; // story 042: shop additions to the maximum end with the game
            SetServerHealth(_max);
        }

        /// <summary>
        /// Server only (story 042, team shop): raises the wall's maximum health by <paramref name="amount"/> and adds the same
        /// amount to its current health (a living wall), like a player's max health upgrade. Synchronised to every machine.
        /// Ignored (with a warning) on a client; returns false for an amount of 0 or less, a destroyed wall or while the game is over.
        /// </summary>
        /// <param name="amount">Points to add to the maximum, positive.</param>
        public bool ServerRaiseMaxHealth(int amount)
        {
            if (!IsServerRunning("BaseHealth.ServerRaiseMaxHealth")) return false;
            if (amount <= 0 || _health <= 0f || Flow.GameOutcome.IsOver) return false;
            _max += amount;
            SetServerHealth(Mathf.Min(_max, _health + amount));
            return true;
        }

        private bool IsServerRunning(string caller)
        {
            if (_network == null || !_network.IsListening || !_network.IsServer)
            {
                Debug.LogWarning($"{caller} is server-only; call ignored.");
                return false;
            }
            return true;
        }

        // Server: store the exact value, and broadcast when the whole-point value or the destroyed flag changed.
        private void SetServerHealth(float value)
        {
            _health = value;
            int shown = BaseRules.DisplayHealth(_health);
            bool destroyed = _health <= 0f;
            if (shown == _shown && destroyed == _destroyed && _max == _sentMax) return;
            _sentMax = _max;

            using var writer = CreateStateWriter(shown, destroyed, _max);
            _network.CustomMessagingManager.SendNamedMessageToAll(StateMessage, writer); // host: handled through loopback
        }

        private void HandleStateRequest(ulong senderClientId, FastBufferReader payload)
        {
            using var writer = CreateStateWriter(_shown, _destroyed, _max);
            _network.CustomMessagingManager.SendNamedMessage(StateMessage, senderClientId, writer);
        }

        private static FastBufferWriter CreateStateWriter(int shown, bool destroyed, int max)
        {
            var writer = new FastBufferWriter(sizeof(int) * 3, Allocator.Temp);
            writer.WriteValueSafe(shown);
            writer.WriteValueSafe(destroyed ? 1 : 0);
            writer.WriteValueSafe(max);
            return writer;
        }

        // Every machine, the server included (loopback): the one place the shown state changes.
        private void HandleState(ulong senderClientId, FastBufferReader payload)
        {
            if (senderClientId != NetworkManager.ServerClientId) return; // only the server's messages count
            payload.ReadValueSafe(out int shown);
            payload.ReadValueSafe(out int destroyedFlag);
            payload.ReadValueSafe(out int max);
            if (max > 0) _max = max;
            bool destroyed = destroyedFlag != 0;

            int previous = _shown;
            bool wasDestroyed = _destroyed;
            _shown = shown;
            _destroyed = destroyed;
            ApplyLook();

            if (previous != shown) OnHealthChanged?.Invoke(previous, shown);
            if (destroyed && !wasDestroyed) OnBaseDestroyed?.Invoke();
        }

        // Story 048: the look follows the shown health (same on every machine): normal, damaged, destroyed.
        private void ApplyLook()
        {
            if (_city == null) return;
            int index = _destroyed ? 2 : BaseRules.LookIndexFor(_shown, _max, _config.WallDamagedThreshold, _config.WallDestroyedThreshold);
            if (index == _shownLook) return;
            _shownLook = index;
            _city.SetLook(index);
        }

        // Story 048: the wall bar is fixed on the screen (the wall is taller than the view), under the minimap.
        private void OnGUI()
        {
            if (_config == null || Event.current.type != EventType.Repaint) return;
            float scale = UiSkin.Scale;
            Vector2 size = _config.BaseBarSize * scale;
            var back = new Rect(_config.WallBarPosition.x * scale, _config.WallBarPosition.y * scale, size.x, size.y);
            float fraction = Mathf.Clamp01((float)_shown / Mathf.Max(1, _max));
            UiSkin.Bar(back, _config.HudBaseBarTexture, _config.HudBaseBarBorder, _config.HudBaseBarFillInset, fraction,
                _config.BaseBarFillColor, _config.HealthBarBackColor);
        }
    }
}
