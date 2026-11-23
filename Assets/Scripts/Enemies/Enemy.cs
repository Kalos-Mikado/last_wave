using System;
using System.Collections.Generic;
using LastWave.Base;
using LastWave.Config;
using LastWave.Defences;
using LastWave.Player;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Enemies
{
    /// <summary>
    /// A wave enemy. Spawn, movement, health and death all happen on the server; a server-authority
    /// NetworkTransform shows the same walk on every machine. The enemy walks towards a target point
    /// (the base) and stays there, hitting the base on a timer (story 004).
    /// Health is a server-only value for normal enemies (clients just see them vanish on death). A mini-boss or
    /// boss (<see cref="EnemyKind"/>) is the same enemy with other numbers, a larger body, and a health pair the
    /// server writes to NetworkVariables so every machine can draw its bar (story 006).
    /// </summary>
    /// <example>
    /// <code>
    /// // Server only, done by WaveManager:
    /// var enemy = NetworkObject.InstantiateAndSpawn(prefab, NetworkManager, position: p).GetComponent&lt;Enemy&gt;();
    /// enemy.Launch(basePoint, speed: 1.5f, health: 20);
    /// // Server only, done by Bullet:
    /// enemy.TakeDamage(10);
    /// </code>
    /// </example>
    [RequireComponent(typeof(Rigidbody2D))]
    public sealed class Enemy : NetworkBehaviour
    {
        private Transform _target;
        private float _speed;
        private int _health; // server only
        private float _stopDistance;
        private Rigidbody2D _body;
        private BaseHealth _base;
        private Collider2D _baseCollider; // server: the base's polygon hitbox, found once in Launch (story 015)
        private bool _wasAtBase;
        private float _nextHitTime;
        private Collider2D _collider;
        private PlayerLife _chased;  // server: the player being chased, or null when walking to the base (story 010)
        private Collider2D _chasedCollider; // server: cached BodyCollider of _chased
        private bool _canChase;     // server: false for a boss kind unless the config allows it
        private readonly Dictionary<PlayerLife, float> _playerNextHit = new Dictionary<PlayerLife, float>(); // server

        // Story 034 (server). Spawned enemies on the server, for the enemy-enemy separation. A latch: once this enemy has
        // reached the base it never looks at players again. _queueGap and _queueVelocity are a snapshot every enemy takes in
        // LateUpdate (gap to the base hitbox and velocity), so the queue order compares values from the same moment.
        private static readonly List<Enemy> ServerEnemies = new List<Enemy>();
        private bool _attackedBase;
        private float _queueGap = float.MaxValue; // newly spawned: behind everyone until its first snapshot
        private Vector2 _queueVelocity;

        // Story 031 (server). The special kind's numbers (cached in Launch; null for other kinds), set by the editor setup
        // (the acid prefab a Spitter spits), and the timers of the Charger stun, the Spitter's next glob and the Bomber's one blast.
        [SerializeField] private Acid _acidPrefab;
        private SpecialEnemyDefinition _special;
        private float _stunUntil;
        private float _nextSpit;
        private bool _exploded;
        private bool _suicide;           // server: a Bomber that set itself off (no kill reward, story 042)
        private bool _spitHasTarget;     // Spitter: a target was found in the last physics step
        private Vector2 _spitPoint;      // Spitter: where it aims (the player's centre, or the base's nearest point)
        private float _spitDistance;     // Spitter: distance from here to _spitPoint
        private static readonly List<Enemy> ExplosionBuffer = new List<Enemy>(); // enemies in reach of a blast (the list changes while they die)
        private static readonly List<Enemy> AreaBuffer = new List<Enemy>();      // story 049: the same for a mine's blast (separate: a Bomber killed by it uses ExplosionBuffer)
        private readonly Dictionary<Defence, float> _defenceNextHit = new Dictionary<Defence, float>(); // story 049, server: next hit time per touched defence

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ServerEnemies.Clear(); // domain reload is off in the editor
            SpawnedList.Clear();
            ExplosionBuffer.Clear();
            AreaBuffer.Clear();
            PendingBlasts.Clear();
            _blasting = false;
            ServerEnemyKilled = null;
        }

        // A blast that kills another Bomber does not set it off inside its own loop: that Bomber waits here (dead, still spawned)
        // and explodes after the current blast has finished, so the shared ExplosionBuffer is never refilled in the middle of a loop.
        private static readonly List<Enemy> PendingBlasts = new List<Enemy>();
        private static bool _blasting;

        // Story 006. Kind and size are written once by the server so every machine draws a boss the same way
        // (the prefab's NetworkTransform does not sync scale). The shown health pair is written ONLY for boss
        // kinds, so the many normal enemies cost no extra traffic; clients read it for the boss bar.
        private readonly NetworkVariable<byte> _kind = new NetworkVariable<byte>(
            (byte)EnemyKind.Normal, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<float> _size = new NetworkVariable<float>(
            1f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _shownHealth = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _shownMaxHealth = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private static readonly List<Enemy> BossList = new List<Enemy>();
        private Vector3 _baseScale;
        private int _playerDamage; // server
        private int _baseDamage;   // server

        // Story 014. True on every machine while a hit on a player or the base is "just happening" (written by the
        // server for EnemyAttackSeconds after each hit; drives the attack animation). Written only on change.
        private readonly NetworkVariable<bool> _attacking = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private float _attackUntil; // server

        // Story 034: while a player holds this enemy up (or a chasing enemy stands touching its player), the server turns it
        // to face that player: +1 right, -1 left, 0 = face the way it moves (EnemyAnimator). Written only on change.
        private readonly NetworkVariable<sbyte> _face = new NetworkVariable<sbyte>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        /// <summary>
        /// Story 034: +1 or -1 while the enemy stands fighting a player on its right or left (it must face them, even one
        /// behind it); 0 when it should face the way it moves. Synced from the server to every machine.
        /// </summary>
        public int FaceOverride => _face.Value;
        private bool _died;         // every machine: set by DiedRpc (and by the server) just before the despawn of a kill

        /// <summary>Story 049: the centre of this enemy's hitbox in world space (where a turret aims); its position when it has no hitbox.</summary>
        public Vector2 AimPoint
        {
            get
            {
                if (_collider == null) _collider = GetComponent<Collider2D>();
                return _collider != null ? (Vector2)_collider.bounds.center : (Vector2)transform.position;
            }
        }

        /// <summary>Health left on the server; 0 on a client (use <see cref="ShownHealth"/> for a boss).</summary>
        public int Health => _health;

        /// <summary>Raised on the server just before the enemy despawns because its health reached 0.</summary>
        public event Action<Enemy> OnDied;

        /// <summary>
        /// Story 042, server only: raised for every enemy that is KILLED (health reached 0), just before it despawns. Not raised for
        /// a despawn without a kill (escorts after the boss, map change, game over) nor for a Bomber that blew itself up at the
        /// wall or on a player. <c>TeamCash</c> pays the kill reward from it.
        /// </summary>
        public static event Action<Enemy> ServerEnemyKilled;

        /// <summary>True on every machine while this enemy's hit on a player or the base is playing (see <see cref="GameConfig.EnemyAttackSeconds"/>).</summary>
        public bool IsAttacking => _attacking.Value;

        /// <summary>
        /// True on every machine once this enemy has been killed (set just before the server despawns it, so
        /// <c>OnNetworkDespawn</c> can tell a kill from a scene or game cleanup, which leave it false).
        /// </summary>
        public bool Died => _died;

        /// <summary>What this enemy is; same on every machine. Normal until the server launches it.</summary>
        public EnemyKind Kind => (EnemyKind)_kind.Value;

        /// <summary>Boss health on every machine (0 for normal enemies, which never write it).</summary>
        public int ShownHealth => _shownHealth.Value;

        /// <summary>Boss maximum health on every machine (0 for normal enemies).</summary>
        public int ShownMaxHealth => _shownMaxHealth.Value;

        /// <summary>Spawned mini-bosses and bosses on this machine, for the health bar. Do not modify.</summary>
        public static IReadOnlyList<Enemy> Bosses => BossList;

        private static readonly List<Enemy> SpawnedList = new List<Enemy>();

        /// <summary>Story 047: every spawned enemy on this machine (any kind), for the minimap. Do not modify.</summary>
        public static IReadOnlyList<Enemy> All => SpawnedList;

        /// <summary>Sets the look on every machine and follows later changes of kind and size.</summary>
        public override void OnNetworkSpawn()
        {
            _body = GetComponent<Rigidbody2D>();
            _collider = GetComponent<Collider2D>();
            _died = false;
            // The picture is drawn by EnemyAnimator on the child "Visual" (story 014); no tint, the art has its own colours.

            _baseScale = transform.localScale;
            _kind.OnValueChanged += HandleKindOrSizeChanged;
            _size.OnValueChanged += HandleSizeChanged;
            if (IsServer && !ServerEnemies.Contains(this)) ServerEnemies.Add(this);
            if (!SpawnedList.Contains(this)) SpawnedList.Add(this);
            _attackedBase = false;
            _queueGap = float.MaxValue;
            _queueVelocity = Vector2.zero;
            ApplyLook(); // a client may already hold the synced kind and size; the server launches after spawning
        }

        /// <summary>Leaves the boss list and unsubscribes.</summary>
        public override void OnNetworkDespawn()
        {
            _kind.OnValueChanged -= HandleKindOrSizeChanged;
            _size.OnValueChanged -= HandleSizeChanged;
            BossList.Remove(this);
            ServerEnemies.Remove(this);
            SpawnedList.Remove(this);
        }

        private void HandleKindOrSizeChanged(byte previous, byte current) => ApplyLook();

        private void HandleSizeChanged(float previous, float current) => ApplyLook();

        // Every machine: scale by the synced size and list boss kinds for the health bar (idempotent).
        private void ApplyLook()
        {
            transform.localScale = new Vector3(_baseScale.x * _size.Value, _baseScale.y * _size.Value, _baseScale.z);
            // Story 015: the polygon hitbox is traced from the kind's sprite by EnemyAnimator (the scale above grows it with Size).
            // Story 031: only the mini-boss and boss get the big bar; the special kinds have none, like normal enemies.
            if (Kind.IsBoss() && !BossList.Contains(this)) BossList.Add(this);
        }

        /// <summary>
        /// Server only, right after spawning: gives the enemy its goal, speed and health. Ignored on a client.
        /// A boss kind also gets a size and its own damage numbers and shows a health bar on every machine.
        /// </summary>
        /// <param name="target">Point to walk towards; the enemy stops near it.</param>
        /// <param name="speed">Walking speed in world units per second.</param>
        /// <param name="health">Starting health in points.</param>
        /// <param name="kind">Normal for a wave enemy; a boss kind turns on the shared health bar.</param>
        /// <param name="size">Size as a multiple of a normal enemy (1 = same).</param>
        /// <param name="playerDamage">Damage per hit to a touched player; -1 uses <see cref="GameConfig.EnemyPlayerDamage"/>.</param>
        /// <param name="baseDamage">Damage per hit to the base; -1 uses <see cref="GameConfig.EnemyBaseDamage"/>.</param>
        public void Launch(Transform target, float speed, int health, EnemyKind kind = EnemyKind.Normal,
            float size = 1f, int playerDamage = -1, int baseDamage = -1)
        {
            if (!IsServer) return;
            var config = GameConfig.Instance;
            _target = target;
            _base = target != null ? target.GetComponent<BaseHealth>() : null; // null: walks there but hits nothing
            _baseCollider = _base != null ? _base.Collider : target != null ? target.GetComponent<Collider2D>() : null;
            _speed = speed;
            _health = health;
            // Fallback only (story 015), when the base has no usable collider: stop at about the base's edge from the
            // centre distance: half the old base box + half this enemy's body (scaled by Size) + the gap.
            _stopDistance = config.BaseColliderSize.x * 0.5f + config.GetEnemyLook(kind).ColliderSize.x * size * 0.5f
                            + config.EnemyStopDistance;
            // Story 031: the Spitter picks its own target (SpitterTarget) instead of chasing; the other specials chase like normal enemies.
            _canChase = kind != EnemyKind.Spitter && (kind == EnemyKind.Normal || kind.IsSpecial() || config.MiniBossAndBossChasePlayers);
            _special = kind.IsSpecial() ? config.GetSpecial(kind) : null;
            _stunUntil = 0f;
            _exploded = false;
            _suicide = false;
            _spitHasTarget = false;
            _nextSpit = Time.time + (_special != null ? _special.SpitInterval : 0f);
            _defenceNextHit.Clear();
            SetChased(null);
            _attackUntil = 0f;
            _playerDamage =playerDamage >= 0 ? playerDamage : config.EnemyPlayerDamage;
            _baseDamage = baseDamage >= 0 ? baseDamage : config.EnemyBaseDamage;

            if (kind == EnemyKind.Normal && size == 1f) return; // nothing to tell the clients

            _size.Value = size;
            _kind.Value = (byte)kind;
            if (kind.IsBoss())
            {
                _shownMaxHealth.Value = health;
                _shownHealth.Value = health;
            }
            ApplyLook(); // the host may not get its own change callback in the same call; this is idempotent
        }

        /// <summary>
        /// Server only: removes health; at 0 or less the enemy raises <see cref="OnDied"/> and despawns.
        /// Ignored (with a warning) on a client, for amounts of 0 or less, and once the enemy is already dead.
        /// </summary>
        /// <param name="amount">Points of damage, positive.</param>
        public void TakeDamage(int amount)
        {
            TakeDamageFrom(amount, NoShooter);
        }

        /// <summary>Story 041: shooter id meaning "not a player" (turret, mine, blast): such damage and kills are credited to nobody.</summary>
        public const ulong NoShooter = ulong.MaxValue;

        /// <summary>Story 041, server: client id of whoever dealt the latest damage (the killing blow when it died), or <see cref="NoShooter"/>.</summary>
        public ulong LastShooterClientId { get; private set; } = NoShooter;

        private void TakeDamageFrom(int amount, ulong shooterClientId)
        {
            if (!IsServer)
            {
                Debug.LogWarning("Enemy.TakeDamage is server-only; call ignored.");
                return;
            }
            if (amount <= 0 || _health <= 0 || !IsSpawned) return;

            LastShooterClientId = shooterClientId;
            Flow.MatchStats.ServerAddDamage(shooterClientId, Mathf.Min(amount, _health)); // story 041: health actually removed
            _health -= amount;
            if (Kind.IsBoss()) _shownHealth.Value = Mathf.Max(_health, 0);
            if (_health > 0) return;

            // Story 031: a Bomber shot dead blows up where it died; the blast comes before the despawn.
            if (Kind == EnemyKind.Bomber)
            {
                if (_blasting)
                {
                    if (!PendingBlasts.Contains(this)) PendingBlasts.Add(this); // killed by another blast: explodes after it
                    return;
                }
                ApplyExplosion();
            }
            Kill();
        }

        /// <summary>
        /// Server only (story 031): damage from a player's bullet. A Brute takes only <see cref="SpecialEnemyDefinition.FrontDamageFactor"/>
        /// of it (at least 1 point) when the bullet travels with a positive x, i.e. comes from the base side (the Brute walks left);
        /// every other hit, and every other kind, takes the full amount.
        /// </summary>
        /// <param name="amount">Points of damage, positive.</param>
        /// <param name="bulletDirection">The bullet's direction of flight.</param>
        /// <param name="shooterClientId">Story 041: client id of the player who fired (credited with the damage and a kill); <see cref="NoShooter"/> for a turret.</param>
        public void TakeBulletDamage(int amount, Vector2 bulletDirection, ulong shooterClientId = NoShooter)
        {
            if (Kind == EnemyKind.Brute && _special != null && Vector2.Dot(bulletDirection, Heading()) < 0f)
            {
                amount = Mathf.Max(1, Mathf.RoundToInt(amount * _special.FrontDamageFactor));
            }
            TakeDamageFrom(amount, shooterClientId);
        }

        // Story 031, server: the way this enemy faces. While it holds a player up it faces that player (_face); otherwise the way
        // it moves, or at the base / when standing, towards the base.
        private Vector2 Heading()
        {
            if (_face.Value != 0) return new Vector2(_face.Value, 0f);
            Vector2 velocity = _body.linearVelocity;
            if (velocity.sqrMagnitude > 0.0001f) return velocity.normalized;
            if (_target != null)
            {
                Vector2 toBase = ToBase();
                if (toBase.sqrMagnitude > 0.0001f) return toBase.normalized;
            }
            return Vector2.left;
        }

        // The enemy is dead: tells everyone, then despawns.
        private void Kill()
        {
            if (!IsSpawned) return;
            OnDied?.Invoke(this);
            if (!_suicide) ServerEnemyKilled?.Invoke(this); // story 042: only real kills pay cash
            // Story 014: tell every machine this is a kill BEFORE the despawn (RPC and despawn travel in order), so each
            // machine can play the death animation as a local effect. A despawn without this call (end of game,
            // scene cleanup) plays nothing.
            _died = true;
            DiedRpc();
            NetworkObject.Despawn();
        }

        /// <summary>Server to everyone (host included): this enemy was killed and is about to despawn. Sets <see cref="Died"/>.</summary>
        [Rpc(SendTo.ClientsAndHost)]
        public void DiedRpc()
        {
            _died = true;
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned) return;
            if (_target == null)
            {
                SyncAttackFlag();
                return;
            }

            UpdateChaseTarget();

            // Hit timers stay here (story 004/005); the movement is in FixedUpdate (story 034).
            Vector2 toBase = ToBase();
            bool atBase = IsAtBase(toBase);
            // Story 031: a Bomber blows up on reaching the base or touching any standing player (instead of hitting them).
            if (Kind == EnemyKind.Bomber && _special != null && (atBase || IsBlockedByPlayer(out _, out _)))
            {
                _health = 0;
                _suicide = true;
                ApplyExplosion();
                Kill();
                return;
            }
            if (atBase) _attackedBase = true; // from now on players are ignored until this enemy dies

            HitBase(atBase && _chased == null); // the base is not hit while chasing
            if (!_attackedBase) HitPlayers();
            if (!_attackedBase) HitDefences(); // story 049
            if (Kind == EnemyKind.Spitter) Spit();
            SyncAttackFlag();
        }

        // Story 031, server: a Spitter standing at its distance from its target spits an acid glob at it every SpitInterval.
        // The glob flies in a straight line at the target's position at that moment, so a player can step aside.
        private void Spit()
        {
            var config = GameConfig.Instance;
            if (_special == null || _acidPrefab == null || !_spitHasTarget || Time.time < _nextSpit) return;
            if (_spitDistance > _special.StopDistance + config.SpitterFireSlack) return; // still walking up

            _nextSpit = Time.time + _special.SpitInterval;
            Vector2 direction = (_spitPoint - _body.position).normalized;
            if (direction == Vector2.zero) return;
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            var acid = NetworkObject.InstantiateAndSpawn(_acidPrefab.gameObject, NetworkManager, destroyWithScene: true,
                position: _body.position + direction * config.AcidSpawnOffset, rotation: Quaternion.Euler(0f, 0f, angle)).GetComponent<Acid>();
            acid.Launch(direction, _special.AcidSpeed, _playerDamage, _baseDamage);
            MarkAttack();
        }

        // Story 031, server: the Spitter's target is the nearest standing player within PlayerRange, otherwise the base (the
        // nearest point of its hitbox). Sets _spitPoint and _spitDistance; false when there is neither.
        private bool FindSpitTarget(Vector2 toBase)
        {
            Vector2 here = _body.position;
            float bestSqr = _special.PlayerRange * _special.PlayerRange;
            bool found = false;
            var taunter = FindTauntingPlayer(here, _special.PlayerRange); // story 038: a Guardian in range is spat at first
            if (taunter != null)
            {
                _spitPoint = taunter.transform.position;
                found = true;
            }
            var players = PlayerLife.All;
            for (int i = 0; i < players.Count && !found; i++)
            {
                var life = players[i];
                if (life == null || !life.IsStanding || !IsChaseable(life)) continue;
                float sqr = ((Vector2)life.transform.position - here).sqrMagnitude;
                if (sqr > bestSqr) continue;
                bestSqr = sqr;
                _spitPoint = life.transform.position;
                found = true;
            }
            if (!found)
            {
                if (_target == null) return false;
                bool useCollider = _baseCollider != null && _baseCollider.enabled;
                _spitPoint = useCollider ? _baseCollider.ClosestPoint(here) : (Vector2)_target.position;
            }
            _spitDistance = (_spitPoint - here).magnitude;
            return true;
        }

        // Story 031, server: damage and falloff of the Bomber's blast. Applied ONCE (_exploded): the base, every standing player
        // and every other enemy whose hitbox comes within ExplosionRadius of the blast centre. Damage falls linearly from the
        // full amount at distance 0 to EdgeDamageFraction of it at the radius (never below 1 point inside the radius).
        // Players and the base take PlayerDamage / BaseDamage, other enemies EnemyDamage. The caller kills the Bomber.
        private void ApplyExplosion()
        {
            if (_exploded || _special == null) return;
            _blasting = true;
            try
            {
                Blast();
                // Bombers this blast killed explode now, one after another (a chain can queue more while this runs).
                for (int i = 0; i < PendingBlasts.Count; i++)
                {
                    var queued = PendingBlasts[i];
                    if (queued == null || !queued.IsSpawned) continue;
                    queued.Blast();
                    queued.Kill();
                }
            }
            finally
            {
                PendingBlasts.Clear();
                _blasting = false;
            }
        }

        private void Blast()
        {
            if (_exploded || _special == null) return;
            _exploded = true;
            Vector2 centre = _body.position;

            if (_base != null && !_base.IsDestroyed)
            {
                float distance = _baseCollider != null && _baseCollider.enabled
                    ? (_baseCollider.ClosestPoint(centre) - centre).magnitude
                    : ((Vector2)_target.position - centre).magnitude;
                _base.TakeDamage(BlastDamage(_special.BaseDamage, distance));
            }

            var players = PlayerLife.All;
            for (int i = 0; i < players.Count; i++)
            {
                var life = players[i];
                if (life == null || life.Health == null || !life.IsStanding) continue;
                var body = life.BodyCollider;
                float distance = body != null && body.enabled
                    ? (body.ClosestPoint(centre) - centre).magnitude
                    : ((Vector2)life.transform.position - centre).magnitude;
                int damage = BlastDamage(_special.PlayerDamage, distance);
                if (damage > 0) life.Health.TakeDamage(damage);
            }

            // Copy first: each kill removes the enemy from ServerEnemies (a blast can set off another Bomber).
            ExplosionBuffer.Clear();
            ExplosionBuffer.AddRange(ServerEnemies);
            for (int i = 0; i < ExplosionBuffer.Count; i++)
            {
                var other = ExplosionBuffer[i];
                if (other == this || other == null || !other.IsSpawned || other._collider == null || !other._collider.enabled) continue;
                float distance = (other._collider.ClosestPoint(centre) - centre).magnitude;
                int damage = BlastDamage(_special.EnemyDamage, distance);
                if (damage > 0) other.TakeDamage(damage);
            }
            ExplosionBuffer.Clear();
        }

        // Damage at a distance from the blast centre (0 when outside the radius).
        private int BlastDamage(int fullDamage, float distance)
        {
            if (fullDamage <= 0 || distance > _special.ExplosionRadius) return 0;
            float fraction = Mathf.Lerp(1f, _special.EdgeDamageFraction, Mathf.Clamp01(distance / _special.ExplosionRadius));
            return Mathf.Max(1, Mathf.RoundToInt(fullDamage * fraction));
        }

        /// <summary>
        /// Story 049, server only: area damage to every enemy whose hitbox comes within <paramref name="radius"/> of <paramref name="centre"/>
        /// (a mine's blast). Same rules as the Bomber's blast: damage falls linearly from <paramref name="damage"/> at the centre to
        /// <paramref name="edgeFraction"/> of it at the radius (never below 1 inside), kills pay cash, and a Bomber killed by it
        /// explodes after the blast has finished. Ignored on a client.
        /// </summary>
        /// <param name="centre">Blast centre, world units.</param>
        /// <param name="radius">Blast radius, world units.</param>
        /// <param name="damage">Damage at the centre.</param>
        /// <param name="edgeFraction">Share of the damage at the edge, 0 to 1.</param>
        public static void ServerAreaDamage(Vector2 centre, float radius, int damage, float edgeFraction)
        {
            if (_blasting || damage <= 0 || radius <= 0f) return;
            _blasting = true;
            try
            {
                AreaBuffer.Clear();
                AreaBuffer.AddRange(ServerEnemies); // copy: each kill removes the enemy from ServerEnemies
                for (int i = 0; i < AreaBuffer.Count; i++)
                {
                    var other = AreaBuffer[i];
                    if (other == null || !other.IsSpawned || other._health <= 0 || other._collider == null || !other._collider.enabled) continue;
                    float distance = (other._collider.ClosestPoint(centre) - centre).magnitude;
                    if (distance > radius) continue;
                    float fraction = Mathf.Lerp(1f, edgeFraction, Mathf.Clamp01(distance / radius));
                    other.TakeDamage(Mathf.Max(1, Mathf.RoundToInt(damage * fraction)));
                }
                AreaBuffer.Clear();
                for (int i = 0; i < PendingBlasts.Count; i++)
                {
                    var queued = PendingBlasts[i];
                    if (queued == null || !queued.IsSpawned) continue;
                    queued.Blast();
                    queued.Kill();
                }
            }
            finally
            {
                PendingBlasts.Clear();
                _blasting = false;
            }
        }

        // Story 031, server: a Charger that touches a player standing in front of it (in its heading) shoves that player back
        // along the heading and stands stunned. One that touches a player from behind or the side just stops like any enemy.
        private void TryRam(PlayerLife life, Vector2 heading)
        {
            if (_special == null || life == null || Time.time < _stunUntil || heading == Vector2.zero) return;
            if (Vector2.Dot(heading, (Vector2)life.transform.position - _body.position) <= 0f) return;
            var movement = life.GetComponent<PlayerMovement>();
            if (movement != null) movement.KnockbackRpc(heading.normalized, _special.KnockbackDistance, _special.KnockbackSpeed);
            _stunUntil = Time.time + _special.StunSeconds;
        }

        // Story 034: the walk is set once per physics step, so the separation tests see the bodies where physics put them.
        private void FixedUpdate()
        {
            if (!IsServer || !IsSpawned || _target == null || _body == null) return;

            Vector2 toBase = ToBase();
            Vector2 velocity;
            if (_chased != null && _chasedCollider != null && _collider != null)
            {
                // Chasing a player: walk until the colliders are in contact (the same test HitPlayers uses for
                // damage), then hold still. The enemy body is kinematic, so nothing else would stop it: without this
                // it would walk onto the player's centre and jitter, or shove a dynamic player around.
                bool touching = InContact(_collider.Distance(_chasedCollider), GameConfig.Instance.EnemyContactRange);
                Vector2 toPlayer = (Vector2)_chased.transform.position - _body.position;
                velocity = touching ? Vector2.zero : toPlayer.normalized * _speed;
                SetFace(touching ? toPlayer.x : 0f);
                if (touching && Kind == EnemyKind.Charger) TryRam(_chased, toPlayer);
            }
            else if (Kind == EnemyKind.Spitter && _special != null)
            {
                // Story 031: walk to StopDistance from the target and stand there; a touching player still stops and turns it (story 034).
                _spitHasTarget = FindSpitTarget(toBase);
                bool blocked = IsBlockedByPlayer(out float playerSide, out _);
                SetFace(blocked ? playerSide : _spitHasTarget && _spitDistance <= _special.StopDistance ? _spitPoint.x - _body.position.x : 0f);
                bool arrived = _spitHasTarget && _spitDistance <= _special.StopDistance;
                velocity = blocked || arrived || !_spitHasTarget ? Vector2.zero : (_spitPoint - _body.position).normalized * _speed;
            }
            else
            {
                // Stay put once at the base's edge; otherwise walk straight at its centre. Story 015: the edge is the real
                // gap between the two polygon hitboxes; a step that overlaps a little gives a negative gap, still a stop.
                // Story 034: a standing player touching it also stops the walk (and is hit by HitPlayers).
                // Any side counts: a player touching it from behind stops it too, and it turns round to fight them.
                bool atBase = IsAtBase(toBase);
                float playerSide = 0f;
                PlayerLife blocker = null;
                bool blocked = !atBase && IsBlockedByPlayer(out playerSide, out blocker);
                velocity = atBase || blocked ? Vector2.zero : toBase.normalized * _speed;
                SetFace(blocked ? playerSide : 0f);
                if (blocked && Kind == EnemyKind.Charger) TryRam(blocker, toBase.normalized);
            }
            // Story 031: a Charger that just rammed a player stands stunned.
            if (Kind == EnemyKind.Charger && Time.time < _stunUntil) velocity = Vector2.zero;
            _body.linearVelocity = KeepOutOfDefences(KeepOutOfBase(KeepOutOfEnemies(velocity)));
        }

        // Story 049, server: a slot turret or barricade is solid for enemies (they are kinematic, so this is by code, like KeepOutOfBase):
        // the part of the move heading into a defence the hitbox touches is dropped, so the enemy stops at it or slides along it; one
        // already overlapping is pushed out. An enemy that reached the wall (_attackedBase) ignores defences, as it ignores players.
        private Vector2 KeepOutOfDefences(Vector2 velocity)
        {
            if (_attackedBase || _collider == null || !_collider.enabled) return velocity;
            float range = GameConfig.Instance.EnemyContactRange;
            var blockers = Defence.Blocking;
            for (int i = 0; i < blockers.Count; i++)
            {
                var defence = blockers[i];
                var box = defence != null ? defence.Collider : null;
                if (box == null || !box.enabled || !defence.IsSpawned) continue;
                ColliderDistance2D gap = _collider.Distance(box);
                if (!gap.isValid || gap.distance > range) continue;
                Vector2 outward = gap.distance > 0.001f ? gap.pointA - gap.pointB : _body.position - (Vector2)box.bounds.center;
                if (outward.sqrMagnitude < 1e-6f) outward = Vector2.right;
                outward.Normalize();
                float into = Vector2.Dot(velocity, outward);
                if (into < 0f) velocity -= into * outward;
                if (gap.distance < 0f) velocity += outward * _speed;
            }
            return velocity;
        }

        // Story 049, server: an enemy touching a slot turret or barricade hits it once per EnemyPlayerHitInterval for its own player
        // damage (own timer per defence, first hit one interval after contact starts, like HitPlayers).
        private void HitDefences()
        {
            if (_collider == null || !_collider.enabled) return;
            var config = GameConfig.Instance;
            float now = Time.time;
            var blockers = Defence.Blocking;
            for (int i = 0; i < blockers.Count; i++)
            {
                var defence = blockers[i];
                var box = defence != null ? defence.Collider : null;
                if (box == null || !box.enabled || !defence.IsSpawned || !InContact(_collider.Distance(box), config.EnemyContactRange))
                {
                    if (defence != null) _defenceNextHit.Remove(defence);
                    continue;
                }
                if (!_defenceNextHit.TryGetValue(defence, out float nextHit))
                {
                    _defenceNextHit[defence] = now + config.EnemyPlayerHitInterval;
                    continue;
                }
                if (now < nextHit) continue;
                _defenceNextHit[defence] = now + config.EnemyPlayerHitInterval;
                MarkAttack();
                defence.ServerTakeDamage(_playerDamage); // may despawn it: Blocking changes, so stop after one hit
                return;
            }
        }

        // Story 034: every enemy snapshots its queue place at the same point of the frame (after all Updates).
        private void LateUpdate()
        {
            if (!IsServer || !IsSpawned || _target == null || _body == null) return;
            _queueGap = BaseGap(ToBase());
            _queueVelocity = _body.linearVelocity;
        }

        // Story 015: enemies are kinematic, so colliders never stop them. Any move (walking to the base or chasing a player
        // standing near it) that would carry this enemy's hitbox into the base's within the next physics step loses its
        // component into the base, so the enemy slides along the base edge instead of walking through it; an enemy
        // already inside is pushed back out.
        private Vector2 KeepOutOfBase(Vector2 velocity)
        {
            if (velocity == Vector2.zero || _baseCollider == null || !_baseCollider.enabled || _collider == null || !_collider.enabled)
                return velocity;
            ColliderDistance2D gap = _collider.Distance(_baseCollider);
            if (!gap.isValid) return velocity;

            // Walk freely until the gap is down to the stop gap. (No look-ahead: stopping a step early left slow, big
            // enemies just outside hitting range, so they stood at the base without attacking.)
            if (gap.distance > GameConfig.Instance.EnemyStopDistance) return velocity;

            // The separation direction, from the base towards this enemy (sanity-checked against the centres).
            Vector2 outward = gap.normal;
            if (Vector2.Dot(outward, _body.position - (Vector2)_baseCollider.bounds.center) < 0f) outward = -outward;

            float into = Vector2.Dot(velocity, outward);
            if (into < 0f) velocity -= into * outward;               // drop the part heading into the base
            if (gap.distance < 0f) velocity += outward * _speed;     // overlapping already: step back out
            return velocity;
        }

        // Story 048: the vector from this enemy to the wall's nearest point. With the full-height wall this is straight left to
        // the front face at the enemy's own y, so enemies stay in their lane and queue along the wall. Without a usable
        // collider it is the vector to the target's position (the old rule).
        private Vector2 ToBase()
        {
            if (_baseCollider != null && _baseCollider.enabled) return _baseCollider.ClosestPoint(_body.position) - _body.position;
            return (Vector2)_target.position - _body.position;
        }

        // Story 034: gap between this enemy's hitbox and the base's (centre distance when the base has no usable collider).
        private float BaseGap(Vector2 toBase)
        {
            if (_baseCollider != null && _baseCollider.enabled && _collider != null && _collider.enabled)
            {
                ColliderDistance2D gap = _collider.Distance(_baseCollider);
                if (gap.isValid) return gap.distance;
            }
            return toBase.magnitude;
        }

        // Story 034: true when a standing player touches this enemy on any side; playerSide is that player's x offset, so the
        // enemy can turn to face them (one touching it from behind makes it stop and turn round). A player who steps away
        // or goes down stops blocking at once and the enemy walks on to the base.
        private bool IsBlockedByPlayer(out float playerSide, out PlayerLife blocker)
        {
            playerSide = 0f;
            blocker = null;
            if (_collider == null || !_collider.enabled) return false;
            var config = GameConfig.Instance;
            var players = PlayerLife.All;
            for (int i = 0; i < players.Count; i++)
            {
                var life = players[i];
                if (life == null || !life.IsStanding) continue;
                var body = life.BodyCollider;
                if (body == null || !body.enabled) continue;
                ColliderDistance2D gap = _collider.Distance(body);
                if (!InContact(gap, config.EnemyContactRange)) continue;
                playerSide = life.transform.position.x - _body.position.x;
                blocker = life;
                return true;
            }
            return false;
        }

        // Story 034: faces the side given by the sign of side (a player almost straight above or below keeps the current
        // facing), or hands the facing back to the movement when side is exactly 0.
        private void SetFace(float side)
        {
            sbyte face = side > 0.01f ? (sbyte)1 : side < -0.01f ? (sbyte)-1 : side == 0f ? (sbyte)0 : _face.Value;
            if (_face.Value != face) _face.Value = face;
        }

        // Story 034: enemies are kinematic, so they would pass through each other. An enemy yields to every enemy ahead of it
        // in the queue (IsAhead): it loses the part of its move heading into that enemy, unless that enemy is moving away
        // from it at least as fast as it would close the gap (a column then follows instead of spreading sideways). An enemy
        // already overlapping one ahead is pushed out. When held up it also slides sideways at EnemySidestepSpeed (its own
        // fixed side, by id), but only when the pulls from the enemies holding it agree (sum above EnemySidestepMinPull)
        // and no enemy already stands on that side. Enemies behind never hold it up.
        private Vector2 KeepOutOfEnemies(Vector2 velocity)
        {
            if (_collider == null || !_collider.enabled) return velocity;
            var config = GameConfig.Instance;
            float margin = config.EnemySeparationGap;
            Bounds mine = _collider.bounds;
            mine.Expand(margin * 2f);
            Vector2 slide = Vector2.zero;
            for (int i = 0; i < ServerEnemies.Count; i++)
            {
                var other = ServerEnemies[i];
                if (!TryGetNeighbour(other, mine, margin, out ColliderDistance2D gap, out Vector2 outward)) continue;
                if (!IsAhead(other, margin)) continue;

                float into = Vector2.Dot(velocity, outward);
                float awaySpeed = Vector2.Dot(other._queueVelocity, -outward); // how fast the one ahead pulls away from this one
                if (into < 0f && awaySpeed < -into)
                {
                    velocity -= into * outward;
                    Vector2 side = new Vector2(-outward.y, outward.x);
                    slide += NetworkObjectId % 2 == 0 ? side : -side;
                }
                if (gap.distance < 0f) velocity += outward * _speed; // overlapping already: step back out
            }

            if (slide.magnitude > config.EnemySidestepMinPull)
            {
                Vector2 step = slide.normalized;
                if (!SideTaken(step, mine, margin, config.EnemySidestepClearCos)) velocity += step * config.EnemySidestepSpeed;
            }
            return velocity;
        }

        // Story 034: queue order from the LateUpdate snapshot. Gaps are compared in steps of EnemySeparationGap (two gaps in
        // the same step are a tie, broken by network id). Comparing steps, not "within the gap of each other", keeps the
        // order total: three enemies can never each be ahead of the next one in a circle.
        private bool IsAhead(Enemy other, float margin)
        {
            float step = Mathf.Max(margin, 0.001f);
            long mineStep = (long)Mathf.Floor(Mathf.Min(_queueGap, 1e6f) / step);
            long otherStep = (long)Mathf.Floor(Mathf.Min(other._queueGap, 1e6f) / step);
            if (otherStep != mineStep) return otherStep < mineStep;
            return other.NetworkObjectId < NetworkObjectId;
        }

        // Story 034: another spawned enemy within the separation gap, with the unit direction from it to this enemy.
        private bool TryGetNeighbour(Enemy other, Bounds mine, float margin, out ColliderDistance2D gap, out Vector2 outward)
        {
            gap = default;
            outward = Vector2.zero;
            if (other == this || other == null || !other._collider || !other._collider.enabled || !other.IsSpawned) return false;
            if (!mine.Intersects(other._collider.bounds)) return false;
            gap = _collider.Distance(other._collider);
            if (!gap.isValid || gap.distance > margin) return false;

            // From the centres when the shapes overlap (the closest points then say nothing about the side).
            outward = gap.distance > 0.001f ? gap.pointA - gap.pointB : _body.position - (Vector2)other._collider.bounds.center;
            if (outward.sqrMagnitude < 1e-6f) outward = Vector2.up; // exactly on top: any direction splits them
            outward.Normalize();
            return true;
        }

        // Story 034: true when an enemy (ahead or behind) within the separation gap stands in the sidestep direction.
        private bool SideTaken(Vector2 step, Bounds mine, float margin, float clearCos)
        {
            for (int i = 0; i < ServerEnemies.Count; i++)
            {
                if (!TryGetNeighbour(ServerEnemies[i], mine, margin, out _, out Vector2 outward)) continue;
                if (Vector2.Dot(step, -outward) > clearCos) return true;
            }
            return false;
        }

        // Story 015: at the base when the gap between this enemy's hitbox and the base's is at most EnemyStopDistance.
        // The old centre-distance rule is kept only for a base without a usable collider (none, disabled, or no shape yet).
        private bool IsAtBase(Vector2 toBase)
        {
            if (_baseCollider != null && _baseCollider.enabled && _collider != null && _collider.enabled)
            {
                ColliderDistance2D gap = _collider.Distance(_baseCollider);
                // Reach is a little longer than the stop gap, so an enemy held at the edge (or by the crowd) always hits.
                var config = GameConfig.Instance;
                if (gap.isValid) return gap.distance <= Mathf.Max(config.EnemyBaseHitReach, config.EnemyStopDistance);
            }
            return toBase.magnitude <= _stopDistance;
        }

        // Story 014: a hit just landed; the attack pose is shown for EnemyAttackSeconds, longer for kinds that animate
        // slower (the clip is stretched by the same AnimationSpeed in EnemyAnimator, so it plays to the end).
        private void MarkAttack()
        {
            var config = GameConfig.Instance;
            _attackUntil = Time.time + config.EnemyAttackSeconds / config.GetEnemyLook(Kind).AnimationSpeed;
        }

        // Server: writes the synced flag only when it changes, so it costs two messages per hit.
        private void SyncAttackFlag()
        {
            bool attacking = Time.time < _attackUntil;
            if (_attacking.Value != attacking) _attacking.Value = attacking;
        }

        // Story 010, server only. Hysteresis: a chase starts on the nearest standing player within SightRange and
        // lasts until that player is not standing or is beyond GiveUpRange. No allocation (plain loop, squared distances).
        private void UpdateChaseTarget()
        {
            if (!_canChase || _attackedBase) // story 034: an enemy that reached the base ignores players
            {
                SetChased(null);
                return;
            }

            var config = GameConfig.Instance;
            Vector2 here = _body.position;

            // Story 038: a taunting player (Guardian) within TauntRange beats whoever is chased or in sight.
            var taunter = FindTauntingPlayer(here, config.TauntRange);
            if (taunter != null)
            {
                if (_chased != taunter) SetChased(taunter);
                return;
            }

            if (_chased != null)
            {
                float giveUp = config.EnemyGiveUpRange;
                if (_chased.IsStanding && IsChaseable(_chased)
                    && ((Vector2)_chased.transform.position - here).sqrMagnitude <= giveUp * giveUp) return;
                SetChased(null); // lost it: fall through and look for another player in sight, else back to the base
            }

            float sight = config.EnemySightRange;
            float bestSqr = sight * sight;
            var players = PlayerLife.All;
            for (int i = 0; i < players.Count; i++)
            {
                var life = players[i];
                if (life == null || !life.IsStanding || !IsChaseable(life)) continue;
                float sqr = ((Vector2)life.transform.position - here).sqrMagnitude;
                if (sqr > bestSqr) continue;
                bestSqr = sqr;
                SetChased(life);
            }
        }


        // Story 038, server: the nearest standing, chaseable player whose role taunts (Guardian) within range of here, or null.
        // Enemies prefer such a player over any other. No allocation.
        private static PlayerLife FindTauntingPlayer(Vector2 here, float range)
        {
            var players = PlayerLife.All;
            PlayerLife best = null;
            float bestSqr = range * range;
            for (int i = 0; i < players.Count; i++)
            {
                var life = players[i];
                if (life == null || !life.IsStanding || !IsChaseable(life)) continue;
                var role = LastWave.Network.CharacterSelection.RoleOf(life.OwnerClientId);
                if (role == null || !role.Taunts) continue;
                float sqr = ((Vector2)life.transform.position - here).sqrMagnitude;
                if (sqr > bestSqr) continue;
                bestSqr = sqr;
                best = life;
            }
            return best;
        }

        // A player with no enabled body collider cannot be touched, so the contact stop could never trigger.
        private static bool IsChaseable(PlayerLife life)
        {
            var collider = life.BodyCollider;
            return collider != null && collider.enabled;
        }

        // Caches the chased player's collider when the target changes, so Update does no per-frame lookups.
        private void SetChased(PlayerLife life)
        {
            _chased = life;
            _chasedCollider = life != null ? life.BodyCollider : null;
        }

        // Story 005: an enemy touching a STANDING player hurts it once per hit interval (its own timer per
        // player). The first hit comes one interval after contact starts; the timer restarts when contact
        // breaks or the player stops standing. Contact is "the gap between the two colliders is at most
        // EnemyContactRange", measured with Collider2D.Distance each frame rather than collision callbacks:
        // callbacks need a dynamic body or full kinematic contacts, stop for sleeping bodies, and a remote
        // player's server copy is kinematic. The solid collision itself is untouched (enemies still shove).
        // An invalid result (a disabled collider or one with no shapes) carries a default distance of 0: not contact.
        private static bool InContact(ColliderDistance2D distance, float range)
        {
            return distance.isValid && distance.distance <= range;
        }

        private void HitPlayers()
        {
            var config = GameConfig.Instance;
            float now = Time.time;
            foreach (var life in PlayerLife.All)
            {
                var health = life.Health;
                var collider = life.BodyCollider;
                if (health == null || collider == null || !life.IsStanding || !collider.enabled
                    || !InContact(_collider.Distance(collider), config.EnemyContactRange))
                {
                    _playerNextHit.Remove(life); // no contact (or nothing to hurt): the timer restarts on the next contact
                    continue;
                }

                if (!_playerNextHit.TryGetValue(life, out float nextHit))
                {
                    _playerNextHit[life] = now + config.EnemyPlayerHitInterval;
                    continue;
                }
                if (now < nextHit) continue;

                health.TakeDamage(_playerDamage);
                MarkAttack();
                _playerNextHit[life] = now + config.EnemyPlayerHitInterval;
            }
        }

        // Story 004: an enemy standing at the base hits it once per hit interval (its own timer).
        // The first hit comes one interval after arriving. Nothing happens once the base is destroyed.
        private void HitBase(bool atTarget)
        {
            if (_base == null || _base.IsDestroyed || !atTarget)
            {
                _wasAtBase = false; // pushed away: the timer restarts on the next arrival
                return;
            }

            var config = GameConfig.Instance;
            if (!_wasAtBase)
            {
                _wasAtBase = true;
                _nextHitTime = Time.time + config.EnemyBaseHitInterval;
            }
            if (Time.time < _nextHitTime) return;

            _base.TakeDamage(_baseDamage);
            MarkAttack();
            _nextHitTime = Time.time + config.EnemyBaseHitInterval;
        }
    }
}
