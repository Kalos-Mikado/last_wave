using System.Collections.Generic;
using LastWave.Base;
using LastWave.Config;
using LastWave.Enemies;
using LastWave.Flow;
using LastWave.Player;
using LastWave.UI;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Items
{
    /// <summary>
    /// Story 043: the Game scene's drop manager (a scene object, no NetworkObject; built by LastWaveSetup with the registered
    /// <see cref="Pickup"/> prefab). On the server it rolls a drop for every real kill (<see cref="Enemy.ServerEnemyKilled"/>: never for
    /// a despawn or a Bomber that blew itself up), spawns at most one pickup at the death position, drops nothing once the game is over
    /// or during a map change, and clears the ground on a map change. On every machine it draws the "took a pickup" popups.
    /// Test aid: <c>--drop medkit|power|repair|all</c> puts those pickups on the ground right of the host's player at the start.
    /// </summary>
    public sealed class PickupDrops : MonoBehaviour
    {
        [SerializeField] private GameObject _pickupPrefab;

        /// <summary>Test aid (<c>--drop</c>): kinds the host puts on the ground at start. Null = off.</summary>
        public static List<PickupKind> DebugDrop;

        private struct Popup
        {
            public PickupKind Kind;
            public ulong Taker;
            public Vector2 StartPosition;
            public float Born;
        }

        private static readonly List<Popup> Popups = new List<Popup>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DebugDrop = null; // domain reload is off in the editor
            Popups.Clear();
            Current = null;
        }

        /// <summary>The drop manager of the Game scene on this machine; null in other scenes.</summary>
        public static PickupDrops Current { get; private set; }

        private const int GuiDepth = -96;

        private NetworkManager _network;
        private WaveManager _waves;
        private bool _subscribed;
        private GameOutcome _outcome;
        private bool _inMapChange;
        private int _debugFrame = -1;

        /// <summary>Shows the popup text over the player who took a pickup (follows that player). Any machine; ignored with no manager.</summary>
        /// <param name="kind">What was taken.</param>
        /// <param name="takerClientId">Owner of the player who took it.</param>
        /// <param name="position">Where the pickup was (used when the player cannot be found).</param>
        public static void ShowPopup(PickupKind kind, ulong takerClientId, Vector2 position)
        {
            if (Current == null) return;
            Popups.Add(new Popup { Kind = kind, Taker = takerClientId, StartPosition = position, Born = Time.time });
        }

        private void Start()
        {
            Current = this;
            _network = NetworkManager.Singleton;
            if (_network == null || !_network.IsListening || !_network.IsServer) return;
            Enemy.ServerEnemyKilled += HandleEnemyKilled;
            _subscribed = true;
            _waves = FindFirstObjectByType<WaveManager>();
            if (_waves != null)
            {
                _waves.OnMapChangeStarted += HandleMapChangeStarted;
                _waves.OnWaveStarted += HandleWaveStarted;
            }
            if (DebugDrop != null && DebugDrop.Count > 0) _debugFrame = Time.frameCount + 10; // let the scene and prefabs settle
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            if (_subscribed) Enemy.ServerEnemyKilled -= HandleEnemyKilled;
            if (_waves != null)
            {
                _waves.OnMapChangeStarted -= HandleMapChangeStarted;
                _waves.OnWaveStarted -= HandleWaveStarted;
            }
            if (_outcome != null) _outcome.OnOutcomeChanged -= HandleOutcomeChanged;
            Popups.Clear();
        }

        // Server: the game ended or restarted, so the ground is cleared (drops never outlive a game).
        private void HandleOutcomeChanged(GameResult result) => Pickup.ServerDespawnAll();

        // The ground belongs to one map: the pause between maps clears it and drops nothing until the next level starts.
        private void HandleMapChangeStarted()
        {
            _inMapChange = true;
            Pickup.ServerDespawnAll();
        }

        private void HandleWaveStarted(int level) => _inMapChange = false;

        private void HandleEnemyKilled(Enemy enemy)
        {
            if (enemy == null || _pickupPrefab == null || _inMapChange || GameOutcome.IsOver) return;
            var config = GameConfig.Instance;
            int kind = PickupRules.Roll(config.DropChances, enemy.Kind, Random.value);
            if (kind < 0) return;
            ServerSpawn((PickupKind)kind, enemy.transform.position);
        }

        private void ServerSpawn(PickupKind kind, Vector2 position)
        {
            var pickup = NetworkObject.InstantiateAndSpawn(_pickupPrefab, _network, destroyWithScene: true, position: position)
                .GetComponent<Pickup>();
            pickup.ServerInit(kind);
        }

        private void Update()
        {
            // GameOutcome starts in the same scene load; join it as soon as it exists (server only).
            if (_subscribed && _outcome == null && GameOutcome.Current != null)
            {
                _outcome = GameOutcome.Current;
                _outcome.OnOutcomeChanged += HandleOutcomeChanged;
            }
            if (_debugFrame < 0 || Time.frameCount < _debugFrame) return;
            // Wait for the host's own player.
            PlayerLife host = null;
            var players = PlayerLife.All;
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i] != null && players[i].IsOwner) host = players[i];
            }
            if (host == null) return;
            _debugFrame = -1;
            float spacing = GameConfig.Instance.PickupDebugSpacing;
            for (int i = 0; i < DebugDrop.Count; i++)
            {
                ServerSpawn(DebugDrop[i], (Vector2)host.transform.position + new Vector2(spacing * (i + 1), 0f));
            }
        }

        // Every machine: the text that floats up from the player who took a pickup.
        private void OnGUI()
        {
            if (Popups.Count == 0) return;
            var config = GameConfig.Instance;
            var cam = Camera.main;
            if (config == null || cam == null) return;
            bool repaint = Event.current.type == EventType.Repaint;
            for (int i = Popups.Count - 1; i >= 0; i--)
            {
                var popup = Popups[i];
                float t = (Time.time - popup.Born) / config.PickupPopupSeconds;
                if (t >= 1f) { if (repaint) Popups.RemoveAt(i); continue; }
                if (!repaint) continue;

                Vector2 anchor = popup.StartPosition;
                bool found = false;
                var players = PlayerLife.All;
                for (int p = 0; p < players.Count && !found; p++)
                {
                    if (players[p] == null || players[p].OwnerClientId != popup.Taker) continue;
                    anchor = players[p].transform.position;
                    anchor.y += config.PickupPopupStartY;
                    found = true;
                }
                anchor.y += config.PickupPopupRise * t;
                Vector3 screen = cam.WorldToScreenPoint(anchor);
                if (screen.z < 0f) continue;

                var color = config.PickupColors != null && (int)popup.Kind < config.PickupColors.Length ? config.PickupColors[(int)popup.Kind] : Color.white;
                color.a = Mathf.Clamp01((1f - t) * 3f); // solid for the first two thirds, then fades
                float width = 400f * UiSkin.Scale, height = config.PickupPopupFontSize * 1.6f * UiSkin.Scale;
                UiSkin.Label(new Rect(screen.x - width * 0.5f, Screen.height - screen.y - height * 0.5f, width, height),
                    PopupText(config, popup.Kind), config.PickupPopupFontSize, TextAnchor.MiddleCenter, color, FontStyle.Bold);
            }
        }

        private static string PopupText(GameConfig config, PickupKind kind)
        {
            var formats = config.PickupPopupFormats;
            string format = formats != null && (int)kind < formats.Length ? formats[(int)kind] : "{0}";
            object amount = kind == PickupKind.Medkit ? config.PickupMedkitHeal
                : kind == PickupKind.PowerBox ? (object)config.PowerBoxSeconds
                : Mathf.RoundToInt(config.PickupRepairFraction * 100f);
            try { return string.Format(format, amount); }
            catch (System.FormatException) { return format; }
        }
    }
}
