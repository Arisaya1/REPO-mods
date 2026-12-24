using System.Collections.Generic;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Little pixel-art symbols in the world: how she explains things without a word. A sign is a string of symbol
    /// codes, '\n' starts a new row:
    ///   0-9 digits   H heart  h empty heart  b broken heart  ! ?  x cross  v tick
    ///   ^ jump  d crouch  o spin  u look up  &lt; side to side      R red  G green  . done  , to do
    ///   E the interact key  i eye  c closed eyes  n hand  g gift  f flame (warm)  s snow (cold)
    ///   w heavy  q fragile  p drink  m monster
    /// </summary>
    internal static class Signs
    {
        private static readonly Dictionary<char, string[]> Art = new Dictionary<char, string[]>
        {
            {'0', new[]{".###.","#...#","#..##","#.#.#","##..#","#...#",".###."}},
            {'1', new[]{"..#..",".##..","..#..","..#..","..#..","..#..",".###."}},
            {'2', new[]{".###.","#...#","....#","...#.","..#..",".#...","#####"}},
            {'3', new[]{"####.","....#","....#",".###.","....#","....#","####."}},
            {'4', new[]{"...#.","..##.",".#.#.","#..#.","#####","...#.","...#."}},
            {'5', new[]{"#####","#....","####.","....#","....#","#...#",".###."}},
            {'6', new[]{".###.","#....","#....","####.","#...#","#...#",".###."}},
            {'7', new[]{"#####","....#","...#.","..#..",".#...",".#...",".#..."}},
            {'8', new[]{".###.","#...#","#...#",".###.","#...#","#...#",".###."}},
            {'9', new[]{".###.","#...#","#...#",".####","....#","....#",".###."}},
            {'H', new[]{".##...##.","####.####","#########","#########",".#######.","..#####..","...###...","....#...."}},
            {'h', new[]{".##...##.","#..#.#..#","#...#...#","#.......#",".#.....#.","..#...#..","...#.#...","....#...."}},
            {'b', new[]{".##...##.","###..####","###..####","####..###",".###..##.","..#..##..","...#.#...","....#...."}},
            {'!', new[]{"###","###","###","###",".#.","...","###","###"}},
            {'?', new[]{".#####.","##...##",".....##","...###.","..##...",".......","..##...","..##..."}},
            {'x', new[]{"##.....##","###...###",".###.###.","..#####..","...###...","..#####..",".###.###.","###...###","##.....##"}},
            {'v', new[]{"........#",".......##","......###","##...###.","###.###..",".#####...","..###....","...#....."}},
            {'^', new[]{"....#....","...###...","..#####..",".#######.","#########","...###...","...###...","...###..."}},
            {'d', new[]{"...###...","...###...","...###...","#########",".#######.","..#####..","...###...","....#...."}},
            {'<', new[]{"..#.....#..",".##.....##.","###########",".##.....##.","..#.....#.."}},
            {'o', new[]{"..#####..",".##...##.","##....###","##...####","##.......","##.....##",".##...##.","..#####.."}},
            {'u', new[]{"....#....","...###...","..#####..",".........","..#####..",".#.###.#.","#..###..#",".#.....#.","..#####.."}},
            {'R', new[]{"..#####..",".#######.","#########","#########","#########",".#######.","..#####.."}},
            {'G', new[]{"..#####..",".#######.","#########","#########","#########",".#######.","..#####.."}},
            {'.', new[]{".###.","#####","#####","#####",".###."}},
            {',', new[]{".###.","#...#","#...#","#...#",".###."}},
            {'E', new[]{"#########","#.......#","#..####.#","#..#....#","#..###..#","#..#....#","#..####.#","#.......#","#########"}},
            {'i', new[]{"..#####..",".##...##.","##.###.##","#..###..#","##.###.##",".##...##.","..#####.."}},
            {'c', new[]{"#.......#","##.....##",".#######.","..#.#.#..",".#..#..#."}},
            {'n', new[]{"...#.#...","..#.#.#..","..#.#.#..","#.#####..","##.####..",".######..","..#####..","..####..."}},
            {'g', new[]{".##...##.","..##.##..","#########","####.####","#########",".###.###.",".###.###.",".###.###."}},
            {'f', new[]{"....#....","...##....","...###...","..####.#.",".######..",".###.###.",".##...##.","..#####.."}},
            {'s', new[]{"#...#...#",".#..#..#.","..#.#.#..","...###...","#########","...###...","..#.#.#..",".#..#..#.","#...#...#"}},
            {'w', new[]{"...###...","..#...#..","...###...","..#####..",".#######.",".#######.","#########","#########"}},
            {'q', new[]{"#########","#.......#","#..#....#",".#..#..#.","..#####..","....#....","....#....","..#####.."}},
            {'p', new[]{"######...","######.#.","######..#","######..#","######.#.",".####....",".........","########."}},
            {'m', new[]{"#.......#","##.....##","#########","##.###.##","##.###.##","#########","#.#.#.#.#",".#.#.#.#."}},
        };

        private static readonly Dictionary<char, Material> Materials = new Dictionary<char, Material>();

        private static Color Colour(char c)
        {
            switch (c)
            {
                case 'H': case 'h': case 'b': return new Color(1f, 0.25f, 0.5f);
                case 'x': case 'R': case 'm': return new Color(1f, 0.15f, 0.12f);
                case 'v': case 'G': case '.': return new Color(0.25f, 1f, 0.35f);
                case '!': case 'f': return new Color(1f, 0.6f, 0.1f);
                case '?': case 'g': return new Color(1f, 0.85f, 0.2f);
                case 's': case 'q': case 'p': return new Color(0.45f, 0.85f, 1f);
                default: return Color.white;
            }
        }

        private static Material MaterialFor(char c)
        {
            if (Materials.TryGetValue(c, out Material m) && m != null) return m;
            if (!Art.TryGetValue(c, out string[] rows)) return null;

            int w = rows[0].Length + 2, h = rows.Length + 2;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            Color colour = Colour(c), edge = new Color(0f, 0f, 0f, 0.85f), none = new Color(0f, 0f, 0f, 0f);
            bool Set(int x, int y) => x >= 0 && y >= 0 && y < rows.Length && x < rows[y].Length && rows[y][x] == '#';
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int cx = x - 1, cy = rows.Length - y;   // texture rows run bottom up
                    Color pixel = none;
                    if (Set(cx, cy)) pixel = colour;
                    else
                        for (int dx = -1; dx <= 1 && pixel.a == 0f; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                                if (Set(cx + dx, cy + dy)) { pixel = edge; break; }
                    tex.SetPixel(x, y, pixel);
                }
            tex.Apply();

            Shader shader = null;
            foreach (string n in new[] { "Sprites/Default", "Unlit/Transparent", "UI/Default" })
                if ((shader = Shader.Find(n)) != null) break;
            if (shader == null) return null;
            m = new Material(shader) { mainTexture = tex };
            Materials[c] = m;
            return m;
        }

        /// <summary>One symbol as a flat quad, `height` metres for a nine pixel tall one. Null for unknown codes.</summary>
        internal static GameObject Make(Transform parent, char c, float height, out float width)
        {
            width = 0f;
            Material m = MaterialFor(c);
            if (m == null) return null;
            string[] rows = Art[c];
            float pixel = height / 9f;
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Quad);
            g.name = "sign " + c;
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localScale = new Vector3((rows[0].Length + 2) * pixel, (rows.Length + 2) * pixel, 1f);
            g.GetComponent<Renderer>().sharedMaterial = m;
            width = rows[0].Length * pixel;
            return g;
        }

        /// <summary>A whole sign, centred on the returned object; turn that towards the camera.</summary>
        internal static GameObject Build(string text, float height)
        {
            var root = new GameObject("YumiSign");
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var quads = new List<(Transform t, float w)>();
                float total = 0f, gap = height * 0.18f;
                foreach (char c in lines[i])
                {
                    if (c == ' ') { total += height * 0.4f; quads.Add((null, height * 0.4f - gap)); continue; }
                    GameObject g = Make(root.transform, c, height, out float w);
                    if (g == null) continue;
                    quads.Add((g.transform, w));
                    total += w + gap;
                }
                float x = -(total - gap) * 0.5f, y = (lines.Length - 1 - i) * height * 1.25f;
                foreach (var q in quads)
                {
                    if (q.t != null) q.t.localPosition = new Vector3(x + q.w * 0.5f, y, 0f);
                    x += q.w + gap;
                }
            }
            return root;
        }
    }
}
