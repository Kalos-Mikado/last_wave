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
    /// <summary>Story 043: what a dropped pickup does. The order is the order of every per-kind array in <see cref="GameConfig"/>.</summary>
    public enum PickupKind : byte
    {
        /// <summary>Heals the player who takes it.</summary>
        Medkit = 0,
        /// <summary>Gives the player who takes it a temporary damage and fire rate boost.</summary>
        PowerBox = 1,
        /// <summary>Repairs the wall a little at once.</summary>
        RepairPart = 2,
    }

    /// <summary>Story 043: plain drop arithmetic with no scene or network dependency, so it can be unit tested later.</summary>
    public static class PickupRules
    {
        /// <summary>Number of <see cref="PickupKind"/>s.</summary>
        public const int KindCount = 3;

        /// <summary>
        /// Which pickup a kill drops, from one random roll. The row of <paramref name="kind"/> in <paramref name="chances"/> gives three
        /// weights that add up to the chance of any drop (capped at 1; above 1 they are scaled down so the type stays in proportion).
        /// </summary>
        /// <param name="chances">The config table (<see cref="GameConfig.DropChances"/>).</param>
        /// <param name="kind">Enemy kind that died.</param>
        /// <param name="roll">A random number from 0 up to (not including) 1.</param>
        /// <returns>The pickup kind, or -1 for no drop (also when the kind has no row).</returns>
        public static int Roll(DropChanceDefinition[] chances, EnemyKind kind, float roll)
        {
            if (chances == null) return -1;
            for (int i = 0; i < chances.Length; i++)
            {
                var row = chances[i];
                if (row == null || row.Kind != kind) continue;
                float medkit = Mathf.Max(0f, row.Medkit), power = Mathf.Max(0f, row.Power), repair = Mathf.Max(0f, row.Repair);
                float total = medkit + power + repair;
                if (total <= 0f) return -1;
                float scale = total > 1f ? 1f / total : 1f;
                float point = roll;
                if (point < medkit * scale) return (int)PickupKind.Medkit;
                point -= medkit * scale;
                if (point < power * scale) return (int)PickupKind.PowerBox;
                point -= power * scale;
                if (point < repair * scale) return (int)PickupKind.RepairPart;
                return -1;
            }
            return -1;
        }

        /// <summary>True while a pickup is blinking: it has <paramref name="blinkSeconds"/> or less left.</summary>
        public static bool IsBlinking(float remainingSeconds, float blinkSeconds) => blinkSeconds > 0f && remainingSeconds <= blinkSeconds;
    }

    /// <summary>
    /// Story 043 (Brief MVP feature 43): one drop on the ground, a server-spawned NetworkObject built like <see cref="Acid"/>
    /// (one prefab for all three <see cref="PickupKind"/>s; the kind is a NetworkVariable so every machine and a late joiner draw
    /// the same). The server decides everything: the first STANDING player whose body comes within <see cref="GameConfig.PickupRadius"/>
    /// gets it (the effect is applied, every machine plays a popup at that player through <see cref="TakenRpc"/>, then it despawns);
    /// downed and dead players cannot. After <see cref="GameConfig.PickupLifetimeSeconds"/> it vanishes, blinking during the last
    /// <see cref="GameConfig.PickupBlinkSeconds"/> (the server flips a synced flag, so everyone blinks together).
    /// Pictures are <c>Assets/Art/Items/pickup-*.png</c> (set by LastWaveSetup); a missing one falls back to a tinted square with an
    /// existing upgrade icon on it.
    /// </summary>
    public sealed class Pickup : NetworkBehaviour
    {
        // Set by LastWaveSetup; a missing picture is null and the fallback look is built.
        [SerializeField] private Material _material;
        [SerializeField] private Texture2D _medkitTexture;
        [SerializeField] private Texture2D _powerTexture;
        [SerializeField] private Texture2D _repairTexture;

        // Existing upgrade icon used on the stand-in square, per PickupKind (heart-like max health, fire rate, repair speed).
        private static readonly UpgradeKind[] FallbackIcons = { UpgradeKind.MaxHealth, UpgradeKind.FireRate, UpgradeKind.RepairSpeed };

        private static readonly List<Pickup> AllList = new List<Pickup>();
        private static BaseHealth _wall;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            AllList.Clear(); // domain reload is off in the editor
            _wall = null;
        }

        /// <summary>Every spawned pickup on this machine. Do not modify.</summary>
        public static IReadOnlyList<Pickup> All => AllList;

        /// <summary>Server only: despawns every pickup (Restart, game end, map change).</summary>
        public static void ServerDespawnAll()
        {
            var copy = new List<Pickup>(AllList);
            foreach (var pickup in copy)
            {
                if (pickup != null && pickup.IsSpawned) pickup.NetworkObject.Despawn();
            }
            AllList.Clear();
        }

        private readonly NetworkVariable<byte> _kind = new NetworkVariable<byte>(
            byte.MaxValue, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<bool> _blinking = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private SpriteRenderer _back;   // fallback tinted square (null when a real picture is used)
        private SpriteRenderer _body;   // the picture or the icon on the square
        private Transform _visual;      // child that bobs
        private bool _built;
        private float _expireAt;        // server
        private float _bobPhase;

        /// <summary>The kind; <see cref="PickupKind.Medkit"/> until the server has set it (see <see cref="IsReady"/>).</summary>
        public PickupKind Kind => _kind.Value < PickupRules.KindCount ? (PickupKind)_kind.Value : PickupKind.Medkit;

        /// <summary>True once the server's kind has reached this machine.</summary>
        public bool IsReady => _kind.Value < PickupRules.KindCount;

        /// <inheritdoc />
        public override void OnNetworkSpawn()
        {
            if (!AllList.Contains(this)) AllList.Add(this);
            _kind.OnValueChanged += HandleKindChanged;
            _bobPhase = Random.value * Mathf.PI * 2f;
            if (IsReady) Build();
        }

        /// <inheritdoc />
        public override void OnNetworkDespawn()
        {
            _kind.OnValueChanged -= HandleKindChanged;
            AllList.Remove(this);
        }

        private void HandleKindChanged(byte previous, byte current) => Build();

        /// <summary>Server only, right after spawning: sets what it is and starts its lifetime. Ignored on a client.</summary>
        /// <param name="kind">The kind.</param>
        public void ServerInit(PickupKind kind)
        {
            if (!IsServer) return;
            _expireAt = Time.time + GameConfig.Instance.PickupLifetimeSeconds;
            _kind.Value = (byte)kind;
            Build(); // the host may not get its own change callback in the same call; this is idempotent
        }

        // Every machine: builds the look for the kind, once.
        private void Build()
        {
            if (!IsReady || _built) return;
            _built = true;
            var config = GameConfig.Instance;
            int k = (int)Kind;
            float size = k == 0 ? config.PickupSizes.x : k == 1 ? config.PickupSizes.y : config.PickupSizes.z;
            size = Mathf.Max(0.05f, size);
            var tint = config.PickupColors != null && k < config.PickupColors.Length ? config.PickupColors[k] : Color.white;
            var texture = k == 0 ? _medkitTexture : k == 1 ? _powerTexture : _repairTexture;

            var visual = new GameObject("Visual");
            visual.transform.SetParent(transform, false);
            _visual = visual.transform;

            if (texture != null)
            {
                _body = MakeRenderer("Body", config.PickupSortingOrder);
                _body.sprite = SpriteSheet.GetGrid(texture, 1, 1, texture.width / size, new Vector2(0.5f, 0.5f)).Frame(0, 0);
                return;
            }

            // No picture imported yet: a tinted square with an existing upgrade icon on it, so the three kinds still tell apart.
            _back = MakeRenderer("Back", config.PickupSortingOrder);
            _back.sprite = PlayerMovement.SquareSprite;
            _back.color = tint;
            _back.transform.localScale = new Vector3(size, size, 1f);
            if (config.UpgradeIconsTexture == null) return;
            var icon = UiSkin.UpgradeIcon(FallbackIcons[k]);
            if (icon == null) return;
            _body = MakeRenderer("Icon", config.PickupSortingOrder + 1);
            float fit = size * 0.7f / Mathf.Max(icon.width, icon.height);
            _body.sprite = Sprite.Create(icon, new Rect(0, 0, icon.width, icon.height), new Vector2(0.5f, 0.5f), 1f / fit);
        }

        private SpriteRenderer MakeRenderer(string childName, int order)
        {
            var child = new GameObject(childName);
            child.transform.SetParent(_visual, false);
            var renderer = child.AddComponent<SpriteRenderer>();
            if (_material != null) renderer.sharedMaterial = _material;
            renderer.sortingOrder = order;
            return renderer;
        }

        private void OnDestroy()
        {
            if (_body != null && _back != null && _body.sprite != null) Destroy(_body.sprite); // the icon sprite built in Build
        }

        private void Update()
        {
            if (!IsSpawned || !IsReady) return;
            var config = GameConfig.Instance;

            // Every machine: bob and blink (the blink flag comes from the server).
            if (_visual != null)
            {
                float bob = config.PickupBobHeight * Mathf.Sin(_bobPhase + Time.time * config.PickupBobHz * Mathf.PI * 2f);
                _visual.localPosition = new Vector3(0f, bob, 0f);
            }
            float alpha = 1f;
            if (_blinking.Value)
            {
                float wave = 0.5f + 0.5f * Mathf.Sin(Time.time * config.PickupBlinkHz * Mathf.PI * 2f);
                alpha = Mathf.Lerp(config.PickupBlinkMinAlpha, 1f, wave);
            }
            SetAlpha(_back, alpha, true);
            SetAlpha(_body, alpha, _back == null);

            if (!IsServer) return;
            if (GameOutcome.IsOver) { NetworkObject.Despawn(); return; }
            float remaining = _expireAt - Time.time;
            if (remaining <= 0f) { NetworkObject.Despawn(); return; }
            bool blink = PickupRules.IsBlinking(remaining, config.PickupBlinkSeconds);
            if (_blinking.Value != blink) _blinking.Value = blink;
            ServerCheckTouch(config);
        }

        // A tinted square keeps its colour's own alpha channel (1); a picture is white.
        private static void SetAlpha(SpriteRenderer renderer, float alpha, bool keepTint)
        {
            if (renderer == null) return;
            var color = keepTint ? renderer.color : Color.white;
            color.a = alpha;
            renderer.color = color;
        }

        // ---- Server ----

        private void ServerCheckTouch(GameConfig config)
        {
            Vector2 here = transform.position;
            float sqr = config.PickupRadius * config.PickupRadius;
            var players = PlayerLife.All;
            for (int i = 0; i < players.Count; i++)
            {
                var life = players[i];
                if (life == null || !life.IsStanding || life.Health == null) continue;
                Vector2 near = life.BodyCollider != null ? life.BodyCollider.ClosestPoint(here) : (Vector2)life.transform.position;
                if ((near - here).sqrMagnitude > sqr) continue;
                if (!ServerTryApply(life, config)) continue; // it would do nothing for this player: stays for someone who needs it
                TakenRpc(life.OwnerClientId);
                NetworkObject.Despawn();
                return;
            }
        }

        // Applies the effect to the player who touched it. False when it was not taken (see GameConfig.PickupSkipWhenUseless).
        private bool ServerTryApply(PlayerLife life, GameConfig config)
        {
            switch (Kind)
            {
                case PickupKind.Medkit:
                {
                    var health = life.Health;
                    if (config.PickupSkipWhenUseless && health.Health >= health.MaxHealth) return false;
                    health.ServerSetHealth(health.Health + config.PickupMedkitHeal); // clamped to the player's max health
                    return true;
                }
                case PickupKind.PowerBox:
                {
                    var upgrades = life.GetComponent<PlayerUpgrades>();
                    if (upgrades == null) return false;
                    upgrades.ServerGivePowerBuff(config.PowerBoxSeconds);
                    return true;
                }
                default:
                {
                    if (_wall == null) _wall = FindFirstObjectByType<BaseHealth>();
                    if (_wall == null || _wall.IsDestroyed || GameOutcome.IsOver) return false;
                    if (config.PickupSkipWhenUseless && !_wall.NeedsRepair) return false;
                    _wall.ServerHeal(config.PickupRepairFraction);
                    return true;
                }
            }
        }

        /// <summary>Server to everyone (host included), just before the despawn: this client's player took it. Shows the popup over that player.</summary>
        /// <param name="takerClientId">Owner of the player who took it.</param>
        [Rpc(SendTo.ClientsAndHost)]
        public void TakenRpc(ulong takerClientId)
        {
            PickupDrops.ShowPopup(Kind, takerClientId, transform.position);
        }
    }
}
