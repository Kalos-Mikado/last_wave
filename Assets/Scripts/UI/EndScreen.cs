using System.Collections.Generic;
using LastWave.Config;
using LastWave.Enemies;
using LastWave.Flow;
using LastWave.Network;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.UI
{
    /// <summary>
    /// Remembers the screen rectangles of IMGUI controls so gameplay code can tell that the mouse is over one
    /// (the Input System knows nothing about IMGUI). IMGUI code calls <see cref="Register"/> every repaint;
    /// <c>PlayerShooting</c> calls <see cref="IsPointerOver"/> from <c>Update</c>, which sees the rectangles
    /// registered during the previous frame's <c>OnGUI</c>. Rectangles older than one frame are ignored.
    /// </summary>
    public static class UiPointerBlock
    {
        private static readonly List<Rect> Rects = new List<Rect>();
        private static int _frame = -1;

        /// <summary>Adds a rectangle for this frame. Call from <c>OnGUI</c> on a repaint, in IMGUI coordinates (origin top-left).</summary>
        /// <param name="guiRect">The rectangle in IMGUI screen coordinates.</param>
        public static void Register(Rect guiRect)
        {
            if (_frame != Time.frameCount)
            {
                Rects.Clear();
                _frame = Time.frameCount;
            }
            Rects.Add(guiRect);
        }

        /// <summary>True when the pointer is inside a rectangle registered in the current or previous frame.</summary>
        /// <param name="screenPosition">Pointer position as the Input System reports it (origin bottom-left).</param>
        public static bool IsPointerOver(Vector2 screenPosition)
        {
            if (Time.frameCount - _frame > 1) return false;
            var gui = new Vector2(screenPosition.x, Screen.height - screenPosition.y);
            foreach (var rect in Rects)
            {
                if (rect.Contains(gui)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// The win and lose screens (brief MVP feature 7), drawn in IMGUI on every machine while
    /// <see cref="GameOutcome.Result"/> is not None: a full-screen dim, the VICTORY or DEFEAT banner (story 018) centred,
    /// the cause under it on a loss, a Restart button for the host only (everyone else sees a waiting text) and a Back
    /// to menu button for everyone, both <see cref="UiSkin.Button"/> art buttons. The banner, cause and buttons are
    /// stacked and centred on the screen. It draws above every other IMGUI (lowest GUI depth). Pictures, texts, sizes
    /// (reference pixels, see <see cref="UiSkin.Scale"/>) and colours come from <see cref="GameConfig"/>. It holds no
    /// game state: it only reads <see cref="GameOutcome"/> and asks it to restart.
    /// </summary>
    /// <example>
    /// Scene object in the Game scene (added by <c>LastWaveSetup.Run</c>); nothing to configure.
    /// </example>
    public sealed class EndScreen : MonoBehaviour
    {
        // IMGUI draws the LOWEST depth last, so it is on top; the other scripts keep the default 0.
        private const int GuiDepth = -1000;

        private RoomService _room;
        private WaveManager _waves;

        // Story 045: the Endless loss lines, built once per game over (not per OnGUI call). Reached comes from the synced level on every
        // machine; best / new record only on the host, whose PlayerPrefs hold the record.
        private bool _endlessCached;
        private int _cachedReached;
        private string _reachedText, _bestText;
        private bool _newRecord;

        private void BuildEndlessLines(GameConfig config, bool isHost, int reached)
        {
            _endlessCached = true;
            _cachedReached = reached;
            _reachedText = FormatLine(config.EndReachedFormat, reached);
            _bestText = null;
            _newRecord = false;
            if (!isHost) return; // clients do not see a best: the record is saved on the host's machine only
            string key = string.Format(config.EndlessBestKeyFormat, MatchSetup.CurrentDifficulty(config).DisplayName);
            int best = PlayerPrefs.GetInt(key, 0);
            if (reached > best)
            {
                best = reached;
                _newRecord = true;
                PlayerPrefs.SetInt(key, best);
                PlayerPrefs.Save();
            }
            _bestText = FormatLine(config.EndBestFormat, best);
        }

        private static string FormatLine(string format, int value)
        {
            try { return string.Format(format, value); }
            catch (System.FormatException) { return format; }
        }

        private void OnGUI()
        {
            var outcome = GameOutcome.Current;
            if (outcome == null || outcome.Result == GameResult.None) { _endlessCached = false; return; }

            GUI.depth = GuiDepth; // every OnGUI call, layout and repaint alike
            var config = GameConfig.Instance;

            var network = NetworkManager.Singleton;
            bool online = network != null && network.IsListening;
            bool isHost = !online || network.IsServer; // offline = debug preview, shown as the host sees it
            if (_room == null && network != null) _room = network.GetComponent<RoomService>();
            bool busy = _room != null && _room.State == RoomState.Busy; // leaving: no second click

            bool win = outcome.Result == GameResult.Win;

            // Story 045: Endless has no win; a loss also shows the level reached (and, on the host, the best and a new record).
            if (_waves == null) _waves = FindFirstObjectByType<WaveManager>();
            bool endlessLoss = !win && _waves != null && _waves.IsEndless;
            if (endlessLoss && (!_endlessCached || _cachedReached != _waves.CurrentWave)) BuildEndlessLines(config, isHost, _waves.CurrentWave);
            int endlessLines = !endlessLoss ? 0 : 1 + (isHost ? 1 : 0) + (_newRecord ? 1 : 0);
            bool repaint = Event.current.type == EventType.Repaint;
            if (repaint)
            {
                var previousColor = GUI.color;
                GUI.color = config.EndDimColor;
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = previousColor;
            }

            // Layout in screen pixels from reference-pixel config. The match summary (story 041) sits between the banner / cause
            // and the buttons; when the whole stack would be taller than the screen, everything is shrunk by `fit`.
            var rows = MatchStats.Current != null ? MatchStats.Current.Rows : null;
            int rowCount = rows != null ? rows.Count : 0;
            var awards = rowCount > 0 ? MatchStats.BuildAwardLines(rows, config) : null;
            int awardCount = awards != null ? awards.Count : 0;

            float refGap = config.EndSpacing;
            float refCause = win ? 0f : config.EndCauseFontSize * 1.5f + refGap;
            float refInfo = config.EndInfoFontSize * 1.6f;
            float refEndless = endlessLines * refInfo + (endlessLines > 0 ? refGap : 0f);
            float refRestart = isHost ? config.EndButtonSize.y : refInfo;
            float refTable = rowCount > 0
                ? config.EndTableRowHeight * (1 + rowCount) + (awardCount > 0 ? refGap * 0.5f + awardCount * config.EndAwardLineHeight : 0f) + refGap
                : 0f;
            float refTotal = config.EndBannerHeight + refGap + refCause + refEndless + refTable + refRestart + refGap + config.EndButtonSize.y;
            float fit = Mathf.Min(1f, Screen.height * config.EndMaxStackFraction / (refTotal * UiSkin.Scale));
            int FontPx(int size) => Mathf.Max(1, Mathf.RoundToInt(size * fit));

            float s = UiSkin.Scale * fit;
            var banner = UiSkin.Trimmed(win ? config.EndWinBannerTexture : config.EndLoseBannerTexture);
            float bannerHeight = config.EndBannerHeight * s;
            float bannerWidth = bannerHeight * banner.width / banner.height;
            float gap = refGap * s;
            float causeLine = config.EndCauseFontSize * 1.5f * s;
            float causeHeight = win ? 0f : causeLine + gap;
            float infoHeight = refInfo * s;
            Vector2 button = config.EndButtonSize * s;
            float restartHeight = isHost ? button.y : infoHeight;
            float total = refTotal * s;
            float y = (Screen.height - total) * 0.5f;
            float centerX = Screen.width * 0.5f;

            if (repaint) GUI.DrawTexture(new Rect(centerX - bannerWidth * 0.5f, y, bannerWidth, bannerHeight), banner, ScaleMode.ScaleToFit);
            y += bannerHeight + gap;

            if (!win)
            {
                string cause = outcome.Result == GameResult.LoseBase ? config.LoseBaseText : config.LoseEveryoneText;
                UiSkin.Label(new Rect(0f, y, Screen.width, causeLine), cause, FontPx(config.EndCauseFontSize), TextAnchor.MiddleCenter,
                    config.EndTextColor, FontStyle.Bold);
                y += causeHeight;
            }

            if (endlessLines > 0)
            {
                float line = refInfo * s;
                UiSkin.Label(new Rect(0f, y, Screen.width, line), _reachedText, FontPx(config.EndInfoFontSize), TextAnchor.MiddleCenter,
                    config.EndTextColor, FontStyle.Bold);
                y += line;
                if (_bestText != null)
                {
                    UiSkin.Label(new Rect(0f, y, Screen.width, line), _bestText, FontPx(config.EndInfoFontSize), TextAnchor.MiddleCenter, config.EndTextColor);
                    y += line;
                }
                if (_newRecord)
                {
                    UiSkin.Label(new Rect(0f, y, Screen.width, line), config.EndNewRecordText, FontPx(config.EndInfoFontSize), TextAnchor.MiddleCenter,
                        config.EndAwardColor, FontStyle.Bold);
                    y += line;
                }
                y += gap;
            }

            if (rowCount > 0)
            {
                DrawSummary(config, rows, awards, centerX, y, s, FontPx);
                y += refTable * s;
            }

            if (busy)
            {
                // Leaving the room: the room service's text ("Leaving...").
                UiSkin.Label(new Rect(0f, y, Screen.width, infoHeight), _room.Message, FontPx(config.EndInfoFontSize), TextAnchor.MiddleCenter,
                    config.EndTextColor);
            }
            else
            {
                if (isHost)
                {
                    if (UiSkin.Button(new Rect(centerX - button.x * 0.5f, y, button.x, button.y), config.RestartButtonText, FontPx(config.EndButtonFontSize)))
                    {
                        outcome.ServerRestart();
                    }
                }
                else
                {
                    UiSkin.Label(new Rect(0f, y, Screen.width, infoHeight), config.WaitingForHostText, FontPx(config.EndInfoFontSize),
                        TextAnchor.MiddleCenter, config.EndTextColor);
                }
                y += restartHeight + gap;

                if (UiSkin.Button(new Rect(centerX - button.x * 0.5f, y, button.x, button.y), config.BackToMenuButtonText, FontPx(config.EndButtonFontSize)))
                {
                    if (_room != null && _room.State == RoomState.InRoom) _room.LeaveRoom();
                }
            }

            // A click sponge drawn last: IMGUI gives a click to the first control under it in code order, so the
            // real buttons above win and every other click is swallowed instead of reaching IMGUI below.
            GUI.Button(new Rect(0f, 0f, Screen.width, Screen.height), GUIContent.none, GUIStyle.none);
        }

        // Story 041: header row, one row per player (name tinted with the player's slot colour) and the award lines under the table.
        private static void DrawSummary(GameConfig config, IReadOnlyList<PlayerMatchStats> rows, List<string> awards, float centerX, float top,
            float s, System.Func<int, int> font)
        {
            bool repaint = Event.current.type == EventType.Repaint;
            float width = config.EndTableWidth * s;
            float x = centerX - width * 0.5f + config.EndTableOffset.x * s;
            float y = top + config.EndTableOffset.y * s;
            float rowHeight = config.EndTableRowHeight * s;
            float nameWidth = Mathf.Min(config.EndTableNameWidth, config.EndTableWidth * 0.6f) * s;
            float numberWidth = (width - nameWidth) / 5f;
            float pad = rowHeight * 0.25f;
            int fontSize = font(config.EndTableFontSize);

            string[] headers = { config.SummaryKillsHeader, config.SummaryDamageHeader, config.SummaryRepairedHeader, config.SummaryRevivesHeader, config.SummaryDownsHeader };
            DrawRowBackground(repaint, new Rect(x, y, width, rowHeight), config.EndTableHeaderBackColor);
            UiSkin.Label(new Rect(x + pad, y, nameWidth - pad, rowHeight), config.SummaryPlayerHeader, fontSize, TextAnchor.MiddleLeft,
                config.EndTableHeaderColor, FontStyle.Bold);
            for (int c = 0; c < headers.Length; c++)
            {
                UiSkin.Label(new Rect(x + nameWidth + numberWidth * c, y, numberWidth, rowHeight), headers[c], fontSize, TextAnchor.MiddleCenter,
                    config.EndTableHeaderColor, FontStyle.Bold);
            }
            y += rowHeight;

            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                DrawRowBackground(repaint, new Rect(x, y, width, rowHeight), config.EndTableRowBackColor);
                int slot = config.PlayerSlot(r.ClientId);
                Color nameColor = config.PlayerColors != null && config.PlayerColors.Length > 0
                    ? config.PlayerColors[slot % config.PlayerColors.Length] : Color.white;
                UiSkin.Label(new Rect(x + pad, y, nameWidth - pad, rowHeight), MatchStats.PlayerName(config, r.ClientId), fontSize,
                    TextAnchor.MiddleLeft, nameColor, FontStyle.Bold);
                int[] values = { r.Kills, r.Damage, r.Repaired, r.Revives, r.Downs };
                for (int c = 0; c < values.Length; c++)
                {
                    UiSkin.Label(new Rect(x + nameWidth + numberWidth * c, y, numberWidth, rowHeight), values[c].ToString(), fontSize,
                        TextAnchor.MiddleCenter, config.EndTableNumberColor);
                }
                y += rowHeight;
            }

            if (awards == null || awards.Count == 0) return;
            y += config.EndSpacing * 0.5f * s;
            for (int i = 0; i < awards.Count; i++)
            {
                UiSkin.Label(new Rect(x, y, width, config.EndAwardLineHeight * s), awards[i], font(config.EndAwardFontSize), TextAnchor.MiddleCenter,
                    config.EndAwardColor, FontStyle.Bold);
                y += config.EndAwardLineHeight * s;
            }
        }

        private static void DrawRowBackground(bool repaint, Rect rect, Color color)
        {
            if (!repaint) return;
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
