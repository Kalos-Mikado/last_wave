using LastWave.Config;
using LastWave.Flow;
using LastWave.Network;
using LastWave.Player;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.UI
{
    /// <summary>
    /// Story 039 (Brief MVP feature 39): points the local player at downed friends. A downed ally outside the camera's view gets an
    /// arrow at the screen edge (tinted with the ally's slot colour, <see cref="GameConfig.PlayerColors"/>), the distance in metres
    /// and a bar with the time left before they die; one inside the view gets a down-pointing marker above their head with the same
    /// bar. IMGUI, local only, drawn while a room is running and the game is not over. Never drawn for the local player or for
    /// dead players. Every size, margin, colour and text is in <see cref="GameConfig"/> (DownedArrow* and DownedIcon* fields).
    /// </summary>
    public sealed class DownedAllyArrows : MonoBehaviour
    {
        /// <summary>Test aid (<c>--fake-downed</c>, set by ScreenshotOnArg): draw one synthetic downed ally at the far end of the map. Local only; false in a normal run.</summary>
        public static bool DebugFakeDowned;

        private static Texture2D _arrowTexture;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DebugFakeDowned = false;
            _arrowTexture = null;
        }

        private GameConfig _config;

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            _config = GameConfig.Instance;
            var network = NetworkManager.Singleton;
            var camera = Camera.main;
            if (_config == null || camera == null || network == null || !network.IsListening || GameOutcome.IsOver) return;

            var players = PlayerLife.All;
            for (int i = 0; i < players.Count; i++)
            {
                var player = players[i];
                if (player == null || !player.IsSpawned || player.IsOwner || !player.IsDowned) continue;
                Draw(camera, player.transform.position, _config.PlayerSlot(player.OwnerClientId), player.DownedRemaining);
            }

            if (DebugFakeDowned)
            {
                var map = MatchSetup.CurrentMap(_config);
                float left = _config.MapLeftEdgeX, right = left + _config.MapWidth(map);
                float x = camera.transform.position.x < (left + right) * 0.5f ? right : left;
                Draw(camera, new Vector3(x, camera.transform.position.y, 0f), 1, _config.DownedTimeoutSeconds * 0.6f);
            }
        }

        private void Draw(Camera camera, Vector3 world, int slot, float remaining)
        {
            float scale = UiSkin.Scale;
            Color color = _config.PlayerColors != null && _config.PlayerColors.Length > 0
                ? _config.PlayerColors[slot % _config.PlayerColors.Length] : Color.white;
            float fraction = Mathf.Clamp01(remaining / Mathf.Max(0.01f, _config.DownedTimeoutSeconds));

            Vector3 view = camera.WorldToViewportPoint(world);
            bool onScreen = view.x >= 0f && view.x <= 1f && view.y >= 0f && view.y <= 1f;

            float gap = _config.DownedArrowGap * scale;
            float barW = _config.DownedArrowBarSize.x * scale, barH = _config.DownedArrowBarSize.y * scale;
            bool showText = _config.DownedArrowShowDistance;
            float textH = showText ? _config.DownedArrowDistanceFontSize * scale * 1.3f : 0f;
            float textW = _config.DownedArrowTextWidth * scale;

            if (onScreen)
            {
                // Marker above the head: its bottom sits DownedIconOffsetY above the ally; the bar goes just under the marker.
                Vector3 head = camera.WorldToScreenPoint(world + Vector3.up * _config.DownedIconOffsetY);
                float size = _config.DownedIconSize * scale;
                var center = new Vector2(head.x, Screen.height - head.y - size * 0.5f);
                DrawArrow(center, size, 90f, color);
                DrawBar(new Vector2(center.x, center.y + size * 0.5f + gap + barH * 0.5f), barW, barH, fraction);
                return;
            }

            // Off screen: put the stack (arrow, text, bar) on the screen edge toward the ally.
            float arrow = _config.DownedArrowSize * scale;
            float below = gap + (showText ? textH + gap : 0f) + barH;     // stack height under the arrow's centre line
            float halfW = Mathf.Max(arrow, barW, showText ? textW : 0f) * 0.5f;
            var m = _config.DownedArrowEdgeMargin * scale;
            var area = Rect.MinMaxRect(m.x + halfW, m.y + arrow * 0.5f, Screen.width - m.z - halfW, Screen.height - m.w - below - arrow * 0.5f);
            if (area.width < 1f || area.height < 1f) return;

            Vector3 target = camera.WorldToScreenPoint(world);
            var mid = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            var dir = new Vector2(target.x - mid.x, (Screen.height - target.y) - mid.y);
            if (dir.sqrMagnitude < 1f) dir = Vector2.right;
            // Scale the direction from the screen centre until it touches the (inset) edge rectangle.
            float t = Mathf.Min(Mathf.Abs(dir.x) < 0.001f ? float.MaxValue : (area.width * 0.5f) / Mathf.Abs(dir.x),
                                Mathf.Abs(dir.y) < 0.001f ? float.MaxValue : (area.height * 0.5f) / Mathf.Abs(dir.y));
            var anchor = area.center + dir * t;
            anchor.x = Mathf.Clamp(anchor.x, area.xMin, area.xMax);
            anchor.y = Mathf.Clamp(anchor.y, area.yMin, area.yMax);

            DrawArrow(anchor, arrow, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg, color);
            float y = anchor.y + arrow * 0.5f + gap;
            if (showText)
            {
                float metres = Vector2.Distance(world, camera.transform.position) / Mathf.Max(0.01f, _config.DownedArrowUnitsPerMetre);
                UiSkin.Label(new Rect(anchor.x - textW * 0.5f, y, textW, textH),
                    string.Format(_config.DownedArrowDistanceFormat, Mathf.RoundToInt(metres)),
                    _config.DownedArrowDistanceFontSize, TextAnchor.UpperCenter, _config.DownedArrowTextColor, FontStyle.Bold);
                y += textH + gap;
            }
            DrawBar(new Vector2(anchor.x, y + barH * 0.5f), barW, barH, fraction);
        }

        // Arrow pointing along angleDegrees (0 = right, 90 = down; screen space, y down), centred on a screen point.
        private void DrawArrow(Vector2 center, float size, float angleDegrees, Color color)
        {
            var saved = GUI.matrix;
            var previous = GUI.color;
            GUIUtility.RotateAroundPivot(angleDegrees, center);
            GUI.color = color;
            GUI.DrawTexture(new Rect(center.x - size * 0.5f, center.y - size * 0.5f, size, size), ArrowTexture(), ScaleMode.StretchToFill, true);
            GUI.color = previous;
            GUI.matrix = saved;
        }

        private void DrawBar(Vector2 center, float width, float height, float fraction)
        {
            var back = new Rect(center.x - width * 0.5f, center.y - height * 0.5f, width, height);
            Fill(back, _config.DownedArrowBarBackColor);
            var fill = fraction < _config.DownedArrowBarLowFraction ? _config.DownedArrowBarLowColor : _config.DownedArrowBarFillColor;
            Fill(new Rect(back.x, back.y, back.width * fraction, back.height), fill);
        }

        private static void Fill(Rect rect, Color color)
        {
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, 0f);
        }

        // Placeholder art: a white triangle with a white outline-free body pointing right, built once (anti-aliased by 4x4 sampling).
        private static Texture2D ArrowTexture()
        {
            if (_arrowTexture != null) return _arrowTexture;
            const int n = 64;
            _arrowTexture = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int hit = 0;
                    for (int sy = 0; sy < 4; sy++)
                        for (int sx = 0; sx < 4; sx++)
                        {
                            float u = (x + (sx + 0.5f) / 4f) / n, v = (y + (sy + 0.5f) / 4f) / n;
                            // Triangle: base on the left (u 0.1), tip on the right (u 0.95), centred vertically.
                            float half = 0.4f * Mathf.Clamp01((0.95f - u) / 0.85f);
                            if (u >= 0.1f && u <= 0.95f && Mathf.Abs(v - 0.5f) <= half) hit++;
                        }
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(hit * 255 / 16));
                }
            }
            _arrowTexture.SetPixels32(px);
            _arrowTexture.Apply(false, true);
            return _arrowTexture;
        }
    }
}
