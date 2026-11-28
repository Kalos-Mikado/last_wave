using LastWave.Base;
using LastWave.Config;
using LastWave.Player;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Enemies
{
    /// <summary>
    /// Story 031: the acid glob a Spitter spits. A networked projectile built like <see cref="Bullet"/>: the server spawns it,
    /// moves it (kinematic velocity) and decides the hit; a server-authority NetworkTransform shows the same flight on every
    /// machine. It is slow, so a player can step aside. It hurts the first STANDING player or the base it touches, then
    /// disappears; it flies through enemies, other triggers and the map walls, and expires after
    /// <see cref="GameConfig.AcidLifetime"/>. Numbers: <see cref="SpecialEnemyDefinition"/> (speed, damage) and
    /// <see cref="GameConfig"/> (picture scale, hit radius, lifetime). Design record: <c>design/game-brief.md</c> (Feature 31).
    /// </summary>
    [RequireComponent(typeof(Rigidbody2D), typeof(SpriteRenderer))]
    public sealed class Acid : NetworkBehaviour
    {
        [SerializeField] private Texture2D _texture; // acid.png: one glob, head to the right, tail to the left, centred (set by LastWaveSetup)

        private static readonly System.Collections.Generic.List<Acid> Live = new System.Collections.Generic.List<Acid>(); // server: globs in flight

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Live.Clear(); // domain reload is off in the editor

        /// <summary>Server only: despawns every glob still in flight (game end and Restart, so none hits the reset base or players).</summary>
        public static void ServerDespawnAll()
        {
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                if (i >= Live.Count) continue; // a despawn removed more than one entry
                var acid = Live[i];
                if (acid != null && acid.IsSpawned) acid.NetworkObject.Despawn();
            }
            Live.Clear();
        }

        /// <summary>Leaves the live list when the glob goes away.</summary>
        public override void OnNetworkDespawn() => Live.Remove(this);

        private float _despawnTime = float.MaxValue;
        private bool _hasHit;
        private int _playerDamage;
        private int _baseDamage;

        /// <summary>
        /// Sets the look on every machine. The spawn rotation (set by the spitter) turns the picture's right side to the flight
        /// direction; a glob flying left is mirrored so it never turns upside down.
        /// </summary>
        public override void OnNetworkSpawn()
        {
            LastWave.Audio.GameAudio.Play(LastWave.Audio.SoundId.SpitterSpit, transform.position);
            if (IsServer && !Live.Contains(this)) Live.Add(this);
            var config = GameConfig.Instance;
            var renderer = GetComponent<SpriteRenderer>();
            // Story 032: the glob of the map being played (map 2 spits icy slush); the shared prefab glob when the map has none.
            var texture = LastWave.Network.MatchSetup.CurrentMap(config).AcidTexture;
            if (texture == null) texture = _texture;
            renderer.sprite = SpriteSheet.GetGrid(texture, 1, 1, config.AcidPixelsPerUnit, new Vector2(0.5f, 0.5f)).Frame(0, 0);
            renderer.color = Color.white;
            renderer.flipY = Mathf.Cos(transform.eulerAngles.z * Mathf.Deg2Rad) < 0f;
            GetComponent<CircleCollider2D>().radius = config.AcidHitRadius;
        }

        /// <summary>Server only, right after spawning: sets velocity, damage and lifetime. Does nothing on a client.</summary>
        /// <param name="direction">Unit direction of flight.</param>
        /// <param name="speed">Flight speed in world units per second.</param>
        /// <param name="playerDamage">Damage to a player it hits.</param>
        /// <param name="baseDamage">Damage to the base if it hits it.</param>
        public void Launch(Vector2 direction, float speed, int playerDamage, int baseDamage)
        {
            if (!IsServer) return;
            _playerDamage = playerDamage;
            _baseDamage = baseDamage;
            GetComponent<Rigidbody2D>().linearVelocity = direction * speed;
            _despawnTime = Time.time + GameConfig.Instance.AcidLifetime;
        }

        private void Update()
        {
            if (IsServer && IsSpawned && Time.time >= _despawnTime) NetworkObject.Despawn();
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (!IsServer || !IsSpawned || _hasHit || other.isTrigger) return;

            var life = other.GetComponentInParent<PlayerLife>();
            if (life != null)
            {
                if (!life.IsStanding || life.Health == null) return; // a downed player is flown over
                _hasHit = true;
                life.Health.TakeDamage(_playerDamage);
                NetworkObject.Despawn();
                return;
            }

            var baseHealth = other.GetComponentInParent<BaseHealth>();
            if (baseHealth != null)
            {
                _hasHit = true;
                if (!baseHealth.IsDestroyed) baseHealth.TakeDamage(_baseDamage);
                NetworkObject.Despawn();
            }
        }
    }
}
