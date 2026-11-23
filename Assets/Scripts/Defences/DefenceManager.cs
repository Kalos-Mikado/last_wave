using System;
using System.Collections.Generic;
using LastWave.Config;
using LastWave.Flow;
using LastWave.Network;
using LastWave.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LastWave.Defences
{
    /// <summary>
    /// Story 049 (Brief MVP feature 49): the slots and the buying flow of the slot defences. Scene object in the Game scene (like
    /// <see cref="TeamCash"/>, not a NetworkObject). Every machine draws a marker on each EMPTY slot (positions per map in
    /// <see cref="MapDefinition.SlotOffsets"/>). During the rest a player picks an item in the team shop (<c>TeamShop</c> calls
    /// <see cref="BeginPlacement"/>), the free slots light up, and a left click on one sends (kind, slot) to the server through a named
    /// message; Esc or right click cancels. The server (<see cref="ServerTryPlace"/>) checks resting, game not over, valid ids, slot free
    /// and cash (<see cref="DefenceRules.CheckPlace"/>), takes the price from <see cref="TeamCash"/>, spawns the <see cref="Defence"/>
    /// NetworkObject and answers the buyer with a result for the toast. Selling: during the rest a click on a placed defence selects it and
    /// shows a Sell button; the server pays <see cref="GameConfig.DefenceSellFraction"/> of the price back to the team cash.
    /// Test aid (command line): <c>--place turret,barricade,mine,heal</c> puts those in slots 0..n for free when the host starts.
    /// </summary>
    [DefaultExecutionOrder(100)] // after PauseMenu.Update, so an Esc that cancels placing does not also open the pause menu
    public sealed class DefenceManager : MonoBehaviour
    {
        private const string PlaceMessage = "LastWave.DefencePlace";
        private const string SellMessage = "LastWave.DefenceSell";
        private const string ResultMessage = "LastWave.DefenceResult";
        private const int GuiDepth = -95;

        [SerializeField] private GameObject _defencePrefab;

        /// <summary>Test aid (<c>--place</c>): kinds the host puts in slots 0.. at start, free of charge. Null = off.</summary>
        public static List<DefenceKind> DebugPlace;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null; // domain reload is off in the editor
            DebugPlace = null;
        }

        /// <summary>The manager of the Game scene on this machine; null in other scenes.</summary>
        public static DefenceManager Current { get; private set; }

        /// <summary>True while this machine is choosing a slot for a bought item (the pause menu does not open on Esc then).</summary>
        public static bool IsPlacing => Current != null && Current._placing >= 0;

        /// <summary>True while a left click belongs to the defences (choosing a slot, or the click that placed or selected one, until the button is released): it is not a shot.</summary>
        public static bool SwallowsClick => IsPlacing || (Current != null && Current._swallowClick);

        private bool _swallowClick; // a left press used to place or select stays a non-shot until released

        private GameConfig _config;
        private NetworkManager _network;
        private readonly List<SpriteRenderer> _markers = new List<SpriteRenderer>();
        private Texture2D _markerTexture;
        private Sprite _markerSprite;
        private int _placing = -1;   // kind being placed, or -1
        private int _selected = -1;  // slot of the defence picked for selling, or -1
        private int _hoverSlot = -1;
        private int _debugFrame = -1;

        private bool Online => _network != null && _network.IsListening;

        /// <summary>Kind being placed now (index), or -1.</summary>
        public int PlacingKind => _placing;

        private void Start()
        {
            Current = this;
            _config = GameConfig.Instance;
            BuildMarkers();
            MatchSetup.Changed += RefreshMarkerPositions;

            _network = NetworkManager.Singleton;
            if (!Online) return;
            var messaging = _network.CustomMessagingManager;
            messaging.RegisterNamedMessageHandler(ResultMessage, HandleResult);
            if (_network.IsServer)
            {
                messaging.RegisterNamedMessageHandler(PlaceMessage, HandlePlace);
                messaging.RegisterNamedMessageHandler(SellMessage, HandleSell);
                if (DebugPlace != null && DebugPlace.Count > 0) _debugFrame = Time.frameCount + 10; // let the scene and prefabs settle
            }
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            MatchSetup.Changed -= RefreshMarkerPositions;
            if (_markerSprite != null) Destroy(_markerSprite);
            if (_markerTexture != null) Destroy(_markerTexture);
            var messaging = _network != null ? _network.CustomMessagingManager : null; // may be gone during shutdown
            if (messaging == null) return;
            messaging.UnregisterNamedMessageHandler(ResultMessage);
            if (_network.IsServer)
            {
                messaging.UnregisterNamedMessageHandler(PlaceMessage);
                messaging.UnregisterNamedMessageHandler(SellMessage);
            }
        }

        // ---- Slot markers ----

        private void BuildMarkers()
        {
            const int size = 64;
            _markerTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, name = "SlotMarker" };
            var pixels = new Color32[size * size];
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                    bool ring = d > 0.78f && d <= 1f;
                    bool dot = d <= 0.22f;
                    pixels[y * size + x] = ring || dot ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
                }
            }
            _markerTexture.SetPixels32(pixels);
            _markerTexture.Apply();
            _markerSprite = Sprite.Create(_markerTexture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
            RefreshMarkerPositions();
        }

        private void RefreshMarkerPositions()
        {
            if (_config == null || _markerSprite == null) return;
            int count = DefenceRules.SlotCount(_config);
            while (_markers.Count < count)
            {
                var go = new GameObject("SlotMarker" + _markers.Count);
                go.transform.SetParent(transform, false);
                var renderer = go.AddComponent<SpriteRenderer>();
                renderer.sprite = _markerSprite;
                renderer.sortingOrder = _config.SlotMarkerSortingOrder;
                _markers.Add(renderer);
            }
            for (int i = 0; i < _markers.Count; i++)
            {
                _markers[i].gameObject.SetActive(i < count);
                if (i < count) _markers[i].transform.position = DefenceRules.SlotPosition(_config, i);
            }
        }

        // ---- Local input ----

        private void Update()
        {
            if (_config == null) return;
            var cash = TeamCash.Current;
            bool open = cash != null && cash.IsResting && !GameOutcome.IsOver && !PauseMenu.GameplayBlocked;
            if (!open)
            {
                _placing = -1;
                _selected = -1;
            }
            if (_selected >= 0 && Defence.AtSlot(_selected) == null) _selected = -1;

            _hoverSlot = -1;
            var mouse = Mouse.current;
            if (_swallowClick && (mouse == null || !mouse.leftButton.isPressed)) _swallowClick = false;
            var camera = Camera.main;
            if (open && mouse != null && camera != null)
            {
                Vector2 screen = mouse.position.ReadValue();
                Vector2 world = camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, Mathf.Abs(camera.transform.position.z)));
                bool overUi = UiPointerBlock.IsPointerOver(screen);
                var keyboard = Keyboard.current;
                if (_placing >= 0)
                {
                    _hoverSlot = overUi ? -1 : NearestFreeSlot(world);
                    if (mouse.rightButton.wasPressedThisFrame || (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)) _placing = -1;
                    else if (mouse.leftButton.wasPressedThisFrame && !overUi && _hoverSlot >= 0)
                    {
                        RequestPlace(_placing, _hoverSlot);
                        _placing = -1;
                        _swallowClick = true;
                    }
                }
                else if (mouse.leftButton.wasPressedThisFrame && !overUi)
                {
                    _selected = DefenceSlotAt(world);
                    if (_selected >= 0) _swallowClick = true;
                }
                else if (mouse.rightButton.wasPressedThisFrame) _selected = -1;
            }
            UpdateMarkers();

            if (_debugFrame >= 0 && Time.frameCount >= _debugFrame)
            {
                _debugFrame = -1;
                ServerPlaceDebug();
            }
        }

        private void UpdateMarkers()
        {
            for (int i = 0; i < _markers.Count; i++)
            {
                var marker = _markers[i];
                if (!marker.gameObject.activeSelf) continue;
                bool free = Defence.AtSlot(i) == null;
                marker.enabled = free;
                bool placing = _placing >= 0;
                marker.color = placing ? (i == _hoverSlot ? _config.SlotMarkerHoverColor : _config.SlotMarkerHighlightColor) : _config.SlotMarkerColor;
                float scale = _config.SlotMarkerSize * (placing ? _config.SlotMarkerHighlightScale : 1f);
                marker.transform.localScale = new Vector3(scale, scale, 1f);
            }
        }

        private int NearestFreeSlot(Vector2 world)
        {
            int best = -1;
            float bestSqr = _config.SlotPickRadius * _config.SlotPickRadius;
            int count = DefenceRules.SlotCount(_config);
            for (int i = 0; i < count; i++)
            {
                if (Defence.AtSlot(i) != null) continue;
                float sqr = (DefenceRules.SlotPosition(_config, i) - world).sqrMagnitude;
                if (sqr > bestSqr) continue;
                bestSqr = sqr;
                best = i;
            }
            return best;
        }

        // The slot of the defence whose hitbox (plus padding) is under the point, or -1.
        private int DefenceSlotAt(Vector2 world)
        {
            int best = -1;
            float bestDistance = _config.DefencePickPadding;
            foreach (var defence in Defence.All)
            {
                if (defence == null || !defence.IsReady) continue;
                float distance = defence.DistanceTo(world);
                if (distance > bestDistance) continue;
                bestDistance = distance;
                best = defence.Slot;
            }
            return best;
        }

        // ---- Shop-facing API ----

        /// <summary>Price of a defence kind from config (a huge number for an unknown index).</summary>
        /// <param name="kind">Kind index.</param>
        public int PriceOf(int kind)
        {
            var config = _config != null ? _config : GameConfig.Instance;
            return DefenceRules.IsValidKind(kind) && config.DefencePrices != null && kind < config.DefencePrices.Length ? config.DefencePrices[kind] : int.MaxValue;
        }

        /// <summary>Number of empty slots on this machine's view of the current map.</summary>
        public int FreeSlotCount()
        {
            int free = 0;
            int count = DefenceRules.SlotCount(_config != null ? _config : GameConfig.Instance);
            for (int i = 0; i < count; i++) if (Defence.AtSlot(i) == null) free++;
            return free;
        }

        /// <summary>
        /// Starts choosing a slot for a defence (a shop button was clicked). Needs the rest and a free slot; otherwise shows the reason as a
        /// toast and does nothing. The server still checks everything when the slot is clicked.
        /// </summary>
        /// <param name="kind">Kind index (a <see cref="DefenceKind"/> value).</param>
        public void BeginPlacement(int kind)
        {
            var cash = TeamCash.Current;
            if (cash == null || !DefenceRules.IsValidKind(kind)) return;
            if (!cash.IsResting || GameOutcome.IsOver)
            {
                cash.ShowToastText(_config.ShopClosedText, true);
                return;
            }
            if (FreeSlotCount() == 0)
            {
                cash.ShowToastText(_config.DefenceNoFreeSlotText, true);
                return;
            }
            if (cash.Balance < PriceOf(kind))
            {
                cash.ShowToastText(_config.ShopNotEnoughCashText, true);
                return;
            }
            _placing = kind;
            _selected = -1;
        }

        // ---- Requests (client to server) ----

        private void RequestPlace(int kind, int slot)
        {
            if (!Online) return;
            if (_network.IsServer)
            {
                ServerTryPlace(NetworkManager.ServerClientId, kind, slot);
                return;
            }
            using var writer = new FastBufferWriter(sizeof(int) * 2, Allocator.Temp);
            writer.WriteValueSafe(kind);
            writer.WriteValueSafe(slot);
            _network.CustomMessagingManager.SendNamedMessage(PlaceMessage, NetworkManager.ServerClientId, writer);
        }

        private void RequestSell(int slot)
        {
            if (!Online) return;
            if (_network.IsServer)
            {
                ServerTrySell(NetworkManager.ServerClientId, slot);
                return;
            }
            using var writer = new FastBufferWriter(sizeof(int), Allocator.Temp);
            writer.WriteValueSafe(slot);
            _network.CustomMessagingManager.SendNamedMessage(SellMessage, NetworkManager.ServerClientId, writer);
        }

        private void HandlePlace(ulong sender, FastBufferReader payload)
        {
            if (!payload.TryBeginRead(sizeof(int) * 2)) return; // malformed
            payload.ReadValue(out int kind);
            payload.ReadValue(out int slot);
            ServerTryPlace(sender, kind, slot);
        }

        private void HandleSell(ulong sender, FastBufferReader payload)
        {
            if (!payload.TryBeginRead(sizeof(int))) return;
            payload.ReadValue(out int slot);
            ServerTrySell(sender, slot);
        }

        // ---- Server decisions ----

        private void ServerTryPlace(ulong buyer, int kind, int slot)
        {
            var cash = TeamCash.Current;
            if (cash == null || _defencePrefab == null) return;
            int price = PriceOf(kind);
            var result = DefenceRules.CheckPlace(kind, slot, DefenceRules.SlotCount(_config), cash.IsResting, GameOutcome.IsOver,
                Defence.AtSlot(slot) == null, cash.Balance, price);
            if (result == DefenceResult.Placed)
            {
                if (!cash.ServerTrySpend(price)) result = DefenceResult.NotEnoughCash;
                else ServerSpawn((DefenceKind)kind, slot);
            }
            SendResult(buyer, result, kind, 0);
        }

        private void ServerTrySell(ulong seller, int slot)
        {
            var cash = TeamCash.Current;
            var defence = Defence.AtSlot(slot);
            if (cash == null) return;
            if (defence == null || !defence.IsSpawned || !defence.IsReady)
            {
                SendResult(seller, DefenceResult.Invalid, 0, 0);
                return;
            }
            if (!cash.IsResting || GameOutcome.IsOver)
            {
                SendResult(seller, DefenceResult.Closed, (int)defence.Kind, 0);
                return;
            }
            int kind = (int)defence.Kind;
            int refund = DefenceRules.Refund(PriceOf(kind), _config.DefenceSellFraction);
            defence.NetworkObject.Despawn();
            cash.ServerRefund(refund);
            SendResult(seller, DefenceResult.Sold, kind, refund);
        }

        private Defence ServerSpawn(DefenceKind kind, int slot)
        {
            var spawned = Unity.Netcode.NetworkObject.InstantiateAndSpawn(_defencePrefab, _network, destroyWithScene: true,
                position: DefenceRules.SlotPosition(_config, slot), rotation: Quaternion.identity);
            var defence = spawned.GetComponent<Defence>();
            defence.ServerInit(kind, slot);
            return defence;
        }

        // Test aid: --place turret,barricade,mine,heal puts them in slots 0.. free of charge (host only).
        private void ServerPlaceDebug()
        {
            if (!Online || !_network.IsServer || _defencePrefab == null || DebugPlace == null) return;
            int count = DefenceRules.SlotCount(_config);
            for (int i = 0; i < DebugPlace.Count && i < count; i++)
            {
                if (Defence.AtSlot(i) == null) ServerSpawn(DebugPlace[i], i);
            }
        }

        // ---- Results ----

        private void SendResult(ulong buyer, DefenceResult result, int kind, int amount)
        {
            if (buyer == NetworkManager.ServerClientId)
            {
                ShowResult(result, kind, amount);
                return;
            }
            using var writer = new FastBufferWriter(sizeof(int) * 3, Allocator.Temp);
            writer.WriteValueSafe((int)result);
            writer.WriteValueSafe(kind);
            writer.WriteValueSafe(amount);
            _network.CustomMessagingManager.SendNamedMessage(ResultMessage, buyer, writer);
        }

        private void HandleResult(ulong sender, FastBufferReader payload)
        {
            if (sender != NetworkManager.ServerClientId) return; // only the server's messages count
            payload.ReadValueSafe(out int result);
            payload.ReadValueSafe(out int kind);
            payload.ReadValueSafe(out int amount);
            ShowResult((DefenceResult)result, kind, amount);
        }

        private void ShowResult(DefenceResult result, int kind, int amount)
        {
            var cash = TeamCash.Current;
            if (cash == null) return;
            string name = _config.DefenceNames != null && kind >= 0 && kind < _config.DefenceNames.Length ? _config.DefenceNames[kind] : string.Empty;
            string text;
            switch (result)
            {
                case DefenceResult.Placed: text = Format(_config.DefencePlacedFormat, name); break;
                case DefenceResult.Sold: text = Format(_config.DefenceSoldFormat, name, amount); break;
                case DefenceResult.NotEnoughCash: text = _config.ShopNotEnoughCashText; break;
                case DefenceResult.SlotTaken: text = _config.DefenceSlotTakenText; break;
                case DefenceResult.Closed: text = _config.ShopClosedText; break;
                default: text = _config.DefenceInvalidText; break;
            }
            cash.ShowToastText(text, result != DefenceResult.Placed && result != DefenceResult.Sold);
        }

        private static string Format(string format, params object[] args)
        {
            try { return string.Format(format, args); }
            catch (FormatException) { return format; }
        }

        // ---- IMGUI: placing hint and the Sell button ----

        private void OnGUI()
        {
            if (_config == null) return;
            GUI.depth = GuiDepth;
            float s = UiSkin.Scale;
            if (_placing >= 0)
            {
                string name = _config.DefenceNames != null && _placing < _config.DefenceNames.Length ? _config.DefenceNames[_placing] : string.Empty;
                UiSkin.Label(new Rect(0f, _config.PlaceHintTop * s, Screen.width, _config.PlaceHintFontSize * 1.6f * s),
                    Format(_config.PlaceHintFormat, name), _config.PlaceHintFontSize, TextAnchor.MiddleCenter, _config.PlaceHintColor, FontStyle.Bold);
                return;
            }
            if (_selected < 0) return;
            var defence = Defence.AtSlot(_selected);
            var camera = Camera.main;
            if (defence == null || camera == null) return;
            Vector3 screen = camera.WorldToScreenPoint(defence.transform.position + Vector3.up * _config.SellButtonOffsetY);
            if (screen.z < 0f) return;
            Vector2 size = _config.SellButtonSize * s;
            var rect = new Rect(screen.x - size.x * 0.5f, Screen.height - screen.y - size.y, size.x, size.y);
            if (Event.current.type == EventType.Repaint) UiPointerBlock.Register(rect);
            int refund = DefenceRules.Refund(PriceOf((int)defence.Kind), _config.DefenceSellFraction);
            if (UiSkin.Button(rect, Format(_config.SellButtonFormat, refund), _config.SellButtonFontSize))
            {
                int slot = _selected;
                _selected = -1;
                RequestSell(slot);
            }
        }
    }
}
