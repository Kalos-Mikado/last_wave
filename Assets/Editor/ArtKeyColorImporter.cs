using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace LastWave.EditorTools
{
    /// <summary>
    /// Import step for generated art under <c>Assets/Art/</c>. Image generators often fake transparency, so the art
    /// prompts (design/art-prompts.md) ask for a flat key colour instead: magenta (#FF00FF), or cyan (#00FFFF) for art
    /// that is itself purple. Generated backgrounds are never exactly flat (a magenta corner can read 238,31,241), so
    /// the key is matched by kind, not by an exact value:
    /// <list type="number">
    /// <item>The kind (magenta or cyan) is read from the four corners; images whose corners are neither, or already
    /// transparent (map and menu backgrounds, PNGs with real alpha), are left untouched.</item>
    /// <item>Strongly key-coloured pixels anywhere become transparent (this also clears holes enclosed by the art).</item>
    /// <item>Weaker key-coloured pixels touching a transparent region become transparent too (soft, shaded edges).</item>
    /// <item>A thin rim of remaining pixels next to transparent ones loses its key tint (despill), so no pink or cyan
    /// outline is left around the art.</item>
    /// </list>
    /// Runs on every import; bump <see cref="Version"/> to make Unity re-import every image after changing the rules.
    /// </summary>
    public sealed class ArtKeyColorImporter : AssetPostprocessor
    {
        private const string ArtFolder = "Assets/Art/";
        private const uint Version = 5;

        // Enemy sprite sheets (Assets/Art/Enemies/) are grids of equal cells; generated frames often reach across a cell
        // border, so a claw tip of the next frame shows at the edge of this one. Must match GameConfig.EnemySheetCellPixels
        // (the importer runs before the config asset can be read safely).
        private const string EnemyFolder = "Assets/Art/Enemies/";
        private const int EnemyCellPixels = 256;
        // A piece that touches its cell border and is smaller than this share of the cell's biggest piece is a neighbour's.
        private const float StrayPieceShare = 0.2f;

        // "Key strength" = how far the two key channels sit above the third one (magenta: min(R,B) - G).
        // "Key brightness" = the weaker of the two key channels (magenta: min(R,B)).
        private const int StrongStrength = 150, StrongBrightness = 190; // background anywhere in the image
        private const int WeakStrength = 90, WeakBrightness = 140;      // background only next to a cleared region
        private const int DespillRim = 2;                               // pixels of rim that lose the key tint

        private enum Key { None, Magenta, Cyan }

        /// <inheritdoc />
        public override uint GetVersion() => Version;

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(ArtFolder)) return;
            var importer = (TextureImporter)assetImporter;

            // First import only, so later manual changes (sprite slicing, filter mode) are kept.
            if (importer.importSettingsMissing)
            {
                importer.textureType = TextureImporterType.Sprite;
                // One sprite per file; otherwise Unity may split art with real alpha into islands
                // (a destroyed base became 27 pieces). Sprite sheets are sliced into frames later, on purpose.
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;

                // Generated PNGs often have no alpha channel; force one so the keyed pixels stay transparent.
                importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "Standalone",
                    overridden = true,
                    maxTextureSize = 2048,
                    format = TextureImporterFormat.RGBA32,
                });
            }
        }

        private void OnPostprocessTexture(Texture2D texture)
        {
            if (!assetPath.StartsWith(ArtFolder)) return;

            int w = texture.width, h = texture.height;
            Color32[] px = texture.GetPixels32();
            Key key = DetectKey(px, w, h);
            if (key == Key.None) return;

            var clear = new bool[px.Length];
            var queue = new Queue<int>();

            // Strong background anywhere. Enemy sheets are cleared down to the weak level anywhere too: generated monsters keep
            // dim key-coloured shading in the gaps between spikes and legs that touches no cleared pixel, which showed as a
            // pink fringe in game (their own colours are never key-like).
            bool enemy = assetPath.StartsWith(EnemyFolder);
            int strongStrength = enemy ? WeakStrength : StrongStrength, strongBrightness = enemy ? WeakBrightness : StrongBrightness;
            for (int i = 0; i < px.Length; i++)
            {
                Measure(px[i], key, out int strength, out int brightness);
                if (strength >= strongStrength && brightness >= strongBrightness)
                {
                    clear[i] = true;
                    queue.Enqueue(i);
                }
            }

            // Weak background connected to a cleared region.
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % w, y = i / w;
                TryGrow(x - 1, y); TryGrow(x + 1, y); TryGrow(x, y - 1); TryGrow(x, y + 1);
            }

            void TryGrow(int x, int y)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) return;
                int j = y * w + x;
                if (clear[j]) return;
                Measure(px[j], key, out int strength, out int brightness);
                if (strength < WeakStrength || brightness < WeakBrightness) return;
                clear[j] = true;
                queue.Enqueue(j);
            }

            // Despill a thin rim next to cleared pixels.
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (clear[i] || (!enemy && !NearCleared(clear, w, h, x, y))) continue; // enemy sheets: every pixel
                    px[i] = Despill(px[i], key);
                }
            }

            if (enemy) ClearStrayPieces(clear, w, h);

            for (int i = 0; i < px.Length; i++)
            {
                if (clear[i]) px[i] = new Color32(0, 0, 0, 0);
            }

            texture.SetPixels32(px);
            texture.Apply(texture.mipmapCount > 1);
        }

        // Per sheet cell: clears the small pieces (8-connected, inside the cell) that touch the cell border, which are parts
        // of a neighbouring frame. The frame's own body, even where it reaches the border, is the big piece and stays.
        private static void ClearStrayPieces(bool[] clear, int w, int h)
        {
            var label = new int[clear.Length]; // 0 = not visited
            var stack = new Stack<int>();
            var pieces = new List<List<int>>();
            var touches = new List<bool>();
            int next = 1;
            for (int cy = 0; cy + EnemyCellPixels <= h; cy += EnemyCellPixels)
            for (int cx = 0; cx + EnemyCellPixels <= w; cx += EnemyCellPixels)
            {
                pieces.Clear();
                touches.Clear();
                int biggest = 0;
                for (int y = cy; y < cy + EnemyCellPixels; y++)
                for (int x = cx; x < cx + EnemyCellPixels; x++)
                {
                    int start = y * w + x;
                    if (clear[start] || label[start] != 0) continue;
                    var piece = new List<int>();
                    bool edge = false;
                    label[start] = next;
                    stack.Push(start);
                    while (stack.Count > 0)
                    {
                        int i = stack.Pop();
                        piece.Add(i);
                        int px = i % w, py = i / w;
                        if (px == cx || py == cy || px == cx + EnemyCellPixels - 1 || py == cy + EnemyCellPixels - 1) edge = true;
                        for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = px + dx, ny = py + dy;
                            if (nx < cx || ny < cy || nx >= cx + EnemyCellPixels || ny >= cy + EnemyCellPixels) continue;
                            int n = ny * w + nx;
                            if (clear[n] || label[n] != 0) continue;
                            label[n] = next;
                            stack.Push(n);
                        }
                    }
                    next++;
                    pieces.Add(piece);
                    touches.Add(edge);
                    if (piece.Count > biggest) biggest = piece.Count;
                }
                for (int p = 0; p < pieces.Count; p++)
                {
                    if (!touches[p] || pieces[p].Count >= StrayPieceShare * biggest) continue;
                    foreach (int i in pieces[p]) clear[i] = true;
                }
            }
        }

        // Majority of the four corners decides; a transparent corner means the image already has real alpha.
        private static Key DetectKey(Color32[] px, int w, int h)
        {
            int magenta = 0, cyan = 0;
            foreach (int i in new[] { 0, w - 1, (h - 1) * w, h * w - 1 })
            {
                Color32 c = px[i];
                if (c.a < 128) return Key.None;
                Measure(c, Key.Magenta, out int ms, out int mb);
                Measure(c, Key.Cyan, out int cs, out int cb);
                if (ms >= StrongStrength - 40 && mb >= StrongBrightness - 30) magenta++;
                else if (cs >= StrongStrength - 40 && cb >= StrongBrightness - 30) cyan++;
            }
            if (magenta >= 3) return Key.Magenta;
            if (cyan >= 3) return Key.Cyan;
            // Art that touches one side of the image (a wall segment that tiles vertically fills its left edge, top to
            // bottom) has only two key-coloured corners. One whole edge in the key colour still marks it as keyed;
            // opaque map pictures never have a full edge of pure key colour.
            if (magenta == 2 || cyan == 2)
            {
                Key candidate = magenta == 2 ? Key.Magenta : Key.Cyan;
                if (EdgeIsKey(px, w, h, candidate, true, 0) || EdgeIsKey(px, w, h, candidate, true, w - 1)
                    || EdgeIsKey(px, w, h, candidate, false, 0) || EdgeIsKey(px, w, h, candidate, false, h - 1))
                    return candidate;
            }
            return Key.None;
        }

        // True when nearly every pixel along one image edge (a column when vertical, else a row) is the key colour.
        private static bool EdgeIsKey(Color32[] px, int w, int h, Key key, bool vertical, int index)
        {
            const float share = 0.97f; // a few stray pixels may differ
            int length = vertical ? h : w, hits = 0;
            for (int k = 0; k < length; k++)
            {
                Color32 c = vertical ? px[k * w + index] : px[index * w + k];
                Measure(c, key, out int strength, out int brightness);
                if (c.a >= 128 && strength >= StrongStrength - 40 && brightness >= StrongBrightness - 30) hits++;
            }
            return hits >= share * length;
        }

        private static void Measure(Color32 c, Key key, out int strength, out int brightness)
        {
            if (key == Key.Magenta)
            {
                brightness = Mathf.Min(c.r, c.b);
                strength = brightness - c.g;
            }
            else
            {
                brightness = Mathf.Min(c.g, c.b);
                strength = brightness - c.r;
            }
        }

        private static Color32 Despill(Color32 c, Key key)
        {
            Measure(c, key, out int strength, out _);
            if (strength <= 0) return c;
            if (key == Key.Magenta)
            {
                c.r = (byte)(c.r - strength);
                c.b = (byte)(c.b - strength);
            }
            else
            {
                c.g = (byte)(c.g - strength);
                c.b = (byte)(c.b - strength);
            }
            return c;
        }

        private static bool NearCleared(bool[] clear, int w, int h, int x, int y)
        {
            for (int dy = -DespillRim; dy <= DespillRim; dy++)
            {
                int yy = y + dy;
                if (yy < 0 || yy >= h) continue;
                for (int dx = -DespillRim; dx <= DespillRim; dx++)
                {
                    int xx = x + dx;
                    if (xx >= 0 && xx < w && clear[yy * w + xx]) return true;
                }
            }
            return false;
        }
    }
}
