using System.Collections.Generic;
using LastWave.Config;
using LastWave.Map;
using LastWave.Network;
using UnityEngine;

namespace LastWave.Base
{
    /// <summary>
    /// Story 048 (Brief MVP feature 48): the look and the solid box of the city wall at the far left, on the same object as
    /// <see cref="BaseHealth"/> (which owns the health and calls <see cref="SetLook"/>). The wall is a vertical stack of one
    /// segment picture (the gate picture once, in the middle row) filling the playfield between the rock bands exactly (the
    /// same band fractions <see cref="MapWalls"/> uses): the segments are spread evenly from the bottom edge to the top edge,
    /// each <see cref="GameConfig.WallSegmentHeight"/> tall, overlapping by at least <see cref="GameConfig.WallSegmentOverlap"/>.
    /// Each picture's FRONT FACE (the right edge of its opaque pixels, traced once from the alpha) sits at
    /// <see cref="GameConfig.WallFrontWorldX"/>. The collider is one static <see cref="BoxCollider2D"/> from the front face
    /// <see cref="GameConfig.WallColliderDepth"/> to the left, the full playfield height. Looks swap all at once at the
    /// <see cref="GameConfig.WallDamagedThreshold"/> and <see cref="GameConfig.WallDestroyedThreshold"/> health fractions.
    /// Same on every machine (the map and the config are).
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public sealed class CityWall : MonoBehaviour
    {
        private static readonly Dictionary<(int texture, float threshold), int> FrontColumns = new Dictionary<(int, float), int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            FrontColumns.Clear(); // domain reload is off in the editor
        }

        [SerializeField] private MapBackground _map;
        [SerializeField] private Material _material;
        [SerializeField] private Texture2D _segmentTexture;
        [SerializeField] private Texture2D _gateTexture;
        [SerializeField] private Texture2D _damagedTexture;
        [SerializeField] private Texture2D _destroyedTexture;

        private readonly List<SpriteRenderer> _segments = new List<SpriteRenderer>();
        private readonly Dictionary<Texture2D, Sprite> _sprites = new Dictionary<Texture2D, Sprite>();
        private BoxCollider2D _box;
        private int _look;

        /// <summary>Which look is shown: 0 normal (and the gate), 1 damaged, 2 destroyed.</summary>
        public int Look => _look;

        private void Awake()
        {
            _box = GetComponent<BoxCollider2D>();
        }

        private void Start()
        {
            if (_map == null)
            {
                Debug.LogWarning("CityWall: no MapBackground assigned; the wall is not built.");
                return;
            }
            _map.Fitted += Place;
            if (_map.HasFitted) Place(_map);
        }

        private void OnDestroy()
        {
            if (_map != null) _map.Fitted -= Place;
            foreach (var sprite in _sprites.Values) if (sprite != null) Destroy(sprite); // made here with Sprite.Create
            _sprites.Clear();
        }

        /// <summary>Shows a look on every segment.</summary>
        /// <param name="look">0 normal (gate in the middle row), 1 damaged, 2 destroyed.</param>
        public void SetLook(int look)
        {
            _look = Mathf.Clamp(look, 0, 2);
            ApplyLook();
        }

        // Fills the playfield: the segment count, even spacing, the box and this object's position.
        private void Place(MapBackground map)
        {
            var config = GameConfig.Instance;
            var mapDef = MatchSetup.CurrentMap(config);
            Rect picture = map.DisplayedRect;
            // The wall runs the whole picture height, through the top and bottom rock bands, to the screen edges.
            float top = config.WallFullHeight ? picture.yMax : picture.yMax - mapDef.TopBandFraction * picture.height;
            float bottom = config.WallFullHeight ? picture.yMin : picture.yMin + mapDef.BottomBandFraction * picture.height;
            float height = Mathf.Max(0.1f, top - bottom);
            float middle = (top + bottom) * 0.5f;
            transform.position = new Vector3(config.WallFrontWorldX, middle, 0f);

            float segment = config.WallSegmentHeight;
            float stride = Mathf.Max(0.1f, segment - config.WallSegmentOverlap);
            int count = height <= segment ? 1 : 1 + Mathf.CeilToInt((height - segment) / stride);
            float step = count > 1 ? (height - segment) / (count - 1) : 0f;

            while (_segments.Count < count)
            {
                var child = new GameObject("Segment" + _segments.Count);
                child.transform.SetParent(transform, false);
                var renderer = child.AddComponent<SpriteRenderer>();
                renderer.sharedMaterial = _material;
                renderer.sortingOrder = config.WallSortingOrder; // under players, enemies and their shadows, above the map
                _segments.Add(renderer);
            }
            for (int i = 0; i < _segments.Count; i++)
            {
                _segments[i].gameObject.SetActive(i < count);
                // Segment i's centre; a single segment sits in the middle of the playfield.
                float centre = count > 1 ? -height * 0.5f + segment * 0.5f + i * step : 0f;
                _segments[i].transform.localPosition = new Vector3(0f, centre, 0f);
            }

            _box.offset = new Vector2(-config.WallColliderDepth * 0.5f, 0f);
            _box.size = new Vector2(config.WallColliderDepth, height);
            Physics2D.SyncTransforms(); // auto sync is off: queries this frame must see the moved wall (map changes mid-game)
            ApplyLook();
        }

        private void ApplyLook()
        {
            int gateRow = GameConfig.Instance.WallUseGate && _segments.Count > 0 ? CountActive() / 2 : -1; // -1: no gate row
            for (int i = 0; i < _segments.Count; i++)
            {
                var texture = _look == 1 ? _damagedTexture : _look == 2 ? _destroyedTexture : i == gateRow ? _gateTexture : _segmentTexture;
                var sprite = GetSprite(texture);
                if (sprite != null) _segments[i].sprite = sprite;
            }
        }

        private int CountActive()
        {
            int n = 0;
            for (int i = 0; i < _segments.Count; i++) if (_segments[i].gameObject.activeSelf) n++;
            return n;
        }

        // A sprite made once per picture: pixels per unit from the segment height, pivot on the front face at mid height.
        private Sprite GetSprite(Texture2D texture)
        {
            if (texture == null) return null;
            if (_sprites.TryGetValue(texture, out var cached)) return cached;
            var config = GameConfig.Instance;
            float ppu = texture.height / Mathf.Max(0.01f, config.WallSegmentHeight);
            float pivotX = (FrontColumn(texture, config.WallAlphaThreshold) + 1f) / texture.width;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(pivotX, 0.5f), ppu, 0, SpriteMeshType.FullRect);
            sprite.name = texture.name;
            _sprites[texture] = sprite;
            return sprite;
        }

        // The rightmost column that has an opaque pixel (traced once per picture). Needs Read/Write (set by LastWaveSetup).
        private static int FrontColumn(Texture2D texture, float threshold)
        {
            var key = (texture.GetInstanceID(), threshold);
            if (FrontColumns.TryGetValue(key, out int cached)) return cached;
            int column = texture.width - 1;
            if (!texture.isReadable)
            {
                Debug.LogWarning($"CityWall: texture {texture.name} is not Read/Write enabled, so its front face cannot be traced (re-run Last Wave > Build Scenes and Prefabs).");
            }
            else
            {
                var pixels = texture.GetPixels32();
                byte min = (byte)Mathf.RoundToInt(Mathf.Clamp01(threshold) * 255f);
                column = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (pixels[i].a > min && i % texture.width > column) column = i % texture.width;
                }
            }
            FrontColumns[key] = column;
            return column;
        }
    }
}
