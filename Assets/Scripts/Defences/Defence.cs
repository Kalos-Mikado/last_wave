using System.Collections.Generic;
using LastWave.Config;
using LastWave.Enemies;
using LastWave.Flow;
using LastWave.Network;
using LastWave.Player;
using LastWave.UI;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Defences
{
    /// <summary>
    /// Story 049 (Brief MVP feature 49): one slot defence, a server-spawned NetworkObject built like <see cref="Acid"/> (one prefab
    /// for all four <see cref="DefenceKind"/>s; the kind and slot are NetworkVariables, so every machine builds the same look and a late
    /// joiner sees what stands). The server decides everything:
    /// <list type="bullet">
    /// <item>Turret: shoots the nearest enemy in range with the players' <see cref="Bullet"/> (damage, rate, range from config); the gun turns on every machine through <see cref="AimRpc"/>.</item>
    /// <item>Barricade: solid for enemies (<see cref="Enemy"/> keeps its hitbox out of every box in <see cref="Blocking"/> and attacks it).</item>
    /// <item>Mine: when an enemy's centre comes within <see cref="GameConfig.MineTriggerRadius"/> it blasts (<see cref="Enemy.ServerAreaDamage"/>), plays the explosion and is removed, freeing the slot.</item>
    /// <item>Heal station: heals standing players within <see cref="GameConfig.HealStationRange"/> at <see cref="GameConfig.HealStationPerSecond"/>; the effect loops while someone is in range. Indestructible.</item>
    /// </list>
    /// Turrets and barricades have health (<see cref="GameConfig.DefenceHealth"/>), are hit by enemies, repaired by holding E
    /// (<see cref="PlayerRepair"/>) and drawn with a bar once damaged. Hitboxes are triggers: players and bullets pass through, enemies
    /// are stopped by code. A defence keeps its slot index; on a map change it moves to that slot's position on the new map.
    /// </summary>
    public sealed class Defence : NetworkBehaviour
    {
        // Set by LastWaveSetup. Any missing picture falls back to a coloured square.
        [SerializeField] private Material _material;
        [SerializeField] private Texture2D _turretBaseTexture;
        [SerializeField] private Texture2D _turretGunTexture;
        [SerializeField] private Texture2D _barricadeTexture;
        [SerializeField] private Texture2D _mineTexture;
        [SerializeField] private Texture2D _healStationTexture;
        [SerializeField] private Texture2D _explosionTexture;
        [SerializeField] private Texture2D _healFxTexture;
        [SerializeField] private Bullet _bulletPrefab;

        private static readonly List<Defence> AllList = new List<Defence>();
        private static readonly List<Defence> BlockingList = new List<Defence>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            AllList.Clear(); // domain reload is off in the editor
            BlockingList.Clear();
        }

        /// <summary>Every spawned defence on this machine. Do not modify.</summary>
        public static IReadOnlyList<Defence> All => AllList;

        /// <summary>Spawned turrets and barricades on this machine: what enemies stop at and attack. Do not modify.</summary>
        public static IReadOnlyList<Defence> Blocking => BlockingList;

        /// <summary>The defence standing in a slot, or null.</summary>
        /// <param name="slot">Slot index.</param>
        public static Defence AtSlot(int slot)
        {
            for (int i = 0; i < AllList.Count; i++)
            {
                var defence = AllList[i];
                if (defence != null && defence.Slot == slot) return defence;
            }
            return null;
        }

        /// <summary>Server only: despawns every defence (Restart frees all slots).</summary>
        public static void ServerDespawnAll()
        {
            var copy = new List<Defence>(AllList);
            foreach (var defence in copy)
            {
                if (defence != null && defence.IsSpawned) defence.NetworkObject.Despawn();
            }
            AllList.Clear();
            BlockingList.Clear();
        }

        private readonly NetworkVariable<byte> _kind = new NetworkVariable<byte>(
            byte.MaxValue, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _slot = new NetworkVariable<int>(
            -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _health = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _maxHealth = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<bool> _healing = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private BoxCollider2D _box;
        private SpriteRenderer _body;
        private SpriteRenderer _gun;
        private SpriteRenderer _fx;
        private bool _built;
        private float _gunAngle;
        private float _gunTarget;
        private float _nextShot;
        private float _repairBank;
        private bool _exploded;
        private bool _warnedNoBullet;
        private readonly Dictionary<PlayerHealth, float> _healBank = new Dictionary<PlayerHealth, float>(); // server

        /// <summary>The kind; <see cref="DefenceKind.Turret"/> until the server has set it (see <see cref="IsReady"/>).</summary>
        public DefenceKind Kind => _kind.Value < DefenceRules.KindCount ? (DefenceKind)_kind.Value : DefenceKind.Turret;

        /// <summary>True once the server's kind has reached this machine.</summary>
        public bool IsReady => _kind.Value < DefenceRules.KindCount;

        /// <summary>The slot index it stands in; -1 until the server has set it.</summary>
        public int Slot => _slot.Value;

        /// <summary>Health on every machine (0 for an indestructible kind).</summary>
        public int Health => _health.Value;

        /// <summary>Full health (0 = cannot be hurt).</summary>
        public int MaxHealth => _maxHealth.Value;

        /// <summary>True while it can be hurt and is below full health: repairing does something.</summary>
        public bool NeedsRepair => _maxHealth.Value > 0 && _health.Value < _maxHealth.Value;

        /// <summary>Its hitbox (a trigger), or null before it is built.</summary>
        public Collider2D Collider => _box;

        /// <summary>Distance from a world point to the nearest point of its hitbox (0 inside).</summary>
        /// <param name="point">World point.</param>
        public float DistanceTo(Vector2 point) => _box == null ? ((Vector2)transform.position - point).magnitude : (_box.ClosestPoint(point) - point).magnitude;

        /// <summary>Cash it cost (config price of its kind).</summary>
        public int Price => At(GameConfig.Instance.DefencePrices, (int)Kind);

        private static int At(int[] values, int index) => values != null && index >= 0 && index < values.Length ? values[index] : 0;

        /// <inheritdoc />
        public override void OnNetworkSpawn()
        {
            _box = GetComponent<BoxCollider2D>();
            if (!AllList.Contains(this)) AllList.Add(this);
            _kind.OnValueChanged += HandleKindOrSlot;
            _slot.OnValueChanged += HandleSlotChanged;
            MatchSetup.Changed += Reposition;
            if (IsReady) Build();
        }

        /// <inheritdoc />
        public override void OnNetworkDespawn()
        {
            _kind.OnValueChanged -= HandleKindOrSlot;
            _slot.OnValueChanged -= HandleSlotChanged;
            _healing.OnValueChanged -= HandleHealing;
            MatchSetup.Changed -= Reposition;
            AllList.Remove(this);
            BlockingList.Remove(this);
        }

        private void HandleKindOrSlot(byte previous, byte current) => Build();

        private void HandleSlotChanged(int previous, int current) => Reposition();

        /// <summary>Server only, right after spawning: sets what it is and where. Ignored on a client.</summary>
        /// <param name="kind">The kind.</param>
        /// <param name="slot">The slot index.</param>
        public void ServerInit(DefenceKind kind, int slot)
        {
            if (!IsServer) return;
            var config = GameConfig.Instance;
            int health = At(config.DefenceHealth, (int)kind);
            _slot.Value = slot;
            _maxHealth.Value = health;
            _health.Value = health;
            _kind.Value = (byte)kind;
            _nextShot = Time.time;
            Build(); // the host may not get its own change callback in the same call; this is idempotent
        }

        // Every machine: builds the pictures and the hitbox for the kind (once), joins the blocking list, and goes to its slot.
        private void Build()
        {
            if (!IsReady) return;
            Reposition();
            if (_built) return;
            _built = true;
            var config = GameConfig.Instance;
            int k = (int)Kind;
            Vector2 colliderSize = k < config.DefenceColliderSizes.Length ? config.DefenceColliderSizes[k] : Vector2.one;
            Vector2 pivot = k < config.DefencePivots.Length ? config.DefencePivots[k] : new Vector2(0.5f, 0f);
            float imageSize = k == 0 ? config.DefenceImageSizes.x : k == 1 ? config.DefenceImageSizes.y : k == 2 ? config.DefenceImageSizes.z : config.DefenceImageSizes.w;
            _box.isTrigger = true;
            _box.size = colliderSize;
            _box.offset = new Vector2(0f, colliderSize.y * 0.5f);

            var texture = Kind == DefenceKind.Turret ? _turretBaseTexture : Kind == DefenceKind.Barricade ? _barricadeTexture
                : Kind == DefenceKind.Mine ? _mineTexture : _healStationTexture;
            _body = MakeRenderer("Body", config.DefenceSortingOrder);
            if (texture != null)
            {
                _body.sprite = SpriteSheet.GetGrid(texture, 1, 1, texture.width / Mathf.Max(0.01f, imageSize), pivot).Frame(0, 0);
            }
            else
            {
                // No picture imported: a coloured square on the hitbox.
                _body.sprite = PlayerMovement.SquareSprite;
                _body.color = Kind == DefenceKind.Turret ? new Color(0.9f, 0.7f, 0.2f) : Kind == DefenceKind.Barricade ? new Color(0.6f, 0.45f, 0.3f)
                    : Kind == DefenceKind.Mine ? new Color(0.8f, 0.25f, 0.25f) : new Color(0.3f, 0.85f, 0.4f);
                _body.transform.localScale = new Vector3(colliderSize.x, colliderSize.y, 1f);
                _body.transform.localPosition = new Vector3(0f, colliderSize.y * 0.5f, 0f);
            }

            if (Kind == DefenceKind.Turret && _turretGunTexture != null)
            {
                _gun = MakeRenderer("Gun", config.DefenceSortingOrder + 1);
                _gun.sprite = SpriteSheet.GetGrid(_turretGunTexture, 1, 1, _turretGunTexture.width / Mathf.Max(0.01f, config.DefenceGunImageSize), new Vector2(0.5f, 0.5f)).Frame(0, 0);
                _gun.transform.localPosition = config.DefenceGunOffset;
            }
            if (Kind == DefenceKind.HealStation && _healFxTexture != null)
            {
                _fx = MakeRenderer("HealFx", config.DefenceSortingOrder + 1);
                _fx.transform.localPosition = new Vector3(0f, colliderSize.y * 0.5f, 0f);
                _fx.gameObject.AddComponent<DefenceSheetFx>().Init(_fx, DefenceSheetFx.MakeSheet(_healFxTexture, config.HealFxSize), config.HealFxFrames, config.HealFxFps, true);
                _fx.gameObject.SetActive(_healing.Value);
                _healing.OnValueChanged += HandleHealing;
            }
            if (DefenceRules.IsBlocking(Kind) && !BlockingList.Contains(this)) BlockingList.Add(this);
        }

        private void HandleHealing(bool previous, bool current)
        {
            if (_fx != null) _fx.gameObject.SetActive(current);
        }

        private SpriteRenderer MakeRenderer(string childName, int order)
        {
            var child = new GameObject(childName);
            child.transform.SetParent(transform, false);
            var renderer = child.AddComponent<SpriteRenderer>();
            if (_material != null) renderer.sharedMaterial = _material;
            renderer.sortingOrder = order;
            return renderer;
        }

        // Every machine: stands at its slot's position on the map the run is on now (a map change moves it by index).
        private void Reposition()
        {
            if (_slot.Value < 0) return;
            var config = GameConfig.Instance;
            if (config == null) return;
            transform.position = DefenceRules.SlotPosition(config, _slot.Value);
            Physics2D.SyncTransforms(); // auto sync is off: enemy contact tests this frame must see the moved hitbox
        }

        /// <summary>Server to everyone: the turret fires at this angle; the gun turns to it.</summary>
        /// <param name="degrees">World angle of the shot (0 = right).</param>
        [Rpc(SendTo.ClientsAndHost)]
        public void AimRpc(float degrees)
        {
            _gunTarget = degrees;
        }

        /// <summary>Server to everyone: play a blast at a position (a mine going off, a defence destroyed), just before it despawns.</summary>
        /// <param name="position">World position.</param>
        /// <param name="scale">Share of the normal explosion size.</param>
        [Rpc(SendTo.ClientsAndHost)]
        public void BlastFxRpc(Vector2 position, float scale)
        {
            var config = GameConfig.Instance;
            DefenceSheetFx.PlayOnce(_explosionTexture, position, config.ExplosionFxSize * scale, config.ExplosionFxFrames,
                config.ExplosionFxFps, _material, config.DefenceSortingOrder + 2, "DefenceBlast");
        }

        private void Update()
        {
            if (!IsSpawned || !IsReady) return;
            if (_gun != null)
            {
                _gunAngle = Mathf.MoveTowardsAngle(_gunAngle, _gunTarget, GameConfig.Instance.DefenceGunTurnSpeed * Time.deltaTime);
                _gun.transform.localRotation = Quaternion.Euler(0f, 0f, _gunAngle);
                _gun.flipY = Mathf.Cos(_gunAngle * Mathf.Deg2Rad) < 0f; // facing left: mirrored, never upside down
            }
            if (!IsServer || GameOutcome.IsOver) return;
            switch (Kind)
            {
                case DefenceKind.Turret: TickTurret(); break;
                case DefenceKind.Mine: TickMine(); break;
                case DefenceKind.HealStation: TickHeal(); break;
            }
        }

        // ---- Server behaviour ----

        private Vector2 GunPoint => (Vector2)transform.position + GameConfig.Instance.DefenceGunOffset;

        private void TickTurret()
        {
            var config = GameConfig.Instance;
            if (Time.time < _nextShot) return;
            Vector2 from = GunPoint;
            float bestSqr = config.SlotTurretRange * config.SlotTurretRange;
            Enemy target = null;
            var enemies = Enemy.All;
            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || !enemy.IsSpawned || enemy.Died || enemy.Health <= 0) continue;
                float sqr = (enemy.AimPoint - from).sqrMagnitude;
                if (sqr > bestSqr) continue;
                bestSqr = sqr;
                target = enemy;
            }
            if (target == null) return;
            if (_bulletPrefab == null)
            {
                if (!_warnedNoBullet) Debug.LogWarning("Defence: no bullet prefab assigned (re-run Last Wave > Build Scenes and Prefabs); the turret cannot fire.");
                _warnedNoBullet = true;
                return;
            }

            _nextShot = Time.time + 1f / Mathf.Max(0.01f, config.SlotTurretShotsPerSecond);
            Vector2 direction = (target.AimPoint - from).normalized;
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            var bullet = NetworkObject.InstantiateAndSpawn(_bulletPrefab.gameObject, NetworkManager, destroyWithScene: true,
                position: from + direction * config.DefenceMuzzleDistance, rotation: Quaternion.Euler(0f, 0f, angle)).GetComponent<Bullet>();
            bullet.Launch(direction, NetworkManager.ServerClientId, config.SlotTurretDamage);
            AimRpc(angle);
        }

        private void TickMine()
        {
            if (_exploded) return;
            var config = GameConfig.Instance;
            Vector2 centre = _box != null ? (Vector2)_box.bounds.center : (Vector2)transform.position;
            float sqr = config.MineTriggerRadius * config.MineTriggerRadius;
            var enemies = Enemy.All;
            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || !enemy.IsSpawned || enemy.Died || enemy.Health <= 0) continue;
                if ((enemy.AimPoint - centre).sqrMagnitude > sqr) continue;
                _exploded = true; // once
                Enemy.ServerAreaDamage(centre, config.MineBlastRadius, config.MineBlastDamage, config.MineEdgeDamageFraction);
                BlastFxRpc(centre, config.MineBlastRadius * 2f / Mathf.Max(0.1f, config.ExplosionFxSize));
                NetworkObject.Despawn();
                return;
            }
        }

        private void TickHeal()
        {
            var config = GameConfig.Instance;
            Vector2 centre = _box != null ? (Vector2)_box.bounds.center : (Vector2)transform.position;
            float sqr = config.HealStationRange * config.HealStationRange;
            bool anyone = false;
            var players = PlayerLife.All;
            for (int i = 0; i < players.Count; i++)
            {
                var life = players[i];
                if (life == null || !life.IsStanding || life.Health == null) continue;
                if (((Vector2)life.transform.position - centre).sqrMagnitude > sqr) continue;
                anyone = true;
                var health = life.Health;
                if (health.Health >= health.MaxHealth)
                {
                    _healBank.Remove(health);
                    continue;
                }
                _healBank.TryGetValue(health, out float bank);
                bank += config.HealStationPerSecond * Time.deltaTime;
                int whole = Mathf.FloorToInt(bank);
                if (whole > 0)
                {
                    health.ServerSetHealth(health.Health + whole);
                    bank -= whole;
                }
                _healBank[health] = bank;
            }
            if (_healing.Value != anyone) _healing.Value = anyone;
        }

        /// <summary>Server only: removes health; at 0 the defence is destroyed (blast effect, despawn, slot free). Ignored for an indestructible kind.</summary>
        /// <param name="amount">Points of damage, positive.</param>
        public void ServerTakeDamage(int amount)
        {
            if (!IsServer || !IsSpawned || amount <= 0 || _maxHealth.Value <= 0 || _health.Value <= 0) return;
            _health.Value = Mathf.Max(0, _health.Value - amount);
            if (_health.Value > 0) return;
            var config = GameConfig.Instance;
            BlastFxRpc((Vector2)transform.position + Vector2.up * 0.4f, config.DefenceDestroyFxScale);
            NetworkObject.Despawn();
        }

        /// <summary>Server only: repairs for a frame (a player holding E in range).</summary>
        /// <param name="perSecond">The repairer's wall repair rate; scaled by <see cref="GameConfig.DefenceRepairFactor"/>.</param>
        /// <param name="deltaTime">Seconds this frame.</param>
        public void ServerRepair(float perSecond, float deltaTime)
        {
            if (!IsServer || !IsSpawned || !NeedsRepair) return;
            _repairBank += perSecond * GameConfig.Instance.DefenceRepairFactor * deltaTime;
            int whole = Mathf.FloorToInt(_repairBank);
            if (whole <= 0) return;
            _repairBank -= whole;
            _health.Value = Mathf.Min(_maxHealth.Value, _health.Value + whole);
        }

        // ---- Health bar (damaged turrets and barricades), every machine ----

        private void OnGUI()
        {
            if (!IsSpawned || !IsReady || !NeedsRepair || Event.current.type != EventType.Repaint) return;
            var cam = Camera.main;
            var config = GameConfig.Instance;
            if (cam == null || config == null) return;
            Vector3 screen = cam.WorldToScreenPoint(transform.position + Vector3.up * config.DefenceBarOffsetY);
            if (screen.z < 0f) return;
            float scale = UiSkin.Scale;
            Vector2 size = config.DefenceBarSize * scale;
            var back = new Rect(screen.x - size.x * 0.5f, Screen.height - screen.y - size.y * 0.5f, size.x, size.y);
            UiSkin.Bar(back, config.HudPlayerBarTexture, config.HudPlayerBarBorder, config.HudPlayerBarFillInset,
                Mathf.Clamp01((float)_health.Value / _maxHealth.Value), config.HealthBarFillColor, config.HealthBarBackColor);
        }
    }
}
