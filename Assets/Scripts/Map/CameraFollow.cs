using LastWave.Config;
using LastWave.Network;
using LastWave.Player;
using UnityEngine;

namespace LastWave.Map
{
    /// <summary>
    /// Story 047 (Brief MVP feature 47): the main camera follows THIS machine's player horizontally with smooth damping
    /// (<see cref="GameConfig.CameraSmoothSeconds"/>); the vertical position stays where the scene put it. The view is clamped so
    /// it never shows beyond the map's left or right edge (a view wider than the map is centred). A downed or dead player's body is
    /// still followed. Before the local player exists the camera sits at the left end; when it first appears the camera snaps to it.
    /// Every machine has its own camera. On the camera object of the Game scene (built by LastWaveSetup).
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class CameraFollow : MonoBehaviour
    {
        /// <summary>Test aid (<c>--camera-x</c>): when 0 to 1, the camera is held at that fraction of the map width instead of following. -1 = off.</summary>
        public static float DebugCameraFraction = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DebugCameraFraction = -1f; // domain reload is off in the editor
        }

        private Camera _camera;
        private PlayerLife _local;
        private float _velocity;
        private bool _hadPlayer;

        private void Awake()
        {
            _camera = GetComponent<Camera>();
        }

        private void LateUpdate()
        {
            var config = GameConfig.Instance;
            if (config == null || _camera == null) return;
            var map = MatchSetup.CurrentMap(config);
            float left = config.MapLeftEdgeX;
            float width = config.MapWidth(map);
            float halfView = _camera.orthographicSize * _camera.aspect;
            float min = left + halfView, max = left + width - halfView;

            float target;
            bool snap = false;
            if (DebugCameraFraction >= 0f)
            {
                target = left + Mathf.Clamp01(DebugCameraFraction) * width;
                snap = true;
            }
            else
            {
                var player = FindLocal();
                if (player == null)
                {
                    target = min; // before the local player exists: the left end
                    snap = true;
                    _hadPlayer = false;
                }
                else
                {
                    target = player.transform.position.x;
                    if (!_hadPlayer) snap = true; // first sight of the player: jump to it
                    _hadPlayer = true;
                }
            }
            target = min > max ? left + width * 0.5f : Mathf.Clamp(target, min, max);

            var position = transform.position;
            if (snap || config.CameraSmoothSeconds <= 0f)
            {
                position.x = target;
                _velocity = 0f;
            }
            else
            {
                position.x = Mathf.Clamp(Mathf.SmoothDamp(position.x, target, ref _velocity, config.CameraSmoothSeconds), Mathf.Min(min, max), Mathf.Max(min, max));
                if (min > max) position.x = target;
            }
            transform.position = position;
        }

        // The spawned player object this machine owns (cached; players are few).
        private PlayerLife FindLocal()
        {
            if (_local != null && _local.IsSpawned && _local.IsOwner) return _local;
            _local = null;
            var all = PlayerLife.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && all[i].IsSpawned && all[i].IsOwner) return all[i];
            }
            return null;
        }
    }
}
