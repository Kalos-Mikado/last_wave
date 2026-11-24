using System;
using System.Collections.Generic;
using LastWave.Base;
using LastWave.Config;
using LastWave.Enemies;
using LastWave.Player;
using LastWave.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace LastWave.Flow
{
    /// <summary>The team shop's items, in the order of <see cref="GameConfig.ShopPrices"/>. Slot defences (story 049) are not here yet.</summary>
    public enum ShopItem : byte
    {
        /// <summary>Instantly restores a share of the wall's health.</summary>
        RepairWall = 0,
        /// <summary>Raises the wall's maximum health.</summary>
        WallMaxHealth = 1,
        /// <summary>Instantly revives downed and dead allies.</summary>
        RevivePotion = 2,
        /// <summary>A temporary auto-firing turret near the wall.</summary>
        Turret = 3,
    }

    /// <summary>The server's answer to a purchase request.</summary>
    public enum ShopResult : byte
    {
        /// <summary>Bought and applied.</summary>
        Bought = 0,
        /// <summary>The shop is closed (no rest, or the game is over).</summary>
        Closed = 1,
        /// <summary>The team has less cash than the price.</summary>
        NotEnoughCash = 2,
        /// <summary>The item would do nothing now (wall full, nobody to revive, no turret room).</summary>
        NotUsable = 3,
        /// <summary>The item index is not a shop item.</summary>
        Invalid = 4,
    }

    /// <summary>Plain team-shop rules with no Unity scene or network dependency, so they can be unit tested later.</summary>
    public static class CashRules
    {
        /// <summary>Number of shop items (the <see cref="ShopItem"/> values).</summary>
        public const int ItemCount = 4;

        /// <summary>True when <paramref name="item"/> is a shop item index.</summary>
        public static bool IsValidItem(int item) => item >= 0 && item < ItemCount;

        /// <summary>The verdict on a purchase: invalid index, closed, not usable, not enough cash, or bought (checked in that order).</summary>
        /// <param name="item">Requested item index.</param>
        /// <param name="resting">The rest between levels is on.</param>
        /// <param name="gameOver">The game has ended.</param>
        /// <param name="usable">The item would do something now.</param>
        /// <param name="cash">The team's cash.</param>
        /// <param name="price">The item's price.</param>
        public static ShopResult Check(int item, bool resting, bool gameOver, bool usable, int cash, int price)
        {
            if (!IsValidItem(item)) return ShopResult.Invalid;
            if (gameOver || !resting) return ShopResult.Closed;
            if (!usable) return ShopResult.NotUsable;
            return cash < price ? ShopResult.NotEnoughCash : ShopResult.Bought;
        }
    }

    /// <summary>
    /// Story 042 (Brief MVP feature 42): the team's one shared cash balance and the team shop's rules. Scene object in the Game scene,
    /// not a NetworkObject (same pattern as BaseHealth and WaveManager): the server (host) holds the real balance, pays a reward for every
    /// kill (<see cref="Enemy.ServerEnemyKilled"/>, amounts in <see cref="GameConfig"/>), opens the shop at the rest after a level
    /// (<see cref="WaveManager.OnWaveCleared"/>) and closes it when the next level or the map-change pause starts, and decides every
    /// purchase. Balance and shop state reach every machine through a Netcode named message (sent on every change, and on request when a
    /// client's scene finishes loading, so a late joiner is caught up). A client sends a buy request (item index) and gets a result
    /// message for the toast. Cash and open turrets end with the game (<see cref="GameOutcome"/> result change, so Restart starts at 0).
    /// The balance is drawn on the HUD here; the shop panel is <c>TeamShop</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// var cash = TeamCash.Current;                 // every machine
    /// if (cash.IsResting &amp;&amp; cash.IsUsable((int)ShopItem.Turret)) cash.RequestBuy((int)ShopItem.Turret);
    /// </code>
    /// Test aids (command line only): <c>--cash n</c> starts the host with n cash, <c>--rest</c> opens the shop
    /// from the start until level 1 begins.
    /// </example>
    public sealed class TeamCash : MonoBehaviour
    {
        private const string StateMessage = "LastWave.CashState";
        private const string StateRequestMessage = "LastWave.CashStateRequest";
        private const string BuyMessage = "LastWave.ShopBuy";
        private const string ResultMessage = "LastWave.ShopResult";
        private const string TurretMessage = "LastWave.ShopTurret";
        private const string ShotMessage = "LastWave.ShopShot";

        /// <summary>Test aid (<c>--cash n</c>): the host starts with this much team cash. 0 = off.</summary>
        public static int DebugStartCash;

        /// <summary>Test aid (<c>--rest</c>): the shop is open from the start until level 1 begins.</summary>
        public static bool DebugStartRest;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null; // domain reload is off in the editor
            DebugStartCash = 0;
            DebugStartRest = false;
        }

        private sealed class ServerTurret
        {
            public int Id;
            public int Slot;
            public float ExpiresAt;
            public Vector2 Position;
        }

        private readonly List<ServerTurret> _serverTurrets = new List<ServerTurret>();
        private GameConfig _config;
        private NetworkManager _network;
        private WaveManager _waves;
        private BaseHealth _wall;
        private GameOutcome _outcome;
        private int _cash;
        private bool _resting;
        private int _nextTurretId;
        private string _toast;
        private bool _toastIsError;
        private float _toastUntil;

        /// <summary>The cash object of the Game scene on this machine; null in other scenes.</summary>
        public static TeamCash Current { get; private set; }

        /// <summary>The team's cash. Same value on every machine (clients: via message).</summary>
        public int Balance => _cash;

        /// <summary>True while the shop is open (the rest between levels). Same value on every machine.</summary>
        public bool IsResting => _resting;

        /// <summary>Raised on every machine when the balance or the shop's open state changes.</summary>
        public event Action OnChanged;

        /// <summary>The toast text now showing (a purchase result), or null when none; for the shop panel to draw.</summary>
        public string ToastText => _toast != null && Time.unscaledTime < _toastUntil ? _toast : null;

        /// <summary>True when <see cref="ToastText"/> is a refusal (drawn in the error colour).</summary>
        public bool ToastIsError => _toastIsError;

        /// <summary>Story 049, server only: takes <paramref name="price"/> from the team cash. False (nothing taken) on a client, with a bad price or too little cash.</summary>
        /// <param name="price">Cash to take, 0 or more.</param>
        public bool ServerTrySpend(int price)
        {
            if (!Online || !_network.IsServer || price < 0 || _cash < price) return false;
            SetServerState(_cash - price, _resting);
            return true;
        }

        /// <summary>Story 049, server only: adds cash (a sold defence's refund). Ignored on a client.</summary>
        /// <param name="amount">Cash to add.</param>
        public void ServerRefund(int amount)
        {
            if (!Online || !_network.IsServer || amount <= 0) return;
            SetServerState(_cash + amount, _resting);
        }

        /// <summary>Story 049: shows a toast with free text in the shop panel's toast line (defence results).</summary>
        /// <param name="text">The text.</param>
        /// <param name="isError">Draw it in the error colour.</param>
        public void ShowToastText(string text, bool isError)
        {
            if (_config == null) _config = GameConfig.Instance;
            _toast = text;
            _toastIsError = isError;
            _toastUntil = Time.unscaledTime + _config.ShopToastSeconds;
        }

        private bool Online => _network != null && _network.IsListening;

        private void Start()
        {
            Current = this;
            _config = GameConfig.Instance;
            _waves = FindFirstObjectByType<WaveManager>();
            _wall = FindFirstObjectByType<BaseHealth>();

            _network = NetworkManager.Singleton;
            if (!Online)
            {
                Debug.LogWarning("TeamCash: no running NetworkManager (game scene opened without a room); no team cash.");
                return;
            }

            var messaging = _network.CustomMessagingManager;
            messaging.RegisterNamedMessageHandler(StateMessage, HandleState);       // the host gets its own broadcasts through loopback
            messaging.RegisterNamedMessageHandler(ResultMessage, HandleResult);
            messaging.RegisterNamedMessageHandler(TurretMessage, HandleTurret);
            messaging.RegisterNamedMessageHandler(ShotMessage, HandleShot);
            if (_network.IsServer)
            {
                messaging.RegisterNamedMessageHandler(StateRequestMessage, HandleStateRequest);
                messaging.RegisterNamedMessageHandler(BuyMessage, HandleBuy);
                Enemy.ServerEnemyKilled += HandleEnemyKilled;
                if (_waves != null)
                {
                    _waves.OnWaveStarted += HandleWaveStarted;
                    _waves.OnWaveCleared += HandleWaveCleared;
                    _waves.OnMapChangeStarted += HandleMapChangeStarted;
                }
                // Test aids: only set from the command line (like --start-level and --wall-health), so a normal start never has them.
                if (DebugStartCash > 0 || DebugStartRest) SetServerState(Mathf.Max(0, DebugStartCash), DebugStartRest);
            }
            else
            {
                // Ask for the current state: this client may have joined after the last broadcast.
                using var writer = new FastBufferWriter(sizeof(int), Allocator.Temp);
                writer.WriteValueSafe(0);
                messaging.SendNamedMessage(StateRequestMessage, NetworkManager.ServerClientId, writer);
            }
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            Enemy.ServerEnemyKilled -= HandleEnemyKilled;
            if (_waves != null)
            {
                _waves.OnWaveStarted -= HandleWaveStarted;
                _waves.OnWaveCleared -= HandleWaveCleared;
                _waves.OnMapChangeStarted -= HandleMapChangeStarted;
            }
            if (_outcome != null) _outcome.OnOutcomeChanged -= HandleOutcomeChanged;

            // During shutdown the messaging manager may already be gone.
            var messaging = _network != null ? _network.CustomMessagingManager : null;
            if (messaging == null) return;
            messaging.UnregisterNamedMessageHandler(StateMessage);
            messaging.UnregisterNamedMessageHandler(ResultMessage);
            messaging.UnregisterNamedMessageHandler(TurretMessage);
            messaging.UnregisterNamedMessageHandler(ShotMessage);
            if (_network.IsServer)
            {
                messaging.UnregisterNamedMessageHandler(StateRequestMessage);
                messaging.UnregisterNamedMessageHandler(BuyMessage);
            }
        }

        private void Update()
        {
            // GameOutcome starts in the same scene load; join it as soon as it exists (every machine clears turrets, the server the cash).
            if (_outcome == null && GameOutcome.Current != null)
            {
                _outcome = GameOutcome.Current;
                _outcome.OnOutcomeChanged += HandleOutcomeChanged;
            }
        }

        // ---- Buying ----

        /// <summary>
        /// Asks for an item. The host decides at once; a client sends the request to the server. Either way the buyer gets the
        /// result as a toast (<see cref="ToastText"/>). Does nothing without a room.
        /// </summary>
        /// <param name="item">Item index (a <see cref="ShopItem"/> value).</param>
        public void RequestBuy(int item)
        {
            if (!Online) return;
            if (_network.IsServer)
            {
                ServerTryBuy(NetworkManager.ServerClientId, item);
                return;
            }
            using var writer = new FastBufferWriter(sizeof(int), Allocator.Temp);
            writer.WriteValueSafe(item);
            _network.CustomMessagingManager.SendNamedMessage(BuyMessage, NetworkManager.ServerClientId, writer);
        }

        /// <summary>The price of an item from config; a huge number for an index with no price (so it is never affordable).</summary>
        /// <param name="item">Item index.</param>
        public int PriceOf(int item)
        {
            var config = _config != null ? _config : GameConfig.Instance;
            return config.ShopPrices != null && CashRules.IsValidItem(item) && item < config.ShopPrices.Length
                ? config.ShopPrices[item] : int.MaxValue;
        }

        /// <summary>
        /// True when buying the item would do something right now: repair needs a wall below full health, reinforce a wall below the
        /// cap, the potion someone downed or dead, the turret a free place. Computed from state every machine knows (used to grey buttons
        /// and, on the server, to refuse).
        /// </summary>
        /// <param name="item">Item index.</param>
        public bool IsUsable(int item)
        {
            if (_config == null) return false;
            switch ((ShopItem)item)
            {
                case ShopItem.RepairWall:
                    return _wall != null && _wall.NeedsRepair;
                case ShopItem.WallMaxHealth:
                    return _wall != null && !_wall.IsDestroyed && _wall.MaxHealth < _config.ShopWallMaxHealthCap;
                case ShopItem.RevivePotion:
                    foreach (var life in PlayerLife.All)
                    {
                        if (life != null && !life.IsStanding) return true;
                    }
                    return false;
                case ShopItem.Turret:
                    return (_network != null && _network.IsServer ? ServerActiveTurretCount() : TempTurret.Active.Count) < _config.TurretMaxActive;
                default:
                    return false;
            }
        }

        // Server: validates, deducts, applies, answers the buyer.
        private void ServerTryBuy(ulong buyer, int item)
        {
            int price = PriceOf(item);
            bool usable = CashRules.IsValidItem(item) && IsUsable(item);
            var result = CashRules.Check(item, _resting, GameOutcome.IsOver, usable, _cash, price);
            if (result == ShopResult.Bought && !ServerApply((ShopItem)item)) result = ShopResult.NotUsable;
            if (result == ShopResult.Bought) SetServerState(_cash - price, _resting);
            SendResult(buyer, item, result);
        }

        private bool ServerApply(ShopItem item)
        {
            switch (item)
            {
                case ShopItem.RepairWall:
                    if (_wall == null || !_wall.NeedsRepair) return false;
                    _wall.ServerHeal(_config.ShopRepairFraction);
                    return true;
                case ShopItem.WallMaxHealth:
                    return _wall != null && _wall.ServerRaiseMaxHealth(Mathf.Min(_config.ShopWallMaxHealthAdd, _config.ShopWallMaxHealthCap - _wall.MaxHealth));
                case ShopItem.RevivePotion:
                    bool any = false;
                    foreach (var life in PlayerLife.All)
                    {
                        if (life != null && life.ServerReviveFromPotion(_config.ShopReviveHealthFraction)) any = true;
                    }
                    return any;
                case ShopItem.Turret:
                    return ServerSpawnTurret();
                default:
                    return false;
            }
        }

        private void SendResult(ulong buyer, int item, ShopResult result)
        {
            if (buyer == NetworkManager.ServerClientId)
            {
                ShowToast(item, result); // the host's own purchase: no message needed
                return;
            }
            using var writer = new FastBufferWriter(sizeof(int) * 2, Allocator.Temp);
            writer.WriteValueSafe(item);
            writer.WriteValueSafe((int)result);
            _network.CustomMessagingManager.SendNamedMessage(ResultMessage, buyer, writer);
        }

        private void HandleBuy(ulong senderClientId, FastBufferReader payload)
        {
            if (!payload.TryBeginRead(sizeof(int))) return; // malformed request
            payload.ReadValue(out int item);
            ServerTryBuy(senderClientId, item);
        }

        private void HandleResult(ulong senderClientId, FastBufferReader payload)
        {
            if (senderClientId != NetworkManager.ServerClientId) return; // only the server's messages count
            payload.ReadValueSafe(out int item);
            payload.ReadValueSafe(out int result);
            ShowToast(item, (ShopResult)result);
        }

        private void ShowToast(int item, ShopResult result)
        {
            string name = At(_config.ShopNames, item);
            switch (result)
            {
                case ShopResult.Bought:
                    try { _toast = string.Format(_config.ShopBoughtFormat, name); }
                    catch (FormatException) { _toast = _config.ShopBoughtFormat; }
                    break;
                case ShopResult.NotEnoughCash: _toast = _config.ShopNotEnoughCashText; break;
                case ShopResult.NotUsable: _toast = At(_config.ShopUnusableTexts, item); break;
                default: _toast = _config.ShopClosedText; break;
            }
            _toastIsError = result != ShopResult.Bought;
            _toastUntil = Time.unscaledTime + _config.ShopToastSeconds;
        }

        private static string At(string[] texts, int index) =>
            texts != null && index >= 0 && index < texts.Length ? texts[index] : string.Empty;

        // ---- Cash and shop state (server writes, every machine reads) ----

        private void HandleEnemyKilled(Enemy enemy)
        {
            if (GameOutcome.IsOver) return;
            int reward = _config.CashForKind(enemy.Kind);
            if (reward > 0) SetServerState(_cash + reward, _resting);
        }

        private void HandleWaveStarted(int level) => SetServerState(_cash, false);

        private void HandleMapChangeStarted() => SetServerState(_cash, false);

        // The rest after a level: the shop opens. Not after the last level, nor when the game just ended (the win is raised before this).
        private void HandleWaveCleared(int level)
        {
            if (GameOutcome.IsOver || level >= _config.TotalLevels) return;
            SetServerState(_cash, true);
        }

        // Every machine: the game ended or restarted. Turrets go; the server zeroes the cash and closes the shop.
        private void HandleOutcomeChanged(GameResult result)
        {
            TempTurret.DestroyAll();
            if (Online && _network.IsServer) LastWave.Items.Pickup.ServerDespawnAll(); // story 043: game end or Restart clears the ground
            if (result == GameResult.None && Online && _network.IsServer) LastWave.Defences.Defence.ServerDespawnAll(); // story 049: Restart frees every slot
            if (!Online || !_network.IsServer) return;
            _serverTurrets.Clear();
            SetServerState(0, false);
        }

        private void SetServerState(int cash, bool resting)
        {
            cash = Mathf.Max(0, cash);
            if (cash == _cash && resting == _resting) return;
            _cash = cash;
            _resting = resting;
            OnChanged?.Invoke();
            using var writer = CreateStateWriter(_cash, _resting);
            _network.CustomMessagingManager.SendNamedMessageToAll(StateMessage, writer); // host: also loops back, then changes nothing
        }

        private static FastBufferWriter CreateStateWriter(int cash, bool resting)
        {
            var writer = new FastBufferWriter(sizeof(int) * 2, Allocator.Temp);
            writer.WriteValueSafe(cash);
            writer.WriteValueSafe(resting ? 1 : 0);
            return writer;
        }

        private void HandleStateRequest(ulong senderClientId, FastBufferReader payload)
        {
            using (var writer = CreateStateWriter(_cash, _resting))
            {
                _network.CustomMessagingManager.SendNamedMessage(StateMessage, senderClientId, writer);
            }
            PurgeExpiredTurrets();
            foreach (var turret in _serverTurrets)
            {
                using var writer = CreateTurretWriter(turret.Id, turret.Position, turret.ExpiresAt - Time.time);
                _network.CustomMessagingManager.SendNamedMessage(TurretMessage, senderClientId, writer); // the late joiner sees turrets already standing
            }
        }

        private void HandleState(ulong senderClientId, FastBufferReader payload)
        {
            if (senderClientId != NetworkManager.ServerClientId) return; // only the server's messages count
            payload.ReadValueSafe(out int cash);
            payload.ReadValueSafe(out int resting);
            if (cash == _cash && (resting != 0) == _resting) return;
            _cash = cash;
            _resting = resting != 0;
            OnChanged?.Invoke();
        }

        // ---- Temporary turrets ----

        private int ServerActiveTurretCount()
        {
            PurgeExpiredTurrets();
            return _serverTurrets.Count;
        }

        private void PurgeExpiredTurrets()
        {
            _serverTurrets.RemoveAll(t => Time.time >= t.ExpiresAt);
        }

        // Server: stands a turret in the lowest free row, in front of the wall, and tells every machine.
        private bool ServerSpawnTurret()
        {
            PurgeExpiredTurrets();
            if (_serverTurrets.Count >= _config.TurretMaxActive) return false;
            int slot = 0;
            while (_serverTurrets.Exists(t => t.Slot == slot)) slot++;

            float wallX = _wall != null ? _wall.Position.x : _config.WallFrontWorldX;
            float y = (slot - (_config.TurretMaxActive - 1) * 0.5f) * _config.TurretSpacingY;
            var turret = new ServerTurret
            {
                Id = ++_nextTurretId, Slot = slot, ExpiresAt = Time.time + _config.TurretDurationSeconds,
                Position = new Vector2(wallX + _config.TurretOffsetX, y),
            };
            _serverTurrets.Add(turret);
            using var writer = CreateTurretWriter(turret.Id, turret.Position, _config.TurretDurationSeconds);
            _network.CustomMessagingManager.SendNamedMessageToAll(TurretMessage, writer); // host: also builds its turret through loopback
            return true;
        }

        private static FastBufferWriter CreateTurretWriter(int id, Vector2 position, float seconds)
        {
            var writer = new FastBufferWriter(sizeof(int) + sizeof(float) * 3, Allocator.Temp);
            writer.WriteValueSafe(id);
            writer.WriteValueSafe(position.x);
            writer.WriteValueSafe(position.y);
            writer.WriteValueSafe(seconds);
            return writer;
        }

        // Every machine: builds the turret (the server's one also fires).
        private void HandleTurret(ulong senderClientId, FastBufferReader payload)
        {
            if (senderClientId != NetworkManager.ServerClientId) return; // only the server's messages count
            payload.ReadValueSafe(out int id);
            payload.ReadValueSafe(out float x);
            payload.ReadValueSafe(out float y);
            payload.ReadValueSafe(out float seconds);
            if (seconds <= 0f || TempTurret.Exists(id)) return;
            TempTurret.Create(id, new Vector2(x, y), seconds, _network.IsServer, ServerBroadcastShot, _config);
        }

        // Server, called by a firing turret: every machine draws the tracer.
        private void ServerBroadcastShot(Vector2 from, Vector2 to)
        {
            using var writer = new FastBufferWriter(sizeof(float) * 4, Allocator.Temp);
            writer.WriteValueSafe(from.x);
            writer.WriteValueSafe(from.y);
            writer.WriteValueSafe(to.x);
            writer.WriteValueSafe(to.y);
            _network.CustomMessagingManager.SendNamedMessageToAll(ShotMessage, writer);
        }

        private void HandleShot(ulong senderClientId, FastBufferReader payload)
        {
            if (senderClientId != NetworkManager.ServerClientId) return; // only the server's messages count
            payload.ReadValueSafe(out float fromX);
            payload.ReadValueSafe(out float fromY);
            payload.ReadValueSafe(out float toX);
            payload.ReadValueSafe(out float toY);
            var from = new Vector2(fromX, fromY);
            var delta = new Vector2(toX, toY) - from;
            float length = delta.magnitude;
            if (length < 0.01f) return;

            var line = new GameObject("TurretTracer");
            line.transform.position = from + delta * 0.5f;
            line.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
            line.transform.localScale = new Vector3(length, _config.TurretTracerWidth, 1f);
            var spriteRenderer = line.AddComponent<SpriteRenderer>();
            spriteRenderer.sprite = PlayerMovement.SquareSprite;
            spriteRenderer.color = _config.TurretTracerColor;
            spriteRenderer.sortingOrder = _config.TurretSortingOrder;
            Destroy(line, _config.TurretTracerSeconds);
        }

        // ---- HUD: the team's cash on a plate under the room strip, every machine ----

        private void OnGUI()
        {
            if (_config == null || !Online || Current != this) return;
            float scale = UiSkin.Scale;
            var size = _config.CashPlateSize * scale;
            var rect = new Rect(Screen.width - _config.CashPlatePosition.x * scale - size.x, _config.CashPlatePosition.y * scale, size.x, size.y);
            if (Event.current.type != EventType.Repaint) return;
            UiPointerBlock.Register(rect); // a click on the plate is not a shot
            UiSkin.Frame(rect, _config.HudRoomPlateTexture, _config.HudRoomPlateBorder);

            string text;
            try { text = string.Format(_config.CashFormat, _config.CashLabel, _cash); }
            catch (FormatException) { text = _config.CashFormat; }
            float padding = _config.HudRoomTextPadding * scale;
            UiSkin.Label(new Rect(rect.x + padding, rect.y, rect.width - 2f * padding, rect.height), text,
                _config.CashFontSize, TextAnchor.MiddleLeft, _config.CashTextColor, FontStyle.Bold);
        }
    }

    /// <summary>
    /// Story 042: a temporary turret from the team shop. Every machine builds one (a square placeholder) from the server's message and
    /// removes it when its time is up; only the server's copy fires: every <c>1 / TurretShotsPerSecond</c> seconds at the nearest living
    /// enemy within <see cref="GameConfig.TurretRange"/>, through <see cref="Enemy.TakeBulletDamage"/> (the path a player's bullet uses,
    /// so a Brute still takes less from the front). It stops shooting while the game is over.
    /// </summary>
    public sealed class TempTurret : MonoBehaviour
    {
        private static readonly List<TempTurret> ActiveList = new List<TempTurret>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => ActiveList.Clear(); // domain reload is off in the editor

        private GameConfig _config;
        private bool _server;
        private float _remaining;
        private float _nextShot;
        private Action<Vector2, Vector2> _onShot;

        /// <summary>Turrets standing on this machine. Do not modify.</summary>
        public static IReadOnlyList<TempTurret> Active => ActiveList;

        /// <summary>The server-assigned id (same on every machine).</summary>
        public int Id { get; private set; }

        /// <summary>True when a turret with this id already stands on this machine.</summary>
        /// <param name="id">The turret id.</param>
        public static bool Exists(int id)
        {
            foreach (var turret in ActiveList)
            {
                if (turret != null && turret.Id == id) return true;
            }
            return false;
        }

        /// <summary>Removes every turret on this machine (game end or restart).</summary>
        public static void DestroyAll()
        {
            for (int i = ActiveList.Count - 1; i >= 0; i--)
            {
                if (ActiveList[i] != null) Destroy(ActiveList[i].gameObject);
            }
            ActiveList.Clear();
        }

        /// <summary>Builds a turret.</summary>
        /// <param name="id">Server-assigned id.</param>
        /// <param name="position">World position.</param>
        /// <param name="seconds">Seconds it stands.</param>
        /// <param name="server">True on the server, whose copy fires.</param>
        /// <param name="onShot">Server only: called with the shot's start and end when it fires (to draw the tracer everywhere).</param>
        /// <param name="config">The game config.</param>
        public static TempTurret Create(int id, Vector2 position, float seconds, bool server, Action<Vector2, Vector2> onShot, GameConfig config)
        {
            var go = new GameObject("TempTurret" + id);
            go.transform.position = position;
            go.transform.localScale = new Vector3(config.TurretSize.x, config.TurretSize.y, 1f);
            var spriteRenderer = go.AddComponent<SpriteRenderer>();
            spriteRenderer.sprite = PlayerMovement.SquareSprite;
            spriteRenderer.color = config.TurretColor;
            spriteRenderer.sortingOrder = config.TurretSortingOrder;
            var turret = go.AddComponent<TempTurret>();
            turret.Id = id;
            turret._config = config;
            turret._server = server;
            turret._remaining = seconds;
            turret._onShot = onShot;
            turret._nextShot = Time.time;
            ActiveList.Add(turret);
            return turret;
        }

        private void OnDestroy() => ActiveList.Remove(this);

        private void Update()
        {
            _remaining -= Time.deltaTime;
            if (_remaining <= 0f)
            {
                Destroy(gameObject);
                return;
            }
            if (!_server || GameOutcome.IsOver || Time.time < _nextShot) return;

            // Nearest living enemy in range. Picked first, damaged after: a kill removes the enemy from the list.
            Vector2 here = transform.position;
            float bestSqr = _config.TurretRange * _config.TurretRange;
            Enemy target = null;
            var enemies = Enemy.All;
            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || !enemy.IsSpawned || enemy.Died) continue;
                float sqr = ((Vector2)enemy.transform.position - here).sqrMagnitude;
                if (sqr > bestSqr) continue;
                bestSqr = sqr;
                target = enemy;
            }
            if (target == null) return;

            Vector2 to = target.transform.position;
            _nextShot = Time.time + 1f / Mathf.Max(0.01f, _config.TurretShotsPerSecond);
            _onShot?.Invoke(here, to);
            target.TakeBulletDamage(_config.TurretDamage, (to - here).normalized);
        }
    }
}
