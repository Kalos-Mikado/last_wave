using LastWave.Config;
using LastWave.Player;
using LastWave.UI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LastWave.Network
{
    /// <summary>
    /// IMGUI room menu: create room, join by code, lobby info, host-only Start, Leave, and the last error. Placed in
    /// both the Menu and Game scenes. Creates the NetworkManager from its prefab when none exists yet (NetworkManager
    /// keeps itself alive across scenes, so it is created only once).
    /// Story 016: while not in a room the menu picture covers the screen with the logo on its dark left side, and the
    /// rows sit in the art panel with art buttons (<see cref="UiSkin"/>); layout comes from <see cref="GameConfig"/>.
    /// Story 022: outside a room the panel shows one of the local <see cref="Page"/>s (Main Menu, room page, How to Play);
    /// the page is never networked. Being in a room resets it to the Main Menu, so leaving (or the room closing) lands
    /// there with the service's message, while a failed Create/Join stays on the room page.
    /// </summary>
    /// <example>
    /// Add to an empty GameObject and assign <c>NetworkManager.prefab</c> to the
    /// Network Manager Prefab field (done by <c>LastWaveSetup.Run</c>).
    /// </example>
    public sealed class RoomMenu : MonoBehaviour
    {
        private const int JoinCodeMaxLength = 16;

        /// <summary>Story 022: the pages shown while not in a room. Story 027 adds the Free Play screen.</summary>
        public enum Page
        {
            /// <summary>Play, How to Play, Setting, Quit.</summary>
            Main,
            /// <summary>Story 027: join page: room code, Join, Back (to Free Play). A joining client does not choose the difficulty.</summary>
            Room,
            /// <summary>Controls and goal, Back.</summary>
            HowToPlay,
            /// <summary>Story 027, story 050: difficulty, then Create room / Join room, Back (to the Main Menu).</summary>
            FreePlay,
        }

        [SerializeField] private RoomService _networkManagerPrefab;

        private RoomService _room;
        private string _codeInput = string.Empty;
        private Page _page = Page.Main;
        private string[] _howToPlayLines;   // HowToPlayLines with {0} filled; rebuilt only when the level count or config changes
        private string[] _howToPlaySource;
        private int _howToPlayLevels = -1;
        private bool _public;          // story 046: the Public checkbox on the Play page (off = private, as before)
        private bool _listRequested;    // story 046: the join page asked for the list once since it opened
        private Vector2 _listScroll;
        private int _rowsVersion = -1;  // story 046: ListVersion the row texts were built from
        private string[][] _rowTexts;   // per room: host, map, difficulty, mode, players
        private bool _samplePicks; // story 023 capture flag: cards with fake picks, no room

        // Story 027: the Free Play screen's difficulty, and the choice waiting to be sent to MatchSetup once the host is up.
        private int _freeDifficulty = -1;
        private int _freeMode = -1;            // story 045: MatchSetup.ModeRun / ModeEndless chosen on the Play page; -1 = not set yet
        private int _pendingMode;
        private string _lobbyModeText, _lobbyModeFormat;   // the lobby's "Mode" line, rebuilt only when the mode or the config text changes
        private int _lobbyMode = -1;
        private bool _pendingChoice;
        private int _pendingDifficulty;
        private string _lobbyMatchText;     // the lobby's "Difficulty" line, rebuilt only when the choice changes
        private int _lobbyDifficulty = -1;
        private string _lobbyMatchFormat;

        // Story 023: character-card pictures (first idle frame of each body sheet) and taken-by labels, built once, not per frame.
        private int _requestedIndex = -1;    // 2026-11-29: the character last asked for (one request per shown character)
        private int _viewIndex = -1;         // 2026-11-29: the character the carousel shows (-1 = not set yet: my pick or the first)
        private string[] _takenLabels;
        private string _takenFormat;
        private string[] _readyLabels;
        private string _readyFormat;
        private string _readyHint;          // the host's "Waiting for players: r/t ready", rebuilt only when the counts change
        private int _readyHintReady = -1, _readyHintTotal = -1;
        private string _readyHintFormat;
        private string[] _cardStatus;       // AC 6: per-card status line, rebuilt only when the picks change
        private bool _cardStatusDirty = true;
        private ulong _cardStatusFor;

        // Panel rows: laid out twice per event, first only measured (to size the panel), then drawn.
        private bool _measuring;
        private float _left, _top, _width, _cursor;

        private void OnEnable()
        {
            CharacterSelection.PicksChanged += MarkCardStatusDirty;
        }

        private void OnDisable()
        {
            CharacterSelection.PicksChanged -= MarkCardStatusDirty;
        }

        private void MarkCardStatusDirty()
        {
            _cardStatusDirty = true;
        }

        // Story 027: the host's Free Play choice goes to MatchSetup as soon as the room is up and before the
        // lobby's Start (StartGame loads the Game scene). A failed or refused start drops it.
        private void Update()
        {
            if (!_pendingChoice) return;
            if (_room.State == RoomState.Menu) { _pendingChoice = false; return; }
            if (_room.State != RoomState.InRoom) return;
            var setup = MatchSetup.Instance;
            if (setup == null || !setup.IsSpawned || !setup.IsServer) return;
            _pendingChoice = false;
            setup.ServerChooseDifficulty(_pendingDifficulty);
            setup.ServerChooseMode(_pendingMode);
        }

        private void Awake()
        {
            _room = NetworkManager.Singleton != null
                ? NetworkManager.Singleton.GetComponent<RoomService>()
                : Instantiate(_networkManagerPrefab);
        }

        /// <summary>Story 022: shows <paramref name="page"/> the next time the menu is drawn outside a room.</summary>
        /// <param name="page">The page to show.</param>
        public void ShowPage(Page page)
        {
            _page = page;
        }

        /// <summary>Story 023 capture help (<c>--page select</c>): draws the character cards with fake picks (card 1 selected by me and player 3, card 2 confirmed by player 2), no room needed. Layout check only.</summary>
        public void ShowSampleSelect()
        {
            _samplePicks = true;
        }

        private void OnGUI()
        {
            var config = GameConfig.Instance;
            if (_room.State == RoomState.InRoom) _page = Page.Main;

            // Story 007: in the Game scene, once in a room, the big panel shrinks to a corner strip. The Leave
            // button lives on the end screen. Outside a room (Menu state) the full panel stays, as before.
            bool inGame = SceneManager.GetActiveScene().name == config.GameSceneName;
            if (inGame && _room.State != RoomState.Menu)
            {
                DrawStrip(config);
                return;
            }

            // Story 016: the menu picture and logo only while not in a room; once in one the scene shows as before.
            if (_room.State != RoomState.InRoom && !_samplePicks) { _viewIndex = -1; _requestedIndex = -1; } // the next room starts on my pick again
            // 2026-11-29: the lobby (in a room, Menu scene) has its own picture, or the menu picture darkened, instead of an empty scene.
            if ((_room.State == RoomState.InRoom || _samplePicks) && Event.current.type == EventType.Repaint)
            {
                var previousColor = GUI.color;
                GUI.color = config.LobbyBackgroundTexture != null ? Color.white : config.LobbyBackgroundTint;
                DrawMenuBackground(config.LobbyBackgroundTexture != null ? config.LobbyBackgroundTexture : config.MenuBackgroundTexture);
                GUI.color = previousColor;
            }
            bool showLogo = _room.State != RoomState.InRoom;
            if (showLogo && Event.current.type == EventType.Repaint) DrawMenuBackground(config.MenuBackgroundTexture);

            float scale = UiSkin.Scale;
            var padding = config.MenuPanelPadding * scale;
            var origin = config.MenuPanelPosition * scale;
            bool inMenu = _room.State == RoomState.Menu;
            float panelWidth = (inMenu && _page == Page.HowToPlay ? config.HowToPlayPanelWidth
                : inMenu && _page == Page.FreePlay ? config.FreePlayPanelWidth
                : inMenu && _page == Page.Room ? config.PublicListPanelWidth
                : _room.State == RoomState.InRoom ? config.LobbyPanelWidth : config.MenuPanelWidth) * scale;
            _width = panelWidth - 2f * padding.x;

            _measuring = true;
            _cursor = 0f;
            DrawRows(config);
            float panelHeight = _cursor + 2f * padding.y;

            // 2026-11-29: the logo and the panel (or the lobby panel alone) are one block centred vertically on the left.
            var logo = UiSkin.ToScreen(config.MenuLogoRect);
            float logoBlock = showLogo ? logo.height + config.MenuLogoGap * scale : 0f;
            float top = config.MenuCenterVertically
                ? Mathf.Max(config.MenuEdgeMargin * scale, (Screen.height - logoBlock - panelHeight) * 0.5f)
                : origin.y - logoBlock;
            logo.y = top;
            if (showLogo && Event.current.type == EventType.Repaint)
                GUI.DrawTexture(logo, UiSkin.Trimmed(config.MenuLogoTexture), ScaleMode.ScaleToFit);

            // Story 022: the Setting screen covers the menu; its Back returns to the page underneath (the Main Menu).
            if (SettingsPanel.IsOpen) return;

            var panel = new Rect(origin.x, top + logoBlock, panelWidth, panelHeight);
            UiSkin.Panel(panel);

            _measuring = false;
            _cursor = 0f;
            _left = panel.x + padding.x;
            _top = panel.y + padding.y;
            DrawRows(config);

            // Story 023: the character cards sit beside the lobby panel, in the Menu scene while in a room.
            if (_room.State == RoomState.InRoom || _samplePicks) DrawCharacterSelect(config, CharacterSelection.Instance);
        }

        private void DrawRows(GameConfig config)
        {
            switch (_room.State)
            {
                case RoomState.Menu:
                    DrawPage(config);
                    if (_page == Page.HowToPlay) return; // the room message belongs to the menu pages, not the help text
                    break;

                case RoomState.Busy:
                    Label(config, "Please wait...", config.UiTextColor);
                    break;

                case RoomState.InRoom:
                    Label(config, "Room code (give it to your friends):", config.UiTextColor);
                    Field(config, _room.JoinCode ?? string.Empty); // a text field so the code can be copied
                    Label(config, $"Players: {_room.PlayerCount}/{config.MaxPlayers}", config.UiTextColor);
                    Label(config, LobbyMatchText(config), config.UiTextColor); // story 027: the host's difficulty
                    Label(config, LobbyModeText(config), config.UiTextColor); // story 045: the host's mode
                    // Story 023 AC 6: another player confirmed the character I had selected; shown until I pick again.
                    var lobbySelection = CharacterSelection.Instance;
                    if (lobbySelection != null && NetworkManager.Singleton != null && lobbySelection.WasTaken(NetworkManager.Singleton.LocalClientId))
                        Label(config, config.CharacterTakenAwayText, config.MenuMessageColor);
                    // Only the Menu scene reaches here in a room (the Game scene draws the strip above).
                    var selection = CharacterSelection.Instance;
                    bool confirmed = false;
                    if (selection != null)
                    {
                        // Story 023 AC 5/6: confirm (Ready for a client, Confirm character for the host; one flag), greyed
                        // until a pick; once confirmed the same button cancels it.
                        ulong me = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0UL;
                        int pick = selection.IndexFor(me);
                        bool picked = pick >= 0 && (_viewIndex < 0 || pick == _viewIndex); // the carousel shows my pick (not one someone else confirmed)
                        confirmed = selection.IsReady(me);
                        string text = _room.IsHost
                            ? (confirmed ? config.LobbyCancelConfirmButtonText : config.LobbyConfirmButtonText)
                            : (confirmed ? config.LobbyNotReadyButtonText : config.LobbyReadyButtonText);
                        bool wasEnabled = GUI.enabled;
                        GUI.enabled = wasEnabled && picked;
                        if (Button(config, text) && picked) selection.RequestReady(!confirmed);
                        GUI.enabled = wasEnabled;
                    }
                    if (_room.IsHost)
                    {
                        // Start once every connected player, the host included, has confirmed (alone: the host's confirm).
                        if (selection != null && !selection.ReadyToStart())
                            Label(config, HostHint(config, selection), config.UiTextColor);
                        else if (Button(config, "Start game")) _room.StartGame();
                    }
                    else if (selection == null || confirmed)
                    {
                        Label(config, config.LobbyWaitingForHostText, config.UiTextColor);
                    }
                    if (Button(config, "Leave room")) _room.LeaveRoom();
                    break;
            }

            if (!string.IsNullOrEmpty(_room.Message)) Label(config, _room.Message, config.MenuMessageColor);
        }

        /// <summary>
        /// 2026-11-29: the character carousel beside the lobby panel (also used by the capture flag with sample picks). One
        /// character at a time, large, playing its idle animation with its rifle (the same body and arm pictures as in the game),
        /// with its name, role, role description and status under it, big arrows on both sides (also the Left/Right arrow keys
        /// and A/D) and one dot per character. Moving to a character that nobody has confirmed selects it at once
        /// (<see cref="CharacterSelection.RequestChoose"/>; the server decides); a character confirmed by someone else is shown
        /// dimmed and cannot be confirmed. A confirmed player cannot move. Sizes and positions come from <see cref="GameConfig"/>.
        /// </summary>
        private void DrawCharacterSelect(GameConfig config, CharacterSelection selection)
        {
            var characters = config.Characters;
            if ((selection == null && !_samplePicks) || characters == null || characters.Length == 0) return;
            int count = characters.Length;
            float s = UiSkin.Scale;
            ulong me = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0UL;
            if (selection == null) me = 0UL;
            int myIndex = selection != null ? selection.IndexFor(me) : 0;
            bool meReady = selection != null && selection.IsReady(me);
            if (_viewIndex < 0 || _viewIndex >= count) _viewIndex = myIndex >= 0 && myIndex < count ? myIndex : 0;
            if (meReady && myIndex >= 0) _viewIndex = myIndex; // confirmed: the carousel stays on my character
            // The shown character is my pick: ask once per shown character (also on entering the room, so Confirm works at once).
            if (selection != null && !meReady && myIndex != _viewIndex && _requestedIndex != _viewIndex && !selection.IsLocked(_viewIndex))
            {
                _requestedIndex = _viewIndex;
                selection.RequestChoose(_viewIndex);
            }
            RebuildCardStatus(config, selection, me);

            Vector2 centre = config.CarouselCentre * s;
            float height = config.CarouselCharacterHeight * s;
            bool repaint = Event.current.type == EventType.Repaint;

            // The title on a panel plate the width of the info panel, like the room panel on the left.
            float plateWidth = config.CarouselTextWidth * s;
            Vector2 platePad = config.CarouselPanelPadding * s;
            float titleH = config.CharacterSelectTitleFontSize * 1.6f * s;
            UiSkin.Panel(new Rect(centre.x - plateWidth * 0.5f, config.CarouselTitleY * s - platePad.y, plateWidth, titleH + 2f * platePad.y));
            UiSkin.Label(new Rect(centre.x - plateWidth * 0.5f + platePad.x, config.CarouselTitleY * s, plateWidth - 2f * platePad.x, titleH),
                config.CharacterSelectTitleText, config.CharacterSelectTitleFontSize, TextAnchor.MiddleCenter, config.UiTextColor, FontStyle.Bold);

            ulong lockOwner = 1UL;
            bool locked = selection != null ? selection.TryGetLockedOwner(_viewIndex, out lockOwner) : _viewIndex == 1;
            bool lockedByOther = locked && lockOwner != me;
            if (repaint) DrawShowcase(config, characters[_viewIndex], centre, height, lockedByOther);

            // Arrows on both sides of the character, and the keyboard.
            int step = 0;
            float arrow = config.CarouselArrowSize * s, offset = config.CarouselArrowOffset * s;
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && !meReady && count > 1;
            if (Arrow(config, new Rect(centre.x - offset - arrow * 0.5f, centre.y - arrow * 0.5f, arrow, arrow), config.UiArrowLeftTexture, "<")) step = -1;
            if (Arrow(config, new Rect(centre.x + offset - arrow * 0.5f, centre.y - arrow * 0.5f, arrow, arrow), config.UiArrowRightTexture, ">")) step = 1;
            GUI.enabled = wasEnabled;
            var e = Event.current;
            if (e.type == EventType.KeyDown && !meReady && count > 1 && GUIUtility.keyboardControl == 0)
            {
                if (e.keyCode == KeyCode.LeftArrow || e.keyCode == KeyCode.A) { step = -1; e.Use(); }
                else if (e.keyCode == KeyCode.RightArrow || e.keyCode == KeyCode.D) { step = 1; e.Use(); }
            }
            if (step != 0)
            {
                _viewIndex = (_viewIndex + step + count) % count;
                _requestedIndex = -1; // the next frame asks for the newly shown character
            }

            if (!repaint) return;
            // Name, role, role description, status, then the dots, all inside one panel under the character.
            var role = config.RoleFor(_viewIndex);
            float nameH = config.CharacterSelectNameFontSize * 1.4f * s;
            float roleH = role != null ? config.CharacterRoleNameFontSize * 1.4f * s : 0f;
            float descH = role != null ? config.CharacterRoleDescriptionFontSize * 2.8f * s : 0f;
            float statusH = config.CharacterSelectStatusFontSize * 1.5f * s;
            float dotSize = config.CarouselDotSize * s;
            int statCount = config.CarouselStatLabels != null ? Mathf.Min(4, config.CarouselStatLabels.Length) : 0;
            float statRowH = config.CarouselStatRowAndBar.x * s;
            float statsH = statCount * statRowH + (statCount > 0 ? config.CarouselTextGap * s : 0f);
            float innerH = nameH + roleH + descH + statsH + statusH + config.CarouselTextGap * s + dotSize;
            var info = new Rect(centre.x - plateWidth * 0.5f, centre.y + height * 0.5f + config.CarouselTextGap * s, plateWidth, innerH + 2f * platePad.y);
            UiSkin.Panel(info);
            float width = plateWidth - 2f * platePad.x;
            float textX = info.x + platePad.x;
            float y = info.y + platePad.y;
            UiSkin.Label(new Rect(textX, y, width, nameH), characters[_viewIndex].DisplayName,
                config.CharacterSelectNameFontSize, TextAnchor.MiddleCenter, config.UpgradeNameColor, FontStyle.Bold);
            y += nameH;
            if (role != null)
            {
                UiSkin.Label(new Rect(textX, y, width, roleH), role.RoleName,
                    config.CharacterRoleNameFontSize, TextAnchor.MiddleCenter, config.CharacterRoleNameColor, FontStyle.Bold);
                y += roleH;
                UiSkin.Label(new Rect(textX, y, width, descH), role.Description,
                    config.CharacterRoleDescriptionFontSize, TextAnchor.UpperCenter, config.UiTextColor);
                y += descH;
            }
            if (statCount > 0)
            {
                DrawStats(config, role, new Rect(textX, y, width, statCount * statRowH), statCount, s);
                y += statsH;
            }
            bool mine = _viewIndex == myIndex;
            bool othersHold = selection != null ? HeldByOthers(selection, _viewIndex, me) : _viewIndex < 2;
            Color statusColor = locked ? config.CharacterReadyColor : othersHold && !mine ? config.UiTextColor : config.UpgradeValueColor;
            UiSkin.Label(new Rect(textX, y, width, statusH), _cardStatus[_viewIndex],
                config.CharacterSelectStatusFontSize, TextAnchor.MiddleCenter, statusColor, FontStyle.Bold);
            y += statusH + config.CarouselTextGap * s;

            float dot = config.CarouselDotSize * s, dotGap = config.CarouselDotGap * s;
            float dotsX = centre.x - (count * dot + (count - 1) * dotGap) * 0.5f;
            var previous = GUI.color;
            for (int i = 0; i < count; i++)
            {
                bool lockedDot = selection != null ? selection.TryGetLockedOwner(i, out ulong owner) && owner != me : i == 1;
                GUI.color = i == _viewIndex ? config.CarouselDotActiveColor : lockedDot ? config.CharacterTakenDimColor : config.CarouselDotColor;
                GUI.DrawTexture(new Rect(dotsX + i * (dot + dotGap), y, dot, dot), Texture2D.whiteTexture);
            }
            GUI.color = previous;
        }

        // 2026-11-29: the role's numbers as bars (health, damage, repair, revive): name, a bar filled to multiplier / CarouselStatMax,
        // and the value (health and damage as the real numbers, repair and revive as a multiplier). No role = all normal.
        private static void DrawStats(GameConfig config, RoleDefinition role, Rect area, int count, float s)
        {
            float health = role != null ? role.MaxHealthMultiplier : 1f, damage = role != null ? role.BulletDamageMultiplier : 1f;
            float repair = role != null ? role.RepairSpeedMultiplier : 1f, revive = role != null ? role.ReviveSpeedMultiplier : 1f;
            float[] multipliers = { health, damage, repair, revive };
            string[] values =
            {
                Mathf.RoundToInt(config.MaxPlayerHealth * health).ToString(),
                Mathf.RoundToInt(config.BulletDamage * damage).ToString(),
                "x" + repair.ToString("0.0#"),
                "x" + revive.ToString("0.0#"),
            };
            float rowH = config.CarouselStatRowAndBar.x * s, barH = config.CarouselStatRowAndBar.y * s;
            float labelW = area.width * 0.28f, valueW = area.width * 0.16f, barW = area.width - labelW - valueW;
            var previous = GUI.color;
            for (int i = 0; i < count; i++)
            {
                float y = area.y + i * rowH;
                UiSkin.Label(new Rect(area.x, y, labelW, rowH), config.CarouselStatLabels[i], config.CarouselStatFontSize, TextAnchor.MiddleLeft, config.UiTextColor);
                var bar = new Rect(area.x + labelW, y + (rowH - barH) * 0.5f, barW, barH);
                GUI.color = config.SettingsSliderBackColor;
                GUI.DrawTexture(bar, Texture2D.whiteTexture);
                GUI.color = config.SettingsSliderFillColor;
                GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(multipliers[i] / config.CarouselStatMax), bar.height), Texture2D.whiteTexture);
                GUI.color = previous;
                UiSkin.Label(new Rect(bar.xMax, y, valueW, rowH), values[i], config.CarouselStatFontSize, TextAnchor.MiddleRight,
                    multipliers[i] > 1.001f ? config.CharacterReadyColor : config.UiTextColor, FontStyle.Bold);
            }
        }

        // The character as in the game, scaled up: idle frame of its body sheet, and the rifle arm at aim 0 placed at the
        // body's shoulder pixel (PlayerShooting.ShoulderLocal's numbers, in sheet pixels). Dimmed when someone else confirmed it.
        private static void DrawShowcase(GameConfig config, CharacterDefinition character, Vector2 centre, float height, bool dim)
        {
            if (character.BodySheet == null) return;
            var sheet = SpriteSheet.Get(character.BodySheet, config.PlayerSheetCellPixels, config.PlayerSpritePixelsPerUnit);
            int column = sheet.Columns > 0 ? (int)(Time.unscaledTime * config.PlayerIdleFps) % sheet.Columns : 0;
            var frame = sheet.Frame(0, column);
            var texture = frame.texture;
            var r = frame.rect;
            float k = height / Mathf.Max(1f, config.PlayerSheetCellPixels);
            var cell = new Rect(centre.x - height * 0.5f, centre.y - height * 0.5f, height, height);
            var previous = GUI.color;
            // A soft shadow under the feet, so the character stands on the ground instead of floating.
            Vector2 shadow = config.CarouselShadowSize * (height / Mathf.Max(1f, config.CarouselCharacterHeight));
            float feetY = cell.yMax - config.CarouselShadowRaise * height;
            GUI.color = config.CarouselShadowColor;
            GUI.DrawTexture(new Rect(centre.x - shadow.x * 0.5f, feetY - shadow.y * 0.5f, shadow.x, shadow.y), ShadowTexture, ScaleMode.StretchToFill);
            GUI.color = previous;
            if (dim) GUI.color = config.CharacterTakenDimColor;
            GUI.DrawTextureWithTexCoords(cell, texture, new Rect(r.x / texture.width, r.y / texture.height, r.width / texture.width, r.height / texture.height));

            var arm = character.ArmTexture;
            if (arm != null)
            {
                Vector2 shoulder = config.PlayerBodyShoulderPixel;
                var rowOffsets = config.PlayerBodyShoulderRowOffsetPixels;
                if (rowOffsets != null && rowOffsets.Length > 0) shoulder += rowOffsets[0];
                float ka = k * config.PlayerSpritePixelsPerUnit / Mathf.Max(1f, config.PlayerArmPixelsPerUnit);
                Vector2 at = cell.position + shoulder * k - config.PlayerArmShoulderPixel * ka;
                GUI.DrawTexture(new Rect(at.x, at.y, arm.width * ka, arm.height * ka), arm, ScaleMode.StretchToFill);
            }
            GUI.color = previous;
        }

        // A white ellipse fading to transparent at its edge, made once; tinted with CarouselShadowColor.
        private static Texture2D _shadowTexture;
        private static Texture2D ShadowTexture
        {
            get
            {
                if (_shadowTexture != null) return _shadowTexture;
                const int w = 128, h = 64;
                _shadowTexture = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "CarouselShadow" };
                var pixels = new Color32[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float dx = (x + 0.5f) / w * 2f - 1f, dy = (y + 0.5f) / h * 2f - 1f;
                        float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                        pixels[y * w + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                    }
                _shadowTexture.SetPixels32(pixels);
                _shadowTexture.Apply();
                return _shadowTexture;
            }
        }

        // The resolution-style arrow button: its picture when set, else an art button reading the fallback text.
        private static bool Arrow(GameConfig config, Rect rect, Texture2D picture, string fallback)
        {
            return picture != null ? UiSkin.ImageButton(rect, picture) : UiSkin.Button(rect, fallback, config.MenuButtonFontSize);
        }

        private static bool HeldByOthers(CharacterSelection selection, int index, ulong me)
        {
            for (int i = 0; i < selection.EntryCount; i++)
            {
                var entry = selection.EntryAt(i);
                if (entry.Character == index && entry.ClientId != me) return true;
            }
            return false;
        }

        // AC 6: each card's status line ("Free", "You", "Player 1, Player 3", "3 players", "Player 2 - Ready"), rebuilt
        // only when the picks change (CharacterSelection.PicksChanged), never per frame.
        private void RebuildCardStatus(GameConfig config, CharacterSelection selection, ulong me)
        {
            int count = config.Characters.Length;
            if (!_cardStatusDirty && _cardStatus != null && _cardStatus.Length == count && _cardStatusFor == me) return;
            _cardStatusDirty = false;
            _cardStatusFor = me;
            if (_cardStatus == null || _cardStatus.Length != count) _cardStatus = new string[count];

            if (selection == null)
            {
                // Capture sample: card 0 selected by me and player 3, card 1 confirmed by player 2.
                for (int i = 0; i < count; i++) _cardStatus[i] = config.CharacterFreeLabel;
                if (count > 0) _cardStatus[0] = string.Format(config.CharacterTwoNamesFormat, config.CharacterMineLabel, TakenLabel(config, 2));
                if (count > 1) _cardStatus[1] = ReadyLabel(config, 1);
                return;
            }

            for (int index = 0; index < count; index++)
            {
                if (selection.TryGetLockedOwner(index, out ulong lockOwner))
                {
                    _cardStatus[index] = lockOwner == me ? config.CharacterMineReadyLabel : ReadyLabel(config, config.PlayerSlot(lockOwner));
                    continue;
                }
                int holders = 0;
                bool includesMe = false;
                string first = null, second = null;
                for (int i = 0; i < selection.EntryCount; i++)
                {
                    var entry = selection.EntryAt(i);
                    if (entry.Character != index) continue;
                    holders++;
                    if (entry.ClientId == me) { includesMe = true; continue; }
                    string name = TakenLabel(config, config.PlayerSlot(entry.ClientId));
                    if (first == null) first = name; else if (second == null) second = name;
                }
                if (holders == 0) _cardStatus[index] = config.CharacterFreeLabel;
                else if (holders > 2) _cardStatus[index] = string.Format(config.CharacterManyPlayersFormat, holders);
                else if (includesMe) _cardStatus[index] = holders == 1 ? config.CharacterMineLabel : string.Format(config.CharacterTwoNamesFormat, config.CharacterMineLabel, first);
                else _cardStatus[index] = holders == 1 ? first : string.Format(config.CharacterTwoNamesFormat, first, second);
            }
        }

        // "Player N" per slot, built once per format string (no string building per frame).
        private string TakenLabel(GameConfig config, int slot)
        {
            int slots = Mathf.Max(1, config.MaxPlayers);
            if (_takenLabels == null || _takenLabels.Length != slots || !ReferenceEquals(_takenFormat, config.CharacterTakenLabelFormat))
            {
                _takenFormat = config.CharacterTakenLabelFormat;
                _takenLabels = new string[slots];
                for (int i = 0; i < slots; i++) _takenLabels[i] = string.Format(_takenFormat, i + 1);
            }
            return _takenLabels[Mathf.Clamp(slot, 0, slots - 1)];
        }

        // "Player N - Ready" per slot, built once per format string.
        private string ReadyLabel(GameConfig config, int slot)
        {
            int slots = Mathf.Max(1, config.MaxPlayers);
            if (_readyLabels == null || _readyLabels.Length != slots || !ReferenceEquals(_readyFormat, config.CharacterReadyLabelFormat))
            {
                _readyFormat = config.CharacterReadyLabelFormat;
                _readyLabels = new string[slots];
                for (int i = 0; i < slots; i++) _readyLabels[i] = string.Format(_readyFormat, i + 1);
            }
            return _readyLabels[Mathf.Clamp(slot, 0, slots - 1)];
        }

        // Story 023 AC 5: the host's hint in place of Start. Rebuilt only when the ready counts change.
        private string HostHint(GameConfig config, CharacterSelection selection)
        {
            if (!selection.IsReady(NetworkManager.ServerClientId)) return config.LobbyHostChooseText;
            selection.CountReady(out int ready, out int total);
            if (ready != _readyHintReady || total != _readyHintTotal || !ReferenceEquals(_readyHintFormat, config.LobbyWaitingForPlayersFormat))
            {
                _readyHintReady = ready;
                _readyHintTotal = total;
                _readyHintFormat = config.LobbyWaitingForPlayersFormat;
                _readyHint = string.Format(_readyHintFormat, ready, total);
            }
            return _readyHint;
        }

        // Story 022: the page rows while not in a room.
        private void DrawPage(GameConfig config)
        {
            if (_page != Page.Room) _listRequested = false; // the list is asked for again each time the join page opens
            switch (_page)
            {
                case Page.Main:
                    if (Button(config, config.MainMenuPlayText)) _page = Page.FreePlay;
                    if (Button(config, config.MainMenuHowToPlayText)) _page = Page.HowToPlay;
                    if (Button(config, config.MainMenuSettingText)) SettingsPanel.Open(null);
                    if (Button(config, config.MainMenuQuitText)) Quit();
                    break;

                case Page.FreePlay:
                    DrawFreePlay(config);
                    break;

                case Page.Room:
                    Label(config, config.JoinHostChoosesText, config.UiTextColor);
                    Label(config, config.JoinCodeLabelText, config.UiTextColor);
                    _codeInput = Field(config, _codeInput);
                    if (Button(config, config.JoinButtonText)) _room.JoinRoom(_codeInput);
                    DrawPublicList(config);
                    break;

                case Page.HowToPlay:
                    Label(config, config.HowToPlayTitleText, config.UiTextColor, config.HowToPlayTitleFontSize, TextAnchor.MiddleCenter, FontStyle.Bold);
                    foreach (var line in HowToPlayLines(config))
                        Label(config, line, config.UiTextColor, config.HowToPlayFontSize, TextAnchor.MiddleLeft, FontStyle.Normal);
                    if (!string.IsNullOrEmpty(config.HowToPlayCreditText)) // 2026-11-29: credit the sound tool (ElevenLabs free plan terms)
                        Label(config, config.HowToPlayCreditText, config.HowToPlayCreditColor, config.HowToPlayCreditFontSize, TextAnchor.MiddleCenter, FontStyle.Normal);
                    if (Button(config, config.MenuBackText)) _page = Page.Main;
                    break;
            }
        }

        // Story 027, story 050: the Free Play screen: difficulty row, then Create room / Join room and Back.
        private void DrawFreePlay(GameConfig config)
        {
            var difficulties = config.Difficulties ?? new DifficultyDefinition[0];
            if (_freeDifficulty < 0 || _freeDifficulty >= difficulties.Length)
                _freeDifficulty = Mathf.Clamp(config.DefaultDifficultyIndex, 0, Mathf.Max(0, difficulties.Length - 1));

            if (_freeMode < 0) _freeMode = MatchSetup.CommandLineEndless ? MatchSetup.ModeEndless : MatchSetup.ModeRun; // --endless pre-selects Endless

            float scale = UiSkin.Scale;
            float gap = config.FreePlayChoiceGap * scale;

            // Story 045: the mode row (Run / Endless) and its description, above the difficulty row.
            Label(config, config.ModeTitleText, config.UiTextColor);
            var modeRow = NextRow(config, config.MenuButtonHeight * scale);
            float modeWidth = (modeRow.width - gap) * 0.5f;
            if (ChoiceButton(config, new Rect(modeRow.x, modeRow.y, modeWidth, modeRow.height), config.ModeRunText, _freeMode == MatchSetup.ModeRun))
                _freeMode = MatchSetup.ModeRun;
            if (ChoiceButton(config, new Rect(modeRow.x + modeWidth + gap, modeRow.y, modeWidth, modeRow.height), config.ModeEndlessText, _freeMode == MatchSetup.ModeEndless))
                _freeMode = MatchSetup.ModeEndless;
            Label(config, _freeMode == MatchSetup.ModeEndless ? config.ModeEndlessDescription : config.ModeRunDescription, config.UiTextColor);

            Label(config, config.FreePlayDifficultyTitleText, config.UiTextColor);
            var row = NextRow(config, config.MenuButtonHeight * scale);
            float width = (row.width - Mathf.Max(0, difficulties.Length - 1) * gap) / Mathf.Max(1, difficulties.Length);
            for (int i = 0; i < difficulties.Length; i++)
            {
                var rect = new Rect(row.x + i * (width + gap), row.y, width, row.height);
                if (ChoiceButton(config, rect, difficulties[i].DisplayName, i == _freeDifficulty)) _freeDifficulty = i;
            }

            _public = Checkbox(config, config.PublicCheckboxText, _public);
            Label(config, config.PublicCheckboxHint, config.UiTextColor);
            if (Button(config, config.FreePlayCreateRoomText)) BeginHosting();
            if (Button(config, config.FreePlayJoinRoomText)) _page = Page.Room;
            if (Button(config, config.MenuBackText)) _page = Page.Main;
        }

        // Story 027: creates the online room and remembers the difficulty for Update to hand to MatchSetup.
        private void BeginHosting()
        {
            _pendingDifficulty = _freeDifficulty;
            _pendingMode = _freeMode < 0 ? MatchSetup.ModeRun : _freeMode;
            _pendingChoice = true;
            _room.CreateRoom(_public, _freeDifficulty, _pendingMode);
            if (_room.State == RoomState.Menu) _pendingChoice = false; // refused or failed at once; the message shows
        }

        // Story 046: a checkbox row (box and label, the whole row is the click target). Returns the new value.
        private bool Checkbox(GameConfig config, string text, bool value)
        {
            float scale = UiSkin.Scale;
            var row = NextRow(config, Mathf.Max(config.PublicCheckboxSize, config.MenuLabelHeight) * scale);
            if (_measuring) return value;
            float box = config.PublicCheckboxSize * scale;
            var boxRect = new Rect(row.x, row.y + (row.height - box) * 0.5f, box, box);
            if (Event.current.type == EventType.Repaint)
            {
                float t = config.PublicCheckboxBorder * scale;
                var previous = GUI.color;
                GUI.color = config.UiTextColor;
                GUI.DrawTexture(new Rect(boxRect.x, boxRect.y, box, t), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(boxRect.x, boxRect.yMax - t, box, t), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(boxRect.x, boxRect.y, t, box), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(boxRect.xMax - t, boxRect.y, t, box), Texture2D.whiteTexture);
                if (value)
                {
                    GUI.color = config.UiTextColor; // filled with the text colour, like its border
                    GUI.DrawTexture(new Rect(boxRect.x + 2f * t, boxRect.y + 2f * t, box - 4f * t, box - 4f * t), Texture2D.whiteTexture);
                }
                GUI.color = previous;
            }
            float gap = config.FreePlayChoiceGap * scale;
            UiSkin.Label(new Rect(boxRect.xMax + gap, row.y, row.width - box - gap, row.height), text, config.MenuLabelFontSize,
                TextAnchor.MiddleLeft, config.UiTextColor);
            return GUI.Button(row, GUIContent.none, GUIStyle.none) ? !value : value;
        }

        // Story 046: the join page's list of public rooms, then Refresh and Back side by side. The list is asked for when the page
        // opens and on Refresh only (Refresh is greyed while a query runs). Joining a row uses the same flow as joining by code.
        private void DrawPublicList(GameConfig config)
        {
            float scale = UiSkin.Scale;
            if (!_listRequested)
            {
                _listRequested = true;
                _room.RefreshPublicRooms();
            }
            Label(config, config.PublicListTitleText, config.UiTextColor, config.MenuLabelFontSize, TextAnchor.MiddleLeft, FontStyle.Bold);

            float rowHeight = config.PublicListRowHeight * scale;
            var rooms = _room.PublicRooms;
            bool loaded = _room.ListState == RoomListState.Loaded && rooms.Count > 0;
            var header = NextRow(config, rowHeight);
            int visible = loaded ? Mathf.Clamp(rooms.Count, 1, Mathf.Max(1, config.PublicListMaxRows)) : 1;
            var area = NextRow(config, visible * rowHeight);
            var buttons = NextRow(config, config.MenuButtonHeight * scale);
            if (_measuring) return;

            var cells = new Rect[6];
            string[] headers = { config.PublicListHostHeader, config.PublicListMapHeader, config.PublicListDifficultyHeader, config.PublicListModeHeader, config.PublicListPlayersHeader };
            LayoutColumns(config, header.width, rowHeight, cells);
            for (int c = 0; c < 5; c++)
            {
                var r = cells[c]; r.x += header.x; r.y += header.y;
                UiSkin.Label(r, headers[c], config.PublicListFontSize, TextAnchor.MiddleLeft, config.PublicListHeaderColor, FontStyle.Bold);
            }

            int joinIndex = -1;
            if (!loaded)
            {
                string text = _room.ListState == RoomListState.Failed ? _room.ListMessage
                    : _room.ListState == RoomListState.Loaded ? config.PublicListEmptyText : config.PublicListLoadingText;
                UiSkin.Label(area, text, config.PublicListFontSize, TextAnchor.MiddleLeft, config.UiTextColor);
            }
            else
            {
                EnsureRowTexts(config, rooms);
                float content = rooms.Count * rowHeight;
                bool scrolls = content > area.height;
                float barWidth = scrolls ? GUI.skin.verticalScrollbar.fixedWidth : 0f;
                var local = new Rect(0f, 0f, area.width - barWidth, content);
                _listScroll = GUI.BeginScrollView(area, _listScroll, local, false, false);
                LayoutColumns(config, local.width, rowHeight, cells);
                for (int i = 0; i < rooms.Count; i++)
                {
                    float y = i * rowHeight;
                    if ((i & 1) == 0 && Event.current.type == EventType.Repaint)
                    {
                        var previous = GUI.color;
                        GUI.color = config.PublicListRowColor;
                        GUI.DrawTexture(new Rect(0f, y, local.width, rowHeight), Texture2D.whiteTexture);
                        GUI.color = previous;
                    }
                    for (int c = 0; c < 5; c++)
                    {
                        var r = cells[c]; r.y += y;
                        UiSkin.Label(r, _rowTexts[i][c], config.PublicListFontSize, TextAnchor.MiddleLeft, config.UiTextColor);
                    }
                    // A plain box, not UiSkin.Button: its art is scaled around a screen point, which is off inside a scroll view.
                    var cell = cells[5];
                    float inset = config.PublicListJoinInset * UiSkin.Scale;
                    var button = new Rect(cell.x + inset, cell.y + y + inset, cell.width - 2f * inset, cell.height - 2f * inset);
                    if (Event.current.type == EventType.Repaint)
                    {
                        var previousJoin = GUI.color;
                        GUI.color = button.Contains(Event.current.mousePosition) ? config.PublicListJoinHoverColor : config.PublicListJoinColor;
                        GUI.DrawTexture(button, Texture2D.whiteTexture);
                        GUI.color = previousJoin;
                    }
                    UiSkin.Label(button, config.JoinButtonText, config.PublicListFontSize, TextAnchor.MiddleCenter, config.UiTextColor, FontStyle.Bold);
                    if (GUI.Button(button, GUIContent.none, GUIStyle.none)) joinIndex = i;
                }
                GUI.EndScrollView();
            }

            float gap = config.FreePlayChoiceGap * scale;
            float half = (buttons.width - gap) * 0.5f;
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && _room.ListState != RoomListState.Loading; // no spamming Refresh while a query runs
            bool refresh = UiSkin.Button(new Rect(buttons.x, buttons.y, half, buttons.height), config.PublicListRefreshText, config.FreePlayChoiceFontSize);
            GUI.enabled = wasEnabled;
            if (UiSkin.Button(new Rect(buttons.x + half + gap, buttons.y, half, buttons.height), config.MenuBackText, config.FreePlayChoiceFontSize))
                _page = Page.FreePlay;

            if (refresh) { _listScroll = Vector2.zero; _room.RefreshPublicRooms(); }
            if (joinIndex >= 0 && joinIndex < rooms.Count) _room.JoinRoomById(rooms[joinIndex].Id);
        }

        // Story 046: x/width of the host, map, difficulty, mode, players and Join cells in a row of the given width (y = 0).
        private static void LayoutColumns(GameConfig config, float rowWidth, float rowHeight, Rect[] cells)
        {
            float scale = UiSkin.Scale;
            float gap = config.PublicListColumnGap * scale;
            float players = config.PublicListPlayersWidth * scale, join = config.PublicListJoinWidth * scale;
            float flexible = Mathf.Max(0f, rowWidth - players - join - 5f * gap);
            var shares = config.PublicListColumnShares;
            float total = Mathf.Max(0.0001f, shares.x + shares.y + shares.z + shares.w);
            float[] widths = { flexible * shares.x / total, flexible * shares.y / total, flexible * shares.z / total, flexible * shares.w / total, players, join };
            float x = gap * 0.5f;
            for (int c = 0; c < 6; c++)
            {
                cells[c] = new Rect(x, 0f, widths[c], rowHeight);
                x += widths[c] + gap;
            }
        }

        // Story 046: the row texts, rebuilt only when the list was replaced (not per frame).
        private void EnsureRowTexts(GameConfig config, System.Collections.Generic.IReadOnlyList<PublicRoom> rooms)
        {
            if (_rowTexts != null && _rowsVersion == _room.ListVersion && _rowTexts.Length == rooms.Count) return;
            _rowsVersion = _room.ListVersion;
            _rowTexts = new string[rooms.Count][];
            var maps = config.Maps;
            var difficulties = config.Difficulties;
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                string map = !string.IsNullOrEmpty(config.PublicRoomMapText) ? config.PublicRoomMapText
                    : maps != null && r.Map < maps.Length && maps[r.Map] != null ? maps[r.Map].DisplayName : "?";
                string difficulty = difficulties != null && r.Difficulty < difficulties.Length && difficulties[r.Difficulty] != null
                    ? difficulties[r.Difficulty].DisplayName : "?";
                string players;
                try { players = string.Format(config.PublicListPlayersFormat, r.Players, r.MaxPlayers); }
                catch (System.FormatException) { players = $"{r.Players}/{r.MaxPlayers}"; }
                _rowTexts[i] = new[] { r.HostName, map, difficulty, r.Mode == MatchSetup.ModeEndless ? config.ModeEndlessText : config.ModeRunText, players };
            }
        }

        // One button of a row of choices: the chosen one is lit (the hover picture), the selection look used across the game.
        private bool ChoiceButton(GameConfig config, Rect rect, string text, bool selected)
        {
            if (_measuring) return false;
            return UiSkin.Button(rect, text, config.FreePlayChoiceFontSize, selected);
        }

        // Story 027: the lobby's "Difficulty" text from the synced MatchSetup (same on every machine), cached per choice.
        private string LobbyMatchText(GameConfig config)
        {
            var choice = MatchSetup.Resolve(config);
            if (_lobbyMatchText == null || choice.Difficulty != _lobbyDifficulty || !ReferenceEquals(_lobbyMatchFormat, config.LobbyMatchFormat))
            {
                _lobbyDifficulty = choice.Difficulty;
                _lobbyMatchFormat = config.LobbyMatchFormat;
                try { _lobbyMatchText = string.Format(_lobbyMatchFormat, MatchSetup.CurrentDifficulty(config).DisplayName); }
                catch (System.FormatException) { _lobbyMatchText = _lobbyMatchFormat; }
            }
            return _lobbyMatchText;
        }

        // Story 045: the lobby's "Mode" text from the synced MatchSetup (same on every machine), cached per mode.
        private string LobbyModeText(GameConfig config)
        {
            int mode = MatchSetup.Resolve(config).Mode;
            if (_lobbyModeText == null || mode != _lobbyMode || !ReferenceEquals(_lobbyModeFormat, config.LobbyModeFormat))
            {
                _lobbyMode = mode;
                _lobbyModeFormat = config.LobbyModeFormat;
                string name = mode == MatchSetup.ModeEndless ? config.ModeEndlessText : config.ModeRunText;
                try { _lobbyModeText = string.Format(_lobbyModeFormat, name); }
                catch (System.FormatException) { _lobbyModeText = _lobbyModeFormat; }
            }
            return _lobbyModeText;
        }

        // Story 050: the How to Play lines with {0} replaced by the number of levels of a run. Cached, so OnGUI does not format strings every frame.
        private string[] HowToPlayLines(GameConfig config)
        {
            var source = config.HowToPlayLines ?? new string[0];
            int levels = config.TotalLevels;
            if (_howToPlayLines != null && levels == _howToPlayLevels && source == _howToPlaySource) return _howToPlayLines;
            _howToPlayLevels = levels;
            _howToPlaySource = source;
            _howToPlayLines = new string[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                // A line with no placeholder is kept as written; a malformed one is shown raw rather than throwing in OnGUI.
                try { _howToPlayLines[i] = string.Format(source[i] ?? string.Empty, levels); }
                catch (System.FormatException) { _howToPlayLines[i] = source[i]; }
            }
            return _howToPlayLines;
        }

        // Quit closes the player; in the editor Application.Quit is ignored, so play mode is stopped instead.
        private static void Quit()
        {
            Application.Quit();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }

        // The next row's rectangle in screen pixels, below the previous one with the configured gap.
        private Rect NextRow(GameConfig config, float height)
        {
            if (_cursor > 0f) _cursor += config.MenuRowSpacing * UiSkin.Scale;
            var rect = new Rect(_left, _top + _cursor, _width, height);
            _cursor += height;
            return rect;
        }

        private bool Button(GameConfig config, string text)
        {
            var rect = NextRow(config, config.MenuButtonHeight * UiSkin.Scale);
            return !_measuring && UiSkin.Button(rect, text, config.MenuButtonFontSize);
        }

        private void Label(GameConfig config, string text, Color color)
        {
            Label(config, text, color, config.MenuLabelFontSize, TextAnchor.MiddleLeft, FontStyle.Normal);
        }

        private void Label(GameConfig config, string text, Color color, int fontSize, TextAnchor alignment, FontStyle fontStyle)
        {
            // LabelHeight measures normal weight; a bold one-line title still fits the minimum row height.
            float height = Mathf.Max(config.MenuLabelHeight * UiSkin.Scale, UiSkin.LabelHeight(text, _width, fontSize));
            var rect = NextRow(config, height);
            if (!_measuring) UiSkin.Label(rect, text, fontSize, alignment, color, fontStyle);
        }

        private string Field(GameConfig config, string text)
        {
            var rect = NextRow(config, config.MenuFieldHeight * UiSkin.Scale);
            return _measuring ? text : UiSkin.TextField(rect, text, JoinCodeMaxLength, config.MenuFieldFontSize);
        }

        // The menu picture shown whole: as tall as the screen, against its right edge. The gap on the left is filled with a
        // mirror image of the picture's own left edge (the dark wall), so there is no seam. A screen narrower than the
        // picture crops it instead (never stretched). A 16:9 picture fills a 16:9 screen exactly, with no gap.
        private static void DrawMenuBackground(Texture2D texture)
        {
            if (texture == null) return;
            float width = Screen.height * texture.width / (float)texture.height;
            if (width >= Screen.width)
            {
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), texture, ScaleMode.ScaleAndCrop);
                return;
            }
            float gap = Screen.width - width;
            float share = Mathf.Min(1f, gap / width); // the picture's left strip as wide as the gap, flipped
            GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, gap, Screen.height), texture, new Rect(share, 0f, -share, 1f));
            GUI.DrawTexture(new Rect(Screen.width - width, 0f, width, Screen.height), texture, ScaleMode.StretchToFill);
        }

        // The Game scene's room strip: room code and player count only, in a corner (story 016: top-right by default, so
        // it does not cover the base). Its rectangle is registered so a click on it never fires a shot (UiPointerBlock).
        // While leaving it shows the service's message instead.
        private void DrawStrip(GameConfig config)
        {
            // Story 017: on the room-info plate, sizes in reference pixels.
            float scale = UiSkin.Scale;
            var size = config.RoomStripSize * scale;
            var anchor = config.RoomStripAnchor;
            var gap = config.RoomStripPosition * scale;
            var position = new Vector2(
                anchor.x * (Screen.width - size.x) + (1f - 2f * anchor.x) * gap.x,
                anchor.y * (Screen.height - size.y) + (1f - 2f * anchor.y) * gap.y);
            var rect = new Rect(position, size);
            if (Event.current.type != EventType.Repaint) return;
            UiPointerBlock.Register(rect);
            UiSkin.Frame(rect, config.HudRoomPlateTexture, config.HudRoomPlateBorder);

            string text = _room.State == RoomState.InRoom
                ? $"{config.RoomStripCodeLabel}: {_room.JoinCode}   {config.RoomStripPlayersLabel}: {_room.PlayerCount}/{config.MaxPlayers}"
                : _room.Message;
            float padding = config.HudRoomTextPadding * scale;
            UiSkin.Label(new Rect(rect.x + padding, rect.y, rect.width - 2f * padding, rect.height), text,
                config.RoomStripFontSize, TextAnchor.MiddleLeft, config.UiTextColor);
        }
    }
}
