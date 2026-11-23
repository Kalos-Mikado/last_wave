using LastWave.Base;
using LastWave.Config;
using LastWave.Defences;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LastWave.Player
{
    /// <summary>
    /// The one place for the interact key (E): holding it revives a downed friend (brief MVP feature 5) or
    /// repairs the damaged city wall (feature 4, story 048). When both are in range, REVIVE WINS: a downed friend is more
    /// urgent than the base, and the revive timer would otherwise never get a chance to finish.
    /// The owner only tells the server "I am / am not interacting"; the server re-checks everything every
    /// frame with its own copy of the positions (reviver standing, friend downed and in range, or base in
    /// range), so a player pushed out of range, downed or killed simply stops.
    /// While interacting the owner cannot move or shoot (PlayerMovement and PlayerShooting read
    /// <see cref="IsInteractingLocal"/>; the server also refuses shots while <see cref="IsInteractingOnServer"/>).
    /// A downed or dead player cannot interact at all.
    /// </summary>
    /// <example>
    /// Stand within the revive range of a downed friend in the Game scene and hold E for the revive time,
    /// or stand within the repair range of the damaged base and hold E.
    /// </example>
    [DefaultExecutionOrder(-50)] // before PlayerMovement, PlayerShooting and PlayerLife read the state this frame
    public sealed class PlayerRepair : NetworkBehaviour
    {
        private static readonly System.Collections.Generic.List<PlayerRepair> AllRepairers = new System.Collections.Generic.List<PlayerRepair>();

        // Domain reload is off in the editor: statics survive Stop/Play.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => AllRepairers.Clear();

        private BaseHealth _base;
        private PlayerLife _life;
        private PlayerUpgrades _upgrades;
        private bool _requested; // server: what the owner last reported

        // Story 013: the server's verdict "this player is reviving or repairing right now", for the animation on every machine.
        private readonly NetworkVariable<bool> _interactingSynced = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        /// <summary>True on every machine while the server has this player reviving a friend or repairing the base. Drives the repair animation.</summary>
        public bool IsInteractingSynced => _interactingSynced.Value;

        /// <summary>Owner only: true while E is held and there is a downed friend to revive or a damaged base to repair in range. Blocks moving and shooting.</summary>
        public bool IsInteractingLocal { get; private set; }

        /// <summary>
        /// Server only: true while the owner reports interacting AND the server's copy shows the player standing
        /// with something to revive or repair in range. The server refuses shots while this is true.
        /// </summary>
        public bool IsInteractingOnServer =>
            IsServer && _requested && IsStandingOrUnknown() && (FindReviveTarget() != null || CanRepairOnServer());

        /// <summary>
        /// Story 017, for the E prompt: true while this player is standing with a downed friend in revive range or the
        /// damaged base in repair range, on this machine's copy of the positions (the same test the owner uses for E).
        /// </summary>
        public bool HasInteractTarget =>
            IsStandingOrUnknown() && (FindReviveTarget() != null || CanRepairOnServer());

        /// <summary>
        /// Story 017, for the hand or wrench icon: true when a downed friend is in revive range on this machine's copy of
        /// the positions. While <see cref="IsInteractingSynced"/> this means reviving (revive wins over repair), else repairing.
        /// </summary>
        public bool IsRevivingShown => FindReviveTarget() != null;

        /// <summary>Clears the interact state.</summary>
        public override void OnNetworkSpawn()
        {
            _life = GetComponent<PlayerLife>();
            _upgrades = GetComponent<PlayerUpgrades>();
            _requested = false;
            IsInteractingLocal = false;
            if (!AllRepairers.Contains(this)) AllRepairers.Add(this);
        }

        /// <summary>Clears the interact state.</summary>
        public override void OnNetworkDespawn()
        {
            AllRepairers.Remove(this);
            _requested = false;
            IsInteractingLocal = false;
        }

        /// <summary>
        /// Interact report, sent by the owner when it starts or stops interacting and run on the server.
        /// The server never trusts it for range or state: that is checked every frame in <c>Update</c>.
        /// </summary>
        /// <param name="interacting">True when the owner holds E with something to revive or repair in range.</param>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void SetInteractingRpc(bool interacting)
        {
            _requested = interacting;
        }

        private void Update()
        {
            if (!IsSpawned) return;

            // The base only exists in the Game scene (players also walk in the Menu scene).
            if (_base == null) _base = FindFirstObjectByType<BaseHealth>();

            if (IsOwner) UpdateOwner();
            if (IsServer)
            {
                bool active = false;
                if (_requested && IsStandingOrUnknown())
                {
                    var target = ResolveTarget();
                    if (target is PlayerLife friend)
                    {
                        // Revive wins over repair. Story 012: the reviver's revive speed shortens the hold (time counts faster).
                        // Story 037: friends reviving the same player together each add a share of the group's speed.
                        LastWave.Flow.MatchStats.ServerNoteReviver(friend.OwnerClientId, OwnerClientId); // story 041: credit
                        friend.ServerHoldRevive(Time.deltaTime * (_upgrades != null ? _upgrades.ReviveSpeedMultiplier : 1f) * GroupShare(target));
                        active = true;
                    }
                    else if (target is Defence defence)
                    {
                        // Story 049: the nearest damaged slot defence in range (a damaged wall further away does not take E from it).
                        defence.ServerRepair(_upgrades != null ? _upgrades.RepairPerSecond : GameConfig.Instance.RepairPerSecond, Time.deltaTime);
                        active = true;
                    }
                    else if (target is BaseHealth wall)
                    {
                        // Story 037: players repairing the wall together each add a share of the group's speed.
                        int wallBefore = wall.Health; // story 041: whole points restored are credited to this player
                        wall.Repair(_upgrades != null ? _upgrades.RepairPerSecond : GameConfig.Instance.RepairPerSecond, Time.deltaTime * GroupShare(target));
                        LastWave.Flow.MatchStats.ServerAddRepaired(OwnerClientId, wall.Health - wallBefore);
                        active = wall.NeedsRepair; // same test as IsInteractingOnServer
                    }
                }
                if (_interactingSynced.Value != active) _interactingSynced.Value = active; // story 013
            }
        }

        private void UpdateOwner()
        {
            var keyboard = Keyboard.current;
            // Story 024: a zero input while the pause menu or Setting screen is open (a repair in progress stops).
            bool held = keyboard != null && !UI.PauseMenu.GameplayBlocked && keyboard[GameConfig.Instance.RepairKey].isPressed;
            bool interacting = held && HasInteractTarget;
            if (interacting == IsInteractingLocal) return;

            IsInteractingLocal = interacting;
            SetInteractingRpc(interacting);
        }

        // What this player's E acts on right now, on this machine's copy of the positions: a downed friend (revive wins), else the
        // nearest damaged slot defence (unless a damaged wall is nearer), else the wall in range, else nothing.
        private object ResolveTarget()
        {
            var friend = FindReviveTarget();
            if (friend != null) return friend;
            if (FindRepairableDefence() is Defence defence && (!WallRepairable() || defence.DistanceTo(transform.position) <= _base.DistanceTo(transform.position))) return defence;
            if (_base != null && InRange()) return _base;
            return null;
        }

        // Story 037, server: this player's share of the group's speed on <target>: the players holding E on the same target
        // right now (this one included) are counted and GameConfig.GroupHelpShare turns that into a multiplier.
        private float GroupShare(object target)
        {
            int helpers = 0;
            for (int i = 0; i < AllRepairers.Count; i++)
            {
                var other = AllRepairers[i];
                if (other == null || !other.IsSpawned || !other._requested || !other.IsStandingOrUnknown()) continue;
                if (ReferenceEquals(other.ResolveTarget(), target)) helpers++;
            }
            return GameConfig.Instance.GroupHelpShare(Mathf.Max(1, helpers));
        }

        private bool IsStandingOrUnknown()
        {
            return _life == null || _life.IsStanding;
        }

        private bool CanRepairOnServer()
        {
            return WallRepairable() || FindRepairableDefence() != null;
        }

        private bool WallRepairable()
        {
            return _base != null && _base.NeedsRepair && InRange();
        }

        // Story 049: the nearest damaged slot turret or barricade within the repair range, or null.
        private Defence FindRepairableDefence()
        {
            float range = GameConfig.Instance.RepairRange;
            Defence best = null;
            float bestDistance = range;
            var all = Defence.All;
            for (int i = 0; i < all.Count; i++)
            {
                var defence = all[i];
                if (defence == null || !defence.IsSpawned || !defence.NeedsRepair) continue;
                float distance = defence.DistanceTo(transform.position);
                if (distance > bestDistance) continue;
                bestDistance = distance;
                best = defence;
            }
            return best;
        }

        private bool InRange()
        {
            // Story 048: any point along the wall counts: the range is to the wall's nearest point.
            return _base.DistanceTo(transform.position) <= GameConfig.Instance.RepairRange;
        }

        // The nearest OTHER downed player within the revive range, or null. Uses this machine's copy of the
        // positions: the server's copy decides, the owner's copy only decides whether to stand still.
        private PlayerLife FindReviveTarget()
        {
            float range = GameConfig.Instance.ReviveRange;
            PlayerLife best = null;
            float bestSqr = float.MaxValue;
            foreach (var other in PlayerLife.All)
            {
                if (other == _life || !other.IsDowned) continue;
                if (!BaseRules.IsInRange(transform.position, other.transform.position, range)) continue;
                float sqr = ((Vector2)other.transform.position - (Vector2)transform.position).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = other;
                }
            }
            return best;
        }
    }
}
