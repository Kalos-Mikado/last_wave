using LastWave.Config;
using LastWave.Enemies;
using LastWave.Flow;
using LastWave.Network;
using LastWave.Player;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.UI
{
    /// <summary>
    /// Story 047 (Brief MVP feature 47): a strip along the top-left of the screen showing the WHOLE map width: the city wall (a blue band at the left end), every
    /// player as a dot in that slot's colour (<see cref="GameConfig.PlayerColors"/>), enemies as small red dots, mini-bosses and the
    /// boss as larger dots, and a frame for what the camera sees. IMGUI, fixed on screen (does not move with the camera); drawn
    /// only while a room is running and the game is not over. Every number and colour is in <see cref="GameConfig"/> (Minimap*
    /// fields). It sits left of the centred wave label so it never covers it or the boss bars; its width shrinks on a narrow
    /// screen. World Y is squeezed into the strip over the camera's view height.
    /// </summary>
    public sealed class Minimap : MonoBehaviour
    {
        private GameConfig _config;
        private Rect _inner;     // the drawable area inside the border, screen pixels
        private float _left, _mapWidth, _yMin, _viewHeight;

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            _config = GameConfig.Instance;
            var network = NetworkManager.Singleton;
            var camera = Camera.main;
            if (_config == null || camera == null || network == null || !network.IsListening || GameOutcome.IsOver) return;

            float scale = UiSkin.Scale;
            float refWidth = Screen.width / scale;
            // Keep clear of the centred wave plate (and the gap on both sides of the strip).
            float maxWidth = refWidth * 0.5f - _config.HudWavePlateSize.x * 0.5f - 2f * _config.MinimapPosition.x;
            float width = Mathf.Min(_config.MinimapSize.x, maxWidth);
            if (width < 1f) return;
            var strip = new Rect(_config.MinimapPosition.x * scale, _config.MinimapPosition.y * scale, width * scale, _config.MinimapSize.y * scale);
            float border = _config.MinimapBorderThickness * scale;

            Fill(strip, _config.MinimapBackColor);
            Fill(new Rect(strip.x, strip.y, strip.width, border), _config.MinimapBorderColor);
            Fill(new Rect(strip.x, strip.yMax - border, strip.width, border), _config.MinimapBorderColor);
            Fill(new Rect(strip.x, strip.y, border, strip.height), _config.MinimapBorderColor);
            Fill(new Rect(strip.xMax - border, strip.y, border, strip.height), _config.MinimapBorderColor);

            _inner = new Rect(strip.x + border, strip.y + border, strip.width - 2f * border, strip.height - 2f * border);
            var map = MatchSetup.CurrentMap(_config);
            _left = _config.MapLeftEdgeX;
            _mapWidth = _config.MapWidth(map);
            _viewHeight = camera.orthographicSize * 2f;
            _yMin = camera.transform.position.y - camera.orthographicSize;

            // Story 048: the city wall, a thick vertical band from the map's left edge to the wall's front face, full strip height
            // (at least MinimapBaseSize.x wide so it stays visible on a wide map).
            float wallX0 = MapX(_left), wallX1 = Mathf.Max(MapX(_config.WallFrontWorldX), wallX0 + _config.MinimapBaseSize.x * scale);
            Fill(new Rect(wallX0, _inner.y, Mathf.Min(wallX1, _inner.xMax) - wallX0, _inner.height), _config.MinimapBaseColor);

            // Enemies first, then bosses over them, then players over everything.
            var enemies = Enemy.All;
            float enemySize = _config.MinimapEnemyDotSize * scale;
            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.Died || enemy.Kind.IsBoss()) continue;
                Dot(enemy.transform.position, Vector2.one * enemySize, _config.MinimapEnemyColor);
            }
            float bossSize = _config.MinimapBossDotSize * scale;
            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.Died || !enemy.Kind.IsBoss()) continue;
                Dot(enemy.transform.position, Vector2.one * bossSize, _config.MinimapBossColor);
            }
            var players = PlayerLife.All;
            float playerSize = _config.MinimapPlayerDotSize * scale;
            for (int i = 0; i < players.Count; i++)
            {
                var player = players[i];
                if (player == null || !player.IsSpawned) continue;
                int slot = _config.PlayerSlot(player.OwnerClientId);
                Color color = _config.PlayerColors != null && _config.PlayerColors.Length > 0
                    ? _config.PlayerColors[slot % _config.PlayerColors.Length] : Color.white;
                if (!player.IsStanding) color.a *= _config.MinimapDownedPlayerAlpha;
                Dot(player.transform.position, Vector2.one * playerSize, color);
            }

            // The camera's view as an outlined frame across the strip's full height.
            float halfView = camera.orthographicSize * camera.aspect;
            float x0 = Mathf.Clamp(MapX(camera.transform.position.x - halfView), _inner.xMin, _inner.xMax);
            float x1 = Mathf.Clamp(MapX(camera.transform.position.x + halfView), _inner.xMin, _inner.xMax);
            float line = Mathf.Max(1f, _config.MinimapViewFrameThickness * scale);
            var frame = new Rect(x0, _inner.y, Mathf.Max(line, x1 - x0), _inner.height);
            var c = _config.MinimapViewFrameColor;
            Fill(new Rect(frame.x, frame.y, frame.width, line), c);
            Fill(new Rect(frame.x, frame.yMax - line, frame.width, line), c);
            Fill(new Rect(frame.x, frame.y, line, frame.height), c);
            Fill(new Rect(frame.xMax - line, frame.y, line, frame.height), c);
        }

        private float MapX(float worldX) => _inner.x + (worldX - _left) / _mapWidth * _inner.width;

        // A rectangle of the given screen size centred on a world point, kept inside the strip.
        private void Dot(Vector2 world, Vector2 size, Color color)
        {
            float x = Mathf.Clamp(MapX(world.x), _inner.xMin, _inner.xMax);
            float y = _inner.yMax - Mathf.Clamp01((world.y - _yMin) / _viewHeight) * _inner.height;
            Fill(new Rect(x - size.x * 0.5f, y - size.y * 0.5f, Mathf.Max(1f, size.x), Mathf.Max(1f, size.y)), color);
        }

        private static void Fill(Rect rect, Color color)
        {
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, 0f);
        }
    }
}
