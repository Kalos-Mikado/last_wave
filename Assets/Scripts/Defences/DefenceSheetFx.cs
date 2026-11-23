using LastWave.Player;
using UnityEngine;

namespace LastWave.Defences
{
    /// <summary>
    /// Story 049: plays a 4 x 4 effect sheet (explosion, heal) across its rows, once or looping, on a local (non-networked)
    /// GameObject. Every machine makes its own copy. Frame picking is arithmetic only.
    /// </summary>
    public sealed class DefenceSheetFx : MonoBehaviour
    {
        private SpriteRenderer _renderer;
        private SpriteSheet _sheet;
        private int _frames;
        private float _fps;
        private bool _loop;
        private float _start;
        private int _shown = -1;

        /// <summary>Sets up an effect on an existing renderer (its GameObject must be active to animate).</summary>
        /// <param name="renderer">Where the frames are drawn.</param>
        /// <param name="sheet">The sheet (cells numbered from the top-left, row by row).</param>
        /// <param name="frames">Frames played.</param>
        /// <param name="fps">Frames per second.</param>
        /// <param name="loop">Loop forever; otherwise destroy the GameObject after the last frame.</param>
        public void Init(SpriteRenderer renderer, SpriteSheet sheet, int frames, float fps, bool loop)
        {
            _renderer = renderer;
            _sheet = sheet;
            _frames = Mathf.Clamp(frames, 1, sheet.Columns * sheet.Rows);
            _fps = Mathf.Max(0.01f, fps);
            _loop = loop;
            _start = Time.time;
            Show(0);
        }

        /// <summary>Plays an effect once at a position and destroys it afterwards.</summary>
        /// <param name="texture">The 4 x 4 sheet; null plays nothing.</param>
        /// <param name="position">World position of the effect's centre.</param>
        /// <param name="cellWorldSize">World width of one cell.</param>
        /// <param name="frames">Frames played.</param>
        /// <param name="fps">Frames per second.</param>
        /// <param name="material">Sprite material (null keeps the default).</param>
        /// <param name="sortingOrder">Sorting order.</param>
        /// <param name="effectName">GameObject name.</param>
        public static void PlayOnce(Texture2D texture, Vector2 position, float cellWorldSize, int frames, float fps, Material material, int sortingOrder, string effectName)
        {
            if (texture == null) return;
            var go = new GameObject(effectName);
            go.transform.position = position;
            var renderer = go.AddComponent<SpriteRenderer>();
            if (material != null) renderer.sharedMaterial = material;
            renderer.sortingOrder = sortingOrder;
            go.AddComponent<DefenceSheetFx>().Init(renderer, MakeSheet(texture, cellWorldSize), frames, fps, false);
        }

        /// <summary>The 4 x 4 sheet cut with each cell <paramref name="cellWorldSize"/> wide, pivot in the cell's centre.</summary>
        /// <param name="texture">The sheet.</param>
        /// <param name="cellWorldSize">World width of one cell.</param>
        public static SpriteSheet MakeSheet(Texture2D texture, float cellWorldSize) =>
            SpriteSheet.GetGrid(texture, 4, 4, texture.width / 4f / Mathf.Max(0.01f, cellWorldSize), new Vector2(0.5f, 0.5f));

        private void OnEnable() => _start = Time.time;

        private void Update()
        {
            if (_sheet == null) return;
            int index = (int)((Time.time - _start) * _fps);
            if (index >= _frames)
            {
                if (!_loop)
                {
                    Destroy(gameObject);
                    return;
                }
                index %= _frames;
            }
            Show(index);
        }

        private void Show(int index)
        {
            if (index == _shown) return;
            _shown = index;
            _renderer.sprite = _sheet.Frame(index / _sheet.Columns, index % _sheet.Columns);
        }
    }
}
