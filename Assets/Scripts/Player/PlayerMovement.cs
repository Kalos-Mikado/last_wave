using LastWave.Config;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LastWave.Player
{
    /// <summary>
    /// Top-down WASD movement and mouse aiming for the local player. The owner drives a
    /// <see cref="Rigidbody2D"/>; a <see cref="Unity.Netcode.Components.NetworkTransform"/>
    /// set to Owner authority on the same prefab syncs the position to everyone
    /// (movement is owner-authoritative on purpose, see story 002). On every other machine the body is
    /// kinematic, so only the NetworkTransform moves it. The body no longer rotates to the mouse (story 013):
    /// the soldier sprite is flipped left or right by <see cref="FacingRight"/>, which the owner writes and
    /// everyone reads. Story 019: the aim angle is shared too (<see cref="AimAngleDegrees"/>), so every machine turns
    /// the arm the same way. The colour by client id is applied by <see cref="PlayerLife"/>.
    /// </summary>
    /// <example>
    /// Player prefab = Rigidbody2D + PolygonCollider2D (traced by PlayerAnimator, story 015) + NetworkObject + NetworkTransform
    /// (AuthorityMode = Owner) + PlayerMovement + PlayerHealth + PlayerShooting + a child Visual
    /// (SpriteRenderer) driven by PlayerAnimator, assigned as
    /// NetworkConfig.PlayerPrefab (built by <c>LastWaveSetup.Run</c>).
    /// </example>
    [RequireComponent(typeof(Rigidbody2D))]
    public sealed class PlayerMovement : NetworkBehaviour
    {
        private static Sprite _squareSprite;

        /// <summary>Test aid (story 047, <c>--player-x</c>): when 0 to 1, the local player spawns at that fraction of the map width. -1 = off (a normal run).</summary>
        public static float DebugSpawnFraction = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DebugSpawnFraction = -1f; // domain reload is off in the editor
        }

        // Which way the soldier faces (story 013). Written by the owner, read by every machine, so everyone
        // draws the same facing.
        private readonly NetworkVariable<bool> _facingRight = new NetworkVariable<bool>(
            true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        // Story 019: the aim angle, so every machine turns this player's arm the same way. Owner-written, in steps of
        // GameConfig.PlayerAimSyncStepDegrees (16 bits), written only when the step changes.
        private readonly NetworkVariable<short> _aimSteps = new NetworkVariable<short>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        private GameConfig _config;
        private Rigidbody2D _body;
        private PlayerRepair _repair;
        private PlayerLife _life;
        private PlayerUpgrades _upgrades;

        /// <summary>1 x 1 world unit white square sprite shared by players, aim markers and bullets.</summary>
        internal static Sprite SquareSprite
        {
            get
            {
                if (_squareSprite == null)
                {
                    var texture = Texture2D.whiteTexture;
                    _squareSprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f), texture.width);
                }
                return _squareSprite;
            }
        }

        /// <summary>
        /// Unit vector from this player towards the mouse, updated every frame on the owner.
        /// Meaningful on the owner only; defaults to facing right. Other machines use <see cref="AimAngleDegrees"/>.
        /// </summary>
        public Vector2 AimDirection { get; private set; } = Vector2.right;

        /// <summary>True when the soldier faces right (aim to the right of the player), false when left. Same on every machine.</summary>
        public bool FacingRight => _facingRight.Value;

        /// <summary>
        /// Aim angle in world degrees (0 = right, 90 = up), on every machine (story 019). The owner reads its exact aim;
        /// other machines read the synced value, rounded to <see cref="GameConfig.PlayerAimSyncStepDegrees"/>.
        /// </summary>
        public float AimAngleDegrees => IsOwner
            ? Mathf.Atan2(AimDirection.y, AimDirection.x) * Mathf.Rad2Deg
            : _aimSteps.Value * StepDegrees;

        private float StepDegrees => Mathf.Max(0.01f, (_config != null ? _config : GameConfig.Instance).PlayerAimSyncStepDegrees);

        /// <summary>Caches components and, on the owner, sets the spawn position.</summary>
        public override void OnNetworkSpawn()
        {
            _config = GameConfig.Instance;
            _body = GetComponent<Rigidbody2D>();
            _repair = GetComponent<PlayerRepair>();
            _life = GetComponent<PlayerLife>();
            ClearKnockback();

            // The body sprite is drawn by PlayerAnimator; its colour (and the downed dimming) is set by PlayerLife.

            if (IsOwner)
            {
                Vector2 spawn = _config.PlayerSpawnPosition(OwnerClientId); // near the base (story 009)
                if (DebugSpawnFraction >= 0f) // story 047 test aid (--player-x)
                {
                    var map = Network.MatchSetup.CurrentMap(_config);
                    spawn.x = _config.MapLeftEdgeX + Mathf.Clamp01(DebugSpawnFraction) * _config.MapWidth(map);
                }
                transform.position = spawn;
                // Story 047: the camera follows this body in LateUpdate; interpolate it so it moves every frame, not only
                // on the 50 Hz physics step (otherwise the scrolling view judders). Remote copies stay as they are.
                _body.interpolation = RigidbodyInterpolation2D.Interpolate;
            }
            else
            {
                // Remote copies are placed by NetworkTransform only; physics must not fight it.
                _body.bodyType = RigidbodyType2D.Kinematic;
            }
        }

        // Story 031: a shove from a Charger. Movement is owner-authoritative, so the server asks the owner (KnockbackRpc) and the
        // owner drives its own body at the shove velocity until the time is up; the NetworkTransform shows it to everyone.
        private Vector2 _knockVelocity;
        private float _knockUntil;

        /// <summary>
        /// Server to the owning client (the host for its own player): shoves this player along <paramref name="direction"/> by
        /// about <paramref name="distance"/> world units at <paramref name="speed"/>. Input is ignored while it lasts; walls still stop the body.
        /// </summary>
        /// <param name="direction">Direction of the shove (normalised by the receiver).</param>
        /// <param name="distance">How far to shove, in world units.</param>
        /// <param name="speed">Shove speed in world units per second.</param>
        [Rpc(SendTo.Owner)]
        public void KnockbackRpc(Vector2 direction, float distance, float speed)
        {
            if (speed <= 0f || direction == Vector2.zero) return;
            _knockVelocity = direction.normalized * speed;
            _knockUntil = Time.time + distance / speed;
        }

        /// <summary>Cancels a shove in progress (called on respawn and Restart so a player is never shoved right after a reset).</summary>
        public void ClearKnockback()
        {
            _knockUntil = 0f;
            _knockVelocity = Vector2.zero;
        }

        private void Update()
        {
            if (!IsSpawned || !IsOwner) return;

            // Downed or dead (story 005): stay put, and stop turning. Movement is owner-authoritative
            // (story 002), so this is a client-side rule; only shooting is also enforced on the server.
            if (_life != null && !_life.IsStanding)
            {
                // Frozen, not only stopped: enemies are kinematic and would otherwise shove a downed player away.
                _body.constraints = RigidbodyConstraints2D.FreezeAll;
                _body.linearVelocity = Vector2.zero;
                ClearKnockback(); // a downed player is not carried on by an old shove
                return;
            }
            _body.constraints = RigidbodyConstraints2D.FreezeRotation;

            // Story 024: the pause menu or Setting screen is open: no aim change, no input; the player just stands still.
            bool blocked = UI.PauseMenu.GameplayBlocked;
            if (!blocked) UpdateAim();

            if (Time.time < _knockUntil)
            {
                _body.linearVelocity = _knockVelocity; // shoved: no walking until it ends
                return;
            }

            var keyboard = Keyboard.current;
            var direction = Vector2.zero;
            if (keyboard != null && !blocked)
            {
                direction = new Vector2(
                    (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f),
                    (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f));
            }
            // Repairing the base (story 004) or reviving a friend (story 005) means standing still.
            if (_repair != null && _repair.IsInteractingLocal) direction = Vector2.zero;
            if (_upgrades == null) _upgrades = GetComponent<PlayerUpgrades>();
            float speed = _upgrades != null ? _upgrades.MoveSpeed : _config.MoveSpeed; // story 012
            _body.linearVelocity = direction.normalized * speed;
        }

        private void UpdateAim()
        {
            var mouse = Mouse.current;
            var cam = Camera.main;
            if (mouse == null || cam == null) return;

            Vector2 mouseWorld = cam.ScreenToWorldPoint(mouse.position.ReadValue());
            Vector2 toMouse = mouseWorld - (Vector2)transform.position;
            if (toMouse.sqrMagnitude <= Mathf.Epsilon) return; // keep the last aim when the mouse is on the player

            AimDirection = toMouse.normalized;

            // Story 019: share the aim angle, rounded, and only when the rounded value changes.
            float degrees = Mathf.Atan2(AimDirection.y, AimDirection.x) * Mathf.Rad2Deg;
            short steps = (short)Mathf.Clamp(Mathf.RoundToInt(degrees / StepDegrees), short.MinValue, short.MaxValue);
            if (steps != _aimSteps.Value) _aimSteps.Value = steps;

            // Flip only once the mouse is clearly on the other side (dead zone), so a mouse straight above
            // or below the player does not make the sprite jitter. Written only when it changes.
            if (Mathf.Abs(AimDirection.x) >= _config.PlayerFacingDeadZone)
            {
                bool right = AimDirection.x > 0f;
                if (right != _facingRight.Value) _facingRight.Value = right;
            }
        }
    }
}
