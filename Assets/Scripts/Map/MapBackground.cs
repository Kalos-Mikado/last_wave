using System;
using System.Collections.Generic;
using LastWave.Config;
using LastWave.Network;
using UnityEngine;

namespace LastWave.Map
{
    /// <summary>
    /// The map picture behind everything (story 015, Brief MVP feature 15), widened by story 047 (Feature 47). The picture is
    /// ONE tile repeated side by side across the whole map width (<see cref="GameConfig.MapWidth"/>), every second tile mirrored
    /// horizontally (normal, flipped, normal...) so neighbouring edges always meet as mirror images. The tile is the chosen map's
    /// <see cref="MapDefinition.MiddleTile"/>, or its <see cref="MapDefinition.Background"/> when that is empty. Tiles are child
    /// SpriteRenderers made in code; the root SpriteRenderer only lends its material and is disabled. The height is the camera's
    /// view height (orthographic size unchanged), so characters keep their on-screen size. A tile is
    /// <see cref="GameConfig.MapScreenWidth"/> wide and as high as the view in Stretch mode (the picture is stretched, as the
    /// one-screen map was); in Cover mode one scale (the larger ratio) keeps the proportions and the overflow is cropped.
    /// The tile count is rounded up, so the last tile runs past the right edge and is cut off there. Story 026: the picture and fit
    /// mode come from <see cref="MatchSetup.CurrentMap"/>, re-applied whenever <see cref="MatchSetup.Changed"/> fires.
    /// <see cref="MapWalls"/> reads <see cref="DisplayedRect"/> to put the walls on the rock bands. Sorting order: <see cref="GameConfig.MapSortingOrder"/>.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class MapBackground : MonoBehaviour
    {
        private const float PixelsPerUnit = 100f; // only sets the sprite's own size; the fit scale cancels it out

        [SerializeField] private Texture2D _texture; // fallback when the chosen map has no picture set

        private Texture2D _shownTexture;
        private Sprite _sprite;
        private readonly List<SpriteRenderer> _tiles = new List<SpriteRenderer>();

        private SpriteRenderer _renderer;
        private Camera _camera;
        private float _lastSize = -1f;
        private MapFitMode _lastMode;

        /// <summary>True once the map has been fitted to a camera at least once.</summary>
        public bool HasFitted { get; private set; }

        /// <summary>World rectangle of the whole map picture: the full map width, and the tile's height (the view's in Stretch mode). Without a texture, the map width by the view height.</summary>
        public Rect DisplayedRect { get; private set; }

        /// <summary>Raised after every refit (the view height, the fit mode or the map changed).</summary>
        public event Action<MapBackground> Fitted;

        private void Start()
        {
            _renderer = GetComponent<SpriteRenderer>();
            _renderer.enabled = false; // only the tiles draw
            MatchSetup.Changed += ApplyMap;
            ApplyMap();
        }

        private void OnDestroy()
        {
            MatchSetup.Changed -= ApplyMap;
            if (_sprite != null) Destroy(_sprite);
        }

        // Shows the chosen map's tile (rebuilt only when the texture changes) and refits.
        private void ApplyMap()
        {
            if (_renderer == null) return;
            var map = MatchSetup.CurrentMap(GameConfig.Instance);
            var texture = map.MiddleTile != null ? map.MiddleTile : map.Background != null ? map.Background : _texture;
            if (texture != _shownTexture)
            {
                _shownTexture = texture;
                if (_sprite != null) Destroy(_sprite); // made here with Sprite.Create: free the old one
                _sprite = null;
                if (texture != null)
                {
                    _sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f), PixelsPerUnit, 0, SpriteMeshType.FullRect);
                    _sprite.name = texture.name;
                }
            }
            HasFitted = false; // band fractions or width may differ: refit and tell the walls even if the view is the same
            Fit();
        }

        private void Update()
        {
            Fit();
        }

        // Does nothing until the camera size or the fit mode changes (or a new map is applied).
        private void Fit()
        {
            if (_renderer == null) return;
            if (_camera == null) _camera = Camera.main;
            if (_camera == null || !_camera.orthographic) return;

            var config = GameConfig.Instance;
            var map = MatchSetup.CurrentMap(config);
            float size = _camera.orthographicSize;
            MapFitMode mode = map.Fit;
            if (HasFitted && Mathf.Approximately(size, _lastSize) && mode == _lastMode) return;
            _lastSize = size;
            _lastMode = mode;

            float viewHeight = 2f * size;
            float mapWidth = config.MapWidth(map);
            float left = config.MapLeftEdgeX;
            Vector2 centre = transform.position;

            if (_sprite == null)
            {
                SetTileCount(0);
                DisplayedRect = new Rect(left, centre.y - size, mapWidth, viewHeight);
            }
            else
            {
                Vector2 image = _sprite.bounds.size; // world units at scale 1
                Vector2 tile = mode == MapFitMode.Cover
                    ? image * Mathf.Max(config.MapScreenWidth / image.x, viewHeight / image.y)
                    : new Vector2(config.MapScreenWidth, viewHeight);
                int count = Mathf.Max(1, Mathf.CeilToInt(mapWidth / tile.x - 0.0001f));
                SetTileCount(count);
                for (int i = 0; i < count; i++)
                {
                    var t = _tiles[i];
                    t.sprite = _sprite;
                    t.flipX = (i & 1) == 1; // every second tile mirrored
                    t.transform.position = new Vector3(left + tile.x * (i + 0.5f), centre.y, transform.position.z);
                    t.transform.localScale = new Vector3(tile.x / image.x, tile.y / image.y, 1f);
                }
                DisplayedRect = new Rect(left, centre.y - tile.y * 0.5f, mapWidth, tile.y);
            }

            HasFitted = true;
            Fitted?.Invoke(this);
        }

        // Grows or shrinks the pool of tile renderers (extra ones are hidden, not destroyed).
        private void SetTileCount(int count)
        {
            while (_tiles.Count < count)
            {
                var go = new GameObject($"Tile {_tiles.Count}");
                go.transform.SetParent(transform, false);
                var r = go.AddComponent<SpriteRenderer>();
                r.sharedMaterial = _renderer.sharedMaterial;
                r.sortingLayerID = _renderer.sortingLayerID;
                r.sortingOrder = GameConfig.Instance.MapSortingOrder;
                _tiles.Add(r);
            }
            for (int i = 0; i < _tiles.Count; i++) _tiles[i].gameObject.SetActive(i < count);
        }
    }
}
